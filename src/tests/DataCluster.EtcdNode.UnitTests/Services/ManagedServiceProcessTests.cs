using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.Services;

// Лидерский процесс e-services (arch/etcdnode/processes/e-services.md §4–§7):
// 404 inspect = ABSENT, иной inspect-отказ = FAILED без мутаций, дрифт replace.
public class ManagedServiceProcessTests
{
    private const string Network = "service-net";
    private const string ImageId = "sha256:image-id";

    private static ServiceDeclaration Declaration(
        string name = "app",
        IReadOnlyDictionary<string, string>? env = null,
        IReadOnlyList<ServicePort>? ports = null,
        bool apiClient = false)
        => new(name, "probe:dev", 1,
            ports ?? [new ServicePort(8080, 18080)],
            env ?? new Dictionary<string, string> { ["FLAG"] = "on" },
            apiClient);

    [Fact]
    public async Task Inspect404_IsAbsent_CreatesAndStarts_CanonicalSpec()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle().Which.Should().Be("app");
        docker.Removed.Should().BeEmpty();
        var (name, spec) = docker.Created.Single();
        name.Should().Be("app");
        spec.Image.Should().Be("probe:dev");
        spec.Ports.Should().ContainSingle().Which.Should().Be(new PortMap(8080, 18080));
        spec.Hostname.Should().Be("app");
        spec.Network.Should().Be(Network);
        spec.NetworkAliases.Should().Equal("app");
        spec.Env.Should().NotBeNull();
        spec.Env!["FLAG"].Should().Be("on");
        spec.RestartPolicy.Should().Be("unless-stopped");
        spec.VolumeName.Should().BeNull();
        spec.VolumeDest.Should().BeNull();
        spec.SnapshotsVolumeName.Should().BeNull();
        spec.SnapshotsVolumeDest.Should().BeNull();
        spec.Binds.Should().BeNull();
    }

    [Fact]
    public async Task StoppedService_StartsOnly()
    {
        var docker = new FakeServiceDocker();
        docker.Containers["app"] = Running(actualEnv: ["FLAG=on"]) with { Running = false };
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Started.Should().ContainSingle().Which.Should().Be("app");
        docker.Created.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task RunningService_DoesNothing()
    {
        var docker = new FakeServiceDocker();
        docker.Containers["app"] = Running(actualEnv: ["FLAG=on"]);
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task RunningServiceWithDifferentImageId_ReplacesForce()
    {
        var docker = new FakeServiceDocker();
        docker.Containers["app"] = Running("sha256:other", ["FLAG=on"]);
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle().Which.Name.Should().Be("app");
        docker.Removed.Single().Force.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task RunningServiceWithDifferentEnv_Replaces()
    {
        var docker = new FakeServiceDocker();
        docker.Containers["app"] = Running(actualEnv: ["FLAG=off"]);
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task RunningServiceWithDifferentPorts_Replaces()
    {
        var docker = new FakeServiceDocker();
        docker.Containers["app"] = Running(
            actualEnv: ["FLAG=on"],
            ports: [new PortMap(8080, 18081)]);
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task FirstServiceFailure_DoesNotBlockSecondService()
    {
        var docker = new FakeServiceDocker();
        docker.Containers["first"] = Running(actualEnv: ["FLAG=on"]) with { Running = false };
        docker.FailStartNames.Add("first");
        var process = NewProcess(docker, Declaration("first"), Declaration("second"));

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse("first service start failed");
        docker.Started.Should().Contain("second");
    }

    [Fact]
    public async Task InspectUnreachable_FailsServiceAndTick()
    {
        var docker = new FakeServiceDocker
        {
            InspectError = new DockerHttpException("GET", "/inspect", 503, "unreachable"),
        };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = new ManagedServiceProcess(
            docker,
            () => new ServiceCatalog([Declaration()], []),
            () => Network,
            () => "Plain",
            logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("service=app")
            && e.Message.Contains("operation=container-inspect")
            && e.Message.Contains("unreachable"));
    }

    [Fact]
    public async Task SwarmMode_DoesNothing()
    {
        var docker = new FakeServiceDocker();
        var process = NewProcess(docker, [Declaration()], mode: "Swarm");

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyNetwork_FailsWithoutOperations()
    {
        var docker = new FakeServiceDocker();
        var process = NewProcess(docker, [Declaration()], network: "");

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ImageInspectFailed_FailsServiceAndTick()
    {
        var docker = new FakeServiceDocker
        {
            InspectError = FakeServiceDocker.NotFound(),
            ImageInspectError = new ApplicationException("image inspect failed"),
        };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = new ManagedServiceProcess(
            docker,
            () => new ServiceCatalog([Declaration()], []),
            () => Network,
            () => "Plain",
            logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("service=app")
            && e.Message.Contains("operation=image-inspect")
            && e.Message.Contains("image inspect failed"));
    }

    [Fact]
    public async Task ImageIdMissing_FailsServiceAndTick()
    {
        var docker = new FakeServiceDocker
        {
            InspectError = FakeServiceDocker.NotFound(),
            ImageExists = false,
        };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = new ManagedServiceProcess(
            docker,
            () => new ServiceCatalog([Declaration()], []),
            () => Network,
            () => "Plain",
            logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
    }

    private static ManagedServiceProcess NewProcess(
        FakeServiceDocker docker,
        params ServiceDeclaration[] services)
        => NewProcess(docker, (IReadOnlyList<ServiceDeclaration>)services);

    private static ManagedServiceProcess NewProcess(
        FakeServiceDocker docker,
        IReadOnlyList<ServiceDeclaration> services,
        string mode = "Plain",
        string network = Network)
        => new(
            docker,
            () => new ServiceCatalog(services, []),
            () => network,
            () => mode,
            NullLogger<ManagedServiceProcess>.Instance);

    private static DockerContainerInspect Running(
        string imageId = ImageId,
        string[]? actualEnv = null,
        PortMap[]? ports = null)
        => new(
            "container-id", "app", ["app"], actualEnv ?? [],
            ports ?? [new PortMap(8080, 18080)],
            Running: true, ImageId: imageId);

    private sealed class FakeServiceDocker : IManagedServiceDocker
    {
        public Dictionary<string, DockerContainerInspect> Containers { get; } = [];
        public List<(string Name, ContainerSpec Spec)> Created { get; } = [];
        public List<string> Started { get; } = [];
        public List<(string Name, bool Force)> Removed { get; } = [];
        public HashSet<string> FailStartNames { get; } = [];
        public Exception? InspectError { get; set; }
        public Exception? ImageInspectError { get; set; }
        public bool ImageExists { get; set; } = true;
        public List<string> Requests { get; } = [];

        public static DockerHttpException NotFound()
            => new("GET", "/containers/app/json", 404, "No such container");

        public Task<Result> PingAsync(CancellationToken ct)
        {
            Requests.Add("ping");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct)
        {
            Requests.Add("version");
            return Task.FromResult(Result<DockerServerVersion>.Success(new DockerServerVersion("v1", "amd64")));
        }

        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct)
        {
            Requests.Add("list-containers");
            IReadOnlyList<DockerContainer> containers = Containers.Select(p =>
                new DockerContainer(p.Value.Id, [$"/{p.Key}"],
                    p.Value.Running == true ? "running" : "exited", "probe:dev")).ToArray();
            return Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(containers));
        }

        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
        {
            Requests.Add("inspect");
            if (InspectError is { } error)
                return Task.FromResult(Result<DockerContainerInspect>.Failed(error));
            if (Containers.TryGetValue(id, out var inspect))
                return Task.FromResult(Result<DockerContainerInspect>.Success(inspect));
            return Task.FromResult(Result<DockerContainerInspect>.Failed(NotFound()));
        }

        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct)
        {
            Requests.Add("logs");
            return Task.FromResult(Result<string>.Success(""));
        }

        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        {
            Requests.Add("create");
            Created.Add((name, spec));
            Containers[name] = new DockerContainerInspect(
                $"id-{name}", spec.Hostname, spec.NetworkAliases?.ToArray() ?? [], [.. env(spec.Env)], [.. spec.Ports],
                Running: false, ImageId: "probe:dev");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
        {
            Requests.Add("start");
            if (FailStartNames.Contains(idOrName))
                return Task.FromResult(Result.Failed(new ApplicationException("start failed")));
            Started.Add(idOrName);
            if (Containers.TryGetValue(idOrName, out var inspect))
                Containers[idOrName] = inspect with { Running = true };
            return Task.FromResult(Result.Success());
        }

        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        {
            Requests.Add("stop");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct)
        {
            Requests.Add("kill");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
        {
            Requests.Add("remove");
            Removed.Add((idOrName, force));
            Containers.Remove(idOrName);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<string>> ExecAsync(
            string containerId, IReadOnlyList<string> cmd, CancellationToken ct)
        {
            Requests.Add("exec");
            return Task.FromResult(Result<string>.Success(""));
        }

        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct)
        {
            Requests.Add("ensure-network");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct)
        {
            Requests.Add("delete-network");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct)
        {
            Requests.Add("network-connect");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct)
        {
            Requests.Add("remove-volume");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
        {
            Requests.Add("volume-exists");
            return Task.FromResult(Result<bool>.Success(false));
        }

        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct)
        {
            Requests.Add("image-exists");
            return Task.FromResult(Result<bool>.Success(ImageExists));
        }

        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
        {
            Requests.Add("ensure-volume");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
        {
            Requests.Add("list-volumes");
            return Task.FromResult(Result<IReadOnlyList<string>>.Success([]));
        }

        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
        {
            Requests.Add("ensure-volume-labeled");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
        {
            Requests.Add("delete-volume");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
        {
            Requests.Add("list-nodes");
            return Task.FromResult(Result<IReadOnlyList<DockerSwarmNode>>.Success([]));
        }

        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct)
        {
            Requests.Add("create-service");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RemoveServiceAsync(string name, CancellationToken ct)
        {
            Requests.Add("remove-service");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct)
        {
            Requests.Add("list-services");
            return Task.FromResult(Result<IReadOnlyList<string>>.Success([]));
        }

        public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct)
        {
            Requests.Add("list-service-records");
            return Task.FromResult(Result<IReadOnlyList<DockerService>>.Success([]));
        }

        public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct)
        {
            Requests.Add("list-tasks");
            return Task.FromResult(Result<IReadOnlyList<DockerTask>>.Success([]));
        }

        public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct)
        {
            Requests.Add("busy-ports");
            IReadOnlySet<(string Host, int Port)> ports = new HashSet<(string Host, int Port)>();
            return Task.FromResult(Result<IReadOnlySet<(string Host, int Port)>>.Success(ports));
        }

        public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct)
        {
            Requests.Add("container-resources");
            return Task.FromResult(Result<NodeLimits?>.Success(null));
        }

        public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct)
        {
            Requests.Add("service-resources");
            return Task.FromResult(Result<NodeLimits?>.Success(null));
        }

        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct)
        {
            Requests.Add("container-env");
            return Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));
        }

        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct)
        {
            Requests.Add("service-env");
            return Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));
        }

        public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct)
        {
            Requests.Add("container-cmd");
            return Task.FromResult(Result<IReadOnlyList<string>?>.Success(null));
        }

        public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct)
        {
            Requests.Add("service-cmd");
            return Task.FromResult(Result<IReadOnlyList<string>?>.Success(null));
        }

        public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct)
        {
            Requests.Add("node-endpoint");
            return Task.FromResult(Result<DockerNodeEndpoint?>.Success(null));
        }

        public Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct)
        {
            Requests.Add("image-id");
            if (ImageInspectError is { } error)
                return Task.FromResult(Result<string?>.Failed(error));
            return Task.FromResult(Result<string?>.Success(ImageExists ? "sha256:image-id" : null));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private static string[] env(IReadOnlyDictionary<string, string>? source)
            => source?.Select(p => $"{p.Key}={p.Value}").ToArray() ?? [];
    }
}
