using System.Net;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// GET /api/discovery/nodes на WAF-хосте с настоящим etcd (EtcdApiFixture):
// LocalhostRewritingGateway перенаправляет localhost:2379 на etcd
// фикстуры (auth включён харнессом). Проверки: формат/порядок/необязательный thumbprint и отсечение
// чужих ключей; пустой [] без ключей; пропуск битых записей; отсутствие кэша
// (истечение lease TTL 3 с убирает узел); мёртвый etcd → 503 ProblemDetails.
// Ключи — только свои и только точечное удаление в finally.
[Collection(EtcdApiCollection.Name)]
public sealed class DiscoveryEndpointTests(EtcdApiFixture fx)
{
    [Fact]
    public async Task Discovery_ReturnsApiKeyRecords_InKeyOrder_WithOptionalThumbprint()
    {
        var ct = TestContext.Current.CancellationToken;
        var name1 = EtcdNodeName.Format(fx.Env.InstallationId, 1);
        var name2 = EtcdNodeName.Format(fx.Env.InstallationId, 2);
        var foreignName = EtcdNodeName.Format(fx.Env.InstallationId, 9);
        var key2 = "/etcd/api/" + name2;
        var key1 = "/etcd/api/" + name1;
        var foreign = "/etcd/instances/" + foreignName;
        const string thumbprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        try
        {
            var put2 = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key2,
                $$"""{"url":"https://{{name2}}:8080","instance":"{{name2}}","since_unix":1756500002,"cert_thumbprint":"{{thumbprint}}"}""",
                lease: null, ct);
            put2.IsSuccess.Should().BeTrue(put2.Error?.Message);
            var put1 = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key1,
                $$"""{"url":"https://{{name1}}:8080","instance":"{{name1}}","since_unix":1756500001}""",
                lease: null, ct);
            put1.IsSuccess.Should().BeTrue(put1.Error?.Message);
            var putForeign = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, foreign,
                $$"""{"url":"https://{{foreignName}}:8080","instance":"{{foreignName}}","since_unix":1}""",
                lease: null, ct);
            putForeign.IsSuccess.Should().BeTrue(putForeign.Error?.Message);

            using var client = fx.Factory.CreateClient();
            using var response = await client.GetAsync("/api/discovery/nodes", ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            root.ValueKind.Should().Be(JsonValueKind.Array);
            root.GetArrayLength().Should().Be(2);
            var items = root.EnumerateArray().ToArray();
            items.Select(e => e.GetProperty("instance").GetString())
                .Should().Equal(name1, name2);
            body.Should().NotContain(foreignName, "/etcd/instances/* is outside /etcd/api/");

            items[0].GetProperty("url").GetString().Should().Be($"https://{name1}:8080");
            items[0].GetProperty("since_unix").GetInt64().Should().Be(1756500001);
            items[0].TryGetProperty("cert_thumbprint", out _).Should().BeFalse(
                "absent cert_thumbprint stays absent in the key value");

            items[1].GetProperty("url").GetString().Should().Be($"https://{name2}:8080");
            items[1].GetProperty("since_unix").GetInt64().Should().Be(1756500002);
            items[1].GetProperty("cert_thumbprint").GetString().Should().Be(thumbprint);
        }
        finally
        {
            await fx.Env.Gateway.DeleteAsync(fx.Env.Endpoint, key2, prefix: false, CancellationToken.None);
            await fx.Env.Gateway.DeleteAsync(fx.Env.Endpoint, key1, prefix: false, CancellationToken.None);
            await fx.Env.Gateway.DeleteAsync(fx.Env.Endpoint, foreign, prefix: false, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Discovery_EmptyPrefix_Returns200_EmptyArray()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fx.Factory.CreateClient();
        using var response = await client.GetAsync("/api/discovery/nodes", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        doc.RootElement.GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Discovery_MalformedEntriesSkipped_ValidReturned()
    {
        var ct = TestContext.Current.CancellationToken;
        var badSchemeName = EtcdNodeName.Format(fx.Env.InstallationId, 3);
        var goodName = EtcdNodeName.Format(fx.Env.InstallationId, 4);
        (string Key, string Value)[] entries =
        [
            ("/etcd/api/", """{"url":"https://etcd-empty:8080","instance":"etcd-empty","since_unix":1}"""),
            ("/etcd/api/broken", "{not-json"),
            ("/etcd/api/array", "[1,2]"),
            ("/etcd/api/no-url", """{"instance":"x"}"""),
            ("/etcd/api/http", $$"""{"url":"http://{{badSchemeName}}:8080","instance":"x"}"""),
            ("/etcd/api/good", $$"""{"url":"https://{{goodName}}:8080","instance":"{{goodName}}","since_unix":1}"""),
        ];
        try
        {
            foreach (var (key, value) in entries)
            {
                var put = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key, value, lease: null, ct);
                put.IsSuccess.Should().BeTrue(put.Error?.Message);
            }

            using var client = fx.Factory.CreateClient();
            using var response = await client.GetAsync("/api/discovery/nodes", ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            root.ValueKind.Should().Be(JsonValueKind.Array);
            root.GetArrayLength().Should().Be(1);
            root[0].GetProperty("instance").GetString().Should().Be(goodName);
            body.Should().NotContain("etcd-empty",
                "an empty <id> in /etcd/api/ is not a node record even with a valid value");
        }
        finally
        {
            foreach (var (key, _) in entries)
                await fx.Env.Gateway.DeleteAsync(fx.Env.Endpoint, key, prefix: false, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Discovery_LeaseExpiry_DropsDeadNode_NoCache()
    {
        var ct = TestContext.Current.CancellationToken;
        var leaseName = EtcdNodeName.Format(fx.Env.InstallationId, 5);
        var key = "/etcd/api/" + leaseName;
        var value =
            $$"""{"url":"https://{{leaseName}}:8080","instance":"{{leaseName}}","since_unix":1}""";
        var leaseResult = await fx.Env.Gateway.LeaseGrantAsync(fx.Env.Endpoint, 3, ct);
        leaseResult.IsSuccess.Should().BeTrue(leaseResult.Error?.Message);
        var lease = leaseResult.Value;
        try
        {
            var put = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key, value, lease, ct);
            put.IsSuccess.Should().BeTrue(put.Error?.Message);

            using var client = fx.Factory.CreateClient();
            using (var first = await client.GetAsync("/api/discovery/nodes", ct))
            {
                first.StatusCode.Should().Be(HttpStatusCode.OK);
                (await first.Content.ReadAsStringAsync(ct)).Should().Contain(leaseName,
                    "the first GET reads etcd immediately — no cache");
            }

            var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            var expired = false;
            while (DateTimeOffset.UtcNow < deadline)
            {
                using var response = await client.GetAsync("/api/discovery/nodes", ct);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
                var body = await response.Content.ReadAsStringAsync(ct);
                if (!body.Contains(leaseName, StringComparison.Ordinal))
                {
                    expired = true;
                    break;
                }

                await Task.Delay(200, ct);
            }

            if (!expired)
                throw new TimeoutException("lease-backed discovery key did not expire within 15 s");
        }
        finally
        {
            await fx.Env.Gateway.DeleteAsync(fx.Env.Endpoint, key, prefix: false, CancellationToken.None);
            // Lease мог истечь сам — результат revoke не проверяем.
            await fx.Env.Gateway.LeaseRevokeAsync(fx.Env.Endpoint, lease, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Discovery_EtcdDown_503()
    {
        var ct = TestContext.Current.CancellationToken;
        using var dead = new EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" };
        using var client = dead.CreateClient();

        using var response = await client.GetAsync("/api/discovery/nodes", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("title").GetString().Should().Be("Etcd unavailable");
    }
}
