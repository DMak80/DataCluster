using System.IO.Compression;
using DataCluster.StartupPanel.Core.Bootstrap;

// Временный CA и бутстрап-клиентский серт: генерируются каждым стартом,
// только в памяти прогона, в ZIP не входят (arch/startup-panel/04-tls-zip.md §1).
public class BootstrapTlsTests
{
    private static StartupParameters Valid() => new()
    {
        Network = "dc-net", NodeCount = 3, TlsMode = StartupTlsMode.Generate,
        Password = "secret", EtcdPassword = "etcd-secret",
    };

    private static FakeStartupDocker NewDocker() => new()
    {
        Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
    };

    private static async Task WaitFinishedAsync(StartupOrchestrator orchestrator)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (orchestrator.IsRunning)
            await Task.Delay(10, cts.Token);
    }

    private static (StartupOrchestrator Orchestrator, FakeBootstrapPasswordClient Api, StartupRunState State)
        Create(StartupParametersStore store, FakeStartupDocker docker,
            Action? onAccepted = null, TestTimeProvider? clock = null,
            Func<string, string, (TlsPackage Tls, BootstrapTlsPackage Bootstrap)>? tlsAssetsFactory = null,
            bool useProductionTlsAssets = false)
    {
        var state = new StartupRunState();
        var api = new FakeBootstrapPasswordClient();
        api.Handler = (_, _) =>
        {
            onAccepted?.Invoke();
            docker.CompleteSeedBootstrap();
            return Task.FromResult(BootstrapPasswordResult.Success());
        };
        var orchestrator = new StartupOrchestrator(
            store, state, _ => docker, clock, (_, _) => api,
            useProductionTlsAssets ? null : tlsAssetsFactory ?? FakeStartupTlsAssets.Next);
        return (orchestrator, api, state);
    }

    private static StartupStepView Step(StartupRunState state, string id)
        => state.Snapshot().Steps.Single(s => s.Id == id);

    [Fact]
    public async Task TlsSettings_GeneratesBootstrapCaAndClientCert_InRunMemory()
    {
        var store = new StartupParametersStore();
        var docker = NewDocker();
        BootstrapTlsPackage? captured = null;
        var (orchestrator, api, state) = Create(store, docker, () => captured = store.Bootstrap);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Bootstrap.Should().BeNull("временный материал очищается по завершении прогона");
        captured.Should().NotBeNull();
        captured!.BootstrapCaCertPem.Should().Contain("BEGIN CERTIFICATE");
        captured.BootstrapCaKeyPem.Should().Contain("PRIVATE KEY");
        captured.BootstrapClientCertPem.Should().Contain("BEGIN CERTIFICATE");
        captured.BootstrapClientKeyPem.Should().Contain("PRIVATE KEY");
        api.Calls.Should().ContainSingle();
        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);

        using var archive = new ZipArchive(
            new MemoryStream(StartupZipCodec.Export(Valid(), store.Tls)), ZipArchiveMode.Read);
        archive.Entries.Select(e => e.FullName)
            .Should().NotContain(n => n.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EachStart_GeneratesFreshBootstrapTls()
    {
        var pair = FakeStartupTlsAssets.DistinctPair();
        var store1 = new StartupParametersStore();
        BootstrapTlsPackage? captured1 = null;
        var (first, api1, state1) = Create(store1, NewDocker(), () => captured1 = store1.Bootstrap,
            tlsAssetsFactory: pair);
        first.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(first);
        store1.Bootstrap.Should().BeNull();
        captured1.Should().NotBeNull();
        api1.Calls.Should().ContainSingle();
        state1.Snapshot().Run.Should().Be(StartupRunStatus.Completed);

        var store2 = new StartupParametersStore();
        BootstrapTlsPackage? captured2 = null;
        var (second, api2, state2) = Create(store2, NewDocker(), () => captured2 = store2.Bootstrap,
            tlsAssetsFactory: pair);
        second.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(second);
        store2.Bootstrap.Should().BeNull();
        captured2.Should().NotBeNull();
        captured2!.BootstrapCaCertPem.Should().NotBe(captured1!.BootstrapCaCertPem);
        captured2.BootstrapClientCertPem.Should().NotBe(captured1.BootstrapClientCertPem);
        api2.Calls.Should().ContainSingle();
        state2.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
    }

    [Fact]
    public async Task TlsSettings_EmptyEtcdPassword_DoesNotGenerateBootstrap()
    {
        var store = new StartupParametersStore();
        var docker = NewDocker();
        var (orchestrator, api, state) = Create(store, docker);
        var parameters = Valid();
        parameters.EtcdPassword = string.Empty;

        orchestrator.TryStart(parameters).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Tls.Should().BeNull();
        store.Bootstrap.Should().BeNull();
        api.Calls.Should().BeEmpty();
        docker.Created.Should().BeEmpty();
        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
    }

    [Fact]
    public async Task NewRun_ClearsPreviousBootstrap_AndAlreadyRunningDoesNotGenerate()
    {
        var store = new StartupParametersStore();
        store.SetBootstrap(TlsGenerator.GenerateBootstrap());
        var docker = NewDocker();
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[FakeStartupDocker.ManagedName(k)] =
                new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(k), "running", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName()] = new FakeStartupDocker.ContainerRecord(
            FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "healthy");
        var (orchestrator, api, state) = Create(store, docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Bootstrap.Should().BeNull(
            "новый прогон очищает материал предыдущего; already-running tls-settings не исполняет");
        api.Calls.Should().BeEmpty();
        docker.Created.Should().BeEmpty();
        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
    }

    [Fact]
    public async Task TlsSettings_ImportMode_StillGeneratesFreshBootstrap()
    {
        var store = new StartupParametersStore();
        var imported = FakeStartupTlsAssets.ImportedTls();
        store.SetTls(imported);
        var parameters = Valid();
        parameters.TlsMode = StartupTlsMode.Import;
        BootstrapTlsPackage? captured = null;
        var (orchestrator, api, state) = Create(store, NewDocker(), () => captured = store.Bootstrap,
            useProductionTlsAssets: true);

        orchestrator.TryStart(parameters).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        captured.Should().NotBeNull("временный CA генерируется заново и при импортированном пакете");
        captured!.BootstrapCaCertPem.Should().Contain("BEGIN CERTIFICATE");
        captured.BootstrapCaKeyPem.Should().Contain("PRIVATE KEY");
        captured.BootstrapClientCertPem.Should().Contain("BEGIN CERTIFICATE");
        captured.BootstrapClientKeyPem.Should().Contain("PRIVATE KEY");
        store.Bootstrap.Should().BeNull();
        store.Tls!.CaPem.Should().Be(imported.CaPem, "импортированный install-пакет не заменяется");
        store.Tls.InternalClientCertPem.Should().NotBeNullOrEmpty();
        api.Calls.Should().ContainSingle();
        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        using var archive = new ZipArchive(
            new MemoryStream(StartupZipCodec.Export(parameters, store.Tls)), ZipArchiveMode.Read);
        archive.Entries.Select(e => e.FullName)
            .Should().NotContain(n => n.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RunFailureAfterTlsSettings_ClearsBootstrap()
    {
        var store = new StartupParametersStore();
        var docker = NewDocker();
        docker.CreateHook = (_, _) =>
            Task.FromResult(Result.Failed(new ApplicationException("abort seed-create")));
        var (orchestrator, api, state) = Create(store, docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.SeedCreate).State.Should().Be(StartupStepState.Failed);
        store.Bootstrap.Should().BeNull("finally очищает bootstrap при ошибке после tls-settings");
        store.Tls.Should().NotBeNull();
        api.Calls.Should().BeEmpty();
    }
}
