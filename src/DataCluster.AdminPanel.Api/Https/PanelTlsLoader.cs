using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.Shared.Tls;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Api.Https;

/// <summary>
/// Загружает серверный серт панели из /settings/adminpanel/tls/{cert,key}
/// и публикует в PanelTlsStore. Повторная загрузка — при смене материала,
/// а не по значению обновления etcd.
/// </summary>
public sealed class PanelTlsLoader(
    PanelSettingsStore settings,
    PanelTlsStore store,
    IOptions<EtcdOptions> options,
    ILogger<PanelTlsLoader> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = options.Value.RefreshIntervalSeconds;
        if (seconds <= 0)
            seconds = 3;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        do
        {
            LoadOnce();
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Публикует материал текущих настроек; битая пара не публикуется.</summary>
    public void LoadOnce()
    {
        var current = settings.Current;
        var certPem = current?.PanelCertPem;
        var keyPem = current?.PanelKeyPem;
        if (string.IsNullOrWhiteSpace(certPem) || string.IsNullOrWhiteSpace(keyPem))
        {
            store.Publish(null, "missing");
            return;
        }

        var materialKey = certPem + "\n" + keyPem;
        if (store.IsSameMaterial(materialKey))
            return;

        try
        {
            var certificate = TlsMaterial.LoadPemPair(certPem, keyPem);
            store.Publish(certificate, materialKey);
        }
        catch (Exception e) when (e is ArgumentException or System.Security.Cryptography.CryptographicException or FormatException)
        {
            logger.LogWarning("panel TLS material is broken — HTTPS certificate is not published: {Reason}", e.Message);
            store.Publish(null, materialKey);
        }
    }
}
