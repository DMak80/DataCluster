using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Fakes;

// Фейковый шлюз etcd на словаре ключ→значение (юниты резолвера цели слепков):
// RangeAsync — префиксный фильтр, GetAsync — точечное чтение; Put/Delete/txn
// МУТАЦИОННЫЕ (меняют Store, как FakeCoordinationGateway), txn-compare сверяется
// со словарём (Version — наличие ключа, Value — равенство, ModRevision — всегда
// совпадает: ревизии фейк не моделирует); member list возвращает список Members.
internal sealed class FakeEtcdGateway(IReadOnlyDictionary<string, string> kv) : IEtcdGateway
{
    // Управляемые ревизия/версия засеянных ключей: по умолчанию 1 (старые тесты
    // их не проверяют), юниты панели задают явные значения.
    public ulong Revision { get; set; } = 1;
    public ulong Version { get; set; } = 1;

    // Фактические запросы RangeAsync (endpoint, prefix) — для проверки фильтра
    // политики и адреса локального etcd агента в юнитах панели.
    public List<(string Endpoint, string Prefix)> RangeRequests { get; } = [];

    // Мутируемое хранилище (засеивается из словаря конструктора): тесты проверяют
    // формат записи чтением значений отсюда (fake.Store[key]). Member list —
    // управляемый список для юнитов лидерских процессов.
    public readonly Dictionary<string, string> Store = new(kv);

    // Ключи с управляемым отказом записи: PutAsync по такому ключу возвращает
    // Failed, не меняя Store (юниты сбоя записи статус-ключа после
    // подтверждённого put — arch/etcdnode/02-snapshots.md §4).
    public HashSet<string> FailPutKeys { get; } = [];

    public List<DataCluster.Shared.Etcd.Client.EtcdMember> Members { get; } = [];

    // Управляемые отказы/данные member list, alarm и maintenance/status
    // (юниты AdminPanelClusterHandler); по умолчанию — успешный пустой ответ,
    // поведение старых тестов сохраняется.
    public Exception? MemberListError { get; set; }
    public Exception? AlarmError { get; set; }
    public List<EtcdAlarm> Alarms { get; } = [];
    public List<string> MemberListEndpoints { get; } = [];
    public List<string> AlarmEndpoints { get; } = [];
    public List<string> StatusEndpoints { get; } = [];
    public Func<string, Result<EtcdStatusPayload>>? StatusHandler { get; set; }
    public EtcdStatusPayload StatusPayload { get; set; } =
        new(null, null, null, null, null, null);

    // Число фактических чтений префикса /settings/** (регрессия порядка загрузки:
    // managed-узел обязан прочитать etcd ДО валидации env).
    public int RangeCalls { get; private set; }

    // Управляемый отказ RangeAsync (юниты толерантности LoadAsync к auth-ошибке
    // до получения кредов и fail-fast прочих отказов чтения etcd).
    public Exception? RangeError { get; set; }

    // Управляемый отказ GetAsync (юниты e-services: ошибка чтения ключа/CA).
    public Exception? GetError { get; set; }

    // Управляемый отказ TxnAsync и счётчик транзакций (юниты write-once фиксации
    // динамического host-порта: NotExists-запись и повтор после отказа etcd).
    public Exception? TxnError { get; set; }
    public int TxnCalls { get; private set; }
    public List<string> TxnEndpoints { get; } = [];
    public List<string> PutEndpoints { get; } = [];

    // Число фактических чтений GetAsync (регрессия: не-api-client сервис
    // не читает etcd).
    public int GetCalls { get; private set; }

    public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
    {
        RangeCalls++;
        RangeRequests.Add((endpoint, prefix));
        if (RangeError is { } error)
            return Task.FromResult(Result<IReadOnlyList<Kv>>.Failed(error));
        // Все ключи с данным префиксом, детерминированный порядок — по ключу.
        IReadOnlyList<Kv> found = Store
            .Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new Kv(p.Key, p.Value, Revision, Version))
            .ToArray();
        return Task.FromResult(Result<IReadOnlyList<Kv>>.Success(found));
    }

    public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
    {
        GetCalls++;
        if (GetError is { } error)
            return Task.FromResult(Result<Kv?>.Failed(error));
        return Task.FromResult(Result<Kv?>.Success(
            Store.TryGetValue(key, out var value) ? new Kv(key, value, Revision, Version) : null));
    }

    public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
    {
        PutEndpoints.Add(endpoint);
        // Управляемый отказ записи: ключ в FailPutKeys — Failed без записи.
        if (FailPutKeys.Contains(key))
            return Task.FromResult(Result.Failed(new ApplicationException($"etcd put {key}: injected failure")));
        Store[key] = value;
        return Task.FromResult(Result.Success());
    }

    public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
    {
        // Точечное либо префиксное удаление — из Store.
        var keys = Store.Keys
            .Where(k => prefix
                ? k.StartsWith(keyOrPrefix, StringComparison.Ordinal)
                : k == keyOrPrefix)
            .ToArray();
        foreach (var key in keys)
            Store.Remove(key);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
    {
        TxnCalls++;
        TxnEndpoints.Add(endpoint);
        if (TxnError is { } error)
            return Task.FromResult(Result<TxnResult>.Failed(error));
        // Compare по словарю — как в FakeCoordinationGateway.
        var succeeded = req.Compare.All(c => c.Target switch
        {
            // NotExists (Equal, Num=0) — ключа нет; Exists (Greater) — ключ есть.
            TxnTarget.Version => c.Pred == TxnPredicate.Equal
                ? !Store.ContainsKey(c.Key) && c.Num == 0
                : Store.ContainsKey(c.Key),
            // ValueEqual — значение совпадает с ожидаемым.
            TxnTarget.Value => Store.TryGetValue(c.Key, out var v) && v == c.Arg,
            // Ревизии фейк не моделирует — сравнение всегда сходится.
            TxnTarget.ModRevision => true,
            _ => false,
        });
        foreach (var op in succeeded ? req.Success : req.Failure)
            Apply(op);
        return Task.FromResult(Result<TxnResult>.Success(new TxnResult(succeeded)));
    }

    // Применение операции txn-ветки к Store.
    private void Apply(TxnOp op)
    {
        switch (op)
        {
            case TxnOp.Put put:
                Store[put.Key] = put.Value;
                break;
            case TxnOp.Delete del:
            {
                var keys = Store.Keys
                    .Where(k => del.Prefix
                        ? k.StartsWith(del.Key, StringComparison.Ordinal)
                        : k == del.Key)
                    .ToArray();
                foreach (var key in keys)
                    Store.Remove(key);
                break;
            }
        }
    }

    public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
        => Task.FromResult(Result<long>.Success(1));

    public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
        => Task.FromResult(Result.Success());

    public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
        => Task.FromResult(Result.Success());

    public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result<byte[]>.Success([]));

    public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
    {
        StatusEndpoints.Add(endpoint);
        return Task.FromResult(StatusHandler is { } handler
            ? handler(endpoint)
            : Result<EtcdStatusPayload>.Success(StatusPayload));
    }

    public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
    {
        MemberListEndpoints.Add(endpoint);
        return Task.FromResult(MemberListError is { } error
            ? Result<IReadOnlyList<EtcdMember>>.Failed(error)
            : Result<IReadOnlyList<EtcdMember>>.Success(Members.ToList()));
    }

    public Task<Result<EtcdMember>> MemberAddAsync(
        string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
        => throw new NotSupportedException("member-API фейком не поддерживается");

    public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
        => throw new NotSupportedException("member-API фейком не поддерживается");

    public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
        => throw new NotSupportedException("member-API фейком не поддерживается");

    public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
    {
        AlarmEndpoints.Add(endpoint);
        return Task.FromResult(AlarmError is { } error
            ? Result<IReadOnlyList<EtcdAlarm>>.Failed(error)
            : Result<IReadOnlyList<EtcdAlarm>>.Success(Alarms.ToList()));
    }

    public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
        => Task.FromResult(Result.Success());

    public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result.Success());
}
