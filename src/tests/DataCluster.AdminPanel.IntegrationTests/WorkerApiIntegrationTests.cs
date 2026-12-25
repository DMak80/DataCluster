using DataCluster.AdminPanel.Api.Operations;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.IntegrationTests;

public class WorkerApiIntegrationTests(EtcdContainerFixture fixture) : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task PanelCallsAgent_WithOwnClientCertFromEnv_AndReturns503_WhenDiscoveryEmpty()
    {
        try
        {
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));
            var discovery = new DiscoveryStore();
            discovery.Replace([new WorkerEndpoint(EtcdContainerFixture.ManagedNodeName, agent.Url, 1759330000)]);

            using var provider = PanelApiTestKit.Provider(fixture.ClientCertPem, fixture.ClientKeyPem, fixture.CaPem);
            var gateway = PanelApiTestKit.Gateway(discovery, provider);
            var data = new AdminPanelDataGateway(gateway);
            var settings = new PanelSettingsStore();
            var settingsRefresher = new PanelSettingsRefresher(
                data, settings,
                Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
                NullLogger<PanelSettingsRefresher>.Instance);
            (await settingsRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeTrue();

            var store = new SnapshotStore();
            var snapshotRefresher = new SnapshotRefresher(
                data, new AlertEngine([new WorkerApiUnreachableRule()]), store, new EtcdNodeHealthStore(), discovery,
                Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
                TimeProvider.System, NullLogger<SnapshotRefresher>.Instance);
            (await snapshotRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeTrue();

            var put = await gateway.SendAsync(
                HttpMethod.Put, "/api/admin-panel/config", new { nodes = 2 }, null,
                TestContext.Current.CancellationToken);
            put.StatusCode.Should().Be(200);
            agent.AdminPanel.LastConfigBody.Should().Be("""{"nodes":2}""");
            agent.AdminPanel.Routes.Should().Contain("PUT /api/admin-panel/config");

            var effective = await gateway.SendAsync(
                HttpMethod.Get, "/api/admin-panel/config", null, null, TestContext.Current.CancellationToken);
            effective.StatusCode.Should().Be(200);
            effective.Body.Should().Contain("\"source\":\"etcd\"");

            // Чужой клиентский серт: агент отвергает mTLS, HTTP-фоллбека нет.
            var (otherCa, otherKey) = TestPki.GenerateCa();
            var (otherCert, otherClientKey) = TestPki.Issue(otherCa, otherKey, "adminpanel", TestPki.ClientAuth);
            var wrongMaterial = new WorkerTlsMaterial(
                Options.Create(new ApiTlsOptions
                {
                    ClientCert = otherCert,
                    ClientKey = otherClientKey,
                    ClientCaPem = fixture.CaPem,
                }),
                NullLogger<WorkerTlsMaterial>.Instance);
            var wrongServices = new ServiceCollection();
            wrongServices.AddHttpClient(WorkerApiGateway.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new WorkerTlsHandler(wrongMaterial));
            await using var wrongProvider = wrongServices.BuildServiceProvider();
            var wrongGateway = new WorkerApiGateway(
                Options.Create(new WorkerApiOptions()), wrongProvider.GetRequiredService<IHttpClientFactory>(), discovery);
            var wrongCall = () => wrongGateway.SendAsync(
                HttpMethod.Get, "/api/admin-panel/config", null, null, TestContext.Current.CancellationToken);
            await wrongCall.Should().ThrowAsync<WorkerApiUnavailableException>();

            // Пустой последний список discovery → API недоступен: тик неуспешен, но алерт target etcdnode.
            discovery.Replace([]);
            (await snapshotRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeFalse();
            store.Current!.Alerts.Should().Contain(a => a.Id == "worker-api-unreachable:etcdnode");

            var commands = new WorkerCommands(gateway);
            var unavailable = await commands.EffectiveConfigAsync(TestContext.Current.CancellationToken);
            unavailable.IsSuccess.Should().BeFalse();
            unavailable.Error.Should().BeOfType<WorkerApiUnavailableException>();
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
