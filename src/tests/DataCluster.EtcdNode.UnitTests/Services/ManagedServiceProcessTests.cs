using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.Services;

// Лидерский процесс e-services (arch/etcdnode/processes/e-services.md §4–§7):
// 404 inspect = ABSENT, иной inspect-отказ = FAILED без мутаций, дрифт replace.
public class ManagedServiceProcessTests
{
    private const string Network = "service-net";
    private const string ImageId = "sha256:image-id";
    private const ushort InstallationId = 0x00a3;
    private const string RuntimeName = "app-00a3";

    private static ServiceDeclaration Declaration(
        string name = "app",
        IReadOnlyDictionary<string, string>? env = null,
        IReadOnlyList<ServicePort>? ports = null,
        bool apiClient = false)
        => new(name, "probe:dev", 1,
            ports ?? [new ServicePort(8080, 18080)],
            env ?? new Dictionary<string, string> { ["FLAG"] = "on" },
            apiClient);

    [Fact]
    public async Task Inspect404_IsAbsent_CreatesAndStarts_CanonicalSpec()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle().Which.Should().Be(RuntimeName);
        docker.Removed.Should().BeEmpty();
        var (name, spec) = docker.Created.Single();
        name.Should().Be(RuntimeName);
        spec.Image.Should().Be("probe:dev");
        spec.Ports.Should().ContainSingle().Which.Should().Be(new PortMap(8080, 18080));
        spec.Hostname.Should().Be(RuntimeName);
        spec.Network.Should().Be(Network);
        spec.NetworkAliases.Should().Equal(RuntimeName);
        spec.Env.Should().NotBeNull();
        spec.Env!["FLAG"].Should().Be("on");
        spec.RestartPolicy.Should().Be("unless-stopped");
        spec.VolumeName.Should().BeNull();
        spec.VolumeDest.Should().BeNull();
        spec.SnapshotsVolumeName.Should().BeNull();
        spec.SnapshotsVolumeDest.Should().BeNull();
        spec.Binds.Should().BeNull();
    }

    [Fact]
    public async Task StoppedService_StartsOnly()
    {
        var docker = new FakeServiceDocker();
        docker.Containers[RuntimeName] = Running(actualEnv: ["FLAG=on"]) with { Running = false };
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Started.Should().ContainSingle().Which.Should().Be(RuntimeName);
        docker.Created.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task RunningService_DoesNothing()
    {
        var docker = new FakeServiceDocker();
        docker.Containers[RuntimeName] = Running(actualEnv: ["FLAG=on"]);
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task RunningServiceWithDifferentImageId_ReplacesForce()
    {
        var docker = new FakeServiceDocker();
        docker.Containers[RuntimeName] = Running("sha256:other", ["FLAG=on"]);
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle().Which.Name.Should().Be(RuntimeName);
        docker.Removed.Single().Force.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task RunningServiceWithDifferentEnv_Replaces()
    {
        var docker = new FakeServiceDocker();
        docker.Containers[RuntimeName] = Running(actualEnv: ["FLAG=off"]);
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task RunningServiceWithDifferentPorts_Replaces()
    {
        var docker = new FakeServiceDocker();
        docker.Containers[RuntimeName] = Running(
            actualEnv: ["FLAG=on"],
            ports: [new PortMap(8080, 18081)]);
        var process = NewProcess(docker, Declaration());

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task FirstServiceFailure_DoesNotBlockSecondService()
    {
        var docker = new FakeServiceDocker();
        docker.Containers["first-00a3"] = Running(actualEnv: ["FLAG=on"]) with { Running = false };
        docker.FailStartNames.Add("first-00a3");
        var process = NewProcess(docker, Declaration("first"), Declaration("second"));

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse("first service start failed");
        docker.Started.Should().Contain("second-00a3");
    }

    [Fact]
    public async Task InspectUnreachable_FailsServiceAndTick()
    {
        var docker = new FakeServiceDocker
        {
            InspectError = new DockerHttpException("GET", "/inspect", 503, "unreachable"),
        };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = new ManagedServiceProcess(
            docker,
            () => new ServiceCatalog([Declaration()], []),
            () => Network,
            () => "Plain",
            new FakeEtcdGateway(new Dictionary<string, string>()), ["http://localhost:2379"],
            logger,
            () => InstallationId);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("service=app")
            && e.Message.Contains("operation=container-inspect")
            && e.Message.Contains("unreachable"));
    }

    [Fact]
    public async Task SwarmMode_DoesNothing()
    {
        var docker = new FakeServiceDocker();
        var process = NewProcess(docker, [Declaration()], mode: "Swarm");

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyNetwork_FailsWithoutOperations()
    {
        var docker = new FakeServiceDocker();
        var process = NewProcess(docker, [Declaration()], network: "");

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ImageInspectFailed_FailsServiceAndTick()
    {
        var docker = new FakeServiceDocker
        {
            InspectError = FakeServiceDocker.NotFound(),
            ImageInspectError = new ApplicationException("image inspect failed"),
        };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = new ManagedServiceProcess(
            docker,
            () => new ServiceCatalog([Declaration()], []),
            () => Network,
            () => "Plain",
            new FakeEtcdGateway(new Dictionary<string, string>()), ["http://localhost:2379"],
            logger,
            () => InstallationId);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("service=app")
            && e.Message.Contains("operation=image-inspect")
            && e.Message.Contains("image inspect failed"));
    }

    [Fact]
    public async Task ImageIdMissing_FailsServiceAndTick()
    {
        var docker = new FakeServiceDocker
        {
            InspectError = FakeServiceDocker.NotFound(),
            ImageExists = false,
        };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = new ManagedServiceProcess(
            docker,
            () => new ServiceCatalog([Declaration()], []),
            () => Network,
            () => "Plain",
            new FakeEtcdGateway(new Dictionary<string, string>()), ["http://localhost:2379"],
            logger,
            () => InstallationId);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task AbsentApiClientService_InjectsClientCertKeyAndCaEnv()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var (gateway, cert, key, ca) = ValidApiTls();
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        var spec = docker.Created.Single().Spec;
        spec.Env.Should().NotBeNull();
        spec.Env!["FLAG"].Should().Be("on");
        spec.Env!["APP_API__TLS__CLIENT_CERT"].Should().Be(cert);
        spec.Env!["APP_API__TLS__CLIENT_KEY"].Should().Be(key);
        spec.Env!["APP_API__TLS__CLIENT_CA_PEM"].Should().Be(ca);
        spec.RestartPolicy.Should().Be("unless-stopped");
        docker.Started.Should().Equal(RuntimeName);
        gateway.GetCalls.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task MissingInstallationId_FailsClosed_WithoutDockerMutations()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(docker, [Declaration()], installationId: null, logger: logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        docker.Requests.Should().BeEmpty();
        docker.Created.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("installationId"));
    }

    [Fact]
    public async Task AdminPanel_WaitsForEndpointsDeclaration_BeforeCreatingContainer()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var withoutEndpoints = Declaration("adminpanel");
        var process = NewProcess(docker, [withoutEndpoints], logger: logger);

        var waiting = await process.TickAsync(CancellationToken.None);

        waiting.IsSuccess.Should().BeTrue();
        docker.Requests.Should().BeEmpty("до записи эндпоинтов контейнер не создаётся");
        logger.Entries.Should().Contain(e => e.Message.Contains("WAITING_CONFIG"));

        var withEndpoints = Declaration("adminpanel", env: new Dictionary<string, string>
        {
            ["ADMINPANEL_API__ENDPOINTS__0"] = "https://etcd-node-00a3-0000000000000001:8080",
        });
        var readyProcess = NewProcess(docker, [withEndpoints], logger: logger);
        var ready = await readyProcess.TickAsync(CancellationToken.None);

        ready.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle().Which.Name.Should().Be("adminpanel-00a3");
        docker.Started.Should().Equal("adminpanel-00a3");
    }

    [Fact]
    public async Task RuntimeName_UsedInAllDockerCallsAndSpec_WhileLogicalNameStaysInEtcdAndEnv()
    {
        var docker = new FakeServiceDocker();
        docker.Containers["svc-create-00a3"] = Running("sha256:other", ["FLAG=on"]);
        var (gateway, cert, key, ca) = ValidApiTls("svc-create");
        var process = NewProcess(docker, [Declaration("svc-create", apiClient: true)], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle().Which.Name.Should().Be("svc-create-00a3");
        docker.Started.Should().Equal("svc-create-00a3");
        var (name, spec) = docker.Created.Should().ContainSingle().Subject;
        name.Should().Be("svc-create-00a3");
        spec.Hostname.Should().Be("svc-create-00a3");
        spec.NetworkAliases.Should().Equal("svc-create-00a3");
        // Логическое имя остаётся в etcd-ключах и env-префиксах.
        gateway.Store.Should().ContainKey("/workers/api_tls/clients/svc-create");
        spec.Env!["SVC_CREATE_API__TLS__CLIENT_CERT"].Should().Be(cert);
        spec.Env!["SVC_CREATE_API__TLS__CLIENT_KEY"].Should().Be(key);
        spec.Env!["SVC_CREATE_API__TLS__CLIENT_CA_PEM"].Should().Be(ca);
    }

    [Fact]
    public async Task RunningApiClientService_MissingInjectedEnv_ReplacesAndInjects()
    {
        var docker = new FakeServiceDocker();
        docker.Containers[RuntimeName] = Running(actualEnv: ["FLAG=on"]);
        var (gateway, cert, key, ca) = ValidApiTls();
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle().Which.Force.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
        var env = docker.Created.Single().Spec.Env!;
        env["APP_API__TLS__CLIENT_CERT"].Should().Be(cert);
        env["APP_API__TLS__CLIENT_KEY"].Should().Be(key);
        env["APP_API__TLS__CLIENT_CA_PEM"].Should().Be(ca);
    }

    [Fact]
    public async Task RunningApiClientService_MatchingInjectedEnv_DoesNotReplace()
    {
        var docker = new FakeServiceDocker();
        var (gateway, cert, key, ca) = ValidApiTls();
        docker.Containers[RuntimeName] = Running(actualEnv:
        [
            "FLAG=on",
            "APP_API__TLS__CLIENT_CERT=" + cert,
            "APP_API__TLS__CLIENT_KEY=" + key,
            "APP_API__TLS__CLIENT_CA_PEM=" + ca,
        ]);
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().BeEmpty();
        docker.Removed.Should().BeEmpty();
        docker.Started.Should().BeEmpty();
    }

    [Fact]
    public async Task AbsentApiClientService_MissingClientCert_CreatesWithoutCertAndLogs()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway, logger: logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        var env = docker.Created.Single().Spec.Env!;
        env["FLAG"].Should().Be("on");
        env.Keys.Should().NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("service=app")
            && e.Message.Contains("operation=client-cert-read")
            && e.Message.Contains("is missing"));
    }

    [Fact]
    public async Task AbsentApiClientService_BrokenClientCert_CreatesWithoutCertAndLogs()
    {
        // Битый JSON клиентского ключа.
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/workers/api_tls/clients/app"] = "{broken",
        });
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway, logger: logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        var env = docker.Created.Single().Spec.Env!;
        env["FLAG"].Should().Be("on");
        env.Keys.Should().NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("operation=client-cert-read")
            && e.Message.Contains("JSON is broken"));

        // Валидный JSON с битой PEM-парой: значения не попадают в лог.
        var docker2 = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var gateway2 = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/workers/api_tls/clients/app"] = ApiTlsJson.SerializeClient(
                new ApiTlsClientMaterial("SECRET-CERT", "SECRET-KEY", 1, "it")),
        });
        var logger2 = new CapturingLogger<ManagedServiceProcess>();
        var process2 = NewProcess(docker2, [Declaration(apiClient: true)], etcd: gateway2, logger: logger2);

        var result2 = await process2.TickAsync(CancellationToken.None);

        result2.IsSuccess.Should().BeTrue();
        docker2.Created.Should().ContainSingle();
        docker2.Created.Single().Spec.Env!.Keys.Should()
            .NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));
        logger2.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("operation=client-cert-read")
            && e.Message.Contains("PEM is invalid"));
        logger2.Entries.Should().NotContain(e =>
            e.Message.Contains("SECRET-CERT") || e.Message.Contains("SECRET-KEY"));
    }

    [Fact]
    public async Task AbsentApiClientService_MissingClientCa_CreatesWithoutCertAndLogs()
    {
        // client_ca_pem отсутствует в серверном ключе.
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var ca = TestPki.GenerateCa("services");
        var (serverCert, serverKey) = TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, "etcdnode");
        var (clientCert, clientKey) = TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, "app");
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
                new ApiTlsServerMaterial(serverCert, serverKey, null, null, 1, "it")),
            ["/workers/api_tls/clients/app"] = ApiTlsJson.SerializeClient(
                new ApiTlsClientMaterial(clientCert, clientKey, 1, "etcdnode")),
        });
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway, logger: logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Created.Single().Spec.Env!.Keys.Should()
            .NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("operation=client-ca-read")
            && e.Message.Contains("client_ca_pem is missing"));

        // client_ca_pem — битый PEM.
        var docker2 = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var gateway2 = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
                new ApiTlsServerMaterial(serverCert, serverKey, "BROKEN-CA", null, 1, "it")),
            ["/workers/api_tls/clients/app"] = ApiTlsJson.SerializeClient(
                new ApiTlsClientMaterial(clientCert, clientKey, 1, "etcdnode")),
        });
        var logger2 = new CapturingLogger<ManagedServiceProcess>();
        var process2 = NewProcess(docker2, [Declaration(apiClient: true)], etcd: gateway2, logger: logger2);

        var result2 = await process2.TickAsync(CancellationToken.None);

        result2.IsSuccess.Should().BeTrue();
        docker2.Created.Should().ContainSingle();
        docker2.Created.Single().Spec.Env!.Keys.Should()
            .NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));
        logger2.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("operation=client-ca-read")
            && e.Message.Contains("client_ca_pem is invalid"));
    }

    [Fact]
    public async Task AbsentApiClientService_EtcdReadError_CreatesWithoutCertAndLogs()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            GetError = new EtcdUnreachableException("etcd down"),
        };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway, logger: logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
        docker.Created.Single().Spec.Env!.Keys.Should()
            .NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("operation=client-cert-read")
            && e.Message.Contains("etcd down"));
    }

    [Fact]
    public async Task NextTick_ClientCertAppears_ReplacesContainerToInject()
    {
        // InspectError не задаётся: отсутствие контейнера в Containers даёт 404,
        // а после create/start следующий тик инспектирует уже созданный контейнер.
        var docker = new FakeServiceDocker();
        var (gateway, _, _, _) = ValidApiTls();
        gateway.Store.Remove("/workers/api_tls/clients/app");
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway);

        var first = await process.TickAsync(CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Created.Single().Spec.Env!.Keys.Should()
            .NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));

        // Материал появился: на следующем тике контейнер пересоздаётся с инжектом.
        var restored = ValidApiTls();
        gateway.Store["/workers/api_tls/clients/app"] = restored.Gateway.Store["/workers/api_tls/clients/app"];
        gateway.Store[EtcdDomainKeys.CertKey] = restored.Gateway.Store[EtcdDomainKeys.CertKey];

        var second = await process.TickAsync(CancellationToken.None);
        second.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle().Which.Force.Should().BeTrue();
        docker.Created.Should().HaveCount(2);
        docker.Started.Should().HaveCount(2);
        var env = docker.Created.Last().Spec.Env!;
        env["APP_API__TLS__CLIENT_CERT"].Should().Be(restored.CertPem);
        env["APP_API__TLS__CLIENT_KEY"].Should().Be(restored.KeyPem);
        env["APP_API__TLS__CLIENT_CA_PEM"].Should().Be(restored.CaPem);

        var third = await process.TickAsync(CancellationToken.None);
        third.IsSuccess.Should().BeTrue();
        docker.Created.Should().HaveCount(2);
        docker.Removed.Should().ContainSingle();
        docker.Started.Should().HaveCount(2);
    }

    [Fact]
    public async Task AdminPanelService_InjectsSettingsAndTlsEnv()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var (gateway, cert, key, ca) = ValidApiTls("adminpanel");
        gateway.Store[SettingsKeys.AdminPanelPasswordHash] = "$sha256$abc";
        gateway.Store[SettingsKeys.AdminPanelTlsCert] = "PANEL-CERT";
        gateway.Store[SettingsKeys.AdminPanelTlsKey] = "PANEL-KEY";
        var declaration = new ServiceDeclaration(
            "adminpanel", "probe:dev", 1,
            [new ServicePort(8080, 18080)],
            new Dictionary<string, string>
            {
                ["FLAG"] = "on",
                ["ADMINPANEL_API__ENDPOINTS__0"] = "https://etcd-node-00a3-0000000000000001:8080",
            },
            ApiClient: true);
        var process = NewProcess(docker, [declaration], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var env = docker.Created.Single().Spec.Env!;
        env["ADMINPANEL_API__TLS__CLIENT_CERT"].Should().Be(cert);
        env["ADMINPANEL_API__TLS__CLIENT_KEY"].Should().Be(key);
        env["ADMINPANEL_API__TLS__CLIENT_CA_PEM"].Should().Be(ca);
        env["ADMINPANEL_AUTH__PASSWORD_HASH"].Should().Be("$sha256$abc");
        env["ADMINPANEL_TLS__CERT"].Should().Be("PANEL-CERT");
        env["ADMINPANEL_TLS__KEY"].Should().Be("PANEL-KEY");
        ServiceClientEnv.ClientCert("adminpanel").Should().Be("ADMINPANEL_API__TLS__CLIENT_CERT");
        ServiceClientEnv.ClientKey("adminpanel").Should().Be("ADMINPANEL_API__TLS__CLIENT_KEY");
        ServiceClientEnv.ClientCa("adminpanel").Should().Be("ADMINPANEL_API__TLS__CLIENT_CA_PEM");
    }

    [Fact]
    public async Task NonApiClientService_DoesNotReadCertKeys_AndHasNoInjectedEnv()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var (gateway, _, _, _) = ValidApiTls();
        var process = NewProcess(docker, [Declaration(apiClient: false)], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        var env = docker.Created.Single().Spec.Env!;
        env.Should().ContainSingle();
        env["FLAG"].Should().Be("on");
        gateway.GetCalls.Should().Be(0);
    }

    [Fact]
    public async Task Logs_DoNotLeakSecretValues()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var (gateway, cert, key, ca) = ValidApiTls();
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway, logger: logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        logger.Entries.Should().NotContain(e =>
            e.Message.Contains("BEGIN CERTIFICATE")
            || e.Message.Contains("BEGIN PRIVATE KEY")
            || e.Message.Contains(cert)
            || e.Message.Contains(key)
            || e.Message.Contains(ca));

        // Битый PEM-ключ с «секретными» значениями: warning есть, значений нет.
        var docker2 = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var gateway2 = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/workers/api_tls/clients/app"] = "{\"cert_pem\":\"SECRET-CERT\",\"key_pem\":\"SECRET-KEY\"}",
        });
        var logger2 = new CapturingLogger<ManagedServiceProcess>();
        var process2 = NewProcess(docker2, [Declaration(apiClient: true)], etcd: gateway2, logger: logger2);

        var result2 = await process2.TickAsync(CancellationToken.None);

        result2.IsSuccess.Should().BeTrue();
        logger2.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
        logger2.Entries.Should().NotContain(e =>
            e.Message.Contains("SECRET-CERT") || e.Message.Contains("SECRET-KEY"));
    }

    [Fact]
    public async Task AdminPanelService_ApiClientFalse_InjectsSettingsWithoutTlsEnv()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.AdminPanelPasswordHash] = "$sha256$abc",
            [SettingsKeys.AdminPanelTlsCert] = "PANEL-CERT",
            [SettingsKeys.AdminPanelTlsKey] = "PANEL-KEY",
        });
        var declaration = new ServiceDeclaration(
            "adminpanel", "probe:dev", 1,
            [new ServicePort(8080, 18080)],
            new Dictionary<string, string>
            {
                ["FLAG"] = "on",
                ["ADMINPANEL_API__ENDPOINTS__0"] = "https://etcd-node-00a3-0000000000000001:8080",
            },
            ApiClient: false);
        var process = NewProcess(docker, [declaration], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var env = docker.Created.Single().Spec.Env!;
        env["ADMINPANEL_AUTH__PASSWORD_HASH"].Should().Be("$sha256$abc");
        env["ADMINPANEL_TLS__CERT"].Should().Be("PANEL-CERT");
        env["ADMINPANEL_TLS__KEY"].Should().Be("PANEL-KEY");
        env.Keys.Should().NotContain(k => k.StartsWith("ADMINPANEL_API__TLS__", StringComparison.Ordinal));
        gateway.GetCalls.Should().Be(3);
    }

    [Fact]
    public async Task AdminPanelService_ApiClientTrue_TlsUnavailable_StillInjectsSettings()
    {
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.AdminPanelPasswordHash] = "$sha256$abc",
            [SettingsKeys.AdminPanelTlsCert] = "PANEL-CERT",
            [SettingsKeys.AdminPanelTlsKey] = "PANEL-KEY",
        });
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var declaration = new ServiceDeclaration(
            "adminpanel", "probe:dev", 1,
            [new ServicePort(8080, 18080)],
            new Dictionary<string, string>
            {
                ["FLAG"] = "on",
                ["ADMINPANEL_API__ENDPOINTS__0"] = "https://etcd-node-00a3-0000000000000001:8080",
            },
            ApiClient: true);
        var process = NewProcess(docker, [declaration], etcd: gateway, logger: logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var env = docker.Created.Single().Spec.Env!;
        env["ADMINPANEL_AUTH__PASSWORD_HASH"].Should().Be("$sha256$abc");
        env["ADMINPANEL_TLS__CERT"].Should().Be("PANEL-CERT");
        env["ADMINPANEL_TLS__KEY"].Should().Be("PANEL-KEY");
        env.Keys.Should().NotContain(k => k.StartsWith("ADMINPANEL_API__TLS__", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("operation=client-cert-read")
            && e.Message.Contains("is missing"));
    }

    [Fact]
    public async Task AbsentApiClientService_ServerKeyMissingOrBroken_CreatesWithoutCertAndLogs()
    {
        // Серверный ключ отсутствует.
        var docker = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var (gateway, _, _, _) = ValidApiTls();
        gateway.Store.Remove(EtcdDomainKeys.CertKey);
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(docker, [Declaration(apiClient: true)], etcd: gateway, logger: logger);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Created.Single().Spec.Env!.Keys.Should()
            .NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("operation=client-ca-read")
            && e.Message.Contains("/workers/api_tls/etcdnode is missing"));

        // Серверный ключ — битый JSON.
        var docker2 = new FakeServiceDocker { InspectError = FakeServiceDocker.NotFound() };
        var (gateway2, _, _, _) = ValidApiTls();
        gateway2.Store[EtcdDomainKeys.CertKey] = "{broken";
        var logger2 = new CapturingLogger<ManagedServiceProcess>();
        var process2 = NewProcess(docker2, [Declaration(apiClient: true)], etcd: gateway2, logger: logger2);

        var result2 = await process2.TickAsync(CancellationToken.None);

        result2.IsSuccess.Should().BeTrue();
        docker2.Created.Should().ContainSingle();
        docker2.Created.Single().Spec.Env!.Keys.Should()
            .NotContain(k => k.StartsWith("APP_API__TLS__", StringComparison.Ordinal));
        logger2.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("operation=client-ca-read")
            && e.Message.Contains("server API TLS JSON is broken"));
        logger2.Entries.Should().NotContain(e =>
            e.Message.Contains("BEGIN CERTIFICATE") || e.Message.Contains("BEGIN PRIVATE KEY"));
    }

    [Fact]
    public async Task AbsentService_DynamicHost_CreatesWithZeroHostPort_AndWritesActualOnce()
    {
        // InspectError не задаётся: 404 на первом тике, затем инспект созданного контейнера.
        var docker = new FakeServiceDocker();
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        var process = NewProcess(
            docker, [Declaration(ports: [new ServicePort(8080, null)])], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Created.Single().Spec.Ports.Should().Equal(new PortMap(8080, 0));
        gateway.Store.Should().ContainKey("/settings/services/app/ports/0/host");
        gateway.Store["/settings/services/app/ports/0/host"].Should().Be("49153");
        gateway.TxnCalls.Should().Be(1);
        docker.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task SecondTick_DynamicHostCaptured_NoDriftNoRecreation()
    {
        var docker = new FakeServiceDocker();
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        var firstProcess = NewProcess(
            docker, [Declaration(ports: [new ServicePort(8080, null)])], etcd: gateway);

        var first = await firstProcess.TickAsync(CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var secondProcess = NewProcess(
            docker, [Declaration(ports: [new ServicePort(8080, 49153)])], etcd: gateway);
        var second = await secondProcess.TickAsync(CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Started.Should().ContainSingle();
        docker.Removed.Should().BeEmpty();
        gateway.Store["/settings/services/app/ports/0/host"].Should().Be("49153");
        gateway.TxnCalls.Should().Be(1);
    }

    [Fact]
    public async Task DynamicHost_ExistingKey_IsNotOverwritten()
    {
        var docker = new FakeServiceDocker();
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/settings/services/app/ports/0/host"] = "7080",
        });
        var process = NewProcess(
            docker, [Declaration(ports: [new ServicePort(8080, null)])], etcd: gateway);

        var result = await process.TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        gateway.TxnCalls.Should().Be(1);
        gateway.Store["/settings/services/app/ports/0/host"].Should().Be("7080");
        docker.Created.Should().ContainSingle();
        docker.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task DynamicHost_EtcdWriteFails_LogsAndRetriesWithoutRecreation()
    {
        var docker = new FakeServiceDocker();
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            TxnError = new EtcdUnreachableException("etcd down"),
        };
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(
            docker, [Declaration(ports: [new ServicePort(8080, null)])], etcd: gateway, logger: logger);

        var first = await process.TickAsync(CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Removed.Should().BeEmpty();
        gateway.Store.Should().NotContainKey("/settings/services/app/ports/0/host");
        gateway.TxnCalls.Should().Be(1);
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("service=app")
            && e.Message.Contains("operation=host-port-write")
            && e.Message.Contains("etcd down"));

        gateway.TxnError = null;
        var second = await process.TickAsync(CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        gateway.Store["/settings/services/app/ports/0/host"].Should().Be("49153");
        docker.Created.Should().ContainSingle();
        docker.Removed.Should().BeEmpty();
        gateway.TxnCalls.Should().Be(2);
    }

    [Fact]
    public async Task DynamicHost_MissingActualPort_LogsThenNextTickReplacesToGetPublishedPort()
    {
        var docker = new FakeServiceDocker { EphemeralHostPort = 0 };
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        var logger = new CapturingLogger<ManagedServiceProcess>();
        var process = NewProcess(
            docker, [Declaration(ports: [new ServicePort(8080, null)])], etcd: gateway, logger: logger);

        var first = await process.TickAsync(CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        docker.Created.Should().ContainSingle();
        docker.Created.Single().Spec.Ports.Should().Equal(new PortMap(8080, 0));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("service=app")
            && e.Message.Contains("operation=host-port-inspect")
            && e.Message.Contains("actual host port is missing"));
        gateway.Store.Should().NotContainKey("/settings/services/app/ports/0/host");
        docker.Removed.Should().BeEmpty();
        gateway.TxnCalls.Should().Be(0);

        docker.EphemeralHostPort = 49154;
        var second = await process.TickAsync(CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        docker.Removed.Should().ContainSingle().Which.Force.Should().BeTrue();
        docker.Created.Should().HaveCount(2);
        docker.Started.Should().HaveCount(2);
        docker.Containers[RuntimeName].Ports.Should().Equal(new PortMap(8080, 49154));
        gateway.Store["/settings/services/app/ports/0/host"].Should().Be("49154");
        gateway.TxnCalls.Should().Be(1);

        var captured = NewProcess(
            docker, [Declaration(ports: [new ServicePort(8080, 49154)])], etcd: gateway);
        var third = await captured.TickAsync(CancellationToken.None);

        third.IsSuccess.Should().BeTrue();
        docker.Created.Should().HaveCount(2);
        docker.Started.Should().HaveCount(2);
        docker.Removed.Should().ContainSingle();
        gateway.Store["/settings/services/app/ports/0/host"].Should().Be("49154");
        gateway.TxnCalls.Should().Be(1);
    }

    private static (FakeEtcdGateway Gateway, string CertPem, string KeyPem, string CaPem)
        ValidApiTls(string serviceName = "app")
    {
        var ca = TestPki.GenerateCa("services");
        var (serverCert, serverKey) = TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, "etcdnode");
        var (clientCert, clientKey) = TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, serviceName);
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
                new ApiTlsServerMaterial(serverCert, serverKey, ca.CaPem, ca.CaKeyPem, 1, "it")),
            [$"/workers/api_tls/clients/{serviceName}"] = ApiTlsJson.SerializeClient(
                new ApiTlsClientMaterial(clientCert, clientKey, 1, "etcdnode")),
        });
        return (gateway, clientCert, clientKey, ca.CaPem);
    }

    private static ManagedServiceProcess NewProcess(
        FakeServiceDocker docker,
        params ServiceDeclaration[] services)
        => NewProcess(docker, (IReadOnlyList<ServiceDeclaration>)services);

    private static ManagedServiceProcess NewProcess(
        FakeServiceDocker docker,
        IReadOnlyList<ServiceDeclaration> services,
        string mode = "Plain",
        string network = Network,
        FakeEtcdGateway? etcd = null,
        ILogger<ManagedServiceProcess>? logger = null,
        ushort? installationId = InstallationId)
        => new(
            docker,
            () => new ServiceCatalog(services, []),
            () => network,
            () => mode,
            etcd ?? new FakeEtcdGateway(new Dictionary<string, string>()),
            ["http://localhost:2379"],
            logger ?? NullLogger<ManagedServiceProcess>.Instance,
            () => installationId);

    private static DockerContainerInspect Running(
        string imageId = ImageId,
        string[]? actualEnv = null,
        PortMap[]? ports = null)
        => new(
            "container-id", RuntimeName, [RuntimeName], actualEnv ?? [],
            ports ?? [new PortMap(8080, 18080)],
            Running: true, ImageId: imageId);

    private sealed class FakeServiceDocker : IManagedServiceDocker
    {
        public Dictionary<string, DockerContainerInspect> Containers { get; } = [];
        public List<(string Name, ContainerSpec Spec)> Created { get; } = [];
        public List<string> Started { get; } = [];
        public List<(string Name, bool Force)> Removed { get; } = [];
        public HashSet<string> FailStartNames { get; } = [];
        public Exception? InspectError { get; set; }
        public Exception? ImageInspectError { get; set; }
        public bool ImageExists { get; set; } = true;
        public int EphemeralHostPort { get; set; } = 49153;
        public List<string> Requests { get; } = [];

        public static DockerHttpException NotFound()
            => new("GET", "/containers/app/json", 404, "No such container");

        public Task<Result> PingAsync(CancellationToken ct)
        {
            Requests.Add("ping");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<DockerServerVersion>> GetVersionAsync(CancellationToken ct)
        {
            Requests.Add("version");
            return Task.FromResult(Result<DockerServerVersion>.Success(new DockerServerVersion("v1", "amd64")));
        }

        public Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
            string namePrefix, bool all, CancellationToken ct)
        {
            Requests.Add("list-containers");
            IReadOnlyList<DockerContainer> containers = Containers.Select(p =>
                new DockerContainer(p.Value.Id, [$"/{p.Key}"],
                    p.Value.Running == true ? "running" : "exited", "probe:dev")).ToArray();
            return Task.FromResult(Result<IReadOnlyList<DockerContainer>>.Success(containers));
        }

        public Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct)
        {
            Requests.Add("inspect");
            if (InspectError is { } error)
                return Task.FromResult(Result<DockerContainerInspect>.Failed(error));
            if (Containers.TryGetValue(id, out var inspect))
                return Task.FromResult(Result<DockerContainerInspect>.Success(inspect));
            return Task.FromResult(Result<DockerContainerInspect>.Failed(NotFound()));
        }

        public Task<Result<string>> GetContainerLogsAsync(string idOrName, int tail, CancellationToken ct)
        {
            Requests.Add("logs");
            return Task.FromResult(Result<string>.Success(""));
        }

        public Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct)
        {
            Requests.Add("create");
            Created.Add((name, spec));
            Containers[name] = new DockerContainerInspect(
                $"id-{name}", spec.Hostname, spec.NetworkAliases?.ToArray() ?? [], [.. env(spec.Env)],
                [.. spec.Ports.Select(p => p.HostPort > 0 ? p : new PortMap(p.ContainerPort, EphemeralHostPort, p.HostIp))],
                Running: false, ImageId: "sha256:image-id");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> StartContainerAsync(string idOrName, CancellationToken ct)
        {
            Requests.Add("start");
            if (FailStartNames.Contains(idOrName))
                return Task.FromResult(Result.Failed(new ApplicationException("start failed")));
            Started.Add(idOrName);
            if (Containers.TryGetValue(idOrName, out var inspect))
                Containers[idOrName] = inspect with { Running = true };
            return Task.FromResult(Result.Success());
        }

        public Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct)
        {
            Requests.Add("stop");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> KillContainerAsync(string idOrName, CancellationToken ct)
        {
            Requests.Add("kill");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct)
        {
            Requests.Add("remove");
            Removed.Add((idOrName, force));
            Containers.Remove(idOrName);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<string>> ExecAsync(
            string containerId, IReadOnlyList<string> cmd, CancellationToken ct)
        {
            Requests.Add("exec");
            return Task.FromResult(Result<string>.Success(""));
        }

        public Task<Result> EnsureNetworkAsync(string name, CancellationToken ct)
        {
            Requests.Add("ensure-network");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> DeleteNetworkAsync(string name, CancellationToken ct)
        {
            Requests.Add("delete-network");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> NetworkConnectAsync(string network, string container, CancellationToken ct)
        {
            Requests.Add("network-connect");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RemoveVolumeAsync(string name, CancellationToken ct)
        {
            Requests.Add("remove-volume");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<bool>> VolumeExistsAsync(string name, CancellationToken ct)
        {
            Requests.Add("volume-exists");
            return Task.FromResult(Result<bool>.Success(false));
        }

        public Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct)
        {
            Requests.Add("image-exists");
            return Task.FromResult(Result<bool>.Success(ImageExists));
        }

        public Task<Result> EnsureVolumeAsync(string name, CancellationToken ct)
        {
            Requests.Add("ensure-volume");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct)
        {
            Requests.Add("list-volumes");
            return Task.FromResult(Result<IReadOnlyList<string>>.Success([]));
        }

        public Task<Result> EnsureVolumeAsync(string name, string labelKey, string label, CancellationToken ct)
        {
            Requests.Add("ensure-volume-labeled");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> DeleteVolumeAsync(string name, CancellationToken ct)
        {
            Requests.Add("delete-volume");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<DockerSwarmNode>>> ListNodesAsync(CancellationToken ct)
        {
            Requests.Add("list-nodes");
            return Task.FromResult(Result<IReadOnlyList<DockerSwarmNode>>.Success([]));
        }

        public Task<Result> CreateServiceAsync(ServiceSpec spec, CancellationToken ct)
        {
            Requests.Add("create-service");
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RemoveServiceAsync(string name, CancellationToken ct)
        {
            Requests.Add("remove-service");
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<string>>> ListServicesAsync(string namePrefix, CancellationToken ct)
        {
            Requests.Add("list-services");
            return Task.FromResult(Result<IReadOnlyList<string>>.Success([]));
        }

        public Task<Result<IReadOnlyList<DockerService>>> ListServiceRecordsAsync(string namePrefix, CancellationToken ct)
        {
            Requests.Add("list-service-records");
            return Task.FromResult(Result<IReadOnlyList<DockerService>>.Success([]));
        }

        public Task<Result<IReadOnlyList<DockerTask>>> ListTasksAsync(string serviceName, CancellationToken ct)
        {
            Requests.Add("list-tasks");
            return Task.FromResult(Result<IReadOnlyList<DockerTask>>.Success([]));
        }

        public Task<Result<IReadOnlySet<(string Host, int Port)>>> BusyPortsAsync(CancellationToken ct)
        {
            Requests.Add("busy-ports");
            IReadOnlySet<(string Host, int Port)> ports = new HashSet<(string Host, int Port)>();
            return Task.FromResult(Result<IReadOnlySet<(string Host, int Port)>>.Success(ports));
        }

        public Task<Result<NodeLimits?>> InspectContainerResourcesAsync(string name, CancellationToken ct)
        {
            Requests.Add("container-resources");
            return Task.FromResult(Result<NodeLimits?>.Success(null));
        }

        public Task<Result<NodeLimits?>> InspectServiceResourcesAsync(string name, CancellationToken ct)
        {
            Requests.Add("service-resources");
            return Task.FromResult(Result<NodeLimits?>.Success(null));
        }

        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectContainerEnvAsync(string idOrName, CancellationToken ct)
        {
            Requests.Add("container-env");
            return Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));
        }

        public Task<Result<IReadOnlyDictionary<string, string>?>> InspectServiceEnvAsync(string name, CancellationToken ct)
        {
            Requests.Add("service-env");
            return Task.FromResult(Result<IReadOnlyDictionary<string, string>?>.Success(null));
        }

        public Task<Result<IReadOnlyList<string>?>> InspectContainerCmdAsync(string idOrName, CancellationToken ct)
        {
            Requests.Add("container-cmd");
            return Task.FromResult(Result<IReadOnlyList<string>?>.Success(null));
        }

        public Task<Result<IReadOnlyList<string>?>> InspectServiceCmdAsync(string name, CancellationToken ct)
        {
            Requests.Add("service-cmd");
            return Task.FromResult(Result<IReadOnlyList<string>?>.Success(null));
        }

        public Task<Result<DockerNodeEndpoint?>> InspectNodeEndpointAsync(string name, int containerPort, CancellationToken ct)
        {
            Requests.Add("node-endpoint");
            return Task.FromResult(Result<DockerNodeEndpoint?>.Success(null));
        }

        public Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct)
        {
            Requests.Add("image-id");
            if (ImageInspectError is { } error)
                return Task.FromResult(Result<string?>.Failed(error));
            return Task.FromResult(Result<string?>.Success(ImageExists ? "sha256:image-id" : null));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private static string[] env(IReadOnlyDictionary<string, string>? source)
            => source?.Select(p => $"{p.Key}={p.Value}").ToArray() ?? [];
    }
}
