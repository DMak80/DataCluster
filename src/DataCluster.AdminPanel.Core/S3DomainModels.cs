namespace DataCluster.AdminPanel.Core;

/// <summary>Селектор размещения инстанса (/s3/clusters/&lt;C&gt;/nodes/&lt;I&gt;/placement).</summary>
public sealed record S3Placement(
    string? DockerHost,
    string? SwarmNode,
    IReadOnlyDictionary<string, string>? SwarmLabels);

/// <summary>Декларация ресурсов инстанса (/s3/clusters/&lt;C&gt;/nodes/&lt;I&gt;/resources).</summary>
public sealed record S3Resources(string? Cpu, string? Mem, string? Disk);

/// <summary>Наблюдаемая занятость диска инстанса (/s3/clusters/&lt;C&gt;/nodes/&lt;I&gt;/usage).</summary>
public sealed record S3Usage(long UsedBytes, long TotalBytes, long UpdatedUnix);

/// <summary>Инстанс S3-кластера в проекции панели (секреты и PKI не входят).</summary>
public sealed record S3NodeInfo(
    string Name,
    string State,
    string? PlacedOn,
    S3Placement? Placement,
    S3Resources? Resources,
    S3Usage? Usage,
    bool Denied);

/// <summary>Метаданные access key без значений секретов.</summary>
public sealed record S3AccessKeyMeta(string Name, string Policy);

/// <summary>Пара графа репликации.</summary>
public sealed record S3ReplicationLink(string A, string B);

/// <summary>Агрегат связности из ключа connectivity.</summary>
public sealed record S3ConnectivityInfo(
    string State,
    long CheckedUnix,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Links,
    string? ProbeError);

/// <summary>Пара сверки данных из ключа sync.</summary>
public sealed record S3SyncPair(
    string From,
    string To,
    long Missing,
    long Extra,
    long? LagBytes,
    long? LagObjects);

/// <summary>Агрегат синхронности из ключа sync.</summary>
public sealed record S3SyncInfo(
    string State,
    long CheckedUnix,
    IReadOnlyList<S3SyncPair> Pairs,
    string? LastError);

/// <summary>Проекция одного S3-кластера в снапшоте панели (arch/adminpanel/processes/p-s3-domain-projection.md).</summary>
public sealed record S3ClusterInfo(
    string Name,
    string State,
    string Platform,
    int NodesDeclared,
    bool EtcdBackup,
    string? RootUser,
    IReadOnlyList<S3AccessKeyMeta> AccessKeys,
    long CreatedUnix,
    string? Endpoints,
    IReadOnlyList<S3NodeInfo> Nodes,
    IReadOnlyList<S3ReplicationLink> Links,
    IReadOnlyList<string> Denylist,
    S3ConnectivityInfo? Connectivity,
    S3SyncInfo? Sync,
    int UnknownKeys);

/// <summary>Результат разбора проекции /s3/clusters/** вместе с ошибками и счётчиком неизвестных ключей/полей.</summary>
public sealed record S3ProjectionResult(
    IReadOnlyList<S3ClusterInfo> Clusters,
    IReadOnlyList<KeyParseError> Errors,
    int UnknownKeys);
