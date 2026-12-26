namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Fail-fast предикаты конфигурации (arch/etcdnode/00-etcd-contract.md §5,
/// 08-operability.md §5): чистые функции над примитивами — используются и при
/// старте (EtcdNodeStartupChecks App — тонкая обёртка), и при live-применении
/// значений из etcd. Невалидный набор не применяется: прежние значения
/// сохраняются, факт отказа — в лог агента.</summary>
public static class SettingsValidation
{
    // Пороги: положительные; NodeBootSec ≤ 100.
    public static bool Thresholds(int nodeBootSec, int nodeDeadSec, int healthIntervalSec)
        => nodeBootSec > 0 && nodeBootSec <= 100
           && nodeDeadSec > 0 && healthIntervalSec > 0;

    // Параметры DR-слепков: положительные; RetentionFiles ≥ 3 строго и
    // ≤ RetentionObjects (RetentionObjects ≥ 1).
    public static bool Snapshots(
        int intervalMin, int minIntervalSec, int retryIntervalSec, int timeoutSec,
        int retentionFiles, int retentionObjects, int maintenanceIntervalMin)
        => intervalMin > 0 && minIntervalSec > 0 && retryIntervalSec > 0 && timeoutSec > 0
           && retentionFiles >= 3 && retentionFiles <= retentionObjects
           && retentionObjects >= 1 && maintenanceIntervalMin > 0;

    // Интервалы циклов и watchdog: положительные.
    public static bool Loops(int scanIntervalSec, int keepaliveSec, int watchdogMultiplier, int watchdogCheckIntervalSec)
        => scanIntervalSec > 0 && keepaliveSec > 0
           && watchdogMultiplier > 0 && watchdogCheckIntervalSec > 0;

    // Watchdog-гард (arch/etcdnode/08-operability.md §3): тики быстрых циклов
    // обязаны приходить чаще порога сноса (multiplier × check).
    public static bool WatchdogGuard(int scanIntervalSec, int keepaliveSec, int watchdogMultiplier, int watchdogCheckIntervalSec)
    {
        var threshold = TimeSpan.FromSeconds(
            Math.Max(1, watchdogMultiplier) * Math.Max(1, watchdogCheckIntervalSec));
        var slowest = TimeSpan.FromSeconds(Math.Max(1, Math.Max(scanIntervalSec, keepaliveSec)));
        return slowest < threshold;
    }

    // Пороги живости воркеров (arch/etcdnode/00-etcd-contract.md §5,
    // 08-operability.md §5, processes/enums.md §10).
    public static bool WorkerLiveness(int activeSec, int unreachableSec)
        => activeSec > 0 && activeSec < unreachableSec;
}
