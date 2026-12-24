using System.Net;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerHealthPollerTests
{
    private sealed class StatusHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(status));
    }

    private static WorkerHealthPoller Make(HttpStatusCode status, IEtcdNodeHealthStore health, params WorkerEndpoint[] endpoints)
    {
        var discovery = new DiscoveryStore();
        discovery.Replace([.. endpoints]);
        return new(
            discovery,
            health,
            new StubHttpClientFactory(new HttpClient(new StatusHandler(status))),
            Options.Create(new WorkerApiOptions()),
            new FixedTimeProvider(),
            NullLogger<WorkerHealthPoller>.Instance);
    }

    [Fact]
    public async Task PollsAllEndpoints_AndStoresStatuses()
    {
        var health = new EtcdNodeHealthStore();
        var poller = Make(HttpStatusCode.OK, health, new WorkerEndpoint("n1", "https://n1:8080", 1));

        await poller.RunOnceAsync(CancellationToken.None);

        health.Current.Should().ContainSingle().Which.Status.Should().Be(WorkerHealthStatus.Healthy);
    }

    [Fact]
    public async Task Non200_IsDegraded()
    {
        var health = new EtcdNodeHealthStore();
        var poller = Make(HttpStatusCode.ServiceUnavailable, health, new WorkerEndpoint("n1", "https://n1:8080", 1));

        await poller.RunOnceAsync(CancellationToken.None);

        health.Current.Should().ContainSingle().Which.Status.Should().Be(WorkerHealthStatus.Degraded);
    }
}
