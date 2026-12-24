using System.IO.Compression;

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

    [Fact]
    public async Task TlsSettings_GeneratesBootstrapCaAndClientCert_InRunMemory()
    {
        var store = new StartupParametersStore();
        var orchestrator = new StartupOrchestrator(store, new StartupRunState(), _ => NewDocker());

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Bootstrap.Should().NotBeNull();
        store.Bootstrap!.BootstrapCaCertPem.Should().Contain("BEGIN CERTIFICATE");
        store.Bootstrap.BootstrapCaKeyPem.Should().Contain("PRIVATE KEY");
        store.Bootstrap.BootstrapClientCertPem.Should().Contain("BEGIN CERTIFICATE");
        store.Bootstrap.BootstrapClientKeyPem.Should().Contain("PRIVATE KEY");

        using var archive = new ZipArchive(
            new MemoryStream(StartupZipCodec.Export(Valid(), store.Tls)), ZipArchiveMode.Read);
        archive.Entries.Select(e => e.FullName)
            .Should().NotContain(n => n.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EachStart_GeneratesFreshBootstrapTls()
    {
        var store = new StartupParametersStore();
        var first = new StartupOrchestrator(store, new StartupRunState(), _ => NewDocker());
        first.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(first);
        var firstBootstrap = store.Bootstrap!;

        var second = new StartupOrchestrator(store, new StartupRunState(), _ => NewDocker());
        second.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(second);

        store.Bootstrap.Should().NotBeNull();
        store.Bootstrap!.BootstrapCaCertPem.Should().NotBe(firstBootstrap.BootstrapCaCertPem);
        store.Bootstrap.BootstrapClientCertPem.Should().NotBe(firstBootstrap.BootstrapClientCertPem);
    }

    [Fact]
    public async Task TlsSettings_EmptyEtcdPassword_DoesNotGenerateBootstrap()
    {
        var store = new StartupParametersStore();
        var docker = NewDocker();
        var orchestrator = new StartupOrchestrator(store, new StartupRunState(), _ => docker);
        var parameters = Valid();
        parameters.EtcdPassword = string.Empty;

        orchestrator.TryStart(parameters).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Tls.Should().BeNull();
        store.Bootstrap.Should().BeNull();
        docker.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task NewRun_ClearsPreviousBootstrap_AndAlreadyRunningDoesNotGenerate()
    {
        var store = new StartupParametersStore();
        store.SetBootstrap(TlsGenerator.GenerateBootstrap());
        var docker = NewDocker();
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[$"etcd-node-{k}"] =
                new FakeStartupDocker.ContainerRecord($"etcd-node-{k}", "running", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName] = new FakeStartupDocker.ContainerRecord(
            FakeStartupDocker.AdminPanelName, "running", ["dc-net"], HealthStatus: "healthy");
        var orchestrator = new StartupOrchestrator(store, new StartupRunState(), _ => docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Bootstrap.Should().BeNull(
            "новый прогон очищает материал предыдущего; already-running tls-settings не исполняет");
    }

    [Fact]
    public async Task TlsSettings_ImportMode_StillGeneratesFreshBootstrap()
    {
        var store = new StartupParametersStore();
        var imported = TlsGenerator.Generate();
        store.SetTls(imported);
        var parameters = Valid();
        parameters.TlsMode = StartupTlsMode.Import;
        var orchestrator = new StartupOrchestrator(store, new StartupRunState(), _ => NewDocker());

        orchestrator.TryStart(parameters).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Bootstrap.Should().NotBeNull("временный CA генерируется заново и при импортированном пакете");
        store.Bootstrap!.BootstrapCaCertPem.Should().Contain("BEGIN CERTIFICATE");
        store.Bootstrap.BootstrapCaKeyPem.Should().Contain("PRIVATE KEY");
        store.Bootstrap.BootstrapClientCertPem.Should().Contain("BEGIN CERTIFICATE");
        store.Bootstrap.BootstrapClientKeyPem.Should().Contain("PRIVATE KEY");
        store.Tls!.CaPem.Should().Be(imported.CaPem, "импортированный install-пакет не заменяется");
        using var archive = new ZipArchive(
            new MemoryStream(StartupZipCodec.Export(parameters, store.Tls)), ZipArchiveMode.Read);
        archive.Entries.Select(e => e.FullName)
            .Should().NotContain(n => n.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
    }
}
