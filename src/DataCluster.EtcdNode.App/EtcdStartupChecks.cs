namespace DataCluster.EtcdNode.App;

/// <summary>
///     Тонкая обёртка над Core-предикатами (DataCluster.EtcdNode.Core.Etcd.SettingsValidation)
///     над EtcdNodeOptions: fail-fast валидации старта и live-обновлений
///     (arch/etcdnode/08-operability.md §5, 00-etcd-contract.md §5).
/// </summary>
internal static class EtcdNodeStartupChecks
{
    public static bool NodeName(EtcdNodeOptions o) => !string.IsNullOrWhiteSpace(o.NodeName);

    // AdvertiseUrl: непустой; https:// (mTLS-only) либо AllowInsecureHttp (WAF-тесты).
    public static bool AdvertiseUrl(EtcdNodeOptions o)
        => !string.IsNullOrWhiteSpace(o.Api.AdvertiseUrl)
           && (o.Api.Tls.AllowInsecureHttp
               || o.Api.AdvertiseUrl.StartsWith("https://", StringComparison.Ordinal));

    // Docker-топология (arch/etcdnode/04-placement.md): Plain → РОВНО один хост (мультихост — Swarm)
    // + непустая сеть контура; Swarm → SwarmManager.
    public static bool DockerTopology(EtcdNodeOptions o)
        => string.Equals(o.Docker.Mode, "Swarm", StringComparison.OrdinalIgnoreCase)
            ? !string.IsNullOrWhiteSpace(o.Docker.SwarmManager)
            : o.Docker.Hosts.Length == 1
              && !string.IsNullOrWhiteSpace(o.Docker.Hosts[0].Name)
              && !string.IsNullOrWhiteSpace(o.Docker.Hosts[0].Endpoint)
              && !string.IsNullOrWhiteSpace(o.Docker.Network);

    // Пороги: положительные; NodeBootSec ≤ 100 (Core-предикат).
    public static bool Thresholds(EtcdNodeOptions o)
        => DataCluster.EtcdNode.Core.Etcd.SettingsValidation.Thresholds(
            o.Thresholds.NodeBootSec, o.Thresholds.NodeDeadSec, o.Thresholds.HealthIntervalSec);

    // Параметры DR-слепков (arch/etcdnode/01-agent.md §3): положительные;
    // RetentionFiles ≥ 3 строго и ≤ RetentionObjects (RetentionObjects ≥ 1).
    public static bool NodeSnapshot(EtcdNodeOptions o)
        => DataCluster.EtcdNode.Core.Etcd.SettingsValidation.Snapshots(
            o.Snapshots.IntervalMin, o.Snapshots.MinIntervalSec,
            o.Snapshots.RetryIntervalSec, o.Snapshots.TimeoutSec,
            o.Snapshots.RetentionFiles, o.Snapshots.RetentionObjects,
            o.Snapshots.MaintenanceIntervalMin);

    // Интервалы циклов и watchdog: положительные (Core-предикат).
    public static bool Loops(EtcdNodeOptions o)
        => DataCluster.EtcdNode.Core.Etcd.SettingsValidation.Loops(
            o.Loops.ScanIntervalSec, o.Loops.KeepaliveSec,
            o.Loops.Watchdog.Multiplier, o.Loops.Watchdog.CheckIntervalSec);

    // Watchdog-гард: тики быстрых циклов чаще порога сноса (Core-предикат).
    public static bool WatchdogGuard(EtcdNodeOptions o)
        => DataCluster.EtcdNode.Core.Etcd.SettingsValidation.WatchdogGuard(
            o.Loops.ScanIntervalSec, o.Loops.KeepaliveSec,
            o.Loops.Watchdog.Multiplier, o.Loops.Watchdog.CheckIntervalSec);

    // Пороги живости воркеров: 0 < activeSec < unreachableSec (Core-предикат).
    public static bool WorkerLiveness(EtcdNodeOptions o)
        => DataCluster.EtcdNode.Core.Etcd.SettingsValidation.WorkerLiveness(
            o.Workers.ActiveSec, o.Workers.UnreachableSec);

    public static void EnsureValid(EtcdNodeOptions o) => EnsureCommon(o, includeDockerTopology: true);

    // Валидация env-фоллбека managed-узла при отказе чтения /settings/**
    // (auth-ошибка/learner-503): применимые к env инварианты (имя,
    // advertise-URL, пороги, циклы, watchdog-гард, слепки) — fail-fast до
    // старта. DockerTopology пропускается: топология managed приходит из
    // /settings/** и валидируется после merge (reload).
    public static void EnsureValidEnvFallback(EtcdNodeOptions o)
    {
        EnsureCommon(o, includeDockerTopology: false);
        EnsureWatchdogGuard(o);
    }

    // Watchdog-гард — часть fail-fast инвариантов эффективного набора.
    public static void EnsureWatchdogGuard(EtcdNodeOptions o)
    {
        if (!WatchdogGuard(o)) throw new InvalidOperationException(
            "ETCDNODE_LOOPS__*: invalid watchdog (scan/keepalive must be below " +
            $"watchdog multiplier × check interval; scan={o.Loops.ScanIntervalSec}, " +
            $"keepalive={o.Loops.KeepaliveSec}, multiplier={o.Loops.Watchdog.Multiplier}, " +
            $"check={o.Loops.Watchdog.CheckIntervalSec})");
    }

    private static void EnsureCommon(EtcdNodeOptions o, bool includeDockerTopology)
    {
        if (!NodeName(o)) throw new InvalidOperationException("ETCDNODE_NODE_NAME: must be non-empty");
        if (!AdvertiseUrl(o)) throw new InvalidOperationException(
            "ETCDNODE_API_ADVERTISE_URL: must be https:// (or AllowInsecureHttp for WAF tests)");
        if (includeDockerTopology && !DockerTopology(o)) throw new InvalidOperationException(
            "ETCDNODE_DOCKER__*: invalid topology (Plain: exactly one host + non-empty Network; Swarm: SwarmManager)");
        if (!Thresholds(o)) throw new InvalidOperationException(
            $"ETCDNODE_THRESHOLDS__NODE_BOOT_SEC={o.Thresholds.NodeBootSec}, ETCDNODE_THRESHOLDS__NODE_DEAD_SEC={o.Thresholds.NodeDeadSec}, ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC={o.Thresholds.HealthIntervalSec}: invalid thresholds");
        if (!Loops(o)) throw new InvalidOperationException(
            $"ETCDNODE_LOOPS__SCAN_INTERVAL_SEC={o.Loops.ScanIntervalSec}, ETCDNODE_LOOPS__KEEPALIVE_SEC={o.Loops.KeepaliveSec}, ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER={o.Loops.Watchdog.Multiplier}, ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC={o.Loops.Watchdog.CheckIntervalSec}: invalid loops");
        if (!NodeSnapshot(o)) throw new InvalidOperationException(
            $"ETCDNODE_SNAPSHOTS__INTERVAL_MIN={o.Snapshots.IntervalMin}, ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC={o.Snapshots.MinIntervalSec}, ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC={o.Snapshots.RetryIntervalSec}, ETCDNODE_SNAPSHOTS__TIMEOUT_SEC={o.Snapshots.TimeoutSec}, ETCDNODE_SNAPSHOTS__RETENTION_FILES={o.Snapshots.RetentionFiles}, ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS={o.Snapshots.RetentionObjects}, ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN={o.Snapshots.MaintenanceIntervalMin}: invalid intervals/retentions (RetentionFiles >= 3 and <= RetentionObjects, RetentionObjects >= 1)");
        if (!WorkerLiveness(o)) throw new InvalidOperationException(
            "ETCDNODE_WORKERS__*: invalid worker liveness thresholds (0 < activeSec < unreachableSec)");
    }
}
