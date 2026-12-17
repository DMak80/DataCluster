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
    public string? S3CaPemPath { get; set; }
    public string? S3CaPem { get; set; }
    public ThresholdsOptions Thresholds { get; set; } = new();
    public LoopsOptions Loops { get; set; } = new();
    public SnapshotOptions Snapshots { get; set; } = new();
    public DockerOptions Docker { get; set; } = new();
    public ApiOptions Api { get; set; } = new();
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
    public string? ClientCaPath { get; set; }
    public bool AllowInsecureHttp { get; set; }
}

public sealed class DockerOptions
{
    public string Mode { get; set; } = "Plain";
    public DockerHostOptions[] Hosts { get; set; } = [];
    public string? SwarmManager { get; set; }
    public string Network { get; set; } = "";
    public PortRangeOptions PortRange { get; set; } = new();
    public DockerImagesOptions Images { get; set; } = new();
    public DataCluster.Shared.Docker.DockerTlsOptions? Tls { get; set; }
    public DataCluster.Shared.Docker.SshTunnelOptions? Ssh { get; set; }
    public string? AdvertisedHost { get; set; }
}

public sealed class DockerHostOptions { public string Name { get; set; } = ""; public string Endpoint { get; set; } = ""; }
public sealed class PortRangeOptions { public int From { get; set; } = 18100; public int To { get; set; } = 18199; }
public sealed class DockerImagesOptions { public string EtcdNode { get; set; } = "datacluster/etcdnode:dev"; }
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

public static class EtcdNodeEnv
{
    public static EtcdNodeOptions Load(Func<string, string?>? getenv = null, string? s3CaPemPath = null)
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
        var o = new EtcdNodeOptions
        {
            Role = role,
            NodeName = getenv("ETCDNODE_NODE_NAME") ?? "",
            S3CaPemPath = s3CaPemPath,
            S3CaPem = getenv("ETCDNODE_S3_CA_PEM"),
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
            Docker = new DockerOptions
            {
                Mode = getenv("ETCDNODE_DOCKER__MODE") is { Length: > 0 } mode ? mode : "Plain",
                Hosts = ReadHosts(getenv),
                SwarmManager = NonEmpty(getenv("ETCDNODE_DOCKER__SWARM_MANAGER")),
                Network = getenv("ETCDNODE_DOCKER__NETWORK") ?? "",
                AdvertisedHost = NonEmpty(getenv("ETCDNODE_DOCKER__ADVERTISED_HOST")),
                PortRange = new PortRangeOptions
                {
                    From = Int(getenv, "ETCDNODE_DOCKER__PORT_RANGE__FROM", 18100),
                    To = Int(getenv, "ETCDNODE_DOCKER__PORT_RANGE__TO", 18199),
                },
                Images = new DockerImagesOptions
                {
                    EtcdNode = NonEmpty(getenv("ETCDNODE_DOCKER__IMAGES__ETCD_NODE")) ?? "datacluster/etcdnode:dev",
                },
                Tls = ReadDockerTls(getenv),
                Ssh = ReadDockerSsh(getenv),
            },
            Api = new ApiOptions
            {
                AdvertiseUrl = getenv("ETCDNODE_API_ADVERTISE_URL") ?? "",
                Tls = new TlsOptions
                {
                    ServerCertPem = NonEmpty(getenv("ETCDNODE_API_TLS_CERT")),
                    ServerKeyPem = NonEmpty(getenv("ETCDNODE_API_TLS_KEY")),
                    ClientCaPem = NonEmpty(getenv("ETCDNODE_API_TLS_CLIENT_CA")),
                    ServerCertPath = NonEmpty(getenv("ETCDNODE_API_TLS_CERT_PATH")),
                    ServerKeyPath = NonEmpty(getenv("ETCDNODE_API_TLS_KEY_PATH")),
                    ClientCaPath = NonEmpty(getenv("ETCDNODE_API_TLS_CLIENT_CA_PATH")),
                    AllowInsecureHttp = Bool(getenv, "ETCDNODE_API_TLS_ALLOW_INSECURE_HTTP", false),
                },
            },
        };
        EtcdNodeStartupChecks.EnsureValid(o); // fail-fast: сообщение перечисляет нарушенное правило и ключ ETCDNODE_*
        return o;
    }

    // Полный шаблон env контейнера-лидера: все секции + секреты; без ETCD_ARGS,
    // идентичность (ROLE/NODE_NAME/ADVERTISE_URL) перезаписывает EtcdNodeSpecBuilder.
    public static IReadOnlyDictionary<string, string> RenderAgentEnv(EtcdNodeOptions o)
    {
        var env = new Dictionary<string, string>
        {
            ["ETCDNODE_ROLE"] = o.Role.ToEnvValue(),
            ["ETCDNODE_NODE_NAME"] = o.NodeName,
            ["ETCDNODE_API_ADVERTISE_URL"] = o.Api.AdvertiseUrl,
            ["ETCDNODE_DOCKER__MODE"] = o.Docker.Mode,
            ["ETCDNODE_DOCKER__NETWORK"] = o.Docker.Network,
            ["ETCDNODE_DOCKER__PORT_RANGE__FROM"] = o.Docker.PortRange.From.ToString(),
            ["ETCDNODE_DOCKER__PORT_RANGE__TO"] = o.Docker.PortRange.To.ToString(),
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
        };
        for (var i = 0; i < o.Docker.Hosts.Length; i++)
        {
            env[$"ETCDNODE_DOCKER__HOSTS__{i}__NAME"] = o.Docker.Hosts[i].Name;
            env[$"ETCDNODE_DOCKER__HOSTS__{i}__ENDPOINT"] = o.Docker.Hosts[i].Endpoint;
        }
        PutIf(env, "ETCDNODE_DOCKER__SWARM_MANAGER", o.Docker.SwarmManager);
        PutIf(env, "ETCDNODE_DOCKER__ADVERTISED_HOST", o.Docker.AdvertisedHost);
        PutIf(env, "ETCDNODE_API_TLS_CERT", o.Api.Tls.ServerCertPem);
        PutIf(env, "ETCDNODE_API_TLS_KEY", o.Api.Tls.ServerKeyPem);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_CA", o.Api.Tls.ClientCaPem);
        PutIf(env, "ETCDNODE_API_TLS_CERT_PATH", o.Api.Tls.ServerCertPath);
        PutIf(env, "ETCDNODE_API_TLS_KEY_PATH", o.Api.Tls.ServerKeyPath);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_CA_PATH", o.Api.Tls.ClientCaPath);
        PutIf(env, "ETCDNODE_DOCKER_TLS_CA", o.Docker.Tls?.CaPem);
        PutIf(env, "ETCDNODE_DOCKER_TLS_CERT", o.Docker.Tls?.ClientCertPem);
        PutIf(env, "ETCDNODE_DOCKER_TLS_KEY", o.Docker.Tls?.ClientKeyPem);
        PutIf(env, "ETCDNODE_DOCKER_TLS_CA_PATH", o.Docker.Tls?.CaPath);
        PutIf(env, "ETCDNODE_DOCKER_TLS_CERT_PATH", o.Docker.Tls?.ClientCertPath);
        PutIf(env, "ETCDNODE_DOCKER_TLS_KEY_PATH", o.Docker.Tls?.ClientKeyPath);
        PutIf(env, "ETCDNODE_DOCKER_SSH_KEY", o.Docker.Ssh?.KeyPem);
        PutIf(env, "ETCDNODE_DOCKER_SSH_KEY_PATH", o.Docker.Ssh?.KeyPath);
        PutIf(env, "ETCDNODE_DOCKER_SSH_FINGERPRINT", o.Docker.Ssh?.FingerprintSha256);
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
