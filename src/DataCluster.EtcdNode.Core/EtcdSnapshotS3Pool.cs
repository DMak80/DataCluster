using System.Net;
using System.Net.Sockets;
using Amazon.Runtime;
using Amazon.S3;

namespace DataCluster.EtcdNode.Core;

/// <summary>Клиент-пул машин etcd-backup кластера (arch/etcdnode/02-snapshots.md §4, §6):
/// выгрузка адресуется ко ВСЕМ машинам кластера из ключа endpoints, отказ
/// машины не отменяет операцию — перебор идёт к следующей в ТОЙ ЖЕ попытке.
/// Бюджеты канона: попытка (attemptBudget = TimeoutSec операции, передаёт
/// вызывающий) ограничивает S3-шаги ДО подтверждённого put; операция к ОДНОЙ
/// машине — min(10 с, остаток бюджета); ретенция (list/delete) — вне бюджета
/// с верхней границей 30 с. Ретраи — только put и только по СЕТЕВЫМ ошибкам
/// (пауза 1 с, до 3 попыток) внутри срока операции; ответ машины ошибкой
/// (403/5xx) — отказ цели без ретраев. Исключение отказавшей цели — общий на
/// процесс breaker (окно 45 с, EtcdS3NodeBreaker). Внутренние ретраи SDK
/// выключены (maxErrorRetry: 0). Текст исчерпания и различение источников
/// отмены — по канону.</summary>
public sealed class EtcdSnapshotS3Pool : IEtcdSnapshotS3
{
    /// <summary>Попыток put внутри операции цели (сетевые ошибки) — по канону.</summary>
    public const int MaxPutAttempts = 3;

    /// <summary>Верхняя граница операции к ОДНОЙ машине — 10 с (по канону).</summary>
    public static readonly TimeSpan DefaultPerTargetTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Верхняя граница ретенционной операции (вне бюджета попытки) — 30 с.</summary>
    public static readonly TimeSpan DefaultRetentionTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Пауза между сетевыми ретраями put — 1 с (по канону).</summary>
    public static readonly TimeSpan DefaultRetryPause = TimeSpan.FromSeconds(1);

    private readonly IReadOnlyList<string> _endpoints;
    private readonly EtcdS3NodeBreaker _breaker;
    private readonly TimeSpan? _attemptBudget;
    private readonly TimeSpan _perTargetTimeout;
    private readonly TimeSpan _retentionTimeout;
    private readonly TimeSpan _retryPause;
    private readonly Func<string, TimeSpan, IEtcdSnapshotS3> _targetFactory;
    private readonly TimeProvider _clock;

    // Момент создания пула: остаток бюджета попытки считается от него.
    private readonly DateTimeOffset _createdAt;

    // Клиенты целей: пара (endpoint, срок операции) — свой таймаут клиента
    // на бюджетируемые и ретенционные операции.
    private readonly Dictionary<(string Endpoint, TimeSpan Timeout), IEtcdSnapshotS3> _cache = new();
    private readonly Lock _cacheGate = new();

    public EtcdSnapshotS3Pool(
        IReadOnlyList<string> endpoints, string bucket, string accessKey, string secretKey,
        EtcdS3NodeBreaker breaker, string? caBundlePath = null,
        TimeSpan? attemptBudget = null, TimeSpan? perTargetTimeout = null,
        TimeSpan? retentionTimeout = null, TimeSpan? retryPause = null,
        Func<string, TimeSpan, IEtcdSnapshotS3>? targetFactory = null,
        TimeProvider? clock = null)
    {
        _endpoints = endpoints;
        _breaker = breaker;
        _attemptBudget = attemptBudget;
        _perTargetTimeout = perTargetTimeout ?? DefaultPerTargetTimeout;
        _retentionTimeout = retentionTimeout ?? DefaultRetentionTimeout;
        _retryPause = retryPause ?? DefaultRetryPause;
        // Прод-клиент цели: свой таймаут операции + внутренние ретраи SDK
        // выключены (политика повторов — перебор целей + breaker + ретраи put).
        _targetFactory = targetFactory ?? ((endpoint, timeout) => new EtcdSnapshotS3(
            endpoint, bucket, accessKey, secretKey, caBundlePath, timeout, maxErrorRetry: 0));
        _clock = clock ?? TimeProvider.System;
        _createdAt = _clock.GetUtcNow();
    }

    public Task<Result> PutFileAsync(string key, string filePath, string? sha256Hex, CancellationToken ct)
        => RunAsync(
            $"put {key}", budgeted: true, ct,
            (client, token) => client.PutFileAsync(key, filePath, sha256Hex, token),
            retryTransport: true,
            // Для put отказа не бывает «объекта нет»: любая неудача записи —
            // отказ цели (по канону).
            notFoundIsAnswer: false);

    public Task<Result<IReadOnlyList<EtcdS3Object>>> ListPrefixAsync(string prefix, CancellationToken ct)
        => RunAsync(
            $"list {prefix}", budgeted: false, ct,
            (client, token) => client.ListPrefixAsync(prefix, token));

    public Task<Result<string>> GetObjectAsync(string key, CancellationToken ct)
        => RunAsync(
            $"get {key}", budgeted: true, ct,
            (client, token) => client.GetObjectAsync(key, token));

    public Task<Result<byte[]>> GetObjectBytesAsync(string key, CancellationToken ct)
        => RunAsync(
            $"get {key}", budgeted: true, ct,
            (client, token) => client.GetObjectBytesAsync(key, token));

    public Task<Result> DeleteKeysAsync(IReadOnlyList<string> keys, CancellationToken ct)
        => keys.Count == 0
            ? Task.FromResult(Result.Success()) // удалять нечего — успех без обращений
            : RunAsync(
                $"batch-delete {keys.Count} key(s)", budgeted: false, ct,
                (client, token) => client.DeleteKeysAsync(keys, token));

    // ── Перебор целей ─────────────────────────────────────────────────────

    /// <summary>Порядок перебора: цели по списку, исключённые окном пропускаются;
    /// исключены ВСЕ — перебор всё равно начинается с первой цели по списку
    /// (отказа без единого обращения не бывает — по канону).</summary>
    private IReadOnlyList<string> Order()
    {
        var alive = _endpoints.Where(e => !_breaker.IsExcluded(e, out _)).ToArray();
        return alive.Length > 0 ? alive : _endpoints.ToArray();
    }

    /// <summary>Остаток бюджета попытки; null — бюджет не задан (без ограничения).</summary>
    private TimeSpan? Remaining()
        => _attemptBudget is { } budget ? budget - (_clock.GetUtcNow() - _createdAt) : null;

    /// <summary>Срок операции к ОДНОЙ машине: бюджетируемая — min(10 с, остаток),
    /// ретенционная — 30 с вне бюджета попытки (по канону).</summary>
    private TimeSpan OperationTimeout(bool budgeted, out bool budgetOver)
    {
        budgetOver = false;
        if (!budgeted)
            return _retentionTimeout;
        var remaining = Remaining();
        if (remaining is { } left && left <= TimeSpan.Zero)
        {
            budgetOver = true;
            return TimeSpan.Zero;
        }

        return remaining is { } rest && rest < _perTargetTimeout ? rest : _perTargetTimeout;
    }

    /// <summary>Обёртка над проходом перебора для операций со значением.</summary>
    private async Task<Result<T>> RunAsync<T>(
        string operation, bool budgeted, CancellationToken ct,
        Func<IEtcdSnapshotS3, CancellationToken, Task<Result<T>>> call,
        bool retryTransport = false, bool notFoundIsAnswer = true)
    {
        var value = default(T)!;
        var result = await RunAsync(operation, budgeted, ct, async (client, token) =>
        {
            var result = await call(client, token);
            if (result.IsSuccess)
                value = result.Value;
            return (Result)result;
        }, retryTransport, notFoundIsAnswer);
        return result.IsSuccess
            ? Result<T>.Success(value)
            : Result<T>.Failed(result.Error!);
    }

    /// <summary>Проход перебора для одной операции: до первого успеха; исход —
    /// успех, исходная ошибка «объекта нет» (любой такой ответ машины отменяет
    /// текст исчерпания) либо текст исчерпания списка целей.</summary>
    private async Task<Result> RunAsync(
        string operation, bool budgeted, CancellationToken ct,
        Func<IEtcdSnapshotS3, CancellationToken, Task<Result>> call,
        bool retryTransport = false, bool notFoundIsAnswer = true)
    {
        if (_endpoints.Count == 0)
            return Result.Failed(new ApplicationException(
                $"S3 pool exhausted: {operation} — no targets"));

        var failedTargets = 0;
        Exception? lastFailure = null;
        Exception? notFoundError = null;
        var calls = 0;

        foreach (var endpoint in Order())
        {
            var timeout = OperationTimeout(budgeted, out var budgetOver);
            if (budgetOver)
            {
                // До первого обращения — бюджетный текст (машин ещё не трогали);
                // позже — исчерпание по уже опрошенным целям.
                if (calls == 0)
                    return Result.Failed(BudgetOver(operation));
                break;
            }

            calls++;
            var attempt = await AttemptAsync(endpoint, timeout, ct, call, retryTransport, notFoundIsAnswer);
            switch (attempt.Kind)
            {
                case AttemptKind.Success:
                    _breaker.MarkSucceeded(endpoint);
                    return attempt.Result;
                case AttemptKind.NotFound:
                    // Ответ машины «объекта нет»: она жива — исключение снимается,
                    // объект ищется на следующей цели.
                    _breaker.MarkSucceeded(endpoint);
                    notFoundError ??= attempt.Result.Error;
                    continue;
                case AttemptKind.AttemptCancelled:
                    // Внешняя отмена/бюджет попытки: машина НЕ виновата.
                    return attempt.Result;
                default:
                    failedTargets++;
                    lastFailure = attempt.Result.Error;
                    _breaker.MarkFailed(endpoint, attempt.Result.Error!.Message);
                    continue;
            }
        }

        if (notFoundError is not null)
            return Result.Failed(notFoundError); // исходная ошибка отсутствия, без исчерпания
        if (failedTargets > 0)
            return Result.Failed(new ApplicationException(
                $"S3 pool exhausted: {operation} — all {failedTargets} target(s) are unavailable: " +
                lastFailure!.Message));
        return Result.Failed(BudgetOver(operation));
    }

    private Exception BudgetOver(string operation)
        => new ApplicationException(
            $"S3 attempt budget is over before {operation} " +
            $"(TimeoutSec={_attemptBudget!.Value.TotalSeconds:0})");

    // ── Операция к одной цели ─────────────────────────────────────────────

    private enum AttemptKind
    {
        Success,
        NotFound,
        Failed,
        TargetTimeout,
        AttemptCancelled,
    }

    private readonly record struct Attempt(AttemptKind Kind, Result Result);

    /// <summary>Операция к ОДНОЙ цели под СВОИМ сроком (CancelAfter) и внешним
    /// токеном. Источники отмены разведены (по канону): истечение своего срока —
    /// ОТКАЗ МАШИНЫ (проверяется первым, даже при отменённой попытке), внешняя
    /// отмена — попытка прекращается, машина не виновата. Ретраи — только put
    /// и только по сетевой ошибке, внутри срока операции.</summary>
    private async Task<Attempt> AttemptAsync(
        string endpoint, TimeSpan timeout, CancellationToken ct,
        Func<IEtcdSnapshotS3, CancellationToken, Task<Result>> call,
        bool retryTransport, bool notFoundIsAnswer)
    {
        var client = Target(endpoint, timeout);
        using var deadline = new CancellationTokenSource();
        deadline.CancelAfter(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);

        for (var attempt = 1; ; attempt++)
        {
            Result result;
            try
            {
                result = await call(client, linked.Token);
            }
            catch (Exception e)
            {
                result = Result.Failed(e);
            }

            if (result.IsSuccess)
                return new Attempt(AttemptKind.Success, result);
            if (deadline.IsCancellationRequested)
                return new Attempt(AttemptKind.TargetTimeout, result);
            if (notFoundIsAnswer && IsNotFound(result.Error))
                return new Attempt(AttemptKind.NotFound, result);
            if (ct.IsCancellationRequested)
                return new Attempt(AttemptKind.AttemptCancelled, result);
            if (!retryTransport || !IsTransportFailure(result.Error) || attempt >= MaxPutAttempts)
                return new Attempt(AttemptKind.Failed, result);

            // Пауза между сетевыми попытками — внутри срока операции цели.
            try
            {
                await Task.Delay(_retryPause, linked.Token);
            }
            catch (OperationCanceledException)
            {
                return new Attempt(
                    deadline.IsCancellationRequested ? AttemptKind.TargetTimeout : AttemptKind.AttemptCancelled,
                    result);
            }
        }
    }

    /// <summary>Клиент цели — кэш по паре (endpoint, срок операции).</summary>
    private IEtcdSnapshotS3 Target(string endpoint, TimeSpan timeout)
    {
        lock (_cacheGate)
        {
            if (_cache.TryGetValue((endpoint, timeout), out var cached))
                return cached;
            var created = _targetFactory(endpoint, timeout);
            _cache[(endpoint, timeout)] = created;
            return created;
        }
    }

    // ── Классификация ошибок ──────────────────────────────────────────────

    /// <summary>Сетевая ошибка (обрыв/таймаут соединения) — единственная причина
    /// ретрая put (по канону). Ответ машины ошибкой — AmazonServiceException с
    /// HTTP-статусом — сетью НЕ считается; сервисное исключение без статуса и
    /// цепочка InnerException (транспорт) — считается.</summary>
    internal static bool IsTransportFailure(Exception? error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is AmazonServiceException service)
                return (int)service.StatusCode == 0;
            if (current is HttpRequestException or SocketException or IOException
                or TimeoutException or TaskCanceledException or WebException)
                return true;
        }

        return false;
    }

    /// <summary>Ответ машины «объекта нет» (404/NoSuchKey) — не отказ цели
    /// (по канону). NoSuchBucket — ошибка ОПЕРАЦИИ, а не отсутствие объекта.</summary>
    internal static bool IsNotFound(Exception? error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is not AmazonS3Exception s3)
                continue;
            if (string.Equals(s3.ErrorCode, "NoSuchBucket", StringComparison.Ordinal))
                return false;
            if (s3.StatusCode == HttpStatusCode.NotFound
                || string.Equals(s3.ErrorCode, "NoSuchKey", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public async ValueTask DisposeAsync()
    {
        IEtcdSnapshotS3[] clients;
        lock (_cacheGate)
        {
            clients = _cache.Values.ToArray();
            _cache.Clear();
        }

        foreach (var client in clients)
            await client.DisposeAsync();
    }
}
