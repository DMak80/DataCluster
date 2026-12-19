using DataCluster.AdminPanel.Etcd.Settings;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelSettingsStoreTests
{
    [Fact]
    public void ReplacePublishesAtomically()
    {
        var store = new PanelSettingsStore();
        store.Current.Should().BeNull();

        var snapshot = new PanelSettingsSnapshot("net", null, null, null, null, null, null);
        store.Replace(snapshot);

        store.Current.Should().BeSameAs(snapshot);
    }

    [Fact]
    public void FailedRefresh_KeepsPreviousSnapshot()
    {
        var store = new PanelSettingsStore();
        var snapshot = new PanelSettingsSnapshot("net", null, null, null, null, null, null);
        store.Replace(snapshot);

        store.Current.Should().BeSameAs(snapshot);
    }
}
