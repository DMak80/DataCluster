using DataCluster.AdminPanel.Etcd.Parsing;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.UnitTests;

public class ServicesParserTests
{
    [Fact]
    public void KeepsOnlyApiClientTrue()
    {
        var parsed = ServicesParser.Parse(
        [
            new Kv("/settings/services/adminpanel/api-client", "true", 1),
            new Kv("/settings/services/other/api-client", "false", 2),
            new Kv("/settings/services/other/image", "x", 3),
            new Kv("/settings/services/bad/api-client", "maybe", 4),
        ]);

        parsed.ApiClientServices.Should().Equal("adminpanel");
        parsed.Errors.Should().ContainSingle(e => e.Key == "/settings/services/bad/api-client");
    }
}
