using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Спецификация seed-контейнера etcd-seed (arch/startup-panel/03-startup-process.md
/// шаг 6): ETCD_ARGS new-кластера (по образцу EtcdNodeSpecBuilder), роль seed,
/// ВСЕ настройки ETCDNODE_* из StartupDefaults (панель — источник дефолтов,
/// draft.md §2.23), docker-транспорт Plain через docker.sock, TLS PEM env
/// (ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA, draft.md §2.3), сеть из формы,
/// docker.sock bind, временные тома данных/слепков; единственная host-публикация —
/// API seed только на loopback с эфемерным портом.</summary>
public static class SeedSpecBuilder
{
    public const string SeedName = "etcd-seed";
    public const string SeedDataVolume = "etcd-seed-data";
    public const string SeedSnapshotsVolume = "etcd-seed-snapshots";
    public const int ApiContainerPort = 8080;
    public const string BootstrapHostIp = "127.0.0.1";

    /// <summary>Собрать env seed-контейнера (полный перечень ETCDNODE_*).</summary>
    public static IReadOnlyDictionary<string, string> BuildEnv(
        StartupParameters parameters, Tls.TlsPackage tls, Tls.BootstrapTlsPackage bootstrap)
    {
        var internalClientCert = tls.InternalClientCertPem
            ?? throw new ApplicationException("TLS runtime package incomplete: InternalClientCertPem is missing");
        var internalClientKey = tls.InternalClientKeyPem
            ?? throw new ApplicationException("TLS runtime package incomplete: InternalClientKeyPem is missing");
        ArgumentNullException.ThrowIfNull(bootstrap);

        // ETCD_ARGS new-кластера: seed — первый etcd сети (адресация по DNS-именам,
        // arch/etcdnode/04-placement.md); флаги квот/таймингов — 1:1 с managed-узлами.
        var args = new List<string>
        {
            "--name=etcd-seed",
            "--data-dir=/etcd-data",
            "--listen-peer-urls=http://0.0.0.0:2380",
            "--listen-client-urls=http://0.0.0.0:2379",
            "--initial-advertise-peer-urls=http://etcd-seed:2380",
            "--advertise-client-urls=http://etcd-seed:2379",
            "--initial-cluster=etcd-seed=http://etcd-seed:2380",
            "--initial-cluster-state=new",
            "--heartbeat-interval=250",
            "--election-timeout=2000",
            "--auto-compaction-retention=1",
            "--quota-backend-bytes=8589934592",
        };

        // Runtime-обязательства: ключ CA и панельный TLS заполняются шагом
        // tls-settings; null не допускается (env без них бесполезен).
        var caKeyPem = tls.CaKeyPem
            ?? throw new ApplicationException("TLS runtime package incomplete: CaKeyPem is missing");
        var panelCertPem = tls.PanelCertPem
            ?? throw new ApplicationException("TLS runtime package incomplete: PanelCertPem is missing");
        var panelKeyPem = tls.PanelKeyPem
            ?? throw new ApplicationException("TLS runtime package incomplete: PanelKeyPem is missing");

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ETCD_ARGS"] = string.Join(' ', args),

            // Роль/идентичность: имя узла и advertise-URL API фиксированы seed'ом.
            ["ETCDNODE_ROLE"] = "seed",
            ["ETCDNODE_NODE_NAME"] = SeedName,
            ["ETCDNODE_API_ADVERTISE_URL"] = $"https://{SeedName}:8080",
            ["ETCDNODE_NODES"] = parameters.NodeCount.ToString(
                System.Globalization.CultureInfo.InvariantCulture),

            // Пороги (thresholds).
            ["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = StartupDefaults.ThresholdsNodeBootSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_THRESHOLDS__NODE_DEAD_SEC"] = StartupDefaults.ThresholdsNodeDeadSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC"] = StartupDefaults.ThresholdsHealthIntervalSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),

            // Циклы (loops) + watchdog.
            ["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"] = StartupDefaults.LoopsScanIntervalSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_LOOPS__KEEPALIVE_SEC"] = StartupDefaults.LoopsKeepaliveSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_LOOPS__WATCHDOG__ENABLED"] = StartupDefaults.LoopsWatchdogEnabled
                ? "true" : "false",
            ["ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER"] = StartupDefaults.LoopsWatchdogMultiplier.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC"] = StartupDefaults.LoopsWatchdogCheckIntervalSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),

            // Слепки (snapshots).
            ["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"] = StartupDefaults.SnapshotsIntervalMin.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC"] = StartupDefaults.SnapshotsMinIntervalSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC"] = StartupDefaults.SnapshotsRetryIntervalSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_SNAPSHOTS__TIMEOUT_SEC"] = StartupDefaults.SnapshotsTimeoutSec.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_SNAPSHOTS__RETENTION_FILES"] = StartupDefaults.SnapshotsRetentionFiles.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS"] = StartupDefaults.SnapshotsRetentionObjects.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN"] = StartupDefaults.SnapshotsMaintenanceIntervalMin.ToString(
                System.Globalization.CultureInfo.InvariantCulture),

            // Docker-транспорт Plain: сеть и образ, host — локальный docker.sock.
            ["ETCDNODE_DOCKER__MODE"] = "Plain",
            ["ETCDNODE_DOCKER__NETWORK"] = parameters.Network,
            ["ETCDNODE_DOCKER__IMAGES__ETCD_NODE"] = StartupDefaults.Image,
            ["DC_IMAGE_TAG"] = StartupDefaults.ImageTag,
            ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = StartupDefaults.PlainHostName,
            ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = StartupDefaults.PlainHostEndpoint,

            // TLS API: PEM многострочными значениями env (*_PATH для seed не годятся —
            // managed-узлам каталог /tls недоступен, draft.md §2.3).
            ["ETCDNODE_API_TLS_CERT"] = tls.ServerCertPem,
            ["ETCDNODE_API_TLS_KEY"] = tls.ServerKeyPem,
            ["ETCDNODE_API_TLS_CLIENT_CA"] = tls.CaPem,
            ["ETCDNODE_BOOTSTRAP_CA_PEM"] = bootstrap.BootstrapCaCertPem,
            ["ETCDNODE_API_TLS_CLIENT_CERT"] = internalClientCert,
            ["ETCDNODE_API_TLS_CLIENT_KEY"] = internalClientKey,

            // Adminpanel: ключ CA, хэш пароля (пароль сам не передаётся) и
            // самоподписанный HTTPS-серт панели (etcdnode/00-etcd-contract.md §6.1/§7).
            ["ETCDNODE_API_TLS_CLIENT_CA_KEY"] = caKeyPem,
            ["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"] = PasswordHasher.Compute(
                parameters.Password, parameters.Network),
            ["ETCDNODE_ADMINPANEL__TLS__CERT"] = panelCertPem,
            ["ETCDNODE_ADMINPANEL__TLS__KEY"] = panelKeyPem,
        };
    }

    /// <summary>Спека seed-контейнера с уже готовым env (панель собирает env
    /// на шаге tls-settings; повторная сборка на seed-create запрещена):
    /// сеть из формы, docker.sock bind, временные тома (данные + слепки),
    /// hostname = имени, единственная публикация API 8080 только на host loopback
    /// 127.0.0.1 с эфемерным портом, RestartPolicy "no", Cmd пуст
    /// (CMD образа — supervisord).</summary>
    public static ContainerSpec BuildSpec(
        StartupParameters parameters,
        Tls.TlsPackage tls,
        IReadOnlyDictionary<string, string> env)
    {
        var binds = new List<string> { "/var/run/docker.sock:/var/run/docker.sock" };
        return new ContainerSpec(
            Image: StartupDefaults.Image,
            Ports: [new PortMap(ApiContainerPort, HostPort: 0, HostIp: BootstrapHostIp)],
            Hostname: SeedName,
            Env: env,
            Cmd: null,
            ResetEntrypoint: false,
            VolumeName: SeedDataVolume,
            VolumeDest: "/etcd-data",
            SnapshotsVolumeName: SeedSnapshotsVolume,
            SnapshotsVolumeDest: "/snapshots",
            Binds: binds,
            Network: parameters.Network,
            NetworkAliases: [SeedName],
            RestartPolicy: "no");
    }

    /// <summary>Спека seed-контейнера с env, собранным из TLS-пакета и
    /// бутстрап-материала (совместимый API вне оркестратора).</summary>
    public static ContainerSpec BuildSpec(
        StartupParameters parameters, Tls.TlsPackage tls, Tls.BootstrapTlsPackage bootstrap)
        => BuildSpec(parameters, tls, BuildEnv(parameters, tls, bootstrap));
}
