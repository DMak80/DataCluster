using DataCluster.Shared.Core.HealthChecks;

namespace DataCluster.AdminPanel.Etcd;

/// <summary>
/// Чек живости etcd-цикла по состоянию refresher. Регистрируется без тега live:
/// /api/healthz — liveness самой панели.
/// </summary>
public sealed class EtcdHealthCheck(SnapshotRefresher service)
    : HealthCheckAbstract<SnapshotRefresher>(service);
