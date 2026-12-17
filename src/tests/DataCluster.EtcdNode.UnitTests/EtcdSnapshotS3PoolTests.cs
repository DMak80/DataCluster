using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.UnitTests.Fakes;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests;

// Клиент-пул машин etcd-backup кластера (arch/etcdnode/02-snapshots.md §4, §6;
// §2):
// перебор целей с окном breaker'а 45 с, бюджеты (попытка — TimeoutSec, операция
// к машине — min(10 с, остаток), ретенция — 30 с вне бюджета), ретраи put
// только по сетевым ошибкам, текст исчерпания списка целей и различение
// источников отмены (свой срок — отказ машины, внешняя отмена — нет).
public sealed class EtcdSnapshotS3PoolTests : IDisposable
{
    private const string Hash =
        "3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621";

    private const string Bucket = "etcd-backups";
    private const string T1 = "10.0.0.1:9000";
    private const string T2 = "10.0.0.2:9000";
    private const string T3 = "10.0.0.3:9000";

    private static readonly long Taken =
        new DateTimeOffset(2026, 11, 13, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    private static readonly string PutKey = EtcdSnapshotName.BuildKey(Taken, 4821, Hash);

    private static readonly DateTimeOffset Start = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), $"etcdnode-pool-{Guid.NewGuid():N}");

    private readonly FakeTimeProvider _clock = new(Start);
    private readonly EtcdS3NodeBreaker _breaker;
    private readonly Dictionary<string, FakeSnapshotS3> _fakes = new(StringComparer.Ordinal);

    // Общий журнал обращений всех машин (порядок вызовов — по нему видно перебор).
    private readonly List<FakeSnapshotS3Call> _calls = [];
    private readonly List<(string Endpoint, TimeSpan Timeout)> _timeouts = [];

    public EtcdSnapshotS3PoolTests()
    {
        Directory.CreateDirectory(_dir);
        _breaker = new EtcdS3NodeBreaker(_clock);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private IReadOnlyList<FakeSnapshotS3Call> Journal
    {
        get
        {
            lock (_calls)
                return _calls.ToArray();
        }
    }

    // Машины, к которым обращались, в порядке вызовов.
    private IReadOnlyList<string> CalledEndpoints => Journal.Select(c => c.Endpoint).ToArray();

    // Операции в порядке вызовов (put-file/list/get/get-bytes/delete).
    private IReadOnlyList<string> CalledOps => Journal.Select(c => c.Op).ToArray();

    private FakeSnapshotS3 Fake(string endpoint)
    {
        if (!_fakes.TryGetValue(endpoint, out var fake))
        {
            fake = new FakeSnapshotS3(endpoint, call =>
            {
                lock (_calls)
                    _calls.Add(call);
            });
            _fakes[endpoint] = fake;
        }

        return fake;
    }

    // Пул с фабрикой-фейками; переданные фабрике сроки операций запоминаются
    // (проверка бюджетов) — клиенты кэшируются пулом по паре (endpoint, timeout).
    private EtcdSnapshotS3Pool NewPool(
        IReadOnlyList<string> endpoints,
        TimeSpan? attemptBudget = null,
        TimeSpan? perTargetTimeout = null,
        TimeSpan? retentionTimeout = null,
        TimeSpan? retryPause = null)
        => new(endpoints, Bucket, "access", "secret", _breaker,
            attemptBudget: attemptBudget,
            perTargetTimeout: perTargetTimeout,
            retentionTimeout: retentionTimeout,
            retryPause: retryPause,
            targetFactory: (endpoint, timeout) =>
            {
                _timeouts.Add((endpoint, timeout));
                return Fake(endpoint);
            },
            clock: _clock);

    private string WriteFile()
    {
        var path = Path.Combine(_dir, $"part-{Guid.NewGuid():N}.db");
        File.WriteAllText(path, "etcd-snapshot-payload");
        return path;
    }

    // ── put: перебор целей ─────────────────────────────────────────────────

    // AAA: сетевая ошибка первой машины не отменяет выгрузку — объект уезжает
    // на вторую машину в ТОЙ ЖЕ попытке (перебор, не отказ)
    [Fact]
    public async Task Put_FirstTargetTransportFailure_SecondGetsObject()
    {
        // Arrange
        var path = WriteFile();
        Fake(T1).PutFailure = _ => new HttpRequestException("connection reset");
        await using var sut = NewPool([T1, T2], retryPause: TimeSpan.FromMilliseconds(1));

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert — перебор дошёл до живой машины, объект лёг на неё
        result.IsSuccess.Should().BeTrue();
        Fake(T2).Objects.Should().ContainKey(PutKey);
        Fake(T1).Objects.Should().NotContainKey(PutKey);
        CalledEndpoints.First().Should().Be(T1);
        CalledEndpoints.Last().Should().Be(T2);
        _breaker.IsExcluded(T1, out _).Should().BeTrue("отказавшая машина исключается на окно");
    }

    // AAA: ответ машины ошибкой (403) — отказ цели БЕЗ ретраев: первая
    // вызывается ровно один раз, дальше сразу вторая
    [Fact]
    public async Task Put_FirstTarget403_NotRetried_SecondGetsObject()
    {
        // Arrange
        var path = WriteFile();
        Fake(T1).PutFailure = _ => FakeSnapshotS3.HttpError(HttpStatusCode.Forbidden, "AccessDenied");
        await using var sut = NewPool([T1, T2]);

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        Fake(T1).CountOf("put-file").Should().Be(1, "ответ машины ошибкой не ретраится");
        CalledEndpoints.Should().Equal(T1, T2);
        Fake(T2).Objects.Should().ContainKey(PutKey);
    }

    // AAA: сетевая ошибка ретраится до 3 попыток ВНУТРИ операции цели, и
    // только потом перебор идёт к следующей машине
    [Fact]
    public async Task Put_NetworkFailure_RetriedThreeTimes_ThenNextTarget()
    {
        // Arrange
        var path = WriteFile();
        Fake(T1).PutFailure = _ => new HttpRequestException("network down");
        await using var sut = NewPool([T1, T2], retryPause: TimeSpan.FromMilliseconds(1));

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        Fake(T1).CountOf("put-file").Should().Be(EtcdSnapshotS3Pool.MaxPutAttempts);
        CalledEndpoints.Should().Equal(T1, T1, T1, T2);
        Fake(T2).Objects.Should().ContainKey(PutKey);
    }

    // AAA: пауза между сетевыми попытками не выводит операцию за собственный
    // срок цели — попыток меньше 3, машина помечена отказавшей, перебор идёт дальше
    [Fact]
    public async Task Put_RetriesStayInsideOperationDeadline()
    {
        // Arrange
        var path = WriteFile();
        Fake(T1).PutFailure = _ => new HttpRequestException("network down");
        await using var sut = NewPool([T1, T2],
            perTargetTimeout: TimeSpan.FromMilliseconds(100),
            retryPause: TimeSpan.FromSeconds(5));

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        Fake(T1).CountOf("put-file").Should().BeLessThan(EtcdSnapshotS3Pool.MaxPutAttempts);
        _breaker.IsExcluded(T1, out _).Should().BeTrue();
        Fake(T2).Objects.Should().ContainKey(PutKey);
    }

    // AAA: зависшая первая машина отсекается своим сроком операции (10 с в
    // каноне) — вторая получает остаток бюджета в ТОЙ ЖЕ попытке
    [Fact]
    public async Task HangingFirstTarget_CutByPerTargetTimeout_Second_SameAttempt()
    {
        // Arrange
        var path = WriteFile();
        Fake(T1).HangUntilCancelled = true;
        await using var sut = NewPool([T1, T2], perTargetTimeout: TimeSpan.FromMilliseconds(50));

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        CalledEndpoints.Should().Equal(T1, T2);
        Fake(T2).Objects.Should().ContainKey(PutKey);
        _breaker.IsExcluded(T1, out _).Should().BeTrue("истечение срока операции — отказ машины");
    }

    // AAA: все машины отказали — текст исчерпания с числом отказавших и
    // исходной ошибкой ПОСЛЕДНЕЙ по порядку списка цели
    [Fact]
    public async Task AllTargetsFailed_TextIsPoolExhausted_CountsFailedTargets()
    {
        // Arrange
        var path = WriteFile();
        foreach (var endpoint in new[] { T1, T2, T3 })
        {
            Fake(endpoint).PutFailure = _ => new AmazonS3Exception(
                $"boom-{endpoint}", ErrorType.Receiver, "AccessDenied", "req-1",
                HttpStatusCode.Forbidden);
        }

        await using var sut = NewPool([T1, T2, T3]);

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain(
            $"S3 pool exhausted: put {PutKey} — all 3 target(s) are unavailable:");
        result.Error!.Message.Should().Contain($"boom-{T3}",
            "исходная ошибка последней по порядку списка отказавшей цели");
        result.Error!.Message.Should().NotContain($"boom-{T1}");
        CalledOps.Should().Equal("put-file", "put-file", "put-file");
    }

    // ── get: «объекта нет» — ответ машины, а не отказ ─────────────────────

    // AAA: все машины ответили «объекта нет» — наружу исходная ошибка
    // отсутствия, БЕЗ текста исчерпания (машины живы, объекта просто нет)
    [Fact]
    public async Task Get_AllTargetsAnsweredNotFound_OriginalError_NotExhausted()
    {
        // Arrange
        foreach (var endpoint in new[] { T1, T2 })
            Fake(endpoint).GetFailure = _ => FakeSnapshotS3.NotFound();
        await using var sut = NewPool([T1, T2]);

        // Act
        var result = await sut.GetObjectAsync(PutKey, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain("exhausted");
        result.Error!.Message.Should().Contain("NotFound");
        CalledOps.Should().Equal("get", "get");
    }

    // AAA: смешанный случай (одна машина ответила 404, другая отказала) —
    // наличие ответа «объекта нет» отменяет текст исчерпания (канон §4)
    [Fact]
    public async Task Get_MixedNotFoundAndFailure_OriginalError_NotExhausted()
    {
        // Arrange
        Fake(T1).GetFailure = _ => FakeSnapshotS3.NotFound();
        Fake(T2).GetFailure = _ =>
            FakeSnapshotS3.HttpError(HttpStatusCode.InternalServerError, "boom-2");
        await using var sut = NewPool([T1, T2]);

        // Act
        var result = await sut.GetObjectAsync(PutKey, CancellationToken.None);

        // Assert — исходная ошибка отсутствия, не «исчерпание»
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain("exhausted");
        result.Error!.Message.Should().Contain("NotFound");
        CalledOps.Should().Equal("get", "get");
    }

    // AAA: «объекта нет» — нормальный ответ живой машины: перебор идёт к
    // следующей, исключение снимается (а не открывается)
    [Fact]
    public async Task Get_NotFound_IsAnswerNotFailure_NextTarget()
    {
        // Arrange
        Fake(T1).GetFailure = _ => FakeSnapshotS3.NotFound();
        Fake(T2).Objects[PutKey] = "payload"u8.ToArray();
        await using var sut = NewPool([T1, T2]);

        // Act
        var result = await sut.GetObjectAsync(PutKey, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("payload");
        CalledEndpoints.Should().Equal(T1, T2);
        _breaker.IsExcluded(T1, out _).Should().BeFalse();
    }

    // ── breaker: окно 45 с ────────────────────────────────────────────────

    // AAA: исключены ВСЕ цели — перебор всё равно начинается с ПЕРВОЙ по
    // списку (отказа без единого обращения не бывает)
    [Fact]
    public async Task AllTargetsExcluded_StillPollsFirst()
    {
        // Arrange
        var path = WriteFile();
        _breaker.MarkFailed(T1, "down");
        _breaker.MarkFailed(T2, "down");
        await using var sut = NewPool([T1, T2]);

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        CalledEndpoints.Should().Equal(T1);
        Fake(T1).Objects.Should().ContainKey(PutKey);
    }

    // AAA: 44 с машина ещё исключена (пропуск), 46 с — снова в переборе
    [Fact]
    public async Task Breaker_Window_45s()
    {
        // Arrange
        var path = WriteFile();
        _breaker.MarkFailed(T1, "down");
        await using var sut = NewPool([T1, T2]);
        _clock.Advance(TimeSpan.FromSeconds(44));

        // Act — внутри окна первая не опрашивается
        var inWindow = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        inWindow.IsSuccess.Should().BeTrue();
        CalledEndpoints.Should().Equal(T2);
        Fake(T1).CountOf("put-file").Should().Be(0);

        // Act — окно истекло: перебор начинается с первой цели
        _clock.Advance(TimeSpan.FromSeconds(2));
        var afterWindow = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        afterWindow.IsSuccess.Should().BeTrue();
        Fake(T1).CountOf("put-file").Should().Be(1);
        CalledEndpoints.Should().Equal(T2, T1);
    }

    // AAA: breaker — ОДИН на процесс: новый пул с тем же breaker в окне не
    // зовёт отказавшую машину (мёртвая цель оплачивает свой таймаут один раз)
    [Fact]
    public async Task Breaker_SharedInstance_SurvivesAttempt()
    {
        // Arrange
        var path = WriteFile();
        Fake(T1).PutFailure = _ => FakeSnapshotS3.HttpError(HttpStatusCode.Forbidden);
        await using var first = NewPool([T1, T2]);
        (await first.PutFileAsync(PutKey, path, Hash, CancellationToken.None)).IsSuccess.Should().BeTrue();

        // Act — новая попытка (новый пул) с тем же breaker'ом
        await using var second = NewPool([T1, T2]);
        var result = await second.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        Fake(T1).CountOf("put-file").Should().Be(1, "окно отказа переживает попытки");
        CalledEndpoints.Should().Equal(T1, T2, T2);
    }

    // ── источники отмены разведены ────────────────────────────────────────

    // AAA: внешняя отмена/бюджет попытки машину НЕ винит (breaker не
    // открывается), наружу уходит исходная ошибка
    [Fact]
    public async Task ExternalCancellation_DoesNotBlameTarget()
    {
        // Arrange
        var path = WriteFile();
        Fake(T1).HangUntilCancelled = true;
        await using var sut = NewPool([T1]);
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(50));

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, cts.Token);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain("S3 pool exhausted");
        _breaker.IsExcluded(T1, out _).Should().BeFalse("внешняя отмена — не отказ машины");
    }

    // AAA: истечение СОБСТВЕННОГО срока операции — отказ машины, даже когда
    // попытка к этому моменту тоже отменена (свой срок проверяется первым)
    [Fact]
    public async Task OwnTimeout_BlamesTarget_EvenWhenAttemptCancelled()
    {
        // Arrange
        var path = WriteFile();
        using var cts = new CancellationTokenSource();
        Fake(T1).HangHook = async (_, _) =>
        {
            // Молчание машины дольше срока операции; внешняя отмена — уже после.
            await Task.Delay(300);
            cts.Cancel();
            await Task.Delay(Timeout.Infinite, cts.Token);
        };
        await using var sut = NewPool([T1], perTargetTimeout: TimeSpan.FromMilliseconds(50));

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, cts.Token);

        // Assert
        result.IsSuccess.Should().BeFalse();
        _breaker.IsExcluded(T1, out _).Should()
            .BeTrue("истечение своего срока операции винит машину даже при отменённой попытке");
    }

    // ── бюджеты ───────────────────────────────────────────────────────────

    // AAA: операция к машине — min(10 с, остаток бюджета попытки); ретенция
    // (list/delete) — 30 с и бюджета попытки не касается
    [Fact]
    public async Task PerTargetTimeouts_PutIsMin10sRemaining_RetentionIs30s()
    {
        // Arrange
        var path = WriteFile();
        await using var full = NewPool([T1], attemptBudget: TimeSpan.FromSeconds(30));
        await using var tight = NewPool([T2], attemptBudget: TimeSpan.FromSeconds(4));

        // Act
        await full.PutFileAsync(PutKey, path, Hash, CancellationToken.None);
        await full.ListPrefixAsync(EtcdExportRetention.Prefix, CancellationToken.None);
        await full.DeleteKeysAsync([PutKey], CancellationToken.None);
        await tight.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert — put ограничен 10 с, при малом бюджете — его остатком;
        // list/delete — 30 с (один кэшированный клиент на пару (endpoint, срок))
        EtcdSnapshotS3Pool.DefaultPerTargetTimeout.Should().Be(TimeSpan.FromSeconds(10));
        EtcdSnapshotS3Pool.DefaultRetentionTimeout.Should().Be(TimeSpan.FromSeconds(30));
        _timeouts.Select(t => t.Endpoint).Should().Equal(T1, T1, T2);
        _timeouts.Select(t => t.Timeout).Should().Equal(
            TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(4));
    }

    // AAA: бюджет попытки исчерпан до первого обращения — бюджетный текст,
    // вызовов машин нет
    [Fact]
    public async Task BudgetAlreadyOver_BudgetText_NoCalls()
    {
        // Arrange
        var path = WriteFile();
        await using var sut = NewPool([T1], attemptBudget: TimeSpan.Zero);

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Be(
            $"S3 attempt budget is over before put {PutKey} (TimeoutSec=0)");
        Journal.Should().BeEmpty();
        _timeouts.Should().BeEmpty();
    }

    // AAA: пустой список целей — свой текст исчерпания, вызовов нет
    [Fact]
    public async Task EmptyTargets_NoTargetsText_NoCalls()
    {
        // Arrange
        var path = WriteFile();
        await using var sut = NewPool([]);

        // Act
        var result = await sut.PutFileAsync(PutKey, path, Hash, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Be($"S3 pool exhausted: put {PutKey} — no targets");
        Journal.Should().BeEmpty();
    }

    // AAA: пустой набор ключей — успех без обращений (batch-delete нечего делать)
    [Fact]
    public async Task Delete_EmptySet_SuccessNoCalls()
    {
        // Arrange
        await using var sut = NewPool([T1]);

        // Act
        var result = await sut.DeleteKeysAsync([], CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        Journal.Should().BeEmpty();
    }
}
