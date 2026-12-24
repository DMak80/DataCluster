# Этап 10 — Подключение и discovery: план

Ветка задачи: `feat-etcd-gateway` (трек B — ветка `feat-adminpanel`, worktree
`.worktrees/feat-adminpanel`).
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
План этапа 5 (образец формата и глубины): [`../stage-5/plan.md`](../stage-5/plan.md).
План этапа 7 (образец формата и глубины): [`../stage-7/plan.md`](../stage-7/plan.md).
Этап: 10 — «Подключение и discovery» (код AdminPanel: входные точки API из
декларации, опрос discovery раз в 5 с с хранением последнего списка,
клиентский сертификат/ключ/CA из env).
Зависимость: этапы 6 и 7 [→ 6, 7] — приняты; базовый коммит этапа 10 — `64ca91d`
(HEAD ветки `feat-adminpanel` на начало этапа 10; полный хэш
`64ca91d4f87ab471070ec4d807f64cfc75c63706`).
Статус: план на ревью.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Исходное состояние и расхождения](#2-исходное-состояние-и-расхождения)
3. [Контрактные решения плана](#3-контрактные-решения-плана)
4. [Карта «спека → задачи»](#4-карта-спека--задачи)
5. [Задачи](#5-задачи)
6. [Проверки (гейты)](#6-проверки-гейты)
7. [Риски и непроверенное](#7-риски-и-непроверенное)
8. [Открытые вопросы](#8-открытые-вопросы)
9. [Границы диффа и передача этапам 11–13](#9-границы-диффа-и-передача-этапам-1113)

## 1. Цель и границы этапа

### 1.1. Цель

Реализовать формулировку спеки §7 «Этап 10»: «**Подключение и discovery.**
Входные точки API из декларации; опрос discovery (раз в 5 с) и хранение
последнего списка; клиентский сертификат из env. [→ 6, 7]», раскрытую в
спеке §4.4, §5.2, §5.3, §6.2, §7 и каноне:

- `arch/adminpanel/01-architecture.md` §1, §6–§8 (строки 9–18, 79–117);
- `arch/adminpanel/02-etcd-contract.md` §1, §4–§7 (строки 11–22, 57–114);
- `arch/etcdnode/07-api.md` §3 (строки 156–209);
- `arch/etcdnode/00-etcd-contract.md` §6.1 (строки 231–245), §7
  (строки 247–271);
- `arch/etcdnode/09-api-sections.md` §1–§3 (строки 8–52);
- `arch/startup-panel/03-startup-process.md` (env seed’а `ETCDNODE_*` —
  контракт поставки, строки 58–72).

Что именно входит в этап 10:

1. **Канон до кода (задача 0).** Уточнить недомолвки `arch/adminpanel/` до
   любых правок `src/**`:
   - `02-etcd-contract.md` §5: точный алгоритм клиента discovery — интервал
     5 с фиксирован (не настраивается), первый тик при старте; кандидаты
     одного тика — URL последнего полученного списка discovery (если он
     непуст), затем входные точки `ADMINPANEL_API__ENDPOINTS__0..N`;
     невалидные/повторяющиеся URL пропускаются; перебор последовательный
     до первого `200` с JSON-массивом; `200` с массивом (включая `[]`)
     заменяет последний список целиком; при отказе всех кандидатов
     (сеть/таймаут/не `200`/тело не JSON-массив) последний список
     сохраняется; пустой список — до первого успеха и после успешного `[]`;
   - `02-etcd-contract.md` §5: толерантный разбор элемента discovery
     (`url` — абсолютный `https` с хостом, `instance` — непустая строка;
     `since_unix` → `0`, `cert_thumbprint` → `null` при отсутствии/типе не
     том; невалидные элементы пропускаются, порядок сохраняется);
   - `02-etcd-contract.md` §5: discovery идёт через тот же HTTPS/mTLS-клиент
     панели (сервер проверяется по `ADMINPANEL_API__TLS__CLIENT_CA_PEM`,
     клиентский серт из env передаётся при наличии; discovery открыт,
     отсутствие клиентского серта опросу не мешает); последний список —
     единственный источник `WorkerEndpoints`/failover/health, `/etcd/api/*`
     панель не читает; сбой discovery не отменяет использование последнего
     списка;
   - `01-architecture.md` §6, §8: mTLS-материал из env читается один раз при
     старте контейнера (на лету env не меняется; перевыпуск — пересоздание
     контейнера лидером EtcdNode (процесс e-services); отсутствие/битый серт или
     ключ — серт не отправляется, mTLS-вызовы недоступны; отсутствие/битый
     CA — серверный серт отклоняется, HTTP-фоллбека нет; секции параметров
     `AdminPanel:Api` (`Endpoints` из `ADMINPANEL_API__ENDPOINTS__0..N`) и
     `AdminPanel:Api:Tls` (`ClientCert`, `ClientKey`, `ClientCaPem` из
     `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`).
2. **Входные точки API из env** (`ADMINPANEL_API__ENDPOINTS__0..N` →
   `AdminPanel:api:endpoints:0..N` → `ApiOptions.Endpoints`) и **mTLS-материал
   из env** (`ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` →
   `AdminPanel:api:tls:client_cert/client_key/client_ca_pem` →
   `ApiTlsOptions.ClientCert/ClientKey/ClientCaPem` с
   `[ConfigurationKeyName]`, потому что `AdminPanelEnvironmentSource`
   сохраняет `_` в имени сегмента, строки 48–53):
   - новый `ApiOptions` (секция `AdminPanel:Api`);
   - новый `ApiTlsOptions` (секция `AdminPanel:Api:Tls`);
   - `WorkerTlsMaterial` — только из env (`IOptions<ApiTlsOptions>`), разбор
     один раз при старте; `WorkerTlsHandler` — доверие серверу и клиентский
     серт только из `WorkerTlsMaterial` (без `ISnapshotStore`, без
     `updated_unix`/динамической пересборки);
   - `CertificateCheckService` — собственный клиентский серт и CA проверки
     из `WorkerTlsMaterial` (env), а не из `PanelSettingsStore`/снапшота;
   - `PanelSettingsRefresher` больше не читает
     `/workers/api_tls/clients/adminpanel`; из `PanelSettingsSnapshot`/
     `PanelSettingsParser` убираются поля `OwnClientCertPem`/`OwnClientKeyPem`/
     `OwnClientUpdatedUnix` и их разбор (источник — env).
3. **Discovery-клиент панели**: новые `DiscoveryStore`/`IDiscoveryStore`,
   `DiscoveryResponseParser`, `DiscoveryPoller` (фоновая служба,
   `PeriodicTimer` 5 с, `PollOnceAsync` публичен для тестов):
   - входные точки — `ApiOptions.Endpoints`;
   - алгоритм и разбор — по §3.2–§3.3 плана (канон задачи 0);
   - таймаут одного HTTP-запроса discovery — существующий
     `WorkerApiOptions.TimeoutSec` (10 с); новых численных бюджетов/ключей
     конфигурации не вводится;
   - HTTP-клиент — существующий named client
     `WorkerApiGateway.HttpClientName` (`"workers"`) с `WorkerTlsHandler`,
     который доверяет серверу по env `CLIENT_CA_PEM` и передаёт клиентский
     серт из env при наличии;
   - последний успешный список хранится в `IDiscoveryStore` (атомарная
     замена ссылки, читатели не блокируются).
4. **Потребители discovery**:
   - `SnapshotRefresher` не читает `/etcd/api/`; `WorkerEndpoints` и
     `WorkerHealth` в снапшоте — из `IDiscoveryStore` (обновляются и на
     неизменном KV-тике); `WorkerEndpointsParser` удаляется;
   - `WorkerApiGateway` (failover мутаций) и `WorkerHealthPoller` (/healthz)
     берут адреса из `IDiscoveryStore`, а не из `EtcdSnapshot.WorkerEndpoints`;
   - текст алерта `WorkerApiUnreachableRule` приведён к discovery (условие и
     `Id` не меняются).
5. **Тесты:**
   - юнит AdminPanel: 96 → 122 (детали и счётчики по задачам — §3.5);
   - интеграция AdminPanel: 7 → 9 (7 существующих обновляются, +2 новых
     `DiscoveryIntegrationTests` на реальном HTTPS fake-агента; `FakeEtcdNodeAgent`
     получает открытый `GET /api/discovery/nodes`).
6. **Гейты** (задача 6): Release-сборка 0/0 → юнит-серии `--no-build` →
   `DataCluster.E2ePrepare` (три образа) → интеграционные серии
   `AdminPanel.IntegrationTests` 9/0/0 и регрессионная EtcdNode 93/0/0 →
   зачистка/телеметрия; полные логи в `/tmp/datacluster-stage10-checks/`.

### 1.2. Что НЕ делается (вне этапа 10)

- **Этап 11 (данные через API):** перевод чтений `SnapshotRefresher` и
  `PanelSettingsRefresher` на `POST /api/admin-panel/keys` (префиксы
  `/etcd/config`, `/etcd/nodes/`, `/etcd/snapshots`, `/settings/services/`,
  `/settings/adminpanel/`, `/settings/docker/network`, `/workers/api_tls/`),
  кластерных метаданных на `/api/admin-panel/cluster/*`, запись конфигурации
  на `PUT /api/admin-panel/config` и эффективный конфиг на
  `GET /api/admin-panel/config`, замена путей `WorkerApiGateway`-вызовов
  `/api/etcd/config`/`/api/restart`/`/api/config` на `/api/admin-panel/*`,
  удаление `EtcdGateway`/`IEtcdGateway` из панели и ссылки на
  `DataCluster.Shared.Etcd`, удаление прямых etcd-чтений. В этапе 10
  `SnapshotRefresher` и `PanelSettingsRefresher` по-прежнему читают
  доменные ключи из etcd через `IEtcdGateway` и `AdminPanel:Etcd:Endpoints`
  (`ADMINPANEL_ETCD__ENDPOINTS__0..N`); пути мутаций/чтения конфига в
  `WorkerApiGateway`/`EtcdConfigCommands`/`WorkerCommands` не меняются.
- **Этап 11, env настроек панели:** `ADMINPANEL_AUTH__PASSWORD_HASH`,
  `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY` в этапе 10 не читаются
  (`PanelSettingsRefresher`, `PanelSettingsParser`, `PanelTlsLoader`,
  `AdminAuthenticator` по-прежнему берут `/settings/adminpanel/**` и
  `/settings/docker/network` из etcd); их перевод — этап 11.
- **Этап 12 (харнесс в роли seed):** `EtcdContainerFixture` остаётся с
  прежним сидированием etcd без аутентификации (строки 170–205); этап 10
  трогает только его потребителей-тесты.
- **Этап 13:** приёмочный прогон реальной панели с env от e-services,
  живой discovery по контуру из EtcdNode-контейнеров — не входит.
- **Не меняются:** `src/DataCluster.EtcdNode.*`, `src/DataCluster.StartupPanel.*`,
  `src/DataCluster.Shared.*`, `deploy/**`, `docker/**`, `frontend/**`,
  `Options.cs`/`appsettings.json` (новых ключей/бюджетов нет),
  `EtcdOptions.cs`, `WorkerApiOptions.cs`, `AdminPanelEnvironmentSource.cs`
  (существующего преобразования достаточно),
  `EtcdSnapshot.cs`, `SnapshotBuilder.cs`, `PanelTlsLoader.cs`,
  `AdminAuthenticator.cs`, `AdminLoginService.cs`, `AuthModule.cs`,
  `Inspection/**` (UI-DTO и `/api/*` панели не меняются),
  `EtcdContainerFixture.cs`, `HttpsIntegrationTests.cs`,
  `AuthIntegrationTests.cs`, `ApiGuardIntegrationTests.cs`,
  `HealthzIntegrationTests.cs`.
- **Не вводятся:** новые ключи etcd, новые фоновые циклы кроме discovery
  (5 с по канону), новые доменные метрики, P/Invoke, новые численные
  таймауты/бюджеты, изменение форматов `/etcd/api/*` или discovery-ответа.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Задача 0 выполнена первой: `arch/adminpanel/02-etcd-contract.md` §5 и
   `arch/adminpanel/01-architecture.md` §6, §8 обновлены до кода; остальной
   канон не меняется.
2. В коде:
   - `ApiOptions` (секция `AdminPanel:Api`) и `ApiTlsOptions`
     (секция `AdminPanel:Api:Tls`) зарегистрированы в `Program.cs` и
     связывают env `ADMINPANEL_API__ENDPOINTS__0..N`,
     `ADMINPANEL_API__TLS__CLIENT_CERT`, `...CLIENT_KEY`, `...CLIENT_CA_PEM`;
   - `DiscoveryPoller` зарегистрирован hosted-службой, тикает по `PeriodicTimer`
     5 с, перебирает кандидатов (последний список → входные точки),
     сохраняет последний список при отказе, разбирает ответ толерантно;
   - `WorkerTlsMaterial` берёт серт/ключ/CA только из `ApiTlsOptions` (env),
     `WorkerTlsHandler` не зависит от `ISnapshotStore` и не пересобирает
     материал по `updated_unix`; `CertificateCheckService` проверяет свой
     серт и CA по `WorkerTlsMaterial`;
   - `SnapshotRefresher` не читает `/etcd/api/`, `WorkerEndpoints`/`WorkerHealth`
     берутся из `IDiscoveryStore`; `WorkerEndpointsParser` удалён;
   - `WorkerApiGateway` и `WorkerHealthPoller` используют `IDiscoveryStore`;
   - `PanelSettingsRefresher` не читает `/workers/api_tls/clients/adminpanel`;
     `OwnClient*` удалены из `PanelSettingsSnapshot`/`PanelSettingsParser`.
3. Тесты: `DataCluster.AdminPanel.UnitTests` — **122 passed / 0 failed /
   0 skipped**; `DataCluster.AdminPanel.IntegrationTests` — **9 passed / 0
   failed / 0 skipped**; остальные юнит-серии без изменений счётчиков:
   Shared.Etcd 126, EtcdNode 511, Shared.Core 70, Shared.Docker 82,
   Shared.Metrics 28, StartupPanel 111; регрессия `EtcdNode.IntegrationTests`
   — 93 passed / 0 failed / 0 skipped.
4. Гейт пройден на свежем Release: Release-сборка `src/DataCluster.slnx`
   0 ошибок / 0 предупреждений (`TreatWarningsAsErrors`) → юнит-серии
   `--no-build` → `DataCluster.E2ePrepare` (три образа) → интеграционные
   серии `--no-build` — отдельными командами, env-префикс при команде,
   полные логи в файлы, зачистка и телеметрия, скипов нет.
5. Границы диффа: ровно пути §9 п.1 (2 канон + 19 production + 18 unit-тестов
   + 5 integration-тестов = 44 пути в `arch/`/`src/`), плюс
   `docs/superpowers/2026-12-20-etcd-gateway/stage-10/{plan,review,...}.md`;
   чужие области не меняются.
6. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Исходное состояние и расхождения

### 2.1. Что уже есть в коде (вход этапа 10, HEAD `64ca91d`)

**Конфигурация/env:**

- `src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs`
  (55 строк): `Prefix = "ADMINPANEL_"` строка 14; `AddAdminPanelEnvironment`
  строки 16–22; `Provider.Load` строки 33–46 перебирает env с префиксом;
  `MapKey` строки 48–53: `rest.Split("__")`, сегменты `ToLowerInvariant()`,
  возвращает `"AdminPanel:" + string.Join(':', segments)`; `_` внутри
  сегмента сохраняется (`CLIENT_CA_PEM` → `client_ca_pem`). Сейчас маппинг
  проверен тестами только для `ADMINPANEL_ETCD__ENDPOINTS__0` и
  `ADMINPANEL_WORKERS__TIMEOUTSEC`
  (`src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs:9–42`).
- `src/DataCluster.AdminPanel.Api/Program.cs` (133 строки):
  - строка 24 — комментарий о `ADMINPANEL_ETCD__ENDPOINTS__0`;
  - строка 25 — `AddAdminPanelEnvironment()`;
  - строки 27–29 — `Configure<EtcdOptions>` (`AdminPanel:Etcd`),
    `Configure<WorkerApiOptions>` (`AdminPanel:Workers`),
    `Configure<AuthOptions>` (`AdminPanel:Auth`); секций `AdminPanel:Api` и
    `AdminPanel:Api:Tls` нет;
  - строки 33–37 — `PanelSettingsStore`, `ISnapshotStore`, `EtcdNodeHealthStore`,
    `IEtcdNodeHealthStore`, `WorkerTlsMaterial` (singleton);
  - строки 39–46 — etcd gateway `AddHttpClient<EtcdGateway>(EtcdGateway.HttpClientName)`
    таймаут из `EtcdOptions.RequestTimeoutSeconds`;
  - строки 48–54 — `AddHttpClient(WorkerApiGateway.HttpClientName)` с
    `ConfigurePrimaryHttpMessageHandler(sp => new WorkerTlsHandler(
    sp.GetRequiredService<WorkerTlsMaterial>(), sp.GetRequiredService<ISnapshotStore>()))`
    (строки 50–52), `WorkerApiGateway` singleton;
  - строки 56–61 — `PanelSettingsRefresher`, `SnapshotRefresher`,
    `WorkerHealthPoller` (hosted);
  - строки 62–63 — `PanelTlsLoader`; строки 65–71 — CQRS-хендлеры и
    `CertificateCheckService` (строка 65).
- `src/DataCluster.AdminPanel.Etcd/EtcdOptions.cs:6–16` — секция
  `AdminPanel:Etcd`: `Endpoints` (строка 10), `RefreshIntervalSeconds = 3`
  (строка 13), `RequestTimeoutSeconds = 2` (строка 16) — это входные точки
  **etcd-чтений** панели до этапа 11.
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiOptions.cs:6–16` —
  секция `AdminPanel:Workers`: `TimeoutSec = 10` (строка 10),
  `HealthEnabled = true` (строка 13), `HealthIntervalSec = 15` (строка 16).
- `src/DataCluster.AdminPanel.Api/appsettings.json:2–16`: значения
  `RefreshIntervalSeconds` 3 (строка 4), `RequestTimeoutSeconds` 2
  (строка 5), `TimeoutSec` 10 (строка 8), `HealthEnabled` true (строка 9),
  `HealthIntervalSec` 15 (строка 10), `SessionHours` 8 (строка 13).
- `ApiOptions`/`ApiTlsOptions`/`Discovery*` отсутствуют; `Program.cs` не
  регистрирует discovery-службу и хранилище списка.

**mTLS-материал и настройки панели:**

- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs` (79 строк):
  конструктор `WorkerTlsMaterial(PanelSettingsStore settings)` строка 12;
  `State(Certificate, UpdatedUnix)` строка 14; `UpdatedUnix` строки 20–28;
  `ClientCertificate` строки 30–38; `Update(...)` строки 44–66 (пересборка
  по `updated_unix`); `Sync`/`UpdateFrom` строки 68–78 берут
  `snapshot?.OwnClientCertPem/OwnClientKeyPem/OwnClientUpdatedUnix` из
  `PanelSettingsStore`. Env не используется.
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs` (115 строк):
  `WorkerTlsHandler(WorkerTlsMaterial material, ISnapshotStore snapshots)`
  строка 13; `Lease`/`_gate`/`_lease`/`_key` строки 15–25; `SendAsync`
  строки 27–49; `EnsureLeaseLocked` строки 51–69 пересобирает
  `SocketsHttpHandler` по `(material.UpdatedUnix, snapshots.Current?.ServerClientCaPem)`
  (строки 53–55); `BuildHandler(clientCertificate, serverCaPem)` строки 71–95
  — при наличии CA ставит callback `TlsChain.ValidateChain`, иначе
  `(_,_,_,_) => false` (строка 92) — HTTP-фоллбека нет; `Dispose` строки
  97–114.
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsSnapshot.cs` (27
  строк): record с `OwnClientCertPem`/`OwnClientKeyPem`/`OwnClientUpdatedUnix`
  (строки 16–18), `OwnClientMaterialValid` (строки 24–26).
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsParser.cs` (76
  строк): `Parse(network, passwordHash, panelCert, panelKey, ownClient)`
  строки 17–21; разбор/валидация `ownClient` (JSON/PEM) строки 28–61;
  возвращает `(PanelSettingsSnapshot, errors)` строки 63–71.
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs` (83
  строки): константы ключей строки 22–26 (включая
  `OwnClientKey = "/workers/api_tls/clients/adminpanel"` строка 26);
  `RefreshOnceAsync` строки 45–74 читает 5 ключей (строки 54–58, в т.ч.
  `own` строка 58), ошибка любого — `Result.Failed` (строки 59–65),
  `PanelSettingsParser.Parse` строка 67.
- `src/DataCluster.AdminPanel.Api/Certs/CertificateCheckService.cs` (89
  строк): конструктор `(ISnapshotStore store, PanelSettingsStore
  panelSettings, TimeProvider time)` строки 16–19; `Check` строки 24–40
  передаёт `snapshot?.ServerClientCaPem` (строки 30, 35); `CheckOne` строки
  45–88: для своего серта проверяет `settings?.OwnClientMaterialValid != true`
  (строки 56–57), CA — `snapshot?.ServerClientCaPem` (строки 73–85).

**Discovery и адреса агентов:**

- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs` (117 строк):
  конструктор `(IOptions<WorkerApiOptions>, IHttpClientFactory, ISnapshotStore)`
  строки 15–18; `HttpClientName = "workers"` строка 20; `SendAsync` строки
  24–55 (`OrderedEndpoints` строка 27, перебор с failover строки 32–52,
  `HttpRequestException`/`TaskCanceledException` → следующий, строки
  44–51); `SendToAsync` строки 57–77; `CreateClient` строки 79–86; 
  `OrderedEndpoints` строки 88–89: `store.Current?.WorkerEndpoints` с
  сортировкой по `InstanceId`; `TryEndpointUri` строки 91–94 (только
  абсолютный `https` с хостом); `IsAgentAuthFailure` 401/403 строки 99–100;
  `SendCoreAsync` строки 102–116.
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerHealthPoller.cs` (76 строк):
  конструктор `(ISnapshotStore store, IEtcdNodeHealthStore healthStore,
  IHttpClientFactory, IOptions<WorkerApiOptions>, TimeProvider, ILogger)`
  строки 12–18; `RunOnceAsync` строки 39–47 берёт
  `store.Current?.WorkerEndpoints` (строка 41), фильтр `TryUri` (строка 42),
  параллельный опрос `/healthz` (строки 45–46).
- `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` (348 строк):
  конструктор строки 21–28; `RefreshOnceAsync` строки 64–216:
  - строки 87–95 — задачи чтения; строка 90
    `ReadPrefixAsync(aliveUrls, active.Url, "/etcd/api/", ct)`;
  - строки 97–105 — ожидание задач; строка 100 `var api = await apiTask;`;
  - строки 111–120 — список `reads` включает `("/etcd/api/", api.Value)`
    (строка 116);
  - строки 150–165 — ветка неизменного KV-тика: обновляет `BuiltAtUtc`,
    `EtcdStatus`, `WorkerHealth` (строки 154–159), но `WorkerEndpoints` не
    обновляет;
  - строка 171 — `WorkerEndpointsParser.Parse(api.Value)`;
  - строка 195 — `parseErrors.AddRange(apiParsed.Errors)`;
  - строки 199–209 — `SnapshotBuilder.Build(..., apiParsed.Endpoints, ...)`
    (строки 207–208);
  - `FailTick` строки 247–280 сохраняет прежние поля и `WorkerEndpoints`
    (строки 271–272);
  - `RememberTick`/`TickUnchanged` строки 290–324 сравнивают `reads`,
    members, alarms, statuses.
- `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs` (73
  строки): разбор KV `/etcd/api/*` (строки 17–72) с извлечением id из ключа
  (строка 25), используется только `SnapshotRefresher`; тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/WorkerEndpointsParserTests.cs`
  (4 факта, строки 8–61).
- `src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs`
  (27 строк): условие `snapshot.WorkerEndpoints.Count > 0` строка 12;
  комментарий/сообщение/hint упоминают `/etcd/api/*` (строки 3, 20, 23).
- `src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs:1–7`: record
  `WorkerEndpoint(InstanceId, Url, SinceUnix, CertThumbprint = null)`;
  сигнатура не меняется, но комментарий строк 3–5 («Живой инстанс API агента
  EtcdNode: lease-ключ `/etcd/api/<id>`») устаревает — обновляется в задаче 4
  на элемент последнего списка discovery (`GET /api/discovery/nodes`,
  `arch/adminpanel/02-etcd-contract.md` §4).
- `src/DataCluster.AdminPanel.Core/EtcdSnapshot.cs:10–21`: поле
  `WorkerEndpoints` (строка 18), `ServerClientCaPem` (строка 17) — остаются;
  `ServerClientCaPem` продолжает заполняться из etcd
  `/workers/api_tls/etcdnode` (строка 173/206 `SnapshotRefresher`) до
  этапа 11, но в этапе 10 больше не участвует в доверии mTLS и проверке
  сертов (доверие — env CA).
- `src/DataCluster.AdminPanel.Etcd/SnapshotBuilder.cs:12–34` и
  `SnapshotStore.cs:6–23` — не меняются.
- `src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs:6–12` —
  комментарий о «нет живых `/etcd/api/*`» устаревает; сам интерфейс
  (`SendAsync`/`SendToAsync`, строки 14–23) не меняется.

**Тесты AdminPanel (база `64ca91d`):**

- `DataCluster.AdminPanel.UnitTests`: **96** passed / 0 failed / 0 skipped
  (подтверждено логом этапа 7, `stage-7/task-4-report.md`; в атрибутах 93
  `[Fact]`/`[Theory]` + `PasswordHashTests` теория с 4 `[InlineData]`).
  Затронутые тесты:
  - `Workers/WorkerApiGatewayTests.cs` (120 строк, 6 фактов, строки 48–114):
    `SettableStore` (`ISnapshotStore`) строки 13–17, `Make`/`MakeWithStatus`
    строки 33–46 создают снапшот с `WorkerEndpoints`;
  - `Workers/WorkerHealthPollerTests.cs` (68 строк, 2 факта, строки 24–67):
    `SettableStore` со снапшотом, `Poller` от `ISnapshotStore`;
  - `Workers/WorkerTlsHandlerTests.cs` (61 строка, 3 факта): `MaterialWith`
    через `PanelSettingsStore`/`PanelSettingsSnapshot` строки 10–15;
    факты строки 23–60 (третий — про смену материала по `Update`/`updated_unix`);
  - `Etcd/SnapshotRefresherTests.cs` (246 строк, 5 фактов): конструктор
    refresher строки 37–40, 66–69, 86–89, 114–117, 136–139; в `StubEtcdGateway`
    сиды `/etcd/api/etcd-node-1` строки 28, 132; проверка
    `snapshot.WorkerEndpoints` строка 48; `StubEtcdGateway` строки 171–246;
  - `Settings/PanelSettingsParserTests.cs` (3 факта, строки 8–59):
    `OwnClient*`/`/workers/api_tls/clients/adminpanel` строки 15–31, 33–50;
  - `Settings/PanelSettingsRefresherTests.cs` (2 факта, строки 11–56):
    сид own client key строка 21, проверка `OwnClientMaterialValid` строка 33;
  - `Certs/CertificateCheckServiceTests.cs` (5 фактов, строки 27–128):
    `Make` строки 27–48 (`ServerClientCaPem`, `PanelSettingsStore`),
    `OwnSettings` строки 50–51, `new CertificateCheckService(store, panel, ...)`
    строка 47;
  - `Auth/AdminAuthenticatorTests.cs:22–34`, `Auth/AdminLoginServiceTests.cs:13`,
    `Https/PanelTlsLoaderTests.cs:19–53`, `Settings/PanelSettingsStoreTests.cs:13–23`
    — конструктор `PanelSettingsSnapshot` с 7 аргументами;
  - `Program/AdminPanelEnvironmentSourceTests.cs` (43 строки, 2 факта,
    строки 8–42) — только ETCD/WORKERS;
  - `Parsing/WorkerEndpointsParserTests.cs` (4 факта) — удаляется вместе с
    парсером.
- `DataCluster.AdminPanel.IntegrationTests`: **7** фактов в 7 классах
  (`AuthIntegrationTests:9`, `HttpsIntegrationTests:20`,
  `ApiGuardIntegrationTests:9`, `CertChecksIntegrationTests:14`,
  `EtcdSnapshotIntegrationTests:13`, `WorkerApiIntegrationTests:16`,
  `HealthzIntegrationTests:7`); 6 классов с `EtcdContainerFixture`
  (`EtcdContainerFixture.cs:20–315`, etcd-контейнер с динамическим
  портом, GUID-именами, артефакты `/tmp/datacluster-adminpanel-it-*`,
  teardown own-only; `SeedAsync` строки 170–205 сидит `/etcd/api/etcd-node-1`,
  `/workers/api_tls/etcdnode`, `/workers/api_tls/clients/adminpanel`,
  `/settings/adminpanel/**`, `/settings/docker/network`,
  `/settings/services/adminpanel/api-client`; `PanelFactory` строки 292–314,
  `EnsureRefreshedAsync` строки 307–314); `FakeEtcdNodeAgent.cs` (113 строк):
  маршруты `/healthz` строки 81–84, `/api/config` 85–88, `PUT /api/etcd/config`
  89–96, `POST /api/restart` 97–100; `/api/discovery/nodes` нет;
  `WorkerApiIntegrationTests` строки 17–89 создаёт `WorkerTlsMaterial(settings)`
  строка 41, `WorkerTlsHandler(material, store)` строка 44,
  `WorkerApiGateway(..., store)` строки 46–47, `CertificateCheckService`
  в `CertChecksIntegrationTests:33`, `SnapshotRefresher` в
  `EtcdSnapshotIntegrationTests:17–25`, `CertChecksIntegrationTests:27–30`,
  `WorkerApiIntegrationTests:35–38`.
- База гейтов после этапа 7 (`64ca91d`, `stage-7/review.md` и отчёты):
  Release-сборка 0/0; юнит-серии Shared.Etcd 126, EtcdNode 511, Shared.Core 70,
  Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 111;
  интеграция EtcdNode 93/0/0; `E2ePrepare` — три образа.

**Что уже сделано этапами 6–7 (используется как данность, не меняется):**

- `GET /api/discovery/nodes` в EtcdNode (`arch/etcdnode/07-api.md` §3,
  строки 185–209): открыт без аутентификации; агрегирует lease-ключи
  `/etcd/api/<id>`; формат массива
  `[{"url":"https://…","instance":"…","since_unix":0,"cert_thumbprint":"…"}]`;
  порядок по ключу `Ordinal`; пустой набор — `200 []`; битые значения
  пропускаются; etcd недоступен — 503; реализации —
  `src/DataCluster.EtcdNode.App/Api/Operations/DiscoveryHandler.cs`
  (57 строк) и маршрут в `ApiModule.cs:63–68`.
- Секция `/api/admin-panel/*` и операции `config/keys/cluster/*` в
  EtcdNode реализованы этапом 6 — этап 10 их не вызывает (это этап 11).
- Этап 7 (`e-services`) уже читает `/workers/api_tls/clients/<name>` и
  `/workers/api_tls/etcdnode` (`client_ca_pem`) и инжектирует в env
  панели `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`, а также
  `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT/KEY`
  (`arch/adminpanel/01-architecture.md` §8 строки 103–110;
  `arch/etcdnode/processes/e-services.md` §3, §5). Seed пишет
  `ADMINPANEL_API__ENDPOINTS__0..N` в декларацию `adminpanel`
  (`arch/etcdnode/00-etcd-contract.md` §6.1 строки 231–245;
  `arch/etcdnode/01-agent.md`). Код панели эти env пока не читает (кроме
  legacy `ADMINPANEL_ETCD__ENDPOINTS__*` для etcd-чтений).

### 2.2. Что переделывается, переносится, добавляется

| Объект на базе `64ca91d` | Действие этапа 10 | Задача |
|---|---|---|
| `arch/adminpanel/02-etcd-contract.md` §5 (строки 76–89) | вписать точный алгоритм клиента discovery (5 с, кандидаты, хранение, толерантный разбор, TLS discovery, единственный источник) | 0 |
| `arch/adminpanel/01-architecture.md` §6, §8 (строки 79–117) | вписать чтение env-материала один раз при старте и поведение при отсутствии/битом серт/ключе/CA; секции `AdminPanel:Api`, `AdminPanel:Api:Tls` | 0 |
| `src/DataCluster.AdminPanel.Etcd/ApiOptions.cs` | создаётся: `Endpoints` (секция `AdminPanel:Api`) | 1 |
| `src/DataCluster.AdminPanel.Etcd/ApiTlsOptions.cs` | создаётся: `ClientCert`/`ClientKey`/`ClientCaPem` с `[ConfigurationKeyName("client_cert"/"client_key"/"client_ca_pem")]` (секция `AdminPanel:Api:Tls`) | 1 |
| `src/DataCluster.AdminPanel.Api/Program.cs:24–29` | комментарий env; `Configure<ApiOptions>` и `Configure<ApiTlsOptions>` | 1 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs` | +1 факт маппинга `ADMINPANEL_API__ENDPOINTS__0` | 1 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Program/ApiOptionsTests.cs` | создаётся: +1 факт привязки `ApiOptions`/`ApiTlsOptions` из `AddAdminPanelEnvironment` | 1 |
| `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs` | источник — `IOptions<ApiTlsOptions>` (env), разбор один раз при старте; свойства `ClientCertificate`, `ServerCaPem`; убрать `UpdatedUnix/Update/Sync/PanelSettingsStore` | 2 |
| `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs` | конструктор только `WorkerTlsMaterial`; один `HttpMessageInvoker`/`BuildHandler` из env-материала; убрать lease/`ISnapshotStore`/`updated_unix` | 2 |
| `src/DataCluster.AdminPanel.Api/Certs/CertificateCheckService.cs` | конструктор `(ISnapshotStore, WorkerTlsMaterial, TimeProvider)`; CA и свой серт из env-материала; текст причины про env | 2 |
| `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs` | убрать чтение/ошибку `OwnClientKey` (строки 26, 58, 59); `Parse` с 4 аргументами | 2 |
| `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsSnapshot.cs` | убрать `OwnClientCertPem/OwnClientKeyPem/OwnClientUpdatedUnix/OwnClientMaterialValid` (остаётся 4 поля) | 2 |
| `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsParser.cs` | убрать 5-й аргумент `ownClient` и разбор JSON/PEM (строки 28–61); вернуть `(snapshot, errors)` с пустым errors | 2 |
| `src/DataCluster.AdminPanel.Api/Program.cs:48–52` | заменить весь блок `builder.Services .AddHttpClient(...)...` на вариант с `new WorkerTlsHandler(sp.GetRequiredService<WorkerTlsMaterial>())` | 2 |
| `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryStore.cs` | создаётся: `IDiscoveryStore` + `DiscoveryStore` (volatile-замена) | 3 |
| `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryResponseParser.cs` | создаётся: толерантный разбор JSON-массива discovery | 3 |
| `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryPoller.cs` | создаётся: `BackgroundService`/`PollOnceAsync`, `PeriodicTimer` 5 с, кандидаты = последний список + входные точки, лог без секретов | 3 |
| `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs` | конструктор `IDiscoveryStore`; `OrderedEndpoints` из `discovery.Current`; комментарии | 4 |
| `src/DataCluster.AdminPanel.Etcd/Workers/WorkerHealthPoller.cs` | конструктор `IDiscoveryStore`; `RunOnceAsync` из `discovery.Current` | 4 |
| `src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs` | комментарий о discovery вместо `/etcd/api/*` (строки 6–12) | 4 |
| `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` | конструктор `IDiscoveryStore`; убрать чтение `/etcd/api/`/`WorkerEndpointsParser` (строки 90, 100, 116, 171, 195, 207–208); `WorkerEndpoints`/`WorkerHealth` из discovery, в т.ч. в неизменном тике (строки 154–159) | 4 |
| `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs` + его тест | удалить (парсер KV `/etcd/api/*` больше не нужен) | 4 |
| `src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs:3–5` | только комментарий: элемент последнего списка discovery вместо lease-ключа `/etcd/api/<id>` | 4 |
| `src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs` | текст сообщения/hint/комментария — про discovery (условие/`Id` те же) | 4 |
| `src/DataCluster.AdminPanel.Api/Program.cs:33–37, 56–61` | регистрации `DiscoveryStore`/`IDiscoveryStore`, `DiscoveryPoller` + hosted; `using ...Discovery` | 4 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerApiGatewayTests.cs` | `DiscoveryStore` вместо снапшота (6 фактов) | 4 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerHealthPollerTests.cs` | `DiscoveryStore` вместо снапшота (2 факта) | 4 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs` | конструктор с `DiscoveryStore`, убрать `/etcd/api/*` из сидов (строки 28, 132), +1 факт изменения discovery на неизменном тике (5→6) | 4 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerTlsHandlerTests.cs` | материал из `ApiTlsOptions`; удалить факт про `Update` (3→2); `WorkerTlsMaterialTests` +4 | 2 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsParserTests.cs`, `PanelSettingsRefresherTests.cs`, `Certs/CertificateCheckServiceTests.cs` (+1), `Auth/AdminAuthenticatorTests.cs`, `Auth/AdminLoginServiceTests.cs`, `Https/PanelTlsLoaderTests.cs`, `Settings/PanelSettingsStoreTests.cs` | обновить под новые сигнатуры/источник env; счётчики: parser 3→3, refresher 2→3 (+1: `DoesNotReadOwnClientKey_FromEtcd`), cert check 5→6 | 2 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Discovery/*` | создаются: `DiscoveryStoreTests` (2), `DiscoveryResponseParserTests` (5), `DiscoveryPollerTests` (15) | 3 |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs` | + открытый `GET /api/discovery/nodes` (код 200/503 и тело — свойства состояния), счётчик вызовов | 5 |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/DiscoveryIntegrationTests.cs` | создаётся: +2 факта (реальный HTTPS failover/разбор, сохранение последнего списка, env CA) | 5 |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs`, `CertChecksIntegrationTests.cs`, `EtcdSnapshotIntegrationTests.cs` | обновить конструкторы/источники: discovery store, env-материал, без own key из etcd; счётчики без изменений | 4 |
| `Options.cs`, `EtcdOptions.cs`, `WorkerApiOptions.cs`, `appsettings.json`, `AdminPanelEnvironmentSource.cs`, `deploy/**`, `docker/**`, EtcdNode/StartupPanel/Shared | не меняются | — |

### 2.3. Расхождения канона, закрываемые задачей 0

1. **Нет точного алгоритма клиента discovery.** `arch/adminpanel/02-etcd-contract.md`
   §5 (строки 76–89) говорит «входные точки опрашиваются, пока одна не
   ответит; далее discovery … раз в 5 с; последний список хранится и
   используется при сбое опроса; все входные точки мертвы — повтор опроса
   входных точек», но не фиксирует:
   - интервал 5 с — фиксированный (не настраиваемый) и первый тик при
     старте;
   - порядок кандидатов внутри одного тика (URL последнего списка, затем
     входные точки) и последовательный перебор до первого `200`;
   - что успешный `200 []` заменяет список на пустой, а не считается
     сбоем; что невалидное тело/не‑`200`/сеть/таймаут сохраняют последний
     список;
   - толерантный разбор элемента (`url`/`instance` обязательны,
     `since_unix`/`cert_thumbprint` опциональны, невалидные элементы
     пропускаются, порядок ответа сохраняется);
   - что discovery идёт через тот же HTTPS/mTLS-клиент с доверием по env
     `CLIENT_CA_PEM` и что discovery открыт (клиентский серт не обязателен);
   - что последний список — единственный источник `WorkerEndpoints`,
     failover мутаций и health, а `/etcd/api/*` панель не читает.
   Задача 0 фиксирует это в `02-etcd-contract.md` §5 до кода.
2. **Не зафиксирован жизненный цикл mTLS-материала из env.** `01-architecture.md`
   §6 (строки 79–92) и §8 (строки 103–117) говорят, что серт/ключ/CA из env,
   но не сказано: читаются один раз при старте контейнера, на лету не
   меняются (перевыпуск — пересоздание контейнера лидером), отсутствие/
   битый серт/ключ — серт не отправляется, отсутствие/битый CA — сервер
   отклоняется, HTTP-фоллбека нет. Задача 0 дописывает это в `01` §6 и
   секции `AdminPanel:Api`/`AdminPanel:Api:Tls` в §8.
3. **Прочее уже соответствует и не меняется:** `arch/adminpanel/02` §1
   (клиентский серт/CA из env — строки 18–21), §4 (`WorkerEndpoint` из
   discovery — строка 67), §6 (мутации через API — строки 91–103), §7
   (сбой discovery/пустой список — строки 105–114); `arch/etcdnode/07-api.md`
   §3 (discovery открыт, формат, раз в 5 с — строки 185–209);
   `arch/etcdnode/09-api-sections.md` §1–§3; `arch/etcdnode/00-etcd-contract.md`
   §6.1; `arch/startup-panel/**`; `arch/etcdnode/10-etcd-auth.md` (панель не
   ходит в etcd — этапы 10–11). Новых контрактов EtcdNode/StartupPanel нет.

## 3. Контрактные решения плана

### 3.1. Env → конфигурация → опции

| Env контейнера панели | Ключ конфигурации (после `AdminPanelEnvironmentSource.MapKey`) | Опция | Примечание |
|---|---|---|---|
| `ADMINPANEL_API__ENDPOINTS__0..N` | `AdminPanel:api:endpoints:0..N` (секция `AdminPanel:Api`) | `ApiOptions.Endpoints` (`string[]`) | входные точки API EtcdNode; значения `https://etcd-node-<k>:8080`, `https://etcd-seed:8080` (декларация seed, `00` §6.1) |
| `ADMINPANEL_API__TLS__CLIENT_CERT` | `AdminPanel:api:tls:client_cert` | `ApiTlsOptions.ClientCert` (`[ConfigurationKeyName("client_cert")]`) | PEM клиентского серта CN `adminpanel` |
| `ADMINPANEL_API__TLS__CLIENT_KEY` | `AdminPanel:api:tls:client_key` | `ApiTlsOptions.ClientKey` (`[ConfigurationKeyName("client_key")]`) | PEM ключа |
| `ADMINPANEL_API__TLS__CLIENT_CA_PEM` | `AdminPanel:api:tls:client_ca_pem` | `ApiTlsOptions.ClientCaPem` (`[ConfigurationKeyName("client_ca_pem")]`) | PEM CA для проверки серверных сертов агентов |
| `ADMINPANEL_ETCD__ENDPOINTS__0..N` | `AdminPanel:etcd:endpoints:0..N` | `EtcdOptions.Endpoints` | **не менять** в этапе 10: входные точки etcd-чтений до этапа 11 |
| `ADMINPANEL_WORKERS__TIMEOUTSEC` и др. | `AdminPanel:workers:*` | `WorkerApiOptions` | не менять; таймаут discovery берёт существующий `TimeoutSec` (10 с) |

`ConfigurationKeyName` обязателен: `AdminPanelEnvironmentSource.MapKey`
сохраняет `_` (строки 48–53), поэтому без атрибута ключ `client_ca_pem` не
связался бы со свойством `ClientCaPem`. Тест `ApiOptionsTests` проверяет
именно привязку через `AddAdminPanelEnvironment` → `GetSection(...).Get<T>()`.

### 3.2. Алгоритм `DiscoveryPoller.PollOnceAsync`

Матрица поведения (канон задачи 0, `02` §5):

| Условие тика | Действие | Результат `Result` / `IDiscoveryStore.Current` |
|---|---|---|
| `ApiOptions.Endpoints` нет/все невалидны (не абсолютный `https` с хостом) и последний список пуст | лог warning (один раз до успеха/перехода), запросов нет | failed; список остаётся пустым |
| последний список непуст | кандидаты начинаются с его URL (валидные `https`), затем входные точки; дубли по `Ordinal` пропускаются | перебор последовательный |
| кандидат ответил `200` с JSON-массивом (любой длины, включая `[]`) | разбор `DiscoveryResponseParser`; `store.Replace(parsed.Endpoints)` | success; список = массив ответа (порядок ответа сохранён); при первом успехе после серии отказов — info-лог recovery |
| кандидат ответил не‑`200` (401/403/404/503 и т. п.), сетевой `HttpRequestException`, таймаут `TaskCanceledException` (`!ct.IsCancellationRequested`), тело не JSON-массив/битый JSON | следующий кандидат; для кандидата с ошибкой разбора — следующий | при исчерпании всех — failed, список **не меняется** (последний известный сохраняется); warning один раз на серию отказов |
| последний список непуст, все его URL мертвы, входные точки недоступны | после перебора последнего списка перебираются входные точки | failed; последний список сохраняется |
| `ct` отменён | исключение/отмена до `HttpClient.SendAsync` | операция отменяется, store не меняется |
| ответ `200` `[]` | success | `store.Current` = пустой список; следующий тик кандидаты начнутся с входных точек (последний список пуст) — API-вызовы 503 до следующего успеха |

Детали реализации:

- `public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);`
  (единственный экземпляр значения; опции интервала нет — новых ключей
  конфигурации не вводится).
- `ExecuteAsync`: `using var timer = new PeriodicTimer(Interval); do { await
  PollOnceAsync(stoppingToken); } while (await timer.WaitForNextTickAsync(stoppingToken));`
  — первый опрос сразу при старте, как у `SnapshotRefresher`.
- `PollOnceAsync` — публичный метод для unit/integration-тестов; не
  бросает наружу сетевые/JSON-исключения (возвращает `Result.Failed`) кроме
  отмены `ct`.
- HTTP-клиент: `using var client = factory.CreateClient(WorkerApiGateway.HttpClientName);`
  таймаут `client.Timeout = TimeSpan.FromSeconds(workerOptions.Value.TimeoutSec)`
  если `TimeoutSec > 0` (существующий бюджет 10 с, не менять); запрос
  `GET new Uri(new Uri(candidate), "/api/discovery/nodes")`.
- Кандидат валиден: `Uri.TryCreate(raw, UriKind.Absolute, out uri) &&
  uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(uri.Host)`.
- Логи только без секретов/URL с чувствительными данными: шаблоны
  `"discovery poll failed — last known list kept ({Count} endpoints): {Reason}"`
  (`Reason` — фиксированная строка `AdminPanel:Api:Endpoints is not set or
  invalid` / `HTTP <code>` / `transport error` / `request timeout` /
  `discovery response is not a JSON array`) и `"discovery poll recovered
  ({Count} endpoints)"`; PEM/серт/ключ/значения значений не логируются.

### 3.3. Разбор ответа discovery (`DiscoveryResponseParser`)

`public sealed record DiscoveryParseResult(IReadOnlyList<WorkerEndpoint>
Endpoints, int Skipped); public static DiscoveryParseResult? Parse(string? body);`

| Вход | Поведение |
|---|---|
| пустая строка/`null`/whitespace | `null` (отказ опроса) |
| битый JSON (`JsonException`) | `null` |
| корень не массив (`{...}`, строка, число, `null`) | `null` |
| элемент не объект | `Skipped++`, пропуск |
| `url` отсутствует/не строка/не абсолютный `https`/пустой host | `Skipped++`, пропуск |
| `instance` отсутствует/не строка/пустая или whitespace | `Skipped++`, пропуск |
| `since_unix` отсутствует/не число/не `Int64` | `0` |
| `cert_thumbprint` отсутствует/не строка | `null` |
| валидный элемент | `new WorkerEndpoint(instance, url, sinceUnix, certThumbprint)` в порядке ответа |
| массив пуст или все элементы невалидны | успешный результат с пустым `Endpoints` (опрос успешен, список заменяется на пустой) |
| лишние неизвестные поля | игнорируются |

### 3.4. mTLS-материал из env

`WorkerTlsMaterial(IOptions<ApiTlsOptions> options, ILogger<WorkerTlsMaterial>
logger)` — разбор в конструкторе один раз (env контейнера неизменен на
протяжении жизни процесса; перевыпуск — пересоздание контейнера
`e-services`, этап 7):

| Env-значения | `ClientCertificate` | `ServerCaPem` | Поведение mTLS/проверки сертов |
|---|---|---|---|
| оба `CLIENT_CERT`/`CLIENT_KEY` непусты, PEM-пара валидна | `X509Certificate2` | из `CLIENT_CA_PEM` (trim, пусто → `null`) | серт отправляется; сервер проверяется по CA, если CA валиден; иначе отказ проверки |
| один из `CLIENT_CERT`/`CLIENT_KEY` пуст (второй непуст) | `null` | из `CLIENT_CA_PEM` | лог warning без значений; серт не отправляется; discovery (открыт) может работать с валидным CA, закрытые `/api/*` → 401 → `WorkerApiUnavailableException` |
| PEM-пара битая (`ArgumentException`/`CryptographicException`/`FormatException`) | `null` | из `CLIENT_CA_PEM` | лог warning фиксированным текстом без значений; серт не отправляется; исключение не вылетает |
| `CLIENT_CA_PEM` пуст/whitespace | — | `null` | `WorkerTlsHandler.BuildHandler` ставит callback `(_,_,_,_) => false` — любые HTTPS-вызовы агентов отклоняются (HTTP-фоллбека нет); проверка сертов красная |
| `CLIENT_CA_PEM` битый | — | строка как есть | `BuildHandler` ловит ошибку загрузки CA и отклоняет все серты (как раньше); проверка сертов даёт красный статус |
| `ServerCaPem` валиден | — | PEM | callback `TlsChain.ValidateChain(certificate, ca)` (серверный серт ← CA) |

- Ключи PKCS#8/серт — через существующий `TlsMaterial.LoadPemPair`
  (`DataCluster.Shared.Tls`), форматы не меняются.
- `WorkerTlsHandler(WorkerTlsMaterial material) : HttpMessageHandler`: один
  `HttpMessageInvoker(BuildHandler(material.ClientCertificate,
  material.ServerCaPem), disposeHandler: true)`; `SendAsync` делегирует
  invoker; `Dispose` освобождает invoker; `BuildHandler` остаётся
  `internal static SocketsHttpHandler BuildHandler(X509Certificate2?,
  string?)` для тестов. Динамической пересборки/`updated_unix`/`Lease` нет.
- `CertificateCheckService(ISnapshotStore store, WorkerTlsMaterial material,
  TimeProvider time)`: для всех проверок CA = `material.ServerCaPem`;
  `isOwn` дополнительно требует `material.ClientCertificate is not null`,
  иначе причина `"own client certificate is missing in env"`; публичные
  серты/metadata по-прежнему из `EtcdSnapshot.WorkerCerts` (этап 11
  переведёт их источник на `keys`, этап 10 источник не меняет).

### 3.5. Потребители discovery и счётчики тестов

| Компонент | Источник адресов/материала после этапа 10 |
|---|---|
| `DiscoveryPoller` | пишет `IDiscoveryStore`; кандидаты — `ApiOptions.Endpoints` + `store.Current`; HTTP с `WorkerTlsHandler` |
| `WorkerApiGateway` | `IDiscoveryStore.Current`, сортировка по `InstanceId` `Ordinal`; failover по списку; тот же `WorkerTlsHandler` |
| `WorkerHealthPoller` | `IDiscoveryStore.Current`; `/healthz` по HTTPS с тем же handler |
| `SnapshotRefresher` | `IDiscoveryStore.Current` → `EtcdSnapshot.WorkerEndpoints` и `LiveHealth`; `/etcd/api/` не читается; новые `WorkerHealth` также применяются на неизменном KV-тике |
| `CertificateCheckService` | `WorkerTlsMaterial` (env CA/свой серт); публичные серты — `EtcdSnapshot.WorkerCerts` |
| `WorkerApiUnreachableRule` | условие то же (`WorkerEndpoints.Count == 0`); текст/hint про discovery |
| `PanelSettingsRefresher`/`PanelSettingsParser`/`PanelSettingsSnapshot` | без `OwnClient*`; остальные 4 ключа `/settings/**` читаются из etcd до этапа 11 |
| `PanelTlsLoader`, `AdminAuthenticator`, `AdminLoginService` | без изменений кода (`PanelSettingsSnapshot` с 4 полями); env `ADMINPANEL_AUTH__*`/`TLS__*` — этап 11 |

Счётчики тестов (итог и по задачам):

| Серия | База `64ca91d` | Задача 1 | Задача 2 | Задача 3 | Задача 4 | Задача 5–6 |
|---|---:|---:|---:|---:|---:|---:|
| AdminPanel.UnitTests | 96 | 98 (+2: env source +1, ApiOptions +1) | 103 (+5: handler −1, material +4, cert check +1, refresher +1) | 125 (+22: store 2, parser 5, poller 15) | 122 (−3: refresher +1, удалён parser −4) | 122 |
| AdminPanel.IntegrationTests | 7 | 7 | 7 | 7 | 7 (существующие обновлены) | 9 (+2 discovery) |
| остальные юнит-серии | 126/511/70/82/28/111 | без изменений | без изменений | без изменений | без изменений | без изменений |
| EtcdNode.IntegrationTests | 93 | 93 | 93 | 93 | 93 | 93 |

Детальные финальные счётчики по файлам: `WorkerTlsHandlerTests` 2,
`WorkerTlsMaterialTests` 4, `CertificateCheckServiceTests` 6,
`SnapshotRefresherTests` 6, `AdminPanelEnvironmentSourceTests` 3,
`ApiOptionsTests` 1, `DiscoveryStoreTests` 2, `DiscoveryResponseParserTests`
5, `DiscoveryPollerTests` 15; `WorkerApiGatewayTests` 6,
`WorkerHealthPollerTests` 2, `PanelSettingsParserTests` 3,
`PanelSettingsRefresherTests` 3; остальные без изменений; сумма 122.

## 4. Карта «спека → задачи»

| Пункт спеки / канона | Требование | Задачи этапа 10 | Вне этапа 10 |
|---|---|---|---|
| §7 «Этап 10» | Входные точки API из декларации; опрос discovery раз в 5 с и хранение последнего списка; клиентский сертификат из env | 0 (канон), 1 (env-опции), 2 (TLS env), 3 (discovery), 4 (потребители/DI), 5 (живые тесты), 6 (гейты) | — |
| §4.4 | Discovery `GET /api/discovery/nodes` без аутентификации; формат массива; механика lease; клиенты опрашивают раз в 5 с, хранят последний список при сбое, все входные точки мертвы — повтор | 0 (точный клиентский алгоритм), 3 (`DiscoveryStore`/`Parser`/`Poller`), 4 (`SnapshotRefresher`/gateway/health), 5 (реальный HTTPS failover/retention) | формат/обработчик discovery EtcdNode — этап 5 (готов) |
| §5.2 «Входные точки API» | env панели из декларации seed (`/settings/services/adminpanel/env/...`), seed пишет API-эндпоинты; панель находит первую ноду по входным точкам, далее — discovery (5 с, последний список) | 0, 1 (`ADMINPANEL_API__ENDPOINTS__0..N`), 3, 4, 5 | запись env seed’ом — этап 3/7 (готово); живые контейнеры — этап 13 |
| §5.2 «mTLS-сертификат панели» | клиентский серт/ключ/CA из env контейнера; панель не читает свой серт/ключ из etcd | 0 (канон жизненного цикла), 1, 2 (`WorkerTlsMaterial`/`Handler`/`CertificateCheckService`/удаление `OwnClient*` из настроек), 5 (env CA на реальном HTTPS) | инжект env лидером — этап 7 (готово); удаление остальных etcd-чтений — этап 11 |
| §5.3 | UI-логика и роль e-services без изменений | — (не трогается; `Inspection/**`, `frontend/**`, `Https/**`, `Auth/**` не меняются) | — |
| §6.2 «Discovery» | формат ответа; обновление списка; хранение последнего списка при сбое опроса | 3 (формат/обновление/retention), 5 (живой HTTPS), 0 (канон) | формат ответа агента — этап 5 |
| §6.2 «Панель» | не ходит в etcd; все данные через API; входные точки из декларации | 10 частично: входные точки/ discovery/клиентский серт из env; прямые etcd-чтения сохраняются до этапа 11 | полный отказ от etcd — этап 11; приёмка — этап 13 |
| `arch/adminpanel/01` §1, §6–§8 | discovery-источник URL; mTLS из env; конфигурация | 0, 1, 2, 3, 4, 5 | §7 auth/TLS env (`ADMINPANEL_AUTH__*`, `TLS__*`) — этап 11 |
| `arch/adminpanel/02` §1, §4 | клиентский серт/CA из env; `WorkerEndpoint` из discovery | 0, 2, 4 | `keys`/`cluster/*` — этап 11 |
| `arch/adminpanel/02` §5 | poll/discovery: входные точки, порядок, 5 с, последний список, формат | 0, 3, 4, 5 | `keys` + `cluster/*` тик refresher — этап 11 |
| `arch/adminpanel/02` §6–§7 | мутации через живой API/failover; сбой discovery — 503 + `worker-api-unreachable` | 4 (failover/health/алерт через discovery), 3 (retention) | пути `/api/admin-panel/*` и удаление etcd-клиента — этап 11 |
| `arch/etcdnode/07` §3, `00` §6.1, `09` §1–§3 | discovery формат/открытость; env-эндпоинты декларации; клиентские серты/redaction | 0 (ссылки/уточнение клиента), 1, 3, 5 | код EtcdNode не меняется |
| `arch/startup-panel/03` | env seed’а `ETCDNODE_*` (поставка) | — | этапы 8–9 (трек A) |
| §6.3 / §7 этапы 11–13 | приёмка, `/keys`/`cluster/*`, удаление etcd-клиента, харнесс, живой контур | — | этапы 11–13 |

## 5. Задачи

Порядок и параллельность:

- **Задача 0** — первой, последовательно (канон до кода, spec-first).
- **Задача 1** — после задачи 0: `ApiOptions`/`ApiTlsOptions` + привязка
  env + `Program.cs` конфигурация. Файлы: новые `ApiOptions.cs`,
  `ApiTlsOptions.cs`, `Program.cs` (строки 24–29), тесты
  `AdminPanelEnvironmentSourceTests.cs`, новый `ApiOptionsTests.cs`.
- **Задача 2** — после задачи 1: mTLS-материал из env и удаление
  `OwnClient*`; файлы `WorkerTlsMaterial`, `WorkerTlsHandler`,
  `CertificateCheckService`, `PanelSettings*`, `Program.cs` (строки 48–52),
  тесты.
- **Задача 3** — после задачи 1; **файлы не пересекаются с задачей 2**
  (только новые `Discovery/Discovery*.cs` и `Discovery/*Tests.cs`; `Program.cs`
  не трогается): может идти параллельно с задачей 2 разными субагентами при
  условии, что сборка/тесты в одном worktree запускаются по очереди
  (тяжёлые прогоны — по очереди); для одного исполнителя рекомендуемый
  порядок 2 → 3. Зависимостей от задачи 2 у задачи 3 нет.
- **Задача 4** — после задач 2 и 3: переключение потребителей и DI,
  удаление `WorkerEndpointsParser`, обновление существующих unit- и
  integration-тестов (чтобы дерево оставалось собираемым).
- **Задача 5** — после задачи 4: открытый discovery в `FakeEtcdNodeAgent` и
  +2 живых интеграционных теста.
- **Задача 6** — после задачи 5: гейты §6, зачистка, телеметрия, отчёт.

Строки указаны по базовому коммиту `64ca91d`; для изменяемых файлов —
текстовые якоря. Каждая задача исполняется своим субагентом; коммиты
делает лид (в плане указаны предполагаемые границы коммитов; исполнителям
следовать указанию лида). Правки после ревью — точечные, тем же субагентом.

### Задача 0 — канон: точный алгоритм клиента discovery и жизненный цикл env TLS (первой)

**Цель:** до правок `src/**` зафиксировать в каноне то, что недоговорено в
`arch/adminpanel/`: точный клиентский алгоритм discovery/разбора (§3.2–§3.3)
и чтение mTLS-материала из env один раз при старте (§3.4), включая секции
`AdminPanel:Api`/`AdminPanel:Api:Tls`.

**Файлы (единственные изменяемые в задаче):**
- `arch/adminpanel/02-etcd-contract.md` §5 (строки 76–89; ссылку в §7 не
  дублировать — §7 уже говорит про пустой список/503);
- `arch/adminpanel/01-architecture.md` §6 (строки 79–92), §8 (строки 103–117).

**Не менять:** `arch/adminpanel/README.md`, `03-panels.md`, весь
`arch/etcdnode/**`, `arch/startup-panel/**`, `docs/**/spec.md`,
`draft.md`, планы других этапов, любой код `src/**`.

**Точный состав изменений:**

1. `arch/adminpanel/02-etcd-contract.md` §5: после абзаца строк 80–87
   («Порядок: … §3.») и перед абзацем «Замена снапшота…» добавить
   (сохранив существующий текст; формулировки ниже — дословный минимум):
   ```
   - Клиент discovery (панель): интервал опроса фиксирован — 5 с (не
     настраивается); первый опрос — при старте контейнера. Кандидаты одного
     тика: URL последнего полученного списка discovery (если список непуст),
     затем входные точки из env; невалидные и повторяющиеся URL
     пропускаются, перебор последовательный до первого ответа `200`. Ответ
     `200` с JSON-массивом (включая пустой `[]`) заменяет последний список
     целиком; при отказе всех кандидатов (сеть/таймаут/не `200`/тело не
     JSON-массив) сохраняется последний полученный список; пустой список —
     до первого успеха и после успешного `[]`.
   - Элемент ответа discovery разбирается толерантно: принимаются только
     объекты с `url` — абсолютным `https`-URL с хостом — и `instance` —
     непустой строкой; `since_unix` отсутствует/не число → `0`;
     `cert_thumbprint` отсутствует/не строка → `null`; невалидные элементы
     пропускаются, валидные сохраняются в порядке ответа. Тело не JSON-массив
     или битый JSON — отказ опроса (последний список сохраняется).
   - Запросы discovery идут по HTTPS через тот же mTLS-клиент панели:
     серверный серт проверяется по `ADMINPANEL_API__TLS__CLIENT_CA_PEM`,
     клиентский серт из env передаётся при наличии; discovery открыт без
     аутентификации ([../etcdnode/07-api.md](../etcdnode/07-api.md) §3),
     отсутствие клиентского серта не мешает опросу discovery.
   - Последний список discovery — единственный источник
     `EtcdSnapshot.WorkerEndpoints` (§4) и адресов failover/health агентов
     (`WorkerApiGateway`, `WorkerHealthPoller`); `/etcd/api/*` панель не
     читает. Сбой discovery не отменяет использование последнего списка:
     API-вызовы продолжают failover по нему; пустой список — 503 мутаций и
     алерт `worker-api-unreachable` ([03-panels.md](03-panels.md) §4).
   ```
   (Ссылка на `03-panels.md` — соседний документ, допустима.)
2. `arch/adminpanel/01-architecture.md` §6: после таблицы/абзаца строк
   87–92 (перед §7) добавить:
   ```
   - Клиентский серт/ключ и `client_ca_pem` читаются из env один раз при старте
     контейнера; на лету env не меняется — перевыпуск серта применяется
     пересозданием контейнера лидером EtcdNode (процесс e-services).
     Отсутствие/битый серт или ключ — клиентский серт не отправляется
     (mTLS-вызовы недоступны); отсутствие/битый CA — серверный серт
     отклоняется, HTTP-фоллбека нет.
   ```
3. `arch/adminpanel/01-architecture.md` §8: после таблицы строк 105–117
   (перед «Пароль и TLS-ключи…» или после него) добавить:
   ```
   Секции новых параметров панели: `AdminPanel:Api` (`ApiOptions.Endpoints`)
   и `AdminPanel:Api:Tls` (`ApiTlsOptions.ClientCert`, `ClientKey`,
   `ClientCaPem`); ключи сегмента `client_cert`/`client_key`/`client_ca_pem`
   сохраняют `_` и связываются с полями через `[ConfigurationKeyName]` (имена
   env и правило `AdminPanelEnvironmentSource` — §4 и таблица §8 выше, здесь
   не повторяются).
   ```
   Имена env (строки 107–109) и правило преобразования (строки 51–56) уже
   есть в §4/§8 — не дублировать их, только отсутствующие секции/поля/атрибуты.

**TDD-фазы (проверки канона):**
- Красная (до правок):
  `grep -n 'интервал опроса фиксирован' arch/adminpanel/02-etcd-contract.md`
  — пусто (exit 1);
  `grep -n 'читаются из env один раз при старте' arch/adminpanel/01-architecture.md`
  — пусто;
  `grep -n 'AdminPanel:Api:Tls' arch/adminpanel/01-architecture.md` — пусто.
- Зелёная (после правок): каждая из трёх команд — 1 строка; `git diff --stat
  -- arch/` — 2 файла; `git diff --check` — без ошибок.

**Негативные/граничные:** не дублировать §7 (пустой список/503 уже там);
не менять нумерацию разделов/строки других документов; не вводить новые
численные бюджеты/таймеры, кроме фиксированных 5 с (канон уже говорит «раз
в 5 с», задача 0 фиксирует «не настраивается»); не писать, что discovery
требует клиентский серт; не обещать, что панель уже не читает etcd в части
данных (это этап 11) — фраза «`/etcd/api/*` панель не читает» относится
именно к discovery/списку агентов.

**Критерий готовности/провала:** готово — оба файла обновлены, grep’ы
зелёные, алгоритм и жизненный цикл однозначны; провал — правка вне
`arch/adminpanel/{01,02}`, противоречие с `arch/etcdnode/07` §3 или спекой.

### Задача 1 — env-опции входных точек и TLS (`ApiOptions`/`ApiTlsOptions`)

**Цель:** зарегистрировать и связать env `ADMINPANEL_API__ENDPOINTS__0..N`
и `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` в `Program.cs`.

**Файлы:**
- создать `src/DataCluster.AdminPanel.Etcd/ApiOptions.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/ApiTlsOptions.cs`;
- изменить `src/DataCluster.AdminPanel.Api/Program.cs` (строки 24–29);
- изменить `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs`;
- создать `src/tests/DataCluster.AdminPanel.UnitTests/Program/ApiOptionsTests.cs`.

**Не менять:** `AdminPanelEnvironmentSource.cs`, `EtcdOptions.cs`,
`WorkerApiOptions.cs`, `appsettings.json`, `deploy/**`, `docker/**`.

**Точный состав изменений:**

1. `src/DataCluster.AdminPanel.Etcd/ApiOptions.cs`:
   ```csharp
   using DataCluster.Shared.Core.DI;

   namespace DataCluster.AdminPanel.Etcd;

   /// <summary>Входные точки API EtcdNode из env декларации (AdminPanel:Api).</summary>
   [Config("AdminPanel:Api")]
   public sealed class ApiOptions
   {
       /// <summary>Входные точки API EtcdNode: ADMINPANEL_API__ENDPOINTS__0..N.</summary>
       public string[] Endpoints { get; set; } = [];
   }
   ```
2. `src/DataCluster.AdminPanel.Etcd/ApiTlsOptions.cs`:
   ```csharp
   using DataCluster.Shared.Core.DI;
   using Microsoft.Extensions.Configuration;

   namespace DataCluster.AdminPanel.Etcd;

   /// <summary>
   /// mTLS-материал панели из env контейнера (AdminPanel:Api:Tls):
   /// ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM.
   /// </summary>
   [Config("AdminPanel:Api:Tls")]
   public sealed class ApiTlsOptions
   {
       /// <summary>PEM клиентского серта adminpanel.</summary>
       [ConfigurationKeyName("client_cert")]
       public string? ClientCert { get; set; }

       /// <summary>PEM ключа клиентского серта.</summary>
       [ConfigurationKeyName("client_key")]
       public string? ClientKey { get; set; }

       /// <summary>PEM CA для проверки серверных сертов агентов.</summary>
       [ConfigurationKeyName("client_ca_pem")]
       public string? ClientCaPem { get; set; }
   }
   ```
3. `Program.cs`:
   - строку 24 (комментарий) дополнить:
     `// ADMINPANEL_API__ENDPOINTS__0 → AdminPanel:Api:Endpoints:0; ADMINPANEL_API__TLS__CLIENT_* → AdminPanel:Api:Tls:* (корень AdminPanel: сохраняется).`
   - после строки 29 (`Configure<AuthOptions>`) добавить:
     ```csharp
     builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection("AdminPanel:Api"));
     builder.Services.Configure<ApiTlsOptions>(builder.Configuration.GetSection("AdminPanel:Api:Tls"));
     ```
4. Изоляция env-тестов от параллельного запуска xUnit: `Provider.Load`
   перебирает **все** переменные процесса `ADMINPANEL_*`, поэтому отдельные
   индексы env-имён не являются изоляцией. В `AdminPanelEnvironmentSourceTests.cs`
   (в том же файле, без нового пути) объявить коллекцию с отключённой
   параллельностью и пометить ею класс:
   ```csharp
   [CollectionDefinition("AdminPanelEnvironment", DisableParallelization = true)]
   public sealed class AdminPanelEnvironmentCollection;

   [Collection("AdminPanelEnvironment")]
   public class AdminPanelEnvironmentSourceTests
   ```
   В `AdminPanelEnvironmentSourceTests.cs` добавить факт:
   ```csharp
   [Fact]
   public void Maps_ApiEndpointsArray()
   {
       Environment.SetEnvironmentVariable("ADMINPANEL_API__ENDPOINTS__0", "https://etcd-node-1:8080");
       try
       {
           var config = new ConfigurationBuilder().AddAdminPanelEnvironment().Build();
           config["AdminPanel:Api:Endpoints:0"].Should().Be("https://etcd-node-1:8080");
       }
       finally
       {
           Environment.SetEnvironmentVariable("ADMINPANEL_API__ENDPOINTS__0", null);
       }
   }
   ```
5. `ApiOptionsTests.cs` — пометить класс `[Collection("AdminPanelEnvironment")]`
   (та же непараллельная коллекция, что и `AdminPanelEnvironmentSourceTests`),
   использовать канонические имена `ADMINPANEL_API__ENDPOINTS__0`/`__1` и
   сохранить снятие переменных в `finally`:
   ```csharp
   using DataCluster.AdminPanel.Api.Configuration;
   using DataCluster.AdminPanel.Etcd;
   using Microsoft.Extensions.Configuration;

   namespace DataCluster.AdminPanel.UnitTests;

   [Collection("AdminPanelEnvironment")]
   public class ApiOptionsTests
   {
       [Fact]
       public void ApiAndTls_BindFromAdminPanelEnvironment()
       {
           var names = new[]
           {
               "ADMINPANEL_API__ENDPOINTS__0",
               "ADMINPANEL_API__ENDPOINTS__1",
               "ADMINPANEL_API__TLS__CLIENT_CERT",
               "ADMINPANEL_API__TLS__CLIENT_KEY",
               "ADMINPANEL_API__TLS__CLIENT_CA_PEM",
           };
           var values = new[]
           {
               "https://etcd-node-1:8080",
               "https://etcd-seed:8080",
               "CERT-PEM",
               "KEY-PEM",
               "CA-PEM",
           };
           for (var i = 0; i < names.Length; i++)
               Environment.SetEnvironmentVariable(names[i], values[i]);
           try
           {
               var config = new ConfigurationBuilder().AddAdminPanelEnvironment().Build();
               var api = config.GetSection("AdminPanel:Api").Get<ApiOptions>();
               var tls = config.GetSection("AdminPanel:Api:Tls").Get<ApiTlsOptions>();

               api!.Endpoints.Should().Equal("https://etcd-node-1:8080", "https://etcd-seed:8080");
               tls!.ClientCert.Should().Be("CERT-PEM");
               tls.ClientKey.Should().Be("KEY-PEM");
               tls.ClientCaPem.Should().Be("CA-PEM");
           }
           finally
           {
               foreach (var name in names)
                   Environment.SetEnvironmentVariable(name, null);
           }
       }
   }
   ```

**TDD-фазы:**
- Красная: после добавления `ApiOptionsTests.cs` (и до появления типов
  `ApiOptions`/`ApiTlsOptions`) проект `DataCluster.AdminPanel.UnitTests` не
  собирается целиком: `CS0246: Не удалось найти тип или имя пространства имён
  "ApiOptions"`; поэтому в красной фазе **ни один** тест проекта (включая
  `AdminPanelEnvironmentSourceTests.Maps_ApiEndpointsArray`) не запускается —
  `dotnet test ... --filter` падает на ошибке сборки проекта. Статус
  `Maps_ApiEndpointsArray` (зелёный, маппинг уже работает) проверяется только
  в зелёной фазе после добавления типов.
- Зелёная: после добавления типов и `Configure` — 98 passed / 0 failed / 0
  skipped (`AdminPanel.UnitTests`; +2 к 96), в т.ч. `Maps_ApiEndpointsArray`
  и `ApiOptionsTests.ApiAndTls_BindFromAdminPanelEnvironment`; `git diff --check`.
- `Microsoft.Extensions.Configuration.Binder` входит в
  `Microsoft.AspNetCore.App` shared framework, доступный тестовому проекту
  через транзитивную `FrameworkReference` проекта `DataCluster.AdminPanel.Api`;
  новые пакеты в `Directory.Packages.props` не добавляются.

**Критерий готовности/провала:** готово — `ApiOptions`/`ApiTlsOptions`
созданы, `Program` конфигурирует обе секции, тесты 98/0/0; провал — новый
ключ в `appsettings.json`/`Directory.Packages.props` или изменение
`AdminPanelEnvironmentSource.cs`.

### Задача 2 — mTLS-материал из env и удаление собственного серта из etcd-настроек

**Цель:** `WorkerTlsMaterial`/`WorkerTlsHandler`/`CertificateCheckService`
читают серт/ключ/CA только из env (`ApiTlsOptions`); панель перестаёт
читать `/workers/api_tls/clients/adminpanel` для mTLS; `OwnClient*` удалены
из `PanelSettings*`; `Program.cs` обновляет регистрацию handler’а.

**Файлы:**
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs`;
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs`;
- `src/DataCluster.AdminPanel.Api/Certs/CertificateCheckService.cs`;
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs`;
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsSnapshot.cs`;
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsParser.cs`;
- `src/DataCluster.AdminPanel.Api/Program.cs` (строки 48–52);
- тесты: `Workers/WorkerTlsHandlerTests.cs` (3→2), новый
  `Workers/WorkerTlsMaterialTests.cs` (+4), `Certs/CertificateCheckServiceTests.cs`
  (5→6), `Settings/PanelSettingsParserTests.cs` (3→3),
  `Settings/PanelSettingsRefresherTests.cs` (2→3),
  `Auth/AdminAuthenticatorTests.cs`, `Auth/AdminLoginServiceTests.cs`,
  `Https/PanelTlsLoaderTests.cs`, `Settings/PanelSettingsStoreTests.cs`
  (только аргументы `PanelSettingsSnapshot`), `Etcd/SnapshotRefresherTests.cs`
  (только helper `StubEtcdGateway.GetCalls`).
- интеграционные тесты — минимальная компиляционная адаптация под новые
  конструкторы (discovery-адаптация выполняется в задаче 4):
  `src/tests/DataCluster.AdminPanel.IntegrationTests/CertChecksIntegrationTests.cs`,
  `.../WorkerApiIntegrationTests.cs`.

**Не менять:** `EtcdSnapshot.cs`, `SnapshotBuilder.cs`, `WorkerEndpoint.cs`
(комментарий обновляется в задаче 4),
`PanelTlsLoader.cs`, `AdminAuthenticator.cs`, `AdminLoginService.cs`,
`PanelSettingsStore.cs` (кроме тестовых литералов), `Inspection/**`,
`Program.cs:24–46,53–133` (кроме указанных строк 48–52).

**Точный состав изменений:**

1. `WorkerTlsMaterial.cs` — заменить целиком (убрать `PanelSettingsStore`,
   `State`, `UpdatedUnix`, `Update`, `Sync`, `UpdateFrom`):
   ```csharp
   using System.Security.Cryptography;
   using System.Security.Cryptography.X509Certificates;
   using DataCluster.Shared.Tls;
   using Microsoft.Extensions.Logging;
   using Microsoft.Extensions.Options;

   namespace DataCluster.AdminPanel.Etcd.Workers;

   /// <summary>
   /// mTLS-материал панели из env контейнера (ADMINPANEL_API__TLS__CLIENT_CERT/KEY/
   /// CLIENT_CA_PEM; arch/adminpanel/01-architecture.md §6, §8): читается один раз
   /// при старте; перевыпуск — пересозданием контейнера (e-services). Ошибки — без
   /// секретов в логе.
   /// </summary>
   public sealed class WorkerTlsMaterial
   {
       public WorkerTlsMaterial(IOptions<ApiTlsOptions> options, ILogger<WorkerTlsMaterial> logger)
       {
           var value = options.Value;
           ServerCaPem = string.IsNullOrWhiteSpace(value.ClientCaPem) ? null : value.ClientCaPem;
           if (string.IsNullOrWhiteSpace(value.ClientCert) || string.IsNullOrWhiteSpace(value.ClientKey))
           {
               if (!string.IsNullOrWhiteSpace(value.ClientCert) || !string.IsNullOrWhiteSpace(value.ClientKey))
                   logger.LogWarning("ADMINPANEL_API__TLS__CLIENT_CERT/CLIENT_KEY is incomplete — mTLS client certificate is not used");
               return;
           }
           try
           {
               ClientCertificate = TlsMaterial.LoadPemPair(value.ClientCert, value.ClientKey);
           }
           catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
           {
               logger.LogWarning("ADMINPANEL_API__TLS__CLIENT_CERT/CLIENT_KEY is broken — mTLS client certificate is not used");
           }
       }

       /// <summary>Клиентский серт из env; null — нет/битый (mTLS-вызовы недоступны).</summary>
       public X509Certificate2? ClientCertificate { get; }

       /// <summary>CA из env для проверки серверных сертов; null — доверия нет.</summary>
       public string? ServerCaPem { get; }

   }
   ```
2. `WorkerTlsHandler.cs` — заменить целиком (убрать lease/`ISnapshotStore`/
   `updated_unix`; `BuildHandler` сохранить без изменения логики):
   ```csharp
   using System.Security.Cryptography;
   using System.Security.Cryptography.X509Certificates;
   using DataCluster.Shared.Tls;

   namespace DataCluster.AdminPanel.Etcd.Workers;

   /// <summary>
   /// mTLS-обработчик исходящих вызовов агентов EtcdNode
   /// (arch/adminpanel/01-architecture.md §6): клиентский серт и доверие серверу
   /// (client_ca_pem) — из WorkerTlsMaterial (env контейнера), без динамической
   /// пересборки. HTTP-фоллбека нет.
   /// </summary>
   public sealed class WorkerTlsHandler : HttpMessageHandler
   {
       private readonly HttpMessageInvoker _invoker;

       public WorkerTlsHandler(WorkerTlsMaterial material)
           => _invoker = new HttpMessageInvoker(
               BuildHandler(material.ClientCertificate, material.ServerCaPem), disposeHandler: true);

       protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
           => _invoker.SendAsync(request, ct);

       internal static SocketsHttpHandler BuildHandler(X509Certificate2? clientCertificate, string? serverCaPem)
       {
           var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
           if (clientCertificate is not null)
               handler.SslOptions.ClientCertificates = new X509CertificateCollection { clientCertificate };

           if (!string.IsNullOrWhiteSpace(serverCaPem))
           {
               try
               {
                   var ca = TlsMaterial.LoadPem(serverCaPem);
                   handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                       certificate is not null && TlsChain.ValidateChain(certificate, ca);
                   return handler;
               }
               catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
               {
                   // Битый client_ca_pem — явный отказ, не системное доверие.
               }
           }

           handler.SslOptions.RemoteCertificateValidationCallback = static (_, _, _, _) => false;
           return handler;
       }

       protected override void Dispose(bool disposing)
       {
           if (disposing)
               _invoker.Dispose();
           base.Dispose(disposing);
       }
   }
   ```
3. `Program.cs` строки 48–52 (заменить весь блок целиком, включая строку 48
   `builder.Services`; иначе при замене только 49–52 останется дубль
   `builder.Services`):
   ```csharp
   builder.Services
      .AddHttpClient(WorkerApiGateway.HttpClientName)
      .ConfigurePrimaryHttpMessageHandler(sp => new WorkerTlsHandler(
           sp.GetRequiredService<WorkerTlsMaterial>()));
   ```
   (остальные строки не менять; `AddSingleton<WorkerTlsMaterial>()` строка 37
   остаётся — DI сам передаст `IOptions<ApiTlsOptions>` и `ILogger`.)
4. `CertificateCheckService.cs`:
   - `using DataCluster.AdminPanel.Etcd.Workers;`; убрать
     `using DataCluster.AdminPanel.Etcd.Settings;`;
   - конструктор/первичные параметры:
     `public sealed class CertificateCheckService(ISnapshotStore store,
     WorkerTlsMaterial material, TimeProvider time)`; в `Check()`:
     `var caPem = material.ServerCaPem; var hasOwn = material.ClientCertificate is not null;`
     передать `caPem`/`hasOwn` в `CheckOne` вместо `snapshot?.ServerClientCaPem`/
     `settings`;
   - `CheckOne(..., bool isOwn, bool hasOwnClientCert)`: условие
     `if (isOwn && !hasOwnClientCert) return new CertCheck(name, false,
     "own client certificate is missing in env", isServer, isOwn);`; проверки
     цепочки — по `caPem` (env). Комментарий класса: свой серт — из env
     (`WorkerTlsMaterial`), публичные серты — из снапшота.
5. `PanelSettingsSnapshot.cs`:
   ```csharp
   public sealed record PanelSettingsSnapshot(
       string? Network,
       string? PasswordHash,
       string? PanelCertPem,
       string? PanelKeyPem)
   {
       public bool PasswordHashValid => PasswordHasher.IsCanonical(PasswordHash);
       public bool NetworkValid => !string.IsNullOrWhiteSpace(Network);
   }
   ```
6. `PanelSettingsParser.cs`: `Parse(Kv? network, Kv? passwordHash, Kv? panelCert,
   Kv? panelKey)` (4 аргумента); удалить блок разбора `ownClient` (строки
   28–61) и неиспользуемые `using System.Text.Json;`,
   `using DataCluster.Shared.Tls;`, `using DataCluster.AdminPanel.Etcd.Parsing;`;
   возвращать `(new PanelSettingsSnapshot(Plain(network), Plain(passwordHash),
   Plain(panelCert), Plain(panelKey)), errors)` с пустым `errors`.
   Комментарий: `/settings/docker/network`, `/settings/adminpanel/auth/passwordHash`,
   `/settings/adminpanel/tls/{cert,key}`; собственный клиентский серт — из env
   (`WorkerTlsMaterial`), здесь не читается.
7. `PanelSettingsRefresher.cs`: удалить `OwnClientKey` (строка 26),
   `var own = await ReadAsync(...)` (строка 58), `own.Error` из списка ошибок
   (строка 59); `PanelSettingsParser.Parse(network.Value, hash.Value,
   cert.Value, key.Value)` (строка 67). Комментарий: 4 ключа; прежний снапшот
   при отказе сохраняется.
8. Обновить литералы `new PanelSettingsSnapshot(...)` в
   `AdminAuthenticatorTests.cs:22,33,34` (оставить первые 4 аргумента),
   `AdminLoginServiceTests.cs:13`, `PanelTlsLoaderTests.cs:19,32,47,53`,
   `PanelSettingsStoreTests.cs:13,23`.
   В `Etcd/SnapshotRefresherTests.cs` в `StubEtcdGateway` (строки 171–194)
   добавить `public List<string> GetCalls { get; } = [];` и в `GetAsync`
   записывать `GetCalls.Add(key);` до проверки `FailAll/FailEndpoint` и
   возврата результата; остальные методы/сценарии стаба не менять.
9. Тесты:
   Добавляемые using-директивы: `WorkerTlsHandlerTests.cs` — добавить
   `using Microsoft.Extensions.Logging.Abstractions;`,
   `using Microsoft.Extensions.Options;`, убрать ставший неиспользуемым
   `using DataCluster.AdminPanel.Etcd.Settings;`;
   новый `WorkerTlsMaterialTests.cs` — `using System.Security.Cryptography.X509Certificates;`,
   `using DataCluster.AdminPanel.Etcd;`,
   `using DataCluster.AdminPanel.Etcd.Workers;`,
   `using Microsoft.Extensions.Logging.Abstractions;`,
   `using Microsoft.Extensions.Options;`;
   `CertificateCheckServiceTests.cs` — добавить
   `using DataCluster.AdminPanel.Etcd.Workers;`,
   `using Microsoft.Extensions.Logging.Abstractions;`,
   `using Microsoft.Extensions.Options;`, убрать
   `using DataCluster.AdminPanel.Etcd.Settings;`;
   `PanelSettingsRefresherTests.cs` — уже содержит нужные
   `Microsoft.Extensions.Logging.Abstractions`/`Options`/`DataCluster.AdminPanel.Etcd`;
   `AdminAuthenticatorTests.cs`/`AdminLoginServiceTests.cs`/`PanelTlsLoaderTests.cs`/
   `PanelSettingsStoreTests.cs` — без новых using.
   - `WorkerTlsHandlerTests.cs`: убрать `MaterialWith` через
     `PanelSettingsStore`; добавить
     ```csharp
     private static WorkerTlsMaterial Material(string? certPem, string? keyPem, string? caPem)
         => new(Options.Create(new ApiTlsOptions
             {
                 ClientCert = certPem, ClientKey = keyPem, ClientCaPem = caPem,
             }),
             NullLogger<WorkerTlsMaterial>.Instance);
     ```
     Факт 1 `Applies_ClientCert_And_ServerCa`: `var material = Material(certPem,
     keyPem, caPem); using var handler = WorkerTlsHandler.BuildHandler(
     material.ClientCertificate, material.ServerCaPem);` — те же проверки.
     Факт 2 `MissingClientCert_NoHttpFallback_AndCaCallbackRejects` — без
     изменений. Факт 3 `UpdatedMaterial_ChangesClientCertificate` — удалить
     (материал из env неизменяем при жизни процесса).
   - новый `WorkerTlsMaterialTests.cs` (4 факта):
     1. `ReadsClientCertificateAndServerCaFromOptions` — `TestPki.GenerateCa` +
        `TestPki.Issue(..., "adminpanel", TestPki.ClientAuth)`; материал от
        `Options.Create(new ApiTlsOptions { ClientCert=..., ClientKey=...,
        ClientCaPem=caPem })`; `ClientCertificate!.Thumbprint` равен отпечатку
        выданного серта (сравнить с `X509Certificate2.CreateFromPem(certPem).Thumbprint`),
        `ServerCaPem.Should().Be(caPem)`.
     2. `MissingKey_YieldsNullCertificate` — `ClientCert=certPem, ClientKey=null,
        ClientCaPem=caPem` → `ClientCertificate.Should().BeNull()`,
        `ServerCaPem.Should().Be(caPem)`.
     3. `BrokenPair_YieldsNullCertificate_DoesNotThrow` — `ClientCert="CERT"`,
        `ClientKey="KEY"` → конструктор не бросает, `ClientCertificate` null.
     4. `MissingCa_YieldsNullServerCa` — валидная пара + `ClientCaPem=" "` →
        `ServerCaPem.Should().BeNull()`, `ClientCertificate.Should().NotBeNull()`.
   - `CertificateCheckServiceTests.cs`: изменить сигнатуру helper на
     `Make(IReadOnlyList<WorkerCertEntry> certs, string? caPem, string? ownCertPem = null,
     string? ownKeyPem = null)` (nullable `caPem` обязателен: `MissingEnvCa_IsRed`
     вызывает `caPem: null`; иначе `CS8625` при `Nullable=enable`/
     `TreatWarningsAsErrors=true`) и строит `WorkerTlsMaterial` из
     `Options.Create(new ApiTlsOptions { ClientCert = ownCertPem, ClientKey =
     ownKeyPem, ClientCaPem = caPem })` (+`NullLogger<WorkerTlsMaterial>.Instance`)
     и `new CertificateCheckService(store, material, new FixedTimeProvider { Utc = ... })`;
     в `store.Current` **не** задавать `ServerClientCaPem` (CA должен браться из
     env-материала). `ValidServerAndClient_AreGreen`, `NoEku_IsRed`,
     `WrongChain_IsRed`, `Expired_IsRed` передают `OwnSettings` → ownCert/ownKey
     (вместо `PanelSettingsStore`); `Missing_ClientCert_IsRed` — перед вызовом
     `Make` добавить
     `var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);`
     и вызвать
     `Make([Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)], caPem)`
     без ownCert/ownKey (красный из-за env-материала, причина содержит `"env"`);
     новый факт 6. `MissingEnvCa_IsRed` — в тесте выпустить
     `var (caPem, caKeyPem) = TestPki.GenerateCa(); var (serverPem, serverKey) =
     TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth); var
     (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel",
     TestPki.ClientAuth);` и вызвать
     `Make([Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem,
     clientKey)], caPem: null, ownCertPem: clientPem, ownKeyPem: clientKey)` →
     `etcdnode`/`adminpanel` красные (`c.Valid == false`), причина содержит
     `"client CA"`.
   - `PanelSettingsParserTests.cs`: тест 1 переименовать в
     `Parses_PanelTls_And_Auth` (4 аргумента `Parse`: network, hash, panelPem,
     panelKey; без own JSON; проверки Network/PasswordHashValid/PanelCertPem/
     PanelKeyPem, `errors.Should().BeEmpty()`); тест 2 заменить на
     `InvalidHash_FlagsFalse_OtherKeysKept` (network="net", hash="$sha256$bad",
     валидные panelPem/panelKey → `NetworkValid true`, `PasswordHashValid false`,
     `PanelCertPem`/`PanelKeyPem` сохранены, errors пуст); тест 3
     `MissingNetworkAndHash_FailClosedFlags` — `Parse(null, null, null, null)`.
   - `PanelSettingsRefresherTests.cs`: в сиде убрать
     `/workers/api_tls/clients/adminpanel`; добавить в сид валидные
     `/settings/adminpanel/tls/cert` и `/settings/adminpanel/tls/key`
     (`TestPki.SelfSigned("panel")`); в первом тесте вместо
     `OwnClientMaterialValid` проверить `PanelCertPem`/`PanelKeyPem` равны
     сиду; остальное без изменений. Добавить 3-й факт
     `DoesNotReadOwnClientKey_FromEtcd`: сид `network`/валидный `hash`/
     `panel cert`/`panel key` (без own key); `RefreshOnceAsync` → `IsSuccess`
     true, `store.Current!.Network == "net"`; проверка
     `gateway.GetCalls.Should().NotContain("/workers/api_tls/clients/adminpanel")`.
     На базе этот факт красный (старый refresher читает own key), после шага 7
     зелёный.
10. Минимальная адаптация существующих интеграционных тестов (чтобы
    решение собиралось и интеграция проходила до задачи 4):
    - `CertChecksIntegrationTests.cs`: `material = new WorkerTlsMaterial(
      Options.Create(new ApiTlsOptions { ClientCert = fixture.ClientCertPem,
      ClientKey = fixture.ClientKeyPem, ClientCaPem = fixture.CaPem }),
      NullLogger<WorkerTlsMaterial>.Instance);` `new CertificateCheckService(store,
      material, TimeProvider.System)`; существующий сценарий с удалением
      `/workers/api_tls/clients/adminpanel` и повторными `RefreshOnceAsync`
      оставить (снапшот теряет cert-метаданные adminpanel → adminpanel красный,
      etcdnode зелёный); `SnapshotRefresher` и `PanelSettingsRefresher` пока со
      старыми сигнатурами (до задачи 4).
    - `WorkerApiIntegrationTests.cs`: `material = new WorkerTlsMaterial(
      Options.Create(new ApiTlsOptions { ClientCert = fixture.ClientCertPem,
      ClientKey = fixture.ClientKeyPem, ClientCaPem = fixture.CaPem }),
      NullLogger<WorkerTlsMaterial>.Instance);` `new WorkerTlsHandler(material)`;
      `wrongMaterial = new WorkerTlsMaterial(Options.Create(new ApiTlsOptions
      { ClientCert = otherCert, ClientKey = otherClientKey, ClientCaPem =
      fixture.CaPem }), NullLogger<WorkerTlsMaterial>.Instance);`
      `new WorkerTlsHandler(wrongMaterial)`; `WorkerApiGateway` пока оставить
      со старым `ISnapshotStore` (снапшот читает `/etcd/api/` до задачи 4);
      остальной сценарий не менять.

**TDD-фазы:**
- Красная: после правки тестов под новые сигнатуры (или до неё — новые
  `WorkerTlsMaterialTests`/`CertificateCheckServiceTests` не компилируются:
  `CS1729: "WorkerTlsMaterial" не содержит конструктор, принимающий 2
  аргумента` / отсутствует `ServerCaPem`; `CertificateCheckService` — 3
  аргумента с `PanelSettingsStore` не подходит); новый факт
  `PanelSettingsRefresherTests.DoesNotReadOwnClientKey_FromEtcd` на базе
  падает на `GetCalls` (содержит own key). Запуск `dotnet test
  src/tests/DataCluster.AdminPanel.UnitTests/... --filter
  "WorkerTlsMaterialTests|CertificateCheckServiceTests|WorkerTlsHandlerTests|PanelSettingsRefresherTests"`
  — красный (сборка/ожидаемые ошибки).
- Зелёная: после шагов 1–10 — 103 passed / 0 failed / 0 skipped
  (`AdminPanel.UnitTests`, +5 к 98); `grep -rn 'OwnClient' src/DataCluster.AdminPanel.Api
  src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd` — пусто;
  `grep -rn 'new WorkerTlsHandler(' src/` — только `Program.cs:50` и тесты
  с одним аргументом; `git diff --check`.

**Критерий готовности/провала:** готово — все шаги выполнены, 103/0/0;
провал — остались `OwnClient*`/`OwnClientMaterialValid` в production,
`PanelSettingsRefresher` всё ещё читает `/workers/api_tls/clients/adminpanel`,
или `WorkerTlsHandler` зависит от `ISnapshotStore`.

### Задача 3 — discovery: хранилище, парсер ответа, опрос раз в 5 с (может идти параллельно с задачей 2)

**Цель:** создать самостоятельные типы discovery (`DiscoveryStore`,
`DiscoveryResponseParser`, `DiscoveryPoller`) и их юнит-тесты (22 факта);
в задаче не подключать их к `Program`/потребителям (это задача 4).

**Файлы:**
- создать `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryStore.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryResponseParser.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryPoller.cs`;
- создать тесты:
  `src/tests/DataCluster.AdminPanel.UnitTests/Discovery/DiscoveryStoreTests.cs` (2),
  `.../Discovery/DiscoveryResponseParserTests.cs` (5),
  `.../Discovery/DiscoveryPollerTests.cs` (15).
  Usings новых тестов: `DiscoveryStoreTests.cs` — `DataCluster.AdminPanel.Core`,
  `DataCluster.AdminPanel.Etcd.Discovery`; `DiscoveryResponseParserTests.cs` —
  `DataCluster.AdminPanel.Core`, `DataCluster.AdminPanel.Etcd.Discovery`;
  `DiscoveryPollerTests.cs` — полный список в п. 4 ниже.

**Не менять:** `Program.cs`, `WorkerApiGateway.cs`, `WorkerHealthPoller.cs`,
`SnapshotRefresher.cs`, `WorkerEndpointsParser.cs` (удаляется в задаче 4),
другие production-файлы, `csproj` (SDK сам включает новые файлы).

**Точный состав изменений:**

1. `Discovery/DiscoveryStore.cs`:
   ```csharp
   using DataCluster.AdminPanel.Core;

   namespace DataCluster.AdminPanel.Etcd.Discovery;

   /// <summary>Последний полученный список discovery; замена атомарная, читатели не блокируются.</summary>
   public interface IDiscoveryStore
   {
       /// <summary>До первого успеха/после успешного [] — пустой список (не null).</summary>
       IReadOnlyList<WorkerEndpoint> Current { get; }

       /// <summary>Атомарная замена ссылки; писатель один — DiscoveryPoller.</summary>
       void Replace(IReadOnlyList<WorkerEndpoint> endpoints);
   }

   /// <summary>Volatile-реализация: читатели не блокируются, Current никогда не null.</summary>
   public sealed class DiscoveryStore : IDiscoveryStore
   {
       private volatile IReadOnlyList<WorkerEndpoint> _current = [];

       public IReadOnlyList<WorkerEndpoint> Current => _current;

       public void Replace(IReadOnlyList<WorkerEndpoint> endpoints) => _current = endpoints;
   }
   ```
   `DiscoveryStoreTests` (2 факта): `Initial_IsEmpty` (`Current.Should().BeEmpty()`);
   `Replace_ReturnsLatestList` (зафиксированный контракт: `Replace` хранит
   переданный список без копирования — как `_current = endpoints` в сниппете
   выше; вызывающий не мутирует список после `Replace`. Тест: сначала
   `Current.Should().BeEmpty()`, после `Replace([n1])` и затем `Replace([n2])`
   `Current` равен `[n2]` и не содержит `n1` (сравнение по элементам и
   ссылке на последний список); вопрос о копировании/мутации не проверяется).
2. `Discovery/DiscoveryResponseParser.cs` — код по §3.3:
   ```csharp
   using System.Text.Json;
   using DataCluster.AdminPanel.Core;

   namespace DataCluster.AdminPanel.Etcd.Discovery;

   public sealed record DiscoveryParseResult(IReadOnlyList<WorkerEndpoint> Endpoints, int Skipped);

   /// <summary>
   /// Толерантный разбор ответа GET /api/discovery/nodes
   /// (arch/adminpanel/02-etcd-contract.md §5): JSON-массив объектов;
   /// обязательны url (абсолютный https с хостом) и instance (непустая строка);
   /// since_unix → 0, cert_thumbprint → null при отсутствии/неверном типе;
   /// невалидные элементы пропускаются. null — тело не JSON-массив/битый JSON.
   /// </summary>
   public static class DiscoveryResponseParser
   {
       public static DiscoveryParseResult? Parse(string? body)
       {
           if (string.IsNullOrWhiteSpace(body))
               return null;
           JsonDocument doc;
           try
           {
               doc = JsonDocument.Parse(body);
           }
           catch (JsonException)
           {
               return null;
           }

           using (doc)
           {
               if (doc.RootElement.ValueKind != JsonValueKind.Array)
                   return null;
               var endpoints = new List<WorkerEndpoint>();
               var skipped = 0;
               foreach (var element in doc.RootElement.EnumerateArray())
               {
                   if (element.ValueKind != JsonValueKind.Object
                       || !element.TryGetProperty("url", out var urlElement)
                       || urlElement.ValueKind != JsonValueKind.String
                       || urlElement.GetString() is not { } rawUrl
                       || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsedUrl)
                       || parsedUrl.Scheme != Uri.UriSchemeHttps
                       || string.IsNullOrEmpty(parsedUrl.Host)
                       || !element.TryGetProperty("instance", out var instanceElement)
                       || instanceElement.ValueKind != JsonValueKind.String
                       || string.IsNullOrWhiteSpace(instanceElement.GetString()))
                   {
                       skipped++;
                       continue;
                   }

                   var sinceUnix = element.TryGetProperty("since_unix", out var sinceElement)
                       && sinceElement.ValueKind == JsonValueKind.Number
                       && sinceElement.TryGetInt64(out var unix)
                       ? unix
                       : 0;
                   var thumbprint = element.TryGetProperty("cert_thumbprint", out var thumbElement)
                       && thumbElement.ValueKind == JsonValueKind.String
                       ? thumbElement.GetString()
                       : null;
                   endpoints.Add(new WorkerEndpoint(
                       instanceElement.GetString()!, rawUrl, sinceUnix, thumbprint));
               }

               return new DiscoveryParseResult(endpoints, skipped);
           }
       }
   }
   ```
   `DiscoveryResponseParserTests` (5 фактов):
   1. `ParsesValidArray_PreservesOrder` — два валидных элемента (с
      `since_unix`/`cert_thumbprint`), порядок ответа сохраняется, `Skipped == 0`.
   2. `OptionalFields_Defaulted` — только `url`+`instance` → `SinceUnix == 0`,
      `CertThumbprint == null`.
   3. `InvalidElements_Skipped` — массив: `url`的相对/http/без хоста, без
      `instance`, пустой/whitespace `instance`, не объект, лишние поля у
      валидного → валидный сохранён, `Skipped` равен числу пропущенных.
   4. `NonArray_ReturnsNull` — `{}`, `"text"`, `123`, `null`-литерал JSON,
      пустая/whitespace строка → `null`.
   5. `BrokenJson_ReturnsNull` — `"{not-json"` → `null`.
3. `Discovery/DiscoveryPoller.cs` — по §3.2:
   ```csharp
   using System.Net;
   using System.Net.Http;
   using DataCluster.AdminPanel.Core;
   using DataCluster.AdminPanel.Etcd.Workers;
   using DataCluster.Shared.Core;
   using Microsoft.Extensions.Hosting;
   using Microsoft.Extensions.Logging;
   using Microsoft.Extensions.Options;

   namespace DataCluster.AdminPanel.Etcd.Discovery;

   /// <summary>
   /// Опрос discovery раз в 5 с (arch/adminpanel/02-etcd-contract.md §5): кандидаты —
   /// URL последнего списка, затем входные точки env; 200 с JSON-массивом заменяет
   /// список целиком (включая []); при отказе всех — последний список сохраняется.
   /// </summary>
   public sealed class DiscoveryPoller(
       IOptions<ApiOptions> apiOptions,
       IOptions<WorkerApiOptions> workerOptions,
       IHttpClientFactory factory,
       IDiscoveryStore store,
       ILogger<DiscoveryPoller> logger) : BackgroundService
   {
       public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

       private bool _failing;

       protected override async Task ExecuteAsync(CancellationToken stoppingToken)
       {
           using var timer = new PeriodicTimer(Interval);
           do
           {
               await PollOnceAsync(stoppingToken);
           }
           while (await timer.WaitForNextTickAsync(stoppingToken));
       }

       /// <summary>Ядро одного тика — публично для unit/integration-тестов.</summary>
       public async Task<Result> PollOnceAsync(CancellationToken ct)
       {
           var entryPoints = ValidUrls(apiOptions.Value.Endpoints);
           var known = ValidUrls([.. store.Current.Select(e => e.Url)]);
           var candidates = known.Concat(entryPoints)
               .Distinct(StringComparer.Ordinal)
               .ToArray();
           if (candidates.Length == 0)
           {
               WarnFailure("AdminPanel:Api:Endpoints is not set or invalid");
               return Result.Failed(new InvalidOperationException("AdminPanel:Api:Endpoints is not set or invalid"));
           }

           using var client = factory.CreateClient(WorkerApiGateway.HttpClientName);
           var seconds = workerOptions.Value.TimeoutSec;
           if (seconds > 0)
               client.Timeout = TimeSpan.FromSeconds(seconds);

           var lastError = "no candidates";
           foreach (var candidate in candidates)
           {
               ct.ThrowIfCancellationRequested();
               try
               {
                   var uri = new Uri(new Uri(candidate), "/api/discovery/nodes");
                   using var response = await client.GetAsync(uri, ct);
                   if (response.StatusCode != HttpStatusCode.OK)
                   {
                       lastError = $"HTTP {(int)response.StatusCode}";
                       continue;
                   }
                   var parsed = DiscoveryResponseParser.Parse(
                       await response.Content.ReadAsStringAsync(ct));
                   if (parsed is null)
                   {
                       lastError = "discovery response is not a JSON array";
                       continue;
                   }

                   store.Replace(parsed.Endpoints);
                   if (_failing)
                   {
                       _failing = false;
                       logger.LogInformation("discovery poll recovered ({Count} endpoints)", parsed.Endpoints.Count);
                   }
                   return Result.Success();
               }
               catch (HttpRequestException)
               {
                   lastError = "transport error";
               }
               catch (TaskCanceledException) when (!ct.IsCancellationRequested)
               {
                   lastError = "request timeout";
               }
           }

           WarnFailure(lastError);
           return Result.Failed(new InvalidOperationException("discovery poll failed: " + lastError));
       }

       private void WarnFailure(string reason)
       {
           if (_failing)
               return;
           _failing = true;
           logger.LogWarning(
               "discovery poll failed — last known list kept ({Count} endpoints): {Reason}",
               store.Current.Count, reason);
       }

       private static string[] ValidUrls(IEnumerable<string> values)
           => [.. values.Where(static raw =>
               Uri.TryCreate(raw, UriKind.Absolute, out var uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && !string.IsNullOrEmpty(uri.Host))];
   }
   ```
   Внимание: `Result` — `DataCluster.Shared.Core.Result` (не `Result<T>`);
   `Result.Failed(Exception)`/`Result.Success()` существуют (см.
   `PanelSettingsRefresher.cs:51,73`). `ct.ThrowIfCancellationRequested()` —
   отмена пробрасывается.
4. `DiscoveryPollerTests.cs` (15 фактов; usings: `System.Net`, `System.Net.Http`,
   `DataCluster.AdminPanel.Core`, `DataCluster.AdminPanel.Etcd`,
   `DataCluster.AdminPanel.Etcd.Discovery`, `DataCluster.AdminPanel.Etcd.Workers`,
   `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options`;
   stub `HttpMessageHandler` маршрутизирует по `request.RequestUri!.Host`/URL,
   возвращает заданные статус/тело или бросает
   `HttpRequestException`/`TaskCanceledException`; `ApiOptions`,
   `WorkerApiOptions` через `Options.Create`, `DiscoveryStore`,
   `NullLogger<DiscoveryPoller>`):
   1. `PollOnce_EntryPointAnswer_StoresParsedList` — одна входная точка
      `https://entry-1:8080`; handler возвращает `200` с массивом двух
      валидных элементов; результат успешен, `store.Current` равен этим двум
      элементам в порядке ответа; запрошен `GET https://entry-1:8080/api/discovery/nodes`.
   2. `PollOnce_EntryPointFailover_SecondAnswers` — входные точки
      `[https://dead-1:8080, https://live-2:8080]`; для `dead-1` handler бросает
      `HttpRequestException`; `live-2` отдаёт `200` с одним элементом; успех,
      оба хоста вызваны по одному разу, store содержит элемент.
   3. `PollOnce_Non200_NextCandidate` — первый `503`, второй `200` → успех
      со списком второго; (если только один `503`) отдельно в тесте 5.
   4. `PollOnce_KnownListAnswer_UsesLastKnownBeforeEntryPoints` — store уже
      содержит `[n1]` с URL `https://known-1:8080`; входная точка
      `https://entry-1:8080`; handler отвечает `200` только для `known-1`,
      для `entry-1` — `500`; успех, вызван только `known-1`, `entry-1` не
      вызывался; store обновлён ответом.
   5. `PollOnce_AllFail_KeepsLastList` — store `[n1]` с `https://known-1:8080`;
      входная точка `https://entry-1:8080`; handler для обоих возвращает
      `503`/ошибку; результат failed; `store.Current` остался прежним `[n1]`.
   6. `PollOnce_KnownListDead_FallsBackToEntryPoints` — store `[n1]` с
      `https://known-1:8080` (handler для known бросает `HttpRequestException`),
      входная точка `https://entry-1:8080` отвечает `200` с новым списком `[n2]`;
      успех, `store.Current == [n2]`, оба хоста вызваны.
   7. `PollOnce_EmptyArray_ReplacesListWithEmpty` — store `[n1]`; entry
      отвечает `200` `"[]"`; результат успешен, `store.Current.Should().BeEmpty()`.
   8. `PollOnce_MalformedBody_KeepsLastList` — store `[n1]`; known/entry
      отвечают `200` `"{not-json"` и `"{}"` → failed, `store.Current` прежний.
   9. `PollOnce_InvalidElementsSkipped_ValidKept` — `200` массив с одним
      невалидным (`{"url":"http://bad:8080","instance":"x"}`) и одним валидным
      → успех, store содержит только валидный.
   10. `PollOnce_InvalidEntryPointScheme_SkippedAndFailsWhenOnlyInvalid` — входная
       точка `http://bad:8080`/`not-a-url`; handler не вызывался; результат
       failed; store прежний; (и в паре с валидной `https://good:8080` —
       вызывается только good — можно во втором assert того же факта).
   11. `PollOnce_NoEntryPoints_FailsAndKeepsLastList` — `ApiOptions.Endpoints = []`,
       store пуст → failed, handler не вызывался; повторный вызов не бросает,
       список пуст (лог warning один раз — опционально проверить через
       `Microsoft.Extensions.Logging` test logger или не проверять; главное —
       результат/список).
   12. `Interval_IsFiveSeconds` — `DiscoveryPoller.Interval.Should().Be(TimeSpan.FromSeconds(5))`.
   13. `PollOnce_NonOk2xx_IsFailure_NextCandidate` — кандидат 1 отвечает `202`
       с валидным JSON-массивом
       `[{"url":"https://a:8080","instance":"a","since_unix":1}]`, кандидат 2
       — `200` с массивом
       `[{"url":"https://b:8080","instance":"b","since_unix":2}]`; результат
       успешен, `store.Current == [new WorkerEndpoint("b","https://b:8080",2)]`,
       оба вызваны по одному разу (код `!IsSuccessStatusCode` ошибочно принял
       бы `a` с первого кандидата). Дополнительно в том же факте: один
       кандидат отвечает `201` с валидным массивом `a` → результат failed,
       `store.Current` — прежний список (не заменяется на `a`).
   14. `PollOnce_Timeout_TriesNextCandidate` — кандидат 1 бросает
       `TaskCanceledException("timeout")` при неотменённом `ct`, кандидат 2
       отвечает `200` с валидным массивом → success, `store.Current` обновлён,
       оба хоста вызваны по одному разу.
   15. `PollOnce_Cancelled_ThrowsAndKeepsStore` — `store` засеян `[n1]`
       (`https://known-1:8080`), `using var cts = new CancellationTokenSource();
       cts.Cancel();` вызов `PollOnceAsync(cts.Token)` бросает
       `OperationCanceledException` (включая производный `TaskCanceledException`),
       `handler.Calls.Should().BeEmpty()`, `store.Current` остался `[n1]`.
   (Тесты 2/3/11 не спят; `PollOnceAsync(CancellationToken.None)`; никаких
   фиксированных задержек.)

**TDD-фазы:**
- Красная: тесты написаны до production-типов → сборка
  `DataCluster.AdminPanel.UnitTests` падает `CS0246` (типы
  `DiscoveryStore`/`DiscoveryResponseParser`/`DiscoveryPoller` не найдены);
  после добавления только сигнатур/заглушек без логики — тесты 1–11 и 13–15 падают
  на утверждениях (`Expected result.IsSuccess to be True`, `store.Current`
  пуст/прежний), `Interval_IsFiveSeconds` проходит после появления константы.
- Зелёная: после реализации — 125 passed / 0 failed / 0 skipped
  (`AdminPanel.UnitTests`, +22 к 103); `git diff --check`; в
  `DiscoveryPoller.cs` нет `Thread.Sleep`/`Task.Delay`/`PeriodicTimer` кроме
  одного `Interval`.

**Критерий готовности/провала:** готово — три типа + 22 факта зелёные;
провал — фиксированный sleep/иной интервал, секреты/URL в логах, `null`
`Current`, или задача трогает `Program`/потребителей (это задача 4).

### Задача 4 — потребители discovery, DI-регистрации, удаление `/etcd/api/*`-читателя и `WorkerEndpointsParser`

**Цель:** переключить `WorkerApiGateway`, `WorkerHealthPoller`,
`SnapshotRefresher` на `IDiscoveryStore`; убрать чтение `/etcd/api/` и
парсер; обновить `Program.cs` (DI discovery) и все существующие unit- и
integration-тесты (чтобы дерево оставалось собираемым и интеграция
проходила).

**Файлы:**
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs`;
- `src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs` (комментарий);
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerHealthPoller.cs`;
- `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs`;
- `src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs` (только комментарий);
- удалить `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs`;
- `src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs`;
- `src/DataCluster.AdminPanel.Api/Program.cs` (строки 33–37, 56–61, using);
- тесты: `Workers/WorkerApiGatewayTests.cs`, `Workers/WorkerHealthPollerTests.cs`,
  `Etcd/SnapshotRefresherTests.cs`, удалить
  `Parsing/WorkerEndpointsParserTests.cs`;
- интеграционные тесты (только адаптация существующих, без новых фактов):
  `WorkerApiIntegrationTests.cs`, `CertChecksIntegrationTests.cs`,
  `EtcdSnapshotIntegrationTests.cs`.

**Не менять:** пути вызовов в `WorkerApiGateway`/`EtcdConfigCommands`/
`WorkerCommands` (этап 11), `EtcdOptions`/`AdminPanel:Etcd`, `Program.cs`
кроме указанных строк, `FakeEtcdNodeAgent.cs` (меняется в задаче 5),
`EtcdContainerFixture.cs`.

**Точный состав изменений:**

1. `WorkerApiGateway.cs`:
   - `using DataCluster.AdminPanel.Etcd.Discovery;`
   - конструктор строки 15–18: последний параметр `IDiscoveryStore discovery`
     вместо `ISnapshotStore store`;
   - `OrderedEndpoints()` строки 88–89:
     `=> [.. discovery.Current.OrderBy(e => e.InstanceId, StringComparer.Ordinal)];`
   - комментарий класса: URL — последний список discovery (а не lease-ключи
     `/etcd/api/*`); failover/401-403/503 без изменений.
2. `IWorkerApiGateway.cs`: комментарии строк 6–8 — «Нет живых endpoints
   последнего списка discovery / конкретного instance / агент отверг mTLS
   (401/403) — 503-ветка панели…».
3. `WorkerHealthPoller.cs`: `using DataCluster.AdminPanel.Etcd.Discovery;`;
   конструктор: первый параметр `IDiscoveryStore discovery` вместо
   `ISnapshotStore store`; `RunOnceAsync` строка 41:
   `var endpoints = discovery.Current.Where(e => TryUri(e.Url, out _)).ToArray();`.
   Комментарий класса — «опрос /healthz агентов EtcdNode по последнему списку
   discovery».
4. `SnapshotRefresher.cs`:
   - `using DataCluster.AdminPanel.Etcd.Discovery;`;
   - конструктор строки 21–28: после `IEtcdNodeHealthStore healthStore`
     добавить `IDiscoveryStore discovery,`;
   - после `var now = time.GetUtcNow();` (строка 73) захватить
     `var discovered = discovery.Current;`;
   - удалить строку 90 (`apiTask`), строку 100 (`var api = await apiTask;`),
     строку 116 (`("/etcd/api/", api.Value)` в `reads`), строку 171
     (`apiParsed`), строку 195 (`parseErrors.AddRange(apiParsed.Errors);`);
   - в условии отказа тика (строки 107–108) удалить `|| !api.IsSuccess`,
     оставив остальные проверки:
     `if (!config.IsSuccess || !nodes.IsSuccess || !snapshots.IsSuccess ||
     !serverCert.IsSuccess || !clients.IsSuccess || !services.IsSuccess)`;
     без этого после удаления переменной `api` файл не собирается (`CS0103`);
   - в ветке `TickUnchanged` (строки 154–159) заменить тело `refreshed` на:
     ```csharp
     var refreshed = lastApplied with
     {
         BuiltAtUtc = now,
         EtcdStatus = etcd,
         WorkerEndpoints = discovered,
         WorkerHealth = LiveHealth(discovered, healthStore.Current),
     };
     ```
   - в `SnapshotBuilder.Build` (строки 199–209) заменить `apiParsed.Endpoints`
     и `LiveHealth(apiParsed.Endpoints, ...)` на `discovered` и
     `LiveHealth(discovered, healthStore.Current)`;
   - `FailTick` не менять (сохраняет прежние поля; `snapshot.WorkerEndpoints`
     из прошлого успешного тика; discovery-хранилище продолжает использоваться
     gateway/health независимо);
   - `RememberTick`/`TickUnchanged` алгоритм не менять (теперь 6 префиксов
     в `reads`, без `/etcd/api/`).
5. `WorkerEndpoint.cs` (строки 3–5): заменить комментарий на
   «Элемент последнего списка discovery (`GET /api/discovery/nodes`,
   arch/adminpanel/02-etcd-contract.md §4); CertThumbprint — sha256 серта на
   грани инстанса; null — старая версия не пишет.»; сам record и сигнатуры не
   менять.
6. Удалить `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs`
   (больше нет ссылок; проверить `grep -rn 'WorkerEndpointsParser' src/` —
   пусто).
7. `WorkerApiUnreachableRule.cs`: комментарий строки 3 и строки Message/Hint
   (строки 20, 23) заменить на «EtcdNode API unreachable: discovery list is
   empty — contour membership mutations return 503; data reads are unaffected»
   / «no live EtcdNode API endpoints in discovery list — all entry points
   unanswered»; `Kind`, `Id` (`worker-api-unreachable:etcdnode`), severity,
   target, remedy — без изменений.
8. `Program.cs`: в using добавить `using DataCluster.AdminPanel.Etcd.Discovery;`;
   после `EtcdNodeHealthStore`/`IEtcdNodeHealthStore` (строки 35–36) добавить:
   ```csharp
   builder.Services.AddSingleton<DiscoveryStore>();
   builder.Services.AddSingleton<IDiscoveryStore>(sp => sp.GetRequiredService<DiscoveryStore>());
   builder.Services.AddSingleton<DiscoveryPoller>();
   builder.Services.AddHostedService(sp => sp.GetRequiredService<DiscoveryPoller>());
   ```
   (если удобнее — регистрации `DiscoveryPoller` после `WorkerHealthPoller`
   строки 60–61; порядок не важен, кроме наличия обеих регистраций).
9. `WorkerApiGatewayTests.cs`: добавить
   `using DataCluster.AdminPanel.Etcd.Discovery;` (вместо
   `using DataCluster.AdminPanel.Etcd;`), удалить упоминания `EtcdSnapshot`/
   `ISnapshotStore`; заменить `SettableStore` на `DiscoveryStore`:
   ```csharp
   var discovery = new DiscoveryStore();
   discovery.Replace([.. endpoints]);
   return (new WorkerApiGateway(Options.Create(new WorkerApiOptions()), factory, discovery), handler);
   ```
   убрать `using DataCluster.AdminPanel.Etcd;`/`EtcdSnapshot`; 6 фактов без
   изменения сценариев/ожиданий (URL-пути `/api/restart`/`/api/config`
   оставить — этап 11).
10. `WorkerHealthPollerTests.cs`: добавить
    `using DataCluster.AdminPanel.Etcd.Discovery;`; `Make` создаёт
    `DiscoveryStore` с переданными `WorkerEndpoint[]`; тесты 1–2 сидят
    endpoints в `DiscoveryStore`, не в снапшот.
11. `SnapshotRefresherTests.cs`: добавить
    `using DataCluster.AdminPanel.Etcd.Discovery;`;
    - во всех 5 фактах конструктор дополняется `DiscoveryStore` одним из
      параметров после `EtcdNodeHealthStore`; в тестах 1/5 `DiscoveryStore`
      засевается `WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1)`
      (и health как было); в тестах 2/3/4 — пустой `DiscoveryStore`;
    - из `StubEtcdGateway` сидов убрать `/etcd/api/etcd-node-1` (строки 28,
      132); проверка `snapshot.WorkerEndpoints` строка 48 остаётся;
    - новый 6-й факт `DiscoveryListChange_IsAppliedOnUnchangedTick`:
      сид etcd `{"/etcd/config": "{\"nodes\":1}"}`; `discovery.Replace([n1])`
      (`n1 = new WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1)`);
      `healthStore.Replace([Healthy n1, Unreachable gone])`; первый
      `RefreshOnceAsync` → `WorkerEndpoints == [n1]`;
      затем `discovery.Replace([n2])` (`n2 = new WorkerEndpoint("etcd-node-2",
      "https://etcd-node-2:8080", 2)`); `healthStore.Replace([Unreachable n1,
      Healthy n2])`; второй `RefreshOnceAsync` при тех же etcd-данных →
      `IsSuccess true`, `store.Current.WorkerEndpoints == [n2]`,
      `WorkerHealth` содержит n2 и не содержит n1. (На базе/без правки
      `TickUnchanged` этот тест красный: `WorkerEndpoints` остаётся `[n1]`.)
    - удалить `Parsing/WorkerEndpointsParserTests.cs` (−4 факта).
12. Интеграционные тесты (адаптация до зелёного; Fake не трогать). Добавить
    `using DataCluster.AdminPanel.Etcd.Discovery;` в
    `EtcdSnapshotIntegrationTests.cs`, `CertChecksIntegrationTests.cs`,
    `WorkerApiIntegrationTests.cs` (остальные нужные using — `Options`,
    `NullLogger`, `DependencyInjection` — в них уже есть):
    - `EtcdSnapshotIntegrationTests.cs`: создать `var discovery = new
      DiscoveryStore(); discovery.Replace([new WorkerEndpoint("etcd-node-1",
      "https://etcd-node-1:8080", 1)]);`; передать `discovery` в
      `SnapshotRefresher` (после `new EtcdNodeHealthStore()`); проверки
      `WorkerEndpoints` (строка 31) остаются; убрать зависимость от
      `/etcd/api/*` (fixture-ключ может остаться сидом etcd, но
      `SnapshotRefresher` его не читает).
    - `CertChecksIntegrationTests.cs`: построить
      `var material = new WorkerTlsMaterial(Options.Create(new ApiTlsOptions
      { ClientCert = fixture.ClientCertPem, ClientKey = fixture.ClientKeyPem,
      ClientCaPem = fixture.CaPem }), NullLogger<WorkerTlsMaterial>.Instance);`
      и `new CertificateCheckService(store, material, TimeProvider.System)`;
      в `SnapshotRefresher` передать `new DiscoveryStore()` (пустой);
      первый `service.Check()` — все проверки `Valid`. Второй этап:
      удалить из теста `await fixture.DeleteKeyAsync("/workers/api_tls/clients/adminpanel", ...)`
      и повторные `RefreshOnceAsync`; вместо них создать
      `var withoutOwn = new WorkerTlsMaterial(Options.Create(new ApiTlsOptions
      { ClientCaPem = fixture.CaPem }), NullLogger<WorkerTlsMaterial>.Instance);`
      и `var redService = new CertificateCheckService(store, withoutOwn,
      TimeProvider.System);` → `redService.Check()` содержит `adminpanel` с
      `!Valid` (причина `"own client certificate is missing in env"`) и
      `etcdnode` с `Valid`. Fixture/снапшот не менять.
    - `WorkerApiIntegrationTests.cs`: `settings`/`settingsRefresher` остаются
      (без own key чтения — сид fixture не мешает); `var discovery = new
      DiscoveryStore(); discovery.Replace([new WorkerEndpoint("etcd-node-1",
      agent.Url, 1759330000)]);` (URL агента — фактический динамический);
      `SnapshotRefresher(..., new EtcdNodeHealthStore(), discovery, ...)`;
      `var material = new WorkerTlsMaterial(Options.Create(new ApiTlsOptions {
      ClientCert = fixture.ClientCertPem, ClientKey = fixture.ClientKeyPem,
      ClientCaPem = fixture.CaPem }), NullLogger<WorkerTlsMaterial>.Instance);`
      `new WorkerTlsHandler(material)`; `new WorkerApiGateway(...,
      discovery)`; для негативного mTLS-сценария: `var (otherCa, otherKey) =
      TestPki.GenerateCa(); var (otherCert, otherClientKey) =
      TestPki.Issue(otherCa, otherKey, "adminpanel", TestPki.ClientAuth);
      var wrongMaterial = new WorkerTlsMaterial(Options.Create(new
      ApiTlsOptions { ClientCert = otherCert, ClientKey = otherClientKey,
      ClientCaPem = fixture.CaPem }), NullLogger<WorkerTlsMaterial>.Instance);`
      `new WorkerTlsHandler(wrongMaterial)`; `wrongGateway(..., discovery)`;
      в конце вместо `await fixture.DeleteKeyAsync("/etcd/api/etcd-node-1", ...)`
      выполнить `discovery.Replace([]);`, **оставить** вызов
      `(await snapshotRefresher.RefreshOnceAsync(...)).IsSuccess.Should().BeTrue();`
      и только после него проверять `store.Current!.Alerts.Should().Contain(a =>
      a.Id == "worker-api-unreachable:etcdnode")`; остальные assert’ы
      (202/200/503) сохранить. Тест переименовать в
      `PanelCallsAgent_WithOwnClientCertFromEnv_AndReturns503_WhenDiscoveryEmpty`
      (счётчик не меняется).

**TDD-фазы:**
- Красная: новый факт `DiscoveryListChange_IsAppliedOnUnchangedTick` после
  переноса его в тесты (до правки `SnapshotRefresher`) не компилируется с
  новым конструктором/полем (`CS1729`/`CS1503`); если сначала добавить
  перегрузку/стаб без изменения поведения — тест падает на
  `WorkerEndpoints` (`Expected ... to be [n2]`, фактически `[n1]`). Удаление
  `WorkerEndpointsParserTests` фиксирует снятие KV-пути.
- Зелёная: после шагов 1–12 — `DataCluster.AdminPanel.UnitTests` 122 passed
  / 0 failed / 0 skipped (−3 к 125); сборка решения Release — 0 ошибок/0
  предупреждений; существующая интеграционная серия AdminPanel 7/0/0
  (после адаптации). `grep -rn 'WorkerEndpointsParser' src/` — пусто;
  `grep -rn '"/etcd/api/"' src/DataCluster.AdminPanel.Api
  src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd` — пусто
  (в тестах/фикстуре может остаться сид); `grep -rn 'new WorkerTlsHandler'
  src/` — один аргумент; `git diff --check`.

**Критерий готовности/провала:** готово — потребители и DI переключены,
122/0/0 unit, 7/0/0 integration (существующие), парсер удалён; провал —
остались чтения `/etcd/api/` в production, `Program` не регистрирует
discovery, или существующая интеграция не компилируется/падает.

### Задача 5 — живые интеграционные тесты discovery на реальном HTTPS

**Цель:** расширить `FakeEtcdNodeAgent` открытым `GET /api/discovery/nodes`
и добавить 2 интеграционных факта, проверяющих реальный HTTPS-опрос с
env CA, failover по входным точкам и сохранение последнего списка при
отказе; интеграция AdminPanel 7 → 9.

**Файлы:**
- `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs`;
- создать
  `src/tests/DataCluster.AdminPanel.IntegrationTests/DiscoveryIntegrationTests.cs`.

**Не менять:** `EtcdContainerFixture.cs`, `TestPki.cs`, другие интеграционные
тесты, production-код.

**Точный состав изменений:**

1. `FakeEtcdNodeAgent.cs`:
   - в `State` добавить `public int DiscoveryStatus = StatusCodes.Status200OK;`
     `public string DiscoveryBody = "[]";` `public int DiscoveryCalls;`;
   - свойства:
     ```csharp
     public int DiscoveryStatusCode
     {
         get => _state.DiscoveryStatus;
         set => _state.DiscoveryStatus = value;
     }

     public string DiscoveryBody
     {
         get => _state.DiscoveryBody;
         set => _state.DiscoveryBody = value;
     }

     public int DiscoveryCalls => _state.DiscoveryCalls;
     ```
   - маршрут (открытая зона, без проверки клиентского серта; Kestrel-
     подтверждение клиентского серта остаётся `AllowCertificate`):
     ```csharp
     app.MapGet("/api/discovery/nodes", (HttpContext context) =>
     {
         Interlocked.Increment(ref state.DiscoveryCalls);
         return Results.Text(state.DiscoveryBody, "application/json",
             System.Text.Encoding.UTF8, state.DiscoveryStatus);
     });
     ```
   - `Interlocked.Increment(ref state.DiscoveryCalls)` требует поле класса
     (или `int` в `State`); допустимо `state.DiscoveryCalls++` без
     параллельных запросов в тестах — использовать `Interlocked` для
     корректности.
2. `DiscoveryIntegrationTests.cs` (2 факта; usings: `System.Net.Http`,
   `System.Text.Json`, `DataCluster.AdminPanel.Core`,
   `DataCluster.AdminPanel.Etcd`, `DataCluster.AdminPanel.Etcd.Discovery`,
   `DataCluster.AdminPanel.Etcd.Workers`,
   `Microsoft.Extensions.DependencyInjection`,
   `Microsoft.Extensions.Logging.Abstractions`,
   `Microsoft.Extensions.Options`; `TestPki.GenerateCa`/`Issue`,
   `NullLogger`, `ServiceCollection` + `AddHttpClient(WorkerApiGateway.HttpClientName)
   .ConfigurePrimaryHttpMessageHandler(() => new WorkerTlsHandler(material))`,
   `await using var provider = services.BuildServiceProvider();`):
   - helper `Material(caPem, certPem=null, keyPem=null)` создаёт
     `new WorkerTlsMaterial(Options.Create(new ApiTlsOptions { ClientCaPem =
     caPem, ClientCert = certPem, ClientKey = keyPem }),
     NullLogger<WorkerTlsMaterial>.Instance)`;
   - helper `Poller(endpoints, store, material, provider)` создаёт
     `new DiscoveryPoller(Options.Create(new ApiOptions { Endpoints =
     endpoints }), Options.Create(new WorkerApiOptions()),
     provider.GetRequiredService<IHttpClientFactory>(), store,
     NullLogger<DiscoveryPoller>.Instance)`.
   - Тест 1 `Poller_RealHttps_FailoverEntryPoints_StoresDiscoveryList`:
     `var (caPem, caKeyPem) = TestPki.GenerateCa(); var (serverPem,
     serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode",
     TestPki.ServerAuth, "localhost"); var (clientPem, clientKey) =
     TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);`
     запустить `await using var first = await FakeEtcdNodeAgent.StartAsync(
     serverPem, serverKey, caPem); await using var second = await
     FakeEtcdNodeAgent.StartAsync(serverPem, serverKey, caPem);`
     `first.DiscoveryStatusCode = 503; second.DiscoveryStatusCode = 200;
     second.DiscoveryBody = JsonSerializer.Serialize(new[] { new { url =
     "https://etcd-node-1:8080", instance = "etcd-node-1", since_unix =
     100L } });` (либо `Results` JSON; `using System.Text.Json;`).
     `var store = new DiscoveryStore();` `var material = Material(caPem,
     clientPem, clientKey);` построить provider/poller с endpoints
     `[first.Url, second.Url]`; `var result = await poller.PollOnceAsync(
     TestContext.Current.CancellationToken);` `result.IsSuccess.Should()
     .BeTrue(); store.Current.Should().ContainSingle().Which.Should().Be(new
     WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 100));`
     `second.DiscoveryCalls.Should().Be(1);` (первый `first` вернул 503 —
     failover случился; можно также `first.DiscoveryCalls.Should().Be(1)`).
     Это проверяет реальный Kestrel HTTPS с CA из env `ApiTlsOptions` и
     передачу клиентского серта (сервер `FakeEtcdNodeAgent` принимает
     AllowCertificate; discovery открыт).
   - Тест 2 `Poller_RealHttps_KeepsLastList_WhenAllEndpointsFail`:
     те же генерации; один агент `agent` с `DiscoveryStatusCode = 200` и
     `DiscoveryBody = JsonSerializer.Serialize(new[] { new { url = agent.Url,
     instance = "etcd-node-1", since_unix = 1L } })` (URL ответа — фактический
     динамический `agent.Url`; так последующий опрос идёт на известный URL);
     store пуст; material = `Material(caPem)` (CA из env, без клиентского
     серта — discovery открыт); poller endpoints `[agent.Url]`; первый
     `PollOnceAsync` → success, `store.Current` содержит `agent.Url`;
     затем `agent.DiscoveryStatusCode = 503;` второй `PollOnceAsync` →
     `IsSuccess false`, `store.Current` остался прежним (`agent.Url`);
     `agent.DiscoveryCalls.Should().Be(2);` (known-list URL и entry point —
     один и тот же URL, дубликат пропускается `Distinct`, поэтому 2 вызова:
     первый успешный тик + второй тик). Затем `agent.DiscoveryStatusCode =
     200; agent.DiscoveryBody = JsonSerializer.Serialize(new[] { new {
     url = agent.Url, instance = "etcd-node-1", since_unix = 2L } });`
     третий `PollOnceAsync` → success, `store.Current` содержит
     `WorkerEndpoint("etcd-node-1", agent.Url, 2)`. (Никаких sleep; сетевые
     вызовы к localhost.)

**TDD-фазы:**
- Красная: после добавления тестов, но **до** маршрута в
  `FakeEtcdNodeAgent` — тест 1 падает: `result.IsSuccess` false (`HTTP 404`
  на `/api/discovery/nodes`, `store.Current` пуст); тест 2 — первый poll
  падает. Затем добавляется маршрут; тесты зелёные.
- Зелёная: `DataCluster.AdminPanel.IntegrationTests` — 9 passed / 0 failed /
  0 skipped (7 старых + 2 новых); `git diff --check`; `EtcdContainerFixture`
  и существующие 7 тестов не изменены (кроме адаптации задачи 4).

**Критерий готовности/провала:** готово — оба теста зелёные на реальном
Kestrel HTTPS; провал — тест использует `HttpClientHandler` с отключённой
проверкой серта вместо `WorkerTlsHandler`, спит фиксированное время или
меняет fixture/другие тесты.

### Задача 6 — сквозная сверка, гейты и зачистка

**Цель:** выполнить все гейты §6 на свежем Release, зафиксировать
артефакты/телеметрию/зачистку, убедиться в границах диффа; код не менять
(кроме точечных правок, если гейт выявит ошибку исполнения — с отдельным
разбором). Отчёт исполнителя — `stage-10/task-6-report.md` (по указанию
лида; план/ревью не редактировать). Если ревью попросит правку плана —
правит автор плана; исполнитель задачи 6 не меняет план.

**Файлы:** только отчёт `docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-6-report.md`
(плюс логи в `/tmp/datacluster-stage10-checks/`; в репозиторий не коммитить).

**Шаги:** выполнить §6 (границы диффа, grep-гейты канона/кода, Release-
сборка, все юнит-серии `--no-build`, `E2ePrepare`, интеграционные серии
`AdminPanel.IntegrationTests` и регрессия `EtcdNode.IntegrationTests`,
телеметрия/зачистка, проверка бюджетов/скипов/секретов/TODO). Любой
провал — разбор по логам без перезапуска упавшего теста без анализа
(TESTS.md §5); о нестабильном тесте — отдельный пункт плана лидом
(субагент-автор плана вносит) и доклад.

**Критерий готовности/провала:** готово — все ожидаемые счётчики и `EXIT=0`,
границы 44 пути, зачистка без остатков, отчёт полон; провал — любой
несовпавший счётчик/`EXIT!=0` без зафиксированной причины.

## 6. Проверки (гейты)

Этап кодовый (AdminPanel, трек B). Гейт: Release-сборка → юнит-серии
`--no-build` → `E2ePrepare` (три образа) → интеграционные серии
`--no-build` (AdminPanel и регрессия EtcdNode). Сборка и тесты — всегда
двумя отдельными командами; env-префикс при самой команде (не `export`);
длинные прогоны — в фоне, полный вывод в файл (`cmd > лог 2>&1`), анализ из
файла; таймауты ожиданий ≤ 30 с; бюджеты не менять.

Каталог артефактов: `/tmp/datacluster-stage10-checks`:
```
mkdir -p /tmp/datacluster-stage10-checks/docker-config
ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage10-checks/docker-config/cli-plugins
```
Env-префикс (литерально при каждой команде):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

1. **Границы диффа:**
   `git diff --name-status 64ca91d -- arch/ src/ deploy/ docker/` — ровно
   44 пути (2 `arch/` + 19 production `src/` + 18 unit-тестов `src/tests/` +
   5 integration-тестов `src/tests/`):
   - `arch/adminpanel/01-architecture.md` (M);
   - `arch/adminpanel/02-etcd-contract.md` (M);
   - `src/DataCluster.AdminPanel.Etcd/ApiOptions.cs` (A);
   - `src/DataCluster.AdminPanel.Etcd/ApiTlsOptions.cs` (A);
   - `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryStore.cs` (A);
   - `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryResponseParser.cs` (A);
   - `src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryPoller.cs` (A);
   - `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/Workers/WorkerHealthPoller.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsSnapshot.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsParser.cs` (M);
   - `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs` (D);
   - `src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs` (M);
   - `src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs` (M, только комментарий);
   - `src/DataCluster.AdminPanel.Api/Program.cs` (M);
   - `src/DataCluster.AdminPanel.Api/Certs/CertificateCheckService.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Program/ApiOptionsTests.cs` (A);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerApiGatewayTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerHealthPollerTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerTlsHandlerTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerTlsMaterialTests.cs` (A);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsParserTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsRefresherTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Certs/CertificateCheckServiceTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Auth/AdminAuthenticatorTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Auth/AdminLoginServiceTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Https/PanelTlsLoaderTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsStoreTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Discovery/DiscoveryStoreTests.cs` (A);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Discovery/DiscoveryResponseParserTests.cs` (A);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Discovery/DiscoveryPollerTests.cs` (A);
   - `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/WorkerEndpointsParserTests.cs` (D);
   - `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs` (M);
   - `src/tests/DataCluster.AdminPanel.IntegrationTests/CertChecksIntegrationTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdSnapshotIntegrationTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs` (M);
   - `src/tests/DataCluster.AdminPanel.IntegrationTests/DiscoveryIntegrationTests.cs` (A).
   В `deploy/`/`docker/` — пусто. Чужие области:
   `git diff --name-only 64ca91d -- src/DataCluster.EtcdNode.* src/DataCluster.StartupPanel.* src/DataCluster.Shared.* src/DataCluster.AdminPanel.Core/EtcdSnapshot.cs src/DataCluster.AdminPanel.Etcd/SnapshotBuilder.cs src/DataCluster.AdminPanel.Etcd/SnapshotStore.cs src/DataCluster.AdminPanel.Etcd/EtcdOptions.cs src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiOptions.cs src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs src/DataCluster.AdminPanel.Api/appsettings.json src/DataCluster.AdminPanel.Api/Https src/DataCluster.AdminPanel.Api/Auth src/DataCluster.AdminPanel.Api/Inspection src/DataCluster.AdminPanel.Api/Operations src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsStore.cs src/DataCluster.AdminPanel.Etcd/EtcdHealthCheck.cs src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs src/tests/DataCluster.AdminPanel.IntegrationTests/HttpsIntegrationTests.cs src/tests/DataCluster.AdminPanel.IntegrationTests/AuthIntegrationTests.cs src/tests/DataCluster.AdminPanel.IntegrationTests/ApiGuardIntegrationTests.cs src/tests/DataCluster.AdminPanel.IntegrationTests/HealthzIntegrationTests.cs deploy docker frontend`
   — пусто. Документы этапа: `git diff --name-status 64ca91d -- docs/superpowers/2026-12-20-etcd-gateway/stage-10` — только `stage-10/plan.md`, `stage-10/review.md` и отчёты задач (`task-*.md`), плюс чужой untracked `src/.idea/` не трогать. `git diff --check` — пусто.
2. **Grep-гейты канона/кода:**
   - `grep -n 'интервал опроса фиксирован' arch/adminpanel/02-etcd-contract.md`
     — 1; `grep -n 'невалидные элементы' arch/adminpanel/02-etcd-contract.md`
     — ≥1;
     `grep -n 'читаются из env один раз при старте' arch/adminpanel/01-architecture.md`
     — 1; `grep -n 'AdminPanel:Api:Tls' arch/adminpanel/01-architecture.md`
     — ≥1; `grep -n 'вопрос 8\.1\|вопрос 8\.2' arch/adminpanel/01-architecture.md arch/adminpanel/02-etcd-contract.md`
     — пусто;
   - `grep -rn 'WorkerEndpointsParser' src/` — пусто;
     `grep -rn 'OwnClient' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd`
     — пусто;
     `grep -rn '"/etcd/api/"' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd`
     — пусто;
     `grep -rn 'new WorkerTlsHandler(' src/` — только
     `Program.cs` и тесты с одним аргументом (нет второго `ISnapshotStore`);
     `grep -n 'TimeSpan.FromSeconds(5)' src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryPoller.cs`
     — 1; `grep -rn 'Thread.Sleep\|Task.Delay' src/DataCluster.AdminPanel.*` —
     пусто;
     `grep -n 'Configure<ApiOptions>\|Configure<ApiTlsOptions>\|AddHostedService(sp => sp.GetRequiredService<DiscoveryPoller>)'
     src/DataCluster.AdminPanel.Api/Program.cs` — все 3;
     `grep -n 'ServerCaPem\|ClientCertificate' src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs`
     — используются из `WorkerTlsMaterial`; `grep -n 'ISnapshotStore'
     src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs` — пусто;
   - `grep -n 'ADMINPANEL_API__TLS__CLIENT_CERT\|ADMINPANEL_API__TLS__CLIENT_KEY\|ADMINPANEL_API__TLS__CLIENT_CA_PEM'
     arch/adminpanel/01-architecture.md` — все три; `git diff 64ca91d --
     arch/` — только 2 файла.
3. **Release-сборка:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage10-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-build-release.log
   ```
   — `Сборка успешно завершена`, 0 ошибок, 0 предупреждений, `EXIT=0`.
   При недоступности `api.nuget.org` — допустимо
   `-p:RestoreConfigFile=/tmp/datacluster-stage10-checks/NuGet.offline.config -p:NuGetAudit=false`
   (файлы репозитория не меняются; факт обхода — в отчёт).
4. **Юнит-серии** (отдельными командами, `--no-build`, после сборки; для
   каждой — свой лог и `EXIT=$?`; env-префикс — литерально перед `dotnet`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log
   ```
   Ожидаемые счётчики: Shared.Etcd 126, EtcdNode 511, Shared.Core 70,
   Shared.Docker 82, Shared.Metrics 28, AdminPanel **122**, StartupPanel 111.
   В каждом логе ровно одна строка
   `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` с
   `N = 126/511/70/82/28/122/111`, `Failed: 0`, `Skipped: 0`, `EXIT=0`;
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage10-checks/gate-unit-*.log`
   — ровно 7 строк `Passed!` с этими числами; строк `Failed!`/иных чисел нет.
5. **`DataCluster.E2ePrepare` (три образа):**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage10-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-e2eprepare.log
   ```
   — три образа `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`,
   `datacluster/adminpanel:dev`, строки `[PHASE]` с таймингом, `EXIT=0`.
   Известный инфраструктурный обход этапа 7: при отказе записи в
   `~/.nuget/packages` подготовить кэш пакетов в
   `/tmp/datacluster-stage10-checks/nuget-packages` (например, копированием
   из `/tmp/datacluster-stage7-checks/nuget-packages`, если есть) и добавить
   `NUGET_PACKAGES=/tmp/datacluster-stage10-checks/nuget-packages` к команде;
   версии пакетов/файлы репозитория не менять, факт обхода и точную
   команду отразить в отчёте (как в этапе 7).
6. **Интеграционные серии** (по очереди; после каждой — дождаться финальной
   строки, снять телеметрию и зачистить; следующая — только после чистой
   предыдущей):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-integration-adminpanel.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-integration-etcdnode.log
   ```
   Ожидается:
   - AdminPanel.IntegrationTests: одна строка
     `Passed! - Failed: 0, Passed: 9, Skipped: 0, Total: 9`, `EXIT=0`;
     фикстуры пишут артефакты в `/tmp/datacluster-adminpanel-it-*` до
     удаления; после серии `docker ps -a`/`docker network ls`/`docker volume ls`
     — нет контейнеров/сетей/именованных томов прогона (чужие не трогать);
   - EtcdNode.IntegrationTests (регрессия): `Passed! - Failed: 0, Passed: 93,
     Skipped: 0, Total: 93`, `EXIT=0`; артефакты `/tmp/datacluster-etcd*`,
     зачистка own-only, телеметрия до удаления;
   - `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage10-checks/gate-integration-*.log`
     — ровно по одной `Passed!` строке с 9 и 93.
   Любой `Failed!`/`Skipped > 0` — провал гейта; повторный прогон упавшего
   теста только после анализа логов и формулировки причин (AGENTS.md,
   TESTS.md §5); о нестабильном тесте — отдельный пункт плана (вносит не
   автор кода/плана), доклад лиду.
7. **Зачистка/наблюдения:** после каждой серии — финальная строка и
   own-only зачистка; упавший сценарий сохраняет собственные контейнеры/
   тома/сети для разбора и телеметрию; ручной `docker rm -f`/prune — только
   страховочный гейт после анализа, чужие объекты не трогать. Логи тестов
   не обрезать (`tail`/`head` не использовать для потери вывода).
8. **Бюджеты/скипы/секреты/TODO:**
   - `git diff 64ca91d -- src/DataCluster.AdminPanel.Api/appsettings.json src/DataCluster.AdminPanel.Etcd/EtcdOptions.cs src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiOptions.cs src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs` — пусто; новых численных бюджетов нет (5 с — канон `02` §5; HTTP-таймаут discovery — существующий `TimeoutSec` 10 с; etcd gateway — существующий `RequestTimeoutSeconds` 2 с);
   - в логах всех серий `Skipped: 0`, `Failed: 0`, `EXIT=0`, одна строка `Passed!` на лог; `grep -rn 'TODO\|FIXME' <(git diff 64ca91d -- src)` — пусто (или `git diff 64ca91d -- src | grep -nE '^\+.*(TODO|FIXME)'` — пусто);
   - логирование секретов: в `WorkerTlsMaterial` только фиксированные warning-сообщения без PEM; в `DiscoveryPoller` — фиксированные причины без PEM/URL с креды; в `Program`/`CertificateCheckService` — без cert/key; `grep -n 'LogWarning\|LogInformation' src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryPoller.cs` — шаблоны без `{Cert}`/`{Key}`/`{Pem}`.
   - `git diff --check` — пусто.
9. **Ревью:** план принят до правок; после правок — ревью diff; любая
   правка после апрува аннулирует его.

## 7. Риски и непроверенное

1. **Привязка env с подчёркиваниями.** `ADMINPANEL_API__TLS__CLIENT_CA_PEM`
   после `AdminPanelEnvironmentSource` даёт ключ
   `AdminPanel:api:tls:client_ca_pem`; без `[ConfigurationKeyName]` binder не
   свяжет его с `ClientCaPem` → серт/CA были бы пустыми при валидном env.
   Митигация: атрибуты в `ApiTlsOptions`, тест `ApiOptionsTests`
   (`AddAdminPanelEnvironment` → `Get<ApiTlsOptions>`), живой тест задачи 5 с
   CA из `ApiTlsOptions`. Обнаружение — красный `ApiOptionsTests`/живой тест
   discovery с 401/отказом TLS. Если binder в тестовом проекте недоступен —
   см. оговорку в задаче 1 (не менять зависимости).
2. **Опрос discovery и долгий failover.** Каждый кандидат ограничен
   существующим таймаутом `WorkerApiOptions.TimeoutSec` (10 с); при мёртвом
   кандидате («чёрная дыра») тик может идти дольше 5 с, `PeriodicTimer`
   пропустит/схлопнет тик и следующий опрос начнётся после завершения
   предыдущего. Новых таймаутов не вводим (бюджеты не менять без
   согласования). Митигация: последовательный перебор с ранним выходом на
   первом `200`, последний список сохраняется, gateway/health работают по
   последнему списку независимо от тика. Обнаружение — unit-тесты poller
   (без sleep), интеграционный тест с 503; при реальном «долгом» прогоне —
   `[PHASE]`/логи, не перезапуск.
3. **Клиентский серт/CA из env нельзя обновить на лету.** Перевыпуск
   серта применяется только пересозданием контейнера панели лидером
   (`e-services`, этап 7); если этап 7 не пересоздаст контейнер — панель
   останется со старым сертом до ручного пересоздания. Канон задачи 0
   фиксирует это явно; обнаружение — лог/401 на новом серте, тест этапа 13.
   Не является дефектом этапа 10.
4. **Удаление `ServerClientCaPem` из доверия mTLS/проверки сертов.**
   `EtcdSnapshot.ServerClientCaPem` ещё заполняется из etcd
   `/workers/api_tls/etcdnode` (до этапа 11), но больше не используется для
   `WorkerTlsHandler`/`CertificateCheckService`; если где-то остался старый
   потребитель — тесты `CertificateCheckServiceTests` (снапшот без CA, CA из
   env) и `WorkerTlsHandlerTests` это поймают. Проверка: grep `ServerClientCaPem`
   в production — только `SnapshotRefresher`/`SnapshotBuilder`/`EtcdSnapshot`
   (заполнение/модель) и DTO-тест; `CertificateCheckService`/`WorkerTlsHandler`
   — нет.
5. **Необновлённые тесты/фикстуры.** Перенос `PanelSettingsSnapshot` на 4
   поля и `WorkerApiGateway`/`WorkerHealthPoller`/`SnapshotRefresher` на
   `IDiscoveryStore` ломает компиляцию ряда тестов; задача 2 и 4 включают
   обновление всех литералов/конструкторов, задача 4 — всех
   integration-тестов; счётчики не должны «поплыть». Обнаружение —
   Release-сборка 0/0 и счётчики §3.5; расхождение состава тестов — дефект
   плана/исполнения, не подгонка.
6. **Интеграционные тесты и фикстура этапа 12.** AdminPanel
   `IntegrationTests` по-прежнему сидят etcd без аутентификации и читают
   доменные ключи напрямую (этап 11) — это не ломает тесты этапа 10 после
   адаптации. `FakeEtcdNodeAgent` остаётся со старыми маршрутами
   `/api/restart`/`/api/config`/`PUT /api/etcd/config` (этап 11 переведёт
   панель на `/api/admin-panel/*` и добавит новые маршруты fake-агента).
   Риск: интеграционный тест discovery может быть чувствителен к
   сертификату без SAN/127.0.0.1 — `WorkerTlsHandler.BuildHandler` проверяет
   только цепочку (`TlsChain.ValidateChain`), не hostname; `TestPki.Issue`
   уже добавляет в SAN `commonName`, переданные dnsNames и
   `IPAddress.Loopback` (`TestPki.cs:33–38`), а Kestrel URL заменяет
   `0.0.0.0` на `127.0.0.1`; `TestPki.cs` не меняется.
7. **Пустой discovery на старте/при `[]`.** До первого успешного опроса
   `IDiscoveryStore.Current` пуст, поэтому `SnapshotRefresher` может
   опубликовать снапшот с пустыми `WorkerEndpoints` и алертом
   `worker-api-unreachable`, пока discovery не ответит (штатное поведение
   «список пуст»). После ответа `[]` от живого агента список становится
   пустым (канон §5) — алерт/503 до появления узлов. Не считать это
   дефектом; тесты проверяют сохранение последнего списка только при
   сбое/невалидном ответе, а не при валидном `[]`.
8. **Секреты в логах.** Возможна утечка PEM через исключение
   `TlsMaterial.LoadPemPair`/`LoadPem`; в `WorkerTlsMaterial`/`WorkerTlsHandler`
   сообщения фиксированные без `e.Message`/значений; `DiscoveryPoller` не
   логирует тела/URL с потенциальными секретами. Обнаружение — grep §6 п.8,
   ревью; тест `BrokenPair_YieldsNullCertificate_DoesNotThrow` без лога
   секретов (дополнительно можно проверить capture-логгером).
9. **Откат.** Необратимых шагов (миграций данных, удаления ключей etcd,
   изменения форматов ключей/ответов discovery) нет: этап меняет источник
   адресов/TLS панели и добавляет клиентский опрос; `git revert` коммитов
   задач возвращает прежнее чтение etcd. Сетевые/данные etcd не
   мигрируются; ранее созданные контейнеры панели без новых env после
   отката работают по-старому (этап 7 уже инжектирует env; отсутствие env в
   старых тестах → fail-closed по канону, не порча данных).
10. **Счётчики тестов.** Ожидается 122 unit / 9 integration; арифметика по
    файлам — §3.5. Отклонение без изменения состава — разбор (возможно,
    неверный подсчёт `[Theory]`/дубль файла), не подгонка чисел; отчёт
    задачи 6 фиксирует фактические строки `Passed!`.
11. **Непроверенное в этапе 10:** реальный живой контур из контейнеров
    EtcdNode и обновление списка при смерти/появлении агентов (lease TTL
    15 с) — этап 13; реальный приём env от `e-services`/seed (этап 7 уже
    покрыт своими тестами) — этап 13; `/api/admin-panel/keys`/`cluster/*` —
    этап 11; поведение при перевыпуске клиентского серта с пересозданием
    контейнера — этап 13. В этапе 10 проверяется реальный HTTPS discovery
    на in-process fake-агенте (Kestrel, динамический порт, серт из TestPki)
    и юнитами — без поднятия всего контура.

## 8. Открытые вопросы

Открытых вопросов нет. Принятые планом решения (все следуют спеке/канону):

- интервал discovery — фиксированные 5 с, без новой опции конфигурации
  (канон `02` §5: «раз в 5 с»; новых численных бюджетов не вводим);
- HTTP-таймаут discovery — существующий `WorkerApiOptions.TimeoutSec`
  (10 с), без нового ключа;
- discovery-запрос идёт через тот же mTLS-клиент (`"workers"`), но endpoint
  открыт: клиентский серт передаётся при наличии, CA — из env; при
  отсутствии клиентского серта discovery может работать, закрытые вызовы
  дают 401 → 503;
- алгоритм кандидатов: последний непустой список discovery, затем входные
  точки; дубли пропускаются; первый `200` с JSON-массивом заменяет список
  целиком (включая `[]`); отказ всех — последний список сохраняется;
- толерантный разбор элементов — по §3.3 (обязательные `url`/`instance`,
  опциональные `since_unix`/`cert_thumbprint`, невалидные пропускаются);
- mTLS-материал из env читается один раз при старте; перевыпуск — через
  пересоздание контейнера (этап 7); при отсутствии/битом материале —
  fail-closed без HTTP-фоллбека;
- `PanelSettingsRefresher` продолжает читать `/settings/adminpanel/**`/
  `/settings/docker/network` из etcd до этапа 11 (этап 10 снимает с него
  только собственный клиентский серт); `ADMINPANEL_AUTH__*`/`TLS__*` — этап 11;
- источник `EtcdSnapshot.ServerClientCaPem` остаётся прежним (etcd-ключ) до
  этапа 11, но mTLS/проверка сертов его больше не используют.

## 9. Границы диффа и передача этапам 11–13

### 9.1. Границы диффа (база `64ca91d`)

- Изменяемые/добавляемые/удаляемые пути в `arch/`/`src/`: ровно список §6 п.1
  (44 пути: 2 arch + 19 production + 18 unit-тестов + 5 integration-тестов).
- `deploy/**`, `docker/**`, `frontend/**`, `docs/superpowers/**/spec.md`,
  `draft.md`, планы других этапов — не меняются.
- Документы этапа — только `docs/superpowers/2026-12-20-etcd-gateway/stage-10/`
  (`plan.md` пишет планировщик; `review.md` — ревьюер; `task-*.md` — по
  указанию лида).
- Чужой untracked `src/.idea/` не трогать; коммиты делает лид.

### 9.2. Передача этапу 11 (AdminPanel: данные через API)

- Готово к использованию: `IDiscoveryStore.Current` (последний список
  discovery), `WorkerApiGateway` уже делает failover по нему на все
  `SendAsync`/`SendToAsync`; `WorkerTlsMaterial`/`WorkerTlsHandler` уже
  работают только с env `ADMINPANEL_API__TLS__*`; `DiscoveryPoller`
  зарегистрирован hosted-службой в `Program.cs`.
- Этап 11 меняет: пути/тела вызовов `WorkerApiGateway`/`EtcdConfigCommands`/
  `WorkerCommands` на `/api/admin-panel/config`, `/api/admin-panel/keys`,
  `/api/admin-panel/cluster/*` (канон `07` §2, `adminpanel/02` §6); источник
  чтений `SnapshotRefresher` (вместо `IEtcdGateway.RangeAsync`/`StatusAsync`/
  `MemberListAsync`/`AlarmAsync` и `/etcd/api/` — `POST /api/admin-panel/keys`
  с точными префиксами панели и `cluster/*`); `PanelSettingsRefresher`
  (auth/HTTPS/network — через `keys`/env `ADMINPANEL_AUTH__*`,
  `ADMINPANEL_TLS__*`); удаляет `EtcdOptions`/`EtcdGateway`/`IEtcdGateway` и
  ссылку на `DataCluster.Shared.Etcd` из панели, лишние парсеры/ключи;
  `WorkerEndpointsParser` уже удалён — не возвращать.
- `DiscoveryPoller`/`DiscoveryStore`/`DiscoveryResponseParser` и env TLS
  этап 11 не переделывает (только использует); `/etcd/api/*` не читать.

### 9.3. Передача этапу 12 (харнесс в роли seed)

- `EtcdContainerFixture` не менялся: он по-прежнему поднимает etcd v3.5.21
  без auth/пароля и сидит ключи напрямую (`SeedAsync` строки 170–205),
  включая `/etcd/api/etcd-node-1` и `/workers/api_tls/clients/adminpanel`.
  Этап 12 заменит фикстуру на харнесс-роль seed (аутентификация etcd,
  учётка `root`, все ключи конфигурации), при этом интерфейсы тестов
  AdminPanel (`PutAsync`/`DeleteKeyAsync`/`NewGateway`, `PanelFactory`,
  `EnsureRefreshedAsync`) сохранятся; `DiscoveryIntegrationTests` не
  используют etcd-контейнер (только TestPki + fake-агенты).
- `FakeEtcdNodeAgent` в этапе 10 получает только `/api/discovery/nodes`;
  маршруты `/api/admin-panel/*` (этап 11/13) и seed-совместимость — по
  задачам этапов 11–13.

### 9.4. Передача этапу 13 (интеграция и приёмка)

- Этап 10 закрывает юнит/локально-интеграционный уровень discovery и env
  TLS; реальный контур (несколько контейнеров EtcdNode, seed, декларация
  `ADMINPANEL_API__ENDPOINTS__0..N` от seed’а, инжект TLS-тройки лидером
  `e-services`, discovery с живыми/умершими агентами, сохранение последнего
  списка при остановке/рестарте узла, перевыпуск клиентского серта с
  пересозданием контейнера панели) проверяется на этапе 13 по §6.2–§6.3
  спеки. К этому моменту этап 11 должен завершить перевод данных/мутаций
  на `/api/admin-panel/*` и удаление etcd-клиента панели.
