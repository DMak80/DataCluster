# Этап 11, Task 5: `AddNodeProcess` (D0–D7) и `RemoveNodeProcess` (E0–E6)

Ветка `feat-s3worker-stage-11`, worktree `.worktrees/feat-s3worker-stage-11`.

## План работы
- [x] Шаг 1 (красная фаза): 12 названных тестов `NodeScalingProcessTests`, Release-сборка FAIL (`CS0246` о `AddNodeProcess`/`RemoveNodeProcess`), `--no-build` не запускается
- [x] Шаг 2 (реализация): `src/DataCluster.S3Worker.Core/AddNodeProcess.cs`, `RemoveNodeProcess.cs`
- [x] Шаг 3 (зелёная фаза): отдельные Release-сборка и тесты `--no-build`, регрессия всей юнит-серии

## Результаты

### Шаг 1 (красная фаза)
- Создан `src/tests/DataCluster.S3Worker.UnitTests/NodeScalingProcessTests.cs` — 12 названных тестов:
  `D1_OneInstancePerTick`, `D1_GuardMaxNineIncludingRequests`, `D2_InvalidSecretsKeepsRequestAlive`,
  `D3_PortAllocLockAndPkiIssuedBeforeDocker`, `D4_ContainerCreatedWithCurrentEnvAndVolume`,
  `D5_HealthProbeSetsRunning`, `D6_BucketsEnsuredForNewInstance`, `D7_EndpointsAndConfigNodesRmw`,
  `D_AbortedWhenStateChangedToToRemove`, `E1_LastNodeGuardRejects`,
  `E1_NoOtherRunningNodeGuardRejects`, `E2_E6_DockerThenPrefixDeleteDenylistPortallocEndpoints`.
- Команда (фон, env-префикс обхода `/tmp`, отдельная сборка):
  `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11`
  → `/tmp/datacluster-stage11-checks/t5-red-build.log`: `Build FAILED`, `0 Warning(s), 2 Error(s)`,
  `CS0246` о `AddNodeProcess` (:413) и `RemoveNodeProcess` (:417), `EXIT=1`;
  `dotnet test --no-build` не запускался.
- Слот тяжёлого прогона отпущен сразу после команды.

### Шаг 2 (реализация)
- Создан `src/DataCluster.S3Worker.Core/AddNodeProcess.cs`: `AddNodeProcess(SettingsRepository, ClusterClaims, DockerNodeGateway, PlacementResolver, PortAlloc, PkiStore, IClusterSecretsProvider, IInstanceEnvComposer, IBucketProvisioner, S3WorkerThresholds, string workerInstance, TimeProvider? = null, Func<CancellationToken, ValueTask>? = null)` : `RunAsync(string, CancellationToken)`.
  - D0: один инстанс за тик из `NOT_INITIALIZED` + `PROVISIONING` (Ordinal); при пустых кандидатах читается journal `op=add-node, phase=started` и добивается только D7-финализатор без docker-мутаций, если надзор C перевёл `PROVISIONING → RUNNING` раньше D.
  - D1: гварды до мутаций — Active, предел 1..9 по фактическому составу включая заявки, валидные ресурсы; отказы `rejected`/`guard-limit` с живой заявкой.
  - D2: journal `op=add-node, phase=started`, снапшот «до», `TryReadAsync` + `IsCanonicalSecrets`, защита вглубину полноты спец-пары для etcd-backup → `invalid-secrets` без значений.
  - D3: валидация `placement`, `PortAlloc.EnsureAsync` под `/s3worker/locks/portalloc` (`waiting-portalloc-lock`), `EnsureClusterPkiAsync`/`EnsureNodePkiAsync`, `state=PROVISIONING` и `placed_on` до docker.
  - D4: `EnsureNodeAsync` с volume `s3w-<C>-<I>-data` и env из текущих секретов/PKI (один вызов `IInstanceEnvComposer.ComposeAsync` внутри `DockerNodeGateway`), идемпотентно по факту контейнера.
  - D5: health-проба по DNS:9000 в бюджете `NodeBootSec` → `waiting-node` либо `state=RUNNING`.
  - D6: `buckets.EnsureAsync` (`S3Worker:Bucket`, `etcd-backups`) → `buckets-failed` при отказе.
  - D7 + `NodeScalingFinalizer.FinalizeAsync`: RMW `endpoints` и `config.nodes` по `mod_revision` с сохранением `config.state`, снапшот «после», journal `done`, явный `claims.ReleaseAsync`; при `TO_REMOVE` инстанса или кластера посреди D — `aborted-state-changed`.
- Создан `src/DataCluster.S3Worker.Core/RemoveNodeProcess.cs`: `RemoveNodeProcess(SettingsRepository, ClusterClaims, DockerNodeGateway, PortAlloc, string workerInstance, TimeProvider? = null)` : `RunAsync(string, CancellationToken)`.
  - E0/E1: один инстанс за тик (`TO_REMOVE` + `REMOVING` + резюм по journal после E4), гварды до деструктива (Active-ветка с сохранением незнакомого `config.state`, не последний, есть другая `RUNNING`-нода) → `rejected` без мутаций.
  - E2–E4: journal `op=remove-node, phase=started`, `state=REMOVING` до docker, снос контейнера/volume на всех хостах (404 = ок), затем `settings/delete` точного префикса `/s3/clusters/<C>/nodes/<I>/`.
  - E5–E6: RMW массива имён `denylist` по `mod_revision`, `PortAlloc.ClearAsync` под глобальным клэймом, `NodeScalingFinalizer.FinalizeAsync`, journal `done`, явный отзыв клэйма; при появлении `config.state=TO_REMOVE` — `aborted-state-changed`.
- Все мутации (journal, portalloc, PKI, маркеры состояния, docker, бакеты, denylist, endpoints/config) — после живой сверки клэйма `<C>` (`ClusterClaims.VerifyAsync`); `last_error` проходит через `ClusterClaims.Redact` (без секретов/PEM).
- Статика без сборки: `/tmp/datacluster-stage11-checks/t5-static.log` — `DIFFCHECK_EXIT=0`, `ETCD_GREP_EXIT=1`, `PINVOKE_GREP_EXIT=1`, `12` тестовых методов.

### Шаг 3 (зелёная фаза)
- Лёгкая Debug-проверка перед Release-слотом: `t5-debug-build5.log` — `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`; `t5-debug-tests5.log` — `Passed! - Failed: 0, Passed: 172, Skipped: 0, Total: 172`, `EXIT=0`.
- Предыдущие прогоны Release-слотов (слот отпускался после каждого):
  - `t5-green-build.log` — `Build FAILED`, CS1503 (`EnsureOwnedAsync` vs `Func<CancellationToken, ValueTask<Result>>`), `EXIT=1`;
  - `t5-green2-build.log` — `Build FAILED`, CS8602 (`ContainerSpec.Env` nullable в `NodeScalingProcessTests.cs:204`), `EXIT=1`.
- Финальный зелёный прогон по выданному слоту (отдельные команды, `--no-build` для тестов, env-префикс обхода `/tmp` при каждой команде):
  - сборка `/tmp/datacluster-stage11-checks/t5-green3-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 12 юнитов `/tmp/datacluster-stage11-checks/t5-green3-tests.log`:
    `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`, `EXIT=0`;
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t5-green3-all-unit.log`:
    `Passed! - Failed: 0, Passed: 172, Skipped: 0, Total: 172`, `EXIT=0` (база 160 + 12 Task 5).
- Слот тяжёлого прогона отпущен сразу после прогона.

## Правки по ревью Task 5

1. `N1 [Критично]` `NodeScalingFinalizer.FinalizeAsync` больше не затирает `config.state`: условие RMW — только разность `config.nodes` с фактическим составом, а в запись переносится `currentConfig.State` (включая `TO_REMOVE` и незнакомые значения). Проверено в `D7_EndpointsAndConfigNodesRmw` и `E1_NoOtherRunningNodeGuardRejects` на `state="EVOLVING"`.
2. `N2 [Средняя]` D1/E1 используют `AddNodeProcess.IsActiveBranch` (`config.state` отсутствует либо не `TO_REMOVE`/`NOT_INITIALIZED`): незнакомое значение толерантно трактуется как Active-ветка; при появлении `config.state=TO_REMOVE` посреди D/E тик прерывается с `aborted-state-changed`.
3. `N3 [Средняя]` Живая сверка клэйма `<C>` (`EnsureOwnedAsync`) добавлена перед каждым вызовом `PortAlloc.EnsureAsync`/`ClearAsync`, `EnsureClusterPkiAsync`, `EnsureNodePkiAsync`, `WriteObjectsAsync`, `EnsureNodeAsync`, `RemoveNodeAsync`, `DeleteAsync`, `buckets.EnsureAsync` и финализатором; формулировка в «Результатах» исправлена.
4. `N4 [Средняя]` D1 проверяет `PlacementError`/`ResourcesError`/`StateError` и валидность `placement` (`DomainValidation.IsValidPlacement`) до всяких мутаций; добавлены сценарии `{}` и отсутствующего `placement` в `D3_PortAllocLockAndPkiIssuedBeforeDocker`.
5. `N5 [Средняя]` `HasSpecialPair()` требует полную пару env `S3W_ETCD_BACKUP_ACCESSKEY`/`SECRETKEY` для etcd-backup кластера; в `D6_BucketsEnsuredForNewInstance` проверены отсутствие пары, полупара и полная пара (с восстановлением env в `finally`).
6. `N6 [Средняя]` В `D_AbortedWhenStateChangedToToRemove` добавлен сценарий `TO_REMOVE` после docker-мутации (до D6/D7); в `E2_E6_DockerThenPrefixDeleteDenylistPortallocEndpoints` добавлен конфликт RMW `denylist` в E5 и ретрай с сохранением конкурентной записи `e3`. Для ретрая после E4 (когда ключи `nodes/<I>/` уже удалены) в `RemoveNodeProcess` добавлено возобновление по journal `op=remove-node, instance` по `e-remove-node.md:83`.
7. `N7 [Низкая]` Удалён дублирующий вызов `envComposer.ComposeAsync` в D4: composing выполняется один раз внутри `DockerNodeGateway.EnsureNodeAsync` через её `IInstanceEnvComposer`.

- Лёгкая Debug-проверка после правок: `t5-review-debug-build2.log` `Build succeeded, 0 Warning(s), 0 Error(s), EXIT=0`; `t5-review-debug-tests2.log` `Passed! - Failed: 0, Passed: 172, Skipped: 0, Total: 172, EXIT=0`; статика `t5-review-static.log` (`DIFFCHECK_EXIT=0`, `ETCD_GREP_EXIT=1`, `PINVOKE_GREP_EXIT=1`, 12 тестовых методов).
- Release-прогон после правок N1–N7 (отдельные команды, `--no-build` для тестов, env-префикс `/tmp` при каждой команде; слот отпущен сразу после прогона):
  - сборка `/tmp/datacluster-stage11-checks/t5-review-release-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 12 юнитов `/tmp/datacluster-stage11-checks/t5-review-release-tests.log`: `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`, `EXIT=0`;
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t5-review-release-all-unit.log`: `Passed! - Failed: 0, Passed: 172, Skipped: 0, Total: 172`, `EXIT=0`.

## Правки по повторному ревью Task 5

8. `N8 [Средняя]` В `AddNodeProcess.RunAsync` при пустых кандидатах D0 вызывается `ResumeFinalizerAsync`: читается journal `/s3worker/work/<C>` (`op=add-node`, `phase=started`, `instance`), при наличии инстанса в `state=RUNNING` и Active-ветке кластера выполняется только `NodeScalingFinalizer.FinalizeAsync` (RMW `endpoints` + `config.nodes`), journal `done` и явный отзыв клэйма — без docker-, health-, env- и bucket-мутаций. Сценарий добавлен в `D7_EndpointsAndConfigNodesRmw`.
- Лёгкая Debug-проверка после N8: `t5-n8-debug-build.log` `Build succeeded, 0 Warning(s), 0 Error(s), EXIT=0`; `t5-n8-debug-tests.log` `Passed! - Failed: 0, Passed: 172, Skipped: 0, Total: 172, EXIT=0`; статика `t5-n8-static.log` зелёная.
- Release-прогон после N8 (отдельные команды, `--no-build` для тестов, env-префикс `/tmp` при каждой команде; слот отпущен сразу после прогона):
  - сборка `/tmp/datacluster-stage11-checks/t5-n8-release-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 12 юнитов `/tmp/datacluster-stage11-checks/t5-n8-release-tests.log`: `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`, `EXIT=0`;
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t5-n8-release-all-unit.log`: `Passed! - Failed: 0, Passed: 172, Skipped: 0, Total: 172`, `EXIT=0`.

## Статус проверок
- Красная фаза: пройдена (`EXIT=1`, `CS0246` о `AddNodeProcess`/`RemoveNodeProcess`, `dotnet test --no-build` не запускался).
- Реализация: завершена; все 12 названных тестов подготовлены и сверены с каноном `arch/s3worker/03-node-scaling.md`, `processes/d-add-node.md`, `processes/e-remove-node.md` и контрактами Tasks 2–4.
- Статика без сборки: `/tmp/datacluster-stage11-checks/t5-static.log` — `DIFFCHECK_EXIT=0`; `grep -rn 'Shared.Etcd\|IEtcdGateway\|/v3/kv/'` → пусто (`ETCD_GREP_EXIT=1`); `grep -rn 'DllImport\|LibraryImport'` → пусто (`PINVOKE_GREP_EXIT=1`); `12` тестовых методов.
- Зелёная фаза: пройдена (Release-сборка `0 Warning(s), 0 Error(s)`; 12/12 юнитов; регрессия 172/172; Debug-проверка 172/172; после правок N1–N7 и N8 повторные Release-прогоны `0 Warning(s), 0 Error(s)`, 12/12 и 172/172).
- Все 12 названных тестов: `D1_OneInstancePerTick`, `D1_GuardMaxNineIncludingRequests`,
  `D2_InvalidSecretsKeepsRequestAlive`, `D3_PortAllocLockAndPkiIssuedBeforeDocker`,
  `D4_ContainerCreatedWithCurrentEnvAndVolume`, `D5_HealthProbeSetsRunning`,
  `D6_BucketsEnsuredForNewInstance`, `D7_EndpointsAndConfigNodesRmw`,
  `D_AbortedWhenStateChangedToToRemove`, `E1_LastNodeGuardRejects`,
  `E1_NoOtherRunningNodeGuardRejects`, `E2_E6_DockerThenPrefixDeleteDenylistPortallocEndpoints`.

## Не проверено
- Подключение `AddNodeProcess`/`RemoveNodeProcess` к Active-ветке `ReconcileLoop` и DI (Tasks 7–8).
- Живые docker-сценарии D/E с `owns3:dev` (Task 9).
- Release-сборка всей solution, 8 юнит-серий, `E2ePrepare`, интеграционные серии (Task 10).
