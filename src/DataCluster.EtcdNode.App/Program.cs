using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.App.HealthChecks;
using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.App.Workers;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.Core.Api;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core.Docker;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Core.HealthChecks;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;
using DataCluster.Shared.Metrics;
using DataCluster.Shared.Metrics.Worker;
using Microsoft.Extensions.Hosting;

// Единый агент EtcdNode (arch/etcdnode/01-agent.md): один процесс на каждом
// контейнере etcdNode (managed/seed/external): mTLS API :8080, ClaimStore /etcd
// на localhost:2379, KeepaliveLoop + ReconcileLoop + SnapshotLoop под одним
// лидер-клеймом /etcd/leader.
// Порядок старта (arch/etcdnode/01-agent.md §4): локальный etcd → API на
// временном env-серте (managed: только POST /api/etcd/password, 403-гейт,
// arch/etcdnode/07-api.md §1, §3) либо на серте узла
// /workers/api_tls/servers/etcdnode/<ETCDNODE_NODE_NAME> из локального etcd /
// общего ключа (seed/external) → проба auth → (seed) пароль/бутстрап;
// (managed/external) пароль от лидера → (managed) promote, ожидание полной
// готовности локального etcd, аутентифицированное чтение постоянного серта
// узла, подстановка для новых соединений и забывание env-серта →
// перечитывание /settings/** аутентифицированным gateway → циклы.
// Для managed/external начальные опции — env-фоллбек: auth-ошибка чтения
// /settings/** без кредов не роняет агент (пароль приходит в API после старта).
// Ошибка настоящего шага — fail-fast (supervisord перезапускает агента).
string[] localEndpoints = [EtcdDomainKeys.LocalEndpoint];

// Шлюз к своему etcd БЕЗ кредов — до конфигурации: AUTH_PROBE/re-probe
// (EtcdAuthProcess, ответ 8.2) и первичное чтение /settings/** (managed/
// external; auth-ошибка до получения пароля → env-фоллбек, см. Options.cs).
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

// Seed bootstrap (member check + запись ОТСУТСТВУЮЩИХ ключей) БОЛЬШЕ НЕ
// синхронный здесь шаг: его ведёт EtcdAuthProcess (g §2 BOOTSTRAP_AUTH /
// BOOTSTRAP_WRITE) через делегаты SeedBootstrapProcess.CheckMembersAsync /
// WriteMissingAsync — ПОСЛЕ поднятия API (задача 6). Синхронный вызов и старая
// обёртка фаз удалены; Self-stop (SeedSelfStop ниже) передаётся процессу.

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
// Общий стор кредов (задача 3): gateway С кредами — после auth все etcd-вызовы
// несут токен; тот же стор — у EtcdAuthProcess и PasswordHandler (одна инстанция
// на процесс). До auth стор пуст → gateway работает как прежде (без токена).
builder.Services.AddHttpClient("etcd", c => c.Timeout = TimeSpan.FromSeconds(7.5))
    .ConfigurePrimaryHttpMessageHandler(EtcdConnectCallback.CreateHandler);
var credentials = new EtcdCredentialStore();
builder.Services.AddSingleton(credentials);
builder.Services.AddSingleton<IEtcdGateway>(sp =>
    new EtcdGateway(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient("etcd"),
        sp.GetRequiredService<EtcdCredentialStore>()));

// Серверный серт API: источник по роли (arch/etcdnode/07-api.md §3); читается ДО Kestrel.
// Managed — временный env-серт с 403-гейтом только для POST /api/etcd/password;
// постоянный серт узла читается из локального etcd ПОСЛЕ пароля, promote и
// полной готовности etcd (авторизованно, тем же EtcdCredentialStore), без
// фоллбэка на общий серт /workers/api_tls/etcdnode.
// seed/external — общий ключ /workers/api_tls/etcdnode > env (без изменений).
ManagedCertRead? managedCert = options.Api.Tls.AllowInsecureHttp
    ? null
    : options.Role == EtcdNodeRole.Managed
        ? null
        : await WorkerApiCertReader.ReadAsync(localEndpoints, "etcdnode", CancellationToken.None);
var apiTls = TlsEndpoints.ConfigureMtls(builder, options.Api.Tls, port: 8080, managedCert, role: options.Role);
static string? CertThumbprint(X509Certificate2? cert)
    => cert is null ? null : Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();

// Для managed отпечаток в ClaimStore → /etcd/api/<id> берётся из
// apiTls.ActiveServerCert ПОСЛЕ подстановки постоянного серта; до этого
// ClaimStore и циклы не создаются (доступность ноды не декларируется).
var managedCertReady = options.Role == EtcdNodeRole.Managed
    && !options.Api.Tls.AllowInsecureHttp
    && apiTls.TempCertGateActive
    ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
    : null;
var apiCertThumbprint = managedCertReady is null ? CertThumbprint(apiTls.ServerCert) : (string?)null;

// --- Задача 6: auth-контур старта (g §1) ---
// Гейт «auth завершён»: циклы/поллер ждут его перед первым тиком; /healthz открыт.
builder.Services.AddSingleton<EtcdAuthGate>();
// EtcdAuthProcess: bootstrap seed'а ведёт автомат через делегаты
// SeedBootstrapProcess (checkMembers/writeMissing); для managed/external делегатов
// нет (процесс ждёт пароль от лидера). probeGateway — БЕЗ кредов (AUTH_PROBE /
// re-probe — ответ 8.2: проба без кредов даже при заполненном сторе). onTrustSwitch
// — swap слота доверия на CA контура после бутстрапа.
builder.Services.AddSingleton(sp =>
{
    var gateway = sp.GetRequiredService<IEtcdGateway>(); // с кредами (стор)
    var store = sp.GetRequiredService<EtcdCredentialStore>();
    var trustSlot = sp.GetRequiredService<ApiTrustSlot>();
    var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger<EtcdAuthProcess>();
    var isSeed = options.Role == EtcdNodeRole.Seed;

    SeedBootstrapProcess? seedBootstrap = null;
    if (isSeed)
    {
        var seedLogger = sp.GetRequiredService<ILoggerFactory>().CreateLogger<SeedBootstrapProcess>();
        var seedNodes = EtcdNodeEnv.ParseSeedNodes(Environment.GetEnvironmentVariable);
        var seedSettings = EtcdNodeEnv.BuildSeedSettings(options, seedNodes, seedLogger);
        var seedCertJson = EtcdNodeEnv.BuildApiCertJson(
            options, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        seedBootstrap = new SeedBootstrapProcess(
            gateway, EtcdDomainKeys.LocalEndpoint, seedSettings, seedCertJson, seedNodes,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            caMaterial: options.Api.Tls.ClientCaPem is { Length: > 0 } seedCaPem
                && options.Api.Tls.ClientCaKeyPem is { Length: > 0 } seedCaKey
                    ? new ApiTlsCaMaterial(seedCaPem, seedCaKey)
                    : null,
            logger: seedLogger);
    }

    return new EtcdAuthProcess(
        gateway, EtcdDomainKeys.LocalEndpoint, isSeed, store,
        // Такт автомата — Loops.ScanIntervalSec (существующий бюджет; новых
        // таймеров нет): читается из актуального снапшота настроек на каждом
        // ожидании (env-фоллбек до auth, /settings/** после reload).
        tickInterval: () => TimeSpan.FromSeconds(Math.Max(1, optionsProvider.Current.Loops.ScanIntervalSec)),
        checkMembers: seedBootstrap is null ? null : seedBootstrap.CheckMembersAsync,
        writeMissing: seedBootstrap is null ? null : seedBootstrap.WriteMissingAsync,
        onTrustSwitch: () =>
        {
            if (apiTls.ClientCa is { } contourCa)
                trustSlot.SwapToContourCa(contourCa);
        },
        selfStop: isSeed ? SeedSelfStop(options) : null,
        nodeName: options.NodeName,
        probeGateway: bootstrapGateway, // БЕЗ кредов — AUTH_PROBE (8.2)
        logger: logger);
});

// POST /api/etcd/password → стор + swap доверия + OfferPassword (задачи 3/6).
// Обработчик сам атомарно устанавливает пароль в стор (Set); делегат лишь
// будит процесс (OfferPassword возвращает результат Set, сигнал — только после
// успешной установки).
builder.Services.AddSingleton(sp => new PasswordHandler(
    sp.GetRequiredService<EtcdCredentialStore>(),
    sp.GetRequiredService<ApiTrustSlot>(),
    password => sp.GetRequiredService<EtcdAuthProcess>().OfferPassword(password),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<PasswordHandler>()));

// Единый лидер-клейм и координация: ClaimStore /etcd -> /etcd/leader,
// /etcd/instances/<id>, /etcd/api/<id>.
builder.Services.AddSingleton(sp => new ClaimStore(
    "/etcd", localEndpoints, sp.GetRequiredService<IEtcdGateway>(),
    sp.GetRequiredService<TimeProvider>(), options.Api.AdvertiseUrl,
    apiCertThumbprint,
    instanceId: options.NodeName));
// Гейт лидерства (08-operability.md §1): etcdNode-лидер только на ноде, где
// локальный etcd — лидер etcd-кластера (клейм /etcd/leader).
builder.Services.AddSingleton(sp => new EtcdLeaderGate(
    sp.GetRequiredService<IEtcdGateway>(),
    sp.GetRequiredService<ClaimStore>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<EtcdLeaderGate>()));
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
builder.Services.AddSingleton(sp => new DiscoveryHandler(
    sp.GetRequiredService<IEtcdGateway>()));
builder.Services.AddSingleton(AdminPanelKeyPolicy.AllowAll);
builder.Services.AddSingleton(sp => new AdminPanelKeysHandler(
    sp.GetRequiredService<IEtcdGateway>(), sp.GetRequiredService<AdminPanelKeyPolicy>()));
builder.Services.AddSingleton(sp => new AdminPanelClusterHandler(
    sp.GetRequiredService<IEtcdGateway>()));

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
// Процесс K (arch/etcdnode/processes/k-worker-server-cert.md §1–§3):
// перечисление атрибутированных контейнеров по docker-факту, выпуск/проверка
// серверных сертов и панельный обработчик под /etcd/leader.
builder.Services.AddSingleton(sp =>
{
    var provider = sp.GetRequiredService<EtcdNodeOptionsProvider>();
    var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
    var docker = provider.Current.Docker;
    var factory = new DockerEngineFactory(
        docker.Tls, docker.Ssh,
        loggerFactory.CreateLogger<DockerEngineFactory>(), loggerFactory);
    var host = docker.Hosts.First();
    return new WorkerContainerLister(
        (DockerEngine)factory.Create(host.Endpoint, host.Name),
        docker.Network,
        loggerFactory.CreateLogger<WorkerContainerLister>());
});
builder.Services.AddSingleton(sp => new WorkerServerCertIssuer(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<WorkerContainerLister>().ListByTypeAsync,
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerServerCertIssuer>()));
builder.Services.AddSingleton(sp => new WorkerServerCertHandler(
    sp.GetRequiredService<WorkerServerCertIssuer>(),
    () => sp.GetRequiredService<ClaimStore>().IsLeader,
    // Для type=etcdnode серт на тип не выпускается: POST/GET .../workers/etcdnode/server-cert
    // возвращают 404 от маршрутизации без проверки /etcd/leader, серты managed-узлов
    // выпускает только процесс L (arch/etcdnode/07-api.md §2, processes/enums.md §13).
    ["s3worker"]));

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
    sp.GetRequiredService<IEtcdGateway>(),
    localEndpoints,
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<ManagedServiceProcess>(),
    () => sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.InstallationId));
// Процесс J и чтение отметок панели (arch/etcdnode/processes/j-worker-coordination.md §1):
// синглтоны на процесс агента, один стор на запись и выдачу без кэша.
builder.Services.AddSingleton<WorkerCoordinationStore>();
builder.Services.AddSingleton(sp => new WorkerCoordinationProcess(
    sp.GetRequiredService<IEtcdGateway>(),
    sp.GetRequiredService<WorkerCoordinationStore>(),
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerCoordinationProcess>()));
builder.Services.AddSingleton(sp => new AdminPanelWorkersHandler(
    sp.GetRequiredService<WorkerCoordinationStore>(),
    sp.GetRequiredService<EtcdNodeOptionsProvider>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<WorkerReconcileBudget>();
builder.Services.AddSingleton(sp => new EtcdNodeWorkerImplementer(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<IManagedServiceDocker>(),
    sp.GetRequiredService<MembershipProcess>(),
    sp.GetRequiredService<WorkerReconcileBudget>(),
    sp.GetRequiredService<WorkerCoordinationStore>(),
    () => (sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Workers.ActiveSec,
        sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Workers.UnreachableSec),
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<EtcdNodeWorkerImplementer>()));
// Процесс I (arch/etcdnode/processes/i-worker-reconcile.md §1–§3): один DockerEngine
// на все три интерфейса инспекции и имплементер s3worker с тегом по M §1.
builder.Services.AddSingleton(sp =>
{
    var provider = sp.GetRequiredService<EtcdNodeOptionsProvider>();
    var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
    var docker = provider.Current.Docker;
    var factory = new DockerEngineFactory(
        docker.Tls, docker.Ssh,
        loggerFactory.CreateLogger<DockerEngineFactory>(), loggerFactory);
    var host = docker.Hosts.First();
    return (DockerEngine)factory.Create(host.Endpoint, host.Name);
});
builder.Services.AddSingleton<IDockerEngine>(sp => sp.GetRequiredService<DockerEngine>());
builder.Services.AddSingleton<IDockerVolumeInspector>(sp => sp.GetRequiredService<DockerEngine>());
builder.Services.AddSingleton<IDockerImageInspector>(sp => sp.GetRequiredService<DockerEngine>());
builder.Services.AddSingleton(sp => new S3WorkerImplementer(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<IDockerEngine>(), sp.GetRequiredService<IDockerVolumeInspector>(),
    sp.GetRequiredService<IDockerImageInspector>(),
    sp.GetRequiredService<WorkerReconcileBudget>(), sp.GetRequiredService<WorkerCoordinationStore>(),
    () => (sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Workers.ActiveSec,
        sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Workers.UnreachableSec),
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<S3WorkerImplementer>(),
    image: S3WorkerSpecBuilder.ResolveImage(BranchImageName.Tag)));
builder.Services.AddSingleton<IReadOnlyDictionary<string, IWorkerImplementer>>(sp =>
    new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
    {
        ["etcdnode"] = sp.GetRequiredService<EtcdNodeWorkerImplementer>(),
        ["s3worker"] = sp.GetRequiredService<S3WorkerImplementer>()
    });
builder.Services.AddSingleton(sp => new WorkerReconcileProcess(
    sp.GetRequiredService<IReadOnlyDictionary<string, IWorkerImplementer>>(),
    sp.GetRequiredService<WorkerReconcileBudget>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerReconcileProcess>()));
builder.Services.AddSingleton<S3WorkerSettingsStore>();
builder.Services.AddSingleton<S3WorkerSettingsHandler>();
builder.Services.AddSingleton<S3WorkerHeartbeatHandler>(sp => new S3WorkerHeartbeatHandler(
    sp.GetRequiredService<WorkerCoordinationStore>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<S3WorkerServerCertHandler>(sp => new S3WorkerServerCertHandler(
    sp.GetRequiredService<WorkerServerCertIssuer>()));
builder.Services.AddSingleton(sp => new WorkerCountHandler(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<PutEtcdConfigHandler>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<IContainerSelfStop>(sp => sp.GetRequiredService<IEtcdNodeDriver>());
builder.Services.AddSingleton(sp => new NodeStopProcess(
    sp.GetRequiredService<IContainerSelfStop>(),
    options.NodeName,
    tickInterval: () => TimeSpan.FromSeconds(Math.Max(1, optionsProvider.Current.Loops.ScanIntervalSec)),
    logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<NodeStopProcess>()));

builder.Services.AddSingleton(new EtcdProvisioningOptions(
    options.Docker.Mode, options.Docker.Network, options.Docker.Images.EtcdNode,
    options.Docker.Hosts.Length > 0 ? options.Docker.Hosts[0].Name : "local",
    options.Thresholds.NodeBootSec, options.Thresholds.NodeDeadSec, options.Thresholds.HealthIntervalSec,
    EtcdNodeEnv.RenderAgentEnv(options),
    // API TLS-материал (задача 7): инжект в env managed-узла + клиентский серт/доверие
    // для исходящих вызовов (EtcdNodeNeighborClient); из EtcdNodeOptions.Api.Tls.
    new ApiTlsMaterial(
        options.Api.Tls.ServerCertPem, options.Api.Tls.ServerKeyPem,
        options.Api.Tls.ClientCaPem, options.Api.Tls.ClientCertPem, options.Api.Tls.ClientKeyPem)));
builder.Services.AddSingleton(sp => new EtcdNodeProvisioner(
    sp.GetRequiredService<IEtcdNodeDriver>(), sp.GetRequiredService<IEtcdGateway>(),
    sp.GetRequiredService<EtcdProvisioningOptions>(), sp.GetRequiredService<ILoopProgress>()));
// EtcdNodeNeighborClient (задачи 7/8): mTLS-клиент доставки пароля членам
// (клиентский серт etcdnode + доверие CA контура); серт — из env на старте
// (options.Api.Tls); live-обновление клиентского серта — позднейшее уточнение.
builder.Services.AddSingleton(sp => new EtcdNodeNeighborClient(
    new ApiTlsMaterial(
        options.Api.Tls.ServerCertPem, options.Api.Tls.ServerKeyPem,
        options.Api.Tls.ClientCaPem, options.Api.Tls.ClientCertPem,
        options.Api.Tls.ClientKeyPem)));
// Доставка пароля лидером членам (задача 8, g §3): интерфейс — для тест-двойка
// риг (задача 9).
builder.Services.AddSingleton<IEtcdNodePasswordDelivery>(sp => new PasswordDeliveryProcess(
    sp.GetRequiredService<IEtcdGateway>(), EtcdDomainKeys.LocalEndpoint,
    sp.GetRequiredService<EtcdNodeNeighborClient>(),
    sp.GetRequiredService<EtcdCredentialStore>(),
    sp.GetRequiredService<EtcdProvisioningOptions>(),
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILoopProgress>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<PasswordDeliveryProcess>()));
builder.Services.AddSingleton(sp => new MembershipProcess(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<EtcdWorkJournal>(), sp.GetRequiredService<IEtcdNodeDriver>(),
    sp.GetRequiredService<EtcdNodeProvisioner>(),
    sp.GetRequiredService<ClaimStore>(), sp.GetRequiredService<EtcdProvisioningOptions>(),
    sp.GetRequiredService<IEtcdNodePasswordDelivery>(),
    sp.GetRequiredService<ILoopProgress>(),
    sp.GetRequiredService<ApiTlsProcess>()));
// Процесс L (ротация сертов managed-узлов etcdnode) — фаза cert-rotation после
// операций состава/надзора и выравнивания I, тот же WorkerReconcileBudget.
builder.Services.AddSingleton(sp => new NodeCertRotationProcess(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<EtcdProvisioningOptions>(),
    sp.GetRequiredService<IEtcdNodeDriver>(),
    sp.GetRequiredService<EtcdNodeNeighborClient>(),
    sp.GetRequiredService<MembershipProcess>(),
    sp.GetRequiredService<EtcdWorkJournal>(),
    sp.GetRequiredService<WorkerReconcileBudget>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<NodeCertRotationProcess>()));
builder.Services.AddSingleton(sp => new NodeSupervisor(
    sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
    sp.GetRequiredService<EtcdWorkJournal>(), sp.GetRequiredService<IEtcdNodeDriver>(),
    sp.GetRequiredService<ClaimStore>(), sp.GetRequiredService<EtcdProvisioningOptions>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(sp => new SeedLifecycleProcess(
    sp.GetRequiredService<IEtcdGateway>(), sp.GetRequiredService<IContainerSelfStop>(), options.NodeName,
    progress: sp.GetRequiredService<ILoopProgress>(),
    installationIdProvider: () => sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.InstallationId));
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
builder.Services.AddSingleton<ReconcileLoop>();
builder.Services.AddSingleton<SnapshotLoop>();
if (managedCertReady is null)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<KeepaliveLoop>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ReconcileLoop>());
    builder.Services.AddHostedService<SnapshotLoop>();
}
else
{
    AddManagedDeferredLoops(builder.Services, managedCertReady.Task);
}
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
app.UseMiddleware<EtcdNodeApiAuthMiddleware>();
app.MapAppMetrics();
app.MapHealthChecks("/healthz");
app.MapWorkerApi();

// Порядок старта (задача 6, g §1): сначала В ФОНЕ запускаются NodeStopProcess и
// EtcdAuthProcess.RunAsync, затем await app.StartAsync() поднимает Kestrel
// (API + /healthz; для managed это безопасно — пароль приходит после подъёма
// Kestrel). По завершении auth-процесса — best-effort перезагрузка конфигурации
// managed/external (аутентифицированный gateway; отказ/невалид — прежний снапшот
// жив, паттерн SettingsPollerHost), затем EtcdAuthGate.Open() (циклы/поллер
// стартуют). Ошибки auth-процесса не роняют хост (повтор на тике автомата g).
_ = Task.Run(async () =>
{
    try
    {
        await app.Services.GetRequiredService<NodeStopProcess>()
            .RunAsync(app.Lifetime.ApplicationStopping);
    }
    catch (OperationCanceledException)
    {
        // штатная остановка хоста
    }
});

_ = Task.Run(async () =>
{
    var authCt = app.Lifetime.ApplicationStopping;
    try
    {
        await app.Services.GetRequiredService<EtcdAuthProcess>().RunAsync(authCt);

        // Managed: пароль подтверждён и promote прошёл (EtcdAuthProcess завершился
        // в ETCD_AUTHENTICATED — локальный etcd отвечает по KV с кредами). Ждём
        // полной готовности локального etcd и аутентифицированно читаем постоянный
        // серт /workers/api_tls/servers/etcdnode/<options.NodeName>; подстановка
        // для новых соединений снимает 403-гейт и забывает env-серт.
        if (managedCertReady is not null)
        {
            var activated = false;
            while (!authCt.IsCancellationRequested)
            {
                var cert = await WorkerApiCertReader.ReadNodeServerCertAsync(
                    localEndpoints, options.NodeName, credentials, authCt);
                if (cert.Status == ManagedCertStatus.Found)
                {
                    apiTls.ActivateNodeCertificate(cert);
                    app.Logger.LogInformation(
                        "EtcdNode:Api:Tls: API server certificate — source {Source}", apiTls.ActiveCertSource);
                    app.Services.GetRequiredService<ClaimStore>()
                        .SetCertThumbprint(CertThumbprint(apiTls.ActiveServerCert));
                    managedCertReady.TrySetResult();
                    activated = true;
                    break;
                }

                if (cert.Status is ManagedCertStatus.Missing or ManagedCertStatus.Broken)
                {
                    app.Logger.LogError(
                        "EtcdNode:Api:Tls: managed node server cert fail-fast without fallback: "
                        + "status {Status}, key {Key}, error {Error}", cert.Status, cert.Key, cert.Error);
                    app.Lifetime.StopApplication();
                    return;
                }

                // Unreachable: локальный etcd ещё не полностью готов после promote — ждём.
                await Task.Delay(1000, authCt);
            }

            if (!activated)
                return; // остановка хоста до подстановки серта — гейт не открываем
        }
    }
    catch (OperationCanceledException)
    {
        return; // остановка хоста во время бутстрапа — гейт не открываем
    }

    // (a) managed/external: перечитать конфигурацию аутентифицированным gateway
    // (LoadAsync валидирует набор — инварианты внутри); best-effort (сбой → лог).
    if (options.Role != EtcdNodeRole.Seed)
    {
        try
        {
            var reloaded = await EtcdNodeEnv.LoadAsync(
                app.Services.GetRequiredService<IEtcdGateway>(),
                EtcdDomainKeys.LocalEndpoint, s3CaPemPath: s3CaPemPath, ct: authCt);
            // Публикация перечитанного набора: снапшот провайдера + провижининг
            // (Docker-топология managed-узла приходит только из /settings/**) +
            // S3 CA — та же публикация, что и у live-апплайера настроек.
            app.Services.GetRequiredService<EtcdNodeSettingsApplier>().ApplyReloaded(reloaded);
            app.Logger.LogInformation("EtcdNode: конфигурация перечитана после auth");
        }
        catch (Exception ex)
        {
            app.Logger.LogError(
                ex, "EtcdNode: перезагрузка конфигурации после auth не удалась — прежний снапшот жив");
        }
    }

    // (c) гейт открыт — циклы и поллер настроек стартуют.
    app.Services.GetRequiredService<EtcdAuthGate>().Open();
});

await app.StartAsync();

await app.WaitForShutdownAsync();

public partial class Program
{
    // Три регистрации IHostedService с РАЗНЫМИ типами реализации: TryAddEnumerable
    // дедуплицирует по паре (ServiceType, ImplementationType), поэтому обобщённая
    // обёртка сохраняет все три цикла managed-узла (arch/etcdnode/01-agent.md §4,
    // arch/etcdnode/08-operability.md §1).
    internal static void AddManagedDeferredLoops(IServiceCollection services, Task ready)
    {
        services.AddHostedService<DeferredHostedService<KeepaliveLoop>>(
            sp => new(ready, () => sp.GetRequiredService<KeepaliveLoop>()));
        services.AddHostedService<DeferredHostedService<ReconcileLoop>>(
            sp => new(ready, () => sp.GetRequiredService<ReconcileLoop>()));
        services.AddHostedService<DeferredHostedService<SnapshotLoop>>(
            sp => new(ready, () => sp.GetRequiredService<SnapshotLoop>()));
    }
}

// Отложенный старт циклов managed-узла: старт KeepaliveLoop (владельца
// ClaimStore.StartAsync) и циклов отложен до managedCertReady;
// /etcd/api/<id>, /etcd/instances/<id> и статус RUNNING не декларируются;
// отпечаток обновляется через ClaimStore.SetCertThumbprint до старта.
internal sealed class DeferredHostedService<TLoop>(Task ready, Func<TLoop> factory) : IHostedService
    where TLoop : IHostedService
{
    private readonly CancellationTokenSource _stopCts = new();
    private IHostedService? _inner;
    private Task? _startTask;

    public Task StartAsync(CancellationToken ct)
    {
        // Не блокируем app.StartAsync(): GenericWebHostService (Kestrel) в .NET
        // регистрируется позже пользовательских хостед-сервисов, поэтому ожидание
        // managedCertReady и старт циклов идут в отдельной задаче.
        _startTask = Task.Run(async () =>
        {
            await ready.WaitAsync(_stopCts.Token);
            _inner = factory();
            await _inner.StartAsync(_stopCts.Token);
        });
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        await _stopCts.CancelAsync();
        if (_startTask is not null)
        {
            try
            {
                await _startTask.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                // фоновое ожидание отменено при остановке хоста
            }
        }
        if (_inner is not null)
            await _inner.StopAsync(ct);
    }
}
