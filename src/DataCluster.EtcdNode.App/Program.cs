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
using DataCluster.EtcdNode.Core.Services;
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
// Порядок старта (arch/etcdnode/01-agent.md §4): локальный etcd → (seed)
// member check + bootstrap-запись → чтение конфигурации /settings/** (env-
// фоллбек) → валидация → серт API → API → циклы → поллер настроек. Ошибка
// любого шага — fail-fast (supervisord перезапускает агента).
string[] localEndpoints = [EtcdDomainKeys.LocalEndpoint];

// Шлюз к своему etcd — до конфигурации: managed/external читают /settings/**,
// seed делает member check/bootstrap.
var settingsHttp = new HttpClient(EtcdConnectCallback.CreateHandler())
    { Timeout = TimeSpan.FromSeconds(7.5) };
IEtcdGateway bootstrapGateway = new EtcdGateway(settingsHttp);

var options = await EtcdNodeEnv.LoadAsync(
    bootstrapGateway, EtcdDomainKeys.LocalEndpoint,
    s3CaPemPath: null, ct: CancellationToken.None);

// S3 CA: env или ключ /settings/etcdnode/s3/caPem — файл для TlsMaterial
// (fail-fast битого PEM до старта).
string? s3CaPemPath = null;
if (!string.IsNullOrWhiteSpace(options.S3CaPem))
{
    s3CaPemPath = Path.Combine(Path.GetTempPath(), "etcdnode-s3-ca.pem");
    File.WriteAllText(s3CaPemPath, options.S3CaPem);
    DataCluster.Shared.Tls.TlsMaterial.LoadPem(options.S3CaPem);
    options.S3CaPemPath = s3CaPemPath;
}

// Seed: bootstrap-запись ОТСУТСТВУЮЩИХ ключей конфигурации до всего
// остального (arch/etcdnode/processes/d-seed-lifecycle.md §0). Конфигурация
// seed'а — только env; гонка двух seed'ов закрыта member check + txn-гардами.
if (options.Role == EtcdNodeRole.Seed)
{
    using var bootstrapLoggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(b => b.AddConsole());
    var bootstrapLogger = bootstrapLoggerFactory.CreateLogger("EtcdNode.Seed");
    var seedNodes = EtcdNodeEnv.ParseSeedNodes(Environment.GetEnvironmentVariable);
    var seedSettings = EtcdNodeEnv.BuildSeedSettings(options, seedNodes, bootstrapLogger);
    var seedCertJson = EtcdNodeEnv.BuildApiCertJson(
        options, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    var bootstrap = new SeedBootstrapProcess(
        bootstrapGateway, EtcdDomainKeys.LocalEndpoint,
        seedSettings, seedCertJson, seedNodes,
        DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        selfStop: SeedSelfStop(options),
        nodeName: options.NodeName);
    var bootResult = await bootstrap.ExecuteAsync(CancellationToken.None);
    if (!bootResult.IsSuccess)
        throw new ApplicationException($"seed bootstrap failed: {bootResult.Error?.Message}");
    Console.WriteLine(
        bootResult.Value.Outcome == SeedBootstrapOutcome.Written
            ? $"seed bootstrap: wrote {bootResult.Value.WrittenKeys} settings keys"
            : "seed bootstrap: other members present — nothing written (graceful stop requested)");
}

// Self-stop для GRACEFUL_STOP bootstrap'а (docker-транспорт из env seed'а).
static IContainerSelfStop? SeedSelfStop(EtcdNodeOptions seedOptions)
{
    try
    {
        var loggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(b => b.AddConsole());
        var factory = new DockerEngineFactory(
            seedOptions.Docker.Tls, seedOptions.Docker.Ssh,
            loggerFactory.CreateLogger<DockerEngineFactory>(), loggerFactory);
        return string.Equals(seedOptions.Docker.Mode, "Swarm", StringComparison.OrdinalIgnoreCase)
            ? new SwarmEtcdNodeDriver(seedOptions.Docker.SwarmManager!, factory, null)
            : new PlainEtcdNodeDriver(
                seedOptions.Docker.Hosts.Select(h => new HostEndpoint(h.Name, h.Endpoint)).ToList(), factory);
    }
    catch
    {
        // Драйвер self-stop недоступен (нет docker-доступа) — bootstrap
        // продолжает без останова: решение о выводе остаётся за SeedLifecycle.
        return null;
    }
}

var builder = WebApplication.CreateBuilder(args);
var optionsProvider = new EtcdNodeOptionsProvider(options);
builder.Services.AddSingleton(optionsProvider);
builder.Services.AddSingleton(options); // идентичность/advertise (статичны) + DI-совместимость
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
// /etcd/instances/<id>, /etcd/api/<id>.
builder.Services.AddSingleton(sp => new ClaimStore(
    "/etcd", localEndpoints, sp.GetRequiredService<IEtcdGateway>(),
    sp.GetRequiredService<TimeProvider>(), options.Api.AdvertiseUrl, apiCertThumbprint,
    instanceId: options.NodeName));
builder.Services.AddSingleton(sp => new EtcdWorkJournal(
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

// Docker-транспорт из снапшота настроек (arch/etcdnode/01-agent.md §3):
// live-изменение /settings/docker применяется при следующей операции
// транспортировки (пересборка драйвера), текущая — на прежних настройках.
builder.Services.AddSingleton<IEtcdNodeDriver>(sp =>
{
    var provider = sp.GetRequiredService<EtcdNodeOptionsProvider>();
    var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
    return new SettingsAwareEtcdNodeDriver(
        provider,
        docker =>
        {
            var factory = new DockerEngineFactory(
                docker.Tls, docker.Ssh,
                loggerFactory.CreateLogger<DockerEngineFactory>(), loggerFactory);
            return string.Equals(docker.Mode, "Swarm", StringComparison.OrdinalIgnoreCase)
                ? new SwarmEtcdNodeDriver(docker.SwarmManager!, factory, null)
                : new PlainEtcdNodeDriver(
                    docker.Hosts.Select(h => new HostEndpoint(h.Name, h.Endpoint)).ToList(), factory);
        },
        loggerFactory.CreateLogger<SettingsAwareEtcdNodeDriver>());
});
// Docker-транспорт e-services: читает снапшот на КАЖДУЮ операцию; движок
// пересобирается при изменении DockerOptions (arch/etcdnode/processes/e-services.md §1).
builder.Services.AddSingleton<IManagedServiceDocker>(sp =>
{
    var provider = sp.GetRequiredService<EtcdNodeOptionsProvider>();
    var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
    return new SettingsAwareServiceDocker(
        provider,
        docker =>
        {
            var factory = new DockerEngineFactory(
                docker.Tls, docker.Ssh,
                loggerFactory.CreateLogger<DockerEngineFactory>(), loggerFactory);
            var host = docker.Hosts.First();
            return new ManagedServiceDockerAdapter((DockerEngine)factory.Create(host.Endpoint, host.Name));
        },
        loggerFactory.CreateLogger<SettingsAwareServiceDocker>());
});

// f-api-tls и e-services — фазы того же лидерского тика (arch/etcdnode/08-operability.md §1).
builder.Services.AddSingleton(sp => new ApiTlsProcess(
    sp.GetRequiredService<IEtcdGateway>(),
    localEndpoints,
    () => sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Services,
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<ApiTlsProcess>()));
builder.Services.AddSingleton(sp => new ManagedServiceProcess(
    sp.GetRequiredService<IManagedServiceDocker>(),
    () => sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Services,
    () => sp.GetRequiredService<EtcdProvisioningOptions>().Network,
    () => sp.GetRequiredService<EtcdProvisioningOptions>().Mode,
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<ManagedServiceProcess>()));
builder.Services.AddSingleton<IContainerSelfStop>(sp => sp.GetRequiredService<IEtcdNodeDriver>());

builder.Services.AddSingleton<IContainerShutdown, SupervisordShutdown>();
builder.Services.AddSingleton(sp => new RestartHandler(
    sp.GetRequiredService<IContainerShutdown>(), options.NodeName,
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<RestartHandler>()));

builder.Services.AddSingleton(new EtcdProvisioningOptions(
    options.Docker.Mode, options.Docker.Network, options.Docker.Images.EtcdNode,
    options.Docker.Hosts.Length > 0 ? options.Docker.Hosts[0].Name : "local",
    options.Thresholds.NodeBootSec, options.Thresholds.NodeDeadSec, options.Thresholds.HealthIntervalSec,
    EtcdNodeEnv.RenderAgentEnv(options)));
builder.Services.AddSingleton(sp => new EtcdNodeProvisioner(
    sp.GetRequiredService<IEtcdNodeDriver>(), sp.GetRequiredService<IEtcdGateway>(),
    sp.GetRequiredService<EtcdProvisioningOptions>(), sp.GetRequiredService<ILoopProgress>()));
builder.Services.AddSingleton(sp => new MembershipProcess(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<EtcdWorkJournal>(), sp.GetRequiredService<IEtcdNodeDriver>(),
    sp.GetRequiredService<EtcdNodeProvisioner>(),
    sp.GetRequiredService<ClaimStore>(), sp.GetRequiredService<EtcdProvisioningOptions>()));
builder.Services.AddSingleton(sp => new NodeSupervisor(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<EtcdWorkJournal>(), sp.GetRequiredService<IEtcdNodeDriver>(),
    sp.GetRequiredService<EtcdNodeProvisioner>(),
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
// Поллер /settings/** (arch/etcdnode/01-agent.md §3): live-применение
// порогов/циклов/слепков — со следующего тика циклов.
builder.Services.AddSingleton(sp => new EtcdNodeSettingsApplier(
    sp.GetRequiredService<EtcdNodeOptionsProvider>(),
    sp.GetRequiredService<EtcdProvisioningOptions>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<EtcdNodeSettingsApplier>()));
builder.Services.AddHostedService<SettingsPollerHost>();
var loopsWatchdog = options.Loops.Watchdog; // WatchdogOptions уже собран (env/etcd)
builder.Services.AddLoopWatchdog(
    loopsWatchdog,
    (sp, loop) => sp.GetRequiredService<WorkerMetricsInstrumentation>().WatchdogRestart(loop),
    optionsProvider: () =>
    {
        // Live-обновление: watchdog перечитывает опции из снапшота настроек
        // на каждом цикле проверки; невалидный набор до watchdog не доходит
        // (отвергается снапшотом), гард — защита в глубину.
        var current = optionsProvider.Current;
        if (current.Loops.Watchdog.Enabled && !EtcdNodeStartupChecks.WatchdogGuard(current))
            return loopsWatchdog; // прежний набор жив (канон live-применения)
        return current.Loops.Watchdog;
    });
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
