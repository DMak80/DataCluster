using System.Net;
using System.Text;
using DataCluster.Shared.Docker;
using FluentAssertions;
using Xunit;

namespace DataCluster.Shared.Docker.UnitTests.Engine;

// Инструмент атрибуции томов (get /volumes/{name} + Mounts инспекта контейнера):
// 404 — тома нет (Success(null)), существующий том без меток — не-null пустой
// словарь; только volume-монты с непустым Name попадают в VolumeMounts.
public class VolumeInspectTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(string Method, string Url)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.Method.Method, request.RequestUri!.PathAndQuery));
            return Task.FromResult(responder(request));
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) => new()
    {
        StatusCode = code,
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private static DockerEngine NewEngine(FakeHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://docker") }, "h1");

    [Fact]
    public async Task InspectContainer_ParsesVolumeMountNames()
    {
        var handler = new FakeHandler(_ => Json(
            """
            {"Id":"abc","Config":{"Hostname":"app"},"State":{"Running":true},"Mounts":[
              {"Type":"volume","Name":"etcd-node-00a3-7f3c9a21b4e60d58-data","Destination":"/etcd-data"},
              {"Type":"bind","Name":"","Source":"/var/run/docker.sock","Destination":"/var/run/docker.sock"},
              {"Type":"volume","Name":"etcd-node-00a3-7f3c9a21b4e60d58-snapshots","Destination":"/snapshots"},
              {"Type":"volume","Name":"","Destination":"/empty"}
            ]}
            """));
        var engine = NewEngine(handler);

        var result = await engine.InspectContainerAsync("abc", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.VolumeMounts.Should().Equal("etcd-node-00a3-7f3c9a21b4e60d58-data", "etcd-node-00a3-7f3c9a21b4e60d58-snapshots");
    }

    [Fact]
    public async Task InspectVolume_ReturnsLabels()
    {
        var handler = new FakeHandler(_ => Json(
            """{"Name":"etcd-node-00a3-7f3c9a21b4e60d58-data","Labels":{"etcdnode":"member"}}"""));
        var engine = NewEngine(handler);

        var result = await engine.GetVolumeLabelsAsync("etcd-node-00a3-7f3c9a21b4e60d58-data", CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().ContainKey("etcdnode").WhoseValue.Should().Be("member");
        handler.Requests.Should().ContainSingle().Which.Url.Should().Be("/v1.44/volumes/etcd-node-00a3-7f3c9a21b4e60d58-data");
    }

    [Fact]
    public async Task InspectVolume_NotFound_ReturnsNull()
    {
        var handler = new FakeHandler(_ => Json(
            """{"message":"no such volume"}""", HttpStatusCode.NotFound));
        var engine = NewEngine(handler);

        var result = await engine.GetVolumeLabelsAsync("etcd-node-00a3-7f3c9a21b4e60d58-data", CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().BeNull("404 — тома нет, а не отказ инспекта");
    }

    [Fact]
    public async Task InspectVolume_NullLabels_ReturnsEmptyDictionary()
    {
        var handler = new FakeHandler(_ => Json(
            """{"Name":"etcd-node-00a3-9f3c9a21b4e60d58-data","Labels":null}"""));
        var engine = NewEngine(handler);

        var result = await engine.GetVolumeLabelsAsync("etcd-node-00a3-9f3c9a21b4e60d58-data", CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().NotBeNull("существующий том без меток отличается от отсутствующего (404)");
        result.Value.Should().BeEmpty();
    }
}
