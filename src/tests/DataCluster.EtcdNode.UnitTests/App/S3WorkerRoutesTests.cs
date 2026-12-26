using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.UnitTests.App;

// Секция /api/s3worker/* на Kestrel-хосте (arch/etcdnode/07-api.md §2,
// 08-operability.md §4, 09-api-sections.md §2): 5 POST-маршрутов, коды
// 200/400/503, 404 на неизвестную операцию и метрики
// etcdnode_api_operations_total{operation,code}.
public class S3WorkerRoutesTests
{
    private const string Type = "s3worker";
    private const string Instance = "inst-a";
    private const string DnsA = "s3worker-0123456789abcdef";
    private const string Endpoint = "http://localhost:2379";
    private const string LeaderUrl = "http://leader:2379";
    private const ulong LeaderMemberId = 42;
    private const string SettingsKey = "/s3/clusters/g1/config";
    private const string HeartbeatKey = "/workers/coordination/s3worker/heartbeats/w1";

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
    private static readonly (string CaPem, string CaKeyPem) Ca = TestPki.GenerateCa("api-tls-s3worker-routes-unit");

    private sealed record Host(
        WebApplication App,
        MeterListener Listener,
        ConcurrentBag<(string Operation, string Code)> Measurements);

    // Заглушка self-stop для маршрута POST /api/etcd/stop (по образцу WorkerCountRouteTests).
    private sealed class NoopSelfStop : IContainerSelfStop
    {
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    // Засев главного CA и фактов лидера etcd: без StatusPayload.LeaderMemberId
    // и Members с ClientUrls[0] EtcdLeaderEndpoint.ResolveAsync даст 503 вместо 200.
    private static FakeEtcdGateway CreateGateway()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
                new ApiTlsServerMaterial(
                    Ca.CaPem, Ca.CaPem, Ca.CaPem, Ca.CaKeyPem,
                    Now.ToUnixTimeSeconds(), "seed")),
        });
        gateway.StatusPayload = new EtcdStatusPayload(null, null, LeaderMemberId, null, null, null);
        gateway.Members.Add(new EtcdMember(LeaderMemberId, "leader", [], [LeaderUrl]));
        return gateway;
    }

    private static async Task<Host> StartHostAsync(FakeEtcdGateway gateway, CancellationToken ct)
    {
        var measurements = new ConcurrentBag<(string Operation, string Code)>();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        // MeterListener — ДО создания EtcdApiMetrics (counter создаётся в конструкторе).
        var meter = new Meter("etcdnode-s3worker-routes-test");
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

        // DI существующих маршрутов ApiModule по образцу WorkerCountRouteTests.cs:32–91.
        builder.Services.AddSingleton(meter);
        builder.Services.AddSingleton(new EtcdApiMetrics(meter));
        builder.Services.AddSingleton(new DiscoveryHandler(gateway));
        builder.Services.AddSingleton(new EtcdNodeOptionsProvider(new EtcdNodeOptions()));
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        var configHandler = new PutEtcdConfigHandler(gateway, [Endpoint], TimeProvider.System);
        builder.Services.AddSingleton(configHandler);
        builder.Services.AddSingleton(new WorkerCountHandler(
            gateway, [Endpoint], configHandler, TimeProvider.System));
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

        // DI секции /api/s3worker/*: обработчики и ядро выпуска серверных сертов.
        builder.Services.AddSingleton<IEtcdGateway>(gateway);
        builder.Services.AddSingleton<S3WorkerSettingsStore>();
        builder.Services.AddSingleton<S3WorkerSettingsHandler>();
        builder.Services.AddSingleton(sp => new S3WorkerHeartbeatHandler(
            sp.GetRequiredService<WorkerCoordinationStore>(),
            sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton(sp => new WorkerServerCertIssuer(
            gateway,
            [Endpoint],
            (_, _) => Task.FromResult(Result<IReadOnlyList<WorkerContainerInfo>>.Success(
                [new WorkerContainerInfo(Instance, DnsA)])),
            TimeProvider.System,
            new CapturingLogger<WorkerServerCertIssuer>()));
        builder.Services.AddSingleton(sp => new S3WorkerServerCertHandler(
            sp.GetRequiredService<WorkerServerCertIssuer>()));

        var app = builder.Build();
        app.MapWorkerApi();
        await app.StartAsync(ct);
        return new Host(app, listener, measurements);
    }

    private static StringContent Body(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static async Task<(HttpStatusCode Status, string Body)> PostAsync(
        Host host, string path, string json, CancellationToken ct)
    {
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };
        using var response = await client.PostAsync(path, Body(json), ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(ct));
    }

    private static string[] FieldNames(JsonElement element)
        => element.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    // 1. POST /api/s3worker/settings → 200 {"written":1} и метрика s3worker-settings/200.
    [Fact]
    public async Task SettingsPost_200_WrittenAndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = CreateGateway();
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        var (status, body) = await PostAsync(
            host, "/api/s3worker/settings",
            """{"items":[{"key":"/s3/clusters/g1/config","value_b64":"e30="}]}""", ct);

        status.Should().Be(HttpStatusCode.OK);
        body.Should().Be("""{"written":1}""");
        fake.Store[SettingsKey].Should().Be("{}");
        host.Measurements.Should().Contain(("s3worker-settings", "200"));
    }

    // 2. POST /api/s3worker/settings/read → 200 {"items":[...]} и метрика s3worker-settings-read/200.
    [Fact]
    public async Task SettingsReadPost_200_ItemsAndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = CreateGateway();
        fake.Store[SettingsKey] = "{}";
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        var (status, body) = await PostAsync(
            host, "/api/s3worker/settings/read",
            """{"prefixes":["/s3/clusters/g1/"]}""", ct);

        status.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(body);
        var items = doc.RootElement.GetProperty("items");
        items.GetArrayLength().Should().Be(1);
        var item = items[0];
        item.GetProperty("key").GetString().Should().Be(SettingsKey);
        item.GetProperty("value_b64").GetString().Should().Be("e30=");
        item.GetProperty("mod_revision").GetUInt64().Should().Be(1);
        item.GetProperty("version").GetUInt64().Should().Be(1);
        host.Measurements.Should().Contain(("s3worker-settings-read", "200"));
    }

    // 3. POST /api/s3worker/settings/delete → 200 {"deleted":1} и метрика s3worker-settings-delete/200.
    [Fact]
    public async Task SettingsDeletePost_200_DeletedAndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = CreateGateway();
        fake.Store[SettingsKey] = "{}";
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        var (status, body) = await PostAsync(
            host, "/api/s3worker/settings/delete",
            """{"prefixes":["/s3/clusters/g1/config"]}""", ct);

        status.Should().Be(HttpStatusCode.OK);
        body.Should().Be("""{"deleted":1}""");
        fake.Store.Should().NotContainKey(SettingsKey);
        host.Measurements.Should().Contain(("s3worker-settings-delete", "200"));
    }

    // 4. POST /api/s3worker/heartbeat → 200 {"accepted":true} и метрика s3worker-heartbeat/200.
    [Fact]
    public async Task HeartbeatPost_200_AcceptedAndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = CreateGateway();
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        var (status, body) = await PostAsync(
            host, "/api/s3worker/heartbeat",
            """{"instance":"w1","address":"https://s3worker-0123456789abcdef:8080","leader_claim":true,"unix":1699999995}""", ct);

        status.Should().Be(HttpStatusCode.OK);
        body.Should().Be("""{"accepted":true}""");
        fake.Store.Should().ContainKey(HeartbeatKey);
        host.Measurements.Should().Contain(("s3worker-heartbeat", "200"));
    }

    // 5. POST /api/s3worker/server-cert → 200 ровно 4 поля и метрика s3worker-server-cert/200.
    [Fact]
    public async Task ServerCertPost_200_FourFieldsAndMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = CreateGateway();
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        var (status, body) = await PostAsync(
            host, "/api/s3worker/server-cert", """{"instance":"inst-a"}""", ct);

        status.Should().Be(HttpStatusCode.OK);
        body.Should().NotContain("client_ca_key_pem");
        body.Should().NotContain(Ca.CaKeyPem);
        using var doc = JsonDocument.Parse(body);
        FieldNames(doc.RootElement).Should().Equal("ca_pem", "cert_pem", "key_pem", "updated_unix");
        doc.RootElement.GetProperty("ca_pem").GetString().Should().Be(Ca.CaPem);
        doc.RootElement.GetProperty("updated_unix").GetInt64().Should().BeGreaterThan(0);
        fake.Store.Should().ContainKey(EtcdDomainKeys.WorkerServerCertKey(Type, Instance));
        host.Measurements.Should().Contain(("s3worker-server-cert", "200"));
    }

    // 6. Все 5 маршрутов: невалидное тело → 400 и метрика "400"; /api/s3worker/ping → 404.
    [Fact]
    public async Task AllRoutes_InvalidBody_400_AndMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = CreateGateway();
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        (string Path, string Body, string Operation)[] cases =
        [
            ("/api/s3worker/settings", """{"items":[]}""", "s3worker-settings"),
            ("/api/s3worker/settings/read", """{"prefixes":[]}""", "s3worker-settings-read"),
            ("/api/s3worker/settings/delete", """{"prefixes":[]}""", "s3worker-settings-delete"),
            ("/api/s3worker/heartbeat", "{}", "s3worker-heartbeat"),
            ("/api/s3worker/server-cert", "{}", "s3worker-server-cert"),
        ];
        foreach (var (path, json, operation) in cases)
        {
            var (status, _) = await PostAsync(host, path, json, ct);
            status.Should().Be(HttpStatusCode.BadRequest, $"маршрут: {path}");
            host.Measurements.Should().Contain((operation, "400"));
        }

        var (pingStatus, _) = await PostAsync(host, "/api/s3worker/ping", "{}", ct);
        pingStatus.Should().Be(HttpStatusCode.NotFound);
        fake.TxnCalls.Should().Be(0);
        fake.RangeCalls.Should().Be(0);
        host.Measurements.Should().NotContain(m => m.Operation.StartsWith("s3worker-", StringComparison.Ordinal)
            && m.Code == "200");
    }

    // 7. Все 5 операций: отдельная инъекция отказа FakeEtcdGateway → 503 и метрика "503".
    [Fact]
    public async Task AllRoutes_EtcdFailure_503_AndMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = CreateGateway();
        var host = await StartHostAsync(fake, ct);
        using var _app = host.App;
        using var _listener = host.Listener;

        // POST /settings — отказ TxnAsync батч-записи.
        fake.TxnError = new ApplicationException("txn failed");
        var (settingsStatus, _) = await PostAsync(
            host, "/api/s3worker/settings",
            """{"items":[{"key":"/s3/clusters/g1/config","value_b64":"e30="}]}""", ct);
        settingsStatus.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("s3worker-settings", "503"));
        fake.TxnError = null;

        // POST /settings/read — отказ RangeAsync.
        fake.RangeError = new ApplicationException("range failed");
        var (readStatus, _) = await PostAsync(
            host, "/api/s3worker/settings/read", """{"prefixes":["/s3/clusters/g1/"]}""", ct);
        readStatus.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("s3worker-settings-read", "503"));
        fake.RangeError = null;

        // POST /settings/delete — отказ RangeAsync.
        fake.RangeError = new ApplicationException("range failed");
        var (deleteStatus, _) = await PostAsync(
            host, "/api/s3worker/settings/delete", """{"prefixes":["/s3/clusters/g1/config"]}""", ct);
        deleteStatus.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("s3worker-settings-delete", "503"));
        fake.RangeError = null;

        // POST /heartbeat — отказ PutAsync по точному ключу отметки.
        fake.FailPutKeys.Add(HeartbeatKey);
        var (heartbeatStatus, _) = await PostAsync(
            host, "/api/s3worker/heartbeat",
            """{"instance":"w1","address":"https://s3worker-0123456789abcdef:8080","leader_claim":true,"unix":1699999995}""", ct);
        heartbeatStatus.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("s3worker-heartbeat", "503"));
        fake.FailPutKeys.Clear();

        // POST /server-cert — отказ GetAsync чтения главного CA.
        fake.GetError = new ApplicationException("get failed");
        var (certStatus, _) = await PostAsync(
            host, "/api/s3worker/server-cert", """{"instance":"inst-a"}""", ct);
        certStatus.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Measurements.Should().Contain(("s3worker-server-cert", "503"));
        fake.GetError = null;
    }
}
