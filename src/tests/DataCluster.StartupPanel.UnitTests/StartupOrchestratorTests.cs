using DataCluster.StartupPanel.Core.Bootstrap;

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
        Build(FakeStartupDocker? docker = null, TimeProvider? clock = null)
    {
        var (d, o, s, _) = BuildWithApi(docker, clock);
        return (d, o, s);
    }

    private static (FakeStartupDocker Docker, StartupOrchestrator Orchestrator,
        StartupRunState State, FakeBootstrapPasswordClient Api) BuildWithApi(
        FakeStartupDocker? docker = null, TimeProvider? clock = null,
        FakeBootstrapPasswordClient? api = null)
    {
        docker ??= new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var client = api ?? new FakeBootstrapPasswordClient();
        client.Handler ??= (_, _) =>
        {
            docker.CompleteSeedBootstrap();
            return Task.FromResult(BootstrapPasswordResult.Success());
        };
        var state = new StartupRunState();
        // Фасад прогона — из docker-подключения параметров: фабрика подменяет
        // создание движка fake-фасадом (arch/startup-panel/01-module.md §3).
        var orchestrator = new StartupOrchestrator(
            new StartupParametersStore(), state, _ => docker, clock,
            (_, _) => client, FakeStartupTlsAssets.Next);
        return (docker, orchestrator, state, client);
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
        docker.Containers[FakeStartupDocker.ManagedName(1)] =
            new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(1), "exited", ["dc-net"]);
        docker.Volumes.Add(FakeStartupDocker.ManagedName(1) + "-data");
        docker.Volumes.Add(FakeStartupDocker.ManagedName(1) + "-snapshots");
        docker.Volumes.Add("etcd-seed-data");
    }

    private static StartupStepView Step(StartupRunState state, string id)
        => state.Snapshot().Steps.Single(s => s.Id == id);

    [Fact]
    public async Task HappyPath_CompletesWithAllStepsOk()
    {
        var (docker, orchestrator, state, api) = BuildWithApi();
        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        state.Snapshot().Steps.Should().HaveCount(13)
            .And.OnlyContain(s => s.State == StartupStepState.Ok);
        Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Ok);
        api.Calls.Should().ContainSingle();
        api.Calls[0].Endpoint.Should()
            .Be(new Uri($"https://host.docker.internal:{docker.BootstrapHostPort}/api/etcd/password"));
        api.Calls[0].Password.Should().Be("etcd-secret");
        docker.Created.Single(c => c.Name == "etcd-seed").Spec.Ports.Should()
            .Equal([new PortMap(8080, 0, "127.0.0.1")]);
        string.Join("|", state.Snapshot().Steps.Select(s => s.Detail))
            .Should().NotContain("etcd-secret");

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
        var fakeApi = new FakeBootstrapPasswordClient
        {
            Handler = (_, _) =>
            {
                docker.CompleteSeedBootstrap();
                return Task.FromResult(BootstrapPasswordResult.Success());
            },
        };
        var orchestrator = new StartupOrchestrator(
            store, state, _ => docker, bootstrapClientFactory: (_, _) => fakeApi,
            tlsAssetsFactory: FakeStartupTlsAssets.Next);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        store.Tls.Should().NotBeNull();
        store.Tls!.ServerCertPem.Should().Contain("BEGIN CERTIFICATE");
        store.Tls.ServerKeyPem.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData(400)]
    [InlineData(409)]
    public async Task EtcdPassword_HttpRejected_FailsRun_CleansEverything_WithoutPasswordInDetail(int status)
    {
        var api = new FakeBootstrapPasswordClient
        {
            Handler = (_, _) => Task.FromResult(BootstrapPasswordResult.HttpRejected(status)),
        };
        var (docker, orchestrator, state, _) = BuildWithApi(api: api);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
        Step(state, StepIds.EtcdPassword).Detail.Should()
            .Contain($"HTTP {status}").And.NotContain("etcd-secret");
        Step(state, StepIds.EtcdInit).State.Should().Be(StartupStepState.Pending);
        docker.Containers.Should().BeEmpty();
        docker.Networks.Should().NotContain("dc-net");
        docker.Volumes.Should().BeEmpty();
        docker.RemovedContainers.Should().Contain("etcd-seed");
    }

    [Fact]
    public async Task EtcdPassword_UnreachableUntilDeadline_FailsRun_CleansEverything()
    {
        var clock = new TestTimeProvider();
        var api = new FakeBootstrapPasswordClient
        {
            Handler = (_, _) =>
            {
                clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(
                    StartupDefaults.ThresholdsNodeBootSec + 1);
                return Task.FromResult(BootstrapPasswordResult.NetworkFailure("connection refused"));
            },
        };
        var (docker, orchestrator, state, _) = BuildWithApi(clock: clock, api: api);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
        Step(state, StepIds.EtcdPassword).Detail.Should()
            .Contain(StartupDefaults.ThresholdsNodeBootSec.ToString())
            .And.Contain("connection refused")
            .And.NotContain("etcd-secret");
        api.Calls.Should().ContainSingle();
        docker.Containers.Should().BeEmpty();
        docker.Networks.Should().NotContain("dc-net");
        docker.Volumes.Should().BeEmpty();
    }

    [Fact]
    public async Task EtcdPassword_UnreachableThenAccepted_RetriesWithinDeadline()
    {
        var docker = new FakeStartupDocker
        {
            Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
        };
        var attempts = 0;
        var api = new FakeBootstrapPasswordClient
        {
            Handler = (_, _) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                    return Task.FromResult(BootstrapPasswordResult.NetworkFailure("connection refused"));
                docker.CompleteSeedBootstrap();
                return Task.FromResult(BootstrapPasswordResult.Success());
            },
        };
        var (_, orchestrator, state, _) = BuildWithApi(docker, clock: new TestTimeProvider(), api: api);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Ok);
        attempts.Should().Be(2);
        api.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task EtcdPassword_NonLoopbackPublication_FailsWithoutCallingApi()
    {
        var docker = new FakeStartupDocker
        {
            Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
            PublishedBootstrapHostIp = "0.0.0.0",
        };
        var api = new FakeBootstrapPasswordClient();
        var (_, orchestrator, state, _) = BuildWithApi(docker, api: api);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
        Step(state, StepIds.EtcdPassword).Detail.Should().Contain("127.0.0.1");
        api.Calls.Should().BeEmpty("нельзя передавать пароль через не-loopback публикацию");
        docker.Containers.Should().BeEmpty();
        docker.Networks.Should().NotContain("dc-net");
    }

    [Fact]
    public async Task EtcdPassword_MultipleLoopbackBindings_FailsWithoutCallingApi()
    {
        var docker = new FakeStartupDocker
        {
            Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
        };
        docker.DuplicateBootstrapHostPort = docker.BootstrapHostPort == 65535
            ? 65534
            : docker.BootstrapHostPort + 1;
        var api = new FakeBootstrapPasswordClient();
        var (_, orchestrator, state, _) = BuildWithApi(docker, api: api);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
        Step(state, StepIds.EtcdPassword).Detail.Should().Contain("не единственная");
        api.Calls.Should().BeEmpty("при двух loopback-привязках API не вызывается");
        docker.Containers.Should().BeEmpty();
        docker.Networks.Should().NotContain("dc-net");
    }

    [Fact]
    public async Task EtcdPassword_MissingLoopbackBinding_FailsAtDeadlineWithoutCallingApi()
    {
        var clock = new TestTimeProvider();
        var docker = new FakeStartupDocker
        {
            Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
            PublishBootstrapPortOnStart = false,
        };
        docker.PanelWaitInspectHook = id =>
        {
            if (id == SeedSpecBuilder.SeedName)
                clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(
                    StartupDefaults.ThresholdsNodeBootSec + 1);
            return Task.CompletedTask;
        };
        var api = new FakeBootstrapPasswordClient();
        var (_, orchestrator, state, _) = BuildWithApi(docker, clock, api);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
        Step(state, StepIds.EtcdPassword).Detail.Should().Contain("не опубликован");
        api.Calls.Should().BeEmpty();
        docker.Containers.Should().BeEmpty();
        docker.Networks.Should().NotContain("dc-net");
    }

    [Fact]
    public async Task AlreadyRunning_CompletesWithoutActions()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[FakeStartupDocker.ManagedName(k)] =
                new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(k), "running", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName()] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "healthy");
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
        docker.Containers[FakeStartupDocker.ManagedName(1)] =
            new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(1), "running", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName()] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "healthy");
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.AlreadyRunning).State.Should().Be(StartupStepState.Ok);
        Step(state, StepIds.AlreadyRunning).Detail.Should().Be("не запущен");
        Step(state, StepIds.CleanupRepeat).State.Should().Be(StartupStepState.Ok);
    }

    [Fact]
    public async Task SeedExit_ClosesOnOwnSeedInContourNetwork_IgnoringForeignSeed()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        // Чужой seed с точным именем в другой сети и etcd-seed-* в сети контура.
        docker.Containers["etcd-seed-in-other-net"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["other-net"]);
        docker.Containers["etcd-seed-other"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed-other", "exited", ["dc-net"]);
        var (_, orchestrator, state) = Build(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        Step(state, StepIds.SeedExit).State.Should().Be(StartupStepState.Ok);
        Step(state, StepIds.Verify).State.Should().Be(StartupStepState.Ok);
    }

    [Fact]
    public async Task SeedExit_ForeignExitedSeed_DoesNotCloseStep()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        var clock = new TestTimeProvider();
        docker.StartHook = () =>
        {
            // Поднимаем managed-узлы и панель, но свой seed оставляем running.
            for (var k = 1; k <= 3; k++)
                docker.Containers[FakeStartupDocker.ManagedName(k)] =
                    new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(k), "running", ["dc-net"]);
            docker.Containers[FakeStartupDocker.AdminPanelName()] =
                new FakeStartupDocker.ContainerRecord(
                    FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "healthy");
            docker.Containers["foreign-seed-id"] =
                new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["other-net"], Id: "foreign-seed-id");
            docker.Containers["etcd-seed-other"] =
                new FakeStartupDocker.ContainerRecord("etcd-seed-other", "exited", ["dc-net"]);
            // Дедлайн шага 11 без изменения бюджета: прогоняем часы тестового провайдера.
            _ = Task.Run(async () =>
            {
                for (var i = 0; i < 40; i++)
                {
                    await Task.Delay(20);
                    clock.Now = clock.Now.AddSeconds(10);
                }
            });
            return Task.FromResult(Result.Success());
        };
        var api = new FakeBootstrapPasswordClient
        {
            Handler = (_, _) => Task.FromResult(BootstrapPasswordResult.Success()),
        };
        var (_, orchestrator, state, _) = BuildWithApi(docker, clock, api);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
        Step(state, StepIds.SeedExit).State.Should().Be(StartupStepState.Failed,
            state.Snapshot().LastError);
    }

    [Fact]
    public async Task AlreadyRunning_SeedPresent_IsNotAlreadyRunning()
    {
        var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
        docker.Networks.Add("dc-net");
        for (var k = 1; k <= 3; k++)
            docker.Containers[FakeStartupDocker.ManagedName(k)] =
                new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(k), "running", ["dc-net"]);
        docker.Containers["etcd-seed"] =
            new FakeStartupDocker.ContainerRecord("etcd-seed", "exited", ["dc-net"]);
        docker.Containers[FakeStartupDocker.AdminPanelName()] =
            new FakeStartupDocker.ContainerRecord(
                FakeStartupDocker.AdminPanelName(), "running", ["dc-net"], HealthStatus: "healthy");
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
        docker.Containers[FakeStartupDocker.ManagedName(1)] =
            new FakeStartupDocker.ContainerRecord(FakeStartupDocker.ManagedName(1), "running", ["other-net"]);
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
            _ => throw new ApplicationException("ssh tunnel failed"),
            tlsAssetsFactory: FakeStartupTlsAssets.Next);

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
        var failOnce = true;
        docker.StartHook = () =>
        {
            if (!failOnce) return Task.FromResult(Result.Success());
            failOnce = false;
            return Task.FromResult<Result>(Result.Failed(new ApplicationException("первый прогон упал")));
        };
        var (_, orchestrator, state) = Build(docker);
        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);
        // Остатки previous failure в сети контура (в т.ч. остановленный managed-узел).
        SeedWithLeftovers(docker);

        orchestrator.TryStart(Valid()).Should().BeTrue();
        await WaitFinishedAsync(orchestrator);

        Step(state, StepIds.CleanupRepeat).State.Should().Be(StartupStepState.Ok);
        // Остатки удалены (затем контур поднят заново — happy path).
        state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
        docker.RemovedContainers.Should().Contain(FakeStartupDocker.ManagedName(1));
        docker.RemovedVolumes.Should().Contain(FakeStartupDocker.ManagedName(1) + "-data");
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
