using System.Security.Cryptography;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.App.HealthChecks;
using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Core.HealthChecks;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;
using DataCluster.Shared.Metrics;
using DataCluster.Shared.Metrics.Worker;

// Единый агент EtcdNode (arch/etcdnode/01-agent.md): один процесс на каждом
// контейнере etcdNode (managed/seed/external): mTLS API :8080, ClaimStore /etcd
// на localhost:2379, KeepaliveLoop + ReconcileLoop + SnapshotLoop под одним
// лидер-клеймом /etcd/leader.
var s3CaPem = Environment.GetEnvironmentVariable("ETCDNODE_S3_CA_PEM");
string? s3CaPemPath = null;
if (!string.IsNullOrWhiteSpace(s3CaPem))
{
    s3CaPemPath = Path.Combine(Path.GetTempPath(), "etcdnode-s3-ca.pem");
    File.WriteAllText(s3CaPemPath, s3CaPem);
    DataCluster.Shared.Tls.TlsMaterial.LoadPem(s3CaPem); // fail-fast битого PEM до старта
}

var options = EtcdNodeEnv.Load(s3CaPemPath: s3CaPemPath); // fail-fast env ETCDNODE_*
string[] localEndpoints = [EtcdDomainKeys.LocalEndpoint];

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<HealthState>();
builder.Services.AddSingleton<ILoopProgress>(sp => sp.GetRequiredService<HealthState>());
builder.Services.AddAppMetrics("EtcdNode", builder.Configuration.GetSection("EtcdNode:Metrics"));
// Breaker отказавших машин etcd-backup — ОДИН на процесс агента: окно 45 с
// переживает попытки выгрузки (arch/etcdnode/02-snapshots.md §4); нужен
// конструктору SnapshotLoop (иначе DI не активирует hosted service — N2).
builder.Services.AddSingleton(sp => new DataCluster.EtcdNode.Core.EtcdS3NodeBreaker(sp.GetRequiredService<TimeProvider>()));

// etcd-клиент: всегда свой узел http://localhost:2379; список endpoints не конфигурируется.
builder.Services.AddHttpClient("etcd", c => c.Timeout = TimeSpan.FromSeconds(7.5))
    .ConfigurePrimaryHttpMessageHandler(EtcdConnectCallback.CreateHandler);
builder.Services.AddSingleton<IEtcdGateway>(sp =>
    new EtcdGateway(sp.GetRequiredService<IHttpClientFactory>().CreateClient("etcd")));

// Серверный серт API: ключ /workers/api_tls/etcdnode > env; читается ДО Kestrel.
ManagedCertRead? managedCert = options.Api.Tls.AllowInsecureHttp
    ? null
    : await WorkerApiCertReader.ReadAsync(localEndpoints, "etcdnode", CancellationToken.None);
var apiTls = TlsEndpoints.ConfigureMtls(builder, options.Api.Tls, port: 8080, managedCert);
var apiCertThumbprint = apiTls.ServerCert is { } appliedCert
    ? Convert.ToHexString(SHA256.HashData(appliedCert.RawData)).ToLowerInvariant()
    : null;

// Единый лидер-клейм и координация: ClaimStore /etcd -> /etcd/leader,
// /etcd/instances/<id>, /etcd/api/<id>; PortAllocLock -> /etcd/locks/portalloc.
builder.Services.AddSingleton(sp => new ClaimStore(
    "/etcd", localEndpoints, sp.GetRequiredService<IEtcdGateway>(),
    sp.GetRequiredService<TimeProvider>(), options.Api.AdvertiseUrl, apiCertThumbprint,
    instanceId: options.NodeName));
builder.Services.AddSingleton(sp => new PortAllocLock(
    "/etcd", localEndpoints, sp.GetRequiredService<IEtcdGateway>(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ClaimStore>().InstanceId));
builder.Services.AddSingleton(sp => new EtcdWorkJournal(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints));
builder.Services.AddSingleton(sp => new EtcdPortAllocStore(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints));

// Метрики: один Meter EtcdNode; журнал /etcd/work -> OnJournalPhase("etcd", op, phase).
builder.Services.AddSingleton(sp =>
{
    var m = new WorkerMetricsInstrumentation(
        sp.GetRequiredService<System.Diagnostics.Metrics.Meter>(), sp.GetRequiredService<TimeProvider>());
    var journal = sp.GetRequiredService<EtcdWorkJournal>();
    journal.PhaseWritten += e => m.OnJournalPhase("etcd", e.Op, e.Phase);
    return m;
});
builder.Services.AddSingleton(sp => new EtcdApiMetrics(sp.GetRequiredService<System.Diagnostics.Metrics.Meter>()));
builder.Services.AddSingleton(sp => new PutEtcdConfigHandler(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints, sp.GetRequiredService<TimeProvider>()));

// Docker-транспорт полной конфигурации (Plain/Swarm) — у каждого агента.
builder.Services.AddSingleton(sp => new DockerEngineFactory(
    options.Docker.Tls, options.Docker.Ssh,
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<DockerEngineFactory>(),
    sp.GetRequiredService<ILoggerFactory>()));
builder.Services.AddSingleton<IEtcdNodeDriver>(sp =>
{
    var factory = sp.GetRequiredService<DockerEngineFactory>();
    return string.Equals(options.Docker.Mode, "Swarm", StringComparison.OrdinalIgnoreCase)
        ? new SwarmEtcdNodeDriver(options.Docker.SwarmManager!, factory, null)
        : new PlainEtcdNodeDriver(
            options.Docker.Hosts.Select(h => new HostEndpoint(h.Name, h.Endpoint)).ToList(), factory);
});
builder.Services.AddSingleton<IContainerSelfStop>(sp => sp.GetRequiredService<IEtcdNodeDriver>());
builder.Services.AddSingleton<IContainerShutdown, SupervisordShutdown>();
builder.Services.AddSingleton(sp => new RestartHandler(
    sp.GetRequiredService<IContainerShutdown>(), options.NodeName,
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<RestartHandler>()));

builder.Services.AddSingleton(new EtcdProvisioningOptions(
    options.Docker.Mode, options.Docker.Network, options.Docker.Images.EtcdNode, options.Docker.AdvertisedHost,
    options.Docker.PortRange.From, options.Docker.PortRange.To,
    options.Docker.Hosts.Length > 0 ? options.Docker.Hosts[0].Name : "local",
    options.Thresholds.NodeBootSec, options.Thresholds.NodeDeadSec, options.Thresholds.HealthIntervalSec,
    EtcdNodeEnv.RenderAgentEnv(options)));
builder.Services.AddSingleton(sp => new EtcdNodeProvisioner(
    sp.GetRequiredService<IEtcdNodeDriver>(), sp.GetRequiredService<IEtcdGateway>(),
    options.Thresholds.NodeBootSec, sp.GetRequiredService<ILoopProgress>()));
builder.Services.AddSingleton(sp => new MembershipProcess(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<EtcdWorkJournal>(), sp.GetRequiredService<IEtcdNodeDriver>(),
    sp.GetRequiredService<EtcdPortAllocStore>(), sp.GetRequiredService<EtcdNodeProvisioner>(),
    sp.GetRequiredService<ClaimStore>(), sp.GetRequiredService<EtcdProvisioningOptions>(),
    sp.GetRequiredService<PortAllocLock>()));
builder.Services.AddSingleton(sp => new NodeSupervisor(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<EtcdWorkJournal>(), sp.GetRequiredService<IEtcdNodeDriver>(),
    sp.GetRequiredService<EtcdNodeProvisioner>(), sp.GetRequiredService<EtcdPortAllocStore>(),
    sp.GetRequiredService<ClaimStore>(), sp.GetRequiredService<EtcdProvisioningOptions>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(sp => new SeedLifecycleProcess(
    sp.GetRequiredService<IEtcdGateway>(), sp.GetRequiredService<IContainerSelfStop>(), options.NodeName,
    progress: sp.GetRequiredService<ILoopProgress>()));
// Наблюдаемость и watchdog циклов (канон arch/etcdnode/08-operability.md §1/§4).
builder.Services.AddSingleton<ServiceProbes>();
builder.Services.AddSingleton<EtcdNodeHealth>();
builder.Services.AddSingleton<HealthCheckAbstract<KeepaliveLoop>>(sp => new(sp.GetRequiredService<KeepaliveLoop>()));
builder.Services.AddSingleton<HealthCheckAbstract<ReconcileLoop>>(sp => new(sp.GetRequiredService<ReconcileLoop>()));
builder.Services.AddHealthChecks()
    .AddCheck<EtcdNodeHealth>("etcdnode", tags: ["ready"])
    .AddCheck<HealthCheckAbstract<KeepaliveLoop>>("keepalive-loop")
    .AddCheck<HealthCheckAbstract<ReconcileLoop>>("reconcile-loop");
builder.Services.AddSingleton<KeepaliveLoop>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<KeepaliveLoop>());
builder.Services.AddSingleton<ReconcileLoop>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ReconcileLoop>());
builder.Services.AddHostedService<SnapshotLoop>();
builder.Services.AddSingleton<EtcdNodeLoopsVitality>();
builder.Services.AddSingleton<ILoopsVitality>(sp => sp.GetRequiredService<EtcdNodeLoopsVitality>());
var loopsWatchdog = options.Loops.Watchdog; // WatchdogOptions уже собран из env
builder.Services.AddLoopWatchdog(
    loopsWatchdog,
    (sp, loop) => sp.GetRequiredService<WorkerMetricsInstrumentation>().WatchdogRestart(loop));
if (loopsWatchdog.Enabled)
    WatchdogConfigGuard.EnsureFastLoopsBelowStaleThreshold(
        options.Loops.ScanIntervalSec, options.Loops.KeepaliveSec, loopsWatchdog);

var app = builder.Build();
if (options.Api.Tls.AllowInsecureHttp)
    app.Logger.LogWarning("EtcdNode:Api:Tls:AllowInsecureHttp=true — HTTP without TLS (WAF tests ONLY)");
if (apiTls.Source is { } certSource)
    app.Logger.LogInformation("EtcdNode:Api:Tls: API server certificate — source {Source}", certSource);
if (apiTls.Warning is { } certWarning)
    app.Logger.LogWarning("EtcdNode:Api:Tls: {Warning}", certWarning);
app.UseMiddleware<DataCluster.Shared.Tls.ClientCertAuthMiddleware>();
app.MapAppMetrics();
app.MapHealthChecks("/healthz");
app.MapWorkerApi();

await app.RunAsync();

public partial class Program;
