using DataCluster.EtcdNode.App;

namespace DataCluster.EtcdNode.UnitTests.App;

// Шаблон env managed-узла (arch/etcdnode/01-agent.md §3, «Доставка»): полная
// конфигурация лидера (включая секреты транспорта/TLS) без endpoints etcd;
// идентичность узла перезаписывает EtcdNodeSpecBuilder.
public class EtcdNodeEnvRenderTests
{
    private static EtcdNodeOptions Options()
    {
        var env = new Dictionary<string, string?>
        {
            ["ETCDNODE_ROLE"] = "seed",
            ["ETCDNODE_NODE_NAME"] = "etcd-seed",
            ["ETCDNODE_API_ADVERTISE_URL"] = "https://etcd-seed:8080",
            ["ETCDNODE_API_TLS_CERT"] = "CERT",
            ["ETCDNODE_API_TLS_KEY"] = "KEY",
            ["ETCDNODE_API_TLS_CLIENT_CA"] = "CA",
            ["ETCDNODE_API_TLS_CLIENT_CA_KEY"] = "CAKEY",
            ["ETCDNODE_API_TLS_CLIENT_CERT"] = "CLIENT-CERT",
            ["ETCDNODE_API_TLS_CLIENT_KEY"] = "CLIENT-KEY",
            ["ETCDNODE_BOOTSTRAP_CA_PEM"] = "BOOTSTRAP-CA",
            ["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"] = "$sha256$hash",
            ["ETCDNODE_ADMINPANEL__TLS__CERT"] = "PANEL-CERT",
            ["ETCDNODE_ADMINPANEL__TLS__KEY"] = "PANEL-KEY",
            ["ETCDNODE_DOCKER__MODE"] = "Plain",
            ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = "local",
            ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = "unix:///var/run/docker.sock",
            ["ETCDNODE_DOCKER__NETWORK"] = "contour",
            ["ETCDNODE_DOCKER__SWARM_MANAGER"] = "tcp://mgr:2376",
            ["ETCDNODE_DOCKER_TLS_CA"] = "DCA",
            ["ETCDNODE_DOCKER_TLS_CERT"] = "DCERT",
            ["ETCDNODE_DOCKER_TLS_KEY"] = "DKEY",
            ["ETCDNODE_DOCKER_TLS_CA_PATH"] = "/tls/ca.pem",
            ["ETCDNODE_DOCKER_SSH_KEY"] = "SKEY",
            ["ETCDNODE_DOCKER_SSH_KEY_PATH"] = "/ssh/key.pem",
            ["ETCDNODE_DOCKER_SSH_FINGERPRINT"] = "SHA256:abc",
            ["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = "55",
            ["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"] = "3",
            ["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"] = "11",
            ["ETCDNODE_S3_CA_PEM"] = "PEM",
        };
        return EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
    }

    [Fact]
    public void RenderFullEnv_ContainsAdminPanelAndClientCaKey()
    {
        var env = EtcdNodeEnv.RenderFullEnv(Options());

        env["ETCDNODE_API_TLS_CLIENT_CA_KEY"].Should().Be("CAKEY");
        env["ETCDNODE_API_TLS_CLIENT_CERT"].Should().Be("CLIENT-CERT");
        env["ETCDNODE_API_TLS_CLIENT_KEY"].Should().Be("CLIENT-KEY");
        env["ETCDNODE_BOOTSTRAP_CA_PEM"].Should().Be("BOOTSTRAP-CA");
        env["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"].Should().Be("$sha256$hash");
        env["ETCDNODE_ADMINPANEL__TLS__CERT"].Should().Be("PANEL-CERT");
        env["ETCDNODE_ADMINPANEL__TLS__KEY"].Should().Be("PANEL-KEY");
    }

    [Fact]
    public void RenderAgentEnv_ContainsFullConfiguration_NoEtcdEndpoints()
    {
        var env = EtcdNodeEnv.RenderAgentEnv(Options());

        env["ETCDNODE_ROLE"].Should().Be("seed");
        env["ETCDNODE_NODE_NAME"].Should().Be("etcd-seed");
        env["ETCDNODE_API_ADVERTISE_URL"].Should().Be("https://etcd-seed:8080");
        env["ETCDNODE_API_TLS_CERT"].Should().Be("CERT");
        env["ETCDNODE_API_TLS_KEY"].Should().Be("KEY");
        env["ETCDNODE_API_TLS_CLIENT_CA"].Should().Be("CA");
        env["ETCDNODE_API_TLS_CLIENT_CA_KEY"].Should().Be("CAKEY");
        env["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"].Should().Be("$sha256$hash");
        env["ETCDNODE_ADMINPANEL__TLS__CERT"].Should().Be("PANEL-CERT");
        env["ETCDNODE_ADMINPANEL__TLS__KEY"].Should().Be("PANEL-KEY");
        env["ETCDNODE_DOCKER__MODE"].Should().Be("Plain");
        env["ETCDNODE_DOCKER__HOSTS__0__NAME"].Should().Be("local");
        env["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"].Should().Be("unix:///var/run/docker.sock");
        env["ETCDNODE_DOCKER__NETWORK"].Should().Be("contour");
        env["ETCDNODE_DOCKER__SWARM_MANAGER"].Should().Be("tcp://mgr:2376");
        env["ETCDNODE_DOCKER_TLS_CA"].Should().Be("DCA");
        env["ETCDNODE_DOCKER_TLS_CERT"].Should().Be("DCERT");
        env["ETCDNODE_DOCKER_TLS_KEY"].Should().Be("DKEY");
        env["ETCDNODE_DOCKER_TLS_CA_PATH"].Should().Be("/tls/ca.pem");
        env["ETCDNODE_DOCKER_SSH_KEY"].Should().Be("SKEY");
        env["ETCDNODE_DOCKER_SSH_KEY_PATH"].Should().Be("/ssh/key.pem");
        env["ETCDNODE_DOCKER_SSH_FINGERPRINT"].Should().Be("SHA256:abc");
        env["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"].Should().Be("55");
        env["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"].Should().Be("3");
        env["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"].Should().Be("11");
        env["ETCDNODE_S3_CA_PEM"].Should().Be("PEM");
        env.Keys.Should().NotContain(k => k.StartsWith("ETCDNODE_ETCD", StringComparison.Ordinal));
    }

    [Fact]
    public void RenderManagedEnv_ExactlyRoleAndImageTag()
    {
        var env = EtcdNodeEnv.RenderManagedEnv("feat-s3worker");

        // Минимальный шаблон managed-узла (arch/etcdnode/01-agent.md §3):
        // идентичность (имя/advertise) агент вычисляет из hostname, тег ветки
        // передаётся для образов воркеров, остальная конфигурация — /settings/**.
        env.Keys.Should().BeEquivalentTo(["ETCDNODE_ROLE", "DC_IMAGE_TAG"]);
        env["ETCDNODE_ROLE"].Should().Be("managed");
        env["DC_IMAGE_TAG"].Should().Be("feat-s3worker");
    }

    [Fact]
    public void RenderManagedEnv_DefaultTag_IsDev()
    {
        var env = EtcdNodeEnv.RenderManagedEnv();

        env["DC_IMAGE_TAG"].Should().Be("dev");
    }

    [Fact]
    public void RenderAgentEnv_ManagedOptions_MinimalTemplate()
    {
        var options = new EtcdNodeOptions
        {
            Role = EtcdNodeRole.Managed,
            NodeName = "etcd-node-00a3-8f3c9a21b4e60d58",
            Docker = new DockerOptions
            {
                Mode = "Plain",
                Hosts = [new DockerHostOptions { Name = "local", Endpoint = "unix:///var/run/docker.sock" }],
                Network = "contour",
            },
            Api = new ApiOptions { AdvertiseUrl = "https://etcd-node-00a3-8f3c9a21b4e60d58:8080" },
        };

        var env = EtcdNodeEnv.RenderAgentEnv(options);
        env.Keys.Should().BeEquivalentTo(["ETCDNODE_ROLE", "DC_IMAGE_TAG"],
            "managed template carries no full configuration");
        env["DC_IMAGE_TAG"].Should().Be("dev");
    }

    [Fact]
    public void RenderAgentEnv_ManagedOptions_DoesNotCarryAdminPanelOrClientCaKey()
    {
        var full = Options();
        full.Role = EtcdNodeRole.Managed;
        full.AdminPanel = new AdminPanelOptions
        {
            AuthPasswordHash = "$sha256$hash",
            TlsCertPem = "PANEL-CERT",
            TlsKeyPem = "PANEL-KEY",
        };

        var env = EtcdNodeEnv.RenderAgentEnv(full);

        env.Keys.Should().BeEquivalentTo(["ETCDNODE_ROLE", "DC_IMAGE_TAG"],
            "managed template carries only the role and image tag");
    }

    [Fact]
    public void Load_SeedWithBranchTag_RenderAgentEnvForManaged_CarriesTag()
    {
        var env = new Dictionary<string, string?>
        {
            ["ETCDNODE_ROLE"] = "managed",
            ["DC_IMAGE_TAG"] = "feat-s3worker",
            ["ETCDNODE_DOCKER__MODE"] = "Plain",
            ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = "local",
            ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = "unix:///var/run/docker.sock",
            ["ETCDNODE_DOCKER__NETWORK"] = "contour",
        };

        var options = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
        var rendered = EtcdNodeEnv.RenderAgentEnv(options);

        options.ImageTag.Should().Be("feat-s3worker");
        rendered["ETCDNODE_ROLE"].Should().Be("managed");
        rendered["DC_IMAGE_TAG"].Should().Be("feat-s3worker");
    }

    [Fact]
    public void Load_ManagedWithoutNodeName_UsesHostname()
    {
        var env = new Dictionary<string, string?>
        {
            ["ETCDNODE_ROLE"] = "managed",
            ["ETCDNODE_DOCKER__MODE"] = "Plain",
            ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = "local",
            ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = "unix:///var/run/docker.sock",
            ["ETCDNODE_DOCKER__NETWORK"] = "contour",
        };

        var options = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
        options.NodeName.Should().Be(System.Net.Dns.GetHostName(), "node name = container hostname");
        options.Api.AdvertiseUrl.Should().Be($"https://{options.NodeName}:8080");
    }
}
