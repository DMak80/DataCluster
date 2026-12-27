// Ремонт adminpanel в ветке already-running: ensure/start по канонической
// спеке, 404/409/304, healthy; неудача — без зачистки живого контура
// (arch/startup-panel/03-startup-process.md §3, etcdnode/00-etcd-contract.md §6.1).
public class AdminPanelRepairTests
{
    private static StartupParameters Valid() => new()
    {
        Network = "dc-net", NodeCount = 3, TlsMode = StartupTlsMode.Generate, Password = "secret",
        EtcdPassword = "etcd-secret",
    };

    private static (FakeStartupDocker Docker, StartupOrchestrator Orchestrator, StartupRunState State) Build(
        FakeStartupDocker? docker = null, TestTimeProvider? clock = null)
    {
        docker ??= new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[FakeStartupDocker.ManagedName(k)] =
                new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(k), "running", ["dc-net"]);
        var state = new StartupRunState();
        var orchestrator = new StartupOrchestrator(
            new StartupParametersStore(), state, _ => docker, clock,
            tlsAssetsFactory: FakeStartupTlsAssets.Next);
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
    public async Task PanelMissing_IsCreatedWithCanonicalSpec_AndRunCompletes()
    {
        var (docker, orchestrator, state) = Build();
        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        var createdEntry = docker.Created.Single(c => c.Name == "adminpanel-00a3");
        var created = createdEntry.Spec;
        createdEntry.Name.Should().Be(AdminPanelSpecBuilder.Name("00a3"));
        created.Image.Should().Be(FakeStartupDocker.AdminPanelImage);
        created.Ports.Should().Equal([new PortMap(8080, 7080)]);
        created.Network.Should().Be("dc-net");
        created.NetworkAliases.Should().Equal([FakeStartupDocker.AdminPanelName()]);
        created.Hostname.Should().Be(FakeStartupDocker.AdminPanelName());
        created.RestartPolicy.Should().Be("unless-stopped");
        created.Binds.Should().BeNull();
        created.Env.Should().NotBeNull();
        // Legacy ADMINPANEL_ETCD__ENDPOINTS__* с предсказуемыми именами удалён;
        // Входные точки объявляет seed позже из /etcd/nodes/used/ (00-etcd-contract.md §6.1).
        created.Env.Should().BeEmpty();
    }

    [Fact]
    public async Task PanelStopped_IsStarted_AndRunCompletes()
    {
        var (docker, orchestrator, state) = Build();
        docker.Containers[FakeStartupDocker.AdminPanelName()] =
            new FakeStartupDocker.ContainerRecord(FakeStartupDocker.AdminPanelName(), "exited", ["dc-net"]);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        docker.Containers[FakeStartupDocker.AdminPanelName()].State.Should().Be("running");
        docker.Containers[FakeStartupDocker.AdminPanelName()].HealthStatus.Should().Be("healthy");
        docker.Created.Should().NotContain(c => c.Name == FakeStartupDocker.AdminPanelName());
    }

    [Fact]
    public async Task AlreadyRunning_WithoutPanel_StartsPanelAndWaitsHealthy()
    {
        var (_, orchestrator, state) = Build();
        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.AlreadyRunning).Detail.Should()
            .Be("уже запущено — adminpanel восстановлена");
    }

    [Fact]
    public async Task PanelStart_Idempotent304_IsSuccess()
    {
        var (docker, orchestrator, state) = Build();
        docker.StartHook = () =>
        {
            docker.Containers[FakeStartupDocker.AdminPanelName()] =
                new FakeStartupDocker.ContainerRecord(
                    FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "healthy");
            return Task.FromResult<Result>(Result.Failed(
                new DockerHttpException("POST", "/containers/adminpanel/start", 304, "already started")));
        };

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.AlreadyRunning).Detail.Should().Contain("adminpanel восстановлена");
    }

    [Fact]
    public async Task PanelCreateConflict409_IsSuccess()
    {
        var (docker, orchestrator, state) = Build();
        docker.CreateHook = (_, _) =>
        {
            docker.Containers[FakeStartupDocker.AdminPanelName()] =
                new FakeStartupDocker.ContainerRecord(
                    FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "healthy");
            return Task.FromResult<Result>(Result.Failed(
                new DockerHttpException("POST", "/containers/create", 409, "already exists")));
        };

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        docker.Created.Should().NotContain(c => c.Name == FakeStartupDocker.AdminPanelName());
    }

    [Fact]
    public async Task PanelRepair_Success_DetailAlreadyRunning()
    {
        var (_, orchestrator, state) = Build();
        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);
        Step(state, StepIds.AlreadyRunning).State.Should().Be(StartupStepState.Ok);
    }

    [Fact]
    public async Task PanelRepairTimeout_FailsWithoutCleanup()
    {
        var clock = new TestTimeProvider();
        var (docker, orchestrator, state) = Build(clock: clock);
        docker.Containers[FakeStartupDocker.AdminPanelName()] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "starting");
        var adminpanelInspects = 0;
        docker.PanelWaitInspectHook = id =>
        {
            if (id == FakeStartupDocker.AdminPanelName() && Interlocked.Increment(ref adminpanelInspects) == 3)
                clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(200);
            return Task.CompletedTask;
        };

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.AlreadyRunning).Detail.Should().Contain("adminpanel не стала healthy");
        docker.RemovedContainers.Should().NotContain(c => c.StartsWith("etcd-node-", StringComparison.Ordinal));
        docker.Networks.Should().Contain("dc-net");
        docker.Containers.Should().ContainKey(FakeStartupDocker.AdminPanelName());
    }

    [Fact]
    public async Task PanelRepairDockerError_FailsWithoutCleanup()
    {
        var (docker, orchestrator, state) = Build();
        docker.Containers[FakeStartupDocker.AdminPanelName()] =
            new FakeStartupDocker.ContainerRecord(FakeStartupDocker.AdminPanelName(), "exited", ["dc-net"]);
        docker.StartHook = () => Task.FromResult<Result>(Result.Failed(
            new DockerHttpException("POST", "/containers/adminpanel/start", 500, "daemon error")));

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.AlreadyRunning).Detail.Should().Contain("daemon error");
        docker.RemovedContainers.Should().NotContain(c => c.StartsWith("etcd-node-", StringComparison.Ordinal));
        docker.Networks.Should().Contain("dc-net");
    }

    [Fact]
    public async Task InspectAdminpanel_500_FailsWithoutCleanup()
    {
        var (docker, orchestrator, state) = Build();
        docker.InspectAdminpanelHook = () => Result<DockerContainerInspect>.Failed(
            new DockerHttpException(
                "GET", "/containers/adminpanel/json", 500, "daemon error"));

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.AlreadyRunning).Detail.Should().Contain("daemon error");
        docker.Containers.Keys.Should().Contain([FakeStartupDocker.ManagedName(1), FakeStartupDocker.ManagedName(2), FakeStartupDocker.ManagedName(3)]);
        docker.Networks.Should().Contain("dc-net");
        docker.RemovedContainers.Should().BeEmpty();
        docker.RemovedVolumes.Should().BeEmpty();
        docker.DeletedNetworks.Should().BeEmpty();
    }

    [Fact]
    public async Task RepairHealthyButPredicateChanged_FailsWithoutCleanup()
    {
        var (docker, orchestrator, state) = Build();
        var adminpanelInspects = 0;
        docker.PanelWaitInspectHook = id =>
        {
            if (id == FakeStartupDocker.AdminPanelName()
                && Interlocked.Increment(ref adminpanelInspects) == 3)
            {
                docker.Containers["etcd-seed"] = new FakeStartupDocker.ContainerRecord(
                    "etcd-seed", "running", ["dc-net"]);
            }

            return Task.CompletedTask;
        };

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.AlreadyRunning).Detail.Should()
            .Contain("контур не здоров после ремонта");
        docker.Containers.Keys.Should().Contain([FakeStartupDocker.ManagedName(1), FakeStartupDocker.ManagedName(2), FakeStartupDocker.ManagedName(3)]);
        docker.Networks.Should().Contain("dc-net");
        docker.RemovedContainers.Should().BeEmpty();
        docker.RemovedVolumes.Should().BeEmpty();
        docker.DeletedNetworks.Should().BeEmpty();
    }

    [Fact]
    public async Task FinalHealthCheck_DockerError_FailsWithoutCleanup()
    {
        var (docker, orchestrator, state) = Build();
        var networkChecks = 0;
        docker.NetworkExistsHook = () => Interlocked.Increment(ref networkChecks) == 2
            ? Result<bool>.Failed(new DockerHttpException(
                "GET", "/networks/dc-net", 500, "daemon error"))
            : Result<bool>.Success(true);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.AlreadyRunning).Detail.Should()
            .Contain("финальная проверка контура").And.Contain("daemon error");
        docker.Containers.Keys.Should().Contain([FakeStartupDocker.ManagedName(1), FakeStartupDocker.ManagedName(2), FakeStartupDocker.ManagedName(3)]);
        docker.Networks.Should().Contain("dc-net");
        docker.RemovedContainers.Should().BeEmpty();
        docker.RemovedVolumes.Should().BeEmpty();
        docker.DeletedNetworks.Should().BeEmpty();
    }

    [Fact]
    public async Task RepairFailure_KeepsManagedNodesAndNetwork()
    {
        var clock = new TestTimeProvider();
        var (docker, orchestrator, state) = Build(clock: clock);
        docker.Containers[FakeStartupDocker.AdminPanelName()] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "unhealthy");
        var adminpanelInspects = 0;
        docker.PanelWaitInspectHook = id =>
        {
            if (id == FakeStartupDocker.AdminPanelName() && Interlocked.Increment(ref adminpanelInspects) == 3)
                clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(200);
            return Task.CompletedTask;
        };

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        docker.Containers.Keys.Should().Contain([FakeStartupDocker.ManagedName(1), FakeStartupDocker.ManagedName(2), FakeStartupDocker.ManagedName(3)]);
        docker.Networks.Should().Contain("dc-net");
        docker.DeletedNetworks.Should().NotContain("dc-net");
        docker.RemovedContainers.Should().NotContain(c => c.StartsWith("etcd-node-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PanelRepair_UsesInstallationIdFromManagedNodes()
    {
        var docker = new FakeStartupDocker
        {
            Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
        };
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[FakeStartupDocker.ManagedName(k, "beef")] =
                new FakeStartupDocker.ContainerRecord(
                    FakeStartupDocker.ManagedName(k, "beef"), "running", ["dc-net"]);
        var state = new StartupRunState();
        var orchestrator = new StartupOrchestrator(
            new StartupParametersStore(), state, _ => docker,
            tlsAssetsFactory: FakeStartupTlsAssets.Next);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        docker.Created.Should().ContainSingle(c => c.Name == "adminpanel-beef");
        docker.Created[0].Spec.Hostname.Should().Be("adminpanel-beef");
        docker.Created[0].Spec.NetworkAliases.Should().Equal(["adminpanel-beef"]);
        docker.Containers.Should().ContainKey("adminpanel-beef").And.NotContainKey("adminpanel-00a3");
    }
}
