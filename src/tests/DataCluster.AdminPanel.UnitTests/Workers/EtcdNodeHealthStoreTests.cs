using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdNodeHealthStoreTests
{
    [Fact]
    public void ReplacePublishesAtomically()
    {
        var store = new EtcdNodeHealthStore();
        store.Current.Should().BeNull();

        var health = new[] { new WorkerHealth("n1", "https://n1:8080", WorkerHealthStatus.Healthy, DateTimeOffset.UtcNow, null) };
        store.Replace(health);

        store.Current.Should().BeSameAs(health);
    }
}
