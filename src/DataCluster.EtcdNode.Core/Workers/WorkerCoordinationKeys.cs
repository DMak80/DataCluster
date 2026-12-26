namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Зарегистрированные типы воркеров (arch/etcdnode/processes/enums.md §9).</summary>
public static class WorkerTypes
{
    public static readonly string[] All = ["etcdnode", "s3worker"];

    public static bool IsKnown(string type)
        => Array.Exists(All, t => string.Equals(t, type, StringComparison.Ordinal));
}

/// <summary>Координационное пространство /workers/coordination/&lt;type&gt;/heartbeats/&lt;instance&gt;
/// (arch/etcdnode/00-etcd-contract.md §1, 12-worker-coordination.md §1).</summary>
public static class WorkerCoordinationKeys
{
    public const string Prefix = "/workers/coordination/";

    public static string HeartbeatsPrefix(string type) => $"{Prefix}{type}/heartbeats/";

    public static string Heartbeat(string type, string instance) => $"{HeartbeatsPrefix(type)}{instance}";

    public static bool TryParseHeartbeat(string key, out string type, out string instance)
    {
        type = string.Empty;
        instance = string.Empty;
        if (string.IsNullOrEmpty(key) || !key.StartsWith(Prefix, StringComparison.Ordinal))
            return false;

        var parts = key[Prefix.Length..].Split('/');
        if (parts.Length != 3 ||
            parts[0].Length == 0 ||
            parts[1] != "heartbeats" ||
            parts[2].Length == 0 ||
            !WorkerTypes.IsKnown(parts[0]))
            return false;

        type = parts[0];
        instance = parts[2];
        return true;
    }
}
