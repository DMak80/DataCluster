using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.Shared.Tls;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.App;

// Секции и CN-авторизация EtcdNodeApiAuthMiddleware (09-api-sections.md §1–§2,
// §4, §6–§7; матрица stage-4/plan.md §3.1): реальный Kestrel-сокет + TestPki-
// серты (in-memory TLS клиентский серт не исполняет). Маршруты — заглушки;
// /api/s3worker/* не маппится (секция зарезервирована, операций нет — §7).
// Порт — свободный динамический; фиксированных ожиданий-сон нет.
public class ApiSectionsMiddlewareTests
{
    // CA контура (серверный серт + клиентские серты секций) и временный CA
    // бутстрапа (клиентский серт панели CN seed) — локальные TestPki-хелперы.
    private static readonly (string CaPem, string CaKeyPem) ContourCa = GenerateCa("etcdnode-api-unit");
    private static readonly (string CaPem, string CaKeyPem) BootstrapCa = GenerateCa("bootstrap-ca-unit");
    private static readonly (string CertPem, string KeyPem) ServerCert =
        IssueCertificate(ContourCa.CaPem, ContourCa.CaKeyPem, "etcdnode");

    private sealed record Host(WebApplication App, int Port, ApiTrustSlot Trust);

    // Хост: ConfigureMtls (слот доверия: bootstrapPhase — временный CA, иначе
    // CA контура) + EtcdNodeApiAuthMiddleware + заглушки маршрутов этапов 4–6.
    private static Host StartHost(bool bootstrapPhase)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        var tls = new TlsOptions
        {
            ServerCertPem = ServerCert.CertPem,
            ServerKeyPem = ServerCert.KeyPem,
            ClientCaPem = ContourCa.CaPem,
            BootstrapCaPem = bootstrapPhase ? BootstrapCa.CaPem : null,
            AllowInsecureHttp = false,
        };
        var port = FreePort();
        // ДО Build — ConfigureKestrel этап хоста (управляемый серт — null: PEM из TlsOptions).
        TlsEndpoints.ConfigureMtls(builder, tls, port, managedCert: null);
        var app = builder.Build();
        var trust = app.Services.GetRequiredService<ApiTrustSlot>();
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
        return new Host(app, port, trust);
    }

    // --- Матрица §3.1: CN × метод/путь → код (20 строк). ---
    [Theory]
    [InlineData("etcdnode", "GET", "/api/etcd/config", 200)]
    [InlineData("etcdnode", "POST", "/api/etcd/stop", 202)]
    [InlineData("etcdnode", "POST", "/api/etcd/password", 200)]
    [InlineData("etcdnode", "GET", "/api/admin-panel/config", 403)]
    [InlineData("etcdnode", "POST", "/api/admin-panel/keys", 403)]
    [InlineData("etcdnode", "GET", "/api/s3worker/ping", 403)]
    [InlineData("adminpanel", "GET", "/api/admin-panel/config", 200)]
    [InlineData("adminpanel", "POST", "/api/admin-panel/keys", 200)]
    [InlineData("adminpanel", "GET", "/api/etcd/config", 403)]
    [InlineData("adminpanel", "POST", "/api/etcd/stop", 403)]
    [InlineData("adminpanel", "POST", "/api/etcd/password", 403)]
    [InlineData("adminpanel", "GET", "/api/s3worker/ping", 403)]
    [InlineData("s3worker", "GET", "/api/s3worker/ping", 404)]
    [InlineData("s3worker", "GET", "/api/etcd/config", 403)]
    [InlineData("s3worker", "GET", "/api/admin-panel/config", 403)]
    [InlineData("panel", "GET", "/api/etcd/config", 403)]
    [InlineData("etcdnode-extra", "GET", "/api/etcd/config", 403)]
    [InlineData("panel", "GET", "/api/admin-panel/config", 403)]
    [InlineData("panel", "GET", "/api/s3worker/ping", 403)]
    [InlineData("etcdnode-extra", "GET", "/api/s3worker/ping", 403)]
    public async Task SectionMatrix_CnAndPath_ReturnsExpected(
        string cn, string method, string path, int expected)
    {
        var host = StartHost(bootstrapPhase: false);
        using var _app = host.App;
        await WaitReadyAsync(host.Port, TestContext.Current.CancellationToken);

        var status = await SendAsync(host, method, path, cn);

        ((int)status).Should().Be(expected, $"CN '{cn}' on {method} {path}");
    }

    // --- Закрытый /api/* без серта — 401 до проверки секции (в т.ч. удалённые
    // маршруты, неизвестный раздел и не-GET discovery; 09 §1/§6). ---
    [Theory]
    [InlineData("GET", "/api/etcd/config")]
    [InlineData("GET", "/api/admin-panel/config")]
    [InlineData("POST", "/api/restart")]
    [InlineData("GET", "/api/config")]
    [InlineData("GET", "/api/unknown/x")]
    [InlineData("POST", "/api/discovery/nodes")]
    public async Task NoClientCert_ClosedApi_401(string method, string path)
    {
        var host = StartHost(bootstrapPhase: false);
        using var _app = host.App;
        await WaitReadyAsync(host.Port, TestContext.Current.CancellationToken);

        var status = await SendAsync(host, method, path);

        status.Should().Be(HttpStatusCode.Unauthorized, $"{method} {path} without a client certificate");
    }

    // --- Неизвестный раздел и удалённые маршруты с валидным сертом любого
    // CN — 404 (09 §2/§6). ---
    [Fact]
    public async Task UnknownSection_AndLegacyRoutes_ValidCert_404()
    {
        var host = StartHost(bootstrapPhase: false);
        using var _app = host.App;
        await WaitReadyAsync(host.Port, TestContext.Current.CancellationToken);

        foreach (var cn in new[] { "etcdnode", "adminpanel", "panel" })
        {
            foreach (var path in new[] { "/api", "/api/restart", "/api/config", "/api/unknown/x" })
            {
                var status = await SendAsync(host, "GET", path, cn);
                status.Should().Be(HttpStatusCode.NotFound, $"CN '{cn}' on GET {path}");
            }
        }
    }

    // --- Открытая зона без серта: /healthz, /metrics и GET /api/discovery/nodes
    // (включая завершающий '/') — pass-through (09 §1/§7). ---
    [Fact]
    public async Task OpenZone_NoCert_Allowed()
    {
        var host = StartHost(bootstrapPhase: false);
        using var _app = host.App;
        await WaitReadyAsync(host.Port, TestContext.Current.CancellationToken);

        (await SendAsync(host, "GET", "/healthz"))
            .Should().Be(HttpStatusCode.OK, "GET /healthz is open");
        (await SendAsync(host, "GET", "/metrics"))
            .Should().Be(HttpStatusCode.OK, "GET /metrics is open");
        (await SendAsync(host, "GET", "/api/discovery/nodes"))
            .Should().Be(HttpStatusCode.OK, "GET /api/discovery/nodes is open without a certificate");
        (await SendAsync(host, "GET", "/api/discovery/nodes/"))
            .Should().Be(HttpStatusCode.OK, "trailing slash discovery is open without a certificate");
    }

    // --- Бутстрап-фаза (09 §4): временный CA + CN seed принимаются ТОЛЬКО
    // для POST /api/etcd/password; контурный серт не проходит цепочку к
    // временному CA — 401. ---
    [Fact]
    public async Task BootstrapPhase_SeedCert_OnlyPasswordAllowed()
    {
        var host = StartHost(bootstrapPhase: true);
        using var _app = host.App;
        await WaitReadyAsync(host.Port, TestContext.Current.CancellationToken);

        (await SendAsync(host, "POST", "/api/etcd/password", "seed", bootstrapCa: true))
            .Should().Be(HttpStatusCode.OK, "bootstrap seed cert on POST /api/etcd/password");
        (await SendAsync(host, "GET", "/api/etcd/config", "seed", bootstrapCa: true))
            .Should().Be(HttpStatusCode.Forbidden, "bootstrap allows only POST /api/etcd/password");
        (await SendAsync(host, "POST", "/api/etcd/password", "etcdnode"))
            .Should().Be(HttpStatusCode.Unauthorized, "contour cert does not chain to the bootstrap CA");
    }

    // --- После переключения доверия на CA контура (09 §4): временный CA
    // отклоняется (401), контурный CA CN etcdnode принимается (200). ---
    [Fact]
    public async Task AfterTrustSwitch_TempCaRejected_ContourCnEtcdNodeAllowed()
    {
        var host = StartHost(bootstrapPhase: true);
        using var _app = host.App;
        await WaitReadyAsync(host.Port, TestContext.Current.CancellationToken);

        host.Trust.SwapToContourCa(TlsMaterial.LoadPem(ContourCa.CaPem));

        (await SendAsync(host, "POST", "/api/etcd/password", "seed", bootstrapCa: true))
            .Should().Be(HttpStatusCode.Unauthorized, "the bootstrap CA is rejected after the trust switch");
        (await SendAsync(host, "POST", "/api/etcd/password", "etcdnode"))
            .Should().Be(HttpStatusCode.OK, "contour CA and CN etcdnode pass the password operation");
    }

    // --- транспорт: запрос с сертом (или без) к реальному Kestrel-хосту. ---

    private static async Task<HttpStatusCode> SendAsync(
        Host host, string method, string path, string? cn = null, bool bootstrapCa = false)
    {
        var ct = TestContext.Current.CancellationToken;
        string? certPem = null;
        string? keyPem = null;
        if (cn is not null)
        {
            (certPem, keyPem) = bootstrapCa
                ? IssueCertificate(BootstrapCa.CaPem, BootstrapCa.CaKeyPem, cn)
                : IssueCertificate(ContourCa.CaPem, ContourCa.CaKeyPem, cn);
        }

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

    private static (string CaPem, string CaKeyPem) GenerateCa(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName} CA", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var ca = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        return (PemCert(ca), PemKey(rsa));
    }

    private static (string CertPem, string KeyPem) IssueCertificate(
        string caPem, string caKeyPem, string commonName)
    {
        using var ca = X509Certificate2.CreateFromPem(caPem, caKeyPem);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(commonName);
        san.AddDnsName("localhost");
        request.CertificateExtensions.Add(san.Build());
        using var cert = request.Create(
            ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(3),
            Guid.NewGuid().ToByteArray());
        var withKey = cert.CopyWithPrivateKey(rsa);
        return (PemCert(withKey), PemKey(rsa));
    }

    private static string PemCert(X509Certificate2 cert)
        => cert.ExportCertificatePem().ReplaceLineEndings("\n").TrimEnd() + "\n";

    private static string PemKey(RSA rsa)
        => rsa.ExportPkcs8PrivateKeyPem().ReplaceLineEndings("\n").TrimEnd() + "\n";
}
