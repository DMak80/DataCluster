using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.Core.Membership;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

// Окружение EtcdNode-интеграций (arch/etcdnode/01-agent.md): контур ИЗ ОБРАЗА
// datacluster/etcdnode с тегом ветки — ТРИ узла (etcd + supervisord + живой агент) в
// testcontainers-сети etcdn-<guid>-net, общий initial-cluster, host-порт
// клиентской грани — только node1, динамический (AGENTS.md). Три узла —
// канонический managed-контур: кворум 2 переживает остановку одного члена
// (кейс ветки F: смерть лидера не рушит запись). Агентам — БЫСТРЫЕ
// интервалы (MIN/RETRY 1 с) для поведенческих кейсов фильтра. ownS3-нода
// цели — лениво (образ owns3:dev внешний, порт 9000 динамический).
// Полный teardown при любом исходе: ключи домена/посева → контейнеры →
// именованные тома → сеть; завершается АССЕРТОМ чистоты прогона
// (канон изоляции).
// Аутентификация (задача 9, паттерн п.1; ответ 8.1): после готовности контура
// харнесс в роли seed (10-etcd-auth.md §3) включает auth (учётка root ДО auth,
// 10 §6, решение 8.4) и раздаёт пароль агентам узлов через хост-порт их API
// (харнесс-серт CN etcdnode; серт фикстур CN panel вне фазы бутстрапа даёт
// 403 — 09-api-sections.md §2/10-etcd-auth.md §5). Gateway фикстуры — с
// кредами (root + тестовый пароль); гонка «агент стартовал до auth» закрыта
// re-probe non-seed (ответ 8.2) и стором пароля (задача 2 п.3).
public sealed class EtcdNodeEnvironment : IAsyncLifetime
{
    // Уникальный тег прогона: имена сети/томов уникальны на каждый запуск.
    public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];

    // Идентификатор установки (4 hex) общего контура: задаёт общий <i> для
    // валидных managed-имён в SAN и sentinel-объектах изоляции.
    public ushort InstallationId { get; } = BinaryPrimitives.ReadUInt16BigEndian(
        RandomNumberGenerator.GetBytes(2));

    public string InstallationIdHex => InstallationId.ToString("x4", CultureInfo.InvariantCulture);

    // Тестовый пароль харнесса (константа — живёт только в харнессе и памяти
    // агентов; спека §6.1; значение не логируется).
    public const string TestPassword = "it-contour-pw-93ad57";

    public string NetworkName => $"etcdn-{RunTag}-net";

    private readonly INetwork _network;
    private IContainer? _node1;
    private IContainer? _node2;
    private IContainer? _node3;

    // ownS3-нода цели слепков: поднимается ЛЕНИВО (только кейсам выгрузки
    // нужна); образ owns3:dev внешний (репозиторий ../OwnS3).
    private IContainer? _ownS3;

    // Бакет слепков создаётся один раз на окружение (PutBucket идемпотентен,
    // но повторные сетевые вызовы в каждом кейсе не нужны).
    private bool _snapshotBucketEnsured;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    // Клиентская грань node1 (динамический host-порт).
    public string Endpoint { get; private set; } = "";

    // Фактические host-порты каждого узла: Docker при docker start/рестарте
    // контейнера может пере-выделить эфемерные порты (testcontainers кэширует
    // первичный маппинг), поэтому порты обновляются через docker port.
    private readonly Dictionary<string, int> _etcdPorts = [];
    private readonly Dictionary<string, int> _apiPorts = [];

    public EtcdGateway Gateway { get; }

    // API-PKI интеграционного контура: per-install API-CA, один серверный серт
    // с SAN всех имён узлов и один клиентский серт панели (mTLS-грань EtcdNode).
    public string ApiCaPem { get; private set; } = "";
    public string ApiCaKeyPem { get; private set; } = "";
    public string ServerCertPem { get; private set; } = "";
    public string ServerKeyPem { get; private set; } = "";
    public string ClientCertPem { get; private set; } = "";
    public string ClientKeyPem { get; private set; } = "";

    // Харнесс-серт CN etcdnode (задача 9): раздача пароля через хост-порт узла
    // (09-api-sections.md §2/§4) И env внутреннего клиентского серта узлов
    // (01-agent.md §3 — им лидер досылает пароль узлам: ветка F после
    // kill/start, takeover).
    public string EtcdNodeClientCertPem { get; private set; } = "";
    public string EtcdNodeClientKeyPem { get; private set; } = "";

    public EtcdNodeEnvironment()
    {
        _network = new NetworkBuilder()
            .WithName(NetworkName)
            .Build();
        var credentials = new EtcdCredentialStore();
        credentials.Set("root", TestPassword);
        Gateway = new EtcdGateway(_http, credentials);
    }

    private const string InitialCluster =
        "node1=http://node1:2380,node2=http://node2:2380,node3=http://node3:2380";

    // Узел контура: образ агента, ETCD_ARGS общим составом, агент —
    // ускоренные интервалы (значения остальных — дефолты env узла,
    // arch/etcdnode/01-agent.md §3). Client-грань КАЖДОГО узла получает
    // свой динамический host-порт (AGENTS.md: без литералов): Endpoint —
    // node1; EndpointOf — любой живой узел (кейс ветки F читает контур,
    // когда лидер node1 остановлен).
    private IContainer BuildNode(string name)
    {
        return new ContainerBuilder(BranchImageTag.Image("datacluster/etcdnode"))
            .WithNetwork(_network)
            .WithNetworkAliases(name)
            .WithEnvironment("ETCD_ARGS",
                $"--name={name} --data-dir=/etcd-data"
                + $" --listen-client-urls=http://0.0.0.0:2379 --advertise-client-urls=http://{name}:2379"
                + $" --listen-peer-urls=http://0.0.0.0:2380 --initial-advertise-peer-urls=http://{name}:2380"
                + $" --initial-cluster={InitialCluster} --initial-cluster-state=new")
            .WithEnvironment("ETCDNODE_NODE_NAME", name)
            .WithEnvironment("ETCDNODE_ROLE", "external")
            .WithEnvironment("ETCDNODE_API_ADVERTISE_URL", $"https://{name}:8080")
            .WithEnvironment("ETCDNODE_API_TLS_CERT", ServerCertPem)
            .WithEnvironment("ETCDNODE_API_TLS_KEY", ServerKeyPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CA", ApiCaPem)
            // Внутренний клиентский серт CN etcdnode (01 §3): лидер досылает
            // пароль узлам (g-etcd-auth.md §3).
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_CERT", EtcdNodeClientCertPem)
            .WithEnvironment("ETCDNODE_API_TLS_CLIENT_KEY", EtcdNodeClientKeyPem)
            .WithEnvironment("ETCDNODE_DOCKER__MODE", "Plain")
            // имя docker-хоста размещения ( placement-таблица Plain-драйвера);
            // пробы узлов — по именам сети контура, host-адресация не нужна.
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__NAME", "local")
            // Общий контур НЕ монтирует docker.sock (N27): production orphan-cleanup
            // глобален по канону, поэтому агенты общего контура не имеют docker-доступа
            // (вызовы к несуществующему сокету → Failed, удалений чужих объектов нет).
            .WithEnvironment("ETCDNODE_DOCKER__HOSTS__0__ENDPOINT", "unix:///run/etcdnode-no-docker.sock")
            .WithEnvironment("ETCDNODE_DOCKER__NETWORK", NetworkName)
            .WithEnvironment("ETCDNODE_DOCKER__IMAGES__ETCD_NODE", BranchImageTag.Image("datacluster/etcdnode"))
            .WithEnvironment("ETCDNODE_THRESHOLDS__NODE_BOOT_SEC", "60")
            .WithEnvironment("ETCDNODE_LOOPS__SCAN_INTERVAL_SEC", "1")
            .WithEnvironment("ETCDNODE_LOOPS__KEEPALIVE_SEC", "2")
            // MinIntervalSec: канон-дефолт 5; поведенческим кейсам нужно ускорение 1
            .WithEnvironment("ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC", "1")
            // Retry 5 c (не 1): при битой/отсутствующей цели агент-лидер
            // перезапускает слепок каждый RetryIntervalSec — секудная молотьба
            // перегружала серию; 5 с достаточно для бюджетов кейсов.
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC", "5")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__TIMEOUT_SEC", "10")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__INTERVAL_MIN", "360")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETENTION_FILES", "3")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS", "3")
            .WithEnvironment("ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN", "60")
            // Именованные тома (не анонимные VOLUME-декларации образа): явная
            // зачистка в teardown, ассерт чистоты.
            .WithVolumeMount($"{NetworkName}-{name}-data", "/etcd-data")
            .WithVolumeMount($"{NetworkName}-{name}-snapshots", "/snapshots")
            .WithPortBinding(2379, assignRandomHostPort: true)
            .WithPortBinding(8080, assignRandomHostPort: true)
            .Build();
    }

    // Client-грань API узла по имени (динамический host-порт 8080).
    public string ApiEndpointOf(string name)
        => $"https://localhost:{_apiPorts[name]}";

    // HTTP-клиент mTLS API узла: валидация серверного серта по API-CA контура,
    // опциональный клиентский серт панели (API-CA).
    public HttpClient CreateApiClient(string name, bool withClientCert = true)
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
        if (withClientCert)
        {
            var pem = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(ClientCertPem, ClientKeyPem);
            handler.SslOptions.ClientCertificates = new System.Security.Cryptography.X509Certificates.X509CertificateCollection
            {
                System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                    pem.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12), null),
            };
        }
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

    // Client-грань узла по имени (динамический host-порт).
    public string EndpointOf(string name)
        => $"http://localhost:{_etcdPorts[name]}";

    // Обновить фактические host-порты узла (2379 и 8080) через docker port.
    private async Task RefreshNodePortsAsync(string name)
    {
        var containerName = Node(name).Name.TrimStart('/');
        _etcdPorts[name] = await ReadMappedPortAsync(containerName, 2379);
        _apiPorts[name] = await ReadMappedPortAsync(containerName, 8080);
    }

    private async Task<int> ReadMappedPortAsync(string containerName, int containerPort)
    {
        // Пустой вывод docker port / нечисловой порт — явный сбой НА МЕСТЕ
        // с внятной диагностикой: иначе endpoint уехал бы в кейсы отложенным
        // невнятным падением чтений.
        var raw = await DockerAsync($"port {containerName} {containerPort}/tcp", okWhenMissing: false);
        var portPart = raw.Trim().Split('\n')[0].Split(':')[^1];
        if (!ushort.TryParse(portPart, out var port))
            throw new ApplicationException(
                $"docker port {containerName} {containerPort}/tcp returned no numeric host port: '{raw.Trim()}'");
        return port;
    }

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await EnsureEtcdNodeImageAsync(ct);
        (ApiCaPem, ApiCaKeyPem) = Api.TestPki.GenerateCa("etcdnode-it-api");
        (ServerCertPem, ServerKeyPem) = Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "node1",
            "node2", "node3", "etcd-seed",
            EtcdNodeName.Format(InstallationId, 1),
            EtcdNodeName.Format(InstallationId, 2),
            EtcdNodeName.Format(InstallationId, 3));
        (ClientCertPem, ClientKeyPem) = Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "panel");
        (EtcdNodeClientCertPem, EtcdNodeClientKeyPem) =
            Api.TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "etcdnode");
        await _network.CreateAsync(ct);
        _node1 = BuildNode("node1");
        _node2 = BuildNode("node2");
        _node3 = BuildNode("node3");
        // Кворум 2 из 3: стартуем все, готовность — по клиентской грани node1.
        await _node1.StartAsync(ct);
        await _node2.StartAsync(ct);
        await _node3.StartAsync(ct);
        foreach (var name in new[] { "node1", "node2", "node3" })
            await RefreshNodePortsAsync(name);
        Endpoint = EndpointOf("node1");
        await WaitReadyAsync(ct);
        await WaitApiReadyAsync(ct);
        // Харнесс-auth (задача 9 п.1; бюджет — в пределах существующего
        // ожидания старта фикстуры, ≤100 с AGENTS.md; НОВЫХ бюджетов нет).
        await EnableAuthAsync(ct);
        await DistributePasswordAsync(ct, "node1", "node2", "node3");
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
    private async Task DistributePasswordAsync(CancellationToken ct, params string[] names)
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

    // N23: ожидание Kestrel API каждого узла: поллинг открытого /healthz в
    // пределах 30 с до любого HTTP-ответа (200/Degraded/503 — главное, слушает).
    private async Task WaitApiReadyAsync(CancellationToken ct)
        => await WaitApiReadyAsync(ct, "node1", "node2", "node3");

    private async Task WaitApiReadyAsync(CancellationToken ct, params string[] names)
    {
        foreach (var name in names)
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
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

    public async ValueTask DisposeAsync()
    {
        await DisposeCoreAsync();
    }

    private async ValueTask DisposeCoreAsync()
    {
        // Teardown при любом исходе: ключи → контейнеры → тома → сеть
        // (канон изоляции). Null-гварды полей: fail-fast
        // гейта образа (до присвоений) не должен маскироваться NRE —
        // исходное ApplicationException с рецептом остаётся единственной
        // ошибкой dispose.
        if (Endpoint.Length > 0)
        {
            // Домен агентов и посев цели — целиком нашего контура.
            await Gateway.DeleteAsync(Endpoint, "/etcd/", prefix: true, CancellationToken.None);
            await Gateway.DeleteAsync(Endpoint, "/s3/clusters/", prefix: true, CancellationToken.None);
            await Gateway.DeleteAsync(Endpoint, "/workers/api_tls/etcdnode", prefix: false, CancellationToken.None);
        }

        // Телеметрия (канон телеметрии): docker-логи всех
        // контейнеров прогона снимаются ДО удаления — разбор падений без
        // перезапуска тестов.
        var telemetryDir = $"/tmp/datacluster-etcdn-it-{RunTag}";
        foreach (var name in new[] { "node1", "node2", "node3" })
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
        if (_node1 is { } node1)
            await node1.DisposeAsync();
        if (_node2 is { } node2)
            await node2.DisposeAsync();
        if (_node3 is { } node3)
            await node3.DisposeAsync();
        if (_ownS3 is { } ownS3)
            await ownS3.DisposeAsync();
        foreach (var suffix in new[]
                 {
                     "node1-data", "node1-snapshots", "node2-data", "node2-snapshots",
                     "node3-data", "node3-snapshots",
                 })
            await RemoveVolumeAsync($"{NetworkName}-{suffix}");
        await _network.DeleteAsync();

        // АССЕРТ ЧИСТОТЫ (канон изоляции): в сети нет
        // контейнеров, тома/сеть прогона удалены — иначе dispose падает.
        await AssertCleanAsync();
    }

    // Ассерт чистоты прогона: (1) в сети нет подключённых контейнеров
    // (отсутствие сети — тоже чисто: testcontainers мог удалить её раньше);
    // (2) сеть и все тома тега не существуют.
    private async Task AssertCleanAsync()
    {
        var attached = await DockerAsync(
            $"network inspect {NetworkName} --format \"{{{{len .Containers}}}}\"", okWhenMissing: true);
        var attachedCount = attached.Trim();
        attachedCount.Should().BeOneOf("", "0",
            $"containers of {NetworkName} must be disposed before network teardown");

        var networkGone = await DockerAsync($"network inspect {NetworkName}", okWhenMissing: true);
        networkGone.Should().BeEmpty($"network {NetworkName} must be deleted by teardown");
        foreach (var name in new[]
                 {
                     $"{NetworkName}-node1-data", $"{NetworkName}-node1-snapshots",
                     $"{NetworkName}-node2-data", $"{NetworkName}-node2-snapshots",
                     $"{NetworkName}-node3-data", $"{NetworkName}-node3-snapshots",
                 })
        {
            var volumeGone = await DockerAsync($"volume inspect {name}", okWhenMissing: true);
            volumeGone.Should().BeEmpty($"volume {name} must be deleted by teardown");
        }
    }

    // docker CLI: вывод stdout; okWhenMissing — ненулевой exit даёт пустую
    // строку (объект не существует; docker CLI кодит «not found» как 1),
    // прочие ошибки — исключение. Оба перенаправленных потока читаются
    // ПАРАЛЛЕЛЬНО ожиданию выхода: иначе пайп (64 КБ) заполняется выводом
    // (docker logs контейнера с сотнями МБ логов) и процесс блокируется
    // на записи навсегда — WaitForExitAsync не завершается.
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

    // Именованный том прогона — docker CLI с проверкой exit (testcontainers-
    // обёртки томов не создавали: тома смонтированы builder'ом контейнера).
    private static async Task RemoveVolumeAsync(string name)
        => await DockerAsync($"volume rm {name}", okWhenMissing: false);

    // docker CLI для тестовых проверок (sentinel-изоляция и т.п.).
    public Task<string> DockerCliAsync(string args) => DockerAsync(args, okWhenMissing: false);

    // Гейт статики: контур поднимается из образа агента — без него серия
    // падает пачкой непонятных ошибок; fail-fast с рецептом. Копия гейта
    // EtcdNodeEnvironment (прецедент планов интеграции; вынос в общий
    // хелпер — отдельная задача, не рефакторим).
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

    // Смерть узла контура (кейс ветки F): docker kill — SIGKILL, БЕЗ
    // graceful-стопа: хост агента не успевает отозвать lease лидерства —
    // ключ гаснет только по TTL (штатная остановка ревокает мгновенно и
    // это ДРУГОЙ сценарий — takeover сразу).
    public async Task KillNodeAsync(string name)
    {
        var containerName = Node(name).Name.TrimStart('/');
        await DockerAsync($"kill {containerName}", okWhenMissing: false);
    }

    // Возврат убитого узла: docker start (CLI) — testcontainers StartAsync
    // на exited-контейнере пересоздаёт контейнер. Пере-бинд host-портов НЕ
    // гарантирует прежние номера (docker start пере-выделяет эфемерные порты
    // publish'а) — фактические порты 2379 и 8080 опрашиваются после старта для
    // ЛЮБОГО узла; Endpoint окружения (node1) обновляется.
    public async Task StartNodeAsync(string name)
    {
        var containerName = Node(name).Name.TrimStart('/');
        await DockerAsync($"start {containerName}", okWhenMissing: false);
        await RefreshNodePortsAsync(name);
        if (name == "node1")
            Endpoint = EndpointOf("node1");
        // Возвращённый узел поднимает Kestrel/API не мгновенно: без ожидания
        // следующий кейс серии может попасть в рестарт node и получить reset
        // TLS-хендшейка. Ждём API именно возвращённого узла (≤30 с).
        await WaitApiReadyAsync(TestContext.Current.CancellationToken, name);
    }

    // Список файлов в томе /snapshots узла (docker exec ls; пустой том —
    // пустая строка): ассерт «слепки снимает только лидер».
    public async Task<string> SnapshotFilesOfAsync(string name)
        => await DockerAsync(
            $"exec {Node(name).Name.TrimStart('/')} ls /snapshots", okWhenMissing: false);

    private IContainer Node(string name) => name switch
    {
        "node1" => _node1 ?? throw new InvalidOperationException("node1 is not built"),
        "node2" => _node2 ?? throw new InvalidOperationException("node2 is not built"),
        "node3" => _node3 ?? throw new InvalidOperationException("node3 is not built"),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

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

    // Сид etcd-backup контура в etcd окружения (§6):
    // config с признаком etcd_backup, endpoints, secrets с ключом backups;
    // фиксированный слепковый bucket создаётся root-кредами. Endpoints ДВА:
    // сетевой alias owns3:9000 первым — S3-клиент агента (в контейнере узла;
    // localhost агенту не резолвит ownS3), host-порт вторым — хостовые
    // экспортёр-кейсы выбирают его из списка.
    public async Task SeedEtcdBackupClusterAsync()
    {
        await StartOwnS3Async();
        var ct = TestContext.Current.CancellationToken;
        await EnsureSnapshotBucketAsync();
        var port = _ownS3!.GetMappedPublicPort(9000);
        // Пишем только отличающееся значение: повторный сид в каждом кейсе не
        // должен менять mod_revision (иначе это «важное изменение» и лишний
        // слепок, который затягивает окна тишины поведенческих кейсов).
        await PutIfChangedAsync("/s3/clusters/eb/config",
            $$"""{"platform":"owns3","nodes":1,"created_unix":1756500000,"etcd_backup":true}""",
            ct);
        await PutIfChangedAsync("/s3/clusters/eb/endpoints",
            $"owns3:9000,localhost:{port}", ct);
        await PutIfChangedAsync("/s3/clusters/eb/secrets",
            """{"root_user":"it-root","root_password":"it-root-password","access_keys":[{"name":"backups","access_key":"eb-key","secret_key":"eb-secret","policy":"read-write"}]}""",
            ct);
    }

    private async Task PutIfChangedAsync(string key, string value, CancellationToken ct)
    {
        var current = await Gateway.GetAsync(Endpoint, key, ct);
        if (current.IsSuccess && current.Value is { } kv && kv.Value == value)
            return;
        var put = await Gateway.PutAsync(Endpoint, key, value, lease: null, ct);
        if (!put.IsSuccess)
            throw new ApplicationException($"seed put {key} failed: {put.Error?.Message}");
    }

    // Сид с битыми endpoints (кейс транзиента цели): цель резолвится, но
    // недостижима И агенту (localhost:1 его контейнера), И хосту — FAILED.
    public async Task SeedEtcdBackupClusterBrokenEndpointsAsync()
    {
        await StartOwnS3Async();
        var ct = TestContext.Current.CancellationToken;
        await PutIfChangedAsync("/s3/clusters/eb/endpoints", "localhost:1", ct);
    }

    // S3-endpoint хостовых кейсов: из списка цели берём host-порт (localhost);
    // первый элемент списка — сетевой alias owns3:9000 для АГЕНТА в контейнере
    // (хостом не резолвится).
    public static string HostS3Endpoint(EtcdBackupTarget target)
        => target.Endpoints.FirstOrDefault(
               e => e.Contains("localhost", StringComparison.Ordinal))
           ?? target.Endpoints[0];

    // Фиксированный слепковый bucket на ноде (root-креды, идемпотентно).
    private async Task EnsureSnapshotBucketAsync()
    {
        if (_snapshotBucketEnsured)
            return;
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

        _snapshotBucketEnsured = true;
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

    // Put-хелпер интеграций: абсолютный ключ контура → значение (результат
    // ассертится кейсами — молчаливая потеря put'а недопустима).
    public Task<Result> PutAsync(string key, string value)
        => Gateway.PutAsync(Endpoint, key, value, null, TestContext.Current.CancellationToken);

    // Get-хелпер интеграций: абсолютный ключ → Kv?.
    public Task<Result<Kv?>> GetAsync(string key)
        => Gateway.GetAsync(Endpoint, key, TestContext.Current.CancellationToken);

    // Готовность контура: статус client-грани node1 (кворум всех узлов).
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
                // контур ещё поднимается — ждём следующей попытки
            }

            await Task.Delay(1000, ct);
        }

        throw new InvalidOperationException(
            $"etcd at {Endpoint} did not come up within 30 probes");
    }
}

// Одно окружение на EtcdNode-интеграции сборки: контур (3 узла с живыми
// агентами) поднимается один, dispose фикстуры — полная зачистка серии.
// Parallelization ВЫКЛЮЧЕНА: статус-ключ и том лидера — общие для кейсов.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EtcdNodeCollection : ICollectionFixture<EtcdNodeEnvironment>
{
    public const string Name = "etcdnode-env";
}
