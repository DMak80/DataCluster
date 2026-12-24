using System.Net;
using System.Security.Cryptography.X509Certificates;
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
/// отдаёт /healthz, /api/config, открытый /api/discovery/nodes и принимает
/// /api/etcd/config, /api/restart.
/// </summary>
public sealed class FakeEtcdNodeAgent : IAsyncDisposable
{
    private sealed class State
    {
        public int HealthStatus = StatusCodes.Status200OK;
        public int RestartStatus = StatusCodes.Status202Accepted;
        public int ConfigStatus = StatusCodes.Status200OK;
        public string? LastConfigBody;
        public int DiscoveryStatus = StatusCodes.Status200OK;
        public string DiscoveryBody = "[]";
        public int DiscoveryCalls = 0;
    }

    private readonly WebApplication _app;
    private readonly State _state;

    private FakeEtcdNodeAgent(WebApplication app, State state, string url)
    {
        _app = app;
        _state = state;
        Url = url;
    }

    public string Url { get; }

    public int HealthStatusCode
    {
        get => _state.HealthStatus;
        set => _state.HealthStatus = value;
    }

    public int RestartStatusCode
    {
        get => _state.RestartStatus;
        set => _state.RestartStatus = value;
    }

    public int ConfigPutStatusCode
    {
        get => _state.ConfigStatus;
        set => _state.ConfigStatus = value;
    }

    public string? LastConfigBody => _state.LastConfigBody;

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
        string serverCertPem, string serverKeyPem, string clientCaPem)
    {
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
        app.MapGet("/api/config", (HttpContext context) =>
            context.Connection.ClientCertificate is null
                ? Results.StatusCode(StatusCodes.Status401Unauthorized)
                : Results.Ok(new { source = "etcd", docker = new { mode = "docker" } }));
        app.MapPut("/api/etcd/config", async (HttpContext context) =>
        {
            if (context.Connection.ClientCertificate is null)
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            using var reader = new StreamReader(context.Request.Body);
            state.LastConfigBody = await reader.ReadToEndAsync();
            return Results.StatusCode(state.ConfigStatus);
        });
        app.MapPost("/api/restart", (HttpContext context) =>
            context.Connection.ClientCertificate is null
                ? Results.StatusCode(StatusCodes.Status401Unauthorized)
                : Results.StatusCode(state.RestartStatus));
        app.MapGet("/api/discovery/nodes", (HttpContext context) =>
        {
            Interlocked.Increment(ref state.DiscoveryCalls);
            return Results.Text(state.DiscoveryBody, "application/json",
                System.Text.Encoding.UTF8, state.DiscoveryStatus);
        });

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new FakeEtcdNodeAgent(app, state, address.Replace("0.0.0.0", "127.0.0.1"));
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(TimeSpan.FromSeconds(5));
        await _app.DisposeAsync();
    }
}
