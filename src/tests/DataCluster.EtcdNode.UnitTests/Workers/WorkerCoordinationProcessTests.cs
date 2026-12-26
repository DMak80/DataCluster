using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Процесс J (arch/etcdnode/processes/j-worker-coordination.md §1,
// 12-worker-coordination.md §1): отметки etcdnode из lease-ключей.
public class WorkerCoordinationProcessTests
{
    private const long ObservationUnix = 1798243200; // 2026-12-26T00:00:00Z
    private static readonly DateTimeOffset ObservationTime =
        new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    private static WorkerCoordinationProcess Create(IEtcdGateway gateway, TimeProvider time)
        => new(gateway, new WorkerCoordinationStore(gateway), time,
            NullLogger<WorkerCoordinationProcess>.Instance);

    [Fact]
    public async Task Tick_FormsEtcdnodeHeartbeats_FromLeaseKeys_WithUrlLeaderClaimAndUnix()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(ObservationTime);
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/etcd/instances/node1"] = "node1",
            ["/etcd/api/node1"] = """{"url":"https://node1:8080","instance":"node1","since_unix":10}""",
            [EtcdDomainKeys.LeaderKey] = """{"instance":"node1","since_unix":10}""",
        });
        var process = Create(fake, time);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var key = "/workers/coordination/etcdnode/heartbeats/node1";
        fake.Store.Should().ContainKey(key);
        var heartbeat = WorkerHeartbeat.TryParse(fake.Store[key]);
        heartbeat.Should().NotBeNull();
        heartbeat!.Address.Should().Be("https://node1:8080");
        heartbeat.LeaderClaim.Should().BeTrue();
        heartbeat.Unix.Should().Be(ObservationUnix);
        heartbeat.UpdatedUnix.Should().Be(ObservationUnix);
    }

    [Fact]
    public async Task Tick_SecondInstanceHasLeaderClaimFalse_AndApiWithoutLiveInstanceIgnored()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(ObservationTime);
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/etcd/instances/node1"] = "node1",
            ["/etcd/instances/node3"] = "node3",
            ["/etcd/api/node1"] = """{"url":"https://node1:8080","instance":"node1","since_unix":10}""",
            ["/etcd/api/node2"] = """{"url":"https://node2:8080","instance":"node2","since_unix":10}""",
            ["/etcd/api/node3"] = """{"url":"https://node3:8080","instance":"node3","since_unix":10}""",
            [EtcdDomainKeys.LeaderKey] = """{"instance":"node1","since_unix":10}""",
        });
        var process = Create(fake, time);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var prefix = WorkerCoordinationKeys.HeartbeatsPrefix("etcdnode");
        fake.Store.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(k => k, StringComparer.Ordinal)
            .Should().Equal(prefix + "node1", prefix + "node3");
        WorkerHeartbeat.TryParse(fake.Store[prefix + "node1"])!.LeaderClaim.Should().BeTrue();
        WorkerHeartbeat.TryParse(fake.Store[prefix + "node3"])!.LeaderClaim.Should().BeFalse();
    }

    [Fact]
    public async Task Tick_UpdatedUnixIsWriteTime_NotObservationTime()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(ObservationTime);
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/etcd/instances/node1"] = "node1",
            ["/etcd/api/node1"] = """{"url":"https://node1:8080","instance":"node1","since_unix":10}""",
            [EtcdDomainKeys.LeaderKey] = """{"instance":"node1","since_unix":10}""",
        });
        var advancing = new AdvanceTimeOnApiRange(fake, time);
        var process = Create(advancing, time);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var heartbeat = WorkerHeartbeat.TryParse(fake.Store["/workers/coordination/etcdnode/heartbeats/node1"]);
        heartbeat.Should().NotBeNull();
        heartbeat!.Unix.Should().Be(ObservationUnix);
        heartbeat.UpdatedUnix.Should().Be(ObservationUnix + 3);
    }

    [Fact]
    public async Task Tick_RangeFailure_ReturnsFailed_AndWritesNoHeartbeats()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(ObservationTime);
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/etcd/instances/node1"] = "node1",
            ["/etcd/api/node1"] = """{"url":"https://node1:8080","instance":"node1","since_unix":10}""",
            [EtcdDomainKeys.LeaderKey] = """{"instance":"node1","since_unix":10}""",
        })
        {
            RangeError = new EtcdUnreachableException("etcd down"),
        };
        var process = Create(fake, time);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(fake.RangeError);
        fake.Store.Keys.Should().NotContain(k => k.StartsWith(
            WorkerCoordinationKeys.HeartbeatsPrefix("etcdnode"), StringComparison.Ordinal));
    }

    // Локальный декоратор: сдвигает FakeTimeProvider между наблюдением lease-ключей
    // и расчётом updated_unix, чтобы разделить unix (наблюдение) и updated_unix (запись).
    // Сдвиг на RangeAsync /etcd/api/ выбран вместо PutAsync отметки: по шагу 2 плана
    // updated_unix вычисляется до вызова store.WriteHeartbeatAsync, поэтому сдвиг
    // внутри PutAsync на значение уже не влияет.
    private sealed class AdvanceTimeOnApiRange(FakeEtcdGateway inner, FakeTimeProvider time) : IEtcdGateway
    {
        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
        {
            if (prefix == EtcdDomainKeys.ApiPrefix)
                time.Advance(TimeSpan.FromSeconds(3));
            return inner.RangeAsync(endpoint, prefix, ct);
        }

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => inner.GetAsync(endpoint, key, ct);

        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
        {
            return inner.PutAsync(endpoint, key, value, lease, ct);
        }

        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
            => inner.TxnAsync(endpoint, req, ct);

        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => inner.LeaseGrantAsync(endpoint, ttlSec, ct);

        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseRevokeAsync(endpoint, lease, ct);

        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseKeepaliveAsync(endpoint, lease, ct);

        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => inner.SnapshotSaveAsync(endpoint, ct);

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
            => inner.StatusAsync(endpoint, ct);

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => inner.MemberListAsync(endpoint, ct);

        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
            => inner.MemberAddAsync(endpoint, peerUrls, isLearner, name, ct);

        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberRemoveAsync(endpoint, memberId, ct);

        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberPromoteAsync(endpoint, memberId, ct);

        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => inner.AlarmAsync(endpoint, ct);

        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => inner.CompactAsync(endpoint, revision, ct);

        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => inner.DefragmentAsync(endpoint, ct);
    }
}
