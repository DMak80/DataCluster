using DataCluster.Shared.Tls;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Api.Https;

/// <summary>
/// Загружает серверный серт панели из env контейнера (`PanelTlsOptions`:
/// `ADMINPANEL_TLS__CERT/KEY`) один раз при старте и публикует в `PanelTlsStore`;
/// битая пара не публикуется.
/// </summary>
public sealed class PanelTlsLoader(
    IOptions<PanelTlsOptions> tls,
    PanelTlsStore store,
    ILogger<PanelTlsLoader> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LoadOnce();
        return Task.CompletedTask;
    }

    /// <summary>Публикует материал из env; битая пара не публикуется.</summary>
    public void LoadOnce()
    {
        var certPem = tls.Value.Cert;
        var keyPem = tls.Value.Key;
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
