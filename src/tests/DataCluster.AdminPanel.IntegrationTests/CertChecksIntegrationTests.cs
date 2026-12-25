using DataCluster.AdminPanel.Api.Certs;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.IntegrationTests;

public class CertChecksIntegrationTests(EtcdContainerFixture fixture) : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task CertChecks_ReadOnly_GreenThenRedOnMissingClientCert()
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
                data, new AlertEngine([]), store, new EtcdNodeHealthStore(), discovery,
                Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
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
            var service = new CertificateCheckService(store, material, TimeProvider.System);
            service.Check().Should().OnlyContain(c => c.Valid);

            var withoutOwn = new WorkerTlsMaterial(
                Options.Create(new ApiTlsOptions { ClientCaPem = fixture.CaPem }),
                NullLogger<WorkerTlsMaterial>.Instance);
            var redService = new CertificateCheckService(store, withoutOwn, TimeProvider.System);
            var checks = redService.Check();
            checks.Should().Contain(c => c.Name == "adminpanel" && !c.Valid
                && c.Reason == "own client certificate is missing in env");
            checks.Should().Contain(c => c.Name == "etcdnode" && c.Valid);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
