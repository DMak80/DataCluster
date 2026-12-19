using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Tls;
using DataCluster.AdminPanel.Etcd.Parsing;

namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>
/// Парсер runtime-настроек панели: /settings/docker/network,
/// /settings/adminpanel/auth/passwordHash, /settings/adminpanel/tls/{cert,key},
/// /workers/api_tls/clients/adminpanel. Битые значения — parseError, остальные
/// ключи сохраняются; публичные серты здесь не читаются.
/// </summary>
public static class PanelSettingsParser
{
    public static (PanelSettingsSnapshot Snapshot, IReadOnlyList<KeyParseError> Errors) Parse(
        Kv? network,
        Kv? passwordHash,
        Kv? panelCert,
        Kv? panelKey,
        Kv? ownClient)
    {
        var errors = new List<KeyParseError>();
        string? ownCert = null;
        string? ownKey = null;
        long? ownUpdated = null;
        if (ownClient is { } own)
        {
            try
            {
                using var doc = JsonDocument.Parse(own.Value);
                var root = doc.RootElement;
                ownCert = JsonValues.ReadString(root, "cert_pem");
                ownKey = JsonValues.ReadString(root, "key_pem");
                ownUpdated = JsonValues.ReadLong(root, "updated_unix");
                if (ownCert is null || ownKey is null)
                {
                    errors.Add(new KeyParseError(own.Key, "missing cert_pem/key_pem field"));
                    ownCert = null;
                    ownKey = null;
                }
                else
                {
                    try
                    {
                        using var pair = TlsMaterial.LoadPemPair(ownCert, ownKey);
                    }
                    catch (Exception e) when (e is ArgumentException or System.Security.Cryptography.CryptographicException or FormatException)
                    {
                        errors.Add(new KeyParseError(own.Key, $"broken client PEM: {e.Message}"));
                        ownCert = null;
                        ownKey = null;
                    }
                }
            }
            catch (JsonException e)
            {
                errors.Add(new KeyParseError(own.Key, $"broken JSON: {e.Message}"));
            }
        }

        var snapshot = new PanelSettingsSnapshot(
            Plain(network),
            Plain(passwordHash),
            Plain(panelCert),
            Plain(panelKey),
            ownCert,
            ownKey,
            ownUpdated);
        return (snapshot, errors);
    }

    private static string? Plain(Kv? kv)
        => kv is null || string.IsNullOrWhiteSpace(kv.Value) ? null : kv.Value.Trim().Trim('"');
}
