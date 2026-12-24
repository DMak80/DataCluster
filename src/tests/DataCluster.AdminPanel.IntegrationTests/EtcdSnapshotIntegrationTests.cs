using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Etcd;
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
        var store = new SnapshotStore();
        var discovery = new DiscoveryStore();
        discovery.Replace([new WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1)]);
        var refresher = new SnapshotRefresher(
            fixture.NewGateway(),
            new AlertEngine([]),
            store,
            new EtcdNodeHealthStore(),
            discovery,
            Options.Create(new EtcdOptions { Endpoints = [fixture.Endpoint] }),
            TimeProvider.System,
            NullLogger<SnapshotRefresher>.Instance);

        try
        {
            var result = await refresher.RefreshOnceAsync(TestContext.Current.CancellationToken);

            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            var snapshot = store.Current!;
            snapshot.Domain!.DeclaredNodes.Should().Be(3);
            snapshot.Domain.Nodes.Should().HaveCount(3);
            snapshot.WorkerEndpoints.Should().ContainSingle(e => e.InstanceId == "etcd-node-1");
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
