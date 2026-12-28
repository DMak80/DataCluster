using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.Workers;

/// <summary>Имплементер воркера типа <c>s3worker</c>
/// (arch/etcdnode/11-workers.md §2/§3/§5, processes/i-worker-reconcile.md §2–§5):
/// решение по свежему docker-факту атрибутированных контейнеров СВОЕЙ сети
/// контура и координационным отметкам, замена по дрифту
/// спецификации, единственное списание бюджета на входе StartOneAsync/StopOneAsync,
/// атрибутированная чистка томов и отметки удалённого экземпляра. Логи без секретов.</summary>
public sealed class S3WorkerImplementer : WorkerImplementerBase
{
    private const string ImagePrefix = S3WorkerSpecBuilder.ImageRepository + ":";

    private readonly IEtcdGateway _gateway;
    private readonly string[] _endpoints;
    private readonly IDockerEngine _docker;
    private readonly IDockerVolumeInspector _volumeInspector;
    private readonly IDockerImageInspector _imageInspector;
    private readonly WorkerReconcileBudget _budget;
    private readonly WorkerCoordinationStore _store;
    private readonly ILogger<S3WorkerImplementer> _logger;
    private readonly string _image;
    private readonly string _imageTag;
    private readonly Func<string, bool>? _nameExists;
    private readonly Func<string>? _network;
    private readonly Func<ushort?>? _installationId;

    public S3WorkerImplementer(
        IEtcdGateway gateway, string[] endpoints, IDockerEngine docker,
        IDockerVolumeInspector volumeInspector, IDockerImageInspector imageInspector,
        WorkerReconcileBudget budget, WorkerCoordinationStore store,
        Func<(int ActiveSec, int UnreachableSec)> liveness, TimeProvider time,
        ILogger<S3WorkerImplementer> logger, string image,
        Func<string, bool>? nameExists = null,
        Func<string>? network = null,
        Func<ushort?>? installationId = null)
        : base(store, endpoints[0], liveness, time)
    {
        if (string.IsNullOrEmpty(image)
            || !image.StartsWith(ImagePrefix, StringComparison.Ordinal)
            || !string.Equals(S3WorkerSpecBuilder.ResolveImage(image[ImagePrefix.Length..]), image, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("DC_IMAGE_TAG is required");
        }

        _gateway = gateway;
        _endpoints = endpoints;
        _docker = docker;
        _volumeInspector = volumeInspector;
        _imageInspector = imageInspector;
        _budget = budget;
        _store = store;
        _logger = logger;
        _image = image;
        _imageTag = image[ImagePrefix.Length..];
        _nameExists = nameExists;
        _network = network;
        _installationId = installationId;
    }

    public override string Type => "s3worker";

    public override async Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct)
    {
        var countRead = await TryReadAsync(WorkerCountKeys.CountKey(Type), ct);
        var desired = 0;
        var knownDesired = countRead.Ok
                           && countRead.Value is not null
                           && WorkerCountKeys.TryParseCount(countRead.Value.Value, out desired);

        var listed = await _docker.ListContainersAsync("", all: true, ct);
        if (!listed.IsSuccess)
            return Result<WorkerReconcileDecision>.Failed(listed.Error!);
        var attributed = await OwnAttributedAsync(listed.Value, ct);
        var actual = attributed.Length;

        if (!knownDesired)
        {
            if (!countRead.Ok)
                _logger.LogWarning("worker reconcile desired unavailable: type={Type}", Type);
            return Result<WorkerReconcileDecision>.Success(
                new WorkerReconcileDecision(0, actual, WorkerReconcileState.DesiredUnknown));
        }

        if (actual < desired)
            return Result<WorkerReconcileDecision>.Success(
                new WorkerReconcileDecision(desired, actual, WorkerReconcileState.StartOne));
        if (actual > desired)
            return Result<WorkerReconcileDecision>.Success(
                new WorkerReconcileDecision(desired, actual, WorkerReconcileState.StopOne));
        if (attributed.Length == 0)
            return Result<WorkerReconcileDecision>.Success(
                new WorkerReconcileDecision(desired, actual, WorkerReconcileState.InSync));

        var material = await TryReadMaterialAsync(ct);
        if (!material.Ok)
            return Result<WorkerReconcileDecision>.Success(
                new WorkerReconcileDecision(desired, actual, WorkerReconcileState.StartOne));

        var imageIdRead = await _imageInspector.GetImageIdAsync(_image, ct);
        var imageId = imageIdRead.IsSuccess ? imageIdRead.Value : null;
        foreach (var container in attributed)
        {
            var drift = await HasSpecDriftAsync(container, material.Network, material.Env, imageId, ct);
            if (drift is null)
                return Result<WorkerReconcileDecision>.Failed(new ApplicationException("docker inspect unavailable"));
            if (drift.Value)
                return Result<WorkerReconcileDecision>.Success(
                    new WorkerReconcileDecision(desired, actual, WorkerReconcileState.StartOne));
        }

        return Result<WorkerReconcileDecision>.Success(
            new WorkerReconcileDecision(desired, actual, WorkerReconcileState.InSync));
    }

    public override async Task<Result> StartOneAsync(CancellationToken ct)
    {
        // Единственное списание бюджета на тип за тик: процесс I только проверяет
        // IsConsumed, не вызывая TryConsume повторно (I §3).
        if (!_budget.TryConsume(Type))
            return Result.Success();

        var listed = await _docker.ListContainersAsync("", all: true, ct);
        if (!listed.IsSuccess)
            return Result.Failed(listed.Error!);
        var existingNames = listed.Value.Select(ContainerName).ToHashSet(StringComparer.Ordinal);
        var attributed = await OwnAttributedAsync(listed.Value, ct);

        var material = await TryReadMaterialAsync(ct);
        if (!material.Ok)
        {
            _logger.LogWarning("worker reconcile start failed: type={Type}, reason={Reason}",
                Type, "spec material unavailable");
            return Result.Failed(new ApplicationException("s3worker spec material unavailable"));
        }

        // Источник имени per-install бакета — EtcdNode: «ключа нет» записывает
        // etcd_<installationId> до создания контейнера (arch/etcdnode/11-workers.md §5).
        var bucket = await EnsureBucketSettingAsync(ct);
        if (!bucket.IsSuccess)
        {
            _logger.LogWarning("worker reconcile start failed: type={Type}, reason={Reason}",
                Type, "bucket setting unavailable");
            return Result.Failed(bucket.Error!);
        }

        var countRead = await TryReadAsync(WorkerCountKeys.CountKey(Type), ct);
        var desired = 0;
        var knownDesired = countRead.Ok
                           && countRead.Value is not null
                           && WorkerCountKeys.TryParseCount(countRead.Value.Value, out desired);
        if (knownDesired && attributed.Length == desired)
        {
            var imageIdRead = await _imageInspector.GetImageIdAsync(_image, ct);
            var imageId = imageIdRead.IsSuccess ? imageIdRead.Value : null;
            var replaced = false;
            foreach (var candidate in attributed)
            {
                var drift = await HasSpecDriftAsync(candidate, material.Network, material.Env, imageId, ct);
                if (drift is null)
                    return Result.Failed(new ApplicationException("docker inspect unavailable"));
                if (!drift.Value)
                    continue;
                // Замена по дрифту в рамках уже списанного действия: внутренний
                // StopAttributedCoreAsync НЕ списывает бюджет повторно.
                var stopped = await StopAttributedCoreAsync(candidate, ct);
                if (!stopped.IsSuccess)
                    return stopped;
                replaced = true;
                break;
            }

            // Дрифт устранён между решением и действием (или материала не хватало
            // при IN_SYNC): лишний контейнер создавать нельзя (I §2/§3).
            if (!replaced)
                return Result.Success();
        }

        try
        {
            var spec = S3WorkerSpecBuilder.Build(
                _imageTag,
                material.Network,
                material.Env[S3WorkerSpecBuilder.AccessKeyEnv],
                material.Env[S3WorkerSpecBuilder.SecretKeyEnv],
                material.Env[S3WorkerSpecBuilder.ClientCertEnv],
                material.Env[S3WorkerSpecBuilder.ClientKeyEnv],
                material.Env[S3WorkerSpecBuilder.ClientCaPemEnv],
                material.Env[S3WorkerSpecBuilder.EtcdNodesEnv],
                name => existingNames.Contains(name) || _nameExists?.Invoke(name) == true);
            var containerSpec = new ContainerSpec(
                spec.Image, Ports: [], spec.Hostname, spec.Env,
                Binds: spec.Binds, Network: spec.Network,
                NetworkAliases: [spec.Hostname], RestartPolicy: spec.RestartPolicy,
                Labels: spec.Labels);
            var created = await _docker.CreateContainerAsync(containerSpec, spec.Name, ct);
            if (!created.IsSuccess)
                return Result.Failed(created.Error!);
            var started = await _docker.StartContainerAsync(spec.Name, ct);
            if (!started.IsSuccess)
                return Result.Failed(started.Error!);
            _logger.LogInformation("worker reconcile start: type={Type}, name={Name}, reason={Reason}",
                Type, spec.Name, "create");
            return Result.Success();
        }
        catch (Exception e)
        {
            _logger.LogWarning("worker reconcile start failed: type={Type}, reason={Reason}",
                Type, "spec build failed");
            return Result.Failed(e);
        }
    }

    public override async Task<Result> StopOneAsync(CancellationToken ct)
    {
        if (!_budget.TryConsume(Type))
            return Result.Success();

        var listed = await _docker.ListContainersAsync("", all: true, ct);
        if (!listed.IsSuccess)
            return Result.Failed(listed.Error!);
        var target = (await OwnAttributedAsync(listed.Value, ct)).FirstOrDefault();
        if (target is null)
            return await DeleteOrphanHeartbeatAsync(ct);

        return await StopAttributedCoreAsync(target, ct);
    }

    /// <summary>При внешнем удалении контейнера путь StopAttributedCoreAsync не
    /// вызывается: удаляем одну осиротевшую отметку по свежему docker-факту
    /// (I §2/§4, 11-workers.md §2), не затрагивая отметки живых экземпляров.</summary>
    private async Task<Result> DeleteOrphanHeartbeatAsync(CancellationToken ct)
    {
        var heartbeats = await _store.ReadHeartbeatsAsync(Type, _endpoints[0], ct);
        if (!heartbeats.IsSuccess)
            return Result.Failed(heartbeats.Error!);

        var orphan = heartbeats.Value.Keys
            .OrderBy(k => k, StringComparer.Ordinal)
            .FirstOrDefault();
        if (orphan is null)
            return Result.Success();

        var dropped = await _store.DeleteHeartbeatAsync(Type, orphan, _endpoints[0], ct);
        if (dropped.IsSuccess)
            _logger.LogInformation("worker reconcile stop: type={Type}, name={Name}, reason={Reason}",
                Type, orphan, "orphan heartbeat");
        return dropped;
    }

    /// <summary>Останов, удаление и атрибутированная чистка одного контейнера без
    /// списания бюджета — используется StopOneAsync и заменой по дрифту (I §2/§4).</summary>
    private async Task<Result> StopAttributedCoreAsync(DockerContainer container, CancellationToken ct)
    {
        var name = ContainerName(container);
        var instance = container.Labels is not null
                       && container.Labels.TryGetValue(WorkerAttribution.InstanceKey, out var labelInstance)
            ? labelInstance
            : name;

        // Инспект снимается ДО удаления: иначе теряем список volume-монтов.
        var inspect = await _docker.InspectContainerAsync(container.Id, ct);
        if (!inspect.IsSuccess)
            return Result.Failed(inspect.Error!);
        var stop = await _docker.StopContainerAsync(name, 10, ct);
        if (!stop.IsSuccess)
            return Result.Failed(stop.Error!);
        var remove = await _docker.RemoveContainerAsync(name, force: true, ct);
        if (!remove.IsSuccess)
            return Result.Failed(remove.Error!);

        // Частичный отказ чистки не прерывает обход томов и не отменяет удаление
        // отметки: контейнер уже удалён, повтора StopOneAsync на следующем тике не будет.
        Exception? firstError = null;
        foreach (var volume in inspect.Value.VolumeMounts ?? [])
        {
            var labels = await _volumeInspector.GetVolumeLabelsAsync(volume, ct);
            if (!labels.IsSuccess)
            {
                firstError ??= labels.Error!;
                continue;
            }
            if (!WorkerAttribution.IsAttributed(labels.Value, Type, instance))
                continue;
            var deleted = await _docker.DeleteVolumeAsync(volume, ct);
            if (!deleted.IsSuccess)
                firstError ??= deleted.Error!;
        }

        var dropped = await _store.DeleteHeartbeatAsync(Type, instance, _endpoints[0], ct);
        if (!dropped.IsSuccess)
            firstError ??= dropped.Error!;
        if (firstError is not null)
            _logger.LogWarning("worker reconcile cleanup failed: type={Type}, name={Name}, reason={Reason}",
                Type, name, "volume or heartbeat cleanup");
        else
            _logger.LogInformation("worker reconcile stop: type={Type}, name={Name}", Type, name);
        return firstError is null ? Result.Success() : Result.Failed(firstError);
    }

    private async Task<bool?> HasSpecDriftAsync(
        DockerContainer container,
        string network,
        IReadOnlyDictionary<string, string> expectedEnv,
        string? imageId,
        CancellationToken ct)
    {
        var inspect = await _docker.InspectContainerAsync(container.Id, ct);
        if (!inspect.IsSuccess)
            return null;

        var value = inspect.Value;
        var actualEnv = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in value.Env)
        {
            var separator = line.IndexOf('=');
            if (separator > 0)
                actualEnv[line[..separator]] = line[(separator + 1)..];
        }

        foreach (var (key, expected) in expectedEnv)
        {
            if (!actualEnv.TryGetValue(key, out var actual)
                || !string.Equals(actual, expected, StringComparison.Ordinal))
                return true;
        }

        if (!string.Equals(value.Hostname, ContainerName(container), StringComparison.Ordinal))
            return true;
        if (!value.Aliases.Contains(ContainerName(container), StringComparer.Ordinal))
            return true;
        if (value.Networks is null || !value.Networks.Contains(network, StringComparer.Ordinal))
            return true;
        if (value.Ports.Any(p => p.HostPort > 0))
            return true;
        if (imageId is not null && !string.Equals(value.ImageId, imageId, StringComparison.Ordinal))
            return true;

        return false;
    }

    private async Task<(bool Ok, Kv? Value)> TryReadAsync(string key, CancellationToken ct)
    {
        foreach (var endpoint in _endpoints)
        {
            var got = await _gateway.GetAsync(endpoint, key, ct);
            if (got.IsSuccess)
                return (true, got.Value);
        }

        return (false, null);
    }

    private async Task<(bool Ok, string Network, Dictionary<string, string> Env)> TryReadMaterialAsync(
        CancellationToken ct)
    {
        var empty = (false, "", new Dictionary<string, string>(StringComparer.Ordinal));
        var networkRead = await TryReadAsync(SettingsKeys.DockerNetwork, ct);
        var clientRead = await TryReadAsync(EtcdDomainKeys.S3WorkerClientCertKey, ct);
        var serverRead = await TryReadAsync(EtcdDomainKeys.CertKey, ct);
        var accessRead = await TryReadAsync(SettingsKeys.S3WorkerEtcdBackupAccessKey, ct);
        var secretRead = await TryReadAsync(SettingsKeys.S3WorkerEtcdBackupSecretKey, ct);
        var nodesRead = await WorkerEtcdNodeUrls.ReadAsync(_gateway, _endpoints, ct);
        if (!networkRead.Ok || !clientRead.Ok || !serverRead.Ok || !accessRead.Ok
            || !secretRead.Ok || !nodesRead.IsSuccess)
            return empty;

        var network = networkRead.Value?.Value ?? "";
        var client = clientRead.Value?.Value is { } clientRaw ? ApiTlsJson.ParseClient(clientRaw) : null;
        var server = serverRead.Value?.Value is { } serverRaw ? ApiTlsJson.ParseServer(serverRaw) : null;
        var accessKey = accessRead.Value?.Value ?? "";
        var secretKey = secretRead.Value?.Value ?? "";
        var etcdNodes = WorkerEtcdNodeUrls.Join(nodesRead.Value);
        if (string.IsNullOrWhiteSpace(network)
            || client is null || string.IsNullOrEmpty(client.CertPem) || string.IsNullOrEmpty(client.KeyPem)
            || server is null || string.IsNullOrEmpty(server.ClientCaPem)
            || string.IsNullOrEmpty(accessKey) || string.IsNullOrEmpty(secretKey))
            return empty;

        // Env-ключ S3W_ETCD_BACKUP_SECRETKEY передаётся только в контейнер, в логи не попадает.
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [S3WorkerSpecBuilder.ClientCertEnv] = client.CertPem,
            [S3WorkerSpecBuilder.ClientKeyEnv] = client.KeyPem,
            [S3WorkerSpecBuilder.ClientCaPemEnv] = server.ClientCaPem,
            [S3WorkerSpecBuilder.AccessKeyEnv] = accessKey,
            [S3WorkerSpecBuilder.SecretKeyEnv] = secretKey,
            [S3WorkerSpecBuilder.EtcdNodesEnv] = etcdNodes,
        };
        return (true, network, env);
    }

    private async Task<Result> EnsureBucketSettingAsync(CancellationToken ct)
    {
        if (_installationId?.Invoke() is not { } installationId)
            return Result.Failed(new ApplicationException(
                "installationId is required for /settings/s3worker/bucket"));

        var value = "etcd-" + installationId.ToString("x4", System.Globalization.CultureInfo.InvariantCulture);
        var txn = TxnRequest.Of(
            [TxnCompare.NotExists(SettingsKeys.S3WorkerBucket)],
            [new TxnOp.Put(SettingsKeys.S3WorkerBucket, value, null)]);
        Exception? last = null;
        foreach (var endpoint in _endpoints)
        {
            var written = await _gateway.TxnAsync(endpoint, txn, ct);
            // Проигранная гонка NotExists означает, что ключ уже прописан другим агентом.
            if (written.IsSuccess)
                return Result.Success();
            last = written.Error;
        }

        return Result.Failed(new ApplicationException("failed to write /settings/s3worker/bucket", last));
    }

    private static string ContainerName(DockerContainer container)
        => container.Names.FirstOrDefault()?.TrimStart('/') ?? container.Id;

    /// <summary>Атрибутированные контейнеры типа только в сети своего контура
    /// (11-workers.md §3, i-worker-reconcile.md §2): чужие сети не учитываются
    /// и не удаляются.</summary>
    private async Task<DockerContainer[]> OwnAttributedAsync(
        IReadOnlyList<DockerContainer> listed, CancellationToken ct)
    {
        var network = _network?.Invoke();
        var result = new List<DockerContainer>();
        foreach (var container in listed)
        {
            if (!WorkerAttribution.IsAttributed(container.Labels, Type))
                continue;
            if (!string.IsNullOrWhiteSpace(network))
            {
                var inspect = await _docker.InspectContainerAsync(container.Id, ct);
                if (!inspect.IsSuccess
                    || inspect.Value.Networks?.Contains(network, StringComparer.Ordinal) != true)
                    continue;
            }
            result.Add(container);
        }

        return result.OrderBy(ContainerName, StringComparer.Ordinal).ToArray();
    }
}
