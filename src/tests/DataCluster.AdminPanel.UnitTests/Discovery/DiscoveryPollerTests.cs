using System.Net;
using System.Net.Http;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class DiscoveryPollerTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Calls { get; } = [];
        public List<(HttpMethod Method, Uri Uri)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.Method, request.RequestUri!));
            Calls.Add(request.RequestUri!);
            try
            {
                return Task.FromResult(respond(request));
            }
            catch (Exception e)
            {
                return Task.FromException<HttpResponseMessage>(e);
            }
        }
    }

    private sealed class SharedHandlerFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string body = "")
        => new(status) { Content = new StringContent(body) };

    private static HttpResponseMessage Json(string body)
        => Reply(HttpStatusCode.OK, body);

    private static (DiscoveryPoller Poller, DiscoveryStore Store, StubHandler Handler) Make(
        Func<HttpRequestMessage, HttpResponseMessage> respond,
        string[]? endpoints = null,
        WorkerEndpoint[]? known = null)
    {
        var handler = new StubHandler(respond);
        var store = new DiscoveryStore();
        if (known is not null)
            store.Replace(known);
        var poller = new DiscoveryPoller(
            Options.Create(new ApiOptions { Endpoints = endpoints ?? [] }),
            Options.Create(new WorkerApiOptions()),
            new SharedHandlerFactory(handler),
            store,
            NullLogger<DiscoveryPoller>.Instance);
        return (poller, store, handler);
    }

    [Fact]
    public async Task PollOnce_EntryPointAnswer_StoresParsedList()
    {
        var (poller, store, handler) = Make(
            _ => Json("""
                [
                  {"url":"https://a:8080","instance":"a","since_unix":11,"cert_thumbprint":"TP-A"},
                  {"url":"https://b:8080","instance":"b","since_unix":22}
                ]
                """),
            endpoints: ["https://entry-1:8080"]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().Equal(
            new WorkerEndpoint("a", "https://a:8080", 11, "TP-A"),
            new WorkerEndpoint("b", "https://b:8080", 22));
        handler.Requests.Should().ContainSingle();
        handler.Requests[0].Method.Should().Be(HttpMethod.Get);
        handler.Requests[0].Uri.Should().Be(new Uri("https://entry-1:8080/api/discovery/nodes"));
    }

    [Fact]
    public async Task PollOnce_EntryPointFailover_SecondAnswers()
    {
        var (poller, store, handler) = Make(
            request => request.RequestUri!.Host == "dead-1"
                ? throw new HttpRequestException("down")
                : Json("""[{"url":"https://live-2:8080","instance":"live-2","since_unix":2}]"""),
            endpoints: ["https://dead-1:8080", "https://live-2:8080"]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().Equal(new WorkerEndpoint("live-2", "https://live-2:8080", 2));
        handler.Calls.Select(u => u.Host).Should().Equal("dead-1", "live-2");
        handler.Calls.Should().ContainSingle(u => u.Host == "dead-1");
        handler.Calls.Should().ContainSingle(u => u.Host == "live-2");
    }

    [Fact]
    public async Task PollOnce_Non200_NextCandidate()
    {
        var (poller, store, handler) = Make(
            request => request.RequestUri!.Host == "first"
                ? Reply(HttpStatusCode.ServiceUnavailable, "busy")
                : Json("""[{"url":"https://second:8080","instance":"second","since_unix":3}]"""),
            endpoints: ["https://first:8080", "https://second:8080"]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().Equal(new WorkerEndpoint("second", "https://second:8080", 3));
        handler.Calls.Select(u => u.Host).Should().Equal("first", "second");
    }

    [Fact]
    public async Task PollOnce_KnownListAnswer_UsesLastKnownBeforeEntryPoints()
    {
        var known = new WorkerEndpoint("known-1", "https://known-1:8080", 1);
        var updated = new WorkerEndpoint("known-1", "https://known-1:8080", 2);
        var (poller, store, handler) = Make(
            request => request.RequestUri!.Host == "known-1"
                ? Json("""[{"url":"https://known-1:8080","instance":"known-1","since_unix":2}]""")
                : Reply(HttpStatusCode.InternalServerError),
            endpoints: ["https://entry-1:8080"],
            known: [known]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().ContainSingle();
        handler.Calls[0].Host.Should().Be("known-1");
        handler.Calls.Should().NotContain(u => u.Host == "entry-1");
        store.Current.Should().Equal(updated);
    }

    [Fact]
    public async Task PollOnce_AllFail_KeepsLastList()
    {
        var known = new WorkerEndpoint("known-1", "https://known-1:8080", 1);
        var (poller, store, handler) = Make(
            _ => Reply(HttpStatusCode.ServiceUnavailable, "busy"),
            endpoints: ["https://entry-1:8080"],
            known: [known]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        store.Current.Should().Equal(known);
        handler.Calls.Select(u => u.Host).Should().Equal("known-1", "entry-1");
    }

    [Fact]
    public async Task PollOnce_KnownListDead_FallsBackToEntryPoints()
    {
        var known = new WorkerEndpoint("known-1", "https://known-1:8080", 1);
        var fresh = new WorkerEndpoint("fresh", "https://entry-1:8080", 5);
        var (poller, store, handler) = Make(
            request => request.RequestUri!.Host == "known-1"
                ? throw new HttpRequestException("down")
                : Json("""[{"url":"https://entry-1:8080","instance":"fresh","since_unix":5}]"""),
            endpoints: ["https://entry-1:8080"],
            known: [known]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().Equal(fresh);
        handler.Calls.Select(u => u.Host).Should().Equal("known-1", "entry-1");
    }

    [Fact]
    public async Task PollOnce_EmptyArray_ReplacesListWithEmpty()
    {
        var known = new WorkerEndpoint("known-1", "https://known-1:8080", 1);
        var (poller, store, _) = Make(
            request => request.RequestUri!.Host == "known-1"
                ? Reply(HttpStatusCode.ServiceUnavailable)
                : Json("[]"),
            endpoints: ["https://entry-1:8080"],
            known: [known]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().BeEmpty();
    }

    [Fact]
    public async Task PollOnce_MalformedBody_KeepsLastList()
    {
        var known = new WorkerEndpoint("known-1", "https://known-1:8080", 1);
        var (poller, store, handler) = Make(
            request => request.RequestUri!.Host == "known-1"
                ? Json("{not-json")
                : Json("{}"),
            endpoints: ["https://entry-1:8080"],
            known: [known]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        store.Current.Should().Equal(known);
        handler.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task PollOnce_InvalidElementsSkipped_ValidKept()
    {
        var (poller, store, _) = Make(
            _ => Json("""
                [
                  {"url":"http://bad:8080","instance":"x"},
                  {"url":"https://good:8080","instance":"g","since_unix":5}
                ]
                """),
            endpoints: ["https://entry-1:8080"]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().Equal(new WorkerEndpoint("g", "https://good:8080", 5));
    }

    [Fact]
    public async Task PollOnce_InvalidEntryPointScheme_SkippedAndFailsWhenOnlyInvalid()
    {
        var (invalidPoller, invalidStore, invalidHandler) = Make(
            _ => Json("""[{"url":"https://good:8080","instance":"g"}]"""),
            endpoints: ["http://bad:8080", "not-a-url"]);
        var invalidResult = await invalidPoller.PollOnceAsync(CancellationToken.None);

        invalidResult.IsSuccess.Should().BeFalse();
        invalidHandler.Calls.Should().BeEmpty();
        invalidStore.Current.Should().BeEmpty();

        var (mixedPoller, mixedStore, mixedHandler) = Make(
            _ => Json("""[{"url":"https://good:8080","instance":"g"}]"""),
            endpoints: ["http://bad:8080", "not-a-url", "https://good:8080"]);

        var mixedResult = await mixedPoller.PollOnceAsync(CancellationToken.None);

        mixedResult.IsSuccess.Should().BeTrue();
        mixedHandler.Calls.Select(u => u.Host).Should().Equal("good");
        mixedStore.Current.Should().Equal(new WorkerEndpoint("g", "https://good:8080", 0));
    }

    [Fact]
    public async Task PollOnce_NoEntryPoints_FailsAndKeepsLastList()
    {
        var (poller, store, handler) = Make(_ => Json("[]"), endpoints: []);

        var first = await poller.PollOnceAsync(CancellationToken.None);
        var second = await poller.PollOnceAsync(CancellationToken.None);

        first.IsSuccess.Should().BeFalse();
        second.IsSuccess.Should().BeFalse();
        handler.Calls.Should().BeEmpty();
        store.Current.Should().BeEmpty();
    }

    [Fact]
    public void Interval_IsFiveSeconds()
    {
        DiscoveryPoller.Interval.Should().Be(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task PollOnce_NonOk2xx_IsFailure_NextCandidate()
    {
        var (poller, store, handler) = Make(
            request => request.RequestUri!.Host == "first"
                ? Reply(HttpStatusCode.Accepted, """[{"url":"https://a:8080","instance":"a","since_unix":1}]""")
                : Json("""[{"url":"https://b:8080","instance":"b","since_unix":2}]"""),
            endpoints: ["https://first:8080", "https://second:8080"]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().Equal(new WorkerEndpoint("b", "https://b:8080", 2));
        handler.Calls.Select(u => u.Host).Should().Equal("first", "second");

        var known = new WorkerEndpoint("known-1", "https://only:8080", 1);
        var (createdPoller, createdStore, createdHandler) = Make(
            _ => Reply(HttpStatusCode.Created, """[{"url":"https://a:8080","instance":"a","since_unix":1}]"""),
            endpoints: ["https://only:8080"],
            known: [known]);

        var createdResult = await createdPoller.PollOnceAsync(CancellationToken.None);

        createdResult.IsSuccess.Should().BeFalse();
        createdStore.Current.Should().Equal(known);
        createdHandler.Calls.Should().ContainSingle();
    }

    [Fact]
    public async Task PollOnce_Timeout_TriesNextCandidate()
    {
        var (poller, store, handler) = Make(
            request => request.RequestUri!.Host == "slow"
                ? throw new TaskCanceledException("timeout")
                : Json("""[{"url":"https://fast:8080","instance":"fast","since_unix":7}]"""),
            endpoints: ["https://slow:8080", "https://fast:8080"]);

        var result = await poller.PollOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current.Should().Equal(new WorkerEndpoint("fast", "https://fast:8080", 7));
        handler.Calls.Select(u => u.Host).Should().Equal("slow", "fast");
    }

    [Fact]
    public async Task PollOnce_Cancelled_ThrowsAndKeepsStore()
    {
        var known = new WorkerEndpoint("known-1", "https://known-1:8080", 1);
        var (poller, store, handler) = Make(
            _ => Json("[]"),
            endpoints: ["https://entry-1:8080"],
            known: [known]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => poller.PollOnceAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        handler.Calls.Should().BeEmpty();
        store.Current.Should().Equal(known);
    }
}
