using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using DataCluster.EtcdNode.Core.Etcd;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Docker;

// Окружение интеграций состава EtcdNode: testcontainers-сеть etcdm-<guid>-net
// + единственный внешний etcd-член etcd-seed (bare etcd 3.5 для тестов состава,
// initial-cluster-state=new). Клиентская грань — динамический host-порт
// (AGENTS.md); peer-грань — имена в сети контура, host-публикаций нет
// (arch/etcdnode/04-placement.md). Готовность — POST-ретрай (встроенные HTTP-wait шлют GET,
// /v3/* требует POST). Полный teardown при любом исходе: свои ключи →
// контейнер → сеть; успех DisposeAsync сети/контейнера — ассерт чистоты
// (удаление несуществующих объектов testcontainers падает).
// Аутентификация (задача 9, паттерн п.1; ответ 8.1): харнесс в роли seed
// (10-etcd-auth.md §3) включает auth риг-etcd всегда — учётка root (решение 8.4,
// учётка ДО auth, 10 §6) + роль root + enable; креды (root + тестовый пароль)
// получает Gateway фикстуры (через него ходят и риг-гейтвеи). ResetSeedAsync
// пересоздаёт seed-контур и заново включает auth тем же паролем. WAF-хост
// EtcdApiFixture получает auth-enabled etcd, его шлюз — те же креды.
public sealed class EtcdMembershipEnvironment : IAsyncLifetime
{
    // Уникальный тег прогона: имя сети уникально на каждый запуск.
    public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];

    // Идентификатор установки (16 бит, 4 строчных hex) на прогон: харнесс в
    // роли seed публикует его в /settings/etcdnode/installationId ДО доводки
    // состава, все managed-имена строятся с этим <i> (00-etcd-contract.md §5).
    public ushort InstallationId { get; } = BinaryPrimitives.ReadUInt16BigEndian(
        RandomNumberGenerator.GetBytes(2));

    public string InstallationIdHex => InstallationId.ToString("x4", CultureInfo.InvariantCulture);

    // Тестовый пароль харнесса (константа — живёт только в харнессе и памяти
    // тестируемых агентов; спека §6.1; значение не логируется).
    public const string TestPassword = "it-membership-pw-6b21f4";

    public string NetworkName => $"etcdm-{RunTag}-net";

    private readonly INetwork _network;

    private IContainer _etcd;

    // ownS3-нода цели слепков (шаг 9): поднимается ЛЕНИВО (только тестам
    // слепков нужна; member-API-тесты образ не грузят) — образ owns3:dev
    // внешний (репозиторий ../OwnS3), порт 9000 динамический, та же сеть.
    private IContainer? _ownS3;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    // Уникальный префикс сценария в etcd (изоляция ключей серий).
    public string TestPrefix { get; } = "/etcd-mit-" + Guid.NewGuid().ToString("N")[..8];

    public string Endpoint { get; private set; } = "";

    public EtcdGateway Gateway { get; }

    // Публичный конструктор БЕЗ параметров — требование xUnit к collection
    // fixture (активация рефлексией). Риг-etcd всегда с auth (харнесс в роли seed).
    public EtcdMembershipEnvironment()
    {
        _network = new NetworkBuilder()
            .WithName(NetworkName)
            .Build();
        _etcd = new ContainerBuilder("192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21")
            .WithNetwork(_network)
            .WithNetworkAliases("etcd-seed")
            .WithCommand(
                "etcd",
                "--name=etcd-seed",
                "--data-dir=/etcd-data",
                "--listen-client-urls=http://0.0.0.0:2379",
                "--advertise-client-urls=http://etcd-seed:2379",
                // Peer — по имени сети (alias etcd-seed): managed-узлы
                // резолвят etcd-seed контура внутри etcdm-<guid>-net.
                "--listen-peer-urls=http://0.0.0.0:2380",
                "--initial-advertise-peer-urls=http://etcd-seed:2380",
                "--initial-cluster=etcd-seed=http://etcd-seed:2380",
                "--initial-cluster-state=new")
            .WithPortBinding(2379, assignRandomHostPort: true)
            .Build();
        var credentials = new EtcdCredentialStore();
        credentials.Set("root", TestPassword);
        Gateway = new EtcdGateway(_http, credentials);
    }

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await EnsureEtcdNodeImageAsync(ct);
        await _network.CreateAsync(ct);
        await _etcd.StartAsync(ct);
        Endpoint = $"http://localhost:{_etcd.GetMappedPublicPort(2379)}";
        await WaitReadyAsync(ct);
        await EnableAuthAsync(ct);
        await WriteInstallationIdAsync(ct);
    }

    // Харнесс в роли seed (10-etcd-auth.md §3 «тестовый харнесс»): учётка root
    // (решение 8.4) ДО auth + роль root + включение auth (10 §6). Идемпотентно
    // (повторные user/add, grant, enable — успех); значение пароля не логируется.
    private async Task EnableAuthAsync(CancellationToken ct)
    {
        var add = await Gateway.AuthUserAddAsync(Endpoint, "root", TestPassword, ct);
        add.IsSuccess.Should().BeTrue(add.Error?.Message);
        var grant = await Gateway.AuthUserGrantRoleAsync(Endpoint, "root", "root", ct);
        grant.IsSuccess.Should().BeTrue(grant.Error?.Message);
        var enable = await Gateway.AuthEnableAsync(Endpoint, ct);
        enable.IsSuccess.Should().BeTrue(enable.Error?.Message);
    }

    // Харнесс в роли seed (00-etcd-contract.md §5): идентификатор установки
    // пишется на прогон один раз; повторный seed с сохранёнными данными его
    // не перезаписывает (txn NotExists в production, здесь — прямой Put до старта).
    private async Task WriteInstallationIdAsync(CancellationToken ct)
    {
        var put = await Gateway.PutAsync(
            Endpoint, SettingsKeys.InstallationId, InstallationIdHex, lease: null, ct);
        put.IsSuccess.Should().BeTrue(put.Error?.Message);
    }

    public async ValueTask DisposeAsync()
    {
        // Телеметрия (N15): docker-логи etcd-seed и всех контейнеров сети
        // снимаются ДО удаления — разбор падений без перезапуска тестов.
        var telemetryDir = $"/tmp/datacluster-etcdm-it-{RunTag}";
        try
        {
            var seedName = _etcd.Name.TrimStart('/');
            var seedLogs = await DockerLogsAsync(seedName);
            if (seedLogs.Length > 0)
            {
                Directory.CreateDirectory(telemetryDir);
                await File.WriteAllTextAsync($"{telemetryDir}/etcd-seed.log", seedLogs);
            }
            var attached = await RunDockerAsync(
                $"ps -a --filter network={NetworkName} --format \"{{{{.Names}}}}\"", okWhenMissing: true);
            foreach (var name in attached.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var logs = await DockerLogsAsync(name);
                if (logs.Length > 0)
                {
                    Directory.CreateDirectory(telemetryDir);
                    await File.WriteAllTextAsync($"{telemetryDir}/{name}.log", logs);
                }
            }
        }
        catch (Exception ex)
        {
            // телеметрия — лучшее усилие: ошибка записывается в файл, teardown продолжается
            try
            {
                Directory.CreateDirectory(telemetryDir);
                await File.WriteAllTextAsync($"{telemetryDir}/telemetry-error.txt", ex.ToString());
            }
            catch (Exception)
            {
                // запись ошибки телеметрии не прерывает teardown
            }
        }

        // Teardown при любом исходе: свои ключи → контейнеры → сеть
        // (канон изоляции; порядок — лучшее усилие, падение dispose
        // сети/контейнера валит тест — это ассерт чистоты окружения).
        if (Endpoint.Length > 0)
        {
            await Gateway.DeleteAsync(Endpoint, TestPrefix, prefix: true, CancellationToken.None);
            await Gateway.DeleteAsync(Endpoint, SettingsKeys.InstallationId, prefix: false, CancellationToken.None);
        }
        _http.Dispose();
        await _etcd.DisposeAsync();
        if (_ownS3 is { } ownS3)
            await ownS3.DisposeAsync();
        await _network.DeleteAsync();
    }

    // Гейт статики (arch/etcdnode/01-agent.md): membership-тесты создают
    // managed-узлы из образа агента — без него серия падает пачкой
    // непонятных ошибок; fail-fast с рецептом.
    private static async Task EnsureEtcdNodeImageAsync(CancellationToken ct)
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

    // Пересоздание seed-контура (анти-отравление серии): свежий etcd без
    // managed-членов и ключей — cleanup кейса зовёт при упорном (raft-
    // транзиент) отказе вывода членов; следующий кейс серии строит rig по
    // свежему env.Endpoint и получает чистый raft-состав. Host-порт меняется
    // на новый динамический (Endpoint обновляется). Auth включается заново
    // тем же паролем (свежий etcd — auth выключен; стор кредов не меняется).
    public async Task ResetSeedAsync(CancellationToken ct)
    {
        await _etcd.DisposeAsync();
        _etcd = new ContainerBuilder("192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21")
            .WithNetwork(_network)
            .WithNetworkAliases("etcd-seed")
            .WithCommand(
                "etcd",
                "--name=etcd-seed",
                "--data-dir=/etcd-data",
                "--listen-client-urls=http://0.0.0.0:2379",
                "--advertise-client-urls=http://etcd-seed:2379",
                "--listen-peer-urls=http://0.0.0.0:2380",
                "--initial-advertise-peer-urls=http://etcd-seed:2380",
                "--initial-cluster=etcd-seed=http://etcd-seed:2380",
                "--initial-cluster-state=new")
            .WithPortBinding(2379, assignRandomHostPort: true)
            .Build();
        await _etcd.StartAsync(ct);
        Endpoint = $"http://localhost:{_etcd.GetMappedPublicPort(2379)}";
        await WaitReadyAsync(ct);
        await EnableAuthAsync(ct);
        await WriteInstallationIdAsync(ct);
    }

    // ownS3-нода (лениво): контейнер owns3:dev в сети контура, порт 9000 —
    // динамический host-порт; root-креды тестовые.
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
            // Ключ backups — тот же, что сидится в /s3/clusters/eb/secrets
            // (формат env ноды): экспортёр ходит этим ключом.
            .WithEnvironment("OWNS3_ACCESS_KEYS__0__ACCESSKEY", "eb-key")
            .WithEnvironment("OWNS3_ACCESS_KEYS__0__SECRETKEY", "eb-secret")
            .WithEnvironment("OWNS3_ACCESS_KEYS__0__POLICY", "read-write")
            .WithPortBinding(9000, assignRandomHostPort: true)
            .Build();
        await _ownS3.StartAsync(ct);
        OwnS3Endpoint = $"http://localhost:{_ownS3.GetMappedPublicPort(9000)}";
        await WaitOwnS3ReadyAsync(ct);
    }

    // Сид etcd-backup контура в etcd окружения (§6): config с
    // признаком etcd_backup, endpoints хост:порт, secrets с ключом backups;
    // фиксированный слепковый bucket создаётся root-кредами (в проде его
    // создаёт S3Worker P3 — здесь нода «сырая»).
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
            $"localhost:{port}", lease: null, ct);
        await Gateway.PutAsync(Endpoint, "/s3/clusters/eb/secrets",
            """{"root_user":"it-root","root_password":"it-root-password","access_keys":[{"name":"backups","access_key":"eb-key","secret_key":"eb-secret","policy":"read-write"}]}""",
            lease: null, ct);
    }

    // Сид с битыми endpoints (кейс транзиента цели): цель резолвится, но
    // недостижима — FAILED-статус с маркером цели.
    public async Task SeedEtcdBackupClusterBrokenEndpointsAsync()
    {
        await StartOwnS3Async();
        var ct = TestContext.Current.CancellationToken;
        await Gateway.PutAsync(Endpoint, "/s3/clusters/eb/endpoints",
            "localhost:1", lease: null, ct);
    }

    // Фиксированный слепковый bucket на ноде (root-креды, идемпотентно).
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
        catch (Amazon.S3.AmazonS3Exception ex) when (ex.Message.Contains("already", StringComparison.OrdinalIgnoreCase))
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
                // нода ещё поднимается — ждём следующую попытку
            }

            await Task.Delay(1000, ct);
        }

        throw new InvalidOperationException($"ownS3 at {OwnS3Endpoint} did not come up within 30 s");
    }

    // Put-хелпер интеграций: ключ → значение (свой префикс сценария).
    public Task PutAsync(string key, string value)
        => Gateway.PutAsync(Endpoint, TestPrefix + key, value, null, TestContext.Current.CancellationToken);

    // Get-хелпер интеграций: ключ префикса сценария → Kv?.
    public Task<Result<Kv?>> GetAsync(string key)
        => Gateway.GetAsync(Endpoint, TestPrefix + key, TestContext.Current.CancellationToken);

    // Готовность seed-etcd: 30 попыток × (проба с 3-с таймаутом + пауза 1 с),
    // бюджет ≈ 120 с в худшем случае (отказы соединения до поднятия ноды).
    private async Task WaitReadyAsync(CancellationToken ct)
    {
        using var probeClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        for (var i = 0; i < 30; i++)
        {
            try
            {
                using var probe = await probeClient.PostAsync(
                    Endpoint + "/v3/maintenance/status",
                    new StringContent("{}", Encoding.UTF8, "application/json"),
                    ct);
                if (probe.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // etcd ещё поднимается — ждём следующую попытку
            }

            await Task.Delay(1000, ct);
        }

        throw new InvalidOperationException(
            $"etcd at {Endpoint} did not come up within 30 probes (≈120 s worst case)");
    }

    // docker CLI: только stdout; okWhenMissing — ненулевой exit даёт пустую строку.
    private static async Task<string> RunDockerAsync(string args, bool okWhenMissing)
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

    // docker CLI: логи контейнера — захват stdout+stderr (etcd пишет в stderr);
    // ненулевой exit даёт пустую строку.
    private static async Task<string> DockerLogsAsync(string name)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker", $"logs --tail 20000 {name}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        if (process.ExitCode != 0)
            return "";
        return await stdoutTask + await stderrTask;
    }
}

// Одно окружение на интеграции состава EtcdNode: сеть+etcd-seed поднимаются один,
// dispose фикстуры — полная зачистка серии. Parallelization ВЫКЛЮЧЕНА: состав
// кластера — глобальное состояние, etcd 3.5 допускает ровно ОДИН unstarted
// learner (повторный add того же peer-URL → "too many learner members").
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EtcdMembershipCollection : ICollectionFixture<EtcdMembershipEnvironment>
{
    public const string Name = "etcdnode-membership-env";
}
