using System.Text.RegularExpressions;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Пер-кластерные клэймы, глобальная блокировка portalloc и журнал фаз
// (arch/s3-clusters/08-coordination.md §1–§2, arch/s3worker/01-placement.md §4,
// arch/s3worker/processes/j-worker-leader-election.md §1–§2):
// обычные ключи без lease, TTL 15 с по since_unix, повторная сверка перед действием.
public sealed partial class ClusterClaims
{
    public const string ClaimPrefix = "/s3worker/claims/";
    public const string WorkPrefix = "/s3worker/work/";
    public const string PortAllocLockKey = "/s3worker/locks/portalloc";
    public const long TtlSeconds = LeaderElection.TtlSeconds;

    // Секреты и ключи в диагностику не попадают (arch/s3worker/08-operability.md §3).
    // Допускаются как обычные присваивания, так и JSON-формы с кавычками вокруг
    // имени ключа и строкового значения (тела ответов Docker Engine API).
    [GeneratedRegex(
        @"(?i)[""']?(?<key>secret_key|root_password|access_key|password|private_key|token|api_key)[""']?\s*[:=]\s*(?:""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|[^\s,;}&]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretAssignmentRegex();

    [GeneratedRegex(@"(?s)-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----",
        RegexOptions.CultureInvariant)]
    private static partial Regex PrivateKeyBlockRegex();

    private readonly SettingsRepository _repository;

    public ClusterClaims(SettingsRepository repository) => _repository = repository;

    public static string ClaimKey(string cluster) => $"{ClaimPrefix}{cluster}";
    public static string WorkKey(string cluster) => $"{WorkPrefix}{cluster}";

    public static Result<LeaderClaim?> ParseClaim(string? valueB64) => LeaderElection.Parse(valueB64);

    public static bool IsExpired(LeaderClaim claim, long nowUnix) => LeaderElection.IsExpired(claim, nowUnix);

    public ValueTask<Result<LeaderDecision>> AcquireAsync(
        string cluster, string workerInstance, long nowUnix, CancellationToken ct)
        => AcquireKeyAsync(ClaimKey(cluster), workerInstance, nowUnix, ct);

    // Захват/продление произвольного ключа клэйма (пер-кластерный или portalloc-lock).
    public async ValueTask<Result<LeaderDecision>> AcquireKeyAsync(
        string key, string workerInstance, long nowUnix, CancellationToken ct)
    {
        var first = await ReadStateAsync(key, ct);
        if (!first.IsSuccess)
            return first.Error!;
        var verified = await ReadStateAsync(key, ct);
        if (!verified.IsSuccess)
            return verified.Error!;
        if (!SameState(first.Value, verified.Value))
            return Result<LeaderDecision>.Success(LeaderDecision.Lost);

        var current = verified.Value.Claim;
        if (!LeaderElection.ShouldClaim(workerInstance, current, nowUnix, nowUnix))
            return Result<LeaderDecision>.Success(LeaderDecision.Lost);

        var claim = new LeaderClaim(workerInstance, nowUnix);
        var written = await _repository.WriteObjectsAsync([(key, claim)], ct);
        if (!written.IsSuccess)
            return Result<LeaderDecision>.Success(LeaderDecision.Unavailable);

        var after = await ReadStateAsync(key, ct);
        if (!after.IsSuccess)
            return Result<LeaderDecision>.Success(LeaderDecision.Unavailable);
        if (after.Value.Claim?.Instance != workerInstance)
            return Result<LeaderDecision>.Success(LeaderDecision.Lost);

        return Result<LeaderDecision>.Success(
            current?.Instance == workerInstance ? LeaderDecision.Renewed : LeaderDecision.Acquired);
    }

    public ValueTask<Result<bool>> VerifyAsync(
        string cluster, string workerInstance, long nowUnix, CancellationToken ct)
        => VerifyKeyAsync(ClaimKey(cluster), workerInstance, nowUnix, ct);

    // Повторная сверка непосредственно перед действием: ключ не изменился между
    // чтениями, принадлежит workerInstance и TTL ещё не истёк.
    public async ValueTask<Result<bool>> VerifyKeyAsync(
        string key, string workerInstance, long nowUnix, CancellationToken ct)
    {
        var first = await ReadStateAsync(key, ct);
        if (!first.IsSuccess)
            return first.Error!;
        var verified = await ReadStateAsync(key, ct);
        if (!verified.IsSuccess)
            return verified.Error!;
        if (!SameState(first.Value, verified.Value))
            return Result<bool>.Success(false);

        var claim = verified.Value.Claim;
        return Result<bool>.Success(
            claim is not null
            && string.Equals(claim.Instance, workerInstance, StringComparison.Ordinal)
            && !IsExpired(claim, nowUnix));
    }

    public ValueTask<Result> ReleaseAsync(
        string cluster, string workerInstance, CancellationToken ct)
        => ReleaseKeyAsync(ClaimKey(cluster), workerInstance, ct);

    // Чужой клэйм не удаляется.
    public async ValueTask<Result> ReleaseKeyAsync(
        string key, string workerInstance, CancellationToken ct)
    {
        var state = await ReadStateAsync(key, ct);
        if (!state.IsSuccess)
            return state.Error!;
        if (state.Value.Claim is null
            || !string.Equals(state.Value.Claim.Instance, workerInstance, StringComparison.Ordinal))
            return Result.Success();
        var deleted = await _repository.DeleteAsync([key], ct);
        if (!deleted.IsSuccess)
            return deleted.Error!;
        return Result.Success();
    }

    // Журнал фаз записывается в /s3worker/work/<C> до начала docker-мутаций.
    public async ValueTask<Result> WriteJournalAsync(
        string cluster, string op, string phase, string workerInstance, long updatedUnix,
        string? lastError = null, string? instance = null, CancellationToken ct = default)
    {
        var record = new WorkJournalRecord(
            op, phase, updatedUnix, instance, Redact(lastError));
        var written = await _repository.WriteObjectsAsync([(WorkKey(cluster), record)], ct);
        if (!written.IsSuccess)
            return written.Error!;
        return Result.Success();
    }

    public static string? Redact(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
            return null;
        var masked = SecretAssignmentRegex().Replace(error, "${key}=[redacted]");
        return PrivateKeyBlockRegex().Replace(masked, "[redacted-private-key]");
    }

    private async ValueTask<Result<ClaimState>> ReadStateAsync(string key, CancellationToken ct)
    {
        var read = await _repository.ReadRawAsync([key], ct);
        if (!read.IsSuccess)
            return read.Error!;
        if (!read.Value.TryGetValue(key, out var item))
            return Result<ClaimState>.Success(new ClaimState(null, 0, 0));

        var parsed = ParseClaim(item.ValueB64);
        return parsed.IsSuccess
            ? Result<ClaimState>.Success(new ClaimState(parsed.Value, item.ModRevision, item.Version))
            : parsed.Error!;
    }

    private static bool SameState(ClaimState left, ClaimState right)
        => left.ModRevision == right.ModRevision
           && left.Version == right.Version
           && left.Claim?.Instance == right.Claim?.Instance
           && left.Claim?.SinceUnix == right.Claim?.SinceUnix;

    private sealed record ClaimState(LeaderClaim? Claim, ulong ModRevision, ulong Version);
}
