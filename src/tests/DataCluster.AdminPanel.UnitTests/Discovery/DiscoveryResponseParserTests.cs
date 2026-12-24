using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Discovery;

namespace DataCluster.AdminPanel.UnitTests;

public class DiscoveryResponseParserTests
{
    [Fact]
    public void ParsesValidArray_PreservesOrder()
    {
        var body = """
            [
              {"url":"https://etcd-node-1:8080","instance":"node-1","since_unix":1700000001,"cert_thumbprint":"TP-1"},
              {"url":"https://etcd-node-2:8080","instance":"node-2","since_unix":1700000002,"cert_thumbprint":"TP-2"}
            ]
            """;

        var result = DiscoveryResponseParser.Parse(body);

        result.Should().NotBeNull();
        result!.Skipped.Should().Be(0);
        result.Endpoints.Should().Equal(
            new WorkerEndpoint("node-1", "https://etcd-node-1:8080", 1700000001, "TP-1"),
            new WorkerEndpoint("node-2", "https://etcd-node-2:8080", 1700000002, "TP-2"));
    }

    [Fact]
    public void OptionalFields_Defaulted()
    {
        var body = """[{"url":"https://etcd-node-1:8080","instance":"node-1"}]""";

        var result = DiscoveryResponseParser.Parse(body);

        result.Should().NotBeNull();
        result!.Skipped.Should().Be(0);
        var endpoint = result.Endpoints.Should().ContainSingle().Subject;
        endpoint.SinceUnix.Should().Be(0);
        endpoint.CertThumbprint.Should().BeNull();
        endpoint.Should().Be(new WorkerEndpoint("node-1", "https://etcd-node-1:8080", 0));
    }

    [Fact]
    public void InvalidElements_Skipped()
    {
        var body = """
            [
              {"url":"/relative","instance":"rel"},
              {"url":"http://plain:8080","instance":"http"},
              {"url":"https:///nohost","instance":"nohost"},
              {"url":"https://no-instance:8080"},
              {"url":"https://empty-instance:8080","instance":""},
              {"url":"https://ws-instance:8080","instance":"   "},
              "text",
              42,
              {"url":"https://ok:8080","instance":"ok","since_unix":7,"extra":{"ignored":true}}
            ]
            """;

        var result = DiscoveryResponseParser.Parse(body);

        result.Should().NotBeNull();
        result!.Skipped.Should().Be(8);
        result.Endpoints.Should().Equal(new WorkerEndpoint("ok", "https://ok:8080", 7));
    }

    [Fact]
    public void NonArray_ReturnsNull()
    {
        string?[] bodies = ["{}", "\"text\"", "123", "null", "", "   "];

        foreach (var body in bodies)
            DiscoveryResponseParser.Parse(body).Should().BeNull(body);
    }

    [Fact]
    public void BrokenJson_ReturnsNull()
    {
        DiscoveryResponseParser.Parse("{not-json").Should().BeNull();
        DiscoveryResponseParser.Parse("not-json").Should().BeNull();
    }
}
