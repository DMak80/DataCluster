using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// F0–F4: зонд связности и синхронности (arch/s3worker/06-sync-probes.md,
// arch/s3worker/processes/f-sync-probe.md, arch/s3-clusters/03-observation-statuses.md §1–§3).
// Зонд только наблюдает: состав mesh не настраивает и данные не копирует.
// Все чтения/записи/удаления домена — только через канал 3 (SettingsRepository)
// под живым клэймом <C>; обе половины фиксируются одним батчем после успеха.
public sealed class SyncProbeProcess(
    SettingsRepository repository,
    ClusterClaims claims,
    IOwnS3AdminClient admin,
    string perInstallBucket,
    S3WorkerThresholds thresholds,
    string workerInstance,
    TimeProvider? time = null,
    Action? pulse = null,
    TimeSpan? pulsePeriod = null)
{
    private const string ProbeOp = "sync-probe";
    private const string PageBudgetError = "sync-report page budget exceeded";
    private static readonly TimeSpan DefaultPulsePeriod = TimeSpan.FromSeconds(10);

    private readonly SettingsRepository _repository = repository;
    private readonly ClusterClaims _claims = claims;
    private readonly IOwnS3AdminClient _admin = admin;
    private readonly string _perInstallBucket = perInstallBucket;
    private readonly S3WorkerThresholds _thresholds = thresholds;
    private readonly string _workerInstance = workerInstance;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Action? _pulse = pulse;
    private readonly TimeSpan _pulsePeriod = pulsePeriod ?? DefaultPulsePeriod;
    private readonly Dictionary<string, long> _counts = new(StringComparer.Ordinal)
    {
        ["runs-ok"] = 0,
        ["runs-failed"] = 0,
        ["links-ok"] = 0,
        ["links-offline"] = 0,
        ["pairs-synced"] = 0,
        ["pairs-lagging"] = 0,
        ["pairs-diverged"] = 0,
    };
    private readonly object _gate = new();

    public IReadOnlyDictionary<string, long> DrainCounts()
    {
        lock (_gate)
            return new Dictionary<string, long>(_counts, StringComparer.Ordinal);
    }

    public async ValueTask<Result> RunAsync(string cluster, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return Failed("invalid cluster name");

        var nowUnix = _time.GetUtcNow().ToUnixTimeSeconds();
        var probeKey = ProbeRequestKey(cluster);
        var domain = await _repository.ReadDomainAsync(cluster, ct);
        if (!domain.IsSuccess)
            return await FailWithJournalAsync(cluster, null, ShortError(domain.Error!), ct);

        var state = domain.Value;
        var hasRequest = state.Items.ContainsKey(probeKey);
        var interval = Math.Max(1, _thresholds.SyncIntervalSec);
        var fresh = state.Connectivity is not null && state.Sync is not null
                    && nowUnix - state.Connectivity.CheckedUnix < interval
                    && nowUnix - state.Sync.CheckedUnix < interval;
        // F0: свежие оба ключа и нет внеплановой заявки — no-op, журнал не пишется.
        if (fresh && !hasRequest)
            return Result.Success();

        // F1: journal(op=sync-probe, phase=started) под живым клэймом <C>.
        var started = await WriteJournalAsync(cluster, "started", null, ct);
        if (!started.IsSuccess)
            return started.Error!;

        var secrets = state.Secrets;
        if (secrets is null)
            return await FailWithJournalAsync(cluster, state, "cluster secrets are missing", ct);
        if (state.LinksError is not null || state.DenylistError is not null)
        {
            var declarationError = state.LinksError is not null
                ? "links declaration is invalid: " + state.LinksError
                : "denylist declaration is invalid: " + state.DenylistError;
            return await FailWithJournalAsync(cluster, state, declarationError, ct);
        }

        var allocResult = ReadPortAlloc(state, cluster);
        if (!allocResult.IsSuccess)
            return await FailWithJournalAsync(cluster, state, ShortError(allocResult.Error!), ct);
        var alloc = allocResult.Value;

        // Настроенные пары: links минус denylist, не-RUNNING и незакреплённые.
        var denySet = new HashSet<string>(state.Denylist ?? [], StringComparer.Ordinal);
        var running = state.Nodes
            .Where(kv => IsRunning(kv.Value.State) && alloc.ContainsKey(kv.Key))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .ToArray();
        var configured = new SortedSet<(string From, string To)>(PairComparer.Instance);
        foreach (var link in state.Links ?? [])
        {
            var (a, b) = (link.A, link.B);
            if (!state.Nodes.ContainsKey(a) || !state.Nodes.ContainsKey(b))
                continue;
            if (denySet.Contains(a) || denySet.Contains(b))
                continue;
            if (!IsRunning(state.Nodes[a].State) || !IsRunning(state.Nodes[b].State))
                continue;
            if (!alloc.ContainsKey(a) || !alloc.ContainsKey(b))
                continue;
            configured.Add(Ordered(a, b));
        }

        // F2: параллельный ping каждой RUNNING-ноды по её DNS из portalloc.
        var probeResults = await PulseAsync(() => Task.WhenAll(running.Select(async node =>
        {
            var dns = alloc[node.Key].Dns;
            var result = await _admin.ProbeAsync(dns, secrets, ct).ConfigureAwait(false);
            return (Node: node.Key, dns, result);
        }))).ConfigureAwait(false);

        var reachability = new Dictionary<string, Dictionary<string, bool>>(StringComparer.Ordinal);
        var probeDiagnostics = new List<string>();
        foreach (var (node, dns, result) in probeResults)
        {
            var map = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (!result.IsSuccess)
            {
                probeDiagnostics.Add($"{node}: {ShortError(result.Error!)}");
            }
            else
            {
                foreach (var target in result.Value.Targets)
                    map[target.Name] = target.Reachable;
            }
            reachability[node] = map;
        }

        var matrix = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        var totalLinks = 0;
        var okLinks = 0;
        foreach (var (from, to) in configured)
        {
            foreach (var (source, target) in new[] { (from, to), (to, from) })
            {
                if (!matrix.TryGetValue(source, out var row))
                {
                    row = new Dictionary<string, string>(StringComparer.Ordinal);
                    matrix[source] = row;
                }
                var reachable = reachability.TryGetValue(source, out var targets)
                                && targets.TryGetValue(target, out var ok) && ok;
                ((Dictionary<string, string>)row)[target] = reachable ? "ok" : "offline";
                totalLinks++;
                if (reachable)
                {
                    okLinks++;
                    Bump("links-ok");
                }
                else
                {
                    Bump("links-offline");
                }
            }
        }
        var connectivityState = totalLinks == 0 || okLinks == totalLinks
            ? ConnectivityStatus.StateOk
            : okLinks == 0
                ? ConnectivityStatus.StateDown
                : ConnectivityStatus.StateDegraded;
        var connectivityError = probeDiagnostics.Count > 0
            ? ClusterClaims.Redact(string.Join("; ", probeDiagnostics))
            : null;

        // F3: постраничная сверка sync-report и при расхождении — diff листингов S3-грани.
        var pairs = new List<SyncPairDiff>();
        var syncErrors = new List<string>();
        var hasDiverged = false;
        var hasLagging = false;
        foreach (var (from, to) in configured)
        {
            var verified = await PulseAsync(() => ComparePairAsync(
                alloc[from].Dns, alloc[to].Dns, from, to, secrets, ct).AsTask()).ConfigureAwait(false);
            if (!verified.IsSuccess)
            {
                hasLagging = true;
                syncErrors.Add($"{from}->{to}: {ShortError(verified.Error!)}");
                Bump("pairs-lagging");
                continue;
            }
            pairs.Add(verified.Value.Diff);
            switch (verified.Value.State)
            {
                case SyncStatus.StateSynced:
                    Bump("pairs-synced");
                    break;
                case SyncStatus.StateLagging:
                    hasLagging = true;
                    Bump("pairs-lagging");
                    break;
                default:
                    hasDiverged = true;
                    Bump("pairs-diverged");
                    break;
            }
        }
        var syncState = hasDiverged ? SyncStatus.StateDiverged
            : hasLagging || syncErrors.Count > 0 ? SyncStatus.StateLagging
            : SyncStatus.StateSynced;
        var syncError = syncErrors.Count > 0 ? ClusterClaims.Redact(string.Join("; ", syncErrors)) : null;

        // F4: обе половины с новым checked_unix — одним батчем только после успеха.
        var checkedUnix = nowUnix;
        var connectivity = new ConnectivityStatus(
            connectivityState, checkedUnix,
            matrix,
            connectivityError);
        var sync = new SyncStatus(syncState, checkedUnix, pairs, syncError);

        var owned = await EnsureOwnedAsync(cluster, ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        var written = await _repository.WriteObjectsAsync(
            [(ConnectivityKey(cluster), connectivity), (SyncKey(cluster), sync)], ct);
        if (!written.IsSuccess)
            return await FailWithJournalAsync(cluster, state, ShortError(written.Error!), ct);

        // Живая сверка клэйма перед удалением заявки (F4, канал 3).
        var ownedDelete = await EnsureOwnedAsync(cluster, ct);
        if (!ownedDelete.IsSuccess)
        {
            // Обе половины уже атомарно зафиксированы: потеря клэйма не откатывает
            // статусы к старому снапшоту и не считается провалом прохода.
            Bump("runs-ok");
            return ownedDelete.Error!;
        }
        if (hasRequest)
        {
            var deleted = await DeleteProbeRequestAsync(cluster, probeKey, ct);
            if (!deleted.IsSuccess)
            {
                // Заявка сносится ПОСЛЕ успешной фиксации обеих половин (F4);
                // отказ удаления не откатывает статусы и не считается провалом прохода,
                // заявка переживёт до следующего тика.
                await WriteJournalAsync(cluster, "probed", ShortError(deleted.Error!), ct)
                    .ConfigureAwait(false);
                Bump("runs-ok");
                return Result.Success();
            }
        }

        var probed = await WriteJournalAsync(cluster, "probed", null, ct);
        if (!probed.IsSuccess)
            return probed.Error!;
        Bump("runs-ok");
        return Result.Success();
    }

    private async ValueTask<Result> DeleteProbeRequestAsync(
        string cluster, string probeKey, CancellationToken ct)
    {
        Result last = Result.Failed(new ApplicationException("probe request delete failed"));
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var owned = await EnsureOwnedAsync(cluster, ct).ConfigureAwait(false);
            if (!owned.IsSuccess)
                return owned.Error!;
            var deleted = await _repository.DeleteAsync([probeKey], ct).ConfigureAwait(false);
            if (deleted.IsSuccess)
                return deleted;
            last = deleted.Error!;
            if (ct.IsCancellationRequested)
                break;
        }
        return last;
    }

    // Пульс активности вокруг длинных внешних S3-операций зонда
    // (arch/s3worker/08-operability.md §3, по образцу SnapshotExporter.PulseAsync).
    private async Task<T> PulseAsync<T>(Func<Task<T>> call)
    {
        // Первый pulse — сразу при входе в длинную операцию, затем по таймеру.
        PulseOnce();
        using var timer = _pulse is null
            ? null
            : new Timer(_ => PulseOnce(), null, _pulsePeriod, _pulsePeriod);
        return await call().ConfigureAwait(false);
    }

    private void PulseOnce()
    {
        if (_pulse is null)
            return;
        try
        {
            _pulse();
        }
        catch (Exception)
        {
            // Пульс — канал активности цикла, не должен ронять зонд.
        }
    }

    private async ValueTask<Result<PairComparison>> ComparePairAsync(
        string fromDns, string toDns, string from, string to,
        ClusterSecrets secrets, CancellationToken ct)
    {
        var budget = Math.Max(1, _thresholds.SyncMaxPages);
        string? marker = null;
        var pages = 0;
        var mismatch = false;
        var errors = new List<string>();
        while (true)
        {
            if (pages >= budget)
            {
                errors.Add(PageBudgetError);
                break;
            }
            var left = await _admin.SyncReportAsync(fromDns, _perInstallBucket, marker, secrets, ct)
                .ConfigureAwait(false);
            var right = await _admin.SyncReportAsync(toDns, _perInstallBucket, marker, secrets, ct)
                .ConfigureAwait(false);
            if (!left.IsSuccess || !right.IsSuccess)
            {
                errors.Add(ShortError(left.IsSuccess ? right.Error! : left.Error!));
                break;
            }
            var a = left.Value;
            var b = right.Value;
            if (!string.Equals(a.AggregateHash, b.AggregateHash, StringComparison.Ordinal)
                || a.Count != b.Count
                || !string.Equals(a.NextMarker, b.NextMarker, StringComparison.Ordinal))
            {
                mismatch = true;
                break;
            }
            pages++;
            marker = a.NextMarker;
            if (string.IsNullOrEmpty(marker))
                break;
        }

        if (errors.Count > 0)
            return Result<PairComparison>.Failed(new ApplicationException(string.Join("; ", errors)));

        if (!mismatch)
            return Result<PairComparison>.Success(new PairComparison(
                new SyncPairDiff(from, to, 0, 0), SyncStatus.StateSynced));

        // Страницы разошлись: количественный diff листингов и лаг приёмника из статуса.
        var fromListing = await _admin.ListBucketEntriesAsync(fromDns, _perInstallBucket, secrets, ct)
            .ConfigureAwait(false);
        var toListing = await _admin.ListBucketEntriesAsync(toDns, _perInstallBucket, secrets, ct)
            .ConfigureAwait(false);
        if (!fromListing.IsSuccess || !toListing.IsSuccess)
            return Result<PairComparison>.Failed(new ApplicationException(
                ShortError(fromListing.IsSuccess ? toListing.Error! : fromListing.Error!)));

        var fromMap = toDictionary(fromListing.Value);
        var toMap = toDictionary(toListing.Value);
        var missing = 0L;
        var extra = 0L;
        var lagBytes = 0L;
        foreach (var (key, entry) in fromMap)
        {
            if (!toMap.TryGetValue(key, out var other)
                || !string.Equals(other.Key, entry.Key, StringComparison.Ordinal)
                || other.ModTimeUnixMs != entry.ModTimeUnixMs)
            {
                missing++;
                lagBytes += entry.Size;
            }
        }
        foreach (var (key, entry) in toMap)
        {
            if (!fromMap.TryGetValue(key, out var other)
                || !string.Equals(other.Key, entry.Key, StringComparison.Ordinal)
                || other.ModTimeUnixMs != entry.ModTimeUnixMs)
            {
                extra++;
            }
        }

        long? lagObjects = null;
        var hasProgress = false;
        var status = await _admin.StatusAsync(toDns, secrets, ct).ConfigureAwait(false);
        if (status.IsSuccess)
        {
            var neighbor = status.Value.Neighbors.FirstOrDefault(n =>
                string.Equals(n.Name, from, StringComparison.Ordinal));
            if (neighbor is not null)
            {
                lagObjects = neighbor.FetchQueueDepth;
                hasProgress = neighbor.FetchQueueDepth > 0 || neighbor.FetchLagSeconds > 0;
            }
        }

        var state = missing == 0 && extra == 0
            ? SyncStatus.StateSynced
            : hasProgress ? SyncStatus.StateLagging : SyncStatus.StateDiverged;
        return Result<PairComparison>.Success(new PairComparison(
            new SyncPairDiff(from, to, missing, extra, lagBytes, lagObjects), state));
    }

    private static Dictionary<(string Key, long ModTimeUnixMs), BucketEntry> toDictionary(
        IReadOnlyList<BucketEntry> entries)
    {
        var map = new Dictionary<(string, long), BucketEntry>(entries.Count);
        foreach (var entry in entries)
            map[(entry.Key, entry.ModTimeUnixMs)] = entry;
        return map;
    }

    private async ValueTask<Result> FailWithJournalAsync(
        string cluster, ClusterDomainState? state, string error, CancellationToken ct)
    {
        var message = ClusterClaims.Redact(error) ?? "sync probe failed";
        // При отказе отсутствующие ключи не создаются; в существующие кладётся
        // только диагностическое поле с сохранением последнего достоверного агрегата.
        if (state is not null && (state.Connectivity is not null || state.Sync is not null))
        {
            var owned = await EnsureOwnedAsync(cluster, ct);
            if (owned.IsSuccess)
            {
                if (state.Connectivity is not null)
                {
                    await _repository.WriteObjectsAsync(
                        [(ConnectivityKey(cluster), state.Connectivity with { ProbeError = message })], ct)
                        .ConfigureAwait(false);
                }
                if (state.Sync is not null)
                {
                    await _repository.WriteObjectsAsync(
                        [(SyncKey(cluster), state.Sync with { LastError = message })], ct)
                        .ConfigureAwait(false);
                }
            }
        }
        await WriteJournalAsync(cluster, "probe-failed", message, ct).ConfigureAwait(false);
        Bump("runs-failed");
        return Result.Failed(new ApplicationException(message));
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
        string cluster, string phase, string? lastError, CancellationToken ct)
    {
        var owned = await EnsureOwnedAsync(cluster, ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        return await _claims.WriteJournalAsync(
            cluster, ProbeOp, phase, _workerInstance,
            _time.GetUtcNow().ToUnixTimeSeconds(), lastError, null, ct);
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

    private static string ProbeRequestKey(string cluster) => $"/s3worker/probes/{cluster}";
    private static string ConnectivityKey(string cluster) => $"/s3/clusters/{cluster}/connectivity";
    private static string SyncKey(string cluster) => $"/s3/clusters/{cluster}/sync";
    private static bool IsRunning(string? state)
        => string.Equals(state, "RUNNING", StringComparison.Ordinal);
    private static string ShortError(Exception? error)
        => error is null ? "sync probe failed" : error.Message;
    private static Result Failed(string message) => Result.Failed(new ApplicationException(message));

    private static (string From, string To) Ordered(string a, string b)
        => StringComparer.Ordinal.Compare(a, b) <= 0 ? (a, b) : (b, a);

    private void Bump(string key)
    {
        lock (_gate)
            _counts[key] = _counts.GetValueOrDefault(key) + 1;
    }

    private sealed class PairComparer : IComparer<(string From, string To)>
    {
        public static readonly PairComparer Instance = new();
        public int Compare((string From, string To) x, (string From, string To) y)
        {
            var byFrom = StringComparer.Ordinal.Compare(x.From, y.From);
            return byFrom != 0 ? byFrom : StringComparer.Ordinal.Compare(x.To, y.To);
        }
    }

    private sealed record PairComparison(SyncPairDiff Diff, string State);
}
