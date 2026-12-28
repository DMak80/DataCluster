using System.Globalization;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>Общая механика правил S3-домена: один алерт на кластер с каноническим id kind:target.</summary>
public abstract class S3AlertRuleBase : IAlertRule
{
    public abstract string Kind { get; }
    protected abstract AlertSeverity Severity { get; }
    protected abstract string RemedyText { get; }
    protected virtual AlertRemedy Remedy => AlertRemedy.OperatorRunbook;

    public abstract IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context);

    protected Alert Create(
        string target, string message, string hint, IReadOnlyDictionary<string, string>? details = null)
        => new(
            $"{Kind}:{target}", Severity, Kind, target, message, details,
            null, hint, Remedy, RemedyText);

    protected static IEnumerable<S3ClusterInfo> ActiveClusters(EtcdSnapshot snapshot)
        => snapshot.S3Clusters.Where(c => string.Equals(c.State, "ACTIVE", StringComparison.Ordinal));
}

/// <summary>s3-cluster-not-initialized (info): заявка создания не выполнена.</summary>
public sealed class S3ClusterNotInitializedRule : S3AlertRuleBase
{
    public const string KindName = "s3-cluster-not-initialized";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Info;
    protected override string RemedyText =>
        "Проверить provisioning воркера и доступность docker-хостов; при застревании повторить заявку";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in snapshot.S3Clusters.Where(
                     c => string.Equals(c.State, "NOT_INITIALIZED", StringComparison.Ordinal)))
        {
            yield return Create(
                cluster.Name,
                "S3 cluster creation request is not initialized yet",
                "config.state is NOT_INITIALIZED — the worker has not completed provisioning",
                new Dictionary<string, string> { ["state"] = cluster.State });
        }
    }
}

/// <summary>s3-cluster-to-remove (info): заявка удаления не выполнена.</summary>
public sealed class S3ClusterToRemoveRule : S3AlertRuleBase
{
    public const string KindName = "s3-cluster-to-remove";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Info;
    protected override string RemedyText =>
        "Дождаться демонтажа кластера воркером; при застревании проверить диагностику фаз воркера";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in snapshot.S3Clusters.Where(
                     c => string.Equals(c.State, "TO_REMOVE", StringComparison.Ordinal)))
        {
            yield return Create(
                cluster.Name,
                "S3 cluster removal request is not completed yet",
                "config.state is TO_REMOVE — the worker has not dismantled the cluster",
                new Dictionary<string, string> { ["state"] = cluster.State });
        }
    }
}

/// <summary>s3-node-not-running (critical): нода Active-кластера не RUNNING, кроме свежего PROVISIONING.</summary>
public sealed class S3NodeNotRunningRule : S3AlertRuleBase
{
    public const string KindName = "s3-node-not-running";
    private readonly S3AlertsOptions _options;

    public S3NodeNotRunningRule(IOptions<S3AlertsOptions>? options = null)
        => _options = options?.Value ?? new S3AlertsOptions();

    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Critical;
    protected override string RemedyText =>
        "Проверить состояние инстанса и docker-хоста, при необходимости пересоздать/добавить инстанс через S3-раздел";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        var nowUnix = context.NowUtc.ToUnixTimeSeconds();
        var graceSec = _options.ProvisioningGraceSec;
        foreach (var cluster in ActiveClusters(snapshot))
        {
            var nodes = cluster.Nodes
                .Where(n => !string.Equals(n.State, "RUNNING", StringComparison.Ordinal)
                    && !(string.Equals(n.State, "PROVISIONING", StringComparison.Ordinal)
                        && nowUnix - cluster.CreatedUnix < graceSec))
                .Select(n => n.Name)
                .ToArray();
            if (nodes.Length == 0)
                continue;

            yield return Create(
                cluster.Name,
                $"S3 nodes are not RUNNING: {string.Join(", ", nodes)}",
                "an Active cluster has instances outside RUNNING beyond the provisioning grace interval",
                new Dictionary<string, string>
                {
                    ["nodes"] = string.Join(",", nodes),
                    ["graceSec"] = graceSec.ToString(CultureInfo.InvariantCulture),
                });
        }
    }
}

/// <summary>s3-endpoints-missing (critical): у Active-кластера с инстансами нет endpoints.</summary>
public sealed class S3EndpointsMissingRule : S3AlertRuleBase
{
    public const string KindName = "s3-endpoints-missing";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Critical;
    protected override string RemedyText =>
        "Проверить завершение provisioning и диагностику воркера: у клиентов нет точки дискавери";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in ActiveClusters(snapshot))
        {
            if (Math.Max(cluster.Nodes.Count, cluster.NodesDeclared) < 1
                || !string.IsNullOrWhiteSpace(cluster.Endpoints))
                continue;

            yield return Create(
                cluster.Name,
                "S3 cluster has instances but no discovery endpoints",
                "key endpoints is absent or empty while the cluster declares instances");
        }
    }
}

/// <summary>s3-connectivity-degraded (warning): connectivity.state == DEGRADED.</summary>
public sealed class S3ConnectivityDegradedRule : S3AlertRuleBase
{
    public const string KindName = "s3-connectivity-degraded";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Warning;
    protected override string RemedyText =>
        "Проверить пары со статусом offline в матрице links, сеть контура и репликационные серты";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in snapshot.S3Clusters.Where(
                     c => string.Equals(c.Connectivity?.State, "DEGRADED", StringComparison.Ordinal)))
        {
            yield return Create(
                cluster.Name,
                "S3 replication connectivity is DEGRADED",
                "some configured replication links are offline",
                new Dictionary<string, string> { ["checkedUnix"] = cluster.Connectivity!.CheckedUnix.ToString() });
        }
    }
}

/// <summary>s3-connectivity-down (critical): connectivity.state == DOWN.</summary>
public sealed class S3ConnectivityDownRule : S3AlertRuleBase
{
    public const string KindName = "s3-connectivity-down";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Critical;
    protected override string RemedyText =>
        "Восстановить сеть/ноды по links либо пересобрать граф репликации, затем запросить зонд";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in snapshot.S3Clusters.Where(
                     c => string.Equals(c.Connectivity?.State, "DOWN", StringComparison.Ordinal)))
        {
            yield return Create(
                cluster.Name,
                "S3 replication connectivity is DOWN",
                "no configured replication link is alive",
                new Dictionary<string, string> { ["checkedUnix"] = cluster.Connectivity!.CheckedUnix.ToString() });
        }
    }
}

/// <summary>s3-sync-lagging (warning): sync.state == LAGGING.</summary>
public sealed class S3SyncLaggingRule : S3AlertRuleBase
{
    public const string KindName = "s3-sync-lagging";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Warning;
    protected override string RemedyText =>
        "Наблюдать догон по sync.pairs, проверить каналы и нагрузку репликации";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in snapshot.S3Clusters.Where(
                     c => string.Equals(c.Sync?.State, "LAGGING", StringComparison.Ordinal)))
        {
            yield return Create(
                cluster.Name,
                "S3 data sync is LAGGING",
                "sync probe reports replication lag",
                new Dictionary<string, string> { ["checkedUnix"] = cluster.Sync!.CheckedUnix.ToString() });
        }
    }
}

/// <summary>s3-sync-diverged (critical): sync.state == DIVERGED.</summary>
public sealed class S3SyncDivergedRule : S3AlertRuleBase
{
    public const string KindName = "s3-sync-diverged";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Critical;
    protected override string RemedyText =>
        "Проверить расхождение missing/extra, восстановить данные из живых инстансов/backfill";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in snapshot.S3Clusters.Where(
                     c => string.Equals(c.Sync?.State, "DIVERGED", StringComparison.Ordinal)))
        {
            yield return Create(
                cluster.Name,
                "S3 data sync is DIVERGED",
                "sync probe reports persistent data divergence",
                new Dictionary<string, string> { ["checkedUnix"] = cluster.Sync!.CheckedUnix.ToString() });
        }
    }
}

/// <summary>s3-sync-stale (warning): Active-кластер с RUNNING-нодами без свежего sync.</summary>
public sealed class S3SyncStaleRule : S3AlertRuleBase
{
    public const string KindName = "s3-sync-stale";
    private readonly S3AlertsOptions _options;

    public S3SyncStaleRule(IOptions<S3AlertsOptions>? options = null)
        => _options = options?.Value ?? new S3AlertsOptions();

    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Warning;
    protected override string RemedyText =>
        "Проверить цикл зондов воркера, запросить внеплановый зонд POST /api/s3/clusters/{c}/sync-probe";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        var nowUnix = context.NowUtc.ToUnixTimeSeconds();
        var staleSec = _options.SyncStaleSec;
        foreach (var cluster in ActiveClusters(snapshot))
        {
            if (!cluster.Nodes.Any(n => string.Equals(n.State, "RUNNING", StringComparison.Ordinal)))
                continue;
            if (cluster.Sync is { } sync && nowUnix - sync.CheckedUnix <= staleSec)
                continue;

            yield return Create(
                cluster.Name,
                cluster.Sync is null
                    ? "S3 sync probe has never reported"
                    : $"S3 sync probe is stale for {nowUnix - cluster.Sync.CheckedUnix} s",
                "no fresh sync probe result within the configured stale threshold",
                new Dictionary<string, string>
                {
                    ["checkedUnix"] = cluster.Sync?.CheckedUnix.ToString() ?? string.Empty,
                    ["staleSec"] = staleSec.ToString(CultureInfo.InvariantCulture),
                });
        }
    }
}

/// <summary>s3-node-disk-usage-high (warning): доля диска выше порога или превышена декларация resources.disk.</summary>
public sealed class S3NodeDiskUsageHighRule : S3AlertRuleBase
{
    public const string KindName = "s3-node-disk-usage-high";
    private const long BytesPerGiB = 1024L * 1024 * 1024;
    private readonly S3AlertsOptions _options;

    public S3NodeDiskUsageHighRule(IOptions<S3AlertsOptions>? options = null)
        => _options = options?.Value ?? new S3AlertsOptions();

    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Warning;
    protected override string RemedyText =>
        "Увеличить декларацию disk мутацией ресурсов либо освободить данные инстанса";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        var ratioLimit = _options.DiskUsagePercent / 100.0;
        foreach (var cluster in snapshot.S3Clusters)
        {
            var hotspots = cluster.Nodes
                .Where(n => n.Usage is { } usage && IsHigh(usage, n.Resources?.Disk, ratioLimit))
                .Select(n => n.Name)
                .ToArray();
            if (hotspots.Length == 0)
                continue;

            yield return Create(
                cluster.Name,
                $"S3 node disk usage is high: {string.Join(", ", hotspots)}",
                "used_bytes exceeds the percentage threshold or the declared disk quota",
                new Dictionary<string, string>
                {
                    ["nodes"] = string.Join(",", hotspots),
                    ["diskUsagePercent"] = _options.DiskUsagePercent.ToString(CultureInfo.InvariantCulture),
                });
        }
    }

    private static bool IsHigh(S3Usage usage, string? declaredDisk, double ratioLimit)
    {
        if (usage.TotalBytes > 0 && (double)usage.UsedBytes / usage.TotalBytes > ratioLimit)
            return true;
        return TryDeclaredDiskBytes(declaredDisk, out var quota) && usage.UsedBytes > quota;
    }

    private static bool TryDeclaredDiskBytes(string? declaredDisk, out long bytes)
    {
        bytes = 0;
        if (declaredDisk is null || !declaredDisk.EndsWith("Gi", StringComparison.OrdinalIgnoreCase))
            return false;
        var number = declaredDisk[..^2];
        if (!decimal.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gib))
            return false;
        var value = gib * BytesPerGiB;
        if (value >= long.MaxValue)
        {
            bytes = long.MaxValue;
            return true;
        }
        bytes = (long)value;
        return true;
    }
}

/// <summary>s3-nodes-same-host (warning): ≥2 нод с одинаковым непустым placed_on.</summary>
public sealed class S3NodesSameHostRule : S3AlertRuleBase
{
    public const string KindName = "s3-nodes-same-host";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Warning;
    protected override string RemedyText =>
        "Переразместить инстанс добавлением на другой хост (перепривязка на месте запрещена)";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in snapshot.S3Clusters)
        {
            var hosts = cluster.Nodes
                .Where(n => !string.IsNullOrWhiteSpace(n.PlacedOn))
                .GroupBy(n => n.PlacedOn!, StringComparer.Ordinal)
                .Where(g => g.Count() >= 2)
                .Select(g => g.Key)
                .ToArray();
            if (hosts.Length == 0)
                continue;

            yield return Create(
                cluster.Name,
                $"S3 nodes share placement host: {string.Join(", ", hosts)}",
                "at least two instances are placed on the same docker host",
                new Dictionary<string, string> { ["hosts"] = string.Join(",", hosts) });
        }
    }
}

/// <summary>s3-node-not-in-mesh (warning): нода Active-кластера не встречается ни в одной паре links.</summary>
public sealed class S3NodeNotInMeshRule : S3AlertRuleBase
{
    public const string KindName = "s3-node-not-in-mesh";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Warning;
    protected override string RemedyText =>
        "Добавить пары через PUT /api/s3/clusters/{c}/links, затем запросить зонд";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var cluster in ActiveClusters(snapshot))
        {
            var mesh = new HashSet<string>(
                cluster.Links.SelectMany(l => new[] { l.A, l.B }), StringComparer.Ordinal);
            var isolated = cluster.Nodes
                .Where(n => !mesh.Contains(n.Name))
                .Select(n => n.Name)
                .ToArray();
            if (isolated.Length == 0)
                continue;

            yield return Create(
                cluster.Name,
                $"S3 nodes are not in replication mesh: {string.Join(", ", isolated)}",
                "an Active cluster has instances absent from every configured replication link",
                new Dictionary<string, string> { ["nodes"] = string.Join(",", isolated) });
        }
    }
}

/// <summary>s3-key-malformed (warning): в ParseErrors есть ключ /s3/clusters/.</summary>
public sealed class S3KeyMalformedRule : S3AlertRuleBase
{
    public const string KindName = "s3-key-malformed";
    public override string Kind => KindName;
    protected override AlertSeverity Severity => AlertSeverity.Warning;
    protected override string RemedyText =>
        "Проверить повреждённый ключ и исправить его воркером; панель не подменяет и не перезаписывает значение";

    public override IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        const string prefix = "/s3/clusters/";
        var byCluster = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var error in snapshot.ParseErrors)
        {
            if (!error.Key.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            var rest = error.Key[prefix.Length..];
            var slash = rest.IndexOf('/');
            var cluster = slash > 0 ? rest[..slash] : "s3-clusters";
            if (!byCluster.TryGetValue(cluster, out var keys))
                byCluster[cluster] = keys = [];
            keys.Add(error.Key);
        }

        foreach (var (cluster, keys) in byCluster.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            yield return Create(
                cluster,
                $"S3 projection keys are malformed: {string.Join(", ", keys)}",
                "a /s3/clusters/ key could not be parsed; the tick did not fail",
                new Dictionary<string, string> { ["keys"] = string.Join(",", keys) });
        }
    }
}
