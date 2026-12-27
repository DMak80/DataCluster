using DataCluster.StartupPanel.Core.Bootstrap;

// Шаг tls-settings: пароль обязателен, detail без секрета; runtime-пакет и env
// готовятся на tls-settings, а не на seed-create. Panel-ready ждёт Running +
// docker-health healthy (arch/startup-panel/03 §3).
public class PanelReadyTests
{
    private static StartupParameters Valid(int nodeCount = 3) => new()
    {
        Network = "dc-net", NodeCount = nodeCount, TlsMode = StartupTlsMode.Generate, Password = "secret",
        EtcdPassword = "etcd-secret",
    };

    private static (FakeStartupDocker Docker, StartupOrchestrator Orchestrator, StartupRunState State) Build(
        FakeStartupDocker? docker = null, TestTimeProvider? clock = null)
    {
        docker ??= new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var client = new FakeBootstrapPasswordClient();
        client.Handler ??= (_, _) =>
        {
            docker.CompleteSeedBootstrap();
            return Task.FromResult(BootstrapPasswordResult.Success());
        };
        var state = new StartupRunState();
        var orchestrator = new StartupOrchestrator(
            new StartupParametersStore(), state, _ => docker, clock,
            (_, _) => client, FakeStartupTlsAssets.Next);
        return (docker, orchestrator, state);
    }

    private static StartupStepView Step(StartupRunState state, string id)
        => state.Snapshot().Steps.Single(s => s.Id == id);

    private static async Task WaitFinishedAsync(StartupOrchestrator orchestrator)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (orchestrator.IsRunning)
            await Task.Delay(10, cts.Token);
    }

    [Fact]
    public async Task TlsSettings_EmptyPassword_FailsWithDetailPasswordRequired()
    {
        var parameters = Valid();
        parameters.Password = string.Empty;
        var (_, orchestrator, state) = Build();

        orchestrator.TryStart(parameters).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.TlsSettings).Detail.Should().Contain("пароль обязателен");
        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
    }

    [Fact]
    public async Task TlsSettings_DetailDoesNotContainPassword()
    {
        var parameters = Valid();
        var (_, orchestrator, state) = Build();

        orchestrator.TryStart(parameters).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.TlsSettings).Detail.Should().NotContain("secret");
    }

    [Fact]
    public async Task TlsSettings_EmptyEtcdPassword_FailsWithDetailEtcdPasswordRequired()
    {
        var parameters = Valid();
        parameters.EtcdPassword = string.Empty;
        var store = new StartupParametersStore();
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var state = new StartupRunState();
        var api = new FakeBootstrapPasswordClient();
        var orchestrator = new StartupOrchestrator(
            store, state, _ => docker, bootstrapClientFactory: (_, _) => api,
            tlsAssetsFactory: FakeStartupTlsAssets.Next);

        orchestrator.TryStart(parameters).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.TlsSettings).State.Should().Be(StartupStepState.Failed);
        Step(state, StepIds.TlsSettings).Detail.Should().Be("пароль etcd обязателен");
        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        store.Tls.Should().BeNull();
        docker.Created.Should().BeEmpty();
        api.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task TlsSettings_DetailDoesNotContainEtcdPassword()
    {
        var (_, orchestrator, state) = Build();
        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.TlsSettings).Detail.Should().NotContain("etcd-secret");
    }

    [Fact]
    public async Task AlreadyRunning_EmptyEtcdPassword_IsNotValidated()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[FakeStartupDocker.ManagedName(k)] =
                new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(k), "running", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName()] = new FakeStartupDocker.ContainerRecord(
            FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "healthy");
        var parameters = Valid();
        parameters.Password = string.Empty;
        parameters.EtcdPassword = string.Empty;
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(parameters).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.AlreadyRunning).Detail.Should().Contain("уже запущен");
    }

    [Fact]
    public async Task TlsSettings_FillsRuntimePackageAndSeedEnv()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var store = new StartupParametersStore();
        BootstrapTlsPackage? captured = null;
        docker.CreateHook = (_, _) =>
        {
            captured = store.Bootstrap;
            return Task.FromResult(Result.Failed(new ApplicationException("abort seed-create")));
        };
        var state = new StartupRunState();
        var api = new FakeBootstrapPasswordClient();
        var orchestrator = new StartupOrchestrator(
            store, state, _ => docker, bootstrapClientFactory: (_, _) => api,
            tlsAssetsFactory: FakeStartupTlsAssets.Next);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.TlsSettings).State.Should().Be(StartupStepState.Ok);
        Step(state, StepIds.SeedCreate).State.Should().Be(StartupStepState.Failed);
        store.Tls.Should().NotBeNull();
        store.Tls!.CaKeyPem.Should().NotBeNullOrEmpty();
        store.Tls.PanelCertPem.Should().NotBeNullOrEmpty();
        store.Tls.PanelKeyPem.Should().NotBeNullOrEmpty();
        store.Tls.InternalClientCertPem.Should().NotBeNullOrEmpty();
        store.Tls.InternalClientKeyPem.Should().NotBeNullOrEmpty();
        store.Bootstrap.Should().BeNull("bootstrap очищается в finally и при ошибке");
        captured.Should().NotBeNull();
        captured!.BootstrapCaCertPem.Should().Contain("BEGIN CERTIFICATE");
        captured.BootstrapClientCertPem.Should().Contain("BEGIN CERTIFICATE");
        api.Calls.Should().BeEmpty();
        docker.CreateAttempts.Should().ContainSingle();
        var expected = SeedSpecBuilder.BuildEnv(Valid(), store.Tls!, captured);
        docker.CreateAttempts[0].Spec.Env.Should().NotBeNull().And.Equal(expected);
    }

    [Fact]
    public async Task PanelReady_WaitsForRunningHealthyPanel()
    {
        var (docker, orchestrator, state) = Build();

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.PanelReady).State.Should().Be(StartupStepState.Ok);
        Step(state, StepIds.PanelReady).Detail.Should().Contain("adminpanel Running, health healthy");
        docker.Containers.Should().ContainKey("adminpanel-00a3");
    }

    [Fact]
    public async Task PanelReady_Timeout_FailsRun()
    {
        var clock = new TestTimeProvider();
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.CreateAdminpanelOnSeedStart = false;
        docker.Containers[FakeStartupDocker.AdminPanelName()] = new FakeStartupDocker.ContainerRecord(
            FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "starting");
        docker.PanelWaitListHook = prefix =>
        {
            if (prefix == FakeStartupDocker.AdminPanelName())
                clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(2000);
            return Task.CompletedTask;
        };
        var (_, orchestrator, state) = Build(docker, clock);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            while (orchestrator.IsRunning)
                await Task.Delay(10, timeoutCts.Token);
        }
        catch (TaskCanceledException)
        {
            var snapshot = state.Snapshot();
            throw new ApplicationException(
                $"run={snapshot.Run}, clock={clock.Now:O}, lastError={snapshot.LastError}, containers={string.Join(", ", docker.Containers.Select(c => $"{c.Key}:{c.Value.State}:{c.Value.HealthStatus}"))}, steps=" +
                string.Join(" | ", snapshot.Steps.Select(s => $"{s.Id}:{s.State}:{s.Detail}")));
        }

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.PanelReady).State.Should().Be(StartupStepState.Failed);
        docker.Containers.Should().BeEmpty("штатная ошибка удаляет все объекты прогона");
        docker.Networks.Should().NotContain("dc-net");
    }

    [Fact]
    public async Task PanelReady_RequiresExactName()
    {
        var clock = new TestTimeProvider();
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.CreateAdminpanelOnSeedStart = false;
        docker.Containers["adminpanel-other"] = new FakeStartupDocker.ContainerRecord(
            "adminpanel-other", "running", ["dc-net"], HealthStatus: "healthy");
        docker.PanelWaitListHook = prefix =>
        {
            if (prefix == FakeStartupDocker.AdminPanelName())
                clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(2000);
            return Task.CompletedTask;
        };
        var (_, orchestrator, state) = Build(docker, clock);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.PanelReady).State.Should().Be(StartupStepState.Failed);
        docker.Containers.Should().ContainKey("adminpanel-other");
        docker.RemovedContainers.Should().NotContain("adminpanel-other");
    }

    [Fact]
    public async Task Completed_CapturesInstallationId_AndResetsOnNewRun()
    {
        var (_, orchestrator, state) = Build();

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        state.Identity.Should().NotBeNull();
        state.Identity!.InstallationId.Should().Be("00a3");
        state.Identity.Network.Should().Be("dc-net");
        state.Identity.Docker.Should().NotBeNull();
        state.BeginRun();
        state.Identity.Should().BeNull("новый прогон сбрасывает идентификацию прежнего контура");
    }

    [Fact]
    public async Task Verify_WaitsForTransientAdminpanelRestart()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var panelInspects = 0;
        // panel-ready видит healthy (вызов 1), сразу после него лидер пересоздаёт
        // adminpanel-<i>: первый инспект verify видит health: starting, затем healthy.
        docker.InspectAdminpanelHook = () =>
        {
            var n = Interlocked.Increment(ref panelInspects);
            return Result<DockerContainerInspect>.Success(new DockerContainerInspect(
                FakeStartupDocker.AdminPanelName(), FakeStartupDocker.AdminPanelName(), [], [], [],
                Running: true, Networks: ["dc-net"],
                HealthStatus: n == 2 ? "starting" : "healthy"));
        };
        var (_, orchestrator, state) = Build(docker, new TestTimeProvider());

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.Verify).State.Should().Be(StartupStepState.Ok);
    }
}
