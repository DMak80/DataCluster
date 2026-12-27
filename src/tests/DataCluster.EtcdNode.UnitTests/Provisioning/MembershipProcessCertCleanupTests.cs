using System.Globalization;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning.Processes;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Удаление серта managed-узла вместе с ключами ноды и очистка осиротевших
// сертов (arch/etcdnode/00-etcd-contract.md §2, processes/a-membership.md A4/A6,
// processes/l-etcdnode-server-cert.md §4, spec.md §2.5).
public class MembershipProcessCertCleanupTests
{
    [Fact]
    public async Task RemoveOneAsync_CertDeleteFails_LeavesNodeKeysAndCert_ForNextTickRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, membership) = NewOverCountRig();
        var name = SingleActionRig.Name(1);
        var nodeId = SingleActionRig.NodeId(1);
        var certKey = EtcdDomainKeys.NodeServerCertKey(name);
        var stateKey = EtcdDomainKeys.StateKey(nodeId);
        var placedKey = EtcdDomainKeys.PlacedOnKey(nodeId);
        var usedKey = EtcdDomainKeys.UsedNameKey(name);

        gateway.DeleteFailedKeys.Add(certKey);
        var failed = await membership.RemoveOneAsync(ct);

        failed.IsSuccess.Should().BeFalse("cert delete failed — node keys must not be deleted");
        gateway.Store.ContainsKey(certKey).Should().BeTrue();
        gateway.Store.ContainsKey(stateKey).Should().BeTrue();
        gateway.Store.ContainsKey(placedKey).Should().BeTrue();
        gateway.Store.ContainsKey(usedKey).Should().BeTrue();
        gateway.DeleteCalls.Should().Contain(c => c.Key == certKey && !c.Prefix);
        gateway.DeleteCalls.Should().NotContain(c =>
            c.Key == stateKey || c.Key == placedKey || c.Key == usedKey);

        // Повтор следующим тиком после снятия транзиентной ошибки: чистка осиротевших
        // ключей (member уже выведен, managed.Count == config.Nodes) добивает серт и ключи ноды.
        gateway.DeleteFailedKeys.Clear();
        var retry = await membership.TickAsync([], ct);

        retry.IsSuccess.Should().BeTrue(retry.Error?.Message);
        gateway.Store.ContainsKey(certKey).Should().BeFalse();
        gateway.Store.ContainsKey(stateKey).Should().BeFalse();
        gateway.Store.ContainsKey(placedKey).Should().BeFalse();
        gateway.Store.ContainsKey(usedKey).Should().BeFalse();
    }

    [Fact]
    public async Task RemoveOneAsync_CertDeleteSucceeds_DeletesCertBeforeNodeKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, membership) = NewOverCountRig();
        var name = SingleActionRig.Name(1);
        var nodeId = SingleActionRig.NodeId(1);
        var certKey = EtcdDomainKeys.NodeServerCertKey(name);
        var stateKey = EtcdDomainKeys.StateKey(nodeId);
        var placedKey = EtcdDomainKeys.PlacedOnKey(nodeId);
        var usedKey = EtcdDomainKeys.UsedNameKey(name);

        var removed = await membership.RemoveOneAsync(ct);

        removed.IsSuccess.Should().BeTrue(removed.Error?.Message);
        removed.Value.Should().Be(name);
        membership.LastStructuralOp.Should().Be("remove");
        gateway.Store.ContainsKey(certKey).Should().BeFalse();
        gateway.Store.ContainsKey(stateKey).Should().BeFalse();
        gateway.Store.ContainsKey(placedKey).Should().BeFalse();
        gateway.Store.ContainsKey(usedKey).Should().BeFalse();
        var certIndex = gateway.DeleteCalls.FindIndex(c => c.Key == certKey);
        certIndex.Should().BeGreaterThanOrEqualTo(0);
        foreach (var key in new[] { stateKey, placedKey, usedKey })
            gateway.DeleteCalls.FindIndex(c => c.Key == key).Should().BeGreaterThan(certIndex,
                " серт удаляется ДО ключей ноды");
    }

    [Fact]
    public async Task TickAsync_CleanupOrphanKeys_RemovesOwnOrphanCert_KeepsActiveAndForeignCerts()
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, driver, membership) = NewConvergedRig();
        var activeName = SingleActionRig.Name(1);
        var orphanName = EtcdNodeName.Format(SingleActionRig.Install, 0x0000000000000007UL);
        var runningName = EtcdNodeName.Format(SingleActionRig.Install, 0x0000000000000009UL);
        var foreignName = EtcdNodeName.Format(0xbeee, 0x0000000000000007UL);
        var orphanCertKey = EtcdDomainKeys.NodeServerCertKey(orphanName);
        var activeCertKey = EtcdDomainKeys.NodeServerCertKey(activeName);
        var runningCertKey = EtcdDomainKeys.NodeServerCertKey(runningName);
        var foreignCertKey = EtcdDomainKeys.NodeServerCertKey(foreignName);
        gateway.Store[orphanCertKey] = "orphan-cert";
        gateway.Store[activeCertKey] = "active-cert";
        gateway.Store[runningCertKey] = "running-cert";
        gateway.Store[foreignCertKey] = "foreign-cert";
        driver.RunningNodeIds.Add(0x0000000000000009UL.ToString("x16", CultureInfo.InvariantCulture));

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store.ContainsKey(orphanCertKey).Should().BeFalse(
            "сирота своего installation ID без used/member/running-объекта удаляется");
        gateway.DeleteCalls.Should().Contain(c => c.Key == orphanCertKey && !c.Prefix);
        gateway.Store.ContainsKey(activeCertKey).Should().BeTrue("серт активного узла не трогается");
        gateway.Store.ContainsKey(runningCertKey).Should().BeTrue("серт запущенного docker-объекта не трогается");
        gateway.Store.ContainsKey(foreignCertKey).Should().BeTrue("чужой installation ID не трогается");
    }

    [Fact]
    public async Task TickAsync_CleanupOrphanKeys_CertDeleteFails_ReturnsFailedForNextTickRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, _, membership) = NewConvergedRig();
        var orphanName = EtcdNodeName.Format(SingleActionRig.Install, 0x0000000000000007UL);
        var orphanCertKey = EtcdDomainKeys.NodeServerCertKey(orphanName);
        gateway.Store[orphanCertKey] = "orphan-cert";
        gateway.DeleteFailedKeys.Add(orphanCertKey);

        var failed = await membership.TickAsync([], ct);

        failed.IsSuccess.Should().BeFalse("отказ удаления серта — тик Failed для повтора");
        gateway.Store.ContainsKey(orphanCertKey).Should().BeTrue();

        gateway.DeleteFailedKeys.Clear();
        var retry = await membership.TickAsync([], ct);

        retry.IsSuccess.Should().BeTrue(retry.Error?.Message);
        gateway.Store.ContainsKey(orphanCertKey).Should().BeFalse();
    }

    private static (SingleActionEtcdGateway Gateway, MembershipProcess Membership) NewOverCountRig()
    {
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(gateway, k, (ulong)(k + 1));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(2, 1);
        gateway.Store[EtcdDomainKeys.NodeServerCertKey(SingleActionRig.Name(1))] = "cert-payload";
        return (gateway, SingleActionRig.NewMembership(gateway));
    }

    private static (SingleActionEtcdGateway Gateway, SingleActionEtcdNodeDriver Driver, MembershipProcess Membership)
        NewConvergedRig()
    {
        var gateway = SingleActionRig.NewGateway();
        for (var k = 2; k <= 7; k++)
            gateway.Store.Remove(EtcdDomainKeys.UsedNameKey(SingleActionRig.Name(k)));
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        SingleActionRig.SeedRunningManaged(gateway, 1, 2);
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var driver = new SingleActionEtcdNodeDriver();
        return (gateway, driver, SingleActionRig.NewMembership(gateway, driver));
    }
}
