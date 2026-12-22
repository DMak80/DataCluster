# Ревью реализации этапа 3 «Аутентификация etcd + бутстрап пароля» (feat-etcd-gateway)

- **Вид ревью:** код-ревью реализации этапа 3 (код + канон-правки), первое.
- **Дата:** 2026-12-22.
- **Ревьюится:** диапазон `0cf5029..HEAD` (`HEAD` = `5f611b9`) в ветке
  `feat-etcd-gateway`, worktree `.worktrees/feat-etcd-gateway`. Коммиты
  реализации: `4abf0f2` (канон: задачи 0, 0b, удаление 503), `17047c4`
  (задачи 1–8), `a11a69d` (вариант A, задача 9, задача 10), `5f611b9`
  (learner-фикс и канон-уточнения). Коммиты плана/спеки/ранбука
  (`438b721`, `44c222b`, `85e6ed7`, `9621819`, `14644c1`, `aa5f7f1`) учтены
  как контекст, не ревьюятся как код. Предыдущее содержимое файла — ревью
  ПЛАНА этапа 3 (сохранено в истории git).
- **Метод:** только чтение (REVIEW.md §3.1); сборка, тесты и интеграционные
  прогоны не запускались. Diff `git diff 0cf5029..HEAD -- src arch` прочитан
  по файлам (71 файл, +5325/−236); исходные версии ключевых файлов сверены
  через `git show 0cf5029:...`; логи прогонов реализатора проанализированы;
  безопасные grep/чтение выполнены ревьюером независимо, журналы — в
  `/tmp/stage3-code-review-checks/` (`10-greps.log`, `arch.diff`,
  `options.diff`, `prod.diff`, `env.diff`, `tests-membership.diff` и др.).
  Ничего не коммитилось; `plan.md`, `arch/`, `src/`, спека не правились;
  изменён только этот отчёт.
- **Вердикт:** **остались замечания** — Критично — 1, Высокая — 1,
  Средняя — 4, Низкая — 3, NIT — 1. Открытых пунктов — 10 (N1–N10).

## План проверок (чек-лист)

- [x] Правила прочитаны (`AGENTS.base.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`, `AGENTS.md` worktree).
- [x] Спека (`spec.md` §3, §6, §7; правка `438b721`) и принятый план этапа 3 (1676 строк).
- [x] Задача 0 / 0b (канон): `ETCD_AUTH_DISABLED`, учётка `root`, механика в `10` §6, отсутствие `503` в `10` §5 и `07-api.md`.
- [x] Задачи 1–5, 7, 8 (код): `EtcdCredentialStore`, `IEtcdGateway`, `EtcdGateway`.
- [x] `EtcdAuthProcess` (11 состояний, переходы по `g` §2).
- [x] `PasswordHandler`, `ApiTrustSlot`, `EtcdNodeApiAuthMiddleware` (200/400/409, без 503, без etcd).
- [x] `Program.cs`, `EtcdNodeSpecBuilder` (env, 7 ключей), `EtcdNodeNeighborClient`, `PasswordDeliveryProcess`, гейт `MembershipProcess`, `LeaderTick`/`ReconcileLoop`, DI.
- [x] Вариант A: `EtcdNodeEnv.LoadAsync`, `EtcdNodeSettingsApplier.ApplyReloaded`, `EtcdNodeHealth`, `WorkerApiCertReader`.
- [x] Learner-фикс `5f611b9`: `DeliverAndConfirmAsync`, `AUTH_PROBE`, канон-уточнения.
- [x] Задача 9: интеграционные фикстуры и `PasswordEndpointTests`; задача 10: grep-сверки.
- [x] Гейты §6 по логам: Release-сборка, юнит-серии, `E2ePrepare`, интеграционная серия, зачистка, бюджеты, телеметрия.
- [x] Отклонения/наблюдения (сироты `SeedBootstrap*`, риппл задачи 7, правки смежных файлов, канон сверх списка, `owns3:dev`, env-обходы).
- [x] Проактивный поиск дефектов: границы диффа, утечка пароля, русский язык комментариев, согласованность с каноном/планом, регрессии.

## Что сверялось

- **Спека:** `docs/superpowers/2026-12-20-etcd-gateway/spec.md` §3.2–§3.4
  (учётка `root`, бутстрап пароля, перезапуски), §4.2 (CN-авторизация), §6.1
  (харнесс с auth), §7 этап 3. Проверено: учётка etcd в спеке — `root`
  (строки 33, 72, 106–111, 342, 407); `etcdnode` остался только как имя
  компонента/образа/ключа.
- **План этапа 3:** `stage-3/plan.md` прочитан целиком (задачи 0, 0b, 1–10,
  §3.1–§3.8, §6, §7 риски 1–12, §8 вопросы 8.1–8.5). Проверялось буквальное
  исполнение: состав файлов, сигнатуры, порядок шагов, коды/сообщения, гейты.
- **Канон:** `arch/etcdnode/10-etcd-auth.md` (целиком), `09-api-sections.md`
  (§1–§4, §6), `01-agent.md` (§3–§4), `05-membership.md` (§1–§2, §6),
  `06-node-supervision.md` (§2), `07-api.md` (§2, таблица операций),
  `processes/g-etcd-auth.md` (целиком), `processes/a-membership.md`,
  `processes/b-node-supervisor.md` (B2), `processes/enums.md` (§1, §6–§7),
  `arch/etcdnode/README.md`, `00-etcd-contract.md`, `02-snapshots.md`,
  `03-restore.md`, `processes/c-snapshot-export.md`, `arch/README.md`,
  `arch/startup-panel/03-startup-process.md`. Diff канона — `arch.diff`
  (480 строк), прочитан построчно.
- **Код (дифф `0cf5029..HEAD`):**
  - `Shared.Etcd`: `EtcdCredentialStore.cs` (новый), `IEtcdGateway.cs`,
    `EtcdGateway.cs` — прочитаны целиком на HEAD.
  - `EtcdNode.Core`: `EtcdAuthState.cs`, `EtcdAuthProcess.cs` (509 строк),
    `SeedBootstrapProcess.cs`, `PasswordDeliveryProcess.cs`,
    `IEtcdNodePasswordDelivery.cs`, `MembershipProcess.cs` (дифф и
    `AddAsync`/`ResumeAsync`/`PromoteAsync`), `NodeSupervisor.cs` (дифф),
    `EtcdNodeNeighborClient.cs`, `EtcdNodeSpecBuilder.cs`,
    `EtcdProvisioningOptions.cs`, `EtcdDomainKeys.cs` — прочитаны.
  - `EtcdNode.App`: `Program.cs` (403 строки), `Options.cs` (дифф + `LoadRaw`,
    `LoadAsync`, `BuildSeedSettings`, `Render*`), `Api/Operations/PasswordHandler.cs`,
    `Api/ApiTrustSlot.cs`, `Api/EtcdNodeApiAuthMiddleware.cs`,
    `Api/ApiModule.cs`, `Api/EtcdApiMetrics.cs`, `Api/TlsEndpoints.cs`,
    `Api/WorkerApiCertReader.cs` (не изменён — проверено), `EtcdNodeSettingsApplier.cs`,
    `HealthChecks/EtcdNodeHealth.cs`, `HealthChecks/ServiceProbes.cs`,
    `Loops/EtcdAuthGate.cs`, `Loops/KeepaliveLoop.cs`, `Loops/SnapshotLoop.cs`,
    `Loops/LeaderTick.cs`, `Loops/ReconcileLoop.cs`, `SettingsPollerHost.cs`,
    `HealthState.cs`, `EtcdNodeLoopsVitality.cs` — прочитаны.
  - Тесты: `PasswordHandlerTests.cs` (новый), `EtcdAuthProcessTests.cs`,
    `FakeAuthGateway.cs`, `PasswordDeliveryProcessTests.cs`,
    `EtcdNodeNeighborClientTests.cs`, `EtcdGatewayAuthTests.cs`,
    `EtcdCredentialStoreTests.cs`, `SettingsFromEtcdTests.cs` (unit и
    integration), `WorkerApiCertReaderTests.cs`, `EtcdNodeSpecBuilderTests.cs`,
    `EtcdNodeEnvTests.cs`, `EtcdNodeEnvRenderTests.cs`, `LeaderTickTests.cs`,
    `SeedBootstrapProcessTests.cs`, `EtcdNodeProvisionerProbeTests.cs`,
    `FakeEtcdGateway.cs`, `PasswordEndpointTests.cs` (новый),
    `EtcdNodeEnvironment.cs`, `EtcdNodeLiveLeaderEnvironment.cs`,
    `EtcdNodeServicesEnvironment.cs`, `EtcdMembershipEnvironment.cs`,
    `EtcdNodeApiFactory.cs`, `MembershipProcessTests.cs` — прочитаны
    (диффы/ключевые места/полные новые файлы).
- **Журналы и логи:** `/tmp/datacluster-stage3-impl.log` (контрольная точка),
  `/tmp/datacluster-stage3-impl2.log` (handoff), `impl3.log` (вариант A,
  задача 9, прогон №1 — 21 failed, прогон №2 — 61/62), `impl4.log` (learner-фикс,
  гейты §6); логи `/tmp/datacluster-stage3-impl4-checks/` (`gate-build-release.log`,
  `gate-unit-*.log`, `gate-units-summary.txt`, `gate-e2eprepare.log`,
  `gate-integration-etcdnode.log`, `gate-integration-summary.txt`,
  `final-checks.txt`, `docker-ps-after.txt`) и выборочно
  `/tmp/datacluster-stage3-impl3-checks/`; телеметрия
  `/tmp/datacluster-etcdl-it-68b0aab7`, `/tmp/datacluster-etcdn-it-73c7f9f9`,
  `/tmp/datacluster-etcdn-services-d90dec25`, `/tmp/datacluster-etcds-it-e75fd309`;
  зонды etcd `/tmp/datacluster-stage3-checks/probe-etcd-auth*.log`,
  `probe-etcd-token*.log`.
- **Вне объёма:** коммит `aa5f7f1` (док-ссылки `runtime:10.0 → 11.0`, включая
  `arch/startup-panel/05-deployment.md`) — отдельная ранбук-правка, не код
  этапа 3; оценка кода к ней не применяется. Коммиты плана/спеки
  (`438b721`, `44c222b`, `85e6ed7`, `9621819`, `14644c1`) — контекст.
  `deploy/`, `docker/`, `src/DataCluster.AdminPanel.*`,
  `src/DataCluster.StartupPanel.*`, `src/DataCluster.Shared.Tls/**` в диффе
  отсутствуют (проверено `git diff --name-only`).

### Отклонения и наблюдения (оценка)

- **Сироты `SeedBootstrapResult` / `SeedBootstrapOutcome`** (`SeedBootstrapProcess.cs:10-20`):
  **не принято** — мёртвый публичный код без единой ссылки в `src/`/`docs/`
  (кроме упоминания в плане), оставшийся после удаления `ExecuteAsync`;
  см. N8.
- **Риппл задачи 7: `PostPasswordAsync` принимает полный URL**
  (`EtcdNodeNeighborClient.cs:58`): **принято** — план задачи 7 п.3 прямо
  задаёт `PostPasswordAsync(string nodeUrl, string password, CancellationToken)`;
  клиент остаётся универсальным mTLS-клиентом соседа, URL
  `https://<имя>:8080/api/etcd/password` формирует вызывающий
  (`PasswordDeliveryProcess.cs:62,110`).
- **Правки `MembershipProcess`, `NodeSupervisor`, `EtcdNodeSettingsApplier`,
  `EtcdNodeHealth`, `IEtcdNodePasswordDelivery`:** **принято** — вынужденные
  следствия задач 7/8 и варианта A: `EtcdNodeSpecBuilder.Build` сменил
  сигнатуру (кортеж с `HasMaterial`), поэтому `NodeSupervisor` и
  `MembershipProcess` обязаны его разобрать; `EtcdNodeSettingsApplier`
  публикует перечитанный после auth набор в `EtcdProvisioningOptions`/S3 CA;
  `EtcdNodeHealth` читает актуальный снапшот, иначе после reload `/healthz`
  судил бы по старым порогам. Логика гейта в `MembershipProcess` сохранена.
- **Канон сверх исходного списка (`enums.md` §1/§7, `b-node-supervisor.md` B2,
  `06-node-supervision.md` §2):** **принято** — после смены смысла
  `PASSWORD_CONFIRMED` (200) и `RUNNING` (voting; auth/instances — после
  promote) эти документы иначе противоречили бы `05-membership.md` §2 и
  `g` §3; факт etcd learner по-прежнему в единственном месте (`05` §2),
  остальные — ссылки. Замечание к формулировке `05` §2 — N9.
- **`owns3:dev` собран из `../OwnS3/artifacts/owns3/publish`:**
  **принято как подготовка тестового окружения** — образ внешний, в
  репозиторий DataCluster не коммитился, в `src/`/`deploy/`/`docker/` правок
  нет; без него интеграционная серия не стартовала бы (8 падений прогона №1).
  Отмечаю, что воспроизводимость серии зависит от наличия артефакта в
  соседнем репозитории.
- **Env-обходы песочницы (`NUGET_HTTP_CACHE_PATH`/`NUGET_PLUGINS_CACHE_PATH`/
  `NUGET_SCRATCH`, `DOCKER_CONFIG`/`DOCKER_HOST` в `/tmp`):** **принято** —
  окружение DSH-песочницы (запись в `~/.local/share/NuGet`, `~/.docker/buildx`
  запрещена), env-префикс при самой команде, код и бюджеты не менялись;
  в репозиторий ничего не попало.
- **Триггер фазы `password` (`g` §3 «или `/healthz` показывает auth-ошибку»):**
  **принято с оговоркой** — код (`PasswordDeliveryProcess.cs:105-108`)
  ориентируется только на отсутствие `/etcd/instances/<id>`, как в плане
  §3.6; `instances`-ключ пишется только после auth и живёт под lease TTL 15 с
  (`00` §1), поэтому практического окна, где альтернативный признак нужен,
  не нашёл (после рестарта агента доставка ждёт истечения старого lease ≤15 с).
- **Проверка сервера в `EtcdNodeNeighborClient` (`ValidateServerCertificate`,
  строки 94-107):** **принято** — цепочка до CA контура проверяется, имя/SAN
  сервера не проверяется; это совпадает с существующими mTLS-клиентами
  проекта (`WorkerTlsHandler`, `DockerEngineFactory` — только
  `TlsChain.ValidateChain`) и планом (доверие `ClientCaPem`); не считаю
  дефектом этапа.
- **Ожидаемое время в `EtcdNodeNeighborClient` (`Timeout = 10s`):**
  **принято** — технический таймаут HTTP-клиента, не бюджет бутстрапа/канона.

## Позитивно проверено

1. **Задача 0 / 0b (канон).** `g` §2 строка `ETCD_AUTH_DISABLED` и `enums` §6
   содержат повторную пробу non-seed, лог «auth выключен вне свежего seed»
   один раз на смену состояния; `10` §3 строка «тестовый харнесс» —
   «харнесс с auth — этап 3; полная роль seed — этап 12». Учётка etcd
   переименована в `root`: `10` §2/§4/§6, `g` §2/§4/§5, `enums` §6
   `BOOTSTRAP_AUTH`, `00`, `02`, `03`, `06`, `c`, `README`, `arch/README`,
   `startup-panel/03`; независимый `grep -rn '`etcdnode`' arch/` показал
   только идентичность компонента (путь/каталог, CN/ключ клиента, label,
   образ, метрика); механика «учётка ДО auth» и «root не удаляется» —
   `10` §6 (`root user does not exist`, `invalid auth management`).
   `503` убран из `10` §5 и `07-api.md:43`; `09` §6 сохраняет 503 как общий
   код недоступности etcd для прочих операций. Спека `438b721` согласована.
2. **Задача 1 (`Shared.Etcd`).** `EtcdCredentialStore` — только память,
   `Set` идемпотентен при совпадении и отказывает при другом значении без
   изменения, `TryGet`/`HasValue` под lock, `ToString` скрывает секрет.
   `IEtcdGateway`: четыре auth-метода — default-члены с `NotSupportedException`
   (прецедент `MoveLeaderAsync`), существующие фейки не сломаны. `EtcdGateway`:
   токен в `Authorization` без `Bearer` (`EtcdGateway.cs:478-479`), путь
   `/v3/auth/user/grant` (`:356`), кэш токена с обновлением по stale-token и
   одним повтором (`:448-465`), идемпотентность `user/add` по
   `user name already exists` (`:339`), `enable` — по `auth already enabled`
   (`:375`; фактический повтор etcd даёт 200 — см. NIT N10), `status` —
   отсутствие `enabled` → false. `IsAuthError` и `IsLearnerUnsupported`
   соответствуют фактическим текстам etcd v3.5.21 (сверено с
   `probe-etcd-auth5.log`, `probe-etcd-token3.log` и зондом learner в
   `EtcdAuthProcessTests.LearnerError`). Пароль не попадает в исключения
   (`EtcdGatewayAuthTests.Password_NotPresentInExceptionMessages`).
3. **Задача 2 (`EtcdAuthProcess`).** Все 11 состояний `EtcdAuthState`
   совпадают с `enums` §6; переходы прочитаны построчно против `g` §2:
   `EtcdStarting → AuthProbe` по любому `EtcdHttpException` (включая learner
   503), `AuthProbe` — range через `_probeGateway` без кредов даже при
   заполненном сторе (`EtcdAuthProcess.cs:225`), успех → `EtcdAuthDisabled`,
   auth-ошибка → `EtcdAuthEnabled`, иначе остаётся; `EtcdAuthDisabled`:
   seed+пароль → `EtcdAuthVerifying`, non-seed — re-probe (auth-ошибка →
   `EtcdAuthEnabled`), лог один раз; `EtcdAuthEnabled` → по паролю в
   `EtcdAuthVerifying`; verifying: успех → `EtcdAuthenticated`, auth-ошибка →
   `EtcdAuthRejected`, transient — остаётся; `EtcdAuthRejected` — ждёт новый
   пароль (см. N4); `EtcdAuthenticated`: seed без bootstrap-фаз →
   `MemberCheck`, иначе завершён; `MemberCheck`: другие члены →
   `GracefulStop` без записей, seed один + auth был выключен →
   `BootstrapAuth`, иначе `BootstrapWrite`; `BootstrapAuth`: `user/add(root)`
   → `grant(root, root)` → `enable` → стор/креды → `BootstrapWrite`
   (`:404-430`); `BootstrapWrite`: `WriteMissingAsync` → метка
   `_bootstrapPhasesExecuted`, `OnTrustSwitch`, `EtcdAuthenticated`
   (`:437-456`); `GracefulStop`: docker self-stop, без записей (`:462-481`).
   Цикла bootstrap-фаз нет; пароль не логируется (`:131`, `:316`, `:407` и
   тесты `Password_IsNeverLogged`, `NonSeed_Learner503...`); learner-503 в
   `AUTH_PROBE` остаётся и не теряет `_pendingPassword`/стор; после promote
   проба даёт auth-ошибку → `EtcdAuthEnabled` → `Verifying` →
   `Authenticated` (юнит-тест подтверждает).
4. **Задача 3 (`POST /api/etcd/password`).** `PasswordHandler` не обращается к
   etcd, кодов 503 нет; 400 — пустая/отсутствующая строка или неразбираемое
   тело, 401 — нет серта, 403 — CN не той фазы (`seed` на бутстрапе,
   `etcdnode` после), 200 — первая установка/идемпотентный повтор, 409 —
   другой пароль без изменения; значение пароля не логируется и не
   возвращается (`PasswordHandler.cs:43-103`, `ApiModule.cs:68-94`); метрика
   `etcdnode_api_operations_total{operation="password",code}` (`ApiModule.cs:92`,
   `EtcdApiMetrics.cs:12`). `ApiTrustSlot` — память, lock, `SwapToContourCa`
   снимает `BootstrapActive`. `EtcdNodeApiAuthMiddleware`: WAF
   (`Enabled=false`) — pass-through; открытая зона `/healthz`, `/metrics`
   (и не-`/api` пути) — pass-through; `/api`/`/api/*` без серта или с
   невалидной цепочкой к `CurrentCa` — 401; в фазе бутстрапа допускается
   только `POST /api/etcd/password` с CN `seed`, остальное — 403
   (`EtcdNodeApiAuthMiddleware.cs:37-91`). `Shared.Tls` не изменён
   (проверено `git diff --stat 0cf5029..HEAD -- src/DataCluster.Shared.Tls` —
   пусто). `PasswordHandlerTests` покрывает 200/повтор/409/400/401/403
   (обе фазы), отсутствие пароля в теле/логах, метрику 200/409.
5. **Задача 4 (env и декларация).** `TlsOptions` += `ClientCertPem`,
   `ClientKeyPem`, `BootstrapCaPem`; `LoadRaw` читает
   `ETCDNODE_API_TLS_CLIENT_CERT/KEY`, `ETCDNODE_BOOTSTRAP_CA_PEM`;
   `RenderFullEnv`/`Clone` их переносят (`Options.cs:191-196,258-263,531-536`);
   `BuildSeedSettings` при `declaredNodes > 0` пишет
   `ADMINPANEL_API__ENDPOINTS__0..N-1 = https://etcd-node-<k>:8080` и `__N =
   https://etcd-seed:8080` (`:593-606`); `grep` по
   `ADMINPANEL_ETCD__ENDPOINTS` в App/Core/UnitTests пуст; `grep` по
   `ETCDNODE_ETCD_PASSWORD` и `etcdPassword` в `EtcdNode.*` пуст.
6. **Задача 5 (`SeedBootstrapProcess`).** `CheckMembersAsync` читает member
   list до любых записей, `WriteMissingAsync` пишет только отсутствующие
   ключи: `/settings/**`, `/workers/api_tls/etcdnode` (txn `NotExists`),
   новый `/workers/api_tls/clients/etcdnode` (txn `NotExists`, выпуск
   `IssueClient` CN `etcdnode` из env CA-материала или из уже записанного
   JSON-ключа; нет материала — лог и продолжение), `/etcd/config` (txn
   `NotExists`) (`SeedBootstrapProcess.cs:54-148`); существующие ключи не
   перезаписываются; `grep -n "clients/etcdnode"`/`IssueClient` непуст.
   Тесты выпуска/пропуска/невосстановления/чтения CA из JSON — есть.
7. **Задача 6 (`Program.cs`, вариант A).** Порядок: `LoadAsync` (для
   managed/external — толерантность к auth-ошибке и learner-503 →
   env-фоллбек; прочие ошибки — throw; seed/WAF — env-only) →
   `WorkerApiCertReader`/`ConfigureMtls` → `builder.Build()` →
   `app.StartAsync()` (Kestrel слушает) → фоновый `EtcdAuthProcess.RunAsync`
   → для non-seed best-effort `LoadAsync` аутентифицированным gateway →
   `EtcdNodeSettingsApplier.ApplyReloaded` → `EtcdAuthGate.Open()`
   (`Program.cs:42-44,111-114,350-399`). `ApplyReloaded` обновляет S3 CA,
   `EtcdNodeOptionsProvider` и `EtcdProvisioningOptions` (Mode/Network/Image/
   PlainHost/пороги/AgentEnv/ApiTlsMaterial) (`EtcdNodeSettingsApplier.cs:66-92`);
   `EtcdNodeHealth` читает `provider.Current.Loops` (`:68`); `KeepaliveLoop`,
   `ReconcileLoop`, `SnapshotLoop`, `SettingsPollerHost` ждут
   `EtcdAuthGate.WaitAsync` до первого тика; `ServiceProbes.EtcdReachableAsync`
   идёт через DI-gateway с кредами (`ServiceProbes.cs:17-44`).
   `WorkerApiCertReader` не менялся и классифицирует любой не-2xx (в т.ч.
   learner-503) как `Unreachable` → env-серт + warning, `Broken` — только
   битый JSON/PEM (`WorkerApiCertReader.cs:46-77`), подтверждено новым тестом.
   `LoadAsync` толерантен к `EtcdHttpException` с `IsAuthError ||
   IsLearnerUnsupported` и только для managed/external (`Options.cs:346-367`);
   seed/WAF возвращаются до range; невалидный external env валидируется до
   range. Замечание к managed-валидации — N3.
8. **Задача 7 (env managed и TLS-материал).** `EtcdNodeSpecBuilder.Build`
   возвращает `(HasMaterial, Cmd, Env)`: полный материал → ровно 7 ключей
   (`ETCD_ARGS`, `ETCDNODE_ROLE`, `ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA,
   CLIENT_CERT,CLIENT_KEY}`), частичный — только заполненные (PutIf),
   отсутствие — `HasMaterial=false` (`EtcdNodeSpecBuilder.cs:39-67`);
   вызывающие `MembershipProcess.AddAsync/ResumeAsync` и
   `NodeSupervisor.RepairAsync` отклоняют тик без материала (transient,
   следующий тик); `EtcdProvisioningOptions.ApiTlsMaterial` заполняется при
   DI и обновляется в `ApplyProvisioning` (`Program.cs:257-266`,
   `EtcdNodeSettingsApplier.cs:88-91`). `EtcdNodeNeighborClient`: боевой
   конструктор — `SocketsHttpHandler`, клиентский серт
   `ClientCertPem/KeyPem`, доверие — `ClientCaPem` (custom root trust),
   таймаут 10 с; `PostPasswordAsync(nodeUrl, password, ct)` шлёт
   `{"password":...}` на полный URL, 200 — успех, иначе ошибка с HTTP-кодом
   без тела/пароля; сеть/таймаут — без пароля (`EtcdNodeNeighborClient.cs:30-90`).
   Тесты проверяют путь/тело/серт/CA/отсутствие пароля в ошибках.
9. **Задача 8 и learner-фикс `5f611b9`.** `PasswordDeliveryProcess`:
   `DeliverAndConfirmAsync` — нет пароля в сторе → ошибка; instances-ключ уже
   есть → успех без вызова; иначе POST; 200 → успех сразу (без ожидания
   instances-ключа); 409/ошибка → повтор в бюджете `NodeBootSec` с
   `progress?.Mark()` и задержкой 1 с; исчерпание → ошибка
   (`PasswordDeliveryProcess.cs:55-89`). `MembershipProcess.AddAsync`: гейт
   после `EnsureNodeAsync` и до `PromoteAsync`, при отказе —
   `RemoveAsync(..., removeVolume: false)` и ошибка тика (`:180-185`);
   `ResumeAsync`: тот же гейт до `PromoteAsync` (`:229-233`). `LeaderTick`:
   фаза `Password` после `Supervisor`, до `ApiTls`
   (`LeaderTick.cs:20-26,56-64`); `ReconcileLoop` передаёт
   `passwordDelivery.TickAsync(facts.Members, token)`
   (`ReconcileLoop.cs:160`), состав берётся из фактов тика
   (`:180`). `TickAsync`: член с instances-ключом — пропуск, иначе POST;
   409/ошибка — лог без пароля, тик Success, повтор следующим тиком
   (`PasswordDeliveryProcess.cs:94-126`). Тесты покрывают 200-сразу, повтор
   в бюджете, исчерпание, instances-ключ есть, отсутствие пароля в логах и
   ошибках, вызов фазы лидером; `MembershipProcessTests` — двойник доставки,
   `ApiTlsMaterial`, отложенный тест `AddAsync_PasswordDeliveryFailed_RollsBackMember`
   (откат члена и снятие контейнера). `EtcdMembershipEnvironment` —
   parameterless ctor (auth включён) + internal ctor(bool) для WAF-фикстуры.
10. **Канон-уточнения `5f611b9`.** Факт learner (`503 rpc not supported for
    learner`, не auth-ошибка; до promote env-фоллбек/`AUTH_PROBE`;
    `ETCD_AUTHENTICATED` и `/etcd/instances/<id>` — после promote) —
    единственный источник `05-membership.md` §2 (строки 41-48); `05` §6,
    `g` §3 (200 = `PASSWORD_CONFIRMED`, гейт promote по 200, instances-ключ
    после promote), `g` §5 (learner-503 остаётся в `AUTH_PROBE`),
    `a-membership` A2/A5, `01-agent` §4, `enums` §1/§7, `b-node-supervisor`
    B2, `06` §2 — ссылаются на `05` §2/`g` §3, факт не дублируют; между
    собой согласованы. Единственная устаревшая формулировка — `05` §2
    строки 50-53 (N9).
11. **Задача 9 (интеграционные фикстуры и тесты).** Во всех четырёх
    контурных фикстурах харнесс после готовности включает auth: `user/add
    root` → `grant root:root` → `enable` (учётка ДО auth), раздаёт пароль
    через хост-порт API узлов с отдельным харнесс-сертом CN `etcdnode`,
    `Gateway` — `EtcdGateway` с `EtcdCredentialStore` (`root`+пароль);
    `EtcdMembershipEnvironment` — публичный parameterless ctor (auth
    включён) и internal ctor(bool) для `EtcdApiFixture` (голый etcd WAF);
    `ResetSeedAsync` заново включает auth; `EtcdNodeServicesEnvironment` —
    сброс клиентского серта сценария префиксно (исправляет коллизию
    `foreign`/`foreign-api` и сироту после stale snapshot);
    `MembershipProcessTests` — `ApiTlsMaterial` и двойник доставки;
    `PasswordEndpointTests` — 200/409/400/401/403 (CN `panel`, `adminpanel`)
    и отсутствие пароля в ответах на живом узле. Пароль-константа живёт
    только в тест-харнессе; `grep` по константам тестовых паролей в
    телеметрии последней серии пуст (проверено).
12. **Задача 10 (grep-сверки).** Независимо повторены: `ETCDNODE_ETCD_PASSWORD`
    в `src/` — пусто; `etcdPassword` в `EtcdNode.*` — пусто;
    `ADMINPANEL_ETCD__ENDPOINTS` в App/Core/UnitTests — пусто;
    `ADMINPANEL_API__ENDPOINTS` в `Options.cs:604-605`; маршрут
    `POST /api/etcd/password` в `ApiModule.cs:68`; старые маршруты
    `PUT /api/etcd/config`, `GET /api/config`, `POST /api/restart` на месте;
    `ClientCertAuthMiddleware` в пайплайне App не используется (только
    комментарии); `NodeBootSec` default = 100 (`Options.cs:142`); `Skip`/
    `Ignore`/`TODO`/отладочных логов в добавленном коде нет.
13. **Гейты §6 (по логам, без перезапуска).**
    - Release-сборка: `Сборка успешно завершена`, `Предупреждений: 0`,
      `Ошибок: 0`, 10.97 с, `EXIT=0` — `gate-build-release.log`,
      `gate-build-release-summary.txt`.
    - Юнит-серии (`--no-build`, env-префикс): Shared.Etcd 119/0/0, EtcdNode
      389/0/0, Shared.Core 70/0/0, Shared.Docker 82/0/0, Shared.Metrics 28/0/0,
      AdminPanel 96/0/0, StartupPanel 110/0/0, все `EXIT=0`, скипов нет —
      `gate-unit-*.log`, `gate-units-summary.txt`.
    - `DataCluster.E2ePrepare`: `[PHASE] e2e-prepare: done in 48 s — tests can
      be run`, собраны три образа `datacluster/etcdnode:dev`,
      `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`, `EXIT=0`
      — `gate-e2eprepare.log`.
    - Интеграционная серия EtcdNode: `Passed! - Failed: 0, Passed: 62,
      Skipped: 0, Total: 62, Duration: 6 m 44 s`, `EXIT=0` —
      `gate-integration-etcdnode.log`, `gate-integration-summary.txt`;
      `SingleLeaderTests` входит в 62 зелёных (подтверждается журналом
      `impl4.log` и телеметрией `/tmp/datacluster-etcdl-it-68b0aab7`).
    - Зачистка: `final-checks.txt` — `docker ps -a` пуст, сети только
      `bridge/host/none`, именованных томов etcd-node/datacluster нет;
      `docker-ps-after.txt` на момент съёмки содержал только завершившийся
      сам `testcontainers-ryuk` (в `final-checks` его уже нет).
    - Телеметрия: артефакты `/tmp/datacluster-etcdl-it-68b0aab7`,
      `/tmp/datacluster-etcdn-it-73c7f9f9`,
      `/tmp/datacluster-etcdn-services-d90dec25`,
      `/tmp/datacluster-etcds-it-e75fd309` существуют; в логах видны
      «пароль предложен» → «re-probe: auth включён параллельно» → «креды
      приняты — аутентифицирован» → «конфигурация перечитана после auth»;
      значения тестовых паролей в телеметрии не найдены.
    - Бюджеты: значения `NodeBootSec` (100), `ScanIntervalSec` (5) и др. в
      `Options.cs` не менялись; новые численные таймеры в коде — только
      `EtcdAuthProcess.RunPollInterval = 5 с` (замечание N6), `Task.Delay(1000)`
      (задан планом), `Timeout = 10 с` у `EtcdNodeNeighborClient` (принято как
      техническая деталь). Тестовые бюджеты фикстур: распределение пароля
      ≤30 с в пределах существующего лимита; новый `RunUntilAsync(...,
      budgetSec: 180)` в `MembershipProcessTests` — в ряду существующих
      бюджетов того же файла (60–480 с), не бюджет бутстрапа.

## Замечания

1. **N1. [Критично] Временный CA остаётся доверенным у seed при уже включённом auth**
   - **Где:** `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs:64-68`;
     `src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthProcess.cs:234-239,266-271,452-453`;
     `src/DataCluster.EtcdNode.App/Program.cs:157-161`.
   - **Почему дефект:** `ConfigureMtls` включает фазу бутстрапа
     (`BootstrapActive=true`, `CurrentCa=временный CA`) по одному факту
     наличия `ETCDNODE_BOOTSTRAP_CA_PEM`, не зная состояния auth etcd.
     `EtcdAuthProcess` вызывает `onTrustSwitch` (`SwapToContourCa`) только
     внутри `BOOTSTRAP_WRITE` (`:453`). Если seed стартует с сохранёнными
     данными etcd, где auth уже включён, `AUTH_PROBE` получает auth-ошибку
     (`:234-239`) и переходит в `ETCD_AUTH_ENABLED`, но слот остаётся на
     временном CA. Пока пароль не получен (канон `10-etcd-auth.md:33`: в этом
     сценарии «временный CA не принимается, пароль утерян»), middleware и
     `PasswordHandler` продолжают принимать серты CN `seed`, подписанные
     временным CA, на `POST /api/etcd/password` — бессрочно. Канон
     `09-api-sections.md:56-64` ограничивает бутстрап-исключение сроком «до
     подтверждённого включения auth», «после бутстрапа временный CA больше не
     принимается»; план §3.3 прямо требует переключения доверия «после
     `BOOTSTRAP_WRITE` / при обнаружении уже включённого auth». Дополнительное
     последствие: принятый в этом состоянии неверный пароль навсегда
     фиксируется в `EtcdCredentialStore` (тот же стор отвергает другой пароль),
     после чего даже верный пароль получает 409 до перезапуска процесса.
   - **Правка:** при обнаружении уже включённого auth у seed (переход
     `AUTH_PROBE`/re-probe → `ETCD_AUTH_ENABLED` при `_isSeed`) немедленно
     переключать слот на CA контура (`_onTrustSwitch?.Invoke()`), не дожидаясь
     `BOOTSTRAP_WRITE`; либо инициализировать слот временным CA только после
     подтверждения, что auth ещё выключен, а до этого доверять CA контура.
     После переключения `PasswordHandler`/middleware должны принимать только
     контурный CA + CN `etcdnode`. Добавить тест: seed с `BootstrapCaPem` и
     пробой «auth включён» → слот `BootstrapActive=false`, `CurrentCa=CA
     контура`, запрос с временным CA получает 401, с контурным CN `etcdnode`
     — 200.
   - **Доказательство:**
     `TlsEndpoints.cs:64-68`:
     `X509Certificate2? bootstrapCa = tls.BootstrapCaPem is { Length: > 0 } bootstrapPem ? TlsMaterial.LoadPem(bootstrapPem) : null; var trustSlot = new ApiTrustSlot(bootstrapCa ?? clientCa, bootstrapActive: bootstrapCa is not null);`
     `EtcdAuthProcess.cs:234-239`:
     `if (range.Error is EtcdHttpException { IsAuthError: true }) { lock (_sync) _authWasDisabledAtProbe = false; ... SetState(EtcdAuthState.EtcdAuthEnabled); return true; }` — вызова `_onTrustSwitch` нет.
     `EtcdAuthProcess.cs:452-453`:
     `lock (_sync) _bootstrapPhasesExecuted = true; _onTrustSwitch?.Invoke();` — единственный вызов.
     Канон `arch/etcdnode/10-etcd-auth.md:33`:
     «при перезапуске с сохранёнными данными auth уже включён, временный CA не принимается, пароль утерян».

2. **N2. [Высокая] Ожидание доставки пароля в гейте promote не отмечает прогресс reconcile — watchdog сносит лидера**
   - **Где:** `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs:180,229`;
     `src/DataCluster.EtcdNode.Core/Provisioning/Processes/PasswordDeliveryProcess.cs:69,94-126`;
     `src/DataCluster.EtcdNode.App/EtcdNodeLoopsVitality.cs:9-16`;
     `src/DataCluster.EtcdNode.App/Options.cs:142`.
   - **Почему дефект:** `MembershipProcess.AddAsync` и `ResumeAsync` вызывают
     `passwordDelivery.DeliverAndConfirmAsync(k, progress: null, ct)`. В
     `DeliverAndConfirmAsync` единственный heartbeat — `progress?.Mark()`
     (`:69`), при `null` он не выполняется; сам `MembershipProcess` не имеет
     `ILoopProgress` и не отмечает активность. При этом бюджет повтора —
     `NodeBootSec` (по умолчанию 100 с, `Options.cs:142`), а
     `LoopWatchdog` для reconcile считает цикл зависшим через
     `Multiplier × CheckIntervalSec` = 2 × 15 = 30 с без тика/отметки
     (`EtcdNodeLoopsVitality.cs:10-16`). Значит, любой сценарий, где доставка
     не подтверждена с первой попытки дольше ~30 с (409/5xx от API узла,
     медленный подъём API после health-пробы etcd, недоступность API), вместо
     повторов в бюджете и отката члена приводит к `StopApplication` лидера
     (`LoopWatchdog.cs:106-133`); после рестарта лидера член остаётся
     `PROVISIONING`, `ResumeAsync` снова входит в тот же гейт — возможен
     цикл перезапусков лидера. План задачи 8 п.2 прямо требует «повтор в
     бюджете `NodeBootSec` (итерации с `progress.Mark()`, задержка ~1 с — как
     в `EtcdNodeProvisioner`)». Фаза тика `TickAsync` также не имеет
     heartbeat (последовательные POST с таймаутом 10 с на недоступных
     членов могут превысить 30 с).
   - **Правка:** прокинуть `ILoopProgress` в `MembershipProcess` (DI уже
     регистрирует `ILoopProgress` → `HealthState`, `Program.cs:91`) и
     передавать его в `DeliverAndConfirmAsync` в обоих вызовах
     (`AddAsync`, `ResumeAsync`); при необходимости принимать `progress` в
     `TickAsync` и отмечать итерации по членам. Добавить юнит-тест, что
     `DeliverAndConfirmAsync` вызывает `Mark()` на каждой итерации ожидания
     (и что `MembershipProcess` передаёт ненулевой прогресс).
   - **Доказательство:**
     `MembershipProcess.cs:180`:
     `var delivered = await passwordDelivery.DeliverAndConfirmAsync(k, progress: null, ct);`
     `MembershipProcess.cs:229`:
     `var delivered = await passwordDelivery.DeliverAndConfirmAsync(member.K, progress: null, ct);`
     `PasswordDeliveryProcess.cs:69`:
     `progress?.Mark(); // heartbeat исполненной итерации ожидания`
     `EtcdNodeLoopsVitality.cs:10-16`:
     `var staleAfter = TimeSpan.FromSeconds(Math.Max(1, watchdog.Multiplier) * Math.Max(1, watchdog.CheckIntervalSec)); ... new LoopHeartbeat("reconcile", snap.LastReconcileActivity ?? snap.LastReconcileTick, staleAfter)`.
     `PasswordDeliveryProcess.cs:83`: `await Task.Delay(1000, ct);` — цикл до `deadline = clock.GetUtcNow().AddSeconds(options.NodeBootSec)`.

3. **N3. [Средняя] Managed env-фоллбек при auth-ошибке/learner-503 возвращается без fail-fast проверки env**
   - **Где:** `src/DataCluster.EtcdNode.App/Options.cs:346-349,362-364`;
     `src/DataCluster.EtcdNode.App/Program.cs:390-398`.
   - **Почему дефект:** для роли `Managed` проверка `EnsureValid` выполняется
     только после успешного чтения `/settings/**` и merge
     (`Options.cs:346-347` пропускает её до range, `:379` — после merge). В
     ветке отказа range с auth-ошибкой или learner-503 код возвращает
     `options` (сырой env-фоллбек) без какой-либо валидации (`:362-364`).
     Поэтому у managed при включённом auth etcd (и до promote — learner)
     невалидные env-значения порогов/циклов/слепков/watchdog (например,
     `ETCDNODE_THRESHOLDS__NODE_BOOT_SEC=0` или `300`) не роняют старт
     fail-fast, вопреки плану задачи 6 п.3 («настоящие конфигурационные
     ошибки (невалидный `ETCDNODE_ROLE`, пустые имя/advertise-URL,
     невалидные env-значения порогов/циклов/слепков, битый PEM) — по-прежнему
     fail-fast до старта»). После auth `LoadAsync` с кредами отвергнет такой
     набор, `Program.cs:390-394` залогирует ошибку и всё равно откроет гейт
     (`:398`) со старым невалидным снапшотом; циклы/провижининг будут
     работать с нулевыми/выходящими за лимиты значениями. Для external
     проверка до range есть (`:346-347`), поэтому дефект только у managed.
   - **Правка:** для managed в ветке env-фоллбека валидировать применимые к
     env инварианты (имя, advertise-URL, пороги, циклы, watchdog-гард,
     слепки) до возврата `options`; пропускать только `DockerTopology`,
     которая у managed приходит из `/settings/**` (или валидировать её
     отдельно после reload). Добавить тест: managed + `RangeError` auth/learner
     + невалидный порог/цикл → `InvalidOperationException` до старта.
   - **Доказательство:**
     `Options.cs:346-347`:
     `if (options.Role != EtcdNodeRole.Managed || insecure) EtcdNodeStartupChecks.EnsureValid(options);`
     `Options.cs:362-364`:
     `if (range.Error is DataCluster.Shared.Etcd.Client.EtcdHttpException http && (http.IsAuthError || http.IsLearnerUnsupported)) return options;`
     `Options.cs:379`: `EtcdNodeStartupChecks.EnsureValid(merged);` — только после успешного range.

4. **N4. [Средняя] После `ETCD_AUTH_REJECTED` новый пароль не применяется: `OfferPassword` игнорирует отказ стора**
   - **Где:** `src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthProcess.cs:119-132,343-352`;
     `src/DataCluster.EtcdNode.App/Api/Operations/PasswordHandler.cs:87-102`;
     `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/EtcdAuthProcessTests.cs:225-251`.
   - **Почему дефект:** канон `g-etcd-auth.md` §2/§5 требует при
     `ETCD_AUTH_REJECTED` ждать новый пароль и проверять его («новый пароль →
     `ETCD_AUTH_VERIFYING`»). Но `EtcdCredentialStore.Set` при уже
     установленном другом пароле возвращает `false` без изменения, а
     `EtcdAuthProcess.OfferPassword` результат игнорирует
     (`_store.Set(AccountUser, password);`) и всё равно ставит
     `_pendingPassword = true`; далее `StepAuthRejectedAsync` переводит в
     `EtcdAuthVerifying`, и gateway проверяет **старый** пароль. Через API
     новый пароль вообще не доставить: `PasswordHandler` при заполненном
     сторе возвращает 409 на любой другой пароль. Единственный тест
     `RejectedPassword_Waits_AndRetriesOnNewOffer` вызывает `OfferPassword`
     напрямую и проверяет лишь, что `RangeAsync` вызван повторно; в
     `FakeAuthGateway` пароль не проверяется, поэтому тест не замечает, что
     проверяется прежнее значение. Итог: ошибочно введённый первым пароль
     необратимо фиксируется в памяти процесса (верный пароль — 409, новый —
     тоже 409), и переход «новый пароль → проверка нового пароля» из `g` §2/§5
     не работает; канон `10-etcd-auth.md` §5/§7 («другой пароль — 409 без
     изменения», «сброса пароля без старого пароля нет») и `g` §5
     противоречат друг другу.
   - **Правка:** определить политику и привести код/канон к ней: либо при
     `ETCD_AUTH_REJECTED` разрешить замену кредов (например, сбрасывать стор
     или разрешать `OfferPassword` замену только после отказа, согласовав с
     `10` §5/§7), либо зафиксировать в `g` §5, что после неверного пароля
     смена невозможна и требуется перезапуск/оператор; в любом случае
     `OfferPassword` должен учитывать результат `Set` (не сигналить о
     принятии пароля, который не сохранён), а тест — проверять фактический
     пароль, уходящий в проверку.
   - **Доказательство:**
     `EtcdCredentialStore.cs:34-41`: `if (this.password is not null && (this.user != user || this.password != password)) return false; ... this.password = password; return true;`
     `EtcdAuthProcess.cs:124`: `_store.Set(AccountUser, password);` — результат отброшен.
     `EtcdAuthProcessTests.cs:247-250`: `process.OfferPassword("another-password"); await process.TickAsync(ct); ... gateway.RangeCalls.Should().BeGreaterThan(rangeCallsBefore);` — проверяется только счётчик вызовов, не значение пароля.
     Канон `arch/etcdnode/processes/g-etcd-auth.md:38`: «`ETCD_AUTH_REJECTED` ... новый пароль → `ETCD_AUTH_VERIFYING`»; §5 строка 98: «Неверный пароль — `ETCD_AUTH_REJECTED`; ждать новый пароль (повтор — по новому паролю, §2)».

5. **N5. [Средняя] Гонка в `PasswordHandler`: два одновременных разных пароля оба получают 200**
   - **Где:** `src/DataCluster.EtcdNode.App/Api/Operations/PasswordHandler.cs:87-102`;
     `src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthProcess.cs:119-132`;
     `src/DataCluster.Shared.Etcd/Client/EtcdCredentialStore.cs:28-43`.
   - **Почему дефект:** проверка `if (!store.HasValue)` и последующая
     установка через `offerPassword(password)` не атомарны. Два
     параллельных POST с разными паролями при пустом сторе оба проходят
     `!HasValue`, оба вызывают `OfferPassword`; `_store.Set` первого
     возвращает `true`, второго — `false` (стор сохраняет первый пароль), но
     `OfferPassword` игнорирует результат, ставит `_pendingPassword` и
     `PasswordHandler` обоим отвечает 200 и логирует «принят (первая
     установка)». Второй клиент получает 200 за пароль, который не
     установлен; контракт `10` §5 «другой пароль при уже установленном —
     409 без изменения» нарушается в конкурентном сценарии (REVIEW §5.3:
     гонок на общем состоянии быть не должно).
   - **Правка:** сделать установку атомарной: в обработчике вызывать
     `store.Set("root", password)` (или сделать `OfferPassword` возвращающим
     результат `Set`) и только при успешной установке/совпадении отвечать
     200, иначе 409; сигнал процессу подавать только после успешного `Set`.
     Добавить тест с параллельными запросами (или прямой вызов с
     перехватом между `HasValue` и `Set`).
   - **Доказательство:**
     `PasswordHandler.cs:87-91`:
     `if (!store.HasValue) { offerPassword(password); logger?.LogInformation("etcd password: принят (первая установка)"); return Result.Success(); }`
     `EtcdAuthProcess.cs:124`: `_store.Set(AccountUser, password);` (без проверки возврата).
     `EtcdCredentialStore.cs:34-36`: при другом значении `return false` без изменения.

6. **N6. [Средняя] Такт `EtcdAuthProcess.RunAsync` захардкожен 5 с вместо `ScanIntervalSec`**
   - **Где:** `src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthProcess.cs:30-33,169-170`;
     `src/DataCluster.EtcdNode.App/Options.cs:148`.
   - **Почему дефект:** план §3.1 и задача 2 п.1 задают такт процесса —
     `ScanIntervalSec` (существующий бюджет; «новых таймеров нет»), а
     задача 6 п.4/§3.4 — повтор тактом автомата. Код вводит новый жёстко
     заданный `RunPollInterval = TimeSpan.FromSeconds(5)` и не использует
     `ScanIntervalSec` из конфигурации (env или `/settings/**`). При
     нестандартном `ETCDNODE_LOOPS__SCAN_INTERVAL_SEC` (например, 1 или 10)
     повторная проба auth после включения auth, обнаружение уже включённого
     auth и повтор `AUTH_PROBE` после promote идут с чужим интервалом;
     изменение `ScanIntervalSec` live не влияет на процесс. Это также новый
     численный таймер вне бюджета канона (гейт §6.9 «новых численных
     бюджетов нет»).
   - **Правка:** передавать интервал такта из `options.Loops.ScanIntervalSec`
     (через параметр конструктора или `Func<TimeSpan>`), убрать
     `RunPollInterval`; при желании сохранить защиту от нулевого значения
     (`Math.Max(1, ...)`). Обновить комментарии и тесты.
   - **Доказательство:**
     `EtcdAuthProcess.cs:30-33`: `// Интервал фонового цикла RunAsync: ... Внутренний интервал цикла — не бюджет фикстуры (§7 риска 7: бюджеты бутстрапа фикстур не трогаем). private static readonly TimeSpan RunPollInterval = TimeSpan.FromSeconds(5);`
     `EtcdAuthProcess.cs:169-170`: `using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(RunPollInterval);`
     План §3.1: «Такт процесса — `ScanIntervalSec` (существующий бюджет; новых таймеров нет)».

7. **N7. [Низкая] Устаревший комментарий в `EtcdCredentialStore`: учётка названа `etcdnode`**
   - **Где:** `src/DataCluster.Shared.Etcd/Client/EtcdCredentialStore.cs:3-4`.
   - **Почему дефект:** после решения 8.4 (задача 0b) единственная учётная
     запись etcd — `root` (`10-etcd-auth.md` §2), а комментарий утверждает
     «единственная учётная запись — etcdnode + пароль». Вводит в
     заблуждение при чтении кода и расходится с каноном (REVIEW §5.5:
     устаревшие комментарии обновляются вместе с кодом). Рантайм не затронут.
   - **Правка:** заменить `etcdnode` на `root` в комментарии. (В
     `EtcdGatewayAuthTests.cs:38` `"etcdnode"` — лишь значение по умолчанию
     тестового хелпера для generic-шлюза, не учётка etcd; допустимо, но
     можно заменить на `root` для единообразия.)
   - **Доказательство:** `EtcdCredentialStore.cs:3-4`:
     `// Креды etcd в памяти процесса (arch/etcdnode/10-etcd-auth.md §2): единственная // учётная запись — etcdnode + пароль; на диске кредов нет нигде.`

8. **N8. [Низкая] Мёртвые публичные типы `SeedBootstrapOutcome`/`SeedBootstrapResult`**
   - **Где:** `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs:9-20`.
   - **Почему дефект:** после удаления синхронного `ExecuteAsync` (задача 6)
     эти enum/record не используются ни в `src/`, ни в тестах (проверено
     `grep -rn "SeedBootstrapOutcome\|SeedBootstrapResult" src` — только их
     объявления; в `docs/` — одно упоминание в плане). Фазы вернули другие
     типы (`SeedMemberCheckResult`, `Result<int>`), вопреки плану задачи 5
     п.2 («Результат фаз — те же `SeedBootstrapResult`/`SeedBootstrapOutcome`»).
     Мёртвый публичный API и лишний контракт (REVIEW §5.4).
   - **Правка:** удалить оба типа (и обновить план/документацию, если на них
     ещё ссылаются) либо, если они нужны как контракт, привести фазы к ним.
   - **Доказательство:** `SeedBootstrapProcess.cs:10,20`:
     `public enum SeedBootstrapOutcome { Written, OtherMembersPresent }`,
     `public sealed record SeedBootstrapResult(SeedBootstrapOutcome Outcome, int WrittenKeys);`
     `SeedBootstrapProcess.cs:54,70`: `Task<Result<SeedMemberCheckResult>> CheckMembersAsync`, `Task<Result<int>> WriteMissingAsync`.

9. **N9. [Низкая] Канон `05-membership.md` §2 сохранил устаревшее «не подтвердил auth — член выводится»**
   - **Где:** `arch/etcdnode/05-membership.md:50-53` (в том же §2, где
     строки 33-48 уже говорят о подтверждении доставки пароля HTTP 200 и о
     проверке кредов агентом только после promote).
   - **Почему дефект:** формулировка «узел не поднялся в бюджете или не
     подтвердил auth — член выводится» противоречит обновлённому смыслу
     того же раздела и `a-membership` A5 («не получил подтверждения доставки
     в бюджете — член выводится»): до promote агент — learner и подтвердить
     auth не может; выводится он при отсутствии подтверждения доставки (200)
     или подъёма. Читатель канона получает два разных критерия отката в
     одном разделе.
   - **Правка:** заменить в строках 51-52 «или не подтвердил auth» на «или
     не получил подтверждения доставки пароля (200) в бюджете» (ссылка на
     `g` §3 уже есть выше в §2).
   - **Доказательство:** `05-membership.md:50-53`:
     `**Learner не голосует** ... Отказы откатываются: member-add не прошёл — листы узла удаляются; узел не поднялся в бюджете или не подтвердил auth — член выводится, повтор следующим тиком с новым номером.`

10. **N10. [NIT] Тест идемпотентности `AuthEnable` моделирует несуществующий ответ etcd; ветка `IsAuthAlreadyEnabled` недостижима**
    - **Где:** `src/tests/DataCluster.Shared.Etcd.UnitTests/Client/EtcdGatewayAuthTests.cs:212-230`;
      `src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs:53-54,375`.
    - **Почему дефект:** по факту зонда etcd v3.5.21 повторный
      `/v3/auth/enable` с валидным токеном отвечает 200
      (`/tmp/datacluster-stage3-checks/probe-etcd-token3.log:12`: «auth/enable
      повтор => 200»). Тест же подсовывает тело `"etcdserver: auth already
      enabled"`, которое etcd не выдаёт; ветка catch по строке `auth already
      enabled` (`IsAuthAlreadyEnabled`) на практике не срабатывает. Вреда
      нет (реальный повтор и так 200), но тест проверяет фиктивную ошибку, а
      не фактическое поведение etcd; строка `IsAuthAlreadyEnabled` создаёт
      ложное впечатление о механике.
    - **Правка:** в тесте использовать фактический ответ 200 на повтор
      (плюс, при желании, отдельный тест на catch с документированным
      запасным текстом); убрать/переименовать `IsAuthAlreadyEnabled` или
      пометить его как defensive для нестандартного ответа.
    - **Доказательство:** `EtcdGatewayAuthTests.cs:219`:
      `: (400, """{"error":"etcdserver: auth already enabled","code":9}"""),`
      `EtcdGateway.cs:53-54`: `public bool IsAuthAlreadyEnabled => body.Contains("auth already enabled", StringComparison.OrdinalIgnoreCase);`
      Зонд `probe-etcd-token3.log:12`: `верный токен: auth/enable повтор => 200`.

## Итог

Реализация этапа 3 в целом соответствует принятому плану, спеке и канону:
канон-правки задач 0/0b внесены первыми и согласованы; `EtcdCredentialStore`/
`IEtcdGateway`/`EtcdGateway`, автомат `EtcdAuthProcess` (11 состояний),
`POST /api/etcd/password` без зависимости от etcd, env/декларация,
`EtcdNodeSpecBuilder` (7 ключей), `EtcdNodeNeighborClient`, доставка пароля
с подтверждением по HTTP 200 и гейт promote в `AddAsync`/`ResumeAsync`,
вариант A (env-фоллбек, reload, гейт циклов), learner-фикс и канон-уточнения
реализованы; интеграционные фикстуры и `PasswordEndpointTests` покрывают
auth-путь; гейты §6 по логам зелёные (Release 0/0, юнит-серии 119/389/70/82/
28/96/110 без сбоев и скипов, `E2ePrepare` — три образа, интеграция 62/0/0,
зачистка и телеметрия в порядке); утечки пароля в логи/ответы/исключения не
найдено.

Однако принять этап сейчас нельзя: **1 критичное** замечание (N1 — временный
CA остаётся доверенным у seed при уже включённом auth, противоречит
`10-etcd-auth.md` §3 и `09-api-sections.md` §4), **1 высокая** (N2 — отсутствие
heartbeat в гейте доставки пароля ведёт к сносу лидера watchdog'ом вместо
повтора в бюджете `NodeBootSec` и отката), **4 средних** (N3 — managed
env-фоллбек без fail-fast валидации env; N4 — новый пароль после
`ETCD_AUTH_REJECTED` фактически не применяется; N5 — гонка в `PasswordHandler`
с двумя 200 на разные пароли; N6 — такт `RunAsync` захардкожен вместо
`ScanIntervalSec`), **3 низких** (N7 — устаревший комментарий `etcdnode` в
`EtcdCredentialStore`; N8 — мёртвые `SeedBootstrapOutcome/Result`; N9 —
устаревшая фраза «не подтвердил auth» в `05-membership.md` §2) и **1 NIT**
(N10 — тест enable-идемпотентности на несуществующем тексте etcd).
Требуются правки кода/канона и повторное ревью; тяжёлые прогоны после правок
— по гейту §6.
