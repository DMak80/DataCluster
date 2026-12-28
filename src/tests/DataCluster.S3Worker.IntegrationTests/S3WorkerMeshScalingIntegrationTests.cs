using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.IntegrationTests;

// Живые docker-сценарии этапа 11 (plan.md §4 Task 9): links/denylist, зонд F,
// добавление/демонтаж инстанса D/E, гварды масштаба, rolling-ротация H и
// валидация/CN-изоляция прикладных маршрутов. Каждый сценарий — своё
// GUID-окружение, own-only teardown, телеметрия до удаления, PreserveOnFailure.
public sealed class S3WorkerMeshScalingIntegrationTests
{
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

    private static async Task<HttpStatusCode> SendAsync(
        S3WorkerIntegrationEnvironment env, HttpMethod method, string path,
        string? body = null, string? certPem = null, string? keyPem = null,
        CancellationToken ct = default)
    {
        using var http = env.CreateWorkerHttpClient(certPem, keyPem);
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonBody(body);
        using var response = await http.SendAsync(request, ct);
        return response.StatusCode;
    }

    private static Task<HttpStatusCode> AdminAsync(
        S3WorkerIntegrationEnvironment env, HttpMethod method, string path,
        string? body = null, CancellationToken ct = default)
        => SendAsync(env, method, path, body, env.AdminCertPem, env.AdminKeyPem, ct);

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

    private static async Task CreateAndWaitAsync(
        S3WorkerIntegrationEnvironment env, string cluster,
        string[] instances, CancellationToken ct, int activeSeconds = 60)
    {
        var body = CreateBody(cluster, false,
            instances.Select(name => (name, "1", "1Gi", "10Gi")).ToArray());
        (await AdminAsync(env, HttpMethod.Post, "/api/s3/clusters", body, ct))
            .Should().Be(HttpStatusCode.Created);
        var expectedEndpoints = string.Join(",", instances
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => $"s3w-{cluster}-{n}:9000"));
        var expectedRaw = DomainJson.Canonical(expectedEndpoints);
        await WaitUntilAsync(async () =>
        {
            var config = Value(env, $"/s3/clusters/{cluster}/config");
            if (config.Length == 0) return false;
            var parsed = DomainValidation.TryParseConfig(config);
            return parsed.IsSuccess && parsed.Value.State is null
                   && Value(env, $"/s3/clusters/{cluster}/endpoints") == expectedRaw;
        }, activeSeconds, $"provisioning of {cluster} to Active", ct);
        foreach (var name in instances)
            await WaitUntilAsync(
                () => Task.FromResult(Value(env, $"/s3/clusters/{cluster}/nodes/{name}/state") == "\"RUNNING\""),
                30, $"node {cluster}/{name} state RUNNING", ct);
    }

    private static ConnectivityStatus Connectivity(S3WorkerIntegrationEnvironment env, string cluster)
    {
        var parsed = DomainValidation.TryParseConnectivity(Value(env, $"/s3/clusters/{cluster}/connectivity"));
        parsed.IsSuccess.Should().BeTrue("connectivity must be valid JSON");
        return parsed.Value;
    }

    private static SyncStatus Sync(S3WorkerIntegrationEnvironment env, string cluster)
    {
        var parsed = DomainValidation.TryParseSyncStatus(Value(env, $"/s3/clusters/{cluster}/sync"));
        parsed.IsSuccess.Should().BeTrue("sync must be valid JSON");
        return parsed.Value;
    }

    private static IReadOnlyList<string> Denylist(S3WorkerIntegrationEnvironment env, string cluster)
    {
        var raw = Value(env, $"/s3/clusters/{cluster}/denylist");
        if (raw.Length == 0) return [];
        var parsed = DomainValidation.TryParseDenylist(raw);
        parsed.IsSuccess.Should().BeTrue("denylist must be valid JSON array of names");
        return parsed.Value;
    }

    private static async Task<string> DockerInspectAsync(string format, string target, CancellationToken ct)
        => (await S3WorkerIntegrationEnvironment.DockerAsync(true, "inspect", "--format", format, target)).Trim();

    private static Task<string> DockerVolumeInspectAsync(string format, string target)
        => S3WorkerIntegrationEnvironment.DockerAsync(true, "volume", "inspect", "--format", format, target);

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

    private static long MetricCount(string metrics, string family, string result)
    {
        var pattern = $@"^{Regex.Escape(family)}\{{result=""{Regex.Escape(result)}""\}} (\d+)$";
        var match = Regex.Match(metrics, pattern, RegexOptions.Multiline);
        return match.Success ? long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
    }

    // Проверка факта target-записей root-подписью SigV4 изнутри GUID-сети
    // (общий зонд /tmp/datacluster-s3probe-build/src/Program.cs).
    private static async Task WaitAdminStatusAsync(
        S3WorkerIntegrationEnvironment env, string dns, ClusterSecrets secrets,
        string[] expected, CancellationToken ct, int seconds = 60)
    {
        var expectedSorted = expected.OrderBy(n => n, StringComparer.Ordinal).ToArray();
        var expectedLine = $"admin-status-ok:{string.Join(',', expectedSorted)}";
        var deadline = DateTimeOffset.UtcNow.AddSeconds(seconds);
        var last = new S3WorkerIntegrationEnvironment.ProbeResult(-1, "", "");
        while (DateTimeOffset.UtcNow < deadline)
        {
            last = await env.ProbeBucketsAsync(
                $"http://{dns}:9000", secrets.RootUser, secrets.RootPassword, [env.BucketName], ct,
                new S3WorkerIntegrationEnvironment.AdminStatusCheck(dns, expectedSorted));
            if (last.ExitCode == 0 && last.Stdout.Contains(expectedLine, StringComparison.Ordinal))
                return;
            await Task.Delay(1000, ct);
        }
        throw new TimeoutException(
            $"admin_status on {dns} did not reach [{string.Join(',', expectedSorted)}] within {seconds} s: "
            + $"exit={last.ExitCode} stdout={last.Stdout} stderr={last.Stderr}");
    }

    [Fact]
    public async Task Links_JoinCreatesTargetsAndSyncProbeReportsOk()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns1 = $"s3w-{cluster}-e1";
            var dns2 = $"s3w-{cluster}-e2";
            await CreateAndWaitAsync(env, cluster, ["e1", "e2"], ct);
            var secrets = S3WorkerIntegrationEnvironment.ParseCanonicalSecrets(
                Value(env, $"/s3/clusters/{cluster}/secrets"), cluster);

            (await AdminAsync(env, HttpMethod.Put, $"/api/s3/clusters/{cluster}/links",
                """{"links":[{"a":"e1","b":"e2"}]}""", ct))
                .Should().Be(HttpStatusCode.Accepted);
            Value(env, $"/s3/clusters/{cluster}/links")
                .Should().Be(DomainJson.Canonical(new[] { new LinkPair("e1", "e2") }));

            await WaitAdminStatusAsync(env, dns1, secrets, ["e2"], ct);
            await WaitAdminStatusAsync(env, dns2, secrets, ["e1"], ct);

            var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/sync-probe",
                null, ct)).Should().Be(HttpStatusCode.Accepted);
            await WaitUntilAsync(async () =>
            {
                var conn = Connectivity(env, cluster);
                var sync = Sync(env, cluster);
                return conn.State == ConnectivityStatus.StateOk
                       && conn.CheckedUnix >= before - 1
                       && sync.State == SyncStatus.StateSynced
                       && sync.CheckedUnix >= before - 1
                       && !env.Fake!.Settings.ContainsKey($"/s3worker/probes/{cluster}");
            }, 60, "on-demand sync probe OK/SYNCED and request deletion", ct);

            Connectivity(env, cluster).Links.Should().ContainKey("e1").WhoseValue
                .Should().ContainKey("e2").WhoseValue.Should().Be("ok");
            Connectivity(env, cluster).ProbeError.Should().BeNull();
            Sync(env, cluster).LastError.Should().BeNull();
            Sync(env, cluster).Pairs.Should().ContainSingle().Which
                .Should().Match<SyncPairDiff>(p => p.From == "e1" && p.To == "e2"
                                                  && p.Missing == 0 && p.Extra == 0);
            env.Fake!.JournalPhases(cluster).Should().Contain("probed");

            using var http = env.CreateWorkerHttpClient();
            var metrics = await http.GetStringAsync("/metrics", ct);
            metrics.Should().Contain("s3worker_mesh_operations_total")
                .And.Contain("s3worker_sync_probe_total");
            MetricCount(metrics, "s3worker_mesh_operations_total", "accepted")
                .Should().BeGreaterThan(0);
            MetricCount(metrics, "s3worker_sync_probe_total", "runs-ok")
                .Should().BeGreaterThan(0);
            MetricCount(metrics, "s3worker_sync_probe_total", "pairs-synced")
                .Should().BeGreaterThan(0);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Deny_IsolatesNodeAndRevokesDenylist()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns1 = $"s3w-{cluster}-e1";
            var dns2 = $"s3w-{cluster}-e2";
            await CreateAndWaitAsync(env, cluster, ["e1", "e2"], ct);
            var secrets = S3WorkerIntegrationEnvironment.ParseCanonicalSecrets(
                Value(env, $"/s3/clusters/{cluster}/secrets"), cluster);

            (await AdminAsync(env, HttpMethod.Put, $"/api/s3/clusters/{cluster}/links",
                """{"links":[{"a":"e1","b":"e2"}]}""", ct))
                .Should().Be(HttpStatusCode.Accepted);
            await WaitAdminStatusAsync(env, dns1, secrets, ["e2"], ct);
            await WaitAdminStatusAsync(env, dns2, secrets, ["e1"], ct);

            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes/e2/deny",
                null, ct)).Should().Be(HttpStatusCode.Accepted);
            Denylist(env, cluster).Should().Equal("e2");
            await WaitAdminStatusAsync(env, dns1, secrets, [], ct);
            await WaitAdminStatusAsync(env, dns2, secrets, [], ct);
            await WaitUntilAsync(async () =>
            {
                var conn = Connectivity(env, cluster);
                var sync = Sync(env, cluster);
                return conn.State == ConnectivityStatus.StateOk
                       && conn.Links is { Count: 0 }
                       && sync.State == SyncStatus.StateSynced
                       && sync.Pairs is { Count: 0 };
            }, 60, "denied node excluded from connectivity and sync", ct);

            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes/e2/allow",
                null, ct)).Should().Be(HttpStatusCode.Accepted);
            Denylist(env, cluster).Should().BeEmpty();
            await WaitAdminStatusAsync(env, dns1, secrets, ["e2"], ct);
            await WaitAdminStatusAsync(env, dns2, secrets, ["e1"], ct);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task AddNode_GrowsCompositionAndEndpoints()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            await CreateAndWaitAsync(env, cluster, ["e1"], ct);

            var body = """
                       {"name":"e2","placement":{"docker_host":"local"},
                        "resources":{"cpu":"1","mem":"1Gi","disk":"10Gi"}}
                       """;
            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes", body, ct))
                .Should().Be(HttpStatusCode.Created);
            Value(env, $"/s3/clusters/{cluster}/nodes/e2/state")
                .Should().Be(DomainJson.Canonical(ClusterConfig.StateNotInitialized));

            await WaitUntilAsync(
                () => Task.FromResult(Value(env, $"/s3/clusters/{cluster}/nodes/e2/state") == "\"RUNNING\""),
                60, "added node e2 RUNNING", ct);

            var ca = S3WorkerIntegrationEnvironment.ParseClusterCa(
                Value(env, $"/s3/clusters/{cluster}/pki/ca"), cluster);
            S3WorkerIntegrationEnvironment.ParseIssuedPki(
                Value(env, $"/s3/clusters/{cluster}/nodes/e2/pki"), "e2", ca)
                .Name.Should().Be("e2");
            Value(env, $"/s3/clusters/{cluster}/nodes/e2/placed_on").Should().Be("\"local\"");
            DomainValidation.TryParseResources(Value(env, $"/s3/clusters/{cluster}/nodes/e2/resources"))
                .Throw().Value.Should().Be(new NodeResources("1", "1Gi", "10Gi"));

            foreach (var name in new[] { "e1", "e2" })
            {
                (await DockerInspectAsync("{{.State.Running}}", $"s3w-{cluster}-{name}", ct))
                    .Should().Be("true", $"container for {name} must be running");
                (await DockerVolumeInspectAsync("{{.Name}}", $"s3w-{cluster}-{name}-data"))
                    .Trim().Should().Be($"s3w-{cluster}-{name}-data");
            }

            Value(env, $"/s3/clusters/{cluster}/endpoints").Should().Be(
                DomainJson.Canonical($"s3w-{cluster}-e1:9000,s3w-{cluster}-e2:9000"));
            DomainValidation.TryParseConfig(Value(env, $"/s3/clusters/{cluster}/config"))
                .Throw().Value.Nodes.Should().Be(2);
            env.Fake!.JournalPhases(cluster).Should().Contain("done");
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task RemoveNode_ShrinksCompositionAndCleansKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            await CreateAndWaitAsync(env, cluster, ["e1", "e2"], ct);
            var prefix = $"/s3/clusters/{cluster}/nodes/e2/";
            env.Fake!.Settings.Keys.Should().Contain(k => k.StartsWith(prefix, StringComparison.Ordinal));

            (await AdminAsync(env, HttpMethod.Delete, $"/api/s3/clusters/{cluster}/nodes/e2", null, ct))
                .Should().Be(HttpStatusCode.Accepted);
            await WaitUntilAsync(
                () => Task.FromResult(!env.Fake.Settings.Keys.Any(
                    k => k.StartsWith(prefix, StringComparison.Ordinal))),
                60, "removal of node e2 keys", ct);

            (await DockerInspectAsync("{{.Id}}", $"s3w-{cluster}-e2", ct)).Trim().Should().BeEmpty();
            (await DockerVolumeInspectAsync("{{.Id}}", $"s3w-{cluster}-e2-data"))
                .Trim().Should().BeEmpty();
            (await DockerInspectAsync("{{.State.Running}}", $"s3w-{cluster}-e1", ct))
                .Should().Be("true");

            var allocRaw = Value(env, PortAlloc.Key(cluster));
            var alloc = DomainValidation.TryParsePortAlloc(allocRaw);
            alloc.IsSuccess.Should().BeTrue("portalloc must remain valid");
            alloc.Value.Should().ContainKey("e1").And.NotContainKey("e2");
            Denylist(env, cluster).Should().NotContain("e2");
            Value(env, $"/s3/clusters/{cluster}/endpoints").Should().Be(
                DomainJson.Canonical($"s3w-{cluster}-e1:9000"));
            DomainValidation.TryParseConfig(Value(env, $"/s3/clusters/{cluster}/config"))
                .Throw().Value.Nodes.Should().Be(1);
            env.Fake.JournalPhases(cluster).Should().Contain("done");
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task ScalingGuards_LastNode409AndMaxNine409()
    {
        var ct = TestContext.Current.CancellationToken;
        // Гвард последнего инстанса: отдельное GUID-окружение.
        {
            await using var env = new S3WorkerIntegrationEnvironment();
            try
            {
                await env.InitializeAsync(ct);
                var cluster = env.ClusterName;
                await CreateAndWaitAsync(env, cluster, ["e1"], ct);
                (await AdminAsync(env, HttpMethod.Delete, $"/api/s3/clusters/{cluster}/nodes/e1", null, ct))
                    .Should().Be(HttpStatusCode.Conflict);
                Value(env, $"/s3/clusters/{cluster}/nodes/e1/state").Should().Be("\"RUNNING\"");
                (await DockerInspectAsync("{{.State.Running}}", $"s3w-{cluster}-e1", ct))
                    .Should().Be("true", "409 must happen before any destructive action");
            }
            catch
            {
                env.PreserveOnFailure = true;
                throw;
            }
        }

        // Гвард десятого инстанса: 9 заявок допустимы, 10-я → 409 без docker-объектов.
        {
            await using var env = new S3WorkerIntegrationEnvironment();
            try
            {
                await env.InitializeAsync(ct);
                var cluster = env.ClusterName;
                var names = Enumerable.Range(1, 9).Select(i => "e" + i.ToString(CultureInfo.InvariantCulture)).ToArray();
                await CreateAndWaitAsync(env, cluster, names, ct, activeSeconds: 90);
                (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes",
                    """{"name":"e10","placement":{"docker_host":"local"}}""", ct))
                    .Should().Be(HttpStatusCode.Conflict);
                env.Fake!.Settings.Keys.Should().NotContain(
                    k => k.StartsWith($"/s3/clusters/{cluster}/nodes/e10/", StringComparison.Ordinal));
                (await DockerInspectAsync("{{.Id}}", $"s3w-{cluster}-e10", ct)).Trim()
                    .Should().BeEmpty("10th instance must not create docker objects");
                (await DockerVolumeInspectAsync("{{.Id}}", $"s3w-{cluster}-e10-data"))
                    .Trim().Should().BeEmpty();
            }
            catch
            {
                env.PreserveOnFailure = true;
                throw;
            }
        }
    }

    [Fact]
    public async Task Rotation_ReissuesCredentialsAndRollingRecreates()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            await CreateAndWaitAsync(env, cluster, ["e1", "e2"], ct);

            var oldSecrets = S3WorkerIntegrationEnvironment.ParseCanonicalSecrets(
                Value(env, $"/s3/clusters/{cluster}/secrets"), cluster);
            var oldCa = Value(env, $"/s3/clusters/{cluster}/pki/ca");
            var oldOrch = Value(env, $"/s3/clusters/{cluster}/pki/orchestrator");
            var oldPki = new Dictionary<string, string>(StringComparer.Ordinal);
            var oldEnv = new Dictionary<string, string>(StringComparer.Ordinal);
            var oldVolumeIds = new Dictionary<string, string>(StringComparer.Ordinal);
            var oldContainerIds = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in new[] { "e1", "e2" })
            {
                var dns = $"s3w-{cluster}-{name}";
                var volume = dns + "-data";
                oldPki[name] = Value(env, $"/s3/clusters/{cluster}/nodes/{name}/pki");
                oldEnv[name] = await ContainerEnvAsync(dns);
                oldVolumeIds[name] = (await DockerVolumeInspectAsync("{{.Id}}", volume)).Trim();
                oldContainerIds[name] = (await DockerInspectAsync("{{.Id}}", dns, ct)).Trim();
                await S3WorkerIntegrationEnvironment.DockerAsync(false, "run", "--rm", "--network", "none",
                    "--entrypoint", "sh", "-v", $"{volume}:/data",
                    S3WorkerIntegrationEnvironment.OwnS3BaseImage,
                    "-c", "echo stage11-marker > /data/stage11-preserve-marker");
            }

            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/rotations", null, ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitUntilAsync(
                () => Task.FromResult(!env.Fake!.Settings.ContainsKey($"/s3worker/rotations/{cluster}")),
                60, "rotation request completion", ct);
            env.Fake!.JournalPhases(cluster).Should().Contain("reissued")
                .And.Contain("rotated-e1").And.Contain("rotated-e2").And.Contain("done");

            var newSecrets = S3WorkerIntegrationEnvironment.ParseCanonicalSecrets(
                Value(env, $"/s3/clusters/{cluster}/secrets"), cluster);
            newSecrets.RootUser.Should().Be(oldSecrets.RootUser);
            newSecrets.RootPassword.Should().NotBe(oldSecrets.RootPassword)
                .And.MatchRegex("^[A-Za-z0-9]{32}$");
            foreach (var keyName in new[] { "backups", "panel" })
            {
                var before = FindKey(oldSecrets, keyName);
                var after = FindKey(newSecrets, keyName);
                after.AccessKey.Should().NotBe(before.AccessKey).And.MatchRegex("^[A-Za-z0-9]{32}$");
                after.SecretKey.Should().NotBe(before.SecretKey).And.MatchRegex("^[A-Za-z0-9]{32}$");
                after.Policy.Should().Be(before.Policy);
            }

            foreach (var name in new[] { "e1", "e2" })
            {
                var dns = $"s3w-{cluster}-{name}";
                var volume = dns + "-data";
                await WaitUntilAsync(async () =>
                {
                    var id = (await DockerInspectAsync("{{.Id}}", dns, ct)).Trim();
                    return id.Length > 0 && id != oldContainerIds[name];
                }, 30, $"container {dns} recreated with new credentials", ct);
                (await DockerInspectAsync("{{.State.Running}}", dns, ct)).Should().Be("true");
                (await DockerVolumeInspectAsync("{{.Id}}", volume)).Trim().Should().Be(oldVolumeIds[name]);
                await S3WorkerIntegrationEnvironment.DockerAsync(false, "run", "--rm", "--network", "none",
                    "--entrypoint", "sh", "-v", $"{volume}:/data",
                    S3WorkerIntegrationEnvironment.OwnS3BaseImage,
                    "-c", "test -f /data/stage11-preserve-marker");

                var envNow = await ContainerEnvAsync(dns);
                envNow.Should().Contain($"OWNS3_ROOT_PASSWORD={newSecrets.RootPassword}")
                    .And.NotContain($"OWNS3_ROOT_PASSWORD={oldSecrets.RootPassword}");
                foreach (var keyName in new[] { "backups", "panel" })
                {
                    var after = FindKey(newSecrets, keyName);
                    var before = FindKey(oldSecrets, keyName);
                    envNow.Should().Contain(after.AccessKey).And.NotContain(before.AccessKey)
                        .And.NotContain(before.SecretKey);
                }
                Value(env, $"/s3/clusters/{cluster}/nodes/{name}/pki").Should().Be(oldPki[name],
                    "rolling rotation must reuse issued node PKI");
            }
            await WaitUntilAsync(() => Task.FromResult(
                new[] { "e1", "e2" }.All(n => Value(env, $"/s3/clusters/{cluster}/nodes/{n}/state") == "\"RUNNING\"")),
                30, "both nodes RUNNING after rotation", ct);
            Value(env, $"/s3/clusters/{cluster}/pki/ca").Should().Be(oldCa);
            Value(env, $"/s3/clusters/{cluster}/pki/orchestrator").Should().Be(oldOrch);

            using (var http = env.CreateWorkerHttpClient())
            {
                var healthz = await http.GetStringAsync("/healthz", ct);
                var metrics = await http.GetStringAsync("/metrics", ct);
                var workJournal = Value(env, ClusterClaims.WorkKey(cluster));
                AssertNoSecretLeaks("/healthz", healthz, oldSecrets);
                AssertNoSecretLeaks("/metrics", metrics, oldSecrets);
                AssertNoSecretLeaks("work journal", workJournal, oldSecrets);
                AssertNoSecretLeaks("/healthz (new)", healthz, newSecrets);
                AssertNoSecretLeaks("/metrics (new)", metrics, newSecrets);
                AssertNoSecretLeaks("work journal (new)", workJournal, newSecrets);
            }

            // После завершения rolling повторная заявка снова 201.
            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/rotations", null, ct))
                .Should().Be(HttpStatusCode.Created);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task SyncProbe_PeriodicAndOnDemandAndFailureDiagnostic()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            await CreateAndWaitAsync(env, cluster, ["e1", "e2"], ct);
            (await AdminAsync(env, HttpMethod.Put, $"/api/s3/clusters/{cluster}/links",
                """{"links":[{"a":"e1","b":"e2"}]}""", ct))
                .Should().Be(HttpStatusCode.Accepted);

            // Периодический зонд (SyncIntervalSec=2 в тестовом env) без заявки.
            await WaitUntilAsync(async () =>
            {
                var conn = Connectivity(env, cluster);
                var sync = Sync(env, cluster);
                return conn.State == ConnectivityStatus.StateOk
                       && conn.CheckedUnix > 0 && conn.ProbeError is null
                       && sync.State == SyncStatus.StateSynced
                       && sync.CheckedUnix > 0 && sync.LastError is null;
            }, 60, "periodic sync probe OK/SYNCED", ct);

            var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/sync-probe", null, ct))
                .Should().Be(HttpStatusCode.Accepted);
            await WaitUntilAsync(async () =>
                Connectivity(env, cluster).CheckedUnix >= before - 1
                && Sync(env, cluster).CheckedUnix >= before - 1
                && !env.Fake!.Settings.ContainsKey($"/s3worker/probes/{cluster}"),
                30, "on-demand probe request execution and deletion", ct);

            // Остановка e2 + отказ записи обеих половин зонда (точечный отказ канала 3
            // на ключе /sync, не блокирующий G и диагностику /connectivity): в существующий
            // ключ connectivity пишется probe_error с сохранением последнего достоверного
            // state/checked_unix, заявка живёт до успешного прохода.
            var goodConn = Connectivity(env, cluster);
            var goodSync = Sync(env, cluster);
            await S3WorkerIntegrationEnvironment.DockerAsync(false, "stop", "-t", "0", $"s3w-{cluster}-e2");
            env.Fake!.SetRejectWritePrefix($"/s3/clusters/{cluster}/sync");
            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/sync-probe", null, ct))
                .Should().Be(HttpStatusCode.Accepted);
            await WaitUntilAsync(() => Task.FromResult(
                env.Fake!.Settings.ContainsKey($"/s3worker/probes/{cluster}")
                && Connectivity(env, cluster).ProbeError is not null
                && env.Fake.JournalPhases(cluster).Contains("probe-failed")),
                60, "probe failure diagnostic with preserved aggregates", ct);

            Connectivity(env, cluster).State.Should().Be(goodConn.State);
            Connectivity(env, cluster).CheckedUnix.Should().Be(goodConn.CheckedUnix);
            Connectivity(env, cluster).ProbeError.Should().NotBeEmpty()
                .And.NotContain("BEGIN PRIVATE KEY");
            Sync(env, cluster).State.Should().Be(goodSync.State);
            Sync(env, cluster).CheckedUnix.Should().Be(goodSync.CheckedUnix);

            env.Fake.SetRejectWritePrefix(null);
            await S3WorkerIntegrationEnvironment.DockerAsync(false, "start", $"s3w-{cluster}-e2");
            await WaitUntilAsync(async () =>
            {
                var conn = Connectivity(env, cluster);
                var sync = Sync(env, cluster);
                return !env.Fake!.Settings.ContainsKey($"/s3worker/probes/{cluster}")
                       && conn.CheckedUnix > goodConn.CheckedUnix
                       && sync.CheckedUnix > goodSync.CheckedUnix
                       && conn.ProbeError is null && sync.LastError is null
                       && conn.State == ConnectivityStatus.StateOk
                       && sync.State == SyncStatus.StateSynced;
            }, 90, "recovery after restoring channel 3 writes and e2 container", ct);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Api_ValidationAndCnIsolation()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            await CreateAndWaitAsync(env, cluster, ["e1", "e2"], ct);
            var resourcesBefore = Value(env, $"/s3/clusters/{cluster}/nodes/e1/resources");

            // 400: битые links/resources/имя инстанса; домен не меняется.
            (await AdminAsync(env, HttpMethod.Put, $"/api/s3/clusters/{cluster}/links",
                """{"links":[{"a":"e1","b":"e1"}]}""", ct))
                .Should().Be(HttpStatusCode.BadRequest);
            (await AdminAsync(env, HttpMethod.Put, $"/api/s3/clusters/{cluster}/links",
                """{"links":[{"a":"e1","b":"unknown"}]}""", ct))
                .Should().Be(HttpStatusCode.BadRequest);
            (await AdminAsync(env, HttpMethod.Put, $"/api/s3/clusters/{cluster}/links",
                """[{"a":"e1","b":"e2"}]""", ct))
                .Should().Be(HttpStatusCode.BadRequest);
            (await AdminAsync(env, HttpMethod.Put, $"/api/s3/clusters/{cluster}/nodes/e1/resources",
                """{"cpu":"0","mem":"1Gi","disk":"10Gi"}""", ct))
                .Should().Be(HttpStatusCode.BadRequest);
            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes",
                """{"name":"BAD","placement":{"docker_host":"local"}}""", ct))
                .Should().Be(HttpStatusCode.BadRequest);
            Value(env, $"/s3/clusters/{cluster}/links").Should().BeEmpty();
            Value(env, $"/s3/clusters/{cluster}/nodes/e1/resources").Should().Be(resourcesBefore);
            env.Fake!.Settings.Keys.Should().NotContain(
                k => k.StartsWith($"/s3/clusters/{cluster}/nodes/BAD/", StringComparison.Ordinal));

            // 404: несуществующий кластер/инстанс.
            (await AdminAsync(env, HttpMethod.Put, "/api/s3/clusters/nosuchcluster/links",
                """{"links":[]}""", ct)).Should().Be(HttpStatusCode.NotFound);
            (await AdminAsync(env, HttpMethod.Delete, $"/api/s3/clusters/{cluster}/nodes/nosuchnode",
                null, ct)).Should().Be(HttpStatusCode.NotFound);
            (await AdminAsync(env, HttpMethod.Post, "/api/s3/clusters/nosuchcluster/rotations",
                null, ct)).Should().Be(HttpStatusCode.NotFound);
            (await AdminAsync(env, HttpMethod.Post, "/api/s3/clusters/nosuchcluster/sync-probe",
                null, ct)).Should().Be(HttpStatusCode.NotFound);

            // 409: коллизия имени инстанса.
            (await AdminAsync(env, HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes",
                """{"name":"e1","placement":{"docker_host":"local"}}""", ct))
                .Should().Be(HttpStatusCode.Conflict);

            // 401 без серта и 403 с чужим CN на всех новых маршрутах.
            (HttpMethod Method, string Path, string? Body)[] routes =
            [
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes", """{"name":"e3","placement":{"docker_host":"local"}}"""),
                (HttpMethod.Delete, $"/api/s3/clusters/{cluster}/nodes/e2", null),
                (HttpMethod.Put, $"/api/s3/clusters/{cluster}/nodes/e1/resources", """{"cpu":"2"}"""),
                (HttpMethod.Put, $"/api/s3/clusters/{cluster}/links", """{"links":[]}"""),
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes/e2/deny", null),
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes/e2/allow", null),
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/rotations", null),
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/sync-probe", null),
            ];
            foreach (var (method, path, body) in routes)
            {
                (await SendAsync(env, method, path, body, ct: ct))
                    .Should().Be(HttpStatusCode.Unauthorized, $"{method} {path} without client cert");
                (await SendAsync(env, method, path, body,
                    env.IntruderCertPem, env.IntruderKeyPem, ct))
                    .Should().Be(HttpStatusCode.Forbidden, $"{method} {path} with foreign CN");
            }
            using (var http = env.CreateWorkerHttpClient())
            {
                (await http.GetAsync("/healthz", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
                (await http.GetAsync("/metrics", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
            }
            env.Fake.DeniedCalls.Should().Be(0);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }
}
