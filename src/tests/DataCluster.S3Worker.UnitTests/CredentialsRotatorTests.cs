using System.Net;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// H0–H5: rolling-ротация клиентских кредов
// (arch/s3worker/processes/h-credentials-rotator.md, 04-security.md §4).
// Домен, клэймы и PKI идут через реальный SettingsRepository и канал 3;
// docker-движок, health-проба и журнал контейнеров подменяются тестовыми границами.
public sealed class CredentialsRotatorTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string Cluster = "demo";
    private const string Worker = "worker-a";
    private const string ConfigKey = "/s3/clusters/demo/config";
    private const string SecretsKey = "/s3/clusters/demo/secrets";
    private const string ClaimKey = "/s3worker/claims/demo";
    private const string WorkKey = "/s3worker/work/demo";
    private const string RotationKey = "/s3worker/rotations/demo";
    private const string PortAllocKey = "/s3worker/portalloc/demo";
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static ClusterSecrets OldSecrets() => new(
        "s3w-demo-root", "OldRootPassword000000000000000000",
        [
            new ClusterAccessKey("backups", "OldBackupAccess0000000000000000000",
                "OldBackupSecret0000000000000000000", "read-write"),
            new ClusterAccessKey("panel", "OldPanelAccess00000000000000000000",
                "OldPanelSecret00000000000000000000", "read-only"),
        ]);

    private static string JsonString(string value) => $"\"{value}\"";

    private static string RotationRequestJson()
        => $$"""{"requested_unix":{{Now.ToUnixTimeSeconds()}},"requested_by":"panel"}""";

    private static string NodeStateKey(string instance) => $"/s3/clusters/demo/nodes/{instance}/state";
    private static string NodePkiKey(string instance) => $"/s3/clusters/demo/nodes/{instance}/pki";

    // Полный набор кред-переменных env контейнера (arch/s3worker/04-security.md §3).
    private static Dictionary<string, string> CredentialEnv(
        ClusterSecrets secrets, bool extraIndex = false)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OWNS3_ROOT_USER"] = secrets.RootUser,
            ["OWNS3_ROOT_PASSWORD"] = secrets.RootPassword,
        };
        for (var i = 0; i < secrets.AccessKeys!.Count; i++)
        {
            var key = secrets.AccessKeys[i];
            env[$"OWNS3_ACCESS_KEYS__{i}__ACCESSKEY"] = key.AccessKey;
            env[$"OWNS3_ACCESS_KEYS__{i}__SECRETKEY"] = key.SecretKey;
            env[$"OWNS3_ACCESS_KEYS__{i}__POLICY"] = key.Policy;
        }
        if (extraIndex)
            env["OWNS3_ACCESS_KEYS__2__ACCESSKEY"] = "ExtraIndexAccessKey0000000000000000";
        return env;
    }

    private static WorkJournalRecord? Journal(RotatorRig rig)
        => rig.Store.Values.TryGetValue(WorkKey, out var raw) && raw is not null
            ? DomainValidation.TryParseWorkJournal(raw).Throw().Value
            : null;

    private static ClusterSecrets CurrentSecrets(RotatorRig rig)
        => DomainValidation.TryParseSecrets(rig.Store.Values[SecretsKey]!).Throw().Value;

    private static async Task<RotatorRig> CreateRigAsync(
        int nodes = 2, bool withRequest = true, string? journalPhase = null,
        ClusterSecrets? secrets = null)
    {
        var rig = new RotatorRig();
        rig.Store.Values[ClaimKey] =
            $$"""{"instance":"{{Worker}}","since_unix":{{Now.ToUnixTimeSeconds()}}}""";
        rig.Store.Values[ConfigKey] = """{"platform":"owns3","nodes":2,"created_unix":1000}""";
        rig.Store.Values[SecretsKey] = DomainJson.Canonical(secrets ?? OldSecrets());
        if (withRequest)
            rig.Store.Values[RotationKey] = RotationRequestJson();
        if (journalPhase is not null)
            rig.Store.Values[WorkKey] =
                $$"""{"op":"rotate-secrets","phase":"{{journalPhase}}","updated_unix":{{Now.ToUnixTimeSeconds()}}}""";

        var alloc = new Dictionary<string, object>(StringComparer.Ordinal);
        var ca = (await rig.Pki.EnsureClusterPkiAsync(Cluster, CancellationToken.None)).Throw().Value;
        for (var i = 1; i <= nodes; i++)
        {
            var instance = $"e{i}";
            var dns = DockerNodeGateway.DnsName(Cluster, instance);
            rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/placement"] = """{"docker_host":"local"}""";
            rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/resources"] =
                """{"cpu":"2","mem":"4Gi","disk":"20Gi"}""";
            rig.Store.Values[NodeStateKey(instance)] = JsonString("RUNNING");
            rig.Store.Values[$"/s3/clusters/demo/nodes/{instance}/placed_on"] = JsonString("local");
            alloc[instance] = new { dns, s3 = DockerNodeGateway.S3Port };
            (await rig.Pki.EnsureNodePkiAsync(Cluster, instance, ca, CancellationToken.None)).Throw();
            rig.Engine.Volumes.Add(DockerNodeGateway.VolumeName(Cluster, instance));
            var env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["OWNS3_DATA_DIR"] = "/data",
                ["OWNS3_REPLICATION_ADVERTISED_ENDPOINT"] = $"http://{dns}:9000",
            };
            foreach (var pair in CredentialEnv(secrets ?? OldSecrets()))
                env[pair.Key] = pair.Value;
            rig.Engine.EnvByContainer[dns] = env;
        }
        rig.Store.Values[PortAllocKey] = JsonSerializer.Serialize(alloc);
        rig.Store.Revision = 100;
        foreach (var key in rig.Store.Values.Keys)
        {
            rig.Store.Versions[key] = 1;
            rig.Store.ModRevisions[key] = 1;
        }
        return rig;
    }

    [Fact]
    public async Task H0_NoRequestIsNoOp()
    {
        var rig = await CreateRigAsync(withRequest: false);
        var writesBefore = rig.Store.Writes;

        var result = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Store.Values.Should().NotContainKey(WorkKey, "заявки нет — журнал не пишется");
        rig.Store.Values[SecretsKey].Should().Be(DomainJson.Canonical(OldSecrets()));
        rig.Engine.RemoveContainerCalls.Should().Be(0);
        rig.Engine.CreateContainerCalls.Should().Be(0);
        rig.Store.DeletePrefixes.Should().BeEmpty();
        rig.Store.Writes.Should().Be(writesBefore);
    }

    [Fact]
    public async Task H1_InvalidSecretsKeepsRequestAndNoRegeneration()
    {
        const string sentinel = "H1_INVALID_SECRET_SENTINEL";
        (string Raw, string ErrorPart)[] broken =
        [
            ($$"""{"root_user":"s3w-demo-root","root_password":"{{sentinel}}","access_keys":[}""",
                "is invalid or incomplete"),
            ($$"""{"root_user":"s3w-demo-root","root_password":"{{sentinel}}"}""",
                "is invalid or incomplete"),
        ];
        foreach (var (raw, errorPart) in broken)
        {
            var rig = await CreateRigAsync();
            rig.Store.Values[SecretsKey] = raw;

            var result = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);

            result.IsSuccess.Should().BeFalse("битые secrets не дают перевыпускать креды");
            Journal(rig)!.Op.Should().Be("rotate-secrets");
            Journal(rig)!.Phase.Should().Be("invalid-secrets");
            Journal(rig)!.LastError.Should().Contain(errorPart)
                .And.NotContain(sentinel);
            rig.Store.Values.Should().ContainKey(RotationKey, "заявка живёт для ретрая тиком");
            rig.Store.Values[SecretsKey].Should().Be(raw);
            rig.Engine.RemoveContainerCalls.Should().Be(0);
            rig.Engine.CreateContainerCalls.Should().Be(0);
        }

        var absent = await CreateRigAsync();
        absent.Store.Values.Remove(SecretsKey);
        var absentResult = await absent.Rotator.RunAsync(Cluster, CancellationToken.None);
        absentResult.IsSuccess.Should().BeFalse();
        Journal(absent)!.Phase.Should().Be("invalid-secrets");
        absent.Store.Values.Should().ContainKey(RotationKey);
        absent.Store.Values.Should().NotContainKey(SecretsKey, "тихой перегенерации нет");

        // Reject при живом маркере H2 не затирает marker перевыпуска.
        var marked = await CreateRigAsync(journalPhase: "reissued");
        marked.Store.Values[SecretsKey] = broken[0].Raw;
        var markedResult = await marked.Rotator.RunAsync(Cluster, CancellationToken.None);
        markedResult.IsSuccess.Should().BeFalse();
        Journal(marked)!.Op.Should().Be("rotate-secrets");
        Journal(marked)!.Phase.Should().Be("reissued", "reject не затирает маркер H2");
        Journal(marked)!.LastError.Should().Contain("is invalid or incomplete")
            .And.NotContain(sentinel);
        marked.Store.Values.Should().ContainKey(RotationKey);
    }

    [Fact]
    public async Task H2_ReissuedMarkerPreventsSecondReissue()
    {
        var rig = await CreateRigAsync(journalPhase: "reissued");
        // Перевыпуск уже состоялся до рестарта воркера, но secrets ещё не развёрнуты.
        (await rig.Secrets.RotateAsync(Cluster, CancellationToken.None)).Throw();
        var secretsBefore = rig.Store.Values[SecretsKey];

        var first = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        rig.Store.Values[SecretsKey].Should().Be(secretsBefore, "маркер reissued запрещает второй перевыпуск");
        Journal(rig)!.Phase.Should().Be("rotated-e1");
        rig.Engine.RemoveContainerCalls.Should().Be(1);

        // Рестарт воркера посреди rolling: маркер rotated-e1 тоже блокирует перевыпуск.
        var newSecrets = CurrentSecrets(rig);
        var resumed = await CreateRigAsync(journalPhase: "rotated-e1");
        resumed.Store.Values[SecretsKey] = DomainJson.Canonical(newSecrets);
        resumed.Engine.EnvByContainer[DockerNodeGateway.DnsName(Cluster, "e1")] =
            CredentialEnv(newSecrets);
        var second = await resumed.Rotator.RunAsync(Cluster, CancellationToken.None);

        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        resumed.Store.Values[SecretsKey].Should().Be(DomainJson.Canonical(newSecrets));
        Journal(resumed)!.Phase.Should().Be("rotated-e2");
        resumed.Engine.RemoveContainerCalls.Should().Be(1);
        resumed.Engine.LastCreatedName.Should().Be("s3w-demo-e2");

        // Фаза done при живой заявке (сбой удаления заявки) также не перевыпускает креды.
        var finished = await CreateRigAsync(
            journalPhase: "done", secrets: newSecrets);
        foreach (var instance in new[] { "e1", "e2" })
            finished.Engine.EnvByContainer[DockerNodeGateway.DnsName(Cluster, instance)] =
                CredentialEnv(newSecrets);
        var third = await finished.Rotator.RunAsync(Cluster, CancellationToken.None);
        third.IsSuccess.Should().BeTrue(third.Error?.Message);
        finished.Store.Values[SecretsKey].Should().Be(DomainJson.Canonical(newSecrets));
        finished.Engine.CreateContainerCalls.Should().Be(0);
        finished.Store.Values.Should().NotContainKey(RotationKey);

        // Reject в H4 (битые ресурсы ноды) тоже сохраняет маркер rotated-e1.
        var rejected = await CreateRigAsync(journalPhase: "rotated-e1");
        rejected.Store.Values[SecretsKey] = DomainJson.Canonical(newSecrets);
        rejected.Engine.EnvByContainer[DockerNodeGateway.DnsName(Cluster, "e1")] =
            CredentialEnv(newSecrets);
        rejected.Store.Values["/s3/clusters/demo/nodes/e2/resources"] =
            """{"cpu":"bad","mem":"4Gi","disk":"20Gi"}""";
        var rejectedResult = await rejected.Rotator.RunAsync(Cluster, CancellationToken.None);
        rejectedResult.IsSuccess.Should().BeFalse();
        Journal(rejected)!.Phase.Should().Be("rotated-e1", "reject не затирает маркер H2");
        Journal(rejected)!.LastError.Should().Contain("invalid node resources");
        rejected.Store.Values.Should().ContainKey(RotationKey);
    }

    [Fact]
    public async Task H3_AtomicReplaceWithModRevisionCheck()
    {
        // Без живого клэйма <C> secrets не заменяются (h-credentials-rotator.md:39-40).
        var lostClaim = await CreateRigAsync();
        lostClaim.Store.Values.Remove(ClaimKey);
        var lost = await lostClaim.Rotator.RunAsync(Cluster, CancellationToken.None);
        lost.IsSuccess.Should().BeFalse("потеря клэйма до замены secrets");
        lostClaim.Store.Values[SecretsKey].Should().Be(DomainJson.Canonical(OldSecrets()));
        lostClaim.Store.Values.Should().ContainKey(RotationKey);
        lostClaim.Engine.CreateContainerCalls.Should().Be(0);

        var conflict = await CreateRigAsync();
        var secretsReads = 0;
        var competing = new ClusterSecrets(
            "s3w-demo-root", "CompetingRootPassword000000000000000",
            [
                new ClusterAccessKey("backups", "CompetingBackupAccess000000000000000",
                    "CompetingBackupSecret000000000000000", "read-write"),
                new ClusterAccessKey("panel", "CompetingPanelAccess0000000000000000",
                    "CompetingPanelSecret0000000000000000", "read-only"),
            ]);
        conflict.Store.BeforeRead = (_, prefix) =>
        {
            if (prefix != SecretsKey)
                return;
            secretsReads++;
            if (secretsReads != 3)
                return;
            conflict.Store.Values[SecretsKey] = DomainJson.Canonical(competing);
            conflict.Store.ModRevisions[SecretsKey] =
                conflict.Store.ModRevisions.GetValueOrDefault(SecretsKey, 1UL) + 1;
        };

        var raced = await conflict.Rotator.RunAsync(Cluster, CancellationToken.None);

        raced.IsSuccess.Should().BeTrue("waiting-secrets — отложенный ретрай тиком");
        Journal(conflict)!.Phase.Should().Be("waiting-secrets");
        conflict.Store.Values[SecretsKey].Should().Be(DomainJson.Canonical(competing));
        conflict.Store.Values.Should().ContainKey(RotationKey);
        conflict.Engine.RemoveContainerCalls.Should().Be(0);
        conflict.Engine.CreateContainerCalls.Should().Be(0);

        conflict.Store.BeforeRead = null;
        var secretsWrites = 0;
        conflict.Store.OnWrite = (key, _) =>
        {
            if (key == SecretsKey)
                secretsWrites++;
        };
        var success = await conflict.Rotator.RunAsync(Cluster, CancellationToken.None);

        success.IsSuccess.Should().BeTrue(success.Error?.Message);
        secretsWrites.Should().Be(1, "замена secrets — одной батч-записью");
        var rotated = CurrentSecrets(conflict);
        rotated.RootUser.Should().Be("s3w-demo-root");
        rotated.RootPassword.Should().NotBe(competing.RootPassword);
        rotated.AccessKeys![0].AccessKey.Should().NotBe(competing.AccessKeys![0].AccessKey);
        rotated.AccessKeys[1].AccessKey.Should().NotBe(competing.AccessKeys[1].AccessKey);
        Journal(conflict)!.Phase.Should().Be("rotated-e1");
        conflict.Store.Values.Should().ContainKey(RotationKey);
        Journal(conflict)!.LastError.Should().NotContain(competing.RootPassword);
    }

    [Fact]
    public async Task H4_OneNodePerTickInOrdinalOrder()
    {
        var rig = await CreateRigAsync(nodes: 3);

        var first = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        Journal(rig)!.Phase.Should().Be("rotated-e1");
        Journal(rig)!.Instance.Should().Be("e1");
        rig.Engine.RemoveContainerCalls.Should().Be(1);
        rig.Engine.CreateContainerCalls.Should().Be(1);
        rig.Engine.LastCreatedName.Should().Be("s3w-demo-e1");
        rig.Store.Values.Should().ContainKey(RotationKey);

        var second = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);
        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        Journal(rig)!.Phase.Should().Be("rotated-e2");
        Journal(rig)!.Instance.Should().Be("e2");
        rig.Engine.CreateContainerCalls.Should().Be(2);
        rig.Engine.LastCreatedName.Should().Be("s3w-demo-e2");

        var third = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);
        third.IsSuccess.Should().BeTrue(third.Error?.Message);
        Journal(rig)!.Phase.Should().Be("rotated-e3");
        Journal(rig)!.Instance.Should().Be("e3");
        rig.Engine.CreateContainerCalls.Should().Be(3);
        rig.Engine.LastCreatedName.Should().Be("s3w-demo-e3");

        // Один лишний перевыпуск за все тики ротации.
        rig.Engine.EnvByContainer["s3w-demo-e1"].Should().Contain(
            "OWNS3_ROOT_PASSWORD", CurrentSecrets(rig).RootPassword);
    }

    [Fact]
    public async Task H4_FullEnvComparisonDetectsNewValues()
    {
        var rig = await CreateRigAsync(nodes: 2);
        var rotated = (await rig.Secrets.RotateAsync(Cluster, CancellationToken.None)).Throw().Value!;
        rig.Store.Values[WorkKey] =
            $$"""{"op":"rotate-secrets","phase":"reissued","updated_unix":{{Now.ToUnixTimeSeconds()}}}""";

        // Старые значения при тех же именах переменных: расхождение по полным значениям.
        var oldValues = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);
        oldValues.IsSuccess.Should().BeTrue(oldValues.Error?.Message);
        Journal(rig)!.Phase.Should().Be("rotated-e1");
        rig.Engine.RemoveContainerCalls.Should().Be(1);
        rig.Engine.EnvByContainer["s3w-demo-e1"]["OWNS3_ROOT_PASSWORD"]
            .Should().Be(rotated.RootPassword);

        // Новые значения, но лишний индекс access key: тоже расхождение.
        rig.Engine.EnvByContainer["s3w-demo-e2"] = CredentialEnv(rotated, extraIndex: true);
        var extra = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);
        extra.IsSuccess.Should().BeTrue(extra.Error?.Message);
        Journal(rig)!.Phase.Should().Be("rotated-e2");
        rig.Engine.RemoveContainerCalls.Should().Be(2);
        rig.Engine.EnvByContainer["s3w-demo-e2"].Should()
            .NotContainKey("OWNS3_ACCESS_KEYS__2__ACCESSKEY");

        // Точное совпадение env: пересоздания нет, но не-RUNNING нода проходит health-пробу.
        var healthy = await CreateRigAsync(nodes: 2, secrets: rotated, journalPhase: "reissued");
        healthy.Engine.EnvByContainer["s3w-demo-e1"] = CredentialEnv(rotated);
        healthy.Engine.EnvByContainer["s3w-demo-e2"] = CredentialEnv(rotated);
        healthy.Store.Values[NodeStateKey("e2")] = JsonString("PROVISIONING");
        healthy.Health.Status = HttpStatusCode.ServiceUnavailable;
        var waiting = await healthy.Rotator.RunAsync(Cluster, CancellationToken.None);
        waiting.IsSuccess.Should().BeTrue(waiting.Error?.Message);
        Journal(healthy)!.Phase.Should().Be("reissued", "waiting-фаза не затирает маркер H2");
        Journal(healthy)!.LastError.Should().Contain("health probe");
        healthy.Engine.CreateContainerCalls.Should().Be(0);
        healthy.Health.Uris.Should().Contain("http://s3w-demo-e2:9000/healthz");
        healthy.Store.Values.Should().ContainKey(RotationKey);

        healthy.Health.Status = HttpStatusCode.OK;
        var resumed = await healthy.Rotator.RunAsync(Cluster, CancellationToken.None);
        resumed.IsSuccess.Should().BeTrue(resumed.Error?.Message);
        healthy.Store.Values[NodeStateKey("e2")].Should().Be(JsonString("RUNNING"));
        healthy.Engine.CreateContainerCalls.Should().Be(0);
    }

    [Fact]
    public async Task H4_RecreateKeepsVolumeAndPki()
    {
        var rig = await CreateRigAsync(nodes: 2);
        var pkiBefore = rig.Store.Values[NodePkiKey("e1")];
        var volumesBefore = new List<string>(rig.Engine.Volumes);
        string? stateBeforeDocker = null;
        rig.Store.OnWrite = (key, value) =>
        {
            if (key == NodeStateKey("e1") && string.Equals(value, JsonString("PROVISIONING"), StringComparison.Ordinal))
                stateBeforeDocker = value;
        };
        rig.Store.OnDelete = prefixes =>
        {
            prefixes.Should().NotContain(p => p.StartsWith("/s3/clusters/demo/nodes/e1/", StringComparison.Ordinal),
                "ротация не удаляет ключи инстанса и PKI");
        };

        var result = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        Journal(rig)!.Phase.Should().Be("rotated-e1");
        rig.Engine.RemoveContainerCalls.Should().Be(1);
        rig.Engine.RemoveVolumeCalls.Should().Be(0, "volume данных сохраняется");
        rig.Engine.Volumes.Should().Equal(volumesBefore);
        rig.Store.Values[NodePkiKey("e1")].Should().Be(pkiBefore, "PKI переиспользуется из etcd");
        stateBeforeDocker.Should().Be(JsonString("PROVISIONING"),
            "state=PROVISIONING пишется до docker-мутации");
        rig.Engine.LastSpec!.VolumeName.Should().Be("s3w-demo-e1-data");
        rig.Engine.LastSpec.VolumeDest.Should().Be("/data");
        var rotated = CurrentSecrets(rig);
        rig.Engine.LastSpec.Env!["OWNS3_ROOT_PASSWORD"].Should().Be(rotated.RootPassword);
        rig.Engine.LastSpec.Env["OWNS3_REPLICATION_PRIVATE_KEY"]
            .Should().Be(DomainValidation.TryParseIssuedPki(pkiBefore!).Throw().Value.PrivateKeyPem);
    }

    [Fact]
    public async Task H5_RequestDeletedOnlyAfterAllNodes()
    {
        var rig = await CreateRigAsync(nodes: 2);

        var first = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        Journal(rig)!.Phase.Should().Be("rotated-e1");
        rig.Store.Values.Should().ContainKey(RotationKey);
        rig.Store.DeletePrefixes.Should().BeEmpty();

        var second = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);
        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        Journal(rig)!.Phase.Should().Be("rotated-e2");
        rig.Store.Values.Should().ContainKey(RotationKey);
        rig.Store.DeletePrefixes.Should().BeEmpty();
        var secrets = CurrentSecrets(rig);
        rig.Engine.EnvByContainer.Should().ContainKey("s3w-demo-e1").WhoseValue
            .Should().Contain("OWNS3_ROOT_PASSWORD", secrets.RootPassword);
        rig.Engine.EnvByContainer.Should().ContainKey("s3w-demo-e2").WhoseValue
            .Should().Contain("OWNS3_ROOT_PASSWORD", secrets.RootPassword);

        var createdBeforeFinish = rig.Engine.CreateContainerCalls;
        var finish = await rig.Rotator.RunAsync(Cluster, CancellationToken.None);

        finish.IsSuccess.Should().BeTrue(finish.Error?.Message);
        rig.Store.DeletePrefixes.Should().Contain(prefixes =>
            prefixes.Length == 1 && prefixes[0] == "/s3worker/rotations/demo");
        rig.Store.Values.Should().NotContainKey(RotationKey);
        Journal(rig)!.Op.Should().Be("rotate-secrets");
        Journal(rig)!.Phase.Should().Be("done");
        rig.Engine.CreateContainerCalls.Should().Be(createdBeforeFinish);
        rig.Store.Values.Should().NotContainKey(ClaimKey, "клэйм снимается явно в H5");
    }

    private sealed class RotatorRig
    {
        public RotatorRig()
        {
            Store = new Stage4SettingsStore();
            Repository = new SettingsRepository(new HttpClient(Store), BaseUrl);
            Claims = new ClusterClaims(Repository);
            PortAlloc = new PortAlloc(Repository, Worker, Claims);
            Pki = new PkiStore(Repository, Clock);
            Secrets = new ClusterSecretsStore(Repository, ("", ""), _ => null);
            EnvComposer = new InstanceEnvComposer(
                Repository, Secrets, Pki, new S3WorkerOwnS3Options());
            Options = new S3WorkerDockerOptions
            {
                Mode = "Plain",
                Hosts = [new S3WorkerDockerHost { Name = "local", Endpoint = "unix:///var/run/docker.sock" }],
                Images = new S3WorkerDockerImages { OwnS3 = "owns3:dev" },
                ContourNetwork = "contour-net",
            };
            Factory = new EnvRecordingFactory(Engine);
            Gateway = new DockerNodeGateway(Options, Factory, EnvComposer, new HttpClient(Health), _ => null);
            Rotator = new CredentialsRotator(
                Repository, Claims, Gateway, PortAlloc, Pki, Secrets, Worker, Clock);
        }

        public Stage4SettingsStore Store { get; }
        public SettingsRepository Repository { get; }
        public ClusterClaims Claims { get; }
        public EnvRecordingEngine Engine { get; } = new();
        public DockerEngineFactory Factory { get; }
        public S3WorkerDockerOptions Options { get; }
        public FakeHealthHandler Health { get; } = new();
        public InstanceEnvComposer EnvComposer { get; }
        public DockerNodeGateway Gateway { get; }
        public PortAlloc PortAlloc { get; }
        public PkiStore Pki { get; }
        public ClusterSecretsStore Secrets { get; }
        public CredentialsRotator Rotator { get; }
        public MutableClock Clock { get; } = new(Now);
    }

    private sealed class EnvRecordingFactory(EnvRecordingEngine engine) : DockerEngineFactory
    {
        public override IDockerEngine Create(string endpoint, string? hostAlias = null) => engine;
    }

    // Инспект env контейнера по канону (Docker Engine API Config.Env) поверх FakeDockerEngine.
    private sealed class EnvRecordingEngine : IDockerEngine, IDockerVolumeInspector
    {
        private readonly FakeDockerEngine _inner = new();

        public Dictionary<string, IReadOnlyDictionary<string, string>> EnvByContainer { get; } =
            new(StringComparer.Ordinal);
        public List<string> Volumes => _inner.Volumes;
        public int RemoveContainerCalls => _inner.RemoveContainerCalls;
        public int RemoveVolumeCalls => _inner.RemoveVolumeCalls;
        public int EnsureVolumeCalls => _inner.EnsureVolumeCalls;
        public int CreateContainerCalls => _inner.CreateContainerCalls;
        public string? LastCreatedName => _inner.LastCreatedName;
        public ContainerSpec? LastSpec => _inner.LastSpec;

        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        {
            EnvByContainer[name] = spec.Env ?? new Dictionary<string, string>(StringComparer.Ordinal);
            return _inner.CreateContainerAsync(spec, name, ct);
        }

        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
        {
            EnvByContainer.Remove(idOrName);
            return _inner.RemoveContainerAsync(idOrName, force, ct);
        }

        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(
            string idOrName, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(
                EnvByContainer.TryGetValue(idOrName, out var env) ? env : null));

        public ValueTask DisposeAsync() => _inner.DisposeAsync();
        public Task<Result> PingAsync(CancellationToken ct) => _inner.PingAsync(ct);
        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => _inner.GetVersionAsync(ct);
        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct) => _inner.ListContainersAsync(namePrefix, all, ct);
        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
            => _inner.InspectContainerAsync(id, ct);
        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct)
            => _inner.GetContainerLogsAsync(idOrName, tail, ct);
        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
            => _inner.StartContainerAsync(idOrName, ct);
        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
            => _inner.StopContainerAsync(idOrName, timeoutSec, ct);
        public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct)
            => _inner.KillContainerAsync(idOrName, ct);
        public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct)
            => _inner.ExecAsync(containerId, cmd, ct);
        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => _inner.EnsureNetworkAsync(name, ct);
        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => _inner.DeleteNetworkAsync(name, ct);
        public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct)
            => _inner.NetworkConnectAsync(network, container, ct);
        public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct)
            => _inner.RemoveVolumeAsync(name, ct);
        public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
            => _inner.VolumeExistsAsync(name, ct);
        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct)
            => _inner.ImageExistsAsync(image, ct);
        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
            => _inner.EnsureVolumeAsync(name, ct);
        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
            => _inner.EnsureVolumeAsync(name, labelKey, label, ct);
        public Task<Result> EnsureVolumeAsync(
            string name, IReadOnlyDictionary<string, string> labels, CancellationToken ct)
            => _inner.EnsureVolumeAsync(name, labels, ct);
        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
            => _inner.ListVolumesAsync(namePrefix, ct);
        public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(
            string name, CancellationToken ct) => _inner.GetVolumeLabelsAsync(name, ct);
        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
            => _inner.DeleteVolumeAsync(name, ct);
        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
            => _inner.ListNodesAsync(ct);
        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct)
            => _inner.CreateServiceAsync(spec, ct);
        public Task<Result> RemoveServiceAsync(string name, CancellationToken ct)
            => _inner.RemoveServiceAsync(name, ct);
        public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct)
            => _inner.ListServicesAsync(namePrefix, ct);
        public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct)
            => _inner.ListServiceRecordsAsync(namePrefix, ct);
        public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct)
            => _inner.ListTasksAsync(serviceName, ct);
        public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct)
            => _inner.BusyPortsAsync(ct);
        public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct)
            => _inner.InspectContainerResourcesAsync(name, ct);
        public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct)
            => _inner.InspectServiceResourcesAsync(name, ct);
        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(
            string name, CancellationToken ct) => _inner.InspectServiceEnvAsync(name, ct);
        public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct)
            => _inner.InspectContainerCmdAsync(idOrName, ct);
        public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct)
            => _inner.InspectServiceCmdAsync(name, ct);
        public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(
            string name, int containerPort, CancellationToken ct)
            => _inner.InspectNodeEndpointAsync(name, containerPort, ct);
    }
}
