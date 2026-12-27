using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Факт наблюдения supervisor за managed-узлом: ProblemSinceUnix —
/// метка ПЕРВОГО наблюдения проблемы члена (health-молчание; null — проблем нет);
/// EnvironmentMissing — диагностика (равно ContainerNotRunning);
/// ContainerNotRunning — положительный факт остановки/отсутствия контейнера;
/// DockerInspectionSucceeded — инспекция docker выполнена (слепой тик не заменяет).</summary>
public sealed record ManagedDeadFact(
    ManagedMember Member, long? ProblemSinceUnix, bool EnvironmentMissing,
    bool ContainerNotRunning = false, bool DockerInspectionSucceeded = false);

/// <summary>Чистые решения доводки состава (arch/etcdnode/05-membership.md).</summary>
public static class MembershipDecisions
{
    /// <summary>Кандидат вывода (arch/etcdnode/processes/a-membership.md A4):
    /// не-лидер с минимальным CreatedRevision (ModRevision записи
    /// /etcd/nodes/used/&lt;name&gt;, самый старый по порядку добавления);
    /// null — кандидата нет (пусто/все — лидер).</summary>
    public static ManagedMember? PickRemoveCandidate(
        IReadOnlyList<ManagedMember> managed, ulong? leaderId)
        => managed
            .Where(m => leaderId is not { } leader || m.Member.Id != leader)
            .OrderBy(m => m.CreatedRevision)
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>Кворум-гвард remove: после вывода останется ≥ 3 членов.</summary>
    public static bool QuorumRemoveGuard(int totalMembersAfterRemove)
        => totalMembersAfterRemove >= 3;

    /// <summary>Начатая замена по факту ключей /etcd/nodes/ и реестра
    /// /etcd/nodes/used/: tombstone REMOVING или PROVISIONING (включая запись
    /// used с NodeId такого узла). Пока замена не доиграна, новую структурную
    /// операцию не начинаем (arch/etcdnode/08-operability.md §1,
    /// processes/a-membership.md A2/A5/A6).</summary>
    public static bool HasInProgressReplacement(
        IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes,
        IReadOnlyList<EtcdNodesParser.UsedName> used)
        => nodes.Any(n => n.State is ManagedNodeStates.Removing or ManagedNodeStates.Provisioning);

    /// <summary>Детект полной замены члена (Q1-a, arch/etcdnode/05-membership.md):
    /// успешная инспекция + положительно остановленный/отсутствующий контейнер
    /// (немедленно) ИЛИ running с health-молчанием ≥ NodeDeadSec; известный лидер
    /// и не-лидер. Слепая инспекция и неопределённый лидер — кандидата нет;
    /// из кандидатов — минимальный CreatedRevision.</summary>
    public static ManagedMember? DetectDeadReplacement(
        IReadOnlyList<ManagedDeadFact> facts, int nodeDeadSec, ulong? leaderId, long nowUnix)
        => facts
            .Where(f => f.ProblemSinceUnix is { } since
                        && f.DockerInspectionSucceeded
                        && (f.ContainerNotRunning || nowUnix - since >= nodeDeadSec)
                        && leaderId is { } leader
                        && f.Member.Member.Id != leader)
            .OrderBy(f => f.Member.CreatedRevision)
            .ThenBy(f => f.Member.Name, StringComparer.Ordinal)
            .FirstOrDefault()?.Member;
}
