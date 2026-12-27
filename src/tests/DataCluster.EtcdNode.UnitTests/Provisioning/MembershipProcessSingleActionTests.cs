using System.Globalization;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Предельные публичные операции MembershipProcess для имплементера etcdnode
// (план stage-3 Task 5, тесты 12–13): ровно один add/remove за вызов,
// LastStructuralOp и кворум-гвард (arch/etcdnode/processes/a-membership.md A4/A5).
public class MembershipProcessSingleActionTests
{
    private const string Endpoint = EtcdDomainKeys.LocalEndpoint;
    private const string LeaderUrl = "http://etcd-seed:2379";

    [Fact]
    public async Task AddOneAsync_WhenBelowConfig_AddsExactlyOneMember_AndSetsLastStructuralOp()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(gateway, k, (ulong)(k + 1));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(4, 1);
        var membership = SingleActionRig.NewMembership(gateway);

        var added = await membership.AddOneAsync(ct);

        added.IsSuccess.Should().BeTrue(added.Error?.Message);
        gateway.MemberAddCalls.Should().HaveCount(1);
        gateway.MemberAddCalls[0].Endpoint.Should().Be(LeaderUrl);
        gateway.MemberPromoteCalls.Should().HaveCount(1);
        membership.LastStructuralOp.Should().Be("promote",
            "promote выполнен, но канонический RUNNING (a-membership.md:144–146) ещё не достигнут");

        // Состав сошёлся (4 managed при config.Nodes=4): повтор без изменений.
        SingleActionRig.SeedRunningManaged(gateway, 4, 100);
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(4, 1);
        var again = await membership.AddOneAsync(ct);

        again.IsSuccess.Should().BeTrue(again.Error?.Message);
        gateway.MemberAddCalls.Should().HaveCount(1);
        membership.LastStructuralOp.Should().BeNull();
    }

    [Fact]
    public async Task RemoveOneAsync_WhenAboveConfig_AndQuorumAllows_RemovesExactlyOne_AndSetsLastStructuralOp()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(gateway, k, (ulong)(k + 1));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(2, 1);
        var membership = SingleActionRig.NewMembership(gateway);

        var removed = await membership.RemoveOneAsync(ct);

        removed.IsSuccess.Should().BeTrue(removed.Error?.Message);
        removed.Value.Should().NotBeNullOrEmpty();
        gateway.MemberRemoveCalls.Should().HaveCount(1);
        gateway.MemberRemoveCalls[0].Endpoint.Should().Be(LeaderUrl);
        membership.LastStructuralOp.Should().Be("remove");
        gateway.Store.ContainsKey(EtcdDomainKeys.StateKey(
            SingleActionRig.NodeIdFromName(removed.Value!))).Should().BeFalse();

        // Кворум-гвард: 3 managed, external=0 → 3+0−1=2 < 3, удаления нет.
        var blocked = SingleActionRig.NewGateway();
        blocked.LeaderId = 2;
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(blocked, k, (ulong)(k + 1));
        blocked.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(2, 1);
        var blockedMembership = SingleActionRig.NewMembership(blocked);

        var refused = await blockedMembership.RemoveOneAsync(ct);

        refused.IsSuccess.Should().BeTrue(refused.Error?.Message);
        refused.Value.Should().BeNull();
        blocked.MemberRemoveCalls.Should().BeEmpty();
        blockedMembership.LastStructuralOp.Should().BeNull();
    }
}

// Общие тестовые стенды Task 5 (внутри одной тестовой сборки): etcd-шлюз с
// member-RPC и журналом точечных удалений, фейковый docker, подготовка
// MembershipProcess. Не трогают существующие тесты и не меняют прод-код до GREEN.
internal sealed class SingleActionEtcdGateway : IEtcdGateway
{
    private ulong _nextMemberId = 100;

    public Dictionary<string, string> Store { get; } = [];
    public List<EtcdMember> Members { get; } = [];
    public ulong? LeaderId { get; set; }
    public List<(string Endpoint, IReadOnlyList<string> PeerUrls, bool IsLearner, string? Name)> MemberAddCalls { get; } = [];
    public List<(string Endpoint, ulong MemberId)> MemberPromoteCalls { get; } = [];
    public List<(string Endpoint, ulong MemberId)> MemberRemoveCalls { get; } = [];
    public List<(string Endpoint, string Key, bool Prefix)> DeleteCalls { get; } = [];
    public HashSet<string> GetFailedKeys { get; } = [];
    public HashSet<string> DeleteFailedKeys { get; } = [];

    public SingleActionEtcdGateway()
    {
        for (var k = 1; k <= 7; k++)
            Store[EtcdDomainKeys.UsedNameKey(SingleActionRig.Name(k))] = SingleActionRig.NodeId(k);
    }

    public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<Kv>>.Success((IReadOnlyList<Kv>)Store
            .Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new Kv(p.Key, p.Value, 1)).ToList()));

    public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
        => Task.FromResult(GetFailedKeys.Contains(key)
            ? Result<Kv?>.Failed(new IOException("etcd read unavailable"))
            : Result<Kv?>.Success(
                Store.TryGetValue(key, out var value) ? new Kv(key, value, 1) : null));

    public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
    {
        Store[key] = value;
        return Task.FromResult(Result.Success());
    }

    public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
    {
        DeleteCalls.Add((endpoint, keyOrPrefix, prefix));
        if (DeleteFailedKeys.Contains(keyOrPrefix))
            return Task.FromResult(Result.Failed(new IOException("etcd delete unavailable")));
        var keys = Store.Keys
            .Where(k => prefix ? k.StartsWith(keyOrPrefix, StringComparison.Ordinal) : k == keyOrPrefix)
            .ToArray();
        foreach (var key in keys)
            Store.Remove(key);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
    {
        var succeeded = req.Compare.All(c => c.Target switch
        {
            TxnTarget.Version => c.Pred == TxnPredicate.Equal
                ? !Store.ContainsKey(c.Key) && c.Num == 0
                : Store.ContainsKey(c.Key),
            TxnTarget.Value => Store.TryGetValue(c.Key, out var v) && v == c.Arg,
            TxnTarget.ModRevision => true,
            _ => false,
        });
        if (succeeded)
            foreach (var op in req.Success)
                switch (op)
                {
                    case TxnOp.Put put:
                        Store[put.Key] = put.Value;
                        break;
                    case TxnOp.Delete del:
                        var keys = Store.Keys
                            .Where(k => del.Prefix
                                ? k.StartsWith(del.Key, StringComparison.Ordinal)
                                : k == del.Key)
                            .ToArray();
                        foreach (var key in keys) Store.Remove(key);
                        break;
                }
        return Task.FromResult(Result<TxnResult>.Success(new TxnResult(succeeded)));
    }

    public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
    {
        // Health-проба провижинера по имени запущенного managed-узла.
        if (endpoint.StartsWith("http://etcd-node-", StringComparison.Ordinal))
            return Task.FromResult(Result<EtcdStatusPayload>.Success(
                new EtcdStatusPayload("unit", null, null, null, null, null)));
        return Task.FromResult(Result<EtcdStatusPayload>.Success(
            new EtcdStatusPayload(null, null, LeaderId, null, null, null)));
    }

    public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Success((IReadOnlyList<EtcdMember>)Members.ToList()));

    public Task<Result<EtcdMember>> MemberAddAsync(
        string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
    {
        MemberAddCalls.Add((endpoint, peerUrls, isLearner, name));
        var memberName = name ?? peerUrls[0]["http://".Length..].Split(':')[0];
        var added = new EtcdMember(
            ++_nextMemberId, memberName, peerUrls.ToList(), [$"http://{memberName}:2379"], isLearner);
        Members.Add(added);
        return Task.FromResult(Result<EtcdMember>.Success(added));
    }

    public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
    {
        MemberRemoveCalls.Add((endpoint, memberId));
        Members.RemoveAll(m => m.Id == memberId);
        return Task.FromResult(Result.Success());
    }

    public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
    {
        MemberPromoteCalls.Add((endpoint, memberId));
        var index = Members.FindIndex(m => m.Id == memberId);
        if (index >= 0)
            Members[index] = Members[index] with { IsLearner = false };
        return Task.FromResult(Result.Success());
    }

    public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
        => Task.FromResult(Result<long>.Success(1));
    public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
        => Task.FromResult(Result.Success());
    public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
        => Task.FromResult(Result.Success());
    public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result<byte[]>.Success([]));
    public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<EtcdAlarm>>.Success((IReadOnlyList<EtcdAlarm>)[]));
    public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
        => Task.FromResult(Result.Success());
    public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result.Success());
}

internal static class SingleActionRig
{
    public const string InstallHex = "00a3";
    public const ushort Install = 0x00a3;
    public const string Endpoint = EtcdDomainKeys.LocalEndpoint;
    public const string LeaderUrl = "http://etcd-seed:2379";

    public static string NodeId(int k) => k.ToString("x16", CultureInfo.InvariantCulture);
    public static string Name(int k) => EtcdNodeName.Format(Install, (ulong)k);

    public static string NodeIdFromName(string name)
        => EtcdNodeName.TryParse(name, out var parts)
            ? parts.NodeId.ToString("x16", CultureInfo.InvariantCulture)
            : string.Empty;

    public static EtcdProvisioningOptions Options() => new(
        "Plain", "contour-net", "img", "local", 100, 300, 15,
        new Dictionary<string, string>(),
        new ApiTlsMaterial("cert", "key", "ca", "client-cert", "client-key"))
    {
        InstallationId = Install,
    };

    public static EtcdMember ExternalSeed(params string[] clientUrls)
        => new(1, "etcd-seed", ["http://etcd-seed:2380"],
            clientUrls.Length > 0 ? clientUrls : [LeaderUrl], false);

    public static EtcdMember Managed(int k, ulong id, bool learner = false, params string[] clientUrls)
    {
        var name = Name(k);
        return new(id, name, [$"http://{name}:2380"],
            clientUrls.Length > 0 ? clientUrls : [$"http://{name}:2379"], learner);
    }

    public static SingleActionEtcdGateway NewGateway() => new();

    public static void SeedRunningManaged(SingleActionEtcdGateway gateway, int k, ulong id)
    {
        var name = Name(k);
        var nodeId = NodeId(k);
        gateway.Members.Add(new EtcdMember(id, name, [$"http://{name}:2380"], [$"http://{name}:2379"], false));
        gateway.Store[EtcdDomainKeys.StateKey(nodeId)] = $"\"{ManagedNodeStates.Running}\"";
        gateway.Store[EtcdDomainKeys.PlacedOnKey(nodeId)] = "\"local\"";
        gateway.Store[EtcdDomainKeys.UsedNameKey(name)] = nodeId;
    }

    public static MembershipProcess NewMembership(
        SingleActionEtcdGateway gateway,
        SingleActionEtcdNodeDriver? driver = null,
        SingleActionPasswordDelivery? delivery = null)
    {
        var options = Options();
        driver ??= new SingleActionEtcdNodeDriver();
        delivery ??= new SingleActionPasswordDelivery();
        var provisioner = new EtcdNodeProvisioner(driver, gateway, options);
        var journal = new EtcdWorkJournal(gateway, [Endpoint]);
        var claims = new ClaimStore("/etcd", [Endpoint], gateway, TimeProvider.System, instanceId: "unit-rig");
        return new MembershipProcess(
            gateway, [Endpoint], journal, driver, provisioner, claims, options, delivery);
    }
}

internal sealed class SingleActionPasswordDelivery : IEtcdNodePasswordDelivery
{
    public Task<Result> DeliverAndConfirmAsync(string nodeName, ILoopProgress? progress, CancellationToken ct)
        => Task.FromResult(Result.Success());

    public Task<Result> TickAsync(IReadOnlyList<EtcdMember> members, CancellationToken ct)
        => Task.FromResult(Result.Success());
}

internal sealed class SingleActionEtcdNodeDriver : IEtcdNodeDriver
{
    public List<EtcdNodeSpec> Ensured { get; } = [];
    public List<(string Name, bool RemoveVolume)> Removed { get; } = [];
    public Func<string, Result<EtcdNodeInspection?>>? InspectOverride { get; set; }
    public List<string> RunningNodeIds { get; } = [];

    public Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)["local"]));

    public Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
    {
        Ensured.Add(spec);
        return Task.FromResult(Result.Success());
    }

    public Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct)
    {
        Removed.Add((nodeName, removeVolume));
        return Task.FromResult(Result.Success());
    }

    public Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct)
        => Task.FromResult(InspectOverride is { } inspect
            ? inspect(nodeName)
            : Result<EtcdNodeInspection?>.Success(new EtcdNodeInspection("local", Running: true)));

    public Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[]));

    public Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)RunningNodeIds.ToList()));

    public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
        => Task.FromResult(Result.Success());
}

// IManagedServiceDocker с управляемым списком контейнеров для docker-факта
// CompareDesiredWithFactAsync (только ListContainersAsync читается).
internal sealed class SingleActionDocker : IManagedServiceDocker
{
    public IReadOnlyList<DockerContainer> Containers { get; set; } = [];
    public List<(string NamePrefix, bool All)> ListCalls { get; } = [];

    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
    {
        ListCalls.Add((namePrefix, all));
        return Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(Containers));
    }

    public Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct)
        => Task.FromResult(Result<string?>.Success("img-id"));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    private static Task<Result> Ns() => Task.FromResult(Result.Failed(new NotSupportedException()));
    private static Task<Result<T>> Ns<T>() => Task.FromResult(Result<T>.Failed(new NotSupportedException()));
    public Task<Result> PingAsync(CancellationToken ct) => Ns();
    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Ns<DockerServerVersion>();
    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct) => Ns<DockerContainerInspect>();
    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Ns<string>();
    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct) => Ns();
    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct) => Ns();
    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct) => Ns();
    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => Ns();
    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct) => Ns();
    public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => Ns<string>();
    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Ns();
    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Ns();
    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => Ns();
    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => Ns();
    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct) => Ns<bool>();
    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => Ns<bool>();
    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => Ns();
    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<string>>();
    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct) => Ns();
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
