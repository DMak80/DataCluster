using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DataCluster.EtcdNode.App.Workers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Tls;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.IntegrationTests.Services;

/// <summary>Живые интеграции имплементера s3worker (arch/etcdnode/11-workers.md §2/§3/§5,
/// processes/i-worker-reconcile.md §2–§4, 09-api-sections.md §5): реальные docker-мутации
/// и etcd-отметки на контуре EtcdNodeServicesEnvironment. GUID-изоляция, полный teardown
/// с телеметрией ДО удаления, own-only чистка и ассерт чистоты при любом исходе.</summary>
[Collection(EtcdNodeServicesCollection.Name)]
public sealed class S3WorkerImplementerLiveTests(EtcdNodeServicesEnvironment env)
{
    private const string WorkerType = "s3worker";
    private const string CountKey = "/workers/counts/s3worker";
    private const string ClientCertKey = EtcdDomainKeys.S3WorkerClientCertKey;
    private const string HeartbeatsPrefix = "/workers/coordination/s3worker/heartbeats/";
    private const string OwnNamePattern = @"^s3worker-[0-9a-f]{16}$";
    private const string TelemetryRoot = "/tmp/datacluster-stage6-checks";

    private static string HeartbeatKey(string instance) => HeartbeatsPrefix + instance;

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<string> ShellAsync(
        string args, bool okWhenMissing = false, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo("docker", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(ct);
        if (process.ExitCode == 0)
            return await stdoutTask;
        if (okWhenMissing)
            return "";
        throw new ApplicationException(
            $"docker {args} exited {process.ExitCode}: {await stderrTask}");
    }

    private async Task PutAsync(string key, string value, CancellationToken ct)
    {
        var put = await env.Gateway.PutAsync(env.Endpoint, key, value, null, ct);
        put.IsSuccess.Should().BeTrue(put.Error?.Message);
    }

    /// <summary>Пауза/возобновление ТОЛЬКО процесса агента [program:etcdnode] через
    /// SIGSTOP/SIGCONT (без перезапуска): in-memory EtcdCredentialStore и etcd
    /// остаются живыми, лидерский цикл I не конкурирует со сценарием. При частичном
    /// отказе паузы уже остановленные узлы возобновляются до выброса (N8).</summary>
    private async Task PauseFixtureAgentsAsync(bool pause, CancellationToken ct)
    {
        var signal = pause ? "STOP" : "CONT";
        var touched = new List<(int Index, string Pid)>();
        var errors = new List<Exception>();
        for (var i = 1; i <= 3; i++)
        {
            try
            {
                var pid = (await ShellAsync(
                    $"exec {env.NodeName(i)} supervisorctl pid etcdnode", ct: ct)).Trim();
                if (pid.Length == 0 || !pid.All(char.IsAsciiDigit))
                    throw new ApplicationException(
                        $"supervisorctl pid etcdnode on {env.NodeName(i)} returned '{pid}'");
                await ShellAsync($"exec {env.NodeName(i)} kill -{signal} {pid}", ct: ct);
                touched.Add((i, pid));
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                errors.Add(e);
                if (pause)
                    break; // дальнейшая пауза не нужна, переходим к откату
            }
        }

        // Частичный отказ паузы: откатываем ВСЕ уже остановленные узлы,
        // продолжая при отказе конкретного docker exec.
        if (pause && errors.Count > 0)
        {
            foreach (var (i, pid) in touched)
            {
                try
                {
                    await ShellAsync(
                        $"exec {env.NodeName(i)} kill -CONT {pid}",
                        okWhenMissing: true, ct: CancellationToken.None);
                }
                catch (Exception rollbackError)
                {
                    errors.Add(rollbackError);
                }
            }
        }

        // Возобновление (pause=false) обходит все три узла best-effort, собирая
        // ошибки каждого docker exec; исходный сбой не маскируется.
        if (errors.Count == 1)
            throw errors[0];
        if (errors.Count > 1)
            throw new AggregateException(errors);
    }

    private S3WorkerImplementer NewImplementer(
        DockerEngine docker, WorkerReconcileBudget? budget = null)
        => new(
            env.Gateway, [env.Endpoint], docker, docker, docker,
            budget ?? new WorkerReconcileBudget(),
            new WorkerCoordinationStore(env.Gateway),
            () => (30, 90), TimeProvider.System,
            NullLogger<S3WorkerImplementer>.Instance,
            BranchImageTag.Image("datacluster/s3worker"),
            installationId: () => env.InstallationId);

    /// <summary>Засев GUID-изоляции: спец-пара и валидный клиентский серт CN s3worker
    /// с EKU clientAuth (TestPki.IssueCertificate EKU не ставит и был бы перевыпущен
    /// лидером на следующем тике scanIntervalSec=1).</summary>
    private async Task<OwnScope> BeginScenarioAsync(
        DockerEngine docker, string guid, CancellationToken ct,
        bool pauseFixtureAgents = true)
    {
        var accessKey = "it-ak-" + guid;
        var secretKey = "it-sk-" + guid;
        var clientRead = await env.Gateway.GetAsync(env.Endpoint, ClientCertKey, ct);
        clientRead.IsSuccess.Should().BeTrue(clientRead.Error?.Message);
        var originalClientJson = clientRead.Value?.Value;

        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(
            new ApiTlsCaMaterial(env.ApiCaPem, env.ApiCaKeyPem),
            WorkerType, DateTimeOffset.UtcNow);
        var seededClientJson = ApiTlsJson.SerializeClient(
            new ApiTlsClientMaterial(certPem, keyPem, 42, "it"));

        var scope = new OwnScope(this, env, docker, guid, originalClientJson,
            accessKey, secretKey, certPem, keyPem, pauseFixtureAgents);
        scope.TrackExactKey(CountKey);
        scope.TrackExactKey(SettingsKeys.S3WorkerEtcdBackupAccessKey);
        scope.TrackExactKey(SettingsKeys.S3WorkerEtcdBackupSecretKey);
        var ownApiKey = EtcdDomainKeys.ApiPrefix + "it-" + guid;
        scope.TrackExactKey(ownApiKey);
        try
        {
            if (pauseFixtureAgents)
                await PauseFixtureAgentsAsync(pause: true, ct);

            await PutAsync(SettingsKeys.S3WorkerEtcdBackupAccessKey, accessKey, ct);
            await PutAsync(SettingsKeys.S3WorkerEtcdBackupSecretKey, secretKey, ct);
            await PutAsync(ClientCertKey, seededClientJson, ct);
            await PutAsync(ownApiKey,
                $$"""{"url":"https://{{env.NodeName(1)}}:8080","instance":"it-{{guid}}"}""", ct);
        }
        catch
        {
            // Падение до передачи scope сценарию: откатываем агентов и засеянные ключи.
            try { await scope.CleanupAsync(); }
            catch { /* не маскируем исходную ошибку */ }

            throw;
        }

        return scope;
    }

    /// <summary>Атрибутированные контейнеры с каноническим именем ТОЛЬКО в сети
    /// фикстуры: чужие контуры на том же docker-хосте не захватываются.</summary>
    private async Task<List<string>> AttributedNamesAsync(
        DockerEngine docker, CancellationToken ct)
    {
        var listed = await docker.ListContainersAsync("", all: true, ct);
        listed.IsSuccess.Should().BeTrue(listed.Error?.Message);
        var names = new List<string>();
        foreach (var c in listed.Value
            .Where(c => WorkerAttribution.IsAttributed(c.Labels, WorkerType))
            .OrderBy(c => c.Names.FirstOrDefault() ?? c.Id, StringComparer.Ordinal))
        {
            var name = c.Names.FirstOrDefault()?.TrimStart('/') ?? c.Id;
            if (!Regex.IsMatch(name, OwnNamePattern, RegexOptions.CultureInvariant))
                continue;
            var inspect = await docker.InspectContainerAsync(c.Id, ct);
            if (!inspect.IsSuccess)
                continue;
            if (inspect.Value.Networks is not null
                && inspect.Value.Networks.Contains(env.NetworkName, StringComparer.Ordinal))
                names.Add(name);
        }

        return names;
    }

    private async Task<JsonElement> InspectAsync(string containerName, CancellationToken ct)
    {
        var raw = await ShellAsync($"inspect {containerName}", ct: ct);
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement[0].Clone();
    }

    /// <summary>Проверка канонической спецификации контейнера по docker-факту;
    /// сообщения об ошибках не содержат значений PEM и секретов.</summary>
    private async Task AssertCanonicalSpecAsync(
        string containerName, string certPem, string keyPem,
        string accessKey, string secretKey, CancellationToken ct)
    {
        var inspect = await InspectAsync(containerName, ct);
        var config = inspect.GetProperty("Config");
        var hostConfig = inspect.GetProperty("HostConfig");
        var networkSettings = inspect.GetProperty("NetworkSettings");

        Regex.IsMatch(containerName, OwnNamePattern, RegexOptions.CultureInvariant)
            .Should().BeTrue("s3worker name must be s3worker-<16 lowercase hex>");
        config.GetProperty("Hostname").GetString()
            .Should().Be(containerName, "hostname must equal container name");

        var networks = networkSettings.GetProperty("Networks");
        networks.TryGetProperty(env.NetworkName, out var ownNetwork)
            .Should().BeTrue("container must be attached to the fixture network");
        ownNetwork.GetProperty("Aliases").EnumerateArray()
            .Select(a => a.GetString())
            .Should().Contain(containerName, "network alias must equal container name");

        var labels = config.GetProperty("Labels").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
        // docker inspect объединяет метки образа (dc.image.inputs, org.opencontainers.*)
        // с метками контейнера: проверяем ровно три канонические метки атрибуции.
        var attribution = labels
            .Where(p => p.Key.StartsWith("datacluster.", StringComparison.Ordinal))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        attribution.Should().HaveCount(3, "exactly three attribution labels");
        attribution[WorkerAttribution.ManagedKey].Should().Be("true");
        attribution[WorkerAttribution.TypeKey].Should().Be(WorkerType);
        attribution[WorkerAttribution.InstanceKey].Should().Be(containerName);
        WorkerAttribution.IsAttributed(attribution, WorkerType, containerName)
            .Should().BeTrue("labels must be canonical attribution labels");

        hostConfig.GetProperty("Binds").EnumerateArray()
            .Select(b => b.GetString())
            .Should().Contain(S3WorkerSpecBuilder.DockerSocketBind);
        hostConfig.GetProperty("RestartPolicy").GetProperty("Name").GetString()
            .Should().Be("no", "restart policy must not be set by docker");

        var ports = networkSettings.GetProperty("Ports").EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.Array
                        && p.Value.EnumerateArray().Any())
            .ToArray();
        ports.Should().BeEmpty("host ports must not be published");

        var containerEnv = config.GetProperty("Env").EnumerateArray()
            .Select(e => e.GetString() ?? "")
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
        // Базовый образ dotnet/runtime задаёт свои ENV (PATH, DOTNET_RUNNING_IN_CONTAINER,
        // APP_UID): docker inspect возвращает объединение, поэтому фильтруем только
        // канонические префиксы s3worker перед проверкой ровно восьми ключей.
        var canonicalEnv = containerEnv
            .Where(p => p.Key.StartsWith("S3WORKER_", StringComparison.Ordinal)
                        || p.Key.StartsWith("S3W_", StringComparison.Ordinal))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        canonicalEnv.Should().HaveCount(8, "exactly eight canonical env keys");
        string.Equals(canonicalEnv.GetValueOrDefault(S3WorkerSpecBuilder.ClientCertEnv), certPem, StringComparison.Ordinal)
            .Should().BeTrue("client cert env must match the seeded client cert");
        string.Equals(canonicalEnv.GetValueOrDefault(S3WorkerSpecBuilder.ClientKeyEnv), keyPem, StringComparison.Ordinal)
            .Should().BeTrue("client key env must match the seeded client key");
        string.Equals(canonicalEnv.GetValueOrDefault(S3WorkerSpecBuilder.ClientCaPemEnv), env.ApiCaPem, StringComparison.Ordinal)
            .Should().BeTrue("client CA env must match the fixture CA");
        string.Equals(canonicalEnv.GetValueOrDefault(S3WorkerSpecBuilder.AccessKeyEnv), accessKey, StringComparison.Ordinal)
            .Should().BeTrue("access key env must match the seeded value");
        string.Equals(canonicalEnv.GetValueOrDefault(S3WorkerSpecBuilder.SecretKeyEnv), secretKey, StringComparison.Ordinal)
            .Should().BeTrue("secret key env must match the seeded value");
        canonicalEnv[S3WorkerSpecBuilder.InstanceEnv].Should().Be(containerName);
        canonicalEnv[S3WorkerSpecBuilder.AdvertiseUrlEnv].Should().Be($"https://{containerName}:8080");
        canonicalEnv[S3WorkerSpecBuilder.EtcdNodesEnv].Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Should().BeEquivalentTo(
                Enumerable.Range(1, 3).Select(i => $"https://{env.NodeName(i)}:8080"),
                "all current EtcdNode API URLs must be injected");
        canonicalEnv.Keys.Should().NotContain(
            k => k.StartsWith("S3WORKER_API__TLS__SERVER", StringComparison.Ordinal),
            "server cert must not be injected into env");
    }

    private async Task<string> PostAdminPanelKeysAsync(
        string adminCertPem, string adminKeyPem, string bodyJson, CancellationToken ct)
    {
        await using var factory = new DockerEngineFactory();
        await using var docker = (DockerEngine)factory.Create("unix:///var/run/docker.sock");
        using var ca = X509Certificate2.CreateFromPem(env.ApiCaPem);
        using var adminCert = TlsMaterial.LoadPemPair(adminCertPem, adminKeyPem);
        using var handler = new HttpClientHandler
        {
            ClientCertificates = { adminCert },
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                cert is X509Certificate2 c && TlsChain.ValidateChain(c, ca),
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };

        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        string? body = null;
        var attempts = new List<string>();
        var ports = new List<int>();
        while (body is null && DateTimeOffset.UtcNow < deadline)
        {
            var listed = await docker.ListContainersAsync(env.ObjectPrefix, all: true, ct);
            listed.IsSuccess.Should().BeTrue(listed.Error?.Message);
            ports.Clear();
            foreach (var c in listed.Value)
            {
                var inspect = await docker.InspectContainerAsync(c.Id, ct);
                inspect.IsSuccess.Should().BeTrue(inspect.Error?.Message);
                foreach (var p in inspect.Value.Ports
                             .Where(p => p.ContainerPort == 8080 && p.HostPort > 0))
                    if (!ports.Contains(p.HostPort))
                        ports.Add(p.HostPort);
            }

            foreach (var port in ports)
            {
                if (DateTimeOffset.UtcNow >= deadline)
                    break;
                try
                {
                    using var response = await http.PostAsync(
                        $"https://localhost:{port}/api/admin-panel/keys",
                        Json(bodyJson), ct);
                    var content = await response.Content.ReadAsStringAsync(ct);
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        body = content;
                        break;
                    }

                    attempts.Add($"{port}: {(int)response.StatusCode}");
                }
                catch (Exception e) when (!ct.IsCancellationRequested
                                          && e is HttpRequestException or IOException or TaskCanceledException)
                {
                    attempts.Add($"{port}: {e.GetType().Name}");
                }
            }
        }

        body.Should().NotBeNull(
            $"leader under /etcd/leader must answer POST /api/admin-panel/keys within 30 s; "
            + $"ports=[{string.Join(",", ports)}]; attempts=[{string.Join("; ", attempts.TakeLast(12))}]");
        return body!;
    }

    // 1. count 0 → IN_SYNC, count 1 → START_ONE → StartOneAsync, инспект канонической спецификации.
    [Fact]
    public async Task CountZeroToOne_CreatesAttributedContainerWithCanonicalSpec()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..8];
        await using var factory = new DockerEngineFactory();
        await using var docker = (DockerEngine)factory.Create("unix:///var/run/docker.sock");
        var scope = await BeginScenarioAsync(docker, guid, ct);
        try
        {
            var implementer = NewImplementer(docker);
            await PutAsync(CountKey, "0", ct);
            var zero = await implementer.CompareDesiredWithFactAsync(ct);
            zero.IsSuccess.Should().BeTrue(zero.Error?.Message);
            zero.Value.State.Should().Be(WorkerReconcileState.InSync);
            zero.Value.Actual.Should().Be(0);

            var clientBefore = await env.Gateway.GetAsync(env.Endpoint, ClientCertKey, ct);
            clientBefore.IsSuccess.Should().BeTrue(clientBefore.Error?.Message);

            await PutAsync(CountKey, "1", ct);
            var one = await implementer.CompareDesiredWithFactAsync(ct);
            one.IsSuccess.Should().BeTrue(one.Error?.Message);
            one.Value.State.Should().Be(WorkerReconcileState.StartOne);
            one.Value.Desired.Should().Be(1);

            var started = await NewImplementer(docker).StartOneAsync(ct);
            started.IsSuccess.Should().BeTrue(started.Error?.Message);

            var names = await AttributedNamesAsync(docker, ct);
            foreach (var name in names)
                scope.TrackContainer(name);
            names.Should().HaveCount(1, "one canonical container must be created");
            await AssertCanonicalSpecAsync(
                names[0], scope.CertPem, scope.KeyPem, scope.AccessKey, scope.SecretKey, ct);

            // Засеянный валидный клиентский серт не перевыпускается лидером (f-api-tls §4).
            var clientAfter = await env.Gateway.GetAsync(env.Endpoint, ClientCertKey, ct);
            clientAfter.IsSuccess.Should().BeTrue(clientAfter.Error?.Message);
            clientAfter.Value?.Value.Should().Be(clientBefore.Value?.Value,
                "valid s3worker client cert must not be reissued");
            var parsed = ApiTlsJson.ParseClient(clientAfter.Value!.Value);
            parsed.Should().NotBeNull();
            using var ca = X509Certificate2.CreateFromPem(env.ApiCaPem);
            using var cert = X509Certificate2.CreateFromPem(parsed!.CertPem);
            ApiTlsValidator.IsClient(cert, ca, DateTimeOffset.UtcNow).Should().BeTrue();
        }
        finally
        {
            await scope.CleanupAsync();
        }
    }

    // 2. count=2 → по одному START_ONE за тик; count=0 → по одному STOP_ONE за тик,
    //    отметки удаляются, чужой GUID-контейнер без атрибуции не затронут.
    [Fact]
    public async Task CountToOnePerTick_ThenToZero()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..8];
        await using var factory = new DockerEngineFactory();
        await using var docker = (DockerEngine)factory.Create("unix:///var/run/docker.sock");
        var scope = await BeginScenarioAsync(docker, guid, ct);
        string foreignName = $"it-unattributed-{guid}";
        try
        {
            var foreign = new DotNet.Testcontainers.Builders.ContainerBuilder(
                    EtcdNodeServicesEnvironment.ProbeImage)
                .WithName(foreignName)
                .WithNetwork(env.NetworkName)
                .Build();
            await foreign.StartAsync(ct);
            scope.TrackContainer(foreignName);

            await PutAsync(CountKey, "2", ct);
            var createdNames = new List<string>();
            for (var tick = 1; tick <= 2; tick++)
            {
                var budget = new WorkerReconcileBudget();
                var decision = await NewImplementer(docker, budget).CompareDesiredWithFactAsync(ct);
                decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
                decision.Value.State.Should().Be(WorkerReconcileState.StartOne);
                decision.Value.Actual.Should().Be(tick - 1);

                var action = await NewImplementer(docker, budget).StartOneAsync(ct);
                action.IsSuccess.Should().BeTrue(action.Error?.Message);
                budget.IsConsumed(WorkerType).Should().BeTrue();

                foreach (var name in await AttributedNamesAsync(docker, ct))
                    scope.TrackContainer(name);
                createdNames = await AttributedNamesAsync(docker, ct);
                foreach (var name in createdNames)
                    scope.TrackHeartbeat(HeartbeatKey(name));
                createdNames.Should().HaveCount(tick, $"tick {tick} must add exactly one container");
            }

            await PutAsync(CountKey, "0", ct);
            for (var tick = 1; tick <= 2; tick++)
            {
                var budget = new WorkerReconcileBudget();
                var decision = await NewImplementer(docker, budget).CompareDesiredWithFactAsync(ct);
                decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
                decision.Value.State.Should().Be(WorkerReconcileState.StopOne);

                var action = await NewImplementer(docker, budget).StopOneAsync(ct);
                action.IsSuccess.Should().BeTrue(action.Error?.Message);
                budget.IsConsumed(WorkerType).Should().BeTrue();

                var remaining = await AttributedNamesAsync(docker, ct);
                remaining.Should().HaveCount(2 - tick, $"tick {tick} must remove exactly one container");
            }

            var store = new WorkerCoordinationStore(env.Gateway);
            foreach (var name in createdNames)
            {
                var heartbeat = await env.Gateway.GetAsync(env.Endpoint, HeartbeatKey(name), ct);
                heartbeat.IsSuccess.Should().BeTrue(heartbeat.Error?.Message);
                heartbeat.Value.Should().BeNull($"heartbeat of {name} must be removed");
            }

            var foreignInspect = await ShellAsync($"inspect {foreignName}", okWhenMissing: true, ct: ct);
            foreignInspect.Should().NotBeEmpty("unattributed foreign container must remain untouched");
        }
        finally
        {
            await scope.CleanupAsync();
        }
    }

    // 3. Дрифт env атрибутированного контейнера → START_ONE → замена в одном действии тика.
    [Fact]
    public async Task SpecDrift_IsReplacedWithinOneAction()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..8];
        await using var factory = new DockerEngineFactory();
        await using var docker = (DockerEngine)factory.Create("unix:///var/run/docker.sock");
        var scope = await BeginScenarioAsync(docker, guid, ct);
        var instance = Guid.NewGuid().ToString("N")[..16];
        var staleName = $"s3worker-{instance}";
        var labels = WorkerAttribution.LabelsFor(WorkerType, instance);
        try
        {
            var stale = new DotNet.Testcontainers.Builders.ContainerBuilder(
                    EtcdNodeServicesEnvironment.ProbeImage)
                .WithName(staleName)
                .WithHostname(staleName)
                .WithNetwork(env.NetworkName)
                .WithNetworkAliases(staleName)
                .WithEnvironment(S3WorkerSpecBuilder.AccessKeyEnv, "stale")
                .WithLabel(labels.First(p => p.Key == WorkerAttribution.ManagedKey).Key,
                    labels[WorkerAttribution.ManagedKey])
                .WithLabel(labels.First(p => p.Key == WorkerAttribution.TypeKey).Key,
                    labels[WorkerAttribution.TypeKey])
                .WithLabel(labels.First(p => p.Key == WorkerAttribution.InstanceKey).Key,
                    labels[WorkerAttribution.InstanceKey])
                .Build();
            await stale.StartAsync(ct);
            scope.TrackContainer(staleName);
            var store = new WorkerCoordinationStore(env.Gateway);
            var staleBeat = new WorkerHeartbeat(
                $"https://{staleName}:8080", false,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds(), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var wrote = await store.WriteHeartbeatAsync(WorkerType, instance, staleBeat, env.Endpoint, ct);
            wrote.IsSuccess.Should().BeTrue(wrote.Error?.Message);
            scope.TrackHeartbeat(HeartbeatKey(instance));

            await PutAsync(CountKey, "1", ct);
            var budget = new WorkerReconcileBudget();
            var decision = await NewImplementer(docker, budget).CompareDesiredWithFactAsync(ct);
            decision.IsSuccess.Should().BeTrue(decision.Error?.Message);
            decision.Value.State.Should().Be(WorkerReconcileState.StartOne,
                "spec drift must require one replacement action");

            var action = await NewImplementer(docker, budget).StartOneAsync(ct);
            action.IsSuccess.Should().BeTrue(action.Error?.Message);
            budget.IsConsumed(WorkerType).Should().BeTrue();

            var names = await AttributedNamesAsync(docker, ct);
            foreach (var name in names)
                scope.TrackContainer(name);
            names.Should().HaveCount(1);
            names.Should().NotContain(staleName, "drifted container must be removed");
            await AssertCanonicalSpecAsync(
                names[0], scope.CertPem, scope.KeyPem, scope.AccessKey, scope.SecretKey, ct);

            var dropped = await env.Gateway.GetAsync(env.Endpoint, HeartbeatKey(instance), ct);
            dropped.IsSuccess.Should().BeTrue(dropped.Error?.Message);
            dropped.Value.Should().BeNull("heartbeat of replaced container must be removed");

            var logs = await ShellAsync($"logs --tail 20000 {names[0]}", okWhenMissing: true, ct: ct);
            logs.Contains(scope.AccessKey, StringComparison.Ordinal)
                .Should().BeFalse("container logs must not contain the seeded access key");
            logs.Contains(scope.SecretKey, StringComparison.Ordinal)
                .Should().BeFalse("container logs must not contain the seeded secret key");
        }
        finally
        {
            await scope.CleanupAsync();
        }
    }

    // 4. Отметки живости → ACTIVE/STALE/UNREACHABLE и leader=true; StopOneAsync чистит только свою отметку.
    [Fact]
    public async Task Heartbeats_DeriveStatusAndLeader_AndCleanup()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..8];
        await using var factory = new DockerEngineFactory();
        await using var docker = (DockerEngine)factory.Create("unix:///var/run/docker.sock");
        var scope = await BeginScenarioAsync(docker, guid, ct);
        var activeInstance = $"act-{guid}";
        var staleInstance = $"stl-{guid}";
        var unreachableInstance = $"unr-{guid}";
        var activeName = $"s3worker-{Guid.NewGuid().ToString("N")[..16]}";
        try
        {
            var store = new WorkerCoordinationStore(env.Gateway);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var entries = new (string Instance, bool LeaderClaim, long Unix)[]
            {
                (activeInstance, true, now),
                (staleInstance, false, now - 60),
                (unreachableInstance, false, now - 120),
            };
            foreach (var (instance, claim, unix) in entries)
            {
                scope.TrackHeartbeat(HeartbeatKey(instance));
                var wrote = await store.WriteHeartbeatAsync(
                    WorkerType, instance,
                    new WorkerHeartbeat($"https://{instance}:8080", claim, unix, now),
                    env.Endpoint, ct);
                wrote.IsSuccess.Should().BeTrue(wrote.Error?.Message);
            }

            var implementer = NewImplementer(docker);
            var status = await implementer.GetAddressAndStatusAsync(ct);
            status.IsSuccess.Should().BeTrue(status.Error?.Message);
            var byInstance = status.Value.ToDictionary(i => i.Instance, StringComparer.Ordinal);
            byInstance[activeInstance].Status.Should().Be(WorkerStatus.Active);
            byInstance[activeInstance].Leader.Should().BeTrue();
            byInstance[staleInstance].Status.Should().Be(WorkerStatus.Stale);
            byInstance[staleInstance].Leader.Should().BeFalse();
            byInstance[unreachableInstance].Status.Should().Be(WorkerStatus.Unreachable);
            byInstance[unreachableInstance].Leader.Should().BeFalse();

            // Атрибутированный контейнер с instance = activeInstance: StopOneAsync удаляет
            // только отметку этого экземпляра, две остальные остаются.
            var labels = WorkerAttribution.LabelsFor(WorkerType, activeInstance);
            var container = new DotNet.Testcontainers.Builders.ContainerBuilder(
                    EtcdNodeServicesEnvironment.ProbeImage)
                .WithName(activeName)
                .WithHostname(activeName)
                .WithNetwork(env.NetworkName)
                .WithNetworkAliases(activeName)
                .WithLabel(WorkerAttribution.ManagedKey, labels[WorkerAttribution.ManagedKey])
                .WithLabel(WorkerAttribution.TypeKey, labels[WorkerAttribution.TypeKey])
                .WithLabel(WorkerAttribution.InstanceKey, labels[WorkerAttribution.InstanceKey])
                .Build();
            await container.StartAsync(ct);
            scope.TrackContainer(activeName);

            var stopped = await implementer.StopOneAsync(ct);
            stopped.IsSuccess.Should().BeTrue(stopped.Error?.Message);
            var remaining = await store.ReadHeartbeatsAsync(WorkerType, env.Endpoint, ct);
            remaining.IsSuccess.Should().BeTrue(remaining.Error?.Message);
            remaining.Value.Should().NotContainKey(activeInstance);
            remaining.Value.Should().ContainKey(staleInstance);
            remaining.Value.Should().ContainKey(unreachableInstance);
        }
        finally
        {
            await scope.CleanupAsync();
        }
    }

    // 5. POST /api/admin-panel/keys (mTLS CN adminpanel) маскирует спец-пару.
    [Fact]
    public async Task EtcdBackupSecrets_AreRedactedInPanelKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..8];
        await using var factory = new DockerEngineFactory();
        await using var docker = (DockerEngine)factory.Create("unix:///var/run/docker.sock");
        // Живой лидер /etcd/leader нужен для /api/admin-panel/keys, поэтому
        // агентов не приостанавливаем; docker-мутаций s3worker здесь нет.
        var scope = await BeginScenarioAsync(docker, guid, ct, pauseFixtureAgents: false);
        try
        {
            var (adminCertPem, adminKeyPem) =
                ApiTlsCertificateFactory.IssueClient(
                    new ApiTlsCaMaterial(env.ApiCaPem, env.ApiCaKeyPem), "adminpanel", DateTimeOffset.UtcNow);
            var body = JsonSerializer.Serialize(
                new { prefixes = new[] { SettingsKeys.S3WorkerEtcdBackupPrefix } });
            var responseBody = await PostAdminPanelKeysAsync(adminCertPem, adminKeyPem, body, ct);

            responseBody.Contains(scope.AccessKey, StringComparison.Ordinal)
                .Should().BeFalse("panel keys response must not contain the seeded access key");
            responseBody.Contains(scope.SecretKey, StringComparison.Ordinal)
                .Should().BeFalse("panel keys response must not contain the seeded secret key");
            using var doc = JsonDocument.Parse(responseBody);
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            items.Should().HaveCount(2);
            foreach (var item in items)
            {
                item.GetProperty("error").GetString().Should().Be("value is redacted");
                item.TryGetProperty("value_b64", out _).Should().BeFalse();
                item.TryGetProperty("mod_revision", out _).Should().BeFalse();
                item.TryGetProperty("version", out _).Should().BeFalse();
            }
        }
        finally
        {
            await scope.CleanupAsync();
        }
    }

    // 6. Идемпотентность 409/404 и takeover новым экземпляром по свежему docker-факту.
    [Fact]
    public async Task Idempotency409And404_TakeoverByFact()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..8];
        await using var factory = new DockerEngineFactory();
        await using var docker = (DockerEngine)factory.Create("unix:///var/run/docker.sock");
        var scope = await BeginScenarioAsync(docker, guid, ct);
        try
        {
            await PutAsync(CountKey, "1", ct);
            var budget = new WorkerReconcileBudget();
            var implementer = NewImplementer(docker, budget);
            var started = await implementer.StartOneAsync(ct);
            started.IsSuccess.Should().BeTrue(started.Error?.Message);
            var names = await AttributedNamesAsync(docker, ct);
            foreach (var name in names)
                scope.TrackContainer(name);
            names.Should().HaveCount(1);
            var first = names[0];

            // Повтор в том же тике: бюджет уже списан → без docker-мутаций.
            var repeated = await implementer.StartOneAsync(ct);
            repeated.IsSuccess.Should().BeTrue(repeated.Error?.Message);
            (await AttributedNamesAsync(docker, ct)).Should().HaveCount(1);

            // Прямой повтор create с тем же именем: DockerEngine поглощает 409 "already exists" → успех.
            var inspect = await InspectAsync(first, ct);
            var config = inspect.GetProperty("Config");
            var labels = config.GetProperty("Labels").EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
            var containerEnv = config.GetProperty("Env").EnumerateArray()
                .Select(e => e.GetString() ?? "")
                .Select(line => line.Split('=', 2))
                .Where(parts => parts.Length == 2)
                .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
            var spec = new ContainerSpec(
                BranchImageTag.Image("datacluster/s3worker"), [], config.GetProperty("Hostname").GetString()!,
                containerEnv, Binds: [S3WorkerSpecBuilder.DockerSocketBind],
                Network: env.NetworkName,
                NetworkAliases: [first], RestartPolicy: "no", Labels: labels);
            var duplicateCreate = await docker.CreateContainerAsync(spec, first, ct);
            duplicateCreate.IsSuccess.Should().BeTrue(duplicateCreate.Error?.Message);
            (await AttributedNamesAsync(docker, ct)).Should().HaveCount(1);

            // Внешнее удаление + StopOneAsync: 404 идемпотентен, осиротевшая
            // отметка удаляется имплементером по свежему docker-факту.
            var instance = labels[WorkerAttribution.InstanceKey];
            var store = new WorkerCoordinationStore(env.Gateway);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var wrote = await store.WriteHeartbeatAsync(
                WorkerType, instance,
                new WorkerHeartbeat($"https://{first}:8080", false, now, now),
                env.Endpoint, ct);
            wrote.IsSuccess.Should().BeTrue(wrote.Error?.Message);
            scope.TrackHeartbeat(HeartbeatKey(instance));

            var removed = await docker.RemoveContainerAsync(first, force: true, ct);
            removed.IsSuccess.Should().BeTrue(removed.Error?.Message);
            var removedAgain = await docker.RemoveContainerAsync(first, force: true, ct);
            removedAgain.IsSuccess.Should().BeTrue(removedAgain.Error?.Message);
            scope.ForgetContainer(first);

            var staleStop = await NewImplementer(docker).StopOneAsync(ct);
            staleStop.IsSuccess.Should().BeTrue(staleStop.Error?.Message);
            var heartbeat = await env.Gateway.GetAsync(env.Endpoint, HeartbeatKey(instance), ct);
            heartbeat.IsSuccess.Should().BeTrue(heartbeat.Error?.Message);
            heartbeat.Value.Should().BeNull("heartbeat must be removed on 404 stop");

            // Takeover: новый экземпляр имплементера решает по свежему docker-факту.
            var takeover = NewImplementer(docker);
            var fact = await takeover.CompareDesiredWithFactAsync(ct);
            fact.IsSuccess.Should().BeTrue(fact.Error?.Message);
            fact.Value.State.Should().Be(WorkerReconcileState.StartOne);
            fact.Value.Actual.Should().Be(0);
            var recreated = await takeover.StartOneAsync(ct);
            recreated.IsSuccess.Should().BeTrue(recreated.Error?.Message);
            foreach (var name in await AttributedNamesAsync(docker, ct))
                scope.TrackContainer(name);
            (await AttributedNamesAsync(docker, ct)).Should().HaveCount(1);
        }
        finally
        {
            await scope.CleanupAsync();
        }
    }

    /// <summary>Владелец объектов сценария: телеметрия снимается ДО любого удаления,
    /// затем own-only чистка и ассерт чистоты при любом исходе.</summary>
    private sealed class OwnScope : IAsyncDisposable
    {
        private readonly S3WorkerImplementerLiveTests _owner;
        private readonly EtcdNodeServicesEnvironment _env;
        private readonly DockerEngine _docker;
        private readonly string? _originalClientJson;
        private readonly string _accessKey;
        private readonly string _secretKey;
        private readonly string _certPem;
        private readonly string _keyPem;
        private readonly bool _pauseFixtureAgents;
        private readonly HashSet<string> _containers = new(StringComparer.Ordinal);
        private readonly HashSet<string> _volumes = new(StringComparer.Ordinal);
        private readonly HashSet<string> _heartbeatKeys = new(StringComparer.Ordinal);
        private readonly HashSet<string> _exactKeys = new(StringComparer.Ordinal);

        public OwnScope(
            S3WorkerImplementerLiveTests owner,
            EtcdNodeServicesEnvironment env,
            DockerEngine docker,
            string guid,
            string? originalClientJson,
            string accessKey,
            string secretKey,
            string certPem,
            string keyPem,
            bool pauseFixtureAgents)
        {
            _owner = owner;
            _env = env;
            _docker = docker;
            Guid = guid;
            _originalClientJson = originalClientJson;
            _accessKey = accessKey;
            _secretKey = secretKey;
            _certPem = certPem;
            _keyPem = keyPem;
            _pauseFixtureAgents = pauseFixtureAgents;
        }

        public string Guid { get; }
        public string AccessKey => _accessKey;
        public string SecretKey => _secretKey;
        public string CertPem => _certPem;
        public string KeyPem => _keyPem;

        private async Task DeleteExactAsync(string key, CancellationToken ct)
        {
            var deleted = await _env.Gateway.DeleteAsync(_env.Endpoint, key, prefix: false, ct);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
        }

        public void TrackContainer(string name) => _containers.Add(name);
        public void ForgetContainer(string name) => _containers.Remove(name);
        public void TrackHeartbeat(string key) => _heartbeatKeys.Add(key);
        public void TrackExactKey(string key) => _exactKeys.Add(key);

        public async ValueTask DisposeAsync() => await CleanupAsync();

        public async Task CleanupAsync()
        {
            Exception? failure = null;
            var telemetryDir = Path.Combine(TelemetryRoot, Guid);
            // Снимаем count ДО телеметрии: лидер видит DESIRED_UNKNOWN и не
            // создаёт/не удаляет s3worker во время чистки.
            try { await DeleteExactAsync(CountKey, CancellationToken.None); }
            catch (Exception e) { failure ??= e; }
            if (_pauseFixtureAgents)
            {
                try { await _owner.PauseFixtureAgentsAsync(false, CancellationToken.None); }
                catch (Exception e) { failure ??= e; }
            }

            try
            {
                Directory.CreateDirectory(telemetryDir);
                foreach (var name in _containers.OrderBy(n => n, StringComparer.Ordinal))
                {
                    var logs = await ShellAsync($"logs --tail 20000 {name}", okWhenMissing: true);
                    await File.WriteAllTextAsync(Path.Combine(telemetryDir, name + ".log"),
                        Sanitize(logs),
                        CancellationToken.None);
                    var inspect = await ShellAsync($"inspect {name}", okWhenMissing: true);
                    if (inspect.Length > 0)
                    {
                        using var doc = JsonDocument.Parse(inspect);
                        foreach (var mount in doc.RootElement[0].GetProperty("Mounts").EnumerateArray())
                        {
                            if (mount.GetProperty("Type").GetString() == "volume"
                                && mount.TryGetProperty("Name", out var volumeName))
                                _volumes.Add(volumeName.GetString()!);
                        }

                        await File.WriteAllTextAsync(
                            Path.Combine(telemetryDir, name + ".inspect.json"),
                            SanitizeInspect(inspect), CancellationToken.None);
                    }
                }
            }
            catch (Exception e)
            {
                failure ??= e;
            }

            foreach (var name in _containers.OrderBy(n => n, StringComparer.Ordinal))
            {
                try
                {
                    var removed = await _docker.RemoveContainerAsync(name, force: true, CancellationToken.None);
                    if (!removed.IsSuccess)
                        throw new ApplicationException(removed.Error?.Message);
                }
                catch (Exception e)
                {
                    failure ??= e;
                }
            }

            foreach (var volume in _volumes.OrderBy(v => v, StringComparer.Ordinal))
            {
                try
                {
                    var labels = await _docker.GetVolumeLabelsAsync(volume, CancellationToken.None);
                    if (labels.IsSuccess && WorkerAttribution.IsAttributed(labels.Value, WorkerType))
                    {
                        var deleted = await _docker.DeleteVolumeAsync(volume, CancellationToken.None);
                        if (!deleted.IsSuccess)
                            throw new ApplicationException(deleted.Error?.Message);
                    }
                }
                catch (Exception e)
                {
                    failure ??= e;
                }
            }

            foreach (var key in _exactKeys.Concat(_heartbeatKeys).Distinct(StringComparer.Ordinal))
            {
                try { await DeleteExactAsync(key, CancellationToken.None); }
                catch (Exception e) { failure ??= e; }
            }

            // Восстановление исходного состояния clients/s3worker.
            try
            {
                if (_originalClientJson is null)
                    await DeleteExactAsync(ClientCertKey, CancellationToken.None);
                else
                    await _env.Gateway.PutAsync(
                        _env.Endpoint, ClientCertKey, _originalClientJson, null, CancellationToken.None);
            }
            catch (Exception e)
            {
                failure ??= e;
            }

            // Ассерт чистоты: ни одного своего контейнера, всех засеянных ключей нет,
            // чужие контейнеры фикстуры не затронуты.
            try
            {
                foreach (var name in _containers)
                {
                    var present = await ShellAsync($"inspect {name}", okWhenMissing: true);
                    present.Trim().Should().BeEmpty($"{name} must be removed by teardown");
                }

                foreach (var key in _exactKeys.Concat(_heartbeatKeys).Distinct(StringComparer.Ordinal))
                {
                    var read = await _env.Gateway.GetAsync(_env.Endpoint, key, CancellationToken.None);
                    read.IsSuccess.Should().BeTrue(read.Error?.Message);
                    read.Value.Should().BeNull($"{key} must be removed by teardown");
                }

                var clientNow = await _env.Gateway.GetAsync(_env.Endpoint, ClientCertKey, CancellationToken.None);
                clientNow.IsSuccess.Should().BeTrue(clientNow.Error?.Message);
                if (_originalClientJson is not null)
                    string.Equals(clientNow.Value?.Value, _originalClientJson, StringComparison.Ordinal)
                        .Should().BeTrue("clients/s3worker must be restored to its original state");
                else
                    (clientNow.Value?.Value ?? "").Contains("\"updated_by\":\"it\"", StringComparison.Ordinal)
                        .Should().BeFalse("scenario-seeded clients/s3worker must be removed");

                var fixtureNode = await ShellAsync($"inspect {_env.NodeName(1)}", okWhenMissing: true);
                fixtureNode.Should().NotBeEmpty("foreign fixture containers must remain untouched");
            }
            catch (Exception e)
            {
                failure ??= e;
            }

            if (failure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        /// <summary>Маскирует секреты в docker inspect по имени env-ключа (PEM в
        /// JSON экранирован как \n, поэтому текстовой замены сырых PEM недостаточно),
        /// затем дополнительно применяет текстовую санитизацию всех форм.</summary>
        private string SanitizeInspect(string raw)
        {
            try
            {
                if (JsonNode.Parse(raw) is JsonArray array)
                {
                    foreach (var item in array)
                    {
                        if (item?["Config"]?["Env"] is not JsonArray env)
                            continue;
                        for (var i = 0; i < env.Count; i++)
                        {
                            if (env[i]?.GetValue<string>() is not { } entry)
                                continue;
                            var separator = entry.IndexOf('=');
                            if (separator <= 0)
                                continue;
                            var key = entry[..separator];
                            if (key.StartsWith("S3WORKER_API__TLS__CLIENT_", StringComparison.Ordinal)
                                || key.StartsWith("S3W_ETCD_BACKUP_", StringComparison.Ordinal))
                                env[i] = key + "=<redacted>";
                        }
                    }

                    return Sanitize(array.ToJsonString());
                }
            }
            catch (JsonException)
            {
                // best-effort: возвращаемся к текстовой санитизации
            }

            return Sanitize(raw);
        }

        private string Sanitize(string raw)
        {
            var result = raw;
            foreach (var secret in new[]
                     {
                         _accessKey, _secretKey, _certPem, _keyPem, _env.ApiCaKeyPem,
                     })
            {
                if (string.IsNullOrEmpty(secret))
                    continue;
                foreach (var form in new[]
                         {
                             secret,
                             secret.Replace("\r\n", "\\r\\n", StringComparison.Ordinal),
                             secret.Replace("\n", "\\n", StringComparison.Ordinal),
                             JsonSerializer.Serialize(secret).Trim('"'),
                         })
                    result = result.Replace(form, "<redacted>", StringComparison.Ordinal);
            }

            return result;
        }
    }
}
