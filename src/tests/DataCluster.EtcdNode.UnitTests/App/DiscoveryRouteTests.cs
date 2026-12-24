using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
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

// GET /api/discovery/nodes (07-api.md §3, 09-api-sections.md §1):
// открытый маршрут MapWorkerApi — 200 с массивом узлов от DiscoveryHandler,
// 503 при отказе gateway; метрика etcdnode_api_operations_total — операция
// discovery-nodes с фактическим кодом 200/503.
public class DiscoveryRouteTests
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
        var meter = new Meter("etcdnode-discovery-route-test");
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
        builder.Services.AddSingleton(AdminPanelKeyPolicy.AllowAll);
        builder.Services.AddSingleton(new AdminPanelKeysHandler(gateway, AdminPanelKeyPolicy.AllowAll));
        builder.Services.AddSingleton(new AdminPanelClusterHandler(gateway));
        builder.Services.AddSingleton(new EtcdNodeOptionsProvider(new EtcdNodeOptions()));
        builder.Services.AddSingleton(new PutEtcdConfigHandler(
            new FakeEtcdGateway(new Dictionary<string, string>()),
            ["http://localhost:2379"], TimeProvider.System));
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

    // 200: валидный ключ /etcd/api/* → JSON-массив с записью узла; метрика
    // discovery-nodes/200.
    [Fact]
    public async Task Discovery_200_ReturnsJsonArray_TracksMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Dictionary<string, string>
        {
            ["/etcd/api/etcd-node-1"] =
                """{"url":"https://etcd-node-1:8080","instance":"etcd-node-1","since_unix":1756500000}""",
        };
        var gateway = new FakeEtcdGateway(store);
        var host = await StartHostAsync(gateway, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.GetAsync("/api/discovery/nodes", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().StartWith("[");
        body.Should().Contain("\"instance\":\"etcd-node-1\"");
        host.Measurements.Should().Contain(("discovery-nodes", "200"));
    }

    // 503: отказ gateway RangeAsync → 503; метрика discovery-nodes/503.
    [Fact]
    public async Task Discovery_GatewayFailure_503_TracksMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = new EtcdUnreachableException("etcd down"),
        };
        var host = await StartHostAsync(gateway, ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.GetAsync("/api/discovery/nodes", ct);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("discovery-nodes", "503"));
    }

    // WAF-заглушка self-stop (NodeStopProcess зарегистрирован для вывода
    // параметров эндпоинтов; тесты discovery его не вызывают).
    private sealed class NoopSelfStop : IContainerSelfStop
    {
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }
}
