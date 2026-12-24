using System.IO.Compression;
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

    [Fact]
    public void GenerateBootstrap_Ca_IsCanonicalAndOneDay()
    {
        var bootstrap = TlsGenerator.GenerateBootstrap();
        var ca = ReadCert(bootstrap.BootstrapCaCertPem);

        ca.Subject.Should().Be("CN=datacluster-bootstrap-ca");
        ca.Extensions.OfType<X509BasicConstraintsExtension>().Single()
            .CertificateAuthority.Should().BeTrue();
        ca.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages
            .Should().HaveFlag(X509KeyUsageFlags.KeyCertSign);
        (ca.NotAfter - ca.NotBefore).Should().Be(TimeSpan.FromDays(1));
        bootstrap.BootstrapCaKeyPem.Should().Contain("PRIVATE KEY");
        using var rsa = RSA.Create();
        rsa.ImportFromPem(bootstrap.BootstrapCaKeyPem);
        rsa.KeySize.Should().Be(4096);
        Validates(ca, ca).Should().BeTrue("временный CA самоподписан");
    }

    [Fact]
    public void GenerateBootstrap_ClientCert_IsCanonicalAndOneDay()
    {
        var bootstrap = TlsGenerator.GenerateBootstrap();
        var client = ReadCert(bootstrap.BootstrapClientCertPem);

        client.Subject.Should().Be("CN=seed");
        client.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
            .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
            .Should().Contain("1.3.6.1.5.5.7.3.2");
        client.Extensions.OfType<X509SubjectAlternativeNameExtension>().Should().BeEmpty();
        client.Extensions.OfType<X509BasicConstraintsExtension>().Single()
            .CertificateAuthority.Should().BeFalse();
        (client.NotAfter - client.NotBefore).Should().Be(TimeSpan.FromDays(1));
        bootstrap.BootstrapClientKeyPem.Should().Contain("PRIVATE KEY");
        using var rsa = RSA.Create();
        rsa.ImportFromPem(bootstrap.BootstrapClientKeyPem);
        rsa.KeySize.Should().Be(2048);
    }

    [Fact]
    public void GenerateBootstrap_ClientCert_ValidatesAgainstBootstrapCa_NotInstallCa()
    {
        var bootstrap = TlsGenerator.GenerateBootstrap();
        var ca = ReadCert(bootstrap.BootstrapCaCertPem);
        var client = ReadCert(bootstrap.BootstrapClientCertPem);

        Validates(ca, client).Should().BeTrue("клиентский серт подписан временным CA");
        Validates(ReadCert(TlsGenerator.Generate().CaPem), client)
            .Should().BeFalse("временный серт не валидируется install CA контура");
    }

    [Fact]
    public void GenerateBootstrap_IsFreshEveryCall()
    {
        var first = TlsGenerator.GenerateBootstrap();
        var second = TlsGenerator.GenerateBootstrap();

        ReadCert(first.BootstrapCaCertPem).SerialNumber
            .Should().NotBe(ReadCert(second.BootstrapCaCertPem).SerialNumber);
        ReadCert(first.BootstrapClientCertPem).SerialNumber
            .Should().NotBe(ReadCert(second.BootstrapClientCertPem).SerialNumber);
    }

    [Fact]
    public void WithInternalClient_IssuesCanonicalEtcdNodeClientCert_SignedByInstallCa()
    {
        var runtime = TlsGenerator.WithInternalClient(TlsGenerator.Generate());
        var cert = ReadCert(runtime.InternalClientCertPem!);

        cert.Subject.Should().Be("CN=etcdnode");
        cert.Extensions.OfType<X509BasicConstraintsExtension>().Single()
            .CertificateAuthority.Should().BeFalse();
        cert.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages
            .Should().HaveFlag(X509KeyUsageFlags.DigitalSignature)
            .And.HaveFlag(X509KeyUsageFlags.KeyEncipherment);
        cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
            .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
            .Should().Contain("1.3.6.1.5.5.7.3.2");
        cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Should().BeEmpty();
        (cert.NotAfter - cert.NotBefore).Should().BeGreaterThan(TimeSpan.FromDays(3649));
        runtime.InternalClientKeyPem.Should().Contain("PRIVATE KEY");
        using var rsa = RSA.Create();
        rsa.ImportFromPem(runtime.InternalClientKeyPem!);
        rsa.KeySize.Should().Be(2048);
        Validates(ReadCert(runtime.CaPem), cert).Should().BeTrue("клиент подписан install CA контура");
    }

    [Fact]
    public void WithInternalClient_Cert_ValidatesAgainstInstallCa_NotBootstrapCa()
    {
        var runtime = TlsGenerator.WithInternalClient(TlsGenerator.Generate());
        var client = ReadCert(runtime.InternalClientCertPem!);
        var bootstrap = TlsGenerator.GenerateBootstrap();

        Validates(ReadCert(runtime.CaPem), client).Should().BeTrue();
        Validates(ReadCert(bootstrap.BootstrapCaCertPem), client)
            .Should().BeFalse("временный CA не подписывает внутренний клиент seed");
    }

    [Fact]
    public void WithInternalClient_IsFreshEachCall_PreservesPackage_AndIsAbsentFromZip()
    {
        var first = TlsGenerator.WithInternalClient(TlsGenerator.Generate());
        var second = TlsGenerator.WithInternalClient(first);

        ReadCert(first.InternalClientCertPem!).SerialNumber
            .Should().NotBe(ReadCert(second.InternalClientCertPem!).SerialNumber);
        second.InternalClientKeyPem.Should().NotBe(first.InternalClientKeyPem);
        second.CaPem.Should().Be(first.CaPem);
        second.ServerCertPem.Should().Be(first.ServerCertPem);
        second.ClientCertPem.Should().Be(first.ClientCertPem);
        second.PanelCertPem.Should().Be(first.PanelCertPem);
        using var archive = new ZipArchive(
            new MemoryStream(StartupZipCodec.Export(new StartupParameters(), second)), ZipArchiveMode.Read);
        archive.Entries.Select(e => e.FullName).Should().Equal(
            "settings.json", "tls/ca.pem", "tls/ca.key", "tls/server.crt", "tls/server.key",
            "tls/client.crt", "tls/client.key");
    }

    [Fact]
    public void WithInternalClient_WithoutCaKey_Throws()
    {
        var noKey = TlsGenerator.Generate() with { CaKeyPem = null };
        var act = () => TlsGenerator.WithInternalClient(noKey);

        act.Should().Throw<ApplicationException>()
            .WithMessage("*CA key*");
    }

    private static bool Validates(X509Certificate2 ca, X509Certificate2 leaf)
    {
        using var chain = new X509Chain
        {
            ChainPolicy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = X509RevocationMode.NoCheck,
                CustomTrustStore = { ca },
            },
        };
        return chain.Build(leaf);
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
