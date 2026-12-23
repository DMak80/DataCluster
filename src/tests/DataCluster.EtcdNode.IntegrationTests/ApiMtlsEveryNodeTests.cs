using System.Net;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

[Collection(EtcdNodeCollection.Name)]
public sealed class ApiMtlsEveryNodeTests(EtcdNodeEnvironment env)
{
    [Theory]
    [InlineData("node1")]
    [InlineData("node2")]
    [InlineData("node3")]
    public async Task EveryAgent_ServesOpenHealthAndMetrics_ButRequiresClientCertForApi(string node)
    {
        var ct = TestContext.Current.CancellationToken;
        using var anon = env.CreateApiClient(node, withClientCert: false);
        using var agent = env.CreateEtcdNodeApiClient(node);

        // /api без серта — 401 (TLS-хендшейк проходит: AllowCertificate).
        (await anon.GetAsync("/api/etcd/config", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        // /api/etcd/config с сертом CN etcdnode — 200, группы эффективного конфига, без секретов.
        using var cfg = await agent.GetAsync("/api/etcd/config", ct);
        cfg.StatusCode.Should().Be(HttpStatusCode.OK);
        var cfgText = await cfg.Content.ReadAsStringAsync(ct);
        cfgText.Should().Contain("\"source\":\"env-fallback\"", "contour has no /settings/** keys — env fallback");
        cfgText.Should().Contain("\"thresholds\"");
        cfgText.Should().Contain("\"loops\"");
        cfgText.Should().Contain("\"nodeSnapshot\"");
        cfgText.Should().Contain("\"docker\"");
        cfgText.Should().NotContain("tls");
        cfgText.Should().NotContain("secret");
        // /healthz и /metrics — открытая грань доверенной docker-сети.
        // N23: дождаться Kestrel и первого тика keepalive (иначе /healthz до
        // первого тика — 503/Unhealthy) поллингом ≤30 с, затем проверять контракт.
        using var health = await WaitHealthReadyAsync(anon, ct);
        health.StatusCode.Should().Be(HttpStatusCode.OK);
        // Стандартный MapHealthChecks пишет в тело только статус (Healthy/Degraded/...),
        // имён чеков/Data в теле нет (N10): проверяем 200 и непустой валидный статус.
        var healthText = await health.Content.ReadAsStringAsync(ct);
        healthText.Trim().Should().BeOneOf("Healthy", "Degraded");
        using var metrics = await anon.GetAsync("/metrics", ct);
        metrics.StatusCode.Should().Be(HttpStatusCode.OK);
        var metricsText = await metrics.Content.ReadAsStringAsync(ct);
        metricsText.Should().Contain("etcdnode_api_operations");
        metricsText.Should().NotContain("etcdworker_");
    }

    // N23: ожидание готовности API/первого health-тика с бюджетом 30 с;
    // повтор привязан к реальному ответу/ошибке, фиксированных sleep нет.
    private static async Task<HttpResponseMessage> WaitHealthReadyAsync(HttpClient anon, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        Exception? lastError = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                var response = await anon.GetAsync("/healthz", ct);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
                    if (body is "Healthy" or "Degraded") return response;
                }
                response.Dispose();
            }
            catch (HttpRequestException e) { lastError = e; }
            catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { lastError = e; }
            await Task.Delay(500, ct);
        }
        throw new TimeoutException($"agent API /healthz did not become ready within 30 s: {lastError?.Message}");
    }
}
