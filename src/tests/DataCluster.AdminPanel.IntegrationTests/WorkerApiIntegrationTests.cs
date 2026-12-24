using DataCluster.AdminPanel.Api.Operations;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using DataCluster.AdminPanel.Etcd;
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
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem);
            var discovery = new DiscoveryStore();
            discovery.Replace([new WorkerEndpoint("etcd-node-1", agent.Url, 1759330000)]);

            var settings = new PanelSettingsStore();
            var settingsRefresher = new PanelSettingsRefresher(
                fixture.NewGateway(), settings,
                Options.Create(new EtcdOptions { Endpoints = [fixture.Endpoint] }),
                NullLogger<PanelSettingsRefresher>.Instance);
            (await settingsRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeTrue();

            var store = new SnapshotStore();
            var snapshotRefresher = new SnapshotRefresher(
                fixture.NewGateway(), new AlertEngine([new WorkerApiUnreachableRule()]), store, new EtcdNodeHealthStore(), discovery,
                Options.Create(new EtcdOptions { Endpoints = [fixture.Endpoint] }),
                TimeProvider.System, NullLogger<SnapshotRefresher>.Instance);
            (await snapshotRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeTrue();

            var material = new WorkerTlsMaterial(
                Options.Create(new ApiTlsOptions
                {
                    ClientCert = fixture.ClientCertPem,
                    ClientKey = fixture.ClientKeyPem,
                    ClientCaPem = fixture.CaPem,
                }),
                NullLogger<WorkerTlsMaterial>.Instance);
            var services = new ServiceCollection();
            services.AddHttpClient(WorkerApiGateway.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new WorkerTlsHandler(material));
            await using var provider = services.BuildServiceProvider();
            var gateway = new WorkerApiGateway(
                Options.Create(new WorkerApiOptions()), provider.GetRequiredService<IHttpClientFactory>(), discovery);

            var restart = await gateway.SendToAsync(
                "etcd-node-1", HttpMethod.Post, "/api/restart", null, "ops", TestContext.Current.CancellationToken);
            restart.StatusCode.Should().Be(202);

            var effective = await gateway.SendAsync(
                HttpMethod.Get, "/api/config", null, null, TestContext.Current.CancellationToken);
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
            var wrongCall = () => wrongGateway.SendToAsync(
                "etcd-node-1", HttpMethod.Post, "/api/restart", null, null, TestContext.Current.CancellationToken);
            await wrongCall.Should().ThrowAsync<WorkerApiUnavailableException>();

            // Пустой последний список discovery → мутации 503 + critical-алерт target etcdnode.
            discovery.Replace([]);
            (await snapshotRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeTrue();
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
