using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

public sealed record LeaderClaim(
    [property: JsonPropertyName("instance")] string Instance,
    [property: JsonPropertyName("since_unix")] long SinceUnix);

public enum LeaderDecision
{
    Unavailable,
    Acquired,
    Renewed,
    Lost,
}

// Автомат гонки за лидерство воркеров (arch/s3worker/processes/j-worker-leader-election.md §1–§2):
// обычный ключ /s3worker/leader, TTL 15 с по since_unix, без lease и без привязки
// к лидерству etcd. Запись идёт только после повторной сверки прочитанного значения.
public static class LeaderElection
{
    public const string Key = "/s3worker/leader";
    public const long TtlSeconds = 15;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Result<LeaderClaim?> Parse(string? valueB64)
    {
        if (string.IsNullOrWhiteSpace(valueB64))
            return Result<LeaderClaim?>.Success(null);

        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(valueB64));
            var claim = JsonSerializer.Deserialize<LeaderClaim>(json, JsonOptions);
            if (claim is null || string.IsNullOrWhiteSpace(claim.Instance))
                return Result<LeaderClaim?>.Failed(
                    new ApplicationException("leader claim is incomplete"));
            return Result<LeaderClaim?>.Success(claim);
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return Result<LeaderClaim?>.Failed(new ApplicationException("leader claim is invalid", e));
        }
    }

    // Строгая граница: ровно 15 с — ключ ещё живой, больше 15 с — истёк.
    public static bool IsExpired(LeaderClaim claim, long nowUnix)
        => nowUnix - claim.SinceUnix > TtlSeconds;

    public static bool ShouldClaim(string instance, LeaderClaim? current, long nowUnix)
        => ShouldClaim(instance, current, nowUnix, nowUnix);

    // Запасной tie-break по instance (Ordinal) только при равных since_unix:
    // свежий чужой клэйм не вытесняется при любом candidateSinceUnix (j-worker-leader-election.md §2/§4).
    public static bool ShouldClaim(
        string instance, LeaderClaim? current, long nowUnix, long candidateSinceUnix)
        => current is null
           || current.Instance == instance
           || IsExpired(current, nowUnix)
           || (candidateSinceUnix == current.SinceUnix
               && TieBreakCompare(new LeaderClaim(instance, candidateSinceUnix), current) < 0);

    // Запасной tie-break претендентов: сначала более ранний since_unix, затем instance (Ordinal).
    public static int TieBreakCompare(LeaderClaim left, LeaderClaim right)
    {
        var since = left.SinceUnix.CompareTo(right.SinceUnix);
        return since != 0 ? since : string.CompareOrdinal(left.Instance, right.Instance);
    }

    public static async ValueTask<Result<LeaderDecision>> EvaluateAsync(
        HttpClient http, string baseUrl, string instance, long nowUnix, CancellationToken ct)
    {
        // CLAIM_READ: прочитанное состояние ключа (значение + mod_revision/version).
        var readState = await ReadStateAsync(http, baseUrl, ct);
        if (!readState.IsSuccess)
            return Result<LeaderDecision>.Success(LeaderDecision.Unavailable);
        var first = readState.Value;

        // Повторная сверка непосредственно перед действием (CLAIM_ACQUIRE/CLAIM_RENEW):
        // если ключ изменился между двумя чтениями, запись не выполняется (проигрыш гонки).
        var verified = await ReadStateAsync(http, baseUrl, ct);
        if (!verified.IsSuccess)
            return Result<LeaderDecision>.Success(LeaderDecision.Unavailable);
        var second = verified.Value;
        if (first.ModRevision != second.ModRevision || first.Version != second.Version
            || !SameClaim(first.Claim, second.Claim))
        {
            return Result<LeaderDecision>.Success(LeaderDecision.Lost);
        }

        var current = second.Claim;
        var claim = new LeaderClaim(instance, nowUnix);
        if (!ShouldClaim(instance, current, nowUnix, claim.SinceUnix))
            return Result<LeaderDecision>.Success(LeaderDecision.Lost);

        var written = await SettingsClient.WriteBatchAsync(
            http, baseUrl, [(Key, JsonSerializer.Serialize(claim, JsonOptions))], ct);
        if (!written.IsSuccess)
            return Result<LeaderDecision>.Success(LeaderDecision.Unavailable);

        // Подтверждение владения после записи: проигрыш гонки → Lost.
        var after = await ReadStateAsync(http, baseUrl, ct);
        if (!after.IsSuccess)
            return Result<LeaderDecision>.Success(LeaderDecision.Unavailable);
        if (after.Value.Claim?.Instance != instance)
            return Result<LeaderDecision>.Success(LeaderDecision.Lost);

        return Result<LeaderDecision>.Success(
            current?.Instance == instance ? LeaderDecision.Renewed : LeaderDecision.Acquired);
    }

    private static bool SameClaim(LeaderClaim? left, LeaderClaim? right)
        => left is null && right is null
           || left is not null && right is not null
              && string.Equals(left.Instance, right.Instance, StringComparison.Ordinal)
              && left.SinceUnix == right.SinceUnix;

    private static async ValueTask<Result<LeaderReadState>> ReadStateAsync(
        HttpClient http, string baseUrl, CancellationToken ct)
    {
        var read = await SettingsClient.ReadAsync(http, baseUrl, [Key], ct);
        if (!read.IsSuccess)
            return Result<LeaderReadState>.Failed(read.Error!);

        var item = read.Value.FirstOrDefault(i => i.Key == Key);
        if (item is null)
            return Result<LeaderReadState>.Success(new LeaderReadState(null, 0, 0));

        var parsed = Parse(item.ValueB64);
        return parsed.IsSuccess
            ? Result<LeaderReadState>.Success(new LeaderReadState(parsed.Value, item.ModRevision, item.Version))
            : Result<LeaderReadState>.Failed(parsed.Error!);
    }

    private sealed record LeaderReadState(LeaderClaim? Claim, ulong ModRevision, ulong Version);
}
