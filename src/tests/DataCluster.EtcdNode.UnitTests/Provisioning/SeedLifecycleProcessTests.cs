using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Автомат вывода seed-узла (arch/etcdnode/processes/d-seed-lifecycle.md):
// условие полного состава N managed voting RUNNING, move-leader etcd при
// лидерстве seed, member remove себя, self-stop контейнера docker API,
// повторы/идемпотентность; процесс не зависит от лидер-клейма агента.
public class SeedLifecycleProcessTests
{
    private sealed class RecordingSelfStop : IContainerSelfStop
    {
        public List<string> Calls { get; } = [];
        public Func<string, Result> Result { get; set; } = _ => DataCluster.Shared.Core.Result.Success();
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
        {
            Calls.Add(nodeName);
            return Task.FromResult(Result(nodeName));
        }
    }

    private static EtcdMember Managed(int k, bool leaf = false, ulong? id = null)
        => new(id ?? (ulong)(100 + k), $"etcd-node-{k}", [$"http://etcd-node-{k}:2380"], [$"http://etcd-node-{k}:2379"], leaf);
    private static EtcdMember Seed(ulong id = 1) => new(id, "etcd-seed", ["http://etcd-seed:2380"], ["http://etcd-seed:2379"], false);

    private static (FakeSeedGateway Gateway, RecordingSelfStop Stop, SeedLifecycleProcess Process) Rig(
        int declared, ulong? etcdLeaderId, params EtcdMember[] members)
    {
        var gateway = new FakeSeedGateway { Members = [.. members], LeaderId = etcdLeaderId };
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(declared, 1756500000);
        var stop = new RecordingSelfStop();
        return (gateway, stop, new SeedLifecycleProcess(gateway, stop, "etcd-seed"));
    }

    [Fact]
    public async Task N0_Observes_DoesNotRemoveOrStop()
    {
        var (gw, stop, p) = Rig(0, 1, Seed(), Managed(1), Managed(2));
        for (var i = 0; i < 4; i++) (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Observing);
        gw.MoveLeaderCalls.Should().BeEmpty();
        gw.MemberRemoveCalls.Should().BeEmpty();
        stop.Calls.Should().BeEmpty();
        p.State.Should().Be(SeedLifecycleState.Observing);
    }

    [Fact]
    public async Task ConditionNotMet_WaitsInWaitingComposition()
    {
        // Декларация N=2, но второй managed — learner → состава нет, seed не выводится.
        var (gw, stop, p) = Rig(2, 1, Seed(), Managed(1), Managed(2, leaf: true));
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        for (var i = 0; i < 3; i++) (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        gw.MemberRemoveCalls.Should().BeEmpty();
        stop.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2, false, "RUNNING", "RUNNING", true)]
    [InlineData(2, false, "PROVISIONING", "RUNNING", false)]
    [InlineData(2, true, "RUNNING", "RUNNING", false)]
    [InlineData(1, false, "RUNNING", "RUNNING", false)]
    public async Task Condition_NManagedVotingRunning(int declared, bool learner2, string s1, string s2, bool met)
    {
        var (gw, _, p) = Rig(declared, 101, Seed(), Managed(1), Managed(2, leaf: learner2));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{s1}\"";
        gw.Store[EtcdDomainKeys.StateKey(2)] = $"\"{s2}\"";
        var config = EtcdConfigJson.Parse(gw.Store[EtcdDomainKeys.ConfigKey]);
        var nodes = EtcdNodesParser.Parse((await gw.RangeAsync(EtcdDomainKeys.LocalEndpoint, EtcdDomainKeys.NodesPrefix, CancellationToken.None)).Value);
        SeedLifecycleRules.Evaluate(config, gw.LeaderId, gw.Members, nodes).Met.Should().Be(met);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition); // Obs -> Wait
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(
            met ? SeedLifecycleState.RemovingSelf : SeedLifecycleState.WaitingComposition);
        gw.MemberRemoveCalls.Should().BeEmpty("the Waiting->Removing tick only sets the state");
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(
            met ? SeedLifecycleState.Stopping : SeedLifecycleState.WaitingComposition);
        if (met) gw.MemberRemoveCalls.Should().ContainSingle("RemovingSelf tick removes seed when seed is not etcd leader");
        else gw.MemberRemoveCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task SeedNotEtcdLeader_RemovesSelfThenStops_WithoutMoveLeader()
    {
        var (gw, stop, p) = Rig(1, 101, Seed(), Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";

        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf);
        gw.MoveLeaderCalls.Should().BeEmpty("seed is not etcd leader — no move-leader");
        gw.MemberRemoveCalls.Should().BeEmpty("remove happens on the RemovingSelf tick action");
        stop.Calls.Should().BeEmpty();

        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopping);
        gw.MemberRemoveCalls.Should().ContainSingle().Which.MemberId.Should().Be(1);
        stop.Calls.Should().BeEmpty("self-stop happens on the next Stopping tick");

        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopped);
        stop.Calls.Should().ContainSingle().Which.Should().Be("etcd-seed");
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopped);
        gw.MemberRemoveCalls.Should().ContainSingle("terminal STOPPED is idempotent");
        stop.Calls.Should().ContainSingle("terminal STOPPED does not call docker stop again");
    }

    [Fact]
    public async Task SeedIsEtcdLeader_MovesLeaderToLowestHealthyManaged_ThenRemovesAndStops()
    {
        var (gw, stop, p) = Rig(2, 1, Seed(), Managed(2), Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";
        gw.Store[EtcdDomainKeys.StateKey(2)] = $"\"{ManagedNodeStates.Running}\"";
        // k=2 здоров, k=1 не отвечает на health-пробу → детерминированный выбор k=2.
        gw.StatusByEndpoint["http://etcd-node-1:2379"] = Result<EtcdStatusPayload>.Failed(new ApplicationException("down"));
        gw.StatusByEndpoint["http://etcd-node-2:2379"] = Result<EtcdStatusPayload>.Success(new EtcdStatusPayload(null, null, 1, null, null, null));

        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition); // Obs -> Wait
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.TransferringLeader); // Wait -> Transferring
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf); // Transferring: move-leader успех -> Removing

        gw.MoveLeaderCalls.Should().ContainSingle();
        gw.MoveLeaderCalls[0].Should().Be(("http://localhost:2379", 102UL), "lowest healthy managed member k=2");
        gw.MemberRemoveCalls.Should().BeEmpty();
        stop.Calls.Should().BeEmpty();

        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopping); // Removing: member remove успешен
        gw.MemberRemoveCalls.Should().ContainSingle().Which.MemberId.Should().Be(1UL);
        stop.Calls.Should().BeEmpty();
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopped); // Stopping: self-stop
        stop.Calls.Should().ContainSingle().Which.Should().Be("etcd-seed");
    }

    [Fact]
    public async Task MoveLeaderFailure_StaysTransferring_RetriesOnNextTick_DoesNotRemoveSelf()
    {
        var (gw, stop, p) = Rig(1, 1, Seed(), Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";
        gw.StatusByEndpoint["http://etcd-node-1:2379"] = Result<EtcdStatusPayload>.Success(new EtcdStatusPayload(null, null, 1, null, null, null));
        var fail = true;
        gw.MoveLeaderOverride = (_, _) => fail ? Result.Failed(new ApplicationException("transfer failed")) : Result.Success();
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition); // Obs -> Wait
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.TransferringLeader); // Wait -> Transferring
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.TransferringLeader); // move-leader fail (1)
        p.State.Should().Be(SeedLifecycleState.TransferringLeader);
        gw.MoveLeaderCalls.Count.Should().Be(1);
        gw.MemberRemoveCalls.Should().BeEmpty();
        stop.Calls.Should().BeEmpty();
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.TransferringLeader);
        gw.MoveLeaderCalls.Count.Should().Be(2, "transient move-leader failure is retried on next tick");
        fail = false;
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf); // retry success -> Removing
        gw.MoveLeaderCalls.Count.Should().Be(3);
        gw.MemberRemoveCalls.Should().BeEmpty("remove is a separate RemovingSelf tick action");
        stop.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveFailure_Retries_ThenMemberAlreadyAbsent_GoesToStopping()
    {
        var (gw, stop, p) = Rig(1, 101, Seed(), Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";
        var failRemove = true;
        gw.MemberRemoveOverride = (_, _) => failRemove ? Result.Failed(new ApplicationException("unhealthy")) : Result.Success();
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition); // Obs -> Wait
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf); // Wait -> Removing
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf); // Removing: transient remove (1)
        gw.MemberRemoveCalls.Count.Should().Be(1);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf);
        gw.MemberRemoveCalls.Count.Should().Be(2);
        failRemove = false;
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopping); // remove успешен
        gw.MemberRemoveCalls.Count.Should().Be(3);
        stop.Calls.Should().BeEmpty();
        // Self-stop упал — остаёмся в Stopping и повторяем на следующем тике.
        var stopFail = true;
        stop.Result = _ => stopFail ? Result.Failed(new ApplicationException("docker down")) : Result.Success();
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopping);
        stop.Calls.Count.Should().Be(1);
        stopFail = false;
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopped);
        stop.Calls.Count.Should().Be(2);
    }

    [Fact]
    public async Task MemberAlreadyAbsent_GoesStopping_WithoutMemberRemove()
    {
        // seed уже нет в member list (повтор после потерянного ответа remove) — только останов.
        var (gw, stop, p) = Rig(1, 101, Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopping);
        gw.MemberRemoveCalls.Should().BeEmpty();
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopped);
        stop.Calls.Should().ContainSingle().Which.Should().Be("etcd-seed");
    }

    [Fact]
    public async Task ConditionLostBeforeRemove_ReturnsToWaiting_SeedStaysMember()
    {
        var (gw, stop, p) = Rig(1, 101, Seed(), Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";
        await p.TickAsync(TestContext.Current.CancellationToken); // -> WaitingComposition
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf);
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Unreachable}\"";
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        gw.MemberRemoveCalls.Should().BeEmpty();
        stop.Calls.Should().BeEmpty();
        gw.Members.Should().Contain(m => m.Name == "etcd-seed", "seed remains a voting member");
    }

    // N3: пропажа/битая декларация или N=0 из TRANSFERRING_LEADER/REMOVING_SELF
    // возвращает в WAITING_COMPOSITION (таблица канона d-seed-lifecycle.md §2),
    // а не сразу в OBSERVING; WAITING_COMPOSITION без декларации уходит в OBSERVING.
    [Fact]
    public async Task DeclarationLost_FromTransferringLeaderOrRemovingSelf_GoesToWaitingComposition()
    {
        var (gw, _, p) = Rig(1, 1, Seed(), Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";
        gw.StatusByEndpoint["http://etcd-node-1:2379"] =
            Result<EtcdStatusPayload>.Success(new EtcdStatusPayload(null, null, 1, null, null, null));
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.TransferringLeader);
        gw.Store.Remove(EtcdDomainKeys.ConfigKey);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(
            SeedLifecycleState.WaitingComposition,
            "declaration lost from TRANSFERRING_LEADER returns to WAITING_COMPOSITION per canon");
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(
            SeedLifecycleState.Observing,
            "WAITING_COMPOSITION without declaration observes");

        var (gw2, _, p2) = Rig(1, 101, Seed(), Managed(1));
        gw2.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";
        (await p2.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        (await p2.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf);
        gw2.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(0, 1756500000);
        (await p2.TickAsync(TestContext.Current.CancellationToken)).Should().Be(
            SeedLifecycleState.WaitingComposition,
            "N=0 from REMOVING_SELF returns to WAITING_COMPOSITION per canon");
    }

    // member remove — мутирующий member-RPC: адресуется клиентскому URL лидера
    // etcd (05-membership.md §6), а не localhost своего узла (при включённом auth
    // мутация через follower рискованна).
    [Fact]
    public async Task RemoveSelf_UsesLeaderClientUrl_NotLocalhost()
    {
        var (gw, _, p) = Rig(1, 101, Seed(), Managed(1)); // лидер etcd — managed etcd-node-1
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";

        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.Stopping);

        gw.MemberRemoveCalls.Should().ContainSingle();
        gw.MemberRemoveCalls[0].MemberId.Should().Be(1UL);
        gw.MemberRemoveCalls[0].Endpoint.Should().Be("http://etcd-node-1:2379",
            "member remove — на ClientUrls[0] лидера etcd, не на localhost");
        gw.MemberRemoveCalls[0].Endpoint.Should().NotBe("http://localhost:2379");
    }

    // Лидер etcd не определён (LeaderMemberId отсутствует в member list) —
    // transient: остаёмся в REMOVING_SELF, member remove не шлётся (без fallback
    // на localhost), повтор следующим тиком.
    [Fact]
    public async Task RemoveSelf_LeaderUnresolved_StaysRemoving_NoLocalhostFallback()
    {
        var (gw, stop, p) = Rig(1, 777, Seed(), Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";

        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf,
            "лидер не определён — transient-отказ, повтор тиком");

        gw.MemberRemoveCalls.Should().BeEmpty("без fallback на localhost при неопределённом лидере etcd");
        stop.Calls.Should().BeEmpty();
    }

    // Лидер etcd определён, но его client URL пуст — тоже transient, без
    // member remove на localhost.
    [Fact]
    public async Task RemoveSelf_LeaderWithoutClientUrl_StaysRemoving_NoLocalhostFallback()
    {
        var (gw, stop, p) = Rig(1, 101, Seed(), Managed(1));
        gw.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Running}\"";
        // Лидер — managed id 101, но без client URL.
        gw.Members = [Seed(), new EtcdMember(101, "etcd-node-1", ["http://etcd-node-1:2380"], [], false)];

        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf,
            "client URL лидера не определён — transient-отказ");

        gw.MemberRemoveCalls.Should().BeEmpty("без fallback на localhost");
        stop.Calls.Should().BeEmpty();
    }

    // N1: длинный seed-тик (несколько медленных проб кандидатов подряд)
    // отмечает прогресс ILoopProgress — возраст reconcile для watchdog остаётся
    // в пределах порога, ложного self-restart нет.
    [Fact]
    public async Task LongSeedTick_MarksProgress_ReconcileStaysAliveByWatchdog()
    {
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(now);
        var health = new HealthState(time);
        var vitality = new EtcdNodeLoopsVitality(new DataCluster.EtcdNode.App.EtcdNodeOptionsProvider(new EtcdNodeOptions()), health);
        health.MarkReconcileTick(ok: true, claimsHeld: 1);

        var gateway = new FakeSeedGateway
        {
            Members = [Seed(), Managed(1), Managed(2), Managed(3), Managed(4), Managed(5), Managed(6), Managed(7)],
            LeaderId = 1,
        };
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(7, 1756500000);
        for (var k = 1; k <= 7; k++)
        {
            gateway.Store[EtcdDomainKeys.StateKey(k)] = $"\"{ManagedNodeStates.Running}\"";
            gateway.StatusByEndpoint[$"http://etcd-node-{k}:2379"] = k < 7
                ? Result<EtcdStatusPayload>.Failed(new ApplicationException("down"))
                : Result<EtcdStatusPayload>.Success(new EtcdStatusPayload(null, null, 1, null, null, null));
        }
        // Каждая проба кандидата «висит» 10 с (недоступные managed-узлы): 7 проб = 70 с > порога watchdog 30 с.
        gateway.OnStatusCall = ep =>
        {
            if (ep.StartsWith("http://etcd-node-", StringComparison.Ordinal))
                time.Advance(TimeSpan.FromSeconds(10));
        };
        var stop = new RecordingSelfStop();
        var p = new SeedLifecycleProcess(gateway, stop, "etcd-seed", progress: health);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.WaitingComposition);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.TransferringLeader);
        (await p.TickAsync(TestContext.Current.CancellationToken)).Should().Be(SeedLifecycleState.RemovingSelf);

        time.GetUtcNow().Should().Be(now.AddSeconds(70));
        var heartbeat = vitality.Snapshot().First(h => h.Name == "reconcile");
        heartbeat.LastActivityAt.Should().NotBeNull();
        (time.GetUtcNow() - heartbeat.LastActivityAt!.Value).Should().BeLessThan(TimeSpan.FromSeconds(30),
            "progress marks inside the long seed tick keep reconcile alive for watchdog");
    }
}
