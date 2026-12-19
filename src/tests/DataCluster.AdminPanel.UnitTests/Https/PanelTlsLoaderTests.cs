using DataCluster.AdminPanel.Api.Https;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelTlsLoaderTests
{
    private static PanelTlsLoader Make(PanelSettingsStore settings, PanelTlsStore store)
        => new(settings, store, Options.Create(new EtcdOptions()), NullLogger<PanelTlsLoader>.Instance);

    [Fact]
    public void Loads_ValidPemPair()
    {
        var (certPem, keyPem) = TestPki.SelfSigned("panel");
        var settings = new PanelSettingsStore();
        settings.Replace(new PanelSettingsSnapshot("net", null, certPem, keyPem, null, null, null));
        var store = new PanelTlsStore();
        var loader = Make(settings, store);

        loader.LoadOnce();

        store.ActiveCertificate.Should().NotBeNull();
    }

    [Fact]
    public void BrokenPair_IsNotPublished()
    {
        var settings = new PanelSettingsStore();
        settings.Replace(new PanelSettingsSnapshot("net", null, "bad", "bad", null, null, null));
        var store = new PanelTlsStore();
        var loader = Make(settings, store);

        loader.LoadOnce();

        store.ActiveCertificate.Should().BeNull();
    }

    [Fact]
    public void MaterialChange_SwapsActiveCertificate()
    {
        var (firstPem, firstKey) = TestPki.SelfSigned("panel-1");
        var (secondPem, secondKey) = TestPki.SelfSigned("panel-2");
        var settings = new PanelSettingsStore();
        settings.Replace(new PanelSettingsSnapshot("net", null, firstPem, firstKey, null, null, null));
        var store = new PanelTlsStore();
        var loader = Make(settings, store);
        loader.LoadOnce();
        var first = store.ActiveCertificate!.Thumbprint;

        settings.Replace(new PanelSettingsSnapshot("net", null, secondPem, secondKey, null, null, null));
        loader.LoadOnce();

        store.ActiveCertificate!.Thumbprint.Should().NotBe(first);
    }
}
