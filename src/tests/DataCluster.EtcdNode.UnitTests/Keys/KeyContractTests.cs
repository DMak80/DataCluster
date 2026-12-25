using System.Globalization;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Keys;

// Единый контракт ключей /etcd/* (spec §3, arch/etcdnode/00-etcd-contract.md §1):
// старые домены /etcdworker/* и /etcdnode/* не читаются и не пишутся.
public class KeyContractTests
{
    [Fact]
    public void Keys_MatchUnifiedContract()
    {
        EtcdDomainKeys.ConfigKey.Should().Be("/etcd/config");
        EtcdDomainKeys.NodesPrefix.Should().Be("/etcd/nodes/");
        EtcdDomainKeys.StateKey("7f3c9a21b4e60d58").Should().Be("/etcd/nodes/7f3c9a21b4e60d58/state");
        EtcdDomainKeys.PlacedOnKey("7f3c9a21b4e60d58").Should().Be("/etcd/nodes/7f3c9a21b4e60d58/placed_on");
        EtcdDomainKeys.UsedNamesPrefix.Should().Be("/etcd/nodes/used/");
        EtcdDomainKeys.UsedNameKey("etcd-node-00a3-7f3c9a21b4e60d58")
            .Should().Be("/etcd/nodes/used/etcd-node-00a3-7f3c9a21b4e60d58");
        EtcdDomainKeys.WorkKey.Should().Be("/etcd/work");
        EtcdDomainKeys.SnapshotsKey.Should().Be("/etcd/snapshots");
        EtcdDomainKeys.LeaderKey.Should().Be("/etcd/leader");
        EtcdDomainKeys.InstancesPrefix.Should().Be("/etcd/instances/");
        EtcdDomainKeys.ApiPrefix.Should().Be("/etcd/api/");
        EtcdDomainKeys.CertKey.Should().Be("/workers/api_tls/etcdnode");
        EtcdDomainKeys.LocalEndpoint.Should().Be("http://localhost:2379");
        EtcdWorkJournal.Key.Should().Be("/etcd/work");
        EtcdSnapshotStatusJson.Key.Should().Be("/etcd/snapshots");
    }

    [Fact]
    public void SettingsKeys_MatchCanonicalBranch()
    {
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.Prefix.Should().Be("/settings/");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.Mode.Should().Be("/settings/mode");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerHostName(2).Should().Be("/settings/docker/hosts/2/name");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerHostEndpoint(2).Should().Be("/settings/docker/hosts/2/endpoint");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerNetwork.Should().Be("/settings/docker/network");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsNodeBootSec.Should().Be("/settings/etcdnode/thresholds/nodeBootSec");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.InstallationId.Should().Be("/settings/etcdnode/installationId");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogCheckIntervalSec.Should().Be("/settings/etcdnode/loops/watchdog/checkIntervalSec");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetentionFiles.Should().Be("/settings/etcdnode/snapshots/retentionFiles");
        DataCluster.EtcdNode.Core.Etcd.SettingsKeys.S3CaPem.Should().Be("/settings/etcdnode/s3/caPem");
    }

    [Fact]
    public void ManagedPeerUrl_IsEtcdNodeInstallAndNode_NotLegacy()
    {
        const string name = "etcd-node-00a3-7f3c9a21b4e60d58";
        var member = new EtcdMember(1, null, [$"http://{name}:2380"], [], false);
        var used = new[] { new EtcdNodesParser.UsedName(name, "7f3c9a21b4e60d58", 42) };
        var (managed, external) = EtcdContourMembers.Build([member], used, 0x00a3);
        EtcdNodeName.TryParse(name, out var etcdNodeName).Should().BeTrue();
        managed.Should().ContainSingle().Which.Should().Be(
            new ManagedMember(name, etcdNodeName.NodeId.ToString("x16", CultureInfo.InvariantCulture), 42, member));
        external.Should().BeEmpty();
        var legacy = new EtcdMember(2, null, ["http://etcd-node-4:2380"], [], false);
        var (m2, e2) = EtcdContourMembers.Build([legacy], used, 0x00a3);
        m2.Should().BeEmpty();
        e2.Should().ContainSingle();
    }
}
