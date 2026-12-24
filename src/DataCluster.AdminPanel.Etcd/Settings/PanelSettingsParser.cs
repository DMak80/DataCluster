using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>
/// Парсер runtime-настроек панели: /settings/docker/network,
/// /settings/adminpanel/auth/passwordHash, /settings/adminpanel/tls/{cert,key}.
/// Собственный клиентский серт — из env (WorkerTlsMaterial), здесь не читается;
/// публичные серты здесь не читаются.
/// </summary>
public static class PanelSettingsParser
{
    public static (PanelSettingsSnapshot Snapshot, IReadOnlyList<KeyParseError> Errors) Parse(
        Kv? network,
        Kv? passwordHash,
        Kv? panelCert,
        Kv? panelKey)
    {
        IReadOnlyList<KeyParseError> errors = [];
        var snapshot = new PanelSettingsSnapshot(
            Plain(network),
            Plain(passwordHash),
            Plain(panelCert),
            Plain(panelKey));
        return (snapshot, errors);
    }

    private static string? Plain(Kv? kv)
        => kv is null || string.IsNullOrWhiteSpace(kv.Value) ? null : kv.Value.Trim().Trim('"');
}
