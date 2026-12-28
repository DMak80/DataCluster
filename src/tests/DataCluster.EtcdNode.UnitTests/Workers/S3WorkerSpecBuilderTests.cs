using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Чистое построение спецификации контейнера s3worker
// (arch/etcdnode/11-workers.md §2/§3/§5, arch/etcdnode/09-api-sections.md §5,
// spec.md §5.3, §6.2).
public class S3WorkerSpecBuilderTests
{
    private const string Tag = "feat-s3worker";
    private const string Network = "datacluster-contour";
    private const string AccessKey = "it-ak-value";
    private const string SecretKey = "it-sk-value";
    private const string ClientCertPem = "CLIENT-CERT-PEM";
    private const string ClientKeyPem = "CLIENT-KEY-PEM";
    private const string ClientCaPem = "CLIENT-CA-PEM";
    private const string EtcdNodes = "https://etcd-node-ea29-0000000000000001:8080;https://etcd-node-ea29-0000000000000002:8080";

    private static S3WorkerContainerSpec Build(
        string imageTag = Tag,
        string network = Network,
        string accessKey = AccessKey,
        string secretKey = SecretKey,
        string clientCertPem = ClientCertPem,
        string clientKeyPem = ClientKeyPem,
        string clientCaPem = ClientCaPem,
        string etcdNodes = EtcdNodes,
        Func<string, bool>? nameExists = null)
        => S3WorkerSpecBuilder.Build(
            imageTag, network, accessKey, secretKey,
            clientCertPem, clientKeyPem, clientCaPem, etcdNodes, nameExists);

    [Fact]
    public void Build_GeneratesSixteenLowerHexName_AndHostnameEqualsName()
    {
        var spec = Build();

        spec.Name.Should().MatchRegex("^s3worker-[0-9a-f]{16}$");
        spec.Hostname.Should().Be(spec.Name);
    }

    [Fact]
    public void Build_TwentyCalls_ProduceTwentyDistinctNames()
    {
        var names = Enumerable.Range(0, 20).Select(_ => Build().Name).ToArray();

        names.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Build_WhenNameExists_RetriesWithNewSuffix()
    {
        var generated = new List<string>();
        var spec = Build(nameExists: name =>
        {
            generated.Add(name);
            return generated.Count < 3;
        });

        generated.Should().HaveCount(3);
        generated.Should().OnlyHaveUniqueItems();
        spec.Name.Should().Be(generated[2]);
        spec.Hostname.Should().Be(spec.Name);
    }

    [Fact]
    public void Build_SixteenCollisions_ThrowsWithoutLeakingSecrets()
    {
        var attempts = 0;
        var act = () => Build(nameExists: _ =>
        {
            attempts++;
            return true;
        });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("s3worker name generation exhausted")
            .Where(e => !e.Message.Contains(AccessKey) && !e.Message.Contains(SecretKey)
                        && !e.Message.Contains(ClientCertPem) && !e.Message.Contains(ClientKeyPem));
        attempts.Should().Be(16);
    }

    [Fact]
    public void ResolveImage_UsesValidBranchTag_AndRejectsEmptyOrInvalidWithoutDevFallback()
    {
        S3WorkerSpecBuilder.ImageRepository.Should().Be("datacluster/s3worker");
        S3WorkerSpecBuilder.ResolveImage(Tag).Should().Be("datacluster/s3worker:" + Tag);
        Build().Image.Should().Be("datacluster/s3worker:" + Tag);

        string[] invalid = ["", " ", "dev:extra", "-bad", ".bad", "bad/tag", new string('a', 129)];
        foreach (var tag in invalid)
        {
            var act = () => S3WorkerSpecBuilder.ResolveImage(tag);
            act.Should().Throw<InvalidOperationException>()
                .WithMessage("DC_IMAGE_TAG is required")
                .Where(e => !e.Message.Contains(":dev"));
        }
    }

    [Fact]
    public void Build_SetsRequestedNetwork_AndRejectsEmptyNetwork()
    {
        Build().Network.Should().Be(Network);

        var act = () => Build(network: "");
        act.Should().Throw<ArgumentException>()
            .Where(e => !e.Message.Contains(AccessKey) && !e.Message.Contains(SecretKey));
    }

    [Fact]
    public void Build_EnvContainsExactlyEightCanonicalKeysWithExactValues()
    {
        var spec = Build();

        spec.Env.Should().HaveCount(8);
        spec.Env.Should().BeEquivalentTo(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["S3WORKER_API__TLS__CLIENT_CERT"] = ClientCertPem,
            ["S3WORKER_API__TLS__CLIENT_KEY"] = ClientKeyPem,
            ["S3WORKER_API__TLS__CLIENT_CA_PEM"] = ClientCaPem,
            ["S3W_ETCD_BACKUP_ACCESSKEY"] = AccessKey,
            ["S3W_ETCD_BACKUP_SECRETKEY"] = SecretKey,
            ["S3WORKER_API__ETCD_NODES"] = EtcdNodes,
            ["S3WORKER_API__INSTANCE"] = spec.Name,
            ["S3WORKER_API__ADVERTISE_URL"] = $"https://{spec.Name}:8080",
        });
        SettingsKeys.S3WorkerEtcdBackupAccessKey.Should().Be("/settings/s3worker/etcd-backup/accesskey");
        SettingsKeys.S3WorkerEtcdBackupSecretKey.Should().Be("/settings/s3worker/etcd-backup/secretkey");
        EtcdDomainKeys.S3WorkerClientCertKey.Should().Be("/workers/api_tls/clients/s3worker");
    }

    [Fact]
    public void Build_RequiresCurrentEtcdNodeUrls_WithoutSeedFallback()
    {
        foreach (var invalid in new[] { "", " ", "http://etcd-seed:8080", "https://etcd-seed:8080;bad" })
        {
            var act = () => Build(etcdNodes: invalid);
            act.Should().Throw<InvalidOperationException>()
                .WithMessage("current EtcdNode API URLs are required")
                .Where(e => !e.Message.Contains(AccessKey) && !e.Message.Contains(ClientKeyPem));
        }
    }

    [Fact]
    public void Build_DoesNotInjectServerCertificateIntoEnv()
    {
        var spec = Build();

        spec.Env.Keys.Should().NotContain(k => k.Contains("SERVER", StringComparison.Ordinal));
        spec.Env.Keys.Should().NotContain(k => k.Contains("CA_KEY", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_HalfPairOfBackupKeys_FailsFastBeforeNameGeneration_WithoutSecretsInMessage()
    {
        var nameRequested = false;
        Func<string, bool> nameExists = _ =>
        {
            nameRequested = true;
            return false;
        };

        var emptyAccess = () => Build(accessKey: "", secretKey: SecretKey, nameExists: nameExists);
        var emptySecret = () => Build(accessKey: AccessKey, secretKey: "", nameExists: nameExists);

        emptyAccess.Should().Throw<InvalidOperationException>()
            .WithMessage("S3W_ETCD_BACKUP pair is incomplete")
            .Where(e => !e.Message.Contains(AccessKey) && !e.Message.Contains(SecretKey));
        emptySecret.Should().Throw<InvalidOperationException>()
            .WithMessage("S3W_ETCD_BACKUP pair is incomplete")
            .Where(e => !e.Message.Contains(AccessKey) && !e.Message.Contains(SecretKey));
        nameRequested.Should().BeFalse();
    }

    [Fact]
    public void Build_IncompleteClientCertMaterial_FailsFastWithoutSecretsInMessage()
    {
        var act = () => Build(clientCaPem: "");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("s3worker client cert material is incomplete")
            .Where(e => !e.Message.Contains(ClientCertPem) && !e.Message.Contains(ClientKeyPem)
                        && !e.Message.Contains(AccessKey) && !e.Message.Contains(SecretKey));

        var certAndKey = () => Build(clientCertPem: "", clientKeyPem: "");
        certAndKey.Should().Throw<InvalidOperationException>()
            .WithMessage("s3worker client cert material is incomplete");
    }

    [Fact]
    public void Build_LabelsContainExactlyThreeAttributionLabels()
    {
        var spec = Build();

        spec.Labels.Should().HaveCount(3);
        WorkerAttribution.IsAttributed(spec.Labels, "s3worker", spec.Name).Should().BeTrue();
        spec.Labels.Should().NotContainKey(WorkerAttribution.LegacyEtcdNodeKey);
    }

    [Fact]
    public void Build_BindsDockerSocket_AndSetsExplicitNoRestartPolicy()
    {
        var spec = Build();

        spec.Binds.Should().Equal(S3WorkerSpecBuilder.DockerSocketBind);
        spec.Binds.Should().Equal("/var/run/docker.sock:/var/run/docker.sock");
        spec.RestartPolicy.Should().Be("no");
    }
}
