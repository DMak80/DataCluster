using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelSettingsParserTests
{
    [Fact]
    public void Parses_OwnClientCert_And_PanelTls()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var (panelPem, panelKey) = TestPki.SelfSigned("panel");
        var hash = PasswordHasher.Compute("pw", "net");
        var ownJson = SnapshotRefresherTests.CertJson(clientPem, clientKey, null);

        var (snapshot, errors) = PanelSettingsParser.Parse(
            new Kv("/settings/docker/network", "net", 1),
            new Kv("/settings/adminpanel/auth/passwordHash", hash, 2),
            new Kv("/settings/adminpanel/tls/cert", panelPem, 3),
            new Kv("/settings/adminpanel/tls/key", panelKey, 4),
            new Kv("/workers/api_tls/clients/adminpanel", ownJson, 5));

        errors.Should().BeEmpty();
        snapshot.Network.Should().Be("net");
        snapshot.PasswordHashValid.Should().BeTrue();
        snapshot.PanelCertPem.Should().Be(panelPem);
        snapshot.PanelKeyPem.Should().Be(panelKey);
        snapshot.OwnClientMaterialValid.Should().BeTrue();
        snapshot.OwnClientUpdatedUnix.Should().Be(1757000000);
    }

    [Fact]
    public void BrokenOwnJson_ParseError_OtherKeysKept()
    {
        var (snapshot, errors) = PanelSettingsParser.Parse(
            new Kv("/settings/docker/network", "net", 1),
            new Kv("/settings/adminpanel/auth/passwordHash", "$sha256$bad", 2),
            null, null,
            new Kv("/workers/api_tls/clients/adminpanel", "{not-json", 3));

        snapshot.Network.Should().Be("net");
        snapshot.NetworkValid.Should().BeTrue();
        snapshot.PasswordHashValid.Should().BeFalse();
        snapshot.OwnClientMaterialValid.Should().BeFalse();
        errors.Should().ContainSingle(e => e.Key == "/workers/api_tls/clients/adminpanel");
    }

    [Fact]
    public void MissingNetworkAndHash_FailClosedFlags()
    {
        var (snapshot, errors) = PanelSettingsParser.Parse(null, null, null, null, null);

        errors.Should().BeEmpty();
        snapshot.NetworkValid.Should().BeFalse();
        snapshot.PasswordHashValid.Should().BeFalse();
    }
}
