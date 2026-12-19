// Хост серта adminpanel: unix — имя docker-хоста из GET /info; tcp/ssh — хост
// endpoint'а (arch/startup-panel/04-tls-zip.md §1).
public class DockerHostResolverTests
{
    [Fact]
    public async Task Resolve_Unix_UsesDockerHostName()
    {
        var docker = new FakeStartupDocker { DockerHostName = "docker-host" };
        var host = await DockerHostResolver.ResolveAsync(docker, new DockerSettings(), CancellationToken.None);
        host.Should().Be("docker-host");
    }

    [Fact]
    public async Task Resolve_Unix_MissingHostName_Fails()
    {
        var docker = new FakeStartupDocker { DockerHostName = "" };
        var act = () => DockerHostResolver.ResolveAsync(docker, new DockerSettings(), CancellationToken.None);
        await act.Should().ThrowAsync<ApplicationException>()
            .WithMessage("не удалось получить имя docker-хоста");
    }

    [Fact]
    public async Task Resolve_Tcp_UsesEndpointHost()
    {
        var docker = new FakeStartupDocker();
        var settings = new DockerSettings
        {
            ConnectionType = DockerConnectionType.Tcp,
            Endpoint = "tcp://192.168.0.5:2376",
        };
        var host = await DockerHostResolver.ResolveAsync(docker, settings, CancellationToken.None);
        host.Should().Be("192.168.0.5");
    }

    [Fact]
    public async Task Resolve_Ssh_UsesEndpointHostWithoutUserOrPort()
    {
        var docker = new FakeStartupDocker();
        var settings = new DockerSettings
        {
            ConnectionType = DockerConnectionType.Ssh,
            Endpoint = "ssh://user@host:22",
            Ssh = new DockerConnectionSsh { KeyPem = "KEY" },
        };
        var host = await DockerHostResolver.ResolveAsync(docker, settings, CancellationToken.None);
        host.Should().Be("host");
    }
}
