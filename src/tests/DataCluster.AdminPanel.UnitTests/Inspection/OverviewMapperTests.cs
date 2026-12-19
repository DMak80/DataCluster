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
}
