namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>Только сеть `/settings/docker/network`; хэш и TLS — env.</summary>
public sealed record PanelSettingsSnapshot(string? Network)
{
    public bool NetworkValid => !string.IsNullOrWhiteSpace(Network);
}
