using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DataCluster.StartupPanel.Core.Tls;

/// <summary>Генерация per-install TLS-пакета на управляемом .NET
/// (arch/startup-panel/04-tls-zip.md §1): CA `datacluster-install-ca`
/// (RSA 4096, 3650 дней), серверный серт CN `etcdnode` (RSA 2048, serverAuth,
/// SAN как deploy/tls/gen.sh), клиентский серт CN `seed` (clientAuth).
/// Openssl/CLI и P/Invoke не используются.</summary>
public static class TlsGenerator
{
    public const string CaCn = "datacluster-install-ca";
    public const string ServerCn = "etcdnode";
    public const string ClientCn = "seed";
    public const string InternalClientCn = "etcdnode";
    public const int CaKeyBits = 4096;
    public const int LeafKeyBits = 2048;
    public const int Days = 3650;
    public const string BootstrapCaCn = "datacluster-bootstrap-ca";
    public const int BootstrapDays = 1;

    /// <summary>Базовые DNS-имена SAN bootstrap-пакета (1:1 с deploy/tls/gen.sh):
    /// без предсказуемых managed-имён; динамические имена добавляет лидер
    /// (arch/startup-panel/04-tls-zip.md, arch/etcdnode/00-etcd-contract.md §1).</summary>
    public static readonly string[] ServerSanDns =
    [
        "etcdnode", "etcd-seed",
        "localhost", "host.docker.internal",
    ];

    public static TlsPackage Generate()
    {
        // CA: RSA 4096, самоподписанный, basicConstraints critical CA=true.
        using var caRsa = RSA.Create(CaKeyBits);
        var caRequest = new CertificateRequest(
            $"CN={CaCn}", caRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, false, 0, true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        using var caCert = caRequest.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(Days));

        var notBefore = DateTimeOffset.UtcNow.AddDays(-1);
        var notAfter = DateTimeOffset.UtcNow.AddDays(Days);

        // Серверный серт: CN etcdnode, serverAuth, SAN (DNS + 127.0.0.1).
        using var serverRsa = RSA.Create(LeafKeyBits);
        var serverRequest = new CertificateRequest(
            $"CN={ServerCn}", serverRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        serverRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));
        serverRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            critical: true));
        serverRequest.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        var san = new SubjectAlternativeNameBuilder();
        foreach (var dns in ServerSanDns)
            san.AddDnsName(dns);
        san.AddIpAddress(System.Net.IPAddress.Parse("127.0.0.1"));
        serverRequest.CertificateExtensions.Add(san.Build());
        using var serverCert = serverRequest.Create(
            caCert.SubjectName, X509SignatureGenerator.CreateForRSA(caRsa, RSASignaturePadding.Pkcs1),
            notBefore, notAfter, GenerateSerial());

        // Клиентский серт: CN seed, clientAuth, без SAN (как gen.sh).
        using var clientRsa = RSA.Create(LeafKeyBits);
        var clientRequest = new CertificateRequest(
            $"CN={ClientCn}", clientRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        clientRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));
        clientRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            critical: true));
        clientRequest.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], critical: false));
        using var clientCert = clientRequest.Create(
            caCert.SubjectName, X509SignatureGenerator.CreateForRSA(caRsa, RSASignaturePadding.Pkcs1),
            notBefore, notAfter, GenerateSerial());

        return new TlsPackage(
            CaPem: caCert.ExportCertificatePem(),
            ServerCertPem: serverCert.ExportCertificatePem(),
            ServerKeyPem: serverRsa.ExportPkcs8PrivateKeyPem(),
            ClientCertPem: clientCert.ExportCertificatePem(),
            ClientKeyPem: clientRsa.ExportPkcs8PrivateKeyPem(),
            CaKeyPem: caRsa.ExportPkcs8PrivateKeyPem());
    }

    /// <summary>Временный бутстрап-материал прогона (arch/startup-panel/04-tls-zip.md §1):
    /// CA CN `datacluster-bootstrap-ca` (RSA 4096, самоподписанный, 1 день) и
    /// клиентский серт CN `seed`, EKU clientAuth (RSA 2048, 1 день), без SAN.
    /// Генерируется каждым стартом; только в памяти прогона; в ZIP не входит.</summary>
    public static BootstrapTlsPackage GenerateBootstrap()
    {
        var now = DateTimeOffset.UtcNow;
        var notBefore = now.AddMinutes(-5);
        var notAfter = notBefore.AddDays(BootstrapDays);

        using var caRsa = RSA.Create(CaKeyBits);
        var caRequest = new CertificateRequest(
            $"CN={BootstrapCaCn}", caRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, false, 0, true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        using var caCert = caRequest.CreateSelfSigned(notBefore, notAfter);

        using var clientRsa = RSA.Create(LeafKeyBits);
        var clientRequest = new CertificateRequest(
            $"CN={ClientCn}", clientRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        clientRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));
        clientRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            critical: true));
        clientRequest.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], critical: false));
        using var clientCert = clientRequest.Create(
            caCert.SubjectName,
            X509SignatureGenerator.CreateForRSA(caRsa, RSASignaturePadding.Pkcs1),
            notBefore, notAfter, GenerateSerial());

        return new BootstrapTlsPackage(
            BootstrapCaCertPem: caCert.ExportCertificatePem(),
            BootstrapCaKeyPem: caRsa.ExportPkcs8PrivateKeyPem(),
            BootstrapClientCertPem: clientCert.ExportCertificatePem(),
            BootstrapClientKeyPem: clientRsa.ExportPkcs8PrivateKeyPem());
    }

    /// <summary>Внутренний клиентский серт seed CN `etcdnode` (EKU clientAuth,
    /// RSA 2048, 3650 дней), подписанный CA контура из CaKeyPem
    /// (arch/startup-panel/04-tls-zip.md §1, arch/etcdnode/09-api-sections.md §3).
    /// Только в памяти панели (runtime-пакет); в ZIP не входит; каждый вызов — новый ключ/серийный.</summary>
    public static TlsPackage WithInternalClient(TlsPackage tls)
    {
        if (tls.CaKeyPem is not { Length: > 0 } caKeyPem)
            throw new ApplicationException("TLS runtime package incomplete: CA key is missing");

        using var caCert = X509Certificate2.CreateFromPem(tls.CaPem);
        using var caRsa = RSA.Create();
        caRsa.ImportFromPem(caKeyPem);
        using var rsa = RSA.Create(LeafKeyBits);
        var request = new CertificateRequest(
            $"CN={InternalClientCn}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.2")], critical: false));
        using var cert = request.Create(
            caCert.SubjectName,
            X509SignatureGenerator.CreateForRSA(caRsa, RSASignaturePadding.Pkcs1),
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(Days), GenerateSerial());
        return tls with
        {
            InternalClientCertPem = cert.ExportCertificatePem(),
            InternalClientKeyPem = rsa.ExportPkcs8PrivateKeyPem(),
        };
    }

    /// <summary>Самоподписанный HTTPS-серт панели под текущий docker-хост
    /// (arch/startup-panel/04-tls-zip.md §1): CN/SAN — хост, O — сеть,
    /// EKU serverAuth, RSA 2048, 3650 дней.</summary>
    public static TlsPackage WithPanelCertificate(TlsPackage tls, string host, string network)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ApplicationException("хост docker-подключения не определён");
        if (string.IsNullOrWhiteSpace(network))
            throw new ApplicationException("имя сети контура не определено");

        using var rsa = RSA.Create(LeafKeyBits);
        var builder = new X500DistinguishedNameBuilder();
        builder.AddCommonName(host);
        builder.AddOrganizationName(network);
        var request = new CertificateRequest(
            builder.Build(), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1")], critical: false));

        var san = new SubjectAlternativeNameBuilder();
        if (System.Net.IPAddress.TryParse(host, out var ipAddress))
            san.AddIpAddress(ipAddress);
        else
            san.AddDnsName(host);
        request.CertificateExtensions.Add(san.Build());

        var cert = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(Days));
        return tls with
        {
            PanelCertPem = cert.ExportCertificatePem(),
            PanelKeyPem = rsa.ExportPkcs8PrivateKeyPem(),
        };
    }

    private static byte[] GenerateSerial()
    {
        // 16 байт с положительным старшим битом и непустым.
        var serial = RandomNumberGenerator.GetBytes(16);
        serial[15] &= 0x7f;
        serial[15] |= 0x01;
        return serial;
    }
}
