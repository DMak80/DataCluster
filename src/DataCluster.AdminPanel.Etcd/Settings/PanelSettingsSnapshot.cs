using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>
/// Runtime-настройки панели только для auth/HTTPS (arch/adminpanel/02-etcd-contract.md §2):
/// хэш/сеть и серт панели. Собственный клиентский серт/ключ — из env
/// (WorkerTlsMaterial); публичные серты для проверки живут в EtcdSnapshot.WorkerCerts.
/// </summary>
public sealed record PanelSettingsSnapshot(
    string? Network,
    string? PasswordHash,
    string? PanelCertPem,
    string? PanelKeyPem)
{
    public bool PasswordHashValid => PasswordHasher.IsCanonical(PasswordHash);

    public bool NetworkValid => !string.IsNullOrWhiteSpace(Network);
}
