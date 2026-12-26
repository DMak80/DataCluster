using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using DataCluster.Shared.Docker;
using Xunit;

namespace DataCluster.Shared.Docker.UnitTests.Engine;

// Аддитивная поддержка словаря меток в ContainerSpec и EnsureVolumeAsync
// (arch/etcdnode/11-workers.md §3: три канонические метки атрибуции).
public class ContainerSpecLabelsTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, (HttpStatusCode Code, string Body)> responder)
        : HttpMessageHandler
    {
        public List<(string Method, string Url, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var payload = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.Method.Method, request.RequestUri!.PathAndQuery, payload));
            var (code, body) = responder(request);
            return new HttpResponseMessage(code)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }

    private static DockerEngine NewEngine(FakeHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://docker") }, "h1");

    private static JsonElement ToJson(object body)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void BuildContainerBody_MergesSpecLabelsWithLegacyLabelPair()
    {
        var spec = new ContainerSpec("img", [], "h", LabelKey: "legacy", Label: "v",
            Labels: new Dictionary<string, string>
            {
                ["datacluster.managed"] = "true",
                ["datacluster.worker.type"] = "s3worker",
                ["datacluster.worker.instance"] = "w1",
            });

        var labels = ToJson(DockerEngine.BuildContainerBody(spec)).GetProperty("Labels");
        labels.GetProperty("legacy").GetString().Should().Be("v");
        labels.GetProperty("datacluster.managed").GetString().Should().Be("true");
        labels.GetProperty("datacluster.worker.type").GetString().Should().Be("s3worker");
        labels.GetProperty("datacluster.worker.instance").GetString().Should().Be("w1");

        // Регрессия: при Labels == null пишется только legacy-пара.
        var legacyOnly = new ContainerSpec("img", [], "h", LabelKey: "legacy", Label: "v");
        var legacyLabels = ToJson(DockerEngine.BuildContainerBody(legacyOnly)).GetProperty("Labels");
        legacyLabels.EnumerateObject().Select(p => p.Name).Should().Equal("legacy");
    }

    [Fact]
    public async Task EnsureVolumeAsync_WithLabelsDictionary_SendsAllLabels()
    {
        var handler = new FakeHandler(_ => (HttpStatusCode.Conflict, """{"message":"volume already exists"}"""));
        var engine = NewEngine(handler);
        var labels = new Dictionary<string, string>
        {
            ["datacluster.managed"] = "true",
            ["datacluster.worker.type"] = "s3worker",
            ["datacluster.worker.instance"] = "w1",
        };

        var result = await engine.EnsureVolumeAsync("vol-1", labels, CancellationToken.None);

        result.IsSuccess.Should().BeTrue("409 already exists remains idempotent success");
        handler.Requests.Should().ContainSingle().Which.Url.Should().Be("/v1.44/volumes/create");
        var sent = JsonDocument.Parse(handler.Requests[0].Body!).RootElement;
        sent.GetProperty("Name").GetString().Should().Be("vol-1");
        var sentLabels = sent.GetProperty("Labels");
        sentLabels.EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo(["datacluster.managed", "datacluster.worker.type", "datacluster.worker.instance"]);
        sentLabels.GetProperty("datacluster.managed").GetString().Should().Be("true");
        sentLabels.GetProperty("datacluster.worker.type").GetString().Should().Be("s3worker");
        sentLabels.GetProperty("datacluster.worker.instance").GetString().Should().Be("w1");
    }

    [Fact]
    public void ContainerSpec_LabelsIsOptionalLastParameter_ExistingCallsUnchanged()
    {
        var spec = new ContainerSpec("img", [], "h");

        spec.Labels.Should().BeNull();
        ToJson(DockerEngine.BuildContainerBody(spec)).TryGetProperty("Labels", out _).Should().BeFalse();
    }
}
