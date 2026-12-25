using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.IntegrationTests;

public class EtcdSnapshotIntegrationTests(EtcdContainerFixture fixture)
    : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task Refresher_Reads_SeededEtcd()
    {
        try
        {
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));
            var store = new SnapshotStore();
            var discovery = new DiscoveryStore();
            discovery.Replace([new WorkerEndpoint(EtcdContainerFixture.ManagedNodeName, agent.Url, 1)]);
            using var provider = PanelApiTestKit.Provider(fixture.ClientCertPem, fixture.ClientKeyPem, fixture.CaPem);
            var gateway = PanelApiTestKit.Gateway(discovery, provider);
            var data = new AdminPanelDataGateway(gateway);
            var refresher = new SnapshotRefresher(
                data,
                new AlertEngine([]),
                store,
                new EtcdNodeHealthStore(),
                discovery,
                Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
                TimeProvider.System,
                NullLogger<SnapshotRefresher>.Instance);

            var result = await refresher.RefreshOnceAsync(TestContext.Current.CancellationToken);

            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            var snapshot = store.Current!;
            snapshot.Domain!.DeclaredNodes.Should().Be(3);
            snapshot.Domain.Nodes.Should().HaveCount(3);
            snapshot.Domain.Nodes.Should().OnlyContain(n =>
                n.NodeId.Length == 16 && n.NodeId.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));
            snapshot.Domain.Nodes.Should().Contain(n => n.NodeId == EtcdContainerFixture.ManagedNodeIds[0]);
            snapshot.WorkerEndpoints.Should().ContainSingle(e => e.InstanceId == EtcdContainerFixture.ManagedNodeName);
            snapshot.WorkerCerts.Should().Contain(e => e.Name == "etcdnode");
            snapshot.WorkerCerts.Should().Contain(e => e.Name == "adminpanel");
            snapshot.ApiClientServices.Should().Equal("adminpanel");
            snapshot.SnapshotExport!.State.Should().Be("OK");
            snapshot.ServerClientCaPem.Should().Be(fixture.CaPem);
            snapshot.ParseErrors.Should().BeEmpty();
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
