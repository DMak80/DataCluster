using DataCluster.EtcdNode.Core.Membership;

namespace DataCluster.EtcdNode.UnitTests.Core;

// Сборка спецификации managed-узла etcd (EtcdNodeSpecBuilder.Build): контейнер
// образа EtcdNode (etcd + supervisord + агент) — флаги etcd уходят env
// ETCD_ARGS одной строкой (Cmd пуст: контейнер стартует CMD образа). Env —
// РОВНО 8 ключей 01-agent.md §3 при ПОЛНОМ TLS-материале (ETCD_ARGS,
// ETCDNODE_ROLE, DC_IMAGE_TAG,
// ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA,CLIENT_CERT,CLIENT_KEY});
// PutIf: пустое/null значение — ключ не пишется (частичный материал — только
// заполненные ключи). Материал полностью отсутствует (все поля null) —
// HasMaterial=false: вызывающий (тик доводки) отклоняет тик.
public class EtcdNodeSpecBuilderTests
{
    private const string Name1 = "etcd-node-00a3-7f3c9a21b4e60d58";
    private const string Name2 = "etcd-node-00a3-8f3c9a21b4e60d58";
    private const string Name3 = "etcd-node-00a3-9f3c9a21b4e60d58";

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

    private static ApiTlsMaterial FullMaterial() => new(
        "SERVER-CERT", "SERVER-KEY", "CLIENT-CA", "CLIENT-CERT", "CLIENT-KEY");

    private static (bool HasMaterial, string[] Cmd, IReadOnlyDictionary<string, string> Env) Build(
        string nodeName, ApiTlsMaterial? material = null, string? initialCluster = null)
    {
        var opts = new EtcdProvisioningOptions(
            "Plain", "pgw-contour-test", "img", "local", 100, 300, 15, Template(), material);
        return EtcdNodeSpecBuilder.Build(nodeName, opts, initialCluster);
    }

    private static string Args(string nodeName, ApiTlsMaterial? material = null, string? initialCluster = null)
        => Build(nodeName, material, initialCluster).Env["ETCD_ARGS"];

    [Fact]
    public void EnvCarriesEtcdArgs()
    {
        // Arrange/Act — managed-узел
        var args = Args(Name1);

        // Assert — флаги etcd уходят одной env-строкой; client advertise —
        // ТОЛЬКО имя узла сети контура (host-публикаций нет)
        args.Should().Contain($"--name={Name1}");
        args.Should().Contain("--initial-cluster-state=existing");
        args.Should().Contain($"--advertise-client-urls=http://{Name1}:2379");
        args.Should().NotContain("host.docker.internal");
    }

    [Fact]
    public void InitialClusterPassed()
    {
        // Arrange/Act — join с полным составом
        var (_, _, env) = Build(Name2, initialCluster: "seed=http://seed:2380");

        // Assert — initial-cluster уходит в ETCD_ARGS
        env["ETCD_ARGS"].Should().Contain("--initial-cluster=seed=http://seed:2380");
    }

    [Fact]
    public void HeartbeatElectionQuota_ExactValues()
    {
        // Arrange/Act — сборка спеки узла
        var args = Args(Name3);

        // Assert — heartbeat 250 мс, election 2000 мс, квота 8 ГБ — точные значения
        args.Should().Contain("--heartbeat-interval=250");
        args.Should().Contain("--election-timeout=2000");
        args.Should().Contain("--quota-backend-bytes=8589934592");
    }

    [Fact]
    public void CmdEmpty_ImageCmdUsed()
    {
        // Arrange/Act — сборка спеки узла
        var (_, cmd, _) = Build(Name1);

        // Assert — Cmd НЕ передаётся: контейнер стартует CMD образа (supervisord)
        cmd.Should().BeEmpty();
    }

    // Задача 7 + Д1: при ПОЛНОМ материале env managed-узла — РОВНО 8 ключей 01 §3.
    [Fact]
    public void ManagedEnv_FullMaterial_Exactly8Keys()
    {
        var (hasMaterial, _, env) = Build(Name2, FullMaterial());

        hasMaterial.Should().BeTrue();
        env["ETCDNODE_ROLE"].Should().Be("managed");
        env.Keys.Should().BeEquivalentTo(
        [
            "ETCD_ARGS",
            "ETCDNODE_ROLE",
            "DC_IMAGE_TAG",
            "ETCDNODE_API_TLS_CERT",
            "ETCDNODE_API_TLS_KEY",
            "ETCDNODE_API_TLS_CLIENT_CA",
            "ETCDNODE_API_TLS_CLIENT_CERT",
            "ETCDNODE_API_TLS_CLIENT_KEY",
        ]);
        env["DC_IMAGE_TAG"].Should().Be("dev");
        env["ETCDNODE_API_TLS_CERT"].Should().Be("SERVER-CERT");
        env["ETCDNODE_API_TLS_CLIENT_KEY"].Should().Be("CLIENT-KEY");
    }

    [Fact]
    public void ManagedEnv_CarriesBranchImageTag()
    {
        var opts = new EtcdProvisioningOptions(
            "Plain", "pgw-contour-test", "img", "local", 100, 300, 15, Template(),
            FullMaterial(), imageTag: "feat-s3worker");

        var (_, _, env) = EtcdNodeSpecBuilder.Build(Name2, opts);

        env["DC_IMAGE_TAG"].Should().Be("feat-s3worker",
            "агент managed-узла поднимает datacluster/s3worker с тегом ветки");
    }

    // Задача 7: частичный материал — только заполненные ключи (PutIf).
    [Fact]
    public void ManagedEnv_PartialMaterial_OnlyFilledKeys()
    {
        var partial = new ApiTlsMaterial("SERVER-CERT", null, "CLIENT-CA", null, "CLIENT-KEY");

        var (hasMaterial, _, env) = Build(Name2, partial);

        hasMaterial.Should().BeTrue("хотя бы одно поле не null");
        env.Should().ContainKey("ETCDNODE_API_TLS_CERT");
        env.Should().NotContainKey("ETCDNODE_API_TLS_KEY", "null — не пишется");
        env.Should().ContainKey("ETCDNODE_API_TLS_CLIENT_CA");
        env.Should().NotContainKey("ETCDNODE_API_TLS_CLIENT_CERT", "null — не пишется");
        env.Should().ContainKey("ETCDNODE_API_TLS_CLIENT_KEY");
    }

    // Задача 7: пустая строка — ключ не пишется (PutIf), но материал не «отсутствует».
    [Fact]
    public void ManagedEnv_EmptyStringKey_NotWritten()
    {
        var empty = new ApiTlsMaterial("", "SERVER-KEY", null, null, null);

        var (_, _, env) = Build(Name2, empty);

        env.Should().NotContainKey("ETCDNODE_API_TLS_CERT", "пустая строка — не пишется");
        env.Should().ContainKey("ETCDNODE_API_TLS_KEY");
    }

    // Задача 7: материал полностью отсутствует (все поля null) — отказ Build
    // (HasMaterial=false; вызывающий отклоняет тик, ApiTlsProcess перевыпустит ключ).
    [Fact]
    public void ManagedEnv_NoMaterial_HasMaterialFalse_EnvMinimal()
    {
        var (hasMaterial, _, env) = Build(Name2); // material = null

        hasMaterial.Should().BeFalse("все поля null — Build отклоняет тик");
        env.Keys.Should().BeEquivalentTo(["ETCD_ARGS", "ETCDNODE_ROLE", "DC_IMAGE_TAG"]);
        env.Should().NotContainKey("ETCDNODE_API_TLS_CERT");
    }

    [Fact]
    public void ManagedEnv_IgnoresTemplateConfiguration()
    {
        // Шаблон лидера (полный env) в managed-спеку НЕ копируется.
        var template = new Dictionary<string, string>(Template()) { ["ETCDNODE_S3_CA_PEM"] = "PEM" };
        var opts = new EtcdProvisioningOptions(
            "Plain", "pgw-contour-test", "img", "local", 100, 300, 15, template);

        var (_, _, env) = EtcdNodeSpecBuilder.Build(Name1, opts);

        env.Should().NotContainKey("ETCDNODE_S3_CA_PEM");
        env.Should().NotContainKey("ETCDNODE_SNAPSHOTS__INTERVAL_MIN");
        env.Should().NotContainKey("ETCDNODE_API_TLS_CERT", "материала нет — TLS-ключей нет");
    }

    [Fact]
    public void Build_UsesFullMemberNameInFlags()
    {
        // Arrange/Act — полное имя managed-члена во всех флагах etcd и initial-cluster
        var (_, _, env) = Build(Name1, initialCluster: $"etcd-seed=http://etcd-seed:2380,{Name1}=http://{Name1}:2380");
        var args = env["ETCD_ARGS"];

        // Assert
        args.Should().Contain($"--name={Name1}");
        args.Should().Contain($"--initial-advertise-peer-urls=http://{Name1}:2380");
        args.Should().Contain($"--advertise-client-urls=http://{Name1}:2379");
        args.Should().Contain($"--initial-cluster=etcd-seed=http://etcd-seed:2380,{Name1}=http://{Name1}:2380");
    }
}
