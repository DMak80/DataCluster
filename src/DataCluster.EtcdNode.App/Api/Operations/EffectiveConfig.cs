namespace DataCluster.EtcdNode.App.Api.Operations;

// Эффективный конфиг установки (arch/etcdnode/07-api.md §1 GET /api/config): read-only,
// БЕЗ секретов/TLS/endpoints (секция Api/TLS, Docker Tls/Ssh,
// S3 CA-бандл наружу не выходит); поле source=env — значения
// применяются рестартом воркера. Панель отдаёт это как есть через on-demand
// прокси GET /api/workers/{worker}/effective-config.
public static class EtcdNodeEffectiveConfig
{
    public static object From(EtcdNodeOptions o) => new
    {
        source = "env",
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
            advertisedHost = o.Docker.AdvertisedHost,
            portRange = new
            {
                from = o.Docker.PortRange.From,
                to = o.Docker.PortRange.To,
            },
            images = new
            {
                etcdNode = o.Docker.Images.EtcdNode,
            },
        },
    };
}
