using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Ревью N2: MembershipProcess прокидывает ILoopProgress в гейт доставки пароля
// (AddAsync/ResumeAsync → DeliverAndConfirmAsync) — прогресс-отметки итераций
// ожидания не дают watchdog reconcile снести лидера в законном бюджете
// NodeBootSec (05 §2, g §3, a-membership A2/A5).
public class MembershipProcessProgressTests
{
    private const string Endpoint = "http://localhost:2379";
    private const string NodeId = "7f3c9a21b4e60d58";
    private const string NodeName = "etcd-node-00a3-7f3c9a21b4e60d58";

    private sealed class RecordingProgress : ILoopProgress
    {
        public int Marks { get; private set; }

        public void Mark() => Marks++;
    }

    private sealed class RecordingDelivery : IEtcdNodePasswordDelivery
    {
        public List<ILoopProgress?> Progresses { get; } = [];

        public Task<Result> DeliverAndConfirmAsync(string nodeName, ILoopProgress? progress, CancellationToken ct)
        {
            Progresses.Add(progress);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> TickAsync(IReadOnlyList<EtcdMember> members, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    // Двойник docker-драйвера: узел «работает» — ResumeAsync идёт сразу к гейту
    // пароля и promote (контейнер не создаётся).
    private sealed class RunningDriver : IEtcdNodeDriver
    {
        public Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)["local"]));

        public Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result<EtcdNodeInspection?>.Success(new EtcdNodeInspection("local", Running: true)));

        public Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[]));

        public Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[NodeId]));

        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    [Fact]
    public async Task ResumeAsync_PassesNonNullProgressToPasswordDelivery()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeSeedGateway { LeaderId = 1 };
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        gateway.Store[EtcdDomainKeys.StateKey(NodeId)] = $"\"{ManagedNodeStates.Provisioning}\"";
        gateway.Store[EtcdDomainKeys.PlacedOnKey(NodeId)] = "\"local\"";
        gateway.Store[EtcdDomainKeys.UsedNameKey(NodeName)] = NodeId;
        // Managed-член (peer-URL полного имени), уже voting: promote-ветка сразу
        // дописывает RUNNING (краш-окно promote → state).
        gateway.Members = [new EtcdMember(2, NodeName, [$"http://{NodeName}:2380"], [], false)];

        var driver = new RunningDriver();
        var options = new EtcdProvisioningOptions(
            "Plain", "contour-net", "img", "local", 100, 300, 15,
            new Dictionary<string, string>(),
            new ApiTlsMaterial("cert", "key", "ca", "client-cert", "client-key"));
        options.InstallationId = 0x00a3;
        var provisioner = new EtcdNodeProvisioner(driver, gateway, options);
        var journal = new EtcdWorkJournal(gateway, [Endpoint]);
        var claims = new ClaimStore("/etcd", [Endpoint], gateway, TimeProvider.System, instanceId: "unit-rig");
        var delivery = new RecordingDelivery();
        var progress = new RecordingProgress();
        var membership = new MembershipProcess(
            gateway, [Endpoint], journal, driver, provisioner, claims, options,
            delivery, progress);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        delivery.Progresses.Should().ContainSingle("ResumeAsync прошёл гейт доставки пароля");
        delivery.Progresses[0].Should().BeSameAs(progress,
            "MembershipProcess передаёт ненулевой ILoopProgress в DeliverAndConfirmAsync");
    }
}
