using System.Net;
using System.Text;
using FluentAssertions;
using DataCluster.Shared.Docker;
using Xunit;

namespace DataCluster.Shared.Docker.UnitTests.Engine;

// Новые docker-факты StartupPanel: GET /info, существование сети,
// State.Health.Status контейнера (arch/startup-panel/04-tls-zip.md §1,
// arch/startup-panel/03-startup-process.md §3).
public class DockerEnginePanelFactsTests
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
    public async Task InspectContainer_MapsHealthStatus()
    {
        var handler = new FakeHandler(_ => Json(
            """{"Id":"abc","Config":{"Hostname":"app"},"State":{"Running":true,"Health":{"Status":"healthy"}}}"""));
        var engine = NewEngine(handler);

        var result = await engine.InspectContainerAsync("abc", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.HealthStatus.Should().Be("healthy");
    }

    [Fact]
    public async Task InspectContainer_HealthMissing_IsNull()
    {
        var handler = new FakeHandler(_ => Json(
            """{"Id":"abc","Config":{"Hostname":"app"},"State":{"Running":true}}"""));
        var engine = NewEngine(handler);

        var result = await engine.InspectContainerAsync("abc", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.HealthStatus.Should().BeNull();
    }

    [Fact]
    public async Task GetHostInfo_200_ReturnsName()
    {
        var handler = new FakeHandler(_ => Json("""{"Name":"docker-host"}"""));
        var engine = NewEngine(handler);

        var result = await engine.GetHostInfoAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("docker-host");
        handler.Requests.Should().ContainSingle().Which.Url.Should().Be("/v1.44/info");
    }

    [Fact]
    public async Task GetHostInfo_500_IsFailed()
    {
        var handler = new FakeHandler(_ => Json("""{"message":"internal"}""", HttpStatusCode.InternalServerError));
        var engine = NewEngine(handler);

        var result = await engine.GetHostInfoAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("500");
    }

    [Fact]
    public async Task NetworkExists_200_ReturnsTrue()
    {
        var handler = new FakeHandler(_ => Json("""{"Name":"dc-net"}"""));
        var engine = NewEngine(handler);

        var result = await engine.NetworkExistsAsync("dc-net", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Should().BeTrue();
        handler.Requests.Should().ContainSingle().Which.Url.Should().Be("/v1.44/networks/dc-net");
    }

    [Fact]
    public async Task NetworkExists_404_ReturnsFalse()
    {
        var handler = new FakeHandler(_ => Json("""{"message":"network not found"}""", HttpStatusCode.NotFound));
        var engine = NewEngine(handler);

        var result = await engine.NetworkExistsAsync("dc-net", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Should().BeFalse();
    }

    [Fact]
    public async Task NetworkExists_500_IsFailed()
    {
        var handler = new FakeHandler(_ => Json("""{"message":"internal"}""", HttpStatusCode.InternalServerError));
        var engine = NewEngine(handler);

        var result = await engine.NetworkExistsAsync("dc-net", CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("500");
    }
}
