using System.Text.Json;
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

    [Fact]
    public async Task S3ProjectionKeys_AreReadWithoutSecretExposure()
    {
        try
        {
            var keys = new Dictionary<string, string>(fixture.Keys)
            {
                ["/s3/clusters/backups/config"] = """{"platform":"owns3","nodes":2,"created_unix":100}""",
                ["/s3/clusters/backups/secrets"] =
                    """{"root_user":"s3w-backups-root","root_password":"it-secret-pw","access_key":"it-access-key","secret_key":"it-secret-key"}""",
                ["/s3/clusters/backups/pki/ca_key_pem"] = "it-pki-secret",
            };
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem,
                new FakeAdminPanelBackend(keys));
            var store = new SnapshotStore();
            var discovery = new DiscoveryStore();
            discovery.Replace([new WorkerEndpoint(EtcdContainerFixture.ManagedNodeName, agent.Url, 1)]);
            using var provider = PanelApiTestKit.Provider(fixture.ClientCertPem, fixture.ClientKeyPem, fixture.CaPem);
            var gateway = PanelApiTestKit.Gateway(discovery, provider);
            var refresher = new SnapshotRefresher(
                new AdminPanelDataGateway(gateway),
                new AlertEngine([]),
                store,
                new EtcdNodeHealthStore(),
                discovery,
                Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
                TimeProvider.System,
                NullLogger<SnapshotRefresher>.Instance,
                new Channel1WorkerClient(gateway),
                new WorkerAddressSelector());

            var result = await refresher.RefreshOnceAsync(TestContext.Current.CancellationToken);

            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            agent.AdminPanel.KeyRequests.Should().Contain(r =>
                r.Any(p => p.Contains("/s3/clusters/", StringComparison.Ordinal)));
            agent.AdminPanel.KeyRequests.Should().NotContain(r => r.Any(p =>
                p.StartsWith("/workers/coordination/", StringComparison.Ordinal)
                || p.StartsWith("/workers/counts/", StringComparison.Ordinal)));
            var snapshot = store.Current!;
            snapshot.S3Clusters.Should().ContainSingle(c => c.Name == "backups"
                && c.RootUser == "s3w-backups-root");
            var serialized = JsonSerializer.Serialize(snapshot);
            serialized.Should().NotContain("it-secret-pw")
                .And.NotContain("it-access-key")
                .And.NotContain("it-secret-key")
                .And.NotContain("it-pki-secret");
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
