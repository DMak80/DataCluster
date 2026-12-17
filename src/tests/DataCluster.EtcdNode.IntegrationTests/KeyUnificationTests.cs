using System.Text.Json;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.Core.Etcd;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

[Collection(EtcdNodeCollection.Name)]
public sealed class KeyUnificationTests(EtcdNodeEnvironment env)
{
    private static readonly string[] Nodes = ["node1", "node2", "node3"];

    private async Task<string> WaitValueAsync(string key)
    {
        var ct = TestContext.Current.CancellationToken;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var kv = await env.GetAsync(key);
            if (kv.IsSuccess && kv.Value is { } found && found.Value.Length > 0)
                return found.Value;
            await Task.Delay(500, ct);
        }
        throw new TimeoutException($"key {key} was not written within 30 s");
    }

    [Fact]
    public async Task LiveContour_WritesOnlyUnifiedEtcdKeys_AndApiDiscoveryUrls()
    {
        var ct = TestContext.Current.CancellationToken;
        var leaderRaw = await WaitValueAsync(EtcdDomainKeys.LeaderKey);
        using var leader = JsonDocument.Parse(leaderRaw);
        var leaderInstance = leader.RootElement.GetProperty("instance").GetString();
        Nodes.Should().Contain(leaderInstance, "/etcd/leader value is the node name of a contour agent");

        foreach (var node in Nodes)
        {
            (await WaitValueAsync($"/etcd/instances/{node}")).Trim('"').Should().Be(node);
            var apiRaw = await WaitValueAsync($"/etcd/api/{node}");
            using var api = JsonDocument.Parse(apiRaw);
            api.RootElement.GetProperty("url").GetString().Should().Be($"https://{node}:8080");
            api.RootElement.GetProperty("instance").GetString().Should().Be(node);
            api.RootElement.GetProperty("since_unix").GetInt64().Should().BePositive();
            api.RootElement.GetProperty("cert_thumbprint").GetString()
                .Should().MatchRegex("^[0-9a-f]{64}$", "discovery carries sha256 of the applied API server cert");
        }

        // Статус DR-выгрузки — только /etcd/snapshots; запись делает лидер
        // (в контуре без etcd-backup кластера — FAILED с маркером цели, но ключ новый).
        using var status = JsonDocument.Parse(await WaitValueAsync(EtcdSnapshotStatusJson.Key));
        status.RootElement.GetProperty("state").GetString().Should().BeOneOf("OK", "FAILED");

        // Старые домены не пишутся вовсе.
        foreach (var legacy in new[] { "/etcdworker/", "/etcdnode/" })
        {
            var range = await env.Gateway.RangeAsync(env.Endpoint, legacy, ct);
            range.IsSuccess.Should().BeTrue(range.Error?.Message);
            range.Value.Should().BeEmpty($"legacy key prefix {legacy} must not be written by the merged agent");
        }
        var legacyCert = await env.Gateway.GetAsync(env.Endpoint, "/workers/api_tls/etcdworker", ct);
        legacyCert.IsSuccess.Should().BeTrue();
        legacyCert.Value.Should().BeNull("legacy API cert key is not written");
        var newCert = await env.Gateway.GetAsync(env.Endpoint, "/workers/api_tls/etcdnode", ct);
        newCert.IsSuccess.Should().BeTrue();
        newCert.Value.Should().BeNull("the contour uses env TLS fallback until the panel writes the managed style key");
    }

    [Fact]
    public async Task EtcdGateway_MoveLeader_TransfersRaftLeaderAndBack()
    {
        var ct = TestContext.Current.CancellationToken;
        var status = await env.Gateway.StatusAsync(env.Endpoint, ct);
        status.IsSuccess.Should().BeTrue(status.Error?.Message);
        var leaderId = status.Value!.LeaderMemberId;
        leaderId.Should().NotBeNull();
        var members = await env.Gateway.MemberListAsync(env.Endpoint, ct);
        members.IsSuccess.Should().BeTrue();
        var target = members.Value.FirstOrDefault(m => m.Id != leaderId && m.Name is "node1" or "node2" or "node3");
        target.Should().NotBeNull();
        var leaderName = members.Value.First(m => m.Id == leaderId).Name!;
        var leaderEndpoint = env.EndpointOf(leaderName);
        var moved = await env.Gateway.MoveLeaderAsync(leaderEndpoint, target!.Id, ct);
        moved.IsSuccess.Should().BeTrue(moved.Error?.Message);

        var movedBackDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (DateTimeOffset.UtcNow < movedBackDeadline)
        {
            var s = await env.Gateway.StatusAsync(env.Endpoint, ct);
            if (s.IsSuccess && s.Value?.LeaderMemberId == target.Id) break;
            await Task.Delay(300, ct);
        }
        var after = await env.Gateway.StatusAsync(env.Endpoint, ct);
        after.Value?.LeaderMemberId.Should().Be(target.Id, "etcd raft leader was transferred");

        // Возвращаем лидера обратно, чтобы не менять состояние соседних кейсов серии.
        var back = await env.Gateway.MoveLeaderAsync(env.EndpointOf(target.Name!), leaderId!.Value, ct);
        back.IsSuccess.Should().BeTrue(back.Error?.Message);
    }
}
