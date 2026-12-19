using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

// TLS-пакет: CN CA/сервера/клиента, полный SAN серверного серта (включая IP),
// EKU, валидность цепочки против CA (arch/startup-panel/04-tls-zip.md §1).
public class TlsGeneratorTests
{
    [Fact]
    public void Cn_AreCanonical()
    {
        var tls = TlsGenerator.Generate();
        ReadCert(tls.CaPem).Subject.Should().Be($"CN={TlsGenerator.CaCn}");
        ReadCert(tls.ServerCertPem).Subject.Should().Be($"CN={TlsGenerator.ServerCn}");
        ReadCert(tls.ClientCertPem).Subject.Should().Be($"CN={TlsGenerator.ClientCn}");
    }

    [Fact]
    public void ServerSan_CoversAllTargets_IncludingIp()
    {
        var tls = TlsGenerator.Generate();
        var cert = ReadCert(tls.ServerCertPem);
        var san = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        var entries = san.EnumerateDnsNames().ToList();
        var ips = san.EnumerateIPAddresses().Select(ip => ip.ToString()).ToList();

        entries.Should().BeEquivalentTo([
            "etcdnode", "etcd-seed",
            "etcd-node-1", "etcd-node-2", "etcd-node-3",
            "etcd-node-4", "etcd-node-5", "etcd-node-6", "etcd-node-7",
            "localhost", "host.docker.internal",
        ]);
        ips.Should().BeEquivalentTo(["127.0.0.1"]);
    }

    [Fact]
    public void Ekus_AreServerAuthAndClientAuth()
    {
        var tls = TlsGenerator.Generate();
        var server = ReadCert(tls.ServerCertPem);
        var client = ReadCert(tls.ClientCertPem);

        server.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
            .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
            .Should().Contain("1.3.6.1.5.5.7.3.1"); // serverAuth
        client.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
            .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
            .Should().Contain("1.3.6.1.5.5.7.3.2"); // clientAuth
    }

    [Fact]
    public void Chain_ValidatesAgainstCa()
    {
        var tls = TlsGenerator.Generate();
        var ca = ReadCert(tls.CaPem);
        foreach (var pem in new[] { tls.ServerCertPem, tls.ClientCertPem })
        {
            using var chain = new X509Chain
            {
                ChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    RevocationMode = X509RevocationMode.NoCheck,
                },
            };
            chain.ChainPolicy.CustomTrustStore.Add(ca);
            chain.Build(ReadCert(pem)).Should().BeTrue(
                "листовой серт обязан быть подписан CA пакета");
        }
    }

    [Fact]
    public void Keys_AreExportedAsPem()
    {
        var tls = TlsGenerator.Generate();
        tls.ServerKeyPem.Should().Contain("PRIVATE KEY");
        tls.ClientKeyPem.Should().Contain("PRIVATE KEY");
    }

    [Fact]
    public void Generate_ContainsCaPrivateKey()
    {
        var tls = TlsGenerator.Generate();
        tls.CaKeyPem.Should().NotBeNullOrEmpty().And.Contain("PRIVATE KEY");
    }

    [Fact]
    public void WithPanelCertificate_DnsHost_UsesCanonicalSubjectSanOrgEkuAndRsa2048()
    {
        var tls = TlsGenerator.Generate();
        var panel = TlsGenerator.WithPanelCertificate(tls, "docker-host", "dc-net");

        var cert = ReadCert(panel.PanelCertPem!);
        cert.Subject.Should().Be("CN=docker-host, O=dc-net");
        cert.SubjectName.Name.Should().Contain("O=dc-net");
        cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single()
            .EnumerateDnsNames().Should().Contain("docker-host");
        cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
            .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
            .Should().Contain("1.3.6.1.5.5.7.3.1");
        using var rsa = RSA.Create();
        rsa.ImportFromPem(panel.PanelKeyPem);
        rsa.KeySize.Should().Be(2048);
    }

    [Fact]
    public void WithPanelCertificate_IpHost_PutsIpSan()
    {
        var tls = TlsGenerator.Generate();
        var panel = TlsGenerator.WithPanelCertificate(tls, "192.168.0.5", "dc-net");
        var cert = ReadCert(panel.PanelCertPem!);
        cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single()
            .EnumerateIPAddresses().Select(ip => ip.ToString())
            .Should().Contain("192.168.0.5");
    }

    [Fact]
    public void WithPanelCertificate_IsSelfSigned()
    {
        var tls = TlsGenerator.Generate();
        var panel = TlsGenerator.WithPanelCertificate(tls, "docker-host", "dc-net");
        var cert = ReadCert(panel.PanelCertPem!);
        using var chain = new X509Chain
        {
            ChainPolicy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = X509RevocationMode.NoCheck,
                CustomTrustStore = { cert },
            },
        };
        chain.Build(cert).Should().BeTrue("самоподписанный серт валидируется собственным корнем");
    }

    [Fact]
    public void WithPanelCertificate_GeneratesFreshCertificate()
    {
        var tls = TlsGenerator.Generate();
        var first = TlsGenerator.WithPanelCertificate(tls, "docker-host", "dc-net");
        var second = TlsGenerator.WithPanelCertificate(tls, "docker-host", "dc-net");
        ReadCert(first.PanelCertPem!).SerialNumber.Should().NotBe(ReadCert(second.PanelCertPem!).SerialNumber);
    }

    private static X509Certificate2 ReadCert(string pem)
    {
        var base64 = string.Concat(pem
            .Split('\n')
            .Where(line => !line.Contains("-----", StringComparison.Ordinal))
            .Select(line => line.Trim()));
        return X509CertificateLoader.LoadCertificate(Convert.FromBase64String(base64));
    }
}
