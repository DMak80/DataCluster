using System.Security.Cryptography;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;
using DataCluster.Shared.Etcd.Maintenance;

namespace DataCluster.EtcdNode.App.Loops;

// Цикл DR-слепков агента EtcdNode (arch/etcdnode/processes/c-snapshot-export.md,
// arch/etcdnode/01-agent.md §2/§4): лидер ClaimStore исполняет тик C1–C5
// (доводка → решение с фильтром важности → снятие со СВОЕГО localhost →
// выгрузка → обслуживание контура → повторный расчёт отставания); не-лидер —
// попытка захвата через гейт лидерства и сон скана. Координация
// localhost-only: отказ своего etcd у лидера — тик работу не исполняет,
// статус НЕ пишется (ветка F); гейт лидерства (arch/etcdnode/08-operability.md
// §1) освобождает удерживаемый клейм — снимает локальный lease/гвард, пытается
// удалить ключ/отозвать lease через локальный etcd; если etcd недоступен —
// ключ/lease гаснут по TTL ≤ 15 с; работу и статус пишет новый лидер.
// Старт/диспоуз ClaimStore — у KeepaliveLoop (единственный владелец в процессе).
internal sealed class SnapshotLoop(
    EtcdNodeOptionsProvider options,
    ClaimStore claims,
    IEtcdGateway etcd,
    TimeProvider clock,
    EtcdS3NodeBreaker breaker,
    ILogger<SnapshotLoop> logger,
    EtcdAuthGate authGate,
    EtcdLeaderGate leaderGate,
    DataCluster.Shared.Metrics.Worker.WorkerMetricsInstrumentation metrics) : BackgroundService
{
    // Свой узел — всегда первый (координация/снятие/статус, arch/etcdnode/01-agent.md §2).
    private const string Localhost = EtcdDomainKeys.LocalEndpoint;

    // Локальный том слепков СВОЕГО узла (volume <name>-snapshots,
    // arch/etcdnode/04-placement.md §2.1).
    private const string SnapshotsDir = "/snapshots";

    // Эталонная карта key→mod_revision последней успешной выгрузки (память
    // процесса лидера, arch/etcdnode/02-snapshots.md §3): нет карты (старт/
    // смена лидера) — первый тик внеочередной (RPO-консервативно).
    private Dictionary<string, long>? _baseline;
    private long? _baselineRevision;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Гейт auth (задача 6, g §1): цикл не стартует, пока EtcdAuthProcess не
        // подтвердил креды (снятие слепков — только после auth).
        try
        {
            await authGate.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return; // остановка хоста во время бутстрапа — цикл не стартовал
        }

        try
        {
            // Сирота (файл без канонического имени — крах между save и
            // переименованием) слепком не считается: удаляется с WARN при
            // старте агента (arch/etcdnode/02-snapshots.md §2).
            SnapshotVolume.CleanupOrphans(SnapshotsDir, msg => logger.LogWarning("{Message}", msg));

            while (!stoppingToken.IsCancellationRequested)
            {
                // Гейт лидерства (08-operability.md §1): etcdNode-лидер только на
                // ноде, где локальный etcd — лидер etcd-кластера; не подтверждено —
                // клейм не берётся, а удерживаемый освобождается.
                var leadership = await leaderGate.ReconcileLeadershipAsync(stoppingToken);
                if (!leadership.IsSuccess && leadership.Error is { } gateError)
                    logger.LogWarning(gateError, "etcdnode leadership gate failed: {Message}", gateError.Message);

                if (leadership.IsSuccess && leadership.Value)
                {
                    try
                    {
                        // Cancellation-гвард лидерства (документ pg вне скоупа): потеря
                        // leader-lease прерывает тик и сон тика.
                        using var leaderLease = CancellationTokenSource.CreateLinkedTokenSource(
                            stoppingToken, claims.LeaderToken);
                        var behind = await TickLeaderAsync(leaderLease.Token);

                        // C5-сон: отставание/FAILED — RetryIntervalSec (RPO-окно
                        // транзиента закрывается минутами), здоровый контур —
                        // короткий скан.
                        var snapshot = options.Current;
                        var sleep = behind
                            ? TimeSpan.FromSeconds(snapshot.Snapshots.RetryIntervalSec)
                            : TimeSpan.FromSeconds(snapshot.Loops.ScanIntervalSec);
                        await Task.Delay(sleep, leaderLease.Token);
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        // Потеря leader-lease прервала тик: не ошибка — цикл
                        // продолжит как не-лидер и пере-захватит ≤ TTL + тик скана.
                        logger.LogWarning("etcdnode leadership lost mid-tick");
                    }
                    catch (Exception ex)
                    {
                        // Не-OCE отказ тика НЕ валит хост (смерть агента =
                        // остановка и слепков всего узла): лог + короткий сон
                        // RetryIntervalSec; следующий тик перепроверит всё.
                        logger.LogError(ex, "etcdnode leader tick failed unexpectedly: {Message}",
                            ex.Message);
                        metrics.LoopTick("snapshot", ok: false);
                        using var retrySleep = CancellationTokenSource.CreateLinkedTokenSource(
                            stoppingToken, claims.LeaderToken);
                        try
                        {
                            await Task.Delay(
                                TimeSpan.FromSeconds(options.Current.Snapshots.RetryIntervalSec), retrySleep.Token);
                        }
                        catch (OperationCanceledException)
                        {
                            // лидерство ушло живому узлу — сон не нужен
                        }
                    }
                }
                else
                {
                    // Не лидер: сон скана до следующей попытки захвата
                    // (актуальный интервал — из снапшота настроек).
                    await Task.Delay(
                        TimeSpan.FromSeconds(options.Current.Loops.ScanIntervalSec), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // штатная остановка host'а
        }
    }

    // Тик лидера C1–C5. Возврат — отставание выгрузки (сон RetryIntervalSec).
    private async Task<bool> TickLeaderAsync(CancellationToken ct)
    {
        var snapshotOpts = options.Current.Snapshots;

        // Статус/экспорт/бэкап — только к локальной ноде (localhost): etcdNode-
        // лидер стоит на ноде etcd-лидера (08-operability.md §1), failover по
        // членам для статуса/бэкапа не используется. Выгрузка идёт через пул
        // ВСЕХ машин цели (перебор, окно 45 с, бюджеты) — отказ одной машины
        // выгрузку не отменяет.
        var exporter = new SnapshotExporter(
            etcd, [Localhost],
            new EtcdBackupTargetResolver(etcd, [Localhost]),
            t => new EtcdSnapshotS3Pool(
                t.Endpoints, t.Bucket, t.AccessKey, t.SecretKey, breaker,
                options.Current.S3CaPemPath, attemptBudget: TimeSpan.FromSeconds(snapshotOpts.TimeoutSec)),
            snapshotOpts.RetentionObjects, snapshotOpts.TimeoutSec,
            snapshotOpts.IntervalMin);

        // C1: доводка отстающей выгрузки ДО снятия (транзиент цели не
        // растягивает RPO-окно); отказ — считаем отставание есть.
        var catchUp = await exporter.CatchUpAsync(SnapshotsDir, ct);
        var behind = catchUp.IsSuccess ? catchUp.Value : true;

        // Уборка покрытых: остатки прежних выгрузок, не удалённые после
        // отправки, убираются ПЕРЕД созданием нового слепка (по канону);
        // статус читается ЗДЕСЬ ОДИН раз — покрытие и уборка от него.
        var status = await exporter.ReadStatusAsync(ct);
        var lastUploadedUnix = status.IsSuccess ? status.Value?.LastUploadedUnix : null;
        SnapshotVolume.CleanupCovered(
            SnapshotsDir, lastUploadedUnix, msg => logger.LogWarning("{Message}", msg));

        // C2: решение снятия — чистое расписание с фильтром важности.
        var tickOk = true; // факт тика для метрики: отказы ниже гасят
        // Сигнал повтора обслуживания (сбой статуса/ретенции после
        // подтверждённого put): следующий тик идёт коротким сном.
        var pendingMaintenance = false;
        var latest = SnapshotExporter.LatestLocalFile(SnapshotsDir);
        long? latestTaken = latest is not null
                            && EtcdSnapshotName.TryParse(Path.GetFileName(latest), out var lt, out _, out _)
            ? lt
            : null;
        // Том пуст (покрытое убрано) — план считает от ПОДТВЕРЖДЁННОГО
        // покрытия, а не «снимаем каждый тик».
        var lastTakeUnix = latestTaken ?? lastUploadedUnix;

        // Ревизия — ГЕЙТ ДО расписания (архив: канонического имени без
        // ревизии нет): не прочитана — снятие/выгрузка тика не выполняются,
        // статус НЕ меняется, повтор следующим тиком.
        var statusPayload = await etcd.StatusAsync(Localhost, ct);
        if (!statusPayload.IsSuccess || statusPayload.Value?.Revision is not { } revision)
        {
            logger.LogWarning("revision unavailable: snapshot skipped");
            metrics.LoopTick("snapshot", ok: false);
            return true; // короткий сон RetryIntervalSec
        }

        var currentRevision = (long)revision;

        // Дифф карты — ТОЛЬКО при росте revision (дешёвый гейт тика):
        // нет эталона — важно; range не получился — консервативно важно
        // (карты нет — сравнивать нечем, снимаем).
        Dictionary<string, long>? currentMap = null;
        var diffImportant = true;
        if (_baseline is not null && currentRevision <= _baselineRevision)
            diffImportant = false;
        else if (_baseline is not null)
        {
            currentMap = await ReadMapAsync(ct);
            diffImportant = currentMap is null || ChangeMapDiff.IsImportant(_baseline, currentMap);
        }

        var take = SnapshotSchedule.ShouldTake(
            clock.GetUtcNow().ToUnixTimeSeconds(),
            lastTakeUnix, lastUploadedUnix,
            currentRevision, _baselineRevision, diffImportant,
            snapshotOpts.IntervalMin, snapshotOpts.MinIntervalSec);

        if (take)
        {
            // Эталон будущего тика — карта, прочитанная ДО снятия
            // (arch/etcdnode/processes/c-snapshot-export.md C3): изменение,
            // закоммиченное в окне снятие–выгрузка, остаётся «важным» на
            // следующем тике. Дифф не выполнялся — берём range сейчас.
            currentMap ??= await ReadMapAsync(ct);

            // C3: снятие — SnapshotJob с ровно ОДНИМ endpoint (свой узел,
            // решение №13): compact+defrag тут не выполняется.
            var shot = await new SnapshotJob(etcd, [Localhost], SnapshotsDir,
                snapshotOpts.RetentionFiles, snapshotOpts.MaintenanceIntervalMin).TakeAsync(ct);
            if (!shot.IsSuccess)
            {
                // Ветка F (arch/etcdnode/01-agent.md §2, 08-operability.md §1):
                // свой etcd недоступен — работу НЕ исполняем, статус НЕ пишется;
                // удерживаемый клейм освобождает гейт лидерства (снимает
                // локальный lease/гвард, пытается удалить ключ/отозвать lease
                // через локальный etcd; если etcd недоступен — ключ/lease
                // гаснут по TTL ≤ 15 с) — работу и статус пишет новый лидер.
                logger.LogWarning(shot.Error, "etcd snapshot failed (own etcd): {Message}",
                    shot.Error!.Message);
                metrics.LoopTick("snapshot", ok: false);
                return true; // короткий сон RetryIntervalSec
            }

            metrics.SnapshotTaken(clock.GetUtcNow());
            logger.LogInformation("etcd snapshot taken: {Path}", shot.Value);

            // Штамп снятия из имени файла SnapshotJob (snapshot-<yyyyMMdd-HHmmss>.db):
            // не распознан — слепок не канонизировать и не выгружать (имя и есть мета).
            if (!EtcdSnapshotName.TryParseJobFileStamp(Path.GetFileName(shot.Value), out var taken))
            {
                logger.LogWarning("snapshot file stamp is not canonical: {File}", shot.Value);
                metrics.LoopTick("snapshot", ok: false);
                return true; // короткий сон RetryIntervalSec
            }

            // sha256 — потоково по файлу (слепок целиком в память не читается):
            // хеш входит в каноническое имя и уезжает в S3 как ChecksumSHA256.
            string sha;
            await using (var fs = File.OpenRead(shot.Value))
                sha = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();

            // Канонизация: имя = метка снятия + ревизия + sha256 (меты нет).
            var key = EtcdSnapshotName.BuildKey(taken, currentRevision, sha);
            var localName = Path.GetFileName(key);
            var localPath = Path.Combine(SnapshotsDir, localName);
            File.Move(shot.Value, localPath, overwrite: true);

            var exported = await exporter.ExportAsync(localName, localPath, ct);
            if (exported.IsSuccess)
            {
                // Put подтверждён — покрытие достигнуто. Статус/ретенция вне
                // бюджета могли не пройти: это ОТДЕЛЬНЫЙ сигнал повтора
                // обслуживания (файл НЕ удаляется — следующий тик повторит
                // тот же ключ), не неудача выгрузки.
                if (exported.Value != SnapshotExportOutcome.Covered)
                {
                    logger.LogWarning("snapshot export maintenance retry pending: {Outcome}",
                        exported.Value);
                    pendingMaintenance = true;
                }
                else
                {
                    // Покрытие подтверждено и обслужено: локальный слепок
                    // покрыт — убираем (остатки после отправки).
                    SnapshotVolume.CleanupCovered(
                        SnapshotsDir, taken, msg => logger.LogWarning("{Message}", msg));
                }

                // Эталон = карта, прочитанная ДО снятия (currentMap; отказ
                // range — null — эталон остаётся прежним, консервативно:
                // следующая смена даст внеочередной). БЕЗ повторного range
                // после выгрузки — пост-экспортная карта поймала бы ключи,
                // попавшие в окно снятие–выгрузка (RPO-гонка), включая
                // собственный статус-put экспортёра.
                _baseline = currentMap ?? _baseline;
                if (_baseline is not null)
                    _baselineRevision = currentRevision;
            }
            else
            {
                // Отказ выгрузки — домен статус-ключа (FAILED пишет экспортёр),
                // НЕ цикла: снятие прошло, слепок в локальном томе, цикл жив;
                // эталон НЕ обновляется (невыгруженное обязано остаться важным).
                logger.LogError(exported.Error, "etcd snapshot export failed: {Message}",
                    exported.Error!.Message);
                tickOk = false;
            }

            // C4: обслуживание контура — ОТДЕЛЬНЫЙ вызов SnapshotJob с client-
            // гранями членов из member list (compact+defrag ПО ВСЕМ членам,
            // канон arch/etcdnode/02-snapshots.md §5); не чаще
            // MaintenanceIntervalMin; отказ — warning, тик не фейлит.
            var maintenanceEndpoints = await TickEndpointsAsync(ct);
            var maintenance = await new SnapshotJob(etcd, maintenanceEndpoints, SnapshotsDir,
                snapshotOpts.RetentionFiles, snapshotOpts.MaintenanceIntervalMin).MaintainAsync(ct);
            if (!maintenance.IsSuccess)
                logger.LogWarning(maintenance.Error, "etcd maintenance failed: {Message}",
                    maintenance.Error!.Message);
        }

        // C5: повторный расчёт отставания ПОСЛЕ снятия — первый транзиент мог
        // увести статус в FAILED уже после расчёта «до»; без него цикл ушёл бы
        // в длинный сон с невыгруженным слепком.
        var fresh = await exporter.ReadStatusAsync(ct);
        var freshLatest = SnapshotExporter.LatestLocalFile(SnapshotsDir);
        behind = !fresh.IsSuccess
                 || EtcdSnapshotStatus.IsBehind(
                     fresh.Value,
                     EtcdSnapshotStatus.TakenUnixFromName(
                         freshLatest is null ? "" : Path.GetFileName(freshLatest)));

        // ok — по факту тика: отказ снятия/выгрузки виден метрике (отказ
        // выгрузки — домен статус-ключа, но неуспех тика честно считаем).
        metrics.LoopTick("snapshot", ok: tickOk);
        // Отставание ИЛИ невыполненное обслуживание — короткий сон
        // RetryIntervalSec (повтор идемпотентен).
        return behind || pendingMaintenance;
    }

    // Список endpoints обслуживания контура (C4: compact + defrag каждого
    // члена): localhost первым + client-грани членов из member list (имена
    // сети контура); отказ member-list — только localhost. Статус/экспорт/
    // бэкап — только localhost (см. TickLeaderAsync).
    private async Task<string[]> TickEndpointsAsync(CancellationToken ct)
    {
        var members = await etcd.MemberListAsync(Localhost, ct);
        if (!members.IsSuccess)
            return [Localhost];
        var memberEndpoints = members.Value
            .Where(m => m.Name is { Length: > 0 })
            .Select(m => $"http://{m.Name}:2379")
            .Distinct(StringComparer.Ordinal);
        return memberEndpoints.Prepend(Localhost).ToArray();
    }

    // Полная карта key→mod_revision (range корня одним запросом; kanon
    // arch/etcdnode/02-snapshots.md §3); отказ — null.
    private async Task<Dictionary<string, long>?> ReadMapAsync(CancellationToken ct)
    {
        var range = await etcd.RangeAsync(Localhost, "/", ct);
        return range.IsSuccess
            ? range.Value.ToDictionary(kv => kv.Key, kv => (long)kv.ModRevision)
            : null;
    }
}
