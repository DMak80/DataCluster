using System.Net;
using System.Text.Json;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// WAF-интеграция GET /api/admin-panel/cluster/* (07-api.md §2): members,
// alarms и maintenance на настоящем etcd фикстуры EtcdApiFixture (единственный
// член etcd-seed; LocalhostRewritingGateway рерайтит его client URL на etcd
// фикстуры). Мёртвый etcd — 503 ProblemDetails на всех трёх маршрутах.
[Collection(EtcdApiCollection.Name)]
public sealed class AdminPanelClusterEndpointTests(EtcdApiFixture fx)
{
    // 1. members — 200: единственный член etcd-seed с hex id, URL и is_learner=false.
    [Fact]
    public async Task Members_ReturnsLiveClusterMembers()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fx.Factory.CreateClient();

        using var response = await client.GetAsync("/api/admin-panel/cluster/members", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(body);
        var members = doc.RootElement.GetProperty("members").EnumerateArray().ToArray();
        members.Should().HaveCount(1);
        var member = members[0];
        member.GetProperty("id").GetString().Should().MatchRegex("^[0-9a-f]+$");
        member.GetProperty("name").GetString().Should().Be("etcd-seed");
        member.GetProperty("peer_urls").EnumerateArray().Select(e => e.GetString())
            .Should().Contain("http://etcd-seed:2380");
        member.GetProperty("client_urls").EnumerateArray().Select(e => e.GetString())
            .Should().Contain("http://etcd-seed:2379");
        member.GetProperty("is_learner").GetBoolean().Should().BeFalse();
    }

    // 2. alarms — 200 и пустой массив при отсутствии тревог.
    [Fact]
    public async Task Alarms_ReturnsEmptyArray_WhenNoAlarms()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fx.Factory.CreateClient();

        using var response = await client.GetAsync("/api/admin-panel/cluster/alarms", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("alarms").EnumerateArray().ToArray().Should().BeEmpty();
    }

    // 3. maintenance — 200: член etcd-seed достижим (статус через рерайт
    // LocalhostRewritingGateway), version 3.5*, db_size > 0, leader=true,
    // raft_term >= 1, errors пуст.
    [Fact]
    public async Task Maintenance_ReturnsReachableMemberWithStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fx.Factory.CreateClient();

        using var response = await client.GetAsync("/api/admin-panel/cluster/maintenance", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(body);
        var members = doc.RootElement.GetProperty("members").EnumerateArray().ToArray();
        members.Should().HaveCount(1);
        var member = members[0];
        member.GetProperty("id").GetString().Should().MatchRegex("^[0-9a-f]+$");
        member.GetProperty("endpoint").GetString().Should().Be("http://etcd-seed:2379");
        member.GetProperty("reachable").GetBoolean().Should().BeTrue();
        member.GetProperty("version").GetString().Should().StartWith("3.5");
        member.GetProperty("db_size").GetInt64().Should().BeGreaterThan(0);
        member.GetProperty("leader").GetBoolean().Should().BeTrue();
        member.GetProperty("raft_term").GetUInt64().Should().BeGreaterThanOrEqualTo(1);
        member.GetProperty("errors").EnumerateArray().ToArray().Should().BeEmpty();
    }

    // 4. Мёртвый etcd — 503 ProblemDetails на members/alarms/maintenance.
    [Fact]
    public async Task Cluster_EtcdDown_503_ForAllThreeRoutes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var dead = new EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" };
        using var client = dead.CreateClient();

        foreach (var path in new[]
        {
            "/api/admin-panel/cluster/members",
            "/api/admin-panel/cluster/alarms",
            "/api/admin-panel/cluster/maintenance",
        })
        {
            using var response = await client.GetAsync(path, ct);
            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, path);
            response.Content.Headers.ContentType?.MediaType
                .Should().Be("application/problem+json", path);
        }
    }
}
