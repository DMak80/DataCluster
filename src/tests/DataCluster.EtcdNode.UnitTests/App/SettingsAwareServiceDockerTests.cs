using System.Net;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.Shared.Docker;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Сервисный docker-транспорт пересобирается при изменении DockerOptions;
// статического singleton из первого хоста нет (N6).
public class SettingsAwareServiceDockerTests
{
    private static EtcdNodeOptions Options(string network, string endpoint, string hostName = "local")
        => new()
        {
            Role = EtcdNodeRole.External,
            NodeName = "etcd1",
            Docker = new DockerOptions
            {
                Mode = "Plain",
                Network = network,
                Hosts = [new DockerHostOptions { Name = hostName, Endpoint = endpoint }],
            },
        };

    [Fact]
    public async Task DockerSignatureChange_RebuildsEngineOnNextOperation()
    {
        var provider = new EtcdNodeOptionsProvider(Options("net-1", "http://docker-1"));
        var builds = 0;
        var transport = new SettingsAwareServiceDocker(
            provider,
            _ =>
            {
                builds++;
                var handler = new FakeHandler();
                var engine = new DockerEngine(
                    new HttpClient(handler) { BaseAddress = new Uri("http://docker") }, "local");
                return new ManagedDockerAdapter(engine);
            },
            NullLogger<SettingsAwareServiceDocker>.Instance);

        var first = await transport.PingAsync(CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        builds.Should().Be(1);

        provider.Set(Options("net-2", "http://docker-2"));
        var second = await transport.PingAsync(CancellationToken.None);
        second.IsSuccess.Should().BeTrue();
        builds.Should().Be(2, "changed network is a new docker signature");

        await transport.DisposeAsync();
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("OK"),
            });
    }
}

// Адаптер по контракту e-services: DockerEngine реализует оба базовых
// docker-интерфейса, union-интерфейс тестовый транспорт получает явно.
internal sealed class ManagedDockerAdapter(DockerEngine engine) : IManagedServiceDocker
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
