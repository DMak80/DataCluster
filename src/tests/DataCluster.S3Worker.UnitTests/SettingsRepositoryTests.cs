using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class SettingsRepositoryTests
{
    private const string BaseUrl = "https://etcd-seed:8080";

    private sealed class InMemorySettingsHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, (string Value, ulong ModRevision, ulong Version)> _items
            = new(StringComparer.Ordinal);
        private ulong _revision;
        public bool Unavailable { get; set; }
        public List<string> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add(request.RequestUri!.AbsolutePath);
            if (Unavailable)
                return Respond("""{"error":"unavailable"}""", HttpStatusCode.ServiceUnavailable);

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(body);
            switch (request.RequestUri.AbsolutePath)
            {
                case "/api/s3worker/settings":
                {
                    var written = 0;
                    foreach (var element in doc.RootElement.GetProperty("items").EnumerateArray())
                    {
                        var key = element.GetProperty("key").GetString()!;
                        if (!SettingsClient.IsDomainKey(key))
                            return Respond("{}", HttpStatusCode.BadRequest);
                        var value = Encoding.UTF8.GetString(
                            Convert.FromBase64String(element.GetProperty("value_b64").GetString()!));
                        _revision++;
                        var version = _items.TryGetValue(key, out var prev) ? prev.Version + 1 : 1;
                        _items[key] = (value, _revision, version);
                        written++;
                    }

                    return Respond($"{{\"written\":{written}}}");
                }
                case "/api/s3worker/settings/read":
                {
                    var prefixes = doc.RootElement.GetProperty("prefixes").EnumerateArray()
                        .Select(p => p.GetString()!).ToArray();
                    if (prefixes.Any(p => !SettingsClient.IsDomainPrefix(p)))
                        return Respond("{}", HttpStatusCode.BadRequest);
                    var items = _items
                        .Where(kv => prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
                        .Select(kv => new SettingsReadItem(
                            kv.Key,
                            Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value.Value)),
                            kv.Value.ModRevision, kv.Value.Version))
                        .ToArray();
                    return Respond(JsonSerializer.Serialize(new { items }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                }
                case "/api/s3worker/settings/delete":
                {
                    var prefixes = doc.RootElement.GetProperty("prefixes").EnumerateArray()
                        .Select(p => p.GetString()!).ToArray();
                    if (prefixes.Any(p => !SettingsClient.IsDomainPrefix(p)))
                        return Respond("{}", HttpStatusCode.BadRequest);
                    var keys = _items.Keys
                        .Where(key => prefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal)))
                        .ToArray();
                    foreach (var key in keys)
                        _items.Remove(key);
                    return Respond($"{{\"deleted\":{keys.Length}}}");
                }
                default:
                    return Respond("{}", HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Respond(string body, HttpStatusCode status = HttpStatusCode.OK)
            => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    [Fact]
    public async Task SettingsRepository_ReadWriteDeleteRoundTrip()
    {
        var handler = new InMemorySettingsHandler();
        using var http = new HttpClient(handler);
        var repo = new SettingsRepository(http, BaseUrl);

        (string Key, object? Value)[] items =
        [
            ("/s3/clusters/demo/config",
                new ClusterConfig("owns3", 1, 1760156800, State: "NOT_INITIALIZED")),
            ("/s3/clusters/demo/secrets",
                new ClusterSecrets("root", "pw", [new ClusterAccessKey("panel", "ak", "sk", "read-only")])),
            ("/s3/clusters/demo/endpoints", "s3w-demo-east1:9000"),
            ("/s3/clusters/demo/nodes/east1/placement", new PlacementSelector(DockerHost: "h1")),
            ("/s3/clusters/demo/nodes/east1/resources", new NodeResources("2", "4Gi", "200Gi")),
            ("/s3/clusters/demo/nodes/east1/state", "NOT_INITIALIZED"),
            ("/s3/clusters/demo/nodes/east1/placed_on", "h1"),
            ("/s3/clusters/demo/nodes/east1/usage", new NodeUsage(100, 200, 1760156800)),
            ("/s3/clusters/demo/nodes/east1/pki", """{"certificate":"...","private_key_pem":"..."}"""),
            ("/s3worker/portalloc/demo",
                new Dictionary<string, PortAllocRecord>(StringComparer.Ordinal)
                {
                    ["east1"] = new("s3w-demo-east1", 9000),
                }),
            ("/s3worker/work/demo", new WorkJournalRecord("provision", "P0", 1760156800)),
            ("/s3worker/claims/demo", new { instance = "instance-a", since_unix = 1760156800L }),
            ("/s3/clusters/demo/future", """{"feature":true}"""),
        ];

        (await repo.WriteObjectsAsync(items, CancellationToken.None)).Throw().Value.Should().Be(13);
        (await repo.ReadDomainAsync(CancellationToken.None)).Throw().Value.Keys.Should().Equal("demo");

        var domain = (await repo.ReadDomainAsync("demo", CancellationToken.None)).Throw().Value;
        domain.Cluster.Should().Be("demo");
        domain.Config.Should().Be(new ClusterConfig("owns3", 1, 1760156800, State: "NOT_INITIALIZED"));
        domain.Secrets!.RootUser.Should().Be("root");
        domain.Secrets!.AccessKeys.Should().ContainSingle(k => k.Name == "panel" && k.Policy == "read-only");
        domain.Endpoints.Should().Be("s3w-demo-east1:9000");
        domain.Nodes.Should().ContainKey("east1");
        var node = domain.Nodes["east1"];
        node.Placement.Should().Be(new PlacementSelector(DockerHost: "h1"));
        node.Resources.Should().Be(new NodeResources("2", "4Gi", "200Gi"));
        node.State.Should().Be("NOT_INITIALIZED");
        node.PlacedOn.Should().Be("h1");
        node.Usage.Should().Be(new NodeUsage(100, 200, 1760156800));
        node.PkiError.Should().BeNull();
        node.Pki.Should().NotBeNull("PkiError пуст, значит значение должно быть прочитано");
        node.Pki!.Should().Contain("private_key_pem");
        domain.Items.Should().HaveCount(13);
        domain.UnknownKeys.Should().Equal(new[] { "/s3/clusters/demo/future" });

        var deleted = (await repo.DeleteAsync(
            ["/s3/clusters/demo/", "/s3worker/portalloc/demo", "/s3worker/work/demo", "/s3worker/claims/demo"],
            CancellationToken.None)).Throw().Value;
        deleted.Should().Be(13);
        var empty = (await repo.ReadDomainAsync("demo", CancellationToken.None)).Throw().Value;
        empty.Items.Should().BeEmpty();
        empty.Config.Should().BeNull();

        var callsBefore = handler.Calls.Count;
        (await repo.DeleteAsync(["/settings/x"], CancellationToken.None)).IsSuccess.Should().BeFalse();
        handler.Calls.Count.Should().Be(callsBefore);
    }

    [Fact]
    public async Task SettingsRepository_ModRevisionTracked()
    {
        var handler = new InMemorySettingsHandler();
        using var http = new HttpClient(handler);
        var repo = new SettingsRepository(http, BaseUrl);
        const string key = "/s3/clusters/demo/config";

        (await repo.WriteBatchAsync(
            [(key, """{"platform":"owns3","nodes":1,"created_unix":1}""")], CancellationToken.None))
            .Throw().Value.Should().Be(1);

        var first = (await repo.ReadModRevisionAsync(key, CancellationToken.None)).Throw().Value;
        first.Should().NotBeNull();
        first!.ModRevision.Should().Be(1);
        first.Version.Should().Be(1);
        DomainJson.Decode(first.ValueB64).Should().Be("""{"platform":"owns3","nodes":1,"created_unix":1}""");

        (await repo.WriteBatchAsync(
            [(key, """{"platform":"owns3","nodes":2,"created_unix":1,"state":"TO_REMOVE"}""")],
            CancellationToken.None)).Throw().Value.Should().Be(1);

        var second = (await repo.ReadModRevisionAsync(key, CancellationToken.None)).Throw().Value;
        second!.ModRevision.Should().Be(2);
        second.Version.Should().Be(2);
        DomainValidation.TryParseConfig(DomainJson.Decode(second.ValueB64)).Throw().Value.State
            .Should().Be("TO_REMOVE");

        var configs = (await repo.ReadConfigsAsync(CancellationToken.None)).Throw().Value;
        configs.Should().ContainKey(key);
        configs[key].ModRevision.Should().Be(2);
        configs[key].Version.Should().Be(2);

        // Битый JSON фиксируется в *Error и не прерывает чтение остальных ключей
        // (arch/s3-clusters/02-keys.md §3).
        (await repo.WriteBatchAsync(
            [
                ("/s3/clusters/demo/config", "{not-json"),
                ("/s3/clusters/demo/secrets", "{not-json"),
                ("/s3/clusters/demo/nodes/east1/resources", "{not-json"),
                ("/s3/clusters/demo/nodes/east1/pki", "{not-json"),
                ("/s3/clusters/demo/nodes/east1/placement", """{"docker_host":"h1"}"""),
            ], CancellationToken.None)).Throw().Value.Should().Be(5);

        var brokenDomain = (await repo.ReadDomainAsync("demo", CancellationToken.None)).Throw().Value;
        brokenDomain.Config.Should().BeNull();
        brokenDomain.ConfigError.Should().NotBeNullOrWhiteSpace();
        brokenDomain.ConfigItem.Should().NotBeNull();
        brokenDomain.Secrets.Should().BeNull();
        brokenDomain.SecretsError.Should().NotBeNullOrWhiteSpace();
        brokenDomain.Items.Should().HaveCount(5);
        brokenDomain.UnknownKeys.Should().BeEmpty();
        brokenDomain.Nodes.Should().ContainKey("east1");
        var brokenNode = brokenDomain.Nodes["east1"];
        brokenNode.Resources.Should().BeNull();
        brokenNode.ResourcesError.Should().NotBeNullOrWhiteSpace();
        brokenNode.Pki.Should().BeNull();
        brokenNode.PkiError.Should().NotBeNullOrWhiteSpace();
        brokenNode.Placement.Should().Be(new PlacementSelector(DockerHost: "h1"));

        // Скалярные ключи домена — plain-строки без JSON-квотирования
        // (arch/s3-clusters/02-keys.md §1–§2): пустая строка — ошибка парса.
        (await repo.WriteBatchAsync(
            [("/s3/clusters/demo/endpoints", ""), ("/s3/clusters/demo/nodes/east1/state", "  ")],
            CancellationToken.None)).Throw().Value.Should().Be(2);
        var emptyScalars = (await repo.ReadDomainAsync("demo", CancellationToken.None)).Throw().Value;
        emptyScalars.Endpoints.Should().BeNull();
        emptyScalars.EndpointsError.Should().NotBeNullOrWhiteSpace();
        emptyScalars.Nodes["east1"].State.Should().BeNull();
        emptyScalars.Nodes["east1"].StateError.Should().NotBeNullOrWhiteSpace();

        (await repo.ReadModRevisionAsync("/s3/clusters/missing/config", CancellationToken.None))
            .Throw().Value.Should().BeNull();

        handler.Unavailable = true;
        (await repo.ReadModRevisionAsync(key, CancellationToken.None)).IsSuccess.Should().BeFalse();
        (await repo.WriteBatchAsync([(key, "{}")], CancellationToken.None)).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task SettingsRepository_WriteObjectsAsync_ScalarsPlain_StructuresJson()
    {
        var handler = new InMemorySettingsHandler();
        using var http = new HttpClient(handler);
        var repo = new SettingsRepository(http, BaseUrl);

        (string Key, object? Value)[] items =
        [
            ("/s3/clusters/demo/config", new ClusterConfig("owns3", 1, 1760156800, EtcdBackup: true)),
            ("/s3/clusters/demo/endpoints", "s3w-demo-e1:9000"),
            ("/s3/clusters/demo/nodes/e1/state", "RUNNING"),
            ("/s3/clusters/demo/nodes/e1/placed_on", "local"),
            ("/s3/clusters/demo/nodes/e1/placement", new PlacementSelector(DockerHost: "local")),
        ];
        (await repo.WriteObjectsAsync(items, CancellationToken.None)).Throw().Value.Should().Be(5);

        var raw = (await repo.ReadRawAsync(["/s3/clusters/demo/"], CancellationToken.None)).Throw().Value;
        DomainJson.Decode(raw["/s3/clusters/demo/endpoints"].ValueB64).Should().Be("s3w-demo-e1:9000");
        DomainJson.Decode(raw["/s3/clusters/demo/nodes/e1/state"].ValueB64).Should().Be("RUNNING");
        DomainJson.Decode(raw["/s3/clusters/demo/nodes/e1/placed_on"].ValueB64).Should().Be("local");
        DomainJson.Decode(raw["/s3/clusters/demo/config"].ValueB64).Should()
            .Be(DomainJson.Canonical(new ClusterConfig("owns3", 1, 1760156800, EtcdBackup: true)));
        DomainJson.Decode(raw["/s3/clusters/demo/nodes/e1/placement"].ValueB64).Should()
            .Be("""{"docker_host":"local"}""");

        var domain = (await repo.ReadDomainAsync("demo", CancellationToken.None)).Throw().Value;
        domain.Endpoints.Should().Be("s3w-demo-e1:9000");
        domain.EndpointsError.Should().BeNull();
        domain.Nodes["e1"].State.Should().Be("RUNNING");
        domain.Nodes["e1"].StateError.Should().BeNull();
        domain.Nodes["e1"].PlacedOn.Should().Be("local");
        domain.Nodes["e1"].PlacedOnError.Should().BeNull();
    }
}
