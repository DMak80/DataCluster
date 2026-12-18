using System.Text;

// ZIP roundtrip: настройки + 5 файлов сертов; без сертов — Generate; битый ZIP —
// fail-fast (arch/startup-panel/04-tls-zip.md §2).
public class StartupZipCodecTests
{
    // PEM-подобные строки: cert-файлы валидируются на «BEGIN CERTIFICATE».
    private static readonly TlsPackage Tls = new(
        "-----BEGIN CERTIFICATE-----\nCA\n-----END CERTIFICATE-----",
        "-----BEGIN CERTIFICATE-----\nSCRT\n-----END CERTIFICATE-----",
        "SKEY",
        "-----BEGIN CERTIFICATE-----\nCCRT\n-----END CERTIFICATE-----",
        "CKEY");

    [Fact]
    public void ExportImport_Roundtrip_KeepsSettingsAndCerts()
    {
        // tlsMode в settings.json игнорируется: наличие tls/ делает режим Import.
        var parameters = new StartupParameters { Network = "dc-net", NodeCount = 5, TlsMode = StartupTlsMode.Generate };
        var archive = StartupZipCodec.Export(parameters, Tls);

        var (imported, tls) = StartupZipCodec.Import(new MemoryStream(archive));

        imported.Network.Should().Be("dc-net");
        imported.NodeCount.Should().Be(5);
        imported.TlsMode.Should().Be(StartupTlsMode.Import);
        tls.Should().NotBeNull();
        tls!.CaPem.Should().Contain("CA\n-----");
        tls.ServerCertPem.Should().Contain("SCRT");
        tls.ServerKeyPem.Should().Be("SKEY");
        tls.ClientCertPem.Should().Contain("CCRT");
        tls.ClientKeyPem.Should().Be("CKEY");
    }

    [Fact]
    public void Import_WithoutTlsDirectory_IsValidationError()
    {
        // Экспорт без готового TLS (архив только с настройками) — импорт
        // НЕ применяется: молчаливая генерация затёрла бы серты установки.
        var archive = StartupZipCodec.Export(new StartupParameters(), null);
        var act = () => StartupZipCodec.Import(new MemoryStream(archive));
        act.Should().Throw<ApplicationException>().WithMessage("*tls/*");
    }

    [Fact]
    public void Import_BrokenZip_FailsFast()
    {
        var act = () => StartupZipCodec.Import(new MemoryStream([0x50, 0x4b, 0x03, 0x04, 0x00]));
        act.Should().Throw<ApplicationException>();
    }

    [Fact]
    public void Import_WithoutSettings_FailsFast()
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("other.txt");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write("nothing");
        }

        var act = () => StartupZipCodec.Import(new MemoryStream(stream.ToArray()));
        act.Should().Throw<ApplicationException>().WithMessage("*settings.json*");
    }

    [Fact]
    public void Import_InvalidSettings_FailsFast()
    {
        var archive = StartupZipCodec.Export(new StartupParameters { NodeCount = 9 }, null);
        var act = () => StartupZipCodec.Import(new MemoryStream(archive));
        act.Should().Throw<ApplicationException>().WithMessage("*невалидны*");
    }
}
