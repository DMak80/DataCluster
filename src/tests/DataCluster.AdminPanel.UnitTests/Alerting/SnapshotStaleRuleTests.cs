using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class SnapshotStaleRuleTests
{
    [Fact]
    public void OlderThanThreeIntervals_Warning()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at);

        var fresh = new SnapshotStaleRule().Evaluate(snapshot, new AlertContext(null, at.AddSeconds(6), 3)).ToList();
        var stale = new SnapshotStaleRule().Evaluate(snapshot, new AlertContext(null, at.AddSeconds(10), 3)).ToList();

        fresh.Should().BeEmpty();
        stale.Should().ContainSingle().Which.Severity.Should().Be(AlertSeverity.Warning);
    }
}
