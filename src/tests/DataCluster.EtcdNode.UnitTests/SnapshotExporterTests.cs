using System.Net;
using System.Security.Cryptography;
using System.Text;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.UnitTests.Fakes;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests;

// Конвейер выгрузки ОДНОГО объекта (arch/etcdnode/02-snapshots.md §2–§4,
// arch/etcdnode/processes/c-snapshot-export.md C3): put файла потоком под
// бюджетом попытки → статус-ключ OK → ретенция, причём статус и ретенция —
// ВНЕ бюджета и неудачей выгрузки не являются. Исход различает покрытие
// (Covered) и повтор обслуживания (StatusPending/RetentionPending); FAILED и
// Result.Failed — только ДО подтверждённого put (§4,
// arch/etcdnode/00-etcd-contract.md §3). Сид цели обязателен: без
// etcd-backup кластера экспортёр пишет FAILED с маркером etcd-backup-missing.
public sealed class SnapshotExporterTests : IDisposable
{
    private const string Cluster = "eb";

    private static readonly string ConfigKey = $"/s3/clusters/{Cluster}/config";
    private static readonly string EndpointsKey = $"/s3/clusters/{Cluster}/endpoints";
    private static readonly string SecretsKey = $"/s3/clusters/{Cluster}/secrets";

    // Конфиг etcd-backup кластера (признак etcd_backup=true — единственная цель
    // выгрузки, arch/etcdnode/02-snapshots.md §1).
    private const string Config =
        """{"platform":"owns3","nodes":2,"created_unix":1756500000,"etcd_backup":true}""";

    // Одна машина хранилища (вырожденный список целей).
    private const string Endpoints = "127.0.0.1:9000";

    // secrets кластера: клиентский ключ backups с политикой read-write.
    private const string Secrets =
        """{"root_user":"root","root_password":"pw","access_keys":[{"name":"backups","access_key":"ak-1","secret_key":"sk-1","policy":"read-write"}]}""";

    private static readonly string Endpoint = $"http://{Endpoints}";

    // Числа канона: бюджет попытки 30 с, плановый интервал 60 мин, ретенция N=3.
    private const int TimeoutSec = 30;
    private const int IntervalMin = 60;
    private const int RetentionObjects = 3;

    private static readonly long Base =
        new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), $"etcdnode-exporter-{Guid.NewGuid():N}");

    public SnapshotExporterTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    // AAA: успешная выгрузка — РОВНО ОДИН put файла под каноническим ключом
    // (ключа меты .meta.json не существует), статус OK несёт покрытие и поля
    // объекта, исход — Covered
    [Fact]
    public async Task Export_Success_ExactlyOneFilePut_Covered()
    {
        // Arrange — сид цели, локальный слепок под каноническим именем
        var gateway = SeedGateway();
        var s3 = new FakeSnapshotS3(Endpoint);
        var path = WriteSnapshot(Taken(12), revision: 4821, out var sha, out var name);
        var size = new FileInfo(path).Length;

        // Act
        var result = await Exporter(gateway, s3).ExportAsync(name, path, CancellationToken.None);

        // Assert — покрытие достигнуто, исход Covered
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(SnapshotExportOutcome.Covered);

        // put ровно один, ключ — канонический (имя = BuildKey из полей имени)
        var key = $"{EtcdExportRetention.Prefix}{name}";
        EtcdSnapshotName.TryParse(name, out var taken, out var revision, out var nameSha)
            .Should().BeTrue("локальный файл назван каноническим именем");
        key.Should().Be(EtcdSnapshotName.BuildKey(taken, revision, nameSha));
        s3.CountOf("put-file").Should().Be(1, "слепок — ОДИН объект");
        s3.KeysOf("put-file").Should().Equal(key);

        // объекта сведений нет: обращений к .meta.json не было
        s3.Journal.Select(c => c.Key).Should().NotContain(
            k => k.Contains(".meta.json", StringComparison.Ordinal),
            "пары «слепок + файл сведений» не существует");

        // статус — OK с семантикой покрытия
        var status = Status(gateway);
        status.Should().NotBeNull();
        status!.State.Should().Be("OK");
        status.LastUploadedUnix.Should().Be(taken, "last_uploaded_unix — метка покрываемого слепка");
        status.LastObject.Should().Be(key);
        status.LastSha256.Should().Be(sha);
        status.SizeBytes.Should().Be(size);
        status.IntervalMin.Should().Be(IntervalMin);
        status.Error.Should().BeNull();
    }

    // AAA: сбой записи статус-ключа после подтверждённого put — НЕ отказ
    // (arch/etcdnode/02-snapshots.md §4 «Сбой записи статус-ключа»)
    [Fact]
    public async Task Export_StatusWriteFails_OutcomeStatusPending_NoFailed()
    {
        // Arrange — прошлый успешный статус, запись статус-ключа падает
        var previousKey = $"{EtcdExportRetention.Prefix}{CanonicalName(Taken(11))}";
        var gateway = SeedGateway(
            (EtcdSnapshotStatusJson.Key,
                EtcdSnapshotStatusJson.Ok(Taken(11), previousKey, Sha(Taken(11)), 10, IntervalMin)));
        var rawBefore = gateway.Store[EtcdSnapshotStatusJson.Key];
        gateway.FailPutKeys.Add(EtcdSnapshotStatusJson.Key);

        var s3 = new FakeSnapshotS3(Endpoint);
        var path = WriteSnapshot(Taken(12), revision: 4821, out _, out var name);

        // Act
        var result = await Exporter(gateway, s3).ExportAsync(name, path, CancellationToken.None);

        // Assert — объект уехал, исход StatusPending, наружу НЕ отказ
        result.IsSuccess.Should().BeTrue("подтверждённый put — выгрузка успешна");
        result.Value.Should().Be(SnapshotExportOutcome.StatusPending);
        s3.CountOf("put-file").Should().Be(1);
        s3.Objects.Should().ContainKey($"{EtcdExportRetention.Prefix}{name}");

        // FAILED не пишется, статус-ключ остаётся прежним
        gateway.Store[EtcdSnapshotStatusJson.Key].Should().Be(rawBefore);
        Status(gateway)!.State.Should().Be("OK");

        // локальный файл остаётся: следующий тик повторит ТОТ ЖЕ ключ
        File.Exists(path).Should().BeTrue("уборка локального тома — дело вызывающего");
    }

    // AAA: сбой ретенции после подтверждённого put — статус OK, FAILED нет,
    // исход RetentionPending (обслуживание догонит следующий слепок)
    [Fact]
    public async Task Export_RetentionFails_StatusOk_OutcomeRetentionPending()
    {
        // Arrange — листинг ретенции падает ответом машины (500)
        var gateway = SeedGateway();
        var s3 = new FakeSnapshotS3(Endpoint)
        {
            ListFailure = _ => FakeSnapshotS3.HttpError(HttpStatusCode.InternalServerError),
        };
        var path = WriteSnapshot(Taken(12), revision: 4821, out var sha, out var name);

        // Act
        var result = await Exporter(gateway, s3).ExportAsync(name, path, CancellationToken.None);

        // Assert — покрытие достигнуто, обслуживание отложено
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(SnapshotExportOutcome.RetentionPending);
        s3.CountOf("put-file").Should().Be(1);
        s3.CountOf("list").Should().Be(1);

        var status = Status(gateway);
        status!.State.Should().Be("OK", "сбой ретенции не отменяет покрытие");
        status.Error.Should().BeNull();
        status.LastObject.Should().Be($"{EtcdExportRetention.Prefix}{name}");
        status.LastSha256.Should().Be(sha);
    }

    // AAA: put не подтверждён — FAILED с исходной ошибкой и Result.Failed;
    // OK не пишется, ретенция не запускается (удалять нельзя — покрытия нет)
    [Fact]
    public async Task Export_PutFails_StatusFailed_ResultFailed()
    {
        // Arrange — все цели падают на put ответом машины (403)
        var gateway = SeedGateway();
        var s3 = new FakeSnapshotS3(Endpoint)
        {
            PutFailure = _ => FakeSnapshotS3.HttpError(HttpStatusCode.Forbidden, "AccessDenied"),
        };
        var path = WriteSnapshot(Taken(12), revision: 4821, out _, out var name);

        // Act
        var result = await Exporter(gateway, s3).ExportAsync(name, path, CancellationToken.None);

        // Assert — отказ выгрузки, статус FAILED с исходной ошибкой
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("injected Forbidden");
        s3.Objects.Should().BeEmpty("объекта нет — покрытия нет");

        var status = Status(gateway);
        status!.State.Should().Be("FAILED");
        status.Error.Should().Contain("injected Forbidden");
        status.LastObject.Should().BeNull("успеха ещё не было");
        s3.CountOf("list").Should().Be(0, "ретенция — только после подтверждённого put");
    }

    // AAA: put и запись статуса падают — наружу исходная ошибка put
    // (отказ записи статуса не маскирует причину, канон §4)
    [Fact]
    public async Task Export_PutFails_StatusWriteAlsoFails_ResultFailed()
    {
        // Arrange — put падает, запись статус-ключа тоже
        var gateway = SeedGateway();
        gateway.FailPutKeys.Add(EtcdSnapshotStatusJson.Key);
        var s3 = new FakeSnapshotS3(Endpoint)
        {
            PutFailure = _ => FakeSnapshotS3.HttpError(HttpStatusCode.Forbidden, "AccessDenied"),
        };
        var path = WriteSnapshot(Taken(12), revision: 4821, out _, out var name);

        // Act
        var result = await Exporter(gateway, s3).ExportAsync(name, path, CancellationToken.None);

        // Assert — исходная ошибка put, а не ошибка записи статуса
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("S3 put");
        result.Error.Message.Should().NotContain("etcd put");
        Status(gateway).Should().BeNull("статус-ключ записать не удалось");
    }

    // AAA: цели нет (нет кластера etcd_backup=true) — FAILED с маркером
    // etcd-backup-missing, put не выполняется (arch/etcdnode/02-snapshots.md §1)
    [Fact]
    public async Task Export_TargetMissing_StatusFailed_EtcdBackupMissing()
    {
        // Arrange — пустой etcd: /s3/clusters/ не засеян
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        var s3 = new FakeSnapshotS3(Endpoint);
        var path = WriteSnapshot(Taken(12), revision: 4821, out _, out var name);

        // Act
        var result = await Exporter(gateway, s3).ExportAsync(name, path, CancellationToken.None);

        // Assert — маркер недоступности цели в статусе и в ошибке
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain(EtcdBackupMarkers.Missing);
        Status(gateway)!.State.Should().Be("FAILED");
        Status(gateway)!.Error.Should().Contain(EtcdBackupMarkers.Missing);
        s3.Journal.Should().BeEmpty("цели нет — обращаться некуда");
    }

    // AAA: имя не по грамматике — выгружать нечего (имя и есть мета):
    // Result.Failed и FAILED с явным текстом
    [Fact]
    public async Task Export_NonCanonicalName_Fails()
    {
        // Arrange — штамп SnapshotJob, а не каноническое имя
        var gateway = SeedGateway();
        var s3 = new FakeSnapshotS3(Endpoint);
        var name = "snapshot-20261001-120000.db";
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "snapshot-bytes");

        // Act
        var result = await Exporter(gateway, s3).ExportAsync(name, path, CancellationToken.None);

        // Assert — явный текст причины, put не выполняется
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("snapshot name is not canonical");
        var status = Status(gateway);
        status!.State.Should().Be("FAILED");
        status.Error.Should().Contain("snapshot name is not canonical");
        s3.CountOf("put-file").Should().Be(0);
    }

    // AAA: здоровая выгрузка (статус OK) и пустой том — безделье:
    // Success(false), put не вызывался
    [Fact]
    public async Task CatchUp_NotBehind_LocalNull_NoExport()
    {
        // Arrange — статус OK, локальных слепков нет
        var gateway = SeedGateway(
            (EtcdSnapshotStatusJson.Key,
                EtcdSnapshotStatusJson.Ok(Taken(12), $"{EtcdExportRetention.Prefix}{CanonicalName(Taken(12))}",
                    Sha(Taken(12)), 100, IntervalMin)));
        var s3 = new FakeSnapshotS3(Endpoint);

        // Act
        var result = await Exporter(gateway, s3).CatchUpAsync(_dir, CancellationToken.None);

        // Assert — догонять нечего
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeFalse("выгрузка не отстаёт");
        s3.CountOf("put-file").Should().Be(0);
    }

    // AAA: локальный файл остался с тем же taken, что и покрытие (исход
    // StatusPending/RetentionPending) — повтор обслуживания ТЕМ ЖЕ ключом,
    // дубля объекта нет (arch/etcdnode/02-snapshots.md §4)
    [Fact]
    public async Task CatchUp_SameKeyRetry()
    {
        // Arrange — покрытие уже указывает на этот taken, локальный файл на месте
        var taken = Taken(12);
        var path = WriteSnapshot(taken, revision: 4821, out _, out var name);
        var key = $"{EtcdExportRetention.Prefix}{name}";
        var gateway = SeedGateway(
            (EtcdSnapshotStatusJson.Key,
                EtcdSnapshotStatusJson.Ok(taken, key, Sha(taken), 100, IntervalMin)));
        var s3 = new FakeSnapshotS3(Endpoint);

        // Act
        var result = await Exporter(gateway, s3).CatchUpAsync(_dir, CancellationToken.None);

        // Assert — сигнал повтора обслуживания и повтор ТОГО ЖЕ ключа
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeTrue("локальный файл — сигнал повтора обслуживания");
        s3.KeysOf("put-file").Should().Equal([key], "имя — чистая функция содержимого и метки снятия");
        s3.Objects.Should().ContainSingle("повтор перезаписывает тот же объект, дубля нет");
    }

    // AAA: покрытие старше новейшего локального слепка — доводка выгружает
    // новейший файл его же ключом
    [Fact]
    public async Task CatchUp_Behind_ReExports()
    {
        // Arrange — статус отстаёт на час
        var taken = Taken(12);
        WriteSnapshot(taken, revision: 4821, out _, out var name);
        var gateway = SeedGateway(
            (EtcdSnapshotStatusJson.Key,
                EtcdSnapshotStatusJson.Ok(taken - 3600,
                    $"{EtcdExportRetention.Prefix}{CanonicalName(taken - 3600)}", Sha(taken - 3600), 100,
                    IntervalMin)));
        var s3 = new FakeSnapshotS3(Endpoint);

        // Act
        var result = await Exporter(gateway, s3).CatchUpAsync(_dir, CancellationToken.None);

        // Assert — отставание закрыто выгрузкой новейшего локального слепка
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeTrue("выгрузка отставала");
        s3.KeysOf("put-file").Should().Equal($"{EtcdExportRetention.Prefix}{name}");
        Status(gateway)!.LastObject.Should().Be($"{EtcdExportRetention.Prefix}{name}");
    }

    // AAA: потоковость доказывается тем, что put получает ПУТЬ и SHA-256 из
    // имени: фейк видит непустой sha256, равный полю -s канонического имени
    [Fact]
    public async Task PutFileAsync_ChecksumFromNameProvided()
    {
        // Arrange
        var gateway = SeedGateway();
        var s3 = new FakeSnapshotS3(Endpoint);
        var path = WriteSnapshot(Taken(12), revision: 4821, out var sha, out var name);

        // Act
        await Exporter(gateway, s3).ExportAsync(name, path, CancellationToken.None);

        // Assert — ChecksumSHA256 уходит с запросом и совпадает с именем
        var call = s3.Journal.Single(c => c.Op == "put-file");
        call.Sha256.Should().NotBeNullOrEmpty("sha256 из имени уходит с put");
        call.Sha256.Should().Be(sha);
        EtcdSnapshotName.TryParse(Path.GetFileName(call.Key), out _, out _, out var nameSha)
            .Should().BeTrue();
        call.Sha256.Should().Be(nameSha, "поле -s имени = переданный sha256");
        call.Sha256.Should().MatchRegex("^[0-9a-f]{64}$");
    }

    // Экспортёр канона: пульса нет, цель — сид фейкового etcd, клиент — фейк машины.
    private static SnapshotExporter Exporter(FakeEtcdGateway gateway, FakeSnapshotS3 s3)
        => new(gateway, ["http://localhost:2379"], new EtcdBackupTargetResolver(gateway, ["http://localhost:2379"]),
            _ => s3, RetentionObjects, TimeoutSec, IntervalMin);

    // Сид etcd-backup кластера (config/endpoints/secrets) + дополнительные ключи.
    private static FakeEtcdGateway SeedGateway(params (string Key, string Value)[] extra)
    {
        var kv = new Dictionary<string, string>
        {
            [ConfigKey] = Config,
            [EndpointsKey] = Endpoints,
            [SecretsKey] = Secrets,
        };
        foreach (var (key, value) in extra)
            kv[key] = value;
        return new FakeEtcdGateway(kv);
    }

    // Текущее значение статус-ключа (null — ключа нет/битый JSON).
    private static EtcdSnapshotStatus? Status(FakeEtcdGateway gateway)
        => gateway.Store.TryGetValue(EtcdSnapshotStatusJson.Key, out var raw)
            ? EtcdSnapshotStatusJson.Parse(raw)
            : null;

    private static long Taken(int hourOffset) => Base + hourOffset * 3600L;

    // SHA-256 содержимого слепка — та же функция, что у агента (поле -s имени).
    private static string Sha(long taken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"snapshot-{taken}"))).ToLowerInvariant();

    private static string CanonicalName(long taken) =>
        Path.GetFileName(EtcdSnapshotName.BuildKey(taken, revision: 4821, Sha(taken)));

    // Локальный слепок: содержимое, sha256 содержимого и каноническое имя.
    private string WriteSnapshot(long taken, long revision, out string sha, out string name)
    {
        var bytes = Encoding.UTF8.GetBytes($"snapshot-{taken}-{revision}");
        sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        name = Path.GetFileName(EtcdSnapshotName.BuildKey(taken, revision, sha));
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
