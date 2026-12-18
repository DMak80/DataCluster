// Список образов панели и проверка наличия через fake docker (arch/startup-panel/02-api.md §2.2):
// единственный используемый контуром образ узла; present=true/false; сбой проверки — error.
public class ImageCheckTests
{
    [Fact]
    public void List_ContainsOnlyNodeImage()
    {
        // Проверяется ТОЛЬКО используемый контуром образ узла (02-api.md §2.2):
        // образ панели и базы сборки контур не использует.
        SystemImageList.Images.Should().ContainSingle()
            .Which.Should().Match<SystemImage>(i => i.Image == "datacluster/etcdnode:dev" && i.Origin == ImageOrigins.Local);
    }

    [Fact]
    public async Task Check_ReportsPresentAndMissing()
    {
        var docker = new FakeStartupDocker { Images = { "datacluster/etcdnode:dev" } };
        var results = await new ImageChecker(docker).CheckAllAsync(CancellationToken.None);

        results.Should().ContainSingle();
        results.Single(r => r.Image == "datacluster/etcdnode:dev").Present.Should().BeTrue();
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

        results.Should().OnlyContain(r => !r.Present && r.Error != null);
        results[0].Error.Should().Contain("daemon unavailable");
    }
}
