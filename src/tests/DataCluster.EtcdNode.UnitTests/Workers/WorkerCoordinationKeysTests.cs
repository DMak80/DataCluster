using DataCluster.EtcdNode.Core.Workers;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Coordination-ключи /workers/coordination/<type>/heartbeats/<instance>
// (arch/etcdnode/00-etcd-contract.md §1, 12-worker-coordination.md §1).
public class WorkerCoordinationKeysTests
{
    [Fact]
    public void TryParseHeartbeat_ParsesValidKey_RejectsWrongSegmentsAndEmptyInstance()
    {
        WorkerCoordinationKeys.HeartbeatsPrefix("s3worker")
            .Should().Be("/workers/coordination/s3worker/heartbeats/");
        WorkerCoordinationKeys.Heartbeat("s3worker", "w1")
            .Should().Be("/workers/coordination/s3worker/heartbeats/w1");

        WorkerCoordinationKeys.TryParseHeartbeat(
            "/workers/coordination/s3worker/heartbeats/w1", out var type, out var instance)
            .Should().BeTrue();
        type.Should().Be("s3worker");
        instance.Should().Be("w1");

        foreach (var key in new[]
                 {
                     "/workers/coordination/s3worker/other/w1",
                     "/workers/coordination/s3worker/heartbeats/",
                     "/etcd/api/w1",
                 })
        {
            WorkerCoordinationKeys.TryParseHeartbeat(key, out _, out _).Should().BeFalse(key);
        }
    }
}
