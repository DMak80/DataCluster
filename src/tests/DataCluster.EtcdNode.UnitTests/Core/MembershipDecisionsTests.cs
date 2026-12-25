using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Core;

// Критерий выбора кандидата без k: минимальный CreatedRevision = ModRevision
// записи /etcd/nodes/used/<name> (arch/etcdnode/processes/a-membership.md A4/A5).
public class MembershipDecisionsTests
{
    private const string Install = "00a3";

    private static ManagedMember Managed(int k, ulong revision, ulong id = 0)
        => new(
            $"etcd-node-{Install}-{k:x16}",
            k.ToString("x16"),
            revision,
            new EtcdMember(id == 0 ? (ulong)(100 + k) : id, null, [], [], false));

    [Fact]
    public void PickRemoveCandidate_ChoosesOldestCreatedRevision_AmongNonLeaders()
    {
        // Arrange — два не-лидера с ревизиями 10 и 20
        var older = Managed(1, 10);
        var newer = Managed(2, 20);
        var leader = Managed(3, 1, 999);

        // Act
        var chosen = MembershipDecisions.PickRemoveCandidate([newer, leader, older], leader.Member.Id);

        // Assert — выбран самый старый по CreatedRevision
        chosen.Should().Be(older);
    }

    [Fact]
    public void PickRemoveCandidate_LeaderExcluded_ChoosesOldestRemaining()
    {
        // Arrange — лидер имеет минимальную ревизию, но исключён из кандидатов
        var leader = Managed(1, 1, 999);
        var older = Managed(2, 10);
        var newer = Managed(3, 20);

        // Act
        var chosen = MembershipDecisions.PickRemoveCandidate([leader, newer, older], leader.Member.Id);

        // Assert
        chosen.Should().Be(older);
    }

    [Fact]
    public void DetectDeadReplacement_ChoosesOldestCreatedRevision_AmongDeadFacts()
    {
        // Arrange — два остановленных не-лидера с ревизиями 10 и 20
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var older = Managed(1, 10);
        var newer = Managed(2, 20);
        var leader = Managed(3, 1, 999);
        var facts = new[]
        {
            new ManagedDeadFact(newer, now - 100, false, ContainerNotRunning: true, DockerInspectionSucceeded: true),
            new ManagedDeadFact(older, now - 100, false, ContainerNotRunning: true, DockerInspectionSucceeded: true),
        };

        // Act
        var chosen = MembershipDecisions.DetectDeadReplacement(facts, 30, leader.Member.Id, now);

        // Assert
        chosen.Should().Be(older);
    }
}
