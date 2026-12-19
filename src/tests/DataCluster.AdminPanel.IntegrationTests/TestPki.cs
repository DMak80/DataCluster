using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>Тестовый PKI: CA, серверные/клиентские листья и self-signed серт панели.</summary>
public static class TestPki
{
    public const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    public const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    public static (string CaPem, string CaKeyPem) GenerateCa()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=datacluster-test-ca", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var ca = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return (ca.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    public static (string CertPem, string KeyPem) Issue(
        string caPem, string caKeyPem, string commonName, string ekuOid, params string[] dnsNames)
    {
        using var ca = X509Certificate2.CreateFromPem(caPem);
        using var caKey = RSA.Create();
        caKey.ImportFromPem(caKeyPem);
        using var withKey = ca.CopyWithPrivateKey(caKey);
        using var leafKey = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(commonName);
        foreach (var name in dnsNames)
            san.AddDnsName(name);
        san.AddIpAddress(System.Net.IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid(ekuOid) }, critical: false));
        using var cert = request.Create(
            withKey, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            RandomNumberGenerator.GetBytes(8));
        return (cert.ExportCertificatePem(), leafKey.ExportPkcs8PrivateKeyPem());
    }

    public static (string CertPem, string KeyPem) SelfSignedPanel(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(System.Net.IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid(ServerAuth) }, critical: false));
        using var cert = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return (cert.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    public static X509Certificate2 LoadPair(string certPem, string keyPem)
    {
        var pem = X509Certificate2.CreateFromPem(certPem, keyPem);
        return X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null);
    }
}
