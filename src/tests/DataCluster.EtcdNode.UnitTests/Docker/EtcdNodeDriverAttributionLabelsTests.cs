using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.Docker;

// Канонические метки атрибуции managed-узлов etcd (arch/etcdnode/11-workers.md §3)
// при сохранении legacy etcdnode=member как для контейнеров, так и для томов.
public class EtcdNodeDriverAttributionLabelsTests
{
    private const string Name = "etcd-node-00a3-7f3c9a21b4e60d58";

    private sealed class FakeFactory(IDockerEngine engine) : DockerEngineFactory
    {
        public override IDockerEngine Create(string endpoint, string? hostAlias = null) => engine;
    }

    // Минимальный фейк, НЕ являющийся DockerEngine: проверяет аддитивный
    // фолбэк на прежний вызов EnsureVolumeAsync(name, labelKey, label, ct).
    private sealed class NonDockerEngine : IDockerEngine, IDockerVolumeInspector
    {
        public ContainerSpec? CreatedContainer { get; private set; }
        public List<(string Name, string LabelKey, string Label)> SingleLabelVolumes { get; } = [];
        public List<string> StartedContainers { get; } = [];

        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success((IReadOnlyList<DockerContainer>)[]));

        public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(string name, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));

        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
        {
            SingleLabelVolumes.Add((name, labelKey, label));
            return Task.FromResult(Result.Success());
        }

        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        {
            CreatedContainer = spec;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
        {
            StartedContainers.Add(idOrName);
            return Task.FromResult(Result.Success());
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        private static Task<Result> Ns() => Task.FromResult(Result.Failed(new NotSupportedException()));
        private static Task<Result<T>> Ns<T>() => Task.FromResult(Result<T>.Failed(new NotSupportedException()));
        public Task<Result> PingAsync(CancellationToken ct) => Ns();
        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Ns<DockerServerVersion>();
        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct) => Ns<DockerContainerInspect>();
        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Ns<string>();
        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct) => Ns();
        public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => Ns();
        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => Ns();
        public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => Ns<string>();
        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => Ns();
        public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct) => Ns<bool>();
        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => Ns<bool>();
        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<string>>();
        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct) => Ns<IReadOnlyList<DockerSwarmNode>>();
        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => Ns();
        public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<string>>();
        public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<DockerService>>();
        public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct) => Ns<IReadOnlyList<DockerTask>>();
        public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => Ns<IReadOnlySet<(string Host, int Port)>>();
        public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
        public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
        public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
        public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
        public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => Ns<DockerNodeEndpoint?>();
    }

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

    private static EtcdNodeSpec Spec(string name = Name) => new(
        name, "local", "img:test", [], new Dictionary<string, string>(), "contour-net");

    private static PlainEtcdNodeDriver Plain(IDockerEngine engine) => new(
        [new HostEndpoint("local", "unix:///var/run/docker.sock")], new FakeFactory(engine));

    private static void AssertCanonicalLabels(IReadOnlyDictionary<string, string> labels, string instance)
    {
        labels["datacluster.managed"].Should().Be("true");
        labels["datacluster.worker.type"].Should().Be("etcdnode");
        labels["datacluster.worker.instance"].Should().Be(instance);
        labels["etcdnode"].Should().Be("member");
    }

    [Fact]
    public async Task PlainDriver_CreateNodeAsync_PassesCanonicalAndLegacyLabels()
    {
        var engine = new NonDockerEngine();
        var driver = Plain(engine);

        var result = await driver.EnsureNodeAsync(Spec(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var created = engine.CreatedContainer!;
        created.Labels.Should().NotBeNull();
        AssertCanonicalLabels(created.Labels!, Name);
        created.LabelKey.Should().Be("etcdnode");
        created.Label.Should().Be("member");
        created.RestartPolicy.Should().Be("no");
    }

    [Fact]
    public async Task PlainDriver_EnsureVolumeAsync_WithDockerEngine_SendsCanonicalLabels()
    {
        var handler = new FakeHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Get && path.Contains("/containers/json"))
                return (HttpStatusCode.OK, "[]");
            if (request.Method == HttpMethod.Get && path.Contains("/volumes/"))
                return (HttpStatusCode.NotFound, """{"message":"No such volume"}""");
            if (request.Method == HttpMethod.Post && path.Contains("/volumes/create"))
                return (HttpStatusCode.Created, """{"Name":"created"}""");
            if (request.Method == HttpMethod.Post && path.Contains("/containers/create"))
                return (HttpStatusCode.Created, """{"Id":"c1"}""");
            if (request.Method == HttpMethod.Post && path.Contains("/start"))
                return (HttpStatusCode.NoContent, "");
            return (HttpStatusCode.InternalServerError, """{"message":"unexpected request"}""");
        });
        var engine = new DockerEngine(new HttpClient(handler) { BaseAddress = new Uri("http://docker") }, "local");
        var driver = Plain(engine);

        var result = await driver.EnsureNodeAsync(Spec(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var volumeRequests = handler.Requests
            .Where(r => r.Method == "POST" && r.Url.Contains("/volumes/create")).ToList();
        volumeRequests.Should().HaveCount(2);
        var volumeNames = volumeRequests.Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("Name").GetString());
        volumeNames.Should().BeEquivalentTo([Name + "-data", Name + "-snapshots"]);
        foreach (var request in volumeRequests)
        {
            var sent = JsonDocument.Parse(request.Body!).RootElement.GetProperty("Labels")
                .EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            AssertCanonicalLabels(sent, Name);
        }
    }

    [Fact]
    public async Task PlainDriver_CreateNodeAsync_OnNonDockerEngine_FallsBackToSingleLabel()
    {
        var engine = new NonDockerEngine();
        var driver = Plain(engine);

        var result = await driver.EnsureNodeAsync(Spec(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        engine.SingleLabelVolumes.Should().HaveCount(2);
        engine.SingleLabelVolumes.Select(v => v.Name)
            .Should().Equal(Name + "-data", Name + "-snapshots");
        engine.SingleLabelVolumes.Should().OnlyContain(v =>
            v.LabelKey == "etcdnode" && v.Label == "member");
    }

    [Fact]
    public async Task SwarmDriver_EnsureNodeAsync_SendsCanonicalAndLegacyLabelsOnServiceAndTaskContainer()
    {
        var handler = new FakeHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Get && path.Contains("/nodes"))
                return (HttpStatusCode.OK, """[{"ID":"id-a","Description":{"Hostname":"local"},"Status":{"State":"ready"}}]""");
            if (request.Method == HttpMethod.Get && path.Contains("/tasks"))
                return (HttpStatusCode.OK, "[]");
            if (request.Method == HttpMethod.Get && path.Contains("/services"))
                return (HttpStatusCode.OK, "[]");
            if (request.Method == HttpMethod.Get && path.Contains("/volumes/"))
                return (HttpStatusCode.NotFound, """{"message":"No such volume"}""");
            if (request.Method == HttpMethod.Post && path.Contains("/volumes/create"))
                return (HttpStatusCode.Created, """{"Name":"created"}""");
            if (request.Method == HttpMethod.Post && path.Contains("/services/create"))
                return (HttpStatusCode.Created, """{"ID":"svc1"}""");
            return (HttpStatusCode.InternalServerError, """{"message":"unexpected request"}""");
        });
        var engine = new DockerEngine(new HttpClient(handler) { BaseAddress = new Uri("http://docker") }, "local");
        var driver = new SwarmEtcdNodeDriver("manager", new FakeFactory(engine), []);

        var result = await driver.EnsureNodeAsync(Spec(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var serviceRequests = handler.Requests
            .Where(r => r.Method == "POST" && r.Url.Contains("/services/create")).ToList();
        serviceRequests.Should().HaveCount(1);
        var body = JsonDocument.Parse(serviceRequests[0].Body!).RootElement;
        foreach (var labelsElement in new[]
        {
            body.GetProperty("Labels"),
            body.GetProperty("TaskTemplate").GetProperty("ContainerSpec").GetProperty("Labels"),
        })
        {
            var sent = labelsElement.EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.GetString()!);
            AssertCanonicalLabels(sent, Name);
        }
    }
}
