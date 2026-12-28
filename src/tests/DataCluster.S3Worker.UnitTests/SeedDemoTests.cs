using DataCluster.S3Worker.App;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class SeedDemoTests
{
    private const string BaseUrl = "https://etcd-seed:8080";

    private static IConfiguration DefaultConfiguration()
        => new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();

    private static IConfiguration EnabledConfiguration()
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["S3Worker:Api:EnableSeedEndpoint"] = "true",
            })
            .Build();

    [Fact]
    public async Task SeedDemo_DisabledByDefault_404()
    {
        var cfg = DefaultConfiguration();
        cfg.GetValue<bool>("S3Worker:Api:EnableSeedEndpoint").Should().BeFalse();

        using var store = new Stage4SettingsStore();
        using var http = new HttpClient(store);
        var repo = new SettingsRepository(http, BaseUrl);

        var disabled = await ClusterApiRoutes.SeedDemoAsync(cfg, repo, CancellationToken.None);
        disabled.StatusCode.Should().Be(404);
        store.Writes.Should().Be(0);

        // При включённом флаге сид идемпотентен и идёт тем же путём, что создание.
        var enabled = EnabledConfiguration();
        var first = await ClusterApiRoutes.SeedDemoAsync(enabled, repo, CancellationToken.None);
        first.StatusCode.Should().Be(201);
        store.Writes.Should().Be(1);

        var configKey = $"/s3/clusters/{SeedDemo.Request.Name}/config";
        var config = DomainValidation.TryParseConfig(store.Values[configKey]!).Throw().Value;
        config.Platform.Should().Be("owns3");
        config.Nodes.Should().Be(SeedDemo.Request.Instances!.Count);
        config.State.Should().Be("NOT_INITIALIZED");
        config.EtcdBackup.Should().BeNull();

        var second = await ClusterApiRoutes.SeedDemoAsync(enabled, repo, CancellationToken.None);
        second.StatusCode.Should().Be(200);
        store.Writes.Should().Be(1, "повторный сид не перезаписывает домен");

        store.Unavailable = true;
        var unavailable = await ClusterApiRoutes.SeedDemoAsync(enabled, repo, CancellationToken.None);
        unavailable.StatusCode.Should().Be(503);
    }
}
