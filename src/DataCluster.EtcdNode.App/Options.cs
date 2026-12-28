using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Core.Docker;
using S = DataCluster.EtcdNode.Core.Etcd.SettingsKeys;

namespace DataCluster.EtcdNode.App;

// Конфигурация объединённого агента EtcdNode (arch/etcdnode/01-agent.md §3):
// только env ETCDNODE_* контейнера; секции Etcd (endpoints) НЕТ — свой etcd
// всегда http://localhost:2379. Ручное чтение (одиночные подчёркивания не
// биндятся конфиг-билдером); битое число — дефолт, невалидный набор — fail-fast Load.
public enum EtcdNodeRole { Managed, Seed, External }

public sealed class EtcdNodeOptions
{
    public EtcdNodeRole Role { get; set; }
    public string NodeName { get; set; } = "";

    /// <summary>Источник эффективного конфигурации (arch/etcdnode/07-api.md §2):
    /// etcd — значения из /settings/**; env-fallback — ключей нет, env/дефолты.</summary>
    public string ConfigSource { get; set; } = "env-fallback";

    /// <summary>Идентификатор установки из /settings/etcdnode/installationId
    /// (4 строчных hex, 16 бит); env-фоллбека нет, невалидное значение не
    /// применяется (arch/etcdnode/00-etcd-contract.md §5).</summary>
    public ushort? InstallationId { get; set; }
    public string? S3CaPemPath { get; set; }
    public string? S3CaPem { get; set; }
    public ThresholdsOptions Thresholds { get; set; } = new();
    public LoopsOptions Loops { get; set; } = new();
    public SnapshotOptions Snapshots { get; set; } = new();
    public WorkerLivenessOptions Workers { get; set; } = new();
    public DockerOptions Docker { get; set; } = new();
    /// <summary>Тег локальных образов ветки из env DC_IMAGE_TAG (дефолт dev):
    /// передаётся managed-узлам EtcdNode и читается их агентом для образов
    /// воркеров (arch/etcdnode/processes/m-branch-image-tag.md §1).</summary>
    public string ImageTag { get; set; } = BranchImageName.DefaultTag;
    public ServiceCatalog Services { get; set; } = ServiceCatalogParser.Parse(SettingsDocument.Empty);
    public ApiOptions Api { get; set; } = new();
    public AdminPanelOptions AdminPanel { get; set; } = new();
}

public sealed class AdminPanelOptions
{
    public string? AuthPasswordHash { get; set; }
    public string? TlsCertPem { get; set; }
    public string? TlsKeyPem { get; set; }
}

public sealed class ApiOptions
{
    public string AdvertiseUrl { get; set; } = "";
    public TlsOptions Tls { get; set; } = new();
}

public sealed class TlsOptions
{
    public string? ServerCertPem { get; set; }
    public string? ServerCertPath { get; set; }
    public string? ServerKeyPem { get; set; }
    public string? ServerKeyPath { get; set; }
    public string? ClientCaPem { get; set; }
    public string? ClientCaKeyPem { get; set; }
    public string? ClientCaPath { get; set; }

    /// <summary>Внутренний клиентский серт (CN etcdnode, 09-api-sections.md §3):
    /// передаётся managed/seed в env при старте (ETCDNODE_API_TLS_CLIENT_CERT/
    /// KEY), чтобы агент вызвал соседа до чтения etcd; после старта источник —
    /// ключ /workers/api_tls/clients/etcdnode (задача 7).</summary>
    public string? ClientCertPem { get; set; }
    public string? ClientKeyPem { get; set; }

    /// <summary>Временный CA фазы бутстрапа (09-api-sections.md §4): публичная
    /// часть в env ETCDNODE_BOOTSTRAP_CA_PEM — только seed, до включения auth;
    /// по нему проверяются клиентские серты панели (CN seed) на
    /// POST /api/etcd/password.</summary>
    public string? BootstrapCaPem { get; set; }

    public bool AllowInsecureHttp { get; set; }
}

public sealed class DockerOptions
{
    public string Mode { get; set; } = "Plain";
    public DockerHostOptions[] Hosts { get; set; } = [];
    public string? SwarmManager { get; set; }
    public string Network { get; set; } = "";
    public DockerImagesOptions Images { get; set; } = new();
    public DataCluster.Shared.Docker.DockerTlsOptions? Tls { get; set; }
    public DataCluster.Shared.Docker.SshTunnelOptions? Ssh { get; set; }
}

public sealed class DockerHostOptions { public string Name { get; set; } = ""; public string Endpoint { get; set; } = ""; }
public sealed class DockerImagesOptions
{
    public string EtcdNode { get; set; } = BranchImageName.For("datacluster/etcdnode", BranchImageName.DefaultTag);
    public string AdminPanel { get; set; } = BranchImageName.For("datacluster/adminpanel", BranchImageName.DefaultTag);
}
public sealed class LoopsOptions
{
    public int ScanIntervalSec { get; set; } = 5;
    public int KeepaliveSec { get; set; } = 5;
    public DataCluster.Shared.Core.Hosting.WatchdogOptions Watchdog { get; set; } = new();
}
public sealed class ThresholdsOptions
{
    public int NodeBootSec { get; set; } = 100;
    public int NodeDeadSec { get; set; } = 300;
    public int HealthIntervalSec { get; set; } = 15;
}
public sealed class SnapshotOptions
{
    public int IntervalMin { get; set; } = 60;
    public int MinIntervalSec { get; set; } = 5;
    public int RetryIntervalSec { get; set; } = 300;
    public int TimeoutSec { get; set; } = 30;
    public int RetentionFiles { get; set; } = 3;
    public int RetentionObjects { get; set; } = 3;
    public int MaintenanceIntervalMin { get; set; } = 60;
}

public sealed class WorkerLivenessOptions
{
    public int ActiveSec { get; set; } = 30;
    public int UnreachableSec { get; set; } = 90;
}

public static class EtcdNodeEnv
{
    public static EtcdNodeOptions Load(Func<string, string?>? getenv = null, string? s3CaPemPath = null)
    {
        var o = LoadRaw(getenv, s3CaPemPath);
        EtcdNodeStartupChecks.EnsureValid(o); // fail-fast: сообщение перечисляет нарушенное правило и ключ ETCDNODE_*
        return o;
    }

    // Разбор env БЕЗ валидации: env агента managed-узла — только
    // ETCDNODE_ROLE и DC_IMAGE_TAG; ETCD_ARGS — флаги etcd-процесса (добавляет
    // EtcdNodeSpecBuilder); топология и конфигурация агента — /settings/**
    // и валидируются после merge.
    private static EtcdNodeOptions LoadRaw(Func<string, string?>? getenv = null, string? s3CaPemPath = null)
    {
        getenv ??= Environment.GetEnvironmentVariable;
        var rawRole = getenv("ETCDNODE_ROLE");
        var role = rawRole switch
        {
            "managed" => EtcdNodeRole.Managed,
            "seed" => EtcdNodeRole.Seed,
            "external" => EtcdNodeRole.External,
            _ => throw new InvalidOperationException(
                $"ETCDNODE_ROLE: invalid or missing value '{rawRole}' (expected managed|seed|external)"),
        };
        // Имя узла: env фоллбек-контейнеров; managed-узел вычисляет его из
        // hostname контейнера (arch/etcdnode/01-agent.md §3).
        var nodeName = NonEmpty(getenv("ETCDNODE_NODE_NAME")) ?? System.Net.Dns.GetHostName();
        var o = new EtcdNodeOptions
        {
            Role = role,
            NodeName = nodeName,
            S3CaPemPath = s3CaPemPath,
            S3CaPem = getenv("ETCDNODE_S3_CA_PEM"),
            ImageTag = BranchImageName.FromEnvironment(getenv(BranchImageName.TagEnvVar)),
            Thresholds = new ThresholdsOptions
            {
                NodeBootSec = Int(getenv, "ETCDNODE_THRESHOLDS__NODE_BOOT_SEC", 100),
                NodeDeadSec = Int(getenv, "ETCDNODE_THRESHOLDS__NODE_DEAD_SEC", 300),
                HealthIntervalSec = Int(getenv, "ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC", 15),
            },
            Loops = new LoopsOptions
            {
                ScanIntervalSec = Int(getenv, "ETCDNODE_LOOPS__SCAN_INTERVAL_SEC", 5),
                KeepaliveSec = Int(getenv, "ETCDNODE_LOOPS__KEEPALIVE_SEC", 5),
                Watchdog = new DataCluster.Shared.Core.Hosting.WatchdogOptions
                {
                    Enabled = Bool(getenv, "ETCDNODE_LOOPS__WATCHDOG__ENABLED", true),
                    Multiplier = Int(getenv, "ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER", 2),
                    CheckIntervalSec = Int(getenv, "ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC", 15),
                },
            },
            Snapshots = new SnapshotOptions
            {
                IntervalMin = Int(getenv, "ETCDNODE_SNAPSHOTS__INTERVAL_MIN", 60),
                MinIntervalSec = Int(getenv, "ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC", 5),
                RetryIntervalSec = Int(getenv, "ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC", 300),
                TimeoutSec = Int(getenv, "ETCDNODE_SNAPSHOTS__TIMEOUT_SEC", 30),
                RetentionFiles = Int(getenv, "ETCDNODE_SNAPSHOTS__RETENTION_FILES", 3),
                RetentionObjects = Int(getenv, "ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS", 3),
                MaintenanceIntervalMin = Int(getenv, "ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN", 60),
            },
            Workers = new WorkerLivenessOptions
            {
                ActiveSec = Int(getenv, "ETCDNODE_WORKERS__ACTIVE_SEC", 30),
                UnreachableSec = Int(getenv, "ETCDNODE_WORKERS__UNREACHABLE_SEC", 90),
            },
            Docker = new DockerOptions
            {
                Mode = getenv("ETCDNODE_DOCKER__MODE") is { Length: > 0 } mode ? mode : "Plain",
                Hosts = ReadHosts(getenv),
                SwarmManager = NonEmpty(getenv("ETCDNODE_DOCKER__SWARM_MANAGER")),
                Network = getenv("ETCDNODE_DOCKER__NETWORK") ?? "",
                Images = new DockerImagesOptions
                {
                    EtcdNode = NonEmpty(getenv("ETCDNODE_DOCKER__IMAGES__ETCD_NODE"))
                        ?? BranchImageName.For("datacluster/etcdnode", getenv),
                    AdminPanel = BranchImageName.For("datacluster/adminpanel", getenv),
                },
                Tls = ReadDockerTls(getenv),
                Ssh = ReadDockerSsh(getenv),
            },
            Api = new ApiOptions
            {
                // Advertise-URL: env-фоллбек; managed-узел вычисляет
                // https://<hostname>:8080 (arch/etcdnode/01-agent.md §3).
                AdvertiseUrl = NonEmpty(getenv("ETCDNODE_API_ADVERTISE_URL")) ?? $"https://{nodeName}:8080",
                Tls = new TlsOptions
                {
                    ServerCertPem = NonEmpty(getenv("ETCDNODE_API_TLS_CERT")),
                    ServerKeyPem = NonEmpty(getenv("ETCDNODE_API_TLS_KEY")),
                    ClientCaPem = NonEmpty(getenv("ETCDNODE_API_TLS_CLIENT_CA")),
                    ClientCaKeyPem = NonEmpty(getenv("ETCDNODE_API_TLS_CLIENT_CA_KEY")),
                    ServerCertPath = NonEmpty(getenv("ETCDNODE_API_TLS_CERT_PATH")),
                    ServerKeyPath = NonEmpty(getenv("ETCDNODE_API_TLS_KEY_PATH")),
                    ClientCaPath = NonEmpty(getenv("ETCDNODE_API_TLS_CLIENT_CA_PATH")),
                    ClientCertPem = NonEmpty(getenv("ETCDNODE_API_TLS_CLIENT_CERT")),
                    ClientKeyPem = NonEmpty(getenv("ETCDNODE_API_TLS_CLIENT_KEY")),
                    BootstrapCaPem = NonEmpty(getenv("ETCDNODE_BOOTSTRAP_CA_PEM")),
                    AllowInsecureHttp = Bool(getenv, "ETCDNODE_API_TLS_ALLOW_INSECURE_HTTP", false),
                },
            },
            AdminPanel = new AdminPanelOptions
            {
                AuthPasswordHash = NonEmpty(getenv("ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH")),
                TlsCertPem = NonEmpty(getenv("ETCDNODE_ADMINPANEL__TLS__CERT")),
                TlsKeyPem = NonEmpty(getenv("ETCDNODE_ADMINPANEL__TLS__KEY")),
            },
        };
        return o;
    }

    // Шаблон env агента managed-узла (arch/etcdnode/01-agent.md §3): РОВНО
    // ETCDNODE_ROLE и DC_IMAGE_TAG (тег ветки от seed/лидера, дефолт dev);
    // ETCD_ARGS — флаги etcd-процесса, добавляет EtcdNodeSpecBuilder; имя
    // узла/advertise-URL агент вычисляет из hostname, топология и остальная
    // конфигурация агента — /settings/**.
    public static IReadOnlyDictionary<string, string> RenderManagedEnv(string? imageTag = null)
        => new Dictionary<string, string>
        {
            ["ETCDNODE_ROLE"] = "managed",
            [BranchImageName.TagEnvVar] = BranchImageName.FromEnvironment(imageTag),
        };

    // Шаблон env контейнера-лидера/seed (панель/поставка): все секции +
    // секреты; без ETCD_ARGS. Для managed-узла — минимальный шаблон (§3).
    public static IReadOnlyDictionary<string, string> RenderAgentEnv(EtcdNodeOptions o)
        => o.Role == EtcdNodeRole.Managed ? RenderManagedEnv(o.ImageTag) : RenderFullEnv(o);

    internal static IReadOnlyDictionary<string, string> RenderFullEnv(EtcdNodeOptions o)
    {
        var env = new Dictionary<string, string>
        {
            ["ETCDNODE_ROLE"] = o.Role.ToEnvValue(),
            ["ETCDNODE_NODE_NAME"] = o.NodeName,
            [BranchImageName.TagEnvVar] = o.ImageTag,
            ["ETCDNODE_API_ADVERTISE_URL"] = o.Api.AdvertiseUrl,
            ["ETCDNODE_DOCKER__MODE"] = o.Docker.Mode,
            ["ETCDNODE_DOCKER__NETWORK"] = o.Docker.Network,
            ["ETCDNODE_DOCKER__IMAGES__ETCD_NODE"] = o.Docker.Images.EtcdNode,
            ["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = o.Thresholds.NodeBootSec.ToString(),
            ["ETCDNODE_THRESHOLDS__NODE_DEAD_SEC"] = o.Thresholds.NodeDeadSec.ToString(),
            ["ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC"] = o.Thresholds.HealthIntervalSec.ToString(),
            ["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"] = o.Loops.ScanIntervalSec.ToString(),
            ["ETCDNODE_LOOPS__KEEPALIVE_SEC"] = o.Loops.KeepaliveSec.ToString(),
            ["ETCDNODE_LOOPS__WATCHDOG__ENABLED"] = o.Loops.Watchdog.Enabled ? "true" : "false",
            ["ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER"] = o.Loops.Watchdog.Multiplier.ToString(),
            ["ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC"] = o.Loops.Watchdog.CheckIntervalSec.ToString(),
            ["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"] = o.Snapshots.IntervalMin.ToString(),
            ["ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC"] = o.Snapshots.MinIntervalSec.ToString(),
            ["ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC"] = o.Snapshots.RetryIntervalSec.ToString(),
            ["ETCDNODE_SNAPSHOTS__TIMEOUT_SEC"] = o.Snapshots.TimeoutSec.ToString(),
            ["ETCDNODE_SNAPSHOTS__RETENTION_FILES"] = o.Snapshots.RetentionFiles.ToString(),
            ["ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS"] = o.Snapshots.RetentionObjects.ToString(),
            ["ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN"] = o.Snapshots.MaintenanceIntervalMin.ToString(),
            ["ETCDNODE_WORKERS__ACTIVE_SEC"] = o.Workers.ActiveSec.ToString(),
            ["ETCDNODE_WORKERS__UNREACHABLE_SEC"] = o.Workers.UnreachableSec.ToString(),
        };
        for (var i = 0; i < o.Docker.Hosts.Length; i++)
        {
            env[$"ETCDNODE_DOCKER__HOSTS__{i}__NAME"] = o.Docker.Hosts[i].Name;
            env[$"ETCDNODE_DOCKER__HOSTS__{i}__ENDPOINT"] = o.Docker.Hosts[i].Endpoint;
        }
        PutIf(env, "ETCDNODE_DOCKER__SWARM_MANAGER", o.Docker.SwarmManager);
        PutIf(env, "ETCDNODE_API_TLS_CERT", o.Api.Tls.ServerCertPem);
        PutIf(env, "ETCDNODE_API_TLS_KEY", o.Api.Tls.ServerKeyPem);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_CA", o.Api.Tls.ClientCaPem);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_CA_KEY", o.Api.Tls.ClientCaKeyPem);
        PutIf(env, "ETCDNODE_API_TLS_CERT_PATH", o.Api.Tls.ServerCertPath);
        PutIf(env, "ETCDNODE_API_TLS_KEY_PATH", o.Api.Tls.ServerKeyPath);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_CA_PATH", o.Api.Tls.ClientCaPath);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_CERT", o.Api.Tls.ClientCertPem);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_KEY", o.Api.Tls.ClientKeyPem);
        PutIf(env, "ETCDNODE_BOOTSTRAP_CA_PEM", o.Api.Tls.BootstrapCaPem);
        PutIf(env, "ETCDNODE_DOCKER_TLS_CA", o.Docker.Tls?.CaPem);
        PutIf(env, "ETCDNODE_DOCKER_TLS_CERT", o.Docker.Tls?.ClientCertPem);
        PutIf(env, "ETCDNODE_DOCKER_TLS_KEY", o.Docker.Tls?.ClientKeyPem);
        PutIf(env, "ETCDNODE_DOCKER_TLS_CA_PATH", o.Docker.Tls?.CaPath);
        PutIf(env, "ETCDNODE_DOCKER_TLS_CERT_PATH", o.Docker.Tls?.ClientCertPath);
        PutIf(env, "ETCDNODE_DOCKER_TLS_KEY_PATH", o.Docker.Tls?.ClientKeyPath);
        PutIf(env, "ETCDNODE_DOCKER_SSH_KEY", o.Docker.Ssh?.KeyPem);
        PutIf(env, "ETCDNODE_DOCKER_SSH_KEY_PATH", o.Docker.Ssh?.KeyPath);
        PutIf(env, "ETCDNODE_DOCKER_SSH_FINGERPRINT", o.Docker.Ssh?.FingerprintSha256);
        PutIf(env, "ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH", o.AdminPanel.AuthPasswordHash);
        PutIf(env, "ETCDNODE_ADMINPANEL__TLS__CERT", o.AdminPanel.TlsCertPem);
        PutIf(env, "ETCDNODE_ADMINPANEL__TLS__KEY", o.AdminPanel.TlsKeyPem);
        PutIf(env, "ETCDNODE_S3_CA_PEM", o.S3CaPem);
        return env;
    }

    public static int Int(Func<string, string?> getenv, string key, int fallback)
        => getenv(key) is { } raw && int.TryParse(raw, out var v) ? v : fallback;
    private static bool Bool(Func<string, string?> getenv, string key, bool fallback)
        => getenv(key) is { } raw && bool.TryParse(raw, out var v) ? v : fallback;
    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private static void PutIf(Dictionary<string, string> env, string key, string? value)
    { if (!string.IsNullOrWhiteSpace(value)) env[key] = value; }
    private static DockerHostOptions[] ReadHosts(Func<string, string?> getenv)
    {
        var hosts = new List<DockerHostOptions>();
        for (var i = 0; i < 16; i++)
        {
            var name = getenv($"ETCDNODE_DOCKER__HOSTS__{i}__NAME");
            var endpoint = getenv($"ETCDNODE_DOCKER__HOSTS__{i}__ENDPOINT");
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(endpoint)) continue;
            hosts.Add(new DockerHostOptions { Name = name ?? "", Endpoint = endpoint ?? "" });
        }
        return [.. hosts];
    }
    private static DataCluster.Shared.Docker.DockerTlsOptions? ReadDockerTls(Func<string, string?> g)
    {
        var t = new DataCluster.Shared.Docker.DockerTlsOptions
        {
            CaPem = NonEmpty(g("ETCDNODE_DOCKER_TLS_CA")), CaPath = NonEmpty(g("ETCDNODE_DOCKER_TLS_CA_PATH")),
            ClientCertPem = NonEmpty(g("ETCDNODE_DOCKER_TLS_CERT")), ClientCertPath = NonEmpty(g("ETCDNODE_DOCKER_TLS_CERT_PATH")),
            ClientKeyPem = NonEmpty(g("ETCDNODE_DOCKER_TLS_KEY")), ClientKeyPath = NonEmpty(g("ETCDNODE_DOCKER_TLS_KEY_PATH")),
        };
        return t.CaPem is null && t.CaPath is null && t.ClientCertPem is null && t.ClientCertPath is null
               && t.ClientKeyPem is null && t.ClientKeyPath is null ? null : t;
    }
    private static DataCluster.Shared.Docker.SshTunnelOptions? ReadDockerSsh(Func<string, string?> g)
    {
        var keyPem = NonEmpty(g("ETCDNODE_DOCKER_SSH_KEY"));
        var keyPath = NonEmpty(g("ETCDNODE_DOCKER_SSH_KEY_PATH"));
        var fp = NonEmpty(g("ETCDNODE_DOCKER_SSH_FINGERPRINT"));
        return keyPem is null && keyPath is null && fp is null
            ? null
            : new DataCluster.Shared.Docker.SshTunnelOptions { KeyPem = keyPem, KeyPath = keyPath, FingerprintSha256 = fp };
    }

    // ---------- Конфигурация из etcd (arch/etcdnode/01-agent.md §3) ----------

    /// <summary>Загрузка конфигурации: seed — только env (канон);
    /// managed/external — /settings/** из etcd (env-фоллбек при отсутствии
    /// ключей). Auth-ошибка чтения /settings/** без кредов (auth etcd включён,
    /// пароль ещё не получен от лидера/панели) и ответ learner 503
    /// «rpc not supported for learner» (managed-член до promote — learner,
    /// 05-membership.md §2) — НЕ fail-fast: возвращается env-фоллбек, чтобы API
    /// поднялся и принял пароль (01-agent.md §4: managed/external — API на
    /// env-серте → проба auth → пароль → циклы); конфигурация /settings/**
    /// перечитывается после auth аутентифицированным gateway. Прочие отказы
    /// чтения etcd — fail-fast (supervisord перезапустит агента).
    /// WAF-контур (AllowInsecureHttp) конфигурацию etcd не читает.</summary>
    public static async Task<EtcdNodeOptions> LoadAsync(
        DataCluster.Shared.Etcd.Client.IEtcdGateway gateway,
        string endpoint,
        Func<string, string?>? getenv = null,
        string? s3CaPemPath = null,
        CancellationToken ct = default)
    {
        getenv ??= Environment.GetEnvironmentVariable;
        var insecure = Bool(getenv, "ETCDNODE_API_TLS_ALLOW_INSECURE_HTTP", false);
        var options = LoadRaw(getenv, s3CaPemPath); // env-фоллбек
        // seed/WAF-stand — env-only: валидация env без чтения etcd.
        // external — прежний путь: env-валидация, затем merge /settings/**.
        // managed валидируется ПОСЛЕ чтения и merge /settings/** (топология в env пуста).
        if (options.Role != EtcdNodeRole.Managed || insecure)
            EtcdNodeStartupChecks.EnsureValid(options);
        if (options.Role == EtcdNodeRole.Seed || insecure)
            return options;

        var range = await gateway.RangeAsync(endpoint, DataCluster.EtcdNode.Core.Etcd.SettingsKeys.Prefix, ct);
        if (!range.IsSuccess)
        {
            // Auth включён, кредов до пароля нет: range без токена получает
            // auth-ошибку («user name is empty»). Managed-член до promote —
            // learner: его клиентские KV-RPC отвергаются 503 «rpc not supported
            // for learner» (05-membership.md §2). Оба ответа НЕ конфигурационная
            // ошибка: API обязан подняться на env-серте/фоллбеке, чтобы принять
            // пароль (10-etcd-auth.md §3), а /settings/** перечитается после
            // auth (Program.cs). Валидация env (external) уже выполнена выше;
            // managed в ветке фоллбека валидирует применимые к env инварианты
            // (имя, advertise-URL, пороги, циклы, watchdog-гард, слепки) — fail-fast
            // настоящих ошибок env до старта; пропускается только DockerTopology
            // (топология managed приходит из /settings/** и валидируется после
            // merge/reload).
            if (range.Error is DataCluster.Shared.Etcd.Client.EtcdHttpException http
                && (http.IsAuthError || http.IsLearnerUnsupported))
            {
                if (options.Role == EtcdNodeRole.Managed)
                    EtcdNodeStartupChecks.EnsureValidEnvFallback(options);
                return options;
            }
            throw new InvalidOperationException(
                $"etcd settings range failed: {range.Error?.Message} — local etcd must be up before the agent reads /settings/**");
        }
        var doc = DataCluster.EtcdNode.Core.Etcd.SettingsDocument.From(range.Value);
        var merged = Merge(doc, options);
        // Watchdog-гард — часть fail-fast инвариантов эффективного набора:
        // при выключенном watchdog стартовая проверка Program.cs не выполняется,
        // поэтому невалидное из /settings/** не должно доходить до старта.
        EtcdNodeStartupChecks.EnsureWatchdogGuard(merged);
        EtcdNodeStartupChecks.EnsureValid(merged); // fail-fast инвариантов эффективного набора
        return merged;
    }

    /// <summary>Наложение снапшота /settings/** на env-базу (env-фоллбек:
    /// отсутствующий ключ — значение базы). Неизвестные ключи префикса
    /// игнорируются (толерантный парс); битое число — как отсутствующий ключ.
    /// Конфигурация принимается целиком (валидация — вызывающий).</summary>
    public static EtcdNodeOptions Merge(DataCluster.EtcdNode.Core.Etcd.SettingsDocument doc, EtcdNodeOptions baseOptions)
    {
        var o = Clone(baseOptions);
        o.ConfigSource = doc.Values.Count > 0 ? "etcd" : "env-fallback";

        var d = doc;
        // Installation ID: только 4 строчных hex; невалидное значение не
        // применяется (fail-closed для добавления члена, 00 §5).
        o.InstallationId = EtcdNodeName.TryParseInstallationId(d.GetString(S.InstallationId), out var installationId)
            ? installationId
            : null;

        var t = o.Thresholds;
        t.NodeBootSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsNodeBootSec) ?? t.NodeBootSec;
        t.NodeDeadSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsNodeDeadSec) ?? t.NodeDeadSec;
        t.HealthIntervalSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsHealthIntervalSec) ?? t.HealthIntervalSec;

        var l = o.Loops;
        l.ScanIntervalSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsScanIntervalSec) ?? l.ScanIntervalSec;
        l.KeepaliveSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsKeepaliveSec) ?? l.KeepaliveSec;
        l.Watchdog.Enabled = d.GetBool(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogEnabled) ?? l.Watchdog.Enabled;
        l.Watchdog.Multiplier = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogMultiplier) ?? l.Watchdog.Multiplier;
        l.Watchdog.CheckIntervalSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogCheckIntervalSec) ?? l.Watchdog.CheckIntervalSec;

        var sn = o.Snapshots;
        sn.IntervalMin = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsIntervalMin) ?? sn.IntervalMin;
        sn.MinIntervalSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsMinIntervalSec) ?? sn.MinIntervalSec;
        sn.RetryIntervalSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetryIntervalSec) ?? sn.RetryIntervalSec;
        sn.TimeoutSec = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsTimeoutSec) ?? sn.TimeoutSec;
        sn.RetentionFiles = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetentionFiles) ?? sn.RetentionFiles;
        sn.RetentionObjects = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetentionObjects) ?? sn.RetentionObjects;
        sn.MaintenanceIntervalMin = d.GetInt(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsMaintenanceIntervalMin) ?? sn.MaintenanceIntervalMin;

        var w = o.Workers;
        w.ActiveSec = d.GetInt(S.WorkersActiveSec) ?? w.ActiveSec;
        w.UnreachableSec = d.GetInt(S.WorkersUnreachableSec) ?? w.UnreachableSec;

        if (d.GetString(S.DockerNetwork) is { Length: > 0 } network) o.Docker.Network = network;
        if (d.GetString(S.DockerImage) is { Length: > 0 } image) o.Docker.Images.EtcdNode = image;
        // /settings/mode читается, но не применяется: топология Plain/Swarm —
        // из env-фоллбека до появления второй топологии (задел).

        var hosts = ReadSettingsHosts(d);
        if (hosts.Length > 0) o.Docker.Hosts = hosts;

        var tlsCa = d.GetString(S.DockerTlsCa);
        var tlsCert = d.GetString(S.DockerTlsCert);
        var tlsKey = d.GetString(S.DockerTlsKey);
        if (tlsCa is not null || tlsCert is not null || tlsKey is not null)
        {
            o.Docker.Tls ??= new DataCluster.Shared.Docker.DockerTlsOptions();
            if (tlsCa is not null) o.Docker.Tls.CaPem = tlsCa;
            if (tlsCert is not null) o.Docker.Tls.ClientCertPem = tlsCert;
            if (tlsKey is not null) o.Docker.Tls.ClientKeyPem = tlsKey;
        }

        var sshKey = d.GetString(S.DockerSshKey);
        var sshFp = d.GetString(S.DockerSshFingerprint);
        if (sshKey is not null || sshFp is not null)
        {
            o.Docker.Ssh ??= new DataCluster.Shared.Docker.SshTunnelOptions();
            if (sshKey is not null) o.Docker.Ssh.KeyPem = sshKey;
            if (sshFp is not null) o.Docker.Ssh.FingerprintSha256 = sshFp;
        }

        // Опциональный ключ: отсутствует = «CA не задан» (дефолта нет).
        if (d.HasKey(S.S3CaPem))
            o.S3CaPem = d.GetString(S.S3CaPem);

        return o;
    }

    private static DockerHostOptions[] ReadSettingsHosts(DataCluster.EtcdNode.Core.Etcd.SettingsDocument d)
    {
        var hosts = new List<DockerHostOptions>();
        for (var i = 0; i < 16; i++)
        {
            var name = d.GetString(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerHostName(i));
            var endpoint = d.GetString(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerHostEndpoint(i));
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(endpoint)) continue;
            hosts.Add(new DockerHostOptions { Name = name ?? "", Endpoint = endpoint ?? "" });
        }

        return [.. hosts];
    }

    private static EtcdNodeOptions Clone(EtcdNodeOptions o) => new()
    {
        Role = o.Role,
        NodeName = o.NodeName,
        ImageTag = o.ImageTag,
        ConfigSource = o.ConfigSource,
        InstallationId = o.InstallationId,
        S3CaPemPath = o.S3CaPemPath,
        S3CaPem = o.S3CaPem,
        Thresholds = new ThresholdsOptions
        {
            NodeBootSec = o.Thresholds.NodeBootSec,
            NodeDeadSec = o.Thresholds.NodeDeadSec,
            HealthIntervalSec = o.Thresholds.HealthIntervalSec,
        },
        Loops = new LoopsOptions
        {
            ScanIntervalSec = o.Loops.ScanIntervalSec,
            KeepaliveSec = o.Loops.KeepaliveSec,
            Watchdog = new DataCluster.Shared.Core.Hosting.WatchdogOptions
            {
                Enabled = o.Loops.Watchdog.Enabled,
                Multiplier = o.Loops.Watchdog.Multiplier,
                CheckIntervalSec = o.Loops.Watchdog.CheckIntervalSec,
            },
        },
        Snapshots = new SnapshotOptions
        {
            IntervalMin = o.Snapshots.IntervalMin,
            MinIntervalSec = o.Snapshots.MinIntervalSec,
            RetryIntervalSec = o.Snapshots.RetryIntervalSec,
            TimeoutSec = o.Snapshots.TimeoutSec,
            RetentionFiles = o.Snapshots.RetentionFiles,
            RetentionObjects = o.Snapshots.RetentionObjects,
            MaintenanceIntervalMin = o.Snapshots.MaintenanceIntervalMin,
        },
        Workers = new WorkerLivenessOptions
        {
            ActiveSec = o.Workers.ActiveSec,
            UnreachableSec = o.Workers.UnreachableSec,
        },
        Services = o.Services,
        Docker = new DockerOptions
        {
            Mode = o.Docker.Mode,
            Hosts = [.. o.Docker.Hosts],
            SwarmManager = o.Docker.SwarmManager,
            Network = o.Docker.Network,
        Images = new DockerImagesOptions
        {
            EtcdNode = o.Docker.Images.EtcdNode,
            AdminPanel = o.Docker.Images.AdminPanel,
        },
            Tls = o.Docker.Tls is { } t ? new DataCluster.Shared.Docker.DockerTlsOptions
            {
                CaPem = t.CaPem, CaPath = t.CaPath,
                ClientCertPem = t.ClientCertPem, ClientCertPath = t.ClientCertPath,
                ClientKeyPem = t.ClientKeyPem, ClientKeyPath = t.ClientKeyPath,
            } : null,
            Ssh = o.Docker.Ssh is { } s ? new DataCluster.Shared.Docker.SshTunnelOptions
            {
                KeyPem = s.KeyPem, KeyPath = s.KeyPath, FingerprintSha256 = s.FingerprintSha256,
            } : null,
        },
        AdminPanel = new AdminPanelOptions
        {
            AuthPasswordHash = o.AdminPanel.AuthPasswordHash,
            TlsCertPem = o.AdminPanel.TlsCertPem,
            TlsKeyPem = o.AdminPanel.TlsKeyPem,
        },
        Api = new ApiOptions
        {
            AdvertiseUrl = o.Api.AdvertiseUrl,
            Tls = new TlsOptions
            {
                ServerCertPem = o.Api.Tls.ServerCertPem,
                ServerCertPath = o.Api.Tls.ServerCertPath,
                ServerKeyPem = o.Api.Tls.ServerKeyPem,
                ServerKeyPath = o.Api.Tls.ServerKeyPath,
                ClientCaPem = o.Api.Tls.ClientCaPem,
                ClientCaKeyPem = o.Api.Tls.ClientCaKeyPem,
                ClientCaPath = o.Api.Tls.ClientCaPath,
                ClientCertPem = o.Api.Tls.ClientCertPem,
                ClientKeyPem = o.Api.Tls.ClientKeyPem,
                BootstrapCaPem = o.Api.Tls.BootstrapCaPem,
                AllowInsecureHttp = o.Api.Tls.AllowInsecureHttp,
            },
        },
    };

    // ---------- Bootstrap seed'а (arch/etcdnode/processes/d-seed-lifecycle.md §0) ----------

    /// <summary>Ветка /settings/** из env seed'а (конфигурация seed'а — только
    /// env): значения env → ключи 00-etcd-contract §5. Опциональный ключ
    /// s3/caPem пишется ТОЛЬКО при заданном env ETCDNODE_S3_CA_PEM; ключа нет
    /// = «CA не задан».</summary>
    public static IReadOnlyDictionary<string, string> BuildSeedSettings(
        EtcdNodeOptions o,
        int? declaredNodes = null,
        Microsoft.Extensions.Logging.ILogger? logger = null)
    {
        // Идентификатор установки: 16 бит CSPRNG, 4 строчных hex, один на
        // кластер; WriteMissingAsync пишет только отсутствующий ключ (00 §5).
        var installationId = BinaryPrimitives.ReadUInt16BigEndian(RandomNumberGenerator.GetBytes(2));
        var dict = new Dictionary<string, string>
        {
            [S.InstallationId] = installationId.ToString("x4", CultureInfo.InvariantCulture),
            [S.Mode] = "docker",
            [S.DockerNetwork] = o.Docker.Network,
            [S.DockerImage] = o.Docker.Images.EtcdNode,
            [S.ThresholdsNodeBootSec] = o.Thresholds.NodeBootSec.ToString(),
            [S.ThresholdsNodeDeadSec] = o.Thresholds.NodeDeadSec.ToString(),
            [S.ThresholdsHealthIntervalSec] = o.Thresholds.HealthIntervalSec.ToString(),
            [S.LoopsScanIntervalSec] = o.Loops.ScanIntervalSec.ToString(),
            [S.LoopsKeepaliveSec] = o.Loops.KeepaliveSec.ToString(),
            [S.LoopsWatchdogEnabled] = o.Loops.Watchdog.Enabled ? "true" : "false",
            [S.LoopsWatchdogMultiplier] = o.Loops.Watchdog.Multiplier.ToString(),
            [S.LoopsWatchdogCheckIntervalSec] = o.Loops.Watchdog.CheckIntervalSec.ToString(),
            [S.SnapshotsIntervalMin] = o.Snapshots.IntervalMin.ToString(),
            [S.SnapshotsMinIntervalSec] = o.Snapshots.MinIntervalSec.ToString(),
            [S.SnapshotsRetryIntervalSec] = o.Snapshots.RetryIntervalSec.ToString(),
            [S.SnapshotsTimeoutSec] = o.Snapshots.TimeoutSec.ToString(),
            [S.SnapshotsRetentionFiles] = o.Snapshots.RetentionFiles.ToString(),
            [S.SnapshotsRetentionObjects] = o.Snapshots.RetentionObjects.ToString(),
            [S.SnapshotsMaintenanceIntervalMin] = o.Snapshots.MaintenanceIntervalMin.ToString(),
            [S.WorkersActiveSec] = o.Workers.ActiveSec.ToString(),
            [S.WorkersUnreachableSec] = o.Workers.UnreachableSec.ToString(),
            // Спец-пара etcd-backup кластера S3Worker (d-seed-lifecycle.md §0):
            // два независимых 16-байтовых CSPRNG-секрета в hex по 32 символа;
            // WriteMissingAsync пишет только отсутствующие ключи, без логов.
            [S.S3WorkerEtcdBackupAccessKey] = GenerateHexSecret(),
            [S.S3WorkerEtcdBackupSecretKey] = GenerateHexSecret(),
        };
        for (var i = 0; i < o.Docker.Hosts.Length; i++)
        {
            dict[S.DockerHostName(i)] = o.Docker.Hosts[i].Name;
            dict[S.DockerHostEndpoint(i)] = o.Docker.Hosts[i].Endpoint;
        }
        if (o.Docker.Tls?.CaPem is { Length: > 0 } ca) dict[S.DockerTlsCa] = ca;
        if (o.Docker.Tls?.ClientCertPem is { Length: > 0 } cert) dict[S.DockerTlsCert] = cert;
        if (o.Docker.Tls?.ClientKeyPem is { Length: > 0 } key) dict[S.DockerTlsKey] = key;
        if (o.Docker.Ssh?.KeyPem is { Length: > 0 } sshKey) dict[S.DockerSshKey] = sshKey;
        if (o.Docker.Ssh?.FingerprintSha256 is { Length: > 0 } fp) dict[S.DockerSshFingerprint] = fp;
        if (!string.IsNullOrWhiteSpace(o.S3CaPem)) dict[S.S3CaPem] = o.S3CaPem;

        if (o.AdminPanel.AuthPasswordHash is { Length: > 0 } passwordHash)
            dict[S.AdminPanelPasswordHash] = passwordHash;
        if (o.AdminPanel.TlsCertPem is { Length: > 0 } panelCert)
            dict[S.AdminPanelTlsCert] = panelCert;
        if (o.AdminPanel.TlsKeyPem is { Length: > 0 } panelKey)
            dict[S.AdminPanelTlsKey] = panelKey;

        if (declaredNodes > 0)
        {
            var name = "adminpanel";
            dict[S.ServiceImage(name)] = o.Docker.Images.AdminPanel;
            dict[S.ServiceCount(name)] = "1";
            dict[S.ServicePortContainer(name, 0)] = "8080";
            dict[S.ServicePortHost(name, 0)] = "7080";
            dict[S.ServiceApiClient(name)] = "true";
            // API-входные точки (00-etcd-contract.md §6.1) объявляет seed позже,
            // когда случайные имена managed-узлов известны (SeedLifecycleProcess).
        }
        else if (declaredNodes == 0)
        {
            logger?.LogWarning("панель не объявляется: нет managed endpoints");
        }

        return dict;
    }

    /// <summary>JSON ключа /workers/api_tls/etcdnode из env seed'а:
    /// {cert_pem,key_pem,client_ca_pem?,client_ca_key_pem?,updated_unix,
    /// updated_by} — CA-поля опциональны (arch/etcdnode/00-etcd-contract.md §1).</summary>
    public static string? BuildApiCertJson(EtcdNodeOptions o, long updatedUnix)
    {
        var cert = o.Api.Tls.ServerCertPem;
        var key = o.Api.Tls.ServerKeyPem;
        if (string.IsNullOrWhiteSpace(cert) || string.IsNullOrWhiteSpace(key)) return null;
        var ca = o.Api.Tls.ClientCaPem;
        var caField = string.IsNullOrWhiteSpace(ca) ? "" : $",\"client_ca_pem\":{JsonString(ca)}";
        var caKey = o.Api.Tls.ClientCaKeyPem;
        var caKeyField = string.IsNullOrWhiteSpace(caKey) ? "" : $",\"client_ca_key_pem\":{JsonString(caKey)}";
        return $"{{\"cert_pem\":{JsonString(cert!)},\"key_pem\":{JsonString(key!)}{caField}{caKeyField},\"updated_unix\":{updatedUnix},\"updated_by\":\"etcdnode-seed\"}}";
    }

    private static string JsonString(string value)
        => System.Text.Json.JsonSerializer.Serialize(value);

    /// <summary>16 байт CSPRNG → 32 строчных hex (d-seed-lifecycle.md §0).</summary>
    private static string GenerateHexSecret()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Декларация N для bootstrap-записи /etcd/config: env
    /// ETCDNODE_NODES (0..7); переменная не задана — декларация не пишется
    /// (external/стендовые контуры), битое/вне диапазона — fail-fast.</summary>
    public static int? ParseSeedNodes(Func<string, string?> getenv)
    {
        var raw = getenv("ETCDNODE_NODES");
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (!int.TryParse(raw, out var n) || n is < 0 or > 7)
            throw new InvalidOperationException($"ETCDNODE_NODES: invalid value '{raw}' (expected 0..7)");
        return n;
    }
}

public static class EtcdNodeRoleExtensions
{
    public static string ToEnvValue(this EtcdNodeRole role) => role switch
    {
        EtcdNodeRole.Managed => "managed",
        EtcdNodeRole.Seed => "seed",
        EtcdNodeRole.External => "external",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };
}
