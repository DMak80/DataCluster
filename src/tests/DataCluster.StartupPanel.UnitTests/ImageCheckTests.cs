// Список образов панели и проверка наличия через fake docker (arch/startup-panel/02-api.md §2.2):
// образ узла и образ adminpanel; present=true/false; сбой проверки — error.
public class ImageCheckTests
{
    [Fact]
    public void List_ContainsEtcdNodeAndAdminpanel()
    {
        SystemImageList.Images.Select(i => i.Image).Should().Equal(
            [StartupDefaults.Image, FakeStartupDocker.AdminPanelImage]);
        SystemImageList.Images.Should().OnlyContain(i => i.Origin == ImageOrigins.Local);
    }

    [Fact]
    public async Task Check_ReportsBothImages()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image } };
        var results = await new ImageChecker(docker).CheckAllAsync(CancellationToken.None);

        results.Select(r => r.Image).Should().Equal([StartupDefaults.Image, FakeStartupDocker.AdminPanelImage]);
        results.Single(r => r.Image == StartupDefaults.Image).Present.Should().BeTrue();
        results.Single(r => r.Image == FakeStartupDocker.AdminPanelImage).Present.Should().BeFalse();
    }

    [Fact]
    public async Task Check_ReportsErrorWhenDockerFails()
    {
        var docker = new FakeStartupDocker
        {
            ImageHook = () => Task.FromResult(
                Result<bool>.Failed(new ApplicationException("daemon unavailable"))),
        };
        var results = await new ImageChecker(docker).CheckAllAsync(CancellationToken.None);

        results.Should().HaveCount(2).And.OnlyContain(r => !r.Present && r.Error != null);
        results[0].Error.Should().Contain("daemon unavailable");
    }
}
