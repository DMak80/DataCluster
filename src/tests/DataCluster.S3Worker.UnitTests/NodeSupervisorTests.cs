using System.Net;
using System.Text;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.S3Worker.App;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class NodeSupervisorTests
{
    private const string Cluster = "demo";
    private const string ConfigKey = "/s3/clusters/demo/config";
    private const string WorkKey = "/s3worker/work/demo";
    private const string ClaimKey = "/s3worker/claims/demo";
    private const string PortAllocKey = "/s3worker/portalloc/demo";
    private const string SecretsKey = "/s3/clusters/demo/secrets";

    private static string PlainScalar(string value) => value;

    private static Stage5Rig CreateRig(
        int instances = 1,
        string? instanceState = "RUNNING",
        bool withSecrets = true,
        bool withPortAlloc = true,
        bool withContainers = true)
    {
        var rig = new Stage5Rig();
        rig.Store.Values[ConfigKey] = $$"""{"platform":"owns3","nodes":{{instances}},"created_unix":1000}""";
        rig.Store.Values[ClaimKey] = $$"""{"instance":"worker-a","since_unix":{{rig.NowUnix}}}""";
        rig.Store.Versions[ClaimKey] = 1;
        rig.Store.ModRevisions[ClaimKey] = 1;
        if (withSecrets)
            rig.Store.Values[SecretsKey] =
                """{"root_user":"root","root_password":"secret-value","access_keys":[]}""";
        if (withPortAlloc)
            rig.Store.Values[PortAllocKey] =
                """{"e1":{"dns":"s3w-demo-e1","s3":9000}}""";

        for (var i = 1; i <= instances; i++)
        {
            var instance = $"e{i}";
            var prefix = $"/s3/clusters/demo/nodes/{instance}/";
            rig.Store.Values[prefix + "placement"] = """{"docker_host":"local"}""";
            rig.Store.Values[prefix + "resources"] = """{"cpu":"2","mem":"4Gi","disk":"20Gi"}""";
            rig.Store.Values[prefix + "state"] = PlainScalar(instanceState!);
            rig.Store.Values[prefix + "placed_on"] = PlainScalar("local");
            var dns = DockerNodeGateway.DnsName(Cluster, instance);
            if (withPortAlloc && instances > 1)
                rig.Store.Values[PortAllocKey] = "{" + string.Join(",",
                    Enumerable.Range(1, instances).Select(n =>
                        $"\"e{n}\":{{\"dns\":\"s3w-demo-e{n}\",\"s3\":9000}}")) + "}";
            if (withContainers)
            {
                rig.Engine.Containers.Add(new DockerContainer(
                    "id-" + dns, [$"/{dns}"], "running", "owns3:dev",
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["s3worker"] = Cluster, ["s3worker.instance"] = instance,
                    }));
                rig.Engine.Volumes.Add(DockerNodeGateway.VolumeName(Cluster, instance));
                rig.Engine.VolumeLabels[DockerNodeGateway.VolumeName(Cluster, instance)] =
                    new Dictionary<string, string>(StringComparer.Ordinal) { ["s3worker"] = Cluster };
            }
        }
        return rig;
    }

    private static WorkJournalRecord Journal(Stage5Rig rig)
    {
        rig.Store.Values.TryGetValue(WorkKey, out var raw);
        raw.Should().NotBeNull("журнал надзора должен быть записан");
        return DomainValidation.TryParseWorkJournal(raw!).Throw().Value;
    }

    [Fact]
    public async Task Supervise_OneRecreatePerTick()
    {
        var rig = CreateRig(instances: 2);
        rig.Engine.Containers.Clear();
        rig.Secrets = new FixedSecretsProvider();
        rig.Store.OnWrite = (key, value) =>
        {
            if (key == "/s3/clusters/demo/nodes/e1/state" && value == PlainScalar("PROVISIONING"))
                rig.Engine.CreateContainerCalls.Should().Be(0, "state пишется до docker-мутации");
        };

        var result = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.RemoveContainerCalls.Should().Be(1);
        rig.Engine.CreateContainerCalls.Should().Be(1);
        rig.Engine.LastCreatedName.Should().Be("s3w-demo-e1");
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("PROVISIONING"));
        rig.Store.Values["/s3/clusters/demo/nodes/e2/state"].Should().Be(PlainScalar("RUNNING"));
        Journal(rig).Op.Should().Be("supervise");
        Journal(rig).Phase.Should().Be("recreated-e1");
        rig.Supervisor.PhaseCounts["recreated"].Should().Be(1);
    }

    [Fact]
    public async Task Supervise_MissingContainerReusesVolumeAndHost()
    {
        var rig = CreateRig();
        rig.Engine.Containers.Clear();
        rig.Secrets = new FixedSecretsProvider();

        var result = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.CreateContainerCalls.Should().Be(1);
        rig.Engine.RemoveVolumeCalls.Should().Be(0);
        rig.Engine.Volumes.Should().Contain("s3w-demo-e1-data");
        rig.Engine.LastSpec!.Hostname.Should().Be("s3w-demo-e1");
        rig.Engine.LastSpec.VolumeName.Should().Be("s3w-demo-e1-data");
        rig.Engine.LastSpec.Network.Should().Be("contour-net");
        rig.Engine.LastSpec.NetworkAliases.Should().ContainSingle().Which.Should().Be("s3w-demo-e1");
        rig.Engine.LastSpec.Env.Should().ContainKey("OWNS3_DATA_DIR").WhoseValue.Should().Be("/data");
        rig.Engine.LastSpec.Env.Should().ContainKey("OWNS3_REPLICATION_ADVERTISED_ENDPOINT")
            .WhoseValue.Should().Be("http://s3w-demo-e1:9000");
        rig.Store.Values["/s3/clusters/demo/nodes/e1/placed_on"].Should().Be(PlainScalar("local"));
    }

    [Fact]
    public async Task Supervise_ResourceDivergenceRecreates()
    {
        var rig = CreateRig();
        rig.Secrets = new FixedSecretsProvider();
        rig.EngineHook.InspectResources = _ => Task.FromResult(
            Result<NodeLimits?>.Success(new NodeLimits(1_000_000_000L, 4L * 1024 * 1024 * 1024)));

        var result = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.EngineHook.InspectResourcesCalls.Should().Be(1);
        rig.Engine.RemoveContainerCalls.Should().Be(1);
        rig.Engine.CreateContainerCalls.Should().Be(1);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("PROVISIONING"));
        Journal(rig).Phase.Should().Be("recreated-e1");

        // При исчерпанном бюджете тика расхождение откладывается warning-ом без пересоздания.
        var deferred = CreateRig();
        deferred.RecreateBudgetAvailable = false;
        deferred.Secrets = new FixedSecretsProvider();
        deferred.EngineHook.InspectResources = _ => Task.FromResult(
            Result<NodeLimits?>.Success(new NodeLimits(1_000_000_000L, 4L * 1024 * 1024 * 1024)));
        var deferredResult = await deferred.Supervisor.RunAsync(Cluster, CancellationToken.None);
        deferredResult.IsSuccess.Should().BeTrue(deferredResult.Error?.Message);
        deferred.Engine.CreateContainerCalls.Should().Be(0);
        Journal(deferred).Phase.Should().Be("recreate-deferred");
        deferred.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("RUNNING"));
    }

    [Fact]
    public async Task Supervise_SilenceMarksUnreachableNoDestructive()
    {
        var rig = CreateRig();
        rig.Health.HealthOk = false;

        var first = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("RUNNING"));
        rig.Engine.RemoveContainerCalls.Should().Be(0);
        rig.Engine.CreateContainerCalls.Should().Be(0);
        Journal(rig).Phase.Should().Be("silence-track");
        Journal(rig).UpdatedUnix.Should().Be(rig.NowUnix);

        // Граница строго «дольше NodeDeadSec»: ровно 90 с ещё не UNREACHABLE.
        rig.Clock.Advance(TimeSpan.FromSeconds(90));
        rig.RenewClaim();
        var boundary = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);
        boundary.IsSuccess.Should().BeTrue(boundary.Error?.Message);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("RUNNING"));
        Journal(rig).Phase.Should().Be("silence-track");
        Journal(rig).UpdatedUnix.Should().Be(rig.NowUnix - 90);

        rig.Clock.Advance(TimeSpan.FromSeconds(1));
        rig.RenewClaim();
        var dead = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);
        dead.IsSuccess.Should().BeTrue(dead.Error?.Message);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("UNREACHABLE"));
        Journal(rig).Phase.Should().Be("unreachable-e1");
        Journal(rig).UpdatedUnix.Should().Be(rig.NowUnix - 91);
        rig.Engine.RemoveContainerCalls.Should().Be(0);
        rig.Engine.CreateContainerCalls.Should().Be(0);

        rig.Health.HealthOk = true;
        rig.RenewClaim();
        var recovered = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);
        recovered.IsSuccess.Should().BeTrue(recovered.Error?.Message);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("RUNNING"));
        Journal(rig).Phase.Should().Be("running-e1");

        // Стационарный трек first_seen не сбрасывается warning-ом другого инстанса:
        // e1 молчит >90 с, e2 здоров, но /admin/storage отдаёт 500 каждый тик.
        var mixed = CreateRig(instances: 2);
        mixed.Health.UsageStatus = HttpStatusCode.InternalServerError;
        mixed.Health.StatusForUri = uri =>
            uri.Contains("s3w-demo-e1", StringComparison.Ordinal)
                ? HttpStatusCode.ServiceUnavailable
                : HttpStatusCode.OK;
        var mixedFirst = await mixed.Supervisor.RunAsync(Cluster, CancellationToken.None);
        mixedFirst.IsSuccess.Should().BeTrue(mixedFirst.Error?.Message);
        Journal(mixed).Phase.Should().Be("usage-unavailable");
        Journal(mixed).LastError.Should().Contain("\"track\"").And.Contain("\"e1\"");
        var firstSeen = Journal(mixed).UpdatedUnix;

        mixed.Clock.Advance(TimeSpan.FromSeconds(91));
        mixed.RenewClaim();
        var mixedDead = await mixed.Supervisor.RunAsync(Cluster, CancellationToken.None);
        mixedDead.IsSuccess.Should().BeTrue(mixedDead.Error?.Message);
        mixed.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("UNREACHABLE"));
        Journal(mixed).UpdatedUnix.Should().Be(firstSeen, "first_seen сохраняется при warning-фазах тика");
        mixed.Engine.RemoveContainerCalls.Should().Be(0);
        mixed.Engine.CreateContainerCalls.Should().Be(0);
    }

    [Fact]
    public async Task Supervise_BlindInspectNoRecreates()
    {
        var rig = CreateRig();
        rig.Engine.Containers.Clear();
        rig.Secrets = new FixedSecretsProvider();
        rig.EngineHook.ListContainers = _ => Task.FromResult(
            Result<IReadOnlyList<DockerContainer>>.Failed(new ApplicationException("docker host silent")));

        var result = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeFalse("слепая инспекция — ошибка тика");
        rig.Engine.CreateContainerCalls.Should().Be(0);
        rig.Engine.RemoveContainerCalls.Should().Be(0);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("RUNNING"));
        Journal(rig).Phase.Should().Be("blind-inspect");
        Journal(rig).LastError.Should().Contain("docker host silent");
        rig.Supervisor.PhaseCounts["blind"].Should().Be(1);
    }

    [Fact]
    public async Task Supervise_MissingSecretsDeferredDiagnostic()
    {
        var rig = CreateRig(withSecrets: false);
        rig.Engine.Containers.Clear();

        var result = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.CreateContainerCalls.Should().Be(0);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("RUNNING"));
        Journal(rig).Phase.Should().Be("secrets-deferred");
        Journal(rig).LastError.Should().NotContain("secret-value");
        rig.Supervisor.PhaseCounts["secrets-deferred"].Should().Be(1);

        // Битый secrets-ключ — та же диагностика без тихой перегенерации и без значений.
        var broken = CreateRig();
        broken.Engine.Containers.Clear();
        broken.Store.Values[SecretsKey] = "{broken-json";
        var brokenResult = await broken.Supervisor.RunAsync(Cluster, CancellationToken.None);
        brokenResult.IsSuccess.Should().BeTrue(brokenResult.Error?.Message);
        broken.Engine.CreateContainerCalls.Should().Be(0);
        Journal(broken).Phase.Should().Be("secrets-deferred");
    }

    [Fact]
    public async Task Supervise_UsageGateHealthIntervalSec()
    {
        var rig = CreateRig();
        rig.Store.Values["/s3/clusters/demo/nodes/e1/usage"] =
            $$"""{"used_bytes":10,"total_bytes":100,"updated_unix":{{rig.NowUnix - 5}}}""";
        rig.Health.UsageJson = """{"used_bytes":50,"total_bytes":200}""";

        var gated = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);
        gated.IsSuccess.Should().BeTrue(gated.Error?.Message);
        rig.Health.Uris.Should().NotContain(u => u.Contains("/admin/storage", StringComparison.Ordinal));

        rig.Clock.Advance(TimeSpan.FromSeconds(11));
        rig.RenewClaim();
        var collected = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);
        collected.IsSuccess.Should().BeTrue(collected.Error?.Message);
        rig.Health.Uris.Should().Contain(u => u.Contains("/admin/storage", StringComparison.Ordinal));
        var usage = DomainValidation.TryParseUsage(rig.Store.Values["/s3/clusters/demo/nodes/e1/usage"]!)
            .Throw().Value;
        usage.UsedBytes.Should().Be(50);
        usage.TotalBytes.Should().Be(200);
        usage.UpdatedUnix.Should().Be(rig.NowUnix);

        // Ошибка грани — warning, тик не фейлит.
        rig.Health.UsageStatus = HttpStatusCode.InternalServerError;
        rig.Clock.Advance(TimeSpan.FromSeconds(16));
        rig.RenewClaim();
        var failed = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);
        failed.IsSuccess.Should().BeTrue(failed.Error?.Message);
        Journal(rig).Phase.Should().Be("usage-unavailable");
        rig.Supervisor.PhaseCounts["usage-warning"].Should().Be(1);
    }

    [Fact]
    public async Task Supervise_ProvisioningToRunningByHealth()
    {
        var rig = CreateRig(instanceState: "PROVISIONING");
        rig.EngineHook.InspectResources = _ => Task.FromResult(
            Result<NodeLimits?>.Success(new NodeLimits(1_000_000_000L, 4L * 1024 * 1024 * 1024)));
        rig.Secrets = new FixedSecretsProvider();

        var result = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("RUNNING"));
        rig.Engine.RemoveContainerCalls.Should().Be(0);
        rig.Engine.CreateContainerCalls.Should().Be(0);
        Journal(rig).Phase.Should().Be("running-e1");

        // Чужой PROVISIONING с отсутствующим контейнером не пересоздаётся надзором.
        var absent = CreateRig(instanceState: "PROVISIONING");
        absent.Engine.Containers.Clear();
        absent.Secrets = new FixedSecretsProvider();
        var absentResult = await absent.Supervisor.RunAsync(Cluster, CancellationToken.None);
        absentResult.IsSuccess.Should().BeTrue(absentResult.Error?.Message);
        absent.Engine.CreateContainerCalls.Should().Be(0);
        absent.Store.Values["/s3/clusters/demo/nodes/e1/state"].Should().Be(PlainScalar("RUNNING"));
    }

    [Fact]
    public async Task Supervise_AddressRecoveryLadder()
    {
        // Шаг 1 лестницы: отсутствующий portalloc закрепляется до health-пробы.
        var rig = CreateRig(withPortAlloc: false);
        var result = await rig.Supervisor.RunAsync(Cluster, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Store.Values[PortAllocKey].Should().Be("""{"e1":{"dns":"s3w-demo-e1","s3":9000}}""");
        Journal(rig).Phase.Should().Be("address-recovered-portalloc");

        // Шаг 2: конфликтующий portalloc восстанавливается из inspect под глобальным
        // клэймом, с сохранением закреплений остальных инстансов (put-if-absent).
        var inspected = CreateRig(instances: 2);
        inspected.Store.Values[PortAllocKey] =
            """{"e1":{"dns":"wrong-name","s3":9000},"e2":{"dns":"s3w-demo-e2","s3":9000}}""";
        inspected.EngineHook.Inspect = name => Task.FromResult(Result<DockerContainerInspect>.Success(
            name == "s3w-demo-e1"
                ? new DockerContainerInspect("id-1", "s3w-demo-e1", ["s3w-demo-e1"], [], [],
                    Networks: ["contour-net"])
                : new DockerContainerInspect("id-2", name, [name], [], [],
                    Networks: ["contour-net"])));
        var recovered = await inspected.Supervisor.RunAsync(Cluster, CancellationToken.None);
        recovered.IsSuccess.Should().BeTrue(recovered.Error?.Message);
        inspected.Store.Values[PortAllocKey].Should().Be(
            """{"e1":{"dns":"s3w-demo-e1","s3":9000},"e2":{"dns":"s3w-demo-e2","s3":9000}}""");
        inspected.Store.Values.Should().NotContainKey("/s3worker/locks/portalloc",
            "глобальная блокировка отпускается в finally");
        inspected.Store.DeletePrefixes.Should().Contain(prefixes =>
            prefixes.Contains("/s3worker/locks/portalloc"));
        Journal(inspected).Phase.Should().Be("address-recovered-inspect");
        inspected.Supervisor.PhaseCounts["address-recovery"].Should().Be(1);

        // Восстановить нечего: ошибка тика без деструктивных действий.
        var impossible = CreateRig();
        impossible.Store.Values[PortAllocKey] = """{"e1":{"dns":"wrong-name","s3":9000}}""";
        impossible.Engine.Containers.Clear();
        var failed = await impossible.Supervisor.RunAsync(Cluster, CancellationToken.None);
        failed.IsSuccess.Should().BeFalse();
        impossible.Engine.CreateContainerCalls.Should().Be(0);
        Journal(impossible).Phase.Should().Be("address-recovery-failed");
    }

    [Fact]
    public async Task Reconcile_BranchClassificationByConfigState()
    {
        var store = new Stage4SettingsStore();
        var now = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        store.Values["/s3/clusters/init/config"] =
            """{"platform":"owns3","nodes":0,"created_unix":1000,"state":"NOT_INITIALIZED"}""";
        store.Values["/s3/clusters/rm/config"] =
            """{"platform":"owns3","nodes":0,"created_unix":1000,"state":"TO_REMOVE"}""";
        store.Values["/s3/clusters/active/config"] =
            """{"platform":"owns3","nodes":0,"created_unix":1000}""";
        store.Values["/s3/clusters/future/config"] =
            """{"platform":"owns3","nodes":0,"created_unix":1000,"state":"FUTURE_STATE"}""";
        store.Values["/s3/clusters/broken/config"] = "{not-json";

        var repository = new SettingsRepository(new HttpClient(store), "https://etcd-seed:8080");
        var claims = new ClusterClaims(repository);
        var metrics = new WorkerMetrics();
        var health = new HealthState(new MutableClock(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero)));
        var branches = new List<string>();
        ClusterDomainState? observed = null;
        var actions = new ReconcileLoopActions(
            (cluster, _) =>
            {
                branches.Add("provision:" + cluster);
                return ValueTask.FromResult(Result.Success());
            },
            (cluster, _) =>
            {
                branches.Add("deprovision:" + cluster);
                return ValueTask.FromResult(Result.Success());
            },
            (cluster, domain, _) =>
            {
                branches.Add("supervise:" + cluster);
                observed = domain;
                return ValueTask.FromResult(Result.Success());
            });
        var loop = new ReconcileLoop(repository, claims, "worker-a", TimeProvider.System,
            NullLogger<ReconcileLoop>.Instance, actions, metrics, health);

        var result = await loop.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        branches.Should().BeEquivalentTo([
            "supervise:active", "provision:init", "supervise:future", "deprovision:rm",
        ]);
        observed.Should().NotBeNull();
        observed!.Cluster.Should().BeOneOf("active", "future");
        store.Reads.Should().Contain("/s3/clusters/").And.Contain("/s3worker/");
        metrics.Render().Should().Contain("s3worker_reconcile_branches_total");
        metrics.Render().Should().Contain("s3worker_reconcile_claims_total");
        health.Snapshot().Sections.Should().ContainKeys("docker-hosts", "claims");

        // N2: отказ живой сверки клэйма (канал 3) прерывает Active-ветку
        // до мутаций и честно отражается в секции claims как Degraded.
        var failingStore = new Stage4SettingsStore();
        failingStore.Values["/s3/clusters/active/config"] =
            """{"platform":"owns3","nodes":0,"created_unix":1000}""";
        failingStore.BeforeRead = (n, prefix) =>
        {
            if (n >= 5 && prefix == "/s3worker/claims/active")
                failingStore.Unavailable = true;
        };
        var failingRepository = new SettingsRepository(new HttpClient(failingStore), "https://etcd-seed:8080");
        var failingBranches = new List<string>();
        var failingMetrics = new WorkerMetrics();
        var failingHealth = new HealthState(new MutableClock(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero)));
        var failingActions = new ReconcileLoopActions(
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _) => ValueTask.FromResult(Result.Success()),
            (cluster, _, _) =>
            {
                failingBranches.Add("supervise:" + cluster);
                return ValueTask.FromResult(Result.Success());
            });
        var failingLoop = new ReconcileLoop(failingRepository, new ClusterClaims(failingRepository),
            "worker-a", TimeProvider.System, NullLogger<ReconcileLoop>.Instance,
            failingActions, failingMetrics, failingHealth);
        var failingResult = await failingLoop.TickAsync(CancellationToken.None);
        failingResult.IsSuccess.Should().BeTrue(failingResult.Error?.Message);
        failingBranches.Should().BeEmpty("VerifyAsync не подтвердил владение клэймом");
        failingHealth.Snapshot().Sections["claims"].Status.Should().Be("Degraded");
        failingMetrics.Render().Should().Contain("s3worker_reconcile_claims_total{result=\"error\"} 1");
    }
}

internal sealed class FixedSecretsProvider : IClusterSecretsProvider
{
    public ValueTask<Result<ClusterSecrets?>> EnsureAsync(string cluster, CancellationToken ct)
        => ValueTask.FromResult(Result<ClusterSecrets?>.Success(
            new ClusterSecrets("root", "fixed-password", [])));

    public ValueTask<Result<ClusterSecrets?>> TryReadAsync(string cluster, CancellationToken ct)
        => EnsureAsync(cluster, ct);
}

internal sealed class SuperviseHealthHandler : HttpMessageHandler
{
    public bool HealthOk { get; set; } = true;
    public HttpStatusCode UsageStatus { get; set; } = HttpStatusCode.OK;
    public Func<string, HttpStatusCode>? StatusForUri { get; set; }
    public string UsageJson { get; set; } = """{"used_bytes":10,"total_bytes":100}""";
    public List<string> Uris { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!.ToString();
        Uris.Add(uri);
        var isUsage = uri.Contains("/admin/storage", StringComparison.Ordinal);
        var status = isUsage
            ? UsageStatus
            : StatusForUri is not null
                ? StatusForUri(uri)
                : HealthOk ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
        var body = isUsage ? UsageJson : "{}";
        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
    }
}

// Обёртка над фейком Task 3: точечные отказы docker-хоста и расхождение лимитов
// без правки общего фейка FakeDockerEngine.
internal sealed class SuperviseDockerEngine(FakeDockerEngine inner) : IDockerEngine, IDockerVolumeInspector
{
    public Func<string, Task<Result<IReadOnlyList<DockerContainer>>>>? ListContainers { get; set; }
    public Func<string, Task<Result<NodeLimits?>>>? InspectResources { get; set; }
    public Func<string, Task<Result<DockerContainerInspect>>>? Inspect { get; set; }
    public int InspectResourcesCalls { get; private set; }

    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
        => ListContainers is not null
            ? ListContainers(namePrefix)
            : inner.ListContainersAsync(namePrefix, all, ct);

    public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct)
    {
        InspectResourcesCalls++;
        return InspectResources is not null
            ? InspectResources(name)
            : inner.InspectContainerResourcesAsync(name, ct);
    }

    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
        => Inspect is not null ? Inspect(id) : inner.InspectContainerAsync(id, ct);

    public ValueTask DisposeAsync() => inner.DisposeAsync();
    public Task<Result> PingAsync(CancellationToken ct) => inner.PingAsync(ct);
    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => inner.GetVersionAsync(ct);
    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct)
        => inner.GetContainerLogsAsync(idOrName, tail, ct);
    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        => inner.CreateContainerAsync(spec, name, ct);
    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
        => inner.StartContainerAsync(idOrName, ct);
    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        => inner.StopContainerAsync(idOrName, timeoutSec, ct);
    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct)
        => inner.KillContainerAsync(idOrName, ct);
    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
        => inner.RemoveContainerAsync(idOrName, force, ct);
    public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct)
        => inner.ExecAsync(containerId, cmd, ct);
    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => inner.EnsureNetworkAsync(name, ct);
    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => inner.DeleteNetworkAsync(name, ct);
    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct)
        => inner.NetworkConnectAsync(network, container, ct);
    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct)
        => inner.RemoveVolumeAsync(name, ct);
    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
        => inner.VolumeExistsAsync(name, ct);
    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct)
        => inner.ImageExistsAsync(image, ct);
    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
        => inner.EnsureVolumeAsync(name, ct);
    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
        => inner.EnsureVolumeAsync(name, labelKey, label, ct);
    public Task<Result> EnsureVolumeAsync(string name, IReadOnlyDictionary<string, string> labels, CancellationToken ct)
        => inner.EnsureVolumeAsync(name, labels, ct);
    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
        => inner.ListVolumesAsync(namePrefix, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(string name, CancellationToken ct)
        => inner.GetVolumeLabelsAsync(name, ct);
    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
        => inner.DeleteVolumeAsync(name, ct);
    public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
        => inner.ListNodesAsync(ct);
    public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct)
        => inner.CreateServiceAsync(spec, ct);
    public Task<Result> RemoveServiceAsync(string name, CancellationToken ct)
        => inner.RemoveServiceAsync(name, ct);
    public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct)
        => inner.ListServicesAsync(namePrefix, ct);
    public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct)
        => inner.ListServiceRecordsAsync(namePrefix, ct);
    public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct)
        => inner.ListTasksAsync(serviceName, ct);
    public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct)
        => inner.BusyPortsAsync(ct);
    public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct)
        => inner.InspectServiceResourcesAsync(name, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct)
        => inner.InspectContainerEnvAsync(idOrName, ct);
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct)
        => inner.InspectServiceEnvAsync(name, ct);
    public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct)
        => inner.InspectContainerCmdAsync(idOrName, ct);
    public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct)
        => inner.InspectServiceCmdAsync(name, ct);
    public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct)
        => inner.InspectNodeEndpointAsync(name, containerPort, ct);
}

internal sealed class Stage5Rig
{
    public Stage5Rig()
    {
        Repository = new SettingsRepository(new HttpClient(Store), "https://etcd-seed:8080");
        Claims = new ClusterClaims(Repository);
        PortAlloc = new PortAlloc(Repository, "worker-a", Claims);
        Options = new S3WorkerDockerOptions
        {
            Mode = "Plain",
            Hosts = [new S3WorkerDockerHost { Name = "local", Endpoint = "unix:///var/run/docker.sock" }],
            Images = new S3WorkerDockerImages { OwnS3 = "owns3:dev" },
            ContourNetwork = "contour-net",
        };
        EngineHook = new SuperviseDockerEngine(Engine);
        Factory = new SingleEngineFactory(EngineHook);
        Gateway = new DockerNodeGateway(Options, Factory, new BaseInstanceEnvComposer(),
            new HttpClient(Health), _ => null);
    }

    private NodeSupervisor? _supervisor;

    public Stage4SettingsStore Store { get; } = new();
    public SettingsRepository Repository { get; }
    public ClusterClaims Claims { get; }
    public PortAlloc PortAlloc { get; }
    public S3WorkerDockerOptions Options { get; }
    public FakeDockerEngine Engine { get; } = new();
    public SuperviseDockerEngine EngineHook { get; }
    public SingleEngineFactory Factory { get; }
    public SuperviseHealthHandler Health { get; } = new();
    public DockerNodeGateway Gateway { get; }
    public IClusterSecretsProvider Secrets { get; set; } = new DeferredSecretsProvider();
    public S3WorkerThresholds Thresholds { get; } = new(100, 90, 15, 60, 20);
    public MutableClock Clock { get; } = new(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
    public long NowUnix => Clock.GetUtcNow().ToUnixTimeSeconds();

    // Имитация продления клэйма координационным тиком перед каждым тиком надзора.
    public void RenewClaim()
    {
        var key = ClusterClaims.ClaimKey("demo");
        Store.Values[key] = $$"""{"instance":"worker-a","since_unix":{{NowUnix}}}""";
        Store.Versions[key] = Store.Versions.GetValueOrDefault(key, 0UL) + 1;
        Store.ModRevisions[key] = ++Store.Revision;
    }
    public WorkerMetrics Metrics { get; } = new();
    public bool RecreateBudgetAvailable { get; set; } = true;

    public NodeSupervisor Supervisor => _supervisor ??= new NodeSupervisor(
        Repository, Claims, Gateway, PortAlloc, Secrets, Thresholds, "worker-a", Clock,
        new HttpClient(Health), () => RecreateBudgetAvailable);
}

internal sealed class SingleEngineFactory(IDockerEngine engine) : DockerEngineFactory
{
    public override IDockerEngine Create(string endpoint, string? hostAlias = null) => engine;
}
