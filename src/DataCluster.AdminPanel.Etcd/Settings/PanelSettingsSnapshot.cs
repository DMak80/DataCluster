using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>
/// Runtime-настройки панели только для auth/HTTPS/собственного mTLS-серта
/// (arch/adminpanel/02-etcd-contract.md §2): хэш/сеть, серт панели и
/// /workers/api_tls/clients/adminpanel. Публичные серты для проверки живут
/// в EtcdSnapshot.WorkerCerts.
/// </summary>
public sealed record PanelSettingsSnapshot(
    string? Network,
    string? PasswordHash,
    string? PanelCertPem,
    string? PanelKeyPem,
    string? OwnClientCertPem,
    string? OwnClientKeyPem,
    long? OwnClientUpdatedUnix)
{
    public bool PasswordHashValid => PasswordHasher.IsCanonical(PasswordHash);

    public bool NetworkValid => !string.IsNullOrWhiteSpace(Network);

    public bool OwnClientMaterialValid
        => !string.IsNullOrWhiteSpace(OwnClientCertPem)
           && !string.IsNullOrWhiteSpace(OwnClientKeyPem);
}
