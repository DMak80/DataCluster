using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd;

/// <summary>
/// Сборка immutable EtcdSnapshot из результатов одного тика: чистые данные
/// парсеров + метаданные etcd + health агентов + алерты.
/// </summary>
public static class SnapshotBuilder
{
    public static EtcdSnapshot Build(
        DateTimeOffset builtAtUtc,
        EtcdStatus etcd,
        EtcdDomainInfo? domain,
        EtcdSnapshotExportInfo? snapshotExport,
        IReadOnlyList<WorkerCertEntry> workerCerts,
        IReadOnlyList<string> apiClientServices,
        string? serverClientCaPem,
        IReadOnlyList<WorkerEndpoint> workerEndpoints,
        IReadOnlyList<WorkerHealth> workerHealth,
        IReadOnlyList<S3ClusterInfo> s3Clusters,
        IReadOnlyList<ActiveWorkerAddress> s3WorkerActiveAddresses,
        bool s3WorkerAddressesKnown,
        IReadOnlyList<KeyParseError> parseErrors)
        => new(
            builtAtUtc,
            etcd,
            domain,
            snapshotExport,
            workerCerts,
            apiClientServices,
            serverClientCaPem,
            workerEndpoints,
            workerHealth,
            [],
            parseErrors,
            s3Clusters,
            s3WorkerActiveAddresses,
            s3WorkerAddressesKnown);
}
