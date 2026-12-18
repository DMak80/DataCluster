using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.HealthChecks;
using DataCluster.EtcdNode.UnitTests.Fakes;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.App;

// Пробы docker следуют live-настройкам (arch/etcdnode/04-placement.md §2):
// цели и фабрика движков берутся из provider.Current при каждом проходе,
// live-изменение /settings/docker** применяется к пробам без рестарта.
public class ServiceProbesTests
{
    private static EtcdNodeOptions Options(string hostName) => new()
    {
        Role = EtcdNodeRole.External,
        NodeName = "etcd1",
        Api = new ApiOptions { AdvertiseUrl = "https://etcd1:8080" },
        Docker = new DockerOptions
        {
            Mode = "Plain",
            Network = "c",
            Hosts = [new DockerHostOptions { Name = hostName, Endpoint = "unix:///run/does-not-exist.sock" }],
        },
    };

    [Fact]
    public async Task PingDockerHosts_FollowsLiveSettings()
    {
        var provider = new EtcdNodeOptionsProvider(Options("old-host"));
        var probes = new ServiceProbes(
            new FakeEtcdGateway(new Dictionary<string, string>()), provider,
            NullLoggerFactory.Instance);

        var before = await probes.PingDockerHostsAsync(CancellationToken.None);
        before.Keys.Should().Contain("old-host", "targets come from the current snapshot");

        provider.Set(Options("new-host"));
        var after = await probes.PingDockerHostsAsync(CancellationToken.None);
        after.Keys.Should().Contain("new-host", "live /settings/docker change is picked up by probes");
        after.Keys.Should().NotContain("old-host");
    }
}
