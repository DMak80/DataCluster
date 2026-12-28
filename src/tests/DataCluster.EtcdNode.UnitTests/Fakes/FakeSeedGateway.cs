using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Fakes;

internal sealed class FakeSeedGateway : IEtcdGateway
{
    public Dictionary<string, string> Store { get; } = [];
    // Явные ModRevision для записей /etcd/nodes/used/<name> (CreatedRevision).
    public Dictionary<string, ulong> ModRevisions { get; } = [];
    public List<EtcdMember> Members { get; set; } = [];
    public ulong? LeaderId { get; set; }
    public Dictionary<string, Result<EtcdStatusPayload>> StatusByEndpoint { get; } = [];
    public List<(string Endpoint, ulong TargetId)> MoveLeaderCalls { get; } = [];
    public List<(string Endpoint, ulong MemberId)> MemberRemoveCalls { get; } = [];
    public Func<string, ulong, Result>? MoveLeaderOverride { get; set; }
    public Func<string, ulong, Result>? MemberRemoveOverride { get; set; }
    public int MemberListFailures { get; set; }
    // Хук перед ответом StatusAsync (юнит-тест watchdog: эмуляция медленной пробы).
    public Action<string>? OnStatusCall { get; set; }
    public List<TxnRequest> TxnRequests { get; } = [];

    public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
        => Task.FromResult(Result<Kv?>.Success(
            Store.TryGetValue(key, out var v) ? new Kv(key, v, 1) : null));

    public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<Kv>>.Success(
            Store.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(p => new Kv(p.Key, p.Value,
                    ModRevisions.TryGetValue(p.Key, out var rev) ? rev : 1)).ToList()));

    public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
    {
        OnStatusCall?.Invoke(endpoint);
        return Task.FromResult(StatusByEndpoint.TryGetValue(endpoint, out var s)
            ? s
            : Result<EtcdStatusPayload>.Success(new EtcdStatusPayload(null, null, LeaderId, null, null, null)));
    }

    public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
    {
        if (MemberListFailures > 0) { MemberListFailures--; return Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Failed(new ApplicationException("etcd unavailable"))); }
        return Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Success((IReadOnlyList<EtcdMember>)Members.ToList()));
    }

    public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
    {
        MoveLeaderCalls.Add((endpoint, targetMemberId));
        return Task.FromResult(MoveLeaderOverride is { } f ? f(endpoint, targetMemberId) : Result.Success());
    }

    public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
    {
        MemberRemoveCalls.Add((endpoint, memberId));
        if (MemberRemoveOverride is { } f)
        {
            var r = f(endpoint, memberId);
            if (r.IsSuccess) Members.RemoveAll(m => m.Id == memberId);
            return Task.FromResult(r);
        }
        Members.RemoveAll(m => m.Id == memberId);
        return Task.FromResult(Result.Success());
    }

    public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
    {
        Store[key] = value;
        return Task.FromResult(Result.Success());
    }

    public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
    {
        var keys = Store.Keys
            .Where(k => prefix ? k.StartsWith(keyOrPrefix, StringComparison.Ordinal) : k == keyOrPrefix)
            .ToArray();
        foreach (var key in keys) Store.Remove(key);
        return Task.FromResult(Result.Success());
    }

    // Txn — как FakeEtcdGateway: NotExists/Exists по словарю, put в success-ветке.
    public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
    {
        TxnRequests.Add(req);
        var succeeded = req.Compare.All(c => c.Target switch
        {
            TxnTarget.Version => c.Pred == TxnPredicate.Equal
                ? !Store.ContainsKey(c.Key) && c.Num == 0
                : Store.ContainsKey(c.Key),
            TxnTarget.Value => Store.TryGetValue(c.Key, out var v) && v == c.Arg,
            TxnTarget.ModRevision => true,
            _ => false,
        });
        if (succeeded)
            foreach (var op in req.Success)
                if (op is TxnOp.Put put)
                    Store[put.Key] = put.Value;
        return Task.FromResult(Result<TxnResult>.Success(new TxnResult(succeeded)));
    }
    public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
        => throw new NotSupportedException();
}
