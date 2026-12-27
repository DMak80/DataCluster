using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.Shared.Tls;

namespace DataCluster.EtcdNode.Core.Tls;

/// <summary>Проверка серверного/клиентского серта API: срок, EKU, цепочка
/// против CA и полное покрытие SAN (arch/etcdnode/processes/f-api-tls.md §2–§4).</summary>
public static class ApiTlsValidator
{
    public static bool IsServer(
        X509Certificate2 cert,
        X509Certificate2 ca,
        IReadOnlyCollection<string> requiredDns,
        IReadOnlyCollection<System.Net.IPAddress> requiredIp,
        DateTimeOffset now)
        => cert.NotAfter > now
           && HasEku(cert, "1.3.6.1.5.5.7.3.1")
           && TlsChain.ValidateChain(cert, ca)
           && HasDnsNames(cert, requiredDns)
           && HasIpAddresses(cert, requiredIp);

    public static bool IsClient(X509Certificate2 cert, X509Certificate2 ca, DateTimeOffset now)
        => cert.NotAfter > now
           && HasEku(cert, "1.3.6.1.5.5.7.3.2")
           && TlsChain.ValidateChain(cert, ca);

    /// <summary>Валидация серта конкретного контейнера: точное совпадение CN
    /// с DNS-именем контейнера, SAN, EKU serverAuth и цепочка к главному CA.</summary>
    public static bool IsWorkerServer(
        X509Certificate2 cert, X509Certificate2 ca, string dnsName, DateTimeOffset now)
        => string.Equals(CommonName(cert), dnsName, StringComparison.Ordinal)
           && IsServer(cert, ca, [dnsName], [], now);

    /// <summary>Отпечаток серта по PEM: нижний hex SHA-256 от RawData
    /// (spec.md §4.2 условие 3; Program.cs:134–135). Невалидный PEM —
    /// <see cref="CryptographicException"/>.</summary>
    public static string Thumbprint(string certPem)
    {
        using var cert = X509Certificate2.CreateFromPem(certPem);
        return Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();
    }

    private static bool HasEku(X509Certificate2 cert, string oid)
        => cert.Extensions.OfType<X509EnhancedKeyUsageExtension>()
            .Any(e => e.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>()
                .Any(u => string.Equals(u.Value, oid, StringComparison.Ordinal)));

    private static bool HasDnsNames(X509Certificate2 cert, IEnumerable<string> required)
        => required.All(name => cert.Extensions
            .OfType<X509SubjectAlternativeNameExtension>()
            .Any(extension => extension.EnumerateDnsNames()
                .Any(value => string.Equals(value, name, StringComparison.Ordinal))));

    private static bool HasIpAddresses(X509Certificate2 cert, IEnumerable<System.Net.IPAddress> required)
        => required.All(ip => cert.Extensions
            .OfType<X509SubjectAlternativeNameExtension>()
            .Any(extension => extension.EnumerateIPAddresses()
                .Any(value => value.Equals(ip))));

    private static string? CommonName(X509Certificate2 cert)
    {
        foreach (var part in cert.Subject.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                return trimmed.Substring(3).Trim();
        }

        return null;
    }
}
