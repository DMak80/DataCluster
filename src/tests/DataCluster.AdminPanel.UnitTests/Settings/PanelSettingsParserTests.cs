using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Settings;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelSettingsParserTests
{
    [Fact]
    public void Parses_Network()
    {
        var (snapshot, errors) = PanelSettingsParser.Parse(
            new PanelKey("/settings/docker/network", "  \"net\"  ", 1));

        errors.Should().BeEmpty();
        snapshot.Network.Should().Be("net");
        snapshot.NetworkValid.Should().BeTrue();
    }

    [Fact]
    public void MissingOrBlankNetwork_FlagsInvalid()
    {
        var (missing, missingErrors) = PanelSettingsParser.Parse(null);
        missingErrors.Should().BeEmpty();
        missing.Network.Should().BeNull();
        missing.NetworkValid.Should().BeFalse();

        var (blank, blankErrors) = PanelSettingsParser.Parse(
            new PanelKey("/settings/docker/network", "  ", 1));
        blankErrors.Should().BeEmpty();
        blank.Network.Should().BeNull();
        blank.NetworkValid.Should().BeFalse();
    }
}
