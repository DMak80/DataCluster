using System.Net;
using System.Text;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class SettingsClientTests
{
    private const string BaseUrl = "https://etcd-seed:8080";

    private sealed class CaptureHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _respond;
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }
        public int Calls { get; private set; }

        public CaptureHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Request = request;
            Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return _respond(request, Body ?? string.Empty);
        }
    }

    private static HttpResponseMessage Respond(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task WriteBatch_EncodesBase64AndPostsAtomicBatch()
    {
        var handler = new CaptureHandler((_, _) => Respond("""{"written":1}"""));
        using var http = new HttpClient(handler);

        var result = await SettingsClient.WriteBatchAsync(
            http, BaseUrl, [("/s3worker/leader", """{"instance":"a"}""")], CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(1);
        handler.Request!.Method.Should().Be(HttpMethod.Post);
        handler.Request!.RequestUri.Should().Be(BaseUrl + "/api/s3worker/settings");
        handler.Body.Should().Contain("eyJpbnN0YW5jZSI6ImEifQ==");
    }

    [Fact]
    public async Task WriteBatch_RejectsEmptyAndOutOfDomainKeysBeforeHttp()
    {
        var handler = new CaptureHandler((_, _) => Respond("""{"written":9}"""));
        using var http = new HttpClient(handler);
        string[][] badBatches =
        [
            [],
            ["/settings/x"],
            ["/workers/coordination/s3worker/heartbeats/a"],
            ["/etcd/leader"],
            ["s3worker/leader"],
            ["/s3worker/"],
            ["/s3/clusters/"],
            ["/s3worker/leader", "/settings/x"],
        ];

        foreach (var keys in badBatches)
        {
            var items = keys.Select(key => (key, "value")).ToArray();
            var result = await SettingsClient.WriteBatchAsync(http, BaseUrl, items, CancellationToken.None);
            result.IsSuccess.Should().BeFalse();
        }

        handler.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ReadAsync_PostsPrefixesAndParsesItems()
    {
        var handler = new CaptureHandler((_, _) => Respond(
            """{"items":[{"key":"/s3worker/leader","value_b64":"eyJpbnN0YW5jZSI6ImEifQ==","mod_revision":7,"version":1}]}"""));
        using var http = new HttpClient(handler);

        var result = await SettingsClient.ReadAsync(http, BaseUrl, ["/s3worker/leader"], CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle();
        result.Value[0].Key.Should().Be("/s3worker/leader");
        result.Value[0].ValueB64.Should().Be("eyJpbnN0YW5jZSI6ImEifQ==");
        result.Value[0].ModRevision.Should().Be(7);
        result.Value[0].Version.Should().Be(1);
        handler.Request!.Method.Should().Be(HttpMethod.Post);
        handler.Request!.RequestUri.Should().Be(BaseUrl + "/api/s3worker/settings/read");
        handler.Body.Should().Be("""{"prefixes":["/s3worker/leader"]}""");

        foreach (var (status, body) in new[]
        {
            (HttpStatusCode.BadRequest, "{}"),
            (HttpStatusCode.ServiceUnavailable, "{}"),
            (HttpStatusCode.OK, "{not-json"),
        })
        {
            using var badHttp = new HttpClient(new CaptureHandler((_, _) => Respond(body, status)));
            var failed = await SettingsClient.ReadAsync(
                badHttp, BaseUrl, ["/s3worker/leader"], CancellationToken.None);
            failed.IsSuccess.Should().BeFalse();
            failed.Error!.Message.Should().NotContain(body);
        }
    }

    [Fact]
    public async Task ReadAsync_RejectsEmptyAndOutOfDomainPrefixesBeforeHttp()
    {
        var handler = new CaptureHandler((_, _) => Respond("""{"items":[]}"""));
        using var http = new HttpClient(handler);
        string[][] badPrefixes =
        [
            [],
            ["/settings/"],
            ["/workers/"],
            ["/etcd/"],
            ["s3worker/"],
            ["/s3worker/leader", "/settings/x"],
        ];

        foreach (var prefixes in badPrefixes)
        {
            var result = await SettingsClient.ReadAsync(http, BaseUrl, prefixes, CancellationToken.None);
            result.IsSuccess.Should().BeFalse();
        }

        var roots = await SettingsClient.ReadAsync(
            http, BaseUrl, ["/s3worker/", "/s3/clusters/"], CancellationToken.None);
        roots.IsSuccess.Should().BeTrue();
        var bucket = await SettingsClient.ReadAsync(
            http, BaseUrl, [SettingsClient.BucketKey], CancellationToken.None);
        bucket.IsSuccess.Should().BeTrue();
        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task BucketKey_IsReadableButNotWritableOrDeletable()
    {
        var handler = new CaptureHandler((_, _) => Respond("""{"items":[],"deleted":0,"written":0}"""));
        using var http = new HttpClient(handler);

        (await SettingsClient.ReadAsync(http, BaseUrl, [SettingsClient.BucketKey], CancellationToken.None))
            .IsSuccess.Should().BeTrue();
        (await SettingsClient.WriteBatchAsync(http, BaseUrl, [(SettingsClient.BucketKey, "etcd_ea29")], CancellationToken.None))
            .IsSuccess.Should().BeFalse();
        (await SettingsClient.DeleteAsync(http, BaseUrl, [SettingsClient.BucketKey], CancellationToken.None))
            .IsSuccess.Should().BeFalse();

        handler.Calls.Should().Be(1);
    }

    [Fact]
    public async Task DeleteAsync_PostsPrefixesAndHandlesRejections()
    {
        var handler = new CaptureHandler((_, _) => Respond("""{"deleted":2}"""));
        using var http = new HttpClient(handler);

        var result = await SettingsClient.DeleteAsync(
            http, BaseUrl, ["/s3worker/rotations/"], CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(2);
        handler.Request!.Method.Should().Be(HttpMethod.Post);
        handler.Request!.RequestUri.Should().Be(BaseUrl + "/api/s3worker/settings/delete");
        handler.Body.Should().Be("""{"prefixes":["/s3worker/rotations/"]}""");

        string[][] badPrefixes =
        [
            [],
            ["/settings/"],
            ["/workers/"],
            ["/etcd/"],
            ["s3worker/"],
        ];
        foreach (var prefixes in badPrefixes)
        {
            var invalid = await SettingsClient.DeleteAsync(http, BaseUrl, prefixes, CancellationToken.None);
            invalid.IsSuccess.Should().BeFalse();
        }

        handler.Calls.Should().Be(1);

        foreach (var (status, body) in new[]
        {
            (HttpStatusCode.BadRequest, "{}"),
            (HttpStatusCode.ServiceUnavailable, "{}"),
            (HttpStatusCode.OK, "{not-json"),
        })
        {
            using var badHttp = new HttpClient(new CaptureHandler((_, _) => Respond(body, status)));
            var failed = await SettingsClient.DeleteAsync(
                badHttp, BaseUrl, ["/s3worker/"], CancellationToken.None);
            failed.IsSuccess.Should().BeFalse();
            failed.Error!.Message.Should().NotContain(body);
        }
    }
}
