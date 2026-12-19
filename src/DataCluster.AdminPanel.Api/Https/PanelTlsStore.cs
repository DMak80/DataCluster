using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DataCluster.AdminPanel.Api.Https;

/// <summary>
/// Публикует активный серверный серт панели для Kestrel. Пока валидного
/// серта нет, HTTPS-рукопожатие невозможно (healthcheck панели не проходит).
/// </summary>
public sealed class PanelTlsStore
{
    private volatile X509Certificate2? _active;
    private string? _fingerprint;
    private string? _materialKey;

    public X509Certificate2? ActiveCertificate => _active;

    public string? Fingerprint => _fingerprint;

    internal bool IsSameMaterial(string materialKey) => _materialKey == materialKey;

    internal void Publish(X509Certificate2? certificate, string materialKey)
    {
        _materialKey = materialKey;
        _active = certificate;
        _fingerprint = certificate is null
            ? null
            : Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();
    }
}
