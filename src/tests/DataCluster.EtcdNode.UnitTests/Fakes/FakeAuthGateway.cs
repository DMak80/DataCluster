using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Fakes;

// Фейковый шлюз etcd для юнит-тестов автомата EtcdAuthProcess (g-etcd-auth.md §2):
// управляемый RangeAsync (успех из Store / auth-ошибка / сетевой отказ), auth-
// операции (user/add, grant, enable — с записью вызовов и настраиваемым исходом,
// включая идемпотентные «уже существует/включено»), member list (в т.ч. отказ),
// Store + txn (для WriteMissingAsync). Auth-методы переопределяют default-члены
// интерфейса (10 §6).
internal sealed class FakeAuthGateway : IEtcdGateway
{
    public Dictionary<string, string> Store { get; } = [];
    public List<EtcdMember> Members { get; set; } = [];

    // RangeAsync: override результата (auth-ошибка / сетевой отказ / прочее). По
    // умолчанию — успех с содержимым Store по префиксу.
    public Func<string, Result<IReadOnlyList<Kv>>>? RangeOverride { get; set; }
    public int RangeCalls { get; private set; }
    public List<string> RangePrefixes { get; } = [];

    // Auth-операции: запись вызовов + настраиваемый исход (по умолчанию — успех).
    public List<string> UserAddCalls { get; } = [];
    public List<(string User, string Role)> GrantCalls { get; } = [];
    public int EnableCalls { get; private set; }
    public Result AuthOpResult { get; set; } = Result.Success();

    // Настраиваемый исход auth-операций по имени («add»/«grant»/«enable»):
    // юниты повтора BOOTSTRAP_AUTH (первый enable падает — повтор идемпотентен).
    public Func<string, Result>? AuthOpFunc { get; set; }

    // Member list: число отказов подряд (после — успех) и счётчик вызовов.
    public int MemberListFailures { get; set; }
    public int MemberListCalls { get; private set; }

    public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
    {
        RangeCalls++;
        RangePrefixes.Add(prefix);
        if (RangeOverride is { } f)
            return Task.FromResult(f(prefix));
        return Task.FromResult(Result<IReadOnlyList<Kv>>.Success(
            Store.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(p => new Kv(p.Key, p.Value, 1)).ToList()));
    }

    public Task<Result> AuthUserAddAsync(string endpoint, string user, string password, CancellationToken ct)
    {
        UserAddCalls.Add(user);
        return Task.FromResult(AuthOpFunc?.Invoke("add") ?? AuthOpResult);
    }

    public Task<Result> AuthUserGrantRoleAsync(string endpoint, string user, string role, CancellationToken ct)
    {
        GrantCalls.Add((user, role));
        return Task.FromResult(AuthOpFunc?.Invoke("grant") ?? AuthOpResult);
    }

    public Task<Result> AuthEnableAsync(string endpoint, CancellationToken ct)
    {
        EnableCalls++;
        return Task.FromResult(AuthOpFunc?.Invoke("enable") ?? AuthOpResult);
    }

    public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
    {
        MemberListCalls++;
        if (MemberListFailures > 0)
        {
            MemberListFailures--;
            return Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Failed(new ApplicationException("etcd unavailable")));
        }

        return Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Success((IReadOnlyList<EtcdMember>)Members.ToList()));
    }

    public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
        => Task.FromResult(Result<Kv?>.Success(
            Store.TryGetValue(key, out var v) ? new Kv(key, v, 1) : null));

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

    // Txn — как FakeSeedGateway: NotExists/Exists по словарю, put в success-ветке.
    public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
    {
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
    public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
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
