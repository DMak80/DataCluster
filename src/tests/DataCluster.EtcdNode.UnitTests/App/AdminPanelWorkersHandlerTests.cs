using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.App;

// Обработчик GET /api/admin-panel/workers/{type} (arch/etcdnode/07-api.md §2,
// 12-worker-coordination.md §2–§3, processes/j-worker-coordination.md §3).
public class AdminPanelWorkersHandlerTests
{
    private static (AdminPanelWorkersHandler Handler, FakeEtcdGateway Fake, FakeTimeProvider Time, EtcdNodeOptionsProvider Options)
        NewHandler(IReadOnlyDictionary<string, string>? store = null, Exception? rangeError = null, DateTimeOffset? now = null)
    {
        var fake = new FakeEtcdGateway(store ?? new Dictionary<string, string>())
        {
            RangeError = rangeError,
        };
        var time = new FakeTimeProvider(now ?? new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero));
        var options = new EtcdNodeOptionsProvider(new EtcdNodeOptions());
        var handler = new AdminPanelWorkersHandler(
            new WorkerCoordinationStore(fake), options, time);
        return (handler, fake, time, options);
    }

    // 1. Неизвестный тип — 404 на уровне обработчика, etcd не читается.
    [Fact]
    public async Task Handle_UnknownType_ReturnsUnknownWorkerTypeException_WithoutReadingEtcd()
    {
        var ct = TestContext.Current.CancellationToken;
        var (handler, fake, _, _) = NewHandler();

        var result = await handler.HandleAsync("unknown", ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<UnknownWorkerTypeException>();
        fake.RangeCalls.Should().Be(0);
    }

    // 2. Пустое хранилище — 200 {"items":[]}, чтение по префиксу типа.
    [Fact]
    public async Task Handle_EmptyStore_ReturnsEmptyItems()
    {
        var ct = TestContext.Current.CancellationToken;
        var (handler, fake, _, _) = NewHandler();

        var result = await handler.HandleAsync("s3worker", ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().BeEmpty();
        fake.RangeRequests[0].Prefix.Should().Be("/workers/coordination/s3worker/heartbeats/");
    }

    // 3. Статусы по давности с живыми порогами, наблюдаемый лидер и сортировка Ordinal.
    [Fact]
    public async Task Handle_DerivesStatusesLeaderAndSorting_WithLiveThresholds()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);
        var unix = now.ToUnixTimeSeconds();
        var store = new Dictionary<string, string>
        {
            [WorkerCoordinationKeys.Heartbeat("s3worker", "b")] =
                new WorkerHeartbeat("https://b:8080", true, unix - 10, unix - 10).ToJson(),
            [WorkerCoordinationKeys.Heartbeat("s3worker", "a")] =
                new WorkerHeartbeat("https://a:8080", true, unix - 20, unix - 20).ToJson(),
            [WorkerCoordinationKeys.Heartbeat("s3worker", "c")] =
                new WorkerHeartbeat("https://c:8080", true, unix - 50, unix - 50).ToJson(),
            [WorkerCoordinationKeys.Heartbeat("s3worker", "d")] =
                new WorkerHeartbeat("https://d:8080", true, unix - 100, unix - 100).ToJson(),
        };
        var (handler, _, _, options) = NewHandler(store, now: now);
        options.Current.Workers = new WorkerLivenessOptions { ActiveSec = 30, UnreachableSec = 90 };

        var result = await handler.HandleAsync("s3worker", ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var items = result.Value.Items;
        items.Select(i => i.Instance).Should().Equal("a", "b", "c", "d");
        items[0].Status.Should().Be("ACTIVE");
        items[0].Leader.Should().BeTrue();
        items[0].Address.Should().Be("https://a:8080");
        items[0].LastSeenUnix.Should().Be(unix - 20);
        items[1].Status.Should().Be("ACTIVE");
        items[1].Leader.Should().BeFalse();
        items[1].Address.Should().Be("https://b:8080");
        items[1].LastSeenUnix.Should().Be(unix - 10);
        items[2].Status.Should().Be("STALE");
        items[2].Leader.Should().BeFalse();
        items[2].Address.Should().Be("https://c:8080");
        items[2].LastSeenUnix.Should().Be(unix - 50);
        items[3].Status.Should().Be("UNREACHABLE");
        items[3].Leader.Should().BeFalse();
        items[3].Address.Should().Be("https://d:8080");
        items[3].LastSeenUnix.Should().Be(unix - 100);
    }

    // 4. Отказ чтения etcd — Failed (маршрут отдаёт 503).
    [Fact]
    public async Task Handle_EtcdFailure_ReturnsFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new EtcdUnreachableException("etcd down");
        var (handler, _, _, _) = NewHandler(rangeError: error);

        var result = await handler.HandleAsync("s3worker", ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
    }
}
