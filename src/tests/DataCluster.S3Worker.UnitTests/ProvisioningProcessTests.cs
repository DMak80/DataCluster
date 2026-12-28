using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class ProvisioningProcessTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string Cluster = "demo";
    private const string ConfigKey = "/s3/clusters/demo/config";
    private const string ClaimKey = "/s3worker/claims/demo";
    private const string WorkKey = "/s3worker/work/demo";
    private const string PortAllocKey = "/s3worker/portalloc/demo";
    private const string PortAllocLockKey = "/s3worker/locks/portalloc";

    private static string ConfigJson(string? state = "NOT_INITIALIZED", bool etcdBackup = false, int nodes = 1)
        => state is null
            ? $$"""{"platform":"owns3","nodes":{{nodes}},"created_unix":1000{{(etcdBackup ? ",\"etcd_backup\":true" : "")}}}"""
            : $$"""{"platform":"owns3","nodes":{{nodes}},"created_unix":1000,"state":"{{state}}"{{(etcdBackup ? ",\"etcd_backup\":true" : "")}}}""";

    private static string JsonString(string value) => $"\"{value}\"";

    private static Stage4Rig CreateRig(
        string? state = "NOT_INITIALIZED",
        bool etcdBackup = false,
        int nodes = 1,
        string? extraConfig = null,
        Stage4SettingsStore? store = null)
    {
        var rig = new Stage4Rig(store ?? new Stage4SettingsStore());
        rig.Store.Values[ConfigKey] = extraConfig ?? ConfigJson(state, etcdBackup, nodes);
        for (var i = 1; i <= nodes; i++)
        {
            var instance = $"e{i}";
            rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/placement"] = """{"docker_host":"local"}""";
            rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/resources"] = """{"cpu":"2","mem":"4Gi","disk":"20Gi"}""";
            rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/state"] = JsonString("NOT_INITIALIZED");
        }
        return rig;
    }

    private static WorkJournalRecord Journal(Stage4Rig rig)
    {
        var raw = rig.Store.Values[WorkKey];
        raw.Should().NotBeNull("фаза журнала должна быть записана");
        return DomainValidation.TryParseWorkJournal(raw!).Throw().Value;
    }

    [Fact]
    public async Task P0_ClaimAndJournalStarted()
    {
        var rig = CreateRig();

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Store.WriteHistory.Should().Contain(v => v.Contains("\"instance\":\"worker-a\"")
                                                     && v.Contains($"\"since_unix\":{rig.Clock.GetUtcNow().ToUnixTimeSeconds()}"));
        var journal = Journal(rig);
        journal.Op.Should().Be("provision");
        journal.Phase.Should().Be("done");
        rig.Store.WriteHistory.Should().Contain(v => v.Contains("\"op\":\"provision\"")
                                                     && v.Contains("\"phase\":\"started\"")
                                                     && v.Contains($"\"updated_unix\":{rig.Clock.GetUtcNow().ToUnixTimeSeconds()}"));
        rig.Store.Reads.Should().Contain("/s3/clusters/");
        rig.Store.Reads.Should().Contain("/s3worker/");
        rig.Engine.CreateContainerCalls.Should().Be(1);
    }

    [Fact]
    public async Task P1_PlacementAndPortallocUnderLock()
    {
        var rig = CreateRig();

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/placed_on"].Should().Be(JsonString("local"));
        rig.Store.Values[PortAllocKey].Should().Be(
            """{"e1":{"dns":"s3w-demo-e1","s3":9000}}""");
        rig.Store.Values.Should().NotContainKey(PortAllocLockKey);
        rig.Store.WriteHistory.Should().Contain(v => v.Contains("\"phase\":\"planned\""));
        rig.Engine.CreateContainerCalls.Should().Be(1);

        // Проигрыш глобального клэйма portalloc — waiting-фаза, без docker-мутаций.
        var blocked = CreateRig(store: new Stage4SettingsStore(new Dictionary<string, string?>()));
        var blockedNow = blocked.Clock.GetUtcNow().ToUnixTimeSeconds();
        blocked.Store.Values[PortAllocLockKey] = $$"""{"instance":"worker-b","since_unix":{{blockedNow + 1}}}""";
        blocked.Store.Versions[PortAllocLockKey] = 1;
        blocked.Store.ModRevisions[PortAllocLockKey] = 1;
        var blockedResult = await blocked.Process.RunAsync(Cluster, CancellationToken.None);
        blockedResult.IsSuccess.Should().BeTrue(blockedResult.Error?.Message);
        Journal(blocked).Phase.Should().Be("waiting-portalloc-lock");
        blocked.Engine.CreateContainerCalls.Should().Be(0);
        blocked.Store.Values.Should().NotContainKey(PortAllocKey);
        blocked.Store.Values[PortAllocLockKey].Should().Contain("worker-b");
    }

    [Fact]
    public async Task P1_ZeroInstancesSkipsDocker()
    {
        var rig = CreateRig(nodes: 0);

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.EnsureVolumeCalls.Should().Be(0);
        rig.Engine.CreateContainerCalls.Should().Be(0);
        rig.Engine.StartCalls.Should().Be(0);
        rig.Store.Values.Should().NotContainKey("/s3/clusters/demo/endpoints",
            "endpoints существует ⟺ ≥1 инстанс");
        rig.Store.Values[ConfigKey].Should().Be(ConfigJson(null, nodes: 0));
        Journal(rig).Phase.Should().Be("done");
        rig.Store.Values.Should().NotContainKey(ClaimKey);
    }

    [Fact]
    public async Task P1_EtcdBackupHalfPairIsInvalidSecrets()
    {
        var rig = CreateRig(etcdBackup: true);
        rig.Getenv = key => key == "S3W_ETCD_BACKUP_ACCESSKEY" ? "ak-only" : null;

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeFalse("неполная спец-пара — permanent-отказ фазы");
        Journal(rig).Phase.Should().Be("invalid-secrets");
        Journal(rig).LastError.Should().NotContain("ak-only");
        rig.Engine.CreateContainerCalls.Should().Be(0);
        rig.Store.Values.Should().ContainKey(ClaimKey, "клэйм жив, takeover только после TTL");
        rig.Store.Values.Should().NotContainKey("/s3/clusters/demo/secrets");

        // Полная спец-пара пропускает гвард и не пишет секреты в этапе 9.
        var full = CreateRig(etcdBackup: true);
        full.Getenv = key => key switch
        {
            "S3W_ETCD_BACKUP_ACCESSKEY" => "ak-valid",
            "S3W_ETCD_BACKUP_SECRETKEY" => "sk-valid",
            _ => null,
        };
        var fullResult = await full.Process.RunAsync(Cluster, CancellationToken.None);
        fullResult.IsSuccess.Should().BeTrue(fullResult.Error?.Message);
        full.Store.Values.Should().NotContainKey("/s3/clusters/demo/secrets");
        full.Store.Values[ConfigKey].Should().Be(ConfigJson(null, etcdBackup: true));
    }

    [Fact]
    public async Task P2_StateProvisioningWrittenBeforeDocker()
    {
        var rig = CreateRig();
        rig.Store.OnWrite = (key, _) =>
        {
            if (key == "/s3/clusters/demo/nodes/e1/state"
                && string.Equals(rig.Store.Values[key], JsonString("PROVISIONING"), StringComparison.Ordinal))
                rig.Engine.CreateContainerCalls.Should().Be(0, "state пишется до docker-мутации");
        };

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.CreateContainerCalls.Should().Be(1);
        rig.Store.WriteHistory.Should().Contain("\"PROVISIONING\"");
        rig.Store.Values[ConfigKey].Should().Be(ConfigJson(null));

        // Re-run: Existing docker-факт сверяется, контейнер не пересоздаётся.
        var again = await rig.Process.RunAsync(Cluster, CancellationToken.None);
        again.IsSuccess.Should().BeTrue(again.Error?.Message);
        rig.Engine.CreateContainerCalls.Should().Be(1);
        rig.Engine.ListContainersCalls.Should().BeGreaterThan(1);

        // Потеря клэйма между P1 и P2: живая сверка прерывает тик до state и docker.
        var lost = CreateRig();
        lost.Store.OnWrite = (key, value) =>
        {
            if (key == WorkKey && value?.Contains("\"phase\":\"planned\"") == true)
                lost.StealClaim();
        };
        var lostResult = await lost.Process.RunAsync(Cluster, CancellationToken.None);
        lostResult.IsSuccess.Should().BeFalse();
        lostResult.Error!.Message.Should().Contain("cluster claim lost");
        lost.Engine.CreateContainerCalls.Should().Be(0);
        lost.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(JsonString("NOT_INITIALIZED"));
        lost.Store.Values[ClaimKey].Should().Contain("worker-b");
    }

    [Fact]
    public async Task P2_BaseEnvHasDataDirAndAdvertisedEndpoint()
    {
        var rig = CreateRig();

        var env = await rig.EnvComposer.ComposeAsync(Cluster, "e1", "s3w-demo-e1", CancellationToken.None);
        env.IsSuccess.Should().BeTrue(env.Error?.Message);
        env.Value["OWNS3_DATA_DIR"].Should().Be("/data");
        env.Value["OWNS3_REPLICATION_ADVERTISED_ENDPOINT"].Should().Be("http://s3w-demo-e1:9000");

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.LastSpec.Should().NotBeNull();
        var specEnv = rig.Engine.LastSpec!.Env;
        specEnv.Should().NotBeNull();
        specEnv!["OWNS3_DATA_DIR"].Should().Be("/data");
        specEnv["OWNS3_REPLICATION_ADVERTISED_ENDPOINT"].Should().Be("http://s3w-demo-e1:9000");
        rig.Engine.LastSpec.VolumeName.Should().Be("s3w-demo-e1-data");
        rig.Engine.LastSpec.VolumeDest.Should().Be("/data");
    }

    [Fact]
    public async Task P25_WaitingNodesBudgetNodeBootSec()
    {
        var rig = CreateRig();
        rig.Health.Status = HttpStatusCode.ServiceUnavailable;
        rig.BeforeRun = () => rig.Clock.Advance(TimeSpan.FromSeconds(rig.Thresholds.NodeBootSec - 1));

        var first = await rig.Process.RunAsync(Cluster, CancellationToken.None);
        first.IsSuccess.Should().BeTrue(first.Error?.Message, "waiting-nodes — InProgress, не ошибка тика");
        Journal(rig).Phase.Should().Be("waiting-nodes");
        Journal(rig).LastError.Should().BeNull();
        rig.Store.Values.Should().NotContainKey("/s3/clusters/demo/endpoints");
        rig.Store.Values.Should().NotContainKey("/s3/clusters/demo/secrets");
        rig.Store.Values.Should().ContainKey(ClaimKey, "клэйм жив до завершения");

        // N2: диагностика secrets-deferred не затирает waiting-nodes и first_seen.
        var firstSeen = Journal(rig).UpdatedUnix;
        var writesBeforeDiagnostic = rig.Store.Writes;
        var diagnostic = await rig.Secrets.EnsureAsync(Cluster, CancellationToken.None);
        diagnostic.IsSuccess.Should().BeTrue(diagnostic.Error?.Message);
        diagnostic.Value.Should().BeNull();
        Journal(rig).Phase.Should().Be("waiting-nodes");
        Journal(rig).UpdatedUnix.Should().Be(firstSeen);
        rig.Store.Writes.Should().Be(writesBeforeDiagnostic);
        rig.Store.WriteHistory.Skip(writesBeforeDiagnostic).Should()
            .NotContain(v => v.Contains("\"phase\":\"secrets-deferred\""));

        // N2: даже при отказе шва на ретрае finally восстанавливает waiting-nodes с first_seen.
        var guardRig = CreateRig();
        guardRig.Health.Status = HttpStatusCode.ServiceUnavailable;
        guardRig.BeforeRun = () => guardRig.Clock.Advance(TimeSpan.FromSeconds(guardRig.Thresholds.NodeBootSec - 1));
        (await guardRig.Process.RunAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        var guardFirstSeen = Journal(guardRig).UpdatedUnix;
        var guardWritesBefore = guardRig.Store.Writes;
        var guarded = new ProvisioningProcess(
            guardRig.Repository, guardRig.Claims, guardRig.Gateway, guardRig.Placement, guardRig.PortAlloc,
            new FailingSecretsProvider(), guardRig.Buckets, guardRig.Mesh, guardRig.Thresholds, "worker-a",
            guardRig.Getenv, guardRig.Clock, _ => ValueTask.CompletedTask);
        var guardedResult = await guarded.RunAsync(Cluster, CancellationToken.None);
        guardedResult.IsSuccess.Should().BeFalse();
        guardRig.Store.WriteHistory.Should().Contain(v => v.Contains("\"phase\":\"waiting-nodes\"")
                                                          && v.Contains($"\"updated_unix\":{guardFirstSeen}"));
        guardRig.Store.WriteHistory.Skip(guardWritesBefore).Should()
            .NotContain(v => v.Contains("\"phase\":\"secrets-deferred\""));

        rig.Clock.Advance(TimeSpan.FromSeconds(rig.Thresholds.NodeBootSec));
        var expired = await rig.Process.RunAsync(Cluster, CancellationToken.None);
        expired.IsSuccess.Should().BeTrue(expired.Error?.Message);
        Journal(rig).Phase.Should().Be("waiting-nodes");
        Journal(rig).LastError.Should().Contain(rig.Thresholds.NodeBootSec.ToString());
        rig.Store.Values[ConfigKey].Should().Be(ConfigJson("NOT_INITIALIZED"), "P5 не выполнен");
    }

    [Fact]
    public async Task P2_P3_P4_DeferredSeamsAreNoOp()
    {
        var rig = CreateRig();

        var secrets = await rig.Secrets.EnsureAsync(Cluster, CancellationToken.None);
        secrets.IsSuccess.Should().BeTrue(secrets.Error?.Message);
        secrets.Value.Should().BeNull();
        rig.Store.Values.Should().NotContainKey("/s3/clusters/demo/secrets");
        Journal(rig).Phase.Should().Be("secrets-deferred");
        Journal(rig).LastError.Should().BeNull();

        var read = await rig.Secrets.TryReadAsync(Cluster, CancellationToken.None);
        read.IsSuccess.Should().BeTrue(read.Error?.Message);
        read.Value.Should().BeNull();

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Store.WriteHistory.Should().Contain(v => v.Contains("\"phase\":\"secrets-deferred\""));
        rig.Store.WriteHistory.Should().Contain(v => v.Contains("\"phase\":\"buckets-deferred\""));
        rig.Store.WriteHistory.Should().Contain(v => v.Contains("\"phase\":\"mesh-deferred\""));
        rig.Store.Values.Should().NotContainKey("/s3/clusters/demo/secrets", "этап 9 не генерирует секреты");
        rig.Store.Values["/s3/clusters/demo/endpoints"].Should().Be("\"s3w-demo-e1:9000\"");
        Journal(rig).Phase.Should().Be("done");
    }

    [Fact]
    public async Task P5_EndpointsAndStateRemovedByRmw()
    {
        var rig = CreateRig(nodes: 2);
        var configReads = 0;
        rig.Store.BeforeRead = (_, prefix) =>
        {
            if (prefix == ConfigKey && ++configReads == 2)
            {
                // Конкурентная запись между чтением mod_revision и финальной записью P5.
                rig.Store.Values[ConfigKey] = ConfigJson("TO_REMOVE", nodes: 2);
                rig.Store.Versions[ConfigKey] = rig.Store.Versions.GetValueOrDefault(ConfigKey, 1UL) + 1;
                rig.Store.ModRevisions[ConfigKey] = ++rig.Store.Revision;
            }
        };

        var conflict = await rig.Process.RunAsync(Cluster, CancellationToken.None);
        conflict.IsSuccess.Should().BeFalse("проигрыш RMW config → повтор тика");
        conflict.Error!.ToString().Should().Contain("config mod_revision changed");
        rig.Store.Values[ConfigKey].Should().Be(ConfigJson("TO_REMOVE", nodes: 2));
        Journal(rig).Phase.Should().Be("waiting-rmw-config");
        rig.Store.Values.Should().NotContainKey("/s3/clusters/demo/endpoints");

        // Чистый прогон: endpoints и канонический config без state.
        var clean = CreateRig(nodes: 2);
        var result = await clean.Process.RunAsync(Cluster, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        clean.Store.Values["/s3/clusters/demo/endpoints"].Should().Be(
            "\"s3w-demo-e1:9000,s3w-demo-e2:9000\"");
        clean.Store.Values[ConfigKey].Should().Be(ConfigJson(null, nodes: 2));
        using var doc = JsonDocument.Parse(clean.Store.Values[ConfigKey]!);
        doc.RootElement.TryGetProperty("state", out _).Should().BeFalse();
    }

    [Fact]
    public async Task P5_ReleasesClaimExplicitly()
    {
        var rig = CreateRig();
        var deletesBefore = rig.Store.Deletes;

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        Journal(rig).Phase.Should().Be("done");
        rig.Store.Deletes.Should().BeGreaterThan(deletesBefore);
        rig.Store.DeletePrefixes.Should().ContainSingle(p => p.Length == 1 && p[0] == ClaimKey);
        rig.Store.Values.Should().NotContainKey(ClaimKey, "клэйм снимается явно, не ждём TTL");
        rig.Store.Values.Should().NotContainKey("/s3worker/locks/portalloc");

        // Потеря клэйма перед P5: endpoints и config не пишутся, клэйм не отзывается.
        var lost = CreateRig();
        lost.Store.OnWrite = (key, value) =>
        {
            if (key == WorkKey && value?.Contains("\"phase\":\"mesh-deferred\"") == true)
                lost.StealClaim();
        };
        var lostResult = await lost.Process.RunAsync(Cluster, CancellationToken.None);
        lostResult.IsSuccess.Should().BeFalse();
        lostResult.Error!.Message.Should().Contain("cluster claim lost");
        lost.Store.Values.Should().NotContainKey("/s3/clusters/demo/endpoints");
        lost.Store.Values[ConfigKey].Should().Be(ConfigJson("NOT_INITIALIZED"));
        lost.Store.Values[ClaimKey].Should().Contain("worker-b");
    }

    [Fact]
    public async Task Provisioning_ToRemoveMidwayAborts()
    {
        var rig = CreateRig();
        rig.Store.BeforeRead = (_, prefix) =>
        {
            if (prefix == ConfigKey)
                rig.Store.Values[ConfigKey] = ConfigJson("TO_REMOVE");
        };

        var result = await rig.Process.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue("безопасная остановка, управление передаётся B");
        Journal(rig).Phase.Should().Be("aborted-state-changed");
        rig.Engine.CreateContainerCalls.Should().Be(0);
        rig.Store.Values.Should().NotContainKey("/s3/clusters/demo/endpoints");
        rig.Store.Values.Should().ContainKey(ClaimKey, "клэйм жив при передаче управления B");
    }
}

// Фейк канала 3 для процессов A/B: mod_revision/version, журнал операций и хуки гонок.
internal sealed class Stage4SettingsStore : HttpMessageHandler
{
    private int _reads;

    public Stage4SettingsStore(Dictionary<string, string?>? initial = null)
    {
        Values = initial is null
            ? new Dictionary<string, string?>(StringComparer.Ordinal)
            : new Dictionary<string, string?>(initial, StringComparer.Ordinal);
        foreach (var key in Values.Keys)
        {
            Versions[key] = 1;
            ModRevisions[key] = 1;
        }
    }

    public Dictionary<string, string?> Values { get; }
    public Dictionary<string, ulong> Versions { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ulong> ModRevisions { get; } = new(StringComparer.Ordinal);
    public ulong Revision { get; set; } = 1;
    public List<string> Reads { get; } = [];
    public List<string> WriteHistory { get; } = [];
    public List<string[]> DeletePrefixes { get; } = [];
    public int Writes { get; private set; }
    public int Deletes { get; private set; }
    public bool Unavailable { get; set; }
    public Action<int, string>? BeforeRead { get; set; }
    public Action<string, string?>? OnWrite { get; set; }
    public Action<string[]>? OnDelete { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Unavailable)
            return Json(HttpStatusCode.ServiceUnavailable, "{}");

        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(body);
        switch (request.RequestUri!.AbsolutePath)
        {
            case "/api/s3worker/settings/read":
            {
                var prefixes = doc.RootElement.GetProperty("prefixes")
                    .EnumerateArray().Select(e => e.GetString()!).ToArray();
                _reads++;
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
                        mod_revision = ModRevisions.GetValueOrDefault(kv.Key, 1UL),
                        version = Versions.GetValueOrDefault(kv.Key, 1UL),
                    })
                    .ToArray();
                return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { items }));
            }
            case "/api/s3worker/settings":
            {
                var written = 0;
                foreach (var element in doc.RootElement.GetProperty("items").EnumerateArray())
                {
                    var key = element.GetProperty("key").GetString()!;
                    var decoded = Encoding.UTF8.GetString(
                        Convert.FromBase64String(element.GetProperty("value_b64").GetString()!));
                    Values[key] = decoded;
                    WriteHistory.Add(decoded);
                    Versions[key] = Versions.GetValueOrDefault(key, 0UL) + 1;
                    ModRevisions[key] = ++Revision;
                    written++;
                    OnWrite?.Invoke(key, decoded);
                }
                Writes++;
                return Json(HttpStatusCode.OK, $$"""{"written":{{written}}}""");
            }
            case "/api/s3worker/settings/delete":
            {
                var prefixes = doc.RootElement.GetProperty("prefixes")
                    .EnumerateArray().Select(e => e.GetString()!).ToArray();
                DeletePrefixes.Add(prefixes);
                var keys = Values.Keys
                    .Where(k => prefixes.Any(p => k.StartsWith(p, StringComparison.Ordinal)))
                    .ToArray();
                foreach (var key in keys)
                {
                    Values.Remove(key);
                    Versions.Remove(key);
                    ModRevisions.Remove(key);
                }
                Revision++;
                Deletes++;
                OnDelete?.Invoke(prefixes);
                return Json(HttpStatusCode.OK, $$"""{"deleted":{{keys.Length}}}""");
            }
            default:
                return Json(HttpStatusCode.NotFound, "{}");
        }
    }

    private static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    private static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

internal sealed class MutableClock(DateTimeOffset utcNow) : TimeProvider
{
    private DateTimeOffset _now = utcNow;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan delta) => _now = _now.Add(delta);
}

internal sealed class Stage4Rig
{
    public Stage4Rig(Stage4SettingsStore store)
    {
        Store = store;
        Repository = new SettingsRepository(new HttpClient(store), "https://etcd-seed:8080");
        Claims = new ClusterClaims(Repository);
        PortAlloc = new PortAlloc(Repository, "worker-a", Claims);
        Options = new S3WorkerDockerOptions
        {
            Mode = "Plain",
            Hosts = [new S3WorkerDockerHost { Name = "local", Endpoint = "unix:///var/run/docker.sock" }],
            Images = new S3WorkerDockerImages { OwnS3 = "owns3:dev" },
            ContourNetwork = "contour-net",
        };
        Factory = new FakeDockerFactory(("local", Engine));
        Gateway = new DockerNodeGateway(Options, Factory, EnvComposer, new HttpClient(Health), _ => null);
        Placement = new PlacementResolver(Options, Gateway);
        Secrets = new DeferredSecretsProvider(Claims, "worker-a", "provision", Clock, Repository);
        Buckets = new DeferredBucketProvisioner(Claims, "worker-a", Clock);
        Mesh = new DeferredMeshGovernor(Claims, "worker-a", Clock);
    }

    public Stage4SettingsStore Store { get; }
    public SettingsRepository Repository { get; }
    public ClusterClaims Claims { get; }
    public FakeDockerEngine Engine { get; } = new();
    public FakeDockerFactory Factory { get; }
    public S3WorkerDockerOptions Options { get; }
    public BaseInstanceEnvComposer EnvComposer { get; } = new();
    public FakeHealthHandler Health { get; } = new();
    public DockerNodeGateway Gateway { get; }
    public PlacementResolver Placement { get; }
    public PortAlloc PortAlloc { get; }
    public DeferredSecretsProvider Secrets { get; }
    public DeferredBucketProvisioner Buckets { get; }
    public DeferredMeshGovernor Mesh { get; }
    public S3WorkerThresholds Thresholds { get; } = new(100, 90, 15, 60, 20);
    public MutableClock Clock { get; } = new(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
    public Func<string, string?> Getenv { get; set; } = _ => null;
    public Action? BeforeRun { get; set; }

    // Симуляция takeover другим воркером (свежий клэйм, TTL не истёк).
    public void StealClaim(string otherWorker = "worker-b")
    {
        var now = Clock.GetUtcNow().ToUnixTimeSeconds();
        var claimKey = ClusterClaims.ClaimKey("demo");
        Store.Values[claimKey] = $$"""{"instance":"{{otherWorker}}","since_unix":{{now + 1}}}""";
        Store.Versions[claimKey] = Store.Versions.GetValueOrDefault(claimKey, 1UL) + 1;
        Store.ModRevisions[claimKey] = ++Store.Revision;
    }

    public ProvisioningProcess Process
    {
        get
        {
            BeforeRun?.Invoke();
            return new ProvisioningProcess(
                Repository, Claims, Gateway, Placement, PortAlloc,
                Secrets, Buckets, Mesh, Thresholds, "worker-a",
                Getenv, Clock, _ => ValueTask.CompletedTask);
        }
    }
}

// Провайдер, отказывающийся на P2: проверка finally-восстановления waiting-nodes.
internal sealed class FailingSecretsProvider : IClusterSecretsProvider
{
    public ValueTask<Result<ClusterSecrets?>> EnsureAsync(string cluster, CancellationToken ct)
        => ValueTask.FromResult(Result<ClusterSecrets?>.Failed(new ApplicationException("secrets unavailable")));

    public ValueTask<Result<ClusterSecrets?>> TryReadAsync(string cluster, CancellationToken ct)
        => ValueTask.FromResult(Result<ClusterSecrets?>.Success(null));
}
