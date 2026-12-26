// Own-only зачистка контура: adminpanel-<i> удаляется по точному имени,
// при неизвестном <i> — только валидные adminpanel-[0-9a-f]{4} в сети контура;
// чужие контейнеры не затрагиваются (arch/startup-panel/03-startup-process.md §4).
public class ContourCleanupTests
{
    private const string InstallationId = "00a3";
    private static string PanelName => FakeStartupDocker.AdminPanelName(InstallationId);

    private static FakeStartupDocker WithContour()
    {
        var docker = new FakeStartupDocker();
        docker.Networks.Add("dc-net");
        docker.Containers[FakeStartupDocker.ManagedName(1, InstallationId)] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.ManagedName(1, InstallationId), "running", ["dc-net"]);
        docker.Containers["etcd-seed"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["dc-net"]);
        docker.Containers[PanelName] =
            new FakeStartupDocker.ContainerRecord(PanelName, "running", ["dc-net"]);
        docker.Containers["other-service"] =
            new FakeStartupDocker.ContainerRecord("other-service", "running", ["other-net"]);
        docker.Volumes.Add(FakeStartupDocker.ManagedName(1, InstallationId) + "-data");
        docker.Volumes.Add("etcd-seed-data");
        return docker;
    }

    [Fact]
    public async Task Cleanup_RemovesAdminpanel_OwnOnly()
    {
        var docker = WithContour();
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId);
        docker.RemovedContainers.Should().Contain(PanelName);
        docker.Containers.Should().NotContainKey(PanelName);
    }

    [Fact]
    public async Task Cleanup_MissingAdminpanel_404IsSuccess()
    {
        var docker = WithContour();
        docker.Containers.Remove(PanelName);
        var act = () => new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId);
        await act.Should().NotThrowAsync();
        docker.DeletedNetworks.Should().Contain("dc-net");
    }

    [Fact]
    public async Task Cleanup_RemovesContourObjectsInOrder()
    {
        var docker = WithContour();
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId);

        docker.RemovedContainers.Should().Contain([
            FakeStartupDocker.ManagedName(1, InstallationId), "etcd-seed", PanelName]);
        docker.RemovedVolumes.Should().Contain([
            FakeStartupDocker.ManagedName(1, InstallationId) + "-data", "etcd-seed-data"]);
        docker.Networks.Should().NotContain("dc-net");
    }

    [Fact]
    public async Task Cleanup_KeepsOtherContainers()
    {
        var docker = WithContour();
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId);
        docker.Containers.Should().ContainKey("other-service");
        docker.RemovedContainers.Should().NotContain("other-service");
    }

    [Fact]
    public async Task Cleanup_WithKnownId_KeepsOtherInstallationPanels()
    {
        var docker = WithContour();
        var other = FakeStartupDocker.AdminPanelName("beef");
        docker.Containers[other] = new FakeStartupDocker.ContainerRecord(
            other, "running", ["dc-net"], HealthStatus: "healthy");

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId);

        docker.RemovedContainers.Should().Contain(PanelName);
        docker.Containers.Should().ContainKey(other);
        docker.RemovedContainers.Should().NotContain(other);
    }

    [Fact]
    public async Task Cleanup_WithoutId_RemovesOnlyValidOwnNetworkPanels()
    {
        var docker = WithContour();
        var otherId = FakeStartupDocker.AdminPanelName("beef");
        docker.Containers[otherId] = new FakeStartupDocker.ContainerRecord(
            otherId, "running", ["dc-net"]);
        var otherNetwork = FakeStartupDocker.AdminPanelName("cafe");
        docker.Containers[otherNetwork] = new FakeStartupDocker.ContainerRecord(
            otherNetwork, "running", ["other-net"]);
        docker.Containers["adminpanel-other"] = new FakeStartupDocker.ContainerRecord(
            "adminpanel-other", "running", ["dc-net"]);
        docker.Containers["adminpanel-00A3"] = new FakeStartupDocker.ContainerRecord(
            "adminpanel-00A3", "running", ["dc-net"]);
        docker.Containers["adminpanel-12345"] = new FakeStartupDocker.ContainerRecord(
            "adminpanel-12345", "running", ["dc-net"]);

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None);

        docker.RemovedContainers.Should().Contain([PanelName, otherId]);
        docker.Containers.Should().NotContainKey(PanelName).And.NotContainKey(otherId);
        docker.Containers.Should()
            .ContainKey(otherNetwork).And.ContainKey("adminpanel-other")
            .And.ContainKey("adminpanel-00A3").And.ContainKey("adminpanel-12345")
            .And.ContainKey("other-service");
        docker.RemovedContainers.Should().NotContain([
            otherNetwork, "adminpanel-other", "adminpanel-00A3", "adminpanel-12345", "other-service"]);
    }
}
