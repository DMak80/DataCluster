using System.Text;

// ZIP roundtrip: settings.json + 6 файлов tls/*; без сертов — Generate; битый ZIP —
// fail-fast (arch/startup-panel/04-tls-zip.md §2).
public class StartupZipCodecTests
{
    // PEM-подобные строки: cert-файлы валидируются на «BEGIN CERTIFICATE».
    // Реальные PEM-материалы: импорт обязан полноценно парсить серты и ключи.
    private static readonly TlsPackage Tls = DataCluster.StartupPanel.Core.Tls.TlsGenerator.Generate();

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
        tls!.CaPem.Should().Contain("BEGIN CERTIFICATE");
        tls.CaKeyPem.Should().Contain("PRIVATE KEY");
        tls.ServerCertPem.Should().Contain("BEGIN CERTIFICATE");
        tls.ServerKeyPem.Should().Contain("PRIVATE KEY");
        tls.ClientCertPem.Should().Contain("BEGIN CERTIFICATE");
        tls.ClientKeyPem.Should().Contain("PRIVATE KEY");
    }

    [Fact]
    public void Export_SixTlsFiles_AndNoPanelCertificate()
    {
        var parameters = new StartupParameters { Password = "secret" };
        var tls = Tls with { PanelCertPem = "PANELCERT", PanelKeyPem = "PANELKEY" };
        var archive = StartupZipCodec.Export(parameters, tls);
        var names = EntryNames(archive);

        names.Should().BeEquivalentTo([
            "settings.json",
            "tls/ca.pem", "tls/ca.key", "tls/server.crt", "tls/server.key",
            "tls/client.crt", "tls/client.key",
        ]);
        names.Should().NotContain("tls/panel.crt");
        names.Should().NotContain("tls/panel.key");
        ReadSettingsJson(archive).Should().Contain("\"password\":\"secret\"");
    }

    [Fact]
    public void Roundtrip_KeepsPasswordAndCaKey()
    {
        var parameters = new StartupParameters { Network = "dc-net", Password = "secret" };
        var tls = Tls with { PanelCertPem = "PANELCERT", PanelKeyPem = "PANELKEY" };
        var (imported, importedTls) = StartupZipCodec.Import(new MemoryStream(StartupZipCodec.Export(parameters, tls)));

        imported.Password.Should().Be("secret");
        importedTls!.CaKeyPem.Should().Contain("PRIVATE KEY");
        importedTls.PanelCertPem.Should().BeNull();
        importedTls.PanelKeyPem.Should().BeNull();
    }

    [Fact]
    public void Export_SettingsJson_ContainsEtcdPassword()
    {
        var parameters = new StartupParameters { EtcdPassword = "etcd-secret" };
        ReadSettingsJson(StartupZipCodec.Export(parameters, Tls))
            .Should().Contain("\"etcdPassword\":\"etcd-secret\"");
    }

    [Fact]
    public void Roundtrip_KeepsEtcdPassword()
    {
        var parameters = new StartupParameters { Network = "dc-net", EtcdPassword = "etcd-secret" };
        var (imported, _) = StartupZipCodec.Import(
            new MemoryStream(StartupZipCodec.Export(parameters, Tls)));
        imported.EtcdPassword.Should().Be("etcd-secret");
    }

    [Fact]
    public void Import_ArchiveWithoutEtcdPassword_DefaultsToEmpty()
    {
        const string legacy = "{\"Network\":\"legacy-net\",\"NodeCount\":5,"
            + "\"TlsMode\":\"Generate\",\"Password\":\"secret\","
            + "\"Docker\":{\"ConnectionType\":\"Unix\",\"Endpoint\":\"unix:///var/run/docker.sock\"}}";
        var (imported, _) = StartupZipCodec.Import(new MemoryStream(BuildZipWithSettings(legacy)));
        imported.EtcdPassword.Should().BeEmpty();
    }

    [Fact]
    public void Import_WithoutCaKey_IsRejected()
    {
        var archive = StartupZipCodec.Export(new StartupParameters(), Tls);
        var withoutCaKey = RemoveEntry(archive, "tls/ca.key");
        var act = () => StartupZipCodec.Import(new MemoryStream(withoutCaKey));
        act.Should().Throw<ApplicationException>().WithMessage("*tls/ca.key*");
    }

    [Fact]
    public void Import_InvalidPrivateKey_IsRejected()
    {
        var archive = StartupZipCodec.Export(new StartupParameters(), Tls with { CaKeyPem = "not a key" });
        var act = () => StartupZipCodec.Import(new MemoryStream(archive));
        act.Should().Throw<ApplicationException>().WithMessage("*tls/ca.key*");
    }

    [Fact]
    public void Import_OldFiveFileArchive_IsRejected()
    {
        var archive = StartupZipCodec.Export(new StartupParameters(), Tls);
        var oldArchive = RemoveEntry(archive, "tls/ca.key");
        var act = () => StartupZipCodec.Import(new MemoryStream(oldArchive));
        act.Should().Throw<ApplicationException>().WithMessage("*tls/ca.key*");
    }

    [Fact]
    public void Import_CorruptCertificateWithPemHeader_IsRejected()
    {
        var archive = StartupZipCodec.Export(new StartupParameters(), Tls with
        {
            CaPem = "-----BEGIN CERTIFICATE-----\nnot-base64!!!\n-----END CERTIFICATE-----",
        });
        var act = () => StartupZipCodec.Import(new MemoryStream(archive));
        act.Should().Throw<ApplicationException>().WithMessage("*tls/ca.pem*");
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

    private static IReadOnlyList<string> EntryNames(byte[] archive)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(archive));
        return [.. zip.Entries.Select(e => e.FullName)];
    }

    private static byte[] RemoveEntry(byte[] archive, string entryName)
    {
        using var source = new MemoryStream(archive);
        using var target = new MemoryStream();
        using (var input = new System.IO.Compression.ZipArchive(source, System.IO.Compression.ZipArchiveMode.Read))
        using (var output = new System.IO.Compression.ZipArchive(target, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries.Where(e => e.FullName != entryName))
                using (var src = entry.Open())
                using (var dst = output.CreateEntry(entry.FullName).Open())
                    src.CopyTo(dst);
        }
        return target.ToArray();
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
                         ("tls/ca.pem", Tls.CaPem), ("tls/ca.key", Tls.CaKeyPem!),
                         ("tls/server.crt", Tls.ServerCertPem), ("tls/server.key", Tls.ServerKeyPem),
                         ("tls/client.crt", Tls.ClientCertPem), ("tls/client.key", Tls.ClientKeyPem),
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
