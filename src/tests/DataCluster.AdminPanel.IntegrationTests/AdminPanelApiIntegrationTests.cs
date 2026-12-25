using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Api;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DataCluster.AdminPanel.IntegrationTests;

public class AdminPanelApiIntegrationTests(EtcdContainerFixture fixture)
    : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task Panel_DataAndConfig_GoThroughAdminPanelApi_WithMtls()
    {
        try
        {
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));
            await using var factory = new PanelFactory(agent.Url, fixture);
            var ct = TestContext.Current.CancellationToken;
            await factory.EnsureRefreshedAsync(ct);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
            });
            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct);
            login.StatusCode.Should().Be(HttpStatusCode.NoContent);

            agent.AdminPanel.KeyRequests.Should().Contain(p => p.SequenceEqual(PanelKeyPrefixes.All));
            agent.AdminPanel.KeyRequests.Should().Contain(p =>
                p.SequenceEqual(new[] { "/settings/docker/network" }));
            agent.AdminPanel.Routes.Should().Contain("GET /api/admin-panel/cluster/members");
            agent.AdminPanel.Routes.Should().Contain("GET /api/admin-panel/cluster/alarms");
            agent.AdminPanel.Routes.Should().Contain("GET /api/admin-panel/cluster/maintenance");

            var workers = await client.GetAsync("/api/workers", ct);
            workers.StatusCode.Should().Be(HttpStatusCode.OK);
            using var workersJson = JsonDocument.Parse(await workers.Content.ReadAsStringAsync(ct));
            var worker = workersJson.RootElement.GetProperty("workers")[0];
            worker.GetProperty("apiClientServices").EnumerateArray()
                .Select(e => e.GetString()).Should().Contain("adminpanel");
            worker.GetProperty("certs").GetArrayLength().Should().BeGreaterThan(0);
            worker.GetProperty("targetCert").ValueKind.Should().NotBe(JsonValueKind.Null);

            var etcd = await client.GetAsync("/api/etcd", ct);
            etcd.StatusCode.Should().Be(HttpStatusCode.OK);
            using var etcdJson = JsonDocument.Parse(await etcd.Content.ReadAsStringAsync(ct));
            etcdJson.RootElement.GetProperty("members").EnumerateArray()
                .Select(e => e.GetProperty("name").GetString()).Should().Contain("etcd1");
            etcdJson.RootElement.GetProperty("endpoints").EnumerateArray()
                .Should().ContainSingle(e =>
                    e.GetProperty("url").GetString() == "http://etcd1:2379"
                    && e.GetProperty("reachable").GetBoolean());

            var put = await client.PutAsJsonAsync("/api/etcd/config", new { nodes = 2 }, ct);
            put.StatusCode.Should().Be(HttpStatusCode.OK);
            (await put.Content.ReadAsStringAsync(ct)).Should().Contain("\"nodes\":2");
            agent.AdminPanel.LastConfigBody.Should().Be("""{"nodes":2}""");
            agent.AdminPanel.Routes.Should().Contain("PUT /api/admin-panel/config");

            var effective = await client.GetAsync("/api/workers/etcdnode/effective-config", ct);
            effective.StatusCode.Should().Be(HttpStatusCode.OK);
            (await effective.Content.ReadAsStringAsync(ct)).Should().Contain("\"source\":\"etcd\"");
            agent.AdminPanel.Routes.Should().Contain("GET /api/admin-panel/config");

            var restart = await client.PostAsync($"/api/workers/etcdnode/{EtcdContainerFixture.ManagedNodeName}/restart", null, ct);
            restart.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
