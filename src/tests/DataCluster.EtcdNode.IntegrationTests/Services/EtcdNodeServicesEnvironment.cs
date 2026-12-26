using System.Text.Json;
using System.Net;
using System.Globalization;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Services;

/// <summary>Коллекция T10/T11: общий контур и поочерёдные сценарии, каждый
/// делает reset только своих объектов (N16).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EtcdNodeServicesCollection : ICollectionFixture<EtcdNodeServicesEnvironment>
{
    public const string Name = "EtcdNodeServices";
}

/// <summary>Изолированное окружение сервисных интеграций (arch/testing/02-e2e-isolation.md):
/// три агента с docker-доступом в сети etcdn-svc-&lt;RunTag&gt;-net, все объекты
/// прогона имеют общий префикс, teardown снимает телеметрию до удаления и
/// ассертит чистоту etcd-префиксов, контейнеров, томов и сети.</summary>
/// Аутентификация (задача 9, паттерн п.1; ответ 8.1): после готовности контура
/// харнесс в роли seed (10-etcd-auth.md §3) включает auth (учётка root ДО auth,
/// 10 §6, решение 8.4) и раздаёт пароль агентам узлов через хост-порт их API
/// (харнесс-серт CN etcdnode). Gateway фикстуры — с кредами (root + тестовый
/// пароль); гонка «агент стартовал до auth» закрыта re-probe non-seed (8.2).
public sealed class EtcdNodeServicesEnvironment : IAsyncLifetime
{
    public const string ProbeImage = "192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21";

    // Тестовый пароль харнесса (константа — живёт только в харнессе и памяти
    // агентов; спека §6.1; значение не логируется).
    public const string TestPassword = "it-services-pw-1f7e90";

    public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];
    public string ObjectPrefix => $"etcdn-svc-{RunTag}";
    public string NetworkName => $"{ObjectPrefix}-net";
    public string NodeName(int index) => $"{ObjectPrefix}-node{index}";

    // Идентификатор установки (4 hex) для валидных managed-имён в SAN рига.
    public ushort InstallationId { get; } = ushort.Parse(
        Guid.NewGuid().ToString("N")[..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    public string InstallationIdHex => InstallationId.ToString("x4", CultureInfo.InvariantCulture);

    private readonly INetwork _network;
    private readonly IContainer?[] _nodes = new IContainer?[4];
    private readonly Dictionary<int, int> _etcdPorts = [];
    private readonly Dictionary<int, int> _apiPorts = [];
    private IContainer? _foreign;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public string Endpoint => $"http://localhost:{_etcdPorts[1]}";
    public string ApiEndpoint => $"https://localhost:{_apiPorts[1]}";
    public EtcdGateway Gateway { get; }

    public string ApiCaPem { get; private set; } = "";
    public string ApiCaKeyPem { get; private set; } = "";
    public string ServerCertPem { get; private set; } = "";
    public string ServerKeyPem { get; private set; } = "";
    public string BaselineServerJson { get; private set; } = "";
    public string ClientCertPem { get; private set; } = "";
    public string ClientKeyPem { get; private set; } = "";

    // Харнесс-серт CN etcdnode (задача 9): раздача пароля через хост-порт узла
    // (09-api-sections.md §2/§4) И env внутреннего клиентского серта узлов
    // (01-agent.md §3 — им лидер досылает пароль узлам после рестарта).
    public string EtcdNodeClientCertPem { get; private set; } = "";
    public string EtcdNodeClientKeyPem { get; private set; } = "";

    public EtcdNodeServicesEnvironment()
    {
        _network = new NetworkBuilder().WithName(NetworkName).Build();
        var credentials = new EtcdCredentialStore();
        credentials.Set("root", TestPassword);
        Gateway = new EtcdGateway(_http, credentials);
    }

    public string ServiceName(string scenario) => $"{ObjectPrefix}-svc-{scenario}";

    /// <summary>Фактическое имя контейнера сервиса: логический тип + идентификатор
    /// установки (arch/etcdnode/processes/e-services.md §3).</summary>
    public string ServiceContainerName(string scenario)
        => ContourServiceName.For(ServiceName(scenario), InstallationId);

    private string InitialCluster => string.Join(",", Enumerable.Range(1, 3)
        .Select(i => $"{NodeName(i)}=http://{NodeName(i)}:2380"));

    private IContainer BuildNode(int index)
    {
        var name = NodeName(index);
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
            // Внутренний клиентский серт CN etcdnode (01 §3): лидер досылает
            // пароль узлам (g-etcd-auth.md §3).
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CERT", EtcdNodeClientCertPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_KEY", EtcdNodeClientKeyPem)
            .WithEnvironment("ETCDNODE_DOCKER__MODE", "Plain")
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__NAME", "local")
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__ENDPOINT", "unix:///var/run/docker.sock")
            .WithEnvironment("ETCDNODE_DOCKER__NETWORK", NetworkName)
            .WithEnvironment("ETCDNODE_DOCKER__IMAGES__ETCD_NODE", BranchImageTag.Image("datacluster/etcdnode"))
            // Канон M §1: харнесс передаёт тег ветки в агент, чтобы имплементер
            // s3worker брал datacluster/s3worker:<branch-tag> из E2ePrepare.
            .WithEnvironment("DC_IMAGE_TAG", BranchImageTag.Current)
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
            .WithVolumeMount($"{ObjectPrefix}-node{index}-data", "/etcd-data")
            .WithVolumeMount($"{ObjectPrefix}-node{index}-snapshots", "/snapshots")
            .WithPortBinding(2379, assignRandomHostPort: true)
            .WithPortBinding(8080, assignRandomHostPort: true)
            .Build();
    }

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var nodeImage = BranchImageTag.Image("datacluster/etcdnode");
        await EnsureImageAsync(nodeImage, nodeImage);
        await EnsureImageAsync(ProbeImage, ProbeImage);
        (ApiCaPem, ApiCaKeyPem) = Api.TestPki.GenerateCa("etcdnode-services-it");
        (ServerCertPem, ServerKeyPem) = Api.TestPki.IssueCertificate(
            ApiCaPem, ApiCaKeyPem, NodeName(1),
            NodeName(2), NodeName(3), "etcd-seed", "localhost",
            EtcdNodeName.Format(InstallationId, 1),
            EtcdNodeName.Format(InstallationId, 2),
            EtcdNodeName.Format(InstallationId, 3));
        (ClientCertPem, ClientKeyPem) = Api.TestPki.IssueCertificate(
            ApiCaPem, ApiCaKeyPem, "panel");
        (EtcdNodeClientCertPem, EtcdNodeClientKeyPem) =
            Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "etcdnode");

        await _network.CreateAsync(ct);
        for (var i = 1; i <= 3; i++)
        {
            _nodes[i] = BuildNode(i);
            await _nodes[i]!.StartAsync(ct);
            _etcdPorts[i] = _nodes[i]!.GetMappedPublicPort(2379);
            _apiPorts[i] = _nodes[i]!.GetMappedPublicPort(8080);
        }

        await WaitEtcdReadyAsync(ct);
        await SeedSettingsAsync(ct);
        BaselineServerJson = (await Gateway.GetAsync(Endpoint, EtcdDomainKeys.CertKey, ct)).Value!.Value;
        await WaitApiReadyAsync(ct);
        // Харнесс-auth (задача 9 п.1; бюджет — в пределах существующего
        // ожидания старта фикстуры, ≤100 с AGENTS.md; НОВЫХ бюджетов нет).
        await EnableAuthAsync(ct);
        await DistributePasswordAsync(ct);
        _foreign = new ContainerBuilder(ProbeImage)
            .WithName($"{ObjectPrefix}-foreign")
            .WithNetwork(_network)
            .WithNetworkAliases($"{ObjectPrefix}-foreign")
            .Build();
        await _foreign.StartAsync(ct);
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
    private async Task DistributePasswordAsync(CancellationToken ct)
    {
        var body = new StringContent(
            $$"""{"password":{{System.Text.Json.JsonSerializer.Serialize(TestPassword)}}}""",
            System.Text.Encoding.UTF8, "application/json");
        for (var i = 1; i <= 3; i++)
        {
            using var handler = new SocketsHttpHandler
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
                                .CreateFromPem(EtcdNodeClientCertPem, EtcdNodeClientKeyPem)
                                .Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12), null),
                    },
                },
            };
            using var client = new HttpClient(handler)
            {
                BaseAddress = new Uri($"https://localhost:{_apiPorts[i]}"),
                Timeout = TimeSpan.FromSeconds(5),
            };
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
                $"password delivery to {NodeName(i)} did not return 200 within 30 s: {last}");
        }
    }

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        var put = async (string key, string value) => await Gateway.PutAsync(Endpoint, key, value, null, ct);
        await put(SettingsKeys.InstallationId, InstallationIdHex);
        await put(SettingsKeys.Mode, "docker");
        await put(SettingsKeys.DockerHostName(0), "local");
        await put(SettingsKeys.DockerHostEndpoint(0), "unix:///var/run/docker.sock");
        await put(SettingsKeys.DockerNetwork, NetworkName);
        await put(SettingsKeys.DockerImage, BranchImageTag.Image("datacluster/etcdnode"));
        await put(SettingsKeys.ThresholdsNodeBootSec, "60");
        await put(SettingsKeys.ThresholdsNodeDeadSec, "300");
        await put(SettingsKeys.ThresholdsHealthIntervalSec, "15");
        await put(SettingsKeys.LoopsScanIntervalSec, "1");
        await put(SettingsKeys.LoopsKeepaliveSec, "2");
        await put(SettingsKeys.LoopsWatchdogEnabled, "true");
        await put(SettingsKeys.LoopsWatchdogMultiplier, "2");
        await put(SettingsKeys.LoopsWatchdogCheckIntervalSec, "15");
        await put(SettingsKeys.SnapshotsIntervalMin, "360");
        await put(SettingsKeys.SnapshotsMinIntervalSec, "1");
        await put(SettingsKeys.SnapshotsRetryIntervalSec, "5");
        await put(SettingsKeys.SnapshotsTimeoutSec, "10");
        await put(SettingsKeys.SnapshotsRetentionFiles, "3");
        await put(SettingsKeys.SnapshotsRetentionObjects, "3");
        await put(SettingsKeys.SnapshotsMaintenanceIntervalMin, "60");
        await put(EtcdDomainKeys.CertKey, JsonSerializer.Serialize(new
        {
            cert_pem = ServerCertPem,
            key_pem = ServerKeyPem,
            client_ca_pem = ApiCaPem,
            client_ca_key_pem = ApiCaKeyPem,
            updated_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            updated_by = "it-services",
        }));
    }

    public async Task PutServiceDeclarationAsync(
        string name, string image, int? hostPort, bool apiClient)
    {
        var ct = TestContext.Current.CancellationToken;
        var put = async (string key, string value) => await Gateway.PutAsync(Endpoint, key, value, null, ct);
        if (hostPort is null)
            await Gateway.DeleteAsync(Endpoint, SettingsKeys.ServicePortHost(name, 0), prefix: false, ct);
        await put(SettingsKeys.ServiceImage(name), image);
        await put(SettingsKeys.ServiceCount(name), "1");
        await put(SettingsKeys.ServicePortContainer(name, 0), "2379");
        if (hostPort is { } port)
            await put(SettingsKeys.ServicePortHost(name, 0), port.ToString());
        await put(SettingsKeys.ServiceEnv(name, "SCENARIO"), name);
        if (apiClient)
            await put(SettingsKeys.ServiceApiClient(name), "true");
    }

    public async Task DeleteServiceDeclarationAsync(string name)
    {
        var ct = TestContext.Current.CancellationToken;
        await Gateway.DeleteAsync(
            Endpoint, $"{SettingsKeys.ServicesPrefix}{name}/", prefix: true, ct);
    }

    public async Task ResetScenarioAsync(string scenario)
    {
        var ct = TestContext.Current.CancellationToken;
        var name = ServiceName(scenario);
        var containerName = ServiceContainerName(scenario);
        await Gateway.DeleteAsync(
            Endpoint, $"{SettingsKeys.ServicesPrefix}{name}/", prefix: true, ct);
        // Клиентский серт сервиса — префиксно: лидер не удаляет ключи снятых
        // деклараций (f-api-tls §4), а сценарий "foreign" — префикс имени
        // "foreign-api" (тот же префикс в /settings/services/**); точечный
        // GetAsync ниже — range [key, PrefixEnd(key)) — захватил бы оставшийся
        // ключ соседнего сценария. Сброс своих клиентских сертов — префиксом.
        await Gateway.DeleteAsync(Endpoint, $"/workers/api_tls/clients/{name}", prefix: true, ct);
        await DockerAsync($"rm -f {containerName}", okWhenMissing: true);
        await DockerAsync($"volume rm {name}-data {name}-snapshots", okWhenMissing: true);

        var declaration = await Gateway.RangeAsync(
            Endpoint, $"{SettingsKeys.ServicesPrefix}{name}/", ct);
        declaration.IsSuccess.Should().BeTrue(declaration.Error?.Message);
        declaration.Value.Should().BeEmpty($"scenario {scenario} declaration must be reset");
        var client = await Gateway.GetAsync(Endpoint, $"/workers/api_tls/clients/{name}", ct);
        client.IsSuccess.Should().BeTrue(client.Error?.Message);
        client.Value.Should().BeNull($"scenario {scenario} client cert must be reset");
        var containerGone = await DockerAsync($"inspect {containerName}", okWhenMissing: true);
        containerGone.Should().BeEmpty($"scenario {scenario} container must be reset");
    }

    public async Task CleanupScenarioAsync(string scenario)
    {
        var ct = TestContext.Current.CancellationToken;
        var name = ServiceName(scenario);
        var containerName = ServiceContainerName(scenario);
        await DeleteServiceDeclarationAsync(name);
        await Gateway.DeleteAsync(Endpoint, $"/workers/api_tls/clients/{name}", prefix: true, ct);
        await DockerAsync($"rm -f {containerName}", okWhenMissing: true);
        await DockerAsync($"volume rm {name}-data {name}-snapshots", okWhenMissing: true);
    }

    public static int ProbeFreeTcpPort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    public async Task<DockerInspectDto> InspectServiceAsync(string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var raw = await DockerAsync($"inspect {name}", okWhenMissing: false);
        var array = JsonSerializer.Deserialize<DockerInspectDto[]>(raw)!;
        return array.Single();
    }

    public async Task<DockerInspectDto?> TryInspectServiceAsync(string name)
    {
        var raw = await DockerAsync($"inspect {name}", okWhenMissing: true);
        if (raw.Length == 0)
            return null;
        return JsonSerializer.Deserialize<DockerInspectDto[]>(raw)!.Single();
    }

    public async Task<bool> ServiceRunningAsync(string name)
    {
        var raw = await DockerAsync($"inspect {name}", okWhenMissing: true);
        if (raw.Length == 0) return false;
        var inspect = JsonSerializer.Deserialize<DockerInspectDto[]>(raw)!.Single();
        return inspect.State.Running;
    }

    // Takeover-кейс останавливает лидера по сценарию; возвращаем node1 в контур,
    // чтобы следующие кейсы серии не зависели от порядка исполнения.
    public async Task RestartNodeAsync(int index)
    {
        if (_nodes[index] is not { } node)
            return;
        var endpoint = _etcdPorts.TryGetValue(index, out var port)
            ? $"http://localhost:{port}" : "";
        if (endpoint.Length > 0 && (await Gateway.StatusAsync(endpoint, CancellationToken.None)).IsSuccess)
            return;

        await node.StartAsync(CancellationToken.None);
        _etcdPorts[index] = (int)node.GetMappedPublicPort(2379);
        _apiPorts[index] = (int)node.GetMappedPublicPort(8080);
        await WaitEtcdReadyAsync(CancellationToken.None);
    }

    public async Task<string> LeaderClaimAsync()
    {
        var endpoint = await ResolveLiveEtcdEndpointAsync()
                       ?? throw new ApplicationException("no live etcd endpoint for leader claim");
        var claim = await Gateway.GetAsync(endpoint, EtcdDomainKeys.LeaderKey, TestContext.Current.CancellationToken);
        claim.IsSuccess.Should().BeTrue(claim.Error?.Message);
        return claim.Value?.Value ?? "";
    }

    public async Task WaitForNewLeaderAsync(string previousClaim)
    {
        await PollUntilAsync(async () =>
        {
            var claim = await LeaderClaimAsync();
            return claim.Length > 0 && claim != previousClaim;
        }, "new /etcd/leader claim");
    }

    public static async Task PollUntilAsync(Func<Task<bool>> predicate, string what)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await predicate()) return;
            await Task.Delay(250, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"{what} was not reached within 30 s");
    }

    public async ValueTask DisposeAsync()
    {
        await TeardownAsync();
    }

    private async Task TeardownAsync()
    {
        var telemetryDir = $"/tmp/datacluster-etcdn-services-{RunTag}";
        await CaptureTelemetryAsync(telemetryDir);

        // Останавливаем только процессы агентов: etcd остаётся доступен для
        // own-only чистки, а keepalive/лидерские циклы не пересоздают ключи.
        for (var i = 1; i <= 3; i++)
        {
            if (_nodes[i] is { } node)
            {
                try { await DockerAsync($"exec {NodeName(i)} supervisorctl stop etcdnode", okWhenMissing: true); }
                catch { }
            }
        }

        var etcdEndpoint = await ResolveEtcdCleanupEndpointAsync();
        if (etcdEndpoint is { } cleanupEndpoint)
        {
            foreach (var prefix in new[] { "/settings/", "/etcd/", "/workers/api_tls/" })
            {
                var deleted = await Gateway.DeleteAsync(
                    cleanupEndpoint, prefix, prefix: true, CancellationToken.None);
                deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
            }
            await AssertEtcdPrefixesEmptyAsync(cleanupEndpoint);
        }
        else
        {
            throw new ApplicationException(
                "etcd endpoint is unavailable for own-only key cleanup");
        }

        if (_foreign is { } foreign)
            await foreign.DisposeAsync();
        for (var i = 1; i <= 3; i++)
        {
            if (_nodes[i] is { } node)
                await node.DisposeAsync();
        }

        var serviceContainers = await DockerAsync(
            $"ps -a --filter name={ObjectPrefix}-svc --format \"{{{{.Names}}}}\"", okWhenMissing: true);
        foreach (var name in serviceContainers.Split(
                     '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            await DockerAsync($"rm -f {name}", okWhenMissing: true);
        await DockerAsync($"rm -f {ObjectPrefix}-foreign", okWhenMissing: true);
        foreach (var index in Enumerable.Range(1, 3))
        {
            await DockerAsync($"volume rm {ObjectPrefix}-node{index}-data", okWhenMissing: true);
            await DockerAsync($"volume rm {ObjectPrefix}-node{index}-snapshots", okWhenMissing: true);
        }

        var ownServiceVolumes = await DockerAsync(
            $"volume ls --filter name={ObjectPrefix} --format \"{{{{.Name}}}}\"", okWhenMissing: true);
        foreach (var name in ownServiceVolumes.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            await DockerAsync($"volume rm {name}", okWhenMissing: true);

        await _network.DeleteAsync();
        await AssertDockerPrefixCleanAsync();
        _http.Dispose();
    }

    // Кейс takeover останавливает node1: чтение ключей не должно быть привязано
    // к одному host-порту, если кворум жив.
    private async Task<string?> ResolveLiveEtcdEndpointAsync()
    {
        for (var i = 1; i <= 3; i++)
        {
            if (!_etcdPorts.TryGetValue(i, out var port))
                continue;
            var endpoint = $"http://localhost:{port}";
            if ((await Gateway.StatusAsync(endpoint, CancellationToken.None)).IsSuccess)
                return endpoint;
        }

        return null;
    }

    private async Task<string> ResolveEtcdCleanupEndpointAsync()
    {
        for (var i = 1; i <= 3; i++)
        {
            if (!_etcdPorts.TryGetValue(i, out var port))
                continue;
            var endpoint = $"http://localhost:{port}";
            if ((await Gateway.StatusAsync(endpoint, CancellationToken.None)).IsSuccess)
                return endpoint;
        }

        for (var i = 1; i <= 3; i++)
        {
            if (_nodes[i] is not { } node)
                continue;
            try
            {
                await node.StartAsync(CancellationToken.None);
                _etcdPorts[i] = (int)node.GetMappedPublicPort(2379);
                var endpoint = $"http://localhost:{_etcdPorts[i]}";
                if ((await Gateway.StatusAsync(endpoint, CancellationToken.None)).IsSuccess)
                    return endpoint;
            }
            catch
            {
                // пробуем следующий узел контура
            }
        }

        return "";
    }

    private async Task CaptureTelemetryAsync(string telemetryDir)
    {
        try
        {
            var names = await DockerAsync(
                $"ps -a --filter name={ObjectPrefix} --format \"{{{{.Names}}}}\"", okWhenMissing: true);
            foreach (var name in names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var logs = await DockerAsync($"logs --tail 20000 {name}", okWhenMissing: true);
                var inspect = await DockerAsync($"inspect {name}", okWhenMissing: true);
                Directory.CreateDirectory(telemetryDir);
                await File.WriteAllTextAsync(Path.Combine(telemetryDir, $"{name}.log"), logs);
                await File.WriteAllTextAsync(Path.Combine(telemetryDir, $"{name}.inspect.json"), inspect);
            }
        }
        catch
        {
            // телеметрия — лучшее усилие, teardown продолжается
        }
    }

    public async Task AssertEtcdPrefixesEmptyAsync(string endpoint)
    {
        foreach (var prefix in new[] { "/settings/", "/etcd/", "/workers/api_tls/" })
        {
            var range = await Gateway.RangeAsync(endpoint, prefix, CancellationToken.None);
            range.IsSuccess.Should().BeTrue(range.Error?.Message);
            range.Value.Should().BeEmpty(
                $"own etcd prefix {prefix} must be empty; remaining=[{string.Join(",", range.Value.Select(k => k.Key))}]");
        }
    }

    private async Task AssertDockerPrefixCleanAsync()
    {
        // Docker REST/CLI может отдать коротко устаревший список томов сразу
        // после удаления: дожидаемся фактической чистоты, а не фиксируем
        // артефакт консистентности листинга.
        await PollUntilAsync(async () =>
        {
            var containers = await DockerAsync(
                $"ps -a --filter name={ObjectPrefix} --format \"{{{{.Names}}}}\"", okWhenMissing: true);
            var volumes = await DockerAsync(
                $"volume ls --filter name={ObjectPrefix} --format \"{{{{.Name}}}}\"", okWhenMissing: true);
            var networks = await DockerAsync(
                $"network ls --filter name={NetworkName} --format \"{{{{.Name}}}}\"", okWhenMissing: true);
            return containers.Trim().Length == 0
                   && volumes.Trim().Length == 0
                   && networks.Trim().Length == 0;
        }, $"own docker objects with prefix {ObjectPrefix} are removed");
    }

    private async Task WaitEtcdReadyAsync(CancellationToken ct)
    {
        await PollUntilAsync(async () =>
            (await Gateway.StatusAsync(Endpoint, ct)).IsSuccess, "etcd readiness");
    }

    private async Task WaitApiReadyAsync(CancellationToken ct)
    {
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
        await PollUntilAsync(async () =>
        {
            try
            {
                using var response = await http.GetAsync(ApiEndpoint + "/healthz", ct);
                return true;
            }
            catch
            {
                return false;
            }
        }, "agent API readiness");
    }

    private static async Task EnsureImageAsync(string image, string missingHintImage)
    {
        var missing = (await DockerAsync($"image inspect {image}", okWhenMissing: true)).Length == 0;
        if (missing)
            throw new ApplicationException(
                $"{image} image is missing — static assets are not prepared. Run: DOTNET_CLI_UI_LANGUAGE=en "
                + $"dotnet run --project src/tests/DataCluster.E2ePrepare -c Release");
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

    public sealed class DockerInspectDto
    {
        public string Id { get; set; } = "";
        public DockerStateDto State { get; set; } = new();
        public DockerConfigDto Config { get; set; } = new();
        public DockerNetworkSettingsDto NetworkSettings { get; set; } = new();
        public DockerHostConfigDto HostConfig { get; set; } = new();
    }

    public sealed class DockerHostConfigDto
    {
        public DockerRestartPolicyDto RestartPolicy { get; set; } = new();
    }

    public sealed class DockerRestartPolicyDto
    {
        public string Name { get; set; } = "";
    }

    public sealed class DockerStateDto
    {
        public bool Running { get; set; }
        public string? StartedAt { get; set; }
    }

    public sealed class DockerConfigDto
    {
        public string? Hostname { get; set; }
        public string[]? Env { get; set; }
        public Dictionary<string, string>? Labels { get; set; }
    }

    public sealed class DockerNetworkSettingsDto
    {
        public Dictionary<string, DockerNetworkDto>? Networks { get; set; }
        public Dictionary<string, List<DockerPortBindingDto>?>? Ports { get; set; }
    }

    public sealed class DockerNetworkDto
    {
        public string[]? Aliases { get; set; }
    }

    public sealed class DockerPortBindingDto
    {
        public string? HostIp { get; set; }
        public string? HostPort { get; set; }
    }
}
