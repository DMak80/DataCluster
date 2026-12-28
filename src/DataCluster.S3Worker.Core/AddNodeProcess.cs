using System.Diagnostics;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// D0–D7: подъём одного инстанса в Active-ветке кластера по заявке
// (arch/s3worker/processes/d-add-node.md, processes/enums.md §2,
// arch/s3worker/03-node-scaling.md §1).
// Все чтения/записи/удаления домена — только через канал 3 (SettingsRepository);
// живая сверка клэйма <C> перед каждой мутацией, journal op=add-node,
// явный отзыв клэйма в D7. Диагностика не содержит секретов и PEM.
public sealed class AddNodeProcess
{
    private const string Op = "add-node";
    private const string StateNotInitialized = "NOT_INITIALIZED";
    private const string StateProvisioning = "PROVISIONING";
    private const string StateToRemove = "TO_REMOVE";
    private const string StateRunning = "RUNNING";

    private readonly SettingsRepository _repository;
    private readonly ClusterClaims _claims;
    private readonly DockerNodeGateway _gateway;
    private readonly PlacementResolver _placement;
    private readonly PortAlloc _portAlloc;
    private readonly PkiStore _pki;
    private readonly IClusterSecretsProvider _secrets;
    private readonly IBucketProvisioner _buckets;
    private readonly S3WorkerThresholds _thresholds;
    private readonly string _workerInstance;
    private readonly TimeProvider _time;
    private readonly Func<CancellationToken, ValueTask> _delay;

    public AddNodeProcess(
        SettingsRepository repository,
        ClusterClaims claims,
        DockerNodeGateway gateway,
        PlacementResolver placement,
        PortAlloc portAlloc,
        PkiStore pki,
        IClusterSecretsProvider secrets,
        // Env инстанса компонуется один раз внутри DockerNodeGateway.EnsureNodeAsync
        // через её IInstanceEnvComposer; повторный вызов здесь не нужен.
        IInstanceEnvComposer envComposer,
        IBucketProvisioner buckets,
        S3WorkerThresholds thresholds,
        string workerInstance,
        TimeProvider? time = null,
        Func<CancellationToken, ValueTask>? delay = null)
    {
        _repository = repository;
        _claims = claims;
        _gateway = gateway;
        _placement = placement;
        _portAlloc = portAlloc;
        _pki = pki;
        _secrets = secrets;
        _buckets = buckets;
        _thresholds = thresholds;
        _workerInstance = workerInstance;
        _time = time ?? TimeProvider.System;
        _delay = delay ?? (ct => new ValueTask(Task.Delay(250, ct)));
    }

    public async ValueTask<Result> RunAsync(string cluster, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return Failed("invalid cluster name");

        var domain = await _repository.ReadDomainAsync(cluster, ct);
        if (!domain.IsSuccess)
            return domain.Error!;
        var state = domain.Value;

        // D0: один инстанс за тик; NOT_INITIALIZED и PROVISIONING для резюма после надзора C.
        var candidates = state.Nodes
            .Where(kv => IsOneOf(kv.Value.State, StateNotInitialized, StateProvisioning))
            .Select(kv => kv.Key)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        if (candidates.Length == 0)
            return await ResumeFinalizerAsync(cluster, state, ct);
        var instance = candidates[0];
        var node = state.Nodes[instance];

        // D1: гварды до мутаций (заявка остаётся живой для ретрая тиком).
        // Незнакомое config.state толерантно трактуется как Active-ветка с сохранением
        // raw-строки; отсекаются только NOT_INITIALIZED (A) и TO_REMOVE (B).
        if (state.Config is null || state.ConfigError is not null || !IsActiveBranch(state.Config))
            return await RejectAsync(cluster, instance, "rejected", "cluster is not in Active branch", ct);
        if (state.Nodes.Count > DomainValidation.MaxInstances)
            return await RejectAsync(cluster, instance, "guard-limit",
                "instance count exceeds 9 including requests", ct);
        if (node.PlacementError is not null || node.ResourcesError is not null || node.StateError is not null)
            return await RejectAsync(cluster, instance, "rejected", "invalid domain node value", ct);
        if (node.Placement is null || !DomainValidation.IsValidPlacement(node.Placement))
            return await RejectAsync(cluster, instance, "rejected", "invalid node placement", ct);
        if (node.Resources is null || !DomainValidation.IsValidResources(node.Resources))
            return await RejectAsync(cluster, instance, "rejected", "invalid node resources", ct);

        // D2: journal started, снапшот «до» (ReadDomainAsync выше), проверка secrets.
        var started = await JournalAsync(cluster, "started", instance, null, ct);
        if (!started.IsSuccess)
            return started.Error!;

        var secretsResult = await _secrets.TryReadAsync(cluster, ct);
        if (!secretsResult.IsSuccess)
            return await RejectAsync(cluster, instance, "invalid-secrets",
                ShortError(secretsResult.Error), ct);
        var secrets = secretsResult.Value;
        if (!DomainValidation.IsCanonicalSecrets(secrets))
            return await RejectAsync(cluster, instance, "invalid-secrets",
                "cluster secrets are invalid or incomplete", ct);
        if (state.Config.EtcdBackup == true && !HasSpecialPair())
            return await RejectAsync(cluster, instance, "invalid-secrets",
                "etcd-backup special pair is incomplete", ct);

        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        // D3: placement, portalloc под глобальным клэймом, PKI и маркеры до docker.
        // Каждая мутация — после живой сверки клэйма <C>.
        var placedOn = node.PlacedOn;
        if (string.IsNullOrWhiteSpace(placedOn))
        {
            var resolved = await _placement.ResolveAsync(node.Placement, ct);
            if (!resolved.IsSuccess)
                return await RejectAsync(cluster, instance, "waiting-placement",
                    ShortError(resolved.Error), ct);
            placedOn = resolved.Value;
        }

        var ownedBeforePortAlloc = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforePortAlloc.IsSuccess)
            return ownedBeforePortAlloc.Error!;
        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        var alloc = await _portAlloc.EnsureAsync(cluster, [instance], NowUnix(), ct);
        if (!alloc.IsSuccess)
            return await WaitAsync(cluster, "waiting-portalloc-lock", instance, ShortError(alloc.Error), ct);
        if (!alloc.Value.TryGetValue(instance, out var record))
            return await RejectAsync(cluster, instance, "waiting-portalloc-lock",
                "portalloc record is absent", ct);

        var ownedBeforeCa = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeCa.IsSuccess)
            return ownedBeforeCa.Error!;
        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        var ca = await _pki.EnsureClusterPkiAsync(cluster, ct);
        if (!ca.IsSuccess)
            return await RejectAsync(cluster, instance, "failed", ShortError(ca.Error), ct);

        var ownedBeforeNodePki = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeNodePki.IsSuccess)
            return ownedBeforeNodePki.Error!;
        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        var nodePki = await _pki.EnsureNodePkiAsync(cluster, instance, ca.Value, ct);
        if (!nodePki.IsSuccess)
            return await RejectAsync(cluster, instance, "failed", ShortError(nodePki.Error), ct);

        var ownedBeforeState = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeState.IsSuccess)
            return ownedBeforeState.Error!;
        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        var preDockerWrites = new List<(string Key, object? Value)>();
        if (!IsOneOf(node.State, StateProvisioning, StateRunning))
            preDockerWrites.Add((NodeStateKey(cluster, instance), StateProvisioning));
        if (!string.Equals(node.PlacedOn, placedOn, StringComparison.Ordinal))
            preDockerWrites.Add(($"/s3/clusters/{cluster}/nodes/{instance}/placed_on", placedOn));
        if (preDockerWrites.Count > 0)
        {
            var written = await _repository.WriteObjectsAsync(preDockerWrites, ct);
            if (!written.IsSuccess)
                return written.Error!;
        }
        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        // D4: DockerNodeGateway.EnsureNodeAsync с env из текущих секретов/PKI и volume данных.
        var contourNetwork = await _gateway.ResolveContourNetworkAsync(_workerInstance, ct);
        if (!contourNetwork.IsSuccess)
            return await RejectAsync(cluster, instance, "waiting-network",
                ShortError(contourNetwork.Error), ct);

        var exists = await ContainerExistsAsync(cluster, record.Dns, ct);
        if (!exists.IsSuccess)
            return exists.Error!;
        if (!exists.Value)
        {
            var ownedBeforeDocker = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeDocker.IsSuccess)
                return ownedBeforeDocker.Error!;
            if (await IsAbortedAsync(cluster, instance, ct))
                return await AbortAsync(cluster, instance, ct);

            var ensured = await _gateway.EnsureNodeAsync(
                placedOn, cluster, instance, node.Resources!, contourNetwork.Value, ct);
            if (!ensured.IsSuccess)
                return await RejectAsync(cluster, instance, "docker-failed",
                    ShortError(ensured.Error), ct);
        }

        // D5: зрячая health-проба по DNS:9000 в бюджете NodeBootSec → RUNNING.
        var healthy = await ProbeWithBudgetAsync(record.Dns, ct);
        if (!healthy.IsSuccess)
            return healthy.Error!;
        if (!healthy.Value)
            return await WaitAsync(cluster, "waiting-node", instance,
                $"node health probe did not pass within {_thresholds.NodeBootSec}s", ct);

        var ownedBeforeRunning = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeRunning.IsSuccess)
            return ownedBeforeRunning.Error!;
        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        var running = await _repository.WriteObjectsAsync([(NodeStateKey(cluster, instance), StateRunning)], ct);
        if (!running.IsSuccess)
            return running.Error!;

        // D6: бакеты инстанса (S3Worker:Bucket и etcd-backups для бэкапного кластера).
        var ownedBeforeBuckets = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeBuckets.IsSuccess)
            return ownedBeforeBuckets.Error!;
        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        var buckets = await _buckets.EnsureAsync(
            cluster, record.Dns, secrets!, state.Config.EtcdBackup == true, ct);
        if (!buckets.IsSuccess)
            return await RejectAsync(cluster, instance, "buckets-failed",
                ShortError(buckets.Error), ct);

        // D7: RMW endpoints и config.nodes, снапшот «после», done, явный отзыв клэйма.
        var ownedBeforeFinal = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeFinal.IsSuccess)
            return ownedBeforeFinal.Error!;
        if (await IsAbortedAsync(cluster, instance, ct))
            return await AbortAsync(cluster, instance, ct);

        var finalized = await NodeScalingFinalizer.FinalizeAsync(
            _repository, token => EnsureOwnedAsync(cluster, token), cluster, ct);
        if (!finalized.IsSuccess)
            return await RejectAsync(cluster, instance, "waiting-rmw",
                ShortError(finalized.Error), ct);

        var done = await JournalAsync(cluster, "done", instance, null, ct);
        if (!done.IsSuccess)
            return done.Error!;
        return await _claims.ReleaseAsync(cluster, _workerInstance, CancellationToken.None);
    }

    // Резюм D7 по journal(op=add-node, phase=started): если надзор C перевёл
    // PROVISIONING → RUNNING раньше D, заявка исчезла из вида, а окно D7
    // (endpoints + config.nodes) осталось невыполненным (d-add-node.md:29-34).
    // Добивается только финализатор, без docker-мутаций.
    private async ValueTask<Result> ResumeFinalizerAsync(
        string cluster, ClusterDomainState state, CancellationToken ct)
    {
        var journalItem = await _repository.ReadModRevisionAsync(ClusterClaims.WorkKey(cluster), ct);
        if (!journalItem.IsSuccess)
            return journalItem.Error!;
        if (journalItem.Value is null)
            return Result.Success();

        WorkJournalRecord journal;
        try
        {
            journal = DomainValidation.TryParseWorkJournal(
                DomainJson.Decode(journalItem.Value.ValueB64)).Throw().Value;
        }
        catch (Exception)
        {
            return new ApplicationException("add-node journal is invalid");
        }

        if (journal.Op != Op || journal.Phase != "started" || journal.Instance is null
            || !state.Nodes.TryGetValue(journal.Instance, out var node)
            || !string.Equals(node.State, StateRunning, StringComparison.Ordinal))
            return Result.Success();

        if (state.Config is null || state.ConfigError is not null || !IsActiveBranch(state.Config))
            return await RejectAsync(cluster, journal.Instance, "rejected",
                "cluster is not in Active branch", ct);
        if (await IsAbortedAsync(cluster, journal.Instance, ct))
            return await AbortAsync(cluster, journal.Instance, ct);

        var owned = await EnsureOwnedAsync(cluster, ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        var finalized = await NodeScalingFinalizer.FinalizeAsync(
            _repository, token => EnsureOwnedAsync(cluster, token), cluster, ct);
        if (!finalized.IsSuccess)
            return await RejectAsync(cluster, journal.Instance, "waiting-rmw",
                ShortError(finalized.Error), ct);

        var done = await JournalAsync(cluster, "done", journal.Instance, null, ct);
        if (!done.IsSuccess)
            return done.Error!;
        return await _claims.ReleaseAsync(cluster, _workerInstance, CancellationToken.None);
    }

    private async ValueTask<Result<bool>> ProbeWithBudgetAsync(string dns, CancellationToken ct)
    {
        var budget = TimeSpan.FromSeconds(Math.Max(1, _thresholds.NodeBootSec));
        var started = Stopwatch.GetTimestamp();
        var maxAttempts = Math.Max(2, Math.Min(_thresholds.NodeBootSec / 3, 4));
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var probe = await _gateway.ProbeHealthAsync(dns, ct);
            if (!probe.IsSuccess)
                return probe.Error!;
            if (probe.Value)
                return Result<bool>.Success(true);
            if (attempt + 1 < maxAttempts
                && Stopwatch.GetElapsedTime(started) < budget)
                await _delay(ct);
        }
        return Result<bool>.Success(false);
    }

    private async ValueTask<Result<bool>> ContainerExistsAsync(
        string cluster, string dns, CancellationToken ct)
    {
        var objects = await _gateway.ListNodeObjectsAsync(cluster, ct);
        if (!objects.IsSuccess)
            return objects.Error!;
        return objects.Value.Any(obj => obj.Kind == DockerNodeObjectKind.Container
                                        && string.Equals(obj.Name, dns, StringComparison.Ordinal));
    }

    private async ValueTask<Result<string?>> NodeStateAsync(
        string cluster, string instance, CancellationToken ct)
    {
        var item = await _repository.ReadModRevisionAsync(NodeStateKey(cluster, instance), ct);
        if (!item.IsSuccess)
            return Result<string?>.Failed(item.Error!);
        if (item.Value is null)
            return Result<string?>.Success(null);
        try
        {
            return Result<string?>.Success(
                DomainValidation.TryParseString(DomainJson.Decode(item.Value.ValueB64)).Throw().Value);
        }
        catch (Exception e)
        {
            return Result<string?>.Failed(new ApplicationException("node state is invalid", e));
        }
    }

    private async ValueTask<bool> IsAbortedAsync(string cluster, string instance, CancellationToken ct)
    {
        var nodeState = await NodeStateAsync(cluster, instance, ct);
        if (nodeState.IsSuccess
            && string.Equals(nodeState.Value, StateToRemove, StringComparison.Ordinal))
            return true;
        var config = await _repository.ReadModRevisionAsync($"/s3/clusters/{cluster}/config", ct);
        if (!config.IsSuccess || config.Value is null)
            return false;
        try
        {
            var parsed = DomainValidation.TryParseConfig(DomainJson.Decode(config.Value.ValueB64));
            return parsed.IsSuccess
                   && string.Equals(parsed.Value.State, ClusterConfig.StateToRemove, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async ValueTask<Result> AbortAsync(string cluster, string instance, CancellationToken ct)
    {
        await JournalAsync(cluster, "aborted-state-changed", instance, null, ct);
        return Failed("TO_REMOVE state changed during add-node");
    }

    private async ValueTask<Result> EnsureOwnedAsync(string cluster, CancellationToken ct)
    {
        var owned = await _claims.VerifyAsync(cluster, _workerInstance, NowUnix(), ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        return owned.Value ? Result.Success() : Failed("cluster claim is not held");
    }

    private async ValueTask<Result> JournalAsync(
        string cluster, string phase, string? instance, string? lastError, CancellationToken ct)
    {
        var owned = await EnsureOwnedAsync(cluster, ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        return await _claims.WriteJournalAsync(
            cluster, Op, phase, _workerInstance, NowUnix(), lastError, instance, ct);
    }

    private async ValueTask<Result> RejectAsync(
        string cluster, string instance, string phase, string error, CancellationToken ct)
    {
        var message = ClusterClaims.Redact(error) ?? "add-node rejected";
        await JournalAsync(cluster, phase, instance, message, ct);
        return Failed(message);
    }

    private async ValueTask<Result> WaitAsync(
        string cluster, string phase, string instance, string? error, CancellationToken ct)
    {
        var journal = await JournalAsync(
            cluster, phase, instance, ClusterClaims.Redact(error), ct);
        return journal.IsSuccess ? Result.Success() : journal.Error!;
    }

    private long NowUnix() => _time.GetUtcNow().ToUnixTimeSeconds();

    // Незнакомое config.state — Active-ветка с сохранением raw-строки
    // (arch/s3worker/processes/enums.md §2); A (NOT_INITIALIZED) и B (TO_REMOVE) — нет.
    public static bool IsActiveBranch(ClusterConfig config)
        => config.State is null
           || (config.State != ClusterConfig.StateToRemove
               && config.State != ClusterConfig.StateNotInitialized);

    private static bool HasSpecialPair()
        => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ProvisioningProcess.SpecialAccessKeyEnv))
           && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ProvisioningProcess.SpecialSecretKeyEnv));

    private static bool IsOneOf(string? value, params string[] candidates)
        => candidates.Any(candidate => string.Equals(value, candidate, StringComparison.Ordinal));

    private static string NodeStateKey(string cluster, string instance)
        => $"/s3/clusters/{cluster}/nodes/{instance}/state";

    private static string ShortError(Exception? error)
        => error is null
            ? "add-node failed"
            : error.InnerException is null ? error.Message : $"{error.Message}: {error.InnerException.Message}";

    private static Result Failed(string message) => Result.Failed(new ApplicationException(message));
}

// Завершающее окно D7/E6: RMW endpoints по RUNNING-составу из portalloc и
// актуализация config.nodes по mod_revision с сохранением config.state
// (arch/s3worker/processes/d-add-node.md D7, processes/e-remove-node.md E6,
// processes/enums.md §2). Общая для D и E, чтобы не расходились.
internal static class NodeScalingFinalizer
{
    public static async ValueTask<Result> FinalizeAsync(
        SettingsRepository repository,
        Func<CancellationToken, ValueTask<Result>> ensureOwned,
        string cluster,
        CancellationToken ct)
    {
        var configKey = $"/s3/clusters/{cluster}/config";
        var endpointsKey = $"/s3/clusters/{cluster}/endpoints";

        var domain = await repository.ReadDomainAsync(cluster, ct);
        if (!domain.IsSuccess)
            return domain.Error!;
        var state = domain.Value;
        if (state.Config is null || state.ConfigError is not null)
            return new ApplicationException("cluster config is invalid or absent");

        var configItem = await repository.ReadModRevisionAsync(configKey, ct);
        if (!configItem.IsSuccess)
            return configItem.Error!;
        var endpointsItem = await repository.ReadModRevisionAsync(endpointsKey, ct);
        if (!endpointsItem.IsSuccess)
            return endpointsItem.Error!;

        var allocKey = PortAlloc.Key(cluster);
        var alloc = new Dictionary<string, PortAllocRecord>(StringComparer.Ordinal);
        if (state.Items.TryGetValue(allocKey, out var allocItem))
        {
            string json;
            try
            {
                json = DomainJson.Decode(allocItem.ValueB64);
            }
            catch (FormatException)
            {
                return new ApplicationException("portalloc value_b64 is invalid");
            }
            var parsed = DomainValidation.TryParsePortAlloc(json);
            if (!parsed.IsSuccess)
                return parsed.Error!;
            alloc = new Dictionary<string, PortAllocRecord>(parsed.Value, StringComparer.Ordinal);
        }

        var desiredEndpoints = string.Join(",", state.Nodes.Keys
            .Where(name => string.Equals(state.Nodes[name].State, "RUNNING", StringComparison.Ordinal)
                           && alloc.ContainsKey(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => $"{alloc[name].Dns}:{DockerNodeGateway.S3Port}"));
        string? currentEndpoints = null;
        if (endpointsItem.Value is not null)
        {
            try
            {
                currentEndpoints = DomainValidation.TryParseString(
                    DomainJson.Decode(endpointsItem.Value.ValueB64)).Throw().Value;
            }
            catch (Exception)
            {
                return new ApplicationException("endpoints value is invalid");
            }
        }

        if (!string.Equals(currentEndpoints, desiredEndpoints, StringComparison.Ordinal))
        {
            var ownedEndpoints = await ensureOwned(ct);
            if (!ownedEndpoints.IsSuccess)
                return ownedEndpoints.Error!;
            var freshEndpoints = await repository.ReadModRevisionAsync(endpointsKey, ct);
            if (!freshEndpoints.IsSuccess)
                return freshEndpoints.Error!;
            if (freshEndpoints.Value?.ModRevision != endpointsItem.Value?.ModRevision)
                return new ApplicationException("endpoints mod_revision changed");
            var writtenEndpoints = await repository.WriteObjectsAsync(
                [(endpointsKey, desiredEndpoints)], ct);
            if (!writtenEndpoints.IsSuccess)
                return writtenEndpoints.Error!;
        }

        // Фактический состав — созданные инстансы; заявки NOT_INITIALIZED и маркеры
        // вывода не считаются инстансами (arch/s3worker/03-node-scaling.md §1–§2).
        var actualNodes = state.Nodes.Count(kv => kv.Value.State is not
            ("NOT_INITIALIZED" or "TO_REMOVE" or "REMOVING"));
        if (state.Config.Nodes != actualNodes)
        {
            var ownedConfig = await ensureOwned(ct);
            if (!ownedConfig.IsSuccess)
                return ownedConfig.Error!;
            var freshConfig = await repository.ReadModRevisionAsync(configKey, ct);
            if (!freshConfig.IsSuccess)
                return freshConfig.Error!;
            if (freshConfig.Value is null || freshConfig.Value.ModRevision != configItem.Value?.ModRevision)
                return new ApplicationException("config mod_revision changed");
            ClusterConfig currentConfig;
            try
            {
                currentConfig = DomainValidation.TryParseConfig(
                    DomainJson.Decode(freshConfig.Value.ValueB64)).Throw().Value;
            }
            catch (Exception)
            {
                return new ApplicationException("config value is invalid");
            }
            // config.state сохраняется неизменным (в т.ч. TO_REMOVE и незнакомые значения).
            var updated = new ClusterConfig(
                currentConfig.Platform, actualNodes, currentConfig.CreatedUnix,
                currentConfig.EtcdBackup, currentConfig.State);
            var writtenConfig = await repository.WriteObjectsAsync([(configKey, updated)], ct);
            if (!writtenConfig.IsSuccess)
                return writtenConfig.Error!;
        }

        // Снапшот «после» (P12).
        var after = await repository.ReadDomainAsync(cluster, ct);
        return after.IsSuccess ? Result.Success() : after.Error!;
    }
}
