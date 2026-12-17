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

    [Theory]
    [InlineData("/clusters/shop/shards/s1/routing")]
    [InlineData("/service")]
    [InlineData("/clusters/shop/shards/s1")]
    [InlineData("/clusters/shop/shards/s1/master/x")]
    [InlineData("/datacluster/work")]
    [InlineData("/etcdnode")]
    [InlineData("/etcd/config")]
    [InlineData("/etcd/nodes/1/state")]
    [InlineData("/etcd/portalloc")]
    [InlineData("/etcd/work")]
    [InlineData("/etcd/locks/portalloc")]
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
