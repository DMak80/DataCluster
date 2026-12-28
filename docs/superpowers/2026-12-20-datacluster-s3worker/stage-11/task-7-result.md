# Этап 11, Task 7: `SyncProbeProcess` (F0–F4), Active-ветка тика и наблюдаемость

Ветка `feat-s3worker-stage-11`, worktree `.worktrees/feat-s3worker-stage-11`.

## План работы
- [x] Шаг 1 (красная фаза): 16 названных тестов (`SyncProbeProcessTests` 8, `ReconcileLoopBranchTests` 4, `WorkerMetricsTests` 4), Release-сборка FAIL (`CS0246` о `SyncProbeProcess`), `dotnet test --no-build` не запускается
- [x] Шаг 2 (реализация): `src/DataCluster.S3Worker.Core/SyncProbeProcess.cs`, Active-ветка `ReconcileLoop.cs`, `mesh_*`/`sync_probe_*` в `WorkerMetrics.cs`
- [x] Шаг 3 (зелёная фаза): отдельные Release-сборка и тесты `--no-build`, 16 юнитов, регрессия всей серии, статика

## Результаты

### Шаг 1 (красная фаза)
- Лёгкая Debug-проверка чистого кода перед запросом слота:
  `/tmp/datacluster-stage11-checks/t7-debug-pre-red-build.log` (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`),
  `/tmp/datacluster-stage11-checks/t7-debug-pre-red-tests.log` (`Passed! - Failed: 0, Passed: 182, Skipped: 0, Total: 182`, `EXIT=0`).
- Созданы 16 названных тестов:
  - `SyncProbeProcessTests` (8): `F0_NoOpWhenFreshAndNoRequest`, `F0_ProbeRequestOverridesPeriodGate`,
    `F2_ProbeMatrixAndOkAggregate`, `F2_EmptyLinksIsOkWithEmptyMatrix`, `F2_DegradedAndDownAggregates`,
    `F3_SyncReportHashMismatchTriggersBucketDiff`, `F3_SyncMaxPagesBudgetRecordsWarning`,
    `F4_AtomicBatchAndRequestDeleteOnlyOnSuccess`.
  - `ReconcileLoopBranchTests` (4): `Branch_RotationIsExclusiveOverC_D_E_G_F`,
    `Branch_OrderCThenDThenEThenGThenF`, `Branch_GErrorStopsBeforeF`,
    `Branch_ThreeArgActionsConstructorUnchanged`.
  - `WorkerMetricsTests` (4): `Metrics_MeshAcceptedConflictCleaned`,
    `Metrics_SyncProbeRunsAndLinks`, `Metrics_SyncProbePairs`, `Metrics_RenderContainsCanonicalNames`.
- Release-сборка (фон, env-префикс `/tmp`, отдельная команда):
  `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11 -p:NuGetAudit=false`
  → `/tmp/datacluster-stage11-checks/t7-red-build.log`: `Build FAILED`, `0 Warning(s), 2 Error(s)`,
  `CS0246` о `SyncProbeProcess` (:181, :187), `EXIT=1`; `dotnet test --no-build` не запускался.
- Слот тяжёлого прогона отпущен сразу после команды.
- Фактическая картина красной фазы (по ревью N4): к моменту красной сборки `ReconcileLoop.cs` и
  `WorkerMetrics.cs` уже содержали реализацию Task 7, поэтому 8 тестов `ReconcileLoopBranchTests` и
  `WorkerMetricsTests` компилировались; подлинно красными были 8 тестов `SyncProbeProcessTests`
  (`CS0246` о `SyncProbeProcess`). Код не переписывался ради искусственной красной фазы.

### Шаг 2 (реализация)
- Создан `src/DataCluster.S3Worker.Core/SyncProbeProcess.cs`:
  `SyncProbeProcess(SettingsRepository, ClusterClaims, IOwnS3AdminClient, string perInstallBucket, S3WorkerThresholds, string workerInstance, TimeProvider? = null)` : `RunAsync(string, CancellationToken)` + `DrainCounts()`.
  - F0: чтение домена через канал 3, гейт свежести обоих ключей по `SyncIntervalSec` либо наличие `/s3worker/probes/<C>` в `Items`; при свежести и отсутствии заявки — no-op без журнала.
  - F1: `journal(op=sync-probe, phase=started)` под живым клэймом `<C>`.
  - F2: параллельный `ProbeAsync` каждой `RUNNING`-ноды по DNS из portalloc; матрица только настроенных линков (`links` минус `denylist`, не-`RUNNING`, без DNS); агрегат `OK` (включая пустую матрицу)/`DEGRADED`/`DOWN`; отказ отдельной пробы фиксируется в `probe_error` без фейла тика.
  - F3: постраничная сверка `SyncReportAsync` по `(from, to)` по `Ordinal` с бюджетом `SyncMaxPages` на сторону; при расхождении страницы — diff `ListBucketEntriesAsync` по `(key, modTimeUnixMs)` (`missing`, `extra`, `lag_bytes`) и `lag_objects` из `fetchQueueDepth` статуса приёмника; агрегат `SYNCED`/`LAGGING`/`DIVERGED`; превышение бюджета/отказ пары → `last_error` без подмены счётчиков.
  - F4: обе половины с общим `checked_unix` пишутся одним батчем `WriteObjectsAsync` только после успеха, затем `settings/delete` точного `/s3worker/probes/<C>`, journal `probed`; при отказе — только `probe_error`/`last_error` в существующие ключи с сохранением `state`/`checked_unix`, заявка живёт, journal `probe-failed`; `DrainCounts()` отдаёт 7 предписанных счётчиков.
- `src/DataCluster.S3Worker.App/ReconcileLoop.cs`: сохранён 3-аргументный `ReconcileLoopActions` (добавлены необязательные `Rotate`, `AddNode`, `RemoveNode`, `MeshGovernance`, `SyncProbe`); расширен `Create(...)` необязательными процессами; Active-ветка — эксклюзивно `H` по заявке `/s3worker/rotations/<C>` (journal `rotate` в метриках), иначе `C → D → E → G → F`, ошибка G прерывает ветку до F; `MeshGovernor.DrainCounts()` и `SyncProbeProcess.DrainCounts()` переносятся в `WorkerMetrics`.
- `src/DataCluster.S3Worker.App/WorkerMetrics.cs`: добавлены `MeshOperation`/`MeshOperations`, `SyncProbe`/`SyncProbeOperations`, `ReconcilePhase`, фаза `rotate`; в `Render()` — `s3worker_mesh_operations_total{result="accepted"|"conflict"|"cleaned"}` и `s3worker_sync_probe_total{result="runs-ok"|"runs-failed"|"links-ok"|"links-offline"|"pairs-synced"|"pairs-lagging"|"pairs-diverged"}`.
- Лёгкая Debug-проверка после реализации: `t7-debug-green-build5.log` (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`); `t7-debug-green-tests3.log` (16/16); `t7-debug-green-all-unit.log` (198/198, база 182 + 16 Task 7).

### Шаг 3 (зелёная фаза)
- Лёгкая Debug-проверка перед запросом слота: `t7-debug-green-build5.log` (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`),
  `t7-debug-green-tests3.log` (`Passed: 16, Failed: 0, Skipped: 0`), `t7-debug-green-all-unit.log` (`Passed: 198, Failed: 0, Skipped: 0`).
- Финальный зелёный прогон по выданному слоту (отдельные команды, `--no-build` для тестов, env-префикс `/tmp` при каждой команде):
  - сборка `/tmp/datacluster-stage11-checks/t7-green-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 16 юнитов `/tmp/datacluster-stage11-checks/t7-green-tests.log`:
    `Passed! - Failed: 0, Passed: 16, Skipped: 0, Total: 16`, `EXIT=0`;
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t7-green-all-unit.log`:
    `Passed! - Failed: 0, Passed: 198, Skipped: 0, Total: 198`, `EXIT=0` (база 182 + 16 Task 7).
- Слот тяжёлого прогона отпущен сразу после прогона.
- Статика `/tmp/datacluster-stage11-checks/t7-static.log`: `grep -c 'mesh_'` = 3, `grep -c 'sync_probe_'` = 3,
  `git diff --stat src/tests/DataCluster.S3Worker.UnitTests/NodeSupervisorTests.cs` → пусто,
  `git diff --check` → `DIFFCHECK_EXIT=0`; `grep -rn 'Shared.Etcd\|IEtcdGateway\|/v3/kv/'` → пусто (`ETCD_GREP_EXIT=1`);
  `grep -rn 'DllImport\|LibraryImport'` → пусто (`PINVOKE_GREP_EXIT=1`); 8 + 4 + 4 тестовых методов.

## Статус проверок
- Красная фаза: пройдена (`EXIT=1`, `CS0246` о `SyncProbeProcess`, `dotnet test --no-build` не запускался).
- Реализация: завершена; все 16 названных тестов сверены с каноном `arch/s3worker/06-sync-probes.md` §1–§4,
  `processes/f-sync-probe.md` F0–F4, `arch/s3-clusters/03-observation-statuses.md` §1–§3,
  `arch/s3worker/08-operability.md` §1/§4/§5 и контрактами Tasks 2–6.
- Зелёная фаза: пройдена (Release-сборка `0 Warning(s), 0 Error(s)`; 16/16 юнитов; регрессия 198/198;
  Debug-проверка 16/16 и 198/198; статика зелёная); после правок ревью N1–N5 повторный
  Release-прогон `0 Warning(s), 0 Error(s)`, 16/16 и 198/198, Debug 198/198, статика зелёная.
- Все 16 названных тестов: `F0_NoOpWhenFreshAndNoRequest`, `F0_ProbeRequestOverridesPeriodGate`,
  `F2_ProbeMatrixAndOkAggregate`, `F2_EmptyLinksIsOkWithEmptyMatrix`, `F2_DegradedAndDownAggregates`,
  `F3_SyncReportHashMismatchTriggersBucketDiff`, `F3_SyncMaxPagesBudgetRecordsWarning`,
  `F4_AtomicBatchAndRequestDeleteOnlyOnSuccess`, `Branch_RotationIsExclusiveOverC_D_E_G_F`,
  `Branch_OrderCThenDThenEThenGThenF`, `Branch_GErrorStopsBeforeF`,
  `Branch_ThreeArgActionsConstructorUnchanged`, `Metrics_MeshAcceptedConflictCleaned`,
  `Metrics_SyncProbeRunsAndLinks`, `Metrics_SyncProbePairs`, `Metrics_RenderContainsCanonicalNames`.

## Правки по ревью Task 7

1. `N1 [Средняя]` Отказ `settings/delete` после успешного батча больше не откатывает свежие статусы
   к старому снапшоту и не считается провалом прохода: добавлен ограниченный ретрай сноса заявки
   (3 попытки под живым клэймом), при сохранении отказа — journal `probed` с `last_error` и `runs-ok`;
   по канону `f-sync-probe.md` F4 заявка сносится ПОСЛЕ успешной фиксации обеих половин.
   Сценарий добавлен в `F4_AtomicBatchAndRequestDeleteOnlyOnSuccess`.
2. `N2 [Средняя]` Перед удалением `/s3worker/probes/<C>` добавлена живая сверка клэйма
   (`EnsureOwnedAsync`, в т.ч. на каждой попытке ретрая); потеря клэйма не откатывает
   уже зафиксированные статусы и не инкрементирует `runs-failed`. Сценарий добавлен в
   `F4_AtomicBatchAndRequestDeleteOnlyOnSuccess`.
3. `N3 [Низкая]` Устранён двойной инкремент `ReconcileBranch("supervise")` за Active-тик:
   счётчик ведётся один раз в `RunActiveBranchAsync`, удалён из `TickAsync`.
4. `N4 [Низкая]` Фактическая картина красной фазы отражена выше (раздел «Шаг 1»).
5. `N5 [Низкая]` Добавлен пульс живости для длинных внешних S3-операций по образцу
   `SnapshotExporter.PulseAsync`: необязательные `Action? pulse = null, TimeSpan? pulsePeriod = null`
   в `SyncProbeProcess` и обёртка `PulseAsync` вокруг параллельного `ProbeAsync` и постраничной
   сверки пар; проверка пульса добавлена в `F2_ProbeMatrixAndOkAggregate`.
- Проверки после правок (Debug перед запросом слота, затем Release-прогон по выданному слоту,
  отдельные команды, `--no-build` для тестов, env-префикс `/tmp` при каждой команде;
  слот отпущен сразу после прогона):
  - `/tmp/datacluster-stage11-checks/t7-review-debug-build2.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - `/tmp/datacluster-stage11-checks/t7-review-debug-tests2.log`: `Passed! - Failed: 0, Passed: 198, Skipped: 0, Total: 198`, `EXIT=0`;
  - `/tmp/datacluster-stage11-checks/t7-review-release-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - `/tmp/datacluster-stage11-checks/t7-review-release-tests.log`: `Passed! - Failed: 0, Passed: 16, Skipped: 0, Total: 16`, `EXIT=0`;
  - `/tmp/datacluster-stage11-checks/t7-review-release-all-unit.log`: `Passed! - Failed: 0, Passed: 198, Skipped: 0, Total: 198`, `EXIT=0`;
  - `/tmp/datacluster-stage11-checks/t7-review-static.log`: `mesh_=3`, `sync_probe_=3`,
    `NODE_SUPERVISOR_DIFF=` (пусто), `DIFFCHECK_EXIT=0`, `ETCD_GREP_EXIT=1`, `PINVOKE_GREP_EXIT=1`,
    `8 + 4 + 4` тестовых методов.

## Не проверено
- Подключение процессов к DI в `Program.cs` и 8 новых прикладных маршрутов (Task 8).
- Живые docker-сценарии зонда и наблюдаемости с `owns3:dev` (Task 9).
- Release-сборка всей solution, 8 юнит-серий, `E2ePrepare`, интеграционные серии (Task 10).
