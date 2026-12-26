using DataCluster.StartupPanel.Core.Docker;

// Живой docker-факт контура по идентификатору установки <i>
// (arch/startup-panel/03-startup-process.md §6, arch/etcdnode/04-placement.md §2.1).
public class ContourAliveCheckerTests
{
    private const string Network = "datacluster-contour";
    private const string InstallationId = "00a3";

    private static ContourIdentity Identity(FakeStartupDocker docker)
        => new(InstallationId, Network, new DockerSettings());

    private static FakeStartupDocker DockerWithNode(string name, string state = "running", string? network = null)
    {
        var docker = new FakeStartupDocker();
        docker.Networks.Add(Network);
        docker.Containers[name] = new FakeStartupDocker.ContainerRecord(
            name, state, [network ?? Network]);
        return docker;
    }

    [Fact]
    public async Task MatchingRunningNodeInNetwork_IsAlive()
    {
        var docker = DockerWithNode(FakeStartupDocker.ManagedName(1));
        var alive = await ContourAliveChecker.CheckAsync(
            Identity(docker), _ => docker, TestContext.Current.CancellationToken);
        alive.Should().BeTrue();
    }

    [Theory]
    [InlineData("etcd-node-00a4-7f3c9a21b4e60d58", "running", "datacluster-contour")] // другой <i>
    [InlineData("etcd-node-00a3-7f3c9a21b4e60d58", "exited", "datacluster-contour")]  // остановлен
    [InlineData("etcd-node-00a3-7f3c9a21b4e60d58", "running", "other-net")]           // другая сеть
    [InlineData("etcd-node-00a3-1", "running", "datacluster-contour")]                // неверный формат <n>
    [InlineData("etcd-node-00a3-7F3C9A21B4E60D58", "running", "datacluster-contour")] // hex только строчный
    public async Task NonMatchingNode_IsNotAlive(string name, string state, string network)
    {
        var docker = DockerWithNode(name, state, network);
        var alive = await ContourAliveChecker.CheckAsync(
            Identity(docker), _ => docker, TestContext.Current.CancellationToken);
        alive.Should().BeFalse();
    }

    [Fact]
    public async Task NoNodes_IsNotAlive()
    {
        var docker = new FakeStartupDocker();
        var alive = await ContourAliveChecker.CheckAsync(
            Identity(docker), _ => docker, TestContext.Current.CancellationToken);
        alive.Should().BeFalse();
    }

    [Fact]
    public async Task DockerFailure_IsNotAlive()
    {
        var alive = await ContourAliveChecker.CheckAsync(
            Identity(new FakeStartupDocker()),
            _ => throw new ApplicationException("daemon down"),
            TestContext.Current.CancellationToken);
        alive.Should().BeFalse();
    }

    [Theory]
    [InlineData("etcd-node-00a3-7f3c9a21b4e60d58", true, "00a3")]
    [InlineData("/etcd-node-ab12-0000000000000001", true, "ab12")]
    [InlineData("etcd-node-00a3-1", false, "")]
    [InlineData("etcd-node-00A3-7f3c9a21b4e60d58", false, "")]
    [InlineData("etcd-seed", false, "")]
    public void ManagedNodeName_ExtractsInstallationId(string name, bool expected, string expectedId)
    {
        ManagedNodeName.TryInstallationId(name, out var id).Should().Be(expected);
        id.Should().Be(expectedId);
    }
}
