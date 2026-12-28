using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.UnitTests.Fakes;

namespace DataCluster.EtcdNode.UnitTests;

// Ручное чтение env ETCDNODE_* (arch/etcdnode/01-agent.md §3): единственный
// источник конфигурации агента; getenv-инъекция — без глобального env.
public class EtcdNodeEnvTests
{
    private static Dictionary<string, string?> Base() => new()
    {
        ["ETCDNODE_ROLE"] = "external",
        ["ETCDNODE_NODE_NAME"] = "etcd1",
        ["ETCDNODE_API_ADVERTISE_URL"] = "https://etcd1:8080",
        ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = "local",
        ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = "unix:///var/run/docker.sock",
        ["ETCDNODE_DOCKER__NETWORK"] = "pgw-contour",
    };

    private static Func<string, string?> Reader(Dictionary<string, string?> env)
        => key => env.TryGetValue(key, out var value) ? value : null;

    [Fact]
    public void Load_MinimalValidEnv_AppliesCanonicalDefaults()
    {
        var o = EtcdNodeEnv.Load(Reader(Base()));

        o.Role.Should().Be(EtcdNodeRole.External);
        o.NodeName.Should().Be("etcd1");
        o.Api.AdvertiseUrl.Should().Be("https://etcd1:8080");
        o.Thresholds.NodeBootSec.Should().Be(100);
        o.Thresholds.NodeDeadSec.Should().Be(300);
        o.Thresholds.HealthIntervalSec.Should().Be(15);
        o.Loops.ScanIntervalSec.Should().Be(5);
        o.Loops.KeepaliveSec.Should().Be(5);
        o.Loops.Watchdog.Enabled.Should().BeTrue();
        o.Loops.Watchdog.Multiplier.Should().Be(2);
        o.Loops.Watchdog.CheckIntervalSec.Should().Be(15);
        o.Snapshots.IntervalMin.Should().Be(60);
        o.Snapshots.MinIntervalSec.Should().Be(5);
        o.Snapshots.RetryIntervalSec.Should().Be(300);
        o.Snapshots.TimeoutSec.Should().Be(30);
        o.Snapshots.RetentionFiles.Should().Be(3);
        o.Snapshots.RetentionObjects.Should().Be(3);
        o.Snapshots.MaintenanceIntervalMin.Should().Be(60);
        o.Docker.Mode.Should().Be("Plain");
        o.Docker.Images.EtcdNode.Should().Be("datacluster/etcdnode:dev");
    }

    [Fact]
    public void Load_FullEnv_ReadsAllSectionsAndSecrets()
    {
        var env = Base();
        env["ETCDNODE_ROLE"] = "seed";
        env["ETCDNODE_NODE_NAME"] = "etcd-seed";
        env["ETCDNODE_API_ADVERTISE_URL"] = "https://etcd-seed:8080";
        env["ETCDNODE_API_TLS_CERT"] = "CERT";
        env["ETCDNODE_API_TLS_KEY"] = "KEY";
        env["ETCDNODE_API_TLS_CLIENT_CA"] = "CA";
        env["ETCDNODE_DOCKER_TLS_CA"] = "DCA";
        env["ETCDNODE_DOCKER_TLS_CERT"] = "DCERT";
        env["ETCDNODE_DOCKER_TLS_KEY"] = "DKEY";
        env["ETCDNODE_DOCKER_SSH_KEY"] = "SKEY";
        env["ETCDNODE_DOCKER_SSH_FINGERPRINT"] = "SHA256:abc";
        env["ETCDNODE_DOCKER__MODE"] = "Plain";
        env["ETCDNODE_DOCKER__IMAGES__ETCD_NODE"] = "img:test";
        env["ETCDNODE_DOCKER__NETWORK"] = "contour-net";
        env["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = "55";
        env["ETCDNODE_THRESHOLDS__NODE_DEAD_SEC"] = "666";
        env["ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC"] = "7";
        env["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"] = "3";
        env["ETCDNODE_LOOPS__KEEPALIVE_SEC"] = "4";
        env["ETCDNODE_LOOPS__WATCHDOG__ENABLED"] = "false";
        env["ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER"] = "5";
        env["ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC"] = "6";
        env["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"] = "11";
        env["ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC"] = "22";
        env["ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN"] = "33";
        env["ETCDNODE_SNAPSHOTS__RETENTION_FILES"] = "44";
        env["ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS"] = "55";
        env["ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC"] = "66";
        env["ETCDNODE_SNAPSHOTS__TIMEOUT_SEC"] = "77";
        env["ETCDNODE_S3_CA_PEM"] = "S3CA";

        var o = EtcdNodeEnv.Load(Reader(env), "/tmp/ca.pem");

        o.Role.Should().Be(EtcdNodeRole.Seed);
        o.S3CaPemPath.Should().Be("/tmp/ca.pem");
        o.S3CaPem.Should().Be("S3CA");
        o.Api.Tls.ServerCertPem.Should().Be("CERT");
        o.Api.Tls.ServerKeyPem.Should().Be("KEY");
        o.Api.Tls.ClientCaPem.Should().Be("CA");
        o.Docker.Tls!.CaPem.Should().Be("DCA");
        o.Docker.Tls.ClientCertPem.Should().Be("DCERT");
        o.Docker.Tls.ClientKeyPem.Should().Be("DKEY");
        o.Docker.Ssh!.KeyPem.Should().Be("SKEY");
        o.Docker.Ssh.FingerprintSha256.Should().Be("SHA256:abc");
        o.Docker.Images.EtcdNode.Should().Be("img:test");
        o.Docker.Network.Should().Be("contour-net");
        o.Thresholds.NodeBootSec.Should().Be(55);
        o.Thresholds.NodeDeadSec.Should().Be(666);
        o.Thresholds.HealthIntervalSec.Should().Be(7);
        o.Loops.ScanIntervalSec.Should().Be(3);
        o.Loops.KeepaliveSec.Should().Be(4);
        o.Loops.Watchdog.Enabled.Should().BeFalse();
        o.Loops.Watchdog.Multiplier.Should().Be(5);
        o.Loops.Watchdog.CheckIntervalSec.Should().Be(6);
        o.Snapshots.IntervalMin.Should().Be(11);
        o.Snapshots.MinIntervalSec.Should().Be(22);
        o.Snapshots.MaintenanceIntervalMin.Should().Be(33);
        o.Snapshots.RetentionFiles.Should().Be(44);
        o.Snapshots.RetentionObjects.Should().Be(55);
        o.Snapshots.RetryIntervalSec.Should().Be(66);
        o.Snapshots.TimeoutSec.Should().Be(77);
    }

    [Theory]
    [InlineData("ETCDNODE_ROLE", null)]
    [InlineData("ETCDNODE_ROLE", "worker")]
    [InlineData("ETCDNODE_API_ADVERTISE_URL", "http://etcd1:8080")]
    [InlineData("ETCDNODE_LOOPS__SCAN_INTERVAL_SEC", "0")]
    [InlineData("ETCDNODE_SNAPSHOTS__INTERVAL_MIN", "0")]
    [InlineData("ETCDNODE_SNAPSHOTS__RETENTION_FILES", "2")]
    [InlineData("ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS", "0")]
    public void Load_InvalidValue_FailFast(string key, string? value)
    {
        var env = Base();
        if (value is null) env.Remove(key); else env[key] = value;
        // http advertise допустим только при AllowInsecureHttp=true
        if (key == "ETCDNODE_API_ADVERTISE_URL") env.Remove("ETCDNODE_API_TLS_ALLOW_INSECURE_HTTP");

        var act = () => EtcdNodeEnv.Load(Reader(env));
        act.Should().Throw<InvalidOperationException>().WithMessage($"*{key}*");
    }

    [Fact]
    public void Load_RetentionFiles_AboveRetentionObjects_FailFast()
    {
        var env = Base();
        env["ETCDNODE_SNAPSHOTS__RETENTION_FILES"] = "4";
        env["ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS"] = "3";

        var act = () => EtcdNodeEnv.Load(Reader(env));
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ETCDNODE_SNAPSHOTS__RETENTION_FILES*");
    }

    [Fact]
    public void Load_AllowInsecureHttp_AllowsHttpAdvertiseOnly()
    {
        var env = Base();
        env["ETCDNODE_API_ADVERTISE_URL"] = "http://localhost:8080";
        env["ETCDNODE_API_TLS_ALLOW_INSECURE_HTTP"] = "true";
        EtcdNodeEnv.Load(Reader(env)).Api.Tls.AllowInsecureHttp.Should().BeTrue();
    }

    // Новые env задачи 4: внутренний клиентский серт (09 §3) + временный CA
    // бутстрапа (09 §4).
    [Fact]
    public void Load_ApiTlsClientCertKey_And_BootstrapCaPem_Parsed()
    {
        var env = Base();
        env["ETCDNODE_API_TLS_CLIENT_CERT"] = "CLIENT-CERT";
        env["ETCDNODE_API_TLS_CLIENT_KEY"] = "CLIENT-KEY";
        env["ETCDNODE_BOOTSTRAP_CA_PEM"] = "BOOTSTRAP-CA";
        var options = EtcdNodeEnv.Load(Reader(env));

        options.Api.Tls.ClientCertPem.Should().Be("CLIENT-CERT");
        options.Api.Tls.ClientKeyPem.Should().Be("CLIENT-KEY");
        options.Api.Tls.BootstrapCaPem.Should().Be("BOOTSTRAP-CA");
    }

    [Fact]
    public void Load_DockerTopology_PlainsSingleHostAndSwarmManager()
    {
        var twoHosts = Base();
        twoHosts["ETCDNODE_DOCKER__HOSTS__1__NAME"] = "remote";
        twoHosts["ETCDNODE_DOCKER__HOSTS__1__ENDPOINT"] = "tcp://remote:2376";
        var actPlain = () => EtcdNodeEnv.Load(Reader(twoHosts));
        actPlain.Should().Throw<InvalidOperationException>().WithMessage("*ETCDNODE_DOCKER*");

        var swarm = Base();
        swarm["ETCDNODE_DOCKER__MODE"] = "Swarm";
        swarm["ETCDNODE_DOCKER__SWARM_MANAGER"] = "tcp://mgr:2376";
        EtcdNodeEnv.Load(Reader(swarm)).Docker.Mode.Should().Be("Swarm");
        swarm.Remove("ETCDNODE_DOCKER__SWARM_MANAGER");
        var actSwarm = () => EtcdNodeEnv.Load(Reader(swarm));
        actSwarm.Should().Throw<InvalidOperationException>().WithMessage("*ETCDNODE_DOCKER*");
    }

    // Битое числовое значение — дефолт Int-fallback (существующая семантика),
    // невалидный собранный набор ловит Load.
    [Fact]
    public void Load_BitNumeric_UsesDefault()
    {
        var env = Base();
        env["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"] = "abc";
        EtcdNodeEnv.Load(Reader(env)).Snapshots.IntervalMin.Should().Be(60);
    }

    // Host-публикаций нет (arch/etcdnode/04-placement.md): шаблон env
    // managed-узла не несёт диапазона портов и host-advertise — ни один
    // ключ возвращён быть не должен (негативный ассерт против возврата).
    [Fact]
    public void SeedSettings_AdminPanel_N3_WritesDeclarationAndEndpoints()
    {
        var env = Base();
        env["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"] = "$sha256$hash";
        env["ETCDNODE_ADMINPANEL__TLS__CERT"] = "PANEL-CERT";
        env["ETCDNODE_ADMINPANEL__TLS__KEY"] = "PANEL-KEY";
        var options = EtcdNodeEnv.Load(Reader(env));

        var settings = EtcdNodeEnv.BuildSeedSettings(options, declaredNodes: 3);
        var servicePrefix = $"{SettingsKeys.ServicesPrefix}adminpanel/";

        settings.Keys.Count(k => k.StartsWith(servicePrefix, StringComparison.Ordinal)).Should().Be(5,
            "только пять ключей декларации; API-входные точки объявляет seed позже из /etcd/nodes/used/");
        settings[SettingsKeys.ServiceImage("adminpanel")].Should().Be("datacluster/adminpanel:dev");
        settings[SettingsKeys.ServiceCount("adminpanel")].Should().Be("1");
        settings[SettingsKeys.ServicePortContainer("adminpanel", 0)].Should().Be("8080");
        settings[SettingsKeys.ServicePortHost("adminpanel", 0)].Should().Be("7080");
        settings[SettingsKeys.ServiceApiClient("adminpanel")].Should().Be("true");
        // Предсказуемых endpoint-енвов на bootstrap нет (00-etcd-contract.md §6.1):
        // имена managed-узлов случайные, их объявляет seed в SeedLifecycleProcess.
        settings.Keys.Should().NotContain(k => k.StartsWith(
            SettingsKeys.ServiceEnv("adminpanel", "ADMINPANEL_API__ENDPOINTS__"), StringComparison.Ordinal));
    }

    [Fact]
    public void SeedSettings_N0_DoesNotWriteServiceDeclaration_LogsReason()
    {
        var logger = new CapturingLogger<EtcdNodeEnvTests>();
        var settings = EtcdNodeEnv.BuildSeedSettings(
            EtcdNodeEnv.Load(Reader(Base())), declaredNodes: 0, logger);

        settings.Keys.Should().NotContain(k =>
            k.StartsWith($"{SettingsKeys.ServicesPrefix}adminpanel/", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning
            && e.Message.Contains("панель не объявляется: нет managed endpoints"));
    }

    [Fact]
    public void SeedSettings_NoDeclaredNodes_DoesNotWriteDeclaration()
    {
        var settings = EtcdNodeEnv.BuildSeedSettings(EtcdNodeEnv.Load(Reader(Base())), declaredNodes: null);

        settings.Keys.Should().NotContain(k =>
            k.StartsWith(SettingsKeys.ServicesPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void SeedSettings_AdminPanelAuthAndTls_OnlyWhenEnvSet()
    {
        var withoutSecrets = EtcdNodeEnv.Load(Reader(Base()));
        EtcdNodeEnv.BuildSeedSettings(withoutSecrets, declaredNodes: 3).Should().NotContainKeys(
            SettingsKeys.AdminPanelPasswordHash,
            SettingsKeys.AdminPanelTlsCert,
            SettingsKeys.AdminPanelTlsKey);

        var env = Base();
        env["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"] = "$sha256$hash";
        env["ETCDNODE_ADMINPANEL__TLS__CERT"] = "PANEL-CERT";
        env["ETCDNODE_ADMINPANEL__TLS__KEY"] = "PANEL-KEY";
        var withSecrets = EtcdNodeEnv.Load(Reader(env));
        var settings = EtcdNodeEnv.BuildSeedSettings(withSecrets, declaredNodes: 3);
        settings[SettingsKeys.AdminPanelPasswordHash].Should().Be("$sha256$hash");
        settings[SettingsKeys.AdminPanelTlsCert].Should().Be("PANEL-CERT");
        settings[SettingsKeys.AdminPanelTlsKey].Should().Be("PANEL-KEY");
    }

    [Fact]
    public void SeedSettings_EmptyAdminPanelSecrets_AreNotWritten()
    {
        var env = Base();
        env["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"] = "";
        env["ETCDNODE_ADMINPANEL__TLS__CERT"] = " ";
        var options = EtcdNodeEnv.Load(Reader(env));

        var settings = EtcdNodeEnv.BuildSeedSettings(options, declaredNodes: 3);
        settings.Should().NotContainKey(SettingsKeys.AdminPanelPasswordHash);
        settings.Should().NotContainKey(SettingsKeys.AdminPanelTlsCert);
    }

    [Fact]
    public void RenderAgentEnv_NoPortRangeAndAdvertisedHostKeys()
    {
        var env = EtcdNodeEnv.RenderAgentEnv(EtcdNodeEnv.Load(Reader(Base())));

        env.Keys.Should().NotContain(k =>
            k.StartsWith("ETCDNODE_DOCKER__PORT_RANGE", StringComparison.Ordinal));
        env.Should().NotContainKey("ETCDNODE_DOCKER__ADVERTISED_HOST");
    }

    [Fact]
    public void BuildSeedSettings_GeneratesS3WorkerEtcdBackupPair()
    {
        var logger = new CapturingLogger<EtcdNodeEnvTests>();
        var settings = EtcdNodeEnv.BuildSeedSettings(
            EtcdNodeEnv.Load(Reader(Base())), declaredNodes: 3, logger);

        var access = settings[SettingsKeys.S3WorkerEtcdBackupAccessKey];
        var secret = settings[SettingsKeys.S3WorkerEtcdBackupSecretKey];
        access.Should().MatchRegex("^[0-9a-f]{32}$");
        secret.Should().MatchRegex("^[0-9a-f]{32}$");
        access.Should().NotBe(secret, "два независимых 16-байтовых CSPRNG-секрета");
        logger.Messages.Should().NotContain(m =>
            m.Contains(access, StringComparison.Ordinal)
            || m.Contains(secret, StringComparison.Ordinal));
    }
}
