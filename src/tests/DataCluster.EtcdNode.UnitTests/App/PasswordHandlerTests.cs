using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.App;

// POST /api/etcd/password (10-etcd-auth.md §5; 09-api-sections.md §2/§4/§6):
// обработчик НЕ обращается к etcd и 503 не даёт (решение заказчика: у seed на
// момент вызова etcd неработающий и пустой; пароль передают до инициализации
// etcd; канон 10 §5 — операция не зависит от etcd). Реальный Kestrel-сокет +
// TestPki-серты (образец — IntegrationTests/Api/MtlsApiTests: in-memory TLS
// клиентский серт не исполняет). Метрика etcdnode_api_operations_total
// инкрементируется кодом; пароль не логируется и не возвращается.
public class PasswordHandlerTests
{
    // CA контура (серверный серт + клиент CN etcdnode) и временный CA бутстрапа
    // (клиентский серт панели CN seed) — порт TestPki (IntegrationTests).
    private static readonly (string CaPem, string CaKeyPem) ContourCa = GenerateCa("etcdnode-api-unit");
    private static readonly (string CaPem, string CaKeyPem) BootstrapCa = GenerateCa("bootstrap-ca-unit");
    private static readonly (string CertPem, string KeyPem) ServerCert =
        IssueCertificate(ContourCa.CaPem, ContourCa.CaKeyPem, "etcdnode");

    private sealed record Host(
        WebApplication App,
        int Port,
        EtcdCredentialStore Store,
        ConcurrentBag<string> Offered,
        ConcurrentBag<string> LogMessages,
        MeterListener Listener,
        ConcurrentBag<(string Operation, string Code)> Measurements);

    // Хост: ConfigureMtls (слот доверия: bootstrapPhase — временный CA, иначе CA
    // контура) + EtcdNodeApiAuthMiddleware + MapWorkerApi (маршрут password).
    // Делегат сигнала процессу повторяет семантику EtcdAuthProcess.OfferPassword:
    // Set("root", пароль) + запись в Offered (сигнал процесса — забота задачи 6).
    private static Host StartHost(bool bootstrapPhase, EtcdCredentialStore? store = null)
    {
        store ??= new EtcdCredentialStore();
        var offered = new ConcurrentBag<string>();
        var logs = new ConcurrentBag<string>();
        var measurements = new ConcurrentBag<(string Operation, string Code)>();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new CapturingProvider(logs));

        // MeterListener — ДО создания EtcdApiMetrics (counter создаётся в конструкторе).
        var meter = new Meter("etcdnode-api-unit-test");
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == meter.Name)
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            string? operation = null;
            string? code = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "operation") operation = tag.Value?.ToString();
                else if (tag.Key == "code") code = tag.Value?.ToString();
            }

            if (operation is not null)
                measurements.Add((operation, code ?? ""));
        });
        listener.Start();

        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton(store);
        builder.Services.AddSingleton(new EtcdApiMetrics(meter));
        builder.Services.AddSingleton<PasswordHandler>(sp => new PasswordHandler(
            store,
            sp.GetRequiredService<ApiTrustSlot>(),
            password =>
            {
                store.Set("root", password);
                offered.Add(password);
            },
            sp.GetRequiredService<ILogger<PasswordHandler>>()));

        // Прочие обработчики MapWorkerApi — регистрация ОБЯЗАТЕЛЬНА для вывода
        // параметров эндпоинтов: первый запрос инициализирует ВСЕ эндпоинты
        // (DfaMatcher), незарегистрированный сервис — «Failure to infer
        // parameters» → 500 на любой запрос. Тела этих обработчиков тестами
        // не дёргаются (только вывод параметров при маппинге).
        builder.Services.AddSingleton(new EtcdNodeOptionsProvider(new EtcdNodeOptions()));
        builder.Services.AddSingleton(new PutEtcdConfigHandler(
            new FakeEtcdGateway(new Dictionary<string, string>()),
            ["http://localhost:2379"], TimeProvider.System));
        builder.Services.AddSingleton<IContainerShutdown>(new NoopContainerShutdown());
        builder.Services.AddSingleton(sp => new RestartHandler(
            sp.GetRequiredService<IContainerShutdown>(), "test-node",
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<RestartHandler>()));

        var tls = new TlsOptions
        {
            ServerCertPem = ServerCert.CertPem,
            ServerKeyPem = ServerCert.KeyPem,
            ClientCaPem = ContourCa.CaPem,
            BootstrapCaPem = bootstrapPhase ? BootstrapCa.CaPem : null,
            AllowInsecureHttp = false,
        };
        var port = FreePort();
        // ДО Build — ConfigureKestrel этап хоста (управляемый серт — null: PEM из TlsOptions).
        TlsEndpoints.ConfigureMtls(builder, tls, port, managedCert: null);
        var app = builder.Build();
        app.UseMiddleware<EtcdNodeApiAuthMiddleware>();
        app.MapWorkerApi();
        app.Start();
        return new Host(app, port, store, offered, logs, listener, measurements);
    }

    // --- 200: фаза бутстрапа, серт панели CN seed (временный CA) — пароль принят,
    // стор установлен, сигнал процессу отправлен. ---
    [Fact]
    public async Task BootstrapPhase_SeedCert_FirstPassword_200_SignalsProcess()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: true);
        using var _app = host.App;
        using var _listener = host.Listener;
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(BootstrapCa.CaPem, BootstrapCa.CaKeyPem, "seed");
        using var client = Client(host.Port, certPem, keyPem);

        var response = await PostPassword(client, """{"password":"operator-pw-1"}""", ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Offered.Should().Contain("operator-pw-1");
        host.Store.HasValue.Should().BeTrue();
    }

    // --- 200idem: тот же пароль при уже установленном — идемпотентно, без
    // повторного сигнала процессу (10 §5). ---
    [Fact]
    public async Task SamePassword_Again_200_Idempotent_NoSecondSignal()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: false);
        using var _app = host.App;
        using var _listener = host.Listener;
        host.Store.Set("root", "pw-established");
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(ContourCa.CaPem, ContourCa.CaKeyPem, "etcdnode");
        using var client = Client(host.Port, certPem, keyPem);

        var response = await PostPassword(client, """{"password":"pw-established"}""", ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Offered.Should().BeEmpty(); // повтор не сигналит — идемпотентность
    }

    // --- 200: non-бутстрап (managed получает пароль от лидера), CN etcdnode. ---
    [Fact]
    public async Task ContourPhase_EtcdNodeCert_FirstPassword_200()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: false);
        using var _app = host.App;
        using var _listener = host.Listener;
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(ContourCa.CaPem, ContourCa.CaKeyPem, "etcdnode");
        using var client = Client(host.Port, certPem, keyPem);

        var response = await PostPassword(client, """{"password":"leader-pw"}""", ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Offered.Should().Contain("leader-pw");
        host.Store.HasValue.Should().BeTrue();
    }

    // --- 409: другой пароль при уже установленном — без изменения стора
    // (10 §5/§7: сброса пароля без старого пароля нет). ---
    [Fact]
    public async Task DifferentPassword_409_StoreUnchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: false);
        using var _app = host.App;
        using var _listener = host.Listener;
        host.Store.Set("root", "pw-established");
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(ContourCa.CaPem, ContourCa.CaKeyPem, "etcdnode");
        using var client = Client(host.Port, certPem, keyPem);

        var response = await PostPassword(client, """{"password":"pw-other"}""", ct);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        host.Store.HasValue.Should().BeTrue();
        host.Store.TryGet(out _, out var current).Should().BeTrue();
        current.Should().Be("pw-established"); // без изменения
        host.Offered.Should().BeEmpty();
    }

    // --- 400: пустая строка / отсутствующее поле / неразбираемое тело
    // (10 §5). ---
    [Fact]
    public async Task EmptyOrMissingPassword_400()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: true);
        using var _app = host.App;
        using var _listener = host.Listener;
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(BootstrapCa.CaPem, BootstrapCa.CaKeyPem, "seed");
        using var client = Client(host.Port, certPem, keyPem);

        (await PostPassword(client, """{"password":""}""", ct)).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await PostPassword(client, "{}", ct)).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await PostPassword(client, "not-json", ct)).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        host.Offered.Should().BeEmpty(); // 400 — сигнал процессу не отправляется
    }

    // --- 401: закрытый /api/* без клиентского серта (09 §6; отсекает middleware
    // до обработчика). ---
    [Fact]
    public async Task NoClientCert_401()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: true);
        using var _app = host.App;
        using var _listener = host.Listener;
        await WaitReadyAsync(host.Port, ct);
        using var anon = Client(host.Port);

        var response = await PostPassword(anon, """{"password":"x"}""", ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // --- 403 (middleware): фаза бутстрапа, CN etcdnode — временный CA + CN seed
    // принимаются ТОЛЬКО для POST /api/etcd/password (09 §4). ---
    [Fact]
    public async Task BootstrapPhase_EtcdNodeCn_403()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: true);
        using var _app = host.App;
        using var _listener = host.Listener;
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(BootstrapCa.CaPem, BootstrapCa.CaKeyPem, "etcdnode");
        using var client = Client(host.Port, certPem, keyPem);

        var response = await PostPassword(client, """{"password":"x"}""", ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // --- 403 (обработчик): не бутстрап, CN seed — секция /api/etcd/* требует
    // CN etcdnode (09 §2); после бутстрапа временный CA/CN seed не принимается. ---
    [Fact]
    public async Task ContourPhase_SeedCn_403()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: false);
        using var _app = host.App;
        using var _listener = host.Listener;
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(ContourCa.CaPem, ContourCa.CaKeyPem, "seed");
        using var client = Client(host.Port, certPem, keyPem);

        var response = await PostPassword(client, """{"password":"x"}""", ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        host.Store.HasValue.Should().BeFalse(); // стор не тронут
    }

    // --- 10 §5/§8: пароль отсутствует и в теле ответа, и в логах процесса. ---
    [Fact]
    public async Task Password_AbsentFromResponseBodyAndLogs()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: true);
        using var _app = host.App;
        using var _listener = host.Listener;
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(BootstrapCa.CaPem, BootstrapCa.CaKeyPem, "seed");
        using var client = Client(host.Port, certPem, keyPem);

        var response = await PostPassword(client, """{"password":"super-secret-pw"}""", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().NotContain("super-secret-pw");
        host.LogMessages.Should().NotContain(m => m.Contains("super-secret-pw"));
    }

    // --- 10 §8: метрика etcdnode_api_operations_total инкрементируется операцией
    // password с фактическим кодом (200 и 409). ---
    [Fact]
    public async Task Metric_Incremented_WithOperationAndPasswordCodes()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = StartHost(bootstrapPhase: true);
        using var _app = host.App;
        using var _listener = host.Listener;
        await WaitReadyAsync(host.Port, ct);
        var (certPem, keyPem) = IssueCertificate(BootstrapCa.CaPem, BootstrapCa.CaKeyPem, "seed");
        using var client = Client(host.Port, certPem, keyPem);

        (await PostPassword(client, """{"password":"pw-a"}""", ct)).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await PostPassword(client, """{"password":"pw-b"}""", ct)).StatusCode
            .Should().Be(HttpStatusCode.Conflict);

        host.Measurements.Should().Contain(m => m.Operation == "password" && m.Code == "200");
        host.Measurements.Should().Contain(m => m.Operation == "password" && m.Code == "409");
    }

    // --- транспорт и PKI (порт MtlsApiTests/TestPki). ---

    private static async Task<HttpResponseMessage> PostPassword(
        HttpClient client, string json, CancellationToken ct)
        => await client.PostAsync(
            "/api/etcd/password",
            new StringContent(json, Encoding.UTF8, "application/json"), ct);

    private static HttpClient Client(int port, string? certPem = null, string? keyPem = null)
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12,
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
            },
        };
        if (certPem is not null && keyPem is not null)
        {
            // PFX round-trip: эфемерный ключ CreateFromPem не годится для SslStream
            // на macOS (ре-импорт делает ключ экспортируемым).
            var pemCert = X509Certificate2.CreateFromPem(certPem, keyPem);
            handler.SslOptions.ClientCertificates =
            [
                X509CertificateLoader.LoadPkcs12(pemCert.Export(X509ContentType.Pkcs12), null),
            ];
        }

        return new HttpClient(handler) { BaseAddress = new Uri($"https://localhost:{port}") };
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task WaitReadyAsync(int port, CancellationToken ct)
    {
        var readyDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (true)
        {
            try
            {
                using var probe = new TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, port, ct);
                break;
            }
            catch (SocketException) when (DateTimeOffset.UtcNow < readyDeadline)
            {
                await Task.Delay(200, ct);
            }
        }
    }

    private static (string CaPem, string CaKeyPem) GenerateCa(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName} CA", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var ca = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        return (PemCert(ca), PemKey(rsa));
    }

    private static (string CertPem, string KeyPem) IssueCertificate(
        string caPem, string caKeyPem, string commonName)
    {
        using var ca = X509Certificate2.CreateFromPem(caPem, caKeyPem);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(commonName);
        san.AddDnsName("localhost");
        request.CertificateExtensions.Add(san.Build());
        using var cert = request.Create(
            ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(3),
            Guid.NewGuid().ToByteArray());
        var withKey = cert.CopyWithPrivateKey(rsa);
        return (PemCert(withKey), PemKey(rsa));
    }

    private static string PemCert(X509Certificate2 cert)
        => cert.ExportCertificatePem().ReplaceLineEndings("\n").TrimEnd() + "\n";

    private static string PemKey(RSA rsa)
        => rsa.ExportPkcs8PrivateKeyPem().ReplaceLineEndings("\n").TrimEnd() + "\n";

    // Логгер-провайдер: захват rendered-сообщений (ассерт «пароль не в логах»).
    private sealed class CapturingProvider(ConcurrentBag<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(sink);
        public void Dispose() { }

        private sealed class CapturingLogger(ConcurrentBag<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
                => sink.Add(exception is null
                    ? formatter(state, exception)
                    : formatter(state, exception) + " EXCEPTION: " + exception);
        }
    }

    // WAF-заглушка graceful-stop (RestartHandler зарегистрирован для вывода
    // параметров эндпоинтов; тесты password его не вызывают).
    private sealed class NoopContainerShutdown : IContainerShutdown
    {
        public Task<Result> StopContainerFromInsideAsync(CancellationToken ct)
            => Task.FromResult(Result.Success());
    }
}
