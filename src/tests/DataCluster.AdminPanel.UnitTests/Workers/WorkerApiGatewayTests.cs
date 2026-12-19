using System.Net;
using System.Net.Sockets;
using System.Text;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerApiGatewayTests
{
    private sealed class SettableStore : ISnapshotStore
    {
        public EtcdSnapshot? Current { get; set; }
        public void Replace(EtcdSnapshot snapshot) => Current = snapshot;
    }

    private sealed class StubHandler(int status, string body) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri, string? RequestedBy)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add((request.Method, request.RequestUri!, request.Headers.TryGetValues("X-Requested-By", out var v) ? v.First() : null));
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private static (WorkerApiGateway Gateway, StubHandler Handler) Make(params WorkerEndpoint[] endpoints)
        => MakeWithStatus(202, endpoints);

    private static (WorkerApiGateway Gateway, StubHandler Handler) MakeWithStatus(
        int status, params WorkerEndpoint[] endpoints)
    {
        var handler = new StubHandler(status, """{"ok":true}""");
        var factory = new StubHttpClientFactory(new HttpClient(handler));
        var store = new SettableStore
        {
            Current = TestSnapshots.Healthy(DateTimeOffset.UtcNow) with { WorkerEndpoints = [.. endpoints] },
        };
        return (new WorkerApiGateway(Options.Create(new WorkerApiOptions()), factory, store), handler);
    }

    [Fact]
    public async Task SendToAsync_CallsSelectedInstance_Only()
    {
        var (gateway, handler) = Make(
            new WorkerEndpoint("n1", "https://n1:8080", 1),
            new WorkerEndpoint("n2", "https://n2:8080", 2));

        var result = await gateway.SendToAsync("n2", HttpMethod.Post, "/api/restart", null, "ops", CancellationToken.None);

        result.StatusCode.Should().Be(202);
        handler.Calls.Should().ContainSingle();
        handler.Calls[0].Uri.Host.Should().Be("n2");
        handler.Calls[0].RequestedBy.Should().Be("ops");
    }

    [Fact]
    public async Task SendToAsync_UnknownInstance_ThrowsUnavailable()
    {
        var (gateway, _) = Make(new WorkerEndpoint("n1", "https://n1:8080", 1));

        var act = () => gateway.SendToAsync("x", HttpMethod.Post, "/api/restart", null, null, CancellationToken.None);

        await act.Should().ThrowAsync<WorkerApiUnavailableException>();
    }

    [Fact]
    public async Task SendToAsync_Agent401_ThrowsUnavailable_NotPanel401()
    {
        var (gateway, _) = MakeWithStatus(401, new WorkerEndpoint("n1", "https://n1:8080", 1));

        var act = () => gateway.SendToAsync("n1", HttpMethod.Post, "/api/restart", null, null, CancellationToken.None);

        await act.Should().ThrowAsync<WorkerApiUnavailableException>();
    }

    [Fact]
    public async Task SendAsync_AllAgents401_ThrowsUnavailable()
    {
        var (gateway, _) = MakeWithStatus(403, new WorkerEndpoint("n1", "https://n1:8080", 1));

        var act = () => gateway.SendAsync(HttpMethod.Get, "/api/config", null, null, CancellationToken.None);

        await act.Should().ThrowAsync<WorkerApiUnavailableException>();
    }

    [Fact]
    public async Task SendAsync_InvalidUrl_IsSkipped()
    {
        var (gateway, handler) = Make(
            new WorkerEndpoint("bad", "not-a-url", 1),
            new WorkerEndpoint("good", "https://good:8080", 2));

        var result = await gateway.SendAsync(HttpMethod.Get, "/api/config", null, null, CancellationToken.None);

        result.StatusCode.Should().Be(202);
        handler.Calls.Should().ContainSingle();
    }

    [Fact]
    public async Task SendAsync_NoLiveKeys_ThrowsUnavailable()
    {
        var (gateway, _) = Make();

        var act = () => gateway.SendAsync(HttpMethod.Get, "/api/config", null, null, CancellationToken.None);

        await act.Should().ThrowAsync<WorkerApiUnavailableException>();
    }
}

internal sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => client;
}
