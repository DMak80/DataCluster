using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Tls;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.IntegrationTests;

/// <summary>
/// Полностью own-only docker-окружение одного интеграционного сценария:
/// in-process фейк EtcdNode (mTLS, динамический порт) + один контейнер
/// datacluster/s3worker с GUID-именем, меткой и динамическим host-портом.
/// Teardown при любом исходе: телеметрия docker-логов/inspect ДО удаления,
/// удаление только своего контейнера по имени и метке, ассерт чистоты.
/// </summary>
public sealed class S3WorkerIntegrationEnvironment : IAsyncDisposable
{
    public const string LabelKey = "datacluster.test.run";

    public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];
    public string ContainerName => $"s3worker-{RunTag}";
    public string TelemetryDir => $"/tmp/datacluster-s3worker-it-{RunTag}";

    /// <summary>При падении теста контейнер сохраняется для разбора логов.</summary>
    public bool PreserveOnFailure { get; set; }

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

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await EnsureS3WorkerImageAsync();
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

        var env = new (string Key, string Value)[]
        {
            (S3WorkerEnv.ClientCertEnv, ClientCertPem),
            (S3WorkerEnv.ClientKeyEnv, ClientKeyPem),
            (S3WorkerEnv.ClientCaEnv, CaPem),
            (S3WorkerEnv.EtcdNodesEnv, Fake.FakeUrl),
            (S3WorkerEnv.InstanceEnv, ContainerName),
            (S3WorkerEnv.AdvertiseUrlEnv, $"https://{ContainerName}:8080"),
            (S3WorkerEnv.EtcdBackupAccessKeyEnv, "test"),
            (S3WorkerEnv.EtcdBackupSecretKeyEnv, "test"),
        };
        var args = new List<string>
        {
            "run", "-d",
            "--name", ContainerName,
            "--label", $"{LabelKey}={RunTag}",
            "--add-host", "host.docker.internal:host-gateway",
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

    private static async Task EnsureS3WorkerImageAsync()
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
    }

    public async ValueTask DisposeAsync()
    {
        // Телеметрия ДО удаления (канон телеметрии): docker logs / inspect /
        // port и состояние фейка сохраняются при любом исходе сценария.
        try
        {
            Directory.CreateDirectory(TelemetryDir);
            if (_containerId is not null)
            {
                await File.WriteAllTextAsync(
                    Path.Combine(TelemetryDir, "s3worker.log"),
                    await DockerAsync(true, "logs", "--tail", "20000", ContainerName));
                await File.WriteAllTextAsync(
                    Path.Combine(TelemetryDir, "inspect.json"),
                    await DockerAsync(true, "inspect", ContainerName));
                await File.WriteAllTextAsync(
                    Path.Combine(TelemetryDir, "port.txt"),
                    await DockerAsync(true, "port", ContainerName, "8080/tcp"));
            }
            if (Fake is not null)
                await File.WriteAllTextAsync(Path.Combine(TelemetryDir, "fake-state.txt"), Fake.Summary());
        }
        catch (Exception)
        {
            // Телеметрия — лучшее усилие, teardown продолжается.
        }

        if (Fake is not null)
            await Fake.DisposeAsync();

        if (_containerId is not null && !PreserveOnFailure)
        {
            // Own-only: удаляем только контейнер с нашей меткой и нашим именем.
            var owned = (await DockerAsync(false, "ps", "-aq", "--filter", $"label={LabelKey}={RunTag}"))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (owned.Length > 0)
            {
                var names = (await DockerAsync(false, ["inspect", "--format", "{{.Name}}", .. owned]))
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                names.Should().OnlyContain(n => n == "/" + ContainerName,
                    "own-only cleanup must touch only this run's container");
                await DockerAsync(false, "rm", "-f", ContainerName);
            }
            var remaining = await DockerAsync(false, "ps", "-aq", "--filter", $"label={LabelKey}={RunTag}");
            remaining.Trim().Should().BeEmpty(
                $"containers with {LabelKey}={RunTag} must be removed by teardown");
        }
    }

    /// <summary>docker CLI: stdout; okWhenMissing — exit≠0 даёт пустую строку.</summary>
    private static async Task<string> DockerAsync(bool okWhenMissing, params string[] args)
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
