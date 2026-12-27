# План этапа 2: автоматическая ротация сертов managed-узлов `etcdnode` и приоритеты лидера

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (рекомендуется) или superpowers:executing-plans. Шаги используют чек-лист `- [ ]`.

**Goal:** Довести канон процесса L до этапа 2 и реализовать строго последовательную автоматическую ротацию сертов managed-узлов `etcdnode` по одному с приоритетом (начатая замена → операции состава/надзора → новые кандидаты), непрерываемостью при takeover и сериализацией по типу `etcdnode`, покрыть юнит и интеграционными тестами.

**Architecture:** Канон правится до кода в `arch/etcdnode/processes/l-etcdnode-server-cert.md` (фундамент `08-operability.md` §1 и R8 уже принят и НЕ трогается). Реализация не вводит новых статус-ключей, клеймов и бюджетов: состояние ротации вычисляется по факту ключей `/etcd/nodes/**`, `/etcd/api/**`, `/workers/api_tls/servers/etcdnode/**`, member list и docker-объектов; операция ротации — существующая полная замена managed-члена через `MembershipProcess` (A2/A3/A5/A6, B), новая фаза лидерского тика ограничена общим `WorkerReconcileBudget` по типу `etcdnode`.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), xUnit + FluentAssertions, Docker/Testcontainers, etcd v3 HTTP gateway; централизованное версионирование через `Directory.Packages.props`.

**Spec:** `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs/docs/superpowers/2026-12-26-per-node-etcdnode-certs/spec.md` (§3.2, §4, §7 «Этап 2»); черновик обсуждения — `draft.md` в том же worktree (только чтение).

**База и рабочее место:** worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-2`, ветка `feat-per-node-etcdnode-certs-stage-2`, HEAD `ae793b6` («Фундамент: приоритет лидера и тревога R8 в 08-operability.md»). НЕ коммитить, НЕ пушить, НЕ мержить; править ТОЛЬКО этот worktree и ТОЛЬКО `stage-2/plan.md` (для субагента-планировщика); исполнители задач правят только файлы своей задачи.

## Global Constraints

- Источник истины — `arch/`; канон до кода; `arch/etcdnode/08-operability.md` НЕ править (приоритет, сериализация и R8 уже зафиксированы в фундаменте на `ae793b6`).
- Одна структурная операция за раз на тип `etcdnode`; параллельная или конвейерная замена нескольких узлов `etcdnode` запрещена; `managed` — способ управления, не тип; seed и внешние узлы в ротации не участвуют.
- Приоритет цикла лидера: (1) довести до конца начатую замену (непрерываема), (2) операции состава/надзора и выравнивание процесса I, (3) новые кандидаты на ротацию (OQ-1 закрыт подтверждением лида задачи — §7.3).
- Признак полного восстановления — все 5 условий спеки §4.2; следующий кандидат не начинается до их выполнения.
- Новых бюджетов, таймаутов, статус-ключей, клеймов и счётчиков нет; `Directory.Packages.props` и численные бюджеты не менять.
- P/Invoke (`DllImport`/`LibraryImport`) запрещён; только управляемый .NET API.
- Без `[Skip]`/`[Ignore]`; E2E-окружение уникально (RunTag/InstallationId), полный own-only teardown при любом исходе, телеметрия docker-логи/inspect до удаления, динамические порты, `[PHASE]` для фаз >60 с.
- Сборка и тесты — двумя ОТДЕЛЬНЫМИ командами; тесты только `--no-build` (включая красную фазу: отдельная сборка с ожидаемым кодом компиляции, без `dotnet test` до зелёной сборки); env-префикс при самой команде (не `export`); полный вывод в файл; зачистка own-only после КАЖДОЙ серии; ожидания ≤30 с, команды только в фоне с фиксацией task_id.
- Обход прав NuGet/Docker — только через `/tmp`, без правок файлов репозитория; проверенные значения см. `/tmp/datacluster-stage1-final2/` (§5).
- Известный внескоуповый фейл `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite` НЕ чинить, зафиксировать для отдельной задачи.
- Тяжёлые прогоны этапа 2 идут первыми по очереди, не параллельно с этапом 3.

## Чек-лист планировщика

- [x] Создать каркас `stage-2/plan.md` первым пунктом
- [x] Прочитать правила, спеку, черновик, `stage-1/lead-log.md`, канон, код и тесты
- [x] Заполнить §1–§7 по `REVIEW.md` §4 (все 7 подразделов)
- [x] Самопроверка: соответствие спеке, исполнимость, консистентность типов, закрытые вопросы OQ и снятые stopping points
- [ ] Ревью плана отдельным субагентом `s2-review-plan` → `stage-2/review.md` → точечные правки ТОМ ЖЕ планировщиком до «принимается»

---

## §1. Соответствие спеке и канону (`REVIEW.md` §4.1)

### 1.1. Канон: что уже есть, что дополняется

| Документ | Состояние на `ae793b6` | Действие этапа 2 |
|---|---|---|
| `arch/etcdnode/08-operability.md` | §1: приоритет (1)–(3), сериализация по типу, 5 условий восстановления; §3 и §6: `R8 / etcdnode-cert-mismatch` | **НЕ ПРАВИТЬ** (фундамент, запрет лида) |
| `arch/etcdnode/processes/l-etcdnode-server-cert.md` | §2 уже содержит все 7 состояний; §5 «Граница этапа 1» объявляет `APPLIED`/`CERT_MISMATCH`/переходы ротации делом этапа 2; §3–§4 описывают только выпуск/удаление | **Задача 1**: снять границу этапа 1, детализировать переходы ротации по §3.2, уточнить связь с A (A2/A3/A5/A6), B (B1/B3) и процессом I со ссылкой на `08-operability.md` §1 (без пересказа приоритета) |
| `arch/etcdnode/processes/enums.md` §14 | Таблица всех 7 значений уже есть; у `APPLIED`/`CERT_MISMATCH` пометки «(этап 2)» | **Задача 1**: снять пометки «(этап 2)», формулировки состояний не менять |
| `arch/etcdnode/processes/a-membership.md`, `b-node-supervisor.md`, `i-worker-reconcile.md`, `11-workers.md`, `00-etcd-contract.md`, `05-membership.md`, `06-node-supervision.md`, `07-api.md`, `01-agent.md` | Описывают выпуск до контейнера, удаление с ключами ноды, A2–A6, B1/B3, бюджет процесса I, `CreatedRevision` | Читать, **НЕ ПРАВИТЬ** (этап 1/база); Задача 1 только ссылается на них иерархично |

Ссылки в `arch/` строго иерархичны: из `processes/l-etcdnode-server-cert.md` допустимы ссылки на `../08-operability.md` (родитель), соседние `processes/*.md` и `../00-etcd-contract.md` и т.п. (уровень выше).

### 1.2. Таблица «спека → задача»

| Пункт спеки | Требование | Задача(и) |
|---|---|---|
| §3.2 | Состояния `APPLIED`/`CERT_MISMATCH`/`DELETED` и переходы ротации в отдельном файле процесса, связь с A/B/I | Задача 1 |
| §7 этап 2, канон | Дополнение `processes/l-etcdnode-server-cert.md`; `08-operability.md` НЕ трогать | Задача 1 |
| §4.1 | Кандидат = managed `etcdnode` с расхождением отпечатка `/etcd/api/<id>` и `/workers/api_tls/servers/etcdnode/<name>`, не текущая активная замена; порядок по `CreatedRevision` `/etcd/nodes/used/<name>` | Задача 4 (селектор), Задача 6 (интеграция) |
| §4.2 | Операция ротации = существующая полная замена члена (A/B, имплементер I); признак полного восстановления — все 5 условий | Задача 2 (отпечаток + health-проба), Задача 3 (вход замены), Задача 4 (проверка 5 условий), Задача 6 |
| §4.3 п.1 | Начатую замену довести до конца, непрерываема; takeover по факту ключей/member list/docker, tombstone `REMOVING` не снимается до успешного нового члена | Задача 3 (гуард в `MembershipProcess`), Задача 4, Задача 5 (гуард в имплементере), Задача 6 |
| §4.3 п.2 | Операции состава/надзора и выравнивание I важнее начала новой ротации | Задача 5 (порядок фаз + бюджет), Задача 6 |
| §4.3 п.3 | Новые кандидаты — только если нет (1) и нет (2) для `etcdnode` | Задача 5, Задача 4, Задача 6 |
| §4.3 | Сериализация по типу `etcdnode`: не более одной структурной операции за раз; `s3worker` независим | Задача 5 (`WorkerReconcileBudget`), Задача 3, Задача 6 |
| §4.2, §4.4 | Строго по одному узлу, следующий не начинается до полного восстановления предыдущего; без новых бюджетов; логи и `/etcd/work` без значений секретов | Задачи 3–6, гейты G1–G7 |
| §7 этап 2, тесты | Юнит + интеграционные: «строго по одному узлу…» и приоритет операций состава/надзора | Задачи 3–5 (юнит), Задача 6 (интеграция) |

### 1.3. Карта файлов (все пути существуют на `ae793b6`, кроме помеченных «создать»)

**Задача 1 (канон):**
- Modify: `arch/etcdnode/processes/l-etcdnode-server-cert.md`
- Modify: `arch/etcdnode/processes/enums.md` (только §14, строки `APPLIED`/`CERT_MISMATCH`)

**Задача 2 (инфраструктура проверки):**
- Modify: `src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs`
- Modify: `src/DataCluster.EtcdNode.Core/Api/EtcdNodeNeighborClient.cs`
- Create: `src/tests/DataCluster.EtcdNode.UnitTests/Tls/ApiTlsValidatorTests.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/Core/EtcdNodeNeighborClientTests.cs`

**Задача 3 (непрерываемость и точка замены):**
- Modify: `src/DataCluster.EtcdNode.Core/Membership/MembershipDecisions.cs`
- Modify: `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`
- Create: `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessRotationTests.cs`

**Задача 4 (селектор кандидатов и признак восстановления):**
- Create: `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeCertRotationProcess.cs`
- Create: `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/NodeCertRotationProcessTests.cs`

**Задача 5 (приоритет в цикле лидера и сериализация):**
- Modify: `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs`
- Modify: `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`
- Modify: `src/DataCluster.EtcdNode.App/Workers/EtcdNodeWorkerImplementer.cs`
- Modify: `src/DataCluster.EtcdNode.App/Program.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickReconcileTests.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeWorkerImplementerTests.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerReconcileProcessTests.cs`

**Задача 6 (живые интеграционные сценарии):**
- Modify: `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/PerNodeCertLiveTests.cs`

Пересечений по файлам между задачами нет (правило «один файл — один трек»).

### 1.4. «Эти не менять» (общие файлы, границы трека)

Полный список — §7.4. Кратко: `arch/etcdnode/08-operability.md`, `arch/adminpanel/**`, `src/DataCluster.AdminPanel.Api/**`, `src/DataCluster.AdminPanel.Api/wwwroot/**`, frontend, тесты AdminPanel (треки этапов 3/4); `Directory.Packages.props`, бюджеты, канон этапа 1 (`00-etcd-contract.md`, `01-agent.md`, `05-membership.md`, `06-node-supervision.md`, `07-api.md`, `processes/a-membership.md`, `processes/b-node-supervisor.md` и др.), `spec.md`, `draft.md`, `stage-1/**`.

---

## §2. Буквальная исполнимость (`REVIEW.md` §4.2)

### 2.1. Факты базового коммита, на которых строится план

- `Kv` (`src/DataCluster.Shared.Etcd/Client/Kv.cs:6`) имеет только `Key`, `Value`, `ModRevision`, `Version`; **`CreatedRevision` в API нет**. Канонический `CreatedRevision` узла = `Kv.ModRevision` однократной `NotExists`-записи `/etcd/nodes/used/<name>` (`EtcdNodesParser.cs:16–19,56–77`, `EtcdDomainKeys.cs:28–32`). Селектор кандидатов обязан использовать `EtcdNodesParser.ParseUsed(...)` (уже отсортирован по `ModRevision`, затем `Name`).
- `LeaderTickPhases` (`LeaderTick.cs:22–30`) — record с 8 обязательными делегатами; в Задаче 5 добавляется **необязательный последний** параметр `Func<CancellationToken, Task<Result>>? CertRotation = null`, чтобы 9 существующих инстанциализаций в 3 файлах тестов (`LeaderTickTests.cs`, `LeaderTickCoordinationTests.cs`, `LeaderTickReconcileTests.cs`) продолжали компилироваться без правок.
- `WorkerReconcileBudget` (`Core/Workers/WorkerReconcileBudget.cs`) сбрасывается в начале `LeaderTick.RunAsync` (`LeaderTick.cs:44`); потребляется однократно в `EtcdNodeWorkerImplementer.StartOneAsync`/`StopOneAsync` и (с Задачей 5) в `NodeCertRotationProcess.TickAsync`; `structuralOpProbe` в `ReconcileLoop.cs:177` потребляет бюджет, если `MembershipProcess.LastStructuralOp is not null`.
- `EtcdWorkJournal.WriteAsync(op, phase, instance, lastError, ct)` (`EtcdWorkJournal.cs:25`) пишет `/etcd/work` без имени узла; формат `/etcd/work` НЕ расширяется, новых полей и ключей не вводим (OQ-3 закрыт вариантом (а), §7.3).
- `MembershipProcess.TickAsync` (`MembershipProcess.cs:41–116`) уже содержит: A2 `ResumeAsync` для `PROVISIONING`, A3 `DetectDeadReplacement` + `RemoveAsync(..., keepTombstone:true)`, A4 перебор, A5 `AddAsync` (выпуск серта до контейнера), A6 `CleanupOrphanKeysAsync` (удаление tombstone, ключей ноды и серта). Новая точка входа `ReplaceNamedAsync` переиспользует `RemoveAsync(..., "replacing", removeVolume:true, keepTombstone:true, ct)` — новый тип мутации не вводится (спека §4.2).
- Отпечаток в `/etcd/api/<id>` — строчный hex SHA-256 от `RawData` серта (`Program.cs:134–135`, `PerNodeCertLiveTests.cs:702–706`).
- `/healthz` — открытая грань без клиентского серта (`07-api.md:24,40–43`, `08-operability.md:144`); `EtcdNodeNeighborClient` сейчас всегда прикладывает внутренний клиентский серт (`EtcdNodeNeighborClient.cs:30–40`), поэтому в Задаче 2 добавляется отдельный `GetHealthAsync` без клиентского серта, с доверием к CA контура и HTTP 200 как успехом.

### 2.2. Контракты между задачами (имена, сигнатуры, типы)

Задача 2 Produce → Задачи 4, 6 Consume:
- `public static string ApiTlsValidator.Thumbprint(string certPem)` — `Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant()` для `X509Certificate2.CreateFromPem(certPem)`; при невалидном PEM бросает `CryptographicException` (зывающий ловит и трактует как расхождение).
- `public Task<Result> EtcdNodeNeighborClient.GetHealthAsync(string nodeUrl, string? caPem, CancellationToken ct)` — реализация добавляет суффикс `/healthz` к `nodeUrl`, поэтому вызывающий передаёт базовый URL `https://<nodeName>:8080` **без** `/healthz`; 200 → `Result.Success()`, прочий код/сеть → `Result.Failed` с HTTP-кодом/причиной без секретов; для открытой грани клиентский серт не прикладывается; `caPem` задаёт доверие серверному серту (при `null` — системное доверие, только для тестового обработчика).

Задача 3 Produce → Задачи 4, 5, 6 Consume:
- `public static bool MembershipDecisions.HasInProgressReplacement(IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes, IReadOnlyList<EtcdNodesParser.UsedName> used)` — true, если среди `nodes` есть `State == ManagedNodeStates.Removing` (tombstone) или `State == ManagedNodeStates.Provisioning` (или `used` содержит `NodeId` такого узла).
- `public Task<Result<bool>> MembershipProcess.HasActiveReplacementAsync(CancellationToken ct)` — читает `/etcd/nodes/` failover-ранжем, вызывает чистую функцию выше.
- `public Task<Result> MembershipProcess.ReplaceNamedAsync(string nodeName, CancellationToken ct)` — проверяет свежие `used`/member list/`state`, `member.Id != leaderId`, отсутствие уже активной замены; вызывает journal + `RemoveAsync(..., "replacing", removeVolume:true, keepTombstone:true, ct)`; при успехе `LastStructuralOp = "replace"`.
- В `MembershipProcess.TickAsync`: после чтения `members`, `config`, `nodes`, `used`, `managed`, если `HasInProgressReplacement(nodes, used)` — выполняется **только ветка продолжения** (`inProgress → ResumeAsync`; иначе при `managed.Count < config.Nodes` → `AddAsync`; иначе → `CleanupOrphanKeysAsync`), A3/A4 в этой ветке не вызываются.

Задача 4 Produce → Задача 5 Consume:
- `public sealed class NodeCertRotationProcess(IEtcdGateway gateway, string[] endpoints, EtcdProvisioningOptions options, IEtcdNodeDriver driver, EtcdNodeNeighborClient neighbor, MembershipProcess membership, EtcdWorkJournal journal, WorkerReconcileBudget budget, ILogger<NodeCertRotationProcess> logger)` в namespace `DataCluster.EtcdNode.Core.Provisioning.Processes`.
- `public static IReadOnlyList<EtcdNodesParser.UsedName> SelectCandidates(IReadOnlyList<EtcdNodesParser.UsedName> used, IReadOnlyDictionary<string, string?> nodeStates, IReadOnlyDictionary<string, string?> discoveryThumbprints, IReadOnlyDictionary<string, string?> certThumbprints, string? expectedThumbprintFor = null)` — отбирает имена ТОЛЬКО с `nodeStates[name] == ManagedNodeStates.Running` (OQ-2 закрыт: `PROVISIONING`/`REMOVING` не кандидаты, ведутся A2/A5/A6), у которых `discoveryThumbprints` отсутствует/не совпадает с `certThumbprints`, сортирует по `UsedName.ModRevision` (CreatedRevision), затем `Name` (Ordinal); `expectedThumbprintFor` — параметр для нега unit-теста, в проде не передаётся.
- `public async Task<Result<bool>> IsRecoveredAsync(CancellationToken ct)` — проверяет все 5 условий §4.2 **без привязки к конкретному `<old name>`** (OQ-3 закрыт вариантом (а), §7.3): (1) новый member promoted и его `state=RUNNING`, (2) health-проба `:8080/healthz` нового узла, (3) совпадение отпечатка `/etcd/api/<new name>` с отпечатком `/workers/api_tls/servers/etcdnode/<new name>`, (4) кворум и состав в норме (`external + N ≥ 3`, лидер etcd известен), (5) отсутствие **любых** осиротевших ключей ноды (`/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` без члена в member list), сертов (`/workers/api_tls/servers/etcdnode/<name>` без соответствующей записи `used`) и docker-объектов своего installation ID; до удаления старых ключей условие (5) проверяется по сохраняемой записи об удалении — tombstone `state=REMOVING` и реестру `/etcd/nodes/used/<name>`.
- `public async Task<Result> TickAsync(CancellationToken ct)` — `if (!_budget.TryConsume("etcdnode")) return Result.Success();` → чтение фактов → `membership.HasActiveReplacementAsync`: если да — ожидание полного восстановления (проверка 5 условий, journal `cert-rotation`/`done` при успехе) и **возврат без начала нового кандидата**; если нет — `SelectCandidates(...).FirstOrDefault()` → journal `cert-rotation`/`start` с фазой и причиной без секретов → `membership.ReplaceNamedAsync(candidate.Name, ct)`. Отсутствие кандидата → `Result.Success()` без мутаций.

Задача 5 Produce → Задача 6 Consume:
- `LeaderTickPhases.CertRotation` вызывается в `LeaderTick.RunAsync` **после `workers` и до `coordination`**, через `RunPhaseAsync("cert-rotation", ...)` при `phases.CertRotation is not null`, с cancellation-гвардом.
- `ReconcileLoop.TickLeaderAsync` передаёт `rotation.TickAsync`; `Program.cs` регистрирует `NodeCertRotationProcess` синглтоном с тем же `WorkerReconcileBudget`, что и `ReconcileLoop`/`EtcdNodeWorkerImplementer`, и с синглтоном `EtcdWorkJournal` (`Program.cs:223`).
- `EtcdNodeWorkerImplementer.StartOneAsync`/`StopOneAsync`: до `_budget.TryConsume(Type)` вызывают `_membership.HasActiveReplacementAsync(ct)`; при `true` возвращают `Result.Success()` без структурного действия (замена не прерывается и вторая операция `etcdnode` не начинается); `s3worker` не затронут.

### 2.3. Инварианты сборки и порядок шагов

- Ни одна задача не оставляет репозиторий несобираемым: Задача 2 добавляет методы, не меняя существующие сигнатуры; Задача 3 добавляет метод/член и ветку в `TickAsync`; Задача 4 добавляет новый класс; Задача 5 добавляет **необязательный** параметр в record и одну фазу; Задача 6 — только тесты.
- Все новые `using` и типы проверяются на базовом коммите: `DataCluster.Shared.Core.Result`, `DataCluster.Shared.Etcd.Client.Kv`, `DataCluster.EtcdNode.Core.Membership.ManagedNodeStates`, `DataCluster.EtcdNode.Core.Etcd.EtcdNodesParser`, `DataCluster.EtcdNode.Core.Provisioning.EtcdWorkJournal`, `DataCluster.EtcdNode.Core.Workers.WorkerReconcileBudget`, `DataCluster.EtcdNode.Core.Docker.Drivers.IEtcdNodeDriver` (`EtcdNodeDriver.cs:44,65,71` — `ListNodeObjectsAsync`/`ListRunningNodeIdsAsync`; DI `Program.cs:413,421`; см. также `MembershipProcess.cs:1–9`, `EtcdNodeWorkerImplementer.cs:1–7`).
- Порядок шагов внутри кодовых задач 2–5: красная фаза = отдельная `$S2ENV dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false` (неявный restore из `/tmp`-кэша, без `--no-restore`) с ожидаемым кодом компиляции и **без запуска `dotnet test`** → зелёная минимальная реализация → отдельная сборка → отдельный `--no-build` тест → `git diff --check`. Тяжёлые полные гейты G1–G7 выполняются централизованно лидом этапа, не параллельно с этапом 3.
- При провале любого шага: не двигаться к следующему, зафиксировать команду/лог/причину в журнале задачи, откатить ТОЛЬКО правки этой задачи (`git checkout -- <файлы задачи>` для изменённых, удалить новые файлы задачи), доложить лиду этапа. Перезапуск упавших интеграционных тестов «для выяснения что было» запрещён до разбора логов (§5).

---

## §3. TDD-фазы и тесты (`REVIEW.md` §4.3)

### 3.1. Методология

Каждая кодовая задача (2–5) начинается с **красной фазы**: добавляется именованный тест, отдельной сборкой (`dotnet build -c Release -p:NuGetAudit=false`, неявный restore из `/tmp`-кэша, без `dotnet test`) фиксируется ожидаемый код компиляции (`CS0117`/`CS1061`/`CS0246`) или, после снятия ошибки компиляции, ожидаемое падение `--no-build` теста; затем пишется минимальная реализация и **зелёная фаза** — отдельная сборка и отдельный `--no-build` тест проходят. Задача 6 добавляет интеграционные сценарии к уже принятой реализации Задач 2–5 по порядку §6.2 (красная фаза не требуется). Тесты не спят фиксированное время (поллинг с коротким интервалом и бюджетом), не зависят от порядка, не используют `[Skip]`/`[Ignore]`, не ослабляют проверки.

### 3.2. Инвентарь тестов и счётчики

| Задача | Файл теста | Новые тесты (имена) | Красная причина |
|---|---|---|---|
| 2 | `Tls/ApiTlsValidatorTests.cs` (create), `Core/EtcdNodeNeighborClientTests.cs` | `Thumbprint_MatchesSha256OfRawData_AndRejectsBrokenPem`; `GetHealthAsync_OpenEdge_200Success_And403OrNetworkFailed_NoClientCert` | `CS0117` («ApiTlsValidator» не содержит определения «Thumbprint») / `CS1061` («EtcdNodeNeighborClient» не содержит определения «GetHealthAsync») |
| 3 | `Provisioning/MembershipProcessRotationTests.cs` (create) | `TickAsync_DoesNotStartSecondStructuralOp_WhileRemovalTombstoneOrProvisioningPresent`; `ReplaceNamedAsync_RemovesOnlyTargetWithTombstone_AndSetsLastStructuralOp`; `ReplaceNamedAsync_RefusesLeaderOrMissingOrActiveReplacement` | Отдельная сборка: `CS1061` на `ReplaceNamedAsync`; после добавления реализации `ReplaceNamedAsync` без guard в `TickAsync` отдельный `--no-build` прогон первого теста падает: при `state=REMOVING` и `ManagedDeadFact` текущий `TickAsync` выполняет A3 (`MemberRemoveCalls == 1`), assert `MemberRemoveCalls.Should().BeEmpty()` даёт «Expected empty collection, but found 1» |
| 4 | `Provisioning/NodeCertRotationProcessTests.cs` (create) | `SelectCandidates_OrdersByUsedCreatedRevision_AndExcludesMatching`; `SelectCandidates_DetectsMissingDiscoveryThumbprint`; `IsRecoveredAsync_AllFiveConditions_AndBlocksOnEachMissingCondition`; `TickAsync_StartsOnlyOneRotation_AndWaitsForRecovery` | `CS0246` (тип `NodeCertRotationProcess` не найден) |
| 5 | `App/LeaderTickReconcileTests.cs`, `App/EtcdNodeWorkerImplementerTests.cs`, `App/WorkerReconcileProcessTests.cs` | `LeaderTick_CertRotationRunsAfterWorkersBeforeCoordination_OnlyWhenBudgetFree`; `StartOneAsync_And_StopOneAsync_SkipWhenReplacementInProgress`; `S3WorkerUnaffectedByEtcdnodeRotationBudget` | Красная фаза — отдельная сборка: `CS0117` (`LeaderTickPhases` не содержит `CertRotation`); после добавления необязательного параметра без guards отдельный `--no-build` прогон второго теста падает на `BeEmpty()`; третий проверяет, что `s3worker` не блокируется бюджетом `etcdnode` |
| 6 | `Membership/PerNodeCertLiveTests.cs` | `Rotation_ReplacesStrictlyOneNodeAtATime_UntilFullRecovery`; `Rotation_WaitsForCompositionOperations_BeforeStartingNewCandidate` | Красная фаза не требуется (сценарии добавляются к уже принятой реализации, §6.2); ожидается `Passed: 2`; при неверной параллельной реализации падает ассерт «второй старый контейнер/член не тронут до восстановления первого» |

Итого: **+12 новых юнит-тестов** (Задача 2 — 2, Задача 3 — 3, Задача 4 — 4, Задача 5 — 3) и **+2 интеграционных теста** (Задача 6). База этапа 1: `EtcdNode.UnitTests` 725 Passed / `EtcdNode.IntegrationTests` 126 Passed + 1 Known out-of-scope Failed / `0 Skipped` (`/tmp/datacluster-stage1-final2/G2-summary.log`, `G4-final-all.log`). Ожидаемый итог этапа 2: 7 юнит-серий `1413 + 12 = 1425 Passed` (EtcdNode `725 + 12 = 737`), `0 Failed`, `0 Skipped`; `EtcdNode.IntegrationTests` `126 + 2 = 128 Passed`, `1 Failed` (только известный внескоуповый `SeedBootstrapIntegrationTests`), `0 Skipped`.

### 3.3. E2E-изоляция и телеметрия (Задача 6)

- `PerNodeCertLiveTests` уже в `[Collection(EtcdNodeLiveLeaderCollection.Name)]` (`DisableParallelization = true`), использует уникальные `RunTag`/`InstallationId`, динамические host-порты, `CaptureTelemetryAsync` (docker-логи/inspect + срез `/etcd/work`, `/etcd/nodes/`, redacted-имена сертов) **до** удаления и `CleanupOwnContourAsync` в `finally` при успехе; при падении контейнеры/тома/сеть сохраняются для разбора, `env.MarkFailed()` вызывается в `catch`.
- Новые сценарии обязаны повторять этот паттерн: `try { ... } catch { _failed = true; env.MarkFailed(); throw; } finally { CaptureTelemetryAsync(...); if (!_failed) CleanupOwnContourAsync(CancellationToken.None); }`.
- Декларация 3 managed-узлов (`DeclareAsync(3)`), ожидание сходимости по поллинг-бюджету `ConvergenceBudgetSec = 90` (без фиксированных слипов, бюджет бутстрапа ≤100 с); снимки и ассерты atomарны (один `RangeAsync` для согласованного состояния, как в `PerNodeCertLiveTests.cs:166–179`).
- Имитация расхождения: для выбранных `<name>` записать новый валидный серт на то же имя, подписанный общим `client_ca_pem` (`ApiTlsCertificateFactory.IssueServer` с CA из `/workers/api_tls/etcdnode`), через `env.Gateway.PutAsync` — отпечаток в `/etcd/api/<name>` остаётся старым, возникает `CERT_MISMATCH` без изменения рантайма агентов.

---

## §4. Нумерованные задачи (`REVIEW.md` §4.2/§4.3/§4.6)

Имена субагентов: только `s2-<номер>-<название>`, `[a-z0-9-]`, ≤32 символов, по одной задаче на субагента; ревью плана и ревью каждой задачи — отдельные субагенты; правки по ревью делает ТОТ ЖЕ субагент, что писал код/план. В командах задач `$S2ENV` означает env-префикс из §5 (подставляется при самой команде, без `export`).

### Задача 1. Канон процесса L: состояния ротации и связь с A/B/I

**Субагент:** `s2-1-canon-l` (ревью: `s2-1-canon-l-rv`)

**Цель:** Перевести `processes/l-etcdnode-server-cert.md` из границы этапа 1 в завершённое описание этапа 2 со всеми 7 состояниями и переходами ротации, уточнив связь с A/B и процессом I, не меняя фундамент `08-operability.md`.

**Файлы:**
- Modify: `arch/etcdnode/processes/l-etcdnode-server-cert.md`
- Modify: `arch/etcdnode/processes/enums.md` (только §14: убрать «(этап 2)» из строк `APPLIED` и `CERT_MISMATCH`)

**Interfaces:** Consumes: `08-operability.md` §1 (приоритет, 5 условий, сериализация), `enums.md` §14, `a-membership.md` A2–A6, `b-node-supervisor.md` B1/B3, `i-worker-reconcile.md` §3. Produces: каноническое описание переходов `APPLIED → CERT_MISMATCH → DELETED → ABSENT → VALID → APPLIED` и связи с A/B/I для задач 3–6.

**Шаги:**
1. **[Красная фаза — канон]** Проверить незавершённость канона на базе:
   `grep -n "Граница этапа 1\|добавляются этапом 2" arch/etcdnode/processes/l-etcdnode-server-cert.md`
   Ожидаемый вывод: строки `84` и `90` (секция «Граница этапа 1» и фраза про `APPLIED`/`CERT_MISMATCH`) — канон объявляет состояния ротации будущим этапом.
2. **[Зелёная фаза — канон]** В `l-etcdnode-server-cert.md`:
   - §2: сохранить таблицу всех 7 состояний; уточнить переходы `CERT_MISMATCH` (отпечаток `/etcd/api/<id>` отсутствует или не совпадает с отпечатком ключа узла → узел кандидат на ротацию; панель/алерты этапа 3), `APPLIED` (отпечаток совпал после полного восстановления), `DELETED` (ключи ноды удалены в точках A4/A6/`CleanupOrphanKeysAsync`, серт удаляется там же, при `REMOVING` не удаляется); сослаться на 5 условий в `../08-operability.md` §1, **не пересказывая** их;
   - добавить подраздел «Связь с процессами A, B и I»: ротация использует полную замену члена A3/A5/A6 с наблюдением B1 и очисткой B3; А2/A5 продолжают начатую замену при takeover по факту `state=REMOVING`/`PROVISIONING`, `used`, member list и docker-объектов; приоритет (1)→(2)→(3), сериализация по типу `etcdnode` и бюджет процесса I — ссылка на `../08-operability.md` §1 и `i-worker-reconcile.md` §3; новых статус-ключей, клеймов и бюджетов нет;
   - §5 переименовать в «Итог этапа 2» и убрать формулировки «добавляются этапом 2»; в `enums.md` §14 снять «(этап 2)» с `APPLIED`/`CERT_MISMATCH`.
   - Соблюдать иерархию ссылок и правило «информация в одном месте» (параметры выпуска — ссылка на `../00-etcd-contract.md` §1, приоритет — ссылка на `../08-operability.md` §1).
3. Проверить: `grep -n "Граница этапа 1\|добавляются этапом 2" arch/etcdnode/processes/l-etcdnode-server-cert.md arch/etcdnode/processes/enums.md` → `EXIT=1` (нет совпадений); `git diff --check` → `EXIT=0`.

**Критерии готовности:**
- Команда: `grep -n "Граница этапа 1\|добавляются этапом 2" arch/etcdnode/processes/l-etcdnode-server-cert.md arch/etcdnode/processes/enums.md; echo MATCH_EXIT=$?; git diff --check; echo DIFF_EXIT=$?`
- Ожидаемый вывод: `MATCH_EXIT=1`, `DIFF_EXIT=0`; `git diff --stat` содержит только два файла задачи; `arch/etcdnode/08-operability.md` отсутствует в `git status`.

### Задача 2. Отпечаток серта и health-проба открытой грани

**Субагент:** `s2-2-thumb-health` (ревью: `s2-2-thumb-health-rv`)

**Цель:** Дать лидеру два проверяемых примитива для условий 2 и 3 признака полного восстановления (§4.2): вычисление отпечатка по PEM и GET `/healthz` без клиентского серта.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs`
- Modify: `src/DataCluster.EtcdNode.Core/Api/EtcdNodeNeighborClient.cs`
- Create: `src/tests/DataCluster.EtcdNode.UnitTests/Tls/ApiTlsValidatorTests.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/Core/EtcdNodeNeighborClientTests.cs`

**Interfaces:** Produces: `ApiTlsValidator.Thumbprint(string certPem) : string`, `EtcdNodeNeighborClient.GetHealthAsync(string nodeUrl, string? caPem, CancellationToken ct) : Task<Result>` (контракт §2.2).

**Шаги:**
1. **[Красная фаза]** Добавить тесты `Thumbprint_MatchesSha256OfRawData_AndRejectsBrokenPem` и `GetHealthAsync_OpenEdge_200Success_And403OrNetworkFailed_NoClientCert`; выполнить отдельную сборку:
   `$S2ENV dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false > /tmp/datacluster-stage2/t2-red-build.log 2>&1; echo EXIT=$?`
   Ожидаемый вывод: `error CS0117` / `error CS1061` на отсутствующие члены, `EXIT=1`; `dotnet test` до зелёной сборки НЕ запускается.
2. **[Зелёная фаза]** В `ApiTlsValidator` добавить `Thumbprint` по образцу `Program.cs:134–135`; в `EtcdNodeNeighborClient` добавить `GetHealthAsync`, не прикладывающий клиентский серт (открытая грань, `07-api.md:40–43`), с отдельным `HttpClient` или `SocketsHttpHandler` без `ClientCertificates`; реализация добавляет суффикс `/healthz` к переданному `nodeUrl` (вызывающий передаёт `https://<nodeName>:8080`); при `caPem != null` валидация цепочки к CA; 200 → `Result.Success()`, прочий код/сеть → `Result.Failed` с HTTP-кодом без тела ответа; логи без секретов; `IDisposable` освобождает ресурсы.
3. Запустить зелёную фазу (Release-сборка отдельной командой, затем `--no-build` тест).

**Критерии готовности:**
- Команда 1: `$S2ENV dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false > /tmp/datacluster-stage2/t2-build.log 2>&1; echo EXIT=$?` → `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0`.
- Команда 2: `$S2ENV dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~Thumbprint_MatchesSha256|FullyQualifiedName~GetHealthAsync_OpenEdge" > /tmp/datacluster-stage2/t2-green.log 2>&1; echo EXIT=$?` → `Passed! - Failed: 0, Passed: 2, Skipped: 0, Total: 2`, `EXIT=0`; `git diff --check` → `EXIT=0`.

### Задача 3. Непрерываемость начатой замены и точка `ReplaceNamedAsync`

**Субагент:** `s2-3-replace-entry` (ревью: `s2-3-replace-entry-rv`)

**Цель:** Обеспечить по-фактовую непрерываемость начатой замены при takeover и добавить точку входа для полной замены выбранного кандидата без нового типа мутации.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.Core/Membership/MembershipDecisions.cs`
- Modify: `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`
- Create: `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessRotationTests.cs`

**Interfaces:** Consumes: `ApiTlsValidator` не требуется; `ManagedNodeStates`, `EtcdNodesParser`, `RemoveAsync` (`MembershipProcess.cs:387`). Produces: `MembershipDecisions.HasInProgressReplacement`, `MembershipProcess.HasActiveReplacementAsync`, `MembershipProcess.ReplaceNamedAsync`, ветка продолжения в `TickAsync` (контракт §2.2).

**Шаги:**
1. **[Красная фаза]** В `MembershipProcessRotationTests.cs` написать `TickAsync_DoesNotStartSecondStructuralOp_WhileRemovalTombstoneOrProvisioningPresent`: на риге `SingleActionRig` (файл в `Provisioning/`) выставить `state=REMOVING` для своего `<n>` + `ManagedDeadFact` на другом живом узле, вызвать `TickAsync`, ассерт `gateway.MemberRemoveCalls.Should().BeEmpty()` (продолжение только начатой замены, без A3 поверх). Также добавить `ReplaceNamedAsync_*`. Отдельная сборка `$S2ENV dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false > /tmp/datacluster-stage2/t3-red-build.log 2>&1; echo EXIT=$?` → `error CS1061` на `ReplaceNamedAsync`, `EXIT=1`; `dotnet test` не запускается. После добавления `ReplaceNamedAsync` без guard в `TickAsync` повторная отдельная сборка проходит, а отдельный `--no-build` прогон первого теста падает с «Expected empty collection, but found 1» (текущий `TickAsync` запускает A3) — это вторая часть красной фазы.
2. **[Зелёная фаза]**
   - `MembershipDecisions.HasInProgressReplacement(nodes, used)` — чистая функция по `State is Removing or Provisioning`.
   - `MembershipProcess.HasActiveReplacementAsync(ct)` — failover-ранж `/etcd/nodes/` + чистая функция.
   - `MembershipProcess.ReplaceNamedAsync(nodeName, ct)` — `StatusFailoverAsync` (лидер etcd известен), `MemberListFailoverAsync`, `ReadUsedAsync`, проверка `used` содержит `nodeName`, `member.Id != leaderId`, `!HasActiveReplacementAsync`, затем `await journal.WriteAsync(Op, "replacing", claims.InstanceId, null, ct)` и `RemoveAsync(nodeName, nodeId, member.Id, "replacing", removeVolume: true, keepTombstone: true, ct)`; при успехе `LastStructuralOp = "replace"`.
   - В `TickAsync` после `var (managed, external) = ...` добавить проверку `HasInProgressReplacement(nodes, used)` и ветку продолжения (`inProgress → ResumeAsync`; иначе `managed.Count < config.Nodes → AddAsync`; иначе `CleanupOrphanKeysAsync`), до A3/A4.
3. Зелёная фаза: Release-сборка отдельной командой, затем `--no-build` фильтр на 3 теста.

**Критерии готовности:**
- Команда: `$S2ENV dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~MembershipProcessRotationTests" > /tmp/datacluster-stage2/t3-green.log 2>&1; echo EXIT=$?`
- Ожидаемый вывод: `Passed! - Failed: 0, Passed: 3, Skipped: 0, Total: 3`, `EXIT=0`; `git diff --check` → `EXIT=0`; `LastStructuralOp` и журнал не содержат значений секретов.

### Задача 4. Селектор кандидатов по `CreatedRevision` и признак полного восстановления

**Субагент:** `s2-4-rotation-select` (ревью: `s2-4-rotation-select-rv`)

**STOPPING POINT:** нет — OQ-1, OQ-2 и OQ-3 закрыты (§7.3); старт по общему порядку §6.2.

**Цель:** Вычислять кандидатов на ротацию в детерминированном порядке по `CreatedRevision` и проверять все 5 условий полного восстановления перед переходом к следующему узлу, а также запускать ровно одну ротацию за тик при свободном бюджете.

**Файлы:**
- Create: `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeCertRotationProcess.cs`
- Create: `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/NodeCertRotationProcessTests.cs`

**Interfaces:** Consumes: `ApiTlsValidator.Thumbprint`, `EtcdNodeNeighborClient.GetHealthAsync` (Задача 2), `MembershipProcess.HasActiveReplacementAsync`/`ReplaceNamedAsync` (Задача 3), `EtcdNodesParser.ParseUsed`, `EtcdWorkJournal` (`Program.cs:223`), `IEtcdNodeDriver` (`Program.cs:413,421`), `WorkerReconcileBudget`. Produces: `NodeCertRotationProcess` (контракт §2.2) для Задачи 5.

**Шаги:**
1. **[Красная фаза]** Создать `NodeCertRotationProcessTests.cs` с 4 тестами по §3.2; выполнить отдельную сборку `$S2ENV dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false > /tmp/datacluster-stage2/t4-red-build.log 2>&1; echo EXIT=$?` → `error CS0246` (тип `NodeCertRotationProcess` не найден), `EXIT=1`; `dotnet test` до зелёной сборки НЕ запускается.
2. **[Зелёная фаза]** Реализовать `NodeCertRotationProcess`:
   - `SelectCandidates`: фильтр ТОЛЬКО по `nodeStates[name] == ManagedNodeStates.Running` (OQ-2 закрыт: `PROVISIONING`/`REMOVING` ведутся A2/A5/A6 и в кандидаты не попадают, R8 в `08-operability.md` не правится), расхождение `discoveryThumbprints.GetValueOrDefault(name)` и `certThumbprints.GetValueOrDefault(name)` (отсутствие любого из них = расхождение), сортировка по `UsedName.ModRevision` (CreatedRevision), затем `Name` (`Ordinal`).
   - `IsRecoveredAsync(ct)` — **все 5 условий** (§4.2) без привязки к конкретному `<old name>` (OQ-3 закрыт вариантом (а), §7.3): (1) новый member promoted и его `state` == `RUNNING`, (2) `neighbor.GetHealthAsync($"https://{newName}:8080", clientCaPem, ct)` == Success (реализация добавляет `/healthz`), (3) `/etcd/api/<newName>` `cert_thumbprint` == `ApiTlsValidator.Thumbprint(cert_pem)` из `/workers/api_tls/servers/etcdnode/<newName>`, (4) `status.LeaderMemberId` не null, `external + N >= 3`, `managed.Count == config.Nodes`, (5) отсутствие **любых** осиротевших ключей ноды (`/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` без члена в member list), сертов (`/workers/api_tls/servers/etcdnode/<name>` без записи в `used`) и docker-объектов своего installation ID (`driver.ListNodeObjectsAsync`/`ListRunningNodeIdsAsync`); до удаления старых ключей условие (5) проверяется по tombstone `state=REMOVING` + `/etcd/nodes/used/<name>`; формат `/etcd/work` не расширяется, канон под это не правится.
   - `TickAsync`: единственное списание `_budget.TryConsume("etcdnode")`; чтение фактов; `HasActiveReplacementAsync` → если true: при `IsRecoveredAsync(ct) == true` записать `_journal.WriteAsync("cert-rotation", "done", claims.InstanceId, null, ct)` и вернуть Success, иначе вернуть Success без действий; если false: `SelectCandidates(...).FirstOrDefault()` → `_journal.WriteAsync("cert-rotation", "start", claims.InstanceId, причина без секретов, ct)` → `membership.ReplaceNamedAsync(name, ct)`.
   - Все отказы — `Result.Failed` без исключений, `OperationCanceledException` пробрасывается; логи и причина в journal не содержат PEM/ключей/паролей.
3. Release-сборка отдельной командой, затем зелёная фаза `--no-build`.

**Критерии готовности:**
- Команда: `$S2ENV dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~NodeCertRotationProcessTests" > /tmp/datacluster-stage2/t4-green.log 2>&1; echo EXIT=$?`
- Ожидаемый вывод: `Passed! - Failed: 0, Passed: 4, Skipped: 0, Total: 4`, `EXIT=0`; `git diff --check` → `EXIT=0`; в тестах явно проверено, что следующий кандидат не стартует, пока не выполнено каждое из 5 условий по отдельности.

### Задача 5. Приоритет в лидерском тике, сериализация и guards имплементера

**Субагент:** `s2-5-priority-tick` (ревью: `s2-5-priority-tick-rv`)

**STOPPING POINT:** нет — OQ-1, OQ-2 и OQ-3 закрыты (§7.3); старт по общему порядку §6.2.

**Цель:** Встроить фазу ротации после операций состава/надзора и выравнивания I, списать её в общий бюджет типа `etcdnode` и запретить имплементеру начинать вторую структурную операцию, пока идёт замена.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs`
- Modify: `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`
- Modify: `src/DataCluster.EtcdNode.App/Workers/EtcdNodeWorkerImplementer.cs`
- Modify: `src/DataCluster.EtcdNode.App/Program.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickReconcileTests.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeWorkerImplementerTests.cs`
- Modify: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerReconcileProcessTests.cs`

**Interfaces:** Consumes: `NodeCertRotationProcess` (Задача 4), `MembershipProcess.HasActiveReplacementAsync` (Задача 3), `WorkerReconcileBudget`. Produces: порядок фаз `facts → membership → supervisor → password → api-tls → services → workers → cert-rotation → coordination` при наличном `CertRotation`.

**Шаги:**
1. **[Красная фаза]** Добавить `LeaderTick_CertRotationRunsAfterWorkersBeforeCoordination_OnlyWhenBudgetFree` (проверяет порядок и то, что при потреблённом бюджете `etcdnode` ротация не стартует), `StartOneAsync_And_StopOneAsync_SkipWhenReplacementInProgress`, `S3WorkerUnaffectedByEtcdnodeRotationBudget`; выполнить отдельную сборку `$S2ENV dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false > /tmp/datacluster-stage2/t5-red-build.log 2>&1; echo EXIT=$?` → `error CS0117` (`LeaderTickPhases` не содержит `CertRotation`), `EXIT=1`; `dotnet test` до зелёной сборки НЕ запускается.
2. **[Зелёная фаза]**
   - `LeaderTickPhases`: добавить последним необязательный `Func<CancellationToken, Task<Result>>? CertRotation = null`.
   - `LeaderTick.RunAsync`: после `await RunPhaseAsync("workers", ...)` и `ThrowIfCancellation(ct)` добавить `if (phases.CertRotation is { } rotation) { await RunPhaseAsync("cert-rotation", rotation, ct, errors); ThrowIfCancellation(ct); }`.
   - `ReconcileLoop`: принять `NodeCertRotationProcess rotation` в primary constructor, передать в `new LeaderTickPhases(..., coordination.TickAsync, rotation.TickAsync)`; DI в `Program.cs`: `AddSingleton<NodeCertRotationProcess>(...)` с теми же `WorkerReconcileBudget`, `MembershipProcess`, `EtcdWorkJournal` (`Program.cs:223`), `EtcdNodeNeighborClient`, `sp.GetRequiredService<IEtcdNodeDriver>()` (`Program.cs:413,421`), `EtcdProvisioningOptions`, `IEtcdGateway`, `endpoints` (проверить существующие регистрации `Program.cs:316–361,418–449`).
   - `EtcdNodeWorkerImplementer.StartOneAsync`/`StopOneAsync`: перед `_budget.TryConsume(Type)` — `var active = await _membership.HasActiveReplacementAsync(ct); if (active.IsSuccess && active.Value) return Result.Success();` (при отказе чтения — вернуть `Result.Failed(active.Error!)` без действий). `s3worker` не меняется.
3. Release-сборка отдельной командой, затем зелёная фаза `--no-build` на 3 обновлённых файлах тестов.

**Критерии готовности:**
- Команда: `$S2ENV dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaderTickReconcileTests|FullyQualifiedName~EtcdNodeWorkerImplementerTests|FullyQualifiedName~WorkerReconcileProcessTests" > /tmp/datacluster-stage2/t5-green.log 2>&1; echo EXIT=$?`
- Ожидаемый вывод: `Passed! - Failed: 0, Passed: 16, Skipped: 0, Total: 16` (база: `LeaderTickReconcileTests` 2 + `EtcdNodeWorkerImplementerTests` 5 + `WorkerReconcileProcessTests` 6 = 13, +3 новых), `EXIT=0`; `git diff --check` → `EXIT=0`.

### Задача 6. Интеграционные сценарии ротации на живом лидере

**Субагент:** `s2-6-live-tests` (ревью: `s2-6-live-tests-rv`)

**STOPPING POINT:** нет — все OQ закрыты (§7.3); старт после приёмки задач 2–5 ревью по порядку §6.2.

**Цель:** Доказать на живом контуре «строго по одному узлу, следующий не начинается до полного восстановления предыдущего» и приоритет операций состава/надзора, при полной изоляции и телеметрии.

**Файлы:**
- Modify: `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/PerNodeCertLiveTests.cs`

**Шаги:**
1. **[Сценарии]** Добавить два `[Fact]` с полным паттерном `try/catch/finally` (§3.3) к уже принятой реализации Задач 2–5 (красная фаза не требуется, порядок §6.2):
   - `Rotation_ReplacesStrictlyOneNodeAtATime_UntilFullRecovery`: `DeclareAsync(3)` → дождаться 3 `RUNNING` с совпадающими отпечатками → перезаписать персональные ключи сертов двух узлов свежими валидными сертами на те же имена (`ApiTlsCertificateFactory.IssueServer` с CA из `/workers/api_tls/etcdnode`) → поллингом (≤90 с) зафиксировать начало ровно одной замены (появление `state=REMOVING` / нового `used`-имени) → ассерт: второй из пары `<name>` и его member/контейнер/серт не изменены, пока не выполнены все 5 условий первого (state=RUNNING, `/healthz` 200, отпечаток `/etcd/api/<new>` == отпечаток нового ключа, кворум/состав, удаление старого контейнера/томов/ключей/серта) → только после этого дождаться замены второго и полной сходимости 3/3.
   - `Rotation_WaitsForCompositionOperations_BeforeStartingNewCandidate`: при наличии кандидата на ротацию выполнить операцию состава (`PUT /api/etcd/config` с изменением N: 3→4, ожидать добавление 4-го managed-узла, затем 4→3) и проверить по `/etcd/work` и фактам etcd, что операция состава выполнена раньше начала новой ротации, а начатая замена не прервана; затем дождаться завершения ротации кандидата.
2. **[Проверка]** Отдельная сборка `$S2ENV dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false > /tmp/datacluster-stage2/t6-build.log 2>&1; echo EXIT=$?` (`Build succeeded`, `0 Warning(s)`, `0 Error(s)`), затем отдельный `--no-build` прогон с фильтром на новые тесты: ожидается `Passed: 2, Failed: 0, Skipped: 0`; при нарушении «строго по одному узлу» падает ассерт «второй старый контейнер/член не тронут до восстановления первого».
3. В `finally` обоих тестов — `CaptureTelemetryAsync` до удаления и `if (!_failed) CleanupOwnContourAsync(CancellationToken.None)`; ассерт чистоты в `CleanupOwnContourAsync` уже есть (`PerNodeCertLiveTests.cs:797–831`).

**Критерии готовности:**
- Команда: `$S2ENV dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~Rotation_ReplacesStrictlyOneNodeAtATime|FullyQualifiedName~Rotation_WaitsForCompositionOperations" > /tmp/datacluster-stage2/t6-green.log 2>&1; echo EXIT=$?`
- Ожидаемый вывод: `Passed! - Failed: 0, Passed: 2, Skipped: 0, Total: 2`, `EXIT=0`; телеметрия в `/tmp/datacluster-pernode-cert-<RunTag>/`; own-only зачистка чистая (`docker ps -a --filter network=etcdl-<RunTag>-net` пуст после teardown).

---

## §5. Проверяемость, гейты и критерии готовности (`REVIEW.md` §4.4)

Все команды — **только в фоне**, с фиксацией `task_id`; полный вывод перенаправляется в файл (`> лог 2>&1; echo EXIT=$?`), чтение лога — из файла; таймаут ожидания ≤30 с; между сериями — зачистка own-only. Перед таблицей гейтов создать каталоги логов: `mkdir -p /tmp/datacluster-stage2-gates /tmp/datacluster-stage2`; общий каталог логов гейтов: `/tmp/datacluster-stage2-gates/`. Env-префикс (проверен в `/tmp/datacluster-stage1-final2/`, при недоступности прав на NuGet/Docker — обход только через `/tmp`, файлы репозитория не менять):

```
S2ENV="NUGET_PACKAGES=/tmp/datacluster-stage1-final2/nuget/packages \
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-final2/nuget-http \
NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-final2/nuget-plugins \
NUGET_SCRATCH=/tmp/datacluster-stage1-final2/nuget-scratch \
DOCKER_CONFIG=/tmp/datacluster-stage1-final2/docker-config"
```

(`export` НЕ используется: префикс ставится при каждой команде; при появлении `NU1900`/прав на `~/.docker/buildx/activity` копировать каталоги в новый `/tmp/datacluster-stage2-*/` и подставить их в префикс, зафиксировав причину обхода в журнале.)

| Гейт | Команда (с `$S2ENV` в префиксе) | Ожидаемый вывод | Успех / провал |
|---|---|---|---|
| **G1** Release-сборка (после задач 1–5, до G2) | `dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false > /tmp/datacluster-stage2-gates/G1-build.log 2>&1; echo EXIT=$?` | `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` | Успех: `EXIT=0`; провал: любая ошибка/варнинг — стоп, исправление тем же исполнителем задачи |
| **G2** 7 юнит-серий (`--no-build`, отдельно от G1) | для каждого из 7 проектов: `dotnet test src/tests/DataCluster.<Name>.UnitTests/DataCluster.<Name>.UnitTests.csproj -c Release --no-build --no-restore > /tmp/datacluster-stage2-gates/G2-<Name>.log 2>&1; echo EXIT=$?`; плюс `cd frontend && npm run test > /tmp/datacluster-stage2-gates/G2-frontend.log 2>&1; echo EXIT=$?` | `Shared.Core` 82, `Shared.Docker` 92, `Shared.Etcd` 128, `Shared.Metrics` 28, `EtcdNode` 737, `StartupPanel` 186, `AdminPanel` 172 — все `Failed: 0, Skipped: 0`, `EXIT=0`; frontend `EXIT=0` (лог `G2-frontend.log`); суммарно `1425 Passed` | Успех: 0 Failed / 0 Skipped во всех проектах; провал: стоп, разбор лога |
| **G3** `DataCluster.E2ePrepare` (после G2) | `dotnet run --project src/tests/DataCluster.E2ePrepare/DataCluster.E2ePrepare.csproj -c Release --no-build --no-restore > /tmp/datacluster-stage2-gates/G3-prepare.log 2>&1; echo EXIT=$?` | `EXIT=0`, 3 образа (`etcdnode`, `startup-panel`, `adminpanel`) с `[PHASE]`-таймингом; при изменении кода EtcdNode — `REBUILD datacluster/etcdnode`, прочие `REUSE` | Успех: `EXIT=0` и свежий образ `datacluster/etcdnode:dev` (тег ветки по `BranchImageTag`); провал: стоп |
| **G4a** AdminPanel.IntegrationTests (после G3) | `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --no-restore > /tmp/datacluster-stage2-gates/G4-admin.log 2>&1; echo EXIT=$?` | `Passed! - Failed: 0, Passed: 16, Skipped: 0, Total: 16`, `EXIT=0` | Затем немедленно G5a |
| **G5a** own-only зачистка после G4a | `{ docker ps -a --filter name=^/api- --format '{{.Names}}'; docker network ls --filter name=datacluster --format '{{.Name}}'; docker volume ls --filter name=datacluster --format '{{.Name}}'; } > /tmp/datacluster-stage2-gates/G5-admin.log 2>&1; echo EXIT=$?` | Пустые списки своих объектов серии (чужие контейнеры `startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, сети `datacluster-contour`, `startup-panel_default` НЕ трогать) | Любой остаток своей серии — стоп до следующей серии |
| **G4b** EtcdNode.IntegrationTests, **прогон до Задачи 6** (после G5a) | `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --no-restore > /tmp/datacluster-stage2-gates/G4-etcd.log 2>&1; echo EXIT=$?` | `Failed: 1, Passed: 126, Total: 127, Skipped: 0`, `EXIT=1` (единственный фейл — Known out-of-scope `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite`); `PerNodeCertLiveTests` — `3/3 Passed` | Успех гейта: ровно этот 1 внескоуповый фейл, остальные Passed, 0 Skipped; любой другой фейл — стоп, разбор логов и телеметрии; ожидания повтора после Задачи 6 — в §6.2 |
| **G5b** own-only зачистка после G4b | подставить `<RunTag>` и `<InstallationId>` текущей серии из `G4-etcd.log` / `/tmp/datacluster-pernode-cert-<RunTag>/`: `{ docker ps -a --filter network=etcdl-<RunTag>-net --format '{{.Names}}'; docker volume ls --filter name='^etcd-node-<InstallationId>-' --format '{{.Name}}'; docker network ls --filter name='^etcdl-<RunTag>-net$' --format '{{.Name}}'; } > /tmp/datacluster-stage2-gates/G5-etcd.log 2>&1; echo EXIT=$?` | Пустые списки только объектов своей серии (`network=etcdl-<RunTag>-net`, тома `etcd-node-<InstallationId>-*`); чужие `etcdl-05adfadf-net`, `etcd-node-8e52-*` и пр. не затрагиваются; `network prune`/удаление чужих объектов запрещены | Остаток своей серии — стоп, ручная own-only чистка по именам из лога |
| **G6** Телеметрия | Проверка `/tmp/datacluster-pernode-cert-*` и `/tmp/datacluster-etcdl-it-*` по логам прогона; `[PHASE]` для фаз >60 с в `G3-prepare.log` и журнале прогона | Файлы docker-логов/inspect сняты ДО удаления; для каждой фазы >60 с есть `[PHASE]`-строка; при падении контейнеры/тома/сети сохранены | Отсутствие телеметрии или `[PHASE]` при >60 с — провал гейта |
| **G7** Статические проверки | `{ git diff --check; echo DIFF_CHECK_EXIT=$?; grep -R -n "\[Skip\]\|\[Ignore\]" src/tests/DataCluster.EtcdNode.* \|\| echo NO_SKIPS; grep -R -n "DllImport\|LibraryImport" src/DataCluster.EtcdNode.* \|\| echo NO_PINVOKE; git diff --exit-code HEAD -- Directory.Packages.props; echo PACKAGES_DIFF_EXIT=$?; git status --short src/DataCluster.AdminPanel.Api/wwwroot/index.html; } > /tmp/datacluster-stage2-gates/G7-check.log 2>&1; echo EXIT=$?` | `DIFF_CHECK_EXIT=0`, `NO_SKIPS`, `NO_PINVOKE`, `PACKAGES_DIFF_EXIT=0`, строка `wwwroot/index.html` отсутствует | Любое нарушение — стоп |

**Критерий успеха этапа:** Задачи 1–6 приняты ревью задач; `stage-2/review.md` (ревью этапа целиком) «принимается»; G1–G7 пройдены с указанными счётчиками; Known out-of-scope фейл задокументирован; решения по всем OQ §7.3 учтены. **Критерий провала:** любое расхождение счётчиков/вывода, любой `[Skip]`, любая правка вне границ трека, любой параллельный тяжёлый прогон с этапом 3.

---

## §6. Объём, коммиты, риски, откат, порядок исполнения (`REVIEW.md` §4.5/§4.6)

### 6.1. Объём и коммиты

- Гейт объёма: `git diff --stat <post-review-base>..HEAD` содержит ТОЛЬКО файлы из §1.3; служебные `stage-2/review.md`, `stage-2/lead-log.md`, логи `/tmp/datacluster-*` в индекс не добавлять.
- Коммиты субагенты **НЕ делают** (прямой запрет лида); коммит выполняет лид этапа после приёмки ревью. Ожидаемые коммиты лида (не выполняются этим субагентом): канон (Задача 1), код/тесты (Задачи 2–5), интеграционные тесты (Задача 6) — по одному на принятую задачу либо сводный по этапу; без пуша и мержа.

### 6.2. Порядок последовательного исполнения

```
Ревью плана (s2-review-plan) → [принятие]
   ↓
Задача 1 (канон) → ревью s2-1-canon-l-rv → [принятие]
   ↓
(все OQ закрыты — §7.3; stopping points сняты)
   ↓
Задача 2 (thumbprint + health) → ревью → [принятие]
   ↓ (строго последовательно: сборки одной solution не распараллеливаются)
Задача 3 (ReplaceNamedAsync) → ревью → [принятие]
   ↓
Задача 4 (селектор + 5 условий) → ревью → [принятие]
   ↓
Задача 5 (приоритет в тике) → ревью → [принятие]
   ↓
G1 → G2 → G3 → G4a → G5a → G4b → G5b → G6 → G7 (строго последовательно, тяжёлые — один в момент времени)
   ↓
Задача 6 (интеграционные сценарии, на свежих образах G3) → ревью → повтор G4b (`Failed: 1, Passed: 128, Total: 129, Skipped: 0`, `EXIT=1`, единственный фейл — Known out-of-scope `SeedBootstrapIntegrationTests`, `PerNodeCertLiveTests` — `5/5 Passed`) → G5b → G6
   ↓
Ревью этапа целиком (s2-stage-rv) → «принимается»
```

- Все задачи 1–6 идут строго последовательно: каждая задача содержит сборки всей `src/DataCluster.slnx` в одни и те же `obj/bin`, а сборка отнесена к тяжёлым прогонам, которые идут по очереди, один в момент времени.
- Тяжёлые прогоны (G1, G3, G4a, G4b, Задача 6) идут **по очереди, первыми по очереди**, не параллельно с этапом 3; задачи 1–6 также строго последовательны (сборки одной solution не распараллеливаются).
- Запуск субагентов — только в фоне, с фиксацией `task_id`; простой ожидания субагента запрещён (уведомление приходит само).

### 6.3. Риски и откат

| # | Риск | Последствие | Обнаружение | Откат / митигация |
|---|---|---|---|---|
| R1 | Канон `08-operability.md` уже содержит приоритет/R8, а `l-etcdnode-server-cert.md` ещё помечен «этап 2» | Расхождение канона с кодом → блокер ревью §5.1 | Задача 1, `grep` на «Граница этапа 1» | Задача 1 правит только `l-etcdnode-server-cert.md` + пометки в `enums.md` §14; `08-operability.md` не трогается |
| R2 | `PROVISIONING`-узел без `/etcd/api/<id>` попадёт в кандидаты и будет «ротироваться» вместо добавления | Прерывание нормального A5, конфликт с решением пользователя «до чтения серта не декларировать» | OQ-2 закрыт; юнит `SelectCandidates_OrdersByUsedCreatedRevision_AndExcludesMatching` (исключение `PROVISIONING`/`REMOVING`) + живой тест `NodeCert_IssuedBeforeContainer_AndAppliedOnStart` | Фильтр `nodeStates[name] == ManagedNodeStates.Running` в `SelectCandidates`; откат правок Задачи 4–6 при неверном фильтре |
| R3 | `<old name>` недоступен после takeover (журнал `/etcd/work` не хранит имя) | Буквальная проверка удаления именно `<old name>` невозможна, возможна ложная остановка очереди | OQ-3 закрыт вариантом (а); юнит `IsRecoveredAsync_AllFiveConditions_AndBlocksOnEachMissingCondition` + живой тест | Проверка отсутствия любых осиротевших ключей ноды/сертов/docker-объектов без привязки к имени; до удаления — по tombstone `REMOVING` + `/etcd/nodes/used/<name>`; формат `/etcd/work` и канон не меняются |
| R4 | Две структурные операции `etcdnode` в одном тике (membership + workers или workers + rotation) | Нарушение «строго по одному узлу», просадка кворума | `WorkerReconcileBudget` + `LeaderTickReconcileTests` + живой тест «второй не тронут» | Единый budget + `HasActiveReplacementAsync`-гуард; откат Задачи 5 до `ae793b6` по файлам задачи |
| R5 | Потеря лидерства посреди замены | Зависший tombstone `REMOVING`, потеря серта/ключей | Takeover-логи, A2/A6, `IsRecoveredAsync` | Всё состояние по факту etcd/docker, `keepTombstone:true` до нового члена, cancellation-гвард; новый лидер доигрывает без новых клеймов |
| R6 | Нет прав на NuGet/Docker при G1–G4 | Ложный провал гейта | `NU1900`, отказ `~/.docker/buildx/activity` | Обход только через `/tmp` (`NUGET_*`, `DOCKER_CONFIG`, `-p:NuGetAudit=false`), причины в журнале, репозиторий не менять |
| R7 | Внескоуповый фейл `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite` | `EXIT=1` на G4b | `G4-etcd.log` (`createdUnix=1756500000` раньше `NotBefore` свежего CA) | **НЕ чинить**; зафиксировать для отдельной задачи; остальные тесты обязаны быть зелёными |
| R8 | Зависание живых сценариев / остатки контейнеров после серии | Искажение следующей серии | Мониторинг каждые 2 мин; >5 мин — онлайн-разбор логов без остановки; G5 | Телеметрия до удаления, own-only зачистка после каждой серии; повтор только после разбора причин |

**Откат необратимых действий:** этап не выполняет миграций и не удаляет данные пользователя; живые сценарии удаляют только свои объекты с GUID/InstallationId. Откат кода/канона — `git checkout -- <список файлов задачи>` на базовый коммит задачи (или `git stash` при сохранении чужих правок), при этом непроверенным объявляется весь последующий фронт, для которого откатанный контракт был входом.

---

## §7. Повторное ревью, «Эти не менять» и открытые вопросы (`REVIEW.md` §4.7)

### 7.1. Ревью плана и повторное ревью

- Первое ревью плана — весь файл целиком, отдельный субагент `s2-review-plan`, отчёт `stage-2/review.md` (перезаписывается при каждом ревью, не коммитится).
- Замечания исправляет **ТОТ ЖЕ** субагент-планировщик (`s2-stage-lead/s2-plan`), точечно, без полной переписки; при исправлениях высокой/критичной важности ревью делает НОВЫЙ субагент, иначе тот же (`REVIEW.md` §3.7, §4.7).
- Повторное ревью: только правки, если не меняют смысл; затронутые разделы — при смысловом изменении; весь план целиком — при исправлении Высокой/Критичной важности; таблица статусов прошлых пунктов обязательна.
- Ревью каждой задачи — отдельный субагент из §4, отчёт в отдельном файле на задачу (`stage-2/review-task-N.md`, удаляется после приёмки, не коммитится); правки по ревью задачи делает ТОТ ЖЕ субагент, что писал код. Ревью этапа целиком — `s2-stage-rv`, отчёт `stage-2/review.md` (не коммитится).

### 7.2. Самопроверка плана (пройдена)

- **Покрытие спеке:** таблица §1.2 отображает каждый пункт §3.2, §4.1–§4.4, §7 этапа 2 в задачи 1–6; задач/требований сверх спеки нет.
- **Плейсхолдеров нет:** все пути проверены на `ae793b6`, сигнатуры согласованы в §2.2, команды и ожидаемые выводы конкретны в §4–§5; все 3 вопроса OQ закрыты решениями лида задачи/пользователя (§7.3), stopping points сняты, «разумные дефолты» не применялись.
- **Консистентность типов:** `EtcdNodesParser.UsedName.ModRevision` = `CreatedRevision`; `Result`/`Result<T>` из `DataCluster.Shared.Core`; `Kv`, `EtcdMember`, `EtcdStatusPayload` из `DataCluster.Shared.Etcd.Client`; `ManagedNodeStates` из `DataCluster.EtcdNode.Core.Membership`; `IEtcdNodeDriver` из `DataCluster.EtcdNode.Core.Docker.Drivers`; `EtcdWorkJournal` из `DataCluster.EtcdNode.Core.Provisioning`; `WorkerReconcileBudget` из `DataCluster.EtcdNode.Core.Workers`.

### 7.3. Вопросы OQ и stopping points (все 3 закрыты решениями лида задачи/пользователя; НЕ закрывать самовольно)

**OQ-1 [ЗАКРЫТ]. Приоритет в цикле лидера.**
- **Решение лида задачи (дословно, передано 2026-12-27):** «подтверждается строго порядок 1→2→3 — (1) довести до конца начатую замену (непрерываема ни операциями состава, ни новыми кандидатами), (2) операции состава/надзора и выравнивание процесса I важнее НАЧАЛА новой ротации, (3) новые кандидаты на ротацию. Формулировка в моём задании («приоритет над операциями состава/надзора») была неточной; канонический источник — спека §4.3 и фундамент».
- **Следствие для плана:** приоритет реализуется строго в порядке (1)→(2)→(3) по спеке §4.3 и `arch/etcdnode/08-operability.md` §1; stopping point снят, Задачи 4 и 5 стартуют по общему порядку §6.2.

**OQ-2 [ЗАКРЫТ]. Набор узлов для отбора кандидатов на ротацию.**
- **Решение лида задачи (дословно, передано 2026-12-27):** «"Подтвердите, что отбор кандидатов"... да это так». Подтверждено полностью: отбор кандидатов на ротацию работает только по уже работающим (`RUNNING`) managed-узлам `etcdnode`; узлы в подготовке (`PROVISIONING`) и удалении (`REMOVING`) ведутся обычным потоком создания/удаления узла (A2/A5/A6), не являются кандидатами на повторную замену; описание тревоги R8 в `08-operability.md` не правится.
- **Следствие для плана:** `SelectCandidates` фильтрует строго `nodeStates[name] == ManagedNodeStates.Running` (§2.2, Задача 4); `PROVISIONING`/`REMOVING` исключены и продолжают вестись A2/A5/A6; `08-operability.md` не трогается; stopping point снят.

**OQ-3 [ЗАКРЫТ]. Проверка условия 5 признака полного восстановления при takeover.**
- **Решение пользователя (дословно, передано лидом задачи):** «(а) проверять отсутствие любых осиротевших ключей узла, сертов и docker-объектов без привязки к конкретному имени (до удаления — по сохраняемой записи об удалении и реестру имён)».
- **Следствие для плана:** выбран вариант (а): `IsRecoveredAsync(CancellationToken ct)` (§2.2, Задача 4) проверяет условие 5 как отсутствие любых осиротевших ключей ноды/сертов/docker-объектов без привязки к имени, а до удаления — по tombstone `REMOVING` и `/etcd/nodes/used/<name>`; формат `/etcd/work` НЕ расширяется, канон под это не правится; риск R3 и stopping point сняты, все задачи исполняются по общему порядку §6.2.

**Зафиксированные внескоуповые вопросы (не закрывать в этапе 2):**
- Известный фейл `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite` (`createdUnix=1756500000` раньше `NotBefore` свежего CA) — для отдельной задачи, в этапе 2 не чинить.
- Ранее зафиксированное расхождение `05-membership.md`/`01-agent.md` со спекой §3.3 (`stage-1/lead-log.md:56`) — вне границ этапа 2.

### 7.4. Эти не менять (общие файлы и чужие треки)

**Трек этапа 3 (AdminPanel/frontend/monitoring) — категорически не трогать:**
- `arch/adminpanel/**` (включая `arch/adminpanel/README.md` и все процессы/енумы);
- `src/DataCluster.AdminPanel.Api/**`, `src/DataCluster.AdminPanel.Api/wwwroot/**` (frontend-ассеты, `index.html`, бандлы);
- `frontend/**`, любые frontend-файлы панели;
- `src/tests/DataCluster.AdminPanel.UnitTests/**`, `src/tests/DataCluster.AdminPanel.IntegrationTests/**`, `src/DataCluster.AdminPanel.Etcd/**` (кроме чтения для понимания контракта).

**Фундамент и канон этапа 1 / общей части:**
- `arch/etcdnode/08-operability.md` (уже содержит приоритет, сериализацию, 5 условий и R8);
- `arch/etcdnode/00-etcd-contract.md`, `01-agent.md`, `04-placement.md`, `05-membership.md`, `06-node-supervision.md`, `07-api.md`, `09-api-sections.md`, `10-etcd-auth.md`, `11-workers.md`, `12-worker-coordination.md`, все `arch/etcdnode/processes/*` кроме `l-etcdnode-server-cert.md` и §14 `enums.md` (исключительно снятие пометки «(этап 2)»);
- `arch/startup-panel/**`, `arch/etcdnode/02-snapshots.md`, `03-restore.md` и прочий канон вне задачи 1.

**Конфигурация/инфраструктура и чужие артефакты:**
- `Directory.Packages.props`, `*.csproj`, `Dockerfile`, `deploy/**`, `artifacts/**`, любые бюджеты/таймауты, `.gitignore`;
- `docs/superpowers/2026-12-26-per-node-etcdnode-certs/spec.md` и `draft.md` (только чтение, соседний worktree);
- `docs/superpowers/2026-12-26-per-node-etcdnode-certs/stage-1/**`, `main`, чужие worktrees, чужие docker-контейнеры/сети/тома (`startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, `datacluster-contour`, `startup-panel_default`);
- `stage-2/review.md` и `stage-2/review-task-*.md` — не коммитить.
