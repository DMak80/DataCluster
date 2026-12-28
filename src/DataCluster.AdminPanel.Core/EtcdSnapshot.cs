namespace DataCluster.AdminPanel.Core;

/// <summary>
/// Единственный immutable снапшот etcd-контура (arch/adminpanel/02-etcd-contract.md §4):
/// состояние etcd, домен EtcdNode, публичные метаданные сертов, живые endpoints
/// агентов и результаты проверки. PEM-материалы публичных сертов в модель не
/// попадают; <see cref="ServerClientCaPem"/> — внутренний материал mTLS-грани,
/// в API/DTO не сериализуется.
/// </summary>
public sealed record EtcdSnapshot(
    DateTimeOffset BuiltAtUtc,
    EtcdStatus EtcdStatus,
    EtcdDomainInfo? Domain,
    EtcdSnapshotExportInfo? SnapshotExport,
    IReadOnlyList<WorkerCertEntry> WorkerCerts,
    IReadOnlyList<string> ApiClientServices,
    string? ServerClientCaPem,
    IReadOnlyList<WorkerEndpoint> WorkerEndpoints,
    IReadOnlyList<WorkerHealth> WorkerHealth,
    IReadOnlyList<Alert> Alerts,
    IReadOnlyList<KeyParseError> ParseErrors,
    IReadOnlyList<S3ClusterInfo> S3Clusters = null!,
    IReadOnlyList<ActiveWorkerAddress> S3WorkerActiveAddresses = null!,
    bool S3WorkerAddressesKnown = false)
{
    // Позиционные параметры по умолчанию нормализуются в пустые списки.
    public IReadOnlyList<S3ClusterInfo> S3Clusters { get; init; } = S3Clusters ?? [];
    public IReadOnlyList<ActiveWorkerAddress> S3WorkerActiveAddresses { get; init; } =
        S3WorkerActiveAddresses ?? [];
}

/// <summary>Серт из etcd-контракта вместе с каноническим именем ключа.</summary>
public sealed record WorkerCertEntry(string Name, WorkerApiCert Cert, byte[]? RawData = null);

/// <summary>Ключ, значение которого не удалось разобрать: виден в diagnostics, тик не роняет.</summary>
public sealed record KeyParseError(string Key, string Reason);
