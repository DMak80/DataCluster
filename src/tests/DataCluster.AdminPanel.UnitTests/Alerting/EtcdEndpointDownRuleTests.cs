using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdEndpointDownRuleTests
{
    [Fact]
    public void PerUnreachableEndpoint_Warning()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            EtcdStatus = TestSnapshots.HealthyEtcd(at, alive: 1, total: 3),
        };

        var alerts = new EtcdEndpointDownRule().Evaluate(snapshot, new AlertContext(null, at, 3)).ToList();

        alerts.Should().HaveCount(2);
        alerts.Should().OnlyContain(a => a.Severity == AlertSeverity.Warning && a.Kind == "etcd-endpoint-down");
    }
}
