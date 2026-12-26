using DataCluster.Shared.Core;
using DataCluster.Shared.Tls;
using DataCluster.S3Worker.App;
using DataCluster.S3Worker.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using System.Text.Json;

// LOAD_CLIENT_ENV → DISCOVER_ETCD → REQUEST_SERVER_CERT → BIND_MTLS → READY
// (arch/s3worker/processes/i-worker-startup.md §2). Секреты и PEM не логируются.
var options = S3WorkerEnv.Load(key => Environment.GetEnvironmentVariable(key)).Throw().Value;
using var channel3 = EtcdChannel3Client.CreateHttpClient(options);
var payload = (await WorkerStartup.AcquireServerCertAsync(
    options, channel3, TimeProvider.System, CancellationToken.None).Throw()).Value;
var serverCert = TlsMaterial.LoadPemPair(payload.CertPem, payload.KeyPem);
var clientCa = TlsMaterial.LoadPem(payload.CaPem);

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(new ClientCertAuthOptions(true, clientCa));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(channel3);
builder.Services.AddSingleton<HealthState>();
builder.Services.AddSingleton<WorkerMetrics>();
builder.Services.AddHostedService<WorkerLoopsHostedService>();
builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenAnyIP(8080, listen =>
{
    var https = new HttpsConnectionAdapterOptions
    {
        ServerCertificate = serverCert,
        ClientCertificateMode = ClientCertificateMode.AllowCertificate,
    };
    https.AllowAnyClientCertificate();
    listen.UseHttps(https);
}));

var app = builder.Build();
app.UseMiddleware<ClientCertAuthMiddleware>();
app.UseMiddleware<AdminPanelCnMiddleware>();

var thresholds = builder.Configuration.GetSection("S3Worker:Thresholds").Get<S3WorkerThresholds>()
    ?? new S3WorkerThresholds(100, 90, 15, 60, 20);
var watchdog = builder.Configuration.GetSection("S3Worker:Loops:Watchdog").Get<S3WorkerWatchdog>()
    ?? new S3WorkerWatchdog(true, 2, 15, 1);
var loopsSection = builder.Configuration.GetSection("S3Worker:Loops");
var loops = (loopsSection.Get<S3WorkerLoops>()
    ?? new S3WorkerLoops(5, 5, 2000, 360, watchdog))
    with { Watchdog = loopsSection.GetSection("Watchdog").Get<S3WorkerWatchdog>() ?? watchdog };
var parallelism = builder.Configuration.GetSection("S3Worker:Parallelism").Get<S3WorkerParallelism>()
    ?? new S3WorkerParallelism(4);

app.MapGet("/healthz", (HealthState health) =>
{
    try
    {
        return Results.Json(health.Snapshot(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
    catch (Exception)
    {
        // Непредвиденная ошибка снимка состояния → Degraded, не 500
        // (Snapshot сетевых проб не выполняет; arch/s3worker/08-operability.md §4).
        return Results.Json(
            new HealthSnapshot("Degraded", new Dictionary<string, HealthSection>
            {
                ["api-s3worker"] = new("Degraded", "snapshot failed"),
                ["mtls"] = new("Degraded"),
                ["leader"] = new("Degraded"),
                ["loops-alive"] = new("Degraded"),
            }),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
});
app.MapGet("/metrics", (WorkerMetrics metrics) =>
    Results.Text(metrics.Render(), "text/plain; version=0.0.4"));
app.MapGet("/api/config", () => Results.Json(
    new { source = "env", thresholds, loops, parallelism },
    new JsonSerializerOptions(JsonSerializerDefaults.Web)));
await app.RunAsync();
