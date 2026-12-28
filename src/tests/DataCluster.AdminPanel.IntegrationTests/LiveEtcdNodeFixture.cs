using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Tls;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>
/// Живой контур для одной интеграционной серии: in-process панель общается с настоящим
/// контейнером datacluster/etcdnode с тегом ветки (роль external, без docker.sock). Харнесс в роли
/// seed заполняет etcd каноническими ключами под контракт имён etcd-node-&lt;i&gt;-&lt;n&gt;,
/// включает auth и раздаёт пароль агенту. GUID во всех именах, динамические host-порты,
/// телеметрия снимается до удаления, при падении окружение сохраняется.
/// </summary>
public sealed class LiveEtcdNodeFixture : IAsyncLifetime
{
    // Пароли — константы только в харнессе; не логируются и не попадают в артефакты.
    public const string EtcdTestPassword = "it-live-node-pw-3f9a52";
    public const string PanelPassword = "adminpw";

    private readonly INetwork _network;
    private readonly IContainer _container;
    private readonly bool _withDockerSocket;
    private bool _failed;

    public LiveEtcdNodeFixture() : this(false)
    {
    }

    /// <summary>withDockerSocket — только для сценариев с атрибутированным
    /// контейнером воркера (process K проверяет docker-факт перед выдачей
    /// серверного серта); стандартные сценарии docker.sock не монтируют.</summary>
    internal LiveEtcdNodeFixture(bool withDockerSocket)
    {
        _withDockerSocket = withDockerSocket;
        RunTag = "dcadm-" + Guid.NewGuid().ToString("N")[..12];
        ContainerName = RunTag + "-node";
        NetworkName = "datacluster-test-" + RunTag;
        ArtifactsDir = "/tmp/datacluster-adminpanel-it-" + RunTag;
        NodeName = "node1-" + RunTag;
        InstallationId = Convert.ToHexString(RandomNumberGenerator.GetBytes(2)).ToLowerInvariant();
        NodeIds = ["7f3c9a21b4e60d58", "8f3c9a21b4e60d58", "9f3c9a21b4e60d58"];

        EtcdPort = ProbeFreeTcpPort();
        do
        {
            ApiPort = ProbeFreeTcpPort();
        }
        while (ApiPort == EtcdPort);
        EtcdEndpoint = $"http://127.0.0.1:{EtcdPort}";
        AgentUrl = $"https://localhost:{ApiPort}";

        (CaPem, CaKeyPem) = TestPki.GenerateCa();
        (ServerCertPem, ServerKeyPem) = TestPki.Issue(
            CaPem, CaKeyPem, "etcdnode", TestPki.ServerAuth,
            "etcd-seed", "localhost", "host.docker.internal");
        (ClientCertPem, ClientKeyPem) = TestPki.Issue(
            CaPem, CaKeyPem, "adminpanel", TestPki.ClientAuth);
        (EtcdNodeClientCertPem, EtcdNodeClientKeyPem) = TestPki.Issue(
            CaPem, CaKeyPem, "etcdnode", TestPki.ClientAuth);
        (PanelCertPem, PanelKeyPem) = TestPki.SelfSignedPanel("datacluster-panel");
        PasswordHash = PasswordHasher.Compute(PanelPassword, NetworkName);

        var credentials = new EtcdCredentialStore();
        credentials.Set("root", EtcdTestPassword);
        Gateway = new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(10) }, credentials);

        _network = new NetworkBuilder().WithName(NetworkName).Build();
        var builder = new ContainerBuilder(BranchImageTag.Image("datacluster/etcdnode"))
            .WithName(ContainerName)
            .WithNetwork(_network)
            .WithNetworkAliases(NodeName)
            .WithCleanUp(false)
            .WithPortBinding(EtcdPort, 2379)
            .WithPortBinding(ApiPort, 8080)
            .WithVolumeMount(NodeDataVolume, "/etcd-data")
            .WithVolumeMount(NodeSnapshotsVolume, "/snapshots")
            .WithEnvironment("ETCD_ARGS",
                $"--name={NodeName} --data-dir=/etcd-data"
                + " --listen-client-urls=http://0.0.0.0:2379"
                + $" --advertise-client-urls=http://{NodeName}:2379"
                + " --listen-peer-urls=http://0.0.0.0:2380"
                + $" --initial-advertise-peer-urls=http://{NodeName}:2380"
                + $" --initial-cluster={NodeName}=http://{NodeName}:2380"
                + " --initial-cluster-state=new")
            .WithEnvironment("ETCDNODE_ROLE", "external")
            .WithEnvironment("ETCDNODE_NODE_NAME", NodeName)
            .WithEnvironment("ETCDNODE_API_ADVERTISE_URL", AgentUrl)
            .WithEnvironment("ETCDNODE_API_TLS_CERT", ServerCertPem)
            .WithEnvironment("ETCDNODE_API_TLS_KEY", ServerKeyPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CA", CaPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CERT", EtcdNodeClientCertPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_KEY", EtcdNodeClientKeyPem)
            .WithEnvironment("ETCDNODE_DOCKER__MODE", "Plain")
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__NAME", "local")
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__ENDPOINT", DockerSocketEndpoint)
            .WithEnvironment("ETCDNODE_DOCKER__NETWORK", NetworkName)
            .WithEnvironment("ETCDNODE_DOCKER__IMAGES__ETCD_NODE", BranchImageTag.Image("datacluster/etcdnode"))
            .WithEnvironment("ETCDNODE_THRESHOLDS__NODE_BOOT_SEC", "60")
            .WithEnvironment("ETCDNODE_THRESHOLDS__NODE_DEAD_SEC", "300")
            .WithEnvironment("ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC", "15")
            .WithEnvironment("ETCDNODE_LOOPS__SCAN_INTERVAL_SEC", "1")
            .WithEnvironment("ETCDNODE_LOOPS__KEEPALIVE_SEC", "2")
            .WithEnvironment("ETCDNODE_LOOPS__WATCHDOG__ENABLED", "true")
            .WithEnvironment("ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER", "2")
            .WithEnvironment("ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC", "15")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__INTERVAL_MIN", "360")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC", "1")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC", "5")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__TIMEOUT_SEC", "10")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETENTION_FILES", "3")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS", "3")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN", "60");
        if (withDockerSocket)
            builder = builder.WithBindMount("/var/run/docker.sock", "/var/run/docker.sock");
        _container = builder.Build();
    }

    public string DockerSocketEndpoint => _withDockerSocket
        ? "unix:///var/run/docker.sock"
        : "unix:///run/etcdnode-no-docker.sock";

    public string RunTag { get; }
    public string ContainerName { get; }
    public string NetworkName { get; }
    public string ArtifactsDir { get; }
    public string NodeName { get; }
    public string InstallationId { get; }
    public string[] NodeIds { get; }

    public int EtcdPort { get; }
    public int ApiPort { get; }
    public string EtcdEndpoint { get; }
    public string AgentUrl { get; }
    public string DiscoveryUrl => AgentUrl;

    public string NodeDataVolume => NetworkName + "-node-data";
    public string NodeSnapshotsVolume => NetworkName + "-node-snapshots";

    public string CaPem { get; }
    public string CaKeyPem { get; }
    public string ServerCertPem { get; }
    public string ServerKeyPem { get; }
    public string ClientCertPem { get; }
    public string ClientKeyPem { get; }
    public string EtcdNodeClientCertPem { get; }
    public string EtcdNodeClientKeyPem { get; }
    public string PanelCertPem { get; }
    public string PanelKeyPem { get; }
    public string PasswordHash { get; }
    public EtcdGateway Gateway { get; }

    public string ManagedName(int index) => $"etcd-node-{InstallationId}-{NodeIds[index]}";

    public void MarkFailed() => _failed = true;

    public async ValueTask InitializeAsync()
    {
        var sw = Stopwatch.StartNew();
        var ct = TestContext.Current.CancellationToken;
        try
        {
            await _network.CreateAsync(ct);
            await _container.StartAsync(ct);
            await WaitReadyAsync(ct);
            await PhaseAsync("etcdnode start", sw);

            sw.Restart();
            await SeedAsync(ct);
            await WaitApiHealthAsync(ct);
            await EnableAuthAsync(ct);
            await DistributePasswordAsync(ct);
            await WaitAgentAuthenticatedAsync(ct);
            await PhaseAsync("etcdnode seed and auth", sw);
        }
        catch
        {
            _failed = true;
            throw;
        }
    }

    public static int ProbeFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>mTLS-клиент к API агента: проверка сервера по CA контура,
    /// опциональный клиентский серт (CN adminpanel / etcdnode).</summary>
    public HttpClient CreateApiClient(string? certPem = null, string? keyPem = null)
    {
        var ssl = new SslClientAuthenticationOptions
        {
            EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12,
            RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is X509Certificate2 cert
                && TlsChain.ValidateChain(cert, TlsMaterial.LoadPem(CaPem)),
        };
        if (certPem is not null && keyPem is not null)
            ssl.ClientCertificates = new X509CertificateCollection { TestPki.LoadPair(certPem, keyPem) };

        return new HttpClient(new SocketsHttpHandler { SslOptions = ssl })
        {
            BaseAddress = new Uri(AgentUrl),
        };
    }

    public HttpClient CreateAdminPanelApiClient()
        => CreateApiClient(ClientCertPem, ClientKeyPem);

    public HttpClient CreateEtcdNodeApiClient()
        => CreateApiClient(EtcdNodeClientCertPem, EtcdNodeClientKeyPem);

    /// <summary>Останавливает агент (и его etcd) для проверки сохранения последнего списка discovery.</summary>
    public async Task StopAgentAsync()
    {
        var exit = await RunDockerAsync(["stop", ContainerName], "docker-stop.txt");
        exit.Should().Be(0, "own agent container must stop cleanly");
    }

    public async ValueTask DisposeAsync()
    {
        var sw = Stopwatch.StartNew();
        try
        {
            if (_failed)
            {
                await CaptureArtifactsAsync("failed");
                await WriteCleanupReadmeAsync();
                return;
            }

            await CaptureArtifactsAsync("success");
            await _container.DisposeAsync();
            await RunDockerAsync(["rm", "-f", ContainerName], "docker-rm.txt");
            await RunDockerAsync(["volume", "rm", NodeDataVolume, NodeSnapshotsVolume], "docker-volume-rm.txt");
            await _network.DeleteAsync();
            AssertCleanup();
            await PhaseAsync("teardown", sw);
        }
        catch
        {
            await CaptureArtifactsAsync("teardown-error");
            await WriteCleanupReadmeAsync();
            throw;
        }
    }

    private async Task WaitReadyAsync(CancellationToken ct)
    {
        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        for (var i = 0; i < 30; i++)
        {
            try
            {
                using var response = await probe.PostAsync(
                    EtcdEndpoint + "/v3/maintenance/status",
                    new StringContent("{}", Encoding.UTF8, "application/json"), ct);
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // etcd ещё поднимается
            }

            await Task.Delay(1000, ct);
        }

        throw new InvalidOperationException(
            $"etcd at {EtcdEndpoint} did not become ready within 30 probes; artifacts: {ArtifactsDir}");
    }

    private async Task WaitApiHealthAsync(CancellationToken ct)
    {
        using var probe = CreateApiClient();
        probe.Timeout = TimeSpan.FromSeconds(1);
        for (var i = 0; i < 30; i++)
        {
            try
            {
                using var response = await probe.GetAsync("/healthz", ct);
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // агент ещё поднимается
            }

            await Task.Delay(1000, ct);
        }

        throw new InvalidOperationException(
            $"agent API at {AgentUrl}/healthz did not become ready within 30 probes; artifacts: {ArtifactsDir}");
    }

    private async Task SeedAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var put = (string key, string value) => Gateway.PutAsync(EtcdEndpoint, key, value, null, ct);

        await put("/settings/mode", "docker");
        await put("/settings/docker/hosts/0/name", "local");
        await put("/settings/docker/hosts/0/endpoint", DockerSocketEndpoint);
        await put("/settings/docker/network", NetworkName);
        await put("/settings/docker/image", BranchImageTag.Image("datacluster/etcdnode"));
        await put("/settings/etcdnode/installationId", InstallationId);
        await put("/settings/etcdnode/thresholds/nodeBootSec", "60");
        await put("/settings/etcdnode/thresholds/nodeDeadSec", "300");
        await put("/settings/etcdnode/thresholds/healthIntervalSec", "15");
        await put("/settings/etcdnode/loops/scanIntervalSec", "1");
        await put("/settings/etcdnode/loops/keepaliveSec", "2");
        await put("/settings/etcdnode/loops/watchdog/enabled", "true");
        await put("/settings/etcdnode/loops/watchdog/multiplier", "2");
        await put("/settings/etcdnode/loops/watchdog/checkIntervalSec", "15");
        await put("/settings/etcdnode/snapshots/intervalMin", "360");
        await put("/settings/etcdnode/snapshots/minIntervalSec", "1");
        await put("/settings/etcdnode/snapshots/retryIntervalSec", "5");
        await put("/settings/etcdnode/snapshots/timeoutSec", "10");
        await put("/settings/etcdnode/snapshots/retentionFiles", "3");
        await put("/settings/etcdnode/snapshots/retentionObjects", "3");
        await put("/settings/etcdnode/snapshots/maintenanceIntervalMin", "60");

        await put("/workers/api_tls/etcdnode", JsonSerializer.Serialize(new
        {
            cert_pem = ServerCertPem,
            key_pem = ServerKeyPem,
            client_ca_pem = CaPem,
            client_ca_key_pem = CaKeyPem,
            updated_unix = now,
            updated_by = "it-live",
        }));
        await put("/workers/api_tls/clients/adminpanel", JsonSerializer.Serialize(new
        {
            cert_pem = ClientCertPem,
            key_pem = ClientKeyPem,
            updated_unix = now,
            updated_by = "etcdnode",
        }));
        await put("/settings/adminpanel/auth/passwordHash", PasswordHash);
        await put("/settings/adminpanel/tls/cert", PanelCertPem);
        await put("/settings/adminpanel/tls/key", PanelKeyPem);
        await put("/settings/services/adminpanel/api-client", "true");
        await put("/etcd/config", $$"""{"nodes":0,"created_unix":{{now}}}""");
        for (var i = 0; i < NodeIds.Length; i++)
        {
            await put($"/etcd/nodes/{NodeIds[i]}/state", "RUNNING");
            await put($"/etcd/nodes/{NodeIds[i]}/placed_on", "local");
            await put($"/etcd/nodes/used/{ManagedName(i)}", NodeIds[i]);
        }

        await put("/etcd/snapshots",
            """{"state":"OK","last_uploaded_unix":1759330000,"last_object":"etcd/snapshot.db","last_sha256":"abc","size_bytes":2048,"interval_min":60}""");
    }

    private async Task EnableAuthAsync(CancellationToken ct)
    {
        var add = await Gateway.AuthUserAddAsync(EtcdEndpoint, "root", EtcdTestPassword, ct);
        add.IsSuccess.Should().BeTrue(add.Error?.Message);
        var grant = await Gateway.AuthUserGrantRoleAsync(EtcdEndpoint, "root", "root", ct);
        grant.IsSuccess.Should().BeTrue(grant.Error?.Message);
        var enable = await Gateway.AuthEnableAsync(EtcdEndpoint, ct);
        enable.IsSuccess.Should().BeTrue(enable.Error?.Message);
    }

    private async Task DistributePasswordAsync(CancellationToken ct)
    {
        using var client = CreateEtcdNodeApiClient();
        var body = new StringContent(
            $$"""{"password":{{JsonSerializer.Serialize(EtcdTestPassword)}}}""",
            Encoding.UTF8, "application/json");
        for (var i = 0; i < 30; i++)
        {
            try
            {
                using var response = await client.PostAsync("/api/etcd/password", body, ct);
                if (response.StatusCode == HttpStatusCode.OK)
                    return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // агент ещё перезагружает конфигурацию после auth
            }

            await Task.Delay(1000, ct);
        }

        throw new InvalidOperationException(
            $"password delivery to {AgentUrl} did not return 200 within 30 s; artifacts: {ArtifactsDir}");
    }

    private async Task WaitAgentAuthenticatedAsync(CancellationToken ct)
    {
        using var client = CreateEtcdNodeApiClient();
        for (var i = 0; i < 30; i++)
        {
            var apiOk = false;
            try
            {
                using var response = await client.GetAsync("/api/etcd/config", ct);
                apiOk = response.StatusCode == HttpStatusCode.OK
                    && (await response.Content.ReadAsStringAsync(ct)).Contains("\"source\":\"etcd\"", StringComparison.Ordinal);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // агент ещё перезапускается после auth
            }

            var discovery = await Gateway.GetAsync(EtcdEndpoint, $"/etcd/api/{NodeName}", ct);
            var hasApiKey = discovery.IsSuccess
                && discovery.Value is { } kv
                && kv.Value.Contains("\"url\"", StringComparison.Ordinal)
                && kv.Value.Contains("\"instance\"", StringComparison.Ordinal);
            if (apiOk && hasApiKey)
                return;

            await Task.Delay(1000, ct);
        }

        throw new InvalidOperationException(
            $"agent at {AgentUrl} did not reload config and publish /etcd/api/{NodeName} within 30 s; artifacts: {ArtifactsDir}");
    }

    private async Task CaptureArtifactsAsync(string reason, bool writeReason = true)
    {
        Directory.CreateDirectory(ArtifactsDir);
        if (writeReason)
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "reason.txt"), reason);
        await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "environment.txt"),
            $"runTag={RunTag}\ncontainer={ContainerName}\nnetwork={NetworkName}\n"
            + $"node={NodeName}\netcdPort={EtcdPort}\napiPort={ApiPort}\n"
                + $"dockerSockMounted={_withDockerSocket.ToString().ToLowerInvariant()}\n"
            + "envNames=ETCD_ARGS,ETCDNODE_ROLE,ETCDNODE_NODE_NAME,ETCDNODE_API_ADVERTISE_URL,"
            + "ETCDNODE_API_TLS_CERT,ETCDNODE_API_TLS_KEY,ETCDNODE_API_TLS_CLIENT_CA,"
            + "ETCDNODE_API_TLS_CLIENT_CERT,ETCDNODE_API_TLS_CLIENT_KEY,"
            + "ETCDNODE_DOCKER__MODE,ETCDNODE_DOCKER__HOSTS__0__NAME,"
            + "ETCDNODE_DOCKER__HOSTS__0__ENDPOINT,ETCDNODE_DOCKER__NETWORK,"
            + "ETCDNODE_DOCKER__IMAGES__ETCD_NODE\n");
        // Только несекретные поля; полный inspect с переменными окружения (PEM) не сохраняется.
        var safeFormat = "{{.Id}} {{.Name}} {{.State.Status}} "
            + "{{json .NetworkSettings.Ports}} {{json .HostConfig.RestartPolicy}} {{json .Mounts}}";
        await RunDockerAsync(["inspect", "--format", safeFormat, ContainerName], "docker-inspect-safe.txt");
        await RunDockerLogsAsync("docker-logs.txt");
        await RunDockerAsync(["ps", "-a"], "docker-ps.txt");
        await RunDockerAsync(["network", "ls"], "docker-network-ls.txt");
        await RunDockerAsync(["volume", "ls"], "docker-volume-ls.txt");
    }

    private async Task WriteCleanupReadmeAsync()
        => await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "README-cleanup.txt"),
            $"# Ручная зачистка прогона {RunTag}\n"
            + $"docker rm -f {ContainerName}\n"
            + $"docker volume rm {NodeDataVolume} {NodeSnapshotsVolume}\n"
            + $"docker network rm {NetworkName}\n"
            + $"# артефакты: {ArtifactsDir}\n"
            + "# удаление — только после разбора логов\n");

    private async Task RunDockerLogsAsync(string fileName)
    {
        try
        {
            var psi = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("logs");
            psi.ArgumentList.Add(ContainerName);
            using var process = Process.Start(psi)!;
            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            await File.WriteAllTextAsync(
                Path.Combine(ArtifactsDir, fileName),
                "=== stdout ===\n" + stdout + "\n=== stderr ===\n" + stderr);
        }
        catch (Exception e)
        {
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, fileName), e.ToString());
        }
    }

    private async Task<int> RunDockerAsync(string[] args, string fileName)
    {
        try
        {
            Directory.CreateDirectory(ArtifactsDir);
            var psi = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi)!;
            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, fileName), stdout + stderr);
            return process.ExitCode;
        }
        catch (Exception e)
        {
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, fileName), e.ToString());
            return -1;
        }
    }

    private void AssertCleanup()
    {
        DockerList("ps", "-a", "--filter", $"name={ContainerName}", "--format", "{{.Names}}")
            .Should().BeEmpty("own container must be removed after a successful teardown");
        DockerList("network", "ls", "--filter", $"name={NetworkName}", "--format", "{{.Name}}")
            .Should().BeEmpty("own network must be removed after a successful teardown");
        DockerList("volume", "ls", "--filter", $"name={NodeDataVolume}", "--format", "{{.Name}}")
            .Should().BeEmpty("own node-data volume must be removed after a successful teardown");
        DockerList("volume", "ls", "--filter", $"name={NodeSnapshotsVolume}", "--format", "{{.Name}}")
            .Should().BeEmpty("own node-snapshots volume must be removed after a successful teardown");
    }

    private static string DockerList(params string[] args)
    {
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output.Trim();
    }

    private async Task PhaseAsync(string name, Stopwatch sw)
    {
        if (sw.Elapsed <= TimeSpan.FromSeconds(60))
            return;
        var line = $"[PHASE] live-etcd-node-it: {name} took {sw.Elapsed.TotalSeconds:F0} s";
        Console.WriteLine(line);
        Directory.CreateDirectory(ArtifactsDir);
        // Метка медленной фазы пишется отдельно: reason.txt не перезаписывается.
        await File.AppendAllTextAsync(Path.Combine(ArtifactsDir, "phases.log"), line + "\n");
        await CaptureArtifactsAsync($"slow-{name}", writeReason: false);
    }
}

/// <summary>Фабрика панели: входные точки/TLS из env-эквивалента, реальные
/// DiscoveryPoller/IDiscoveryStore/Refresher из Program.cs, фоновые циклы отключены.</summary>
public sealed class LivePanelFactory(LiveEtcdNodeFixture fixture) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("AdminPanel:Api:Endpoints:0", fixture.AgentUrl);
        builder.UseSetting("AdminPanel:Api:Tls:client_cert", fixture.ClientCertPem);
        builder.UseSetting("AdminPanel:Api:Tls:client_key", fixture.ClientKeyPem);
        builder.UseSetting("AdminPanel:Api:Tls:client_ca_pem", fixture.CaPem);
        builder.UseSetting("AdminPanel:Auth:password_hash", fixture.PasswordHash);
        builder.UseSetting("AdminPanel:Tls:cert", fixture.PanelCertPem);
        builder.UseSetting("AdminPanel:Tls:key", fixture.PanelKeyPem);
        builder.UseSetting("AdminPanel:Etcd:RefreshIntervalSeconds", "1");
        builder.UseSetting("AdminPanel:Auth:CookieSecurePolicy", "None");
        builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
    }

    /// <summary>Поднимает TestServer, выполняет discovery и один тик настроек/снапшота.</summary>
    public async Task EnsureRefreshedAsync(CancellationToken ct = default)
    {
        _ = CreateClient();
        var poll = await Services.GetRequiredService<DiscoveryPoller>().PollOnceAsync(ct);
        poll.IsSuccess.Should().BeTrue(poll.Error?.Message);
        Services.GetRequiredService<IDiscoveryStore>().Current.Should().Contain(e =>
            e.Url == fixture.AgentUrl && e.InstanceId == fixture.NodeName);
        var settings = Services.GetRequiredService<PanelSettingsRefresher>();
        (await settings.RefreshOnceAsync(ct)).IsSuccess.Should().BeTrue();
        var snapshot = Services.GetRequiredService<SnapshotRefresher>();
        (await snapshot.RefreshOnceAsync(ct)).IsSuccess.Should().BeTrue();
    }
}
