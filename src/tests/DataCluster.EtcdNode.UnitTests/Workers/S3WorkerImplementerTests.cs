using DataCluster.EtcdNode.App.Workers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Docker;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Имплементер s3worker (план stage-6 Task 4, тесты 1–14):
// сравнение по docker-факту и дрифту спецификации, единственное списание бюджета
// на входе StartOneAsync/StopOneAsync, замена по дрифту через
// StopAttributedCoreAsync, атрибутированная чистка томов и отметки, унаследованное
// GetAddressAndStatusAsync (arch/etcdnode/11-workers.md §2/§3/§5,
// processes/i-worker-reconcile.md §2–§5, 12-worker-coordination.md §2–§3).
public class S3WorkerImplementerTests
{
    private const string Endpoint = EtcdDomainKeys.LocalEndpoint;
    private const string Tag = "feat-s3worker";
    private const string Image = "datacluster/s3worker:" + Tag;
    private const string Network = "datacluster-contour";
    private const string ImageId = "sha256:image-id";
    private const string AccessKey = "it-ak-value";
    private const string SecretKey = "it-sk-value";
    private const string ClientCertPem = "CLIENT-CERT-PEM";
    private const string ClientKeyPem = "CLIENT-KEY-PEM";
    private const string ClientCaPem = "CLIENT-CA-PEM";
    private const string OldName = "s3worker-0000000000000001";
    private const string SecondName = "s3worker-0000000000000002";
    private const ushort InstallationId = 0xea29;
    private const string EtcdNodes = "https://etcd-node-ea29-0000000000000001:8080;https://etcd-node-ea29-0000000000000002:8080";

    private static Dictionary<string, string> CanonicalEnv(string instance = OldName) => new(StringComparer.Ordinal)
    {
        [S3WorkerSpecBuilder.ClientCertEnv] = ClientCertPem,
        [S3WorkerSpecBuilder.ClientKeyEnv] = ClientKeyPem,
        [S3WorkerSpecBuilder.ClientCaPemEnv] = ClientCaPem,
        [S3WorkerSpecBuilder.AccessKeyEnv] = AccessKey,
        [S3WorkerSpecBuilder.SecretKeyEnv] = SecretKey,
        [S3WorkerSpecBuilder.EtcdNodesEnv] = EtcdNodes,
        [S3WorkerSpecBuilder.InstanceEnv] = instance,
        [S3WorkerSpecBuilder.AdvertiseUrlEnv] = $"https://{instance}:8080",
    };

    private static void SeedSpecMaterial(FakeEtcdGateway gateway)
    {
        gateway.Store[SettingsKeys.DockerNetwork] = Network;
        gateway.Store[EtcdDomainKeys.ApiPrefix + "etcd-node-ea29-0000000000000002"] =
            """{"url":"https://etcd-node-ea29-0000000000000002:8080","instance":"etcd-node-ea29-0000000000000002"}""";
        gateway.Store[EtcdDomainKeys.ApiPrefix + "etcd-node-ea29-0000000000000001"] =
            """{"url":"https://etcd-node-ea29-0000000000000001:8080","instance":"etcd-node-ea29-0000000000000001"}""";
        gateway.Store[EtcdDomainKeys.S3WorkerClientCertKey] =
            ApiTlsJson.SerializeClient(new ApiTlsClientMaterial(ClientCertPem, ClientKeyPem, 42, "etcdnode"));
        gateway.Store[EtcdDomainKeys.CertKey] =
            ApiTlsJson.SerializeServer(new ApiTlsServerMaterial("SERVER-CERT-PEM", "SERVER-KEY-PEM", ClientCaPem, null, 42, "etcdnode"));
        gateway.Store[SettingsKeys.S3WorkerEtcdBackupAccessKey] = AccessKey;
        gateway.Store[SettingsKeys.S3WorkerEtcdBackupSecretKey] = SecretKey;
    }

    private static void SeedHeartbeat(FakeEtcdGateway gateway, string instance, long unix, bool leaderClaim)
    {
        var address = $"https://{instance}:8080";
        gateway.Store[WorkerCoordinationKeys.Heartbeat("s3worker", instance)] =
            new WorkerHeartbeat(address, leaderClaim, unix, unix).ToJson();
    }

    private static DockerContainer Container(string name, IReadOnlyDictionary<string, string>? labels)
        => new("id-" + name, ["/" + name], "running", Image, labels);

    private static DockerContainerInspect Inspect(
        string name, IReadOnlyDictionary<string, string>? env = null,
        IReadOnlyList<string>? volumeMounts = null)
        => new(
            "id-" + name,
            name,
            [name],
            (env ?? CanonicalEnv(name)).Select(p => p.Key + "=" + p.Value).ToArray(),
            [],
            Running: true,
            Networks: [Network],
            ImageId: ImageId,
            VolumeMounts: volumeMounts ?? []);

    private static S3WorkerImplementer NewImplementer(
        FakeEtcdGateway gateway,
        FakeS3WorkerDockerEngine docker,
        WorkerReconcileBudget budget,
        CapturingLogger<S3WorkerImplementer>? logger = null,
        Func<string>? network = null)
        => new(
            gateway, [Endpoint], docker, docker, docker, budget,
            new WorkerCoordinationStore(gateway),
            () => (30, 90),
            new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1000)),
            logger ?? new CapturingLogger<S3WorkerImplementer>(),
            Image,
            network: network,
            installationId: () => InstallationId);

    [Fact]
    public void Type_IsS3Worker()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        var docker = new FakeS3WorkerDockerEngine();

        NewImplementer(gateway, docker, new WorkerReconcileBudget()).Type.Should().Be("s3worker");
    }

    [Fact]
    public async Task CompareDesiredWithFact_CountsOnlyContainersInOwnNetwork()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedSpecMaterial(gateway);
        gateway.Store[WorkerCountKeys.CountKey("s3worker")] = "1";
        var docker = new FakeS3WorkerDockerEngine();
        var own = Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName));
        var foreign = Container(SecondName, WorkerAttribution.LabelsFor("s3worker", SecondName));
        docker.Containers.AddRange([own, foreign]);
        docker.Inspects[own.Id] = Inspect(OldName);
        docker.Inspects[foreign.Id] = Inspect(SecondName) with { Networks = ["contour-other"] };

        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget(), network: () => Network);

        var decision = await impl.CompareDesiredWithFactAsync(ct);

        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(1, 1, WorkerReconcileState.InSync));
    }

    [Fact]
    public async Task CompareDesiredWithFact_MissingCount_ReturnsDesiredUnknown_WithDockerFact()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        var docker = new FakeS3WorkerDockerEngine
        {
            Containers =
            [
                Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)),
                Container("foreign", null),
            ],
        };
        var budget = new WorkerReconcileBudget();
        var impl = NewImplementer(gateway, docker, budget);

        var decision = await impl.CompareDesiredWithFactAsync(ct);

        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(0, 1, WorkerReconcileState.DesiredUnknown));
        budget.IsConsumed("s3worker").Should().BeFalse();
    }

    [Fact]
    public async Task CompareDesiredWithFact_ActualLessDesired_ReturnsStartOne()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [WorkerCountKeys.CountKey("s3worker")] = "2",
        });
        var docker = new FakeS3WorkerDockerEngine
        {
            Containers = [Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName))],
        };
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var decision = await impl.CompareDesiredWithFactAsync(ct);

        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(2, 1, WorkerReconcileState.StartOne));
    }

    [Fact]
    public async Task CompareDesiredWithFact_ActualGreaterDesired_ReturnsStopOne()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [WorkerCountKeys.CountKey("s3worker")] = "0",
        });
        var docker = new FakeS3WorkerDockerEngine
        {
            Containers =
            [
                Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)),
                Container(SecondName, WorkerAttribution.LabelsFor("s3worker", SecondName)),
            ],
        };
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var decision = await impl.CompareDesiredWithFactAsync(ct);

        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(0, 2, WorkerReconcileState.StopOne));
    }

    [Fact]
    public async Task CompareDesiredWithFact_IgnoresForeignAndUnattributedContainers()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [WorkerCountKeys.CountKey("s3worker")] = "0",
        });
        var docker = new FakeS3WorkerDockerEngine
        {
            Containers =
            [
                Container("foreign-owned", WorkerAttribution.LabelsFor("etcdnode", "foreign-owned")),
                Container("unattributed", null),
                Container("partial", new Dictionary<string, string> { [WorkerAttribution.ManagedKey] = "true" }),
            ],
        };
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var decision = await impl.CompareDesiredWithFactAsync(ct);

        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(0, 0, WorkerReconcileState.InSync));

        SeedSpecMaterial(gateway);
        gateway.Store[WorkerCountKeys.CountKey("s3worker")] = "1";
        docker.Containers.Add(Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)));
        docker.Images[Image] = ImageId;
        docker.Inspects["id-" + OldName] = Inspect(OldName);

        var inSync = await impl.CompareDesiredWithFactAsync(ct);

        inSync.IsSuccess.Should().BeTrue(inSync.Error?.Message);
        inSync.Value.Should().Be(new WorkerReconcileDecision(1, 1, WorkerReconcileState.InSync));
    }

    [Fact]
    public async Task CompareDesiredWithFact_EnvDrift_ReturnsStartOne_AndStartOneReplacesWithinSingleBudgetAction()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [WorkerCountKeys.CountKey("s3worker")] = "1",
        });
        SeedSpecMaterial(gateway);
        SeedHeartbeat(gateway, OldName, 999, false);

        var driftedEnv = CanonicalEnv();
        driftedEnv[S3WorkerSpecBuilder.AccessKeyEnv] = "stale";

        var docker = new FakeS3WorkerDockerEngine();
        docker.Containers.Add(Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)));
        docker.Inspects["id-" + OldName] = Inspect(OldName, driftedEnv, ["vol-old"]);
        docker.VolumeLabels["vol-old"] = WorkerAttribution.LabelsFor("s3worker", OldName);
        docker.Images[Image] = ImageId;

        var budget = new WorkerReconcileBudget();
        var impl = NewImplementer(gateway, docker, budget);

        var decision = await impl.CompareDesiredWithFactAsync(ct);
        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(1, 1, WorkerReconcileState.StartOne));

        var started = await impl.StartOneAsync(ct);
        started.IsSuccess.Should().BeTrue(started.Error?.Message);

        docker.StopCalls.Should().ContainSingle().Which.Should().Be((OldName, 10));
        docker.RemoveCalls.Should().ContainSingle().Which.Should().Be((OldName, true));
        docker.DeleteVolumeCalls.Should().Equal("vol-old");
        gateway.Store.Should().NotContainKey(WorkerCoordinationKeys.Heartbeat("s3worker", OldName));
        docker.CreateCalls.Should().ContainSingle();
        var created = docker.CreateCalls[0];
        created.Name.Should().MatchRegex("^s3worker-[0-9a-f]{16}$");
        created.Name.Should().NotBe(OldName);
        created.Spec.Env.Should().BeEquivalentTo(CanonicalEnv(created.Name));
        docker.StartCalls.Should().Equal(created.Name);
        budget.IsConsumed("s3worker").Should().BeTrue();

        // Повторный вызов на том же бюджете не списывает его повторно (I §3).
        var repeat = await impl.StartOneAsync(ct);
        repeat.IsSuccess.Should().BeTrue(repeat.Error?.Message);
        docker.CreateCalls.Should().ContainSingle();
        docker.StopCalls.Should().ContainSingle();
    }

    // Канон 11-workers.md §5: network-alias контейнера обязан совпадать с именем.
    [Fact]
    public async Task CompareDesiredWithFact_AliasDrift_ReturnsStartOne()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [WorkerCountKeys.CountKey("s3worker")] = "1",
        });
        SeedSpecMaterial(gateway);
        var docker = new FakeS3WorkerDockerEngine();
        docker.Containers.Add(Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)));
        docker.Inspects["id-" + OldName] = Inspect(OldName) with { Aliases = ["wrong-alias"] };
        docker.Images[Image] = ImageId;
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var decision = await impl.CompareDesiredWithFactAsync(ct);

        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(1, 1, WorkerReconcileState.StartOne));
    }

    // N4: при actual == desired и отсутствии дрифта StartOneAsync не создаёт лишний контейнер.
    [Fact]
    public async Task StartOneAsync_DriftResolvedBetweenDecisionAndAction_NoExtraCreate()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [WorkerCountKeys.CountKey("s3worker")] = "1",
        });
        SeedSpecMaterial(gateway);
        var docker = new FakeS3WorkerDockerEngine();
        docker.Containers.Add(Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)));
        docker.Inspects["id-" + OldName] = Inspect(OldName);
        docker.Images[Image] = ImageId;
        var budget = new WorkerReconcileBudget();
        var impl = NewImplementer(gateway, docker, budget);

        var result = await impl.StartOneAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        docker.CreateCalls.Should().BeEmpty();
        docker.StartCalls.Should().BeEmpty();
        docker.StopCalls.Should().BeEmpty();
        docker.RemoveCalls.Should().BeEmpty();
        budget.IsConsumed("s3worker").Should().BeTrue();
    }

    [Fact]
    public async Task CompareDesiredWithFact_EtcdReadFailure_ReturnsDesiredUnknown_NoCreate()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            GetError = new ApplicationException("etcd unavailable"),
        };
        var docker = new FakeS3WorkerDockerEngine
        {
            Containers = [Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName))],
        };
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var decision = await impl.CompareDesiredWithFactAsync(ct);

        decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
        decision.Value.Should().Be(new WorkerReconcileDecision(0, 1, WorkerReconcileState.DesiredUnknown));
        (await impl.StartOneAsync(ct)).IsSuccess.Should().BeFalse();
        docker.CreateCalls.Should().BeEmpty();
        docker.StartCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task StartOneAsync_CreatesCanonicalContainerSpec_AndStartsIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [WorkerCountKeys.CountKey("s3worker")] = "1",
        });
        SeedSpecMaterial(gateway);
        var docker = new FakeS3WorkerDockerEngine();
        docker.Images[Image] = ImageId;
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var result = await impl.StartOneAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        docker.CreateCalls.Should().ContainSingle();
        var (spec, name) = docker.CreateCalls[0];
        name.Should().MatchRegex("^s3worker-[0-9a-f]{16}$");
        spec.Image.Should().Be(Image);
        spec.Ports.Should().BeEmpty();
        spec.Hostname.Should().Be(name);
        spec.NetworkAliases.Should().Equal(name);
        spec.Network.Should().Be(Network);
        spec.Env.Should().BeEquivalentTo(CanonicalEnv(name));
        spec.Env.Keys.Should().NotContain(k => k.Contains("SERVER", StringComparison.Ordinal));
        spec.Labels.Should().HaveCount(3);
        WorkerAttribution.IsAttributed(spec.Labels, "s3worker", name).Should().BeTrue();
        spec.Binds.Should().Equal(S3WorkerSpecBuilder.DockerSocketBind);
        spec.RestartPolicy.Should().Be("no");
        docker.StartCalls.Should().Equal(name);
    }

    [Fact]
    public async Task StartOneAsync_WritesBucketSettingPutIfAbsent_WithInstallationId()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedSpecMaterial(gateway);
        var docker = new FakeS3WorkerDockerEngine();
        docker.Images[Image] = ImageId;
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        (await impl.StartOneAsync(ct)).IsSuccess.Should().BeTrue();
        gateway.Store[SettingsKeys.S3WorkerBucket].Should().Be("etcd-ea29");

        // Повторное создание не перезаписывает уже прописанное имя бакета.
        gateway.Store[SettingsKeys.S3WorkerBucket] = "custom-bucket";
        (await NewImplementer(gateway, docker, new WorkerReconcileBudget()).StartOneAsync(ct))
            .IsSuccess.Should().BeTrue();
        gateway.Store[SettingsKeys.S3WorkerBucket].Should().Be("custom-bucket");
    }

    [Fact]
    public async Task StartOneAsync_WithoutEtcdNodeApiUrls_FailsWithoutCreate()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedSpecMaterial(gateway);
        gateway.Store.Remove(EtcdDomainKeys.ApiPrefix + "etcd-node-ea29-0000000000000001");
        gateway.Store.Remove(EtcdDomainKeys.ApiPrefix + "etcd-node-ea29-0000000000000002");
        var docker = new FakeS3WorkerDockerEngine();
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        (await impl.StartOneAsync(ct)).IsSuccess.Should().BeFalse();
        docker.CreateCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task StartOneAsync_MissingClientCert_ReturnsFailed_NoCreate()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedSpecMaterial(gateway);
        gateway.Store.Remove(EtcdDomainKeys.S3WorkerClientCertKey);
        var docker = new FakeS3WorkerDockerEngine();
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var result = await impl.StartOneAsync(ct);

        result.IsSuccess.Should().BeFalse();
        docker.CreateCalls.Should().BeEmpty();
        docker.StartCalls.Should().BeEmpty();

        gateway.Store[EtcdDomainKeys.S3WorkerClientCertKey] = "{broken-json";
        var broken = await NewImplementer(gateway, docker, new WorkerReconcileBudget()).StartOneAsync(ct);
        broken.IsSuccess.Should().BeFalse();
        docker.CreateCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task StartOneAsync_HalfPairBackupKeys_ReturnsFailed_NoCreate_NoSecretsInLog()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedSpecMaterial(gateway);
        gateway.Store.Remove(SettingsKeys.S3WorkerEtcdBackupSecretKey);
        var docker = new FakeS3WorkerDockerEngine();
        var logger = new CapturingLogger<S3WorkerImplementer>();
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget(), logger);

        var result = await impl.StartOneAsync(ct);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain(AccessKey);
        result.Error.Message.Should().NotContain(ClientCertPem);
        docker.CreateCalls.Should().BeEmpty();
        logger.Messages.Should().NotContain(m => m.Contains(AccessKey) || m.Contains(ClientKeyPem));
    }

    [Fact]
    public async Task StartOneAsync_BudgetAlreadyConsumed_ReturnsSuccess_NoDockerCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedSpecMaterial(gateway);
        var docker = new FakeS3WorkerDockerEngine();
        var budget = new WorkerReconcileBudget();
        budget.TryConsume("s3worker").Should().BeTrue();
        var impl = NewImplementer(gateway, docker, budget);

        var result = await impl.StartOneAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        docker.ListCalls.Should().BeEmpty();
        docker.InspectCalls.Should().BeEmpty();
        docker.CreateCalls.Should().BeEmpty();
        docker.StartCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task StopOneAsync_StopsRemoves_DeletesOnlyAttributedVolumesAndSelectedHeartbeat()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedHeartbeat(gateway, OldName, 999, false);
        SeedHeartbeat(gateway, SecondName, 999, false);

        var docker = new FakeS3WorkerDockerEngine
        {
            Containers =
            [
                Container(SecondName, WorkerAttribution.LabelsFor("s3worker", SecondName)),
                Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)),
                Container("foreign", null),
            ],
        };
        docker.Inspects["id-" + OldName] = Inspect(OldName, volumeMounts: ["vol-owned", "vol-foreign"]);
        docker.VolumeLabels["vol-owned"] = WorkerAttribution.LabelsFor("s3worker", OldName);
        docker.VolumeLabels["vol-foreign"] = new Dictionary<string, string>
        {
            [WorkerAttribution.ManagedKey] = "true",
            [WorkerAttribution.TypeKey] = "s3worker",
            [WorkerAttribution.InstanceKey] = "other-instance",
        };
        var budget = new WorkerReconcileBudget();
        var impl = NewImplementer(gateway, docker, budget);

        var result = await impl.StopOneAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        // Выбор детерминирован по имени Ordinal: OldName < SecondName.
        docker.StopCalls.Should().ContainSingle().Which.Should().Be((OldName, 10));
        docker.RemoveCalls.Should().ContainSingle().Which.Should().Be((OldName, true));
        docker.VolumeLabelCalls.Should().BeEquivalentTo(["vol-owned", "vol-foreign"]);
        docker.DeleteVolumeCalls.Should().Equal("vol-owned");
        docker.VolumeLabels.Should().ContainKey("vol-foreign");
        gateway.Store.Should().NotContainKey(WorkerCoordinationKeys.Heartbeat("s3worker", OldName));
        gateway.Store.Should().ContainKey(WorkerCoordinationKeys.Heartbeat("s3worker", SecondName));
        budget.IsConsumed("s3worker").Should().BeTrue();
    }

    [Fact]
    public async Task StopOneAsync_StopOrRemove404_ReturnsSuccess_AndDeletesHeartbeat()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedHeartbeat(gateway, OldName, 999, false);
        var docker = new FakeS3WorkerDockerEngine { StopRemove404 = true };
        docker.Containers.Add(Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)));
        docker.Inspects["id-" + OldName] = Inspect(OldName, volumeMounts: ["vol-gone"]);
        docker.VolumeLabels["vol-gone"] = WorkerAttribution.LabelsFor("s3worker", OldName);
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget());

        var result = await impl.StopOneAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        docker.StopCalls.Should().ContainSingle().Which.Name.Should().Be(OldName);
        docker.RemoveCalls.Should().ContainSingle().Which.Name.Should().Be(OldName);
        gateway.Store.Should().NotContainKey(WorkerCoordinationKeys.Heartbeat("s3worker", OldName));
    }

    // Внешнее удаление контейнера: StopOneAsync удаляет одну осиротевшую отметку
    // по свежему docker-факту, в рамках единственного списания бюджета на тик.
    [Fact]
    public async Task StopOneAsync_NoAttributedContainer_DeletesOneOrphanHeartbeat()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedHeartbeat(gateway, OldName, 999, false);
        SeedHeartbeat(gateway, SecondName, 999, false);
        var docker = new FakeS3WorkerDockerEngine();
        var budget = new WorkerReconcileBudget();
        var impl = NewImplementer(gateway, docker, budget);

        var first = await impl.StopOneAsync(ct);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        docker.StopCalls.Should().BeEmpty();
        docker.RemoveCalls.Should().BeEmpty();
        gateway.Store.Should().NotContainKey(WorkerCoordinationKeys.Heartbeat("s3worker", OldName));
        gateway.Store.Should().ContainKey(WorkerCoordinationKeys.Heartbeat("s3worker", SecondName));
        budget.IsConsumed("s3worker").Should().BeTrue();

        var second = await NewImplementer(gateway, docker, new WorkerReconcileBudget()).StopOneAsync(ct);
        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        gateway.Store.Should().NotContainKey(WorkerCoordinationKeys.Heartbeat("s3worker", SecondName));
    }

    [Fact]
    public async Task GetAddressAndStatusAsync_DerivesActiveStaleUnreachable_AndLeader()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedHeartbeat(gateway, "i-leader", 990, true);
        SeedHeartbeat(gateway, "i-active", 995, false);
        SeedHeartbeat(gateway, "i-stale", 930, false);
        SeedHeartbeat(gateway, "i-unreachable", 900, true);
        var impl = NewImplementer(gateway, new FakeS3WorkerDockerEngine(), new WorkerReconcileBudget());

        var result = await impl.GetAddressAndStatusAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var items = result.Value.ToDictionary(i => i.Instance, StringComparer.Ordinal);
        items.Should().HaveCount(4);
        items["i-leader"].Should().Be(new WorkerAddressStatusItem(
            "i-leader", "https://i-leader:8080", WorkerStatus.Active, true, 990));
        items["i-active"].Should().Be(new WorkerAddressStatusItem(
            "i-active", "https://i-active:8080", WorkerStatus.Active, false, 995));
        items["i-stale"].Should().Be(new WorkerAddressStatusItem(
            "i-stale", "https://i-stale:8080", WorkerStatus.Stale, false, 930));
        items["i-unreachable"].Should().Be(new WorkerAddressStatusItem(
            "i-unreachable", "https://i-unreachable:8080", WorkerStatus.Unreachable, false, 900));
    }

    [Fact]
    public async Task StopOneAsync_VolumeCleanupFailure_ContinuesOtherVolumesAndDeletesHeartbeat()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        SeedHeartbeat(gateway, OldName, 999, false);

        var docker = new FakeS3WorkerDockerEngine();
        docker.Containers.Add(Container(OldName, WorkerAttribution.LabelsFor("s3worker", OldName)));
        docker.Inspects["id-" + OldName] = Inspect(
            OldName, volumeMounts: ["vol-broken", "vol-ok", "vol-delete-fails"]);
        docker.VolumeLabels["vol-broken"] = WorkerAttribution.LabelsFor("s3worker", OldName);
        docker.VolumeLabels["vol-ok"] = WorkerAttribution.LabelsFor("s3worker", OldName);
        docker.VolumeLabels["vol-delete-fails"] = WorkerAttribution.LabelsFor("s3worker", OldName);
        docker.VolumeLabelFailures.Add("vol-broken");
        docker.DeleteVolumeFailures.Add("vol-delete-fails");
        var logger = new CapturingLogger<S3WorkerImplementer>();
        var impl = NewImplementer(gateway, docker, new WorkerReconcileBudget(), logger);

        var result = await impl.StopOneAsync(ct);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("vol-broken");
        docker.VolumeLabelCalls.Should().BeEquivalentTo(["vol-broken", "vol-ok", "vol-delete-fails"]);
        docker.DeleteVolumeCalls.Should().BeEquivalentTo(["vol-ok", "vol-delete-fails"]);
        docker.VolumeLabels.Should().NotContainKey("vol-ok");
        gateway.Store.Should().NotContainKey(WorkerCoordinationKeys.Heartbeat("s3worker", OldName));
    }
}

// Фейк Docker Engine: только методы, нужные имплементеру s3worker; прочие
// методы выбрасывают NotSupportedException (юниты не обращаются к ним).
internal sealed class FakeS3WorkerDockerEngine
    : IDockerEngine, IDockerVolumeInspector, IDockerImageInspector, DataCluster.EtcdNode.Core.Services.IManagedServiceDocker
{
    public List<DockerContainer> Containers { get; set; } = [];
    public Dictionary<string, DockerContainerInspect> Inspects { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, IReadOnlyDictionary<string, string>> VolumeLabels { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Images { get; } = new(StringComparer.Ordinal);
    public readonly List<(string NamePrefix, bool All)> ListCalls = [];
    public readonly List<string> InspectCalls = [];
    public readonly List<(ContainerSpec Spec, string Name)> CreateCalls = [];
    public readonly List<string> StartCalls = [];
    public readonly List<(string Name, int TimeoutSec)> StopCalls = [];
    public readonly List<(string Name, bool Force)> RemoveCalls = [];
    public readonly List<string> VolumeLabelCalls = [];
    public readonly List<string> DeleteVolumeCalls = [];
    public readonly List<string> ImageIdCalls = [];

    /// <summary>Имитация идемпотентного 404 на stop/remove (DockerEngine возвращает Success).</summary>
    public bool StopRemove404 { get; set; }

    /// <summary>Инъекция отказа инспекта/удаления конкретного тома (partial-failure чистки).</summary>
    public readonly HashSet<string> VolumeLabelFailures = new(StringComparer.Ordinal);
    public readonly HashSet<string> DeleteVolumeFailures = new(StringComparer.Ordinal);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct)
    {
        ListCalls.Add((namePrefix, all));
        IReadOnlyList<DockerContainer> found = Containers
            .Where(c => c.Names.Any(n => n.StartsWith(namePrefix, StringComparison.Ordinal)))
            .ToArray();
        return Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(found));
    }

    public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
    {
        InspectCalls.Add(id);
        return Task.FromResult(Inspects.TryGetValue(id, out var inspect)
            ? Result<DockerContainerInspect>.Success(inspect)
            : Result<DockerContainerInspect>.Failed(new ApplicationException($"docker inspect 404: {id}")));
    }

    public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
    {
        CreateCalls.Add((spec, name));
        Containers.Add(new DockerContainer("id-" + name, ["/" + name], "created", spec.Image, spec.Labels));
        return Task.FromResult(Result.Success());
    }

    public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
    {
        StartCalls.Add(idOrName);
        return Task.FromResult(Result.Success());
    }

    public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
    {
        StopCalls.Add((idOrName, timeoutSec));
        return Task.FromResult(Result.Success());
    }

    public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
    {
        RemoveCalls.Add((idOrName, force));
        if (!StopRemove404)
            Containers.RemoveAll(c => c.Names.Contains("/" + idOrName, StringComparer.Ordinal));
        return Task.FromResult(Result.Success());
    }

    public Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct)
    {
        ImageIdCalls.Add(image);
        return Task.FromResult(Result<string?>.Success(Images.TryGetValue(image, out var id) ? id : null));
    }

    public Task<Result<IReadOnlyDictionary<string, string>?>> GetVolumeLabelsAsync(string name, CancellationToken ct)
    {
        VolumeLabelCalls.Add(name);
        return Task.FromResult(VolumeLabelFailures.Contains(name)
            ? Result<IReadOnlyDictionary<string, string>?>.Failed(new ApplicationException($"docker volume inspect failed: {name}"))
            : Result<IReadOnlyDictionary<string, string>?>.Success(
                VolumeLabels.TryGetValue(name, out var labels) ? labels : null));
    }

    public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
    {
        DeleteVolumeCalls.Add(name);
        if (DeleteVolumeFailures.Contains(name))
            return Task.FromResult(Result.Failed(new ApplicationException($"docker volume delete failed: {name}")));
        VolumeLabels.Remove(name);
        return Task.FromResult(Result.Success());
    }

    private static Task<Result> Ns() => throw new NotSupportedException();
    private static Task<Result<T>> Ns<T>() => throw new NotSupportedException();

    public Task<Result> PingAsync(CancellationToken ct) => Ns();
    public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct) => Ns<DockerServerVersion>();
    public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct) => Ns<string>();
    public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct) => Ns();
    public Task<Result<string>> ExecAsync(string containerId, IReadOnlyList<string> cmd, CancellationToken ct) => Ns<string>();
    public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct) => Ns();
    public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct) => Ns();
    public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct) => Ns();
    public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct) => Ns();
    public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct) => Ns<bool>();
    public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct) => Ns<bool>();
    public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct) => Ns();
    public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<string>>();
    public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct) => Ns();
    public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct) => Ns<IReadOnlyList<DockerSwarmNode>>();
    public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct) => Ns();
    public Task<Result> RemoveServiceAsync(string name, CancellationToken ct) => Ns();
    public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<string>>();
    public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct) => Ns<IReadOnlyList<DockerService>>();
    public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct) => Ns<IReadOnlyList<DockerTask>>();
    public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct) => Ns<IReadOnlySet<(string Host, int Port)>>();
    public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
    public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct) => Ns<NodeLimits?>();
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
    public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct) => Ns<IReadOnlyDictionary<string, string>?>();
    public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
    public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct) => Ns<IReadOnlyList<string>?>();
    public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct) => Ns<DockerNodeEndpoint?>();
}
