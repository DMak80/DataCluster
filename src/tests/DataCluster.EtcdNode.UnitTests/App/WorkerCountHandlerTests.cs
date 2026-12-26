using System.Text;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.App;

// PUT /api/admin-panel/workers/{type}/count (arch/etcdnode/07-api.md §2,
// 00-etcd-contract.md §2/§6.2): 200/400/404/409/503, RMW по mod_revision,
// гвард кворума для etcdnode и запись txn на клиентский URL лидера etcd.
public class WorkerCountHandlerTests
{
    private const string Localhost = "http://localhost:2379";
    private const string SeedUrl = "http://etcd-seed:2379";
    private const string Etcd2Url = "http://etcd2:2379";

    private sealed class CountGateway : IEtcdGateway
    {
        public ulong? LeaderId { get; set; }
        public ulong ModRevision { get; set; } = 1;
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
                Store.TryGetValue(key, out var value)
                    ? new Kv(key, value, ModRevision)
                    : null));
        }

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
        {
            Calls.Add(("range", endpoint));
            return Task.FromResult(Result<IReadOnlyList<Kv>>.Success((IReadOnlyList<Kv>)Store
                .Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(p => new Kv(p.Key, p.Value, ModRevision))
                .ToList()));
        }

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        {
            Calls.Add(("txn", endpoint));
            TxnCalls.Add((endpoint, req));
            if (TxnOverride is { } fail)
                return Task.FromResult(fail(endpoint, req));
            var succeeded = req.Compare.All(c => c.Target switch
            {
                TxnTarget.Version => c.Pred == TxnPredicate.Equal
                    ? !Store.ContainsKey(c.Key) && c.Num == 0
                    : Store.ContainsKey(c.Key),
                TxnTarget.Value => Store.TryGetValue(c.Key, out var v) && v == c.Arg,
                TxnTarget.ModRevision => Store.ContainsKey(c.Key) && (ulong)c.Num == ModRevision,
                _ => false,
            });
            if (succeeded)
                foreach (var op in req.Success)
                    if (op is TxnOp.Put put)
                        Store[put.Key] = put.Value;
            return Task.FromResult(Result<TxnResult>.Success(new TxnResult(succeeded)));
        }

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
        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
    }

    private static EtcdMember External(ulong id, string name, params string[] clientUrls)
        => new(id, name, [$"http://{name}:2380"], clientUrls.Length > 0 ? clientUrls : [$"http://{name}:2379"], false);

    // 2 external-члена: etcd-seed (лидер) + etcd2 → external = 2.
    private static CountGateway Gateway(ulong? leaderId = 1)
    {
        var gateway = new CountGateway { LeaderId = leaderId };
        gateway.Members.Add(External(1, "etcd-seed", SeedUrl));
        gateway.Members.Add(External(2, "etcd2", Etcd2Url));
        gateway.Store[SettingsKeys.InstallationId] = "8e52";
        return gateway;
    }

    private static WorkerCountHandler Handler(CountGateway gateway)
    {
        var configHandler = new PutEtcdConfigHandler(gateway, [Localhost], TimeProvider.System);
        return new WorkerCountHandler(gateway, [Localhost], configHandler, TimeProvider.System);
    }

    private static Stream Body(string json) => new MemoryStream(Encoding.UTF8.GetBytes(json));

    // 1. etcdnode → RMW /etcd/config с сохранением created_unix, txn на URL лидера,
    // отдельный ключ /workers/counts/etcdnode не создаётся.
    [Fact]
    public async Task Handle_Etcdnode_ValidCount_MapsToEtcdConfig_PreservesCreatedUnix_AndTxnGoesToLeader()
    {
        var gateway = Gateway();
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(3, 42);
        var ct = TestContext.Current.CancellationToken;

        var result = await Handler(gateway).HandleAsync("etcdnode", Body("{\"count\":1}"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Be(new WorkerCountResponse("etcdnode", 1));
        gateway.Store[EtcdDomainKeys.ConfigKey].Should().Be(EtcdConfigJson.Serialize(1, 42));
        gateway.Store.Should().NotContainKey(WorkerCountKeys.CountKey("etcdnode"));
        gateway.TxnCalls.Should().ContainSingle("запись декларации — одна txn");
        gateway.TxnCalls[0].Endpoint.Should().Be(SeedUrl);
        gateway.TxnCalls[0].Request.Compare.Should().ContainSingle(
            c => c == TxnCompare.ModRevisionEqual(EtcdDomainKeys.ConfigKey, 1));
    }

    // 2. etcdnode с нарушением кворума (2 external + 0 managed < 3) — 409 без записи.
    [Fact]
    public async Task Handle_Etcdnode_QuorumViolation_Returns409_WithoutWrite()
    {
        var gateway = Gateway();
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(3, 42);
        var ct = TestContext.Current.CancellationToken;

        var result = await Handler(gateway).HandleAsync("etcdnode", Body("{\"count\":0}"), ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<EtcdQuorumGuardException>();
        gateway.TxnCalls.Should().BeEmpty();
        gateway.Store[EtcdDomainKeys.ConfigKey].Should().Be(EtcdConfigJson.Serialize(3, 42));
    }

    // 3. etcdnode count > 7 — 400 до обращения к etcd.
    [Fact]
    public async Task Handle_Etcdnode_CountAbove7_Returns400_WithoutEtcdReads()
    {
        var gateway = Gateway();
        var ct = TestContext.Current.CancellationToken;

        var result = await Handler(gateway).HandleAsync("etcdnode", Body("{\"count\":8}"), ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<WorkerCountValidationException>();
        gateway.Calls.Should().BeEmpty();
    }

    // 4. s3worker — RMW по mod_revision (ключа нет → NotExists), txn на URL лидера.
    [Fact]
    public async Task Handle_S3Worker_WritesCountKey_ByModRevision_ToLeaderUrl()
    {
        var gateway = Gateway();
        var key = WorkerCountKeys.CountKey("s3worker");
        gateway.Store[key] = "1";
        gateway.ModRevision = 7;
        var ct = TestContext.Current.CancellationToken;

        var result = await Handler(gateway).HandleAsync("s3worker", Body("{\"count\":2}"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Be(new WorkerCountResponse("s3worker", 2));
        gateway.Store[key].Should().Be("2");
        gateway.TxnCalls.Should().ContainSingle();
        gateway.TxnCalls[0].Endpoint.Should().Be(SeedUrl);
        gateway.TxnCalls[0].Request.Compare.Should().ContainSingle(
            c => c == TxnCompare.ModRevisionEqual(key, 7));
        gateway.TxnCalls[0].Request.Success.Should().ContainSingle(
            op => op == new TxnOp.Put(key, "2", null));

        // Ключа нет — условие NotExists.
        var absent = Gateway();
        var absentResult = await Handler(absent).HandleAsync("s3worker", Body("{\"count\":0}"), ct);
        absentResult.IsSuccess.Should().BeTrue(absentResult.Error?.Message);
        absent.Store[key].Should().Be("0");
        absent.TxnCalls[0].Request.Compare.Should().ContainSingle(
            c => c == TxnCompare.NotExists(key));
    }

    // 5. Невалидное тело — 400, ноль вызовов gateway.
    [Fact]
    public async Task Handle_InvalidBody_Returns400_WithoutEtcdCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] invalidBodies =
        [
            "{\"count\":-1}", "{\"count\":1.5}", "{}", "{\"count\":null}",
            "{\"count\":\"2\"}", "", "not-json",
        ];
        foreach (var body in invalidBodies)
        {
            var gateway = Gateway();
            var result = await Handler(gateway).HandleAsync("s3worker", Body(body), ct);
            result.IsSuccess.Should().BeFalse($"тело: {body}");
            result.Error.Should().BeOfType<WorkerCountValidationException>($"тело: {body}");
            gateway.Calls.Should().BeEmpty($"тело: {body}");
        }
    }

    // 6. Неизвестный тип — 404 без вызовов; проигранная RMW-гонка — 503 без изменения ключа.
    [Fact]
    public async Task Handle_UnknownType_404_AndLostRmRace_503()
    {
        var gateway = Gateway();
        var ct = TestContext.Current.CancellationToken;

        var unknown = await Handler(gateway).HandleAsync("unknown", Body("{\"count\":1}"), ct);
        unknown.IsSuccess.Should().BeFalse();
        unknown.Error.Should().BeOfType<UnknownWorkerTypeException>();
        gateway.Calls.Should().BeEmpty();

        var race = Gateway();
        var key = WorkerCountKeys.CountKey("s3worker");
        race.Store[key] = "1";
        race.ModRevision = 7;
        race.TxnOverride = (_, _) => Result<TxnResult>.Success(new TxnResult(false));
        var lost = await Handler(race).HandleAsync("s3worker", Body("{\"count\":2}"), ct);
        lost.IsSuccess.Should().BeFalse("проигранная RMW-гонка — транзиент 503, клиент повторяет");
        race.Store[key].Should().Be("1", "ключ не меняется при проигрыше гонки");
    }
}
