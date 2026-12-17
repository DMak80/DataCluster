using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using DataCluster.EtcdNode.Core;

namespace DataCluster.EtcdNode.UnitTests.Fakes;

// Один вызов фейка: операция (put-file/list/get/get-bytes/delete), ключ (для
// delete — список ключей через запятую), машина, к которой обращались, и
// sha256 из put (null — операция его не несёт).
internal sealed record FakeSnapshotS3Call(string Op, string Key, string Endpoint, string? Sha256 = null);

// Фейковая машина etcd-backup кластера (юниты клиент-пула): журнал всех
// обращений, управляемые отказы и зависания, собственное хранилище объектов.
// Ошибки — РЕАЛЬНЫЕ типы клиента (AmazonS3Exception с HTTP-статусом,
// HttpRequestException/TaskCanceledException для транспорта) и упакованы так
// же, как их упаковывает EtcdSnapshotS3 (ApplicationException с исходным
// исключением внутри): пул классифицирует отказ по этой цепочке, поэтому
// фейк, бросающий «свои» типы, доказывал бы не то поведение
// (arch/etcdnode/02-snapshots.md §4, §6).
internal sealed class FakeSnapshotS3(string endpoint, Action<FakeSnapshotS3Call>? observe = null)
    : IEtcdSnapshotS3
{
    private readonly Lock _gate = new();
    private readonly List<FakeSnapshotS3Call> _journal = [];

    // Журнал обращений (снимок): op + ключ + машина, в порядке вызовов.
    public IReadOnlyList<FakeSnapshotS3Call> Journal
    {
        get
        {
            lock (_gate)
                return _journal.ToArray();
        }
    }

    // Хранилище объектов машины и серверные часы модификации (листинг ретенции).
    public Dictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, DateTimeOffset> LastModified { get; } = new(StringComparer.Ordinal);

    // Управляемые отказы: ключ/префикс → исключение (null — операции проходят).
    public Func<string, Exception?>? PutFailure { get; set; }
    public Func<string, Exception?>? ListFailure { get; set; }
    public Func<string, Exception?>? GetFailure { get; set; }
    public Func<string, Exception?>? GetBytesFailure { get; set; }
    public Func<IReadOnlyList<string>, Exception?>? DeleteFailure { get; set; }

    // Зависание: все операции ждут отмены токена (молчащая машина) либо
    // собственный сценарий теста (HangHook получает токен операции).
    public bool HangUntilCancelled { get; set; }
    public Func<string, CancellationToken, Task>? HangHook { get; set; }

    public string Endpoint { get; } = endpoint;

    // Обращения по операции (журнал): ops = put-file/list/get/get-bytes/delete.
    public IReadOnlyList<string> Ops => Journal.Select(c => c.Op).ToArray();

    public IReadOnlyList<string> KeysOf(string op)
        => Journal.Where(c => c.Op == op).Select(c => c.Key).ToArray();

    public int CountOf(string op) => Journal.Count(c => c.Op == op);

    // Ошибка-ответ машины: HTTP-статус + код (403/500/NoSuchBucket/NoSuchKey).
    public static AmazonS3Exception HttpError(HttpStatusCode status, string errorCode = "")
        => new($"injected {status} {errorCode}".Trim(), ErrorType.Receiver, errorCode, "req-1", status);

    // «Объекта нет» — нормальный ответ машины (404/NoSuchKey).
    public static AmazonS3Exception NotFound(string errorCode = "NoSuchKey")
        => HttpError(HttpStatusCode.NotFound, errorCode);

    public async Task<Result> PutFileAsync(string key, string filePath, string? sha256Hex, CancellationToken ct)
    {
        Record("put-file", key, sha256Hex);
        try
        {
            await MaybeHangAsync(key, ct);
            if (PutFailure?.Invoke(key) is { } failure)
                return Result.Failed(Wrap($"S3 put {key}", failure));
            // Файл читается целиком — тестовые файлы мелкие (потоковость
            // проверяет продуктовый EtcdSnapshotS3, не фейк).
            var bytes = await File.ReadAllBytesAsync(filePath, ct);
            lock (_gate)
            {
                Objects[key] = bytes;
                LastModified[key] = DateTimeOffset.UnixEpoch.AddSeconds(Objects.Count);
            }

            return Result.Success();
        }
        catch (Exception e)
        {
            return Result.Failed(Wrap($"S3 put {key}", e));
        }
    }

    public async Task<Result<IReadOnlyList<EtcdS3Object>>> ListPrefixAsync(string prefix, CancellationToken ct)
    {
        Record("list", prefix);
        try
        {
            await MaybeHangAsync(prefix, ct);
            if (ListFailure?.Invoke(prefix) is { } failure)
                return Result<IReadOnlyList<EtcdS3Object>>.Failed(Wrap($"S3 list {prefix}", failure));
            lock (_gate)
            {
                IReadOnlyList<EtcdS3Object> listed = Objects
                    .Where(o => o.Key.StartsWith(prefix, StringComparison.Ordinal))
                    .OrderBy(o => o.Key, StringComparer.Ordinal)
                    .Select(o => new EtcdS3Object(o.Key, o.Value.Length,
                        LastModified.TryGetValue(o.Key, out var at) ? at : DateTimeOffset.UnixEpoch))
                    .ToArray();
                return Result<IReadOnlyList<EtcdS3Object>>.Success(listed);
            }
        }
        catch (Exception e)
        {
            return Result<IReadOnlyList<EtcdS3Object>>.Failed(Wrap($"S3 list {prefix}", e));
        }
    }

    public async Task<Result<string>> GetObjectAsync(string key, CancellationToken ct)
    {
        Record("get", key);
        try
        {
            await MaybeHangAsync(key, ct);
            if (GetFailure?.Invoke(key) is { } failure)
                return Result<string>.Failed(Wrap($"S3 get {key}", failure));
            lock (_gate)
            {
                return Objects.TryGetValue(key, out var bytes)
                    ? Result<string>.Success(System.Text.Encoding.UTF8.GetString(bytes))
                    : Result<string>.Failed(Wrap($"S3 get {key}", NotFound()));
            }
        }
        catch (Exception e)
        {
            return Result<string>.Failed(Wrap($"S3 get {key}", e));
        }
    }

    public async Task<Result<byte[]>> GetObjectBytesAsync(string key, CancellationToken ct)
    {
        Record("get-bytes", key);
        try
        {
            await MaybeHangAsync(key, ct);
            if (GetBytesFailure?.Invoke(key) is { } failure)
                return Result<byte[]>.Failed(Wrap($"S3 get {key}", failure));
            lock (_gate)
            {
                return Objects.TryGetValue(key, out var bytes)
                    ? Result<byte[]>.Success(bytes)
                    : Result<byte[]>.Failed(Wrap($"S3 get {key}", NotFound()));
            }
        }
        catch (Exception e)
        {
            return Result<byte[]>.Failed(Wrap($"S3 get {key}", e));
        }
    }

    public async Task<Result> DeleteKeysAsync(IReadOnlyList<string> keys, CancellationToken ct)
    {
        Record("delete", string.Join(",", keys));
        try
        {
            await MaybeHangAsync(string.Join(",", keys), ct);
            if (DeleteFailure?.Invoke(keys) is { } failure)
                return Result.Failed(Wrap("S3 batch-delete", failure));
            lock (_gate)
            {
                foreach (var key in keys)
                {
                    Objects.Remove(key);
                    LastModified.Remove(key);
                }
            }

            return Result.Success();
        }
        catch (Exception e)
        {
            return Result.Failed(Wrap("S3 batch-delete", e));
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // Упаковка ошибки как в EtcdSnapshotS3: пул разворачивает эту обёртку.
    private static ApplicationException Wrap(string what, Exception e)
        => new($"{what}: {e.Message}", e);

    private void Record(string op, string key, string? sha256Hex = null)
    {
        var call = new FakeSnapshotS3Call(op, key, Endpoint, sha256Hex);
        lock (_gate)
            _journal.Add(call);
        observe?.Invoke(call);
    }

    private async Task MaybeHangAsync(string key, CancellationToken ct)
    {
        if (HangHook is not null)
            await HangHook(key, ct);
        if (HangUntilCancelled)
            await Task.Delay(Timeout.Infinite, ct);
    }
}
