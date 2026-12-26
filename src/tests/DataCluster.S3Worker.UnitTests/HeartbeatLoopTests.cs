using System.Net;
using System.Text;
using DataCluster.S3Worker.App;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class HeartbeatLoopTests
{
    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _respond;
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        public CaptureHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return _respond(request, Body ?? string.Empty);
        }
    }

    private static HttpResponseMessage Respond(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static FixedClock Clock => new(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000));

    [Fact]
    public void Build_UsesTimeProviderAndRejectsInvalidInputs()
    {
        var built = HeartbeatLoop.Build("s3worker-1", "https://s3worker-1:8080", true, Clock);
        built.IsSuccess.Should().BeTrue();
        built.Value.Instance.Should().Be("s3worker-1");
        built.Value.Address.Should().Be("https://s3worker-1:8080");
        built.Value.LeaderClaim.Should().BeTrue();
        built.Value.Unix.Should().Be(1_700_000_000);

        foreach (var (instance, address, clock) in new (string, string, TimeProvider)[]
        {
            ("", "https://s3worker-1:8080", Clock),
            ("   ", "https://s3worker-1:8080", Clock),
            ("s3worker-1", "http://s3worker-1:8080", Clock),
            ("s3worker-1", "/api/heartbeat", Clock),
            ("s3worker-1", "https://", Clock),
            ("s3worker-1", "https://s3worker-1:8080", new FixedClock(DateTimeOffset.UnixEpoch)),
        })
        {
            var rejected = HeartbeatLoop.Build(instance, address, false, clock);
            rejected.IsSuccess.Should().BeFalse();
            rejected.Error.Should().BeOfType<ArgumentException>();
        }
    }

    [Fact]
    public async Task SendAsync_PostsExactHeartbeatAndParsesAccepted()
    {
        var handler = new CaptureHandler((_, _) => Respond("""{"accepted":true}"""));
        using var http = new HttpClient(handler);
        var payload = HeartbeatLoop.Build(
            "s3worker-1", "https://s3worker-1:8080", true, Clock).Value;

        var result = await HeartbeatLoop.SendAsync(http, "https://etcd-seed:8080", payload, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeTrue();
        handler.Request!.Method.Should().Be(HttpMethod.Post);
        handler.Request!.RequestUri.Should().Be("https://etcd-seed:8080/api/s3worker/heartbeat");
        handler.Body.Should().Be(
            """{"instance":"s3worker-1","address":"https://s3worker-1:8080","leader_claim":true,"unix":1700000000}""");
    }

    [Fact]
    public async Task SendAsync_FailsOn400And503()
    {
        foreach (var status in new[] { HttpStatusCode.BadRequest, HttpStatusCode.ServiceUnavailable })
        {
            using var http = new HttpClient(new CaptureHandler((_, _) => Respond("{}", status)));
            var payload = HeartbeatLoop.Build(
                "s3worker-1", "https://s3worker-1:8080", false, Clock).Value;
            var failed = await HeartbeatLoop.SendAsync(
                http, "https://etcd-seed:8080", payload, CancellationToken.None);
            failed.IsSuccess.Should().BeFalse();
            failed.Error!.Message.Should().Contain("heartbeat");
        }
    }

    [Fact]
    public async Task SendAsync_FailsOnInvalidJsonAndAcceptedFalse()
    {
        foreach (var body in new[] { "{not-json", """{"accepted":false}""" })
        {
            using var http = new HttpClient(new CaptureHandler((_, _) => Respond(body)));
            var payload = HeartbeatLoop.Build(
                "s3worker-1", "https://s3worker-1:8080", false, Clock).Value;
            var failed = await HeartbeatLoop.SendAsync(
                http, "https://etcd-seed:8080", payload, CancellationToken.None);
            failed.IsSuccess.Should().BeFalse();
            failed.Error!.Message.Should().Contain("heartbeat");
        }
    }
}
