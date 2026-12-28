using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;

namespace DataCluster.EtcdNode.UnitTests.Tls;

// Чистые функции f-api-tls (arch/etcdnode/processes/f-api-tls.md §2–§4):
// JSON-материал, выпуск серверного/клиентского серта, EKU/цепочка/SAN/срок.
public class ApiTlsMaterialTests
{
    private static readonly string[] CanonicalDns =
    [
        "etcdnode", "etcd-seed", "etcd-node-00a3-7f3c9a21b4e60d58", "etcd-node-00a3-8f3c9a21b4e60d58",
    ];
    private static readonly IPAddress[] CanonicalIp = [IPAddress.Parse("127.0.0.1")];

    private static (string CaPem, string CaKeyPem) Ca { get; } = TestPki.GenerateCa("api-tls-unit");
    private static ApiTlsCaMaterial CaMaterial { get; } = new(Ca.CaPem, Ca.CaKeyPem);
    private static DateTimeOffset Now { get; } = DateTimeOffset.UtcNow;

    [Fact]
    public void ServerParse_FullOptionalAndBroken()
    {
        var full = ApiTlsJson.ParseServer(
            """{"cert_pem":"C","key_pem":"K","client_ca_pem":"CA","client_ca_key_pem":"CAKEY","updated_unix":1,"updated_by":"seed"}""");
        full.Should().NotBeNull();
        full!.ClientCaPem.Should().Be("CA");
        full.ClientCaKeyPem.Should().Be("CAKEY");

        var optional = ApiTlsJson.ParseServer("""{"cert_pem":"C","key_pem":"K"}""");
        optional.Should().NotBeNull();
        optional!.ClientCaPem.Should().BeNull();

        ApiTlsJson.ParseServer("{broken").Should().BeNull();
        ApiTlsJson.ParseServer("""{"key_pem":"K"}""").Should().BeNull();
    }

    [Fact]
    public void ClientParseAndSerialize()
    {
        var material = new ApiTlsClientMaterial("C", "K", 1756500000, "etcdnode");
        var json = ApiTlsJson.SerializeClient(material);
        var parsed = ApiTlsJson.ParseClient(json);

        parsed.Should().Be(material);
        json.Should().NotContain("client_ca");
        ApiTlsJson.ParseClient("{broken").Should().BeNull();
    }

    [Fact]
    public void IssuedServerCertificate_IsValidAgainstCaAndSan()
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            CaMaterial, CanonicalDns, CanonicalIp, Now);
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);

        ApiTlsValidator.IsServer(cert, ca, CanonicalDns, CanonicalIp, Now).Should().BeTrue();
        cert.Subject.Should().Contain("CN=etcdnode");
    }

    [Fact]
    public void ServerCertificate_MissingLoopbackIp_IsInvalid()
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            CaMaterial, CanonicalDns, [], Now);
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);

        ApiTlsValidator.IsServer(cert, ca, CanonicalDns, CanonicalIp, Now).Should().BeFalse();
    }

    [Fact]
    public void ServerCertificate_MissingCanonicalMember_IsInvalid()
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            CaMaterial, ["etcdnode", "etcd-seed", "etcd-node-00a3-7f3c9a21b4e60d58"], CanonicalIp, Now);
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);

        ApiTlsValidator.IsServer(cert, ca, CanonicalDns, CanonicalIp, Now).Should().BeFalse();
    }

    [Fact]
    public void IssuedClientCertificate_IsValidAgainstItsCa()
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(CaMaterial, "app", Now);
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);

        ApiTlsValidator.IsClient(cert, ca, Now).Should().BeTrue();
        cert.Subject.Should().Contain("CN=app");
    }

    [Fact]
    public void ClientCertificate_FromForeignCa_IsInvalid()
    {
        var foreign = TestPki.GenerateCa("foreign");
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(
            new ApiTlsCaMaterial(foreign.CaPem, foreign.CaKeyPem), "app", Now);
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);

        ApiTlsValidator.IsClient(cert, ca, Now).Should().BeFalse();
    }

    [Fact]
    public void ServerCertificate_WithClientEku_IsInvalid()
    {
        using var cert = IssueWithEku("etcdnode", "1.3.6.1.5.5.7.3.2");
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);

        ApiTlsValidator.IsServer(cert, ca, CanonicalDns, CanonicalIp, Now).Should().BeFalse();
    }

    [Fact]
    public void ClientCertificate_WithServerEku_IsInvalid()
    {
        using var cert = IssueWithEku("app", "1.3.6.1.5.5.7.3.1");
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);

        ApiTlsValidator.IsClient(cert, ca, Now).Should().BeFalse();
    }

    [Fact]
    public void IssueClient_WithNowBeforeCaNotBefore_ClampsNotBeforeToIssuer()
    {
        // Дата-зависимый отказ: createdUnix из сида может быть раньше NotBefore CA.
        var now = DateTimeOffset.FromUnixTimeSeconds(1756500000);
        var ca = TestPki.GenerateCa("api-tls-unit");
        var material = new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem);

        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(material, "etcdnode", now);
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var caCert = X509Certificate2.CreateFromPem(ca.CaPem);

        cert.NotBefore.Should().BeOnOrAfter(caCert.NotBefore);
        cert.NotAfter.Should().BeOnOrAfter(cert.NotBefore);
        cert.NotAfter.Should().BeOnOrBefore(caCert.NotAfter);
    }

    [Fact]
    public void Certificate_AfterNotAfter_IsInvalid()
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(CaMaterial, "app", Now);
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);

        ApiTlsValidator.IsClient(cert, ca, cert.NotAfter.AddSeconds(1)).Should().BeFalse();
    }

    [Fact]
    public void ServerSerialization_SavesBothCaFields()
    {
        var material = new ApiTlsServerMaterial("C", "K", "CA", "CAKEY", 1, "etcdnode");
        var json = ApiTlsJson.SerializeServer(material);

        json.Should().Contain("\"client_ca_pem\":\"CA\"");
        json.Should().Contain("\"client_ca_key_pem\":\"CAKEY\"");
        json.Should().Contain("\"updated_by\":\"etcdnode\"");
        ApiTlsJson.ParseServer(json).Should().Be(material);

        var withoutCa = ApiTlsJson.SerializeServer(material with { ClientCaPem = "", ClientCaKeyPem = null });
        withoutCa.Should().NotContain("client_ca");
    }

    private static X509Certificate2 IssueWithEku(string commonName, string ekuOid)
    {
        using var issuerRsa = RSA.Create();
        issuerRsa.ImportFromPem(Ca.CaKeyPem);
        using var issuer = X509Certificate2.CreateFromPem(Ca.CaPem, Ca.CaKeyPem);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ekuOid)], true));
        // Негативный EKU-серт должен оставаться внутри срока issuer.
        var notAfter = issuer.NotAfter < Now.AddDays(3650)
            ? issuer.NotAfter
            : Now.AddDays(3650);
        return request.Create(issuer, Now.AddMinutes(-5), notAfter, Guid.NewGuid().ToByteArray());
    }
}
