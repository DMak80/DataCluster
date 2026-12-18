using DataCluster.Shared.Docker;
using DataCluster.StartupPanel.Core.Images;
using DataCluster.StartupPanel.Core.State;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Оркестратор старта контура (arch/startup-panel/03-startup-process.md):
/// последовательный автомат 11 шагов на фасаде IStartupDocker, online-обновление
/// доски StartupRunState, дедлайны ожиданий — дефолты канона (NodeBootSec),
/// опрос — ScanIntervalSec; при ошибке любого шага — полная own-only зачистка
/// (ContourCleanup) и прогон Failed; фоновое исполнение, одновременно один прогон.
/// Фасад создаётся НА КАЖДЫЙ прогон из параметров docker-подключения формы
/// (arch/startup-panel/02-api.md §2.1; дефолт — локальный сокет).</summary>
public sealed class StartupOrchestrator
{
    private readonly StartupParametersStore _store;
    private readonly StartupRunState _state;
    private readonly Func<DockerSettings, IStartupDocker> _dockerFactory;
    private int _running;
    private string _currentStep = StepIds.DockerCheck;
    private string _network = "";
    private string? _engineError;

    public StartupOrchestrator(
        StartupParametersStore store,
        StartupRunState state,
        Func<DockerSettings, IStartupDocker>? dockerFactory = null)
    {
        _store = store;
        _state = state;
        _dockerFactory = dockerFactory ?? (settings => new ContourDocker(settings));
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
        // Фасад прогона — из docker-подключения формы (02-api.md §2.1).
        // Создание движка может упасть (ssh-туннель, TLS-материал) — оно
        // ДОЛЖНО приводить к Failed, а не оставлять прогон Running.
        await using IStartupDocker? docker = TryCreateEngine(parameters);
        try
        {
            if (docker is null)
                throw new ApplicationException(_engineError ?? "docker-подключение не создано");
            var cleanup = new ContourCleanup(docker);
            await DockerCheckAsync(docker);
            if (!await AlreadyRunningAsync(docker, parameters))
            {
                await CleanupRepeatAsync(cleanup, parameters.Network);
                await NetworkAsync(docker, parameters.Network);
                await TlsSettingsAsync(parameters);
                await SeedCreateAsync(docker, parameters);
                await EtcdInitAsync(docker);
                await ManagedNodesAsync(docker, parameters.NodeCount);
                await SeedExitAsync(docker);
                await SeedRemoveAsync(docker);
                await VerifyAsync(docker, parameters.NodeCount);
            }

            _state.MarkCompleted();
        }
        catch (Exception e)
        {
            // Полная зачистка созданного этим прогоном (движок мог не создаться —
            // тогда зачищать нечего); сама зачистка не должна скрыть первопричину.
            var message = e.Message;
            if (docker is not null)
            {
                try
                {
                    await new ContourCleanup(docker).RunAsync(parameters.Network, CancellationToken.None);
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
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>Создание движка из параметров подключения: исключение (ssh-туннель,
    /// TLS-материал) — не исключение прогона, а его Failed с текстом ошибки.</summary>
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

    // ===== Шаги (порядок канона arch/startup-panel/03-startup-process.md §3) =====

    private async Task DockerCheckAsync(IStartupDocker docker)
    {
        const string step = StepIds.DockerCheck;
        _currentStep = step;
        _state.MarkRunning(step);
        var ping = await docker.PingAsync(CancellationToken.None);
        if (!ping.IsSuccess)
            throw new ApplicationException($"docker недоступен: {ping.Error!.Message}");

        // Образ узла — тот же механизм, что у POST /api/check (02-api.md §2.2);
        // отсутствие образа блокирует старт ДО создания чего-либо.
        var checks = await new ImageChecker(docker).CheckAllAsync(CancellationToken.None);
        var nodeImage = checks.Single(c => c.Image == StartupDefaults.Image);
        if (!nodeImage.Present)
            throw new ApplicationException(
                nodeImage.Error ?? $"образ {StartupDefaults.Image} отсутствует на docker-хосте — соберите его (E2ePrepare)");
        _state.MarkOk(step, $"образ {StartupDefaults.Image} на месте");
    }

    /// <summary>Шаг 2: «уже запущено?» — true завершает прогон (Completed),
    /// false — старт продолжается шагом 3.</summary>
    private async Task<bool> AlreadyRunningAsync(IStartupDocker docker, StartupParameters parameters)
    {
        const string step = StepIds.AlreadyRunning;
        _currentStep = step;
        _state.MarkRunning(step);
        var running = await RunningManagedAsync(docker, parameters.Network);
        if (running.Count > 0)
        {
            _state.CompleteAlreadyRunning("Контур уже запущен — действий не требуется");
            return true;
        }

        _state.MarkOk(step, "работающих etcdNode нет — старт продолжается");
        return false;
    }

    private async Task CleanupRepeatAsync(ContourCleanup cleanup, string network)
    {
        const string step = StepIds.CleanupRepeat;
        _currentStep = step;
        _state.MarkRunning(step);
        await cleanup.RunAsync(network, CancellationToken.None);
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

    private async Task TlsSettingsAsync(StartupParameters parameters)
    {
        const string step = StepIds.TlsSettings;
        _currentStep = step;
        _state.MarkRunning(step);
        var tls = parameters.TlsMode == StartupTlsMode.Import
            ? _store.Tls
            : Tls.TlsGenerator.Generate();
        if (tls is null)
            throw new ApplicationException(
                "режим TLS Import, но пакет не импортирован — загрузите ZIP");
        if (parameters.TlsMode == StartupTlsMode.Generate)
            _store.SetTls(tls);
        _state.MarkOk(step, $"TLS: {parameters.TlsMode}, N={parameters.NodeCount}");
    }

    private async Task SeedCreateAsync(IStartupDocker docker, StartupParameters parameters)
    {
        const string step = StepIds.SeedCreate;
        _currentStep = step;
        _state.MarkRunning(step);
        var tls = _store.Tls
            ?? throw new ApplicationException("TLS-пакет отсутствует — шаг tls-settings не выполнялся");

        // Временные тома seed'а создаёт панель (удаляет зачистка/seed-remove).
        foreach (var volume in new[] { SeedSpecBuilder.SeedDataVolume, SeedSpecBuilder.SeedSnapshotsVolume })
        {
            var ensured = await docker.EnsureVolumeAsync(volume, CancellationToken.None);
            if (!ensured.IsSuccess)
                throw new ApplicationException($"том {volume}: {ensured.Error!.Message}");
        }

        var spec = SeedSpecBuilder.BuildSpec(parameters, tls);
        var created = await docker.CreateContainerAsync(spec, SeedSpecBuilder.SeedName, CancellationToken.None);
        if (!created.IsSuccess)
            throw new ApplicationException($"создание {SeedSpecBuilder.SeedName}: {created.Error!.Message}");
        var started = await docker.StartContainerAsync(SeedSpecBuilder.SeedName, CancellationToken.None);
        if (!started.IsSuccess)
            throw new ApplicationException($"старт {SeedSpecBuilder.SeedName}: {started.Error!.Message}");
        _state.MarkOk(step, SeedSpecBuilder.SeedName);
    }

    /// <summary>Шаг 7: bootstrap дошёл до доводки состава — появился первый
    /// работающий managed-контейнер (docker-факт, панель API узлов не зовёт).</summary>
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

    /// <summary>Шаг 8: все N managed-узлов Running.</summary>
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

    /// <summary>Шаг 9: штатный self-stop seed'а — контейнер Exited.</summary>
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
            return list.Value.Any(c => string.Equals(c.State, "exited", StringComparison.OrdinalIgnoreCase));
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

    private async Task VerifyAsync(IStartupDocker docker, int nodeCount)
    {
        const string step = StepIds.Verify;
        _currentStep = step;
        _state.MarkRunning(step);
        var network = _network;
        var running = await RunningManagedAsync(docker, network);
        if (running.Count != nodeCount)
            throw new ApplicationException(
                $"проверка не пройдена: работающих etcdNode {running.Count}, ожидается {nodeCount}");
        var seed = await docker.ListContainersAsync(
            ContourCleanup.SeedPrefix, all: true, CancellationToken.None);
        if (!seed.IsSuccess)
            throw new ApplicationException($"проверка seed: {seed.Error!.Message}");
        if (seed.Value.Count > 0)
            throw new ApplicationException("seed-контейнер не удалён после вывода");
        _state.MarkOk(step, $"{nodeCount} работающих etcdNode, seed удалён");
    }

    // ===== Помощники =====

    /// <summary>Работающие managed-контейнеры В СЕТИ параметров (docker-факты:
    /// list running по префиксу + инспект сетей — контур других сетей не считается).</summary>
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

    /// <summary>Поллинг условия: первый опрос немедленный, далее ScanIntervalSec;
    /// дедлайн — ThresholdsNodeBootSec (дефолты канона, новых бюджетов нет).</summary>
    private async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(StartupDefaults.ThresholdsNodeBootSec);
        var poll = TimeSpan.FromSeconds(StartupDefaults.LoopsScanIntervalSec);
        while (true)
        {
            if (await condition())
                return true;
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(poll, ct);
        }
    }
}
