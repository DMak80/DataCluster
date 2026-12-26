// Own-only зачистка контура: <i> + сеть контура, точные имена seed/adminpanel
// и тома etcd-node-<i>-<n>-{data,snapshots}; seed атрибутируется меткой прогона;
// при неоднозначном <i> — fail-closed (arch/startup-panel/03-startup-process.md §4).
public class ContourCleanupTests
{
    private const string InstallationId = "00a3";
    private const string RunId = "run-1";
    private static string PanelName => FakeStartupDocker.AdminPanelName(InstallationId);
    private static Dictionary<string, string> OwnSeedLabels()
        => new(StringComparer.Ordinal) { [ContourCleanup.OwnSeedRunLabel] = RunId };

    private static FakeStartupDocker WithContour()
    {
        var docker = new FakeStartupDocker();
        docker.Networks.Add("dc-net");
        docker.Containers[FakeStartupDocker.ManagedName(1, InstallationId)] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.ManagedName(1, InstallationId), "running", ["dc-net"]);
        docker.Containers["etcd-seed"] =
            new FakeStartupDocker.ContainerRecord(
                "etcd-seed", "exited", ["dc-net"], Labels: OwnSeedLabels());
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
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId, RunId);
        docker.RemovedContainers.Should().Contain(PanelName);
        docker.Containers.Should().NotContainKey(PanelName);
    }

    [Fact]
    public async Task Cleanup_MissingAdminpanel_404IsSuccess()
    {
        var docker = WithContour();
        docker.Containers.Remove(PanelName);
        var act = () => new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId, RunId);
        await act.Should().NotThrowAsync();
        docker.DeletedNetworks.Should().Contain("dc-net");
    }

    [Fact]
    public async Task Cleanup_RemovesContourObjectsInOrder()
    {
        var docker = WithContour();
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId, RunId);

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
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId, RunId);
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

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId, RunId);

        docker.RemovedContainers.Should().Contain(PanelName);
        docker.Containers.Should().ContainKey(other);
        docker.RemovedContainers.Should().NotContain(other);
    }

    [Fact]
    public async Task Cleanup_WithoutId_OrWithoutRunLabel_DoesNotDeleteSeed()
    {
        var docker = WithContour();
        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId);
        docker.RemovedContainers.Should().NotContain("etcd-seed");
        docker.RemovedVolumes.Should().NotContain("etcd-seed-data");
    }

    [Fact]
    public async Task Cleanup_WithoutId_RemovesOnlyOwnInstallationPanel()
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

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, null, RunId);

        docker.RemovedContainers.Should().Contain([PanelName, "etcd-seed",
            FakeStartupDocker.ManagedName(1, InstallationId)]);
        docker.Containers.Should()
            .ContainKey(otherId).And.ContainKey(otherNetwork)
            .And.ContainKey("adminpanel-other").And.ContainKey("other-service");
        docker.RemovedContainers.Should().NotContain([
            otherId, otherNetwork, "adminpanel-other", "other-service"]);
    }

    [Fact]
    public async Task Cleanup_WithKnownId_KeepsForeignManagedContainersAndVolumes()
    {
        var docker = WithContour();
        var foreign = FakeStartupDocker.ManagedName(1, "8e52");
        var foreignOtherNet = FakeStartupDocker.ManagedName(2, "beef");
        docker.Containers[foreign] = new FakeStartupDocker.ContainerRecord(foreign, "running", ["dc-net"]);
        docker.Containers[foreignOtherNet] = new FakeStartupDocker.ContainerRecord(foreignOtherNet, "exited", ["other-net"]);
        docker.Volumes.Add(foreign + "-data");
        docker.Volumes.Add(foreign + "-snapshots");
        docker.Volumes.Add(foreignOtherNet + "-data");

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId, RunId);

        docker.RemovedContainers.Should().Contain(FakeStartupDocker.ManagedName(1, InstallationId));
        docker.RemovedContainers.Should().NotContain([foreign, foreignOtherNet]);
        docker.RemovedVolumes.Should().NotContain([foreign + "-data", foreign + "-snapshots", foreignOtherNet + "-data"]);
        docker.Volumes.Should().Contain([foreign + "-data", foreign + "-snapshots", foreignOtherNet + "-data"]);
    }

    [Fact]
    public async Task Cleanup_WithoutId_DiscoversOwnIdFromNetwork_AndKeepsForeign()
    {
        var docker = WithContour();
        var foreign = FakeStartupDocker.ManagedName(1, "8e52");
        docker.Containers[foreign] = new FakeStartupDocker.ContainerRecord(foreign, "running", ["other-net"]);
        docker.Volumes.Add(foreign + "-data");

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, null, RunId);

        docker.RemovedContainers.Should().Contain(FakeStartupDocker.ManagedName(1, InstallationId));
        docker.RemovedContainers.Should().NotContain(foreign);
        docker.RemovedVolumes.Should().Contain(FakeStartupDocker.ManagedName(1, InstallationId) + "-data");
        docker.RemovedVolumes.Should().NotContain(foreign + "-data");
    }

    [Fact]
    public async Task Cleanup_WithoutId_AmbiguousInstallationIds_FailsClosed()
    {
        var docker = WithContour();
        var foreign = FakeStartupDocker.ManagedName(1, "8e52");
        docker.Containers[foreign] = new FakeStartupDocker.ContainerRecord(foreign, "running", ["dc-net"]);
        docker.Volumes.Add(foreign + "-data");

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None);

        docker.RemovedContainers.Should().NotContain([
            FakeStartupDocker.ManagedName(1, InstallationId), foreign, "etcd-seed", PanelName]);
        docker.RemovedVolumes.Should().NotContain([
            FakeStartupDocker.ManagedName(1, InstallationId) + "-data", foreign + "-data", "etcd-seed-data"]);
        docker.DeletedNetworks.Should().NotContain("dc-net");
    }

    [Fact]
    public async Task Cleanup_EmptyRunId_KeepsForeignStoppedManagedObjects()
    {
        var docker = WithContour();
        docker.Containers.Remove(FakeStartupDocker.ManagedName(1, InstallationId));
        docker.Volumes.Remove(FakeStartupDocker.ManagedName(1, InstallationId) + "-data");
        var foreign = FakeStartupDocker.ManagedName(1, "8e52");
        docker.Containers[foreign] =
            new FakeStartupDocker.ContainerRecord(foreign, "exited", ["dc-net"]);
        docker.Volumes.Add(foreign + "-data");

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, null, "");

        docker.RemovedContainers.Should().NotContain([foreign, "etcd-seed", PanelName]);
        docker.RemovedVolumes.Should().NotContain([foreign + "-data", "etcd-seed-data"]);
        docker.DeletedNetworks.Should().NotContain("dc-net");
    }

    [Fact]
    public async Task Cleanup_KeepsForeignSeedInSameOrOtherNetwork_WithoutOwnRunLabel()
    {
        var docker = WithContour();
        docker.Containers.Remove("etcd-seed");
        docker.Volumes.Remove("etcd-seed-data");
        // Точное имя etcd-seed в другой сети с меткой нашего прогона (проверяет фильтр по сети)
        // и etcd-seed в той же сети без метки (проверяет фильтр по метке).
        docker.Containers["foreign-seed-id"] = new FakeStartupDocker.ContainerRecord(
            "etcd-seed", "exited", ["other-net"], Labels: OwnSeedLabels(), Id: "foreign-seed-id");
        docker.Containers["etcd-seed"] = new FakeStartupDocker.ContainerRecord(
            "etcd-seed", "exited", ["dc-net"]);
        docker.Volumes.Add("etcd-seed-data");
        docker.Volumes.Add("etcd-seed-snapshots");
        docker.Volumes.Add("etcd-seed-data-other");

        await new ContourCleanup(docker).RunAsync("dc-net", CancellationToken.None, InstallationId, RunId);

        docker.RemovedContainers.Should().NotContain("etcd-seed");
        docker.RemovedVolumes.Should().NotContain([
            "etcd-seed-data", "etcd-seed-snapshots", "etcd-seed-data-other"]);
    }
}
