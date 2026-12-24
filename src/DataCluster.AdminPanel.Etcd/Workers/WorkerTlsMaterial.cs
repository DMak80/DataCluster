using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.Shared.Tls;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>
/// mTLS-материал панели из env контейнера (ADMINPANEL_API__TLS__CLIENT_CERT/KEY/
/// CLIENT_CA_PEM; arch/adminpanel/01-architecture.md §6, §8): читается один раз
/// при старте; перевыпуск — пересозданием контейнера (e-services). Ошибки — без
/// секретов в логе.
/// </summary>
public sealed class WorkerTlsMaterial
{
    public WorkerTlsMaterial(IOptions<ApiTlsOptions> options, ILogger<WorkerTlsMaterial> logger)
    {
        var value = options.Value;
        ServerCaPem = string.IsNullOrWhiteSpace(value.ClientCaPem) ? null : value.ClientCaPem;
        if (string.IsNullOrWhiteSpace(value.ClientCert) || string.IsNullOrWhiteSpace(value.ClientKey))
        {
            if (!string.IsNullOrWhiteSpace(value.ClientCert) || !string.IsNullOrWhiteSpace(value.ClientKey))
                logger.LogWarning("ADMINPANEL_API__TLS__CLIENT_CERT/CLIENT_KEY is incomplete — mTLS client certificate is not used");
            return;
        }
        try
        {
            ClientCertificate = TlsMaterial.LoadPemPair(value.ClientCert, value.ClientKey);
        }
        catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
        {
            logger.LogWarning("ADMINPANEL_API__TLS__CLIENT_CERT/CLIENT_KEY is broken — mTLS client certificate is not used");
        }
    }

    /// <summary>Клиентский серт из env; null — нет/битый (mTLS-вызовы недоступны).</summary>
    public X509Certificate2? ClientCertificate { get; }

    /// <summary>CA из env для проверки серверных сертов; null — доверия нет.</summary>
    public string? ServerCaPem { get; }
}
