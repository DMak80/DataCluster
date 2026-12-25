# Этап 14, задача 4 — Production-интеграция контракта: отчёт

**Ветка:** `feat-etcd-gateway`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
**База:** `808666f` (канон `e8e5fde`, задача 3 `808666f`)
**Цель:** перевести всех production-потребителей на `etcd-node-<i>-<n>`, `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>`, `CreatedRevision`; убрать `k`, `NextNumber`, `newK > oldK`, предсказуемые managed-имена.

## Чек-лист файлов задачи 4 (§5)

- [x] `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
- [x] `src/DataCluster.EtcdNode.Core/Provisioning/EtcdNodeProvisioner.cs`
- [x] `src/DataCluster.EtcdNode.Core/Membership/MembershipDecisions.cs`
- [x] `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`
- [x] `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeSupervisor.cs`
- [x] `src/DataCluster.EtcdNode.Core/Provisioning/IEtcdNodePasswordDelivery.cs`
- [x] `src/DataCluster.EtcdNode.Core/Provisioning/Processes/PasswordDeliveryProcess.cs`
- [x] `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedLifecycleProcess.cs`
- [x] `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs`
- [x] `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`
- [x] `src/DataCluster.EtcdNode.Core/Etcd/ServiceCatalog.cs` (проверено: зарезервированный префикс `etcd-node-` уже корректен, правка не требуется)
- [x] `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs`
- [x] `src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs`
- [x] `src/DataCluster.StartupPanel.Core/Docker/ContourCleanup.cs`
- [x] `src/DataCluster.StartupPanel.Core/Docker/StartupParameters.cs`
- [x] `src/DataCluster.AdminPanel.Etcd/Parsing/EtcdDomainParser.cs`
- [x] `src/DataCluster.AdminPanel.Core/EtcdDomainInfo.cs`
- [x] `src/DataCluster.AdminPanel.Api/Inspection/EtcdQuery.cs` (+ сверка `OverviewQuery.cs`, `SnapshotRefresher.cs`, `AdminPanel.Api/Program.cs` — все согласованы, правок не потребовали)
- [x] `deploy/tls/gen.sh`
- [x] `deploy/etcd/docker-compose.yml`
- [x] `deploy/etcd/etcd.env.example`
- [x] `docker/etcdnode/Dockerfile`

Дополнительно (необходимые для сборки/интеграции production-файлы в скоупе `src/DataCluster.EtcdNode.*`):
- `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeName.cs` — внутренний хелпер `TryParseDockerObjectName` (без дублирования regex).
- `src/DataCluster.EtcdNode.App/Program.cs` — DI: `ApiTlsProcess` в `MembershipProcess`, `installationIdProvider` в `SeedLifecycleProcess`.
- `src/DataCluster.EtcdNode.App/Api/Operations/PutEtcdConfigHandler.cs` — классификация managed/external через `EtcdContourMembers.Build(members, used, installationId)`.
- `src/DataCluster.EtcdNode.App/SettingsAwareEtcdNodeDriver.cs` — сигнатуры `RemoveNodeAsync`/`InspectNodeAsync(string nodeName, ...)`.
- `src/DataCluster.EtcdNode.App/Loops/SnapshotLoop.cs` — комментарий о томе `<name>-snapshots`.

## Канон `arch/etcdnode/**` (прочитан)

`04-placement.md` §2.1 (формат `etcd-node-<i>-<n>`, `<n>` 16 hex, `/etcd/nodes/<n>/{state,placed_on}`, append-only `/etcd/nodes/used/<name>`, `CreatedRevision`), `00-etcd-contract.md` §1/§2/§5/§6.1 (ключи, SAN-набор, installation ID, bootstrap-деклерация `adminpanel`), `processes/a-membership.md` A0/A2–A6 (fail-closed, однократная NotExists-запись, перевыпуск SAN до контейнера, минимальный `CreatedRevision`), `processes/b-node-supervisor.md` B1/B3 (проба по `<name>`, защита сирот только по свежему member list), `processes/d-seed-lifecycle.md` §1–§2 (условие вывода, move-leader по минимальному `CreatedRevision`, `ADMINPANEL_API__ENDPOINTS__0..N`), `processes/f-api-tls.md` §2–§3 (SAN, `EnsureServerCertCoversAsync` до создания контейнера).

## Правки по файлам

| Файл | Результат |
|---|---|
| `EtcdNodeDriver.cs` | `EtcdNodeSpec(string Name, ...)` (`K` удалён); `IEtcdNodeDriver.RemoveNodeAsync/InspectNodeAsync` по `string nodeName`; `PlainEtcdNodeDriver.NodeName(string)=name`, `VolumeName/SnapshotsVolumeName = <name>-data/-snapshots`; Swarm-аналоги; `ListNodeObjectsAsync` — префикс `etcd-node-` + `etcdnode=member`, без regex формата. |
| `EtcdNodeProvisioner.cs` | Проба `http://{spec.Name}:2379`, сообщение об ошибке с `spec.Name`. |
| `MembershipDecisions.cs` | `NextNumber` удалён; `PickRemoveCandidate` — не-лидер с минимальным `CreatedRevision` (+ tie-break по `Name`); `DetectDeadReplacement` — минимальный `CreatedRevision` среди `ManagedDeadFact`. |
| `MembershipProcess.cs` | `TickAsync`: `EtcdContourMembers.Build(members, used, options.InstallationId)`; `inProgress` по `NodeId`. `AddAsync`: fail-closed при `InstallationId is null`; `occupiedNames` = `/etcd/nodes/used/` + `nodes[].NodeId` + member names + docker-объекты; `EtcdNodeName.Generate` → `nodeName`/`nodeId` до записи листов; единый txn `NotExists` записывает `StateKey(nodeId)`, `PlacedOnKey(nodeId)`, `UsedNameKey(nodeName)` (ModRevision последнего = `CreatedRevision`); `member add` с `name: nodeName`; `apiTls.EnsureServerCertCoversAsync(nodeName, ct)` → `options.ApiTlsMaterial = freshMaterial` до `EtcdNodeSpecBuilder.Build`/`EnsureNodeAsync`; `EtcdNodeSpec(nodeName,...)`; `DeliverAndConfirmAsync(nodeName,...)`; `RemoveAsync(string nodeName, string nodeId, ...)`; `CleanupOrphanKeysAsync` по `<n>` с проверкой docker-объектов через `EtcdNodeName.TryParseDockerObjectName`, `/etcd/nodes/used/` не трогает; `ParseNodeK` удалён; добавлен `TxnFailoverAsync`. |
| `NodeSupervisor.cs` | `_problemSince`/`_lastProbed` по `string nodeName`; `nodeById`; проба `http://{m.Name}:2379`; `InspectNodeAsync(m.Name)`; `PutStateAsync(m.NodeId, ...)`; `OrphanCleanupAsync` разбирает docker-объекты через `EtcdNodeName.TryParseDockerObjectName` (`<i>` == installation ID) и защищает **только** имена из свежего member list (по peer-URL/`Member.Name`), не `/etcd/nodes/used/`; снос `RemoveNodeAsync(parts.Name, true, ct)`. |
| `IEtcdNodePasswordDelivery.cs`, `PasswordDeliveryProcess.cs` | `DeliverAndConfirmAsync(string nodeName, ILoopProgress?, CancellationToken)`; URL `https://{nodeName}:8080/api/etcd/password`, `InstancesPrefix + nodeName`. |
| `SeedLifecycleProcess.cs` | `ExactManagedK` → `ExactManaged(member, installationId, usedRevisions)` через `EtcdContourMembers.TryResolve`; `SeedConditionResult.NodeStates` по `string NodeId`; `Evaluate(..., used, installationId)`; `PickHealthyManagedAsync` по минимальному `CreatedRevision` и `http://{m.Name}:2379`; добавлен `installationIdProvider` для живого installation ID seed; запись `ADMINPANEL_API__ENDPOINTS__0..N` из задачи 3 сохранена. |
| `ApiTlsProcess.cs` | `CanonicalDns(members, params string[] extra)` — core + `members[].Name` + `extra`, `Enumerable.Range(1,7)` удалён; новый `EnsureServerCertCoversAsync(string nodeName, ct)` возвращает `Result<ApiTlsServerMaterial>`, перевыпускает с сохранением CA-полей и `updated_by:"etcdnode"` при отсутствии `nodeName` в SAN; `ProcessServerAsync`/`ValidateServerAsync` используют `ReissueServerAsync`. |
| `ReconcileLoop.cs` | `ReadNodesAsync` возвращает `(nodes, used)`; `FactsPhase`: `EtcdContourMembers.Build(members, used, options.Current.InstallationId)`; порядок тиков не изменён. |
| `ServiceCatalog.cs` | Проверено: префикс `etcd-node-` зарезервирован, правка не нужна. |
| `TlsGenerator.cs` | `ServerSanDns` — core (`etcdnode`, `etcd-seed`, `localhost`, `host.docker.internal`), `etcd-node-1..7` удалены. |
| `AdminPanelSpecBuilder.cs` | Удалён legacy-цикл `ADMINPANEL_ETCD__ENDPOINTS__{k-1}=http://etcd-node-{k}:2379`; `Env` — пустой словарь, декларацию пишет seed. |
| `ContourCleanup.cs`, `StartupParameters.cs` | Комментарии → `etcd-node-<i>-<n>` / префикс компонента; префиксная логика без изменений. |
| `EtcdDomainParser.cs` | `Dictionary<string, ManagedNodeView>` по 16-hex `<n>`, `/etcd/nodes/used/<name>` игнорируется (`segments[3]="used"`), сортировка по `NodeId`. |
| `EtcdDomainInfo.cs` | `ManagedNodeView(string NodeId, string? State, string? PlacedOn)`. |
| `EtcdQuery.cs` | `EtcdManagedNodeDto(string NodeId, ...)`, маппинг `n.NodeId`; `OverviewQuery.cs`, `SnapshotRefresher.cs`, `Program.cs` согласованы. |
| `deploy/tls/gen.sh` | `SERVER_SAN` = core + `DNS:etcd-seed`, `DNS:localhost`, `DNS:host.docker.internal`, `IP:127.0.0.1`; маркер перегенерации `DNS:host.docker.internal`; сообщение без `etcd-node-1..7`. |
| `deploy/etcd/*`, `docker/etcdnode/Dockerfile` | Комментарии со ссылкой на `arch/etcdnode/04-placement.md` §2.1, без предсказуемых managed-имён. |

## Команды и логи

Все команды — в фоне (`run_in_background: true`), единый env-префикс при каждой команде, полный вывод в `/tmp/datacluster-stage14-checks/*.log`.

| Команда / проверка | job id | EXIT | Лог | Результат |
|---|---|---|---|---|
| grep задачи 4 + `git diff --check` (первый прогон) | `bash-909bde51f6e6447a` | 0 | `/tmp/datacluster-stage14-checks/task4-gates.log` | grep1 пусто (1); grep2 — 2 совпадения **только в `src/tests/`** (задачи 5–6); `git diff --check` чист (0) |
| гейты §6.1, первый прогон | `bash-a9f2596539c74930` | 0 | `/tmp/datacluster-stage14-checks/task4-61-gates.log` | найден 1 остаток `etcd-node-<k>` в комментарии `SnapshotLoop.cs`, исправлен |
| сборка 3 production-проектов (первый прогон) | `bash-4c89c82fb7424d51` | 0 | `/tmp/datacluster-stage14-checks/task4-prod-build.log` | 2 ошибки в `SettingsAwareEtcdNodeDriver.cs` (сигнатуры интерфейса), исправлены; AdminPanel/StartupPanel `0/0` |
| сборка 3 production-проектов (второй прогон) | `bash-810f90247fe74551` | 0 | `/tmp/datacluster-stage14-checks/task4-prod-build-2.log` | 1 ошибка `CS7036` в `PutEtcdConfigHandler.cs` (новый `Build`), исправлена |
| повторные grep-гейты задачи 4 + §6.1 + `git diff --check` | `bash-e172c914bf5a40ae` | 0 | `/tmp/datacluster-stage14-checks/task4-gates-2.log` | **все 4 grep — пусто (EXIT 1)**, `git diff --check` — пусто (EXIT 0) |
| сборка 3 production-проектов (финальная) | `bash-f890049a46204086` | 0 | `/tmp/datacluster-stage14-checks/task4-prod-build-3.log` | `EtcdNode.App`, `AdminPanel.Api`, `StartupPanel.Api`: **Предупреждений: 0, Ошибок: 0** |
| полная сборка решения `src/DataCluster.slnx -c Release` | `bash-73e62d23c21e41e0` | 0 (команда), `EXIT_FULLBUILD=1` | `/tmp/datacluster-stage14-checks/task4-full-build.log` | 26 ошибок `CS0535/CS1503/CS1061` **только в `src/tests/**`** (неадаптированные фейки/тесты задач 5–6); production — `0 warning / 0 error` |

## Правка по ревью (N1)

- Ревью: `stage-14/review-task-4.md`, N1 **[Критично]**: при `options.InstallationId is null` и `config.Nodes=0` `CleanupOrphanKeysAsync` удалял `state`/`placed_on` живых managed-узлов (обе защиты — `EtcdContourMembers.Build` и docker-объекты — при null пусты).
- Исправление в `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` (`CleanupOrphanKeysAsync`): добавлен fail-closed-возврат `Result.Success()` при `options.InstallationId is null` **до** чтения member list/docker-объектов и любых удалений, с поясняющим комментарием по-русски (согласовано с `NodeSupervisor.OrphanCleanupAsync` и каноном `arch/etcdnode/00-etcd-contract.md` §5, `processes/a-membership.md` A6). Упрощена защита по docker-объектам: `id = options.InstallationId.Value` после гейта, `TryParseDockerObjectName` по всем объектам.
- Повторные проверки (фоново, полные логи):
  - `/tmp/datacluster-stage14-checks/task4-fix-gates.log`, job `bash-8bcf28afb5624314`, `EXIT=0`: grep задачи 4 (2 команды) и гейты §6.1 (3 команды) — пусто (`EXIT_GREP1=1`, `EXIT_GREP2=1`, `EXIT_G1=1`, `EXIT_G2=1`, `EXIT_G3=1`), `git diff --check` — `EXIT_DIFFCHECK=0`.
  - `/tmp/datacluster-stage14-checks/task4-fix-build.log`, job `bash-6c74aaf633cc4192`, `EXIT=0`: `EtcdNode.App`, `AdminPanel.Api`, `StartupPanel.Api` — `Предупреждений: 0, Ошибок: 0` (`EXIT_BUILD_...=0`).

## Правка по решению №5 (активные объекты и удаление `used`)

База: `5251384` (канон), `1a437ec` (спека), production `26120a4`. План: `stage-14/plan.md` §5 задача 4, §6.1.

### Красная фаза

- Временная мутация `EtcdNodeName.Generate` → `return Format(installationId, 0);` (игнорирует `occupiedNames`), файл восстановлен из git.
- `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --filter Generate_AvoidsOccupiedNames`: `Failed! - Failed: 1, Passed: 0, Skipped: 0, Total: 1`, `EXIT_RED=1`, ожидаемое сообщение `Expected occupied {...} to not contain "etcd-node-00a3-0000000000000000"` — лог `/tmp/datacluster-stage14-checks/task4-fix2-red.log`, jobs `bash-f4728170db124a00` (первая попытка, `CS0162`) и `bash-e60dfe8e923d4359` (итоговая).
- Базовая сборка `EtcdNode.UnitTests` перед мутацией: `0 warning / 0 error`, `EXIT_BASELINE=0`, `/tmp/datacluster-stage14-checks/task4-fix2-baseline.log`.
- Красные фазы для удаления `used` и `ListRunningNodeIdsAsync` — в задаче 5 после добавления assertions (по плану).

### Изменения по файлам

| Файл | Результат |
|---|---|
| `EtcdNodesParser.cs` | `UsedName(string Name, string NodeId, ulong ModRevision)`; `ParseUsed` извлекает `NodeId` из значения `<n>` (16 hex) с фоллбеком `EtcdNodeName.TryParse(name)` → `x16`; добавлены `using System.Globalization;` и `using DataCluster.EtcdNode.Core.Membership;`; комментарии без «append-only». |
| `EtcdNodeDriver.cs` | Добавлен `IEtcdNodeDriver.ListRunningNodeIdsAsync(ct)`: Plain — `ListContainersAsync(prefix, all: false)` + `HasMemberLabel` + `EtcdNodeName.TryParse` → `<n>`; Swarm — `ListServiceRecordsAsync("etcd-node-")` + `HasMemberLabel` + `ListTasksAsync(svc.Name)` с `State == "running"` → `<n>`; stopped/exited и одни тома не попадают. |
| `SettingsAwareEtcdNodeDriver.cs` | Прокси `ListRunningNodeIdsAsync(ct) => Inner.ListRunningNodeIdsAsync(ct)`. |
| `MembershipProcess.cs` | `AddAsync`: `UsedNameKey(nodeName)` пишет `nodeId` (`<n>`) вместо `string.Empty`, `occupiedNames` из текущих ключей/ member list/ docker-объектов; `CleanupKeysAsync(string nodeId, IReadOnlyList<UsedName> used, ct)` удаляет `StateKey`, `PlacedOnKey` и `UsedNameKey(name)` для записей `used` с этим `<n>`; `RemoveAsync(keepTombstone:false)` получает свежий `used` из range `/etcd/nodes/` тем же тиком (или `ReadUsedAsync`) и передаёт в `CleanupKeysAsync`; `CleanupOrphanKeysAsync` (fail-closed при `InstallationId is null` сохранён) защищает ключи **только** через `driver.ListRunningNodeIdsAsync(ct)` и включает в кандидаты `<n>` из `nodes` и `used`; комментарии обновлены. |
| `NodeSupervisor.cs` | Комментарии `OrphanCleanupAsync` под решение №5: остановленные/неактивные объекты и осиротевшие атрибутированные тома удаляются через `RemoveNodeAsync(fullName, removeVolume: true, ct)`, `/etcd/nodes/used/` сироты не защищает. |
| `EtcdDomainKeys.cs`, `EtcdContourMembers.cs` | Комментарии: `/etcd/nodes/used/<name>` — текущий реестр со значением `<n>`, удаляется при очистке; «append-only» убрано. |

### Повторные проверки

- `/tmp/datacluster-stage14-checks/task4-fix2-gates.log`, job `bash-b46ad7edfe0d4cec`, `EXIT=0`: гейт §6.1 `append-only|никогда не удаляется|история выданных имён|все когда-либо выданные|CleanupOrphanKeysAsync.*не трогает.*used` по `arch/ src/ spec.md` — **только 2 совпадения в `src/tests/**`** (задача 5: `EtcdContourMembersTests.cs:9`, `MembershipProcessLeaderEndpointTests.cs:563`), production/arch/spec чисты; гейты §6.1 №1–3 и grep задачи 4 по `arch/`, `src/DataCluster.*`, `deploy/`, `docker/` — пусто (`EXIT=1`); гейт №5 (`ListRunningNodeIdsAsync` / `RemoveNodeAsync(fullName, removeVolume: true`) — непусто (`EXIT=0`); `git diff --check` — `EXIT_DIFFCHECK=0`.
- `/tmp/datacluster-stage14-checks/task4-fix2-build.log`, job `bash-e85e208a0eac48ac`, `EXIT=0`: `EtcdNode.App`, `AdminPanel.Api`, `StartupPanel.Api` — **Предупреждений: 0, Ошибок: 0** (`EXIT_BUILD_...=0`).

## Отклонения и непроверенное

- Отклонений от таблицы §5 задачи 4 нет; N1 ревью закрыт точечной правкой без расширения скоупа (см. «Правка по ревью (N1)»), повторное ревью будет делать новый субагент. Дополнительно затронуты 5 production-файлов в скоупе `src/DataCluster.EtcdNode.App/**` и `EtcdNodeName.cs` — только для согласования сигнатур/DI (`SettingsAwareEtcdNodeDriver`, `Program`, `PutEtcdConfigHandler`, `SnapshotLoop`, внутренний `TryParseDockerObjectName`); тестовые файлы не трогались.
- `MembershipProcess` принимает `ApiTlsProcess? apiTls = null` опциональным последним аргументом: в production DI (`Program.cs`) он всегда инъецируется; в_unit-ригах без TLS-процесса перевыпуск SAN пропускается (чтобы не ломать существующие риги до задачи 5).
- `SeedLifecycleProcess` дополнительно принимает `Func<ushort?>? installationIdProvider` (живой installation ID из снапшота `/settings/**`), прежний необязательный `ushort? installationId` сохранён.
- Финальная зелёная сборка решения, 7 юнит-серий, `DataCluster.E2ePrepare`, интеграционные прогоны и приёмочный прогон панели **не проверялись** в задаче 4: ожидаемая промежуточная несобираемость из-за ещё не адаптированных тестов (задачи 5–6; в т.ч. 3-аргументный `UsedName` и `ListRunningNodeIdsAsync`), приёмка — в задаче 7.
- Живое поведение новых путей (однократная NotExists-запись с `CreatedRevision`, перевыпуск SAN до контейнера, orphan-cleanup по свежему member list, запись `ADMINPANEL_API__ENDPOINTS__0..N`, парсинг `<n>` в AdminPanel) проверено только сборкой и соответствием канону; runtime-прогоны — за задачами 5–7.
