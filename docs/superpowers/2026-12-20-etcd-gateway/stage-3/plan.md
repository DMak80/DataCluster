# Этап 3 — Аутентификация etcd + бутстрап пароля: план

Ветка задачи: `feat-etcd-gateway`.
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
План этапа 1 (образец канона): [`../stage-1/plan.md`](../stage-1/plan.md).
План этапа 2 (образец кодового этапа и «передачи»): [`../stage-2/plan.md`](../stage-2/plan.md).
Этап: 3 — «Аутентификация etcd + бутстрап пароля» (код агента EtcdNode).
Зависимость: этап 1 [→ 1] — принят (коммит `b7e27a3`, канон `arch/etcdnode/**`:
`07`, `09`, `10`, процессы `g`, `h`, `enums` §6–§8).
Статус: план на ревью.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Исходное состояние и расхождения](#2-исходное-состояние-и-расхождения)
3. [Контрактные решения плана](#3-контрактные-решения-плана)
4. [Карта «спека → задачи»](#4-карта-спека--задачи)
5. [Задачи](#5-задачи)
6. [Проверки (гейты)](#6-проверки-гейты)
7. [Риски и непроверенное](#7-риски-и-непроверенное)
8. [Вопросы](#8-вопросы)
9. [Передача этапу 4](#9-передача-этапу-4)

## 1. Цель и границы этапа

### 1.1. Цель

Кодовый этап ядрового трека: агент EtcdNode начинает работать с
аутентифицированным etcd. Состав — ровно пункты спеки §7 «Этап 3»:

1. приём пароля операцией `POST /api/etcd/password` (проверка клиентского
   серта: временный CA на фазе бутстрапа seed, CA контура — после;
   правила приёма — [`arch/etcdnode/09-api-sections.md`](../../../../arch/etcdnode/09-api-sections.md)
   §4, коды — [`arch/etcdnode/10-etcd-auth.md`](../../../../arch/etcdnode/10-etcd-auth.md)
   §5);
2. включение auth и создание учётки `root`/роль `root` (`10` §6;
   имя учётки — решение 8.4);
3. автомат аутентификации всех ролей и бутстрап seed по
   [`arch/etcdnode/processes/g-etcd-auth.md`](../../../../arch/etcdnode/processes/g-etcd-auth.md):
   проба auth → пароль → member check → auth → bootstrap-записи →
   переключение доверия API;
4. раздача пароля узлам: лидер выдаёт пароль `POST /api/etcd/password`
   managed/external-членам (создание — в бюджете `NodeBootSec` до promote;
   повтор — каждый тик `ReconcileLoop`; `g` §3, `10` §3);
5. запись API-входных точек в декларацию `adminpanel`
   (`ADMINPANEL_API__ENDPOINTS__0..N` —
   [`arch/etcdnode/00-etcd-contract.md`](../../../../arch/etcdnode/00-etcd-contract.md)
   §6.1);
6. env managed-узла с TLS-материалом API и внутренним клиентским сертом
   ([`arch/etcdnode/01-agent.md`](../../../../arch/etcdnode/01-agent.md) §3) —
   без него managed-узел не может поднять API и принять пароль;
7. наблюдаемость auth (`10` §8): секция `etcd-reachable` `/healthz` —
   аутентифицированный range; метрика `etcdnode_api_operations_total`
   включает операцию `password`.

### 1.2. Что НЕ делается

- Секции API и общая CN-авторизация (`/api/admin-panel/*`, `/api/etcd/*`
  по секциям, 403/404 по разделам), переезд операций, `POST /api/etcd/stop`,
  удаление `POST /api/restart` и `GET /api/config` — этап 4. На этапе 3
  существующие маршруты (`PUT /api/etcd/config`, `GET /api/config`,
  `POST /api/restart`) остаются как есть; новая авторизация — только
  бутстрап-исключение для `POST /api/etcd/password` (`09` §4).
- `GET /api/discovery/nodes` — этап 5; `/api/admin-panel/*` — этап 6.
- Политика контейнеров (отказ от docker-политики перезапуска) и клиентский
  сертификат панели через e-services — этап 7.
- Код StartupPanel (пароль оператора, временный CA, публикация seed на host
  loopback) — этапы 8–9; код AdminPanel — этапы 10–11.
- Харнесс в роли seed целиком (харнесс записывает все ключи конфигурации,
  минуя панель и настоящий seed) и интеграционная приёмка по покрытиям §6.2
  — этапы 12–13. На этапе 3 — харнесс с auth (задача 9; ответ 8.1): сам
  включает auth etcd, заводит учётку `root`, раздаёт агентам тестовый
  пароль; гейт EtcdNode-кода на этапе 3 ПОЛНЫЙ — интеграционные серии
  исполняются на этапе 3.
- Новые численные бюджеты, новые ключи etcd, новые метрики/состояния вне
  `enums` §6–§8, P/Invoke, правки `deploy/`, `docker/`, панелей.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Все задачи §5 выполнены; гейт EtcdNode-кода (AGENTS.md) пройден:
   Release-сборка → юнит-серии → `DataCluster.E2ePrepare` (образ etcdnode)
   → интеграционные серии — отдельными командами, на свежем Release, вывод
   в файлы логов.
2. Пароль etcd: живёт только в памяти процесса; `grep -rn
   "ETCDNODE_ETCD_PASSWORD" src/` пуст; пароль не пишется в логи, ответы
   API, etcd, env (гейты §6).
3. Бутстрап seed соответствует порядку `10` §4 / `g` §4: member check ДО
   записей; auth ДО bootstrap-записей; переключение доверия — после
   записей (`BOOTSTRAP_WRITE` → `OnTrustSwitch` → `SwapToContourCa`), а при
   обнаружении уже включённого auth у seed (`AUTH_PROBE`/re-probe →
   `ETCD_AUTH_ENABLED`) — немедленный `SwapToContourCa` (не дожидаясь
   `BOOTSTRAP_WRITE`; N1, N12).
4. Декларация `adminpanel` пишется с `ADMINPANEL_API__ENDPOINTS__0..N`
   (`00` §6.1); старого имени `ADMINPANEL_ETCD__ENDPOINTS` в коде EtcdNode
   не осталось.
5. Правки канона (ответы 8.1, 8.2 — задача 0; уточнение по итогам
   задачи 8/9 — `g` §3, `05-membership` §2, `a-membership` A2/A5,
   `01-agent` §4 при необходимости; `05-membership` §6 — транспорт
   member-API при auth: мутации — client URL лидера etcd, чтения/status/
   member list — localhost, `a-membership` A0/A5 — ссылкой,
   `d-seed-lifecycle` §3 — ссылкой при изменении транспорта remove seed;
   уточнение `10` §2/`06` §1 — maintenance Status не требует
   аутентификации: status-пробы без auth, member list — с кредами `root`,
   снимок — с токеном к localhost своего узла; факт — единственный источник
   `10` §2; гейт лидерства — `08-operability` §1 (лидер-клейм
   `/etcd/leader` берёт и удерживает только агент, чей локальный etcd —
   лидер etcd-кластера; статус/экспорт/бэкап — только к локальной ноде
   `http://localhost:2379`), `01-agent` §1/§2/§4, `processes/c-snapshot-export` F)
   внесены ПЕРВЫМИ (до кода), ссылки/значения согласованы с кодом;
   клиентские API-мутации — единственный источник правила адресации:
   `07-api` §2 «Эндпоинты», подраздел «Декларация состава» (txn записи
   `/etcd/config` адресуется клиентскому URL лидера etcd напрямую, чтения —
   к локальному etcd, лидер не определён/недоступен — 503); в
   `08-operability` §1 это правило НЕ добавляется; ссылки на `08` §1 как на
   источник правила API-мутаций убраны из `07-api.md` и комментариев
   (`EtcdLeaderEndpoint.cs`, `PutEtcdConfigHandler.cs`,
   `EtcdNodeApiFactory.cs`, `PutEtcdConfigHandlerTests.cs`);
   `01-agent` §2 и `README` дополнены исключением: клиентские API-мутации
   (txn `/etcd/config`) — на клиентский URL лидера etcd напрямую (ссылка на
   `07-api` §2 «Декларация состава»), member-мутации — на лидера
   (`05-membership` §6), координация/чтения/статус/экспорт/бэкап —
   localhost, обслуживание compact+defrag — по членам; уточнения по
   замечаниям N13–N16 — `processes/c-snapshot-export` F, `README`
   (лидерство; статус/экспорт/бэкап localhost), `08-operability` §1
   (таблица циклов); замечания пятого прохода N17–N20 — правки
   канона/ссылок/перечня (поведение не менялось).
6. `git status --short` показывает только: `src/DataCluster.EtcdNode.*`,
   `src/DataCluster.Shared.Etcd/**`, `src/tests/DataCluster.EtcdNode.*`,
   `src/tests/DataCluster.Shared.Etcd.UnitTests/` (тесты задачи 1),
   файлы канона этапа 3 — 19 файлов (сверено с `git diff --name-status
   9c0cc5b..HEAD -- arch/` — 20 файлов: 17 `arch/etcdnode/**` +
   `arch/README.md` + `arch/startup-panel/03-startup-process.md` +
   `arch/startup-panel/05-deployment.md`): `arch/etcdnode/00-etcd-contract.md`,
   `arch/etcdnode/01-agent.md`, `arch/etcdnode/02-snapshots.md`,
   `arch/etcdnode/03-restore.md`, `arch/etcdnode/05-membership.md`,
   `arch/etcdnode/06-node-supervision.md`, `arch/etcdnode/07-api.md`,
   `arch/etcdnode/08-operability.md`, `arch/etcdnode/09-api-sections.md`,
   `arch/etcdnode/10-etcd-auth.md`, `arch/etcdnode/README.md`,
   `arch/etcdnode/processes/a-membership.md`,
   `arch/etcdnode/processes/b-node-supervisor.md`,
   `arch/etcdnode/processes/c-snapshot-export.md`,
   `arch/etcdnode/processes/d-seed-lifecycle.md`,
   `arch/etcdnode/processes/enums.md`,
   `arch/etcdnode/processes/g-etcd-auth.md`, `arch/README.md`,
   `arch/startup-panel/03-startup-process.md` (оба — коммит `4abf0f2`,
   правки учётки `root`); двадцатый файл
   `arch/startup-panel/05-deployment.md` — отдельный док-коммит `aa5f7f1`
   (runtime 10.0 → 11.0), вне этапа 3, в файлы этого этапа не входит;
   и файлы этого этапа `plan.md`, `review.md`. Фактические файлы правки
   этапа (сверено с реализацией): `MembershipProcess.cs`,
   `SeedLifecycleProcess.cs` (`EtcdNode.Core/Provisioning/Processes/`),
   `EtcdLeaderEndpoint.cs` (`EtcdNode.Core/Etcd/` — новый общий резолвер
   лидера etcd для мутаций: `FromMembers`/`ResolveAsync`; на него
   переведены `MembershipProcess` и `SeedLifecycleProcess`),
   `EtcdLeaderGate.cs` (`EtcdNode.Core/Etcd/`), `EtcdGateway.cs`
   (`Shared.Etcd/Client/`), `ClaimStore.cs`
   (`Shared.Etcd/Coordination/` — `ReleaseLeaderAsync`),
   `PutEtcdConfigHandler.cs` (`EtcdNode.App/Api/Operations/` — txn
   `/etcd/config` на client URL лидера etcd напрямую, чтения — локальные
   endpoints), `ReconcileLoop.cs`/`SnapshotLoop.cs`
   (`EtcdNode.App/Loops/` — гейт лидерства, `SnapshotLoop` — `[Localhost]`
   для статуса/экспорта/бэкапа и C4 по членам), `Program.cs` (DI
   `EtcdLeaderGate`), `ApiTrustSlot.cs` и
   `TlsEndpoints.cs` (`EtcdNode.App/Api/` — комментарии N12), тесты
   `MembershipProcessLeaderEndpointTests.cs`,
   `MembershipProcessProgressTests.cs`, `PasswordDeliveryProcessTests.cs`,
   `SeedLifecycleProcessTests.cs` (`EtcdNode.UnitTests/Provisioning/`),
   `PutEtcdConfigHandlerTests.cs` (`EtcdNode.UnitTests/App/` — +5:
   txn на `ClientUrls[0]` лидера, чтения только localhost, нет лидера/
   пустой client URL → Failed без txn, отказ txn на лидере → одна попытка
   на URL лидера без localhost), `EtcdLeaderGateTests.cs`
   (`EtcdNode.UnitTests/Core/` — +7),
   `CoordinationTests.cs` (`Shared.Etcd.UnitTests/Coordination/` — +1
   `ReleaseLeaderAsync`), `EtcdGatewayAuthTests.cs`
   (`Shared.Etcd.UnitTests/Client/`),
   `MembershipProcessTests.cs` (`EtcdNode.IntegrationTests/Membership/`),
   `EtcdNodeApiFactory.cs` (`EtcdNode.IntegrationTests/Api/` —
   `LocalhostRewritingGateway` рерайтит client URL лидера
   `http://etcd-seed:2379` на endpoint фикстуры).
   Ускорение интеграционных тестов — коммит `00d47e0` (только тестовые
   файлы; продуктовый код и бюджеты/дедлайны не менялись):
   `EtcdNodeEnvironment.cs`, `SnapshotAgentTests.cs`,
   `MembershipProcessTests.cs`, `SettingsFromEtcdTests.cs`
   (`src/tests/DataCluster.EtcdNode.IntegrationTests/`).
   После ускорения — закрытие N21 (`stage3-impl-11`, не закоммичено):
   только `MembershipProcessTests.cs` — Orphan-ретрай 15→60 попыток при
   паузе 500 мс (эффективный бюджет 30 с сохранён), комментарий теста
   обновлён; продукт/бюджеты не менялись (задача 9 п.8).
   `src/DataCluster.Shared.Tls/**` (middleware 401-политики —
   НЕ меняется, новая EtcdNode-политика живёт в `EtcdNode.App`), панели
   (`AdminPanel.*`, `StartupPanel.*`), `deploy/`, `docker/` не менялись.
7. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Исходное состояние и расхождения

### 2.1. Что уже есть в коде (вход этапа 3)

Структура подтверждена чтением worktree (ветка `feat-etcd-gateway`):

- `src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs` — HTTP-клиент etcd
  (`/v3/*` grpc-gateway): range/put/delete/txn/lease/status/member/alarm/
  compact/defrag/snapshot. БЕЗ аутентификации: кредов нет, auth-операций
  (`/v3/auth/*`) нет, токен не передаётся.
- `src/DataCluster.EtcdNode.App/Program.cs` — порядок старта: загрузка
  env-конфигурации → (seed) СИНХРОННЫЙ `SeedBootstrapProcess` до поднятия
  API → чтение серверного серта → Kestrel → hosted-циклы
  (`KeepaliveLoop`, `ReconcileLoop`, `SnapshotLoop`, `SettingsPollerHost`)
  стартуют безусловно. Автомата auth нет; пароля нет; гейта циклов нет.
- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` — маршруты:
  `PUT /api/etcd/config`, `GET /api/config`, `POST /api/restart`;
  `EtcdApiMetrics` — операции `put-etcd-config`, `get-config`.
- `src/DataCluster.Shared.Tls/ClientCertAuthMiddleware.cs` — 401-политика:
  клиентский серт валиден по цепочке к единому `ClientCa`
  (`ClientCertAuthOptions`, статический синглтон); CN не извлекается;
  секций нет (это этап 4). Используется только EtcdNode (`Program.cs:280`)
  и in-memory-тестом `MtlsApiTests`.
- `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs` — Kestrel mTLS-грань;
  `ClientCertAuthOptions` регистрируется со статическим CA.
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs`
  — member check → запись отсутствующих `/settings/**`
  (`SettingsStore.WriteMissingAsync`) → ключ `/workers/api_tls/etcdnode` →
  декларация `/etcd/config` (txn `version==0`). Auth-фазы нет;
  `/workers/api_tls/clients/etcdnode` не пишется.
- `src/DataCluster.EtcdNode.App/Options.cs` (`EtcdNodeEnv`) — разбор env;
  `TlsOptions` БЕЗ `ETCDNODE_API_TLS_CLIENT_CERT/KEY` и
  `ETCDNODE_BOOTSTRAP_CA_PEM`; `BuildSeedSettings` пишет декларацию
  `adminpanel` со СТАРЫМ именем `ADMINPANEL_ETCD__ENDPOINTS__{k-1}` =
  `http://etcd-node-{k}:2379` (без seed-эндпоинта); `RenderManagedEnv` —
  ровно `ETCDNODE_ROLE`.
- `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeSpecBuilder.cs` — env
  managed-узла: ровно `ETCD_ARGS` + `ETCDNODE_ROLE=managed` (TLS-материала
  нет — канон `01` §3 уже требует полный набор).
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`
  — `AddAsync`: add-learner → `EtcdNodeProvisioner.EnsureNodeAsync`
  (health-поллинг `StatusAsync` клиентской грани, бюджет `NodeBootSec`) →
  `PromoteAsync`. Выдачи пароля и подтверждения auth нет.
- `src/DataCluster.EtcdNode.App/Loops/{LeaderTick,ReconcileLoop}.cs` —
  фазы лидерского тика: facts → membership → supervisor → api-tls →
  services; фазы доставки пароля нет.
- `src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs` —
  `IssueServer`/`IssueClient` (CN, EKU, срок) — механизм выпуска сертов
  уже есть (используется `ApiTlsProcess`).
- Тесты: `src/tests/DataCluster.EtcdNode.UnitTests/**` (в т.ч.
  `EtcdNodeEnvTests`, `App/SettingsFromEtcdTests`, `App/EtcdNodeEnvRenderTests`,
  `Core/EtcdNodeSpecBuilderTests` — фиксируют СТАРЫЕ имена/env);
  `src/tests/DataCluster.EtcdNode.IntegrationTests/**` — контур из Трёх
  узлов образа `datacluster/etcdnode:dev`, роли `external`, etcd БЕЗ auth,
  клиентский серт фикстуры — CN `panel` (`EtcdNodeEnvironment.cs:188` и
  аналогично в остальных контурных фикстурах; CN `etcdnode` — только в
  in-memory `Api/MtlsApiTests.cs:35`); `POST /api/etcd/password` вне фазы
  бутстрапа требует серт CN `etcdnode` (`09` §2, `10` §5); host-порт
  client-грани node1 динамический.

### 2.2. Расхождения, которые закрывает этап 3

| # | Где сейчас | Что противоречит канону/спеке | Задача |
|---|---|---|---|
| 1 | `Shared.Etcd/Client/EtcdGateway.cs` — нет кредов и auth-операций | `10` §2/§6: аутентифицируемые вызовы — с кредами `root` (имя учётки — решение 8.4); maintenance Status — без аутентификации (`10` §2); auth включается в рантайме | 1 |
| 2 | `Program.cs` — auth-автомата нет; циклы стартуют безусловно | `g` §1–§2: процесс auth до циклов; `01` §4: порядок старта | 2, 6 |
| 3 | `ApiModule.cs` — нет `POST /api/etcd/password` | `07` §2, `10` §5, `09` §4 | 3 |
| 4 | `Options.cs` — нет `ETCDNODE_BOOTSTRAP_CA_PEM`, `ETCDNODE_API_TLS_CLIENT_CERT/KEY` | `01` §3 (env seed/managed/external) | 4 |
| 5 | `Options.cs:559-560` — `ADMINPANEL_ETCD__ENDPOINTS__*` = etcd-эндпоинты | `00` §6.1: `ADMINPANEL_API__ENDPOINTS__0..N` = API-эндпоинты (managed + seed) | 4 |
| 6 | `TlsEndpoints.cs`/`ClientCertAuthMiddleware` — единый статический CA; временный CA не принимается | `09` §4: бутстрап-исключение (временный CA, CN `seed`, только password); `10` §4 п.5: переключение доверия | 3, 6 |
| 7 | `EtcdNodeSpecBuilder.cs:39-43` — env managed без TLS-материала | `01` §3: managed-env = `ETCD_ARGS`, роль, `ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA,CLIENT_CERT,CLIENT_KEY}` | 7 |
| 8 | `SeedBootstrapProcess.cs` — нет auth-фазы и ключа `clients/etcdnode` | `10` §4 (auth ДО записей), `00` §1/§5 (seed пишет `clients/etcdnode` на бутстрапе при отсутствии), `09` §3 | 2, 5 |
| 9 | `MembershipProcess.AddAsync` и `ResumeAsync` — нет выдачи пароля и подтверждения доставки пароля до promote | `05` §2 / `a-membership` A5 (health-ожидание И подтверждение доставки пароля (HTTP 200)), A2 (перед promote — подтверждение доставки пароля и выдача пароля), `enums` §1 (`RUNNING` — voting; auth подтверждается после promote), `g` §3 | 8 |
| 10 | `LeaderTick`/`ReconcileLoop` — нет фазы доставки пароля | `g` §3: повтор каждый тик `ReconcileLoop` (перезапуски/repair) | 8 |
| 11 | Фикстура `EtcdNodeEnvironment` — etcd без auth, пароля нет | спека §6.1: фикстуры не подключаются к etcd «без пароля»; ответ 8.1: харнесс с auth — этап 3 | 9 |
| 12 | Юнит-тесты фиксируют старые имена (`ADMINPANEL_ETCD__ENDPOINTS`, минимальный managed-env) | п.4, п.5, п.7 таблицы | 4, 7, 9 |
| 13 | `EtcdApiMetrics` — операции без `password` | `10` §8: метрика включает `password` | 3 |
| 14 | `EtcdNodeHealth`/`ServiceProbes` — проба etcd идёт тем же gateway, что и все вызовы | `10` §8: `etcd-reachable` — аутентифицированный range (после cred-переключения gateway — автоматом; проверить, что проба использует DI-gateway с кредами) | 6 |

### 2.3. Расхождения вне этапа 3

- Канон `arch/etcdnode/**` принят на этапе 1 и проверен на полноту для
  этапа 3: контракты `09` §4, `10` §2–§8, `g` §1–§6, `01` §3–§4, `00` §1/§5/§6.1
  покрывают весь состав этапа. Исключения — правки канона ДО кода (задача 0,
  ответы 2026-12-21): пробел в `g` §2 (`ETCD_AUTH_DISABLED` у non-seed —
  дефект подтверждён, вопрос 8.2) и момент появления харнесса в `10` §3
  (харнесс с auth — этап 3, вопрос 8.1).
- Код панелей (`AdminPanel.*`, `StartupPanel.*`) читает старые env/контракты —
  их переводят этапы 8–11; на этапе 3 не трогается (расхождение
  временно: декларация EtcdNode уже пишет новые имена, панели их ещё не
  читают — это согласуется с графом спеки §7: этапы 10–11 идут после).
- `deploy/etcd`, `docker/etcdnode` — флагов auth нет и не появится: auth
  включается в рантайме агентом seed (`10` §1/§6).

## 3. Контрактные решения плана

Факты контрактов живут в каноне (этап 1); этот раздел фиксирует, КАК код
зеркалит канон, и решения, которых в каноне нет (механика). Дублирования
фактов нет: где можно — ссылка на канон-документ и раздел.

### 3.1. Автомат аутентификации — `EtcdAuthProcess` (зеркало `g`)

- Новый компонент `src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthProcess.cs`
  исполняет процесс `g` §2 для КАЖДОЙ роли: `ETCD_STARTING` → `AUTH_PROBE`
  (range без кредов: успех → `ETCD_AUTH_DISABLED`; auth-ошибка →
  `ETCD_AUTH_ENABLED`) → `ETCD_AUTH_VERIFYING` (проверка
  аутентифицированным range) → `ETCD_AUTHENTICATED` / `ETCD_AUTH_REJECTED`.
  Переходы — дословно `g` §2; значения состояний — C#-enum с именами по
  `enums` §6 (`EtcdAuthState`).
- `ETCD_AUTH_REJECTED`: etcd отверг пароль; смена пароля невозможна —
  другой пароль не сохраняется (`EtcdCredentialStore.Set` → false, 409 без
  изменения), повтор того же может быть предложен, проверяется сохранённый
  пароль; смена — только перезапуск процесса (пароль в памяти стирается)
  (`g` §2/§5, `10` §5/§7). `OfferPassword` учитывает результат `Set` и
  будит процесс только для сохранённого пароля.
- Ветка seed: `ETCD_AUTHENTICATED` → `MEMBER_CHECK` → `BOOTSTRAP_AUTH` →
  `BOOTSTRAP_WRITE` → `ETCD_AUTHENTICATED` (процесс завершён); другие
  члены в member list → `GRACEFUL_STOP` (docker-stop-примитив,
  HTTP-операция не используется — как в `g` §2; в коде уже есть:
  `SeedBootstrapProcess` + `IContainerSelfStop`).
- Такт процесса — `ScanIntervalSec` (существующий бюджет; новых таймеров
  нет): `EtcdAuthProcess.RunAsync` получает интервал из
  `options.Loops.ScanIntervalSec` (параметр конструктора/`Func<TimeSpan>`,
  не хардкод 5 с; `RunPollInterval` не вводится; N6). Отказы — по `g` §5
  (остаться и повторить; секрет в лог не пишется).
- Вход пароля: сигнал от API-обработчика password (задача 3): обработчик
  атомарно устанавливает пароль в `EtcdCredentialStore` (память; `Set`
  возвращает true при установке/совпадении, false при другом значении) и
  будит процесс только при успешной установке/совпадении; `OfferPassword`
  учитывает результат `Set` (N4/N5). Пароль не передаётся через параметры
  состояний/логи строкой.
- Выход: процесс завершается (успех) — `Program` открывает гейт циклов
  (задача 6); состояние процесса доступно для логов и `/healthz`
  (без секрета — `10` §8).
- Non-seed с `ETCD_AUTH_DISABLED`: повторная проба на каждом такте — etcd
  ответил auth-ошибкой → `ETCD_AUTH_ENABLED` (ответ 8.2 принят; канон
  правится ПЕРВЫМ — задача 0); лог «auth выключен вне свежего seed» — один
  раз на смену состояния.

### 3.2. Кред-хранилище и gateway с аутентификацией (`Shared.Etcd`)

- `EtcdCredentialStore` (новый, `Shared.Etcd/Client/`): память процесса —
  `(user, password)`; `Set` идемпотентен при том же значении, при другом —
  отказ (409-семантику решает обработчик); `TryGet`; пароль не попадает в
  `ToString`/логи/исключения.
- Канон уточнён (spec-first, до кода): `10-etcd-auth.md` §2 — maintenance
  Status не требует аутентификации (идёт без токена и без `authenticate`),
  остальные вызовы — с кредами/токеном, снимок — с токеном только к
  localhost своего узла; `06-node-supervision.md` §1 — health-проба
  (maintenance Status) без аутентификации, member list — с кредами `root`.
  Единственный источник факта — `10` §2 (здесь и в задачах — ссылка).
- Канон уточнён (гейт лидерства; spec-first, до кода; решение пользователя
  2026-12-22): `08-operability.md` §1 — «Лидер-клейм `/etcd/leader` берёт и
  удерживает только агент, чей локальный etcd — лидер etcd-кластера»:
  `/v3/maintenance/status` локальной ноды (localhost, без аутентификации) →
  `LeaderMemberId` равен ID своего члена member list (член по имени узла,
  `InstanceId`); не подтверждено (лидер etcd — другая нода/не известен, свой
  член не найден, локальный etcd не читается) — клейм не берётся, удерживаемый
  освобождается (`ClaimStore.ReleaseLeaderAsync`: del `/etcd/leader` + revoke
  lease + отмена leader-гварда); лидерские тики `ReconcileLoop`/`SnapshotLoop`
  идут через `EtcdLeaderGate.ReconcileLeadershipAsync`; статус и бэкап — только
  к локальной ноде (`http://localhost:2379`). `01-agent.md` §1/§2/§4 — лидер
  только на ноде etcd-лидера; статус/экспорт/бэкап (status/revision,
  статус-ключ, снятие слепка) — только localhost; обслуживание контура
   (compact+defrag каждого члена) — по client-граням членов из member list;
   потеря лидерства локальным etcd — клейм освобождается. `processes/
   c-snapshot-export.md` F — отказ localhost: тик работу не исполняет и
   статус не пишет; гейт лидерства освобождает удерживаемый клейм (снимает
   локальный lease/гвард, пытается удалить ключ `/etcd/leader` и отозвать
   lease через локальный etcd; при недоступном etcd — ключ/lease гаснут по
   TTL ≤ 15 с); работу и статус пишет новый лидер (N13); экспортёр несёт
   `[Localhost]` для статуса/экспорта, список членов — для C4 обслуживания.
   Обычные KV-операции внутренних циклов/lease/клеймов/`/etcd/instances`/
   `/etcd/api` — через локальный etcd `localhost:2379` (`01-agent.md` §2);
   клиентские API-мутации (например `PUT /api/etcd/config`, также
   `/api/admin-panel/config`) — на клиентский URL лидера etcd напрямую
   (решение пользователя 2026-12-22, 21:3x): лидер не определён/недоступен —
   503, без fallback на localhost; чтения — локальные endpoints; C4 — по
   членам (`02-snapshots.md` §5). Решения лида по трём открытым пунктам
   `stage3-impl-6` — §8.
- Канон уточнён (клиентские API-мутации → лидер etcd; spec-first, до кода;
  решение пользователя 2026-12-22, 21:3x; замечания пятого прохода
  N17–N19): единственный источник правила адресации клиентских API-мутаций
  — `07-api.md` §2 «Эндпоинты», подраздел «Декларация состава» — мутация
  (txn записи `/etcd/config`) адресуется клиентскому URL лидера etcd
  напрямую, чтения (member list, `/etcd/config`) — к локальному etcd;
  лидер не определён/недоступен — 503 (без fallback на localhost). В
  `08-operability.md` §1 это правило НЕ добавляется; ссылки на `08` §1 как
  на источник правила API-мутаций убраны из `07-api.md` и комментариев
  (`EtcdLeaderEndpoint.cs`, `PutEtcdConfigHandler.cs`,
  `EtcdNodeApiFactory.cs`, `PutEtcdConfigHandlerTests.cs`); в
  `EtcdLeaderEndpoint.cs` ссылки — по назначению на `07-api.md` §2
  «Декларация состава» / `05-membership.md` §6. `01-agent.md` §2 и
  `README.md` (строки ~34–36, ~104–105) дополнены исключением:
  клиентские API-мутации (txn `/etcd/config`) — на клиентский URL лидера
  etcd напрямую (ссылка на `07-api.md` §2 «Декларация состава»);
  member-мутации — на лидера (`05-membership.md` §6); координация/чтения/
  статус/экспорт/бэкап — localhost; обслуживание compact+defrag — по
  членам. Реализация: `EtcdLeaderEndpoint` (`Core/Etcd/
  EtcdLeaderEndpoint.cs`) — общий резолвер лидера etcd для мутаций:
  `FromMembers(members, LeaderMemberId)` (по уже прочитанным фактам) и
  `ResolveAsync(gateway, endpoints, ct)` (status localhost без auth →
  `LeaderMemberId` → member list → непустой `ClientUrls[0]`;
  неопределённость/ошибка → transient Failed без fallback на localhost);
  на него переведены `MembershipProcess` и `SeedLifecycleProcess`.
  `PutEtcdConfigHandler` — txn `/etcd/config` (создание по `version==0` или
  RMW по `mod_revision`, `created_unix` сохраняется) только на client URL
  лидера etcd напрямую; чтения (member list, `/etcd/config`) — локальные
  endpoints; лидер не определён/недоступен, отказ txn на лидере или
  проигранная гонка — 503.
- `EtcdGateway`: необязательный параметр конструктора —
  `EtcdCredentialStore?` (по умолчанию `null` → поведение прежнее:
  обратная совместимость для AdminPanel, фикстур, `WorkerApiCertReader`).
  При наличии кредов аутентифицируются все `/v3/*`-вызовы, КРОМЕ
  maintenance Status: `StatusAsync` (`/v3/maintenance/status`) ВСЕГДА идёт
  без аутентификации — ни токена, ни вызова `/v3/auth/authenticate`, —
  независимо от кредов (etcd v3.5.21: `authMaintenanceServer.Status`
  пропускает запрос без проверки; факт — `10` §2). Это все status-пробы:
  `EtcdNodeProvisioner.EnsureNodeAsync` (health-ожидание learner'а по
  `http://etcd-node-<k>:2379`), `NodeSupervisor.ObserveAsync`,
  `MembershipProcess.StatusFailoverAsync`, `ReconcileLoop`,
  `SnapshotLoop`/`Maintenance` — идут без токена и работают для learner'а;
  `EnsureNodeAsync` и его health-ожидание не меняются. `SnapshotSaveAsync`/
  `SnapshotAsync` (`/v3/maintenance/snapshot` требует auth) — с токеном
  своего endpoint, только к localhost своего узла (как и сейчас:
  `SnapshotLoop` C3 передаёт `[Localhost]`; `MaintainAsync` — compact/defrag
  с аутентификацией по endpoints, status — без аутентификации); stale-token
  retry — по своему endpoint (токен другого endpoint не используется и не
  сбрасывается). Обход learner-503 в `AuthenticateAsync` убран: там
  `IsLearnerUnsupported` не перехватывается; свойство
  `EtcdHttpException.IsLearnerUnsupported` остаётся для толерантности
  `EtcdNodeEnv.LoadAsync` (learner-503 стартового range своего узла).
  Механика (факт зондов etcd `v3.5.21` — реализовано в задаче 1; логи
  `/tmp/datacluster-stage3-checks/`): токен — заголовок
  `Authorization: <token>` БЕЗ Bearer (Bearer → 401; поле «token» в теле
  etcd не распознаёт); кэш токена НА КАЖДЫЙ endpoint (словарь
  endpoint→token; stale-token-retry и snapshot — по своему endpoint),
  обновление при auth-ошибке; grant — путь `/v3/auth/user/grant`
  («grant-role» → 404).
- Auth-операции (`IEtcdGateway`, стиль `Result<>`): `AuthUserAddAsync`,
  `AuthUserGrantRoleAsync` (роль `root` — предопределена etcd),
  `AuthEnableAsync`, `AuthStatusAsync`. Повторное включение/создание при
  уже существующих — идемпотентный успех (`10` §6): повтор `AuthEnable` с
  валидным токеном — фактический ответ etcd v3.5.21 200; ветка
  `auth already enabled` (`IsAuthAlreadyEnabled`) — defensive для
  нестандартного ответа (N10).
- Классификация auth-ошибок: хелпер `EtcdHttpException.IsAuthError` —
  по фактическим текстам etcd v3.5.21 (факт зондов, задача 1 п.4):
  `etcdserver: user name is empty`, `authentication is not enabled`,
  `user name already exists`, `authentication failed, invalid user ID or
  password`, `invalid auth token` — для `AUTH_PROBE` и состояний
  процесса.
- Транспорт member-API при включённом auth (решение лида, §7 п.14;
  канон — `05-membership` §6): мутирующие member-RPC (`MemberAddAsync`,
  `MemberRemoveAsync`, `MemberPromoteAsync`, включая откаты) адресуются
  клиентскому URL лидера etcd (`LeaderMemberId` из
  `/v3/maintenance/status` → член member list → его `ClientUrls[0]`) с
  кредами; member list/чтения — по-прежнему `http://localhost:2379` своего
  узла с кредами, status — `http://localhost:2379` без аутентификации
  (`10` §2); лидер не определён/недоступен —
  transient-отказ тика, повтор следующим тиком, без фолбэка на localhost.
  Причина (N11): при включённом auth peer-переадресация с follower'а на
  лидера etcd по peer-каналу теряет контекст аутентификации ТОЛЬКО у
  `promote` (`auth: user name is empty`) — `promote` через follower
  отвергается; `add`/`remove` идут через Raft-предложение и через follower
  работоспособны. По решению проекта все три (`add`/`remove`/`promote`)
  адресуются клиентскому URL лидера etcd единообразно, без fallback на
  localhost. Выбор endpoint — общий резолвер `EtcdLeaderEndpoint`
  (`FromMembers`/`ResolveAsync`; задача 8 п.6), на него переведены
  `MembershipProcess` (`LeaderEndpointAsync`/`MemberMutationAsync`) и
  `SeedLifecycleProcess`; gateway лишь несёт токен своего endpoint для
  аутентифицируемых вызовов (status — без токена).

### 3.3. Операция `POST /api/etcd/password` и бутстрап-исключение

- Маршрут в `ApiModule` (EtcdNode App), обработчик
  `Api/Operations/PasswordHandler.cs`. Коды и тело — `10` §5 / `07` §2
  (канон: 503 убран, коммит `4abf0f2`; обработчик не обращается к etcd —
  §8 вопрос 8.5): `200` (принят; повтор того же — идемпотентно), `400`
  (пустая строка), `409` (другой пароль при установленном — без
  изменения; после `ETCD_AUTH_REJECTED` смена пароля невозможна — смена
  только перезапуском, пароль в памяти стирается). Установка атомарна:
  обработчик вызывает `EtcdCredentialStore.Set("root", password)` и по его
  результату отвечает 200 (true — установлен/совпал) или 409 (false —
  другой уже установлен); сигнал процессу (`OfferPassword`) — только после
  успешного `Set`; два параллельных разных пароля → ровно один 200, другой
  409 (N4/N5). Пароль не логируется, не возвращается, не пишется на диск.
- Проверка серта (поведение — `09` §4): обработчик требует клиентский
  серт и сверяет CN: фаза бутстрапа (seed, auth ещё не включён,
  `ETCDNODE_BOOTSTRAP_CA_PEM` задан) — серт подписан временным CA, CN
  `seed`, ИНАЧЕ 403; после включения auth / на non-seed — серт подписан
  CA контура, CN `etcdnode`, ИНАЧЕ 403. Проверка цепочки — общей
  401-политикой (ниже).
- Общая 401/403-политика EtcdNode на этапе 3: новая middleware EtcdNode
  (`App/Api/EtcdNodeApiAuthMiddleware.cs`), ЗАМЕЛЯЕТ прямой
  `UseMiddleware<ClientCertAuthMiddleware>()` в пайплайне EtcdNode
  (`Shared.Tls.ClientCertAuthMiddleware` НЕ меняется — остаётся для
  других воркеров и `MtlsApiTests`): открытая зона (`/healthz`,
  `/metrics`; discovery появится на этапе 5) — pass-through; `/api/*` —
  серт обязателен (401, как сейчас); цепочка проверяется против
  актуального доверенного CA из `ApiTrustSlot`; на фазе бутстрапа seed
  слот держит ВРЕМЕННЫЙ CA — клиентский серт временного CA допускается
  ТОЛЬКО на `POST /api/etcd/password` с CN `seed` (иначе 403); после
  переключения — только CA контура. Полная секционная CN-авторизация
  (403 по чужим секциям, 404 по неизвестным разделам) — этап 4; на этапе 3
  CN контурного серта на прочих маршрутах не проверяется (401-политика
  существующих маршрутов не ухудшается).
- `ApiTrustSlot` (новый, `App/Api/`): память — текущий CA
  (`X509Certificate2?`) + флаг фазы бутстрапа; `Swap(...)` вызывает
  `EtcdAuthProcess` после `BOOTSTRAP_WRITE`, а при обнаружении уже
  включённого auth у seed — НЕМЕДЛЕННО, не дожидаясь `BOOTSTRAP_WRITE`
  (`10` §4 п.5, `09` §4 «срок», N1): после переключения
  `BootstrapActive=false`, `CurrentCa=CA контура`, временный CA больше не
  принимается (`PasswordHandler`/middleware — только CA контура + CN
  `etcdnode`). Seed без
  `ETCDNODE_BOOTSTRAP_CA_PEM` — фазы бутстрапа нет: слот сразу CA контура,
  действует правило `09` §2 (временный CA не принимается); пароль может
  прийти только с CN `etcdnode`.
- Метрика: `EtcdApiMetrics.Track("password", code)` (`10` §8).

### 3.4. Порядок бутстрапа seed (зеркало `10` §4 / `g` §4)

Новый порядок в `Program.cs` (вместо нынешнего синхронного блока до API):

1. env-конфигурация + fail-fast проверки (как сейчас); для
   managed/external — env-фоллбек начальных опций, без синхронного чтения
   `/settings/**` до поднятия API (вариант A, задача 6; канон `01` §4);
   env-фоллбек managed валидирует применимые к env инварианты (имя,
   advertise-URL, пороги, циклы, watchdog-гард, слепки; всё, кроме
   `DockerTopology`) — невалидный env fail-fast (`InvalidOperationException`
   до старта; N3);
   начальный `EtcdNodeEnv.LoadAsync` толерантен к отказу чтения
   `/settings/**` как auth-ошибкой (401/auth-ошибка без кредов), так и
   ответом learner `503 rpc not supported for learner` (managed-узел до
   promote — learner, §7 п.12): оба — env-фоллбек
   (`ConfigSource=env-fallback`), API поднимается на env-серте; прочие
   ошибки чтения — fail-fast;
2. Kestrel: mTLS-грань на env-серте; слот доверия — временный CA (seed с
   `ETCDNODE_BOOTSTRAP_CA_PEM`) или CA контура (остальные роли);
   `WorkerApiCertReader` при learner-503 → `Unreachable` (env-серт), не
   `Broken`;
3. `EtcdAuthProcess` (фон, до циклов): проба → пароль (через API) →
   проверка → (seed) member check → `BOOTSTRAP_AUTH` (создать учётку
   `root` паролем оператора, grant `root:root`, включить auth — учётка
   ДО auth, `10` §6, решение 8.4; переключить gateway на креды через
   `EtcdCredentialStore`) → `BOOTSTRAP_WRITE` → переключение слота доверия
   на CA контура; при обнаружении уже включённого auth у seed
   (`AUTH_PROBE`/re-probe → `ETCD_AUTH_ENABLED`) — немедленный
   `OnTrustSwitch()` (слот на CA контура), не дожидаясь `BOOTSTRAP_WRITE`;
   после переключения временный CA не принимается (N1); у managed до
   promote проба `AUTH_PROBE` переживает
   learner-503 (не auth-ошибка: остаётся в `AUTH_PROBE`, повтор тактом),
   предложенный через API пароль лежит в `EtcdCredentialStore` и не
   теряется; после promote (learner → voter) проба получает auth-ошибку →
   `ETCD_AUTH_ENABLED` → пароль уже в сторе → `ETCD_AUTH_VERIFYING` →
   `ETCD_AUTHENTICATED`;
4. managed/external: после получения пароля и `ETCD_AUTHENTICATED`
   (managed — после promote: learner → voter, проверка кредов пройдена;
   external — без promote) — перечитывание `/settings/**`
   аутентифицированным gateway (существующий best-effort reload; снапшот
   `EtcdNodeOptionsProvider` обновляется) и открытие гейта циклов
   (`EtcdAuthGate.Open()`); до этого начальные опции — env-фоллбек, API
   уже поднят на env-серте;
5. циклы (`KeepaliveLoop`, `ReconcileLoop`, `SnapshotLoop`,
   `SettingsPollerHost`) ждут гейт (задача 6).

`SeedBootstrapProcess` перестраивается на две фазы (`CheckMembersAsync` /
`WriteMissingAsync`), которые вызывает `EtcdAuthProcess` (member check —
ДО auth; записи — ПОСЛЕ): состав записей дополняется ключом
`/workers/api_tls/clients/etcdnode` (txn `NotExists`; при отсутствии —
выпуск `ApiTlsCertificateFactory.IssueClient` CN `etcdnode`, EKU
`clientAuth`, срок 3650 дней из `client_ca_key_pem` env
`ETCDNODE_API_TLS_CLIENT_CA_KEY`; нет ключа CA — лог и ожидание, `g` §5).
Существующие ключи не перезаписываются (как сейчас).

### 3.5. Env managed-узла и TLS-материал лидера

- `EtcdNodeEnv` (`Options.cs`): `TlsOptions` += `ClientCertPem`
  (`ETCDNODE_API_TLS_CLIENT_CERT`), `ClientKeyPem`
  (`ETCDNODE_API_TLS_CLIENT_KEY`), `BootstrapCaPem`
  (`ETCDNODE_BOOTSTRAP_CA_PEM`); разбор в `LoadRaw`, выдача в
  `RenderFullEnv`, копия в `Clone`. Пароля в env нет ни у одной роли
  (гейт §6.2).
- `EtcdNodeSpecBuilder.Build` — env managed-узла по `01` §3: `ETCD_ARGS`,
  `ETCDNODE_ROLE=managed`, `ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA,
  CLIENT_CERT,CLIENT_KEY}`. Источник материала — `EtcdNodeOptions.Api.Tls`
  лидера (env-фоллбек: материал в env лидера тождественен ключам etcd —
  лидер сам получал его в env при создании; чтение из etcd — best-effort
  после auth, §7 п.6). Материал отсутствует (ключа нет и env пуст) — тик
  доводки состава отклоняется с логом, повтор следующим тиком (ключ
  перевыпустит `ApiTlsProcess`).
- Внутренний клиентский серт для исходящих вызовов: тот же
  `options.Api.Tls.ClientCertPem/KeyPem` (env) — `01` §2/`09` §3; после
  старта источник — ключ `/workers/api_tls/clients/etcdnode` (чтение
  best-effort после auth; обновление не блокирует работу).

### 3.6. Доставка пароля лидером (зеркало `g` §3)

- Новый `PasswordDeliveryProcess` (Core): для managed/external-членов
  состава: триггер — член есть, его API достижим, агент не подтвердил auth
  (нет своего `/etcd/instances/<id>`); вызов `POST /api/etcd/password`
  через новый `EtcdNodeNeighborClient` (mTLS: клиентский серт — внутренний
  `etcdnode`, доверие — CA контура; новый файл
  `src/DataCluster.EtcdNode.Core/Api/EtcdNodeNeighborClient.cs`);
  состояния `PASSWORD_UNSET/SENDING/CONFIRMED/REJECTED` — `enums` §7;
  подтверждение доставки — HTTP 200 (`PASSWORD_CONFIRMED`), а не появление
  instances-ключа; повтор — каждый тик; пароль в лог не пишется.
- `MembershipProcess.AddAsync` (создание): после `EnsureNodeAsync` и ДО
  `PromoteAsync` — выдача пароля и подтверждение доставки по HTTP 200
  (`PASSWORD_CONFIRMED`) в бюджете `NodeBootSec` с `progress.Mark()` на
  итерациях (`ILoopProgress? progress` — через конструктор
  `MembershipProcess`, дефолт `null`; он же — в `DeliverAndConfirmAsync` в
  обоих вызовах `AddAsync`/`ResumeAsync`; N2);
  409/ошибка/недоступность — повтор в бюджете; исчерпание бюджета — откат
  члена (существующая rollback-ветка). Основание — `05` §2 /
  `a-membership` A5: «health-ожидание (бюджет `NodeBootSec`) и
  подтверждение доставки пароля (HTTP 200)» / «не получил подтверждения
  доставки пароля (200) в бюджете — член выводится» (N9); promote — после
  подтверждения доставки (200).
  Instances-ключ `/etcd/instances/etcd-node-<k>` до promote не пишется:
  managed-узел — learner, его etcd отвергает клиентские KV-RPC `503 rpc
  not supported for learner`; ключ появляется после promote (агент —
  voter, проверка кредов пройдена, см. §7 п.12).
- `LeaderTick`/`ReconcileLoop`: новая фаза `password` (после `supervisor`,
  до `api-tls`) — `PasswordDeliveryProcess.TickAsync(members, ct)` по всем
  managed/external-членам (`ILoopProgress? progress` — через конструктор
  `PasswordDeliveryProcess`; heartbeat итераций по членам, чтобы
  последовательные POST с таймаутом 10 с не превысили порог watchdog; N2)
  (повтор/перезапуски/repair, `g` §3;
  `b-node-supervisor` B2: repair пересоздаёт контейнер — пароль досылается
  этим же механизмом).
- Seed после бутстрапа лидером не чинится и пароль не досылается (`10` §3).

### 3.7. Декларация `adminpanel` — API-входные точки (`00` §6.1)

`EtcdNodeEnv.BuildSeedSettings` (при `declaredNodes > 0`): вместо нынешнего
цикла по `ADMINPANEL_ETCD__ENDPOINTS__{k-1}` —

- `ADMINPANEL_API__ENDPOINTS__{k-1}` = `https://etcd-node-{k}:8080`,
  k = 1..N;
- `ADMINPANEL_API__ENDPOINTS__{N}` = `https://etcd-seed:8080`.

При N=0 декларация не пишется (как сейчас; причина — в лог). Формат
остальных строк декларации не меняется.

### 3.8. Наблюдаемость (`10` §8)

- `/healthz` секция `etcd-reachable`: проба `ServiceProbes.EtcdReachableAsync`
  идёт через DI-gateway — после cred-переключения автоматом
  аутентифицированная (задача 6 проверяет; новых секций нет).
- Status-пробы (`StatusAsync`: health-проба managed-узлов
  `NodeSupervisor.ObserveAsync`, кворум-гейт `ReconcileLoop`,
  `MembershipProcess.StatusFailoverAsync`, ревизия/обслуживание
  `SnapshotLoop`) идут без аутентификации (`10` §2).
- Состояние auth в логах без секрета (переходы состояний, ошибки — текст
  без пароля).
- Метрика `etcdnode_api_operations_total{operation,code}`: += `password`.
- Новых ключей etcd и доменных метрик auth не вводит.

## 4. Карта «спека → задачи»

| Спека | Требование этапа 3 | Задачи |
|---|---|---|
| §7 п.3 | приём пароля `POST /api/etcd/password` (временный CA) | 3 |
| §7 п.3 | включение auth, учётка `root` | 1, 2, 5 |
| §7 п.3 | seed: пароль → auth → ключи → узлы → раздача пароля | 2, 5, 8 |
| §7 п.3 | запись API-входных точек в декларацию | 4 |
| §3.2 | целевая модель доступа (креды только у агентов) | 1, 6 |
| §3.3 | порядок бутстрапа (панель → seed → узлы) | 2, 3, 5, 8 |
| §3.4 | перезапуски: лидер досылает пароль | 8 (фаза `password` тика) |
| §3.5 (следствие) | `stop` — этап 4; на этапе 3 политика контейнеров не меняется | — |
| §4.2 | авторизация по CN: бутстрап-исключение (частично) | 3 |
| §4.4 | входные точки клиента — API-эндпоинты EtcdNode в декларации | 4 |
| §6.1 | харнесс с auth — этап 3 (ответ 8.1); полная роль seed — этап 12 | 9 |
| §6.2 | покрытия: auth etcd, бутстрап, пароль — юнит + интеграция | 1–9 |
| §2 пункты 3–5 (решения) | единая учётка; пароль только в памяти; бутстрап панель → seed → узлы | 1–8 |

Примечания:

- Этап 3 НЕ включает: секции/CN-авторизацию целиком и переезд операций (4),
  discovery (5), операции панели (6), политику контейнеров и сертификат
  панели через e-services (7), код панелей (8–11), харнесс-как-seed (12),
  приёмку (13).
- Правки канона (задача 0; ответы 8.1, 8.2) выполняются ДО кода
  (spec-first); задача 0 обязательна и идёт первой.

## 5. Задачи

Порядок: 0 → 0b → 1 → 2 → 3 → 4 → 5 → 6 → 7 → 8 → 9 → 10 (задача 0 —
канон, обязательна, первой; задача 0b — канон-переименование учётки
`etcdnode` → `root` ПОВЕРХ канона реализованной задачи 0, ПЕРЕД задачами
2/5/9; задачи 0 и 1 реализованы).
Зависимости: задача 2 вызывает фазы задачи 5 и переключение доверия
задачи 3 (допускается временный порядок 2↔5/3, сводит задача 6); задача 7
использует новые поля `TlsOptions` задачи 4; задача 8 использует
`EtcdNodeNeighborClient` задачи 7; задача 6 связывает всё в `Program.cs`;
задача 9 — фикстуры над поведением задач 2–6. Задачи 4 и 5 независимы от
2–3. Остальные — последовательно (общие файлы `Program.cs`, DI, тесты).

Каждая задача заканчивается проверкой из своего блока «Проверка»; гейты
всего этапа — §6.

### Задача 0 — правки канона (ответы 8.1, 8.2) — обязательна, первой

**Цель:** привести канон в соответствие с ответами 2026-12-21 ДО кода:
(а) закрыть пробел `g` §2 — non-seed-агент, стартовавший до включения
auth, не застревает в `ETCD_AUTH_DISABLED` (вопрос 8.2, дефект
подтверждён: условие входа «только свежий seed» против таблицы переходов,
где non-seed входит); (б) согласовать момент появления харнесса в `10` §3
— харнесс с auth — этап 3, полная роль seed — этап 12 (вопрос 8.1).

**Файлы:**
- `arch/etcdnode/processes/g-etcd-auth.md` §2 (строка `ETCD_AUTH_DISABLED`);
- `arch/etcdnode/processes/enums.md` §6 (строка `ETCD_AUTH_DISABLED`);
- `arch/etcdnode/10-etcd-auth.md` §3 (строка «тестовый харнесс»).

**Точный состав изменений:**

1. `g-etcd-auth.md` §2, строка `ETCD_AUTH_DISABLED` — все три колонки:
   - «Условие входа»: «auth выключен (только свежий seed)» → «auth
     выключен (результат пробы: свежий seed — до получения пароля;
     non-seed — переходное состояние до повторной пробы)»;
   - «Действие на тике»: «ожидание пароля» → «ожидание пароля; non-seed —
     повторная проба на следующем такте»;
   - «Переходы»: «seed + пароль → `ETCD_AUTH_VERIFYING`; non-seed — лог
     «auth выключен вне свежего seed», остаётся» → «seed + пароль →
     `ETCD_AUTH_VERIFYING`; non-seed — повторная проба: range без кредов;
     etcd ответил auth-ошибкой → `ETCD_AUTH_ENABLED`, иначе лог «auth
     выключен вне свежего seed» (один раз на смену состояния) и остаётся».
2. `enums.md` §6, строка `ETCD_AUTH_DISABLED`: «etcd доступен, auth
   выключен; допустимо только у свежего seed» → «etcd доступен, auth
   выключен; свежий seed — до получения пароля; non-seed — до повторной
   пробы, обнаружившей включённый auth» (согласовано с `g` §2; значение
   состояния не переименовывается).
3. `10-etcd-auth.md` §3, строка «тестовый харнесс»: «| тестовый харнесс |
   харнесс (роль seed) | напрямую в etcd | этап 12 |» → «| тестовый
   харнесс | харнесс | напрямую в etcd | харнесс с auth — этап 3; полная
   роль seed (все ключи конфигурации через харнесс) — этап 12 |».
4. Иных мест в каноне с отсылками к моменту появления харнесса/фикстур
   нет: `grep -rn "харнесс\|этап 12" arch/` — единственная строка —
   `10-etcd-auth.md:36` (сверено 2026-12-21); `grep -rn "фикстур" arch/`
   — пусто. Если при выполнении найдётся иное — согласовать формулировку
   с лидом, спеку НЕ править.
5. Непротиворечивость: после правок условие входа ↔ действие на тике ↔
   переходы (`g` §2) и значение состояния (`enums` §6) согласованы;
   `10` §3 не дублирует спеку (только момент появления).

**Проверка:** `grep -n "повторная проба"
arch/etcdnode/processes/g-etcd-auth.md` непуст;
`grep -n "ETCD_AUTH_DISABLED" arch/etcdnode/processes/enums.md` — новая
формулировка; `grep -n "этап 3" arch/etcdnode/10-etcd-auth.md` непуст
(строка харнесса); `grep -rn "только свежий seed\|допустимо только у
свежего seed" arch/etcdnode/` — пусто; `grep -rn "харнесс\|этап 12"
arch/` — только согласованные строки; ссылки/иерархия файлов не нарушены
(правки внутри строк таблиц).

### Задача 0b — канон-переименование: учётка `etcdnode` → `root` (поверх реализованной задачи 0)

**Цель:** привести канон в соответствие с решением заказчика 2026-12-21
(§8 вопрос 8.4): единственная учётная запись etcd — `root`. Переименование
выполняется ПОВЕРХ текущего состояния канона (задача 0 реализована — её
правки `ETCD_AUTH_DISABLED` остаются в силе и не затрагиваются); факт
механики etcd фиксируется в `10-etcd-auth.md` §6. Выполнить ПЕРЕД задачами
2/5/9 (имя учётки в их последовательностях).

**НЕ трогать (идентичность компонента, НЕ учётка etcd):** `arch/etcdnode`
(путь/каталог), образ `datacluster/etcdnode:dev`, ключ
`/workers/api_tls/etcdnode`, ключ `/workers/api_tls/clients/etcdnode`,
CN серверного и клиентских сертификатов `etcdnode` (`09` §2–§3, `00` §1,
`f-api-tls`, `07` §3, `h-node-stop`), label `etcdnode` (`05`,
`b-node-supervisor` B3, `06` §…), программа supervisord `etcdnode`
(`01` §1), метрика `etcdnode_api_operations_total` (`08`), пути настроек
`/settings/etcdnode/**` (`05`).

**Точный состав изменений (места имени УЧЁТНОЙ ЗАПИСИ — сверено grep'ом
`'`etcdnode`'` по `arch/` 2026-12-21; строки — до задачи 0b):**

1. `arch/etcdnode/10-etcd-auth.md`:
   - §2 (строки 21–22): «Единственная учётная запись etcd — `etcdnode`;
     роль — `root` (полное пространство ключей); других учётных записей
     нет» → «Единственная учётная запись etcd — `root`; роль — `root`
     (полное пространство ключей); других учётных записей нет»;
   - §2 (строка 24, второй буллет): «…client-грани членов контура —
     используют `etcdnode` + пароль» → «…используют `root` + пароль»;
   - §4 п.3 (строки 59–60): «seed один: создать `etcdnode`/`root`, включить
     auth, переключить клиента на креды» → «seed один: создать учётку
     `root` (пароль оператора), выдать роль `root`, включить auth,
     переключить клиента на креды»;
   - §6 (строки 81–83): «Создать пользователя `etcdnode`, выдать роль
     `root`, включить auth, переключить клиента на креды» → «Создать
     пользователя `root` (пароль оператора), выдать роль `root`, включить
     auth, переключить клиента на креды» + зафиксировать механику: «Учётка
     ДОЛЖНА существовать ДО включения auth: `AuthEnable` отвергает
     (400 «etcdserver: root user does not exist»), пока не существует
     пользователь `root` с ролью `root`. Пользователь `root` после
     включения auth НЕ удаляется (400 «etcdserver: invalid auth
     management») — учётка вечна и является рабочей (решение 8.4)».
2. `arch/etcdnode/processes/g-etcd-auth.md`:
   - §2 `BOOTSTRAP_AUTH` (строка 40): «создать учётку `etcdnode`, роль
     `root`, включить auth» → «создать учётку `root` (пароль оператора),
     выдать роль `root`, включить auth»;
   - §4 п.3 (строки 77–78): «создание учётки `etcdnode`, роли `root`,
     включение auth» → «создание учётки `root` (пароль оператора), выдача
     роли `root`, включение auth»;
   - §5 (строки 90–91): «auth включён, а учётки `etcdnode` нет — создать
     при наличии пароля; без пароля — ждать» → «auth включён — учётка
     `root` обязательно существует (`AuthEnable` отвергает, пока
     пользователя `root` нет — `10` §6): случай «учётки нет» исключён;
     неверный пароль — `ETCD_AUTH_REJECTED` (§2)».
3. `arch/etcdnode/processes/enums.md` §6 `BOOTSTRAP_AUTH` (строка 80):
   «seed создаёт учётку `etcdnode`/роль `root` и включает auth» → «seed
   создаёт учётку `root`/роль `root` и включает auth».
4. `arch/etcdnode/00-etcd-contract.md` (строка 88): «с кредами `etcdnode`»
   → «с кредами `root`».
5. `arch/etcdnode/02-snapshots.md` (строки 42–43 и 95): «с кредами
   `etcdnode`» → «с кредами `root`» (в обоих местах).
6. `arch/etcdnode/03-restore.md` (строки 55 и 57): «учётку `etcdnode`» →
   «учётку `root`»; «`--user etcdnode:<пароль>`» → «`--user root:<пароль>`».
7. `arch/etcdnode/06-node-supervision.md` (строка 20): «с кредами
   `etcdnode`» → «с кредами `root`».
8. `arch/etcdnode/processes/c-snapshot-export.md` (строки 34 и 84): «с
   кредами `etcdnode`» → «с кредами `root`» (в обоих местах).
9. `arch/etcdnode/README.md` (строки 26, 91 и 103–104): «с кредами
   `etcdnode`» → «с кредами `root`» (строки 26 и 103–104); строка 91
   (таблица): «auth etcd (`etcdnode`), доставка пароля» → «auth etcd
   (`root`), доставка пароля».
10. `arch/README.md` (строка 16): «(аутентификация `etcdnode`)» → «(аутентификация
    `root`)».
11. `arch/startup-panel/03-startup-process.md` (строка 51): «учётки
    `etcdnode`» → «учётки `root`».

Иных правок нет: семантика процессов, состояния, переходы, ключи, CN,
ссылки — как были.

**Проверка:** `grep -rn '`etcdnode`' arch/` — оставшиеся вхождения только
идентичность компонента (классификация — выше);
`grep -rn 'креды .etcdnode.\|учётк. .etcdnode.\|учётную запись .etcdnode.\|аутентификация .etcdnode.\|используют .etcdnode.\|auth etcd (.etcdnode.)' arch/`
— пусто (паттерн ловит и формулировки «используют `etcdnode`» —
`10-etcd-auth.md:24, и «auth etcd (`etcdnode`)» — `README.md:91`); `grep -n 'root user does not exist\|invalid auth management'
arch/etcdnode/10-etcd-auth.md` — непуст (механика зафиксирована);
`grep -n 'etcdnode' arch/etcdnode/processes/enums.md` — только
`BOOTSTRAP_AUTH` переименован (строка 80), остальные значения — без имени
учётки; ссылки/иерархия файлов не нарушены (переименования внутри строк).

### Задача 1 — `Shared.Etcd`: креды и auth-операции gateway

**Цель:** gateway умеет аутентифицироваться и выполнять auth-операции
etcd; поведение без кредов прежнее (обратная совместимость).

**Файлы:**
- `src/DataCluster.Shared.Etcd/Client/EtcdCredentialStore.cs` (новый);
- `src/DataCluster.Shared.Etcd/Client/IEtcdGateway.cs`;
- `src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs`;
- `src/tests/DataCluster.Shared.Etcd.UnitTests/` — новые тесты.

Десять тестовых реализаций `IEtcdGateway` в других проектах
(`EtcdNode.UnitTests`, `EtcdNode.IntegrationTests`,
`AdminPanel.UnitTests`) ПРАВОК НЕ ТРЕБУЮТ: четыре auth-метода —
default-члены интерфейса (состав п.3, список — там же).

**Точный состав изменений:**

1. `EtcdCredentialStore`: sealed class; поля — user/password (только
   память); методы: `Set(string user, string password)` — true при
   установке/совпадении, false при другом значении; `TryGet(out string
   user, out string password)`; `HasValue`. Пароль не включается в
   `ToString`, не логируется, не попадает в тексты исключений. Комментарий
   класса — учётка `root` (`10` §2, решение 8.4), не `etcdnode` (N7).
2. `EtcdGateway`: конструктор `EtcdGateway(HttpClient httpClient,
   EtcdCredentialStore? credentials = null)` (дефолт — прежнее поведение).
   При наличии кредов токен из `/v3/auth/authenticate` получают
   аутентифицируемые вызовы (все `/v3/*`, кроме maintenance Status): кэш
   НА КАЖДЫЙ endpoint (словарь endpoint→token; не один общий `_token` на
   все endpoint'ы); каждый аутентифицируемый запрос несёт токен своего
   endpoint; обновление при auth-ошибке ответа (invalid
   token/authentication failed) — инвалидация и повторная аутентификация
   только по endpoint запроса (stale-token-retry по своему endpoint).
   `StatusAsync` (`/v3/maintenance/status`) — ВСЕГДА без аутентификации:
   ни токена в заголовке, ни вызова `/v3/auth/authenticate`, независимо от
   кредов (`10` §2: etcd v3.5.21 `authMaintenanceServer.Status` пропускает
   запрос без проверки; health-проба status learner'а работает без auth).
   `SnapshotSaveAsync`/`SnapshotAsync` (`/v3/maintenance/snapshot` требует
   auth) — с токеном своего endpoint, только к localhost своего узла (как
   и сейчас: `SnapshotLoop` C3 передаёт `[Localhost]`; `MaintainAsync` —
   compact/defrag с аутентификацией по endpoints, status — без
   аутентификации); stale-token-retry по своему endpoint (токен другого
   endpoint не используется и не сбрасывается). Обход learner-503 в
   `AuthenticateAsync` убран: `IsLearnerUnsupported` там не
   перехватывается; свойство `EtcdHttpException.IsLearnerUnsupported`
   остаётся для толерантности `EtcdNodeEnv.LoadAsync` (learner-503
   стартового range своего узла). Токен передаётся заголовком
   `Authorization: <token>` БЕЗ Bearer (факт зондов etcd v3.5.21: Bearer →
   401, поле «token» в теле etcd не распознаёт — «user name is empty»;
   реализовано в коде задачи 1, текст плана приведён в соответствие факту;
   логи `/tmp/datacluster-stage3-checks/`).
3. `IEtcdGateway` += `AuthUserAddAsync(endpoint, user, password, ct)`,
   `AuthUserGrantRoleAsync(endpoint, user, role, ct)`,
   `AuthEnableAsync(endpoint, ct)`, `AuthStatusAsync(endpoint, ct)` —
   стиль `Result<>`; пути grpc-gateway: `/v3/auth/user/add`,
   `/v3/auth/user/grant` (факт зондов: «grant-role» → 404),
   `/v3/auth/enable`, `/v3/auth/status`.
   Идемпотентный успех (`10` §6): повтор `user/add`/`grant` при уже
   существующих — по фактическим ошибкам etcd; повтор `AuthEnable` с
   валидным токеном etcd v3.5.21 отвечает 200 (идемпотентный успех на
   уровне HTTP). Ветка `auth already enabled` (`IsAuthAlreadyEnabled`) —
   defensive для нестандартного ответа, помечается комментарием (N10).
   Форма добавления — DEFAULT-ЧЛЕНЫ интерфейса (прецедент —
   `MoveLeaderAsync`, `IEtcdGateway.cs:55-63`): default →
   `Task.FromResult(Result.Failed(new NotSupportedException(...)))`,
   комментарий в стиле `MoveLeaderAsync`; `EtcdGateway` переопределяет
   все четыре реальной реализацией. Тестовые реализации `IEtcdGateway`
   правок НЕ требуют — решение остаётся собираемым после задачи 1
   (CS0535 отсутствует).
   Полный список имплементаторов (сверено grep + чтением, 2026-12-21):
   - продакшн (1): `EtcdGateway`
     (`Shared.Etcd/Client/EtcdGateway.cs:18` — файл задачи, п.2);
   - тестовые (10 — БЕЗ правок):
     `Shared.Etcd.UnitTests/Coordination/FakePollGateway.cs:9` и
     `Shared.Etcd.UnitTests/Coordination/FakeCoordinationGateway.cs:9`
     (реализуют `IEtcdGateway` НАПРЯМУЮ, полный интерфейс; проект
     задачи 1 покрывает, default-члены закрывают их без правок),
     `EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs:10`,
     `EtcdNode.UnitTests/Fakes/FakeSeedGateway.cs:6`,
     `EtcdNode.UnitTests/Provisioning/EtcdNodeProvisionerProbeTests.cs:75`
     (`ProbeGateway`),
     `EtcdNode.UnitTests/Provisioning/SeedBootstrapProcessTests.cs:151`
     (`FailingMemberListGateway`),
     `EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs:50`
     (`LocalhostRewritingGateway`) и `:160` (`RacingGetGateway`),
     `EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs:626`
     (`RigGateway`),
     `AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs:172`
     (`StubEtcdGateway`).
4. `EtcdHttpException.IsAuthError` — хелпер (фактические тексты etcd
   v3.5.21 — факт зондов: `etcdserver: user name is empty`,
   `authentication is not enabled`, `user name already exists`,
   `authentication failed, invalid user ID or password`,
   `invalid auth token`).
5. Юнит-тесты (fake HttpMessageHandler): токен добавляется в запрос при
   кредах; при отсутствии кредов — запросы без токена (прежнее поведение);
   refresh токена при auth-ошибке; идемпотентность auth-операций;
   `AuthEnable` на фактическом ответе etcd 200 при повторе; ветка
   `IsAuthAlreadyEnabled` — отдельный defensive-тест/пометка (N10);
   `EtcdCredentialStore.Set` — отказ при другом пароле; пароль отсутствует
   в строках/исключениях. `StatusAsync` при заданных кредах:
   `/v3/auth/authenticate` не вызывается, в запросе
   `/v3/maintenance/status` нет заголовка `Authorization` (в т.ч. на
   learner-эндпоинте, где `authenticate` вернул бы 503 `rpc not supported
   for learner`); member list/KV/`SnapshotSaveAsync` — с токеном своего
   endpoint. Два endpoint'а (per-endpoint токены): `authenticate`
   вызывается отдельно для каждого endpoint (для аутентифицируемых
   вызовов; status его не вызывает); запрос к endpoint A несёт токен A,
   запрос к endpoint B — токен B (токены не общие/не перепутаны);
   stale-token на A пересоздаёт токен только A, токен B остаётся
   кэшированным (повторного `authenticate` на B нет); `SnapshotSaveAsync`
   на B несёт токен B и при stale-токене B пересоздаёт токен только B.
   Существующий тест `LearnerEndpoint_AuthenticateRejectedAsLearner_
   RequestProceedsWithoutToken` (`EtcdGatewayAuthTests.cs:468-491`)
   заменяется проверками нового поведения:
   `Status_WithCredentials_DoesNotAuthenticate_NoAuthorizationHeader`
   (`StatusAsync` с кредами не вызывает `authenticate` и идёт без
   `Authorization`); `MemberList_WithCredentials_AuthenticatesAndSendsTokenHeader`
   (member list — с токеном, status при закэшированном токене — без
   `Authorization`); `MemberList_WithCredentials_LearnerAuthenticate503_NotBypassed`
   (learner-503 в `AuthenticateAsync` не обходится — аутентифицируемый
   вызов на learner-эндпоинте с кредами возвращает ошибку 503, запроса
   без токена нет). Существующие одно-endpoint'овые тесты остаются
   зелёными.

**Проверка:** `grep -rn "ETCDNODE_ETCD_PASSWORD" src/` — пусто;
`dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests --no-build` —
зелёные (после сборки §6.5); `grep -n "AuthUserAddAsync\|AuthEnableAsync"
src/DataCluster.Shared.Etcd/Client/IEtcdGateway.cs` — непуст.

### Задача 2 — `EtcdAuthProcess`: автомат аутентификации (зеркало `g`)

**Цель:** процесс `g` §2 для всех ролей, включая seed-ветку
(`MEMBER_CHECK`/`BOOTSTRAP_AUTH`/`BOOTSTRAP_WRITE`/`GRACEFUL_STOP`).

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthProcess.cs`
  (новый);
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthState.cs`
  (новый enum: `EtcdStarting`, `AuthProbe`, `EtcdAuthDisabled`,
  `EtcdAuthEnabled`, `EtcdAuthVerifying`, `EtcdAuthenticated`,
  `EtcdAuthRejected`, `MemberCheck`, `BootstrapAuth`, `BootstrapWrite`,
  `GracefulStop` — имена по `enums` §6);
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs`
  — перестройка на две фазы (см. задачу 5; в этой задаче — только вызовы
  из автомата, если задача 5 ещё не выполнена: допускается временный
  порядок 2↔5, гейт — результат задачи 10);
- `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/` — новые тесты.

**Точный состав изменений:**

1. Состояния и переходы — дословно `g` §2 (таблица документа; в коде —
   switch по состоянию). Такт `RunAsync` — из `ScanIntervalSec`
   (`options.Loops.ScanIntervalSec` через параметр конструктора или
   `Func<TimeSpan>`; не хардкод 5 с, `RunPollInterval` не вводится;
   допустима защита от нуля `Math.Max(1, ...)`; N6). Вход: роль, gateway
   (с `EtcdCredentialStore`), endpoint, флаг «временный CA задан»
   (`BootstrapCaPem` задан), сигнал пароля (`OfferPassword(string)`
   возвращает результат `EtcdCredentialStore.Set`: кладёт в стор и
   пробуждает процесс только при успешной установке/совпадении; при
   другом значении `Set` → false, сигнала нет; N4/N5),
   делегаты seed-фаз (`CheckMembersAsync`, `WriteMissingAsync` — задача 5),
   делегат переключения доверия (`OnTrustSwitch` — задача 3/6).
2. `AUTH_PROBE`: range без кредов (`EtcdCredentialStore.HasValue == false`
   — проба ВСЕГДА без кредов, даже если стор заполнен: проба определяет
   состояние etcd); auth-ошибка → `EtcdAuthEnabled`, у seed при этом —
   немедленно `OnTrustSwitch()` (слот доверия на CA контура), не
   дожидаясь `BOOTSTRAP_WRITE` (N1); успех → `EtcdAuthDisabled`.
   Learner-503 на range (managed до promote) — не auth-ошибка: остаётся в
   `AUTH_PROBE`, пароль сохраняется до promote (`10` §2: maintenance Status
   — без аутентификации, но `AUTH_PROBE` — range; §7 п.12).
3. `EtcdAuthDisabled`: seed + пароль → `EtcdAuthVerifying`; non-seed —
   повторная проба на каждом такте: auth-ошибка → `EtcdAuthEnabled`, иначе
   лог «auth выключен вне свежего seed» (один раз на смену состояния) и
   ожидание (ответ 8.2 принят; канон — задача 0). Пароль, предложенный до
   повторной пробы, не теряется: `OfferPassword` кладёт его в стор, и при
   переходе в `EtcdAuthEnabled` сразу идёт проверка (`EtcdAuthVerifying`).
4. `EtcdAuthEnabled`: пароль получен → `EtcdAuthVerifying`; без пароля —
   ожидание.
5. `EtcdAuthVerifying`: аутентифицированный range (креды из стора); успех
   → `EtcdAuthenticated`; auth-ошибка → `EtcdAuthRejected`; transient —
   ожидание.
5а. `EtcdAuthRejected`: etcd отверг пароль; смена пароля невозможна —
   другой пароль не сохраняется (`Set` → false), повтор того же может быть
   предложен, проверяется сохранённый пароль; смена — только перезапуск
   процесса (пароль в памяти стирается) (`g` §2/§5, `10` §5/§7, N4).
   Переход в `EtcdAuthVerifying` — только при наличии сохранённого пароля
   (`_pendingPassword` не ставится при `Set=false`).
6. `EtcdAuthenticated`: seed + bootstrap-фазы не исполнялись →
   `MemberCheck`; seed + исполнялись — процесс завершён; non-seed —
   процесс завершён. Цикла `Authenticated → MemberCheck → … →
   Authenticated` нет (метка «bootstrap-фазы исполнены» — `g` §2).
7. `MemberCheck`: другие члены → `GracefulStop` (docker-stop-примитив
   через переданный `IContainerSelfStop`, как в нынешнем
   `SeedBootstrapProcess`); seed один и auth был выключен →
   `BootstrapAuth`; seed один, auth включён и bootstrap-ключи не записаны
   → `BootstrapWrite`; ключи записаны — завершён.
8. `BootstrapAuth`: `AuthUserAddAsync(root, пароль оператора)`,
   `AuthUserGrantRoleAsync(root, root)` (путь `/v3/auth/user/grant` —
   задача 1 п.3), `AuthEnableAsync` (учётка ДО auth: `AuthEnable`
   отвергает, пока пользователя `root` с ролью `root` нет — `10` §6,
   решение 8.4), `EtcdCredentialStore.Set("root", пароль)` (gateway
   переключается на креды) — успех → `BootstrapWrite`; ошибка —
   ожидание (повтор).
9. `BootstrapWrite`: вызов `WriteMissingAsync` (задача 5); после записей
   (успешно или частично) — `OnTrustSwitch()` и завершение процесса.
10. Логи: переходы состояний и ошибки — без секрета (`10` §8).
11. Юнит-тесты (fake gateway — при необходимости переопределяет
    default-члены auth `IEtcdGateway` (задача 1); fake self-stop):
    все переходы таблицы `g`
    §2; seed-ветка целиком; `GracefulStop` без записей; отвергнутый
    пароль → `ETCD_AUTH_REJECTED`: другой пароль (`OfferPassword` → false)
    не сохраняется и не запускает проверку, повтор того же проверяется
    сохранённым паролем; смена — только перезапуск; `OfferPassword`
    учитывает результат `Set` (N4/N5); seed с уже включённым auth
    (`AUTH_PROBE` auth-ошибка) — `OnTrustSwitch` вызван немедленно, до
    `BOOTSTRAP_WRITE` (N1); такт `RunAsync` — из `ScanIntervalSec` (не
    хардкод 5 с; N6); идемпотентность повторного `BootstrapAuth`;
    отсутствие цикла bootstrap-фаз; проба без кредов при заполненном
    сторе.

**Проверка:** `grep -n "EtcdAuthState"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthState.cs`
непуст; все 11 состояний `enums` §6 присутствуют в enum; юнит-тесты
задачи — зелёные; `grep -rn "password"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthProcess.cs`
— только `OfferPassword`/стор, без логирования значения.

### Задача 3 — операция `POST /api/etcd/password` и бутстрап-исключение

**Цель:** приём пароля с проверкой серта по правилам `09` §4; метрика;
слот доверия с переключением.

**Файлы:**
- `src/DataCluster.EtcdNode.App/Api/Operations/PasswordHandler.cs` (новый);
- `src/DataCluster.EtcdNode.App/Api/ApiTrustSlot.cs` (новый);
- `src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs` (новый);
- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` — маршрут;
- `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs` — регистрация слота;
- `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` — операция
  `password`;
- `src/DataCluster.EtcdNode.App/Program.cs` — пайплайн (вместе с задачей
  6; в этой задаче — только регистрация middleware/маршрута);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/` — тесты обработчика
  (реальный Kestrel-сокет по образцу
  `IntegrationTests/Api/MtlsApiTests.cs`; in-memory не пробрасывает
  клиентский сертификат для mTLS — реализатор подтвердил этот образец
  как единственный рабочий).

**Точный состав изменений:**

1. `PasswordHandler.HandleAsync(HttpRequest, ct)`: тело
   `{"password":"<строка>"}`; пустая/отсутствующая строка → 400;
   проверка серта: `HttpContext.Connection.ClientCertificate` — нет →
   401 (общая политика); CN из subject: фаза бутстрапа (слот: временный
   CA активен) — CN `seed`, иначе 403; не бутстрап — CN `etcdnode`, иначе
   403; установка пароля атомарна — обработчик вызывает
   `EtcdCredentialStore.Set("root", password)` (одна атомарная операция
   под lock стора: true — пароль установлен или совпал с сохранённым;
   false — уже установлен другой, без изменения): true → 200 и сигнал
   процессу (`offerPassword`/`OfferPassword` только после успешного
   `Set`); false → 409 без изменения и без сигнала (N5). Повтор того же
   пароля — 200 идемпотентно; другой при установленном — 409. После
   `ETCD_AUTH_REJECTED` смена пароля невозможна: другой — 409 без
   изменения, повтор того же может быть предложен, проверяется
   сохранённый пароль; смена — только перезапуск (пароль в памяти
   стирается) (N4, `10` §5/§7). Обработчик НЕ обращается к etcd и НЕ даёт
   503 (решение
   заказчика — §8 вопрос 8.5: etcd seed'а не работает на момент вызова
   пароля, seed инициализирует etcd после приёма пароля; канон — `10` §5 /
   `07` §2, 503 убран, коммит `4abf0f2`). Пароль не логируется, не
   возвращается (`10` §5).
2. `ApiTrustSlot`: `CurrentCa` (X509Certificate2?), `BootstrapActive`
   (bool), `SwapToContourCa(X509Certificate2)`, `UseBootstrapCa(...)`.
   Инициализация: seed с `BootstrapCaPem` — `BootstrapActive=true`,
   CurrentCa=временный CA; иначе CurrentCa=CA контура (`09` §4 «срок»).
   `SwapToContourCa(CA контура)` — атомарно под lock: `BootstrapActive=false`,
   `CurrentCa=CA контура`; вызывается `EtcdAuthProcess` после
   `BOOTSTRAP_WRITE`, а у seed при обнаружении уже включённого auth —
   немедленно, не дожидаясь `BOOTSTRAP_WRITE` (N1); после переключения
   временный CA не принимается. Комментарии `ApiTrustSlot` и
   `TlsEndpoints` перечисляют ОБА триггера переключения доверия: после
   бутстрапа (`BOOTSTRAP_WRITE`, `OnTrustSwitch`) и при `AUTH_PROBE`/
   re-probe → `ETCD_AUTH_ENABLED` у seed (немедленный `SwapToContourCa`,
   g §2; N1, N12).
3. `EtcdNodeApiAuthMiddleware`: режим `AllowInsecureHttp` (WAF-тесты) —
   pass-through (как `Enabled=false` нынешней политики); открытая зона
   (`/healthz`, `/metrics`) — pass-through; префикс `/api`: нет серта → 401; цепочка к CurrentCa —
   не прошла → 401; прошла, но `BootstrapActive` и путь ≠
   `/api/etcd/password` (или CN ≠ `seed`) → 403; иначе pass-through.
   После `SwapToContourCa` (`BootstrapActive=false`) действует только
   правило CA контура + CN `etcdnode`: запрос с временным CA → 401, с
   контурным CN `etcdnode` → 200; CN `seed` с временным CA больше не
   принимается (N1). `Shared.Tls.ClientCertAuthMiddleware` НЕ меняется.
4. `ApiModule`: `endpoints.MapPost("/api/etcd/password", ...)` — коды
   200/400/409 через `Results.Problem` (образец — существующий
   `PUT /api/etcd/config`); `metrics.Track("password", code)`.
5. `EtcdApiMetrics`: комментарий-перечень операций += `password`.
6. Юнит-тесты: 200 (принят), 200 (повтор того же — идемпотентно), 409
   (другой пароль, без изменения), 400 (пустой), 401 (без серта), 403
   (CN не той фазы: `etcdnode` в фазе бутстрапа; `seed` после); в теле
   ответа и логах пароля нет; метрика инкрементируется кодом. Теста
   503 НЕТ: обработчик не обращается к etcd (§8 вопрос 8.5).
   Атомарность (N5): два параллельных POST с разными паролями при пустом
   сторе — ровно один 200, другой 409; в сторе пароль победителя;
   сигнал процессу — только по сохранённому паролю. Смена слота доверия
   (N1): seed с `BootstrapCaPem` и пробой «auth включён» →
   `BootstrapActive=false`, `CurrentCa=CA контура`; запрос с временным CA
   → 401; с контурным CN `etcdnode` → 200 (CN `seed` временным CA больше
   не принимается).

**Проверка:** `grep -n "api/etcd/password"
src/DataCluster.EtcdNode.App/Api/ApiModule.cs` непуст;
`grep -rn "UseMiddleware<DataCluster.Shared.Tls.ClientCertAuthMiddleware>"
src/DataCluster.EtcdNode.App/Program.cs` — пусто (заменена);
`grep -n "ClientCertAuthMiddleware" src/DataCluster.Shared.Tls/**` —
файл middleware не изменён (`git diff --stat` по `Shared.Tls` пуст для
`ClientCertAuthMiddleware.cs`).

### Задача 4 — env и декларация `adminpanel` (`Options.cs`)

**Цель:** разбор новых env; декларация — API-входные точки (`00` §6.1).

**Файлы:**
- `src/DataCluster.EtcdNode.App/Options.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/EtcdNodeEnvTests.cs`,
  `App/SettingsFromEtcdTests.cs`, `App/EtcdNodeEnvRenderTests.cs`.

**Точный состав изменений:**

1. `TlsOptions` += `ClientCertPem`, `ClientKeyPem`, `BootstrapCaPem`
   (string?); `LoadRaw`: `ETCDNODE_API_TLS_CLIENT_CERT`,
   `ETCDNODE_API_TLS_CLIENT_KEY`, `ETCDNODE_BOOTSTRAP_CA_PEM`
   (NonEmpty); `RenderFullEnv`: выдача трёх переменных (PutIf);
   `Clone`: копирование.
2. `BuildSeedSettings` (ветка `declaredNodes > 0`): заменить цикл
   `ADMINPANEL_ETCD__ENDPOINTS__{k-1}` на:
   - `for k in 1..N: dict[S.ServiceEnv("adminpanel",
     $"ADMINPANEL_API__ENDPOINTS__{k-1}")] = $"https://etcd-node-{k}:8080"`;
   - `dict[S.ServiceEnv("adminpanel", $"ADMINPANEL_API__ENDPOINTS__{N}")]
     = "https://etcd-seed:8080"`.
   Ветка `declaredNodes == 0` (лог «панель не объявляется») — без
   изменений.
3. Тесты: обновить утверждения старых имён (`EtcdNodeEnvTests.cs:208-210`)
   на новые; добавить: разбор трёх новых env; `RenderFullEnv` содержит
   их при заполненных опциях; декларация при N=3 — 4 ключа
   `ADMINPANEL_API__ENDPOINTS__0..3` (три managed + seed).

**Проверка:** `grep -rn "ADMINPANEL_ETCD__ENDPOINTS"
src/DataCluster.EtcdNode.App src/DataCluster.EtcdNode.Core
src/tests/DataCluster.EtcdNode.UnitTests` — пусто;
`grep -n "ADMINPANEL_API__ENDPOINTS" src/DataCluster.EtcdNode.App/Options.cs`
непуст; `grep -rn "ETCDNODE_ETCD_PASSWORD" src/` — пусто.

### Задача 5 — `SeedBootstrapProcess`: фазы + ключ `clients/etcdnode`

**Цель:** seed-записи после auth; внутренний клиентский серт
`/workers/api_tls/clients/etcdnode` пишется на бутстрапе при отсутствии.

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/` — тесты.

**Точный состав изменений:**

1. Перестройка `ExecuteAsync` на две публичные фазы (вызывает
   `EtcdAuthProcess`, задача 2):
   - `CheckMembersAsync(ct)` — нынешний member check + `GracefulStop`
     (результат: «чужие члены есть» / «seed один»);
   - `WriteMissingAsync(ct)` — записи: `/settings/**`
     (`SettingsStore.WriteMissingAsync`), ключ
     `/workers/api_tls/etcdnode` (txn `NotExists` — как сейчас),
     НОВЫЙ ключ `/workers/api_tls/clients/etcdnode` (txn `NotExists`;
     при отсутствии — `ApiTlsCertificateFactory.IssueClient` CN
     `etcdnode`, EKU `clientAuth`, срок 3650 дней, CA-материал —
     `client_ca_key_pem` из env `ETCDNODE_API_TLS_CLIENT_CA_KEY`
     (или из JSON-ключа, если он уже записан); нет CA-ключа — пропуск
     ключа + лог, работа продолжается, `g` §5), декларация
     `/etcd/config` (txn `version==0` — как сейчас).
   Старый публичный `ExecuteAsync` НЕ удалять здесь: оставляется временным
   wrapper'ом совместимости (member check → `WriteMissingAsync`, прежний
   порядок), чтобы `Program.cs:69` компилировался между задачами 5 и 6
   (каждая задача оставляет дерево собираемым, её собственная проверка
   исполнима); wrapper удаляется задачей 6 вместе с вызовом `Program.cs`.
2. Результат фаз — собственные типы (`SeedMemberCheckResult` для
   `CheckMembersAsync`, `Result<int>` для `WriteMissingAsync`); мёртвые
   публичные `SeedBootstrapResult`/`SeedBootstrapOutcome` удаляются после
   снятия wrapper `ExecuteAsync` задачей 6 (N8).
3. Тесты: member check до записей; запись `clients/etcdnode` только при
   отсутствии; существующие ключи не перезаписываются; частичный успех;
   выпуск серта при наличии CA-ключа и пропуск без него; декларация
   `version==0`.

**Проверка:** `grep -n "clients/etcdnode"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs`
непуст; `grep -n "IssueClient"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs`
непуст; юнит-тесты задачи — зелёные; дерево собирается (wrapper
`ExecuteAsync` сохранён до задачи 6 — `Program.cs:69` компилируется).

### Задача 6 — `Program.cs`: новый порядок старта и гейт циклов

**Цель:** API поднимается до бутстрапа; auth-процесс до циклов;
конфигурация читается после auth; переключение доверия — на месте. Для
managed/external начальное чтение `/settings/**` НЕ является синхронным
предусловием до поднятия API (решение заказчика — вариант A; канон `01`
§4: «для managed/external — API на env-серте → проба auth → пароль от
лидера → циклы»). Managed-узел до promote — learner: etcd отвечает `503
rpc not supported for learner` на клиентские KV-RPC, поэтому толерантность
распространяется и на learner-503 (env-фоллбек, API на env-серте; пп.3–4,
6). Health-проба status (`StatusAsync`) идёт без аутентификации и работает
для learner'а; `EnsureNodeAsync` и его health-ожидание не меняются;
learner-503 в `AuthenticateAsync` больше не обрабатывается (задача 1,
`10` §2).

**Файлы:**
- `src/DataCluster.EtcdNode.App/Program.cs`;
- `src/DataCluster.EtcdNode.App/Options.cs` — env-фоллбек начальных
  опций managed/external без чтения `/settings/**`; валидация применимых
  к env инвариантов managed в ветке фоллбека (кроме `DockerTopology`; N3);
- `src/DataCluster.EtcdNode.App/Loops/KeepaliveLoop.cs`,
  `ReconcileLoop.cs`, `SnapshotLoop.cs` — ожидание гейта auth;
  `ReconcileLoop`/`SnapshotLoop` — лидерские тики через `EtcdLeaderGate`
  (п.9); `SnapshotLoop` — статус/экспорт/бэкап `[Localhost]`, C4 — по
  членам;
- `src/DataCluster.EtcdNode.Core/Etcd/EtcdLeaderGate.cs` (новый — гейт
  лидерства, п.9);
- `src/DataCluster.EtcdNode.Core/Etcd/EtcdLeaderEndpoint.cs` (новый —
  общий резолвер клиентского URL лидера etcd для мутаций:
  `FromMembers`/`ResolveAsync`; на него переведены `MembershipProcess` и
  `SeedLifecycleProcess`, п.10);
- `src/DataCluster.EtcdNode.App/Api/Operations/PutEtcdConfigHandler.cs` —
  txn `/etcd/config` на client URL лидера etcd напрямую, чтения —
  локальные endpoints; лидер не определён/недоступен, отказ txn или
  проигранная гонка — 503 (п.10);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/PutEtcdConfigHandlerTests.cs`
  (новый — +5 тестов, п.10);
- `src/DataCluster.Shared.Etcd/Coordination/ClaimStore.cs` —
  `ReleaseLeaderAsync` (п.9);
- `src/DataCluster.EtcdNode.App/SettingsPollerHost.cs` — ожидание гейта;
- `src/DataCluster.EtcdNode.App/Loops/EtcdAuthGate.cs` (новый —
  `TaskCompletionSource`-гейт: `WaitAsync(ct)`, `Open()`);
- `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs` — инициализация
  `ApiTrustSlot` (seed с `BootstrapCaPem` — временный CA; переключение на
  CA контура — после `BOOTSTRAP_WRITE` либо немедленно при `AUTH_PROBE`/
  re-probe → `ETCD_AUTH_ENABLED` у seed → `SwapToContourCa`; N1, N12).
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/EtcdAuthProcess.cs` —
  `AUTH_PROBE` (range без кредов) переживает learner-503, предложенный
  пароль не теряется (п.4); такт `RunAsync` — из `ScanIntervalSec` (N6);
- `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs` — learner-503 →
  `Unreachable` (env-серт), не `Broken` (п.6);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs`,
  `App/WorkerApiCertReaderTests.cs`,
  `Provisioning/EtcdAuthProcessTests.cs` — тесты толерантности к
  learner-503 (пп.3–4, 6);
- `src/tests/DataCluster.EtcdNode.UnitTests/Core/EtcdLeaderGateTests.cs`
  (новый — +7 тестов гейта лидерства, п.9);
- `src/tests/DataCluster.Shared.Etcd.UnitTests/Coordination/CoordinationTests.cs`
  — +1 тест `ReleaseLeaderAsync` (п.9).

**Точный состав изменений:**

1. Удалить нынешний синхронный seed-блок `Program.cs:52-98`
   (`SeedBootstrapProcess` + `SeedSelfStop`) И wrapper-ом совместимости
   `SeedBootstrapProcess.ExecuteAsync` из задачи 5 (вызов переезжает в
   `EtcdAuthProcess`); вместе с wrapper удалить мёртвые публичные
   `SeedBootstrapOutcome`/`SeedBootstrapResult` (N8): бутстрап исполняет
   `EtcdAuthProcess` (задача 2) через делегаты; `IContainerSelfStop`
   для `GracefulStop` передаётся в процесс (сборка драйвера — нынешняя
   функция `SeedSelfStop`, переносится как есть).
2. После `builder.Build()`: зарегистрировать `EtcdAuthGate`,
   `ApiTrustSlot`, `EtcdCredentialStore`, `EtcdAuthProcess`; пайплайн:
   `app.UseMiddleware<EtcdNodeApiAuthMiddleware>()` вместо
   `ClientCertAuthMiddleware` (задача 3); маршруты — как сейчас +
   password.
3. Начальные опции managed/external — env-фоллбек, БЕЗ синхронного
   чтения `/settings/**` до поднятия API (вариант A; канон `01` §4).
   Синхронный вызов `EtcdNodeEnv.LoadAsync` из `Program.cs:39-41` до
   `builder.Build()`/`app.StartAsync()` убрать: начальные опции
   managed/external — разбор env без чтения etcd (env-фоллбек; для
   managed топология и остальные настройки — из `/settings/**` после
   аутентифицированного перечитывания, до этого циклы закрыты гейтом);
   API поднимается на env-серте (существующий `WorkerApiCertReader` +
   `TlsEndpoints.ConfigureMtls`, п.6). Толерантность `EtcdNodeEnv.LoadAsync`
   (managed/external) — к двум ответам etcd на чтение `/settings/**` без
   кредов до получения пароля: auth-ошибке (401/auth-ошибка при
   включённом auth) и ответу learner `503 rpc not supported for learner`
   (managed-узел до promote — learner; факт прогона задачи 9, §7 п.12):
   в обоих случаях — env-фоллбек (`ConfigSource=env-fallback`), старт не
   роняется, API поднимается на env-серте. В ветке env-фоллбека managed
   (auth-ошибка или learner-503) до возврата `options` валидировать
   применимые к env инварианты (`EtcdNodeStartupChecks.EnsureValid` или
   эквивалент: имя, advertise-URL, пороги, циклы, watchdog-гард, слепки),
   пропуская только `DockerTopology` (у managed приходит из `/settings/**`,
   валидируется после reload); невалидный env —
   `InvalidOperationException` до старта (N3). Прочие ошибки чтения
   `/settings/**` (сеть/флейп/иные коды) и настоящие конфигурационные
   ошибки (невалидный `ETCDNODE_ROLE`, пустые имя/advertise-URL,
   невалидные env-значения порогов/циклов/слепков, битый PEM) —
   по-прежнему fail-fast до старта. Seed-путь — без изменения смысла:
   конфигурация только env, чтения `/settings/**` нет; порядок бутстрапа
   `g` §4 не меняется.
4. Запуск: `app.StartAsync()` (Kestrel слушает) → фоном
   `EtcdAuthProcess.RunAsync(ct)` (такт — `options.Loops.ScanIntervalSec`,
   не хардкод 5 с; `RunPollInterval` убран; N6): по завершении —
   (a) managed/external: `AUTH_PROBE` переживает learner-503 (остаётся в
   `AUTH_PROBE`, повтор тактом; пароль, предложенный через API, лежит в
   `EtcdCredentialStore` и не теряется); health-проба status (`StatusAsync`)
   при этом идёт без аутентификации и работает для learner'а (задача 1,
   `10` §2); после promote (learner → voter)
   проба получает auth-ошибку → `ETCD_AUTH_ENABLED` → проверка
   аутентифицированным range (`ETCD_AUTH_VERIFYING`) →
   `ETCD_AUTHENTICATED`; затем перечитать конфигурацию
   `EtcdNodeEnv.LoadAsync(gateway, endpoint)` аутентифицированным gateway
   (DI-gateway с `EtcdCredentialStore`) — существующий best-effort reload:
   ошибка чтения/невалидный набор — лог, прежний снапшот жив — и обновить
   снапшот `EtcdNodeOptionsProvider` (`ConfigSource=etcd`, значения
   `/settings/**`); (b) seed: ничего не перечитывать (конфигурация
   только env); (c) `EtcdAuthGate.Open()`. Ошибки внутри процесса —
   ретрай тактом (автомат `g`), процесс не роняет хост; фатальные
   конфигурационные ошибки env — как сейчас (fail-fast до старта, п.3).
5. Четыре hosted-сервиса: в начале `ExecuteAsync` —
   `await gate.WaitAsync(stoppingToken)` (гейт закрыт до auth — циклы не
   работают; `/healthz` открыт и во время бутстрапа).
6. `WorkerApiCertReader.ReadAsync` (чтение ключ
   `/workers/api_tls/etcdnode` до Kestrel): при auth-ошибке etcd
   (аутентификация включена, кредов ещё нет) и при ответе learner
   `503 rpc not supported for learner` — статус `Unreachable`
   (env-фоллбек: env-серт + warning), НЕ fail-fast и НЕ `Broken`
   (`Broken` — только битый JSON/PEM существующего ключа). Проверить
   классификацию: оба ответа — `Unreachable`; при необходимости — правка
   `WorkerApiCertReader`.
7. `/healthz`: проверить, что секция `etcd-reachable`
   (`ServiceProbes.EtcdReachableAsync`) использует DI-gateway с
   кредами (после auth — аутентифицированная проба, `10` §8); новых
   секций нет.
8. Health-проба status (`StatusAsync`) идёт без аутентификации и работает
   для learner'а (задача 1, `10` §2): `EnsureNodeAsync` и его
   health-ожидание не меняются; learner-503 в `AuthenticateAsync` больше не
   обрабатывается. Толерантность к learner-503 остаётся только у
   range-вызовов без кредов: `EtcdNodeEnv.LoadAsync` (стартовый range
   своего узла → env-фоллбек), `WorkerApiCertReader` (range без кредов →
   `Unreachable`) и `AUTH_PROBE`/re-probe (range без кредов → остаётся в
   `AUTH_PROBE`, пароль сохраняется).
9. Гейт лидерства (решение пользователя 2026-12-22; канон — блок «Канон
   уточнён (гейт лидерства)» §3.2: `08-operability` §1, `01-agent`
   §1/§2/§4, `processes/c-snapshot-export` F; канон изменён до кода,
   spec-first):
   - `EtcdLeaderGate` (`Core/Etcd/EtcdLeaderGate.cs`, новый):
     `IsLocalEtcdLeaderAsync(ct)` — `/v3/maintenance/status` локальной ноды
     (`EtcdDomainKeys.LocalEndpoint`, без аутентификации, `10` §2) →
     `LeaderMemberId`; member list с localhost → член с
     `Name == claims.InstanceId`; лидер тогда и только тогда, когда
     `Id == LeaderMemberId`. Не подтверждено: `LeaderMemberId` null (лидер
     etcd не известен), лидер etcd — другая нода, свой член не найден —
     `Success(false)`; status или member list не читаются — `Failed`.
     `ReconcileLeadershipAsync(ct)`: `IsLocalEtcdLeaderAsync` → `Failed` —
     если `claims.IsLeader`, `claims.ReleaseLeaderAsync(ct)` + warning,
     вернуть `Failed`; `false` — если `claims.IsLeader`,
     `ReleaseLeaderAsync` + info, вернуть `false`; `true` — если
     `claims.IsLeader`, вернуть `true`; иначе
     `claims.TryBecomeLeaderAsync(ct)` (успех — лог «etcdnode leadership
     acquired»). Лидерские тики исполняются только при
     `IsSuccess && Value` (клейм наш и локальный etcd подтверждён лидером
     etcd-кластера).
   - `ClaimStore.ReleaseLeaderAsync(ct)` (`Shared.Etcd/Coordination/
     ClaimStore.cs`): под lock снять удерживаемый `_leaderLease` и
     `_leaderGuard` (клейма нет — no-op); отменить guard (прерывает
     лидерские тики); `DeleteAsync` ключа `/etcd/leader` (с failover) +
     `RevokeSilentlyAsync(lease)` — клейм освобождается немедленно, не
     дожидаясь TTL.
   - `ReconcileLoop`/`SnapshotLoop` (`EtcdNode.App/Loops/`): вместо
     прямого `claims.IsLeader`/`TryBecomeLeaderAsync` — вызов
     `leaderGate.ReconcileLeadershipAsync(stoppingToken)` в начале тика;
     ошибка гейта — warning, лидерские фазы не идут; `EtcdLeaderGate` —
     параметр конструктора (DI). В `ReconcileLoop` гейт стоит после
     seed-тика (seed-автомат независим от лидер-клейма, `d-seed-lifecycle`
     §3) и до `TickLeaderAsync` (включая фазу `password` задачи 8).
   - `SnapshotLoop.TickLeaderAsync`: `SnapshotExporter` и
     `EtcdBackupTargetResolver` — только `[Localhost]` (статус/revision,
     статус-ключ, снятие слепка, S3-резолвер — локальная нода); C4
     (`SnapshotJob.MaintainAsync`, compact+defrag каждого члена) — по
     `TickEndpointsAsync(ct)` (localhost первым + client-грани членов из
     member list, `02-snapshots` §5; отказ member list — только localhost).
     Отказ самого `snapshot save` клейм не освобождает (локальный etcd
     доступен, лидерство etcd не потеряно) — warning тика, как раньше.
   - DI (`Program.cs`): `AddSingleton(sp => new EtcdLeaderGate(gateway,
     ClaimStore, логгер))` рядом с `ClaimStore`; `ReconcileLoop` и
     `SnapshotLoop` получают `EtcdLeaderGate` через конструктор.
   - Юнит-тесты: `EtcdLeaderGateTests` (+7, `EtcdNode.UnitTests/Core/`):
     `LocalEtcdLeader_AcquiresLeaderClaim`,
     `LocalEtcdNotLeader_DoesNotAcquireLeaderClaim`,
     `LocalEtcdLosesLeadership_ReleasesLeaderClaimAndCancelsGuard`,
     `LocalEtcdHasNoLeader_DoesNotAcquire`,
     `LocalMemberAbsentFromMemberList_ReleasesClaim`,
     `StatusUnavailable_ReleasesLeaderClaim`,
     `MemberListUnavailable_ReleasesLeaderClaim`;
     `CoordinationTests` (+1, `Shared.Etcd.UnitTests/Coordination/`):
     `ClaimStore_ReleaseLeader_DeletesKeyRevokesLeaseAndCancelsGuard`.
10. Клиентские API-мутации — на клиентский URL лидера etcd напрямую
    (решение пользователя 2026-12-22, 21:3x; канон — блок «Канон уточнён
    (клиентские API-мутации → лидер etcd)» §3.2; `07-api.md` §2
    «Эндпоинты», подраздел «Декларация состава»):
    - `EtcdLeaderEndpoint` (`Core/Etcd/EtcdLeaderEndpoint.cs`, новый):
      `FromMembers(members, leaderMemberId)` — клиентский URL лидера из
      фактов member list + `LeaderMemberId` (член с этим Id → первый
      непустой `ClientUrls`); `ResolveAsync(gateway, endpoints, ct)` —
      свежие факты с локальных endpoints: status localhost (без auth,
      `10` §2) → `LeaderMemberId` → member list localhost → непустой
      `ClientUrls[0]`; нет лидера/member list/члена/URL или ошибка чтения —
      transient `Result.Failed`, без fallback на localhost. Общий резолвер
      для мутаций: на него переведены `MembershipProcess`
      (`LeaderEndpointAsync` → `EtcdLeaderEndpoint.ResolveAsync`) и
      `SeedLifecycleProcess` (`RemovingSelf` → `EtcdLeaderEndpoint.
      FromMembers`), отдельного `LeaderClientUrl`/приватного резолва в
      процессах больше нет.
    - `PutEtcdConfigHandler` (`PUT /api/etcd/config`): валидация 0..7 →
      гвард кворума (external + N ≥ 3) → чтения member list и
      `/etcd/config` — по локальным endpoints → txn записи `/etcd/config`
      (ключа нет — `version==0`; есть — RMW по `mod_revision`,
      `created_unix` исходной декларации сохраняется) — ТОЛЬКО на
      client URL лидера etcd напрямую (`EtcdLeaderEndpoint.ResolveAsync`
      → `gateway.TxnAsync(leader, ...)`), без failover-обхода localhost;
      лидер не определён/недоступен, отказ txn на лидере или проигранная
      гонка (`Succeeded=false`) — `Result.Failed` (API отдаёт 503), клиент
      повторяет.
    - Юнит-тесты `PutEtcdConfigHandlerTests` (+5, `EtcdNode.UnitTests/App/`):
      `PutConfig_TxnGoesToLeaderClientUrl_NotLocalhost` (Theory×2: лидер
      etcd-seed/etcd2 → txn на `ClientUrls[0]` лидера, не localhost;
      остальные вызовы — только localhost), `PutConfig_LeaderUndefined_
      TransientFailed_NoTxnOnLocalhost`, `PutConfig_LeaderWithoutClientUrl_
      TransientFailed_NoTxnOnLocalhost` (лидер не определён/пустой client
      URL → Failed без txn), `PutConfig_LeaderTxnFails_NoLocalhostFallback`
      (отказ txn на лидере → одна попытка только на URL лидера, без
      localhost).

**Проверка:** `grep -n "ExecuteAsync" src/DataCluster.EtcdNode.App/Program.cs` —
пусто (синхронный вызов бутстрапа переехал в автомат; имя типа
`SeedBootstrapProcess` в `Program.cs` допустимо — wiring делегатов
`CheckMembersAsync`/`WriteMissingAsync`/`IContainerSelfStop` в
`EtcdAuthProcess`, п.1 точного состава);
`grep -n "EtcdAuthGate" src/DataCluster.EtcdNode.App/Program.cs` непуст;
`grep -rn "ClientCertAuthMiddleware" src/DataCluster.EtcdNode.App` —
только упоминания в комментариях/ссылках на замену;
`grep -rn "SeedBootstrapOutcome\|SeedBootstrapResult" src/` — пусто (N8);
`grep -rn "RunPollInterval" src/DataCluster.EtcdNode.Core` — пусто (N6);
`grep -n "EtcdLeaderGate" src/DataCluster.EtcdNode.App/Program.cs
src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs
src/DataCluster.EtcdNode.App/Loops/SnapshotLoop.cs` непуст;
`grep -n "ReleaseLeaderAsync"
src/DataCluster.Shared.Etcd/Coordination/ClaimStore.cs
src/DataCluster.EtcdNode.Core/Etcd/EtcdLeaderGate.cs` непуст;
`grep -n "EtcdLeaderEndpoint" src/DataCluster.EtcdNode.App/Api/Operations/PutEtcdConfigHandler.cs
src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs
src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedLifecycleProcess.cs`
непуст; `grep -n "TxnWithFailoverAsync"
src/DataCluster.EtcdNode.App/Api/Operations/PutEtcdConfigHandler.cs` — пусто;
сборка Release зелёная (§6.5). Поведение (тесты, вариант A):
- managed/external при включённом auth etcd и без кредов на старте
  стартует (не crash-loop), API поднят и отвечает (`/healthz`,
  `POST /api/etcd/password` доступен до получения пароля) — начальный
  `LoadAsync` не является предусловием старта API; то же для managed до
  promote: `LoadAsync` получает learner-503 → env-фоллбек,
  `WorkerApiCertReader` → `Unreachable` (env-серт), API поднят;
- managed до promote (learner): `EtcdAuthProcess` в `AUTH_PROBE`
  переживает learner-503 (остаётся в `AUTH_PROBE`, повтор тактом),
  предложенный через API пароль не теряется (лежит в
  `EtcdCredentialStore`); после promote проба получает auth-ошибку →
  `ETCD_AUTH_ENABLED` → `ETCD_AUTH_VERIFYING` → `ETCD_AUTHENTICATED`;
- health-проба status (`StatusAsync`) learner'а идёт без аутентификации
  (без вызова `authenticate` и без `Authorization`) и успешна до promote;
  `EnsureNodeAsync` и его health-ожидание не меняются;
- после получения пароля, promote (managed) и `ETCD_AUTHENTICATED`
  конфигурация перечитана аутентифицированным gateway: в снапшоте
  `EtcdNodeOptionsProvider` применены значения `/settings/**`
  (`ConfigSource=etcd`), затем `EtcdAuthGate.Open()` — циклы стартуют;
- seed не затронут: конфигурация только env, `/settings/**` не читается,
  порядок бутстрапа `g` §4 прежний (`EtcdAuthProcessTests` seed-ветка,
  `SeedBootstrapProcessTests`, `SeedBootstrapIntegrationTests`);
- толерантность — к auth-ошибке отсутствия кредов и learner-503:
  настоящие конфигурационные ошибки env и прочие ошибки чтения
  `/settings/**` по-прежнему fail-fast (юнит-тесты
  `EtcdNodeEnvTests`/`EtcdNodeStartupChecksTests`); managed + auth-ошибка/
  learner-503 + невалидный env (порог/цикл) — `InvalidOperationException`
  до старта, валидный env-фоллбек стартует (N3);
- seed с `BootstrapCaPem` и уже включённым auth (`AUTH_PROBE` → auth-ошибка):
  слот доверия немедленно на CA контура (`BootstrapActive=false`),
  `BOOTSTRAP_WRITE` не ждётся; временный CA → 401, контурный CN `etcdnode`
  → 200 (N1);
- такт `EtcdAuthProcess.RunAsync` — из `ScanIntervalSec` (не 5 с; N6);
  интеграционные серии
  `SingleLeaderTests` (managed-контейнеры создаются при уже включённом
  auth; до promote — learner), `SnapshotAgentTests` (перезапуск external
  при включённом auth), `SettingsFromEtcdTests` (external: `source: etcd`
  после auth) — зелёные.
- гейт лидерства (задача 6 п.9): локальный etcd — лидер etcd-кластера →
  клейм `/etcd/leader` берётся и удерживается; лидер etcd — другая нода,
  лидер не известен, свой член не найден, status/member list недоступны →
  клейм не берётся, удерживаемый освобождается немедленно
  (`ReleaseLeaderAsync`, не по TTL), лидерские тики прерываются гвардом;
  отказ `snapshot save` клейм не освобождает; статус/экспорт/бэкап идут
  только к `[Localhost]`, C4 (compact+defrag) — по client-граням членов из
  member list; юнит-тесты `EtcdLeaderGateTests` (+7) и
  `ClaimStore_ReleaseLeader_...` (+1) — зелёные.
  Клиентские API-мутации (задача 6 п.10): txn записи `/etcd/config` идёт на
  `ClientUrls[0]` лидера etcd, не на localhost; чтения — локальные
  endpoints; лидер не определён/недоступен, отказ txn или проигранная
  гонка — 503 без fallback на localhost (`PutEtcdConfigHandlerTests` +5).

### Задача 7 — env managed-узла и TLS-материал лидера

**Цель:** managed-контейнер получает полный env `01` §3; лидер имеет
материал для инжекта и исходящих вызовов.

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeSpecBuilder.cs`;
- `src/DataCluster.EtcdNode.Core/Membership/EtcdProvisioningOptions.cs` —
  поле TLS-материала;
- `src/DataCluster.EtcdNode.Core/Api/EtcdNodeNeighborClient.cs` (новый);
- `src/DataCluster.EtcdNode.App/Program.cs` — DI/заполнение материала;
- `src/tests/DataCluster.EtcdNode.UnitTests/Core/EtcdNodeSpecBuilderTests.cs`
  — обновление + новые тесты.

**Точный состав изменений:**

1. `EtcdProvisioningOptions` += `ApiTlsMaterial` (record: `ServerCertPem`,
   `ServerKeyPem`, `ClientCaPem`, `ClientCertPem`, `ClientKeyPem` —
   string?); заполняется из `EtcdNodeOptions.Api.Tls` (включая новые поля
   задачи 4) при регистрации DI и при live-обновлении
   (`EtcdNodeSettingsApplier` — рядом с `provisioning.AgentEnv = ...`).
   Параметр конструктора — ОПЦИОНАЛЬНЫЙ (default null): `NewRig`
   (`MembershipProcessTests.cs:59` — 8 позиционных аргументов) остаётся
   компилируемым до задачи 9 (дерево собираемо после задачи 7); материал
   отсутствует — `Build` отклоняет тик (п.2).
2. `EtcdNodeSpecBuilder.Build(k, options, initialCluster)`: env +=
   `ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA/CLIENT_CERT/CLIENT_KEY` из
   `options.ApiTlsMaterial` (PutIf-семантика: пустое значение — ключ не
   пишется). Материал полностью отсутствует (все поля null) — `Build`
   возвращает результат «материала нет» (вызывающий — тик доводки —
   отклоняет с логом и повторяет следующим тиком; `ApiTlsProcess`
   перевыпустит ключ).
3. `EtcdNodeNeighborClient` (новый): `PostPasswordAsync(string nodeUrl,
   string password, CancellationToken)` — `HttpClient` с
   `SocketsHttpHandler.SslOptions`: клиентский сертификат —
   `ClientCertPem/KeyPem` (внутренний `etcdnode`), доверие —
   `ClientCaPem` (CA контура; серверный серт SAN-канонический —
   `00` §1 «Параметры выпуска сертов API»); код 200 — успех; 400/409/4xx/
   сетевая — ошибка с кодом (без тела пароля); пароль не логируется.
4. Тесты: env managed содержит ровно 7 ключей `01` §3 при полном
   материале; частичный материал — только заполненные ключи;
   отсутствие материала — отказ `Build`; `NeighborClient` — запрос
   содержит тело `{"password":...}` и клиентский серт (fake handler).

**Проверка:** `grep -n "ETCDNODE_API_TLS_CLIENT_CERT"
src/DataCluster.EtcdNode.Core/Membership/EtcdNodeSpecBuilder.cs` непуст;
`grep -rn "ETCDNODE_ETCD_PASSWORD" src/` — пусто; юнит-тесты задачи —
зелёные.

### Задача 8 — доставка пароля лидером (`g` §3)

**Цель:** лидер выдаёт пароль managed/external-членам: при создании — в
бюджете до promote; далее — каждый тик (перезапуски/repair).

**Канон (spec-first, до кода):** реализатор уточняет `g` §3,
`05-membership` §2, `a-membership` A2/A5 (при необходимости `01-agent`
§4): фиксируется факт learner (`503 rpc not supported for learner` до
promote) и смысл подтверждения доставки — HTTP 200 (`PASSWORD_CONFIRMED`),
а не появление instances-ключа; правка кода задачи 8 — после уточнения
канона. Формулировка `05` §2 «не подтвердил auth» исправлена на «не
получил подтверждения доставки пароля (200) в бюджете» (N9).

**Канон уточнён (spec-first, до кода; решение лида):** `10-etcd-auth.md`
§2 — maintenance Status не требует аутентификации (`EtcdGateway.StatusAsync`
всегда без токена и без `/v3/auth/authenticate`, даже при заданных
кредах), остальные вызовы — с кредами/токеном, снимок — с токеном только
к localhost своего узла; `06-node-supervision.md` §1 — health-проба
(maintenance Status) без аутентификации, member list — с кредами `root`;
факт — единственный источник `10` §2. Health-проба status идёт без auth и
работает для learner'а; `EnsureNodeAsync` и его health-ожидание не
меняются; learner-503 в `AuthenticateAsync` больше не обрабатывается
(`IsLearnerUnsupported` остаётся для `EtcdNodeEnv.LoadAsync`).

**Канон — транспорт member-API при включённом auth (spec-first, до кода;
решение лида, §7 п.14):** `05-membership.md` §6 — единственный источник
факта: мутирующие member-RPC (`MemberAddAsync`, `MemberRemoveAsync`,
`MemberPromoteAsync`, включая откаты) адресуются клиентскому URL лидера
etcd (`LeaderMemberId` из `/v3/maintenance/status` → член member list →
его `ClientUrls[0]`) с кредами; member list/чтения — по-прежнему
`http://localhost:2379` своего узла с кредами, status — без
аутентификации (`10` §2); лидер не определён/недоступен —
transient-отказ, повтор тиком, без фолбэка на localhost. Причина (N11):
при включённом auth peer-переадресация с follower'а на лидера etcd по
peer-каналу теряет контекст аутентификации ТОЛЬКО у `promote`
(`auth: user name is empty`, клиенту — 503 `request timed out`) — `promote`
через follower отвергается; `add`/`remove` идут через Raft-предложение и
через follower работоспособны. По решению проекта все три мутирующих
member-RPC (`add`/`remove`/`promote`) адресуются клиентскому URL лидера
etcd единообразно, без fallback на localhost. `a-membership.md` A0/A5 — при необходимости
ссылкой на `05` §6 (без дублирования); `d-seed-lifecycle.md` §3 (строка о
локальной etcd-грани для member remove) — ссылкой на `05` §6 при
изменении транспорта remove seed (п.6). Правка канона — ДО кода задачи 8.

**Канон уточнён (гейт лидерства; spec-first, до кода; решение пользователя
2026-12-22):** `08-operability.md` §1, `01-agent.md` §1/§2/§4,
`processes/c-snapshot-export.md` F — см. блок «Канон уточнён (гейт
лидерства)» §3.2. Лидерские тики (включая фазу `password`) исполняются
только на ноде etcd-лидера: `ReconcileLoop`/`SnapshotLoop` идут через
`EtcdLeaderGate.ReconcileLeadershipAsync` (задача 6 п.9); при потере
локальным etcd лидерства клейм освобождается и фаза `password` не
исполняется. `SnapshotLoop`: статус/экспорт/бэкап — только `[Localhost]`,
C4 — по членам (задача 6 п.9). Обычные KV-операции внутренних циклов/
lease/клеймов/`instances`/`api` — через локальный etcd `localhost:2379`;
клиентские API-мутации (например `PUT /api/etcd/config`) — на клиентский
URL лидера etcd напрямую (решение пользователя 21:3x; `07-api.md` §2
«Эндпоинты», подраздел «Декларация состава», задача 6 п.10); C4 — по
членам (§8). `01-agent.md` §2 и `README.md` дополнены исключением:
клиентские API-мутации (txn `/etcd/config`) — на клиентский URL лидера etcd
напрямую (ссылка на `07-api.md` §2 «Декларация состава»); member-мутации —
на лидера (`05-membership.md` §6); координация/чтения/статус/экспорт/бэкап
— localhost; обслуживание compact+defrag — по членам (N17). Ссылки на `08`
§1 как на источник правила API-мутаций в `07-api.md` и комментариях
(`EtcdLeaderEndpoint.cs`, `PutEtcdConfigHandler.cs`, `EtcdNodeApiFactory.cs`,
`PutEtcdConfigHandlerTests.cs`) убраны (N18).

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Provisioning/IEtcdNodePasswordDelivery.cs`
  (новый — интерфейс: `DeliverAndConfirmAsync(node, progress, ct)` для
  гейта `AddAsync`/`ResumeAsync` + `TickAsync(members, ct)` для
  фазы тика; `ILoopProgress` — heartbeat итераций ожидания/членов; N2;
  интерфейс — для инъекции тест-двойка в риг, задача 9);
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/PasswordDeliveryProcess.cs`
  (новый — реализация интерфейса; `ILoopProgress? progress` — через
  конструктор, `TickAsync(members, ct)` отмечает итерации по членам);
- `src/DataCluster.EtcdNode.Core/Etcd/EtcdLeaderEndpoint.cs` (новый —
  общий резолвер клиентского URL лидера etcd для мутаций: `FromMembers`/
  `ResolveAsync`; на него переведены `MembershipProcess` и
  `SeedLifecycleProcess`, п.6);
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`
  — `ILoopProgress? progress` в конструкторе (дефолт `null`; передаётся в
  оба вызова `DeliverAndConfirmAsync(..., progress, ct)`); member-мутации
  (`MemberAddAsync`, `MemberRemoveAsync`, `MemberPromoteAsync`, включая
  откаты) — через `MemberMutationAsync` → `LeaderEndpointAsync` →
  `EtcdLeaderEndpoint.ResolveAsync(gateway, endpoints, ct)` на client URL
  лидера etcd (п.6);
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedLifecycleProcess.cs`
  — `RemovingSelf`: `MemberRemoveAsync` на URL лидера etcd
  (`EtcdLeaderEndpoint.FromMembers(members, etcdLeaderId)` по фактам тика:
  `LeaderMemberId` → член member list → непустой `ClientUrls[0]`); чтения/
  member list/status/move-leader — localhost (п.6);
- `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs`,
  `ReconcileLoop.cs` — фаза `password`; `TickAsync(members, ct)` (прогресс —
  из конструктора `PasswordDeliveryProcess`); `ReconcileLoop` — также
  правка задачи 6 (гейт лидерства, DI `EtcdLeaderGate`);
- `src/DataCluster.EtcdNode.App/Program.cs` — DI (`ILoopProgress` → в
  конструкторы `PasswordDeliveryProcess`, `MembershipProcess`,
  `SeedLifecycleProcess`);
- `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/` — тесты
  (`PasswordDeliveryProcessTests`, `MembershipProcessProgressTests`,
  `MembershipProcessLeaderEndpointTests`, `SeedLifecycleProcessTests`);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs`
  — точечная правка `NewRig` (`:73`): новый аргумент `MembershipProcess`
  — `IEtcdNodePasswordDelivery` (обязательный параметр — дерево собираемо
  после задачи 8; `progress` — опциональный параметр конструктора, дефолт
  `null`); внедряется тест-двойк `IEtcdNodePasswordDelivery` (приватный
  класс в файле); `RigGateway` — рерайт leader client URL на `env.Endpoint`
  (п.6).

**Точный состав изменений:**

1. `PasswordDeliveryProcess` (реализует `IEtcdNodePasswordDelivery`):
   зависимости — gateway (чтение
   `/etcd/instances/<id>`), `EtcdNodeNeighborClient`, стор пароля
   (у лидера пароль есть после auth), `EtcdProvisioningOptions`,
   `TimeProvider`, `ILoopProgress? progress` (через конструктор, дефолт
   `null`), логгер.
   Подтверждение доставки — HTTP 200 (`PASSWORD_CONFIRMED`, `g` §3), а не
   появление instances-ключа: managed-узел до promote — learner, его etcd
   отвергает клиентские KV-RPC `503 rpc not supported for learner`
   (факт прогона задачи 9, §7 п.12), поэтому `/etcd/instances/<id>` до
   promote не записать. Ключ появляется после promote: агент становится
   voter, проходит проверку кредов (`ETCD_AUTH_ENABLED` →
   `ETCD_AUTH_VERIFYING` → `ETCD_AUTHENTICATED`) и пишет свой ключ
   (`ClaimStore`/keepalive).
   - `TickAsync(members, ct)`: для каждого managed/external-члена:
     `/etcd/instances/etcd-node-<k>` (или `etcd1/2/3`) отсутствует →
     `PostPasswordAsync(https://<имя>:8080/api/etcd/password, пароль)`;
     200 — подтверждение получено (`PASSWORD_CONFIRMED`); ожидания
     instances-ключа нет; до его появления (learner до promote) повтор
     того же пароля идемпотентен (200) и прекращается, когда ключ
     появился; 409/ошибка — лог (без пароля), повтор следующим тиком
     (`g` §3: `PASSWORD_REJECTED` → повтор).
     На каждой итерации по члену — `progress.Mark()` (`ILoopProgress` из
     конструктора `PasswordDeliveryProcess`; heartbeat, чтобы
     последовательные POST с таймаутом 10 с не превысили порог watchdog
     reconcile; N2).
     Состояния доставки — `enums` §7 (внутренний enum процесса).
   - Член с существующим `/etcd/instances/<id>` — пропуск (auth
     подтверждён).
2. `MembershipProcess` — один гейт в ДВУХ путях, ПЕРЕД `PromoteAsync`;
   `MembershipProcess` получает `ILoopProgress? progress` через конструктор
   (дефолт `null`; DI уже регистрирует `ILoopProgress` → `HealthState`,
   `Program.cs:91,301`) и передаёт его в `DeliverAndConfirmAsync` в обоих
   вызовах (`AddAsync` — `:184`, `ResumeAsync` — `:233`) — `progress: null`
   не допускается (N2):
   - `DeliverAndConfirmAsync(k, progress, ct)` (гейт
     `AddAsync`/`ResumeAsync`): если `/etcd/instances/etcd-node-<k>` уже
     есть → успех без вызова `PostPasswordAsync`; иначе
     `PostPasswordAsync`; HTTP 200 — подтверждение доставки
     (`PASSWORD_CONFIRMED`) → успех СРАЗУ, без ожидания instances-ключа;
      409/ошибка/недоступность — повтор в бюджете `NodeBootSec` (итерации
      с `progress.Mark()` на КАЖДОЙ итерации ожидания, задержка ~1 с —
      как в `EtcdNodeProvisioner`; N2: без heartbeat watchdog reconcile
      (2×15=30 с) сносит лидера раньше исчерпания бюджета 100 с);
      исчерпание бюджета — ошибка. После promote managed-агент становится
     voter, проходит проверку кредов и записывает `/etcd/instances/<id>`.
   - `AddAsync` (создание): после `EnsureNodeAsync` (успех) и ДО
     `PromoteAsync` — `IEtcdNodePasswordDelivery.DeliverAndConfirmAsync(
     k, progress, ct)` (прогресс — `ILoopProgress` из конструктора
     `MembershipProcess`); успех → `PromoteAsync`; исчерпание
     бюджета → ошибка тика (существующая rollback-ветка `AddAsync`
     откатывает члена). `EnsureNodeAsync` и его health-ожидание не
     меняются: health-проба status идёт без аутентификации и работает для
     learner'а (задача 1, `10` §2). Основание — `05` §2 / `a-membership` A5 (в
     уточнении канона: подтверждение доставки — 200, см. выше);
   - `ResumeAsync` (takeover-доводка PROVISIONING-члена): ПЕРЕД
     `PromoteAsync` — тот же гейт через `DeliverAndConfirmAsync`
     (бюджет `NodeBootSec`, `progress` — `ILoopProgress` из конструктора
     `MembershipProcess`). Основание —
     `a-membership` A2 («перед promote — подтверждение доставки пароля
     (HTTP 200) и выдача пароля»), `enums` §1
     (`RUNNING` — voting; auth подтверждается после promote): фаза
     `password` тика (п.3) этот
     promote НЕ гейтит — membership в тике исполняется раньше доставки
     пароля.
3. `LeaderTickPhases` += фаза `Password` (после `Supervisor`, до
   `ApiTls`); `ReconcileLoop` — проводка: `password →
   passwordDelivery.TickAsync(freshMembers, ct)` (состав — из фактов тика;
   `ILoopProgress` — через конструктор `PasswordDeliveryProcess` в DI,
   heartbeat на итерациях по членам; N2; ошибки фазы — в aggregate, цикл не
   рвётся). Лидерский тик — только при подтверждённом локальном лидерстве
   etcd (гейт задачи 6 п.9): при неподтверждённом/ошибке
   `ReconcileLeadershipAsync` фаза `password` не исполняется, клейм
   освобождён.
4. DI (`Program.cs`): `EtcdNodeNeighborClient`,
   `PasswordDeliveryProcess` (как `IEtcdNodePasswordDelivery`),
   передача в `MembershipProcess`/`LeaderTick`. Интерфейс — для рига
   (задача 9, тест-двойк): реальный путь доставки (лидер → API
   managed-агента) из тест-хост-процесса недостижим (`EtcdNodeSpec` —
   без host-портов; хост не резолвит DNS docker-сети — прецедент
   `RigGateway`).
5. Тесты (fake gateway/neighbor): `DeliverAndConfirmAsync` — HTTP 200 →
   успех сразу, без появления instances-ключа (запрос ровно один,
   ожидания ключа нет); instances-ключ уже есть → успех без вызова
   `PostPasswordAsync`; 409/ошибка/недоступность → повтор в бюджете
   `NodeBootSec` с `progress.Mark()` на КАЖДОЙ итерации ожидания
   (тест-двойник `ILoopProgress` фиксирует вызовы `Mark()`), исчерпание
   бюджета → ошибка (и откат в `AddAsync`); `MembershipProcess` передаёт
   ненулевой `ILoopProgress` (из конструктора) в `DeliverAndConfirmAsync`
   (оба пути); `PasswordDeliveryProcess.TickAsync(members, ct)` отмечает
   итерации по членам (`ILoopProgress` из конструктора; N2; тесты
   `PasswordDeliveryProcessTests.DeliverAndConfirm_MarksProgressOnEveryWaitIteration`,
   `TickAsync_MarksProgressPerMember`, `MembershipProcessProgressTests`);
   пароль в логах отсутствует; `TickAsync` — триггер по отсутствию
   instances-ключа, пропуск подтверждённого члена, 409 — повтор тиком;
   фаза тика вызывается лидером.
6. Транспорт member-мутаций при включённом auth (решение лида, §7 п.14;
   канон — блок «Канон — транспорт member-API...» выше, `05-membership`
   §6 — до кода):
   - Общий резолвер `EtcdLeaderEndpoint` (`Core/Etcd/EtcdLeaderEndpoint.cs`):
     `FromMembers(members, leaderMemberId)` — клиентский URL лидера из
     фактов (член с `Id == LeaderMemberId` → первый непустой `ClientUrls`);
     `ResolveAsync(gateway, endpoints, ct)` — свежие факты с локальных
     endpoints: status (без аутентификации, `10` §2) → `LeaderMemberId` →
     member list → член с этим Id → первый непустой `ClientUrls[0]`.
     Любой отказ (status/member list failed, `LeaderMemberId` null, член не
     найден, `ClientUrls` пуст) → `Result.Failed` (transient); фолбэка на
     localhost или другие endpoint'ы для мутации НЕТ. На него переведены:
     `MembershipProcess.LeaderEndpointAsync` → `EtcdLeaderEndpoint.
     ResolveAsync(gateway, endpoints, ct)` (`MembershipProcess.cs:429-430`;
     вызывается из `MemberMutationAsync`, `:401-416`);
     `SeedLifecycleProcess.RemovingSelf` →
     `EtcdLeaderEndpoint.FromMembers(members, etcdLeaderId)`
     (`SeedLifecycleProcess.cs:158`); приватного `LeaderClientUrl` больше
     нет. `MembershipProcess.LeaderEndpointAsync` и `MemberMutationAsync`
     сохранены как обёртки вызова.
   - `MembershipProcess`: все member-мутации идут через
     `MemberMutationAsync` (`:401-416`): `MemberAddAsync` в `AddAsync`
     (`:137-139`), `MemberRemoveAsync` в `RemoveAsync` (`:282`; включая
     откаты `AddAsync` — `:172`, `:187` — и вывод при переборе/замене —
     `:75`, `:84`), `MemberPromoteAsync` в `PromoteAsync` (`:267`); перед
     каждой мутацией — свежий `LeaderEndpointAsync(ct)`; отказ резолва →
     `Result.Failed` тика (transient, повтор следующим тиком, мутация не
     отправляется); успех → вызов gateway с URL лидера (`ClientUrls[0]`) и
     кредами (gateway — с `EtcdCredentialStore`); старые
     `MemberFailoverAsync`/`MemberRemoveFailoverAsync`/
     `MemberPromoteFailoverAsync` для мутаций удалены (перебора
     endpoint'ов/фолбэка на follower нет). Member list/чтения
     (`GetAsync`/`RangeAsync`/`PutAsync`/`DeleteAsync`, журнал) —
     по-прежнему `endpoints` (`http://localhost:2379`) с кредами; status
     (`StatusAsync`) — по-прежнему `endpoints`, без аутентификации
     (`10` §2, задача 1). Отказ мутации на
     leader-endpoint (503 `request timed out`, сеть, иная transient-ошибка)
     → `Result.Failed`, состояние не меняется (learner остаётся
     PROVISIONING — resume следующим тиком; член при remove остаётся в
     составе — повтор следующим тиком); существующие откаты (`AddAsync`:
     ошибка add → чистка листов; ошибка доставки пароля/исчерпание
     бюджета → `RemoveAsync`-откат) сохраняются, откатный remove тоже идёт
     на leader-endpoint.
   - `SeedLifecycleProcess.RemovingSelf`: `MemberRemoveAsync` — на URL
     лидера etcd: `EtcdLeaderEndpoint.FromMembers(members, etcdLeaderId)`
     (`SeedLifecycleProcess.cs:158`: `LeaderMemberId` → член member list →
     первый непустой `ClientUrls[0]`); лидер не определён
     (`null`) → transient: состояние остаётся `REMOVING_SELF`, self-stop
     не вызывается, повтор следующим тиком, localhost-fallback нет;
     `GetAsync`/`MemberListAsync`/`StatusAsync`/`RangeAsync` и
     `MoveLeaderAsync` (вызывается только когда seed — лидер etcd) —
     по-прежнему `etcdEndpoint` (localhost); сверка факта после неудачного
     remove (`MemberListAsync(etcdEndpoint)`) — localhost. Путь remove при
     auth проверяется юнит-тестами ниже и существующим интеграционным
     `SeedLifecycle_RealEtcd_MovesLeaderRemovesSelf_ThenSelfStop`
     (остаётся зелёным).
   - Интеграционный риг `RigGateway` (`MembershipProcessTests.cs`):
     хост-процесс теста не резолвит DNS сети контура — `Rewrite`
     дополнительно отображает `http://etcd-seed:2379` → `env.Endpoint`;
     для member-мутаций (`MemberAddAsync`/`MemberRemoveAsync`/
     `MemberPromoteAsync`) клиентский URL managed-члена
     `http://etcd-node-<k>:2379` (лидер etcd в риге после move-leader)
     также отображается на `env.Endpoint`; probe-семантика `StatusAsync`
     для `http://etcd-node-<k>:2379` сохраняется (это проба узла, не
     leader-endpoint).
   - Тесты (юнит, `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/`,
     fake gateway; `MembershipProcessLeaderEndpointTests` —
     6 Fact + 1 Theory×2; `SeedLifecycleProcessTests.RemoveSelf_*`):
     * выбор leader-endpoint для мутаций: `MembershipProcess` — member
       add/promote/remove (включая откатный remove) вызываются с
       `ClientUrls[0]` члена-лидера (например, `http://etcd-node-2:2379`),
       НЕ с localhost; member list — с localhost (с кредами); status — с
       localhost без аутентификации (`10` §2);
     * лидер не определён (`LeaderMemberId` null / member list/status
       failed / лидер отсутствует в member list / пустые `ClientUrls`) —
       мутация не отправляется, тик `Failed` (transient), повтор
       следующим тиком после появления лидера успешен; фолбэка на
       localhost нет;
     * transient-отказ мутации на leader-endpoint (503/timeout) —
       `Result.Failed`, повтора на localhost нет, состояние сохраняется
       (PROVISIONING/член в составе), следующий тик повторяет;
     * `SeedLifecycleProcess`: `RemovingSelf` вызывает `MemberRemoveAsync`
       с `ClientUrls[0]` лидера (не localhost); status/member list/range/
       get/move-leader — localhost; лидер недоступен/не определён —
       остаётся `REMOVING_SELF`, self-stop не вызывается, повтор тиком;
     * существующие `SeedLifecycleProcessTests` остаются зелёными:
       фикстуры `Managed`/`Seed`/`Rig` дополняются `ClientUrls` и
       членом-лидером с `Id == LeaderId` (иначе leader-endpoint не
       резолвится); ожидания `MemberRemoveCalls` — endpoint = leader
       client URL; `MembershipProcessProgressTests` (voting-член, мутаций
       нет) остаётся зелёным; интеграционный `MembershipProcessTests`
       зелёный через `RigGateway`.

**Проверка:** `grep -n "api/etcd/password"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/PasswordDeliveryProcess.cs`
непуст; `grep -n "Password" src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs`
непуст; `grep -rn "PostPasswordAsync\|/api/etcd/password"
src/DataCluster.EtcdNode.Core` — только neighbor/delivery; юнит-тесты —
зелёные; `grep -n "LeaderEndpointAsync\|MemberMutationAsync"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` —
непуст; `grep -n "EtcdLeaderEndpoint.ResolveAsync"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` —
непуст; `grep -n "EtcdLeaderEndpoint.FromMembers"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedLifecycleProcess.cs` —
непуст; `grep -n "LeaderClientUrl"
src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedLifecycleProcess.cs` —
пусто; файл `src/DataCluster.EtcdNode.Core/Etcd/EtcdLeaderEndpoint.cs`
существует; точечная правка `NewRig` выполнена
(`MembershipProcessTests.cs:73` — новый аргумент `MembershipProcess`),
решение собирается.

### Задача 9 — интеграционные фикстуры и тесты auth-пути

**Цель:** интеграционный контур живёт с аутентифицированным etcd —
харнесс с auth строится на этапе 3 (ответ 8.1, безусловно); тесты
operation password на живом узле.

**Файлы:**
- `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs`
  (общий контур);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs`
  (безусловно поднимает три внешних узла-агента — `SingleLeaderTests`);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`
  (`ManagedServicesLiveTests`, `ApiTlsLiveTests`);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/SettingsFromEtcdTests.cs`
  — фикстура `EtcdSettingsEnvironment` (BuildNode агента `external` —
  `SettingsFromEtcdTests`);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/` — новый тест
  `PasswordEndpointTests.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs`
  — WAF-риг `LocalhostRewritingGateway.Rewrite` рерайтит client URL лидера
  etcd `http://etcd-seed:2379` на endpoint фикстуры (хост-процесс WAF вне
  docker-сети; сценарии `EtcdApiTests` не меняются);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs`
  — ПЯТЫЙ затрагиваемый интеграционный тест (фикстура
  `EtcdMembershipEnvironment` — голый etcd + owns3, агенты создаёт
  драйвер; п.5);
- `src/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs`
  — фикстура `EtcdMembershipEnvironment` (включение auth риг-etcd —
  п.5; добавлен по наблюдению О3 ревью);
- существующие интеграционные тесты — только в части учёта пароля
  (gateway фикстуры), сценарии не меняются.

Покрытие интеграционных тестов этапа 3 — ПЯТЬ затрагиваемых:
ЧЕТЫРЕ фикстуры, поднимающие агентов образа `datacluster/etcdnode:dev`
(`EtcdNodeEnvironment`, `EtcdNodeLiveLeaderEnvironment`,
`EtcdNodeServicesEnvironment`, `EtcdSettingsEnvironment`) — паттерн
п.1 (включение auth + раздача пароля агентам + `Gateway` с кредами);
ПЯТЫЙ — `MembershipProcessTests` (фикстура `EtcdMembershipEnvironment`,
агентов не поднимает — голый etcd + owns3; конструкторы правят задачи
7–8, рантайм-обработка — п.5). НЕ затрагиваются: `MemberApiBehaviorTests`
(member-API голого etcd: без агентов, без `MembershipProcess`, путь
теста не меняется — фиксируется явно); `MtlsApiTests` (in-memory
`Shared.Tls`-middleware — не меняется); `EtcdApiTests` (WAF-хост
`WebApplicationFactory<Program>`, роль `external`, `AllowInsecureHttp`,
циклы удалены; голый etcd — запускает НОВЫЙ `Program` (задача 6): auth-
процесс фоновый (хост не блокирует), WAF-режим — pass-through (задача
3); проверяется гейтом §6.8). После этапа 3 все интеграционные серии
`DataCluster.EtcdNode.IntegrationTests` зелёные, гейт §6.8 проходит.
`SingleLeaderTests` — зелёный: etcdNode-лидер только на ноде etcd-лидера
(гейт лидерства, задача 6 п.9), агент-лидер и etcd-лидер совпадают;
promote и member-мутации идут на client URL etcd-лидера (задача 8 п.6,
§7 п.14). Живое подтверждение гейта — п.6 и §7 п.16.

**Точный состав изменений:**

1. Обработка фикстур (КАЖДАЯ из четырёх — по этому паттерну): тестовый
   пароль — константа фикстуры (живёт только в харнессе и памяти агентов —
   спека §6.1). После старта
   контейнеров и доступности client-грани node1 (существующий бюджет
   ожидания старта — НЕ новый): харнесс сам включает auth
   (`AuthUserAddAsync(root, пароль)` + `AuthUserGrantRoleAsync(root, root)`
   + `AuthEnableAsync` — учётка ДО auth, `10` §6, решение 8.4; харнесс
   в роли seed, `10` §3 строка «тестовый харнесс»); затем раздаёт пароль агентам каждого узла:
   `POST https://<имя узла>:8080/api/etcd/password` через хост-порт
   узла, ОТДЕЛЬНЫЙ харнесс-серт CN `etcdnode`
   (`TestPki.IssueCertificate(ApiCaPem, ApiCaKeyPem, "etcdnode")` — серт
   фикстур CN `panel`, вне фазы бутстрапа даёт 403: `09` §2/`10` §5), тело
   `{"password":...}`;
   ожидание 200 (повтор 409-го же пароля допустим — идемпотентен).
   `Gateway` фикстуры — `EtcdGateway` с тем же паролем (креды).
2. Гонка «агент стартовал до включения auth» — ответ 8.2 принят
   (повторная проба, задача 0): фикстура ничего дополнительно не ждёт —
   автомат агента сам переходит в `ETCD_AUTH_ENABLED` на повторной пробе;
   пароль раздаётся после включения auth харнессом (повтор с тем же
   паролем идемпотентен — 200; гонка «пароль раньше пробы» закрыта stor'ом
   пароля — задача 2 п.3). Health-проба status (`StatusAsync`) идёт без
   аутентификации и работает для learner'а; `EnsureNodeAsync` и его
   health-ожидание не меняются; learner-503 в `AuthenticateAsync` не
   обрабатывается (задача 1, `10` §2): прогон подтверждает health-пробу
   learner'а (`EnsureNodeAsync`, `NodeSupervisor.ObserveAsync`) до выдачи
   пароля/promote.
3. `PasswordEndpointTests.cs` (на живом узле фикстуры): тот же пароль —
   200; другой пароль — 409; пустая строка — 400; без клиентского серта —
   401; чужой CN — серт фикстуры CN `panel`
   (`EtcdNodeEnvironment.cs:188`) или иной CN через `TestPki` — 403;
   пароль в ответе отсутствует.
4. Проверка бутстрап-бюджета: весь путь «старт фикстуры → auth → пароли
   → агенты в циклах» укладывается в существующий бюджет ожидания старта
   фикстуры (≤ 100 с, AGENTS.md); новых бюджетов нет; при превышении —
   разбор причины, НЕ увеличение (§7 риски).
5. `MembershipProcessTests` (коллекция `EtcdMembershipCollection`; пятый
   затрагиваемый интеграционный тест):
   - конструкторы (задачи 7–8): `NewRig`
     (`MembershipProcessTests.cs:59`) — в `EtcdProvisioningOptions`
     материал `ApiTlsMaterial` (через `TestPki`: серверный серт/ключ,
     клиентский CA, внутренний клиентский серт CN `etcdnode`) — созданный
     агент получает TLS-env задачи 7; точечная правка конструктора
     `MembershipProcess` (`:73`) выполнена в задаче 8 (тест-двойк);
   - тест-двойк `IEtcdNodePasswordDelivery` (приватный класс в файле):
     фиксирует вызовы доставки (включая переданный `ILoopProgress` в
     `DeliverAndConfirmAsync`), `DeliverAndConfirmAsync` → Success и
     `TickAsync(members, ct)` (симулирует подтверждение доставки).
     Основание: реальный путь доставки
     (лидер → API managed-агента) из тест-хост-процесса недостижим
     (`EtcdNodeSpec` — без host-портов; хост не резолвит DNS docker-сети
     — прецедент probe-ретая `RigGateway`); реальный auth-путь покрыт
     другими фикстурами задачи и `PasswordEndpointTests`; назначение
     рига — логика состава (`05` §7.2); `RigGateway` рерайтерит leader
     client URL на `env.Endpoint` (задача 8 п.6), существующий
     `SeedLifecycle_RealEtcd_MovesLeaderRemovesSelf_ThenSelfStop` остаётся
     зелёным;
   - auth риг-etcd (паттерн п.1, ответ 8.1): `EtcdMembershipEnvironment`
     включает auth + учётку `root` + тестовый пароль; креды
     передаются `Gateway`/`RigGateway`/`ClaimStore`/`EtcdWorkJournal`
     рига; `ResetSeedAsync` фикстуры учитывает auth;
   - `MemberApiBehaviorTests` (та же коллекция) — НЕ затрагивается:
     member-API голого etcd (без агентов, без `MembershipProcess`, путь
     теста не меняется) — зафиксировано явно.
6. Живое подтверждение гейта лидерства (канон `08` §1; задача 6 п.9):
   `SingleLeaderTests` — агент-лидер `node3-…` — он же etcd-лидер
   term 2; все member-мутации идут на client URL лидера. В
   etcdn-сценарии при смене etcd-лидера `node2 → node1` (term 5)
   агент-лидерство перешло к `node1` («etcdnode leadership acquired:
   node1») — освобождение/перехват клейма по локальному etcd-лидерству
   работает. Фикстуры этапа 3 изменений не требуют.
7. WAF-риг `EtcdNodeApiFactory.LocalhostRewritingGateway` (`Rewrite`):
   для `PUT /api/etcd/config` txn идёт на клиентский URL лидера etcd из
   member list (`http://etcd-seed:2379`); хост-процесс WAF вне docker-сети
   не резолвит это имя, поэтому `Rewrite` рерайтит и
   `http://etcd-seed:2379` на `etcdEndpoint()` фикстуры (наряду с
   `http://localhost:2379`); остальные endpoint'ы — без изменений,
   сценарии `EtcdApiTests` не менялись. Канон — `07-api.md` §2
   «Эндпоинты», подраздел «Декларация состава», задача 6 п.10.
8. Ускорение интеграционных тестов (коммит `00d47e0`, одобрено
   пользователем; изменены ТОЛЬКО тестовые файлы, продуктовый код и
   бюджеты/дедлайны не менялись):
   - `SettingsFromEtcdTests.InvalidLiveUpdate_IsRejectedByAgent`: убран
     пустой цикл ожидания `/healthz` до конца deadline; после
     применённого изменения — одна проверка health;
   - `SnapshotAgentTests`: окно тишины `AwaitQuietPhaseAsync` 10→2 с
     (2× тик скана `ScanIntervalSec=1`); Pulse-тест: запись пульсов
     15→5 с (≥4 тиков), контрольное окно 10→4 с; бюджеты ожиданий
     (30 с и т.п.) не менялись;
   - `EtcdNodeEnvironment`: `SeedEtcdBackupClusterAsync`/
     `SeedEtcdBackupClusterBrokenEndpointsAsync` пишут только отличающееся
     значение (`PutIfChangedAsync`) — повторный сид не меняет
     `mod_revision` и не вызывает лишний «важный» слепок;
     `EnsureSnapshotBucketAsync` — один раз на окружение
     (`_snapshotBucketEnsured`);
   - `MembershipProcessTests`: `RunUntilAsync` polling 1500→300 мс;
     cleanup-пауза после remove 2000→500 мс; Orphan-ретрай remove:
     пауза 2000→500 мс; после N21 (`stage3-impl-11`, не закоммичено;
     только `MembershipProcessTests.cs`, продуктовый код/бюджеты не
     менялись) — 60 попыток × 500 мс = 30 с: эффективный бюджет сохранён,
     как до ускорения (15 × 2000 мс); комментарий теста обновлён
     («ретраи до успеха: до 60 попыток с паузой 500 мс — бюджет 30 с»);
     N21 закрыт; проверка стабильного лидера 1000→300 мс (20 попыток,
     эффективное окно ~6 с, объявленного бюджета нет — наблюдение §7
     п.19; ревьюер-7 принял, лид оставил как есть); в
     `AutoReplace_DeadNode_NewMember` убран фиксированный `Task.Delay(8 с)`
     — dead-факт фиксируется с первого тика `RunUntilAsync`, замена ждётся
     в том же цикле; порог `NodeDeadSec=6` и бюджеты не менялись.
   Метрики TRX до/после (`timings/timings.trx` → `timings-speed/speed.trx`):
   общее время серии 6,77→4,77 мин (−2,0 мин, −30%);
   сумма тестов 385,2→255,7 с; `SnapshotAgentTests` 134,1→43,4 с
   (Pulse 48,5→12,2; LeaderDown 41,2→22,9; ImportantChange 22,2→4,1;
   Leader_Elected 22,2→4,2); `MembershipProcessTests` 143,9→116,2 с
   (AutoReplace 44,2→27,7; ScaleUp 21,8→17,4; ScaleDown 27,9→25,3;
   Resume 11,3→9,0; Orphan 18,8→16,8; SeedLifecycle 11,4→11,6;
   AddAsync-откат 8,5→8,3); `SettingsFromEtcdTests` 28,9→15,8 с
   (InvalidLiveUpdate 19,7→7,8; MinimalEnv 4,6→4,6; CertKey 4,5→3,4).
   Per-test значения сверены с TRX (N22 закрыт): `SeedLifecycle`
   11.3615049→11.5617382; `AddAsync-откат` 8.4826650→8.3492786;
   `MinimalEnv` 4.5704464→4.6416595; `CertKey` 4.5377316→3.4187142.
   Остаток ~4,7 мин (4,77 мин в прогоне `00d47e0`; финальный прогон после
   N21 — 4,7347 мин) — реальный подъём ~13 docker-контейнеров в
   `MembershipProcessTests` (116 с), TTL лидера 15 с в `LeaderDown`,
   реальные сервисные сценарии; дальнейшее сокращение — только изменение
   продуктовых TTL/бюджетов или перестройка сценариев (отдельное
   согласование; не делалось). Побочное наблюдение (не про время, не
   дефект этапа 3, не чинилось): в `EtcdNodeEnvironment` логи узлов шумят
   `membership tick failed ... (Cannot assign requested address
   (localhost:80)) (server API TLS key is missing)` раз в тик;
   `docker logs --tail 20000` обрезает начало логов node2/node3 (1,8 МБ) —
   кандидат на будущее (§7).

**Проверка:** `grep -rn "пароль\|password"
src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs` —
только константа тестового пароля и вызовы (значение не логируется);
интеграционные серии — зелёные (§6.8); скипов нет. Итоговые счётчики
юнит-серий (финальный прогон после N21, `stage3-impl-11`, логи
`/tmp/datacluster-stage3-impl11-checks/unit-*.log`): `Shared.Etcd`
126, `EtcdNode` 425 (+5 `PutEtcdConfigHandlerTests`), `Shared.Core` 70,
`Shared.Docker` 82, `Shared.Metrics` 28, `AdminPanel` 96,
`StartupPanel` 110 — все 0 failed / 0 skipped, EXIT=0; Release-сборка —
0 предупреждений / 0 ошибок, 8,91 с, EXIT=0
(`gate-build-release.log`); `DataCluster.E2ePrepare` — три образа, 40 с,
EXIT=0 (`gate-e2eprepare.log`); интеграция EtcdNode `--no-build` —
62 passed / 0 failed / 0 skipped, 4,7347 мин (≈284 с), EXIT=0
(`gate-integration-etcdnode.log`, TRX
`/tmp/datacluster-stage3-impl11-checks/timings/gate.trx`,
`integration.done` 22:34:56; `Orphan_ContainerWithoutMember_Removed` —
Passed, 16,703 с); зачистка чистая (контейнеры/сети пусты, именованных
томов прогона нет); живое подтверждение — смена
etcd-лидера node2→node1 и переход агент-лидерства (§7 п.16). Предыдущий
прогон после ускорения (`00d47e0`, логи
`/tmp/datacluster-stage3-impl6-checks/speed-*`): Release 0/0, EXIT=0;
юнит-серии те же 126/425/70/82/28/96/110; E2ePrepare 38 с; интеграция
62/0/0, 4,77 мин (286 с), EXIT=0.

### Задача 10 — сквозная сверка и гейты

**Цель:** дифф этапа согласован; гейты EtcdNode-кода пройдены.

**Файлы:** все изменённые задачи 0–9; правки — только исправление
найденных расхождений, без новых фактов.

**Точный состав изменений:**

1. `grep -rn "ETCDNODE_ETCD_PASSWORD" src/` — пусто.
2. `grep -rn "ADMINPANEL_ETCD__ENDPOINTS" src/DataCluster.EtcdNode.App
   src/DataCluster.EtcdNode.Core src/tests/DataCluster.EtcdNode.UnitTests`
   — пусто (панельные `ADMINPANEL_ETCD__ENDPOINTS` в
   `DataCluster.AdminPanel.*`/`DataCluster.StartupPanel.*` — НЕ трогаем:
   этапы 8–11).
3. Пароль не утекает: `grep -rn "password" src/DataCluster.EtcdNode.App/Api/Operations/PasswordHandler.cs
   src/DataCluster.EtcdNode.Core/Provisioning/Processes/PasswordDeliveryProcess.cs`
   — только логика/параметры, без логирования значения (проверка
   чтением + юнит-тесты задачи 3/8).
4. Канон-код: состояния `EtcdAuthState` ↔ `enums` §6 (11 значений);
   переходы ↔ `g` §2 (включая правку задачи 0 — принята);
   коды password ↔ `10` §5; env ↔ `01` §3; декларация ↔ `00` §6.1;
   имя учётки ↔ `10` §2 (`root` — задача 0b, решение 8.4);
   гейт promote ↔ `a-membership` A2/A5 (задача 8 — `AddAsync` и
   `ResumeAsync`); `OfferPassword`/обработчик ↔ `g` §2/§5
   (`ETCD_AUTH_REJECTED` — смена пароля невозможна, другой — 409,
   повтор того же проверяется сохранённым; N4/N5); `AuthEnable` ↔ `10` §6
   (повтор — фактический ответ etcd 200, ветка `IsAuthAlreadyEnabled` —
   defensive; N10); `05` §2 — формулировка «не получил подтверждения
   доставки пароля (200) в бюджете» (N9); переключение доверия у seed при
   уже включённом auth — немедленное (N1); гейт лидерства ↔ `08` §1,
   `01-agent` §1/§2/§4, `c-snapshot-export` F (задача 6 п.9: клейм
   `/etcd/leader` только на ноде etcd-лидера, освобождение
   `ReleaseLeaderAsync`, статус/экспорт/бэкап `[Localhost]`, C4 по членам);
   `07-api` §2 «Эндпоинты», подраздел «Декларация состава» ↔ `PutEtcdConfigHandler`/
   `EtcdLeaderEndpoint` (txn `/etcd/config` на client URL лидера etcd,
   чтения — локальные endpoints, лидер не определён/недоступен, отказ txn
   или проигранная гонка — 503); `c-snapshot-export` F ↔
   `SnapshotLoop`/`EtcdLeaderGate` (при недоступном локальном etcd тик
   работу/статус не пишет, гейт освобождает клейм; TTL ≤ 15 с при
   недоступном etcd) — N13; `README` (лидер только на ноде etcd-лидера;
   статус/экспорт/бэкап localhost, C4 по членам) — N14/N15;
   `08-operability` §1 таблица (захват/удержание `/etcd/leader` —
   `ReconcileLoop`/`SnapshotLoop` через `EtcdLeaderGate`; `KeepaliveLoop`
   только продлевает удерживаемые lease) — N16; `01-agent` §2 и `README`
   (исключение: клиентские API-мутации на клиентский URL лидера etcd
   напрямую, member-мутации — на лидера, координация/чтения/статус/экспорт/
   бэкап — localhost, обслуживание compact+defrag — по членам) ↔
   `07-api` §2 «Декларация состава» — N17; `08-operability` §1 правило
   адресации клиентских API-мутаций не содержит; ссылки на `08` §1 как на
   источник этого правила убраны из `07-api.md` и комментариев
   (`EtcdLeaderEndpoint.cs`, `PutEtcdConfigHandler.cs`,
   `EtcdNodeApiFactory.cs`, `PutEtcdConfigHandlerTests.cs`) — N18;
   `grep -rn 'Декларация состава' arch/ src/ plan.md` — только ссылки на
   `§2` (без `§1`) — N19.
5. Гейты (§6) — полный прогон: сборка Release; юнит-серии
   (`Shared.Etcd`, `EtcdNode`, остальные — на предмет регрессии
   `Shared.Etcd`); `DataCluster.E2ePrepare`; интеграционные серии
   EtcdNode. Вывод — в файлы логов; таймауты ожиданий ≤ 30 с на шаг.
   Факт финального прогона после N21 (`stage3-impl-11`, 2026-12-22; логи
   `/tmp/datacluster-stage3-impl11-checks/`, TRX
   `/tmp/datacluster-stage3-impl11-checks/timings/gate.trx`):
   Release 0/0, 8,91 с, EXIT=0 (`gate-build-release.log`); юнит-серии
   126/425/70/82/28/96/110 — все 0 failed / 0 skipped, EXIT=0
   (`unit-*.log`); E2ePrepare — три образа, 40 с, EXIT=0
   (`gate-e2eprepare.log`); интеграция EtcdNode `--no-build` — 62 passed /
   0 failed / 0 skipped, 4,7347 мин (≈284 с), EXIT=0
   (`gate-integration-etcdnode.log`; `integration.done` 22:34:56).
   Предыдущий прогон после ускорения (`00d47e0`, логи
   `/tmp/datacluster-stage3-impl6-checks/speed-*`, TRX
   `/tmp/datacluster-stage3-impl6-checks/timings-speed/speed.trx`):
   Release 0/0; юнит-серии 126/425/70/82/28/96/110; E2ePrepare 38 с;
   интеграция 62/0/0, 4,77 мин (286 с), EXIT=0
   (`speed-integration.done` 22:08:40). До ускорения — 6 м 43 с
   (`gate9-*`).
6. `git status --short` — границы §1.3 п.6.
7. Точечные проверки исправлений ревью: `grep -n "etcdnode"
   src/DataCluster.Shared.Etcd/Client/EtcdCredentialStore.cs` — пусто
   (комментарий `root`, N7); `grep -rn
   "SeedBootstrapOutcome\|SeedBootstrapResult" src/` — пусто (N8);
   `grep -rn "RunPollInterval" src/DataCluster.EtcdNode.Core` — пусто (N6);
   `git diff --name-status 9c0cc5b..HEAD -- arch/` — 20 файлов (19 файлов
   канона этапа 3 + `arch/startup-panel/05-deployment.md` — отдельный
   док-коммит `aa5f7f1` вне этапа 3) — N20.

**Проверка:** все grep — указанный результат; гейты §6 — зелёные;
`git status --short` — только разрешённые пути.

## 6. Проверки (гейты)

Этап кодовый: гейт EtcdNode-кода (AGENTS.md) — три серии, сборка и тесты
ВСЕГДА двумя отдельными командами, тесты только с `--no-build`, env-
префикс при самой команде. Все длинные прогоны — в фоне, вывод полностью
в файл (`cmd > лог-файл 2>&1`), анализ из файла; таймауты ожиданий ≤ 30 с.

1. **Границы:** `git status --short` — только пути §1.3 п.6; `deploy/`,
   `docker/`, `src/DataCluster.AdminPanel.*`, `src/DataCluster.StartupPanel.*`,
   `src/tests/DataCluster.AdminPanel.*`, `src/tests/DataCluster.StartupPanel.*`
   не менялись; правки канона этапа 3 — 19 файлов (17 `arch/etcdnode/**` +
   `arch/README.md` + `arch/startup-panel/03-startup-process.md`, оба из
   коммита `4abf0f2` — правки учётки `root`; сверено с `git diff
   --name-status 9c0cc5b..HEAD -- arch/` — 20 файлов, двадцатый
   `arch/startup-panel/05-deployment.md` — отдельный док-коммит `aa5f7f1`,
   runtime 10.0 → 11.0, вне этапа 3):
   `arch/etcdnode/00-etcd-contract.md`, `arch/etcdnode/01-agent.md`,
   `arch/etcdnode/02-snapshots.md`, `arch/etcdnode/03-restore.md`,
   `arch/etcdnode/05-membership.md`, `arch/etcdnode/06-node-supervision.md`,
   `arch/etcdnode/07-api.md`, `arch/etcdnode/08-operability.md`,
   `arch/etcdnode/09-api-sections.md`, `arch/etcdnode/10-etcd-auth.md`,
   `arch/etcdnode/README.md`, `arch/etcdnode/processes/a-membership.md`,
   `arch/etcdnode/processes/b-node-supervisor.md`,
   `arch/etcdnode/processes/c-snapshot-export.md`,
   `arch/etcdnode/processes/d-seed-lifecycle.md`,
   `arch/etcdnode/processes/enums.md`,
   `arch/etcdnode/processes/g-etcd-auth.md`, `arch/README.md`,
   `arch/startup-panel/03-startup-process.md`; фактические файлы правки —
   пути §1.3 п.6.
2. **Секрет:** `grep -rn "ETCDNODE_ETCD_PASSWORD" src/` — пусто;
   пароль не пишется в логи/ответы/etcd/env (проверка чтением задач
   3/8 + юнит-тесты); `grep -rn "etcdPassword" src/DataCluster.EtcdNode.*`
   — пусто (имя — панельное, не агентное).
3. **Маршруты:** `POST /api/etcd/password` зарегистрирован
   (`grep -n "api/etcd/password" .../ApiModule.cs`); старые маршруты
   (`PUT /api/etcd/config`, `GET /api/config`, `POST /api/restart`) НЕ
   удалены и не переименованы (это этап 4).
4. **Декларация:** `ADMINPANEL_API__ENDPOINTS` в `Options.cs` (4 ключа
   при N=3: managed k=1..N + seed); старого имени в коде EtcdNode нет.
5. **Сборка:** `dotnet build src/DataCluster.slnx -c Release` — 0
   ошибок (TreatWarningsAsErrors).
6. **Юнит:** `dotnet test` по юнит-сериям (`Shared.Etcd`, `EtcdNode`,
   `Shared.Core`, `Shared.Docker`, `Shared.Metrics`, панели — регрессия)
   с `--no-build` — все Passed, скипов нет.
7. **E2ePrepare:** `dotnet run --project src/tests/DataCluster.E2ePrepare
   -c Release` — образы etcdnode/startup-panel/adminpanel собраны
   (для гейта достаточно etcdnode; остальные образы — в полном объёме E2ePrepare, три образа по AGENTS.md);
   вывод с `[PHASE]` — в файл.
8. **Интеграция:** серии `DataCluster.EtcdNode.IntegrationTests`
   (после E2ePrepare, `--no-build`) — Passed, скипов нет; зачистка
   контейнеров/сетей после серии (AGENTS.md); телеметрия — артефакты
   `/tmp/datacluster-*`.
9. **Бюджеты:** новых численных бюджетов нет; бутстрап-ожидание
   фикстуры — в существующем лимите ≤ 100 с (AGENTS.md); `NodeBootSec`,
   `ScanIntervalSec` — значения канона не менялись
   (`grep -rn "NodeBootSec = " src/DataCluster.EtcdNode.App/Options.cs`
   — 100). Ускорение `00d47e0` сократило только тестовые окна/паузы/
   polling (задача 9 п.8), бюджеты ожиданий и дедлайны не менялись;
   Orphan-ретрай после N21 (`stage3-impl-11`) — 60 попыток × 500 мс =
   30 с: прежний эффективный бюджет (15 × 2000 мс) сохранён.
10. **Канон-код:** значения/переходы `EtcdAuthState` ↔ `enums` §6 и
    `g` §2 (сверка чтением, задача 10 п.4).
11. **Ревью:** план принят до правок; после правок — ревью diff; любая
    правка после апрува аннулирует его.

**Факт финального прогона после N21 (`stage3-impl-11`, 2026-12-22; логи
`/tmp/datacluster-stage3-impl11-checks/`, TRX
`/tmp/datacluster-stage3-impl11-checks/timings/gate.trx`):**
Release-сборка — 0 предупреждений / 0 ошибок, 8,91 с, EXIT=0
(`gate-build-release.log`); юнит-серии — `Shared.Etcd` 126, `EtcdNode` 425
(+5 `PutEtcdConfigHandlerTests`), `Shared.Core` 70, `Shared.Docker` 82,
`Shared.Metrics` 28, `AdminPanel` 96, `StartupPanel` 110 (все 0 failed /
0 skipped, EXIT=0, `unit-*.log`); `DataCluster.E2ePrepare` — три образа,
40 с, EXIT=0 (`gate-e2eprepare.log`); интеграция EtcdNode `--no-build` —
62 passed / 0 failed / 0 skipped, 4,7347 мин (≈284 с), EXIT=0
(`gate-integration-etcdnode.log`, `integration.done` 22:34:56;
`Orphan_ContainerWithoutMember_Removed` — Passed, 16,703 с); зачистка
чистая; живое подтверждение — смена etcd-лидера node2→node1 (term 5) и
переход агент-лидерства к node1 (§7 п.16). Предыдущий прогон после
ускорения (`00d47e0`, логи `/tmp/datacluster-stage3-impl6-checks/speed-*`,
TRX `/tmp/datacluster-stage3-impl6-checks/timings-speed/speed.trx`):
Release 0/0; юнит-серии 126/425/70/82/28/96/110; E2ePrepare 38 с;
интеграция 62/0/0, 4,77 мин (286 с), EXIT=0
(`speed-integration.done` 22:08:40). До ускорения — 6 м 43 с
(`gate9-integration-etcdnode.saved.log`; старт 21:31:49 → итог 21:38:37).

## 7. Риски и непроверенное

1. **Механика auth по HTTP — ПРОВЕРЕНО (зонды реализатора, логи
   `/tmp/datacluster-stage3-checks/`):** токен — заголовок
   `Authorization: <token>` БЕЗ Bearer (Bearer → 401; поле «token» в
   теле etcd не распознаёт — «user name is empty»); grant —
   `/v3/auth/user/grant` («grant-role» → 404); `IsAuthError` —
   фактические тексты etcd v3.5.21 (`etcdserver: user name is empty`,
   `authentication is not enabled`, `user name already exists`,
   `authentication failed, invalid user ID or password`,
   `invalid auth token`). Код задачи 1 реализован; текст плана приведён
   в соответствие факту (задача 1 пп.2–4). `AuthEnable`-гейт на
   существующего пользователя `root` и неудаляемость root-учётки после
   включения auth — факт канона (`10` §6 — задача 0b, решение 8.4);
   юнит-тесты задачи 2.
2. **Гонка «узел стартовал до включения auth»** — ответ 8.2 принят
   (повторная проба, задача 0): путь фикстуры детерминирован (задача 9
   п.2); непроверено: фактическое поведение повторной пробы на живом
   фикстуре — интеграционные серии задачи 9.
3. **Переключение доверия API (временный CA → CA контура):** самая тонкая
   часть этапа; ошибка оставляет бутстрап-исключение открытым или
   закрывает его преждевременно. Митигация — явный `SwapToContourCa`
   после `BOOTSTRAP_WRITE`, а при обнаружении уже включённого auth у
   seed — немедленно при обнаружении (`AUTH_PROBE`/re-probe →
   `ETCD_AUTH_ENABLED`), не дожидаясь `BOOTSTRAP_WRITE` (N1; `3.3`,
   `3.4`, задачи 2/3/6); после переключения временный CA не принимается.
   Проверка — юнит-тесты задачи 3 + интеграционный путь seed (этап 13,
   полный бутстрап с панелью — вне этапа 3).
4. **Seed без `ETCDNODE_BOOTSTRAP_CA_PEM`:** фазы бутстрапа нет, пароль
   принимается только с CN `etcdnode` (CA контура); seed без пароля не
   стартует циклы — осознанное поведение (операторская ошибка), в логах
   видно состояние. Не проверено интеграционно (панельная сторона —
   этапы 8–9).
5. **Гонка доставки пароля и promote:** пароль досылается до promote;
   подтверждение доставки — HTTP 200 (п.12), не instances-ключ; окно
   «член добавлен, пароль не принят» закрыто бюджетом `NodeBootSec` и
   откатом члена (`3.6`); ожидание доставки в гейте promote и фаза
   `TickAsync` отмечают прогресс reconcile (`ILoopProgress`/
   `progress.Mark()` на каждой итерации ожидания; N2) — иначе watchdog
   (2×15=30 с) сносит лидера раньше исчерпания бюджета `NodeBootSec`
   (100 с). Поведение при медленном promote (catch-up) — интеграционная
   проверка этапа 13.
6. **TLS-материал лидера из env, а не из etcd:** для managed-лидера
   (сменившего лидерство) материал приходит из его env (тождествен ключам
   etcd); чтение ключей etcd после auth — best-effort (обновление не
   блокирует). Сценарий «ключ перевыпущен, env устарел» — вне этапа 3
   (перевыпуск — `f-api-tls`, применение — stop+подъём, этап 7).
7. **`/healthz` во время бутстрапа:** секция `etcd-reachable` до auth
   может отдавать Degraded (etcd без кредов недоступен) — поведение
   существующее (HealthCheckResults: Degraded → 503 на грани); канон
   `07` §2 обещает `GET /healthz` — 200; если прогон покажет 503 в фазе
   бутстрапа — разбор как расхождение канон-код (правка кода или канона
   по правилу spec-first), НЕ молчаливое ослабление.
8. **Существующие интеграционные сценарии** (SingleLeader, Snapshot и
   др.) после cred-перехода gateway фикстуры: сценарии не меняются, но
   требуют аутентифицированного etcd — известный блокер «начальный
   `LoadAsync` при auth-enabled etcd» выявлен и закрыт вариантом A (п.11);
   прочие падения вне области задачи фиксируются и разбираются отдельно
   (AGENTS.md).
9. **Multi-host/Swarm:** доставка пароля по DNS-имени сети контура —
   одинакова для Plain/Swarm; Swarm-размещение managed-узлов не менялось.
10. **Не проверено:** фактическое поведение etcd auth при online-enable
    (создание user/role до включения auth); поведение
    `auth is not enabled` при попытке authenticate; переживание
    `EtcdCredentialStore` перезапуска процесса (не переживает — по
    канону `10` §7).
11. **Начальный `LoadAsync` при auth-enabled etcd — ВЫЯВЛЕН И ЗАКРЫТ
    вариантом A:** закоммиченный код задач 0–8 (`Program.cs:39-41`)
    синхронно вызывал `EtcdNodeEnv.LoadAsync` до
    `builder.Build()`/`app.StartAsync()`; при включённом auth etcd range
    `/settings/**` без кредов получал 401 → throw → crash-loop, API не
    поднимался (managed/external). Решение заказчика — вариант A:
    для managed/external начальные опции — env-фоллбек, API на
    env-серте → проба auth → пароль от лидера → promote → проверка
    кредов → перечитывание `/settings/**` аутентифицированным gateway
    (существующий best-effort reload) → `EtcdAuthGate.Open()` → циклы.
    Канон `01` §4
    уже описывает этот порядок («для managed/external — API на
    env-серте → проба auth → пароль от лидера (`10` §3) → циклы»);
    код приведён в соответствие (задача 6). Для managed до promote
    добавлена толерантность к learner-503 (`LoadAsync` → env-фоллбек,
    `WorkerApiCertReader` → `Unreachable`, `AUTH_PROBE` переживает
    learner-503, пароль не теряется). Подтверждение — интеграционные
    серии задачи 9: прогон №2 — 61 passed / 1 failed (`SingleLeaderTests`
    — противоречие задачи 8, п.12); external-фикстуры и managed после
    promote зелёные; до зелёного прогона гейта §6.8 вариант A для managed
    до promote не проверен эмпирически.
12. **Противоречие «гейт promote ждал instances-ключ у learner» — ВЫЯВЛЕНО
    И ЗАКРЫТО по канону `g` §3:** прогон задачи 9 (интеграционная серия
    EtcdNode, 61 passed / 1 failed) — `SingleLeaderTests`: managed-узел до
    promote — learner, etcd v3.5.21 отвергает клиентские KV-RPC learner'а
    `503 rpc not supported for learner` (range/write), поэтому
    `/etcd/instances/<id>` до promote не записать; код задачи 8
    (`DeliverAndConfirmAsync`) ждал instances-ключ перед `PromoteAsync` —
    взаимоблокировка (promote ждёт ключ, ключ не появляется до promote).
    Канон `g` §3 задаёт подтверждение доставки иначе:
    `PASSWORD_SENDING → PASSWORD_CONFIRMED (200)` — HTTP 200
    `POST /api/etcd/password`; instances-ключ пишет сам агент после
    promote (voter, проходит проверку кредов). Решение лида:
    подтверждение доставки — HTTP 200 (успех сразу, без ожидания
    instances-ключа); гейт перед `PromoteAsync` в `AddAsync`/`ResumeAsync`
    сохраняется и проходит по 200; 409/ошибка/недоступность — повтор в
    бюджете `NodeBootSec`, исчерпание — ошибка/rollback (задача 8).
    Вариант A дополнен толерантностью к learner-503: начальный
    `LoadAsync` managed/external → env-фоллбек, API на env-серте;
    `WorkerApiCertReader` → `Unreachable` (env-серт); `AUTH_PROBE`
    переживает learner-503, пароль не теряется; после promote —
    auth-ошибка → `ETCD_AUTH_ENABLED` → `ETCD_AUTH_VERIFYING` →
    `ETCD_AUTHENTICATED` → reload (задача 6, §3.4). Канон уточняется
    реализатором до кода (spec-first): `g` §3, `05-membership` §2,
    `a-membership` A2/A5 (при необходимости `01-agent` §4). Эмпирическое
    подтверждение — интеграционные серии задачи 9 (`SingleLeaderTests` и
    остальные); до зелёного прогона гейта §6.8 закрытие не подтверждено
    эмпирически. Формулировка `05` §2 «не подтвердил auth» исправлена на
    «не получил подтверждения доставки пароля (200) в бюджете» (N9).
13. **Дефекты код-ревью этапа 3 (N1–N10) — выявлены и закрываются:**
    ревью реализации (2026-12-22) выявило N1–N10; план приведён в
    соответствие, исправления распределены по задачам: N1 — немедленное
    переключение доверия у seed при уже включённом auth (задачи 2, 3, 6);
    N2 — `ILoopProgress`/`Mark()` в гейте promote и фазе тика (задача 8);
    N3 — валидация managed env-фоллбека, кроме `DockerTopology` (задача
    6); N4 — после `ETCD_AUTH_REJECTED` смена пароля невозможна, другой
    — 409, повтор того же проверяется сохранённым, смена — только
    перезапуск (задачи 2, 3; канон `g` §2/§5); N5 — атомарная установка
    пароля (`Set`), два параллельных разных пароля — один 200, другой
    409 (задача 3); N6 — такт `RunAsync` из `ScanIntervalSec` (задачи 2,
    6); N7 — комментарий `EtcdCredentialStore` — `root` (задача 1); N8 —
    удаление мёртвых `SeedBootstrapOutcome`/`SeedBootstrapResult` (задачи
    5, 6); N9 — формулировка `05-membership` §2 «не получил подтверждения
    доставки пароля (200) в бюджете»; N10 — тест идемпотентности
    `AuthEnable` на фактическом ответе etcd 200, ветка
    `IsAuthAlreadyEnabled` — defensive (задача 1). Закрытие
    подтверждается повторным ревью и гейтами §6.
14. **Дефект «member-мутации (promote) при включённом auth через follower
    не проходят» — ВЫЯВЛЕН И ЗАКРЫВАЕТСЯ:** прогон задачи 9
    (интеграционная серия EtcdNode, 61 passed / 1 failed; журнал
    `/tmp/datacluster-stage3-impl5.log`) —
    `SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim`:
    лидер агента — node1 (etcd-follower), лидер etcd — node2;
    `MemberPromoteAsync` на `http://localhost:2379` (follower)
    переадресуется лидеру etcd по peer-каналу и отвергается
    `auth: user name is empty` (в логе лидера etcd — 7627 записей
    `failed to promote a member ... auth: user name is empty`), клиент
    получает `503 etcdserver: request timed out`; promote learner'а не
    проходит, состав не сходится за 90 с. В зелёном прогоне impl4 лидеры
    агента и etcd совпадали, поэтому дефект не проявлялся. Решение лида:
    мутирующие member-RPC (`MemberAddAsync`, `MemberRemoveAsync`,
    `MemberPromoteAsync`, включая откаты; remove в `SeedLifecycleProcess`)
    адресуются клиентскому URL лидера etcd (`LeaderMemberId` из
    `/v3/maintenance/status` → член member list → его `ClientUrls[0]`) с
    кредами; member list/status/чтения — по-прежнему с
    `http://localhost:2379` своего узла; лидер не определён/недоступен —
    transient-отказ тика, повтор следующим тиком, без фолбэка на
    localhost; `EtcdGateway` держит токен на каждый endpoint (словарь
    endpoint→token; stale-token-retry и snapshot — по своему endpoint).
    Канон уточнён реализатором ПЕРВЫМ (spec-first): `05-membership.md`
    §6 — единственный источник факта, `a-membership.md` A0/A5 — ссылкой
    при необходимости, `d-seed-lifecycle.md` §3 — ссылкой при изменении
    транспорта remove seed; без дублирования. Причина (N11, канон-
    формулировка): при включённом auth peer-переадресация с follower'а на
    лидера etcd по peer-каналу теряет контекст аутентификации ТОЛЬКО у
    `promote` (`auth: user name is empty`; `promote` через follower
    отвергается); `add`/`remove` идут через Raft-предложение и через
    follower работоспособны. По решению проекта все три (`add`/`remove`/
    `promote`) адресуются клиентскому URL лидера etcd единообразно, без
    fallback на localhost. Фактическая декомпозиция: общий резолвер
    `EtcdLeaderEndpoint` (`FromMembers`/`ResolveAsync`: status/member list
    локально → `LeaderMemberId` → член member list → непустой
    `ClientUrls[0]`), на него переведены `MembershipProcess`
    (`LeaderEndpointAsync`/`MemberMutationAsync`) и `SeedLifecycleProcess`
    (`RemovingSelf` → `EtcdLeaderEndpoint.FromMembers`);
    `ILoopProgress? progress` — через конструктор
    `MembershipProcess` (дефолт `null`), оба вызова
    `DeliverAndConfirmAsync(..., progress, ct)`;
    `PasswordDeliveryProcess.TickAsync(members, ct)` отмечает итерации по
    членам (`ILoopProgress` из конструктора);
    `SeedLifecycleProcess.RemovingSelf` — `MemberRemoveAsync`
    на URL лидера (`EtcdLeaderEndpoint.FromMembers`). Задача 8 п.6 (транспорт
    member-мутаций, `SeedLifecycleProcess`), задача 1 п.2/п.5
    (per-endpoint токены). Эмпирическое подтверждение — интеграционные
    серии задачи 9 (`SingleLeaderTests` при расхождении лидеров агента и
    etcd, а также остальные серии): прогон гейта §6.8 — интеграция 62/0/0,
    `SingleLeaderTests` при расхождении лидеров зелёный (логи
    `/tmp/datacluster-stage3-impl6-checks/`).
    Замечания повторного код-ревью **N11/N12 — закрываются:** N11 —
    канон-формулировка `05-membership.md` §6 (только `promote`; `add`/
    `remove` через Raft; все три на лидера единообразно, без fallback на
    localhost); N12 — комментарии `ApiTrustSlot` и `TlsEndpoints` дополнены
    вторым триггером переключения доверия: после бутстрапа
    (`BOOTSTRAP_WRITE`, `OnTrustSwitch` → `SwapToContourCa`) либо при
    `AUTH_PROBE`/re-probe → `ETCD_AUTH_ENABLED` у seed (немедленный
    `SwapToContourCa`, g §2; N1). Правки канона и комментариев — без
    изменения поведения; закрытие подтверждается повторным ревью.
15. **Maintenance Status в etcd v3.5.21 не требует аутентификации —
    подтверждено (решение лида):** `POST /v3/maintenance/status`
    (`authMaintenanceServer.Status`) пропускает запрос без проверки auth;
    `EtcdGateway.StatusAsync` всегда идёт без токена и без вызова
    `/v3/auth/authenticate`, даже при заданных кредах. `authenticate` для
    learner'а отвергается `503 rpc not supported for learner`, поэтому
    gateway не должен аутентифицировать status (обход learner-503 в
    `AuthenticateAsync` убран; `EtcdHttpException.IsLearnerUnsupported`
    остаётся для толерантности `EtcdNodeEnv.LoadAsync` — learner-503
    стартового range своего узла). Это все status-пробы:
    `EtcdNodeProvisioner.EnsureNodeAsync` (health-ожидание learner'а по
    `http://etcd-node-<k>:2379`), `NodeSupervisor.ObserveAsync`,
    `MembershipProcess.StatusFailoverAsync`, `ReconcileLoop`,
    `SnapshotLoop`/`Maintenance` — без токена и работают для learner'а;
    `EnsureNodeAsync` и его health-ожидание не меняются. Канон уточнён:
    `10` §2 (maintenance Status без аутентификации; остальные вызовы — с
    кредами/токеном; снимок — с токеном к localhost своего узла), `06` §1
    (health-проба без аутентификации, member list — с кредами `root`); факт
    — единственный источник `10` §2. Снимок `/v3/maintenance/snapshot`
    требует auth — с токеном, только к localhost своего узла (`SnapshotLoop`
    C3 передаёт `[Localhost]`; `MaintainAsync` — compact/defrag с
    аутентификацией по endpoints, status — без аутентификации).
    Эмпирическое подтверждение — интеграционные серии задачи 9 и
    health-проба learner'а (`EnsureNodeAsync`, `NodeSupervisor.ObserveAsync`).
16. **Решение «etcdNode-лидер только на ноде etcd-лидера; статус и бэкап —
    только к локальной ноде» — реализовано и подтверждено (решение
    пользователя, 2026-12-22):** причина — статус и бэкап идут только к
    локальной ноде; клиент не знает, кто лидер etcd, и обращается к любому
    etcdNode; etcdNode-лидер обязан быть на ноде etcd-лидера. Как закрыто:
    `EtcdLeaderGate` (`Core/Etcd/EtcdLeaderGate.cs`) — перед захватом и при
    удержании сверяет `LeaderMemberId` локального
    `/v3/maintenance/status` (localhost, без аутентификации, `10` §2) с ID
    своего члена member list (член по имени узла, `InstanceId`); не
    подтверждено/ошибка — клейм не берётся, удерживаемый освобождается
    `ClaimStore.ReleaseLeaderAsync` (del `/etcd/leader` + revoke lease +
    отмена leader-гварда), лидерские тики `ReconcileLoop`/`SnapshotLoop`
    идут через `EtcdLeaderGate.ReconcileLeadershipAsync`; `SnapshotLoop` —
    статус/экспорт/бэкап только `[Localhost]`, C4 (compact+defrag) — по
    client-граням членов из member list (`TickEndpointsAsync`); обычные
    KV-операции внутренних циклов/lease/клеймов/`instances`/`api` — через
    локальный etcd `localhost:2379` (канон `01-agent` §2), C4 — по членам
    (канон `02-snapshots` §5); клиентские API-мутации — на лидера etcd
    напрямую (риск 17). Немедленное освобождение клейма при
    недоступности/неподтверждении локального etcd (не ждать TTL) — принято,
    соответствует `08-operability` §1; отказ самого `snapshot save` клейм
    не освобождает (локальный etcd доступен, лидерство etcd не потеряно) —
    warning тика. Канон: `08-operability` §1 (таблица циклов: захват/
    удержание `/etcd/leader` — `ReconcileLoop`/`SnapshotLoop` через
    `EtcdLeaderGate`, `KeepaliveLoop` только продлевает удерживаемые
    lease), `01-agent` §1/§2/§4, `c-snapshot-export` F (N13: при
    недоступном локальном etcd тик работу/статус не пишет; гейт
    освобождает клейм — снимает локальный lease/гвард, пытается
    del/revoke через локальный etcd; при недоступном etcd — TTL ≤ 15 с),
    `README` (N14: лидер только на ноде etcd-лидера; N15:
    статус/экспорт/бэкап localhost, обслуживание по членам).
    **Замечания четвёртого прохода N13–N16 закрыты** правками
    документации/комментариев (`stage3-impl-9`, журнал
    `/tmp/datacluster-stage3-impl9.log`): `c-snapshot-export.md` F и
    комментарии `SnapshotLoop`, `README.md:33-34,104-110`, таблица
    `08-operability.md` §1; поведение не менялось, гейты §6 остаются в силе.
    Эмпирическое подтверждение: юнит-тесты `EtcdLeaderGateTests` (+7) и
    `ClaimStore_ReleaseLeader_DeletesKeyRevokesLeaseAndCancelsGuard` (+1);
    гейты §6 после N21 (`stage3-impl-11`: Release 0/0, 8,91 с; юнит-серии
    126/425/70/82/28/96/110; E2ePrepare 40 с; интеграция 62/0/0,
    4,7347 мин (≈284 с), EXIT=0; логи
    `/tmp/datacluster-stage3-impl11-checks/`, TRX
    `/tmp/datacluster-stage3-impl11-checks/timings/gate.trx`; предыдущий
    прогон `00d47e0` — E2ePrepare 38 с, интеграция 4,77 мин, логи
    `/tmp/datacluster-stage3-impl6-checks/speed-*`);
    живое подтверждение — в
    etcdn-сценарии при смене etcd-лидера node2→node1 (term 5)
    агент-лидерство перешло к node1; в `SingleLeaderTests` агент-лидер
    node3 — он же etcd-лидер term 2 (телеметрия
    `/tmp/datacluster-etcdl-it-eeb15f8b`, `/tmp/datacluster-etcdn-it-40a4f4f1`).
    Расхождение лидеров агента и etcd (риск 14) после гейта не возникает:
    клейм берёт только нода etcd-лидера.
17. **Решение «клиентские API-мутации — на клиентский URL лидера etcd
    напрямую» — реализовано и подтверждено (решение пользователя,
    2026-12-22, 21:3x):** причина — мутации нельзя выполнять не на лидере
    etcd; клиент не знает, кто лидер, и обращается к любому etcdNode,
    поэтому клиентские API-мутации (например `PUT /api/etcd/config`, также
    `/api/admin-panel/config`) любой etcdNode адресует клиентскому URL
    лидера etcd напрямую; обычные KV-операции внутренних циклов/lease/
    клеймов/`/etcd/instances`/`/etcd/api` остаются через локальный etcd
    (`01-agent` §2). Как закрыто: `EtcdLeaderEndpoint`
    (`Core/Etcd/EtcdLeaderEndpoint.cs`) — общий резолвер лидера etcd для
    мутаций (`FromMembers`/`ResolveAsync`: status/member list локально →
    `LeaderMemberId` → член member list → непустой `ClientUrls[0]`;
    неопределённость/ошибка — transient Failed без fallback на localhost),
    на него переведены `MembershipProcess` и `SeedLifecycleProcess`;
    `PutEtcdConfigHandler` — txn записи `/etcd/config` (создание по
    `version==0` или RMW по `mod_revision`, `created_unix` сохраняется)
    только на client URL лидера etcd напрямую, чтения — локальные
    endpoints; лидер не определён/недоступен, отказ txn или проигранная
    гонка — 503 (без fallback на localhost); канон `07-api.md` §2
    «Эндпоинты», подраздел «Декларация состава» (единственный источник
    правила; `01-agent.md` §2 и `README.md` — исключение, N17; ссылки на
    `08` §1 как на источник правила API-мутаций убраны из `07-api.md` и
    комментариев, N18); WAF-риг
    `EtcdNodeApiFactory.LocalhostRewritingGateway` рерайтит client URL
    лидера (`http://etcd-seed:2379`) на endpoint фикстуры. Тесты
    `PutEtcdConfigHandlerTests` (+5): txn на `ClientUrls[0]` лидера
    (etcd-seed/etcd2, не localhost), чтения только localhost, нет лидера/
    пустой client URL → Failed без txn, отказ txn на лидере → одна попытка
    на URL лидера без localhost. Эмпирическое подтверждение — гейты §6
    (журнал `/tmp/datacluster-stage3-impl11.log`, финальный прогон после
    закрытия N21, телеметрия/логи
    `/tmp/datacluster-stage3-impl11-checks/`, TRX
    `/tmp/datacluster-stage3-impl11-checks/timings/gate.trx`):
    Release 0/0, 8,91 с, EXIT=0 (`gate-build-release.log`);
    юнит-серии Shared.Etcd 126, EtcdNode 425, Shared.Core 70,
    Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110 —
    все 0 failed/0 skipped, EXIT=0; E2ePrepare — три образа, 40 с, EXIT=0;
    интеграция EtcdNode `--no-build` — 62 passed / 0 failed / 0 skipped,
    4,7347 мин (≈284 с), EXIT=0 (`gate-integration-etcdnode.log`;
    `integration.done` 22:34:56); зачистка чистая (контейнеры/сети пусты,
    именованных томов прогона нет). Телеметрия финального прогона:
    `/tmp/datacluster-etcdl-it-05ee0f9a`,
    `/tmp/datacluster-etcdn-it-5c3e1a23`,
    `/tmp/datacluster-etcds-it-b3f416bd`,
    `/tmp/datacluster-etcdn-services-7f30e8a1`. Предыдущий прогон после
    ускорения `00d47e0` (журнал `/tmp/datacluster-stage3-impl6.log`, логи
    `/tmp/datacluster-stage3-impl6-checks/speed-*`, TRX
    `/tmp/datacluster-stage3-impl6-checks/timings-speed/speed.trx`):
    Release 0/0; юнит-серии 126/425/70/82/28/96/110; E2ePrepare 38 с;
    интеграция 62/0/0, 4,77 мин (286 с), EXIT=0. В прогоне gate9
    до ускорения телеметрия — `/tmp/datacluster-etcdl-it-da06cbdb`,
    `/tmp/datacluster-etcdn-it-2d349b4a`,
    `/tmp/datacluster-etcds-it-a7ebcbc6`,
    `/tmp/datacluster-etcdn-services-3e9cdb68` (каталог
    `/tmp/datacluster-etcdm-it-e80e33a9` из журнала на диске не найден —
    историческое наблюдение, не регрессия).
    **Замечания пятого прохода N17–N20 закрыты** правками
    канона/комментариев/плана (`stage3-impl-10`), поведение не менялось:
    N17 — `01-agent.md` §2 и `README.md` (строки ~34–36, ~104–105) —
    исключение API-мутаций на лидера etcd; N18 — ссылки на `08` §1 как на
    источник правила убраны из `07-api.md` и комментариев
    (`EtcdLeaderEndpoint.cs`, `PutEtcdConfigHandler.cs`,
    `EtcdNodeApiFactory.cs`, `PutEtcdConfigHandlerTests.cs`); N19 — ссылки
    на `07-api.md` §2 «Эндпоинты», подраздел «Декларация состава»;
    N20 — перечень канона этапа 3 приведён к факту (§1.3 п.6, §6 п.1:
    19 файлов этапа + `arch/startup-panel/05-deployment.md` — отдельный
    док-коммит `aa5f7f1`, вне этапа 3).
18. **Наблюдение по логам интеграционных фикстур (не про время, не
    дефект этапа 3, не блокирует; не чинилось):** в `EtcdNodeEnvironment`
    логи узлов шумят `membership tick failed ... (Cannot assign requested
    address (localhost:80)) (server API TLS key is missing)` раз в тик;
    `docker logs --tail 20000` обрезает начало логов node2/node3
    (1,8 МБ). На длительность серии не влияет, но забивает телеметрию;
    кандидат на будущее — отдельная задача вне этапа 3.
19. **Наблюдение `stage3-impl-11` — окно проверки стабильного лидера в
    `AutoReplace_DeadNode_NewMember` (не дефект, принято; код и
    план-требования не менялись):** цикл ожидания стабильного лидера
    `for (var i = 0; i < 20; i++)` с паузой 300 мс
    (`MembershipProcessTests.cs:448-458`; до ускорения `00d47e0` пауза
    была 1000 мс) даёт эффективное окно ~6 с вместо ~20 с (плюс RPC);
    объявленного бюджета/комментария-обещания у цикла нет — это проба
    «две подряд одинаковые пробы лидера» на здоровом кластере после
    `ScaleUp`. Ревьюер-7 рассмотрел и принял (смысл проверки сохранён, в
    замечания не вынес); `stage3-impl-11` вынес на решение лида — лид
    оставил как есть.

## 8. Вопросы

Неоднозначности спеки/канона и решения за пределами спеки.
СТАТУС: все три вопроса закрыты (2026-12-21) — вопрос 8.1: решение
заказчика; вопросы 8.2, 8.3: решение лида. Задачи §5 и гейты §6
приведены в соответствие с ответами; условности в задачах сняты.

1. **Минимальная правка интеграционных фикстур на этапе 3.** Гейт
   EtcdNode-кода (AGENTS.md) требует интеграционные серии на каждый этап,
   меняющий `src/DataCluster.EtcdNode.*`; спека §6.1 относит «обновление
   фикстур» к этапу 12 (харнесс в роли seed). После этапа 3 агенты
   требуют аутентифицированный etcd — нынешние фикстуры (etcd без auth)
   сделают серии красными до этапа 12. Прочтение плана: этап 3 включает
   МИНИМАЛЬНУЮ правку фикстур EtcdNode-интеграций (харнесс сам включает
   auth etcd, создаёт учётку — имя — решение 8.4: `root` — и раздаёт
   тестовый пароль агентам
   — строка «тестовый харнесс» таблицы `10` §3); полный «харнесс в роли
   seed» (запись всех ключей конфигурации, минующих seed) остаётся
   этапу 12. Альтернатива — отложить интеграционные серии этапа 3 до
   этапа 12 (гейт EtcdNode-кода неполон).
   **Ответ (2026-12-21): решение заказчика (дословно): «по логике харнес
   должен делаться сразу как только включается auth на etcd, иначе как
   проверить что все остальное работает». Смысл: прочтение плана
   подтверждено (вариант 1) — харнесс с auth строится на этапе 3, как
   только auth появляется на etcd: харнесс сам включает auth etcd, заводит
   учётку `root` (имя учётки — решение 8.4) и раздаёт агентам тестовый
   пароль (строка «тестовый
   харнесс» таблицы `10` §3). Гейт EtcdNode-кода на этапе 3 ПОЛНЫЙ —
   интеграционные серии исполняются на этапе 3. Полная «роль seed» (запись
   всех ключей конфигурации в обход панели и seed) — остаётся этапу 12 по
   спеке. Момент появления харнесса в каноне согласован ДО кода — задача 0
   (спека НЕ правится).**
2. **Пробел канона `g` §2: non-seed в `ETCD_AUTH_DISABLED`.** Автомат
   `g`: non-seed с auth выключен — «лог, остаётся» (без повторной пробы).
   Узел, стартовавший ДО включения auth (тестовый путь: фикстура поднимает
   три узла одновременно, auth включает харнесс после старта etcd),
   застревает в `ETCD_AUTH_DISABLED` и не аутентифицируется никогда.
   Прочтение плана: правка канона ПЕРВОЙ (задача 0): в переходах
   `ETCD_AUTH_DISABLED` добавить для non-seed повторную пробу на каждом
   такте — etcd ответил auth-ошибкой → `ETCD_AUTH_ENABLED` (далее штатно:
   пароль → `ETCD_AUTH_VERIFYING`); лог «auth выключен вне свежего seed»
   — один раз на смену состояния. Production-сценарии это не ухудшает
   (порядок «auth включён до создания узлов» сохраняется), тестовый путь
   становится детерминированным. Альтернатива — не править канон и в
   фикстуре ждать перехода без повторной пробы (нечем ждать — состояние
   невидимо снаружи).
   **Ответ (2026-12-21): решение лида — дефект канона подтверждён
   (условие входа `ETCD_AUTH_DISABLED` «только свежий seed» против таблицы
   переходов: non-seed входит и застревает). Правка ПРИНЯТА по прочтению
   плана: задача 0 (канон ПЕРВЫЙ, до кода) — в переходах
   `ETCD_AUTH_DISABLED` добавить для non-seed повторную пробу на каждом
   такте (etcd ответил auth-ошибкой → `ETCD_AUTH_ENABLED` → далее штатно:
   пароль → `ETCD_AUTH_VERIFYING`); лог «auth выключен вне свежего seed» —
   один раз на смену состояния; при правке — обеспечить согласованность
   формулировок состояния и переходов (канон внутренне непротиворечив
   после правки — задача 0 п.5). Production не затрагивается. Задача 0 обязательна,
   первой.**
3. **Объём `g` §3 (доставка пароля при перезапусках/repair) в этапе 3.**
   Спека §7 п.3 дословно: «раздача пароля узлам» (бутстрап) и «приём
   пароля»; повторная доставка лидером при перезапусках/repair (спека
   §3.4, канон `g` §3, `10` §3) в формулировке этапа 3 прямо не названа,
   но других этапов для неё нет (4 — секции/операции, 5 — discovery, 6 —
   операции панели, 7 — политика контейнеров/сертификат панели).
   Прочтение плана: этап 3 включает `g` ЦЕЛИКОМ — и бутстрап-раздачу
   (создание узлов), и поштиковую доставку лидером (перезапуски/repair),
   поскольку это один автомат и половина реализации оставляет агента без
   пароля после перезапуска. Если лид считает иначе — фаза `password`
   тика (задача 8 п.3) выносится в этап 7, создание узлов (задача 8
   п.2) остаётся.
   **Ответ (2026-12-21): решение лида — спека отвечает: этап 3 включает
   `g` ЦЕЛИКОМ: и бутстрап-раздачу (создание узлов, задача 8 п.2), и
   поштиковую доставку лидером при перезапусках/repair (задача 8 п.3,
   фаза `password` тика `ReconcileLoop`). Обоснование: спека §3.4 и `10`
   §3 («повтор — каждый тик `ReconcileLoop`») относят повторную доставку к
   поведению аутентификации; в графе этапов нет другого владельца (4 —
   ядро шлюза, 5 — discovery, 6 — операции панели, 7 — политика
   контейнеров/сертификат); раскол одного автомата оставил бы агента без
   пароля после перезапуска без этапа для починки.**

4. **Учётная запись etcd — `root` (решение заказчика 2026-12-21).**
   Исходное прочтение плана (канон этапа 1): единственная учётная запись
   `etcdnode`, роль `root`. Решение заказчика (дословно): «значит нужно
   заменить etcdnode на root» + «пароль у нас все равно нигде не
   "светится"». Смысл: единственная учётная запись etcd — ТЕПЕРЬ `root`
   (вместо `etcdnode`); пароль для неё — тот же операторский пароль
   (задаётся в стартовой панели, живёт только в памяти, в env/на диске/в
   логах не фигурирует — модель пароля не меняется). Факты etcd v3.5.21
   (зонды реализатора, логи `/tmp/datacluster-stage3-checks/`),
   обосновывающие решение: (1) `AuthEnable` ОТКАЗЫВАЕТ (400 «etcdserver:
   root user does not exist»), пока не существует пользователь с именем
   `root` С РОЛЬЮ `root`; (2) root-пользователь ПОСЛЕ включения auth НЕ
   удаляется (`UserDelete root` → 400 «etcdserver: invalid auth
   management»; исходник etcd release-3.5 `server/auth/store.go`: `if
   as.enabled && r.Name == rootUser → ErrInvalidAuthMgmt`) — значит
   отдельная «техническая» учётка root была бы вечной (отпадает); решение
   «учётка И ЕСТЬ root» — единственный чистый вариант (её нельзя удалить,
   поэтому она и должна быть рабочей учёткой). Спека уже приведена в
   соответствие — коммит `438b721`; канон-переименование — задача 0b
   (ПОВЕРХ канона реализованной задачи 0).
   **Ответ (2026-12-21): решение заказчика принято; канон-переименование
   — задача 0b; последовательности задач 2/5/9 — учётка `root`, учётка
   ДО auth; механика etcd зафиксирована в плане (задача 1 пп.2–4, §3.2,
   §7 п.1 — факт зондов).**
5. **Обработчик password не зависит от etcd (решение заказчика
   2026-12-21).** Дословно — черновик `../draft.md`, раздел «Решения»,
   пункт про пароль etcd: «т.к. у seed на момент вызова etcd неработающий
   и пустой (CA контура ещё недоступен)»; «Seed, приняв пароль,
   устанавливает его в etcd (включает auth, создаёт учётку) и только
   затем по алгоритму старта». Заказчик также подтвердил: временный
   сертификат нужен именно чтобы проверить mTLS-подключение БЕЗ etcd при
   задании пароля. Вывод: пароль передают в seed ДО инициализации его
   etcd → обработчик `POST /api/etcd/password` НЕ обращается к etcd и не
   может давать «503 etcd недоступен»; каноническое «503 — etcd
   недоступен» противоречило решению — лид убрал его из канона (`10`
   §5, `07-api`, коммит `4abf0f2`). Семантика пароля не меняется: тот же
   пароль → 200 идемпотентно; другой пароль при уже установленном → 409
   без изменения (пароль задаётся один раз, сменить нельзя); пустая
   строка → 400.
   **Ответ (2026-12-22): решение заказчика принято; план приведён в
   соответствие с каноном (`4abf0f2`) — задача 3 пп.1/4/6 и §3.3: 503
   убран, обработчик не обращается к etcd; тест файла-листа — реальный
   Kestrel-сокет по образцу `MtlsApiTests`.**

**Решения лида по трём открытым пунктам `stage3-impl-6` (2026-12-22):**

1. Обычные KV-операции внутренних циклов/lease/клеймов/`/etcd/instances`/
   `/etcd/api` остаются через локальный etcd `localhost:2379` (канон
   `01-agent.md` §2): обычные KV-вызовы follower'а etcd обслуживает штатно
   (внутренний raft). Особые случаи — мутирующие member-RPC
   (`05-membership.md` §6) и клиентские API-мутации. **Решение пользователя
   (2026-12-22, 21:3x; заменяет прежнее решение лида в части API-мутаций):**
   клиентские API-мутации (например `PUT /api/etcd/config`, также
   `/api/admin-panel/config`) любой etcdNode адресует клиентскому URL
   лидера etcd напрямую — мутации нельзя делать не на лидере etcd; лидер не
   определён/недоступен — 503 (без fallback на localhost), чтения —
   локальные endpoints; канон — `07-api.md` §2 «Эндпоинты», подраздел
   «Декларация состава» (единственный источник правила; `01-agent.md` §2 и
   `README.md` — исключение, N17; `08-operability.md` §1 правило не
   содержит и не дополняется, N18), реализация —
   `EtcdLeaderEndpoint`/`PutEtcdConfigHandler` (§3.2, задача 6 п.10, §7
   п.17).
2. C4 обслуживание (compact+defrag по членам) остаётся по client-граням
   членов из member list; правило «только к локальной ноде» относится к
   статусу/экспорту/бэкапу.
3. Немедленное освобождение клейма при недоступности/неподтверждении
   локального etcd (не ждать TTL) — принято, соответствует канону
   `08-operability.md` §1; отказ самого `snapshot save` клейм не
   освобождает (локальный etcd доступен, лидерство etcd не потеряно) —
   warning тика, как раньше.

## 9. Передача этапу 4

После приёмки этапа 3 (код + гейты §6):

- Этап 4 «Ядро шлюза» опирается на:
  - `EtcdNodeApiAuthMiddleware` + `ApiTrustSlot` (задача 3) — общая
    401/403-политика исполняет `EtcdNodeApiAuthMiddleware` (EtcdNode-пайплайн); `Shared.Tls.ClientCertAuthMiddleware` в пайплайне EtcdNode не используется;
    секционная CN-авторизация (`09` §2) достраивается ЗДЕСЬ: чужая
    секция — 403, неизвестный раздел — 404, CN сверяется с секцией точно;
  - `PasswordHandler`/`EtcdApiMetrics` — образец маршрута с метрикой;
  - переезд операций: `GET /api/etcd/config` (ныне `GET /api/config`),
    `PUT /api/etcd/config` (тело/коды — `07` §2 «Декларация состава»),
    `POST /api/etcd/stop` (вместо `POST /api/restart`; автомат
    останова — `h-node-stop.md`, состояния `enums` §8); удаление
    `POST /api/restart` и `GET /api/config` — здесь (404);
  - `EtcdNodeNeighborClient` (задача 7) — готовый mTLS-клиент для
    вызовов соседей (`/api/etcd/*`): этап 4 использует его для
    операций с соседними узлами, если они появятся в секции;
  - DI: `EtcdCredentialStore`, `EtcdAuthGate`, `ApiTrustSlot`,
    `PasswordDeliveryProcess`, `EtcdLeaderGate` — зарегистрированы в
    `Program.cs`.
  - `EtcdLeaderEndpoint` (задача 8 п.6, `Core/Etcd/EtcdLeaderEndpoint.cs`) —
    общий резолвер клиентского URL лидера etcd для мутаций
    (`FromMembers`/`ResolveAsync`: status/member list локально →
    `LeaderMemberId` → member list → непустой `ClientUrls[0]`;
    неопределённость/ошибка — transient Failed без fallback на localhost);
    на него переведены `MembershipProcess`/`SeedLifecycleProcess`; этап 4
    использует его для клиентских API-мутаций (`PUT /api/etcd/config`,
    `/api/admin-panel/config` и др.): мутация (txn) адресуется лидеру etcd
    напрямую, чтения — локально, лидер не определён/недоступен, отказ txn
    или проигранная гонка — 503 (`07-api.md` §2 «Эндпоинты», подраздел
    «Декларация состава»; `PutEtcdConfigHandler` — образец).
  - Гейт лидерства (задача 6 п.9): `EtcdLeaderGate.ReconcileLeadershipAsync`
    — etcdNode-лидер только на ноде etcd-лидера; `ClaimStore.ReleaseLeaderAsync`
    — немедленное освобождение `/etcd/leader` при неподтверждённом локальном
    лидерстве/недоступности локального etcd; статус/экспорт/бэкап —
    `[Localhost]`, C4 — по членам. Maintenance Status — всегда без
    аутентификации (`10` §2): status-пробы не запрашивают токен и не шлют
    `Authorization`; статус/бэкап (status/revision, статус-ключ, снятие
    слепка) — только к локальной ноде `http://localhost:2379`.
- Порядок старта этапа 3 (задача 6, вариант A): managed/external —
  начальные опции env-фоллбек, API на env-серте → проба auth → пароль
  от лидера (подтверждение доставки — HTTP 200, `PASSWORD_CONFIRMED`) →
  promote (managed) → проверка кредов → перечитывание `/settings/**`
  аутентифицированным gateway (best-effort reload, снапшот
  `EtcdNodeOptionsProvider` обновлён, `ConfigSource=etcd`) →
  `EtcdAuthGate.Open()` → циклы; seed — конфигурация только env, порядок
  бутстрапа `g` §4. Для managed до promote (learner) действует
  толерантность к `503 rpc not supported for learner`: начальный
  `LoadAsync` → env-фоллбек, `WorkerApiCertReader` → `Unreachable`
  (env-серт), `AUTH_PROBE` переживает learner-503, пароль не теряется;
  instances-ключ `/etcd/instances/<id>` появляется после promote (voter,
  проверка кредов пройдена). Этап 4 опирается на этот порядок:
  операции/секции после гейта работают с эффективным снапшотом;
  `GET /api/etcd/config`/`GET /api/admin-panel/config` отдают перечитанный
  `ConfigSource` (`etcd` | `env-fallback`).
- Ответы на вопросы §8 закрыты (2026-12-21) и зафиксированы в каноне —
  задача 0 выполнена ДО кода этапа 3 (`g` §2 + `enums` §6 — повторная
  проба `ETCD_AUTH_DISABLED`; `10` §3 — момент появления харнесса);
  этап 4 не правит `g`.
- Треки: этапы 5 (discovery) и 6 (операции панели) могут идти параллельно
  после 4 (спека §7: 5 ∥ 6 при непересечении файлов); этап 7 — вместе с
  4–6.
- Изменения канона этапа 3 (приняты, задача 0): `g-etcd-auth.md` §2 +
  `enums.md` §6 — повторная проба `ETCD_AUTH_DISABLED` у non-seed;
  `10-etcd-auth.md` §3 — момент появления харнесса (харнесс с auth —
  этап 3, полная роль seed — этап 12). Этап 4 в `arch/etcdnode/**` НЕ
  вносит правок, кроме случаев «канон-расхождение», найденного при
  реализации (тогда — spec-first: канон первым, с пометкой в отчёте).
- Уточнение канона по итогам этапа 3 (spec-first, до кода): `g` §3,
  `05-membership` §2, `a-membership` A2/A5 (при необходимости `01-agent`
  §4) — managed-узел до promote — learner (`503 rpc not supported for
  learner` на KV-RPC), подтверждение доставки пароля — HTTP 200
  (`PASSWORD_CONFIRMED`), instances-ключ появляется после promote; гейт
  promote ждёт 200, не instances-ключ. Этап 4 исходит из этого порядка
  (promote → проверка кредов → reload → гейт циклов).
- Интеграционные серии этапа 4 исполняются на фикстуре этапа 3 (харнесс с
  auth — задача 9): этап 4 не перерабатывает фикстуры ради auth; при
  новой потребности фикстуры — отдельный пункт плана этапа 4.
