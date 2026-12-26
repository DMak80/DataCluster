// Фейк фасада docker для state machine оркестратора: in-memory контейнеры,
// сети, тома; seed стартует и остаётся running с loopback-публикацией API;
// CompleteSeedBootstrap() по принятому паролю поднимает managed-узлы и
// переводит seed в exited (порядок шагов оркестратора сохраняется).
public sealed class FakeStartupDocker : IStartupDocker
{
    public static string AdminPanelImage => DataCluster.Shared.Core.Docker.BranchImageName.For("datacluster/adminpanel");

    // Валидное managed-имя etcd-node-<i>-<n> (04-placement.md §2.1) для тестовых ригов.
    public static string ManagedName(int k, string installationId = "00a3")
        => $"etcd-node-{installationId}-{k:x16}";

    // Управляемый сервис adminpanel-<i> (ContourServiceName.For).
    public static string AdminPanelName(string installationId = "00a3")
        => AdminPanelSpecBuilder.Name(installationId);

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
    public Func<ContainerSpec, string, Task<Result>>? CreateHook { get; set; }
    public List<(ContainerSpec Spec, string Name)> CreateAttempts { get; } = [];
    public Func<Result<DockerContainerInspect>>? InspectAdminpanelHook { get; set; }
    public Func<Result<bool>>? NetworkExistsHook { get; set; }
    public bool CreateAdminpanelOnSeedStart { get; set; } = true;
    public Func<string, Task>? PanelWaitInspectHook { get; set; }
    public Func<string, Task>? PanelWaitListHook { get; set; }
    public Func<Task<Result<bool>>>? ImageHook { get; set; }

    public int BootstrapHostPort { get; set; } = FreeLoopbackPort();
    public string? PublishedBootstrapHostIp { get; set; } = SeedSpecBuilder.BootstrapHostIp;
    public bool PublishBootstrapPortOnStart { get; set; } = true;
    // Для теста границы «ровно одна привязка»: дополнительная loopback-привязка 8080 (null — нет).
    public int? DuplicateBootstrapHostPort { get; set; }

    private static int FreeLoopbackPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public void CompleteSeedBootstrap()
    {
        if (!Containers.TryGetValue(SeedSpecBuilder.SeedName, out var seed) || seed.State != "running")
            return;
        var nodeCount = Created
            .Where(c => c.Name == SeedSpecBuilder.SeedName)
            .Select(c => c.Spec.Env is null ? 3 : int.Parse(
                c.Spec.Env["ETCDNODE_NODES"], System.Globalization.CultureInfo.InvariantCulture))
            .DefaultIfEmpty(3).Last();
        var network = seed.Networks.FirstOrDefault() ?? "datacluster-contour";
        for (var k = 1; k <= nodeCount; k++)
            Containers[ManagedName(k)] = new ContainerRecord(ManagedName(k), "running", [network]);
        Containers[SeedSpecBuilder.SeedName] = seed with { State = "exited", Ports = [] };
        if (CreateAdminpanelOnSeedStart)
        {
            var panel = AdminPanelName();
            Containers[panel] = new ContainerRecord(
                panel, "running", [network], HealthStatus: "healthy");
        }
    }

    public sealed record ContainerRecord(
        string Name, string State, string[] Networks, string? HealthStatus = null, PortMap[]? Ports = null,
        IReadOnlyDictionary<string, string>? Labels = null, string? Id = null);

    public bool PingOk { get; set; } = true;

    public string DockerHostName { get; set; } = "docker-host";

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

    public Task<Result<DockerHostInfo>> GetHostInfoAsync(CancellationToken ct)
        => Task.FromResult(Result<DockerHostInfo>.Success(new DockerHostInfo(DockerHostName)));

    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => ImageHook is not null
        ? ImageHook()
        : Task.FromResult(Result<bool>.Success(Images.Contains(image)));

    public Task<Result<bool>> NetworkExistsAsync(string name, CancellationToken ct)
        => Task.FromResult(NetworkExistsHook is not null
            ? NetworkExistsHook()
            : Result<bool>.Success(Networks.Contains(name)));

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

    public async Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
    {
        if (PanelWaitListHook is not null)
            await PanelWaitListHook(namePrefix);
        // docker-семантика: all=false — только running-контейнеры.
        IEnumerable<FakeStartupDocker.ContainerRecord> source = Containers.Values
            .Where(c => c.Name.StartsWith(namePrefix, StringComparison.Ordinal));
        if (!all)
            source = source.Where(c => c.State == "running");
        IReadOnlyList<DockerContainer> list = source
            .Select(c => new DockerContainer(c.Id ?? c.Name, [c.Name], c.State, StartupDefaults.Image, c.Labels))
            .ToList();
        return Result<IReadOnlyList<DockerContainer>>.Success(list);
    }

    public async Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
    {
        if (PanelWaitInspectHook is not null)
            await PanelWaitInspectHook(id);
        if (InspectAdminpanelHook is not null
            && ContourServiceName.TryInstallationId(id, AdminPanelSpecBuilder.ServiceType, out _))
            return InspectAdminpanelHook();
        if (!Containers.TryGetValue(id, out var record))
            return Result<DockerContainerInspect>.Failed(
                new DockerHttpException("GET", $"/containers/{id}/json", 404, "No such container"));
        return Result<DockerContainerInspect>.Success(
            new DockerContainerInspect(id, record.Name, [], [], record.Ports ?? [],
                Running: record.State == "running", Networks: record.Networks,
                HealthStatus: record.HealthStatus));
    }

    public async Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
    {
        CreateAttempts.Add((spec, name));
        if (CreateHook is not null)
        {
            var hook = await CreateHook(spec, name);
            if (!hook.IsSuccess)
                return hook;
        }

        Created.Add((spec, name));
        Containers[name] = new ContainerRecord(name, "created", spec.Network is null ? [] : [spec.Network], Labels: spec.Labels);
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

        // adminpanel сразу Running/healthy; seed остаётся Running с публикацией
        // API до CompleteSeedBootstrap() по принятому паролю.
        if (ContourServiceName.TryInstallationId(idOrName, AdminPanelSpecBuilder.ServiceType, out _))
            Containers[idOrName] = Containers[idOrName] with
            {
                State = "running",
                HealthStatus = "healthy",
            };

        if (idOrName == SeedSpecBuilder.SeedName)
        {
            var spec = Created.Last(c => c.Name == SeedSpecBuilder.SeedName).Spec;
            var published = PublishBootstrapPortOnStart
                ? spec.Ports
                    .Where(p => p.ContainerPort == SeedSpecBuilder.ApiContainerPort
                        && p.HostPort == 0 && p.HostIp == SeedSpecBuilder.BootstrapHostIp)
                    .Select(_ => new PortMap(
                        SeedSpecBuilder.ApiContainerPort, BootstrapHostPort, PublishedBootstrapHostIp))
                    .Concat(DuplicateBootstrapHostPort is { } duplicate
                        ? new[] { new PortMap(
                            SeedSpecBuilder.ApiContainerPort, duplicate, PublishedBootstrapHostIp) }
                        : Array.Empty<PortMap>())
                    .ToArray()
                : [];
            Containers[idOrName] = Containers[idOrName] with { State = "running", Ports = published };
        }

        return Result.Success();
    }

    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
    {
        if (Containers.TryGetValue(idOrName, out var record))
            Containers[idOrName] = record with { State = "exited", Ports = [] };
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
