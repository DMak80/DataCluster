using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class DeprovisioningProcessTests
{
    private const string Cluster = "demo";
    private const string ConfigKey = "/s3/clusters/demo/config";
    private const string ClaimKey = "/s3worker/claims/demo";
    private const string WorkKey = "/s3worker/work/demo";
    private const string PortAllocKey = "/s3worker/portalloc/demo";

    private static readonly string[] ExactPrefixes =
    [
        "/s3/clusters/demo/",
        "/s3worker/work/demo",
        "/s3worker/claims/demo",
        "/s3worker/portalloc/demo",
        "/s3worker/rotations/demo",
        "/s3worker/probes/demo",
    ];

    private static Stage4Rig CreateRig(bool withDockerObjects = true)
    {
        var store = new Stage4SettingsStore(new Dictionary<string, string?>
        {
            [ConfigKey] = """{"platform":"owns3","nodes":1,"created_unix":1000,"state":"TO_REMOVE"}""",
            ["/s3/clusters/demo/endpoints"] = "\"s3w-demo-e1:9000\"",
            ["/s3/clusters/demo/nodes/e1/placement"] = """{"docker_host":"local"}""",
            ["/s3/clusters/demo/nodes/e1/resources"] = """{"cpu":"2","mem":"4Gi","disk":"20Gi"}""",
            ["/s3/clusters/demo/nodes/e1/state"] = "\"RUNNING\"",
            ["/s3/clusters/demo/nodes/e1/placed_on"] = "local",
            [PortAllocKey] = """{"e1":{"dns":"s3w-demo-e1","s3":9000}}""",
            ["/s3worker/rotations/demo/active"] = """{"phase":"requested"}""",
            ["/s3worker/probes/demo/ondemand"] = """{"phase":"requested"}""",
            ["/s3/clusters/other/config"] = """{"platform":"owns3","nodes":0,"created_unix":1000}""",
        });
        var rig = new Stage4Rig(store);
        if (withDockerObjects)
        {
            rig.Engine.Containers.AddRange([
                new DockerContainer("c1", ["/s3w-demo-e1"], "running", "owns3:dev",
                    new Dictionary<string, string> { ["s3worker"] = "demo" }),
                new DockerContainer("c2", ["/s3w-demo-orphan"], "running", "owns3:dev",
                    new Dictionary<string, string> { ["s3worker"] = "other" }),
                new DockerContainer("c3", ["/etcd-node-1"], "running", "etcd:dev",
                    new Dictionary<string, string>()),
            ]);
            rig.Engine.Volumes.AddRange(["s3w-demo-e1-data", "s3w-demo-orphan-data", "foreign-volume"]);
            rig.Engine.VolumeLabels["s3w-demo-e1-data"] = new Dictionary<string, string> { ["s3worker"] = "demo" };
            rig.Engine.VolumeLabels["s3w-demo-orphan-data"] = new Dictionary<string, string> { ["s3worker"] = "other" };
        }
        return rig;
    }

    [Fact]
    public async Task X1_RemovingMarkersBeforeDocker()
    {
        var rig = CreateRig();
        rig.Store.OnWrite = (key, _) =>
        {
            if (key == "/s3/clusters/demo/nodes/e1/state"
                && string.Equals(rig.Store.Values[key], "REMOVING", StringComparison.Ordinal))
                rig.Engine.RemoveContainerCalls.Should().Be(0, "REMOVING пишется до docker-мутаций");
        };

        var process = new DeprovisioningProcess(
            rig.Repository, rig.Claims, rig.Gateway, rig.PortAlloc, "worker-a", rig.Clock);
        var result = await process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.RemoveContainerCalls.Should().Be(1);
        rig.Store.WriteHistory.Should().Contain("\"REMOVING\"");
        rig.Store.WriteHistory.Should().Contain(v => v.Contains("\"op\":\"deprovision\"")
                                                     && v.Contains("\"phase\":\"started\""));

        // Потеря клэйма между X1 и X2: живая сверка прерывает тик до docker-сноса.
        var lost = CreateRig();
        lost.Store.OnWrite = (key, value) =>
        {
            if (key == WorkKey && value?.Contains("\"phase\":\"removing-marked\"") == true)
                lost.StealClaim();
        };
        var lostResult = await new DeprovisioningProcess(
            lost.Repository, lost.Claims, lost.Gateway, lost.PortAlloc, "worker-a", lost.Clock)
            .RunAsync(Cluster, CancellationToken.None);
        lostResult.IsSuccess.Should().BeFalse();
        lostResult.Error!.Message.Should().Contain("cluster claim lost");
        lost.Engine.RemoveContainerCalls.Should().Be(0);
        lost.Store.DeletePrefixes.Should().BeEmpty();
        lost.Store.Values[ClaimKey].Should().Contain("worker-b");
    }

    [Fact]
    public async Task X2_DockerBeforeEtcdAndPrefixLabelOnly()
    {
        var rig = CreateRig();
        rig.Store.OnDelete = _ =>
            rig.Engine.RemoveContainerCalls.Should().BeGreaterThan(0, "сначала docker, потом etcd");

        var process = new DeprovisioningProcess(
            rig.Repository, rig.Claims, rig.Gateway, rig.PortAlloc, "worker-a", rig.Clock);
        var result = await process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.RemoveContainerCalls.Should().Be(1);
        rig.Engine.RemoveVolumeCalls.Should().Be(1);
        rig.Engine.Containers.Should().ContainSingle(c => c.Id == "c2", "чужие контейнеры не трогаются");
        rig.Engine.Containers.Should().ContainSingle(c => c.Id == "c3");
        rig.Engine.Volumes.Should().Equal("s3w-demo-orphan-data", "foreign-volume");
        rig.Store.Values.Should().NotContainKey(PortAllocKey, "закрепления portalloc очищены");
        rig.Store.DeletePrefixes.Should().ContainSingle(p => p.Length == 1 && p[0] == PortAllocKey);

        // 404 при повторном сносе: RemoveNodeAsync дважды на одном (host, instance),
        // затем повторный X2 с устаревшим листингом docker-объектов.
        var notFoundRig = CreateRig();
        var notFoundEngine = new NotFoundTolerantDockerEngine(notFoundRig.Engine);
        var notFoundGateway = new DockerNodeGateway(
            notFoundRig.Options, new NotFoundTolerantFactory(notFoundEngine),
            notFoundRig.EnvComposer, new HttpClient(notFoundRig.Health), _ => null);
        var firstRemove = await notFoundGateway.RemoveNodeAsync("local", "demo", "e1", true, CancellationToken.None);
        firstRemove.IsSuccess.Should().BeTrue(firstRemove.Error?.Message);
        var secondRemove = await notFoundGateway.RemoveNodeAsync("local", "demo", "e1", true, CancellationToken.None);
        secondRemove.IsSuccess.Should().BeTrue("404 при повторном сносе = ок (DockerEngine 404-толерантен)");
        notFoundEngine.NotFoundCalls.Should().BeGreaterThanOrEqualTo(2, "контейнер и volume уже удалены");

        notFoundEngine.ReportStaleObjects = true;
        var repeated = await new DeprovisioningProcess(
            notFoundRig.Repository, notFoundRig.Claims, notFoundGateway,
            notFoundRig.PortAlloc, "worker-a", notFoundRig.Clock)
            .RunAsync(Cluster, CancellationToken.None);
        repeated.IsSuccess.Should().BeTrue(repeated.Error?.Message);
        notFoundEngine.NotFoundCalls.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public async Task X3_ExactPrefixesDeletedAndIdempotent()
    {
        var rig = CreateRig();
        rig.Store.OnDelete = prefixes =>
        {
            if (prefixes.Contains("/s3/clusters/demo/"))
                rig.Store.WriteHistory.Last().Should().Contain("\"phase\":\"done\"",
                    "финальная фаза done фиксируется до удаления");
        };

        var process = new DeprovisioningProcess(
            rig.Repository, rig.Claims, rig.Gateway, rig.PortAlloc, "worker-a", rig.Clock);
        var result = await process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Store.DeletePrefixes.Should().ContainSingle(p => p.Length == ExactPrefixes.Length && p.SequenceEqual(ExactPrefixes));
        rig.Store.Values.Should().NotContainKey(ConfigKey);
        rig.Store.Values.Should().NotContainKey(WorkKey);
        rig.Store.Values.Should().NotContainKey(ClaimKey);
        rig.Store.Values.Should().NotContainKey(PortAllocKey);
        rig.Store.Values.Keys.Should().Equal(new[] { "/s3/clusters/other/config" }, "чужой кластер не задет");

        // Повторный settings/delete удаляет 0 ключей; повторный тик B журнал не пересоздаёт.
        var secondDelete = await rig.Repository.DeleteAsync(ExactPrefixes, CancellationToken.None);
        secondDelete.IsSuccess.Should().BeTrue(secondDelete.Error?.Message);
        secondDelete.Value.Should().Be(0);
        var writesBefore = rig.Store.Writes;
        var again = await process.RunAsync(Cluster, CancellationToken.None);
        again.IsSuccess.Should().BeTrue(again.Error?.Message);
        rig.Store.Writes.Should().Be(writesBefore);
        rig.Store.Values.Should().NotContainKey(WorkKey);

        // Потеря клэйма между X2 и X3: 6 точных префиксов не удаляются.
        var lost = CreateRig();
        lost.Store.OnDelete = prefixes =>
        {
            if (prefixes.Contains(PortAllocKey))
                lost.StealClaim();
        };
        var lostResult = await new DeprovisioningProcess(
            lost.Repository, lost.Claims, lost.Gateway, lost.PortAlloc, "worker-a", lost.Clock)
            .RunAsync(Cluster, CancellationToken.None);
        lostResult.IsSuccess.Should().BeFalse();
        lostResult.Error!.Message.Should().Contain("cluster claim lost");
        lost.Engine.RemoveContainerCalls.Should().Be(1, "X2 выполнен под живым клэймом");
        lost.Store.DeletePrefixes.Should().NotContain(p => p.Length == ExactPrefixes.Length);
        lost.Store.Values.Should().ContainKey(ConfigKey);
        lost.Store.Values[ClaimKey].Should().Contain("worker-b");
    }
}

internal sealed class NotFoundTolerantFactory(IDockerEngine engine) : DockerEngineFactory
{
    public override IDockerEngine Create(string endpoint, string? hostAlias = null) => engine;
}

// Эмуляция 404-толерантности DockerEngine.cs:299-322,447-455 на уже удалённых
// объектах: фейк Task 3 (FakeDockerEngine) не модифицируется.
internal sealed class NotFoundTolerantDockerEngine(FakeDockerEngine inner) : IDockerEngine, IDockerVolumeInspector
{
    public int NotFoundCalls { get; private set; }
    public bool ReportStaleObjects { get; set; }

    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
    {
        if (!inner.Containers.Any(c => c.Id == idOrName || c.Names.Contains("/" + idOrName)))
        {
            NotFoundCalls++;
            return Task.FromResult(Result.Success());
        }
        return inner.RemoveContainerAsync(idOrName, force, ct);
    }

    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct)
    {
        if (!inner.Volumes.Contains(name))
        {
            NotFoundCalls++;
            return Task.FromResult(Result.Success());
        }
        return inner.RemoveVolumeAsync(name, ct);
    }

    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
        => ReportStaleObjects
            ? Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success([
                new DockerContainer("stale", ["/s3w-demo-e1"], "running", "owns3:dev",
                    new Dictionary<string, string> { ["s3worker"] = "demo" })]))
            : inner.ListContainersAsync(namePrefix, all, ct);

    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
        => ReportStaleObjects
            ? Task.FromResult(Result<IReadOnlyList<string>>.Success(["s3w-demo-e1-data"]))
            : inner.ListVolumesAsync(namePrefix, ct);

    public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(string name, CancellationToken ct)
        => ReportStaleObjects
            ? Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(
                new Dictionary<string, string> { ["s3worker"] = "demo" }))
            : inner.GetVolumeLabelsAsync(name, ct);

    public ValueTask DisposeAsync() => inner.DisposeAsync();
    public Task<Result> PingAsync(CancellationToken ct) => inner.PingAsync(ct);
    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => inner.GetVersionAsync(ct);
    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
        => inner.InspectContainerAsync(id, ct);
    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct)
        => inner.GetContainerLogsAsync(idOrName, tail, ct);
    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        => inner.CreateContainerAsync(spec, name, ct);
    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
        => inner.StartContainerAsync(idOrName, ct);
    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        => inner.StopContainerAsync(idOrName, timeoutSec, ct);
    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct)
        => inner.KillContainerAsync(idOrName, ct);
    public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct)
        => inner.ExecAsync(containerId, cmd, ct);
    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => inner.EnsureNetworkAsync(name, ct);
    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => inner.DeleteNetworkAsync(name, ct);
    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct)
        => inner.NetworkConnectAsync(network, container, ct);
    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
        => inner.VolumeExistsAsync(name, ct);
    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct)
        => inner.ImageExistsAsync(image, ct);
    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
        => inner.EnsureVolumeAsync(name, ct);
    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
        => inner.EnsureVolumeAsync(name, labelKey, label, ct);
    public Task<Result> EnsureVolumeAsync(string name, IReadOnlyDictionary<string, string> labels, CancellationToken ct)
        => inner.EnsureVolumeAsync(name, labels, ct);
    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
        => inner.DeleteVolumeAsync(name, ct);
    public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
        => inner.ListNodesAsync(ct);
    public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct)
        => inner.CreateServiceAsync(spec, ct);
    public Task<Result> RemoveServiceAsync(string name, CancellationToken ct)
        => inner.RemoveServiceAsync(name, ct);
    public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct)
        => inner.ListServicesAsync(namePrefix, ct);
    public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct)
        => inner.ListServiceRecordsAsync(namePrefix, ct);
    public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct)
        => inner.ListTasksAsync(serviceName, ct);
    public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct)
        => inner.BusyPortsAsync(ct);
    public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct)
        => inner.InspectContainerResourcesAsync(name, ct);
    public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct)
        => inner.InspectServiceResourcesAsync(name, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct)
        => inner.InspectContainerEnvAsync(idOrName, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct)
        => inner.InspectServiceEnvAsync(name, ct);
    public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct)
        => inner.InspectContainerCmdAsync(idOrName, ct);
    public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct)
        => inner.InspectServiceCmdAsync(name, ct);
    public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct)
        => inner.InspectNodeEndpointAsync(name, containerPort, ct);
}
