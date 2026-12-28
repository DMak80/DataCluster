using System.Net;
using System.Text;
using DataCluster.S3Worker.App;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.UnitTests;

// Источник имени per-install бакета — /settings/s3worker/bucket, прочитанный
// через канал 3 (arch/s3worker/processes/i-worker-startup.md §1,
// arch/s3worker/08-operability.md §5).
public sealed class WorkerStartupTests
{
    private static S3WorkerOptions Options() => new(
        "", "", "", "", "", ["https://etcd-node:8080"], "s3worker-1", "https://s3worker-1:8080");

    private sealed class SettingsHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string? Body { get; private set; }
        public string? Uri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }

    private static string Items(string key, string raw)
        => $$"""{"items":[{"key":"{{key}}","value_b64":"{{Convert.ToBase64String(Encoding.UTF8.GetBytes(raw))}}","mod_revision":1,"version":1}]}""";

    [Fact]
    public async Task ReadBucketNameAsync_ReadsEtcdKeyThroughChannel3()
    {
        var handler = new SettingsHandler(Items(SettingsClient.BucketKey, "etcd-ea29"));
        using var http = new HttpClient(handler);

        var result = await WorkerStartup.ReadBucketNameAsync(Options(), http, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Be("etcd-ea29");
        handler.Uri.Should().Be("https://etcd-node:8080/api/s3worker/settings/read");
        handler.Body.Should().Be("""{"prefixes":["/settings/s3worker/bucket"]}""");
    }

    [Fact]
    public async Task ReadBucketNameAsync_AlreadyValidBucketName_IsUnchanged()
    {
        var handler = new SettingsHandler(Items(SettingsClient.BucketKey, "s3w-it-abc123"));
        using var http = new HttpClient(handler);

        var result = await WorkerStartup.ReadBucketNameAsync(Options(), http, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Be("s3w-it-abc123");
    }

    [Fact]
    public async Task ReadBucketNameAsync_MissingOrInvalidKey_FailsFast()
    {
        using var missing = new HttpClient(new SettingsHandler("""{"items":[]}"""));
        (await WorkerStartup.ReadBucketNameAsync(Options(), missing, CancellationToken.None))
            .IsSuccess.Should().BeFalse();

        foreach (var bad in new[] { "BAD_BUCKET", "etcd_ea29" })
        {
            using var invalid = new HttpClient(new SettingsHandler(Items(SettingsClient.BucketKey, bad)));
            (await WorkerStartup.ReadBucketNameAsync(Options(), invalid, CancellationToken.None))
                .IsSuccess.Should().BeFalse();
        }
    }
}
