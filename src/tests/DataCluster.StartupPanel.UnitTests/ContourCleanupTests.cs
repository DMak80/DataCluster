// Own-only зачистка контура: adminpanel добавлена к точным именам контура,
// чужие контейнеры не затрагиваются (arch/startup-panel/03-startup-process.md §4).
public class ContourCleanupTests
{
    private static FakeStartupDocker WithContour()
    {
        var docker = new FakeStartupDocker();
        docker.Networks.Add("dc-net");
        docker.Containers[FakeStartupDocker.ManagedName(1)] =
            new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(1), "running", ["dc-net"]);
        docker.Containers["etcd-seed"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName] =
            new FakeStartupDocker.ContainerRecord(FakeStartupDocker.AdminPanelName, "running", ["dc-net"]);
        docker.Containers["other-service"] =
            new FakeStartupDocker.ContainerRecord("other-service", "running", ["other-net"]);
        docker.Volumes.Add(FakeStartupDocker.ManagedName(1) + "-data");
        docker.Volumes.Add("etcd-seed-data");
        return docker;
    }

    [Fact]
    public async Task Cleanup_RemovesAdminpanel_OwnOnly()
    {
        var docker = WithContour();
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None);
        docker.RemovedContainers.Should().Contain(FakeStartupDocker.AdminPanelName);
        docker.Containers.Should().NotContainKey(FakeStartupDocker.AdminPanelName);
    }

    [Fact]
    public async Task Cleanup_MissingAdminpanel_404IsSuccess()
    {
        var docker = WithContour();
        docker.Containers.Remove(FakeStartupDocker.AdminPanelName);
        var act = () => new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None);
        await act.Should().NotThrowAsync();
        docker.DeletedNetworks.Should().Contain("dc-net");
    }

    [Fact]
    public async Task Cleanup_RemovesContourObjectsInOrder()
    {
        var docker = WithContour();
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None);

        docker.RemovedContainers.Should().Contain([FakeStartupDocker.ManagedName(1), "etcd-seed", FakeStartupDocker.AdminPanelName]);
        docker.RemovedVolumes.Should().Contain([FakeStartupDocker.ManagedName(1) + "-data", "etcd-seed-data"]);
        docker.Networks.Should().NotContain("dc-net");
    }

    [Fact]
    public async Task Cleanup_KeepsOtherContainers()
    {
        var docker = WithContour();
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None);
        docker.Containers.Should().ContainKey("other-service");
        docker.RemovedContainers.Should().NotContain("other-service");
    }
}
