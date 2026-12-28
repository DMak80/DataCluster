using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// H0–H5: rolling-ротация клиентских кредов по заявке /s3worker/rotations/<C>
// (arch/s3worker/processes/h-credentials-rotator.md, 04-security.md §4).
// Все чтения/записи/удаления домена — только через канал 3 (SettingsRepository),
// живая сверка клэйма <C> перед каждой мутацией, journal op=rotate-secrets,
// явный отзыв клэйма в H5. Диагностика не содержит секретов и PEM.
public sealed class CredentialsRotator
{
    private const string Op = "rotate-secrets";
    private const string StateRunning = "RUNNING";
    private const string StateProvisioning = "PROVISIONING";
    private const string StateNotInitialized = "NOT_INITIALIZED";
    private const string StateToRemove = "TO_REMOVE";
    private const string StateRemoving = "REMOVING";

    private const string RootUserEnv = "OWNS3_ROOT_USER";
    private const string RootPasswordEnv = "OWNS3_ROOT_PASSWORD";
    private const string AccessKeyPrefix = "OWNS3_ACCESS_KEYS__";

    private readonly SettingsRepository _repository;
    private readonly ClusterClaims _claims;
    private readonly DockerNodeGateway _gateway;
    private readonly PortAlloc _portAlloc;
    private readonly PkiStore _pki;
    private readonly IClusterSecretsProvider _secrets;
    private readonly string _workerInstance;
    private readonly TimeProvider _time;

    public CredentialsRotator(
        SettingsRepository repository,
        ClusterClaims claims,
        DockerNodeGateway gateway,
        PortAlloc portAlloc,
        PkiStore pki,
        IClusterSecretsProvider secrets,
        string workerInstance,
        TimeProvider? time = null)
    {
        _repository = repository;
        _claims = claims;
        _gateway = gateway;
        _portAlloc = portAlloc;
        _pki = pki;
        _secrets = secrets;
        _workerInstance = workerInstance;
        _time = time ?? TimeProvider.System;
    }

    public async ValueTask<Result> RunAsync(string cluster, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return Failed("invalid cluster name");

        // H0: заявки нет — no-op, журнал не пишется.
        var requestKey = $"/s3worker/rotations/{cluster}";
        var request = await _repository.ReadModRevisionAsync(requestKey, ct);
        if (!request.IsSuccess)
            return request.Error!;
        if (request.Value is null)
            return Result.Success();

        // H2: маркер однократности перевыпуска в журнале (reissued / rotated-* / done).
        // Фазы ДО решения о перевыпуске не пишутся, чтобы не затёрть маркер.
        var journal = await ReadJournalAsync(cluster, ct);
        if (!journal.IsSuccess)
            return journal.Error!;
        var alreadyReissued = journal.Value is not null
            && IsReissueMarker(journal.Value);

        // H1: чтение secrets без тихой перегенерации; значения не попадают в журнал.
        var secretsResult = await _secrets.TryReadAsync(cluster, ct);
        if (!secretsResult.IsSuccess)
            return await RejectAsync(cluster, null, "invalid-secrets",
                ShortError(secretsResult.Error), ct);
        var secrets = secretsResult.Value;
        if (secrets is null || !DomainValidation.IsCanonicalSecrets(secrets))
            return await RejectAsync(cluster, null, "invalid-secrets",
                "cluster secrets are invalid or incomplete", ct);

        // H3: однократный перевыпуск по mod_revision и journal reissued.
        if (!alreadyReissued)
        {
            if (_secrets is not ClusterSecretsStore store)
                return await RejectAsync(cluster, null, "failed",
                    "secret provider does not support rotation", ct);
            // Живая сверка клэйма <C> непосредственно перед заменой secrets
            // (h-credentials-rotator.md:39-40: все мутации только под живым клэймом).
            var ownedBeforeRotate = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeRotate.IsSuccess)
                return ownedBeforeRotate.Error!;
            var rotated = await store.RotateAsync(cluster, ct);
            if (!rotated.IsSuccess)
                return await WaitAsync(cluster, "waiting-secrets", null,
                    ShortError(rotated.Error), ct);
            secrets = rotated.Value;
            if (secrets is null || !DomainValidation.IsCanonicalSecrets(secrets))
                return await RejectAsync(cluster, null, "invalid-secrets",
                    "cluster secrets are invalid or incomplete", ct);
            var marked = await JournalAsync(cluster, "reissued", null, null, ct);
            if (!marked.IsSuccess)
                return marked.Error!;
        }

        // H4: обход инстансов по Ordinal, по одному пересозданию за тик.
        var domain = await _repository.ReadDomainAsync(cluster, ct);
        if (!domain.IsSuccess)
            return domain.Error!;
        var instances = domain.Value.Nodes.Keys
            .Where(name => !IsOneOf(domain.Value.Nodes[name].State,
                StateNotInitialized, StateToRemove, StateRemoving))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        foreach (var instance in instances)
        {
            var node = domain.Value.Nodes[instance];
            if (node.PlacementError is not null || node.ResourcesError is not null
                || node.StateError is not null)
                return await RejectAsync(cluster, instance, "rejected",
                    "invalid domain node value", ct);
            if (node.Resources is null || !DomainValidation.IsValidResources(node.Resources))
                return await RejectAsync(cluster, instance, "rejected",
                    "invalid node resources", ct);

            var host = !string.IsNullOrWhiteSpace(node.PlacedOn)
                ? node.PlacedOn
                : _gateway.EffectiveOptions().Hosts.FirstOrDefault()?.Name;
            if (string.IsNullOrWhiteSpace(host))
                return await RejectAsync(cluster, instance, "waiting-placement",
                    "node placement is absent", ct);
            var dnsResult = await _portAlloc.GetDnsAsync(cluster, instance, ct);
            if (!dnsResult.IsSuccess)
                return await WaitAsync(cluster, "waiting-portalloc", instance,
                    ShortError(dnsResult.Error), ct);
            var dns = dnsResult.Value;

            // Env-сверка контейнера по ПОЛНЫМ значениям кредов и отсутствию лишних индексов.
            var engine = _gateway.EngineFor(host);
            if (!engine.IsSuccess)
                return await RejectAsync(cluster, instance, "rejected",
                    ShortError(engine.Error), ct);
            var envResult = await engine.Value.InspectContainerEnvAsync(dns, ct);
            if (!envResult.IsSuccess)
                return await RejectAsync(cluster, instance, "rejected",
                    ShortError(envResult.Error), ct);
            var matches = envResult.Value is not null && CredentialsMatch(envResult.Value, secrets!);
            if (matches)
            {
                if (string.Equals(node.State, StateRunning, StringComparison.Ordinal))
                    continue;
                var healthy = await _gateway.ProbeHealthAsync(dns, ct);
                if (!healthy.IsSuccess)
                    return healthy.Error!;
                if (!healthy.Value)
                    return await WaitAsync(cluster, "waiting-node", instance,
                        $"node health probe did not pass for {instance}", ct);
                var ownedRunning = await EnsureOwnedAsync(cluster, ct);
                if (!ownedRunning.IsSuccess)
                    return ownedRunning.Error!;
                var running = await _repository.WriteObjectsAsync(
                    [(NodeStateKey(cluster, instance), StateRunning)], ct);
                if (!running.IsSuccess)
                    return running.Error!;
                continue;
            }

            // Переиспользование PKI из etcd; снос контейнера БЕЗ volume и пересоздание
            // с новым env выполняются ниже одним RecreateNodeAsync (removeVolume=false).
            var ownedBeforeCa = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeCa.IsSuccess)
                return ownedBeforeCa.Error!;
            var ca = await _pki.EnsureClusterPkiAsync(cluster, ct);
            if (!ca.IsSuccess)
                return await WaitAsync(cluster, "waiting-pki", instance, ShortError(ca.Error), ct);

            var ownedBeforeNodePki = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeNodePki.IsSuccess)
                return ownedBeforeNodePki.Error!;
            var nodePki = await _pki.EnsureNodePkiAsync(cluster, instance, ca.Value, ct);
            if (!nodePki.IsSuccess)
                return await WaitAsync(cluster, "waiting-pki", instance, ShortError(nodePki.Error), ct);

            var contourNetwork = await _gateway.ResolveContourNetworkAsync(_workerInstance, ct);
            if (!contourNetwork.IsSuccess)
                return await WaitAsync(cluster, "waiting-network", instance,
                    ShortError(contourNetwork.Error), ct);

            // Запись state=PROVISIONING до пересоздания контейнера;
            // env компонется внутри DockerNodeGateway из НОВОГО secrets-ключа и PKI.
            var ownedBeforeState = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeState.IsSuccess)
                return ownedBeforeState.Error!;
            var provisioning = await _repository.WriteObjectsAsync(
                [(NodeStateKey(cluster, instance), StateProvisioning)], ct);
            if (!provisioning.IsSuccess)
                return provisioning.Error!;

            var ownedBeforeRecreate = await EnsureOwnedAsync(cluster, ct);
            if (!ownedBeforeRecreate.IsSuccess)
                return ownedBeforeRecreate.Error!;
            var recreated = await _gateway.RecreateNodeAsync(
                host, cluster, instance, node.Resources, contourNetwork.Value, ct);
            if (!recreated.IsSuccess)
                return await RejectAsync(cluster, instance, "rejected",
                    ShortError(recreated.Error), ct);

            var rotatedNode = await JournalAsync(cluster, $"rotated-{instance}", instance, null, ct);
            if (!rotatedNode.IsSuccess)
                return rotatedNode.Error!;
            return Result.Success();
        }

        // H5: все инстансы приведены к новому env — удаление заявки и journal done.
        var ownedBeforeDelete = await EnsureOwnedAsync(cluster, ct);
        if (!ownedBeforeDelete.IsSuccess)
            return ownedBeforeDelete.Error!;
        var deleted = await _repository.DeleteAsync([requestKey], ct);
        if (!deleted.IsSuccess)
            return deleted.Error!;
        var done = await JournalAsync(cluster, "done", null, null, ct);
        if (!done.IsSuccess)
            return done.Error!;
        return await _claims.ReleaseAsync(cluster, _workerInstance, CancellationToken.None);
    }

    // Полная сверка root-пары, каждого OWNS3_ACCESS_KEYS__<i>__{ACCESSKEY,SECRETKEY,POLICY}
    // и отсутствия лишних индексов (arch/s3worker/04-security.md §4).
    private static bool CredentialsMatch(
        IReadOnlyDictionary<string, string> actual, ClusterSecrets expected)
    {
        if (!Match(actual, RootUserEnv, expected.RootUser)
            || !Match(actual, RootPasswordEnv, expected.RootPassword))
            return false;
        var keys = expected.AccessKeys!;
        var expectedNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            var acc = $"{AccessKeyPrefix}{i}__ACCESSKEY";
            var sec = $"{AccessKeyPrefix}{i}__SECRETKEY";
            var pol = $"{AccessKeyPrefix}{i}__POLICY";
            if (!Match(actual, acc, key.AccessKey)
                || !Match(actual, sec, key.SecretKey)
                || !Match(actual, pol, key.Policy))
                return false;
            expectedNames.Add(acc);
            expectedNames.Add(sec);
            expectedNames.Add(pol);
        }
        return !actual.Keys.Any(k => k.StartsWith(AccessKeyPrefix, StringComparison.Ordinal)
                                     && !expectedNames.Contains(k));
    }

    private static bool Match(IReadOnlyDictionary<string, string> env, string name, string expected)
        => env.TryGetValue(name, out var value)
           && string.Equals(value, expected, StringComparison.Ordinal);

    private async ValueTask<Result<WorkJournalRecord?>> ReadJournalAsync(
        string cluster, CancellationToken ct)
    {
        var item = await _repository.ReadModRevisionAsync(ClusterClaims.WorkKey(cluster), ct);
        if (!item.IsSuccess)
            return Result<WorkJournalRecord?>.Failed(item.Error!);
        if (item.Value is null)
            return Result<WorkJournalRecord?>.Success(null);
        try
        {
            var parsed = DomainValidation.TryParseWorkJournal(DomainJson.Decode(item.Value.ValueB64));
            return parsed.IsSuccess
                ? Result<WorkJournalRecord?>.Success(parsed.Value)
                : Result<WorkJournalRecord?>.Failed(parsed.Error!);
        }
        catch (Exception e)
        {
            return Result<WorkJournalRecord?>.Failed(new ApplicationException("rotate-secrets journal is invalid", e));
        }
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
        string cluster, string? instance, string phase, string? error, CancellationToken ct)
    {
        var message = ClusterClaims.Redact(error) ?? "rotate-secrets rejected";
        var effective = await MarkerSafePhaseAsync(cluster, phase, ct);
        if (!effective.IsSuccess)
            return effective.Error!;
        await JournalAsync(cluster, effective.Value, instance, message, ct);
        return Failed(message);
    }

    // Waiting- и reject-фазы не затирают маркер начатой мутации (enums.md §3):
    // диагностика пишется в last_error, а phase остаётся reissued/rotated-*/done,
    // чтобы следующий тик не перевыпустил креды повторно и не обнулил rolling.
    private async ValueTask<Result> WaitAsync(
        string cluster, string phase, string? instance, string? error, CancellationToken ct)
    {
        var effective = await MarkerSafePhaseAsync(cluster, phase, ct);
        if (!effective.IsSuccess)
            return effective.Error!;
        var journal = await JournalAsync(
            cluster, effective.Value, instance, ClusterClaims.Redact(error), ct);
        return journal.IsSuccess ? Result.Success() : journal.Error!;
    }

    private async ValueTask<Result<string>> MarkerSafePhaseAsync(
        string cluster, string phase, CancellationToken ct)
    {
        var current = await ReadJournalAsync(cluster, ct);
        if (!current.IsSuccess)
            return Result<string>.Failed(current.Error!);
        return Result<string>.Success(
            current.Value is not null && IsReissueMarker(current.Value)
                ? current.Value.Phase
                : phase);
    }

    private static bool IsReissueMarker(WorkJournalRecord record)
        => record.Op == Op
           && (record.Phase == "reissued"
               || record.Phase == "done"
               || record.Phase.StartsWith("rotated-", StringComparison.Ordinal));

    private long NowUnix() => _time.GetUtcNow().ToUnixTimeSeconds();

    private static bool IsOneOf(string? value, params string[] candidates)
        => candidates.Any(candidate => string.Equals(value, candidate, StringComparison.Ordinal));

    private static string NodeStateKey(string cluster, string instance)
        => $"/s3/clusters/{cluster}/nodes/{instance}/state";

    private static string ShortError(Exception? error)
        => error is null
            ? "rotate-secrets failed"
            : error.InnerException is null ? error.Message : $"{error.Message}: {error.InnerException.Message}";

    private static Result Failed(string message) => Result.Failed(new ApplicationException(message));
}
