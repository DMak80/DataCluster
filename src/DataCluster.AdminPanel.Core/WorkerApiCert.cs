namespace DataCluster.AdminPanel.Core;

/// <summary>
/// Публичные метаданные серта API агентов EtcdNode (ключи
/// /workers/api_tls/etcdnode и /workers/api_tls/clients/&lt;name&gt;).
/// PEM-материалы в модель не попадают.
/// </summary>
public sealed record WorkerApiCert(
    string Thumbprint,
    string Subject,
    string Issuer,
    IReadOnlyList<string> San,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    long UpdatedUnix,
    string? UpdatedBy);
