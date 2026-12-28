using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Идемпотентное создание бакетов инстанса (arch/s3worker/02-cluster-lifecycle.md §5,
// arch/s3-clusters/05-platform.md §2, arch/s3worker/processes/a-provisioning.md P3).
// Юниты работают через инъецируемую фабрику IBucketClient без Docker.
public sealed class BucketProvisionerTests
{
    private const string Cluster = "demo";
    private const string Dns = "s3w-demo-east1";
    private const string PerInstallBucket = "dc-per-install";
    private const string RootUser = "s3w-demo-root";
    private const string RootPassword = "ROOT_PASSWORD_SENTINEL_0123456789012345";

    private static readonly ClusterSecrets Secrets = new(
        RootUser, RootPassword,
        [
            new ClusterAccessKey("backups", "BACKUP_ACCESS_SENTINEL_0123456789012",
                "BACKUP_SECRET_SENTINEL_01234567890123", "read-write"),
            new ClusterAccessKey("panel", "PANEL_ACCESS_SENTINEL_012345678901234",
                "PANEL_SECRET_SENTINEL_012345678901235", "read-only"),
        ]);

    private sealed class FakeBucketClient : IBucketClient
    {
        public bool Exists { get; set; }
        public Func<CancellationToken, ValueTask>? OnCreate { get; set; }
        public int ExistsCount { get; private set; }
        public int CreateCount { get; private set; }

        public ValueTask<bool> ExistsAsync(CancellationToken ct)
        {
            ExistsCount++;
            return ValueTask.FromResult(Exists);
        }

        public ValueTask CreateAsync(CancellationToken ct)
        {
            CreateCount++;
            return OnCreate is null ? ValueTask.CompletedTask : OnCreate(ct);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Factory
    {
        private readonly Dictionary<string, FakeBucketClient> _clients = new(StringComparer.Ordinal);
        public List<(string Endpoint, string AccessKey, string SecretKey, string Bucket)> Calls { get; } = [];
        public Func<string, FakeBucketClient> ClientFor { get; set; } = _ => new FakeBucketClient();
        public Func<string, string, string, string, IBucketClient> Create => (endpoint, access, secret, bucket) =>
        {
            Calls.Add((endpoint, access, secret, bucket));
            if (!_clients.TryGetValue(bucket, out var client))
                _clients[bucket] = client = ClientFor(bucket);
            return client;
        };

        public FakeBucketClient Client(string bucket) => _clients[bucket];
    }

    private static BucketProvisioner NewProvisioner(
        Factory factory, string bucket = PerInstallBucket)
        => new(bucket, factory.Create);

    private static ValueTask<Result> EnsureAsync(
        BucketProvisioner provisioner, bool etcdBackup)
        => provisioner.EnsureAsync(Cluster, Dns, Secrets, etcdBackup, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Buckets_DefaultIsPerInstallOnly()
    {
        var factory = new Factory();
        var provisioner = NewProvisioner(factory);

        (await EnsureAsync(provisioner, etcdBackup: false)).Throw();

        factory.Calls.Select(c => c.Bucket).Should().Equal(PerInstallBucket);
        factory.Client(PerInstallBucket).CreateCount.Should().Be(1);
    }

    [Fact]
    public async Task Buckets_EtcdBackupAddsFixedEtcdBackups()
    {
        var factory = new Factory();
        var provisioner = NewProvisioner(factory);

        (await EnsureAsync(provisioner, etcdBackup: true)).Throw();

        factory.Calls.Select(c => c.Bucket).Should().Equal(PerInstallBucket, EtcdSnapshotBucket.Name);
        EtcdSnapshotBucket.Name.Should().Be("etcd-backups");
        factory.Client(PerInstallBucket).CreateCount.Should().Be(1);
        factory.Client(EtcdSnapshotBucket.Name).CreateCount.Should().Be(1);
    }

    [Fact]
    public async Task Buckets_ExistsSkipsCreate()
    {
        var factory = new Factory
        {
            ClientFor = _ => new FakeBucketClient { Exists = true },
        };
        var provisioner = NewProvisioner(factory);

        (await EnsureAsync(provisioner, etcdBackup: true)).Throw();

        factory.Calls.Should().HaveCount(2);
        foreach (var call in factory.Calls)
        {
            var client = factory.Client(call.Bucket);
            client.ExistsCount.Should().Be(1);
            client.CreateCount.Should().Be(0);
        }
    }

    [Fact]
    public async Task Buckets_AlreadyOwnedByYouIsSuccess()
    {
        var codes = new[] { "BucketAlreadyOwnedByYou", "BucketAlreadyExists" };
        foreach (var code in codes)
        {
            var factory = new Factory
            {
                ClientFor = _ => new FakeBucketClient
                {
                    OnCreate = _ => throw new BucketAlreadyOwnedException(code),
                },
            };
            var provisioner = NewProvisioner(factory);

            (await EnsureAsync(provisioner, etcdBackup: true)).Throw();
            factory.Calls.Should().HaveCount(2);
            factory.Client(PerInstallBucket).CreateCount.Should().Be(1);
        }
    }

    [Fact]
    public async Task Buckets_UsesRootCredentialsAndDns9000()
    {
        var factory = new Factory();
        var provisioner = NewProvisioner(factory);

        (await EnsureAsync(provisioner, etcdBackup: false)).Throw();
        var call = factory.Calls.Should().ContainSingle().Which;
        call.Endpoint.Should().Be($"http://{Dns}:9000");
        call.AccessKey.Should().Be(RootUser);
        call.SecretKey.Should().Be(RootPassword);
        call.Bucket.Should().Be(PerInstallBucket);

        // Отказ S3-грани (таймаут/сеть) → Failed без кредов в диагностике.
        var failing = new Factory
        {
            ClientFor = _ => new FakeBucketClient
            {
                OnCreate = _ => throw new TimeoutException($"request failed for {RootPassword}"),
            },
        };
        var result = await EnsureAsync(NewProvisioner(failing), etcdBackup: false);
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain(PerInstallBucket)
            .And.NotContain(RootUser)
            .And.NotContain(RootPassword)
            .And.NotContain("BACKUP_SECRET_SENTINEL");
    }

    [Fact]
    public void Buckets_InvalidPerInstallNameFailsFast()
    {
        string[] invalid = ["", "ab", "AB", "-abc", "abc-", "a_b", new string('a', 64), "abc\n"];
        foreach (var name in invalid)
        {
            var act = () => new BucketProvisioner(name);
            act.Should().Throw<ArgumentException>();
        }

        var shortest = () => new BucketProvisioner("abc");
        var longest = () => new BucketProvisioner(new string('a', 63));
        shortest.Should().NotThrow();
        longest.Should().NotThrow();
    }
}
