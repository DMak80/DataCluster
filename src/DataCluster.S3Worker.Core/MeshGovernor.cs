using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// G1–G3: приведение фактического состава репликации инстансов к декларациям
// links + denylist (arch/s3worker/05-mesh-governance.md,
// arch/s3worker/processes/g-mesh-governance.md). Источник истины — домен канала 3
// (опросный кэш SettingsRepository), факт — админ-грань ownS3 (IOwnS3AdminClient).
// Все мутации — только под живым клэймом <C>, структурные операции не пачкой:
// один инстанс / одна пара за тик. Секреты и PEM в диагностику не попадают.
public sealed class MeshGovernor(
    SettingsRepository repository,
    ClusterClaims claims,
    PkiStore pki,
    IOwnS3AdminClient admin,
    string workerInstance,
    TimeProvider? time = null) : IMeshGovernor
{
    private readonly SettingsRepository _repository = repository;
    private readonly ClusterClaims _claims = claims;
    private readonly PkiStore _pki = pki;
    private readonly IOwnS3AdminClient _admin = admin;
    private readonly string _workerInstance = workerInstance;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, DenyProgress> _deny = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _counts = new(StringComparer.Ordinal)
    {
        ["accepted"] = 0,
        ["conflict"] = 0,
        ["cleaned"] = 0,
    };
    private readonly object _gate = new();

    // Шов P4 provisioning: та же механика, журнал фазы ведёт provisioning.
    public ValueTask<Result> ConvergeAsync(string cluster, CancellationToken ct)
        => ConvergeCoreAsync(cluster, ct);

    // Active-ветка G: deny-доведение → сверка target-записей → изоляция deny.
    public ValueTask<Result> ConvergeActiveAsync(string cluster, CancellationToken ct)
        => ConvergeCoreAsync(cluster, ct);

    public IReadOnlyDictionary<string, long> DrainCounts()
    {
        lock (_gate)
            return new Dictionary<string, long>(_counts, StringComparer.Ordinal);
    }

    private async ValueTask<Result> ConvergeCoreAsync(string cluster, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return Failed("invalid cluster name");

        var owned = await EnsureOwnedAsync(cluster, ct);
        if (!owned.IsSuccess)
            return owned.Error!;

        var started = await WriteJournalAsync(cluster, "started", null, null, ct);
        if (!started.IsSuccess)
            return started.Error!;

        var domain = await _repository.ReadDomainAsync(cluster, ct);
        if (!domain.IsSuccess)
            return await FailWithJournalAsync(cluster, ShortError(domain.Error!), null, ct);

        var state = domain.Value;
        // Битые декларации не трактуются как пустые: иначе снос всех target или повторный join отозванного.
        if (state.LinksError is not null || state.DenylistError is not null)
        {
            var declarationError = state.LinksError is not null
                ? "links declaration is invalid: " + state.LinksError
                : "denylist declaration is invalid: " + state.DenylistError;
            return await FailWithJournalAsync(cluster, declarationError, null, ct);
        }

        var denylist = state.Denylist ?? [];
        var denySet = new HashSet<string>(denylist, StringComparer.Ordinal);
        var portalloc = ReadPortAlloc(state, cluster);
        if (!portalloc.IsSuccess)
            return await FailWithJournalAsync(cluster, ShortError(portalloc.Error!), null, ct);

        // G1: полная перезапись denylist на каждом RUNNING-инстансе, кроме имён denylist.
        // При пустом denylist рассылается {entries:[]} — так allow снимает отзывы у соседей.
        var deny = await ConvergeDenyAsync(
            cluster, state, denylist, denySet, portalloc.Value, ct);
        if (!deny.IsSuccess)
            return deny.Error!;
        if (deny.Value)
            return Result.Success();

        // G2/G3: сверка target-записей и изоляция отозванных имён.
        return await ConvergeTargetsAsync(cluster, state, denySet, portalloc.Value, ct);
    }

    private async ValueTask<Result<bool>> ConvergeDenyAsync(
        string cluster, ClusterDomainState state, IReadOnlyList<string> denylist,
        HashSet<string> denySet, IReadOnlyDictionary<string, PortAllocRecord> alloc,
        CancellationToken ct)
    {
        var candidates = state.Nodes
            .Where(kv => IsRunning(kv.Value.State) && !denySet.Contains(kv.Key))
            .Select(kv => kv.Key)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        if (candidates.Length == 0)
            return Result<bool>.Success(false);

        var epoch = string.Join("\0", denylist.OrderBy(n => n, StringComparer.Ordinal))
                    + "|" + string.Join("\0", candidates);
        if (!_deny.TryGetValue(cluster, out var progress) || progress.Epoch != epoch)
            _deny[cluster] = progress = new DenyProgress(epoch);

        for (var offset = 0; offset < candidates.Length; offset++)
        {
            var idx = (progress.Cursor + offset) % candidates.Length;
            var instance = candidates[idx];
            if (progress.Applied.Contains(instance))
                continue;

            if (!alloc.TryGetValue(instance, out var record))
                return await FailDenyAsync(cluster, $"portalloc record for {cluster}/{instance} is absent",
                    instance, ct);

            var ca = await _pki.TryReadCaAsync(cluster, ct);
            if (!ca.IsSuccess)
                return await FailDenyAsync(cluster, ShortError(ca.Error!), instance, ct);
            if (ca.Value is null)
                return await FailDenyAsync(cluster, "pki/ca is missing", instance, ct);
            var orchestrator = await _pki.TryReadOrchestratorPkiAsync(cluster, ct);
            if (!orchestrator.IsSuccess)
                return await FailDenyAsync(cluster, ShortError(orchestrator.Error!), instance, ct);
            if (orchestrator.Value is null)
                return await FailDenyAsync(cluster, "pki/orchestrator is missing", instance, ct);

            // publicKeyPem берётся из nodes/<I>/pki; denylist хранит только имена.
            var entries = new List<DenyReplaceEntry>(denylist.Count);
            foreach (var name in denylist.OrderBy(n => n, StringComparer.Ordinal))
            {
                var nodePki = await _pki.TryReadNodePkiAsync(cluster, name, ct);
                if (!nodePki.IsSuccess)
                    return await FailDenyAsync(cluster, ShortError(nodePki.Error!), instance, ct);
                if (nodePki.Value is null)
                    return await FailDenyAsync(cluster, $"nodes/{name}/pki is missing", instance, ct);

                OwnS3PeerPki.PeerCertificate cert;
                try
                {
                    cert = OwnS3PeerPki.PeerCertificate.FromJson(nodePki.Value.CertificateJson);
                }
                catch (Exception)
                {
                    return await FailDenyAsync(cluster, $"nodes/{name}/pki certificate is invalid",
                        instance, ct);
                }
                entries.Add(new DenyReplaceEntry(name, cert.PublicKeyPem));
            }

            var owned = await EnsureOwnedAsync(cluster, ct);
            if (!owned.IsSuccess)
                return Result<bool>.Failed(owned.Error!);

            var replaced = await _admin.ReplaceDenylistAsync(
                record.Dns, entries, orchestrator.Value, ca.Value, ct);
            if (!replaced.IsSuccess)
                return await FailDenyAsync(cluster, ShortError(replaced.Error!), instance, ct);

            progress.Applied.Add(instance);
            progress.Cursor = (idx + 1) % candidates.Length;
            Bump("accepted");
            var journaled = await WriteJournalAsync(cluster, "deny-replaced", instance, null, ct);
            return journaled.IsSuccess ? Result<bool>.Success(true) : Result<bool>.Failed(journaled.Error!);
        }

        return Result<bool>.Success(false);
    }

    private async ValueTask<Result> ConvergeTargetsAsync(
        string cluster, ClusterDomainState state, HashSet<string> denySet,
        IReadOnlyDictionary<string, PortAllocRecord> alloc, CancellationToken ct)
    {
        var nodes = state.Nodes;
        var secrets = state.Secrets;
        if (secrets is null)
            return await FailWithJournalAsync(cluster, "cluster secrets are missing", null, ct);

        var withDns = nodes.Keys
            .Where(n => IsRunning(nodes[n].State) && alloc.ContainsKey(n))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        if (withDns.Length == 0)
        {
            var idle = await WriteJournalAsync(cluster, "idle", null, null, ct);
            return idle.IsSuccess ? Result.Success() : idle.Error!;
        }

        // Факт: состав target-записей на каждом RUNNING-инстансе.
        var facts = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var name in withDns)
        {
            var status = await _admin.StatusAsync(alloc[name].Dns, secrets, ct);
            if (!status.IsSuccess)
                return await FailWithJournalAsync(cluster, ShortError(status.Error!), name, ct);
            facts[name] = new HashSet<string>(
                status.Value.Neighbors.Select(n => n.Name), StringComparer.Ordinal);
        }

        var desired = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var name in withDns)
            desired[name] = [];
        var waiting = false;
        foreach (var link in state.Links ?? [])
        {
            var (a, b) = (link.A, link.B);
            if (!nodes.ContainsKey(a) || !nodes.ContainsKey(b))
            {
                waiting = true;
                continue;
            }
            // G3: с deny-инстансом не джойнятся.
            if (denySet.Contains(a) || denySet.Contains(b))
                continue;
            if (!IsRunning(nodes[a].State) || !IsRunning(nodes[b].State)
                || !alloc.ContainsKey(a) || !alloc.ContainsKey(b))
            {
                waiting = true;
                continue;
            }
            desired[a].Add(b);
            desired[b].Add(a);
        }

        // Лишние записи (убраны из links, отозваны, инстанс выведен) —
        // снос на каждой стороне пары, одна пара за тик.
        foreach (var a in withDns)
        {
            foreach (var extra in facts[a].OrderBy(n => n, StringComparer.Ordinal))
            {
                if (desired[a].Contains(extra))
                    continue;
                var owned = await EnsureOwnedAsync(cluster, ct);
                if (!owned.IsSuccess)
                    return owned.Error!;
                var deleted = await _admin.DeleteTargetAsync(alloc[a].Dns, extra, secrets, ct);
                if (!deleted.IsSuccess && deleted.Error is not OwnS3AdminException { IsNotFound: true })
                    return await FailWithJournalAsync(cluster, ShortError(deleted.Error!), a, ct);
                if (deleted.IsSuccess)
                    Bump("cleaned");

                // Вторая сторона пары — только если запись a реально есть в её факте.
                if (!string.Equals(extra, a, StringComparison.Ordinal)
                    && nodes.TryGetValue(extra, out var otherNode)
                    && IsRunning(otherNode.State)
                    && alloc.TryGetValue(extra, out var otherAlloc)
                    && facts.TryGetValue(extra, out var extraFacts)
                    && extraFacts.Contains(a))
                {
                    var ownedOther = await EnsureOwnedAsync(cluster, ct);
                    if (!ownedOther.IsSuccess)
                        return ownedOther.Error!;
                    var deletedOther = await _admin.DeleteTargetAsync(otherAlloc.Dns, a, secrets, ct);
                    if (!deletedOther.IsSuccess
                        && deletedOther.Error is not OwnS3AdminException { IsNotFound: true })
                        return await FailWithJournalAsync(cluster, ShortError(deletedOther.Error!), extra, ct);
                    if (deletedOther.IsSuccess)
                        Bump("cleaned");
                }

                var cleanedJournal = await WriteJournalAsync(cluster, "cleaned", a, null, ct);
                return cleanedJournal.IsSuccess ? Result.Success() : cleanedJournal.Error!;
            }
        }

        // Недостающая связь {a,b} → join на a с DNS-endpoint инстанса b, одна пара за тик.
        foreach (var a in withDns)
        {
            foreach (var b in desired[a].OrderBy(n => n, StringComparer.Ordinal))
            {
                if (facts[a].Contains(b))
                    continue;
                var owned = await EnsureOwnedAsync(cluster, ct);
                if (!owned.IsSuccess)
                    return owned.Error!;
                var endpoint = $"http://{alloc[b].Dns}:{DockerNodeGateway.S3Port}";
                var joined = await _admin.JoinAsync(alloc[a].Dns, endpoint, secrets, ct);
                if (joined.IsSuccess)
                {
                    Bump("accepted");
                    var joinedJournal = await WriteJournalAsync(cluster, "joined", a, null, ct);
                    return joinedJournal.IsSuccess ? Result.Success() : joinedJournal.Error!;
                }

                var error = joined.Error!;
                if (error is OwnS3AdminException { IsConflict: true })
                {
                    // 409: HandleIncoming на b нашёл запись имени a с другим публичным ключом.
                    // Удаляем конфликтную запись на той стороне, где она реально есть по факту.
                    string? deleteDns = null, deleteName = null, deleteInstance = null;
                    if (facts.TryGetValue(b, out var bFacts) && bFacts.Contains(a)
                        && alloc.TryGetValue(b, out var bAlloc))
                    {
                        deleteDns = bAlloc.Dns;
                        deleteName = a;
                        deleteInstance = b;
                    }
                    else if (facts[a].Contains(b))
                    {
                        deleteDns = alloc[a].Dns;
                        deleteName = b;
                        deleteInstance = a;
                    }
                    if (deleteDns is not null)
                    {
                        var ownedClean = await EnsureOwnedAsync(cluster, ct);
                        if (!ownedClean.IsSuccess)
                            return ownedClean.Error!;
                        var deleted = await _admin.DeleteTargetAsync(deleteDns, deleteName!, secrets, ct);
                        if (!deleted.IsSuccess
                            && deleted.Error is not OwnS3AdminException { IsNotFound: true })
                            return await FailWithJournalAsync(cluster, ShortError(deleted.Error!),
                                deleteInstance, ct);
                    }
                    Bump("conflict");
                    var conflictJournal = await WriteJournalAsync(cluster, "conflict", a, null, ct);
                    return conflictJournal.IsSuccess ? Result.Success() : conflictJournal.Error!;
                }

                return await FailWithJournalAsync(cluster, ShortError(error), a, ct);
            }
        }

        var phase = waiting ? "waiting-join" : "idle";
        var done = await WriteJournalAsync(cluster, phase, null, null, ct);
        return done.IsSuccess ? Result.Success() : done.Error!;
    }

    private async ValueTask<Result> EnsureOwnedAsync(string cluster, CancellationToken ct)
    {
        var owned = await _claims.VerifyAsync(
            cluster, _workerInstance, _time.GetUtcNow().ToUnixTimeSeconds(), ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        return owned.Value ? Result.Success() : Failed("cluster claim is not held");
    }

    private async ValueTask<Result> WriteJournalAsync(
        string cluster, string phase, string? instance, string? lastError, CancellationToken ct)
    {
        var owned = await EnsureOwnedAsync(cluster, ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        return await _claims.WriteJournalAsync(
            cluster, "mesh-governance", phase, _workerInstance,
            _time.GetUtcNow().ToUnixTimeSeconds(), lastError, instance, ct);
    }

    private async ValueTask<Result> FailWithJournalAsync(
        string cluster, string error, string? instance, CancellationToken ct)
    {
        var message = ClusterClaims.Redact(error) ?? "mesh governance failed";
        await WriteJournalAsync(cluster, "failed", instance, message, ct);
        return Result.Failed(new ApplicationException(message));
    }

    private async ValueTask<Result<bool>> FailDenyAsync(
        string cluster, string error, string? instance, CancellationToken ct)
    {
        var failed = await FailWithJournalAsync(cluster, error, instance, ct);
        return Result<bool>.Failed(failed.Error!);
    }

    private static Result<IReadOnlyDictionary<string, PortAllocRecord>> ReadPortAlloc(
        ClusterDomainState state, string cluster)
    {
        var key = PortAlloc.Key(cluster);
        if (!state.Items.TryGetValue(key, out var item))
            return Result<IReadOnlyDictionary<string, PortAllocRecord>>.Success(
                new Dictionary<string, PortAllocRecord>(StringComparer.Ordinal));
        string json;
        try
        {
            json = DomainJson.Decode(item.ValueB64);
        }
        catch (FormatException)
        {
            return new ApplicationException("portalloc value_b64 is invalid");
        }
        return DomainValidation.TryParsePortAlloc(json);
    }

    private static bool IsRunning(string? state)
        => string.Equals(state, "RUNNING", StringComparison.Ordinal);

    private static string ShortError(Exception? error)
        => error is null ? "mesh governance failed" : error.Message;

    private static Result Failed(string message) => Result.Failed(new ApplicationException(message));

    private void Bump(string key)
    {
        lock (_gate)
            _counts[key] = _counts.GetValueOrDefault(key) + 1;
    }

    private sealed class DenyProgress(string epoch)
    {
        public string Epoch { get; } = epoch;
        public int Cursor { get; set; }
        public HashSet<string> Applied { get; } = new(StringComparer.Ordinal);
    }
}
