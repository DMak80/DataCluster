namespace DataCluster.EtcdNode.App;

/// <summary>
///     Fail-fast валидации старта (arch/etcdnode/08-operability.md §5) — чистые предикаты EtcdNodeOptions → bool
///     (юнит-тестируемы): EtcdNodeEnv.Load проверяет их на старте.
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

    // Пороги: положительные; NodeBootSec ≤ 100.
    public static bool Thresholds(EtcdNodeOptions o)
        => o.Thresholds.NodeBootSec > 0 && o.Thresholds.NodeBootSec <= 100
           && o.Thresholds.NodeDeadSec > 0 && o.Thresholds.HealthIntervalSec > 0;

    // Диапазон клиентских портов: 0 < From < To ≤ 65535.
    public static bool PortRange(EtcdNodeOptions o)
        => o.Docker.PortRange.From > 0 && o.Docker.PortRange.From < o.Docker.PortRange.To
           && o.Docker.PortRange.To <= 65535;

    // Параметры DR-слепков (arch/etcdnode/01-agent.md §3): положительные;
    // RetentionFiles ≥ 3 строго и ≤ RetentionObjects (RetentionObjects ≥ 1).
    public static bool NodeSnapshot(EtcdNodeOptions o)
        => o.Snapshots.IntervalMin > 0 && o.Snapshots.MinIntervalSec > 0
           && o.Snapshots.RetentionFiles >= 3
           && o.Snapshots.RetentionFiles <= o.Snapshots.RetentionObjects
           && o.Snapshots.RetentionObjects >= 1
           && o.Snapshots.RetryIntervalSec > 0 && o.Snapshots.TimeoutSec > 0
           && o.Snapshots.MaintenanceIntervalMin > 0;

    // Интервалы циклов и watchdog: положительные.
    public static bool Loops(EtcdNodeOptions o)
        => o.Loops.ScanIntervalSec > 0 && o.Loops.KeepaliveSec > 0
           && o.Loops.Watchdog.Multiplier > 0 && o.Loops.Watchdog.CheckIntervalSec > 0;

    public static void EnsureValid(EtcdNodeOptions o)
    {
        if (!NodeName(o)) throw new InvalidOperationException("ETCDNODE_NODE_NAME: must be non-empty");
        if (!AdvertiseUrl(o)) throw new InvalidOperationException(
            "ETCDNODE_API_ADVERTISE_URL: must be https:// (or AllowInsecureHttp for WAF tests)");
        if (!DockerTopology(o)) throw new InvalidOperationException(
            "ETCDNODE_DOCKER__*: invalid topology (Plain: exactly one host + non-empty Network; Swarm: SwarmManager)");
        if (!Thresholds(o)) throw new InvalidOperationException(
            $"ETCDNODE_THRESHOLDS__NODE_BOOT_SEC={o.Thresholds.NodeBootSec}, ETCDNODE_THRESHOLDS__NODE_DEAD_SEC={o.Thresholds.NodeDeadSec}, ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC={o.Thresholds.HealthIntervalSec}: invalid thresholds");
        if (!PortRange(o)) throw new InvalidOperationException(
            $"ETCDNODE_DOCKER__PORT_RANGE__FROM={o.Docker.PortRange.From}, ETCDNODE_DOCKER__PORT_RANGE__TO={o.Docker.PortRange.To}: require 0 < From < To <= 65535");
        if (!Loops(o)) throw new InvalidOperationException(
            $"ETCDNODE_LOOPS__SCAN_INTERVAL_SEC={o.Loops.ScanIntervalSec}, ETCDNODE_LOOPS__KEEPALIVE_SEC={o.Loops.KeepaliveSec}, ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER={o.Loops.Watchdog.Multiplier}, ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC={o.Loops.Watchdog.CheckIntervalSec}: invalid loops");
        if (!NodeSnapshot(o)) throw new InvalidOperationException(
            $"ETCDNODE_SNAPSHOTS__INTERVAL_MIN={o.Snapshots.IntervalMin}, ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC={o.Snapshots.MinIntervalSec}, ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC={o.Snapshots.RetryIntervalSec}, ETCDNODE_SNAPSHOTS__TIMEOUT_SEC={o.Snapshots.TimeoutSec}, ETCDNODE_SNAPSHOTS__RETENTION_FILES={o.Snapshots.RetentionFiles}, ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS={o.Snapshots.RetentionObjects}, ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN={o.Snapshots.MaintenanceIntervalMin}: invalid intervals/retentions (RetentionFiles >= 3 and <= RetentionObjects, RetentionObjects >= 1)");
    }
}
