using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class ClusterClaimsTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string ClaimKey = "/s3worker/claims/demo";
    private const string WorkKey = "/s3worker/work/demo";

    private static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    private static string Claim(string instance, long sinceUnix)
        => $$"""{"instance":"{{instance}}","since_unix":{{sinceUnix}}}""";

    private static (ClusterClaims Claims, SettingsStoreHandler Store) CreateClaims(
        Dictionary<string, string?>? initial = null,
        Action<int, string>? beforeRead = null)
    {
        var store = new SettingsStoreHandler(initial, beforeRead: beforeRead);
        var repository = new SettingsRepository(new HttpClient(store), BaseUrl);
        return (new ClusterClaims(repository), store);
    }

    [Fact]
    public async Task Claims_AcquireRenewRelease()
    {
        var (claims, store) = CreateClaims();

        var acquired = await claims.AcquireAsync("demo", "worker-a", 1000, CancellationToken.None);
        acquired.IsSuccess.Should().BeTrue(acquired.Error?.Message);
        acquired.Value.Should().Be(LeaderDecision.Acquired);
        store.Values[ClaimKey].Should().Be(Claim("worker-a", 1000));

        var verified = await claims.VerifyAsync("demo", "worker-a", 1005, CancellationToken.None);
        verified.IsSuccess.Should().BeTrue(verified.Error?.Message);
        verified.Value.Should().BeTrue();

        var renewed = await claims.AcquireAsync("demo", "worker-a", 1006, CancellationToken.None);
        renewed.Value.Should().Be(LeaderDecision.Renewed);
        store.Values[ClaimKey].Should().Be(Claim("worker-a", 1006));

        var released = await claims.ReleaseAsync("demo", "worker-a", CancellationToken.None);
        released.IsSuccess.Should().BeTrue(released.Error?.Message);
        store.Values.Should().NotContainKey(ClaimKey);

        var afterRelease = await claims.VerifyAsync("demo", "worker-a", 1007, CancellationToken.None);
        afterRelease.Value.Should().BeFalse();
    }

    [Fact]
    public async Task Claims_Ttl15Takeover()
    {
        var (claims, store) = CreateClaims(new Dictionary<string, string?>
        {
            [ClaimKey] = Claim("worker-b", 1000),
        });

        var boundary = await claims.VerifyAsync("demo", "worker-a", 1015, CancellationToken.None);
        boundary.Value.Should().BeFalse();
        var lost = await claims.AcquireAsync("demo", "worker-a", 1015, CancellationToken.None);
        lost.Value.Should().Be(LeaderDecision.Lost);
        store.Values[ClaimKey].Should().Be(Claim("worker-b", 1000));

        var takeover = await claims.AcquireAsync("demo", "worker-a", 1016, CancellationToken.None);
        takeover.IsSuccess.Should().BeTrue(takeover.Error?.Message);
        takeover.Value.Should().Be(LeaderDecision.Acquired);
        store.Values[ClaimKey].Should().Be(Claim("worker-a", 1016));
    }

    [Fact]
    public async Task Claims_ReverifyBeforeAction()
    {
        // Второе чтение перед действием видит чужой клэйм: действие запрещено.
        var store = new SettingsStoreHandler(new Dictionary<string, string?>
        {
            [ClaimKey] = Claim("worker-a", 1000),
        });
        store.BeforeRead = (readNo, prefix) =>
        {
            if (readNo == 2 && prefix == ClaimKey)
                store.Values[ClaimKey] = Claim("worker-b", 1002);
        };
        var claims = new ClusterClaims(new SettingsRepository(new HttpClient(store), BaseUrl));

        var verify = await claims.VerifyAsync("demo", "worker-a", 1002, CancellationToken.None);
        verify.IsSuccess.Should().BeTrue(verify.Error?.Message);
        verify.Value.Should().BeFalse();

        // Отзыв чужого клэйма не удаляет его.
        var otherRelease = await claims.ReleaseAsync("demo", "worker-a", CancellationToken.None);
        otherRelease.IsSuccess.Should().BeTrue(otherRelease.Error?.Message);
        store.Values[ClaimKey].Should().Be(Claim("worker-b", 1002));
    }

    [Fact]
    public async Task Journal_FormatAndLastErrorRedacted()
    {
        var (claims, store) = CreateClaims();

        var written = await claims.WriteJournalAsync(
            "demo", "provision", "waiting-secrets", "worker-a", 1234,
            "secret_key=abc123 root_password=pwd999 access_key=ak777", "east1", CancellationToken.None);
        written.IsSuccess.Should().BeTrue(written.Error?.Message);

        var json = store.Values[WorkKey]!;
        json.Should().NotContain("abc123").And.NotContain("pwd999").And.NotContain("ak777");
        using var doc = JsonDocument.Parse(json);
        doc.RootElement.GetProperty("op").GetString().Should().Be("provision");
        doc.RootElement.GetProperty("phase").GetString().Should().Be("waiting-secrets");
        doc.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(1234);
        doc.RootElement.GetProperty("instance").GetString().Should().Be("east1");
        doc.RootElement.TryGetProperty("last_error", out _).Should().BeTrue();
        var parsed = DomainValidation.TryParseWorkJournal(json);
        parsed.IsSuccess.Should().BeTrue();
        parsed.Value.Phase.Should().Be("waiting-secrets");

        // JSON-форма с кавычками вокруг имени ключа (тела ответов Docker Engine API).
        var jsonForm = await claims.WriteJournalAsync(
            "demo", "provision", "waiting-secrets", "worker-a", 1236,
            """{"secret_key":"abc123","root_password":"pwd999"}""", "east1", CancellationToken.None);
        jsonForm.IsSuccess.Should().BeTrue(jsonForm.Error?.Message);
        var jsonStored = store.Values[WorkKey]!;
        jsonStored.Should().NotContain("abc123").And.NotContain("pwd999");
        using var jsonDoc = JsonDocument.Parse(jsonStored);
        var lastError = jsonDoc.RootElement.GetProperty("last_error").GetString()!;
        lastError.Should().Contain("secret_key=[redacted]").And.Contain("root_password=[redacted]");

        var clean = await claims.WriteJournalAsync(
            "demo", "supervise", "done", "worker-a", 1240, null, null, CancellationToken.None);
        clean.IsSuccess.Should().BeTrue(clean.Error?.Message);
        using var cleanDoc = JsonDocument.Parse(store.Values[WorkKey]!);
        cleanDoc.RootElement.TryGetProperty("last_error", out _).Should().BeFalse();
        cleanDoc.RootElement.TryGetProperty("instance", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Docker_SpecNoHostPorts()
    {
        var options = new S3WorkerDockerOptions
        {
            Mode = "Plain",
            Hosts = [new S3WorkerDockerHost { Name = "local", Endpoint = "unix:///var/run/docker.sock" }],
            Images = new S3WorkerDockerImages { OwnS3 = "owns3:dev" },
            TestLabelKey = "it-run",
            TestLabelValue = "tag-123",
        };
        var engine = new FakeDockerEngine();
        var gateway = new DockerNodeGateway(
            options, new FakeDockerFactory(("local", engine)), new FakeEnvComposer());

        var result = await gateway.EnsureNodeAsync(
            "demo", "east1", new NodeResources("2", "4Gi", "10Gi"), "contour-net", CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);

        engine.LastSpec.Should().NotBeNull();
        var spec = engine.LastSpec!;
        spec.Image.Should().Be("owns3:dev");
        spec.Ports.Should().BeEmpty();
        spec.Hostname.Should().Be("s3w-demo-east1");
        spec.Network.Should().Be("contour-net");
        spec.NetworkAliases.Should().Equal("s3w-demo-east1");
        spec.VolumeName.Should().Be("s3w-demo-east1-data");
        spec.VolumeDest.Should().Be("/data");
        spec.RestartPolicy.Should().Be("unless-stopped");
        spec.CpuCores.Should().Be(2d);
        spec.MemoryBytes.Should().Be(4L * 1024 * 1024 * 1024);
        spec.Labels.Should().Contain(new KeyValuePair<string, string>("s3worker", "demo"));
        spec.Labels.Should().Contain(new KeyValuePair<string, string>("s3worker.instance", "east1"));
        spec.Labels.Should().Contain(new KeyValuePair<string, string>("it-run", "tag-123"));
        engine.LastVolume.Should().Be(("s3w-demo-east1-data", "s3worker", "demo"));
        engine.LastCreatedName.Should().Be("s3w-demo-east1");
    }

    [Fact]
    public async Task Docker_ObjectsFilteredByPrefixAndLabel()
    {
        var engine = new FakeDockerEngine();
        engine.Containers.AddRange([
            new DockerContainer("c1", ["/s3w-demo-east1"], "running", "owns3:dev",
                new Dictionary<string, string> { ["s3worker"] = "demo" }),
            new DockerContainer("c2", ["/s3w-demo-other"], "running", "owns3:dev",
                new Dictionary<string, string> { ["s3worker"] = "other" }),
            new DockerContainer("c3", ["/s3w-demo2-east1"], "running", "owns3:dev",
                new Dictionary<string, string> { ["s3worker"] = "demo2" }),
            new DockerContainer("c4", ["/etcd-node-1"], "running", "etcd:dev",
                new Dictionary<string, string>()),
        ]);
        engine.Volumes.AddRange(["s3w-demo-east1-data", "s3w-demo-other-data", "other-volume"]);
        engine.VolumeLabels["s3w-demo-east1-data"] = new Dictionary<string, string> { ["s3worker"] = "demo" };
        engine.VolumeLabels["s3w-demo-other-data"] = new Dictionary<string, string> { ["s3worker"] = "other" };

        var options = new S3WorkerDockerOptions
        {
            Hosts = [new S3WorkerDockerHost { Name = "local", Endpoint = "unix:///var/run/docker.sock" }],
        };
        var factory = new FakeDockerFactory(("local", engine));
        var gateway = new DockerNodeGateway(
            options, factory, new FakeEnvComposer());

        var objects = await gateway.ListNodeObjectsAsync("demo", CancellationToken.None);
        objects.IsSuccess.Should().BeTrue(objects.Error?.Message);
        objects.Value.Should().HaveCount(2);
        objects.Value.Should().ContainSingle(o => o.Kind == DockerNodeObjectKind.Container && o.Name == "s3w-demo-east1" && o.Host == "local");
        objects.Value.Should().ContainSingle(o => o.Kind == DockerNodeObjectKind.Volume && o.Name == "s3w-demo-east1-data" && o.Host == "local");

        // Движок кэшируется по хосту: повторные обращения не создают HttpClient.
        gateway.EngineFor("local").Value.Should().BeSameAs(engine);
        gateway.EngineFor("local").Value.Should().BeSameAs(engine);
        factory.CreateCalls.Should().Be(1);
    }

    [Fact]
    public async Task Docker_HealthProbeUsesDns9000()
    {
        var health = new FakeHealthHandler();
        var engine = new FakeDockerEngine
        {
            InspectResult = new DockerContainerInspect("id", "s3worker-1", [], [], [], Networks: ["contour-net"]),
        };
        var options = new S3WorkerDockerOptions
        {
            Hosts = [new S3WorkerDockerHost { Name = "local", Endpoint = "unix:///var/run/docker.sock" }],
        };
        var gateway = new DockerNodeGateway(
            options, new FakeDockerFactory(("local", engine)), new FakeEnvComposer(),
            new HttpClient(health), _ => null);

        var healthy = await gateway.ProbeHealthAsync("s3w-demo-east1", CancellationToken.None);
        healthy.IsSuccess.Should().BeTrue(healthy.Error?.Message);
        healthy.Value.Should().BeTrue();
        health.Uris.Should().Equal("http://s3w-demo-east1:9000/healthz");

        health.Status = HttpStatusCode.ServiceUnavailable;
        var sick = await gateway.ProbeHealthAsync("s3w-demo-east1", CancellationToken.None);
        sick.IsSuccess.Should().BeTrue(sick.Error?.Message);
        sick.Value.Should().BeFalse();

        var network = await gateway.ResolveContourNetworkAsync("s3worker-1", CancellationToken.None);
        network.IsSuccess.Should().BeTrue(network.Error?.Message);
        network.Value.Should().Be("contour-net");

        engine.InspectResult = engine.InspectResult with { Networks = [] };
        var noNetwork = await gateway.ResolveContourNetworkAsync("s3worker-1", CancellationToken.None);
        noNetwork.IsSuccess.Should().BeFalse();

        await gateway.DisposeAsync();
        engine.Disposed.Should().BeTrue();
    }
}

internal sealed class FakeEnvComposer : IInstanceEnvComposer
{
    public ValueTask<Result<IReadOnlyDictionary<string, string>>> ComposeAsync(
        string cluster, string instance, string dns, CancellationToken ct)
        => ValueTask.FromResult(Result<IReadOnlyDictionary<string, string>>.Success(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["OWNS3_DATA_DIR"] = "/data",
                ["OWNS3_REPLICATION_ADVERTISED_ENDPOINT"] = $"http://{dns}:9000",
            }));
}

internal sealed class FakeDockerFactory : DockerEngineFactory
{
    private readonly Dictionary<string, FakeDockerEngine> _engines = new(StringComparer.Ordinal);
    public int CreateCalls { get; private set; }

    public FakeDockerFactory(params (string Host, FakeDockerEngine Engine)[] engines)
    {
        foreach (var (host, engine) in engines)
            _engines[host] = engine;
    }

    public override IDockerEngine Create(string endpoint, string? hostAlias = null)
    {
        CreateCalls++;
        return _engines.TryGetValue(hostAlias ?? string.Empty, out var engine)
            ? engine
            : _engines.Values.FirstOrDefault() ?? new FakeDockerEngine();
    }
}

internal sealed class FakeHealthHandler : HttpMessageHandler
{
    public List<string> Uris { get; } = [];
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Uris.Add(request.RequestUri!.ToString());
        return Task.FromResult(new HttpResponseMessage(Status));
    }
}

internal sealed class FakeDockerEngine : IDockerEngine, IDockerVolumeInspector
{
    public List<DockerContainer> Containers { get; } = [];
    public List<string> Volumes { get; } = [];
    public Dictionary<string, IReadOnlyDictionary<string, string>> VolumeLabels { get; } = new(StringComparer.Ordinal);
    public HashSet<(string Host, int Port)> BusyPorts { get; set; } = new();
    public DockerContainerInspect InspectResult { get; set; } = new("id", "host", [], [], []);
    public NodeLimits? Limits { get; set; } = new(2_000_000_000L, 4L * 1024 * 1024 * 1024);
    public bool ImagePresent { get; set; } = true;

    public ContainerSpec? LastSpec { get; private set; }
    public string? LastCreatedName { get; private set; }
    public (string Name, string LabelKey, string Label)? LastVolume { get; private set; }
    public int EnsureVolumeCalls { get; private set; }
    public int CreateContainerCalls { get; private set; }
    public int StartCalls { get; private set; }
    public int RemoveContainerCalls { get; private set; }
    public int RemoveVolumeCalls { get; private set; }
    public int BusyPortsCalls { get; private set; }
    public int InspectCalls { get; private set; }
    public int ListContainersCalls { get; private set; }
    public int ListVolumesCalls { get; private set; }
    public bool Disposed { get; private set; }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
    public Task<Result> PingAsync(CancellationToken ct) => Task.FromResult(Result.Success());
    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct)
        => Task.FromResult(Result<DockerServerVersion>.Success(new("27.0.0", "amd64")));

    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
    {
        ListContainersCalls++;
        IReadOnlyList<DockerContainer> matched = Containers
            .Where(c => c.Names.Any(n => n.TrimStart('/').StartsWith(namePrefix, StringComparison.Ordinal))
                        && (all || string.Equals(c.State, "running", StringComparison.Ordinal)))
            .ToArray();
        return Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(matched));
    }

    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
    {
        InspectCalls++;
        return Task.FromResult(Result<DockerContainerInspect>.Success(InspectResult));
    }

    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct)
        => Task.FromResult(Result<string>.Success(string.Empty));
    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
    {
        CreateContainerCalls++;
        LastSpec = spec;
        LastCreatedName = name;
        Containers.Add(new DockerContainer(name, [$"/{name}"], "running", spec.Image, spec.Labels));
        return Task.FromResult(Result.Success());
    }

    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
    {
        StartCalls++;
        return Task.FromResult(Result.Success());
    }

    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        => Task.FromResult(Result.Success());
    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct)
        => Task.FromResult(Result.Success());

    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
    {
        RemoveContainerCalls++;
        Containers.RemoveAll(c => c.Id == idOrName || c.Names.Contains("/" + idOrName));
        return Task.FromResult(Result.Success());
    }

    public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct)
        => Task.FromResult(Result<string>.Success(string.Empty));
    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Task.FromResult(Result.Success());
    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Task.FromResult(Result.Success());
    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct)
        => Task.FromResult(Result.Success());

    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct)
    {
        RemoveVolumeCalls++;
        Volumes.Remove(name);
        VolumeLabels.Remove(name);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
        => Task.FromResult(Result<bool>.Success(Volumes.Contains(name)));

    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct)
        => Task.FromResult(Result<bool>.Success(ImagePresent));

    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
    {
        EnsureVolumeCalls++;
        if (!Volumes.Contains(name)) Volumes.Add(name);
        VolumeLabels.TryAdd(name, new Dictionary<string, string>());
        return Task.FromResult(Result.Success());
    }

    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
    {
        ListVolumesCalls++;
        IReadOnlyList<string> matched = Volumes
            .Where(v => v.StartsWith(namePrefix, StringComparison.Ordinal)).ToArray();
        return Task.FromResult(Result<IReadOnlyList<string>>.Success(matched));
    }

    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
    {
        EnsureVolumeCalls++;
        LastVolume = (name, labelKey, label);
        if (!Volumes.Contains(name)) Volumes.Add(name);
        VolumeLabels[name] = new Dictionary<string, string>(StringComparer.Ordinal) { [labelKey] = label };
        return Task.FromResult(Result.Success());
    }

    public Task<Result> EnsureVolumeAsync(
        string name, IReadOnlyDictionary<string, string> labels, CancellationToken ct)
    {
        EnsureVolumeCalls++;
        if (!Volumes.Contains(name)) Volumes.Add(name);
        VolumeLabels[name] = labels;
        return Task.FromResult(Result.Success());
    }

    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
    {
        RemoveVolumeCalls++;
        Volumes.Remove(name);
        VolumeLabels.Remove(name);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(
        string name, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(
            VolumeLabels.TryGetValue(name, out var labels) ? labels : null));

    public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<DockerSwarmNode>>.Success([]));
    public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => Task.FromResult(Result.Success());
    public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => Task.FromResult(Result.Success());
    public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<string>>.Success([]));
    public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<DockerService>>.Success([]));
    public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<DockerTask>>.Success([]));

    public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct)
    {
        BusyPortsCalls++;
        return Task.FromResult(Result<IReadOnlySet<(string Host, int Port)>>.Success(BusyPorts));
    }

    public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct)
        => Task.FromResult(Result<NodeLimits?>.Success(Limits));
    public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct)
        => Task.FromResult(Result<NodeLimits?>.Success(Limits));
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));
    public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<string>?>.Success(null));
    public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<string>?>.Success(null));
    public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct)
        => Task.FromResult(Result<DockerNodeEndpoint?>.Success(null));
}
