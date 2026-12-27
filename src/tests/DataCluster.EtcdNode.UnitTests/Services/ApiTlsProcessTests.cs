using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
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

    private static ApiTlsProcess NewProcess(IEtcdGateway gateway, ServiceCatalog catalog)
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
        // Имя managed-узла в реестре used исключается из SAN общего серта.
        gateway.Store[EtcdDomainKeys.UsedNameKey(Name1)] = "00a37f3c9a21b4e6";
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ServerCertReissued.Should().BeTrue();
        var json = ApiTlsJson.ParseServer(gateway.Store[EtcdDomainKeys.CertKey])!;
        json.UpdatedBy.Should().Be("etcdnode");
        json.CertPem.Should().Contain("BEGIN CERTIFICATE");
        var dns = DnsNames(json.CertPem);
        dns.Should().Contain(["etcdnode", "etcd-seed", "localhost", "host.docker.internal"]);
        dns.Should().NotContain(Name1).And.NotContain(Name2);
        json.ClientCaPem.Should().Be(ca.CaPem);
        json.ClientCaKeyPem.Should().Be(ca.CaKeyPem);
    }

    [Fact]
    public async Task ServerIncompleteSan_IsReissued()
    {
        var ca = TestPki.GenerateCa("api-tls-san");
        var (serverCert, serverKey) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem),
            ["etcdnode", "localhost"], [System.Net.IPAddress.Parse("127.0.0.1")], Now);
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.UsedNameKey(Name1)] = "00a37f3c9a21b4e6";
        gateway.Store[EtcdDomainKeys.CertKey] = ServerJson((serverCert, serverKey), ca.CaPem, ca.CaKeyPem);
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ServerCertReissued.Should().BeTrue();
        var dns = DnsNames(ApiTlsJson.ParseServer(gateway.Store[EtcdDomainKeys.CertKey])!.CertPem);
        dns.Should().Contain(["etcdnode", "etcd-seed", "localhost", "host.docker.internal"]);
        dns.Should().NotContain(Name1).And.NotContain(Name2);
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
        gateway.Store[EtcdDomainKeys.UsedNameKey(Name1)] = "00a37f3c9a21b4e6";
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
        => ServerGateway(ValidCa);

    private static FakeEtcdGateway ServerGateway((string CaPem, string CaKeyPem) ca)
    {
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.UsedNameKey(Name1)] = "00a37f3c9a21b4e6";
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem),
            CanonicalDns(), [System.Net.IPAddress.Parse("127.0.0.1")], Now);
        gateway.Store[EtcdDomainKeys.CertKey] = ServerJson(
            (certPem, keyPem), ca.CaPem, ca.CaKeyPem);
        return gateway;
    }

    private static string[] CanonicalDns()
    {
        return ["etcdnode", "etcd-seed", "localhost", "host.docker.internal"];
    }

    [Fact]
    public async Task CommonServerCert_IsNotReissued_ForManagedUsedName()
    {
        // Общий серт покрывает только ядро; managed-имя из used в него не входит.
        var ca = TestPki.GenerateCa("api-tls-managed-used");
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem),
            CanonicalDns(), [System.Net.IPAddress.Parse("127.0.0.1")], Now);
        var gateway = NewGateway();
        gateway.Store[EtcdDomainKeys.UsedNameKey(Name1)] = "00a37f3c9a21b4e6";
        var original = ServerJson((certPem, keyPem), ca.CaPem, ca.CaKeyPem, 42);
        gateway.Store[EtcdDomainKeys.CertKey] = original;
        var process = NewProcess(gateway, Catalog());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.ServerCertReissued.Should().BeFalse();
        gateway.Store[EtcdDomainKeys.CertKey].Should().Be(original);
    }

    private static string[] NodeDns() => [Name1, "localhost", "host.docker.internal"];

    [Fact]
    public async Task IssueNodeServerCertAsync_Absent_IssuesValidNodeCertWithCnAndExactSan()
    {
        // CA на 12 лет: фабрика не ограничивает срок 3650 дней датой issuer.
        var ca = LongLivedCa("api-tls-node-absent");
        var gateway = ServerGateway(ca);
        var nodeKey = EtcdDomainKeys.NodeServerCertKey(Name1);
        gateway.Store.Should().NotContainKey(nodeKey);
        var process = NewProcess(gateway, Catalog());

        var result = await process.IssueNodeServerCertAsync(Name1, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store.Should().ContainKey(nodeKey);
        gateway.Store[nodeKey].Should().NotContain("client_ca_pem").And.NotContain("client_ca_key_pem");
        var json = ApiTlsJson.ParseClient(gateway.Store[nodeKey])!;
        json.UpdatedBy.Should().Be("etcdnode");
        json.UpdatedUnix.Should().Be(Now.ToUnixTimeSeconds());
        using var cert = X509Certificate2.CreateFromPem(json.CertPem, json.KeyPem);
        using var caCert = X509Certificate2.CreateFromPem(ca.CaPem);
        cert.Subject.Should().Be($"CN={Name1}");
        EkuOids(json.CertPem).Should().ContainSingle()
            .Which.Should().Be("1.3.6.1.5.5.7.3.1");
        new DateTimeOffset(cert.NotAfter.ToUniversalTime())
            .Should().BeCloseTo(Now.AddDays(3650), TimeSpan.FromSeconds(1));
        ApiTlsValidator.IsServer(
            cert, caCert, NodeDns(), [System.Net.IPAddress.Parse("127.0.0.1")], Now)
            .Should().BeTrue();
        DnsNames(json.CertPem).Should().BeEquivalentTo(NodeDns());
        IpAddresses(json.CertPem).Should().ContainSingle()
            .Which.Should().Be(System.Net.IPAddress.Parse("127.0.0.1"));
    }

    [Fact]
    public async Task IssueNodeServerCertAsync_Valid_IsNotRewritten()
    {
        var ca = TestPki.GenerateCa("api-tls-node-valid");
        var gateway = ServerGateway(ca);
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem), Name1,
            NodeDns(), [System.Net.IPAddress.Parse("127.0.0.1")], Now);
        var nodeKey = EtcdDomainKeys.NodeServerCertKey(Name1);
        var original = ApiTlsJson.SerializeClient(
            new ApiTlsClientMaterial(certPem, keyPem, 42, "it"));
        gateway.Store[nodeKey] = original;
        var process = NewProcess(gateway, Catalog());

        var result = await process.IssueNodeServerCertAsync(Name1, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store[nodeKey].Should().Be(original);
        var json = ApiTlsJson.ParseClient(gateway.Store[nodeKey])!;
        json.UpdatedUnix.Should().Be(42);
        json.CertPem.Should().Be(certPem);
        json.KeyPem.Should().Be(keyPem);
    }

    [Fact]
    public async Task IssueNodeServerCertAsync_ReissuePending_InvalidSanOrForeignCnOrExpired_IsReissued()
    {
        var ca = TestPki.GenerateCa("api-tls-node-reissue");
        var caMaterial = new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem);
        var ip = new[] { System.Net.IPAddress.Parse("127.0.0.1") };
        var nodeKey = EtcdDomainKeys.NodeServerCertKey(Name1);
        var (missingSanCert, missingSanKey) = ApiTlsCertificateFactory.IssueServer(
            caMaterial, Name1, ["localhost", "host.docker.internal"], ip, Now);
        var (foreignCnCert, foreignCnKey) = ApiTlsCertificateFactory.IssueServer(
            caMaterial, "etcdnode", [.. NodeDns(), "etcdnode", "etcd-seed"], ip, Now);
        var (expiredCert, expiredKey) = ExpiredNodeServerCert(ca, Name1, NodeDns(), ip);

        foreach (var (certPem, keyPem) in new[]
                 {
                     (missingSanCert, missingSanKey),
                     (foreignCnCert, foreignCnKey),
                     (expiredCert, expiredKey),
                 })
        {
            var gateway = ServerGateway(ca);
            var original = ApiTlsJson.SerializeClient(
                new ApiTlsClientMaterial(certPem, keyPem, 1, "it"));
            gateway.Store[nodeKey] = original;
            var process = NewProcess(gateway, Catalog());

            var result = await process.IssueNodeServerCertAsync(Name1, CancellationToken.None);

            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            gateway.Store[nodeKey].Should().NotBe(original);
            var json = ApiTlsJson.ParseClient(gateway.Store[nodeKey])!;
            json.UpdatedUnix.Should().Be(Now.ToUnixTimeSeconds());
            json.UpdatedBy.Should().Be("etcdnode");
            using var cert = X509Certificate2.CreateFromPem(json.CertPem, json.KeyPem);
            using var caCert = X509Certificate2.CreateFromPem(ca.CaPem);
            cert.Subject.Should().Be($"CN={Name1}");
            ApiTlsValidator.IsServer(cert, caCert, NodeDns(), ip, Now).Should().BeTrue();
        }
    }

    [Fact]
    public async Task IssueNodeServerCertAsync_IssueFailed_NoCaKeyOrPutFailure_LeavesExistingKeyUnchanged()
    {
        var ca = TestPki.GenerateCa("api-tls-node-failed");
        var ip = new[] { System.Net.IPAddress.Parse("127.0.0.1") };
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem), Name1, NodeDns(), ip, Now);
        var nodeKey = EtcdDomainKeys.NodeServerCertKey(Name1);
        var existing = ApiTlsJson.SerializeClient(
            new ApiTlsClientMaterial(certPem, keyPem, 42, "it"));

        var noCa = ServerGateway(ca);
        noCa.Store[EtcdDomainKeys.CertKey] = ServerJson((certPem, keyPem), ca.CaPem, null);
        noCa.Store[nodeKey] = existing;
        var noCaResult = await NewProcess(noCa, Catalog())
            .IssueNodeServerCertAsync(Name1, CancellationToken.None);
        noCaResult.IsSuccess.Should().BeFalse();
        noCa.Store[nodeKey].Should().Be(existing);

        var noCaAbsent = ServerGateway(ca);
        noCaAbsent.Store[EtcdDomainKeys.CertKey] = ServerJson((certPem, keyPem), ca.CaPem, null);
        var noCaAbsentResult = await NewProcess(noCaAbsent, Catalog())
            .IssueNodeServerCertAsync(Name1, CancellationToken.None);
        noCaAbsentResult.IsSuccess.Should().BeFalse();
        noCaAbsent.Store.Should().NotContainKey(nodeKey);

        var putFailed = ServerGateway(ca);
        putFailed.Store[nodeKey] = "{broken";
        putFailed.FailPutKeys.Add(nodeKey);
        var putFailedResult = await NewProcess(putFailed, Catalog())
            .IssueNodeServerCertAsync(Name1, CancellationToken.None);
        putFailedResult.IsSuccess.Should().BeFalse();
        putFailed.Store[nodeKey].Should().Be("{broken");

        var putFailedAbsent = ServerGateway(ca);
        putFailedAbsent.FailPutKeys.Add(nodeKey);
        var putFailedAbsentResult = await NewProcess(putFailedAbsent, Catalog())
            .IssueNodeServerCertAsync(Name1, CancellationToken.None);
        putFailedAbsentResult.IsSuccess.Should().BeFalse();
        putFailedAbsent.Store.Should().NotContainKey(nodeKey);
    }

    [Fact]
    public async Task IssueTempNodeServerCertAsync_IssuesFiveMinuteCertWithOnlyNodeNameSan_WithoutEtcdWrites()
    {
        // Временный серт для env контейнера новой ноды: материал используется
        // только для POST /api/etcd/password; в etcd ничего не записывается.
        var ca = TestPki.GenerateCa("api-tls-temp");
        var inner = ServerGateway(ca);
        var gateway = new CountingEtcdGateway(inner);
        var snapshot = new Dictionary<string, string>(inner.Store);
        var process = NewProcess(gateway, Catalog());

        var result = await process.IssueTempNodeServerCertAsync(Name1, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.PutCalls.Should().Be(0);
        inner.Store.Should().BeEquivalentTo(snapshot);
        var (certPem, keyPem) = result.Value!;
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var caCert = X509Certificate2.CreateFromPem(ca.CaPem);
        cert.Subject.Should().Be($"CN={Name1}");
        EkuOids(certPem).Should().ContainSingle().Which.Should().Be("1.3.6.1.5.5.7.3.1");
        DnsNames(certPem).Should().ContainSingle().Which.Should().Be(Name1);
        IpAddresses(certPem).Should().BeEmpty();
        new DateTimeOffset(cert.NotBefore.ToUniversalTime())
            .Should().BeCloseTo(Now, TimeSpan.FromSeconds(1));
        new DateTimeOffset(cert.NotAfter.ToUniversalTime())
            .Should().BeCloseTo(Now.AddMinutes(5), TimeSpan.FromSeconds(1));
        ApiTlsValidator.IsServer(cert, caCert, [Name1], [], Now).Should().BeTrue();
    }

    [Fact]
    public async Task IssueTempNodeServerCertAsync_IssueFailed_NoCaKeyOrServerKey_WritesNothing()
    {
        var ca = TestPki.GenerateCa("api-tls-temp-failed");
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem), Name1, NodeDns(),
            [System.Net.IPAddress.Parse("127.0.0.1")], Now);

        var noCa = new CountingEtcdGateway(ServerGateway(ca));
        noCa.Inner.Store[EtcdDomainKeys.CertKey] = ServerJson((certPem, keyPem), ca.CaPem, null);
        var noCaResult = await NewProcess(noCa, Catalog())
            .IssueTempNodeServerCertAsync(Name1, CancellationToken.None);
        noCaResult.IsSuccess.Should().BeFalse();
        noCa.PutCalls.Should().Be(0);

        var missing = new CountingEtcdGateway(NewGateway());
        var missingResult = await NewProcess(missing, Catalog())
            .IssueTempNodeServerCertAsync(Name1, CancellationToken.None);
        missingResult.IsSuccess.Should().BeFalse();
        missing.PutCalls.Should().Be(0);
    }

    private static (string CaPem, string CaKeyPem) LongLivedCa(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName} CA", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var ca = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(12));
        return (ca.ExportCertificatePem().ReplaceLineEndings("\n").TrimEnd() + "\n",
            rsa.ExportPkcs8PrivateKeyPem().ReplaceLineEndings("\n").TrimEnd() + "\n");
    }

    private static IReadOnlyList<string> DnsNames(string certPem)
    {
        // SYSLIB0057: загрузка из PEM выполняется управляемым DER-лоадером .NET 11.
        using var cert = LoadCertificate(certPem);
        return cert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
            .SelectMany(e => e.EnumerateDnsNames())
            .ToArray();
    }

    private static IReadOnlyList<string> EkuOids(string certPem)
    {
        using var cert = LoadCertificate(certPem);
        return cert.Extensions.OfType<X509EnhancedKeyUsageExtension>()
            .SelectMany(e => e.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>()
                .Select(o => o.Value!))
            .ToArray();
    }

    private static IReadOnlyList<System.Net.IPAddress> IpAddresses(string certPem)
    {
        using var cert = LoadCertificate(certPem);
        return cert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
            .SelectMany(e => e.EnumerateIPAddresses())
            .ToArray();
    }

    private static X509Certificate2 LoadCertificate(string certPem)
    {
        var der = Convert.FromBase64String(string.Concat(certPem
            .Split('\n')
            .Where(line => !line.Contains("-----", StringComparison.Ordinal))
            .Select(line => line.Trim())));
        return X509CertificateLoader.LoadCertificate(der);
    }

    private static (string CertPem, string KeyPem) ExpiredNodeServerCert(
        (string CaPem, string CaKeyPem) ca, string nodeName,
        IReadOnlyCollection<string> dnsNames, IReadOnlyCollection<System.Net.IPAddress> ipAddresses)
    {
        using var caCert = X509Certificate2.CreateFromPem(ca.CaPem, ca.CaKeyPem);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={nodeName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1")], true));
        var san = new SubjectAlternativeNameBuilder();
        foreach (var dns in dnsNames)
            san.AddDnsName(dns);
        foreach (var ip in ipAddresses)
            san.AddIpAddress(ip);
        request.CertificateExtensions.Add(san.Build());
        using var cert = request.Create(
            caCert, caCert.NotBefore.AddSeconds(1), Now.AddSeconds(-1), Guid.NewGuid().ToByteArray());
        return (cert.ExportCertificatePem().ReplaceLineEndings("\n").TrimEnd() + "\n",
            rsa.ExportPkcs8PrivateKeyPem().ReplaceLineEndings("\n").TrimEnd() + "\n");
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

    // Счётчик записей поверх фейка: проверка «без записи в etcd» для временного серта.
    private sealed class CountingEtcdGateway(FakeEtcdGateway inner) : IEtcdGateway
    {
        public FakeEtcdGateway Inner => inner;
        public int PutCalls { get; private set; }

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => inner.RangeAsync(endpoint, prefix, ct);
        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => inner.GetAsync(endpoint, key, ct);
        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
        {
            PutCalls++;
            return inner.PutAsync(endpoint, key, value, lease, ct);
        }
        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);
        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
            => inner.TxnAsync(endpoint, req, ct);
        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => inner.LeaseGrantAsync(endpoint, ttlSec, ct);
        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseRevokeAsync(endpoint, lease, ct);
        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseKeepaliveAsync(endpoint, lease, ct);
        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => inner.SnapshotSaveAsync(endpoint, ct);
        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
            => inner.StatusAsync(endpoint, ct);
        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => inner.MemberListAsync(endpoint, ct);
        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
            => inner.MemberAddAsync(endpoint, peerUrls, isLearner, name, ct);
        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberRemoveAsync(endpoint, memberId, ct);
        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberPromoteAsync(endpoint, memberId, ct);
        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => inner.AlarmAsync(endpoint, ct);
        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => inner.CompactAsync(endpoint, revision, ct);
        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => inner.DefragmentAsync(endpoint, ct);
    }
}
