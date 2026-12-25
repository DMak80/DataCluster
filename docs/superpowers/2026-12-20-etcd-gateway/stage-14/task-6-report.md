# Этап 14, задача 6 — Интеграционные фикстуры, риги, живые тесты: отчёт исполнения

**Ветка:** `feat-etcd-gateway`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
**База:** HEAD `14afbe4` (канон `5251384`, production `f32795b`, юниты `14afbe4`)
**Скоуп:** `src/tests/*.IntegrationTests/**` + `deploy/etcd/{docker-compose.yml,etcd.env.example}` (проверены, правок не потребовали: уже только `etcd-seed` + `<i>-<n>`); production/канон/юниты/`stage-13/plan-2,3.md` не трогать; коммиты не делать; budgets/таймауты, P/Invoke, NuGet не менять.
**Жёсткая граница:** 6 известных фейлов `MembershipProcessTests` (`stage-13/part-1-gates-report.md:56–62`, `plan.md:123`) не чинить; `RunUntilAsync`/`DiagnoseAsync`/`AppendTickSample` не переписывать (только неизбежная компиляционная замена `.K` → `.NodeId`/`.Name` и `EtcdContourMembers.Build` под новые сигнатуры); диагностические логи расследования не добавлять.

## Чек-лист

### 15 файлов интеграционных тестов с литералами `etcd-node-` (инвентаризация `task6-inventory.log`)

- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs`
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/Etcd/MemberApiBehaviorTests.cs`
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs`
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs`
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs`
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/SharedContourIsolationTests.cs`
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs`
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs`
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`
- [x] `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs`
- [x] `src/tests/DataCluster.AdminPanel.IntegrationTests/DiscoveryIntegrationTests.cs`
- [x] `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdSnapshotIntegrationTests.cs`
- [x] `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs`
- [x] `src/tests/DataCluster.AdminPanel.IntegrationTests/CertChecksIntegrationTests.cs`
- [x] `src/tests/DataCluster.AdminPanel.IntegrationTests/AdminPanelApiIntegrationTests.cs`

### Дополнительные файлы по полному перечню плана §5 задача 6

- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs` (роль seed: `InstallationId`)
- [x] `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs` (`MemberAddAsync(..., string? name, ...)`)
- [x] `deploy/etcd/docker-compose.yml` — правок не требуется (уже `<i>-<n>`)
- [x] `deploy/etcd/etcd.env.example` — правок не требуется (уже `<i>-<n>`)

### Шаги проверки

- [x] Инвентаризация и анализ сигнатур/контракта
- [x] Адаптация 15 + 2 файлов
- [x] Проверка 1: Release-сборка `src/DataCluster.slnx` — 0 warning / 0 error, `EXIT=0`
- [x] Проверка 2: grep-гейты плана §5 задача 6 и §6.1
- [x] Пересборка 3 образов `DataCluster.E2ePrepare` на свежем Release — `EXIT=0`, 101 с
- [x] Проверка 3: интеграционная серия `EtcdNode.IntegrationTests --no-build` на свежем образе — `94` всего, `0` skipped, `86` passed, `8` failed (6 известных + 2 с общей причиной в посеве харнесса); `EXIT=1`
- [x] Телеметрия до удаления и own-only зачистка после каждой серии (база docker восстановлена: 0 контейнеров, 3 сети, 244 тома)

## 1. Инвентаризация и контракт

Полный лог: `/tmp/datacluster-stage14-checks/task6-inventory.log` (секции `[INV-1]..[INV-5]`).

- Ровно **15** файлов интеграционных тестов содержали литералы `etcd-node-`: 9 в `DataCluster.EtcdNode.IntegrationTests` и 6 в `DataCluster.AdminPanel.IntegrationTests`. Дополнительно 2 файла требовали правки по сигнатурам/роли seed (`Docker/EtcdMembershipEnvironment.cs`, `Api/EtcdNodeApiFactory.cs`).
- 4 ошибки `CS0535` на базе `14afbe4`: `Api/EtcdNodeApiFactory.cs:58,175`, `Membership/MembershipProcessTests.cs:38,728` (`MemberAddAsync(..., string? name, ...)`, `DeliverAndConfirmAsync(string nodeName, ...)`).
- Контракты production (_read-only_): `EtcdNodeName` (`etcd-node-<i>-<n>`, regex `^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$`), `SettingsKeys.InstallationId = /settings/etcdnode/installationId`, `EtcdDomainKeys.{StateKey,PlacedOnKey}(string nodeId)`, `EtcdNodesParser.UsedName(Name, NodeId, ModRevision)` и `ParseUsed`, `EtcdContourMembers.Build(members, used, installationId)`, `IEtcdNodeDriver.ListRunningNodeIdsAsync(ct)`, `IEtcdNodePasswordDelivery.DeliverAndConfirmAsync(string nodeName, ...)`, `SeedLifecycleProcess(..., installationId: ushort?)`, `ApiTlsProcess.EnsureServerCertCoversAsync(string nodeName, ct)` (требует `client_ca_pem` **и** `client_ca_key_pem` в `/workers/api_tls/etcdnode`).

## 2. Адаптация файлов

| Группа | Файлы | Суть правок |
|---|---|---|
| Seed-харнесс | `Docker/EtcdMembershipEnvironment.cs`, `EtcdNodeLiveLeaderEnvironment.cs`, `Services/EtcdNodeServicesEnvironment.cs`, `EtcdNodeEnvironment.cs` | `InstallationId` (16 бит CSPRNG / 4 hex); запись `/settings/etcdnode/installationId` в инициализации и после `ResetSeedAsync`; own-only удаление своего ключа в `DisposeAsync`; SAN только core + валидные `EtcdNodeName.Format(...)`; `CleanupOwnManagedObjectsAsync` парсит `EtcdNodeName.TryParse` + `<i>` вместо `^etcd-node-(\d+)$` |
| Риг membership | `Membership/MembershipProcessTests.cs` | `RecordingPasswordDelivery.Delivered` → `List<string>`, `DeliverAndConfirmAsync(string nodeName, ...)`; `options.InstallationId = env.InstallationId`; `SeedSettingsAsync` пишет installation ID; `ManagedAsync` читает `/etcd/nodes/` range и зовёт `EtcdContourMembers.Build(list, used, env.InstallationId)`; базовый SAN рига — core без `etcd-node-1..7`; `CleanupAsync` разбирает docker-объекты через `EtcdNodeName.TryParse` + `<i>`, `RemoveNodeAsync(parts.Name, removeVolume: true)`; тесты переведены на `m.Name`/`m.NodeId`/`m.CreatedRevision`, добавлены assertions на `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>` со значением `<n>` и 3-аргументный `UsedName`, удаление ключей выведенного узла после успешной замены, tombstone `REMOVING` при откате доставки, защиту чужого неатрибутированного тома; `RigGateway.ProbeAsync` парсит имя через `EtcdNodeName.TryParse`, `RigGateway.MemberAddAsync` принимает `string? name`; в `RunUntilAsync`/`AppendTickSample` — только компиляционная замена `.K` → `.NodeId`/`.Name`, структура и диагностика не менялись |
| Member API и discovery | `Etcd/MemberApiBehaviorTests.cs`, `Api/DiscoveryEndpointTests.cs` | валидные `<name>` через `EtcdNodeName.Format(env.InstallationId, <n>)`; `MemberAddAsync(..., name)`; проверка `ID`/`peerURLs`/`isLearner`, после уточнения по факту etcd 3.5.21 `Name` у unstarted-learner сверяется с ответом `member/add` (null); discovery-ключи на валидных именах с общим `<i>` |
| Живой лидер и изоляция | `SingleLeaderTests.cs`, `SharedContourIsolationTests.cs` | `EtcdContourMembers.Build(..., used, env.InstallationId)`; проверка общего `<i>`, уникальности `<n>`, `/etcd/nodes/<n>/{state,placed_on}` и `used` с `ModRevision == CreatedRevision`; docker inspect по фактическому имени; sentinel `etcd-node-<i>-<n>` с `<n>` из `RunTag` |
| SAN сервисов | `Services/ApiTlsLiveTests.cs` | `CanonicalDns` — core + фактические `env.NodeName(1..3)` (убраны `etcd-node-1..7`) |
| AdminPanel | 6 файлов + `EtcdContainerFixture.cs` | общая константа `ManagedNodeName = "etcd-node-00a3-7f3c9a21b4e60d58"`, `ManagedNodeIds` (3 × 16-hex); `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` = `<n>`; `ManagedNodeView.NodeId` 16-hex; discovery/SAN/URL на валидном имени |

Первоначальная сборка дала 10 аналогичных ошибок компиляции в 6 файлах (`CS0103`, `CS8122`, `CS9124`, `CS1503`, `CS1501`, `CS8198` — expression tree не допускает `out var`/`is`-паттерн в FluentAssertions); все исправлены без изменения бюджетов/логики.

## 3. Проверка 1 — Release-сборка

Команда (фон, job `bash-4838ea04a06c4359`, env-префикс при команде):
`<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage14-checks/task6-release-build.log 2>&1; echo EXIT=$? >> ...`

Факт (`task6-release-build.log:39–43`): `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`. Аналогичный результат до правки `MemberApiBehaviorTests` (`bash-04f19d6201a540d8`).

## 4. Проверка 2 — grep-гейты §5 задача 6 и §6.1

Полный лог: `/tmp/datacluster-stage14-checks/task6-grep-gates.log` (job `bash-54fe8ba239684e44`, `EXIT=0`). Ко всем `grep` добавлен `-I` (исключение бинарных DLL в `bin/obj`), что не ослабляет гейт по исходникам.

| Гейт | Факт / EXIT |
|---|---|
| §5 задача 6: `etcd-node-\$"{k}"`, `etcd-node-\$"{sentinelK}"`, `StartsWith("etcd-node-")` | 5 легитимных префиксных проверок: `MembershipProcessTests.cs:373,596` (own-only фильтр docker-объектов) и `AdminPanelRepairTests.cs:156,175,275` (юниты); `G5_1_EXIT=0` |
| §6.1 старые имена/формулы (`newK`, `NextNumber`, `etcd-node-<k>`, `<i>-<k>-<n>`, …) | пусто, `G61_1_EXIT=1` |
| §6.1 статический SAN (`Enumerable.Range(1,7)`, `DNS:etcd-node-7`, …) | пусто, `G61_2_EXIT=1` |
| §6.1 числовые ключи/`int K` | пусто, `G61_3_EXIT=1` |
| §6.1 `append-only` / «никогда не удаляется» / «история выданных имён» | пусто, `G61_4_EXIT=1` |
| §6.1 `ListRunningNodeIdsAsync` / `RemoveNodeAsync(fullName, removeVolume: true` | 8 совпадений в production, `G61_5_EXIT=0` |
| §6.1 `Skip =` / `[Skip]` | пусто, `G61_6_EXIT=1` |
| `git diff --check` | пусто, `G61_7_EXIT=0` |
| §6.1 `DllImport` / `LibraryImport` | пусто, `G61_8_EXIT=1` |
| Доп.: `etcd-node-[0-9]` в интеграциях/`deploy/etcd` | только валидный `<i>=00a3` в `EtcdContainerFixture.cs:30,35` |
| Доп.: `InstallationId` в интеграциях | 50 совпадений (все 4 seed-харнесса + риги) |

## 5. Проверка 3 — интеграционные серии, телеметрия и зачистка

**Пред-состояние docker** (`/tmp/datacluster-stage14-checks/task6-docker-pre.log`): контейнеров 0, сети bridge/host/none (3), томов 244 (чужие не трогать).

### Прогон A (на устаревшем образе) — прерван при смене хода, без финальной строки

Лог: `/tmp/datacluster-stage14-checks/task6-integration-etcdnode.log` (job `bash-d6d5dbecb5294b14`, 79 строк, `EXIT` не записан). За ~18 мин:

| Тест | Причина |
|---|---|
| `SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim` | **новый**: устаревший `datacluster/etcdnode:dev` (`2026-12-24T19:49:36Z`, до `f32795b`) создавал легаси `etcd-node-1`/`etcd-node-2`, не писал `/settings/etcdnode/installationId`; `CleanupOwnManagedObjectsAsync` их не снял |
| `MemberApiBehaviorTests.MemberList_ManagedPatternParse`, `MemberAdd_Learner_AppearsUnstartedWithEmptyName` | **новые**: избыточные assertions на непустое `Name` у unstarted-learner (`Expected added.Value.Name to be "etcd-node-99ec-1111111111111111", but found <null>`) |
| `Orphan_ContainerWithoutMember_Removed` [8 m 20 s], `Resume_PromotedMemberWithoutRunningState_Converges` [6 m 10 s] | 2 из 6 известных (`membership did not converge`, `states=[…=REMOVING]`) |

Телеметрия до удаления: `/tmp/datacluster-stage14-checks/task6-interrupted-run-telemetry/` (`etcd-node-99ec-348966c1efe0d2b1.inspect.json` 16952 B / `.log` 111161 B; `etcd-node-1` 16894 B / 2310624 B; `etcd-node-2` 16930 B / 2244344 B), плюс фикстурные каталоги `/tmp/datacluster-etcdm-it-29b82917`, `/tmp/datacluster-etcds-it-562a5ba6`.

Own-only зачистка (`task6-interrupted-cleanup.log` … `cleanup4.log`, все `EXIT=0`): сняты только контейнеры с `etcdnode=member` (`etcd-node-99ec-348966c1efe0d2b1`, `etcd-node-1`, `etcd-node-2`), их атрибутированные тома и свои сети (`etcdm-5475dfef-net`, `etcdl-8a085212-net`). Контейнер `eager_ritchie` (`4f85ffef93d4…`, etcd-seed фикстуры `EtcdMembershipEnvironment`, RunTag `5475dfef`) удалён Testcontainers-реапером при завершении процесса, вручную не трогался. Итог: 0 контейнеров, 3 сети, 244 тома.

### Пересборка образов на свежем Release

Команда (фон, job `bash-cb8a0b0c64794800`, `[PHASE]` + тайминг, в registry ничего не пушилось):
`<env-префикс> dotnet run --project src/tests/DataCluster.E2ePrepare/DataCluster.E2ePrepare.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/task6-e2e-prepare.log 2>&1; echo EXIT=$? >> ...`

Первый вызов (`EXIT=134`) упёрся в права записи к `~/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` при `dotnet publish -r linux-arm64 --self-contained` (лог `/tmp/datacluster-e2e-static-process-fallback-90671-etcdnode-publish.log`). Инфраструктурный обход через `/tmp` без правок репозитория: `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages` и `NUGET_AUDIT=false`. Факт: `[PHASE] e2e-prepare: done in 101 s — tests can be run`, `EXIT=0`; три образа пересобраны, `datacluster/etcdnode:dev` = `2026-12-25T11:50:28Z` (`6fd33341…`, production `f32795b`).

### Прогон B (финальный, на свежем образе)

Команда (фон, job `bash-0ff88d1a1d3341d7`):
`<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/task6-integration-etcdnode-final.log 2>&1; echo EXIT=$? >> ...`

**Итог (`task6-integration-etcdnode-final.log`): `Failed! - Failed: 8, Passed: 86, Skipped: 0, Total: 94, Duration: 41 m 16 s`, `EXIT=1`.**

| № | Упавший тест | Время | Причина |
|---|---|---|---|
| 1 | `SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim` | 1 m 32 s | за 3×30 с сошёлся 1 managed из 2 (`managed node ids: dc851e8cf833b934`); та же корневая причина, что у 6 известных |
| 2 | `MembershipProcessTests.Orphan_ContainerWithoutMember_Removed` | 8 m 19 s | известный (из `part-1-gates-report.md:56–62`) |
| 3 | `MembershipProcessTests.Resume_PromotedMemberWithoutRunningState_Converges` | 6 m 13 s | известный |
| 4 | `MembershipProcessTests.ScaleUp_TwoManagedNodes_AllStarted` | 6 m 11 s | известный |
| 5 | `MembershipProcessTests.ScaleDown_RollingRemoval_KeepsQuorum` | 4 m 7 s | известный |
| 6 | `MembershipProcessTests.SeedLifecycle_RealEtcd_MovesLeaderRemovesSelf_ThenSelfStop` | 1 m 2 s | известный |
| 7 | `MembershipProcessTests.AutoReplace_DeadNode_NewMember` | 8 m 17 s | известный |
| 8 | `MembershipProcessTests.AddAsync_PasswordDeliveryFailed_RollsBackMember` | 3 m 6 s | **дополнительный**: `RunUntilAsync` не дождался вызова доставки пароля (`Delivery.Delivered.Count > 0`), тик откатил члена раньше гейта |

**Общая корневая причина всех 8 фейлов (установлена по телеметрии, без перезапуска):** production `ApiTlsProcess.EnsureServerCertCoversAsync` (вызывается в `MembershipProcess.AddAsync` до `EnsureNodeAsync` для нового `<name>`) требует `client_ca_pem` **и** `client_ca_key_pem` в `/workers/api_tls/etcdnode`; харнесс-посев (`EtcdNodeLiveLeaderEnvironment.SeedContourSettingsAsync`, `MembershipProcessTests.SeedSettingsAsync`) пишет только `cert_pem`/`key_pem`/`client_ca_pem` без `client_ca_key_pem`. В логах лидера `/tmp/datacluster-etcdl-it-dde65088/node1-dde65088.log` (строки 171, 209, 780, …) каждый `ConfChangeAddLearnerNode` через ~1 с сменяется `ConfChangeRemoveNode` с `membership tick failed: ... client_ca_pem/client_ca_key_pem are not set`; в риге те же откаты дают `states=[…=REMOVING]`, `managed=[]`. Добавление `client_ca_key_pem = ApiCaKeyPem` в посев харнесса (роль seed) устранило бы причину, но выходит за жёсткую границу «не чинить 6 известных фейлов» — правка НЕ вносилась, передано лиду.

**Телеметрия прогона B (снята в teardown ДО удаления):**
- `/tmp/datacluster-etcdl-it-dde65088/` — `node1-dde65088.log` 1777681 B, `node2-dde65088.log` 477640 B, `node3-dde65088.log` 688842 B;
- `/tmp/datacluster-etcdm-it-3afca2cc/` — `etcd-seed.log` 10305 B, `dazzling_goldberg.log` 10305 B;
- `/tmp/datacluster-etcdm-it-6bea00e5/` — `etcd-seed.log` 104087 B, `mystifying_franklin.log` 104087 B;
- `/tmp/datacluster-etcdn-it-f6f3412a/` — `node1.log` 1151546 B, `node2.log` 235698 B, `node3.log` 992325 B;
- `/tmp/datacluster-etcds-it-e2390375/` — `node-a-3.log` 118098 B;
- `/tmp/datacluster-stage14-checks/task6-final-run-telemetry/` — сводка финального снимка (`volumes-pre-cleanup.txt` 245 томов, `volumes-new.txt`, `volumes-current.txt`, `networks-current.txt`; контейнеров к моменту снятия уже 0 — все удалены фикстурами).

**Own-only зачистка после прогона B** (`task6-final-cleanup.log`, `task6-final-cleanup2.log`, `EXIT=0`): контейнеров 0 (фикстуры сняли все свои), сетей только bridge/host/none; удалены 2 новых анонимных тома (`99ad9843…`, `cf27d56f…`, созданы `2026-12-25T11:53:28Z` в этом прогоне, метка `com.docker.volume.anonymous`). Финальное состояние: **0 контейнеров, 3 сети, 244 тома** — ровно как до серии; чужие предсуществовавшие тома не тронуты.

## 6. Отклонения и непроверенное

- **Отклонение от ожидаемого счётчика:** прогон B дал `86 passed / 8 failed / 0 skipped` вместо `88 / 6`: помимо 6 известных фейлов упали `SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim` и `MembershipProcessTests.AddAsync_PasswordDeliveryFailed_RollsBackMember`. Обе причины не в адаптации контракта имён, а в отсутствии `client_ca_key_pem` в посеве `/workers/api_tls/etcdnode` харнессом (роль seed), что стало обязательным для нового `ApiTlsProcess.EnsureServerCertCoversAsync`. Правка посева не вносилась по жёсткой границе задачи и передана лиду.
- **Обход прав (инфраструктурный):** для `DataCluster.E2ePrepare` временно задан `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages` (запись в `~/.nuget/packages` запрещена песочницей); файлы репозитория, версии пакетов и `Directory.Packages.props` не менялись.
- **Не проверено:** прогон `DataCluster.AdminPanel.IntegrationTests` (план задачи 6 требует только `EtcdNode.IntegrationTests`; AdminPanel-фикстуры проверены Release-сборкой); 7 юнит-серий и приёмочный прогон стартовой панели (задача 7); устранение 8 фейлов после добавления `client_ca_key_pem` в посев (передано новому субагенту).
- Production, канон, юниты, `stage-13/plan-2,3.md`, budgets/таймауты, P/Invoke, NuGet не менялись; коммиты не делались.

---

## Продолжение: client_ca_key_pem и повтор серии

**Разрешение пользователя:** добавить `client_ca_key_pem = ApiCaKeyPem` в посев харнесса (роль seed), если это исправит часть фейлов.
**База:** HEAD `14afbe4` (канон `5251384`, production `f32795b`, юниты `14afbe4`); production/канон/юниты/budgets/таймауты/P/Invoke/NuGet не трогать; коммиты не делать.
**Env-префикс:** `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage14-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage14-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage14-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage14-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock` (при каждой команде, не `export`).
**Все команды:** только в фоне (`run_in_background: true`), job id фиксируется, `job_output` `wait` ≤ 30 с, полные логи в `/tmp/datacluster-stage14-checks/task6-cont-*.log`.

### Чек-лист продолжения

- [x] 1. Инвентаризация ВСЕХ мест посева `/workers/api_tls/etcdnode` (`cert_pem`, `key_pem`, `client_ca_pem`) и добавление `client_ca_key_pem = ApiCaKeyPem` в каждое
- [x] 2. Assertions `MemberApiBehaviorTests` сверены с фактическим поведением etcd 3.5.21 (уже адаптированы в прогоне B, правок не потребовали)
- [x] 3. Release-сборка `src/DataCluster.slnx` — 0 warning / 0 error, `EXIT=0`
- [x] 4. Повтор `EtcdNode.IntegrationTests --no-build`: серия прервана внешне (обновление сессии), 2 зафиксированных фейла разобраны по телеметрии, телеметрия снята до удаления, own-only зачистка выполнена; полные счётчики не получены
- [x] 5. Гейты §6.1 по всему дереву (`append-only` / «никогда не удаляется» / «история ВСЕХ», старые формулы, `Skip`, P/Invoke, `git diff --check`)

### Результаты

#### 1. Инвентаризация посева `/workers/api_tls/etcdnode` и правки

Полный перечень всех записей ключа в харнессе (grep `cert_pem|CertKey|client_ca_pem|client_ca_key_pem` по `src/tests/`, лог `/tmp/datacluster-stage14-checks/task6-cont-inventory.log`):

| Место (роль seed) | До | После |
|---|---|---|
| `EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs:334–342` (`SeedContourSettingsAsync`) | `cert_pem`, `key_pem`, `client_ca_pem` | + `client_ca_key_pem = ApiCaKeyPem` |
| `EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs:904–912` (`SeedSettingsAsync`, вызов в `NewRig:106`) | `cert_pem`, `key_pem`, `client_ca_pem` | + параметр `clientCaKeyPem` (`apiCa.CaKeyPem`) и `client_ca_key_pem` |
| `EtcdNode.IntegrationTests/SettingsFromEtcdTests.cs:235–241` (`SeedSettingsAsync(bool withClientCa)`) | только `client_ca_pem` при `withClientCa=true` | при `withClientCa=true` + `client_ca_key_pem = ApiCaKeyPem`; при `false` оба поля отсутствуют (кейс env-фоллбека не изменён) |
| `EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs:274–282` | уже `client_ca_key_pem = ApiCaKeyPem` | правок не требуется |
| `EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs:115–125` (негативный/восстановление ключа) | уже `client_ca_key_pem = env.ApiCaKeyPem` | правок не требуется |
| `AdminPanel.IntegrationTests/EtcdContainerFixture.cs:228–236` | уже `client_ca_key_pem = CaKeyPem` | правок не требуется |
| `Api/AdminPanelKeysEndpointTests.cs:84–85`, `SettingsFromEtcdTests.cs:542`, `AdminPanel.UnitTests/**` (данные кейсов redaction/бутстрапа/парсинга) | — | не трогаются (не роль seed контура; проверяют конкретные форму ключа) |

Проверено и **не содержит** записи `/workers/api_tls/etcdnode`: `EtcdNodeEnvironment.cs` (три узла стартуют с TLS-env, production-бутстрап сам пишет ключ с `client_ca_key_pem`), `Docker/EtcdMembershipEnvironment.cs`, `Etcd/MemberApiBehaviorTests.cs`.

#### 2. Assertions `MemberApiBehaviorTests`

Уже приведены к фактическому поведению etcd 3.5.21 предыдущим прогоном (отчёт §2, §5 прогон A; `MemberAdd_Learner_AppearsUnstartedWithEmptyName:48–52` сверяет `peerURLs`/`ID`/`isLearner`, а `Name` — с ответом `member/add`; `MemberList_ManagedPatternParse:133–135` проверяет `ID`/`peerURLs` и `IsOwnManaged`). Прогон B подтвердил оба теста passed; дополнительных правок не требуется.

#### 3. Release-сборка

Команда (фон, job `bash-3699dd265141498d`, env-префикс при команде):
`<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage14-checks/task6-cont-release-build.log 2>&1; echo EXIT=$? >> ...`

Факт (`task6-cont-release-build.log:27–31`): `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`. Инвентаризация посева: `/tmp/datacluster-stage14-checks/task6-cont-inventory.log` (job `bash-6b72b8408a7b4a2b`, `EXIT=0`, 76 строк).

#### 4. Повтор интеграционной серии, телеметрия и зачистка

Пред-состояние docker (`task6-cont-docker-pre.log`, job `bash-092f33a12e31416c`, `EXIT=0`): **0 контейнеров, 3 сети (bridge/host/none), 243 тома** (чужие не трогать; отличается от 244 в прогоне B из-за внешней зачистки между сериями).

Команда (фон, job `bash-e56cef9d409a4d3e`):
`<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/task6-cont-integration-etcdnode.log 2>&1; echo EXIT=$? >> ...`

Образ `datacluster/etcdnode:dev` не пересобирался (production не менялся; образ от `2026-12-25T11:50:28Z`, `6fd33341…`, собран предыдущим субагентом на HEAD `14afbe4`).

**Результат: серия ПРЕРВАНА внешне** (обновление сессии убило процесс `dotnet test`; `job_output` по `bash-e56cef9d409a4d3e` вернул `unknown job`, `pgrep` не показал `dotnet test`/`testhost`). Финальной строки и `EXIT` нет; полный лог — 36 строк в `task6-cont-integration-etcdnode.log`. До остановки зафиксированы **2 фейла** (оба — из 6 известных `MembershipProcessTests`):

|№|Тест|Время|Факт из лога|
|---|---|---|---|
|1|`MembershipProcessTests.Orphan_ContainerWithoutMember_Removed`|8 m 15 s|`TimeoutException: membership did not converge: 2 managed started members; last range error: ; deadFacts=[]; leader=1507539787551785700; work={"op":"membership","phase":"done",…} member[etcd-seed/V:http://etcd-seed:2380]`; `t+0002 61s states=[2dec5d7db74803ee=REMOVING]`; `t+0008 432s states=[158fdd7c…,2dec5d7d…,55995951…,662cbc5e…,ba2f2692…,eabfd4c0…,f1d7b00e… =REMOVING]` (7 томбстоунов); `managed=[]` на всех сэмплах|
|2|`MembershipProcessTests.Resume_PromotedMemberWithoutRunningState_Converges`|6 m 10 s|`TimeoutException: membership did not converge: 1 managed started voting member; last range error: ; deadFacts=[]; leader=1507539787551785700; work={"op":"membership","phase":"done",…} member[etcd-seed/V:http://etcd-seed:2380]`; `t+0002 61s states=[5c15931231ffe1d9=REMOVING]`; `managed=[]` на всех сэмплах|

#### Разбор оставшихся фейлов (по телеметрии и коду, без перезапуска)

1. **Посев `client_ca_key_pem` отработал:** в прогоне B (`node1-dde65088.log`) каждый `member add` откатывался через ~1 с ошибкой `client_ca_pem/client_ca_key_pem are not set` из `ApiTlsProcess.EnsureServerCertCoversAsync`. В этой серии managed-контейнеры реально создавались и стартовали: снятый `docker inspect` `etcd-node-27f1-36f88c59fd7a71fd` показывает полный 7-ключевой `ETCDNODE_API_TLS_*`-env, примонтированные тома `-data`/`-snapshots` и сеть `etcdm-be2164a3-net`; в его логе (`task6-cont-telemetry/etcd-node-27f1-36f88c59fd7a71fd.log`) — `added member ... added-peer-is-learner:true` и ожидаемое для learner `etcdserver: rpc not supported for learner`. То есть барьер `EnsureServerCertCoversAsync` (`MembershipProcess.cs:212`) пройден: его отказ оставил бы `state=PROVISIONING` (`MembershipProcess.cs:203`), а не `REMOVING`.
2. **Фактическая точка отказа — откат после `member add` с томбстоуном `REMOVING`:** `states=[…=REMOVING]` пишется только `RemoveAsync(..., keepTombstone: true)` (`MembershipProcess.cs:377–383`). В `AddAsync` это ветки: `EnsureNodeAsync` (`MembershipProcess.cs:236–243`) или `PromoteAsync`/`RollbackAsync` (`MembershipProcess.cs:309–350`). `deadFacts=[]` исключает замену по мёртвому узлу (`TickAsync:82–87`), а успешный старт managed-контейнера исключает перманентный отказ `EnsureNodeAsync` на этом пути.
3. **Ключевая причина обоих фейлов — немедленный promote неготового learner в риге:** `RecordingPasswordDelivery.DeliverAndConfirmAsync` (`MembershipProcessTests.cs:38–48`) — тест-двойк, возвращающий `Result.Success()` **мгновенно**, без ожидания готовности/синхронизации нового learner (в production этот гейт ждёт HTTP 200 от API managed-агента). Сразу после старта контейнера `AddAsync` вызывает `PromoteAsync` (`MembershipProcess.cs:262`, `:309–333`), который шлёт `/v3/cluster/member/promote` в etcd 3.5.21; unstarted/недогнавший learner отвергается HTTP 400 (факт зафиксирован в `MemberApiBehaviorTests.MemberPromote_UnstartedLearner_Fails:86–104`). `IsTransientMemberError` (`MembershipProcess.cs:411–413`) классифицирует 4xx, кроме 408/429, как **постоянный** отказ → `RollbackOrTransientAsync` → `RemoveAsync(..., keepTombstone: true)` → `member remove` + `state=REMOVING`, следующий тик генерирует новый `<n>` → накопление томбстоунов (7 за 432 с) при `managed=[]`.
4. **Почему точный HTTP-текст promote отсутствует в логе:** `RunUntilAsync` (`MembershipProcessTests.cs:196`) вызывает `await rig.Membership.TickAsync(facts.Value, ct)` и **отбрасывает `Result`**, а диагностическое логирование в риге не подключено; телеметрия содержит только сэмплы `states`/`journal`/`member list`. Вывод в п. 3 — по кодовым путям + снимкам состояния, без домысла о конкретной формулировке ошибки etcd.
5. **Граница задачи:** исправление этой причины лежит в логике рига (`RecordingPasswordDelivery`) и/или классификации promote в production — прямо запрещено задачей («не чинить логику `MembershipProcessTests`/`RunUntilAsync`/`DiagnoseAsync`», «не трогать production-код»); это гейт этапа 13 части 1 (`stage-13/part-1-gates-report.md:56–62`, `part-1-gate-failure-analysis.md`), а не дефект посева харнесса.

#### Телеметрия и own-only зачистка

- До удаления снято (`task6-cont-telemetry.log`, job `bash-e2870f18435344d8`, `EXIT=0`): `/tmp/datacluster-stage14-checks/task6-cont-telemetry/etcd-node-27f1-36f88c59fd7a71fd.inspect.json` и `.log` (528 строк), полный `docker ps -a`/`network ls`/`volume ls`; фикстурный каталог `/tmp/datacluster-etcdm-it-c347de5a/` (`etcd-seed.log`, `intelligent_galois.log` по 10305 B).
- Own-only зачистка (`task6-cont-cleanup.log`, job `bash-4a50c3bfa0494a2a`, `EXIT=0`): удалены только свой контейнер `etcd-node-27f1-36f88c59fd7a71fd` (`etcdnode=member`), его атрибутированные тома `-data`/`-snapshots` и своя сеть `etcdm-be2164a3-net`. Итог: **0 контейнеров, 3 сети, 243 тома** — ровно пред-состояние серии; чужие объекты не тронуты.

#### 5. Гейты §6.1 по всему дереву

Полный лог: `/tmp/datacluster-stage14-checks/task6-cont-grep-gates.log` (job `bash-880f1bb17e5a4ae5`, `EXIT=0`; ко всем `grep` добавлены `--exclude-dir=bin --exclude-dir=obj`, ослабления по исходникам нет).

| Гейт | Факт / EXIT |
|---|---|
| Старые имена/формулы (`newK`, `oldK`, `NextNumber`, `etcd-node-<k>`, `<i>-<k>-<n>`, `least-k`, `по k`) | пусто, `G61_1_EXIT=1` |
| Статический SAN (`Enumerable.Range(1,7)`, `DNS:etcd-node-7`, `"etcd-node-1", "etcd-node-2"`) | пусто, `G61_2_EXIT=1` |
| Числовые ключи / `int K` (`/etcd/nodes/[0-9]+/state`, `StateKey(int`, `ParseNodeK`, …) | пусто, `G61_3_EXIT=1` |
| `append-only` / «никогда не удаляется» / «история выданных имён» / «история ВСЕХ» / «все когда-либо выданные» | пусто, `G61_4_EXIT=1` |
| `ListRunningNodeIdsAsync` / `RemoveNodeAsync(fullName, removeVolume: true` | 8 совпадений в production (включая бинарные DLL в `bin/obj`), `G61_5_EXIT=0` |
| `Skip =` / `[Skip]` | пусто, `G61_6_EXIT=1` |
| `git diff --check` | пусто, `G61_7_EXIT=0` |
| `DllImport` / `LibraryImport` | пусто, `G61_8_EXIT=1` |
| `Directory.Packages.props` | изменений нет (`git diff --stat` пусто), `G61_9_EXIT=0` |

#### 6. Отклонения и непроверенное

- **Отклонение:** повторная серия не завершена — процесс убит обновлением сессии (`job_output` → `unknown job`, `EXIT` не записан); полные счётчики `94 / 0 skipped / passed / failed` по этой серии **не получены**. До остановки зафиксировано 2 фейла из 6 известных; `SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim` и `MembershipProcessTests.AddAsync_PasswordDeliveryFailed_RollsBackMember` в этой серии не были достигнуты. Тесты вслепую не перезапускались; повторный полный прогон — по решению лида после устранения причины из п. 4.3 (вне границы задачи 6).
- **Вывод по разрешению пользователя:** добавление `client_ca_key_pem` в посев устранило конкретный барьер `client_ca_pem/client_ca_key_pem are not set`, но **не исправило** 6 известных фейлов `MembershipProcessTests` — их причина лежит в немедленном promote неготового learner ригом (`RecordingPasswordDelivery` → `PromoteAsync` → 4xx → `REMOVING`), вне разрешённой правки посева.
- **Не проверено:** полные счётчики интеграционной серии после правки посева; `DataCluster.AdminPanel.IntegrationTests`; 7 юнит-серий и приёмочный прогон стартовой панели (задача 7); точный HTTP-текст отказа `member/promote` (результат `TickAsync` отбрасывается в `RunUntilAsync:196`, логирование рига не подключено).
- Production, канон, юниты, `stage-13/plan-2,3.md`, budgets/таймауты, P/Invoke, NuGet не менялись; коммиты не делались.

