using System.Net;
using DataCluster.EtcdNode.Core.Api;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Селектор кандидатов и признак полного восстановления ротации сертов
// (spec.md §4.1–§4.3, arch/etcdnode/08-operability.md §1, план этапа 2 Задача 4).
public class NodeCertRotationProcessTests
{
    private static readonly Lazy<(string CertPem, string Thumbprint)> Cert = new(() =>
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa("rotation-unit-ca");
        var (certPem, _) = TestPki.IssueCertificate(caPem, caKeyPem, SingleActionRig.Name(1));
        return (certPem, ApiTlsValidator.Thumbprint(certPem));
    });

    private static string ValidCertPem => Cert.Value.CertPem;
    private static string ValidThumb => Cert.Value.Thumbprint;

    [Fact]
    public void SelectCandidates_OrdersByUsedCreatedRevision_AndExcludesMatching()
    {
        var used = new List<EtcdNodesParser.UsedName>
        {
            new("n30", "03", 30),
            new("n10", "01", 10),
            new("n20", "02", 20),
            new("n40", "04", 40),
            new("n50", "05", 50),
            new("n05", "06", 10), // tie ModRevision → сортировка по Name (Ordinal)
        };
        var states = new Dictionary<string, string?>
        {
            ["n05"] = ManagedNodeStates.Running,
            ["n10"] = ManagedNodeStates.Running,
            ["n15"] = ManagedNodeStates.Running,
            ["n20"] = ManagedNodeStates.Provisioning,
            ["n30"] = ManagedNodeStates.Running,
            ["n40"] = ManagedNodeStates.Removing,
            ["n50"] = ManagedNodeStates.Running,
        };
        var discovery = new Dictionary<string, string?>
        {
            ["n05"] = "d05", ["n10"] = "d10", ["n15"] = "same",
            ["n20"] = "d20", ["n30"] = "same", ["n40"] = "d40",
        };
        var certs = new Dictionary<string, string?>
        {
            ["n05"] = null, ["n10"] = "c10", ["n15"] = "same",
            ["n20"] = "c20", ["n30"] = "same", ["n40"] = "c40", ["n50"] = "c50",
        };

        var candidates = NodeCertRotationProcess.SelectCandidates(used, states, discovery, certs);

        candidates.Select(u => u.Name).Should().Equal("n05", "n10", "n50");
        candidates.Select(u => u.ModRevision).Should().Equal(10UL, 10UL, 50UL);

        // Негативный тест: ожидаемый отпечаток для n30 отличается от текущего → n30 кандидат.
        var withExpected = NodeCertRotationProcess.SelectCandidates(
            used, states, discovery, certs, expectedThumbprintFor: "n30");
        withExpected.Select(u => u.Name).Should().Equal("n05", "n10", "n30", "n50");
    }

    [Fact]
    public void SelectCandidates_DetectsMissingDiscoveryThumbprint()
    {
        var used = new List<EtcdNodesParser.UsedName>
        {
            new("m1", "01", 1), new("m2", "02", 2), new("m3", "03", 3),
            new("m4", "04", 4), new("m5", "05", 5), new("m6", "06", 6),
        };
        var states = new Dictionary<string, string?>
        {
            ["m1"] = ManagedNodeStates.Running, ["m2"] = ManagedNodeStates.Running,
            ["m3"] = ManagedNodeStates.Running, ["m4"] = ManagedNodeStates.Running,
            ["m5"] = ManagedNodeStates.Running,
            // m6 отсутствует в nodeStates — не кандидат.
        };
        var discovery = new Dictionary<string, string?>
        {
            ["m2"] = "tp2", ["m3"] = "tp3", ["m4"] = "tp4", ["m5"] = "", ["m6"] = "tp6",
        };
        var certs = new Dictionary<string, string?>
        {
            ["m1"] = "tp1", ["m2"] = "tp2", ["m3"] = "different", ["m5"] = "tp5",
            ["m6"] = "different",
            // m4 отсутствует в certThumbprints.
        };

        var candidates = NodeCertRotationProcess.SelectCandidates(used, states, discovery, certs);

        // Отсутствие любого из отпечатков (discovery или серта) = расхождение.
        candidates.Select(u => u.Name).Should().Equal("m1", "m3", "m4", "m5");
    }

    [Fact]
    public async Task IsRecoveredAsync_AllFiveConditions_AndBlocksOnEachMissingCondition()
    {
        var ct = TestContext.Current.CancellationToken;

        // Базовое состояние: все 5 условий выполнены.
        using (var rig = NewRecoveredRig())
        {
            var recovered = await rig.Rotation.IsRecoveredAsync(ct);
            recovered.IsSuccess.Should().BeTrue(recovered.Error?.Message);
            recovered.Value.Should().BeTrue();
            rig.Gateway.Store.ContainsKey(EtcdWorkJournal.Key).Should().BeFalse();
            rig.Health.Calls.Should().Contain($"https://{SingleActionRig.Name(1)}:8080/healthz");
        }

        // Условие (1): promoted + state=RUNNING.
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(2))] =
                $"\"{ManagedNodeStates.Provisioning}\"";
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }
        using (var rig = NewRecoveredRig())
        {
            var idx = rig.Gateway.Members.FindIndex(m => m.Name == SingleActionRig.Name(2));
            rig.Gateway.Members[idx] = rig.Gateway.Members[idx] with { IsLearner = true };
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }

        // Условие (2): health-проба /healthz нового узла.
        using (var rig = NewRecoveredRig())
        {
            rig.Health.FailForName = SingleActionRig.Name(2);
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }

        // Условие (3): отпечаток /etcd/api/<new name> == отпечаток ключа серта
        // нового узла активной замены (самого молодого managed по CreatedRevision).
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(3)] =
                ApiJson(SingleActionRig.Name(3), "0000deadbeef");
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.NodeServerCertKey(SingleActionRig.Name(3))] = "{broken";
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }

        // Условие (4): лидер etcd известен, состав = декларации, external + N ≥ 3.
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.LeaderId = null;
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(4, 1);
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }
        using (var rig = NewRecoveredRig(managedCount: 2, includeExternal: false))
        {
            // external=0, N=2 → 2 < 3; прочие условия выполнены.
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }

        // Условие (5a): осиротевший ключ /etcd/nodes/<n>/state без члена и без tombstone.
        using (var rig = NewRecoveredRig())
        {
            var orphanId = "0000000000000009";
            rig.Gateway.Store[EtcdDomainKeys.StateKey(orphanId)] = $"\"{ManagedNodeStates.Running}\"";
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }

        // Условие (5b): осиротевшая запись /etcd/nodes/used/<name> без tombstone.
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.UsedNameKey("etcd-node-00a3-0000000000000009")] =
                "0000000000000009";
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }

        // Условие (5c): серт без записи used.
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.NodeServerCertKey("etcd-node-00a3-0000000000000009")] =
                CertJson(ValidCertPem);
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }

        // Условие (5d): осиротевший docker-объект своего installation ID.
        using (var rig = NewRecoveredRig())
        {
            rig.Driver.Objects.Add("etcd-node-00a3-0000000000000009-data");
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }
        using (var rig = NewRecoveredRig())
        {
            rig.Driver.RunningNodeIds.Add("0000000000000009");
            await AssertNotRecoveredAsync(rig.Rotation, ct);
        }

        // Условие (5e): до удаления старых ключей активная замена подтверждена
        // tombstone REMOVING + /etcd/nodes/used/<name>, без активного docker-объекта.
        using (var rig = NewRecoveredRig())
        {
            const string oldName = "etcd-node-00a3-0000000000000009";
            const string oldId = "0000000000000009";
            rig.Gateway.Store[EtcdDomainKeys.UsedNameKey(oldName)] = oldId;
            rig.Gateway.Store[EtcdDomainKeys.StateKey(oldId)] = $"\"{ManagedNodeStates.Removing}\"";
            rig.Gateway.Store[EtcdDomainKeys.PlacedOnKey(oldId)] = "\"local\"";
            rig.Gateway.Store[EtcdDomainKeys.NodeServerCertKey(oldName)] = CertJson(ValidCertPem);
            var recovered = await rig.Rotation.IsRecoveredAsync(ct);
            recovered.IsSuccess.Should().BeTrue(recovered.Error?.Message);
            recovered.Value.Should().BeTrue();
        }
    }

    [Fact]
    public async Task IsRecoveredAsync_ActiveReplacementComplete_OtherManagedCandidatesPending_ReturnsTrue()
    {
        var ct = TestContext.Current.CancellationToken;
        using var rig = NewRecoveredRig();
        // Активная замена: tombstone старого узла (rev 1) + новый member name(3) (rev 30).
        const string oldName = "etcd-node-00a3-0000000000000009";
        const string oldId = "0000000000000009";
        rig.Gateway.Store[EtcdDomainKeys.UsedNameKey(oldName)] = oldId;
        rig.Gateway.Store[EtcdDomainKeys.StateKey(oldId)] = $"\"{ManagedNodeStates.Removing}\"";
        rig.Gateway.Store[EtcdDomainKeys.PlacedOnKey(oldId)] = "\"local\"";
        rig.Gateway.Store[EtcdDomainKeys.NodeServerCertKey(oldName)] = CertJson(ValidCertPem);
        // Другой managed-узел очереди ещё не ротирован: отпечаток расходится.
        rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(2)] =
            ApiJson(SingleActionRig.Name(2), "0000111122223333");

        var recovered = await rig.Rotation.IsRecoveredAsync(ct);
        recovered.IsSuccess.Should().BeTrue(recovered.Error?.Message);
        recovered.Value.Should().BeTrue();
    }

    [Fact]
    public async Task IsRecoveredAsync_BeforeNewMemberAdded_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        // Состояние «после ReplaceNamedAsync, до AddAsync»: декларация 2, external=1,
        // 2 текущих managed promoted/RUNNING, tombstone REMOVING с used (rev 100),
        // нового члена ещё нет; условие (4) формально выполняется.
        using var rig = NewRecoveredRig(managedCount: 2, includeExternal: true);
        const string oldName = "etcd-node-00a3-0000000000000009";
        const string oldId = "0000000000000009";
        rig.Gateway.Store[EtcdDomainKeys.UsedNameKey(oldName)] = oldId;
        rig.Gateway.ModRevisions[EtcdDomainKeys.UsedNameKey(oldName)] = 100;
        rig.Gateway.Store[EtcdDomainKeys.StateKey(oldId)] = $"\"{ManagedNodeStates.Removing}\"";
        rig.Gateway.Store[EtcdDomainKeys.PlacedOnKey(oldId)] = "\"local\"";
        rig.Gateway.Store[EtcdDomainKeys.NodeServerCertKey(oldName)] = CertJson(ValidCertPem);
        await AssertNotRecoveredAsync(rig.Rotation, ct);

        var phases = new List<(string Op, string Phase)>();
        rig.Journal.PhaseWritten += e => phases.Add((e.Op, e.Phase));
        var tick = await rig.Rotation.TickAsync(ct);
        tick.IsSuccess.Should().BeTrue(tick.Error?.Message);
        phases.Should().NotContain(p => p.Op == "cert-rotation" && p.Phase == "done");
        rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task TickAsync_StartsOnlyOneRotation_AndWaitsForRecovery()
    {
        var ct = TestContext.Current.CancellationToken;

        // Два кандидата (mismatched discovery) + один совпадающий: старт только одного,
        // самого старого по CreatedRevision (ModRevision).
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(2)] =
                ApiJson(SingleActionRig.Name(2), "0000111122223333");
            var phases = new List<(string Op, string Phase, string Payload)>();
            rig.Journal.PhaseWritten += e => phases.Add((
                e.Op, e.Phase,
                rig.Gateway.Store.TryGetValue(EtcdWorkJournal.Key, out var payload) ? payload : ""));

            var started = await rig.Rotation.TickAsync(ct);
            started.IsSuccess.Should().BeTrue(started.Error?.Message);
            rig.Budget.IsConsumed("etcdnode").Should().BeTrue();
            rig.Gateway.MemberRemoveCalls.Should().ContainSingle()
                .Which.Should().Be((SingleActionRig.LeaderUrl, 3UL));
            rig.Driver.Removed.Should().ContainSingle()
                .Which.Name.Should().Be(SingleActionRig.Name(2));
            var start = phases.Should().ContainSingle(p => p.Op == "cert-rotation" && p.Phase == "start")
                .Subject;
            start.Payload.Should().Contain("\"op\":\"cert-rotation\"");
            start.Payload.Should().Contain("\"phase\":\"start\"");
            start.Payload.Should().Contain("cert-thumbprint-mismatch");
            start.Payload.Should().NotContain(ValidCertPem);

            // Повтор в том же тике: бюджет уже списан, мутаций нет.
            phases.Clear();
            var sameTick = await rig.Rotation.TickAsync(ct);
            sameTick.IsSuccess.Should().BeTrue(sameTick.Error?.Message);
            rig.Gateway.MemberRemoveCalls.Should().HaveCount(1);
            phases.Should().BeEmpty();

            // Начатая замена не восстановлена (state=REMOVING, нет нового члена):
            // второй кандидат не стартует.
            rig.Gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(2))] =
                $"\"{ManagedNodeStates.Removing}\"";
            rig.Budget.Reset();
            var waiting = await rig.Rotation.TickAsync(ct);
            waiting.IsSuccess.Should().BeTrue(waiting.Error?.Message);
            rig.Gateway.MemberRemoveCalls.Should().HaveCount(1);
            rig.Driver.Removed.Should().HaveCount(1);
            phases.Should().BeEmpty();
        }

        // При полном восстановлении активной замены (до удаления старых ключей —
        // tombstone + used) пишется done, новый кандидат не начинается.
        using (var rig = NewRecoveredRig())
        {
            const string oldName = "etcd-node-00a3-0000000000000009";
            const string oldId = "0000000000000009";
            rig.Gateway.Store[EtcdDomainKeys.UsedNameKey(oldName)] = oldId;
            rig.Gateway.Store[EtcdDomainKeys.StateKey(oldId)] = $"\"{ManagedNodeStates.Removing}\"";
            rig.Gateway.Store[EtcdDomainKeys.PlacedOnKey(oldId)] = "\"local\"";
            rig.Gateway.Store[EtcdDomainKeys.NodeServerCertKey(oldName)] = CertJson(ValidCertPem);
            (await rig.Membership.HasActiveReplacementAsync(ct)).Value.Should().BeTrue();
            // Второй managed-узел очереди ещё кандидат (отпечаток расходится) —
            // не должен блокировать done активной замены и не должен стартовать.
            rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(2)] =
                ApiJson(SingleActionRig.Name(2), "0000111122223333");

            var phases = new List<(string Op, string Phase, string Payload)>();
            rig.Journal.PhaseWritten += e => phases.Add((
                e.Op, e.Phase,
                rig.Gateway.Store.TryGetValue(EtcdWorkJournal.Key, out var payload) ? payload : ""));

            var done = await rig.Rotation.TickAsync(ct);
            done.IsSuccess.Should().BeTrue(done.Error?.Message);
            rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
            phases.Should().ContainSingle(p => p.Op == "cert-rotation" && p.Phase == "done")
                .Which.Payload.Should().Contain("\"op\":\"cert-rotation\"")
                .And.Contain("\"phase\":\"done\"")
                .And.NotContain(ValidCertPem);
            phases.Should().NotContain(p => p.Op == "cert-rotation" && p.Phase == "start");
        }

        // Нет кандидата и нет активной замены → Success без мутаций и записи журнала.
        using (var rig = NewRecoveredRig())
        {
            var idle = await rig.Rotation.TickAsync(ct);
            idle.IsSuccess.Should().BeTrue(idle.Error?.Message);
            rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
            rig.Driver.Removed.Should().BeEmpty();
            rig.Gateway.Store.ContainsKey(EtcdWorkJournal.Key).Should().BeFalse();
        }

        // Отказ чтения фактов → Result.Failed без исключения.
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.FailedPrefixes.Add(EtcdDomainKeys.NodesPrefix);
            var failed = await rig.Rotation.TickAsync(ct);
            failed.IsSuccess.Should().BeFalse();
            rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task TickAsync_ActiveReplacementDone_IsNotBlockedByConsumedBudget()
    {
        var ct = TestContext.Current.CancellationToken;
        using var rig = NewRecoveredRig();
        const string oldName = "etcd-node-00a3-0000000000000009";
        const string oldId = "0000000000000009";
        rig.Gateway.Store[EtcdDomainKeys.UsedNameKey(oldName)] = oldId;
        rig.Gateway.Store[EtcdDomainKeys.StateKey(oldId)] = $"\"{ManagedNodeStates.Removing}\"";
        rig.Gateway.Store[EtcdDomainKeys.PlacedOnKey(oldId)] = "\"local\"";
        rig.Gateway.Store[EtcdDomainKeys.NodeServerCertKey(oldName)] = CertJson(ValidCertPem);
        // Приоритет (2) (состав/воркеры) уже списал бюджет etcdnode в этом тике.
        rig.Budget.TryConsume("etcdnode").Should().BeTrue();
        var phases = new List<(string Op, string Phase)>();
        rig.Journal.PhaseWritten += e => phases.Add((e.Op, e.Phase));

        var done = await rig.Rotation.TickAsync(ct);

        done.IsSuccess.Should().BeTrue(done.Error?.Message);
        phases.Should().ContainSingle(p => p.Op == "cert-rotation" && p.Phase == "done");
        rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task LeaderCandidate_TransfersLeaderToMinCreatedRevision_WithoutReplacing()
    {
        var ct = TestContext.Current.CancellationToken;
        using var rig = NewRecoveredRig();
        // Managed Name(1) (member id 2, CreatedRevision 10) — текущий лидер etcd и первый кандидат.
        rig.Gateway.LeaderId = 2;
        rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(1)] =
            ApiJson(SingleActionRig.Name(1), "0000deadbeef");
        var phases = new List<(string Op, string Phase)>();
        rig.Journal.PhaseWritten += e => phases.Add((e.Op, e.Phase));

        var tick = await rig.Rotation.TickAsync(ct);

        tick.IsSuccess.Should().BeTrue(tick.Error?.Message);
        // Цель — здоровый голосующий managed-узел с минимальным CreatedRevision (Name(2), id 3), не лидер.
        rig.Gateway.MoveLeaderCalls.Should().ContainSingle()
            .Which.Should().Be((EtcdDomainKeys.LocalEndpoint, 3UL));
        rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
        rig.Driver.Removed.Should().BeEmpty();
        phases.Should().BeEmpty("move-leader must finish the tick without cert-rotation/start");
        rig.Gateway.Store.ContainsKey(EtcdWorkJournal.Key).Should().BeFalse();
    }

    [Fact]
    public async Task LeaderCandidate_NoHealthyTarget_RetriesWithoutMutation()
    {
        var ct = TestContext.Current.CancellationToken;
        using var rig = NewRecoveredRig();
        rig.Gateway.LeaderId = 2;
        rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(1)] =
            ApiJson(SingleActionRig.Name(1), "0000deadbeef");
        // Оба голосующих RUNNING managed-узла не отвечают на /v3/maintenance/status:
        // отказ пробы адресата, а не отсев по state/learner/активной замене.
        rig.Gateway.FailedStatusEndpoints.Add($"http://{SingleActionRig.Name(2)}:2379");
        rig.Gateway.FailedStatusEndpoints.Add($"http://{SingleActionRig.Name(3)}:2379");
        var phases = new List<(string Op, string Phase)>();
        rig.Journal.PhaseWritten += e => phases.Add((e.Op, e.Phase));

        var tick = await rig.Rotation.TickAsync(ct);

        tick.IsSuccess.Should().BeTrue(tick.Error?.Message);
        rig.Gateway.StatusProbeCalls.Should().Contain($"http://{SingleActionRig.Name(2)}:2379",
            "a voting RUNNING candidate must actually be probed via /v3/maintenance/status");
        rig.Gateway.StatusProbeCalls.Should().Contain($"http://{SingleActionRig.Name(3)}:2379",
            "the next candidate must also be probed after the first probe fails");
        rig.Gateway.MoveLeaderCalls.Should().BeEmpty();
        rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
        rig.Driver.Removed.Should().BeEmpty();
        phases.Should().BeEmpty();
        rig.Gateway.Store.ContainsKey(EtcdWorkJournal.Key).Should().BeFalse();

        // Повтор на следующем тике после появления здорового адресата (Name(2)):
        // Name(3) по-прежнему не отвечает на пробу и не выбирается.
        rig.Gateway.FailedStatusEndpoints.Remove($"http://{SingleActionRig.Name(2)}:2379");
        rig.Budget.Reset();
        var retry = await rig.Rotation.TickAsync(ct);
        retry.IsSuccess.Should().BeTrue(retry.Error?.Message);
        rig.Gateway.StatusProbeCalls.Should().Contain($"http://{SingleActionRig.Name(3)}:2379");
        rig.Gateway.MoveLeaderCalls.Should().ContainSingle()
            .Which.Should().Be((EtcdDomainKeys.LocalEndpoint, 3UL));
        rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
        phases.Should().BeEmpty();
    }

    [Fact]
    public async Task LeaderCandidate_MoveLeaderFails_NoReplacement()
    {
        var ct = TestContext.Current.CancellationToken;
        using var rig = NewRecoveredRig();
        rig.Gateway.LeaderId = 2;
        rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(1)] =
            ApiJson(SingleActionRig.Name(1), "0000deadbeef");
        rig.Gateway.OnMoveLeader = (_, _, _) => Task.FromResult(
            Result.Failed(new IOException("move-leader transient failure client_ca_key_pem=SECRET")));
        var phases = new List<(string Op, string Phase)>();
        rig.Journal.PhaseWritten += e => phases.Add((e.Op, e.Phase));

        var tick = await rig.Rotation.TickAsync(ct);

        tick.IsSuccess.Should().BeTrue(tick.Error?.Message);
        tick.Error.Should().BeNull("move-leader failure is retried without failing the tick");
        rig.Logger.Entries.Should().OnlyContain(e => e.Exception == null,
            "the exception text must not be passed to the logger");
        rig.Logger.Entries.Select(e => e.Message).Should().Contain(m => m.Contains("move-leader-failed"),
            "the fixed reason without exception text must be logged");
        rig.Logger.Entries.Select(e => e.Message).Should().NotContain(m =>
                m.Contains("SECRET", StringComparison.Ordinal)
                || m.Contains("client_ca_key_pem", StringComparison.Ordinal),
            "secret material from the exception must never reach the log");
        rig.Gateway.MoveLeaderCalls.Should().ContainSingle()
            .Which.Should().Be((EtcdDomainKeys.LocalEndpoint, 3UL));
        rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
        rig.Driver.Removed.Should().BeEmpty();
        phases.Should().BeEmpty();
        rig.Gateway.Store.ContainsKey(EtcdWorkJournal.Key).Should().BeFalse();
    }

    [Fact]
    public async Task NonLeaderCandidate_ReplacesWithoutMoveLeader()
    {
        var ct = TestContext.Current.CancellationToken;
        using var rig = NewRecoveredRig();
        rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(2)] =
            ApiJson(SingleActionRig.Name(2), "0000deadbeef");
        var phases = new List<(string Op, string Phase)>();
        rig.Journal.PhaseWritten += e => phases.Add((e.Op, e.Phase));

        var tick = await rig.Rotation.TickAsync(ct);

        tick.IsSuccess.Should().BeTrue(tick.Error?.Message);
        rig.Gateway.MoveLeaderCalls.Should().BeEmpty();
        rig.Gateway.MemberRemoveCalls.Should().ContainSingle()
            .Which.Should().Be((SingleActionRig.LeaderUrl, 3UL));
        phases.Should().ContainSingle(p => p.Op == "cert-rotation" && p.Phase == "start");
    }

    private static RotationRig NewRecoveredRig(int managedCount = 3, bool includeExternal = true)
    {
        var gateway = new RotationEtcdGateway();
        var driver = new RotationEtcdNodeDriver();
        var health = new RotationHealthHandler();
        var neighbor = new EtcdNodeNeighborClient(health);
        gateway.LeaderId = 1;
        if (includeExternal)
            gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= managedCount; k++)
        {
            var name = SingleActionRig.Name(k);
            var nodeId = SingleActionRig.NodeId(k);
            gateway.Members.Add(new EtcdMember(
                (ulong)(k + 1), name, [$"http://{name}:2380"], [$"http://{name}:2379"], false));
            gateway.Store[EtcdDomainKeys.StateKey(nodeId)] = $"\"{ManagedNodeStates.Running}\"";
            gateway.Store[EtcdDomainKeys.PlacedOnKey(nodeId)] = "\"local\"";
            gateway.Store[EtcdDomainKeys.UsedNameKey(name)] = nodeId;
            gateway.ModRevisions[EtcdDomainKeys.UsedNameKey(name)] = (ulong)(k * 10);
            gateway.Store[EtcdDomainKeys.NodeServerCertKey(name)] = CertJson(ValidCertPem);
            gateway.Store[EtcdDomainKeys.ApiPrefix + name] = ApiJson(name, ValidThumb);
            driver.Objects.Add(name);
            driver.Objects.Add(name + "-data");
            driver.Objects.Add(name + "-snapshots");
            driver.RunningNodeIds.Add(nodeId);
        }
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(managedCount, 1);
        var options = SingleActionRig.Options();
        var journal = new EtcdWorkJournal(gateway, [SingleActionRig.Endpoint]);
        var provisioner = new EtcdNodeProvisioner(driver, gateway, options);
        var membershipJournal = new EtcdWorkJournal(gateway, [SingleActionRig.Endpoint]);
        var claims = new ClaimStore(
            "/etcd", [SingleActionRig.Endpoint], gateway, TimeProvider.System, instanceId: "unit-rig");
        var membership = new MembershipProcess(
            gateway, [SingleActionRig.Endpoint], membershipJournal, driver, provisioner,
            claims, options, new SingleActionPasswordDelivery());
        var budget = new WorkerReconcileBudget();
        var logger = new CapturingRotationLogger();
        var rotation = new NodeCertRotationProcess(
            gateway, [SingleActionRig.Endpoint], options, driver, neighbor, membership,
            journal, budget, logger);
        return new RotationRig(gateway, driver, health, neighbor, membership, journal, budget, rotation, logger);
    }

    // Приоритет (2) над (3) (arch/etcdnode/08-operability.md §1): пока состав
    // не завершён (config.Nodes != managed.Count, PROVISIONING/REMOVING,
    // незавершённый /etcd/work), новая ротация не стартует.
    [Fact]
    public async Task TickAsync_DefersNewRotationWhileCompositionPending()
    {
        var ct = TestContext.Current.CancellationToken;

        // 1. Недобор состава: config.Nodes > managed.Count.
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(2)] =
                ApiJson(SingleActionRig.Name(2), "0000111122223333");
            rig.Gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(4, 1);
            await AssertDeferredAsync(rig, ct);
        }

        // 2. PROVISIONING узла состава.
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(2)] =
                ApiJson(SingleActionRig.Name(2), "0000111122223333");
            rig.Gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(3))] =
                $"\"{ManagedNodeStates.Provisioning}\"";
            await AssertDeferredAsync(rig, ct);
        }

        // 3. Незавершённая операция состава в /etcd/work.
        using (var rig = NewRecoveredRig())
        {
            rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(2)] =
                ApiJson(SingleActionRig.Name(2), "0000111122223333");
            rig.Gateway.Store[EtcdWorkJournal.Key] =
                """{"op":"membership","phase":"add-learner","updated_unix":1,"instance":"unit-rig"}""";
            await AssertDeferredAsync(rig, ct);
        }

        // Завершённый /etcd/work (done) и фаза cleanup-orphans (A6 пишется без
        // последующего done, когда состав уже сошёлся) не блокируют ротацию.
        foreach (var phase in new[] { "done", "cleanup-orphans" })
        {
            using var rig = NewRecoveredRig();
            rig.Gateway.Store[EtcdDomainKeys.ApiPrefix + SingleActionRig.Name(2)] =
                ApiJson(SingleActionRig.Name(2), "0000111122223333");
            rig.Gateway.Store[EtcdWorkJournal.Key] =
                $$"""{"op":"membership","phase":"{{phase}}","updated_unix":1,"instance":"unit-rig"}""";
            var tick = await rig.Rotation.TickAsync(ct);
            tick.IsSuccess.Should().BeTrue(tick.Error?.Message);
            rig.Gateway.MemberRemoveCalls.Should().ContainSingle();
        }
    }

    private static async Task AssertDeferredAsync(RotationRig rig, CancellationToken ct)
    {
        var phases = new List<(string Op, string Phase)>();
        rig.Journal.PhaseWritten += e => phases.Add((e.Op, e.Phase));
        var tick = await rig.Rotation.TickAsync(ct);

        tick.IsSuccess.Should().BeTrue(tick.Error?.Message);
        phases.Should().BeEmpty("новая ротация не стартует при незавершённом составе");
        rig.Budget.IsConsumed("etcdnode").Should().BeFalse();
        rig.Gateway.MemberRemoveCalls.Should().BeEmpty();
        rig.Driver.Removed.Should().BeEmpty();
    }

    private static async Task AssertNotRecoveredAsync(
        NodeCertRotationProcess rotation, CancellationToken ct)
    {
        var recovered = await rotation.IsRecoveredAsync(ct);
        recovered.IsSuccess.Should().BeTrue(recovered.Error?.Message);
        recovered.Value.Should().BeFalse();
    }

    private static string CertJson(string certPem)
        => ApiTlsJson.SerializeWorkerServer(
            new ApiTlsWorkerServerMaterial(certPem, "unit-key", 1, "etcdnode"));

    private static string ApiJson(string name, string thumbprint)
        => $$"""{"url":"https://{{name}}:8080","instance":"{{name}}","since_unix":1,"cert_thumbprint":"{{thumbprint}}"}""";

    private sealed record RotationRig(
        RotationEtcdGateway Gateway,
        RotationEtcdNodeDriver Driver,
        RotationHealthHandler Health,
        EtcdNodeNeighborClient Neighbor,
        MembershipProcess Membership,
        EtcdWorkJournal Journal,
        WorkerReconcileBudget Budget,
        NodeCertRotationProcess Rotation,
        CapturingRotationLogger Logger) : IDisposable
    {
        public void Dispose() => Neighbor.Dispose();
    }

    // Перехватчик логов процесса ротации: проверяет, что текст исключений
    // с секретным материалом не попадает ни в сообщение, ни в исключение лога.
    private sealed class CapturingRotationLogger : ILogger<NodeCertRotationProcess>
    {
        public List<(string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((formatter(state, exception), exception));
    }

    private sealed class RotationHealthHandler : HttpMessageHandler
    {
        public string? FailForName { get; set; }
        public List<string> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add(request.RequestUri!.ToString());
            var failed = FailForName is { } name
                && string.Equals(request.RequestUri.Host, name, StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(
                failed ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK));
        }
    }

    // Обёртка над SingleActionEtcdGateway: добавляет управляемые ModRevision
    // (CreatedRevision) записей /etcd/nodes/used/<name> для детерминированного порядка.
    private sealed class RotationEtcdGateway : IEtcdGateway
    {
        private readonly SingleActionEtcdGateway _inner = new();

        public RotationEtcdGateway()
        {
            Store.Clear();
        }

        public Dictionary<string, string> Store => _inner.Store;
        public List<EtcdMember> Members => _inner.Members;
        public ulong? LeaderId { get => _inner.LeaderId; set => _inner.LeaderId = value; }
        public HashSet<string> GetFailedKeys => _inner.GetFailedKeys;
        public List<(string Endpoint, ulong MemberId)> MemberRemoveCalls => _inner.MemberRemoveCalls;
        public Dictionary<string, ulong> ModRevisions { get; } = [];
        public HashSet<string> FailedPrefixes { get; } = [];
        public List<(string Endpoint, ulong MemberId)> MoveLeaderCalls { get; } = [];
        public Func<string, ulong, CancellationToken, Task<Result>>? OnMoveLeader { get; set; }
        public HashSet<string> FailedStatusEndpoints { get; } = [];
        public List<string> StatusProbeCalls { get; } = [];

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => FailedPrefixes.Contains(prefix)
                ? Task.FromResult(Result<IReadOnlyList<Kv>>.Failed(new IOException("etcd range unavailable")))
                : Task.FromResult(Result<IReadOnlyList<Kv>>.Success((IReadOnlyList<Kv>)Store
                .Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new Kv(p.Key, p.Value,
                    ModRevisions.TryGetValue(p.Key, out var rev) ? rev : 1))
                .ToList()));

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => _inner.GetAsync(endpoint, key, ct);
        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
            => _inner.PutAsync(endpoint, key, value, lease, ct);
        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => _inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);
        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
            => _inner.TxnAsync(endpoint, req, ct);
        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => _inner.LeaseGrantAsync(endpoint, ttlSec, ct);
        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => _inner.LeaseRevokeAsync(endpoint, lease, ct);
        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => _inner.LeaseKeepaliveAsync(endpoint, lease, ct);
        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => _inner.SnapshotSaveAsync(endpoint, ct);
        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        {
            StatusProbeCalls.Add(endpoint);
            return FailedStatusEndpoints.Contains(endpoint)
                ? Task.FromResult(Result<EtcdStatusPayload>.Failed(new IOException("etcd status unavailable")))
                : _inner.StatusAsync(endpoint, ct);
        }
        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => _inner.MemberListAsync(endpoint, ct);
        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
            => _inner.MemberAddAsync(endpoint, peerUrls, isLearner, name, ct);
        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => _inner.MemberRemoveAsync(endpoint, memberId, ct);
        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
            => _inner.MemberPromoteAsync(endpoint, memberId, ct);
        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => _inner.AlarmAsync(endpoint, ct);
        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => _inner.CompactAsync(endpoint, revision, ct);
        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => _inner.DefragmentAsync(endpoint, ct);

        public async Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
        {
            MoveLeaderCalls.Add((endpoint, targetMemberId));
            return OnMoveLeader is not null
                ? await OnMoveLeader(endpoint, targetMemberId, ct)
                : Result.Success();
        }
    }

    private sealed class RotationEtcdNodeDriver : IEtcdNodeDriver
    {
        public List<string> Objects { get; } = [];
        public List<string> RunningNodeIds { get; } = [];
        public List<(string Name, bool RemoveVolume)> Removed { get; } = [];

        public Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)Objects.ToList()));

        public Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)RunningNodeIds.ToList()));

        public Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct)
        {
            Removed.Add((nodeName, removeVolume));
            Objects.RemoveAll(o => o == nodeName || o.StartsWith(nodeName + "-", StringComparison.Ordinal));
            RunningNodeIds.Remove(SingleActionRig.NodeIdFromName(nodeName));
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)["local"]));
        public Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
            => Task.FromResult(Result.Success());
        public Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result<EtcdNodeInspection?>.Success(new EtcdNodeInspection("local", Running: true)));
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }
}
