using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Core;

// Классификация member list контура (EtcdContourMembers): managed — peer-URL
// http://etcd-node-<i>-<n>:2380 при <i> == эффективный installation ID и наличии
// <name> в текущем реестре /etcd/nodes/used/ (откуда CreatedRevision).
// Прочее — external; EtcdMember собираем прямо в тесте.
public class EtcdContourMembersTests
{
    private const ushort Install = 0x00a3;
    private const string N1 = "7f3c9a21b4e60d58";
    private const string N2 = "8f3c9a21b4e60d58";
    private const string N5 = "0000000000000005";

    private static EtcdMember Member(params string[] peerUrls) =>
        new(Id: 1, Name: null, PeerUrls: peerUrls, ClientUrls: [], IsLearner: false);

    private static EtcdMember Member(bool isLearner, params string[] peerUrls) =>
        new(Id: 1, Name: null, PeerUrls: peerUrls, ClientUrls: [], IsLearner: isLearner);

    private static EtcdNodesParser.UsedName Used(string n, ulong revision = 10)
        => new($"etcd-node-{Install:x4}-{n}", n, revision);

    [Fact]
    public void Managed_PeerUrlWithPattern_ParsesNodeId()
    {
        // Arrange — член с валидным peer-URL и записью в used
        var m = Member($"http://etcd-node-{Install:x4}-{N1}:2380");

        // Act
        var (managed, external) = EtcdContourMembers.Build([m], [Used(N1)], Install);

        // Assert — распознан managed с NodeId=<n>, исходный член сохранён, external пуст
        managed.Should().ContainSingle().Which.NodeId.Should().Be(N1);
        managed.Single().Member.Should().Be(m);
        external.Should().BeEmpty();
    }

    [Fact]
    public void PeerUrlWithoutPattern_IsExternal()
    {
        // Arrange — член без паттерна в peer-URL
        var m = Member("http://seed:2380");

        // Act
        var (managed, external) = EtcdContourMembers.Build([m], [Used(N1)], Install);

        // Assert — уходит в external
        managed.Should().BeEmpty();
        external.Should().ContainSingle().Which.Should().Be(m);
    }

    [Fact]
    public void ForeignInstallationOrBadNodeId_PeerUrl_IsExternal()
    {
        // Arrange — чужой installation ID и не-16-hex node ID
        var foreignInstall = Member("http://etcd-node-00a4-7f3c9a21b4e60d58:2380");
        var brokenNode = Member("http://etcd-node-00a3-abc:2380");

        // Act
        var (managed, external) = EtcdContourMembers.Build(
            [foreignInstall, brokenNode], [Used(N1)], Install);

        // Assert — оба внешние
        managed.Should().BeEmpty();
        external.Should().Equal(foreignInstall, brokenNode);
    }

    [Fact]
    public void MultiplePeerUrls_DecisionOnFirstMatchingUrl()
    {
        // Arrange — первый URL без паттерна, второй валидный → managed
        var validAfterSeed = Member(false, "http://seed:2380", $"http://etcd-node-{Install:x4}-{N5}:2380");
        // Arrange — первый URL с чужим <i> пропускается, второй валидный → managed
        var brokenFirst = Member(false, "http://etcd-node-00a4-7f3c9a21b4e60d58:2380",
            $"http://etcd-node-{Install:x4}-{N5}:2380");

        // Act
        var (managedOk, externalOk) = EtcdContourMembers.Build([validAfterSeed], [Used(N5)], Install);
        var (managedBad, externalBad) = EtcdContourMembers.Build([brokenFirst], [Used(N5)], Install);

        // Assert
        managedOk.Should().ContainSingle().Which.NodeId.Should().Be(N5);
        externalOk.Should().BeEmpty();
        managedBad.Should().ContainSingle().Which.NodeId.Should().Be(N5);
        externalBad.Should().BeEmpty();
    }

    [Fact]
    public void IsLearner_PassesThroughBuild()
    {
        // Arrange — managed- и external-члены с IsLearner=true
        var managedLearner = Member(true, $"http://etcd-node-{Install:x4}-{N2}:2380");
        var externalLearner = Member(true, "http://seed:2380");

        // Act
        var (managed, external) = EtcdContourMembers.Build(
            [managedLearner, externalLearner], [Used(N2)], Install);

        // Assert — флаг IsLearner доезжает сквозь разбор без изменений
        managed.Should().ContainSingle().Which.Member.IsLearner.Should().BeTrue();
        external.Should().ContainSingle().Which.IsLearner.Should().BeTrue();
    }

    [Fact]
    public void Build_UsesUsedRevisionAndCurrentInstallation()
    {
        // Arrange — used с двумя ревизиями + member без записи в used
        var older = Member($"http://etcd-node-{Install:x4}-{N1}:2380");
        var newer = Member($"http://etcd-node-{Install:x4}-{N2}:2380");
        var notUsed = Member($"http://etcd-node-{Install:x4}-ffffffffffffffff:2380");
        var foreign = Member("http://etcd-node-00a4-7f3c9a21b4e60d58:2380");

        // Act
        var (managed, external) = EtcdContourMembers.Build(
            [newer, older, notUsed, foreign],
            [Used(N1, 10), Used(N2, 20)], Install);

        // Assert — CreatedRevision берётся из Kv.ModRevision записи used;
        // каноническое имя из peer-URL (Member.Name может быть пустым)
        managed.Should().HaveCount(2);
        managed[0].Should().Be(new ManagedMember(
            $"etcd-node-{Install:x4}-{N2}", N2, 20, newer));
        managed[1].Should().Be(new ManagedMember(
            $"etcd-node-{Install:x4}-{N1}", N1, 10, older));
        external.Should().Equal(notUsed, foreign);

        // При смене installation ID все члены текущей установки уходят в external
        var (otherManaged, otherExternal) = EtcdContourMembers.Build(
            [older], [Used(N1, 10)], 0x00a4);
        otherManaged.Should().BeEmpty();
        otherExternal.Should().ContainSingle().Which.Should().Be(older);
    }
}
