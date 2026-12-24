// State machine оркестратора на fake IStartupDocker (arch/startup-panel/03):
// happy path, «уже запущено», зачистка при ошибке, очистка при повторе,
// запрет второго параллельного старта, валидация N.
public class StartupOrchestratorTests
{
    private static StartupParameters Valid(int nodeCount = 3) => new()
    {
        Network = "dc-net", NodeCount = nodeCount, TlsMode = StartupTlsMode.Generate, Password = "secret",
        EtcdPassword = "etcd-secret",
    };

    private static (FakeStartupDocker Docker, StartupOrchestrator Orchestrator, StartupRunState State)
        Build(FakeStartupDocker? docker = null, TestTimeProvider? clock = null)
    {
        docker ??= new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var state = new StartupRunState();
        // Фасад прогона — из docker-подключения параметров: фабрика подменяет
        // создание движка fake-фасадом (arch/startup-panel/01-module.md §3).
        var orchestrator = new StartupOrchestrator(
            new StartupParametersStore(), state, _ => docker, clock);
        return (docker, orchestrator, state);
    }

    private static async Task WaitFinishedAsync(StartupOrchestrator orchestrator)
    {
        // Прогон фоновый: ждём завершения (юниты — без реального docker, шаги мгновенны).
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (orchestrator.IsRunning)
            await Task.Delay(10, cts.Token);
    }

    private static void SeedWithLeftovers(FakeStartupDocker docker)
    {
        docker.Networks.Add("dc-net");
        docker.Containers["etcd-seed"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["dc-net"]);
        docker.Containers["etcd-node-1"] =
            new FakeStartupDocker.ContainerRecord("etcd-node-1", "exited", ["dc-net"]);
        docker.Volumes.Add("etcd-node-1-data");
        docker.Volumes.Add("etcd-node-1-snapshots");
        docker.Volumes.Add("etcd-seed-data");
    }

    private static StartupStepView Step(StartupRunState state, string id)
        => state.Snapshot().Steps.Single(s => s.Id == id);

    [Fact]
    public async Task HappyPath_CompletesWithAllStepsOk()
    {
        var (docker, orchestrator, state) = Build();
        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        state.Snapshot().Steps.Should().HaveCount(12)
            .And.OnlyContain(s => s.State == StartupStepState.Ok);

        // Порядок: сеть и seed созданы, seed удалён, тома seed'а удалены.
        docker.Networks.Should().Contain("dc-net");
        docker.Created.Should().ContainSingle(c => c.Name == "etcd-seed");
        docker.RemovedContainers.Should().Contain("etcd-seed");
        docker.RemovedVolumes.Should().Contain("etcd-seed-data");
        docker.Containers.Should().NotContainKey("etcd-seed");
    }

    [Fact]
    public async Task HappyPath_GeneratesTlsIntoStore()
    {
        var store = new StartupParametersStore();
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var state = new StartupRunState();
        var orchestrator = new StartupOrchestrator(store, state, _ => docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Tls.Should().NotBeNull();
        store.Tls!.ServerCertPem.Should().Contain("BEGIN CERTIFICATE");
        store.Tls.ServerKeyPem.Should().NotBeEmpty();
    }

    [Fact]
    public async Task AlreadyRunning_CompletesWithoutActions()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[$"etcd-node-{k}"] =
                new FakeStartupDocker.ContainerRecord($"etcd-node-{k}", "running", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName, "running", ["dc-net"], HealthStatus: "healthy");
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.AlreadyRunning).Detail.Should().Contain("уже запущен");
        Step(state, StepIds.CleanupRepeat).State.Should().Be(StartupStepState.Pending);
        Step(state, StepIds.Verify).State.Should().Be(StartupStepState.Pending);
        docker.Created.Should().BeEmpty("при работающем контуре панель ничего не создаёт");
    }

    [Fact]
    public async Task AlreadyRunning_NodeCountMismatch_IsNotAlreadyRunning()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.Networks.Add("dc-net");
        docker.Containers["etcd-node-1"] =
            new FakeStartupDocker.ContainerRecord("etcd-node-1", "running", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName, "running", ["dc-net"], HealthStatus: "healthy");
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.AlreadyRunning).State.Should().Be(StartupStepState.Ok);
        Step(state, StepIds.AlreadyRunning).Detail.Should().Be("не запущен");
        Step(state, StepIds.CleanupRepeat).State.Should().Be(StartupStepState.Ok);
    }

    [Fact]
    public async Task AlreadyRunning_SeedPresent_IsNotAlreadyRunning()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[$"etcd-node-{k}"] =
                new FakeStartupDocker.ContainerRecord($"etcd-node-{k}", "running", ["dc-net"]);
        docker.Containers["etcd-seed"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName, "running", ["dc-net"], HealthStatus: "healthy");
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.AlreadyRunning).Detail.Should().Be("не запущен");
        Step(state, StepIds.CleanupRepeat).State.Should().Be(StartupStepState.Ok);
    }

    [Fact]
    public async Task ManagedInOtherNetwork_IsNotAlreadyRunning()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.Containers["etcd-node-1"] =
            new FakeStartupDocker.ContainerRecord("etcd-node-1", "running", ["other-net"]);
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.AlreadyRunning).State.Should().Be(StartupStepState.Ok);
        docker.Created.Should().Contain(c => c.Name == "etcd-seed");
    }

    [Fact]
    public async Task EngineCreationFails_RunFailsAndRunningResets()
    {
        // Ошибка создания движка (ssh-туннель, TLS-материал) — прогон Failed,
        // _running сброшен: следующий старт не 409 (arch/startup-panel/02-api.md §2.2).
        var state = new StartupRunState();
        var orchestrator = new StartupOrchestrator(
            new StartupParametersStore(), state,
            _ => throw new ApplicationException("ssh tunnel failed"));

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        state.Snapshot().LastError.Should().Contain("ssh tunnel failed");
        Step(state, StepIds.DockerCheck).State.Should().Be(StartupStepState.Failed);

        orchestrator.IsRunning.Should().BeFalse();
        orchestrator.TryStart(Valid()).Should().BeTrue("прогон не должен навсегда остаться Running");
        await WaitFinishedAsync(orchestrator);
    }

    [Fact]
    public async Task StepFailure_CleansEverything_AndFailsRun()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.StartHook = () => Task.FromResult<Result>(
            Result.Failed(new ApplicationException("start failed")));
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.SeedCreate).State.Should().Be(StartupStepState.Failed);

        // Полная own-only зачистка: сеть удалена, тома удалены, контейнеров нет.
        docker.Networks.Should().NotContain("dc-net");
        docker.DeletedNetworks.Should().Contain("dc-net");
        docker.Volumes.Should().NotContain("etcd-seed-data");
        docker.Volumes.Should().NotContain("etcd-seed-snapshots");
        docker.Containers.Should().BeEmpty();
        state.Snapshot().LastError.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task DockerCheck_MissingAdminpanel_FailsBeforeCreatingAnything()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image } };
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.DockerCheck).State.Should().Be(StartupStepState.Failed);
        docker.Networks.Should().BeEmpty("docker-check обязан fail-fast'ить ДО создания сети");
        docker.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task DockerCheck_MissingEtcdnode_FailsBeforeCreatingAnything()
    {
        var docker = new FakeStartupDocker { Images = { FakeStartupDocker.AdminPanelImage } };
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.DockerCheck).State.Should().Be(StartupStepState.Failed);
        docker.Networks.Should().BeEmpty("docker-check обязан fail-fast'ить ДО создания сети");
        docker.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task CleanupRepeat_RemovesLeftoversOfPreviousFailure()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        SeedWithLeftovers(docker);
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.CleanupRepeat).State.Should().Be(StartupStepState.Ok);
        // Остатки удалены (затем контур поднят заново — happy path).
        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        docker.RemovedContainers.Should().Contain("etcd-node-1");
        docker.RemovedVolumes.Should().Contain("etcd-node-1-data");
    }

    [Fact]
    public async Task SecondStart_WhileRunning_IsRejected()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        docker.StartHook = () =>
        {
            started.TrySetResult();
            return release.Task.ContinueWith(_ => Result.Success());
        };
        var (_, orchestrator, _) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        orchestrator.IsRunning.Should().BeTrue();

        orchestrator.TryStart(Valid()).Should().BeFalse("одновременно один прогон");

        release.TrySetResult();
        await WaitFinishedAsync(orchestrator);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void Start_WithInvalidNodeCount_IsRejected(int nodeCount)
    {
        var (_, orchestrator, state) = Build();
        var act = () => orchestrator.TryStart(Valid(nodeCount));

        act.Should().Throw<ApplicationException>();
        state.Snapshot().Run.Should().Be(StartupRunStatus.Idle,
            "невалидные параметры не запускают прогон");
    }
}
