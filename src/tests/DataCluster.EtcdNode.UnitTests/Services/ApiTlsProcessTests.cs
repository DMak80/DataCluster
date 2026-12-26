using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.Services;

// Лидерский процесс f-api-tls (arch/etcdnode/processes/f-api-tls.md §2–§5):
// отказ — Result.Failed без исключения; валидные ключи не переписываются.
public class ApiTlsProcessTests
{
    private const string Endpoint = "http://localhost:2379";
    private const string Name1 = "etcd-node-00a3-7f3c9a21b4e60d58";
    private const string Name2 = "etcd-node-00a3-8f3c9a21b4e60d58";
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static FakeEtcdGateway NewGateway()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        gateway.Members.Add(new EtcdMember(1, Name1, [$"http://{Name1}:2380"], [], false));
        return gateway;
    }

    private static ServiceCatalog Catalog(params ServiceDeclaration[] services)
        => new(services, []);

    private static ApiTlsProcess NewProcess(FakeEtcdGateway gateway, ServiceCatalog catalog)
        => new(gateway, [Endpoint], () => catalog, new FixedTimeProvider(Now),
            NullLogger<ApiTlsProcess>.Instance);

    private static string ServerJson(
        (string CertPem, string KeyPem) server,
        string caPem,
        string? caKeyPem,
        long updatedUnix = 1)
        => ApiTlsJson.SerializeServer(
            new ApiTlsServerMaterial(server.CertPem, server.KeyPem, caPem, caKeyPem, updatedUnix, "it"));

    [Fact]
    public async Task MissingServerKey_NoCaMaterial_FailsWithoutWrites()
    {
        var gateway = NewGateway();
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        gateway.Store.Should().BeEmpty();
    }

    [Fact]
    public async Task IncompleteServerKey_WithBothCaFields_IsReissuedWithFullSan()
    {
        var ca = TestPki.GenerateCa("api-tls");
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.CertKey] = ServerJson(
            TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, Name1),
            ca.CaPem, ca.CaKeyPem);
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ServerCertReissued.Should().BeTrue();
        var json = ApiTlsJson.ParseServer(gateway.Store[EtcdDomainKeys.CertKey])!;
        json.UpdatedBy.Should().Be("etcdnode");
        json.CertPem.Should().Contain("BEGIN CERTIFICATE");
        var dns = DnsNames(json.CertPem);
        dns.Should().Contain(["etcdnode", "etcd-seed", Name1, "localhost", "host.docker.internal"]);
        json.ClientCaPem.Should().Be(ca.CaPem);
        json.ClientCaKeyPem.Should().Be(ca.CaKeyPem);
    }

    [Fact]
    public async Task ServerIncompleteSan_IsReissued()
    {
        var ca = TestPki.GenerateCa("api-tls-san");
        var (serverCert, serverKey) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem),
            ["etcdnode", "etcd-seed", "localhost", "host.docker.internal"], [System.Net.IPAddress.Parse("127.0.0.1")], Now);
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.CertKey] = ServerJson((serverCert, serverKey), ca.CaPem, ca.CaKeyPem);
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ServerCertReissued.Should().BeTrue();
        DnsNames(ApiTlsJson.ParseServer(gateway.Store[EtcdDomainKeys.CertKey])!.CertPem)
            .Should().Contain(Name1);
    }

    [Fact]
    public async Task ValidServer_IsNotRewritten()
    {
        var ca = TestPki.GenerateCa("api-tls-valid");
        var (serverCert, serverKey) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem),
            CanonicalDns(), [System.Net.IPAddress.Parse("127.0.0.1")], Now);
        var original = ServerJson((serverCert, serverKey), ca.CaPem, ca.CaKeyPem, 42);
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.CertKey] = original;
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ServerCertReissued.Should().BeFalse();
        gateway.Store[EtcdDomainKeys.CertKey].Should().Be(original);
    }

    [Fact]
    public async Task BrokenServerJson_FailsWithoutChange()
    {
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.CertKey] = "{broken";
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        gateway.Store[EtcdDomainKeys.CertKey].Should().Be("{broken");
    }

    [Fact]
    public async Task MissingClientCaKey_FailsWithoutChange()
    {
        var ca = TestPki.GenerateCa("api-tls-nokey");
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.CertKey] = ServerJson(
            TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, "etcdnode"),
            ca.CaPem, null);
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        gateway.Store.Keys.Should().ContainSingle().Which.Should().Be(EtcdDomainKeys.CertKey);
    }

    [Fact]
    public async Task BrokenClientCaPem_Fails()
    {
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.CertKey] = ServerJson(
            ("CERT", "KEY"), "not-a-pem", "not-a-key");
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        gateway.Store.Should().NotContainKey("/workers/api_tls/clients/app");
    }

    [Fact]
    public async Task MissingClientCert_IsIssued()
    {
        var gateway = ValidServerGateway();
        var declaration = new ServiceDeclaration(
            "app", "probe:dev", 1, [], new Dictionary<string, string>(), true);
        var process = NewProcess(gateway, Catalog(declaration));

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var material = ApiTlsJson.ParseClient(gateway.Store["/workers/api_tls/clients/app"])!;
        material.CertPem.Should().Contain("BEGIN CERTIFICATE");
        material.KeyPem.Should().Contain("PRIVATE KEY");
        material.UpdatedBy.Should().Be("etcdnode");
        using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
        using var ca = X509Certificate2.CreateFromPem(ValidCa.CaPem);
        ApiTlsValidator.IsClient(cert, ca, Now).Should().BeTrue();
    }

    [Fact]
    public async Task ValidClientCert_IsNotRewritten()
    {
        var gateway = ValidServerGateway();
        var declaration = new ServiceDeclaration(
            "app", "probe:dev", 1, [], new Dictionary<string, string>(), true);
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(ValidCaMaterial, "app", Now);
        var original = ApiTlsJson.SerializeClient(new ApiTlsClientMaterial(certPem, keyPem, 42, "it"));
        gateway.Store["/workers/api_tls/clients/app"] = original;
        // Безусловный выпуск s3worker для этого теста — no-op, чтобы ClientCertsWritten
        // отражал только проверяемую декларацию сервиса.
        var (s3CertPem, s3KeyPem) = ApiTlsCertificateFactory.IssueClient(ValidCaMaterial, "s3worker", Now);
        gateway.Store["/workers/api_tls/clients/s3worker"] = ApiTlsJson.SerializeClient(
            new ApiTlsClientMaterial(s3CertPem, s3KeyPem, 42, "it"));
        var process = NewProcess(gateway, Catalog(declaration));

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ClientCertsWritten.Should().Be(0);
        gateway.Store["/workers/api_tls/clients/app"].Should().Be(original);
    }

    [Fact]
    public async Task BrokenForeignOrExpiredClientCert_IsReissued()
    {
        var declaration = new ServiceDeclaration(
            "app", "probe:dev", 1, [], new Dictionary<string, string>(), true);

        var broken = ValidServerGateway();
        broken.Store["/workers/api_tls/clients/app"] = "{broken";
        var foreign = ValidServerGateway();
        var foreignCa = TestPki.GenerateCa("foreign");
        var (foreignCert, foreignKey) = ApiTlsCertificateFactory.IssueClient(
            new ApiTlsCaMaterial(foreignCa.CaPem, foreignCa.CaKeyPem), "app", Now);
        foreign.Store["/workers/api_tls/clients/app"] = ApiTlsJson.SerializeClient(
            new ApiTlsClientMaterial(foreignCert, foreignKey, 1, "foreign"));
        var expired = ValidServerGateway();
        var (expiredCert, expiredKey) = ExpiredClientCert();
        expired.Store["/workers/api_tls/clients/app"] = ApiTlsJson.SerializeClient(
            new ApiTlsClientMaterial(expiredCert, expiredKey, 1, "expired"));

        var (s3CertPem, s3KeyPem) = ApiTlsCertificateFactory.IssueClient(ValidCaMaterial, "s3worker", Now);
        var s3WorkerOriginal = ApiTlsJson.SerializeClient(
            new ApiTlsClientMaterial(s3CertPem, s3KeyPem, 42, "it"));
        foreach (var gateway in new[] { broken, foreign, expired })
        {
            // Безусловный выпуск s3worker для этого теста — no-op, чтобы ClientCertsWritten
            // отражал только перевыпуск проверяемой декларации сервиса.
            gateway.Store["/workers/api_tls/clients/s3worker"] = s3WorkerOriginal;
            var process = NewProcess(gateway, Catalog(declaration));
            var result = await process.TickAsync(CancellationToken.None);

            result.IsSuccess.Should().BeTrue();
            result.Value!.ClientCertsWritten.Should().Be(1);
            var material = ApiTlsJson.ParseClient(gateway.Store["/workers/api_tls/clients/app"])!;
            material.UpdatedBy.Should().Be("etcdnode");
            using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
            using var ca = X509Certificate2.CreateFromPem(ValidCa.CaPem);
            ApiTlsValidator.IsClient(cert, ca, Now).Should().BeTrue();
        }
    }

    [Fact]
    public async Task FirstClientPutFailure_DoesNotBlockSecond()
    {
        var gateway = ValidServerGateway();
        var first = new ServiceDeclaration(
            "first", "probe:dev", 1, [], new Dictionary<string, string>(), true);
        var second = new ServiceDeclaration(
            "second", "probe:dev", 1, [], new Dictionary<string, string>(), true);
        gateway.FailPutKeys.Add("/workers/api_tls/clients/first");
        var process = NewProcess(gateway, Catalog(first, second));

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        gateway.Store.Should().NotContainKey("/workers/api_tls/clients/first");
        gateway.Store.Should().ContainKey("/workers/api_tls/clients/second")
            .WhoseValue.Should().Contain("\"updated_by\":\"etcdnode\"");
    }

    private static (string CaPem, string CaKeyPem) ValidCa { get; } = TestPki.GenerateCa("api-tls-process");
    private static ApiTlsCaMaterial ValidCaMaterial { get; } = new(ValidCa.CaPem, ValidCa.CaKeyPem);

    private static FakeEtcdGateway ValidServerGateway()
    {
        var gateway = NewGateway();
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            ValidCaMaterial, CanonicalDns(), [System.Net.IPAddress.Parse("127.0.0.1")], Now);
        gateway.Store[EtcdDomainKeys.CertKey] = ServerJson(
            (certPem, keyPem), ValidCa.CaPem, ValidCa.CaKeyPem);
        return gateway;
    }

    private static string[] CanonicalDns()
    {
        var dns = new List<string>
        {
            "etcdnode", "etcd-seed", "localhost", "host.docker.internal",
        };
        dns.Add(Name1);
        return [.. dns];
    }

    [Fact]
    public async Task EnsureServerCertCoversAsync_ReissuesWithPendingMemberName()
    {
        // Arrange — валидный серверный серт покрывает текущих членов, но не нового члена
        var ca = TestPki.GenerateCa("api-tls-pending");
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem),
            CanonicalDns(), [System.Net.IPAddress.Parse("127.0.0.1")], Now);
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.CertKey] = ServerJson((certPem, keyPem), ca.CaPem, ca.CaKeyPem, 42);
        var process = NewProcess(gateway, Catalog());

        // Act — имя нового члена ДО создания его контейнера (f-api-tls.md §3)
        var result = await process.EnsureServerCertCoversAsync(Name2, CancellationToken.None);

        // Assert — перевыпуск с SAN нового имени, CA-поля сохранены
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var json = ApiTlsJson.ParseServer(gateway.Store[EtcdDomainKeys.CertKey])!;
        DnsNames(json.CertPem).Should().Contain([Name1, Name2]);
        json.UpdatedBy.Should().Be("etcdnode");
        json.ClientCaPem.Should().Be(ca.CaPem);
        json.ClientCaKeyPem.Should().Be(ca.CaKeyPem);
    }

    private static IReadOnlyList<string> DnsNames(string certPem)
    {
        // SYSLIB0057: загрузка из PEM выполняется управляемым DER-лоадером .NET 11.
        var der = Convert.FromBase64String(string.Concat(certPem
            .Split('\n')
            .Where(line => !line.Contains("-----", StringComparison.Ordinal))
            .Select(line => line.Trim())));
        using var cert = X509CertificateLoader.LoadCertificate(der);
        return cert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
            .SelectMany(e => e.EnumerateDnsNames())
            .ToArray();
    }

    private static (string CertPem, string KeyPem) ExpiredClientCert()
    {
        using var issuerRsa = RSA.Create();
        issuerRsa.ImportFromPem(ValidCa.CaKeyPem);
        using var issuer = X509Certificate2.CreateFromPem(ValidCa.CaPem, ValidCa.CaKeyPem);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=app", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.2")], true));
        using var cert = request.Create(
            issuer, issuer.NotBefore.AddSeconds(1), Now.AddSeconds(-1), Guid.NewGuid().ToByteArray());
        return (cert.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    // Безусловный выпуск /workers/api_tls/clients/s3worker вне деклараций сервисов
    // (arch/etcdnode/processes/f-api-tls.md §1/§4, 00-etcd-contract.md §1/§2).
    [Fact]
    public async Task S3WorkerClientCert_IsIssuedWithoutServiceDeclaration()
    {
        var gateway = ValidServerGateway();
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        gateway.Store.ContainsKey("/workers/api_tls/clients/s3worker")
            .Should().BeTrue("f-api-tls §4: unconditional s3worker client cert");
        var material = ApiTlsJson.ParseClient(gateway.Store["/workers/api_tls/clients/s3worker"])!;
        material.Should().NotBeNull();
        material.UpdatedBy.Should().Be("etcdnode");
        using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
        using var ca = X509Certificate2.CreateFromPem(ValidCa.CaPem);
        ApiTlsValidator.IsClient(cert, ca, Now).Should().BeTrue();
    }

    [Fact]
    public async Task S3WorkerClientCert_ValidKey_IsNotReissued()
    {
        var gateway = ValidServerGateway();
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(ValidCaMaterial, "s3worker", Now);
        var original = ApiTlsJson.SerializeClient(new ApiTlsClientMaterial(certPem, keyPem, 42, "it"));
        gateway.Store["/workers/api_tls/clients/s3worker"] = original;
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ClientCertsWritten.Should().Be(0);
        gateway.Store["/workers/api_tls/clients/s3worker"].Should().Be(original);
        ApiTlsJson.ParseClient(gateway.Store["/workers/api_tls/clients/s3worker"])!.UpdatedUnix
            .Should().Be(42);
    }

    [Fact]
    public async Task S3WorkerClientCert_InvalidKey_IsReissued()
    {
        var gateway = ValidServerGateway();
        var (otherCert, otherKey) = TestPki.IssueCertificate(ValidCa.CaPem, ValidCa.CaKeyPem, "other");
        gateway.Store["/workers/api_tls/clients/s3worker"] = ApiTlsJson.SerializeClient(
            new ApiTlsClientMaterial(otherCert, otherKey, 1, "it"));
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var material = ApiTlsJson.ParseClient(gateway.Store["/workers/api_tls/clients/s3worker"])!;
        material.Should().NotBeNull();
        material.UpdatedBy.Should().Be("etcdnode");
        material.UpdatedUnix.Should().BeGreaterThan(1);
        using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
        using var ca = X509Certificate2.CreateFromPem(ValidCa.CaPem);
        cert.Subject.Should().Contain("CN=s3worker");
        ApiTlsValidator.IsClient(cert, ca, Now).Should().BeTrue();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
