using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Конфигурация docker-транспорта (arch/s3worker/08-operability.md §5).
// Hosts/Images/ContourNetwork читаются из appsettings и env S3WORKER_DOCKER__*;
// TestLabelKey/TestLabelValue — ключи тестовой атрибуции, по умолчанию пустые.
public sealed class S3WorkerDockerHost
{
    public string Name { get; set; } = "";
    public string Endpoint { get; set; } = "";
}

public sealed class S3WorkerDockerImages
{
    public string OwnS3 { get; set; } = "owns3:dev";
}

public sealed class S3WorkerDockerOptions
{
    public string Mode { get; set; } = "Plain";
    public List<S3WorkerDockerHost> Hosts { get; set; } = [];
    public S3WorkerDockerImages Images { get; set; } = new();
    public string ContourNetwork { get; set; } = "";
    public string TestLabelKey { get; set; } = "";
    public string TestLabelValue { get; set; } = "";
}

// Доменные модели канала 3 по arch/s3-clusters/02-keys.md §1–§2.
// Парсеры читают только известные поля; неизвестные ключи и поля игнорируются.
public sealed record ClusterConfig(
    [property: JsonPropertyName("platform")] string Platform,
    [property: JsonPropertyName("nodes")] int Nodes,
    [property: JsonPropertyName("created_unix")] long CreatedUnix,
    [property: JsonPropertyName("etcd_backup")] bool? EtcdBackup = null,
    [property: JsonPropertyName("state")] string? State = null)
{
    public const string StateNotInitialized = "NOT_INITIALIZED";
    public const string StateToRemove = "TO_REMOVE";

    // Отсутствие state означает Active (arch/s3-clusters/02-keys.md §1).
    [JsonIgnore]
    public bool IsActive => State is null;
}

public sealed record CreateInstanceRequest(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("placement")] PlacementSelector? Placement,
    [property: JsonPropertyName("resources")] NodeResources? Resources);

public sealed record CreateClusterRequest(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("platform")] string Platform,
    [property: JsonPropertyName("instances")] IReadOnlyList<CreateInstanceRequest>? Instances,
    [property: JsonPropertyName("etcdBackup")] bool? EtcdBackup = null);

public sealed record PlacementSelector(
    [property: JsonPropertyName("docker_host")] string? DockerHost = null,
    [property: JsonPropertyName("swarm_node")] string? SwarmNode = null,
    [property: JsonPropertyName("swarm_labels")] IReadOnlyDictionary<string, string>? SwarmLabels = null);

public sealed record NodeResources(
    [property: JsonPropertyName("cpu")] string Cpu,
    [property: JsonPropertyName("mem")] string Mem,
    [property: JsonPropertyName("disk")] string Disk);

public sealed record NodeUsage(
    [property: JsonPropertyName("used_bytes")] long UsedBytes,
    [property: JsonPropertyName("total_bytes")] long TotalBytes,
    [property: JsonPropertyName("updated_unix")] long UpdatedUnix);

public sealed record ClusterAccessKey(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("access_key")] string AccessKey,
    [property: JsonPropertyName("secret_key")] string SecretKey,
    [property: JsonPropertyName("policy")] string Policy);

public sealed record ClusterSecrets(
    [property: JsonPropertyName("root_user")] string RootUser,
    [property: JsonPropertyName("root_password")] string RootPassword,
    [property: JsonPropertyName("access_keys")] IReadOnlyList<ClusterAccessKey>? AccessKeys = null);

// Материал CA кластера и выданная пара инстанса/оркестратора
// (arch/s3-clusters/02-keys.md §1–§2). Приватные ключи доступны только воркеру.
public sealed record ClusterCaMaterial(string Name, string PublicKeyPem, string CaPrivateKeyPem);

public sealed record ClusterIssuedPki(string CertificateJson, string PrivateKeyPem);

// Настройки репликации ownS3 (arch/s3worker/08-operability.md §5).
public sealed class S3WorkerOwnS3Options
{
    public int ReplicationReconcileIntervalSec { get; set; }
}

// Запись /s3worker/portalloc/<C> = {"<I>":{"dns":"s3w-<C>-<I>","s3":9000}}.
public sealed record PortAllocRecord(
    [property: JsonPropertyName("dns")] string Dns,
    [property: JsonPropertyName("s3")] int S3);

// Запись /s3worker/work/<C> (arch/s3-clusters/08-coordination.md §1).
public sealed record WorkJournalRecord(
    [property: JsonPropertyName("op")] string Op,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("updated_unix")] long UpdatedUnix,
    [property: JsonPropertyName("instance")] string? Instance = null,
    [property: JsonPropertyName("last_error")] string? LastError = null);

// Разобранное состояние одного инстанса в домене /s3/clusters/<C>/nodes/<I>/.
public sealed record NodeDomainState
{
    public SettingsReadItem? PlacementItem { get; init; }
    public PlacementSelector? Placement { get; init; }
    public string? PlacementError { get; init; }
    public SettingsReadItem? ResourcesItem { get; init; }
    public NodeResources? Resources { get; init; }
    public string? ResourcesError { get; init; }
    public SettingsReadItem? StateItem { get; init; }
    public string? State { get; init; }
    public string? StateError { get; init; }
    public SettingsReadItem? PlacedOnItem { get; init; }
    public string? PlacedOn { get; init; }
    public string? PlacedOnError { get; init; }
    public SettingsReadItem? UsageItem { get; init; }
    public NodeUsage? Usage { get; init; }
    public string? UsageError { get; init; }
    public SettingsReadItem? PkiItem { get; init; }
    public string? Pki { get; init; }
    public string? PkiError { get; init; }
    public ClusterIssuedPki? PkiIssued { get; init; }
    public string? PkiIssuedError { get; init; }
}

// Проекция домена одного кластера: ключи /s3/clusters/<C>/ и связанные
// ключи /s3worker/<kind>/<C> вместе с их mod_revision/version для RMW.
public sealed record ClusterDomainState
{
    public string Cluster { get; init; } = "";
    public SettingsReadItem? ConfigItem { get; init; }
    public ClusterConfig? Config { get; init; }
    public string? ConfigError { get; init; }
    public SettingsReadItem? SecretsItem { get; init; }
    public ClusterSecrets? Secrets { get; init; }
    public string? SecretsError { get; init; }
    public ClusterCaMaterial? PkiCa { get; init; }
    public string? PkiCaError { get; init; }
    public ClusterIssuedPki? PkiOrchestrator { get; init; }
    public string? PkiOrchestratorError { get; init; }
    public SettingsReadItem? EndpointsItem { get; init; }
    public string? Endpoints { get; init; }
    public string? EndpointsError { get; init; }
    public IReadOnlyList<LinkPair>? Links { get; init; }
    public string? LinksError { get; init; }
    public IReadOnlyList<string>? Denylist { get; init; }
    public string? DenylistError { get; init; }
    public ConnectivityStatus? Connectivity { get; init; }
    public string? ConnectivityError { get; init; }
    public SyncStatus? Sync { get; init; }
    public string? SyncError { get; init; }
    public RequestStamp? ProbeRequest { get; init; }
    public RequestStamp? RotationRequest { get; init; }
    public IReadOnlyDictionary<string, NodeDomainState> Nodes { get; init; }
        = new Dictionary<string, NodeDomainState>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, SettingsReadItem> Items { get; init; }
        = new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal);
    public IReadOnlyList<string> UnknownKeys { get; init; } = [];
}

// Каноническая сериализация и толерантный разбор значений домена.
// Ошибки разбора не содержат тело значения (в нём могут быть секреты).
public static class DomainJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Canonical(object? value) => JsonSerializer.Serialize(value, Options);

    public static Result<T> TryParse<T>(string value)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<T>(value, Options);
            return parsed is null
                ? Result<T>.Failed(new ApplicationException("domain JSON is null"))
                : Result<T>.Success(parsed);
        }
        catch (JsonException e)
        {
            return Result<T>.Failed(new ApplicationException("domain JSON is invalid", e));
        }
    }

    public static string Decode(string valueB64)
        => Encoding.UTF8.GetString(Convert.FromBase64String(valueB64));
}
