# Этап 11 — «Данные через API»: план

Ветка задачи: `feat-etcd-gateway` (трек B — ветка `feat-adminpanel`, worktree
`.worktrees/feat-adminpanel`). База плана и дифф-гейтов: **`5c0f067`**
(`5c0f067eee34abe3000b810248e53897e58f4343`, HEAD ветки `feat-adminpanel` на
начало этапа 11; этап 10 принят и влит в `feat-etcd-gateway` merge `91526d8`).
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
Образец формата и глубины: [`../stage-10/plan.md`](../stage-10/plan.md)
(`stage-8` в worktree отсутствует). Статус: план на ревью.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Что не делается](#2-что-не-делается)
3. [Исходное состояние на 5c0f067 и расхождения](#3-исходное-состояние-на-5c0f067-и-расхождения)
4. [Контрактные решения](#4-контрактные-решения)
5. [Спека → задача](#5-спека--задача)
6. [Задачи](#6-задачи)
7. [Порядок и параллельность](#7-порядок-и-параллельность)
8. [Риски](#8-риски)
9. [Откат](#9-откат)
10. [Телеметрия](#10-телеметрия)
11. [Гейты](#11-гейты)
12. [Непроверенное](#12-непроверенное)
13. [Самопроверка](#13-самопроверка)

## Чек-лист работы над планом

- [x] Каркас (шапка, оглавление, чек-лист)
- [x] Прочитаны правила (`TASKS.md`, `REVIEW.md`, `TESTS.md`, `AGENTS.md` worktree)
- [x] Прочитаны спека, `draft.md`, канон `arch/adminpanel/**`, `arch/etcdnode/07-api.md`, `09-api-sections.md`, `00-etcd-contract.md` §6–7, `processes/e-services.md`
- [x] Прочитаны план/ревью/отчёты stage-10 и фактический код на `5c0f067`
- [x] Разделы 1–5
- [x] Задачи 0–6
- [x] Разделы 7–11
- [x] Разделы 12–13

## 1. Цель и границы этапа

### 1.1. Цель

Реализовать формулировку спеки §7 «Этап 11» (`spec.md:435–437`):
«**Данные через API.** Чтение ключей (`/keys`) и кластерных метаданных
(`/cluster/*`); запись config (`/config`); удалить etcd-клиент из панели.
[→ 6, 10]» и раскрывающие её §4.3–4.5, §5.1–5.3, §6.2–6.3 спеки и канон:

- `arch/adminpanel/README.md` §1, §4;
- `arch/adminpanel/01-architecture.md` §1, §2, §4–§8;
- `arch/adminpanel/02-etcd-contract.md` §1–§7;
- `arch/adminpanel/03-panels.md` §1, §3, §4;
- `arch/etcdnode/07-api.md` §2 («Эффективный конфиг», «Декларация состава»,
  «Тела операций»), §4;
- `arch/etcdnode/09-api-sections.md` §2, §5, §6;
- `arch/etcdnode/00-etcd-contract.md` §6.1, §6, §7;
- `arch/etcdnode/processes/e-services.md` §3, §5 (env панели).

Что входит в этап 11:

1. **Канон до кода (задача 0).** Закрыть недомолвки/противоречия
   `arch/adminpanel/` до правок `src/**`:
   - `README.md` §4: источник хэша пароля — env контейнера, а не «только в etcd»;
   - `01-architecture.md` §8: удалить строку `AdminPanel:Etcd:RequestTimeoutSeconds`
     (вместе с etcd-клиентом); зафиксировать секции `PanelTlsOptions`
     (`AdminPanel:Tls`) и `AuthOptions.PasswordHash`
     (`AdminPanel:Auth`, `[ConfigurationKeyName("password_hash")]`);
     `AdminPanel:Etcd:RefreshIntervalSeconds` остаётся тиком опроса API;
   - `02-etcd-contract.md` §2: строка `/settings/adminpanel/**` — входит в
     точный набор префиксов запроса `keys`, но значения не разбираются:
     хэш/TLS-материал панели приходят из env;
   - `02-etcd-contract.md` §3: точный маппинг `GET /cluster/maintenance` в
     `EtcdStatus.Endpoints` (включая `latencyMs`, `leaderMemberId`,
     `raftIndex = null`, недостижимый член);
   - `02-etcd-contract.md` §5: точный набор префиксов `keys` и поведение тика
     при сбоях `keys`/`cluster/members`/`cluster/alarms`/`cluster/maintenance`
     (см. §4.4–§4.5 плана).
2. **Клиент данных панели через API EtcdNode (задача 1).** Новый слой
   `IAdminPanelDataGateway`/`AdminPanelDataGateway` поверх существующего
   `IWorkerApiGateway` (failover/mTLS/discovery этапа 10 не переделываются):
   - `POST /api/admin-panel/keys` с телом `{"prefixes":[...]}` → разбор
     `{"items":[...]}` в локальные модели панели `PanelKey`/`KeyParseError`;
   - `GET /api/admin-panel/cluster/members|alarms|maintenance` → локальные
     `PanelMember`, `PanelAlarm`/`PanelAlarmType`, `MaintenanceMember`;
   - никаких зависимостей на `DataCluster.Shared.Etcd`.
3. **Чтение снапшота через API (задача 2).** `SnapshotRefresher` переводится
   с `IEtcdGateway` на `IAdminPanelDataGateway`; локальные модели панели
   `PanelKey`/`PanelMember`/`PanelAlarm` заменяют типы `Shared.Etcd.Client`
   в `Core`/`Etcd`/парсерах; точный набор префиксов —
   `PanelKeyPrefixes.All`; маппинг cluster-метаданных и отказов — §4.4–§4.6.
   `FakeEtcdNodeAgent` получает маршруты `/api/admin-panel/*` (in-process
   HTTPS/mTLS) и используется интеграционными тестами как источник данных
   панели (до этапа 12 фикстура etcd сохраняется).
4. **Настройки/auth/HTTPS из env и удаление etcd-клиента (задача 3).**
   - `PanelSettingsRefresher` читает через `keys` только
     `/settings/docker/network`; `PanelSettingsSnapshot` = `Network`;
   - хэш пароля — `ADMINPANEL_AUTH__PASSWORD_HASH` → `AuthOptions.PasswordHash`;
   - серт/ключ панели — `ADMINPANEL_TLS__CERT`/`ADMINPANEL_TLS__KEY` →
     `PanelTlsOptions.Cert`/`Key`; `PanelTlsLoader` читает env один раз при
     старте (перевыпуск — пересоздание контейнера, этап 7);
   - из production-проектов `AdminPanel.Api/Core/Etcd` удаляются
     `IEtcdGateway`/`EtcdGateway`/`DataCluster.Shared.Etcd`;
   - `EtcdOptions`: остаётся только `RefreshIntervalSeconds`; удаляются
     `Endpoints` и `RequestTimeoutSeconds` вместе с строкой
     `appsettings.json` и env-примером `ADMINPANEL_ETCD__ENDPOINTS__*`.
5. **Запись config и отмена рестарта (задача 4).**
   - `PUT /api/etcd/config` (UI-путь не меняется) → `PUT /api/admin-panel/config`;
   - `GET /api/workers/etcdnode/effective-config` → `GET /api/admin-panel/config`;
   - прокси `POST /api/workers/etcdnode/{id}/restart` и
     `WorkerCommands.RestartAsync`, а также неиспользуемый
     `IWorkerApiGateway.SendToAsync` удаляются; `EtcdNode` операцию
     `/api/restart` отменил (этап 4/7, канон 02 §6, 03 §1/§3);
   - живой интеграционный факт: панель читает данные и проксирует config
     через `/api/admin-panel/*` по реальному HTTPS/mTLS; рестарт-прокси даёт 404.
6. **Frontend (задача 5, параллельна).** Удалить из SPA вызов
   `restartEtcdNode` и кнопку/модалку «Рестарт» на странице «Воркеры»:
   операция отменена (канон 03 §3: кнопок останова/подъёма узла нет).
7. **Тесты.** AdminPanel.UnitTests **122 → 160 на финальном HEAD** (кейсы
   xUnit: 155 после задачи 1; 163 после задачи 2 до правки N2 → 164 после
   правки N2 `fd01726`; 164 после задачи 3; **159 на коммите задачи 4
   `e5ab39e`** (164−5); 160 после `fd01726` (+1 факт 15)); AdminPanel.IntegrationTests
   **9 → 10**; остальные серии без изменений счётчиков (см. §11).
8. **Гейты (задача 6).** Release-сборка 0/0 → 7 юнит-серий `--no-build` →
   `DataCluster.E2ePrepare` (три образа; frontend build) → интеграционные
   серии `AdminPanel.IntegrationTests` 10/0/0 и регрессия
   `EtcdNode.IntegrationTests` 93/0/0 → зачистка/телеметрия; все логи в
   `/tmp/datacluster-stage11-checks/`.

### 1.2. Критерий готовности этапа

Этап принят, когда одновременно:

1. Задача 0 выполнена первой: изменены только `arch/adminpanel/{README,01,02,03}.md`;
   grep-гейты §6 задачи 0 зелёные.
2. В production-проектах `DataCluster.AdminPanel.Api`, `.Core`, `.Etcd` нет
   ссылок на `DataCluster.Shared.Etcd`, `IEtcdGateway`, `EtcdGateway`,
   `EtcdEndpointFailover`, `EtcdUnreachableException`.
3. `SnapshotRefresher` читает ключи через `POST /api/admin-panel/keys`
   (`PanelKeyPrefixes.All`: ровно 7 префиксов канона 07 §2) и кластерные
   метаданные через `GET /api/admin-panel/cluster/members|alarms|maintenance`;
   при сбое `keys`/`maintenance` — прежний снапшот (`Reachable=false`,
   `ConsecutiveFailures+1`), при сбое `members`/`alarms` — успешный тик с
   пустым списком и meta-ошибкой активного endpoint; `FailTick` берёт
   `WorkerEndpoints`/`WorkerHealth` из текущего `IDiscoveryStore`.
4. `PanelSettingsRefresher` читает через `keys` только
   `/settings/docker/network`; `AdminAuthenticator` использует
   `AuthOptions.PasswordHash` (env) + `Network`; `PanelTlsLoader` —
   `PanelTlsOptions` (env) один раз при старте; отсутствие/битые значения —
   fail-closed (вход невозможен, серт не публикуется).
5. `EtcdConfigCommands` шлёт `PUT /api/admin-panel/config`;
   `WorkerCommands.EffectiveConfigAsync` — `GET /api/admin-panel/config`;
   `POST /api/workers/etcdnode/{id}/restart`, `RestartAsync`, `SendToAsync`
   отсутствуют; SPA не содержит `restartEtcdNode`/кнопки «Рестарт».
6. Тесты: `DataCluster.AdminPanel.UnitTests` — **160 passed / 0 failed /
   0 skipped**; `DataCluster.AdminPanel.IntegrationTests` — **10 passed / 0
   failed / 0 skipped**; остальные юнит-серии без изменений: Shared.Etcd 126,
   EtcdNode 511, Shared.Core 70, Shared.Docker 82, Shared.Metrics 28,
   StartupPanel 111; регрессия `EtcdNode.IntegrationTests` — 93/0/0. Гейт
   задачи 6 — на финальном HEAD **160/0/0**; на коммите задачи 4 `e5ab39e`
   (до правки N2 `fd01726`) — 159/0/0.
7. Гейт §11 пройден на свежем Release: сборка `src/DataCluster.slnx` 0/0 →
   юнит-серии `--no-build` → `DataCluster.E2ePrepare` (три образа) →
   интеграционные серии `--no-build` — отдельными командами, env-префикс при
   команде, полные логи в файлы, зачистка/телеметрия, скипов нет.
8. Границы диффа: ровно пути §11 п.1 (база `5c0f067`; 4 `arch/` + 35
   production `src/` + 2 `frontend/` + 23 unit-теста + 12 integration-тестов
   = 76 путей), плюс документы `stage-11/`; файлы трека A не меняются.
9. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Что не делается

- **Не трогаются файлы параллельного трека A (этап 9)** — один файл — один
  трек; в этом worktree/ветке они не меняются:
  - `arch/startup-panel/**`;
  - `src/DataCluster.StartupPanel.*` (все проекты `StartupPanel.Core`,
    `StartupPanel.Api` и любые новые);
  - `src/DataCluster.Shared.Docker/**`;
  - `deploy/startup-panel/**`;
  - `src/tests/DataCluster.StartupPanel.UnitTests/**`;
  - `src/tests/DataCluster.Shared.Docker.UnitTests/**`.
  Изменения трека A в дифф-гейт этапа 11 не входят; база диффа — `5c0f067`,
  stage-9-коммиты в базу и в ожидаемый список не включаются.
- **Не меняются:** `src/DataCluster.EtcdNode.*`, `src/DataCluster.Shared.*`
  (кроме снятия ссылок на `Shared.Etcd` из проектов панели),
  `src/DataCluster.AdminPanel.Api/Inspection/**` (UI-DTO `/api/*` без
  изменений; `Inspection/OverviewQuery.cs` использует только
  `EtcdOptions.RefreshIntervalSeconds` и не меняется), `Auth/AuthModule.cs`, `Auth/LoginRateLimiter.cs`,
  `Auth/MeQuery.cs`, `Https/PanelTlsStore.cs`, `Certs/CertificateCheckService.cs`,
  `Core/Alerting/Rules/*` кроме `EtcdAlarmRule.cs`, `EtcdEndpointDownRule.cs`,
  `WorkerApiUnreachableRule.cs`, `EtcdSnapshot.cs`,
  `EtcdDomainInfo.cs`, `WorkerApiCert.cs`, `WorkerEndpoint.cs`,
  `WorkerHealth.cs`, `EtcdStatus.cs` кроме типов коллекций,
  `SnapshotStore.cs`, `EtcdHealthCheck.cs`, `Settings/PanelSettingsStore.cs`,
  `Api/Program.cs` кроме указанных регистраций, `appsettings.json` кроме
  удаления `RequestTimeoutSeconds`, `Directory.Packages.props`,
  `deploy/**` (включая `deploy/etcd`), `docker/**`, `docs/**/spec.md`,
  `draft.md`, планы/ревью чужих этапов.
- **Не переделываются этапом 11:** discovery/`DiscoveryPoller`/
  `DiscoveryStore`/`DiscoveryResponseParser`, `WorkerTlsMaterial`/
  `WorkerTlsHandler`, `WorkerHealthPoller`, `WorkerApiGateway.SendAsync`
  (failover/таймаут/mTLS остаются как этап 10), `EtcdNode`-обработчики
  `/api/admin-panel/*` и redaction (этапы 6/7 — только потребляются).
- **Не вводятся:** новые ключи etcd, новые операции EtcdNode, новые
  численные таймауты/бюджеты, новые фоновые циклы (тики настроек 3 с и
  refresher 3 с сохраняются через `AdminPanel:Etcd:RefreshIntervalSeconds`),
  новые пакеты в `Directory.Packages.props`, P/Invoke, изменение формата
  `/etcd/api/*`, discovery-ответа, UI-DTO и JSON-контрактов `/api/*`
  (кроме удаления отменённого рестарт-прокси).
- **Этап 12 (харнесс в роли seed):** `EtcdContainerFixture` продолжает
  поднимать etcd без аутентификации и сидить ключи; `AdminPanel.IntegrationTests.csproj`
  сохраняет прямую ссылку на `DataCluster.Shared.Etcd` только для тестового
  харнесса/фикстуры (в production-проектах панели её нет). Замена фикстуры
  на харнесс-роль seed — этап 12.
- **Этап 13:** живой контур из docker-контейнеров EtcdNode/seed/e-services,
  реальная доставка env панели, приёмка панели старта — не входит.

## 3. Исходное состояние на 5c0f067 и расхождения

### 3.1. Что уже есть (подтверждено чтением на `5c0f067`)

**Канон (целевое состояние уже описано, но есть недомолвки — задача 0):**

- `arch/adminpanel/01-architecture.md:45–64` §4: строки 51–56 говорят, что
  хэш пароля — из env `ADMINPANEL_AUTH__PASSWORD_HASH`, но строка 48
  оставлена формулировка «Хэш — ключ `/settings/adminpanel/auth/passwordHash`»
  — **внутреннее противоречие** (задача 0); `:66–77` §5: серт/ключ панели — из env
  `ADMINPANEL_TLS__CERT/KEY`; `:79–98` §6 mTLS из env (этап 10);
  `:109–130` §8 таблица: `ADMINPANEL_API__ENDPOINTS__0..N`,
  `ADMINPANEL_API__TLS__*`, `ADMINPANEL_AUTH__PASSWORD_HASH`,
  `ADMINPANEL_TLS__CERT/KEY`, `AdminPanel:Etcd:RefreshIntervalSeconds` 3 c,
  `AdminPanel:Etcd:RequestTimeoutSeconds` 2 c, `HealthIntervalSec` 15 c.
- `arch/adminpanel/02-etcd-contract.md:24–44` §2: чтение —
  `POST /api/admin-panel/keys` с точными префиксами; таблица включает
  `/settings/adminpanel/**` (строка 39) и `/settings/docker/network`
  (строка 40); `:46–55` §3 кластерные метаданные; `:76–115` §5 poll +
  discovery + `keys`/`cluster/*`; `:117–129` §6 мутации/UI-пути
  (`PUT /api/etcd/config`, effective-config) и «Останов/рестарт узла — НЕТ»;
  `:131–140` §7 сбои.
- `arch/adminpanel/03-panels.md:8–25` §1: список UI-эндпоинтов (рестарта
  нет); `:52–63` §3: кнопок останова/подъёма узла нет; `:65–80` §4 алерты
  (строка 71: `etcd-endpoint-down` — «endpoint из настроек недоступен» —
  **устарело** после удаления `AdminPanel:Etcd:Endpoints`, задача 0).
- `arch/adminpanel/README.md:12–17` §1, `:44–55` §4: «хэш только в etcd»
  (строка 48) — **расхождение** с `01` §4/§5/§8.
- `arch/etcdnode/07-api.md:29–154` §2: все операции секции `adminpanel` и
  тела: `GET/PUT /api/admin-panel/config` (`:47–48`, `:62–92`),
  `POST /api/admin-panel/keys` (`:49`, `:104–125`; точный пример тела `:104–105`),
  `GET /api/admin-panel/cluster/members` (`:50`, `:126–131`),
  `alarms` (`:51`, `:132–137`), `maintenance` (`:52`, `:138–154`);
  `:211–222` §4 потребители.
- `arch/etcdnode/09-api-sections.md:17–37` §2 секции/CN, `:73–99` §5 redaction
  `keys`, `:101–117` §6–§7 коды/запреты. Реализация EtcdNode (этапы 6/7,
  не меняется): `src/DataCluster.EtcdNode.App/Api/ApiModule.cs:84–183`
  маршруты `admin-panel`; `AdminPanelKeysHandler.cs:50–100` (валидация,
  фильтр `AllowAll`, дедупликация, base64, `error`-элементы redaction);
  `AdminPanelClusterHandler.cs:49–123` (hex id, сортировка, поля);
  `PutEtcdConfigHandler.cs:32–83`; `EffectiveConfig.cs:9–51`.
- `arch/etcdnode/00-etcd-contract.md:233–267` §6.1/§7: env панели
  `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT/KEY` инжектирует
  лидер (e-services); `arch/etcdnode/processes/e-services.md:81–90`
  подтверждает имена env.

**Фактический код панели (база `5c0f067`):**

- `src/DataCluster.AdminPanel.Api/Program.cs` (140 строк):
  - строка 13 `using DataCluster.Shared.Etcd.Client;`;
  - строки 25–26 комментарии env (включая legacy `ADMINPANEL_ETCD__ENDPOINTS__0`);
  - строки 29–33 `Configure<EtcdOptions>`, `WorkerApiOptions`, `AuthOptions`,
    `ApiOptions`, `ApiTlsOptions`; `PanelTlsOptions` и `PasswordHash` нет;
  - строки 41–45 discovery/WorkerTlsMaterial (этап 10);
  - строки 47–54 `AddHttpClient<EtcdGateway>` + `IEtcdGateway` — etcd-клиент;
  - строки 56–61 `"workers"` + `WorkerTlsHandler` + `WorkerApiGateway`;
  - строки 63–70 `PanelSettingsRefresher`, `SnapshotRefresher`,
    `WorkerHealthPoller`, `PanelTlsLoader` (hosted);
  - строки 72–78 `CertificateCheckService`, query/commands handlers.
- `src/DataCluster.AdminPanel.Etcd/EtcdOptions.cs:7–17`:
  `Endpoints` (строка 10), `RefreshIntervalSeconds = 3` (13),
  `RequestTimeoutSeconds = 2` (16).
- `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` (347 строк):
  конструктор 22–30 (`IEtcdGateway gateway`, `IDiscoveryStore discovery`,
  `IOptions<EtcdOptions> options`); строки 68–88 endpoints/statuses;
  строки 90–106 шесть `ReadPrefixAsync` + `MemberListAsync`/`AlarmAsync`;
  строки 112–120 `reads` из `Kv`; строки 121–148 сборка `EtcdStatus` с
  `EtcdMember`/`EtcdAlarm`; строки 150–166 неизменный тик; строки 168–208
  парсеры `Kv`; строки 246–279 `FailTick` (берёт `previous?.WorkerEndpoints`);
  строки 289–323 `RememberTick`/`TickUnchanged` на `Kv`/`EtcdMember`/`EtcdAlarm`.
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs`:
  конструктор 16–20 (`IEtcdGateway`, `PanelSettingsStore`, `EtcdOptions`);
  строки 22–25 четыре ключа (network/hash/cert/key); строки 46–63 чтение
  через etcd failover; строки 65–67 `PanelSettingsParser.Parse` 4 аргумента.
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsParser.cs:14–26`:
  `Parse(Kv? network, Kv? passwordHash, Kv? panelCert, Kv? panelKey)` из
  `Shared.Etcd.Client`.
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsSnapshot.cs:10–19`:
  `PanelSettingsSnapshot(Network, PasswordHash, PanelCertPem, PanelKeyPem)`,
  `PasswordHashValid`, `NetworkValid`.
- `src/DataCluster.AdminPanel.Api/Auth/AdminAuthenticator.cs:17–39`:
  хэш и сеть из `PanelSettingsStore.Current`; `AuthOptions.cs:8–15` — только
  `SessionHours` и `CookieSecurePolicy`.
- `src/DataCluster.AdminPanel.Api/Https/PanelTlsLoader.cs:15–60`: серт/ключ
  из `PanelSettingsStore.Current`, таймер `EtcdOptions.RefreshIntervalSeconds`.
- `src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs`:
  `MapKey` сохраняет `_` и приводит сегменты к lower (`ADMINPANEL_AUTH__PASSWORD_HASH`
  → `AdminPanel:auth:password_hash`; `ADMINPANEL_TLS__CERT` →
  `AdminPanel:tls:cert`; `AdminPanel:Tls:key`); комментарий упоминает
  legacy `ADMINPANEL_ETCD__ENDPOINTS__0`.
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs:16–118`:
  `SendAsync` (failover 25–56), `SendToAsync` (58–78, адресация конкретному
  агенту), `OrderedEndpoints` из `IDiscoveryStore` (89–90), `SendCoreAsync`
  (`JsonSerializer.Serialize(body)`, 103–117); `IWorkerApiGateway.cs:14–23`
  содержит `SendAsync`/`SendToAsync`.
- `src/DataCluster.AdminPanel.Api/Operations/EtcdConfigCommands.cs:25–51`:
  путь агента `/api/etcd/config` (строка 34).
  `WorkerCommands.cs:20–63`: `RestartAsync` (`/api/restart`, 23–38),
  `EffectiveConfigAsync` (`/api/config`, 40–63); `OperationsModule.cs:17–43`:
  UI `PUT /api/etcd/config`, `POST /api/workers/etcdnode/{id}/restart`,
  `GET /api/workers/etcdnode/effective-config`.
- `src/DataCluster.AdminPanel.Core/EtcdStatus.cs:1–26`: `using
  DataCluster.Shared.Etcd.Client;`, `Members` — `EtcdMember`, `Alarms` —
  `EtcdAlarm`; `Alerting/Rules/EtcdAlarmRule.cs:1–18` использует
  `EtcdAlarmType` из `Shared.Etcd`.
- `src/DataCluster.AdminPanel.Core/Alerting/Rules/EtcdEndpointDownRule.cs:3,18,23`:
  XML-комментарий «endpoint из настроек», message про failover панели по
  etcd-endpoints и remedy с `ADMINPANEL_ETCD__ENDPOINTS` — устарели после
  перевода чтения на `cluster/maintenance` (задача 2).
  `WorkerApiUnreachableRule.cs:20`: message «data reads are unaffected» —
  устарел: после этапа 11 чтение данных тоже идёт через API EtcdNode
  (задача 2).
- Парсеры `src/DataCluster.AdminPanel.Etcd/Parsing/*.cs`:
  `EtcdDomainParser.cs`, `EtcdSnapshotsParser.cs`, `ServicesParser.cs`,
  `WorkerCertParser.cs` используют `Kv` из `Shared.Etcd.Client`.
- `src/DataCluster.AdminPanel.Core/DataCluster.AdminPanel.Core.csproj:8`
  (20 строк) и `src/DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj:8`
  (25 строк)
  ссылаются на `DataCluster.Shared.Etcd`.
- `src/DataCluster.AdminPanel.Api/appsettings.json:3–6` (всего 17 строк):
  `AdminPanel:Etcd` с `"RefreshIntervalSeconds": 3,` (строка 4) и
  `"RequestTimeoutSeconds": 2` (строка 5, без запятой).
- `src/DataCluster.AdminPanel.Core`/`Etcd` других etcd-клиентов нет —
  `EtcdGateway`/`EtcdOptions`/`IEtcdGateway` используются только
  `Program.cs`, `SnapshotRefresher.cs`, `PanelSettingsRefresher.cs`,
  `PanelSettingsParser.cs` (через `Kv`), а `EtcdOptions.RefreshIntervalSeconds` —
  также `Inspection/OverviewQuery.cs:74–85` (`OverviewQueryHandler` берёт
  только `RefreshIntervalSeconds`; файл не меняется), тестовым
  `StubEtcdGateway` и интеграционной фикстурой.

**Фактические тесты (база `5c0f067`):**

- `DataCluster.AdminPanel.UnitTests`: **122** passed / 0 failed / 0 skipped
  (подтверждено `stage-10/task-6-report.md:97` и `stage-10/review.md:28`).
  Затронутые группы:
  - `Etcd/SnapshotRefresherTests.cs` (246→295 строк с `StubEtcdGateway`):
    6 фактов; `StubEtcdGateway` (219–295) реализует весь `IEtcdGateway` и
    используется также `Settings/PanelSettingsRefresherTests.cs:16`;
  - `Settings/PanelSettingsRefresherTests.cs` (3 факта, строки 12–80);
  - `Settings/PanelSettingsParserTests.cs` (3 факта);
  - `Auth/AdminAuthenticatorTests.cs` (2 факта), `Auth/AdminLoginServiceTests.cs`
    (2), `Https/PanelTlsLoaderTests.cs` (3), `Settings/PanelSettingsStoreTests.cs`
    (2);
  - `Program/AdminPanelEnvironmentSourceTests.cs` (3 факта, включая legacy
    `Maps_EndpointsArray` строки 12–28), `Program/ApiOptionsTests.cs` (1);
  - `Operations/EtcdConfigCommandsTests.cs` (3 факта + `RecordingGateway`
    52–79), `Operations/WorkerCommandsTests.cs` (4 факта, 2 из них рестарт);
  - `Workers/WorkerApiGatewayTests.cs` (6 фактов, 3 из них `SendToAsync`);
  - `CoreSnapshotTests.cs`, `Alerting/EtcdAlarmRuleTests.cs`,
    `Inspection/EtcdMapperTests.cs`, `Etcd/SnapshotBuilderTests.cs`,
    `Certs/CertificateCheckServiceTests.cs`, `Parsing/*Tests.cs` — используют
    `Kv`/`EtcdMember`/`EtcdAlarm`/`EtcdAlarmType` из `Shared.Etcd.Client`.
- `DataCluster.AdminPanel.IntegrationTests`: **9** фактов в 8 классах:
  `ApiGuard`, `Auth`, `CertChecks`, `Discovery` (2), `EtcdSnapshot`, `Healthz`,
  `Https`, `WorkerApi`; 6 классов с `EtcdContainerFixture`; `FakeEtcdNodeAgent.cs`
  (137 строк) имеет `/healthz` (99–102), `/api/config` (103–106),
  `PUT /api/etcd/config` (107–114), `/api/restart` (115–118), открытый
  `/api/discovery/nodes` (119–124); `/api/admin-panel/*` нет.
- `EtcdContainerFixture.cs:292–315` `PanelFactory(string etcdEndpoint)`:
  `UseSetting("AdminPanel:Etcd:Endpoints:0", etcdEndpoint)`,
  `RefreshIntervalSeconds=1`, `CookieSecurePolicy=None`, удаление всех
  `IHostedService`; `EnsureRefreshedAsync` прогоняет настройки и снапшот.
  Фикстура сидит ключи `SeedAsync` 170–205 (включая `/etcd/api/*`,
  `/settings/adminpanel/**`, `/settings/docker/network`,
  `/workers/api_tls/**`), `WrittenKeys` — 63, `PutAsync`/`DeleteKeyAsync` —
  102–115.
- `src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj`
  (36 строк) имеет `<Using Include="DataCluster.Shared.Etcd.Client"/>` (строка 7) и
  прямых project reference на `Shared.Etcd` нет (транзитивно через панель).
- База гейтов `5c0f067`: Release 0/0; юнит-серии Shared.Etcd 126, EtcdNode
  511, Shared.Core 70, Shared.Docker 82, Shared.Metrics 28, AdminPanel 122,
  StartupPanel 111; `E2ePrepare` — 3 образа; интеграция EtcdNode 93/0/0
  (`stage-10/task-6-report.md:76–228`, `stage-10/review.md:51–57`).

### 3.2. Расхождения, которые закрывает план

1. **Хэш и TLS панели ещё читаются из etcd**, хотя канон 01 §4–§5/§8 уже
   перевёл их на env (`ADMINPANEL_AUTH__PASSWORD_HASH`,
   `ADMINPANEL_TLS__CERT/KEY`), а строка 48 §4 и `README.md` §4 ещё
   противоречат этому (`01` §4 строка 48 «Хэш — ключ etcd»; `README` §4
   «хэш только в etcd»): `PanelSettingsRefresher` читает 4 ключа
   (строки 22–25, 53–56), `AdminAuthenticator`/`PanelTlsLoader` берут их из
   снапшота настроек; `AdminPanelEnvironmentSourceTests` не проверяет
   маппинг auth/TLS env; `AuthOptions`/`PanelTlsOptions` для них отсутствуют.
   → задача 0 (канон: README §4, `01` §4 строка 48, `01` §8), 3 (код).
2. **`SnapshotRefresher` читает домен напрямую из etcd** через `IEtcdGateway`
   (90–97), статусы — через `StatusAsync` etcd (`221–230`), member/alarm —
   через etcd (`96–97`); канон 02 §1/§5/§7 требует только API `keys` +
   `cluster/*`. → задачи 0, 1, 2.
3. **Нет типов/парсера API `keys`/`cluster/*` в панели:** `Kv`, `EtcdMember`,
   `EtcdAlarm`, `EtcdAlarmType` берутся из `DataCluster.Shared.Etcd.Client`
   (`EtcdStatus.cs:1`, `EtcdAlarmRule.cs:1`, парсеры, тесты). → задачи 1, 2, 3.
4. **Пути мутаций/чтения конфига старые:** `/api/etcd/config` в
   `EtcdConfigCommands.cs:34`, `/api/config` в `WorkerCommands.cs:47`; прокси
   `/api/restart` в `WorkerCommands.cs:29`/`OperationsModule.cs:26–33`
   обращается к удалённой операции EtcdNode; `SendToAsync`
   (`IWorkerApiGateway.cs:21–22`, `WorkerApiGateway.cs:58–78`) нужен был
   только ему; SPA `frontend/src/api/queries.ts:58–60`,
   `frontend/src/pages/WorkersPage.tsx:3,11,23–31,74–77,111–128` имеет
   кнопку/модалку рестарта вопреки канону 03 §1/§3. → задачи 4, 5.
5. **Недомолвки канона:** `02` §3 не фиксирует маппинг `maintenance` →
   `EtcdStatus.Endpoints` (latency/leader/raftIndex/недостижимый член);
   `02` §3 строка 51 приписывает `EtcdStatus.members` «признак лидера»,
   которого нет в `PanelMember`/API members (лидер — из maintenance);
   `02` §5 не фиксирует поведение тика при сбоях `keys`/`members`/`alarms`/
   `maintenance` и перечень префиксов `keys`; `02` §2 строка
   `/settings/adminpanel/**` не говорит, что значения не разбираются (env);
   `01` §8 сохраняет `RequestTimeoutSeconds` для удаляемого etcd-клиента;
   `README` §4 говорит «хэш только в etcd»; `03` §4 строка 71 привязывает
   `etcd-endpoint-down` к удаляемым настройкам endpoints вместо
   `cluster/maintenance`. → задача 0.
6. **Тестовая инфраструктура:** `FakeEtcdNodeAgent` не имеет маршрутов
   `/api/admin-panel/*`; `PanelFactory` конфигурирует `AdminPanel:Etcd:Endpoints`,
   а не `AdminPanel:Api:*`/env TLS/auth; интеграционные тесты напрямую
   используют `IEtcdGateway`/`EtcdOptions.Endpoints` и старые пути агента. →
   задачи 2, 3, 4.

## 4. Контрактные решения

### 4.1. Локальные модели панели (вместо `Shared.Etcd.Client`)

`Core/PanelKey.cs`:
```csharp
namespace DataCluster.AdminPanel.Core;

/// <summary>KV из POST /api/admin-panel/keys: значение уже декодировано из base64.</summary>
public sealed record PanelKey(string Key, string Value, ulong ModRevision = 0, ulong Version = 0);
```

`Core/ClusterModels.cs`:
```csharp
namespace DataCluster.AdminPanel.Core;

/// <summary>Член etcd из GET /api/admin-panel/cluster/members.</summary>
public sealed record PanelMember(
    ulong Id,
    string? Name,
    IReadOnlyList<string> PeerUrls,
    IReadOnlyList<string> ClientUrls,
    bool IsLearner = false);

/// <summary>Тревога etcd из GET /api/admin-panel/cluster/alarms.</summary>
public sealed record PanelAlarm(ulong MemberId, PanelAlarmType Type);

public enum PanelAlarmType
{
    None = 0,
    NoSpace = 1,
    Corrupt = 2,
}
```
`EtcdStatus` меняет типы коллекций `Members` → `IReadOnlyList<PanelMember>`,
`Alarms` → `IReadOnlyList<PanelAlarm>`; `EtcdAlarmRule.AlarmTypeName` принимает
`PanelAlarmType`, сопоставление прежнее (`NoSpace→"nospace"`,
`Corrupt→"corrupt"`, иначе `"unknown"`). UI-DTO `EtcdMapper` не меняется:
поля `Id`, `Name`, `PeerUrls`, `ClientUrls`, `IsLearner`, `MemberId`, `Type`
совпадают.

### 4.2. Клиент данных `IAdminPanelDataGateway`

Новый namespace `DataCluster.AdminPanel.Etcd.Api` (файлы в
`src/DataCluster.AdminPanel.Etcd/Api/`):

- `PanelKeyPrefixes.All` — `IReadOnlyList<string>` ровно из 7 префиксов
  канона 07 §2 (`/etcd/config`, `/etcd/nodes/`, `/etcd/snapshots`,
  `/settings/services/`, `/settings/adminpanel/`, `/settings/docker/network`,
  `/workers/api_tls/`), порядок фиксирован.
- `IAdminPanelDataGateway`:
  ```csharp
  Task<Result<KeysReadResult>> ReadKeysAsync(IReadOnlyList<string> prefixes, CancellationToken ct);
  Task<Result<IReadOnlyList<PanelMember>>> ReadMembersAsync(CancellationToken ct);
  Task<Result<IReadOnlyList<PanelAlarm>>> ReadAlarmsAsync(CancellationToken ct);
  Task<Result<IReadOnlyList<MaintenanceMember>>> ReadMaintenanceAsync(CancellationToken ct);
  ```
  `KeysReadResult(IReadOnlyList<PanelKey> Items, IReadOnlyList<KeyParseError> Errors)`;
  `MaintenanceMember(ulong Id, string Endpoint, bool Reachable, string Version,
  long DbSizeBytes, bool Leader, ulong RaftTerm, IReadOnlyList<string> Errors)`.
- `AdminPanelDataGateway(IWorkerApiGateway gateway)` — единая обёртка
  `SendAsync<T>`: вызывает `gateway.SendAsync(method, path, body, requestedBy:null, ct)`,
  ловит `WorkerApiUnavailableException` → `Result<T>.Failed(e)`; статус вне
  2xx → `Failed(new InvalidOperationException($"EtcdNode API {method} {path} returned HTTP {status}"))`;
  `parse(response.Body) == null` → `Failed(new InvalidOperationException(
  $"... returned malformed response"))`; успех → `Result<T>.Success(parsed)`.
  Исключения отмены `ct` не перехватываются. Тела/значения ключей в
  сообщения и логи не попадают (только метод/путь/статус); `response.Body`
  используется только как аргумент `parse(...)`.
- Пути и методы: keys — `POST /api/admin-panel/keys`, тело
  `new { prefixes }` (`JsonSerializer.Serialize` даёт
  `{"prefixes":["..."]}`); members/alarms/maintenance —
  `GET /api/admin-panel/cluster/members|alarms|maintenance`, тело `null`.
  `WorkerApiGateway.SendAsync` не меняется (mTLS/failover/таймаут 10 с).

### 4.3. Разбор ответов (`AdminPanelApiParser`)

Все методы `public static ... ? Parse...(string? body)` возвращают `null`
на «ответ не по контракту» (тик/вызов считается неуспешным, прежний снапшот
сохраняется), не бросая исключений наружу:

| Метод | Вход по канону 07 §2 | Разбор | `null` |
|---|---|---|---|
| `ParseKeys` | `{"items":[...]}` | `key` — непустая строка; при `value_b64` — строка, base64 → UTF-8 `PanelKey(key, value, mod_revision ?? 0, version ?? 0)` (числа `ulong`, отсутствие = 0); при `error` (без `value_b64`) — `KeyParseError(key, $"redacted value unavailable: {error}")` и элемент без значения | битый JSON/корень не объект, нет/не массив `items`, элемент без строкового непустого `key`, невалидный base64, `value_b64`/`error` не строки, число ревизии не `ulong`, нет ни `value_b64`, ни `error` |
| `ParseMembers` | `{"members":[{id,name,peer_urls,client_urls,is_learner}]}` | `id` — hex (`NumberStyles.AllowHexSpecifier`) → `ulong`; `name` — строка, пустая → `null`; массивы строк; `is_learner` — bool → `PanelMember`; порядок ответа сохраняется | битый JSON, нет/не массив `members`, нет полей/неверные типы, невалидный hex |
| `ParseAlarms` | `{"alarms":[{member_id,alarm}]}` | `member_id` hex → `ulong`; `alarm` строго `NONE`/`NOSPACE`/`CORRUPT` → `PanelAlarmType`; порядок сохраняется | то же + неизвестный `alarm` |
| `ParseMaintenance` | `{"members":[{id,endpoint,reachable,version,db_size,leader,raft_term,errors}]}` | все поля обязательны по типу; `db_size` → `long`, `raft_term` → `ulong`, `errors` — массив строк; порядок сохраняется | то же + неверный тип/hex |

Элементы `error` не роняют тик: они попадают в `EtcdSnapshot.ParseErrors`
(как `KeyParseError`), потому что это штатный redaction-ответ для
несекретного значения, не являющегося JSON-объектом (09 §5). Обратная
ситуация (сервер вернул и `value_b64`, и `error`) не по контракту → `null`.

### 4.4. Чтение снапшота (`SnapshotRefresher`)

Порядок одного тика `RefreshOnceAsync` (конструктор:
`IAdminPanelDataGateway data, IAlertEngine alertEngine, ISnapshotStore store,
IEtcdNodeHealthStore healthStore, IDiscoveryStore discovery,
IOptions<EtcdOptions> options, TimeProvider time, ILogger<SnapshotRefresher> logger`):

1. `now`, `discovered = discovery.Current`, `previous = store.Current`.
2. Замер `Stopwatch.GetTimestamp()` → `await data.ReadMaintenanceAsync(ct)` →
   `latencyMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds`.
   - отказ maintenance (`!IsSuccess`) → `FailTick(previous, [], now,
     "EtcdNode cluster maintenance API unavailable", discovered)`;
   - `statuses = maintenance.Value.Select(m => ToEndpoint(m, latencyMs))`;
   - нет достижимых (`alive.Length == 0`) → `FailTick(previous, statuses, now,
     "no alive etcd endpoints", discovered)`;
   - `active = alive.FirstOrDefault(e => e.Url == _activeEndpoint) ?? alive[0]`;
     `_activeEndpoint = active.Url`.
3. Параллельно запустить и дождаться `ReadKeysAsync(PanelKeyPrefixes.All, ct)`,
   `ReadMembersAsync(ct)`, `ReadAlarmsAsync(ct)`.
   - `keys` не успешен → `FailTick(previous, statuses, now,
     "EtcdNode keys API read failed: " + keys.Error!.Message, discovered)`;
   - `members`/`alarms` неуспешны — тик **успешен**: соответствующий список
     пуст, в `Errors` активного endpoint добавляются строки
     `"cluster/members: <message>"` / `"cluster/alarms: <message>"` (как
     прежние `metaErrors`), `QuorumSuspected` считается по `alive`:
     `alive.All(a => a.LeaderMemberId is not > 0 || a.RaftTerm is not > 0) ||
     alive.Any(a => a.Errors.Any(IsRaftError))`.
4. Группировка `keys.Value.Items` по префиксам (как старые 6 чтений):
   - `/etcd/config` — `Key.StartsWith("/etcd/config")`;
   - `/etcd/nodes/` — `StartsWith("/etcd/nodes/")`;
   - `/etcd/snapshots` — `StartsWith("/etcd/snapshots")`;
   - `/workers/api_tls/etcdnode` — `StartsWith(...)`; `/workers/api_tls/clients/` — `StartsWith(...)`;
   - `/settings/services/` — `StartsWith(...)`.
   Ключи `/settings/adminpanel/**` и `/settings/docker/network` в ответе
   присутствуют (они входят в `PanelKeyPrefixes.All`), но в снапшот не
   разбираются: источник auth/HTTPS — env (01 §4–§5); сужение набора
   префиксов — roadmap `t06`.
5. `reads` (для `RememberTick`/`TickUnchanged`) — те же 6 пар
   `(Prefix, IReadOnlyList<PanelKey>)`; равенство `PanelKey` (Key/Value/
   ModRevision/Version) сохраняет прежнюю семантику неизменного тика.
   В сравнение неизменного тика входят также `keys.Value.Errors`
   (redaction-ошибки `KeyParseError`, равенство Key/Reason): `RememberTick`
   запоминает их в `_lastKeyErrors` (`IReadOnlyList<KeyParseError>?`), а
   `TickUnchanged` сравнивает `keys.Value.Errors.SequenceEqual(_lastKeyErrors)`
   наравне с `reads`/members/alarms/statuses. Появление, исчезновение или
   изменение redaction-ошибки при неизменных 6 списках `PanelKey`, members,
   alarms и endpoints даёт `TickUnchanged == false`: снапшот пересобирается,
   `ParseErrors` строится заново (`keys.Value.Errors` первыми + ошибки
   парсеров). Если ошибки и остальные данные не изменились — неизменный тик,
   прежний `ParseErrors` остаётся актуальным;
   в неизменном тике обновляются `BuiltAtUtc`, `EtcdStatus`,
   `WorkerEndpoints = discovered`, `WorkerHealth = LiveHealth(discovered, ...)`.
6. Парсеры `EtcdDomainParser.Parse(configKv, nodes)`,
   `EtcdSnapshotsParser.Parse(snapshotsKv)`, `WorkerCertParser.Parse(...)`,
   `ServicesParser.Parse(services)` принимают `PanelKey?`/`IReadOnlyList<PanelKey>`;
   в `parseErrors` сначала `keys.Value.Errors` (redaction-элементы), затем
   domain/export/services/cert errors.
7. `SnapshotBuilder.Build` — без изменений сигнатуры; `ServerClientCaPem` и
   `WorkerCerts` по-прежнему из ключей `/workers/api_tls/**` (redacted
   серверный ключ сохраняет `cert_pem`/`client_ca_pem`).
8. `FailTick`: `EtcdStatus(false, statuses, previous?.Members?, ...)` как
   раньше (прежние members/alarms/quorum), но `WorkerEndpoints = discovered`
   и `WorkerHealth = LiveHealth(discovered, healthStore.Current)` — последний
   список discovery остаётся единственным источником (§4.5 канона 02);
   `ConsecutiveFailures = (previous?.ConsecutiveFailures ?? 0) + 1`;
   `BuiltAtUtc = previous?.BuiltAtUtc ?? now`; `Domain`/`SnapshotExport`/
   `WorkerCerts`/`ApiClientServices`/`ServerClientCaPem`/`ParseErrors` — прежние.
   Ошибка тика: `var error = Result.Failed(new InvalidOperationException(reason));`
   (заменить прежний `new EtcdUnreachableException(reason)`; тип
   `EtcdUnreachableException` из удаляемого `Shared.Etcd` в
   `SnapshotRefresher` не используется).

Маппинг `MaintenanceMember` → `EtcdEndpoint`:

| Поле `MaintenanceMember` | `EtcdEndpoint` при `Reachable=true` | при `Reachable=false` |
|---|---|---|
| `Endpoint` | `Url` | `Url` |
| `Reachable` | `Reachable=true` | `Reachable=false` |
| длительность запроса `GET /cluster/maintenance` | `LatencyMs` (мс, `double`) | `null` |
| `Version` | `Version` | `null` |
| `DbSizeBytes` | `DbSizeBytes` | `null` |
| `Leader` + `Id` | `LeaderMemberId = Leader ? Id : null` | `null` |
| — | `RaftIndex = null` (API не отдаёт) | `null` |
| `RaftTerm` | `RaftTerm` | `null` |
| `Errors` | `Errors` | `Errors` (как пришли; `["status unavailable"]` и т. п.) |

`EtcdStatus.Endpoints` теперь — члены кластера из `maintenance` (URL
`http://<имя>:2379`), а не статические `AdminPanel:Etcd:Endpoints`;
`ActiveEndpoint` — URL выбранного достижимого члена.

### 4.5. Настройки/auth/HTTPS из env (задача 3)

| Env | Ключ после `AdminPanelEnvironmentSource` | Опция/поле | Источник/поведение |
|---|---|---|---|
| `ADMINPANEL_AUTH__PASSWORD_HASH` | `AdminPanel:auth:password_hash` | `AuthOptions.PasswordHash` (`[ConfigurationKeyName("password_hash")]`, `string?`) | хэш для `AdminAuthenticator`; секция `AdminPanel:Auth` |
| `ADMINPANEL_TLS__CERT` | `AdminPanel:tls:cert` | `PanelTlsOptions.Cert` (`string?`) | серт панели для `PanelTlsLoader`; секция `AdminPanel:Tls` |
| `ADMINPANEL_TLS__KEY` | `AdminPanel:tls:key` | `PanelTlsOptions.Key` (`string?`) | ключ пары; читается один раз при старте контейнера |
| `/settings/docker/network` | — | `PanelSettingsSnapshot.Network` | читается `PanelSettingsRefresher` через `keys` с единственным префиксом `"/settings/docker/network"` |

- `PanelTlsOptions`: новый файл `Api/Https/PanelTlsOptions.cs`,
  `[Config("AdminPanel:Tls")] public sealed class PanelTlsOptions { public string? Cert { get; set; } public string? Key { get; set; } }`;
  `Program.cs`: `Configure<PanelTlsOptions>(GetSection("AdminPanel:Tls"))`.
- `PanelTlsLoader(IOptions<PanelTlsOptions> tls, PanelTlsStore store,
  ILogger<PanelTlsLoader> logger) : BackgroundService`: `ExecuteAsync` один раз
  вызывает `LoadOnce()` и завершается (env неизменен; перевыпуск — пересоздание
  контейнера, канон 01 §5); `LoadOnce` берёт `tls.Value.Cert/Key`; отсутствие/
   битая пара → `store.Publish(null, ...)`, предупреждение сохраняет
   существующий шаблон `"panel TLS material is broken — HTTPS certificate is
   not published: {Reason}"` с `{Reason}`=`e.Message` (сообщение исключения
   загрузки PEM, не само содержимое PEM/ключей; шаблон не меняется).
   `PanelSettingsStore`
  больше не нужен загрузчику.
- `AdminAuthenticator(PanelSettingsStore settings, IOptions<AuthOptions> auth,
  ILogger<AdminAuthenticator> logger)`: `current = settings.Current`; если
  `current is null` → false + прежний warning; `hash = auth.Value.PasswordHash`;
  если `!current.NetworkValid || !PasswordHasher.IsCanonical(hash)` → false +
  предупреждение; `password is null` → false; иначе
  `PasswordHasher.Matches(hash, password, current.Network!)`.
- `PanelSettingsSnapshot(string? Network)` с `NetworkValid`;
  `PanelSettingsParser.Parse(PanelKey? network)` → `(snapshot, [])`
  (`Plain` — trim/кавычки как раньше).
- `PanelSettingsRefresher(IAdminPanelDataGateway data, PanelSettingsStore store,
  IOptions<EtcdOptions> options, ILogger<PanelSettingsRefresher> logger)`:
  тик по `RefreshIntervalSeconds`; `ReadKeysAsync(["/settings/docker/network"], ct)`;
  отказ → warning `"panel settings tick failed: {Reason}"` и `Result.Failed`
  (прежний снапшот сохраняется); успех → `Parse(Items.FirstOrDefault(k => k.Key
  == "/settings/docker/network"))`, `store.Replace`, `[PHASE]`-лог >60 с
  прежний. `PanelSettingsStore` не меняется.
- `EtcdOptions` (`[Config("AdminPanel:Etcd")]`): только
  `RefreshIntervalSeconds = 3`; `Endpoints` и `RequestTimeoutSeconds`
  удаляются; `appsettings.json` — удалить свойство `RequestTimeoutSeconds`
  вместе с запятой у предыдущей строки (получить валидный JSON
  `"Etcd": { "RefreshIntervalSeconds": 3 },` — §11.1 / задача 3 шаг 9);
  `AdminPanelEnvironmentSource` — обновить комментарий на
  `ADMINPANEL_API__ENDPOINTS__0 → AdminPanel:Api:Endpoints:0` (правило
  `MapKey` не меняется).
- `Program.cs` (задача 3): убрать `using DataCluster.Shared.Etcd.Client;`,
  строки 47–54 (`EtcdGateway`/`IEtcdGateway`), добавить
  `Configure<PanelTlsOptions>`; `using DataCluster.AdminPanel.Etcd.Api;`
  остаётся из задачи 2.
- Проекты: `Core.csproj` и `Etcd.csproj` — удалить `ProjectReference` на
  `DataCluster.Shared.Etcd`; `IntegrationTests.csproj` — добавить прямой
  `ProjectReference` на `..\..\DataCluster.Shared.Etcd\DataCluster.Shared.Etcd.csproj`
  (только тестовый харнесс/фикстура; глобальный `Using` оставить до этапа 12).

### 4.6. Мутации, config и отмена рестарта (задача 4)

- `EtcdConfigCommands.ApplyNodesAsync`: `gateway.SendAsync(HttpMethod.Put,
  "/api/admin-panel/config", new { nodes }, requestedBy: null, ct)`; остальные
  строки (валидация 0..7, коды 200/400/409/503, DTO) без изменений.
- `WorkerCommands`: остаётся только
  `EffectiveConfigAsync` → `GET /api/admin-panel/config`; `RestartAsync`
  удалён; комментарий класса — про read-only эффективный конфиг секции
  `adminpanel` (панель не вызывает старт/стоп).
- `OperationsModule`: удалить маршрут
  `MapPost("/api/workers/etcdnode/{id}/restart", ...)` (строки 26–33);
  `PUT /api/etcd/config` (UI-путь) и
  `GET /api/workers/etcdnode/effective-config` остаются (канон 03 §1).
- `IWorkerApiGateway`/`WorkerApiGateway`: удалить `SendToAsync` (остаётся
  `SendAsync` с failover по discovery; `SendToAsync` использовался только
  рестартом).
- Frontend: `queries.ts` — удалить `restartEtcdNode`; `WorkersPage.tsx` —
  убрать импорт `restartEtcdNode`, состояние `pendingRestart`, функцию
  `restart`, колонку/кнопку «Рестарт» в таблице (заголовок `<Table.Th />` и
  `<Table.Td>` с `Button`), `Modal` подтверждения; импорт `Modal` убрать,
  `Button`/`Group`/`useState` остаются для эффективного конфига; `applyStatus`
  и бейдж «требуется перезапуск» остаются (статус применения серта).
- Тестовый дубль `FakeEtcdNodeAgent` (задача 2 добавляет новые маршруты и
  `FakeAdminPanelBackend`; задача 4 удаляет старые `/api/config`,
  `/api/etcd/config`, `/api/restart` и состояние `RestartStatus`/`RestartStatusCode`):
  новые маршруты — `POST /api/admin-panel/keys` (проверка клиентского серта →
  401 без серта; разбор тела; запись `KeyRequests`; фильтр `Keys` по любому
  из префиксов `StartsWith(..., Ordinal)`; сортировка по ключу `Ordinal`;
  элементы `key`/`value_b64` (base64 UTF-8)/`mod_revision=1`/`version=1`;
  `KeysStatus` по умолчанию 200); `GET /api/admin-panel/cluster/members|alarms|maintenance`
  (проверка серта; запись `Routes`; тело из backend JSON, коды из
  `MembersStatus`/`AlarmsStatus`/`MaintenanceStatus`, по умолчанию 200);
  `GET /api/admin-panel/config` (тело `EffectiveConfigJson`, 200);
  `PUT /api/admin-panel/config` (проверка серта; запись `Routes`
  `"PUT /api/admin-panel/config"`, `LastConfigBody`; код `ConfigPutStatus`).
  `/healthz`, `/api/discovery/nodes` остаются как в этапе 10.
- `PanelFactory(string agentUrl, EtcdContainerFixture fixture)` (итог задачи 3):
  `UseSetting("AdminPanel:Api:Endpoints:0", agentUrl)`,
  `AdminPanel:Api:Tls:client_cert/client_key/client_ca_pem` из
  `fixture.ClientCertPem/ClientKeyPem/CaPem`,
  `AdminPanel:Auth:password_hash` = `fixture.PasswordHash`,
  `AdminPanel:Tls:cert/key` = `fixture.PanelCertPem/PanelKeyPem`,
  `AdminPanel:Etcd:RefreshIntervalSeconds=1`,
  `AdminPanel:Auth:CookieSecurePolicy=None`;
  в `ConfigureTestServices`: `RemoveAll<IHostedService>()` и замена
  `IDiscoveryStore` на `DiscoveryStore` с `WorkerEndpoint("etcd-node-1",
  agentUrl, 1759330000)`; `EnsureRefreshedAsync` без изменений (прогоняет
  `PanelSettingsRefresher.RefreshOnceAsync` и `SnapshotRefresher.RefreshOnceAsync`).
  Промежуточно в задаче 2 в `PanelFactory` остаётся
  `UseSetting("AdminPanel:Etcd:Endpoints:0", fixture.Endpoint)` (настройки ещё
  читают etcd до задачи 3); задача 3 удаляет эту строку.

### 4.7. Принятые решения по неоднозначностям

1. `/settings/adminpanel/**` остаётся в теле `keys` (точный набор 7 префиксов
   канона 07 §2 и спеки §4.5), но значения не используются: хэш/TLS — из env
   (01 §4–§5); это фиксируется в каноне задачей 0.
2. `PanelSettingsRefresher` шлёт `keys` только с `/settings/docker/network`
   (сеть нужна для проверки пароля); отдельный тик 3 с сохраняется.
3. `AdminPanel:Etcd:Endpoints` и `RequestTimeoutSeconds` удаляются: входа в
   etcd больше нет, входные точки — `ADMINPANEL_API__ENDPOINTS__0..N`
   (`ApiOptions`), таймаут API — существующий `AdminPanel:Workers:TimeoutSec`
   (10 с, не меняется). `RefreshIntervalSeconds` остаётся.
4. `PanelTlsLoader` читает env один раз при старте (без периодического
   перечитывания); перевыпуск серта — пересоздание контейнера (этап 7).
5. `FailTick` обновляет `WorkerEndpoints`/`WorkerHealth` из текущего
   `IDiscoveryStore` (канон 02 §5: единственный источник) — прежние значения
   сохраняются для `Domain`/cert/export.
6. Рестарт-прокси и SPA-кнопка удаляются: операция `/api/restart` отменена
   (§4.3 спеки, канон 02 §6, 03 §1/§3); UI-пути `PUT /api/etcd/config` и
   `GET /api/workers/etcdnode/effective-config` не меняются.

## 5. Спека → задача

| Пункт спеки/канона | Требование | Задачи этапа 11 |
|---|---|---|
| §7 «Этап 11» (`spec.md:435–437`) | Чтение ключей (`/keys`) и кластерных метаданных (`/cluster/*`); запись config (`/config`); удалить etcd-клиент из панели | 0 (канон), 1 (клиент/парсер данных), 2 (чтение снапшота), 3 (настройки/auth/TLS env + удаление etcd-клиента), 4 (config/мутации/рестарт), 5 (SPA), 6 (гейты) |
| §4.3 (`spec.md:210–245`) | `GET/PUT /api/admin-panel/config`; `POST /api/admin-panel/keys`; `GET cluster/members|alarms|maintenance`; `/api/restart` отменён, панель не вызывает `/api/etcd/*` | 0, 1 (пути/тела), 2 (keys+cluster), 4 (PUT/GET config, удаление restart), 5 (SPA) |
| §4.4 (`spec.md:247–270`) | discovery 5 с, последний список, входные точки | этап 10 (готово); 2 (источник `WorkerEndpoints`/health включая `FailTick`), 4 (интеграция «Входные точки из декларации» через `PanelFactory`/discovery) |
| §4.5 (`spec.md:272–289`) | Панель передаёт точные префиксы; агент фильтрует по разрешённым (пока все); кластерные метаданные — отдельные операции | 0 (точный набор/маппинг), 1 (`PanelKeyPrefixes`, `Post /keys`, парсер), 2 (`SnapshotRefresher` + `PanelSettingsRefresher`), 4 (интеграционный факт: тело с 7 префиксами + `/cluster/*`) |
| §5.1 (`spec.md:293–302`) | Панель полностью перестаёт подключаться к etcd; все чтения/мутации через API | 1, 2, 3, 4; гейты §11 п.2 |
| §5.2 «Чтение» | вместо etcd — `POST /keys` и `/cluster/*` | 1, 2 |
| §5.2 «Запись» | «Поддерживать N» — `PUT /api/admin-panel/config`; эффективный — `GET /api/admin-panel/config`; панель не вызывает старт/стоп | 4 (+0, 1) |
| §5.2 «Входные точки API» | env из декларации; discovery 5 с, последний список | этап 10; 2/3/4 (панель работает без `AdminPanel:Etcd:Endpoints`, только `AdminPanel:Api:*` + discovery) |
| §5.2 «mTLS-сертификат» | клиентский серт/ключ/CA из env; из etcd не читаются | этап 10; 3 (PanelSettings больше не читает свои серт/ключ/хэш; auth/TLS env) |
| §5.2 «Внутренний UI-API» | UI-DTO/пути не меняются, кроме источника данных; рестарт-операция отсутствует (канон 02 §6, 03 §1/§3) | 4 (UI-пути `PUT /api/etcd/config`, effective-config сохранены; удалён только отменённый restart-прокси), 5 (кнопка SPA) |
| §5.2 «Зависимость от etcd-клиента» | убрать библиотеку etcd-клиента из панели | 3 (csproj Core/Etcd без `Shared.Etcd`; production grep пуст; тестовый харнесс — этап 12) |
| §5.3 (`spec.md:330–334`) | Роль e-services/UI-логика без изменений | 4 (UI-пути/прокси сохраняются); 3 (env-источники уже по канону) |
| §6.2 «Чтение ключей панелью» | фильтрация по префиксам; кластерные метаданные | 0, 1 (парсер/клиент: тело префиксов, `error`-элементы), 2 (тик), 4 (живой HTTPS факт) |
| §6.2 «Панель» | не ходит в etcd; все данные через API; входные точки из декларации | 2, 3, 4 (интеграция: `PanelFactory` только API+env; production без `Shared.Etcd`; живой факт `/api/admin-panel/*`) |
| §6.3 (`spec.md:373–380`) | Юнит-серии; `E2ePrepare` (3 образа) → интеграционные серии на свежем Release | 6 (§11) |
| Канон `01` §4–§8 | auth/HTTPS из env, конфигурация, mTLS | 0 (уточнения), 3 (реализация) |
| Канон `02` §1–§7 | модель, poll, мутации, сбои | 0, 1, 2, 3, 4 |
| Канон `03` §1, §3, §4 | список UI-эндпоинтов без рестарта; нет кнопок; алерты | 4, 5 (SPA/прокси); алерты — существующие тесты |
| Канон `07` §2, `09` §2/§5/§6, `00` §6–§7, `e-services` §3/§5 | контракт API EtcdNode и env панели — только потребляется | 0 (ссылки/уточнения без изменения `arch/etcdnode`), 1, 2, 3, 4; код EtcdNode не меняется |
| §7 этапы 12–13 | харнесс-роль seed; живой контур/приёмка | вне этапа 11 (§2; передача — §12) |

## 6. Задачи

Порядок: **0 → 1 → 2 → 3 → 4 → (5 параллельно 1–4) → 6**. Строки — по базе
`5c0f067`; для файлов, изменённых предыдущими задачами, указаны текстовые
якоря. Каждая задача исполняется своим субагентом; коммиты делает лид
(исполнители коммиты не делают). Правки после ревью — точечные, тем же
автором плана.

### Задача 0 — Канон `arch/adminpanel`: env auth/TLS, точный набор `keys`, маппинг cluster-метаданных (первой)

**Цель:** до любых правок `src/**` привести `arch/adminpanel/{README,01,02,03}.md`
к целевому состоянию этапа 11 и закрыть расхождения §3.2 п.1, 5.

**Файлы (единственные изменяемые):**
- `arch/adminpanel/README.md` §4 (строка 48);
- `arch/adminpanel/01-architecture.md` §4 (строки 48–50; строка 47
  «Форма входа — только пароль…» сохраняется), §8 (строки 109–130);
- `arch/adminpanel/02-etcd-contract.md` §2 (строка 39), §3 (строки 46–55),
  §5 (строки 76–115);
- `arch/adminpanel/03-panels.md` §4 (строка 71).

**Не менять:** `arch/etcdnode/**`,
`arch/startup-panel/**`, `docs/**/spec.md`, `draft.md`, планы других этапов,
любой `src/**`, `deploy/**`, `docker/**`, `frontend/**`.

**Точный состав изменений:**

1. `arch/adminpanel/README.md` строка 48: заменить
   `- Авторизация — cookie-сессия, вход по паролю, хэш только в etcd`
   `([01-architecture.md](01-architecture.md) §4).`
   на
   `- Авторизация — cookie-сессия, вход по паролю; хэш пароля и TLS-материал`
   `панели — из env контейнера ([01-architecture.md](01-architecture.md) §4).`
2. `arch/adminpanel/01-architecture.md` §4, строки 48–50: заменить (строка 47
   «Форма входа — только пароль; имя пользователя не запрашивается.»
   сохраняется без изменений):
   ```
   - Хэш — ключ `/settings/adminpanel/auth/passwordHash`, формат и формула —
     [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7;
     сравнение constant-time.
   ```
   на
   ```
   - Хэш пароля — из env контейнера (`ADMINPANEL_AUTH__PASSWORD_HASH`, §8);
     формат и формула — [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7;
     сравнение constant-time.
   ```
   (строки 51–56 об env-источнике уже верны и не меняются).
3. `arch/adminpanel/01-architecture.md` §8:
   - удалить строку таблицы
     `| AdminPanel:Etcd:RequestTimeoutSeconds | 2 c | таймаут gateway |`;
     строку `| AdminPanel:Etcd:RefreshIntervalSeconds | 3 c | тик опроса EtcdNode API |`
     оставить без изменений;
   - после абзаца о секциях `AdminPanel:Api`/`AdminPanel:Api:Tls`
     (строки 122–127) добавить абзац:
     ```
     Секция `AdminPanel:Tls` (`PanelTlsOptions.Cert`, `Key`) и хэш пароля в
     секции `AdminPanel:Auth` (`AuthOptions.PasswordHash` с
     `[ConfigurationKeyName("password_hash")]`) связывают env-ключи таблицы
     выше; хэш и TLS-материал читаются из env при старте контейнера. Ключ
     таймаута gateway из таблицы удалён вместе с etcd-клиентом панели;
     `AdminPanel:Etcd:RefreshIntervalSeconds` остаётся тиком опроса API
     EtcdNode.
     ```
4. `arch/adminpanel/02-etcd-contract.md` §2 строка `/settings/adminpanel/**`:
   заменить строку таблицы на:
   ```
   | `/settings/adminpanel/**` | — | входит в точный набор префиксов запроса `keys` ([../etcdnode/07-api.md](../etcdnode/07-api.md) §2); значения панелью не разбираются: хэш пароля и TLS-материал панели приходят из env (`ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`); формат ключей — [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7 | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7 |
   ```
5. `arch/adminpanel/02-etcd-contract.md` §3:
   - заменить строку 51 про members:
     `members — EtcdStatus.members: id, name, peer/client URLs, признак лидера; alarms — alarms etcd.`
     на
     `members — EtcdStatus.members: id, name, peer_urls, client_urls, is_learner (лидер в PanelMember не хранится — вычисляется из maintenance.leader → LeaderMemberId); alarms — alarms etcd.`;
   - после абзаца «Результат участвует
   в `EtcdStatus` и алертах» (строка 54) добавить пункт:
   ```
   - Маппинг `GET /api/admin-panel/cluster/maintenance` в
     `EtcdStatus.Endpoints`: `url` = `endpoint`, `reachable` = `reachable`,
     `version` = `version`, `dbSizeBytes` = `db_size`, `leaderMemberId` = id
     члена при `leader=true` (иначе `null`), `raftTerm` = `raft_term`,
     `errors` = `errors`; `latencyMs` — длительность запроса
     `GET /api/admin-panel/cluster/maintenance`, применённая к достижимым
     членам; `raftIndex` — `null` (API его не отдаёт); у недостижимого члена
     `latencyMs`/`version`/`dbSizeBytes`/`leaderMemberId`/`raftTerm` — `null`.
   ```
6. `arch/adminpanel/02-etcd-contract.md` §5: после пункта о последнем списке
   discovery (строки 108–113) добавить пункт:
   ```
   - Запрос `keys` тика панели содержит точные префиксы из
     [../etcdnode/07-api.md](../etcdnode/07-api.md) §2 («Тела операций»):
     `/etcd/config`, `/etcd/nodes/`, `/etcd/snapshots`, `/settings/services/`,
     `/settings/adminpanel/`, `/settings/docker/network`, `/workers/api_tls/`;
     значения `/settings/adminpanel/**` и `/settings/docker/network` из этого
     ответа снапшот не разбирает (сеть читает тик настроек панели). Ответ
     разбирается в KV-модель панели: элемент с `error` — `KeyParseError`, не
     отказ тика; прочие несоответствия контракту и ошибки чтения `keys` —
     отказ тика с сохранением прежнего снапшота. Сбой
     `cluster/members`/`cluster/alarms` не отменяет тик: соответствующий
     список пуст, в `errors` активного endpoint добавляется
     `cluster/members: …`/`cluster/alarms: …`; сбой `cluster/maintenance` или
     отсутствие достижимых членов — отказ тика (`etcd-unreachable`).
     В отказе тика `EtcdSnapshot.WorkerEndpoints` и `WorkerHealth` берутся из
     текущего последнего списка discovery.
   ```
7. `arch/adminpanel/03-panels.md` §4, строка 71: заменить
   `| etcd-endpoint-down | warning | endpoint из настроек недоступен |`
   на
   `| etcd-endpoint-down | warning | endpoint из cluster/maintenance (EtcdStatus.Endpoints) недоступен |`.

**TDD-фазы (проверки канона):**
- Красная (до правок):
  `grep -n 'PanelTlsOptions' arch/adminpanel/01-architecture.md` — пусто
  (exit 1); `grep -n 'Хэш — ключ' arch/adminpanel/01-architecture.md` —
  1 строка (есть); `grep -n 'RequestTimeoutSeconds' arch/adminpanel/01-architecture.md`
  — 1 строка (есть); `grep -n 'признак лидера' arch/adminpanel/02-etcd-contract.md`
  — 1 строка (есть); `grep -n 'endpoint из настроек' arch/adminpanel/03-panels.md`
  — 1 строка (есть); `grep -n 'значения панелью не разбираются'
  arch/adminpanel/02-etcd-contract.md` — пусто;
  `grep -n 'применённая к достижимым' arch/adminpanel/02-etcd-contract.md`
  — пусто; `grep -n 'точные префиксы из'
  arch/adminpanel/02-etcd-contract.md` — пусто; `grep -n 'хэш только в etcd'
  arch/adminpanel/README.md` — 1 строка.
- Зелёная (после правок): `grep -n 'PanelTlsOptions' arch/adminpanel/01-architecture.md`
  — 1 строка; `grep -n 'Хэш — ключ' arch/adminpanel/01-architecture.md` — пусто;
  `grep -n 'RequestTimeoutSeconds' arch/adminpanel/01-architecture.md` — пусто;
  `grep -n 'признак лидера' arch/adminpanel/02-etcd-contract.md` — пусто;
  `grep -n 'endpoint из настроек' arch/adminpanel/03-panels.md` — пусто;
  `grep -n 'endpoint из cluster/maintenance' arch/adminpanel/03-panels.md` — 1;
  `grep -n 'значения панелью не разбираются'
  arch/adminpanel/02-etcd-contract.md` — 1 строка;
  `grep -n 'применённая к достижимым' arch/adminpanel/02-etcd-contract.md`
  — 1 строка; `grep -n 'точные префиксы из'
  arch/adminpanel/02-etcd-contract.md` — 1 строка; `grep -n 'хэш только в etcd'
  arch/adminpanel/README.md` — пусто; `git diff --stat -- arch/` — 4 файла;
  `git diff --check` — пусто.

**Критерий готовности/провала:** готово — все 7 правок внесены, grep-гейты
зелёные, ссылки ведут на существующие документы/разделы; провал — правка вне
четырёх файлов `arch/adminpanel/{README,01,02,03}.md`, изменение `arch/etcdnode/**`,
противоречие спеке §4.5/§5.2.

### Задача 1 — Слой данных API панели: локальные модели, парсер ответов, `AdminPanelDataGateway`

**Цель:** создать самостоятельный слой чтения данных секции
`/api/admin-panel/*` (ключи и кластерные метаданные) и его юнит-тесты
(+33 кейса xUnit: 16 методов — 12 `[Fact]` + 4 `[Theory]` с 21 `[InlineData]`);
существующий код этапа 10 не меняется.

**Файлы:**
- создать `src/DataCluster.AdminPanel.Core/PanelKey.cs`;
- создать `src/DataCluster.AdminPanel.Core/ClusterModels.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Api/PanelKeyPrefixes.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Api/AdminPanelApiModels.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Api/AdminPanelApiParser.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Api/IAdminPanelDataGateway.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Api/AdminPanelDataGateway.cs`;
- создать `src/tests/DataCluster.AdminPanel.UnitTests/Api/AdminPanelApiParserTests.cs`
  (9 методов: 5 `[Fact]` + 4 `[Theory]` с 21 `[InlineData]` = 26 кейсов);
- создать `src/tests/DataCluster.AdminPanel.UnitTests/Api/AdminPanelDataGatewayTests.cs`
  (7 `[Fact]` = 7 кейсов).

**Не менять:** существующие production-файлы и тесты (их перевод — задачи 2–4),
`Program.cs`, `csproj` (SDK включает новые файлы; новые ссылки не нужны),
`Directory.Packages.props`, `deploy/**`, `docker/**`, `frontend/**`.

**Точный состав изменений:**

1. `Core/PanelKey.cs`, `Core/ClusterModels.cs`, `Etcd/Api/PanelKeyPrefixes.cs`,
   `Etcd/Api/AdminPanelApiModels.cs`, `Etcd/Api/IAdminPanelDataGateway.cs`,
   `Etcd/Api/AdminPanelDataGateway.cs` — код по §4.1–§4.2; using явно:
   `PanelKey.cs`/`ClusterModels.cs`/`PanelKeyPrefixes.cs` — без using;
   `AdminPanelApiModels.cs` — `using DataCluster.AdminPanel.Core;`;
   `IAdminPanelDataGateway.cs` — `using DataCluster.AdminPanel.Core; using DataCluster.Shared.Core;`;
   `AdminPanelDataGateway.cs` — `using DataCluster.AdminPanel.Core; using DataCluster.Shared.Core; using DataCluster.AdminPanel.Etcd.Workers;`.
2. `Etcd/Api/AdminPanelApiParser.cs` — статические методы `ParseKeys`,
   `ParseMembers`, `ParseAlarms`, `ParseMaintenance` по таблице §4.3; общие
   приватные помощники `TryRoot` (`JsonDocument.Parse`, корень — объект,
   иначе `null`), `TryId` (строка hex → `ulong`, `NumberStyles.AllowHexSpecifier`,
   `CultureInfo.InvariantCulture`), `TryString`, `TryUrls` (массив строк).
   `ParseKeys` при наличии `value_b64` требует строку и валидный base64
   (`Convert.FromBase64String`, `FormatException` → `null`), декодирует UTF-8
   (`Encoding.UTF8.GetString`), ревизии читает как `ulong`-число (отсутствие →
   0, неверный тип → `null`); при наличии одновременно `value_b64` и `error` —
   `null` (не по контракту); при отсутствии `value_b64` и наличии строкового
   `error` добавляет `KeyParseError(key, $"redacted value unavailable: {error}")`;
   иначе `null`. Никаких исключений наружу, кроме уже пойманных. Using файла:
   `using System.Globalization; using System.Text; using System.Text.Json; using DataCluster.AdminPanel.Core;`.
3. `AdminPanelApiParserTests.cs` (9 методов = 26 кейсов; using: `DataCluster.AdminPanel.Core`,
   `DataCluster.AdminPanel.Etcd.Api`):
   1. `ParseKeys_DecodesBase64AndRevisions` — два элемента, в т.ч. кириллица/
      многострочный PEM; `Key`, `Value`, `ModRevision`, `Version`; `Errors`
      пуст; порядок ответа сохранён.
   2. `ParseKeys_ErrorItem_BecomesParseError` — элемент `{"key":"/k","error":"value is not a JSON object; redaction required"}`
      → `Items` без него, `Errors` содержит `KeyParseError` с ключом `/k` и
      причиной, содержащей текст ошибки.
   3. `ParseKeys_InvalidShapeOrBase64_ReturnsNull` — `"{not-json"`, `"{}"`,
      `{"items":{}}`, `{"items":[{"key":"/k","value_b64":"!!!"}]}`,
      `{"items":[{"key":"/k","error":"x","value_b64":"eA=="}]}`,
      `{"items":[{"key":""}]}`, пустая строка → `null`.
   4. `ParseMembers_MapsHexUrlsAndLearner` — `id` `"2a"`/`"000B"` → `42`/`11`,
      `name` непустое / `""`→`null`, `peer_urls`/`client_urls`/`is_learner`;
      порядок сохранён.
   5. `ParseMembers_InvalidHexOrShape_ReturnsNull` — `id:"zz"`, нет `members`,
      `is_learner:"true"`, `peer_urls:[1]`, битый JSON → `null`.
   6. `ParseAlarms_MapsTypes` — `"NOSPACE"`→`NoSpace`, `"CORRUPT"`→`Corrupt`,
      `"NONE"`→`None`, порядок и `MemberId` hex → `ulong`.
   7. `ParseAlarms_UnknownTypeOrInvalidHex_ReturnsNull` — `"alarm":"OTHER"`,
      `member_id:"x"`, нет `alarms` → `null`.
   8. `ParseMaintenance_MapsAllFields` — достижимый лидер (`leader:true`,
      `raft_term:5`, `db_size:1024`, `errors:[]`) и недостижимый
      (`reachable:false`, `version:""`, `db_size:0`, `leader:false`,
      `raft_term:0`, `errors:["status unavailable"]`) → все поля
      `MaintenanceMember`; порядок сохранён.
   9. `ParseMaintenance_InvalidShapeOrTypes_ReturnsNull` — невалидный `id`,
      `db_size` строкой, нет `errors`, `raft_term` отрицательный/дробный,
      битый JSON → `null`.
4. `AdminPanelDataGatewayTests.cs` (7 `[Fact]` = 7 кейсов; использует существующий
   `RecordingGateway` из `Operations/EtcdConfigCommandsTests.cs` в том же
   namespace/сборке; using: `using System.Text.Json; using DataCluster.AdminPanel.Etcd.Api; using DataCluster.AdminPanel.Etcd.Workers;`):
   1. `ReadKeys_PostsPrefixesBodyAndParses` — `RecordingGateway.Result =
      new WorkerApiResult(200, <JSON keys>)`; `var ct =
      TestContext.Current.CancellationToken;` затем `ReadKeysAsync(["/a","/b"], ct)`
      → `SendCalls[0].Method == HttpMethod.Post`, `Path ==
      "/api/admin-panel/keys"`, `JsonSerializer.Serialize(SendCalls[0].Body)
      == """{"prefixes":["/a","/b"]}"""`, `RequestedBy == null`; успех,
      `Items`/`Errors` разобраны.
   2. `ReadMembers_GetsClusterMembers` — путь
      `/api/admin-panel/cluster/members`, метод `Get`, тело `null`, результат
      успешен, `PanelMember` разобран.
   3. `ReadAlarms_GetsClusterAlarms` — путь `/api/admin-panel/cluster/alarms`,
      результат успешен, `PanelAlarm` разобран.
   4. `ReadMaintenance_GetsClusterMaintenance` — путь
      `/api/admin-panel/cluster/maintenance`, результат успешен.
   5. `Non2xx_ReturnsFailedWithStatusInMessage` — `Result = new
      WorkerApiResult(503, "problem")`; `IsSuccess false`, `Error` —
      `InvalidOperationException`, `Message` содержит `GET /api/admin-panel/cluster/members`
      и `HTTP 503`; тело в сообщение не входит.
   6. `MalformedBody_ReturnsFailed` — `200`, тело `"{}"`; `IsSuccess false`,
      `Message` содержит `malformed response`.
   7. `Unavailable_ReturnsFailedWithSameException` — `RecordingGateway.Throw =
      new WorkerApiUnavailableException("etcdnode")`; `IsSuccess false`,
      `Error` — тот же `WorkerApiUnavailableException`.
5. `PanelKeyPrefixesTests` отдельным файлом не нужен: литеральный канонический
   список 7 префиксов и порядок проверяются в `SnapshotRefresherTests` задачи 2
   (`Reads_SeededDomain_And_BuildsSnapshot`: `PanelKeyPrefixes.All.Should().Equal("/etcd/config", "/etcd/nodes/", "/etcd/snapshots", "/settings/services/", "/settings/adminpanel/", "/settings/docker/network", "/workers/api_tls/")`)
   — без сравнения константы самой с собой; интеграционный факт задачи 4
   дополнительно проверяет тело запроса. Счётчики не меняются.

**TDD-фазы:**
- Красная: после добавления обоих тестовых файлов (типы ещё не созданы)
  `dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj
  -c Release --filter "FullyQualifiedName~AdminPanelApiParserTests|FullyQualifiedName~AdminPanelDataGatewayTests"`
  падает на сборке: `CS0246: Не удалось найти тип или имя пространства имён
  "AdminPanelApiParser"` / `"IAdminPanelDataGateway"` / `"PanelKey"` /
  `"PanelMember"`; ни один тест не запускается.
- Зелёная: после шагов 1–4 — `DataCluster.AdminPanel.UnitTests` **155 passed /
  0 failed / 0 skipped** (+33 кейса к 122: 16 методов = 12 `[Fact]` + 4 `[Theory]`
  с 21 `[InlineData]`; фактический счётчик коммита `a46deba` — 155/0/0);
  `git diff --check`.

**Критерий готовности/провала:** готово — новые типы/парсер/клиент созданы,
оба новых файла тестов зелёные, 155/0/0; провал — новый код ссылается на
`DataCluster.Shared.Etcd`/`IEtcdGateway`, меняет существующие файлы, или
парсер бросает необработанное исключение на невалидном ответе.

### Задача 2 — `SnapshotRefresher` и модели снапшота на API-данных; маршруты `/api/admin-panel/*` в `FakeEtcdNodeAgent`

**Цель:** перевести чтение снапшота панели с `IEtcdGateway` на
`IAdminPanelDataGateway` (ключи через `POST /api/admin-panel/keys`, метаданные
через `/cluster/*`), заменить в `Core`/парсерах типы `Shared.Etcd.Client` на
локальные `PanelKey`/`PanelMember`/`PanelAlarm`/`PanelAlarmType`, обновить
`FakeEtcdNodeAgent` и интеграционные тесты так, чтобы они получали данные
панели через реальный HTTPS API. Настройки/auth/HTTPS пока остаются на etcd
(перевод — задача 3); `IEtcdGateway`/`EtcdGateway` в production остаются
только для `PanelSettingsRefresher`.

**Файлы:**
- изменить `src/DataCluster.AdminPanel.Core/EtcdStatus.cs` (типы коллекций,
  убрать `using DataCluster.Shared.Etcd.Client;`);
- изменить `src/DataCluster.AdminPanel.Core/Alerting/Rules/EtcdAlarmRule.cs`
  (`PanelAlarmType`, убрать using `Shared.Etcd`);
- изменить `src/DataCluster.AdminPanel.Core/Alerting/Rules/EtcdEndpointDownRule.cs`
  (XML-комментарий, message и remedy — endpoint из `cluster/maintenance`);
- изменить `src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs`
  (message — чтение данных и проксирование config/мутаций недоступны, снапшот
  остаётся прежним);
- изменить `src/DataCluster.AdminPanel.Core/DataCluster.AdminPanel.Core.csproj`
  (удалить `ProjectReference` на `DataCluster.Shared.Etcd`);
- изменить парсеры `src/DataCluster.AdminPanel.Etcd/Parsing/EtcdDomainParser.cs`,
  `EtcdSnapshotsParser.cs`, `ServicesParser.cs`, `WorkerCertParser.cs`
  (`Kv` → `PanelKey`; удалить `using DataCluster.Shared.Etcd.Client;`,
  существующий `using DataCluster.AdminPanel.Core;` оставить — второй такой
  же using не добавлять);
- переписать `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` по §4.4;
- изменить `src/DataCluster.AdminPanel.Api/Program.cs` (добавить
  `using DataCluster.AdminPanel.Etcd.Api;` и регистрации
  `AdminPanelDataGateway`/`IAdminPanelDataGateway`; строки 47–54 с
  `EtcdGateway` пока не трогать);
- юнит-тесты: `CoreSnapshotTests.cs`, `Alerting/EtcdAlarmRuleTests.cs`,
  `Inspection/EtcdMapperTests.cs`, `Etcd/SnapshotBuilderTests.cs`,
  `Certs/CertificateCheckServiceTests.cs`, `Parsing/EtcdDomainParserTests.cs`,
  `Parsing/EtcdSnapshotsParserTests.cs`, `Parsing/ServicesParserTests.cs`,
  `Parsing/WorkerCertParserTests.cs`, `Etcd/SnapshotRefresherTests.cs`;
- интеграционные тесты: создать `FakeAdminPanelBackend.cs`,
  `PanelApiTestKit.cs`; изменить `FakeEtcdNodeAgent.cs`,
  `EtcdContainerFixture.cs`; адаптировать `AuthIntegrationTests.cs`,
  `ApiGuardIntegrationTests.cs`, `HealthzIntegrationTests.cs`,
  `CertChecksIntegrationTests.cs`, `EtcdSnapshotIntegrationTests.cs`,
  `WorkerApiIntegrationTests.cs`.

**Не менять:** `PanelSettingsRefresher.cs`, `PanelSettingsParser.cs`,
`PanelSettingsSnapshot.cs`, `PanelSettingsStore.cs`, `AdminAuthenticator.cs`,
`PanelTlsLoader.cs`, `AuthOptions.cs`, `EtcdOptions.cs`, `appsettings.json`,
`EtcdConfigCommands.cs`, `WorkerCommands.cs`, `OperationsModule.cs`,
`IWorkerApiGateway.cs`, `WorkerApiGateway.cs`, `frontend/**`,
`DataCluster.Shared.*`, `DataCluster.EtcdNode.*`.

**Точный состав изменений:**

1. `EtcdStatus.cs`: `IReadOnlyList<PanelMember> Members`,
   `IReadOnlyList<PanelAlarm> Alarms` (остальные поля без изменений);
   `using DataCluster.Shared.Etcd.Client;` удалить.
   `EtcdAlarmRule.cs`: `public static string AlarmTypeName(PanelAlarmType type)`
   с прежним switch (`PanelAlarmType.NoSpace/Corrupt`), using удалить;
   XML-комментарий строки 5 обновить на `/api/admin-panel/cluster/alarms`.
   `Core.csproj`: удалить строку `<ProjectReference Include="..\DataCluster.Shared.Etcd\DataCluster.Shared.Etcd.csproj"/>`.
2. Парсеры: сигнатуры
   `EtcdDomainParser.Parse(PanelKey? configKv, IReadOnlyList<PanelKey> nodeKvs)`,
   `EtcdSnapshotsParser.Parse(PanelKey? kv)`,
   `ServicesParser.Parse(IReadOnlyList<PanelKey> kvs)`,
   `WorkerCertParser.Parse(string key, PanelKey? kv, bool extractClientCa = false)`;
   тело не меняется (свойства `Key`/`Value` те же); в каждом из четырёх
   файлов удалить строку `using DataCluster.Shared.Etcd.Client;`; существующий
   `using DataCluster.AdminPanel.Core;` (строка 1 в первых трёх,
   `WorkerCertParser.cs:4`) оставить без добавления второго такого using
   (иначе CS0105 при `TreatWarningsAsErrors=true`).
3. `SnapshotRefresher.cs` — заменить целиком по §4.4:
   using: добавить `using DataCluster.AdminPanel.Etcd.Api;`, удалить
   `using DataCluster.Shared.Etcd.Client;`; остальные using прежние
   (`System.Diagnostics`, `DataCluster.AdminPanel.Core`,
   `DataCluster.AdminPanel.Core.Alerting`, `Etcd.Discovery`, `Etcd.Parsing`,
   `Etcd.Workers`, `Shared.Core`, `Shared.Core.HealthChecks`,
   `Microsoft.Extensions.Hosting/Logging/Options`);
   - поля `_lastRead` → `Dictionary<string, IReadOnlyList<PanelKey>>?`,
     `_lastAlarms` → `IReadOnlyList<PanelAlarm>?`, добавить
     `_lastKeyErrors` (`IReadOnlyList<KeyParseError>?`);
   - в `RefreshOnceAsync`: убрать `endpoints`/`IsValidEndpoint`/`_endpointsWarned`,
     `StatusOfAsync`, `WithFailoverAsync`, `ReadPrefixAsync`, `EtcdEndpointFailover`;
     реализовать шаги §4.4 (maintenance → statuses/alive/active → keys/members/
     alarms → grouping `Prefix(items, prefix)` через
     `k.Key.StartsWith(prefix, StringComparison.Ordinal)` → metaErrors/etcd →
     TickUnchanged → парсеры → `keys.Value.Errors` в parseErrors →
     SnapshotBuilder.Build → RememberTick);
   - `private static EtcdEndpoint ToEndpoint(MaintenanceMember m, double latencyMs)`
     по таблице §4.4;
   - `FailTick(EtcdSnapshot? previous, IReadOnlyList<EtcdEndpoint> statuses,
     DateTimeOffset now, string reason, IReadOnlyList<WorkerEndpoint> discovered)`:
     `etcd = new EtcdStatus(false, statuses, previous?.EtcdStatus.Members ?? [],
     previous?.EtcdStatus.Alarms ?? [], null, previous?.EtcdStatus.QuorumSuspected ?? false,
     now, (previous?.EtcdStatus.ConsecutiveFailures ?? 0) + 1)`;
     `failed = new EtcdSnapshot(previous?.BuiltAtUtc ?? now, etcd,
     previous?.Domain, previous?.SnapshotExport, previous?.WorkerCerts ?? [],
     previous?.ApiClientServices ?? [], previous?.ServerClientCaPem, discovered,
     LiveHealth(discovered, healthStore.Current), [], previous?.ParseErrors ?? [])`;
      `RememberTick`/`TickUnchanged` типизировать `PanelKey`/`PanelMember`/
      `PanelAlarm`; `IsRaftError`/`EffectiveIntervalSeconds` без изменений;
      `RememberTick` запоминает `keys.Value.Errors` в `_lastKeyErrors`,
      `TickUnchanged` сравнивает `keys.Value.Errors.SequenceEqual(_lastKeyErrors)`
      вместе с reads/members/alarms/statuses (изменение только redaction-ошибок
      → пересборка снапшота и обновление `ParseErrors`);
      в `FailTick`: `var error = Result.Failed(new InvalidOperationException(reason));`
      вместо `new EtcdUnreachableException(reason)`; тип
      `EtcdUnreachableException` из файла удалить;
   - `ExecuteAsync`: fallback 3 с и warning `"AdminPanel:Etcd:RefreshIntervalSeconds
     <= 0 — using 3 s"` остаются.
4. `Program.cs`: после регистрации `DiscoveryPoller`/`WorkerTlsMaterial`
   (строки 43–45) добавить:
   ```csharp
   builder.Services.AddSingleton<AdminPanelDataGateway>();
   builder.Services.AddSingleton<IAdminPanelDataGateway>(sp => sp.GetRequiredService<AdminPanelDataGateway>());
   ```
5. Юнит-тесты:
   - `CoreSnapshotTests.cs`, `Alerting/EtcdAlarmRuleTests.cs`,
     `Inspection/EtcdMapperTests.cs`, `Etcd/SnapshotBuilderTests.cs` — убрать
     `using DataCluster.Shared.Etcd.Client;`; `new EtcdMember(...)` →
     `new PanelMember(...)` (только `CoreSnapshotTests.cs:69`),
     `new EtcdAlarm(42, EtcdAlarmType.NoSpace)` → `new PanelAlarm(42,
     PanelAlarmType.NoSpace)` (`EtcdAlarmRuleTests.cs:18`, `EtcdMapperTests.cs:17`);
     счётчики фактов без изменений.
   - `Certs/CertificateCheckServiceTests.cs` — удалить `using
     DataCluster.Shared.Etcd.Client;` (строка 7); существующий `using
     DataCluster.AdminPanel.Core;` (строка 3) оставить, второй не добавлять;
     `new Kv(...)` → `new PanelKey(...)` (строка 30); 6 фактов.
   - `Parsing/*Tests.cs`: `Kv` → `PanelKey`, `using Shared.Etcd.Client` убрать;
     `EtcdSnapshotsParserTests.cs` и `ServicesParserTests.cs` добавить
     `using DataCluster.AdminPanel.Core;`; `EtcdDomainParserTests.cs` и
     `WorkerCertParserTests.cs` Core уже имеют; счётчики 4/4/1/3 без изменений.
   - `Etcd/SnapshotRefresherTests.cs` — переписать `StubEtcdGateway` в
     `StubAdminPanelDataGateway : IAdminPanelDataGateway` (в словаре ключей
     возвращает `PanelKey` с `ModRevision=1`; поля-переключатели `FailKeys`,
     `FailMembers`, `FailAlarms`, `FailMaintenance`; свойства `Members`,
     `Alarms`, `Maintenance` со значениями по умолчанию: один лидер
     `PanelMember(42,"etcd1",["http://peer"],["http://client"])`, пустые
     `Alarms`, `[new MaintenanceMember(42,"http://etcd1:2379",true,"3.5.21",1024,true,1,[])]`;
     `LastPrefixes` запоминает переданный список; `public List<KeyParseError>
     KeyErrors { get; } = [];` добавляется в `Errors` возвращаемого
     `KeysReadResult`: `new KeysReadResult(items, [.. KeyErrors])`). Все конструкторы
     `SnapshotRefresher` — `new(data, new AlertEngine(...), store, health,
     discovery, Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
     new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance)`
     (без `Endpoints`). Старое `StubEtcdGateway` (класс `IEtcdGateway`)
     временно оставить в конце файла до задачи 3 — им ещё пользуется
     `Settings/PanelSettingsRefresherTests.cs`; `using
     DataCluster.Shared.Etcd.Client;` в файле остаётся только ради него.
     Добавить `using DataCluster.AdminPanel.Etcd.Api;` (типы
     `KeysReadResult`/`MaintenanceMember` стаба); остальные using прежние
     (`DataCluster.AdminPanel.Core`, `DataCluster.Shared.Core`,
     `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options`).
     Факты (15):
     1. `Reads_SeededDomain_And_BuildsSnapshot` (обновлён) — сиды словаря;
        дополнительно литеральная проверка канона 07 §2:
        `PanelKeyPrefixes.All.Should().Equal("/etcd/config", "/etcd/nodes/", "/etcd/snapshots", "/settings/services/", "/settings/adminpanel/", "/settings/docker/network", "/workers/api_tls/");`
        и `data.LastPrefixes.Should().Equal(PanelKeyPrefixes.All)`;
        остальные проверки прежние (Domain, WorkerEndpoints, WorkerCerts,
        `ServerClientCaPem`, ApiClientServices, SnapshotExport, WorkerHealth,
        `ParseErrors` пуст); `EtcdStatus.Reachable true`.
     2. `Maintenance_PartiallyReachable_MapsEndpoints` (заменяет
        `EndpointDown_FailsOver_OnSecondEndpoint`) — `Maintenance` из двух
        членов: достижимый лидер `http://etcd1:2379` и недостижимый
        `http://etcd2:2379` с `["status unavailable"]`; один тик: `IsSuccess
        true`, `Endpoints` 2, первый `Reachable`, `Version "3.5.21"`,
        `DbSizeBytes 1024`, `LeaderMemberId 42`, `RaftIndex null`,
        `RaftTerm 1`, `LatencyMs` не null; второй `Reachable false` с
        `LatencyMs/Version/DbSizeBytes/LeaderMemberId/RaftTerm == null` и
        прежними `Errors`; `ActiveEndpoint "http://etcd1:2379"`.
     3. `AllEndpointsDead_KeepsPreviousSnapshot_AndCountsFailures` — после
        успешного тика `FailMaintenance = true`; два тика неуспешны;
        `BuiltAtUtc`/`Domain` прежние; `Reachable false`;
        `ConsecutiveFailures == 2`.
     4. `BrokenKey_GoesToParseErrors` — сид `{"/etcd/config":"{not-json",
        "/settings/services/bad/api-client":"maybe"}`; прежние проверки
        `ParseErrors` по обоим ключам; `IsSuccess true`.
     5. `HealthStoreChanges_AreAppliedOnUnchangedTick` — без изменений
        сценария (конструктор/типы обновлены).
     6. `DiscoveryListChange_IsAppliedOnUnchangedTick` — без изменений
        сценария (конструктор/типы обновлены).
     7. `KeysReadFailed_FailsTick_KeepsPreviousData` — после успешного тика
        `FailKeys = true`; тик неуспешен; `Domain`/`WorkerCerts` прежние
        (same reference), `Reachable false`, `ConsecutiveFailures == 1`.
     8. `MembersFailure_KeepsTickSuccess_AddsMetaError` — `FailMembers = true`,
        `Alarms = [new PanelAlarm(42, PanelAlarmType.NoSpace)]`; тик успешен;
        `EtcdStatus.Members` пуст; `Alarms` содержит тревогу; у активного
        endpoint `Errors` содержит строку, начинающуюся с `"cluster/members: "`;
        `QuorumSuspected` считается по reachable endpoint.
     9. `AlarmsFailure_KeepsTickSuccess_AddsMetaError` — `FailAlarms = true`;
        тик успешен; `Alarms` пуст; `Errors` активного endpoint содержит
        `"cluster/alarms: "`; members применены.
     10. `MaintenanceFailure_KeepsPreviousSnapshotAndCountsFailures` —
         `FailMaintenance = true` после успешного тика; тик неуспешен;
         `EtcdStatus.Endpoints` пуст в этом тике, прежние Domain/certs сохранены;
         `ConsecutiveFailures == 1`.
     11. `ClusterMetadata_MapsLeaderAlarmsAndEndpoints` — `Members` два члена
         (один learner), `Alarms` `NoSpace` + `Corrupt`, `Maintenance` два
         члена (лидер/не лидер); проверить `EtcdStatus.Members` (hex→ulong,
         IsLearner), `Alarms`, `Endpoints`, `LeaderMemberId` только у члена с
         `leader=true`, `ActiveEndpoint` = первый достижимый.
     12. `AllReachableWithoutLeader_SuspectsQuorum` — все maintenance
         `Reachable=true`, `Leader=false`, `RaftTerm=1` (или `Leader=true`,
         `RaftTerm=0`) → `QuorumSuspected true`; затем с лидером и термином —
         `false`.
     13. `RedactedKeyError_GoesToParseErrors` — в `data.KeyErrors` добавлен
         `new KeyParseError("/workers/api_tls/etcdnode",
         "redacted value unavailable: value is not a JSON object; redaction required")`;
         `StubAdminPanelDataGateway` возвращает его в `KeysReadResult.Errors`;
         тик успешен, `ParseErrors` содержит эту запись, остальные данные
         собраны.
     14. `FailTick_UsesCurrentDiscoveryList` — первый успешный тик с
         `discovery=[n1]`, затем `discovery.Replace([])` и `FailMaintenance=true`;
         второй тик неуспешен; `store.Current.WorkerEndpoints` пуст,
         `WorkerHealth` пуст; с `AlertEngine([new WorkerApiUnreachableRule()])`
         алерт `worker-api-unreachable:etcdnode` присутствует. (На старой
         логике `FailTick` сохранил бы `[n1]` — красный.)
     15. `RedactionErrorAppearsOrDisappears_RebuildsSnapshot` — первый тик с
         пустым `data.KeyErrors`: `ParseErrors` пуст; добавить в `data.KeyErrors`
         `new KeyParseError("/workers/api_tls/etcdnode", "redacted value
         unavailable: value is not a JSON object; redaction required")` без
         изменения ключей/членов/тревог/endpoint'ов → следующий тик
         пересобирает снапшот, `ParseErrors` содержит эту запись; очистить
         `KeyErrors` → следующий тик снова пересобирает, `ParseErrors` пуст
         (не остаётся устаревшим). Без участия `keys.Value.Errors` в
         `TickUnchanged` — красный (старый `ParseErrors` сохраняется).
6. Интеграционная инфраструктура:
   - новый `FakeAdminPanelBackend.cs` (namespace
     `DataCluster.AdminPanel.IntegrationTests`):
     ```csharp
     using System.Collections.Concurrent;

     public sealed class FakeAdminPanelBackend
     {
         public FakeAdminPanelBackend(IReadOnlyDictionary<string, string>? keys = null) { ... }
         public Dictionary<string, string> Keys { get; } = new(StringComparer.Ordinal);
         public string MembersJson { get; set; } = """{"members":[{"id":"2a","name":"etcd1","peer_urls":["http://etcd1:2380"],"client_urls":["http://etcd1:2379"],"is_learner":false}]}""";
         public string AlarmsJson { get; set; } = """{"alarms":[]}""";
         public string MaintenanceJson { get; set; } = """{"members":[{"id":"2a","endpoint":"http://etcd1:2379","reachable":true,"version":"3.5.21","db_size":1024,"leader":true,"raft_term":1,"errors":[]}]}""";
         public string EffectiveConfigJson { get; set; } = """{"source":"etcd","docker":{"mode":"docker"}}""";
         public int KeysStatus { get; set; } = 200;
         public int MembersStatus { get; set; } = 200;
         public int AlarmsStatus { get; set; } = 200;
         public int MaintenanceStatus { get; set; } = 200;
         public int ConfigPutStatus { get; set; } = 200;
         public ConcurrentBag<string[]> KeyRequests { get; } = new();
         public ConcurrentBag<string> Routes { get; } = new();
         public string? LastConfigBody { get; set; }
     }
     ```
     (конструктор копирует `keys` в `Keys`; для каждого запроса маршрут
     добавляется в потокобезопасную `Routes`; `KeyRequests` хранит копию
     массива `prefixes`; обе коллекции — `ConcurrentBag<T>`, т. к. панель шлёт
     keys/members/alarms параллельно (`SnapshotRefresher`); `Keys` и статусы
     между тиками во время запроса не меняются).
   - `FakeEtcdNodeAgent.cs`: `StartAsync(string serverCertPem, string
     serverKeyPem, string clientCaPem, FakeAdminPanelBackend? adminPanel = null)`
     (по умолчанию `new FakeAdminPanelBackend()`); свойство
     `public FakeAdminPanelBackend AdminPanel { get; }`; новые защищённые
     (проверка `context.Connection.ClientCertificate is null` → 401) маршруты
     по §4.6: `POST /api/admin-panel/keys`, `GET /api/admin-panel/cluster/members|alarms|maintenance`,
     `GET/PUT /api/admin-panel/config` (GET → `EffectiveConfigJson` 200;
     PUT → читает тело в `AdminPanel.LastConfigBody`, возвращает
     `Results.StatusCode(AdminPanel.ConfigPutStatus)`). Старые маршруты
     `/healthz`, `/api/discovery/nodes`, `/api/config`, `/api/etcd/config`,
     `/api/restart` временно остаются (их удалит задача 4). Добавить using
     `System.Text` (кодирование UTF-8/base64) и `System.Text.Json` (разбор
     тела `prefixes`).
   - `EtcdContainerFixture.cs`: добавить
     `private readonly Dictionary<string, string> _keys = new(StringComparer.Ordinal);`,
     `public IReadOnlyDictionary<string, string> Keys => _keys;`; в `PutAsync`
     после успеха `_keys[key] = value;`, в `DeleteKeyAsync` —
     `_keys.Remove(key);`. `PanelFactory` становится
     `PanelFactory(string agentUrl, EtcdContainerFixture fixture)`:
     `UseSetting("AdminPanel:Etcd:Endpoints:0", fixture.Endpoint)` (временно,
     до задачи 3), `UseSetting("AdminPanel:Api:Endpoints:0", agentUrl)`,
     `UseSetting("AdminPanel:Api:Tls:client_cert", fixture.ClientCertPem)`,
     `...client_key` = `fixture.ClientKeyPem`, `...client_ca_pem` =
     `fixture.CaPem`, `AdminPanel:Etcd:RefreshIntervalSeconds=1`,
     `AdminPanel:Auth:CookieSecurePolicy=None`; в `ConfigureTestServices`:
     `services.RemoveAll<IHostedService>(); services.RemoveAll<IDiscoveryStore>();
     var d = new DiscoveryStore(); d.Replace([new WorkerEndpoint("etcd-node-1",
     agentUrl, 1759330000)]); services.AddSingleton<IDiscoveryStore>(d);`
     (using `Microsoft.Extensions.DependencyInjection.Extensions`,
     `Microsoft.Extensions.Hosting`, `DataCluster.AdminPanel.Etcd.Discovery`).
   - новый `PanelApiTestKit.cs` (namespace IntegrationTests; using:
     `DataCluster.AdminPanel.Etcd`, `DataCluster.AdminPanel.Etcd.Discovery`,
     `DataCluster.AdminPanel.Etcd.Workers`,
     `Microsoft.Extensions.DependencyInjection`,
     `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options`):
     ```csharp
     internal static class PanelApiTestKit
     {
         public static ServiceProvider Provider(string certPem, string keyPem, string caPem)
         {
             var material = new WorkerTlsMaterial(
                 Options.Create(new ApiTlsOptions { ClientCert = certPem, ClientKey = keyPem, ClientCaPem = caPem }),
                 NullLogger<WorkerTlsMaterial>.Instance);
             var services = new ServiceCollection();
             services.AddHttpClient(WorkerApiGateway.HttpClientName)
                 .ConfigurePrimaryHttpMessageHandler(() => new WorkerTlsHandler(material));
             return services.BuildServiceProvider();
         }

         public static WorkerApiGateway Gateway(IDiscoveryStore discovery, ServiceProvider provider)
             => new(Options.Create(new WorkerApiOptions()),
                 provider.GetRequiredService<IHttpClientFactory>(), discovery);
     }
     ```
     (`ServiceProvider` используется как `using var provider = ...`.)
   - `AuthIntegrationTests`, `ApiGuardIntegrationTests`,
     `HealthzIntegrationTests`: в начале теста (в try)
     `await using var agent = await FakeEtcdNodeAgent.StartAsync(fixture.ServerCertPem,
     fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));`
     и `await using var factory = new PanelFactory(agent.Url, fixture);`
     (в `AuthIntegrationTests` — для обоих factory; `Healthz` — агент
     стартует, `EnsureRefreshedAsync` не вызывается). Остальные строки не
     меняются; счётчики 1/1/1.
   - `EtcdSnapshotIntegrationTests`: старт `agent` с
     `new FakeAdminPanelBackend(fixture.Keys)`; `discovery` с `agent.Url`;
     добавить `using DataCluster.AdminPanel.Etcd.Api;`;
     `using var provider = PanelApiTestKit.Provider(fixture.ClientCertPem,
     fixture.ClientKeyPem, fixture.CaPem); var gateway =
     PanelApiTestKit.Gateway(discovery, provider); var data = new
     AdminPanelDataGateway(gateway);` `SnapshotRefresher` — новый конструктор
     (maintenance/keys через `data`, `Options.Create(new EtcdOptions
     { RefreshIntervalSeconds = 1 })`, `TimeProvider.System`); проверки
     прежние (включая `ServerClientCaPem == fixture.CaPem`). 1 факт.
   - `CertChecksIntegrationTests`: старт `agent` с backend `fixture.Keys`;
     добавить `using DataCluster.AdminPanel.Etcd.Api;`; создать
     `var discovery = new DiscoveryStore(); discovery.Replace([new WorkerEndpoint("etcd-node-1", agent.Url, 1759330000)]);`
     (существующий пустой `new DiscoveryStore()` заменить) до создания
     `data`/`PanelApiTestKit.Gateway(discovery, provider)`;
     `settingsRefresher` пока старый `new PanelSettingsRefresher(
     fixture.NewGateway(), settings, Options.Create(new EtcdOptions { Endpoints
     = [fixture.Endpoint] }), NullLogger...)` (временно до задачи 3);
     `snapshotRefresher` — новый конструктор с `data` из
     `PanelApiTestKit`/`AdminPanelDataGateway` (as above), без старого
     `fixture.NewGateway()`; остальные проверки (зелёные → красный без own
     cert) прежние. 1 факт.
   - `WorkerApiIntegrationTests`: старт `agent` с backend `fixture.Keys`
     (server certs прежние); добавить `using DataCluster.AdminPanel.Etcd.Api;`;
     существующий `discovery` уже заполнен `new WorkerEndpoint("etcd-node-1",
     agent.Url, 1759330000)` (строки 24–25) — использовать его для
     `PanelApiTestKit.Gateway(discovery, provider)`, не заменять пустым;
     `settingsRefresher` пока старый (etcd, как в
     `CertChecks`); `snapshotRefresher` — новый конструктор с `data` через
     `PanelApiTestKit`; `gateway` для вызовов агента — уже существующий
     `new WorkerApiGateway(Options.Create(new WorkerApiOptions()),
     provider.GetRequiredService<IHttpClientFactory>(), discovery)` (проверяет
     mTLS/failover; вызовы `SendToAsync("/api/restart")` и
     `SendAsync("/api/config")` пока остаются — их заменит задача 4);
     `wrongGateway` — тот же тип с `wrongMaterial` (новый конструктор уже
     без `fixture.NewGateway()`); финальная часть с `discovery.Replace([])`:
     `RefreshOnceAsync` теперь возвращает `IsSuccess == false` (API недоступен
     → `FailTick`), но `store.Current!.Alerts` содержит
     `worker-api-unreachable:etcdnode` (благодаря обновлению `FailTick` из §4.4);
     `commands.EffectiveConfigAsync` по-прежнему `Failed` с
     `WorkerApiUnavailableException`. 1 факт.
7. Правила алертов (runtime-тексты, без изменения логики `Evaluate`):
   - `EtcdEndpointDownRule.cs`: строка 3 XML-комментарий
     `/// <summary>etcd-endpoint-down (warning): endpoint из cluster/maintenance (EtcdStatus.Endpoints) недоступен.</summary>`;
     message (строка 18) заменить на
     `$"etcd member unavailable: {endpoint.Url}"`; hint (строка 21) заменить на
     `"etcd member not responding: the panel reads via EtcdNode API, but quorum and performance depend on all members"`;
     remedy (строка 23) заменить на
     `"check the etcd containers and the network; an endpoint taken out of the cluster must leave the cluster membership (member list), not panel settings"`.
     Условие `snapshot.EtcdStatus.Endpoints.Where(e => !e.Reachable)` и
     `AlertRemedy.OperatorRunbook` не меняются.
   - `WorkerApiUnreachableRule.cs`: message (строка 20) заменить на
     `"EtcdNode API unreachable: discovery list is empty — data reads (keys/cluster) and contour membership mutations/config proxy return 503; snapshot stays previous"`.
     Условие `snapshot.WorkerEndpoints.Count > 0`, severity/target/remedy не
     меняются.

**TDD-фазы:**
- Красная: после внесения правок тестов до реализации — сборка
  `DataCluster.AdminPanel.UnitTests`/`IntegrationTests` падает:
  `CS1503: аргумент 1: не удаётся преобразовать из
  "DataCluster.AdminPanel.UnitTests.StubAdminPanelDataGateway" в
  "DataCluster.Shared.Etcd.Client.IEtcdGateway"`,
  `CS0029: Не удаётся неявно преобразовать тип "PanelMember" в "EtcdMember"`
  (или обратно) в `CoreSnapshotTests`/`EtcdStatus`; новые факты
  `FailTick_UsesCurrentDiscoveryList`, `KeysReadFailed_...`,
  `MembersFailure_...` после минимальной адаптации конструктора (до изменения
  логики `SnapshotRefresher`) падают на утверждениях:
  `Expected store.Current.WorkerEndpoints to be empty, but found [n1]` и
  `Expected result.IsSuccess to be True, but found False`.
- Зелёная: после шагов 1–7 — `DataCluster.AdminPanel.UnitTests` **164 passed
  / 0 failed / 0 skipped** (+9 `[Fact]`-кейсов к 155: 8 исходного объёма
  задачи 2 → 163 на коммите задачи 2 + 1 факт 15 правки N2 `fd01726` → 164);
  `DataCluster.AdminPanel.IntegrationTests`
  — **9 passed / 0 failed / 0 skipped** (существующие адаптированы, новых
  фактов нет); Release-сборка `src/DataCluster.slnx` 0/0; `git diff --check`.

**Критерий готовности/провала:** готово — `SnapshotRefresher` не использует
`IEtcdGateway`/`EtcdGateway`/`Shared.Etcd`, 164/0/0 unit (163 до правки N2
`fd01726`), 9/0/0 integration,
`FakeEtcdNodeAgent` отвечает на `/api/admin-panel/*` по реальному HTTPS/mTLS;
правила `EtcdEndpointDownRule`/`WorkerApiUnreachableRule` не ссылаются на
удалённые настройки и не обещают неизменность чтения данных; провал — в
`SnapshotRefresher`/`Core`/парсерах остались типы `Shared.Etcd` (включая
`EtcdUnreachableException` в `SnapshotRefresher.FailTick` — должна быть
`InvalidOperationException`),
интеграция падает, или `keys` запрашивается не полным набором
`PanelKeyPrefixes.All`.

### Задача 3 — Настройки/auth/HTTPS из env, удаление etcd-клиента из production панели

**Цель:** `PanelSettingsRefresher` читает сеть через `keys`, хэш пароля и
серт/ключ панели — из env (`AuthOptions.PasswordHash`, `PanelTlsOptions`);
из production-проектов `AdminPanel.Api/Core/Etcd` полностью удаляются
`IEtcdGateway`/`EtcdGateway`/`DataCluster.Shared.Etcd`, `EtcdOptions.Endpoints`
и `RequestTimeoutSeconds`; тесты и `PanelFactory` переводятся на итоговую
схему.

**Файлы:**
- создать `src/DataCluster.AdminPanel.Api/Https/PanelTlsOptions.cs`;
- изменить `src/DataCluster.AdminPanel.Api/Auth/AuthOptions.cs`;
- изменить `src/DataCluster.AdminPanel.Api/Auth/AdminAuthenticator.cs`;
- изменить `src/DataCluster.AdminPanel.Api/Https/PanelTlsLoader.cs`;
- изменить `src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs`
  (только комментарий);
- изменить `src/DataCluster.AdminPanel.Api/Program.cs`;
- изменить `src/DataCluster.AdminPanel.Api/appsettings.json`;
- изменить `src/DataCluster.AdminPanel.Etcd/SnapshotBuilder.cs` (только
  удалить `using DataCluster.Shared.Etcd.Client;`, сигнатура `Build` не
  меняется);
- изменить `src/DataCluster.AdminPanel.Etcd/EtcdOptions.cs`;
- изменить `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs`,
  `PanelSettingsParser.cs`, `PanelSettingsSnapshot.cs`;
- изменить `src/DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj`
  (удалить `ProjectReference` на `DataCluster.Shared.Etcd`);
- изменить `src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj`
  (добавить прямой `ProjectReference` на `..\..\DataCluster.Shared.Etcd\DataCluster.Shared.Etcd.csproj`
  для тестового харнесса/фикстуры; глобальный `Using` оставить);
- юнит-тесты: `Settings/PanelSettingsRefresherTests.cs`,
  `Settings/PanelSettingsParserTests.cs`, `Settings/PanelSettingsStoreTests.cs`,
  `Auth/AdminAuthenticatorTests.cs`, `Auth/AdminLoginServiceTests.cs`,
  `Https/PanelTlsLoaderTests.cs`, `Program/AdminPanelEnvironmentSourceTests.cs`,
  `Program/ApiOptionsTests.cs`, `Etcd/SnapshotRefresherTests.cs` (удалить
  временный `StubEtcdGateway` и `using DataCluster.Shared.Etcd.Client;`);
- интеграционные тесты: `EtcdContainerFixture.cs` (PanelFactory удаляет
  etcd-настройку), `CertChecksIntegrationTests.cs`,
  `WorkerApiIntegrationTests.cs` (перевод `settingsRefresher` на `data`).

**Не менять:** `EtcdConfigCommands.cs`, `WorkerCommands.cs`,
`OperationsModule.cs`, `IWorkerApiGateway.cs`, `WorkerApiGateway.cs`,
`FakeEtcdNodeAgent.cs`, `FakeAdminPanelBackend.cs`, `PanelApiTestKit.cs`,
`Auth/AuthModule.cs`, `LoginRateLimiter.cs`, `Https/PanelTlsStore.cs`,
`frontend/**`, `DataCluster.EtcdNode.*`, `DataCluster.Shared.*` (только снятие
ссылок из проектов панели).

**Точный состав изменений:**

1. `Https/PanelTlsOptions.cs`:
   ```csharp
   using DataCluster.Shared.Core.DI;

   namespace DataCluster.AdminPanel.Api.Https;

   /// <summary>Серт и ключ HTTPS панели из env контейнера (AdminPanel:Tls):
   /// ADMINPANEL_TLS__CERT/KEY; читаются один раз при старте.</summary>
   [Config("AdminPanel:Tls")]
   public sealed class PanelTlsOptions
   {
       public string? Cert { get; set; }
       public string? Key { get; set; }
   }
   ```
2. `Auth/AuthOptions.cs`: добавить `using Microsoft.Extensions.Configuration;`
   и свойство:
   ```csharp
   /// <summary>Хэш пароля из env ADMINPANEL_AUTH__PASSWORD_HASH (ключ password_hash).</summary>
   [ConfigurationKeyName("password_hash")]
   public string? PasswordHash { get; set; }
   ```
3. `Auth/AdminAuthenticator.cs`: конструктор
   `(PanelSettingsStore settings, IOptions<AuthOptions> auth, ILogger<AdminAuthenticator> logger)`
   (`using Microsoft.Extensions.Options;`); логика по §4.5; прежние тексты
   предупреждений сохранить (первый — при `current is null`, второй — при
   отсутствии/невалидности сети или хэша); убрать `current.PasswordHashValid`.
   Обновить XML-комментарий строки 7 («Проверка пароля единственного админа;
   хэш и сеть — только из etcd») на «Проверка пароля единственного админа;
   хэш — из env (`AuthOptions.PasswordHash`), сеть — из API EtcdNode
   (`PanelSettingsStore`)» (поведение не меняется).
4. `Https/PanelTlsLoader.cs`: конструктор
   `(IOptions<PanelTlsOptions> tls, PanelTlsStore store, ILogger<PanelTlsLoader> logger)`;
   убрать `EtcdOptions`/`PanelSettingsStore`/`PeriodicTimer`; `ExecuteAsync`
   вызывает `LoadOnce()` и возвращает `Task.CompletedTask`; `LoadOnce` берёт
   `tls.Value.Cert/Key`; остальная логика (проверка пустоты → `Publish(null,
   "missing")`, `IsSameMaterial`, `TlsMaterial.LoadPemPair`, перехват
   `ArgumentException/CryptographicException/FormatException` с прежним
   warning-шаблоном `logger.LogWarning("panel TLS material is broken — HTTPS
   certificate is not published: {Reason}", e.Message);` — существующий
   `{Reason}`=`e.Message` сохраняется, шаблон не меняется) без изменений.
   Обновить XML-комментарий строк 10–13 («Загружает серверный серт панели из
   /settings/adminpanel/tls/{cert,key}...») на «Загружает серверный серт
   панели из env контейнера (`PanelTlsOptions`: `ADMINPANEL_TLS__CERT/KEY`)
   один раз при старте и публикует в `PanelTlsStore`; битая пара не
   публикуется» (без изменения поведения).
5. `Settings/PanelSettingsSnapshot.cs`:
   ```csharp
   namespace DataCluster.AdminPanel.Etcd.Settings;

   public sealed record PanelSettingsSnapshot(string? Network)
   {
       public bool NetworkValid => !string.IsNullOrWhiteSpace(Network);
   }
   ```
   (XML-комментарий: только сеть `/settings/docker/network`; хэш и TLS — env).
6. `Settings/PanelSettingsParser.cs`:
   ```csharp
   using DataCluster.AdminPanel.Core;

   namespace DataCluster.AdminPanel.Etcd.Settings;

   /// <summary>Парсер сети панели: /settings/docker/network; хэш и TLS — из env.</summary>
   public static class PanelSettingsParser
   {
       public static (PanelSettingsSnapshot Snapshot, IReadOnlyList<KeyParseError> Errors) Parse(PanelKey? network)
           => (new PanelSettingsSnapshot(Plain(network)), []);

       private static string? Plain(PanelKey? kv)
           => kv is null || string.IsNullOrWhiteSpace(kv.Value) ? null : kv.Value.Trim().Trim('"');
   }
   ```
   Старый XML-комментарий строк 6–10 (перечисление
   `/settings/adminpanel/auth/passwordHash`, `/settings/adminpanel/tls/{cert,key}`)
   удаляется при замене файла; строка `using DataCluster.Shared.Etcd.Client;`
   удаляется.
7. `Settings/PanelSettingsRefresher.cs`: конструктор
   `(IAdminPanelDataGateway data, PanelSettingsStore store, IOptions<EtcdOptions> options, ILogger<PanelSettingsRefresher> logger)`
   (`using DataCluster.AdminPanel.Etcd.Api;`); `RefreshOnceAsync` по §4.5:
   `var read = await data.ReadKeysAsync([NetworkKey], ct);` отказ → warning
   `"panel settings tick failed: {Reason}"` с `read.Error!.Message` (без тел/
   секретов) и `Result.Failed(read.Error!)`; успех →
   `PanelSettingsParser.Parse(read.Value.Items.FirstOrDefault(k => k.Key == NetworkKey))`,
   `store.Replace(snapshot)`, прежний `[PHASE]`-лог >60 с. Убрать
   `EtcdEndpointFailover`/`IsValidEndpoint` и `using
   DataCluster.Shared.Etcd.Client;`; `Stopwatch` остаётся для `[PHASE]`.
   4 ключа/`PasswordHashKey`/`PanelCertKey`/
   `PanelKeyKey` удалить, остаётся `NetworkKey`. Обновить XML-комментарий
   строк 11–15: «Фоновый тик настроек панели (`AdminPanel:Etcd:RefreshIntervalSeconds`)
   читает через API EtcdNode (`POST /api/admin-panel/keys`) только
   `/settings/docker/network`; при отказе API прежний снапшот сохраняется;
   хэш и TLS-материал — из env».
8. `EtcdOptions.cs`:
   ```csharp
   using DataCluster.Shared.Core.DI;

   namespace DataCluster.AdminPanel.Etcd;

   /// <summary>Настройки тика панели (AdminPanel:Etcd): интервал опроса API EtcdNode.</summary>
   [Config("AdminPanel:Etcd")]
   public sealed class EtcdOptions
   {
       /// <summary>Тик refresher/настроек; &lt;= 0 — fallback 3 c.</summary>
       public double RefreshIntervalSeconds { get; set; } = 3;
   }
   ```
9. `appsettings.json:3–6` (всего 17 строк): удалить свойство
   `RequestTimeoutSeconds` вместе с запятой у предыдущей строки — блок
   `"Etcd"` должен стать валидным JSON с одним свойством:
   ```json
   "Etcd": {
     "RefreshIntervalSeconds": 3
   },
   ```
   т. е. удалить строку 5 `"RequestTimeoutSeconds": 2` и убрать запятую в
   конце строки 4 (`"RefreshIntervalSeconds": 3,` → `"RefreshIntervalSeconds": 3`).
10. `Program.cs`: убрать `using DataCluster.Shared.Etcd.Client;`; после
    `Configure<AuthOptions>` добавить
    `builder.Services.Configure<PanelTlsOptions>(builder.Configuration.GetSection("AdminPanel:Tls"));`;
    удалить блок `AddHttpClient<EtcdGateway>`/`IEtcdGateway` (в базе строки
    47–54; после задачи 2 номера смещены — искать по якорю
    `AddHttpClient<EtcdGateway>`).
    Остальные регистрации (`WorkerApiGateway`, `AdminPanelDataGateway`,
    `PanelSettingsRefresher`, `SnapshotRefresher`, `PanelTlsLoader`,
    `CertificateCheckService`, handlers) без изменений. Комментарий строки 25
    оставить только про `ADMINPANEL_API__ENDPOINTS__0` (legacy ETCD-пример
    удалить). Точечно обновить устаревшие комментарии (без изменения
    поведения; номера — базовые, искать по тексту): строки 20–21
    «единственный источник настроек — etcd,
    HTTPS-only 8080, cookie-auth по паролю, mTLS к агентам EtcdNode» →
    «настройки/auth/TLS — из env и API EtcdNode, HTTPS-only 8080, cookie-auth
    по паролю, mTLS к агентам EtcdNode»; строки 92–93 «HTTPS-only: серт
    панели публикуется из etcd» → «HTTPS-only: серт панели публикуется из
    env (`ADMINPANEL_TLS__CERT/KEY`)».
11. `AdminPanelEnvironmentSource.cs`: комментарий класса заменить на
    `ADMINPANEL_API__ENDPOINTS__0 → AdminPanel:Api:Endpoints:0 и
    ADMINPANEL_&lt;NAME__...&gt; → AdminPanel:&lt;Name&gt;:...; наивный
    AddEnvironmentVariables("ADMINPANEL_") терял бы корень AdminPanel:.`
    (угловые скобки экранировать как в существующем XML-doc `&lt;...&gt;`).
    Код не меняется.
12. `Etcd.csproj`: удалить `ProjectReference` на `DataCluster.Shared.Etcd`
    (оставить `Core` и `Shared.Tls`). `Core.csproj` уже без него (задача 2).
    Обновить комментарий строк 3–4: «слой данных панели: клиент API EtcdNode
    (keys/cluster/config), парсеры, снапшот, настройки панели, mTLS-грань к
    агентам EtcdNode».
    `IntegrationTests.csproj`: добавить прямой `ProjectReference` на
    `..\..\DataCluster.Shared.Etcd\DataCluster.Shared.Etcd.csproj`.
    `SnapshotBuilder.cs:2`: удалить только строку
    `using DataCluster.Shared.Etcd.Client;`; `using DataCluster.AdminPanel.Core;`
    (строка 1) оставить; сигнатуру и тело `Build` (строки 12–34) не менять.
13. Юнит-тесты:
    - `Settings/PanelSettingsRefresherTests.cs` — новый `StubSettingsDataGateway
      : IAdminPanelDataGateway` (словарь ключей `PanelKey`, `FailAll`,
      `LastPrefixes`; members/alarms/maintenance возвращают успешные пустые
      значения — не используются); добавить `using DataCluster.AdminPanel.Etcd.Api;`;
      также добавить `using DataCluster.Shared.Core;` (типы `Result<...>` стаба);
      конструктор
      `new PanelSettingsRefresher(gateway, store, Options.Create(new EtcdOptions
      { RefreshIntervalSeconds = 1 }), NullLogger<...>.Instance)`; 4 факта:
      1. `ReadsNetwork_ViaKeysApi_AndPublishesSnapshot` — словарь
         `/settings/docker/network`=`net` (+ прочие `/settings/...`), результат
         успешен, `LastPrefixes.Should().Equal("/settings/docker/network")`,
         `store.Current!.Network == "net"`, `NetworkValid true`.
      2. `DoesNotReadAuthOrTlsKeys_FromEtcd` — запрошен ровно один префикс
         `/settings/docker/network`; не запрашиваются `/settings/adminpanel/...`,
         `/workers/api_tls/...`; `Network == "net"`.
      3. `FailedTick_KeepsPreviousSettings` — после успешного тика `FailAll =
         true`; результат failed; `store.Current` тот же экземпляр.
      4. `MissingNetworkKey_PublishesNullNetwork_FailClosed` — словарь пуст →
         успех, `store.Current!.Network` null, `NetworkValid false`.
    - `Settings/PanelSettingsParserTests.cs` — убрать `using
      DataCluster.Shared.Etcd.Client;`, переписать на `PanelKey?` (Core уже
      подключён):
      2 факта: `Parses_Network` (key `/settings/docker/network`, value с
      пробелами/кавычками → trim/кавычки → `"net"`, errors пуст) и
      `MissingOrBlankNetwork_FlagsInvalid` (`null` и kv с `"  "` →
      `Network null`, `NetworkValid false`). 3 → 2 факта.
    - `Settings/PanelSettingsStoreTests.cs` — `new PanelSettingsSnapshot("net")`
      (2 факта без изменений смысла).
    - `Auth/AdminAuthenticatorTests.cs` — `Make(PanelSettingsSnapshot? snapshot,
      string? passwordHash)` с `Options.Create(new AuthOptions { PasswordHash =
      passwordHash })`; факт 1 передаёт вычисленный хэш; факт 2 проверяет
      `Make(null, hash)`, `Make(new PanelSettingsSnapshot("net"), null)`,
      `Make(new PanelSettingsSnapshot("net"), "$sha256$bad")`,
      `Make(new PanelSettingsSnapshot(null), hash)` → false. Добавить `using
      Microsoft.Extensions.Options;`. 2 факта.
    - `Auth/AdminLoginServiceTests.cs` — `Make()` использует
      `new PanelSettingsSnapshot("net")` + `Options.Create(new AuthOptions
      { PasswordHash = PasswordHasher.Compute("pw", "net") })`; добавить `using
      Microsoft.Extensions.Options;`. 2 факта.
    - `Https/PanelTlsLoaderTests.cs` — `Make(PanelTlsOptions tls, PanelTlsStore
      store)` создаёт `new PanelTlsLoader(Options.Create(tls), store,
      NullLogger<PanelTlsLoader>.Instance)`; 3 факта: `Loads_ValidPemPair`
      (`tls = new PanelTlsOptions { Cert=certPem, Key=keyPem }`),
      `BrokenPair_IsNotPublished` (`"bad"`/`"bad"`),
      `NewLoader_WithNewEnvMaterial_SwapsActiveCertificate` (первый loader с
      `tls1`, затем второй loader с `tls2` на том же `PanelTlsStore` →
      thumbprint изменился). 3 факта.
    - `Program/AdminPanelEnvironmentSourceTests.cs`: факт 1
      `Maps_EndpointsArray` (legacy `ADMINPANEL_ETCD__ENDPOINTS__0`) заменить на
      `Maps_AuthPasswordHashAndPanelTls`: временно выставить
      `ADMINPANEL_AUTH__PASSWORD_HASH="$sha256$x"`, `ADMINPANEL_TLS__CERT="CERT"`,
      `ADMINPANEL_TLS__KEY="KEY"` (снять в `finally`), config keys
      `AdminPanel:auth:password_hash`, `AdminPanel:tls:cert`, `AdminPanel:tls:key`.
      Факты 2–3 (`MapsNestedName`, `Maps_ApiEndpointsArray`) без изменений;
      итого 3 факта.
    - `Program/ApiOptionsTests.cs` — добавить 2-й факт
      `AuthPasswordHashAndPanelTls_BindFromAdminPanelEnvironment` в той же
      `[Collection("AdminPanelEnvironment")]`: env те же три ключа; `config =
      new ConfigurationBuilder().AddAdminPanelEnvironment().Build();`
      `config.GetSection("AdminPanel:Auth").Get<AuthOptions>()!.PasswordHash
      == "$sha256$x"`; `config.GetSection("AdminPanel:Tls").Get<PanelTlsOptions>()!.Cert
      == "CERT"`, `.Key == "KEY"`; снять env в `finally`. Добавить `using
      DataCluster.AdminPanel.Api.Auth;`, `using
      DataCluster.AdminPanel.Api.Https;`. 1 → 2 факта.
    - `Etcd/SnapshotRefresherTests.cs` — удалить класс `StubEtcdGateway` и
      `using DataCluster.Shared.Etcd.Client;` (0 фактов изменено; 15 остаются).
14. Интеграционные тесты:
    - `EtcdContainerFixture.cs` `PanelFactory`: удалить строку
      `UseSetting("AdminPanel:Etcd:Endpoints:0", fixture.Endpoint)`; добавить
      `UseSetting("AdminPanel:Auth:password_hash", fixture.PasswordHash)`,
      `UseSetting("AdminPanel:Tls:cert", fixture.PanelCertPem)`,
      `UseSetting("AdminPanel:Tls:key", fixture.PanelKeyPem)` (остальные
      настройки API/TLS/интервала из задачи 2 остаются).
    - `CertChecksIntegrationTests.cs`: `settingsRefresher` → `new
      PanelSettingsRefresher(data, settings, Options.Create(new EtcdOptions
      { RefreshIntervalSeconds = 1 }), NullLogger<PanelSettingsRefresher>.Instance)`
      (тот же `data` из `AdminPanelDataGateway` на `agent.Url`; `discovery` уже
      заполнен `agent.Url` в задаче 2 — не заменять пустым; без
      `fixture.NewGateway()`).
    - `WorkerApiIntegrationTests.cs`: `settingsRefresher` → тот же `data`
      (`new PanelSettingsRefresher(data, settings, Options.Create(new
      EtcdOptions { RefreshIntervalSeconds = 1 }), NullLogger<...>.Instance)`);
      `discovery` с `agent.Url` из задачи 2 сохраняется;
      вызовы агента пока не менять (задача 4).

**TDD-фазы:**
- Красная: после правок тестов до реализации сборка
  `DataCluster.AdminPanel.UnitTests` падает: `CS0246: Не удалось найти тип или
  имя пространства имён "PanelTlsOptions"` (в `PanelTlsLoaderTests`/`ApiOptionsTests`),
  `CS1061: "AuthOptions" не содержит определение для "PasswordHash"`,
  `CS1729: "AdminAuthenticator" не содержит конструктор, принимающий 3
  аргумента` (в `AdminAuthenticatorTests`), `CS1503` при передаче
  `StubSettingsDataGateway` в старый конструктор `PanelSettingsRefresher`
  (`IEtcdGateway`); тесты не запускаются.
- Зелёная: после шагов 1–14 — `DataCluster.AdminPanel.UnitTests` **164 passed
  / 0 failed / 0 skipped** (155 + 8 `[Fact]` исходного объёма задачи 2 + 1
  задачи 3; фактический коммит задачи 3 — 164; правка N2 `fd01726` с фактом 15
  задачи 2 идёт после задачи 4 и даёт 160 на финальном HEAD); `DataCluster.AdminPanel.IntegrationTests` — **9
  passed / 0 failed / 0 skipped**; Release-сборка `src/DataCluster.slnx` 0/0;
  grep:
  `grep -rn 'DataCluster.Shared.Etcd\|IEtcdGateway\|EtcdGateway\|EtcdEndpointFailover\|EtcdUnreachableException'
  src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd
  --include='*.cs' --include='*.csproj' --exclude-dir=obj --exclude-dir=bin`
  — пусто; `grep -rn 'RequestTimeoutSeconds\|AdminPanel:Etcd:Endpoints\|ADMINPANEL_ETCD__ENDPOINTS'
  src/DataCluster.AdminPanel.* src/tests/DataCluster.AdminPanel.* arch/adminpanel
  --include='*.cs' --include='*.json' --include='*.md' --exclude-dir=obj --exclude-dir=bin`
  — пусто; `git diff --check`.

**Критерий готовности/провала:** готово — production панели без etcd-клиента
и старых опций; 164/0/0 unit (на фактическом коммите задачи 3; до правки N2
`fd01726`), 9/0/0 integration; провал — в production
остался `Shared.Etcd`/`IEtcdGateway`, хэш/серт всё ещё читаются из etcd-ключа
или `RequestTimeoutSeconds` остался в коде/настройках/каноне.

### Задача 4 — Config/мутации через `/api/admin-panel/config`, удаление рестарт-прокси и `SendToAsync`; живой интеграционный факт

**Цель:** перевести прокси декларации и эффективного конфига на
`/api/admin-panel/config`; удалить отменённый рестарт-прокси
(`RestartAsync`, маршрут UI, `SendToAsync`, старые маршруты fake-агента);
добавить живой интеграционный факт (панель читает/пишет только через
`/api/admin-panel/*`, рестарт-прокси — 404).

**Файлы:**
- изменить `src/DataCluster.AdminPanel.Api/Operations/EtcdConfigCommands.cs`;
- изменить `src/DataCluster.AdminPanel.Api/Operations/WorkerCommands.cs`;
- изменить `src/DataCluster.AdminPanel.Api/Operations/OperationsModule.cs`;
- изменить `src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs`;
- изменить `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs`;
- юнит-тесты: `Operations/EtcdConfigCommandsTests.cs`,
  `Operations/WorkerCommandsTests.cs`, `Workers/WorkerApiGatewayTests.cs`;
- интеграционные тесты: изменить `FakeEtcdNodeAgent.cs` (удалить старые
  маршруты/состояние), `WorkerApiIntegrationTests.cs` (вызовы через новую
  схему), создать `AdminPanelApiIntegrationTests.cs` (1 факт).

**Не менять:** `frontend/**` (задача 5), `Program.cs` (регистрации
`EtcdConfigCommands`/`WorkerCommands` не меняются), `PanelApiTestKit.cs`,
`FakeAdminPanelBackend.cs`, `Inspection/**`, `Certs/**`.

**Точный состав изменений:**

1. `Operations/EtcdConfigCommands.cs`: строка 34 — путь `"/api/admin-panel/config"`
   (метод `Put`, тело `new { nodes }` без изменений); XML-комментарий класса
   и `PutEtcdConfigRequest` — «Тело UI PUT /api/etcd/config: {"nodes":N}»;
   прокси в секцию `adminpanel` (канон 02 §6, 07 §2). Валидация 0..7 и
   коды 200/400/409/503 без изменений.
2. `Operations/WorkerCommands.cs`: удалить `RestartAsync` (строки 23–38);
   оставить `EffectiveConfigAsync` с путём `"/api/admin-panel/config"` (строка
   47); XML-комментарий метода строки 40 обновить с `GET /api/config` на
   `GET /api/admin-panel/config`; комментарий класса — «Read-only эффективный конфиг EtcdNode через
   API (секция adminpanel, failover по discovery); панель не вызывает
   старт/стоп узла». `using DataCluster.AdminPanel.Etcd.Workers;` и
   `System.Text.Json`/`Shared.Core` остаются нужны.
3. `Operations/OperationsModule.cs`: удалить `MapPost("/api/workers/etcdnode/{id}/restart", ...)`
   (строки 26–33); `PUT /api/etcd/config` (UI-путь) и
   `GET /api/workers/etcdnode/effective-config` не меняются. `Error`-маппинг
   без изменений.
4. `Workers/IWorkerApiGateway.cs`: удалить `SendToAsync` (строки 21–22);
   комментарий XML — только `SendAsync` (failover по discovery; 401/403
   агента → 503 панели); из summary исключения `WorkerApiUnavailableException`
   (строки 7–8) убрать упоминание «конкретного instance» (адресации
   конкретного агента больше нет).
5. `Workers/WorkerApiGateway.cs`: удалить метод `SendToAsync` (строки 58–78);
   `SendAsync`, `SendCoreAsync`, `OrderedEndpoints`, `TryEndpointUri`,
   `IsAgentAuthFailure`, `CreateClient` без изменений. XML-комментарий
   класса — про failover `SendAsync`; `SendToAsync` не упоминать.
6. `FakeEtcdNodeAgent.cs`: удалить маршруты `GET /api/config`,
   `PUT /api/etcd/config`, `POST /api/restart` (искать по именам после задачи 2;
   номера базового файла не использовать) и состояние
   `RestartStatus`/`ConfigStatus`/`LastConfigBody` (по именам); свойства
   `RestartStatusCode`/`ConfigPutStatusCode`/`LastConfigBody` удалить по именам;
   `DiscoveryStatus`/`DiscoveryBody` и
   `DiscoveryStatusCode`/`DiscoveryBody`/`DiscoveryCalls`
   **не трогать** — их использует `DiscoveryIntegrationTests`; остаются
   `/healthz`, `/api/discovery/nodes`,
   `AdminPanel` (backend) и новые маршруты `/api/admin-panel/*` из задачи 2.
   Обновить XML-комментарий класса (искать по тексту): описать
   `/healthz`, открытый `/api/discovery/nodes` и защищённые `/api/admin-panel/*`
   (keys/cluster/config), без упоминаний удалённых `/api/config`,
   `/api/etcd/config`, `/api/restart`.
   `DiscoveryIntegrationTests.cs` не меняется (использует только `/api/discovery/nodes`).
7. `EtcdConfigCommandsTests.cs`: после удаления `SendToAsync` из production-
   интерфейса (шаг 4) оставить в `RecordingGateway` только `SendAsync`
   (удалить `SendToCall`, `SendToCalls`, `SendToAsync`); факт 1 ожидает
   `Path == "/api/admin-panel/config"`; факты 2–3 без изменений. 3 факта.
8. `WorkerCommandsTests.cs`: удалить 2 факта `Restart_TargetsSelectedAgent`,
   `Restart_NoInstance_Unavailable`; остаются 2 факта
   `EffectiveConfig_FailoverProxy_ReturnsJson` (ожидает `Path ==
   "/api/admin-panel/config"`) и `EffectiveConfig_NoLiveEndpoints_Unavailable`.
   4 → 2 факта.
9. `WorkerApiGatewayTests.cs`: удалить 3 факта `SendToAsync_*`; остаются 3
   факта `SendAsync_AllAgents401_ThrowsUnavailable` (путь в вызове
   `"/api/admin-panel/config"`), `SendAsync_InvalidUrl_IsSkipped`,
   `SendAsync_NoLiveKeys_ThrowsUnavailable` (путь `"/api/admin-panel/config"`).
   6 → 3 факта. `Make`/`StubHandler`/`MakeWithStatus` без изменений.
10. `WorkerApiIntegrationTests.cs`:
    - `settingsRefresher` уже на `data` (задача 3);
    - вместо `gateway.SendToAsync("etcd-node-1", HttpMethod.Post, "/api/restart", ...)`
      выполнить `var put = await gateway.SendAsync(HttpMethod.Put,
      "/api/admin-panel/config", new { nodes = 2 }, null,
      TestContext.Current.CancellationToken); put.StatusCode.Should().Be(200);`
      и `agent.AdminPanel.LastConfigBody.Should().Be("""{"nodes":2}""");`
      `agent.AdminPanel.Routes.Should().Contain("PUT /api/admin-panel/config");`;
    - вместо `gateway.SendAsync(HttpMethod.Get, "/api/config", ...)` —
      `GET "/api/admin-panel/config"`; `effective.StatusCode == 200`;
      `effective.Body.Should().Contain("\"source\":\"etcd\"");`
    - негативный mTLS-сценарий: `wrongGateway.SendAsync(HttpMethod.Get,
      "/api/admin-panel/config", null, null,
      TestContext.Current.CancellationToken)` → `ThrowAsync<WorkerApiUnavailableException>()`;
    - финальная часть с `discovery.Replace([])` без изменений (ожидание
      `IsSuccess == false` и алерт `worker-api-unreachable:etcdnode` из
      задачи 2 сохраняются; `commands.EffectiveConfigAsync` → Failed
      `WorkerApiUnavailableException`).
    Название теста `PanelCallsAgent_WithOwnClientCertFromEnv_AndReturns503_WhenDiscoveryEmpty`
    сохранить; 1 факт.
11. Новый `AdminPanelApiIntegrationTests.cs` (1 факт; класс
    `public class AdminPanelApiIntegrationTests(EtcdContainerFixture fixture) :
    IClassFixture<EtcdContainerFixture>`; using `System.Net`,
    `System.Net.Http.Json`, `System.Text.Json`, `DataCluster.AdminPanel.Core`,
    `DataCluster.AdminPanel.Etcd.Api`, `Microsoft.AspNetCore.Mvc.Testing`):
    `Panel_DataAndConfig_GoThroughAdminPanelApi_WithMtls`:
    - в `try` (catch → `fixture.MarkFailed(); throw;`): старт
      `await using var agent = await FakeEtcdNodeAgent.StartAsync(fixture.ServerCertPem,
      fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));`
      `await using var factory = new PanelFactory(agent.Url, fixture);`
      `var ct = TestContext.Current.CancellationToken;`
      `await factory.EnsureRefreshedAsync(ct);`
      `using var client = factory.CreateClient(new
      WebApplicationFactoryClientOptions { AllowAutoRedirect = false,
      HandleCookies = true });`
      `var login = await client.PostAsJsonAsync("/api/auth/login", new {
      password = fixture.Password }, ct); login.StatusCode.Should().Be(HttpStatusCode.NoContent);`
    - проверить чтение ключей: `agent.AdminPanel.KeyRequests.Should().Contain(p =>
      p.SequenceEqual(PanelKeyPrefixes.All));`
      `agent.AdminPanel.KeyRequests.Should().Contain(p =>
      p.SequenceEqual(new[] { "/settings/docker/network" }));`
      `agent.AdminPanel.Routes.Should().Contain("GET /api/admin-panel/cluster/members");`
      `...alarms`, `...maintenance`;
    - `GET /api/workers` → 200, тело содержит `"apiClientServices":["adminpanel"]`
      (или через `JsonDocument`: `workers[0].certs` непуст, `targetCert` не null);
      `GET /api/etcd` → 200, JSON: `members` содержит `etcd1`, `endpoints`
      содержит один достижимый `http://etcd1:2379` (cluster-метаданные через API);
    - `PUT /api/etcd/config` с телом `new { nodes = 2 }` → 200, тело содержит
      `"nodes":2`; `agent.AdminPanel.LastConfigBody.Should().Be("""{"nodes":2}""");`
      `agent.AdminPanel.Routes.Should().Contain("PUT /api/admin-panel/config");`
    - `GET /api/workers/etcdnode/effective-config` → 200, тело содержит
      `"source":"etcd"`; `Routes.Should().Contain("GET /api/admin-panel/config");`
    - `POST /api/workers/etcdnode/etcd-node-1/restart` → 404 Not Found
      (маршрут удалён; fallback `/api/{**}` отдаёт 404).

**TDD-фазы:**
- Красная (до правок шагов 1–6; в тестовых правках красной фазы
  `RecordingGateway` ещё сохраняет `SendToAsync`, чтобы проект собирался — его
  удаление идёт в зелёной фазе вместе с шагом 4): после обновления ожиданий
  путей в `EtcdConfigCommandsTests`/`WorkerCommandsTests` и добавления
  `AdminPanelApiIntegrationTests`:
  - юнит-прогон
    `dotnet test src/tests/DataCluster.AdminPanel.UnitTests/... -c Release
    --filter "FullyQualifiedName~EtcdConfigCommandsTests|FullyQualifiedName~WorkerCommandsTests|FullyQualifiedName~WorkerApiGatewayTests"`
    — падает: `Expected gateway.SendCalls[0].Path to be "/api/admin-panel/config",
    but "/api/etcd/config" was found` (EtcdConfigCommands) и `Expected
    gateway.SendCalls[0].Path to be "/api/admin-panel/config", but "/api/config"
    was found` (WorkerCommands); тесты `Restart_*`/`SendToAsync_*` ещё
    компилируются со старым production (удаляются в зелёной фазе);
  - интеграционный факт `Panel_DataAndConfig_GoThroughAdminPanelApi_WithMtls`
    до правок падает: `PUT /api/etcd/config` уходит старым путём
    `/api/etcd/config` (fake старый маршрут), поэтому
    `agent.AdminPanel.LastConfigBody` — `null` (ожидается `{"nodes":2}`);
    `POST /api/workers/etcdnode/.../restart` возвращает 202 (ожидается 404).
- Зелёная: после шагов 1–11 — `DataCluster.AdminPanel.UnitTests` **159 passed
  / 0 failed / 0 skipped** на коммите задачи 4 `e5ab39e` (164−5 `[Fact]`-кейсов:
  −2 `WorkerCommands`, −3 `WorkerApiGateway`; 160-й кейс добавляет правка N2
  `fd01726` задачи 2 вне объёма задачи 4 → **160 на финальном HEAD**);
  `DataCluster.AdminPanel.IntegrationTests` **10 passed /
  0 failed / 0 skipped** (+1 к 9); Release-сборка `src/DataCluster.slnx` 0/0;
  grep: `grep -rn '"/api/restart"\|"/api/config"' src/DataCluster.AdminPanel.Api
  src/DataCluster.AdminPanel.Etcd --include='*.cs' --exclude-dir=obj` —
  пусто; `grep -rn 'SendToAsync\|RestartAsync\|restartEtcdNode' src
  --include='*.cs' --exclude-dir=obj --exclude-dir=bin` — пусто; `git diff --check`.

**Критерий готовности/провала:** готово — прокси config/effective идут на
`/api/admin-panel/config`, рестарт-прокси/`SendToAsync`/старые маршруты fake
удалены, **159/0/0 unit на коммите задачи 4 `e5ab39e`** (160/0/0 на финальном
HEAD после правки N2 `fd01726`), 10/0/0 integration; провал — остался вызов
`/api/restart`, `/api/config` или `/api/etcd/config` из кода панели (кроме
UI-маршрута `OperationsModule`), либо интеграционный факт не подтверждает
работу по реальному HTTPS/mTLS.

### Задача 5 — Frontend: удалить кнопку/вызов рестарта (параллельна задачам 1–4)

**Цель:** привести SPA в соответствие с каноном 03 §3 и удалённым рестарт-
прокси: на странице «Воркеры» нет кнопки/модалки рестарта и вызова
`restartEtcdNode`; остальные UI-пути и отображение статуса применения серта
не меняются.

**Файлы (единственные изменяемые; не пересекаются с задачами 1–4):**
- `frontend/src/api/queries.ts`;
- `frontend/src/pages/WorkersPage.tsx`.

**Не менять:** `frontend/src/api/dto.ts`, `frontend/src/utils/workerApplyStatus.ts`
(бейдж `pending-restart`/«требуется перезапуск» остаётся), `WorkersPage` —
кнопка «Эффективный конфиг» и блок «Серты» остаются, `frontend/package.json`,
`package-lock.json`, `vite.config.*`, backend, тесты backend.

**Точный состав изменений:**

1. `queries.ts`: удалить функцию (строки 58–60):
   ```ts
   export async function restartEtcdNode(id: string): Promise<void> {
     await apiFetch<void>(`/api/workers/etcdnode/${encodeURIComponent(id)}/restart`, { method: 'POST' });
   }
   ```
   `putEtcdConfig` и `effectiveConfig` оставить без изменений.
2. `WorkersPage.tsx`:
   - строка 2: импорт `Modal` убрать (`Alert, Badge, Button, Card, Code, Group,
     Stack, Table, Text, Title` остаются; `Button` нужен для эффективного
     конфига, `useState` — для `config`/`error`);
   - строка 3: импорт из `../api/queries` — `effectiveConfig, useWorkers` (без
     `restartEtcdNode`);
   - строка 11: удалить `const [pendingRestart, setPendingRestart] = useState<string | null>(null);`;
   - строки 23–31: удалить функцию `restart(id: string)`;
   - строка 58: в `<Table.Thead>` убрать последний пустой `<Table.Th />`
     (остаются Инстанс, URL, Uptime, Health, Серт);
   - строки 73–77: удалить `<Table.Td>` с кнопкой «Рестарт»;
   - строки 111–128: удалить `<Modal ... title="Подтвердите рестарт">...</Modal>`
     целиком (вместе с текстом про docker-политику);
   - строки 33–44 (`mutationGate`) и 84 (`Эффективный конфиг`, `disabled={!gate.enabled}`)
     остаются; предупреждение `gate.reason` — без изменений.
   Итог: `WorkersPage.tsx` не содержит `restartEtcdNode`, `pendingRestart`,
   `Modal`, `Button` с текстом «Рестарт».

**TDD-фазы (проверки grep/frontend-сборка):**
- Красная: до правок
  `grep -rn 'restartEtcdNode\|/restart\|Подтвердите рестарт' frontend/src`
  находит `frontend/src/api/queries.ts:58–59` и
  `frontend/src/pages/WorkersPage.tsx:3,26,111` (exit 0) — именно эти строки
  содержат шаблоны (остальные строки рестарта 11, 23, 74, 113, 124 не
  входят в вывод grep).
- Зелёная: после правок та же команда — пусто (exit 1);
  `grep -n 'Modal\|restartEtcdNode\|pendingRestart' frontend/src/pages/WorkersPage.tsx
  frontend/src/api/queries.ts` — пусто; `grep -n 'export async function
  effectiveConfig\|putEtcdConfig' frontend/src/api/queries.ts` — обе функции
  на месте; `npm run build` в `frontend/` (в host-окружении, вывод в файл
  `/tmp/datacluster-stage11-task5-frontend-build.log`; в финальном гейте его
  повторяет `DataCluster.E2ePrepare`) — `EXIT=0`, ошибок TypeScript нет.
  Счётчики backend-тестов не меняются (на финальном HEAD 160 unit / 10
  integration; на коммите задачи 4 — 159 unit).

**Критерий готовности/провала:** готово — SPA без рестарта, `npm run build`
0, остальные элементы страницы сохранены; провал — удалена кнопка
«Эффективный конфиг»/блок сертов, изменены `workerApplyStatus`/`dto.ts` или
правки вне двух файлов.

### Задача 6 — Гейты, зачистка, телеметрия, отчёт

**Цель:** выполнить гейт §11 на свежем Release, зафиксировать полные логи в
`/tmp/datacluster-stage11-checks/`, проверить границы диффа относительно
`5c0f067` (без изменений трека A), зачистку и телеметрию; код не менять
(кроме точечных исправлений ошибок исполнения — с отдельным разбором).

**Файлы:** только отчёт исполнителя (по указанию лида):
`docs/superpowers/2026-12-20-etcd-gateway/stage-11/task-6-report.md`; логи — в
`/tmp/datacluster-stage11-checks/` (в репозиторий не коммитить). План/ревью не
редактировать.

**Шаги:** выполнить §11 полностью: границы диффа, grep-гейты, Release-
сборка, 7 юнит-серий, `DataCluster.E2ePrepare`, интеграционные серии
AdminPanel и EtcdNode-регрессия, телеметрия/зачистка, бюджеты/скипы/секреты/
TODO, границы трека A. Любой провал — разбор по логам; упавший тест не
перезапускать без анализа; нестабильный тест — отдельный пункт плана (вносит
новый субагент по указанию лида) и доклад лиду.

**Критерий готовности/провала:** готово — все ожидаемые счётчики/`EXIT=0`,
границы ровно 76 путей, трек A пуст, зачистка без остатков, отчёт полон;
провал — несовпавший счётчик/`EXIT!=0` без зафиксированной причины или
изменённый файл трека A.

## 7. Порядок и параллельность

| Задача | Зависит от | Файлы (ключевые) | Параллельность |
|---|---|---|---|
| 0 Канон | — (первой) | `arch/adminpanel/{README,01,02,03}.md` | строго первой (spec-first) |
| 1 Слой данных API | 0 | новые `Core/Panel*.cs`, `Etcd/Api/*`, новые `UnitTests/Api/*` | после 0; может идти параллельно с 5 (файлы не пересекаются) |
| 2 Snapshot read path | 1 | `Core/EtcdStatus.cs`, `EtcdAlarmRule.cs`, `EtcdEndpointDownRule.cs`, `WorkerApiUnreachableRule.cs`, `Core.csproj`, `Parsing/*`, `SnapshotRefresher.cs`, `Program.cs`, unit/integration тесты, `Fake*` | после 1; с 5 параллельно |
| 3 Настройки/auth/TLS + удаление etcd-клиента | 2 | `PanelSettings*`, `AuthOptions`, `AdminAuthenticator`, `PanelTlsOptions`, `PanelTlsLoader`, `Program.cs`, `EtcdOptions`, `appsettings.json`, `SnapshotBuilder.cs`, csproj, тесты, `PanelFactory` | после 2; с 5 параллельно |
| 4 Config/мутации/рестарт + интеграционный факт | 3 | `Operations/*`, `WorkerCommands`, `IWorkerApiGateway`, `WorkerApiGateway`, `FakeEtcdNodeAgent`, тесты операций/gateway/интеграции | после 3; с 5 параллельно |
| 5 Frontend-рестарт | 0 (канон 03 уже целевой; можно стартовать после 0) | `frontend/src/api/queries.ts`, `frontend/src/pages/WorkersPage.tsx` | параллельна 1–4; ни один файл не пересекается; на исполнении одновременно не более 2 задач (например, 1 ∥ 5 или 3 ∥ 5) |
| 6 Гейты/отчёт | 4, 5 | только `stage-11/task-6-report.md` + `/tmp` | последней, последовательно |

Правила исполнения: каждая задача — отдельный субагент, один заход, артефакт
в файл; тяжёлые прогоны (сборка/integration/`E2ePrepare`) — по очереди (только
один в момент времени), лёгкие юнит-серии могут идти параллельно при
неизменном production-коде; две параллельные задачи не должны одновременно
собирать/тестировать один worktree без координации — при параллели 1 ∥ 5
задача 5 не запускает .NET-сборку (только grep и, при желании, `npm run
build`, который не пересекается с .NET); в противном случае выполнять 5
последовательно до/после 1–4. Коммиты — только лид; файл плана/ревью не
править исполнителям. Правки по ревью плана — тем же автором плана,
точечно.

## 8. Риски

| # | Риск | Последствие | Обнаружение / митигация |
|---|---|---|---|
| 1 | Тело/формат ответа `keys` (base64, `error`-элементы redaction, `mod_revision`/`version`) разобран неверно | Падение тика или тихая потеря сертов/ключей; секреты в исключениях | Строгий `AdminPanelApiParser.ParseKeys` + 33 кейса задачи 1 (`AdminPanelApiParserTests` 26 + `AdminPanelDataGatewayTests` 7); `error` → `KeyParseError`, не отказ; тела/значения не логируются; интеграционный факт задачи 4 через реальный HTTP fake-агента; контракт — канон 07 §2/09 §5 (EtcdNode-обработчик уже принят этапами 6 и не меняется) |
| 2 | `PanelKeyPrefixes.All` не совпадает с каноническим набором/порядок | API 400 или неполный снапшот; ревью/гейт | Константа ровно из 7 префиксов 07 §2; литеральная проверка в `Reads_SeededDomain...` (`PanelKeyPrefixes.All.Should().Equal(7 строк канона)` — не сравнение константы с собой), `LastPrefixes.Equal(PanelKeyPrefixes.All)`, `ReadKeys_PostsPrefixesBody...`, интеграционный факт (тело запроса), grep-гейт §11 |
| 3 | Маппинг `maintenance` → `EtcdStatus.Endpoints` (latency/leader/raftIndex/недостижимые) искажает UI/алерты | Ложный `etcd-no-quorum`/`etcd-endpoint-down`, неверные поля `GET /api/etcd` | Таблица §4.4 + канон 02 §3 (задача 0); факты `Maintenance_PartiallyReachable...`, `ClusterMetadata_Maps...`, `AllReachableWithoutLeader...`; `RaftIndex=null` осознанно; алерты-тесты (`EtcdEndpointDownRuleTests`, `EtcdNoQuorumRuleTests`) остаются зелёными |
| 4 | Смена `FailTick` (берёт discovery текущий, а не прежний) | При сбое API пропадают прежние `WorkerEndpoints`; зато алерт `worker-api-unreachable` корректен | Факт `FailTick_UsesCurrentDiscoveryList` (красный на старой логике); обновлённое ожидание `WorkerApiIntegrationTests` (`IsSuccess=false`, но алерт есть); канон 02 §5 — discovery единственный источник |
| 5 | Auth/TLS переведены на env, но env в тестах/контейнере не пробрасывается | Вход fail-closed/сервер без серта; тесты падают | `[ConfigurationKeyName("password_hash")]` + факт `ApiOptionsTests.AuthPasswordHashAndPanelTls_Bind...`; `PanelFactory` задаёт `AdminPanel:Auth:password_hash`/`AdminPanel:Tls:*`; `AdminAuthenticatorTests`/`PanelTlsLoaderTests`; реальная доставка env e-services уже проверена этапом 7, живой контейнер — этап 13 |
| 6 | Удаление `AdminPanel:Etcd:Endpoints`/`RequestTimeoutSeconds` ломает внешние overrides/старые тесты | Панель не стартует с прежним env-конфигом; юнит/интеграция красные | Канон 01 §8 (задача 0), `appsettings.json`/`EtcdOptions` чистятся, grep-гейт §11; env `ADMINPANEL_ETCD__ENDPOINTS__*` больше не читается (это цель этапа); входные точки — `ADMINPANEL_API__ENDPOINTS__*` (этап 10/7) |
| 7 | Удаление рестарт-прокси/`SendToAsync` ломает компиляцию или внешний вызов UI | Несобираемый код/404 для внешнего клиента; ревью-нарушение «UI-API не меняется» | Канон 02 §6/03 §1/§3 и §4.3 спеки: операция `/api/restart` отменена; grep-гейты `SendToAsync`/`RestartAsync`/`/api/restart` пусты; SPA-кнопка удаляется задачей 5; `E2ePrepare` собирает frontend; других потребителей в репозитории нет (поиск на базе 5c0f067) |
| 8 | `FakeEtcdNodeAgent`/`FakeAdminPanelBackend` расходятся с реальным EtcdNode API | Интеграционные тесты зелёные при неверном контракте; ошибки на этапе 13 | Формат маршрутов повторяет канон 07 §2 и реальные DTO `AdminPanelKeysHandler/AdminPanelClusterHandler`; строгий парсер панели отвергнет расхождение; живой контур EtcdNode — этап 13; EtcdNode-юниты/интеграция этапа 6 остаются гейтом регрессии 93/0/0 |
| 9 | Тестовый харнесс всё ещё использует `Shared.Etcd`/контейнер etcd | Ревьюера смущает «etcd-клиент остался»; лишние docker-ресурсы | Гейт §11 п.2 смотрит только production-проекты (`src/DataCluster.AdminPanel.Api/.Core/.Etcd`); ссылка в `IntegrationTests.csproj` — только харнесс/фикстура (этап 12 заменит фикстуру); фикстура чистит свои контейнеры own-only, телеметрия снимается до удаления |
| 10 | Счётчики тестов/арифметика не сходятся | Гейт не проходит/подгонка чисел | Таблица §11 и пофайловые счётчики §6; фактические строки `Passed!` в логах; расхождение — разбор (возможный неверный подсчёт `[Theory]`/дубль), не подгонка |
| 11 | Параллельный трек A (этап 9) случайно затронут/влит в базу гейта | Конфликт «один файл — один трек», ложный объём диффа | Явный список «не менять» §2; diff-гейт от `5c0f067` и foreign-проверка путей трека A; коммиты трека A не входят в ожидаемые 76 путей |
| 12 | Утечка секретов в логи/исключения новых клиентов | PEM/ключи в логах | `AdminPanelDataGateway` логирует только метод/путь/статус в сообщении ошибки (без тела); `SnapshotRefresher`/`PanelSettingsRefresher` warning-тексты фиксированные/с причиной без PEM; `PanelTlsLoader` сохраняет прежний `{Reason}`=`e.Message` от загрузки PEM (не PEM/ключи, шаблон не меняется); grep-гейт §11 |
| 13 | Нестабильный/упавший тест серии | Провал гейта без причины | TESTS.md §5: сразу разбор по логам, фиксация всех данных; при нестабильности — отдельный пункт плана (новый субагент) и доклад лиду; перезапуск упавшего теста — только после анализа и согласия |

## 9. Откат

- Необратимых шагов нет: миграций данных/схем, удаления ключей etcd,
  изменения форматов ключей/ответов API EtcdNode и БД нет. Этап меняет
  только код панели и тесты.
- Код откатывается `git revert` коммитов задач 0–5 (или сбросом ветки
  `feat-adminpanel` на `5c0f067`, если этап не влит в ветку задачи);
  состояние etcd/форматы данных не требуют восстановления.
- После отката кода панель возвращается к прямому etcd-чтению этапа 10;
  в финальном контуре с аутентификацией etcd (этап 3+) такой откат без
  возврата прежних etcd-эндпоинтов/кредов работать не будет — откат
  предназначен для ветки трека до приёмки/этапа 13. Для живого контура
  откат этапа 11 выполняется возвратом версии образа панели этапа 10 и
  согласован с ней; брошенных ключей/томов этап не создаёт.
- Удаление `RequestTimeoutSeconds`/`AdminPanel:Etcd:Endpoints`/рестарт-прокси
  обратимо тем же revert'ом; внешние ключи etcd и `arch/etcdnode` не
  затронуты, поэтому EtcdNode-часть контура остаётся совместимой с обеими
  версиями панели (новая панель работает с уже реализованными этапами 6/7
  операциями `/api/admin-panel/*`).

## 10. Телеметрия

- **Логи тестовых прогонов** — только полные файлы в
  `/tmp/datacluster-stage11-checks/`: gates `gate-build-release.log`,
  `gate-unit-<Проект>.log`, `gate-e2eprepare.log`,
  `gate-integration-adminpanel.log`, `gate-integration-etcdnode.log`,
  `gate-boundaries.log`, `gate-grep-*.log`, `gate8-final.log`; `EXIT=$?` в
  конце каждой команды. Обрезать вывод (`head`/`tail` для потери) запрещено;
  анализ — из файлов.
- **Телеметрия интеграционных серий:** `EtcdContainerFixture` сохраняет
  артефакты `/tmp/datacluster-adminpanel-it-*/` до удаления (`docker-inspect`,
  `docker-logs`, `docker-ps`, `docker-network-ls`, `docker-volume-ls`,
  `environment.txt`, `reason.txt`) в `DisposeAsync`; после серии
  `AdminPanel.IntegrationTests` (10 фактов, 7 классов с фикстурой — включая
  новый `AdminPanelApiIntegrationTests`, т. е. ожидается 7 новых каталогов
  `dcadm-*`) снять телеметрию и убедиться, что нет контейнеров/сетей/томов
  прогона; `EtcdNode.IntegrationTests` (93/0/0) — свои артефакты
  `/tmp/datacluster-etcd*` и own-only зачистка (как в этапе 10, с проверкой
  анонимных томов прогона). Упавший сценарий сохраняет свои контейнеры/
  тома/сети для разбора; чужие (`some-postgres`, `some-redis` и т. п.) не
  трогать; ручной `docker rm -f`/prune — только страховочный гейт после
  разбора.
- **Логи приложения/фазы:** `PanelSettingsRefresher` сохраняет
  `[PHASE]`-warning при тике >60 с; `SnapshotRefresher` таймер 3 с;
  `PanelSettingsRefresher` warning `"panel settings tick failed: {Reason}"`
  без секретов; `AdminPanelDataGateway` в сообщении ошибки — только
  `method`/`path`/`HTTP status`/`malformed response`, без тел/значений/PEM;
`PanelTlsLoader` — прежний warning `"panel TLS material is broken — HTTPS
certificate is not published: {Reason}"` с `{Reason}`=`e.Message` (сообщение
исключения загрузки PEM, не PEM/ключи; шаблон не меняется).
  Логи контейнеров/агентов в живой интеграции — этап 13.
- **`E2ePrepare`:** вывод с `[PHASE]`-метками и таймингом (publish/npm на
  хосте, docker build только из артефактов), три образа
  `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`,
  `datacluster/adminpanel:dev`; при недоступности записи в `~/.nuget/packages`
  — известный обход только в `/tmp` (`NUGET_PACKAGES=/tmp/datacluster-stage11-checks/nuget-packages`,
  копия кэша из `/tmp/datacluster-stage10-checks/nuget-packages` или
  `/tmp/datacluster-stage7-checks/nuget-packages`), факт и точная команда — в
  отчёт; файлы репозитория/версии не менять.
- **Артефакты отчёта:** `stage-11/task-6-report.md` — команды, ожидаемые/
  фактические счётчики, `EXIT`, список новых телеметрических каталогов,
  результаты зачистки, бюджеты/скипы/секреты/TODO, непроверенное.

## 11. Гейты

Этап кодовый (AdminPanel, трек B). Гейт: Release-сборка → 7 юнит-серий
`--no-build` → `DataCluster.E2ePrepare` (три образа) → интеграционные серии
`--no-build` (AdminPanel 10 и регрессия EtcdNode 93). Сборка и тесты — всегда
двумя отдельными командами; env-префикс литерально при каждой команде (не
`export`); длинные прогоны в фоне, полный вывод в файл (`cmd > лог 2>&1`);
таймауты ожиданий ≤ 30 с; бюджеты не менять. Каталог:
`/tmp/datacluster-stage11-checks/`:
```
mkdir -p /tmp/datacluster-stage11-checks/docker-config
ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage11-checks/docker-config/cli-plugins
```
Env-префикс команд (литерально):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

### 11.1. Границы диффа (база `5c0f067`)

1. `git diff --name-status 5c0f067 -- arch/ src/ frontend/ deploy/ docker/` —
   ровно **76 путей**: 4 `arch/` + 35 production `src/DataCluster.AdminPanel.*`
   + 2 `frontend/` + 23 unit-теста `src/tests/DataCluster.AdminPanel.UnitTests/`
   + 12 integration-тестов `src/tests/DataCluster.AdminPanel.IntegrationTests/`.
   Статусы: `M` для существующих, `A` для новых; удалённых production-файлов
   нет. Полный перечень:
   - `arch/`: `adminpanel/README.md` (M), `adminpanel/01-architecture.md` (M),
     `adminpanel/02-etcd-contract.md` (M), `adminpanel/03-panels.md` (M);
   - production `src/DataCluster.AdminPanel.Core/`: `PanelKey.cs` (A),
     `ClusterModels.cs` (A), `EtcdStatus.cs` (M),
     `Alerting/Rules/EtcdAlarmRule.cs` (M),
     `Alerting/Rules/EtcdEndpointDownRule.cs` (M),
     `Alerting/Rules/WorkerApiUnreachableRule.cs` (M),
     `DataCluster.AdminPanel.Core.csproj` (M);
   - production `src/DataCluster.AdminPanel.Etcd/`:
     `Api/PanelKeyPrefixes.cs` (A), `Api/AdminPanelApiModels.cs` (A),
     `Api/AdminPanelApiParser.cs` (A), `Api/IAdminPanelDataGateway.cs` (A),
     `Api/AdminPanelDataGateway.cs` (A),
     `Parsing/EtcdDomainParser.cs` (M), `Parsing/EtcdSnapshotsParser.cs` (M),
     `Parsing/ServicesParser.cs` (M), `Parsing/WorkerCertParser.cs` (M),
     `SnapshotRefresher.cs` (M), `SnapshotBuilder.cs` (M),
     `Settings/PanelSettingsRefresher.cs` (M),
     `Settings/PanelSettingsParser.cs` (M), `Settings/PanelSettingsSnapshot.cs` (M),
     `EtcdOptions.cs` (M), `Workers/IWorkerApiGateway.cs` (M),
     `Workers/WorkerApiGateway.cs` (M), `DataCluster.AdminPanel.Etcd.csproj` (M);
   - production `src/DataCluster.AdminPanel.Api/`: `Https/PanelTlsOptions.cs` (A),
     `Auth/AuthOptions.cs` (M), `Auth/AdminAuthenticator.cs` (M),
     `Https/PanelTlsLoader.cs` (M),
     `Configuration/AdminPanelEnvironmentSource.cs` (M), `Program.cs` (M),
     `appsettings.json` (M), `Operations/EtcdConfigCommands.cs` (M),
     `Operations/WorkerCommands.cs` (M), `Operations/OperationsModule.cs` (M);
   - `frontend/src/api/queries.ts` (M), `frontend/src/pages/WorkersPage.tsx` (M);
   - unit-тесты `src/tests/DataCluster.AdminPanel.UnitTests/`:
     `Api/AdminPanelApiParserTests.cs` (A), `Api/AdminPanelDataGatewayTests.cs` (A),
     `CoreSnapshotTests.cs` (M), `Alerting/EtcdAlarmRuleTests.cs` (M),
     `Inspection/EtcdMapperTests.cs` (M), `Etcd/SnapshotBuilderTests.cs` (M),
     `Etcd/SnapshotRefresherTests.cs` (M), `Certs/CertificateCheckServiceTests.cs` (M),
     `Parsing/EtcdDomainParserTests.cs` (M), `Parsing/EtcdSnapshotsParserTests.cs` (M),
     `Parsing/ServicesParserTests.cs` (M), `Parsing/WorkerCertParserTests.cs` (M),
     `Settings/PanelSettingsRefresherTests.cs` (M),
     `Settings/PanelSettingsParserTests.cs` (M), `Settings/PanelSettingsStoreTests.cs` (M),
     `Auth/AdminAuthenticatorTests.cs` (M), `Auth/AdminLoginServiceTests.cs` (M),
     `Https/PanelTlsLoaderTests.cs` (M),
     `Program/AdminPanelEnvironmentSourceTests.cs` (M),
     `Program/ApiOptionsTests.cs` (M), `Operations/EtcdConfigCommandsTests.cs` (M),
     `Operations/WorkerCommandsTests.cs` (M), `Workers/WorkerApiGatewayTests.cs` (M);
   - integration-тесты `src/tests/DataCluster.AdminPanel.IntegrationTests/`:
     `DataCluster.AdminPanel.IntegrationTests.csproj` (M),
     `FakeAdminPanelBackend.cs` (A), `PanelApiTestKit.cs` (A),
     `FakeEtcdNodeAgent.cs` (M), `EtcdContainerFixture.cs` (M),
     `AuthIntegrationTests.cs` (M), `ApiGuardIntegrationTests.cs` (M),
     `HealthzIntegrationTests.cs` (M), `CertChecksIntegrationTests.cs` (M),
     `EtcdSnapshotIntegrationTests.cs` (M), `WorkerApiIntegrationTests.cs` (M),
     `AdminPanelApiIntegrationTests.cs` (A).
   - `deploy/` и `docker/` — пусто.
2. **Чужие области (должны быть пусты):**
   `git diff --name-only 5c0f067 -- src/DataCluster.EtcdNode.* src/DataCluster.Shared.* src/DataCluster.StartupPanel.* src/tests/DataCluster.StartupPanel.* src/tests/DataCluster.Shared.Etcd.UnitTests src/tests/DataCluster.Shared.Core.UnitTests src/tests/DataCluster.Shared.Docker.UnitTests src/tests/DataCluster.Shared.Metrics.UnitTests arch/etcdnode arch/startup-panel deploy docker`
   — пусто.
   В частности, явно проверить пути трека A (этап 9):
   `git diff --name-only 5c0f067 -- arch/startup-panel src/DataCluster.StartupPanel.* src/DataCluster.Shared.Docker deploy/startup-panel src/tests/DataCluster.StartupPanel.UnitTests src/tests/DataCluster.Shared.Docker.UnitTests`
   — пусто. Также пусто для `src/DataCluster.EtcdNode.*`, `src/DataCluster.Shared.Etcd`,
   `src/DataCluster.Shared.Core`, `src/DataCluster.Shared.Tls`,
   `src/DataCluster.Shared.Metrics`, `arch/etcdnode`, `deploy/etcd`, `docker/**`.
   Документы этапа: `git diff --name-status 5c0f067 -- docs/superpowers/2026-12-20-etcd-gateway/stage-11`
   — только `plan.md`, `review.md`, `task-*-report.md`; чужие untracked
   (`src/.idea/` и т. п.) не трогать. `git status --short` — только ожидаемые
   изменения/документы этапа; `git diff --check` — пусто.
3. **Grep-гейты (production):**
   - `grep -rn 'DataCluster.Shared.Etcd\|IEtcdGateway\|EtcdGateway\|EtcdEndpointFailover\|EtcdUnreachableException' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd --include='*.cs' --include='*.csproj' --exclude-dir=obj --exclude-dir=bin`
     — пусто (exit 1);
   - `grep -n 'DataCluster.Shared.Etcd' src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj src/DataCluster.AdminPanel.Core/DataCluster.AdminPanel.Core.csproj src/DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj`
     — пусто;
   - `grep -rn '"/api/admin-panel/config"' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Etcd --include='*.cs' --exclude-dir=obj`
     — 2 строки: `Operations/EtcdConfigCommands.cs` и `Operations/WorkerCommands.cs`;
   - `grep -rn '"/api/admin-panel/keys"\|"/api/admin-panel/cluster/' src/DataCluster.AdminPanel.Etcd/Api/*.cs`
     — 4 строки (`/keys`, `cluster/members`, `cluster/alarms`, `cluster/maintenance`);
   - `grep -rn '"/api/restart"\|"/api/config"' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Etcd --include='*.cs' --exclude-dir=obj`
     — пусто; `grep -rn '"/api/etcd/config"' src/DataCluster.AdminPanel.Etcd --include='*.cs' --exclude-dir=obj`
     — пусто; `grep -n '"/api/etcd/config"' src/DataCluster.AdminPanel.Api/Operations/OperationsModule.cs`
     — 1 строка (UI-маршрут сохранён);
   - `grep -rn 'SendToAsync\|RestartAsync\|restartEtcdNode' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Etcd src/DataCluster.AdminPanel.Core frontend/src --include='*.cs' --include='*.ts' --include='*.tsx' --exclude-dir=obj --exclude-dir=bin --exclude-dir=node_modules`
     — пусто;
   - `grep -rn 'restartEtcdNode\|Подтвердите рестарт' frontend/src` — пусто;
     `grep -n 'Modal\|restartEtcdNode\|pendingRestart' frontend/src/pages/WorkersPage.tsx frontend/src/api/queries.ts`
     — пусто;
   - `grep -rn 'RequestTimeoutSeconds\|AdminPanel:Etcd:Endpoints\|ADMINPANEL_ETCD__ENDPOINTS' src/DataCluster.AdminPanel.* src/tests/DataCluster.AdminPanel.* arch/adminpanel --include='*.cs' --include='*.json' --include='*.md' --exclude-dir=obj --exclude-dir=bin`
     — пусто;
   - `grep -rn 'endpoint из настроек\|data reads are unaffected' src/DataCluster.AdminPanel.Core --include='*.cs' --exclude-dir=obj`
     — пусто; `grep -n 'snapshot stays previous' src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs`
     — 1; `grep -n 'cluster/maintenance' src/DataCluster.AdminPanel.Core/Alerting/Rules/EtcdEndpointDownRule.cs`
     — 1 (строка XML-комментария; remedy содержит «cluster membership»);
     `grep -n 'failover over live endpoints' src/DataCluster.AdminPanel.Core/Alerting/Rules/EtcdEndpointDownRule.cs`
     — пусто; `grep -n 'panel reads via EtcdNode API' src/DataCluster.AdminPanel.Core/Alerting/Rules/EtcdEndpointDownRule.cs`
     — 1;
   - `grep -n 'ConfigurationKeyName("password_hash")' src/DataCluster.AdminPanel.Api/Auth/AuthOptions.cs`
     — 1; `grep -n 'class PanelTlsOptions' src/DataCluster.AdminPanel.Api/Https/PanelTlsOptions.cs`
     — 1; `grep -n 'Configure<PanelTlsOptions>\|AddSingleton<IAdminPanelDataGateway>' src/DataCluster.AdminPanel.Api/Program.cs`
     — 2 строки; `grep -n 'PanelKeyPrefixes.All' src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs`
     — 1; `grep -n '"/settings/docker/network"' src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs`
     — 1;
   - `grep -n 'применённая к достижимым' arch/adminpanel/02-etcd-contract.md`
     — 1; `grep -n 'значения панелью не разбираются' arch/adminpanel/02-etcd-contract.md`
     — 1; `grep -n 'точные префиксы из' arch/adminpanel/02-etcd-contract.md`
     — 1; `grep -n 'PanelTlsOptions' arch/adminpanel/01-architecture.md` — 1;
     `grep -n 'RequestTimeoutSeconds' arch/adminpanel/01-architecture.md` — пусто;
   - `grep -rn 'AddAdminPanelEnvironment\|AddSingleton<AdminPanelDataGateway>\|AddSingleton<IAdminPanelDataGateway>' src/DataCluster.AdminPanel.Api/Program.cs`
     — все 3;
   - `grep -rn 'Thread.Sleep\|Task.Delay' src/DataCluster.AdminPanel.*` — пусто
     (как на базе);
   - `git diff 5c0f067 -- src/DataCluster.AdminPanel.Api/appsettings.json` —
     удаление строки 5 `"RequestTimeoutSeconds": 2` и запятой в конце строки 4
     (`"RefreshIntervalSeconds": 3,` → `"RefreshIntervalSeconds": 3`); итог —
     валидный JSON с одним `RefreshIntervalSeconds` в блоке `"Etcd"`;
     `git diff 5c0f067 -- arch/` — только 4 файла
     `arch/adminpanel/{README,01,02,03}.md`.

### 11.2. Release-сборка

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage11-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-build-release.log
```
Ожидается: `Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`,
`EXIT=0`; собраны все проекты решения, включая `AdminPanel.Api/UnitTests/
IntegrationTests`, `E2ePrepare`. При недоступности `api.nuget.org` — допустимо
`-p:RestoreConfigFile=/tmp/datacluster-stage11-checks/NuGet.offline.config
-p:NuGetAudit=false` (файлы репозитория не меняются; факт обхода — в отчёт).

### 11.3. Юнит-серии (отдельными командами, `--no-build`, после сборки)

Команда каждого проекта — по шаблону:
`NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/<Проект>/<Проект>.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/gate-unit-<Проект>.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-unit-<Проект>.log`
(буквально тот же env-префикс, что в 11.2; каждая серия — свой лог).
Ожидаемые счётчики (база `5c0f067`, фактические baseline-числа из принятого
этапа 10):

| Серия | Ожидается |
|---|---:|
| `DataCluster.Shared.Etcd.UnitTests` | 126 passed / 0 failed / 0 skipped |
| `DataCluster.EtcdNode.UnitTests` | 511 passed / 0 failed / 0 skipped |
| `DataCluster.Shared.Core.UnitTests` | 70 passed / 0 failed / 0 skipped |
| `DataCluster.Shared.Docker.UnitTests` | 82 passed / 0 failed / 0 skipped |
| `DataCluster.Shared.Metrics.UnitTests` | 28 passed / 0 failed / 0 skipped |
| `DataCluster.AdminPanel.UnitTests` | **160** passed / 0 failed / 0 skipped |
| `DataCluster.StartupPanel.UnitTests` | 111 passed / 0 failed / 0 skipped |

Проверка: `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage11-checks/gate-unit-*.log`
— ровно 7 строк `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` с
`N = 126/511/70/82/28/160/111`; строк `Failed!`/иных чисел/`Skipped > 0` нет;
`EXIT=0` у всех 7. Пофайловая арифметика AdminPanel.UnitTests (итог 160):
Alerting 13, Auth 12, Certs 6, CoreSnapshotTests 2, Discovery 22, Etcd 18
(`SnapshotRefresherTests` 15), Https 5, Inspection 7, Operations 5
(`EtcdConfigCommandsTests` 3, `WorkerCommandsTests` 2), Parsing 12, Program 5
(`AdminPanelEnvironmentSourceTests` 3, `ApiOptionsTests` 2), Settings 8
(`PanelSettingsRefresherTests` 4, `PanelSettingsParserTests` 2,
`PanelSettingsStoreTests` 2), Workers 12 (`WorkerApiGatewayTests` 3), новые
`Api/AdminPanelApiParserTests` 26 (5 `[Fact]` + 4 `[Theory]` с 21 `[InlineData]`)
+ `Api/AdminPanelDataGatewayTests` 7 (`[Fact]`) = 33; сумма 160. Динамика по
кейсам xUnit: 122 (база) → 155 (задача 1, +33 кейса: 16 методов = 12 `[Fact]`
+ 4 `[Theory]` с 21 `[InlineData]`) → 163 (задача 2, +8 `[Fact]` исходного
объёма) → 164 (задача 3, +1: `SettingsRefresher` +1, `Parser` −1,
`ApiOptions` +1) → **159 (задача 4 `e5ab39e`, −5 `[Fact]`-кейсов:
`WorkerCommands` −2, `WorkerApiGateway` −3)** → 160 (правка N2 задачи 2
`fd01726`, +1 факт 15) = **160 на финальном HEAD**.
**Примечание для задачи 6:** плановый состав задач 2–4 — только `[Fact]`,
поэтому формула даёт однозначный ориентир 160; при фактическом оформлении
проверок задач 2–4 как `[Theory]` первичен фактический счётчик кейсов xUnit:
`155 + C2 + C3 − C4`, где `C2` — кейсы, добавленные задачей 2 (по плану 9:
8 исходного объёма + 1 факт 15 правки N2 `fd01726`), `C3` — чистый прирост
кейсов задачи 3 (по плану +1), `C4` — кейсы, удалённые задачей 4 (по плану
5). Для коммита задачи 4 `e5ab39e` (без `fd01726`) `C2 = 8`, формула даёт
159; для финального HEAD `C2 = 9` → 160. Гейт задачи 6 — на финальном HEAD,
ожидается **160**; на коммите задачи 4 — 159. Подгонять число запрещено —
фиксируется фактический `Passed!`.

### 11.4. `DataCluster.E2ePrepare` (три образа, frontend build)

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch NUGET_PACKAGES=/tmp/datacluster-stage11-checks/nuget-packages DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage11-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-e2eprepare.log
```
(при штатной записи в `~/.nuget/packages` допустимо без `NUGET_PACKAGES`;
известный инфраструктурный обход этапа 10 — копия кэша
`/tmp/datacluster-stage10-checks/nuget-packages` или
`/tmp/datacluster-stage7-checks/nuget-packages` в
`/tmp/datacluster-stage11-checks/nuget-packages`; файлы репозитория/версии не
менять; факт и команду — в отчёт). Ожидается: три образа
`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`,
`datacluster/adminpanel:dev`, строки `[PHASE]` с таймингом (publish/npm на
хосте, docker build из артефактов), `done in ... — tests can be run`,
`EXIT=0`. Этот шаг также компилирует frontend (`npm ci`/`npm run build` в
`adminpanel-image`) и тем подтверждает задачу 5.

### 11.5. Интеграционные серии (по очереди; после каждой — телеметрия и зачистка)

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-integration-adminpanel.log
```
Ожидается: одна строка `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`,
`EXIT=0`; после финальной строки — телеметрия/зачистка: 7 новых каталогов
`/tmp/datacluster-adminpanel-it-*` с `reason.txt=success` и снятыми до
удаления docker-артефактами (фикстура-классы: ApiGuard, Auth, CertChecks,
EtcdSnapshot, Healthz, WorkerApi, AdminPanelApi), контейнеров/сетей/именованных
томов прогона нет (own-only teardown), чужие не тронуты. Далее (после чистой
зачистки AdminPanel) — регрессия:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-integration-etcdnode.log
```
Ожидается: `Passed! - Failed: 0, Passed: 93, Skipped: 0, Total: 93`, `EXIT=0`;
артефакты `/tmp/datacluster-etcd*`, own-only зачистка (собственные анонимные
тома прогона, если они появились, удалить только свои — как в этапе 10), телеметрия до
удаления, контейнеры/сети/именованные тома прогона отсутствуют. Проверка:
`grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage11-checks/gate-integration-*.log`
— ровно две строки `Passed!` с 10 и 93, `Failed: 0`, `Skipped: 0`; `EXIT=0`.
Любой `Failed!`/`Skipped > 0` — провал гейта; повтор упавшего теста — только
после анализа логов и формулировки причин (TESTS.md §5).

### 11.6. Бюджеты, скипы, секреты, TODO

- `git diff 5c0f067 -- src/DataCluster.AdminPanel.Etcd/Discovery src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiOptions.cs`
  — пусто (этап 10 и таймауты не меняются); для
  `src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs`
  отдельная проверка, что изменён только комментарий:
  `git diff 5c0f067 -- src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs | grep -E '^[+-][^+-]' | grep -vE '^[+-][[:space:]]*(///|//|$)'`
  — пусто (исполняемый код `MapKey`/`Load` не меняется). Новых численных бюджетов/ключей
  нет: тик панели — существующий `AdminPanel:Etcd:RefreshIntervalSeconds` 3 с,
  discovery — канонические 5 с, HTTP-таймаут API — существующий
  `AdminPanel:Workers:TimeoutSec` 10 с; удаление `RequestTimeoutSeconds` —
  единственная правка бюджета настроек (в сторону удаления неиспользуемого).
- В логах 9 серий (7 unit + 2 integration) `Skipped: 0`, `Failed: 0`,
  `EXIT=0`, по одной строке `Passed!` на лог; команда проверки скипов в
  изменённых тестовых файлах (пустой вывод, exit 1):
  `git diff --name-only 5c0f067 -- src/tests/DataCluster.AdminPanel.UnitTests src/tests/DataCluster.AdminPanel.IntegrationTests | xargs grep -nE 'Skip[[:space:]]*=|\[(Fact|Theory)\(Skip'`
  — пусто.
- `git diff 5c0f067 -- src | grep -nE '^\+.*(TODO|FIXME)'` — пусто.
- Секреты: `grep -rn 'LogWarning\|LogInformation\|LogError' src/DataCluster.AdminPanel.Etcd src/DataCluster.AdminPanel.Api --include='*.cs' --exclude-dir=obj`
  — в новых/изменённых местах только фиксированные шаблоны/пути/статусы без
  `{Cert}`/`{Key}`/`{Pem}`/тел (кроме прежнего `PanelTlsLoader` с
  `{Reason}`=`e.Message` — §13/N13); `grep -nE 'Log(Warning|Information|Error|Debug).*(Body|Value|Pem)|(InvalidOperationException|Exception)\(.*(Body|Value|Pem)' src/DataCluster.AdminPanel.Etcd/Api/AdminPanelDataGateway.cs`
  — пусто (тела/значения не попадают в логи и сообщения исключений);
  `grep -n 'parse(response.Body)' src/DataCluster.AdminPanel.Etcd/Api/AdminPanelDataGateway.cs`
  — 1 (единственное допустимое использование тела — передача парсеру);
  `git diff 5c0f067 -- src | grep -nE '^\+.*(LogWarning|LogInformation|LogError).*\{.*(Cert|Key|Pem|Body|Value)'`
  — пусто.
- `git diff --check` — пусто; `git status --short` — только ожидаемые пути
  §11.1 + документы `stage-11/`; чужие untracked не трогать.
- Ревью: план принят до правок; после правок — ревью diff (REVIEW.md §5);
  любая правка после апрува аннулирует его.

## 12. Непроверенное

- **План построен только чтением** (стадия планирования): сборка, тесты,
  docker и `E2ePrepare` не запускались; baseline-счётчики 122/9, 126/511/70/
  82/28/111, 93 и Release 0/0 взяты из принятых логов этапа 10 (HEAD
  `5c0f067`, `stage-10/task-6-report.md`, `stage-10/review.md`) и не
  перепроверялись; исполнитель задачи 6 подтверждает их заново на своём
  Release. Фактический счётчик задачи 1 после коммита `a46deba` — **155/0/0**
  (16 тест-методов дали 33 кейса xUnit: 4 `[Theory]` с 21 `[InlineData]` +
  12 `[Fact]`); план пересчитан по фактическим кейсам: после задачи 1 — 155,
  после задачи 2 — 163 (164 после правки N2 `fd01726`), после задачи 3 — 164,
  на коммите задачи 4 `e5ab39e` — **159/0/0**, итоговый ориентир на финальном
  HEAD (после `fd01726`, +1) — **160/0/0** (задачи 2–4 по плану — `[Fact]`;
  формула пересчёта при отклонении — §11.3).
- **Реальный контур EtcdNode + панель в docker:** работа `/api/admin-panel/*`
  на настоящем агенте EtcdNode с аутентификацией etcd, discovery по живым/
  умершим узлам, инжект env e-services, перевыпуск серта пересозданием
  контейнера, приёмка панели старта — этап 13. В этапе 11 проверяется
  настоящий HTTPS/mTLS на in-process `FakeEtcdNodeAgent` (Kestrel, CA/серты
  `TestPki`, динамический порт) и юнитами; реализация EtcdNode-обработчиков
  уже принята этапами 6/7 и не меняется.
- **Redaction реального секретного ответа** (`value_b64` без `key_pem` и
  `{"key","error"}` для не-JSON секрета) проверяется на EtcdNode-стороне
  этапами 6/7; на стороне панели — только юнит-тесты парсера
  (`ParseKeys_ErrorItem...`, `ParseKeys_Decoded...`) и `RedactedKeyError...`
  на стабе; живой ответ EtcdNode с redaction панель не получала.
- **Frontend:** `npm run build` и `E2ePrepare` в планировании не запускались;
  типизация/сборка SPA проверяются в задаче 5/6; unit-тесты frontend
  (`workerApplyStatus.test.ts`) не входят в backend-серии и не меняются.
- **Параллельный трек A (этап 9)** в этом worktree не читался/не менялся;
  его файлы и счётчики (StartupPanel 111, Shared.Docker 82) взяты с базы
  `5c0f067`; после мержа трека A в ветку задачи объединённые счётчики могут
  измениться — гейт этапа 11 считается на ветке трека B от `5c0f067`.
- **Текущий код трека B после этапа 10** (`DiscoveryPoller.ExecuteAsync` 5 с,
  реальный HTTPS discovery) принят ревью этапа 10; этап 11 его не переделывает
  и не перепроверяет живьём.
- **Нестабильные тесты** на стадии плана неизвестны; при выявлении — порядок
  TESTS.md §5 (отдельный пункт плана, новый субагент, полный дифф-ревью).

## 13. Самопроверка

- [x] **Покрытие спеки:** каждый пункт этапа 11 (§4.3–4.5, §5.1–5.3,
  §6.2–6.3, §7 этап 11, канон 01/02/03/07/09/00/e-services) сопоставлен с
  задачей в таблице §5; требования вне спеки/канона не добавлены (удаление
  рестарт-прокси и SPA-кнопки — прямое следствие §4.3 «`/api/restart`
  отменяется», §5.2 «панель не вызывает старт/стоп», канона 02 §6, 03 §1/§3).
- [x] **Нет заглушек и недоговорённостей:** все решения
  (набор префиксов, парсинг, redaction-элементы, маппинг maintenance,
  поведение при сбоях, FailTick, env auth/TLS, удаление опций/методов,
  тестовые дубли, счётчики, команды гейтов) зафиксированы явно.
- [x] **Согласованность типов/имён между задачами:** `PanelKey`/`PanelMember`/
  `PanelAlarm`/`PanelAlarmType` (задача 1) используются `EtcdStatus`/
  `EtcdAlarmRule`/парсерами/`SnapshotRefresher`/тестами (задача 2);
  `IAdminPanelDataGateway`/`AdminPanelDataGateway`/`PanelKeyPrefixes.All`
  (задача 1) — `SnapshotRefresher` (2), `PanelSettingsRefresher` (3),
  `PanelApiTestKit` (2), интеграцией (4); `AuthOptions.PasswordHash`,
  `PanelTlsOptions` (3) — `AdminAuthenticator`/`PanelTlsLoader`/Program/
  тесты (3); пути `/api/admin-panel/*` едины в §4, задачах 1/2/4 и гейтах §11;
  `FakeAdminPanelBackend`/`FakeEtcdNodeAgent` (2) — `PanelFactory` (2/3) и
  интеграционные факты (4).
- [x] **Номера строк/якоря:** все `файл:строка` даны по базе `5c0f067`;
  для файлов, изменяемых несколькими задачами (`Program.cs`,
  `SnapshotRefresherTests.cs`, `PanelFactory`, `WorkerApiIntegrationTests.cs`,
  `FakeEtcdNodeAgent.cs`, `RecordingGateway`), в поздних задачах указаны
  текстовые якоря/имена типов, а не устаревшие номера строк.
- [x] **Порядок оставляет дерево собираемым:** задача 1 — только новые типы;
  задача 2 одновременно меняет Core/Etcd/Program/тесты/интеграционную
  инфраструктуру; задача 3 — только после снятия всех потребителей
  `IEtcdGateway` и удаления временного `StubEtcdGateway`; задача 4 удаляет
  `SendToAsync`/рестарт вместе с тестами и fake-маршрутами; задача 5 —
  независимые frontend-файлы; задача 6 — только гейты/отчёт.
- [x] **TDD-фазы:** у каждой кодовой задачи названы тесты, причина красной
  фазы и ожидаемые сообщения/исключения, зелёная фаза минимальна; задачи 0/5
  имеют grep-красную/зелёную; задача 6 — проверочная без изменения кода.
- [x] **Счётчики:** 122 → 155 → 163 → 164 → 159 (задача 4 `e5ab39e`) → 160
  (правка N2 `fd01726`, +1) unit (итог на финальном HEAD 160; кейсы xUnit,
  задача 1 — 33 кейса 16 методами), 9 → 10
  integration; остальные серии 126/511/70/82/28/111, EtcdNode-интеграция 93;
  арифметика по файлам сведена в §11.3; `E2ePrepare` — 3 образа.
- [x] **Гейты проверяемы и не дают ложных срабатываний:** база диффа явно
  `5c0f067`, параллельный трек A перечислен в «не менять» и исключён из
  ожидаемых 76 путей; grep-гейты учитывают оставшийся UI-маршрут
  `PUT /api/etcd/config` и тестовый харнесс `Shared.Etcd`; `git diff --check`
  и проверки секретов/TODO заданы командами; ожидаемые выводы совпадают с
  форматом `dotnet test`/сборки.
- [x] **Объём/откат/риски/телеметрия/непроверенное** заполнены: все 76 путей
  перечислены поимённо, откат через `git revert` без миграций, риски — с
  последствием и обнаружением, телеметрия — каталоги/логи/7 артефактов
  AdminPanel-серии, непроверенное отделено от фактов.

### Исправления по ревью плана (N1–N13)

| Пункт | Статус | Исправлено чем |
|---|---|---|
| N1 | исправлено | `SnapshotBuilder.cs` добавлен в задачу 3 (файлы и шаг 12: удалить только `using DataCluster.Shared.Etcd.Client;`, сигнатура `Build` не меняется), исключён из списка «Не меняются» §2, включён в §11.1; с учётом N14/N15 итог — 35 production-путей / **76 путей** всего (обновлены §1.2, §6 задача 6, §7, §11.1, §13) |
| N2 | исправлено | Ссылки на `appsettings.json` исправлены на `:3–6` (17 строк); задача 3 шаг 9 и §4.5: удалить свойство `RequestTimeoutSeconds` (строка 5) и запятую строки 4 (`"RefreshIntervalSeconds": 3,` → `"RefreshIntervalSeconds": 3`) — валидный JSON; §11.1.3 ожидает именно такой diff |
| N3 | исправлено | Задача 0: добавлена правка `01-architecture.md` §4 строк 48–50 (строка 47 «Форма входа — только пароль…» сохраняется; хэш — из env, без «Хэш — ключ etcd»), §3.1/§3.2 и файлы задачи 0 обновлены; grep-гейт задачи 0 проверяет отсутствие «Хэш — ключ» |
| N4 | исправлено | §11.6: `AdminPanelEnvironmentSource.cs` исключён из diff-гейта «пусто»; отдельная команда проверяет, что изменены только строки комментария (`grep -E '^[+-][^+-]' \| grep -vE '^[+-][[:space:]]*(///\|//\|$)'` — пусто) |
| N5 | исправлено | §11.6: запретный grep `Body\|Value\|Pem` заменён на проверку отсутствия этих слов в аргументах логирования/исключений `AdminPanelDataGateway.cs`; отдельно `parse(response.Body)` — 1 допустимое использование |
| N6 | исправлено | Задача 0: в `02-etcd-contract.md` §3 заменена строка 51 — `PanelMember`: `id, name, peer_urls, client_urls, is_learner`; лидер вычисляется из `maintenance.leader`→`LeaderMemberId`, в `PanelMember` не хранится; grep-гейт «признак лидера» пуст |
| N7 | исправлено | Задача 0: добавлена правка `03-panels.md` §4 строка 71 (`etcd-endpoint-down`: endpoint из `cluster/maintenance` (`EtcdStatus.Endpoints`)); файлы/критерий задачи 0 и arch-список §11.1 (4 файла, всего 76 путей с N14/N15) обновлены |
| N8 | исправлено | §3.1: `Core.csproj:8` (20 строк), `Etcd.csproj:8` (25 строк), `IntegrationTests.csproj:1–36` (`<Using>` строка 7) |
| N9 | исправлено | Задача 2: явно указано удалить `using DataCluster.Shared.Etcd.Client;` и оставить существующий `using DataCluster.AdminPanel.Core;` без дублирования (CS0105) для всех четырёх парсеров |
| N10 | исправлено | Задача 3, красная фаза: `CS1729: "AdminAuthenticator" не содержит конструктор, принимающий 3 аргумента` |
| N11 | исправлено | Задача 5, красная фаза: точный вывод grep — `queries.ts:58–59`, `WorkersPage.tsx:3,26,111` |
| N12 | исправлено | Задача 3: явно добавлены точечные обновления комментариев `Program.cs:20–21,92–93`, `AdminAuthenticator.cs:7`, `PanelTlsLoader.cs:10–13` без изменения поведения |
| N13 | исправлено | Выбран вариант (а): существующий warning `PanelTlsLoader` с `{Reason}`=`e.Message` сохраняется; §4.5, задача 3 шаг 4, §8 риск 12 и §10 приведены к точной формулировке (e.Message загрузки PEM, не PEM/ключи; шаблон не меняется) |

### Исправления по повторному ревью (N14–N25)

| Пункт | Статус | Исправлено чем |
|---|---|---|
| N14 | исправлено | `EtcdEndpointDownRule.cs` включён в задачу 2 (файлы и шаг 7): XML-комментарий и remedy переведены на endpoint из `cluster/maintenance`/членов кластера, message — `etcd member unavailable`; убран `ADMINPANEL_ETCD__ENDPOINTS`; файл добавлен в §11.1, §2 «Не меняются» и §7; итог — **35 production / 76 путей**, обновлены §1.2, §6, §11.1, §13; grep-гейт `endpoint из настроек\|data reads are unaffected` пуст |
| N15 | исправлено | `WorkerApiUnreachableRule.cs` включён в задачу 2 (шаг 7): message заменён на «data reads (keys/cluster) and contour membership mutations/config proxy return 503; snapshot stays previous»; файл в §11.1/§7, счётчики 35/76; grep-гейт проверяет отсутствие старого текста и наличие нового |
| N16 | исправлено | Задача 4, факт `AdminPanelApiIntegrationTests`: добавлены `var ct = TestContext.Current.CancellationToken;` и `HttpStatusCode.NoContent` (квалифицировано) |
| N17 | исправлено | Явно перечислены using: `System.Text.Json` в `AdminPanelDataGatewayTests`; полный набор для `PanelApiTestKit` (`Etcd`, `Etcd.Discovery`, `Etcd.Workers`, `DependencyInjection`, `Logging.Abstractions`, `Options`); `Etcd.Api` в `SnapshotRefresherTests`, `PanelSettingsRefresherTests`, `EtcdSnapshotIntegrationTests`, `CertChecksIntegrationTests`, `WorkerApiIntegrationTests`; `Shared.Core` в `PanelSettingsRefresherTests`; `Microsoft.Extensions.Options` в `AdminAuthenticatorTests`/`AdminLoginServiceTests`; using новых production-файлов (`Parser`, `DataGateway`, models) и `System.Text`/`System.Text.Json` в `FakeEtcdNodeAgent` |
| N18 | исправлено | Диапазон `01-architecture.md` §4 исправлен на строки 48–50 в файлах задачи 0 и шаге 2; явно указано, что строка 47 «Форма входа — только пароль…» сохраняется; таблица N3 обновлена |
| N19 | исправлено | В `SnapshotRefresherTests.Reads_SeededDomain_And_BuildsSnapshot` добавлена литеральная проверка `PanelKeyPrefixes.All.Should().Equal("/etcd/config", "/etcd/nodes/", "/etcd/snapshots", "/settings/services/", "/settings/adminpanel/", "/settings/docker/network", "/workers/api_tls/")`; задача 1 шаг 5 и риск №2 обновлены (сравнение константы с собой исключено); счётчики не изменились (итог 160/10) |
| N20 | исправлено | Задача 4 шаг 6: удаление состояния — строки 27–29 (`RestartStatus`/`ConfigStatus`/`LastConfigBody`), свойства 53–65 — по именам (`RestartStatusCode`/`ConfigPutStatusCode`/`LastConfigBody`); `DiscoveryStatus`/`DiscoveryBody` (30–31) и `DiscoveryStatusCode`/`DiscoveryBody`/`DiscoveryCalls` (67–79) явно не трогать |
| N21 | исправлено | Задача 2: для `CertificateCheckServiceTests` однозначно — удалить `using DataCluster.Shared.Etcd.Client;` (строка 7), существующий `using DataCluster.AdminPanel.Core;` (строка 3) оставить, второй не добавлять |
| N22 | исправлено | Задача 2: для `CertChecksIntegrationTests` явно создать/заполнить `discovery` с `new WorkerEndpoint("etcd-node-1", agent.Url, 1759330000)` до `PanelApiTestKit.Gateway` (заменить пустой `new DiscoveryStore()`); для `WorkerApiIntegrationTests` указано использовать уже заполненный `discovery` (строки 24–25); в задаче 3 подтверждено сохранение `discovery` с `agent.Url` |
| N23 | исправлено | Задача 3: обновить XML-комментарий `PanelSettingsRefresher.cs:11–15`, комментарий `DataCluster.AdminPanel.Etcd.csproj:3–4`; явно удалить старый XML-комментарий `PanelSettingsParser.cs:6–10` и строку `using Shared.Etcd.Client` при замене файла |
| N24 | исправлено | §11.6: заглушка `<изменённые тестовые файлы>` заменена конкретной командой `git diff --name-only 5c0f067 -- src/tests/DataCluster.AdminPanel.UnitTests src/tests/DataCluster.AdminPanel.IntegrationTests \| xargs grep -nE 'Skip[[:space:]]*=\|\[(Fact\|Theory)\(Skip'` — пустой вывод |
| N25 | исправлено | §3.1: в перечень потребителей `EtcdOptions` добавлен `Inspection/OverviewQuery.cs:74–85` (использует только `RefreshIntervalSeconds`); в §2 указано, что `OverviewQuery.cs` не меняется |

### Исправления по повторному ревью 2 (N26–N34)

| Пункт | Статус | Исправлено чем |
|---|---|---|
| N26 | исправлено | Задача 1, факт 1 `AdminPanelDataGatewayTests`: добавлено `var ct = TestContext.Current.CancellationToken;` перед `ReadKeysAsync`; задача 4, негативный сценарий `WorkerApiIntegrationTests`: `ct` заменён на `TestContext.Current.CancellationToken` |
| N27 | исправлено | Задача 2, `EtcdContainerFixture.PanelFactory`: в список using добавлен `Microsoft.Extensions.Hosting` (рядом с `Microsoft.Extensions.DependencyInjection.Extensions`) для `IHostedService` |
| N28 | исправлено | §4.4 и задача 2 (шаг 3): в `FailTick` явно `var error = Result.Failed(new InvalidOperationException(reason));` вместо `EtcdUnreachableException`; тип из `SnapshotRefresher.cs` удаляется, критерий задачи 2 и grep-гейт задачи 3 проверяют отсутствие `EtcdUnreachableException` |
| N29 | исправлено | Задача 2, шаг 3 `SnapshotRefresher.cs`: явно добавить `using DataCluster.AdminPanel.Etcd.Api;` и удалить `using DataCluster.Shared.Etcd.Client;`; перечислены остальные using файла |
| N30 | исправлено | Задача 4, шаг 6 `FakeEtcdNodeAgent.cs`: номера строк базового файла убраны для маршрутов/состояния/свойств; удалять по именам после задачи 2; `Discovery*` не трогать |
| N31 | исправлено | Задача 2, шаг 7: hint `EtcdEndpointDownRule.cs:21` заменён на `"etcd member not responding: the panel reads via EtcdNode API, but quorum and performance depend on all members"`; §11.1 grep-гейт проверяет отсутствие `failover over live endpoints` и наличие нового текста |
| N32 | исправлено | Задача 3, шаг 11: в XML-комментарии `AdminPanelEnvironmentSource` угловые скобки экранированы как `&lt;NAME__...&gt;` / `&lt;Name&gt;` |
| N33 | исправлено | Задача 4: `WorkerCommands.cs:40` — комментарий `GET /api/admin-panel/config`; `IWorkerApiGateway.cs:7–8` — убрано «конкретного instance»; `FakeEtcdNodeAgent` — summary описывает `/healthz`, `/api/discovery/nodes`, `/api/admin-panel/*`; задача 2: `EtcdAlarmRule.cs:5` — `/api/admin-panel/cluster/alarms` |
| N34 | исправлено | Задача 2, стаб `StubAdminPanelDataGateway`: добавлено `public List<KeyParseError> KeyErrors { get; } = [];`, возвращается в `KeysReadResult.Errors` (`new KeysReadResult(items, [.. KeyErrors])`); факт 13 использует `data.KeyErrors` |

### Уточнение по ревью реализации задачи 2 (N2)

- §4.4 п.5: в сравнение неизменного тика включены `keys.Value.Errors`
  (`_lastKeyErrors` в `RememberTick`; `TickUnchanged` сравнивает
  `keys.Value.Errors.SequenceEqual(_lastKeyErrors)`): появление/исчезновение/
  изменение redaction-ошибки без изменения остальных данных пересобирает
  снапшот и обновляет `ParseErrors`; при неизменных ошибках прежний
  `ParseErrors` остаётся актуальным.
- Задача 2: в шаге 3 добавлены `_lastKeyErrors` и сравнение/запоминание
  `keys.Value.Errors`; в `SnapshotRefresherTests` добавлен факт 15
  `RedactionErrorAppearsOrDisappears_RebuildsSnapshot` (появление и исчезновение
  ошибки без изменения ключей/членов/тревог/endpoint'ов).
- Счётчики: задача 2 — 163 на коммите (8 `[Fact]`), +1 факт 15 правки N2
  `fd01726` → 164; задача 3 — 164; задача 4 `e5ab39e` — **159** (164−5);
  после `fd01726` — **160 на финальном HEAD**, гейт задачи 6 = 160/0/0
  (формула: `155 + C2 + C3 − C4`; на `e5ab39e` `C2 = 8` → 159, на финальном
  HEAD `C2 = 9` → 160, `C3 = +1`, `C4 = 5`).
