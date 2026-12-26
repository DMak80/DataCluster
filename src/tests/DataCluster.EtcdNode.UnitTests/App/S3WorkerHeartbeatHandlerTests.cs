using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.App;

// POST /api/s3worker/heartbeat (arch/etcdnode/07-api.md §2,
// processes/j-worker-coordination.md §1–§2): валидация тела, запись отметки
// обычным ключом без lease, ответ ровно с полем accepted, 400/503.
public class S3WorkerHeartbeatHandlerTests
{
    private const string Endpoint = "http://localhost:2379";
    private const string Instance = "w1";
    private const string Address = "https://s3worker-0123456789abcdef:8080";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
    private const long Unix = 1_699_999_995;

    private static Stream Body(string json) => new MemoryStream(Encoding.UTF8.GetBytes(json));

    private static RecordingGateway CreateGateway() => new();

    private static S3WorkerHeartbeatHandler CreateHandler(
        RecordingGateway gateway, TimeProvider? time = null)
        => new(new WorkerCoordinationStore(gateway), time ?? new FakeTimeProvider(Now));

    private static string[] FieldNames(JsonElement element)
        => element.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Handle_ValidBody_WritesPlainHeartbeatWithUpdatedUnix_AndReturnsAccepted()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway);
        var body = $$"""
            {"instance":"{{Instance}}","address":"{{Address}}","leader_claim":true,"unix":{{Unix}}}
            """;

        var result = await handler.HandleAsync(Body(body), ct);

        result.IsSuccess.Should().BeTrue();
        result.Value.Accepted.Should().BeTrue();

        var key = WorkerCoordinationKeys.Heartbeat("s3worker", Instance);
        gateway.Inner.Store.Should().ContainKey(key);
        using var doc = JsonDocument.Parse(gateway.Inner.Store[key]);
        FieldNames(doc.RootElement).Should().Equal("address", "leader_claim", "unix", "updated_unix");
        doc.RootElement.GetProperty("address").GetString().Should().Be(Address);
        doc.RootElement.GetProperty("leader_claim").GetBoolean().Should().BeTrue();
        doc.RootElement.GetProperty("unix").GetInt64().Should().Be(Unix);
        doc.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(Now.ToUnixTimeSeconds());

        gateway.PutCalls.Should().ContainSingle();
        var (endpoint, putKey, _, lease) = gateway.PutCalls[0];
        endpoint.Should().Be(Endpoint);
        putKey.Should().Be(key);
        lease.Should().BeNull();
    }

    [Fact]
    public async Task Handle_InvalidBody_Returns400_WithoutEtcdCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] invalidBodies =
        [
            """{"instance":"","address":"https://s3worker:8080","leader_claim":true,"unix":100}""",
            """{"instance":"w1","address":"http://s3worker:8080","leader_claim":true,"unix":100}""",
            """{"instance":"w1","address":"https://","leader_claim":true,"unix":100}""",
            """{"instance":"w1","address":"","leader_claim":true,"unix":100}""",
            """{"instance":"w1","address":"https://s3worker:8080","leader_claim":"true","unix":100}""",
            """{"instance":"w1","address":"https://s3worker:8080","leader_claim":true,"unix":0}""",
            """{"instance":"w1","address":"https://s3worker:8080","leader_claim":true,"unix":-1}""",
            """{"instance":"w1","address":"https://s3worker:8080","unix":100}""",
            """{"instance":"w1","leader_claim":true,"unix":100}""",
            """{"address":"https://s3worker:8080","leader_claim":true,"unix":100}""",
            "{}",
            "not-json",
            "null",
        ];

        var gateway = CreateGateway();
        var handler = CreateHandler(gateway);
        foreach (var body in invalidBodies)
        {
            var result = await handler.HandleAsync(Body(body), ct);
            result.IsSuccess.Should().BeFalse($"тело: {body}");
            result.Error.Should().BeOfType<S3WorkerValidationException>($"тело: {body}");
        }

        gateway.Inner.Store.Should().BeEmpty();
        gateway.PutCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_EtcdFailure_ReturnsFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        gateway.Inner.FailPutKeys.Add(WorkerCoordinationKeys.Heartbeat("s3worker", Instance));
        var handler = CreateHandler(gateway);
        var body = $$"""
            {"instance":"{{Instance}}","address":"{{Address}}","leader_claim":false,"unix":{{Unix}}}
            """;

        var result = await handler.HandleAsync(Body(body), ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().NotBeOfType<S3WorkerValidationException>();
    }

    [Fact]
    public async Task Handle_ResponseContainsOnlyAcceptedField()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway);
        var body = $$"""
            {"instance":"{{Instance}}","address":"{{Address}}","leader_claim":false,"unix":{{Unix}}}
            """;

        var result = await handler.HandleAsync(Body(body), ct);
        result.IsSuccess.Should().BeTrue();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result.Value));
        FieldNames(doc.RootElement).Should().Equal("accepted");
        doc.RootElement.GetProperty("accepted").GetBoolean().Should().BeTrue();
    }

    // Обёртка над FakeEtcdGateway: фиксирует параметры PutAsync (endpoint, ключ,
    // значение, lease), чтобы проверить обычную запись без lease на локальный etcd.
    private sealed class RecordingGateway : IEtcdGateway
    {
        public FakeEtcdGateway Inner { get; } = new(new Dictionary<string, string>());
        public List<(string Endpoint, string Key, string Value, long? Lease)> PutCalls { get; } = [];

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => Inner.GetAsync(endpoint, key, ct);

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
            => Inner.TxnAsync(endpoint, req, ct);

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
            => Inner.StatusAsync(endpoint, ct);

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => Inner.MemberListAsync(endpoint, ct);

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => Inner.RangeAsync(endpoint, prefix, ct);

        public async Task<Result> PutAsync(
            string endpoint, string key, string value, long? lease, CancellationToken ct)
        {
            PutCalls.Add((endpoint, key, value, lease));
            return await Inner.PutAsync(endpoint, key, value, lease, ct);
        }

        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => Inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);

        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => Inner.LeaseGrantAsync(endpoint, ttlSec, ct);

        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => Inner.LeaseRevokeAsync(endpoint, lease, ct);

        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => Inner.LeaseKeepaliveAsync(endpoint, lease, ct);

        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => Inner.SnapshotSaveAsync(endpoint, ct);

        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => Inner.AlarmAsync(endpoint, ct);

        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => Inner.CompactAsync(endpoint, revision, ct);

        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => Inner.DefragmentAsync(endpoint, ct);
    }
}
