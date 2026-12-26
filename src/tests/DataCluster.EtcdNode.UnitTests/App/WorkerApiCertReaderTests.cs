using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using Microsoft.AspNetCore.Builder;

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
        Dictionary<string, string> store, HttpStatusCode? failureStatus = null) : HttpMessageHandler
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

    [Theory]
    [InlineData(ManagedCertStatus.Missing)]
    [InlineData(ManagedCertStatus.Broken)]
    [InlineData(ManagedCertStatus.Unreachable)]
    [InlineData(null)]
    public void ManagedRole_FailFast_WithoutEnvOrCommonCertFallback(ManagedCertStatus? status)
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(Ca.CaPem, Ca.CaKeyPem),
            ["etcd-seed"], [IPAddress.Parse("127.0.0.1")], Now);
        var tls = new DataCluster.EtcdNode.App.TlsOptions
        {
            ServerCertPem = certPem,
            ServerKeyPem = keyPem,
            ClientCaPem = Ca.CaPem,
        };
        ManagedCertRead? managedCert = status is null
            ? null
            : new ManagedCertRead(
                status.Value, null, null, "key read error", ClientCaPem: Ca.CaPem, Key: NodeKey);

        var builder = WebApplication.CreateBuilder();
        var act = () => TlsEndpoints.ConfigureMtls(
            builder, tls, 18080, managedCert, role: EtcdNodeRole.Managed);

        act.Should().Throw<ApplicationException>().Which.Message.Should()
            .Contain("fail-fast").And
            .Contain(status?.ToString() ?? "null").And
            .Contain("without fallback to the shared certificate");

        // Битый общий ключ для seed fail-fast (перевыпуск лидером); в остальных
        // состояниях env-фоллбек seed сохраняется (arch/etcdnode/07-api.md §3).
        if (status != ManagedCertStatus.Broken)
        {
            var seedBuilder = WebApplication.CreateBuilder();
            var seedSetup = TlsEndpoints.ConfigureMtls(
                seedBuilder, tls, 18081, managedCert, role: EtcdNodeRole.Seed);

            seedSetup.Source.Should().Be("env");
            seedSetup.ServerCert.Should().NotBeNull();
        }
    }
}
