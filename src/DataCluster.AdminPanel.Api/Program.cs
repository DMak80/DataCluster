using DataCluster.AdminPanel.Api;
using DataCluster.AdminPanel.Api.Auth;
using DataCluster.AdminPanel.Api.Certs;
using DataCluster.AdminPanel.Api.Configuration;
using DataCluster.AdminPanel.Api.Https;
using DataCluster.AdminPanel.Api.Inspection;
using DataCluster.AdminPanel.Api.Operations;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

// Точка входа панели: настройки/auth/TLS — из env и API EtcdNode,
// HTTPS-only 8080, cookie-auth по паролю, mTLS к агентам EtcdNode.
var panelTlsStore = new PanelTlsStore();
var builder = WebApplication.CreateBuilder(args);

// ADMINPANEL_API__ENDPOINTS__0 → AdminPanel:Api:Endpoints:0; ADMINPANEL_API__TLS__CLIENT_* → AdminPanel:Api:Tls:* (корень AdminPanel: сохраняется).
builder.Configuration.AddAdminPanelEnvironment();

builder.Services.Configure<EtcdOptions>(builder.Configuration.GetSection("AdminPanel:Etcd"));
builder.Services.Configure<WorkerApiOptions>(builder.Configuration.GetSection("AdminPanel:Workers"));
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("AdminPanel:Auth"));
builder.Services.Configure<PanelTlsOptions>(builder.Configuration.GetSection("AdminPanel:Tls"));
builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection("AdminPanel:Api"));
builder.Services.Configure<ApiTlsOptions>(builder.Configuration.GetSection("AdminPanel:Api:Tls"));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(panelTlsStore);
builder.Services.AddSingleton<PanelSettingsStore>();
builder.Services.AddSingleton<ISnapshotStore, SnapshotStore>();
builder.Services.AddSingleton<EtcdNodeHealthStore>();
builder.Services.AddSingleton<IEtcdNodeHealthStore>(sp => sp.GetRequiredService<EtcdNodeHealthStore>());
builder.Services.AddSingleton<DiscoveryStore>();
builder.Services.AddSingleton<IDiscoveryStore>(sp => sp.GetRequiredService<DiscoveryStore>());
builder.Services.AddSingleton<DiscoveryPoller>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DiscoveryPoller>());
builder.Services.AddSingleton<WorkerTlsMaterial>();
builder.Services.AddSingleton<AdminPanelDataGateway>();
builder.Services.AddSingleton<IAdminPanelDataGateway>(sp => sp.GetRequiredService<AdminPanelDataGateway>());

builder.Services
   .AddHttpClient(WorkerApiGateway.HttpClientName)
   .ConfigurePrimaryHttpMessageHandler(sp => new WorkerTlsHandler(
        sp.GetRequiredService<WorkerTlsMaterial>()));
builder.Services.AddSingleton<WorkerApiGateway>();
builder.Services.AddSingleton<IWorkerApiGateway>(sp => sp.GetRequiredService<WorkerApiGateway>());

builder.Services.AddSingleton<PanelSettingsRefresher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PanelSettingsRefresher>());
builder.Services.AddSingleton<SnapshotRefresher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SnapshotRefresher>());
builder.Services.AddSingleton<WorkerHealthPoller>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<WorkerHealthPoller>());
builder.Services.AddSingleton<PanelTlsLoader>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PanelTlsLoader>());

builder.Services.AddSingleton<CertificateCheckService>();
builder.Services.AddSingleton<OverviewQueryHandler>();
builder.Services.AddSingleton<EtcdQueryHandler>();
builder.Services.AddSingleton<WorkersQueryHandler>();
builder.Services.AddSingleton<AlertsQueryHandler>();
builder.Services.AddSingleton<EtcdConfigCommands>();
builder.Services.AddSingleton<WorkerCommands>();
builder.Services.AddSingleton<Channel1WorkerClient>();
builder.Services.AddSingleton<IChannel1WorkerClient>(sp => sp.GetRequiredService<Channel1WorkerClient>());
builder.Services.AddSingleton<WorkerAddressSelector>();

builder.Services
   .AddHttpClient(Channel2S3WorkerClient.HttpClientName)
   .ConfigurePrimaryHttpMessageHandler(sp => new WorkerTlsHandler(
        sp.GetRequiredService<WorkerTlsMaterial>()));
builder.Services.AddSingleton<Channel2S3WorkerClient>();
builder.Services.AddSingleton<IChannel2S3WorkerClient>(
    sp => sp.GetRequiredService<Channel2S3WorkerClient>());
builder.Services.AddSingleton<S3Commands>();

builder.Services.AddAdminPanelCore();

builder.Services.AddSingleton<IAdminAuthenticator, AdminAuthenticator>();
builder.Services.AddSingleton<ILoginRateLimiter, LoginRateLimiter>();
builder.Services.AddSingleton<IAdminLoginService, AdminLoginService>();
builder.Services.AddCookieAuth();

builder.Services
   .AddHealthChecks()
   .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"])
   .AddCheck<EtcdHealthCheck>("etcd");

// HTTPS-only: серт панели публикуется из env (`ADMINPANEL_TLS__CERT/KEY`). Слушатель задаётся кодом,
// внешний ASPNETCORE_URLS игнорируется — HTTP-режима нет.
builder.WebHost.ConfigureKestrel(options =>
    options.ListenAnyIP(8080, listen => listen.UseHttps(https =>
        https.ServerCertificateSelector = (_, _) => panelTlsStore.ActiveCertificate)));

var app = builder.Build();

var webRoot = app.Environment.WebRootPath
    ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (!Directory.Exists(webRoot))
    app.Logger.LogWarning("wwwroot is empty — SPA bundle not built (cd frontend && npm run build)");

app.Use(async (context, next) =>
{
    if (context.Request.Path.Value is "/" or "/index.html")
        context.Response.Headers.CacheControl = "no-cache";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseApiAuthorization();

app.MapAuthApi();
app.MapInspectionApi();
app.MapOperationsApi();
app.MapS3Api();

app.MapHealthChecks(
    "/api/healthz",
    new HealthCheckOptions
    {
        Predicate = registration => registration.Tags.Contains("live"),
        ResponseWriter = HealthzWriter.WriteStatus,
    });

app.MapFallback("/api/{**_}", () => Results.Problem(
    statusCode: StatusCodes.Status404NotFound, title: "Not found"));

if (File.Exists(Path.Combine(webRoot, "index.html")))
    app.MapFallbackToFile("index.html");
else
    app.MapFallback(() => Results.NotFound());

app.Run();

// Экспозиция точки входа для WebApplicationFactory в интеграционных тестах.
public partial class Program;
