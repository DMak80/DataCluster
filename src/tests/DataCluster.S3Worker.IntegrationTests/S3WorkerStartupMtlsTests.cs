using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Tls;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.IntegrationTests;

// Живой docker-контур (Task 5): старт S3Worker по клиентскому серту из env,
// получение серверного серта у EtcdNode, mTLS-грань /api/* и канал 3.
public sealed class S3WorkerStartupMtlsTests
{
    [Fact]
    public async Task Startup_RequestsServerCert_AndServesHealthz()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);

            env.Fake!.ServerCertInstances.Should().ContainSingle().Which.Should().Be(env.ContainerName);
            env.Fake.DiscoveryCalls.Should().BeGreaterThanOrEqualTo(1);
            env.HealthBody.Should().Contain("\"api-s3worker\"")
                .And.Contain("\"mtls\"")
                .And.Contain("\"leader\"")
                .And.Contain("\"loops-alive\"");
            using var http = env.CreateWorkerHttpClient();
            using var response = await http.GetAsync("/healthz", ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("sections").GetProperty("mtls")
                .GetProperty("status").GetString().Should().Be("OK");
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Metrics_IsOpenAndContainsWorkerCounters()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);

            using var http = env.CreateWorkerHttpClient();
            using var response = await http.GetAsync("/metrics", ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await response.Content.ReadAsStringAsync(ct);
            body.Should().Contain("# TYPE s3worker_up gauge")
                .And.Contain("s3worker_up 1")
                .And.Contain("s3worker_api_operations_total")
                .And.Contain("s3worker_leader_transitions_total");
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task ApiWithoutClientCert_Returns401()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);

            using var http = env.CreateWorkerHttpClient();
            using var response = await http.GetAsync("/api/config", ct);
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            env.Fake!.DeniedCalls.Should().Be(0);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task ApiWithAdminpanelCn_Returns200()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);

            using var http = env.CreateWorkerHttpClient(env.AdminCertPem, env.AdminKeyPem);
            using var response = await http.GetAsync("/api/config", ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await response.Content.ReadAsStringAsync(ct);
            body.Should().Contain("\"source\":\"env\"")
                .And.Contain("\"thresholds\"")
                .And.Contain("\"loops\"")
                .And.Contain("\"parallelism\"");
            // /api/config не отдаёт TLS-материал, секреты и endpoints (07-api.md:43).
            body.Should().NotContain("BEGIN ")
                .And.NotContain("CLIENT_CERT")
                .And.NotContain("S3W_ETCD_BACKUP");
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task ApiWithForeignCn_Returns403()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);

            using var intruder = env.CreateWorkerHttpClient(env.IntruderCertPem, env.IntruderKeyPem);
            using (var response = await intruder.GetAsync("/api/config", ct))
                response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            using (var response = await intruder.GetAsync("/api/admin-panel/anything", ct))
                response.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // Прикладные операции этапов 9–11 — 404 ПОСЛЕ проверки CN.
            using var admin = env.CreateWorkerHttpClient(env.AdminCertPem, env.AdminKeyPem);
            using (var response = await admin.GetAsync("/api/admin-panel/anything", ct))
                response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task HeartbeatAndLeaderClaim_WriteThroughChannel3()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);

            // Фоновый цикл воркера (тик 5 с) пишет /s3worker/leader и heartbeat
            // через канал 3; ожидание ≤ 30 с, без перезапуска сценария.
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            FakeHeartbeat? leaderHeartbeat = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                leaderHeartbeat = env.Fake!.Heartbeats.LastOrDefault(h =>
                    h.Instance == env.ContainerName && h.LeaderClaim);
                if (leaderHeartbeat is not null && env.Fake.Settings.ContainsKey(LeaderElection.Key))
                    break;
                await Task.Delay(250, ct);
            }
            leaderHeartbeat.Should().NotBeNull("worker must send a leader_claim heartbeat through channel 3");
            leaderHeartbeat!.Address.Should().Be($"https://{env.ContainerName}:8080");
            leaderHeartbeat.Unix.Should().BeGreaterThan(0);

            var claimValue = env.Fake!.Settings[LeaderElection.Key];
            using var claimDoc = JsonDocument.Parse(claimValue);
            claimDoc.RootElement.GetProperty("instance").GetString().Should().Be(env.ContainerName);
            claimDoc.RootElement.GetProperty("since_unix").GetInt64().Should().BeGreaterThan(0);

            // Round-trip настроек через канал 3 (запись/чтение/удаление) и
            // негативные проверки CN на фейке EtcdNode.
            using var channel3 = CreateFakeClient(env, env.ClientCertPem, env.ClientKeyPem);
            var fakeUrl = env.Fake.LocalUrl;
            (await SettingsClient.WriteBatchAsync(
                channel3, fakeUrl, [("/s3/clusters/it/config", """{"nodes":1}""")], ct))
                .Throw().Value.Should().Be(1);
            var read = (await SettingsClient.ReadAsync(channel3, fakeUrl, ["/s3/clusters/it/"], ct))
                .Throw().Value;
            read.Should().ContainSingle();
            read[0].Key.Should().Be("/s3/clusters/it/config");
            Encoding.UTF8.GetString(Convert.FromBase64String(read[0].ValueB64))
                .Should().Be("""{"nodes":1}""");
            (await SettingsClient.DeleteAsync(channel3, fakeUrl, ["/s3/clusters/it/"], ct))
                .Throw().Value.Should().Be(1);
            env.Fake.Settings.Should().NotContainKey("/s3/clusters/it/config");

            using var anonymous = CreateFakeClient(env);
            using (var response = await anonymous.PostAsync(
                       $"{fakeUrl}/api/s3worker/settings",
                       new StringContent("""{"prefixes":["/s3worker/"]}""", Encoding.UTF8, "application/json"), ct))
                response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            using var adminOnFake = CreateFakeClient(env, env.AdminCertPem, env.AdminKeyPem);
            using (var response = await adminOnFake.PostAsync(
                       $"{fakeUrl}/api/s3worker/settings",
                       new StringContent("""{"prefixes":["/s3worker/"]}""", Encoding.UTF8, "application/json"), ct))
                response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    private static HttpClient CreateFakeClient(
        S3WorkerIntegrationEnvironment env, string? certPem = null, string? keyPem = null)
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                {
                    using var ca = TlsMaterial.LoadPem(env.CaPem);
                    return TlsChain.ValidateChain(cert, ca);
                },
            },
        };
        if (certPem is not null && keyPem is not null)
            handler.SslOptions.ClientCertificates = new X509CertificateCollection
            {
                TlsMaterial.LoadPemPair(certPem, keyPem),
            };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
    }
}
