using DataCluster.StartupPanel.Core.Docker;

namespace DataCluster.StartupPanel.Core.State;

/// <summary>Состояния прогона старта (arch/startup-panel/03-startup-process.md §1).</summary>
public enum StartupRunStatus
{
    /// <summary>Прогона нет (старт панели или ожидание нового запуска).</summary>
    Idle,

    /// <summary>Прогон исполняется.</summary>
    Running,

    /// <summary>Все шаги закрыты — контур работает.</summary>
    Completed,

    /// <summary>Шаг упал, зачистка выполнена; повторный старт возможен.</summary>
    Failed,
}

/// <summary>Состояние шага (arch/startup-panel/03-startup-process.md §2).</summary>
public enum StartupStepState
{
    /// <summary>Шаг ещё не начат.</summary>
    Pending,

    /// <summary>Шаг исполняется (включая поллинг-ожидание).</summary>
    Running,

    /// <summary>Docker-факт завершения достигнут.</summary>
    Ok,

    /// <summary>Ошибка или истёкший дедлайн; detail — причина.</summary>
    Failed,
}

/// <summary>Доска одного шага (потокобезопасно — обновляется фоновым прогоном).</summary>
public sealed record StartupStepView(string Id, string Title, StartupStepState State, string Detail);

/// <summary>Состояние прогона + доска 13 шагов (arch/startup-panel/03-startup-process.md).
/// Потокобезопасно: оркестратор обновляет из фонового потока, API читает для
/// `GET /api/state`.</summary>
public sealed class StartupRunState
{
    private readonly object _gate = new();
    private readonly Dictionary<string, (StartupStepState State, string Detail)> _steps = new();

    public StartupRunStatus Run { get; private set; } = StartupRunStatus.Idle;
    public long? StartedAtUnix { get; private set; }
    public long? FinishedAtUnix { get; private set; }
    public string? LastError { get; private set; }
    private ContourIdentity? _identity;

    /// <summary>Идентификация контура последнего успешного прогона
    /// (arch/startup-panel/03-startup-process.md §6); null — контур не запускался.</summary>
    public ContourIdentity? Identity
    {
        get
        {
            lock (_gate)
                return _identity;
        }
    }

    /// <summary>Зафиксировать идентификатор установки, сеть и подключение контура.</summary>
    public void SetIdentity(ContourIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        lock (_gate)
            _identity = identity;
    }

    public StartupRunState()
    {
        foreach (var id in StepIds.All)
            _steps[id] = (StartupStepState.Pending, string.Empty);
    }

    /// <summary>Снимок для `GET /api/state` (шаги в каноническом порядке).</summary>
    public (StartupRunStatus Run, long? StartedAtUnix, long? FinishedAtUnix, string? LastError,
        IReadOnlyList<StartupStepView> Steps) Snapshot()
    {
        lock (_gate)
        {
            var steps = StepIds.All
                .Select(id => new StartupStepView(id, StepIds.Title(id), _steps[id].State, _steps[id].Detail))
                .ToList();
            return (Run, StartedAtUnix, FinishedAtUnix, LastError, steps);
        }
    }

    /// <summary>Начать новый прогон (все шаги — Pending).</summary>
    public void BeginRun()
    {
        lock (_gate)
        {
            Run = StartupRunStatus.Running;
            StartedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            FinishedAtUnix = null;
            LastError = null;
            _identity = null;
            foreach (var id in StepIds.All)
                _steps[id] = (StartupStepState.Pending, string.Empty);
        }
    }

    /// <summary>Сбросить в исходное состояние Idle (используется в тестах).</summary>
    public void ResetToIdle()
    {
        lock (_gate)
        {
            Run = StartupRunStatus.Idle;
            StartedAtUnix = null;
            FinishedAtUnix = null;
            LastError = null;
            _identity = null;
            foreach (var id in StepIds.All)
                _steps[id] = (StartupStepState.Pending, string.Empty);
        }
    }

    public void MarkRunning(string stepId, string detail = "")
    {
        lock (_gate)
        {
            _steps[stepId] = (StartupStepState.Running, detail);
        }
    }

    public void MarkOk(string stepId, string detail = "")
    {
        lock (_gate)
        {
            _steps[stepId] = (StartupStepState.Ok, detail);
        }
    }

    public void MarkFailed(string stepId, string detail)
    {
        lock (_gate)
        {
            _steps[stepId] = (StartupStepState.Failed, detail);
            Run = StartupRunStatus.Failed;
            FinishedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            LastError = detail;
        }
    }

    /// <summary>Успешное завершение прогона.</summary>
    public void MarkCompleted()
    {
        lock (_gate)
        {
            Run = StartupRunStatus.Completed;
            FinishedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }

    /// <summary>Завершить шаг «уже запущено»: прогон сразу Completed.</summary>
    public void CompleteAlreadyRunning(string detail)
    {
        MarkOk(StepIds.AlreadyRunning, detail);
        MarkCompleted();
    }
}
