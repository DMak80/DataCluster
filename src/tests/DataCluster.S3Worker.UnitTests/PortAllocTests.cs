using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class PortAllocTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string PortAllocKey = "/s3worker/portalloc/demo";
    private const string LockKey = "/s3worker/locks/portalloc";

    private static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    private static string Claim(string instance, long sinceUnix)
        => $$"""{"instance":"{{instance}}","since_unix":{{sinceUnix}}}""";

    private static (SettingsRepository Repository, SettingsStoreHandler Store) CreateStore(
        string? portAllocJson = null, string? lockJson = null)
    {
        var store = new SettingsStoreHandler(new Dictionary<string, string?>
        {
            [PortAllocKey] = portAllocJson,
            [LockKey] = lockJson,
        });
        return (new SettingsRepository(new HttpClient(store), BaseUrl), store);
    }

    private static PortAlloc Allocator(SettingsRepository repository, string worker = "worker-a")
        => new(repository, worker);

    [Fact]
    public async Task PortAlloc_ExactDnsAndS3Port9000()
    {
        var (repository, store) = CreateStore();
        var alloc = Allocator(repository);

        var result = await alloc.EnsureAsync("demo", ["east1", "east2"], 1000, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().HaveCount(2);
        result.Value["east1"].Should().Be(new PortAllocRecord("s3w-demo-east1", 9000));
        result.Value["east2"].Should().Be(new PortAllocRecord("s3w-demo-east2", 9000));

        store.Values[PortAllocKey].Should().Be(
            """{"east1":{"dns":"s3w-demo-east1","s3":9000},"east2":{"dns":"s3w-demo-east2","s3":9000}}""");
        var dns = await alloc.GetDnsAsync("demo", "east1", CancellationToken.None);
        dns.IsSuccess.Should().BeTrue(dns.Error?.Message);
        dns.Value.Should().Be("s3w-demo-east1");

        // ClearAsync тоже идёт под глобальным клэймом, с живой сверкой перед мутацией.
        var cleared = await alloc.ClearAsync("demo", "east1", 1000, CancellationToken.None);
        cleared.IsSuccess.Should().BeTrue(cleared.Error?.Message);
        (await alloc.GetDnsAsync("demo", "east1", CancellationToken.None)).IsSuccess.Should().BeFalse();
        (await alloc.GetDnsAsync("demo", "east2", CancellationToken.None)).Value.Should().Be("s3w-demo-east2");
        store.Values.Should().NotContainKey(LockKey);
    }

    [Fact]
    public async Task PortAlloc_IdempotentReRun()
    {
        const string existing = """{"east1":{"dns":"s3w-demo-east1","s3":9000}}""";
        var (repository, store) = CreateStore(existing);
        var alloc = Allocator(repository);

        var result = await alloc.EnsureAsync("demo", ["east1"], 1000, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().ContainSingle();

        store.Writes.Should().Be(0);
        store.Values[LockKey].Should().BeNull();
        store.Reads.Should().NotContain("/s3worker/locks");
    }

    [Fact]
    public async Task PortAlloc_RequiresGlobalLock()
    {
        var (repository, store) = CreateStore(lockJson: Claim("worker-b", 1000));
        var alloc = Allocator(repository);

        var result = await alloc.EnsureAsync("demo", ["east1"], 1005, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("portalloc lock");
        store.Values[PortAllocKey].Should().BeNull();
        store.Values[LockKey].Should().Be(Claim("worker-b", 1000));

        var clear = await alloc.ClearAsync("demo", "east1", 1005, CancellationToken.None);
        clear.IsSuccess.Should().BeFalse();
        store.Values[PortAllocKey].Should().BeNull();
        store.Values[LockKey].Should().Be(Claim("worker-b", 1000));
    }

    [Fact]
    public async Task PortAlloc_LockTtl15Takeover()
    {
        // Ровно 15 с — чужой клэйм ещё жив, takeover запрещён.
        var (boundaryRepo, boundaryStore) = CreateStore(lockJson: Claim("worker-b", 1000));
        var boundary = await Allocator(boundaryRepo)
            .EnsureAsync("demo", ["east1"], 1015, CancellationToken.None);
        boundary.IsSuccess.Should().BeFalse();
        boundaryStore.Values[PortAllocKey].Should().BeNull();

        // Больше 15 с — takeover после повторной сверки, запись закрепления.
        var (repository, store) = CreateStore(lockJson: Claim("worker-b", 980));
        var result = await Allocator(repository)
            .EnsureAsync("demo", ["east1"], 1000, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value["east1"].Should().Be(new PortAllocRecord("s3w-demo-east1", 9000));
        store.WriteHistory.Should().Contain(v => v.Contains("\"instance\":\"worker-a\"")
                                                 && v.Contains("\"since_unix\":1000"));
        store.Values.Should().NotContainKey(LockKey); // секция завершена, клэйм отпущен
        store.Values[PortAllocKey].Should().Contain("s3w-demo-east1");

        // Потеря владения между захватом и записью (TTL/чужой захват) блокирует мутацию.
        var racedStore = new SettingsStoreHandler();
        racedStore.BeforeRead = (readNo, prefix) =>
        {
            // Чтение 6 — первое чтение живой сверки перед записью portalloc.
            if (readNo == 6 && prefix == LockKey)
                racedStore.Values[LockKey] = Claim("worker-b", 1000);
        };
        var racedRepo = new SettingsRepository(new HttpClient(racedStore), BaseUrl);
        var racedEnsure = await Allocator(racedRepo)
            .EnsureAsync("demo", ["east1"], 1000, CancellationToken.None);
        racedEnsure.IsSuccess.Should().BeFalse();
        racedStore.Values.Should().NotContainKey(PortAllocKey);

        var racedClearStore = new SettingsStoreHandler(new Dictionary<string, string?>
        {
            [PortAllocKey] = """{"east1":{"dns":"s3w-demo-east1","s3":9000}}""",
        });
        racedClearStore.BeforeRead = (readNo, prefix) =>
        {
            if (readNo == 5 && prefix == LockKey)
                racedClearStore.Values[LockKey] = Claim("worker-b", 1000);
        };
        var racedClearRepo = new SettingsRepository(new HttpClient(racedClearStore), BaseUrl);
        var racedClear = await Allocator(racedClearRepo)
            .ClearAsync("demo", "east1", 1000, CancellationToken.None);
        racedClear.IsSuccess.Should().BeFalse();
        racedClearStore.Values[PortAllocKey].Should().Contain("s3w-demo-east1");
    }
}

// Фейк трёх операций канала 3 с mod_revision/version и возможностью гонки чтения.
internal sealed class SettingsStoreHandler : HttpMessageHandler
{
    private ulong _revision = 1;
    private readonly bool _unavailable;
    private int _reads;

    public Action<int, string>? BeforeRead { get; set; }
    public Dictionary<string, string?> Values { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ulong> Versions { get; } = new(StringComparer.Ordinal);
    public int Writes { get; private set; }
    public int Deletes { get; private set; }
    public List<string> Reads { get; } = [];
    public List<string> WriteHistory { get; } = [];

    public SettingsStoreHandler(
        Dictionary<string, string?>? initial = null,
        bool unavailable = false,
        Action<int, string>? beforeRead = null)
    {
        Values = initial is null ? new Dictionary<string, string?>(StringComparer.Ordinal)
            : new Dictionary<string, string?>(initial, StringComparer.Ordinal);
        foreach (var key in Values.Keys)
            Versions[key] = 1;
        _unavailable = unavailable;
        BeforeRead = beforeRead;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (_unavailable)
            return Json(HttpStatusCode.ServiceUnavailable, """{}""");

        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/settings/read", StringComparison.Ordinal))
        {
            _reads++;
            using var doc = JsonDocument.Parse(body);
            var prefixes = doc.RootElement.GetProperty("prefixes")
                .EnumerateArray().Select(e => e.GetString()!).ToArray();
            foreach (var prefix in prefixes)
            {
                Reads.Add(prefix);
                BeforeRead?.Invoke(_reads, prefix);
            }

            var items = Values
                .Where(kv => kv.Value is not null
                             && prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
                .Select(kv => new
                {
                    key = kv.Key,
                    value_b64 = Encode(kv.Value!),
                    mod_revision = _revision,
                    version = Versions.GetValueOrDefault(kv.Key, 1UL),
                })
                .ToArray();
            return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { items }));
        }

        if (path.EndsWith("/settings/delete", StringComparison.Ordinal))
        {
            Deletes++;
            using var doc = JsonDocument.Parse(body);
            var prefixes = doc.RootElement.GetProperty("prefixes")
                .EnumerateArray().Select(e => e.GetString()!).ToArray();
            var keys = Values.Keys
                .Where(k => prefixes.Any(p => k.StartsWith(p, StringComparison.Ordinal)))
                .ToArray();
            foreach (var key in keys)
            {
                Values.Remove(key);
                Versions.Remove(key);
            }
            return Json(HttpStatusCode.OK, $$"""{"deleted":{{keys.Length}}}""");
        }

        if (path.EndsWith("/settings", StringComparison.Ordinal))
        {
            Writes++;
            using var doc = JsonDocument.Parse(body);
            foreach (var element in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                var key = element.GetProperty("key").GetString()!;
                var valueB64 = element.GetProperty("value_b64").GetString()!;
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(valueB64));
                Values[key] = decoded;
                WriteHistory.Add(decoded);
                Versions[key] = Versions.GetValueOrDefault(key, 0UL) + 1;
            }
            _revision++;
            return Json(HttpStatusCode.OK, """{"written":1}""");
        }

        throw new InvalidOperationException("unexpected path: " + path);
    }

    private static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    public int ReadCount => _reads;

    private static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
