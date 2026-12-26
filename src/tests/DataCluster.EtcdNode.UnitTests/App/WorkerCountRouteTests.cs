using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.UnitTests.App;

// Маршрут PUT /api/admin-panel/workers/{type}/count на Kestrel-хосте
// (07-api.md §2, 08-operability.md §4): коды 200/400/404/409/503, тело и метрика
// etcdnode_api_operations_total{operation="admin-put-worker-count",code}.
public class WorkerCountRouteTests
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
        var meter = new Meter("etcdnode-admin-put-worker-count-route-test");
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

        // Полный DI из AdminPanelWorkersRouteTests.cs плюс WorkerCountHandler.
        builder.Services.AddSingleton(meter);
        builder.Services.AddSingleton(new EtcdApiMetrics(meter));
        builder.Services.AddSingleton(new DiscoveryHandler(gateway));
        builder.Services.AddSingleton(new EtcdNodeOptionsProvider(new EtcdNodeOptions()));
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        var configHandler = new PutEtcdConfigHandler(gateway, ["http://localhost:2379"], TimeProvider.System);
        builder.Services.AddSingleton(configHandler);
        builder.Services.AddSingleton(new WorkerCountHandler(
            gateway, ["http://localhost:2379"], configHandler, TimeProvider.System));
        builder.Services.AddSingleton(AdminPanelKeyPolicy.AllowAll);
        builder.Services.AddSingleton(new AdminPanelKeysHandler(gateway, AdminPanelKeyPolicy.AllowAll));
        builder.Services.AddSingleton(new AdminPanelClusterHandler(gateway));
        builder.Services.AddSingleton<IContainerSelfStop>(new NoopSelfStop());
        builder.Services.AddSingleton(sp => new NodeStopProcess(
            sp.GetRequiredService<IContainerSelfStop>(), "test-node"));
        builder.Services.AddSingleton(new PasswordHandler(
            new EtcdCredentialStore(), new ApiTrustSlot(null, false), _ => { }));
        builder.Services.AddSingleton(new WorkerCoordinationStore(gateway));
        builder.Services.AddSingleton<AdminPanelWorkersHandler>(sp => new AdminPanelWorkersHandler(
            sp.GetRequiredService<WorkerCoordinationStore>(),
            sp.GetRequiredService<EtcdNodeOptionsProvider>(),
            sp.GetRequiredService<TimeProvider>()));

        var app = builder.Build();
        app.MapWorkerApi();
        await app.StartAsync(ct);
        return new Host(app, listener, measurements);
    }

    private static FakeEtcdGateway GatewayWithLeader()
    {
        var fake = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            StatusPayload = new EtcdStatusPayload("3.5.21", null, 1UL, null, null, 1),
        };
        fake.Members.Add(new EtcdMember(1, "etcd-seed", ["http://etcd-seed:2380"], ["http://etcd-seed:2379"]));
        fake.Members.Add(new EtcdMember(2, "etcd2", ["http://etcd2:2380"], ["http://etcd2:2379"]));
        return fake;
    }

    private static StringContent Body(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static async Task<(HttpStatusCode Status, string Body, Host Host)> PutAsync(
        Host host, string type, string json, CancellationToken ct)
    {
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };
        using var response = await client.PutAsync($"/api/admin-panel/workers/{type}/count", Body(json), ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(ct), host);
    }

    // 7. 200, тело {"type":"s3worker","count":2} и метрика admin-put-worker-count/200.
    [Fact]
    public async Task WorkersCountPut_200_ItemsAndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = GatewayWithLeader();
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        var (status, body, measurements) = await PutAsync(host, "s3worker", "{\"count\":2}", ct);

        status.Should().Be(HttpStatusCode.OK);
        body.Should().Contain("\"type\":\"s3worker\"");
        body.Should().Contain("\"count\":2");
        fake.Store[WorkerCountKeys.CountKey("s3worker")].Should().Be("2");
        measurements.Measurements.Should().Contain(("admin-put-worker-count", "200"));
    }

    // 8. 400 (невалидное тело), 404 (неизвестный тип), 409 (кворум etcdnode) и метрики.
    [Fact]
    public async Task WorkersCountPut_400_404_409_AndMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = GatewayWithLeader();
        fake.Store[SettingsKeys.InstallationId] = "8e52";
        fake.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(3, 42);
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        (await PutAsync(host, "s3worker", "{\"count\":-1}", ct)).Status
            .Should().Be(HttpStatusCode.BadRequest);
        (await PutAsync(host, "unknown", "{\"count\":1}", ct)).Status
            .Should().Be(HttpStatusCode.NotFound);
        (await PutAsync(host, "etcdnode", "{\"count\":0}", ct)).Status
            .Should().Be(HttpStatusCode.Conflict);

        host.Measurements.Should().Contain(("admin-put-worker-count", "400"));
        host.Measurements.Should().Contain(("admin-put-worker-count", "404"));
        host.Measurements.Should().Contain(("admin-put-worker-count", "409"));
    }

    // 9. Лидер etcd не определён — 503 и метрика admin-put-worker-count/503.
    [Fact]
    public async Task WorkersCountPut_LeaderUndefined_503_AndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        var (status, _, measurements) = await PutAsync(host, "s3worker", "{\"count\":2}", ct);

        status.Should().Be(HttpStatusCode.ServiceUnavailable);
        measurements.Measurements.Should().Contain(("admin-put-worker-count", "503"));
    }

    // WAF-заглушка self-stop (NodeStopProcess зарегистрирован для вывода
    // параметров эндпоинтов; тесты панели его не вызывают).
    private sealed class NoopSelfStop : IContainerSelfStop
    {
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }
}
