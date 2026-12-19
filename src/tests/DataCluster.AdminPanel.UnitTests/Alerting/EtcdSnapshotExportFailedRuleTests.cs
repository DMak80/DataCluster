using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdSnapshotExportFailedRuleTests
{
    [Fact]
    public void FailedState_CriticalWithError()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            SnapshotExport = new EtcdSnapshotExportInfo("FAILED", null, null, null, null, 60, "s3 down"),
        };

        var alert = new EtcdSnapshotExportFailedRule().Evaluate(snapshot, new AlertContext(null, at, 3)).Single();

        alert.Severity.Should().Be(AlertSeverity.Critical);
        alert.Message.Should().Contain("s3 down");
    }
}
