using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Parsing;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerCertParserTests
{
    private static readonly (string CaPem, string CaKeyPem) Ca = TestPki.GenerateCa();

    [Fact]
    public void NullKv_NoCertNoError()
    {
        var result = WorkerCertParser.Parse("/workers/api_tls/etcdnode", null, extractClientCa: true);

        result.Cert.Should().BeNull();
        result.Error.Should().BeNull();
        result.ClientCaPem.Should().BeNull();
    }

    [Fact]
    public void ValidKey_MetadataWithoutPem_AndClientCa()
    {
        var (certPem, keyPem) = TestPki.Issue(Ca.CaPem, Ca.CaKeyPem, "etcdnode-api", TestPki.ServerAuth);
        var json = $$"""{"cert_pem":{{System.Text.Json.JsonSerializer.Serialize(certPem)}},"key_pem":{{System.Text.Json.JsonSerializer.Serialize(keyPem)}},"client_ca_pem":{{System.Text.Json.JsonSerializer.Serialize(Ca.CaPem)}},"updated_unix":1757000000,"updated_by":"etcdnode"}""";

        var result = WorkerCertParser.Parse("/workers/api_tls/etcdnode", new Kv("/workers/api_tls/etcdnode", json, 1), extractClientCa: true);

        result.Error.Should().BeNull();
        result.Cert!.Thumbprint.Should().HaveLength(64);
        result.Cert.Subject.Should().Contain("etcdnode-api");
        result.Cert.San.Should().Contain("etcdnode-api");
        result.ClientCaPem.Should().Be(Ca.CaPem);
        result.RawData.Should().NotBeNull();
    }

    [Fact]
    public void BrokenJsonAndPem_AreParseErrors()
    {
        var brokenJson = WorkerCertParser.Parse("/workers/api_tls/etcdnode", new Kv("k", "{not-json", 1));
        var brokenPem = WorkerCertParser.Parse("/workers/api_tls/etcdnode",
            new Kv("k", """{"cert_pem":"-----BEGIN CERTIFICATE-----\nZZ\n-----END CERTIFICATE-----"}""", 1));

        brokenJson.Cert.Should().BeNull();
        brokenJson.Error.Should().NotBeNull();
        brokenPem.Cert.Should().BeNull();
        brokenPem.Error.Should().NotBeNull();
    }
}

/// <summary>Локальный PKI-хелпер тестов: CA и выпуск листьев с нужным EKU.</summary>
internal static class TestPki
{
    public const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    public const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    public static (string CaPem, string CaKeyPem) GenerateCa()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=test-ca", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var ca = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return (ca.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    public static (string CertPem, string KeyPem) Issue(
        string caPem, string caKeyPem, string commonName, string? ekuOid = null, bool caIssued = true,
        DateTimeOffset? notAfter = null)
    {
        using var leafKey = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(commonName);
        san.AddIpAddress(System.Net.IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        if (ekuOid is not null)
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid(ekuOid) }, critical: false));

        var end = notAfter ?? DateTimeOffset.UtcNow.AddDays(30);
        X509Certificate2 cert;
        if (caIssued)
        {
            using var ca = X509Certificate2.CreateFromPem(caPem);
            using var caKey = RSA.Create();
            caKey.ImportFromPem(caKeyPem);
            using var withKey = ca.CopyWithPrivateKey(caKey);
            if (end > withKey.NotAfter)
                end = withKey.NotAfter;
            cert = request.Create(withKey, DateTimeOffset.UtcNow.AddDays(-1), end, RandomNumberGenerator.GetBytes(8));
        }
        else
        {
            cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), end);
        }

        using (cert)
            return (cert.ExportCertificatePem(), leafKey.ExportPkcs8PrivateKeyPem());
    }

    public static (string CertPem, string KeyPem) SelfSigned(string commonName, string? ekuOid = null, DateTimeOffset? notBefore = null, DateTimeOffset? notAfter = null)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(System.Net.IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        if (ekuOid is not null)
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid(ekuOid) }, critical: false));
        using var cert = request.CreateSelfSigned(notBefore ?? DateTimeOffset.UtcNow.AddDays(-1), notAfter ?? DateTimeOffset.UtcNow.AddDays(30));
        return (cert.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }
}
