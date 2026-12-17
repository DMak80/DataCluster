using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core;

/// <summary>Исход подтверждённой выгрузки DR-слепка (arch/etcdnode/02-snapshots.md §2):
/// Covered — put подтверждён, статус OK записан, ретенция прошла;
/// StatusPending — put подтверждён, но статус-ключ записать не удалось (повтор
/// даст ТОТ ЖЕ ключ: локальный файл остаётся, CatchUpAsync видит сигнал
/// повтора обслуживания); RetentionPending — put и статус в порядке, но
/// ретенционный проход не удался (следующий слепок пересоберёт).
/// Ни один из исходов не является неудачей выгрузки.</summary>
public enum SnapshotExportOutcome
{
    Covered,
    StatusPending,
    RetentionPending,
}

/// <summary>Конвейер выгрузки DR-слепка агента EtcdNode (arch/etcdnode/02-snapshots.md): цель — живой резолв
/// etcd-backup кластера, bucket etcd-backups; статус/ретенция/CatchUp/пульс —
/// механика 1:1. Выгрузка — ОДИН объект: put etcd/&lt;каноническое имя&gt;.db
/// потоком файла с серверной SHA256-проверкой транспорта (файл целиком в
/// память не читается; имя уже несёт метку снятия, ревизию и sha256 — меты
/// нет, миграции нет) → ретенция N объектов (EtcdExportRetention) → статус-ключ
/// OK с семантикой покрытия: last_uploaded_unix = метка ПОКРЫВАЕМОГО слепка
/// (taken из имени, не now; инвариант IsBehind); last_object — объект этой
/// выгрузки, реально лежащий в S3; last_sha256 — наблюдаемость, в решении о
/// put не участвует. Отказ put (в пределах бюджета timeoutSec) — статус FAILED +
/// error (поля последнего успеха сохраняются) и Result.Failed: S3-транспорт
/// всегда транзиент, догоняет доводка CatchUpAsync. Всё, что происходит ПОСЛЕ
/// подтверждённого put (запись статуса, ретенция), идёт ВНЕ бюджета попытки и
/// неудачей выгрузки не является — это сигнал повторного обслуживания. Put
/// идемпотентен (тот же ключ поверх).</summary>
public sealed class SnapshotExporter(
    IEtcdGateway etcd,
    string[] etcdEndpoints,
    EtcdBackupTargetResolver resolver, // живой резолв цели etcd-backup (bucket/endpoint'ы/креды) — на каждую попытку
    Func<EtcdBackupTarget, IEtcdSnapshotS3> clientFactory, // S3-клиент цели, per-попытку (IAsyncDisposable)
    int retentionObjects,
    int timeoutSec,
    int intervalMin,
    Action? pulse = null, // пульс активности цикла выгрузки: S3-шаги — «пульс конечного вызова» (arch/etcdnode/08-operability.md §3)
    TimeSpan? pulsePeriod = null)
{
    // Период пульса — полокна проверки watchdog (инъекция от хоста;
    // дефолт — полокна при дефолтных опциях).
    private TimeSpan PulsePeriod => pulsePeriod ?? TimeSpan.FromSeconds(10);

    /// <summary>Выгрузка ОДНОГО слепка: put файла потоком под бюджетом timeoutSec,
    /// затем запись статуса и ретенция вне бюджета. snapshotName — каноническое
    /// имя файла (несёт taken/revision/sha256); нераспознанное имя — отказ с
    /// статусом FAILED (выгружать нечего: имя и есть мета).</summary>
    public async Task<Result<SnapshotExportOutcome>> ExportAsync(
        string snapshotName, string localFilePath, CancellationToken ct)
    {
        // Живой резолв цели (arch/etcdnode/02-snapshots.md) и прошлый статус — ОДИН раз на попытку;
        // Failed-резолв → статус FAILED с маркер-текстом ошибки (поля
        // последнего успеха сохраняются).
        var target = await resolver.ResolveAsync(ct);
        var lastStatus = await ReadStatusAsync(ct);
        if (!target.IsSuccess)
            return await FailAsync(
                lastStatus.IsSuccess ? lastStatus.Value : null,
                target.Error!, ct);
        if (!lastStatus.IsSuccess)
            return await FailAsync(lastStatus.Value, lastStatus.Error!, ct);
        var last = lastStatus.Value;

        // Каноническое имя — единственный носитель меты слепка.
        if (!EtcdSnapshotName.TryParse(snapshotName, out var taken, out _, out var sha256Hex))
            return await FailAsync(
                last, new ApplicationException($"snapshot name is not canonical: {snapshotName}"), ct);

        // S3-клиент — per-попытку, из резолва цели.
        await using var s3 = clientFactory(target.Value);

        var size = new FileInfo(localFilePath).Length;
        var objKey = $"{EtcdExportRetention.Prefix}{snapshotName}"; // etcd/snapshot-<канон>.db

        // Бюджет попытки — ровно на put: транзиент S3 не тормозит снятие слепков.
        Result put;
        using (var step = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            step.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
            put = await PulseAsync(
                token => s3.PutFileAsync(objKey, localFilePath, sha256Hex, token), step.Token);
        }

        if (!put.IsSuccess)
            return await FailAsync(last, put.Error!, ct); // статус — вне бюджета

        // Покрытие достигнуто (put подтверждён сервером): дальше — обслуживание
        // ВНЕ бюджета, его неудача выгрузкой не является.
        var statusPut = await PutStatusAsync(
            EtcdSnapshotStatusJson.Ok(taken, objKey, sha256Hex, size, intervalMin), ct);

        // Ретенция — ВСЕГДА (даже если статус не записался): удалённое лишнее
        // не мешает повтору, а повтор идёт тем же ключом.
        var retention = await ApplyRetentionAsync(
            s3, ct, currentKey: objKey, lastObjectKey: last?.LastObject);

        if (!statusPut.IsSuccess)
            return Result<SnapshotExportOutcome>.Success(SnapshotExportOutcome.StatusPending);
        return retention.IsSuccess
            ? Result<SnapshotExportOutcome>.Success(SnapshotExportOutcome.Covered)
            : Result<SnapshotExportOutcome>.Success(SnapshotExportOutcome.RetentionPending);
    }

    /// <summary>Доводка отстающей выгрузки: отставание — по СТАТУС-ключу
    /// (EtcdSnapshotStatus.IsBehind: FAILED, либо ключа нет, либо новейший
    /// локальный слепок снят позже подтверждённого покрытия), а не по факту доводки;
    /// второе слагаемое — сигнал повтора обслуживания (локальный файл остался
    /// из-за исхода StatusPending/RetentionPending или неудачной уборки):
    /// повтор идёт ТЕМ ЖЕ ключом. Возврат: true — выгрузка отстаёт (в т.ч. FAILED
    /// при ПУСТОМ томе: догонять нечего, но короткий сон важнее полного
    /// интервала — сигнал оператору); false — здорова (безделье). При отставании
    /// новейший канонический локальный слепок (если есть) уезжает тем же
    /// конвейером ExportAsync (резолв цели + S3-клиент per-попытку) — успешный
    /// проход продвигает last_uploaded_unix и закрывает отставание;
    /// промежуточные невыгруженные слепки — нижние ревизии того же ряда,
    /// восстановление интересует только последний. Ошибка re-export → Failed
    /// (короткий сон).</summary>
    public async Task<Result<bool>> CatchUpAsync(string snapshotsDir, CancellationToken ct)
    {
        var statusResult = await ReadStatusAsync(ct);
        if (!statusResult.IsSuccess)
            return Result<bool>.Failed(statusResult.Error!);
        var status = statusResult.Value;

        var latest = SnapshotVolume.LatestCanonicalFile(snapshotsDir);
        long? taken = latest is not null
                      && EtcdSnapshotName.TryParse(Path.GetFileName(latest), out var takenUnix, out _, out _)
            ? takenUnix
            : null;

        var behind = EtcdSnapshotStatus.IsBehind(status, taken)
                     || (status?.LastUploadedUnix is { } uploaded && taken == uploaded);
        if (!behind)
            return Result<bool>.Success(false); // здорова — безделье

        if (latest is null)
            return Result<bool>.Success(true); // отстаёт (FAILED), догонять нечего

        var exported = await ExportAsync(Path.GetFileName(latest), latest, ct);
        return exported.IsSuccess
            ? Result<bool>.Success(true)
            : Result<bool>.Failed(exported.Error!);
    }

    /// <summary>Чтение статус-ключа (failover по endpoints, паттерн WalStatusWriter);
    /// null-значение = ключа ещё нет.</summary>
    public async Task<Result<EtcdSnapshotStatus?>> ReadStatusAsync(CancellationToken ct)
    {
        Result<Kv?> last = default;
        foreach (var endpoint in etcdEndpoints)
        {
            var got = await etcd.GetAsync(endpoint, EtcdSnapshotStatusJson.Key, ct);
            if (!got.IsSuccess)
            {
                last = got; // отказ — следующий endpoint
                continue;
            }

            return got.Value is not { } kv
                ? Result<EtcdSnapshotStatus?>.Success(null)
                : Result<EtcdSnapshotStatus?>.Success(EtcdSnapshotStatusJson.Parse(kv.Value));
        }

        return Result<EtcdSnapshotStatus?>.Failed(last.Error
            ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    // Ретенция: list префикса → чистый отбор → batch-delete. Клиент —
    // per-попытку из ExportAsync (тот же резолв цели). currentKey — объект
    // только что подтверждённой выгрузки, lastObjectKey — объект прошлого
    // успеха: оба не удаляются.
    private async Task<Result> ApplyRetentionAsync(
        IEtcdSnapshotS3 s3, CancellationToken ct, string? currentKey = null, string? lastObjectKey = null)
    {
        var listed = await PulseAsync(token => s3.ListPrefixAsync(EtcdExportRetention.Prefix, ct: token), ct);
        if (!listed.IsSuccess)
            return Result.Failed(listed.Error!);
        var stale = EtcdExportRetention.Select(listed.Value, retentionObjects, currentKey, lastObjectKey);
        return stale.Count == 0
            ? Result.Success()
            : await PulseAsync(token => s3.DeleteKeysAsync(stale, token), ct);
    }

    // Неудача put: статус FAILED + error, поля последнего успеха сохраняются.
    // Запись статуса — под ВНЕШНИМ токеном (не под бюджетом попытки): бюджет
    // мог исчерпаться на упавшем S3-put, а FAILED обязан доехать до etcd —
    // это быстрый локальный put, не S3-вызов. Отказ записи статуса не
    // маскирует исходную ошибку (алерт stale заметит).
    private async Task<Result<SnapshotExportOutcome>> FailAsync(
        EtcdSnapshotStatus? lastOk, Exception error, CancellationToken ct)
    {
        await PutStatusAsync(EtcdSnapshotStatusJson.Failed(lastOk, error.Message, intervalMin), ct);
        return Result<SnapshotExportOutcome>.Failed(error);
    }

    private async Task<Result> PutStatusAsync(string json, CancellationToken ct)
    {
        Result last = default;
        foreach (var endpoint in etcdEndpoints)
        {
            var put = await etcd.PutAsync(endpoint, EtcdSnapshotStatusJson.Key, json, lease: null, ct);
            if (put.IsSuccess)
                return Result.Success();
            last = put;
        }

        return Result.Failed(last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    // Новейший локальный слепок — только каноническое имя (снятие SnapshotJob
    // без переименования слепком не считается).
    public static string? LatestLocalFile(string dir) => SnapshotVolume.LatestCanonicalFile(dir);

    /// <summary>S3-вызов с пульсом активности цикла выгрузки (arch/etcdnode/08-operability.md §3
    /// «пульс конечного внешнего вызова»): пер-попыточный таймаут несёт
    /// S3-клиент, бюджет попытки — linked-CTS ExportAsync; пульс живёт ровно
    /// вокруг вызова. Пульс — канал активности цикла, поэтому Action, а не
    /// ILoopProgress.</summary>
    private async Task<Result<T>> PulseAsync<T>(
        Func<CancellationToken, Task<Result<T>>> call, CancellationToken ct)
    {
        using var timer = pulse is null
            ? null
            : new Timer(_ => pulse(), null, TimeSpan.Zero, PulsePeriod);
        return await call(ct);
    }

    // Негенерик-перегрузка: вызовы без значения (put/delete → Result).
    private async Task<Result> PulseAsync(
        Func<CancellationToken, Task<Result>> call, CancellationToken ct)
    {
        using var timer = pulse is null
            ? null
            : new Timer(_ => pulse(), null, TimeSpan.Zero, PulsePeriod);
        return await call(ct);
    }
}
