using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Tls;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.IntegrationTests;

/// <summary>
/// Полностью own-only docker-окружение одного интеграционного сценария:
/// in-process фейк EtcdNode (mTLS, динамический порт), GUID-сеть и один
/// контейнер datacluster/s3worker с GUID-именем, меткой и динамическим host-портом.
/// Teardown при любом исходе: телеметрия docker-логов/inspect ДО удаления,
/// ассерт имён в форме {{.Name}}, удаление только своих объектов по ID
/// и проверка трёх пустых diff.
/// </summary>
public sealed class S3WorkerIntegrationEnvironment : IAsyncDisposable
{
    public const string LabelKey = "datacluster.test.run";
    public const string OwnS3BaseImage = "owns3:dev";

    /// <summary>
    /// Производный тестовый образ во /tmp с дефолтными OWNS3_ROOT_USER/PASSWORD:
    /// этап 9 намеренно не подставляет root-креды (приходят из secrets в этапе 10),
    /// а перетегировать общий owns3:dev на хосте нельзя.
    /// </summary>
    public const string OwnS3TestImage = "owns3:dev-stage9it";

    public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];
    public string ClusterName => "it" + RunTag;
    public string ContainerName => $"s3worker-{RunTag}";
    public string NetworkName => $"dc-s3w-it-{RunTag}";
    public string TelemetryDir => $"/tmp/datacluster-s3worker-it-{RunTag}";

    /// <summary>При падении теста контейнер/том/сеть сохраняются для разбора логов.</summary>
    public bool PreserveOnFailure { get; set; }

    /// <summary>Отключить спец-пару etcd-backup в env воркера (для проверки 422).</summary>
    public bool EnableEtcdBackupSpecialPair { get; set; } = true;

    public FakeEtcdNodeMtlsServer? Fake { get; private set; }
    public string Endpoint { get; private set; } = "";
    public int HostPort { get; private set; }
    public string HealthBody { get; private set; } = "";

    public string CaPem { get; private set; } = "";
    public string ClientCertPem { get; private set; } = "";
    public string ClientKeyPem { get; private set; } = "";
    public string AdminCertPem { get; private set; } = "";
    public string AdminKeyPem { get; private set; } = "";
    public string IntruderCertPem { get; private set; } = "";
    public string IntruderKeyPem { get; private set; } = "";

    private string? _containerId;
    private string? _networkId;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await EnsureImagesAsync();
        (CaPem, var caKeyPem) = TestPki.GenerateCa($"s3worker-it-{RunTag}");
        (ClientCertPem, ClientKeyPem) = TestPki.IssueCertificate(CaPem, caKeyPem, "s3worker");
        (AdminCertPem, AdminKeyPem) = TestPki.IssueCertificate(CaPem, caKeyPem, "adminpanel");
        (IntruderCertPem, IntruderKeyPem) = TestPki.IssueCertificate(CaPem, caKeyPem, "intruder");
        var (workerServerCertPem, workerServerKeyPem) =
            TestPki.IssueCertificate(CaPem, caKeyPem, ContainerName);
        var (fakeServerCertPem, fakeServerKeyPem) =
            TestPki.IssueCertificate(CaPem, caKeyPem, "host.docker.internal");

        Fake = await FakeEtcdNodeMtlsServer.StartAsync(
            fakeServerCertPem, fakeServerKeyPem, CaPem,
            ContainerName, workerServerCertPem, workerServerKeyPem, CaPem);

        _networkId = (await DockerAsync(false,
            "network", "create", "--label", $"{LabelKey}={RunTag}", NetworkName)).Trim();
        if (_networkId.Length == 0)
            throw new ApplicationException($"docker network create for {NetworkName} returned empty id");

        var env = new List<(string Key, string Value)>
        {
            (S3WorkerEnv.ClientCertEnv, ClientCertPem),
            (S3WorkerEnv.ClientKeyEnv, ClientKeyPem),
            (S3WorkerEnv.ClientCaEnv, CaPem),
            (S3WorkerEnv.EtcdNodesEnv, Fake.FakeUrl),
            (S3WorkerEnv.InstanceEnv, ContainerName),
            (S3WorkerEnv.AdvertiseUrlEnv, $"https://{ContainerName}:8080"),
            ("S3WORKER_DOCKER__HOSTS__0__NAME", "local"),
            ("S3WORKER_DOCKER__CONTOURNETWORK", NetworkName),
            ("S3WORKER_DOCKER__IMAGES__OWNS3", OwnS3TestImage),
            ("S3WORKER_DOCKER__TESTLABELKEY", LabelKey),
            ("S3WORKER_DOCKER__TESTLABELVALUE", RunTag),
        };
        if (EnableEtcdBackupSpecialPair)
        {
            env.Add((S3WorkerEnv.EtcdBackupAccessKeyEnv, "test"));
            env.Add((S3WorkerEnv.EtcdBackupSecretKeyEnv, "test"));
        }
        var args = new List<string>
        {
            "run", "-d",
            "--name", ContainerName,
            "--label", $"{LabelKey}={RunTag}",
            "--network", NetworkName,
            "--add-host", "host.docker.internal:host-gateway",
            "-v", "/var/run/docker.sock:/var/run/docker.sock",
            "-p", "127.0.0.1::8080",
        };
        foreach (var (key, value) in env)
        {
            args.Add("-e");
            args.Add($"{key}={value}");
        }
        args.Add(BranchImageTag.Image("datacluster/s3worker"));
        _containerId = (await DockerAsync(false, args.ToArray())).Trim();
        if (_containerId.Length == 0)
            throw new ApplicationException($"docker run for {ContainerName} returned empty container id");

        HostPort = await ReadMappedPortAsync();
        Endpoint = $"https://localhost:{HostPort}";
        await WaitHealthzAsync(ct);
    }

    private async Task<int> ReadMappedPortAsync()
    {
        var raw = await DockerAsync(false, "port", ContainerName, "8080/tcp");
        var portPart = raw.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Split(':')[^1];
        if (!ushort.TryParse(portPart, out var port))
            throw new ApplicationException(
                $"docker port {ContainerName} 8080/tcp returned no numeric host port: '{raw.Trim()}'");
        return port;
    }

    private async Task WaitHealthzAsync(CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        string? lastError = null;
        using var http = CreateWorkerHttpClient();
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var response = await http.GetAsync("/healthz", ct);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    HealthBody = await response.Content.ReadAsStringAsync(ct);
                    return;
                }
                lastError = $"HTTP {(int)response.StatusCode}";
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                lastError = e.Message;
            }
            await Task.Delay(250, ct);
        }
        throw new TimeoutException(
            $"S3Worker {ContainerName} /healthz did not return 200 within 30 s: {lastError}");
    }

    /// <summary>
    /// HTTPS-клиент к динамическому host-порту воркера с доверием к CA контура
    /// и опциональным клиентским сертом (отсутствие серта → 401 на /api/*).
    /// </summary>
    public HttpClient CreateWorkerHttpClient(string? certPem = null, string? keyPem = null)
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                {
                    using var ca = TlsMaterial.LoadPem(CaPem);
                    return TlsChain.ValidateChain(cert, ca);
                },
            },
        };
        if (certPem is not null && keyPem is not null)
            handler.SslOptions.ClientCertificates = new X509CertificateCollection
            {
                TlsMaterial.LoadPemPair(certPem, keyPem),
            };
        return new HttpClient(handler) { BaseAddress = new Uri(Endpoint), Timeout = TimeSpan.FromSeconds(10) };
    }

    /// <summary>HTTPS-клиент к in-process фейку EtcdNode для прямых проверок домена.</summary>
    public HttpClient CreateFakeClient(string? certPem = null, string? keyPem = null)
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                {
                    using var ca = TlsMaterial.LoadPem(CaPem);
                    return TlsChain.ValidateChain(cert, ca);
                },
            },
        };
        if (certPem is not null && keyPem is not null)
            handler.SslOptions.ClientCertificates = new X509CertificateCollection
            {
                TlsMaterial.LoadPemPair(certPem, keyPem),
            };
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10),
            DefaultRequestHeaders = { { "X-Datacluster-Test-Client", "1" } },
        };
    }

    private static async Task EnsureImagesAsync()
    {
        var image = BranchImageTag.Image("datacluster/s3worker");
        try
        {
            await DockerAsync(false, "image", "inspect", image);
        }
        catch (ApplicationException)
        {
            throw new ApplicationException(
                $"{image} image is missing — static assets are not prepared. "
                + "Run: DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release");
        }
        var label = BranchImageTag.ReadInputsLabel(image);
        var expected = BranchImageTag.InputsFingerprint(BranchImageTag.Root, "s3worker");
        if (expected is null || !string.Equals(label, expected, StringComparison.Ordinal))
            throw new ApplicationException(
                $"{image} Label {BranchImageTag.InputsLabel} is '{label ?? "<none>"}', "
                + $"expected '{expected ?? "<unknown>"}' — run: "
                + "DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release");

        // Исходный owns3:dev обязателен: fail-fast с подсказкой, образ не перетегируется.
        try
        {
            await DockerAsync(false, "image", "inspect", OwnS3BaseImage);
        }
        catch (ApplicationException)
        {
            throw new ApplicationException(
                $"{OwnS3BaseImage} image is missing — build it with ../OwnS3/deploy/build-image.sh");
        }
        try
        {
            await DockerAsync(false, "image", "inspect", OwnS3TestImage);
        }
        catch (ApplicationException)
        {
            throw new ApplicationException(
                $"{OwnS3TestImage} derived test image is missing — build it in /tmp "
                + $"from {OwnS3BaseImage} with OWNS3_ROOT_USER/OWNS3_ROOT_PASSWORD defaults");
        }
    }

    public async ValueTask DisposeAsync()
    {
        var containerIds = Array.Empty<string>();
        var containerNames = Array.Empty<string>();
        var volumeIds = Array.Empty<string>();
        var volumeNames = Array.Empty<string>();
        var networkCreated = _networkId is { Length: > 0 };
        var networkId = _networkId ?? "";
        var networkName = "";
        var networkLabel = "";
        var telemetryErrors = new List<string>();

        // (1) Телеметрия ДО удаления (канон телеметрии): docker logs / inspect
        // ВСЕХ own-объектов и состояние фейка сохраняются при любом исходе.
        try
        {
            Directory.CreateDirectory(TelemetryDir);
            containerIds = await OwnContainerIdsAsync();
            var names = containerIds.Length > 0
                ? (await DockerAsync(true, ["inspect", "--format", "{{.Name}}", .. containerIds]))
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [];
            containerNames = names;
            for (var i = 0; i < containerIds.Length; i++)
            {
                var id = containerIds[i];
                await File.WriteAllTextAsync(Path.Combine(TelemetryDir, $"container-{id}.log"),
                    await DockerAsync(true, "logs", "--tail", "20000", id));
                await File.WriteAllTextAsync(Path.Combine(TelemetryDir, $"container-{id}.inspect.json"),
                    await DockerAsync(true, "inspect", id));
            }
            volumeIds = await OwnVolumeIdsAsync();
            var ownedVolumeNames = new List<string>();
            foreach (var id in volumeIds)
            {
                var name = (await DockerAsync(true, "volume", "inspect", "--format", "{{.Name}}", id)).Trim();
                ownedVolumeNames.Add(name);
                await File.WriteAllTextAsync(Path.Combine(TelemetryDir, $"volume-{id}.inspect.json"),
                    await DockerAsync(true, "volume", "inspect", id));
            }
            volumeNames = [.. ownedVolumeNames];
            if (networkCreated)
            {
                networkName = (await DockerAsync(true, "network", "inspect", "--format", "{{.Name}}", NetworkName)).Trim();
                networkId = (await DockerAsync(true, "network", "inspect", "--format", "{{.Id}}", NetworkName)).Trim();
                networkLabel = (await DockerAsync(true, "network", "inspect",
                    "--format", "{{index .Labels \"datacluster.test.run\"}}", NetworkName)).Trim();
                await File.WriteAllTextAsync(Path.Combine(TelemetryDir, "network.inspect.json"),
                    await DockerAsync(true, "network", "inspect", NetworkName));
            }
            if (Fake is not null)
                await File.WriteAllTextAsync(Path.Combine(TelemetryDir, "fake-state.txt"), Fake.Summary());
            await File.WriteAllTextAsync(Path.Combine(TelemetryDir, "owned-inventory.txt"),
                string.Join('\n',
                    $"runTag={RunTag} cluster={ClusterName} network={networkName} networkId={networkId}",
                    $"containers={string.Join(",", containerIds.Zip(containerNames, (id, name) => $"{id}:{name}"))}",
                    $"volumes={string.Join(",", volumeIds.Zip(volumeNames, (id, name) => $"{id}:{name}"))}"));
        }
        catch (Exception e)
        {
            // Ошибка телеметрии не проглатывается бесследно: фиксируется в
            // диагностическом файле и stderr, teardown продолжается без подмены
            // исходного сообщения fail-fast или падения сценария.
            telemetryErrors.Add(e.ToString());
        }
        if (telemetryErrors.Count > 0)
        {
            var diagnostics = $"runTag={RunTag} telemetryErrors={telemetryErrors.Count}\n"
                              + string.Join("\n---\n", telemetryErrors) + "\n";
            var diagnosticsPath = $"/tmp/datacluster-stage9-checks/t7-telemetry-errors-{RunTag}.log";
            await File.WriteAllTextAsync(diagnosticsPath, diagnostics);
            Console.Error.WriteLine(diagnostics);
        }

        if (Fake is not null)
            await Fake.DisposeAsync();

        // (2) Собрать собственные ID и фактические имена, если телеметрия не удалась.
        if (containerIds.Length == 0 || containerNames.Length == 0)
        {
            containerIds = await OwnContainerIdsAsync();
            containerNames = containerIds.Length > 0
                ? (await DockerAsync(true, ["inspect", "--format", "{{.Name}}", .. containerIds]))
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [];
        }
        if (volumeIds.Length == 0)
            volumeIds = await OwnVolumeIdsAsync();
        if (volumeNames.Length == 0)
            volumeNames = [.. await Task.WhenAll(volumeIds.Select(async id =>
                (await DockerAsync(true, "volume", "inspect", "--format", "{{.Name}}", id)).Trim()))];
        if (networkCreated)
        {
            networkName = (await DockerAsync(true, "network", "inspect", "--format", "{{.Name}}", NetworkName)).Trim();
            networkId = (await DockerAsync(true, "network", "inspect", "--format", "{{.Id}}", NetworkName)).Trim();
            networkLabel = (await DockerAsync(true, "network", "inspect",
                "--format", "{{index .Labels \"datacluster.test.run\"}}", NetworkName)).Trim();
        }

        // (3) Ассерт имён в одной форме {{.Name}} (с ведущим «/» для контейнеров).
        containerIds.Length.Should().Be(containerNames.Length,
            "container ids and {{.Name}} values must match one-to-one");
        if (containerNames.Length > 0)
            containerNames.Should().OnlyContain(n => IsOwnContainerName(n),
                "own-only cleanup must touch only this run's worker and instance containers");
        if (volumeNames.Length > 0)
            volumeNames.Should().OnlyContain(n => IsOwnVolumeName(n),
                "own-only cleanup must touch only this run's instance volumes");
        if (networkCreated)
        {
            networkName.Should().Be(NetworkName, "own-only cleanup must touch only this run's network");
            networkLabel.Should().Be(RunTag, "own-only cleanup must verify the run label on the network");
        }

        if (PreserveOnFailure)
        {
            await File.WriteAllTextAsync(Path.Combine(TelemetryDir, "preserved.txt"),
                "Own docker objects were preserved for log analysis. Telemetry paths: " + TelemetryDir);
            return;
        }

        // (4) Удаление ВСЕХ найденных собственных объектов строго по собранным ID.
        if (containerIds.Length > 0)
            await DockerAsync(false, ["rm", "-f", .. containerIds]);
        if (volumeIds.Length > 0)
            await DockerAsync(false, ["volume", "rm", .. volumeIds]);
        if (networkCreated)
            await DockerAsync(false, "network", "rm", networkId.Length > 0 ? networkId : _networkId!);

        // (5) Три пустых diff по метке/GUID-префиксу.
        (await OwnContainerIdsAsync()).Should().BeEmpty(
            $"containers with {LabelKey}={RunTag} must be removed by teardown");
        (await OwnVolumeIdsAsync()).Should().BeEmpty(
            $"volumes with prefix s3w-{ClusterName}- and s3worker={ClusterName} must be removed by teardown");
        (await DockerAsync(false, "volume", "ls", "-q", "--filter", $"label=s3worker={ClusterName}"))
            .Trim().Should().BeEmpty("all volumes of this cluster must be removed by teardown");
        (await DockerAsync(true, "network", "ls", "-q", "--filter", $"name=^{NetworkName}$"))
            .Trim().Should().BeEmpty("own network must be removed by teardown");
    }

    private bool IsOwnContainerName(string name)
    {
        var prefix = "/s3w-" + ClusterName + "-";
        return name == "/" + ContainerName
               || (name.StartsWith(prefix, StringComparison.Ordinal)
                   && DomainValidation.IsValidName(name[prefix.Length..]));
    }

    private bool IsOwnVolumeName(string name)
    {
        var prefix = "s3w-" + ClusterName + "-";
        return name.StartsWith(prefix, StringComparison.Ordinal)
               && name.EndsWith("-data", StringComparison.Ordinal)
               && DomainValidation.IsValidName(name[prefix.Length..^"-data".Length]);
    }

    private Task<string[]> OwnContainerIdsAsync()
        => IdsAsync("ps", "-aq", "--filter", $"label={LabelKey}={RunTag}");

    private async Task<string[]> OwnVolumeIdsAsync()
    {
        var ids = await IdsAsync("volume", "ls", "-q", "--filter", $"name=^s3w-{ClusterName}-");
        var owned = new List<string>();
        foreach (var id in ids)
        {
            var name = (await DockerAsync(true, "volume", "inspect", "--format", "{{.Name}}", id)).Trim();
            var label = (await DockerAsync(true, "volume", "inspect",
                "--format", "{{index .Labels \"s3worker\"}}", id)).Trim();
            if (name.StartsWith($"s3w-{ClusterName}-", StringComparison.Ordinal)
                && string.Equals(label, ClusterName, StringComparison.Ordinal))
                owned.Add(id);
        }
        return [.. owned.Distinct(StringComparer.Ordinal)];
    }

    private static async Task<string[]> IdsAsync(params string[] args)
        => (await DockerAsync(true, args))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>docker CLI: stdout; okWhenMissing — exit≠0 даёт пустую строку.</summary>
    public static async Task<string> DockerAsync(bool okWhenMissing, params string[] args)
    {
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        if (process.ExitCode == 0) return await stdout;
        if (okWhenMissing) return "";
        // Значения после -e (PEM/секреты) в сообщение об ошибке не попадают.
        throw new ApplicationException(
            $"docker {SafeCommandDescription(args)} exited {process.ExitCode}: {(await stderr).Trim()}");
    }

    private static string SafeCommandDescription(string[] args)
    {
        var safe = new List<string>(args.Length);
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "-e" && i + 1 < args.Length)
            {
                safe.Add("-e");
                safe.Add(args[i + 1].Split('=', 2)[0] + "=<redacted>");
                i++;
            }
            else
            {
                safe.Add(args[i]);
            }
        }
        return string.Join(' ', safe);
    }
}
