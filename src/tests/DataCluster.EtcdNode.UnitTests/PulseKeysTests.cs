using DataCluster.EtcdNode.Core;

namespace DataCluster.EtcdNode.UnitTests;

// Проверка канонического списка пульсов (arch/etcdnode/02-snapshots.md §3.1):
// какие ключи не триггерят внеочередной DR-слепок.

public class PulseKeysTests
{
    [Fact]
    public void ServicePrefix_IsPulse()
    {
        // Arrange: ключ Patroni-DCS под /service/
        var key = "/service/shop-1/leader";

        // Act
        var isPulse = PulseKeys.IsPulse(key);

        // Assert: весь префикс — пульс
        isPulse.Should().BeTrue();
    }

    [Fact]
    public void HaMasterKey_IsPulse()
    {
        // Arrange: мастер-ключ HA-контура
        var key = "/clusters/shop/shards/s1/master";

        // Act
        var isPulse = PulseKeys.IsPulse(key);

        // Assert
        isPulse.Should().BeTrue();
    }

    [Fact]
    public void AgentDomainPrefix_IsPulse()
    {
        // Arrange: служебные ключи домена самого агента (leader/instances/
        // api/snapshots) — статус-puts экспортёра не должны триггерить слепки
        var key = "/etcd/snapshots";

        // Act
        var isPulse = PulseKeys.IsPulse(key);

        // Assert
        isPulse.Should().BeTrue();
        PulseKeys.IsPulse("/etcd/leader").Should().BeTrue();
        PulseKeys.IsPulse("/etcd/instances/node1").Should().BeTrue();
        PulseKeys.IsPulse("/etcd/api/node1").Should().BeTrue();
    }

    [Fact]
    public void WorkerCoordinationHeartbeats_ArePulses_ButWorkerCounts_IsImportant()
    {
        // Arrange: отметки живости воркеров (процесс J и POST /api/s3worker/heartbeat)
        // и рабочий ключ ветки «тип + количество»
        var etcdHeartbeat = "/workers/coordination/etcdnode/heartbeats/node1";
        var s3Heartbeat = "/workers/coordination/s3worker/heartbeats/w1";
        var countsKey = "/workers/counts/s3worker";

        // Act + Assert: отметки — пульсы, рабочий ключ — не пульс
        PulseKeys.IsPulse(etcdHeartbeat).Should().BeTrue();
        PulseKeys.IsPulse(s3Heartbeat).Should().BeTrue();
        PulseKeys.IsPulse(countsKey).Should().BeFalse();

        // Перезапись только отметок не триггерит внеочередной DR-слепок,
        // появление рабочего ключа — триггерит
        var baseline = new Dictionary<string, long>
        {
            [etcdHeartbeat] = 1,
            [s3Heartbeat] = 1,
        };
        var pulsesOnly = new Dictionary<string, long>
        {
            [etcdHeartbeat] = 2,
            [s3Heartbeat] = 3,
        };
        var withCounts = new Dictionary<string, long>(pulsesOnly) { [countsKey] = 1 };

        ChangeMapDiff.IsImportant(baseline, pulsesOnly).Should().BeFalse();
        ChangeMapDiff.IsImportant(baseline, withCounts).Should().BeTrue();
    }

    [Theory]
    [InlineData("/clusters/shop/shards/s1/routing")]
    [InlineData("/service")]
    [InlineData("/clusters/shop/shards/s1")]
    [InlineData("/clusters/shop/shards/s1/master/x")]
    [InlineData("/datacluster/work")]
    [InlineData("/etcdnode")]
    [InlineData("/etcd/config")]
    [InlineData("/etcd/nodes/7f3c9a21b4e60d58/state")]
    [InlineData("/etcd/work")]
    [InlineData("/etcdnode/snapshots")]
    [InlineData("/etcd/snapshots-extra")]
    [InlineData("/etcd/instances-other")]
    public void OtherKeys_NotPulse(string key)
    {
        // Arrange: ключи вне канонических пульсов (в т.ч. «/etcd» без
        // завершающего слэша, старые домены и похожие префиксы)

        // Act
        var isPulse = PulseKeys.IsPulse(key);

        // Assert: всё прочее — важное
        isPulse.Should().BeFalse();
    }
}
