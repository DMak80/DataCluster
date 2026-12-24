using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelSettingsParserTests
{
    [Fact]
    public void Parses_PanelTls_And_Auth()
    {
        var (panelPem, panelKey) = TestPki.SelfSigned("panel");
        var hash = PasswordHasher.Compute("pw", "net");

        var (snapshot, errors) = PanelSettingsParser.Parse(
            new Kv("/settings/docker/network", "net", 1),
            new Kv("/settings/adminpanel/auth/passwordHash", hash, 2),
            new Kv("/settings/adminpanel/tls/cert", panelPem, 3),
            new Kv("/settings/adminpanel/tls/key", panelKey, 4));

        errors.Should().BeEmpty();
        snapshot.Network.Should().Be("net");
        snapshot.PasswordHashValid.Should().BeTrue();
        snapshot.PanelCertPem.Should().Be(panelPem);
        snapshot.PanelKeyPem.Should().Be(panelKey);
    }

    [Fact]
    public void InvalidHash_FlagsFalse_OtherKeysKept()
    {
        var (panelPem, panelKey) = TestPki.SelfSigned("panel");

        var (snapshot, errors) = PanelSettingsParser.Parse(
            new Kv("/settings/docker/network", "net", 1),
            new Kv("/settings/adminpanel/auth/passwordHash", "$sha256$bad", 2),
            new Kv("/settings/adminpanel/tls/cert", panelPem, 3),
            new Kv("/settings/adminpanel/tls/key", panelKey, 4));

        snapshot.NetworkValid.Should().BeTrue();
        snapshot.PasswordHashValid.Should().BeFalse();
        snapshot.PanelCertPem.Should().Be(panelPem);
        snapshot.PanelKeyPem.Should().Be(panelKey);
        errors.Should().BeEmpty();
    }

    [Fact]
    public void MissingNetworkAndHash_FailClosedFlags()
    {
        var (snapshot, errors) = PanelSettingsParser.Parse(null, null, null, null);

        errors.Should().BeEmpty();
        snapshot.NetworkValid.Should().BeFalse();
        snapshot.PasswordHashValid.Should().BeFalse();
    }
}
