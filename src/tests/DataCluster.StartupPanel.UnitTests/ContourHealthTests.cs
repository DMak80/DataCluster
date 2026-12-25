// Предикат здорового контура: сеть, N managed-узлов, seed отсутствует,
// adminpanel Running + healthy (arch/startup-panel/03-startup-process.md §1).
public class ContourHealthTests
{
    private static FakeStartupDocker Healthy(int nodeCount = 3)
    {
        var docker = new FakeStartupDocker();
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= nodeCount; k++)
            docker.Containers[FakeStartupDocker.ManagedName(k)] =
                new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(k), "running", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName, "running", ["dc-net"], HealthStatus: "healthy");
        return docker;
    }

    [Fact]
    public async Task HealthyContour_IsTrue()
    {
        var health = await ContourHealth.CheckAsync(Healthy(), "dc-net", 3, CancellationToken.None);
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
        var health = await ContourHealth.CheckAsync(docker, "dc-net", 3, CancellationToken.None);
        health.NetworkExists.Should().BeFalse();
    }

    [Fact]
    public async Task WrongManagedCount_IsFalse()
    {
        var health = await ContourHealth.CheckAsync(Healthy(2), "dc-net", 3, CancellationToken.None);
        health.RunningNodes.Should().Be(2);
    }

    [Fact]
    public async Task SeedPresent_IsFalse()
    {
        var docker = Healthy();
        docker.Containers["etcd-seed"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["dc-net"]);
        var health = await ContourHealth.CheckAsync(docker, "dc-net", 3, CancellationToken.None);
        health.SeedAbsent.Should().BeFalse();
    }

    [Theory]
    [InlineData("running", "starting")]
    [InlineData("exited", "healthy")]
    public async Task PanelNotRunningOrUnhealthy_IsFalse(string state, string health)
    {
        var docker = Healthy();
        docker.Containers[FakeStartupDocker.AdminPanelName] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName, state, ["dc-net"], HealthStatus: health);
        var result = await ContourHealth.CheckAsync(docker, "dc-net", 3, CancellationToken.None);
        result.PanelHealthy.Should().BeFalse();
    }

    [Fact]
    public async Task InspectAdminpanel_404_IsPanelHealthyFalse()
    {
        var docker = Healthy();
        docker.Containers.Remove(FakeStartupDocker.AdminPanelName);
        var health = await ContourHealth.CheckAsync(docker, "dc-net", 3, CancellationToken.None);
        health.PanelHealthy.Should().BeFalse();
    }

    [Fact]
    public async Task Verify_FailsOnPanelFact()
    {
        var docker = Healthy();
        docker.Containers[FakeStartupDocker.AdminPanelName] =
            docker.Containers[FakeStartupDocker.AdminPanelName] with { HealthStatus = "starting" };
        var health = await ContourHealth.CheckAsync(docker, "dc-net", 3, CancellationToken.None);
        health.PanelHealthy.Should().BeFalse();
    }
}
