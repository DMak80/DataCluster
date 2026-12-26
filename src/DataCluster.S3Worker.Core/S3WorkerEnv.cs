using DataCluster.Shared.Core;
using DataCluster.Shared.Tls;

namespace DataCluster.S3Worker.Core;

// Конфигурация старта воркера из env контейнера (arch/s3worker/processes/i-worker-startup.md
// §1–§2): клиентская PEM-пара и CA, спец-пара etcd-backup, адреса discovery EtcdNode,
// имя экземпляра и advertise-адрес. Значения PEM и секретов не логируются.
public sealed record S3WorkerOptions(
    string ClientCertPem,
    string ClientKeyPem,
    string ClientCaPem,
    string EtcdBackupAccessKey,
    string EtcdBackupSecretKey,
    IReadOnlyList<string> EtcdNodes,
    string Instance,
    string AdvertiseUrl);

// Группы эффективного конфига (arch/s3worker/08-operability.md §5) для
// read-only GET /api/config (arch/s3worker/07-api.md:43): без TLS/секретов/endpoints.
public sealed record S3WorkerThresholds(
    int NodeBootSec, int NodeDeadSec, int HealthIntervalSec, int SyncIntervalSec, int SyncMaxPages);

public sealed record S3WorkerWatchdog(
    bool Enabled, int Multiplier, int CheckIntervalSec, int StopDelaySec);

public sealed record S3WorkerLoops(
    int ScanIntervalSec, int KeepaliveSec, int ErrorDelayMs, int SnapshotIntervalMin,
    S3WorkerWatchdog Watchdog);

public sealed record S3WorkerParallelism(int MaxClusters);

public static class S3WorkerEnv
{
    public const string ClientCertEnv = "S3WORKER_API__TLS__CLIENT_CERT";
    public const string ClientKeyEnv = "S3WORKER_API__TLS__CLIENT_KEY";
    public const string ClientCaEnv = "S3WORKER_API__TLS__CLIENT_CA_PEM";
    public const string EtcdBackupAccessKeyEnv = "S3W_ETCD_BACKUP_ACCESSKEY";
    public const string EtcdBackupSecretKeyEnv = "S3W_ETCD_BACKUP_SECRETKEY";
    public const string EtcdNodesEnv = "S3WORKER_API__ETCD_NODES";
    public const string InstanceEnv = "S3WORKER_API__INSTANCE";
    public const string AdvertiseUrlEnv = "S3WORKER_API__ADVERTISE_URL";
    public const string DefaultEtcdNode = "https://etcd-seed:8080";

    public static Result<S3WorkerOptions> Load(Func<string, string?> getenv)
    {
        var certPem = getenv(ClientCertEnv);
        var keyPem = getenv(ClientKeyEnv);
        var caPem = getenv(ClientCaEnv);
        if (string.IsNullOrWhiteSpace(certPem) || string.IsNullOrWhiteSpace(keyPem)
            || string.IsNullOrWhiteSpace(caPem)
            || !TryLoadPemPair(certPem, keyPem) || !TryLoadPem(caPem))
        {
            return Result<S3WorkerOptions>.Failed(new ApplicationException(
                "S3WORKER_API__TLS__CLIENT_CERT/KEY/CA_PEM is required or invalid PEM"));
        }

        var accessKey = Trimmed(getenv(EtcdBackupAccessKeyEnv));
        var secretKey = Trimmed(getenv(EtcdBackupSecretKeyEnv));
        if ((accessKey is null) != (secretKey is null))
        {
            return Result<S3WorkerOptions>.Failed(new ApplicationException(
                "S3W_ETCD_BACKUP_* half pair is not allowed"));
        }

        var nodesRaw = Trimmed(getenv(EtcdNodesEnv));
        string[] nodes = nodesRaw is null
            ? [DefaultEtcdNode]
            : nodesRaw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (nodes.Length == 0 || nodes.Any(n => !IsHttpsUrl(n)))
        {
            return Result<S3WorkerOptions>.Failed(new ApplicationException(
                "S3WORKER_API__ETCD_NODES must be a ';'-separated list of https URLs with host"));
        }

        var instance = Trimmed(getenv(InstanceEnv)) ?? Environment.MachineName;
        var advertiseRaw = Trimmed(getenv(AdvertiseUrlEnv));
        var advertiseUrl = advertiseRaw ?? $"https://{instance}:8080";
        if (!IsHttpsUrl(advertiseUrl))
        {
            return Result<S3WorkerOptions>.Failed(new ApplicationException(
                "S3WORKER_API__ADVERTISE_URL must be an https URL with host"));
        }

        return Result<S3WorkerOptions>.Success(new S3WorkerOptions(
            certPem, keyPem, caPem, accessKey ?? string.Empty, secretKey ?? string.Empty,
            nodes, instance, advertiseUrl));
    }

    public static bool IsHttpsUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrEmpty(uri.Host);

    private static string? Trimmed(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool TryLoadPemPair(string certPem, string keyPem)
    {
        try
        {
            using var pair = TlsMaterial.LoadPemPair(certPem, keyPem);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryLoadPem(string caPem)
    {
        try
        {
            using var ca = TlsMaterial.LoadPem(caPem);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
