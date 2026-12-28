using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DataCluster.EtcdNode.Core.Tls;

/// <summary>CA-материал выпуска клиентских и серверного сертов API
/// (arch/etcdnode/processes/f-api-tls.md §2/§4): client_ca_pem + client_ca_key_pem.</summary>
public sealed record ApiTlsCaMaterial(string CaPem, string CaKeyPem);

/// <summary>Управляемый выпуск сертов API (.NET RSA/CertificateRequest, без
/// P/Invoke): CN, EKU, срок 3650 дней и подпись материалом CA.</summary>
public static class ApiTlsCertificateFactory
{
    public static (string CertPem, string KeyPem) IssueServer(
        ApiTlsCaMaterial ca,
        IReadOnlyCollection<string> dnsNames,
        IReadOnlyCollection<System.Net.IPAddress> ipAddresses,
        DateTimeOffset now)
        => IssueServer(ca, "etcdnode", dnsNames, ipAddresses, now);

    /// <summary>Выпуск серверного серта с произвольным CN (серт managed-узла
    /// /workers/api_tls/servers/etcdnode/&lt;name&gt;, arch/etcdnode/00-etcd-contract.md §1).</summary>
    public static (string CertPem, string KeyPem) IssueServer(
        ApiTlsCaMaterial ca,
        string commonName,
        IReadOnlyCollection<string> dnsNames,
        IReadOnlyCollection<System.Net.IPAddress> ipAddresses,
        DateTimeOffset now)
    {
        var (request, rsa) = CreateRequest(commonName, "1.3.6.1.5.5.7.3.1", dnsNames, ipAddresses);
        using (rsa)
            return Issue(ca, request, rsa, now);
    }

    public static (string CertPem, string KeyPem) IssueClient(
        ApiTlsCaMaterial ca, string name, DateTimeOffset now)
    {
        var (request, rsa) = CreateRequest(name, "1.3.6.1.5.5.7.3.2", [], []);
        using (rsa)
            return Issue(ca, request, rsa, now);
    }

    /// <summary>Серверный серт одного контейнера воркера: CN и SAN =
    /// DNS-имя именно этого контейнера, EKU serverAuth
    /// (arch/etcdnode/00-etcd-contract.md §1).</summary>
    public static (string CertPem, string KeyPem) IssueWorkerServer(
        ApiTlsCaMaterial ca, string dnsName, DateTimeOffset now)
    {
        var (request, rsa) = CreateRequest(dnsName, "1.3.6.1.5.5.7.3.1", [dnsName], []);
        using (rsa)
            return Issue(ca, request, rsa, now);
    }

    private static (CertificateRequest Request, RSA Rsa) CreateRequest(
        string commonName,
        string ekuOid,
        IReadOnlyCollection<string> dnsNames,
        IReadOnlyCollection<System.Net.IPAddress> ipAddresses)
    {
        var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new System.Security.Cryptography.Oid(ekuOid)], true));
        var san = new SubjectAlternativeNameBuilder();
        foreach (var dns in dnsNames.Distinct(StringComparer.Ordinal))
            san.AddDnsName(dns);
        foreach (var ip in ipAddresses.Distinct())
            san.AddIpAddress(ip);
        if (dnsNames.Count > 0 || ipAddresses.Count > 0)
            request.CertificateExtensions.Add(san.Build());
        return (request, rsa);
    }

    private static (string CertPem, string KeyPem) Issue(
        ApiTlsCaMaterial ca, CertificateRequest request, RSA rsa, DateTimeOffset now)
    {
        using var issuerRsa = RSA.Create();
        issuerRsa.ImportFromPem(ca.CaKeyPem);
        using var issuer = X509Certificate2.CreateFromPem(ca.CaPem, ca.CaKeyPem);
        // Серт не может пережить issuer; тестовый CA живёт меньше 3650 дней.
        var notAfter = now.AddDays(3650);
        if (issuer.NotAfter < notAfter)
            notAfter = issuer.NotAfter;
        // created_unix сида может быть раньше startDate издателя (дата-зависимый
        // отказ): зажимаем notBefore в диапазон валидности issuer, не меняя
        // updated_unix декларации; при инверсии окна — fail-fast.
        var issuerNotBefore = issuer.NotBefore;
        var notBefore = now.AddMinutes(-5) < issuerNotBefore
            ? issuerNotBefore
            : now.AddMinutes(-5);
        if (notAfter < notBefore)
            throw new ArgumentException(
                "certificate validity window is empty after clamping to issuer validity", nameof(now));
        using var cert = request.Create(issuer, notBefore, notAfter, Guid.NewGuid().ToByteArray());
        return (NormalizePem(cert.ExportCertificatePem()), NormalizePem(rsa.ExportPkcs8PrivateKeyPem()));
    }

    private static string NormalizePem(string pem)
        => pem.ReplaceLineEndings("\n").TrimEnd() + "\n";
}
