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
    public void ExportImport_Roundtrip_KeepsDockerConnectionSettings()
    {
        // docker-подключение (endpoint/TLS/SSH — arch/startup-panel/02-api.md §2.1)
        // переносится ZIP без потерь.
        var tcp = new StartupParameters
        {
            Network = "dc-net",
            Docker = new DockerSettings
            {
                ConnectionType = DockerConnectionType.Tcp,
                Endpoint = "tcp://192.168.0.5:2376",
                Tls = new DockerConnectionTls { CaPem = "CA", ClientCertPem = "CERT", ClientKeyPem = "KEY" },
            },
        };

        var (importedTcp, _) = StartupZipCodec.Import(
            new MemoryStream(StartupZipCodec.Export(tcp, Tls)));

        importedTcp.Docker.ConnectionType.Should().Be(DockerConnectionType.Tcp);
        importedTcp.Docker.Endpoint.Should().Be("tcp://192.168.0.5:2376");
        importedTcp.Docker.Tls!.CaPem.Should().Be("CA");
        importedTcp.Docker.Tls.ClientCertPem.Should().Be("CERT");
        importedTcp.Docker.Tls.ClientKeyPem.Should().Be("KEY");

        var ssh = new StartupParameters
        {
            Network = "dc-net",
            Docker = new DockerSettings
            {
                ConnectionType = DockerConnectionType.Ssh,
                Endpoint = "ssh://user@host:22",
                Ssh = new DockerConnectionSsh { KeyPem = "SKEY", FingerprintSha256 = "SHA256:abc" },
            },
        };

        var (importedSsh, _) = StartupZipCodec.Import(
            new MemoryStream(StartupZipCodec.Export(ssh, Tls)));

        importedSsh.Docker.ConnectionType.Should().Be(DockerConnectionType.Ssh);
        importedSsh.Docker.Endpoint.Should().Be("ssh://user@host:22");
        importedSsh.Docker.Ssh!.KeyPem.Should().Be("SKEY");
        importedSsh.Docker.Ssh.FingerprintSha256.Should().Be("SHA256:abc");
    }

    [Fact]
    public void Export_SettingsJson_IsCamelCase()
    {
        // Канон settings.json (arch/startup-panel/04-tls-zip.md §2) — camelCase.
        var parameters = new StartupParameters
        {
            Network = "dc-net",
            Docker = new DockerSettings
            {
                ConnectionType = DockerConnectionType.Ssh,
                Endpoint = "ssh://user@host",
                Ssh = new DockerConnectionSsh { KeyPem = "KEY" },
            },
        };

        var archive = StartupZipCodec.Export(parameters, Tls);
        var settings = ReadSettingsJson(archive);

        settings.Should().Contain("\"network\":\"dc-net\"");
        settings.Should().Contain("\"nodeCount\":3");
        settings.Should().Contain("\"tlsMode\"");
        settings.Should().Contain("\"docker\":{\"connectionType\":\"Ssh\",\"endpoint\":\"ssh://user@host\"");
        settings.Should().NotContain("Network").And.NotContain("ConnectionType");
    }

    [Fact]
    public void Import_PascalCaseArchive_KeepsValues()
    {
        // Регистронезависимый импорт: архив прежних выгрузок (PascalCase) не
        // должен молча превращаться в дефолты (arch/startup-panel/04-tls-zip.md §2).
        const string pascalCaseSettings = "{\"Network\":\"legacy-net\",\"NodeCount\":5,"
            + "\"TlsMode\":\"Generate\",\"Docker\":{\"ConnectionType\":\"Tcp\","
            + "\"Endpoint\":\"tcp://192.168.0.5:2376\"}}";
        var archive = BuildZipWithSettings(pascalCaseSettings);

        var (imported, _) = StartupZipCodec.Import(new MemoryStream(archive));

        imported.Network.Should().Be("legacy-net");
        imported.NodeCount.Should().Be(5);
        imported.Docker.ConnectionType.Should().Be(DockerConnectionType.Tcp);
        imported.Docker.Endpoint.Should().Be("tcp://192.168.0.5:2376");
    }

    private static string ReadSettingsJson(byte[] archive)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(archive));
        using var reader = new StreamReader(zip.GetEntry("settings.json")!.Open());
        return reader.ReadToEnd();
    }

    private static byte[] BuildZipWithSettings(string settingsJson)
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("settings.json");
            using (var writer = new StreamWriter(entry.Open(), Encoding.UTF8))
                writer.Write(settingsJson);
            foreach (var (path, content) in new[]
                     {
                         ("tls/ca.pem", Tls.CaPem), ("tls/server.crt", Tls.ServerCertPem),
                         ("tls/server.key", Tls.ServerKeyPem), ("tls/client.crt", Tls.ClientCertPem),
                         ("tls/client.key", Tls.ClientKeyPem),
                     })
            {
                var tlsEntry = zip.CreateEntry(path);
                using var tlsWriter = new StreamWriter(tlsEntry.Open(), Encoding.UTF8);
                tlsWriter.Write(content);
            }
        }

        return stream.ToArray();
    }

    [Fact]
    public void Import_InvalidDockerSettings_FailsFast()
    {
        var parameters = new StartupParameters
        {
            Docker = new DockerSettings { Endpoint = "ftp://host" },
        };
        var archive = StartupZipCodec.Export(parameters, Tls);
        var act = () => StartupZipCodec.Import(new MemoryStream(archive));
        act.Should().Throw<ApplicationException>().WithMessage("*невалидны*");
    }

    [Fact]
    public void Import_InvalidSettings_FailsFast()
    {
        var archive = StartupZipCodec.Export(new StartupParameters { NodeCount = 9 }, null);
        var act = () => StartupZipCodec.Import(new MemoryStream(archive));
        act.Should().Throw<ApplicationException>().WithMessage("*невалидны*");
    }
}
