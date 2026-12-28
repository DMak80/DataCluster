namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Ключи ветки /settings/** — конфигурация контура
/// (arch/etcdnode/00-etcd-contract.md §5). Значения — строки, один параметр —
/// один ключ; состав дефолтов значений — канон 01-agent.md §3 (source of
/// truth значений — 00, не этот класс: тут только имена ключей).</summary>
public static class SettingsKeys
{
    public const string Prefix = "/settings/";

    public const string Mode = Prefix + "mode";
    public const string SwarmPrefix = Prefix + "swarm/"; // задел на будущее (не реализуется)

    public const string ServicesPrefix = Prefix + "services/";
    public const string AdminPanelPrefix = Prefix + "adminpanel/";
    public const string AdminPanelPasswordHash = AdminPanelPrefix + "auth/passwordHash";
    public const string AdminPanelTlsCert = AdminPanelPrefix + "tls/cert";
    public const string AdminPanelTlsKey = AdminPanelPrefix + "tls/key";

    public const string DockerNetwork = Prefix + "docker/network";
    public const string DockerImage = Prefix + "docker/image";
    public const string DockerTlsCa = Prefix + "docker/tls/ca";
    public const string DockerTlsCert = Prefix + "docker/tls/cert";
    public const string DockerTlsKey = Prefix + "docker/tls/key";
    public const string DockerSshKey = Prefix + "docker/ssh/key";
    public const string DockerSshFingerprint = Prefix + "docker/ssh/fingerprint";
    public static string DockerHostName(int i) => $"{Prefix}docker/hosts/{i}/name";
    public static string DockerHostEndpoint(int i) => $"{Prefix}docker/hosts/{i}/endpoint";

    public const string ThresholdsNodeBootSec = Prefix + "etcdnode/thresholds/nodeBootSec";
    public const string ThresholdsNodeDeadSec = Prefix + "etcdnode/thresholds/nodeDeadSec";
    public const string ThresholdsHealthIntervalSec = Prefix + "etcdnode/thresholds/healthIntervalSec";

    /// <summary>16-битный идентификатор установки (4 строчных hex), генерируется
    /// seed-контейнером при старте, txn NotExists, env-фоллбека нет
    /// (arch/etcdnode/00-etcd-contract.md §5).</summary>
    public const string InstallationId = Prefix + "etcdnode/installationId";

    public const string LoopsScanIntervalSec = Prefix + "etcdnode/loops/scanIntervalSec";
    public const string LoopsKeepaliveSec = Prefix + "etcdnode/loops/keepaliveSec";
    public const string LoopsWatchdogEnabled = Prefix + "etcdnode/loops/watchdog/enabled";
    public const string LoopsWatchdogMultiplier = Prefix + "etcdnode/loops/watchdog/multiplier";
    public const string LoopsWatchdogCheckIntervalSec = Prefix + "etcdnode/loops/watchdog/checkIntervalSec";

    public const string SnapshotsIntervalMin = Prefix + "etcdnode/snapshots/intervalMin";
    public const string SnapshotsMinIntervalSec = Prefix + "etcdnode/snapshots/minIntervalSec";
    public const string SnapshotsRetryIntervalSec = Prefix + "etcdnode/snapshots/retryIntervalSec";
    public const string SnapshotsTimeoutSec = Prefix + "etcdnode/snapshots/timeoutSec";
    public const string SnapshotsRetentionFiles = Prefix + "etcdnode/snapshots/retentionFiles";
    public const string SnapshotsRetentionObjects = Prefix + "etcdnode/snapshots/retentionObjects";
    public const string SnapshotsMaintenanceIntervalMin = Prefix + "etcdnode/snapshots/maintenanceIntervalMin";

    /// <summary>Опциональный ключ: доверие CA https-цели S3-слепков; ключа нет
    /// = «CA не задан» (дефолта нет). Seed пишет только при заданном env
    /// ETCDNODE_S3_CA_PEM (arch/etcdnode/00-etcd-contract.md §5).</summary>
    public const string S3CaPem = Prefix + "etcdnode/s3/caPem";

    // Пороги живости воркеров (arch/etcdnode/00-etcd-contract.md §5,
    // processes/enums.md §10): 0 < activeSec < unreachableSec.
    public const string WorkersActiveSec = Prefix + "etcdnode/workers/activeSec";
    public const string WorkersUnreachableSec = Prefix + "etcdnode/workers/unreachableSec";

    // Декларации управляемых сервисов (arch/etcdnode/00-etcd-contract.md §6):
    // только имена ключей; правила парсинга — ServiceCatalogParser.
    public static string ServiceImage(string name) => $"{ServicesPrefix}{name}/image";
    public static string ServiceCount(string name) => $"{ServicesPrefix}{name}/count";
    public static string ServicePortContainer(string name, int i)
        => $"{ServicesPrefix}{name}/ports/{i}/container";
    public static string ServicePortHost(string name, int i)
        => $"{ServicesPrefix}{name}/ports/{i}/host";
    public static string ServiceEnv(string name, string key)
        => $"{ServicesPrefix}{name}/env/{key}";
    public static string ServiceApiClient(string name) => $"{ServicesPrefix}{name}/api-client";

    /// <summary>Спец-пара etcd-backup кластера S3Worker: полупара — fail-fast
    /// старта, чтение через панель маскируется полностью
    /// (arch/etcdnode/00-etcd-contract.md §1, 09-api-sections.md §5,
    /// spec.md §6.2).</summary>
    public const string S3WorkerEtcdBackupPrefix = Prefix + "s3worker/etcd-backup/";
    public const string S3WorkerEtcdBackupAccessKey = S3WorkerEtcdBackupPrefix + "accesskey";
    public const string S3WorkerEtcdBackupSecretKey = S3WorkerEtcdBackupPrefix + "secretkey";

    /// <summary>Имя per-install бакета S3Worker (значение <c>etcd_&lt;i&gt;</c>):
    /// лидер EtcdNode пишет ключ «ключа нет» при создании S3Worker, воркер
    /// читает его через канал 3 (arch/etcdnode/00-etcd-contract.md §1, §5,
    /// arch/etcdnode/11-workers.md §5).</summary>
    public const string S3WorkerBucket = Prefix + "s3worker/bucket";
}
