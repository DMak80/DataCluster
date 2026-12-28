using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Закрепление DNS-имени и логического S3-порта 9000 инстансов в
// /s3worker/portalloc/<C> под глобальным клэймом /s3worker/locks/portalloc
// (arch/s3worker/01-placement.md §4, arch/s3-clusters/08-coordination.md §1):
// TTL 15 с по since_unix, живая сверка владения перед каждой мутацией, put-if-absent.
// Полностью закреплённый portalloc клэйма не требует.
public sealed class PortAlloc
{
    public const string Prefix = "/s3worker/portalloc/";

    private readonly SettingsRepository _repository;
    private readonly string _workerInstance;
    private readonly ClusterClaims _claims;

    public PortAlloc(SettingsRepository repository, string workerInstance, ClusterClaims? claims = null)
    {
        _repository = repository;
        _workerInstance = workerInstance;
        _claims = claims ?? new ClusterClaims(repository);
    }

    public static string Key(string cluster) => $"{Prefix}{cluster}";

    public async ValueTask<Result<IReadOnlyDictionary<string, PortAllocRecord>>> EnsureAsync(
        string cluster, IReadOnlyCollection<string> instances, long nowUnix, CancellationToken ct)
    {
        var key = Key(cluster);
        var initial = await ReadAsync(key, ct);
        if (!initial.IsSuccess)
            return initial.Error!;
        var (missing, mismatch) = Missing(initial.Value, cluster, instances);
        if (mismatch)
            return new ApplicationException("portalloc entry conflicts with canonical DNS or port 9000");
        if (missing.Count == 0)
            return Result<IReadOnlyDictionary<string, PortAllocRecord>>.Success(initial.Value);

        var acquired = await AcquireLockAsync(nowUnix, ct);
        if (!acquired.IsSuccess)
            return acquired.Error!;

        try
        {
            var underLock = await ReadAsync(key, ct);
            if (!underLock.IsSuccess)
                return underLock.Error!;
            var merged = new Dictionary<string, PortAllocRecord>(underLock.Value, StringComparer.Ordinal);
            foreach (var instance in missing)
            {
                // put-if-absent: существующее закрепление не перезаписывается.
                if (!merged.ContainsKey(instance))
                    merged[instance] = new PortAllocRecord(
                        DockerNodeGateway.DnsName(cluster, instance), DockerNodeGateway.S3Port);
            }

            // Владение держится на всём протяжении мутации: живая сверка перед записью
            // исключает потерю закреплений при истечении TTL 15 с или захвате другим воркером.
            var owned = await VerifyLockAsync(nowUnix, ct);
            if (!owned.IsSuccess)
                return owned.Error!;

            var written = await _repository.WriteObjectsAsync([(key, merged)], ct);
            if (!written.IsSuccess)
                return written.Error!;

            var after = await ReadAsync(key, ct);
            return after.IsSuccess
                ? Result<IReadOnlyDictionary<string, PortAllocRecord>>.Success(after.Value)
                : Result<IReadOnlyDictionary<string, PortAllocRecord>>.Failed(after.Error!);
        }
        finally
        {
            // Отзыв своего клэйма: чужой ключ ReleaseKeyAsync не трогает.
            await _claims.ReleaseKeyAsync(ClusterClaims.PortAllocLockKey, _workerInstance, CancellationToken.None);
        }
    }

    public async ValueTask<Result<string>> GetDnsAsync(
        string cluster, string instance, CancellationToken ct)
    {
        var read = await ReadAsync(Key(cluster), ct);
        if (!read.IsSuccess)
            return read.Error!;
        if (!read.Value.TryGetValue(instance, out var record)
            || record.S3 != DockerNodeGateway.S3Port
            || record.Dns != DockerNodeGateway.DnsName(cluster, instance))
            return new ApplicationException($"portalloc record for {cluster}/{instance} is absent");
        return record.Dns;
    }

    // Удаление одного инстанса или всего закрепления кластера (демонтаж) —
    // под той же глобальной блокировкой распределения, с живой сверкой перед мутацией.
    public ValueTask<Result> ClearAsync(string cluster, string? instance, CancellationToken ct)
        => ClearAsync(cluster, instance, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ct);

    public async ValueTask<Result> ClearAsync(
        string cluster, string? instance, long nowUnix, CancellationToken ct)
    {
        var acquired = await AcquireLockAsync(nowUnix, ct);
        if (!acquired.IsSuccess)
            return acquired.Error!;

        try
        {
            var key = Key(cluster);
            if (instance is null)
            {
                var owned = await VerifyLockAsync(nowUnix, ct);
                if (!owned.IsSuccess)
                    return owned.Error!;
                return await AsResult(_repository.DeleteAsync([key], ct));
            }

            var read = await ReadAsync(key, ct);
            if (!read.IsSuccess)
                return read.Error!;
            if (!read.Value.ContainsKey(instance))
                return Result.Success();

            var owner = await VerifyLockAsync(nowUnix, ct);
            if (!owner.IsSuccess)
                return owner.Error!;

            var remaining = new Dictionary<string, PortAllocRecord>(read.Value, StringComparer.Ordinal);
            remaining.Remove(instance);
            if (remaining.Count == 0)
                return await AsResult(_repository.DeleteAsync([key], ct));
            return await AsResult(_repository.WriteObjectsAsync([(key, remaining)], ct));
        }
        finally
        {
            await _claims.ReleaseKeyAsync(ClusterClaims.PortAllocLockKey, _workerInstance, CancellationToken.None);
        }
    }

    private async ValueTask<Result> AcquireLockAsync(long nowUnix, CancellationToken ct)
    {
        var locked = await _claims.AcquireKeyAsync(
            ClusterClaims.PortAllocLockKey, _workerInstance, nowUnix, ct);
        if (!locked.IsSuccess)
            return locked.Error!;
        if (locked.Value is not (LeaderDecision.Acquired or LeaderDecision.Renewed))
            return new ApplicationException("portalloc lock is not held by this worker");
        return Result.Success();
    }

    private async ValueTask<Result> VerifyLockAsync(long nowUnix, CancellationToken ct)
    {
        var owned = await _claims.VerifyKeyAsync(
            ClusterClaims.PortAllocLockKey, _workerInstance, nowUnix, ct);
        if (!owned.IsSuccess)
            return owned.Error!;
        if (!owned.Value)
            return new ApplicationException("portalloc lock is not held by this worker");
        return Result.Success();
    }

    private static async ValueTask<Result> AsResult(ValueTask<Result<int>> call)
    {
        var result = await call;
        if (!result.IsSuccess)
            return result.Error!;
        return Result.Success();
    }

    private async ValueTask<Result<IReadOnlyDictionary<string, PortAllocRecord>>> ReadAsync(
        string key, CancellationToken ct)
    {
        var raw = await _repository.ReadRawAsync([key], ct);
        if (!raw.IsSuccess)
            return raw.Error!;
        if (!raw.Value.TryGetValue(key, out var item))
            return Result<IReadOnlyDictionary<string, PortAllocRecord>>.Success(
                new Dictionary<string, PortAllocRecord>(StringComparer.Ordinal));

        string json;
        try
        {
            json = DomainJson.Decode(item.ValueB64);
        }
        catch (FormatException e)
        {
            return new ApplicationException("portalloc value_b64 is invalid", e);
        }

        var parsed = DomainValidation.TryParsePortAlloc(json);
        return parsed.IsSuccess
            ? Result<IReadOnlyDictionary<string, PortAllocRecord>>.Success(parsed.Value)
            : parsed.Error!;
    }

    private static (List<string> Missing, bool Mismatch) Missing(
        IReadOnlyDictionary<string, PortAllocRecord> existing,
        string cluster, IReadOnlyCollection<string> instances)
    {
        var missing = new List<string>();
        var mismatch = false;
        foreach (var instance in instances)
        {
            if (!existing.TryGetValue(instance, out var record))
                missing.Add(instance);
            else if (record.Dns != DockerNodeGateway.DnsName(cluster, instance)
                     || record.S3 != DockerNodeGateway.S3Port)
                mismatch = true;
        }
        return (missing, mismatch);
    }
}
