using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.IntegrationTests;

// Живые docker-сценарии жизненного цикла кластера этапа 10 (plan.md §4 Task 6):
// GUID-изоляция, own-only зачистка, телеметрия, канал 3 через in-process EtcdNode.
public sealed class S3WorkerLifecycleIntegrationTests
{
    private static HttpClient Admin(S3WorkerIntegrationEnvironment env)
        => env.CreateWorkerHttpClient(env.AdminCertPem, env.AdminKeyPem);

    private static string CreateBody(
        string cluster, params (string Name, string Cpu, string Mem, string Disk)[] instances)
        => JsonSerializer.Serialize(new
        {
            name = cluster,
            platform = "owns3",
            instances = instances.Select(i => new
            {
                name = i.Name,
                placement = new { docker_host = "local" },
                resources = new { cpu = i.Cpu, mem = i.Mem, disk = i.Disk },
            }).ToArray(),
        });

    private static StringContent JsonBody(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static string Value(S3WorkerIntegrationEnvironment env, string key)
        => env.Fake!.Settings.TryGetValue(key, out var value) ? value : "";

    private static string? JournalPhase(S3WorkerIntegrationEnvironment env, string cluster)
    {
        var raw = Value(env, ClusterClaims.WorkKey(cluster));
        if (raw.Length == 0) return null;
        try
        {
            return DomainValidation.TryParseWorkJournal(raw).Value?.Phase;
        }
        catch (FormatException)
        {
            return null;
        }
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

    private static async Task<string> DockerInspectAsync(string format, string target)
        => (await S3WorkerIntegrationEnvironment.DockerAsync(true, "inspect", "--format", format, target)).Trim();

    private static async Task<string> DockerVolumeInspectAsync(string format, string target)
        => (await S3WorkerIntegrationEnvironment.DockerAsync(true, "volume", "inspect", "--format", format, target)).Trim();

    private static async Task<HttpStatusCode> CreateAsync(
        S3WorkerIntegrationEnvironment env, string body, CancellationToken ct)
    {
        using var admin = Admin(env);
        using var response = await admin.PostAsync("/api/s3/clusters", JsonBody(body), ct);
        return response.StatusCode;
    }

    private static async Task WaitActiveAsync(
        S3WorkerIntegrationEnvironment env, string cluster, string? expectedEndpoints, CancellationToken ct)
    {
        var expectedRaw = expectedEndpoints is null ? null : DomainJson.Canonical(expectedEndpoints);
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

    [Fact]
    public async Task Create_ProvisionsOwnS3NodeAndEndpoints()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";

            var body = CreateBody(cluster, ("e1", "1", "1Gi", "10Gi"));
            (await CreateAsync(env, body, ct)).Should().Be(HttpStatusCode.Created);
            var configKey = $"/s3/clusters/{cluster}/config";
            var createdMeta = env.Fake!.SettingMeta(configKey);
            createdMeta.Should().NotBeNull();
            var revisionBefore = env.Fake.Revision;

            await WaitUntilAsync(async () =>
            {
                var config = Value(env, configKey);
                if (config.Length == 0) return false;
                var parsed = DomainValidation.TryParseConfig(config);
                return parsed.IsSuccess && parsed.Value.State is null
                       && Value(env, $"/s3/clusters/{cluster}/endpoints")
                       == DomainJson.Canonical($"{dns}:9000");
            }, 60, "provisioning phases and endpoints", ct);

            // RMW config в P5: mod_revision и version монотонно растут.
            var activeMeta = env.Fake.SettingMeta(configKey);
            activeMeta.Should().NotBeNull();
            activeMeta!.Value.Version.Should().Be(createdMeta!.Value.Version + 1);
            activeMeta.Value.ModRevision.Should().BeGreaterThan(createdMeta.Value.ModRevision);
            env.Fake.Revision.Should().BeGreaterThan(revisionBefore);
            env.Fake.JournalPhases(cluster).Should().Contain(
                new[] { "started", "planned", "node-e1-ready", "done" });

            // Домен: размещение, portalloc, канонические secrets и пер-кластерное PKI.
            Value(env, $"/s3/clusters/{cluster}/nodes/e1/placed_on").Should().Be("\"local\"");
            Value(env, "/s3worker/portalloc/" + cluster).Should().Be(
                "{\"e1\":{\"dns\":\"" + dns + "\",\"s3\":9000}}");
            var secrets = S3WorkerIntegrationEnvironment.ParseCanonicalSecrets(
                Value(env, $"/s3/clusters/{cluster}/secrets"), cluster);
            secrets.RootPassword.Should().MatchRegex("^[A-Za-z0-9]{32}$");
            var ca = S3WorkerIntegrationEnvironment.ParseClusterCa(
                Value(env, $"/s3/clusters/{cluster}/pki/ca"), cluster);
            S3WorkerIntegrationEnvironment.ParseIssuedPki(
                Value(env, $"/s3/clusters/{cluster}/pki/orchestrator"), "orchestrator", ca);
            S3WorkerIntegrationEnvironment.ParseIssuedPki(
                Value(env, $"/s3/clusters/{cluster}/nodes/e1/pki"), "e1", ca);
            var containerEnv = await DockerInspectAsync(
                "{{range .Config.Env}}{{println .}}{{end}}", dns);
            containerEnv.Should().Contain("OWNS3_ROOT_USER=" + secrets.RootUser)
                .And.Contain("OWNS3_ROOT_PASSWORD=" + secrets.RootPassword)
                .And.Contain("OWNS3_REPLICATION_CERT=")
                .And.Contain("OWNS3_REPLICATION_PRIVATE_KEY=")
                .And.Contain("OWNS3_REPLICATION_TRUST_CA=");

            await WaitUntilAsync(
                () => Task.FromResult(Value(env, $"/s3/clusters/{cluster}/nodes/e1/state") == "\"RUNNING\""),
                30, "node state RUNNING", ct);

            // Реальный docker-факт: контейнер с каноническими метками, без host-портов,
            // в GUID-сети и том с канонической меткой s3worker=<C>.
            (await DockerInspectAsync("{{.State.Running}}", dns)).Should().Be("true");
            (await DockerInspectAsync("{{.Config.Image}}", dns))
                .Should().Be(S3WorkerIntegrationEnvironment.OwnS3BaseImage);
            (await DockerInspectAsync("{{.HostConfig.NetworkMode}}", dns)).Should().Be(env.NetworkName);
            (await DockerInspectAsync("{{.HostConfig.PortBindings}}", dns)).Should().Be("map[]");
            (await DockerInspectAsync("{{index .Config.Labels \"s3worker\"}}", dns)).Should().Be(cluster);
            (await DockerInspectAsync("{{index .Config.Labels \"s3worker.instance\"}}", dns)).Should().Be("e1");
            (await DockerInspectAsync($"{{{{index .Config.Labels \"{S3WorkerIntegrationEnvironment.LabelKey}\"}}}}", dns))
                .Should().Be(env.RunTag);
            (await DockerVolumeInspectAsync("{{index .Labels \"s3worker\"}}", dns + "-data"))
                .Should().Be(cluster);
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Create_ValidationAndMtlsCodes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment { EnableEtcdBackupSpecialPair = false };
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var validBody = CreateBody(cluster, ("e1", "1", "1Gi", "10Gi"));

            // /healthz открыт, /api/* требует серт CN adminpanel.
            using (var anonymous = env.CreateWorkerHttpClient())
            {
                (await anonymous.GetAsync("/healthz", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
                (await anonymous.PostAsync("/api/s3/clusters", JsonBody(validBody), ct))
                    .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }
            using (var intruder = env.CreateWorkerHttpClient(env.IntruderCertPem, env.IntruderKeyPem))
            {
                (await intruder.PostAsync("/api/s3/clusters", JsonBody(validBody), ct))
                    .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            using var admin = Admin(env);
            using (var response = await admin.PostAsync("/api/s3/clusters",
                       JsonBody(CreateBody("Bad-Name", ("e1", "1", "1Gi", "10Gi"))), ct))
                response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            using (var response = await admin.PostAsync("/api/s3/clusters",
                       JsonBody($$"""{"name":"{{cluster}}","platform":"other","instances":[]}"""), ct))
                response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var many = string.Join(",", Enumerable.Range(0, 10).Select(i =>
                $"{{\"name\":\"e{i}\",\"placement\":{{\"docker_host\":\"local\"}},\"resources\":{{\"cpu\":\"1\",\"mem\":\"1Gi\",\"disk\":\"10Gi\"}}}}"));
            using (var response = await admin.PostAsync("/api/s3/clusters",
                       JsonBody($$"""{"name":"{{cluster}}","platform":"owns3","instances":[{{many}}]}"""), ct))
                response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            using (var response = await admin.PostAsync("/api/s3/clusters",
                       JsonBody($"{{\"name\":\"{cluster}\",\"platform\":\"owns3\",\"instances\":[{{\"name\":\"e1\",\"placement\":{{}},\"resources\":{{\"cpu\":\"0.001\",\"mem\":\"1Gi\",\"disk\":\"10Gi\"}}}}]}}"), ct))
                response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Полупара/отсутствие спец-пары при etcd_backup=true → 422.
            var backupBody = $"{{\"name\":\"{cluster}\",\"platform\":\"owns3\",\"instances\":[],\"etcdBackup\":true}}";
            using (var response = await admin.PostAsync("/api/s3/clusters", JsonBody(backupBody), ct))
                response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

            // Коллизия etcd_backup=true и повторное имя → 409.
            using (var fake = env.CreateFakeClient(env.ClientCertPem, env.ClientKeyPem))
            {
                (await SettingsClient.WriteBatchAsync(fake, env.Fake!.LocalUrl,
                    [("/s3/clusters/itbackup/config",
                        """{"platform":"owns3","nodes":0,"created_unix":1,"etcd_backup":true}""")], ct))
                    .Throw().Value.Should().Be(1);
            }
            using (var response = await admin.PostAsync("/api/s3/clusters", JsonBody(backupBody), ct))
                response.StatusCode.Should().Be(HttpStatusCode.Conflict);

            (await CreateAsync(env, validBody, ct)).Should().Be(HttpStatusCode.Created);
            (await CreateAsync(env, validBody, ct)).Should().Be(HttpStatusCode.Conflict);

            // Отказ канала 3 → 503 на мутациях.
            env.Fake!.SetRejectAllWrites(true);
            using (var response = await admin.PostAsync("/api/s3/clusters",
                       JsonBody(CreateBody(cluster + "x", ("e1", "1", "1Gi", "10Gi"))), ct))
                response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            using (var response = await admin.DeleteAsync($"/api/s3/clusters/{cluster}", ct))
                response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            env.Fake.SetRejectAllWrites(false);

            // Нереализованные маршруты — 404 ПОСЛЕ проверки CN; прикладные маршруты
            // этапа 11 смонтированы (arch/s3worker/07-api.md §1) и на кластере вне
            // Active-ветки (NOT_INITIALIZED из-за отказа канала 3) дают 409.
            foreach (var route in new[] { "/api/seed/demo", "/api/admin-panel/anything",
                         $"/api/s3/clusters/{cluster}/resources" })
            {
                using var response = await admin.PostAsync(route, JsonBody("{}"), ct);
                response.StatusCode.Should().Be(HttpStatusCode.NotFound, route);
            }
            (HttpMethod Method, string Path, string? Body)[] stage11Routes =
            [
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes", """{"name":"e2","placement":{"docker_host":"local"}}"""),
                (HttpMethod.Delete, $"/api/s3/clusters/{cluster}/nodes/e1", null),
                (HttpMethod.Put, $"/api/s3/clusters/{cluster}/nodes/e1/resources", """{"cpu":"2"}"""),
                (HttpMethod.Put, $"/api/s3/clusters/{cluster}/links", """{"links":[]}"""),
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes/e1/deny", null),
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/nodes/e1/allow", null),
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/rotations", null),
                (HttpMethod.Post, $"/api/s3/clusters/{cluster}/sync-probe", null),
            ];
            foreach (var (method, path, body) in stage11Routes)
            {
                using var request = new HttpRequestMessage(method, path);
                if (body is not null) request.Content = JsonBody(body);
                using var response = await admin.SendAsync(request, ct);
                response.StatusCode.Should().Be(HttpStatusCode.Conflict, $"{method} {path}");
            }
            // Проверка CN сохраняется для всех прикладных маршрутов этапа 11.
            using (var anonymous = env.CreateWorkerHttpClient())
            using (var intruder = env.CreateWorkerHttpClient(env.IntruderCertPem, env.IntruderKeyPem))
            {
                foreach (var (method, path, body) in stage11Routes)
                {
                    using var noCert = new HttpRequestMessage(method, path);
                    if (body is not null) noCert.Content = JsonBody(body);
                    using var anonymousResponse = await anonymous.SendAsync(noCert, ct);
                    anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{method} {path}");

                    using var foreign = new HttpRequestMessage(method, path);
                    if (body is not null) foreign.Content = JsonBody(body);
                    using var intruderResponse = await intruder.SendAsync(foreign, ct);
                    intruderResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");
                }
            }
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Delete_DockerFirstThenExactPrefixes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";
            (await CreateAsync(env, CreateBody(cluster, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, cluster, $"{dns}:9000", ct);
            (await DockerInspectAsync("{{.State.Running}}", dns)).Should().Be("true");

            var prefix = $"/s3/clusters/{cluster}/";
            // Имя чужого кластера не пересекается по префиксу с <C>:
            // claim/work чужого кластера пересоздаются тиком и не должны попадать
            // под точные префиксы удаления /s3worker/claims/<C>, /s3worker/work/<C>.
            var foreignKey = $"/s3/clusters/x{env.RunTag}/config";
            using (var fake = env.CreateFakeClient(env.ClientCertPem, env.ClientKeyPem))
            {
                (await SettingsClient.WriteBatchAsync(fake, env.Fake!.LocalUrl,
                    [
                        ($"/s3worker/rotations/{cluster}", """{"pending":true}"""),
                        ($"/s3worker/probes/{cluster}", """{"pending":true}"""),
                        (foreignKey, """{"nodes":0}"""),
                    ], ct)).Throw().Value.Should().Be(3);
            }
            var configKey = prefix + "config";
            var beforeDelete = env.Fake!.SettingMeta(configKey);
            using (var admin = Admin(env))
            {
                using var response = await admin.DeleteAsync($"/api/s3/clusters/{cluster}", ct);
                response.StatusCode.Should().Be(HttpStatusCode.Accepted);
                // Повтор до X3: config уже TO_REMOVE → 204 (идемпотентно).
                using var repeat = await admin.DeleteAsync($"/api/s3/clusters/{cluster}", ct);
                repeat.StatusCode.Should().Be(HttpStatusCode.NoContent);
            }
            var afterDelete = env.Fake.SettingMeta(configKey);
            afterDelete.Should().NotBeNull();
            afterDelete!.Value.Version.Should().Be(beforeDelete!.Value.Version + 1);
            afterDelete.Value.ModRevision.Should().BeGreaterThan(beforeDelete.Value.ModRevision);

            // X2 (docker) строго до X3 (удаление точных префиксов): в первый момент,
            // когда config исчез, docker-объектов кластера уже нет.
            await WaitUntilAsync(
                () => Task.FromResult(!env.Fake.Settings.ContainsKey(configKey)),
                60, "exact prefixes deletion", ct);
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "ps", "-aq", "--filter", $"name=^{dns}$")).Trim().Should().BeEmpty(
                "docker container must be removed before etcd prefixes");
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "volume", "ls", "-q", "--filter", $"name=^{dns}-data$")).Trim().Should().BeEmpty(
                "docker volume must be removed before etcd prefixes");
            foreach (var exact in DeprovisioningProcess.DeletePrefixes(cluster))
                env.Fake.Settings.Keys.Should().NotContain(k => k.StartsWith(exact, StringComparison.Ordinal), exact);
            env.Fake.Settings.Should().ContainKey(foreignKey, "foreign cluster must not be touched");

            using (var admin = Admin(env))
            {
                // После X3 кластера нет: 404 (идемпотентный повтор удаления).
                using var response = await admin.DeleteAsync($"/api/s3/clusters/{cluster}", ct);
                response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Create_ZeroInstanceClusterNoDockerMutations()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            (await CreateAsync(env, CreateBody(cluster), ct)).Should().Be(HttpStatusCode.Created);

            await WaitUntilAsync(async () =>
            {
                var config = Value(env, $"/s3/clusters/{cluster}/config");
                return config.Length > 0
                       && DomainValidation.TryParseConfig(config).Value?.State is null
                       && JournalPhase(env, cluster) == "done";
            }, 30, "zero-instance provisioning to Active", ct);

            Value(env, $"/s3/clusters/{cluster}/config").Should().Contain("\"nodes\":0");
            env.Fake!.Settings.Should().NotContainKey($"/s3/clusters/{cluster}/endpoints");
            env.Fake.Settings.Should().NotContainKey("/s3worker/portalloc/" + cluster);
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "ps", "-aq", "--filter", $"name=^s3w-{cluster}-")).Trim().Should().BeEmpty();
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "volume", "ls", "-q", "--filter", $"name=^s3w-{cluster}-")).Trim().Should().BeEmpty();
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Supervise_RecreatesAfterContainerRemovalWithVolumePreserved()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";
            var volume = dns + "-data";
            var secretsKey = $"/s3/clusters/{cluster}/secrets";

            (await CreateAsync(env, CreateBody(cluster, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, cluster, $"{dns}:9000", ct);
            var stateKey = $"/s3/clusters/{cluster}/nodes/e1/state";
            await WaitUntilAsync(
                () => Task.FromResult(Value(env, stateKey) == "\"RUNNING\""),
                30, "node state RUNNING before removal", ct);

            var secretsRaw = Value(env, secretsKey);
            var pkiCaRaw = Value(env, $"/s3/clusters/{cluster}/pki/ca");
            var nodePkiRaw = Value(env, $"/s3/clusters/{cluster}/nodes/e1/pki");
            secretsRaw.Should().NotBeEmpty();
            pkiCaRaw.Should().NotBeEmpty();
            nodePkiRaw.Should().NotBeEmpty();
            var oldContainerId = await DockerInspectAsync("{{.Id}}", dns);
            var volumeId = await DockerVolumeInspectAsync("{{.Id}}", volume);
            var placedOn = Value(env, $"/s3/clusters/{cluster}/nodes/e1/placed_on");
            placedOn.Should().Be("\"local\"");

            // Маркер на томе: доказательство сохранения данных volume после пересоздания.
            await S3WorkerIntegrationEnvironment.DockerAsync(false, "run", "--rm", "--network", "none", "--entrypoint", "sh",
                "-v", $"{volume}:/data", S3WorkerIntegrationEnvironment.OwnS3BaseImage,
                "-c", "echo stage10-marker > /data/stage10-preserve-marker");
            await S3WorkerIntegrationEnvironment.DockerAsync(false, "rm", "-f", dns);

            // Пересоздание выполняет собственный надзор воркера с реальными
            // IClusterSecretsProvider и IInstanceEnvComposer из производственного кода.
            await WaitUntilAsync(async () =>
            {
                var raw = await S3WorkerIntegrationEnvironment.DockerAsync(true, "inspect", "--format", "{{.Id}}", dns);
                return raw.Trim().Length > 0 && raw.Trim() != oldContainerId;
            }, 60, "worker recreates removed instance with real secrets and PKI", ct);

            var newContainerId = await DockerInspectAsync("{{.Id}}", dns);
            newContainerId.Should().NotBe(oldContainerId);
            (await DockerInspectAsync("{{.State.Running}}", dns)).Should().Be("true");
            (await DockerInspectAsync("{{.Config.Image}}", dns))
                .Should().Be(S3WorkerIntegrationEnvironment.OwnS3BaseImage);
            (await DockerInspectAsync("{{.HostConfig.NetworkMode}}", dns)).Should().Be(env.NetworkName);
            (await DockerInspectAsync("{{.HostConfig.PortBindings}}", dns)).Should().Be("map[]");
            (await DockerInspectAsync($"{{{{index .Config.Labels \"{S3WorkerIntegrationEnvironment.LabelKey}\"}}}}", dns))
                .Should().Be(env.RunTag);
            (await DockerVolumeInspectAsync("{{.Id}}", volume)).Should().Be(volumeId);
            await S3WorkerIntegrationEnvironment.DockerAsync(false, "run", "--rm", "--network", "none", "--entrypoint", "sh",
                "-v", $"{volume}:/data", S3WorkerIntegrationEnvironment.OwnS3BaseImage,
                "-c", "test -f /data/stage10-preserve-marker");
            Value(env, $"/s3/clusters/{cluster}/nodes/e1/placed_on").Should().Be(placedOn);
            Value(env, secretsKey).Should().Be(secretsRaw, "secrets must not be regenerated on recreate");
            Value(env, $"/s3/clusters/{cluster}/pki/ca").Should().Be(pkiCaRaw);
            Value(env, $"/s3/clusters/{cluster}/nodes/e1/pki").Should().Be(nodePkiRaw);
            env.Fake!.JournalPhases(cluster).Should().Contain("recreating-e1");

            // Собственный надзор воркера по зрячей health-пробе переводит инстанс в RUNNING.
            await WaitUntilAsync(
                () => Task.FromResult(Value(env, stateKey) == "\"RUNNING\""),
                30, "worker promotes recreated node to RUNNING", ct);
            Value(env, $"/s3/clusters/{cluster}/endpoints").Should().Be(DomainJson.Canonical($"{dns}:9000"));
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

    [Fact]
    public async Task Provisioning_ToRemoveMidwayAndIdempotentReplay()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = new S3WorkerIntegrationEnvironment();
        try
        {
            await env.InitializeAsync(ct);
            var cluster = env.ClusterName;
            var dns = $"s3w-{cluster}-e1";
            var configKey = $"/s3/clusters/{cluster}/config";

            // Пауза чтения клэйма на входе в P0 (до чтения config): DELETE читает
            // только config и не блокируется, а после снятия паузы A увидит TO_REMOVE.
            (await CreateAsync(env, CreateBody(cluster, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            env.Fake!.ArmPauseReadOnce(ClusterClaims.ClaimKey(cluster));
            await WaitUntilAsync(() => Task.FromResult(env.Fake.PauseEngaged),
                30, "provisioning paused midway", ct);

            using (var admin = Admin(env))
            {
                using var response = await admin.DeleteAsync($"/api/s3/clusters/{cluster}", ct);
                response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            }
            env.Fake.ReleasePauseRead().Should().BeTrue();
            await WaitUntilAsync(() => Task.FromResult(JournalPhase(env, cluster) == "aborted-state-changed"),
                30, "A aborted on TO_REMOVE", ct);

            // B удаляет docker-объекты и точные префиксы, управление переходит без двойного контроллера.
            await WaitUntilAsync(() => Task.FromResult(!env.Fake.Settings.ContainsKey(configKey)),
                60, "deprovisioning after abort", ct);
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "ps", "-aq", "--filter", $"name=^{dns}$")).Trim().Should().BeEmpty();
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "volume", "ls", "-q", "--filter", $"name=^{dns}-data$")).Trim().Should().BeEmpty();

            // Идемпотентный повтор создания: тот же кластер снова проходит A до Active.
            (await CreateAsync(env, CreateBody(cluster, ("e1", "1", "1Gi", "10Gi")), ct))
                .Should().Be(HttpStatusCode.Created);
            await WaitActiveAsync(env, cluster, $"{dns}:9000", ct);
            (await DockerInspectAsync("{{.State.Running}}", dns)).Should().Be("true");

            // Идемпотентный повтор удаления: 202, затем 404 после полного сноса.
            using (var admin = Admin(env))
            {
                using (var first = await admin.DeleteAsync($"/api/s3/clusters/{cluster}", ct))
                    first.StatusCode.Should().Be(HttpStatusCode.Accepted);
                await WaitUntilAsync(() => Task.FromResult(!env.Fake.Settings.ContainsKey(configKey)),
                    60, "second deprovisioning", ct);
                using (var second = await admin.DeleteAsync($"/api/s3/clusters/{cluster}", ct))
                    second.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }
            (await S3WorkerIntegrationEnvironment.DockerAsync(true,
                "ps", "-aq", "--filter", $"name=^{dns}$")).Trim().Should().BeEmpty();
        }
        catch
        {
            env.PreserveOnFailure = true;
            throw;
        }
    }

}
