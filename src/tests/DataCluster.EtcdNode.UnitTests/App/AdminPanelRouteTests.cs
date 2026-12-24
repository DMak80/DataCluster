using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.UnitTests.App;

// Маршруты /api/admin-panel/* на Kestrel-хосте (07-api.md §2,
// 08-operability.md §4): коды ответов, тела и метки
// etcdnode_api_operations_total{operation,code} для config (GET/PUT), keys,
// cluster/members|alarms|maintenance.
public class AdminPanelRouteTests
{
    private sealed record Host(
        WebApplication App,
        MeterListener Listener,
        ConcurrentBag<(string Operation, string Code)> Measurements);

    private static async Task<Host> StartHostAsync(IEtcdGateway gateway, CancellationToken ct)
    {
        var measurements = new ConcurrentBag<(string Operation, string Code)>();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        // MeterListener — ДО создания EtcdApiMetrics (counter создаётся в конструкторе).
        var meter = new Meter("etcdnode-admin-panel-route-test");
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == meter.Name)
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            string? operation = null;
            string? code = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "operation") operation = tag.Value?.ToString();
                else if (tag.Key == "code") code = tag.Value?.ToString();
            }

            if (operation is not null)
                measurements.Add((operation, code ?? ""));
        });
        listener.Start();

        builder.Services.AddSingleton(meter);
        builder.Services.AddSingleton(new EtcdApiMetrics(meter));
        builder.Services.AddSingleton(new DiscoveryHandler(gateway));
        builder.Services.AddSingleton(new EtcdNodeOptionsProvider(new EtcdNodeOptions()));
        builder.Services.AddSingleton(new PutEtcdConfigHandler(
            gateway, ["http://localhost:2379"], TimeProvider.System));
        builder.Services.AddSingleton(AdminPanelKeyPolicy.AllowAll);
        builder.Services.AddSingleton(new AdminPanelKeysHandler(gateway, AdminPanelKeyPolicy.AllowAll));
        builder.Services.AddSingleton(new AdminPanelClusterHandler(gateway));
        builder.Services.AddSingleton<IContainerSelfStop>(new NoopSelfStop());
        builder.Services.AddSingleton(sp => new NodeStopProcess(
            sp.GetRequiredService<IContainerSelfStop>(), "test-node"));
        builder.Services.AddSingleton(new PasswordHandler(
            new EtcdCredentialStore(), new ApiTrustSlot(null, false), _ => { }));

        var app = builder.Build();
        app.MapWorkerApi();
        await app.StartAsync(ct);
        return new Host(app, listener, measurements);
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    // 1. GET config 200 (эффективный конфиг из снапшота), PUT config 200
    // (запись /etcd/config), метрики admin-get-config/200 и admin-put-config/200.
    [Fact]
    public async Task Config_Get200_Put200_TracksMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        fake.Members.Add(new EtcdMember(
            1, "etcd-seed", ["http://etcd-seed:2380"], ["http://localhost:2379"]));
        fake.StatusPayload = new EtcdStatusPayload(null, null, 1, null, null, null);
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var get = await client.GetAsync("/api/admin-panel/config", ct);
        var getBody = await get.Content.ReadAsStringAsync(ct);
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        getBody.Should().Contain("\"source\":\"env-fallback\"");
        host.Measurements.Should().Contain(("admin-get-config", "200"));

        using var put = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":2}"""), ct);
        var putBody = await put.Content.ReadAsStringAsync(ct);
        put.StatusCode.Should().Be(HttpStatusCode.OK);
        putBody.Should().Contain("\"nodes\":2");
        fake.Store.Should().ContainKey("/etcd/config");
        fake.Store["/etcd/config"].Should().Contain("\"nodes\":2");
        host.Measurements.Should().Contain(("admin-put-config", "200"));
    }

    // 2. PUT config: N вне 0..7 — 400; external 1 + N 1 < 3 — 409; метрики с
    // фактическими кодами; декларация не записана.
    [Fact]
    public async Task Config_PutValidation400_AndQuorum409_TracksMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        fake.Members.Add(new EtcdMember(
            1, "etcd-seed", ["http://etcd-seed:2380"], ["http://localhost:2379"]));
        fake.StatusPayload = new EtcdStatusPayload(null, null, 1, null, null, null);
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var invalid = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":8}"""), ct);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        host.Measurements.Should().Contain(("admin-put-config", "400"));

        using var quorum = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":1}"""), ct);
        quorum.StatusCode.Should().Be(HttpStatusCode.Conflict);
        host.Measurements.Should().Contain(("admin-put-config", "409"));

        fake.Store.Should().NotContainKey("/etcd/config");
    }

    // 3. PUT config при отказе gateway (member list) — 503 и метрика 503.
    [Fact]
    public async Task Config_PutGatewayFailure_503_TracksMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            MemberListError = new EtcdUnreachableException("etcd down"),
        };
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.PutAsync(
            "/api/admin-panel/config", Json("""{"nodes":3}"""), ct);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("admin-put-config", "503"));
    }

    // 4. POST keys: 200 с items и запрошенным ключом; пустой prefixes — 400;
    // метрики admin-keys/200 и admin-keys/400.
    [Fact]
    public async Task Keys_200And400_TracksMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        fake.Store["/etcd/config"] = "{}";
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var ok = await client.PostAsync(
            "/api/admin-panel/keys", Json("""{"prefixes":["/etcd/config"]}"""), ct);
        var okBody = await ok.Content.ReadAsStringAsync(ct);
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        okBody.Should().Contain("\"items\"");
        okBody.Should().Contain("/etcd/config");
        host.Measurements.Should().Contain(("admin-keys", "200"));

        using var invalid = await client.PostAsync(
            "/api/admin-panel/keys", Json("""{"prefixes":[]}"""), ct);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        host.Measurements.Should().Contain(("admin-keys", "400"));
    }

    // 5. POST keys при отказе gateway — 503 и метрика admin-keys/503.
    [Fact]
    public async Task Keys_GatewayFailure_503_TracksMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = new EtcdUnreachableException("etcd down"),
        };
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.PostAsync(
            "/api/admin-panel/keys", Json("""{"prefixes":["/etcd/config"]}"""), ct);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("admin-keys", "503"));
    }

    // 6. cluster/*: 200 с телами members/alarms/maintenance и метрики трёх
    // операций с кодом 200.
    [Fact]
    public async Task Cluster_200_TracksMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        fake.Members.Add(new EtcdMember(
            1, "node1", ["http://node1:2380"], ["http://node1:2379"]));
        fake.Alarms.Add(new EtcdAlarm(1, EtcdAlarmType.NoSpace));
        fake.StatusPayload = new EtcdStatusPayload("3.5.21", 1, 1, null, 1, null);
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var members = await client.GetAsync("/api/admin-panel/cluster/members", ct);
        var membersBody = await members.Content.ReadAsStringAsync(ct);
        members.StatusCode.Should().Be(HttpStatusCode.OK);
        membersBody.Should().Contain("node1");
        host.Measurements.Should().Contain(("admin-cluster-members", "200"));

        using var alarms = await client.GetAsync("/api/admin-panel/cluster/alarms", ct);
        var alarmsBody = await alarms.Content.ReadAsStringAsync(ct);
        alarms.StatusCode.Should().Be(HttpStatusCode.OK);
        alarmsBody.Should().Contain("NOSPACE");
        host.Measurements.Should().Contain(("admin-cluster-alarms", "200"));

        using var maintenance = await client.GetAsync("/api/admin-panel/cluster/maintenance", ct);
        var maintenanceBody = await maintenance.Content.ReadAsStringAsync(ct);
        maintenance.StatusCode.Should().Be(HttpStatusCode.OK);
        maintenanceBody.Should().Contain("\"reachable\":true");
        host.Measurements.Should().Contain(("admin-cluster-maintenance", "200"));
    }

    // 7. cluster/* при отказе gateway — 503 на всех трёх маршрутах и метрики
    // с фактическим кодом 503.
    [Fact]
    public async Task Cluster_GatewayFailure_503_TracksMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            MemberListError = new EtcdUnreachableException("etcd down"),
            AlarmError = new EtcdUnreachableException("etcd down"),
        };
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var members = await client.GetAsync("/api/admin-panel/cluster/members", ct);
        members.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("admin-cluster-members", "503"));

        using var alarms = await client.GetAsync("/api/admin-panel/cluster/alarms", ct);
        alarms.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("admin-cluster-alarms", "503"));

        using var maintenance = await client.GetAsync("/api/admin-panel/cluster/maintenance", ct);
        maintenance.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("admin-cluster-maintenance", "503"));
    }

    // WAF-заглушка self-stop (NodeStopProcess зарегистрирован для вывода
    // параметров эндпоинтов; тесты панели его не вызывают).
    private sealed class NoopSelfStop : IContainerSelfStop
    {
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }
}
