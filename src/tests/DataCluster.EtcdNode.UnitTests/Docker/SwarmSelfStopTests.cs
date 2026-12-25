using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.Docker;

public class SwarmSelfStopTests
{
    private sealed class FakeFactory(IDockerEngine engine) : DockerEngineFactory
    {
        public override IDockerEngine Create(string endpoint, string? hostAlias = null) => engine;
    }

    private sealed class FakeEngine : IDockerEngine
    {
        public IReadOnlyList<DockerContainer> Containers { get; set; } = [];
        public List<string> StoppedContainers { get; } = [];
        public Dictionary<string, string> Hostnames { get; } = [];

        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(Containers));

        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        {
            StoppedContainers.Add(idOrName);
            return Task.FromResult(Result.Success());
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        private static Task<Result> Ns() => Task.FromResult(Result.Failed(new NotSupportedException()));
        private static Task<Result<T>> Ns<T>() => Task.FromResult(Result<T>.Failed(new NotSupportedException()));
        public Task<Result> PingAsync(CancellationToken ct) => Ns();
        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Ns<DockerServerVersion>();
        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
            => Hostnames.TryGetValue(id, out var hostname)
                ? Task.FromResult(Result<DockerContainerInspect>.Success(new DockerContainerInspect(id, hostname, [], [], [])))
                : Ns<DockerContainerInspect>();
        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Ns<string>();
        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct) => Ns();
        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct) => Ns();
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
        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct) => Ns();
        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct) => Ns<IReadOnlyList<DockerSwarmNode>>();
        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => Ns();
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

    [Fact]
    public async Task StopSelf_MissingContainer_ReturnsFailed_NotFalseSuccess()
    {
        var engine = new FakeEngine();
        var driver = new SwarmEtcdNodeDriver("tcp://mgr:2376", new FakeFactory(engine), null);
        (await driver.StopSelfAsync("etcd-seed", CancellationToken.None)).IsSuccess.Should().BeFalse();
        engine.StoppedContainers.Should().BeEmpty();
    }

    [Fact]
    public async Task StopSelf_ExistingContainer_StopsIt()
    {
        var engine = new FakeEngine
        {
            Containers = [new DockerContainer("id1", ["etcd-seed"], "running", "img", new Dictionary<string, string>())],
        };
        var driver = new SwarmEtcdNodeDriver("tcp://mgr:2376", new FakeFactory(engine), null);
        (await driver.StopSelfAsync("etcd-seed", CancellationToken.None)).IsSuccess.Should().BeTrue();
        engine.StoppedContainers.Should().Equal("etcd-seed");
    }

    [Fact]
    public async Task StopSelf_SwarmTaskContainer_DifferentName_ResolvedByHostname()
    {
        var engine = new FakeEngine
        {
            Containers = [new DockerContainer("id2", ["etcd-node-00a3-7f3c9a21b4e60d58.1.abc"], "running", "img", new Dictionary<string, string>())],
        };
        engine.Hostnames["id2"] = "etcd-node-00a3-7f3c9a21b4e60d58";
        var driver = new SwarmEtcdNodeDriver("tcp://mgr:2376", new FakeFactory(engine), null);
        (await driver.StopSelfAsync("etcd-node-00a3-7f3c9a21b4e60d58", CancellationToken.None)).IsSuccess.Should().BeTrue();
        engine.StoppedContainers.Should().Equal("id2");
    }
}
