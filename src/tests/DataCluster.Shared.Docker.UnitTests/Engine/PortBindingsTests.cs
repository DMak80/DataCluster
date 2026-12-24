using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Docker;
using FluentAssertions;
using Xunit;

namespace DataCluster.Shared.Docker.UnitTests.Engine;

// Публикация портов: HostIp (только loopback) и эфемерный HostPort=0 →
// PortBindings.HostPort=""; inspect возвращает фактический HostIp/HostPort
// (arch/startup-panel/03-startup-process.md §3, шаг seed-create).
public class PortBindingsTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public readonly List<(string Method, string Url, string Body)> Requests = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.Method.Method, request.RequestUri!.PathAndQuery, body));
            return responder(request);
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK)
        => new() { StatusCode = code, Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static DockerEngine NewEngine(FakeHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://docker") }, "h1");

    [Fact]
    public async Task CreateContainer_LoopbackDynamicPort_SendsHostIpAndEmptyHostPort()
    {
        var handler = new FakeHandler(_ => Json("""{"Id":"abc","Warnings":[]}""", HttpStatusCode.Created));
        var engine = NewEngine(handler);
        var spec = new ContainerSpec(
            "datacluster/etcdnode:dev",
            [new PortMap(8080, 0, "127.0.0.1")],
            "etcd-seed",
            RestartPolicy: "no");

        var result = await engine.CreateContainerAsync(spec, "etcd-seed", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        using var body = JsonDocument.Parse(handler.Requests.Single().Body);
        var binding = body.RootElement.GetProperty("HostConfig")
            .GetProperty("PortBindings").GetProperty("8080/tcp")[0];
        binding.GetProperty("HostIp").GetString().Should().Be("127.0.0.1");
        binding.GetProperty("HostPort").GetString().Should().BeEmpty(
            "пустой HostPort просит docker выделить эфемерный свободный порт");
    }

    [Fact]
    public async Task InspectContainer_ParsesLoopbackDynamicHostPort()
    {
        var handler = new FakeHandler(_ => Json(
            """
            {"Id":"seed-id","Config":{"Hostname":"etcd-seed","Env":[]},
             "State":{"Running":true},
             "NetworkSettings":{"Ports":{"8080/tcp":[{"HostIp":"127.0.0.1","HostPort":"49152"}]},"Networks":{}}}
            """));
        var engine = NewEngine(handler);

        var inspect = await engine.InspectContainerAsync("etcd-seed", CancellationToken.None);

        inspect.IsSuccess.Should().BeTrue();
        inspect.Value!.Ports.Should().ContainSingle()
            .Which.Should().Be(new PortMap(8080, 49152, "127.0.0.1"));
    }

    [Fact]
    public async Task InspectContainer_NormalizesWildcardHostIp_ToNull()
    {
        var handler = new FakeHandler(_ => Json(
            """
            {"Id":"c","Config":{"Hostname":"h","Env":[]},"State":{"Running":true},
             "NetworkSettings":{"Ports":{"80/tcp":[{"HostIp":"0.0.0.0","HostPort":"18080"},{"HostIp":"","HostPort":"18081"}]},"Networks":{}}}
            """));
        var engine = NewEngine(handler);

        var inspect = await engine.InspectContainerAsync("c", CancellationToken.None);

        inspect.IsSuccess.Should().BeTrue();
        inspect.Value!.Ports.Should().BeEquivalentTo(
            [new PortMap(80, 18080), new PortMap(80, 18081)],
            "wildcard/пустой HostIp — прежняя семантика «все интерфейсы» (HostIp=null)");
    }
}
