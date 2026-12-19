// POST /api/check (arch/startup-panel/02-api.md §2.2): ping + образы; при
// недоступном демоне — ok=false с ошибкой, образы не проверяются.
public class DockerCheckTests
{
    [Fact]
    public async Task Run_DockerOk_ReturnsImages()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };

        var result = await DockerCheckRunner.RunAsync(docker, CancellationToken.None);

        result.Docker.Ok.Should().BeTrue();
        result.Docker.Error.Should().BeNull();
        result.Docker.Version.Should().Be("27.3.1");
        result.Docker.Architecture.Should().Be("arm64");
        result.Images.Select(i => i.Image).Should().Equal(
            [StartupDefaults.Image, FakeStartupDocker.AdminPanelImage]);
        result.Images.Should().OnlyContain(i => i.Present && i.Error == null);
    }

    [Fact]
    public async Task Run_VersionFails_OkFalseWithError()
    {
        var docker = new FakeStartupDocker
        {
            VersionHook = () => Task.FromResult(
                Result<DockerServerVersion>.Failed(new ApplicationException("version api error"))),
        };

        var result = await DockerCheckRunner.RunAsync(docker, CancellationToken.None);

        result.Docker.Ok.Should().BeFalse();
        result.Docker.Error.Should().Contain("version api error");
        result.Docker.Version.Should().BeNull();
        result.Images.Should().BeEmpty();
    }

    [Fact]
    public async Task Run_DockerUnavailable_OkFalseWithError_NoImages()
    {
        var docker = new FakeStartupDocker
        {
            PingHook = () => Task.FromResult(
                Result.Failed(new ApplicationException("connection refused"))),
        };

        var result = await DockerCheckRunner.RunAsync(docker, CancellationToken.None);

        result.Docker.Ok.Should().BeFalse();
        result.Docker.Error.Should().Contain("connection refused");
        result.Images.Should().BeEmpty("образы не проверяются при недоступном демоне");
    }
}
