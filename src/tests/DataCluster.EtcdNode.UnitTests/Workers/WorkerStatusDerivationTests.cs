using DataCluster.EtcdNode.Core.Workers;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Чистые правила статуса по давности отметки и наблюдаемого лидера
// (arch/etcdnode/processes/enums.md §10, 12-worker-coordination.md §3).
public class WorkerStatusDerivationTests
{
    [Fact]
    public void Derive_AtAndBetweenThresholds_ReturnsActiveStaleUnreachable()
    {
        WorkerStatus.Derive(30, 30, 90).Should().Be("ACTIVE");
        WorkerStatus.Derive(31, 30, 90).Should().Be("STALE");
        WorkerStatus.Derive(90, 30, 90).Should().Be("STALE");
        WorkerStatus.Derive(91, 30, 90).Should().Be("UNREACHABLE");
    }

    [Fact]
    public void BuildItems_ChoosesOldestActiveLeaderClaim_TieByInstanceOrdinal()
    {
        var heartbeats = new Dictionary<string, WorkerHeartbeat>(StringComparer.Ordinal)
        {
            ["b"] = new WorkerHeartbeat("https://b:8080", true, 100, 101),
            ["a"] = new WorkerHeartbeat("https://a:8080", true, 100, 102),
            ["c"] = new WorkerHeartbeat("https://c:8080", true, 101, 103),
            ["d"] = new WorkerHeartbeat("https://d:8080", true, 50, 120),
        };

        var items = WorkerCoordinationRules.BuildItems(heartbeats, 120, 30, 90);

        items.Select(i => i.Instance).Should().Equal("a", "b", "c", "d");
        items.Select(i => i.Status).Should().Equal("ACTIVE", "ACTIVE", "ACTIVE", "STALE");
        items.Select(i => i.Leader).Should().Equal(true, false, false, false);
        items.Select(i => i.Address).Should().Equal(
            "https://a:8080", "https://b:8080", "https://c:8080", "https://d:8080");
        items.Select(i => i.LastSeenUnix).Should().Equal(100, 100, 101, 50);
    }

    [Fact]
    public void BuildItems_NoActiveClaimants_AllLeadersFalse_AndSortedByInstanceOrdinal()
    {
        var heartbeats = new Dictionary<string, WorkerHeartbeat>(StringComparer.Ordinal)
        {
            ["z"] = new WorkerHeartbeat("https://z:8080", false, 100, 101),
            ["a"] = new WorkerHeartbeat("https://a:8080", true, 10, 120),
        };

        var items = WorkerCoordinationRules.BuildItems(heartbeats, 120, 30, 90);

        items.Select(i => i.Instance).Should().Equal("a", "z");
        items.Select(i => i.Status).Should().Equal("UNREACHABLE", "ACTIVE");
        items.Select(i => i.Leader).Should().Equal(false, false);
        items.Select(i => i.LastSeenUnix).Should().Equal(10, 100);
    }
}
