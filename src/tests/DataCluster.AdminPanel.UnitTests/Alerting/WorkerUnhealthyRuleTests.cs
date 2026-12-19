using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerUnhealthyRuleTests
{
    [Fact]
    public void DegradedInstance_WarningTargetEtcdNode()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            WorkerEndpoints = [new WorkerEndpoint("etcd-node-1", "https://n:8080", 1)],
            WorkerHealth = [new WorkerHealth("etcd-node-1", "https://n:8080", WorkerHealthStatus.Degraded, at, "503")],
        };

        var alert = new WorkerUnhealthyRule().Evaluate(snapshot, new AlertContext(null, at, 3)).Single();

        alert.Target.Should().Be("etcdnode");
        alert.Severity.Should().Be(AlertSeverity.Warning);
    }

    [Fact]
    public void HealthForMissingEndpoint_DoesNotAlert()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            WorkerEndpoints = [],
            WorkerHealth = [new WorkerHealth("gone", "https://gone:8080", WorkerHealthStatus.Unreachable, at, "timeout")],
        };

        new WorkerUnhealthyRule().Evaluate(snapshot, new AlertContext(null, at, 3)).Should().BeEmpty();
    }
}
