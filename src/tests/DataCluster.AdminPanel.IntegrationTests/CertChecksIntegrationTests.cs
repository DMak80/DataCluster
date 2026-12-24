using DataCluster.AdminPanel.Api.Certs;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Etcd;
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
            var settings = new PanelSettingsStore();
            var settingsRefresher = new PanelSettingsRefresher(
                fixture.NewGateway(), settings,
                Options.Create(new EtcdOptions { Endpoints = [fixture.Endpoint] }),
                NullLogger<PanelSettingsRefresher>.Instance);
            (await settingsRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeTrue();

            var store = new SnapshotStore();
            var snapshotRefresher = new SnapshotRefresher(
                fixture.NewGateway(), new AlertEngine([]), store, new EtcdNodeHealthStore(),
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
            var service = new CertificateCheckService(store, material, TimeProvider.System);
            service.Check().Should().OnlyContain(c => c.Valid);

            await fixture.DeleteKeyAsync("/workers/api_tls/clients/adminpanel", TestContext.Current.CancellationToken);
            (await settingsRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeTrue();
            (await snapshotRefresher.RefreshOnceAsync(TestContext.Current.CancellationToken)).IsSuccess.Should().BeTrue();

            var checks = service.Check();
            checks.Should().Contain(c => c.Name == "adminpanel" && !c.Valid);
            checks.Should().Contain(c => c.Name == "etcdnode" && c.Valid);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
