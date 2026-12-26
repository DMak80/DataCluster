using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Tls;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>
/// In-process HTTPS-агент EtcdNode: проверяет клиентский серт панели по CA,
/// отдаёт /healthz, открытый /api/discovery/nodes и защищённые /api/admin-panel/*
/// (keys/cluster/config, а также 4 маршрута канала 1
/// /api/admin-panel/workers/{type}*: PUT .../count, GET .../workers/{type},
/// POST/GET .../server-cert).
/// </summary>
public sealed class FakeEtcdNodeAgent : IAsyncDisposable
{
    private sealed class State
    {
        public int HealthStatus = StatusCodes.Status200OK;
        public int DiscoveryStatus = StatusCodes.Status200OK;
        public string DiscoveryBody = "[]";
        public int DiscoveryCalls = 0;
    }

    private readonly WebApplication _app;
    private readonly State _state;
    private readonly FakeAdminPanelBackend _adminPanel;

    private FakeEtcdNodeAgent(WebApplication app, State state, string url, FakeAdminPanelBackend adminPanel)
    {
        _app = app;
        _state = state;
        _adminPanel = adminPanel;
        Url = url;
    }

    public string Url { get; }

    public FakeAdminPanelBackend AdminPanel => _adminPanel;

    public int HealthStatusCode
    {
        get => _state.HealthStatus;
        set => _state.HealthStatus = value;
    }

    public int DiscoveryStatusCode
    {
        get => _state.DiscoveryStatus;
        set => _state.DiscoveryStatus = value;
    }

    public string DiscoveryBody
    {
        get => _state.DiscoveryBody;
        set => _state.DiscoveryBody = value;
    }

    public int DiscoveryCalls => _state.DiscoveryCalls;

    public static async Task<FakeEtcdNodeAgent> StartAsync(
        string serverCertPem, string serverKeyPem, string clientCaPem, FakeAdminPanelBackend? adminPanel = null)
    {
        adminPanel ??= new FakeAdminPanelBackend();
        var serverCert = TestPki.LoadPair(serverCertPem, serverKeyPem);
        var ca = X509Certificate2.CreateFromPem(clientCaPem);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(https =>
            {
                https.ServerCertificate = serverCert;
                https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                https.ClientCertificateValidation = (certificate, _, _) =>
                    certificate is not null && TlsChain.ValidateChain(certificate, ca);
            })));

        var app = builder.Build();
        var state = new State();
        app.MapGet("/healthz", (HttpContext context) =>
            context.Connection.ClientCertificate is null
                ? Results.StatusCode(StatusCodes.Status401Unauthorized)
                : Results.StatusCode(state.HealthStatus));
        app.MapGet("/api/discovery/nodes", (HttpContext context) =>
        {
            Interlocked.Increment(ref state.DiscoveryCalls);
            return Results.Text(state.DiscoveryBody, "application/json",
                Encoding.UTF8, state.DiscoveryStatus);
        });

        app.MapPost("/api/admin-panel/keys", async (HttpContext context) =>
        {
            if (context.Connection.ClientCertificate is null)
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            adminPanel.Routes.Add("POST /api/admin-panel/keys");
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();
            string[] prefixes;
            try
            {
                using var doc = JsonDocument.Parse(body);
                prefixes = [.. doc.RootElement.GetProperty("prefixes").EnumerateArray()
                    .Select(e => e.GetString() ?? "")];
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return Results.StatusCode(StatusCodes.Status400BadRequest);
            }
            adminPanel.KeyRequests.Add([.. prefixes]);
            if (adminPanel.KeysStatus != StatusCodes.Status200OK)
                return Results.StatusCode(adminPanel.KeysStatus);
            var items = adminPanel.Keys
                .Where(kv => prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new
                {
                    key = kv.Key,
                    value_b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value)),
                    mod_revision = 1,
                    version = 1,
                })
                .ToArray();
            return Results.Json(new { items }, statusCode: adminPanel.KeysStatus);
        });
        app.MapGet("/api/admin-panel/cluster/members", (HttpContext context) =>
            JsonRoute(context, adminPanel, "GET /api/admin-panel/cluster/members",
                adminPanel.MembersJson, adminPanel.MembersStatus));
        app.MapGet("/api/admin-panel/cluster/alarms", (HttpContext context) =>
            JsonRoute(context, adminPanel, "GET /api/admin-panel/cluster/alarms",
                adminPanel.AlarmsJson, adminPanel.AlarmsStatus));
        app.MapGet("/api/admin-panel/cluster/maintenance", (HttpContext context) =>
            JsonRoute(context, adminPanel, "GET /api/admin-panel/cluster/maintenance",
                adminPanel.MaintenanceJson, adminPanel.MaintenanceStatus));
        app.MapGet("/api/admin-panel/config", (HttpContext context) =>
            JsonRoute(context, adminPanel, "GET /api/admin-panel/config",
                adminPanel.EffectiveConfigJson, StatusCodes.Status200OK));
        app.MapPut("/api/admin-panel/config", async (HttpContext context) =>
        {
            if (context.Connection.ClientCertificate is null)
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            adminPanel.Routes.Add("PUT /api/admin-panel/config");
            using var reader = new StreamReader(context.Request.Body);
            adminPanel.LastConfigBody = await reader.ReadToEndAsync();
            return Results.StatusCode(adminPanel.ConfigPutStatus);
        });
        app.MapPut("/api/admin-panel/workers/{type}/count", async (HttpContext context, string type) =>
        {
            if (context.Connection.ClientCertificate is null)
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            adminPanel.WorkerRoutes.Add($"PUT /api/admin-panel/workers/{type}/count");
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();
            adminPanel.WorkerCountBodies.Add(body);
            if (adminPanel.CountPutStatus != StatusCodes.Status200OK)
                return Results.StatusCode(adminPanel.CountPutStatus);
            try
            {
                using var doc = JsonDocument.Parse(body);
                var count = doc.RootElement.GetProperty("count").GetInt64();
                return Results.Text($$"""{"type":"{{type}}","count":{{count}}}""",
                    "application/json", Encoding.UTF8, StatusCodes.Status200OK);
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return Results.StatusCode(StatusCodes.Status400BadRequest);
            }
        });
        app.MapGet("/api/admin-panel/workers/{type}", (HttpContext context, string type) =>
            WorkerRoute(context, adminPanel, $"GET /api/admin-panel/workers/{type}",
                adminPanel.WorkersJson, adminPanel.WorkersStatus));
        app.MapPost("/api/admin-panel/workers/{type}/server-cert", (HttpContext context, string type) =>
            WorkerRoute(context, adminPanel, $"POST /api/admin-panel/workers/{type}/server-cert",
                adminPanel.ServerCertPostJson, adminPanel.ServerCertStatus));
        app.MapGet("/api/admin-panel/workers/{type}/server-cert", (HttpContext context, string type) =>
            WorkerRoute(context, adminPanel, $"GET /api/admin-panel/workers/{type}/server-cert",
                adminPanel.ServerCertGetJson, adminPanel.ServerCertStatus));

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new FakeEtcdNodeAgent(app, state, address.Replace("0.0.0.0", "127.0.0.1"), adminPanel);
    }

    private static IResult JsonRoute(
        HttpContext context, FakeAdminPanelBackend adminPanel, string route, string json, int status)
    {
        if (context.Connection.ClientCertificate is null)
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        adminPanel.Routes.Add(route);
        return Results.Text(json, "application/json", Encoding.UTF8, status);
    }

    private static IResult WorkerRoute(
        HttpContext context, FakeAdminPanelBackend adminPanel, string route, string json, int status)
    {
        if (context.Connection.ClientCertificate is null)
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        adminPanel.WorkerRoutes.Add(route);
        return Results.Text(json, "application/json", Encoding.UTF8, status);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(TimeSpan.FromSeconds(5));
        await _app.DisposeAsync();
    }
}
