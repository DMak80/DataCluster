# Этап 4 — Ядро шлюза: план

Ветка задачи: `feat-etcd-gateway`.
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
План этапа 3 (образец формата и глубины): [`../stage-3/plan.md`](../stage-3/plan.md).
Этап: 4 — «Ядро шлюза» (код агента EtcdNode).
Зависимость: этап 3 [→ 3] — принят (пост-ревью коммит `830d05d`, HEAD ветки
на начало этапа 4).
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
9. [Передача этапам 5–7](#9-передача-этапам-57)

## 1. Цель и границы этапа

### 1.1. Цель

Кодовый этап ядрового трека: существующий mTLS API EtcdNode переводится на
модель секций с авторизацией по CN, операции переезжают по секциям, а
операция рестарта заменяется остановом. Состав — ровно формулировка спеки §7
«Этап 4»: «**Ядро шлюза.** Секции и CN-авторизация; переезд операций;
`/api/etcd/config`, `/api/etcd/stop` (вместо `/api/restart`). [→ 3]».

Что это означает по канону:

1. **Секции и CN-авторизация** —
   [`arch/etcdnode/09-api-sections.md`](../../../../arch/etcdnode/09-api-sections.md)
   §1–§2, §6–§7 и [`arch/etcdnode/07-api.md`](../../../../arch/etcdnode/07-api.md)
   §1: открытая зона (`/healthz`, `/metrics`, `GET /api/discovery/nodes`),
   закрытые секции `/api/etcd/*` (CN `etcdnode`), `/api/admin-panel/*`
   (CN `adminpanel`), зарезервированная `/api/s3worker/*` (CN `s3worker`
   проходит авторизацию и получает 404 — операций нет; чужой CN — 403),
   неизвестный раздел — 404, чужая секция/чужой/неизвестный CN — 403,
   закрытый `/api/*` без валидного серта — 401; проверка CN — до обработчика;
   бутстрап-исключение `09` §4 сохраняется без изменений.
2. **Переезд операций** — `07-api.md` §2: `GET /api/etcd/config` (ныне
   `GET /api/config`), `PUT /api/etcd/config` (остаётся на месте),
   `POST /api/etcd/stop` (вместо `POST /api/restart`), `POST /api/etcd/password`
   (уже на месте, этап 3). Прежние маршруты `POST /api/restart` и
   `GET /api/config` удаляются без замены (404 с валидным сертом; без серта —
   401).
3. **Операция останова** — `POST /api/etcd/stop` и процесс H
   ([`arch/etcdnode/processes/h-node-stop.md`](../../../../arch/etcdnode/processes/h-node-stop.md),
   значения состояний — [`processes/enums.md`](../../../../arch/etcdnode/processes/enums.md)
   §8): тело не читается, 202 отдаётся до останова, повторный вызов в любом
   состоянии — 202 (идемпотентно), 409 не используется, 503 операция не
   отдаёт; исполняется docker-stop своего контейнера через docker-транспорт;
   подъёма в операции нет (managed поднимает repair лидера, seed/external —
   владелец; эталонная таблица политик —
   [`06-node-supervision.md`](../../../../arch/etcdnode/06-node-supervision.md) §5).

### 1.2. Что НЕ делается (вне этапа 4)

- **Discovery** (`GET /api/discovery/nodes` — агрегация живых EtcdNode,
  формат ответа, обновление списков) — этап 5 спеки §7. Этап 4 лишь
  распознаёт `GET` точного пути `/api/discovery/nodes` (допустим завершающий
  `/`) как открытую зону в middleware (без серта запрос проходит авторизацию
  и до появления маршрута получает 404, а не 401/403; не-GET без серта →
  401).
- **Операции панели** (`GET/PUT /api/admin-panel/config`,
  `POST /api/admin-panel/keys`, `GET /api/admin-panel/cluster/*`) — этап 6.
  Этап 4 лишь разрешает секцию CN `adminpanel` в middleware: без маршрутов
  запросы этой секции получают 404 (до этапа 6), а CN `adminpanel` в
  `/api/etcd/*` — 403.
- **Политика контейнеров и клиентский серт панели** (отказ от docker-политики
  перезапуска у контейнеров EtcdNode; передача клиентского серта панели через
  env в e-services) — этап 7. Этап 4 не меняет `RestartPolicy` контейнеров,
  `ManagedServiceProcess`, `EtcdNodeProvisioner`, `e-services`, `f-api-tls`.
- **StartupPanel** (пароль оператора, временный CA, публикация API seed на
  host loopback) — этапы 8–9; **AdminPanel** (входные точки API, discovery,
  чтение через API, удаление etcd-клиента) — этапы 10–11; **харнесс в роли
  seed целиком** — этап 12; **интеграционная приёмка по покрытиям §6.2 и
  приёмочный прогон стартовой панели** — этап 13. Код панелей, `deploy/`,
  `docker/` в этапе 4 не меняется.
- Секции `/api/s3worker/*` как операции — задел задачи `feat-s3worker` /
  будущих задач; в этапе 4 секция зарезервирована: CN `s3worker` проходит
  авторизацию по CN и получает 404 (операций нет), чужой CN — 403.
- Новые ключи etcd, новые состояния вне `enums` §8, новые доменные метрики,
  новые численные бюджеты/таймауты, P/Invoke, изменения `Shared.Tls`
  (`ClientCertAuthMiddleware` не трогается), `Shared.Etcd`, `Shared.Docker`,
  `Shared.Metrics`, панелей.
- Поведение `/api/etcd/password` (CN/временный CA, атомарность, коды
  200/400/409, метрика `password`) и `PUT /api/etcd/config` (валидация N,
  кворум-гвард, RMW по `mod_revision`, txn на URL лидера etcd, коды
  200/400/409/503) не меняется; `EtcdLeaderGate`, `EtcdLeaderEndpoint`,
  `EtcdNodeApiFactory`-декораторы RMW-гонки и Status без auth остаются как
  есть.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Все задачи §5 выполнены в порядке графа (задачи 0 → (1 ∥ 2) → 3 → 4 → 5).
2. Канон обновлён ДО кода (задача 0): уточнения `07-api.md` §2 (stop не
   отдаёт 503; старые маршруты — 404 с валидным сертом/401 без серта),
   `09-api-sections.md` §2 (неизвестный раздел — 404 независимо от CN; общее
   правило «чужой CN → 403» сохраняется) и §7 (зарезервированная секция
   `/api/s3worker/*`: CN `s3worker` проходит авторизацию и получает 404
   до появления операций; чужой CN — 403), `processes/h-node-stop.md` §1
   (исполнитель/тик процесса H, независимость от etcd/лидерства/auth).
   Остальной канон этапа 4 уже соответствует цели (подготовлен этапами 1–2) —
   эти файлы не меняются.
3. В коде: `EtcdNodeApiAuthMiddleware` реализует секции/CN по `09` §1–§2,
   §4, §6–§7; `GET /api/etcd/config`, `PUT /api/etcd/config`,
   `POST /api/etcd/stop`, `POST /api/etcd/password` — единственные маршруты
   секции `/api/etcd/*`; `POST /api/restart` и `GET /api/config` отсутствуют
   (404 с валидным сертом; 401 без серта); `RestartHandler`,
   `IContainerShutdown`/`SupervisordShutdown` удалены; `POST /api/etcd/stop`
   реализован через `NodeStopProcess` (`enums` §8) и `IContainerSelfStop`
   (docker-stop своего контейнера, Plain и Swarm).
4. Тесты: `EtcdNode.UnitTests` — 462 passed / 0 failed / 0 skipped
   (база 425: −2 `RestartHandlerTests`, −2 `SupervisordShutdownTests`,
   +10 `NodeStopProcessTests`, +1 `SwarmSelfStopTests`,
   +30 `ApiSectionsMiddlewareTests`); интеграционные
   `DataCluster.EtcdNode.IntegrationTests` — 71 passed / 0 failed / 0 skipped
   (база 62: +3 `EtcdApiTests`, +6 `ApiSectionsTests`); остальные юнит-серии
   без изменений счётчиков (Shared.Etcd 126, Shared.Core 70, Shared.Docker 82,
   Shared.Metrics 28, AdminPanel 96, StartupPanel 110).
5. Гейт EtcdNode-кода (AGENTS.md) пройден на свежем Release: Release-сборка
   (`dotnet build src/DataCluster.slnx -c Release`) — 0 ошибок/0
   предупреждений (TreatWarningsAsErrors) → юнит-серии `--no-build` → 
   `DataCluster.E2ePrepare` (три образа) → интеграционная серия EtcdNode
   `--no-build` — отдельными командами, env-префикс при команде, полные логи
   в файлы, зачистка и телеметрия по AGENTS.md/TESTS.md, скипов нет.
6. Границы диффа: только `arch/etcdnode/{07-api.md,09-api-sections.md,processes/h-node-stop.md}`,
   `docs/superpowers/2026-12-20-etcd-gateway/stage-4/{plan.md,review.md}`,
   `src/DataCluster.EtcdNode.App/**`, `src/DataCluster.EtcdNode.Core/**`,
   `src/DataCluster.Shared.Core/Hosting/LoopWatchdog.cs` (только комментарий),
   `src/tests/DataCluster.EtcdNode.UnitTests/**`,
   `src/tests/DataCluster.EtcdNode.IntegrationTests/**`; `deploy/`, `docker/`,
   панели, `Shared.Tls`, `Shared.Etcd`, `Shared.Docker`, `Shared.Metrics` не
   меняются; старых имён маршрутов `/api/restart`, `/api/config` в продуктовом
   коде EtcdNode нет (`grep` §6).
7. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Исходное состояние и расхождения

### 2.1. Что уже есть в коде (вход этапа 4, HEAD `830d05d`)

- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (105 строк):
  - `PUT /api/etcd/config` — `PutEtcdConfigHandler`, коды 200/400/409/503,
    метрика `put-etcd-config` (строки 20–42);
  - `GET /api/config` — `EtcdNodeEffectiveConfig.From`, метрика `get-config`
    (строки 44–52);
  - `POST /api/restart` — `RestartHandler.Handle`, 202, метрика не
    инкрементируется (строки 54–62);
  - `POST /api/etcd/password` — `PasswordHandler.HandleAsync`, коды
    200/400/401/403/409, метрика `password` (строки 64–94).
- `src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs` (111 строк):
  режим `Enabled=false` (WAF, `AllowInsecureHttp`) — pass-through; не-`/api` —
  pass-through; `/api/*` без серта → 401; цепочка к `Trust.CurrentCa` не
  прошла → 401; `Trust.BootstrapActive` — только `POST /api/etcd/password` с
  CN `seed`, иначе 403; после бутстрапа — pass-through для любого валидного
  серта (секционной CN-авторизации ещё нет). `ClientCertificateSubject`
  (строки 94–110) извлекает CN из subject; `ApiTrustSlot` (62 строки) хранит
  `CurrentCa`/`BootstrapActive` и переключается `SwapToContourCa`.
- `TlsEndpoints.ConfigureMtls` (96 строк): WAF-режим регистрирует
  `EtcdNodeApiAuthOptions(Enabled:false, Trust: new ApiTrustSlot(null,false))`
  (строки 14–21); боевой режим — серверный серт из etcd/env, `client_ca_pem`
  (env-фоллбек), `ApiTrustSlot(bootstrapCa ?? clientCa, bootstrapActive:
  bootstrapCa is not null)` и `EtcdNodeApiAuthOptions(Enabled:true, Trust)`
  (строки 49–71); `ApiTlsSetup.ClientCa` — CA контура для `onTrustSwitch`
  (строки 82–87).
- `Api/Operations/PasswordHandler.cs` (110 строк): тело → 400; серт → 401;
  CN по фазе (`seed` в бутстрапе, иначе `etcdnode`) → 403; атомарный
  `EtcdCredentialStore.Set`; тот же пароль — 200 идемпотентно, другой — 409
  без изменения; сигнал `offerPassword` только после успешного `Set`.
- `Api/Operations/PutEtcdConfigHandler.cs` (112 строк): валидация N 0..7 →
  400; member list локально → external + N ≥ 3 иначе 409; RMW `/etcd/config`
  по `mod_revision`/`version==0`; txn на клиентский URL лидера etcd
  (`EtcdLeaderEndpoint.ResolveAsync`), чтения — локально; отказ/гонка — 503.
- `Api/Operations/RestartHandler.cs` (43 строки): 202 → `Task.Run`: пауза
  1 с → `IContainerShutdown.StopContainerFromInsideAsync` (SIGTERM PID1
  supervisord); расчёт на docker-политику перезапуска.
- `ContainerShutdown.cs` (50 строк): `IContainerShutdown` и
  `SupervisordShutdown` (`kill -TERM 1`); единственные потребители —
  `RestartHandler` и тесты.
- `Program.cs` (418 строк): `AddSingleton<IEtcdNodeDriver>` (строки 213–230),
  `IContainerSelfStop` → `IEtcdNodeDriver` (строка 263),
  `IContainerShutdown`/`SupervisordShutdown` (строка 265), `RestartHandler`
  (строки 266–268), `PasswordHandler` (176–180), `EtcdApiMetrics` (206),
  `PutEtcdConfigHandler` (207–208); `app.UseMiddleware<EtcdNodeApiAuthMiddleware>()`
  (365), `app.MapWorkerApi()` (368), `await app.StartAsync()` (376), затем
  фоновый `EtcdAuthProcess.RunAsync` (378–414).
- `Core/Docker/Drivers/EtcdNodeDriver.cs` (426 строк): `IContainerSelfStop`
  (`StopSelfAsync(nodeName, ct)` — docker stop, 304/404 — успех; комментарий
  строк 28–30); `PlainEtcdNodeDriver.StopSelfAsync` (175–186) перебирает
  движки и останавливает контейнер по имени; `SwarmEtcdNodeDriver.StopSelfAsync`
  (362–371) ищет контейнер по точному имени `nodeName` и иначе возвращает
  Failed («seed self-stop requires Plain docker transport»). Managed-узел в
  Swarm — контейнер задачи сервиса `etcd-node-<k>` с hostname
  `etcd-node-<k>` (имя контейнера задачи иное: `<сервис>.<слот>.<id>`).
- `EtcdNodeNeighborClient` (Core/Api, 125 строк) — готовый mTLS-клиент
  соседей `/api/etcd/*` (используется доставкой пароля); в этапе 4 не
  меняется.
- Тесты (база): `EtcdNode.UnitTests` 425; `EtcdNode.IntegrationTests` 62.
  Ключевые для этапа 4: `UnitTests/App/PasswordHandlerTests.cs` (12),
  `UnitTests/App/RestartHandlerTests.cs` (2),
  `UnitTests/App/SupervisordShutdownTests.cs` (2),
  `UnitTests/Docker/SwarmSelfStopTests.cs` (2);
  `IntegrationTests/Api/EtcdApiTests.cs` (8),
  `Api/MtlsApiTests.cs` (4), `Api/PasswordEndpointTests.cs` (6),
  `Api/EtcdNodeApiFactory.cs`, `Api/TestPki.cs`,
  `ApiMtlsEveryNodeTests.cs` (3), `SettingsFromEtcdTests.cs` (4),
  `SingleLeaderTests.cs` (2), `Services/ApiTlsLiveTests.cs` (6),
  `EtcdNodeEnvironment.cs` (фикстура с сертом CN `panel` и харнесс-сертом CN
  `etcdnode`), `EtcdNodeLiveLeaderEnvironment.cs` (live-контур с docker.sock
  и контейнерами-именами узлов).
- Канон этапа 4 (итоговое состояние уже описано этапами 1–2):
  `arch/etcdnode/07-api.md` §1–§2, `09-api-sections.md` §1–§7,
  `processes/h-node-stop.md`, `processes/enums.md` §8,
  `06-node-supervision.md` §5, `10-etcd-auth.md` §5, `01-agent.md` §2–§4,
  `08-operability.md` §4–§5, `arch/adminpanel/**`,
  `arch/startup-panel/**` (потребители шлюза: панель — только
  `/api/admin-panel/*`, стартовая панель — только бутстрап-вызов
  `POST /api/etcd/password` к seed по временному CA; их код этап 4 не
  меняет).

### 2.2. Что переделывается, переносится, удаляется

| Объект на базе `830d05d` | Действие этапа 4 | Задача |
|---|---|---|
| `GET /api/config` (`ApiModule.cs:44-52`) | переносится на `GET /api/etcd/config`; тело/код `EtcdNodeEffectiveConfig.From` и метка `get-config` не меняются; старый маршрут удаляется (404) | 3 |
| `PUT /api/etcd/config` (`ApiModule.cs:20-42`, `PutEtcdConfigHandler.cs`) | остаётся без изменения логики; попадает под CN-секцию `etcdnode` (middleware) | 4 |
| `POST /api/etcd/password` (`ApiModule.cs:64-94`, `PasswordHandler.cs`) | остаётся без изменения логики; подпадает под секцию `etcdnode` (не-бутстрап) и бутстрап-исключение `seed` | 4 (проверка) |
| `POST /api/restart` (`ApiModule.cs:54-62`) | удаляется; вместо него `POST /api/etcd/stop` (202, `NodeStopProcess.RequestStop()`, метрика не инкрементируется) | 3 |
| `RestartHandler.cs` (весь файл) | удаляется | 3 |
| `ContainerShutdown.cs` (`IContainerShutdown`, `SupervisordShutdown`) | удаляется как мёртвый код после удаления restart | 3 |
| `EtcdNodeApiAuthMiddleware.cs:37-91` | после проверки серта/бутстрапа добавляется секционная CN-авторизация (`09` §1–§2, §6–§7); WAF pass-through и бутстрап-исключение сохраняются | 4 |
| `SwarmEtcdNodeDriver.StopSelfAsync` (`EtcdNodeDriver.cs:362-371`) | разрешение своего контейнера задачи по hostname `nodeName`, если точного имени контейнера нет | 1 |
| `Program.cs:263-268` | `IContainerShutdown`/`RestartHandler` удаляются; `NodeStopProcess` регистрируется синглтоном и запускается фоновой задачей после `StartAsync` | 3 |
| `Shared.Core/Hosting/LoopWatchdog.cs:39` (комментарий) | ссылка на удалённый `POST /api/restart` заменяется на фактический путь graceful StopApplication / `POST /api/etcd/stop` | 3 |
| `PasswordHandlerTests.cs:103-115,560-566` | DI-заглушка restart заменяется на `NodeStopProcess` + fake `IContainerSelfStop` (для вывода параметров `MapWorkerApi`); сценарии 12 тестов не меняются | 3 |
| `EtcdNodeApiFactory.cs:28-45` | строки 30–31: `NoopContainerShutdown` заменяется на `NoopSelfStop` (`IContainerSelfStop`), строка 32 `RemoveAll<IEtcdGateway>` сохраняется; комментарии 28–29 и 41–45 переписываются без старых имён/пути | 3 |
| `EtcdApiTests.cs` | `GET /api/config` → `/api/etcd/config`; `Restart_202` → `Stop_202_AndRepeat_202`, `Stop_EtcdDown_Still202`, `LegacyRoutes_Removed_404` | 3 |
| `ApiMtlsEveryNodeTests.cs:17-23` | `/api/config` → `/api/etcd/config`, клиентский серт CN `panel` → CN `etcdnode` | 3 |
| `SettingsFromEtcdTests.cs:244-263,433,466,486,491,509` | `/api/config` → `/api/etcd/config`, клиент CN `panel` → CN `etcdnode` | 3 |
| `Services/ApiTlsLiveTests.cs:164-214` | задача 3: URL `/api/config` → `/api/etcd/config` в обоих тестах (ожидания 200/401 без изменений); задача 4: `ClientCertFromEtcd_CallsMtlsApi` → `ClientCertFromEtcd_UnknownCn_403` (серт из etcd проходит цепочку, но неизвестный CN → 403) | 3, 4 |
| `SingleLeaderTests.cs:127-172` | `RestartApi_...` заменяется на `StopApi_ExternalNode_Returns202_StopsContainer_NoAutoRestart` (CN `etcdnode`, `/api/etcd/stop`, docker stop без авто-подъёма, finally — `docker start` и возврат готовности) | 3 |
| `RestartHandlerTests.cs`, `SupervisordShutdownTests.cs` | удаляются | 3 |

### 2.3. Расхождения канона, закрываемые задачей 0

Канон этапа 4 в основном уже приведён к итоговому состоянию этапами 1–2
(модель секций, раскладка операций, `h-node-stop`, `enums` §8, `06` §5).
При сверке на HEAD `830d05d` найдены три неточности/недосказанности канона,
которые исправляются ДО кода (spec-first, задача 0):

1. `arch/etcdnode/07-api.md` §2: в таблице эндпоинтов у `POST /api/etcd/stop`
   указаны коды `202, 503`, а общая фраза про 503 не оговаривает операции без
   etcd. По `h-node-stop.md` §1/§4 операция не обращается к etcd (только
   docker-stop своего контейнера, состояние в памяти) и всегда отдаёт 202
   после авторизации; `10-etcd-auth.md` §5 так же исключает 503 у `password`.
   Исправление: у строки `POST /api/etcd/stop` код `202`; в общей фразе
   «503 — etcd недоступен или агент не аутентифицирован в etcd» явно
   сослаться на исключения `stop`/`password` (`h-node-stop.md` §1, §4;
   `10-etcd-auth.md` §5), не дублируя их контракт. Также в абзаце об удалённых
   маршрутах `POST /api/restart`/`GET /api/config` уточнить: 404 — с валидным
   клиентским сертом, без серта — общий 401 (`09-api-sections.md` §1, §6).
2. `arch/etcdnode/09-api-sections.md` §2 и §7: §2 оставляет общее правило
   «чужой CN, чужой раздел и неизвестный CN — 403» и уточняет только
   неизвестный раздел: `/api/<неизвестный>/*` — 404 независимо от CN;
   правило «s3worker — 404 любому CN» в §2 НЕ добавляется (секция
   `s3worker` — разрешённая секция с CN-авторизацией, §2 строки 28–30).
   §7 «`/api/s3worker/*` зарезервирован без операций: 404 для любого CN до
   появления операций секции» противоречит §2 и спеке §4.1–§4.3 и
   переформулируется: «`/api/s3worker/*` зарезервирован без операций:
   CN `s3worker` проходит авторизацию и получает 404 до появления
   операций; чужой CN — 403».
3. `arch/etcdnode/processes/h-node-stop.md` §1: не указано, какой тик
   исполняет процесс H и с какого момента он работает. Исправление: процесс
   H исполняется фоновой задачей агента с момента подъёма API, независимо от
   лидерства агента и аутентификации в etcd; тик процесса — через
   `ScanIntervalSec` после запроса (202 успевает отдаться до останова) и
   после `STOP_FAILED` (`00-etcd-contract.md` §5); запрос API будит процесс,
   переводит `RUNNING` → `STOP_REQUESTED` и отдаёт 202; docker-stop выполняет
   тик процесса; операция к etcd не обращается и 503 не отдаёт.

Остальные файлы канона этапа 4 (`07` §1/§2 в остальном, `09` §1/§3–§7,
`h-node-stop` §2–§5, `enums` §8, `06` §5, `10` §5, `01` §2–§4, `08` §4–§5,
`arch/adminpanel/**`, `arch/startup-panel/**`) уже соответствуют цели этапа
4 и в этапе 4 НЕ правятся. В `docs/**` этап 4 меняет только этот план
(`stage-4/plan.md`; отчёт ревью `stage-4/review.md` пишет ревьюер); спека,
черновик и планы этапов 1–3 не правятся.

### 2.4. Расхождения вне этапа 4 (не дефекты этапа 4)

- `GET /api/discovery/nodes` (этап 5): маршрута ещё нет; middleware этапа 4
  пропускает без серта только метод `GET` точного пути (допустим завершающий
  `/`; до маршрута — 404); не-GET без серта → 401.
- `/api/s3worker/*` (задел `feat-s3worker`): маршрутов нет; middleware этапа
  4 авторизует секцию по CN `s3worker` (CN `s3worker` проходит и получает
  404 до появления операций; чужой CN — 403).
- `/api/admin-panel/*` (этап 6): маршрутов ещё нет; middleware пропускает
  CN `adminpanel` в эту секцию (404 до этапа 6), но запрещает ему
  `/api/etcd/*` (403).
- AdminPanel на базе `830d05d` всё ещё вызывает старые маршруты
  (`/api/restart`, `/api/config`, `PUT /api/etcd/config` со своим CN
  `adminpanel` — `src/DataCluster.AdminPanel.Api/Operations/WorkerCommands.cs`,
  `EtcdConfigCommands.cs`); его перевод на `/api/admin-panel/*` — этапы 6,
  10–11 спеки. Тесты AdminPanel используют `FakeEtcdNodeAgent` и не ходят в
  реальный EtcdNode, поэтому юнит-серия AdminPanel (96) и интеграционные
  тесты AdminPanel остаются зелёными; реальная связка AdminPanel ↔ EtcdNode
  проверяется на этапе 13. Этап 4 не правит панель.
- Docker-политика перезапуска контейнеров EtcdNode (этап 7): сейчас
  `PlainEtcdNodeDriver.EnsureNodeAsync` ставит `RestartPolicy:"unless-stopped"`
  (строка 129); этап 4 это не меняет. Явный docker-stop (операция stop)
  политикой `unless-stopped` не поднимается; managed-узел после stop
  поднимает repair лидера (существующий `NodeSupervisor.RepairAsync`:
  `InspectNodeAsync` → не running → `EnsureNodeAsync` стартует существующий
  контейнер). Удаление политики — этап 7.
- Бутстрап-исключение `09` §4, доставка пароля `g` §3, `EtcdLeaderGate`,
  `EtcdLeaderEndpoint`, Status без auth — этап 3, в этапе 4 не меняются.

## 3. Контрактные решения плана

### 3.1. Матрица авторизации `EtcdNodeApiAuthMiddleware`

Канон — `09-api-sections.md` §1–§2, §4, §6–§7; `07-api.md` §1. Порядок
проверок в `InvokeAsync` (после `Enabled=false` — pass-through для WAF):

| Шаг | Условие | Результат |
|---|---|---|
| 1 | путь не `/api` и не `/api/...` (например `/healthz`, `/metrics`) | pass-through (открытая грань) |
| 2 | метод `GET` и точный путь `/api/discovery/nodes` (допустим завершающий `/`) | pass-through без проверки серта (открытая зона; до этапа 5 маршрута нет → 404) |
| 3 | нет `Connection.ClientCertificate` | 401 без тела |
| 4 | цепочка к `Trust.CurrentCa` не прошла (`TlsChain.ValidateChain`) | 401 |
| 5 | `Trust.BootstrapActive`: не (POST и путь `/api/etcd/password` и CN `seed`) | 403 (правило `09` §4 без изменений) |
| 6 | секция пути: первый сегмент после `/api/`: `etcd`, `admin-panel`, `s3worker`; иначе/нет сегмента | неизвестный раздел → 404 (независимо от CN) |
| 7 | секция `s3worker` | CN ≠ `s3worker` → 403; CN `s3worker` → pass-through к маршрутизации (маршрутов нет → 404; §7) |
| 8 | секция `etcd` и CN ≠ `etcdnode`, либо секция `admin-panel` и CN ≠ `adminpanel` | 403 |
| 9 | иначе | pass-through к обработчику |

Детали:

- Сравнение пути и сегментов — `StringComparison.OrdinalIgnoreCase` (как
  существующая проверка префикса `/api` в middleware и маршрутизация ASP.NET
  Core); CN — из subject серта (`ClientCertificateSubject.CommonName`),
  сравнение с именем секции — `StringComparison.OrdinalIgnoreCase` (как в
  `PasswordHandler` этапа 3); никаких префиксов/wildcard: `etcdnode-extra`,
  `panel`, пустой CN → 403 на известных секциях. Сегмент секции — ровно
  второй сегмент пути: `/api/etcd`, `/api/etcd/...` → `etcd`;
  `/api/admin-panel/...` → `admin-panel`; `/api/admin-panelx/...` →
  неизвестный раздел → 404.
- Закрытые `/api/*` без серта/с чужим CA — 401 до проверки секции (в т.ч.
  удалённые `/api/restart`, `/api/config` и неизвестные разделы).
- Удалённые маршруты и неизвестные разделы с валидным сертом любого CN —
  404 (в т.ч. `/api/restart`, `/api/config`, `/api`, `/api/unknown/x`).
- `/api/etcd/password`: в не-бутстрапе CN `etcdnode` → pass-through →
  `PasswordHandler` (200/400/409; его собственная проверка CN остаётся
  защитой в глубину); CN `adminpanel`/`seed`/`panel` → 403 уже в middleware.
  В бутстрапе — шаг 5 (только `seed` + `POST /api/etcd/password`).
- `/api/etcd/config` (GET/PUT), `/api/etcd/stop`, `/api/etcd/password` — все
  под CN `etcdnode`; `PUT /api/etcd/config` логику не меняет.
- `/api/admin-panel/*` в этапе 4: CN `adminpanel` проходит шаг 9 и получает
  404 (маршрутов этапа 6 ещё нет); CN `etcdnode`/`s3worker`/иной → 403.
- `/api/s3worker/*`: CN `s3worker` проходит шаг 7 → маршрутов нет → 404
  (§7); CN `etcdnode`/`adminpanel`/`panel`/`etcdnode-extra`/иной → 403.
- Открытые `/healthz`, `/metrics` не меняются; `GET /api/discovery/nodes`
  (включая завершающий `/`) без серта проходит шаг 2 (404 до этапа 5, не
  401/403); `POST /api/discovery/nodes` без серта не проходит шаг 2 →
  шаг 3 → 401.
- WAF-режим (`AllowInsecureHttp` → `EtcdNodeApiAuthOptions.Enabled=false`)
  остаётся полным pass-through: WAF-тесты (`EtcdApiTests`) не проверяют
  авторизацию; матрица CN проверяется на реальном Kestrel (юнит-тесты) и на
  живых узлах (интеграционные `ApiSectionsTests`).

### 3.2. Операция `POST /api/etcd/stop` и процесс H

Канон — `07-api.md` §2, `h-node-stop.md`, `enums.md` §8, `06-node-supervision.md`
§5.

1. **Состояния** (C# `NodeStopState`, память процесса): `Running`,
   `StopRequested`, `Stopping`, `Stopped`, `StopFailed` ↔ `enums` §8
   `RUNNING`, `STOP_REQUESTED`, `STOPPING`, `STOPPED`, `STOP_FAILED`.
2. **Переходы** (`NodeStopProcess`):
   - `RequestStop()`: `Running` → `StopRequested`; в остальных состояниях
     состояние не меняется; будит фоновую задачу (идемпотентно, повтор не
     создаёт второй останов);
   - `TickAsync(ct)`: `Running`/`Stopped` — ничего, возврат состояния;
     `Stopping` — возврат `Stopping` без повторного вызова docker;
     `StopRequested`/`StopFailed` → `Stopping` → `await selfStop.StopSelfAsync(nodeName, ct)`
     → успех `Stopped`, ошибка `StopFailed` (лог без секретов);
   - `RunAsync(ct)`: ждёт запрос (`SemaphoreSlim`), затем через тик
     `ScanIntervalSec` (из текущего снапшота настроек,
     `optionsProvider.Current.Loops.ScanIntervalSec`, минимум 1 с — как
     `EtcdAuthProcess`) выполняет `TickAsync` (202 успевает уйти до
     docker-stop); при `StopFailed` повторяет через такой же тик; при
     `Stopped` завершает цикл; отмена хоста — штатный выход
     (`OperationCanceledException`).
   - Состояние — только в памяти; etcd/лидерство/auth не используются.
3. **Исполнитель docker-stop** — существующий `IContainerSelfStop`
   (`Core/Docker/Drivers/EtcdNodeDriver.cs`), он же примитив seed self-stop
   (`d-seed-lifecycle` §3, `h` §5); `PlainEtcdNodeDriver.StopSelfAsync(nodeName)`
   останавливает контейнер по имени узла (для managed имя контейнера =
   hostname = `etcd-node-<k>`, для seed/external — имя контейнера узла);
   `SwarmEtcdNodeDriver.StopSelfAsync` (задача 1) при отсутствии точного имени
   контейнера находит свой контейнер задачи по hostname `nodeName` и
   останавливает по Id. `docker stop` идемпотентен: 304/404 — успех
   (`DockerEngine.StopContainerAsync`).
4. **HTTP-обработчик** (`ApiModule`): `POST /api/etcd/stop` — тело не читается;
   `stop.RequestStop()`; `Results.Accepted()` (202) до останова; коды после
   middleware — только 202; 409/503 не отдаются; метрика
   `etcdnode_api_operations_total` не инкрементируется (как прежний
   `/api/restart`: self-stop вне диагностики операций API; перечень меток
   `put-etcd-config`, `get-config`, `password` не меняется).
5. **Запуск процесса** — `Program.cs`: `NodeStopProcess` регистрируется
   синглтоном (зависимости: `IContainerSelfStop`, `options.NodeName`,
   `tickInterval` из `optionsProvider`, логгер) и запускается фоновой задачей
   `RunAsync(app.Lifetime.ApplicationStopping)` сразу после `await
   app.StartAsync()` (до/независимо от фонового `EtcdAuthProcess`); в WAF/
   юнит-хостах `IContainerSelfStop` подменяется заглушкой (см. задачи 3–4).
   После `docker stop` процесс агента обычно завершается до возврата HTTP от
   docker-демона — состояние `Stopped` в памяти умирает вместе с процессом;
   это штатно (состояние только в памяти, `h` §4), а остановленный контейнер
   поднимает владелец (managed — repair лидера, seed/external — владелец).

### 3.3. Удаление старых маршрутов и типов

- `ApiModule`: удалить `MapGet("/api/config", ...)` и `MapPost("/api/restart",
  ...)`; добавить `MapGet("/api/etcd/config", ...)` (то же тело
  `EtcdNodeEffectiveConfig.From(provider.Current)`, метка `get-config`) и
  `MapPost("/api/etcd/stop", ...)` (п. 3.2); `MapPut("/api/etcd/config", ...)`
  и `MapPost("/api/etcd/password", ...)` оставить без изменения поведения.
- Удалить `Api/Operations/RestartHandler.cs` и `ContainerShutdown.cs`
  (`IContainerShutdown`, `SupervisordShutdown`); из `Program.cs` убрать
  регистрации `IContainerShutdown` и `RestartHandler`; из тестов —
  `RestartHandlerTests.cs`, `SupervisordShutdownTests.cs`, заглушки
  `NoopContainerShutdown` в `EtcdNodeApiFactory.cs` и `PasswordHandlerTests.cs`.
- Комментарий `Core/Docker/Drivers/EtcdNodeDriver.cs:28-30` обновляется в
  задаче 1; комментарий `Shared.Core/Hosting/LoopWatchdog.cs:39` — в задаче 3
  (только текст, код/тесты `Shared.Core` не меняются).

### 3.4. Влияние на существующие тесты и фикстуры

| Файл тестов | Изменение | Счётчик |
|---|---|---|
| `UnitTests/App/RestartHandlerTests.cs` | удаляется вместе с `RestartHandler` | −2 |
| `UnitTests/App/SupervisordShutdownTests.cs` | удаляется вместе с `ContainerShutdown` | −2 |
| `UnitTests/Docker/SwarmSelfStopTests.cs` | +1 тест разрешения контейнера задачи по hostname; существующие 2 без изменения поведения | +1 |
| `UnitTests/Provisioning/NodeStopProcessTests.cs` (новый) | 10 тестов автомата H (7 `RequestStop`/`TickAsync` + 3 `RunAsync`) | +10 |
| `UnitTests/App/PasswordHandlerTests.cs` | только DI-заглушки в `StartHost`; 12 сценариев без изменения ожиданий | 0 |
| `UnitTests/App/ApiSectionsMiddlewareTests.cs` (новый) | 30 тест-кейсов матрицы секций/CN/бутстрапа/открытой зоны (реальный Kestrel) | +30 |
| `IntegrationTests/Api/EtcdNodeApiFactory.cs` | строки 30–31: `NoopContainerShutdown` → `NoopSelfStop` (`IContainerSelfStop`); строка 32 сохранена; комментарии 28–29 и 41–45 | 0 |
| `IntegrationTests/Api/EtcdApiTests.cs` | `Restart_202` (−1) → `Stop_202_AndRepeat_202` (+1), `Stop_EtcdDown_Still202` (+1), `LegacyRoutes_Removed_404` Theory×2 (+2); `GetConfig` URL → `/api/etcd/config` | +3 (8→11) |
| `IntegrationTests/Api/ApiSectionsTests.cs` (новый) | 6 тестов секций/CN/удалённых маршрутов на живом узле | +6 |
| `IntegrationTests/Api/PasswordEndpointTests.cs` | не меняется (6; эталон поведения password/CN/бутстрапа) | 0 |
| `IntegrationTests/Api/MtlsApiTests.cs` | не меняется (4; тестирует `Shared.Tls.ClientCertAuthMiddleware` и TLS-грань, не секции EtcdNode) | 0 |
| `IntegrationTests/ApiMtlsEveryNodeTests.cs` | URL → `/api/etcd/config`, клиент → CN `etcdnode`; 3 кейса | 0 |
| `IntegrationTests/SettingsFromEtcdTests.cs` | URL → `/api/etcd/config`, клиент → CN `etcdnode`; 4 теста | 0 |
| `IntegrationTests/Services/ApiTlsLiveTests.cs` | задача 3: URL `/api/config` → `/api/etcd/config` в обоих тестах; задача 4: `ClientCertFromEtcd_CallsMtlsApi` → `ClientCertFromEtcd_UnknownCn_403` (403 вместо 200); 6 тестов | 0 |
| `IntegrationTests/SingleLeaderTests.cs` | `RestartApi_...` заменяется на `StopApi_...`; 2 теста | 0 |
| Остальные интеграционные тесты (`MembershipProcessTests`, `Snapshot*`, `ManagedServicesLiveTests`, `KeyUnificationTests`, `SharedContourIsolationTests`, `MemberApiBehaviorTests`) | не меняются | 0 |

Панели (`AdminPanel.*`, `StartupPanel.*`) и `Shared.*` юнит-серии не меняются.

### 3.5. Счётчики тестов по шагам

| Точка | EtcdNode.UnitTests | EtcdNode.IntegrationTests | Прочие юнит-серии |
|---|---|---|---|
| База `830d05d` | 425 | 62 | 126 / 70 / 82 / 28 / 96 / 110 |
| После задачи 1 | 426 | 62 | без изменений |
| После задачи 2 | 436 | 62 | без изменений |
| После задачи 3 | 432 | 65 | без изменений |
| После задачи 4 (итог) | 462 | 71 | без изменений |

## 4. Карта «спека → задачи»

| Пункт спеки | Требование | Задачи этапа 4 | Вне этапа 4 |
|---|---|---|---|
| §2.6 | Модель секций: клиент ходит только в свою секцию, чужая — 403 | 4 (middleware), 3 (маршруты секции `/api/etcd/*`) | этапы 6 (операции `admin-panel`), 5 (discovery) |
| §3.5 | Операция остановки называется `stop`, а не рестарт; подъём — надзор/владелец | 0 (канон), 1 (docker-stop свой контейнер Plain/Swarm), 2 (процесс H), 3 (маршрут `/api/etcd/stop`, удаление restart) | этап 7 (снятие docker-политики перезапуска у контейнеров EtcdNode) |
| §4.1 | Модель секций: `/api/admin-panel/*`, `/api/etcd/*`, `/api/s3worker/*`; открыто `/api/discovery/nodes`, `/healthz`, `/metrics` | 4 (секции/CN, открытая зона), 3 (раскладка `/api/etcd/*`) | этап 5 (обработчик discovery), этап 6 (операции `admin-panel`), `feat-s3worker` (операции s3worker) |
| §4.2 | Авторизация по CN клиентского серта: CN → секция; чужая секция 403; без серта 401; панель только `/api/admin-panel/*` | 4 (middleware + юнит/интеграционные тесты); 3 (существующие тесты переведены на CN `etcdnode` для `/api/etcd/*`) | этап 7 (клиентский серт панели через env), этапы 10–11 (клиент панели ходит в свою секцию) |
| §4.3 | Раскладка операций: открытая зона; `/api/etcd/config` GET/PUT, `/api/etcd/stop`, `/api/etcd/password`; `/api/admin-panel/*`; `/api/s3worker/*` — задел; `/api/restart` отменяется | 0 (канон-уточнения), 2 (stop), 3 (GET `/api/etcd/config`, PUT без изменений, `/api/etcd/stop`, удаление `/api/restart` и `/api/config`), 4 (CN-секции; секция `s3worker`: CN `s3worker` → 404, чужой CN → 403) | этап 5 (`GET /api/discovery/nodes`), этап 6 (все операции `/api/admin-panel/*`), `feat-s3worker` (операции s3worker) |
| §4.4 | Discovery `/api/discovery/nodes` без аутентификации; формат, обновление списков, хранение последнего | 4 (метод `GET` и точный путь открыты в middleware; до маршрута — 404; не-GET без серта → 401) | этап 5 (сам эндпоинт и агрегация), этапы 10–11 (клиент панели: входные точки, discovery раз в 5 с), этап 12 (харнесс), этап 13 (приёмка) |
| §4.5 | `POST /api/admin-panel/keys`, фильтрация префиксов, redaction, кластерные метаданные | — (секция `adminpanel` разрешена middleware задачей 4; маршрутов нет → 404) | этап 6 (операции `keys` и `cluster/*`, redaction), этап 11 (панель читает через API), этап 13 (приёмка) |
| §6.2 «Секции и авторизация» | CN=`adminpanel` → `/api/admin-panel/*` разрешена, чужая секция 403; без серта 401; discovery/healthz/metrics открыты | 4 (`ApiSectionsMiddlewareTests`, `ApiSectionsTests`; `PasswordEndpointTests` — регрессия), 3 (CN `etcdnode` для `/api/etcd/*`) | этап 6 (операции admin-panel), этап 5 (discovery-ответ), этап 13 (полная приёмка) |
| §6.2 «Аутентификация etcd», «Бутстрап пароля» | etcd без кредов отклоняет; seed принимает пароль по временному CA, выдаёт managed; после бутстрапа CA контура | 4 (регрессия `PasswordEndpointTests`, `PasswordHandlerTests`, бутстрап-исключение middleware сохранено) | этап 3 выполнен; этап 13 (полная приёмка), этапы 8–9 (стартовая панель) |
| §6.2 «Discovery», «Чтение ключей панелью», «Панель», «Политика перезапуска» | discovery/формат; фильтрация префиксов; панель не ходит в etcd; у контейнеров EtcdNode нет `restart` | — | этапы 5, 6, 7, 10–13 |
| §6.1 | Харнесс исполняет функцию seed целиком | — (этап 4 использует фикстуры этапа 3: харнесс с auth; новых бюджетов/фикстур не вводит) | этап 12 (полная роль seed), этап 13 (приёмка) |
| §6.3 | Юнит-серии EtcdNode/панелей; `E2ePrepare` три образа → интеграция на свежем Release; приёмка стартовой панели | 5 (гейты этапа 4: Release, все юнит-серии, `E2ePrepare`, интеграция EtcdNode `--no-build`) | этап 13 (приёмочный прогон стартовой панели; панели этап 4 не меняет) |
| §7 «Этап 4» | Ядро шлюза: секции и CN-авторизация; переезд операций; `/api/etcd/config`, `/api/etcd/stop` вместо `/api/restart` | 0, 1, 2, 3, 4, 5 (весь объём) | — |
| §7 «Этапы 5–13» | Discovery (5), операции панели (6), политика контейнеров/серт (7), StartupPanel (8–9), AdminPanel (10–11), харнесс (12), интеграция/приёмка (13) | — | этапы 5–13 (вне этапа 4) |
| §1.3 «Вне объёма» | s3worker/pg секции и операции, редактирование `/settings/**`, утилизация контейнеров, сужение префиксов, восстановление из бэкапа | — | будущие задачи/roadmap `t04`–`t06`, `feat-s3worker`, `feat-pg` |

## 5. Задачи

Порядок и параллельность:

- **Задача 0** — первой, последовательно (канон до кода).
- **Задача 1** и **Задача 2** — могут исполняться параллельно (файлы не
  пересекаются); одновременно не более двух задач. Сборка/тесты параллельных
  задач — по очереди (TASKS §5.1: тяжёлые прогоны по очереди).
- **Задача 3** — после задач 1 и 2 (использует `NodeStopProcess`, удаляет
  restart-типы, правит общие `ApiModule`/`Program` и тесты).
- **Задача 4** — после задачи 3 (маршруты и тесты уже переведены; middleware
  включает секционную авторизацию).
- **Задача 5** — после задачи 4 (сквозная сверка и гейты).

Строки файлов указаны по базовому коммиту `830d05d`; для файлов,
изменяемых предыдущими задачами, в шагах указаны текстовые якоря.

### Задача 0 — уточнения канона (spec-first), первой

**Цель:** привести три неточности/недосказанности канона к однозначному
контракту этапа 4 до кода; остальной канон этапа 4 уже соответствует и не
меняется.

**Файлы:**
- `arch/etcdnode/07-api.md`;
- `arch/etcdnode/09-api-sections.md`;
- `arch/etcdnode/processes/h-node-stop.md`.

**Точный состав изменений:**

1. `arch/etcdnode/07-api.md`:
   - §2, строка 42: в строке таблицы `POST /api/etcd/stop` коды `202, 503`
     заменить на `202`:
     `| \`POST /api/etcd/stop\` | пусто; 202 до останова | 202 |`.
   - §2, строки 31–33: общую фразу
     «503 — etcd недоступен или агент не аутентифицирован в etcd.»
     заменить на: «503 — etcd недоступен или агент не аутентифицирован в
     etcd (для операций, обращающихся к etcd; `POST /api/etcd/stop` и
     `POST /api/etcd/password` к etcd не обращаются и 503 не отдают —
     [processes/h-node-stop.md](processes/h-node-stop.md) §1, §4,
     [10-etcd-auth.md](10-etcd-auth.md) §5).»
   - §2, строки 52–53: «Прежние маршруты операции рестарта и публичного
     чтения конфига удалены без замены: обращения к ним получают 404.» →
     «... удалены без замены: с валидным клиентским сертом обращения к ним
     получают 404 (без серта — 401, [09-api-sections.md](09-api-sections.md)
     §1, §6).»
2. `arch/etcdnode/09-api-sections.md`:
   - §2, строки 31–33: общее правило «чужой CN, чужой раздел и неизвестный
     CN — 403; запрос в закрытый `/api/*` без валидного серта — 401;
     неизвестный раздел `/api/<неизвестный>/*` — 404;» оставить в силе
     (чужой CN — 403), уточнив только неизвестный раздел: «чужой CN, чужой
     раздел и неизвестный CN — 403; запрос в закрытый `/api/*` без валидного
     серта — 401; неизвестный раздел `/api/<неизвестный>/*` — 404
     независимо от CN;». Правило «s3worker — 404 любому CN» в §2 НЕ
     добавляется: секция `s3worker` — разрешённая секция с CN-авторизацией
     (CN `s3worker` → только `/api/s3worker/*`, §2 строки 28–30).
   - §7, строки 104–105: «`/api/s3worker/*` зарезервирован без операций:
     404 для любого CN до появления операций секции.» заменить на:
     «`/api/s3worker/*` зарезервирован без операций: CN `s3worker` проходит
     авторизацию и получает 404 до появления операций; чужой CN —
     403.»
3. `arch/etcdnode/processes/h-node-stop.md`:
   - §1, после строк 14–20, добавить пункт:
     «- Процесс H исполняется фоновой задачей агента с момента подъёма API,
     независимо от лидерства агента и аутентификации в etcd; тик процесса —
     через `ScanIntervalSec` после запроса (202 успевает отдаться до останова)
     и после `STOP_FAILED` (значение —
     [../00-etcd-contract.md](../00-etcd-contract.md) §5). Запрос API будит
     процесс, переводит `RUNNING` → `STOP_REQUESTED` и отдаёт 202; docker-stop
     выполняет тик процесса. Операция не обращается к etcd и 503 не отдаёт.»
   - Таблицу §2 и §3–§5 не менять (они уже соответствуют реализации задачи 2).

**TDD-фазы (проверки канона):**
- Красная (до правок): `grep -n '202, 503' arch/etcdnode/07-api.md` находит
  строку stop; `grep -n 'независимо от CN' arch/etcdnode/09-api-sections.md`
  пуст; `grep -n '404 для любого CN' arch/etcdnode/09-api-sections.md`
  находит §7 (строка 104); `grep -n 'фоновой задачей агента'
  arch/etcdnode/processes/h-node-stop.md` пуст.
- Зелёная (после правок): первая команда пуста;
  `grep -n 'независимо от CN' arch/etcdnode/09-api-sections.md` находит §2;
  `grep -n '404 для любого CN\|404 любому CN' arch/etcdnode/09-api-sections.md` пуст;
  `grep -n 's3worker.*проходит' arch/etcdnode/09-api-sections.md` находит §7;
  `grep -n 'фоновой задачей агента' arch/etcdnode/processes/h-node-stop.md` находит §1;
  `git diff --stat` — ровно 3 файла `arch/etcdnode/**`.

**Негативные/граничные:** не менять другие файлы `arch/**`; не дублировать в
`07` правила 401/403/404 из `09` (ссылки, а не пересказ); ссылки — только
родитель/сосед/непосредственный дочерний (в `h` — `../00-etcd-contract.md`,
`../07-api.md`, `../01-agent.md`, `../04-placement.md`; в `07` — `09`,
`10`, `processes/h-node-stop.md`; в `09` — `§7` того же документа).

**Проверка:** команды выше; `git diff --check` — без ошибок; `git status
--short` — только три файла канона (плюс план).

**Критерий готовности/провала:** готово — три правки внесены, grep-проверки
зелёные, канон однозначен; провал — любая правка вне трёх файлов или
расхождение с реализацией задач 1–4.

### Задача 1 — Swarm self-stop: разрешение своего контейнера задачи по hostname (параллельно с задачей 2)

**Цель:** `IContainerSelfStop.StopSelfAsync(nodeName)` останавливает свой
контейнер во всех режимах docker-транспорта: в Plain — по имени контейнера
(= имени узла); в Swarm — контейнер задачи сервиса `etcd-node-<k>` имеет имя
`<сервис>.<слот>.<id>` и hostname `etcd-node-<k>`, поэтому при отсутствии
точного имени контейнер находится по hostname и останавливается по Id
(`h-node-stop.md` §1: docker-stop своего контейнера через docker-транспорт;
`04-placement.md` §2: managed-узел в Swarm).

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` — только
  `SwarmEtcdNodeDriver.StopSelfAsync` (строки 362–371) и комментарий
  `IContainerSelfStop` (строки 28–30);
- `src/tests/DataCluster.EtcdNode.UnitTests/Docker/SwarmSelfStopTests.cs` —
  +1 тест, расширение локального `FakeEngine` (словарь hostname по Id).

**Не менять (параллельная задача 2 и общие файлы):**
`src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeStopProcess.cs`,
`src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/NodeStopProcessTests.cs`,
`ApiModule.cs`, `Program.cs`, `EtcdNodeApiAuthMiddleware.cs`,
`Api/Operations/**`, `ContainerShutdown.cs`, `RestartHandler.cs`.

**Точный состав изменений:**

1. `EtcdNodeDriver.cs`, комментарий `IContainerSelfStop` (строки 28–30):
   заменить весь комментарий строк 28–30 (старые `POST /api/restart` и
   `IContainerShutdown` не остаются) на: «Явный self-stop контейнера своего
   узла: docker stop; идемпотентен (304/404 — успех). Используется seed
   STOPPING (`d-seed-lifecycle`) и операцией `POST /api/etcd/stop`
   (`h-node-stop`).»
2. `SwarmEtcdNodeDriver.StopSelfAsync(string nodeName, CancellationToken ct)`
   (строки 362–371):
   ```csharp
   public async Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
   {
       var containers = await _engine.ListContainersAsync(nodeName, all: true, ct);
       if (!containers.IsSuccess)
           return Result.Failed(containers.Error!);

       // Точное имя контейнера (seed/external, прежний контракт) — как раньше.
       if (containers.Value.Any(c => c.Names.Contains(nodeName, StringComparer.Ordinal)))
           return await _engine.StopContainerAsync(nodeName, timeoutSec: 10, ct);

       // Swarm-задача managed-узла: имя контейнера <сервис>.<слот>.<id>,
       // hostname = имени узла (ContainerSpec.Hostname = etcd-node-<k>).
       foreach (var candidate in containers.Value)
       {
           var inspect = await _engine.InspectContainerAsync(candidate.Id, ct);
           if (inspect.IsSuccess
               && string.Equals(inspect.Value.Hostname, nodeName, StringComparison.Ordinal))
               return await _engine.StopContainerAsync(candidate.Id, timeoutSec: 10, ct);
       }

       return Result.Failed(new ApplicationException(
           $"container {nodeName} not found on swarm manager (by name or hostname)"));
   }
   ```
   (существующий `ListContainersAsync(nodeName, all: true)` уже возвращает
   кандидатов с подстрокой `nodeName` в имени, включая
   `etcd-node-<k>.<слот>.<id>`; `InspectContainerAsync` возвращает hostname
   из `DockerContainerInspect.Hostname`; при отсутствии кандидатов —
   прежний `Failed`.)
3. `SwarmSelfStopTests.cs`:
   - в локальный `FakeEngine` добавить
     `public Dictionary<string, string> Hostnames { get; } = [];` и
     переопределить `InspectContainerAsync(string id, CancellationToken ct)`
     (вместо `Ns<DockerContainerInspect>()`): если `Hostnames.TryGetValue(id,
     out var hostname)` — вернуть `Result<DockerContainerInspect>.Success(new
     DockerContainerInspect(id, hostname, [], [], []))`, иначе — прежний
     `Ns<DockerContainerInspect>()`;
   - новый тест:
     `StopSelf_SwarmTaskContainer_DifferentName_ResolvedByHostname`: контейнер
     `new DockerContainer("id2", ["etcd-node-1.1.abc"], "running", "img",
     new Dictionary<string, string>())`, `Hostnames["id2"] = "etcd-node-1"`;
     `driver.StopSelfAsync("etcd-node-1", CancellationToken.None)` → `IsSuccess`
     true; `engine.StoppedContainers` == `["id2"]`. Существующие тесты
     `StopSelf_MissingContainer_ReturnsFailed_NotFalseSuccess` и
     `StopSelf_ExistingContainer_StopsIt` остаются без изменения ожиданий
     (точное имя — прежний путь).

**TDD-фазы:**
- Красная: добавить тест (п. 3) до правки драйвера; запустить
  `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --filter "FullyQualifiedName~SwarmSelfStopTests"`;
  ожидается 1 failed / 2 passed: новый тест падает на
  `.IsSuccess.Should().BeTrue()` — `StopSelfAsync` возвращает `Failed`
  «container etcd-node-1 not found on swarm manager — seed self-stop requires
  Plain docker transport», `StoppedContainers` пуст.
- Зелёная: реализовать п. 1–2; тот же фильтр — 3 passed / 0 failed / 0
  skipped; EtcdNode unit total 426 (425 + 1).

**Негативные/граничные:** контейнер с точным именем `nodeName` (seed/external
в Swarm) — останавливается по имени, как раньше; кандидат с hostname другого
узла — не трогается; ошибка inspect кандидата — пропуск кандидата, итог
`Failed`, если своего не нашли; пустой список — `Failed` (не ложный успех);
`ct` доходит до всех вызовов движка.

**Проверка:** фильтр выше — 3 passed; `grep -n "StopSelfAsync" src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
— Plain и Swarm реализации; `git diff --check`.

**Критерий готовности/провала:** готово — оба режима находят свой контейнер,
юнит-тесты 3/0/0; провал — остановка чужого контейнера/кандидата по
неполному hostname или поломка прежних тестов SwarmSelfStop.

### Задача 2 — `NodeStopProcess`: автомат H (параллельно с задачей 1)

**Цель:** реализовать процесс останова H (`h-node-stop.md` §1–§4,
`enums.md` §8): состояния `Running`, `StopRequested`, `Stopping`, `Stopped`,
`StopFailed`; переходы; идемпотентный запрос; повтор `StopFailed` на
следующем тике; docker-stop через `IContainerSelfStop`; без etcd/лидерства/
auth; состояние только в памяти.

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeStopProcess.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/NodeStopProcessTests.cs`
  (новый).

**Не менять (параллельная задача 1 и общие файлы):**
`src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`,
`src/tests/DataCluster.EtcdNode.UnitTests/Docker/SwarmSelfStopTests.cs`,
`ApiModule.cs`, `Program.cs`, `EtcdNodeApiAuthMiddleware.cs`,
`Api/Operations/**`, `ContainerShutdown.cs`, `RestartHandler.cs`.

**Точный состав изменений:**

1. `NodeStopProcess.cs` (namespace
   `DataCluster.EtcdNode.Core.Provisioning.Processes`; `using
   DataCluster.EtcdNode.Core.Docker.Drivers; using DataCluster.Shared.Core;
   using Microsoft.Extensions.Logging;`):
   ```csharp
   public enum NodeStopState { Running, StopRequested, Stopping, Stopped, StopFailed }

   public sealed class NodeStopProcess(
       IContainerSelfStop selfStop,
       string nodeName,
       Func<TimeSpan>? tickInterval = null,
       ILogger<NodeStopProcess>? logger = null)
   {
       private readonly object _sync = new();
       private readonly SemaphoreSlim _requested = new(0, 1);
       private NodeStopState _state = NodeStopState.Running;

       public NodeStopState State { get { lock (_sync) return _state; } }

       public void RequestStop()
       {
           lock (_sync)
           {
               if (_state == NodeStopState.Running)
                   _state = NodeStopState.StopRequested;
           }
           try { _requested.Release(); }
           catch (SemaphoreFullException) { }
       }

       public async Task<NodeStopState> TickAsync(CancellationToken ct)
       {
           lock (_sync)
           {
               if (_state is NodeStopState.Running or NodeStopState.Stopped or NodeStopState.Stopping)
                   return _state;
               _state = NodeStopState.Stopping;
           }

           var result = await selfStop.StopSelfAsync(nodeName, ct);
           lock (_sync)
           {
               if (result.IsSuccess)
               {
                   _state = NodeStopState.Stopped;
                   logger?.LogInformation("node stop: container {Node} stopped", nodeName);
               }
               else
               {
                   _state = NodeStopState.StopFailed;
                   logger?.LogError(result.Error, "node stop: docker-stop of {Node} failed: {Message}",
                       nodeName, result.Error?.Message);
               }
               return _state;
           }
       }

       public async Task RunAsync(CancellationToken ct)
       {
           try
           {
               while (!ct.IsCancellationRequested)
               {
                   await _requested.WaitAsync(ct);
                   while (!ct.IsCancellationRequested)
                   {
                       var delay = tickInterval is null ? TimeSpan.FromSeconds(5) : tickInterval();
                       await Task.Delay(delay, ct);
                       var state = await TickAsync(ct);
                       if (state != NodeStopState.StopFailed)
                           break;
                   }
               }
           }
           catch (OperationCanceledException)
           {
               // штатная остановка хоста
           }
       }
   }
   ```
   (сигнатура конструктора: `IContainerSelfStop selfStop, string nodeName,
   Func<TimeSpan>? tickInterval = null, ILogger<NodeStopProcess>? logger =
   null`; `RequestStop`/`TickAsync`/`RunAsync` — публичные, `State` —
   свойство под lock; лог не содержит секретов; `tickInterval` по умолчанию
   — 5 с, в `Program.cs` передаётся актуальный `ScanIntervalSec`).
2. `NodeStopProcessTests.cs` — локальный fake `IContainerSelfStop`
   (очередь результатов/`TaskCompletionSource`, счётчик вызовов, запись
   `nodeName`; для тестов `RunAsync` — `TaskCompletionSource<bool> FirstCall`
   и `SecondCall`, завершаемые при 1-м/2-м вызове, и хелпер
   `WaitStateAsync(process, expected, ≤2 с)` — поллинг по факту с шагом
   10 мс до `State == expected`, без фиксированных sleep; в тестах 8–10 —
   `using var cts = new CancellationTokenSource()`), 10 тестов:
   1. `RequestStop_FromRunning_BecomesStopRequested_WithoutDockerCall`:
      `process.RequestStop()` → `State == StopRequested`, `Calls == 0`.
   2. `Tick_StopRequested_CallsDockerStopOnce_BecomesStopped`:
      `RequestStop()`; `await TickAsync` → `Stopped`, `Calls == 1`,
      `LastNodeName == "etcd-node-1"`.
   3. `Tick_DockerStopFails_BecomesStopFailed_ThenNextTickRetriesAndStops`:
      fake возвращает `Failed(new ApplicationException("docker stop failed"))`,
      затем `Success()`; `RequestStop()`; первый `TickAsync` → `StopFailed`,
      `Calls == 1`; второй `TickAsync` → `Stopped`, `Calls == 2`; лог содержит
      причину и не бросает.
   4. `Tick_WhileDockerStopInProgress_StateIsStopping_ConcurrentTickDoesNotDuplicate`:
      fake держит `TaskCompletionSource<Result>`; `RequestStop()`; запустить
      первый `TickAsync` (не ждать); дождаться входа в fake; `State ==
      Stopping`; `await TickAsync` (второй, параллельный) → `Stopping`,
      `Calls == 1` (второго docker-stop нет); завершить TCS `Success()` →
      первый `TickAsync` возвращает `Stopped`, `Calls == 1`.
   5. `Tick_Running_DoesNothing_NoDockerCall`: без `RequestStop` `TickAsync`
      → `Running`, `Calls == 0`.
   6. `Tick_Stopped_DoesNothing_NoSecondDockerCall`: после успешного останова
      повторный `TickAsync` → `Stopped`, `Calls == 1`.
   7. `RequestStop_Repeated_IsIdempotent_NoSecondDockerCall`: два
      `RequestStop()` подряд → `StopRequested`; `TickAsync` → `Stopped`,
      `Calls == 1`; `RequestStop()` в `Stopped` → `Stopped`, повторный
      `TickAsync` → `Calls == 1`.
   8. `RunAsync_RequestStop_WakesLoop_StopsOnceAndBecomesStopped`: процесс с
      `tickInterval: () => TimeSpan.FromMilliseconds(20)`, fake возвращает
      `Success()`; запустить `var run = process.RunAsync(cts.Token)` (не
      ждать); `process.RequestStop()`; `await fake.FirstCall.Task.WaitAsync(
      TimeSpan.FromSeconds(2))`; `await WaitStateAsync(process,
      NodeStopState.Stopped, TimeSpan.FromSeconds(2))`; `fake.Calls == 1`,
      `fake.LastNodeName == "etcd-node-1"`; `cts.Cancel(); await
      run.WaitAsync(TimeSpan.FromSeconds(2))` — штатное завершение без
      исключения, дополнительных вызовов docker нет (`Calls == 1`).
   9. `RunAsync_StopFailed_RetriesOnNextTick_BecomesStopped`: fake — первый
      результат `Failed(new ApplicationException("docker stop failed"))`,
      второй `Success()`; тот же `tickInterval` 20 мс; запустить `RunAsync`,
      `RequestStop()`; `await fake.SecondCall.Task.WaitAsync(
      TimeSpan.FromSeconds(2))`; `await WaitStateAsync(process,
      NodeStopState.Stopped, TimeSpan.FromSeconds(2))`; `fake.Calls == 2`,
      `State == Stopped`; `cts.Cancel(); await
      run.WaitAsync(TimeSpan.FromSeconds(2))`; `fake.Calls == 2` (повтор
      docker-stop на следующем тике, лишних вызовов нет).
   10. `RunAsync_Cancelled_ExitsWithoutException_NoDockerCall`: процесс с
       `tickInterval: () => TimeSpan.FromMilliseconds(20)`; запустить
       `var run = process.RunAsync(cts.Token)`; `cts.Cancel()`; `await
       run.WaitAsync(TimeSpan.FromSeconds(2))` — завершается без исключения;
       `State == Running`, `fake.Calls == 0` (отмена `ct` не запускает
       docker-stop).
   Тесты не спят фиксированное время (ожидания — `TaskCompletionSource`/
   `WaitAsync` ≤ 2 с), не зависят от порядка.

**TDD-фазы:**
- Красная: создать `NodeStopProcessTests.cs` до файла процесса; сборка
  `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --filter "FullyQualifiedName~NodeStopProcessTests"`
  падает компиляцией с `error CS0246: The type or namespace name
  'NodeStopProcess' could not be found` (или `NodeStopState`).
- Зелёная: создать `NodeStopProcess.cs` по п. 1; тот же фильтр — 10 passed /
  0 failed / 0 skipped; EtcdNode unit total 436 (425 + 1 из задачи 1 + 10).

**Негативные/граничные:** `RequestStop` в `Stopping`/`Stopped`/`StopFailed`
не меняет состояние и не запускает второй останов; `TickAsync` в `Stopping`
не дублирует вызов; ошибка docker → `StopFailed` + лог, повтор на следующем
тике; `RunAsync`: пробуждение запросом, повтор при `StopFailed`, выход при
`Stopped` без лишнего docker-stop, отмена `ct` — штатный выход без
исключения и без docker-stop; `IContainerSelfStop` возвращает успех и для
304/404 (это гарантирует `DockerEngine.StopContainerAsync`).

**Проверка:** фильтр выше — 10 passed; `grep -n "enum NodeStopState"` —
значения совпадают с `enums` §8; `git diff --check`.

**Критерий готовности/провала:** готово — автомат и тесты 10/0/0, значения
состояний совпадают с `enums` §8; провал — пропуск перехода/повтора,
двойной docker-stop или падение тестов.

### Задача 3 — переезд операций, `POST /api/etcd/stop`, удаление restart и `/api/config` (после задач 1, 2)

**Цель:** привести HTTP-маршруты и wiring к `07-api.md` §2: `GET /api/etcd/config`,
`POST /api/etcd/stop` (через `NodeStopProcess`), удалить `GET /api/config`,
`POST /api/restart`, `RestartHandler`, `IContainerShutdown`/
`SupervisordShutdown` и их тесты; перевести существующие тесты/фикстуры на
новые пути и CN `etcdnode` для `/api/etcd/*` (секционная авторизация ещё не
включена — задача 4).

**Файлы:**
- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`;
- `src/DataCluster.EtcdNode.App/Program.cs`;
- `src/DataCluster.EtcdNode.App/Api/Operations/EffectiveConfig.cs` (только
  комментарий `GET /api/config` → `GET /api/etcd/config`);
- `src/DataCluster.EtcdNode.App/Api/Operations/RestartHandler.cs` — удалить;
- `src/DataCluster.EtcdNode.App/ContainerShutdown.cs` — удалить;
- `src/DataCluster.Shared.Core/Hosting/LoopWatchdog.cs` — только комментарий
  строки 39;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/RestartHandlerTests.cs` —
  удалить;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/SupervisordShutdownTests.cs` —
  удалить;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs` —
  DI-заглушки;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/EffectiveConfigTests.cs` —
  только комментарий строки 9 (`GET /api/config` → `GET /api/etcd/config`);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/ApiMtlsEveryNodeTests.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/SettingsFromEtcdTests.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs`.

**Не менять:** `EtcdNodeApiAuthMiddleware.cs`, `ApiTrustSlot.cs`,
`TlsEndpoints.cs`, `Api/Operations/PasswordHandler.cs`,
`Api/Operations/PutEtcdConfigHandler.cs`, `EtcdNodeDriver.cs`,
`SwarmSelfStopTests.cs`, `NodeStopProcess.cs`, `NodeStopProcessTests.cs`,
`PasswordEndpointTests.cs`, `MtlsApiTests.cs`, панели, `deploy/`, `docker/`.

**Точный состав изменений:**

1. `ApiModule.cs`:
   - header-комментарий (строки 9–13): маршруты `PUT /api/etcd/config`,
     `GET /api/etcd/config`, `POST /api/etcd/stop`, `POST /api/etcd/password`;
     метрики `put-etcd-config`, `get-config`, `password`; `POST /api/etcd/stop`
     счётчик не инкрементирует (self-stop вне диагностики операций API);
   - `GET /api/config` → `GET /api/etcd/config` (строки 44–52): тот же
     `EtcdNodeEffectiveConfig.From(provider.Current)`, та же метка
     `get-config`; комментарий «`GET /api/etcd/config` — эффективный конфиг
     (07-api.md §2)»;
   - удалить блок `POST /api/restart` (строки 54–62, включая локальную
     `RequestedBy`);
   - добавить после `PUT /api/etcd/config` (или рядом с `password`):
     ```csharp
     // POST /api/etcd/stop — 202 до останова (07-api.md §2; h-node-stop.md):
     // только переводит процесс останова в STOP_REQUESTED и отдаёт 202;
     // docker-stop выполняет тик процесса; повтор — 202 (идемпотентно).
     endpoints.MapPost("/api/etcd/stop", (NodeStopProcess stop) =>
     {
         stop.RequestStop();
         return Results.Accepted();
     });
     ```
     `using DataCluster.EtcdNode.Core.Provisioning.Processes;` добавить.
     `PUT /api/etcd/config` и `POST /api/etcd/password` не менять.
2. `Program.cs`:
   - удалить строки 265–268 (`AddSingleton<IContainerShutdown,
     SupervisordShutdown>` и `AddSingleton(sp => new RestartHandler(...))`);
   - после регистрации `IContainerSelfStop` (строка 263) добавить:
     ```csharp
     builder.Services.AddSingleton(sp => new NodeStopProcess(
         sp.GetRequiredService<IContainerSelfStop>(),
         options.NodeName,
         tickInterval: () => TimeSpan.FromSeconds(Math.Max(1, optionsProvider.Current.Loops.ScanIntervalSec)),
         logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<NodeStopProcess>()));
     ```
   - сразу после `await app.StartAsync();` (строка 376) до фонового
     `EtcdAuthProcess` добавить:
     ```csharp
     _ = Task.Run(async () =>
     {
         try
         {
             await app.Services.GetRequiredService<NodeStopProcess>()
                 .RunAsync(app.Lifetime.ApplicationStopping);
         }
         catch (OperationCanceledException)
         {
             // штатная остановка хоста
         }
     });
     ```
   - комментарии про `/api/restart` в `Program.cs` не остаются (при наличии —
     заменить на `/api/etcd/stop`).
3. Удалить `RestartHandler.cs` и `ContainerShutdown.cs`; обновить
   комментарий `LoopWatchdog.cs:39`: «(путь POST /api/restart)» →
   «(graceful StopApplication; HTTP-операция останова узла —
   `POST /api/etcd/stop`)».
4. `EffectiveConfig.cs:3` и `EffectiveConfigTests.cs:9`: комментарий
   `GET /api/config` → `GET /api/etcd/config` (только текст).
5. `PasswordHandlerTests.cs`:
   - в `StartHost` (строки 108–115) удалить регистрации `IContainerShutdown`
     и `RestartHandler`; добавить `using DataCluster.EtcdNode.Core.Docker.Drivers;`
     и `using DataCluster.EtcdNode.Core.Provisioning.Processes;`, затем:
     ```csharp
     builder.Services.AddSingleton<IContainerSelfStop>(new NoopSelfStop());
     builder.Services.AddSingleton(sp => new NodeStopProcess(
         sp.GetRequiredService<IContainerSelfStop>(), "test-node"));
     ```
     где `NoopSelfStop : IContainerSelfStop` возвращает
     `Task.FromResult(Result.Success())`; удалить вложенный
     `NoopContainerShutdown` (строки 560–566). 12 тестов и их ожидания не
     менять.
6. `EtcdNodeApiFactory.cs`:
   - заменить только строки 30–31 (`services.RemoveAll<IContainerShutdown>();`
     и `services.AddSingleton<IContainerShutdown>(new NoopContainerShutdown());`)
     на:
     ```csharp
     services.RemoveAll<IContainerSelfStop>();
     services.AddSingleton<IContainerSelfStop>(new NoopSelfStop());
     ```
     (`using DataCluster.EtcdNode.Core.Docker.Drivers;`);
   - строку 32 `services.RemoveAll<IEtcdGateway>();` сохранить (нужна для
     подмены шлюза в WAF; иначе останутся две регистрации `IEtcdGateway`);
   - комментарий строк 28–29 переписать без старых имён/пути, например:
     `// WAF-заглушка self-stop: не останавливать реальный контейнер; NodeStopProcess получает NoopSelfStop.`
     (старые `SupervisordShutdown`, `/api/restart`, `IContainerShutdown` в
     комментарии не остаются);
   - заменить `NoopContainerShutdown` (строки 41–45) на
     `internal sealed class NoopSelfStop : IContainerSelfStop { public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct) => Task.FromResult(Result.Success()); }`,
     с комментарием «WAF-заглушка self-stop: не останавливать реальный
     контейнер»;
   - `EtcdApiFixture` (строки 117–138) не меняет состав etcd/фабрики;
     `/api/restart` в этих строках нет — ссылка на них как на содержащие
     `/api/restart` убирается.
7. `EtcdApiTests.cs`:
   - header-комментарий: `GET /api/etcd/config`, `POST /api/etcd/stop`,
     `POST /api/restart` и `GET /api/config` отсутствуют;
   - `PutConfig_*` (строки 18–121) не менять (URL уже `/api/etcd/config`);
   - `Restart_202` (строки 123–137) заменить на:
     ```csharp
     [Fact]
     public async Task Stop_202_AndRepeat_202()
     {
         using var stoppable = new EtcdNodeApiFactory { EtcdEndpoint = fx.Env.Endpoint };
         using var client = stoppable.CreateClient();
         var first = await client.PostAsync("/api/etcd/stop", content: null, TestContext.Current.CancellationToken);
         var second = await client.PostAsync("/api/etcd/stop", content: null, TestContext.Current.CancellationToken);
         first.StatusCode.Should().Be(HttpStatusCode.Accepted);
         second.StatusCode.Should().Be(HttpStatusCode.Accepted, "repeat stop is idempotent — 202");
     }

     [Fact]
     public async Task Stop_EtcdDown_Still202()
     {
         using var dead = new EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" };
         using var client = dead.CreateClient();
         var response = await client.PostAsync("/api/etcd/stop", content: null, TestContext.Current.CancellationToken);
         response.StatusCode.Should().Be(HttpStatusCode.Accepted, "stop does not depend on etcd and never returns 503");
     }

     [Theory]
     [InlineData("POST", "/api/restart")]
     [InlineData("GET", "/api/config")]
     public async Task LegacyRoutes_Removed_404(string method, string path)
     {
         using var client = fx.Factory.CreateClient();
         using var request = new HttpRequestMessage(new HttpMethod(method), path);
         using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
         response.StatusCode.Should().Be(HttpStatusCode.NotFound, "old routes are removed without replacement");
     }
     ```
     (`using System.Net.Http.Json` уже есть; `HttpMethod` — `System.Net.Http`.)
   - `GetConfig_200_WithSourceAndNoSecrets` (строки 139–155): URL
     `/api/config` → `/api/etcd/config`; ожидания те же.
8. `ApiMtlsEveryNodeTests.cs` (строки 17–23): `panel` заменить на
   `using var agent = env.CreateEtcdNodeApiClient(node);` (имя локальной
   переменной не совпадает с параметром метода `node` — иначе CS0136);
   `anon.GetAsync("/api/etcd/config", ct)` → 401;
   `agent.GetAsync("/api/etcd/config", ct)` → 200 (те же проверки тела:
   `source:"env-fallback"`, группы, без `tls`/`secret`). Комментарий — по
   смыслу CN `etcdnode`.
9. `SettingsFromEtcdTests.cs`:
   - метод `CreateApiClient` (строки 244–263) переименовать в
     `CreateEtcdNodeApiClient` (или оставить имя, но использовать
     `EtcdNodeClientCertPem/EtcdNodeClientKeyPem` — выбрать один вариант и
     применить во всех 4 вызовах); серт — CN `etcdnode`;
   - вызовы строк 433–434, 466–467, 486–491, 509: путь `/api/config` →
     `/api/etcd/config`.
10. `Services/ApiTlsLiveTests.cs`:
    - `ClientCertFromEtcd_CallsMtlsApi` (строки 164–185): путь `/api/config`
      → `/api/etcd/config`; имя теста и ожидание 200 не меняются (старая
      middleware пропускает валидный серт к маршруту — тест зелёный);
      переименование в `ClientCertFromEtcd_UnknownCn_403` и ожидание 403 —
      задача 4 (п. 4);
    - `ForeignClientCert_Api_401` (строки 187–214): путь `/api/config` →
      `/api/etcd/config`; ожидание 401 без изменения.
11. `SingleLeaderTests.cs` (строки 127–172): тест
    `RestartApi_ExternalNode_Returns202_GracefullyStopsAndPolicyRestartsContainer`
    заменить на `StopApi_ExternalNode_Returns202_StopsContainer_NoAutoRestart`:
    - `var node = env.NodeName(3);` (не node1 — `Endpoint` фикстуры остаётся
      живым для проверок etcd);
    - `using var client = env.CreateEtcdNodeApiClient(node);` (CN `etcdnode`);
    - `beforeId = docker inspect --format "{{.Id}}" <node>`;
    - `POST /api/etcd/stop` без тела → 202;
    - поллинг ≤ 30 с (шаг 500 мс) `docker inspect --format "{{.State.Running}}" <node>`
      до `"false"`; затем `docker inspect --format "{{.HostConfig.RestartPolicy.Name}}" <node>`
      — пусто или `"no"` (политика перезапуска у external-контейнера не
      ставится; авто-подъёма нет); `Id` тот же;
    - `finally` (с `CancellationToken.None`): если контейнер не running —
      `docker start <node>`; затем
      `await env.RefreshNodePortsAsync(node, CancellationToken.None);`;
      `using var fresh =
      env.CreateEtcdNodeApiClient(node);` поллинг `GET /healthz` ≤ 30 с до
      200/`Healthy|Degraded` (как `WaitHealthReadyAsync`), и поллинг
      `env.Gateway.StatusAsync(env.EndpointOf(node), CancellationToken.None)`
      ≤ 30 с до `IsSuccess` — etcd node3 снова отвечает, контур готов для
      остальных тестов коллекции. (Порт node3 после `docker start` — из
      обновлённого `RefreshNodePortsAsync`; `env.Endpoint` — node1, он не
      останавливался.)
    - существующий тест `OneLeaderAgent_...` (строки 14–125) не менять.
    - комментарий-шапку файла обновить: stop вместо restart.

**TDD-фазы:**
- Красная: обновить только `EtcdApiTests.cs` (п. 7) и запустить
  `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --filter "FullyQualifiedName~EtcdApiTests"`
  (после сборки; фикстура `EtcdApiFixture` поднимает bare etcd без auth).
  Ожидается 6 passed / 5 failed: `GetConfig_200_WithSourceAndNoSecrets` —
  `Expected response.StatusCode to be OK {200}, but found NotFound {404}`;
  `Stop_202_AndRepeat_202`, `Stop_EtcdDown_Still202` — `Expected ... Accepted
  {202}, but found NotFound {404}`; `LegacyRoutes_Removed_404` (2 случая) —
  `Expected ... NotFound {404}, but found Accepted {202}` (POST /api/restart) и
  `Expected ... NotFound {404}, but found OK {200}` (GET /api/config).
  `PutConfig_*` (6 случаев) зелёные.
- Зелёная: выполнить п. 1–11; `dotnet build src/DataCluster.slnx -c Release`
  — 0 ошибок; `EtcdNode.UnitTests` — 432 passed / 0 failed / 0 skipped
  (436 − 2 `RestartHandlerTests` − 2 `SupervisordShutdownTests`); фильтр
  `EtcdApiTests` — 11 passed / 0 failed / 0 skipped. Остальные изменённые
  тесты проверяются в задаче 5 (полная интеграционная серия); до неё
  компиляция всех тестовых проектов обязательна (`dotnet build`).

**Негативные/граничные:** WAF stop не должен запускать реальный docker
(`NoopSelfStop`); повторный stop — 202; stop при недоступном etcd — 202 (не
503); `PUT /api/etcd/config` все 6 WAF-кейсов без изменения; `POST
/api/etcd/password` и `GET /api/etcd/config` в WAF работают; удалённые
маршруты — 404 в WAF (pass-through middleware); старые типы не остались
(`grep`); `LoopWatchdog` только комментарий, тесты `Shared.Core` 70 без
изменений; в live-тесте stop — только node3, finally возвращает узел в
контур.

**Проверка:**
- `grep -rn '"/api/restart"\|"/api/config"\|POST /api/restart\|GET /api/config' src/DataCluster.EtcdNode.App src/DataCluster.EtcdNode.Core`
  — пусто;
- `grep -rn --include='*.cs' 'RestartHandler\|IContainerShutdown\|SupervisordShutdown' src`
  — пусто (исходники; сгенерированные `bin/`/`obj/` не входят);
- `grep -n 'MapPost("/api/etcd/stop"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
  и `grep -n 'MapGet("/api/etcd/config"'` — непусты;
- `dotnet build src/DataCluster.slnx -c Release` — 0 ошибок/0 предупреждений;
- `EtcdNode.UnitTests --no-build` — 432/0/0; `EtcdApiTests` (фильтр) — 11/0/0;
- `git diff --check`.

**Критерий готовности/провала:** готово — маршруты и типы приведены к
канону, все перечисленные тесты обновлены, сборка и юнит-серия зелёные, WAF
`EtcdApiTests` 11/0/0; провал — остались старые маршруты/типы, падение
`PutConfig_*`/`password`/юнит-серии или компиляции.

### Задача 4 — секции и CN-авторизация в `EtcdNodeApiAuthMiddleware` (после задачи 3)

**Цель:** реализовать модель секций и CN-авторизацию `09-api-sections.md`
§1–§2, §4, §6–§7, `07-api.md` §1 в middleware; закрыть матрицу юнит-тестами
на реальном Kestrel и интеграционными тестами на живом узле; сохранить
бутстрап-исключение и поведение `password`.

**Файлы:**
- `src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/ApiSectionsMiddlewareTests.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs`
  (п. 4).

**Не менять:** `ApiModule.cs`, `Program.cs`, `TlsEndpoints.cs`,
`ApiTrustSlot.cs`, `PasswordHandler.cs`, `PutEtcdConfigHandler.cs`,
`EtcdApiMetrics.cs`, `PasswordEndpointTests.cs`, `MtlsApiTests.cs`,
`EtcdNodeApiFactory.cs`, `EtcdApiTests.cs`, `EtcdNodeEnvironment.cs`,
`EtcdNodeLiveLeaderEnvironment.cs`, `Shared.Tls/**`.

**Точный состав изменений:**

1. `EtcdNodeApiAuthMiddleware.InvokeAsync` (строки 37–91) — привести к
   алгоритму §3.1 плана:
   - `Enabled=false` — pass-through;
   - `path = context.Request.Path.Value ?? "/"`;
   - `IsApiPath(path)` (`path.Equals("/api", OrdinalIgnoreCase) ||
     path.StartsWith("/api/", OrdinalIgnoreCase)`) — если false →
     pass-through;
   - открытая зона discovery — только `HttpMethods.IsGet(context.Request.Method)
     && IsDiscoveryNodes(path)`, где `IsDiscoveryNodes(path)` — точный путь
     `/api/discovery/nodes` (допускается завершающий `/`, `OrdinalIgnoreCase`)
     → pass-through без серта; не-GET (например `POST /api/discovery/nodes`)
     без серта идёт на шаг «нет `ClientCertificate`» → 401;
   - нет `ClientCertificate` → 401; `!TlsChain.ValidateChain(certificate,
     _options.Trust.CurrentCa!)` → 401;
   - `BootstrapActive`: только `POST` + `/api/etcd/password` + CN `seed`
     (`OrdinalIgnoreCase`) → pass-through; иначе 403;
   - `section = SectionOf(path)`: первый сегмент после `/api/`:
     `"etcd"` → `Etcd`, `"admin-panel"` → `AdminPanel`, `"s3worker"` →
     `S3Worker`, иначе/нет сегмента → `null` → 404;
   - `requiredCn = section switch { Etcd => "etcdnode", AdminPanel =>
     "adminpanel", S3Worker => "s3worker", _ => null }`; CN из
     `ClientCertificateSubject.CommonName(certificate)`; не равен
     (`OrdinalIgnoreCase`) → 403 (в т.ч. чужой CN на `/api/s3worker/*`);
   - иначе pass-through (`await _next(context)`): для `S3Worker` это
     маршрутов нет → 404 (§7), для `Etcd`/`AdminPanel` — к обработчику.
   Обновить XML-комментарий класса: секции/CN `09` §1–§2, §6–§7;
   бутстрап-исключение `09` §4; WAF pass-through; `Shared.Tls.
   ClientCertAuthMiddleware` не меняется. `ClientCertificateSubject` не
   менять.
2. `ApiSectionsMiddlewareTests.cs` (unit, реальный Kestrel по образцу
   `PasswordHandlerTests.StartHost`: `TlsEndpoints.ConfigureMtls` с
   `TestPki`-сертами контура/временного CA, `app.UseMiddleware<
   EtcdNodeApiAuthMiddleware>()`, заглушки маршрутов: `GET /api/etcd/config`
   → 200, `POST /api/etcd/stop` → 202, `POST /api/etcd/password` → 200,
   `GET /api/admin-panel/config` → 200, `POST /api/admin-panel/keys` → 200,
   `GET /api/discovery/nodes` → 200, `GET /healthz` → 200, `GET /metrics` →
   200; маршрут `/api/s3worker/*` НЕ маппится). Тесты (30 кейсов):
   1. `[Theory] SectionMatrix_CnAndPath_ReturnsExpected` — 20 строк
      `(CN, метод, путь, ожидаемый код)`:
      `("etcdnode","GET","/api/etcd/config",200)`,
      `("etcdnode","POST","/api/etcd/stop",202)`,
      `("etcdnode","POST","/api/etcd/password",200)`,
      `("etcdnode","GET","/api/admin-panel/config",403)`,
      `("etcdnode","POST","/api/admin-panel/keys",403)`,
      `("etcdnode","GET","/api/s3worker/ping",403)`,
      `("adminpanel","GET","/api/admin-panel/config",200)`,
      `("adminpanel","POST","/api/admin-panel/keys",200)`,
      `("adminpanel","GET","/api/etcd/config",403)`,
      `("adminpanel","POST","/api/etcd/stop",403)`,
      `("adminpanel","POST","/api/etcd/password",403)`,
      `("adminpanel","GET","/api/s3worker/ping",403)`,
      `("s3worker","GET","/api/s3worker/ping",404)`,
      `("s3worker","GET","/api/etcd/config",403)`,
      `("s3worker","GET","/api/admin-panel/config",403)`,
      `("panel","GET","/api/etcd/config",403)`,
      `("etcdnode-extra","GET","/api/etcd/config",403)`,
      `("panel","GET","/api/admin-panel/config",403)`,
      `("panel","GET","/api/s3worker/ping",403)`,
      `("etcdnode-extra","GET","/api/s3worker/ping",403)`.
   2. `[Theory] NoClientCert_ClosedApi_401` — 6 строк: `GET /api/etcd/config`,
      `GET /api/admin-panel/config`, `POST /api/restart`, `GET /api/config`,
      `GET /api/unknown/x`, `POST /api/discovery/nodes` → все 401.
   3. `[Fact] UnknownSection_AndLegacyRoutes_ValidCert_404` — для CN
      `etcdnode`, `adminpanel`, `panel`: `GET /api`, `GET /api/restart`,
      `GET /api/config`, `GET /api/unknown/x` → все 404.
   4. `[Fact] OpenZone_NoCert_Allowed` — без серта `GET /healthz` → 200,
      `GET /metrics` → 200, `GET /api/discovery/nodes` → 200,
      `GET /api/discovery/nodes/` → 200 (открытая зона middleware; в
      реальном API этапа 4 маршрута нет → 404, см. `ApiSectionsTests`).
   5. `[Fact] BootstrapPhase_SeedCert_OnlyPasswordAllowed` — хост с
      `BootstrapCaPem` (временный CA): серт временного CA CN `seed`:
      `POST /api/etcd/password` → 200, `GET /api/etcd/config` → 403;
      контурный серт CN `etcdnode` (не проходит цепочку к временному CA) →
      401.
   6. `[Fact] AfterTrustSwitch_TempCaRejected_ContourCnEtcdNodeAllowed` —
      тот же хост: `host.Trust.SwapToContourCa(contourCa)`; временный CA CN
      `seed` `POST /api/etcd/password` → 401; контурный CA CN `etcdnode`
      `POST /api/etcd/password` → 200.
   (Тесты не спят фиксированное время; порт — свободный динамический;
   хост/клиенты освобождаются `using`; `TestPki`-хелперы локальные, как в
   `PasswordHandlerTests`, без изменения общих типов.)
3. `ApiSectionsTests.cs` (integration, `[Collection(EtcdNodeCollection.Name)]`,
   фикстура `EtcdNodeEnvironment`, узел `node1`; серты через
   `env.CreateApiClientWithCert(node1, certPem, keyPem)` и
   `Api.TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, cn)`) — 6
   тестов:
   1. `EtcdNodeCert_EtcdSection_200_AdminPanelSection_403`: CN `etcdnode`
      `GET /api/etcd/config` → 200 (тело содержит `"source"`); `GET
      /api/admin-panel/config` → 403. `POST /api/etcd/stop` в общем
      `EtcdNodeEnvironment` не вызывать: для CN `etcdnode` он разрешён
      (202, строка 2 юнит-матрицы) и остановил бы узел; запрет stop для
      `adminpanel` — тест 2, разрешённый stop — строка 2 юнит-матрицы и
      живой `SingleLeaderTests.StopApi_ExternalNode_Returns202_StopsContainer_NoAutoRestart`.
   2. `AdminPanelCert_AdminPanelSection_404NoOps_EtcdSection_403`: CN
      `adminpanel` `GET /api/admin-panel/config` → 404 (секция разрешена,
      операций этапа 6 ещё нет); `GET /api/etcd/config` → 403; `POST
      /api/etcd/stop` → 403; `POST /api/etcd/password` → 403.
   3. `NoClientCert_ClosedApi_401_OpenZone_Not401_403`: без серта `GET
      /api/etcd/config` → 401, `GET /api/admin-panel/config` → 401, `GET
      /metrics` → 200, `GET /api/discovery/nodes` → 404 (не 401/403).
   4. `UnknownCn_403_OnKnownSections`: CN `panel` и CN `intruder` (оба
      подписаны CA контура) — `GET /api/etcd/config` → 403, `GET
      /api/admin-panel/config` → 403.
   5. `S3WorkerSection_Reserved_CnAuthorized_404`: CN `etcdnode` и
      `adminpanel` — `GET /api/s3worker/ping` → 403 (чужая секция); CN
      `s3worker` — `GET /api/s3worker/ping` → 404 (CN секции проходит
      авторизацию, операций нет).
   6. `LegacyRoutes_Removed_404_WithValidCert_401_Without`: CN `etcdnode` —
      `POST /api/restart` → 404, `GET /api/config` → 404, `GET
      /api/unknown/x` → 404; без серта `POST /api/restart` → 401, `GET
      /api/config` → 401.
   `PasswordEndpointTests` (6) остаётся эталоном: CN `etcdnode` →
   `/api/etcd/password` 200/409/400, без серта 401, CN `panel` 403, CN
   `adminpanel` 403 — после middleware все ожидания те же (403 теперь от
   middleware).
4. `Services/ApiTlsLiveTests.cs` (строки 164–185): переименовать
   `ClientCertFromEtcd_CallsMtlsApi` → `ClientCertFromEtcd_UnknownCn_403`;
   запрос уже `GET /api/etcd/config` (задача 3); ожидание
   `((int)response.StatusCode).Should().Be(403, "cert issued from etcd
   passes the CA chain, but its CN is not a section")` — серт из etcd
   проходит цепочку, но его CN не совпадает с секцией. Счётчик класса — 6,
   интеграционной серии — 71 (без изменений).

**TDD-фазы:**
- Красная: создать `ApiSectionsMiddlewareTests.cs` до правки middleware;
  `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --filter "FullyQualifiedName~ApiSectionsMiddlewareTests"`
  — 15 failed / 15 passed: 14 строк матрицы (`etcdnode`/`adminpanel`/
  `panel`/`etcdnode-extra` на `/api/s3worker/*` → 404 вместо 403;
  `etcdnode` на `admin-panel/*`, `adminpanel` на `/api/etcd/*`, `s3worker`
  и `panel`/`etcdnode-extra` на чужих известных секциях → 200/202 вместо
  403) и `OpenZone_NoCert_Allowed` (`/api/discovery/nodes` без серта →
  401 вместо 200); остальные 15 (6 строк `NoClientCert_ClosedApi_401`,
  `UnknownSection_AndLegacyRoutes_ValidCert_404`, `BootstrapPhase_...`,
  `AfterTrustSwitch_...` и 6 зелёных строк матрицы: `etcdnode` на своих
  `/api/etcd/*`, `adminpanel` на своих `/api/admin-panel/*`, `s3worker` на
  `/api/s3worker/ping`) проходят. `POST /api/discovery/nodes` без серта
  даёт 401 и в красной фазе (старая middleware не открывает discovery).
- Зелёная: реализовать п. 1; фильтр — 30 passed / 0 failed / 0 skipped;
  EtcdNode unit total 462 (432 + 30); затем добавить `ApiSectionsTests.cs`
  (п. 3), обновить `ApiTlsLiveTests.cs` (п. 4) и собрать решение; полный
  интеграционный прогон — задача 5 (ожидается 71/0/0).

**Негативные/граничные:** проверка секции — до обработчика (403 не доходит
до `PasswordHandler`/`PutEtcdConfigHandler`); `s3worker` — 404 только своему
CN `s3worker`, чужим CN (`etcdnode`, `adminpanel`, `panel`,
`etcdnode-extra`, иной) — 403; неизвестный раздел — 404 любому валидному
CN; без серта любой закрытый `/api/*` — 401; временный CA после
`SwapToContourCa` — 401; в бутстрапе не-password и не-seed — 403;
`/api/discovery/nodes` открыт без серта только для `GET` (включая trailing
slash `/api/discovery/nodes/`); `POST /api/discovery/nodes` без серта —
401; WAF pass-through (`EtcdApiTests`) не затронут; `MtlsApiTests`
(`Shared.Tls`) не затронут; регистр пути/CN — как в §3.1.

**Проверка:**
- `dotnet build src/DataCluster.slnx -c Release` — 0/0;
- `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build`
  — 462 passed / 0 failed / 0 skipped;
- `grep -n 's3worker\|discovery\|admin-panel\|etcdnode' src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs`
  — все ветви присутствуют;
- `grep -n 'ClientCertFromEtcd_UnknownCn_403' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs`
  — непусто; `grep -n 'ClientCertFromEtcd_CallsMtlsApi'` по тому же файлу —
  пусто;
- `git diff --check`.

**Критерий готовности/провала:** готово — матрица §3.1 реализована и
покрыта 30 юнит-кейсами + 6 интеграционными тестами, `ApiTlsLiveTests`
обновлён (UnknownCn → 403), юнит-серия 462/0/0, сборка зелёная; провал —
любой неверный код в матрице/бутстрапе/удалённых маршрутах, падение
`PasswordEndpointTests` или `EtcdApiTests`.

### Задача 5 — сквозная сверка, гейты и зачистка (после задачи 4)

**Цель:** подтвердить этап 4 гейтом EtcdNode-кода (AGENTS.md), счётчиками
§3.5, границами диффа и чистотой прогонов; исправить в рамках этапа только
то, что выявлено этими проверками (без расширения скоупа).

**Файлы:** правок продукта/тестов не планируется; артефакты прогонов —
`/tmp/datacluster-stage4-checks/` и `/tmp/datacluster-*` (телеметрия
фикстур); единственный документ этапа — `stage-4/plan.md` (и отчёт ревью
`stage-4/review.md`, который пишет ревьюер).

**Шаги:**

1. Сверка канон ↔ код чтением: значения `NodeStopState` ↔ `enums` §8;
   матрица middleware ↔ `09` §1–§2, §4, §6–§7; маршруты `ApiModule` ↔ `07`
   §2; отсутствие `/api/restart`/`/api/config`/`RestartHandler`/
   `IContainerShutdown`; `h-node-stop` §1 ↔ `NodeStopProcess.RunAsync`
   (`Program.cs`), §4 ↔ `TickAsync`/`RequestStop`/`ApiModule`.
2. Выполнить гейты §6 по порядку (команды — отдельными вызовами, вывод
   полностью в файлы `/tmp/datacluster-stage4-checks/gate-*.log`, env-префикс
   при команде).
3. Проверить счётчики: EtcdNode unit 462, EtcdNode integration 71, прочие
   серии — базовые 126/70/82/28/96/110; в каждом логе одна компактная
   строка результата `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N`
   (N — ожидаемый счётчик серии; `Failed` и `Skipped` — по 0),
   `EXIT=0` (см. §6 пп. 5, 7, 10).
4. Проверить зачистку: после интеграционной серии `docker ps -a` — без
   контейнеров прогона; сети/тома прогона удалены; телеметрия
   `/tmp/datacluster-etcdn-it-*`, `/tmp/datacluster-etcdl-it-*`,
   `/tmp/datacluster-etcds-it-*`, `/tmp/datacluster-etcdn-services-*`
   снята (по логам/каталогам); при падении — не перезапускать до анализа
   логов (AGENTS.md/TESTS.md §2–§5), оформить как дефект/вопрос лиду.
5. `git status --short` и `git diff --check`; границы §1.3 п.6; `grep`-гейты
   §6.

**TDD-фазы:** не применимо (проверочная задача); красная фаза — провал
любого гейта/счётчика/границы, зелёная — все гейты и счётчики совпали.

**Проверка:** результаты команд §6 в логах; критерий готовности/провала:
готово — все гейты `EXIT=0`, счётчики совпали, зачистка чистая, границы
соблюдены; провал — любой ненулевой код, ненулевые `Failed`/`Skipped`,
расхождение счётчиков, остатки контейнеров/сетей/томов или выход за границы
диффа (остановиться и доложить лиду).

## 6. Проверки (гейты)

Этап кодовый: гейт EtcdNode-кода (AGENTS.md) — три серии; сборка и тесты
ВСЕГДА двумя отдельными командами, тесты только с `--no-build`, env-префикс
при самой команде (не `export`). Все длинные прогоны — в фоне, вывод
полностью в файл (`cmd > лог-файл 2>&1`), анализ из файла; таймауты ожиданий
≤ 30 с; бюджеты не менять.

Каталог артефактов: `/tmp/datacluster-stage4-checks` (создать:
`mkdir -p /tmp/datacluster-stage4-checks/docker-config`). Env-префикс
(из прогонов этапа 3; в каждой команде ниже записан литерально при самой
команде, не `export`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

1. **Границы:** `git status --short` — только пути §1.3 п.6; `deploy/`,
   `docker/`, `src/DataCluster.AdminPanel.*`, `src/DataCluster.StartupPanel.*`,
   `src/tests/DataCluster.AdminPanel.*`, `src/tests/DataCluster.StartupPanel.*`,
   `Shared.Tls`, `Shared.Etcd`, `Shared.Docker`, `Shared.Metrics` не менялись
   (`git diff --name-only` пуст по ним); правки канона — ровно 3 файла:
   `arch/etcdnode/07-api.md`, `arch/etcdnode/09-api-sections.md`,
   `arch/etcdnode/processes/h-node-stop.md`; `Shared.Core` — только
   `Hosting/LoopWatchdog.cs` (комментарий). Проверка:
   `git diff --name-status 830d05d -- arch/ src/ deploy/ docker/` — в выводе
   только перечисленные файлы `arch/`/`src/` (документы
   `stage-4/{plan,review}.md` лежат вне этих путей и в этот вывод не
   входят); отдельно
   `git diff --name-status 830d05d -- docs/superpowers/2026-12-20-etcd-gateway/stage-4`
   — ровно `A .../stage-4/plan.md` и `A .../stage-4/review.md`.
2. **Старые маршруты/типы:**
   `grep -rn '"/api/restart"\|"/api/config"\|POST /api/restart\|GET /api/config' src/DataCluster.EtcdNode.App src/DataCluster.EtcdNode.Core`
   — пусто (только продуктовый код EtcdNode; в `src/DataCluster.AdminPanel.*`
   старые пути законны до этапов 6/10–11 и в этот grep не входят); для
   тестов отдельно:
   `grep -rn '"/api/restart"\|"/api/config"\|POST /api/restart\|GET /api/config' src/tests/DataCluster.EtcdNode.UnitTests src/tests/DataCluster.EtcdNode.IntegrationTests`
   — вхождения только в явных негативных тестах (включая их комментарии):
   `EtcdApiTests` (`LegacyRoutes_Removed_404`), `ApiSectionsMiddlewareTests`
   (`NoClientCert_ClosedApi_401`, `UnknownSection_AndLegacyRoutes_ValidCert_404`)
   и `ApiSectionsTests` (`LegacyRoutes_Removed_404_WithValidCert_401_Without`)
   (продуктовый гейт с тестовыми данными не смешивается);
   `grep -rn --include='*.cs' 'RestartHandler\|IContainerShutdown\|SupervisordShutdown' src`
   — пусто (исходники; сгенерированные `bin/`/`obj/` не входят);
   `grep -n 'MapGet("/api/etcd/config"\|MapPost("/api/etcd/stop"\|MapPut("/api/etcd/config"\|MapPost("/api/etcd/password"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
   — 4 совпадения.
3. **Секции/CN:** `grep -n 'api/discovery/nodes\|s3worker\|admin-panel\|etcdnode' src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs`
   — все ветви; `grep -rn 'ClientCertAuthMiddleware' src/DataCluster.Shared.Tls`
   — не изменён (`git diff 830d05d -- src/DataCluster.Shared.Tls` пуст).
4. **Сборка:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage4-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-build-release.log
   ```
   — 0 ошибок, 0 предупреждений, `EXIT=0`.
5. **Юнит-серии** (отдельными командами, `--no-build`, после сборки; для
   каждой — свой лог и `EXIT=$?`; env-префикс — литерально перед `dotnet`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log
   ```
   Ожидаемые счётчики: Shared.Etcd 126, EtcdNode 462, Shared.Core 70,
   Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110.
   Фактический вывод .NET 10 (MTP) — одна компактная строка результата
   `Passed!  - Failed:     0, Passed: N, Skipped:     0, Total: N, Duration: ... - <dll> (net10.0)`
   (например, `Passed!  - Failed:     0, Passed:   462, Skipped:     0, Total:   462, Duration: 17 s - DataCluster.EtcdNode.UnitTests.dll (net10.0)`)
   и `EXIT=0` в последней строке лога. В каждом логе ровно одна строка
   результата `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N`
   (N — ожидаемый счётчик серии; `Passed` = `Total` = 126/462/70/82/
   28/96/110, `Failed: 0`, `Skipped: 0`); строк `Failed!`/`Passed!` с
   иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage4-checks/gate-unit-*.log`
   — ровно по одной строке `Passed!` на лог с ожидаемыми счётчиками;
   при расхождении — разбор до исправления, не «подгонка» (§3.5).
6. **E2ePrepare:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage4-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-e2eprepare.log
   ```
   — три образа (`datacluster/etcdnode:dev`,
   `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`), строки
   `[PHASE]` с таймингом, `EXIT=0`.
7. **Интеграционная серия EtcdNode:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage4-checks/gate-integration-etcdnode.log
   ```
   — одна компактная строка результата
   `Passed!  - Failed:     0, Passed:    71, Skipped:     0, Total:    71, Duration: 4 m 40 s - DataCluster.EtcdNode.IntegrationTests.dll (net10.0)`
   (`Failed: 0`, `Passed: 71`, `Skipped: 0`, `Total: 71`), `EXIT=0`;
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage4-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` с этими числами, строк `Failed!`/`Passed!`
   с иными числами нет;
   база — 4,73 мин; новые тесты — быстрые HTTP-проверки и один stop-тест
   вместо restart-теста; при длительности > 5 мин — онлайн-анализ логов по
   TESTS.md §2, не перезапуск.
   Телеметрия: артефакты фикстур в `/tmp/datacluster-etcdn-it-*`,
   `/tmp/datacluster-etcdl-it-*`, `/tmp/datacluster-etcds-it-*`,
   `/tmp/datacluster-etcdn-services-*`; зачистка контейнеров/сетей/томов
   после серии (AGENTS.md) — проверить `docker ps -a`, `docker network ls`,
   `docker volume ls` на отсутствие объектов прогона.
8. **Зачистка/наблюдения:** после каждой серии дождаться финальной строки и
   зачистить; упавший сценарий сохраняет контейнеры/тома/сети для разбора;
   повторный запуск упавшего теста — только после анализа логов и
   формулировки причин (AGENTS.md/TESTS.md §5); о нестабильном тесте —
   доклад лиду и запись в план отдельным пунктом (TASKS.md §7, TESTS.md §5).
9. **Бюджеты:** новых численных бюджетов нет; `NodeBootSec=100`,
   `ScanIntervalSec=5` в `Options.cs` не менялись; `NodeStopProcess` тикает
   с `ScanIntervalSec` (существующий бюджет), live-тест stop использует
   существующие окна 30 с; фикстуры/бюджеты этапа 3 не перерабатываются
   (новых фикстур нет: `ApiSectionsTests` использует общую
   `EtcdNodeCollection`).
10. **Скипы/секреты:** во всех логах прогонов (`gate-unit-*.log`,
    `gate-integration-etcdnode.log`) — одна компактная строка результата
    `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` с `Failed: 0`,
    `Skipped: 0`, `Passed` = `Total` = ожидаемому счётчику пп. 5, 7
    (126/462/70/82/28/96/110; 71), `EXIT=0`; строк `Failed!`/`Passed!` с
    иными числами нет:
    `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage4-checks/gate-unit-*.log /tmp/datacluster-stage4-checks/gate-integration-etcdnode.log`
    — ровно одна строка `Passed!` на лог с ожидаемыми числами; `grep -rn
    'ETCDNODE_ETCD_PASSWORD' src/` — пусто; пароль в новых логах/ответах/
    тестах не появляется (`PasswordHandlerTests` — без изменений сценариев);
    `grep -rn 'TODO\|FIXME'` по изменённым файлам `src/**` — пусто.
11. **Ревью:** план принят до правок; после правок — ревью diff; любая
    правка после апрува аннулирует его.

## 7. Риски и непроверенное

1. **Порядок задач 3 → 4 обязателен:** если включить секционную авторизацию
   (задача 4) до перевода существующих тестов на CN `etcdnode` (задача 3),
   `ApiMtlsEveryNodeTests`, `SettingsFromEtcdTests`, `ApiTlsLiveTests` и
   `SingleLeaderTests` получат 403/401 на `/api/config` с сертом CN `panel`.
   Последствие — красная интеграционная серия между задачами; обнаружение —
   сборка/тесты после каждой задачи; митигация — порядок графа §5, в
   параллель идут только задачи 1 и 2.
2. **Удаление старых маршрутов ломает реальный AdminPanel до этапа 6/10–11:**
   `WorkerCommands`/`EtcdConfigCommands` панели пока ходят в `/api/restart`,
   `/api/config`, `PUT /api/etcd/config`; это осознанное следствие графа
   спеки (панель переводится на `/api/admin-panel/*` этапами 6, 10–11).
   Тесты панелей используют `FakeEtcdNodeAgent` и остаются зелёными;
   реальная связка проверяется на этапе 13. Обнаружение — только этап 13
   (или ручной запуск панели против этапа 4); в этапе 4 не «лечится»
   правками панели (вне скоупа).
3. **Живой stop-тест оставляет узел остановленным при падении:** без
   `finally` следующий тест коллекции `SingleLeaderTests` получит контур без
   узла/порт. Митигация — `finally`: `docker start <node>` (если не running),
   `RefreshNodePortsAsync(node, ct)`, ожидание `/healthz` ≤ 30 с и
   `StatusAsync` ≤ 30 с; обнаружение — падение последующих тестов
   коллекции/лог `finally`. Выбран node3, а не node1, чтобы `env.Endpoint`
   оставался живым для проверок etcd.
4. **Самоостанов процесса агента до возврата docker-stop:** при реальном
   `POST /api/etcd/stop` `docker stop` завершает PID1 supervisord, агент
   получает SIGTERM и может не успеть перевести `State` в `Stopped` (память
   умирает вместе с процессом). Это соответствует канону (`h` §4: состояние
   только в памяти); live-тест проверяет факт остановленного контейнера, а
   переходы `StopRequested → Stopping → Stopped/StopFailed` — юнит-тесты с
   fake `IContainerSelfStop`. Обнаружение — если live-тест ждёт `State`
   агента (он этого не делает). Гонка «202 не успел уйти до останова»
   исключена тем, что `RunAsync` ждёт тик `ScanIntervalSec` перед первым
   `TickAsync` (202 пишется Kestrel раньше, чем начинается docker-stop).
5. **Swarm self-stop по hostname:** в живом Swarm этап 4 не проверяется
   (нет Swarm-фикстуры); юнит-тест покрывает разрешение контейнера задачи
   `etcd-node-<k>.<slot>.<id>` по hostname. Риск: docker-фильтр имени
   возвращает несколько кандидатов — перебор inspect выбирает совпавший
   hostname; если hostname не совпал ни у кого — `Failed` → `StopFailed`,
   повтор тика. Непроверено на реальном Swarm — отметить в отчёте
   реализации.
6. **Управляемый узел stop+repair:** в live-тесте этапа 4 проверяется
   external-узел (managed-узлы не публикуют host-портов, API недоступен с
   хоста). Кодовая связка «stop → repair лидера поднимает существующий
   остановленный контейнер» опирается на существующий
   `NodeSupervisor.RepairAsync`/`PlainEtcdNodeDriver.EnsureNodeAsync` (не
   меняются); живая проверка managed stop+repair — этап 7/13 (политика
   контейнеров и приёмка). Непроверено в этапе 4.
7. **WAF-заглушка `IContainerSelfStop`:** `EtcdNodeApiFactory` и
   `PasswordHandlerTests.StartHost` обязаны подменить `IContainerSelfStop`
   (иначе фоновая задача `NodeStopProcess.RunAsync` в WAF попытается
   достучаться до `unix:///var/run/does-not-exist.sock` и будет писать
   ошибки/повторять тик, хотя 202 уже отдан). Обнаружение — логи WAF-тестов
   с ошибками docker; митигация — `NoopSelfStop` в обоих местах (задача 3).
8. **Канон-уточнения задачи 0:** если ревью сочтёт формулировки `07`/`09`/`h`
   неверными, правка канона — до кода (spec-first); альтернативы: для stop
   503 не возвращается (подтверждено `h` §1/§4 и аналогией с `password`);
   `/api/s3worker/*` — разрешённая секция с CN-авторизацией: CN `s3worker`
   проходит авторизацию и получает 404 (операций нет), чужой CN — 403
   (`09` §2, спека §4.1–§4.3; §7 исправляется в задаче 0); тик H — фоновая
   задача с момента API (нужно, чтобы stop работал до auth/без лидерства).
   Непроверенное — только фактические ответы живого docker/агента, они
   покрыты тестами задач 1–4 и интеграционной серией задачи 5.
9. **Счётчики тестов:** ожидаемые 462/71 выведены из §3.4–§3.5; если
   реализатор добавляет/удаляет тесты вне плана — это отклонение, требует
   правки плана лидом; при фактическом расхождении без изменения состава
   тестов — разбор (не подгонка).
10. **Телеметрия/бюджеты:** длительность интеграционной серии может
    измениться в пределах базы (4,73 мин) за счёт stop-теста вместо
    restart-теста и 6 быстрых HTTP-тестов `ApiSectionsTests`; бюджетов не
    добавляем, фазы > 60 с логируются фикстурами; при превышении 5 мин —
    онлайн-анализ по TESTS.md §2 без перезапуска.
11. **Замечания первого код-ревью (N1–N3):** N1 — канон
    `arch/etcdnode/07-api.md` §2: у `GET /api/etcd/config` код `200`, без
    `503`; обработчик читает in-memory снапшот и etcd не запрашивает. N3 —
    комментарии `EffectiveConfig.cs`/`EffectiveConfigTests.cs`: ссылка
    `07-api.md §2` вместо `§1`. Закрыты точечными правками документации/
    комментариев без изменения поведения; поведение и тесты не менялись,
    гейты §6 от `c723600` остаются в силе (Release-сборка после правок —
    см. журнал `/tmp/datacluster-stage4-impl-6.log`). N2 — описание
    ожидаемого формата вывода `dotnet test` в задаче 5 и §6 пп. 5, 7, 10
    исправлено на фактический компактный формат.

## 8. Открытые вопросы

Нет. Все решения этапа 4 выводятся из спеки §4/§7 и канона `arch/etcdnode/**`;
три неточности/недосказанности канона закрываются задачей 0 (spec-first) в
соответствии с уже зафиксированными `h-node-stop.md` §1/§4, `09-api-sections.md`
§2 и исправляемым §7, `10-etcd-auth.md` §5 и `07-api.md` §2. Если ревью
плана не согласится с
трактовкой какого-либо из трёх уточнений задачи 0 — это вопрос к лиду до
кода, но реализация задач 1–4 от этих формулировок не зависит (кроме
тестовых ожиданий 404/202/403).

## 9. Передача этапам 5–7

- **Этап 5 (Discovery):** middleware уже открывает без серта только метод
  `GET` точного пути `/api/discovery/nodes` (допустим завершающий `/`);
  не-GET без серта → 401; этапу 5 достаточно добавить маршрут
  `GET /api/discovery/nodes` (обработчик, агрегация `/etcd/api/*`, 200/503) —
  менять `EtcdNodeApiAuthMiddleware` не потребуется; `ApiSectionsTests`
  (ожидает 404 на `/api/discovery/nodes` в этапе 4) на этапе 5 обновляется
  на 200/503 вместе с новым покрытием §6.2.
- **Этап 6 (операции панели):** секция `/api/admin-panel/*` уже разрешает CN
  `adminpanel` (и запрещает `etcdnode`/чужим); этапу 6 нужно добавить
  маршруты `GET/PUT /api/admin-panel/config`, `POST /api/admin-panel/keys`,
  `GET /api/admin-panel/cluster/{members,alarms,maintenance}` (с
  redaction/префиксами — `07` §2, `09` §5), не меняя middleware.
  `ApiSectionsTests.AdminPanelCert_AdminPanelSection_404NoOps_EtcdSection_403`
  на этапе 6 обновляется (404 → 200/503 для `GET /api/admin-panel/config`).
- **Этап 7 (политика контейнеров и серт):** этап 4 оставил
  `RestartPolicy:"unless-stopped"` у managed-контейнеров и `SupervisordShutdown`
  удалённым; этап 7 убирает docker-политику перезапуска у контейнеров
  EtcdNode и передаёт клиентский серт панели через env (e-services), не
  меняя `POST /api/etcd/stop`, `NodeStopProcess`, `IContainerSelfStop` и
  секционную авторизацию.
- **Этапы 8–13:** StartupPanel/AdminPanel используют `POST /api/etcd/password`
  (бутстрап seed по временному CA — не менялся), `/api/admin-panel/*`
  (этап 6), discovery (этап 5); харнесс этапа 12 и приёмка этапа 13
  опираются на фикстуры этапа 3 и секционную модель этапа 4.
