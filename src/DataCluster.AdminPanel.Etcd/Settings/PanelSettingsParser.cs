using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>Парсер сети панели: /settings/docker/network; хэш и TLS — из env.</summary>
public static class PanelSettingsParser
{
    public static (PanelSettingsSnapshot Snapshot, IReadOnlyList<KeyParseError> Errors) Parse(PanelKey? network)
        => (new PanelSettingsSnapshot(Plain(network)), []);

    private static string? Plain(PanelKey? kv)
        => kv is null || string.IsNullOrWhiteSpace(kv.Value) ? null : kv.Value.Trim().Trim('"');
}
