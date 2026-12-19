using DataCluster.AdminPanel.Etcd;

namespace DataCluster.AdminPanel.UnitTests;

public class SnapshotStoreTests
{
    [Fact]
    public void CurrentIsNullBeforeFirstReplace()
        => new SnapshotStore().Current.Should().BeNull();

    [Fact]
    public void ReplaceSetsCurrentAtomically()
    {
        var store = new SnapshotStore();
        var snapshot = TestSnapshots.Healthy(DateTimeOffset.UtcNow);

        store.Replace(snapshot);

        store.Current.Should().BeSameAs(snapshot);
    }
}
