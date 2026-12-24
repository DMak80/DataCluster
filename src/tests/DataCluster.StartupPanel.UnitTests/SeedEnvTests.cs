// Env seed-контейнера: все ключи ETCDNODE_*, N, TLS PEM; спека контейнера —
// единственная host-публикация — API seed 8080 только на `127.0.0.1` с эфемерным портом, сеть из формы, docker.sock bind (arch/startup-panel/03 §3 шаг 6).
public class SeedEnvTests
{
    private static readonly TlsPackage Tls = new(
        "CA-PEM", "SERVER-CRT", "SERVER-KEY", "CLIENT-CRT", "CLIENT-KEY", "CA-KEY", "PANEL-CRT", "PANEL-KEY",
        "INTERNAL-CERT", "INTERNAL-KEY");
    private static readonly BootstrapTlsPackage Bootstrap = new(
        "BOOTSTRAP-CA", "BOOTSTRAP-CA-KEY", "TEMP-CLIENT-CERT", "TEMP-CLIENT-KEY");
    private static readonly StartupParameters PasswordParameters = new() { Network = "dc-net", NodeCount = 5, Password = "secret", EtcdPassword = "etcd-secret" };
    private static readonly StartupParameters Parameters = new() { Network = "dc-net", NodeCount = 5 };

    [Fact]
    public void Env_ContainsIdentityAndSeedFlags()
    {
        var env = SeedSpecBuilder.BuildEnv(Parameters, Tls, Bootstrap);

        env["ETCDNODE_ROLE"].Should().Be("seed");
        env["ETCDNODE_NODE_NAME"].Should().Be("etcd-seed");
        env["ETCDNODE_API_ADVERTISE_URL"].Should().Be("https://etcd-seed:8080");
        env["ETCDNODE_NODES"].Should().Be("5");
    }

    [Fact]
    public void EtcdArgs_IsNewCluster()
    {
        var args = SeedSpecBuilder.BuildEnv(Parameters, Tls, Bootstrap)["ETCD_ARGS"];

        args.Should().Contain("--name=etcd-seed");
        args.Should().Contain("--initial-cluster-state=new");
        args.Should().Contain("--initial-cluster=etcd-seed=http://etcd-seed:2380");
        args.Should().Contain("--data-dir=/etcd-data");
    }

    [Fact]
    public void Env_ContainsAllCanonDefaults()
    {
        var env = SeedSpecBuilder.BuildEnv(Parameters, Tls, Bootstrap);

        env["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"].Should().Be(StartupDefaults.ThresholdsNodeBootSec.ToString());
        env["ETCDNODE_THRESHOLDS__NODE_DEAD_SEC"].Should().Be(StartupDefaults.ThresholdsNodeDeadSec.ToString());
        env["ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC"].Should().Be(StartupDefaults.ThresholdsHealthIntervalSec.ToString());
        env["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"].Should().Be(StartupDefaults.LoopsScanIntervalSec.ToString());
        env["ETCDNODE_LOOPS__KEEPALIVE_SEC"].Should().Be(StartupDefaults.LoopsKeepaliveSec.ToString());
        env["ETCDNODE_LOOPS__WATCHDOG__ENABLED"].Should().Be("true");
        env["ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER"].Should().Be(StartupDefaults.LoopsWatchdogMultiplier.ToString());
        env["ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC"].Should().Be(StartupDefaults.LoopsWatchdogCheckIntervalSec.ToString());
        env["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"].Should().Be(StartupDefaults.SnapshotsIntervalMin.ToString());
        env["ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC"].Should().Be(StartupDefaults.SnapshotsMinIntervalSec.ToString());
        env["ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC"].Should().Be(StartupDefaults.SnapshotsRetryIntervalSec.ToString());
        env["ETCDNODE_SNAPSHOTS__TIMEOUT_SEC"].Should().Be(StartupDefaults.SnapshotsTimeoutSec.ToString());
        env["ETCDNODE_SNAPSHOTS__RETENTION_FILES"].Should().Be(StartupDefaults.SnapshotsRetentionFiles.ToString());
        env["ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS"].Should().Be(StartupDefaults.SnapshotsRetentionObjects.ToString());
        env["ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN"].Should().Be(StartupDefaults.SnapshotsMaintenanceIntervalMin.ToString());
    }

    [Fact]
    public void Env_ContainsDockerTransportWithSocketHost()
    {
        var env = SeedSpecBuilder.BuildEnv(Parameters, Tls, Bootstrap);

        env["ETCDNODE_DOCKER__MODE"].Should().Be("Plain");
        env["ETCDNODE_DOCKER__NETWORK"].Should().Be("dc-net");
        env["ETCDNODE_DOCKER__IMAGES__ETCD_NODE"].Should().Be(StartupDefaults.Image);
        env["ETCDNODE_DOCKER__HOSTS__0__NAME"].Should().Be("local");
        env["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"].Should().Be("unix:///var/run/docker.sock");
    }

    [Fact]
    public void Env_CarriesTlsPem()
    {
        var env = SeedSpecBuilder.BuildEnv(Parameters, Tls, Bootstrap);

        env["ETCDNODE_API_TLS_CERT"].Should().Be("SERVER-CRT");
        env["ETCDNODE_API_TLS_KEY"].Should().Be("SERVER-KEY");
        env["ETCDNODE_API_TLS_CLIENT_CA"].Should().Be("CA-PEM");
    }

    [Fact]
    public void Env_ContainsPasswordHash()
    {
        var env = SeedSpecBuilder.BuildEnv(PasswordParameters, Tls, Bootstrap);
        env["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"].Should()
            .Be(PasswordHasher.Compute(PasswordParameters.Password, PasswordParameters.Network));
    }

    [Fact]
    public void Env_DoesNotContainPlainPassword()
    {
        var env = SeedSpecBuilder.BuildEnv(PasswordParameters, Tls, Bootstrap);
        env.Values.Should().NotContain("secret");
        env.Keys.Should().NotContain("ETCDNODE_ADMINPANEL__AUTH__PASSWORD");
        env.Values.Should().NotContain("etcd-secret");
        env.Keys.Should().NotContain(k => k.Contains("ETCD_PASSWORD", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Env_ContainsCaKeyAndPanelTls()
    {
        var env = SeedSpecBuilder.BuildEnv(PasswordParameters, Tls, Bootstrap);

        env["ETCDNODE_API_TLS_CLIENT_CA_KEY"].Should().Be("CA-KEY");
        env["ETCDNODE_ADMINPANEL__TLS__CERT"].Should().Be("PANEL-CRT");
        env["ETCDNODE_ADMINPANEL__TLS__KEY"].Should().Be("PANEL-KEY");
    }

    [Fact]
    public void Env_CarriesBootstrapCaAndInternalClientCert_NotBootstrapPrivateMaterial()
    {
        var env = SeedSpecBuilder.BuildEnv(PasswordParameters, Tls, Bootstrap);

        env["ETCDNODE_BOOTSTRAP_CA_PEM"].Should().Be("BOOTSTRAP-CA");
        env["ETCDNODE_API_TLS_CLIENT_CERT"].Should().Be("INTERNAL-CERT");
        env["ETCDNODE_API_TLS_CLIENT_KEY"].Should().Be("INTERNAL-KEY");
        env.Values.Should().NotContain("BOOTSTRAP-CA-KEY");
        env.Values.Should().NotContain("TEMP-CLIENT-CERT");
        env.Values.Should().NotContain("TEMP-CLIENT-KEY");
        env.Keys.Should().NotContain(k => k.Contains("BOOTSTRAP_CA_KEY", StringComparison.OrdinalIgnoreCase));
        env.Keys.Should().NotContain(k => k.Contains("BOOTSTRAP_CLIENT", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Env_WithoutInternalClientCertOrKey_Throws()
    {
        var noCert = Tls with { InternalClientCertPem = null };
        var noKey = Tls with { InternalClientKeyPem = null };

        var actCert = () => SeedSpecBuilder.BuildEnv(Parameters, noCert, Bootstrap);
        var actKey = () => SeedSpecBuilder.BuildEnv(Parameters, noKey, Bootstrap);
        actCert.Should().Throw<ApplicationException>().WithMessage("*InternalClientCertPem*");
        actKey.Should().Throw<ApplicationException>().WithMessage("*InternalClientKeyPem*");
    }

    [Fact]
    public void Spec_HasOnlyLoopbackBootstrapPublication_HasSocketAndContourNetwork()
    {
        var spec = SeedSpecBuilder.BuildSpec(Parameters, Tls, Bootstrap);

        spec.Ports.Should().Equal([new PortMap(8080, 0, "127.0.0.1")],
            "API seed публикуется только на host loopback динамическим портом");
        spec.Network.Should().Be("dc-net");
        spec.Hostname.Should().Be("etcd-seed");
        spec.Binds.Should().Contain("/var/run/docker.sock:/var/run/docker.sock");
        spec.VolumeName.Should().Be("etcd-seed-data");
        spec.SnapshotsVolumeName.Should().Be("etcd-seed-snapshots");
    }
}
