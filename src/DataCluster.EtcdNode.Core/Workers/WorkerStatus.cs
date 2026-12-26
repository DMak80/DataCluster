namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Элемент ответа GET /api/admin-panel/workers/{type}
/// (arch/etcdnode/07-api.md §2, processes/j-worker-coordination.md §3).</summary>
public sealed record WorkerAddressStatusItem(
    string Instance, string Address, string Status, bool Leader, long LastSeenUnix);

/// <summary>Статусы воркера по давности отметки (arch/etcdnode/processes/enums.md §10).</summary>
public static class WorkerStatus
{
    public const string Active = "ACTIVE";
    public const string Stale = "STALE";
    public const string Unreachable = "UNREACHABLE";

    public static string Derive(long ageSec, int activeSec, int unreachableSec)
        => ageSec <= activeSec ? Active : ageSec <= unreachableSec ? Stale : Unreachable;
}

/// <summary>Чистые правила вывода статусов и наблюдаемого лидера
/// (arch/etcdnode/12-worker-coordination.md §2–§3, processes/j-worker-coordination.md §3).</summary>
public static class WorkerCoordinationRules
{
    public static IReadOnlyList<WorkerAddressStatusItem> BuildItems(
        IReadOnlyDictionary<string, WorkerHeartbeat> heartbeats,
        long nowUnix, int activeSec, int unreachableSec)
    {
        var ordered = heartbeats.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        var statuses = new string[ordered.Length];
        string? leader = null;
        long leaderUnix = long.MaxValue;

        for (var i = 0; i < ordered.Length; i++)
        {
            var (instance, heartbeat) = ordered[i];
            statuses[i] = WorkerStatus.Derive(nowUnix - heartbeat.Unix, activeSec, unreachableSec);
            if (statuses[i] != WorkerStatus.Active || !heartbeat.LeaderClaim)
                continue;

            if (heartbeat.Unix < leaderUnix ||
                (heartbeat.Unix == leaderUnix &&
                 (leader is null || string.CompareOrdinal(instance, leader) < 0)))
            {
                leader = instance;
                leaderUnix = heartbeat.Unix;
            }
        }

        var items = new WorkerAddressStatusItem[ordered.Length];
        for (var i = 0; i < ordered.Length; i++)
        {
            var (instance, heartbeat) = ordered[i];
            items[i] = new WorkerAddressStatusItem(
                instance,
                heartbeat.Address,
                statuses[i],
                leader is not null && string.Equals(instance, leader, StringComparison.Ordinal),
                heartbeat.Unix);
        }

        return items;
    }
}
