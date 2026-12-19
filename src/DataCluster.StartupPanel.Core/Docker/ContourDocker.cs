using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Адаптер фасада панели над IDockerEngine (arch/startup-panel/01-module.md §3):
/// движок создаётся фабрикой ИЗ параметров docker-подключения
/// (<see cref="DockerSettings"/> — arch/startup-panel/02-api.md §2.1; дефолт —
/// локальный сокет; Engine API v1.44 закреплён фабрикой).</summary>
public sealed class ContourDocker : IStartupDocker, IAsyncDisposable
{
    private readonly DockerEngineFactory _factory;
    private readonly IDockerEngine _engine;
    private readonly IDockerHostInspector _hostInspector;
    private readonly IDockerNetworkInspector _networkInspector;

    public ContourDocker(DockerSettings? settings = null, DockerEngineFactory? factory = null)
    {
        settings ??= new DockerSettings();
        _factory = factory ?? settings.CreateFactory();
        _engine = _factory.Create(settings.Endpoint);
        _hostInspector = _engine as IDockerHostInspector
            ?? throw new ApplicationException("docker engine does not expose host info");
        _networkInspector = _engine as IDockerNetworkInspector
            ?? throw new ApplicationException("docker engine does not expose network inspector");
    }

    public Task<Result> PingAsync(CancellationToken ct) => _engine.PingAsync(ct);

    public Task<Result<DockerServerVersion>> GetServerVersionAsync(CancellationToken ct)
        => _engine.GetVersionAsync(ct);

    public Task<Result<DockerHostInfo>> GetHostInfoAsync(CancellationToken ct)
        => _hostInspector.GetHostInfoAsync(ct);

    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct)
        => _engine.ImageExistsAsync(image, ct);

    public Task<Result<bool>> NetworkExistsAsync(string name, CancellationToken ct)
        => _networkInspector.NetworkExistsAsync(name, ct);

    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct)
        => _engine.EnsureNetworkAsync(name, ct);

    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct)
        => _engine.DeleteNetworkAsync(name, ct);

    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
        => _engine.ListContainersAsync(namePrefix, all, ct);

    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
        => _engine.InspectContainerAsync(id, ct);

    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        => _engine.CreateContainerAsync(spec, name, ct);

    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
        => _engine.StartContainerAsync(idOrName, ct);

    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        => _engine.StopContainerAsync(idOrName, timeoutSec, ct);

    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
        => _engine.RemoveContainerAsync(idOrName, force, ct);

    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
        => _engine.ListVolumesAsync(namePrefix, ct);

    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
        => _engine.EnsureVolumeAsync(name, ct);

    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
        => _engine.DeleteVolumeAsync(name, ct);

    public async ValueTask DisposeAsync()
    {
        await _engine.DisposeAsync();
        await _factory.DisposeAsync();
    }
}
