using System.Security.Cryptography.X509Certificates;
using DataCluster.AdminPanel.Api.Https;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelTlsStoreTests
{
    [Fact]
    public void Publish_SetsCertificateAndFingerprint()
    {
        var (certPem, keyPem) = TestPki.SelfSigned("panel");
        using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
        var store = new PanelTlsStore();

        store.Publish(cert, "material");

        store.ActiveCertificate.Should().BeSameAs(cert);
        store.Fingerprint.Should().HaveLength(64);
        store.IsSameMaterial("material").Should().BeTrue();
        store.IsSameMaterial("other").Should().BeFalse();
    }

    [Fact]
    public void PublishNull_ClearsActiveCertificate()
    {
        var store = new PanelTlsStore();
        store.Publish(null, "missing");

        store.ActiveCertificate.Should().BeNull();
        store.Fingerprint.Should().BeNull();
    }
}
