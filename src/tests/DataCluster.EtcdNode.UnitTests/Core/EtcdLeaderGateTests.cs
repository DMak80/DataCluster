using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;

namespace DataCluster.EtcdNode.UnitTests.Core;

// Гейт лидерства EtcdNode (решение: etcdNode-лидер только на ноде, где
// локальный etcd — лидер etcd-кластера; arch/etcdnode/08-operability.md §1):
// клейм /etcd/leader берётся/удерживается только при LeaderMemberId локального
// /v3/maintenance/status (без auth) == ID своего члена member list; при потере
// локальным etcd лидерства или недоступности локального etcd клейм освобождается.
public class EtcdLeaderGateTests
{
    private const string LeaderKey = "/etcd/leader";

    private sealed class GateGateway : IEtcdGateway
    {
        private long _nextLease = 1;

        public ulong? LeaderId { get; set; }
        public List<EtcdMember> Members { get; } = [];
        public bool StatusFails { get; set; }
        public bool MemberListFails { get; set; }
        public Dictionary<string, string> Store { get; } = [];

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
            => Task.FromResult(StatusFails
                ? Result<EtcdStatusPayload>.Failed(new ApplicationException("etcd unavailable"))
                : Result<EtcdStatusPayload>.Success(
                    new EtcdStatusPayload("3.5.21", null, LeaderId, null, null, 1)));

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => Task.FromResult(MemberListFails
                ? Result<IReadOnlyList<EtcdMember>>.Failed(new ApplicationException("member list unavailable"))
                : Result<IReadOnlyList<EtcdMember>>.Success((IReadOnlyList<EtcdMember>)Members.ToList()));

        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => Task.FromResult(Result<long>.Success(_nextLease++));

        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => Task.FromResult(Result.Success());

        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => Task.FromResult(Result.Success());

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
                    if (op is TxnOp.Put put)
                        Store[put.Key] = put.Value;
            return Task.FromResult(Result<TxnResult>.Success(new TxnResult(succeeded)));
        }

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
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

    private static EtcdMember Member(ulong id, string name)
        => new(id, name, [$"http://{name}:2380"], [$"http://{name}:2379"], false);

    private static (GateGateway Gateway, ClaimStore Claims, EtcdLeaderGate Gate) Rig(ulong? leaderId)
    {
        var gateway = new GateGateway { LeaderId = leaderId };
        gateway.Members.Add(Member(10, "node1")); // свой член (InstanceId агента)
        gateway.Members.Add(Member(20, "node2"));
        var claims = new ClaimStore(
            "/etcd", [EtcdDomainKeys.LocalEndpoint], gateway, TimeProvider.System, instanceId: "node1");
        return (gateway, claims, new EtcdLeaderGate(gateway, claims));
    }

    [Fact]
    public async Task LocalEtcdLeader_AcquiresLeaderClaim()
    {
        var (gateway, claims, gate) = Rig(leaderId: 10); // лидер etcd — своя нода
        var ct = TestContext.Current.CancellationToken;

        var result = await gate.ReconcileLeadershipAsync(ct);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeTrue("локальный etcd — лидер etcd-кластера");
        claims.IsLeader.Should().BeTrue("клейм /etcd/leader взят агентом ноды etcd-лидера");
        gateway.Store.Should().ContainKey(LeaderKey);
    }

    [Fact]
    public async Task LocalEtcdNotLeader_DoesNotAcquireLeaderClaim()
    {
        var (gateway, claims, gate) = Rig(leaderId: 20); // лидер etcd — другая нода
        var ct = TestContext.Current.CancellationToken;

        var result = await gate.ReconcileLeadershipAsync(ct);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeFalse("локальный etcd не лидер — etcdNode не может быть лидером");
        claims.IsLeader.Should().BeFalse();
        gateway.Store.Should().NotContainKey(LeaderKey);
    }

    [Fact]
    public async Task LocalEtcdLosesLeadership_ReleasesLeaderClaimAndCancelsGuard()
    {
        var (gateway, claims, gate) = Rig(leaderId: 10);
        var ct = TestContext.Current.CancellationToken;
        (await gate.ReconcileLeadershipAsync(ct)).Value.Should().BeTrue();
        var leaderToken = claims.LeaderToken;

        gateway.LeaderId = 20; // etcd-лидерство перешло другой ноде
        var result = await gate.ReconcileLeadershipAsync(ct);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeFalse();
        claims.IsLeader.Should().BeFalse("клейм освобождён — etcdNode-лидер только на ноде etcd-лидера");
        leaderToken.IsCancellationRequested.Should().BeTrue("лидерские тики прерваны гвардом");
        gateway.Store.Should().NotContainKey(LeaderKey);
    }

    [Fact]
    public async Task LocalEtcdHasNoLeader_DoesNotAcquire()
    {
        var (gateway, claims, gate) = Rig(leaderId: null);
        var ct = TestContext.Current.CancellationToken;

        var result = await gate.ReconcileLeadershipAsync(ct);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeFalse("лидер etcd не известен — клейм не берётся");
        claims.IsLeader.Should().BeFalse();
        gateway.Store.Should().NotContainKey(LeaderKey);
    }

    [Fact]
    public async Task LocalMemberAbsentFromMemberList_ReleasesClaim()
    {
        var (gateway, claims, gate) = Rig(leaderId: 10);
        var ct = TestContext.Current.CancellationToken;
        (await gate.ReconcileLeadershipAsync(ct)).Value.Should().BeTrue();

        gateway.Members.RemoveAll(m => m.Name == "node1"); // свой член не найден
        var result = await gate.ReconcileLeadershipAsync(ct);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeFalse("свой член не подтверждён — лидерство не подтверждено");
        claims.IsLeader.Should().BeFalse();
        gateway.Store.Should().NotContainKey(LeaderKey);
    }

    [Fact]
    public async Task StatusUnavailable_ReleasesLeaderClaim()
    {
        var (gateway, claims, gate) = Rig(leaderId: 10);
        var ct = TestContext.Current.CancellationToken;
        (await gate.ReconcileLeadershipAsync(ct)).Value.Should().BeTrue();

        gateway.StatusFails = true; // локальный etcd не читается — лидерство не подтверждено
        var result = await gate.ReconcileLeadershipAsync(ct);

        result.IsSuccess.Should().BeFalse();
        claims.IsLeader.Should().BeFalse("локальное лидерство не подтверждено — клейм освобождён");
        gateway.Store.Should().NotContainKey(LeaderKey);
    }

    [Fact]
    public async Task MemberListUnavailable_ReleasesLeaderClaim()
    {
        var (gateway, claims, gate) = Rig(leaderId: 10);
        var ct = TestContext.Current.CancellationToken;
        (await gate.ReconcileLeadershipAsync(ct)).Value.Should().BeTrue();

        gateway.MemberListFails = true; // свой член не проверить — лидерство не подтверждено
        var result = await gate.ReconcileLeadershipAsync(ct);

        result.IsSuccess.Should().BeFalse();
        claims.IsLeader.Should().BeFalse("локальное лидерство не подтверждено — клейм освобождён");
        gateway.Store.Should().NotContainKey(LeaderKey);
    }
}
