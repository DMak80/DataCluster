using DataCluster.EtcdNode.Core.Membership;

namespace DataCluster.EtcdNode.UnitTests.Core;

// Сборка спецификации managed-узла etcd (EtcdNodeSpecBuilder.Build): контейнер
// образа EtcdNode (etcd + supervisord + агент) — флаги etcd уходят env
// ETCD_ARGS одной строкой (Cmd пуст: контейнер стартует CMD образа),
// конфигурация агента — полный шаблон AgentEnv лидера + идентичность узла
// (arch/etcdnode/01-agent.md §3, arch/etcdnode/04-placement.md §2).
public class EtcdNodeSpecBuilderTests
{
    private static IReadOnlyDictionary<string, string> Template() => new Dictionary<string, string>
    {
        ["ETCDNODE_ROLE"] = "seed",
        ["ETCDNODE_NODE_NAME"] = "etcd-seed",
        ["ETCDNODE_API_ADVERTISE_URL"] = "https://etcd-seed:8080",
        ["ETCDNODE_API_TLS_CERT"] = "CERT",
        ["ETCDNODE_DOCKER__MODE"] = "Plain",
        ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = "local",
        ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = "unix:///var/run/docker.sock",
        ["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"] = "360",
        ["ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS"] = "3",
    };

    private static (string[] Cmd, IReadOnlyDictionary<string, string> Env) Build(
        int k, string? advertisedHost, int clientHostPort, string? initialCluster = null)
    {
        var opts = new EtcdProvisioningOptions(
            "Plain", "pgw-contour-test", "img", advertisedHost,
            18100, 18199, "local", 100, 300, 15, Template());
        return EtcdNodeSpecBuilder.Build(k, opts, clientHostPort, initialCluster);
    }

    private static string Args(int k, string? advertisedHost, int clientHostPort)
        => Build(k, advertisedHost, clientHostPort).Env["ETCD_ARGS"];

    [Fact]
    public void EnvCarriesEtcdArgs()
    {
        // Arrange/Act — узел 1 без advertised host
        var args = Args(1, null, 23791);

        // Assert — флаги etcd уходят одной env-строкой
        args.Should().Contain("--name=etcd-node-1");
        args.Should().Contain("--initial-cluster-state=existing");
        args.Should().Contain("--advertise-client-urls=http://etcd-node-1:2379");
    }

    [Fact]
    public void WithAdvertisedHost_ClientUrlsInArgs()
    {
        // Arrange — узел 1 с публичным хостом и динамическим клиент-портом
        const string expectedUrls =
            "--advertise-client-urls=http://etcd-node-1:2379,http://10.0.0.5:23791";

        // Act
        var args = Args(1, "10.0.0.5", 23791);

        // Assert — client-список из двух URL ровно в порядке «имя, host:порт»
        args.Should().Contain(expectedUrls);
    }

    [Fact]
    public void InitialClusterPassed()
    {
        // Arrange/Act — join с полным составом
        var (_, env) = Build(2, null, 23792, initialCluster: "seed=http://seed:2380");

        // Assert — initial-cluster уходит в ETCD_ARGS
        env["ETCD_ARGS"].Should().Contain("--initial-cluster=seed=http://seed:2380");
    }

    [Fact]
    public void HeartbeatElectionQuota_ExactValues()
    {
        // Arrange/Act — сборка спеки узла
        var args = Args(3, null, 23793);

        // Assert — heartbeat 250 мс, election 2000 мс, квота 8 ГБ — точные значения
        args.Should().Contain("--heartbeat-interval=250");
        args.Should().Contain("--election-timeout=2000");
        args.Should().Contain("--quota-backend-bytes=8589934592");
    }

    [Fact]
    public void CmdEmpty_ImageCmdUsed()
    {
        // Arrange/Act — сборка спеки узла
        var (cmd, _) = Build(1, null, 23791);

        // Assert — Cmd НЕ передаётся: контейнер стартует CMD образа (supervisord)
        cmd.Should().BeEmpty();
    }

    [Fact]
    public void AgentEnvPresent()
    {
        // Arrange/Act — сборка спеки без CA-бандла
        var (_, env) = Build(1, null, 23791);

        // Assert — полная конфигурация агента EtcdNode в env контейнера
        env["ETCDNODE_NODE_NAME"].Should().Be("etcd-node-1");
        env["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"].Should().Be("360");
        env["ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS"].Should().Be("3");
        env.Should().NotContainKey("ETCDNODE_S3_CA_PEM");
    }

    [Fact]
    public void ManagedEnv_CopiesFullTemplate_AndOverridesIdentity()
    {
        var (_, env) = Build(2, "10.0.0.5", 23792);

        env["ETCDNODE_ROLE"].Should().Be("managed");
        env["ETCDNODE_NODE_NAME"].Should().Be("etcd-node-2");
        env["ETCDNODE_API_ADVERTISE_URL"].Should().Be("https://etcd-node-2:8080");
        env["ETCDNODE_API_TLS_CERT"].Should().Be("CERT");
        env["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"].Should().Be("unix:///var/run/docker.sock");
        env["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"].Should().Be("360");
        env.Should().NotContainKey("ETCDNODE_S3_CA_PEM");
    }

    [Fact]
    public void ManagedEnv_CopiesS3CaPemFromTemplate()
    {
        var template = new Dictionary<string, string>(Template()) { ["ETCDNODE_S3_CA_PEM"] = "PEM" };
        var opts = new EtcdProvisioningOptions(
            "Plain", "pgw-contour-test", "img", null, 18100, 18199, "local", 100, 300, 15, template);

        var (_, env) = EtcdNodeSpecBuilder.Build(1, opts, 23791);

        env["ETCDNODE_S3_CA_PEM"].Should().Be("PEM");
    }
}
