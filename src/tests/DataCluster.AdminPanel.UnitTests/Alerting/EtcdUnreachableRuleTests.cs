using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdUnreachableRuleTests
{
    [Fact]
    public void ThresholdTwo_Critical()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            EtcdStatus = TestSnapshots.HealthyEtcd(at) with { ConsecutiveFailures = 2 },
        };

        var alerts = new EtcdUnreachableRule().Evaluate(snapshot, new AlertContext(null, at, 3)).ToList();

        alerts.Should().ContainSingle().Which.Id.Should().Be("etcd-unreachable:etcd");
        alerts.Single().Severity.Should().Be(AlertSeverity.Critical);
    }
}
