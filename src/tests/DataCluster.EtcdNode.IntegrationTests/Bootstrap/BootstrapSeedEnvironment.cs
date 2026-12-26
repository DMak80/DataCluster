using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DataCluster.Shared.Tls;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;

namespace DataCluster.EtcdNode.IntegrationTests.Bootstrap;

// Живой seed-контур для бутстрапа пароля по временному CA (этап 13, часть 2,
// задача 1): единственный контейнер datacluster/etcdnode с тегом ветки
// (BranchImageTag.Image) и ETCDNODE_ROLE=seed,
// ETCDNODE_NODES=0, без docker.sock. Auth включается САМИМ seed после
// POST /api/etcd/password от клиента CN seed по временному CA; харнесс auth
// не включает и ключи не сидит. Все имена уникальны (RunTag), порты динамические,
// при падении контейнер/тома/сеть сохраняются с телеметрией до удаления.
public sealed class BootstrapSeedEnvironment : IAsyncLifetime
{
    // Тестовые пароли — только в харнессе; значения не логируются.
    public const string TestPassword = "it-bootstrap-pw-7c4d21";
    public const string PanelPassword = "adminpw";

    private readonly INetwork _network;
    private IContainer? _container;
    private bool _failed;

    public BootstrapSeedEnvironment()
    {
        RunTag = Guid.NewGuid().ToString("N")[..8];
        PanelPasswordHash = "$sha256$" + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(PanelPassword + NetworkName))).ToLowerInvariant();
        _network = new NetworkBuilder().WithName(NetworkName).Build();
        var credentials = new EtcdCredentialStore();
        credentials.Set("root", TestPassword);
        Gateway = new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(10) }, credentials);
        AnonymousGateway = new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(3) });
    }

    public string RunTag { get; }

    public string NetworkName => $"etcdb-{RunTag}-net";

    public string ContainerName => $"etcdb-{RunTag}-seed";

    public string DataVolumeName => $"{NetworkName}-seed-data";

    public string SnapshotsVolumeName => $"{NetworkName}-seed-snapshots";

    public string ArtifactsDir => $"/tmp/datacluster-etcdb-it-{RunTag}";

    public string PanelPasswordHash { get; }

    public string EtcdEndpoint { get; private set; } = "";

    public string ApiEndpoint { get; private set; } = "";

    public EtcdGateway Gateway { get; }

    public EtcdGateway AnonymousGateway { get; }

    // CA контура и сертификаты (генерируются в InitializeAsync).
    public string ApiCaPem { get; private set; } = "";
    public string ApiCaKeyPem { get; private set; } = "";
    public string ServerCertPem { get; private set; } = "";
    public string ServerKeyPem { get; private set; } = "";
    public string EtcdNodeClientCertPem { get; private set; } = "";
    public string EtcdNodeClientKeyPem { get; private set; } = "";
    public string BootstrapCaPem { get; private set; } = "";
    public string BootstrapCaKeyPem { get; private set; } = "";
    public string BootstrapClientCertPem { get; private set; } = "";
    public string BootstrapClientKeyPem { get; private set; } = "";
    public string PanelCertPem { get; private set; } = "";
    public string PanelKeyPem { get; private set; } = "";

    public void MarkFailed() => _failed = true;

    public HttpClient CreateBootstrapApiClient()
        => CreateApiClientWithCert(BootstrapClientCertPem, BootstrapClientKeyPem);

    public HttpClient CreateContourApiClient()
        => CreateApiClientWithCert(EtcdNodeClientCertPem, EtcdNodeClientKeyPem);

    // mTLS-клиент: сервер проверяется цепочкой CA контура (ApiCaPem),
    // клиентский серт/ключ — из переданной пары.
    public HttpClient CreateApiClientWithCert(string certPem, string keyPem)
    {
        using var pair = X509Certificate2.CreateFromPem(certPem, keyPem);
        var clientCert = X509CertificateLoader.LoadPkcs12(
            pair.Export(X509ContentType.Pkcs12), null);
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12,
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    cert is X509Certificate2 c
                    && TlsChain.ValidateChain(c, TlsMaterial.LoadPem(ApiCaPem)),
                ClientCertificates = new X509CertificateCollection { clientCert },
            },
        };
        return new HttpClient(handler) { BaseAddress = new Uri(ApiEndpoint) };
    }

    // Логи seed (оба потока) снимаются ДО удаления контейнера.
    public Task<string> SeedLogsAsync() => DockerLogsAsync(ContainerName);

    public async ValueTask InitializeAsync()
    {
        var sw = Stopwatch.StartNew();
        var ct = TestContext.Current.CancellationToken;
        try
        {
            await EnsureEtcdNodeImageAsync(ct);
            (ApiCaPem, ApiCaKeyPem) = Api.TestPki.GenerateCa("etcdnode-bootstrap-it");
            (ServerCertPem, ServerKeyPem) = Api.TestPki.IssueCertificate(
                ApiCaPem, ApiCaKeyPem, "etcd-seed", "etcdnode", "host.docker.internal");
            (EtcdNodeClientCertPem, EtcdNodeClientKeyPem) =
                Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "etcdnode");
            (BootstrapCaPem, BootstrapCaKeyPem) = Api.TestPki.GenerateCa("bootstrap-ca-it");
            (BootstrapClientCertPem, BootstrapClientKeyPem) =
                Api.TestPki.IssueCertificate(BootstrapCaPem, BootstrapCaKeyPem, "seed");
            (PanelCertPem, PanelKeyPem) =
                Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "adminpanel");

            await _network.CreateAsync(ct);
            _container = BuildContainer();
            await _container.StartAsync(ct);
            EtcdEndpoint = $"http://127.0.0.1:{_container.GetMappedPublicPort(2379)}";
            ApiEndpoint = $"https://localhost:{_container.GetMappedPublicPort(8080)}";
            await WaitReadyAsync(ct);
        }
        catch
        {
            _failed = true;
            throw;
        }
        finally
        {
            await PhaseAsync("bootstrap-seed-init", sw);
        }
    }

    private IContainer BuildContainer() => new ContainerBuilder(BranchImageTag.Image("datacluster/etcdnode"))
        .WithName(ContainerName)
        .WithCleanUp(false)
        .WithNetwork(_network)
        .WithNetworkAliases("etcd-seed")
        .WithPortBinding(2379, assignRandomHostPort: true)
        .WithPortBinding(8080, assignRandomHostPort: true)
        .WithVolumeMount(DataVolumeName, "/etcd-data")
        .WithVolumeMount(SnapshotsVolumeName, "/snapshots")
        .WithEnvironment("ETCD_ARGS",
            "--name=etcd-seed --data-dir=/etcd-data"
            + " --listen-client-urls=http://0.0.0.0:2379"
            + " --advertise-client-urls=http://etcd-seed:2379"
            + " --listen-peer-urls=http://0.0.0.0:2380"
            + " --initial-advertise-peer-urls=http://etcd-seed:2380"
            + " --initial-cluster=etcd-seed=http://etcd-seed:2380"
            + " --initial-cluster-state=new")
        .WithEnvironment("ETCDNODE_ROLE", "seed")
        .WithEnvironment("ETCDNODE_NODE_NAME", "etcd-seed")
        .WithEnvironment("ETCDNODE_API_ADVERTISE_URL", "https://etcd-seed:8080")
        .WithEnvironment("ETCDNODE_NODES", "0")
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
        .WithEnvironment("ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN", "60")
        .WithEnvironment("ETCDNODE_DOCKER__MODE", "Plain")
        .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__NAME", "local")
        .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__ENDPOINT", "unix:///run/etcdnode-no-docker.sock")
        .WithEnvironment("ETCDNODE_DOCKER__NETWORK", NetworkName)
        .WithEnvironment("ETCDNODE_DOCKER__IMAGES__ETCD_NODE", BranchImageTag.Image("datacluster/etcdnode"))
        .WithEnvironment("ETCDNODE_API_TLS_CERT", ServerCertPem)
        .WithEnvironment("ETCDNODE_API_TLS_KEY", ServerKeyPem)
        .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CA", ApiCaPem)
        .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CERT", EtcdNodeClientCertPem)
        .WithEnvironment("ETCDNODE_API_TLS_CLIENT_KEY", EtcdNodeClientKeyPem)
        // client_ca_key_pem в /workers/api_tls/etcdnode: без него лидер не
        // перевыпускает серверный серт и не выпускает клиентские.
        .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CA_KEY", ApiCaKeyPem)
        .WithEnvironment("ETCDNODE_BOOTSTRAP_CA_PEM", BootstrapCaPem)
        .WithEnvironment("ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH", PanelPasswordHash)
        .WithEnvironment("ETCDNODE_ADMINPANEL__TLS__CERT", PanelCertPem)
        .WithEnvironment("ETCDNODE_ADMINPANEL__TLS__KEY", PanelKeyPem)
        .Build();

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
            // WithCleanUp(false) отключает автоудаление контейнера: DisposeAsync
            // только останавливает его, поэтому удаляем свой контейнер явно ДО томов.
            await DockerRunAsync(["rm", "-f", ContainerName], okWhenMissing: true);
            if (_container is { } container)
                await container.DisposeAsync();
            await DockerRunAsync(["volume", "rm", DataVolumeName], okWhenMissing: false);
            await DockerRunAsync(["volume", "rm", SnapshotsVolumeName], okWhenMissing: false);
            await DockerRunAsync(["network", "rm", NetworkName], okWhenMissing: true);
            await AssertCleanAsync();
        }
        catch
        {
            await CaptureArtifactsAsync("teardown-error");
            await WriteCleanupReadmeAsync();
            throw;
        }
        finally
        {
            await PhaseAsync("bootstrap-seed-teardown", sw);
        }
    }

    private async Task CaptureArtifactsAsync(string reason, bool writeReason = true)
    {
        Directory.CreateDirectory(ArtifactsDir);
        if (writeReason)
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "reason.txt"), reason);
        // Только имена/флаги env — без PEM и паролей.
        await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "environment.txt"),
            $"runTag={RunTag}\n"
            + $"container={ContainerName}\n"
            + $"network={NetworkName}\n"
            + $"dataVolume={DataVolumeName}\n"
            + $"snapshotsVolume={SnapshotsVolumeName}\n"
            + $"etcdEndpoint={EtcdEndpoint}\n"
            + $"apiEndpoint={ApiEndpoint}\n"
            + "env=ETCD_ARGS,ETCDNODE_ROLE,ETCDNODE_NODE_NAME,ETCDNODE_API_ADVERTISE_URL,"
            + "ETCDNODE_NODES,ETCDNODE_THRESHOLDS__*,ETCDNODE_LOOPS__*,ETCDNODE_SNAPSHOTS__*,"
            + "ETCDNODE_DOCKER__*,ETCDNODE_API_TLS_CERT,ETCDNODE_API_TLS_KEY,"
            + "ETCDNODE_API_TLS_CLIENT_CA,ETCDNODE_API_TLS_CLIENT_CERT,"
            + "ETCDNODE_API_TLS_CLIENT_KEY,ETCDNODE_API_TLS_CLIENT_CA_KEY,"
            + "ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH,ETCDNODE_ADMINPANEL__TLS__CERT,"
            + "ETCDNODE_ADMINPANEL__TLS__KEY\n");

        var seedLogs = await DockerLogsAsync(ContainerName);
        if (seedLogs.Length > 0)
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "seed.log"), seedLogs);

        // Санитизированный inspect: только несекретные поля, без Config.Env.
        var safeInspect = await DockerRunAsync(
            ["inspect", "--format", SafeInspectFormat, ContainerName], okWhenMissing: true);
        if (safeInspect.Length > 0)
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "docker-inspect-safe.txt"), safeInspect);

        await WriteDockerListAsync("docker-ps.txt", ["ps", "-a"]);
        await WriteDockerListAsync("docker-network-ls.txt", ["network", "ls"]);
        await WriteDockerListAsync("docker-volume-ls.txt", ["volume", "ls"]);
    }

    private const string SafeInspectFormat =
        "Name={{.Name}} Id={{.Id}} Status={{.State.Status}} "
        + "Ports={{json .NetworkSettings.Ports}} "
        + "RestartPolicy={{json .HostConfig.RestartPolicy}} "
        + "Mounts={{json .Mounts}}";

    private async Task WriteDockerListAsync(string fileName, string[] args)
        => await File.WriteAllTextAsync(
            Path.Combine(ArtifactsDir, fileName), await DockerRunAsync(args, okWhenMissing: true));

    private async Task WriteCleanupReadmeAsync()
        => await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "README-cleanup.txt"),
            $"# Ручная own-only зачистка прогона {RunTag}\n"
            + $"docker rm -f {ContainerName}\n"
            + $"docker volume rm {DataVolumeName} {SnapshotsVolumeName}\n"
            + $"docker network rm {NetworkName}\n"
            + $"# артефакты: {ArtifactsDir}\n"
            + "# удаление — только после разбора логов\n");

    private async Task AssertCleanAsync()
    {
        var containers = await DockerRunAsync(
            ["ps", "-a", "--filter", $"name={ContainerName}", "--format", "{{.Names}}"],
            okWhenMissing: true);
        containers.Trim().Should().BeEmpty($"container {ContainerName} must be removed by teardown");
        var volumes = await DockerRunAsync(
            ["volume", "ls", "--filter", $"name={NetworkName}", "--format", "{{.Name}}"],
            okWhenMissing: true);
        volumes.Trim().Should().BeEmpty($"volumes of {NetworkName} must be removed by teardown");
        var networks = await DockerRunAsync(
            ["network", "ls", "--filter", $"name={NetworkName}", "--format", "{{.Name}}"],
            okWhenMissing: true);
        networks.Trim().Should().BeEmpty($"network {NetworkName} must be removed by teardown");
    }

    private async Task PhaseAsync(string name, Stopwatch sw)
    {
        if (sw.Elapsed <= TimeSpan.FromSeconds(60))
            return;
        var line = $"[PHASE] etcdb-it: {name} took {sw.Elapsed.TotalSeconds:F0} s";
        Console.WriteLine(line);
        Directory.CreateDirectory(ArtifactsDir);
        // Метка медленной фазы пишется отдельно: reason.txt не перезаписывается.
        await File.AppendAllTextAsync(Path.Combine(ArtifactsDir, "phases.log"), line + "\n");
        await CaptureArtifactsAsync($"slow-{name}", writeReason: false);
    }

    private async Task WaitReadyAsync(CancellationToken ct)
    {
        using var probeClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        for (var i = 0; i < 30; i++)
        {
            try
            {
                using var probe = await probeClient.PostAsync(
                    EtcdEndpoint + "/v3/maintenance/status",
                    new StringContent("{}", Encoding.UTF8, "application/json"), ct);
                if (probe.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // etcd ещё поднимается
            }

            await Task.Delay(1000, ct);
        }

        throw new InvalidOperationException($"etcd at {EtcdEndpoint} did not come up within 30 probes");
    }

    // Fail-fast проверка образа (вывод не сохраняется и секретов не содержит).
    private static Task<string> EnsureEtcdNodeImageAsync(CancellationToken ct)
        => DockerRunAsync(["image", "inspect", "--format", "{{.Id}}", BranchImageTag.Image("datacluster/etcdnode")],
            okWhenMissing: false, ct: ct, withRecipe: true);

    private static async Task<string> DockerRunAsync(
        string[] args, bool okWhenMissing, CancellationToken ct = default, bool withRecipe = false)
    {
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        if (process.ExitCode == 0)
            return await stdoutTask;
        if (okWhenMissing)
            return "";
        var stderr = await stderrTask;
        if (withRecipe)
            throw new ApplicationException(
                $"{BranchImageTag.Image("datacluster/etcdnode")} image is missing — static assets are not prepared. "
                + "Run: DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release");
        throw new ApplicationException($"docker {string.Join(' ', args)} exited {process.ExitCode}: {stderr}");
    }

    // docker logs: захват ОБОИХ потоков (etcd/агент пишут и в stdout, и в stderr).
    private static async Task<string> DockerLogsAsync(string name)
    {
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("logs");
        psi.ArgumentList.Add("--tail");
        psi.ArgumentList.Add("20000");
        psi.ArgumentList.Add(name);
        using var process = Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        if (process.ExitCode != 0)
            return "";
        return await stdoutTask + await stderrTask;
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BootstrapSeedCollection : ICollectionFixture<BootstrapSeedEnvironment>
{
    public const string Name = "etcdnode-bootstrap-seed-env";
}
