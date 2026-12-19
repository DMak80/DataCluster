using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Etcd.Client;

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
            parseErrors);
}
