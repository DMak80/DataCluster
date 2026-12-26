using System.Text;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Store настроек поверх IEtcdGateway: один txn на батч, дедупликация и порядок
// Ordinal, локальный endpoint этапа 5 (arch/etcdnode/00-etcd-contract.md §2,
// 07-api.md §2, 12-worker-coordination.md §4).
public class S3WorkerSettingsStoreTests
{
    [Fact]
    public async Task WriteBatch_SingleTxnWithAllPuts_DecodesBase64Utf8()
    {
        var ct = TestContext.Current.CancellationToken;
        // Обработчик декодирует value_b64 в UTF-8; store записывает готовые значения.
        (string Key, string ValueB64)[] encoded =
        [
            ("/s3/clusters/c1/config", "e30="),
            ("/s3worker/leader", "eyJhIjoxfQ=="),
            ("/s3worker/claims/c1", "aGVsbG8="),
        ];
        var items = encoded
            .Select(i => (i.Key, Value: Encoding.UTF8.GetString(Convert.FromBase64String(i.ValueB64))))
            .ToArray();
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var gateway = new RecordingTxnGateway(fake);
        var store = new S3WorkerSettingsStore(gateway);

        var result = await store.WriteBatchAsync(items, ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Be(3);
        fake.TxnCalls.Should().Be(1);
        gateway.TxnRequests.Should().ContainSingle();
        var req = gateway.TxnRequests[0];
        req.Compare.Should().BeEmpty();
        var puts = req.Success.OfType<TxnOp.Put>().ToArray();
        puts.Should().HaveCount(3);
        puts.Select(p => p.Key).Should().Equal(items.Select(i => i.Key));
        puts.Select(p => p.Value).Should().Equal(items.Select(i => i.Value));
        puts.Should().OnlyContain(p => p.Lease == null);
        foreach (var item in items)
            fake.Store[item.Key].Should().Be(item.Value);
    }

    [Fact]
    public async Task WriteBatch_TxnErrorOrFailure_ReturnsFailedWithoutPartialStore()
    {
        var ct = TestContext.Current.CancellationToken;
        var items = new (string Key, string Value)[]
        {
            ("/s3/clusters/c1/config", "{}"),
            ("/s3worker/leader", "{}"),
        };
        var error = new ApplicationException("etcd txn unavailable");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { TxnError = error };
        var store = new S3WorkerSettingsStore(fake);

        var failed = await store.WriteBatchAsync(items, ct);

        failed.IsSuccess.Should().BeFalse();
        failed.Error.Should().BeSameAs(error);
        fake.Store.Should().BeEmpty();

        var cleanFake = new FakeEtcdGateway(new Dictionary<string, string>());
        var gateway = new RecordingTxnGateway(cleanFake) { RejectTxn = true };
        var rejected = await new S3WorkerSettingsStore(gateway).WriteBatchAsync(items, ct);

        rejected.IsSuccess.Should().BeFalse();
        cleanFake.Store.Should().BeEmpty();
    }

    [Fact]
    public async Task Read_OverlappingPrefixes_Deduplicates_SortsOrdinal_AndEncodesBase64()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/s3/clusters/g1/config"] = "{}",
            ["/s3/clusters/g1/endpoints"] = "[]",
            ["/s3worker/leader"] = "{\"leader\":true}",
            ["/settings/x"] = "outside",
        })
        {
            Revision = 7,
            Version = 3,
        };
        var store = new S3WorkerSettingsStore(fake);
        string[] prefixes = ["/s3/clusters/g1/", "/s3/clusters/g1/config", "/s3worker/leader"];

        var result = await store.ReadAsync(prefixes, ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Select(i => i.Key).Should().Equal(
            "/s3/clusters/g1/config",
            "/s3/clusters/g1/endpoints",
            "/s3worker/leader");
        result.Value.Select(i => i.ValueB64).Should().Equal(
            Convert.ToBase64String(Encoding.UTF8.GetBytes("{}")),
            Convert.ToBase64String(Encoding.UTF8.GetBytes("[]")),
            Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"leader\":true}")));
        result.Value.Should().OnlyContain(i => i.ModRevision == 7UL && i.Version == 3UL);
        fake.RangeRequests.Should().OnlyContain(r => r.Endpoint == EtcdDomainKeys.LocalEndpoint);
        fake.RangeRequests.Select(r => r.Prefix).Should().OnlyHaveUniqueItems();
        fake.RangeRequests.Select(r => r.Prefix).Should().BeEquivalentTo(prefixes);
    }

    [Fact]
    public async Task Read_EmptyResult_ReturnsEmptyList_Success()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var store = new S3WorkerSettingsStore(fake);

        var result = await store.ReadAsync(["/s3/clusters/", "/s3worker/"], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().BeEmpty();
        fake.RangeCalls.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Read_RangeError_ReturnsFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new ApplicationException("etcd range unavailable");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { RangeError = error };
        var store = new S3WorkerSettingsStore(fake);

        var result = await store.ReadAsync(["/s3/clusters/"], ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
    }

    [Fact]
    public async Task Delete_ExactKeyPrefix_DeletesOnlyMatchingKeys_AndCountsUnique()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/s3/clusters/g1/config"] = "{}",
            ["/s3/clusters/g1/endpoints"] = "[]",
            ["/s3/clusters/g2/config"] = "{}",
            ["/s3worker/leader"] = "{}",
            ["/settings/x"] = "outside",
        });
        var gateway = new RecordingTxnGateway(fake);
        var store = new S3WorkerSettingsStore(gateway);
        string[] prefixes =
        [
            "/s3/clusters/g1/config",
            "/s3/clusters/g1/",
            "/s3/clusters/g1/",
        ];

        var result = await store.DeleteAsync(prefixes, ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Be(2);
        fake.TxnCalls.Should().Be(1);
        gateway.TxnRequests.Should().ContainSingle();
        var deletes = gateway.TxnRequests[0].Success.OfType<TxnOp.Delete>().ToArray();
        deletes.Should().HaveCount(2);
        deletes.Select(d => d.Key).Should().BeEquivalentTo(
            "/s3/clusters/g1/config",
            "/s3/clusters/g1/endpoints");
        deletes.Should().OnlyContain(d => !d.Prefix);
        fake.Store.Should().NotContainKey("/s3/clusters/g1/config");
        fake.Store.Should().NotContainKey("/s3/clusters/g1/endpoints");
        fake.Store.Should().ContainKeys(
            "/s3/clusters/g2/config",
            "/s3worker/leader",
            "/settings/x");
        fake.RangeRequests.Select(r => r.Prefix).Should().OnlyHaveUniqueItems();
        fake.RangeRequests.Select(r => r.Prefix).Should().BeEquivalentTo(
            "/s3/clusters/g1/config",
            "/s3/clusters/g1/");
    }

    [Fact]
    public async Task Delete_NoMatches_ReturnsZero_WithoutTxn_AndPropagatesEtcdError()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] prefixes = ["/s3/clusters/g1/", "/s3worker/leader"];
        var emptyFake = new FakeEtcdGateway(new Dictionary<string, string>());

        var zero = await new S3WorkerSettingsStore(emptyFake).DeleteAsync(prefixes, ct);

        zero.IsSuccess.Should().BeTrue(zero.Error?.Message);
        zero.Value.Should().Be(0);
        emptyFake.TxnCalls.Should().Be(0);

        var rangeError = new ApplicationException("etcd range unavailable");
        var failingRange = new FakeEtcdGateway(new Dictionary<string, string>()) { RangeError = rangeError };

        var failedRange = await new S3WorkerSettingsStore(failingRange).DeleteAsync(prefixes, ct);

        failedRange.IsSuccess.Should().BeFalse();
        failedRange.Error.Should().BeSameAs(rangeError);

        var txnError = new ApplicationException("etcd txn unavailable");
        var failingTxn = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/s3/clusters/g1/config"] = "{}",
        })
        {
            TxnError = txnError,
        };

        var failedTxn = await new S3WorkerSettingsStore(failingTxn).DeleteAsync(prefixes, ct);

        failedTxn.IsSuccess.Should().BeFalse();
        failedTxn.Error.Should().BeSameAs(txnError);
        failingTxn.Store.Should().ContainKey("/s3/clusters/g1/config");
    }

    // Декоратор фиксирует тела txn и эмулирует Succeeded=false без мутации Store.
    private sealed class RecordingTxnGateway(FakeEtcdGateway inner) : IEtcdGateway
    {
        public List<TxnRequest> TxnRequests { get; } = [];
        public bool RejectTxn { get; set; }

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        {
            TxnRequests.Add(req);
            return RejectTxn
                ? Task.FromResult(Result<TxnResult>.Success(new TxnResult(false)))
                : inner.TxnAsync(endpoint, req, ct);
        }

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => inner.RangeAsync(endpoint, prefix, ct);

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => inner.GetAsync(endpoint, key, ct);

        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
            => inner.PutAsync(endpoint, key, value, lease, ct);

        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);

        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => inner.LeaseGrantAsync(endpoint, ttlSec, ct);

        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseRevokeAsync(endpoint, lease, ct);

        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseKeepaliveAsync(endpoint, lease, ct);

        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => inner.SnapshotSaveAsync(endpoint, ct);

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
            => inner.StatusAsync(endpoint, ct);

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => inner.MemberListAsync(endpoint, ct);

        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
            => inner.MemberAddAsync(endpoint, peerUrls, isLearner, name, ct);

        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberRemoveAsync(endpoint, memberId, ct);

        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberPromoteAsync(endpoint, memberId, ct);

        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => inner.AlarmAsync(endpoint, ct);

        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => inner.CompactAsync(endpoint, revision, ct);

        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => inner.DefragmentAsync(endpoint, ct);
    }
}
