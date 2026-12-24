using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Discovery;

namespace DataCluster.AdminPanel.UnitTests;

public class DiscoveryStoreTests
{
    [Fact]
    public void Initial_IsEmpty()
    {
        var store = new DiscoveryStore();

        store.Current.Should().BeEmpty();
    }

    [Fact]
    public void Replace_ReturnsLatestList()
    {
        var store = new DiscoveryStore();
        var n1 = new WorkerEndpoint("n1", "https://n1:8080", 1);
        var n2 = new WorkerEndpoint("n2", "https://n2:8080", 2);
        var first = new[] { n1 };
        var second = new[] { n2 };

        store.Current.Should().BeEmpty();
        store.Replace(first);
        store.Replace(second);

        store.Current.Should().Equal(n2);
        store.Current.Should().NotContain(n1);
        ReferenceEquals(store.Current, second).Should().BeTrue();
    }
}
