using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// E0–E6: вывод одного инстанса по маркеру TO_REMOVE
// (arch/s3worker/processes/e-remove-node.md, arch/s3worker/03-node-scaling.md §2).
// Гварды до деструктива; порядок «сначала docker, потом удаление доменных ключей»;
// RMW denylist по mod_revision (не теряет publicKeyPem отозванного инстанса),
// снятие portalloc под глобальным клэймом, RMW endpoints/config.nodes, явный отзыв клэйма.
public sealed class RemoveNodeProcess
{
    private const string Op = "remove-node";
    private const string StateToRemove = "TO_REMOVE";
    private const string StateRemoving = "REMOVING";
    private const string StateRunning = "RUNNING";

    private readonly SettingsRepository _repository;
    private readonly ClusterClaims _claims;
    private readonly DockerNodeGateway _gateway;
    private readonly PortAlloc _portAlloc;
    private readonly string _workerInstance;
    private readonly TimeProvider _time;

    public RemoveNodeProcess(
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

    public async ValueTask<Result> RunAsync(string cluster, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return Failed("invalid cluster name");

        var domain = await _repository.ReadDomainAsync(cluster, ct);
        if (!domain.IsSuccess)
            return domain.Error!;
        var state = domain.Value;

        // E0: один инстанс за тик; REMOVING — резюм после сбоя на E3–E6.
        var candidates = state.Nodes
            .Where(kv => IsOneOf(kv.Value.State, StateToRemove, StateRemoving))
            .Select(kv => kv.Key)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        string instance;
        var resumed = false;
        if (candidates.Length > 0)
        {
            instance = candidates[0];
        }
        else
        {
            // Ключи nodes/<I>/ уже удалены в E4, но E5/E6 не завершены:
            // возобновление по journal(op=remove-node, instance) (e-remove-node.md:83).
            var journalItem = await _repository.ReadModRevisionAsync(
                ClusterClaims.WorkKey(cluster), ct);
            if (!journalItem.IsSuccess)
                return journalItem.Error!;
            string? journalInstance = null;
            if (journalItem.Value is not null)
            {
                try
                {
                    var journal = DomainValidation.TryParseWorkJournal(
                        DomainJson.Decode(journalItem.Value.ValueB64)).Throw().Value;
                    if (journal.Op == Op && journal.Phase != "done"
                        && journal.Instance is not null
                        && !state.Nodes.ContainsKey(journal.Instance))
                        journalInstance = journal.Instance;
                }
                catch (Exception)
                {
                    return new ApplicationException("remove-node journal is invalid");
                }
            }
            if (journalInstance is null)
                return Result.Success();
            instance = journalInstance;
            resumed = true;
        }

        if (!resumed)
        {
            // E1: гварды до всякого деструктива; маркер TO_REMOVE остаётся для ретрая.
            // Незнакомое config.state — Active-ветка с сохранением raw-строки
            // (arch/s3worker/processes/enums.md §2); отсекаются только A и B.
            var guard = GuardError(state, instance);
            if (guard is not null)
                return await RejectAsync(cluster, instance, guard, ct);

            // E2: journal started и state=REMOVING до docker-мутаций.
            var started = await JournalAsync(cluster, "started", instance, null, ct);
            if (!started.IsSuccess)
                return started.Error!;
            var ownedBeforeState = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeState.IsSuccess)
                return ownedBeforeState.Error!;
            if (await IsClusterToRemoveAsync(cluster, ct))
                return await AbortAsync(cluster, instance, ct);
            var removing = await _repository.WriteObjectsAsync(
                [(NodeStateKey(cluster, instance), StateRemoving)], ct);
            if (!removing.IsSuccess)
                return removing.Error!;
        }

        // E3: снос контейнера и volume на всех хостах конфигурации (404 = ок).
        var hosts = _gateway.EffectiveOptions().Hosts
            .Select(host => host.Name)
            .ToArray();
        if (hosts.Length == 0)
            return await RejectAsync(cluster, instance, "no docker hosts configured", ct);
        foreach (var host in hosts)
        {
            var ownedBeforeDocker = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeDocker.IsSuccess)
                return ownedBeforeDocker.Error!;
            if (await IsClusterToRemoveAsync(cluster, ct))
                return await AbortAsync(cluster, instance, ct);
            var removed = await _gateway.RemoveNodeAsync(host, cluster, instance, true, ct);
            if (!removed.IsSuccess)
                return await RejectAsync(cluster, instance, ShortError(removed.Error), ct);
        }

        // E4: точный префикс ключей инстанса, включая pki.
        var ownedBeforeDelete = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeDelete.IsSuccess)
            return ownedBeforeDelete.Error!;
        if (await IsClusterToRemoveAsync(cluster, ct))
            return await AbortAsync(cluster, instance, ct);
        var prefix = $"/s3/clusters/{cluster}/nodes/{instance}/";
        var deleted = await _repository.DeleteAsync([prefix], ct);
        if (!deleted.IsSuccess)
            return await RejectAsync(cluster, instance, ShortError(deleted.Error), ct);

        // E5: удаление имени из denylist (RMW по mod_revision) и снятие записи portalloc.
        var denyKey = $"/s3/clusters/{cluster}/denylist";
        var deny = await _repository.ReadModRevisionAsync(denyKey, ct);
        if (!deny.IsSuccess)
            return deny.Error!;
        if (deny.Value is not null)
        {
            List<string> names;
            try
            {
                names = DomainValidation.TryParseDenylist(
                    DomainJson.Decode(deny.Value.ValueB64)).Throw().Value.ToList();
            }
            catch (Exception)
            {
                return await RejectAsync(cluster, instance, "denylist is invalid", ct);
            }
            if (names.Remove(instance))
            {
                var ownedBeforeDeny = await EnsureOwnedAsync(cluster, ct);
                if (!ownedBeforeDeny.IsSuccess)
                    return ownedBeforeDeny.Error!;
                if (await IsClusterToRemoveAsync(cluster, ct))
                    return await AbortAsync(cluster, instance, ct);
                var freshDeny = await _repository.ReadModRevisionAsync(denyKey, ct);
                if (!freshDeny.IsSuccess)
                    return freshDeny.Error!;
                if (freshDeny.Value?.ModRevision != deny.Value.ModRevision)
                    return await RejectAsync(cluster, instance, "denylist mod_revision changed", ct);
                var writtenDeny = await _repository.WriteObjectsAsync([(denyKey, names)], ct);
                if (!writtenDeny.IsSuccess)
                    return writtenDeny.Error!;
            }
        }

        var ownedBeforePortAlloc = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforePortAlloc.IsSuccess)
            return ownedBeforePortAlloc.Error!;
        if (await IsClusterToRemoveAsync(cluster, ct))
            return await AbortAsync(cluster, instance, ct);
        var cleared = await _portAlloc.ClearAsync(cluster, instance, NowUnix(), ct);
        if (!cleared.IsSuccess)
            return await RejectAsync(cluster, instance, ShortError(cleared.Error), ct);

        // E6: RMW endpoints и config.nodes, снапшот «после», done, явный отзыв клэйма.
        var ownedBeforeFinal = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeFinal.IsSuccess)
            return ownedBeforeFinal.Error!;
        if (await IsClusterToRemoveAsync(cluster, ct))
            return await AbortAsync(cluster, instance, ct);
        var finalized = await NodeScalingFinalizer.FinalizeAsync(
            _repository, token => EnsureOwnedAsync(cluster, token), cluster, ct);
        if (!finalized.IsSuccess)
            return await RejectAsync(cluster, instance, ShortError(finalized.Error), ct);

        var done = await JournalAsync(cluster, "done", instance, null, ct);
        if (!done.IsSuccess)
            return done.Error!;
        return await _claims.ReleaseAsync(cluster, _workerInstance, CancellationToken.None);
    }

    private static string? GuardError(ClusterDomainState state, string instance)
    {
        if (state.Config is null || state.ConfigError is not null
            || !AddNodeProcess.IsActiveBranch(state.Config))
            return "cluster is not Active";
        if (state.Nodes.Count <= 1)
            return "last instance cannot be removed";
        if (!state.Nodes.Any(kv => !string.Equals(kv.Key, instance, StringComparison.Ordinal)
                                   && string.Equals(kv.Value.State, StateRunning, StringComparison.Ordinal)))
            return "no other RUNNING node remains";
        return null;
    }

    private async ValueTask<bool> IsClusterToRemoveAsync(string cluster, CancellationToken ct)
    {
        var item = await _repository.ReadModRevisionAsync($"/s3/clusters/{cluster}/config", ct);
        if (!item.IsSuccess || item.Value is null)
            return false;
        try
        {
            var parsed = DomainValidation.TryParseConfig(DomainJson.Decode(item.Value.ValueB64));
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
        return Failed("cluster state changed to TO_REMOVE during remove-node");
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
        string cluster, string instance, string error, CancellationToken ct)
    {
        var message = ClusterClaims.Redact(error) ?? "remove-node rejected";
        await JournalAsync(cluster, "rejected", instance, message, ct);
        return Failed(message);
    }

    private long NowUnix() => _time.GetUtcNow().ToUnixTimeSeconds();

    private static bool IsOneOf(string? value, params string[] candidates)
        => candidates.Any(candidate => string.Equals(value, candidate, StringComparison.Ordinal));

    private static string NodeStateKey(string cluster, string instance)
        => $"/s3/clusters/{cluster}/nodes/{instance}/state";

    private static string ShortError(Exception? error)
        => error is null
            ? "remove-node failed"
            : error.InnerException is null ? error.Message : $"{error.Message}: {error.InnerException.Message}";

    private static Result Failed(string message) => Result.Failed(new ApplicationException(message));
}
