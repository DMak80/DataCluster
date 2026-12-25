using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.App;

// PUT /api/etcd/config (arch/etcdnode/07-api.md §2 «Декларация состава»):
// клиент не знает, кто лидер etcd, и обращается к любому etcdNode; etcdNode
// адресует мутацию (txn записи /etcd/config) клиентскому URL лидера etcd
// напрямую (LeaderMemberId из локального /v3/maintenance/status → член member
// list → ClientUrls[0]), чтения — к локальному etcd. Лидер не
// определён/недоступен — transient Failed (503), без fallback на localhost.
public class PutEtcdConfigHandlerTests
{
    private const string Localhost = "http://localhost:2379";
    private const string SeedUrl = "http://etcd-seed:2379";
    private const string Etcd2Url = "http://etcd2:2379";

    private sealed class ConfigGateway : IEtcdGateway
    {
        public ulong? LeaderId { get; set; }
        public List<EtcdMember> Members { get; } = [];
        public Dictionary<string, string> Store { get; } = [];
        public List<(string Method, string Endpoint)> Calls { get; } = [];
        public List<(string Endpoint, TxnRequest Request)> TxnCalls { get; } = [];
        public Func<string, TxnRequest, Result<TxnResult>>? TxnOverride { get; set; }

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        {
            Calls.Add(("status", endpoint));
            return Task.FromResult(Result<EtcdStatusPayload>.Success(
                new EtcdStatusPayload("3.5.21", null, LeaderId, null, null, 1)));
        }

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
        {
            Calls.Add(("member-list", endpoint));
            return Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Success(
                (IReadOnlyList<EtcdMember>)Members.ToList()));
        }

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
        {
            Calls.Add(("get", endpoint));
            return Task.FromResult(Result<Kv?>.Success(
                Store.TryGetValue(key, out var value) ? new Kv(key, value, 1) : null));
        }

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        {
            Calls.Add(("txn", endpoint));
            TxnCalls.Add((endpoint, req));
            if (TxnOverride is { } fail)
                return Task.FromResult(fail(endpoint, req));
            foreach (var op in req.Success)
                if (op is TxnOp.Put put)
                    Store[put.Key] = put.Value;
            return Task.FromResult(Result<TxnResult>.Success(new TxnResult(true)));
        }

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<Kv>>.Success((IReadOnlyList<Kv>)Store
                .Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(p => new Kv(p.Key, p.Value, 1)).ToList()));
        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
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

    private static EtcdMember External(ulong id, string name, params string[] clientUrls)
        => new(id, name, [$"http://{name}:2380"], clientUrls.Length > 0 ? clientUrls : [$"http://{name}:2379"], false);

    // external-члены: etcd-seed + etcd2 (external=2); запрос N=1 → итог 3 ≥ 3.
    private static ConfigGateway Gateway(ulong? leaderId)
    {
        var gateway = new ConfigGateway { LeaderId = leaderId };
        gateway.Members.Add(External(1, "etcd-seed"));
        gateway.Members.Add(External(2, "etcd2"));
        return gateway;
    }

    private static PutEtcdConfigHandler Handler(ConfigGateway gateway)
        => new(gateway, [Localhost], TimeProvider.System);

    [Theory]
    [InlineData(1UL, SeedUrl)]
    [InlineData(2UL, Etcd2Url)]
    public async Task PutConfig_TxnGoesToLeaderClientUrl_NotLocalhost(ulong leaderId, string expectedLeaderUrl)
    {
        var gateway = Gateway(leaderId);
        var ct = TestContext.Current.CancellationToken;

        var result = await Handler(gateway).HandleAsync(new PutEtcdConfigRequest(1), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.TxnCalls.Should().ContainSingle("запись декларации — одна txn");
        gateway.TxnCalls[0].Endpoint.Should().Be(expectedLeaderUrl,
            "мутация адресуется клиентскому URL лидера etcd напрямую");
        gateway.TxnCalls[0].Endpoint.Should().NotBe(Localhost);
        gateway.Calls.Where(c => c.Method != "txn").Should()
            .OnlyContain(c => c.Endpoint == Localhost, "чтения (status/member list/config) — к локальному etcd");
        gateway.Store.Should().ContainKey("/etcd/config");
    }

    [Fact]
    public async Task PutConfig_LeaderUndefined_TransientFailed_NoTxnOnLocalhost()
    {
        var gateway = Gateway(leaderId: null);
        var ct = TestContext.Current.CancellationToken;

        var result = await Handler(gateway).HandleAsync(new PutEtcdConfigRequest(1), ct);

        result.IsSuccess.Should().BeFalse("лидер etcd не определён — мутация невозможна (503), без fallback на localhost");
        gateway.TxnCalls.Should().BeEmpty();
        gateway.Store.Should().NotContainKey("/etcd/config");
    }

    [Fact]
    public async Task PutConfig_LeaderWithoutClientUrl_TransientFailed_NoTxnOnLocalhost()
    {
        var gateway = new ConfigGateway { LeaderId = 1 };
        gateway.Members.Add(External(1, "etcd-seed", clientUrls: [""])); // client URL лидера пуст
        gateway.Members.Add(External(2, "etcd2"));
        var ct = TestContext.Current.CancellationToken;

        var result = await Handler(gateway).HandleAsync(new PutEtcdConfigRequest(1), ct);

        result.IsSuccess.Should().BeFalse("client URL лидера не определён — 503, без fallback на localhost");
        gateway.TxnCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task PutConfig_LeaderTxnFails_NoLocalhostFallback()
    {
        var gateway = Gateway(leaderId: 1);
        gateway.TxnOverride = (_, _) => Result<TxnResult>.Failed(new ApplicationException("leader unavailable"));
        var ct = TestContext.Current.CancellationToken;

        var result = await Handler(gateway).HandleAsync(new PutEtcdConfigRequest(1), ct);

        result.IsSuccess.Should().BeFalse("отказ endpoint'а лидера — transient Failed (503)");
        gateway.TxnCalls.Should().ContainSingle("txn пробуется только на URL лидера, без обхода localhost");
        gateway.TxnCalls[0].Endpoint.Should().Be(SeedUrl);
        gateway.TxnCalls.Should().NotContain(t => t.Endpoint == Localhost);
    }
}
