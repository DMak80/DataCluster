using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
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

    /// <summary>Общие на серию исходники и publish-артефакт S3-зонда во /tmp.</summary>
    public const string ProbeBuildDir = "/tmp/datacluster-s3probe-build";
    public const string ProbePublishDir = ProbeBuildDir + "/publish";
    public const string ProbePublishLog = "/tmp/datacluster-stage10-checks/t6-s3probe-publish.log";

    private static readonly SemaphoreSlim ProbePublishGate = new(1, 1);
    private static bool _probePublished;
    private int _probeSeq;

    public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];
    public string ClusterName => "it" + RunTag;
    public string ContainerName => $"s3worker-{RunTag}";
    public string NetworkName => $"dc-s3w-it-{RunTag}";
    public string TelemetryDir => $"/tmp/datacluster-s3worker-it-{RunTag}";
    public string ProbeConfigDir => $"/tmp/datacluster-s3probe-{RunTag}";
    public string BucketName => "s3w-it-" + RunTag[..6];

    /// <summary>При падении теста контейнер/том/сеть сохраняются для разбора логов.</summary>
    public bool PreserveOnFailure { get; set; }

    /// <summary>Отключить спец-пару etcd-backup в env воркера (для проверки 422).</summary>
    public bool EnableEtcdBackupSpecialPair { get; set; } = true;

    public string EtcdBackupSpecialAccessValue { get; set; } = "test";
    public string EtcdBackupSpecialSecretValue { get; set; } = "test";

    /// <summary>
    /// Задать только одну переменную спец-пары ("access" или "secret") для проверки
    /// fail-fast старта до :8080; отключает ожидание /healthz.
    /// </summary>
    public string? HalfEtcdBackupSpecialPair { get; set; }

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
        Fake.SeedSetting("/settings/s3worker/bucket", BucketName);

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
            ("S3WORKER_DOCKER__IMAGES__OWNS3", OwnS3BaseImage),
            ("S3WORKER_DOCKER__TESTLABELKEY", LabelKey),
            ("S3WORKER_DOCKER__TESTLABELVALUE", RunTag),
            ("S3WORKER_OWNS3__REPLICATIONRECONCILEINTERVALSEC", "0"),
            // Тестовый env: budgets кода не меняются, интервал зонда ускорен
            // только для этого интеграционного контура (plan.md §4 Task 9).
            ("S3WORKER_THRESHOLDS__SYNCINTERVALSEC", "2"),
            ("S3WORKER_THRESHOLDS__SYNCMAXPAGES", "20"),
        };
        if (HalfEtcdBackupSpecialPair is not null)
        {
            if (HalfEtcdBackupSpecialPair == "access")
                env.Add((S3WorkerEnv.EtcdBackupAccessKeyEnv, EtcdBackupSpecialAccessValue));
            else if (HalfEtcdBackupSpecialPair == "secret")
                env.Add((S3WorkerEnv.EtcdBackupSecretKeyEnv, EtcdBackupSpecialSecretValue));
            else
                throw new ArgumentException("HalfEtcdBackupSpecialPair must be 'access' or 'secret'");
        }
        else if (EnableEtcdBackupSpecialPair)
        {
            env.Add((S3WorkerEnv.EtcdBackupAccessKeyEnv, EtcdBackupSpecialAccessValue));
            env.Add((S3WorkerEnv.EtcdBackupSecretKeyEnv, EtcdBackupSpecialSecretValue));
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

        // Полупара спец-пары: воркер обязан умереть до привязки :8080,
        // поэтому healthz не ждём (сценарий проверяет код выхода и диагностику).
        if (HalfEtcdBackupSpecialPair is not null)
            return;
        HostPort = await ReadMappedPortAsync();
        Endpoint = $"https://localhost:{HostPort}";
        await WaitHealthzAsync(ct);
    }

    /// <summary>Ждать завершения контейнера воркера (для проверки fail-fast старта).</summary>
    public async Task WaitContainerExitAsync(int seconds, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(seconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var status = (await DockerAsync(true, "inspect", "--format", "{{.State.Status}}", ContainerName)).Trim();
            if (status is "exited" or "dead")
                return;
            await Task.Delay(200, ct);
        }
        throw new TimeoutException($"S3Worker {ContainerName} did not exit within {seconds} s");
    }

    /// <summary>Логи контейнера: stdout и stderr (CLR-диагностика fail-fast пишется в stderr).</summary>
    public Task<string> ContainerLogsAsync() => DockerLogsCombinedAsync(ContainerName);

    private static async Task<string> DockerLogsCombinedAsync(string target)
    {
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[] { "logs", "--tail", "20000", target })
            psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        return (await stdout) + (await stderr);
    }

    /// <summary>Разбор и проверка канонического secrets из домена (без утечки значений).</summary>
    public static ClusterSecrets ParseCanonicalSecrets(string raw, string cluster)
    {
        var parsed = DomainValidation.TryParseSecrets(raw);
        parsed.IsSuccess.Should().BeTrue("secrets must be readable JSON");
        DomainValidation.IsCanonicalSecrets(parsed.Value).Should().BeTrue("secrets must be canonical");
        parsed.Value.RootUser.Should().Be($"s3w-{cluster}-root");
        return parsed.Value;
    }

    /// <summary>Разбор и проверка pki/ca кластера.</summary>
    public static ClusterCaMaterial ParseClusterCa(string raw, string cluster)
    {
        var parsed = DomainValidation.TryParseCa(raw);
        parsed.IsSuccess.Should().BeTrue("pki/ca must be valid");
        parsed.Value.Name.Should().Be(cluster);
        return parsed.Value;
    }

    /// <summary>Разбор и проверка подписи/ключа выданного PeerCertificate.</summary>
    public static OwnS3PeerPki.PeerCertificate ParseIssuedPki(
        string raw, string expectedName, ClusterCaMaterial ca)
    {
        var parsed = DomainValidation.TryParseIssuedPki(raw);
        parsed.IsSuccess.Should().BeTrue("issued pki must be valid");
        var cert = OwnS3PeerPki.PeerCertificate.FromJson(parsed.Value.CertificateJson);
        cert.Name.Should().Be(expectedName);
        cert.CaName.Should().Be(ca.Name);
        cert.ExpiresAtUnixMs.Should().Be(0, "peer certificates are perpetual");
        OwnS3PeerPki.Verify(
            cert, new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem), DateTimeOffset.UtcNow)
            .Should().BeTrue("certificate signature must verify against cluster CA");
        KeyPairsMatch(cert.PublicKeyPem, parsed.Value.PrivateKeyPem)
            .Should().BeTrue("issued private key must match certificate public key");
        return cert;
    }

    private static bool KeyPairsMatch(string publicPem, string privatePem)
    {
        using var pub = ECDsa.Create();
        using var priv = ECDsa.Create();
        pub.ImportFromPem(publicPem);
        priv.ImportFromPem(privatePem);
        return pub.ExportSubjectPublicKeyInfo().AsSpan()
            .SequenceEqual(priv.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Результат S3-зонда изнутри GUID-сети (без кредов в полях).</summary>
    public sealed record ProbeResult(int ExitCode, string Stdout, string Stderr);

    /// <summary>
    /// Опциональная проверка фактических target-записей админ-грани ownS3
    /// изнутри GUID-сети (SigV4 root-кредом, без кредов в env и аргументах).
    /// </summary>
    public sealed record AdminStatusCheck(string Dns, IReadOnlyList<string> ExpectedNeighbors);

    /// <summary>
    /// Проверить наличие бакетов root-кредом из secrets через sidecar-зонд
    /// образа owns3:dev изнутри env.NetworkName. Конфигурация с кредами —
    /// смонтированный файл 0600, не env и не аргументы командной строки.
    /// </summary>
    public async Task<ProbeResult> ProbeBucketsAsync(
        string endpoint, string rootUser, string rootPassword,
        IReadOnlyList<string> buckets, CancellationToken ct,
        AdminStatusCheck? adminStatus = null)
    {
        await EnsureS3ProbePublishedAsync(ct);
        Directory.CreateDirectory(ProbeConfigDir);
        var configPath = Path.Combine(ProbeConfigDir, "probe.json");
        // Файл создаётся сразу с правами 0600: окно, в котором root-креды
        // читаемы другими локальными пользователями /tmp, исключено.
        if (File.Exists(configPath)) File.Delete(configPath);
        var streamOptions = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
        };
        if (!OperatingSystem.IsWindows())
            streamOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using (var configStream = new FileStream(configPath, streamOptions))
            await JsonSerializer.SerializeAsync(configStream, new
            {
                endpoint,
                root_user = rootUser,
                root_password = rootPassword,
                buckets,
                admin_status = adminStatus is null
                    ? null
                    : new
                    {
                        dns = adminStatus.Dns,
                        expected_neighbors = adminStatus.ExpectedNeighbors,
                    },
            }, cancellationToken: ct);

        // Без --rm: остановленный sidecar остаётся с меткой RunTag до DisposeAsync,
        // чтобы телеметрия сняла docker logs/inspect до удаления.
        var name = $"s3probe-{RunTag}-{Interlocked.Increment(ref _probeSeq)}";
        string[] args =
        [
            "run", "--network", NetworkName,
            "--name", name,
            "--label", $"{LabelKey}={RunTag}",
            "--entrypoint", "dotnet",
            "-v", $"{ProbePublishDir}:/probe:ro",
            "-v", $"{configPath}:/probe-config/probe.json:ro",
            OwnS3BaseImage,
            "/probe/S3Probe.dll", "/probe-config/probe.json",
        ];
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        var stdout = await process.StandardOutput.ReadToEndAsync(ct);
        var stderr = await process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return new ProbeResult(process.ExitCode, stdout.Trim(), stderr.Trim());
    }

    /// <summary>
    /// Однократная публикация S3-зонда на хосте до прогона серии:
    /// исходник и publish-артефакт общие на всю серию, вне репозитория.
    /// </summary>
    public static async Task EnsureS3ProbePublishedAsync(CancellationToken ct = default)
    {
        var dll = Path.Combine(ProbePublishDir, "S3Probe.dll");
        if (_probePublished && File.Exists(dll)) return;
        await ProbePublishGate.WaitAsync(ct);
        try
        {
            if (File.Exists(dll))
            {
                _probePublished = true;
                return;
            }
            var srcDir = Path.Combine(ProbeBuildDir, "src");
            Directory.CreateDirectory(srcDir);
            var csproj = Path.Combine(srcDir, "S3Probe.csproj");
            if (!File.Exists(csproj))
                await File.WriteAllTextAsync(csproj,
                    """
                    <Project Sdk="Microsoft.NET.Sdk">

                      <PropertyGroup>
                        <OutputType>Exe</OutputType>
                        <TargetFramework>net11.0</TargetFramework>
                        <Nullable>enable</Nullable>
                        <ImplicitUsings>enable</ImplicitUsings>
                        <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
                      </PropertyGroup>

                      <ItemGroup>
                        <PackageReference Include="AWSSDK.S3" Version="3.7.511.8" />
                      </ItemGroup>

                    </Project>
                    """, ct);
            var program = Path.Combine(srcDir, "Program.cs");
            if (!File.Exists(program))
                await File.WriteAllTextAsync(program,
                    """
                    using System.Globalization;
                    using System.Net;
                    using System.Security.Cryptography;
                    using System.Text;
                    using System.Text.Json;
                    using System.Text.Json.Serialization;
                    using Amazon.Runtime;
                    using Amazon.S3;
                    using Amazon.S3.Model;

                    // Зонд изнутри GUID-сети: конфигурация передаётся смонтированным
                    // файлом 0600, не env и не аргументами. Опциональный admin_status
                    // сверяет фактические target-записи админ-грани ownS3 SigV4.
                    internal sealed record AdminStatusCheck(
                        [property: JsonPropertyName("dns")] string Dns,
                        [property: JsonPropertyName("expected_neighbors")] IReadOnlyList<string> ExpectedNeighbors);

                    internal sealed record ProbeConfig(
                        string Endpoint,
                        [property: JsonPropertyName("root_user")] string RootUser,
                        [property: JsonPropertyName("root_password")] string RootPassword,
                        IReadOnlyList<string> Buckets,
                        [property: JsonPropertyName("admin_status")] AdminStatusCheck? AdminStatus = null);

                    internal static class Program
                    {
                        private const string Region = "us-east-1";
                        private const string Service = "s3";
                        private const string Algorithm = "AWS4-HMAC-SHA256";
                        private const string SignedHeaders = "host;x-amz-content-sha256;x-amz-date";

                        private static async Task<int> Main(string[] args)
                        {
                            if (args.Length < 1)
                            {
                                Console.Error.WriteLine("probe-error:config path argument is required");
                                return 2;
                            }

                            ProbeConfig cfg;
                            try
                            {
                                cfg = JsonSerializer.Deserialize<ProbeConfig>(
                                    File.ReadAllText(args[0]),
                                    new JsonSerializerOptions(JsonSerializerDefaults.Web))
                                    ?? throw new InvalidOperationException("config is null");
                                if (string.IsNullOrWhiteSpace(cfg.Endpoint)
                                    || string.IsNullOrWhiteSpace(cfg.RootUser)
                                    || string.IsNullOrWhiteSpace(cfg.RootPassword)
                                    || cfg.Buckets is null || cfg.Buckets.Count == 0
                                    || (cfg.AdminStatus is not null
                                        && (string.IsNullOrWhiteSpace(cfg.AdminStatus.Dns)
                                            || cfg.AdminStatus.ExpectedNeighbors is null)))
                                    throw new InvalidOperationException("config fields are missing");
                            }
                            catch (Exception e)
                            {
                                Console.Error.WriteLine($"probe-error:invalid config ({e.GetType().Name})");
                                return 2;
                            }

                            try
                            {
                                using var client = new AmazonS3Client(
                                    new BasicAWSCredentials(cfg.RootUser, cfg.RootPassword),
                                    new AmazonS3Config
                                    {
                                        ServiceURL = cfg.Endpoint,
                                        ForcePathStyle = true,
                                        Timeout = TimeSpan.FromSeconds(10),
                                    });
                                foreach (var bucket in cfg.Buckets)
                                {
                                    try
                                    {
                                        await client.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });
                                    }
                                    catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound
                                                                      || e.ErrorCode is "NoSuchBucket" or "NotFound")
                                    {
                                        Console.Error.WriteLine($"bucket-missing:{bucket}");
                                        return 1;
                                    }
                                }
                                Console.WriteLine($"buckets-ok:{string.Join(',', cfg.Buckets)}");
                                if (cfg.AdminStatus is not null)
                                    return await CheckAdminStatusAsync(cfg.AdminStatus, cfg);
                                return 0;
                            }
                            catch (Exception e)
                            {
                                Console.Error.WriteLine($"probe-error:{e.GetType().Name}");
                                return 2;
                            }
                        }

                        // SigV4 GET /admin/replication/status root-кредом из probe.json
                        // (OwnS3.Protocol/Auth/SigV4HeaderVerifier.cs, arch/owns3/03 §1).
                        private static async Task<int> CheckAdminStatusAsync(AdminStatusCheck check, ProbeConfig cfg)
                        {
                            var host = $"{check.Dns}:9000";
                            const string path = "/admin/replication/status";
                            var payloadHex = HexSha256([]);
                            var amzDate = DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
                            var canonicalHeaders =
                                $"host:{host}\nx-amz-content-sha256:{payloadHex}\nx-amz-date:{amzDate}\n";
                            var canonical = $"GET\n{path}\n\n{canonicalHeaders}\n{SignedHeaders}\n{payloadHex}";
                            var scope = $"{amzDate[..8]}/{Region}/{Service}/aws4_request";
                            var toSign = $"{Algorithm}\n{amzDate}\n{scope}\n{HexSha256(Encoding.UTF8.GetBytes(canonical))}";
                            var signature = Convert.ToHexString(
                                Hmac(SigningKey(cfg.RootPassword, amzDate), Encoding.UTF8.GetBytes(toSign)))
                                .ToLowerInvariant();

                            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://{host}{path}");
                            request.Headers.TryAddWithoutValidation("Host", host);
                            request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
                            request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHex);
                            request.Headers.TryAddWithoutValidation("Authorization",
                                $"{Algorithm} Credential={cfg.RootUser}/{scope}, SignedHeaders={SignedHeaders}, Signature={signature}");
                            using var response = await client.SendAsync(request);
                            if (!response.IsSuccessStatusCode)
                            {
                                Console.Error.WriteLine($"admin-status-http:{(int)response.StatusCode}");
                                return 3;
                            }

                            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                            var actual = doc.RootElement.TryGetProperty("neighbors", out var neighbors)
                                ? neighbors.EnumerateArray()
                                    .Select(n => n.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "")
                                    .OrderBy(n => n, StringComparer.Ordinal).ToArray()
                                : [];
                            var expected = check.ExpectedNeighbors.OrderBy(n => n, StringComparer.Ordinal).ToArray();
                            if (!actual.SequenceEqual(expected, StringComparer.Ordinal))
                            {
                                Console.Error.WriteLine(
                                    $"admin-status-mismatch:expected={string.Join(',', expected)};actual={string.Join(',', actual)}");
                                return 3;
                            }
                            Console.WriteLine($"admin-status-ok:{string.Join(',', actual)}");
                            return 0;
                        }

                        private static byte[] SigningKey(string secret, string amzDate)
                        {
                            var key = Hmac(Encoding.UTF8.GetBytes("AWS4" + secret), Encoding.UTF8.GetBytes(amzDate[..8]));
                            key = Hmac(key, Encoding.UTF8.GetBytes(Region));
                            key = Hmac(key, Encoding.UTF8.GetBytes(Service));
                            return Hmac(key, Encoding.UTF8.GetBytes("aws4_request"));
                        }

                        private static byte[] Hmac(byte[] key, byte[] data) => HMACSHA256.HashData(key, data);

                        private static string HexSha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
                    }
                    """, ct);

            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in new[]
                     {
                         "publish", csproj, "-c", "Release", "--nologo",
                         "-p:NuGetAudit=false", "-o", ProbePublishDir,
                     })
                psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi)!;
            var stdout = await process.StandardOutput.ReadToEndAsync(ct);
            var stderr = await process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            Directory.CreateDirectory(Path.GetDirectoryName(ProbePublishLog)!);
            await File.WriteAllTextAsync(ProbePublishLog,
                stdout + stderr + $"EXIT={process.ExitCode}\n", ct);
            if (process.ExitCode != 0 || !File.Exists(dll))
                throw new ApplicationException(
                    $"S3Probe publish failed (EXIT={process.ExitCode}); see {ProbePublishLog}");
            _probePublished = true;
        }
        finally
        {
            ProbePublishGate.Release();
        }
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
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await DisposeCoreAsync();
        }
        finally
        {
            // probe.json содержит root-креды: удаляется после сценария при любом исходе.
            if (Directory.Exists(ProbeConfigDir))
                Directory.Delete(ProbeConfigDir, recursive: true);
        }
    }

    private async ValueTask DisposeCoreAsync()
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
                    await DockerLogsCombinedAsync(id));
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
            var diagnosticsPath = $"/tmp/datacluster-stage10-checks/t6-telemetry-errors-{RunTag}.log";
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
        var probePrefix = "/s3probe-" + RunTag + "-";
        return name == "/" + ContainerName
               || (name.StartsWith(prefix, StringComparison.Ordinal)
                   && DomainValidation.IsValidName(name[prefix.Length..]))
               || (name.StartsWith(probePrefix, StringComparison.Ordinal)
                   && name[probePrefix.Length..].All(char.IsAsciiDigit));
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
