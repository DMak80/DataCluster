using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using Microsoft.AspNetCore.Builder;

namespace DataCluster.EtcdNode.UnitTests.App;

public class WorkerApiCertReaderTests
{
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
}
