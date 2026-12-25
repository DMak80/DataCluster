# Этап 14, задача 3 — Ядро контракта имён (production): отчёт

Ветка `feat-etcd-gateway`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`.
Канон — источник истины (`e8e5fde`).

## Чек-лист

- [x] П.1 `EtcdNodeName.cs` (Format/TryParse/TryParsePeerUrl/Generate)
- [x] П.2 `IEtcdGateway.MemberAddAsync` + `EtcdGateway` (`string? name`)
- [x] П.3 `SettingsKeys.InstallationId`
- [x] П.4 `EtcdDomainKeys` (`StateKey(string)`, `PlacedOnKey(string)`, `UsedNamesPrefix`, `UsedNameKey`)
- [x] П.5 `EtcdNodesParser` (`ManagedNodeState(string,...)`, `UsedName`, `ParseUsed`)
- [x] П.6 `EtcdContourMembers` (`ManagedMember`, `Build`)
- [x] П.7 `EtcdNodeSpecBuilder` (`Build(string nodeName,...)`, `InitialCluster`)
- [x] П.8 `Options.BuildSeedSettings` (installation ID, без endpoint-цикла)
- [x] П.9 `SeedBootstrapProcess` (перенимание installation ID, без падения bootstrap)
- [x] П.10 `EtcdNodeSettingsApplier` + `EtcdProvisioningOptions` (`InstallationId`)
- [x] П.11 `SeedLifecycleProcess` (запись `ADMINPANEL_API__ENDPOINTS__0..N` до self-stop)

### Красная/зелёная фаза

- [x] Красная: два теста в `EtcdGatewayTests.cs` → `dotnet build ... -c Release` → FAIL (`CS1501`, 2 ошибки), лог `/tmp/datacluster-stage14-checks/task3-red.log`, `EXIT=1`, job `bash-3ec8bf1775414912`
- [ ] Зелёная: финальная фиксируется в задаче 7 (промежуточная несобираемость из-за тестовых реализаций `IEtcdGateway` ожидаема)

### Проверки

- [x] grep-гейты задачи 3
- [x] `git diff --check`

## Результаты по пунктам

- **П.1** `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeName.cs` (create): regex `^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$` (`k` исключён), `Parts(ushort InstallationId, ulong NodeId, string Name)`, `Format` (`x4`/`x16`, InvariantCulture), `TryParse`, `TryParsePeerUrl` (строго `http://<name>:2380`), `TryParseInstallationId` (4 строчных hex), `Generate` (8 байт CSPRNG → `ulong`, 16 попыток, `InvalidOperationException`).
- **П.2** `src/DataCluster.Shared.Etcd/Client/IEtcdGateway.cs:45`, `EtcdGateway.cs:286–303`: пятый параметр `string? name`; тело `name is { Length: > 0 }` → анонимный объект с `name`, иначе без поля.
- **П.3** `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs`: `InstallationId = Prefix + "etcdnode/installationId"`.
- **П.4** `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs`: `StateKey(string nodeId)`, `PlacedOnKey(string nodeId)`, `UsedNamesPrefix = NodesPrefix + "used/"`, `UsedNameKey(string name)`.
- **П.5** `src/DataCluster.EtcdNode.Core/Etcd/EtcdNodesParser.cs`: `ManagedNodeState(string NodeId, string? State, string? PlacedOn)` (16-hex `<n>` через `IsNodeId`), `UsedName(string Name, ulong ModRevision)`, `ParseUsed(kvs)` (по `/etcd/nodes/used/<name>`, сортировка по `ModRevision`, затем `Name`); `segments[3]="used"` узлом не становится.
- **П.6** `src/DataCluster.EtcdNode.Core/Membership/EtcdContourMembers.cs`: `ManagedMember(string Name, string NodeId, ulong CreatedRevision, EtcdMember Member)`, `Build(members, used, installationId)` + `TryResolve` (peer-URL → `EtcdNodeName.TryParsePeerUrl`, `<i>` == installationId, `<name>` в `used` → `CreatedRevision = ModRevision`); `NamePrefix`/`ParseK` удалены.
- **П.7** `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeSpecBuilder.cs`: `Build(string nodeName, ...)` и `InitialCluster(members, string nodeName)` — все флаги и запись initial-cluster по `nodeName`.
- **П.8** `src/DataCluster.EtcdNode.App/Options.cs`: `BuildSeedSettings` генерирует 16-битный ID (`RandomNumberGenerator.GetBytes(2)` → `x4`) в `SettingsKeys.InstallationId`; цикл `ADMINPANEL_API__ENDPOINTS__*` удалён (осталось 5 ключей декларации `adminpanel`).
- **П.9** `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs`: после `WriteMissingAsync` читает `SettingsKeys.InstallationId`, при валидном 4-hex перенимает в `InstallationId`, при отсутствии/невалидном пишет предупреждение без значения и **не** возвращает `Result.Failed`.
- **П.10** `src/DataCluster.EtcdNode.Core/Membership/EtcdProvisioningOptions.cs` (`ushort? InstallationId`), `src/DataCluster.EtcdNode.App/Options.cs` (`EtcdNodeOptions.InstallationId`, `Merge` валидирует 4 hex через `EtcdNodeName.TryParseInstallationId`, `Clone` копирует), `src/DataCluster.EtcdNode.App/EtcdNodeSettingsApplier.cs` (`ApplyProvisioning` выставляет `provisioning.InstallationId = candidate.InstallationId`).
- **П.11** `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedLifecycleProcess.cs`: добавлен опциональный `ushort? installationId` в конструктор; тем же тиком читается `ParseUsed`, при `condition.Met` до `TRANSFERRING_LEADER`/`REMOVING_SELF` через `SettingsStore.WriteMissingAsync` (txn `NotExists`) пишутся `/settings/services/adminpanel/env/ADMINPANEL_API__ENDPOINTS__0..N` = `https://<managedName>:8080` в порядке `CreatedRevision` из `/etcd/nodes/used/` и `...__N` = `https://etcd-seed:8080`.

## Команды и логи

### Красная фаза

- Команда: `<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage14-checks/task3-red.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage14-checks/task3-red.log`
- Job: `bash-3ec8bf1775414912`, `EXIT=1`
- Лог: `/tmp/datacluster-stage14-checks/task3-red.log`
- Результат: `CS1501` в строках 619 и 641 `EtcdGatewayTests.cs` (оба новых теста на 5-аргументной сигнатуре `MemberAddAsync`), `Ошибок: 2`. Ожидаемый красный результат подтверждён.

### Проверки после реализации

- `<env-префикс> dotnet build src/DataCluster.Shared.Etcd/DataCluster.Shared.Etcd.csproj -c Release > /tmp/datacluster-stage14-checks/task3-shared-etcd-build.log 2>&1; echo EXIT=$? >> ...` — job `bash-dfd7ef0835d74a57`, `EXIT=0`, `Предупреждений: 0, Ошибок: 0` (проверка п.2).
- `<env-префикс> dotnet build src/DataCluster.EtcdNode.Core/DataCluster.EtcdNode.Core.csproj -c Release > /tmp/datacluster-stage14-checks/task3-core-build.log 2>&1; echo EXIT=$? >> ...` — job `bash-1ba2b7c5aa3c4690`, `EXIT=1`; все ошибки (`CS1061 ... .K`, `CS1503 int→string`, `CS7036` на `Build`/`MemberAddAsync`/`ManagedMember`) находятся ТОЛЬКО в файлах задачи 4 (`MembershipProcess.cs`, `MembershipDecisions.cs`, `NodeSupervisor.cs`, старые строки `SeedLifecycleProcess.cs` с `.K`/`ExactManagedK`); в новых строках задачи 3 ошибок нет.
- Гейты (`/tmp/datacluster-stage14-checks/task3-gates.log`, job `bash-296521ce368846c9`):
  - grep по 12 файлам задачи 3 (без `SeedLifecycleProcess.cs`, где остатки `k` относятся к задаче 4) на `etcd-node-$"{k}"|etcd-node-{k}|NextNumber|newK > oldK|<i>-<k>-<n>|/etcd/nodes/<k>|StateKey\(int|PlacedOnKey\(int` — пусто, `EXIT=1`.
  - `grep -rln 'MemberAddAsync(' src/ --include='*.cs' | wc -l` → **18** (совпадает с ожиданием плана).
  - `git diff --check` — пусто, `EXIT=0`.
  - Общий grep по `src/DataCluster.EtcdNode.Core/ src/DataCluster.EtcdNode.App/` дал совпадения в файлах задачи 4 и в `obj/bin`-артефактах (`EXIT=0`) — ожидаемо до задачи 4; полный вывод сохранён в логе.

## Отклонения / непроверенное

- Отклонений от плана нет.
- Финальная зелёная сборка `src/DataCluster.slnx -c Release` и прогон двух новых тестов `MemberAddAsync_WithName_SendsNameInBody` / `MemberAddAsync_WithoutName_OmitsNameInBody` не выполняются в задаче 3: до адаптации тестовых реализаций `IEtcdGateway` и 3 старых вызовов в `EtcdGatewayTests.cs` (задачи 5–6) решение не собирается; зелёная фаза фиксируется в задаче 7 (как определено планом §5 задача 3).
- Работоспособность `SeedLifecycleProcess` п.11 (запись `ADMINPANEL_API__ENDPOINTS__0..N` в живом etcd) не проверялась прогоном — проверена только компиляцией нового кода и соответствием канону; интеграционный тест `SeedExit_WritesAdminPanelApiEndpointsByCreatedRevision` относится к задаче 5.
- `ExactManaged`/`Evaluate`/`PickHealthyManagedAsync` в `SeedLifecycleProcess` и прочие потребители `<k>` намеренно не тронуты (скоуп задачи 4).
