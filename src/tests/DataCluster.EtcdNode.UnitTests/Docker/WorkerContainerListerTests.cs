using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.UnitTests.Fakes;

namespace DataCluster.EtcdNode.UnitTests.Docker;

// Перечисление атрибутированных контейнеров типа по docker-факту
// (arch/etcdnode/11-workers.md §3, §5; processes/k-worker-server-cert.md §1).
public class WorkerContainerListerTests
{
    private const string Network = "dc-net";

    [Fact]
    public async Task ListByTypeAsync_ReturnsOnlyAttributedContainersInConfiguredNetwork()
    {
        var engine = new FakeDockerEngine();
        engine.Add(Container("c1", "s3worker-0123456789abcdef", "inst-a", "s3worker", "true", [Network]));
        // Вне сети контура — исключается (fail-closed).
        engine.Add(Container("c2", "s3worker-fedcba9876543210", "inst-b", "s3worker", "true", ["other-net"]));
        // Инспект без данных о сетях — исключается (fail-closed).
        engine.Add(Container("c3", "s3worker-aaaaaaaaaaaaaaaa", "inst-c", "s3worker", "true", null));
        // Другой тип воркера.
        engine.Add(Container("c4", "etcd-node-00a3-7f3c9a21b4e60d58", "inst-d", "etcdnode", "true", [Network]));
        // Неатрибутированные и неполные метки.
        engine.Add(Container("c5", "s3worker-bbbbbbbbbbbbbbbb", "inst-e", "s3worker", "false", [Network]));
        engine.Add(Container("c6", "s3worker-cccccccccccccccc", null, "s3worker", "true", [Network]));
        engine.Add(Container("c7", "s3worker-dddddddddddddddd", "", "s3worker", "true", [Network]));
        using var logger = new CapturingLogger<WorkerContainerLister>();
        var lister = new WorkerContainerLister(engine, Network, logger);

        var result = await lister.ListByTypeAsync("s3worker", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle()
            .Which.Should().Be(new WorkerContainerInfo("inst-a", "s3worker-0123456789abcdef"));
    }

    [Fact]
    public async Task ListByTypeAsync_SortsByInstanceAndDeduplicates()
    {
        var engine = new FakeDockerEngine();
        engine.Add(Container("c3", "s3worker-3333333333333333", "inst-c", "s3worker", "true", [Network]));
        engine.Add(Container("c1", "s3worker-1111111111111111", "inst-a", "s3worker", "true", [Network]));
        engine.Add(Container("c1dup", "s3worker-1111111111111111", "inst-a", "s3worker", "true", [Network]));
        engine.Add(Container("c2", "s3worker-2222222222222222", "inst-b", "s3worker", "true", [Network]));
        using var logger = new CapturingLogger<WorkerContainerLister>();
        var lister = new WorkerContainerLister(engine, Network, logger);

        var result = await lister.ListByTypeAsync("s3worker", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Equal(
            new WorkerContainerInfo("inst-a", "s3worker-1111111111111111"),
            new WorkerContainerInfo("inst-b", "s3worker-2222222222222222"),
            new WorkerContainerInfo("inst-c", "s3worker-3333333333333333"));
    }

    [Fact]
    public async Task ListByTypeAsync_DockerError_ReturnsFailed()
    {
        var engine = new FakeDockerEngine();
        engine.Add(Container("c1", "s3worker-0123456789abcdef", "inst-a", "s3worker", "true", [Network]));
        using var logger = new CapturingLogger<WorkerContainerLister>();
        var lister = new WorkerContainerLister(engine, Network, logger);

        engine.ListError = new ApplicationException("docker list failed");
        var listFailure = await lister.ListByTypeAsync("s3worker", CancellationToken.None);
        listFailure.IsSuccess.Should().BeFalse();

        engine.ListError = null;
        engine.InspectError = new ApplicationException("docker inspect failed");
        var inspectFailure = await lister.ListByTypeAsync("s3worker", CancellationToken.None);
        inspectFailure.IsSuccess.Should().BeFalse();
    }

    private static (DockerContainer Container, string[]? Networks) Container(
        string id, string name, string? instance, string type, string managed, string[]? networks)
    {
        var labels = new Dictionary<string, string>
        {
            ["datacluster.managed"] = managed,
            ["datacluster.worker.type"] = type,
        };
        if (instance is not null)
            labels["datacluster.worker.instance"] = instance;
        return (new DockerContainer(id, [$"/{name}"], "running", "image", labels), networks);
    }

    // Фейк docker-движка: только ListContainersAsync/InspectContainerAsync,
    // остальные методы не участвуют в перечислении контейнеров.
    private sealed class FakeDockerEngine : IDockerEngine
    {
        private readonly List<(DockerContainer Container, string[]? Networks)> _items = [];

        public Exception? ListError { get; set; }
        public Exception? InspectError { get; set; }

        public void Add((DockerContainer Container, string[]? Networks) item) => _items.Add(item);

        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct)
            => Task.FromResult(ListError is { } error
                ? Result<IReadOnlyList<DockerContainer>>.Failed(error)
                : Result<IReadOnlyList<DockerContainer>>.Success(_items.Select(i => i.Container).ToArray()));

        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
        {
            if (InspectError is { } error)
                return Task.FromResult(Result<DockerContainerInspect>.Failed(error));
            var networks = _items.First(i => i.Container.Id == id).Networks;
            return Task.FromResult(Result<DockerContainerInspect>.Success(
                new DockerContainerInspect(id, "", [], [], [], Networks: networks)));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<Result> PingAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => throw new NotSupportedException();
    }
}
