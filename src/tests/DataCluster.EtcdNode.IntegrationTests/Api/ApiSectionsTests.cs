using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// Секции API и CN-авторизация НА ЖИВОМ узле (09-api-sections.md §1–§2, §4,
// §6–§7; stage-4/plan.md §3.1): матрица CN × секция, неизвестный раздел,
// удалённые маршруты, открытая зона и зарезервированная секция s3worker.
// Узел — фикстура общего контура (EtcdNodeCollection), узел node1; серты —
// CA контура (env.ApiCaPem/ApiCaKeyPem). POST /api/etcd/stop в общем
// окружении не вызывается: CN etcdnode он разрешён (202, строка 2 юнит-
// матрицы) и остановил бы узел.
[Collection(EtcdNodeCollection.Name)]
public sealed class ApiSectionsTests(EtcdNodeEnvironment env)
{
    private const string Node = "node1";

    private static StringContent Json(string json)
        => new(json, Encoding.UTF8, "application/json");

    private HttpClient ClientForCn(string cn)
    {
        var (certPem, keyPem) = TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, cn);
        return env.CreateApiClientWithCert(Node, certPem, keyPem);
    }

    // 1. CN etcdnode: секция /api/etcd/* доступна (GET config → 200 с "source"),
    // чужая секция /api/admin-panel/* → 403 на всех операциях панели
    // (middleware до обработчика, мутаций нет).
    [Fact]
    public async Task EtcdNodeCert_EtcdSection_200_AdminPanelSection_403()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = ClientForCn("etcdnode");

        using var config = await client.GetAsync("/api/etcd/config", ct);
        using var adminGet = await client.GetAsync("/api/admin-panel/config", ct);
        using var adminPut = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":2}"""), ct);
        using var adminKeys = await client.PostAsync(
            "/api/admin-panel/keys", Json("""{"prefixes":["/etcd/config"]}"""), ct);
        using var adminMembers = await client.GetAsync("/api/admin-panel/cluster/members", ct);
        using var adminAlarms = await client.GetAsync("/api/admin-panel/cluster/alarms", ct);
        using var adminMaintenance = await client.GetAsync("/api/admin-panel/cluster/maintenance", ct);

        config.StatusCode.Should().Be(HttpStatusCode.OK, "CN etcdnode is accepted by /api/etcd/*");
        var body = await config.Content.ReadAsStringAsync(ct);
        body.Should().Contain("\"source\"", "GET /api/etcd/config returns the effective config");
        adminGet.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN etcdnode is not accepted by /api/admin-panel/*");
        adminPut.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN etcdnode is not accepted by PUT /api/admin-panel/config");
        adminKeys.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN etcdnode is not accepted by POST /api/admin-panel/keys");
        adminMembers.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN etcdnode is not accepted by GET /api/admin-panel/cluster/members");
        adminAlarms.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN etcdnode is not accepted by GET /api/admin-panel/cluster/alarms");
        adminMaintenance.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN etcdnode is not accepted by GET /api/admin-panel/cluster/maintenance");
    }

    // 2. CN adminpanel: секция /api/admin-panel/* разрешена — операции этапа 6
    // доступны (GET config 200; PUT nodes=8 — 400 валидации до etcd; keys с
    // пустым prefixes — 400; cluster/* — 200); чужая секция /api/etcd/* — 403
    // на всех операциях.
    [Fact]
    public async Task AdminPanelCert_AdminPanelSection_Available_EtcdSection_403()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = ClientForCn("adminpanel");

        using var adminConfig = await client.GetAsync("/api/admin-panel/config", ct);
        using var adminPut = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":8}"""), ct);
        using var adminKeys = await client.PostAsync(
            "/api/admin-panel/keys", Json("""{"prefixes":[]}"""), ct);
        using var adminMembers = await client.GetAsync("/api/admin-panel/cluster/members", ct);
        using var adminAlarms = await client.GetAsync("/api/admin-panel/cluster/alarms", ct);
        using var adminMaintenance = await client.GetAsync("/api/admin-panel/cluster/maintenance", ct);
        using var config = await client.GetAsync("/api/etcd/config", ct);
        using var stop = await client.PostAsync("/api/etcd/stop", null, ct);
        using var password = await client.PostAsync("/api/etcd/password", Json("{}"), ct);

        adminConfig.StatusCode.Should().Be(HttpStatusCode.OK,
            "CN adminpanel passes authorization for its section; GET config is available");
        (await adminConfig.Content.ReadAsStringAsync(ct)).Should().Contain("\"source\"");
        adminPut.StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "PUT config validates nodes=8 before etcd; declaration is not mutated");
        adminKeys.StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "POST keys rejects empty prefixes before etcd");
        adminMembers.StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminMembers.Content.ReadAsStringAsync(ct)).Should().Contain("\"members\"");
        adminAlarms.StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminAlarms.Content.ReadAsStringAsync(ct)).Should().Contain("\"alarms\"");
        adminMaintenance.StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminMaintenance.Content.ReadAsStringAsync(ct)).Should().Contain("\"members\"");
        config.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN adminpanel is not accepted by /api/etcd/*");
        stop.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN adminpanel is not accepted by /api/etcd/stop");
        password.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN adminpanel is not accepted by /api/etcd/password");
    }

    // 3. Без серта закрытый /api/* → 401 (включая все операции панели);
    // /metrics открыт → 200; discovery открыт без серта (этап 5) → 200.
    [Fact]
    public async Task NoClientCert_ClosedApi_401_OpenZone_Not401_403()
    {
        var ct = TestContext.Current.CancellationToken;
        using var anon = env.CreateApiClient(Node, withClientCert: false);

        using var config = await anon.GetAsync("/api/etcd/config", ct);
        using var adminGet = await anon.GetAsync("/api/admin-panel/config", ct);
        using var adminPut = await anon.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":2}"""), ct);
        using var adminKeys = await anon.PostAsync(
            "/api/admin-panel/keys", Json("""{"prefixes":["/etcd/config"]}"""), ct);
        using var adminMembers = await anon.GetAsync("/api/admin-panel/cluster/members", ct);
        using var adminAlarms = await anon.GetAsync("/api/admin-panel/cluster/alarms", ct);
        using var adminMaintenance = await anon.GetAsync("/api/admin-panel/cluster/maintenance", ct);
        using var metrics = await anon.GetAsync("/metrics", ct);
        using var discovery = await anon.GetAsync("/api/discovery/nodes", ct);

        config.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* requires a client certificate");
        adminGet.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* requires a client certificate");
        adminPut.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* requires a client certificate");
        adminKeys.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* requires a client certificate");
        adminMembers.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* requires a client certificate");
        adminAlarms.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* requires a client certificate");
        adminMaintenance.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* requires a client certificate");
        metrics.StatusCode.Should().Be(HttpStatusCode.OK, "/metrics is in the open zone");
        discovery.StatusCode.Should().Be(HttpStatusCode.OK,
            "GET /api/discovery/nodes is open without a client certificate and is implemented by stage 5");
        ((int)discovery.StatusCode).Should().NotBe(401).And.NotBe(403);
    }

    // 4. Неизвестный CN, подписанный CA контура (panel, intruder): чужие
    // известные секции → 403.
    [Fact]
    public async Task UnknownCn_403_OnKnownSections()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var cn in new[] { "panel", "intruder" })
        {
            using var client = ClientForCn(cn);
            using var config = await client.GetAsync("/api/etcd/config", ct);
            using var admin = await client.GetAsync("/api/admin-panel/config", ct);

            config.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"CN '{cn}' is not accepted by /api/etcd/*");
            admin.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"CN '{cn}' is not accepted by /api/admin-panel/*");
        }
    }

    // 5. Секция s3worker зарезервирована (09 §7): чужой CN → 403; CN s3worker
    // проходит авторизацию и получает 404 (операций нет).
    [Fact]
    public async Task S3WorkerSection_Reserved_CnAuthorized_404()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var cn in new[] { "etcdnode", "adminpanel" })
        {
            using var foreign = ClientForCn(cn);
            using var ping = await foreign.GetAsync("/api/s3worker/ping", ct);
            ping.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"CN '{cn}' is not accepted by /api/s3worker/*");
        }

        using var s3 = ClientForCn("s3worker");
        using var reserved = await s3.GetAsync("/api/s3worker/ping", ct);
        reserved.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "CN s3worker passes authorization; the reserved section has no operations");
    }

    // 6. Удалённые маршруты и неизвестный раздел: с валидным CN etcdnode → 404;
    // без серта → 401 (401 раньше проверки раздела).
    [Fact]
    public async Task LegacyRoutes_Removed_404_WithValidCert_401_Without()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = ClientForCn("etcdnode");

        using var restart = await client.PostAsync("/api/restart", null, ct);
        using var config = await client.GetAsync("/api/config", ct);
        using var unknown = await client.GetAsync("/api/unknown/x", ct);

        restart.StatusCode.Should().Be(HttpStatusCode.NotFound, "POST /api/restart is removed");
        config.StatusCode.Should().Be(HttpStatusCode.NotFound, "GET /api/config is removed");
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound, "an unknown section is 404 for any valid CN");

        using var anon = env.CreateApiClient(Node, withClientCert: false);
        using var anonRestart = await anon.PostAsync("/api/restart", null, ct);
        using var anonConfig = await anon.GetAsync("/api/config", ct);

        anonRestart.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* without a cert is 401 before the section check");
        anonConfig.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* without a cert is 401 before the section check");
    }

    // 7. Дискавери на живом контуре (07-api.md §3, 09-api-sections.md §1):
    // без клиентского серта GET возвращает все живые узлы из /etcd/api/* в
    // порядке ключей; POST в открытую зону не входит → 401.
    [Fact]
    public async Task Discovery_OpenWithoutCert_ReturnsAllLiveNodes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var anon = env.CreateApiClient(Node, withClientCert: false);

        using var discovery = await anon.GetAsync("/api/discovery/nodes", ct);
        discovery.StatusCode.Should().Be(HttpStatusCode.OK,
            "GET /api/discovery/nodes is open without a client certificate");
        using var doc = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        root.ValueKind.Should().Be(JsonValueKind.Array);
        var nodes = root.EnumerateArray().ToArray();
        nodes.Should().HaveCount(3);
        nodes.Select(e => e.GetProperty("instance").GetString())
            .Should().Equal("node1", "node2", "node3");
        foreach (var node in nodes)
        {
            var instance = node.GetProperty("instance").GetString();
            node.GetProperty("url").GetString().Should().Be($"https://{instance}:8080");
            node.GetProperty("since_unix").GetInt64().Should().BeGreaterThan(0);
            var thumbprint = node.GetProperty("cert_thumbprint").GetString();
            thumbprint.Should().NotBeNull();
            thumbprint.Should().MatchRegex("^[0-9a-f]{64}$");
        }

        using var post = await anon.PostAsync("/api/discovery/nodes", null, ct);
        post.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
            "only GET /api/discovery/nodes is open; other methods require a client certificate");
    }
}
