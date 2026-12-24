using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Parsing;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdDomainParserTests
{
    [Fact]
    public void Parses_Config_And_ManagedNodes()
    {
        var config = new PanelKey("/etcd/config", """{"nodes":3,"created_unix":1759330000}""", 1);
        var nodes = new[]
        {
            new PanelKey("/etcd/nodes/1/state", "RUNNING", 1),
            new PanelKey("/etcd/nodes/1/placed_on", "local", 1),
            new PanelKey("/etcd/nodes/2/state", "PROVISIONING", 1),
        };

        var (domain, errors) = EtcdDomainParser.Parse(config, nodes);

        errors.Should().BeEmpty();
        domain!.DeclaredNodes.Should().Be(3);
        domain.CreatedUnix.Should().Be(1759330000);
        domain.Nodes.Should().HaveCount(2);
        domain.Nodes[0].Should().Be(new ManagedNodeView(1, "RUNNING", "local"));
        domain.Nodes[1].State.Should().Be("PROVISIONING");
    }

    [Fact]
    public void MissingConfig_OnlyNodes()
    {
        var (domain, errors) = EtcdDomainParser.Parse(null,
            [new PanelKey("/etcd/nodes/1/state", "RUNNING", 1)]);

        errors.Should().BeEmpty();
        domain!.DeclaredNodes.Should().BeNull();
        domain.Nodes.Should().ContainSingle(n => n.K == 1 && n.State == "RUNNING");
    }

    [Fact]
    public void BrokenConfig_IsParseError_AndNodesSurvive()
    {
        var (domain, errors) = EtcdDomainParser.Parse(
            new PanelKey("/etcd/config", "not-json", 1),
            [new PanelKey("/etcd/nodes/1/state", "RUNNING", 1)]);

        domain!.DeclaredNodes.Should().BeNull();
        domain.Nodes.Should().ContainSingle();
        errors.Should().ContainSingle(e => e.Key == "/etcd/config");
    }

    [Fact]
    public void UnknownLeafAndBadNumber_AreIgnored()
    {
        var (domain, errors) = EtcdDomainParser.Parse(null,
        [
            new PanelKey("/etcd/nodes/abc/state", "RUNNING", 1),
            new PanelKey("/etcd/nodes/1/usage", "5", 1),
        ]);

        errors.Should().BeEmpty();
        domain!.Nodes.Should().BeEmpty();
    }
}
