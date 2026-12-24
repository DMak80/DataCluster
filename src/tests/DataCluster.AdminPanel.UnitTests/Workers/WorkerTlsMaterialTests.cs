using System.Security.Cryptography.X509Certificates;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerTlsMaterialTests
{
    private static WorkerTlsMaterial Material(string? certPem, string? keyPem, string? caPem)
        => new(Options.Create(new ApiTlsOptions
            {
                ClientCert = certPem, ClientKey = keyPem, ClientCaPem = caPem,
            }),
            NullLogger<WorkerTlsMaterial>.Instance);

    [Fact]
    public void ReadsClientCertificateAndServerCaFromOptions()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (certPem, keyPem) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);

        var material = Material(certPem, keyPem, caPem);

        material.ClientCertificate!.Thumbprint.Should().Be(X509Certificate2.CreateFromPem(certPem).Thumbprint);
        material.ServerCaPem.Should().Be(caPem);
    }

    [Fact]
    public void MissingKey_YieldsNullCertificate()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (certPem, _) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);

        var material = Material(certPem, null, caPem);

        material.ClientCertificate.Should().BeNull();
        material.ServerCaPem.Should().Be(caPem);
    }

    [Fact]
    public void BrokenPair_YieldsNullCertificate_DoesNotThrow()
    {
        var material = Material("CERT", "KEY", null);

        material.ClientCertificate.Should().BeNull();
    }

    [Fact]
    public void MissingCa_YieldsNullServerCa()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (certPem, keyPem) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);

        var material = Material(certPem, keyPem, " ");

        material.ServerCaPem.Should().BeNull();
        material.ClientCertificate.Should().NotBeNull();
    }
}
