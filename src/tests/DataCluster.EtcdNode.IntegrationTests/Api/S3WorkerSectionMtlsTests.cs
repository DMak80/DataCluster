using System.Net;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.IntegrationTests.Services;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Tls;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// Живые mTLS-интеграции секции /api/s3worker/* (arch/etcdnode/07-api.md §2,
// 09-api-sections.md §2/§6, processes/k-worker-server-cert.md §1–§3) на узле
// node1 контура EtcdNodeServicesEnvironment (docker.sock, три узла, auth etcd,
// главный CA в /workers/api_tls/etcdnode). Все объекты сценариев
// GUID-изолированы, телеметрия снимается ДО удаления, чистка — own-only в
// finally с ассертом чистоты. Адрес API и все порты — динамические.
[Collection(EtcdNodeServicesCollection.Name)]
public sealed class S3WorkerSectionMtlsTests(EtcdNodeServicesEnvironment env)
{
    private const string Type = "s3worker";
    private const string TelemetryDir = "/tmp/datacluster-stage5-checks";

    private static readonly string[] SectionPaths =
    [
        "/api/s3worker/settings",
        "/api/s3worker/settings/read",
        "/api/s3worker/settings/delete",
        "/api/s3worker/heartbeat",
        "/api/s3worker/server-cert",
    ];

    private static StringContent Json(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static string[] FieldNames(JsonElement element)
        => element.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    private static string Base64(string value)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    // Клиент к живой грани node1: сервер проверяется по ApiCaPem контура,
    // клиентский серт выпускается из ApiCaPem/ApiCaKeyPem с заданным CN.
    private HttpClient CreateClient(string? cn)
    {
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                cert is X509Certificate2 c && TlsChain.ValidateChain(c, TlsMaterial.LoadPem(env.ApiCaPem)),
        };
        if (cn is not null)
        {
            var (certPem, keyPem) = TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, cn);
            handler.ClientCertificates.Add(TlsMaterial.LoadPemPair(certPem, keyPem));
        }

        return new HttpClient(handler)
        {
            BaseAddress = new Uri(env.ApiEndpoint),
            Timeout = TimeSpan.FromSeconds(10),
        };
    }

    private async Task DeleteExactKeyAsync(string key)
    {
        var deleted = await env.Gateway.DeleteAsync(
            env.Endpoint, key, prefix: false, CancellationToken.None);
        deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
        var read = await env.Gateway.GetAsync(env.Endpoint, key, CancellationToken.None);
        read.IsSuccess.Should().BeTrue(read.Error?.Message);
        read.Value.Should().BeNull($"{key} must be removed by scenario teardown");
    }

    private async Task DeletePrefixAsync(string prefix)
    {
        var deleted = await env.Gateway.DeleteAsync(
            env.Endpoint, prefix, prefix: true, CancellationToken.None);
        deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
        var range = await env.Gateway.RangeAsync(env.Endpoint, prefix, CancellationToken.None);
        range.IsSuccess.Should().BeTrue(range.Error?.Message);
        range.Value.Should().BeEmpty($"own-only prefix {prefix} must be cleaned up");
    }

    private static async Task<bool> ContainerExistsAsync(string name)
    {
        try
        {
            await using var engine = new DockerEngineFactory();
            await using var docker = engine.Create("unix:///var/run/docker.sock");
            var inspect = await docker.InspectContainerAsync(name, CancellationToken.None);
            return inspect.IsSuccess;
        }
        catch
        {
            return false;
        }
    }

    // Телеметрия своего контейнера снимается в teardown ДО любого удаления.
    private static async Task CaptureOwnTelemetryAsync(string name, string guid)
    {
        try
        {
            Directory.CreateDirectory(TelemetryDir);
            var prefix = Path.Combine(TelemetryDir, $"t6-mtls-{guid}");
            await using var engine = new DockerEngineFactory();
            await using var docker = engine.Create("unix:///var/run/docker.sock");
            var logs = await docker.GetContainerLogsAsync(name, 20000, CancellationToken.None);
            var inspect = await docker.InspectContainerAsync(name, CancellationToken.None);
            if (logs.IsSuccess)
                await File.WriteAllTextAsync(prefix + ".log", logs.Value, CancellationToken.None);
            if (inspect.IsSuccess)
                await File.WriteAllTextAsync(prefix + ".inspect.json",
                    JsonSerializer.Serialize(inspect.Value), CancellationToken.None);
        }
        catch
        {
            // телеметрия — лучшее усилие, teardown продолжается
        }
    }

    // Шаги teardown независимы: отказ одного (etcd, docker) не отменяет остальные.
    private async Task CleanupScenarioAsync(string name, string guid, string certKey, IContainer? container)
    {
        Exception? failure = null;
        try
        {
            if (container is not null)
                await CaptureOwnTelemetryAsync(name, guid);
        }
        catch (Exception e)
        {
            failure ??= e;
        }

        try
        {
            await DeleteExactKeyAsync(certKey);
        }
        catch (Exception e)
        {
            failure ??= e;
        }

        try
        {
            if (container is not null)
                await container.DisposeAsync();
        }
        catch (Exception e)
        {
            failure ??= e;
        }

        try
        {
            (await ContainerExistsAsync(name)).Should().BeFalse(
                $"{name} must be removed by scenario teardown");
        }
        catch (Exception e)
        {
            failure ??= e;
        }

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    // 6. CN s3worker: все 5 операций доступны (200 или 400 на достигнутом
    // маршруте); после — полная own-only чистка ключей настроек и отметки.
    [Fact]
    public async Task S3WorkerCert_AllFiveOperations_Authorized_200Or400()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..12];
        var clusterPrefix = $"/s3/clusters/{tag}/";
        var workerPrefix = $"/s3worker/{tag}/";
        var keys = new[] { clusterPrefix + "config", workerPrefix + "leader" };
        var heartbeatKey = WorkerCoordinationKeys.Heartbeat(Type, tag);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        try
        {
            using var client = CreateClient("s3worker");

            using var write = await client.PostAsync("/api/s3worker/settings",
                Json(JsonSerializer.Serialize(new
                {
                    items = new[]
                    {
                        new { key = keys[0], value_b64 = Base64("live-settings") },
                        new { key = keys[1], value_b64 = Base64(tag) },
                    },
                })), ct);
            var writeBody = await write.Content.ReadAsStringAsync(ct);
            write.StatusCode.Should().Be(HttpStatusCode.OK, writeBody);
            using (var doc = JsonDocument.Parse(writeBody))
                doc.RootElement.GetProperty("written").GetInt32().Should().Be(2);

            using var read = await client.PostAsync("/api/s3worker/settings/read",
                Json(JsonSerializer.Serialize(new { prefixes = new[] { clusterPrefix, workerPrefix } })), ct);
            var readBody = await read.Content.ReadAsStringAsync(ct);
            read.StatusCode.Should().Be(HttpStatusCode.OK, readBody);
            using (var doc = JsonDocument.Parse(readBody))
                doc.RootElement.GetProperty("items").GetArrayLength().Should().Be(2);

            using var delete = await client.PostAsync("/api/s3worker/settings/delete",
                Json(JsonSerializer.Serialize(new { prefixes = new[] { clusterPrefix, workerPrefix } })), ct);
            var deleteBody = await delete.Content.ReadAsStringAsync(ct);
            delete.StatusCode.Should().Be(HttpStatusCode.OK, deleteBody);
            using (var doc = JsonDocument.Parse(deleteBody))
                doc.RootElement.GetProperty("deleted").GetInt32().Should().Be(2);

            using var heartbeat = await client.PostAsync("/api/s3worker/heartbeat",
                Json(JsonSerializer.Serialize(new
                {
                    instance = tag,
                    address = $"https://s3worker-{tag}:8080",
                    leader_claim = true,
                    unix = now,
                })), ct);
            var heartbeatBody = await heartbeat.Content.ReadAsStringAsync(ct);
            heartbeat.StatusCode.Should().Be(HttpStatusCode.OK, heartbeatBody);
            using (var doc = JsonDocument.Parse(heartbeatBody))
                doc.RootElement.GetProperty("accepted").GetBoolean().Should().BeTrue();

            // Пустое тело сертификата — 400 валидации: маршрут достигнут под mTLS.
            using var cert = await client.PostAsync("/api/s3worker/server-cert", Json("{}"), ct);
            cert.StatusCode.Should().Be(HttpStatusCode.BadRequest,
                "CN s3worker is authorized on POST /api/s3worker/server-cert");
        }
        finally
        {
            Exception? failure = null;
            try { await DeletePrefixAsync(clusterPrefix); }
            catch (Exception e) { failure ??= e; }
            try { await DeletePrefixAsync(workerPrefix); }
            catch (Exception e) { failure ??= e; }
            try { await DeleteExactKeyAsync(heartbeatKey); }
            catch (Exception e) { failure ??= e; }
            if (failure is not null)
                ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    // 7. Чужой CN → 403 на всех 5 путях; без серта → 401; CN s3worker в
    // чужих секциях → 403; неизвестный раздел/операция → 404.
    [Fact]
    public async Task ForeignCn_403_NoCert_401_UnknownSection_404_AndS3WorkerCrossSection403()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..12];
        try
        {
            foreach (var cn in new[] { "adminpanel", "etcdnode", "panel", "intruder" })
            {
                using var foreign = CreateClient(cn);
                foreach (var path in SectionPaths)
                {
                    using var response = await foreign.PostAsync(path, Json("{}"), ct);
                    response.StatusCode.Should().Be(HttpStatusCode.Forbidden,
                        $"CN '{cn}' must be rejected on {path}");
                }
            }

            using var anonymous = CreateClient(null);
            foreach (var path in SectionPaths)
            {
                using var response = await anonymous.PostAsync(path, Json("{}"), ct);
                response.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
                    $"closed {path} requires a client certificate");
            }

            using var s3worker = CreateClient("s3worker");
            using var adminConfig = await s3worker.GetAsync("/api/admin-panel/config", ct);
            using var etcdConfig = await s3worker.GetAsync("/api/etcd/config", ct);
            using var unknownSection = await s3worker.GetAsync("/api/unknown/x", ct);
            using var unknownOperation = await s3worker.PostAsync("/api/s3worker/ping", Json("{}"), ct);

            adminConfig.StatusCode.Should().Be(HttpStatusCode.Forbidden,
                "CN s3worker is accepted only by /api/s3worker/*");
            etcdConfig.StatusCode.Should().Be(HttpStatusCode.Forbidden,
                "CN s3worker is accepted only by /api/s3worker/*");
            unknownSection.StatusCode.Should().Be(HttpStatusCode.NotFound,
                "unknown section is 404 for any valid CN");
            unknownOperation.StatusCode.Should().Be(HttpStatusCode.NotFound,
                "/api/s3worker/ping is not a registered operation");
        }
        finally
        {
            await DeletePrefixAsync($"/s3/clusters/{tag}/");
            await DeletePrefixAsync($"/s3worker/{tag}/");
        }
    }

    // 8. Свой GUID-контейнер с тремя метками атрибуции получает серверный серт
    // своего DNS-имени из главного CA контура; повтор идемпотентен.
    [Fact]
    public async Task Live_ServerCert_AttributedContainer_ReceivesOwnCert_ChainToMainCa_Idempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..12];
        var name = $"s3worker-{guid}";
        var certKey = EtcdDomainKeys.WorkerServerCertKey(Type, guid);
        IContainer? container = null;
        try
        {
            container = new ContainerBuilder(EtcdNodeServicesEnvironment.ProbeImage)
                .WithName(name)
                .WithNetwork(env.NetworkName)
                .WithLabel("datacluster.managed", "true")
                .WithLabel("datacluster.worker.type", Type)
                .WithLabel("datacluster.worker.instance", guid)
                .Build();
            await container.StartAsync(ct);

            // Polling до 30 с без фиксированного sleep: контейнер виден в сети контура.
            await using (var engine = new DockerEngineFactory())
            await using (var docker = engine.Create("unix:///var/run/docker.sock"))
                await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
                {
                    var inspect = await docker.InspectContainerAsync(name, ct);
                    return inspect.IsSuccess
                           && inspect.Value.Networks?.Contains(env.NetworkName, StringComparer.Ordinal) == true;
                }, $"own container {name} in {env.NetworkName}");

            using var client = CreateClient("s3worker");
            var body = Json(JsonSerializer.Serialize(new { instance = guid }));

            using var first = await client.PostAsync("/api/s3worker/server-cert", body, ct);
            var firstBody = await first.Content.ReadAsStringAsync(ct);
            first.StatusCode.Should().Be(HttpStatusCode.OK, firstBody);
            firstBody.Should().NotContain("client_ca_key_pem").And.NotContain(env.ApiCaKeyPem);
            string certPem;
            string keyPem;
            long updatedUnix;
            using (var doc = JsonDocument.Parse(firstBody))
            {
                FieldNames(doc.RootElement).Should().Equal("ca_pem", "cert_pem", "key_pem", "updated_unix");
                doc.RootElement.GetProperty("ca_pem").GetString().Should().Be(env.ApiCaPem);
                certPem = doc.RootElement.GetProperty("cert_pem").GetString()!;
                keyPem = doc.RootElement.GetProperty("key_pem").GetString()!;
                updatedUnix = doc.RootElement.GetProperty("updated_unix").GetInt64();
                updatedUnix.Should().BeGreaterThan(0);
            }

            var read = await env.Gateway.GetAsync(env.Endpoint, certKey, ct);
            read.IsSuccess.Should().BeTrue(read.Error?.Message);
            read.Value.Should().NotBeNull($"etcd key {certKey} must be written");
            var material = ApiTlsJson.ParseWorkerServer(read.Value!.Value);
            material.Should().NotBeNull();
            material!.CertPem.Should().Be(certPem);
            material.KeyPem.Should().Be(keyPem);
            material.UpdatedUnix.Should().Be(updatedUnix);
            material.UpdatedBy.Should().Be("etcdnode");
            using (var ca = X509Certificate2.CreateFromPem(env.ApiCaPem))
            using (var cert = X509Certificate2.CreateFromPem(certPem, keyPem))
                ApiTlsValidator.IsWorkerServer(cert, ca, name, DateTimeOffset.UtcNow)
                    .Should().BeTrue($"CN/SAN must be {name}");

            using var repeat = await client.PostAsync("/api/s3worker/server-cert", body, ct);
            var repeatBody = await repeat.Content.ReadAsStringAsync(ct);
            repeat.StatusCode.Should().Be(HttpStatusCode.OK, repeatBody);
            using (var doc = JsonDocument.Parse(repeatBody))
            {
                doc.RootElement.GetProperty("cert_pem").GetString().Should().Be(certPem);
                doc.RootElement.GetProperty("key_pem").GetString().Should().Be(keyPem);
                doc.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(updatedUnix);
            }
        }
        finally
        {
            await CleanupScenarioAsync(name, guid, certKey, container);
        }
    }

    // 9. Неизвестный экземпляр → 503 (не 404/409), ключ не создаётся,
    // в теле ответа нет PEM и секретов.
    [Fact]
    public async Task Live_ServerCert_UnknownInstance_503_Without404Or409()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..12];
        var missing = $"{tag}-absent";
        var certKey = EtcdDomainKeys.WorkerServerCertKey(Type, missing);
        try
        {
            using var client = CreateClient("s3worker");
            using var response = await client.PostAsync(
                "/api/s3worker/server-cert", Json(JsonSerializer.Serialize(new { instance = missing })), ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
            ((int)response.StatusCode).Should().NotBe(404).And.NotBe(409);
            body.Should().NotContain("BEGIN CERTIFICATE")
                .And.NotContain("PRIVATE KEY")
                .And.NotContain(env.ApiCaKeyPem);

            var read = await env.Gateway.GetAsync(env.Endpoint, certKey, ct);
            read.IsSuccess.Should().BeTrue(read.Error?.Message);
            read.Value.Should().BeNull($"{certKey} must not be created for an unknown instance");
        }
        finally
        {
            await DeleteExactKeyAsync(certKey);
        }
    }
}
