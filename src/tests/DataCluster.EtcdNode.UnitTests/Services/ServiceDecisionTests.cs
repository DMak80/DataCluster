using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;

namespace DataCluster.EtcdNode.UnitTests.Services;

// Чистые решения сопровождения (arch/etcdnode/processes/e-services.md §4–§5):
// image ID, env и порты; env образа дрифтом не является.
public class ServiceDecisionTests
{
    private static readonly ServiceDeclaration Declaration =
        new("app", "probe:dev", 1,
            [new ServicePort(8080, 18080)],
            new Dictionary<string, string> { ["FLAG"] = "on" },
            false);

    private static readonly ServiceDeclaration DynamicDeclaration =
        new("app", "probe:dev", 1,
            [new ServicePort(8080, null)],
            new Dictionary<string, string> { ["FLAG"] = "on" },
            false);

    private static DockerContainerInspect Running(
        string imageId = "sha256:image-id",
        PortMap[]? ports = null,
        string[]? env = null)
        => new("container-id", "app", ["app"], env ?? ["FLAG=on"],
            ports ?? [new PortMap(8080, 18080)],
            Running: true, ImageId: imageId);

    [Fact]
    public void MissingContainer_CreatesAndStarts()
    {
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", null);
        decision.Action.Should().Be(ServiceAction.CreateStart);
        decision.State.Should().Be("ABSENT");
    }

    [Fact]
    public void StoppedContainer_StartsOnly()
    {
        var actual = Running() with { Running = false };
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", actual);
        decision.Action.Should().Be(ServiceAction.Start);
        decision.State.Should().Be("STOPPED");
    }

    [Fact]
    public void MatchingRunningService_DoesNothing()
    {
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", Running());
        decision.Action.Should().Be(ServiceAction.None);
        decision.State.Should().Be("RUNNING");
        decision.Reason.Should().BeNull();
    }

    [Fact]
    public void DifferentImageId_ReplacesContainer()
    {
        var decision = ServiceDecision.Decide(Declaration, "sha256:other", Running());
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.State.Should().Be("DRIFTED");
        decision.Reason.Should().Contain("image-id");
    }

    [Fact]
    public void DifferentHostPort_ReplacesContainer()
    {
        var decision = ServiceDecision.Decide(
            Declaration, "sha256:image-id", Running(ports: [new PortMap(8080, 18081)]));
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.Reason.Should().Contain("ports");
    }

    [Fact]
    public void ExtraPort_ReplacesContainer()
    {
        var actual = Running(ports: [new PortMap(8080, 18080), new PortMap(9090, 19090)]);
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", actual);
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.Reason.Should().Contain("ports");
    }

    [Fact]
    public void MissingPort_ReplacesContainer()
    {
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", Running(ports: []));
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.Reason.Should().Contain("ports");
    }

    [Fact]
    public void ChangedEnv_ReplacesContainer()
    {
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", Running(env: ["FLAG=off"]));
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.Reason.Should().Contain("env");
    }

    [Fact]
    public void MissingDeclaredEnv_ReplacesContainer()
    {
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", Running(env: []));
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.Reason.Should().Contain("env");
    }

    [Fact]
    public void ImageBaseEnv_IsNotDeclaredEnv_IsNotDrift()
    {
        var actual = Running(env: ["FLAG=on", "PATH=/usr/bin", "IMAGE_BASE_ENV=1"]);
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", actual);
        decision.Action.Should().Be(ServiceAction.None);
    }

    [Fact]
    public void InjectedEnvMatching_IsNotDrift()
    {
        var actual = Running(env: ["FLAG=on", "APP_API__TLS__CLIENT_CERT=cert"]);
        var decision = ServiceDecision.Decide(
            Declaration, "sha256:image-id", actual,
            new Dictionary<string, string> { ["APP_API__TLS__CLIENT_CERT"] = "cert" });
        decision.Action.Should().Be(ServiceAction.None);
        decision.State.Should().Be("RUNNING");
        decision.Reason.Should().BeNull();
    }

    [Fact]
    public void InjectedEnvMissing_Replaces()
    {
        var decision = ServiceDecision.Decide(
            Declaration, "sha256:image-id", Running(env: ["FLAG=on"]),
            new Dictionary<string, string> { ["APP_API__TLS__CLIENT_CERT"] = "cert" });
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.State.Should().Be("DRIFTED");
        decision.Reason.Should().Contain("injected-env");
    }

    [Fact]
    public void InjectedEnvStale_Replaces()
    {
        var decision = ServiceDecision.Decide(
            Declaration, "sha256:image-id",
            Running(env: ["FLAG=on", "APP_API__TLS__CLIENT_CERT=old"]),
            new Dictionary<string, string> { ["APP_API__TLS__CLIENT_CERT"] = "new" });
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.State.Should().Be("DRIFTED");
        decision.Reason.Should().Contain("injected-env");
    }

    [Fact]
    public void ExtraInjectedEnvNotExpected_IsNotDrift()
    {
        var actual = Running(env: ["FLAG=on", "APP_API__TLS__CLIENT_CERT=cert", "APP_API__TLS__CLIENT_KEY=key"]);
        var decision = ServiceDecision.Decide(Declaration, "sha256:image-id", actual);
        decision.Action.Should().Be(ServiceAction.None);
        decision.State.Should().Be("RUNNING");
    }

    [Fact]
    public void InjectedEnvOverridesDeclaredKey_IsNotDrift()
    {
        var declaration = new ServiceDeclaration(
            "app", "probe:dev", 1,
            [new ServicePort(8080, 18080)],
            new Dictionary<string, string>
            {
                ["FLAG"] = "on",
                ["APP_API__TLS__CLIENT_CERT"] = "declared",
            },
            false);
        var actual = Running(env: ["FLAG=on", "APP_API__TLS__CLIENT_CERT=injected"]);
        var decision = ServiceDecision.Decide(
            declaration, "sha256:image-id", actual,
            new Dictionary<string, string> { ["APP_API__TLS__CLIENT_CERT"] = "injected" });
        decision.Action.Should().Be(ServiceAction.None);
        decision.State.Should().Be("RUNNING");
    }

    [Fact]
    public void DynamicHostPort_EphemeralPublication_IsRunning()
    {
        var decision = ServiceDecision.Decide(
            DynamicDeclaration, "sha256:image-id", Running(ports: [new PortMap(8080, 49153)]));
        decision.Action.Should().Be(ServiceAction.None);
        decision.State.Should().Be("RUNNING");
        decision.Reason.Should().BeNull();
    }

    [Fact]
    public void DynamicHostPort_MissingPublication_IsDrifted()
    {
        var decision = ServiceDecision.Decide(
            DynamicDeclaration, "sha256:image-id", Running(ports: []));
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.State.Should().Be("DRIFTED");
        decision.Reason.Should().Contain("ports");
    }

    [Fact]
    public void DynamicHostPort_ZeroHostPort_IsDrifted()
    {
        var decision = ServiceDecision.Decide(
            DynamicDeclaration, "sha256:image-id", Running(ports: [new PortMap(8080, 0)]));
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.State.Should().Be("DRIFTED");
        decision.Reason.Should().Contain("ports");
    }

    [Fact]
    public void DynamicHostPort_ExtraPublication_IsDrifted()
    {
        var decision = ServiceDecision.Decide(
            DynamicDeclaration, "sha256:image-id",
            Running(ports: [new PortMap(8080, 49153), new PortMap(9090, 19090)]));
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.State.Should().Be("DRIFTED");
        decision.Reason.Should().Contain("ports");
    }

    [Fact]
    public void DynamicHostPort_DuplicatePublication_IsDrifted()
    {
        var decision = ServiceDecision.Decide(
            Declaration, "sha256:image-id",
            Running(ports: [new PortMap(8080, 18080), new PortMap(8080, 18080)]));
        decision.Action.Should().Be(ServiceAction.Replace);
        decision.State.Should().Be("DRIFTED");
        decision.Reason.Should().Contain("ports");
    }
}
