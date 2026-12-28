using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.IntegrationTests;

// Живые docker-сценарии этапа 10 (plan.md §4 Task 6): реальные secrets,
// репликационное PKI, env инстансов, идемпотентные бакеты и спец-пара
// etcd-backup. Каждый сценарий — своё GUID-окружение, own-only зачистка,
// телеметрия до удаления, sidecar-зонд S3 изнутри GUID-сети.
public sealed class S3WorkerSecretsBucketsIntegrationTests
{
    private static HttpClient Admin(S3WorkerIntegrationEnvironment env)
        => env.CreateWorkerHttpClient(env.AdminCertPem, env.AdminKeyPem);

    private static string Value(S3WorkerIntegrationEnvironment env, string key)
        => env.Fake!.Settings.TryGetValue(key, out var value) ? value : "";

    private static StringContent JsonBody(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static string CreateBody(
        string cluster, bool etcdBackup,
        params (string Name, string Cpu, string Mem, string Disk)[] instances)
        => JsonSerializer.Serialize(new
        {
            name = cluster,
            platform = "owns3",
            etcdBackup,
            instances = instances.Select(i => new
            {
                name = i.Name,
                placement = new { docker_host = "local" },
                resources = new { cpu = i.Cpu, mem = i.Mem, disk = i.Disk },
            }).ToArray(),
        });

    private static async Task<HttpStatusCode> CreateAsync(
        S3WorkerIntegrationEnvironment env, string body, CancellationToken ct)
    {
        using var admin = Admin(env);
        using var response = await admin.PostAsync("/api/s3/clusters", JsonBody(body), ct);
        return response.StatusCode;
    }

    private static async Task WaitUntilAsync(
        Func<Task<bool>> predicate, int seconds, string description, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(seconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await predicate()) return;
            await Task.Delay(200, ct);
        }
        throw new TimeoutException($"{description} did not complete within {seconds} s");
    }

    private static async Task WaitActiveAsync(
        S3WorkerIntegrationEnvironment env, string cluster, string? expectedEndpoints, CancellationToken ct)
    {
        var expectedRaw = expectedEndpoints is null ? null : expectedEndpoints;
        await WaitUntilAsync(async () =>
        {
            var config = Value(env, $"/s3/clusters/{cluster}/config");
            if (config.Length == 0) return false;
            var parsed = DomainValidation.TryParseConfig(config);
            if (!parsed.IsSuccess || parsed.Value.State is not null) return false;
            if (expectedRaw is not null
                && Value(env, $"/s3/clusters/{cluster}/endpoints") != expectedRaw)
                return false;
            return true;
        }, 60, $"provisioning of {cluster} to Active", ct);
    }

    private static async Task<string> DockerInspectAsync(string format, string target)
        => (await S3WorkerIntegrationEnvironment.DockerAsync(true, "inspect", "--format", format, target)).Trim();

    private static async Task<string> DockerVolumeInspectAsync(string format, string target)
        => (await S3WorkerIntegrationEnvironment.DockerAsync(true, "volume", "inspect", "--format", format, target)).Trim();

    private static Task<string> ContainerEnvAsync(string dns)
        => S3WorkerIntegrationEnvironment.DockerAsync(
            true, "inspect", "--format", "{{range .Config.Env}}{{println .}}{{end}}", dns);

    private static ClusterAccessKey FindKey(ClusterSecrets secrets, string name)
        => secrets.AccessKeys!.Single(k => k.Name == name);

    private static void AssertNoSecretLeaks(
        string label, string body, ClusterSecrets secrets, ClusterIssuedPki? issued = null)
    {
        foreach (var value in new[]
                 {
                     secrets.RootPassword,
                     FindKey(secrets, "backups").AccessKey,
                     FindKey(secrets, "backups").SecretKey,
                     FindKey(secrets, "panel").AccessKey,
                     FindKey(secrets, "panel").SecretKey,
                 })
        {
            body.Contains(value, StringComparison.Ordinal)
                .Should().BeFalse($"{label} must not contain secret values");
        }
        if (issued is not null)
            body.Contains(issued.PrivateKeyPem, StringComparison.Ordinal)
                .Should().BeFalse($"{label} must not contain private key PEM");
        body.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal)
            .Should().BeFalse($"{label} must not contain private key PEM");
    }

    [Fact]
    public async Task Create_GeneratesCanonicalSecretsAndPki()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";
            (await CreateAsync(env, CreateBody(cluster, false, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, cluster, $"{dns}:9000", ct);
            await WaitUntilAsync(
                () => Task.FromResult(Value(env, $"/s3/clusters/{cluster}/nodes/e1/state") == "RUNNING"),
                30, "node state RUNNING", ct);

            var secrets = S3WorkerIntegrationEnvironment.ParseCanonicalSecrets(
                Value(env, $"/s3/clusters/{cluster}/secrets"), cluster);
            secrets.RootPassword.Should().MatchRegex("^[A-Za-z0-9]{32}$");
            var backups = FindKey(secrets, "backups");
            var panel = FindKey(secrets, "panel");
            backups.Policy.Should().Be("read-write");
            panel.Policy.Should().Be("read-only");
            backups.AccessKey.Should().MatchRegex("^[A-Za-z0-9]{32}$");
            backups.SecretKey.Should().MatchRegex("^[A-Za-z0-9]{32}$");
            panel.AccessKey.Should().MatchRegex("^[A-Za-z0-9]{32}$");
            panel.SecretKey.Should().MatchRegex("^[A-Za-z0-9]{32}$");

            var ca = S3WorkerIntegrationEnvironment.ParseClusterCa(
                Value(env, $"/s3/clusters/{cluster}/pki/ca"), cluster);
            var orchestrator = Value(env, $"/s3/clusters/{cluster}/pki/orchestrator");
            var nodePki = Value(env, $"/s3/clusters/{cluster}/nodes/e1/pki");
            var orchCert = S3WorkerIntegrationEnvironment.ParseIssuedPki(orchestrator, "orchestrator", ca);
            var nodeIssued = DomainValidation.TryParseIssuedPki(nodePki);
            nodeIssued.IsSuccess.Should().BeTrue("nodes/e1/pki must be valid");
            var nodeCert = S3WorkerIntegrationEnvironment.ParseIssuedPki(nodePki, "e1", ca);
            orchCert.PublicKeyPem.Should().NotBe(nodeCert.PublicKeyPem);

            // env контейнера инстанса полностью соответствует 04-security.md §3.
            var containerEnv = await ContainerEnvAsync(dns);
            containerEnv.Should().Contain("OWNS3_DATA_DIR=/data")
                .And.Contain($"OWNS3_REPLICATION_ADVERTISED_ENDPOINT=http://{dns}:9000")
                .And.Contain($"OWNS3_ROOT_USER={secrets.RootUser}")
                .And.Contain($"OWNS3_ROOT_PASSWORD={secrets.RootPassword}")
                .And.Contain($"OWNS3_ACCESS_KEYS__0__ACCESSKEY={backups.AccessKey}")
                .And.Contain($"OWNS3_ACCESS_KEYS__0__SECRETKEY={backups.SecretKey}")
                .And.Contain("OWNS3_ACCESS_KEYS__0__POLICY=read-write")
                .And.Contain($"OWNS3_ACCESS_KEYS__1__ACCESSKEY={panel.AccessKey}")
                .And.Contain($"OWNS3_ACCESS_KEYS__1__SECRETKEY={panel.SecretKey}")
                .And.Contain("OWNS3_ACCESS_KEYS__1__POLICY=read-only")
                .And.Contain($"OWNS3_REPLICATION_CERT={nodeIssued.Value.CertificateJson}")
                .And.Contain($"OWNS3_REPLICATION_PRIVATE_KEY={nodeIssued.Value.PrivateKeyPem}")
                .And.Contain($"OWNS3_REPLICATION_TRUST_CA={new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem).ToJson()}")
                .And.NotContain("OWNS3_REPLICATION_RECONCILE_INTERVAL_SECONDS=");

            // Ни в healthz/metrics, ни в journal воркера значения секретов и PEM не попадают.
            using var http = env.CreateWorkerHttpClient();
            var healthz = await http.GetStringAsync("/healthz", ct);
            var metrics = await http.GetStringAsync("/metrics", ct);
            var logs = await env.ContainerLogsAsync();
            var workJournal = Value(env, ClusterClaims.WorkKey(cluster));
            workJournal.Should().NotBeEmpty("work journal /s3worker/work/<C> must exist");
            AssertNoSecretLeaks("/healthz", healthz, secrets, nodeIssued.Value);
            AssertNoSecretLeaks("/metrics", metrics, secrets, nodeIssued.Value);
            AssertNoSecretLeaks("worker logs", logs, secrets, nodeIssued.Value);
            AssertNoSecretLeaks("work journal", workJournal, secrets, nodeIssued.Value);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Create_EnsuresPerInstallBucket()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";
            (await CreateAsync(env, CreateBody(cluster, false, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, cluster, $"{dns}:9000", ct);

            var secrets = S3WorkerIntegrationEnvironment.ParseCanonicalSecrets(
                Value(env, $"/s3/clusters/{cluster}/secrets"), cluster);
            var probe = await env.ProbeBucketsAsync(
                $"http://{dns}:9000", secrets.RootUser, secrets.RootPassword, [env.BucketName], ct);
            probe.ExitCode.Should().Be(0, $"probe stdout: {probe.Stdout}; stderr: {probe.Stderr}");
            probe.Stdout.Should().Contain($"buckets-ok:{env.BucketName}");
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Create_EtcdBackupClusterUsesSpecialPairAndEtcdBackupsBucket()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment
        {
            EtcdBackupSpecialAccessValue = "etcdbackup-access-sentinel",
            EtcdBackupSpecialSecretValue = "etcdbackup-secret-sentinel",
        };
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";
            (await CreateAsync(env, CreateBody(cluster, true, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, cluster, $"{dns}:9000", ct);
            await WaitUntilAsync(
                () => Task.FromResult(Value(env, $"/s3/clusters/{cluster}/nodes/e1/state") == "RUNNING"),
                30, "node state RUNNING", ct);

            // config / endpoints / secrets совместимы с EtcdBackupTargetResolver:
            // единственный etcd_backup=true, DNS:9000 и ключ backups specialized pair.
            using (var configDoc = JsonDocument.Parse(Value(env, $"/s3/clusters/{cluster}/config")))
                configDoc.RootElement.GetProperty("etcd_backup").GetBoolean().Should().BeTrue();
            Value(env, $"/s3/clusters/{cluster}/endpoints").Should().Be($"{dns}:9000");
            var secrets = S3WorkerIntegrationEnvironment.ParseCanonicalSecrets(
                Value(env, $"/s3/clusters/{cluster}/secrets"), cluster);
            var backups = FindKey(secrets, "backups");
            backups.AccessKey.Should().Be(env.EtcdBackupSpecialAccessValue);
            backups.SecretKey.Should().Be(env.EtcdBackupSpecialSecretValue);
            backups.Policy.Should().Be("read-write");
            var panel = FindKey(secrets, "panel");
            panel.AccessKey.Should().MatchRegex("^[A-Za-z0-9]{32}$")
                .And.NotBe(env.EtcdBackupSpecialAccessValue);
            panel.SecretKey.Should().MatchRegex("^[A-Za-z0-9]{32}$")
                .And.NotBe(env.EtcdBackupSpecialSecretValue);
            secrets.RootPassword.Should().MatchRegex("^[A-Za-z0-9]{32}$");

            var containerEnv = await ContainerEnvAsync(dns);
            containerEnv.Should()
                .Contain($"OWNS3_ACCESS_KEYS__0__ACCESSKEY={env.EtcdBackupSpecialAccessValue}")
                .And.Contain($"OWNS3_ACCESS_KEYS__0__SECRETKEY={env.EtcdBackupSpecialSecretValue}");

            var probe = await env.ProbeBucketsAsync(
                $"http://{dns}:9000", secrets.RootUser, secrets.RootPassword,
                [env.BucketName, EtcdSnapshotBucket.Name], ct);
            probe.ExitCode.Should().Be(0, $"probe stdout: {probe.Stdout}; stderr: {probe.Stderr}");
            probe.Stdout.Should().Contain($"buckets-ok:{env.BucketName},{EtcdSnapshotBucket.Name}");
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Create_EtcdBackupWithoutSpecialPair_422()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment { EnableEtcdBackupSpecialPair = false };
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            (await CreateAsync(env, CreateBody(cluster, true, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.UnprocessableEntity);
            env.Fake!.Settings.Should().NotContainKey($"/s3/clusters/{cluster}/config");
            env.Fake.Settings.Should().NotContainKey($"/s3/clusters/{cluster}/secrets");

            // Отказ заявки не роняет воркер: /healthz остаётся открытым.
            using var http = env.CreateWorkerHttpClient();
            (await http.GetAsync("/healthz", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Create_SecondEtcdBackupCluster_409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var first = env.ClusterName;
            var dns = $"s3w-{first}-e1";
            (await CreateAsync(env, CreateBody(first, true, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, first, $"{dns}:9000", ct);
            var secretsRaw = Value(env, $"/s3/clusters/{first}/secrets");

            var second = "s" + env.RunTag;
            (await CreateAsync(env, CreateBody(second, true, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Conflict);
            env.Fake!.Settings.Should().NotContainKey($"/s3/clusters/{second}/config");
            env.Fake.Settings.Should().NotContainKey($"/s3/clusters/{second}/secrets");
            Value(env, $"/s3/clusters/{first}/secrets").Should().Be(secretsRaw);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Startup_HalfEtcdBackupSpecialPair_FailFast()
    {
        var ct = TestContext.Current.CancellationToken;
        var sentinel = "half-pair-secret-sentinel-7f3a91";
        await using var env = new S3WorkerIntegrationEnvironment
        {
            HalfEtcdBackupSpecialPair = "access",
            EtcdBackupSpecialAccessValue = sentinel,
        };
        try
        {
            await env.InitializeAsync(ct);
            await env.WaitContainerExitAsync(30, ct);
            var logs = await env.ContainerLogsAsync();
            logs.Should().Contain("S3W_ETCD_BACKUP_* half pair is not allowed");
            logs.Contains(sentinel, StringComparison.Ordinal)
                .Should().BeFalse("fail-fast diagnostic must not contain special pair values");
            (await S3WorkerIntegrationEnvironment.DockerAsync(true, "port", env.ContainerName, "8080/tcp"))
                .Trim().Should().BeEmpty("worker must not bind :8080 on half special pair");
            env.Fake!.Settings.Keys.Should().ContainSingle().Which.Should().Be("/settings/s3worker/bucket",
                "до валидации полупары воркер не пишет настройки, в фейке только засеянный EtcdNode ключ бакета");
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Supervise_RecreatesWithSameSecretsAndPki()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";
            var volume = dns + "-data";
            (await CreateAsync(env, CreateBody(cluster, false, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, cluster, $"{dns}:9000", ct);
            var stateKey = $"/s3/clusters/{cluster}/nodes/e1/state";
            await WaitUntilAsync(
                () => Task.FromResult(Value(env, stateKey) == "RUNNING"),
                30, "node state RUNNING before removal", ct);

            var secretsKey = $"/s3/clusters/{cluster}/secrets";
            var caKey = $"/s3/clusters/{cluster}/pki/ca";
            var orchKey = $"/s3/clusters/{cluster}/pki/orchestrator";
            var nodePkiKey = $"/s3/clusters/{cluster}/nodes/e1/pki";
            var secretsRaw = Value(env, secretsKey);
            var caRaw = Value(env, caKey);
            var orchRaw = Value(env, orchKey);
            var nodePkiRaw = Value(env, nodePkiKey);
            var oldContainerId = await DockerInspectAsync("{{.Id}}", dns);
            var volumeId = await DockerVolumeInspectAsync("{{.Id}}", volume);
            var oldEnv = await ContainerEnvAsync(dns);

            await S3WorkerIntegrationEnvironment.DockerAsync(false, "run", "--rm", "--network", "none", "--entrypoint", "sh",
                "-v", $"{volume}:/data", S3WorkerIntegrationEnvironment.OwnS3BaseImage,
                "-c", "echo stage10-marker > /data/stage10-preserve-marker");
            await S3WorkerIntegrationEnvironment.DockerAsync(false, "rm", "-f", dns);

            await WaitUntilAsync(async () =>
            {
                var raw = await S3WorkerIntegrationEnvironment.DockerAsync(true, "inspect", "--format", "{{.Id}}", dns);
                return raw.Trim().Length > 0 && raw.Trim() != oldContainerId;
            }, 60, "worker recreates instance with preserved secrets and PKI", ct);

            (await DockerInspectAsync("{{.Id}}", dns)).Should().NotBe(oldContainerId);
            (await DockerInspectAsync("{{.State.Running}}", dns)).Should().Be("true");
            (await DockerVolumeInspectAsync("{{.Id}}", volume)).Should().Be(volumeId);
            await S3WorkerIntegrationEnvironment.DockerAsync(false, "run", "--rm", "--network", "none", "--entrypoint", "sh",
                "-v", $"{volume}:/data", S3WorkerIntegrationEnvironment.OwnS3BaseImage,
                "-c", "test -f /data/stage10-preserve-marker");
            Value(env, secretsKey).Should().Be(secretsRaw);
            Value(env, caKey).Should().Be(caRaw);
            Value(env, orchKey).Should().Be(orchRaw);
            Value(env, nodePkiKey).Should().Be(nodePkiRaw);
            (await ContainerEnvAsync(dns)).Should().Be(oldEnv,
                "recreated instance must receive the exact same canonical env");
            env.Fake!.JournalPhases(cluster).Should().Contain("recreating-e1");
            await WaitUntilAsync(
                () => Task.FromResult(Value(env, stateKey) == "RUNNING"),
                30, "worker promotes recreated node to RUNNING", ct);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Delete_CleansSecretsAndPkiKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";
            (await CreateAsync(env, CreateBody(cluster, false, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, cluster, $"{dns}:9000", ct);

            var secretsKey = $"/s3/clusters/{cluster}/secrets";
            var caKey = $"/s3/clusters/{cluster}/pki/ca";
            var orchKey = $"/s3/clusters/{cluster}/pki/orchestrator";
            var nodePkiKey = $"/s3/clusters/{cluster}/nodes/e1/pki";
            var configKey = $"/s3/clusters/{cluster}/config";
            // Имя чужого кластера не пересекается по префиксу с <C>:
            // claim/work чужого кластера пересоздаются тиком и не должны попадать
            // под точные префиксы удаления /s3worker/claims/<C>, /s3worker/work/<C>.
            var foreignKey = $"/s3/clusters/x{env.RunTag}/config";
            using (var fake = env.CreateFakeClient(env.ClientCertPem, env.ClientKeyPem))
            {
                (await SettingsClient.WriteBatchAsync(fake, env.Fake!.LocalUrl,
                    [(foreignKey, """{"nodes":0}""")], ct)).Throw().Value.Should().Be(1);
            }
            foreach (var key in new[] { secretsKey, caKey, orchKey, nodePkiKey, configKey })
                env.Fake.Settings.Should().ContainKey(key, $"key {key} must exist before DELETE");

            using (var admin = Admin(env))
            {
                using var response = await admin.DeleteAsync($"/api/s3/clusters/{cluster}", ct);
                response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            }
            await WaitUntilAsync(
                () => Task.FromResult(!env.Fake.Settings.ContainsKey(configKey)),
                60, "exact prefixes deletion", ct);

            foreach (var key in new[] { secretsKey, caKey, orchKey, nodePkiKey, configKey })
                env.Fake.Settings.Should().NotContainKey(key, $"key {key} must be removed by X3");
            foreach (var exact in DeprovisioningProcess.DeletePrefixes(cluster))
                env.Fake.Settings.Keys.Should().NotContain(k => k.StartsWith(exact, StringComparison.Ordinal), exact);
            env.Fake.Settings.Should().ContainKey(foreignKey, "foreign cluster must not be touched");
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "ps", "-aq", "--filter", $"name=^{dns}$")).Trim().Should().BeEmpty();
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "volume", "ls", "-q", "--filter", $"name=^{dns}-data$")).Trim().Should().BeEmpty();
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }
}
