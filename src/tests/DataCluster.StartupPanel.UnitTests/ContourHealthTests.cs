// Предикат здорового контура: сеть, N managed-узлов, seed отсутствует,
// adminpanel-<i> Running + healthy (arch/startup-panel/03-startup-process.md §1).
public class ContourHealthTests
{
    private const string InstallationId = "00a3";
    private static string PanelName => FakeStartupDocker.AdminPanelName(InstallationId);

    private static FakeStartupDocker Healthy(int nodeCount = 3)
    {
        var docker = new FakeStartupDocker();
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= nodeCount; k++)
            docker.Containers[FakeStartupDocker.ManagedName(k, InstallationId)] =
                new FakeStartupDocker.ContainerRecord(
                    FakeStartupDocker.ManagedName(k, InstallationId), "running", ["dc-net"]);
        docker.Containers[PanelName] =
            new FakeStartupDocker.ContainerRecord(
                PanelName, "running", ["dc-net"], HealthStatus: "healthy");
        return docker;
    }

    private static Task<ContourHealthResult> Check(FakeStartupDocker docker)
        => ContourHealth.CheckAsync(docker, "dc-net", 3, InstallationId, CancellationToken.None);

    [Fact]
    public async Task HealthyContour_IsTrue()
    {
        var health = await Check(Healthy());
        health.NetworkExists.Should().BeTrue();
        health.RunningNodes.Should().Be(3);
        health.SeedAbsent.Should().BeTrue();
        health.PanelHealthy.Should().BeTrue();
    }

    [Fact]
    public async Task MissingNetwork_IsFalse()
    {
        var docker = Healthy();
        docker.Networks.Clear();
        var health = await Check(docker);
        health.NetworkExists.Should().BeFalse();
    }

    [Fact]
    public async Task WrongManagedCount_IsFalse()
    {
        var health = await Check(Healthy(2));
        health.RunningNodes.Should().Be(2);
    }

    [Fact]
    public async Task SeedPresent_IsFalse()
    {
        var docker = Healthy();
        docker.Containers["etcd-seed"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["dc-net"]);
        var health = await Check(docker);
        health.SeedAbsent.Should().BeFalse();
    }

    [Fact]
    public async Task ForeignSeedInOtherNetworkOrPrefixedName_DoesNotBreakSeedAbsent()
    {
        var docker = Healthy();
        docker.Containers["etcd-seed-other"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed-other", "running", ["other-net"]);
        docker.Containers["etcd-seed-foreign"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed-foreign", "exited", ["dc-net"]);
        docker.Containers["foreign-seed-id"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "running", ["other-net"], Id: "foreign-seed-id");
        var health = await Check(docker);
        health.SeedAbsent.Should().BeTrue("чужой seed и etcd-seed-* не являются seed'ом этого контура");
    }

    [Theory]
    [InlineData("running", "starting")]
    [InlineData("exited", "healthy")]
    public async Task PanelNotRunningOrUnhealthy_IsFalse(string state, string health)
    {
        var docker = Healthy();
        docker.Containers[PanelName] =
            new FakeStartupDocker.ContainerRecord(PanelName, state, ["dc-net"], HealthStatus: health);
        var result = await Check(docker);
        result.PanelHealthy.Should().BeFalse();
    }

    [Fact]
    public async Task InspectAdminpanel_404_IsPanelHealthyFalse()
    {
        var docker = Healthy();
        docker.Containers.Remove(PanelName);
        var health = await Check(docker);
        health.PanelHealthy.Should().BeFalse();
    }

    [Fact]
    public async Task Verify_FailsOnPanelFact()
    {
        var docker = Healthy();
        docker.Containers[PanelName] =
            docker.Containers[PanelName] with { HealthStatus = "starting" };
        var health = await Check(docker);
        health.PanelHealthy.Should().BeFalse();
    }

    [Fact]
    public async Task ChecksExactPanelName_ForGivenInstallationId()
    {
        var docker = Healthy();
        var inspected = new List<string>();
        docker.PanelWaitInspectHook = id =>
        {
            inspected.Add(id);
            return Task.CompletedTask;
        };
        docker.Containers.Remove(PanelName);
        var health = await Check(docker);
        health.PanelHealthy.Should().BeFalse();
        inspected.Should().Contain("adminpanel-00a3");
        inspected.Should().NotContain("adminpanel");
    }

    [Fact]
    public async Task OtherInstallationPanel_Healthy_DoesNotSatisfyHealth()
    {
        var docker = Healthy();
        docker.Containers.Remove(PanelName);
        var other = FakeStartupDocker.AdminPanelName("beef");
        docker.Containers[other] = new FakeStartupDocker.ContainerRecord(
            other, "running", ["dc-net"], HealthStatus: "healthy");
        var health = await Check(docker);
        health.PanelHealthy.Should().BeFalse("здорова только панель с идентификатором этого контура");
        docker.Containers.Should().ContainKey(other);
    }
}
