using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// F0–F4: зонд связности и синхронности (arch/s3worker/06-sync-probes.md,
// arch/s3worker/processes/f-sync-probe.md). Домен и клэймы идут через реальный
// SettingsRepository и канал 3, админ-грань ownS3 подменяется фейком.
public sealed class SyncProbeProcessTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string Cluster = "demo";
    private const string Worker = "worker-a";
    private const string ClaimKey = "/s3worker/claims/demo";
    private const string WorkKey = "/s3worker/work/demo";
    private const string ProbeRequestKey = "/s3worker/probes/demo";
    private const string ConnectivityKey = "/s3/clusters/demo/connectivity";
    private const string SyncKey = "/s3/clusters/demo/sync";
    private const string Bucket = "s3w-install-bucket";
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);
    private static readonly S3WorkerThresholds Thresholds = new(100, 90, 15, 60, 20);

    private sealed class FakeAdmin : IOwnS3AdminClient
    {
        public Dictionary<string, ProbeReport> Probes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, SyncReportPage>> SyncPages { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, IReadOnlyList<BucketEntry>> Buckets { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ReplicationStatus> Statuses { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Exception> ProbeErrors { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Exception> SyncErrors { get; } = new(StringComparer.Ordinal);
        public List<string> ProbeCalls { get; } = [];
        public List<(string Dns, string? Marker)> SyncCalls { get; } = [];
        public List<string> ListCalls { get; } = [];
        public List<string> StatusCalls { get; } = [];

        public Task<Result<ReplicationStatus>> StatusAsync(
            string dns, ClusterSecrets secrets, CancellationToken ct = default)
        {
            StatusCalls.Add(dns);
            return Task.FromResult(Result<ReplicationStatus>.Success(
                Statuses.TryGetValue(dns, out var status)
                    ? status
                    : new ReplicationStatus(true)));
        }

        public Task<Result> JoinAsync(string dns, string endpoint, ClusterSecrets secrets, CancellationToken ct = default)
            => Task.FromResult(Result.Success());

        public Task<Result> DeleteTargetAsync(
            string dns, string targetName, ClusterSecrets secrets, CancellationToken ct = default)
            => Task.FromResult(Result.Success());

        public Task<Result> ReplaceDenylistAsync(
            string dns, IReadOnlyList<DenyReplaceEntry> entries,
            ClusterIssuedPki orchestrator, ClusterCaMaterial ca, CancellationToken ct = default)
            => Task.FromResult(Result.Success());

        public Task<Result<ProbeReport>> ProbeAsync(
            string dns, ClusterSecrets secrets, CancellationToken ct = default)
        {
            ProbeCalls.Add(dns);
            if (ProbeErrors.TryGetValue(dns, out var error))
                return Task.FromResult(Result<ProbeReport>.Failed(error));
            return Task.FromResult(Result<ProbeReport>.Success(
                Probes.TryGetValue(dns, out var report)
                    ? report
                    : new ProbeReport(true)));
        }

        public Task<Result<SyncReportPage>> SyncReportAsync(
            string dns, string bucket, string? marker, ClusterSecrets secrets, CancellationToken ct = default)
        {
            SyncCalls.Add((dns, marker));
            if (SyncErrors.TryGetValue(dns, out var error))
                return Task.FromResult(Result<SyncReportPage>.Failed(error));
            if (SyncPages.TryGetValue(dns, out var pages)
                && pages.TryGetValue(marker ?? string.Empty, out var page))
                return Task.FromResult(Result<SyncReportPage>.Success(page));
            return Task.FromResult(Result<SyncReportPage>.Success(
                new SyncReportPage(0, "0000000000000000", null)));
        }

        public Task<Result<IReadOnlyList<BucketEntry>>> ListBucketEntriesAsync(
            string dns, string bucket, ClusterSecrets secrets, CancellationToken ct = default)
        {
            ListCalls.Add(dns);
            return Task.FromResult(Result<IReadOnlyList<BucketEntry>>.Success(
                Buckets.TryGetValue(dns, out var entries) ? entries : []));
        }
    }

    // Фейк канала 3 с записью составов батчей и инъекцией отказа записи.
    private sealed class ProbeStoreHandler : HttpMessageHandler
    {
        private ulong _revision = 1;
        public Dictionary<string, string?> Values { get; } = new(StringComparer.Ordinal);
        public List<string[]> WriteBatches { get; } = [];
        public List<string> Deletes { get; } = [];
        public Func<string[], bool>? ShouldFailWrite { get; set; }
        public Action<string[]>? AfterBatchWrite { get; set; }
        public bool FailDelete { get; set; }
        public bool Unavailable { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Unavailable)
                return Json(HttpStatusCode.ServiceUnavailable, "{}");

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/settings/read", StringComparison.Ordinal))
            {
                using var doc = JsonDocument.Parse(body);
                var prefixes = doc.RootElement.GetProperty("prefixes")
                    .EnumerateArray().Select(e => e.GetString()!).ToArray();
                var items = Values
                    .Where(kv => kv.Value is not null
                                 && prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
                    .Select(kv => new
                    {
                        key = kv.Key,
                        value_b64 = Encode(kv.Value!),
                        mod_revision = _revision,
                        version = 1UL,
                    })
                    .ToArray();
                return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { items }));
            }

            if (path.EndsWith("/settings/delete", StringComparison.Ordinal))
            {
                if (FailDelete)
                    return Json(HttpStatusCode.ServiceUnavailable, "{}");
                using var doc = JsonDocument.Parse(body);
                var prefixes = doc.RootElement.GetProperty("prefixes")
                    .EnumerateArray().Select(e => e.GetString()!).ToArray();
                Deletes.AddRange(prefixes);
                var keys = Values.Keys
                    .Where(k => prefixes.Any(p => k.StartsWith(p, StringComparison.Ordinal)))
                    .ToArray();
                foreach (var key in keys)
                    Values.Remove(key);
                return Json(HttpStatusCode.OK, $$"""{"deleted":{{keys.Length}}}""");
            }

            if (path.EndsWith("/settings", StringComparison.Ordinal))
            {
                using var doc = JsonDocument.Parse(body);
                var batch = doc.RootElement.GetProperty("items").EnumerateArray()
                    .Select(element => (
                        Key: element.GetProperty("key").GetString()!,
                        Value: Encoding.UTF8.GetString(Convert.FromBase64String(
                            element.GetProperty("value_b64").GetString()!))))
                    .ToArray();
                if (ShouldFailWrite is not null && ShouldFailWrite(batch.Select(b => b.Key).ToArray()))
                    return Json(HttpStatusCode.ServiceUnavailable, "{}");
                WriteBatches.Add(batch.Select(b => b.Key).ToArray());
                foreach (var (key, value) in batch)
                    Values[key] = value;
                _revision++;
                AfterBatchWrite?.Invoke(batch.Select(b => b.Key).ToArray());
                return Json(HttpStatusCode.OK, """{"written":1}""");
            }

            throw new InvalidOperationException("unexpected path: " + path);
        }

        private static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        private static HttpResponseMessage Json(HttpStatusCode status, string body)
            => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class ProbeRig(
        ProbeStoreHandler store,
        SettingsRepository repository,
        FakeAdmin admin,
        MutableClock clock,
        SyncProbeProcess probe,
        PulseCounter pulse)
    {
        public ProbeStoreHandler Store { get; } = store;
        public SettingsRepository Repository { get; } = repository;
        public FakeAdmin Admin { get; } = admin;
        public MutableClock Clock { get; } = clock;
        public SyncProbeProcess Probe { get; } = probe;
        public PulseCounter Pulse { get; } = pulse;

        public ConnectivityStatus? Connectivity()
        {
            Store.Values.TryGetValue(ConnectivityKey, out var raw);
            return raw is null ? null : DomainValidation.TryParseConnectivity(raw).Throw().Value;
        }

        public SyncStatus? Sync()
        {
            Store.Values.TryGetValue(SyncKey, out var raw);
            return raw is null ? null : DomainValidation.TryParseSyncStatus(raw).Throw().Value;
        }

        public WorkJournalRecord? Journal()
        {
            Store.Values.TryGetValue(WorkKey, out var raw);
            return raw is null ? null : DomainValidation.TryParseWorkJournal(raw).Throw().Value;
        }

        public void SetFreshStatuses(long? checkedUnix = null)
        {
            var stamp = checkedUnix ?? Now.Add(-Fresh).ToUnixTimeSeconds();
            Store.Values[ConnectivityKey] = DomainJson.Canonical(
                new ConnectivityStatus(ConnectivityStatus.StateOk, stamp, new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)));
            Store.Values[SyncKey] = DomainJson.Canonical(
                new SyncStatus(SyncStatus.StateSynced, stamp, []));
        }

        public void RefreshClaim()
        {
            Store.Values[ClaimKey] =
                $$"""{"instance":"{{Worker}}","since_unix":{{Clock.GetUtcNow().ToUnixTimeSeconds()}}}""";
        }
    }

    private static ProbeRig CreateRig(
        string[] instances,
        string? links = null,
        string? denylist = null,
        bool freshStatuses = false,
        bool probeRequest = false,
        int syncMaxPages = 20,
        Func<string[], bool>? shouldFailWrite = null)
    {
        var store = new ProbeStoreHandler { ShouldFailWrite = shouldFailWrite };
        var repository = new SettingsRepository(new HttpClient(store), BaseUrl);
        var clock = new MutableClock(Now);
        var claims = new ClusterClaims(repository);
        var admin = new FakeAdmin();
        var pulse = new PulseCounter();
        var probe = new SyncProbeProcess(
            repository, claims, admin, Bucket,
            new S3WorkerThresholds(100, 90, 15, 60, syncMaxPages),
            Worker, clock, pulse: pulse.Increment);

        store.Values[ClaimKey] = $$"""{"instance":"{{Worker}}","since_unix":{{Now.ToUnixTimeSeconds()}}}""";
        store.Values["/s3/clusters/demo/config"] =
            $$"""{"platform":"owns3","nodes":{{instances.Length}},"created_unix":1000}""";
        store.Values["/s3/clusters/demo/secrets"] =
            """{"root_user":"s3w-demo-root","root_password":"root-secret-value"}""";
        if (links is not null)
            store.Values["/s3/clusters/demo/links"] = links;
        if (denylist is not null)
            store.Values["/s3/clusters/demo/denylist"] = denylist;
        if (probeRequest)
            store.Values[ProbeRequestKey] =
                $$"""{"requested_unix":{{Now.ToUnixTimeSeconds()}},"requested_by":"adminpanel"}""";

        var portalloc = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var name in instances)
        {
            var dns = $"s3w-demo-{name}";
            store.Values[$"/s3/clusters/demo/nodes/{name}/state"] = "\"RUNNING\"";
            portalloc[name] = new { dns, s3 = 9000 };
            admin.Probes[dns] = new ProbeReport(true, instances
                .Where(other => !string.Equals(other, name, StringComparison.Ordinal))
                .Select(other => new ProbeTarget(other, true, 1))
                .ToArray());
            admin.SyncPages[dns] = new Dictionary<string, SyncReportPage>(StringComparer.Ordinal)
            {
                [string.Empty] = new SyncReportPage(0, "0000000000000000", null),
            };
        }
        store.Values["/s3worker/portalloc/demo"] = JsonSerializer.Serialize(portalloc);

        var rig = new ProbeRig(store, repository, admin, clock, probe, pulse);
        if (freshStatuses)
            rig.SetFreshStatuses();
        return rig;
    }

    private static string Hash(params (string Key, long ModTimeUnixMs)[] entries)
    {
        // Порядко-независимая XOR 64-бит FNV-1a свёртка OwnS3.Replication.SyncReportHash.
        ulong xor = 0;
        foreach (var (key, modTime) in entries)
        {
            ulong hash = 14695981039346656037UL;
            foreach (var b in Encoding.UTF8.GetBytes(key))
                hash = (hash ^ b) * 1099511628211UL;
            var bytes = BitConverter.GetBytes(modTime);
            foreach (var b in bytes)
                hash = (hash ^ b) * 1099511628211UL;
            xor ^= hash;
        }
        return xor.ToString("x16");
    }

    private static SyncReportPage Page(string? marker, string? nextMarker, params (string Key, long ModTimeUnixMs)[] entries)
        => new(entries.Length, Hash(entries), nextMarker,
            entries.Length > 0 ? entries[0].Key : null,
            entries.Length > 0 ? entries[0].ModTimeUnixMs : 0,
            entries.Length > 0 ? entries[^1].Key : null,
            entries.Length > 0 ? entries[^1].ModTimeUnixMs : 0);

    private sealed class PulseCounter
    {
        public int Count { get; private set; }
        public void Increment() => Count++;
    }

    [Fact]
    public async Task F0_NoOpWhenFreshAndNoRequest()
    {
        // Обе половины свежие и внеплановой заявки нет — ни записи журнала, ни опроса нод.
        var rig = CreateRig(["e1", "e2"], """[{"a":"e1","b":"e2"}]""", freshStatuses: true);

        var result = await rig.Probe.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Journal().Should().BeNull();
        rig.Admin.ProbeCalls.Should().BeEmpty();
        rig.Admin.SyncCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task F0_ProbeRequestOverridesPeriodGate()
    {
        var rig = CreateRig(["e1", "e2"], """[{"a":"e1","b":"e2"}]""",
            freshStatuses: true, probeRequest: true);

        var result = await rig.Probe.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Journal()!.Op.Should().Be("sync-probe");
        rig.Journal()!.Phase.Should().Be("probed");
        rig.Connectivity()!.CheckedUnix.Should().Be(Now.ToUnixTimeSeconds());
        rig.Sync()!.CheckedUnix.Should().Be(Now.ToUnixTimeSeconds());
        rig.Store.Values.Should().NotContainKey(ProbeRequestKey);
        rig.Store.Deletes.Should().ContainSingle().Which.Should().Be(ProbeRequestKey);
    }

    [Fact]
    public async Task F2_ProbeMatrixAndOkAggregate()
    {
        var rig = CreateRig(["e1", "e2"], """[{"a":"e1","b":"e2"}]""");

        var result = await rig.Probe.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var conn = rig.Connectivity()!;
        conn.State.Should().Be(ConnectivityStatus.StateOk);
        conn.Links.Should().NotBeNull();
        conn.Links!["e1"]["e2"].Should().Be("ok");
        conn.Links["e2"]["e1"].Should().Be("ok");
        rig.Sync()!.State.Should().Be(SyncStatus.StateSynced);
        rig.Admin.ProbeCalls.Should().BeEquivalentTo(["s3w-demo-e1", "s3w-demo-e2"]);
        rig.Probe.DrainCounts()["links-ok"].Should().Be(2);
        rig.Probe.DrainCounts()["pairs-synced"].Should().Be(1);
        rig.Probe.DrainCounts()["runs-ok"].Should().Be(1);
        rig.Journal()!.Phase.Should().Be("probed");
        rig.Pulse.Count.Should().BeGreaterThan(0, "длинные S3-операции зонда несут пульс живости");
    }

    [Fact]
    public async Task F2_EmptyLinksIsOkWithEmptyMatrix()
    {
        var rig = CreateRig(["e1", "e2"]);

        var result = await rig.Probe.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Connectivity()!.State.Should().Be(ConnectivityStatus.StateOk);
        rig.Connectivity()!.Links.Should().BeEmpty();
        rig.Sync()!.State.Should().Be(SyncStatus.StateSynced);
        rig.Sync()!.Pairs.Should().BeEmpty();
        rig.Probe.DrainCounts()["links-ok"].Should().Be(0);
        rig.Probe.DrainCounts()["pairs-synced"].Should().Be(0);
    }

    [Fact]
    public async Task F2_DegradedAndDownAggregates()
    {
        var links = """[{"a":"e1","b":"e2"},{"a":"e1","b":"e3"}]""";
        var rig = CreateRig(["e1", "e2", "e3"], links);
        // e1 не видит e2 → один настроенный линк offline, второй жив → DEGRADED.
        rig.Admin.Probes["s3w-demo-e1"] = new ProbeReport(true,
            [new ProbeTarget("e2", false), new ProbeTarget("e3", true)]);

        (await rig.Probe.RunAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        rig.Connectivity()!.State.Should().Be(ConnectivityStatus.StateDegraded);
        rig.Connectivity()!.Links!["e1"]["e2"].Should().Be("offline");
        rig.Connectivity()!.Links!["e1"]["e3"].Should().Be("ok");
        rig.Probe.DrainCounts()["links-offline"].Should().BeGreaterThan(0);

        // Все настроенные линки недоступны → DOWN, статус не подменяется выдуманным ok.
        rig.Clock.Advance(TimeSpan.FromSeconds(61));
        rig.RefreshClaim();
        rig.Admin.Probes["s3w-demo-e1"] = new ProbeReport(true,
            [new ProbeTarget("e2", false), new ProbeTarget("e3", false)]);
        rig.Admin.Probes["s3w-demo-e2"] = new ProbeReport(true, [new ProbeTarget("e1", false)]);
        rig.Admin.Probes["s3w-demo-e3"] = new ProbeReport(true, [new ProbeTarget("e1", false)]);

        (await rig.Probe.RunAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        rig.Connectivity()!.State.Should().Be(ConnectivityStatus.StateDown);
        rig.Connectivity()!.ProbeError.Should().BeNull();
    }

    [Fact]
    public async Task F3_SyncReportHashMismatchTriggersBucketDiff()
    {
        var rig = CreateRig(["e1", "e2"], """[{"a":"e1","b":"e2"}]""");
        (string Key, long ModTimeUnixMs) common = ("shared/obj", 1000L);
        (string Key, long ModTimeUnixMs) onlyFrom = ("from/obj", 2000L);
        (string Key, long ModTimeUnixMs) onlyTo = ("to/obj", 3000L);
        rig.Admin.SyncPages["s3w-demo-e1"][string.Empty] = Page(null, null, common, onlyFrom);
        rig.Admin.SyncPages["s3w-demo-e2"][string.Empty] = Page(null, null, common, onlyTo);
        rig.Admin.Buckets["s3w-demo-e1"] =
            [new BucketEntry(common.Key, common.ModTimeUnixMs, 10),
             new BucketEntry(onlyFrom.Key, onlyFrom.ModTimeUnixMs, 25)];
        rig.Admin.Buckets["s3w-demo-e2"] =
            [new BucketEntry(common.Key, common.ModTimeUnixMs, 10),
             new BucketEntry(onlyTo.Key, onlyTo.ModTimeUnixMs, 40)];
        rig.Admin.Statuses["s3w-demo-e2"] = new ReplicationStatus(true,
            [new ReplicationNeighbor("e1", Online: true, FetchQueueDepth: 3, FetchLagSeconds: 1.5)]);

        (await rig.Probe.RunAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        var sync = rig.Sync()!;
        sync.State.Should().Be(SyncStatus.StateLagging, "лаг приёмника известен → догон");
        var pair = sync.Pairs.Should().ContainSingle().Subject;
        pair.From.Should().Be("e1");
        pair.To.Should().Be("e2");
        pair.Missing.Should().Be(1);
        pair.Extra.Should().Be(1);
        pair.LagBytes.Should().Be(25);
        pair.LagObjects.Should().Be(3);
        rig.Admin.ListCalls.Should().Contain("s3w-demo-e1").And.Contain("s3w-demo-e2");
        rig.Probe.DrainCounts()["pairs-lagging"].Should().Be(1);

        // Без прогресса догона на приёмнике → DIVERGED.
        rig.Clock.Advance(TimeSpan.FromSeconds(61));
        rig.RefreshClaim();
        rig.Admin.Statuses["s3w-demo-e2"] = new ReplicationStatus(true,
            [new ReplicationNeighbor("e1", Online: true, FetchQueueDepth: 0, FetchLagSeconds: 0)]);
        (await rig.Probe.RunAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        rig.Sync()!.State.Should().Be(SyncStatus.StateDiverged);
        rig.Probe.DrainCounts()["pairs-diverged"].Should().Be(1);
    }

    [Fact]
    public async Task F3_SyncMaxPagesBudgetRecordsWarning()
    {
        var rig = CreateRig(["e1", "e2"], """[{"a":"e1","b":"e2"}]""", syncMaxPages: 2);
        var p1 = Page(null, "k1", ("k1", 1000L));
        var p2 = Page("k1", "k2", ("k2", 1000L));
        var p3 = Page("k2", null, ("k3", 1000L));
        foreach (var dns in new[] { "s3w-demo-e1", "s3w-demo-e2" })
        {
            rig.Admin.SyncPages[dns][string.Empty] = p1;
            rig.Admin.SyncPages[dns]["k1"] = p2;
            rig.Admin.SyncPages[dns]["k2"] = p3;
        }
        rig.Admin.ProbeErrors["s3w-demo-e2"] =
            new OwnS3AdminException(HttpMethod.Post, "/admin/replication/probe", HttpStatusCode.BadGateway);

        var result = await rig.Probe.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue("транзиент по паре не фейлит тик");
        var sync = rig.Sync()!;
        sync.LastError.Should().NotBeNullOrEmpty("превышение бюджета страниц фиксируется в last_error");
        sync.LastError.Should().Contain("page budget");
        sync.LastError.Should().NotContain("root-secret-value");
        sync.Pairs.Should().BeEmpty("непроверенная пара не подменяется выдуманными счётчиками");
        rig.Connectivity()!.ProbeError.Should().NotBeNullOrEmpty();
        rig.Probe.DrainCounts()["pairs-lagging"].Should().Be(1);
        rig.Probe.DrainCounts()["runs-ok"].Should().Be(1);
    }

    [Fact]
    public async Task F4_AtomicBatchAndRequestDeleteOnlyOnSuccess()
    {
        var lastGoodUnix = Now.Add(-Fresh).ToUnixTimeSeconds();
        var rig = CreateRig(["e1", "e2"], """[{"a":"e1","b":"e2"}]""",
            freshStatuses: false, probeRequest: true,
            shouldFailWrite: keys => keys.Contains(ConnectivityKey) && keys.Contains(SyncKey));
        rig.SetFreshStatuses(lastGoodUnix);
        rig.Store.WriteBatches.Clear();

        var failed = await rig.Probe.RunAsync(Cluster, CancellationToken.None);

        failed.IsSuccess.Should().BeFalse();
        rig.Journal()!.Phase.Should().Be("probe-failed");
        rig.Journal()!.LastError.Should().NotBeNullOrEmpty();
        rig.Connectivity()!.State.Should().Be(ConnectivityStatus.StateOk, "последний достоверный агрегат сохраняется");
        rig.Connectivity()!.CheckedUnix.Should().Be(lastGoodUnix);
        rig.Connectivity()!.ProbeError.Should().NotBeNullOrEmpty();
        rig.Sync()!.State.Should().Be(SyncStatus.StateSynced);
        rig.Sync()!.CheckedUnix.Should().Be(lastGoodUnix);
        rig.Sync()!.LastError.Should().NotBeNullOrEmpty();
        rig.Store.Values.Should().ContainKey(ProbeRequestKey, "заявка живёт до успеха");
        rig.Store.Deletes.Should().BeEmpty("заявка не сносится при отказе");
        rig.Probe.DrainCounts()["runs-failed"].Should().Be(1);

        rig.Store.ShouldFailWrite = null;
        rig.Store.WriteBatches.Clear();
        var succeeded = await rig.Probe.RunAsync(Cluster, CancellationToken.None);

        succeeded.IsSuccess.Should().BeTrue(succeeded.Error?.Message);
        rig.Store.WriteBatches.Should().Contain(batch =>
            batch.Contains(ConnectivityKey) && batch.Contains(SyncKey),
            "обе половины пишутся одним батчем");
        rig.Connectivity()!.CheckedUnix.Should().Be(Now.ToUnixTimeSeconds());
        rig.Sync()!.CheckedUnix.Should().Be(Now.ToUnixTimeSeconds());
        rig.Store.Values.Should().NotContainKey(ProbeRequestKey);
        rig.Store.Deletes.Should().Contain(ProbeRequestKey);
        rig.Journal()!.Phase.Should().Be("probed");
        rig.Probe.DrainCounts()["runs-ok"].Should().Be(1);

        // Отказ settings/delete ПОСЛЕ успешного батча не откатывает свежие статусы
        // и не считается провалом прохода; заявка живёт до успешного сноса (F4).
        rig.Store.Values[ProbeRequestKey] =
            $$"""{"requested_unix":{{Now.ToUnixTimeSeconds()}},"requested_by":"adminpanel"}""";
        rig.Store.Deletes.Clear();
        rig.Store.FailDelete = true;
        var deleteFailed = await rig.Probe.RunAsync(Cluster, CancellationToken.None);
        deleteFailed.IsSuccess.Should().BeTrue("статусы уже зафиксированы, проход не провален");
        rig.Connectivity()!.CheckedUnix.Should().Be(Now.ToUnixTimeSeconds());
        rig.Connectivity()!.ProbeError.Should().BeNull();
        rig.Sync()!.CheckedUnix.Should().Be(Now.ToUnixTimeSeconds());
        rig.Sync()!.LastError.Should().BeNull();
        rig.Store.Values.Should().ContainKey(ProbeRequestKey);
        rig.Store.Deletes.Should().BeEmpty();
        rig.Journal()!.Phase.Should().Be("probed");
        rig.Journal()!.LastError.Should().NotBeNullOrEmpty();
        rig.Probe.DrainCounts()["runs-ok"].Should().Be(2);
        rig.Probe.DrainCounts()["runs-failed"].Should().Be(1);

        // Потеря клэйма после успешного батча до delete: заявка не сносится,
        // статусы не откатываются к старому снапшоту.
        rig.Store.FailDelete = false;
        rig.Store.Deletes.Clear();
        rig.Store.AfterBatchWrite = keys =>
        {
            if (keys.Contains(ConnectivityKey) && keys.Contains(SyncKey))
            {
                rig.Store.Values[ClaimKey] =
                    $$"""{"instance":"worker-b","since_unix":{{Now.ToUnixTimeSeconds()}}}""";
                rig.Store.AfterBatchWrite = null;
            }
        };
        var claimLost = await rig.Probe.RunAsync(Cluster, CancellationToken.None);
        claimLost.IsSuccess.Should().BeFalse();
        rig.Connectivity()!.CheckedUnix.Should().Be(Now.ToUnixTimeSeconds());
        rig.Connectivity()!.ProbeError.Should().BeNull();
        rig.Store.Values.Should().ContainKey(ProbeRequestKey);
        rig.Store.Deletes.Should().BeEmpty("без живого клэйма заявка не удаляется");
        rig.Probe.DrainCounts()["runs-ok"].Should().Be(3);
        rig.Probe.DrainCounts()["runs-failed"].Should().Be(1);
    }
}
