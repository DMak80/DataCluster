using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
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

// Маршрут GET /api/admin-panel/workers/{type} на Kestrel-хосте
// (07-api.md §2, 08-operability.md §4): коды 200/404/503, тело и метрика
// etcdnode_api_operations_total{operation="admin-get-workers",code}.
public class AdminPanelWorkersRouteTests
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
        var meter = new Meter("etcdnode-admin-panel-workers-route-test");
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

        // Все обработчики ApiModule регистрируются в DI: .NET 11 строит метаданные
        // всех маршрутов при первом запросе (не только вызываемого).
        builder.Services.AddSingleton(meter);
        builder.Services.AddSingleton(new EtcdApiMetrics(meter));
        builder.Services.AddSingleton(new DiscoveryHandler(gateway));
        builder.Services.AddSingleton(new EtcdNodeOptionsProvider(new EtcdNodeOptions()));
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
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

    // 1. Валидная свежая отметка — 200 с items и метрика admin-get-workers/200.
    [Fact]
    public async Task WorkersGet_200_ItemsAndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var heartbeat = new WorkerHeartbeat("https://w1:8080", true, unix, unix);
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [WorkerCoordinationKeys.Heartbeat("s3worker", "w1")] = heartbeat.ToJson(),
        });
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.GetAsync("/api/admin-panel/workers/s3worker", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().Contain("\"items\"");
        body.Should().Contain("\"instance\":\"w1\"");
        body.Should().Contain("\"status\":\"ACTIVE\"");
        body.Should().Contain("\"last_seen_unix\"");
        host.Measurements.Should().Contain(("admin-get-workers", "200"));
    }

    // 2. Неизвестный тип воркера — 404 и метрика admin-get-workers/404.
    [Fact]
    public async Task WorkersGet_UnknownType_404_AndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.GetAsync("/api/admin-panel/workers/unknown", ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        fake.RangeCalls.Should().Be(0);
        host.Measurements.Should().Contain(("admin-get-workers", "404"));
    }

    // 3. Отказ чтения etcd — 503 и метрика admin-get-workers/503.
    [Fact]
    public async Task WorkersGet_GatewayFailure_503_AndMetric()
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

        using var response = await client.GetAsync("/api/admin-panel/workers/s3worker", ct);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("admin-get-workers", "503"));
    }

    // WAF-заглушка self-stop (NodeStopProcess зарегистрирован для вывода
    // параметров эндпоинтов; тесты панели его не вызывают).
    private sealed class NoopSelfStop : IContainerSelfStop
    {
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }
}
