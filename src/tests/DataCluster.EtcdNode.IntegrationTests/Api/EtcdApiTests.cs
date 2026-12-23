using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// WAF-интеграции API EtcdNode (spec §7.2-API): PUT /api/etcd/config —
// 200/400/409/503 (RMW-гонка), GET /api/etcd/config — 200, POST /api/etcd/stop —
// 202 (в т.ч. повтор и недоступный etcd); POST /api/restart и GET /api/config
// отсутствуют (404). Окружение — свой etcd (EtcdApiFixture), фоновые циклы
// выключены.
[Collection(EtcdApiCollection.Name)]
public sealed class EtcdApiTests(EtcdApiFixture fx)
{
    private static async Task<HttpResponseMessage> PutConfigAsync(HttpClient client, int nodes)
        => await client.PutAsJsonAsync("/api/etcd/config", new { nodes },
            TestContext.Current.CancellationToken);

    // AAA: валидная декларация (external seed=1 + N≥2) — 200, ключ /etcd/config
    // записан; повторная замена сохраняет created_unix исходной декларации
    [Fact]
    public async Task PutConfig_Valid_200()
    {
        using var client = fx.Factory.CreateClient();

        // Act
        var first = await PutConfigAsync(client, 2);
        var firstCfg = await ReadConfigAsync();
        var second = await PutConfigAsync(client, 3);
        var secondCfg = await ReadConfigAsync();

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("nodes").GetInt32().Should().Be(3);
        firstCfg.Should().NotBeNull();
        secondCfg.Should().NotBeNull();
        secondCfg!.Nodes.Should().Be(3);
        secondCfg.CreatedUnix.Should().Be(firstCfg!.CreatedUnix,
            "a repeated declaration replaces nodes only — created_unix of the first declaration is kept");
    }

    private async Task<EtcdConfigJson.EtcdConfig?> ReadConfigAsync()
    {
        var kv = await fx.Env.Gateway.GetAsync(fx.Env.Endpoint, EtcdDomainKeys.ConfigKey,
            TestContext.Current.CancellationToken);
        kv.IsSuccess.Should().BeTrue(kv.Error?.Message);
        return EtcdConfigJson.Parse(kv.Value!.Value);
    }

    // AAA: N вне 0..7 — 400 ProblemDetails (гвард валидации до etcd-обращений)
    [Theory]
    [InlineData(-1)]
    [InlineData(8)]
    public async Task PutConfig_NegativeAndEight_400(int nodes)
    {
        using var client = fx.Factory.CreateClient();

        // Act
        var response = await PutConfigAsync(client, nodes);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // AAA: external=1 (только seed) + N=1 → итог < 3 — 409 кворум-гварда
    [Fact]
    public async Task PutConfig_BelowQuorum_409()
    {
        using var client = fx.Factory.CreateClient();

        // Act
        var response = await PutConfigAsync(client, 1);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    // AAA: etcd недоступен (мёртвый endpoint) — 503, не 500
    [Fact]
    public async Task PutConfig_EtcdDown_503()
    {
        using var dead = new EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" };
        using var client = dead.CreateClient();

        // Act
        var response = await PutConfigAsync(client, 3);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    // AAA: RMW-гонка — подмена ключа между чтением и txn (RacingGetGateway
    // переписывает ключ до возврата старой ревизии) — 503, ретрай клиентом
    [Fact]
    public async Task PutConfig_RmwRace_503()
    {
        var env = fx.Env;
        // Сид: ключ уже существует (ветка ModRevisionEqual)
        await env.Gateway.PutAsync(env.Endpoint, "/etcd/config",
            EtcdConfigJson.Serialize(2, 1756500000), lease: null, TestContext.Current.CancellationToken);
        using var racing = new EtcdNodeApiFactory(services =>
        {
            services.RemoveAll<IEtcdGateway>();
            services.AddSingleton<IEtcdGateway>(_ =>
                new RacingGetGateway(new LocalhostRewritingGateway(
                    new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) }),
                    () => env.Endpoint)));
        }) { EtcdEndpoint = env.Endpoint };
        using var client = racing.CreateClient();

        // Act
        var response = await PutConfigAsync(client, 3);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Stop_202_AndRepeat_202()
    {
        using var stoppable = new EtcdNodeApiFactory { EtcdEndpoint = fx.Env.Endpoint };
        using var client = stoppable.CreateClient();
        var first = await client.PostAsync("/api/etcd/stop", content: null, TestContext.Current.CancellationToken);
        var second = await client.PostAsync("/api/etcd/stop", content: null, TestContext.Current.CancellationToken);
        first.StatusCode.Should().Be(HttpStatusCode.Accepted);
        second.StatusCode.Should().Be(HttpStatusCode.Accepted, "repeat stop is idempotent — 202");
    }

    [Fact]
    public async Task Stop_EtcdDown_Still202()
    {
        using var dead = new EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" };
        using var client = dead.CreateClient();
        var response = await client.PostAsync("/api/etcd/stop", content: null, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, "stop does not depend on etcd and never returns 503");
    }

    [Theory]
    [InlineData("POST", "/api/restart")]
    [InlineData("GET", "/api/config")]
    public async Task LegacyRoutes_Removed_404(string method, string path)
    {
        using var client = fx.Factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound, "old routes are removed without replacement");
    }

    // AAA: GET /api/etcd/config — 200 в mTLS-зоне /api (arch/etcdnode/07-api.md §1): JSON
    // эффективного конфига с source:"env-fallback"; секретных секций в теле нет.
    [Fact]
    public async Task GetConfig_200_WithSourceAndNoSecrets()
    {
        using var client = fx.Factory.CreateClient();

        // Act
        using var response = await client.GetAsync("/api/etcd/config", TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert — маршрутизация/mTLS-группа залочены; тело read-only без секретов
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        text.Should().Contain("\"source\":\"env-fallback\"");
        text.Should().NotContain("endpoints");
        text.Should().NotContain("tls");
    }
}
