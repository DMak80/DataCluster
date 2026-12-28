using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Core;
using DataCluster.Shared.Tls;
using DataCluster.S3Worker.App;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Прикладные маршруты этапа 11 (arch/s3worker/07-api.md §1, §3; Task 8).
// Все записи идут только через канал 3 (SettingsRepository), guard'ы читают
// актуальное состояние домена, авторизация по CN выполняется до обработчиков.
public sealed class Stage11ApiRoutesTests
{
    private const string BaseUrl = "https://etcd-seed:8080";

    // Источник дефолтов — настройки приложения S3Worker:DefaultResources
    // (appsettings.json), а не константы кода (arch/s3worker/07-api.md §1/§3).
    private static readonly NodeResources Defaults = LoadDefaults();

    private static NodeResources LoadDefaults()
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();
        var defaults = config.GetSection("S3Worker:DefaultResources").Get<NodeResources>();
        defaults.Should().NotBeNull();
        defaults!.Cpu.Should().Be("2");
        defaults.Mem.Should().Be("2Gi");
        defaults.Disk.Should().Be("20Gi");
        return defaults;
    }

    private sealed class Rig : IDisposable
    {
        public Stage4SettingsStore Store { get; } = new();
        public HttpClient Http { get; }
        public SettingsRepository Repo { get; }

        public Rig()
        {
            Http = new HttpClient(Store);
            Repo = new SettingsRepository(Http, BaseUrl);
        }

        public void Put(string key, string json)
        {
            Store.Values[key] = json;
            Store.Versions[key] = 1;
            Store.ModRevisions[key] = Store.Revision;
        }

        public void Cluster(string name = "demo", int nodes = 2, string? state = null)
            => Put($"/s3/clusters/{name}/config",
                $$"""{"platform":"owns3","nodes":{{nodes}},"created_unix":1000{{(state is null ? "" : $",\"state\":\"{state}\"")}}}""");

        public void Node(string cluster = "demo", string node = "e1", string state = "RUNNING")
        {
            Put($"/s3/clusters/{cluster}/nodes/{node}/state", DomainJson.Canonical(state));
            Put($"/s3/clusters/{cluster}/nodes/{node}/placement", """{"docker_host":"local"}""");
            Put($"/s3/clusters/{cluster}/nodes/{node}/resources", """{"cpu":"1","mem":"1Gi","disk":"10Gi"}""");
        }

        public string? Value(string key) => Store.Values.TryGetValue(key, out var value) ? value : null;

        public void Dispose() => Http.Dispose();
    }

    private static CreateInstanceRequest Instance(
        string name = "e2",
        string placement = """{"docker_host":"local"}""",
        string resources = """{"cpu":"1","mem":"1Gi","disk":"10Gi"}""")
        => new(name,
            DomainJson.TryParse<PlacementSelector>(placement).Throw().Value,
            DomainJson.TryParse<NodeResources>(resources).Throw().Value);

    private static NodeResources Resources(
        string cpu = "2", string mem = "4Gi", string disk = "200Gi")
        => DomainJson.TryParse<NodeResources>(
            $$"""{"cpu":"{{cpu}}","mem":"{{mem}}","disk":"{{disk}}"}""").Throw().Value;

    [Fact]
    public async Task PostNode_201AndWritesNotInitialized()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 2);
        rig.Node(node: "e1");

        var response = await ClusterApiRoutes.AddNodeAsync(
            "demo", Instance("e2"), rig.Repo, CancellationToken.None, Defaults);

        response.StatusCode.Should().Be(201);
        rig.Store.Writes.Should().Be(1, "вся заявка пишется одной батч-операцией");
        rig.Value("/s3/clusters/demo/nodes/e2/state").Should().Be("\"NOT_INITIALIZED\"");
        rig.Value("/s3/clusters/demo/nodes/e2/placement").Should().Be("""{"docker_host":"local"}""");
        rig.Value("/s3/clusters/demo/nodes/e2/resources")
            .Should().Be("""{"cpu":"1","mem":"1Gi","disk":"10Gi"}""");
        // Фактический config.nodes актуализирует D7, а не заявка API.
        rig.Value("/s3/clusters/demo/config").Should().Contain("\"nodes\":2");

        // Недостающие значения берутся из настроек приложения и записываются
        // полным набором в доменный ключ через канал 3 (§1/§3).
        using var omitted = new Rig();
        omitted.Cluster(nodes: 2);
        omitted.Node(node: "e1");
        var omittedResponse = await ClusterApiRoutes.AddNodeAsync("demo",
            new CreateInstanceRequest("e2",
                DomainJson.TryParse<PlacementSelector>("""{"docker_host":"local"}""").Throw().Value,
                null), omitted.Repo, CancellationToken.None, Defaults);
        omittedResponse.StatusCode.Should().Be(201);
        omitted.Value("/s3/clusters/demo/nodes/e2/resources")
            .Should().Be("""{"cpu":"2","mem":"2Gi","disk":"20Gi"}""");

        using var partial = new Rig();
        partial.Cluster(nodes: 2);
        partial.Node(node: "e1");
        var partialRequest = new CreateInstanceRequest("e2",
            DomainJson.TryParse<PlacementSelector>("""{"docker_host":"local"}""").Throw().Value,
            DomainJson.TryParse<NodeResources>("""{"cpu":"4"}""").Throw().Value);
        (await ClusterApiRoutes.AddNodeAsync("demo", partialRequest, partial.Repo, CancellationToken.None, Defaults))
            .StatusCode.Should().Be(201);
        partial.Value("/s3/clusters/demo/nodes/e2/resources")
            .Should().Be("""{"cpu":"4","mem":"2Gi","disk":"20Gi"}""");
    }

    [Fact]
    public async Task PostNode_400InvalidNameAnd409Collision()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 2);
        rig.Node(node: "e1");

        foreach (var bad in new[] { "", "Bad", "1e", "e-2", "e\n2" })
        {
            var response = await ClusterApiRoutes.AddNodeAsync(
                "demo", Instance(bad), rig.Repo, CancellationToken.None, Defaults);
            response.StatusCode.Should().Be(400, $"имя «{bad}» недопустимо");
        }
        (await ClusterApiRoutes.AddNodeAsync("demo",
            Instance(placement: "{}"), rig.Repo, CancellationToken.None, Defaults)).StatusCode.Should().Be(400);
        (await ClusterApiRoutes.AddNodeAsync("demo",
            Instance(resources: """{"cpu":"0.001","mem":"1Gi","disk":"1Gi"}"""),
            rig.Repo, CancellationToken.None, Defaults)).StatusCode.Should().Be(400);
        (await ClusterApiRoutes.AddNodeAsync("demo", null!, rig.Repo, CancellationToken.None, Defaults))
            .StatusCode.Should().Be(400);
        rig.Store.Writes.Should().Be(0);

        rig.Node(node: "e2");
        var collision = await ClusterApiRoutes.AddNodeAsync(
            "demo", Instance("e2"), rig.Repo, CancellationToken.None, Defaults);
        collision.StatusCode.Should().Be(409);
        rig.Store.Writes.Should().Be(0);

        // Предел 9 инстансов (включая заявки) — 409.
        using var full = new Rig();
        full.Cluster(nodes: 9);
        foreach (var name in Enumerable.Range(1, 9).Select(i => $"e{i}"))
            full.Node(node: name);
        (await ClusterApiRoutes.AddNodeAsync("demo", Instance("e10"), full.Repo, CancellationToken.None, Defaults))
            .StatusCode.Should().Be(409);
        full.Store.Writes.Should().Be(0);
    }

    [Fact]
    public async Task PostNode_404UnknownCluster()
    {
        using var rig = new Rig();
        (await ClusterApiRoutes.AddNodeAsync("unknown", Instance(), rig.Repo, CancellationToken.None, Defaults))
            .StatusCode.Should().Be(404);
        (await ClusterApiRoutes.AddNodeAsync("Bad-Name", Instance(), rig.Repo, CancellationToken.None, Defaults))
            .StatusCode.Should().Be(404);
        rig.Store.Writes.Should().Be(0);

        rig.Cluster(state: ClusterConfig.StateToRemove);
        (await ClusterApiRoutes.AddNodeAsync("demo", Instance(), rig.Repo, CancellationToken.None, Defaults))
            .StatusCode.Should().Be(409);

        using var broken = new Rig();
        broken.Put("/s3/clusters/demo/config", "{not-json");
        (await ClusterApiRoutes.AddNodeAsync("demo", Instance(), broken.Repo, CancellationToken.None, Defaults))
            .StatusCode.Should().Be(503, "битый config — ошибка чтения, а не отсутствие кластера");

        rig.Store.Unavailable = true;
        (await ClusterApiRoutes.AddNodeAsync("demo", Instance(), rig.Repo, CancellationToken.None, Defaults))
            .StatusCode.Should().Be(503);
    }

    [Fact]
    public async Task DeleteNode_202And409ForLastNode()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 2);
        rig.Node(node: "e1");
        rig.Node(node: "e2");

        var accepted = await ClusterApiRoutes.RemoveNodeAsync("demo", "e2", rig.Repo, CancellationToken.None);
        accepted.StatusCode.Should().Be(202);
        rig.Value("/s3/clusters/demo/nodes/e2/state").Should().Be("\"TO_REMOVE\"");
        rig.Store.Writes.Should().Be(1);

        using var last = new Rig();
        last.Cluster(nodes: 1);
        last.Node(node: "e1");
        var rejected = await ClusterApiRoutes.RemoveNodeAsync("demo", "e1", last.Repo, CancellationToken.None);
        rejected.StatusCode.Should().Be(409, "вывод последнего инстанса запрещён");
        last.Value("/s3/clusters/demo/nodes/e1/state").Should().Be("\"RUNNING\"");
        last.Store.Writes.Should().Be(0);
    }

    [Fact]
    public async Task DeleteNode_204AlreadyToRemove()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 2);
        rig.Node(node: "e1");
        rig.Node(node: "e2", state: ClusterConfig.StateToRemove);

        var noOp = await ClusterApiRoutes.RemoveNodeAsync("demo", "e2", rig.Repo, CancellationToken.None);
        noOp.StatusCode.Should().Be(204);
        rig.Store.Writes.Should().Be(0);

        (await ClusterApiRoutes.RemoveNodeAsync("demo", "missing", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(404);
        (await ClusterApiRoutes.RemoveNodeAsync("unknown", "e1", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(404);

        rig.Store.Unavailable = true;
        (await ClusterApiRoutes.RemoveNodeAsync("demo", "e1", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(503);
    }

    [Fact]
    public async Task PutResources_200ValidatesCpuMemDisk()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 1);
        rig.Node(node: "e1");

        var ok = await ClusterApiRoutes.UpdateResourcesAsync(
            "demo", "e1", Resources(), rig.Repo, CancellationToken.None, Defaults);
        ok.StatusCode.Should().Be(200);
        rig.Value("/s3/clusters/demo/nodes/e1/resources")
            .Should().Be("""{"cpu":"2","mem":"4Gi","disk":"200Gi"}""");
        rig.Store.Writes.Should().Be(1);

        // Частичное тело дополняется из текущего значения узла в etcd (RMW).
        var partial = await ClusterApiRoutes.UpdateResourcesAsync(
            "demo", "e1", DomainJson.TryParse<NodeResources>("""{"mem":"8Gi"}""").Throw().Value,
            rig.Repo, CancellationToken.None, Defaults);
        partial.StatusCode.Should().Be(200);
        rig.Value("/s3/clusters/demo/nodes/e1/resources")
            .Should().Be("""{"cpu":"2","mem":"8Gi","disk":"200Gi"}""");
        rig.Store.Writes.Should().Be(2);

        // Пустое {} — полный результат без изменений, 200.
        var empty = await ClusterApiRoutes.UpdateResourcesAsync(
            "demo", "e1", DomainJson.TryParse<NodeResources>("{}").Throw().Value,
            rig.Repo, CancellationToken.None, Defaults);
        empty.StatusCode.Should().Be(200);
        rig.Value("/s3/clusters/demo/nodes/e1/resources")
            .Should().Be("""{"cpu":"2","mem":"8Gi","disk":"200Gi"}""");
        rig.Store.Writes.Should().Be(3);

        // Полный набор перезаписывается целиком.
        var full = await ClusterApiRoutes.UpdateResourcesAsync(
            "demo", "e1", Resources("4", "16Gi", "300Gi"), rig.Repo, CancellationToken.None, Defaults);
        full.StatusCode.Should().Be(200);
        rig.Value("/s3/clusters/demo/nodes/e1/resources")
            .Should().Be("""{"cpu":"4","mem":"16Gi","disk":"300Gi"}""");
        rig.Store.Writes.Should().Be(4);

        foreach (var bad in new[]
        {
            Resources(cpu: "0.001"), Resources(cpu: "65"),
            Resources(mem: "0Gi"), Resources(mem: "65537Gi"),
            Resources(disk: "0Gi"), Resources(disk: "abc"),
        })
        {
            var response = await ClusterApiRoutes.UpdateResourcesAsync(
                "demo", "e1", bad, rig.Repo, CancellationToken.None, Defaults);
            response.StatusCode.Should().Be(400);
        }
        rig.Store.Writes.Should().Be(4);
        (await ClusterApiRoutes.UpdateResourcesAsync(
            "demo", "e1", null!, rig.Repo, CancellationToken.None, Defaults)).StatusCode.Should().Be(200);
        rig.Store.Writes.Should().Be(5);

        // Отсутствие сохранённых ресурсов — дефолты на недостающие поля.
        using var noStored = new Rig();
        noStored.Cluster(nodes: 1);
        noStored.Put("/s3/clusters/demo/nodes/e1/state", DomainJson.Canonical("RUNNING"));
        (await ClusterApiRoutes.UpdateResourcesAsync(
            "demo", "e1", DomainJson.TryParse<NodeResources>("""{"cpu":"3"}""").Throw().Value,
            noStored.Repo, CancellationToken.None, Defaults)).StatusCode.Should().Be(200);
        noStored.Value("/s3/clusters/demo/nodes/e1/resources")
            .Should().Be("""{"cpu":"3","mem":"2Gi","disk":"20Gi"}""");

        (await ClusterApiRoutes.UpdateResourcesAsync(
            "demo", "missing", Resources(), rig.Repo, CancellationToken.None, Defaults)).StatusCode.Should().Be(404);
        (await ClusterApiRoutes.UpdateResourcesAsync(
            "unknown", "e1", Resources(), rig.Repo, CancellationToken.None, Defaults)).StatusCode.Should().Be(404);

        rig.Store.Unavailable = true;
        (await ClusterApiRoutes.UpdateResourcesAsync(
            "demo", "e1", Resources(), rig.Repo, CancellationToken.None, Defaults)).StatusCode.Should().Be(503);
    }

    [Fact]
    public async Task PutLinks_202ValidatesExistingNodesAndUniquePairs()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 2);
        rig.Node(node: "e1");
        rig.Node(node: "e2");

        var request = new LinksRequest([new LinkPair("e1", "e2")]);
        var response = await ClusterApiRoutes.PutLinksAsync(
            "demo", request, rig.Repo, CancellationToken.None);
        response.StatusCode.Should().Be(202);
        rig.Value("/s3/clusters/demo/links").Should().Be("""[{"a":"e1","b":"e2"}]""");
        rig.Store.Writes.Should().Be(1);

        var empty = await ClusterApiRoutes.PutLinksAsync(
            "demo", new LinksRequest([]), rig.Repo, CancellationToken.None);
        empty.StatusCode.Should().Be(202);
        rig.Value("/s3/clusters/demo/links").Should().Be("[]");
        rig.Store.Writes.Should().Be(2);

        (await ClusterApiRoutes.PutLinksAsync(
            "unknown", request, rig.Repo, CancellationToken.None)).StatusCode.Should().Be(404);

        rig.Store.Unavailable = true;
        (await ClusterApiRoutes.PutLinksAsync(
            "demo", request, rig.Repo, CancellationToken.None)).StatusCode.Should().Be(503);
    }

    [Fact]
    public async Task PutLinks_400BadPairsOrUnknownNames()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 2);
        rig.Node(node: "e1");
        rig.Node(node: "e2");

        LinksRequest[] bad =
        [
            new LinksRequest(null),
            new LinksRequest([new LinkPair("e1", "e1")]),
            new LinksRequest([new LinkPair("e1", "e2"), new LinkPair("e2", "e1")]),
            new LinksRequest([new LinkPair("e1", "west1")]),
            new LinksRequest([new LinkPair("north1", "e2")]),
            new LinksRequest([new LinkPair("", "e2")]),
            new LinksRequest([new LinkPair("e1", null!)]),
        ];
        foreach (var request in bad)
        {
            var response = await ClusterApiRoutes.PutLinksAsync(
                "demo", request, rig.Repo, CancellationToken.None);
            response.StatusCode.Should().Be(400, "граф не проходит валидацию §3");
        }
        rig.Store.Writes.Should().Be(0);
        rig.Value("/s3/clusters/demo/links").Should().BeNull();

        // Голый массив не оборачивается в LinksRequest и отвергается при разборе.
        DomainJson.TryParse<LinksRequest>("""[{"a":"e1","b":"e2"}]""").IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task DenyAllow_202And204And404UnknownNode()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 2);
        rig.Node(node: "e1");
        rig.Node(node: "e2");

        var deny = await ClusterApiRoutes.DenyAsync("demo", "e2", rig.Repo, CancellationToken.None);
        deny.StatusCode.Should().Be(202);
        rig.Value("/s3/clusters/demo/denylist").Should().Be("""["e2"]""");
        (await ClusterApiRoutes.DenyAsync("demo", "e2", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(204);
        rig.Store.Writes.Should().Be(1);

        var allow = await ClusterApiRoutes.AllowAsync("demo", "e2", rig.Repo, CancellationToken.None);
        allow.StatusCode.Should().Be(202);
        rig.Value("/s3/clusters/demo/denylist").Should().Be("[]");
        (await ClusterApiRoutes.AllowAsync("demo", "e2", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(204);
        rig.Store.Writes.Should().Be(2);

        (await ClusterApiRoutes.DenyAsync("demo", "ghost", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(404);
        (await ClusterApiRoutes.AllowAsync("demo", "ghost", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(404);
        (await ClusterApiRoutes.DenyAsync("unknown", "e1", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(404);

        rig.Store.Unavailable = true;
        (await ClusterApiRoutes.DenyAsync("demo", "e1", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(503);
        (await ClusterApiRoutes.AllowAsync("demo", "e1", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(503);

        // RMW по mod_revision с ретраем: конкурентный deny между чтением и сверкой не теряется.
        using var race = new Rig();
        race.Cluster(nodes: 3);
        race.Node(node: "e1");
        race.Node(node: "e2");
        race.Node(node: "e3");
        var reads = 0;
        race.Store.BeforeRead = (_, prefix) =>
        {
            if (prefix != "/s3/clusters/demo/denylist")
                return;
            reads++;
            if (reads == 2)
                race.Put("/s3/clusters/demo/denylist", """["e3"]""");
        };
        var raced = await ClusterApiRoutes.DenyAsync("demo", "e2", race.Repo, CancellationToken.None);
        raced.StatusCode.Should().Be(202);
        race.Value("/s3/clusters/demo/denylist").Should().Be("""["e3","e2"]""");
        race.Store.BeforeRead = null;
        (await ClusterApiRoutes.AllowAsync("demo", "e3", race.Repo, CancellationToken.None))
            .StatusCode.Should().Be(202);
        race.Value("/s3/clusters/demo/denylist").Should().Be("""["e2"]""");
    }

    [Fact]
    public async Task Rotations_201And200Idempotent()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 1);
        rig.Node(node: "e1");

        var created = await ClusterApiRoutes.RotateAsync("demo", rig.Repo, CancellationToken.None);
        created.StatusCode.Should().Be(201);
        var stamp = DomainValidation.TryParseRequestStamp(rig.Value("/s3worker/rotations/demo")!)
            .Throw().Value;
        stamp.RequestedUnix.Should().BeGreaterThan(0);
        stamp.RequestedBy.Should().Be("adminpanel");
        rig.Store.Writes.Should().Be(1);

        var repeated = await ClusterApiRoutes.RotateAsync("demo", rig.Repo, CancellationToken.None);
        repeated.StatusCode.Should().Be(200, "живая заявка не перезаписывается");
        rig.Store.Writes.Should().Be(1);

        (await ClusterApiRoutes.RotateAsync("unknown", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(404);

        using var removing = new Rig();
        removing.Cluster(state: ClusterConfig.StateToRemove);
        (await ClusterApiRoutes.RotateAsync("demo", removing.Repo, CancellationToken.None))
            .StatusCode.Should().Be(409);

        rig.Store.Unavailable = true;
        (await ClusterApiRoutes.RotateAsync("demo", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(503);
    }

    [Fact]
    public async Task SyncProbe_202PutIfAbsentAnd409()
    {
        using var rig = new Rig();
        rig.Cluster(nodes: 1);
        rig.Node(node: "e1");

        var accepted = await ClusterApiRoutes.ProbeAsync("demo", rig.Repo, CancellationToken.None);
        accepted.StatusCode.Should().Be(202);
        var stamp = DomainValidation.TryParseRequestStamp(rig.Value("/s3worker/probes/demo")!)
            .Throw().Value;
        stamp.RequestedUnix.Should().BeGreaterThan(0);
        stamp.RequestedBy.Should().Be("adminpanel");
        rig.Store.Writes.Should().Be(1);

        var repeated = await ClusterApiRoutes.ProbeAsync("demo", rig.Repo, CancellationToken.None);
        repeated.StatusCode.Should().Be(202, "put-if-absent идемпотентен");
        rig.Store.Writes.Should().Be(1);

        (await ClusterApiRoutes.ProbeAsync("unknown", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(404);

        using var removing = new Rig();
        removing.Cluster(state: ClusterConfig.StateToRemove);
        (await ClusterApiRoutes.ProbeAsync("demo", removing.Repo, CancellationToken.None))
            .StatusCode.Should().Be(409);

        rig.Store.Unavailable = true;
        (await ClusterApiRoutes.ProbeAsync("demo", rig.Repo, CancellationToken.None))
            .StatusCode.Should().Be(503);

        // Пульс живости зонда продлевает только loops-alive, не подменяя факты HealthState.
        var clock = new MutableClock(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000));
        var health = new HealthState(clock);
        var pulse = SyncProbePulse.Create(health);
        health.MarkMtlsReady();
        health.MarkDockerHosts(new Dictionary<string, string>(StringComparer.Ordinal) { ["local"] = "OK" });
        health.MarkClaims(1, 0);
        health.MarkTick(LeaderDecision.Acquired, true);
        var baseline = health.Snapshot();
        clock.Advance(TimeSpan.FromSeconds(12));
        pulse();
        health.Snapshot().Sections.Should().BeEquivalentTo(baseline.Sections);
        clock.Advance(TimeSpan.FromSeconds(16));
        health.Snapshot().Sections["loops-alive"].Status.Should().Be("Degraded");
        pulse();
        health.Snapshot().Sections["loops-alive"].Status.Should().Be("OK");
        health.Snapshot().Sections.Should().BeEquivalentTo(baseline.Sections);

        health.MarkTick(LeaderDecision.Acquired, false);
        var degraded = health.Snapshot();
        clock.Advance(TimeSpan.FromSeconds(16));
        health.Snapshot().Sections["loops-alive"].Status.Should().Be("Degraded");
        pulse();
        health.Snapshot().Sections["loops-alive"].Status.Should().Be("OK");
        health.Snapshot().Sections.Should().BeEquivalentTo(degraded.Sections);

        health.MarkFailure("leader election unavailable");
        var failed = health.Snapshot();
        clock.Advance(TimeSpan.FromSeconds(16));
        pulse(); // детали MarkFailure не подменяются — no-op
        var unchanged = health.Snapshot();
        unchanged.Sections["loops-alive"].Status.Should().Be("Degraded");
        unchanged.Sections.Where(kv => kv.Key != "loops-alive")
            .Should().BeEquivalentTo(failed.Sections.Where(kv => kv.Key != "loops-alive"));
    }

    [Fact]
    public async Task UnauthorizedCn_401And403BeforeRoutes()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa("api-ca");
        using var ca = X509Certificate2.CreateFromPem(caPem, caKeyPem);
        var (panelCertPem, panelKeyPem) = TestPki.IssueCertificate(caPem, caKeyPem, "adminpanel");
        var (workerCertPem, workerKeyPem) = TestPki.IssueCertificate(caPem, caKeyPem, "s3worker");
        var (otherCaPem, otherCaKeyPem) = TestPki.GenerateCa("other-ca");
        var (otherCertPem, otherKeyPem) = TestPki.IssueCertificate(otherCaPem, otherCaKeyPem, "adminpanel");
        using var panelCert = X509Certificate2.CreateFromPem(panelCertPem, panelKeyPem);
        using var workerCert = X509Certificate2.CreateFromPem(workerCertPem, workerKeyPem);
        using var otherCert = X509Certificate2.CreateFromPem(otherCertPem, otherKeyPem);

        var chain = new RequestDelegate(_ => Task.CompletedTask);
        var cn = new AdminPanelCnMiddleware(chain);
        var auth = new ClientCertAuthMiddleware(cn.InvokeAsync, new ClientCertAuthOptions(true, ca));

        async Task<int> Invoke(string path, X509Certificate2? certificate)
        {
            var context = new DefaultHttpContext();
            context.Request.Path = path;
            if (certificate is not null)
                context.Connection.ClientCertificate = certificate;
            await auth.InvokeAsync(context);
            return context.Response.StatusCode;
        }

        (await Invoke("/api/s3/clusters/demo/links", null)).Should().Be(401);
        (await Invoke("/api/s3/clusters/demo/links", otherCert)).Should().Be(401);
        (await Invoke("/api/s3/clusters/demo/links", workerCert)).Should().Be(403);
        (await Invoke("/api/s3/clusters/demo/links", panelCert)).Should().Be(200);
        (await Invoke("/healthz", null)).Should().Be(200);
        (await Invoke("/metrics", null)).Should().Be(200);

        // Проверка контракта обёртки LinksRequest для JSON-тела маршрута.
        var links = JsonSerializer.Deserialize<LinksRequest>(
            """{"links":[{"a":"e1","b":"e2"}]}""", DomainJson.Options)!;
        links.Links.Should().HaveCount(1);
        links.Links![0].Should().Be(new LinkPair("e1", "e2"));
    }
}
