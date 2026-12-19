using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests;

public class AlertCatalogTests
{
    [Fact]
    public void Exact_NineKinds()
    {
        IReadOnlyList<IAlertRule> rules =
        [
            new EtcdUnreachableRule(),
            new EtcdNoQuorumRule(),
            new EtcdEndpointDownRule(),
            new EtcdAlarmRule(),
            new SnapshotStaleRule(),
            new EtcdSnapshotExportFailedRule(),
            new EtcdSnapshotExportStaleRule(),
            new WorkerApiUnreachableRule(),
            new WorkerUnhealthyRule(),
        ];

        rules.Should().HaveCount(9);
        rules.Select(r => r.Kind).Should().OnlyHaveUniqueItems();
        rules.Select(r => r.Kind).Should().BeEquivalentTo(
        [
            "etcd-unreachable", "etcd-no-quorum", "etcd-endpoint-down", "etcd-alarm",
            "snapshot-stale", "etcd-snapshot-export-failed", "etcd-snapshot-export-stale",
            "worker-api-unreachable", "worker-unhealthy",
        ]);
    }
}
