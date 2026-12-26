using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.Docker;

// Managed-узел etcd создаётся БЕЗ host-публикаций (arch/etcdnode/04-placement.md):
// ContainerSpec (plain) и шаблон сервиса (swarm) — без PortMap и extra_hosts;
// полная замена члена — только атрибутированные тома, новый контейнер/новые тома.
public class EtcdNodeDriverContainerSpecTests
{
    private sealed class FakeFactory(IDockerEngine engine) : DockerEngineFactory
    {
        public override IDockerEngine Create(string endpoint, string? hostAlias = null) => engine;
    }

    private sealed class CapturingEngine : IDockerEngine, IDockerVolumeInspector
    {
        public ContainerSpec? CreatedContainer { get; private set; }
        public ServiceSpec? CreatedService { get; private set; }
        public List<ContainerSpec> CreatedContainers { get; } = [];
        public List<string> EnsuredVolumes { get; } = [];
        public List<string> DeletedVolumes { get; } = [];
        public List<string> StartedContainers { get; } = [];
        public List<string> RemovedContainers { get; } = [];
        public List<string> RemovedServices { get; } = [];

        public List<DockerContainer> Containers { get; } = [];
        public List<DockerService> Services { get; } = [];
        public Dictionary<string, DockerContainerInspect> Inspects { get; } = [];
        public Dictionary<string, IReadOnlyDictionary<string, string>?> VolumeLabels { get; } = [];
        public List<string> Volumes { get; } = [];
        public List<DockerTask> Tasks { get; } = [];
        public Func<string, IReadOnlyList<DockerTask>>? ListTasksOverride { get; set; }

        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct)
        {
            IReadOnlyList<DockerContainer> list = Containers
                .Where(c => namePrefix.Length == 0 || c.Names.Any(n => n.StartsWith(namePrefix, StringComparison.Ordinal)))
                .Where(c => all || string.Equals(c.State, "running", StringComparison.OrdinalIgnoreCase))
                .ToList();
            return Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(list));
        }

        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<DockerSwarmNode>>.Success(
                (IReadOnlyList<DockerSwarmNode>)[new DockerSwarmNode("node-id", "node-1", "ready", 0)]));

        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
        {
            EnsuredVolumes.Add(name);
            if (!Volumes.Contains(name))
                Volumes.Add(name);
            VolumeLabels[name] = labelKey is { Length: > 0 } && label is { Length: > 0 }
                ? new Dictionary<string, string> { [labelKey] = label }
                : new Dictionary<string, string>();
            return Task.FromResult(Result.Success());
        }

        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
        {
            EnsuredVolumes.Add(name);
            if (!Volumes.Contains(name))
                Volumes.Add(name);
            VolumeLabels.TryAdd(name, new Dictionary<string, string>());
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(string name, CancellationToken ct)
        {
            if (!Volumes.Contains(name))
                return Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));
            var labels = VolumeLabels.TryGetValue(name, out var stored) ? stored : null;
            return Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(
                labels ?? new Dictionary<string, string>()));
        }

        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
        {
            if (!Volumes.Remove(name))
                // Идемпотентность реального движка (404 = успех): Swarm-снос
                // проходит по node-движкам и manager-движку, фактически один том.
                return Task.FromResult(Result.Success());
            DeletedVolumes.Add(name);
            VolumeLabels.Remove(name);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
            => Task.FromResult(Result<bool>.Success(Volumes.Contains(name)));

        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success(
                (IReadOnlyList<string>)Volumes.Where(v => v.StartsWith(namePrefix, StringComparison.Ordinal))
                    .OrderBy(v => v, StringComparer.Ordinal).ToList()));

        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
            => Inspects.TryGetValue(id, out var inspect)
                ? Task.FromResult(Result<DockerContainerInspect>.Success(inspect))
                : Task.FromResult(Result<DockerContainerInspect>.Failed(
                    new DockerHttpException("GET", $"/containers/{id}/json", 404, "No such container")));

        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
        {
            StartedContainers.Add(idOrName);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
        {
            RemovedContainers.Add(idOrName);
            Containers.RemoveAll(c => c.Names.Contains(idOrName, StringComparer.Ordinal));
            Inspects.Remove(idOrName);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        {
            CreatedContainer = spec;
            CreatedContainers.Add(spec);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct)
        {
            CreatedService = spec;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RemoveServiceAsync(string name, CancellationToken ct)
        {
            RemovedServices.Add(name);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success(
                (IReadOnlyList<string>)Services.Select(s => s.Name)
                    .Where(n => namePrefix.Length == 0 || n.StartsWith(namePrefix, StringComparison.Ordinal))
                    .ToList()));

        public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<DockerService>>.Success(
                (IReadOnlyList<DockerService>)Services
                    .Where(s => namePrefix.Length == 0 || s.Name.StartsWith(namePrefix, StringComparison.Ordinal))
                    .ToList()));

        public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<DockerTask>>.Success(
                ListTasksOverride is { } overrideTasks
                    ? overrideTasks(serviceName)
                    : (IReadOnlyList<DockerTask>)Tasks.ToList()));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        private static Task<Result> Ns() => Task.FromResult(Result.Failed(new NotSupportedException()));
        private static Task<Result<T>> Ns<T>() => Task.FromResult(Result<T>.Failed(new NotSupportedException()));
        public Task<Result> PingAsync(CancellationToken ct) => Ns();
        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Ns<DockerServerVersion>();
        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Ns<string>();
        public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => Ns();
        public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => Ns<string>();
        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => Ns();
        public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => Ns<bool>();
        public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => Ns<IReadOnlySet<(string Host, int Port)>>();
        public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
        public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
        public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
        public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
        public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => Ns<DockerNodeEndpoint?>();
    }

    private const string Name1 = "etcd-node-00a3-7f3c9a21b4e60d58";
    private const string Name2 = "etcd-node-00a3-8f3c9a21b4e60d58";

    private static EtcdNodeSpec Spec(string name = Name1, string host = "local") => new(
        name, host, "img:test",
        Cmd: [], Env: new Dictionary<string, string>(), Network: "contour-net");

    private static PlainEtcdNodeDriver Plain(CapturingEngine engine) => new(
        [new HostEndpoint("local", "unix:///var/run/docker.sock")], new FakeFactory(engine));

    private static SwarmEtcdNodeDriver Swarm(CapturingEngine engine) => new(
        "tcp://mgr:2376", new FakeFactory(engine), [new HostEndpoint("node-1", "tcp://node-1:2376")]);

    private static Dictionary<string, string> MemberLabels() => new() { ["etcdnode"] = "member" };

    [Fact]
    public async Task PlainEnsureNode_ContainerSpecWithoutPortMapAndExtraHosts()
    {
        var engine = new CapturingEngine();
        var driver = Plain(engine);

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
        var driver = Plain(engine);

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
        var driver = Swarm(engine);

        var created = await driver.EnsureNodeAsync(Spec(host: "node-1"), TestContext.Current.CancellationToken);

        created.IsSuccess.Should().BeTrue(created.Error?.Message);
        engine.CreatedService.Should().NotBeNull();
        var service = engine.CreatedService!;
        service.Template.Ports.Should().BeEmpty("managed etcd node service has no published ports");
        service.Template.ExtraHosts.Should().BeNullOrEmpty("managed etcd node does not need host.docker.internal");
        service.Template.RestartPolicy.Should().BeNull(
            "managed etcd node service template does not set docker restart policy");
    }

    // --- Полная замена члена (Q1-a): атрибуция томов и новые объекты ---

    [Fact]
    public async Task PlainEnsureNode_ExistingStoppedContainer_ReturnsFailed_NoVolumeDeleteOrCreate()
    {
        var engine = new CapturingEngine();
        engine.Containers.Add(new DockerContainer("c1", [Name1], "exited", "img:test"));
        var driver = Plain(engine);

        var result = await driver.EnsureNodeAsync(Spec(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse("stopped container is replaced by MembershipProcess under a new random name");
        engine.CreatedContainers.Should().BeEmpty();
        engine.StartedContainers.Should().BeEmpty();
        engine.EnsuredVolumes.Should().BeEmpty();
        engine.DeletedVolumes.Should().BeEmpty();
    }

    [Fact]
    public async Task PlainEnsureNode_ExistingRunningContainer_NotRecreated()
    {
        var engine = new CapturingEngine();
        engine.Containers.Add(new DockerContainer("c1", [Name1], "running", "img:test"));
        var driver = Plain(engine);

        var result = await driver.EnsureNodeAsync(Spec(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        engine.CreatedContainers.Should().BeEmpty();
        engine.StartedContainers.Should().BeEmpty();
        engine.EnsuredVolumes.Should().BeEmpty();
        engine.DeletedVolumes.Should().BeEmpty();
    }

    [Fact]
    public async Task PlainEnsureNode_UnattributedVolume_NotDeleted_NoReuse()
    {
        var engine = new CapturingEngine();
        engine.Volumes.Add(Name1 + "-data");
        engine.VolumeLabels[Name1 + "-data"] = new Dictionary<string, string>();
        var driver = Plain(engine);

        var result = await driver.EnsureNodeAsync(Spec(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse("unattributed volume must not be reused or deleted");
        engine.DeletedVolumes.Should().BeEmpty();
        engine.CreatedContainers.Should().BeEmpty();
        engine.EnsuredVolumes.Should().NotContain(Name1 + "-data", "the old volume was not reused");
    }

    [Fact]
    public async Task PlainEnsureNode_AttributedExistingVolume_Recreated()
    {
        var engine = new CapturingEngine();
        engine.Volumes.Add(Name1 + "-data");
        engine.VolumeLabels[Name1 + "-data"] = MemberLabels();
        var driver = Plain(engine);

        var result = await driver.EnsureNodeAsync(Spec(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        engine.DeletedVolumes.Should().Contain(Name1 + "-data", "attributed volume of a dead node is removed");
        engine.CreatedContainers.Should().ContainSingle().Which.Hostname.Should().Be(Name1);
        engine.EnsuredVolumes.Should().Contain(Name1 + "-data");
        engine.EnsuredVolumes.Should().Contain(Name1 + "-snapshots");
    }

    [Fact]
    public async Task PlainRemoveNode_DeletesOnlyAttributedVolumes()
    {
        var engine = new CapturingEngine();
        engine.Containers.Add(new DockerContainer("c1", [Name1], "exited", "img:test"));
        engine.Inspects[Name1] = new DockerContainerInspect(
            "c1", Name1, [], [], [], Running: false,
            VolumeMounts: [Name1 + "-data", Name1 + "-snapshots", "foreign-data", "attributed-extra"]);
        engine.Volumes.AddRange([Name1 + "-data", Name1 + "-snapshots", "foreign-data", "attributed-extra"]);
        engine.VolumeLabels[Name1 + "-data"] = MemberLabels();
        engine.VolumeLabels[Name1 + "-snapshots"] = MemberLabels();
        engine.VolumeLabels["foreign-data"] = new Dictionary<string, string>();
        engine.VolumeLabels["attributed-extra"] = MemberLabels();
        var driver = Plain(engine);

        var result = await driver.RemoveNodeAsync(Name1, removeVolume: true, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        engine.RemovedContainers.Should().Contain(Name1);
        engine.DeletedVolumes.Should().Contain([Name1 + "-data", Name1 + "-snapshots", "attributed-extra"]);
        engine.DeletedVolumes.Should().NotContain("foreign-data", "unattributed volume is kept");
        engine.Inspects.Should().NotContainKey(Name1,
            "the inspect must be taken before RemoveContainerAsync to see the mounts");
    }

    [Fact]
    public async Task PlainRemoveNode_AbsentContainer_LabeledVolumeDeleted()
    {
        var engine = new CapturingEngine();
        engine.Volumes.AddRange([Name1 + "-data", Name1 + "-snapshots"]);
        engine.VolumeLabels[Name1 + "-data"] = MemberLabels();
        engine.VolumeLabels[Name1 + "-snapshots"] = MemberLabels();
        var driver = Plain(engine);

        var result = await driver.RemoveNodeAsync(Name1, removeVolume: true, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        engine.DeletedVolumes.Should().Contain([Name1 + "-data", Name1 + "-snapshots"]);
    }

    [Fact]
    public async Task PlainRemoveNode_AbsentContainer_UnlabeledVolumeKept()
    {
        var engine = new CapturingEngine();
        engine.Volumes.Add(Name1 + "-data");
        engine.VolumeLabels[Name1 + "-data"] = new Dictionary<string, string>();
        var driver = Plain(engine);

        var result = await driver.RemoveNodeAsync(Name1, removeVolume: true, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        engine.DeletedVolumes.Should().BeEmpty();
        engine.Volumes.Should().Contain(Name1 + "-data");
    }

    [Fact]
    public async Task SwarmRemoveNode_AbsentTask_DeletesOnlyAttributedVolumes()
    {
        var engine = new CapturingEngine();
        engine.Services.Add(new DockerService(Name1, MemberLabels()));
        engine.Volumes.AddRange([Name1 + "-data", Name1 + "-snapshots", "foreign-data"]);
        engine.VolumeLabels[Name1 + "-data"] = MemberLabels();
        engine.VolumeLabels[Name1 + "-snapshots"] = MemberLabels();
        engine.VolumeLabels["foreign-data"] = new Dictionary<string, string>();
        var driver = Swarm(engine);

        var result = await driver.RemoveNodeAsync(Name1, removeVolume: true, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        engine.RemovedServices.Should().Contain(Name1);
        engine.DeletedVolumes.Should().Contain([Name1 + "-data", Name1 + "-snapshots"]);
        engine.DeletedVolumes.Should().NotContain("foreign-data");
    }

    [Fact]
    public async Task SwarmEnsureNode_ExistingStoppedService_ReturnsFailed_NoVolumeDeleteOrCreate()
    {
        var engine = new CapturingEngine();
        engine.Services.Add(new DockerService(Name1, MemberLabels()));
        var driver = Swarm(engine);

        var result = await driver.EnsureNodeAsync(Spec(host: "node-1"), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse("existing swarm service must not be treated as success");
        engine.CreatedService.Should().BeNull();
        engine.CreatedContainers.Should().BeEmpty();
        engine.EnsuredVolumes.Should().BeEmpty();
        engine.DeletedVolumes.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveOldKThenEnsureNewK_CreatesFreshContainerAndNewVolumes()
    {
        var engine = new CapturingEngine();
        engine.Containers.Add(new DockerContainer("c1", [Name1], "exited", "img:test"));
        engine.Inspects[Name1] = new DockerContainerInspect(
            "c1", Name1, [], [], [], Running: false,
            VolumeMounts: [Name1 + "-data", Name1 + "-snapshots"]);
        engine.Volumes.AddRange([Name1 + "-data", Name1 + "-snapshots"]);
        engine.VolumeLabels[Name1 + "-data"] = MemberLabels();
        engine.VolumeLabels[Name1 + "-snapshots"] = MemberLabels();
        var driver = Plain(engine);

        var removed = await driver.RemoveNodeAsync(Name1, removeVolume: true, TestContext.Current.CancellationToken);
        removed.IsSuccess.Should().BeTrue(removed.Error?.Message);
        engine.RemovedContainers.Should().Contain(Name1);
        engine.DeletedVolumes.Should().Contain([Name1 + "-data", Name1 + "-snapshots"]);

        var ensured = await driver.EnsureNodeAsync(Spec(Name2), TestContext.Current.CancellationToken);
        ensured.IsSuccess.Should().BeTrue(ensured.Error?.Message);
        var created = engine.CreatedContainers.Should().ContainSingle().Subject;
        created.Hostname.Should().Be(Name2);
        created.VolumeName.Should().Be(Name2 + "-data");
        created.SnapshotsVolumeName.Should().Be(Name2 + "-snapshots");
        engine.EnsuredVolumes.Should().Contain([Name2 + "-data", Name2 + "-snapshots"]);
        engine.EnsuredVolumes.Should().NotContain([Name1 + "-data", Name1 + "-snapshots"]);
    }

    [Fact]
    public async Task EnsureNode_UsesFullNameForContainerAndVolumes()
    {
        var engine = new CapturingEngine();
        var driver = Plain(engine);

        var ensured = await driver.EnsureNodeAsync(Spec(Name1), TestContext.Current.CancellationToken);

        ensured.IsSuccess.Should().BeTrue(ensured.Error?.Message);
        var created = engine.CreatedContainers.Should().ContainSingle().Subject;
        created.Hostname.Should().Be(Name1);
        created.VolumeName.Should().Be(Name1 + "-data");
        created.SnapshotsVolumeName.Should().Be(Name1 + "-snapshots");
        engine.EnsuredVolumes.Should().Contain([Name1 + "-data", Name1 + "-snapshots"]);

        // ListRunningNodeIdsAsync: только running-контейнеры своего <i> с member-меткой;
        // чужой <i>, stopped/exited, неатрибутированные объекты и тома не попадают.
        engine.Containers.Add(new DockerContainer("c-stopped", [Name2], "exited", "img:test", MemberLabels()));
        engine.Containers.Add(new DockerContainer("c-foreign", [Name2], "running", "img:test"));
        engine.Volumes.AddRange([Name2 + "-data", Name2 + "-snapshots"]);
        var running = await driver.ListRunningNodeIdsAsync(0x00a3, TestContext.Current.CancellationToken);
        running.IsSuccess.Should().BeTrue(running.Error?.Message);
        running.Value.Should().BeEmpty("EnsureNodeAsync только создал spec — running-контейнера в engine ещё нет");
        engine.Containers.Add(new DockerContainer("c-running", [Name1], "running", "img:test", MemberLabels()));
        var runningAfterStart = await driver.ListRunningNodeIdsAsync(0x00a3, TestContext.Current.CancellationToken);
        runningAfterStart.IsSuccess.Should().BeTrue(runningAfterStart.Error?.Message);
        runningAfterStart.Value.Should().NotContain("8f3c9a21b4e60d58",
            "stopped/exited-контейнер и тома не защищают ключи (ListRunningNodeIdsAsync)");
        runningAfterStart.Value.Should().Equal("7f3c9a21b4e60d58");

        // Swarm: только сервисы с member-меткой и running-таском; stopped-сервис и тома не защищают.
        var swarmEngine = new CapturingEngine();
        swarmEngine.Services.Add(new DockerService(Name1, MemberLabels()));
        swarmEngine.Services.Add(new DockerService(Name2, MemberLabels()));
        swarmEngine.Services.Add(new DockerService("etcd-seed", MemberLabels()));
        swarmEngine.ListTasksOverride = svc => svc == Name1
            ? [new DockerTask("t1", "node-1", "running", "node-1", null)]
            : [];
        var swarmRunning = await Swarm(swarmEngine).ListRunningNodeIdsAsync(0x00a3, TestContext.Current.CancellationToken);
        swarmRunning.IsSuccess.Should().BeTrue(swarmRunning.Error?.Message);
        swarmRunning.Value.Should().Equal("7f3c9a21b4e60d58");
    }

    // A6: активные docker-объекты чужого <i> не защищают ключи своего контура.
    [Fact]
    public async Task PlainListRunningNodeIds_IgnoresForeignInstallationId()
    {
        var engine = new CapturingEngine();
        var own = EtcdNodeName.Format(0x00a3, 0x1111111111111111UL);
        var foreign = EtcdNodeName.Format(0x8e52, 0x2222222222222222UL);
        engine.Containers.Add(new DockerContainer("c-own", [own], "running", "img:test", MemberLabels()));
        engine.Containers.Add(new DockerContainer("c-foreign", [foreign], "running", "img:test", MemberLabels()));

        var result = await Plain(engine).ListRunningNodeIdsAsync(0x00a3, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Equal("1111111111111111");
        result.Value.Should().NotContain("2222222222222222");
    }

    [Fact]
    public async Task SwarmListRunningNodeIds_IgnoresForeignInstallationId()
    {
        var engine = new CapturingEngine();
        var own = EtcdNodeName.Format(0x00a3, 0x1111111111111111UL);
        var foreign = EtcdNodeName.Format(0x8e52, 0x2222222222222222UL);
        engine.Services.Add(new DockerService(own, MemberLabels()));
        engine.Services.Add(new DockerService(foreign, MemberLabels()));
        engine.ListTasksOverride = _ => [new DockerTask("t1", "node-1", "running", "node-1", null)];

        var result = await Swarm(engine).ListRunningNodeIdsAsync(0x00a3, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Equal("1111111111111111");
        result.Value.Should().NotContain("2222222222222222");
    }

    // N27: перечисление кандидатов orphan-cleanup / occupiedNames ограничено
    // своим installationId (<i> сразу после etcd-node-); чужой <i> с меткой
    // etcdnode=member и томами -data/-snapshots в список не попадает.
    [Fact]
    public async Task PlainListNodeObjects_FiltersByOwnInstallationId()
    {
        var engine = new CapturingEngine();
        var own = EtcdNodeName.Format(0x00a3, 0x1111111111111111UL);
        var foreign = EtcdNodeName.Format(0x8e52, 0x2222222222222222UL);
        engine.Containers.Add(new DockerContainer("c-own", [own], "running", "img:test", MemberLabels()));
        engine.Containers.Add(new DockerContainer("c-foreign", [foreign], "running", "img:test", MemberLabels()));
        engine.Volumes.AddRange([$"{own}-data", $"{own}-snapshots", $"{foreign}-data", $"{foreign}-snapshots"]);

        var result = await Plain(engine).ListNodeObjectsAsync(0x00a3, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Equal(own, $"{own}-data", $"{own}-snapshots");
        result.Value.Should().NotContain(n => n.Contains("8e52", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SwarmListNodeObjects_FiltersByOwnInstallationId()
    {
        var engine = new CapturingEngine();
        var own = EtcdNodeName.Format(0x00a3, 0x1111111111111111UL);
        var foreign = EtcdNodeName.Format(0x8e52, 0x2222222222222222UL);
        engine.Services.Add(new DockerService(own, MemberLabels()));
        engine.Services.Add(new DockerService(foreign, MemberLabels()));
        engine.Volumes.AddRange([$"{own}-data", $"{own}-snapshots", $"{foreign}-data", $"{foreign}-snapshots"]);

        var result = await Swarm(engine).ListNodeObjectsAsync(0x00a3, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Equal(own, $"{own}-data", $"{own}-snapshots");
        result.Value.Should().NotContain(n => n.Contains("8e52", StringComparison.Ordinal));
    }
}
