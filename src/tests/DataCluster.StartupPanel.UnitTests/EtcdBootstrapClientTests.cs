using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.StartupPanel.Core.Bootstrap;

// Бутстрап-клиент EtcdNode API: POST /api/etcd/password по mTLS с бутстрап-клиентским
// сертом CN seed (временный CA), сервер проверяется только по CA контура с проверкой
// имени host.docker.internal; коды 200/не-200/сеть/таймаут/внешняя отмена; секреты
// не попадают в результат (arch/startup-panel/03-startup-process.md §3).
public class EtcdBootstrapClientTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
            => _responder = responder;

        public string? Method { get; private set; }
        public Uri? RequestUri { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            Method = request.Method.Method;
            RequestUri = request.RequestUri;
            if (request.Content is not null)
                Body = await request.Content.ReadAsStringAsync(CancellationToken.None);
            return await _responder(request, ct);
        }
    }

    private static readonly Uri Endpoint =
        new("https://host.docker.internal:49152/api/etcd/password");

    [Fact]
    public async Task PostPasswordAsync_200_PostsJsonToExactUri_ReturnsAccepted()
    {
        var handler = new FakeHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var client = new EtcdBootstrapClient(handler);

        var result = await client.PostPasswordAsync(Endpoint, "etcd-secret", CancellationToken.None);

        result.Status.Should().Be(BootstrapPasswordStatus.Accepted);
        result.HttpStatus.Should().BeNull();
        handler.Method.Should().Be("POST");
        handler.RequestUri.Should().Be(Endpoint);
        handler.Body.Should().NotBeNull();
        using var document = JsonDocument.Parse(handler.Body!);
        document.RootElement.EnumerateObject().Select(p => p.Name).Should().Equal("password");
        document.RootElement.GetProperty("password").GetString().Should().Be("etcd-secret");
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, 400)]
    [InlineData(HttpStatusCode.Conflict, 409)]
    [InlineData(HttpStatusCode.InternalServerError, 500)]
    public async Task PostPasswordAsync_Non200_ReturnsRejectedWithStatus(
        HttpStatusCode code, int expected)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(code) { Content = new StringContent("secret-body") }));
        using var client = new EtcdBootstrapClient(handler);

        var result = await client.PostPasswordAsync(Endpoint, "etcd-secret", CancellationToken.None);

        result.Status.Should().Be(BootstrapPasswordStatus.Rejected);
        result.HttpStatus.Should().Be(expected);
        result.Error.Should().BeNull();
        result.Error.Should().NotContain("secret-body");
        result.ToString().Should().NotContain("secret-body");
    }

    [Fact]
    public async Task PostPasswordAsync_NetworkFailure_ReturnsUnreachable_WithoutPassword()
    {
        var handler = new FakeHandler((_, _) =>
            throw new HttpRequestException("connection refused"));
        using var client = new EtcdBootstrapClient(handler);

        var result = await client.PostPasswordAsync(Endpoint, "etcd-secret", CancellationToken.None);

        result.Status.Should().Be(BootstrapPasswordStatus.Unreachable);
        result.Error.Should().Contain("connection refused");
        result.Error.Should().NotContain("etcd-secret");
    }

    [Fact]
    public async Task PostPasswordAsync_Timeout_ReturnsUnreachable()
    {
        var handler = new FakeHandler((_, _) => throw new TaskCanceledException("timeout"));
        using var client = new EtcdBootstrapClient(handler);

        var result = await client.PostPasswordAsync(Endpoint, "etcd-secret", CancellationToken.None);

        result.Status.Should().Be(BootstrapPasswordStatus.Unreachable);
        result.Error.Should().Be("timeout");
    }

    [Fact]
    public async Task PostPasswordAsync_ExternalCancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new FakeHandler((_, _) => throw new OperationCanceledException(cts.Token));
        using var client = new EtcdBootstrapClient(handler);

        await FluentActions.Awaiting(() =>
                client.PostPasswordAsync(Endpoint, "etcd-secret", cts.Token))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public void Constructor_LoadsBootstrapClientCert_AndContourTrust()
    {
        var contour = TlsGenerator.WithInternalClient(TlsGenerator.Generate());
        var bootstrap = TlsGenerator.GenerateBootstrap();

        using var client = new EtcdBootstrapClient(contour, bootstrap);

        client.ClientCertificate.Should().NotBeNull();
        client.ClientCertificate!.Subject.Should().Be($"CN={TlsGenerator.ClientCn}");
        client.TrustedCa.Should().NotBeNull();
        client.TrustedCa!.Subject.Should().Be($"CN={TlsGenerator.CaCn}");
    }

    [Fact]
    public void ValidateServerCertificate_AcceptsContourServer_RejectsWrongCa_AndNameMismatch()
    {
        var contour = TlsGenerator.Generate();
        var bootstrap = TlsGenerator.GenerateBootstrap();
        using var ca = X509Certificate2.CreateFromPem(contour.CaPem);
        using var server = X509Certificate2.CreateFromPem(contour.ServerCertPem);
        using var bootCa = X509Certificate2.CreateFromPem(bootstrap.BootstrapCaCertPem);
        using var bootClient = X509Certificate2.CreateFromPem(bootstrap.BootstrapClientCertPem);

        EtcdBootstrapClient.ValidateServerCertificate(server, ca).Should().BeTrue();
        EtcdBootstrapClient.ValidateServerCertificate(server, bootCa).Should().BeFalse();
        EtcdBootstrapClient.ValidateServerCertificate(bootClient, ca).Should().BeFalse();
        EtcdBootstrapClient.IsServerCertificateAcceptable(server, ca, SslPolicyErrors.None)
            .Should().BeTrue();
        EtcdBootstrapClient.IsServerCertificateAcceptable(
                server, ca, SslPolicyErrors.RemoteCertificateNameMismatch)
            .Should().BeFalse();
    }
}
