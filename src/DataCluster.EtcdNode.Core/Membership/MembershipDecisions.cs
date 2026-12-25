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
    /// <summary>Номер нового узла: максимальный существующий + 1 (имена не
    /// переиспользуются, сквозная нумерация); пусто → 1.</summary>
    public static int NextNumber(IReadOnlyList<int> existingNumbers)
        => existingNumbers.Count == 0 ? 1 : existingNumbers.Max() + 1;

    /// <summary>Кандидат вывода (arch/etcdnode/05-membership.md): старейший по номеру НЕ лидер;
    /// null — кандидата нет (пусто/все — лидер).</summary>
    public static ManagedMember? PickRemoveCandidate(
        IReadOnlyList<ManagedMember> managed, ulong? leaderId)
        => managed
            .Where(m => leaderId is not { } leader || m.Member.Id != leader)
            .OrderBy(m => m.K)
            .FirstOrDefault();

    /// <summary>Кворум-гвард remove: после вывода останется ≥ 3 членов.</summary>
    public static bool QuorumRemoveGuard(int totalMembersAfterRemove)
        => totalMembersAfterRemove >= 3;

    /// <summary>Детект полной замены члена (Q1-a, arch/etcdnode/05-membership.md):
    /// успешная инспекция + положительно остановленный/отсутствующий контейнер
    /// (немедленно) ИЛИ running с health-молчанием ≥ NodeDeadSec; известный лидер
    /// и не-лидер. Слепая инспекция и неопределённый лидер — кандидата нет;
    /// из кандидатов берётся минимальный k.</summary>
    public static ManagedMember? DetectDeadReplacement(
        IReadOnlyList<ManagedDeadFact> facts, int nodeDeadSec, ulong? leaderId, long nowUnix)
        => facts
            .Where(f => f.ProblemSinceUnix is { } since
                        && f.DockerInspectionSucceeded
                        && (f.ContainerNotRunning || nowUnix - since >= nodeDeadSec)
                        && leaderId is { } leader
                        && f.Member.Member.Id != leader)
            .OrderBy(f => f.Member.K)
            .FirstOrDefault()?.Member;
}
