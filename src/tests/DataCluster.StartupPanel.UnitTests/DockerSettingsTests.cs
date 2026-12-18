// DockerSettings (arch/startup-panel/02-api.md §2.1): валидация подключения
// по способу (unix/tcp/ssh), маппинг TLS/SSH-секций в опции DockerEngineFactory,
// дефолт — локальный сокет.
public class DockerSettingsTests
{
    [Fact]
    public void Defaults_LocalSocketEndpoint_NoTlsSsh()
    {
        var settings = new DockerSettings();

        settings.ConnectionType.Should().Be(DockerConnectionType.Unix);
        settings.Endpoint.Should().Be(StartupDefaults.PlainHostEndpoint);
        settings.Tls.Should().BeNull();
        settings.Ssh.Should().BeNull();
        settings.Validate().Should().BeNull();
        settings.ToTlsOptions().Should().BeNull();
        settings.ToSshOptions().Should().BeNull();
    }

    [Fact]
    public void Validate_RejectsEmptyAndUnknownEndpoint()
    {
        new DockerSettings { Endpoint = "" }.Validate().Should().NotBeNull();
        new DockerSettings { Endpoint = "   " }.Validate().Should().NotBeNull();
        new DockerSettings { Endpoint = "ftp://host" }.Validate().Should().Contain("невалиден");
    }

    [Fact]
    public void Validate_EndpointSchemeMustMatchConnectionType()
    {
        new DockerSettings { ConnectionType = DockerConnectionType.Tcp, Endpoint = "tcp://192.168.0.5:2376" }
            .Validate().Should().BeNull();
        new DockerSettings { ConnectionType = DockerConnectionType.Tcp, Endpoint = "unix:///var/run/docker.sock" }
            .Validate().Should().Contain("не соответствует способу");
        new DockerSettings { ConnectionType = DockerConnectionType.Unix, Endpoint = "tcp://host:2376" }
            .Validate().Should().Contain("не соответствует способу");
        new DockerSettings { ConnectionType = DockerConnectionType.Ssh, Endpoint = "tcp://host:2376" }
            .Validate().Should().Contain("не соответствует способу");
    }

    [Fact]
    public void Validate_Unix_RejectsTlsAndSshSections()
    {
        new DockerSettings
        {
            Tls = new DockerConnectionTls { CaPem = "CA", ClientCertPem = "CERT", ClientKeyPem = "KEY" },
        }.Validate().Should().Contain("unix");
        new DockerSettings { Ssh = new DockerConnectionSsh { KeyPem = "KEY" } }
            .Validate().Should().Contain("unix");
    }

    [Fact]
    public void Validate_Tcp_TlsCompleteness_SshRejected()
    {
        new DockerSettings
        {
            ConnectionType = DockerConnectionType.Tcp,
            Endpoint = "tcp://host:2376",
            Tls = new DockerConnectionTls { CaPem = "CA" },
        }.Validate().Should().Contain("частично");
        new DockerSettings
        {
            ConnectionType = DockerConnectionType.Tcp,
            Endpoint = "tcp://host:2376",
            Tls = new DockerConnectionTls { CaPem = "CA", ClientCertPem = "CERT", ClientKeyPem = "KEY" },
        }.Validate().Should().BeNull();
        new DockerSettings
        {
            ConnectionType = DockerConnectionType.Tcp,
            Endpoint = "tcp://host:2376",
            Ssh = new DockerConnectionSsh { KeyPem = "KEY" },
        }.Validate().Should().Contain("ssh");
    }

    [Fact]
    public void Validate_Ssh_KeyRequired_TlsRejected()
    {
        new DockerSettings
        {
            ConnectionType = DockerConnectionType.Ssh,
            Endpoint = "ssh://host",
            Ssh = new DockerConnectionSsh(),
        }.Validate().Should().Contain("без ключа");
        new DockerSettings
        {
            ConnectionType = DockerConnectionType.Ssh,
            Endpoint = "ssh://host",
            Tls = new DockerConnectionTls { CaPem = "CA" },
        }.Validate().Should().Contain("tls");
        new DockerSettings
        {
            ConnectionType = DockerConnectionType.Ssh,
            Endpoint = "ssh://host",
            Ssh = new DockerConnectionSsh { KeyPem = "KEY", FingerprintSha256 = "  SHA256:abc  " },
        }.Validate().Should().BeNull();
    }

    [Fact]
    public void Mapping_TlsAndSsh_GoToFactoryOptions()
    {
        var settings = new DockerSettings
        {
            ConnectionType = DockerConnectionType.Tcp,
            Endpoint = "tcp://host:2376",
            Tls = new DockerConnectionTls { CaPem = "CA", ClientCertPem = "CERT", ClientKeyPem = "KEY" },
            Ssh = new DockerConnectionSsh { KeyPem = "KEY", FingerprintSha256 = " SHA256:abc " },
        };

        settings.ToTlsOptions()!.CaPem.Should().Be("CA");
        settings.ToTlsOptions()!.ClientCertPem.Should().Be("CERT");
        settings.ToTlsOptions()!.ClientKeyPem.Should().Be("KEY");
        settings.ToSshOptions()!.KeyPem.Should().Be("KEY");
        settings.ToSshOptions()!.FingerprintSha256.Should().Be("SHA256:abc");

        // Дефолтное подключение (без TLS/SSH) — фабрика создаётся без сети.
        new DockerSettings().CreateFactory().Should().NotBeNull();
    }

    [Fact]
    public void CreateFactory_PartialTls_FailsFast()
    {
        // Фабрика fail-fast на частичном TLS-материале (DockerEngineFactory).
        var settings = new DockerSettings
        {
            ConnectionType = DockerConnectionType.Tcp,
            Endpoint = "tcp://host:2376",
            Tls = new DockerConnectionTls { CaPem = "CA" },
        };
        var act = () => settings.CreateFactory();
        act.Should().Throw<ApplicationException>();
    }

    [Fact]
    public void ParametersValidate_IncludesDockerSection()
    {
        new StartupParameters
        {
            Docker = new DockerSettings { Endpoint = "ftp://host" },
        }.Validate().Should().Contain("endpoint");
        new StartupParameters
        {
            Docker = new DockerSettings { ConnectionType = DockerConnectionType.Tcp, Endpoint = "unix:///run/docker.sock" },
        }.Validate().Should().Contain("не соответствует способу");
    }
}
