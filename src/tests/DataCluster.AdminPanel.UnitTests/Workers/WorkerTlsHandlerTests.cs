using System.Security.Cryptography.X509Certificates;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerTlsHandlerTests
{
    private static WorkerTlsMaterial MaterialWith(string certPem, string keyPem, long updated)
    {
        var settings = new PanelSettingsStore();
        settings.Replace(new PanelSettingsSnapshot("net", null, null, null, certPem, keyPem, updated));
        return new WorkerTlsMaterial(settings);
    }

    private sealed class StubSnapshotStore : ISnapshotStore
    {
        public DataCluster.AdminPanel.Core.EtcdSnapshot? Current { get; set; }
        public void Replace(DataCluster.AdminPanel.Core.EtcdSnapshot snapshot) => Current = snapshot;
    }

    [Fact]
    public void Applies_ClientCert_And_ServerCa()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (certPem, keyPem) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var material = MaterialWith(certPem, keyPem, 10);
        using var handler = WorkerTlsHandler.BuildHandler(material.ClientCertificate, caPem);

        handler.SslOptions.ClientCertificates.Should().NotBeNull();
        handler.SslOptions.ClientCertificates!.Count.Should().Be(1);
        handler.SslOptions.RemoteCertificateValidationCallback.Should().NotBeNull();
    }

    [Fact]
    public void MissingClientCert_NoHttpFallback_AndCaCallbackRejects()
    {
        using var handler = WorkerTlsHandler.BuildHandler(null, null);

        handler.SslOptions.ClientCertificates.Should().BeNull();
        handler.SslOptions.RemoteCertificateValidationCallback.Should().NotBeNull();
        handler.SslOptions.RemoteCertificateValidationCallback!(new object(), null, null, System.Net.Security.SslPolicyErrors.None)
            .Should().BeFalse();
    }

    [Fact]
    public void UpdatedMaterial_ChangesClientCertificate()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (firstPem, firstKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel-1", TestPki.ClientAuth);
        var (secondPem, secondKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel-2", TestPki.ClientAuth);
        var material = MaterialWith(firstPem, firstKey, 10);
        var first = material.ClientCertificate!.Thumbprint;

        material.Update(secondPem, secondKey, 11);

        material.ClientCertificate!.Thumbprint.Should().NotBe(first);
        material.UpdatedUnix.Should().Be(11);
    }
}
