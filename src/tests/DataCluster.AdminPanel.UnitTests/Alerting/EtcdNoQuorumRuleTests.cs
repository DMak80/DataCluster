using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdNoQuorumRuleTests
{
    [Fact]
    public void QuorumSuspected_Critical()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            EtcdStatus = TestSnapshots.HealthyEtcd(at) with { QuorumSuspected = true },
        };

        var alerts = new EtcdNoQuorumRule().Evaluate(snapshot, new AlertContext(null, at, 3)).ToList();

        alerts.Should().ContainSingle().Which.Severity.Should().Be(AlertSeverity.Critical);
    }
}
