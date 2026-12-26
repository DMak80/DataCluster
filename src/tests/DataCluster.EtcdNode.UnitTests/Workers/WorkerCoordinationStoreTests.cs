using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Чтение/запись отметок через IEtcdGateway без кэша и без lease
// (arch/etcdnode/00-etcd-contract.md §1, §2; processes/j-worker-coordination.md §1).
public class WorkerCoordinationStoreTests
{
    [Fact]
    public async Task ReadHeartbeats_SortedByKey_SkipsMalformedEntries_WithoutErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        var prefix = WorkerCoordinationKeys.HeartbeatsPrefix("s3worker");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [prefix + "w1"] = """{"address":"https://w1:8080","leader_claim":true,"unix":100,"updated_unix":101}""",
            [prefix + "w2"] = "not-a-json",
            [prefix + "w3"] = """{"address":"https://w3:8080","leader_claim":false,"unix":102,"updated_unix":103}""",
        });
        var store = new WorkerCoordinationStore(fake);

        var result = await store.ReadHeartbeatsAsync("s3worker", EtcdDomainKeys.LocalEndpoint, ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        fake.RangeRequests[0].Prefix.Should().Be(prefix);
        result.Value.Keys.Should().Equal("w1", "w3");
        result.Value["w1"].Address.Should().Be("https://w1:8080");
        result.Value["w3"].Unix.Should().Be(102);
    }

    [Fact]
    public async Task ReadHeartbeats_GatewayFailure_ReturnsFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new EtcdUnreachableException("etcd down");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { RangeError = error };
        var store = new WorkerCoordinationStore(fake);

        var result = await store.ReadHeartbeatsAsync("s3worker", EtcdDomainKeys.LocalEndpoint, ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
    }

    [Fact]
    public async Task WriteHeartbeat_WritesPlainKeyWithUpdatedUnix_AndPropagatesFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = "/workers/coordination/s3worker/heartbeats/w1";
        var heartbeat = new WorkerHeartbeat("https://w1:8080", true, 100, 101);
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var store = new WorkerCoordinationStore(fake);

        var written = await store.WriteHeartbeatAsync(
            "s3worker", "w1", heartbeat, EtcdDomainKeys.LocalEndpoint, ct);

        written.IsSuccess.Should().BeTrue(written.Error?.Message);
        fake.Store[key].Should().Be(heartbeat.ToJson());

        fake.FailPutKeys.Add(key);
        var failed = await store.WriteHeartbeatAsync(
            "s3worker", "w1", heartbeat, EtcdDomainKeys.LocalEndpoint, ct);

        failed.IsSuccess.Should().BeFalse();
    }
}
