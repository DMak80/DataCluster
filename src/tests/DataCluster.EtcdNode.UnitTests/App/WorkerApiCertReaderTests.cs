using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Tls;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

public class WorkerApiCertReaderTests
{
    private const string Endpoint = "http://localhost:2379";
    private const string NodeName = "etcd-node-00a3-7f3c9a21b4e60d58";
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static string NodeKey => EtcdDomainKeys.NodeServerCertKey(NodeName);

    private sealed class FakeHandler : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestBody = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"kvs":[]}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class FixedStatusHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
    }

    // Фейк /v3/kv/range: отдаёт значения по точным ключам etcd и фиксирует
    // запрашиваемые ключи (проверка чтения ключа узла и отсутствия фоллбэка
    // на общий серт /workers/api_tls/etcdnode, arch/etcdnode/07-api.md §3).
    private sealed class NodeCertHandler(
        Dictionary<string, string> store, HttpStatusCode? failureStatus = null,
        int failFirstCalls = 0) : HttpMessageHandler
    {
        public List<string> RequestedKeys { get; } = [];
        public List<string> RequestedPaths { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestedPaths.Add(request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var key = Encoding.UTF8.GetString(Convert.FromBase64String(
                body.RootElement.GetProperty("key").GetString()!));
            RequestedKeys.Add(key);

            if (failureStatus is { } status)
                return new HttpResponseMessage(status)
                {
                    Content = new StringContent(
                        """{"error":"etcdserver: rpc not supported for learner","code":14}""",
                        Encoding.UTF8, "application/json"),
                };

            // Имитация неготового локального etcd (learner до promote): первые
            // failFirstCalls чтений отвечают 503 «rpc not supported for learner».
            if (failFirstCalls > 0)
            {
                failFirstCalls--;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent(
                        """{"error":"etcdserver: rpc not supported for learner","code":14}""",
                        Encoding.UTF8, "application/json"),
                };
            }

            var item = store.TryGetValue(key, out var value)
                ? $"{{\"key\":{JsonSerializer.Serialize(ToB64(key))},\"value\":{JsonSerializer.Serialize(ToB64(value))}}}"
                : null;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    item is null ? """{"kvs":[]}""" : $"{{\"kvs\":[{item}]}}",
                    Encoding.UTF8, "application/json"),
            };
        }

        private static string ToB64(string value)
            => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    }

    // Обёртка над фейком шлюза со счётчиком записей: подтверждает, что выпуск
    // временного env-серта не пишет в etcd (PUT_CALLS=0).
    private sealed class WriteCountingGateway(FakeEtcdGateway inner) : IEtcdGateway
    {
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

    private static (string CaPem, string CaKeyPem) Ca { get; } = TestPki.GenerateCa("api-tls-node-cert-reader");

    // Общий ключ: публичный client_ca_pem читается отсюда, закрытый CA-ключ
    // в него положен намеренно, чтобы проверить, что он не попадает в результат.
    private static string CommonKeyJson((string CaPem, string CaKeyPem) ca)
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(ca.CaPem, ca.CaKeyPem),
            ["etcdnode", "etcd-seed", "localhost", "host.docker.internal"],
            [IPAddress.Parse("127.0.0.1")], Now);
        return ApiTlsJson.SerializeServer(
            new ApiTlsServerMaterial(certPem, keyPem, ca.CaPem, ca.CaKeyPem, 1, "it"));
    }

    private static string NodeKeyJson((string CertPem, string KeyPem) server)
        => $$"""{"cert_pem":{{JsonSerializer.Serialize(server.CertPem)}},"key_pem":{{JsonSerializer.Serialize(server.KeyPem)}},"updated_unix":1,"updated_by":"etcdnode"}""";

    private static (string CertPem, string KeyPem) IssueNodeCert(
        ApiTlsCaMaterial ca, string commonName, IReadOnlyCollection<string> dnsNames)
        => ApiTlsCertificateFactory.IssueServer(
            ca, commonName, dnsNames, [IPAddress.Parse("127.0.0.1")], Now);

    private static ApiTlsProcess NewApiTlsProcess(WriteCountingGateway gateway)
        => new(gateway, [Endpoint], () => new ServiceCatalog([], []), new FakeTimeProvider(Now),
            NullLogger<ApiTlsProcess>.Instance);

    // Временный env-серт выпускается фактическим контрактом задачи 12
    // (ApiTlsProcess.IssueTempNodeServerCertAsync), без записи в etcd.
    private static async Task<(string CertPem, string KeyPem)> IssueTempEnvCert(CancellationToken ct)
    {
        var gateway = new WriteCountingGateway(new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = CommonKeyJson(Ca),
        }));
        var issued = await NewApiTlsProcess(gateway).IssueTempNodeServerCertAsync(NodeName, ct);
        issued.IsSuccess.Should().BeTrue();
        gateway.PutCalls.Should().Be(0);
        return issued.Value!;
    }

    [Fact]
    public async Task ReadAsync_UsesEtcdnodeCertKey_OnLocalEndpoint()
    {
        var handler = new FakeHandler();
        using var http = new HttpClient(handler);

        var result = await WorkerApiCertReader.ReadAsync(
            http, "http://localhost:2379", "etcdnode", CancellationToken.None);

        result.Status.Should().Be(ManagedCertStatus.Missing);
        var body = JsonDocument.Parse(handler.RequestBody!).RootElement;
        Encoding.UTF8.GetString(Convert.FromBase64String(body.GetProperty("key").GetString()!))
            .Should().Be("/workers/api_tls/etcdnode");
    }

    [Fact]
    public async Task ReadAsync_EndpointsOverload_CompletesBeforeDisposingHttpClient()
    {
        // N5: using var http в async-методе живёт до завершения await;
        // иначе HttpClient освобождается до ответа и чтение падает/даёт Unreachable.
        var handler = new FakeHandler();

        var result = await WorkerApiCertReader.ReadAsync(
            ["http://localhost:2379"], "etcdnode", CancellationToken.None, handler);

        result.Status.Should().Be(ManagedCertStatus.Missing);
        handler.RequestBody.Should().NotBeNull("the request must be sent before the client is disposed");
    }

    // Managed-член до promote — learner: etcd отвечает на чтение ключа серта 503
    // «rpc not supported for learner» (не auth-ошибка и не битый ключ). Это
    // Unreachable → env-серт + warning, НЕ Broken/fail-fast (05-membership.md §2).
    [Fact]
    public async Task ReadAsync_Learner503_ReturnsUnreachable_NotBroken()
    {
        var handler = new FixedStatusHandler(
            HttpStatusCode.ServiceUnavailable,
            """{"error":"etcdserver: rpc not supported for learner","code":14}""");
        using var http = new HttpClient(handler);

        var result = await WorkerApiCertReader.ReadAsync(
            http, "http://localhost:2379", "etcdnode", CancellationToken.None);

        result.Status.Should().Be(ManagedCertStatus.Unreachable,
            "learner 503 → env-серт + warning, не Broken");
        result.Error.Should().Contain("503");
        result.CertPem.Should().BeNull();
        result.KeyPem.Should().BeNull();
    }

    [Fact]
    public void ParsePayload_WithClientCaMaterial_ReturnsQuadruple()
    {
        var (cert, key, ca, caKey) = WorkerApiCertReader.ParsePayload(
            """{"cert_pem":"C","key_pem":"K","client_ca_pem":"CA","client_ca_key_pem":"CAKEY"}""");
        cert.Should().Be("C");
        key.Should().Be("K");
        ca.Should().Be("CA", "client_ca_pem of the managed key is read (arch/etcdnode/07-api.md §3)");
        caKey.Should().Be("CAKEY", "client_ca_key_pem is the new optional TLS field");
    }

    [Fact]
    public void ParsePayload_WithoutClientCaFields_FieldsOptional()
    {
        var (cert, key, ca, caKey) = WorkerApiCertReader.ParsePayload(
            """{"cert_pem":"C","key_pem":"K"}""");
        cert.Should().Be("C");
        key.Should().Be("K");
        ca.Should().BeNull("old keys without client_ca_pem stay valid — env fallback (arch/etcdnode/00-etcd-contract.md §1)");
        caKey.Should().BeNull();

        var act = () => WorkerApiCertReader.ParsePayload(
            """{"cert_pem":"C","key_pem":"K","client_ca_key_pem":42}""");
        act.Should().Throw<ApplicationException>("a non-string field is not a valid optional PEM value");
    }

    [Fact]
    public void ParsePayload_ClientCaKeyPem_IsOptional()
    {
        var (_, _, _, caKey) = WorkerApiCertReader.ParsePayload(
            """{"cert_pem":"C","key_pem":"K","client_ca_pem":"CA"}""");

        caKey.Should().BeNull("the new key field stays optional for old bootstrap records");
    }

    [Fact]
    public void ParsePayload_ClientCaKeyPem_NonString_IsBroken()
    {
        var act = () => WorkerApiCertReader.ParsePayload(
            """{"cert_pem":"C","key_pem":"K","client_ca_key_pem":42}""");

        act.Should().Throw<ApplicationException>().Which.Message.Should().Contain("client_ca_key_pem");
    }

    [Fact]
    public void BrokenManagedCert_MessageNamesLeaderReissue()
    {
        var builder = WebApplication.CreateBuilder();
        var managed = new ManagedCertRead(
            ManagedCertStatus.Broken, null, null, "bad JSON", "CA", "CAKEY");

        var act = () => TlsEndpoints.ConfigureMtls(
            builder,
            new DataCluster.EtcdNode.App.TlsOptions
            {
                ServerCertPem = "CERT",
                ServerKeyPem = "KEY",
                ClientCaPem = "CA",
            },
            18080,
            managed);

        act.Should().Throw<ApplicationException>().Which.Message.Should()
            .Contain("leader EtcdNode reissues").And
            .NotContain("PUT api-cert").And.NotContain("DELETE api-cert").And.NotContain("panel");
    }

    [Fact]
    public async Task ReadNodeServerCertAsync_Found_ReadsNodeKeyAndClientCa()
    {
        var (certPem, keyPem) = IssueNodeCert(
            new ApiTlsCaMaterial(Ca.CaPem, Ca.CaKeyPem),
            NodeName, [NodeName, "localhost", "host.docker.internal"]);
        var store = new Dictionary<string, string>
        {
            [NodeKey] = NodeKeyJson((certPem, keyPem)),
            [EtcdDomainKeys.CertKey] = CommonKeyJson(Ca),
        };
        var handler = new NodeCertHandler(store);

        var result = await WorkerApiCertReader.ReadNodeServerCertAsync(
            [Endpoint], NodeName, CancellationToken.None, handler);

        result.Status.Should().Be(ManagedCertStatus.Found);
        result.Key.Should().Be(NodeKey);
        result.CertPem.Should().Be(certPem);
        result.KeyPem.Should().Be(keyPem);
        result.ClientCaPem.Should().Be(Ca.CaPem, "client_ca_pem comes from the common key");
        result.ClientCaKeyPem.Should().BeNull("CA private key must not be propagated");
        handler.RequestedPaths.Should().OnlyContain(path => path == "/v3/kv/range");
        handler.RequestedKeys.Should().ContainInOrder(NodeKey, EtcdDomainKeys.CertKey);
    }

    [Fact]
    public async Task ReadNodeServerCertAsync_Missing_WhenNodeKeyAbsent()
    {
        var handler = new NodeCertHandler(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = CommonKeyJson(Ca),
        });

        var result = await WorkerApiCertReader.ReadNodeServerCertAsync(
            [Endpoint], NodeName, CancellationToken.None, handler);

        result.Status.Should().Be(ManagedCertStatus.Missing);
        result.Key.Should().Be(NodeKey);
        result.CertPem.Should().BeNull();
        result.KeyPem.Should().BeNull();
        result.ClientCaPem.Should().BeNull();
        handler.RequestedKeys.Should().NotContain(EtcdDomainKeys.CertKey,
            "no fallback to the common certificate");
    }

    [Theory]
    [InlineData("broken-json")]
    [InlineData("broken-pem")]
    [InlineData("foreign-cn")]
    [InlineData("missing-san")]
    [InlineData("foreign-ca")]
    public async Task ReadNodeServerCertAsync_Broken_WhenJsonOrPemOrCnOrSanOrCaInvalid(string violation)
    {
        var material = new ApiTlsCaMaterial(Ca.CaPem, Ca.CaKeyPem);
        var fullSan = new[] { NodeName, "localhost", "host.docker.internal" };
        var foreignCa = TestPki.GenerateCa("api-tls-node-cert-foreign");
        var nodeValue = violation switch
        {
            "broken-json" => "{not-json",
            "broken-pem" => NodeKeyJson(("not-a-cert", "not-a-key")),
            "foreign-cn" => NodeKeyJson(IssueNodeCert(material, "other-node", fullSan)),
            "missing-san" => NodeKeyJson(IssueNodeCert(material, NodeName, ["localhost", "host.docker.internal"])),
            "foreign-ca" => NodeKeyJson(IssueNodeCert(
                new ApiTlsCaMaterial(foreignCa.CaPem, foreignCa.CaKeyPem), NodeName, fullSan)),
            _ => throw new ArgumentOutOfRangeException(nameof(violation)),
        };
        var handler = new NodeCertHandler(new Dictionary<string, string>
        {
            [NodeKey] = nodeValue,
            [EtcdDomainKeys.CertKey] = CommonKeyJson(Ca),
        });

        var result = await WorkerApiCertReader.ReadNodeServerCertAsync(
            [Endpoint], NodeName, CancellationToken.None, handler);

        result.Status.Should().Be(ManagedCertStatus.Broken, $"violation: {violation}");
        result.Key.Should().Be(NodeKey);
        result.CertPem.Should().BeNull();
        result.KeyPem.Should().BeNull();
        result.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task ReadNodeServerCertAsync_Unreachable_WhenEtcdFails()
    {
        var handler = new NodeCertHandler(
            new Dictionary<string, string>(), HttpStatusCode.ServiceUnavailable);

        var result = await WorkerApiCertReader.ReadNodeServerCertAsync(
            [Endpoint], NodeName, CancellationToken.None, handler);

        result.Status.Should().Be(ManagedCertStatus.Unreachable);
        result.Key.Should().Be(NodeKey);
        result.Error.Should().Contain("503");
        result.CertPem.Should().BeNull();
        result.KeyPem.Should().BeNull();
    }

    [Fact]
    public async Task ReadNodeServerCertAsync_WaitsForLocalEtcd_ThenReadsCurrentNodeCert()
    {
        var (certPem, keyPem) = IssueNodeCert(
            new ApiTlsCaMaterial(Ca.CaPem, Ca.CaKeyPem),
            NodeName, [NodeName, "localhost", "host.docker.internal"]);
        var handler = new NodeCertHandler(new Dictionary<string, string>
        {
            [NodeKey] = NodeKeyJson((certPem, keyPem)),
            [EtcdDomainKeys.CertKey] = CommonKeyJson(Ca),
        }, failFirstCalls: 2);

        // Пока локальный etcd не готов (learner 503), серт текущей ноды не
        // читается и общий серт не подставляется; после готовности читается
        // ключ именно этого узла.
        ManagedCertRead result = new(ManagedCertStatus.Unreachable, null, null, null);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            result = await WorkerApiCertReader.ReadNodeServerCertAsync(
                [Endpoint], NodeName, TestContext.Current.CancellationToken, handler);
            if (result.Status == ManagedCertStatus.Unreachable)
            {
                result.Error.Should().Contain("503");
                result.CertPem.Should().BeNull();
                continue;
            }

            break;
        }

        result.Status.Should().Be(ManagedCertStatus.Found);
        result.Key.Should().Be(NodeKey);
        result.CertPem.Should().Be(certPem);
        result.KeyPem.Should().Be(keyPem);
        result.ClientCaPem.Should().Be(Ca.CaPem);
        handler.RequestedKeys.Should().ContainInOrder(NodeKey, NodeKey, NodeKey, EtcdDomainKeys.CertKey);
    }

    [Fact]
    public async Task IssueTempNodeServerCertAsync_TempEnvCertContract_NoEtcdWrite()
    {
        var inner = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = CommonKeyJson(Ca),
        });
        var gateway = new WriteCountingGateway(inner);

        var issued = await NewApiTlsProcess(gateway)
            .IssueTempNodeServerCertAsync(NodeName, TestContext.Current.CancellationToken);

        issued.IsSuccess.Should().BeTrue();
        gateway.PutCalls.Should().Be(0, "PUT_CALLS=0: temp env cert is not written to etcd");
        inner.TxnCalls.Should().Be(0);
        inner.Store.Should().ContainSingle().Which.Key.Should().Be(EtcdDomainKeys.CertKey);

        var (certPem, keyPem) = issued.Value!;
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);
        cert.Subject.Should().Be($"CN={NodeName}");
        var san = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        san.EnumerateDnsNames().Should().ContainSingle().Which.Should().Be(NodeName,
            "SAN only contains <name>");
        san.EnumerateIPAddresses().Should().BeEmpty();
        cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
            .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
            .Should().ContainSingle().Which.Should().Be("1.3.6.1.5.5.7.3.1", "EKU serverAuth");
        var notBefore = new DateTimeOffset(cert.NotBefore.ToUniversalTime());
        var notAfter = new DateTimeOffset(cert.NotAfter.ToUniversalTime());
        notBefore.Should().BeCloseTo(Now, TimeSpan.FromSeconds(1));
        (notAfter - notBefore).Should().Be(TimeSpan.FromMinutes(5));
        ApiTlsValidator.IsServer(cert, ca, [NodeName], [], Now).Should().BeTrue(
            "signed by the common root CA from /workers/api_tls/etcdnode");
    }

    [Theory]
    [InlineData(ManagedCertStatus.Missing)]
    [InlineData(ManagedCertStatus.Broken)]
    [InlineData(ManagedCertStatus.Unreachable)]
    [InlineData(null)]
    public async Task ManagedRole_TempEnvCert_PasswordOnly(ManagedCertStatus? status)
    {
        var (tempCertPem, tempKeyPem) = await IssueTempEnvCert(TestContext.Current.CancellationToken);
        var (commonCertPem, commonKeyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(Ca.CaPem, Ca.CaKeyPem),
            ["etcdnode", "etcd-seed", "localhost", "host.docker.internal"],
            [IPAddress.Parse("127.0.0.1")], Now);
        var tls = new TlsOptions
        {
            ServerCertPem = tempCertPem,
            ServerKeyPem = tempKeyPem,
            ClientCaPem = Ca.CaPem,
        };
        ManagedCertRead? managedCert = status is null
            ? null
            : new ManagedCertRead(
                status.Value, null, null, "key read error", ClientCaPem: Ca.CaPem, Key: NodeKey);

        var port = FreePort();
        var managed = StartHost(tls, managedCert, EtcdNodeRole.Managed, port);
        using (managed.App)
        {
            await WaitReadyAsync(port, TestContext.Current.CancellationToken);
            managed.Setup.TempCertGateActive.Should().BeTrue(
                "managed temp env cert gate stays active until the node cert is substituted");
            managed.Setup.Source.Should().Be("env");
            managed.Setup.ActiveCertSource.Should().Be("env",
                "no fallback to the common cert /workers/api_tls/etcdnode");
            Thumbprint(managed.Setup.ActiveServerCert!).Should().Be(
                Thumbprint(TlsMaterial.LoadPemPair(tempCertPem, tempKeyPem)));
            Thumbprint(managed.Setup.ActiveServerCert!).Should().NotBe(
                Thumbprint(TlsMaterial.LoadPemPair(commonCertPem, commonKeyPem)),
                "the common cert is never substituted for a managed node");

            // Другой клиентский серт с тем же корневым CA (CN etcdnode)
            // принимается только для POST /api/etcd/password.
            (await SendAsync(managed, "POST", "/api/etcd/password", "etcdnode"))
                .Should().Be(HttpStatusCode.OK,
                    "temp env cert accepts other client certs signed by the same root CA for password");
            foreach (var (method, path) in CertProtectedRequests())
                (await SendAsync(managed, method, path, "etcdnode"))
                    .Should().Be(HttpStatusCode.Forbidden,
                        $"temp env cert rejects {method} {path} with HTTP 403");

            // Открытые грани без клиентского серта ограничению не подчиняются.
            (await SendAsync(managed, "GET", "/healthz")).Should().Be(HttpStatusCode.OK);
            (await SendAsync(managed, "GET", "/metrics")).Should().Be(HttpStatusCode.OK);
            (await SendAsync(managed, "GET", "/api/discovery/nodes")).Should().Be(HttpStatusCode.OK);
        }

        // Для role: Seed прежний env-фоллбек работает (Broken — fail-fast,
        // перевыпуск лидером; arch/etcdnode/07-api.md §3).
        var seedTls = new TlsOptions
        {
            ServerCertPem = commonCertPem,
            ServerKeyPem = commonKeyPem,
            ClientCaPem = Ca.CaPem,
        };
        if (status == ManagedCertStatus.Broken)
        {
            var seedBuilder = WebApplication.CreateBuilder();
            var act = () => TlsEndpoints.ConfigureMtls(
                seedBuilder, seedTls, FreePort(), managedCert, role: EtcdNodeRole.Seed);
            act.Should().Throw<ApplicationException>().Which.Message.Should()
                .Contain("leader EtcdNode reissues");
        }
        else
        {
            var seedPort = FreePort();
            var seed = StartHost(seedTls, managedCert, EtcdNodeRole.Seed, seedPort);
            using (seed.App)
            {
                await WaitReadyAsync(seedPort, TestContext.Current.CancellationToken);
                seed.Setup.TempCertGateActive.Should().BeFalse("seed has no temporary cert gate");
                seed.Setup.Source.Should().Be("env", "seed keeps the env fallback");
                (await SendAsync(seed, "POST", "/api/etcd/password", "etcdnode"))
                    .Should().Be(HttpStatusCode.OK);
                (await SendAsync(seed, "GET", "/api/etcd/config", "etcdnode"))
                    .Should().Be(HttpStatusCode.OK, "seed env fallback serves all cert-protected requests");
            }
        }
    }

    [Fact]
    public async Task ManagedRole_ActivateNodeCertificate_SwitchesCertAndRemovesGate()
    {
        var (tempCertPem, tempKeyPem) = await IssueTempEnvCert(TestContext.Current.CancellationToken);
        var (nodeCertPem, nodeKeyPem) = IssueNodeCert(
            new ApiTlsCaMaterial(Ca.CaPem, Ca.CaKeyPem),
            NodeName, [NodeName, "localhost", "host.docker.internal"]);
        var tls = new TlsOptions
        {
            ServerCertPem = tempCertPem,
            ServerKeyPem = tempKeyPem,
            ClientCaPem = Ca.CaPem,
        };
        var missing = new ManagedCertRead(
            ManagedCertStatus.Missing, null, null, null, ClientCaPem: Ca.CaPem, Key: NodeKey);
        var port = FreePort();
        var host = StartHost(tls, missing, EtcdNodeRole.Managed, port);
        using (host.App)
        {
            await WaitReadyAsync(port, TestContext.Current.CancellationToken);
            (await SendAsync(host, "GET", "/api/etcd/config", "etcdnode"))
                .Should().Be(HttpStatusCode.Forbidden, "before substitution the temporary cert gate is active");

            var badActivate = () => host.Setup.ActivateNodeCertificate(missing);
            badActivate.Should().Throw<ApplicationException>().Which.Message.Should().Contain("not Found");

            // Прочитанный серт текущей ноды подставляется для новых соединений
            // без перезапуска, env-серт забывается и 403-гейт снимается.
            host.Setup.ActivateNodeCertificate(new ManagedCertRead(
                ManagedCertStatus.Found, nodeCertPem, nodeKeyPem, null, Ca.CaPem, null, NodeKey));
            host.Setup.TempCertGateActive.Should().BeFalse();
            host.Setup.ActiveCertSource.Should().Be("etcd:" + NodeKey);
            Thumbprint(host.Setup.ActiveServerCert!).Should().Be(
                Thumbprint(TlsMaterial.LoadPemPair(nodeCertPem, nodeKeyPem)));
            (await SendAsync(host, "GET", "/api/etcd/config", "etcdnode"))
                .Should().Be(HttpStatusCode.OK, "after substitution all cert-protected requests are served");
            (await SendAsync(host, "GET", "/healthz")).Should().Be(HttpStatusCode.OK);
        }
    }

    // --- Реальный Kestrel + TLS-хендшейк: проверка временного env-серта
    // на грани API (in-memory HttpMessageHandler не исполняет mTLS). ---
    private sealed record Host(WebApplication App, int Port, TlsEndpoints.ApiTlsSetup Setup);

    private static Host StartHost(TlsOptions tls, ManagedCertRead? managedCert, EtcdNodeRole role, int port)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        var setup = TlsEndpoints.ConfigureMtls(builder, tls, port, managedCert, role: role);
        var app = builder.Build();
        app.UseMiddleware<EtcdNodeApiAuthMiddleware>();
        app.MapGet("/api/etcd/config", () => Results.Ok());
        app.MapPost("/api/etcd/stop", () => Results.Accepted());
        app.MapPost("/api/etcd/password", () => Results.Ok());
        app.MapGet("/api/admin-panel/config", () => Results.Ok());
        app.MapPost("/api/admin-panel/keys", () => Results.Ok());
        app.MapGet("/api/discovery/nodes", () => Results.Ok());
        app.MapGet("/healthz", () => Results.Ok());
        app.MapGet("/metrics", () => Results.Ok());
        app.Start();
        return new Host(app, port, setup);
    }

    private static (string Method, string Path)[] CertProtectedRequests()
        =>
        [
            ("GET", "/api/etcd/config"),
            ("POST", "/api/etcd/stop"),
            ("GET", "/api/etcd/password"),
            ("GET", "/api/admin-panel/config"),
            ("POST", "/api/admin-panel/keys"),
        ];

    private static async Task<HttpStatusCode> SendAsync(
        Host host, string method, string path, string? cn = null)
    {
        var ct = TestContext.Current.CancellationToken;
        string? certPem = null;
        string? keyPem = null;
        if (cn is not null)
            (certPem, keyPem) = TestPki.IssueCertificate(Ca.CaPem, Ca.CaKeyPem, cn);

        using var client = Client(host.Port, certPem, keyPem);
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request, ct);
        return response.StatusCode;
    }

    private static HttpClient Client(int port, string? certPem = null, string? keyPem = null)
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12,
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
            },
        };
        if (certPem is not null && keyPem is not null)
        {
            // PFX round-trip: эфемерный ключ CreateFromPem не годится для
            // SslStream на macOS (ре-импорт делает ключ экспортируемым).
            var pemCert = X509Certificate2.CreateFromPem(certPem, keyPem);
            handler.SslOptions.ClientCertificates =
            [
                X509CertificateLoader.LoadPkcs12(pemCert.Export(X509ContentType.Pkcs12), null),
            ];
        }

        return new HttpClient(handler) { BaseAddress = new Uri($"https://localhost:{port}") };
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task WaitReadyAsync(int port, CancellationToken ct)
    {
        var readyDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (true)
        {
            try
            {
                using var probe = new TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, port, ct);
                break;
            }
            catch (SocketException) when (DateTimeOffset.UtcNow < readyDeadline)
            {
                await Task.Delay(200, ct);
            }
        }
    }

    private static string Thumbprint(X509Certificate2 cert)
        => Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();
}
