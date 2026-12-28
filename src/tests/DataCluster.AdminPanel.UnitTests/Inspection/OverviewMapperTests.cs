using DataCluster.AdminPanel.Api.Inspection;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.UnitTests;

public class OverviewMapperTests
{
    [Fact]
    public void Maps_EtcdOnlySnapshot()
    {
        var at = new DateTimeOffset(2026, 8, 22, 12, 0, 0, TimeSpan.Zero);
        var snapshot = TestSnapshots.Healthy(at) with
        {
            WorkerEndpoints = [new WorkerEndpoint("etcd-node-1", "https://n:8080", 1)],
            WorkerHealth = [new WorkerHealth("etcd-node-1", "https://n:8080", WorkerHealthStatus.Healthy, at, null)],
            Alerts = [new Alert("etcd-unreachable:etcd", AlertSeverity.Critical, "etcd-unreachable", "etcd", "m", null, null, "h", AlertRemedy.OperatorRunbook, "a")],
        };

        var dto = OverviewMapper.Map(snapshot, at.AddSeconds(2), 3);

        dto.DeclaredNodes.Should().Be(3);
        dto.ManagedNodes.Should().Be(3);
        dto.Etcd.Reachable.Should().BeTrue();
        dto.Leader.Should().Be("42");
        dto.Workers.Should().ContainSingle().Which.Health.Should().Be("healthy");
        dto.AlertsCritical.Should().Be(1);
        dto.Stale.Should().BeFalse();
    }

    [Fact]
    public void Stale_AfterThreeIntervals()
    {
        var at = DateTimeOffset.UtcNow;
        var dto = OverviewMapper.Map(TestSnapshots.Healthy(at), at.AddSeconds(10), 3);

        dto.Stale.Should().BeTrue();
        dto.IntervalSeconds.Should().Be(3);
    }

    [Fact]
    public void Map_IncludesS3Summary()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            S3Clusters =
            [
                Cluster("backups", ("east1", "RUNNING"), ("west1", "RUNNING")),
                Cluster("media", ("east1", "PROVISIONING")),
            ],
            Alerts =
            [
                new Alert("s3-node-not-running:media", AlertSeverity.Critical, "s3-node-not-running", "media",
                    "m", null, null, "h", AlertRemedy.OperatorRunbook, "a"),
                new Alert("s3-connectivity-degraded:backups", AlertSeverity.Warning, "s3-connectivity-degraded", "backups",
                    "m", null, null, "h", AlertRemedy.OperatorRunbook, "a"),
                new Alert("worker-api-unreachable:s3worker", AlertSeverity.Critical, "worker-api-unreachable", "s3worker",
                    "m", null, null, "h", AlertRemedy.OperatorRunbook, "a"),
                new Alert("worker-api-unreachable:etcdnode", AlertSeverity.Critical, "worker-api-unreachable", "etcdnode",
                    "m", null, null, "h", AlertRemedy.OperatorRunbook, "a"),
            ],
        };

        var dto = OverviewMapper.Map(snapshot, at, 3);

        dto.S3.ClustersTotal.Should().Be(2);
        dto.S3.NodesTotal.Should().Be(3);
        dto.S3.NodesRunning.Should().Be(2);
        dto.S3.AlertsCritical.Should().Be(2);
        dto.S3.AlertsWarning.Should().Be(1);
    }

    private static S3ClusterInfo Cluster(string name, params (string Name, string State)[] nodes)
        => new(
            name, "ACTIVE", "owns3", nodes.Length, false, null, [], 1000, null,
            [.. nodes.Select(n => new S3NodeInfo(n.Name, n.State, null, null, null, null, false))],
            [], [], null, null, 0);
}
