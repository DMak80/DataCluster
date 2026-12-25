using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Пробы готовности managed-узла — по имени узла сети контура
// (arch/etcdnode/04-placement.md): EtcdNodeProvisioner адресует
// http://etcd-node-<i>-<n>:2379, а не host-публикацию (публикаций нет).
public class EtcdNodeProvisionerProbeTests
{
    private sealed class FakeFactory(IDockerEngine engine) : DockerEngineFactory
    {
        public override IDockerEngine Create(string endpoint, string? hostAlias = null) => engine;
    }

    // Фейк движка: контейнеров нет — драйвер идёт по ветке создания (спека
    // передаётся в CreateContainerAsync, пробы — у provisioner'а).
    private sealed class FakeEngine : IDockerEngine, IDockerVolumeInspector
    {
        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(
                (IReadOnlyList<DockerContainer>)[]));

        public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(string name, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));

        public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
            => Task.FromResult(Result<bool>.Success(false));

        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[]));

        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        private static Task<Result> Ns() => Task.FromResult(Result.Failed(new NotSupportedException()));
        private static Task<Result<T>> Ns<T>() => Task.FromResult(Result<T>.Failed(new NotSupportedException()));
        public Task<Result> PingAsync(CancellationToken ct) => Ns();
        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Ns<DockerServerVersion>();
        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct) => Ns<DockerContainerInspect>();
        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Ns<string>();
        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct) => Ns();
        public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => Ns();
        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => Ns();
        public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => Ns<string>();
        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => Ns();
        public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => Ns<bool>();
        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct) => Ns<IReadOnlyList<DockerSwarmNode>>();
        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => Ns();
        public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<string>>();
        public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<DockerService>>();
        public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct) => Ns<IReadOnlyList<DockerTask>>();
        public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => Ns<IReadOnlySet<(string Host, int Port)>>();
        public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
        public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
        public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
        public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
        public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => Ns<DockerNodeEndpoint?>();
    }

    private sealed class ProbeGateway : IEtcdGateway
    {
        public List<string> StatusEndpoints { get; } = [];

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        {
            StatusEndpoints.Add(endpoint);
            return Task.FromResult(Result<EtcdStatusPayload>.Success(
                new EtcdStatusPayload("3.5.21", 1, 1, 1, 1, 1)));
        }

        private static Task<Result> Ns() => Task.FromResult(Result.Failed(new NotSupportedException()));
        private static Task<Result<T>> Ns<T>() => Task.FromResult(Result<T>.Failed(new NotSupportedException()));
        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct) => Ns<IReadOnlyList<Kv>>();
        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct) => Ns<Kv?>();
        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct) => Ns();
        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct) => Ns();
        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct) => Ns<TxnResult>();
        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct) => Ns<long>();
        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct) => Ns();
        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct) => Ns();
        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct) => Ns<byte[]>();
        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct) => Ns<IReadOnlyList<EtcdMember>>();
        public Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct) => Ns<EtcdMember>();
        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct) => Ns();
        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct) => Ns();
        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct) => Ns<IReadOnlyList<EtcdAlarm>>();
        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct) => Ns();
        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct) => Ns();
    }

    [Fact]
    public async Task EnsureNode_ProbesNodeByName_NoHostPort()
    {
        var gateway = new ProbeGateway();
        var driver = new PlainEtcdNodeDriver(
            [new HostEndpoint("local", "unix:///var/run/docker.sock")], new FakeFactory(new FakeEngine()));
        var options = new EtcdProvisioningOptions(
            "Plain", "contour-net", "img", "local", 100, 300, 15,
            new Dictionary<string, string>());
        const string nodeName = "etcd-node-00a3-9f3c9a21b4e60d58";
        var (_, cmd, env) = EtcdNodeSpecBuilder.Build(nodeName, options);
        var spec = new EtcdNodeSpec(nodeName, "local", options.Image, cmd, env, options.Network);

        options.NodeBootSec = 5; // бюджет готовности живёт в мутабельных опциях
        var provisioner = new EtcdNodeProvisioner(driver, gateway, options);
        var result = await provisioner.EnsureNodeAsync(spec, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.StatusEndpoints.Should().NotBeEmpty();
        gateway.StatusEndpoints.Should().OnlyContain(e => e == "http://etcd-node-00a3-9f3c9a21b4e60d58:2379");
    }
}
