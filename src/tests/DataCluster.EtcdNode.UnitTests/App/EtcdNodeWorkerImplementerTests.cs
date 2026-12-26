using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.App.Workers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.EtcdNode.UnitTests.Provisioning;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Имплементер etcdnode (план stage-3 Task 5, тесты 1–5):
// docker-факт по каноническим/legacy меткам, DESIRED_UNKNOWN, единственное
// списание WorkerReconcileBudget, делегирование в MembershipProcess и удаление
// отметки только удалённого экземпляра (arch/etcdnode/11-workers.md §2/§3/§4,
// processes/i-worker-reconcile.md §2/§3).
public class EtcdNodeWorkerImplementerTests
{
    private const string Endpoint = EtcdDomainKeys.LocalEndpoint;

    private static DockerContainer Container(string id, IReadOnlyDictionary<string, string>? labels)
        => new(id, [$"/{id}"], "running", "datacluster/etcdnode:dev", labels);

    private static IReadOnlyDictionary<string, string> Canonical(string instance)
        => WorkerAttribution.LabelsFor("etcdnode", instance);

    private static EtcdNodeWorkerImplementer NewImplementer(
        SingleActionEtcdGateway gateway, SingleActionDocker docker,
        WorkerReconcileBudget budget, MembershipProcess? membership = null)
    {
        membership ??= SingleActionRig.NewMembership(gateway);
        var store = new WorkerCoordinationStore(gateway);
        return new EtcdNodeWorkerImplementer(
            gateway, [Endpoint], docker, membership, budget, store,
            () => (30, 90), new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1000)),
            NullLogger<EtcdNodeWorkerImplementer>.Instance);
    }

    [Fact]
    public async Task CompareDesiredWithFact_MissingOrBrokenConfig_ReturnsDesiredUnknown_WithDockerFact()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        var docker = new SingleActionDocker
        {
            Containers =
            [
                Container("c1", Canonical("i1")),
                Container("c2", Canonical("i2")),
            ],
        };
        var budget = new WorkerReconcileBudget();
        var impl = NewImplementer(gateway, docker, budget);

        var missing = await impl.CompareDesiredWithFactAsync(ct);
        missing.IsSuccess.Should().BeTrue(missing.Error?.Message);
        missing.Value.Should().Be(new WorkerReconcileDecision(0, 2, WorkerReconcileState.DesiredUnknown));
        budget.IsConsumed("etcdnode").Should().BeFalse();

        gateway.Store[EtcdDomainKeys.ConfigKey] = "{broken-json";
        var broken = await impl.CompareDesiredWithFactAsync(ct);
        broken.IsSuccess.Should().BeTrue(broken.Error?.Message);
        broken.Value.Should().Be(new WorkerReconcileDecision(0, 2, WorkerReconcileState.DesiredUnknown));

        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(2, 1);
        gateway.GetFailedKeys.Add(EtcdDomainKeys.ConfigKey);
        var unreadable = await impl.CompareDesiredWithFactAsync(ct);
        unreadable.IsSuccess.Should().BeTrue(unreadable.Error?.Message);
        unreadable.Value.Should().Be(new WorkerReconcileDecision(0, 2, WorkerReconcileState.DesiredUnknown));
        docker.ListCalls.Should().OnlyContain(c => c.NamePrefix == "" && c.All);
        budget.IsConsumed("etcdnode").Should().BeFalse();
    }

    [Fact]
    public async Task CompareDesiredWithFact_CountsEachContainerOnce_CanonicalOrLegacy_NotHeartbeats()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(2, 1);
        var prefix = WorkerCoordinationKeys.HeartbeatsPrefix("etcdnode");
        for (var i = 1; i <= 7; i++)
            gateway.Store[prefix + "h" + i] =
                """{"address":"https://h:8080","leader_claim":false,"unix":999,"updated_unix":999}""";

        var both = Canonical("i4");
        var docker = new SingleActionDocker
        {
            Containers =
            [
                Container("c1", Canonical("i1")),
                Container("c2", Canonical("i2")),
                Container("c3", new Dictionary<string, string> { ["etcdnode"] = "member" }),
                Container("c4", both),
                Container("c5", null),
                Container("c6", new Dictionary<string, string> { ["datacluster.managed"] = "true" }),
            ],
        };
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var decision = await impl.CompareDesiredWithFactAsync(ct);

        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(2, 4, WorkerReconcileState.StopOne));
    }

    [Fact]
    public async Task CompareDesiredWithFact_ActualLessDesired_ReturnsStartOne_AndEqualReturnsInSync()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(3, 1);
        var docker = new SingleActionDocker
        {
            Containers = [Container("c1", Canonical("i1")), Container("c2", Canonical("i2"))],
        };
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var start = await impl.CompareDesiredWithFactAsync(ct);
        start.IsSuccess.Should().BeTrue(start.Error?.Message);
        start.Value.Should().Be(new WorkerReconcileDecision(3, 2, WorkerReconcileState.StartOne));

        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(2, 1);
        var sync = await impl.CompareDesiredWithFactAsync(ct);
        sync.IsSuccess.Should().BeTrue(sync.Error?.Message);
        sync.Value.Should().Be(new WorkerReconcileDecision(2, 2, WorkerReconcileState.InSync));
    }

    [Fact]
    public async Task StartOneAsync_RespectsBudgetAndDelegatesToMembership()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(gateway, k, (ulong)(k + 1));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(4, 1);

        var budget = new WorkerReconcileBudget();
        var membership = SingleActionRig.NewMembership(gateway);
        var docker = new SingleActionDocker
        {
            Containers =
            [
                Container("c1", Canonical("i1")),
                Container("c2", Canonical("i2")),
                Container("c3", Canonical("i3")),
            ],
        };
        var impl = NewImplementer(gateway, docker, budget, membership);

        // Бюджет уже потреблён membership-фазой: действие не выполняется.
        budget.TryConsume("etcdnode").Should().BeTrue();
        var skipped = await impl.StartOneAsync(ct);
        skipped.IsSuccess.Should().BeTrue(skipped.Error?.Message);
        gateway.MemberAddCalls.Should().BeEmpty();
        membership.LastStructuralOp.Should().BeNull();

        // Свободный бюджет: ровно одно списание и один AddOneAsync.
        budget.Reset();
        var started = await impl.StartOneAsync(ct);
        started.IsSuccess.Should().BeTrue(started.Error?.Message);
        budget.IsConsumed("etcdnode").Should().BeTrue();
        membership.LastStructuralOp.Should().Be("add");
        gateway.MemberAddCalls.Should().HaveCount(1);

        // Реальная связка WorkerReconcileProcess + EtcdNodeWorkerImplementer на одном
        // синглтоне budget: за тик ровно ОДНО структурное действие (двойного
        // TryConsume нет — иначе StartOneAsync получил бы false).
        var linkedGateway = SingleActionRig.NewGateway();
        linkedGateway.LeaderId = 1;
        linkedGateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(linkedGateway, k, (ulong)(k + 1));
        linkedGateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(6, 1);
        var linkedBudget = new WorkerReconcileBudget();
        var linkedImpl = NewImplementer(
            linkedGateway, docker, linkedBudget, SingleActionRig.NewMembership(linkedGateway));
        var process = new WorkerReconcileProcess(
            new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal) { ["etcdnode"] = linkedImpl },
            linkedBudget, NullLogger<WorkerReconcileProcess>.Instance);

        var tick = await process.TickAsync(ct);
        tick.IsSuccess.Should().BeTrue(tick.Error?.Message);
        linkedGateway.MemberAddCalls.Should().HaveCount(1);
        linkedBudget.IsConsumed("etcdnode").Should().BeTrue();
    }

    [Fact]
    public async Task StopOneAsync_DelegatesToMembershipAndDeletesOnlyStoppedInstanceHeartbeat()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(gateway, k, (ulong)(k + 1));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(2, 1);
        var prefix = WorkerCoordinationKeys.HeartbeatsPrefix("etcdnode");
        foreach (var k in Enumerable.Range(1, 3))
            gateway.Store[prefix + SingleActionRig.Name(k)] =
                """{"address":"https://h:8080","leader_claim":false,"unix":999,"updated_unix":999}""";
        gateway.Store[prefix + "foreign"] =
            """{"address":"https://other:8080","leader_claim":false,"unix":999,"updated_unix":999}""";

        var budget = new WorkerReconcileBudget();
        var membership = SingleActionRig.NewMembership(gateway);
        var impl = NewImplementer(gateway, new SingleActionDocker(), budget, membership);

        var stopped = await impl.StopOneAsync(ct);
        stopped.IsSuccess.Should().BeTrue(stopped.Error?.Message);
        budget.IsConsumed("etcdnode").Should().BeTrue();
        membership.LastStructuralOp.Should().Be("remove");
        gateway.MemberRemoveCalls.Should().HaveCount(1);
        gateway.DeleteCalls.Should().ContainSingle(d =>
            d.Key.StartsWith(prefix, StringComparison.Ordinal) && !d.Prefix);
        var deletedKey = gateway.DeleteCalls.Single(d =>
            d.Key.StartsWith(prefix, StringComparison.Ordinal)).Key;
        gateway.Store.ContainsKey(deletedKey).Should().BeFalse();
        gateway.Store.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal)).Should().Be(3);

        // RemoveOneAsync вернул null (удалять некого): heartbeat не удаляется.
        budget.Reset();
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(2, 1);
        var before = gateway.DeleteCalls.Count;
        var noop = await impl.StopOneAsync(ct);
        noop.IsSuccess.Should().BeTrue(noop.Error?.Message);
        gateway.DeleteCalls.Should().HaveCount(before);
        gateway.Store.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal)).Should().Be(3);

        // Бюджет потреблён: remove не вызывается, отметки не трогаются.
        budget.Reset();
        budget.TryConsume("etcdnode").Should().BeTrue();
        var removeCalls = gateway.MemberRemoveCalls.Count;
        var skipped = await impl.StopOneAsync(ct);
        skipped.IsSuccess.Should().BeTrue(skipped.Error?.Message);
        gateway.MemberRemoveCalls.Should().HaveCount(removeCalls);
        gateway.DeleteCalls.Should().HaveCount(before);
    }
}
