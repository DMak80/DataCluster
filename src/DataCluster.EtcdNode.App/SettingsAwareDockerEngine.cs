using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App;

/// <summary>Заглушка до подхвата /settings/docker/**: не роняет разрешение DI и
/// /healthz, а возвращает отказ каждой docker-операции с диагностикой
/// «docker hosts not configured yet» (arch/etcdnode/processes/e-services.md §1).</summary>
internal sealed class UnconfiguredDockerEngine :
    IDockerEngine, IDockerVolumeInspector, IDockerImageInspector, IManagedServiceDocker
{
    public UnconfiguredDockerEngine(ILogger logger)
    {
        logger.LogWarning("docker hosts not configured yet — ожидание /settings/docker/**");
    }

    private static InvalidOperationException Error()
        => new("docker hosts not configured yet");

    private Task<Result> Fail() => Task.FromResult(Result.Failed(Error()));
    private Task<Result<T>> Fail<T>() => Task.FromResult(Result<T>.Failed(Error()));

    public Task<Result> PingAsync(CancellationToken ct) => Fail();
    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Fail<DockerServerVersion>();
    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(string namePrefix, bool all, CancellationToken ct) => Fail<IReadOnlyList<DockerContainer>>();
    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct) => Fail<DockerContainerInspect>();
    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Fail<string>();
    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct) => Fail();
    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct) => Fail();
    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct) => Fail();
    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => Fail();
    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => Fail();
    public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => Fail<string>();
    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Fail();
    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Fail();
    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => Fail();
    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => Fail();
    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct) => Fail<bool>();
    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => Fail<bool>();
    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => Fail();
    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => Fail<IReadOnlyList<string>>();
    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct) => Fail();
    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => Fail();
    public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct) => Fail<IReadOnlyList<DockerSwarmNode>>();
    public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => Fail();
    public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => Fail();
    public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct) => Fail<IReadOnlyList<string>>();
    public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct) => Fail<IReadOnlyList<DockerService>>();
    public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct) => Fail<IReadOnlyList<DockerTask>>();
    public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => Fail<IReadOnlySet<(string Host, int Port)>>();
    public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => Fail<NodeLimits?>();
    public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => Fail<NodeLimits?>();
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => Fail<IReadOnlyDictionary<string, string>?>();
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => Fail<IReadOnlyDictionary<string, string>?>();
    public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => Fail<IReadOnlyList<string>?>();
    public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => Fail<IReadOnlyList<string>?>();
    public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => Fail<DockerNodeEndpoint?>();
    public Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct) => Fail<string?>();
    public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(string name, CancellationToken ct) => Fail<IReadOnlyDictionary<string, string>?>();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>settings-aware docker-движок (arch/etcdnode/processes/e-services.md §1):
/// сигнатура <c>DockerOptions</c> пересчитывается на КАЖДУЮ операцию, движок
/// пересобирается при изменении снапшота /settings/docker/**; разового выбора
/// первого хоста в DI-синглтоне нет. Пока hosts пусты, операции возвращают
/// отказ «docker hosts not configured yet», не ломая /healthz и старт хоста.</summary>
internal sealed class SettingsAwareDockerEngine(
    EtcdNodeOptionsProvider provider,
    ILoggerFactory loggerFactory) : IDockerEngine, IDockerVolumeInspector, IDockerImageInspector
{
    private readonly object _lock = new();
    private IDockerEngine? _inner;
    private string _signature = "";

    private IDockerEngine Inner
    {
        get
        {
            lock (_lock)
            {
                var docker = provider.Current.Docker;
                var signature = SettingsAwareServiceDocker.Signature(docker);
                if (_inner is null || !string.Equals(signature, _signature, StringComparison.Ordinal))
                {
                    _inner = Build(docker);
                    _signature = signature;
                    loggerFactory.CreateLogger<SettingsAwareDockerEngine>()
                        .LogInformation("docker engine rebuilt from settings snapshot (hosts={Count})",
                            docker.Hosts.Length);
                }

                return _inner;
            }
        }
    }

    private IDockerEngine Build(DockerOptions docker)
    {
        if (docker.Hosts.Length == 0)
            return new UnconfiguredDockerEngine(
                loggerFactory.CreateLogger<UnconfiguredDockerEngine>());
        var factory = new DockerEngineFactory(
            docker.Tls, docker.Ssh,
            loggerFactory.CreateLogger<DockerEngineFactory>(), loggerFactory);
        var host = docker.Hosts[0];
        return factory.Create(host.Endpoint, host.Name);
    }

    public Task<Result> PingAsync(CancellationToken ct) => Inner.PingAsync(ct);
    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Inner.GetVersionAsync(ct);
    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(string namePrefix, bool all, CancellationToken ct) => Inner.ListContainersAsync(namePrefix, all, ct);
    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct) => Inner.InspectContainerAsync(id, ct);
    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Inner.GetContainerLogsAsync(idOrName, tail, ct);
    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct) => Inner.CreateContainerAsync(spec, name, ct);
    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct) => Inner.StartContainerAsync(idOrName, ct);
    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct) => Inner.StopContainerAsync(idOrName, timeoutSec, ct);
    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => Inner.KillContainerAsync(idOrName, ct);
    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => Inner.RemoveContainerAsync(idOrName, force, ct);
    public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => Inner.ExecAsync(containerId, cmd, ct);
    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Inner.EnsureNetworkAsync(name, ct);
    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Inner.DeleteNetworkAsync(name, ct);
    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => Inner.NetworkConnectAsync(network, container, ct);
    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => Inner.RemoveVolumeAsync(name, ct);
    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct) => Inner.VolumeExistsAsync(name, ct);
    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => Inner.ImageExistsAsync(image, ct);
    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => Inner.EnsureVolumeAsync(name, ct);
    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => Inner.ListVolumesAsync(namePrefix, ct);
    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct) => Inner.EnsureVolumeAsync(name, labelKey, label, ct);
    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => Inner.DeleteVolumeAsync(name, ct);
    public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct) => Inner.ListNodesAsync(ct);
    public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => Inner.CreateServiceAsync(spec, ct);
    public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => Inner.RemoveServiceAsync(name, ct);
    public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct) => Inner.ListServicesAsync(namePrefix, ct);
    public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct) => Inner.ListServiceRecordsAsync(namePrefix, ct);
    public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct) => Inner.ListTasksAsync(serviceName, ct);
    public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => Inner.BusyPortsAsync(ct);
    public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => Inner.InspectContainerResourcesAsync(name, ct);
    public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => Inner.InspectServiceResourcesAsync(name, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => Inner.InspectContainerEnvAsync(idOrName, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => Inner.InspectServiceEnvAsync(name, ct);
    public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => Inner.InspectContainerCmdAsync(idOrName, ct);
    public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => Inner.InspectServiceCmdAsync(name, ct);
    public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => Inner.InspectNodeEndpointAsync(name, containerPort, ct);
    public Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct)
        => ((IDockerImageInspector)Inner).GetImageIdAsync(image, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(string name, CancellationToken ct)
        => ((IDockerVolumeInspector)Inner).GetVolumeLabelsAsync(name, ct);

    public async ValueTask DisposeAsync()
    {
        IDockerEngine? inner;
        lock (_lock)
        {
            inner = _inner;
            _inner = null;
        }

        if (inner is IAsyncDisposable disposable)
            await disposable.DisposeAsync();
    }
}

/// <summary>Процесс K: перечисление атрибутированных контейнеров с актуальной
/// сетью и docker-хостом из снапшота /settings/docker/** на каждую операцию.</summary>
internal sealed class SettingsAwareWorkerContainerLister(
    EtcdNodeOptionsProvider provider,
    SettingsAwareDockerEngine engine,
    ILoggerFactory loggerFactory)
{
    public Task<Result<IReadOnlyList<WorkerContainerInfo>>> ListByTypeAsync(
        string type, CancellationToken ct)
    {
        var lister = new WorkerContainerLister(
            engine, provider.Current.Docker.Network,
            loggerFactory.CreateLogger<WorkerContainerLister>());
        return lister.ListByTypeAsync(type, ct);
    }
}
