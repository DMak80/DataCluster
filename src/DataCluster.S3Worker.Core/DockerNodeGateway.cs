using System.Globalization;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;

namespace DataCluster.S3Worker.Core;

public enum DockerNodeObjectKind
{
    Container,
    Volume,
}

// Факт docker-объекта кластера, найденного по префиксу s3w-<C>- и метке s3worker=<C>.
public sealed record DockerNodeObject(
    string Host, DockerNodeObjectKind Kind, string Name,
    string? State = null, IReadOnlyDictionary<string, string>? Labels = null);

// Транспорт Docker Engine API инстансов ownS3 (arch/s3worker/01-placement.md §1–§5,
// arch/s3worker/08-operability.md §5): per-host клиент, единая сеть контура,
// volume данных, контейнер s3w-<C>-<I> без host-публикаций, health-проба :9000.
public sealed class DockerNodeGateway : IAsyncDisposable
{
    public const string ClusterLabel = "s3worker";
    public const string InstanceLabel = "s3worker.instance";
    public const int S3Port = 9000;
    public const string HealthPath = "/healthz";
    private const string OwnS3BuildHint = "../OwnS3/deploy/build-image.sh";

    private readonly S3WorkerDockerOptions _options;
    private readonly DockerEngineFactory _factory;
    private readonly IInstanceEnvComposer _envComposer;
    private readonly HttpClient _health;
    private readonly Func<string, string?> _getenv;
    private readonly bool _ownsHealthClient;
    private readonly Dictionary<string, IDockerEngine> _engines = new(StringComparer.Ordinal);
    private readonly object _enginesLock = new();

    public DockerNodeGateway(
        S3WorkerDockerOptions options,
        DockerEngineFactory factory,
        IInstanceEnvComposer envComposer,
        HttpClient? healthHttpClient = null,
        Func<string, string?>? getenv = null)
    {
        _options = options;
        _factory = factory;
        _envComposer = envComposer;
        _ownsHealthClient = healthHttpClient is null;
        _health = healthHttpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) };
        _getenv = getenv ?? Environment.GetEnvironmentVariable;
    }

    public static string DnsName(string cluster, string instance) => $"s3w-{cluster}-{instance}";

    public static string VolumeName(string cluster, string instance) => $"{DnsName(cluster, instance)}-data";

    // Эффективные опции: env S3WORKER_DOCKER__* имеет приоритет над appsettings.
    public S3WorkerDockerOptions EffectiveOptions()
    {
        var network = _getenv("S3WORKER_DOCKER__CONTOURNETWORK");
        var testKey = _getenv("S3WORKER_DOCKER__TESTLABELKEY");
        var testValue = _getenv("S3WORKER_DOCKER__TESTLABELVALUE");
        var mode = _getenv("S3WORKER_DOCKER__MODE");
        var ownS3 = _getenv("S3WORKER_DOCKER__IMAGES__OWNS3");
        return new S3WorkerDockerOptions
        {
            Mode = !string.IsNullOrWhiteSpace(mode) ? mode : _options.Mode,
            Hosts = _options.Hosts,
            Images = new S3WorkerDockerImages
            {
                OwnS3 = !string.IsNullOrWhiteSpace(ownS3) ? ownS3 : _options.Images.OwnS3,
            },
            ContourNetwork = !string.IsNullOrWhiteSpace(network) ? network : _options.ContourNetwork,
            TestLabelKey = !string.IsNullOrWhiteSpace(testKey) ? testKey : _options.TestLabelKey,
            TestLabelValue = !string.IsNullOrWhiteSpace(testValue) ? testValue : _options.TestLabelValue,
        };
    }

    // Имя единой сети контура: env/appsettings либо инспект собственного контейнера воркера.
    public async ValueTask<Result<string>> ResolveContourNetworkAsync(
        string workerInstance, CancellationToken ct)
    {
        var effective = EffectiveOptions();
        if (!string.IsNullOrWhiteSpace(effective.ContourNetwork))
            return effective.ContourNetwork;

        if (effective.Hosts.Count == 0)
            return new ApplicationException("S3Worker:Docker:Hosts is empty");

        var engine = EngineFor(effective.Hosts[0].Name);
        if (!engine.IsSuccess)
            return engine.Error!;

        var inspect = await engine.Value.InspectContainerAsync(workerInstance, ct);
        if (!inspect.IsSuccess)
            return inspect.Error!;
        var networks = inspect.Value.Networks;
        if (networks is null || networks.Length == 0 || string.IsNullOrWhiteSpace(networks[0]))
            return new ApplicationException(
                $"container {workerInstance} has no contour network; set S3WORKER_DOCKER__CONTOURNETWORK");
        return networks[0];
    }

    // Создание контейнера и volume данных инстанса (идемпотентно по имени и метке).
    public ValueTask<Result> EnsureNodeAsync(
        string cluster, string instance, NodeResources resources,
        string contourNetwork, CancellationToken ct)
        => EnsureNodeAsync(EffectiveOptions().Hosts.FirstOrDefault()?.Name ?? string.Empty,
            cluster, instance, resources, contourNetwork, ct);

    public async ValueTask<Result> EnsureNodeAsync(
        string host, string cluster, string instance, NodeResources resources,
        string contourNetwork, CancellationToken ct)
    {
        var engine = EngineFor(host);
        if (!engine.IsSuccess)
            return engine.Error!;
        if (!DomainValidation.IsValidResources(resources))
            return new ApplicationException("invalid node resources");
        if (string.IsNullOrWhiteSpace(contourNetwork))
            return new ApplicationException("contour network is empty");

        var effective = EffectiveOptions();
        var imageExists = await engine.Value.ImageExistsAsync(effective.Images.OwnS3, ct);
        if (!imageExists.IsSuccess)
            return imageExists.Error!;
        if (!imageExists.Value)
            return new ApplicationException(
                $"image {effective.Images.OwnS3} is missing on host {host}; build it with {OwnS3BuildHint}");

        var dns = DnsName(cluster, instance);
        var env = await _envComposer.ComposeAsync(cluster, instance, dns, ct);
        if (!env.IsSuccess)
            return env.Error!;

        var spec = BuildSpec(effective, cluster, instance, resources, contourNetwork, env.Value);
        // IDockerEngine.cs:46 — единственная перегрузка с меткой тома; атрибуция по канону.
        var volume = await engine.Value.EnsureVolumeAsync(
            VolumeName(cluster, instance), ClusterLabel, cluster, ct);
        if (!volume.IsSuccess)
            return volume.Error!;

        var created = await engine.Value.CreateContainerAsync(spec, dns, ct);
        if (!created.IsSuccess)
            return created.Error!;

        return await engine.Value.StartContainerAsync(dns, ct);
    }

    // Пересоздание контейнера с сохранением volume данных.
    public async ValueTask<Result> RecreateNodeAsync(
        string host, string cluster, string instance, NodeResources resources,
        string contourNetwork, CancellationToken ct)
    {
        var engine = EngineFor(host);
        if (!engine.IsSuccess)
            return engine.Error!;

        var removed = await engine.Value.RemoveContainerAsync(DnsName(cluster, instance), true, ct);
        if (!removed.IsSuccess)
            return removed.Error!;
        return await EnsureNodeAsync(host, cluster, instance, resources, contourNetwork, ct);
    }

    public ValueTask<Result> RemoveNodeAsync(
        string cluster, string instance, bool removeVolume, CancellationToken ct)
        => RemoveNodeAsync(EffectiveOptions().Hosts.FirstOrDefault()?.Name ?? string.Empty,
            cluster, instance, removeVolume, ct);

    // 404 на удаление = успех (идемпотентность).
    public async ValueTask<Result> RemoveNodeAsync(
        string host, string cluster, string instance, bool removeVolume, CancellationToken ct)
    {
        var engine = EngineFor(host);
        if (!engine.IsSuccess)
            return engine.Error!;

        var removed = await engine.Value.RemoveContainerAsync(DnsName(cluster, instance), true, ct);
        if (!removed.IsSuccess)
            return removed.Error!;
        if (!removeVolume)
            return Result.Success();
        return await engine.Value.RemoveVolumeAsync(VolumeName(cluster, instance), ct);
    }

    // Атрибутированный перечень объектов кластера на всех хостах (сироты, снос).
    public async ValueTask<Result<IReadOnlyList<DockerNodeObject>>> ListNodeObjectsAsync(
        string cluster, CancellationToken ct)
    {
        var effective = EffectiveOptions();
        var prefix = $"s3w-{cluster}-";
        var objects = new List<DockerNodeObject>();

        foreach (var host in effective.Hosts)
        {
            var engine = EngineFor(host.Name);
            if (!engine.IsSuccess)
                return engine.Error!;

            var containers = await engine.Value.ListContainersAsync(prefix, all: true, ct);
            if (!containers.IsSuccess)
                return containers.Error!;
            foreach (var container in containers.Value)
            {
                if (!container.Names.Any(n => n.TrimStart('/').StartsWith(prefix, StringComparison.Ordinal)))
                    continue;
                if (!HasClusterLabel(container.Labels, cluster))
                    continue;
                objects.Add(new DockerNodeObject(
                    host.Name, DockerNodeObjectKind.Container,
                    container.Names.First().TrimStart('/'), container.State, container.Labels));
            }

            var volumes = await engine.Value.ListVolumesAsync(prefix, ct);
            if (!volumes.IsSuccess)
                return volumes.Error!;
            foreach (var volume in volumes.Value)
            {
                if (!volume.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                var inspector = engine.Value as IDockerVolumeInspector;
                if (inspector is null)
                    continue;
                var labels = await inspector.GetVolumeLabelsAsync(volume, ct);
                if (!labels.IsSuccess)
                    return labels.Error!;
                if (!HasClusterLabel(labels.Value, cluster))
                    continue;
                objects.Add(new DockerNodeObject(
                    host.Name, DockerNodeObjectKind.Volume, volume, Labels: labels.Value));
            }
        }

        return Result<IReadOnlyList<DockerNodeObject>>.Success(objects);
    }

    // Зрячая health-проба по DNS-имени инстанса в единой сети, порт 9000.
    public async ValueTask<Result<bool>> ProbeHealthAsync(string dns, CancellationToken ct)
    {
        try
        {
            using var response = await _health.GetAsync(
                $"http://{dns}:{S3Port}{HealthPath}", HttpCompletionOption.ResponseHeadersRead, ct);
            return Result<bool>.Success(response.IsSuccessStatusCode);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Result<bool>.Success(false);
        }
    }

    public async ValueTask<Result<NodeLimits?>> InspectResourcesAsync(
        string host, string dns, CancellationToken ct)
    {
        var engine = EngineFor(host);
        if (!engine.IsSuccess)
            return engine.Error!;
        return await engine.Value.InspectContainerResourcesAsync(dns, ct);
    }

    public async ValueTask<Result<int>> BusyPortsAsync(string host, CancellationToken ct)
    {
        var engine = EngineFor(host);
        if (!engine.IsSuccess)
            return engine.Error!;
        var busy = await engine.Value.BusyPortsAsync(ct);
        return busy.IsSuccess ? Result<int>.Success(busy.Value.Count) : busy.Error!;
    }

    public Result<IDockerEngine> EngineFor(string host)
    {
        var effective = EffectiveOptions();
        var found = effective.Hosts.FirstOrDefault(h =>
            string.Equals(h.Name, host, StringComparison.Ordinal));
        if (found is null)
            return new ApplicationException($"unknown docker host: {host}");
        // Движок держит HttpClient с пулом соединений: кэш по хосту на время жизни
        // воркера, освобождение через DisposeAsync (вне тика 5 с); фабрика не
        // освобождается — её владелец во внешнем DI-контейнере.
        var cacheKey = $"{found.Name}\0{found.Endpoint}";
        lock (_enginesLock)
        {
            if (!_engines.TryGetValue(cacheKey, out var engine))
            {
                engine = _factory.Create(found.Endpoint, found.Name);
                _engines[cacheKey] = engine;
            }
            return Result<IDockerEngine>.Success(engine);
        }
    }

    public async ValueTask DisposeAsync()
    {
        IDockerEngine[] engines;
        lock (_enginesLock)
        {
            engines = [.. _engines.Values];
            _engines.Clear();
        }
        foreach (var engine in engines)
            await engine.DisposeAsync();
        if (_ownsHealthClient)
            _health.Dispose();
    }

    public static ContainerSpec BuildSpec(
        S3WorkerDockerOptions options, string cluster, string instance,
        NodeResources resources, string contourNetwork,
        IReadOnlyDictionary<string, string> env)
    {
        var dns = DnsName(cluster, instance);
        var cpu = decimal.Parse(resources.Cpu, CultureInfo.InvariantCulture);
        var memGi = ulong.Parse(resources.Mem[..^2], CultureInfo.InvariantCulture);
        var labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ClusterLabel] = cluster,
            [InstanceLabel] = instance,
        };
        if (options.TestLabelKey is { Length: > 0 } testKey)
            labels[testKey] = options.TestLabelValue;

        return new ContainerSpec(
            Image: options.Images.OwnS3, Ports: [], Hostname: dns,
            Env: env,
            VolumeName: VolumeName(cluster, instance), VolumeDest: "/data",
            Network: contourNetwork, NetworkAliases: [dns],
            CpuCores: (double)cpu, MemoryBytes: (long)(memGi * 1024UL * 1024UL * 1024UL),
            RestartPolicy: "unless-stopped",
            Labels: labels);
    }

    private static bool HasClusterLabel(IReadOnlyDictionary<string, string>? labels, string cluster)
        => labels is not null
           && labels.TryGetValue(ClusterLabel, out var value)
           && string.Equals(value, cluster, StringComparison.Ordinal);
}
