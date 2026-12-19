using System.Security.Cryptography.X509Certificates;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.Shared.Tls;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>
/// Клиентский серт панели для mTLS к агентам EtcdNode. Источник —
/// /workers/api_tls/clients/adminpanel; материал перечитывается по
/// updated_unix, а не по факту тика настроек.
/// </summary>
public sealed class WorkerTlsMaterial(PanelSettingsStore settings)
{
    private sealed record State(X509Certificate2 Certificate, long UpdatedUnix);

    private readonly Lock _gate = new();
    private State? _state;
    private PanelSettingsSnapshot? _lastSyncedSettings;

    public long UpdatedUnix
    {
        get
        {
            Sync();
            lock (_gate)
                return _state?.UpdatedUnix ?? 0;
        }
    }

    public X509Certificate2? ClientCertificate
    {
        get
        {
            Sync();
            lock (_gate)
                return _state?.Certificate;
        }
    }

    /// <summary>
    /// Обновляет материал, если updated_unix изменился. Нет серта/ключа —
    /// материал снимается (мутации не пойдут, HTTP-фоллбека нет).
    /// </summary>
    public void Update(string? certPem, string? keyPem, long? updatedUnix)
    {
        var nextUnix = updatedUnix ?? 0;
        lock (_gate)
        {
            if (_state?.UpdatedUnix == nextUnix)
                return;
            if (string.IsNullOrWhiteSpace(certPem) || string.IsNullOrWhiteSpace(keyPem))
            {
                _state = null;
                return;
            }

            try
            {
                _state = new State(TlsMaterial.LoadPemPair(certPem, keyPem), nextUnix);
            }
            catch (Exception e) when (e is ArgumentException or System.Security.Cryptography.CryptographicException or FormatException)
            {
                _state = null;
            }
        }
    }

    private void Sync()
    {
        var current = settings.Current;
        if (ReferenceEquals(current, _lastSyncedSettings))
            return;
        _lastSyncedSettings = current;
        UpdateFrom(current);
    }

    private void UpdateFrom(PanelSettingsSnapshot? snapshot)
        => Update(snapshot?.OwnClientCertPem, snapshot?.OwnClientKeyPem, snapshot?.OwnClientUpdatedUnix);
}
