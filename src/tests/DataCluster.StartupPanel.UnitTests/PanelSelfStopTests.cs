// Self-stop панели (arch/startup-panel/03 §5): останов СВОЕГО контейнера через
// фасад; запуск вне контейнера — ошибка без действий. Ответ API до самостопа
// обеспечивается Response.OnCompleted в Api (приёмка этапа 3).
public class PanelSelfStopTests
{
    [Fact]
    public async Task Stop_InsideContainer_StopsOwnContainer()
    {
        var docker = new FakeStartupDocker();
        var stopped = new List<string>();
        var guarded = new GuardedDocker(docker, stopped);

        await new PanelSelfStop(guarded, containerName: () => "startup-panel")
            .StopAsync(CancellationToken.None);

        stopped.Should().ContainSingle().Which.Should().Be("startup-panel");
    }

    [Fact]
    public async Task Stop_OutsideContainer_ThrowsWithoutActions()
    {
        var docker = new FakeStartupDocker();
        var stopped = new List<string>();
        var guarded = new GuardedDocker(docker, stopped);
        var selfStop = new PanelSelfStop(guarded, containerName: () => "");

        selfStop.IsAvailable.Should().BeFalse();
        var act = () => selfStop.StopAsync(CancellationToken.None);
        await act.Should().ThrowAsync<ApplicationException>()
            .WithMessage("*вне docker*");
        stopped.Should().BeEmpty("вне контейнера docker-вызовов нет");
    }

    [Fact]
    public void DefaultProvider_IsUnavailableOnHost()
        => new PanelSelfStop(new FakeStartupDocker()).IsAvailable.Should().BeFalse(
            "на хосте /.dockerenv нет — self-stop недоступен");

    /// <summary>Обёртка-шпион: считает docker-вызовы останова.</summary>
    private sealed class GuardedDocker(IStartupDocker inner, List<string> stopped) : IStartupDocker
    {
        public Task<Result> PingAsync(CancellationToken ct) => inner.PingAsync(ct);
        public Task<Result<DockerServerVersion>> GetServerVersionAsync(CancellationToken ct) => inner.GetServerVersionAsync(ct);
        public Task<Result<DockerHostInfo>> GetHostInfoAsync(CancellationToken ct) => inner.GetHostInfoAsync(ct);
        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => inner.ImageExistsAsync(image, ct);
        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => inner.EnsureNetworkAsync(name, ct);
        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => inner.DeleteNetworkAsync(name, ct);
        public Task<Result<bool>> NetworkExistsAsync(string name, CancellationToken ct) => inner.NetworkExistsAsync(name, ct);
        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(string namePrefix, bool all, CancellationToken ct) => inner.ListContainersAsync(namePrefix, all, ct);
        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct) => inner.InspectContainerAsync(id, ct);
        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct) => inner.CreateContainerAsync(spec, name, ct);
        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct) => inner.StartContainerAsync(idOrName, ct);

        public async Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        {
            stopped.Add(idOrName);
            return await inner.StopContainerAsync(idOrName, timeoutSec, ct);
        }

        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => inner.RemoveContainerAsync(idOrName, force, ct);
        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => inner.ListVolumesAsync(namePrefix, ct);
        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => inner.EnsureVolumeAsync(name, ct);
        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => inner.DeleteVolumeAsync(name, ct);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
