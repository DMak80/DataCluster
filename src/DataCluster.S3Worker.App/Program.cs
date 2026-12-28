using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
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

// Контент-корень = каталог сборки (/opt/s3worker в образе без WORKDIR):
// appsettings.json загружается и без ASPNETCORE_CONTENTROOT в env контейнера.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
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
var bucketName = builder.Configuration["S3Worker:Bucket"] ?? "";
if (!DomainValidation.IsValidBucketName(bucketName))
    throw new InvalidOperationException(
        "S3Worker:Bucket is required (env S3Worker__Bucket) and must match S3 bucket name pattern");
var defaultResources = builder.Configuration.GetSection("S3Worker:DefaultResources").Get<NodeResources>();
if (!DomainValidation.IsValidResources(defaultResources))
    throw new InvalidOperationException(
        "S3Worker:DefaultResources is required (appsettings.json) and must be valid resources");
var ownS3Options = builder.Configuration.GetSection("S3Worker:OwnS3").Get<S3WorkerOwnS3Options>()
    ?? new S3WorkerOwnS3Options();

builder.Services.AddSingleton(new ClientCertAuthOptions(true, clientCa));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(channel3);
var dockerOptions = builder.Configuration.GetSection("S3Worker:Docker").Get<S3WorkerDockerOptions>()
    ?? new S3WorkerDockerOptions();
builder.Services.AddSingleton(dockerOptions);
var repository = new SettingsRepository(channel3, options.EtcdNodes);
builder.Services.AddSingleton(repository);
var claims = new ClusterClaims(repository);
builder.Services.AddSingleton(claims);
var portAlloc = new PortAlloc(repository, options.Instance, claims);
builder.Services.AddSingleton(portAlloc);
var dockerFactory = new DockerEngineFactory();
builder.Services.AddSingleton(dockerFactory);
var pkiStore = new PkiStore(repository);
var secretsProvider = new ClusterSecretsStore(
    repository, (options.EtcdBackupAccessKey, options.EtcdBackupSecretKey));
var envComposer = new InstanceEnvComposer(repository, secretsProvider, pkiStore, ownS3Options);
var buckets = new BucketProvisioner(bucketName);
var admin = new OwnS3AdminClient();
var mesh = new MeshGovernor(repository, claims, pkiStore, admin, options.Instance, TimeProvider.System);
var gateway = new DockerNodeGateway(dockerOptions, dockerFactory, envComposer);
builder.Services.AddSingleton(gateway);
builder.Services.AddSingleton<IInstanceEnvComposer>(envComposer);
builder.Services.AddSingleton(pkiStore);
builder.Services.AddSingleton<IClusterSecretsProvider>(secretsProvider);
builder.Services.AddSingleton<IBucketProvisioner>(buckets);
builder.Services.AddSingleton<IMeshGovernor>(mesh);
builder.Services.AddSingleton<IOwnS3AdminClient>(admin);
var placement = new PlacementResolver(dockerOptions, gateway);
builder.Services.AddSingleton(new AddNodeProcess(
    repository, claims, gateway, placement, portAlloc, pkiStore, secretsProvider,
    envComposer, buckets, thresholds, options.Instance, TimeProvider.System));
builder.Services.AddSingleton(new RemoveNodeProcess(
    repository, claims, gateway, portAlloc, options.Instance, TimeProvider.System));
builder.Services.AddSingleton(new CredentialsRotator(
    repository, claims, gateway, portAlloc, pkiStore, secretsProvider,
    options.Instance, TimeProvider.System));
var health = new HealthState(TimeProvider.System);
builder.Services.AddSingleton(health);
builder.Services.AddSingleton(new SyncProbeProcess(
    repository, claims, admin, bucketName, thresholds, options.Instance,
    TimeProvider.System, SyncProbePulse.Create(health), WorkerLoopsHostedService.TickInterval));
builder.Services.AddSingleton(new ProvisioningProcess(
    repository, claims, gateway, placement, portAlloc,
    secretsProvider, buckets, mesh, thresholds, options.Instance));
builder.Services.AddSingleton(new DeprovisioningProcess(
    repository, claims, gateway, portAlloc, options.Instance));
builder.Services.AddSingleton(new NodeSupervisor(
    repository, claims, gateway, portAlloc, secretsProvider, thresholds, options.Instance));
builder.Services.AddSingleton(sp => ReconcileLoop.Create(
    repository,
    claims,
    gateway,
    sp.GetRequiredService<ProvisioningProcess>(),
    sp.GetRequiredService<DeprovisioningProcess>(),
    sp.GetRequiredService<NodeSupervisor>(),
    options.Instance,
    TimeProvider.System,
     sp.GetRequiredService<ILogger<ReconcileLoop>>(),
     sp.GetRequiredService<WorkerMetrics>(),
     health,
     mesh: mesh,
     rotate: sp.GetRequiredService<CredentialsRotator>(),
     addNode: sp.GetRequiredService<AddNodeProcess>(),
     removeNode: sp.GetRequiredService<RemoveNodeProcess>(),
     probe: sp.GetRequiredService<SyncProbeProcess>()));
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
                ["docker-hosts"] = new("Degraded"),
                ["claims"] = new("Degraded"),
            }),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
});
app.MapGet("/metrics", (WorkerMetrics metrics) =>
    Results.Text(metrics.Render(), "text/plain; version=0.0.4"));
app.MapGet("/api/config", () => Results.Json(
    new { source = "env", thresholds, loops, parallelism },
    new JsonSerializerOptions(JsonSerializerDefaults.Web)));
app.MapPost("/api/s3/clusters", async (CreateClusterRequest request, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.CreateAsync(
        request, repo, (options.EtcdBackupAccessKey, options.EtcdBackupSecretKey), ct)).ToResult());
app.MapDelete("/api/s3/clusters/{c}", async (string c, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.DeleteAsync(c, repo, ct)).ToResult());
app.MapPost("/api/s3/clusters/{c}/nodes",
    async (string c, CreateInstanceRequest request, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.AddNodeAsync(c, request, repo, ct, defaultResources)).ToResult());
app.MapDelete("/api/s3/clusters/{c}/nodes/{n}",
    async (string c, string n, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.RemoveNodeAsync(c, n, repo, ct)).ToResult());
app.MapPut("/api/s3/clusters/{c}/nodes/{n}/resources",
    async (string c, string n, NodeResources resources, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.UpdateResourcesAsync(c, n, resources, repo, ct, defaultResources)).ToResult());
app.MapPut("/api/s3/clusters/{c}/links",
    async (string c, LinksRequest request, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.PutLinksAsync(c, request, repo, ct)).ToResult());
app.MapPost("/api/s3/clusters/{c}/nodes/{n}/deny",
    async (string c, string n, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.DenyAsync(c, n, repo, ct)).ToResult());
app.MapPost("/api/s3/clusters/{c}/nodes/{n}/allow",
    async (string c, string n, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.AllowAsync(c, n, repo, ct)).ToResult());
app.MapPost("/api/s3/clusters/{c}/rotations",
    async (string c, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.RotateAsync(c, repo, ct)).ToResult());
app.MapPost("/api/s3/clusters/{c}/sync-probe",
    async (string c, SettingsRepository repo, CancellationToken ct)
    => (await ClusterApiRoutes.ProbeAsync(c, repo, ct)).ToResult());
app.MapPost("/api/seed/demo", async (SettingsRepository repo, IConfiguration cfg, CancellationToken ct) =>
{
    if (!cfg.GetValue<bool>("S3Worker:Api:EnableSeedEndpoint"))
        return Results.StatusCode(StatusCodes.Status404NotFound);
    return (await ClusterApiRoutes.SeedDemoAsync(cfg, repo, ct)).ToResult();
});
await app.RunAsync();
