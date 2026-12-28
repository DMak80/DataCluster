using DataCluster.EtcdNode.Core.Services;
using DataCluster.Shared.Docker;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App;

/// <summary>Settings-aware транспорт e-services (04-placement.md §2, образец
/// SettingsAwareEtcdNodeDriver): при изменении сигнатуры DockerOptions
/// внутренний движок пересобирается перед следующей операцией; текущая
/// операция завершается на прежнем движке. Статического singleton из первого
/// хоста нет.</summary>
internal sealed class SettingsAwareServiceDocker(
    EtcdNodeOptionsProvider provider,
    Func<DockerOptions, IManagedServiceDocker> buildEngine,
    ILogger<SettingsAwareServiceDocker> logger) : IManagedServiceDocker
{
    private readonly object _lock = new();
    private IManagedServiceDocker? _inner;
    private string _signature = "";

    private IManagedServiceDocker Inner
    {
        get
        {
            lock (_lock)
            {
                var signature = Signature(provider.Current.Docker);
                if (_inner is null || !string.Equals(signature, _signature, StringComparison.Ordinal))
                {
                    _inner = buildEngine(provider.Current.Docker);
                    _signature = signature;
                    logger.LogInformation("managed service docker engine rebuilt from settings snapshot");
                }

                return _inner;
            }
        }
    }

    internal static string Signature(DockerOptions d) => string.Join("|",
        d.Mode,
        d.SwarmManager ?? "",
        d.Network,
        d.Images.EtcdNode,
        string.Join(";", d.Hosts.Select(h => $"{h.Name}={h.Endpoint}")),
        d.Tls?.CaPem ?? d.Tls?.CaPath ?? "",
        d.Tls?.ClientCertPem ?? d.Tls?.ClientCertPath ?? "",
        d.Tls?.ClientKeyPem ?? d.Tls?.ClientKeyPath ?? "",
        d.Ssh?.KeyPem ?? d.Ssh?.KeyPath ?? "",
        d.Ssh?.FingerprintSha256 ?? "");

    public Task<Result> PingAsync(CancellationToken ct) => Inner.PingAsync(ct);

    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct)
        => Inner.GetVersionAsync(ct);

    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
        => Inner.ListContainersAsync(namePrefix, all, ct);

    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
        => Inner.InspectContainerAsync(id, ct);

    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct)
        => Inner.GetContainerLogsAsync(idOrName, tail, ct);

    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        => Inner.CreateContainerAsync(spec, name, ct);

    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
        => Inner.StartContainerAsync(idOrName, ct);

    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        => Inner.StopContainerAsync(idOrName, timeoutSec, ct);

    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct)
        => Inner.KillContainerAsync(idOrName, ct);

    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
        => Inner.RemoveContainerAsync(idOrName, force, ct);

    public Task<Result<string>> ExecAsync(
        string containerId, IReadOnlyList<string> cmd, CancellationToken ct)
        => Inner.ExecAsync(containerId, cmd, ct);

    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct)
        => Inner.EnsureNetworkAsync(name, ct);

    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct)
        => Inner.DeleteNetworkAsync(name, ct);

    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct)
        => Inner.NetworkConnectAsync(network, container, ct);

    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct)
        => Inner.RemoveVolumeAsync(name, ct);

    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
        => Inner.VolumeExistsAsync(name, ct);

    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct)
        => Inner.ImageExistsAsync(image, ct);

    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
        => Inner.EnsureVolumeAsync(name, ct);

    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
        => Inner.ListVolumesAsync(namePrefix, ct);

    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
        => Inner.EnsureVolumeAsync(name, labelKey, label, ct);

    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
        => Inner.DeleteVolumeAsync(name, ct);

    public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
        => Inner.ListNodesAsync(ct);

    public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct)
        => Inner.CreateServiceAsync(spec, ct);

    public Task<Result> RemoveServiceAsync(string name, CancellationToken ct)
        => Inner.RemoveServiceAsync(name, ct);

    public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct)
        => Inner.ListServicesAsync(namePrefix, ct);

    public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct)
        => Inner.ListServiceRecordsAsync(namePrefix, ct);

    public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct)
        => Inner.ListTasksAsync(serviceName, ct);

    public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct)
        => Inner.BusyPortsAsync(ct);

    public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct)
        => Inner.InspectContainerResourcesAsync(name, ct);

    public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct)
        => Inner.InspectServiceResourcesAsync(name, ct);

    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct)
        => Inner.InspectContainerEnvAsync(idOrName, ct);

    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct)
        => Inner.InspectServiceEnvAsync(name, ct);

    public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct)
        => Inner.InspectContainerCmdAsync(idOrName, ct);

    public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct)
        => Inner.InspectServiceCmdAsync(name, ct);

    public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct)
        => Inner.InspectNodeEndpointAsync(name, containerPort, ct);

    public Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct)
        => Inner.GetImageIdAsync(image, ct);

    public async ValueTask DisposeAsync()
    {
        IManagedServiceDocker? inner;
        lock (_lock)
        {
            inner = _inner;
            _inner = null;
        }

        if (inner is not null)
            await inner.DisposeAsync();
    }
}

// Адаптер union-контракта e-services: DockerEngine реализует оба базовых
// docker-интерфейса; явно оборачиваем их, чтобы транспорт не зависел от
// композиционного приведения фабричного результата.
internal sealed class ManagedServiceDockerAdapter(DockerEngine engine) : IManagedServiceDocker
{
    public Task<Result> PingAsync(CancellationToken ct) => engine.PingAsync(ct);
    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => engine.GetVersionAsync(ct);
    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(string namePrefix, bool all, CancellationToken ct) => engine.ListContainersAsync(namePrefix, all, ct);
    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct) => engine.InspectContainerAsync(id, ct);
    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => engine.GetContainerLogsAsync(idOrName, tail, ct);
    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct) => engine.CreateContainerAsync(spec, name, ct);
    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct) => engine.StartContainerAsync(idOrName, ct);
    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct) => engine.StopContainerAsync(idOrName, timeoutSec, ct);
    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => engine.KillContainerAsync(idOrName, ct);
    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => engine.RemoveContainerAsync(idOrName, force, ct);
    public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => engine.ExecAsync(containerId, cmd, ct);
    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => engine.EnsureNetworkAsync(name, ct);
    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => engine.DeleteNetworkAsync(name, ct);
    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => engine.NetworkConnectAsync(network, container, ct);
    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => engine.RemoveVolumeAsync(name, ct);
    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct) => engine.VolumeExistsAsync(name, ct);
    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => engine.ImageExistsAsync(image, ct);
    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => engine.EnsureVolumeAsync(name, ct);
    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => engine.ListVolumesAsync(namePrefix, ct);
    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct) => engine.EnsureVolumeAsync(name, labelKey, label, ct);
    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => engine.DeleteVolumeAsync(name, ct);
    public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct) => engine.ListNodesAsync(ct);
    public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => engine.CreateServiceAsync(spec, ct);
    public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => engine.RemoveServiceAsync(name, ct);
    public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct) => engine.ListServicesAsync(namePrefix, ct);
    public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct) => engine.ListServiceRecordsAsync(namePrefix, ct);
    public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct) => engine.ListTasksAsync(serviceName, ct);
    public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => engine.BusyPortsAsync(ct);
    public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => engine.InspectContainerResourcesAsync(name, ct);
    public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => engine.InspectServiceResourcesAsync(name, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => engine.InspectContainerEnvAsync(idOrName, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => engine.InspectServiceEnvAsync(name, ct);
    public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => engine.InspectContainerCmdAsync(idOrName, ct);
    public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => engine.InspectServiceCmdAsync(name, ct);
    public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => engine.InspectNodeEndpointAsync(name, containerPort, ct);
    public Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct) => engine.GetImageIdAsync(image, ct);
    public ValueTask DisposeAsync() => engine.DisposeAsync();
}
