# EtcdNode: ветка «тип + количество» и выравнивание — план этапа 3

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** В EtcdNode появится одна ветка «тип + количество», операция задания числа воркеров по типу, выбор имплементера по типу и выравнивание в лидерском `ReconcileLoop` по одному контейнеру на тип за тик (несколько типов за тик).

**Architecture:** Канон `arch/etcdnode/**` обновляется первой задачей (A2: сначала канон, потом код), затем код и TDD-тесты на существующую общую координацию этапа 2.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), xUnit, Docker Engine API, etcd (RMW по `mod_revision`).

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1.2, §2 п.6, §3.2, §4.1–4.3, §7, §8 этап 3).

**Worktree / ветка:** `.worktrees/feat-s3worker-stage-3`, ветка `feat-s3worker-stage-3`, база `f02fe2d` (мерж этапа 2).

## Чек-лист работы над планом

- [x] Изучить обязательные правила, спеку, черновик
- [x] Изучить канон `arch/etcdnode/**` (этапы 1, 2, 4-канон) и оценить полноту
- [x] Изучить фактическое состояние кода `src/DataCluster.EtcdNode.*` и `src/tests/**`
- [x] Зафиксировать карту файлов, границы с этапом 4 и аддитивность общих файлов
- [x] Записать таблицу «спека → задача» и счётчики тестов
- [x] Записать задачи с шагами, TDD-фазами, гейтами, критериями, рисками, откатом
- [x] Записать команды гейтов и непроверенное
- [x] Самопроверка плана (покрытие, плейсхолдеры, типы, параллельность)
- [x] Точечные правки по ревью плана (N1–N10), счётчики и чек-боксы обновлены
- [x] Точечные правки по полному повторному ревью (N11–N15), счётчики не изменены (41 юнит / 4 интеграции)

## Разделы плана

1. [Границы, координация с этапом 4 и карта файлов](#границы-координация-с-этапом-4-и-карта-файлов)
2. [Оценка канона `arch/` и точные дополнения](#оценка-канона-arch-и-точные-дополнения)
3. [Таблица «спека → задача» и счётчики тестов](#таблица-спека--задача-и-счётчики-тестов)
4. [Порядок исполнения и параллельность](#порядок-исполнения-и-параллельность)
5. [Задачи](#задачи)
6. [Гейты и команды проверки](#гейты-и-команды-проверки)
7. [Риски, откат, непроверенное](#риски-откат-непроверенное)

## Global Constraints

- Рабочий контур: `.worktrees/feat-s3worker-stage-3`, ветка `feat-s3worker-stage-3`, база `f02fe2d` (мерж этапа 2). Все файлы и команды — только в этом worktree; `main`, `feat-s3worker`, `feat-s3worker-stage-4` и чужой живой контур (`startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, сети `datacluster-contour`, `startup-panel_default`) не трогать.
- Буква приказа: ТОЛЬКО ветка «тип + количество» и выравнивание (`PUT /api/admin-panel/workers/{type}/count`, выбор имплементера по типу, выравнивание по одному контейнеру на тип за тик, несколько типов за тик). НЕ реализовывать: серверные серты воркеров, секцию `/api/s3worker/*`, имплементер `s3worker`, UI/панель.
- Канон-источник — `arch/etcdnode/**` на базовом коммите `f02fe2d`. Файлы/разделы канона, закреплённые за этапом 4 (`00-etcd-contract.md` §1, `07-api.md` §2, `09-api-sections.md` §5, `11-workers.md` §5, `processes/k-worker-server-cert.md`, `processes/enums.md` §13), этап 3 НЕ редактирует.
- Общие файлы регистрации (`Program.cs`, `ApiModule.cs`, `EtcdApiMetrics.cs`, `LeaderTick.cs`, `ReconcileLoop.cs`, `Options.cs`, `SettingsKeys.cs`, `SettingsValidation.cs`, `EtcdStartupChecks.cs`, `LeaderTickTests.cs`) править ТОЛЬКО аддитивно вставкой новых строк/параметров в конец, не переставляя и не переписывая существующие строки. Неаддитивных правок этих файлов нет (см. §2.3).
- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами; тесты только с `--no-build`; env-префикс при самой команде (не `export`). Команды — только в фоне, полный лог в файл, ожидание ≤ 30 с.
- Полная зачистка контейнеров/томов/сетей после КАЖДОЙ серии, own-only по GUID; без скипов, без изменения таймаутов/бюджетов, телеметрия прогонов обязательна; обход недоступных ресурсов — только через `/tmp` без правок репозитория и без подмены результата. `memory.md` не трогать и не искать.

## Границы, координация с этапом 4 и карта файлов

### 1.1. Границы с этапом 4 (параллельный трек)

Этап 4 правит канон сертов (`00-etcd-contract.md` §1, `07-api.md` §2, `09-api-sections.md` §5, `11-workers.md` §5, `processes/k-worker-server-cert.md`, `processes/enums.md` §13) и код сертов (`POST`/`GET /api/admin-panel/workers/{type}/server-cert`, `POST /api/s3worker/server-cert`, redaction, `ApiModule.cs`, `EtcdApiMetrics.cs`, `Program.cs`, возможная фаза `LeaderTick.cs`).

Этап 3:
- не редактирует перечисленные разделы канона и не добавляет сертные операции;
- добавляет в `ApiModule.cs` ТОЛЬКО `PUT /api/admin-panel/workers/{type}/count` (новый блок `endpoints.MapPut(...)`), в `EtcdApiMetrics.cs` — ТОЛЬКО новую строку комментария с `admin-put-worker-count`, в `Program.cs` — ТОЛЬКО новые регистрации DI, в `LeaderTick.cs`/`ReconcileLoop.cs`/`LeaderTickTests.cs` — ТОЛЬКО вставку новой фазы `Workers` ПЕРЕД существующей фазой `Coordination` (канон `08-operability.md` §1) и новые параметры в конец, не меняя порядок существующих строк;
- при мерже с этапом 4 порядок строк в общих файлах сохраняется: если этап 4 уже добавил свои строки, этап 3 вставляет новые строки в конец соответствующих блоков, не переписывая строки этапа 4.

### 1.2. Создаёт этап 3 (новые файлы)

| Файл | Задача | Ответственность |
|---|---|---|
| `src/DataCluster.EtcdNode.Core/Workers/WorkerCountKeys.cs` | Task 2 | Ключи `/workers/counts/<type>`, разбор строкового целого ≥ 0 (`00` §1, §6.2) |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerReconcileState.cs` | Task 2 | Константы состояний `DESIRED_UNKNOWN\|IN_SYNC\|START_ONE\|STOP_ONE\|FAILED` (`enums.md` §11) |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerReconcileDecision.cs` | Task 2 | Решение `(int Desired, int Actual, string State)` (`11-workers.md` §2) |
| `src/DataCluster.EtcdNode.Core/Workers/IWorkerImplementer.cs` | Task 2 | Общий интерфейс имплементера из 5 элементов (`11-workers.md` §2) |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerImplementerBase.cs` | Task 2 | Общая реализация 5-го элемента `GetAddressAndStatusAsync` через `WorkerCoordinationStore` + `WorkerCoordinationRules` без кэша |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerReconcileBudget.cs` | Task 2 | Бюджет «не более одного структурного действия на тип за тик» (`I` §3) |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerAttribution.cs` | Task 2 | Три канонические метки `11-workers.md` §3 + распознавание legacy `etcdnode=member` |
| `src/DataCluster.EtcdNode.App/Api/Operations/WorkerCountHandler.cs` | Task 4 | `PUT /api/admin-panel/workers/{type}/count`: валидация, 404, `etcdnode` → `/etcd/config` через `PutEtcdConfigHandler`, `s3worker` → RMW `/workers/counts/s3worker`, запись на URL лидера etcd |
| `src/DataCluster.EtcdNode.App/Workers/EtcdNodeWorkerImplementer.cs` | Task 5 | Имплементер типа `etcdnode`: сравнение `/etcd/config` с docker-фактом, делегирование в `MembershipProcess`, удаление отметки при останове |
| `src/DataCluster.EtcdNode.App/Loops/WorkerReconcileProcess.cs` | Task 5 | Процесс I: обход зарегистрированных типов по `Ordinal`, ≤ 1 действия на тип за тик, несколько типов за тик, логи без секретов |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerCountKeysTests.cs` | Task 2 | Тесты ключей и парсинга counts |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerAttributionTests.cs` | Task 2 | Тесты меток и own-only атрибуции |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerReconcileBudgetTests.cs` | Task 2 | Тесты бюджета на тип |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerImplementerBaseTests.cs` | Task 2 | Тесты 5-го элемента интерфейса (адреса/статусы без кэша) |
| `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/ContainerSpecLabelsTests.cs` | Task 3 | Тесты multi-label `ContainerSpec` и томов |
| `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverAttributionLabelsTests.cs` | Task 3 | Тесты канонических меток managed-контейнеров/томов |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerCountHandlerTests.cs` | Task 4 | Тесты обработчика: 200/400/404/409/503, RMW, гвард кворума, лидер-роутинг |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerCountRouteTests.cs` | Task 4 | Тесты маршрута на Kestrel-хосте + метрика `admin-put-worker-count` |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeWorkerImplementerTests.cs` | Task 5 | Тесты имплементера `etcdnode` |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerReconcileProcessTests.cs` | Task 5 | Тесты процесса I: 1/тип/тик, несколько типов, `count=0`, `FAILED`, идемпотентность |
| `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessSingleActionTests.cs` | Task 5 | Тесты предельных `AddOneAsync`/`RemoveOneAsync` и `LastStructuralOp` |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickReconcileTests.cs` | Task 6 | Тесты порядка фазы `Workers` перед `Coordination` и cancellation-гварда |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerCountEndpointTests.cs` | Task 7 | Живой контур: `PUT .../workers/{type}/count` по mTLS, коды, etcd-состояние, own-only чистка |

### 1.3. Минимальные аддитивные правки существующих файлов

| Файл | Задача | Объём правки | Пересечение |
|---|---|---|---|
| `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs` | Task 3 | + необязательный последний параметр `IReadOnlyDictionary<string, string>? Labels = null` в `record ContainerSpec` (строка 197) | Нет смены интерфейса, все существующие вызовы и фейки компилируются |
| `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` | Task 3 | + слияние `spec.Labels` с legacy `LabelKey`/`Label` в `BuildContainerBody` (строки 1127–1131); + новая перегрузка `EnsureVolumeAsync(string, IReadOnlyDictionary<string,string>, CancellationToken)` после строки 409 (без изменения `IDockerEngine`) | Аддитивно; старые тесты `ContainerSpecTests`/`DockerEngineServiceBodyTests` не меняются |
| `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` | Task 3 | + `Labels: WorkerAttribution.LabelsFor("etcdnode", name)` в `ContainerSpec` (строки 138–152); для томов при `engine is DockerEngine` вызов новой перегрузки с 3 метками, иначе прежний вызов (строки 131–136, 444–449); legacy `etcdnode=member` сохраняется | Аддитивно, `HasMemberLabel` не меняется |
| `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` | Task 5 | + свойство `LastStructuralOp`, сброс в начале `TickAsync` (строка 37), присваивание перед успешными возвратами в `AddAsync` (267), `RemoveAsync` (400), `PromoteAsync` (327, 338); + новые публичные `AddOneAsync`/`RemoveOneAsync` в конце класса, переиспользующие существующие приватные `AddAsync`/`RemoveAsync`/`ResumeAsync` | Только вставки строк, существующая логика не переписывается |
| `src/DataCluster.EtcdNode.Core/Workers/WorkerCoordinationStore.cs` | Task 5 | + метод `DeleteHeartbeatAsync(string type, string instance, string endpoint, CancellationToken ct)` после строки 38 | Аддитивно; etap 2 не переписывается |
| `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | Task 4 | + блок `endpoints.MapPut("/api/admin-panel/workers/{type}/count", ...)` перед `MapGet("/api/admin-panel/workers/{type}"` (строка 190) | **Общий с этапом 4** — только вставка нового блока |
| `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` | Task 4 | + новая строка комментария с `admin-put-worker-count` после строки 12 (код счётчика не меняется) | **Общий с этапом 4** |
| `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs` | Task 6 | + последний delegates `Workers` перед `Coordination` в `LeaderTickPhases` (строка 28); + необязательные конструкторные параметры `WorkerReconcileBudget? budget = null, Func<string?>? structuralOpProbe = null` (строка 35); + `budget?.Reset();`, + проброс `structuralOpProbe` после membership-фазы, + `RunPhaseAsync("workers", ...)` перед coordination (строки 39, 61–63, 75–79) | **Общий с этапом 4** — только вставки |
| `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs` | Task 6 | + конструкторные параметры `WorkerReconcileBudget budget`, `WorkerReconcileProcess workers` (после строки 27); + `workers.TickAsync,` перед `coordination.TickAsync),` (строка 170); + аргументы `budget: budget, structuralOpProbe: () => membership.LastStructuralOp is not null ? "etcdnode" : null` в конец `new LeaderTick(...)` (строка 171) | **Общий с этапом 4** — только вставки |
| `src/DataCluster.EtcdNode.App/Program.cs` | Task 6 | + регистрации DI `WorkerReconcileBudget`, `EtcdNodeWorkerImplementer`, `IReadOnlyDictionary<string,IWorkerImplementer>` (пока только `etcdnode`), `WorkerReconcileProcess`, `WorkerCountHandler` после регистрации `AdminPanelWorkersHandler` (строка 285) | **Общий с этапом 4** — только вставки |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickTests.cs` | Task 6 | + по одной строке `_ => Task.FromResult(Result.Success()),` перед 7-м делегатом `Coordination` в 4 вызовах `new LeaderTickPhases` (строки 35, 69, 97, 124 на `f02fe2d`) — 8-й делегат `Workers` вставляется перед `Coordination` | **Общий с этапом 4** — только вставки |

Итого: 23 новых файла, 11 аддитивно правимых. `Options.cs`, `SettingsKeys.cs`, `SettingsValidation.cs`, `EtcdStartupChecks.cs` на этапе 3 НЕ требуют правок (все нужные ключи/валидации уже внесены этапом 2). Канон `arch/etcdnode/**` не редактируется (обоснование — §2).

### 1.4. Файлы, которые этап 3 НЕ ТРОГАЕТ

- Весь `arch/etcdnode/**` (см. §2), `spec.md`, `draft.md`, `stage-1/*`, `stage-2/*`, `stage-4/*`, `stage-7/*`, `AGENTS.md`, `README.md`, `src/Directory.*.props`, `src/DataCluster.slnx`, `docker/**`, `deploy/**`, `frontend/**`.
- Все `src/DataCluster.Shared.*/**`, кроме аддитивных `Shared.Docker/Engine/{IDockerEngine,DockerEngine}.cs`.
- `src/DataCluster.AdminPanel.*/**`, `src/DataCluster.StartupPanel.*/**`, `src/tests/DataCluster.AdminPanel.*/**`, `src/tests/DataCluster.StartupPanel.*/**`, `src/tests/DataCluster.Shared.*.UnitTests/**`.
- Обработчики и тесты координации этапа 2 (`AdminPanelWorkersHandler.cs`, `AdminPanelWorkersHandlerTests.cs`, `AdminPanelWorkersRouteTests.cs`, `WorkerCoordinationProcess.cs`, `WorkerCoordinationKeys.cs`, `WorkerStatus.cs`, `WorkerHeartbeat.cs`, `WorkerCoordinationProcessTests.cs`, `AdminPanelWorkersEndpointTests.cs`) — не переписываются, используются как есть.
- Сертный код и тесты этапа 4, секция `/api/s3worker/*` (этап 5), имплементер `s3worker` (этап 6), `PutEtcdConfigHandler.cs` (переиспользуется без правок).

## Оценка канона `arch/` и точные дополнения

### 2.1. Что уже описано этапами 1 и 2

Сверена каноническая цепочка целиком: `00-etcd-contract.md` (§1, §2, §5, §6, §6.2), `07-api.md` (§1–§4), `08-operability.md` (§1, §2, §4, §5), `09-api-sections.md` (§1, §2, §5, §6), `11-workers.md` (§1–§5), `12-worker-coordination.md` (§1–§3), `processes/enums.md` (§9, §10, §11, §12), `processes/i-worker-reconcile.md` (§1–§5), `processes/j-worker-coordination.md` (§1–§4), `processes/e-services.md` (§1), `processes/a-membership.md`, `processes/b-node-supervisor.md`, `README.md`.

| Факт этапа 3 | Канон (точный раздел) | Статус |
|---|---|---|
| Ветка `/workers/counts/<type>`, строковое представление целого ≥ 0, писатель/читатели, для `etcdnode` отображение на `/etcd/config` (отдельный ключ не пишется), для `s3worker` — `/workers/counts/s3worker` | `00-etcd-contract.md` §1, §2, §6.2 | Описано этапом 1 |
| Зарегистрированные типы ровно `etcdnode`, `s3worker`; единая таблица с описанием | `processes/enums.md` §9; `11-workers.md` §1 | Описано этапом 1 |
| Общий интерфейс из 5 элементов (`Type`, `CompareDesiredWithFactAsync`, `StartOneAsync`, `StopOneAsync`, `GetAddressAndStatusAsync`) | `11-workers.md` §2 | Описано этапом 1 |
| Три обязательные метки атрибуции, own-only, `count=0`, разовая потеря отметки не меняет `actual` | `11-workers.md` §3; `processes/i-worker-reconcile.md` §2 | Описано этапом 1 |
| Имплементер `etcdnode`: `/etcd/config`, полная замена через a/b, ≤ 1 структурной операции за тик, отметки от лидера EtcdNode | `11-workers.md` §4; `processes/j-worker-coordination.md` §1 | Описано этапом 1 + кодом этапа 2 |
| Состояния выравнивания `DESIRED_UNKNOWN\|IN_SYNC\|START_ONE\|STOP_ONE\|FAILED`, все условия/переходы, бюджет 1 действие на тип за тик, порядок типов `Ordinal`, идемпотентность, takeover | `processes/enums.md` §11; `processes/i-worker-reconcile.md` §1–§5 | Описано этапом 1 |
| `PUT /api/admin-panel/workers/{type}/count`: тело/ответ, коды 200/400/404/409/503, RMW по `mod_revision`, гвард кворума `0..7` / `external + N ≥ 3`, запись на URL лидера etcd | `07-api.md` §2 (таблица и «Тела операций»), `00-etcd-contract.md` §6.2, `09-api-sections.md` §2 | Описано этапом 1 |
| Место процесса I в лидерском тике, cancellation-гвард, метрика `admin-put-worker-count` | `08-operability.md` §1, §4 | Описано этапом 1 |
| Отметки живости, пороги, статусы, наблюдаемый лидер (потребитель 5-го элемента интерфейса) | `12-worker-coordination.md` §1–§3, `processes/j-worker-coordination.md`, `processes/enums.md` §10, §12 | Реализовано этапом 2 |

### 2.2. Вывод по дополнениям

**Дополнение канона НЕ требуется.** Все факты этапа 3 зафиксированы этапом 1 без дублирования; этап 2 добавил координационную часть, которой этап 3 пользуется (не переписывая её). Этап 4 закрепляет за собой сертную часть канона (`00` §1, `07` §2, `09` §5, `11` §5, `K`, `enums` §13) — этап 3 эти разделы не открывает и не меняет. Внутренних противоречий в каноне этапа 3 нет: `08-operability.md` §1 задаёт порядок «… f-api-tls → I → J», `I` §1 — «после MembershipProcess/orphan-cleanup/e-services/f-api-tls», `11-workers.md` §4 — делегирование `etcdnode` в a/b при одном структурном действии за тик.

**Единственный канон-факт, требующий поддержки в коде, а не правки канона:** `11-workers.md` §3 требует три метки на атрибутированных контейнерах и томах, тогда как текущий `ContainerSpec` (`Shared.Docker/Engine/IDockerEngine.cs:197`) принимает только одну пару `LabelKey`/`Label`. Аддитивная поддержка `Labels` решается Task 3 без изменения канона и без нарушения существующих контрактов.

### 2.3. Неаддитивных правок общих файлов нет

Все 11 правок §1.3 — вставки новых строк/параметров в конец или перед существующим блоком без удаления/перестановки. Если при реализации выяснится необходимость переписать существующую строку в одном из общих файлов из списка Global Constraints, исполняющий ОБЯЗАН остановиться и доложить лиду точное место (`файл:строка`, что было/что стало) отдельным пунктом, не применяя правку самовольно.

## Таблица «спека → задача» и счётчики тестов

| Пункт спеки / канона | Требование этапа 3 | Задача | Тесты |
|---|---|---|---|
| §8 п. 3, `00` §6.2, `enums` §9, `11` §1 | Одна ветка «тип + количество» `/workers/counts/<type>`, реестр типов | Task 2 | 2 |
| `11` §2, §3, `I` §1–§5, `enums` §11 | Общий интерфейс имплементера, состояния, атрибуция, бюджет одного действия на тип за тик | Task 2, Task 5 | 8 + 13 |
| `11` §3, `Shared.Docker` | Три канонические метки контейнеров/томов (аддитивная поддержка в транспорте) | Task 3 | 6 |
| §3.2, §4.1, `07` §2, `00` §2/§6.2, `08` §4 | `PUT /api/admin-panel/workers/{type}/count`: 200/400/404/409/503, RMW по `mod_revision`, `etcdnode` → `/etcd/config` с гвардом кворума, `s3worker` → `/workers/counts/s3worker`, URL лидера etcd, метрика | Task 4 | 9 |
| §4.2, `11` §2/§4, `I` §2–§4 | Выбор имплементера по `<type>`, имплементер `etcdnode`, выравнивание по одному контейнеру на тип за тик, несколько типов за тик, `count=0`, идемпотентность и takeover | Task 5 | 13 |
| §4.3, `08` §1, `I` §1 | Подключение процесса I в лидерский `ReconcileLoop` под `/etcd/leader` с cancellation-гвардом, DI | Task 6 | 2 |
| §7, `AGENTS.md`, `TESTS.md` | Интеграционная проверка на живом контуре с mTLS CN `adminpanel`, own-only чистка | Task 7 | 4 |
| §7, `README.md:33-57` | Гейты: Release → 7 юнит-серий → `E2ePrepare` → 2 интеграционные серии, зачистка, телеметрия | Task 8 | — |

**Счётчики тестов (согласованы с шагами задач):**

| Набор | База (`f02fe2d`) | Новых | Итого ожидаемо |
|---|---|---|---|
| Task 2 (`Core/Workers`, `EtcdNode.UnitTests`) | 0 | 11 | 11 |
| Task 3 (`Shared.Docker` + `EtcdNodeDriver`) | 0 | 3 + 3 | 6 (3 в `Shared.Docker.UnitTests`, 3 в `EtcdNode.UnitTests`) |
| Task 4 (`WorkerCount`, `EtcdNode.UnitTests`) | 0 | 9 | 9 |
| Task 5 (`WorkerImplementer` + `WorkerReconcile`, `EtcdNode.UnitTests`) | 0 | 13 | 13 |
| Task 6 (`LeaderTickReconcile`, `EtcdNode.UnitTests`) | 0 | 2 | 2 |
| `DataCluster.Shared.Docker.UnitTests` | 89 | 3 | **92** |
| `DataCluster.EtcdNode.UnitTests` | 578 | 38 | **616** |
| Все 7 юнит-серий (`70+89+128+28+578+177+160`) | 1230 | 41 | **1271** |
| `DataCluster.EtcdNode.IntegrationTests` | 99 | 4 | **103** |
| `DataCluster.AdminPanel.IntegrationTests` | 12 | 0 | **12** |

## Порядок исполнения и параллельность

```text
Task 1 (A2: аудит канона, без правок)
   │
   ├──> Task 2 (Core/Workers: ключи/интерфейс/атрибуция/бюджет) ──┐
   └──> Task 3 (Shared.Docker + EtcdNodeDriver: 3 метки) ──────────┤
                                                                   ├─> Task 5 (EtcdNodeWorkerImplementer + WorkerReconcileProcess)
Task 4 (PUT count + ApiModule + EtcdApiMetrics) ──────────────────┤        │
   (не пересекается по файлам с Tasks 2, 3)                       │        ├─> Task 6 (LeaderTick + ReconcileLoop + Program + LeaderTickTests)
                                                                  └────────┘        │
                                                                                    ├─> Task 7 (интеграция PUT count)
                                                                                    └─> Task 8 (финальные гейты)
```

- **Последовательность:** `1` → стартовый набор `{2, 3, 4}` (до 3 задач параллельно, множества файлов попарно не пересекаются) → `5` (ждёт 2 и 3) → `6` (ждёт 4 и 5) → `7` (ждёт 6) → `8`.
- **Правило «один файл — один трек»:** множества файлов Tasks 2–7 попарно не пересекаются; Task 8 не меняет файлы. Тяжёлые прогоны (Release-сборка, `DataCluster.E2ePrepare`, интеграционные серии) идут по очереди — один в момент времени; лёгкие юнит-тесты допускаются параллельно.
- Завершение задачи = все шаги выполнены, критерии готовности пройдены; ревью задачи и ревью этапа — отдельным агентом по `TASKS.md` §6–7, файлы ревью в коммиты не включаются.

## Задачи

### Task 1: A2 — аудит канона `arch/etcdnode/**` перед кодом

**Цель:** Подтвердить, что весь контракт этапа 3 уже зафиксирован каноном (этапы 1–2), закрепить отсутствие правок в сертных разделах этапа 4 и только затем допустить код.

**Файлы:** нет (подтверждение в настоящем плане §2).

**Шаги:**
- [ ] **Шаг 1:** сверить §2.1 таблицу с фактическим текстом канона на `f02fe2d` (`00-etcd-contract.md` §1, §2, §6.2; `07-api.md` §2; `08-operability.md` §1/§4; `09-api-sections.md` §2; `11-workers.md` §1–§4; `12-worker-coordination.md` §1–§3; `processes/enums.md` §9/§11; `processes/i-worker-reconcile.md` §1–§5; `processes/j-worker-coordination.md` §1–§4). Вывод: дополнение канона не требуется; сертные разделы этапа 4 не раскрываются.
- [ ] **Шаг 2 (гейт канона):** `grep -n 'workers/counts\|admin-panel/workers/{type}/count\|START_ONE\|admin-put-worker-count' arch/etcdnode/00-etcd-contract.md arch/etcdnode/07-api.md arch/etcdnode/08-operability.md arch/etcdnode/processes/i-worker-reconcile.md arch/etcdnode/processes/enums.md > /tmp/stage3-t1-canon.log 2>&1; echo EXIT=$? >> /tmp/stage3-t1-canon.log` → `EXIT=0`, все четыре факта присутствуют.
- [ ] **Шаг 3:** отметить чек-бокс задачи в плане; только после этого начинать Tasks 2–4.

**Критерии успеха:** каждый факт §2.1 найден в указанном разделе; `arch/` не изменён (`git diff --stat arch/` пуст). **Провал:** обнаружено расхождение канона со спекой → остановить код, зафиксировать точный раздел и доложить лиду (A2: сначала канон).

**Риски:** параллельный этап 4 меняет сертные разделы `00` §1, `07` §2, `11` §5, `enums` §13 → проверять только несертные факты этапа 3; при конфликте фактов не редактировать чужой раздел, а доложить. **Откат:** не требуется (файлы не меняются).

---

### Task 2: Core — ветка `/workers/counts/<type>`, интерфейс имплементера, атрибуция, бюджет тика

**Цель:** Создать общий контрактный слой ядра по `00-etcd-contract.md` §1/§6.2, `11-workers.md` §2/§3, `processes/i-worker-reconcile.md` §1–§5, `processes/enums.md` §9/§11, не зависящий от конкретного имплементера.

**Файлы:**
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerCountKeys.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerReconcileState.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerReconcileDecision.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/IWorkerImplementer.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerImplementerBase.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerReconcileBudget.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/WorkerAttribution.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerCountKeysTests.cs` (2 теста)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerAttributionTests.cs` (3 теста)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerReconcileBudgetTests.cs` (3 теста)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/WorkerImplementerBaseTests.cs` (3 теста)

**Interfaces:**
- Consumes: `IEtcdGateway`, `Result<T>`, `WorkerCoordinationStore`, `WorkerCoordinationRules`, `WorkerAddressStatusItem`, `WorkerTypes.All` (этап 2), `TimeProvider`.
- Produces (точные сигнатуры для Tasks 3, 5, 6):
```csharp
namespace DataCluster.EtcdNode.Core.Workers;

public static class WorkerCountKeys
{
    public const string Prefix = "/workers/counts/";
    public static string CountKey(string type) => $"{Prefix}{type}";
    public static bool TryParseCount(string raw, out int count); // строковое целое >= 0, без знака/пробелов
}

public static class WorkerReconcileState
{
    public const string DesiredUnknown = "DESIRED_UNKNOWN";
    public const string InSync = "IN_SYNC";
    public const string StartOne = "START_ONE";
    public const string StopOne = "STOP_ONE";
    public const string Failed = "FAILED";
}

public sealed record WorkerReconcileDecision(int Desired, int Actual, string State);

public interface IWorkerImplementer
{
    string Type { get; }
    Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct);
    Task<Result> StartOneAsync(CancellationToken ct);
    Task<Result> StopOneAsync(CancellationToken ct);
    Task<Result<IReadOnlyList<WorkerAddressStatusItem>>> GetAddressAndStatusAsync(CancellationToken ct);
}

public abstract class WorkerImplementerBase(
    WorkerCoordinationStore store, string endpoint,
    Func<(int ActiveSec, int UnreachableSec)> liveness, TimeProvider time) : IWorkerImplementer
{
    public abstract string Type { get; }
    public abstract Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct);
    public abstract Task<Result> StartOneAsync(CancellationToken ct);
    public abstract Task<Result> StopOneAsync(CancellationToken ct);
    public Task<Result<IReadOnlyList<WorkerAddressStatusItem>>> GetAddressAndStatusAsync(CancellationToken ct);
}

public sealed class WorkerReconcileBudget
{
    public void Reset();
    public bool TryConsume(string type);
    public bool IsConsumed(string type);
}

public static class WorkerAttribution
{
    public const string ManagedKey = "datacluster.managed";
    public const string TypeKey = "datacluster.worker.type";
    public const string InstanceKey = "datacluster.worker.instance";
    public const string LegacyEtcdNodeKey = "etcdnode";
    public const string LegacyEtcdNodeValue = "member";
    public static IReadOnlyDictionary<string, string> LabelsFor(string type, string instance); // 3 метки + legacy для etcdnode
    public static bool IsAttributed(IReadOnlyDictionary<string, string>? labels, string type, string? instance = null);
    public static bool IsLegacyEtcdNode(IReadOnlyDictionary<string, string>? labels);
}
```

- [ ] **Шаг 1 (RED): написать 11 тестов и зафиксировать причину падения**
  - `WorkerCountKeysTests` (2):
    1. `CountKey_UsesSingleCountsBranch_AndKnownTypes`: `CountKey("s3worker") == "/workers/counts/s3worker"`, `CountKey("etcdnode") == "/workers/counts/etcdnode"`.
    2. `TryParseCount_AcceptsNonNegativeInteger_RejectsSignSpaceFractionOverflow`: `"0"→0`, `"12"→12`; `"-1"`, `"+1"`, `" 1"`, `"1.5"`, `"abc"`, `""`, `"99999999999999999999"` → `false`.
  - `WorkerAttributionTests` (3):
    3. `LabelsFor_ContainsThreeCanonicalLabels_AndLegacyOnlyForEtcdnode`: `LabelsFor("s3worker","w1")` содержит ровно 3 метки (`datacluster.managed=true`, `datacluster.worker.type=s3worker`, `datacluster.worker.instance=w1`); `LabelsFor("etcdnode","n1")` дополнительно содержит `etcdnode=member`.
    4. `IsAttributed_RequiresAllThreeLabels_AndMatchingTypeOrInstance`: полный набор → `true`; отсутствие любой метки, чужой `type`, чужой `instance`, `null` → `false`; `instance: null` пропускает проверку instance.
    5. `IsLegacyEtcdNode_RecognisesExistingManagedNodeLabel_NotSeedOrForeign`: `{"etcdnode":"member"}` → `true`, пустые/`{"etcdnode":"other"}` → `false`.
  - `WorkerReconcileBudgetTests` (3):
    6. `TryConsume_AllowsOncePerType_AndIndependentAcrossTypes`: `"etcdnode"` дважды → `true, false`; `"s3worker"` → `true`; `IsConsumed` отражает оба.
    7. `Reset_ClearsAllTypes`: после `Reset()` оба типа снова `TryConsume == true`.
    8. `TypeComparison_IsOrdinalCaseSensitive`: `"EtcdNode"` и `"etcdnode"` — разные ключи.
  - `WorkerImplementerBaseTests` (3):
    9. `GetAddressAndStatusAsync_ReadsHeartbeatsWithoutCache_AndDerivesStatuses`: `FakeEtcdGateway` с двумя отметками `s3worker` (`a` unix=T-5 claim=true, `b` unix=T-50 claim=true) и `FakeTimeProvider(T)`, пороги `(30,90)` → `a` ACTIVE+leader=true, `b` STALE+leader=false, `address`/`last_seen_unix` из отметки, `RangeRequests[0].Prefix == "/workers/coordination/s3worker/heartbeats/"`; повторный вызов после мутации `Store` видит новое значение (без кэша).
    10. `GetAddressAndStatusAsync_EmptyStore_ReturnsEmptyItems`.
    11. `GetAddressAndStatusAsync_GatewayFailure_ReturnsFailed`: `RangeError` → `IsSuccess == false`.
  - Команда красной фазы (сборка отдельно от тестов):
    `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t2-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t2-red-build.log`
  - Ожидаемо: `EXIT=1`, `error CS0246: The type or namespace name 'WorkerCountKeys' could not be found` (и analogous для `WorkerAttribution`, `WorkerReconcileBudget`, `WorkerImplementerBase`) — причина: типы ещё не созданы.

- [ ] **Шаг 2 (GREEN): минимальная реализация семи Core-файлов**
  - `WorkerCountKeys`: `TryParseCount` — `raw.Length > 0`, все символыASCII-цифры, `int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v >= 0`.
  - `WorkerReconcileState`, `WorkerReconcileDecision`: константы из `processes/enums.md` §11 и record.
  - `IWorkerImplementer`: ровно 5 методов таблицы `11-workers.md` §2.
  - `WorkerImplementerBase.GetAddressAndStatusAsync`: `var read = await store.ReadHeartbeatsAsync(Type, endpoint, ct); if (!read.IsSuccess) return Result<...>.Failed(read.Error!); var (active, unreachable) = liveness(); return Result<...>.Success(WorkerCoordinationRules.BuildItems(read.Value, time.GetUtcNow().ToUnixTimeSeconds(), active, unreachable));`.
  - `WorkerReconcileBudget`: `HashSet<string>(StringComparer.Ordinal)` под `lock`, `Reset()`, `TryConsume` (`Add`), `IsConsumed` (`Contains`).
  - `WorkerAttribution`: `LabelsFor` возвращает словарь 3 меток (+ `etcdnode=member` при `type == "etcdnode"`); `IsAttributed` требует `datacluster.managed == "true"`, `datacluster.worker.type == type`, при `instance is not null` — `datacluster.worker.instance == instance`; `IsLegacyEtcdNode` — `labels is not null && labels.TryGetValue("etcdnode", out var v) && v == "member"`.

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t2-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t2-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~DataCluster.EtcdNode.UnitTests.Workers" > /tmp/stage3-t2-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t2-green-test.log`
  - Ожидаемо: `EXIT=0`, `Failed: 0, Passed: 23, Skipped: 0, Total: 23` (12 этапа 2 в пространстве имён `Workers` + 11 новых).

**Риски:** смешение legacy `etcdnode=member` и новых меток может привести к двойному счёту одного контейнера → в `EtcdNodeWorkerImplementer` (Task 5) считать каждый docker-контейнер один раз (`IsAttributed(...) || IsLegacyEtcdNode(...)`), а не суммировать два предиката; проверяется тестом 5/5 Task 5. **Откат:** удалить 7 новых Core-файлов и 4 тест-файла; существующие файлы не меняются.

---

### Task 3: Аддитивная поддержка трёх канонических меток атрибуции в Docker-транспорте

**Цель:** Обеспечить создание контейнеров и томов с обязательными метками `11-workers.md` §3 без нарушения существующего контракта `IDockerEngine` и без правок тестовых фейков.

**Файлы:**
- Modify: `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs` (строка 197, + последний параметр `IReadOnlyDictionary<string, string>? Labels = null` в `ContainerSpec`)
- Modify: `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` (строки 1127–1131, + слияние `spec.Labels`; после строки 409, + новая перегрузка `EnsureVolumeAsync` с словарём меток)
- Modify: `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` (строки 131–152 и 444–464, + канонические метки при сохранении `etcdnode=member`)
- Test: `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/ContainerSpecLabelsTests.cs` (3 теста)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverAttributionLabelsTests.cs` (3 теста)

**Interfaces:**
- Consumes: `WorkerAttribution.LabelsFor` (Task 2), `ContainerSpec`, `DockerEngine.BuildContainerBody` (internal static).
- Produces: `ContainerSpec.Labels`, `DockerEngine.EnsureVolumeAsync(string name, IReadOnlyDictionary<string,string> labels, CancellationToken ct)`; `PlainEtcdNodeDriver`/`SwarmEtcdNodeDriver` создают атрибутированные объекты с 4 метками (`3 канонические + legacy etcdnode=member`) для `etcdnode`.

- [ ] **Шаг 1 (RED): написать 6 тестов и зафиксировать причину падения**
  - `ContainerSpecLabelsTests` (3):
    1. `BuildContainerBody_MergesSpecLabelsWithLegacyLabelPair`: `ContainerSpec("img", [], "h", LabelKey: "legacy", Label: "v", Labels: new Dictionary<string,string> { ["datacluster.managed"]="true", ["datacluster.worker.type"]="s3worker", ["datacluster.worker.instance"]="w1" })` → `body["Labels"]` содержит все 4 пары; при `Labels: null` — только legacy-пара (регрессия).
    2. `EnsureVolumeAsync_WithLabelsDictionary_SendsAllLabels`: локальный `HttpMessageHandler` перехватывает `POST /volumes/create` и проверяет `Labels` со всеми 3 метками; 409 «already exists» = успех (идемпотентность).
    3. `ContainerSpec_LabelsIsOptionalLastParameter_ExistingCallsUnchanged`: позиционный вызов `new ContainerSpec("img", [], "h")` компилируется, `Labels == null`.
  - `EtcdNodeDriverAttributionLabelsTests` (3):
    4. `PlainDriver_CreateNodeAsync_PassesCanonicalAndLegacyLabels`: локальный минимальный `IDockerEngine`-фейк (`CapturingEngine` в `EtcdNodeDriverContainerSpecTests` приватный, переиспользовать нельзя) → переданный `ContainerSpec.Labels` содержит 3 канонические метки со `type=etcdnode`, `instance=<nodeName>`, legacy-пара `LabelKey`/`Label` сохранена (`etcdnode=member`); `RestartPolicy == "no"`.
    5. `PlainDriver_EnsureVolumeAsync_WithDockerEngine_SendsCanonicalLabels`: перехват `POST /volumes/create` на тестовом `HttpMessageHandler` → обе тома (`-data`, `-snapshots`) несут 4 метки.
    6. `PlainDriver_CreateNodeAsync_OnNonDockerEngine_FallsBackToSingleLabel`: фейк, не являющийся `DockerEngine`, получает прежний вызов `EnsureVolumeAsync(name, "etcdnode", "member", ct)` — регрессия существующих тестов.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t3-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-red-build.log`
  - Ожидаемо: `EXIT=1`, `error CS1739: The best overload for 'ContainerSpec' does not have a parameter named 'Labels'` и `error CS1501: No overload for method 'EnsureVolumeAsync' takes 3 arguments` (при именованном вызове — `CS1739`) для перегрузки со словарём меток, `error CS0246: The type or namespace name 'WorkerAttribution' could not be found` (константы `ManagedKey`/`TypeKey`/`InstanceKey` ещё не созданы) — причина: аддитивные члены Task 2/3 ещё не внесены.

- [ ] **Шаг 2 (GREEN): аддитивная реализация**
  - `IDockerEngine.cs`: в конец `record ContainerSpec(...)` (после `string? LabelKey = null`) добавить `, IReadOnlyDictionary<string, string>? Labels = null`.
  - `DockerEngine.cs`: в `BuildContainerBody` вместо `body["Labels"] = new ...` вставить сборку словаря: начать с legacy-пары при заданных `LabelKey`/`Label`, затем `if (spec.Labels is { Count: > 0 }) foreach (var (k,v) in spec.Labels) labels[k] = v;`, затем `body["Labels"] = labels;` (существующие строки 1127–1130 заменяются только внутри этого блока; `Shared.Docker` не входит в список общих файлов этапа 4, аддитивность по контракту соблюдена: старые вызовы дают тот же JSON). После `EnsureVolumeAsync(name, labelKey, label, ct)` добавить перегрузку с `IReadOnlyDictionary<string,string> labels`, копирующую её тело и отправляющую `payload["Labels"] = new Dictionary<string,string>(labels)` при `labels.Count > 0`, с тем же idempotent-обработчиком 409.
  - `EtcdNodeDriver.cs`: в `PlainEtcdNodeDriver.CreateNodeAsync` (строки 138–152) и `SwarmEtcdNodeDriver` (строки 463–464) добавить `Labels: WorkerAttribution.LabelsFor("etcdnode", name)`; для томов (строки 131–136, 444–449) вставить `var nodeLabels = WorkerAttribution.LabelsFor("etcdnode", nodeName);` и при `engine is DockerEngine dockerEngine` вызывать `dockerEngine.EnsureVolumeAsync(volumeName, nodeLabels, ct)`, иначе прежний вызов с `LabelKey`/`LabelValue`.

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t3-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест 1: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~ContainerSpecLabelsTests" > /tmp/stage3-t3-green-docker.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-green-docker.log` → `EXIT=0`, `Failed: 0, Passed: 3, Skipped: 0, Total: 3`.
  - Тест 2: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~EtcdNodeDriverAttributionLabelsTests" > /tmp/stage3-t3-green-etcd.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-green-etcd.log` → `EXIT=0`, `Failed: 0, Passed: 3, Skipped: 0, Total: 3`.
  - Регрессия: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo > /tmp/stage3-t3-reg-docker.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-reg-docker.log` → `EXIT=0`, `Failed: 0, Passed: 92, Skipped: 0, Total: 92` (89 база + 3); и полный `DataCluster.EtcdNode.UnitTests` → `Failed: 0, Skipped: 0`.

**Риски:** добавление меток к существующим томам/контейнерам managed-узлов может задеть `HasMemberLabel`/`PrepareVolumesAsync` → legacy `etcdnode=member` сохраняется, `HasMemberLabel` не меняется (тест 6); при отказе `EnsureVolumeAsync` с dictionary на фейке (не `DockerEngine`) вызывается старый single-label путь. **Откат:** `git checkout --` трёх изменённых файлов, удалить 2 тест-файла.

---

### Task 4: Операция `PUT /api/admin-panel/workers/{type}/count` и метрика

**Цель:** Реализовать задание желаемого числа воркеров по типу с полной валидацией, RMW по `mod_revision`, гвардом кворума для `etcdnode`, записью на клиентский URL лидера etcd и метрикой `admin-put-worker-count` (`07-api.md` §2, `00-etcd-contract.md` §2/§6.2, `08-operability.md` §4, `09-api-sections.md` §2).

**Файлы:**
- Create: `src/DataCluster.EtcdNode.App/Api/Operations/WorkerCountHandler.cs`
- Modify: `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (вставка нового `MapPut` перед строкой 190)
- Modify: `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` (новая строка комментария после строки 12)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerCountHandlerTests.cs` (6 тестов)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerCountRouteTests.cs` (3 теста)

**Interfaces:**
- Consumes: `PutEtcdConfigHandler`, `EtcdQuorumGuardException`, `EtcdConfigValidationException`, `EtcdDomainKeys`, `EtcdLeaderEndpoint`, `IEtcdGateway`, `WorkerTypes`, `WorkerCountKeys`, `Result<T>`.
- Produces:
```csharp
namespace DataCluster.EtcdNode.App.Api.Operations;

public sealed record WorkerCountResponse(
    [property: System.Text.Json.Serialization.JsonPropertyName("type")] string Type,
    [property: System.Text.Json.Serialization.JsonPropertyName("count")] int Count);

public sealed class WorkerCountValidationException(string message) : Exception(message);

public sealed class WorkerCountHandler(
    IEtcdGateway gateway, string[] endpoints,
    PutEtcdConfigHandler configHandler, TimeProvider clock)
{
    public Task<Result<WorkerCountResponse>> HandleAsync(
        string type, Stream body, CancellationToken ct);
}
```
- Маршрут `PUT /api/admin-panel/workers/{type}/count` резолвит `WorkerCountHandler` из `context.RequestServices` (как `GET .../workers/{type}`), чтобы не ломать DI существующих тестовых хостов `ApiModule`; коды: 200 `{"type":...,"count":N}`, 400 `WorkerCountValidationException`, 404 `UnknownWorkerTypeException`, 409 `EtcdQuorumGuardException`, 503 прочие; метрика `admin-put-worker-count`.

- [ ] **Шаг 1 (RED): написать 9 тестов и зафиксировать причину падения**
  - `WorkerCountHandlerTests` (6, локальный фейк `IEtcdGateway` по образцу `PutEtcdConfigHandlerTests.ConfigGateway` с управляемым `ModRevision` и `TxnOverride`):
    1. `Handle_Etcdnode_ValidCount_MapsToEtcdConfig_PreservesCreatedUnix_AndTxnGoesToLeader`: `/etcd/config` = `{"nodes":3,"created_unix":42}`, 2 external-члена (`etcd-seed` leader `http://etcd-seed:2379`, `etcd2`), installationId; `{"count":1}` → 200 `("etcdnode",1)`, `/etcd/config` = `{"nodes":1,"created_unix":42}`, `TxnCalls` содержит 1 запись на `http://etcd-seed:2379`, `/workers/counts/etcdnode` НЕ создаётся.
    2. `Handle_Etcdnode_QuorumViolation_Returns409_WithoutWrite`: тот же контур, `{"count":0}` (`2+0<3`) → `Error is EtcdQuorumGuardException`, `TxnCalls` пуст.
    3. `Handle_Etcdnode_CountAbove7_Returns400_WithoutEtcdReads`: `{"count":8}` → `Error is WorkerCountValidationException`, `Calls` пуст (проверяется до обращения к etcd в состояние 400).
    4. `Handle_S3Worker_WritesCountKey_ByModRevision_ToLeaderUrl`: `/workers/counts/s3worker` = `"1"` с `ModRevision=7`, leader `http://etcd-seed:2379`; `{"count":2}` → 200 `("s3worker",2)`, `TxnCalls[0].Endpoint == "http://etcd-seed:2379"`, `Compare == TxnCompare.ModRevisionEqual("/workers/counts/s3worker", 7)`, `Put.Value == "2"`; при отсутствии ключа — `TxnCompare.NotExists("/workers/counts/s3worker")`.
    5. `Handle_InvalidBody_Returns400_WithoutEtcdCalls`: `{"count":-1}`, `{"count":1.5}`, `{}`, `{"count":null}`, `{"count":"2"}`, `""`, `not-json` → `WorkerCountValidationException`, ноль вызовов gateway.
    6. `Handle_UnknownType_404_AndLostRmRace_503`: `"unknown"` → `UnknownWorkerTypeException`, ноль вызовов; `s3worker` с `TxnResult(false)` → `IsSuccess == false`, `/workers/counts/s3worker` не меняется.
  - `WorkerCountRouteTests` (3, Kestrel-хост по образцу `AdminPanelWorkersRouteTests.cs:31-89`; полный DI из `AdminPanelWorkersRouteTests.cs:64-83` плюс `WorkerCountHandler`: `Meter` + `MeterListener` до создания `EtcdApiMetrics`, `EtcdApiMetrics`, `DiscoveryHandler`, `EtcdNodeOptionsProvider`, `TimeProvider.System`, `PutEtcdConfigHandler`, `AdminPanelKeyPolicy.AllowAll`, `AdminPanelKeysHandler`, `AdminPanelClusterHandler`, `IContainerSelfStop` (`NoopSelfStop`), `NodeStopProcess`, `PasswordHandler`, `WorkerCoordinationStore`, `AdminPanelWorkersHandler`, `WorkerCountHandler`):
    7. `WorkersCountPut_200_ItemsAndMetric`: `PUT .../workers/s3worker/count` `{"count":2}` → 200, тело `{"type":"s3worker","count":2}`, метрика `("admin-put-worker-count","200")`.
    8. `WorkersCountPut_400_404_409_AndMetrics`: невалидное тело → 400 / metric 400; `"unknown"` → 404 / metric 404; `etcdnode` с нарушением кворума → 409 / metric 409.
    9. `WorkersCountPut_LeaderUndefined_503_AndMetric`: лидер не определён → 503 / metric 503.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t4-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t4-red-build.log`
  - Ожидаемо: `EXIT=1`, `error CS0246: The type or namespace name 'WorkerCountHandler' could not be found` — причина: обработчик ещё не создан.

- [ ] **Шаг 2 (GREEN): реализация**
  - `WorkerCountHandler.HandleAsync`:
    1. `if (!WorkerTypes.IsKnown(type)) return Failed(new UnknownWorkerTypeException(type));`
    2. `JsonDocument.ParseAsync(body, cancellationToken: ct)` в `try/catch (JsonException)` → 400; проверить `RootElement.ValueKind == Object`, `TryGetProperty("count", out var p)`, `p.ValueKind == Number && p.TryGetInt32(out var n) && n >= 0`, иначе `WorkerCountValidationException` (400).
    3. `if (type == "etcdnode")`: `var r = await configHandler.HandleAsync(new PutEtcdConfigRequest(n), ct);` преобразование ошибок: `EtcdConfigValidationException` → `WorkerCountValidationException`, `EtcdQuorumGuardException` → пробросить, прочие → Failed(503).
    4. Иначе: `var key = WorkerCountKeys.CountKey(type);` прочитать `GetAsync` с failover по `endpoints`; построить `TxnRequest.Of([current is { } kv ? TxnCompare.ModRevisionEqual(key, (long)kv.ModRevision) : TxnCompare.NotExists(key)], [new TxnOp.Put(key, n.ToString(CultureInfo.InvariantCulture), null)])`; `EtcdLeaderEndpoint.ResolveAsync(gateway, endpoints, ct)` → `TxnAsync(leader.Value, txn, ct)`; `Succeeded == false` → transient Failed (503); при успехе вернуть `Result<WorkerCountResponse>.Success(new(type, n))`.
  - `ApiModule.cs`: вставить перед `MapGet("/api/admin-panel/workers/{type}"` блок `endpoints.MapPut("/api/admin-panel/workers/{type}/count", async (string type, HttpContext context, CancellationToken ct) => { var handler = context.RequestServices.GetRequiredService<WorkerCountHandler>(); var result = await handler.HandleAsync(type, context.Request.Body, ct); ... })` с разменом ошибок на 404/400/409/503 и `metrics.Track("admin-put-worker-count", GetStatusCode(response));`.
  - `EtcdApiMetrics.cs`: после строки 12 вставить комментарий: `// операция этапа 3: admin-put-worker-count (PUT /api/admin-panel/workers/{type}/count).` (код не менять).

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerCount" > /tmp/stage3-t4-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t4-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 9, Skipped: 0, Total: 9`.
  - Регрессия: полный `DataCluster.EtcdNode.UnitTests` → `Failed: 0, Skipped: 0` (проверка, что новая метрика/маршрут не сломали другие Kestrel-хосты).

**Риски:** (1) добавление маршрута в `ApiModule` может потребовать `WorkerCountHandler` в DI чужого хоста → решается резолвом через `HttpContext.RequestServices` только при запросе; (2) дробное/отрицательное/отсутствующее `count` → решается явным `JsonDocument` + `TryGetInt32`, без зависимости от model binding; (3) параллельный этап 4 правит `ApiModule.cs`/`EtcdApiMetrics.cs` → только вставка нового блока в конец списка маршрутов панели, без перестановки. **Откат:** `git checkout -- ApiModule.cs EtcdApiMetrics.cs`, удалить 3 новых файла.

---

### Task 5: Имплементер `etcdnode` и процесс I выравнивания

**Цель:** Реализовать выбор имплементера по типу, имплементер `etcdnode` (делегирование в существующую машину compositions managed-членов) и лидерский процесс I: не более одного контейнера на тип за тик, несколько типов за тик, `count=0`, идемпотентность и takeover (`11-workers.md` §2/§4, `processes/i-worker-reconcile.md` §1–§5, `processes/enums.md` §11).

**Файлы:**
- Create: `src/DataCluster.EtcdNode.App/Workers/EtcdNodeWorkerImplementer.cs`
- Create: `src/DataCluster.EtcdNode.App/Loops/WorkerReconcileProcess.cs`
- Modify: `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` (аддитивные вставки)
- Modify: `src/DataCluster.EtcdNode.Core/Workers/WorkerCoordinationStore.cs` (аддитивный метод)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeWorkerImplementerTests.cs` (5 тестов)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerReconcileProcessTests.cs` (6 тестов)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessSingleActionTests.cs` (2 теста)

**Interfaces:**
- Consumes: `IWorkerImplementer`, `WorkerImplementerBase`, `WorkerReconcileDecision`, `WorkerReconcileState`, `WorkerReconcileBudget`, `WorkerAttribution`, `WorkerCountKeys`, `WorkerCoordinationStore`, `IManagedServiceDocker`, `MembershipProcess`, `IEtcdGateway`, `EtcdDomainKeys`, `EtcdConfigJson`, `EtcdLeaderEndpoint`, `Result<T>`, `ILogger`.
- Produces:
```csharp
namespace DataCluster.EtcdNode.App.Workers;

public sealed class EtcdNodeWorkerImplementer(
    IEtcdGateway gateway, string[] endpoints, IManagedServiceDocker docker,
    MembershipProcess membership, WorkerReconcileBudget budget,
    WorkerCoordinationStore store, Func<(int ActiveSec, int UnreachableSec)> liveness,
    TimeProvider time, ILogger<EtcdNodeWorkerImplementer> logger)
    : WorkerImplementerBase(store, endpoints[0], liveness, time);
// Type => "etcdnode";

namespace DataCluster.EtcdNode.App.Loops;

public sealed class WorkerReconcileProcess(
    IReadOnlyDictionary<string, IWorkerImplementer> implementers,
    WorkerReconcileBudget budget,
    ILogger<WorkerReconcileProcess> logger)
{
    public Task<Result> TickAsync(CancellationToken ct);
}
```
- Аддитивные методы и свойство в `MembershipProcess`:
  - `public string? LastStructuralOp { get; private set; }` (сброс `null` в начале `TickAsync`, `AddOneAsync`, `RemoveOneAsync`; значения `"add"`, `"remove"`, `"promote"` выставляются перед успешными возвратами в `AddAsync`, `RemoveAsync`, `PromoteAsync`);
  - `public async Task<Result> AddOneAsync(CancellationToken ct)` — свежие чтения (status, member list, `/etcd/config`, `/etcd/nodes/`), при `PROVISIONING` → `ResumeAsync`, при `managed.Count < config.Nodes` → существующий приватный `AddAsync`, иначе `Result.Success()`;
  - `public async Task<Result<string?>> RemoveOneAsync(CancellationToken ct)` — свежие чтения, при `managed.Count > config.Nodes` → `PickRemoveCandidate` + `QuorumRemoveGuard` → существующий приватный `RemoveAsync`, возвращает имя удалённого экземпляра; иначе `Result<string?>.Success(null)`.
- Аддитивный метод в `WorkerCoordinationStore`: `public Task<Result> DeleteHeartbeatAsync(string type, string instance, string endpoint, CancellationToken ct)` → `gateway.DeleteAsync(endpoint, WorkerCoordinationKeys.Heartbeat(type, instance), prefix: false, ct)`.

- [ ] **Шаг 1 (RED): написать 13 тестов и зафиксировать причину падения**
  - `EtcdNodeWorkerImplementerTests` (5):
    1. `CompareDesiredWithFact_MissingOrBrokenConfig_ReturnsDesiredUnknown_WithDockerFact`: `/etcd/config` отсутствует/битой JSON, docker-факт содержит 2 атрибутированных контейнера → `(0, 2, "DESIRED_UNKNOWN")`, действий нет.
    2. `CompareDesiredWithFact_CountsEachContainerOnce_CanonicalOrLegacy_NotHeartbeats`: `/etcd/config` = 2, docker-листинг: 2 контейнера с 3 каноническими метками, 1 с legacy `etcdnode=member`, 1 с обеими метками, 1 чужой без меток, 1 `etcd-seed` без меток → `actual = 4`, `State = "STOP_ONE"`; в etcd засеяны 7 отметок, на решение они не влияют (`I` §2, `11` §3).
    3. `CompareDesiredWithFact_ActualLessDesired_ReturnsStartOne_AndEqualReturnsInSync`: `desired=3, actual=2 → START_ONE`; `desired=2, actual=2 → IN_SYNC`.
    4. `StartOneAsync_RespectsBudgetAndDelegatesToMembership`: при `budget` уже потреблённом `"etcdnode"` → `Result.Success()`, `MembershipProcess` не вызывается; при свободном бюджете → вызван `AddOneAsync`, `budget.IsConsumed("etcdnode") == true`; в том же тесте проверить реальную связку `WorkerReconcileProcess` + `EtcdNodeWorkerImplementer` на ОДНОМ синглтоне `budget` (реестр `["etcdnode"] = real implementer`, `CompareDesiredWithFactAsync` → `START_ONE`) → за тик ровно ОДИН вызов `membership.AddOneAsync` и `budget.IsConsumed("etcdnode") == true` (двойного `TryConsume` нет).
    5. `StopOneAsync_DelegatesToMembershipAndDeletesOnlyStoppedInstanceHeartbeat`: `RemoveOneAsync` возвращает `"etcd-node-00a3-..."` → удалён ключ `/workers/coordination/etcdnode/heartbeats/<instance>`; при `null` heartbeat не удаляется; при уже потреблённом бюджете remove не вызывается.
   - `WorkerReconcileProcessTests` (6, два тестовых имплементера `etcdnode` и `s3worker`, логирующие вызовы в общий список и повторяющие контракт реального имплементера: `StartOneAsync`/`StopOneAsync` сами вызывают `budget.TryConsume(Type)` и при `false` возвращают `Result.Success()` без действия):
     6. `Tick_OneActionPerTypePerTick_MultipleTypesInOneTick`: `etcdnode` `START_ONE`, `s3worker` `START_ONE`, бюджет пуст → вызваны `StartOneAsync` обоих типов, порядок `etcdnode` → `s3worker` (`Ordinal`), по одному вызову на тип; в том же тесте дополнительная проверка на реальной связке `WorkerReconcileProcess` + `EtcdNodeWorkerImplementer` на одном `budget` → ровно одно структурное действие `etcdnode` за тик (без фиктивного имплементера `etcdnode`).
    7. `Tick_BudgetAlreadyConsumedForOneType_SkipsOnlyThatType`: `budget.TryConsume("etcdnode")` до тика → для `etcdnode` действие не вызывается, для `s3worker` вызывается.
    8. `Tick_CountZero_StopsOnePerTickUntilActualZero`: `s3worker` desired=0, actual=3 → тик 1 `STOP_ONE`, тик 2 `STOP_ONE`, тик 3 `STOP_ONE`, тик 4 `IN_SYNC` (без вызовов); `count=0` не затрагивает чужие объекты.
    9. `Tick_DesiredUnknown_NoActions`: `DESIRED_UNKNOWN` → ни `StartOne`, ни `StopOne`.
    10. `Tick_FailedAction_AccumulatesError_DoesNotStopOtherTypes`: `etcdnode.StartOneAsync` возвращает `Result.Failed(...)`, `s3worker` успешно → итог `IsSuccess == false`, оба типа обработаны (ошибка одного типа не роняет другие).
    11. `Tick_Cancellation_StopsBeforeNextType`: отмена в `CompareDesiredWithFactAsync` первого типа → `OperationCanceledException`, второй тип не вызывается.
  - `MembershipProcessSingleActionTests` (2, по образцу `MembershipProcessLeaderEndpointTests.cs`):
    12. `AddOneAsync_WhenBelowConfig_AddsExactlyOneMember_AndSetsLastStructuralOp`: `config.Nodes=4`, `managed=3` (все RUNNING), installationId валиден → одна операция `AddAsync`, `LastStructuralOp == "add"`; при `managed == config.Nodes` → без изменений.
    13. `RemoveOneAsync_WhenAboveConfig_AndQuorumAllows_RemovesExactlyOne_AndSetsLastStructuralOp`: `config.Nodes=2`, `managed=3`, `external=1` → `3+1-1 = 3 ≥ 3`, удалён 1 не-лидер, `LastStructuralOp == "remove"`; при `external=0` → кворум-гвард не даёт удалить, `LastStructuralOp == null`.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t5-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-red-build.log`
  - Ожидаемо: `EXIT=1`, `error CS0246: The type or namespace name 'EtcdNodeWorkerImplementer' could not be found`, `error CS0246: ... 'WorkerReconcileProcess' could not be found`, `error CS1061: 'MembershipProcess' does not contain a definition for 'AddOneAsync'` — причина: новые классы/методы ещё не созданы.

- [ ] **Шаг 2 (GREEN): реализация**
  - `WorkerCoordinationStore.DeleteHeartbeatAsync`: один `gateway.DeleteAsync` по точному ключу `WorkerCoordinationKeys.Heartbeat(type, instance)` (`prefix: false`).
  - `MembershipProcess`: только вставки новых строк — свойство `LastStructuralOp`; `LastStructuralOp = null;` в начале `TickAsync` (строка 37) и в началах `AddOneAsync`/`RemoveOneAsync`; `LastStructuralOp = "add";` перед `return Result.Success();` в `AddAsync` (267), `"remove"` в `RemoveAsync` (400), `"promote"` в `PromoteAsync` (327, 338); новые публичные `AddOneAsync`/`RemoveOneAsync` в конце класса, переиспользующие приватные `GetFailoverAsync`, `RangeFailoverAsync`, `StatusFailoverAsync`, `MemberListFailoverAsync`, `AddAsync`, `RemoveAsync`, `ResumeAsync`, `EtcdContourMembers.Build`, `MembershipDecisions.PickRemoveCandidate`, `MembershipDecisions.QuorumRemoveGuard` (без копирования их логики).
  - `EtcdNodeWorkerImplementer`:
    - `Type => "etcdnode"`.
    - `CompareDesiredWithFactAsync`: читать `/etcd/config` failover; `EtcdConfigJson.Parse` → `desired` (при null/`IsSuccess == false` → `DESIRED_UNKNOWN`); прочитать `ListContainersAsync("", all: true, ct)`, посчитать контейнеры, для которых `WorkerAttribution.IsAttributed(c.Labels, "etcdnode") || WorkerAttribution.IsLegacyEtcdNode(c.Labels)` (каждый ровно один раз); вернуть `WorkerReconcileDecision(desired, actual, state)` по правилу `I` §2.
    - `StartOneAsync`: `if (!budget.TryConsume(Type)) return Result.Success(); return await membership.AddOneAsync(ct);`
    - `StopOneAsync`: `if (!budget.TryConsume(Type)) return Result.Success(); var removed = await membership.RemoveOneAsync(ct); if (!removed.IsSuccess) return Result.Failed(removed.Error!); if (removed.Value is { Length: > 0 } instance) await store.DeleteHeartbeatAsync(Type, instance, endpoints[0], ct); return Result.Success();`
    - `GetAddressAndStatusAsync` — унаследован от `WorkerImplementerBase`.
  - `WorkerReconcileProcess.TickAsync`: `foreach (var type in implementers.Keys.OrderBy(t => t, StringComparer.Ordinal))` → `ct.ThrowIfCancellationRequested()`, `impl.CompareDesiredWithFactAsync(ct)`; при error логировать и продолжить (`failed = true`); если `State` не `START_ONE`/`STOP_ONE` → `continue`; `if (budget.IsConsumed(type)) continue;` (процесс ТОЛЬКО проверяет бюджет, списание — исключительно в `StartOneAsync`/`StopOneAsync` имплементера и в `structuralOpProbe` для membership-фазы); выполнить `StartOneAsync`/`StopOneAsync`; при ошибке логировать `"worker reconcile failed: type={Type}, operation={State}, reason={Message}"` без значений env/секретов (`I` §5) и продолжить; итог `failed ? Result.Failed(...) : Result.Success()`.

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~EtcdNodeWorkerImplementer|FullyQualifiedName~WorkerReconcileProcess|FullyQualifiedName~MembershipProcessSingleAction" > /tmp/stage3-t5-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 13, Skipped: 0, Total: 13`.
  - Регрессия: полный `DataCluster.EtcdNode.UnitTests` → `Failed: 0, Skipped: 0`.

**Риски:** (1) двойное структурное действие для `etcdnode` в одном тике (membership-фаза + процесс I) → общий `WorkerReconcileBudget`, который member-фаза потребляет через `LeaderTick.structuralOpProbe` (Task 6), а `EtcdNodeWorkerImplementer` проверяет в `StartOneAsync`/`StopOneAsync`; (2) `EtcdNodeWorkerImplementer` может начать удалять `etcdnode` при `count=0` в обход кворума → `RemoveOneAsync` повторяет `QuorumRemoveGuard`, а `PUT` с нарушением кворума отвергается 409 (Task 4); (3) неатрибутированные/чужие контейнеры могут быть задеты → `ListContainersAsync` только читает, удаление идёт через `MembershipProcess.RemoveAsync` с `etcdnode=member` и свежим member list. **Откат:** удалить 2 новых файла и 3 тест-файла, `git checkout -- MembershipProcess.cs WorkerCoordinationStore.cs`.

---

### Task 6: Подключение процесса I и DI к лидерскому тику

**Цель:** Включить фазу `Workers` в лидерский `ReconcileLoop` под `/etcd/leader` перед фазой `Coordination` (канон `08-operability.md` §1), связать бюджет с membership-фазой и зарегистрировать все сервисы в DI — строго аддитивно.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs` (вставки)
- Modify: `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs` (вставки)
- Modify: `src/DataCluster.EtcdNode.App/Program.cs` (вставки DI)
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickTests.cs` (4 вставки по одной строке)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickReconcileTests.cs` (2 теста)

**Interfaces:**
- Consumes: `WorkerReconcileProcess`, `WorkerReconcileBudget`, `EtcdNodeWorkerImplementer`, `IWorkerImplementer`, `WorkerCountHandler`, `PutEtcdConfigHandler`, `MembershipProcess.LastStructuralOp`, `LeaderTickPhases`, `LeaderTick`.
- Produces: 8-й delegate `Workers` в `LeaderTickPhases` (перед `Coordination`), необязательные параметры `budget`/`structuralOpProbe` у `LeaderTick`, DI-реестр `IReadOnlyDictionary<string, IWorkerImplementer>` с единственной записью `["etcdnode"]` (запись `["s3worker"]` добавляется аддитивно в этапе 6).

- [ ] **Шаг 1 (RED): написать 2 теста и зафиксировать причину падения**
  - `LeaderTickReconcileTests` (2):
    1. `LeaderTick_RunsWorkersBeforeCoordination_AndResetsBudget_AndProbesMembershipOp`: передать `budget` и `structuralOpProbe` с реальной проводкой из `ReconcileLoop`: `() => lastStructuralOp is not null ? "etcdnode" : null`, перебирая `lastStructuralOp` по значениям `"add"`, `"remove"`, `"promote"` (по одному `RunAsync` на каждое); все 8 делегатов записывают имя в `List<string>`, внутри `Workers` проверить `budget.IsConsumed("etcdnode") == true` (а не потребление имени операции); после `RunAsync` порядок первых фаз `"facts","membership","supervisor","password","api-tls","services","workers","coordination"`, `result.IsSuccess == true`; повторный `RunAsync` с `lastStructuralOp = null` видит `budget.IsConsumed("etcdnode") == false` (сброс в начале тика).
    2. `LeaderTick_CancelledInWorkers_DoesNotCallCoordination`: delegate `Workers` возвращает `Result.Failed(new OperationCanceledException("workers canceled"))` → `RunAsync` бросает `OperationCanceledException` с этим сообщением, `Coordination` не вызывается.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t6-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t6-red-build.log`
  - Ожидаемо: `EXIT=1`, `error CS1729: 'LeaderTickPhases' does not contain a constructor that takes 8 arguments` — причина: позиционный `record` `LeaderTickPhases` ещё не имеет 8-го параметра `Workers`.

- [ ] **Шаг 2 (GREEN): аддитивная интеграция**
  - `LeaderTick.cs`: (а) в `LeaderTickPhases` перед строкой `Func<CancellationToken, Task<Result>> Coordination);` вставить `Func<CancellationToken, Task<Result>> Workers,`; (б) в primary constructor добавить `WorkerReconcileBudget? budget = null, Func<string?>? structuralOpProbe = null` (`structuralOpProbe` возвращает ТИП воркера, например `"etcdnode"`, а не имя операции); (в) в начале `RunAsync` после `var errors = new List<Exception>();` вставить `budget?.Reset();`; (г) после `await RunPhaseAsync("membership", ..., ct, errors);` вставить `if (structuralOpProbe?.Invoke() is { } consumedType) budget?.TryConsume(consumedType);` (единственное списание за membership-фазу); (д) перед `await RunPhaseAsync("coordination", phases.Coordination, ct, errors);` вставить `await RunPhaseAsync("workers", phases.Workers, ct, errors); ThrowIfCancellation(ct);`.
  - `LeaderTickTests.cs`: в каждом из 4 вызовов `new LeaderTickPhases(...)` вставить строку `_ => Task.FromResult(Result.Success()),` перед существующим 7-м делегатом `Coordination` `_ => Task.FromResult(Result.Success())),` (строки 35, 69, 97, 124 на `f02fe2d`).
  - `ReconcileLoop.cs`: (а) добавить параметры конструктора `WorkerReconcileBudget budget,` и `WorkerReconcileProcess workers,` после `WorkerCoordinationProcess coordination,`; (б) в `new LeaderTickPhases(...)` вставить `workers.TickAsync,` перед `coordination.TickAsync),`; (в) в `new LeaderTick(...)` добавить в конец аргументы `budget: budget, structuralOpProbe: () => membership.LastStructuralOp is not null ? "etcdnode" : null` (преобразование имён `"add"`/`"remove"`/`"promote"` в тип воркера `"etcdnode"`).
  - `Program.cs` (после регистрации `AdminPanelWorkersHandler`, строка 285, только новые строки):
    - `builder.Services.AddSingleton<WorkerReconcileBudget>();`
    - `builder.Services.AddSingleton(sp => new EtcdNodeWorkerImplementer(sp.GetRequiredService<IEtcdGateway>(), localEndpoints, sp.GetRequiredService<IManagedServiceDocker>(), sp.GetRequiredService<MembershipProcess>(), sp.GetRequiredService<WorkerReconcileBudget>(), sp.GetRequiredService<WorkerCoordinationStore>(), () => (sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Workers.ActiveSec, sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Workers.UnreachableSec), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILoggerFactory>().CreateLogger<EtcdNodeWorkerImplementer>()));`
    - `builder.Services.AddSingleton<IReadOnlyDictionary<string, IWorkerImplementer>>(sp => new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal) { ["etcdnode"] = sp.GetRequiredService<EtcdNodeWorkerImplementer>() });`
    - `builder.Services.AddSingleton(sp => new WorkerReconcileProcess(sp.GetRequiredService<IReadOnlyDictionary<string, IWorkerImplementer>>(), sp.GetRequiredService<WorkerReconcileBudget>(), sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerReconcileProcess>()));`
    - `builder.Services.AddSingleton(sp => new WorkerCountHandler(sp.GetRequiredService<IEtcdGateway>(), localEndpoints, sp.GetRequiredService<PutEtcdConfigHandler>(), sp.GetRequiredService<TimeProvider>()));`
  - Порядок существующих фаз и строк регистрации не менять (пересечение с этапом 4).

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~LeaderTick" > /tmp/stage3-t6-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t6-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 8, Skipped: 0, Total: 8` (4 `LeaderTickTests` + 2 `LeaderTickCoordinationTests` + 2 новых).
  - Регрессия: полный `DataCluster.EtcdNode.UnitTests` → `EXIT=0`, `Failed: 0, Passed: 616, Skipped: 0, Total: 616`.

**Риски:** (1) при MERGE с этапом 4 новый delegate `Workers` может оказаться после добавленных этапом 4 фаз → сохранять порядок «I перед J» и не переставлять строки этапа 4; при конфликте доложить лиду; (2) `structuralOpProbe` читает `MembershipProcess.LastStructuralOp` сразу после membership-фазы, поэтому при отказе membership-фазы бюджет не расходуется; (3) тип `s3worker` зарегистрирован в `WorkerTypes.All`, но не имеет имплементера до этапа 6 → `PUT .../workers/s3worker/count` работает, процесс I на этом типе действий не выполняет (зафиксировано в §1.3 и §7). **Откат:** `git checkout --` четырёх изменённых файлов, удалить тест-файл.

---

### Task 7: Интеграционные тесты на живом контуре EtcdNode

**Цель:** Подтвердить на реальных контейнерах `datacluster/etcdnode:dev` с auth etcd и mTLS-гранью: операцию `PUT /api/admin-panel/workers/{type}/count` для обоих типов, коды 200/400/404/409/503, RMW/запись на URL лидера, авторизацию по CN и полную own-only чистку (`07-api.md` §2, `09-api-sections.md` §2/§6, `00-etcd-contract.md` §6.2).

**Файлы:**
- Create: `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerCountEndpointTests.cs` (4 теста)

**Interfaces:**
- Consumes: `EtcdNodeEnvironment` (`[Collection(EtcdNodeCollection.Name)]`, `Endpoint`, `Gateway`, `ApiCaPem`, `ApiCaKeyPem`, `CreateApiClientWithCert`, `CreateApiClient`), `TestPki.IssueCertificate`, `EtcdDomainKeys.ConfigKey`, `WorkerCountKeys.CountKey("s3worker")`.
- Ограничение фикстуры: `EtcdNodeEnvironment.BuildNode` монтирует несуществующий `unix:///run/etcdnode-no-docker.sock` (`EtcdNodeEnvironment.cs:137-140`) — агенты НЕ имеют docker-доступа, поэтому в этой фикстуре НЕ проверяется создание/удаление контейнеров выравниванием; выравнивание проверяется юнитами Task 5 (имплементеры + фейковый Docker) и будет проверено на живом контуре с docker.sock в этапе 6/14. `/etcd/config` в фикстуре не пишется (3 внешних узла, `external = 3`); `409` по гварду кворума проверяется юнитом Task 4 (где `external = 2`), а не в этой фикстуре.

- [ ] **Шаг 1 (GREEN/verify): написать 4 теста**
  - RED-фаза не применяется: тесты пишутся после Tasks 1–6, ожидать `CS0246` невозможно; проверка строится на свежем Release-образе в Шаге 2.
  - 1. `AdminPanelCert_PutWorkersEtcdnodeCount_200_UpdatesEtcdConfig_PreservesCreatedUnix`: CN `adminpanel`; `PUT .../workers/etcdnode/count` `{"count":3}` → 200 `{"type":"etcdnode","count":3}`, `/etcd/config` = `{"nodes":3,"created_unix":T}`; второй `PUT {"count":2}` → 200, `created_unix` сохранён, `/workers/counts/etcdnode` отсутствует (успех txn на URL лидера при включённом auth); в `finally` удалить `/etcd/config` и ассерт чистоты (`GetAsync` → `null`).
  - 2. `AdminPanelCert_PutWorkersS3WorkerCount_200_WritesCountKey_Rmw`: `PUT .../workers/s3worker/count` `{"count":2}` → 200 `{"type":"s3worker","count":2}`, `/workers/counts/s3worker` == `"2"`; повтор `{"count":0}` → 200, ключ == `"0"`; в `finally` удалить `/workers/counts/s3worker` и ассерт чистоты (ключ отсутствует). Контейнеров `s3worker` не создаётся (имплементер зарегистрирован в этапе 6).
  - 3. `AdminPanelCert_PutWorkersCount_InvalidBody_400_UnknownType_404`: `{"count":-1}`, `{"count":1.5}`, `{}`, `not-json` → 400; `/api/admin-panel/workers/unknown/count` `{"count":1}` → 404; ни один ключ не создан.
  - 4. `ForeignCn_403_NoCert_401_OnWorkersCountPut`: CN `etcdnode` и CN `s3worker` → 403, без серта → 401 (`09-api-sections.md` §2/§6).
  - Каждый тест использует короткий поллинг до 30 с (шаг 1 с) при чтении etcd после записи, без фиксированного `sleep`; GUID-префиксов для ключей `/workers/counts/s3worker` нет (ключ один, поэтому чистка в `finally` обязательна и ассертится); контейнеры/тома/сеть и телеметрия — `EtcdNodeEnvironment.DisposeAsync`.

- [ ] **Шаг 2 (GREEN/verify): прогон на свежем Release-образе**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t7-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7-green-build.log` → `EXIT=0`.
  - Пересборка образа: `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/stage3-t7-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7-e2eprepare.log` → `EXIT=0`, `[PHASE] e2e-prepare: done in ...`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerCountEndpointTests" > /tmp/stage3-t7-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 4, Skipped: 0, Total: 4`.
  - Зачистка snapshot-методом §6.2 после серии, лог `/tmp/datacluster-stage3-cleanup-task7.log`, три `DIFF_*_EXIT=0`.

**Риски:** (1) `/etcd/config`, записанный тестом, влияет на поведение агентов в общей фикстуре (managed-доводка) → тест пишет только `nodes=3`/`2` при `external=3`: гвард кворума соблюдён, а `AddAsync` (`MembershipProcess.cs:102-103`) прерывается до `member add` на `driver.ListNodeObjectsAsync` (`MembershipProcess.cs:138-140`) из-за отсутствия docker-доступа в фикстуре (`EtcdNodeEnvironment.cs:137-140`), поэтому структурных операций нет; в `finally` ключ удаляется; (2) `/workers/counts/s3worker` — общий ключ серии → удаляется в `finally` обоими тестами, ассерт чистоты; (3) недоступность registry/образа — обход только через `/tmp`. **Откат:** удалить тест-файл; образ `datacluster/etcdnode:dev` пересобирается из кода ветки по завершении этапа.

---

### Task 8: Финальные гейты этапа 3

**Цель:** Прогнать полный гейт EtcdNode-кода из трёх серий на свежем Release, зафиксировать телеметрию и итоговый объём изменений, без скипов и без изменения бюджетов.

**Файлы:** нет (только логи `/tmp/datacluster-stage3-*`).

- [ ] **Шаг 1. Release-сборка (отдельная команда)**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage3-gate-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-gate-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
- [ ] **Шаг 2. Все 7 юнит-серий (отдельные команды, `--no-build`)**
  `for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo > "/tmp/datacluster-stage3-unit-$p.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage3-unit-$p.log"; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' "/tmp/datacluster-stage3-unit-$p.log" > "/tmp/datacluster-stage3-unit-$p-check.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage3-unit-$p-check.log"; done > /tmp/datacluster-stage3-unit-loop.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-unit-loop.log`
  → 7 логов `EXIT=0`, 7 `grep`-проверок `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`); ожидаемые счётчики: `70 / 92 / 128 / 28 / 616 / 177 / 160` = **1271**.
- [ ] **Шаг 3. `DataCluster.E2ePrepare` (отдельная команда)**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage3-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-e2eprepare.log` → `EXIT=0`, `[PHASE] e2e-prepare: done in …`, publish на хосте, в образ — только артефакты.
- [ ] **Шаг 4. Интеграции AdminPanel + зачистка**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage3-int-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-adminpanel.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+12, Skipped:[[:space:]]+0, Total:[[:space:]]+12' /tmp/datacluster-stage3-int-adminpanel.log > /tmp/datacluster-stage3-int-adminpanel-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-adminpanel-check.log` → `EXIT=0`, `grep`-проверка `EXIT=0`; зачистка по §6.2.
- [ ] **Шаг 5. Интеграции EtcdNode + зачистка**
  Полная серия: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage3-int-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-etcdnode.log` → серия запущена, все счётчики и артефакты зафиксированы в логе; известные 4 фейла вне области этапа 3 на базе `f02fe2d` (`stage-2/lead-log.md:170-175`: 3 × `etcdnode-live-leader-env` из-за чужого живого контура `etcd-node-8e52-*`, 1 × `SeedBootstrapIntegrationTests` с захардкоженным `notBefore`) НЕ чинить, а зафиксировать с тестом/командой/коммитом/ошибкой/артефактами; новых фейлов нет; зачистка по §6.2.
  Отдельный измеримый гейт новых тестов: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerCountEndpointTests" > /tmp/datacluster-stage3-int-etcdnode-worker-count.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-etcdnode-worker-count.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+4, Skipped:[[:space:]]+0, Total:[[:space:]]+4' /tmp/datacluster-stage3-int-etcdnode-worker-count.log > /tmp/datacluster-stage3-int-etcdnode-worker-count-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-etcdnode-worker-count-check.log` → `EXIT=0` и `grep`-проверка `EXIT=0`; зачистка по §6.2.
- [ ] **Шаг 6. Итоговая проверка объёма изменений**
  `git status --porcelain > /tmp/datacluster-stage3-gate-status.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-gate-status.log` → только файлы из §1.2–§1.3 и артефакты `docs/.../stage-3/`; `AGENTS.md`, `spec.md`, ВЕСЬ `arch/**`, `memory.md` отсутствуют.

**Риски:** фейл вне области этапа 3 — отдельная задача, в этом проходе не разбирается (фиксируются тест, команда, коммит, ошибка, артефакты); тяжёлые прогоны согласовываются лидом с главным лидом; план лишь перечисляет команды и ожидаемые счётчики. **Откат:** `git checkout --` по списку §1.3 + удаление файлов §1.2; повторный прогон гейтов.

---

## Гейты и команды проверки

Точные команды по `README.md:33-57`, `AGENTS.md` («EtcdNode-код — гейт из трёх серий»), `TESTS.md` §1–§4. Все команды запускаются **только в фоне**, полный вывод пишется в файл (без `tail`/`head`/фильтрации), ожидание ≤ 30 с, env-префикс указывается при самой команде, сборка и тесты — двумя ОТДЕЛЬНЫМИ командами, тесты — только с `--no-build`. Тяжёлые прогоны лид согласовывает с главным лидом; план лишь перечисляет команды и ожидаемые счётчики.

### 6.1. Порядок гейтов и команды

| № | Фаза | Команда (полный лог в файл) | Критерий |
|---|---|---|---|
| 1 | Release-сборка | `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage3-gate-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-gate-build.log` | `EXIT=0`, `0 Warning(s)`, `0 Error(s)` |
| 2 | 7 юнит-серий | `for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo > "/tmp/datacluster-stage3-unit-$p.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage3-unit-$p.log"; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' "/tmp/datacluster-stage3-unit-$p.log" > "/tmp/datacluster-stage3-unit-$p-check.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage3-unit-$p-check.log"; done > /tmp/datacluster-stage3-unit-loop.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-unit-loop.log` | 7 логов `EXIT=0` и 7 `grep`-проверок `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`); счётчики `70 / 92 / 128 / 28 / 616 / 177 / 160` = **1271** |
| 3 | E2E-подготовка | `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage3-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-e2eprepare.log` | `EXIT=0`, `[PHASE] e2e-prepare: done in … s — tests can be run`; publish на хосте, в образ — только артефакты |
| 4 | Интеграции AdminPanel | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage3-int-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-adminpanel.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+12, Skipped:[[:space:]]+0, Total:[[:space:]]+12' /tmp/datacluster-stage3-int-adminpanel.log > /tmp/datacluster-stage3-int-adminpanel-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-adminpanel-check.log` | `EXIT=0` и `grep`-проверка `EXIT=0` (`Failed: 0`, `Skipped: 0`, `Passed: 12`) |
| 5 | Интеграции EtcdNode (полная серия + гейт Task 7) | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage3-int-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-etcdnode.log` и отдельно `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerCountEndpointTests" > /tmp/datacluster-stage3-int-etcdnode-worker-count.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-etcdnode-worker-count.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+4, Skipped:[[:space:]]+0, Total:[[:space:]]+4' /tmp/datacluster-stage3-int-etcdnode-worker-count.log > /tmp/datacluster-stage3-int-etcdnode-worker-count-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage3-int-etcdnode-worker-count-check.log` | Полная серия фиксирует все счётчики/артефакты; известные 4 внеобластных фейла (`3 × etcdnode-live-leader-env`, `1 × SeedBootstrapIntegrationTests`, `stage-2/lead-log.md:170-175`) зафиксированы с тестом/командой/артефактами и не чинятся, новых фейлов нет; отдельный гейт `EXIT=0` и `grep`-проверка `EXIT=0` (`Failed: 0`, `Passed: 4`, `Skipped: 0`) |

### 6.2. Полная зачистка после КАЖДОЙ серии (own-only)

Ручной гейт — страховочный, основной механизм — полный teardown внутри каждого теста (`finally`/`IAsyncDisposable`, GUID-имена, ассерт чистоты). После каждой серии 2, 4, 5 выполнить snapshot-зачистку, не затрагивая чужой живой контур (`startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, сети `datacluster-contour`, `startup-panel_default`):

```bash
# до серии: сохранить список объектов; после финальной строки прогона:
docker ps -aq > /tmp/datacluster-stage3-before-<series>.ids
docker volume ls -q > /tmp/datacluster-stage3-before-<series>.vols
docker network ls -q > /tmp/datacluster-stage3-before-<series>.nets
# … запуск серии …
docker ps -aq > /tmp/datacluster-stage3-after-<series>.ids
docker volume ls -q > /tmp/datacluster-stage3-after-<series>.vols
docker network ls -q > /tmp/datacluster-stage3-after-<series>.nets
: > /tmp/datacluster-stage3-cleanup-<series>.log
comm -13 <(sort /tmp/datacluster-stage3-before-<series>.ids) <(sort /tmp/datacluster-stage3-after-<series>.ids) > /tmp/datacluster-stage3-new-<series>.ids
if [ -s /tmp/datacluster-stage3-new-<series>.ids ]; then xargs docker rm -f < /tmp/datacluster-stage3-new-<series>.ids >> /tmp/datacluster-stage3-cleanup-<series>.log 2>&1; fi
comm -13 <(sort /tmp/datacluster-stage3-before-<series>.vols) <(sort /tmp/datacluster-stage3-after-<series>.vols) > /tmp/datacluster-stage3-new-<series>.vols
if [ -s /tmp/datacluster-stage3-new-<series>.vols ]; then xargs docker volume rm < /tmp/datacluster-stage3-new-<series>.vols >> /tmp/datacluster-stage3-cleanup-<series>.log 2>&1; fi
comm -13 <(sort /tmp/datacluster-stage3-before-<series>.nets) <(sort /tmp/datacluster-stage3-after-<series>.nets) > /tmp/datacluster-stage3-new-<series>.nets
if [ -s /tmp/datacluster-stage3-new-<series>.nets ]; then xargs docker network rm < /tmp/datacluster-stage3-new-<series>.nets >> /tmp/datacluster-stage3-cleanup-<series>.log 2>&1; fi
docker ps -aq > /tmp/datacluster-stage3-after-cleanup-<series>.ids
docker volume ls -q > /tmp/datacluster-stage3-after-cleanup-<series>.vols
docker network ls -q > /tmp/datacluster-stage3-after-cleanup-<series>.nets
for k in ids vols nets; do
  diff -u <(sort "/tmp/datacluster-stage3-before-<series>.$k") \
          <(sort "/tmp/datacluster-stage3-after-cleanup-<series>.$k") \
    >> /tmp/datacluster-stage3-cleanup-<series>.log 2>&1
  echo "DIFF_$k_EXIT=$?" >> /tmp/datacluster-stage3-cleanup-<series>.log
done
```

Критерий зачистки: три строки `DIFF_ids_EXIT=0`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0` и пустой `diff`-вывод.

### 6.3. Телеметрия, изоляция и ограничения

- Все логи прогонов — `/tmp/datacluster-stage3-*`; логи статических фаз E2ePrepare — `/tmp/datacluster-e2e-static-process-*.log` с `[PHASE]` и таймингом. Любая фаза дольше 60 с → автоматический сбор docker-логов/inspect своих контейнеров и строка `[PHASE]` в журнале (даже на зелёном прогоне).
- Docker-логи и `inspect` всех контейнеров серии снимаются в teardown ДО любого удаления; артефакты — `/tmp/datacluster-*`. Упавший сценарий сохраняет свои контейнеры/тома/сети для разбора. **Перезапуск упавших тестов для выяснения «что было» запрещён без согласия** — повтор только после полного анализа логов и формулировки всех причин.
- Динамические host-порты (без литералов), GUID во всех именах, own-only чистка, бюджет бутстрапа фикстур ≤ 100 с, таймауты/бюджеты не меняются, скипов нет (`Skip = 0` в каждом отчёте).
- Фейлы вне области этапа 3 — отдельная задача, в текущем проходе не разбираются: фиксируются тест, команда, коммит, ошибка, артефакты.
- При недоступности `192.168.0.1:5000`, `api.nuget.org`, Docker Hub/MCR или прав на каталоги — обход только через `/tmp` (`NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`, `DOCKER_CONFIG` с симлинком `cli-plugins`, временный `NuGet.offline.config` с `-p:RestoreConfigFile=... -p:NuGetAudit=false`, временный Dockerfile); файлы репозитория не меняются, версии пакетов не меняются, результат гейта не подменяется; факт и причина обхода фиксируются в журнале.

### 6.4. Что проверено на коммите `f02fe2d`, а что нет

**Проверено чтением и инспекцией среды:**
- `README.md:33-57` — точные команды Release-сборки, 7 юнит-проектов, `DataCluster.E2ePrepare`, 2 интеграционных проекта; `AGENTS.md` — правило трёх серий, `--no-build`, зачистка, телеметрия, `/tmp`-обход; `TESTS.md` §1–§4; `TASKS.md` §5–§7; `REVIEW.md` §3–§5.
- Канон `arch/etcdnode/**`: `00-etcd-contract.md` (§1, §2, §5, §6, §6.2), `07-api.md` (§1–§4), `08-operability.md` (§1, §2, §4, §5), `09-api-sections.md` (§1, §2, §5, §6), `11-workers.md` (§1–§5), `12-worker-coordination.md` (§1–§3), `processes/enums.md` (§9–§13), `processes/i-worker-reconcile.md`, `processes/j-worker-coordination.md`, `processes/e-services.md`, `processes/a-membership.md`, `processes/b-node-supervisor.md`.
- Код этапа 2 (`WorkerCoordinationKeys`, `WorkerCoordinationStore`, `WorkerStatus`, `WorkerCoordinationProcess`, `AdminPanelWorkersHandler`, `ApiModule`, `LeaderTick`, `ReconcileLoop`, `Program`) и тесты (`LeaderTickTests.cs:20,52,83,110`, `AdminPanelWorkersRouteTests.cs`, `PutEtcdConfigHandlerTests.cs`, `FakeEtcdGateway.cs`, `EtcdNodeEnvironment.cs:137-140`, `AdminPanelWorkersEndpointTests.cs`, `KeyContractTests.cs`).
- `git status --porcelain` на `f02fe2d` — чистое рабочее дерево, HEAD = `f02fe2d`, ветка `feat-s3worker-stage-3`.
- Среда (`/tmp/stage3-lead/logs/env-check.log`): dotnet `11.0.100`, docker `29.10.2`; локальные образы `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`, `owns3:dev`, `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` на месте; чужой живой контур не трогать.
- Базовые счётчики этапа 2 из `stage-2/lead-log.md` и `stage-2/plan.md`: `70/89/128/28/578/177/160` = 1230 юнитов, `12` AdminPanel-интеграций, `99` EtcdNode-интеграций.

**НЕ проверено (выполняется при реализации/гейтах):**
- Сами сборки и тесты на этапе планирования не запускались (не создавать артефакты и не затрагивать чужой живой контур).
- Реальные счётчики `Passed` после добавления 41 юнит- и 4 интеграционных тестов.
- Доступность registry `192.168.0.1:5000` и `api.nuget.org` в момент гейта; отсутствие нестабильных тестов.
- Поведение живых агентов с новым кодом (роутинг `PUT` на URL лидера при auth, запись `/workers/counts/s3worker`, работа `WorkerReconcileProcess` в контуре с docker.sock) — проверяется Task 7, этапом 6 и итоговыми гейтами.
- Итоговый MERGE с параллельным этапом 4 (порядок аддитивных вставок в `ApiModule.cs`, `EtcdApiMetrics.cs`, `Program.cs`, `LeaderTick.cs`, `ReconcileLoop.cs`, `LeaderTickTests.cs`) — проверяется лидом при слиянии треков.

## Риски, откат, непроверенное

| Риск | Последствие | Обнаружение | Митигация / откат |
|---|---|---|---|
| Параллельный этап 4 меняет те же общие файлы регистрации | Конфликт слияния, потеря строки | `git diff` при мерже треков | Только аддитивные вставки (§1.3, §2.3); если выявлена необходимость неаддитивной правки — остановиться и доложить точное место лиду; откат по `git checkout --` своего списка файлов |
| Двойное структурное действие для `etcdnode` за тик (membership-фаза + процесс I) | Лишний add/remove контейнера за тик, просадка кворума | Тесты Task 5 №6–7, Task 6 №1 | Общий `WorkerReconcileBudget` + `MembershipProcess.LastStructuralOp` → `LeaderTick.structuralOpProbe`; откат — отключить фазу `Workers` в `LeaderTick` |
| Тестовый контур EtcdNode не имеет docker.sock | Интеграционная проверка создания контейнеров невозможна | `EtcdNodeEnvironment.cs:137-140` | Интеграция Task 7 проверяет только API/etcd; выравнивание — юниты Task 5 с фейковым Docker; живой контур с docker.sock — этапы 6/14 |
| Счётчик `actual` по отметкам вместо docker-факта | Разовая потеря отметки вызывает лишний старт контейнера | Тест Task 5 №2 | `CompareDesiredWithFactAsync` считает только атрибутированные docker-контейнеры (`11` §3, `I` §2) |
| Отметка удалённого экземпляра остаётся в etcd | Панель показывает `STALE`/`UNREACHABLE` для несуществующего воркера | Тест Task 5 №5 | `StopOneAsync` вызывает `WorkerCoordinationStore.DeleteHeartbeatAsync` для удалённого экземпляра |
| Добавление `Labels` в `ContainerSpec` задевает legacy-метку `etcdnode=member` | Отказ `HasMemberLabel`, слом авто-замены | Тесты Task 3 №1, №4–6; регрессия юнитов | Legacy-пара сохраняется и объединяется с новым словарём; `HasMemberLabel` не меняется |
| `PUT .../count` с невалидным JSON-телом возвращает 500 вместо 400 | Несоответствие `07` §2 | Тесты Task 4 №5, Task 7 №3 | Явный `JsonDocument.ParseAsync` + `catch (JsonException)` → `WorkerCountValidationException` (400) |

**Откат этапа целиком:** `git checkout --` по списку §1.3, удалить файлы §1.2, повторить сборку и 7 юнит-серий на чистой базе `f02fe2d`. Необратимых миграций, удаления данных или изменения бюджетов этап 3 не выполняет.
