# Этап 14, задача 5 — Юнит-тесты: отчёт исполнения

**Ветка:** `feat-etcd-gateway`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
**База:** HEAD `f32795b` (спека `1a437ec`, канон `5251384`, production `f32795b`; прежняя база `26120a4` — см. «Правка по решению №5» ниже)
**Скоуп:** 43 уникальных юнит-файла + 14 новых тестов; `src/tests/*.IntegrationTests/**` и production не тронуты (кроме трёх временных мутаций красной фазы, восстановленных по `git diff`). Коммиты не делались.

## Чек-лист

- [x] Каркас отчёта создан и заполнялся по мере выполнения
- [x] Адаптация 43 уникальных юнит-файлов (+3 файла для сборки/гейтов: `Core/MembershipDecisionTests.cs`, `App/PutEtcdConfigHandlerTests.cs`, `PulseKeysTests.cs`, +1 фейк `Fakes/FakeSeedGateway.cs`)
- [x] 14 новых тестов (2 уже в коммите `808666f`, 12 добавлены здесь)
- [x] Красная фаза: 3 мутации → ожидаемые FAIL → восстановление → пересборка
- [x] Зелёная фаза: Release-сборка `src/DataCluster.slnx` (падение только на интеграциях задачи 6, зафиксировано)
- [x] Зелёная фаза: 7 отдельных прогонов `--no-build` — `128 / 549 / 70 / 89 / 28 / 160 / 154` = `1178`, 0 failed / 0 skipped
- [x] Гейты: `grep -rn '\[Skip\]\|Skip =' src/tests/*.UnitTests` пусто, `git diff --check` пусто, гейты 6.1 для юнитов пусто
- [x] Правка по решению №5: 3-аргументный `UsedName`, `used=<n>`, `ListRunningNodeIdsAsync`, 3 красные мутации, 1178 passed, гейт `append-only` пуст (раздел 6)

## 1. Адаптация 43 юнит-файлов

**Инвентаризация:** `task5-inventory.log`, `task5-etcdnode-inventory.log`; стартовая сборка `task5-initial-build.log` — 26 ошибок компиляции, `EXIT=1`.

| Проект | Файлов | Ключевые правки | Лог сборки |
|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | 3 | `Coordination/{FakePollGateway,FakeCoordinationGateway}.cs` — сигнатура `MemberAddAsync(..., string? name, ...)`; `EtcdGatewayTests.cs` — 3 вызова с `null` + уточнение ассерта имени | `task5-small-build.log`: `Предупреждений: 0, Ошибок: 0`, `EXIT=0` |
| `DataCluster.AdminPanel.UnitTests` | 3 | `Parsing/EtcdDomainParserTests.cs` (4 `[Fact]` под 16-hex `<n>`/`.NodeId`, негатив на `/etcd/nodes/used/<name>`), `CoreSnapshotTests.cs` (`ManagedNodeView("<n>", ...)`), `Etcd/SnapshotRefresherTests.cs` (`/etcd/nodes/<n>/...`) | `task5-small-build.log`: `0/0` |
| `DataCluster.Shared.Docker.UnitTests` | 3 | transient-литералы `etcd-node-00a3-...` | `task5-small-build.log`: `0/0` |
| `DataCluster.StartupPanel.UnitTests` | 8 | `FakeStartupDocker.ManagedName(int k)`, новый формат в ригах, `TlsGeneratorTests` — базовый SAN без `etcd-node-1..7`, `AdminPanelRepairTests` — без legacy `ADMINPANEL_ETCD__ENDPOINTS__*` | `task5-small-build.log`: `0/0` |
| `DataCluster.EtcdNode.UnitTests` | 26 + `Core/EtcdNodeNameTests.cs` (create) | сигнатуры `MemberAddAsync`/`DeliverAndConfirmAsync`/`IEtcdNodeDriver`, ключи `/etcd/nodes/<n>/{state,placed_on}` + `/etcd/nodes/used/<name>`, `InstallationId`, `CreatedRevision`, `ManagedMember(name, nodeId, ...)`, `EtcdNodeSpecBuilder.Build(string, ...)`, `EtcdContourMembers.Build(members, used, id)`, `EtcdNodeEnvTests` (5 ключей декларации без endpoint-енвов), `ConfigGateway.RangeAsync` | `task5-etcdnode-build.log`: `0/0`, `BUILD_EXIT=0` |

Дополнительно (вне списка 43, для сборки и гейтов 6.1): `Core/MembershipDecisionTests.cs` (сигнатура `ManagedMember`), `App/PutEtcdConfigHandlerTests.cs` (`RangeAsync`), `PulseKeysTests.cs` (`/etcd/nodes/<n>/state`), `Fakes/FakeSeedGateway.cs` (`ModRevisions` для `CreatedRevision`). Оставлены без правок 5 файлов AdminPanel по плану (`Alerting/WorkerUnhealthyRuleTests.cs`, `Discovery/DiscoveryResponseParserTests.cs`, `Inspection/OverviewMapperTests.cs`, `Program/AdminPanelEnvironmentSourceTests.cs`, `Program/ApiOptionsTests.cs`) — произвольные строки-примеры, не проверяющие контракт managed-имени.

**Переработаны без удалений (9 `[Fact]`):** `Core/MembershipDecisionsTests.cs` (3), `Etcd/EtcdNodesParserTests.cs` (6). Все старые тесты сохранены, `Skip` не добавлялись, бюджеты/таймауты не менялись.

## 2. 14 новых тестов

Сверка: `task5-contract-checks.log` — все 14 присутствуют.

| № | Тест | Файл | Источник |
|---|---|---|---|
| 1 | `MemberAddAsync_WithName_SendsNameInBody` | `Shared.Etcd.UnitTests/EtcdGatewayTests.cs` | уже в `808666f` |
| 2 | `MemberAddAsync_WithoutName_OmitsNameInBody` | `Shared.Etcd.UnitTests/EtcdGatewayTests.cs` | уже в `808666f` |
| 3 | `Format_UsesFourHexInstallAndSixteenHexNode_NoK` | `EtcdNode.UnitTests/Core/EtcdNodeNameTests.cs` | добавлен |
| 4 | `TryParsePeerUrl_ExtractsParts` | `Core/EtcdNodeNameTests.cs` | добавлен |
| 5 | `TryParsePeerUrl_RejectsLegacyAndForeignInstall` | `Core/EtcdNodeNameTests.cs` | добавлен |
| 6 | `Generate_AvoidsOccupiedNames` | `Core/EtcdNodeNameTests.cs` | добавлен |
| 7 | `Build_UsesFullMemberNameInFlags` | `Core/EtcdNodeSpecBuilderTests.cs` | добавлен |
| 8 | `Build_UsesUsedRevisionAndCurrentInstallation` | `Core/EtcdContourMembersTests.cs` | добавлен |
| 9 | `EnsureNode_UsesFullNameForContainerAndVolumes` | `Docker/EtcdNodeDriverContainerSpecTests.cs` | добавлен |
| 10 | `AddAsync_PassesGeneratedNameToMemberAdd_AndWritesNodeStateAndUsedName` | `Provisioning/MembershipProcessLeaderEndpointTests.cs` | добавлен |
| 11 | `DeliverAndConfirmAsync_UsesMemberNameUrl` | `Provisioning/PasswordDeliveryProcessTests.cs` | добавлен |
| 12 | `WriteMissingAsync_WritesInstallationIdOnce` | `Provisioning/SeedBootstrapProcessTests.cs` | добавлен |
| 13 | `SeedExit_WritesAdminPanelApiEndpointsByCreatedRevision` | `Provisioning/SeedLifecycleProcessTests.cs` | добавлен (move-leader по минимальному `CreatedRevision`, endpoints 10 → 20 + seed) |
| 14 | `EnsureServerCertCoversAsync_ReissuesWithPendingMemberName` | `Services/ApiTlsProcessTests.cs` | добавлен |

## 3. Красная фаза

**Команда:** сборка двух целевых юнит-проектов + 3 фильтрованных прогона `dotnet test ... --no-build --filter`, полный вывод в `/tmp/datacluster-stage14-checks/task5-red.log` (job `bash-cf1108648f3e4790`).

Три временные мутации production:
1. `EtcdGateway.MemberAddAsync` — тело `new { peerURLs = peerUrls, isLearner }` без `name`;
2. `EtcdNodeName.Generate` — `return Format(installationId, 0)` (игнорирует `occupiedNames`);
3. `ApiTlsProcess.CanonicalDns` — убрано добавление `extra`.

**Ожидаемые FAIL (`task5-red.log`):**
- `MemberAddAsync_WithName_SendsNameInBody`: `Expected ... to contain ""name""` (`Failed: 1, Passed: 0`, `TEST_GATEWAY_EXIT=1`);
- `Generate_AvoidsOccupiedNames`: `Expected occupied {...} to not contain "etcd-node-00a3-0000000000000000"`;
- `EnsureServerCertCoversAsync_ReissuesWithPendingMemberName`: `Expected DnsNames(json.CertPem) {...} to contain {..., "etcd-node-00a3-8f3c9a21b4e60d58"}, but could not find {"etcd-node-00a3-8f3c9a21b4e60d58"}` (`Failed: 2, Passed: 0`, `TEST_ETCDNODE_EXIT=1`).

**Восстановление:** `git checkout --` трёх файлов → `task5-red-restore.log`: `RESTORE_EXIT=0`, `git diff` по трём файлам пуст, `git status` по `src/DataCluster.Shared.Etcd src/DataCluster.EtcdNode.Core src/DataCluster.EtcdNode.App` пуст; пересборка `0/0`, `BUILD_SHARED_EXIT=0`, `BUILD_ETCDNODE_EXIT=0`.

## 4. Зелёная фаза: сборка и 7 прогонов

**Release-сборка:** `<env-префикс> dotnet build src/DataCluster.slnx -c Release` → `/tmp/datacluster-stage14-checks/task5-release-build.log`, `EXIT=1`: `Предупреждений: 0, Ошибок: 4`, все 4 ошибки — `CS0535` в `src/tests/DataCluster.EtcdNode.IntegrationTests/**` (`Api/EtcdNodeApiFactory.cs:58,175`, `Membership/MembershipProcessTests.cs:38,728`), область задачи 6. Все production-проекты и все 7 юнит-проектов собраны без ошибок и предупреждений.

**7 отдельных прогонов** (`dotnet test <P>/<P>.csproj -c Release --no-build`, env-префикс при каждой команде, job `bash-395071f6577d424e`; полные логи в `/tmp/datacluster-stage14-checks/task5-unit-<P>.log`):

| Проект | Лог | Результат | EXIT |
|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | `task5-unit-DataCluster.Shared.Etcd.UnitTests.log` | `Passed: 128, Failed: 0, Skipped: 0` | 0 |
| `DataCluster.EtcdNode.UnitTests` | `task5-unit-DataCluster.EtcdNode.UnitTests.log` | `Passed: 549, Failed: 0, Skipped: 0` | 0 |
| `DataCluster.Shared.Core.UnitTests` | `task5-unit-DataCluster.Shared.Core.UnitTests.log` | `Passed: 70, Failed: 0, Skipped: 0` | 0 |
| `DataCluster.Shared.Docker.UnitTests` | `task5-unit-DataCluster.Shared.Docker.UnitTests.log` | `Passed: 89, Failed: 0, Skipped: 0` | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | `task5-unit-DataCluster.Shared.Metrics.UnitTests.log` | `Passed: 28, Failed: 0, Skipped: 0` | 0 |
| `DataCluster.AdminPanel.UnitTests` | `task5-unit-DataCluster.AdminPanel.UnitTests.log` | `Passed: 160, Failed: 0, Skipped: 0` | 0 |
| `DataCluster.StartupPanel.UnitTests` | `task5-unit-DataCluster.StartupPanel.UnitTests.log` | `Passed: 154, Failed: 0, Skipped: 0` | 0 |
| **Итого** | — | **1178 passed / 0 failed / 0 skipped** | **0** |

## 5. Гейты, отклонения, непроверенное

**Гейты (`task5-final-gates.log`):**
- `grep -rn '\[Skip\]\|Skip =' src/tests/*.UnitTests --include='*.cs'` → пусто;
- `git diff --check` → `DIFF_CHECK_EXIT=0`, пусто;
- гейты 6.1 (3 регулярки старых формул) на `src/tests/*.UnitTests --include='*.cs'` → все пусто.

**Отклонения от формулировки плана:**
- 2 из 14 новых тестов (`EtcdGatewayTests`) уже добавлены коммитом задачи 3 `808666f`; здесь добавлены 12 оставшихся, итого ровно 14, счётчики 128 / 549 совпали с планом.
- Дополнительно адаптированы 3 файла вне списка 43 (`Core/MembershipDecisionTests.cs`, `App/PutEtcdConfigHandlerTests.cs`, `PulseKeysTests.cs`) и 1 фейк (`Fakes/FakeSeedGateway.cs`) — требовались для сборки и гейтов 6.1.
- `EtcdNodeNameTests.TryParsePeerUrl_RejectsLegacyAndForeignInstall` и `EtcdContourMembersTests.MultiplePeerUrls_DecisionOnFirstMatchingUrl` уточнены под фактический контракт: чужой `<i>` в peer-URL отклоняется на уровне `EtcdContourMembers.Build`, а `TryParsePeerUrl` проверяет только синтаксис; проверки усилены, не ослаблены.

**Не проверено в задаче 5 (область задач 6–7):**
- Интеграционные тесты и их адаптация (`src/tests/*.IntegrationTests/**`) — 4 ошибки сборки зафиксированы в `task5-release-build.log`;
- Образы `DataCluster.E2ePrepare`, интеграционные серии, приёмочный прогон панели, глобальные гейты 6.1 по всему `arch/ src/ deploy/ docker/`.

---

## 6. Правка по решению №5 (`/etcd/nodes/used/<name>` — текущий реестр, удаление при очистке, защита только running-объектами)

**База:** `f32795b` (канон `5251384`, production `f32795b`, спека `1a437ec`). Незакоммиченная адаптация 43 юнит-файлов и 14 тестов сохранена и уточнена без отката, без новых тестов и без дублирования `CS0111`.

### Что уточнено

| Файл | Правка |
|---|---|
| `Core/EtcdNodeNameTests.cs` | 3-аргументный `UsedName(foreign.Name, foreign.NodeId.ToString("x16", CultureInfo.InvariantCulture), 10)` |
| `Core/EtcdContourMembersTests.cs` | хелпер `Used(n, revision)` → `UsedName($"etcd-node-{Install:x4}-{n}", n, revision)`; комментарий «append-only реестр» → «текущий реестр» |
| `Etcd/EtcdNodesParserTests.cs` | `UsedName("etcd-node-00a3-7f3c9a21b4e60d58", "7f3c9a21b4e60d58", 42)` |
| `Keys/KeyContractTests.cs` | `UsedName(name, "7f3c9a21b4e60d58", 42)` + `using System.Globalization;` (для `CultureInfo.InvariantCulture` в `ManagedMember`) |
| `Provisioning/MembershipProcessProgressTests.cs` | `UsedNameKey(NodeName)` = `NodeId` (`<n>`); `RunningDriver.ListRunningNodeIdsAsync` |
| `Provisioning/MembershipProcessLeaderEndpointTests.cs` | `UsedNameKey(Name(k))` = `NodeId(k)`; `RunningDriver.ListRunningNodeIdsAsync` (+ `RunningNodeIdsOverride`/`ListNodeObjectsOverride`); комментарии `Append-only`/`append-only used` → «текущий реестр `used` + tombstone»; `AddAsync_PassesGeneratedNameToMemberAdd_AndWritesNodeStateAndUsedName` дополнен проверками значения `<n>` в `used`, `CleanupOrphanKeysAsync` (удаляет `state`/`placed_on`/`used` для сирот; защищают только running-объекты, stopped-контейнер и тома не защищают); `RemoveAsync_Overflow_...` — `keepTombstone:false` чистит все три ключа; `Remove_MemberNotFound_...` — `keepTombstone:true` сохраняет `used` |
| `Docker/EtcdNodeDriverContainerSpecTests.cs` | `CapturingEngine`: `all:false` → только running, `ListTasksOverride`; `EnsureNode_UsesFullNameForContainerAndVolumes` дополнен `ListRunningNodeIdsAsync` (Plain: только running-контейнеры с member-меткой; Swarm: только сервисы с running-таском; stopped/exited и тома не попадают) |
| `Provisioning/SeedLifecycleProcessTests.cs` | значения `UsedNameKey` = `NodeId(k)` вместо `string.Empty` |

### Красные фазы (`task5-fix-red.log`, job `bash-47d4de457d0b43b6`)

Три временные мутации production:
1. `EtcdNodeName.Generate` игнорирует `occupiedNames` → `Generate_AvoidsOccupiedNames`: `Expected occupied {...} to not contain "etcd-node-00a3-0000000000000000"` (`RED1_EXIT=1`);
2. `MembershipProcess.CleanupKeysAsync` не удаляет `UsedNameKey` → `AddAsync_PassesGeneratedNameToMemberAdd_AndWritesNodeStateAndUsedName`: `Expected gateway.Store {...} not to contain key "/etcd/nodes/used/etcd-node-00a3-0000000000000004" because used-ключ осиротевшего узла k=4 удалён, but found it anyhow` (`RED2_EXIT=1`);
3. `PlainEtcdNodeDriver.ListRunningNodeIdsAsync` возвращает все объекты (`all: true`) → `EnsureNode_UsesFullNameForContainerAndVolumes`: `Expected running.Value to be empty ... but found at least one item {"8f3c9a21b4e60d58"}` (`RED3_EXIT=1`).

**Восстановление:** `git checkout --` трёх файлов (`task5-fix-red-restore.log`): `RESTORE_EXIT=0`, `git diff` по ним пуст, `git status` по не-юнит-файлам пуст, пересборка `0/0`, `BUILD_EXIT=0`.

### Зелёная фаза

- Release-сборка `src/DataCluster.slnx`: `task5-fix-release-build.log`, `EXIT=1`, `Предупреждений: 0, Ошибок: 4` — все 4 `CS0535` только в `src/tests/DataCluster.EtcdNode.IntegrationTests/**` (задача 6); production и 7 юнит-проектов собраны чисто.
- 7 отдельных прогонов `--no-build` (`task5-fix-unit-*.log`, job `bash-2b203f060f6542d0`): `128 / 549 / 70 / 89 / 28 / 160 / 154` = **1178 passed / 0 failed / 0 skipped**, все `EXIT=0`.
- Гейты (`task5-fix-gates.log`, `task5-fix-old-gates.log`): `grep -rnE 'append-only|никогда не удаляется|история ВСЕХ' src/` — пусто; расширенный гейт §6.1 по `arch/ src/ spec.md` — пусто; 3 регулярки старых формул по юнитам — пусто; `grep 'Skip =\|\[Skip\]' src/tests/` — пусто; `git diff --check` — `DIFF_CHECK_EXIT=0`; `ListRunningNodeIdsAsync` в production присутствует.

**Не проверено:** интеграции задачи 6 и приёмка задачи 7.
