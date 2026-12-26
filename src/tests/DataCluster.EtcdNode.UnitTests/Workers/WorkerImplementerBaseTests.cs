using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Пятый элемент общего интерфейса имплементера: адреса/статусы по отметкам без кэша
// (arch/etcdnode/11-workers.md §2, 12-worker-coordination.md §2–§3).
public class WorkerImplementerBaseTests
{
    [Fact]
    public async Task GetAddressAndStatusAsync_ReadsHeartbeatsWithoutCache_AndDerivesStatuses()
    {
        var ct = TestContext.Current.CancellationToken;
        var prefix = WorkerCoordinationKeys.HeartbeatsPrefix("s3worker");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [prefix + "a"] = """{"address":"https://a:8080","leader_claim":true,"unix":995,"updated_unix":996}""",
            [prefix + "b"] = """{"address":"https://b:8080","leader_claim":true,"unix":950,"updated_unix":951}""",
        });
        var store = new WorkerCoordinationStore(fake);
        var impl = new TestImplementer(
            store, EtcdDomainKeys.LocalEndpoint, () => (30, 90),
            new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1000)));

        var first = await impl.GetAddressAndStatusAsync(ct);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        fake.RangeRequests[0].Prefix.Should().Be(prefix);
        fake.RangeRequests[0].Endpoint.Should().Be(EtcdDomainKeys.LocalEndpoint);
        first.Value.Should().HaveCount(2);
        first.Value[0].Instance.Should().Be("a");
        first.Value[0].Address.Should().Be("https://a:8080");
        first.Value[0].Status.Should().Be("ACTIVE");
        first.Value[0].Leader.Should().BeTrue();
        first.Value[0].LastSeenUnix.Should().Be(995);
        first.Value[1].Instance.Should().Be("b");
        first.Value[1].Address.Should().Be("https://b:8080");
        first.Value[1].Status.Should().Be("STALE");
        first.Value[1].Leader.Should().BeFalse();
        first.Value[1].LastSeenUnix.Should().Be(950);

        fake.Store[prefix + "b"] =
            """{"address":"https://b2:8080","leader_claim":false,"unix":999,"updated_unix":999}""";
        var second = await impl.GetAddressAndStatusAsync(ct);

        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        fake.RangeRequests.Should().HaveCount(2);
        second.Value[1].Address.Should().Be("https://b2:8080");
        second.Value[1].Status.Should().Be("ACTIVE");
        second.Value[1].Leader.Should().BeFalse();
        second.Value[1].LastSeenUnix.Should().Be(999);
    }

    [Fact]
    public async Task GetAddressAndStatusAsync_EmptyStore_ReturnsEmptyItems()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var impl = new TestImplementer(
            new WorkerCoordinationStore(fake), EtcdDomainKeys.LocalEndpoint, () => (30, 90),
            new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1000)));

        var result = await impl.GetAddressAndStatusAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAddressAndStatusAsync_GatewayFailure_ReturnsFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new EtcdUnreachableException("etcd down");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { RangeError = error };
        var impl = new TestImplementer(
            new WorkerCoordinationStore(fake), EtcdDomainKeys.LocalEndpoint, () => (30, 90),
            new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1000)));

        var result = await impl.GetAddressAndStatusAsync(ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
    }

    private sealed class TestImplementer(
        WorkerCoordinationStore store, string endpoint,
        Func<(int ActiveSec, int UnreachableSec)> liveness, TimeProvider time)
        : WorkerImplementerBase(store, endpoint, liveness, time)
    {
        public override string Type => "s3worker";

        public override Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct)
            => throw new NotSupportedException();

        public override Task<Result> StartOneAsync(CancellationToken ct)
            => throw new NotSupportedException();

        public override Task<Result> StopOneAsync(CancellationToken ct)
            => throw new NotSupportedException();
    }
}
