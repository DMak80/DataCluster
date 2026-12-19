using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdAlarmRuleTests
{
    [Fact]
    public void PerAlarm_CriticalWithMemberAndType()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            EtcdStatus = TestSnapshots.HealthyEtcd(at) with
            {
                Alarms = [new EtcdAlarm(42, EtcdAlarmType.NoSpace)],
            },
        };

        var alert = new EtcdAlarmRule().Evaluate(snapshot, new AlertContext(null, at, 3)).Single();

        alert.Severity.Should().Be(AlertSeverity.Critical);
        alert.Target.Should().Be("42:nospace");
    }
}
