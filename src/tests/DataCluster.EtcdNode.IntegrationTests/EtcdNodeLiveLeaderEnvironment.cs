using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

// Отдельный live-leader контур (N27): три внешних узла-агента С docker-доступом
// (bind /var/run/docker.sock), полной конфигурацией ETCDNODE_* и уникальными
// на прогон именами node1-{RunTag}.. (совпадают с ETCDNODE_NODE_NAME и network
// alias). Используется SingleLeaderTests: живой лидер исполняет и доводку
// состава (создаёт managed-контейнеры etcd-node-<i>-<n>), и DR-слепки.
// Production orphan-cleanup различает установки по <i> (N27), поэтому до старта —
// fail-fast проверка отсутствия объектов СВОЕЙ установки etcd-node-<i>-* на хосте.
// Аутентификация (задача 9, паттерн п.1; ответ 8.1): после готовности контура
// харнесс в роли seed (10-etcd-auth.md §3) включает auth (учётка root ДО auth,
// 10 §6, решение 8.4) и раздаёт пароль агентам узлов через хост-порт их API
// (харнесс-серт CN etcdnode). Gateway фикстуры — с кредами (root + тестовый
// пароль); гонка «агент стартовал до auth» закрыта re-probe non-seed (8.2).
public sealed class EtcdNodeLiveLeaderEnvironment : IAsyncLifetime
{
    public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];

    // Идентификатор установки (16 бит, 4 hex) на прогон: харнесс в роли seed
    // публикует его в /settings/etcdnode/installationId до доводки состава.
    public ushort InstallationId { get; } = BinaryPrimitives.ReadUInt16BigEndian(
        RandomNumberGenerator.GetBytes(2));

    public string InstallationIdHex => InstallationId.ToString("x4", CultureInfo.InvariantCulture);

    // Тестовый пароль харнесса (константа — живёт только в харнессе и памяти
    // агентов; спека §6.1; значение не логируется).
    public const string TestPassword = "it-live-pw-4e8c11";

    public string NetworkName => $"etcdl-{RunTag}-net";

    private readonly INetwork _network;
    private readonly string[] _names;
    private readonly Dictionary<string, int> _etcdPorts = [];
    private readonly Dictionary<string, int> _apiPorts = [];
    private IContainer? _node1;
    private IContainer? _node2;
    private IContainer? _node3;
    private IContainer? _ownS3;
    private bool _failed;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    // При падении живого сценария teardown сохраняет контейнеры/тома/сеть для
    // разбора, сняв телеметрию; destructive cleanup после successful-пути не
    // выполняется.
    public void MarkFailed() => _failed = true;

    // Динамический: после рестарта контейнера (политика unless-stopped) Docker
    // Desktop может выдать новые host-порты — читаем фактический маппинг каждый раз.
    public string Endpoint => EndpointOf(_names[0]);

    public EtcdGateway Gateway { get; }

    public string ApiCaPem { get; private set; } = "";
    public string ApiCaKeyPem { get; private set; } = "";
    public string ServerCertPem { get; private set; } = "";
    public string ServerKeyPem { get; private set; } = "";
    public string ClientCertPem { get; private set; } = "";
    public string ClientKeyPem { get; private set; } = "";

    // Харнесс-серт CN etcdnode (задача 9): раздача пароля через хост-порт узла
    // (09-api-sections.md §2/§4) И env внутреннего клиентского серта узлов
    // (01-agent.md §3 — им живой лидер выдаёт пароль managed-узлам).
    public string EtcdNodeClientCertPem { get; private set; } = "";
    public string EtcdNodeClientKeyPem { get; private set; } = "";

    public EtcdNodeLiveLeaderEnvironment()
    {
        _names = [$"node1-{RunTag}", $"node2-{RunTag}", $"node3-{RunTag}"];
        _network = new NetworkBuilder().WithName(NetworkName).Build();
        var credentials = new EtcdCredentialStore();
        credentials.Set("root", TestPassword);
        Gateway = new EtcdGateway(_http, credentials);
    }

    public string NodeName(int i) => _names[i - 1];

    private string InitialCluster =>
        string.Join(",", _names.Select(n => $"{n}=http://{n}:2380"));

    private IContainer BuildNode(string name)
    {
        return new ContainerBuilder(BranchImageTag.Image("datacluster/etcdnode"))
            .WithName(name)
            .WithNetwork(_network)
            .WithNetworkAliases(name)
            .WithBindMount("/var/run/docker.sock", "/var/run/docker.sock")
            .WithEnvironment("ETCD_ARGS",
                $"--name={name} --data-dir=/etcd-data"
                + $" --listen-client-urls=http://0.0.0.0:2379 --advertise-client-urls=http://{name}:2379"
                + $" --listen-peer-urls=http://0.0.0.0:2380 --initial-advertise-peer-urls=http://{name}:2380"
                + $" --initial-cluster={InitialCluster} --initial-cluster-state=new")
            .WithEnvironment("ETCDNODE_ROLE", "external")
            .WithEnvironment("ETCDNODE_NODE_NAME", name)
            .WithEnvironment("ETCDNODE_API_ADVERTISE_URL", $"https://{name}:8080")
            .WithEnvironment("ETCDNODE_API_TLS_CERT", ServerCertPem)
            .WithEnvironment("ETCDNODE_API_TLS_KEY", ServerKeyPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CA", ApiCaPem)
            // Внутренний клиентский серт CN etcdnode (01 §3): живой лидер
            // выдаёт пароль managed-узлам (g-etcd-auth.md §3).
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CERT", EtcdNodeClientCertPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_KEY", EtcdNodeClientKeyPem)
            .WithEnvironment("ETCDNODE_DOCKER__MODE", "Plain")
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__NAME", "local")
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__ENDPOINT", "unix:///var/run/docker.sock")
            .WithEnvironment("ETCDNODE_DOCKER__NETWORK", NetworkName)
            .WithEnvironment("ETCDNODE_DOCKER__IMAGES__ETCD_NODE", BranchImageTag.Image("datacluster/etcdnode"))
            .WithEnvironment("ETCDNODE_THRESHOLDS__NODE_BOOT_SEC", "60")
            .WithEnvironment("ETCDNODE_LOOPS__SCAN_INTERVAL_SEC", "1")
            .WithEnvironment("ETCDNODE_LOOPS__KEEPALIVE_SEC", "2")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC", "1")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC", "5")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__TIMEOUT_SEC", "10")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__INTERVAL_MIN", "360")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETENTION_FILES", "3")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS", "3")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN", "60")
            .WithVolumeMount($"{NetworkName}-{name}-data", "/etcd-data")
            .WithVolumeMount($"{NetworkName}-{name}-snapshots", "/snapshots")
            .WithPortBinding(2379, assignRandomHostPort: true)
            .WithPortBinding(8080, assignRandomHostPort: true)
            .Build();
    }

    public string EndpointOf(string name)
        => $"http://localhost:{_etcdPorts[name]}";

    public string ApiEndpointOf(string name)
        => $"https://localhost:{_apiPorts[name]}";

    // Фактический host-порт после рестарта контейнера: Docker Desktop при
    // policy-рестарте пере-выделяет эфемерные порты (testcontainers кэширует
    // первоначальный маппинг), поэтому читаем `docker port` заново.
    public async Task RefreshNodePortsAsync(string name, CancellationToken ct)
    {
        var etcd = (await DockerCliAsync($"port {name} 2379/tcp")).Trim()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
        var api = (await DockerCliAsync($"port {name} 8080/tcp")).Trim()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
        _etcdPorts[name] = int.Parse(etcd.Split(':')[^1], System.Globalization.CultureInfo.InvariantCulture);
        _apiPorts[name] = int.Parse(api.Split(':')[^1], System.Globalization.CultureInfo.InvariantCulture);
        await Task.CompletedTask;
    }

    public HttpClient CreateApiClient(string name)
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12,
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    cert is System.Security.Cryptography.X509Certificates.X509Certificate2 c
                    && DataCluster.Shared.Tls.TlsChain.ValidateChain(c, DataCluster.Shared.Tls.TlsMaterial.LoadPem(ApiCaPem)),
            },
        };
        var pem = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(ClientCertPem, ClientKeyPem);
        handler.SslOptions.ClientCertificates = new System.Security.Cryptography.X509Certificates.X509CertificateCollection
        {
            System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                pem.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12), null),
        };
        return new HttpClient(handler) { BaseAddress = new Uri(ApiEndpointOf(name)) };
    }

    // mTLS-клиент с харнесс-сертом CN etcdnode (раздача пароля; секция
    // /api/etcd/* принимает CN etcdnode — 09-api-sections.md §2/§4).
    public HttpClient CreateEtcdNodeApiClient(string name)
        => CreateApiClientWithCert(name, EtcdNodeClientCertPem, EtcdNodeClientKeyPem);

    // mTLS-клиент с заданным клиентским сертом (CN — из серта; валидация
    // серверного серта — API-CA контура).
    public HttpClient CreateApiClientWithCert(string name, string certPem, string keyPem)
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12,
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    cert is System.Security.Cryptography.X509Certificates.X509Certificate2 c
                    && DataCluster.Shared.Tls.TlsChain.ValidateChain(c, DataCluster.Shared.Tls.TlsMaterial.LoadPem(ApiCaPem)),
                ClientCertificates = new System.Security.Cryptography.X509Certificates.X509CertificateCollection
                {
                    System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                        System.Security.Cryptography.X509Certificates.X509Certificate2
                            .CreateFromPem(certPem, keyPem)
                            .Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12), null),
                },
            },
        };
        return new HttpClient(handler) { BaseAddress = new Uri(ApiEndpointOf(name)) };
    }

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // Fail-fast precondition (N27): ищем только объекты СВОЕЙ установки
        // (etcd-node-<i>-*, где <i> идёт сразу после имени etcd-node);
        // чужие installationId не блокируют старт и не удаляются.
        var ownContainers = (await DockerAsync(
            $"ps -a --filter name=etcd-node-{InstallationIdHex}- --format \"{{{{.Names}}}}\"",
            okWhenMissing: false)).Trim();
        var ownVolumes = (await DockerAsync(
            $"volume ls --filter name=etcd-node-{InstallationIdHex}- --format \"{{{{.Name}}}}\"",
            okWhenMissing: false)).Trim();
        if (ownContainers.Length > 0 || ownVolumes.Length > 0)
            throw new InvalidOperationException(
                $"etcd-node-{InstallationIdHex}-* objects of this installation exist on the docker host — clean them manually "
                + $"before running live-leader tests; containers=[{ownContainers.Replace('\n', ',')}] "
                + $"volumes=[{ownVolumes.Replace('\n', ',')}]");

        await EnsureEtcdNodeImageAsync(ct);
        (ApiCaPem, ApiCaKeyPem) = Api.TestPki.GenerateCa("etcdnode-live-api");
        (ServerCertPem, ServerKeyPem) = Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, _names[0],
            new[] { _names[1], _names[2], "etcd-seed",
                EtcdNodeName.Format(InstallationId, 1),
                EtcdNodeName.Format(InstallationId, 2),
                EtcdNodeName.Format(InstallationId, 3) });
        (ClientCertPem, ClientKeyPem) = Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "panel");
        (EtcdNodeClientCertPem, EtcdNodeClientKeyPem) =
            Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "etcdnode");
        await _network.CreateAsync(ct);
        _node1 = BuildNode(_names[0]);
        _node2 = BuildNode(_names[1]);
        _node3 = BuildNode(_names[2]);
        await _node1.StartAsync(ct);
        await _node2.StartAsync(ct);
        await _node3.StartAsync(ct);
        foreach (var name in _names)
        {
            _etcdPorts[name] = Node(name).GetMappedPublicPort(2379);
            _apiPorts[name] = Node(name).GetMappedPublicPort(8080);
        }
        await WaitReadyAsync(ct);
        // Посев /settings/** + серта API (arch/etcdnode/00-etcd-contract.md §5):
        // managed-узлы, создаваемые живым лидером, стартуют с минимальным env и
        // читают конфигурацию из etcd; агенты, поднявшиеся до посева (fail-fast
        // на пустом префиксе), перезапускаются supervisord'ом (autorestart=true).
        await SeedContourSettingsAsync(ct);
        await WaitApiReadyAsync(ct);
        // Харнесс-auth (задача 9 п.1; бюджет — в пределах существующего
        // ожидания старта фикстуры, ≤100 с AGENTS.md; НОВЫХ бюджетов нет).
        await EnableAuthAsync(ct);
        await DistributePasswordAsync(ct, _names);
    }

    // Харнесс в роли seed (10-etcd-auth.md §3 «тестовый харнесс»): учётка root
    // (решение 8.4) ДО auth + роль root + включение auth (10 §6). Идемпотентно;
    // значение пароля не логируется.
    private async Task EnableAuthAsync(CancellationToken ct)
    {
        var add = await Gateway.AuthUserAddAsync(Endpoint, "root", TestPassword, ct);
        add.IsSuccess.Should().BeTrue(add.Error?.Message);
        var grant = await Gateway.AuthUserGrantRoleAsync(Endpoint, "root", "root", ct);
        grant.IsSuccess.Should().BeTrue(grant.Error?.Message);
        var enable = await Gateway.AuthEnableAsync(Endpoint, ct);
        enable.IsSuccess.Should().BeTrue(enable.Error?.Message);
    }

    // Раздача пароля агентам узлов (задача 9 п.1): POST
    // https://<имя узла>:8080/api/etcd/password через хост-порт узла, харнесс-
    // серт CN etcdnode; ожидание 200 (повтор тем же паролем идемпотентен —
    // 200). Поллинг ≤30 с × 1 с — в пределах существующего ожидания старта
    // фикстуры; значение пароля не логируется.
    private async Task DistributePasswordAsync(CancellationToken ct, string[] names)
    {
        var body = new StringContent(
            $$"""{"password":{{System.Text.Json.JsonSerializer.Serialize(TestPassword)}}}""",
            Encoding.UTF8, "application/json");
        foreach (var name in names)
        {
            using var client = CreateEtcdNodeApiClient(name);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            string? last = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                try
                {
                    using var response = await client.PostAsync("/api/etcd/password", body, ct);
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        last = null;
                        break;
                    }

                    last = $"HTTP {(int)response.StatusCode}";
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    last = e.Message; // сеть/рестарт агента — повтор
                }

                await Task.Delay(1000, ct);
            }

            last.Should().BeNull(
                $"password delivery to {name} did not return 200 within 30 s: {last}");
        }
    }

    // Посев ветки настроек контура (значения env-шаблона узлов) и ключа
    // /workers/api_tls/etcdnode (серверный серт + client_ca_pem/client_ca_key_pem).
    private async Task SeedContourSettingsAsync(CancellationToken ct)
    {
        var put = (string key, string value)
            => Gateway.PutAsync(Endpoint, key, value, null, ct);
        await put(SettingsKeys.InstallationId, InstallationIdHex);
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.Mode, "docker");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerHostName(0), "local");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerHostEndpoint(0), "unix:///var/run/docker.sock");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerNetwork, NetworkName);
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerImage, BranchImageTag.Image("datacluster/etcdnode"));
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsNodeBootSec, "60");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsNodeDeadSec, "300");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsHealthIntervalSec, "15");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsScanIntervalSec, "1");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsKeepaliveSec, "2");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogEnabled, "true");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogMultiplier, "2");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogCheckIntervalSec, "15");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsIntervalMin, "360");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsMinIntervalSec, "1");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetryIntervalSec, "5");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsTimeoutSec, "10");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetentionFiles, "3");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetentionObjects, "3");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsMaintenanceIntervalMin, "60");
        await Gateway.PutAsync(Endpoint, "/workers/api_tls/etcdnode",
            System.Text.Json.JsonSerializer.Serialize(new
            {
                cert_pem = ServerCertPem,
                key_pem = ServerKeyPem,
                client_ca_pem = ApiCaPem,
                client_ca_key_pem = ApiCaKeyPem,
                updated_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                updated_by = "it-live",
            }), null, ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_failed && _node1 is not null && _node2 is not null && _node3 is not null)
        {
            await Gateway.DeleteAsync(Endpoint, "/etcd/", prefix: true, CancellationToken.None);
            await Gateway.DeleteAsync(Endpoint, "/settings/", prefix: true, CancellationToken.None);
            await Gateway.DeleteAsync(Endpoint, "/s3/clusters/", prefix: true, CancellationToken.None);
            await Gateway.DeleteAsync(Endpoint, "/workers/api_tls/etcdnode", prefix: false, CancellationToken.None);
        }

        var telemetryDir = $"/tmp/datacluster-etcdl-it-{RunTag}";
        foreach (var name in _names)
        {
            try
            {
                var containerName = Node(name).Name.TrimStart('/');
                var logs = await DockerAsync($"logs --tail 20000 {containerName}", okWhenMissing: true);
                if (logs.Length > 0)
                {
                    Directory.CreateDirectory(telemetryDir);
                    await File.WriteAllTextAsync($"{telemetryDir}/{name}.log", logs);
                }
            }
            catch (Exception)
            {
                // телеметрия — лучшее усилие, teardown продолжается
            }
        }

        _http.Dispose();
        if (_failed)
            return;
        if (_node1 is { } node1) await node1.DisposeAsync();
        if (_node2 is { } node2) await node2.DisposeAsync();
        if (_node3 is { } node3) await node3.DisposeAsync();
        if (_ownS3 is { } ownS3) await ownS3.DisposeAsync();
        foreach (var name in _names)
        {
            await RemoveVolumeAsync($"{NetworkName}-{name}-data");
            await RemoveVolumeAsync($"{NetworkName}-{name}-snapshots");
        }
        await _network.DeleteAsync();
        await AssertCleanAsync();
    }

    private async Task AssertCleanAsync()
    {
        var attached = await DockerAsync(
            $"network inspect {NetworkName} --format \"{{{{len .Containers}}}}\"", okWhenMissing: true);
        attached.Trim().Should().BeOneOf("", "0",
            $"containers of {NetworkName} must be disposed before network teardown");
        (await DockerAsync($"network inspect {NetworkName}", okWhenMissing: true))
            .Should().BeEmpty($"network {NetworkName} must be deleted by teardown");
        foreach (var name in _names)
        {
            (await DockerAsync($"volume inspect {NetworkName}-{name}-data", okWhenMissing: true))
                .Should().BeEmpty($"volume {NetworkName}-{name}-data must be deleted by teardown");
            (await DockerAsync($"volume inspect {NetworkName}-{name}-snapshots", okWhenMissing: true))
                .Should().BeEmpty($"volume {NetworkName}-{name}-snapshots must be deleted by teardown");
        }
    }

    private static async Task<string> DockerAsync(string args, bool okWhenMissing)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        if (process.ExitCode == 0)
            return await stdoutTask;
        if (okWhenMissing)
            return "";
        throw new ApplicationException($"docker {args} exited {process.ExitCode}: {await stderrTask}");
    }

    private static async Task RemoveVolumeAsync(string name)
        => await DockerAsync($"volume rm {name}", okWhenMissing: false);

    public Task<string> DockerCliAsync(string args) => DockerAsync(args, okWhenMissing: false);

    // Own-only уборка managed-объектов live-leader теста (N4/N20): только
    // контейнеры, подключённые к НАШЕЙ сети NetworkName, с именем
    // etcd-node-<i>-<n> и <i> == InstallationId; тома — только для найденных
    // имён; ошибки не проглатываются молча — после
    // удаления проверяется отсутствие своих контейнеров/томов.
    public async Task CleanupOwnManagedObjectsAsync(CancellationToken ct)
    {
        var filter = $"ps -a --filter network={NetworkName} --filter name=etcd-node- --format \"{{{{.Names}}}}\"";
        var names = await DockerAsync(filter, okWhenMissing: true);
        var ownNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!EtcdNodeName.TryParse(name, out var parts) || parts.InstallationId != InstallationId)
                continue;
            ownNames.Add(parts.Name);
            await DockerAsync($"rm -f {name}", okWhenMissing: true);
        }
        foreach (var nodeName in ownNames)
        {
            foreach (var vol in new[] { $"{nodeName}-data", $"{nodeName}-snapshots" })
                await DockerAsync($"volume rm {vol}", okWhenMissing: true);
        }
        var remaining = await DockerAsync(filter, okWhenMissing: true);
        remaining.Trim().Should().BeEmpty($"own managed containers of {NetworkName} must be removed");
        foreach (var nodeName in ownNames)
        {
            (await DockerAsync($"volume inspect {nodeName}-data", okWhenMissing: true))
                .Trim().Should().BeEmpty($"{nodeName}-data must be removed");
            (await DockerAsync($"volume inspect {nodeName}-snapshots", okWhenMissing: true))
                .Trim().Should().BeEmpty($"{nodeName}-snapshots must be removed");
        }
    }

    private static async Task EnsureEtcdNodeImageAsync(CancellationToken ct)
    {
        try
        {
            await DockerAsync($"image inspect {BranchImageTag.Image("datacluster/etcdnode")}", okWhenMissing: false);
        }
        catch (ApplicationException)
        {
            throw new ApplicationException(
                $"{BranchImageTag.Image("datacluster/etcdnode")} image is missing — static assets are not prepared. "
                + "Run: DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release");
        }
    }

    private IContainer Node(string name) => name switch
    {
        var n when n == _names[0] => _node1 ?? throw new InvalidOperationException($"{name} is not built"),
        var n when n == _names[1] => _node2 ?? throw new InvalidOperationException($"{name} is not built"),
        var n when n == _names[2] => _node3 ?? throw new InvalidOperationException($"{name} is not built"),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    // Put-хелпер live-leader теста.
    public Task<Result> PutAsync(string key, string value)
        => Gateway.PutAsync(Endpoint, key, value, null, TestContext.Current.CancellationToken);

    public Task<Result<Kv?>> GetAsync(string key)
        => Gateway.GetAsync(Endpoint, key, TestContext.Current.CancellationToken);

    // N23: ожидание готовности /healthz (200 + Healthy/Degraded) с бюджетом 30 с.
    public static async Task<HttpResponseMessage> WaitHealthReadyAsync(HttpClient client, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        Exception? lastError = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                var response = await client.GetAsync("/healthz", ct);
                if (response.StatusCode == System.Net.HttpStatusCode.OK)
                {
                    var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
                    if (body is "Healthy" or "Degraded") return response;
                }
                response.Dispose();
            }
            catch (HttpRequestException e) { lastError = e; }
            catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { lastError = e; }
            await Task.Delay(500, ct);
        }
        throw new TimeoutException($"agent API /healthz did not become ready within 30 s: {lastError?.Message}");
    }

    public string OwnS3Endpoint { get; private set; } = "";

    public async Task StartOwnS3Async()
    {
        if (_ownS3 is not null)
            return;
        var ct = TestContext.Current.CancellationToken;
        _ownS3 = new ContainerBuilder("owns3:dev")
            .WithNetwork(_network)
            .WithNetworkAliases("owns3")
            .WithEnvironment("OWNS3_ROOT_USER", "it-root")
            .WithEnvironment("OWNS3_ROOT_PASSWORD", "it-root-password")
            .WithEnvironment("OWNS3_ACCESS_KEYS__0__ACCESSKEY", "eb-key")
            .WithEnvironment("OWNS3_ACCESS_KEYS__0__SECRETKEY", "eb-secret")
            .WithEnvironment("OWNS3_ACCESS_KEYS__0__POLICY", "read-write")
            .WithPortBinding(9000, assignRandomHostPort: true)
            .Build();
        await _ownS3.StartAsync(ct);
        OwnS3Endpoint = $"http://localhost:{_ownS3.GetMappedPublicPort(9000)}";
        await WaitOwnS3ReadyAsync(ct);
    }

    public async Task SeedEtcdBackupClusterAsync()
    {
        await StartOwnS3Async();
        var ct = TestContext.Current.CancellationToken;
        await EnsureSnapshotBucketAsync();
        var port = _ownS3!.GetMappedPublicPort(9000);
        await Gateway.PutAsync(Endpoint, "/s3/clusters/eb/config",
            $$"""{"platform":"owns3","nodes":1,"created_unix":1756500000,"etcd_backup":true}""",
            lease: null, ct);
        await Gateway.PutAsync(Endpoint, "/s3/clusters/eb/endpoints",
            $"owns3:9000,localhost:{port}", lease: null, ct);
        await Gateway.PutAsync(Endpoint, "/s3/clusters/eb/secrets",
            """{"root_user":"it-root","root_password":"it-root-password","access_keys":[{"name":"backups","access_key":"eb-key","secret_key":"eb-secret","policy":"read-write"}]}""",
            lease: null, ct);
    }

    private async Task EnsureSnapshotBucketAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var config = new AmazonS3Config
        {
            ServiceURL = OwnS3Endpoint,
            ForcePathStyle = true,
            Timeout = TimeSpan.FromSeconds(7.5),
            MaxErrorRetry = 0,
        };
        using var s3 = new AmazonS3Client(
            new Amazon.Runtime.BasicAWSCredentials("it-root", "it-root-password"), config);
        try
        {
            await s3.PutBucketAsync(new Amazon.S3.Model.PutBucketRequest
            {
                BucketName = DataCluster.Shared.Core.EtcdSnapshotBucket.Name,
                UseClientRegion = false,
            }, ct);
        }
        catch (AmazonS3Exception ex) when (ex.Message.Contains("already", StringComparison.OrdinalIgnoreCase))
        {
            // bucket уже существует — идемпотентно
        }
    }

    private async Task WaitOwnS3ReadyAsync(CancellationToken ct)
    {
        using var probeClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        for (var i = 0; i < 30; i++)
        {
            try
            {
                using var probe = await probeClient.GetAsync(OwnS3Endpoint + "/healthz", ct);
                if (probe.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // нода ещё поднимается — ждём следующей попытки
            }
            await Task.Delay(1000, ct);
        }
        throw new InvalidOperationException($"ownS3 at {OwnS3Endpoint} did not come up within 30 s");
    }

    private async Task WaitReadyAsync(CancellationToken ct)
    {
        using var probeClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        for (var i = 0; i < 30; i++)
        {
            try
            {
                using var probe = await probeClient.PostAsync(
                    Endpoint + "/v3/maintenance/status",
                    new StringContent("{}", Encoding.UTF8, "application/json"), ct);
                if (probe.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // контур ещё поднимается — ждём следующей попытки
            }
            await Task.Delay(1000, ct);
        }
        throw new InvalidOperationException($"etcd at {Endpoint} did not come up within 30 probes");
    }

    private async Task WaitApiReadyAsync(CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        foreach (var name in _names)
        {
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
            };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
            var url = ApiEndpointOf(name) + "/healthz";
            string? lastError = null;
            var ready = false;
            while (!ready && DateTimeOffset.UtcNow < deadline)
            {
                try
                {
                    using var response = await http.GetAsync(url, ct);
                    ready = true;
                }
                catch (HttpRequestException e)
                {
                    lastError = e.Message;
                    await Task.Delay(500, ct);
                }
                catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
                {
                    lastError = e.Message;
                    await Task.Delay(500, ct);
                }
            }
            if (!ready)
                throw new TimeoutException($"agent API {name} at {url} did not listen within 30 s: {lastError}");
        }
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EtcdNodeLiveLeaderCollection : ICollectionFixture<EtcdNodeLiveLeaderEnvironment>
{
    public const string Name = "etcdnode-live-leader-env";
}
