using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DataCluster.Shared.Tls;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// mTLS HTTP API EtcdNode (arch/etcdnode/07-api.md §1): хендшейк проходит без
// клиентского серта (AllowCertificate), /api* требует клиентский серт
// per-install API-CA (401 без/с чужим сертом), /healthz и /metrics — открытая
// грань. Реальный Kestrel-сокет (WAF-транспорт in-memory TLS не исполняет) —
// порт динамический. Клиентский серт живёт в SslOptions хендшейков.
public class MtlsApiTests
{
    private static readonly (string CaPem, string CaKeyPem) ApiCa = TestPki.GenerateCa("etcdnode-api-test");
    private static readonly (string CaPem, string CaKeyPem) ForeignCa = TestPki.GenerateCa("foreign-api-test");

    private sealed record TlsHost(WebApplication App, int Port);

    private static TlsHost StartTlsHost(int port)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddHealthChecks();
        var (serverCertPem, serverKeyPem) = TestPki.IssueCertificate(
            ApiCa.CaPem, ApiCa.CaKeyPem, "etcdnode");
        var tls = new TlsOptions
        {
            ServerCertPem = serverCertPem,
            ServerKeyPem = serverKeyPem,
            ClientCaPem = ApiCa.CaPem,
            AllowInsecureHttp = false,
        };
        // ДО Build — ConfigureKestrel этап хоста (управляемый серт — null: PEM из TlsOptions).
        TlsEndpoints.ConfigureMtls(builder, tls, port, managedCert: null);
        var app = builder.Build();
        app.UseMiddleware<ClientCertAuthMiddleware>();
        app.MapGet("/api/ping", () => Results.Ok("pong"));
        app.MapHealthChecks("/healthz");
        app.MapGet("/metrics", () => Results.Ok("metrics-stub"));
        app.Start();
        return new TlsHost(app, port);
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
            // PFX round-trip: эфемерный ключ CreateFromPem не годится для SslStream
            // на macOS (ре-импорт делает ключ экспортируемым).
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

    [Fact]
    public async Task NoClientCert_Api_401_ButTlsHandshakePasses()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = FreePort();
        var host = StartTlsHost(port);
        using var _ = host.App;
        await WaitReadyAsync(port, ct);
        using var anon = Client(port);

        var response = await anon.GetAsync("/api/ping", ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WithApiCaClientCert_Api_200()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = FreePort();
        var host = StartTlsHost(port);
        using var _ = host.App;
        await WaitReadyAsync(port, ct);
        var (certPem, keyPem) = TestPki.IssueCertificate(ApiCa.CaPem, ApiCa.CaKeyPem, "panel");
        using var client = Client(port, certPem, keyPem);

        var response = await client.GetAsync("/api/ping", ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OpenEndpoints_HealthAndMetrics_NoClientCert_200()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = FreePort();
        var host = StartTlsHost(port);
        using var _ = host.App;
        await WaitReadyAsync(port, ct);
        using var anon = Client(port);

        (await anon.GetAsync("/healthz", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anon.GetAsync("/metrics", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ForeignCaClientCert_Api_401()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = FreePort();
        var host = StartTlsHost(port);
        using var _ = host.App;
        await WaitReadyAsync(port, ct);
        var (certPem, keyPem) = TestPki.IssueCertificate(ForeignCa.CaPem, ForeignCa.CaKeyPem, "intruder");
        using var client = Client(port, certPem, keyPem);

        var response = await client.GetAsync("/api/ping", ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
