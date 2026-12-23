namespace DataCluster.EtcdNode.App.Api.Operations;

// Эффективный конфиг установки (arch/etcdnode/07-api.md §1 GET /api/etcd/config): read-only,
// БЕЗ секретов/TLS/endpoints (секция Api/TLS, Docker Tls/Ssh,
// S3 CA-бандл наружу не выходит); source различает etcd (значения из
// /settings/**) и env-fallback (arch/etcdnode/07-api.md §2,
// 00-etcd-contract.md §5). Панель отдаёт это как есть через on-demand
// прокси GET /api/workers/{worker}/effective-config.
public static class EtcdNodeEffectiveConfig
{
    public static object From(EtcdNodeOptions o) => new
    {
        source = o.ConfigSource,
        thresholds = new
        {
            nodeBootSec = o.Thresholds.NodeBootSec,
            nodeDeadSec = o.Thresholds.NodeDeadSec,
            healthIntervalSec = o.Thresholds.HealthIntervalSec,
        },
        loops = new
        {
            scanIntervalSec = o.Loops.ScanIntervalSec,
            keepaliveSec = o.Loops.KeepaliveSec,
            watchdog = new
            {
                enabled = o.Loops.Watchdog.Enabled,
                multiplier = o.Loops.Watchdog.Multiplier,
                checkIntervalSec = o.Loops.Watchdog.CheckIntervalSec,
            },
        },
        nodeSnapshot = new
        {
            intervalMin = o.Snapshots.IntervalMin,
            minIntervalSec = o.Snapshots.MinIntervalSec,
            maintenanceIntervalMin = o.Snapshots.MaintenanceIntervalMin,
            retentionFiles = o.Snapshots.RetentionFiles,
            retentionObjects = o.Snapshots.RetentionObjects,
            retryIntervalSec = o.Snapshots.RetryIntervalSec,
            timeoutSec = o.Snapshots.TimeoutSec,
        },
        docker = new
        {
            mode = o.Docker.Mode,
            network = o.Docker.Network,
            images = new
            {
                etcdNode = o.Docker.Images.EtcdNode,
            },
        },
    };
}
