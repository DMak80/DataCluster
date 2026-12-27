using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Точка входа ротации и непрерываемость начатой замены
// (arch/etcdnode/08-operability.md §1, processes/a-membership.md A2–A6,
// spec.md §4.2–§4.3, план этапа 2 Задача 3).
public class MembershipProcessRotationTests
{
    [Fact]
    public async Task TickAsync_DoesNotStartSecondStructuralOp_WhileRemovalTombstoneOrProvisioningPresent()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = NewThreeNodeGateway();
        // Tombstone REMOVING своего <n> — начатая замена ещё не доиграна;
        // при этом на другом живом узле есть ManagedDeadFact (A3-кандидат).
        gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(1))] =
            $"\"{ManagedNodeStates.Removing}\"";
        var membership = SingleActionRig.NewMembership(gateway);

        var result = await membership.TickAsync([DeadManagedFact(2)], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberRemoveCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task ReplaceNamedAsync_RemovesOnlyTargetWithTombstone_AndSetsLastStructuralOp()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = NewThreeNodeGateway();
        var driver = new SingleActionEtcdNodeDriver();
        var membership = SingleActionRig.NewMembership(gateway, driver);
        var targetName = SingleActionRig.Name(2);
        var targetNodeId = SingleActionRig.NodeId(2);
        var targetMemberId = 3UL;
        var certKey = EtcdDomainKeys.NodeServerCertKey(targetName);
        gateway.Store[certKey] = "unit-cert-material";

        var replaced = await membership.ReplaceNamedAsync(targetName, ct);

        replaced.IsSuccess.Should().BeTrue(replaced.Error?.Message);
        gateway.MemberRemoveCalls.Should().ContainSingle()
            .Which.Should().Be((SingleActionRig.LeaderUrl, targetMemberId));
        driver.Removed.Should().ContainSingle()
            .Which.Should().Be((targetName, true));
        gateway.Store[EtcdDomainKeys.StateKey(targetNodeId)].Should().Be($"\"{ManagedNodeStates.Removing}\"");
        gateway.Store[EtcdDomainKeys.UsedNameKey(targetName)].Should().Be(targetNodeId);
        gateway.Store[certKey].Should().Be("unit-cert-material");
        membership.LastStructuralOp.Should().Be("replace");
        var journal = gateway.Store[EtcdWorkJournal.Key];
        journal.Should().Contain("\"op\":\"membership\"");
        journal.Should().Contain("\"phase\":\"done\"");
        journal.Should().NotContain("unit-cert-material");
    }

    [Fact]
    public async Task ReplaceNamedAsync_RefusesLeaderOrMissingOrActiveReplacement()
    {
        var ct = TestContext.Current.CancellationToken;
        var targetName = SingleActionRig.Name(2);
        var targetNodeId = SingleActionRig.NodeId(2);

        // Лидер etcd — сам целевой managed-член: удалять лидера запрещено.
        var leaderGateway = NewThreeNodeGateway();
        leaderGateway.LeaderId = 3;
        var leaderMembership = SingleActionRig.NewMembership(leaderGateway);
        var leaderRefused = await leaderMembership.ReplaceNamedAsync(targetName, ct);
        leaderRefused.IsSuccess.Should().BeFalse();
        leaderGateway.MemberRemoveCalls.Should().BeEmpty();
        leaderMembership.LastStructuralOp.Should().BeNull();

        // Имени нет в актуальном реестре /etcd/nodes/used/.
        var missingGateway = NewThreeNodeGateway();
        var missingMembership = SingleActionRig.NewMembership(missingGateway);
        var missingRefused = await missingMembership.ReplaceNamedAsync(
            "etcd-node-00a3-ffffffffffffffff", ct);
        missingRefused.IsSuccess.Should().BeFalse();
        missingGateway.MemberRemoveCalls.Should().BeEmpty();
        missingMembership.LastStructuralOp.Should().BeNull();

        // Уже идёт замена (tombstone REMOVING / PROVISIONING) — вторую не начинаем.
        foreach (var inProgressState in new[] { ManagedNodeStates.Removing, ManagedNodeStates.Provisioning })
        {
            var activeGateway = NewThreeNodeGateway();
            activeGateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(1))] =
                $"\"{inProgressState}\"";
            var activeMembership = SingleActionRig.NewMembership(activeGateway);
            var active = await activeMembership.HasActiveReplacementAsync(ct);
            active.IsSuccess.Should().BeTrue(active.Error?.Message);
            active.Value.Should().BeTrue();

            var refused = await activeMembership.ReplaceNamedAsync(targetName, ct);
            refused.IsSuccess.Should().BeFalse();
            activeGateway.MemberRemoveCalls.Should().BeEmpty();
            activeMembership.LastStructuralOp.Should().BeNull();
        }

        // Узел не в RUNNING при отсутствии активной замены.
        foreach (var notRunningState in new[] { ManagedNodeStates.NotInitialized, ManagedNodeStates.Unreachable })
        {
            var stateGateway = NewThreeNodeGateway();
            stateGateway.Store[EtcdDomainKeys.StateKey(targetNodeId)] = $"\"{notRunningState}\"";
            var stateMembership = SingleActionRig.NewMembership(stateGateway);
            var active = await stateMembership.HasActiveReplacementAsync(ct);
            active.IsSuccess.Should().BeTrue(active.Error?.Message);
            active.Value.Should().BeFalse();

            var refused = await stateMembership.ReplaceNamedAsync(targetName, ct);
            refused.IsSuccess.Should().BeFalse();
            stateGateway.MemberRemoveCalls.Should().BeEmpty();
            stateMembership.LastStructuralOp.Should().BeNull();
        }

        // Запись used есть, но члена нет в свежем member list.
        var noMemberGateway = NewThreeNodeGateway();
        noMemberGateway.Members.RemoveAll(m => string.Equals(m.Name, targetName, StringComparison.Ordinal));
        var noMemberMembership = SingleActionRig.NewMembership(noMemberGateway);
        var noMemberRefused = await noMemberMembership.ReplaceNamedAsync(targetName, ct);
        noMemberRefused.IsSuccess.Should().BeFalse();
        noMemberGateway.MemberRemoveCalls.Should().BeEmpty();
        noMemberMembership.LastStructuralOp.Should().BeNull();

        // Чистая функция при отсутствии в прогрессе: false.
        var cleanGateway = NewThreeNodeGateway();
        var cleanRange = await cleanGateway.RangeAsync(
            SingleActionRig.Endpoint, EtcdDomainKeys.NodesPrefix, ct);
        cleanRange.IsSuccess.Should().BeTrue();
        MembershipDecisions.HasInProgressReplacement(
            EtcdNodesParser.Parse(cleanRange.Value),
            EtcdNodesParser.ParseUsed(cleanRange.Value)).Should().BeFalse();
        var cleanMembership = SingleActionRig.NewMembership(cleanGateway);
        var cleanActive = await cleanMembership.HasActiveReplacementAsync(ct);
        cleanActive.IsSuccess.Should().BeTrue(cleanActive.Error?.Message);
        cleanActive.Value.Should().BeFalse();
    }

    private static SingleActionEtcdGateway NewThreeNodeGateway()
    {
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(gateway, k, (ulong)(k + 1));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(3, 1);
        return gateway;
    }

    private static ManagedDeadFact DeadManagedFact(int k)
        => new(
            new ManagedMember(
                SingleActionRig.Name(k), SingleActionRig.NodeId(k), (ulong)k,
                SingleActionRig.Managed(k, (ulong)(k + 1))),
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            EnvironmentMissing: false,
            ContainerNotRunning: true,
            DockerInspectionSucceeded: true);
}
