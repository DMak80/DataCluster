using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;

namespace DataCluster.EtcdNode.UnitTests.Tls;

// Отпечаток серта — примитив условия 3 признака полного восстановления
// (spec.md §4.2; plan.md §2.2): SHA-256 от RawData, hex в нижнем регистре.
public class ApiTlsValidatorTests
{
    [Fact]
    public void Thumbprint_MatchesSha256OfRawData_AndRejectsBrokenPem()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa("thumbprint-unit");
        var (certPem, _) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(caPem, caKeyPem),
            "etcd-node-thumbprint-unit",
            ["etcd-node-thumbprint-unit"],
            [],
            DateTimeOffset.UtcNow);
        using var cert = X509Certificate2.CreateFromPem(certPem);
        var expected = Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();

        var actual = ApiTlsValidator.Thumbprint(certPem);

        actual.Should().Be(expected);
        actual.Should().MatchRegex("^[0-9a-f]{64}$");

        var broken = () => ApiTlsValidator.Thumbprint("not-a-valid-pem");
        broken.Should().Throw<CryptographicException>();
    }
}
