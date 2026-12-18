// Фейк фасада docker для state machine оркестратора: in-memory контейнеры,
// сети, тома; сценарий старта — появление managed-узлов и exit seed'а по
// событию старта seed-контейнера (порядок шагов оркестратора сохраняется).
public sealed class FakeStartupDocker : IStartupDocker
{
    public HashSet<string> Networks { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Volumes { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Images { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ContainerRecord> Containers { get; } = new(StringComparer.Ordinal);
    public List<(ContainerSpec Spec, string Name)> Created { get; } = [];
    public List<string> RemovedContainers { get; } = [];
    public List<string> RemovedVolumes { get; } = [];
    public List<string> DeletedNetworks { get; } = [];

    public Func<Task<Result>>? PingHook { get; set; }
    public Func<Task<Result>>? StartHook { get; set; }
    public Func<Task<Result>>? CreateHook { get; set; }
    public Func<Task<Result<bool>>>? ImageHook { get; set; }

    public sealed record ContainerRecord(string Name, string State, string[] Networks);

    public bool PingOk { get; set; } = true;

    public Task<Result> PingAsync(CancellationToken ct) => PingHook is not null
        ? PingHook()
        : Task.FromResult(PingOk ? Result.Success() : Result.Failed(new ApplicationException("daemon down")));

    public Func<Task<Result<DockerServerVersion>>>? VersionHook { get; set; }

    public string ServerVersion { get; set; } = "27.3.1";

    public string ServerArchitecture { get; set; } = "arm64";

    public Task<Result<DockerServerVersion>> GetServerVersionAsync(CancellationToken ct) => VersionHook is not null
        ? VersionHook()
        : Task.FromResult(Result<DockerServerVersion>.Success(
            new DockerServerVersion(ServerVersion, ServerArchitecture)));

    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => ImageHook is not null
        ? ImageHook()
        : Task.FromResult(Result<bool>.Success(Images.Contains(image)));

    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct)
    {
        Networks.Add(name);
        return Task.FromResult(Result.Success());
    }

    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct)
    {
        Networks.Remove(name);
        DeletedNetworks.Add(name);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
    {
        // docker-семантика: all=false — только running-контейнеры.
        IEnumerable<FakeStartupDocker.ContainerRecord> source = Containers.Values
            .Where(c => c.Name.StartsWith(namePrefix, StringComparison.Ordinal));
        if (!all)
            source = source.Where(c => c.State == "running");
        IReadOnlyList<DockerContainer> list = source
            .Select(c => new DockerContainer(c.Name, [c.Name], c.State, StartupDefaults.Image))
            .ToList();
        return Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(list));
    }

    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
    {
        if (!Containers.TryGetValue(id, out var record))
            return Task.FromResult(Result<DockerContainerInspect>.Failed(new ApplicationException("no such container")));
        return Task.FromResult(Result<DockerContainerInspect>.Success(
            new DockerContainerInspect(id, record.Name, [], [], [],
                Running: record.State == "running", Networks: record.Networks)));
    }

    public async Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
    {
        if (CreateHook is not null)
        {
            var hook = await CreateHook();
            if (!hook.IsSuccess)
                return hook;
        }

        Created.Add((spec, name));
        Containers[name] = new ContainerRecord(name, "created", spec.Network is null ? [] : [spec.Network]);
        return Result.Success();
    }

    public async Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
    {
        if (StartHook is not null)
        {
            var hook = await StartHook();
            if (!hook.IsSuccess)
                return hook;
        }

        Containers[idOrName] = Containers[idOrName] with { State = "running" };

        // Сценарий: seed стартует → bootstrap дошёл до доводки, managed-узлы
        // поднимаются (N — из env спеки seed'а), seed самовыводится (exit) —
        // docker-факты оркестратора.
        if (idOrName == SeedSpecBuilder.SeedName)
        {
            var nodeCount = Created
                .Where(c => c.Name == SeedSpecBuilder.SeedName)
                .Select(c => c.Spec.Env is null
                    ? 3
                    : int.Parse(c.Spec.Env["ETCDNODE_NODES"], System.Globalization.CultureInfo.InvariantCulture))
                .DefaultIfEmpty(3)
                .Last();
            var network = Containers[idOrName].Networks.FirstOrDefault() ?? "datacluster-contour";
            for (var k = 1; k <= nodeCount; k++)
                Containers[$"etcd-node-{k}"] = new ContainerRecord(
                    $"etcd-node-{k}", "running", [network]);
            Containers[idOrName] = Containers[idOrName] with { State = "exited" };
        }

        return Result.Success();
    }

    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
    {
        if (Containers.TryGetValue(idOrName, out var record))
            Containers[idOrName] = record with { State = "exited" };
        return Task.FromResult(Result.Success());
    }

    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
    {
        Containers.Remove(idOrName);
        RemovedContainers.Add(idOrName);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
    {
        IReadOnlyList<string> list = Volumes
            .Where(v => v.StartsWith(namePrefix, StringComparison.Ordinal))
            .ToList();
        return Task.FromResult(Result<IReadOnlyList<string>>.Success(list));
    }

    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
    {
        Volumes.Add(name);
        return Task.FromResult(Result.Success());
    }

    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
    {
        Volumes.Remove(name);
        RemovedVolumes.Add(name);
        return Task.FromResult(Result.Success());
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
