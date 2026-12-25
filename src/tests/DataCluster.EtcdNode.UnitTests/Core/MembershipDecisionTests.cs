using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Core;

// Юнит-тесты решений по членству: выбор кандидата на удаление
// (PickRemoveCandidate), кворум-предохранитель (QuorumRemoveGuard)
// и детект полной замены (DetectDeadReplacement).
public class MembershipDecisionTests
{
    // Фиксированное «сейчас» для детерминированных проверок порогов.
    private const long NowUnix = 1_000_000;

    // Хелпер: managed-член с полным именем и CreatedRevision по <n>; name=null = unstarted-член.
    private static ManagedMember Member(int k, ulong id, string? name) =>
        new(EtcdNodeName.Format(0x00a3, (ulong)k), k.ToString("x16"), (ulong)k,
            new EtcdMember(id, name, [$"http://m{id}:2380"], [$"http://m{id}:2379"]));

    // Хелпер: факт замены с явными полями docker-факта и диагностики.
    private static ManagedDeadFact DeadFact(
        ManagedMember member, long? ProblemSinceUnix, bool EnvironmentMissing,
        bool ContainerNotRunning = false, bool DockerInspectionSucceeded = true) =>
        new(member, ProblemSinceUnix, EnvironmentMissing, ContainerNotRunning, DockerInspectionSucceeded);

    // --- PickRemoveCandidate ---

    [Fact]
    public void PickRemoveCandidate_EmptyManaged_ReturnsNull()
    {
        // Arrange — управляемых членов нет
        var managed = Array.Empty<ManagedMember>();

        // Act
        var candidate = MembershipDecisions.PickRemoveCandidate(managed, leaderId: null);

        // Assert — кандидата нет
        candidate.Should().BeNull();
    }

    [Fact]
    public void PickRemoveCandidate_SingleMemberIsLeader_ReturnsNull()
    {
        // Arrange — единственный управляемый член и есть лидер
        var leader = Member(1, 42, "m42");

        // Act
        var candidate = MembershipDecisions.PickRemoveCandidate([leader], leaderId: 42);

        // Assert — удалять некого: все управляемые — лидер
        candidate.Should().BeNull();
    }

    [Fact]
    public void PickRemoveCandidate_LeaderIsK1_ReturnsK3()
    {
        // Arrange — k=1 лидер, k=3 обычный член
        var k1 = Member(1, 42, "m42");
        var k3 = Member(3, 44, "m44");

        // Act
        var candidate = MembershipDecisions.PickRemoveCandidate([k1, k3], leaderId: 42);

        // Assert — не-лидер в контуре один
        candidate.Should().BeSameAs(k3);
    }

    [Fact]
    public void PickRemoveCandidate_NoLeader_ReturnsOldestK()
    {
        // Arrange — лидер не известен (null)
        var k1 = Member(1, 42, "m42");
        var k3 = Member(3, 44, "m44");

        // Act
        var candidate = MembershipDecisions.PickRemoveCandidate([k3, k1], leaderId: null);

        // Assert — без лидера берём старейший (минимальный) K
        candidate.Should().BeSameAs(k1);
    }

    // --- QuorumRemoveGuard ---

    [Fact]
    public void QuorumRemoveGuard_ThreeMembersAfterRemove_Allowed()
    {
        // Act + Assert — 3 члена после удаления: кворум сохраняется
        MembershipDecisions.QuorumRemoveGuard(totalMembersAfterRemove: 3).Should().BeTrue();
    }

    [Fact]
    public void QuorumRemoveGuard_TwoMembersAfterRemove_Denied()
    {
        // Act + Assert — 2 члена после удаления: кворума нет, удаление запрещено
        MembershipDecisions.QuorumRemoveGuard(totalMembersAfterRemove: 2).Should().BeFalse();
    }

    // --- DetectDeadReplacement ---

    [Fact]
    public void DetectDeadReplacement_ProblemYoungerThanThreshold_ReturnsNull()
    {
        // Arrange — running+health-молчание 299 с назад при пороге 300 с
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 299, EnvironmentMissing: false,
            ContainerNotRunning: false, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — порог не истёк
        candidate.Should().BeNull();
    }

    [Fact]
    public void DetectDeadReplacement_UnstartedMemberYoungerThanThreshold_ReturnsNull()
    {
        // Arrange — unstarted-член (Name=null) с проблемой 299 с назад при пороге 300 с
        var k1 = Member(1, 42, name: null);
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 299, EnvironmentMissing: false,
            ContainerNotRunning: false, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — кейс порога для unstarted-члена идентичен обычному
        candidate.Should().BeNull();
    }

    [Fact]
    public void DetectDeadReplacement_ProblemAtThreshold_ReturnsCandidate()
    {
        // Arrange — running+health-молчание ровно 300 с назад, успешная инспекция, не лидер
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 300, EnvironmentMissing: false,
            ContainerNotRunning: false, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — порог истёк, контейнер running: кандидат на замену
        candidate.Should().BeSameAs(k1);
    }

    [Fact]
    public void DetectDeadReplacement_NoProblemSince_ReturnsNull()
    {
        // Arrange — момент возникновения проблемы неизвестен (остановленный контейнер)
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: null, EnvironmentMissing: true,
            ContainerNotRunning: true, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — без фиксации момента проблемы замена не детектится
        candidate.Should().BeNull();
    }

    [Fact]
    public void DetectDeadReplacement_RunningHealthSilenceBeforeThreshold_ReturnsNull()
    {
        // Arrange — running-контейнер, health-молчание 299 с назад до порога
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 299, EnvironmentMissing: false,
            ContainerNotRunning: false, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — живой контейнер до порога не кандидат
        candidate.Should().BeNull();
    }

    [Fact]
    public void DetectDeadReplacement_CandidateIsLeader_ReturnsNull()
    {
        // Arrange — остановленный член с истёкшим порогом, но он лидер контура
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 300, EnvironmentMissing: true,
            ContainerNotRunning: true, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 42, nowUnix: NowUnix);

        // Assert — лидера не заменяем
        candidate.Should().BeNull();
    }

    [Fact]
    public void DetectDeadReplacement_MultipleCandidates_ReturnsMinimalK()
    {
        // Arrange — два остановленных кандидата (k=5 и k=2), лидер — внешний член (id 99)
        var k5 = Member(5, 45, "m45");
        var k2 = Member(2, 43, "m43");
        var facts = new[]
        {
            DeadFact(k5, ProblemSinceUnix: NowUnix - 300, EnvironmentMissing: true,
                ContainerNotRunning: true, DockerInspectionSucceeded: true),
            DeadFact(k2, ProblemSinceUnix: NowUnix - 400, EnvironmentMissing: true,
                ContainerNotRunning: true, DockerInspectionSucceeded: true),
        };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — из кандидатов берём минимальный K
        candidate.Should().BeSameAs(k2);
    }

    // --- Новые случаи Q1-a (N22/N30) ---

    [Fact]
    public void DetectDeadReplacement_StoppedContainerYoungerThanThreshold_ReturnsCandidate()
    {
        // Arrange — положительно остановленный контейнер 1 с назад (порог 300 с)
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 1, EnvironmentMissing: true,
            ContainerNotRunning: true, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — немедленная замена без ожидания NodeDeadSec
        candidate.Should().BeSameAs(k1);
    }

    [Fact]
    public void DetectDeadReplacement_BlindInspectionOlderThanThreshold_ReturnsNull()
    {
        // Arrange — порог истёк, но инспекция docker провалена (слепой тик)
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 300, EnvironmentMissing: true,
            ContainerNotRunning: true, DockerInspectionSucceeded: false) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — вслепую замену не запускаем
        candidate.Should().BeNull();
    }

    [Fact]
    public void DetectDeadReplacement_RunningHealthSilenceAfterThreshold_ReturnsCandidate()
    {
        // Arrange — running-контейнер, health-молчание 300 с назад, инспекция успешна
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 300, EnvironmentMissing: false,
            ContainerNotRunning: false, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: 99, nowUnix: NowUnix);

        // Assert — порог истёк: кандидат на замену
        candidate.Should().BeSameAs(k1);
    }

    [Fact]
    public void DetectDeadReplacement_LeaderUndefined_ReturnsNull()
    {
        // Arrange — остановленный член с истёкшим порогом, но лидер не определён
        var k1 = Member(1, 42, "m42");
        var facts = new[] { DeadFact(k1, ProblemSinceUnix: NowUnix - 300, EnvironmentMissing: true,
            ContainerNotRunning: true, DockerInspectionSucceeded: true) };

        // Act
        var candidate = MembershipDecisions.DetectDeadReplacement(facts, nodeDeadSec: 300, leaderId: null, nowUnix: NowUnix);

        // Assert — без известного лидера замену не запускаем (кворум-гвард)
        candidate.Should().BeNull();
    }
}
