using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Автомат A: P0 → P1 → P2 → P2.5 → P3 → P4 → P5
// (arch/s3worker/processes/a-provisioning.md, arch/s3worker/processes/enums.md §3).
// Все чтения и записи домена — только через канал 3 (/api/s3worker/*);
// journal-before-manipulations, RMW config по mod_revision, явный отзыв клэйма в P5.
public sealed class ProvisioningProcess
{
    public const string SpecialAccessKeyEnv = "S3W_ETCD_BACKUP_ACCESSKEY";
    public const string SpecialSecretKeyEnv = "S3W_ETCD_BACKUP_SECRETKEY";
    private const string Op = "provision";

    private readonly SettingsRepository _repository;
    private readonly ClusterClaims _claims;
    private readonly DockerNodeGateway _gateway;
    private readonly PlacementResolver _placement;
    private readonly PortAlloc _portAlloc;
    private readonly IClusterSecretsProvider _secretsProvider;
    private readonly IBucketProvisioner _bucketProvisioner;
    private readonly IMeshGovernor _meshGovernor;
    private readonly S3WorkerThresholds _thresholds;
    private readonly string _workerInstance;
    private readonly Func<string, string?> _getenv;
    private readonly TimeProvider _time;
    private readonly Func<CancellationToken, ValueTask> _delay;

    public ProvisioningProcess(
        SettingsRepository repository,
        ClusterClaims claims,
        DockerNodeGateway gateway,
        PlacementResolver placement,
        PortAlloc portAlloc,
        IClusterSecretsProvider secretsProvider,
        IBucketProvisioner bucketProvisioner,
        IMeshGovernor meshGovernor,
        S3WorkerThresholds thresholds,
        string workerInstance,
        Func<string, string?>? getenv = null,
        TimeProvider? time = null,
        Func<CancellationToken, ValueTask>? delay = null)
    {
        _repository = repository;
        _claims = claims;
        _gateway = gateway;
        _placement = placement;
        _portAlloc = portAlloc;
        _secretsProvider = secretsProvider;
        _bucketProvisioner = bucketProvisioner;
        _meshGovernor = meshGovernor;
        _thresholds = thresholds;
        _workerInstance = workerInstance;
        _getenv = getenv ?? Environment.GetEnvironmentVariable;
        _time = time ?? TimeProvider.System;
        _delay = delay ?? (ct => new ValueTask(Task.Delay(250, ct)));
    }

    public async ValueTask<Result> RunAsync(string cluster, CancellationToken ct)
    {
        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        var configKey = $"/s3/clusters/{cluster}/config";

        // P0: клэйм <C>, journal started, снапшот «до», перечитка config.
        var acquired = await _claims.AcquireAsync(cluster, _workerInstance, now, ct);
        if (!acquired.IsSuccess)
            return acquired.Error!;
        if (acquired.Value is not (LeaderDecision.Acquired or LeaderDecision.Renewed))
        {
            await JournalAsync(cluster, "waiting-claim", now, ct);
            return new ApplicationException("cluster claim is not held by this worker");
        }

        // Возобновление по journal-фазе: waiting-nodes фиксирует начало бюджета
        // ожидания (updated_unix) и не затирается повторными проходами P0–P2 до P2.5.
        var waitingSince = await WaitingNodesSinceAsync(cluster, ct);
        var waitingNodes = waitingSince.HasValue;

        var started = await JournalAsync(cluster, "started", now, ct, waitingNodes);
        if (!started.IsSuccess)
            return started;

        var before = await _repository.ReadDomainAsync(cluster, ct);
        if (!before.IsSuccess)
            return before.Error!;

        var configItem = await _repository.ReadModRevisionAsync(configKey, ct);
        if (!configItem.IsSuccess)
            return configItem.Error!;
        if (configItem.Value is null || configItem.Value.ModRevision == 0)
            return await RejectAsync(cluster, "rejected", now, "config is absent", ct);

        var config = DomainValidation.TryParseConfig(DomainJson.Decode(configItem.Value.ValueB64));
        if (!config.IsSuccess)
            return await RejectAsync(cluster, "rejected", now, config.Error!.Message, ct);
        if (config.Value.State == ClusterConfig.StateToRemove)
        {
            // TO_REMOVE посреди provisioning — безопасная остановка, клэйм жив, управление B.
            return await JournalAsync(cluster, "aborted-state-changed", now, ct);
        }

        // P1: план размещения, portalloc под глобальным клэймом, гвард спец-пары.
        var domain = before.Value;
        var instances = domain.Nodes.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (instances.Length != config.Value.Nodes)
            return await RejectAsync(cluster, "rejected", now, "config nodes count does not match domain", ct);

        if (config.Value.EtcdBackup == true && !HasSpecialPair())
            return await RejectAsync(cluster, "invalid-secrets", now, "etcd-backup special pair is incomplete", ct);

        var placedWrites = new List<(string Key, object? Value)>();
        var placedOn = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var instance in instances)
        {
            var node = domain.Nodes[instance];
            if (node.PlacementError is not null || node.ResourcesError is not null || node.StateError is not null)
                return await RejectAsync(cluster, "rejected", now, "invalid domain node value", ct);
            if (node.Placement is null || !DomainValidation.IsValidPlacement(node.Placement)
                || !DomainValidation.IsValidResources(node.Resources))
                return await RejectAsync(cluster, "rejected", now, "invalid node placement or resources", ct);
            if (string.IsNullOrWhiteSpace(node.PlacedOn))
            {
                var host = await _placement.ResolveAsync(node.Placement, ct);
                if (!host.IsSuccess)
                    return await RejectAsync(cluster, "waiting-placement", now, host.Error!.Message, ct);
                placedWrites.Add(($"/s3/clusters/{cluster}/nodes/{instance}/placed_on", host.Value));
                placedOn[instance] = host.Value;
            }
            else
            {
                placedOn[instance] = node.PlacedOn;
            }
        }
        if (placedWrites.Count > 0)
        {
            var ownedBeforePlacement = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforePlacement.IsSuccess)
                return ownedBeforePlacement;
            var written = await _repository.WriteObjectsAsync(placedWrites, ct);
            if (!written.IsSuccess)
                return written.Error!;
        }

        var ownedBeforePortAlloc = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforePortAlloc.IsSuccess)
            return ownedBeforePortAlloc;
        var alloc = await _portAlloc.EnsureAsync(cluster, instances, now, ct);
        if (!alloc.IsSuccess)
            return await WaitAsync(cluster, "waiting-portalloc-lock", now, alloc.Error!.Message, ct);

        var planned = await JournalAsync(cluster, "planned", now, ct, waitingNodes);
        if (!planned.IsSuccess)
            return planned;

        // P2: шов секретов (в этапе 9 — Success(null) + secrets-deferred), затем docker.
        var contourNetwork = await _gateway.ResolveContourNetworkAsync(_workerInstance, ct);
        if (!contourNetwork.IsSuccess)
            return contourNetwork.Error!;

        var secrets = await EnsureSecretsAsync(cluster, waitingSince, ct);
        if (!secrets.IsSuccess)
            return await RejectAsync(cluster, "ensure-secrets", now, secrets.Error!.Message, ct);

        var existing = await _gateway.ListNodeObjectsAsync(cluster, ct);
        if (!existing.IsSuccess)
            return existing.Error!;
        var existingContainers = existing.Value
            .Where(obj => obj.Kind == DockerNodeObjectKind.Container)
            .Select(obj => obj.Name)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var instance in instances)
        {
            var node = domain.Nodes[instance];
            var dns = DockerNodeGateway.DnsName(cluster, instance);
            if (existingContainers.Contains(dns))
            {
                // Re-run: сверка docker-факта, повторного создания контейнера нет.
                var ready = await JournalAsync(cluster, $"node-{instance}-ready", now, ct, waitingNodes);
                if (!ready.IsSuccess)
                    return ready;
                continue;
            }

            // Живая сверка клэйма перед state-маркером и docker-мутацией
            // (arch/s3worker/processes/a-provisioning.md:106-108).
            var ownedBeforeDocker = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeDocker.IsSuccess)
                return ownedBeforeDocker;

            var stateWritten = await _repository.WriteObjectsAsync(
                [($"/s3/clusters/{cluster}/nodes/{instance}/state", "PROVISIONING")], ct);
            if (!stateWritten.IsSuccess)
                return stateWritten.Error!;

            var beforeDocker = await JournalAsync(cluster, $"node-{instance}-provisioning", now, ct, waitingNodes);
            if (!beforeDocker.IsSuccess)
                return beforeDocker;

            var ensured = await _gateway.EnsureNodeAsync(
                placedOn[instance], cluster, instance, node.Resources!, contourNetwork.Value, ct);
            if (!ensured.IsSuccess)
                return await RejectAsync(cluster, $"node-{instance}-failed", now, ensured.Error!.Message, ct);

            var afterDocker = await JournalAsync(cluster, $"node-{instance}-ready", now, ct, waitingNodes);
            if (!afterDocker.IsSuccess)
                return afterDocker;
        }

        // P2.5: ожидание health по DNS:9000 в бюджете NodeBootSec (без блокировки тика).
        var dnsNames = instances.Select(i => DockerNodeGateway.DnsName(cluster, i)).ToArray();
        var healthy = await AllHealthyAsync(dnsNames, ct);
        if (!healthy.IsSuccess)
            return healthy.Error!;
        if (!healthy.Value)
        {
            var since = waitingSince ?? now;
            if (now - since >= _thresholds.NodeBootSec)
            {
                return await WaitAsync(
                    cluster, "waiting-nodes", since,
                    $"node boot budget {_thresholds.NodeBootSec}s exceeded", ct);
            }
            for (var attempt = 0; attempt < 2 && !healthy.Value; attempt++)
            {
                await _delay(ct);
                healthy = await AllHealthyAsync(dnsNames, ct);
                if (!healthy.IsSuccess)
                    return healthy.Error!;
            }
            if (!healthy.Value)
                return await WaitAsync(cluster, "waiting-nodes", since, null, ct);
        }

        // P3: бакеты и etcd-слепок через шов (no-op в этапе 9).
        var deferredSecrets = secrets.Value ?? new ClusterSecrets("", "", []);
        foreach (var dns in dnsNames)
        {
            var buckets = await _bucketProvisioner.EnsureAsync(
                cluster, dns, deferredSecrets, config.Value.EtcdBackup == true, ct);
            if (!buckets.IsSuccess)
                return await RejectAsync(cluster, "buckets-failed", now, buckets.Error!.Message, ct);
        }

        // P4: доводка mesh через шов; отказ P4 не отменяет P5.
        var mesh = await _meshGovernor.ConvergeAsync(cluster, ct);
        if (!mesh.IsSuccess)
            await WaitAsync(cluster, "waiting-mesh", now, mesh.Error!.Message, ct);

        // P5: endpoints ⟺ ≥1 инстанс, RMW config без поля state, done, отзыв клэйма.
        var ownedBeforeEndpoints = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeEndpoints.IsSuccess)
            return ownedBeforeEndpoints;
        var latest = await _repository.ReadModRevisionAsync(configKey, ct);
        if (!latest.IsSuccess)
            return latest.Error!;
        if (latest.Value is null || latest.Value.ModRevision != configItem.Value.ModRevision)
            return await RejectAsync(cluster, "waiting-rmw-config", now, "config mod_revision changed", ct);

        if (dnsNames.Length > 0)
        {
            var endpoints = string.Join(",", dnsNames.Select(dns => $"{dns}:{DockerNodeGateway.S3Port}"));
            var ownedBeforeWrite = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeWrite.IsSuccess)
                return ownedBeforeWrite;
            var written = await _repository.WriteObjectsAsync(
                [($"/s3/clusters/{cluster}/endpoints", endpoints)], ct);
            if (!written.IsSuccess)
                return written.Error!;
        }

        var ownedBeforeConfig = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeConfig.IsSuccess)
            return ownedBeforeConfig;
        var activeConfig = new ClusterConfig(
            config.Value.Platform, config.Value.Nodes, config.Value.CreatedUnix,
            config.Value.EtcdBackup, null);
        var rmw = await _repository.WriteObjectsAsync([(configKey, activeConfig)], ct);
        if (!rmw.IsSuccess)
            return rmw.Error!;

        var after = await _repository.ReadDomainAsync(cluster, ct); // снапшот «после»
        if (!after.IsSuccess)
            return after.Error!;

        var done = await JournalAsync(cluster, "done", now, ct);
        if (!done.IsSuccess)
            return done;

        return await _claims.ReleaseAsync(cluster, _workerInstance, CancellationToken.None);
    }

    private bool HasSpecialPair()
        => !string.IsNullOrWhiteSpace(_getenv(SpecialAccessKeyEnv))
           && !string.IsNullOrWhiteSpace(_getenv(SpecialSecretKeyEnv));

    // Живая сверка владения перед критической мутацией: потеря клэйма
    // (истечение TTL 15 с или чужой takeover) прерывает тик без записи в домен.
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

    // Диагностика шва в finally не может оставить фазу waiting-nodes
    // перезаписанной и сбросить first_seen бюджета NodeBootSec (N2).
    private async ValueTask<Result<ClusterSecrets?>> EnsureSecretsAsync(
        string cluster, long? waitingSince, CancellationToken ct)
    {
        try
        {
            return await _secretsProvider.EnsureAsync(cluster, ct);
        }
        finally
        {
            if (waitingSince.HasValue)
                await _claims.WriteJournalAsync(
                    cluster, Op, "waiting-nodes", _workerInstance, waitingSince.Value, ct: ct);
        }
    }

    private async ValueTask<Result<bool>> AllHealthyAsync(string[] dnsNames, CancellationToken ct)
    {
        foreach (var dns in dnsNames)
        {
            var probe = await _gateway.ProbeHealthAsync(dns, ct);
            if (!probe.IsSuccess)
                return probe.Error!;
            if (!probe.Value)
                return Result<bool>.Success(false);
        }
        return Result<bool>.Success(true);
    }

    private ValueTask<Result> JournalAsync(
        string cluster, string phase, long now, CancellationToken ct, bool waitingNodes = false)
    {
        if (waitingNodes && (phase == "started" || phase == "planned" || phase.StartsWith("node-", StringComparison.Ordinal)))
            return ValueTask.FromResult(Result.Success());
        return _claims.WriteJournalAsync(cluster, Op, phase, _workerInstance, now, ct: ct);
    }

    private async ValueTask<long?> WaitingNodesSinceAsync(string cluster, CancellationToken ct)
    {
        var item = await _repository.ReadModRevisionAsync(ClusterClaims.WorkKey(cluster), ct);
        if (!item.IsSuccess || item.Value is null)
            return null;
        try
        {
            var parsed = DomainValidation.TryParseWorkJournal(DomainJson.Decode(item.Value.ValueB64));
            return parsed.IsSuccess
                   && parsed.Value.Op == Op
                   && parsed.Value.Phase == "waiting-nodes"
                 ? parsed.Value.UpdatedUnix
                 : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async ValueTask<Result> WaitAsync(
        string cluster, string phase, long now, string? lastError, CancellationToken ct)
    {
        var journal = await _claims.WriteJournalAsync(
            cluster, Op, phase, _workerInstance, now, lastError, ct: ct);
        return journal.IsSuccess ? Result.Success() : journal.Error!;
    }

    private async ValueTask<Result> RejectAsync(
        string cluster, string phase, long now, string error, CancellationToken ct)
    {
        await _claims.WriteJournalAsync(
            cluster, Op, phase, _workerInstance, now, error, ct: ct);
        return new ApplicationException(error);
    }
}
