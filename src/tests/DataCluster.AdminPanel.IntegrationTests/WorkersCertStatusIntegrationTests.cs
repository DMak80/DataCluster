using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Discovery;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>Интеграция GET /api/workers: целевой серт инстанса и статусы по отпечаткам.</summary>
public class WorkersCertStatusIntegrationTests(EtcdContainerFixture fixture)
    : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task GetWorkers_UsesPerInstanceTargetForManaged_AndCommonForSeedExternal()
    {
        try
        {
            var managedApplied = EtcdContainerFixture.ManagedNodeNameAt(0);
            var managedCertError = EtcdContainerFixture.ManagedNodeNameAt(1);
            var managedWithoutCert = EtcdContainerFixture.ManagedNodeNameAt(2);
            var (nodeCertPem, nodeKeyPem) = TestPki.Issue(
                fixture.CaPem, fixture.CaKeyPem, managedApplied, TestPki.ServerAuth);
            var (certErrorCertPem, certErrorKeyPem) = TestPki.Issue(
                fixture.CaPem, fixture.CaKeyPem, managedCertError, TestPki.ServerAuth);

            var backend = new FakeAdminPanelBackend(fixture.Keys);
            backend.Keys[$"/workers/api_tls/servers/etcdnode/{managedApplied}"] = JsonSerializer.Serialize(new
            {
                cert_pem = nodeCertPem,
                key_pem = nodeKeyPem,
                updated_unix = 1759330000L,
                updated_by = "etcdnode",
            });
            backend.Keys[$"/workers/api_tls/servers/etcdnode/{managedCertError}"] = JsonSerializer.Serialize(new
            {
                cert_pem = certErrorCertPem,
                key_pem = certErrorKeyPem,
                updated_unix = 1759330000L,
                updated_by = "etcdnode",
            });

            var nodeThumbprint = Thumbprint(nodeCertPem);
            var certErrorThumbprint = Thumbprint(certErrorCertPem);
            var commonThumbprint = Thumbprint(fixture.ServerCertPem);

            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, backend);
            await using var factory = new PanelFactory(agent.Url, fixture);
            var ct = TestContext.Current.CancellationToken;
            factory.Services.GetRequiredService<IDiscoveryStore>().Replace([
                new WorkerEndpoint(managedApplied, agent.Url, 1759330000, nodeThumbprint),
                new WorkerEndpoint(managedCertError, agent.Url, 1759330000, commonThumbprint),
                new WorkerEndpoint(managedWithoutCert, agent.Url, 1759330000, commonThumbprint),
                new WorkerEndpoint("etcd-seed", agent.Url, 1759330000, commonThumbprint),
                new WorkerEndpoint("etcd1", agent.Url, 1759330000, nodeThumbprint),
                new WorkerEndpoint("etcd2", agent.Url, 1759330000, null),
            ]);
            await factory.EnsureRefreshedAsync(ct);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
            });
            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct);
            login.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var response = await client.GetAsync("/api/workers", ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await response.Content.ReadAsStringAsync(ct);
            body.Should().NotContain("\"pending-restart\"");
            using var json = JsonDocument.Parse(body);
            var instances = json.RootElement.GetProperty("workers")[0].GetProperty("instances")
                .EnumerateArray()
                .ToDictionary(e => e.GetProperty("instance").GetString()!);

            instances[managedApplied].GetProperty("applyStatus").GetString().Should().Be("applied");
            instances[managedApplied].GetProperty("targetCertThumbprint").GetString().Should().Be(nodeThumbprint);
            instances[managedCertError].GetProperty("applyStatus").GetString().Should().Be("cert-error");
            instances[managedCertError].GetProperty("targetCertThumbprint").GetString().Should().Be(certErrorThumbprint);
            instances[managedWithoutCert].GetProperty("applyStatus").GetString().Should().Be("cert-error");
            instances[managedWithoutCert].GetProperty("targetCertThumbprint").ValueKind.Should().Be(JsonValueKind.Null);
            instances["etcd-seed"].GetProperty("applyStatus").GetString().Should().Be("applied");
            instances["etcd-seed"].GetProperty("targetCertThumbprint").GetString().Should().Be(commonThumbprint);
            instances["etcd1"].GetProperty("applyStatus").GetString().Should().Be("cert-error");
            instances["etcd1"].GetProperty("targetCertThumbprint").GetString().Should().Be(commonThumbprint);
            instances["etcd2"].GetProperty("applyStatus").GetString().Should().Be("unknown");
            instances["etcd2"].GetProperty("targetCertThumbprint").GetString().Should().Be(commonThumbprint);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    private static string Thumbprint(string pem)
    {
        using var certificate = X509Certificate2.CreateFromPem(pem);
        return Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();
    }
}
