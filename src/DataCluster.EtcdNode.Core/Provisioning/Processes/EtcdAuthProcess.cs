using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Автомат аутентификации etcd и бутстрапа seed
/// (arch/etcdnode/processes/g-etcd-auth.md §2; состояния — enums.md §6,
/// <see cref="EtcdAuthState"/>). Состояния — только в памяти процесса (g §6):
/// после рестарта контейнера состояние вычисляется заново пробой AUTH_PROBE;
/// в etcd новых ключей автомат не пишет. Пароль — только в памяти
/// (<see cref="EtcdCredentialStore"/>), в логи не пишется (10 §8).

/// <remarks>Исполняет КАЖДЫЙ агент при старте (до циклов); seed дополнительно
/// исполняет бутстрап (§4). Движок — <see cref="TickAsync"/> (один проход до
/// стабильного/завершённого состояния) и <see cref="RunAsync"/> (фоновый цикл
/// для Program.cs, задача 6). Пароль принимает <see cref="OfferPassword"/>
/// (обработчик POST /api/etcd/password, задача 3).</remarks>
public sealed class EtcdAuthProcess
{
    // Единственная учётная запись etcd — root/роль root (10 §2; решение 8.4:
    // учётка ДО auth — AuthEnable отвергает без пользователя root с ролью root).
    private const string AccountUser = "root";
    private const string AccountRole = "root";

    // Страховка от бесконечного цикла в пределах одного прохода (автомат ацикличен,
    // кроме повторов по ошибке — они ведут в ожидание, а не в прогресс).
    private const int MaxStepsPerTick = 64;

    private readonly IEtcdGateway _gateway;          // с кредами (операции после аутентификации)
    private readonly IEtcdGateway _probeGateway;     // БЕЗ кредов — пробы (ответ 8.2: проба всегда без кредов)
    private readonly string _endpoint;
    private readonly bool _isSeed;
    private readonly EtcdCredentialStore _store;
    // Интервал фонового цикла RunAsync: проба повторяется и без сигнала пароля
    // (не-seed re-probe, доступность etcd). Такт — Loops.ScanIntervalSec из
    // конфигурации агента (env / /settings/**; новых таймеров нет).
    private readonly Func<TimeSpan> _tickInterval;
    private readonly Func<CancellationToken, Task<Result<SeedMemberCheckResult>>>? _checkMembers;
    private readonly Func<CancellationToken, Task<Result<int>>>? _writeMissing;
    private readonly Action? _onTrustSwitch;
    private readonly DataCluster.EtcdNode.Core.Docker.Drivers.IContainerSelfStop? _selfStop;
    private readonly string? _nodeName;
    private readonly ILogger<EtcdAuthProcess>? _logger;
    private readonly SemaphoreSlim _passwordSignal = new(0, int.MaxValue);

    private readonly object _sync = new();
    private EtcdAuthState _state = EtcdAuthState.EtcdStarting;
    private bool _authWasDisabledAtProbe;   // AUTH_PROBE: auth был выключен (свежий seed)
    private bool _bootstrapPhasesExecuted;  // bootstrap-фазы исполнены в этом запуске (g §2: нет цикла фаз)
    private bool _pendingPassword;          // пароль предложен (OfferPassword), ещё не проверен
    private bool _nonSeedAuthDisabledLogged;// лог «auth выключен вне свежего seed» — один раз на смену состояния
    private bool _gracefulStopDone;         // GRACEFUL_STOP принят — процесс завершён (останов контейнера)
    private bool _trustSwitched;            // доверие API переключено на CA контура (однократно)

    public EtcdAuthProcess(
        IEtcdGateway gateway,
        string endpoint,
        bool isSeed,
        EtcdCredentialStore store,
        Func<TimeSpan> tickInterval,
        Func<CancellationToken, Task<Result<SeedMemberCheckResult>>>? checkMembers = null,
        Func<CancellationToken, Task<Result<int>>>? writeMissing = null,
        Action? onTrustSwitch = null,
        DataCluster.EtcdNode.Core.Docker.Drivers.IContainerSelfStop? selfStop = null,
        string? nodeName = null,
        IEtcdGateway? probeGateway = null,
        ILogger<EtcdAuthProcess>? logger = null)
    {
        _gateway = gateway;
        // Проба (AUTH_PROBE и re-probe ETCD_AUTH_DISABLED) — ВСЕГДА без кредов, даже
        // если стор заполнен (ответ 8.2): проба определяет состояние etcd. Отдельный
        // gateway без кредов; по умолчанию — переданный (вызывающий обязан передать
        // gateway без кредов для не-seed re-probe, иначе проба с токеном исказит состояние).
        _probeGateway = probeGateway ?? gateway;
        _endpoint = endpoint;
        _isSeed = isSeed;
        _store = store;
        _tickInterval = tickInterval;
        _checkMembers = checkMembers;
        _writeMissing = writeMissing;
        _onTrustSwitch = onTrustSwitch;
        _selfStop = selfStop;
        _nodeName = nodeName;
        _logger = logger;
    }

    /// <summary>Текущее состояние автомата.</summary>
    public EtcdAuthState State
    {
        get { lock (_sync) return _state; }
    }

    /// <summary>Цель достигнута: аутентифицирован; для seed — плюс bootstrap-фазы
    /// исполнены в этом запуске. Процесс завершён, агент продолжает штатную работу
    /// (g §1). После завершения повторная аутентификация при поздней auth-ошибке —
    /// на уровне агента: повторный запуск процесса/проба обнаружит включённый auth
    /// (ETCD_AUTH_ENABLED) и ожидание нового пароля (g §2 ETCD_AUTHENTICATED).</summary>
    public bool IsSatisfied
    {
        get
        {
            lock (_sync)
            {
                return _state == EtcdAuthState.EtcdAuthenticated && (!_isSeed || _bootstrapPhasesExecuted);
            }
        }
    }

    /// <summary>GRACEFUL_STOP принят (seed не первичный) — процесс завершён
    /// остановкой контейнера; для RunAsync/TickAsync это терминальное состояние.</summary>
    public bool IsStopped
    {
        get { lock (_sync) return _gracefulStopDone; }
    }

    /// <summary>Приём пароля от обработчика POST /api/etcd/password (задача 3):
    /// кладёт в стор (gateway переключается на креды) и будит процесс.
    /// Возвращает результат <see cref="EtcdCredentialStore.Set"/>: false — уже
    /// установлен другой пароль (без изменения; пароль задаётся один раз, 10 §5/§7),
    /// тогда сигнал процессу не подаётся. ЗНАЧЕНИЕ пароля не логируется (10 §8).
    /// Пустая строка игнорируется (400 — забота обработчика).</summary>
    public bool OfferPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
            return false;

        if (!_store.Set(AccountUser, password))
        {
            _logger?.LogInformation(
                "etcd auth: пароль отклонён — уже установлен другой (без изменения)");
            return false;
        }

        lock (_sync)
        {
            _pendingPassword = true;
        }

        _passwordSignal.Release();
        _logger?.LogInformation("etcd auth: пароль предложен (значение не логируется)");
        return true;
    }

    /// <summary>Один проход автомата: переходы состояний до стабильного
    /// (ожидание внешнего события: пароль/доступность etcd/отказ) или завершённого
    /// состояния. Вызывается циклом (RunAsync) или напрямую в тестах.</summary>
    public async Task TickAsync(CancellationToken ct)
    {
        for (var step = 0; step < MaxStepsPerTick; step++)
        {
            ct.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (_gracefulStopDone || (_state == EtcdAuthState.EtcdAuthenticated && (!_isSeed || _bootstrapPhasesExecuted)))
                    return; // завершено / остановлено
            }

            var progressed = await StepAsync(ct);
            if (!progressed)
                return; // стабильное состояние — ждём внешнего события
        }
    }

    /// <summary>Фоновый цикл (Program.cs, задача 6): TickAsync до завершения; в
    /// стабильном состоянии — ожидание сигнала пароля или интервала пробы.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await TickAsync(ct);
            lock (_sync)
            {
                if (_gracefulStopDone || (_state == EtcdAuthState.EtcdAuthenticated && (!_isSeed || _bootstrapPhasesExecuted)))
                    return;
            }

            // Ожидание внешнего события: новый пароль либо интервал такта (re-probe /
            // доступность etcd). Такт — Loops.ScanIntervalSec из конфигурации агента.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_tickInterval());
            try
            {
                await _passwordSignal.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                // Истёк интервал пробы или отмена — вернуться к TickAsync.
            }
        }
    }

    // Один переход состояния: true — перешли в другое исполнимое состояние
    // (продолжить проход), false — стабильное состояние (ожидание) или терминал.
    private async Task<bool> StepAsync(CancellationToken ct)
    {
        EtcdAuthState state;
        lock (_sync) state = _state;

        return state switch
        {
            EtcdAuthState.EtcdStarting => await StepStartingAsync(ct),
            EtcdAuthState.AuthProbe => await StepAuthProbeAsync(ct),
            EtcdAuthState.EtcdAuthDisabled => await StepAuthDisabledAsync(ct),
            EtcdAuthState.EtcdAuthEnabled => await StepAuthEnabledAsync(ct),
            EtcdAuthState.EtcdAuthVerifying => await StepAuthVerifyingAsync(ct),
            EtcdAuthState.EtcdAuthenticated => await StepAuthenticatedAsync(ct),
            EtcdAuthState.EtcdAuthRejected => await StepAuthRejectedAsync(ct),
            EtcdAuthState.MemberCheck => await StepMemberCheckAsync(ct),
            EtcdAuthState.BootstrapAuth => await StepBootstrapAuthAsync(ct),
            EtcdAuthState.BootstrapWrite => await StepBootstrapWriteAsync(ct),
            EtcdAuthState.GracefulStop => await StepGracefulStopAsync(ct),
            _ => false,
        };
    }

    // ETCD_STARTING: ожидание доступности локального etcd; проверка повторяется.
    // Локальный etcd доступен (любой ответ, включая auth-ошибку) → AUTH_PROBE.
    private async Task<bool> StepStartingAsync(CancellationToken ct)
    {
        var range = await _probeGateway.RangeAsync(_endpoint, "/etcd/", ct);
        if (range.IsSuccess || range.Error is EtcdHttpException)
        {
            SetState(EtcdAuthState.AuthProbe);
            return true;
        }

        // Сетевой отказ — etcd ещё не доступен; остаёмся в ETCD_STARTING.
        return false;
    }

    // AUTH_PROBE: range БЕЗ кредов (даже если стор заполнен — ответ 8.2).
    // Успех (auth выключен) → ETCD_AUTH_DISABLED; auth-ошибка → ETCD_AUTH_ENABLED.
    private async Task<bool> StepAuthProbeAsync(CancellationToken ct)
    {
        var range = await _probeGateway.RangeAsync(_endpoint, "/etcd/", ct);
        if (range.IsSuccess)
        {
            lock (_sync) _authWasDisabledAtProbe = true;
            Log("проба auth: range без кредов успешен — auth выключен");
            SetState(EtcdAuthState.EtcdAuthDisabled);
            return true;
        }

        if (range.Error is EtcdHttpException { IsAuthError: true })
        {
            lock (_sync) _authWasDisabledAtProbe = false;
            Log("проба auth: auth-ошибка — auth включён");
            EnterAuthEnabled();
            return true;
        }

        // Прочая ошибка (сеть/флейп) — остаёмся в AUTH_PROBE, повтор на следующем такте.
        return false;
    }

    // ETCD_AUTH_DISABLED: seed + пароль → ETCD_AUTH_VERIFYING; non-seed — повторная
    // проба на следующем такте (g §2): range без кредов; auth-ошибка →
    // ETCD_AUTH_ENABLED, иначе лог «auth выключен вне свежего seed» (один раз на
    // смену состояния) и остаёмся. Пароль, предложенный до повторной пробы, не
    // теряется (_pendingPassword): на переходе в ETCD_AUTH_ENABLED проверка сразу.
    private async Task<bool> StepAuthDisabledAsync(CancellationToken ct)
    {
        if (_isSeed)
        {
            if (ConsumePendingPassword())
            {
                SetState(EtcdAuthState.EtcdAuthVerifying);
                return true;
            }

            return false; // seed без пароля — ожидание
        }

        // non-seed: повторная проба (auth могли включить параллельно — ответ 8.2).
        var range = await _probeGateway.RangeAsync(_endpoint, "/etcd/", ct);
        if (range.Error is EtcdHttpException { IsAuthError: true })
        {
            lock (_sync) _authWasDisabledAtProbe = false;
            Log("re-probe: auth включён параллельно — ETCD_AUTH_ENABLED");
            EnterAuthEnabled();
            return true;
        }

        if (range.IsSuccess)
        {
            bool logged;
            lock (_sync) logged = _nonSeedAuthDisabledLogged;
            if (!logged)
            {
                lock (_sync) _nonSeedAuthDisabledLogged = true;
                Log("auth выключен вне свежего seed — ожидание повторной пробы");
            }
        }

        return false; // auth ещё выключен или сеть — остаёмся, повтор на следующем такте
    }

    // ETCD_AUTH_ENABLED: auth включён, пароля в памяти нет — ожидание пароля.
    // Пароль получен → ETCD_AUTH_VERIFYING.
    private async Task<bool> StepAuthEnabledAsync(CancellationToken ct)
    {
        if (ConsumePendingPassword())
        {
            SetState(EtcdAuthState.EtcdAuthVerifying);
            return true;
        }

        return false; // ожидание пароля
    }

    // ETCD_AUTH_VERIFYING: проверка аутентифицированным запросом (gateway с
    // кредами). Успех → ETCD_AUTHENTICATED; auth-ошибка → ETCD_AUTH_REJECTED;
    // transient — остаёмся.
    private async Task<bool> StepAuthVerifyingAsync(CancellationToken ct)
    {
        var range = await _gateway.RangeAsync(_endpoint, "/etcd/", ct);
        if (range.IsSuccess)
        {
            Log("креды приняты — аутентифицирован");
            SetState(EtcdAuthState.EtcdAuthenticated);
            return true;
        }

        if (range.Error is EtcdHttpException { IsAuthError: true })
        {
            Log("etcd отверг пароль — ETCD_AUTH_REJECTED (значение пароля не логируется)");
            SetState(EtcdAuthState.EtcdAuthRejected);
            return true;
        }

        return false; // transient — остаёмся в ETCD_AUTH_VERIFYING
    }

    // ETCD_AUTHENTICATED: штатная работа. seed + bootstrap-фазы ещё не исполнялись
    // в этом запуске → MEMBER_CHECK; иначе (seed с исполненными фазами / non-seed) —
    // процесс завершён (IsSatisfied).
    private async Task<bool> StepAuthenticatedAsync(CancellationToken ct)
    {
        bool bootstrapDone;
        lock (_sync) bootstrapDone = _bootstrapPhasesExecuted;

        if (_isSeed && !bootstrapDone)
        {
            SetState(EtcdAuthState.MemberCheck);
            return true;
        }

        return false; // завершено (IsSatisfied)
    }

    // ETCD_AUTH_REJECTED: ожидание пароля. Пароль задаётся один раз (10 §5/§7):
    // повторить можно только тот же (сохранённый) пароль — проверяется сохранённый
    // (другой отвергается стором, OfferPassword возвращает false и не ставит
    // _pendingPassword); иначе остаёмся.
    private async Task<bool> StepAuthRejectedAsync(CancellationToken ct)
    {
        if (ConsumePendingPassword())
        {
            SetState(EtcdAuthState.EtcdAuthVerifying);
            return true;
        }

        return false; // ожидание пароля
    }

    // MEMBER_CHECK (seed): чтение member list ДО любых записей. Другие члены есть
    // → GRACEFUL_STOP; seed один и auth был выключен → BOOTSTRAP_AUTH; seed один,
    // auth уже включён → BOOTSTRAP_WRITE (WriteMissingAsync идемпотентна — txn;
    // если ключи уже записаны, запись 0 ключей и завершение); etcd нечитаем —
    // остаёмся.
    private async Task<bool> StepMemberCheckAsync(CancellationToken ct)
    {
        if (_checkMembers is null)
        {
            Log("MEMBER_CHECK: фаза member check не задана (не seed-конфигурация)");
            return false;
        }

        var check = await _checkMembers(ct);
        if (!check.IsSuccess)
            return false; // etcd нечитаем — остаёмся в MEMBER_CHECK

        if (check.Value.OthersPresent)
        {
            Log("member check: другие члены в списке — GRACEFUL_STOP (ничего не пишется)");
            SetState(EtcdAuthState.GracefulStop);
            return true;
        }

        bool authWasDisabled;
        lock (_sync) authWasDisabled = _authWasDisabledAtProbe;

        if (authWasDisabled)
        {
            Log("member check: seed один, auth был выключен — BOOTSTRAP_AUTH");
            SetState(EtcdAuthState.BootstrapAuth);
        }
        else
        {
            Log("member check: seed один, auth включён — BOOTSTRAP_WRITE (идемпотентно)");
            SetState(EtcdAuthState.BootstrapWrite);
        }

        return true;
    }

    // BOOTSTRAP_AUTH (seed): создать учётку root (пароль оператора), выдать роль
    // root, включить auth (учётка ДО auth — 10 §6, решение 8.4), переключить
    // клиента на креды. Успех → BOOTSTRAP_WRITE; ошибка — ожидание (повтор).
    // Идемпотентно: повторные user/add, grant, enable — успех (10 §6).
    private async Task<bool> StepBootstrapAuthAsync(CancellationToken ct)
    {
        if (!_store.TryGet(out _, out var password))
            return false; // пароля нет — ожидание (BOOTSTRAP_AUTH повторяется с паролем)

        var add = await _gateway.AuthUserAddAsync(_endpoint, AccountUser, password, ct);
        if (!add.IsSuccess)
        {
            Log($"BOOTSTRAP_AUTH: user/add не выполнен: {add.Error?.Message}");
            return false; // ошибка — ожидание (повтор на следующем такте)
        }

        var grant = await _gateway.AuthUserGrantRoleAsync(_endpoint, AccountUser, AccountRole, ct);
        if (!grant.IsSuccess)
        {
            Log($"BOOTSTRAP_AUTH: grant роли не выполнен: {grant.Error?.Message}");
            return false;
        }

        var enable = await _gateway.AuthEnableAsync(_endpoint, ct);
        if (!enable.IsSuccess)
        {
            Log($"BOOTSTRAP_AUTH: auth enable не выполнен: {enable.Error?.Message}");
            return false;
        }

        // Переключение клиента на креды: стор уже содержит пароль (OfferPassword);
        // Set идемпотентен при том же значении (10 §6).
        _store.Set(AccountUser, password);
        Log("BOOTSTRAP_AUTH: учётка root создана, auth включён, клиент на кредах");
        SetState(EtcdAuthState.BootstrapWrite);
        return true;
    }

    // BOOTSTRAP_WRITE (seed): запись ТОЛЬКО отсутствующих ключей
    // (WriteMissingAsync — идемпотентна, txn). После записей (успешно или частично)
    // — отметка «bootstrap-фазы исполнены», OnTrustSwitch (переключение доверия API
    // с временного CA на CA контура) и ETCD_AUTHENTICATED; ошибка — остаёмся.
    private async Task<bool> StepBootstrapWriteAsync(CancellationToken ct)
    {
        if (_writeMissing is null)
        {
            Log("BOOTSTRAP_WRITE: фаза записи ключей не задана (не seed-конфигурация)");
            return false;
        }

        var written = await _writeMissing(ct);
        if (!written.IsSuccess)
        {
            Log($"BOOTSTRAP_WRITE: запись ключей не выполнена: {written.Error?.Message}");
            return false; // ошибка — остаёмся в BOOTSTRAP_WRITE (повтор доводит)
        }

        lock (_sync) _bootstrapPhasesExecuted = true;
        SwitchTrustToContour();
        Log($"BOOTSTRAP_WRITE: записано ключей: {written.Value}; доверие API переключено на CA контура");
        SetState(EtcdAuthState.EtcdAuthenticated);
        return true;
    }

    // Переход в ETCD_AUTH_ENABLED (auth включён). Seed с сохранёнными данными
    // etcd: auth уже включён — фаза бутстрапа (временный CA + CN seed) закончилась,
    // доверие API переключается на CA контура немедленно, не дожидаясь
    // BOOTSTRAP_WRITE (10 §4 п.5, 09 §4): после переключения принимается только
    // CA контура + CN etcdnode.
    private void EnterAuthEnabled()
    {
        if (_isSeed)
            SwitchTrustToContour();
        SetState(EtcdAuthState.EtcdAuthEnabled);
    }

    // Однократное переключение доверия API на CA контура (09 §4 «после
    // бутстрапа временный CA больше не принимается»): по обнаружении уже
    // включённого auth у seed либо после BOOTSTRAP_WRITE.
    private void SwitchTrustToContour()
    {
        lock (_sync)
        {
            if (_trustSwitched)
                return;
            _trustSwitched = true;
        }

        _onTrustSwitch?.Invoke();
    }

    // GRACEFUL_STOP (seed не первичный): штатная остановка своего контейнера через
    // docker API; НЕ пишется ничего. Останов принят → процесс завершён; ошибка —
    // остаёмся.
    private async Task<bool> StepGracefulStopAsync(CancellationToken ct)
    {
        if (_selfStop is { } stop && _nodeName is { Length: > 0 } name)
        {
            var stopped = await stop.StopSelfAsync(name, ct);
            if (stopped.IsSuccess)
            {
                lock (_sync) _gracefulStopDone = true;
                Log("GRACEFUL_STOP: останов контейнера принят — процесс завершён");
                return false;
            }

            Log($"GRACEFUL_STOP: останов не выполнен: {stopped.Error?.Message}");
            return false; // ошибка — остаёмся в GRACEFUL_STOP
        }

        // Self-stop недоступен (нет docker-доступа) — останов не выполняем;
        // решение о выводе остаётся за вызывающим контуром/панелью.
        return false;
    }

    // Потребить предложенный пароль (одноразово): true если пароль предложен и не
    // проверен. Сброс — при переходе в ETCD_AUTH_VERIFYING (проверка исполняется).
    private bool ConsumePendingPassword()
    {
        lock (_sync)
        {
            if (!_pendingPassword)
                return false;
            _pendingPassword = false;
            return true;
        }
    }

    private void SetState(EtcdAuthState next)
    {
        lock (_sync)
        {
            _state = next;
            // Лог «auth выключен вне свежего seed» — один раз на смену состояния:
            // при выходе из ETCD_AUTH_DISABLED сбрасываем флаг.
            if (next != EtcdAuthState.EtcdAuthDisabled)
                _nonSeedAuthDisabledLogged = false;
        }
    }

    private void Log(string message) => _logger?.LogInformation("etcd auth: {Message}", message);
}
