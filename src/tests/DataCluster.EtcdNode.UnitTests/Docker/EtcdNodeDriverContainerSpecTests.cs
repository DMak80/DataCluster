using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.Docker;

// Managed-узел etcd создаётся БЕЗ host-публикаций (arch/etcdnode/04-placement.md):
// ContainerSpec (plain) и шаблон сервиса (swarm) — без PortMap и extra_hosts.
public class EtcdNodeDriverContainerSpecTests
{
    private sealed class FakeFactory(IDockerEngine engine) : DockerEngineFactory
    {
        public override IDockerEngine Create(string endpoint, string? hostAlias = null) => engine;
    }

    private sealed class CapturingEngine : IDockerEngine
    {
        public ContainerSpec? CreatedContainer { get; private set; }
        public ServiceSpec? CreatedService { get; private set; }

        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(
                (IReadOnlyList<DockerContainer>)[]));

        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<DockerSwarmNode>>.Success(
                (IReadOnlyList<DockerSwarmNode>)[new DockerSwarmNode("node-id", "node-1", "ready", 0)]));

        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        {
            CreatedContainer = spec;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct)
        {
            CreatedService = spec;
            return Task.FromResult(Result.Success());
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        private static Task<Result> Ns() => Task.FromResult(Result.Failed(new NotSupportedException()));
        private static Task<Result<T>> Ns<T>() => Task.FromResult(Result<T>.Failed(new NotSupportedException()));
        public Task<Result> PingAsync(CancellationToken ct) => Ns();
        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Ns<DockerServerVersion>();
        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct) => Ns<DockerContainerInspect>();
        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Ns<string>();
        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct) => Ns();
        public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => Ns();
        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => Ns();
        public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => Ns<string>();
        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => Ns();
        public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct) => Ns<bool>();
        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => Ns<bool>();
        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<string>>();
        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<string>>();
        public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<DockerService>>();
        public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct) => Ns<IReadOnlyList<DockerTask>>();
        public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => Ns<IReadOnlySet<(string Host, int Port)>>();
        public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
        public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
        public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
        public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
        public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => Ns<DockerNodeEndpoint?>();
    }

    private static EtcdNodeSpec Spec(int k = 1, string host = "local") => new(
        k, host, "img:test",
        Cmd: [], Env: new Dictionary<string, string>(), Network: "contour-net");

    [Fact]
    public async Task PlainEnsureNode_ContainerSpecWithoutPortMapAndExtraHosts()
    {
        var engine = new CapturingEngine();
        var driver = new PlainEtcdNodeDriver(
            [new HostEndpoint("local", "unix:///var/run/docker.sock")], new FakeFactory(engine));

        var created = await driver.EnsureNodeAsync(Spec(), TestContext.Current.CancellationToken);

        created.IsSuccess.Should().BeTrue(created.Error?.Message);
        engine.CreatedContainer.Should().NotBeNull();
        var spec = engine.CreatedContainer!;
        spec.Ports.Should().BeEmpty("managed etcd node has no host port publications");
        spec.ExtraHosts.Should().BeNullOrEmpty("managed etcd node does not need host.docker.internal");
    }

    [Fact]
    public async Task PlainEnsureNode_HasNoDockerRestartPolicy()
    {
        var engine = new CapturingEngine();
        var driver = new PlainEtcdNodeDriver(
            [new HostEndpoint("local", "unix:///var/run/docker.sock")], new FakeFactory(engine));

        var created = await driver.EnsureNodeAsync(Spec(), TestContext.Current.CancellationToken);

        created.IsSuccess.Should().BeTrue(created.Error?.Message);
        engine.CreatedContainer.Should().NotBeNull();
        engine.CreatedContainer!.RestartPolicy.Should().Be("no",
            "managed etcd node must not have a docker restart policy (06-node-supervision.md §5)");
    }

    [Fact]
    public async Task SwarmEnsureNode_ServiceTemplateWithoutPortMapAndExtraHosts()
    {
        var engine = new CapturingEngine();
        var driver = new SwarmEtcdNodeDriver(
            "tcp://mgr:2376", new FakeFactory(engine),
            [new HostEndpoint("node-1", "tcp://node-1:2376")]);

        var created = await driver.EnsureNodeAsync(Spec(host: "node-1"), TestContext.Current.CancellationToken);

        created.IsSuccess.Should().BeTrue(created.Error?.Message);
        engine.CreatedService.Should().NotBeNull();
        var service = engine.CreatedService!;
        service.Template.Ports.Should().BeEmpty("managed etcd node service has no published ports");
        service.Template.ExtraHosts.Should().BeNullOrEmpty("managed etcd node does not need host.docker.internal");
        service.Template.RestartPolicy.Should().BeNull(
            "managed etcd node service template does not set docker restart policy");
    }
}
