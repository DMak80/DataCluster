using DataCluster.Shared.Core;

namespace DataCluster.Shared.Etcd.Client;

// Клиент etcd через HTTP JSON gateway /v3/*: union воркеров (Pg/Kfw) и панели.
// Методы принимают endpoint явно: выбор/ротация «активного» — задача цикла App/refresher.
// Все мутации /clusters/ — только держателем клэйма и только через txn-compare.
public interface IEtcdGateway
{
    // Префиксный range: POST /v3/kv/range {"key": b64, "range_end": b64}.
    Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct);

    // Точечное чтение: range по ключу с инкрементированным range_end; null = ключа нет.
    Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct);

    // POST /v3/kv/put — запись (lease != null → ключ исчезнет по истечении TTL).
    Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct);

    // POST /v3/kv/deleterange — точечное (prefix=false) или префиксное удаление.
    Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct);

    // POST /v3/kv/txn: compare + success/failure-ветки (put/delete); compare не сошёлся → Succeeded=false.
    Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct);

    // POST /v3/lease/grant → ID нового lease (TTL секунд).
    Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct);

    // POST /v3/lease/revoke — досрочное освобождение lease (ключи под ним удаляются).
    Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct);

    // POST /v3/lease/keepalive — один цикл продления; TTL<=0/ошибка → Failed (lease потерян).
    Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct);

    // POST /v3/snapshot/save — бинарный слепок БД etcd.
    Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct);

    // Статус: полный payload (панель) + Revision из header.revision (воркеры — compaction).
    Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct);

    // POST /v3/cluster/member/list.
    Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct);

    // POST /v3/cluster/member/add — член по peer-URL (isLearner=true: безголосый
    // learner до promote); name — имя managed-узла (arch/etcdnode/04-placement.md
    // §2.1), при непустом значении передаётся полем name в тело запроса.
    Task<Result<EtcdMember>> MemberAddAsync(
        string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct);

    // POST /v3/cluster/member/remove — вывод члена (ID — decimal-строка protojson).
    Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct);

    // POST /v3/cluster/member/promote — перевод learner в voting-члена (отказ
    // not-in-sync — обычная ошибка HTTP → Result.Failed, ретраи вызывающим).
    Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct);

    // POST /v3/maintenance/transfer-leadership — передача лидерства raft-кластера
    // целевому члену (move-leader; arch/etcdnode/processes/d-seed-lifecycle.md).
    // Endpoint — текущий лидер etcd; отказ/таймаут — Result.Failed (вызывающий
    // повторяет на следующем тике и себя не выводит).
    // Дефолтная реализация — для существующих фейков прочих доменов (Pg/Kafka/
    // Valkey/S3/AdminPanel), не участвующих в move-leader; реальный транспорт —
    // EtcdGateway. Новый метод не ломает их сборку.
    Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
        => Task.FromResult(Result.Failed(
            new NotSupportedException("move-leader is not implemented by this etcd gateway")));

    // POST /v3/maintenance/alarm.
    Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct);

    // POST /v3/kv/compaction — сжатие истории до указанной ревизии (кластерная операция).
    Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct);

    // POST /v3/maintenance/defragment — дефрагментация БД на конкретной ноде.
    Task<Result> DefragmentAsync(string endpoint, CancellationToken ct);

    // --- Auth-операции etcd (arch/etcdnode/10-etcd-auth.md §6; процесс g) ---
    // Форма — default-члены интерфейса (прецедент — MoveLeaderAsync выше):
    // существующие тестовые реализации IEtcdGateway правок не требуют.
    // Ошибка «user already exists» — идемпотентный успех (10 §6).

    // POST /v3/auth/user/add — создание учётной записи (пароль не логируется).
    Task<Result> AuthUserAddAsync(string endpoint, string user, string password, CancellationToken ct)
        => Task.FromResult(Result.Failed(
            new NotSupportedException("auth user add is not implemented by this etcd gateway")));

    // POST /v3/auth/user/grant — выдача роли учётной записи (роль root предопределена
    // etcd). Путь — /v3/auth/user/grant (факт etcd v3.5.21; плановый grant-role → 404).
    Task<Result> AuthUserGrantRoleAsync(string endpoint, string user, string role, CancellationToken ct)
        => Task.FromResult(Result.Failed(
            new NotSupportedException("auth user grant is not implemented by this etcd gateway")));

    // POST /v3/auth/enable — включение аутентификации; повторное включение при
    // уже включённом auth — идемпотентный успех (10 §6).
    Task<Result> AuthEnableAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result.Failed(
            new NotSupportedException("auth enable is not implemented by this etcd gateway")));

    // POST /v3/auth/status — состояние аутентификации.
    Task<Result<EtcdAuthStatus>> AuthStatusAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result<EtcdAuthStatus>.Failed(
            new NotSupportedException("auth status is not implemented by this etcd gateway")));
}

// Состояние аутентификации etcd (POST /v3/auth/status).
public sealed record EtcdAuthStatus(bool Enabled);

// Цель сравнения в txn-compare.
public enum TxnTarget
{
    Version,
    Value,
    ModRevision,
}

// Предикат сравнения (proto: EQUAL=0, GREATER=1).
public enum TxnPredicate
{
    Equal,
    Greater,
}

// Compare-условие txn: для Value — Arg (plain-строка), для Version/ModRevision — Num.
public sealed record TxnCompare(string Key, TxnTarget Target, TxnPredicate Pred, string Arg, long Num)
{
    // Ключа нет (version==0) — примитив захвата клэймов.
    public static TxnCompare NotExists(string key)
        => new(key, TxnTarget.Version, TxnPredicate.Equal, string.Empty, 0);

    // Ключ существует (version > 0) — примитив условного снятия заявок.
    public static TxnCompare Exists(string key)
        => new(key, TxnTarget.Version, TxnPredicate.Greater, string.Empty, 0);

    // Значение ключа равно ожидаемому — примитив конкурентного flip routing (документ pg вне скоупа).
    public static TxnCompare ValueEqual(string key, string expected)
        => new(key, TxnTarget.Value, TxnPredicate.Equal, expected, 0);

    // Ключ не менялся с момента чтения — примитив перезаписи config.
    public static TxnCompare ModRevisionEqual(string key, long modRevision)
        => new(key, TxnTarget.ModRevision, TxnPredicate.Equal, string.Empty, modRevision);
}

// Операция txn-ветки: put (с lease) либо delete (точечный/префиксный).
public abstract record TxnOp
{
    public sealed record Put(string Key, string Value, long? Lease) : TxnOp;

    public sealed record Delete(string Key, bool Prefix) : TxnOp;
}

// Тело txn: compare-условия + ветки success/failure.
public sealed record TxnRequest(
    IReadOnlyList<TxnCompare> Compare,
    IReadOnlyList<TxnOp> Success,
    IReadOnlyList<TxnOp> Failure)
{
    public static TxnRequest Of(IReadOnlyList<TxnCompare> compare, IReadOnlyList<TxnOp> success)
        => new(compare, success, []);
}

// Итог txn: сошёлся ли compare.
public sealed record TxnResult(bool Succeeded);
