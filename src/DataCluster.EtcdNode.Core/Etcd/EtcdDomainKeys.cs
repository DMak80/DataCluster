namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Ключи домена /etcd/* и координационного слоя (arch/etcdnode/00-etcd-contract.md §1).</summary>
public static class EtcdDomainKeys
{
    public const string ConfigKey = "/etcd/config";
    public const string NodesPrefix = "/etcd/nodes/";
    public const string LeaderKey = "/etcd/leader";
    public const string WorkKey = "/etcd/work";
    public const string SnapshotsKey = "/etcd/snapshots";
    public const string InstancesPrefix = "/etcd/instances/";
    public const string ApiPrefix = "/etcd/api/";
    public const string CertKey = "/workers/api_tls/etcdnode";

    /// <summary>Ключи серверных сертов воркеров по экземпляру
    /// (arch/etcdnode/00-etcd-contract.md §1).</summary>
    public const string WorkerServerCertPrefix = "/workers/api_tls/servers/";

    public static string WorkerServerCertKey(string type, string instance)
        => $"{WorkerServerCertPrefix}{type}/{instance}";

    /// <summary>Внутренний клиентский серт CN etcdnode (00-etcd-contract.md §1,
    /// 09-api-sections.md §3): лидер EtcdNode; seed — на бутстрапе, если ключа
    /// нет. Формат JSON: {"cert_pem","key_pem","updated_unix","updated_by"}.</summary>
    public const string ClientCertKey = "/workers/api_tls/clients/etcdnode";

    /// <summary>Клиентский серт CN s3worker, инжектируемый в env контейнера
    /// (arch/etcdnode/00-etcd-contract.md §1, 09-api-sections.md §3).</summary>
    public const string S3WorkerClientCertKey = "/workers/api_tls/clients/s3worker";
    public const string LocalEndpoint = "http://localhost:2379";

    /// <summary>Текущий реестр выданных имён (значение — &lt;n&gt;, 16 hex);
    /// ModRevision записи = CreatedRevision узла; удаляется вместе с
    /// /etcd/nodes/&lt;n&gt;/{state,placed_on} при очистке
    /// (arch/etcdnode/00-etcd-contract.md §1).</summary>
    public const string UsedNamesPrefix = NodesPrefix + "used/";

    /// <summary>Префикс серверных сертов воркеров по типу (arch/etcdnode/00-etcd-contract.md §1).</summary>
    public const string ServerCertsPrefix = WorkerServerCertPrefix;

    /// <summary>Ветка серверных сертов managed-узлов etcdnode
    /// (arch/etcdnode/00-etcd-contract.md §1).</summary>
    public const string EtcdNodeServerCertsPrefix = ServerCertsPrefix + "etcdnode/";

    /// <summary>Ключ серта managed-узла etcdnode
    /// /workers/api_tls/servers/etcdnode/&lt;name&gt; (arch/etcdnode/00-etcd-contract.md §1,
    /// arch/etcdnode/04-placement.md §2.1).</summary>
    public static string NodeServerCertKey(string name) => $"{EtcdNodeServerCertsPrefix}{name}";

    public static string StateKey(string nodeId) => $"{NodesPrefix}{nodeId}/state";

    public static string PlacedOnKey(string nodeId) => $"{NodesPrefix}{nodeId}/placed_on";

    public static string UsedNameKey(string name) => $"{UsedNamesPrefix}{name}";
}

/// <summary>JSON /etcd/config {"nodes":N,"created_unix":T}: serialize +
/// толерантный parse (битый/неполный → null-компоненты).</summary>
public static class EtcdConfigJson
{
    public sealed record EtcdConfig(int Nodes, long CreatedUnix);

    public static string Serialize(int nodes, long createdUnix)
        => $"{{\"nodes\":{nodes},\"created_unix\":{createdUnix}}}";

    public static EtcdConfig? Parse(string raw)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
                return null;
            var nodes = root.TryGetProperty("nodes", out var n)
                        && n.ValueKind == System.Text.Json.JsonValueKind.Number
                        && n.TryGetInt32(out var nodesValue)
                ? nodesValue
                : (int?)null;
            var created = root.TryGetProperty("created_unix", out var c)
                          && c.ValueKind == System.Text.Json.JsonValueKind.Number
                          && c.TryGetInt64(out var createdValue)
                ? createdValue
                : (long?)null;
            return nodes is null || created is null ? null : new EtcdConfig(nodes.Value, created.Value);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
