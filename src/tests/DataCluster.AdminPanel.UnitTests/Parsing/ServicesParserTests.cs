using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Parsing;

namespace DataCluster.AdminPanel.UnitTests;

public class ServicesParserTests
{
    [Fact]
    public void KeepsOnlyApiClientTrue()
    {
        var parsed = ServicesParser.Parse(
        [
            new PanelKey("/settings/services/adminpanel/api-client", "true", 1),
            new PanelKey("/settings/services/other/api-client", "false", 2),
            new PanelKey("/settings/services/other/image", "x", 3),
            new PanelKey("/settings/services/bad/api-client", "maybe", 4),
        ]);

        parsed.ApiClientServices.Should().Equal("adminpanel");
        parsed.Errors.Should().ContainSingle(e => e.Key == "/settings/services/bad/api-client");
    }
}
