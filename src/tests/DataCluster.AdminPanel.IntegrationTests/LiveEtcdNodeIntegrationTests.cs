using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Discovery;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>Живой контур панели с настоящим контейнером EtcdNode: данные через
/// /api/admin-panel/*, discovery, redaction реального ответа keys и сохранение
/// последнего списка при остановке агента.</summary>
public sealed class LiveEtcdNodeIntegrationTests(LiveEtcdNodeFixture fixture)
    : IClassFixture<LiveEtcdNodeFixture>
{
    private const string ServerCertKey = "/workers/api_tls/etcdnode";
    private const string PanelClientKey = "/workers/api_tls/clients/adminpanel";

    [Fact]
    public async Task Panel_RealEtcdNode_DataViaApi_DiscoveryLive_Redaction_KeepsLastList()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            // 1. Входные точки из env, discovery по живому агенту, настройки и снапшот.
            await using var factory = new LivePanelFactory(fixture);
            await factory.EnsureRefreshedAsync(ct);

            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
            });
            var login = await client.PostAsJsonAsync(
                "/api/auth/login", new { password = LiveEtcdNodeFixture.PanelPassword }, ct);
            login.StatusCode.Should().Be(HttpStatusCode.NoContent);

            // 2. /api/workers, /api/etcd, /api/overview и effective-config.
            var workers = await client.GetAsync("/api/workers", ct);
            workers.StatusCode.Should().Be(HttpStatusCode.OK);
            using (var workersJson = JsonDocument.Parse(await workers.Content.ReadAsStringAsync(ct)))
            {
                var instances = workersJson.RootElement.GetProperty("workers")[0].GetProperty("instances");
                instances.GetArrayLength().Should().BeGreaterThan(0);
                instances.EnumerateArray().Should().Contain(e =>
                    e.GetProperty("instance").GetString() == fixture.NodeName
                    && e.GetProperty("url").GetString() == fixture.AgentUrl);
            }

            var etcd = await client.GetAsync("/api/etcd", ct);
            etcd.StatusCode.Should().Be(HttpStatusCode.OK);
            using (var etcdJson = JsonDocument.Parse(await etcd.Content.ReadAsStringAsync(ct)))
            {
                etcdJson.RootElement.TryGetProperty("members", out _).Should().BeTrue();
                etcdJson.RootElement.TryGetProperty("endpoints", out _).Should().BeTrue();
            }

            var overview = await client.GetAsync("/api/overview", ct);
            overview.StatusCode.Should().Be(HttpStatusCode.OK);

            var effective = await client.GetAsync("/api/workers/etcdnode/effective-config", ct);
            effective.StatusCode.Should().Be(HttpStatusCode.OK);
            (await effective.Content.ReadAsStringAsync(ct)).Should().Contain("\"source\":\"etcd\"");

            // 3. Redaction реального ответа /api/admin-panel/keys.
            using var admin = fixture.CreateAdminPanelApiClient();
            var keysBody = JsonSerializer.Serialize(new { prefixes = new[] { ServerCertKey, PanelClientKey } });
            var keys = await admin.PostAsync("/api/admin-panel/keys",
                new StringContent(keysBody, Encoding.UTF8, "application/json"), ct);
            keys.StatusCode.Should().Be(HttpStatusCode.OK);
            var rawKeys = await keys.Content.ReadAsStringAsync(ct);
            using (var keysJson = JsonDocument.Parse(rawKeys))
            {
                var items = keysJson.RootElement.GetProperty("items");
                items.EnumerateArray().Should().HaveCount(2);

                var byKey = items.EnumerateArray().ToDictionary(
                    e => e.GetProperty("key").GetString()!,
                    e => e.GetProperty("value_b64").GetString()!);
                byKey.Keys.Should().BeEquivalentTo(new[] { ServerCertKey, PanelClientKey });

                using var serverDoc = JsonDocument.Parse(
                    Encoding.UTF8.GetString(Convert.FromBase64String(byKey[ServerCertKey])));
                var server = serverDoc.RootElement;
                server.TryGetProperty("key_pem", out _).Should().BeFalse();
                server.TryGetProperty("client_ca_key_pem", out _).Should().BeFalse();
                server.TryGetProperty("cert_pem", out _).Should().BeTrue();
                server.TryGetProperty("client_ca_pem", out _).Should().BeTrue();

                using var panelDoc = JsonDocument.Parse(
                    Encoding.UTF8.GetString(Convert.FromBase64String(byKey[PanelClientKey])));
                panelDoc.RootElement.TryGetProperty("key_pem", out _).Should().BeTrue();
                panelDoc.RootElement.TryGetProperty("cert_pem", out _).Should().BeTrue();
            }

            rawKeys.Should().NotContain(fixture.ServerKeyPem);
            rawKeys.Should().NotContain(fixture.CaKeyPem);

            // 4. Остановка агента: discovery-опрос неуспешен, последний список сохранён.
            var store = factory.Services.GetRequiredService<IDiscoveryStore>();
            var before = store.Current.Should().ContainSingle().Subject;
            await fixture.StopAgentAsync();
            var failed = await factory.Services.GetRequiredService<DiscoveryPoller>().PollOnceAsync(ct);
            failed.IsSuccess.Should().BeFalse();
            store.Current.Should().ContainSingle().Which.Should().Be(before);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
