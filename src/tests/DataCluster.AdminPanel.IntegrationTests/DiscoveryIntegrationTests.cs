using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.IntegrationTests;

public class DiscoveryIntegrationTests
{
    private static WorkerTlsMaterial Material(string caPem, string? certPem = null, string? keyPem = null)
        => new(
            Options.Create(new ApiTlsOptions
            {
                ClientCaPem = caPem,
                ClientCert = certPem,
                ClientKey = keyPem,
            }),
            NullLogger<WorkerTlsMaterial>.Instance);

    private static DiscoveryPoller Poller(
        string[] endpoints, DiscoveryStore store, ServiceProvider provider)
        => new(
            Options.Create(new ApiOptions { Endpoints = endpoints }),
            Options.Create(new WorkerApiOptions()),
            provider.GetRequiredService<IHttpClientFactory>(),
            store,
            NullLogger<DiscoveryPoller>.Instance);

    [Fact]
    public async Task Poller_RealHttps_FailoverEntryPoints_StoresDiscoveryList()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(
            caPem, caKeyPem, "etcdnode", TestPki.ServerAuth, "localhost");
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        await using var first = await FakeEtcdNodeAgent.StartAsync(serverPem, serverKey, caPem);
        await using var second = await FakeEtcdNodeAgent.StartAsync(serverPem, serverKey, caPem);
        first.DiscoveryStatusCode = 503;
        second.DiscoveryStatusCode = 200;
        second.DiscoveryBody = JsonSerializer.Serialize(new[]
        {
            new { url = $"https://{EtcdContainerFixture.ManagedNodeName}:8080", instance = EtcdContainerFixture.ManagedNodeName, since_unix = 100L },
        });

        var store = new DiscoveryStore();
        var material = Material(caPem, clientPem, clientKey);
        var services = new ServiceCollection();
        services.AddHttpClient(WorkerApiGateway.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new WorkerTlsHandler(material));
        await using var provider = services.BuildServiceProvider();
        var poller = Poller([first.Url, second.Url], store, provider);

        var result = await poller.PollOnceAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().ContainSingle().Which.Should().Be(
            new WorkerEndpoint(EtcdContainerFixture.ManagedNodeName,
                $"https://{EtcdContainerFixture.ManagedNodeName}:8080", 100));
        first.DiscoveryCalls.Should().Be(1);
        second.DiscoveryCalls.Should().Be(1);
    }

    [Fact]
    public async Task Poller_RealHttps_KeepsLastList_WhenAllEndpointsFail()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(
            caPem, caKeyPem, "etcdnode", TestPki.ServerAuth, "localhost");
        await using var agent = await FakeEtcdNodeAgent.StartAsync(serverPem, serverKey, caPem);
        agent.DiscoveryStatusCode = 200;
        agent.DiscoveryBody = JsonSerializer.Serialize(new[]
        {
            new { url = agent.Url, instance = EtcdContainerFixture.ManagedNodeName, since_unix = 1L },
        });

        var store = new DiscoveryStore();
        var material = Material(caPem);
        var services = new ServiceCollection();
        services.AddHttpClient(WorkerApiGateway.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new WorkerTlsHandler(material));
        await using var provider = services.BuildServiceProvider();
        var poller = Poller([agent.Url], store, provider);

        var first = await poller.PollOnceAsync(TestContext.Current.CancellationToken);
        first.IsSuccess.Should().BeTrue();
        store.Current.Should().ContainSingle().Which.Url.Should().Be(agent.Url);

        agent.DiscoveryStatusCode = 503;
        var second = await poller.PollOnceAsync(TestContext.Current.CancellationToken);
        second.IsSuccess.Should().BeFalse();
        store.Current.Should().ContainSingle().Which.Url.Should().Be(agent.Url);
        agent.DiscoveryCalls.Should().Be(2);

        agent.DiscoveryStatusCode = 200;
        agent.DiscoveryBody = JsonSerializer.Serialize(new[]
        {
            new { url = agent.Url, instance = EtcdContainerFixture.ManagedNodeName, since_unix = 2L },
        });
        var third = await poller.PollOnceAsync(TestContext.Current.CancellationToken);
        third.IsSuccess.Should().BeTrue();
        store.Current.Should().ContainSingle().Which.Should().Be(
            new WorkerEndpoint(EtcdContainerFixture.ManagedNodeName, agent.Url, 2));
        agent.DiscoveryCalls.Should().Be(3);
    }
}
