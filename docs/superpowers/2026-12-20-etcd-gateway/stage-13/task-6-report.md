# Этап 13, часть 1, задача 6 — отчёт исполнителя

Ветка: `feat-etcd-gateway`, worktree `.worktrees/feat-etcd-gateway`.
План: `docs/superpowers/2026-12-20-etcd-gateway/stage-13/plan-1.md` §5, §2, §1.2 п.3, §6.
Канон: коммит `41b835a` (задача 5), единственный источник истины.
Коммиты не выполняются (делает лид после ревью).

## Чек-лист файлов (15)

Production (9 M):
- [x] `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`
- [x] `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`
- [x] `src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs` (только `StatusCode`/`Body` в `EtcdHttpException`)
- [x] `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
- [x] `src/DataCluster.EtcdNode.Core/Membership/MembershipDecisions.cs`
- [x] `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`
- [x] `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeSupervisor.cs`
- [x] `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`
- [x] `src/DataCluster.EtcdNode.App/Program.cs`

Unit-тесты (1 A + 4 M):
- [x] A `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/VolumeInspectTests.cs`
- [x] M `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs`
- [x] M `src/tests/DataCluster.EtcdNode.UnitTests/Core/MembershipDecisionTests.cs`
- [x] M `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessLeaderEndpointTests.cs`
- [x] M `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/EtcdNodeProvisionerProbeTests.cs`

Integration-риг (1 M):
- [x] M `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs`

## Шаги красной фазы

- [x] Написать новые/обновлённые тесты первыми
- [x] Минимальные объявления новых полей/интерфейса без логики (`VolumeMounts`, `IDockerVolumeInspector` + заглушка `GetVolumeLabelsAsync`, `EtcdHttpException.StatusCode`/`Body`, `ManagedDeadFact` поля)
- [x] Release-сборка `DataCluster.EtcdNode.UnitTests` отдельной командой → `task6-red-build.log`, `EXIT=0`, 0 warnings/0 errors
- [x] Release-сборка `DataCluster.Shared.Docker.UnitTests` отдельной командой → `task6-red-build.log`, `EXIT=0`, 0 warnings/0 errors
- [x] Запуск фильтров `--no-build` → `task6-red.log`; split (а) действительно красные / (б) регрессионные

## Шаги зелёной фазы

- [x] Полная реализация production по §5 п.0–7 и рига/фейков по п.8
- [x] Release-сборка `DataCluster.EtcdNode.UnitTests` отдельной командой → `task6-green-build.log`, `EXIT=0`, 0 warnings/errors
- [x] Release-сборка `DataCluster.Shared.Docker.UnitTests` отдельной командой → `task6-green-build.log`, `EXIT=0`, 0 warnings/errors
- [x] (доп. проверка) Release-сборка `DataCluster.EtcdNode.IntegrationTests` и `src/DataCluster.slnx` → `task6-green-build.log`, `EXIT=0`, 0 warnings/errors
- [x] Те же фильтры `--no-build` → `task6-green.log` (все `EXIT=0`)
- [x] Полная серия `EtcdNode.UnitTests` `--no-build` (537/0/0) → `task6-green-full.log`
- [x] Полная серия `Shared.Docker.UnitTests` `--no-build` (89/0/0) → `task6-green-full.log`
- [x] `git diff --check` пуст
- [x] `git diff --name-status 4c3bdb6 -- arch/ src/ frontend/ deploy/ docker/` — 29 M отслеживаемых + 1 A (`VolumeInspectTests.cs`, пока untracked) = ровно 30 путей после коммита лида

## Команды, ожидаемые/фактические счётчики, EXIT, логи

### Красная фаза (минимальные объявления, без логики)

Env-префикс литерально при каждой команде: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

1. `dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release` → `/tmp/datacluster-stage13-checks/task6-red-build.log`, ожидаемо `EXIT=0`, 0 warning/0 error; фактически `EXIT=0`.
2. `dotnet build src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release` → тот же лог, ожидаемо `EXIT=0`; фактически `EXIT=0`.
3. Фильтры `--no-build` → `/tmp/datacluster-stage13-checks/task6-red.log`:

| Фильтр | Ожидаемо (а)+(б) | Фактически | EXIT |
|---|---|---|---|
| `VolumeInspectTests` | 4 красных / 0 зелёных | Failed: 4, Passed: 0, Total: 4 | 1 |
| `EtcdNodeDriverContainerSpecTests` | 6 красных / 7 зелёных | Failed: 6, Passed: 7, Total: 13 | 1 |
| `MembershipDecisionTests` | 5 красных / 12 зелёных | Failed: 5, Passed: 12, Total: 17 | 1 |
| `MembershipProcessLeaderEndpointTests` | 7 красных / 13 зелёных | Failed: 7, Passed: 13, Total: 20 | 1 |

**(а) Действительно красные (22 случая):**
- `VolumeInspectTests`: 4 (`InspectContainer_ParsesVolumeMountNames`, `InspectVolume_ReturnsLabels`, `InspectVolume_NotFound_ReturnsNull`, `InspectVolume_NullLabels_ReturnsEmptyDictionary`) — нет `VolumeMounts` / `GetVolumeLabelsAsync` (заглушка).
- `EtcdNodeDriverContainerSpecTests`: `PlainEnsureNode_UnattributedVolume_NotDeleted_NoReuse`, `PlainEnsureNode_ExistingStoppedContainer_ReturnsFailed_NoVolumeDeleteOrCreate`, `PlainRemoveNode_AbsentContainer_UnlabeledVolumeKept`, `SwarmEnsureNode_ExistingStoppedService_ReturnsFailed_NoVolumeDeleteOrCreate`, `PlainEnsureNode_AttributedExistingVolume_Recreated`, `PlainRemoveNode_DeletesOnlyAttributedVolumes`.
- `MembershipDecisionTests`: `DetectDeadReplacement_ProblemAtThreshold_ReturnsCandidate`, `StoppedContainerYoungerThanThreshold_ReturnsCandidate`, `BlindInspectionOlderThanThreshold_ReturnsNull`, `RunningHealthSilenceAfterThreshold_ReturnsCandidate`, `LeaderUndefined_ReturnsNull`.
- `MembershipProcessLeaderEndpointTests`: `Resume_ProvisioningVotingNonLeader_StoppedContainer_Replaced`, `Rollback_AfterProvisioningFailure_KeepsTombstone_NextAddGetsNextK` (2 случая), `Add_LeaderUndefined_Transient_NoMemberAddOnLocalhost`, `Remove_MemberNotFound_StillRemovesContainerVolumesAndKeepsTombstone`, `Resume_ProvisioningVotingLeader_StoppedContainer_DoesNotReplace_RetriesNextTick`, `Promote_MemberVanished_RollsBackToTombstone`.

**(б) Регрессионные/характеризационные (32 случая, ожидаемо зелёные на старом коде):**
- `EtcdNodeDriverContainerSpecTests` (7): `PlainEnsureNode_ExistingRunningContainer_NotRecreated`, `PlainRemoveNode_AbsentContainer_LabeledVolumeDeleted`, `SwarmRemoveNode_AbsentTask_DeletesOnlyAttributedVolumes`, `RemoveOldKThenEnsureNewK_CreatesFreshContainerAndNewVolumes`, `PlainEnsureNode_ContainerSpecWithoutPortMapAndExtraHosts`, `PlainEnsureNode_HasNoDockerRestartPolicy`, `SwarmEnsureNode_ServiceTemplateWithoutPortMapAndExtraHosts`.
- `MembershipDecisionTests` (12): `PickRemoveCandidate` ×4, `QuorumRemoveGuard` ×2, `ProblemYoungerThanThreshold`, `UnstartedMemberYoungerThanThreshold`, `NoProblemSince`, `RunningHealthSilenceBeforeThreshold`, `CandidateIsLeader`, `MultipleCandidates`.
- `MembershipProcessLeaderEndpointTests` (13): `Promote_NotInSync_KeepsMemberContainerAndVolumes_RetriesNextTick`, `Remove_MemberRemoveTransient_ReturnsFailedWithoutRemovingResources`, `Remove_MemberRemoveTransientStatus_ReturnsFailedWithoutRemovingResources` (408/429/503), `Remove_MemberRemovePermanent_ReturnsFailedWithoutRemovingResources`, `AddAsync_MemberAddAndPromote_GoToLeaderClientUrl_NotLocalhost`, `RemoveAsync_Overflow_RemoveGoesToLeaderClientUrl_NotLocalhost`, `PromoteAsync_Resume_UsesLeaderClientUrl_NotLocalhost`, `Promote_LeaderUndefined_Transient_NoMutationOnLocalhost` (2), `Promote_LeaderWithoutClientUrl_Transient_NoMutationOnLocalhost`, `Promote_LeaderEndpointFails_Transient_NoLocalhostRetry`.

### Отклонения красной фазы (зафиксированы и устранены до фиксации split)
- `EtcdHttpException`:literally `public int StatusCode { get; } = statusCode;` даёт CS9124, т.к. primary-конструкторные параметры `statusCode`/`body` захвачены в `IsAuthError`/`IsLearnerUnsupported`/и др. Оставлены точные объявления из плана; обращения внутри класса заменены с `statusCode`/`body` на `StatusCode`/`Body` (поведение и прочие члены неизменны).
- `CapturingEngine.DeleteVolumeAsync`: 404 = успех (идемпотентность реального `DockerEngine`) — при `Failed(404)` старый Swarm-драйвер падал на втором проходе по общему движку `node-движок + manager`, что делало регрессионный `SwarmRemoveNode_AbsentTask_DeletesOnlyAttributedVolumes` ложнокрасным.
- `StoppedFact` в 5 `Remove_*` тестах использует `now - 300` (не `now - 1`): при `now - 1` старая формула вообще не выбирала кандидата, и регрессионные transient/permanent тесты проходили тривиально без вызова `RemoveAsync`. При `now - 300` кандидат выбирается обеими формулами, что разделяет (а)/(б) по плану §5:1149–1195.

### Зелёная фаза

Env-префикс литерально при каждой команде (см. красную фазу).

1. `dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release` → `/tmp/datacluster-stage13-checks/task6-green-build.log`, `EXIT=0`, 0 warnings / 0 errors.
2. `dotnet build src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release` → тот же лог, `EXIT=0`, 0 warnings / 0 errors.
3. `dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/... -c Release` и `dotnet build src/DataCluster.slnx -c Release` → тот же лог, оба `EXIT=0`, 0 warnings / 0 errors.
4. Фильтры `--no-build` → `/tmp/datacluster-stage13-checks/task6-green.log`:

| Фильтр | Ожидаемо | Фактически | EXIT |
|---|---|---|---|
| `VolumeInspectTests` | 4/0/0 | Failed: 0, Passed: 4, Skipped: 0, Total: 4 | 0 |
| `EtcdNodeDriverContainerSpecTests` | 13/0/0 (10 новых + 3 старых) | Failed: 0, Passed: 13, Skipped: 0, Total: 13 | 0 |
| `MembershipDecisionTests` | 17/0/0 (13 + 4) | Failed: 0, Passed: 17, Skipped: 0, Total: 17 | 0 |
| `MembershipProcessLeaderEndpointTests` | 20/0/0 (8 + 12) | Failed: 0, Passed: 20, Skipped: 0, Total: 20 | 0 |
| `EtcdNodeProvisionerProbeTests` | 1/0/0 | Failed: 0, Passed: 1, Skipped: 0, Total: 1 | 0 |

5. Полные серии `--no-build` → `/tmp/datacluster-stage13-checks/task6-green-full.log`:
   - `EtcdNode.UnitTests`: ожидаемо `537/0/0`, фактически `Passed! - Failed: 0, Passed: 537, Skipped: 0, Total: 537`, `EXIT=0` (20 s).
   - `Shared.Docker.UnitTests`: ожидаемо `89/0/0`, фактически `Passed! - Failed: 0, Passed: 89, Skipped: 0, Total: 89`, `EXIT=0` (2 s).
   - Финальная перепроверка после косметической правки пустой строки в `EtcdGateway.cs`: `dotnet build src/DataCluster.slnx -c Release` (`EXIT=0`, 0 warnings/0 errors) и обе полные серии `--no-build` (`537/0/0`, `89/0/0`, `EXIT=0`) — в хвосте тех же логов.

6. Гейты → `/tmp/datacluster-stage13-checks/task6-gates.log`:
   - `git diff --check` → пустой stdout, `EXIT=0`.
   - `git diff 4c3bdb6 -- src | grep -nE '^\+.*(TODO|FIXME|Skip)'` → пустой stdout, `EXIT=1`.
   - `git diff --name-status 4c3bdb6 -- arch/ src/ frontend/ deploy/ docker/` → 29 путей M (14 M канон + 9 M production + 4 M unit + 2 M integration); 30-й путь `A src/tests/DataCluster.Shared.Docker.UnitTests/Engine/VolumeInspectTests.cs` создан и пока untracked (коммиты делает лид), итого ровно 30 путей состава задач 0+5+6. Путей вне состава нет (`spec.md`, планы, отчёт и `src/.idea/` в этот гейт не входят и не трогались).

## Телеметрия и зачистка

- Все логи полные, в `/tmp/datacluster-stage13-checks/`: `task6-red-build.log`, `task6-red.log`, `task6-green-build.log`, `task6-green.log`, `task6-green-full.log`, `task6-gates.log`.
- Обход NuGet не потребовался: restore прошёл с заданным env-префиксом штатно (офлайн-конфиг не применялся).
- Живых docker-контейнеров/сетей/томов задача 6 не поднимала (юнит-тесты на фейках и fake HttpMessageHandler); зачистка docker-объектов не требовалась. Интеграционный риг `MembershipProcessTests` доработан по §5 п.8 (каждый тест сам чистит за собой, own-only удаление `etcd-node-9-data` в `finally` с ассертом отсутствия), но живой прогон в задачу 6 не входит.

## Отклонения, обходы, непроверенное

- `EtcdHttpException` (зафиксировано в разделе красной фазы): из-за CS9124 при захвате primary-конструкторных параметров в существующих свойствах классификации обращения внутри класса заменены `body`→`Body`, `statusCode`→`StatusCode`; объявления `StatusCode`/`Body` и поведение идентичное.
- `CapturingEngine.DeleteVolumeAsync` и `StoppedFact(now - 300)` — правки тестов для точного разделения (а)/(б) по плану §5:1149–1195 (подробности в разделе красной фазы).
- `SwarmEtcdNodeDriver.EnsureNodeAsync`: проверка существования томов выполняется на движке целевой swarm-ноды (из `_nodeEngines`) и на manager-движке; при первом проходе атрибутированный том удаляется, второй видит 404 (`Success(null)`) — идемпотентно.
- **Не проверено в задаче 6:** живые интеграционные прогоны (`DataCluster.EtcdNode.IntegrationTests`, 94/0/0, включая обновлённый риг `MembershipProcessTests`, телеметрию `etcdm-it-*` и зачистку docker), а также остальные пять юнит-серий части 1 (126/70/28/160/154) — относятся к общему гейту части 1 (§6) после ревью задачи 6. Коммит не выполнялся (делает лид).
