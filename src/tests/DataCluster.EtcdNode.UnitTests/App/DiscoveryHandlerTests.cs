using System.Text.Json;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.App;

// Локальная обёртка шлюза для проверки явной сортировки DiscoveryHandler:
// успешный RangeAsync отдаёт ключи в обратном порядке (заведомо
// неотсортированный ответ шлюза), остальные методы делегируются inner.
internal sealed class ReversedRangeGateway(IEtcdGateway inner) : IEtcdGateway
{
    public async Task<Result<IReadOnlyList<Kv>>> RangeAsync(
        string endpoint, string prefix, CancellationToken ct)
    {
        var result = await inner.RangeAsync(endpoint, prefix, ct);
        return result.IsSuccess
            ? Result<IReadOnlyList<Kv>>.Success(result.Value.Reverse().ToList())
            : result;
    }

    public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
        => inner.GetAsync(endpoint, key, ct);

    public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
        => inner.PutAsync(endpoint, key, value, lease, ct);

    public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
        => inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);

    public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        => inner.TxnAsync(endpoint, req, ct);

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

    public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
        => inner.MoveLeaderAsync(endpoint, targetMemberId, ct);

    public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
        => inner.AlarmAsync(endpoint, ct);

    public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
        => inner.CompactAsync(endpoint, revision, ct);

    public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
        => inner.DefragmentAsync(endpoint, ct);

    public Task<Result> AuthUserAddAsync(string endpoint, string user, string password, CancellationToken ct)
        => inner.AuthUserAddAsync(endpoint, user, password, ct);

    public Task<Result> AuthUserGrantRoleAsync(string endpoint, string user, string role, CancellationToken ct)
        => inner.AuthUserGrantRoleAsync(endpoint, user, role, ct);

    public Task<Result> AuthEnableAsync(string endpoint, CancellationToken ct)
        => inner.AuthEnableAsync(endpoint, ct);

    public Task<Result<EtcdAuthStatus>> AuthStatusAsync(string endpoint, CancellationToken ct)
        => inner.AuthStatusAsync(endpoint, ct);
}

// GET /api/discovery/nodes (arch/etcdnode/07-api.md §3, 09-api-sections.md §1):
// агрегация /etcd/api/* локального etcd: только валидные JSON-объекты с
// абсолютным https url, порядок по ключу Ordinal независимо от порядка шлюза,
// пустой набор — пустой успех, ошибка gateway пробрасывается, кэша нет.
public class DiscoveryHandlerTests
{
    private static Dictionary<string, string> Payloads(params (string Key, string Value)[] entries)
    {
        var store = new Dictionary<string, string>();
        foreach (var (key, value) in entries)
            store[key] = value;
        return store;
    }

    [Fact]
    public async Task HandleAsync_ReadsApiPrefix_ReturnsNodesInKeyOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Payloads(
            ("/etcd/api/etcd-node-00a3-8f3c9a21b4e60d58",
                """{"url":"https://etcd-node-00a3-8f3c9a21b4e60d58:8080","instance":"etcd-node-00a3-8f3c9a21b4e60d58","since_unix":1756500002,"cert_thumbprint":"ab"}"""),
            ("/etcd/api/etcd-node-00a3-7f3c9a21b4e60d58",
                """{"url":"https://etcd-node-00a3-7f3c9a21b4e60d58:8080","instance":"etcd-node-00a3-7f3c9a21b4e60d58","since_unix":1756500001}"""),
            ("/etcd/instances/etcd-node-00a3-9f3c9a21b4e60d58",
                """{"url":"https://etcd-node-00a3-9f3c9a21b4e60d58:8080","instance":"etcd-node-00a3-9f3c9a21b4e60d58","since_unix":1}"""),
            ("/etcd/nodes/7f3c9a21b4e60d58/state",
                """{"url":"https://etcd-node-00a3-af3c9a21b4e60d58:8080","instance":"etcd-node-00a3-af3c9a21b4e60d58","since_unix":1}"""));
        var fake = new FakeEtcdGateway(store);
        var handler = new DiscoveryHandler(new ReversedRangeGateway(fake));

        var result = await handler.HandleAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Select(e => e.GetProperty("instance").GetString())
            .Should().Equal("etcd-node-00a3-7f3c9a21b4e60d58", "etcd-node-00a3-8f3c9a21b4e60d58");
        result.Value.Should().HaveCount(2);
        result.Value.Select(e => e.GetProperty("instance").GetString())
            .Should().NotContain("etcd-node-00a3-9f3c9a21b4e60d58").And.NotContain("etcd-node-00a3-af3c9a21b4e60d58");
        result.Value[0].GetProperty("url").GetString().Should().Be("https://etcd-node-00a3-7f3c9a21b4e60d58:8080");
        result.Value[0].GetProperty("since_unix").GetInt64().Should().Be(1756500001);
        result.Value[0].TryGetProperty("cert_thumbprint", out _).Should().BeFalse();
        result.Value[1].GetProperty("url").GetString().Should().Be("https://etcd-node-00a3-8f3c9a21b4e60d58:8080");
        result.Value[1].GetProperty("since_unix").GetInt64().Should().Be(1756500002);
        result.Value[1].GetProperty("cert_thumbprint").GetString().Should().Be("ab");
        fake.RangeCalls.Should().Be(1);
    }

    [Fact]
    public async Task HandleAsync_EmptyPrefix_ReturnsSuccessEmptyList()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new DiscoveryHandler(new FakeEtcdGateway(new Dictionary<string, string>()));

        var result = await handler.HandleAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_SkipsMalformedAndInvalidEntries_KeepsValid()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Payloads(
            ("/etcd/api/", """{"url":"https://etcd-empty:8080","instance":"etcd-empty","since_unix":1}"""),
            ("/etcd/api/broken", "{not-json"),
            ("/etcd/api/array", "[1,2]"),
            ("/etcd/api/no-url", """{"instance":"x"}"""),
            ("/etcd/api/bad-url-type", """{"url":123}"""),
            ("/etcd/api/blank-url", """{"url":"  "}"""),
            ("/etcd/api/relative", """{"url":"/api","instance":"x"}"""),
            ("/etcd/api/http", """{"url":"http://etcd-node-00a3-7f3c9a21b4e60d58:8080","instance":"x"}"""),
            ("/etcd/api/good", """{"url":"https://etcd-node-good:8080","instance":"etcd-node-good","since_unix":1}"""));
        var handler = new DiscoveryHandler(new FakeEtcdGateway(store));

        var result = await handler.HandleAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().ContainSingle();
        result.Value[0].GetProperty("instance").GetString().Should().Be("etcd-node-good");
        result.Value.Select(e => e.GetProperty("instance").GetString())
            .Should().NotContain("etcd-empty");
    }

    [Fact]
    public async Task HandleAsync_GatewayFailure_ReturnsFailedWithSameError()
    {
        var ct = TestContext.Current.CancellationToken;
        Exception[] errors =
        [
            new EtcdUnreachableException("etcd down"),
            new EtcdHttpException("http://localhost:2379", 500, "etcdserver: authentication failed"),
        ];
        foreach (var error in errors)
        {
            var gateway = new FakeEtcdGateway(new Dictionary<string, string>()) { RangeError = error };
            var handler = new DiscoveryHandler(gateway);

            var result = await handler.HandleAsync(ct);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().BeSameAs(error);
        }
    }

    [Fact]
    public async Task HandleAsync_EachCallReadsEtcd_NoCache()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(Payloads(
            ("/etcd/api/etcd-node-00a3-7f3c9a21b4e60d58", """{"url":"https://etcd-node-00a3-7f3c9a21b4e60d58:8080","instance":"etcd-node-00a3-7f3c9a21b4e60d58","since_unix":1}""")));
        var handler = new DiscoveryHandler(gateway);

        var first = await handler.HandleAsync(ct);
        first.Value.Should().ContainSingle();
        gateway.Store["/etcd/api/etcd-node-00a3-8f3c9a21b4e60d58"] =
            """{"url":"https://etcd-node-00a3-8f3c9a21b4e60d58:8080","instance":"etcd-node-00a3-8f3c9a21b4e60d58","since_unix":2}""";
        var second = await handler.HandleAsync(ct);

        second.Value.Should().HaveCount(2);
        gateway.RangeCalls.Should().Be(2);
    }
}
