using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdSnapshotExportStaleRuleTests
{
    [Fact]
    public void OlderThanOneInterval_Warning()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            SnapshotExport = new EtcdSnapshotExportInfo(
                "OK", at.AddMinutes(-61).ToUnixTimeSeconds(), null, null, null, 60, null),
        };

        var alerts = new EtcdSnapshotExportStaleRule().Evaluate(snapshot, new AlertContext(null, at, 3)).ToList();

        alerts.Should().ContainSingle().Which.Severity.Should().Be(AlertSeverity.Warning);
    }
}
