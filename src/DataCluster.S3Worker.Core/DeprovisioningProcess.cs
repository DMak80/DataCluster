using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Автомат B: X0 → X1 → X2 → X3
// (arch/s3worker/processes/b-deprovisioning.md, arch/s3worker/processes/enums.md §3).
// Порядок: маркеры REMOVING → снос атрибутированных docker-объектов и portalloc →
// физическое удаление точных префиксов домена; томбстоунов нет, повтор идемпотентен.
public sealed class DeprovisioningProcess
{
    private const string Op = "deprovision";

    private readonly SettingsRepository _repository;
    private readonly ClusterClaims _claims;
    private readonly DockerNodeGateway _gateway;
    private readonly PortAlloc _portAlloc;
    private readonly string _workerInstance;
    private readonly TimeProvider _time;

    public DeprovisioningProcess(
        SettingsRepository repository,
        ClusterClaims claims,
        DockerNodeGateway gateway,
        PortAlloc portAlloc,
        string workerInstance,
        TimeProvider? time = null)
    {
        _repository = repository;
        _claims = claims;
        _gateway = gateway;
        _portAlloc = portAlloc;
        _workerInstance = workerInstance;
        _time = time ?? TimeProvider.System;
    }

    // Точные префиксы X3: домен кластера и все координационные записи /s3worker/*/<C>.
    public static string[] DeletePrefixes(string cluster) =>
    [
        $"/s3/clusters/{cluster}/",
        ClusterClaims.WorkKey(cluster),
        ClusterClaims.ClaimKey(cluster),
        PortAlloc.Key(cluster),
        $"/s3worker/rotations/{cluster}",
        $"/s3worker/probes/{cluster}",
    ];

    public async ValueTask<Result> RunAsync(string cluster, CancellationToken ct)
    {
        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        var configKey = $"/s3/clusters/{cluster}/config";

        // X0: снапшот «до»; после успешного X3 журнал не пересоздаётся.
        var before = await _repository.ReadDomainAsync(cluster, ct);
        if (!before.IsSuccess)
            return before.Error!;
        var configItem = await _repository.ReadModRevisionAsync(configKey, ct);
        if (!configItem.IsSuccess)
            return configItem.Error!;
        if (configItem.Value is null || configItem.Value.ModRevision == 0)
            return Result.Success();

        var acquired = await _claims.AcquireAsync(cluster, _workerInstance, now, ct);
        if (!acquired.IsSuccess)
            return acquired.Error!;
        if (acquired.Value is not (LeaderDecision.Acquired or LeaderDecision.Renewed))
        {
            await JournalAsync(cluster, "waiting-claim", now, ct);
            return new ApplicationException("cluster claim is not held by this worker");
        }

        var started = await JournalAsync(cluster, "started", now, ct);
        if (!started.IsSuccess)
            return started;

        // X1: маркеры REMOVING всем инстансам до docker-мутаций.
        var removing = new List<(string Key, object? Value)>();
        foreach (var (instance, node) in before.Value.Nodes)
        {
            if (node.State != "REMOVING")
                removing.Add(($"/s3/clusters/{cluster}/nodes/{instance}/state", "REMOVING"));
        }
        if (removing.Count > 0)
        {
            var ownedBeforeMarkers = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeMarkers.IsSuccess)
                return ownedBeforeMarkers;
            var written = await _repository.WriteObjectsAsync(removing, ct);
            if (!written.IsSuccess)
                return written.Error!;
        }
        var marked = await JournalAsync(cluster, "removing-marked", now, ct);
        if (!marked.IsSuccess)
            return marked;

        // X2: сначала docker (по префиксу s3w-<C>- и метке s3worker=<C>), затем portalloc.
        var objects = await _gateway.ListNodeObjectsAsync(cluster, ct);
        if (!objects.IsSuccess)
            return objects.Error!;

        var prefix = $"s3w-{cluster}-";
        var targets = objects.Value
            .Select(obj => (
                obj.Host,
                Instance: obj.Kind == DockerNodeObjectKind.Volume && obj.Name.EndsWith("-data", StringComparison.Ordinal)
                    ? obj.Name[prefix.Length..^"-data".Length]
                    : obj.Name[prefix.Length..]))
            .Where(pair => pair.Instance.Length > 0)
            .Distinct()
            .OrderBy(pair => pair.Instance, StringComparer.Ordinal)
            .ToArray();

        foreach (var (host, instance) in targets)
        {
            // Живая сверка перед каждым сносом docker-объекта.
            var ownedBeforeRemove = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeRemove.IsSuccess)
                return ownedBeforeRemove;
            var removed = await _gateway.RemoveNodeAsync(host, cluster, instance, true, ct);
            if (!removed.IsSuccess)
                return removed.Error!;
        }

        var ownedBeforePortAllocClear = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforePortAllocClear.IsSuccess)
            return ownedBeforePortAllocClear;
        var cleared = await _portAlloc.ClearAsync(cluster, null, ct);
        if (!cleared.IsSuccess)
            return cleared.Error!;

        // X3: фаза done фиксируется до удаления и стирается вместе с /s3worker/work/<C>.
        var ownedBeforeDone = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeDone.IsSuccess)
            return ownedBeforeDone;
        var done = await JournalAsync(cluster, "done", now, ct);
        if (!done.IsSuccess)
            return done;

        var ownedBeforeDelete = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeDelete.IsSuccess)
            return ownedBeforeDelete;
        var deleted = await _repository.DeleteAsync(DeletePrefixes(cluster), ct);
        if (!deleted.IsSuccess)
            return deleted.Error!;

        var after = await _repository.ReadDomainAsync(cluster, ct); // снапшот «после»
        if (!after.IsSuccess)
            return after.Error!;

        return await _claims.ReleaseAsync(cluster, _workerInstance, CancellationToken.None);
    }

    private ValueTask<Result> JournalAsync(string cluster, string phase, long now, CancellationToken ct)
        => _claims.WriteJournalAsync(cluster, Op, phase, _workerInstance, now, ct: ct);

    // Живая сверка владения перед критической мутацией (b-deprovisioning.md,
    // 08-operability.md §2): потеря клэйма прерывает тик без записи и удаления.
    private async ValueTask<Result> EnsureOwnedAsync(string cluster, CancellationToken ct)
    {
        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        var owned = await _claims.VerifyAsync(cluster, _workerInstance, now, ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        return owned.Value
            ? Result.Success()
            : new ApplicationException("cluster claim lost during mutation");
    }
}
