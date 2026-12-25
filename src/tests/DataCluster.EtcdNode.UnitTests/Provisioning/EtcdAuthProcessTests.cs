using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using FluentAssertions;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Автомат аутентификации etcd и бутстрапа seed
// (arch/etcdnode/processes/g-etcd-auth.md §2; состояния — enums.md §6).
// Ключевые инварианты: состояния только в памяти; AUTH_PROBE всегда БЕЗ кредов,
// даже при заполненном сторе (ответ 8.2); учётка root предшествует auth
// (10-etcd-auth.md §6, решение 8.4); пароль никогда не логируется (10 §8);
// нет цикла bootstrap-фаз (отметка «исполнены в этом запуске» — в BOOTSTRAP_WRITE).
public class EtcdAuthProcessTests
{
    // Такт автомата — из конфигурации (Loops.ScanIntervalSec); юнит-тестам
    // TickAsync/RunAsync достаточно положительного интервала.
    private static readonly Func<TimeSpan> Tick = () => TimeSpan.FromSeconds(1);

    private const string Endpoint = "http://localhost:2379";
    private const long CreatedUnix = 1756500000;
    private const string CertJson =
        """{"cert_pem":"C","key_pem":"K","client_ca_pem":"CA","updated_unix":1,"updated_by":"etcdnode-seed"}""";

    private sealed class RecordingSelfStop : IContainerSelfStop
    {
        public List<string> Calls { get; } = [];
        public Func<string, Result> Result { get; set; } = _ => DataCluster.Shared.Core.Result.Success();
        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
        {
            Calls.Add(nodeName);
            return Task.FromResult(Result(nodeName));
        }
    }

    private static EtcdMember Seed() => new(1, "etcd-seed", ["http://etcd-seed:2380"], [], false);
    private static EtcdMember Managed() => new(2, "etcd-node-00a3-7f3c9a21b4e60d58", ["http://etcd-node-00a3-7f3c9a21b4e60d58:2380"], [], false);

    private static IReadOnlyDictionary<string, string> Settings() => new Dictionary<string, string>
    {
        [SettingsKeys.ThresholdsNodeBootSec] = "100",
        [SettingsKeys.DockerNetwork] = "contour",
    };

    // Auth-ошибка etcd (СИГНАЛ AUTH_PROBE): запрос без токена при включённом auth
    // — фактический текст etcd v3.5.21 (EtcdHttpException.IsAuthError).
    private static Result<IReadOnlyList<Kv>> AuthError()
        => Result<IReadOnlyList<Kv>>.Failed(
            new EtcdHttpException(Endpoint, 401, "etcdserver: user name is empty"));

    // Ответ learner'а etcd v3.5.21 на клиентский KV-RPC (managed до promote —
    // learner, arch/etcdnode/05-membership.md §2): НЕ auth-ошибка.
    private static Result<IReadOnlyList<Kv>> LearnerError()
        => Result<IReadOnlyList<Kv>>.Failed(
            new EtcdHttpException(Endpoint, 503,
                "{\"error\":\"etcdserver: rpc not supported for learner\",\"code\":14}"));

    // --- Задача 2, п.12: seed-ветка ЦЕЛИКОМ (g §2: STARTING→PROBE→DISABLED→
    // VERIFYING→AUTHENTICATED→MEMBER_CHECK→BOOTSTRAP_AUTH→BOOTSTRAP_WRITE→
    // AUTHENTICATED, процесс завершён). ---
    [Fact]
    public async Task Seed_FullBootstrap_WritesKeys_EnablesAuth_AsRoot_Satisfies()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway { Members = [Seed()] };
        var store = new EtcdCredentialStore();
        var trustSwitched = false;
        var seedBootstrap = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), CertJson, declaredNodes: 1, CreatedUnix);
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: true, store, tickInterval: Tick,
            checkMembers: seedBootstrap.CheckMembersAsync,
            writeMissing: seedBootstrap.WriteMissingAsync,
            onTrustSwitch: () => trustSwitched = true,
            probeGateway: gateway);

        process.OfferPassword("operator-password");
        await process.TickAsync(ct);

        process.State.Should().Be(EtcdAuthState.EtcdAuthenticated);
        process.IsSatisfied.Should().BeTrue();
        // Учётка root предшествует auth (решение 8.4): user/add(root) → grant(root,root) → enable.
        gateway.UserAddCalls.Should().Equal("root");
        gateway.GrantCalls.Should().Equal(("root", "root"));
        gateway.EnableCalls.Should().Be(1);
        trustSwitched.Should().BeTrue();
        // Записаны только ОТСУТСТВУЮЩИЕ ключи: settings, API-серт, декларация.
        gateway.Store.ContainsKey(SettingsKeys.ThresholdsNodeBootSec).Should().BeTrue();
        gateway.Store.ContainsKey(SettingsKeys.DockerNetwork).Should().BeTrue();
        gateway.Store.ContainsKey(EtcdDomainKeys.CertKey).Should().BeTrue();
        gateway.Store.ContainsKey(EtcdDomainKeys.ConfigKey).Should().BeTrue();
    }

    // --- non-seed: auth включён (проба — auth-ошибка) → ожидание пароля →
    // аутентификация → процесс завершён (g §2 ETCD_AUTH_ENABLED). ---
    [Fact]
    public async Task NonSeed_AuthEnabled_AfterPassword_BecomesAuthenticated()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway
        {
            Members = [Managed()],
            RangeOverride = _ => AuthError(),
        };
        var store = new EtcdCredentialStore();
        var process = new EtcdAuthProcess(gateway, Endpoint, isSeed: false, store, tickInterval: Tick, probeGateway: gateway);

        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthEnabled);
        process.IsSatisfied.Should().BeFalse();

        // Пароль от лидера → проверка аутентифицированным запросом → успех.
        gateway.RangeOverride = null;
        process.OfferPassword("leader-password");
        await process.TickAsync(ct);

        process.State.Should().Be(EtcdAuthState.EtcdAuthenticated);
        process.IsSatisfied.Should().BeTrue();
    }

    // --- non-seed, managed до promote (learner): проба получает 503 «rpc not
    // supported for learner» — не auth-ошибка: AUTH_PROBE остаётся, не падает;
    // предложенный в этот период пароль сохраняется (стор + _pendingPassword) и
    // после promote (voter) проверяется: auth-ошибка пробы → ETCD_AUTH_ENABLED →
    // ETCD_AUTH_VERIFYING → ETCD_AUTHENTICATED (g §2, §5; 05-membership.md §2). ---
    [Fact]
    public async Task NonSeed_Learner503_StaysAuthProbe_KeepsPendingPassword_ThenAuthenticatesAfterPromote()
    {
        var ct = TestContext.Current.CancellationToken;
        var probeGateway = new FakeAuthGateway
        {
            Members = [Managed()],
            RangeOverride = _ => LearnerError(), // до promote — learner
        };
        var gateway = new FakeAuthGateway { Members = [Managed()] }; // с кредами: range успешен
        var store = new EtcdCredentialStore();
        var logger = new CapturingLogger<EtcdAuthProcess>();
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: false, store, tickInterval: Tick, probeGateway: probeGateway, logger: logger);

        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.AuthProbe, "learner-503 — не auth-ошибка, остаёмся в AUTH_PROBE");
        gateway.RangeCalls.Should().Be(0, "проверка кредов не идёт, пока узел learner");

        // Лидер выдал пароль, пока узел ещё learner: пароль не теряется.
        process.OfferPassword("leader-password");
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.AuthProbe, "learner всё ещё отвергает KV-RPC");
        store.TryGet(out _, out var stored).Should().BeTrue("пароль сохранён в сторе и не потерян");
        stored.Should().Be("leader-password");
        gateway.RangeCalls.Should().Be(0);

        // Promote: узел стал voter'ом, auth включён → проба получает auth-ошибку;
        // отложенный пароль сразу идёт на проверку аутентифицированным gateway.
        probeGateway.RangeOverride = _ => AuthError();
        await process.TickAsync(ct);

        process.State.Should().Be(EtcdAuthState.EtcdAuthenticated);
        process.IsSatisfied.Should().BeTrue();
        gateway.RangeCalls.Should().BeGreaterThanOrEqualTo(1, "после promote пароль проверен аутентифицированным range");
        logger.Messages.Should().NotContain(m => m.Contains("leader-password"), "пароль не логируется");
    }

    // --- non-seed: auth выключен вне свежего seed → повторная проба на следующем
    // такте; auth включён параллельно → ETCD_AUTH_ENABLED (гонка «агент стартовал
    // до auth», ответ 8.2). Лог «auth выключен вне свежего seed» — один раз. ---
    [Fact]
    public async Task NonSeed_AuthDisabled_ReProbesUntilAuthEnabled_LogsOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway { Members = [Managed()] }; // range успешен (auth выключен)
        var store = new EtcdCredentialStore();
        var logger = new CapturingLogger<EtcdAuthProcess>();
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: false, store, tickInterval: Tick, probeGateway: gateway, logger: logger);

        // Проба: range успешен → ETCD_AUTH_DISABLED; non-seed re-probe → auth ещё
        // выключен → лог (один раз) и остаёмся.
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthDisabled);
        logger.Messages.Count(m => m.Contains("auth выключен вне свежего seed")).Should().Be(1);

        // Повторный тик: auth ещё выключен → остаёмся; лог НЕ повторяется.
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthDisabled);
        logger.Messages.Count(m => m.Contains("auth выключен вне свежего seed")).Should().Be(1);

        // Auth включён параллельно: re-probe → auth-ошибка → ETCD_AUTH_ENABLED.
        gateway.RangeOverride = _ => AuthError();
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthEnabled);
    }

    // --- Задача 2, п.12: GRACEFUL_STOP без записей (seed не первичный: другой
    // член в member list → останов контейнера, НИЧЕГО не пишется). ---
    [Fact]
    public async Task Seed_OtherMembersPresent_GracefulStopWithoutWrites()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway { Members = [Seed(), Managed()] };
        var store = new EtcdCredentialStore();
        var selfStop = new RecordingSelfStop();
        var seedBootstrap = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), CertJson, declaredNodes: 1, CreatedUnix);
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: true, store, tickInterval: Tick,
            checkMembers: seedBootstrap.CheckMembersAsync,
            writeMissing: seedBootstrap.WriteMissingAsync,
            selfStop: selfStop, nodeName: "etcd-seed",
            probeGateway: gateway);

        process.OfferPassword("operator-password");
        await process.TickAsync(ct);

        process.State.Should().Be(EtcdAuthState.GracefulStop);
        process.IsStopped.Should().BeTrue();
        selfStop.Calls.Should().Contain("etcd-seed");
        // НИЧЕГО не записано (g §2 GRACEFUL_STOP: «ничего не пишется»).
        gateway.Store.Should().BeEmpty();
        gateway.EnableCalls.Should().Be(0);
    }

    // --- Задача 2/ревью N4: отвергнутый пароль → ожидание; пароль задаётся один
    // раз (10 §5/§7): замена отвергается (Store.Set false → пароль не меняется,
    // pending не ставится, проверка не запускается), повтор того же пароля
    // проверяет сохранённое значение (g §2 ETCD_AUTH_REJECTED). ---
    [Fact]
    public async Task RejectedPassword_Waits_AndRetriesStoredPasswordOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new EtcdCredentialStore();
        string? verifiedPassword = null;
        var gateway = new FakeAuthGateway
        {
            Members = [Managed()],
            // Проверка аутентифицированным gateway идёт с паролем из стора:
            // фиксируем фактическое значение, уходящее в проверку.
            RangeOverride = _ =>
            {
                store.TryGet(out _, out var stored);
                verifiedPassword = stored;
                return stored == "right-password"
                    ? Result<IReadOnlyList<Kv>>.Success(new List<Kv>())
                    : AuthError();
            },
        };
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: false, store, tickInterval: Tick, probeGateway: gateway);

        process.OfferPassword("wrong-password").Should().BeTrue();
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthRejected);
        verifiedPassword.Should().Be("wrong-password", "проверено фактически сохранённое значение");

        // Ожидание: без нового предложения состояние стабильно (не циклится).
        var rangeCallsBefore = gateway.RangeCalls;
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthRejected);
        gateway.RangeCalls.Should().Be(rangeCallsBefore); // без нового пароля — без запросов

        // Замена пароля отвергается: стор не меняется, pending не ставится,
        // процесс не выходит на проверку.
        process.OfferPassword("another-password").Should().BeFalse();
        store.TryGet(out _, out var storedAfterRefusal).Should().BeTrue();
        storedAfterRefusal.Should().Be("wrong-password");
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthRejected);
        gateway.RangeCalls.Should().Be(rangeCallsBefore, "отказ замены не ставит _pendingPassword");
        verifiedPassword.Should().Be("wrong-password");

        // Повтор того же пароля может быть предложен — проверяется сохранённый
        // (а не «новый»): в проверку уходит прежнее значение.
        process.OfferPassword("wrong-password").Should().BeTrue();
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthRejected);
        gateway.RangeCalls.Should().BeGreaterThan(rangeCallsBefore);
        verifiedPassword.Should().Be("wrong-password", "проверяется сохранённый пароль, а не другой");
    }

    // --- Ревью N1: seed с сохранёнными данными etcd, auth уже включён —
    // AUTH_PROBE → ETCD_AUTH_ENABLED немедленно переключает доверие API на CA
    // контура (не дожидаясь BOOTSTRAP_WRITE и пароля). ---
    [Fact]
    public async Task Seed_AuthAlreadyEnabled_SwitchesTrustImmediately()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway
        {
            Members = [Seed()],
            RangeOverride = _ => AuthError(),
        };
        var store = new EtcdCredentialStore();
        var trustSwitches = 0;
        var seedBootstrap = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), CertJson, declaredNodes: 1, CreatedUnix);
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: true, store, tickInterval: Tick,
            checkMembers: seedBootstrap.CheckMembersAsync,
            writeMissing: seedBootstrap.WriteMissingAsync,
            onTrustSwitch: () => trustSwitches++,
            probeGateway: gateway);

        await process.TickAsync(ct);

        process.State.Should().Be(EtcdAuthState.EtcdAuthEnabled);
        trustSwitches.Should().Be(1, "seed с уже включённым auth переключает доверие немедленно");
        gateway.Store.Should().BeEmpty("до пароля и проверки кредов записей нет");
        process.IsSatisfied.Should().BeFalse();
    }

    // --- Ревью N1: non-seed слот доверия не трогает (временного CA у него нет). ---
    [Fact]
    public async Task NonSeed_AuthEnabled_DoesNotSwitchTrust()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway
        {
            Members = [Managed()],
            RangeOverride = _ => AuthError(),
        };
        var store = new EtcdCredentialStore();
        var trustSwitches = 0;
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: false, store, tickInterval: Tick,
            onTrustSwitch: () => trustSwitches++, probeGateway: gateway);

        await process.TickAsync(ct);

        process.State.Should().Be(EtcdAuthState.EtcdAuthEnabled);
        trustSwitches.Should().Be(0);
    }

    // --- Задача 2, п.12: идемпотентность повторного BootstrapAuth (первый enable
    // падает — повтор: user/add и grant идемпотентны, enable succeeds →
    // BOOTSTRAP_WRITE; g §2 BOOTSTRAP_AUTH «ошибка — ожидание»). ---
    [Fact]
    public async Task BootstrapAuth_RetryAfterEnableFailure_CompletesIdempotently()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway { Members = [Seed()] };
        var store = new EtcdCredentialStore();
        var enableCalls = 0;
        gateway.AuthOpFunc = op =>
        {
            if (op == "enable")
            {
                enableCalls++;
                // Первый enable — отказ etcd; повтор — успех (идемпотентно, 10 §6).
                return enableCalls == 1
                    ? Result.Failed(new ApplicationException("etcd: temporary failure"))
                    : Result.Success();
            }

            return Result.Success(); // user/add, grant — успех (повтор идемпотентен)
        };
        var seedBootstrap = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), CertJson, declaredNodes: 1, CreatedUnix);
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: true, store, tickInterval: Tick,
            checkMembers: seedBootstrap.CheckMembersAsync,
            writeMissing: seedBootstrap.WriteMissingAsync,
            probeGateway: gateway);

        process.OfferPassword("operator-password");
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.BootstrapAuth); // enable упал — ожидание

        await process.TickAsync(ct); // повтор: enable succeeds → BOOTSTRAP_WRITE → завершено
        process.State.Should().Be(EtcdAuthState.EtcdAuthenticated);
        process.IsSatisfied.Should().BeTrue();
        gateway.EnableCalls.Should().Be(2);
        gateway.UserAddCalls.Should().Equal("root", "root"); // повтор user/add идемпотентен
    }

    // --- Задача 2, п.12: НЕТ цикла bootstrap-фаз: после отметки «исполнены в этом
    // запуске» (BOOTSTRAP_WRITE) повторный ETCD_AUTHENTICATED для seed завершает
    // процесс и НЕ возвращается в MEMBER_CHECK (g §2). ---
    [Fact]
    public async Task Seed_AfterBootstrapCompletion_DoesNotReenterMemberCheck()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway { Members = [Seed()] };
        var store = new EtcdCredentialStore();
        var seedBootstrap = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), CertJson, declaredNodes: 1, CreatedUnix);
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: true, store, tickInterval: Tick,
            checkMembers: seedBootstrap.CheckMembersAsync,
            writeMissing: seedBootstrap.WriteMissingAsync,
            probeGateway: gateway);

        process.OfferPassword("operator-password");
        await process.TickAsync(ct);
        process.IsSatisfied.Should().BeTrue();
        var memberListCallsAfterBootstrap = gateway.MemberListCalls;

        // Повторные TickAsync — процесс не пересобирает bootstrap-фазы.
        await process.TickAsync(ct);
        await process.TickAsync(ct);

        process.State.Should().Be(EtcdAuthState.EtcdAuthenticated);
        process.IsSatisfied.Should().BeTrue();
        gateway.MemberListCalls.Should().Be(memberListCallsAfterBootstrap); // MEMBER_CHECK не повторялся
    }

    // --- Задача 2, п.12: проба БЕЗ кредов при ЗАПОЛНЕННОМ сторе (ответ 8.2):
    // AUTH_PROBE идёт через probe-gateway (без кредов), состояние определяется
    // его ответом, а не содержимым стора; cred-gateway для пробы не используется. ---
    [Fact]
    public async Task AuthProbe_GoesThroughProbeGateway_EvenWhenStoreFilled()
    {
        var ct = TestContext.Current.CancellationToken;
        var probeGateway = new FakeAuthGateway
        {
            Members = [Seed()],
            RangeOverride = _ => AuthError(), // probe-gateway: auth включён
        };
        var credentialsGateway = new FakeAuthGateway { Members = [Seed()] };
        var store = new EtcdCredentialStore();
        store.Set("root", "operator-password"); // стор ЗАПОЛНЕН
        var process = new EtcdAuthProcess(
            credentialsGateway, Endpoint, isSeed: true, store, tickInterval: Tick, probeGateway: probeGateway);
        // Пароль не предлагается — процесс остановится на ETCD_AUTH_ENABLED.

        await process.TickAsync(ct);

        // Проба (EtcdStarting + AUTH_PROBE) — на probe-gateway; cred-gateway не тронут.
        probeGateway.RangeCalls.Should().BeGreaterThanOrEqualTo(2);
        credentialsGateway.RangeCalls.Should().Be(0);
        // Состояние определено ответом пробы (auth включён), несмотря на заполненный стор.
        process.State.Should().Be(EtcdAuthState.EtcdAuthEnabled);
    }

    // --- 10 §8: пароль НИКОГДА не логируется (значение отсутствует в логах
    // процесса на всём пути бутстрапа). ---
    [Fact]
    public async Task Password_IsNeverLogged()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway { Members = [Seed()] };
        var store = new EtcdCredentialStore();
        var logger = new CapturingLogger<EtcdAuthProcess>();
        var seedBootstrap = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), CertJson, declaredNodes: 1, CreatedUnix);
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: true, store, tickInterval: Tick,
            checkMembers: seedBootstrap.CheckMembersAsync,
            writeMissing: seedBootstrap.WriteMissingAsync,
            probeGateway: gateway, logger: logger);

        process.OfferPassword("super-secret-password");
        await process.TickAsync(ct);

        process.IsSatisfied.Should().BeTrue();
        logger.Messages.Should().NotContain(m => m.Contains("super-secret-password"));
    }

    // --- ETCD_STARTING: etcd недоступен (сетевой отказ) → остаёмся в
    // ETCD_STARTING, проверка повторяется (g §2). ---
    [Fact]
    public async Task EtcdStarting_NetworkFailure_StaysStarting()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway
        {
            Members = [Seed()],
            RangeOverride = _ => Result<IReadOnlyList<Kv>>.Failed(new HttpRequestException("connection refused")),
        };
        var store = new EtcdCredentialStore();
        var process = new EtcdAuthProcess(gateway, Endpoint, isSeed: true, store, tickInterval: Tick, probeGateway: gateway);

        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdStarting);

        // etcd стал доступен → AUTH_PROBE (auth выключен → ETCD_AUTH_DISABLED).
        gateway.RangeOverride = null;
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.EtcdAuthDisabled);
    }

    // --- ETCD_AUTH_VERIFYING: transient-ошибка (не auth) → остаёмся в
    // VERIFYING, повтор на следующем такте (g §2). Проба (probe-gateway) даёт
    // auth-ошибку (auth включён), а проверка (cred-gateway) — transient. ---
    [Fact]
    public async Task Verifying_TransientError_StaysVerifying()
    {
        var ct = TestContext.Current.CancellationToken;
        var probeGateway = new FakeAuthGateway
        {
            Members = [Managed()],
            RangeOverride = _ => AuthError(), // проба: auth включён
        };
        var gateway = new FakeAuthGateway
        {
            Members = [Managed()],
            RangeOverride = _ => Result<IReadOnlyList<Kv>>.Failed(new HttpRequestException("timeout")), // проверка: transient
        };
        var store = new EtcdCredentialStore();
        var process = new EtcdAuthProcess(gateway, Endpoint, isSeed: false, store, tickInterval: Tick, probeGateway: probeGateway);

        process.OfferPassword("password");
        await process.TickAsync(ct);

        process.State.Should().Be(EtcdAuthState.EtcdAuthVerifying); // transient — остаёмся
        process.IsSatisfied.Should().BeFalse();
    }

    // --- Ревью N6: RunAsync ждёт такт из переданного интервала (Loops.ScanIntervalSec),
    // а не захардкоженные 5 с: при недоступном etcd проба повторяется с заданным тактом. ---
    [Fact]
    public async Task RunAsync_UsesConfiguredTickInterval()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway
        {
            Members = [Managed()],
            RangeOverride = _ => Result<IReadOnlyList<Kv>>.Failed(new HttpRequestException("connection refused")),
        };
        var store = new EtcdCredentialStore();
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: false, store,
            tickInterval: () => TimeSpan.FromMilliseconds(50),
            probeGateway: gateway);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var run = process.RunAsync(cts.Token);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (gateway.RangeCalls < 2 && DateTimeOffset.UtcNow < deadline)
            await Task.Delay(20, ct);
        cts.Cancel();
        try
        {
            await run;
        }
        catch (OperationCanceledException)
        {
            // штатная отмена RunAsync
        }

        gateway.RangeCalls.Should().BeGreaterThanOrEqualTo(2,
            "повтор пробы идёт по переданному такту (50 мс), а не через захардкоженные 5 с");
        process.State.Should().Be(EtcdAuthState.EtcdStarting);
    }

    // --- MEMBER_CHECK (seed): etcd нечитаем (member list отказ) → остаёмся в
    // MEMBER_CHECK (g §2). ---
    [Fact]
    public async Task MemberCheck_EtcdUnreadable_StaysMemberCheck()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeAuthGateway { Members = [Seed()], MemberListFailures = 5 };
        var store = new EtcdCredentialStore();
        var seedBootstrap = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), CertJson, declaredNodes: 1, CreatedUnix);
        var process = new EtcdAuthProcess(
            gateway, Endpoint, isSeed: true, store, tickInterval: Tick,
            checkMembers: seedBootstrap.CheckMembersAsync,
            writeMissing: seedBootstrap.WriteMissingAsync,
            probeGateway: gateway);

        process.OfferPassword("operator-password");
        await process.TickAsync(ct);
        process.State.Should().Be(EtcdAuthState.MemberCheck); // member list отказ → остаёмся
    }
}
