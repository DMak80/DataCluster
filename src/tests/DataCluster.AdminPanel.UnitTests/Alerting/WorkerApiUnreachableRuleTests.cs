using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerApiUnreachableRuleTests
{
    [Fact]
    public void NoLiveKeys_CriticalTargetEtcdNode()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with { WorkerEndpoints = [] };

        var alert = new WorkerApiUnreachableRule().Evaluate(snapshot, new AlertContext(null, at, 3)).Single();

        alert.Id.Should().Be("worker-api-unreachable:etcdnode");
        alert.Severity.Should().Be(AlertSeverity.Critical);
    }
}
