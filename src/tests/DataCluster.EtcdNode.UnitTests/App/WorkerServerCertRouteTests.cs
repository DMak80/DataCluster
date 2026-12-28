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
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Маршруты POST/GET /api/admin-panel/workers/{type}/server-cert на Kestrel-хосте
// (07-api.md §2, 08-operability.md §4): коды 200/404/503, тела с items и метки
// admin-post-worker-server-cert / admin-get-worker-server-cert.
public class WorkerServerCertRouteTests
{
    private const string Type = "s3worker";
    private const string InstanceA = "inst-a";
    private const string InstanceB = "inst-b";
    private const string DnsA = "s3worker-0123456789abcdef";
    private const string DnsB = "s3worker-fedcba9876543210";
    private const string Follower = "http://follower:2379";
    private const string Leader = "http://leader:2379";

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly (string CaPem, string CaKeyPem) Ca = TestPki.GenerateCa("api-tls-route");
    private static readonly ApiTlsCaMaterial CaMaterial = new(Ca.CaPem, Ca.CaKeyPem);

    private sealed record Host(
        WebApplication App,
        MeterListener Listener,
        ConcurrentBag<(string Operation, string Code)> Measurements);

    private static FakeEtcdGateway CreateGateway()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        gateway.Store[EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
            new ApiTlsServerMaterial("CERT", "KEY", Ca.CaPem, Ca.CaKeyPem, Now.ToUnixTimeSeconds(), "seed"));
        gateway.StatusHandler = _ => Result<EtcdStatusPayload>.Success(new(null, null, 42, null, null, null));
        gateway.Members.Add(new EtcdMember(42, "leader", [], [Leader]));
        return gateway;
    }

    private static void StoreValidCert(FakeEtcdGateway gateway, string instance, string dns, long updatedUnix)
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueWorkerServer(CaMaterial, dns, Now);
        gateway.Store[EtcdDomainKeys.WorkerServerCertKey(Type, instance)] = ApiTlsJson.SerializeWorkerServer(
            new ApiTlsWorkerServerMaterial(certPem, keyPem, updatedUnix, "etcdnode"));
    }

    private static WorkerServerCertHandler CreateHandler(
        FakeEtcdGateway gateway, IReadOnlyList<WorkerContainerInfo> containers)
    {
        var issuer = new WorkerServerCertIssuer(
            gateway, [Follower],
            (_, _) => Task.FromResult(Result<IReadOnlyList<WorkerContainerInfo>>.Success(containers)),
            new FakeTimeProvider(Now), NullLogger<WorkerServerCertIssuer>.Instance);
        return new WorkerServerCertHandler(issuer, ["etcdnode", "s3worker"]);
    }

    private static async Task<Host> StartHostAsync(
        FakeEtcdGateway gateway, WorkerServerCertHandler handler, CancellationToken ct)
    {
        var measurements = new ConcurrentBag<(string Operation, string Code)>();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        // MeterListener — ДО создания EtcdApiMetrics (counter создаётся в конструкторе).
        var meter = new Meter("etcdnode-worker-cert-route-test");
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
        builder.Services.AddSingleton(handler);
        builder.Services.AddSingleton<IEtcdGateway>(gateway);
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

    private static void AssertFieldNames(string json, string[] expectedRoot, string[]? expectedItem = null)
    {
        using var doc = JsonDocument.Parse(json);
        doc.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(expectedRoot);
        if (expectedItem is not null && doc.RootElement.TryGetProperty("items", out var items))
        {
            foreach (var item in items.EnumerateArray())
                item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(expectedItem);
        }
    }

    // 1. POST 200: выпуск недостающего серта, items по контейнерам, точное
    // множество полей без закрытого материала и метрика admin-post-worker-server-cert/200.
    [Fact]
    public async Task PostServerCert_200_ReturnsTypeGeneratedItems_AndTracksMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var issuedUnix = Now.ToUnixTimeSeconds();
        var gateway = CreateGateway();
        StoreValidCert(gateway, InstanceB, DnsB, 10);
        var containers = new[] { new WorkerContainerInfo(InstanceA, DnsA), new WorkerContainerInfo(InstanceB, DnsB) };
        var host = await StartHostAsync(gateway, CreateHandler(gateway, containers), ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.PostAsync(
            "/api/admin-panel/workers/s3worker/server-cert", null, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().Be($$"""
            {"type":"s3worker","generated":true,"items":[{"instance":"inst-a","generated":true,"updated_unix":{{issuedUnix}}},{"instance":"inst-b","generated":false,"updated_unix":10}]}
            """);
        AssertFieldNames(body, ["type", "generated", "items"], ["instance", "generated", "updated_unix"]);
        body.Should().NotContain(Ca.CaKeyPem);
        body.Should().NotContain("BEGIN");
        host.Measurements.Should().Contain(("admin-post-worker-server-cert", "200"));
        gateway.TxnEndpoints.Should().NotBeEmpty().And.OnlyContain(e => e == Leader);
        gateway.PutEndpoints.Should().BeEmpty("мутация адресуется лидеру etcd условным txn");
    }

    // 2. POST: неизвестный тип → 404; неопределённый лидер etcd и другая ошибка →
    // 503 (не по признаку «агент не лидер»), без PEM/ключей в тексте ошибки;
    // метрики с фактическими кодами.
    [Fact]
    public async Task PostServerCert_UnknownType404_AndEtcdLeaderUnknown503_TrackMetrics()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var containers = new[] { new WorkerContainerInfo(InstanceA, DnsA) };
        var host = await StartHostAsync(gateway, CreateHandler(gateway, containers), ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var unknown = await client.PostAsync(
            "/api/admin-panel/workers/unknown/server-cert", null, ct);
        var unknownBody = await unknown.Content.ReadAsStringAsync(ct);
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        unknownBody.Should().NotContain(Ca.CaKeyPem);
        unknownBody.Should().NotContain("BEGIN");
        host.Measurements.Should().Contain(("admin-post-worker-server-cert", "404"));

        var noLeaderGateway = CreateGateway();
        noLeaderGateway.StatusHandler = _ => Result<EtcdStatusPayload>.Success(new(null, null, null, null, null, null));
        var noLeaderHost = await StartHostAsync(
            noLeaderGateway, CreateHandler(noLeaderGateway, containers), ct);
        using var _noLeaderApp = noLeaderHost.App;
        using var _noLeaderListener = noLeaderHost.Listener;
        using var noLeaderClient = new HttpClient { BaseAddress = new Uri(noLeaderHost.App.Urls.First()) };

        using var noLeader = await noLeaderClient.PostAsync(
            "/api/admin-panel/workers/s3worker/server-cert", null, ct);
        var noLeaderBody = await noLeader.Content.ReadAsStringAsync(ct);
        noLeader.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        noLeaderBody.Should().NotContain(Ca.CaKeyPem);
        noLeaderBody.Should().NotContain("BEGIN");
        noLeaderBody.Should().NotContain("/etcd/leader");
        noLeaderHost.Measurements.Should().Contain(("admin-post-worker-server-cert", "503"));

        var etcdErrorGateway = CreateGateway();
        etcdErrorGateway.GetError = new EtcdUnreachableException("etcd down");
        var etcdErrorHost = await StartHostAsync(
            etcdErrorGateway, CreateHandler(etcdErrorGateway, containers), ct);
        using var _etcdErrorApp = etcdErrorHost.App;
        using var _etcdErrorListener = etcdErrorHost.Listener;
        using var etcdErrorClient = new HttpClient { BaseAddress = new Uri(etcdErrorHost.App.Urls.First()) };

        using var etcdError = await etcdErrorClient.PostAsync(
            "/api/admin-panel/workers/s3worker/server-cert", null, ct);
        var etcdErrorBody = await etcdError.Content.ReadAsStringAsync(ct);
        etcdError.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        etcdErrorBody.Should().NotContain(Ca.CaKeyPem);
        etcdErrorBody.Should().NotContain("BEGIN");
        etcdErrorHost.Measurements.Should().Contain(("admin-post-worker-server-cert", "503"));
    }

    // 3. GET 200: при отсутствии валидного серта updated_unix отсутствует,
    // generated=false; метрика admin-get-worker-server-cert/200.
    [Fact]
    public async Task GetServerCert_200_OmitsUpdatedUnixWhenNotGenerated_AndTracksMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var containers = new[] { new WorkerContainerInfo(InstanceA, DnsA) };
        var host = await StartHostAsync(gateway, CreateHandler(gateway, containers), ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.GetAsync(
            "/api/admin-panel/workers/s3worker/server-cert", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().Be("""{"type":"s3worker","generated":false,"items":[{"instance":"inst-a","generated":false}]}""");
        AssertFieldNames(body, ["type", "generated", "items"], ["instance", "generated"]);
        host.Measurements.Should().Contain(("admin-get-worker-server-cert", "200"));
    }

    // 4. GET: неизвестный тип → 404; ошибка etcd → 503, без PEM/ключей в
    // тексте ошибки; метрики с фактическими кодами.
    [Fact]
    public async Task GetServerCert_UnknownType404_AndEtcdError503()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var containers = new[] { new WorkerContainerInfo(InstanceA, DnsA) };
        var host = await StartHostAsync(gateway, CreateHandler(gateway, containers), ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var unknown = await client.GetAsync(
            "/api/admin-panel/workers/unknown/server-cert", ct);
        var unknownBody = await unknown.Content.ReadAsStringAsync(ct);
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        unknownBody.Should().NotContain(Ca.CaKeyPem);
        unknownBody.Should().NotContain("BEGIN");
        host.Measurements.Should().Contain(("admin-get-worker-server-cert", "404"));

        gateway.GetError = new EtcdUnreachableException("etcd down");
        using var etcdError = await client.GetAsync(
            "/api/admin-panel/workers/s3worker/server-cert", ct);
        var etcdErrorBody = await etcdError.Content.ReadAsStringAsync(ct);
        etcdError.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        etcdErrorBody.Should().NotContain(Ca.CaKeyPem);
        etcdErrorBody.Should().NotContain("BEGIN");
        host.Measurements.Should().Contain(("admin-get-worker-server-cert", "503"));
    }

    // 5. GET при пустом items: generated=true (спека §3.2), метрика 200.
    [Fact]
    public async Task GetServerCert_EmptyItems_ReturnsGeneratedTrue_AndTracksMetric()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var host = await StartHostAsync(gateway, CreateHandler(gateway, []), ct);
        using var _app = host.App;
        using var _listener = host.Listener;
        using var client = new HttpClient { BaseAddress = new Uri(host.App.Urls.First()) };

        using var response = await client.GetAsync(
            "/api/admin-panel/workers/s3worker/server-cert", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().Be("""{"type":"s3worker","generated":true,"items":[]}""");
        AssertFieldNames(body, ["type", "generated", "items"]);
        host.Measurements.Should().Contain(("admin-get-worker-server-cert", "200"));
    }

    // WAF-заглушка self-stop (NodeStopProcess зарегистрирован для вывода
    // параметров эндпоинтов; тесты маршрутов его не вызывают).
    private sealed class NoopSelfStop : IContainerSelfStop
    {
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }
}
