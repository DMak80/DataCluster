using DataCluster.Shared.Docker;
using DataCluster.Shared.Core.Docker;
using DataCluster.StartupPanel.Core.Bootstrap;
using DataCluster.StartupPanel.Core.Images;
using DataCluster.StartupPanel.Core.Tls;
using DataCluster.StartupPanel.Core.State;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Оркестратор старта контура (arch/startup-panel/03-startup-process.md):
/// последовательный автомат 13 шагов на фасаде IStartupDocker, online-обновление
/// доски StartupRunState, дедлайны ожиданий — дефолты канона (NodeBootSec),
/// опрос — ScanIntervalSec; при ошибке любого шага — полная own-only зачистка
/// (ContourCleanup) и прогон Failed. Фасад создаётся НА КАЖДЫЙ прогон из
/// параметров docker-подключения формы.</summary>
public sealed class StartupOrchestrator
{
    private static string AdminPanelImage => BranchImageName.For("datacluster/adminpanel");

    private readonly StartupParametersStore _store;
    private readonly StartupRunState _state;
    private readonly Func<DockerSettings, IStartupDocker> _dockerFactory;
    private readonly TimeProvider _timeProvider;
    private readonly Func<TlsPackage, BootstrapTlsPackage, IBootstrapPasswordClient> _bootstrapClients;
    // Точка подмены TLS-материала для юнит-тестов: в продакшн-рантайме null
    // и материалы создаются штатным генератором на каждый старт (arch/startup-panel/04-tls-zip.md §1).
    private readonly Func<string, string, (TlsPackage Tls, BootstrapTlsPackage Bootstrap)>? _tlsAssetsFactory;
    private int _running;
    private string _currentStep = StepIds.DockerCheck;
    private string _network = "";
    private string? _installationId;
    private string? _engineError;
    private IReadOnlyDictionary<string, string>? _seedEnv;
    // Уникальная метка seed-контейнера этого прогона (own-only зачистка даже в общей сети).
    private string _runId = "";
    private string _lastRunId = "";

    public StartupOrchestrator(
        StartupParametersStore store,
        StartupRunState state,
        Func<DockerSettings, IStartupDocker>? dockerFactory = null,
        TimeProvider? timeProvider = null,
        Func<TlsPackage, BootstrapTlsPackage, IBootstrapPasswordClient>? bootstrapClientFactory = null,
        Func<string, string, (TlsPackage Tls, BootstrapTlsPackage Bootstrap)>? tlsAssetsFactory = null)
    {
        _store = store;
        _state = state;
        _dockerFactory = dockerFactory ?? (settings => new ContourDocker(settings));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _bootstrapClients = bootstrapClientFactory
            ?? ((tls, bootstrap) => new EtcdBootstrapClient(tls, bootstrap));
        _tlsAssetsFactory = tlsAssetsFactory;
    }

    /// <summary>Идёт ли сейчас прогон (второй старт — конфликт 409).</summary>
    public bool IsRunning => Volatile.Read(ref _running) == 1;

    /// <summary>Запустить прогон: false — прогон уже идёт (вызывающий отдаёт 409).
    /// Параметры валидируются ДО входа в Running (400 — невалидны).</summary>
    public bool TryStart(StartupParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.Validate() is { } validationError)
            throw new ApplicationException(validationError);
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return false;

        _state.BeginRun();
        _ = Task.Run(() => RunAsync(parameters));
        return true;
    }

    private async Task RunAsync(StartupParameters parameters)
    {
        _network = parameters.Network;
        _installationId = null;
        _seedEnv = null;
        _runId = System.Guid.NewGuid().ToString("N");
        _store.ClearBootstrap();
        await using IStartupDocker? docker = TryCreateEngine(parameters);
        try
        {
            if (docker is null)
                throw new ApplicationException(_engineError ?? "docker-подключение не создано");
            var cleanup = new ContourCleanup(docker);
            await DockerCheckAsync(docker);
            if (!await AlreadyRunningAsync(docker, parameters))
            {
                await CleanupRepeatAsync(cleanup, parameters.Network, _installationId);
                await NetworkAsync(docker, parameters.Network);
                await TlsSettingsAsync(docker, parameters);
                await SeedCreateAsync(docker, parameters);
                await EtcdPasswordAsync(docker, parameters);
                await EtcdInitAsync(docker);
                await ManagedNodesAsync(docker, parameters.NodeCount);
                var installationId = await TryReadInstallationIdAsync(docker, parameters.Network)
                    ?? throw new ApplicationException(
                        "не удалось определить идентификатор установки из имён managed-узлов");
                await PanelReadyAsync(docker, installationId);
                await SeedExitAsync(docker);
                await SeedRemoveAsync(docker);
                await VerifyAsync(docker, parameters.NodeCount, installationId);
                await CaptureIdentityAsync(docker, parameters, installationId);
            }

            _state.MarkCompleted();
        }
        catch (PanelRepairFailedException e)
        {
            _state.MarkFailed(StepIds.AlreadyRunning, e.Message);
        }
        catch (Exception e)
        {
            var message = e.Message;
            if (docker is not null)
            {
                try
                {
                    await new ContourCleanup(docker).RunAsync(
                        parameters.Network, CancellationToken.None, _installationId, _runId);
                }
                catch (Exception cleanupError)
                {
                    message += $"; зачистка тоже упала: {cleanupError.Message}";
                }
            }

            _state.MarkFailed(_currentStep, message);
        }
        finally
        {
            _store.ClearBootstrap();
            _lastRunId = _runId;
            Volatile.Write(ref _running, 0);
        }
    }

    private IStartupDocker? TryCreateEngine(StartupParameters parameters)
    {
        try
        {
            return _dockerFactory(parameters.Docker);
        }
        catch (Exception e)
        {
            _engineError = $"docker-подключение не создано: {e.Message}";
            return null;
        }
    }

    /// <summary>Ремонт панели в ветке already-running: ensure/start, без
    /// пересоздания живого контейнера (конкуренция с лидером EtcdNode
    /// безопасна по канону e-services).</summary>
    private async Task EnsurePanelAsync(
        IStartupDocker docker, StartupParameters parameters, string installationId)
    {
        var panelName = AdminPanelSpecBuilder.Name(installationId);
        var inspect = await docker.InspectContainerAsync(panelName, CancellationToken.None);
        if (!inspect.IsSuccess)
        {
            if (inspect.Error is not DockerHttpException notFound || notFound.StatusCode != 404)
                throw new PanelRepairFailedException(
                    $"инспект adminpanel: {inspect.Error!.Message}");
            var created = await docker.CreateContainerAsync(
                AdminPanelSpecBuilder.Build(parameters, installationId), panelName, CancellationToken.None);
            if (!created.IsSuccess)
            {
                if (created.Error is DockerHttpException conflict && conflict.StatusCode == 409
                    && conflict.Body.Contains("already", StringComparison.OrdinalIgnoreCase))
                    return; // имя занято — победил лидер/предыдущий запуск
                throw new PanelRepairFailedException(
                    $"создание adminpanel: {created.Error!.Message}");
            }
        }
        else if (inspect.Value.Running == true)
        {
            return; // контейнер жив — дрифт не лечится в ремонте панели
        }

        var started = await docker.StartContainerAsync(panelName, CancellationToken.None);
        if (!started.IsSuccess)
        {
            if (started.Error is DockerHttpException notModified && notModified.StatusCode == 304)
                return; // уже запущен
            throw new PanelRepairFailedException(
                $"старт adminpanel: {started.Error!.Message}");
        }
    }

    private async Task DockerCheckAsync(IStartupDocker docker)
    {
        const string step = StepIds.DockerCheck;
        _currentStep = step;
        _state.MarkRunning(step);
        var ping = await docker.PingAsync(CancellationToken.None);
        if (!ping.IsSuccess)
            throw new ApplicationException($"docker недоступен: {ping.Error!.Message}");

        var checks = await new ImageChecker(docker).CheckAllAsync(CancellationToken.None);
        var missing = checks
            .Where(c => !c.Present)
            .Select(c => c.Image)
            .ToArray();
        if (missing.Length > 0)
            throw new ApplicationException(
                $"образы отсутствуют на docker-хосте: {string.Join(", ", missing)} — соберите их (E2ePrepare)");
        _state.MarkOk(step, $"образы {StartupDefaults.Image}, {AdminPanelImage} на месте");
    }

    private async Task<bool> AlreadyRunningAsync(IStartupDocker docker, StartupParameters parameters)
    {
        const string step = StepIds.AlreadyRunning;
        _currentStep = step;
        _state.MarkRunning(step);
        var installationId = await TryReadInstallationIdAsync(docker, parameters.Network);
        if (installationId is null)
        {
            _state.MarkOk(step, "не запущен");
            return false;
        }

        var health = await ContourHealth.CheckAsync(
            docker, parameters.Network, parameters.NodeCount, installationId, CancellationToken.None);
        if (health.NetworkExists && health.RunningNodes == parameters.NodeCount
            && health.SeedAbsent && health.PanelHealthy)
        {
            await CaptureIdentityAsync(docker, parameters, installationId);
            _state.CompleteAlreadyRunning("Контур уже запущен — действий не требуется");
            return true;
        }

        // Живые managed-узлы и отсутствие seed'а: панель ремонтируется, живой
        // контур не зачищается (arch/startup-panel/03-startup-process.md §3).
        if (health.NetworkExists && health.RunningNodes == parameters.NodeCount && health.SeedAbsent)
        {
            if (health.PanelError is not null)
                throw new PanelRepairFailedException(
                    $"инспект adminpanel: {health.PanelError.Message}");
            await EnsurePanelAsync(docker, parameters, installationId);
            var repaired = await WaitUntilAsync(async () =>
            {
                var inspect = await docker.InspectContainerAsync(
                    AdminPanelSpecBuilder.Name(installationId), CancellationToken.None);
                return inspect.IsSuccess
                    && inspect.Value.Running == true
                    && inspect.Value.HealthStatus == "healthy";
            }, CancellationToken.None);
            if (!repaired)
                throw new PanelRepairFailedException(
                    $"adminpanel не стала healthy за {StartupDefaults.ThresholdsNodeBootSec} с");
            ContourHealthResult finalHealth;
            try
            {
                finalHealth = await ContourHealth.CheckAsync(
                    docker, parameters.Network, parameters.NodeCount, installationId, CancellationToken.None);
            }
            catch (Exception e)
            {
                throw new PanelRepairFailedException(
                    $"финальная проверка контура: {e.Message}");
            }

            if (finalHealth.NetworkExists && finalHealth.RunningNodes == parameters.NodeCount
                && finalHealth.SeedAbsent && finalHealth.PanelHealthy)
            {
                await CaptureIdentityAsync(docker, parameters, installationId);
                _state.CompleteAlreadyRunning("уже запущено — adminpanel восстановлена");
                return true;
            }

            throw new PanelRepairFailedException(
                "контур не здоров после ремонта adminpanel");
        }

        _state.MarkOk(step, "не запущен");
        return false;
    }

    private async Task CleanupRepeatAsync(
        ContourCleanup cleanup, string network, string? installationId)
    {
        const string step = StepIds.CleanupRepeat;
        _currentStep = step;
        _state.MarkRunning(step);
        await cleanup.RunAsync(network, CancellationToken.None, installationId, _lastRunId);
        _state.MarkOk(step);
    }

    private async Task NetworkAsync(IStartupDocker docker, string network)
    {
        const string step = StepIds.Network;
        _currentStep = step;
        _state.MarkRunning(step);
        var result = await docker.EnsureNetworkAsync(network, CancellationToken.None);
        if (!result.IsSuccess)
            throw new ApplicationException($"сеть {network}: {result.Error!.Message}");
        _state.MarkOk(step, network);
    }

    private async Task TlsSettingsAsync(IStartupDocker docker, StartupParameters parameters)
    {
        const string step = StepIds.TlsSettings;
        _currentStep = step;
        _state.MarkRunning(step);
        if (string.IsNullOrEmpty(parameters.Password))
            throw new ApplicationException("пароль обязателен");
        if (string.IsNullOrEmpty(parameters.EtcdPassword))
            throw new ApplicationException("пароль etcd обязателен");

        var host = await DockerHostResolver.ResolveAsync(docker, parameters.Docker, CancellationToken.None);
        var (runtimeTls, bootstrap) = _tlsAssetsFactory is not null
            ? _tlsAssetsFactory(host, parameters.Network)
            : CreateTlsAssets(parameters, host);
        _store.SetTls(runtimeTls);
        _store.SetBootstrap(bootstrap);
        _seedEnv = SeedSpecBuilder.BuildEnv(parameters, runtimeTls, bootstrap);
        _state.MarkOk(step, $"TLS: {parameters.TlsMode}, N={parameters.NodeCount}");
    }

    private (TlsPackage Tls, BootstrapTlsPackage Bootstrap) CreateTlsAssets(
        StartupParameters parameters, string host)
    {
        var tls = parameters.TlsMode == StartupTlsMode.Import
            ? _store.Tls
            : TlsGenerator.Generate();
        if (tls is null)
            throw new ApplicationException(
                "режим TLS Import, но пакет не импортирован — загрузите ZIP");

        var runtimeTls = TlsGenerator.WithPanelCertificate(tls, host, parameters.Network);
        runtimeTls = TlsGenerator.WithInternalClient(runtimeTls);
        return (runtimeTls, TlsGenerator.GenerateBootstrap());
    }

    private async Task SeedCreateAsync(IStartupDocker docker, StartupParameters parameters)
    {
        const string step = StepIds.SeedCreate;
        _currentStep = step;
        _state.MarkRunning(step);
        var tls = _store.Tls
            ?? throw new ApplicationException("TLS-пакет отсутствует — шаг tls-settings не выполнялся");

        foreach (var volume in new[] { SeedSpecBuilder.SeedDataVolume, SeedSpecBuilder.SeedSnapshotsVolume })
        {
            var ensured = await docker.EnsureVolumeAsync(volume, CancellationToken.None);
            if (!ensured.IsSuccess)
                throw new ApplicationException($"том {volume}: {ensured.Error!.Message}");
        }

        var env = _seedEnv
            ?? throw new ApplicationException("env seed'а отсутствует — шаг tls-settings не выполнялся");
        var spec = SeedSpecBuilder.BuildSpec(parameters, tls, env) with
        {
            Labels = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [ContourCleanup.OwnSeedRunLabel] = _runId,
            },
        };
        var created = await docker.CreateContainerAsync(spec, SeedSpecBuilder.SeedName, CancellationToken.None);
        if (!created.IsSuccess)
            throw new ApplicationException($"создание {SeedSpecBuilder.SeedName}: {created.Error!.Message}");
        var started = await docker.StartContainerAsync(SeedSpecBuilder.SeedName, CancellationToken.None);
        if (!started.IsSuccess)
            throw new ApplicationException($"старт {SeedSpecBuilder.SeedName}: {started.Error!.Message}");
        _state.MarkOk(step, SeedSpecBuilder.SeedName);
    }

    private async Task EtcdPasswordAsync(IStartupDocker docker, StartupParameters parameters)
    {
        const string step = StepIds.EtcdPassword;
        _currentStep = step;
        _state.MarkRunning(step);
        var deadline = _timeProvider.GetUtcNow().AddSeconds(StartupDefaults.ThresholdsNodeBootSec);
        var poll = TimeSpan.FromSeconds(StartupDefaults.LoopsScanIntervalSec);
        string? lastError = null;
        while (true)
        {
            var inspect = await docker.InspectContainerAsync(SeedSpecBuilder.SeedName, CancellationToken.None);
            if (!inspect.IsSuccess)
            {
                if (inspect.Error is DockerHttpException notFound && notFound.StatusCode == 404)
                    throw new ApplicationException("seed-контейнер отсутствует до приёма пароля etcd");
                lastError = inspect.Error?.Message ?? "инспект seed-контейнера не выполнен";
            }
            else
            {
                if (inspect.Value.Running != true)
                    throw new ApplicationException("seed-контейнер остановился до приёма пароля etcd");
                var mappings = inspect.Value.Ports
                    .Where(p => p.ContainerPort == SeedSpecBuilder.ApiContainerPort)
                    .ToList();
                if (mappings.Any(p => p.HostIp != SeedSpecBuilder.BootstrapHostIp))
                    throw new ApplicationException("публикация API seed не ограничена host loopback 127.0.0.1");
                if (mappings.Count > 1)
                    throw new ApplicationException("публикация API seed не единственная loopback-привязка");
                var mapping = mappings.SingleOrDefault();
                if (mapping is null || mapping.HostPort <= 0)
                {
                    lastError = "порт API seed на 127.0.0.1 не опубликован";
                }
                else
                {
                    var tls = _store.Tls;
                    var bootstrap = _store.Bootstrap;
                    if (tls is null || bootstrap is null)
                        throw new ApplicationException("TLS или бутстрап-материал прогона отсутствует");
                    var endpoint = new Uri($"https://host.docker.internal:{mapping.HostPort}/api/etcd/password");
                    var remaining = deadline - _timeProvider.GetUtcNow();
                    if (remaining > TimeSpan.Zero)
                    {
                        BootstrapPasswordResult result;
                        using var client = _bootstrapClients(tls, bootstrap);
                        using var attemptCts = new CancellationTokenSource(remaining);
                        try
                        {
                            result = await client.PostPasswordAsync(
                                endpoint, parameters.EtcdPassword, attemptCts.Token);
                        }
                        catch (OperationCanceledException) when (attemptCts.IsCancellationRequested)
                        {
                            result = BootstrapPasswordResult.NetworkFailure("timeout");
                        }

                        if (result.Status == BootstrapPasswordStatus.Accepted)
                        {
                            _state.MarkOk(step, "пароль etcd принят seed");
                            return;
                        }
                        if (result.Status == BootstrapPasswordStatus.Rejected)
                            throw new ApplicationException(
                                $"seed отклонил пароль etcd: HTTP {result.HttpStatus}");
                        lastError = result.Error ?? "сетевая ошибка";
                    }
                }
            }

            if (_timeProvider.GetUtcNow() >= deadline)
                throw new ApplicationException(
                    $"seed не принял пароль etcd за {StartupDefaults.ThresholdsNodeBootSec} с: {lastError}");
            await Task.Delay(poll, _timeProvider, CancellationToken.None);
        }
    }

    private async Task EtcdInitAsync(IStartupDocker docker)
    {
        const string step = StepIds.EtcdInit;
        _currentStep = step;
        _state.MarkRunning(step);
        var network = _network;
        var appeared = await WaitUntilAsync(
            async () => (await RunningManagedAsync(docker, network)).Count > 0,
            CancellationToken.None);
        if (!appeared)
            throw new ApplicationException(
                $"bootstrap etcd не дошёл до доводки состава за {StartupDefaults.ThresholdsNodeBootSec} с");
        _state.MarkOk(step, "первый managed-узел работает");
    }

    private async Task ManagedNodesAsync(IStartupDocker docker, int nodeCount)
    {
        const string step = StepIds.ManagedNodes;
        _currentStep = step;
        _state.MarkRunning(step);
        var network = _network;
        var allUp = await WaitUntilAsync(
            async () => (await RunningManagedAsync(docker, network)).Count >= nodeCount,
            CancellationToken.None);
        if (!allUp)
            throw new ApplicationException(
                $"не все managed-узлы поднялись за {StartupDefaults.ThresholdsNodeBootSec} с");
        _state.MarkOk(step, $"{nodeCount} из {nodeCount} работают");
    }

    private async Task PanelReadyAsync(IStartupDocker docker, string installationId)
    {
        const string step = StepIds.PanelReady;
        _currentStep = step;
        _state.MarkRunning(step);
        var panelName = AdminPanelSpecBuilder.Name(installationId);
        var ready = await WaitUntilAsync(async () =>
        {
            var list = await docker.ListContainersAsync(panelName, all: true, CancellationToken.None);
            if (!list.IsSuccess)
                return false;
            var panel = list.Value.FirstOrDefault(container =>
                container.Names.Contains(panelName, StringComparer.Ordinal));
            if (panel is null)
                return false;
            var inspect = await docker.InspectContainerAsync(
                panelName, CancellationToken.None);
            return inspect.IsSuccess
                && inspect.Value.Running == true
                && inspect.Value.HealthStatus == "healthy";
        }, CancellationToken.None);

        if (!ready)
            throw new ApplicationException(
                $"adminpanel не стала healthy за {StartupDefaults.ThresholdsNodeBootSec} с");
        _state.MarkOk(step, "adminpanel Running, health healthy");
    }

    private async Task SeedExitAsync(IStartupDocker docker)
    {
        const string step = StepIds.SeedExit;
        _currentStep = step;
        _state.MarkRunning(step);
        var exited = await WaitUntilAsync(async () =>
        {
            var list = await docker.ListContainersAsync(
                ContourCleanup.SeedPrefix, all: true, CancellationToken.None);
            if (!list.IsSuccess)
                return false;
            foreach (var c in list.Value)
            {
                if (!c.Names.Any(name => string.Equals(name.TrimStart('/'), SeedSpecBuilder.SeedName, StringComparison.Ordinal)))
                    continue;
                if (!string.Equals(c.State, "exited", StringComparison.OrdinalIgnoreCase))
                    continue;
                var inspect = await docker.InspectContainerAsync(c.Id, CancellationToken.None);
                if (inspect.IsSuccess && inspect.Value.Networks?.Contains(_network) == true)
                    return true;
            }
            return false;
        }, CancellationToken.None);
        if (!exited)
            throw new ApplicationException(
                $"seed не самовывелся за {StartupDefaults.ThresholdsNodeBootSec} с");
        _state.MarkOk(step, $"{SeedSpecBuilder.SeedName} остановлен штатно");
    }

    private async Task SeedRemoveAsync(IStartupDocker docker)
    {
        const string step = StepIds.SeedRemove;
        _currentStep = step;
        _state.MarkRunning(step);
        (await docker.RemoveContainerAsync(SeedSpecBuilder.SeedName, force: true, CancellationToken.None))
            .Throw();
        foreach (var volume in new[] { SeedSpecBuilder.SeedDataVolume, SeedSpecBuilder.SeedSnapshotsVolume })
            (await docker.DeleteVolumeAsync(volume, CancellationToken.None)).Throw();
        _state.MarkOk(step);
    }

    private async Task VerifyAsync(IStartupDocker docker, int nodeCount, string installationId)
    {
        const string step = StepIds.Verify;
        _currentStep = step;
        _state.MarkRunning(step);
        // Лидер EtcdNode может пересоздать adminpanel-<i> по дрифту env между
        // panel-ready и verify; ждём фактического healthy в дедлайне канона.
        var verified = await WaitUntilAsync(async () =>
        {
            var health = await ContourHealth.CheckAsync(
                docker, _network, nodeCount, installationId, CancellationToken.None);
            if (!health.NetworkExists)
                throw new ApplicationException($"проверка не пройдена: сеть {_network} отсутствует");
            if (health.RunningNodes != nodeCount)
                throw new ApplicationException(
                    $"проверка не пройдена: работающих etcdNode {health.RunningNodes}, ожидается {nodeCount}");
            if (!health.SeedAbsent)
                throw new ApplicationException("проверка не пройдена: seed-контейнер остался");
            if (health.PanelError is not null)
                throw new ApplicationException(
                    $"проверка не пройдена: adminpanel недоступна: {health.PanelError.Message}");
            return health.PanelHealthy;
        }, CancellationToken.None);
        if (!verified)
            throw new ApplicationException("проверка не пройдена: adminpanel не Running/healthy");
        _state.MarkOk(step, $"{nodeCount} работающих etcdNode, adminpanel healthy, seed удалён");
    }

    private async Task<List<DockerContainer>> RunningManagedAsync(IStartupDocker docker, string network)
    {
        var list = await docker.ListContainersAsync(
            ContourCleanup.ManagedPrefix, all: false, CancellationToken.None);
        if (!list.IsSuccess)
            throw new ApplicationException($"листинг контейнеров: {list.Error!.Message}");
        var running = new List<DockerContainer>();
        foreach (var container in list.Value)
        {
            var inspect = await docker.InspectContainerAsync(container.Id, CancellationToken.None);
            if (!inspect.IsSuccess)
                throw new ApplicationException($"инспект {container.Id}: {inspect.Error!.Message}");
            if (inspect.Value.Networks?.Contains(network) == true)
                running.Add(container);
        }

        return running;
    }

    /// <summary>Зафиксировать идентификатор установки `<i>` из имени работающего
    /// managed-узла (arch/startup-panel/03-startup-process.md §6).</summary>
    private async Task CaptureIdentityAsync(
        IStartupDocker docker, StartupParameters parameters, string? installationId = null)
    {
        var id = installationId ?? _installationId
            ?? await TryReadInstallationIdAsync(docker, parameters.Network);
        if (id is null)
            throw new ApplicationException(
                "не удалось определить идентификатор установки из имён managed-узлов");
        _state.SetIdentity(new ContourIdentity(id, parameters.Network, parameters.Docker));
    }

    /// <summary>Прочитать `<i>` из имени РАБОТАЮЩЕГО managed-узла `etcd-node-&lt;i&gt;-&lt;n&gt;`
    /// в сети `network` (arch/startup-panel/03-startup-process.md §6). Ошибка
    /// листинга/инспекта или отсутствие подходящего узла — null.</summary>
    private async Task<string?> TryReadInstallationIdAsync(IStartupDocker docker, string network)
    {
        try
        {
            var list = await docker.ListContainersAsync(
                ContourCleanup.ManagedPrefix, all: false, CancellationToken.None);
            if (!list.IsSuccess)
                return null;
            string? foundId = null;
            foreach (var container in list.Value)
            {
                string? id = null;
                foreach (var name in container.Names)
                    if (ManagedNodeName.TryInstallationId(name, out var candidate))
                    {
                        id = candidate;
                        break;
                    }
                if (id is null)
                    continue;
                var inspect = await docker.InspectContainerAsync(container.Id, CancellationToken.None);
                if (inspect.IsSuccess && inspect.Value.Networks?.Contains(network) == true)
                {
                    // Два разных <i> в одной сети — неоднозначность: чужое не усыновляем.
                    if (foundId is not null && !string.Equals(foundId, id, StringComparison.Ordinal))
                        return null;
                    foundId = id;
                }
            }
            if (foundId is not null)
            {
                _installationId = foundId;
                return foundId;
            }
        }
        catch
        {
            // docker недоступен — идентификатор не прочитан
        }

        return null;
    }

    private async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, CancellationToken ct)
    {
        var deadline = _timeProvider.GetUtcNow().AddSeconds(StartupDefaults.ThresholdsNodeBootSec);
        var poll = TimeSpan.FromSeconds(StartupDefaults.LoopsScanIntervalSec);
        while (true)
        {
            if (await condition())
                return true;
            if (_timeProvider.GetUtcNow() >= deadline)
                return false;
            await Task.Delay(poll, _timeProvider, ct);
        }
    }
}

/// <summary>Отказ ремонта adminpanel в already-running: живой контур не
/// зачищается (arch/startup-panel/03-startup-process.md §3).</summary>
public sealed class PanelRepairFailedException(string message) : ApplicationException(message);
