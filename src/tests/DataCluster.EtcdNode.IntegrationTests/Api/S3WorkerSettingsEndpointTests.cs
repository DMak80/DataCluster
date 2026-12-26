using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// WAF+etcd-интеграции секции /api/s3worker/* (arch/etcdnode/07-api.md §2,
// 09-api-sections.md §2, 00-etcd-contract.md §1–§2) на настоящем etcd
// фикстуры EtcdApiFixture. Каждый сценарий создаёт СОБСТВЕННЫЙ
// EtcdNodeApiFactory, использует GUID-изоляцию всех ключей, в finally удаляет
// только свои ключи и ассертит чистоту. Порты — динамические порты фикстуры.
[Collection(EtcdApiCollection.Name)]
public sealed class S3WorkerSettingsEndpointTests(EtcdApiFixture fx)
{
    private const string MainCaKey = EtcdDomainKeys.CertKey;
    private const string SettingsType = "s3worker";

    private static StringContent Json(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static string[] FieldNames(JsonElement element)
        => element.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    private static string Base64(string value)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    // Подмена перечисления контейнеров только для выпуска серверного серта;
    // настоящие IEtcdGateway, etcd и криптография не подменяются.
    private EtcdNodeApiFactory CreateFactory(IReadOnlyList<WorkerContainerInfo>? containers = null)
        => new(decorate: services =>
        {
            if (containers is null)
                return;
            services.RemoveAll<WorkerServerCertIssuer>();
            services.AddSingleton<WorkerServerCertIssuer>(sp => new WorkerServerCertIssuer(
                sp.GetRequiredService<IEtcdGateway>(), ["http://localhost:2379"],
                (_, _) => Task.FromResult(
                    Result<IReadOnlyList<WorkerContainerInfo>>.Success(containers)),
                TimeProvider.System,
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerServerCertIssuer>()));
        }) { EtcdEndpoint = fx.Env.Endpoint };

    private async Task PutExactAsync(string key, string value, CancellationToken ct)
    {
        var put = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key, value, null, ct);
        put.IsSuccess.Should().BeTrue(put.Error?.Message);
    }

    private async Task DeleteExactAsync(string key, CancellationToken ct)
    {
        var deleted = await fx.Env.Gateway.DeleteAsync(fx.Env.Endpoint, key, prefix: false, ct);
        deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
    }

    private async Task DeletePrefixAsync(string prefix, CancellationToken ct)
    {
        var deleted = await fx.Env.Gateway.DeleteAsync(fx.Env.Endpoint, prefix, prefix: true, ct);
        deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
    }

    private async Task<string?> GetExactAsync(string key, CancellationToken ct)
    {
        var read = await fx.Env.Gateway.GetAsync(fx.Env.Endpoint, key, ct);
        read.IsSuccess.Should().BeTrue(read.Error?.Message);
        return read.Value?.Value;
    }

    private async Task AssertPrefixEmptyAsync(string prefix, CancellationToken ct)
    {
        var range = await fx.Env.Gateway.RangeAsync(fx.Env.Endpoint, prefix, ct);
        range.IsSuccess.Should().BeTrue(range.Error?.Message);
        range.Value.Should().BeEmpty($"own-only prefix {prefix} must be cleaned up");
    }

    private async Task<string?> SaveMainCaAsync(CancellationToken ct)
        => await GetExactAsync(MainCaKey, ct);

    private async Task RestoreMainCaAsync(string? original, CancellationToken ct)
    {
        if (original is null)
            await DeleteExactAsync(MainCaKey, ct);
        else
            await PutExactAsync(MainCaKey, original, ct);
    }

    private async Task SeedMainCaAsync(string caPem, string caKeyPem, CancellationToken ct)
        => await PutExactAsync(MainCaKey, JsonSerializer.Serialize(new
        {
            cert_pem = caPem,
            key_pem = caPem,
            client_ca_pem = caPem,
            client_ca_key_pem = caKeyPem,
            updated_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            updated_by = "it-s3worker-settings",
        }), ct);

    // 1. Батч-запись 3 ключей в обоих доменах, чтение по перекрывающимся
    // префиксам без дублей в Ordinal, удаление по точному ключу и префиксам.
    [Fact]
    public async Task Settings_WriteReadDelete_RoundTrip_WithOverlappingPrefixes()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..12];
        var clusterPrefix = $"/s3/clusters/{tag}/";
        var workerPrefix = $"/s3worker/{tag}/";
        var entries = new[]
        {
            new { Key = clusterPrefix + "config", Value = "primary" },
            new { Key = clusterPrefix + "nodes/n1/state", Value = "RUNNING" },
            new { Key = workerPrefix + "leader", Value = tag },
        };
        var readPrefixes = new[]
        {
            clusterPrefix,
            clusterPrefix + "nodes/",
            entries[1].Key,
            workerPrefix,
            entries[2].Key,
        };
        try
        {
            using var factory = CreateFactory();
            using var client = factory.CreateClient();
            var writeJson = JsonSerializer.Serialize(new
            {
                items = entries.Select(e => new { key = e.Key, value_b64 = Base64(e.Value) }).ToArray(),
            });
            using var write = await client.PostAsync("/api/s3worker/settings", Json(writeJson), ct);
            var writeBody = await write.Content.ReadAsStringAsync(ct);
            write.StatusCode.Should().Be(HttpStatusCode.OK, writeBody);
            using (var doc = JsonDocument.Parse(writeBody))
            {
                FieldNames(doc.RootElement).Should().Equal("written");
                doc.RootElement.GetProperty("written").GetInt32().Should().Be(3);
            }

            using var read = await client.PostAsync(
                "/api/s3worker/settings/read", Json(JsonSerializer.Serialize(new { prefixes = readPrefixes })), ct);
            var readBody = await read.Content.ReadAsStringAsync(ct);
            read.StatusCode.Should().Be(HttpStatusCode.OK, readBody);
            using (var doc = JsonDocument.Parse(readBody))
            {
                FieldNames(doc.RootElement).Should().Equal("items");
                var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
                items.Select(i => i.GetProperty("key").GetString())
                    .Should().Equal(entries.Select(e => e.Key).OrderBy(k => k, StringComparer.Ordinal),
                        "overlapping prefixes must be deduplicated and ordered Ordinal");
                foreach (var item in items)
                {
                    FieldNames(item).Should().Equal("key", "mod_revision", "value_b64", "version");
                    var expected = entries.Single(e => e.Key == item.GetProperty("key").GetString());
                    item.GetProperty("value_b64").GetString().Should().Be(Base64(expected.Value));
                    item.GetProperty("mod_revision").GetInt64().Should().BeGreaterThan(0);
                    item.GetProperty("version").GetInt64().Should().BeGreaterThan(0);
                }
            }

            var deletePrefixes = new[] { entries[0].Key, clusterPrefix + "nodes/", workerPrefix };
            using var del = await client.PostAsync(
                "/api/s3worker/settings/delete",
                Json(JsonSerializer.Serialize(new { prefixes = deletePrefixes })), ct);
            var deleteBody = await del.Content.ReadAsStringAsync(ct);
            del.StatusCode.Should().Be(HttpStatusCode.OK, deleteBody);
            using (var doc = JsonDocument.Parse(deleteBody))
            {
                FieldNames(doc.RootElement).Should().Equal("deleted");
                doc.RootElement.GetProperty("deleted").GetInt32().Should().Be(3);
            }

            using var reread = await client.PostAsync(
                "/api/s3worker/settings/read",
                Json(JsonSerializer.Serialize(new { prefixes = readPrefixes })), ct);
            var rereadBody = await reread.Content.ReadAsStringAsync(ct);
            reread.StatusCode.Should().Be(HttpStatusCode.OK, rereadBody);
            using (var doc = JsonDocument.Parse(rereadBody))
                doc.RootElement.GetProperty("items").GetArrayLength().Should().Be(0);
        }
        finally
        {
            await DeletePrefixAsync(clusterPrefix, CancellationToken.None);
            await DeletePrefixAsync(workerPrefix, CancellationToken.None);
            await AssertPrefixEmptyAsync(clusterPrefix, CancellationToken.None);
            await AssertPrefixEmptyAsync(workerPrefix, CancellationToken.None);
        }
    }

    // 2. Пустые массивы и чужие префиксы → 400 целиком; заранее засеянный
    // ключ не изменён и не удалён.
    [Fact]
    public async Task Settings_EmptyArraysAndForeignPrefixes_400_NoEtcdMutations()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..12];
        var clusterPrefix = $"/s3/clusters/{tag}/";
        var workerPrefix = $"/s3worker/{tag}/";
        var seededKey = clusterPrefix + "config";
        var foreignPrefixes = new[]
        {
            "/settings/",
            "/workers/",
            "/etcd/",
            $"s3/clusters/{tag}/config",
            "/s3/clusters",
            $"/s3worker-other/{tag}/x",
        };
        try
        {
            await PutExactAsync(seededKey, "keep-me", ct);
            using var factory = CreateFactory();
            using var client = factory.CreateClient();

            using var emptyWrite = await client.PostAsync(
                "/api/s3worker/settings", Json("""{"items":[]}"""), ct);
            emptyWrite.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            using var foreignWrite = await client.PostAsync(
                "/api/s3worker/settings",
                Json($$"""{"items":[{"key":"/settings/{{tag}}/mode","value_b64":"e30="}]}"""), ct);
            foreignWrite.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            foreach (var path in new[] { "/api/s3worker/settings/read", "/api/s3worker/settings/delete" })
            {
                using var empty = await client.PostAsync(path, Json("""{"prefixes":[]}"""), ct);
                empty.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"empty prefixes on {path}");
                foreach (var prefix in foreignPrefixes)
                {
                    using var foreign = await client.PostAsync(
                        path, Json(JsonSerializer.Serialize(new { prefixes = new[] { prefix } })), ct);
                    foreign.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"prefix '{prefix}' on {path}");
                }
            }

            (await GetExactAsync(seededKey, ct)).Should().Be("keep-me",
                "400-запросы не должны изменять засеянный ключ");
            (await GetExactAsync($"/settings/{tag}/mode", ct)).Should().BeNull();
        }
        finally
        {
            await DeletePrefixAsync(clusterPrefix, CancellationToken.None);
            await DeletePrefixAsync(workerPrefix, CancellationToken.None);
            await DeletePrefixAsync($"/settings/{tag}/", CancellationToken.None);
            await AssertPrefixEmptyAsync(clusterPrefix, CancellationToken.None);
            await AssertPrefixEmptyAsync(workerPrefix, CancellationToken.None);
            await AssertPrefixEmptyAsync($"/settings/{tag}/", CancellationToken.None);
        }
    }

    // 3. Одна невалидная запись во второй позиции отклоняет весь батч:
    // ни один ключ не записан.
    [Fact]
    public async Task SettingsWrite_OneBadEntry_RejectsWholeBatch_400()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..12];
        var goodKey = $"/s3/clusters/{tag}/config";
        var badKey = $"/settings/{tag}/mode";
        try
        {
            using var factory = CreateFactory();
            using var client = factory.CreateClient();
            var body = JsonSerializer.Serialize(new
            {
                items = new[]
                {
                    new { key = goodKey, value_b64 = Base64("ok") },
                    new { key = badKey, value_b64 = Base64("bad") },
                },
            });
            using var response = await client.PostAsync("/api/s3worker/settings", Json(body), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, responseBody);
            (await GetExactAsync(goodKey, ct)).Should().BeNull("valid entry must not be written");
            (await GetExactAsync(badKey, ct)).Should().BeNull("foreign entry must not be written");
        }
        finally
        {
            await DeleteExactAsync(goodKey, CancellationToken.None);
            await DeleteExactAsync(badKey, CancellationToken.None);
            await AssertPrefixEmptyAsync($"/s3/clusters/{tag}/", CancellationToken.None);
            await AssertPrefixEmptyAsync($"/settings/{tag}/", CancellationToken.None);
        }
    }

    // 4. Heartbeat пишет точный координационный ключ с 4 полями, а панель
    // видит экземпляр со статусом ACTIVE и leader=true.
    [Fact]
    public async Task Heartbeat_WritesCoordinationKey_AndPanelSeesStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..12];
        var address = $"https://s3worker-{tag}:8080";
        var key = WorkerCoordinationKeys.Heartbeat(SettingsType, tag);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        try
        {
            using var factory = CreateFactory();
            using var client = factory.CreateClient();
            var body = JsonSerializer.Serialize(new
            {
                instance = tag,
                address,
                leader_claim = true,
                unix = now,
            });
            using var post = await client.PostAsync("/api/s3worker/heartbeat", Json(body), ct);
            var postBody = await post.Content.ReadAsStringAsync(ct);
            post.StatusCode.Should().Be(HttpStatusCode.OK, postBody);
            using (var doc = JsonDocument.Parse(postBody))
            {
                FieldNames(doc.RootElement).Should().Equal("accepted");
                doc.RootElement.GetProperty("accepted").GetBoolean().Should().BeTrue();
            }

            var raw = await GetExactAsync(key, ct);
            raw.Should().NotBeNull($"heartbeat key {key} must be written");
            using (var doc = JsonDocument.Parse(raw!))
            {
                FieldNames(doc.RootElement).Should().Equal("address", "leader_claim", "unix", "updated_unix");
                doc.RootElement.GetProperty("address").GetString().Should().Be(address);
                doc.RootElement.GetProperty("leader_claim").GetBoolean().Should().BeTrue();
                doc.RootElement.GetProperty("unix").GetInt64().Should().Be(now);
                doc.RootElement.GetProperty("updated_unix").GetInt64().Should().BeGreaterThan(0);
            }

            // Короткий поллинг без фиксированного sleep: панель читает etcd напрямую.
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            string panelBody = "";
            JsonElement found = default;
            while (DateTimeOffset.UtcNow < deadline)
            {
                using var panel = await client.GetAsync("/api/admin-panel/workers/s3worker", ct);
                panelBody = await panel.Content.ReadAsStringAsync(ct);
                if (panel.StatusCode == HttpStatusCode.OK)
                {
                    using var doc = JsonDocument.Parse(panelBody);
                    var matches = doc.RootElement.GetProperty("items").EnumerateArray()
                        .Where(i => i.GetProperty("instance").GetString() == tag).ToArray();
                    if (matches.Length == 1)
                    {
                        found = matches[0].Clone();
                        break;
                    }
                }

                await Task.Delay(250, ct);
            }

            found.ValueKind.Should().Be(JsonValueKind.Object,
                $"panel must see instance {tag} within 30 s; last body: {panelBody}");
            found.GetProperty("status").GetString().Should().Be("ACTIVE");
            found.GetProperty("leader").GetBoolean().Should().BeTrue();
            found.GetProperty("address").GetString().Should().Be(address);
            found.GetProperty("last_seen_unix").GetInt64().Should().Be(now);
        }
        finally
        {
            await DeleteExactAsync(key, CancellationToken.None);
            await AssertPrefixEmptyAsync(WorkerCoordinationKeys.HeartbeatsPrefix(SettingsType) + tag,
                CancellationToken.None);
        }
    }

    // 5. Само-выпуск своего серта на настоящем etcd, чтение из etcd,
    // идемпотентность, 400/503 и CA_MISSING без утечки закрытого CA.
    [Fact]
    public async Task ServerCert_SelfIssuesReadsFromEtcd_AndIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..12];
        var dnsName = $"s3worker-{tag}";
        var certKey = EtcdDomainKeys.WorkerServerCertKey(SettingsType, tag);
        var original = await SaveMainCaAsync(ct);
        var (caPem, caKeyPem) = TestPki.GenerateCa("s3worker-waf-it");
        try
        {
            await SeedMainCaAsync(caPem, caKeyPem, ct);
            using var factory = CreateFactory([new WorkerContainerInfo(tag, dnsName)]);
            using var client = factory.CreateClient();

            using var first = await client.PostAsync(
                "/api/s3worker/server-cert", Json($$"""{"instance":"{{tag}}"}"""), ct);
            var firstBody = await first.Content.ReadAsStringAsync(ct);
            first.StatusCode.Should().Be(HttpStatusCode.OK, firstBody);
            firstBody.Should().NotContain(caKeyPem).And.NotContain("client_ca_key_pem");
            string certPem;
            string keyPem;
            long updatedUnix;
            using (var doc = JsonDocument.Parse(firstBody))
            {
                FieldNames(doc.RootElement).Should().Equal("ca_pem", "cert_pem", "key_pem", "updated_unix");
                doc.RootElement.GetProperty("ca_pem").GetString().Should().Be(caPem);
                certPem = doc.RootElement.GetProperty("cert_pem").GetString()!;
                keyPem = doc.RootElement.GetProperty("key_pem").GetString()!;
                updatedUnix = doc.RootElement.GetProperty("updated_unix").GetInt64();
                updatedUnix.Should().BeGreaterThan(0);
                using var ca = X509Certificate2.CreateFromPem(caPem);
                using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
                ApiTlsValidator.IsWorkerServer(cert, ca, dnsName, DateTimeOffset.UtcNow)
                    .Should().BeTrue($"CN/SAN must be {dnsName}");
            }

            var raw = await GetExactAsync(certKey, ct);
            raw.Should().NotBeNull($"etcd key {certKey} must be written");
            var material = ApiTlsJson.ParseWorkerServer(raw!);
            material.Should().NotBeNull();
            material!.CertPem.Should().Be(certPem);
            material.KeyPem.Should().Be(keyPem);
            material.UpdatedUnix.Should().Be(updatedUnix);
            material.UpdatedBy.Should().Be("etcdnode");

            using var repeat = await client.PostAsync(
                "/api/s3worker/server-cert", Json($$"""{"instance":"{{tag}}"}"""), ct);
            var repeatBody = await repeat.Content.ReadAsStringAsync(ct);
            repeat.StatusCode.Should().Be(HttpStatusCode.OK, repeatBody);
            using (var doc = JsonDocument.Parse(repeatBody))
            {
                doc.RootElement.GetProperty("cert_pem").GetString().Should().Be(certPem);
                doc.RootElement.GetProperty("key_pem").GetString().Should().Be(keyPem);
                doc.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(updatedUnix);
            }

            using var invalid = await client.PostAsync("/api/s3worker/server-cert", Json("{}"), ct);
            invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            using var unknown = await client.PostAsync(
                "/api/s3worker/server-cert", Json("""{"instance":"unknown"}"""), ct);
            var unknownBody = await unknown.Content.ReadAsStringAsync(ct);
            unknown.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, unknownBody);
            unknownBody.Should().NotContain("BEGIN CERTIFICATE").And.NotContain(caKeyPem);
            (await GetExactAsync(EtcdDomainKeys.WorkerServerCertKey(SettingsType, "unknown"), ct))
                .Should().BeNull();

            // CA_MISSING: закрытый материал главного CA отсутствует → 503, без создания ключа.
            await PutExactAsync(MainCaKey, JsonSerializer.Serialize(new
            {
                cert_pem = caPem,
                key_pem = caPem,
                client_ca_pem = caPem,
                updated_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                updated_by = "it-s3worker-settings",
            }), ct);
            using var noCa = await client.PostAsync(
                "/api/s3worker/server-cert", Json($$"""{"instance":"{{tag}}"}"""), ct);
            var noCaBody = await noCa.Content.ReadAsStringAsync(ct);
            noCa.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, noCaBody);
            noCaBody.Should().NotContain("BEGIN CERTIFICATE").And.NotContain(caKeyPem);
        }
        finally
        {
            await DeleteExactAsync(certKey, CancellationToken.None);
            await RestoreMainCaAsync(original, CancellationToken.None);
            (await GetExactAsync(certKey, CancellationToken.None)).Should().BeNull(
                $"own-only key {certKey} must be cleaned up");
        }
    }
}
