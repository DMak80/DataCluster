using System.Globalization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Core;

// Контракт имени managed-узла etcd-node-<i>-<n> (ровно три части, без k;
// arch/etcdnode/04-placement.md §2.1).
public class EtcdNodeNameTests
{
    private const ushort Install = 0x00a3;
    private const ulong Node = 0x7f3c9a21b4e60d58UL;
    private const string Name = "etcd-node-00a3-7f3c9a21b4e60d58";

    [Fact]
    public void Format_UsesFourHexInstallAndSixteenHexNode_NoK()
    {
        // Act
        var formatted = EtcdNodeName.Format(Install, Node);

        // Assert — ведущие нули <i> сохранены, <n> — 16 строчных hex
        formatted.Should().Be(Name);
        EtcdNodeName.TryParse(formatted, out var parts).Should().BeTrue();
        parts.InstallationId.Should().Be(Install);
        parts.NodeId.Should().Be(Node);
        parts.Name.Should().Be(Name);
        EtcdNodeName.TryParse("etcd-node-3", out _).Should().BeFalse();
        EtcdNodeName.TryParse("etcd-node-00a3-1-7f3c9a21b4e60d58", out _).Should().BeFalse();
    }

    [Fact]
    public void TryParsePeerUrl_ExtractsParts()
    {
        EtcdNodeName.TryParsePeerUrl($"http://{Name}:2380", out var parts).Should().BeTrue();
        parts.InstallationId.Should().Be(Install);
        parts.NodeId.Should().Be(Node);
        parts.Name.Should().Be(Name);
    }

    [Fact]
    public void TryParsePeerUrl_RejectsLegacyAndForeignInstall()
    {
        EtcdNodeName.TryParsePeerUrl("http://etcd-node-3:2380", out _).Should().BeFalse();
        // Чужой <i> отклоняется на уровне EtcdContourMembers.Build (сверка с
        // эффективным installation ID), а не синтаксическим парсером peer-URL.
        EtcdNodeName.TryParsePeerUrl("http://etcd-node-00a4-7f3c9a21b4e60d58:2380", out var foreign).Should().BeTrue();
        foreign.InstallationId.Should().Be(0x00a4);
        EtcdContourMembers.Build(
            [new EtcdMember(1, null, ["http://etcd-node-00a4-7f3c9a21b4e60d58:2380"], [], false)],
            [new EtcdNodesParser.UsedName(foreign.Name,
                foreign.NodeId.ToString("x16", CultureInfo.InvariantCulture), 10)],
            Install).Managed.Should().BeEmpty();
        EtcdNodeName.TryParsePeerUrl($"https://{Name}:2380", out _).Should().BeFalse();
        EtcdNodeName.TryParsePeerUrl($"http://{Name}:2379", out _).Should().BeFalse();
    }

    [Fact]
    public void Generate_AvoidsOccupiedNames()
    {
        // Arrange — занятые имена, которые генерация обязана отклонить
        var occupied = new HashSet<string>(StringComparer.Ordinal);
        for (ulong i = 0; i < 32; i++)
            occupied.Add(EtcdNodeName.Format(Install, i));
        occupied.Add(EtcdNodeName.Format(Install, 0));

        // Act
        var generated = EtcdNodeName.Generate(Install, occupied);

        // Assert — валидный формат, тот же installation ID, не из занятых
        EtcdNodeName.TryParse(generated, out var parts).Should().BeTrue();
        parts.InstallationId.Should().Be(Install);
        parts.Name.Should().Be(generated);
        occupied.Should().NotContain(generated);
        generated.Should().StartWith($"etcd-node-{Install.ToString("x4", CultureInfo.InvariantCulture)}-");
    }
}
