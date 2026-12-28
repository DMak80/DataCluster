using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

/// <summary>
/// Юниты канала 2 к S3Worker: адреса только из канала 1, failover и проброс
/// ответов воркера (arch/adminpanel/processes/o-s3-worker-channel2.md §2–§3).
/// </summary>
public class Channel2S3WorkerClientTests
{
    private sealed class FakeChannel1 : IChannel1WorkerClient
    {
        public IReadOnlyList<WorkerAddressStatusItem> Items { get; set; } = [];
        public Exception? Failure { get; set; }
        public List<string> Requests { get; } = [];

        public Task<WorkerCountInfo> PutCountAsync(string type, long count, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<WorkerServerCertBatch> PostServerCertAsync(string type, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<WorkerServerCertBatch> GetServerCertAsync(string type, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<WorkerAddressStatusItem>> GetWorkersAsync(string type, CancellationToken ct)
        {
            Requests.Add(type);
            if (Failure is not null)
                throw Failure;
            return Task.FromResult(Items);
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses;
        public List<(Uri Uri, string? Body)> Calls { get; } = [];

        public StubHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] responses)
            => _responses = new Queue<Func<HttpRequestMessage, HttpResponseMessage>>(responses);

        public static Func<HttpRequestMessage, HttpResponseMessage> Status(int status, string body = "{}")
            => _ => new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };

        public static Func<HttpRequestMessage, HttpResponseMessage> Throw(Exception exception)
            => _ => throw exception;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.RequestUri!, body));
            return _responses.Dequeue()(request);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed record TestPayload(string Name, bool EtcdBackup);

    private static WorkerAddressStatusItem Item(string instance, string address, WorkerAddressStatus status)
        => new(instance, address, status, Leader: false, LastSeenUnix: 100);

    private static (Channel2S3WorkerClient Client, StubHandler Handler) Make(
        FakeChannel1 channel1, params Func<HttpRequestMessage, HttpResponseMessage>[] responses)
    {
        var handler = new StubHandler(responses);
        var client = new Channel2S3WorkerClient(
            channel1,
            new WorkerAddressSelector(),
            new StubHttpClientFactory(handler),
            Options.Create(new WorkerApiOptions()));
        return (client, handler);
    }

    [Fact]
    public async Task Send_UsesOnlyActiveAddresses_InOrdinalOrder()
    {
        var channel1 = new FakeChannel1
        {
            Items =
            [
                Item("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Active),
                Item("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active),
                Item("s3worker-c", "https://s3worker-c:8080", WorkerAddressStatus.Stale),
            ],
        };
        var (client, handler) = Make(channel1, StubHandler.Status(200));

        var result = await client.SendAsync(HttpMethod.Get, "/api/s3/clusters", null, CancellationToken.None);

        result.StatusCode.Should().Be(200);
        handler.Calls.Should().ContainSingle();
        handler.Calls[0].Uri.ToString().Should().Be("https://s3worker-a:8080/api/s3/clusters");
        channel1.Requests.Should().Equal("s3worker");
    }

    [Fact]
    public async Task Send_FailsOverToNextActive_OnHttpRequestException()
    {
        var channel1 = new FakeChannel1
        {
            Items =
            [
                Item("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active),
                Item("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Active),
            ],
        };
        var (client, handler) = Make(
            channel1,
            StubHandler.Throw(new HttpRequestException("connection refused")),
            StubHandler.Status(201, """{"created":true}"""));

        var result = await client.SendAsync(HttpMethod.Post, "/api/s3/clusters", null, CancellationToken.None);

        result.StatusCode.Should().Be(201);
        result.Body.Should().Be("""{"created":true}""");
        handler.Calls.Select(call => call.Uri.Host).Should().Equal("s3worker-a", "s3worker-b");
    }

    [Fact]
    public async Task Send_FailsOver_On401Or403_AndTreatsOtherStatusesAsResult()
    {
        const string conflictBody = """{"detail":"cluster exists"}""";
        foreach (var authStatus in new[] { 401, 403 })
        {
            var channel1 = new FakeChannel1
            {
                Items =
                [
                    Item("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active),
                    Item("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Active),
                    Item("s3worker-c", "https://s3worker-c:8080", WorkerAddressStatus.Active),
                ],
            };
            var (client, handler) = Make(
                channel1,
                StubHandler.Status(authStatus),
                StubHandler.Status(409, conflictBody));

            var act = () => client.SendAsync(HttpMethod.Post, "/api/s3/clusters", null, CancellationToken.None);

            var error = await act.Should().ThrowAsync<Channel2AgentException>();
            error.Which.StatusCode.Should().Be(409);
            error.Which.Body.Should().Be(conflictBody);
            handler.Calls.Select(call => call.Uri.Host).Should().Equal("s3worker-a", "s3worker-b");
        }
    }

    [Fact]
    public async Task Send_ThrowsWorkerApiUnavailable_WhenNoActiveAddresses()
    {
        IReadOnlyList<WorkerAddressStatusItem>[] variants =
        [
            [],
            [
                Item("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Stale),
                Item("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Unreachable),
            ],
        ];
        foreach (var items in variants)
        {
            var (client, handler) = Make(new FakeChannel1 { Items = items }, StubHandler.Status(200));

            var act = () => client.SendAsync(HttpMethod.Get, "/api/s3/clusters", null, CancellationToken.None);

            await act.Should().ThrowAsync<WorkerApiUnavailableException>();
            handler.Calls.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Send_SerializesBodyAsJson_AndNeverRetriesAfterResponse()
    {
        var channel1 = new FakeChannel1
        {
            Items =
            [
                Item("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active),
                Item("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Active),
            ],
        };
        var payload = new TestPayload("backups", true);
        var (client, handler) = Make(channel1, StubHandler.Status(503, """{"detail":"busy"}"""));

        var act = () => client.SendAsync(HttpMethod.Post, "/api/s3/clusters", payload, CancellationToken.None);

        var error = await act.Should().ThrowAsync<Channel2AgentException>();
        error.Which.StatusCode.Should().Be(503);
        handler.Calls.Should().ContainSingle();
        handler.Calls[0].Body.Should().NotBeNull();
        JsonSerializer.Deserialize<TestPayload>(handler.Calls[0].Body!).Should().Be(payload);
    }

    [Fact]
    public async Task Send_MapsChannel1FailuresToWorkerApiUnavailable()
    {
        Exception[] failures =
        [
            new Channel1AgentException(503, "secret-body"),
            new Channel1ResponseFormatException(),
        ];
        foreach (var failure in failures)
        {
            var (client, handler) = Make(new FakeChannel1 { Failure = failure }, StubHandler.Status(200));

            var act = () => client.SendAsync(HttpMethod.Get, "/api/s3/clusters", null, CancellationToken.None);

            var error = await act.Should().ThrowAsync<WorkerApiUnavailableException>();
            error.Which.Message.Should().NotContain("secret-body");
            handler.Calls.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Send_FailsOverToNextActive_OnTaskCanceledException()
    {
        var channel1 = new FakeChannel1
        {
            Items =
            [
                Item("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active),
                Item("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Active),
            ],
        };
        var (client, handler) = Make(
            channel1,
            StubHandler.Throw(new TaskCanceledException("timeout")),
            StubHandler.Status(201, """{"created":true}"""));

        var result = await client.SendAsync(HttpMethod.Post, "/api/s3/clusters", null, CancellationToken.None);

        result.StatusCode.Should().Be(201);
        handler.Calls.Select(call => call.Uri.Host).Should().Equal("s3worker-a", "s3worker-b");
    }

    [Fact]
    public async Task Send_ThrowsWorkerApiUnavailable_WhenAllActiveAddressesExhausted()
    {
        var channel1 = new FakeChannel1
        {
            Items =
            [
                Item("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active),
                Item("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Active),
            ],
        };
        var (client, handler) = Make(
            channel1,
            StubHandler.Throw(new HttpRequestException("connection refused")),
            StubHandler.Status(403, "secret-detail-body"));

        var act = () => client.SendAsync(HttpMethod.Post, "/api/s3/clusters", null, CancellationToken.None);

        var error = await act.Should().ThrowAsync<WorkerApiUnavailableException>();
        error.Which.Message.Should().NotContain("secret-detail-body").And.NotContain("connection refused");
        handler.Calls.Select(call => call.Uri.Host).Should().Equal("s3worker-a", "s3worker-b");
    }
}
