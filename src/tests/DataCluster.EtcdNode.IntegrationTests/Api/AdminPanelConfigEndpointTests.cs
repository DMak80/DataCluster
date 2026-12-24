using System.Net;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// WAF-интеграция секции панели: /api/admin-panel/config (07-api.md §2,
// 09-api-sections.md §2): GET — эффективный конфиг из снапшота (то же тело,
// что GET /api/etcd/config, 200 без etcd-обращений); PUT — та же семантика,
// что PUT /api/etcd/config: 200/400/409/503, запись /etcd/config. Общий etcd
// фикстуры EtcdApiFixture; WAF-хост без TLS/middleware-авторизации.
[Collection(EtcdApiCollection.Name)]
public sealed class AdminPanelConfigEndpointTests(EtcdApiFixture fx)
{
    private static StringContent Json(string json)
        => new(json, System.Text.Encoding.UTF8, "application/json");

    // 1. GET /api/admin-panel/config — 200, тот же эффективный конфиг, что
    // GET /api/etcd/config; без секретных секций.
    [Fact]
    public async Task GetConfig_ReturnsEffectiveConfig_SameAsEtcdConfig()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fx.Factory.CreateClient();

        using var admin = await client.GetAsync("/api/admin-panel/config", ct);
        using var etcd = await client.GetAsync("/api/etcd/config", ct);
        var adminBody = await admin.Content.ReadAsStringAsync(ct);
        var etcdBody = await etcd.Content.ReadAsStringAsync(ct);

        admin.StatusCode.Should().Be(HttpStatusCode.OK);
        etcd.StatusCode.Should().Be(HttpStatusCode.OK);
        using var adminDoc = JsonDocument.Parse(adminBody);
        using var etcdDoc = JsonDocument.Parse(etcdBody);
        adminDoc.RootElement.GetProperty("source").GetString().Should().Be("env-fallback");
        etcdDoc.RootElement.GetProperty("source").GetString().Should().Be("env-fallback");
        adminBody.Should().Be(etcdBody);
        adminBody.Should().NotContain("endpoints");
        adminBody.Should().NotContain("tls");
        adminBody.Should().NotContain("key_pem");
    }

    // 2. PUT /api/admin-panel/config {"nodes":2} — 200, тело nodes=2, ключ
    // /etcd/config записан; исходное значение ключа восстанавливается в finally.
    [Fact]
    public async Task PutConfig_Valid_200_WritesDeclaration_RestoresOriginal()
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await fx.Env.Gateway.GetAsync(
            fx.Env.Endpoint, EtcdDomainKeys.ConfigKey, ct);
        original.IsSuccess.Should().BeTrue(original.Error?.Message);
        try
        {
            using var client = fx.Factory.CreateClient();

            using var response = await client.PutAsync(
                "/api/admin-panel/config", Json("""{"nodes":2}"""), ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(body);
            doc.RootElement.GetProperty("nodes").GetInt32().Should().Be(2);

            var stored = await fx.Env.Gateway.GetAsync(
                fx.Env.Endpoint, EtcdDomainKeys.ConfigKey, ct);
            stored.IsSuccess.Should().BeTrue(stored.Error?.Message);
            stored.Value.Should().NotBeNull();
            EtcdConfigJson.Parse(stored.Value!.Value).Should().NotBeNull();
            EtcdConfigJson.Parse(stored.Value!.Value)!.Nodes.Should().Be(2);
        }
        finally
        {
            if (original.Value is { } kv)
            {
                var restored = await fx.Env.Gateway.PutAsync(
                    fx.Env.Endpoint, EtcdDomainKeys.ConfigKey, kv.Value, lease: null,
                    CancellationToken.None);
                restored.IsSuccess.Should().BeTrue(restored.Error?.Message);
            }
            else
            {
                var deleted = await fx.Env.Gateway.DeleteAsync(
                    fx.Env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false,
                    CancellationToken.None);
                deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
            }
        }
    }

    // 3. PUT /api/admin-panel/config: N=8 — 400, N=1 при external seed=1 — 409;
    // ключ /etcd/config не изменился (значение и ModRevision).
    [Fact]
    public async Task PutConfig_Invalid400_Quorum409_NoMutation()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fx.Factory.CreateClient();
        var before = await fx.Env.Gateway.GetAsync(
            fx.Env.Endpoint, EtcdDomainKeys.ConfigKey, ct);
        before.IsSuccess.Should().BeTrue(before.Error?.Message);

        using var invalid = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":8}"""), ct);
        using var quorum = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":1}"""), ct);

        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        quorum.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var after = await fx.Env.Gateway.GetAsync(
            fx.Env.Endpoint, EtcdDomainKeys.ConfigKey, ct);
        after.IsSuccess.Should().BeTrue(after.Error?.Message);
        after.Value?.ModRevision.Should().Be(before.Value?.ModRevision);
        after.Value?.Value.Should().Be(before.Value?.Value);
    }

    // 4. PUT /api/admin-panel/config при мёртвом etcd — 503 ProblemDetails, не 500.
    [Fact]
    public async Task PutConfig_EtcdDown_503()
    {
        var ct = TestContext.Current.CancellationToken;
        using var dead = new EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" };
        using var client = dead.CreateClient();

        using var response = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":3}"""), ct);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    // 5. GET /api/admin-panel/config при мёртвом etcd — 200 (не 503/500):
    // маршрут читает снапшот и в etcd не обращается.
    [Fact]
    public async Task GetConfig_EtcdDown_Still200_WithSource()
    {
        var ct = TestContext.Current.CancellationToken;
        using var dead = new EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" };
        using var client = dead.CreateClient();

        using var response = await client.GetAsync("/api/admin-panel/config", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("source").GetString().Should().Be("env-fallback");
    }
}
