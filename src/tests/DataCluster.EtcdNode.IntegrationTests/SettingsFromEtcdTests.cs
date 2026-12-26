using System.Net;
using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.IntegrationTests.Docker;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

// Конфигурация из etcd (arch/etcdnode/01-agent.md §3): узел с МИНИМАЛЬНЫМ env
// (ETCD_ARGS + роль) читает /settings/** после посева; имя узла — hostname;
// серт API и client_ca_pem — из ключа /workers/api_tls/etcdnode.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EtcdSettingsCollection : ICollectionFixture<EtcdSettingsEnvironment>
{
    public const string Name = "etcdnode-settings-env";
}

public sealed class EtcdSettingsEnvironment : IAsyncLifetime
{
    public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];

    // Тестовый пароль харнесса (константа — живёт только в харнессе и памяти
    // агента; спека §6.1; значение не логируется).
    public const string TestPassword = "it-settings-pw-b503d2";

    public string NetworkName => $"etcds-{RunTag}-net";
    public const string NodeName = "node-a";

    private readonly INetwork _network;
    // Один ЖИВОЙ узел одновременно: старт нового гасит предыдущий (два etcd
    // на одном томе перехватывают flock друг у друга — etcd не поднимается).
    private readonly List<IContainer> _nodes = [];
    private readonly List<string> _volumeNames = [];
    private int _nodeSeq;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    public EtcdGateway Gateway { get; }

    public string Endpoint { get; private set; } = "";
    public string ApiEndpoint => $"https://localhost:{_apiPort}";
    private int _apiPort;

    public string ApiCaPem { get; private set; } = "";
    public string ApiCaKeyPem { get; private set; } = "";
    public string ServerCertPem { get; private set; } = "";
    public string ServerKeyPem { get; private set; } = "";
    public string ClientCertPem { get; private set; } = "";
    public string ClientKeyPem { get; private set; } = "";

    // Харнесс-серт CN etcdnode (задача 9): раздача пароля через хост-порт узла
    // (09-api-sections.md §2/§4) И env внутреннего клиентского серта узла
    // (01-agent.md §3).
    public string EtcdNodeClientCertPem { get; private set; } = "";
    public string EtcdNodeClientKeyPem { get; private set; } = "";

    public EtcdSettingsEnvironment()
    {
        _network = new NetworkBuilder().WithName(NetworkName).Build();
        var credentials = new EtcdCredentialStore();
        credentials.Set("root", TestPassword);
        Gateway = new EtcdGateway(_http, credentials);
    }

    // Узел с минимальным env (arch/etcdnode/01-agent.md §3): имя узла агент
    // вычисляет из hostname; TLS/CA передаются env-фоллбеком по указанию кейса.
    private IContainer BuildNode(bool clientCaInEnv)
    {
        var builder = new ContainerBuilder(BranchImageTag.Image("datacluster/etcdnode"))
            .WithNetwork(_network)
            .WithNetworkAliases(NodeName)
            .WithHostname(NodeName)
            .WithEnvironment("ETCD_ARGS",
                $"--name={NodeName} --data-dir=/etcd-data"
                + " --listen-client-urls=http://0.0.0.0:2379 --advertise-client-urls=http://node-a:2379"
                + " --listen-peer-urls=http://0.0.0.0:2380 --initial-advertise-peer-urls=http://node-a:2380"
                + $" --initial-cluster={NodeName}=http://node-a:2380 --initial-cluster-state=new")
            .WithEnvironment("ETCDNODE_ROLE", "external")
            .WithEnvironment("ETCDNODE_DOCKER__MODE", "Plain")
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__NAME", "local")
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__ENDPOINT", "unix:///run/etcdnode-no-docker.sock")
            .WithEnvironment("ETCDNODE_DOCKER__NETWORK", NetworkName)
            .WithEnvironment("ETCDNODE_DOCKER__IMAGES__ETCD_NODE", BranchImageTag.Image("datacluster/etcdnode"));
        if (clientCaInEnv)
        {
            builder = builder
                .WithEnvironment("ETCDNODE_API_TLS_CERT", ServerCertPem)
                .WithEnvironment("ETCDNODE_API_TLS_KEY", ServerKeyPem)
                .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CA", ApiCaPem);
        }
        // Внутренний клиентский серт CN etcdnode (01 §3) — при любом варианте
        // TLS-конфигурации кейса.
        builder = builder
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CERT", EtcdNodeClientCertPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_KEY", EtcdNodeClientKeyPem);

        var volData = $"{NetworkName}-{NodeName}-{_nodeSeq}-data";
        var volSnapshots = $"{NetworkName}-{NodeName}-{_nodeSeq}-snapshots";
        _volumeNames.Add(volData);
        _volumeNames.Add(volSnapshots);
        return builder
            .WithVolumeMount(volData, "/etcd-data")
            .WithVolumeMount(volSnapshots, "/snapshots")
            .WithPortBinding(2379, assignRandomHostPort: true)
            .WithPortBinding(8080, assignRandomHostPort: true)
            .Build();
    }

    public async Task StartNodeAsync(bool clientCaInEnv)
    {
        var ct = TestContext.Current.CancellationToken;
        await EnsureImageAsync(ct);
        (ApiCaPem, ApiCaKeyPem) = Api.TestPki.GenerateCa($"etcdnode-settings-{RunTag[..6]}");
        (ServerCertPem, ServerKeyPem) = Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, NodeName, "localhost");
        (ClientCertPem, ClientKeyPem) = Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "panel");
        (EtcdNodeClientCertPem, EtcdNodeClientKeyPem) =
            Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "etcdnode");
        await _network.CreateAsync(ct);
        if (_nodes.Count > 0)
            await _nodes[^1].DisposeAsync(); // стоп+удаление предыдущего узла
        _nodeSeq++;
        var node = BuildNode(clientCaInEnv);
        _nodes.Add(node);
        await node.StartAsync(ct);
        Endpoint = $"http://localhost:{node.GetMappedPublicPort(2379)}";
        _apiPort = (int)node.GetMappedPublicPort(8080);
        await WaitEtcdReadyAsync(ct);
        // Auth включается НЕ здесь: агент должен успеть прочитать /settings/**
        // (LoadAsync до Kestrel, gateway без кредов) при ВЫКЛЮЧЕННОМ auth —
        // иначе он зациклится на auth-ошибке и API не поднимется. Харнесс-auth
        // (включение + раздача пароля) исполняется в WaitApiReadyAsync — после
        // того как агент поднялся (паттерн п.1: auth после готовности API).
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

    // Раздача пароля агенту узла (задача 9 п.1): POST
    // https://<имя узла>:8080/api/etcd/password через хост-порт узла, харнесс-
    // серт CN etcdnode; ожидание 200 (повтор тем же паролем идемпотентен —
    // 200). Поллинг ≤30 с × 1 с — в пределах существующего ожидания старта
    // фикстуры; значение пароля не логируется.
    private async Task DistributePasswordAsync(CancellationToken ct)
    {
        var body = new StringContent(
            $$"""{"password":{{System.Text.Json.JsonSerializer.Serialize(TestPassword)}}}""",
            Encoding.UTF8, "application/json");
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
            BaseAddress = new Uri(ApiEndpoint),
            Timeout = TimeSpan.FromSeconds(5),
        };
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        string? last = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var response = await client.PostAsync("/api/etcd/password", body, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.OK)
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
            $"password delivery to {NodeName} did not return 200 within 30 s: {last}");
    }

    // Посев /settings/** + серта API (с client_ca_pem или без него — по кейсу).
    public async Task SeedSettingsAsync(bool withClientCa)
    {
        var ct = TestContext.Current.CancellationToken;
        var k = SettingsKeys.Prefix;
        var put = (string key, string value) => Gateway.PutAsync(Endpoint, key, value, null, ct);
        await put($"{k}mode", "docker");
        await put($"{k}docker/hosts/0/name", "local");
        await put($"{k}docker/hosts/0/endpoint", "unix:///run/etcdnode-no-docker.sock");
        await put($"{k}docker/network", NetworkName);
        await put($"{k}docker/image", BranchImageTag.Image("datacluster/etcdnode"));
        await put($"{k}etcdnode/thresholds/nodeBootSec", "60");
        await put($"{k}etcdnode/thresholds/nodeDeadSec", "300");
        await put($"{k}etcdnode/thresholds/healthIntervalSec", "15");
        await put($"{k}etcdnode/loops/scanIntervalSec", "2");
        await put($"{k}etcdnode/loops/keepaliveSec", "2");
        await put($"{k}etcdnode/loops/watchdog/enabled", "true");
        await put($"{k}etcdnode/loops/watchdog/multiplier", "2");
        await put($"{k}etcdnode/loops/watchdog/checkIntervalSec", "15");
        await put($"{k}etcdnode/snapshots/intervalMin", "360");
        await put($"{k}etcdnode/snapshots/minIntervalSec", "5");
        await put($"{k}etcdnode/snapshots/retryIntervalSec", "300");
        await put($"{k}etcdnode/snapshots/timeoutSec", "30");
        await put($"{k}etcdnode/snapshots/retentionFiles", "3");
        await put($"{k}etcdnode/snapshots/retentionObjects", "3");
        await put($"{k}etcdnode/snapshots/maintenanceIntervalMin", "60");
        var caField = withClientCa
            ? $",\"client_ca_pem\":{System.Text.Json.JsonSerializer.Serialize(ApiCaPem)},"
              + $"\"client_ca_key_pem\":{System.Text.Json.JsonSerializer.Serialize(ApiCaKeyPem)}"
            : "";
        await Gateway.PutAsync(Endpoint, EtcdDomainKeys.CertKey,
            $"{{\"cert_pem\":{System.Text.Json.JsonSerializer.Serialize(ServerCertPem)}," +
            $"\"key_pem\":{System.Text.Json.JsonSerializer.Serialize(ServerKeyPem)}{caField}," +
            $"\"updated_unix\":{DateTimeOffset.UtcNow.ToUnixTimeSeconds()},\"updated_by\":\"it-settings\"}}", null, ct);
    }

    public HttpClient CreateEtcdNodeApiClient()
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
        var pem = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(
            EtcdNodeClientCertPem, EtcdNodeClientKeyPem);
        handler.SslOptions.ClientCertificates =
        [
            System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                pem.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12), null),
        ];
        return new HttpClient(handler) { BaseAddress = new Uri(ApiEndpoint) };
    }

    private async Task WaitEtcdReadyAsync(CancellationToken ct)
    {
        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        for (var i = 0; i < 30; i++)
        {
            try
            {
                using var response = await probe.PostAsync(
                    Endpoint + "/v3/maintenance/status",
                    new StringContent("{}", Encoding.UTF8, "application/json"), ct);
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { }
            // Таймаут пробы — тоже транзиент: etcd может отвечать дольше 3 с,
            // пока контейнер грузится; прерывать ретрай на нём нельзя.
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
            await Task.Delay(1000, ct);
        }

        throw new TimeoutException("etcd of the settings node did not come up within 30 probes");
    }

    // Ожидание API узла ПОСЛЕ посева настроек (агент, поднявшийся раньше,
    // fail-fast'ится на пустом префиксе и перезапускается supervisord'ом).
    public async Task WaitApiReadyAsync(int budgetSec = 60)
    {
        var ct = TestContext.Current.CancellationToken;
        using var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
        var deadline = DateTimeOffset.UtcNow.AddSeconds(budgetSec);
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var response = await http.GetAsync(ApiEndpoint + "/healthz", ct);
                if (response.IsSuccessStatusCode)
                {
                    // API слушает (агент поднялся, прочитал /settings/** при
                    // выключенном auth) — харнесс-auth (задача 9 п.1): включение
                    // auth (учётка root ДО auth, 10 §6, решение 8.4) + раздача
                    // пароля; агент на повторной пробе уходит в ETCD_AUTH_ENABLED
                    // (ответ 8.2) и аутентифицируется.
                    await EnableAuthAsync(ct);
                    await DistributePasswordAsync(ct);
                    return;
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            await Task.Delay(1000, ct);
        }

        throw new TimeoutException($"agent API did not become ready within {budgetSec} s after settings seed");
    }

    public async Task<string> ContainerLogsAsync(IContainer node)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(
            "docker", $"logs --tail 20000 {node.Name.TrimStart('/')}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        var stdout = await process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        return stdout;
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        var ct = CancellationToken.None;
        // Телеметрия до удаления (канон телеметрии E2E).
        Directory.CreateDirectory($"/tmp/datacluster-etcds-it-{RunTag}");
        for (var i = 0; i < _nodes.Count; i++)
        {
            try
            {
                var logs = await ContainerLogsAsync(_nodes[i]);
                if (logs.Length > 0)
                    await File.WriteAllTextAsync(
                        $"/tmp/datacluster-etcds-it-{RunTag}/{NodeName}-{i + 1}.log", logs);
            }
            catch
            {
                // телеметрия — лучшее усилие
            }
        }

        if (Endpoint.Length > 0)
        {
            await Gateway.DeleteAsync(Endpoint, "/settings/", prefix: true, ct);
            await Gateway.DeleteAsync(Endpoint, "/etcd/", prefix: true, ct);
            await Gateway.DeleteAsync(Endpoint, "/workers/api_tls/etcdnode", prefix: false, ct);
        }

        _http.Dispose();
        foreach (var node in _nodes)
            await node.DisposeAsync();

        foreach (var name in _volumeNames)
            await RemoveVolumeAsync(name);
        await _network.DeleteAsync();

        // Ассерт чистоты прогона.
        var networkGone = await DockerInspectAsync($"network inspect {NetworkName}");
        networkGone.Should().BeEmpty($"network {NetworkName} must be deleted by teardown");
        foreach (var name in _volumeNames)
        {
            var volumeGone = await DockerInspectAsync($"volume inspect {name}");
            volumeGone.Should().BeEmpty($"volume {name} must be deleted by teardown");
        }
    }

    private static async Task<string> DockerInspectAsync(string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        var stdout = await process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        return process.ExitCode == 0 ? stdout : "";
    }

    private static async Task RemoveVolumeAsync(string name)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker", $"volume rm {name}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        await process.WaitForExitAsync(CancellationToken.None);
    }

    private static async Task EnsureImageAsync(CancellationToken ct)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker",
            $"image inspect {BranchImageTag.Image("datacluster/etcdnode")}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        await process.WaitForExitAsync(ct);
        if (process.ExitCode != 0)
            throw new ApplicationException(
                $"{BranchImageTag.Image("datacluster/etcdnode")} image is missing — static assets are not prepared. "
                + "Run: DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release");
    }
}

[Collection(EtcdSettingsCollection.Name)]
public sealed class SettingsFromEtcdTests(EtcdSettingsEnvironment env)
{
    [Fact]
    public async Task MinimalEnvNode_BootsFromEtcdSettings_NodeNameFromHostname()
    {
        var ct = TestContext.Current.CancellationToken;
        // Узел стартует с env без NODE_NAME/ADVERTISE_URL/TLS — читает /settings/**.
        await env.StartNodeAsync(clientCaInEnv: false);
        await env.SeedSettingsAsync(withClientCa: true);
        await env.WaitApiReadyAsync();

        // mTLS работает: серверный серт + клиентский CA — из ключа.
        using var client = env.CreateEtcdNodeApiClient();
        using var cfg = await client.GetAsync("/api/etcd/config", ct);
        cfg.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await cfg.Content.ReadAsStringAsync(ct);
        body.Should().Contain("\"source\":\"etcd\"", "configuration comes from /settings/**");
        body.Should().Contain("\"nodeBootSec\":60", "seeded threshold (60) replaces the default value");

        // Имя узла — hostname (ключи живости/дискавери по имени узла).
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var instance = await env.Gateway.GetAsync(env.Endpoint, $"/etcd/instances/{EtcdSettingsEnvironment.NodeName}", ct);
            if (instance.IsSuccess && instance.Value is not null)
            {
                instance.Value.Value.Trim('"').Should().Be(EtcdSettingsEnvironment.NodeName);
                return;
            }

            await Task.Delay(1000, ct);
        }

        throw new TimeoutException("agent did not claim /etcd/instances/<hostname> within 30 s");
    }

    [Fact]
    public async Task CertKeyWithoutClientCaPem_CaFallsBackToEnv()
    {
        var ct = TestContext.Current.CancellationToken;
        // Ключ серта без client_ca_pem (обратная совместимость): CA — env-фоллбек.
        await env.StartNodeAsync(clientCaInEnv: true);
        await env.SeedSettingsAsync(withClientCa: false);
        await env.WaitApiReadyAsync();

        using var client = env.CreateEtcdNodeApiClient();
        using var cfg = await client.GetAsync("/api/etcd/config", ct);
        cfg.StatusCode.Should().Be(HttpStatusCode.OK, "mTLS works with client CA from env fallback");
    }

    [Fact]
    public async Task InvalidLiveUpdate_IsRejectedByAgent()
    {
        // Поллер агента применяет только валидный набор: невалидное значение
        // ретенции ОТВЕРГАЕТСЯ (прежний снапшот жив), при этом поллер работает —
        // следующее валидное изменение применяется (иначе «отвергнуто»
        // неотличимо от «проигнорировано неработающим поллером»).
        var ct = TestContext.Current.CancellationToken;
        await env.StartNodeAsync(clientCaInEnv: false);
        await env.SeedSettingsAsync(withClientCa: true);
        await env.WaitApiReadyAsync();

        // 1) Невалидный набор (retentionFiles=1 < 3) — отвергается.
        await env.Gateway.PutAsync(env.Endpoint,
            "/settings/etcdnode/snapshots/retentionFiles", "1", null, ct);
        using var client = env.CreateEtcdNodeApiClient();
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        string? body = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var cfg = await client.GetAsync("/api/etcd/config", ct);
            body = await cfg.Content.ReadAsStringAsync(ct);
            if (body.Contains("\"retentionFiles\":3")) break;
            await Task.Delay(1000, ct);
        }

        body.Should().NotBeNull().And.Contain("\"retentionFiles\":3",
            "invalid retention is rejected, previous snapshot kept");

        // 2) Валидное изменение при восстановленном наборе — применяется:
        // доказывает, что поллер жив и пункт 1 был именно отвержением.
        await env.Gateway.PutAsync(env.Endpoint,
            "/settings/etcdnode/snapshots/retentionFiles", "3", null, ct);
        await env.Gateway.PutAsync(env.Endpoint,
            "/settings/etcdnode/thresholds/nodeBootSec", "15", null, ct);
        deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var cfg = await client.GetAsync("/api/etcd/config", ct);
            body = await cfg.Content.ReadAsStringAsync(ct);
            if (body.Contains("\"nodeBootSec\":15")) break;
            await Task.Delay(1000, ct);
        }

        body.Should().Contain("\"nodeBootSec\":15",
            "valid change is applied by the live poller (rejection in step 1 was real)");

        // Агент остаётся healthy: одна проверка после применённого изменения
        // (цикл до конца deadline крутился впустую ~15 с при каждом успехе).
        using var health = await client.GetAsync("/healthz", ct);
        health.IsSuccessStatusCode.Should().BeTrue("agent keeps serving after rejected and applied updates");
    }
}

// Bootstrap seed'а против живого etcd (bare etcd контура состава): member
// check → запись отсутствующих ключей; идемпотентность и гонка двух seed'ов.
[Collection(EtcdMembershipCollection.Name)]
public sealed class SeedBootstrapIntegrationTests(EtcdMembershipEnvironment env)
{
    [Fact]
    public async Task Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = env.Gateway;
        var settings = new Dictionary<string, string>
        {
            [SettingsKeys.Mode] = "docker",
            [SettingsKeys.DockerNetwork] = env.NetworkName,
            [SettingsKeys.ThresholdsNodeBootSec] = "100",
        };
        var certJson = """{"cert_pem":"C","key_pem":"K","client_ca_pem":"CA","updated_unix":1,"updated_by":"it"}""";
        var bootstrap = new DataCluster.EtcdNode.Core.Provisioning.Processes.SeedBootstrapProcess(
            gateway, env.Endpoint, settings, certJson, declaredNodes: 3, createdUnix: 1756500000);

        // Фазовый подход (задача 6): member check → запись отсутствующих ключей
        // (wrapper ExecuteAsync удалён; бутстрап ведёт EtcdAuthProcess).
        var check = await bootstrap.CheckMembersAsync(ct);
        check.IsSuccess.Should().BeTrue(check.Error?.Message);
        check.Value.OthersPresent.Should().BeFalse("single-member etcd — seed один");
        var first = await bootstrap.WriteMissingAsync(ct);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);

        var network = await gateway.GetAsync(env.Endpoint, SettingsKeys.DockerNetwork, ct);
        network.Value!.Value.Should().Be(env.NetworkName);
        (await gateway.GetAsync(env.Endpoint, EtcdDomainKeys.CertKey, ct)).Value!.Value.Should().Contain("client_ca_pem");
        (await gateway.GetAsync(env.Endpoint, EtcdDomainKeys.ConfigKey, ct)).Value!.Value
            .Should().Be("""{"nodes":3,"created_unix":1756500000}""");

        // Повторный bootstrap: существующие ключи не перезаписываются.
        var changed = new Dictionary<string, string>(settings)
        {
            [SettingsKeys.DockerNetwork] = "manual-network",
        };
        var secondProcess = new DataCluster.EtcdNode.Core.Provisioning.Processes.SeedBootstrapProcess(
            gateway, env.Endpoint, changed, certJson, declaredNodes: 3, createdUnix: 999);
        var secondCheck = await secondProcess.CheckMembersAsync(ct);
        secondCheck.Value.OthersPresent.Should().BeFalse();
        var second = await secondProcess.WriteMissingAsync(ct);
        second.IsSuccess.Should().BeTrue();
        (await gateway.GetAsync(env.Endpoint, SettingsKeys.DockerNetwork, ct)).Value!.Value
            .Should().Be(env.NetworkName, "existing keys are never overwritten by the bootstrap writer");
        (await gateway.GetAsync(env.Endpoint, EtcdDomainKeys.ConfigKey, ct)).Value!.Value
            .Should().Be("""{"nodes":3,"created_unix":1756500000}""", "declaration is written once (version==0)");

        // Чистка префиксов серии (own-only).
        await gateway.DeleteAsync(env.Endpoint, "/settings/", prefix: true, ct);
        await gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.CertKey, prefix: false, ct);
        await gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false, ct);
    }
}
