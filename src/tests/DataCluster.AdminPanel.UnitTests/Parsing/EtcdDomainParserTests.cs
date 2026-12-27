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
            new PanelKey("/etcd/nodes/7f3c9a21b4e60d58/state", "RUNNING", 1),
            new PanelKey("/etcd/nodes/7f3c9a21b4e60d58/placed_on", "local", 1),
            new PanelKey("/etcd/nodes/8f3c9a21b4e60d58/state", "PROVISIONING", 1),
        };

        var (domain, errors) = EtcdDomainParser.Parse(config, nodes);

        errors.Should().BeEmpty();
        domain!.DeclaredNodes.Should().Be(3);
        domain.CreatedUnix.Should().Be(1759330000);
        domain.Nodes.Should().HaveCount(2);
        domain.Nodes[0].Should().Be(new ManagedNodeView("7f3c9a21b4e60d58", "RUNNING", "local"));
        domain.Nodes[1].State.Should().Be("PROVISIONING");
    }

    [Fact]
    public void MissingConfig_OnlyNodes()
    {
        var (domain, errors) = EtcdDomainParser.Parse(null,
            [new PanelKey("/etcd/nodes/7f3c9a21b4e60d58/state", "RUNNING", 1)]);

        errors.Should().BeEmpty();
        domain!.DeclaredNodes.Should().BeNull();
        domain.Nodes.Should().ContainSingle(n => n.NodeId == "7f3c9a21b4e60d58" && n.State == "RUNNING");
    }

    [Fact]
    public void BrokenConfig_IsParseError_AndNodesSurvive()
    {
        var (domain, errors) = EtcdDomainParser.Parse(
            new PanelKey("/etcd/config", "not-json", 1),
            [new PanelKey("/etcd/nodes/7f3c9a21b4e60d58/state", "RUNNING", 1)]);

        domain!.DeclaredNodes.Should().BeNull();
        domain.Nodes.Should().ContainSingle();
        errors.Should().ContainSingle(e => e.Key == "/etcd/config");
    }

    [Fact]
    public void UnknownLeafBadNodeIdAndUsedRegistry_AreIgnored()
    {
        var (domain, errors) = EtcdDomainParser.Parse(null,
        [
            new PanelKey("/etcd/nodes/abc/state", "RUNNING", 1),
            new PanelKey("/etcd/nodes/7f3c9a21b4e60d58/usage", "5", 1),
            new PanelKey("/etcd/nodes/used/etcd-node-00a3-7f3c9a21b4e60d58", "", 5),
        ]);

        errors.Should().BeEmpty();
        domain!.Nodes.Should().BeEmpty();
        domain!.UsedNames.Should().Contain("etcd-node-00a3-7f3c9a21b4e60d58");
    }

    [Fact]
    public void Parses_UsedNames_AsManagedRegistry()
    {
        var (domain, errors) = EtcdDomainParser.Parse(null,
        [
            new PanelKey("/etcd/nodes/used/etcd-node-00a3-1", "", 1),
            new PanelKey("/etcd/nodes/used/etcd-node-00a3-2", "", 2),
        ]);

        errors.Should().BeEmpty();
        domain!.Nodes.Should().BeEmpty();
        domain.UsedNames.Should().BeEquivalentTo(["etcd-node-00a3-1", "etcd-node-00a3-2"]);
    }
}
