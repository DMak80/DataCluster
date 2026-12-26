using System.Globalization;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// N27: orphan-cleanup передаёт свой installationId в перечисление драйвера и
// не удаляет объекты чужой установки (в т.ч. с меткой etcdnode=member).
public class NodeSupervisorOrphanCleanupTests
{
    private const ushort OwnInstallationId = 0x00a3;
    private const string OwnLiveName = "etcd-node-00a3-1111111111111111";
    private const string OwnOrphanName = "etcd-node-00a3-2222222222222222";
    private const string ForeignOrphanName = "etcd-node-8e52-3333333333333333";
    private static readonly string[] Endpoints = ["http://localhost:2379"];

    private sealed class CapturingDriver : IEtcdNodeDriver
    {
        public ushort? RequestedInstallationId { get; private set; }
        public List<string> Removed { get; } = [];

        public Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)["local"]));
        public Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct)
        {
            Removed.Add(nodeName);
            return Task.FromResult(Result.Success());
        }
        public Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result<EtcdNodeInspection?>.Success(null));
        public Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct)
        {
            RequestedInstallationId = installationId;
            var prefix = EtcdNodeName.Prefix
                + installationId.ToString("x4", CultureInfo.InvariantCulture) + "-";
            IReadOnlyList<string> objects = [
                OwnLiveName, $"{OwnLiveName}-data", $"{OwnLiveName}-snapshots",
                OwnOrphanName, $"{OwnOrphanName}-data",
                ForeignOrphanName, $"{ForeignOrphanName}-data", $"{ForeignOrphanName}-snapshots",
            ];
            return Task.FromResult(Result<IReadOnlyList<string>>.Success(
                objects.Where(o => o.StartsWith(prefix, StringComparison.Ordinal)).ToList()));
        }
        public Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[OwnLiveName]));
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    [Fact]
    public async Task OrphanCleanup_PassesOwnInstallationId_AndNeverRemovesForeignInstallationObjects()
    {
        var driver = new CapturingDriver();
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        gateway.Members.Add(new EtcdMember(1, OwnLiveName, [$"http://{OwnLiveName}:2380"], []));
        var options = new EtcdProvisioningOptions(
            "Plain", "contour-net", "datacluster/etcdnode:dev", "local",
            60, 300, 15, new Dictionary<string, string>());
        options.InstallationId = OwnInstallationId;
        var claims = new ClaimStore("/etcd", Endpoints, gateway, TimeProvider.System, instanceId: "it-supervisor");
        var supervisor = new NodeSupervisor(
            gateway, Endpoints, new EtcdWorkJournal(gateway, Endpoints), driver, claims,
            options, TimeProvider.System);

        var result = await supervisor.OrphanCleanupAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        driver.RequestedInstallationId.Should().Be(OwnInstallationId);
        driver.Removed.Should().NotBeEmpty();
        driver.Removed.Should().OnlyContain(n => n == OwnOrphanName);
        driver.Removed.Should().NotContain(ForeignOrphanName);
        driver.Removed.Should().NotContain(OwnLiveName);
    }
}
