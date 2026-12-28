using System.Net;
using System.Net.Security;
using System.Text;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Core;
using DataCluster.Shared.Tls;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class EtcdChannel3ClientTests
{
    private sealed class CaptureHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        public CaptureHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return _respond(request);
        }
    }

    private static HttpResponseMessage Respond(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static Dictionary<string, string?> EnvWithPems(string caPem, string certPem, string keyPem)
        => new(StringComparer.Ordinal)
        {
            ["S3WORKER_API__TLS__CLIENT_CERT"] = certPem,
            ["S3WORKER_API__TLS__CLIENT_KEY"] = keyPem,
            ["S3WORKER_API__TLS__CLIENT_CA_PEM"] = caPem,
            ["S3WORKER_API__ETCD_NODES"] = "https://etcd-node-1:8080;https://etcd-node-2:8080",
        };

    [Fact]
    public void CreateHandler_AttachesClientCertAndValidatesChainAgainstCa()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa("channel3-ca");
        var (certPem, keyPem) = TestPki.IssueCertificate(caPem, caKeyPem, "s3worker");
        var (otherCaPem, otherCaKeyPem) = TestPki.GenerateCa("channel3-foreign");
        var (otherCertPem, otherKeyPem) = TestPki.IssueCertificate(otherCaPem, otherCaKeyPem, "s3worker");
        var env = EnvWithPems(caPem, certPem, keyPem);
        var options = S3WorkerEnv.Load(key => env.TryGetValue(key, out var value) ? value : null).Throw().Value;

        using var handler = EtcdChannel3Client.CreateHandler(options);
        handler.ClientCertificates.Count.Should().Be(1);
        handler.ClientCertificates[0]!.Subject.Should().Contain("CN=s3worker");
        handler.ServerCertificateCustomValidationCallback.Should().NotBeNull();

        using var valid = TlsMaterial.LoadPemPair(certPem, keyPem);
        using var foreign = TlsMaterial.LoadPemPair(otherCertPem, otherKeyPem);
        handler.ServerCertificateCustomValidationCallback!(
            null!, valid, null, SslPolicyErrors.None).Should().BeTrue();
        handler.ServerCertificateCustomValidationCallback!(
            null!, foreign, null, SslPolicyErrors.None).Should().BeFalse();
    }

    [Fact]
    public async Task RequestServerCert_PostsInstanceAndParsesResponseOrFails()
    {
        var handler = new CaptureHandler(_ => Respond(
            """{"cert_pem":"CERT","key_pem":"KEY","ca_pem":"CA","updated_unix":12345}"""));
        using var http = new HttpClient(handler);

        var result = await EtcdChannel3Client.RequestServerCertAsync(
            http, "https://etcd-seed:8080", "s3worker-1", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.CertPem.Should().Be("CERT");
        result.Value.KeyPem.Should().Be("KEY");
        result.Value.CaPem.Should().Be("CA");
        result.Value.UpdatedUnix.Should().Be(12345);
        handler.Request!.Method.Should().Be(HttpMethod.Post);
        handler.Request!.RequestUri.Should().Be("https://etcd-seed:8080/api/s3worker/server-cert");
        handler.Body.Should().Be("""{"instance":"s3worker-1"}""");

        foreach (var (status, body) in new[]
        {
            (HttpStatusCode.BadRequest, "{}"),
            (HttpStatusCode.ServiceUnavailable, "{}"),
            (HttpStatusCode.OK, """{"cert_pem":"ONLY"}"""),
            (HttpStatusCode.OK, "{not-json"),
        })
        {
            var rejected = new CaptureHandler(_ => Respond(body, status));
            using var rejectedHttp = new HttpClient(rejected);
            var failed = await EtcdChannel3Client.RequestServerCertAsync(
                rejectedHttp, "https://etcd-seed:8080", "s3worker-1", CancellationToken.None);
            failed.IsSuccess.Should().BeFalse();
            failed.Error!.Message.Should().Contain("server-cert");
            failed.Error!.Message.Should().NotContain(body);
            if (status == HttpStatusCode.BadRequest)
                failed.Error.Should().BeOfType<ServerCertRejectedException>();
        }
    }

    [Fact]
    public async Task DiscoverAsync_ParsesNodesAndFailsWhenAllUnavailable()
    {
        var ok = new CaptureHandler(_ => Respond(
            """[{"url":"https://etcd1:8080","instance":"etcd1"},{"url":"https://etcd2:8080","instance":"etcd2"}]"""));
        using var httpOk = new HttpClient(ok);
        var found = await EtcdChannel3Client.DiscoverAsync(
            httpOk, ["https://etcd-seed:8080"], CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value.Should().HaveCount(2);
        found.Value[0].Url.Should().Be("https://etcd1:8080");
        found.Value[0].Instance.Should().Be("etcd1");

        var fail = new CaptureHandler(_ => Respond("[]", HttpStatusCode.ServiceUnavailable));
        using var httpFail = new HttpClient(fail);
        var missing = await EtcdChannel3Client.DiscoverAsync(
            httpFail, ["https://etcd-seed:8080"], CancellationToken.None);
        missing.IsSuccess.Should().BeFalse();
        missing.Error!.Message.Should().Contain("discovery nodes unavailable");
    }
}
