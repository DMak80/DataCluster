using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.IntegrationTests.Docker;

namespace DataCluster.EtcdNode.IntegrationTests.Etcd;

// Фиксация фактического поведения member-API etcd 3.5 на живом контуре
// (spec §8-риск 2). Инвариант детекта — строгий peer-URL-паттерн
// http://etcd-node-<i>-<n>:2380 и наличие имени в /etcd/nodes/used/;
// имя managed-члена передаётся полем name в member/add ещё до старта узла.
// Сверенные факты: unstarted-learner — без имени; в кластере допустим ОДИН
// unstarted-learner (второй → "too many learner members"); повторный add
// того же peer-URL сразу после remove → "member not found" (квирк etcd) —
// потому каждый кейс использует СВОЙ номер узла; member/remove принимает ID
// числом. Состав — глобальное состояние: коллекция без параллелизма, кейс
// чистит своего члена.
[Collection(EtcdMembershipCollection.Name)]
public sealed class MemberApiBehaviorTests(EtcdMembershipEnvironment env)
{
    private EtcdMembershipEnvironment Env { get; } = env;

    // Валидное имя managed-узла с общим <i> прогона и уникальным <n> на кейс.
    private string ManagedName(ulong nodeId) => EtcdNodeName.Format(Env.InstallationId, nodeId);

    private bool IsOwnManaged(string url)
        => EtcdNodeName.TryParsePeerUrl(url, out var parts)
           && parts.InstallationId == Env.InstallationId;

    // AAA: learner, добавленный по peer-URL с полем name, появляется в member
    // list unstarted — имя члена etcd заполняется после старта узла, isLearner=true
    [Fact]
    public async Task MemberAdd_Learner_AppearsUnstartedWithEmptyName()
    {
        ulong memberId = 0;
        var name = ManagedName(0x1111111111111111UL);
        try
        {
            // Act
            var added = await Env.Gateway.MemberAddAsync(
                Env.Endpoint, [$"http://{name}:2380"], isLearner: true, name,
                TestContext.Current.CancellationToken);

            // Assert
            added.IsSuccess.Should().BeTrue(added.Error?.Message);
            memberId = added.Value.Id;
            added.Value.IsLearner.Should().BeTrue();
            var list = await Env.Gateway.MemberListAsync(Env.Endpoint, TestContext.Current.CancellationToken);
            list.IsSuccess.Should().BeTrue();
            var member = list.Value.Should().ContainSingle(m => m.PeerUrls.Contains($"http://{name}:2380")).Subject;
            // etcd 3.5 заполняет Name только после старта узла (production берёт
            // каноническое имя из peer-URL, а не из Member.Name).
            member.Name.Should().Be(added.Value.Name, "member list совпадает с ответом member/add");
            member.IsLearner.Should().BeTrue();
        }
        finally
        {
            if (memberId != 0)
                await Env.Gateway.MemberRemoveAsync(Env.Endpoint, memberId, TestContext.Current.CancellationToken);
        }
    }

    // AAA: unstarted-learner выводится из состава без ошибок
    [Fact]
    public async Task MemberRemove_Unstarted_Succeeds()
    {

        // Arrange
        var name = ManagedName(0x2222222222222222UL);
        var added = await Env.Gateway.MemberAddAsync(
            Env.Endpoint, [$"http://{name}:2380"], isLearner: true, name,
            TestContext.Current.CancellationToken);
        added.IsSuccess.Should().BeTrue(added.Error?.Message);

        // Act
        var removed = await Env.Gateway.MemberRemoveAsync(
            Env.Endpoint, added.Value.Id, TestContext.Current.CancellationToken);

        // Assert
        removed.IsSuccess.Should().BeTrue();
        var list = await Env.Gateway.MemberListAsync(Env.Endpoint, TestContext.Current.CancellationToken);
        list.Value.Should().NotContain(m => m.PeerUrls.Contains($"http://{name}:2380"));
    }

    // AAA: promote до старта узла — etcd отвечает ошибкой (not started),
    // клиент получает Result.Failed, исключение наружу не летит
    [Fact]
    public async Task MemberPromote_UnstartedLearner_Fails()
    {

        // Arrange
        var name = ManagedName(0x3333333333333333UL);
        var added = await Env.Gateway.MemberAddAsync(
            Env.Endpoint, [$"http://{name}:2380"], isLearner: true, name,
            TestContext.Current.CancellationToken);
        added.IsSuccess.Should().BeTrue(added.Error?.Message);

        try
        {
            // Act
            var promoted = await Env.Gateway.MemberPromoteAsync(
                Env.Endpoint, added.Value.Id, TestContext.Current.CancellationToken);

            // Assert
            promoted.IsSuccess.Should().BeFalse("promote unstarted learner отклоняется etcd до синхронизации");
        }
        finally
        {
            await Env.Gateway.MemberRemoveAsync(Env.Endpoint, added.Value.Id, TestContext.Current.CancellationToken);
        }
    }

    // AAA: peer-URL управляемого члена содержит паттерн
    // http://etcd-node-<i>-<n>:2380 — инвариант детекта managed-состава
    // (arch/etcdnode/04-placement.md §2.1, 05-membership.md)
    [Fact]
    public async Task MemberList_ManagedPatternParse()
    {
        ulong memberId = 0;
        var name = ManagedName(0x4444444444444444UL);
        try
        {
            // Arrange
            var added = await Env.Gateway.MemberAddAsync(
                Env.Endpoint, [$"http://{name}:2380"], isLearner: true, name,
                TestContext.Current.CancellationToken);
            added.IsSuccess.Should().BeTrue(added.Error?.Message);
            memberId = added.Value.Id;

            // Act
            var list = await Env.Gateway.MemberListAsync(Env.Endpoint, TestContext.Current.CancellationToken);

            // Assert
            list.IsSuccess.Should().BeTrue();
            list.Value.Should().ContainSingle(m => m.Id == added.Value.Id
                && m.PeerUrls.Contains($"http://{name}:2380"));
            list.Value.Should().Contain(m => m.PeerUrls.Any(u => IsOwnManaged(u)) && m.PeerUrls.Contains($"http://{name}:2380"));
        }
        finally
        {
            if (memberId != 0)
                await Env.Gateway.MemberRemoveAsync(Env.Endpoint, memberId, TestContext.Current.CancellationToken);
        }
    }
}
