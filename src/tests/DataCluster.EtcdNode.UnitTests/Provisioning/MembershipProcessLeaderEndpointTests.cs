using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Мутирующие member-RPC (add learner/remove/promote) при включённом auth
// адресуются клиентскому URL лидера etcd (arch/etcdnode/05-membership.md §6):
// etcd v3.5.21 теряет контекст аутентификации при переадресации promote с
// follower'а на лидера по peer-каналу («auth: user name is empty»). Лидер
// определяется по LeaderMemberId из /v3/maintenance/status → член member list →
// его ClientUrls[0]; лидер не определён/недоступен — transient-ошибка тика,
// без fallback на localhost. Чтения (member list, status, KV) — с localhost.
public class MembershipProcessLeaderEndpointTests
{
    private const string Endpoint = "http://localhost:2379";
    private const string LeaderUrl = "http://etcd-seed:2379";

    private static EtcdProvisioningOptions Options() => new(
        "Plain", "contour-net", "img", "local", 100, 300, 15,
        new Dictionary<string, string>(),
        new ApiTlsMaterial("cert", "key", "ca", "client-cert", "client-key"));

    private static EtcdMember ExternalSeed(params string[] clientUrls)
        => new(1, "etcd-seed", ["http://etcd-seed:2380"],
            clientUrls.Length > 0 ? clientUrls : [LeaderUrl], false);

    private static EtcdMember Managed(int k, ulong id, bool learner = false, params string[] clientUrls)
        => new(id, $"etcd-node-{k}", [$"http://etcd-node-{k}:2380"],
            clientUrls.Length > 0 ? clientUrls : [$"http://etcd-node-{k}:2379"], learner);

    private sealed class RecordingDelivery : IEtcdNodePasswordDelivery
    {
        public List<int> Delivered { get; } = [];

        public Task<Result> DeliverAndConfirmAsync(int k, ILoopProgress? progress, CancellationToken ct)
        {
            Delivered.Add(k);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> TickAsync(IReadOnlyList<EtcdMember> members, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    private sealed class RunningDriver : IEtcdNodeDriver
    {
        public Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)["local"]));

        public Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result> RemoveNodeAsync(int k, bool removeVolume, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result<EtcdNodeInspection?>> InspectNodeAsync(int k, CancellationToken ct)
            => Task.FromResult(Result<EtcdNodeInspection?>.Success(new EtcdNodeInspection("local", Running: true)));

        public Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[]));

        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    // Шлюз-рекордер: запоминает endpoint каждой мутации member-API; чтения и
    // KV-операции — на словаре (журнал /etcd/work, state-листы, конфиг).
    private sealed class RecordingGateway : IEtcdGateway
    {
        private ulong _nextMemberId = 100;

        public Dictionary<string, string> Store { get; } = [];
        public List<EtcdMember> Members { get; } = [];
        public ulong? LeaderId { get; set; }
        public List<(string Endpoint, IReadOnlyList<string> PeerUrls, bool IsLearner)> MemberAddCalls { get; } = [];
        public List<(string Endpoint, ulong MemberId)> MemberPromoteCalls { get; } = [];
        public List<(string Endpoint, ulong MemberId)> MemberRemoveCalls { get; } = [];
        public Func<string, ulong, Result>? PromoteOverride { get; set; }

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<Kv>>.Success((IReadOnlyList<Kv>)Store
                .Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(p => new Kv(p.Key, p.Value, 1)).ToList()));

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => Task.FromResult(Result<Kv?>.Success(
                Store.TryGetValue(key, out var value) ? new Kv(key, value, 1) : null));

        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
        {
            Store[key] = value;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
        {
            var keys = Store.Keys
                .Where(k => prefix ? k.StartsWith(keyOrPrefix, StringComparison.Ordinal) : k == keyOrPrefix)
                .ToArray();
            foreach (var key in keys)
                Store.Remove(key);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        {
            // Health-проба созданного узла в EtcdNodeProvisioner — узел «поднят».
            if (endpoint.StartsWith("http://etcd-node-", StringComparison.Ordinal))
                return Task.FromResult(Result<EtcdStatusPayload>.Success(
                    new EtcdStatusPayload("unit", null, null, null, null, null)));
            return Task.FromResult(Result<EtcdStatusPayload>.Success(
                new EtcdStatusPayload(null, null, LeaderId, null, null, null)));
        }

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Success((IReadOnlyList<EtcdMember>)Members.ToList()));

        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, CancellationToken ct)
        {
            MemberAddCalls.Add((endpoint, peerUrls, isLearner));
            var name = peerUrls[0]["http://".Length..].Split(':')[0];
            var added = new EtcdMember(
                ++_nextMemberId, name, peerUrls.ToList(), [$"http://{name}:2379"], isLearner);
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
            if (PromoteOverride is { } fail)
                return Task.FromResult(fail(endpoint, memberId));
            var index = Members.FindIndex(m => m.Id == memberId);
            if (index >= 0)
                Members[index] = Members[index] with { IsLearner = false };
            return Task.FromResult(Result.Success());
        }

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
    }

    private static MembershipProcess NewMembership(
        RecordingGateway gateway, RecordingDelivery? delivery = null)
    {
        var options = Options();
        var driver = new RunningDriver();
        var provisioner = new EtcdNodeProvisioner(driver, gateway, options);
        var journal = new EtcdWorkJournal(gateway, [Endpoint]);
        var claims = new ClaimStore("/etcd", [Endpoint], gateway, TimeProvider.System, instanceId: "unit-rig");
        return new MembershipProcess(
            gateway, [Endpoint], journal, driver, provisioner, claims, options,
            delivery ?? new RecordingDelivery());
    }

    private static void SeedProvisioningLearner(RecordingGateway gateway, ulong? leaderId)
    {
        gateway.LeaderId = leaderId;
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        gateway.Store[EtcdDomainKeys.StateKey(1)] = $"\"{ManagedNodeStates.Provisioning}\"";
        gateway.Store[EtcdDomainKeys.PlacedOnKey(1)] = "\"local\"";
    }

    [Fact]
    public async Task AddAsync_MemberAddAndPromote_GoToLeaderClientUrl_NotLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed());
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberAddCalls.Should().ContainSingle("add learner — одна структурная операция за тик");
        gateway.MemberAddCalls[0].Endpoint.Should().Be(LeaderUrl,
            "member add learner — на клиентский URL лидера etcd (05-membership.md §6), не на localhost");
        gateway.MemberAddCalls[0].IsLearner.Should().BeTrue();
        gateway.MemberAddCalls[0].PeerUrls.Should().ContainSingle().Which.Should().Be("http://etcd-node-1:2380");
        gateway.MemberPromoteCalls.Should().ContainSingle("promote — на клиентский URL лидера etcd, не на localhost");
        gateway.MemberPromoteCalls[0].Endpoint.Should().Be(LeaderUrl);
        gateway.MemberPromoteCalls[0].Endpoint.Should().NotBe(Endpoint);
        gateway.MemberPromoteCalls[0].MemberId
            .Should().Be(gateway.Members.Single(m => m.Name == "etcd-node-1").Id);
        gateway.Store[EtcdDomainKeys.StateKey(1)].Should().Be($"\"{ManagedNodeStates.Running}\"");
    }

    [Fact]
    public async Task RemoveAsync_Overflow_RemoveGoesToLeaderClientUrl_NotLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed()); // лидер etcd — external seed
        // Второй external — кворум-гвард remove (после вывода останется ≥ 3 членов).
        gateway.Members.Add(new EtcdMember(4, "etcd2", ["http://etcd2:2380"], ["http://etcd2:2379"], false));
        gateway.Members.Add(Managed(1, 2));
        gateway.Members.Add(Managed(2, 3));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberRemoveCalls.Should().ContainSingle("перебор managed > N — вывод старейшего не-лидера");
        gateway.MemberRemoveCalls[0].Endpoint.Should().Be(LeaderUrl,
            "member remove — на клиентский URL лидера etcd (05-membership.md §6), не на localhost");
        gateway.MemberRemoveCalls[0].Endpoint.Should().NotBe(Endpoint);
        gateway.MemberRemoveCalls[0].MemberId.Should().Be(2);
        gateway.Members.Should().NotContain(m => m.Name == "etcd-node-1");
    }

    [Fact]
    public async Task PromoteAsync_Resume_UsesLeaderClientUrl_NotLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 3);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(2, 3)); // лидер etcd — managed-член etcd-node-2
        gateway.Members.Add(Managed(1, 2, learner: true)); // доводим PROVISIONING-члена
        var delivery = new RecordingDelivery();
        var membership = NewMembership(gateway, delivery);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        delivery.Delivered.Should().ContainSingle().Which.Should().Be(1);
        gateway.MemberPromoteCalls.Should().ContainSingle();
        gateway.MemberPromoteCalls[0].Endpoint.Should().Be("http://etcd-node-2:2379",
            "promote — на ClientUrls[0] лидера etcd (managed-член), не на localhost");
        gateway.MemberPromoteCalls[0].Endpoint.Should().NotBe(Endpoint);
        gateway.MemberPromoteCalls[0].MemberId.Should().Be(2);
        gateway.Store[EtcdDomainKeys.StateKey(1)].Should().Be($"\"{ManagedNodeStates.Running}\"");
    }

    [Theory]
    [InlineData(null)] // лидера etcd нет (LeaderMemberId пуст)
    [InlineData(99UL)] // LeaderMemberId отсутствует в member list
    public async Task Promote_LeaderUndefined_Transient_NoMutationOnLocalhost(ulong? leaderId)
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(2, 3));
        gateway.Members.Add(Managed(1, 2, learner: true));
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("лидер etcd не определён — transient-ошибка тика (повтор следующим тиком)");
        gateway.MemberPromoteCalls.Should().BeEmpty("без fallback на localhost при неопределённом лидере");
        gateway.Store[EtcdDomainKeys.StateKey(1)]
            .Should().Be($"\"{ManagedNodeStates.Provisioning}\"", "узел остаётся PROVISIONING до promote");
    }

    [Fact]
    public async Task Promote_LeaderWithoutClientUrl_Transient_NoMutationOnLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 1);
        gateway.Members.Add(ExternalSeed(clientUrls: [""])); // client URL лидера пуст
        gateway.Members.Add(Managed(1, 2, learner: true));
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("client URL лидера не определён — transient-ошибка тика");
        gateway.MemberPromoteCalls.Should().BeEmpty("без fallback на localhost");
        gateway.Store[EtcdDomainKeys.StateKey(1)].Should().Be($"\"{ManagedNodeStates.Provisioning}\"");
    }

    [Fact]
    public async Task Promote_LeaderEndpointFails_Transient_NoLocalhostRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 1);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(1, 2, learner: true));
        gateway.PromoteOverride = (_, _) => Result.Failed(new ApplicationException("leader endpoint unavailable"));
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("отказ endpoint'а лидера — transient-ошибка тика");
        gateway.MemberPromoteCalls.Should().ContainSingle("promote пробуется только на URL лидера, без обхода localhost");
        gateway.MemberPromoteCalls[0].Endpoint.Should().Be(LeaderUrl);
        gateway.MemberPromoteCalls[0].Endpoint.Should().NotBe(Endpoint);
    }

    [Fact]
    public async Task Add_LeaderUndefined_Transient_NoMemberAddOnLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = null };
        gateway.Members.Add(ExternalSeed());
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("лидер etcd не определён — member add не выполняется, transient-ошибка тика");
        gateway.MemberAddCalls.Should().BeEmpty("без fallback на localhost при неопределённом лидере");
        gateway.Store.ContainsKey(EtcdDomainKeys.StateKey(1))
            .Should().BeFalse("откат member-add: листы узла очищены");
    }
}
