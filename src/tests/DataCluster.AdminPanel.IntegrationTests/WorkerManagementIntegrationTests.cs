using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DataCluster.AdminPanel.Etcd.Discovery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>Интеграция 5 эндпоинтов управления воркерами с каналом 1 через mTLS.</summary>
public class WorkerManagementIntegrationTests(EtcdContainerFixture fixture)
    : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task PutWorkerCount_ProxiesToChannel1_AndPreservesAgentStatusCodes()
    {
        try
        {
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));
            await using var factory = new PanelFactory(agent.Url, fixture);
            var ct = TestContext.Current.CancellationToken;
            await factory.EnsureRefreshedAsync(ct);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
            });
            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct);
            login.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var put = await client.PutAsJsonAsync("/api/workers/s3worker/count", new { count = 2 }, ct);
            put.StatusCode.Should().Be(HttpStatusCode.OK);
            (await put.Content.ReadAsStringAsync(ct)).Should()
                .Contain("\"type\":\"s3worker\"").And.Contain("\"count\":2");
            agent.AdminPanel.WorkerRoutes.Should().Contain("PUT /api/admin-panel/workers/s3worker/count");
            agent.AdminPanel.WorkerCountBodies.Should().Contain("""{"count":2}""");

            var invalid = await client.PutAsJsonAsync("/api/workers/s3worker/count", new { count = -1 }, ct);
            invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            agent.AdminPanel.WorkerRoutes
                .Count(r => r == "PUT /api/admin-panel/workers/s3worker/count").Should().Be(1);

            var unknown = await client.PutAsJsonAsync("/api/workers/unknown/count", new { count = 1 }, ct);
            unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);

            agent.AdminPanel.CountPutStatus = StatusCodes.Status409Conflict;
            var conflict = await client.PutAsJsonAsync("/api/workers/s3worker/count", new { count = 2 }, ct);
            conflict.StatusCode.Should().Be(HttpStatusCode.Conflict);

            agent.AdminPanel.CountPutStatus = StatusCodes.Status503ServiceUnavailable;
            var unavailable = await client.PutAsJsonAsync("/api/workers/s3worker/count", new { count = 2 }, ct);
            unavailable.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    [Fact]
    public async Task GetWorkersAndActiveAddresses_ComeFromChannel1Only()
    {
        try
        {
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));
            await using var factory = new PanelFactory(agent.Url, fixture);
            var ct = TestContext.Current.CancellationToken;
            await factory.EnsureRefreshedAsync(ct);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
            });
            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct);
            login.StatusCode.Should().Be(HttpStatusCode.NoContent);

            agent.AdminPanel.WorkersJson = """
                {"items":[
                {"instance":"s3worker-b","address":"https://s3worker-b:8080","status":"ACTIVE","leader":false,"last_seen_unix":12},
                {"instance":"s3worker-c","address":"https://s3worker-c:8080","status":"STALE","leader":false,"last_seen_unix":7},
                {"instance":"s3worker-a","address":"https://s3worker-a:8080","status":"ACTIVE","leader":true,"last_seen_unix":11},
                {"instance":"s3worker-d","address":"https://s3worker-d:8080","status":"UNREACHABLE","leader":false,"last_seen_unix":1}
                ]}
                """;

            var workers = await client.GetAsync("/api/workers/s3worker", ct);
            workers.StatusCode.Should().Be(HttpStatusCode.OK);
            using var workersJson = JsonDocument.Parse(await workers.Content.ReadAsStringAsync(ct));
            workersJson.RootElement.GetProperty("items").EnumerateArray()
                .Select(e => e.GetProperty("instance").GetString())
                .Should().Equal("s3worker-a", "s3worker-b", "s3worker-c", "s3worker-d");
            agent.AdminPanel.WorkerRoutes.Should().Contain("GET /api/admin-panel/workers/s3worker");

            var active = await client.GetAsync("/api/workers/s3worker/active-addresses", ct);
            active.StatusCode.Should().Be(HttpStatusCode.OK);
            using var activeJson = JsonDocument.Parse(await active.Content.ReadAsStringAsync(ct));
            var items = activeJson.RootElement.GetProperty("items").EnumerateArray().ToArray();
            items.Select(e => e.GetProperty("instance").GetString()).Should().Equal("s3worker-a", "s3worker-b");
            items[0].GetProperty("address").GetString().Should().Be("https://s3worker-a:8080");
            items[1].GetProperty("address").GetString().Should().Be("https://s3worker-b:8080");

            agent.AdminPanel.KeyRequests.Should().NotContain(p =>
                p.Any(prefix => prefix.Contains("/workers/coordination/", StringComparison.Ordinal)
                    || prefix.Contains("/workers/counts/", StringComparison.Ordinal)));

            var unknown = await client.GetAsync("/api/workers/unknown", ct);
            unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);

            agent.AdminPanel.WorkersJson = """{"items":[]}""";
            (await client.GetAsync("/api/workers/s3worker/active-addresses", ct)).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);

            agent.AdminPanel.WorkersJson = """
                {"items":[
                {"instance":"s3worker-c","address":"https://s3worker-c:8080","status":"STALE","leader":false,"last_seen_unix":7},
                {"instance":"s3worker-d","address":"https://s3worker-d:8080","status":"UNREACHABLE","leader":false,"last_seen_unix":1}
                ]}
                """;
            (await client.GetAsync("/api/workers/s3worker/active-addresses", ct)).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);

            (await client.GetAsync("/api/auth/me", ct)).StatusCode
                .Should().Be(HttpStatusCode.OK);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    [Fact]
    public async Task ServerCertEndpoints_ExposeGenerationFactsOnly_AndEmptyItemsGeneratedTrue()
    {
        try
        {
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));
            await using var factory = new PanelFactory(agent.Url, fixture);
            var ct = TestContext.Current.CancellationToken;
            await factory.EnsureRefreshedAsync(ct);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
            });
            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct);
            login.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var get = await client.GetAsync("/api/workers/s3worker/server-cert", ct);
            get.StatusCode.Should().Be(HttpStatusCode.OK);
            var getBody = await get.Content.ReadAsStringAsync(ct);
            using (var getJson = JsonDocument.Parse(getBody))
            {
                getJson.RootElement.GetProperty("generated").GetBoolean().Should().BeTrue();
                getJson.RootElement.GetProperty("items").GetArrayLength().Should().Be(0);
            }

            foreach (var secret in new[] { "client_ca_pem", "client_ca_key_pem", "key_pem", "cert_pem" })
                getBody.Should().NotContain(secret);
            agent.AdminPanel.WorkerRoutes.Should().Contain("GET /api/admin-panel/workers/s3worker/server-cert");

            agent.AdminPanel.ServerCertPostJson = """
                {"type":"s3worker","generated":true,"items":[{"instance":"s3worker-a","generated":true,"updated_unix":1759330000}]}
                """;
            var post = await client.PostAsync("/api/workers/s3worker/server-cert", null, ct);
            post.StatusCode.Should().Be(HttpStatusCode.OK);
            var postBody = await post.Content.ReadAsStringAsync(ct);
            using (var postJson = JsonDocument.Parse(postBody))
            {
                postJson.RootElement.GetProperty("generated").GetBoolean().Should().BeTrue();
                var item = postJson.RootElement.GetProperty("items")[0];
                item.GetProperty("instance").GetString().Should().Be("s3worker-a");
                item.GetProperty("generated").GetBoolean().Should().BeTrue();
                item.GetProperty("updated_unix").GetInt64().Should().Be(1759330000);
            }

            agent.AdminPanel.ServerCertStatus = StatusCodes.Status503ServiceUnavailable;
            (await client.GetAsync("/api/workers/s3worker/server-cert", ct)).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);
            (await client.PostAsync("/api/workers/s3worker/server-cert", null, ct)).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);

            (await client.GetAsync("/api/workers/etcdnode/server-cert", ct)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
            (await client.PostAsync("/api/workers/etcdnode/server-cert", null, ct)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
            agent.AdminPanel.WorkerRoutes.Should().NotContain(r => r.Contains("/etcdnode/server-cert", StringComparison.Ordinal));

            (await client.GetAsync("/api/workers/unknown/server-cert", ct)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    [Fact]
    public async Task Channel1Unavailable_Returns503_WithoutDroppingCookieSession()
    {
        try
        {
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));
            await using var factory = new PanelFactory(agent.Url, fixture);
            var ct = TestContext.Current.CancellationToken;
            await factory.EnsureRefreshedAsync(ct);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
            });
            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct);
            login.StatusCode.Should().Be(HttpStatusCode.NoContent);

            factory.Services.GetRequiredService<IDiscoveryStore>().Replace([]);

            (await client.PutAsJsonAsync("/api/workers/s3worker/count", new { count = 1 }, ct)).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);
            (await client.GetAsync("/api/workers/s3worker", ct)).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);
            (await client.PostAsync("/api/workers/s3worker/server-cert", null, ct)).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);
            (await client.GetAsync("/api/workers/s3worker/server-cert", ct)).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);
            (await client.GetAsync("/api/auth/me", ct)).StatusCode
                .Should().Be(HttpStatusCode.OK);
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
