using System.Security.Cryptography.X509Certificates;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerTlsHandlerTests
{
    private static WorkerTlsMaterial Material(string? certPem, string? keyPem, string? caPem)
        => new(Options.Create(new ApiTlsOptions
            {
                ClientCert = certPem, ClientKey = keyPem, ClientCaPem = caPem,
            }),
            NullLogger<WorkerTlsMaterial>.Instance);

    [Fact]
    public void Applies_ClientCert_And_ServerCa()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (certPem, keyPem) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var material = Material(certPem, keyPem, caPem);
        using var handler = WorkerTlsHandler.BuildHandler(material.ClientCertificate, material.ServerCaPem);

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
}
