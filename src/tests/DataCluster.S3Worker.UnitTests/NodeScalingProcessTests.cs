using System.Net;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// D0–D7 и E0–E6: добавление и вывод инстанса
// (arch/s3worker/processes/d-add-node.md, processes/e-remove-node.md).
// Домен и клэймы идут через реальный SettingsRepository и канал 3;
// docker-движок, health-проба, env и бакеты подменяются тестовыми границами.
public sealed class NodeScalingProcessTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string Cluster = "demo";
    private const string Worker = "worker-a";
    private const string ConfigKey = "/s3/clusters/demo/config";
    private const string SecretsKey = "/s3/clusters/demo/secrets";
    private const string EndpointsKey = "/s3/clusters/demo/endpoints";
    private const string DenylistKey = "/s3/clusters/demo/denylist";
    private const string ClaimKey = "/s3worker/claims/demo";
    private const string WorkKey = "/s3worker/work/demo";
    private const string PortAllocKey = "/s3worker/portalloc/demo";
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static string JsonString(string value) => $"\"{value}\"";

    private static string ConfigJson(int nodes, bool etcdBackup = false)
        => $$"""{"platform":"owns3","nodes":{{nodes}},"created_unix":1000{{(etcdBackup ? ",\"etcd_backup\":true" : "")}}}""";

    private static string SecretsJson()
        => """{"root_user":"s3w-demo-root","root_password":"root-secret-value","access_keys":[{"name":"backups","access_key":"ak-backups","secret_key":"sk-backups","policy":"read-write"},{"name":"panel","access_key":"ak-panel","secret_key":"sk-panel","policy":"read-only"}]}""";

    private static ScalingRig CreateRig(int running = 1, int requests = 0, bool etcdBackup = false)
    {
        var rig = new ScalingRig();
        rig.Store.Values[ClaimKey] = $$"""{"instance":"{{Worker}}","since_unix":{{Now.ToUnixTimeSeconds()}}}""";
        rig.Store.Values[ConfigKey] = ConfigJson(running, etcdBackup);
        rig.Store.Values[SecretsKey] = SecretsJson();

        var portalloc = new Dictionary<string, object>(StringComparer.Ordinal);
        for (var i = 1; i <= running; i++)
            AddNode(rig, $"e{i}", "RUNNING", portalloc);
        for (var i = 1; i <= requests; i++)
            AddNode(rig, $"n{i}", "NOT_INITIALIZED", portalloc);
        rig.Store.Values[PortAllocKey] = JsonSerializer.Serialize(portalloc);
        if (running > 0)
        {
            rig.Store.Values[EndpointsKey] = JsonSerializer.Serialize(string.Join(",",
                Enumerable.Range(1, running).Select(i => $"s3w-demo-e{i}:{DockerNodeGateway.S3Port}")));
        }
        return rig;
    }

    private static void AddNode(
        ScalingRig rig, string instance, string state, Dictionary<string, object> portalloc)
    {
        rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/placement"] = """{"docker_host":"local"}""";
        rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/resources"] =
            """{"cpu":"2","mem":"4Gi","disk":"20Gi"}""";
        rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/state"] = JsonString(state);
        if (state is "RUNNING" or "PROVISIONING")
            portalloc[instance] = new { dns = $"s3w-demo-{instance}", s3 = DockerNodeGateway.S3Port };
        if (state == "RUNNING")
            rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/placed_on"] = JsonString("local");
    }

    private static WorkJournalRecord Journal(ScalingRig rig)
    {
        rig.Store.Values.Should().ContainKey(WorkKey, "фаза журнала должна быть записана");
        return DomainValidation.TryParseWorkJournal(rig.Store.Values[WorkKey]!).Throw().Value;
    }

    private static string State(ScalingRig rig, string instance)
        => DomainValidation.TryParseString(
            rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/state"]!).Throw().Value;

    private static string Endpoints(ScalingRig rig)
        => DomainValidation.TryParseString(rig.Store.Values[EndpointsKey]!).Throw().Value;

    [Fact]
    public async Task D1_OneInstancePerTick()
    {
        var rig = CreateRig(running: 1, requests: 2);

        var first = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        State(rig, "n1").Should().Be("RUNNING");
        State(rig, "n2").Should().Be("NOT_INITIALIZED");
        rig.Engine.CreateContainerCalls.Should().Be(1);
        Journal(rig).Op.Should().Be("add-node");
        Journal(rig).Phase.Should().Be("done");
        Endpoints(rig).Should().Be("s3w-demo-e1:9000,s3w-demo-n1:9000");
        rig.Store.Values[ConfigKey].Should().Be(ConfigJson(2));

        var second = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        State(rig, "n2").Should().Be("RUNNING");
        rig.Engine.CreateContainerCalls.Should().Be(2);
        Endpoints(rig).Should().Be("s3w-demo-e1:9000,s3w-demo-n1:9000,s3w-demo-n2:9000");
        rig.Store.Values[ConfigKey].Should().Be(ConfigJson(3));
    }

    [Fact]
    public async Task D1_GuardMaxNineIncludingRequests()
    {
        var overflow = CreateRig(running: 8, requests: 2);

        var rejected = await overflow.Add.RunAsync(Cluster, CancellationToken.None);

        rejected.IsSuccess.Should().BeFalse("10 инстансов включая заявки превышают предел 1..9");
        Journal(overflow).Op.Should().Be("add-node");
        Journal(overflow).Phase.Should().Be("guard-limit");
        State(overflow, "n1").Should().Be("NOT_INITIALIZED");
        State(overflow, "n2").Should().Be("NOT_INITIALIZED");
        overflow.Engine.CreateContainerCalls.Should().Be(0);

        var boundary = CreateRig(running: 8, requests: 1);

        var accepted = await boundary.Add.RunAsync(Cluster, CancellationToken.None);

        accepted.IsSuccess.Should().BeTrue(accepted.Error?.Message);
        Journal(boundary).Phase.Should().Be("done");
        State(boundary, "n1").Should().Be("RUNNING");
        boundary.Engine.CreateContainerCalls.Should().Be(1);
    }

    [Fact]
    public async Task D2_InvalidSecretsKeepsRequestAlive()
    {
        var rig = CreateRig(running: 1, requests: 1);
        rig.Store.Values[SecretsKey] = """{"root_user":"s3w-demo-root","root_password":""}""";

        var result = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeFalse("неканоничные secrets не дают поднимать инстанс");
        Journal(rig).Phase.Should().Be("invalid-secrets");
        Journal(rig).LastError.Should().NotContain("root-secret");
        State(rig, "n1").Should().Be("NOT_INITIALIZED");
        rig.Engine.CreateContainerCalls.Should().Be(0);
        rig.Store.Values.Should().ContainKey(ClaimKey, "клэйм жив для ретрая тиком");
    }

    [Fact]
    public async Task D3_PortAllocLockAndPkiIssuedBeforeDocker()
    {
        var blocked = CreateRig(running: 1, requests: 1);
        var now = blocked.Clock.GetUtcNow().ToUnixTimeSeconds();
        blocked.Store.Values["/s3worker/locks/portalloc"] =
            $$"""{"instance":"worker-b","since_unix":{{now + 1}}}""";

        var waiting = await blocked.Add.RunAsync(Cluster, CancellationToken.None);

        waiting.IsSuccess.Should().BeTrue(waiting.Error?.Message);
        Journal(blocked).Phase.Should().Be("waiting-portalloc-lock");
        blocked.Engine.CreateContainerCalls.Should().Be(0);
        State(blocked, "n1").Should().Be("NOT_INITIALIZED");
        blocked.Store.Values[PortAllocKey].Should().NotContain("\"n1\"");
        blocked.Store.Values["/s3worker/locks/portalloc"].Should().Contain("worker-b");

        var rig = CreateRig(running: 1, requests: 1);
        rig.Store.OnWrite = (key, value) =>
        {
            if (key != "/s3/clusters/demo/nodes/n1/state"
                || !string.Equals(value, JsonString("PROVISIONING"), StringComparison.Ordinal))
                return;
            rig.Engine.CreateContainerCalls.Should().Be(0, "state пишется до docker-мутации");
            rig.Store.Values.Should().ContainKey("/s3/clusters/demo/nodes/n1/pki",
                "PKI выпускается до docker-мутации");
            rig.Store.Values[PortAllocKey].Should().Contain("\"n1\"");
        };

        var result = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        Journal(rig).Phase.Should().Be("done");
        rig.Engine.CreateContainerCalls.Should().Be(1);
        rig.Store.Values.Should().ContainKey("/s3/clusters/demo/nodes/n1/pki");
        rig.Store.Values["/s3/clusters/demo/nodes/n1/placed_on"].Should().Be(JsonString("local"));
        rig.Store.Values[PortAllocKey].Should().Be(
            """{"e1":{"dns":"s3w-demo-e1","s3":9000},"n1":{"dns":"s3w-demo-n1","s3":9000}}""");

        // Нераспознанный/отсутствующий placement отклоняется до portalloc, PKI и docker.
        var badPlacement = CreateRig(running: 1, requests: 1);
        badPlacement.Store.Values["/s3/clusters/demo/nodes/n1/placement"] = """{}""";
        var bad = await badPlacement.Add.RunAsync(Cluster, CancellationToken.None);
        bad.IsSuccess.Should().BeFalse();
        Journal(badPlacement).Phase.Should().Be("rejected");
        Journal(badPlacement).LastError.Should().Contain("placement");
        badPlacement.Engine.CreateContainerCalls.Should().Be(0);
        badPlacement.Store.Values[PortAllocKey].Should().NotContain("\"n1\"");
        badPlacement.Store.Values.Should().NotContainKey("/s3/clusters/demo/nodes/n1/pki");

        badPlacement.Store.Values.Remove("/s3/clusters/demo/nodes/n1/placement");
        var missing = await badPlacement.Add.RunAsync(Cluster, CancellationToken.None);
        missing.IsSuccess.Should().BeFalse();
        Journal(badPlacement).Phase.Should().Be("rejected");
        badPlacement.Engine.CreateContainerCalls.Should().Be(0);
    }

    [Fact]
    public async Task D4_ContainerCreatedWithCurrentEnvAndVolume()
    {
        var rig = CreateRig(running: 1, requests: 1);

        var result = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.EnsureVolumeCalls.Should().Be(1);
        rig.Engine.LastVolume?.Name.Should().Be("s3w-demo-n1-data");
        rig.Engine.LastVolume?.LabelKey.Should().Be(DockerNodeGateway.ClusterLabel);
        rig.Engine.LastVolume?.Label.Should().Be(Cluster);
        rig.Engine.CreateContainerCalls.Should().Be(1);
        rig.Engine.LastCreatedName.Should().Be("s3w-demo-n1");
        var spec = rig.Engine.LastSpec!;
        spec.Image.Should().Be("owns3:dev");
        spec.VolumeName.Should().Be("s3w-demo-n1-data");
        spec.VolumeDest.Should().Be("/data");
        spec.Network.Should().Be("contour-net");
        spec.Env!["OWNS3_DATA_DIR"].Should().Be("/data");
        spec.Env["OWNS3_REPLICATION_ADVERTISED_ENDPOINT"]
            .Should().Be("http://s3w-demo-n1:9000");
        rig.EnvComposer.Calls.Should().Contain(("demo", "n1", "s3w-demo-n1"));
    }

    [Fact]
    public async Task D5_HealthProbeSetsRunning()
    {
        var rig = CreateRig(running: 1, requests: 1);
        rig.Health.Status = HttpStatusCode.ServiceUnavailable;

        var waiting = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        waiting.IsSuccess.Should().BeTrue(waiting.Error?.Message);
        Journal(rig).Phase.Should().Be("waiting-node");
        State(rig, "n1").Should().Be("PROVISIONING");
        rig.Health.Uris.Should().Contain("http://s3w-demo-n1:9000/healthz");
        rig.Engine.CreateContainerCalls.Should().Be(1);
        Endpoints(rig).Should().Be("s3w-demo-e1:9000");

        rig.Health.Status = HttpStatusCode.OK;

        var resumed = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        resumed.IsSuccess.Should().BeTrue(resumed.Error?.Message);
        State(rig, "n1").Should().Be("RUNNING");
        Journal(rig).Phase.Should().Be("done");
        rig.Engine.CreateContainerCalls.Should().Be(1, "резюм PROVISIONING не пересоздаёт контейнер");
        Endpoints(rig).Should().Be("s3w-demo-e1:9000,s3w-demo-n1:9000");
    }

    [Fact]
    public async Task D6_BucketsEnsuredForNewInstance()
    {
        var accessEnv = S3WorkerEnv.EtcdBackupAccessKeyEnv;
        var secretEnv = S3WorkerEnv.EtcdBackupSecretKeyEnv;
        var savedAccess = Environment.GetEnvironmentVariable(accessEnv);
        var savedSecret = Environment.GetEnvironmentVariable(secretEnv);
        try
        {
            // Защита вглубину: отсутствие спец-пары env для etcd-backup — permanent-отказ.
            Environment.SetEnvironmentVariable(accessEnv, null);
            Environment.SetEnvironmentVariable(secretEnv, null);
            var absent = CreateRig(running: 1, requests: 1, etcdBackup: true);
            var absentResult = await absent.Add.RunAsync(Cluster, CancellationToken.None);
            absentResult.IsSuccess.Should().BeFalse();
            Journal(absent).Phase.Should().Be("invalid-secrets");
            absent.Engine.CreateContainerCalls.Should().Be(0);
            State(absent, "n1").Should().Be("NOT_INITIALIZED");

            // Полупара env — permanent-отказ без утечки значения в диагностику.
            Environment.SetEnvironmentVariable(accessEnv, "ak-only");
            var half = CreateRig(running: 1, requests: 1, etcdBackup: true);
            var halfResult = await half.Add.RunAsync(Cluster, CancellationToken.None);
            halfResult.IsSuccess.Should().BeFalse();
            Journal(half).Phase.Should().Be("invalid-secrets");
            Journal(half).LastError.Should().NotContain("ak-only");
            half.Engine.CreateContainerCalls.Should().Be(0);

            // Полная спец-пара пропускает гвард и создаёт бакеты инстанса.
            Environment.SetEnvironmentVariable(secretEnv, "sk-valid");
            var rig = CreateRig(running: 1, requests: 1, etcdBackup: true);

            var result = await rig.Add.RunAsync(Cluster, CancellationToken.None);

            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            rig.Buckets.Calls.Should().ContainSingle();
            rig.Buckets.Calls[0].Dns.Should().Be("s3w-demo-n1");
            rig.Buckets.Calls[0].EtcdBackup.Should().BeTrue();
            rig.Buckets.Calls[0].Secrets.RootUser.Should().Be("s3w-demo-root");
        }
        finally
        {
            Environment.SetEnvironmentVariable(accessEnv, savedAccess);
            Environment.SetEnvironmentVariable(secretEnv, savedSecret);
        }

        var failed = CreateRig(running: 1, requests: 1);
        failed.Buckets.Fail = true;

        var rejected = await failed.Add.RunAsync(Cluster, CancellationToken.None);

        rejected.IsSuccess.Should().BeFalse("отказ создания бакетов не публикует endpoints");
        Journal(failed).LastError.Should().Contain("bucket");
        State(failed, "n1").Should().Be("RUNNING");
        Endpoints(failed).Should().Be("s3w-demo-e1:9000");
        failed.Store.Values[ConfigKey].Should().Be(ConfigJson(1));
    }

    [Fact]
    public async Task D7_EndpointsAndConfigNodesRmw()
    {
        var rig = CreateRig(running: 1, requests: 1);
        var configRevision = rig.Store.ModRevisions.GetValueOrDefault(ConfigKey, 1UL);
        var endpointsRevision = rig.Store.ModRevisions.GetValueOrDefault(EndpointsKey, 1UL);
        string? endpointsAtConfigWrite = null;
        rig.Store.OnWrite = (key, _) =>
        {
            if (key == ConfigKey)
                endpointsAtConfigWrite = rig.Store.Values.TryGetValue(EndpointsKey, out var value)
                    ? DomainValidation.TryParseString(value!).Throw().Value
                    : null;
        };

        var result = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        endpointsAtConfigWrite.Should().Be("s3w-demo-e1:9000,s3w-demo-n1:9000");
        rig.Store.Values[ConfigKey].Should().Be(ConfigJson(2));
        rig.Store.ModRevisions.GetValueOrDefault(ConfigKey, 1UL).Should().BeGreaterThan(configRevision);
        rig.Store.ModRevisions.GetValueOrDefault(EndpointsKey, 1UL).Should().BeGreaterThan(endpointsRevision);
        Journal(rig).Phase.Should().Be("done");
        rig.Store.Values.Should().NotContainKey(ClaimKey, "клэйм снимается явно в D7");

        // Незнакомое config.state — Active-ветка; RMW config.nodes сохраняет raw-строку.
        var evolving = CreateRig(running: 1, requests: 1);
        evolving.Store.Values[ConfigKey] =
            """{"platform":"owns3","nodes":1,"created_unix":1000,"state":"EVOLVING"}""";
        var evolved = await evolving.Add.RunAsync(Cluster, CancellationToken.None);
        evolved.IsSuccess.Should().BeTrue(evolved.Error?.Message);
        evolving.Store.Values[ConfigKey].Should().Be(
            """{"platform":"owns3","nodes":2,"created_unix":1000,"state":"EVOLVING"}""");

        // Резюм D7 по journal(op=add-node, phase=started), когда надзор C перевёл
        // PROVISIONING → RUNNING раньше D: только финализатор, без docker-мутаций.
        var resumed = CreateRig(running: 2);
        resumed.Store.Values[ConfigKey] = ConfigJson(1);
        resumed.Store.Values[EndpointsKey] = JsonString("s3w-demo-e1:9000");
        resumed.Store.Values[WorkKey] =
            $$"""{"op":"add-node","phase":"started","updated_unix":{{Now.ToUnixTimeSeconds()}},"instance":"e2"}""";
        var resumedResult = await resumed.Add.RunAsync(Cluster, CancellationToken.None);
        resumedResult.IsSuccess.Should().BeTrue(resumedResult.Error?.Message);
        Journal(resumed).Op.Should().Be("add-node");
        Journal(resumed).Phase.Should().Be("done");
        Journal(resumed).Instance.Should().Be("e2");
        Endpoints(resumed).Should().Be("s3w-demo-e1:9000,s3w-demo-e2:9000");
        resumed.Store.Values[ConfigKey].Should().Be(ConfigJson(2));
        resumed.Engine.CreateContainerCalls.Should().Be(0, "docker-мутаций при резюме D7 нет");
        resumed.Engine.EnsureVolumeCalls.Should().Be(0);
        resumed.Health.Uris.Should().BeEmpty();
        resumed.Buckets.Calls.Should().BeEmpty();
        resumed.EnvComposer.Calls.Should().BeEmpty();
        resumed.Store.Values.Should().NotContainKey(ClaimKey, "клэйм снимается явно");
    }

    [Fact]
    public async Task D_AbortedWhenStateChangedToToRemove()
    {
        var rig = CreateRig(running: 1, requests: 1);
        rig.Store.OnWrite = (key, value) =>
        {
            if (key == "/s3/clusters/demo/nodes/n1/state"
                && string.Equals(value, JsonString("PROVISIONING"), StringComparison.Ordinal))
                rig.Store.Values[key] = JsonString("TO_REMOVE");
        };

        var result = await rig.Add.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeFalse("появился маркер TO_REMOVE");
        Journal(rig).Op.Should().Be("add-node");
        Journal(rig).Phase.Should().Be("aborted-state-changed");
        State(rig, "n1").Should().Be("TO_REMOVE");
        rig.Engine.CreateContainerCalls.Should().Be(0, "docker-мутации не было");
        rig.Store.Values.Should().ContainKey(ClaimKey);

        // TO_REMOVE после docker-мутации (перед D6/D7): прерывание без бакетов и endpoints.
        var afterDocker = CreateRig(running: 1, requests: 1);
        afterDocker.Store.OnWrite = (key, value) =>
        {
            if (key == "/s3/clusters/demo/nodes/n1/state"
                && string.Equals(value, JsonString("RUNNING"), StringComparison.Ordinal))
                afterDocker.Store.Values[key] = JsonString("TO_REMOVE");
        };
        var late = await afterDocker.Add.RunAsync(Cluster, CancellationToken.None);
        late.IsSuccess.Should().BeFalse("маркер TO_REMOVE появился после docker-мутации");
        Journal(afterDocker).Op.Should().Be("add-node");
        Journal(afterDocker).Phase.Should().Be("aborted-state-changed");
        State(afterDocker, "n1").Should().Be("TO_REMOVE");
        afterDocker.Engine.CreateContainerCalls.Should().Be(1);
        afterDocker.Buckets.Calls.Should().BeEmpty("D6 не исполняется после TO_REMOVE");
        Endpoints(afterDocker).Should().Be("s3w-demo-e1:9000", "D7 не исполняется");
        afterDocker.Store.Values[ConfigKey].Should().Be(ConfigJson(1));
    }

    [Fact]
    public async Task E1_LastNodeGuardRejects()
    {
        var rig = CreateRig(running: 1);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"] = JsonString("TO_REMOVE");

        var result = await rig.Remove.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeFalse("последний инстанс выводить нельзя");
        Journal(rig).Op.Should().Be("remove-node");
        Journal(rig).Phase.Should().Be("rejected");
        Journal(rig).LastError.Should().NotBeNullOrEmpty();
        State(rig, "e1").Should().Be("TO_REMOVE");
        rig.Engine.RemoveContainerCalls.Should().Be(0);
        rig.Engine.RemoveVolumeCalls.Should().Be(0);
        rig.Store.DeletePrefixes.Should().BeEmpty();
    }

    [Fact]
    public async Task E1_NoOtherRunningNodeGuardRejects()
    {
        var rig = CreateRig(running: 2);
        rig.Store.Values["/s3/clusters/demo/nodes/e1/state"] = JsonString("UNREACHABLE");
        rig.Store.Values["/s3/clusters/demo/nodes/e2/state"] = JsonString("TO_REMOVE");

        var result = await rig.Remove.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeFalse("другой живой RUNNING-ноды нет");
        Journal(rig).Op.Should().Be("remove-node");
        Journal(rig).Phase.Should().Be("rejected");
        State(rig, "e2").Should().Be("TO_REMOVE");
        rig.Engine.RemoveContainerCalls.Should().Be(0);
        rig.Store.DeletePrefixes.Should().BeEmpty();

        // Незнакомое config.state — Active-ветка; E6 сохраняет его при RMW config.nodes.
        var evolving = CreateRig(running: 2);
        evolving.Store.Values[ConfigKey] =
            """{"platform":"owns3","nodes":2,"created_unix":1000,"state":"EVOLVING"}""";
        evolving.Store.Values["/s3/clusters/demo/nodes/e2/state"] = JsonString("TO_REMOVE");
        var evolved = await evolving.Remove.RunAsync(Cluster, CancellationToken.None);
        evolved.IsSuccess.Should().BeTrue(evolved.Error?.Message);
        evolving.Store.Values[ConfigKey].Should().Be(
            """{"platform":"owns3","nodes":1,"created_unix":1000,"state":"EVOLVING"}""");
    }

    [Fact]
    public async Task E2_E6_DockerThenPrefixDeleteDenylistPortallocEndpoints()
    {
        var rig = CreateRig(running: 2);
        rig.Store.Values["/s3/clusters/demo/nodes/e2/state"] = JsonString("TO_REMOVE");
        rig.Store.Values[DenylistKey] = """["e1","e2"]""";
        string? removingState = null;
        rig.Store.OnWrite = (key, value) =>
        {
            if (key == "/s3/clusters/demo/nodes/e2/state"
                && string.Equals(value, JsonString("REMOVING"), StringComparison.Ordinal))
                removingState = value;
        };
        rig.Store.OnDelete = prefixes =>
        {
            if (!prefixes.Contains("/s3/clusters/demo/nodes/e2/", StringComparer.Ordinal))
                return;
            rig.Engine.RemoveContainerCalls.Should().BeGreaterThan(0,
                "сначала снос docker-объектов, потом удаление доменных ключей");
            rig.Engine.RemoveVolumeCalls.Should().BeGreaterThan(0);
            removingState.Should().Be(JsonString("REMOVING"),
                "state=REMOVING пишется до docker-мутаций");
        };

        var result = await rig.Remove.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Engine.RemoveContainerCalls.Should().BeGreaterThan(0);
        rig.Engine.RemoveVolumeCalls.Should().BeGreaterThan(0);
        rig.Store.DeletePrefixes.Should().Contain(prefixes =>
            prefixes.Length == 1 && prefixes[0] == "/s3/clusters/demo/nodes/e2/");
        rig.Store.Values.Keys.Should().NotContain(k => k.StartsWith(
            "/s3/clusters/demo/nodes/e2/", StringComparison.Ordinal));
        rig.Store.Values[DenylistKey].Should().Be("""["e1"]""");
        rig.Store.Values[PortAllocKey].Should().Be("""{"e1":{"dns":"s3w-demo-e1","s3":9000}}""");
        Endpoints(rig).Should().Be("s3w-demo-e1:9000");
        rig.Store.Values[ConfigKey].Should().Be(ConfigJson(1));
        Journal(rig).Op.Should().Be("remove-node");
        Journal(rig).Phase.Should().Be("done");
        rig.Store.Values.Should().NotContainKey(ClaimKey, "клэйм снимается явно в E6");

        // Конфликт RMW denylist в E5: конкурентная deny-запись не теряется.
        var conflict = CreateRig(running: 2);
        conflict.Store.Values["/s3/clusters/demo/nodes/e2/state"] = JsonString("TO_REMOVE");
        conflict.Store.Values[DenylistKey] = """["e1","e2"]""";
        var denyReads = 0;
        conflict.Store.BeforeRead = (_, prefix) =>
        {
            if (prefix != DenylistKey)
                return;
            denyReads++;
            if (denyReads != 2)
                return;
            conflict.Store.Values[DenylistKey] = """["e1","e2","e3"]""";
            conflict.Store.ModRevisions[DenylistKey] =
                conflict.Store.ModRevisions.GetValueOrDefault(DenylistKey, 1UL) + 1;
        };
        var raced = await conflict.Remove.RunAsync(Cluster, CancellationToken.None);
        raced.IsSuccess.Should().BeFalse("проигрыш RMW denylist прерывает тик до portalloc");
        Journal(conflict).Phase.Should().Be("rejected");
        Journal(conflict).LastError.Should().Contain("denylist mod_revision changed");
        conflict.Store.Values[PortAllocKey].Should().Contain("\"e2\"");
        Endpoints(conflict).Should().Be("s3w-demo-e1:9000,s3w-demo-e2:9000");

        conflict.Store.BeforeRead = null;
        var retry = await conflict.Remove.RunAsync(Cluster, CancellationToken.None);
        retry.IsSuccess.Should().BeTrue(retry.Error?.Message);
        conflict.Store.Values[DenylistKey].Should().Be("""["e1","e3"]""");
        conflict.Store.Values[PortAllocKey].Should().Be(
            """{"e1":{"dns":"s3w-demo-e1","s3":9000}}""");
        Endpoints(conflict).Should().Be("s3w-demo-e1:9000");
        Journal(conflict).Phase.Should().Be("done");
    }

    private sealed class ScalingRig
    {
        public ScalingRig()
        {
            Store = new Stage4SettingsStore();
            Repository = new SettingsRepository(new HttpClient(Store), BaseUrl);
            Claims = new ClusterClaims(Repository);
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
            PortAlloc = new PortAlloc(Repository, Worker, Claims);
            Pki = new PkiStore(Repository, Clock);
            Secrets = new ClusterSecretsStore(Repository, ("", ""), _ => null);
        }

        public Stage4SettingsStore Store { get; }
        public SettingsRepository Repository { get; }
        public ClusterClaims Claims { get; }
        public FakeDockerEngine Engine { get; } = new();
        public FakeDockerFactory Factory { get; }
        public S3WorkerDockerOptions Options { get; }
        public FakeHealthHandler Health { get; } = new();
        public RecordingEnvComposer EnvComposer { get; } = new();
        public RecordingBucketProvisioner Buckets { get; } = new();
        public DockerNodeGateway Gateway { get; }
        public PlacementResolver Placement { get; }
        public PortAlloc PortAlloc { get; }
        public PkiStore Pki { get; }
        public ClusterSecretsStore Secrets { get; }
        public S3WorkerThresholds Thresholds { get; } = new(15, 90, 15, 60, 20);
        public MutableClock Clock { get; } = new(Now);

        public AddNodeProcess Add
        {
            get
            {
                EnsureClaim();
                return new AddNodeProcess(
                    Repository, Claims, Gateway, Placement, PortAlloc, Pki, Secrets,
                    EnvComposer, Buckets, Thresholds, Worker, Clock, _ => ValueTask.CompletedTask);
            }
        }

        public RemoveNodeProcess Remove
        {
            get
            {
                EnsureClaim();
                return new RemoveNodeProcess(Repository, Claims, Gateway, PortAlloc, Worker, Clock);
            }
        }

        // Active-ветка тика захватывает клэйм перед вызовом D/E; D7/E6 снимают его явно.
        public void EnsureClaim()
        {
            if (Store.Values.ContainsKey(ClaimKey))
                return;
            Store.Values[ClaimKey] =
                $$"""{"instance":"{{Worker}}","since_unix":{{Clock.GetUtcNow().ToUnixTimeSeconds()}}}""";
        }
    }

    private sealed class RecordingEnvComposer : IInstanceEnvComposer
    {
        public List<(string Cluster, string Instance, string Dns)> Calls { get; } = [];

        public ValueTask<Result<IReadOnlyDictionary<string, string>>> ComposeAsync(
            string cluster, string instance, string dns, CancellationToken ct)
        {
            Calls.Add((cluster, instance, dns));
            return new BaseInstanceEnvComposer().ComposeAsync(cluster, instance, dns, ct);
        }
    }

    private sealed class RecordingBucketProvisioner : IBucketProvisioner
    {
        public List<(string Dns, ClusterSecrets Secrets, bool EtcdBackup)> Calls { get; } = [];
        public bool Fail { get; set; }

        public ValueTask<Result> EnsureAsync(
            string cluster, string dns, ClusterSecrets secrets, bool etcdBackup, CancellationToken ct)
        {
            Calls.Add((dns, secrets, etcdBackup));
            return ValueTask.FromResult(Fail
                ? Result.Failed(new ApplicationException("bucket creation failed"))
                : Result.Success());
        }
    }
}
