using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Workers;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// Живой контур EtcdNode (3 узла, auth etcd, mTLS-грань): выдача адресов,
// статусов и наблюдаемого лидера по типу воркера, а также коды 404/403/401
// (arch/etcdnode/07-api.md §2, 09-api-sections.md §2/§6,
// 12-worker-coordination.md §1–§3, processes/j-worker-coordination.md §1–§3).
// Канал — серт CN adminpanel, выпущенный от API-CA контура фикстуры;
// контейнеры/тома/сеть и телеметрия — в EtcdNodeEnvironment.DisposeAsync.
[Collection(EtcdNodeCollection.Name)]
public sealed class AdminPanelWorkersEndpointTests(EtcdNodeEnvironment env)
{
    private const string Node = "node1";

    // Элемент ответа GET /api/admin-panel/workers/{type} (07-api.md §2).
    private sealed record WorkerItem(
        [property: JsonPropertyName("instance")] string Instance,
        [property: JsonPropertyName("address")] string Address,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("leader")] bool Leader,
        [property: JsonPropertyName("last_seen_unix")] long LastSeenUnix);

    private HttpClient ClientForCn(string cn)
    {
        var (certPem, keyPem) = TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, cn);
        return env.CreateApiClientWithCert(Node, certPem, keyPem);
    }

    private static IReadOnlyList<WorkerItem> ParseItems(string body)
    {
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.TryGetProperty("items", out var items).Should().BeTrue(
            $"response must contain 'items': {body}");
        items.ValueKind.Should().Be(JsonValueKind.Array);
        return items.Deserialize<List<WorkerItem>>()
               ?? throw new InvalidOperationException($"cannot deserialize 'items': {body}");
    }

    // 1. Отметки типа etcdnode формируются лидером EtcdNode в процессе J из
    // lease-ключей /etcd/instances/<id>, /etcd/api/<id>, /etcd/leader; ответ
    // панели совпадает с прямым чтением координационных ключей из etcd.
    [Fact]
    public async Task AdminPanelCert_GetWorkersEtcdnode_200_FromProcessJ()
    {
        var ct = TestContext.Current.CancellationToken;
        const string type = "etcdnode";
        var prefix = WorkerCoordinationKeys.HeartbeatsPrefix(type);
        using var client = ClientForCn("adminpanel");

        // Короткий поллинг без фиксированного ожидания: бюджет ≤ 30 с, шаг 1 с.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        IReadOnlyList<WorkerItem> items = [];
        Dictionary<string, WorkerHeartbeat> direct = new(StringComparer.Ordinal);
        string lastBody = "";
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var response = await client.GetAsync($"/api/admin-panel/workers/{type}", ct);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                lastBody = await response.Content.ReadAsStringAsync(ct);
                items = ParseItems(lastBody);
                if (items.Count == 3)
                {
                    var range = await env.Gateway.RangeAsync(env.Endpoint, prefix, ct);
                    range.IsSuccess.Should().BeTrue(range.Error?.Message);
                    direct = range.Value
                        .Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                        .Select(kv => (Instance: kv.Key[prefix.Length..],
                            Heartbeat: WorkerHeartbeat.TryParse(kv.Value)))
                        .Where(x => x.Heartbeat is not null)
                        .ToDictionary(x => x.Instance, x => x.Heartbeat!, StringComparer.Ordinal);
                    if (direct.Count == 3 &&
                        items.All(i => direct.TryGetValue(i.Instance, out var hb)
                                       && hb.Unix == i.LastSeenUnix))
                        break;
                }
            }

            await Task.Delay(1000, ct);
        }

        items.Count.Should().Be(3,
            $"process J must publish heartbeats for all three etcdnode instances; last response: {lastBody}");
        direct.Count.Should().Be(3, "direct etcd read must see all three heartbeats");
        items.Select(i => i.Instance).Should().Equal(
            items.Select(i => i.Instance).OrderBy(i => i, StringComparer.Ordinal),
            "items are ordered by instance (Ordinal)");
        items.Count(i => i.Leader).Should().Be(1, "exactly one observed leader among ACTIVE claimants");

        foreach (var item in items)
        {
            item.Status.Should().Be("ACTIVE", $"heartbeat of {item.Instance} is fresh (activeSec=30)");
            Uri.TryCreate(item.Address, UriKind.Absolute, out var uri).Should().BeTrue(
                $"address of {item.Instance} must be an absolute https URL");
            uri!.Scheme.Should().Be(Uri.UriSchemeHttps);
            uri.Host.Should().Be(item.Instance);
            uri.Port.Should().Be(8080);
            item.Address.Should().Be($"https://{item.Instance}:8080");
            item.LastSeenUnix.Should().BeGreaterThan(0);

            direct.Should().ContainKey(item.Instance);
            var heartbeat = direct[item.Instance];
            heartbeat.Address.Should().Be(item.Address, "address comes from the /etcd/api/<id> url");
            heartbeat.LeaderClaim.Should().Be(item.Leader,
                "leader_claim is true only for the holder of /etcd/leader");
            heartbeat.Unix.Should().Be(item.LastSeenUnix, "last_seen_unix is the unix field");
            heartbeat.Unix.Should().BeGreaterThan(0);
            heartbeat.UpdatedUnix.Should().BeGreaterThan(0);
            heartbeat.UpdatedUnix.Should().BeGreaterOrEqualTo(heartbeat.Unix);
        }
    }

    // 2. Статусы по давности отметки и наблюдаемый лидер среди ACTIVE-заявщиков
    // на примере четырёх собственных s3worker-отметок (запись через Gateway,
    // удаление только своего GUID-префикса и ассерт чистоты в finally).
    [Fact]
    public async Task AdminPanelCert_GetWorkersS3Worker_200_StatusesAndObservedLeader()
    {
        var ct = TestContext.Current.CancellationToken;
        const string type = "s3worker";
        var tag = $"t6-{Guid.NewGuid():N}";
        var prefix = WorkerCoordinationKeys.HeartbeatsPrefix(type) + tag + "-";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var offsets = new (string Suffix, long Age)[]
        {
            ("a", 5), ("b", 20), ("c", 50), ("d", 100),
        };
        var written = new Dictionary<string, WorkerHeartbeat>(StringComparer.Ordinal);
        try
        {
            foreach (var (suffix, age) in offsets)
            {
                var instance = tag + "-" + suffix;
                var heartbeat = new WorkerHeartbeat(
                    $"https://{instance}:8080", LeaderClaim: true,
                    Unix: now - age, UpdatedUnix: now);
                var put = await env.Gateway.PutAsync(
                    env.Endpoint, prefix + suffix, heartbeat.ToJson(), lease: null, ct);
                put.IsSuccess.Should().BeTrue(put.Error?.Message);
                written[instance] = heartbeat;
            }

            using var client = ClientForCn("adminpanel");
            using var response = await client.GetAsync($"/api/admin-panel/workers/{type}", ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK, body);
            var items = ParseItems(body);
            items.Count.Should().Be(4, "only the four own heartbeats exist in the fresh contour: " + body);
            items.Select(i => i.Instance).Should().Equal(
                written.Keys.OrderBy(i => i, StringComparer.Ordinal),
                "items are ordered by instance (Ordinal)");

            var expected = new Dictionary<string, (string Status, bool Leader)>
            {
                [tag + "-a"] = ("ACTIVE", false),
                [tag + "-b"] = ("ACTIVE", true),
                [tag + "-c"] = ("STALE", false),
                [tag + "-d"] = ("UNREACHABLE", false),
            };
            foreach (var item in items)
            {
                var heartbeat = written[item.Instance];
                var (status, leader) = expected[item.Instance];
                item.Status.Should().Be(status, $"age of {item.Instance} is {heartbeat.Unix} vs now {now}");
                item.Leader.Should().Be(leader, "observed leader has minimal unix among ACTIVE claimants");
                item.Address.Should().Be(heartbeat.Address);
                item.LastSeenUnix.Should().Be(heartbeat.Unix);
            }
        }
        finally
        {
            // own-only чистка и ассерт чистоты своего префикса.
            await env.Gateway.DeleteAsync(env.Endpoint, prefix, prefix: true, CancellationToken.None);
            var remaining = await env.Gateway.RangeAsync(env.Endpoint, prefix, CancellationToken.None);
            remaining.IsSuccess.Should().BeTrue(remaining.Error?.Message);
            remaining.Value.Should().BeEmpty($"own-only prefix {prefix} must be cleaned up");
        }
    }

    // 3. Коды до обработчика (09-api-sections.md §2, §6): неизвестный тип → 404,
    // чужой CN → 403, отсутствие серта → 401.
    [Fact]
    public async Task UnknownType_404_ForeignCn_403_NoCert_401()
    {
        var ct = TestContext.Current.CancellationToken;
        using var admin = ClientForCn("adminpanel");
        using var etcdNode = ClientForCn("etcdnode");
        using var anonymous = env.CreateApiClient(Node, withClientCert: false);

        using var unknown = await admin.GetAsync("/api/admin-panel/workers/unknown", ct);
        using var foreign = await etcdNode.GetAsync("/api/admin-panel/workers/etcdnode", ct);
        using var noCert = await anonymous.GetAsync("/api/admin-panel/workers/etcdnode", ct);

        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "unknown worker type is not registered (processes/enums.md §9)");
        foreign.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "CN etcdnode is accepted only by /api/etcd/*");
        noCert.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
            "closed /api/* requires a client certificate");
    }

    // 4. Регрессионная проверка исключения etcdnode из процесса K
    // (07-api.md §2, 09-api-sections.md §2, внешняя спеку §2.4/§5.3):
    // POST/GET server-cert не зарегистрированы и отдают 404 до обработчика,
    // серт на тип /workers/api_tls/servers/etcdnode не создаётся,
    // координация GET /api/admin-panel/workers/etcdnode сохраняется.
    // Окружение и полный teardown — фикстура EtcdNodeEnvironment.DisposeAsync.
    [Fact]
    public async Task ServerCertEtcdnode_404_ForPostAndGet()
    {
        var ct = TestContext.Current.CancellationToken;
        const string certPath = "/api/admin-panel/workers/etcdnode/server-cert";
        using var admin = ClientForCn("adminpanel");

        using var post = await admin.PostAsync(certPath, content: null, ct);
        using var get = await admin.GetAsync(certPath, ct);
        using var workers = await admin.GetAsync("/api/admin-panel/workers/etcdnode", ct);

        post.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "POST server-cert for etcdnode is not registered (404 from routing, not 503 from leader check)");
        get.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "GET server-cert for etcdnode is not registered (404 from routing, not 503)");
        workers.StatusCode.Should().Be(HttpStatusCode.OK,
            "GET /api/admin-panel/workers/etcdnode (coordination) must remain available");

        var typeCert = await env.Gateway.GetAsync(env.Endpoint, "/workers/api_tls/servers/etcdnode", ct);
        typeCert.IsSuccess.Should().BeTrue(typeCert.Error?.Message);
        typeCert.Value.Should().BeNull(
            "the type-level etcdnode server cert must not be created (only per-node keys under .../etcdnode/<name>)");
    }
}
