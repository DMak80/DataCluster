using System.Security.Cryptography;
using DataCluster.EtcdNode.Core;
using DataCluster.Shared.Etcd.Maintenance;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

// Интеграции конвейера выгрузки DR-слепков (arch/etcdnode/02-snapshots.md):
// экспортёр на живом контуре окружения (client-грань node1) + ownS3-нода
// цели. Один слепок — ОДИН объект под каноническим именем
// (§4): объекта сведений нет, время снятия,
// ревизия и SHA-256 живут в ИМЕНИ. Кейсы делят контур с ЖИВЫМ агентом
// (общий статус-ключ /etcd/snapshots и общий bucket): assertions
// толерантны к чужому писателю — статус OK с КАНОНИЧЕСКИМ last_object (не
// «ровно мой»), ретенция — по множеству СВОИХ ключей, точное число объектов
// не утверждается.
[Collection(EtcdNodeCollection.Name)]
public sealed class SnapshotExporterTests(EtcdNodeEnvironment env)
{
    // СВОЙ tempdir выгрузки (не том агента): локальный кэш кейса.
    private static string TempDir() => Directory.CreateTempSubdirectory("etcdn-snap-").FullName;

    // S3-endpoint хостового кейса: из списка цели берём host-порт (localhost);
    // первый элемент списка — сетевой alias owns3:9000 для АГЕНТА в контейнере
    // (хостом не резолвится).
    private static string HostEndpoint(EtcdBackupTarget target)
        => EtcdNodeEnvironment.HostS3Endpoint(target);

    // Экспортёр кейса: выгрузка идёт пулом ВСЕХ машин цели (перебор, окно
    // отказа 45 с, бюджет попытки = TimeoutSec). Кейс живёт на хосте, поэтому
    // список пула — host-грань цели.
    private static SnapshotExporter NewExporter(
        EtcdNodeEnvironment env, string dir, int retentionObjects = 3, int timeoutSec = 30)
        => new(env.Gateway, [env.Endpoint],
            new EtcdBackupTargetResolver(env.Gateway, [env.Endpoint]),
            t => new EtcdSnapshotS3Pool([HostEndpoint(t)], t.Bucket, t.AccessKey, t.SecretKey,
                new EtcdS3NodeBreaker(TimeProvider.System),
                attemptBudget: TimeSpan.FromSeconds(timeoutSec)),
            retentionObjects, timeoutSec, intervalMin: 360);

    private static async Task ResetStatusKeyAsync(EtcdNodeEnvironment env)
        => await env.Gateway.DeleteAsync(
            env.Endpoint, EtcdSnapshotStatusJson.Key, prefix: false,
            TestContext.Current.CancellationToken);

    // Живой лидер контура после сида S3-цели сам снимает и выгружает слепок
    // (и при первом успехе выполняет обслуживание); ждём его OK-статус, чтобы
    // кейс хостового экспортёра не соревновался с ним за статус/compact.
    // afterTakenUnix — строгая нижняя граница метки покрываемого слепка:
    // после восстановления цели нужен OK от слепка, снятого СТРОГО ПОСЛЕ
    // восстановления (и старого слепка), а не OK доводки старого слепка.
    private static async Task WaitLiveLeaderSettledAsync(
        EtcdNodeEnvironment env, long? afterTakenUnix = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        bool Settled(EtcdSnapshotStatus status)
        {
            if (status.State != "OK")
                return false;
            if (afterTakenUnix is not { } floor)
                return true;
            return status.LastUploadedUnix is { } uploaded && uploaded > floor;
        }
        while (DateTimeOffset.UtcNow < deadline)
        {
            var kv = await env.GetAsync(EtcdSnapshotStatusJson.Key);
            if (kv.IsSuccess && kv.Value is { } found
                && EtcdSnapshotStatusJson.Parse(found.Value) is { } status
                && Settled(status))
                return;
            await Task.Delay(500, ct);
        }
        throw new TimeoutException(afterTakenUnix is { } floor
            ? $"live leader agent did not write /etcd/snapshots=OK covering a snapshot taken strictly after {floor} within 30 s after S3 target restore"
            : "live leader agent did not write /etcd/snapshots=OK within 30 s after S3 target seeding");
    }

    // S3-клиент хостовой грани цели (листинг/скачивание в ассертах кейса).
    private static async Task<EtcdSnapshotS3> S3Async(EtcdNodeEnvironment env, CancellationToken ct)
    {
        var target = await new EtcdBackupTargetResolver(env.Gateway, [env.Endpoint]).ResolveAsync(ct);
        target.IsSuccess.Should().BeTrue(target.Error?.Message);
        return new EtcdSnapshotS3(
            HostEndpoint(target.Value), target.Value.Bucket, target.Value.AccessKey, target.Value.SecretKey);
    }

    // Каноничность ключа — предикат для выражений-ассертов (в дереве выражений
    // out-параметры/дискарды недопустимы, CS8207).
    private static bool IsCanonical(string key)
        => EtcdSnapshotName.TryParseKey(key, out _, out _, out _);

    // Поле -s канонического ключа (SHA-256 содержимого слепка) — барьер
    // целостности канона (§4).
    private static string NameSha(string key)
    {
        EtcdSnapshotName.TryParseKey(key, out _, out _, out var sha).Should().BeTrue(
            $"key must be canonical: {key}");
        return sha;
    }

    // Барьер целостности: SHA-256 СКАЧАННЫХ байтов объекта = поле -s его имени.
    private static async Task AssertChecksumMatchesNameAsync(
        IEtcdSnapshotS3 s3, string key, CancellationToken ct)
    {
        var bytes = await s3.GetObjectBytesAsync(key, ct);
        bytes.IsSuccess.Should().BeTrue(bytes.Error?.Message);
        Convert.ToHexString(SHA256.HashData(bytes.Value!)).ToLowerInvariant().Should().Be(
            NameSha(key),
            "sha256 of the downloaded bytes must match the -s field of the canonical name");
    }

    // Снятие+выгрузка одним шагом (хелп кейсов): снятие слепка → потоковый
    // sha → каноническое имя → переименование в tempdir → выгрузка одного
    // объекта. Возврат: ключ объекта в bucket, локальный путь, исход.
    private static async Task<(string Key, string Path, Result<SnapshotExportOutcome> Exported)>
        TakeAndExportAsync(
            EtcdNodeEnvironment env, SnapshotJob job, SnapshotExporter exporter, string dir)
    {
        var ct = TestContext.Current.CancellationToken;
        var shot = await job.TakeAsync(ct);
        shot.IsSuccess.Should().BeTrue(shot.Error?.Message);
        string sha;
        await using (var fs = File.OpenRead(shot.Value))
            sha = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
        var revision = (long)((await env.Gateway.StatusAsync(env.Endpoint, ct)).Value?.Revision ?? 0);
        EtcdSnapshotName.TryParseJobFileStamp(Path.GetFileName(shot.Value), out var taken)
            .Should().BeTrue("снятый слепок обязан иметь машинную метку");
        var key = EtcdSnapshotName.BuildKey(taken, revision, sha);
        var localPath = Path.Combine(dir, Path.GetFileName(key));
        File.Move(shot.Value, localPath, overwrite: true);
        var exported = await exporter.ExportAsync(Path.GetFileName(key), localPath, ct);
        return (key, localPath, exported);
    }

    // AAA: плановая выгрузка — ОДИН объект под каноническим ключом, статус OK.
    // Толерантно к живому агенту контура: чужие канонические ключи допустимы,
    // last_object — канонический (не «ровно мой»).
    [Fact]
    public async Task Planned_Export_UploadsSingleObject_StatusOk()
    {
        var ct = TestContext.Current.CancellationToken;
        await env.SeedEtcdBackupClusterAsync();
        await WaitLiveLeaderSettledAsync(env);
        await ResetStatusKeyAsync(env);
        var dir = TempDir();
        var job = new SnapshotJob(env.Gateway, [env.Endpoint], dir, 10, 60);
        var exporter = NewExporter(env, dir);

        // Act
        var (key, path, exported) = await TakeAndExportAsync(env, job, exporter, dir);

        // Assert: свой канонический объект лежит в bucket'е; объекта сведений и
        // ключей вне грамматики выгрузка не создаёт
        exported.IsSuccess.Should().BeTrue(exported.Error?.Message);
        await using var s3 = await S3Async(env, ct);
        var listed = await s3.ListPrefixAsync(EtcdExportRetention.Prefix, ct);
        listed.IsSuccess.Should().BeTrue(listed.Error?.Message);
        var objects = listed.Value;
        objects.Should().Contain(o => o.Key == key, "свой канонический ключ обязан быть в bucket'е");
        objects.Should().NotContain(o => o.Key.Contains(".meta.json", StringComparison.Ordinal),
            "пары «слепок + файл сведений» не существует (§4)");
        objects.Should().OnlyContain(o => IsCanonical(o.Key),
            "в bucket'е только канонические ключи: неканонических объектов выгрузка не создаёт");

        // Assert: барьер целостности — байты СВОЕГО объекта хешируются в поле -s имени
        await AssertChecksumMatchesNameAsync(s3, key, ct);

        // Assert: статус-ключ домена — OK; last_object — канонический ключ
        // (НЕ требуется «ровно мой»: ключ общий, его пишет и живой агент).
        var status = await exporter.ReadStatusAsync(ct);
        status.IsSuccess.Should().BeTrue(status.Error?.Message);
        var value = status.Value!;
        value.State.Should().Be("OK");
        value.LastObject.Should().NotBeNull("OK-статус несёт объект покрытия");
        EtcdSnapshotName.TryParseKey(value.LastObject!, out _, out _, out _).Should().BeTrue(
            $"last_object статуса — канонический ключ, а не '{value.LastObject}'");
        value.LastSha256.Should().MatchRegex("^[0-9a-f]{64}$",
            "last_sha256 — 64 hex нижнего регистра");
        value.SizeBytes.Should().BeGreaterThan(0, "размер объекта — наблюдаемость статуса");

        // Чужой писатель статуса не ошибка; совпал со своим ключом — сверяем поля
        // с фактическим содержимым своего слепка.
        if (value.LastObject == key)
        {
            value.LastSha256.Should().Be(NameSha(key));
            value.SizeBytes.Should().Be(new FileInfo(path).Length);
        }
    }

    // AAA: транзиент цели (битые endpoints) — выгрузка FAILED текстом исчерпания
    // пула; восстановление → CatchUp догоняет ТЕМ ЖЕ ключом (идемпотентность).
    [Fact]
    public async Task TransientTarget_FailedThenCatchUp()
    {
        var ct = TestContext.Current.CancellationToken;
        await env.SeedEtcdBackupClusterAsync();
        await WaitLiveLeaderSettledAsync(env);
        await ResetStatusKeyAsync(env);
        var dir = TempDir();
        var job = new SnapshotJob(env.Gateway, [env.Endpoint], dir, 10, 60);
        var exporter = NewExporter(env, dir, timeoutSec: 3);
        (await TakeAndExportAsync(env, job, exporter, dir)).Exported.IsSuccess.Should().BeTrue();

        // Act-1: ломаем endpoints — цель резолвится, но недостижима (транспорт);
        // свежий слепок не выгружается, наружу — исчерпание пула машин.
        await env.SeedEtcdBackupClusterBrokenEndpointsAsync();
        await Task.Delay(1100, ct); // новое имя файла (метки — секунды)
        var (failedKey, failedPath, failed) = await TakeAndExportAsync(env, job, exporter, dir);

        // Assert-1: решающий ассерт — исход экспортёра; статус-ключ читаем
        // ТОЛЕРАНТНО (живой агент контура может перезаписать его своим OK/FAILED).
        failed.IsSuccess.Should().BeFalse();
        failed.Error!.Message.Should().Contain("S3 pool exhausted",
            "исчерпание всех машин цели — текст канона (arch/etcdnode/02-snapshots.md §4)");
        var broken = await exporter.ReadStatusAsync(ct);
        if (broken.Value?.State == "FAILED")
            broken.Value.Error.Should().NotBeNullOrEmpty("транспортная ошибка недостижимой цели");

        // Act-2: восстановили цель — CatchUp доводит отстающий слепок.
        // Метка восстановления — нижняя граница для OK живого лидера:
        // OK от слепка, снятого до/во время поломки, не принимается.
        await env.SeedEtcdBackupClusterAsync();
        var restoredAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var caughtUp = await exporter.CatchUpAsync(dir, ct);

        // Assert-2: доведено; ключ после доводки РАВЕН ключу неудачной попытки
        // (тот же слепок — тот же ключ, дублей нет).
        caughtUp.IsSuccess.Should().BeTrue(caughtUp.Error?.Message);
        caughtUp.Value.Should().BeTrue("отстающий слепок должен быть довыгружен");
        await using var s3 = await S3Async(env, ct);
        var listed = await s3.ListPrefixAsync(EtcdExportRetention.Prefix, ct);
        listed.IsSuccess.Should().BeTrue(listed.Error?.Message);
        listed.Value.Should().Contain(o => o.Key == failedKey,
            "доводка выгружает ТОТ ЖЕ ключ: имя — чистая функция слепка");
        listed.Value.Should().NotContain(o => o.Key.Contains(".meta.json", StringComparison.Ordinal),
            "пары «слепок + файл сведений» не существует");
        await AssertChecksumMatchesNameAsync(s3, failedKey, ct);

        // Общий статус-ключ пишут и кейс, и живой лидер: после восстановления
        // цели дожидаемся его OK от слепка, снятого СТРОГО ПОСЛЕ восстановления
        // и старого слепка. Тогда запоздавший FAILED битой фазы уже записан и
        // перекрыт, а OK доводки старого слепка не принимается, и финальный
        // ассерт не гоняется с агентом.
        EtcdSnapshotName.TryParseKey(failedKey, out var failedTaken, out _, out _)
            .Should().BeTrue($"failed key must be canonical: {failedKey}");
        await WaitLiveLeaderSettledAsync(env, Math.Max(restoredAtUnix, failedTaken));

        // Assert-2 (продолжение): статус OK, last_object — канонический ключ;
        // «ровно мой» не требуется (общий ключ), но при совпадении поля сверяются
        // с фактическим слепком. Присутствие ПЕРВОГО своего ключа не требуется:
        // ретенция успешной доводки вправе снести старейший свой объект.
        var status = await exporter.ReadStatusAsync(ct);
        status.IsSuccess.Should().BeTrue(status.Error?.Message);
        var value = status.Value!;
        value.State.Should().Be("OK");
        value.LastObject.Should().NotBeNull("OK-статус несёт объект покрытия");
        EtcdSnapshotName.TryParseKey(value.LastObject!, out _, out _, out _).Should().BeTrue(
            $"last_object статуса — канонический ключ, а не '{value.LastObject}'");
        if (value.LastObject == failedKey)
        {
            value.LastSha256.Should().Be(NameSha(failedKey));
            value.SizeBytes.Should().Be(new FileInfo(failedPath).Length);
        }
    }

    // AAA: ретенция по ОБЪЕКТАМ — RetentionObjects=2 и три свои выгрузки:
    // из трёх своих ключей остаётся НЕ БОЛЕЕ двух (ретенция сработала),
    // новейший свой — на месте. КАКОЙ именно объект снесён (свой старейший или
    // чужой) и точное число всех объектов etcd/ не утверждаются: guard'ы и
    // живой агент контура берегут/сносят и свои, и чужие объекты.
    [Fact]
    public async Task Retention_RemovesOldestObject()
    {
        var ct = TestContext.Current.CancellationToken;
        await env.SeedEtcdBackupClusterAsync();
        await WaitLiveLeaderSettledAsync(env);
        await ResetStatusKeyAsync(env);
        var dir = TempDir();
        var job = new SnapshotJob(env.Gateway, [env.Endpoint], dir, 10, 60);
        var exporter = NewExporter(env, dir, retentionObjects: 2);

        // Arrange: три СВОИХ выгрузки с разными секундами в каноническом имени.
        var mine = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var (key, _, exported) = await TakeAndExportAsync(env, job, exporter, dir);
            exported.IsSuccess.Should().BeTrue(exported.Error?.Message);
            mine.Add(key);
            await Task.Delay(1100, ct); // метки в имени — секунды: имена обязаны различаться
        }

        // Act
        await using var s3 = await S3Async(env, ct);
        var listed = await s3.ListPrefixAsync(EtcdExportRetention.Prefix, ct);
        listed.IsSuccess.Should().BeTrue(listed.Error?.Message);
        var keys = listed.Value.Select(o => o.Key).ToHashSet(StringComparer.Ordinal);

        // Assert: новейший свой объект защищён guard'ами (текущая выгрузка и
        // максимум LastModified); из трёх своих осталось не более двух.
        keys.Should().Contain(mine[^1], "новейший свой объект защищён guard'ами ретенции");
        mine.Count(keys.Contains).Should().BeLessThanOrEqualTo(2,
            "ретенция оставляет не более RetentionObjects канонических объектов");
    }

    // AAA: обслуживание контура (compact/defrag) — успех; статус etcd читаем
    [Fact]
    public async Task Maintenance_Succeeds_StatusReadable()
    {
        // Arrange: SnapshotJob обслуживания с полным списком endpoints тика
        // (client-грань node1; сам агент узла обслуживает со своего localhost)
        var job = new SnapshotJob(env.Gateway, [env.Endpoint], TempDir(), 10, 60);

        // Act: живой лидер контура может параллельно компактить тот же etcd —
        // «revision already compacted» от конкурентного maintenance не дефект:
        // повтор берёт свежую ревизию.
        var ct = TestContext.Current.CancellationToken;
        Result maintenance = default;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            // Пульс-ключ (/service/...) не триггерит слепок живого лидера, но
            // двигает ревизию: после конкурентного compact живого лидера текущая
            // ревизия уже сжата, и compact на неё же даёт «required revision has
            // been compacted» — новая ревизия проходит штатно.
            var bump = await env.PutAsync($"/service/etcdnode-maintenance-it-{attempt}", "1");
            bump.IsSuccess.Should().BeTrue(bump.Error?.Message);
            maintenance = await job.MaintainAsync(ct);
            if (maintenance.IsSuccess)
                break;
            if (!maintenance.Error!.Message.Contains("required revision has been compacted", StringComparison.Ordinal))
                break;
        }
        var status = await env.Gateway.StatusAsync(env.Endpoint, TestContext.Current.CancellationToken);

        // Assert
        maintenance.IsSuccess.Should().BeTrue(maintenance.Error?.Message);
        status.IsSuccess.Should().BeTrue();
        status.Value!.Revision.Should().NotBeNull();
        status.Value.DbSizeBytes.Should().NotBeNull();
    }
}
