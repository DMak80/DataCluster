using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DataCluster.AdminPanel.Etcd.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>Интеграция S3-раздела: чтение проекции, 10 мутаций канала 2 и сводка S3.</summary>
public class S3SectionIntegrationTests(EtcdContainerFixture fixture)
    : IClassFixture<EtcdContainerFixture>
{
    private Dictionary<string, string> S3Keys(string nodeState = "RUNNING", string connectivityState = "DEGRADED")
        => new(fixture.Keys, StringComparer.Ordinal)
        {
            ["/s3/clusters/backups/config"] = """{"platform":"owns3","nodes":1,"created_unix":1000}""",
            ["/s3/clusters/backups/secrets"] = """
                {"root_user":"s3w-backups-root","root_password":"ROOT-PASSWORD-SECRET",
                 "access_key":"ACCESS-KEY-SECRET","secret_key":"SECRET-KEY-SECRET",
                 "access_keys":[{"name":"admin","policy":"readwrite","access_key":"AK-SECRET","secret_key":"SK-SECRET"}]}
                """,
            ["/s3/clusters/backups/endpoints"] = "s3://backups.local:9000",
            ["/s3/clusters/backups/nodes/east1/state"] = nodeState,
            ["/s3/clusters/backups/nodes/east1/placed_on"] = "docker-host-1",
            ["/s3/clusters/backups/nodes/east1/placement"] = """{"docker_host":"docker-host-1"}""",
            ["/s3/clusters/backups/nodes/east1/resources"] = """{"cpu":"2","mem":"4Gi","disk":"20Gi"}""",
            ["/s3/clusters/backups/nodes/east1/usage"] = """{"used_bytes":100,"total_bytes":1000,"updated_unix":1000}""",
            ["/s3/clusters/backups/links"] = """[{"a":"east1","b":"east1"}]""",
            ["/s3/clusters/backups/denylist"] = """[]""",
            ["/s3/clusters/backups/connectivity"] =
                "{\"state\":\"" + connectivityState
                + "\",\"checked_unix\":1000,\"links\":{\"east1\":{\"east1\":\"offline\"}}}",
            ["/s3/clusters/backups/sync"] =
                """{"state":"SYNCED","checked_unix":1000,"pairs":[{"from":"east1","to":"east1","missing":0,"extra":0}]}""",
            ["/s3/clusters/backups/pki/ca_key_pem"] = "PRIVATE-PKI-KEY-SECRET",
        };

    private async Task<(FakeEtcdNodeAgent Agent, FakeS3Worker Worker, PanelFactory Factory, HttpClient Client)>
        StartAsync(Dictionary<string, string> keys, CancellationToken ct)
    {
        var backend = new FakeAdminPanelBackend(keys);
        var agent = await FakeEtcdNodeAgent.StartAsync(
            fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, backend);
        var (workerCert, workerKey) = TestPki.Issue(
            fixture.CaPem, fixture.CaKeyPem, "s3worker-a", TestPki.ServerAuth);
        var worker = await FakeS3Worker.StartAsync(workerCert, workerKey, fixture.CaPem, backend);
        var factory = new PanelFactory(agent.Url, fixture);
        await factory.EnsureRefreshedAsync(ct);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct);
        login.StatusCode.Should().Be(HttpStatusCode.NoContent);
        return (agent, worker, factory, client);
    }

    [Fact]
    public async Task S3ClusterListAndDetails_ComeFromSnapshot_WithoutSecrets()
    {
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var (agent, worker, factory, client) = await StartAsync(S3Keys(), ct);
            await using (agent)
            await using (worker)
            await using (factory)
            using (client)
            {
                var list = await client.GetAsync("/api/s3/clusters", ct);
                list.StatusCode.Should().Be(HttpStatusCode.OK);
                var listBody = await list.Content.ReadAsStringAsync(ct);
                using (var listJson = JsonDocument.Parse(listBody))
                {
                    var items = listJson.RootElement.EnumerateArray().ToArray();
                    items.Should().ContainSingle();
                    items[0].GetProperty("name").GetString().Should().Be("backups");
                    items[0].GetProperty("state").GetString().Should().Be("ACTIVE");
                    items[0].GetProperty("nodesTotal").GetInt32().Should().Be(1);
                    items[0].GetProperty("nodesRunning").GetInt32().Should().Be(1);
                    items[0].GetProperty("connectivityState").GetString().Should().Be("DEGRADED");
                    items[0].GetProperty("syncState").GetString().Should().Be("SYNCED");
                }

                var details = await client.GetAsync("/api/s3/clusters/backups", ct);
                details.StatusCode.Should().Be(HttpStatusCode.OK);
                var detailsBody = await details.Content.ReadAsStringAsync(ct);
                using (var detailsJson = JsonDocument.Parse(detailsBody))
                {
                    detailsJson.RootElement.GetProperty("rootUser").GetString().Should().Be("s3w-backups-root");
                    var keys = detailsJson.RootElement.GetProperty("accessKeys").EnumerateArray().ToArray();
                    keys.Should().ContainSingle();
                    keys[0].GetProperty("name").GetString().Should().Be("admin");
                    keys[0].GetProperty("policy").GetString().Should().Be("readwrite");
                    detailsJson.RootElement.GetProperty("nodes")[0]
                        .GetProperty("usage").GetProperty("usedBytes").GetInt64().Should().Be(100);
                }

                foreach (var secret in new[]
                         { "root_password", "access_key", "secret_key", "private_key_pem", "ROOT-PASSWORD-SECRET", "PRIVATE-PKI-KEY-SECRET" })
                {
                    listBody.Should().NotContain(secret);
                    detailsBody.Should().NotContain(secret);
                }

                (await client.GetAsync("/api/s3/clusters/absent", ct)).StatusCode
                    .Should().Be(HttpStatusCode.NotFound);
                agent.AdminPanel.S3WorkerRoutes.Should().BeEmpty();
            }
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    [Fact]
    public async Task CreateCluster_ProxiesToChannel2_WithPlatformOwns3()
    {
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var backend = new FakeAdminPanelBackend(S3Keys());
            var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, backend);
            var (workerCert, workerKey) = TestPki.Issue(
                fixture.CaPem, fixture.CaKeyPem, "s3worker-a", TestPki.ServerAuth);
            var worker = await FakeS3Worker.StartAsync(workerCert, workerKey, fixture.CaPem, backend);
            await using (agent)
            await using (worker)
            {
                await using var factory = new PanelFactory(agent.Url, fixture);
                await factory.EnsureRefreshedAsync(ct);
                using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
                {
                    AllowAutoRedirect = false,
                    HandleCookies = true,
                });
                (await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct))
                    .StatusCode.Should().Be(HttpStatusCode.NoContent);

                var create = await client.PostAsJsonAsync("/api/s3/clusters", new
                {
                    name = "backups",
                    etcdBackup = true,
                    instances = new[] { new { name = "east1", placement = new { dockerHost = "h1" } } },
                }, ct);
                create.StatusCode.Should().Be(HttpStatusCode.Created);
                backend.S3WorkerRoutes.Should().Contain("POST /api/s3/clusters");
                backend.S3WorkerBodies.Should().Contain(b =>
                    b.Contains("\"platform\":\"owns3\"", StringComparison.Ordinal)
                    && b.Contains("\"etcdBackup\":true", StringComparison.Ordinal)
                    && b.Contains("\"docker_host\":\"h1\"", StringComparison.Ordinal));

                backend.S3WorkerStatus = StatusCodes.Status422UnprocessableEntity;
                (await client.PostAsJsonAsync("/api/s3/clusters", new { name = "backups", instances = Array.Empty<object>() }, ct))
                    .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

                backend.S3WorkerStatus = StatusCodes.Status409Conflict;
                (await client.PostAsJsonAsync("/api/s3/clusters", new { name = "backups", instances = Array.Empty<object>() }, ct))
                    .StatusCode.Should().Be(HttpStatusCode.Conflict);

                var beforeInvalid = backend.S3WorkerRoutes.Count(r => r == "POST /api/s3/clusters");
                (await client.PostAsJsonAsync("/api/s3/clusters", new { name = "BAD-NAME", instances = Array.Empty<object>() }, ct))
                    .StatusCode.Should().Be(HttpStatusCode.BadRequest);
                backend.S3WorkerRoutes.Count(r => r == "POST /api/s3/clusters").Should().Be(beforeInvalid);
            }
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    [Fact]
    public async Task DeleteAndAllMutations_ProxyStatusesAndPaths()
    {
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var backend = new FakeAdminPanelBackend(S3Keys());
            var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, backend);
            var (workerCert, workerKey) = TestPki.Issue(
                fixture.CaPem, fixture.CaKeyPem, "s3worker-a", TestPki.ServerAuth);
            var worker = await FakeS3Worker.StartAsync(workerCert, workerKey, fixture.CaPem, backend);
            await using (agent)
            await using (worker)
            {
                await using var factory = new PanelFactory(agent.Url, fixture);
                await factory.EnsureRefreshedAsync(ct);
                using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
                {
                    AllowAutoRedirect = false,
                    HandleCookies = true,
                });
                (await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct))
                    .StatusCode.Should().Be(HttpStatusCode.NoContent);

                async Task Check(HttpRequestMessage request, int workerStatus, string? bodyContains = null)
                {
                    backend.S3WorkerStatus = workerStatus;
                    using var response = await client.SendAsync(request, ct);
                    response.StatusCode.Should().Be((HttpStatusCode)workerStatus);
                    if (bodyContains is not null)
                        backend.S3WorkerBodies.Should().Contain(b => b.Contains(bodyContains, StringComparison.Ordinal));
                }

                await Check(new HttpRequestMessage(HttpMethod.Delete, "/api/s3/clusters/backups"), 202);
                await Check(new HttpRequestMessage(HttpMethod.Post, "/api/s3/clusters/backups/nodes")
                {
                    Content = JsonContent.Create(new
                    {
                        name = "west1",
                        placement = new { dockerHost = "h2" },
                        resources = new { cpu = "2", memGi = 4, diskGi = 20 },
                    }),
                }, 201, "\"docker_host\":\"h2\"");
                backend.S3WorkerBodies.Should().Contain(b =>
                    b.Contains("\"mem\":\"4Gi\"", StringComparison.Ordinal)
                    && b.Contains("\"disk\":\"20Gi\"", StringComparison.Ordinal));
                await Check(new HttpRequestMessage(HttpMethod.Delete, "/api/s3/clusters/backups/nodes/east1"), 202);
                await Check(new HttpRequestMessage(HttpMethod.Put, "/api/s3/clusters/backups/nodes/east1/resources")
                {
                    Content = JsonContent.Create(new { cpu = "4", memGi = 8, diskGi = 40 }),
                }, 200, "\"mem\":\"8Gi\"");
                backend.S3WorkerBodies.Should().Contain(b => b.Contains("\"disk\":\"40Gi\"", StringComparison.Ordinal));
                await Check(new HttpRequestMessage(HttpMethod.Put, "/api/s3/clusters/backups/links")
                {
                    Content = JsonContent.Create(new { links = new[] { new { a = "east1", b = "west1" } } }),
                }, 202, "\"links\"");
                await Check(new HttpRequestMessage(HttpMethod.Post, "/api/s3/clusters/backups/nodes/east1/deny"), 202);
                await Check(new HttpRequestMessage(HttpMethod.Post, "/api/s3/clusters/backups/nodes/east1/allow"), 202);
                await Check(new HttpRequestMessage(HttpMethod.Post, "/api/s3/clusters/backups/rotations"), 201);
                await Check(new HttpRequestMessage(HttpMethod.Post, "/api/s3/clusters/backups/sync-probe"), 202);

                backend.S3WorkerRoutes.Should().Contain([
                    "DELETE /api/s3/clusters/backups",
                    "POST /api/s3/clusters/backups/nodes",
                    "DELETE /api/s3/clusters/backups/nodes/east1",
                    "PUT /api/s3/clusters/backups/nodes/east1/resources",
                    "PUT /api/s3/clusters/backups/links",
                    "POST /api/s3/clusters/backups/nodes/east1/deny",
                    "POST /api/s3/clusters/backups/nodes/east1/allow",
                    "POST /api/s3/clusters/backups/rotations",
                    "POST /api/s3/clusters/backups/sync-probe",
                ]);

                backend.S3WorkerStatus = StatusCodes.Status404NotFound;
                (await client.PostAsync("/api/s3/clusters/backups/sync-probe", null, ct)).StatusCode
                    .Should().Be(HttpStatusCode.NotFound);
                backend.S3WorkerStatus = StatusCodes.Status503ServiceUnavailable;
                (await client.PostAsync("/api/s3/clusters/backups/sync-probe", null, ct)).StatusCode
                    .Should().Be(HttpStatusCode.ServiceUnavailable);
            }
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    [Fact]
    public async Task S3Mutations_RequireActiveChannel1Address_AndExpose401OnlyForCookie()
    {
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var backend = new FakeAdminPanelBackend(S3Keys());
            var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, backend);
            var (workerCert, workerKey) = TestPki.Issue(
                fixture.CaPem, fixture.CaKeyPem, "s3worker-a", TestPki.ServerAuth);
            var worker = await FakeS3Worker.StartAsync(workerCert, workerKey, fixture.CaPem, backend);
            await using (agent)
            await using (worker)
            {
                var factory = new PanelFactory(agent.Url, fixture);
                await factory.EnsureRefreshedAsync(ct);
                await using (factory)
                {
                    using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
                    {
                        AllowAutoRedirect = false,
                        HandleCookies = true,
                    });
                    (await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct))
                        .StatusCode.Should().Be(HttpStatusCode.NoContent);

                    backend.WorkersJson = """{"items":[]}""";
                    (HttpMethod Method, string Path, object? Body)[] mutations =
                    [
                        (HttpMethod.Delete, "/api/s3/clusters/backups", null),
                        (HttpMethod.Post, "/api/s3/clusters/backups/nodes", new
                        {
                            name = "west1", placement = new { dockerHost = "h2" },
                        }),
                        (HttpMethod.Delete, "/api/s3/clusters/backups/nodes/east1", null),
                        (HttpMethod.Put, "/api/s3/clusters/backups/nodes/east1/resources",
                            new { cpu = "2", memGi = 4 }),
                        (HttpMethod.Put, "/api/s3/clusters/backups/links",
                            new { links = new[] { new { a = "east1", b = "west1" } } }),
                        (HttpMethod.Post, "/api/s3/clusters/backups/nodes/east1/deny", null),
                        (HttpMethod.Post, "/api/s3/clusters/backups/nodes/east1/allow", null),
                        (HttpMethod.Post, "/api/s3/clusters/backups/rotations", null),
                        (HttpMethod.Post, "/api/s3/clusters/backups/sync-probe", null),
                    ];
                    foreach (var (method, path, payload) in mutations)
                    {
                        using var request = new HttpRequestMessage(method, path);
                        if (payload is not null)
                            request.Content = JsonContent.Create(payload);
                        using var response = await client.SendAsync(request, ct);
                        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
                    }
                    (await client.PostAsJsonAsync("/api/s3/clusters", new { name = "new", instances = Array.Empty<object>() }, ct))
                        .StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
                    backend.S3WorkerRoutes.Should().BeEmpty();

                    (await client.GetAsync("/api/auth/me", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

                    using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions
                    {
                        AllowAutoRedirect = false,
                        HandleCookies = false,
                    });
                    (await anonymous.GetAsync("/api/s3/clusters", ct)).StatusCode
                        .Should().Be(HttpStatusCode.Unauthorized);
                }
            }
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    [Fact]
    public async Task Overview_IncludesS3Summary_AndAlertsIncludeS3Kinds()
    {
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var (agent, worker, factory, client) = await StartAsync(
                S3Keys(nodeState: "NOT_INITIALIZED", connectivityState: "DEGRADED"), ct);
            await using (agent)
            await using (worker)
            await using (factory)
            using (client)
            {
                var overview = await client.GetAsync("/api/overview", ct);
                overview.StatusCode.Should().Be(HttpStatusCode.OK);
                using var json = JsonDocument.Parse(await overview.Content.ReadAsStringAsync(ct));
                var s3 = json.RootElement.GetProperty("s3");
                s3.GetProperty("clustersTotal").GetInt32().Should().Be(1);
                s3.GetProperty("nodesTotal").GetInt32().Should().Be(1);
                s3.GetProperty("nodesRunning").GetInt32().Should().Be(0);
                s3.GetProperty("alertsCritical").GetInt32().Should().BeGreaterThanOrEqualTo(1);
                s3.GetProperty("alertsWarning").GetInt32().Should().BeGreaterThanOrEqualTo(1);

                var alerts = await client.GetAsync("/api/alerts", ct);
                using var alertsJson = JsonDocument.Parse(await alerts.Content.ReadAsStringAsync(ct));
                var all = alertsJson.RootElement.EnumerateArray().ToArray();
                s3.GetProperty("alertsCritical").GetInt32().Should().Be(all.Count(a =>
                    (a.GetProperty("kind").GetString()?.StartsWith("s3-", StringComparison.Ordinal) == true
                     || a.GetProperty("target").GetString() == "s3worker")
                    && a.GetProperty("severity").GetString() == "critical"));
                s3.GetProperty("alertsWarning").GetInt32().Should().Be(all.Count(a =>
                    (a.GetProperty("kind").GetString()?.StartsWith("s3-", StringComparison.Ordinal) == true
                     || a.GetProperty("target").GetString() == "s3worker")
                    && a.GetProperty("severity").GetString() == "warning"));

                var filtered = await client.GetAsync("/api/alerts?kind=s3-node-not-running", ct);
                using var filteredJson = JsonDocument.Parse(await filtered.Content.ReadAsStringAsync(ct));
                var matching = filteredJson.RootElement.EnumerateArray().ToArray();
                matching.Should().ContainSingle()
                    .Which.GetProperty("id").GetString().Should().Be("s3-node-not-running:backups");
            }
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }

    [Fact]
    public async Task S3GetEndpoints_Return503_BeforeFirstSnapshot()
    {
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var backend = new FakeAdminPanelBackend(S3Keys());
            var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, backend);
            var (workerCert, workerKey) = TestPki.Issue(
                fixture.CaPem, fixture.CaKeyPem, "s3worker-a", TestPki.ServerAuth);
            var worker = await FakeS3Worker.StartAsync(workerCert, workerKey, fixture.CaPem, backend);
            await using (agent)
            await using (worker)
            {
                var factory = new PanelFactory(agent.Url, fixture);
                await using (factory)
                {
                    // Загружаем только настройки для логина; тик снапшота НЕ запускаем.
                    _ = factory.CreateClient();
                    (await factory.Services.GetRequiredService<PanelSettingsRefresher>()
                        .RefreshOnceAsync(ct)).IsSuccess.Should().BeTrue();
                    using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
                    {
                        AllowAutoRedirect = false,
                        HandleCookies = true,
                    });
                    (await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, ct))
                        .StatusCode.Should().Be(HttpStatusCode.NoContent);

                    (await client.GetAsync("/api/s3/clusters", ct)).StatusCode
                        .Should().Be(HttpStatusCode.ServiceUnavailable);
                    (await client.GetAsync("/api/s3/clusters/backups", ct)).StatusCode
                        .Should().Be(HttpStatusCode.ServiceUnavailable);
                    backend.S3WorkerRoutes.Should().BeEmpty();
                }
            }
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
