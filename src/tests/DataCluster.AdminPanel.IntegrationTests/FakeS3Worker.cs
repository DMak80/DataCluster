using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DataCluster.Shared.Tls;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>
/// In-process HTTPS-воркер S3 для канала 2: 10 прикладных маршрутов
/// arch/s3worker/07-api.md §1, авторизация /api/* по цепочке CA и CN adminpanel
/// (401 без валидного серта, 403 при чужом CN), проброс статуса и тела из
/// <see cref="FakeAdminPanelBackend"/>. Динамический порт, адрес публикуется в
/// <see cref="FakeAdminPanelBackend.WorkersJson"/> только после старта.
/// </summary>
public sealed class FakeS3Worker : IAsyncDisposable
{
    private const string ExpectedCn = "adminpanel";

    private readonly WebApplication _app;
    private readonly FakeAdminPanelBackend _backend;

    private FakeS3Worker(WebApplication app, string url, FakeAdminPanelBackend backend)
    {
        _app = app;
        _backend = backend;
        Url = url;
    }

    public string Url { get; }

    public static async Task<FakeS3Worker> StartAsync(
        string serverCertPem, string serverKeyPem, string caPem, FakeAdminPanelBackend backend)
    {
        var serverCert = TestPki.LoadPair(serverCertPem, serverKeyPem);
        var ca = X509Certificate2.CreateFromPem(caPem);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(https =>
            {
                https.ServerCertificate = serverCert;
                // Клиентский серт проверяется middleware → HTTP 401/403, а не разрыв TLS
                // (arch/s3worker/07-api.md §2, DataCluster.Shared.Tls.ClientCertAuthMiddleware).
                https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                https.ClientCertificateValidation = (_, _, _) => true;
            })));

        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value ?? "/";
            if (!path.Equals("/api", StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }

            var certificate = context.Connection.ClientCertificate;
            if (certificate is null || !TlsChain.ValidateChain(certificate, ca))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            if (!string.Equals(CommonName(certificate), ExpectedCn, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next();
        });

        MapRoute(app, "POST", "/api/s3/clusters", backend);
        MapRoute(app, "DELETE", "/api/s3/clusters/{cluster}", backend);
        MapRoute(app, "POST", "/api/s3/clusters/{cluster}/nodes", backend);
        MapRoute(app, "DELETE", "/api/s3/clusters/{cluster}/nodes/{node}", backend);
        MapRoute(app, "PUT", "/api/s3/clusters/{cluster}/nodes/{node}/resources", backend);
        MapRoute(app, "PUT", "/api/s3/clusters/{cluster}/links", backend);
        MapRoute(app, "POST", "/api/s3/clusters/{cluster}/nodes/{node}/deny", backend);
        MapRoute(app, "POST", "/api/s3/clusters/{cluster}/nodes/{node}/allow", backend);
        MapRoute(app, "POST", "/api/s3/clusters/{cluster}/rotations", backend);
        MapRoute(app, "POST", "/api/s3/clusters/{cluster}/sync-probe", backend);

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var url = address.Replace("0.0.0.0", "127.0.0.1");
        backend.WorkersJson = $$"""
            {"items":[{"instance":"s3worker-a","address":"{{url}}","status":"ACTIVE","leader":false,"last_seen_unix":100}]}
            """;
        return new FakeS3Worker(app, url, backend);
    }

    private static void MapRoute(WebApplication app, string method, string pattern, FakeAdminPanelBackend backend)
        => app.MapMethods(pattern, [method], async (HttpContext context) =>
        {
            var status = backend.S3WorkerStatus;
            var body = backend.S3WorkerBody;
            backend.S3WorkerRoutes.Add($"{method} {context.Request.Path.Value}");
            using var reader = new StreamReader(context.Request.Body);
            var requestBody = await reader.ReadToEndAsync();
            if (!string.IsNullOrEmpty(requestBody))
                backend.S3WorkerBodies.Add(requestBody);
            return Results.Text(body, "application/json", Encoding.UTF8, status);
        });

    private static string? CommonName(X509Certificate2 certificate)
    {
        foreach (var part in certificate.Subject.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                return trimmed[3..].Trim();
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(TimeSpan.FromSeconds(5));
        await _app.DisposeAsync();
    }
}
