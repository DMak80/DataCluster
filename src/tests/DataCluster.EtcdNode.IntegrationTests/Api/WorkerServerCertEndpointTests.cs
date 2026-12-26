using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.App.Api.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// WAF-интеграции по-контейнерного выпуска серверных сертов воркеров
// (arch/etcdnode/07-api.md §2, 09-api-sections.md §5,
// processes/k-worker-server-cert.md §1–§3) на настоящем etcd фикстуры
// EtcdApiFixture. Каждый сценарий создаёт СОБСТВЕННЫЙ WebApplicationFactory с
// подменой только перечисления контейнеров; настоящие IEtcdGateway/etcd и
// криптография не подменяются. Все ключи сценария удаляются точным DeleteAsync
// в finally; главный ключ /workers/api_tls/etcdnode сохраняется и восстанавливается.
[Collection(EtcdApiCollection.Name)]
public sealed class WorkerServerCertEndpointTests(EtcdApiFixture fx)
{
    private const string MainCaKey = EtcdDomainKeys.CertKey;
    private const string ServerCertPrefix = "/workers/api_tls/servers/";

    private static readonly string[] InstanceKeys =
    [
        "/workers/api_tls/servers/s3worker/inst-a",
        "/workers/api_tls/servers/s3worker/inst-b",
    ];

    private static readonly WorkerContainerInfo[] TwoContainers =
    [
        new("inst-a", "s3worker-0123456789abcdef"),
        new("inst-b", "s3worker-fedcba9876543210"),
    ];

    private static StringContent Json(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static StringContent Json<T>(T value)
        => Json(JsonSerializer.Serialize(value));

    private static string[] FieldNames(JsonElement element)
        => element.EnumerateObject().Select(p => p.Name).ToArray();

    private static string DecodeValue(JsonElement item)
        => Encoding.UTF8.GetString(Convert.FromBase64String(
            item.GetProperty("value_b64").GetString()!));

    private EtcdNodeApiFactory CreateFactory(IReadOnlyList<WorkerContainerInfo> containers)
        => new(decorate: services =>
        {
            services.RemoveAll<WorkerServerCertIssuer>();
            services.AddSingleton<WorkerServerCertIssuer>(sp => new WorkerServerCertIssuer(
                sp.GetRequiredService<IEtcdGateway>(), ["http://localhost:2379"],
                (_, _) => Task.FromResult(
                    Result<IReadOnlyList<WorkerContainerInfo>>.Success(containers)),
                TimeProvider.System,
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerServerCertIssuer>()));
            services.RemoveAll<WorkerServerCertHandler>();
            services.AddSingleton<WorkerServerCertHandler>(sp => new WorkerServerCertHandler(
                sp.GetRequiredService<WorkerServerCertIssuer>(),
                isLeader: () => true, ["etcdnode", "s3worker"]));
        }) { EtcdEndpoint = fx.Env.Endpoint };

    private async Task<string?> SaveMainCaAsync(CancellationToken ct)
    {
        var read = await fx.Env.Gateway.GetAsync(fx.Env.Endpoint, MainCaKey, ct);
        read.IsSuccess.Should().BeTrue(read.Error?.Message);
        return read.Value?.Value;
    }

    private async Task RestoreMainCaAsync(string? original, CancellationToken ct)
    {
        if (original is null)
            await DeleteExactAsync(MainCaKey, ct);
        else
            await PutExactAsync(MainCaKey, original, ct);
    }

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

    private async Task SeedMainCaAsync(string caPem, string caKeyPem, CancellationToken ct)
        => await PutExactAsync(MainCaKey, JsonSerializer.Serialize(new
        {
            cert_pem = caPem,
            key_pem = caKeyPem,
            client_ca_pem = caPem,
            client_ca_key_pem = caKeyPem,
            updated_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            updated_by = "it-worker-cert",
        }), ct);

    // 1. POST выпускает отдельный дочерний серт для каждого контейнера,
    // GET сообщает generated=true, повтор POST идемпотентен.
    [Fact]
    public async Task Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var key in InstanceKeys)
            await DeleteExactAsync(key, ct);
        var original = await SaveMainCaAsync(ct);
        var (caPem, caKeyPem) = TestPki.GenerateCa("worker-cert-it");
        try
        {
            await SeedMainCaAsync(caPem, caKeyPem, ct);
            using var factory = CreateFactory(TwoContainers);
            using var client = factory.CreateClient();

            using var first = await client.PostAsync(
                "/api/admin-panel/workers/s3worker/server-cert", null, ct);
            var firstBody = await first.Content.ReadAsStringAsync(ct);
            first.StatusCode.Should().Be(HttpStatusCode.OK, firstBody);
            firstBody.Should().NotContain("PRIVATE KEY");
            firstBody.Should().NotContain("BEGIN CERTIFICATE");
            using (var doc = JsonDocument.Parse(firstBody))
            {
                FieldNames(doc.RootElement).Should().BeEquivalentTo(["type", "generated", "items"]);
                doc.RootElement.GetProperty("type").GetString().Should().Be("s3worker");
                doc.RootElement.GetProperty("generated").GetBoolean().Should().BeTrue();
                var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
                items.Should().HaveCount(2);
                items.Select(i => i.GetProperty("instance").GetString())
                    .Should().BeEquivalentTo(["inst-a", "inst-b"]);
                foreach (var item in items)
                {
                    FieldNames(item).Should().BeEquivalentTo(["instance", "generated", "updated_unix"]);
                    item.GetProperty("generated").GetBoolean().Should().BeTrue();
                    item.GetProperty("updated_unix").GetInt64().Should().BeGreaterThan(0);
                }
            }

            using var ca = X509Certificate2.CreateFromPem(caPem);
            var updated = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var info in TwoContainers)
            {
                var key = $"{ServerCertPrefix}s3worker/{info.Instance}";
                var read = await fx.Env.Gateway.GetAsync(fx.Env.Endpoint, key, ct);
                read.IsSuccess.Should().BeTrue(read.Error?.Message);
                read.Value.Should().NotBeNull(key);
                using (var doc = JsonDocument.Parse(read.Value!.Value))
                {
                    doc.RootElement.TryGetProperty("client_ca_key_pem", out _).Should().BeFalse();
                    doc.RootElement.TryGetProperty("client_ca_pem", out _).Should().BeFalse();
                }

                var material = ApiTlsJson.ParseWorkerServer(read.Value!.Value);
                material.Should().NotBeNull(key);
                material!.UpdatedBy.Should().Be("etcdnode");
                material.UpdatedUnix.Should().BeGreaterThan(0);
                using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
                ApiTlsValidator.IsWorkerServer(cert, ca, info.DnsName, DateTimeOffset.UtcNow)
                    .Should().BeTrue($"CN/SAN must be {info.DnsName}");
                var other = TwoContainers.Single(c => c.Instance != info.Instance);
                ApiTlsValidator.IsWorkerServer(cert, ca, other.DnsName, DateTimeOffset.UtcNow)
                    .Should().BeFalse($"cert of {info.Instance} must not match {other.DnsName}");
                updated[info.Instance] = material.UpdatedUnix;
            }

            using var repeat = await client.PostAsync(
                "/api/admin-panel/workers/s3worker/server-cert", null, ct);
            var repeatBody = await repeat.Content.ReadAsStringAsync(ct);
            repeat.StatusCode.Should().Be(HttpStatusCode.OK, repeatBody);
            using (var doc = JsonDocument.Parse(repeatBody))
            {
                doc.RootElement.GetProperty("generated").GetBoolean().Should().BeFalse();
                var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
                items.Should().HaveCount(2);
                foreach (var item in items)
                {
                    item.GetProperty("generated").GetBoolean().Should().BeFalse();
                    item.GetProperty("updated_unix").GetInt64()
                        .Should().Be(updated[item.GetProperty("instance").GetString()!]);
                }
            }

            using var get = await client.GetAsync(
                "/api/admin-panel/workers/s3worker/server-cert", ct);
            var getBody = await get.Content.ReadAsStringAsync(ct);
            get.StatusCode.Should().Be(HttpStatusCode.OK, getBody);
            using (var doc = JsonDocument.Parse(getBody))
            {
                FieldNames(doc.RootElement).Should().BeEquivalentTo(["type", "generated", "items"]);
                doc.RootElement.GetProperty("generated").GetBoolean().Should().BeTrue();
                var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
                items.Should().HaveCount(2);
                foreach (var item in items)
                {
                    item.GetProperty("generated").GetBoolean().Should().BeTrue();
                    item.GetProperty("updated_unix").GetInt64()
                        .Should().Be(updated[item.GetProperty("instance").GetString()!]);
                }
            }
        }
        finally
        {
            foreach (var key in InstanceKeys)
                await DeleteExactAsync(key, CancellationToken.None);
            await RestoreMainCaAsync(original, CancellationToken.None);
        }
    }

    // 2. Redaction вырезает key_pem у всех ключей /workers/api_tls/servers/<type>/<instance>,
    // сохраняя остальные поля; не-JSON-объект отдаётся элементом {"key","error"}.
    [Fact]
    public async Task Keys_RedactsAllWorkerServerCertKeys_AndBrokenJson()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var key in InstanceKeys)
            await DeleteExactAsync(key, ct);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var updatedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        try
        {
            foreach (var (key, instance) in InstanceKeys.Zip(TwoContainers.Select(c => c.Instance)))
            {
                await PutExactAsync(key, $$"""
                    {"cert_pem":"CERT-{{instance}}-{{tag}}","key_pem":"SECRET-{{instance}}-{{tag}}","updated_unix":{{updatedUnix}},"updated_by":"it-worker-cert"}
                    """, ct);
            }

            using var factory = CreateFactory(TwoContainers);
            using var client = factory.CreateClient();
            var request = Json(new { prefixes = new[] { ServerCertPrefix } });

            using var response = await client.PostAsync("/api/admin-panel/keys", request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK, body);
            body.Should().NotContain("SECRET-");
            using (var doc = JsonDocument.Parse(body))
            {
                var items = doc.RootElement.GetProperty("items").EnumerateArray()
                    .Where(i => InstanceKeys.Contains(i.GetProperty("key").GetString(), StringComparer.Ordinal))
                    .ToArray();
                items.Should().HaveCount(2);
                foreach (var item in items)
                {
                    var instance = item.GetProperty("key").GetString()!.Split('/')[^1];
                    using var value = JsonDocument.Parse(DecodeValue(item));
                    value.RootElement.TryGetProperty("key_pem", out _).Should().BeFalse();
                    value.RootElement.GetProperty("cert_pem").GetString()
                        .Should().Be($"CERT-{instance}-{tag}");
                    value.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(updatedUnix);
                    value.RootElement.GetProperty("updated_by").GetString().Should().Be("it-worker-cert");
                }
            }

            await PutExactAsync(InstanceKeys[1], "not-json", ct);
            using var broken = await client.PostAsync(
                "/api/admin-panel/keys", Json(new { prefixes = new[] { InstanceKeys[1] } }), ct);
            var brokenBody = await broken.Content.ReadAsStringAsync(ct);
            broken.StatusCode.Should().Be(HttpStatusCode.OK, brokenBody);
            brokenBody.Should().NotContain("not-json");
            using (var doc = JsonDocument.Parse(brokenBody))
            {
                var item = doc.RootElement.GetProperty("items").EnumerateArray().Single();
                item.GetProperty("key").GetString().Should().Be(InstanceKeys[1]);
                FieldNames(item).Should().BeEquivalentTo(["key", "error"]);
                item.GetProperty("error").GetString().Should().NotBeNullOrEmpty();
            }
        }
        finally
        {
            foreach (var key in InstanceKeys)
                await DeleteExactAsync(key, CancellationToken.None);
        }
    }

    // 3. Без client_ca_key_pem в главном ключе POST → 503, ключи экземпляров не создаются.
    [Fact]
    public async Task Post_WithoutClientCaKey_Returns503_AndLeavesKeysAbsent()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var key in InstanceKeys)
            await DeleteExactAsync(key, ct);
        var original = await SaveMainCaAsync(ct);
        var (caPem, _) = TestPki.GenerateCa("worker-cert-no-ca-key");
        try
        {
            await PutExactAsync(MainCaKey, JsonSerializer.Serialize(new
            {
                cert_pem = "CERT",
                key_pem = "KEY",
                client_ca_pem = caPem,
                updated_unix = 1,
                updated_by = "it-worker-cert",
            }), ct);

            using var factory = CreateFactory(TwoContainers);
            using var client = factory.CreateClient();
            using var response = await client.PostAsync(
                "/api/admin-panel/workers/s3worker/server-cert", null, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
            body.Should().NotContain("PRIVATE KEY");
            body.Should().NotContain(caPem);

            foreach (var key in InstanceKeys)
            {
                var read = await fx.Env.Gateway.GetAsync(fx.Env.Endpoint, key, ct);
                read.IsSuccess.Should().BeTrue(read.Error?.Message);
                read.Value.Should().BeNull(key);
            }
        }
        finally
        {
            foreach (var key in InstanceKeys)
                await DeleteExactAsync(key, CancellationToken.None);
            await RestoreMainCaAsync(original, CancellationToken.None);
        }
    }

    // 4. Неизвестный тип → 404; GET без ключа → generated=false без updated_unix;
    // при пустом списке контейнеров → generated=true, items=[].
    [Fact]
    public async Task PostAndGet_UnknownType404_GetMissingKeyGeneratedFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var key in InstanceKeys)
            await DeleteExactAsync(key, ct);
        var original = await SaveMainCaAsync(ct);
        var (caPem, caKeyPem) = TestPki.GenerateCa("worker-cert-get-missing");
        try
        {
            await SeedMainCaAsync(caPem, caKeyPem, ct);
            using var factory = CreateFactory([TwoContainers[0]]);
            using var client = factory.CreateClient();

            using var postUnknown = await client.PostAsync(
                "/api/admin-panel/workers/unknown/server-cert", null, ct);
            postUnknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
            using var getUnknown = await client.GetAsync(
                "/api/admin-panel/workers/unknown/server-cert", ct);
            getUnknown.StatusCode.Should().Be(HttpStatusCode.NotFound);

            using var get = await client.GetAsync(
                "/api/admin-panel/workers/s3worker/server-cert", ct);
            var getBody = await get.Content.ReadAsStringAsync(ct);
            get.StatusCode.Should().Be(HttpStatusCode.OK, getBody);
            using (var doc = JsonDocument.Parse(getBody))
            {
                FieldNames(doc.RootElement).Should().BeEquivalentTo(["type", "generated", "items"]);
                doc.RootElement.GetProperty("type").GetString().Should().Be("s3worker");
                doc.RootElement.GetProperty("generated").GetBoolean().Should().BeFalse();
                var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
                items.Should().HaveCount(1);
                FieldNames(items[0]).Should().BeEquivalentTo(["instance", "generated"]);
                items[0].GetProperty("instance").GetString().Should().Be("inst-a");
                items[0].GetProperty("generated").GetBoolean().Should().BeFalse();
            }

            using var emptyFactory = CreateFactory([]);
            using var emptyClient = emptyFactory.CreateClient();
            using var emptyGet = await emptyClient.GetAsync(
                "/api/admin-panel/workers/s3worker/server-cert", ct);
            var emptyBody = await emptyGet.Content.ReadAsStringAsync(ct);
            emptyGet.StatusCode.Should().Be(HttpStatusCode.OK, emptyBody);
            using (var doc = JsonDocument.Parse(emptyBody))
            {
                FieldNames(doc.RootElement).Should().BeEquivalentTo(["type", "generated", "items"]);
                doc.RootElement.GetProperty("generated").GetBoolean().Should().BeTrue();
                doc.RootElement.GetProperty("items").EnumerateArray().Should().BeEmpty();
            }
        }
        finally
        {
            foreach (var key in InstanceKeys)
                await DeleteExactAsync(key, CancellationToken.None);
            await RestoreMainCaAsync(original, CancellationToken.None);
        }
    }
}
