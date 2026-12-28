using System.Globalization;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;

namespace DataCluster.S3Worker.Core;

// Автомат C: надзор инстансов Active-кластера (arch/s3worker/processes/c-node-supervisor.md,
// arch/s3worker/02-cluster-lifecycle.md §4): одно пересоздание за тик на фиксированном
// placed_on с сохранением volume, зрячая health-проба, трек молчания first_seen,
// сбор usage по гейту HealthIntervalSec, лестница восстановления адреса.
// Все чтения и записи домена — только через канал 3 (/api/s3worker/*).
public sealed class NodeSupervisor
{
    public const string Op = "supervise";
    private const string SilenceTrackPhase = "silence-track";
    private const string UsagePath = "/admin/storage";

    private readonly SettingsRepository _repository;
    private readonly ClusterClaims _claims;
    private readonly DockerNodeGateway _gateway;
    private readonly PortAlloc _portAlloc;
    private readonly IClusterSecretsProvider _secretsProvider;
    private readonly S3WorkerThresholds _thresholds;
    private readonly string _workerInstance;
    private readonly TimeProvider _time;
    private readonly HttpClient _usage;
    private readonly bool _ownsUsage;
    private readonly Func<bool> _recreateBudget;
    private readonly object _phasesLock = new();
    private readonly Dictionary<string, long> _phases = new(StringComparer.Ordinal);

    public NodeSupervisor(
        SettingsRepository repository,
        ClusterClaims claims,
        DockerNodeGateway gateway,
        PortAlloc portAlloc,
        IClusterSecretsProvider secretsProvider,
        S3WorkerThresholds thresholds,
        string workerInstance,
        TimeProvider? time = null,
        HttpClient? usageHttpClient = null,
        Func<bool>? recreateBudget = null)
    {
        _repository = repository;
        _claims = claims;
        _gateway = gateway;
        _portAlloc = portAlloc;
        _secretsProvider = secretsProvider;
        _thresholds = thresholds;
        _workerInstance = workerInstance;
        _time = time ?? TimeProvider.System;
        _ownsUsage = usageHttpClient is null;
        _usage = usageHttpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) };
        _recreateBudget = recreateBudget ?? (() => true);
    }

    // Накопленные фазы надзора за время жизни; DrainPhaseCounts сбрасывает счётчики
    // после переноса в метрики тика (ReconcileLoop).
    public IReadOnlyDictionary<string, long> PhaseCounts
    {
        get { lock (_phasesLock) return new Dictionary<string, long>(_phases, StringComparer.Ordinal); }
    }

    public IReadOnlyDictionary<string, long> DrainPhaseCounts()
    {
        lock (_phasesLock)
        {
            var snapshot = new Dictionary<string, long>(_phases, StringComparer.Ordinal);
            _phases.Clear();
            return snapshot;
        }
    }

    public ValueTask<Result> RunAsync(string cluster, CancellationToken ct)
        => RunAsync(cluster, null, ct);

    public async ValueTask<Result> RunAsync(
        string cluster, ClusterDomainState? cached, CancellationToken ct)
    {
        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        if (cached is null)
        {
            var read = await _repository.ReadDomainAsync(cluster, ct);
            if (!read.IsSuccess)
                return read.Error!;
            cached = read.Value;
        }

        if (cached.Config is null || cached.ConfigError is not null
            || cached.Config.State is ClusterConfig.StateNotInitialized or ClusterConfig.StateToRemove)
            return Result.Success();

        var trackResult = await ReadSilenceTrackAsync(cluster, ct);
        if (!trackResult.IsSuccess)
            return trackResult.Error!;
        var track = trackResult.Value;

        // Положительный docker-факт: список успешно прочитан со всех хостов.
        // Отказ листинга — «слепая инспекция»: ошибка тика без пересозданий
        // и без изменения состояний инстансов.
        var listed = await _gateway.ListNodeObjectsAsync(cluster, ct);
        if (!listed.IsSuccess)
        {
            Count("blind");
            await JournalAsync(cluster, "blind-inspect", now, listed.Error!.Message, track, ct);
            return listed.Error!;
        }

        var containers = listed.Value
            .Where(obj => obj.Kind == DockerNodeObjectKind.Container)
            .ToDictionary(obj => obj.Name, obj => obj.State, StringComparer.Ordinal);

        var instances = cached.Nodes.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        var recreated = false;
        var blind = false;
        var notes = new TickNotes();
        string? contourNetwork = null;

        foreach (var instance in instances)
        {
            var node = cached.Nodes[instance];
            if (node.State is "TO_REMOVE" or "REMOVING" or "NOT_INITIALIZED")
                continue;

            var dns = DockerNodeGateway.DnsName(cluster, instance);
            var isForeignProvisioning = node.State == "PROVISIONING";

            // Лестница восстановления адреса — до любых деструктивных действий.
            var address = await RecoverAddressAsync(cluster, instance, node, now, ct, notes, track);
            if (!address.IsSuccess)
                return address.Error!;

            containers.TryGetValue(dns, out var containerState);
            var positiveMissing = containerState is null;
            var positiveStopped = containerState is not null
                && !string.Equals(containerState, "running", StringComparison.OrdinalIgnoreCase);

            var limitsDivergence = false;
            if (!positiveMissing && !isForeignProvisioning && !string.IsNullOrWhiteSpace(node.PlacedOn))
            {
                var inspected = await _gateway.InspectResourcesAsync(node.PlacedOn, dns, ct);
                if (!inspected.IsSuccess)
                {
                    blind = true;
                    notes.Phase = "blind-inspect";
                    notes.Error = inspected.Error!.Message;
                    Count("blind");
                    continue;
                }
                limitsDivergence = Diverges(inspected.Value, node.Resources);
            }

            var needsRecreate = !isForeignProvisioning && !recreated
                && (positiveMissing || positiveStopped || limitsDivergence);
            if (needsRecreate)
            {
                if (!_recreateBudget())
                {
                    Count("recreate-deferred");
                    notes.Phase = "recreate-deferred";
                    notes.Error = "recreate budget exhausted";
                    continue;
                }

                var secrets = await SecretsAvailableAsync(cluster, cached, now, ct);
                if (!secrets.IsSuccess)
                    return secrets.Error!;
                if (!secrets.Value)
                {
                    // Диагностика без значений секретов и без тихой перегенерации.
                    Count("secrets-deferred");
                    notes.Phase = "secrets-deferred";
                    await JournalAsync(cluster, notes.Phase, now, "secrets deferred", track, ct);
                    continue;
                }

                var owned = await EnsureOwnedAsync(cluster, ct);
                if (!owned.IsSuccess)
                    return owned;

                var stateWritten = await _repository.WriteObjectsAsync(
                    [($"/s3/clusters/{cluster}/nodes/{instance}/state", "PROVISIONING")], ct);
                if (!stateWritten.IsSuccess)
                    return stateWritten.Error!;
                if (string.IsNullOrWhiteSpace(node.PlacedOn))
                    return new ApplicationException($"placed_on is absent for {cluster}/{instance}");

                if (contourNetwork is null)
                {
                    var network = await _gateway.ResolveContourNetworkAsync(_workerInstance, ct);
                    if (!network.IsSuccess)
                        return network.Error!;
                    contourNetwork = network.Value;
                }
                var beforeDocker = await JournalAsync(
                    cluster, $"recreating-{instance}", now, null, track, ct);
                if (!beforeDocker.IsSuccess)
                    return beforeDocker.Error!;

                var attempt = await _gateway.RecreateNodeAsync(
                    node.PlacedOn, cluster, instance, node.Resources!, contourNetwork, ct);
                if (!attempt.IsSuccess)
                {
                    await JournalAsync(cluster, "recreate-failed", now, attempt.Error!.Message, track, ct);
                    return attempt.Error!;
                }
                Count("recreated");
                recreated = true;
                notes.Phase = $"recreated-{instance}";
                continue; // В RUNNING переведёт следующий цикл по health-пробе.
            }

            var probe = await _gateway.ProbeHealthAsync(dns, ct);
            if (!probe.IsSuccess)
            {
                blind = true;
                notes.Phase = "health-probe-unavailable";
                notes.Error = probe.Error!.Message;
                Count("blind");
                continue;
            }

            if (probe.Value)
            {
                track.Remove(instance);
                if (node.State is "UNREACHABLE" or "PROVISIONING")
                {
                    var owned = await EnsureOwnedAsync(cluster, ct);
                    if (!owned.IsSuccess)
                        return owned;
                    var written = await _repository.WriteObjectsAsync(
                        [($"/s3/clusters/{cluster}/nodes/{instance}/state", "RUNNING")], ct);
                    if (!written.IsSuccess)
                        return written.Error!;
                    Count("running");
                    notes.Phase = $"running-{instance}";
                }
                await CollectUsageAsync(cluster, instance, dns, node, now, ct, notes, track);
            }
            else
            {
                var firstSeen = track.GetValueOrDefault(instance, now);
                track[instance] = firstSeen;
                Count("silence");
                if (!isForeignProvisioning && node.State != "UNREACHABLE"
                    && now - firstSeen > _thresholds.NodeDeadSec)
                {
                    var owned = await EnsureOwnedAsync(cluster, ct);
                    if (!owned.IsSuccess)
                        return owned;
                    var written = await _repository.WriteObjectsAsync(
                        [($"/s3/clusters/{cluster}/nodes/{instance}/state", "UNREACHABLE")], ct);
                    if (!written.IsSuccess)
                        return written.Error!;
                    Count("unreachable");
                    notes.Phase = $"unreachable-{instance}";
                }
                else if (notes.Phase is null)
                {
                    notes.Phase = SilenceTrackPhase;
                }
            }
        }

        // Стационарная запись трека молчания (updated_unix = min(first_seen),
        // снимается успешной пробой) сохраняется при любой фазе/warning тика.
        if (track.Count > 0)
            await JournalAsync(cluster, notes.Phase ?? SilenceTrackPhase, now, notes.Error, track, ct);
        else if (notes.Phase is not null)
            await JournalAsync(cluster, notes.Phase, now, notes.Error, track, ct);

        return blind
            ? new ApplicationException("blind docker inspection or health probe")
            : Result.Success();
    }

    // Лестница: чтение закрепления → portalloc под глобальным клэймом →
    // реконструкция из inspect живого контейнера → ошибка тика.
    private async ValueTask<Result> RecoverAddressAsync(
        string cluster, string instance, NodeDomainState node, long now, CancellationToken ct,
        TickNotes notes, IReadOnlyDictionary<string, long> track)
    {
        var existing = await _portAlloc.GetDnsAsync(cluster, instance, ct);
        if (existing.IsSuccess)
            return Result.Success();

        var ownedBeforeAlloc = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeAlloc.IsSuccess)
            return ownedBeforeAlloc;
        var ensured = await _portAlloc.EnsureAsync(cluster, [instance], now, ct);
        if (ensured.IsSuccess)
        {
            Count("address-recovery");
            notes.Phase = "address-recovered-portalloc";
            return Result.Success();
        }

        if (!string.IsNullOrWhiteSpace(node.PlacedOn))
        {
            var engine = _gateway.EngineFor(node.PlacedOn);
            if (engine.IsSuccess)
            {
                var dns = DockerNodeGateway.DnsName(cluster, instance);
                var inspect = await engine.Value.InspectContainerAsync(dns, ct);
                if (inspect.IsSuccess && IsAddressReconstructible(inspect.Value, dns))
                {
                    // Реконструкция из inspect — под глобальным клэймом portalloc
                    // с повторной сверкой владения и слиянием с существующими
                    // закреплениями (put-if-absent для найденного инстанса).
                    var locked = await _claims.AcquireKeyAsync(
                        ClusterClaims.PortAllocLockKey, _workerInstance, now, ct);
                    if (!locked.IsSuccess)
                        return locked.Error!;
                    if (locked.Value is not (LeaderDecision.Acquired or LeaderDecision.Renewed))
                        return new ApplicationException("portalloc lock is not held by this worker");
                    try
                    {
                        var key = PortAlloc.Key(cluster);
                        var current = await ReadPortAllocRecordsAsync(key, ct);
                        if (!current.IsSuccess)
                            return current.Error!;
                        var merged = current.Value;
                        if (!merged.TryGetValue(instance, out var record)
                            || record.Dns != dns || record.S3 != DockerNodeGateway.S3Port)
                        {
                            merged[instance] = new PortAllocRecord(dns, DockerNodeGateway.S3Port);
                            var ownedLock = await _claims.VerifyKeyAsync(
                                ClusterClaims.PortAllocLockKey, _workerInstance, now, ct);
                            if (!ownedLock.IsSuccess)
                                return ownedLock.Error!;
                            if (!ownedLock.Value)
                                return new ApplicationException("portalloc lock is not held by this worker");
                            var ownedCluster = await EnsureOwnedAsync(cluster, ct);
                            if (!ownedCluster.IsSuccess)
                                return ownedCluster;
                            var written = await _repository.WriteObjectsAsync([(key, merged)], ct);
                            if (!written.IsSuccess)
                                return written.Error!;
                        }
                        Count("address-recovery");
                        notes.Phase = "address-recovered-inspect";
                        return Result.Success();
                    }
                    finally
                    {
                        await _claims.ReleaseKeyAsync(
                            ClusterClaims.PortAllocLockKey, _workerInstance, CancellationToken.None);
                    }
                }
            }
        }

        Count("address-recovery-failed");
        notes.Phase = "address-recovery-failed";
        notes.Error = $"cannot recover address for {cluster}/{instance}: alloc={ensured.Error?.Message}";
        await JournalAsync(cluster, notes.Phase, now, notes.Error, track, ct);
        return new ApplicationException(notes.Error);
    }

    private async ValueTask<Result<Dictionary<string, PortAllocRecord>>> ReadPortAllocRecordsAsync(
        string key, CancellationToken ct)
    {
        var raw = await _repository.ReadRawAsync([key], ct);
        if (!raw.IsSuccess)
            return raw.Error!;
        if (!raw.Value.TryGetValue(key, out var item))
            return Result<Dictionary<string, PortAllocRecord>>.Success(
                new Dictionary<string, PortAllocRecord>(StringComparer.Ordinal));
        try
        {
            var parsed = DomainValidation.TryParsePortAlloc(DomainJson.Decode(item.ValueB64));
            return parsed.IsSuccess
                ? Result<Dictionary<string, PortAllocRecord>>.Success(
                    new Dictionary<string, PortAllocRecord>(parsed.Value, StringComparer.Ordinal))
                : parsed.Error!;
        }
        catch (FormatException e)
        {
            return new ApplicationException("portalloc value_b64 is invalid", e);
        }
    }

    private static bool IsAddressReconstructible(DockerContainerInspect inspect, string dns)
    {
        var hostMatches = string.Equals(inspect.Hostname, dns, StringComparison.Ordinal)
            || inspect.Aliases.Contains(dns, StringComparer.Ordinal);
        var portOk = inspect.Ports.Length == 0
            || inspect.Ports.Any(p => p.ContainerPort == DockerNodeGateway.S3Port);
        return hostMatches && portOk;
    }

    private async ValueTask<Result<bool>> SecretsAvailableAsync(
        string cluster, ClusterDomainState domain, long now, CancellationToken ct)
    {
        if (domain.SecretsError is not null || domain.Secrets is null)
            return Result<bool>.Success(false);
        var read = await _secretsProvider.TryReadAsync(cluster, ct);
        if (!read.IsSuccess)
            return read.Error!;
        return Result<bool>.Success(read.Value is not null);
    }

    // Сбор usage по гейту HealthIntervalSec; ошибка платформенной грани — warning,
    // тик не фейлит и состояния инстансов не меняет.
    private async ValueTask CollectUsageAsync(
        string cluster, string instance, string dns, NodeDomainState node, long now,
        CancellationToken ct, TickNotes notes, IReadOnlyDictionary<string, long> track)
    {
        if (node.Usage is not null && now - node.Usage.UpdatedUnix < _thresholds.HealthIntervalSec)
            return;

        try
        {
            using var response = await _usage.GetAsync(
                $"http://{dns}:{DockerNodeGateway.S3Port}{UsagePath}",
                HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                await WarnUsage(cluster, now, "usage endpoint rejected", ct, notes, track);
                return;
            }
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!TryParseUsage(body, now, out var usage))
            {
                await WarnUsage(cluster, now, "usage response invalid", ct, notes, track);
                return;
            }
            var owned = await EnsureOwnedAsync(cluster, ct);
            if (!owned.IsSuccess)
                return;
            var written = await _repository.WriteObjectsAsync(
                [($"/s3/clusters/{cluster}/nodes/{instance}/usage", usage)], ct);
            if (!written.IsSuccess)
                await WarnUsage(cluster, now, "usage write failed", ct, notes, track);
            else
                Count("usage");
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            await WarnUsage(cluster, now, "usage endpoint unavailable", ct, notes, track);
        }
    }

    private async ValueTask WarnUsage(
        string cluster, long now, string message, CancellationToken ct,
        TickNotes notes, IReadOnlyDictionary<string, long> track)
    {
        Count("usage-warning");
        notes.Phase = "usage-unavailable";
        notes.Error = message;
        var owned = await EnsureOwnedAsync(cluster, ct);
        if (owned.IsSuccess)
            await JournalAsync(cluster, "usage-unavailable", now, message, track, ct);
    }

    private static bool TryParseUsage(string json, long now, out NodeUsage? usage)
    {
        usage = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;
            var used = ReadBytes(root, "used_bytes", "usedBytes", "used");
            var total = ReadBytes(root, "total_bytes", "totalBytes", "total");
            if (used is null || total is null || used < 0 || total < 0)
                return false;
            usage = new NodeUsage(used.Value, total.Value, now);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static long? ReadBytes(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (root.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt64(out var number))
                return number;
        }
        return null;
    }

    private static bool Diverges(NodeLimits? limits, NodeResources? declared)
    {
        if (limits is null || declared is null)
            return false;
        var diverged = false;
        if (decimal.TryParse(declared.Cpu, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var cpu))
        {
            var expectedNano = (long)Math.Round((double)cpu * 1_000_000_000d, MidpointRounding.AwayFromZero);
            diverged = limits.NanoCpus != 0 && limits.NanoCpus != expectedNano;
        }
        if (DomainValidation.IsValidGiB(declared.Mem))
        {
            var memGi = ulong.Parse(declared.Mem[..^2], CultureInfo.InvariantCulture);
            var expectedMem = (long)(memGi * 1024UL * 1024UL * 1024UL);
            diverged |= limits.MemoryBytes != 0 && limits.MemoryBytes != expectedMem;
        }
        return diverged;
    }

    private async ValueTask<Result<Dictionary<string, long>>> ReadSilenceTrackAsync(
        string cluster, CancellationToken ct)
    {
        var item = await _repository.ReadModRevisionAsync(ClusterClaims.WorkKey(cluster), ct);
        if (!item.IsSuccess)
            return item.Error!;
        var empty = new Dictionary<string, long>(StringComparer.Ordinal);
        if (item.Value is null)
            return Result<Dictionary<string, long>>.Success(empty);
        try
        {
            var journal = DomainValidation.TryParseWorkJournal(DomainJson.Decode(item.Value.ValueB64));
            // Трек стационарен и живёт в last_error при любой фазе журнала надзора.
            if (!journal.IsSuccess || journal.Value.Op != Op || journal.Value.LastError is null)
                return Result<Dictionary<string, long>>.Success(empty);
            using var doc = JsonDocument.Parse(journal.Value.LastError);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return Result<Dictionary<string, long>>.Success(empty);
            var element = doc.RootElement.TryGetProperty("track", out var nested)
                ? nested
                : doc.RootElement;
            var parsed = DomainJson.TryParse<Dictionary<string, long>>(element.GetRawText());
            return Result<Dictionary<string, long>>.Success(
                parsed.IsSuccess ? parsed.Value : empty);
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return Result<Dictionary<string, long>>.Success(empty);
        }
    }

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

    private ValueTask<Result> JournalAsync(
        string cluster, string phase, long now, string? lastError,
        IReadOnlyDictionary<string, long> track, CancellationToken ct)
    {
        // Стационарный трек first_seen сохраняется при любой фазе/warning тика:
        // updated_unix = min(first_seen), снимается успешной health-пробой.
        var updatedUnix = track.Count == 0 ? now : track.Values.Min();
        var payload = track.Count == 0
            ? lastError
            : DomainJson.Canonical(new SilenceEnvelope(track, lastError));
        return _claims.WriteJournalAsync(
            cluster, Op, phase, _workerInstance, updatedUnix, payload, ct: ct);
    }

    private void Count(string phase)
    {
        lock (_phasesLock)
            _phases[phase] = _phases.GetValueOrDefault(phase) + 1;
    }

    private sealed class TickNotes
    {
        public string? Phase { get; set; }
        public string? Error { get; set; }
    }

    private sealed record SilenceEnvelope(
        [property: System.Text.Json.Serialization.JsonPropertyName("track")]
        IReadOnlyDictionary<string, long> Track,
        [property: System.Text.Json.Serialization.JsonPropertyName("warning")]
        string? Warning);
}
