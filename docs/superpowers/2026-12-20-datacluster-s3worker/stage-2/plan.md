# План этапа 2: EtcdNode — общая координация воркеров

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Реализовать в EtcdNode общий механизм координации воркеров по канону этапа 1: пороги живости, отметки живости типа `etcdnode` (лидером из lease-ключей), чтение и хранение отметок, вывод статусов `ACTIVE`/`STALE`/`UNREACHABLE` и наблюдаемого лидера, операцию `GET /api/admin-panel/workers/{type}`.

**Architecture:** Новый код выносится в `src/DataCluster.EtcdNode.Core/Workers/**` (ключи, модель отметки, чистые правила статуса/лидерства, store на `IEtcdGateway`) и `src/DataCluster.EtcdNode.App/**` (процесс J в лидерском тике, обработчик и маршрут панельной операции). Существующие файлы правятся точечно: конфигурация порогов, регистрация DI, фаза `LeaderTick`, маршрут `ApiModule`, метрика.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), ASP.NET Core minimal API, mTLS по CN, `IEtcdGateway`, `TimeProvider`, xUnit + FluentAssertions, Docker/testcontainers.

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§5, §7, §8 этап 2); канон-источник: `arch/etcdnode/**` (этап 1 принят и влит).

## Global Constraints

- Рабочий контур: `.worktrees/feat-s3worker-stage-2`, ветка `feat-s3worker-stage-2`, база `643d388` (fast-forward с `feat-s3worker`; спеку §3.1–§3.3 добавлена операция `POST /api/s3worker/settings/delete` этапа 5, §5.4/§8 п. 4 — сертификат на каждый контейнер; координационная часть §3.2/§4.4/§8 п. 2 не изменена). Все файлы и команды — только в этом worktree; worktrees `feat-s3worker` и `main` не трогать.
- Весь канон `arch/etcdnode/**` этапа 1 фиксирован и этапом 2 не редактируется; файлы канона, описывающие сертификаты (`00-etcd-contract.md` §1, `07-api.md` §2, `09-api-sections.md` §5, `11-workers.md` §5, `processes/k-worker-server-cert.md`, `processes/enums.md` §13), закреплены за этапом 4.
- Задачи этапа 2 реализуют ТОЛЬКО §8 п. 2 спеки: отметки живости, наблюдение гонки за лидерство, статус по давности отметки, операция выдачи адресов и статуса по типу. Задачи этапов 3–7 в план не входят.
- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами; тесты только с `--no-build`; env-префикс при самой команде (не `export`).
- Полная зачистка контейнеров/томов/сетей после КАЖДОЙ серии, own-only по GUID; чужой живой контур (`startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, сети `datacluster-contour`, `startup-panel_default`) не трогать.
- Без скипов, без изменения таймаутов/бюджетов, телеметрия прогонов обязательна; обход недоступных ресурсов — только через `/tmp` без правок репозитория и без подмены результата.

## Чек-лист разделов плана

- [x] Сверка канона `arch/etcdnode/**` со спекой (канон этапа 2 не меняет)
- [x] Таблица «спека → задача»
- [x] Карта файлов: создаёт / правит / не трогает / минимальные правки с пересечениями
- [x] Порядок исполнения, последовательность и параллельность, границы по файлам
- [x] Задачи 1–7 (цель, шаги с TDD-фазами, файлы, команды, критерии готовности, риски, откат)
- [x] Гейты и тесты

## 1. Сверка канона `arch/etcdnode/**` со спекой

Сверены по полному тексту: `arch/etcdnode/00-etcd-contract.md` (§1, §2, §5, §6.2), `07-api.md` (§1–§4), `09-api-sections.md` (§1–§2, §6), `11-workers.md` (§2, §4), `12-worker-coordination.md` (§1–§3), `processes/enums.md` (§9, §10, §12), `processes/j-worker-coordination.md` (§1–§4), `processes/i-worker-reconcile.md` (§1), `08-operability.md` (§1, §4, §5), `01-agent.md` (§3, §4), `README.md` (§2, §4, §5).

**Итог сверки:** этап 1 полностью фиксирует контракт этапа 2; расхождений со спекой §4.4, §3.2 и внутренних противоречий, блокирующих реализацию, нет. Пороги `activeSec`/`unreachableSec` (дефолты 30/90, инвариант `0 < activeSec < unreachableSec`), ключ `/workers/coordination/<type>/heartbeats/<instance>`, правило наблюдаемого лидера, статусы `ACTIVE`/`STALE`/`UNREACHABLE`, формат и коды `GET /api/admin-panel/workers/{type}`, метрика `admin-get-workers` — все зафиксированы в каноне; код на базовом коммите `643d388` их ещё не реализует (это и есть содержание этапа 2).

Спека на коммите `643d388` изменила контракт серверных сертов воркеров (§3.1–§3.3, §5.4, §8 п. 4: серт выпускается для каждого контейнера воркера отдельно) и добавила `POST /api/s3worker/settings/delete` (§3.3, §8 п. 5). Координационная часть (§8 п. 2, §3.2 `GET /api/admin-panel/workers/{type}`, §4.4) не изменилась; файлы канона `arch/etcdnode/07-api.md` и `00-etcd-contract.md` закреплены за этапами 4–5, поэтому этап 2 не вносит правок ни в них, ни в весь `arch/etcdnode/**`. В коде этапа 2 валидация `address` отметки (`WorkerHeartbeat.TryParse`, Task 1) опирается на правило абсолютного `https`-URL с хостом из `07-api.md` §3 и `00-etcd-contract.md` §1, не меняя канон.

## 2. Таблица «спека → задача»

| Пункт спеки / канона | Требование этапа 2 | Задача |
|---|---|---|
| §8 п. 2: «общая координация воркеров» | Общий механизм координации в EtcdNode по канону этапа 1 | Tasks 1–7 |
| §4.4 п. 1, `00` §1, `12` §1, `J` §1 | Координационное пространство `/workers/coordination/<type>/heartbeats/<instance>`, формат и семантика полей `unix`/`updated_unix`, обычный ключ без lease | Task 1 |
| §4.4 п. 1, `12` §1, `J` §1, `08` §1/§5 | Отметки живости: чтение/запись отметок; формирование отметок типа `etcdnode` лидером из `/etcd/instances/<id>` и `/etcd/api/<id>` (`address` = `url`, `leader_claim` = держатель `/etcd/leader`, `unix` = момент наблюдения, `updated_unix` = момент записи) | Task 1 (store), Task 3 (процесс J), Task 5 (подключение к лидерскому тику) |
| §4.4 п. 2–3, `00` §5, `08` §5 | Пороги `activeSec`/`unreachableSec`, дефолты 30/90, env-фоллбек, bootstrap-запись seed, live-обновление с валидацией `0 < activeSec < unreachableSec` | Task 2 |
| §4.4 таблица статусов, `enums` §10, `12` §2, `J` §2–§3 | Статус по давности отметки `ACTIVE`/`STALE`/`UNREACHABLE` (`now - unix`), `address` из отметки, `last_seen_unix` = `unix`, `items` по `instance` (`Ordinal`) | Task 1 (чистые правила), Task 4 (ответ) |
| §4.4 п. 2, `12` §3, `11` §2 (`GetAddressAndStatusAsync`), `enums` §12 | Наблюдение гонки за лидерство: `leader=true` у одного `ACTIVE` с `leader_claim=true` (мин. `unix`, затем мин. `instance` `Ordinal`), без привязки к `/etcd/leader` для статуса и адреса | Task 1 (правило), Task 4 (выдача), Task 6 (живой контур) |
| §3.2, `07` §2, `09` §2/§6, `08` §4 | `GET /api/admin-panel/workers/{type}`: 200 `{"items":[...]}`, 404 неизвестный тип, 503 отказ etcd; CN `adminpanel`, метрика `admin-get-workers` | Task 4 |
| §7, `08` §1/§4 | Подключение процесса J в лидерский `ReconcileLoop` под `/etcd/leader` с cancellation-гвардом; DI; телеметрия | Task 5, Task 6 |
| §7, `AGENTS.md`, `TESTS.md`, `README.md:33-57` | Юнит- и интеграционные тесты, гейты из трёх серий, зачистка, телеметрия, без скипов | Tasks 1–4, 6, 7 |

Границы этапа 2 (задач вне этапа нет): `PUT /api/admin-panel/workers/{type}/count`, реестр имплементеров, выравнивание по тику (этап 3); серверные серты воркеров (этап 4); секция `/api/s3worker/*` и приём `POST /api/s3worker/heartbeat` (этап 5; этап 2 создаёт общий store, которым тот обработчик воспользуется); имплементер `s3worker` (этап 6); канон и код S3Worker (этапы 7–11); AdminPanel (этапы 12–13); живой контур с S3 (этапы 14–15).

## 3. Карта файлов

### 3.1. Создаёт этап 2 (новые файлы)

| Файл | Задача | Ответственность |
|---|---|---|
| `src/DataCluster.EtcdNode.Core/Workers/WorkerCoordinationKeys.cs` | Task 1 | Префикс `/workers/coordination/`, построение/разбор ключа отметки, реестр известных типов (`processes/enums.md` §9) |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerHeartbeat.cs` | Task 1 | Модель отметки `{"address","leader_claim","unix","updated_unix"}`, толерантный парс и сериализация |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerStatus.cs` | Task 1 | Чистые правила `ACTIVE`/`STALE`/`UNREACHABLE`, наблюдаемый лидер по `12-worker-coordination.md` §3, `WorkerAddressStatusItem` |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerCoordinationStore.cs` | Task 1 | Чтение/запись отметок через `IEtcdGateway`, без кэша, обычный ключ без lease |
| `src/DataCluster.EtcdNode.App/Loops/WorkerCoordinationProcess.cs` | Task 3 | Процесс J: формирование и запись отметок типа `etcdnode` лидером из `/etcd/instances/<id>`, `/etcd/api/<id>`, `/etcd/leader` |
| `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelWorkersHandler.cs` | Task 4 | Обработчик `GET /api/admin-panel/workers/{type}`: валидация типа, чтение, вывод статуса/лидерства, сортировка |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerCoordinationKeysTests.cs` | Task 1 | Тесты ключей и реестра типов |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerHeartbeatTests.cs` | Task 1 | Тесты парсинга/сериализации отметки |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerStatusDerivationTests.cs` | Task 1 | Границы статусов, правило наблюдаемого лидера, сортировка |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerCoordinationStoreTests.cs` | Task 1 | Тесты чтения/записи через `FakeEtcdGateway`, отказы etcd, толерантность к битым записям |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerCoordinationProcessTests.cs` | Task 3 | Тесты формирования отметок `etcdnode`, `unix`/`updated_unix`, `leader_claim`, отказов |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerLivenessSettingsTests.cs` | Task 2 | Тесты порогов `activeSec`/`unreachableSec`: дефолты, env, merge, fail-fast, live-отказ |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelWorkersHandlerTests.cs` | Task 4 | Тесты обработчика: 404/503, структура `items`, границы давности, `leader` |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelWorkersRouteTests.cs` | Task 4 | Тесты маршрута на Kestrel-хосте + метрика `admin-get-workers` |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickCoordinationTests.cs` | Task 5 | Тесты порядка и cancellation-гварда фазы координации |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs` | Task 6 | Живой контур: mTLS CN `adminpanel`, etcd, отметки `etcdnode` от процесса J, выдача статусов/адресов |

### 3.2. Минимальные правки существующих файлов (пересечения с этапами)

| Файл | Задача | Объём правки | Обоснование и пересечение |
|---|---|---|---|
| `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs` | Task 2 | +2 константы (`WorkersActiveSec`, `WorkersUnreachableSec`) | Имена ключей из `00-etcd-contract.md` §5. **Пересечение по файлу (не по строкам) с этапами 3, 6** — общий реестр ключей `/settings/**` |
| `src/DataCluster.EtcdNode.Core/Etcd/SettingsValidation.cs` | Task 2 | +1 предикат `WorkerLiveness` | Инвариант `0 < activeSec < unreachableSec` (`00` §5). **Пересечение по файлу (не по строкам) с этапами 3, 6** |
| `src/DataCluster.EtcdNode.App/Options.cs` | Task 2 | +`WorkerLivenessOptions`, чтение env, `RenderFullEnv`, `Merge`, `Clone`, `BuildSeedSettings` | Env-фоллбек и live-применение порогов (`00` §5, `08` §5). **Пересечение по файлу (не по строкам) с этапами 3, 6** — общий класс опций агента |
| `src/DataCluster.EtcdNode.App/EtcdStartupChecks.cs` | Task 2 | +1 вызов `SettingsValidation.WorkerLiveness` в `EnsureCommon` | Fail-fast старта и live-обновлений через существующий `EtcdNodeSettingsApplier.Apply`. **Пересечение по файлу (не по строкам) с этапами 3, 6** |
| `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | Task 4 | +1 `endpoints.MapGet("/api/admin-panel/workers/{type}", …)` + метрика | Единственная точка регистрации маршрутов API (`07` §2). **Пересечение с этапами 3, 4, 5** (добавление своих маршрутов); существующие строки не переставлять |
| `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` | Task 4 | +`admin-get-workers` в комментарий перечня операций | Счётчик уже универсален, код правки не требует. **Пересечение с этапами 3, 4, 5** (тот же комментарий) |
| `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs` | Task 5 | +1 поле в `LeaderTickPhases` и +1 вызов `RunPhaseAsync("coordination", …)` после `services` | Подключение фазы J под общим клеймом (`08` §1, `J` §1). **Пересечение с этапом 3** (добавление фазы выравнивания I); порядок существующих фаз сохранить |
| `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs` | Task 5 | +1 аргумент в `new LeaderTickPhases(...)` | Передача делегата `coordination.TickAsync`. **Пересечение с этапом 3** (фаза I) |
| `src/DataCluster.EtcdNode.App/Program.cs` | Task 5 | +3 регистрации DI (`WorkerCoordinationStore`, `WorkerCoordinationProcess`, `AdminPanelWorkersHandler`; `TimeProvider` уже зарегистрирован) | Единственная точка композиции агента. **Пересечение с этапами 3, 4, 5, 6**; добавлять только новые строки, не переписывать существующие блоки |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickTests.cs` | Task 5 | +7-й аргумент `_ => Task.FromResult(Result.Success())` после 6-го делегата в 4 вызова `new LeaderTickPhases` (вызовы в строках 20, 52, 83, 110; закрывающие строки 6-го делегата — 34, 67, 94, 120) | Адаптация существующих тестов к новой фазе координации без изменения их проверок и порядка фаз. **Пересечение с этапом 3** (добавление фазы I) |

Итого: 16 новых файлов, 10 точечно правимых (код/тесты). Канон `arch/etcdnode/**` не правится. Новый код по возможности вынесен в новые файлы; правки регистрации сведены к минимуму и перечислены выше с пометкой пересечений — лид принимает решение по ним перед стартом реализации.

### 3.3. Файлы, которые этап 2 НЕ ТРОГАЕТ

- **Канон (этап 1, закреплён):** ВЕСЬ `arch/etcdnode/**` без исключений, включая `00-etcd-contract.md` §1, `07-api.md` §2, `09-api-sections.md` §5, `11-workers.md` §5, `processes/k-worker-server-cert.md`, `processes/enums.md` §13 (закреплены за этапом 4), а также `01-agent.md`, `08-operability.md`, `12-worker-coordination.md`, `README.md`, `processes/enums.md` §9–§12, `processes/i-worker-reconcile.md`, `processes/j-worker-coordination.md`, `processes/a–h`.
- **Спека и черновик этапа 1:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md`, `draft.md`, `stage-1/{plan.md,impl-log.md,review.md}`, `stage-2/lead-log.md`.
- **Правила и общие файлы:** `AGENTS.md`, `README.md`, `src/Directory.Build.props`, `src/Directory.Packages.props`, `src/NuGet.Config`, `src/DataCluster.slnx`, `docker/**`, `deploy/**`, `frontend/**`, `src/DataCluster.Shared.Core/**`, `src/DataCluster.Shared.Docker/**`, `src/DataCluster.Shared.Etcd/**`, `src/DataCluster.Shared.Metrics/**`, `src/DataCluster.Shared.Tls/**`.
- **Компоненты других этапов:** `src/DataCluster.AdminPanel.Api/**`, `src/DataCluster.AdminPanel.Core/**`, `src/DataCluster.AdminPanel.Etcd/**` (этапы 12–13), `src/DataCluster.StartupPanel.*/**`, `src/tests/DataCluster.AdminPanel.*/**`, `src/tests/DataCluster.StartupPanel.*/**`, `src/tests/DataCluster.Shared.*.UnitTests/**` (общие/панель).
- **Файлы EtcdNode, закреплённые за этапами 3–6 и не требующие правок этапу 2:** `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs`, `Api/Operations/{AdminPanelKeysHandler,AdminPanelClusterHandler,AdminPanelKeyPolicy,PutEtcdConfigHandler,DiscoveryHandler,EffectiveConfig,PasswordHandler}.cs`, `Api/{TlsEndpoints,EtcdNodeApiAuthMiddleware,ApiTrustSlot}.cs`, `Loops/{KeepaliveLoop,SnapshotLoop,EtcdAuthGate}.cs`, `EtcdNodeSettingsApplier.cs`, `SettingsPollerHost.cs`, `EtcdNodeOptionsProvider.cs`, `src/DataCluster.EtcdNode.Core/Services/**`, `src/DataCluster.EtcdNode.Core/Tls/**`, `src/DataCluster.EtcdNode.Core/Membership/**`, `src/DataCluster.EtcdNode.Core/Provisioning/**`, `src/DataCluster.EtcdNode.Core/Etcd/{EtcdDomainKeys,EtcdLeaderEndpoint,EtcdLeaderGate,SettingsDocument,SettingsPoller,SettingsStore}.cs`, `src/tests/DataCluster.EtcdNode.UnitTests/App/{AdminPanelRouteTests,AdminPanelKeysHandlerTests,EtcdNodeStartupChecksTests,EtcdNodeEnvRenderTests,SettingsFromEtcdTests}.cs`, `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/{ApiSectionsTests,EtcdNodeApiFactory,TestPki}.cs`, `EtcdNodeEnvironment.cs`.
- **Не создавать в этапе 2** (закреплено за этапами 3–6): обработчики `PUT /api/admin-panel/workers/{type}/count`, серверных сертов (`POST`/`GET .../server-cert`), секции `/api/s3worker/*` (включая `POST /api/s3worker/heartbeat`), имплементеры воркеров `etcdnode`/`s3worker`, их тесты.

## 4. Порядок исполнения и параллельность

```text
Task 1 (Core: ключи/модель/статусы/store) ──> Task 3 (процесс J) ──────┐
                                                                       ├─> Task 5 (DI + LeaderTick) ──> Task 6 (интеграция) ──> Task 7 (гейты)
Task 2 (пороги activeSec/unreachableSec) ────> Task 4 (handler+route) ─┘
```

- **Последовательно:** стартовый набор `{1,2}` → набор `{3,4}` → `5 → 6 → 7`.
- **Параллельно (до 2 задач одновременно, непересекающиеся файлы):** стартовый набор `Task 1 + Task 2`; следующий набор `Task 3 + Task 4`. Task 3 ждёт Task 1 (store/keys), Task 4 ждёт Task 1 и Task 2 (store/status + пороги в опциях).
- **Правило «один файл — один трек»:** множества файлов Task 1–6 попарно не пересекаются; Task 7 не меняет файлы. Внутри этапа тяжёлые прогоны (Release-сборка, `DataCluster.E2ePrepare`, интеграционные серии) идут ПО ОЧЕРЕДИ; лёгкие юнит-тесты допускаются параллельно.
- Завершение задачи = все шаги выполнены, критерии готовности задачи пройдены; ревью задачи и ревью этапа — отдельным агентом по `TASKS.md` §6–7 (на уровень выше корня репозитория), файлы ревью в коммиты не включаются.

## 5. Задачи

### Task 1: Core — ключи, модель отметки, чистые правила статусов/лидерства и store

**Цель:** Создать общий координационный слой ядра по `00-etcd-contract.md` §1, `12-worker-coordination.md` §1–§3, `processes/enums.md` §9–§10, §12 без привязки к лидерству etcd и без кэша.

**Файлы:**
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerCoordinationKeys.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerHeartbeat.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerStatus.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerCoordinationStore.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerCoordinationKeysTests.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerHeartbeatTests.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerStatusDerivationTests.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerCoordinationStoreTests.cs`

**Interfaces:**
- Consumes: `IEtcdGateway`, `Kv`, `Result<T>` (`DataCluster.Shared.Etcd.Client`, `DataCluster.Shared.Core`), `EtcdDomainKeys.LocalEndpoint` (`DataCluster.EtcdNode.Core.Etcd`); `arch/etcdnode/00-etcd-contract.md` §1, `12-worker-coordination.md` §1–§3, `processes/enums.md` §9–§10, §12, `07-api.md` §2–§3.
- Produces (точные сигнатуры для Tasks 3–5):
```csharp
namespace DataCluster.EtcdNode.Core.Workers;

public static class WorkerTypes
{
    public static readonly string[] All = ["etcdnode", "s3worker"];
    public static bool IsKnown(string type)
        => Array.Exists(All, t => string.Equals(t, type, StringComparison.Ordinal));
}

public static class WorkerCoordinationKeys
{
    public const string Prefix = "/workers/coordination/";
    public static string HeartbeatsPrefix(string type) => $"{Prefix}{type}/heartbeats/";
    public static string Heartbeat(string type, string instance) => $"{HeartbeatsPrefix(type)}{instance}";
    public static bool TryParseHeartbeat(string key, out string type, out string instance);
}

public sealed record WorkerHeartbeat(string Address, bool LeaderClaim, long Unix, long UpdatedUnix)
{
    public static WorkerHeartbeat? TryParse(string json);
    public string ToJson(); // {"address":...,"leader_claim":...,"unix":...,"updated_unix":...}
}

public sealed record WorkerAddressStatusItem(
    string Instance, string Address, string Status, bool Leader, long LastSeenUnix);

public static class WorkerStatus
{
    public const string Active = "ACTIVE";
    public const string Stale = "STALE";
    public const string Unreachable = "UNREACHABLE";
    public static string Derive(long ageSec, int activeSec, int unreachableSec);
}

public static class WorkerCoordinationRules
{
    public static IReadOnlyList<WorkerAddressStatusItem> BuildItems(
        IReadOnlyDictionary<string, WorkerHeartbeat> heartbeats,
        long nowUnix, int activeSec, int unreachableSec);
}

public sealed class WorkerCoordinationStore(IEtcdGateway gateway)
{
    public Task<Result<IReadOnlyDictionary<string, WorkerHeartbeat>>> ReadHeartbeatsAsync(
        string type, string endpoint, CancellationToken ct);
    public Task<Result> WriteHeartbeatAsync(
        string type, string instance, WorkerHeartbeat heartbeat, string endpoint, CancellationToken ct);
}
```

- [ ] **Шаг 1 (RED): написать 8 тестов и зафиксировать причину падения**
  - `WorkerStatusDerivationTests` (3 теста):
    1. `Derive_AtAndBetweenThresholds_ReturnsActiveStaleUnreachable`: при `activeSec=30, unreachableSec=90` проверить `Derive(30,30,90) == "ACTIVE"`, `Derive(31,30,90) == "STALE"`, `Derive(90,30,90) == "STALE"`, `Derive(91,30,90) == "UNREACHABLE"` (`enums.md` §10).
    2. `BuildItems_ChoosesOldestActiveLeaderClaim_TieByInstanceOrdinal`: три `ACTIVE` с `leader_claim=true` (`b` unix=100, `a` unix=100, `c` unix=101) и один `STALE` с `leader_claim=true` unix=50 → `leader=true` только у `a`; у остальных `false`; статусы не зависят от `leader`; `last_seen_unix` = `unix` отметки (`12-worker-coordination.md` §3).
    3. `BuildItems_NoActiveClaimants_AllLeadersFalse_AndSortedByInstanceOrdinal`: `ACTIVE` с `leader_claim=false`, `UNREACHABLE` с `leader_claim=true` → у всех `leader=false`, порядок `instance` по `Ordinal`.
  - `WorkerCoordinationKeysTests` (1 тест):
    4. `TryParseHeartbeat_ParsesValidKey_RejectsWrongSegmentsAndEmptyInstance`: `/workers/coordination/s3worker/heartbeats/w1` → `("s3worker","w1")`; `/workers/coordination/s3worker/other/w1`, `/workers/coordination/s3worker/heartbeats/`, `/etcd/api/w1` → `false`.
  - `WorkerHeartbeatTests` (1 тест):
    5. `TryParse_RejectsNonHttpsOrHostlessAddress_AndMissingOrNonPositiveFields`: валидный `{"address":"https://node1:8080","leader_claim":true,"unix":100,"updated_unix":101}` распарсен; `http://node1:8080`, `https://`, `""`, `leader_claim:"true"`, `unix:0`, `updated_unix:-1`, битый JSON → `null`; `ToJson()` содержит все четыре поля.
  - `WorkerCoordinationStoreTests` (3 теста):
    6. `ReadHeartbeats_SortedByKey_SkipsMalformedEntries_WithoutErrors`: `FakeEtcdGateway` с 2 валидными и 1 битой отметкой → словарь из 2 записей, `RangeRequests[0].Prefix == "/workers/coordination/s3worker/heartbeats/"`.
    7. `ReadHeartbeats_GatewayFailure_ReturnsFailed`: `RangeError = new EtcdUnreachableException("etcd down")` → `IsSuccess == false`.
    8. `WriteHeartbeat_WritesPlainKeyWithUpdatedUnix_AndPropagatesFailure`: запись по ключу `/workers/coordination/s3worker/heartbeats/w1`, `FailPutKeys` → `IsSuccess == false`.
  - Команда красной фазы (сборка отдельно от тестов; `--no-build` на красном шаге НЕ запускается, чтобы не прогнать устаревшую сборку):
    `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t1-red.log 2>&1; echo EXIT=$? >> /tmp/stage2-t1-red.log`
  - Ожидаемый результат: `EXIT=1`, `error CS0234: The type or namespace name 'Workers' does not exist in the namespace 'DataCluster.EtcdNode.Core'` и `error CS0246` для `WorkerCoordinationStore` / `WorkerStatus` / `WorkerHeartbeat` — причина: новый namespaces/типы ещё не созданы.

- [ ] **Шаг 2 (GREEN): минимальная реализация четырёх Core-файлов**
  - `WorkerCoordinationKeys`: `TryParseHeartbeat` отрезает `Prefix`, разбивает остаток на ровно 3 сегмента `[type, "heartbeats", instance]`, все сегменты непустые, `type` — `WorkerTypes.IsKnown`.
  - `WorkerHeartbeat.TryParse`: `JsonDocument.Parse` (при `JsonException` → `null`), обязательные `address` (абсолютный `https`-URL с хостом через `Uri.TryCreate(..., UriKind.Absolute)`), `leader_claim` (`ValueKind.True/False`), `unix > 0`, `updated_unix > 0`; `ToJson` — `JsonSerializer.Serialize` с атрибутами `JsonPropertyName` (snake_case).
  - `WorkerStatus.Derive`: `ageSec <= activeSec ? Active : ageSec <= unreachableSec ? Stale : Unreachable`.
  - `WorkerCoordinationRules.BuildItems`: отсортировать `(instance, hb)` по `instance` (`Ordinal`); для каждого вычислить `Derive(nowUnix - hb.Unix, activeSec, unreachableSec)`; выбрать индекс с минимальным `(hb.Unix, instance)` среди `status == Active && hb.LeaderClaim`; установить `Leader=true` только ему; вернуть `WorkerAddressStatusItem` с `Address = hb.Address`, `LastSeenUnix = hb.Unix`.
  - `WorkerCoordinationStore`: `ReadHeartbeatsAsync` вызывает `gateway.RangeAsync(endpoint, WorkerCoordinationKeys.HeartbeatsPrefix(type), ct)`, при ошибке возвращает `Result<...>.Failed(range.Error!)`, иначе парсит ключ/значение, пропуская невалидные; `WriteHeartbeatAsync` вызывает `gateway.PutAsync(endpoint, WorkerCoordinationKeys.Heartbeat(type, instance), heartbeat.ToJson(), lease: null, ct)` и возвращает `Result` (обычный ключ без lease — `00` §2).

- [ ] **Шаг 3 (GREEN): проверка**
  - Команда сборки: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t1-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage2-t1-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Команда тестов: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~DataCluster.EtcdNode.UnitTests.Workers" > /tmp/stage2-t1-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage2-t1-green-test.log`
  - Ожидаемый результат: `EXIT=0`, `Passed! - Failed: 0, Passed: 8, Skipped: 0, Total: 8`.

**Риски:** тихая пропуск битых отметок скрывает повреждение данных → тест 6 проверяет, что 2 валидные отметки прочитаны, а отказ gateway всё равно даёт `Failed`; неверный порядок `Ordinal` при сравнении `instance` → тесты 2–3 с «a»/«b»/«c». **Откат:** удалить 4 новых Core-файла и 4 тест-файла; существующие файлы этап не меняет.

---

### Task 2: Пороги живости `activeSec` / `unreachableSec` в конфигурации агента

**Цель:** Реализовать чтение, env-фоллбек, bootstrap-запись, fail-fast и live-обновление порогов из `00-etcd-contract.md` §5 и `08-operability.md` §5.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs`
- Modify: `src/DataCluster.EtcdNode.Core/Etcd/SettingsValidation.cs`
- Modify: `src/DataCluster.EtcdNode.App/Options.cs`
- Modify: `src/DataCluster.EtcdNode.App/EtcdStartupChecks.cs` (класс `EtcdNodeStartupChecks`)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerLivenessSettingsTests.cs`

**Interfaces:**
- Consumes: `EtcdNodeOptions`, `EtcdNodeEnv`, `EtcdNodeStartupChecks`, `SettingsDocument`, `EtcdNodeSettingsApplier` (существующие).
- Produces: `SettingsKeys.WorkersActiveSec = "/settings/etcdnode/workers/activeSec"`, `SettingsKeys.WorkersUnreachableSec = "/settings/etcdnode/workers/unreachableSec"`, `SettingsValidation.WorkerLiveness(int,int)`, `EtcdNodeOptions.Workers` (`WorkerLivenessOptions { ActiveSec = 30, UnreachableSec = 90 }`), `EtcdNodeStartupChecks.WorkerLiveness(EtcdNodeOptions)`; имена env `ETCDNODE_WORKERS__ACTIVE_SEC`, `ETCDNODE_WORKERS__UNREACHABLE_SEC`.

- [ ] **Шаг 1 (RED): написать 4 теста и зафиксировать причину падения**
  - `Defaults_Active30Unreachable90_AndEnvOverride`: `EtcdNodeEnv.Load(k => null)` при валидном базовом env → `Workers.ActiveSec == 30`, `Workers.UnreachableSec == 90`; с `ETCDNODE_WORKERS__ACTIVE_SEC=12`, `ETCDNODE_WORKERS__UNREACHABLE_SEC=45` → `12`/`45`.
  - `Merge_AppliesSettingsKeys_AndFallsBackOnInvalidValues`: `SettingsDocument.From([Kv(SettingsKeys.WorkersActiveSec,"5"), Kv(SettingsKeys.WorkersUnreachableSec,"20")])` → `5`/`20`; при `"abc"` → значения базы.
  - `EnsureValid_AndApplier_RejectInvalidLiveness_KeepingPreviousSnapshot`: пары `(0,90)`, `(30,30)`, `(90,30)` → `EnsureValid` бросает `InvalidOperationException`; `EtcdNodeSettingsApplier.Apply` с невалидным документом возвращает `false`, `provider.Current.Workers` не меняется; валидная пара `(10,40)` принимается.
  - `BuildSeedSettings_WritesBothLivenessKeys`: `EtcdNodeEnv.BuildSeedSettings(options)` содержит оба ключа со значениями из Effective-опций (`"30"`, `"90"` по умолчанию).
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t2-red.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-red.log`
  - Ожидаемый результат: `EXIT=1`, `error CS0117: 'SettingsKeys' does not contain a definition for 'WorkersActiveSec'` и `error CS1061: 'EtcdNodeOptions' does not contain a definition for 'Workers'` — причина: поля порогов ещё не добавлены.

- [ ] **Шаг 2 (GREEN): точечные правки четырёх файлов**
  - `SettingsKeys.cs`: `public const string WorkersActiveSec = Prefix + "etcdnode/workers/activeSec";`, `public const string WorkersUnreachableSec = Prefix + "etcdnode/workers/unreachableSec";`.
  - `SettingsValidation.cs`: `public static bool WorkerLiveness(int activeSec, int unreachableSec) => activeSec > 0 && activeSec < unreachableSec;`.
  - `Options.cs`: +(1) `public sealed class WorkerLivenessOptions { public int ActiveSec { get; set; } = 30; public int UnreachableSec { get; set; } = 90; }`; +(2) `public WorkerLivenessOptions Workers { get; set; } = new();` в `EtcdNodeOptions`; +(3) инициализация в `LoadRaw` через `Int(getenv, "ETCDNODE_WORKERS__ACTIVE_SEC", 30)` / `...UNREACHABLE_SEC", 90`; +(4) две строки в `RenderFullEnv`; +(5) `o.Workers.ActiveSec = d.GetInt(S.WorkersActiveSec) ?? o.Workers.ActiveSec;` и то же для `UnreachableSec` в `Merge`; +(6) копирование `Workers` в `Clone`; +(7) две записи в `BuildSeedSettings`.
  - `EtcdStartupChecks.cs`: `public static bool WorkerLiveness(EtcdNodeOptions o) => DataCluster.EtcdNode.Core.Etcd.SettingsValidation.WorkerLiveness(o.Workers.ActiveSec, o.Workers.UnreachableSec);` и в `EnsureCommon` проверка с сообщением `"ETCDNODE_WORKERS__*: invalid worker liveness thresholds (0 < activeSec < unreachableSec)"`.

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t2-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerLivenessSettingsTests" > /tmp/stage2-t2-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 4, Skipped: 0, Total: 4`.
   - Регрессия: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/stage2-t2-regression.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-regression.log` → `EXIT=0`; `grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' /tmp/stage2-t2-regression.log > /tmp/stage2-t2-regression-check.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-regression-check.log` → `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`).

**Риски:** добавление двух ключей в `BuildSeedSettings` может задеть тесты с точным подсчётом ключей — проверено чтением `src/tests/DataCluster.EtcdNode.UnitTests/EtcdNodeEnvTests.cs:205-294` и `SeedBootstrapProcessTests.cs`: точного подсчёта всех ключей `/settings/**` нет, проверяется только подсчёт 5 ключей декларации `adminpanel`; при неожиданном фейле вне области задачи фиксировать сведения и не чинить чужой тест в этом проходе. **Откат:** `git checkout --` четырёх изменённых файлов, удалить тест-файл.

---

### Task 3: Процесс J — формирование отметок живости типа `etcdnode` лидером

**Цель:** Реализовать формирование/запись координационных отметок `etcdnode` из lease-ключей по `processes/j-worker-coordination.md` §1, `12-worker-coordination.md` §1, `08-operability.md` §1.

**Файлы:**
- Create: `src/DataCluster.EtcdNode.App/Loops/WorkerCoordinationProcess.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerCoordinationProcessTests.cs`

**Interfaces:**
- Consumes: `WorkerCoordinationStore`, `WorkerHeartbeat` (Task 1), `IEtcdGateway`, `EtcdDomainKeys` (`LocalEndpoint`, `InstancesPrefix`, `ApiPrefix`, `LeaderKey`), `TimeProvider`.
- Produces: `public sealed class WorkerCoordinationProcess(IEtcdGateway gateway, WorkerCoordinationStore store, TimeProvider time, ILogger<WorkerCoordinationProcess> logger)` с `public Task<Result> TickAsync(CancellationToken ct)` — вызывается в Task 5 из `ReconcileLoop` под `/etcd/leader`.

- [ ] **Шаг 1 (RED): написать 4 теста и зафиксировать причину падения**
  - `Tick_FormsEtcdnodeHeartbeats_FromLeaseKeys_WithUrlLeaderClaimAndUnix`: `FakeTimeProvider(new DateTimeOffset(2026,12,26,0,0,0,TimeSpan.Zero))` (`unix=1798243200`); в store: `/etcd/instances/node1` = `"node1"`, `/etcd/api/node1` = `{"url":"https://node1:8080","instance":"node1","since_unix":10}`, `/etcd/leader` = `{"instance":"node1","since_unix":10}` → после `TickAsync` ключ `/workers/coordination/etcdnode/heartbeats/node1` содержит `address="https://node1:8080"`, `leader_claim=true`, `unix=1798243200`, `updated_unix=1798243200`.
  - `Tick_SecondInstanceHasLeaderClaimFalse_AndApiWithoutLiveInstanceIgnored`: добавить `/etcd/api/node2` без `/etcd/instances/node2` и живой `node3` → записаны отметки только `node1` (leader) и `node3` (`leader_claim=false`).
  - `Tick_UpdatedUnixIsWriteTime_NotObservationTime`: локальный в тесте декоратор `IEtcdGateway` при `PutAsync` отметки сдвигает `FakeTimeProvider` на 3 с → `unix = T`, `updated_unix = T + 3` (`00-etcd-contract.md` §1 семантика полей, `J` §1).
  - `Tick_RangeFailure_ReturnsFailed_AndWritesNoHeartbeats`: `RangeError` → `IsSuccess == false`, в `Store` нет ключей `/workers/coordination/etcdnode/heartbeats/`.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t3-red.log 2>&1; echo EXIT=$? >> /tmp/stage2-t3-red.log`
  - Ожидаемый результат: `EXIT=1`, `error CS0246: The type or namespace name 'WorkerCoordinationProcess' could not be found` — причина: класс процесса J ещё не создан.

- [ ] **Шаг 2 (GREEN): минимальная реализация `WorkerCoordinationProcess`**
  - `var observedUnix = time.GetUtcNow().ToUnixTimeSeconds();`
  - Читать `RangeAsync(EtcdDomainKeys.LocalEndpoint, EtcdDomainKeys.InstancesPrefix, ct)`, `RangeAsync(..., EtcdDomainKeys.ApiPrefix, ct)`, `GetAsync(..., EtcdDomainKeys.LeaderKey, ct)`; любой отказ → `Result.Failed(error)`.
  - Из `/etcd/leader` распарсить JSON-поле `instance` из формата `{"instance","since_unix","phase"?}` через `JsonDocument` либо собственный внутренний record процесса J (к приватным типам `ClaimStore` не обращаться); при битом JSON/отсутствии поля `leaderInstance = null`.
  - Для каждого `/etcd/api/<id>`: распарсить `{"url","instance","since_unix","cert_thumbprint"?}`; `instance` = поле `instance`, при отсутствии — последний сегмент ключа; проверить наличие `/etcd/instances/<instance>` в прочитанном range; проверить `url` как абсолютный `https`-URL с хостом; для каждой пары вызвать `store.WriteHeartbeatAsync("etcdnode", instance, new WorkerHeartbeat(url, string.Equals(leaderInstance, instance, StringComparison.Ordinal), observedUnix, time.GetUtcNow().ToUnixTimeSeconds()), EtcdDomainKeys.LocalEndpoint, ct)`; при отказе записи вернуть `Result.Failed(error)` (лог без секретов: тип, экземпляр, причина).
  - Новых ключей/клеймов в etcd не вводить; удаления отметок не выполнять (`J` §4).

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t3-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage2-t3-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerCoordinationProcessTests" > /tmp/stage2-t3-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage2-t3-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 4, Skipped: 0, Total: 4`.

**Риски:** в `/etcd/leader` отсутствует `instance` (устарый формат) → `leader_claim=false` у всех, статусы затронуты не будут; при ошибке чтения одного `/etcd/api/<id>` запись по остальным продолжается, битые записи пропускаются. **Откат:** удалить 2 новых файла.

---

### Task 4: Операция `GET /api/admin-panel/workers/{type}` и метрика

**Цель:** Выдать панели адреса, статусы и наблюдаемого лидера по типу воркера через существующую mTLS-секцию CN `adminpanel` (`07-api.md` §2, `09-api-sections.md` §2, `08-operability.md` §4, `J` §3).

**Файлы:**
- Create: `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelWorkersHandler.cs`
- Modify: `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
- Modify: `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` (комментарий перечня операций)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelWorkersHandlerTests.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelWorkersRouteTests.cs`

**Interfaces:**
- Consumes: `WorkerCoordinationStore`, `WorkerTypes`, `WorkerCoordinationRules`, `WorkerAddressStatusItem` (Task 1), `EtcdNodeOptionsProvider`, `EtcdApiMetrics`, `TimeProvider`, `EtcdDomainKeys.LocalEndpoint`; пороги `options.Current.Workers` (Task 2).
- Produces: `public sealed class AdminPanelWorkersHandler(WorkerCoordinationStore store, EtcdNodeOptionsProvider options, TimeProvider time)` с `Task<Result<AdminPanelWorkersResponse>> HandleAsync(string type, CancellationToken ct)`; `public sealed record AdminPanelWorkersResponse(IReadOnlyList<WorkerAddressStatusItem> Items)`; `public sealed class UnknownWorkerTypeException(string type) : Exception(...)`; маршрут `GET /api/admin-panel/workers/{type}` с метрикой `admin-get-workers`.

- [ ] **Шаг 1 (RED): написать 7 тестов и зафиксировать причину падения**
  - `AdminPanelWorkersHandlerTests` (4 теста):
    1. `Handle_UnknownType_ReturnsUnknownWorkerTypeException_WithoutReadingEtcd`: `type="unknown"` → `IsSuccess == false`, `Error is UnknownWorkerTypeException`, `fake.RangeCalls == 0`.
    2. `Handle_EmptyStore_ReturnsEmptyItems`: `type="s3worker"`, пустой `Store` → `Items` пуст, `RangeRequests[0].Prefix == "/workers/coordination/s3worker/heartbeats/"`.
    3. `Handle_DerivesStatusesLeaderAndSorting_WithLiveThresholds`: `options.Current.Workers = new WorkerLivenessOptions { ActiveSec = 30, UnreachableSec = 90 }`, `time = FakeTimeProvider(T)`; засеять 4 отметки (`b` unix=T-10 claim=true, `a` unix=T-20 claim=true, `c` unix=T-50 claim=true, `d` unix=T-100 claim=true) → `a` = `ACTIVE`+`leader=true`, `b` = `ACTIVE`+`leader=false`, `c` = `STALE`+`leader=false`, `d` = `UNREACHABLE`+`leader=false`; `address` = из отметки, `last_seen_unix` = `unix`, порядок `a,b,c,d` (`Ordinal`).
    4. `Handle_EtcdFailure_ReturnsFailed`: `RangeError` → `IsSuccess == false`.
  - `AdminPanelWorkersRouteTests` (3 теста, Kestrel-хост по образцу `AdminPanelRouteTests.cs:153-203`, DI: `EtcdApiMetrics`, `WorkerCoordinationStore`, `AdminPanelWorkersHandler`, `EtcdNodeOptionsProvider`, `TimeProvider.System`, `MeterListener`):
    5. `WorkersGet_200_ItemsAndMetric`: засеять валидную отметку `s3worker/w1` с `unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()`; `GET /api/admin-panel/workers/s3worker` → 200, тело содержит `"items"`, `"instance":"w1"`, `"status":"ACTIVE"`, `"last_seen_unix"`, метрика `("admin-get-workers","200")`.
    6. `WorkersGet_UnknownType_404_AndMetric`: `GET /api/admin-panel/workers/unknown` → 404, метрика `("admin-get-workers","404")`.
    7. `WorkersGet_GatewayFailure_503_AndMetric`: `RangeError` → 503, метрика `("admin-get-workers","503")`.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t4-red.log 2>&1; echo EXIT=$? >> /tmp/stage2-t4-red.log`
  - Ожидаемый результат: `EXIT=1`, `error CS0246: The type or namespace name 'AdminPanelWorkersHandler' could not be found` — причина: обработчик ещё не добавлен.

- [ ] **Шаг 2 (GREEN): минимальная реализация**
  - `AdminPanelWorkersHandler.HandleAsync`:
    - `if (!WorkerTypes.IsKnown(type)) return Result<AdminPanelWorkersResponse>.Failed(new UnknownWorkerTypeException(type));`
    - `var read = await store.ReadHeartbeatsAsync(type, EtcdDomainKeys.LocalEndpoint, ct); if (!read.IsSuccess) return Result<...>.Failed(read.Error!);`
    - `var now = time.GetUtcNow().ToUnixTimeSeconds(); var w = options.Current.Workers;`
    - `var items = WorkerCoordinationRules.BuildItems(read.Value, now, w.ActiveSec, w.UnreachableSec);`
    - `return Result<...>.Success(new AdminPanelWorkersResponse(items));`
  - `ApiModule.cs`: добавить `endpoints.MapGet("/api/admin-panel/workers/{type}", async (string type, AdminPanelWorkersHandler handler, CancellationToken ct) => { var result = await handler.HandleAsync(type, ct); var response = result.IsSuccess ? Results.Ok(result.Value) : result.Error is UnknownWorkerTypeException ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown worker type", detail: result.Error.Message) : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Etcd unavailable", detail: result.Error!.Message); metrics.Track("admin-get-workers", GetStatusCode(response)); return response; });` перед `MapPost("/api/etcd/stop", ...)`.
  - `EtcdApiMetrics.cs`: добавить `admin-get-workers` в комментарий перечня `operation` (строка 12). Код счётчика не менять.

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t4-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage2-t4-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~AdminPanelWorkers" > /tmp/stage2-t4-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage2-t4-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 7, Skipped: 0, Total: 7`.

**Риски:** существующий `AdminPanelRouteTests` не регистрирует `AdminPanelWorkersHandler` в DI, но минимальные API резолвят обработчик только при запросе к новому маршруту → регрессии нет (проверяется полным прогоном юнитов); сериализация `Status` строкой `ACTIVE|STALE|UNREACHABLE` обеспечивается константами `WorkerStatus`, а не enum-именами C#. **Откат:** `git checkout --` `ApiModule.cs`, `EtcdApiMetrics.cs`; удалить 3 новых файла.

---

### Task 5: Подключение процесса J и DI к лидерскому тику

**Цель:** Включить формирование отметок `etcdnode` в лидерский `ReconcileLoop` под `/etcd/leader` с cancellation-гвардом и зарегистрировать сервисы координации (`01-agent.md` §4, `08-operability.md` §1, `J` §1).

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs`
- Modify: `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`
- Modify: `src/DataCluster.EtcdNode.App/Program.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickTests.cs` (вызовы `new LeaderTickPhases` в строках 20, 52, 83, 110; 7-й аргумент `_ => Task.FromResult(Result.Success())` добавлять ПОСЛЕ 6-го делегата, закрывающие строки 34, 67, 94, 120)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickCoordinationTests.cs`

**Interfaces:**
- Consumes: `WorkerCoordinationProcess` (Task 3), `WorkerCoordinationStore` (Task 1), `AdminPanelWorkersHandler` (Task 4), `IEtcdGateway`, `TimeProvider`, `EtcdNodeOptionsProvider` (уже в DI `Program.cs:86-87`).
- Produces: фаза `"coordination"` в `LeaderTickPhases`; зарегистрированные синглтоны `WorkerCoordinationStore`, `WorkerCoordinationProcess`, `AdminPanelWorkersHandler`.

- [ ] **Шаг 1 (RED): написать 2 теста и зафиксировать причину падения**
  - `LeaderTick_CallsCoordinationPhaseLast_AndAccumulatesItsError`: собрать `LeaderTickPhases` с 7-м делегатом `Coordination`, в делегатах фиксировать порядок вызовов в `List<string>`; `Coordination` возвращает `Result.Failed(new ApplicationException("coordination failed"))` → порядок `"facts","membership","supervisor","password","api-tls","services","coordination"`, `RunAsync` вернул `IsSuccess == false`.
  - `LeaderTick_CancelledInServices_DoesNotCallCoordination`: делегат `Services` отменяет `CancellationTokenSource` и возвращает `Result.Success()` → `RunAsync` бросает `OperationCanceledException`, `Coordination` не вызывался.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t5-red.log 2>&1; echo EXIT=$? >> /tmp/stage2-t5-red.log`
  - Ожидаемый результат: `EXIT=1`, `error CS7036: There is no argument given that corresponds to the required parameter 'Coordination' of 'LeaderTickPhases.LeaderTickPhases(...)'` — причина: фаза координации ещё не объявлена.

- [ ] **Шаг 2 (GREEN): точечная интеграция**
  - `LeaderTick.cs`: в `LeaderTickPhases` добавить `Func<CancellationToken, Task<Result>> Coordination` после `Services`; в `RunAsync` после `await RunPhaseAsync("services", phases.Services, ct, errors);` добавить `ThrowIfCancellation(ct); await RunPhaseAsync("coordination", phases.Coordination, ct, errors); ThrowIfCancellation(ct);`.
  - `ReconcileLoop.cs`: добавить параметр конструктора `WorkerCoordinationProcess coordination` (после `ManagedServiceProcess services`) и 7-й аргумент `coordination.TickAsync` в `new LeaderTickPhases(...)`.
  - `Program.cs` (+3 регистрации DI в блоке после `ManagedServiceProcess`, до `NodeStopProcess`): `builder.Services.AddSingleton<WorkerCoordinationStore>();`, `builder.Services.AddSingleton(sp => new WorkerCoordinationProcess(sp.GetRequiredService<IEtcdGateway>(), sp.GetRequiredService<WorkerCoordinationStore>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerCoordinationProcess>()));`, `builder.Services.AddSingleton(sp => new AdminPanelWorkersHandler(sp.GetRequiredService<WorkerCoordinationStore>(), sp.GetRequiredService<EtcdNodeOptionsProvider>(), sp.GetRequiredService<TimeProvider>()));`.
  - `LeaderTickTests.cs`: в каждом из четырёх `new LeaderTickPhases(...)` (вызовы в строках 20, 52, 83, 110) добавить 7-й аргумент `_ => Task.FromResult(Result.Success())` ПОСЛЕ 6-го делегата (закрывающие строки 34, 67, 94, 120), не меняя порядок фаз и существующие проверки.
  - Порядок существующих фаз и строк регистрации не менять (пересечение с этапом 3 файлов `LeaderTick.cs`, `ReconcileLoop.cs`, `Program.cs`).

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t5-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage2-t5-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~LeaderTickCoordinationTests" > /tmp/stage2-t5-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage2-t5-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 2, Skipped: 0, Total: 2`.
   - Регрессия: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/stage2-t5-regression.log 2>&1; echo EXIT=$? >> /tmp/stage2-t5-regression.log` → `EXIT=0`; `grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' /tmp/stage2-t5-regression.log > /tmp/stage2-t5-regression-check.log 2>&1; echo EXIT=$? >> /tmp/stage2-t5-regression-check.log` → `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`).

**Риски:** accumulate-логика `LeaderTick` при отказе координации помечает тик неуспешным, но не прерывает последующие фазы (coord — последняя фаза) → тест 1 проверяет накопление ошибки без потери уже выполненных фаз; потеря `/etcd/leader` прерывает фазу до записи через `leaderLease` в `ReconcileLoop` → тест 2 проверяет cancellation-гвард. **Откат:** `git checkout --` четырёх изменённых файлов, удалить тест-файл.

---

### Task 6: Интеграционные тесты на живом контуре EtcdNode (проверочная задача)

**Цель:** Подтвердить на реальных контейнерах `datacluster/etcdnode:dev` и etcd с auth: формирование отметок `etcdnode` процессом J, выдачу адресов/статусов/лидерства по mTLS CN `adminpanel`, коды 404/403/401, полную own-only чистку.

**Файлы:**
- Create: `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs`

**Interfaces:**
- Consumes: `EtcdNodeEnvironment` (`[Collection(EtcdNodeCollection.Name)]`, `env.CreateApiClientWithCert`, `env.Gateway`, `env.Endpoint`, `env.ApiCaPem/ApiCaKeyPem`), `TestPki.IssueCertificate`, `EtcdDomainKeys`, `WorkerCoordinationKeys`, `WorkerHeartbeat`, `WorkerStatus`. На Live-контуре три узла `node1/node2/node3`, пороги по умолчанию `activeSec=30`, `unreachableSec=90`.

- [ ] **Шаг 1 (GREEN/verify): написать 3 теста на собранном контуре Tasks 1–5**
  - RED-фаза не применяется: Task 6 исполняется после Tasks 1–5, когда `WorkerCoordinationKeys`, `WorkerHeartbeat`, `WorkerStatus` и процесс J уже реализованы и подключены; ожидать `CS0246` на этом шаге невозможно. Проверка новым тестом строится на свежем Release-образе в Шаге 2.
  - `AdminPanelCert_GetWorkersEtcdnode_200_FromProcessJ`: клиент с CN `adminpanel` (`TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "adminpanel")`); короткий поллинг (шаг 1 с, бюджет ≤ 30 с, без фиксированного ожидания) до 200 с 3 элементами; ассерты: `items` отсортированы по `instance` (`Ordinal`), у всех `status == "ACTIVE"`, `address` — абсолютный `https`-URL с хостом (`https://<node>:8080`), ровно один `leader == true`, `last_seen_unix > 0`; дополнительно прочитать напрямую из etcd через `env.Gateway` ключи `/workers/coordination/etcdnode/heartbeats/<node>` и проверить `address`, `leader_claim`, `unix`, `updated_unix` (`00` §1, `J` §1).
  - `AdminPanelCert_GetWorkersS3Worker_200_StatusesAndObservedLeader`: записать через `env.Gateway.PutAsync` 4 own-only отметки `/workers/coordination/s3worker/heartbeats/<guid>-{a,b,c,d}` с `unix = now-5` (`a`, `leader_claim=true`), `now-20` (`b`, `leader_claim=true`), `now-50` (`c`, `leader_claim=true`), `now-100` (`d`, `leader_claim=true`) и адресами `https://<id>:8080`; GET → `a` ACTIVE+`leader=false`, `b` ACTIVE+`leader=true` (мин. `unix` среди ACTIVE claimants), `c` STALE+`leader=false`, `d` UNREACHABLE+`leader=false`; `address` и `last_seen_unix` из отметок; в `finally` удалить только свой префикс `/workers/coordination/s3worker/heartbeats/<guid>-` и ассерт чистоты (своих ключей не осталось).
  - `UnknownType_404_ForeignCn_403_NoCert_401`: CN `adminpanel` → `/api/admin-panel/workers/unknown` 404; CN `etcdnode` → `/api/admin-panel/workers/etcdnode` 403; без серта → 401 (`09-api-sections.md` §2, §6).
  - Teardown фикстуры own-only и ассерт чистоты контейнеров/томов/сетей выполняются `EtcdNodeEnvironment.DisposeAsync`; при провале сценария контейнеры сохраняются для разбора, логи снимаются ДО удаления.

- [ ] **Шаг 2 (GREEN/verify): прогон на свежем Release-образе**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t6-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage2-t6-green-build.log` → `EXIT=0`.
  - Пересборка образа (обязательна после правок кода агента): `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/stage2-t6-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/stage2-t6-e2eprepare.log` → `EXIT=0`, строка `[PHASE] e2e-prepare: done in ...`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~AdminPanelWorkersEndpointTests" > /tmp/stage2-t6-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage2-t6-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 3, Skipped: 0, Total: 3`.
  - Зачистка после серии по snapshot-методу из раздела 6 (own-only, чужие контейнеры не трогать), лог `/tmp/datacluster-stage2-cleanup-task6.log`, `diff -u <(sort before) <(sort after)` по трём спискам → пустой вывод, `EXIT=0`.

**Риски:** часы тестового процесса и агентов в контейнерах могут расходиться на 1–2 с → пороги в тесте с запасом 5/20/50/100 с относительно `DateTimeOffset.UtcNow.ToUnixTimeSeconds()`, а не точные границы; гонка с появлением `/etcd/leader` после старта контура → поллинг до 30 с вместо фиксированного ожидания; 503 в живом контуре не вызывается остановкой чужого etcd (проверено юнитами Tasks 1 и 4). **Откат:** удалить новый тест-файл; образ `datacluster/etcdnode:dev` пересобирается из кода ветки `feat-s3worker-stage-2` по завершении этапа.

---

### Task 7: Финальные гейты этапа 2

**Цель:** Прогнать полный гейт EtcdNode-кода из трёх серий на свежем Release и зафиксировать телеметрию, без скипов и без изменения бюджетов.

**Файлы:** нет (только логи в `/tmp/datacluster-stage2-*`).

- [ ] **Шаг 1. Release-сборка (отдельная команда)**
  - `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage2-gate-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-gate-build.log`
  - Ожидаемо: `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
- [ ] **Шаг 2. Все 7 юнит-серий (отдельные команды, `--no-build`)**
  - `for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo > "/tmp/datacluster-stage2-unit-$p.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage2-unit-$p.log"; done > /tmp/datacluster-stage2-unit-loop.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-unit-loop.log`
   - Ожидаемо: `EXIT=0` в каждом из 7 логов; в каждом `grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+'` → `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`); суммарно `Passed: 1203` (1178 на базовом коммите + 25 новых тестов Tasks 1–5).
- [ ] **Шаг 3. `DataCluster.E2ePrepare` (отдельная команда)**
  - `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage2-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-e2eprepare.log`
  - Ожидаемо: `EXIT=0`, есть `[PHASE] e2e-prepare: done in … s — tests can be run`; статические фазы с `[PHASE]` и таймингом в `/tmp/datacluster-e2e-static-process-*.log`.
- [ ] **Шаг 4. Интеграционная серия AdminPanel + зачистка**
   - `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage2-int-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-int-adminpanel.log` → `EXIT=0`; `grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+12, Skipped:[[:space:]]+0, Total:[[:space:]]+12' /tmp/datacluster-stage2-int-adminpanel.log > /tmp/datacluster-stage2-int-adminpanel-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-int-adminpanel-check.log` → `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`, `Passed: 12`).
   - Зачистка snapshot-методом (см. раздел 6), лог `/tmp/datacluster-stage2-cleanup-adminpanel.log`; `diff -u <(sort /tmp/datacluster-stage2-before-adminpanel.ids) <(sort /tmp/datacluster-stage2-after-cleanup-adminpanel.ids)`, то же для `.vols` и `.nets` → пустой вывод, `EXIT=0` по всем трём.
- [ ] **Шаг 5. Интеграционная серия EtcdNode + зачистка**
   - `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage2-int-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-int-etcdnode.log` → `EXIT=0`; `grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+99, Skipped:[[:space:]]+0, Total:[[:space:]]+99' /tmp/datacluster-stage2-int-etcdnode.log > /tmp/datacluster-stage2-int-etcdnode-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-int-etcdnode-check.log` → `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`, `Passed: 99` = база 96 + 3 теста Task 6).
   - Зачистка snapshot-методом, лог `/tmp/datacluster-stage2-cleanup-etcdnode.log`; `diff -u` по трём спискам (`before-etcdnode` vs `after-cleanup-etcdnode`) → пустой вывод, `EXIT=0`.
- [ ] **Шаг 6. Итоговая проверка объёма изменений**
  - `git status --porcelain > /tmp/datacluster-stage2-gate-status.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-gate-status.log`
   - Ожидаемо: только файлы из разделов 3.1–3.2 (16 новых + 10 изменённых) и артефакты `docs/.../stage-2/`; `AGENTS.md`, `spec.md`, ВЕСЬ `arch/**`, `memory.md` отсутствуют.

**Риски:** фейл вне области задачи → не чинить в этом проходе, зафиксировать тест/команду/коммит/ошибку/артефакты и доложить лиду; обход недоступного registry/NuGet — только через `/tmp` (`NUGET_HTTP_CACHE_PATH`, временный `NuGet.offline.config`, `-p:NuGetAudit=false`), без правок репозитория и без подмены результата. **Откат:** `git checkout --` по списку 3.2 + удаление файлов 3.1; повторный прогон гейтов после отката.

---

## 6. Гейты и тесты

Точные команды по `README.md:33-57`, `AGENTS.md` (`EtcdNode-код — гейт из трёх серий`), `TESTS.md` §1–§4. Все команды запускаются **только в фоне**, полный вывод пишется в файл (без `tail`/`head`/фильтрации), ожидание ≤ 30 с, env-префикс указывается при самой команде, сборка и тесты — двумя ОТДЕЛЬНЫМИ командами, тесты — только с `--no-build`.

### 6.1. Порядок гейтов и команды

| № | Фаза | Команда (полный лог в файл) | Критерий |
|---|---|---|---|
| 1 | Release-сборка | `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage2-gate-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-gate-build.log` | `EXIT=0`, `0 Warning(s)`, `0 Error(s)` |
| 2 | 7 юнит-серий | `for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo > "/tmp/datacluster-stage2-unit-$p.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage2-unit-$p.log"; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' "/tmp/datacluster-stage2-unit-$p.log" > "/tmp/datacluster-stage2-unit-$p-check.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage2-unit-$p-check.log"; done` | 7 логов, в каждом `EXIT=0` и `grep`-проверка `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`); сумма `Passed: 1203` |
| 3 | E2E-подготовка | `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage2-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-e2eprepare.log` | `EXIT=0`, `[PHASE] e2e-prepare: done in …`, 4 образа готовы, publish на хосте, в образ — только артефакты |
| 4 | Интеграции AdminPanel | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage2-int-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-int-adminpanel.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+12, Skipped:[[:space:]]+0, Total:[[:space:]]+12' /tmp/datacluster-stage2-int-adminpanel.log > /tmp/datacluster-stage2-int-adminpanel-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-int-adminpanel-check.log` | `EXIT=0` и `grep`-проверка `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`, `Passed: 12`) |
| 5 | Интеграции EtcdNode | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage2-int-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-int-etcdnode.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+99, Skipped:[[:space:]]+0, Total:[[:space:]]+99' /tmp/datacluster-stage2-int-etcdnode.log > /tmp/datacluster-stage2-int-etcdnode-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage2-int-etcdnode-check.log` | `EXIT=0` и `grep`-проверка `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`, `Passed: 99` = база 96 + 3) |

### 6.2. Полная зачистка после КАЖДОЙ серии (own-only)

Ручной гейт — страховочный, основной механизм — полный teardown внутри каждого теста (`finally`/`IAsyncDisposable`, GUID-имена, ассерт чистоты). После каждой из серий 2, 4, 5 выполнить snapshot-зачистку, не затрагивая чужой живой контур (`startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, сети `datacluster-contour`, `startup-panel_default`):

```bash
# до серии: сохранить список объектов; после финальной строки прогона:
docker ps -aq > /tmp/datacluster-stage2-before-<series>.ids
docker volume ls -q > /tmp/datacluster-stage2-before-<series>.vols
docker network ls -q > /tmp/datacluster-stage2-before-<series>.nets
# … запуск серии …
docker ps -aq > /tmp/datacluster-stage2-after-<series>.ids
docker volume ls -q > /tmp/datacluster-stage2-after-<series>.vols
docker network ls -q > /tmp/datacluster-stage2-after-<series>.nets
comm -13 <(sort /tmp/datacluster-stage2-before-<series>.ids) <(sort /tmp/datacluster-stage2-after-<series>.ids) \
  | xargs -r docker rm -f > /tmp/datacluster-stage2-cleanup-<series>.log 2>&1
comm -13 <(sort /tmp/datacluster-stage2-before-<series>.vols) <(sort /tmp/datacluster-stage2-after-<series>.vols) \
  | xargs -r docker volume rm >> /tmp/datacluster-stage2-cleanup-<series>.log 2>&1
comm -13 <(sort /tmp/datacluster-stage2-before-<series>.nets) <(sort /tmp/datacluster-stage2-after-<series>.nets) \
  | xargs -r docker network rm >> /tmp/datacluster-stage2-cleanup-<series>.log 2>&1
docker ps -aq > /tmp/datacluster-stage2-after-cleanup-<series>.ids
docker volume ls -q > /tmp/datacluster-stage2-after-cleanup-<series>.vols
docker network ls -q > /tmp/datacluster-stage2-after-cleanup-<series>.nets
# ассерт чистоты по трём спискам (пустой вывод, EXIT=0 каждый):
for k in ids vols nets; do
  diff -u <(sort "/tmp/datacluster-stage2-before-<series>.$k") \
          <(sort "/tmp/datacluster-stage2-after-cleanup-<series>.$k") \
    >> /tmp/datacluster-stage2-cleanup-<series>.log 2>&1
  echo "DIFF_$k_EXIT=$?" >> /tmp/datacluster-stage2-cleanup-<series>.log
done
```

Критерий зачистки: три строки `DIFF_ids_EXIT=0`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0` и пустой `diff`-вывод в `/tmp/datacluster-stage2-cleanup-<series>.log`.

### 6.3. Телеметрия, изоляция и ограничения

- Все логи прогонов — `/tmp/datacluster-stage2-*`; логи статических фаз E2ePrepare — `/tmp/datacluster-e2e-static-process-*.log` с `[PHASE]` и таймингом. Любая фаза дольше 60 с → автоматический сбор docker-логов/inspect своих контейнеров и строка `[PHASE]` в журнале (даже на зелёном прогоне).
- Docker-логи и `inspect` всех контейнеров серии снимаются в teardown ДО любого удаления; артефакты — `/tmp/datacluster-*`. Упавший сценарий сохраняет свои контейнеры/тома/сети для разбора. **Перезапуск упавших тестов для выяснения «что было» запрещён без согласия** — повтор только после полного анализа логов и формулировки причин.
- Динамические host-порты (без литералов), GUID во всех именах, own-only чистка, бюджет бутстрапа фикстур ≤ 100 с, таймауты/бюджеты не меняются, скипов нет (`Skip = 0` в каждом отчёте).
- Фейлы вне области этапа 2 — отдельная задача, в текущем проходе не разбираются: фиксируются тест, команда, коммит, ошибка, артефакты.
- При недоступности `192.168.0.1:5000`, `api.nuget.org`, Docker Hub/MCR или прав на каталоги — обход только через `/tmp` (`NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`, `DOCKER_CONFIG` с симлинком `cli-plugins`, временный `NuGet.offline.config` с `-p:RestoreConfigFile=... -p:NuGetAudit=false`, временный Dockerfile); файлы репозитория не меняются, версии пакетов не меняются, результат гейта не подменяется; факт и причина обхода фиксируются в журнале.

### 6.4. Что проверено на текущем коммите `643d388`, а что нет

**Проверено чтением и инспекцией среды:**
- `README.md:33-57` — точные команды Release-сборки, 7 юнит-проектов, `DataCluster.E2ePrepare`, 2 интеграционных проектов; `AGENTS.md` — правило трёх серий, `--no-build`, зачистка, телеметрия, `/tmp`-обход; `TESTS.md` §1–§4.
- Наличие `src/DataCluster.slnx`, всех 7 юнит-проектов, `DataCluster.E2ePrepare`, `DataCluster.AdminPanel.IntegrationTests`, `DataCluster.EtcdNode.IntegrationTests`, `docker/{etcdnode,startup-panel,adminpanel}/Dockerfile*`, `deploy/**`; базовые счётчики прогонов из `git log 83f9b94` — `1178 / 12 / 96`.
- Среда: версии `dotnet 11.0.100` и `docker 29.10.2` — `/tmp/stage2-logs/env-check.log:1-4`; локальные образы `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`, `owns3:dev`, `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` — `/tmp/stage2-plan-cmds/files8.log:434-439`.
- Изменение спеки `74627d5..643d388` проверено `git diff` (`/tmp/stage2-plan-cmds/update-state2.log`): добавлена операция `POST /api/s3worker/settings/delete` (§3.1–§3.3, §7, §8 п. 5, 8), координационные §3.2 `GET .../workers/{type}`, §4.4 и §8 п. 2 не изменены; `arch/etcdnode/07-api.md` и `00-etcd-contract.md` закреплены за этапами 4–5, `arch/` не изменён.
- Доступные для переиспользования харнессы: `FakeEtcdGateway`, `FakeTimeProvider`, `EtcdNodeApiAuthMiddleware` (секции `adminpanel`/`s3worker` уже настроены), `EtcdNodeEnvironment.CreateApiClientWithCert`, `TestPki.IssueCertificate`, `EtcdApiMetrics.Track`.
- Проверено отсутствие точных подсчётов всех ключей `/settings/**` в `src/tests/DataCluster.EtcdNode.UnitTests/EtcdNodeEnvTests.cs:205-294` и `SeedBootstrapProcessTests.cs`; выявлены 4 вызова `LeaderTickPhases` в `LeaderTickTests.cs:20,52,83,110`.

**НЕ проверено (выполняется при реализации/гейтах):**
- Сами сборки и тесты на этапе планирования не запускались (не создавать артефакты и не затрагивать чужой живой контур).
- Доступность registry `192.168.0.1:5000` и `api.nuget.org` в момент гейта, отсутствие нестабильных тестов, реальные счётчики `Passed` после добавления 25 юнит- и 3 интеграционных тестов.
- Поведение живых контейнеров с новым кодом (процесс J, выдача адресов/статусов на mTLS-грани) — проверяется Task 6 и гейтами.
