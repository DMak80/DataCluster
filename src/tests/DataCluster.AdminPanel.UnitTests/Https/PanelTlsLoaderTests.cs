using DataCluster.AdminPanel.Api.Https;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelTlsLoaderTests
{
    private static PanelTlsLoader Make(PanelTlsOptions tls, PanelTlsStore store)
        => new(Options.Create(tls), store, NullLogger<PanelTlsLoader>.Instance);

    [Fact]
    public void Loads_ValidPemPair()
    {
        var (certPem, keyPem) = TestPki.SelfSigned("panel");
        var tls = new PanelTlsOptions { Cert = certPem, Key = keyPem };
        var store = new PanelTlsStore();
        var loader = Make(tls, store);

        loader.LoadOnce();

        store.ActiveCertificate.Should().NotBeNull();
    }

    [Fact]
    public void BrokenPair_IsNotPublished()
    {
        var tls = new PanelTlsOptions { Cert = "bad", Key = "bad" };
        var store = new PanelTlsStore();
        var loader = Make(tls, store);

        loader.LoadOnce();

        store.ActiveCertificate.Should().BeNull();
    }

    [Fact]
    public void NewLoader_WithNewEnvMaterial_SwapsActiveCertificate()
    {
        var (firstPem, firstKey) = TestPki.SelfSigned("panel-1");
        var (secondPem, secondKey) = TestPki.SelfSigned("panel-2");
        var store = new PanelTlsStore();
        var firstLoader = Make(new PanelTlsOptions { Cert = firstPem, Key = firstKey }, store);
        firstLoader.LoadOnce();
        var first = store.ActiveCertificate!.Thumbprint;

        var secondLoader = Make(new PanelTlsOptions { Cert = secondPem, Key = secondKey }, store);
        secondLoader.LoadOnce();

        store.ActiveCertificate!.Thumbprint.Should().NotBe(first);
    }
}
