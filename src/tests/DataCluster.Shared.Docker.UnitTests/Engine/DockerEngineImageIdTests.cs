using System.Net;
using System.Text;
using FluentAssertions;
using DataCluster.Shared.Docker;
using Xunit;

namespace DataCluster.Shared.Docker.UnitTests.Engine;

// Docker-факты дрифта сервисов: ID образа контейнера и ID декларированного образа.
public class DockerEngineImageIdTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(string Method, string Url)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.Method.Method, request.RequestUri!.PathAndQuery));
            return responder(request);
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
    public async Task InspectContainer_MapsImageToImageId()
    {
        var handler = new FakeHandler(_ => Json(
            """{"Id":"abc","Image":"sha256:image-id","Config":{"Hostname":"app"},"State":{"Running":true}}"""));
        var engine = NewEngine(handler);

        var result = await engine.InspectContainerAsync("abc", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ImageId.Should().Be("sha256:image-id");
    }

    [Fact]
    public async Task GetImageId_200_ReturnsId()
    {
        var handler = new FakeHandler(_ => Json("""{"Id":"sha256:declared-id"}"""));
        var engine = NewEngine(handler);

        var result = await engine.GetImageIdAsync("probe:dev", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("sha256:declared-id");
        handler.Requests.Should().ContainSingle().Which.Url.Should().Be("/v1.44/images/probe%3Adev/json");
    }

    [Fact]
    public async Task GetImageId_404_ReturnsSuccessNull()
    {
        var handler = new FakeHandler(_ => Json("""{"message":"No such image"}""", HttpStatusCode.NotFound));
        var engine = NewEngine(handler);

        var result = await engine.GetImageIdAsync("probe:missing", CancellationToken.None);

        result.IsSuccess.Should().BeTrue("missing image is a docker fact, not an inspect failure");
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task GetImageId_500_IsFailed()
    {
        var handler = new FakeHandler(_ => Json("""{"message":"internal"}""", HttpStatusCode.InternalServerError));
        var engine = NewEngine(handler);

        var result = await engine.GetImageIdAsync("probe:dev", CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("500");
    }

    [Fact]
    public async Task GetImageId_EscapesImageName()
    {
        var handler = new FakeHandler(_ => Json("""{"Id":"sha256:id"}"""));
        var engine = NewEngine(handler);

        await engine.GetImageIdAsync("registry.local/probe:dev", CancellationToken.None);

        handler.Requests.Should().ContainSingle().Which.Url.Should().Be("/v1.44/images/registry.local%2Fprobe%3Adev/json");
    }
}
