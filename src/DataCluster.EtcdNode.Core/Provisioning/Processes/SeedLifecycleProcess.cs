using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

public enum SeedLifecycleState { Observing, WaitingComposition, TransferringLeader, RemovingSelf, Stopping, Stopped }

public sealed record SeedConditionResult(
    bool Met, int DeclaredNodes, EtcdMember? SeedMember,
    IReadOnlyList<ManagedMember> ManagedMembers,
    IReadOnlyDictionary<string, string?> NodeStates, ulong? EtcdLeaderId);

public static class SeedLifecycleRules
{
    public const string SeedPeerUrl = "http://etcd-seed:2380";

    // Точное совпадение peer-URL managed-члена http://etcd-node-<i>-<n>:2380
    // с <i> == эффективный installation ID и наличием <name> в /etcd/nodes/used/
    // (откуда CreatedRevision = Kv.ModRevision).
    public static ManagedMember? ExactManaged(
        EtcdMember member, ushort? installationId, IReadOnlyDictionary<string, ulong> usedRevisions)
        => EtcdContourMembers.TryResolve(member, installationId, usedRevisions, out var managed)
            ? managed
            : null;

    public static EtcdMember? FindSeed(IReadOnlyList<EtcdMember> members)
        => members.FirstOrDefault(m => m.PeerUrls.Contains(SeedPeerUrl, StringComparer.Ordinal));

    // Условие вывода (arch/etcdnode/processes/d-seed-lifecycle.md §1): валидная
    // декларация N>0; лидер etcd есть; ровно N managed-членов по точному
    // peer-URL и /etcd/nodes/used/, все voting; для всех них /etcd/nodes/<n>/state = RUNNING.
    public static SeedConditionResult Evaluate(
        EtcdConfigJson.EtcdConfig? config, ulong? etcdLeaderId,
        IReadOnlyList<EtcdMember> members, IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes,
        IReadOnlyList<EtcdNodesParser.UsedName> used, ushort? installationId)
    {
        var states = nodes.ToDictionary(n => n.NodeId, n => n.State, StringComparer.Ordinal);
        var usedRevisions = used.ToDictionary(u => u.Name, u => u.ModRevision, StringComparer.Ordinal);
        var declared = config is { } c && c.Nodes is > 0 and <= 7 ? c.Nodes : 0;
        var seed = FindSeed(members);
        var managed = new List<ManagedMember>();
        foreach (var m in members)
            if (ExactManaged(m, installationId, usedRevisions) is { } resolved)
                managed.Add(resolved);
        var met = declared > 0 && etcdLeaderId is not null
                  && managed.Count == declared && managed.Select(m => m.NodeId).Distinct().Count() == declared
                  && managed.All(m => !m.Member.IsLearner)
                  && managed.All(m => states.TryGetValue(m.NodeId, out var s) && s == ManagedNodeStates.Running);
        return new SeedConditionResult(met, declared, seed, managed, states, etcdLeaderId);
    }
}

// Автомат вывода seed-узла (arch/etcdnode/processes/d-seed-lifecycle.md):
// состояние только в памяти, etcd-записей нет (свои instances/api держит
// координационный слой); вызывается каждый тик ScanIntervalSec независимо от лидер-клейма
// агента; чтения и move-leader — к своему localhost:2379 (move-leader — seed
// сам лидер etcd), member remove — на клиентский URL лидера etcd
// (arch/etcdnode/05-membership.md §6).
public sealed class SeedLifecycleProcess(
    IEtcdGateway gateway, IContainerSelfStop selfStop, string nodeName,
    string etcdEndpoint = EtcdDomainKeys.LocalEndpoint,
    DataCluster.Shared.Core.Hosting.ILoopProgress? progress = null,
    ushort? installationId = null,
    Func<ushort?>? installationIdProvider = null)
{
    public SeedLifecycleState State { get; private set; } = SeedLifecycleState.Observing;

    // Прогресс-отметка watchdog (ILoopProgress): тик seed делает несколько
    // последовательных etcd/docker-вызовов и проб кандидатов; каждая отметка
    // до/после вызова не даёт ложному self-restart счесть reconcile зависшим
    // (arch/etcdnode/08-operability.md §3).
    private async Task<T> MarkedAsync<T>(Func<Task<T>> call)
    {
        progress?.Mark();
        var result = await call();
        progress?.Mark();
        return result;
    }

    public async Task<SeedLifecycleState> TickAsync(CancellationToken ct)
    {
        if (State == SeedLifecycleState.Stopped) return State;

        // STOPPING: только self-stop; etcd не нужен, повторы идемпотентны.
        if (State == SeedLifecycleState.Stopping)
        {
            var stop = await MarkedAsync(() => selfStop.StopSelfAsync(nodeName, ct));
            if (stop.IsSuccess) State = SeedLifecycleState.Stopped;
            return State;
        }

        // Факты с localhost. Нечитаемый etcd — фактов нет, состояние не меняем.
        var cfgKv = await MarkedAsync(() => gateway.GetAsync(etcdEndpoint, EtcdDomainKeys.ConfigKey, ct));
        if (!cfgKv.IsSuccess) return State;
        var config = cfgKv.Value is { } kv ? EtcdConfigJson.Parse(kv.Value) : null;
        var membersRes = await MarkedAsync(() => gateway.MemberListAsync(etcdEndpoint, ct));
        if (!membersRes.IsSuccess) return State;
        var members = membersRes.Value;

        // Член уже выведен (успешный remove/потерянный ответ/рестарт после remove) — только останов.
        var seedMember = SeedLifecycleRules.FindSeed(members);
        if (seedMember is null)
        {
            State = SeedLifecycleState.Stopping;
            return State;
        }

        var statusRes = await MarkedAsync(() => gateway.StatusAsync(etcdEndpoint, ct));
        var etcdLeaderId = statusRes.IsSuccess ? statusRes.Value?.LeaderMemberId : null;

        // Нет/битая декларация или N=0: WAITING_COMPOSITION/TRANSFERRING_LEADER/
        // REMOVING_SELF при невыполненном условии уходят в WAITING_COMPOSITION,
        // OBSERVING/WAITING_COMPOSITION — в OBSERVING (d-seed-lifecycle.md).
        if (config is null || config.Nodes is <= 0 or > 7)
        {
            State = State is SeedLifecycleState.TransferringLeader or SeedLifecycleState.RemovingSelf
                ? SeedLifecycleState.WaitingComposition
                : SeedLifecycleState.Observing;
            return State;
        }

        var nodesRes = await MarkedAsync(() => gateway.RangeAsync(etcdEndpoint, EtcdDomainKeys.NodesPrefix, ct));
        if (!nodesRes.IsSuccess) return State;
        var nodes = EtcdNodesParser.Parse(nodesRes.Value);
        var used = EtcdNodesParser.ParseUsed(nodesRes.Value);
        var effectiveInstallationId = installationIdProvider?.Invoke() ?? installationId;
        var condition = SeedLifecycleRules.Evaluate(
            config, etcdLeaderId, members, nodes, used, effectiveInstallationId);

        // Декларация входных точек adminpanel (00-etcd-contract.md §6.1,
        // d-seed-lifecycle.md §1–§2): при выполнении условия вывода, ДО
        // TRANSFERRING_LEADER/REMOVING_SELF, записать txn NotExists
        // ADMINPANEL_API__ENDPOINTS__0..N = managed-имена в порядке
        // CreatedRevision из /etcd/nodes/used/ + https://etcd-seed:8080.
        // Источник — used и member list, прочитанные тем же тиком.
        if (condition.Met
            && effectiveInstallationId is { } id
            && State is SeedLifecycleState.WaitingComposition
                or SeedLifecycleState.TransferringLeader
                or SeedLifecycleState.RemovingSelf)
        {
            var endpoints = BuildAdminPanelEndpoints(members, used, id);
            var declared = await MarkedAsync(() => SettingsStore.WriteMissingAsync(
                gateway, etcdEndpoint, endpoints, ct));
            if (!declared.IsSuccess) return State;
        }

        switch (State)
        {
            case SeedLifecycleState.Observing:
                State = SeedLifecycleState.WaitingComposition; // валидная декларация N>0
                return State;

            case SeedLifecycleState.WaitingComposition:
                if (!condition.Met) return State;
                State = IsSeedEtcdLeader(seedMember, etcdLeaderId)
                    ? SeedLifecycleState.TransferringLeader
                    : SeedLifecycleState.RemovingSelf;
                return State;

            case SeedLifecycleState.TransferringLeader:
                if (!condition.Met) { State = SeedLifecycleState.WaitingComposition; return State; }
                if (!IsSeedEtcdLeader(seedMember, etcdLeaderId)) { State = SeedLifecycleState.RemovingSelf; return State; }
                var target = await PickHealthyManagedAsync(condition, ct);
                if (target is null) return State; // все кандидаты нездоровы — повтор тиком, себя не выводим
                var moved = await MarkedAsync(() => gateway.MoveLeaderAsync(etcdEndpoint, target.Member.Id, ct));
                if (!moved.IsSuccess) return State; // неудача/transient — повтор тиком, себя не выводим
                State = SeedLifecycleState.RemovingSelf;
                return State;

            case SeedLifecycleState.RemovingSelf:
                if (!condition.Met) { State = SeedLifecycleState.WaitingComposition; return State; }
                // member remove — мутирующий member-RPC: на клиентский URL лидера
                // etcd (05-membership.md §6), не на localhost. Лидер не определён
                // (нет LeaderMemberId / члена нет в списке / пустой client URL) —
                // transient: остаёмся в REMOVING_SELF, повтор следующим тиком.
                var leaderEndpoint = EtcdLeaderEndpoint.FromMembers(members, etcdLeaderId);
                if (leaderEndpoint is null) return State;
                var removed = await MarkedAsync(() => gateway.MemberRemoveAsync(leaderEndpoint, seedMember.Id, ct));
                if (!removed.IsSuccess)
                {
                    // Ответ мог потеряться — сверяем факт по свежему member list.
                    var after = await MarkedAsync(() => gateway.MemberListAsync(etcdEndpoint, ct));
                    if (after.IsSuccess && SeedLifecycleRules.FindSeed(after.Value) is null)
                    {
                        State = SeedLifecycleState.Stopping;
                        return State;
                    }
                    return State; // член ещё в списке или etcd недоступен — повтор тиком
                }
                State = SeedLifecycleState.Stopping;
                return State;

            default:
                return State;
        }
    }

    private static bool IsSeedEtcdLeader(EtcdMember seed, ulong? etcdLeaderId)
        => etcdLeaderId is { } id && id == seed.Id;

    // Managed-имена в порядке возрастания CreatedRevision (ModRevision записи
    // /etcd/nodes/used/<name>), затем https://etcd-seed:8080 (00 §6.1).
    private static IReadOnlyDictionary<string, string> BuildAdminPanelEndpoints(
        IReadOnlyList<EtcdMember> members,
        IReadOnlyList<EtcdNodesParser.UsedName> used,
        ushort installationId)
    {
        var revisions = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (var u in used)
            revisions.TryAdd(u.Name, u.ModRevision);

        var managed = new List<ManagedMember>();
        foreach (var m in members)
            if (EtcdContourMembers.TryResolve(m, installationId, revisions, out var resolved))
                managed.Add(resolved);

        var ordered = managed
            .OrderBy(m => m.CreatedRevision)
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .ToList();
        var endpoints = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < ordered.Count; i++)
            endpoints[SettingsKeys.ServiceEnv("adminpanel", $"ADMINPANEL_API__ENDPOINTS__{i}")]
                = $"https://{ordered[i].Name}:8080";
        endpoints[SettingsKeys.ServiceEnv("adminpanel", $"ADMINPANEL_API__ENDPOINTS__{ordered.Count}")]
            = "https://etcd-seed:8080";
        return endpoints;
    }

    // Здоровый managed-кандидат: voting, /etcd/nodes/<n>/state=RUNNING, отвечает
    // /v3/maintenance/status; детерминированно — минимальный CreatedRevision.
    private async Task<ManagedMember?> PickHealthyManagedAsync(SeedConditionResult condition, CancellationToken ct)
    {
        foreach (var m in condition.ManagedMembers
                     .OrderBy(x => x.CreatedRevision)
                     .ThenBy(x => x.Name, StringComparer.Ordinal))
        {
            if (m.Member.IsLearner) continue;
            if (!condition.NodeStates.TryGetValue(m.NodeId, out var state) || state != ManagedNodeStates.Running) continue;
            var probe = await MarkedAsync(() => gateway.StatusAsync($"http://{m.Name}:2379", ct));
            if (probe.IsSuccess) return m;
        }
        return null;
    }
}
