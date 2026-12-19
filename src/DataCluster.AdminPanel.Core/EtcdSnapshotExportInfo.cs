namespace DataCluster.AdminPanel.Core;

/// <summary>Статус DR-выгрузки слепков etcd (ключ /etcd/snapshots).</summary>
public sealed record EtcdSnapshotExportInfo(
    string? State,
    long? LastUploadedUnix,
    string? LastObject,
    string? LastSha256,
    long? SizeBytes,
    int? IntervalMin,
    string? Error);
