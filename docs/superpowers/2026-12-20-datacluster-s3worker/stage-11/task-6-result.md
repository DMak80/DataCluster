# Этап 11, Task 6: `ClusterSecretsStore.RotateAsync` и `CredentialsRotator` (H0–H5)

Ветка `feat-s3worker-stage-11`, worktree `.worktrees/feat-s3worker-stage-11`.

## План работы
- [x] Шаг 1 (красная фаза): 10 названных тестов (+2 в `ClusterSecretsStoreTests`, 8 в `CredentialsRotatorTests`), сборка FAIL (`CS0246` о `CredentialsRotator`), `dotnet test --no-build` не запускается
- [x] Шаг 2 (реализация): `ClusterSecretsStore.RotateAsync`, `src/DataCluster.S3Worker.Core/CredentialsRotator.cs`
- [x] Шаг 3 (зелёная фаза): отдельные Release-сборка и тесты `--no-build`, 20 юнитов, регрессия всей юнит-серии

## Результаты

### Шаг 1 (красная фаза)
- Добавлены +2 теста в `src/tests/DataCluster.S3Worker.UnitTests/ClusterSecretsStoreTests.cs`:
  `Rotate_ReissuesRootPasswordAndAccessKeysKeepingRootUser`, `Rotate_EtcdBackupReusesSpecialPairAndRejectsHalfPair`.
- Создан `src/tests/DataCluster.S3Worker.UnitTests/CredentialsRotatorTests.cs` — 8 названных тестов:
  `H0_NoRequestIsNoOp`, `H1_InvalidSecretsKeepsRequestAndNoRegeneration`, `H2_ReissuedMarkerPreventsSecondReissue`,
  `H3_AtomicReplaceWithModRevisionCheck`, `H4_OneNodePerTickInOrdinalOrder`, `H4_FullEnvComparisonDetectsNewValues`,
  `H4_RecreateKeepsVolumeAndPki`, `H5_RequestDeletedOnlyAfterAllNodes`.
- Лёгкая Debug-проверка перед запросом слота: `t6-debug-pre-red-build.log` (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`),
  `t6-debug-pre-red-tests.log` (`Passed! - Failed: 0, Passed: 172, Skipped: 0, Total: 172`, `EXIT=0`).
- Команда (фон, env-префикс обхода `/tmp`, отдельная сборка):
  `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11 -p:NuGetAudit=false`
  → `/tmp/datacluster-stage11-checks/t6-red-build2.log`: `Build FAILED`, `0 Warning(s), 1 Error(s)`,
  `CS0246` о `CredentialsRotator` (:453), `EXIT=1`; `dotnet test --no-build` не запускался.
  (Первая попытка `t6-red-build.log` выявила дефект тестового харнеса — `FakeDockerEngine` sealed; исправлено обёрткой `EnvRecordingEngine`, проверено `t6-debug-red-rebuild.log`.)
- Слот тяжёлого прогона отпущен сразу после команды.

### Шаг 2 (реализация)
- `src/DataCluster.S3Worker.Core/ClusterSecretsStore.cs`: добавлен `RotateAsync(string cluster, CancellationToken ct)` : `ValueTask<Result<ClusterSecrets?>>`.
  - Чтение `/s3/clusters/<C>/secrets` с `ModRevision`; отсутствие/битость/неканоничность → `Failed` без тихой перегенерации и без значений в ошибке.
  - Чтение `config`, для `etcd_backup=true` подстановка полной спец-пары `S3W_ETCD_BACKUP_*` (полупара → отказ с именами env).
  - Новые `root_password` и оба access key — 32 `[A-Za-z0-9]` CSPRNG; `root_user = $"s3w-{cluster}-root"`, имена/политики сохранены.
  - Сверка `mod_revision` перед заменой, одна батч-запись `WriteObjectsAsync`, послезаписная сверка; проигрыш RMW → `waiting-secrets`.
- Создан `src/DataCluster.S3Worker.Core/CredentialsRotator.cs`: `CredentialsRotator(SettingsRepository, ClusterClaims, DockerNodeGateway, PortAlloc, PkiStore, IClusterSecretsProvider, string workerInstance, TimeProvider? = null)` : `RunAsync(string cluster, CancellationToken ct)`.
  - H0: заявки `/s3worker/rotations/<C>` нет — no-op без записи журнала.
  - H1: `TryReadAsync`, отказ `invalid-secrets` с редактированной диагностикой без значений; заявка жива.
  - H2: маркер `reissued`/`rotated-*`/`done` в журнале `op=rotate-secrets` блокирует повторный перевыпуск; waiting-фазы не затирают маркер (диагностика в `last_error`).
  - H3: `RotateAsync` + journal `reissued`; RMW-отказ → `waiting-secrets`, ретрай тиком.
  - H4: обход `nodes/<I>/state` по `Ordinal`, один инстанс за тик; DNS из `PortAlloc.GetDnsAsync`; env-сверка по ПОЛНЫМ значениям (`OWNS3_ROOT_USER`, `OWNS3_ROOT_PASSWORD`, каждый `OWNS3_ACCESS_KEYS__<i>__{ACCESSKEY,SECRETKEY,POLICY}`, отсутствие лишних индексов) через `InspectContainerEnvAsync`; при расхождении — `EnsureClusterPkiAsync`/`EnsureNodePkiAsync`, `state=PROVISIONING` до docker-мутации, `RecreateNodeAsync(removeVolume=false)` с volume и PKI, journal `rotated-<node>` и выход; при совпадении и не-`RUNNING` — health-проба (`waiting-node` / `RUNNING`).
  - H5: удаление точного префикса `/s3worker/rotations/<C>` + journal `done`, явный `claims.ReleaseAsync`.
  - Живая сверка клэйма `<C>` перед каждой мутацией; `last_error` проходит через `ClusterClaims.Redact`.

### Шаг 3 (зелёная фаза)
- Лёгкая Debug-проверка перед запросом слота: `t6-debug-green-build6.log` (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`);
  `t6-debug-green-tests4.log` (`Passed! - Failed: 0, Passed: 182, Skipped: 0, Total: 182`, `EXIT=0`).
- Финальный зелёный прогон по выданному слоту (отдельные команды, `--no-build` для тестов, env-префикс обхода `/tmp` при каждой команде):
  - сборка `/tmp/datacluster-stage11-checks/t6-green-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 20 юнитов `/tmp/datacluster-stage11-checks/t6-green-tests.log`:
    `Passed! - Failed: 0, Passed: 20, Skipped: 0, Total: 20`, `EXIT=0` (10 базовых + 2 новых в `ClusterSecretsStoreTests` + 8 в `CredentialsRotatorTests`);
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t6-green-all-unit.log`:
    `Passed! - Failed: 0, Passed: 182, Skipped: 0, Total: 182`, `EXIT=0` (база 172 + 10 Task 6).
- Слот тяжёлого прогона отпущен сразу после прогона.

## Правки по ревью Task 6

1. `N1 [Критично]` В `CredentialsRotator.RunAsync` перед `ClusterSecretsStore.RotateAsync` (H3) добавлена живая сверка клэйма `<C>` (`EnsureOwnedAsync`), так как замена `secrets` — мутация под клэймом (`h-credentials-rotator.md:39-40`). Проверено в `H3_AtomicReplaceWithModRevisionCheck`: потеря клэйма не меняет `secrets` и не трогает docker.
2. `N2 [Средняя]` `ClusterSecretsStore.RotateAsync` требует Presence и валидность `/s3/clusters/<C>/config` до решения о спец-паре: отсутствие или битость config → отказ без генерации `backups`. Проверено в `Rotate_ReissuesRootPasswordAndAccessKeysKeepingRootUser`.
3. `N3 [Средняя]` `RejectAsync` и `WaitAsync` используют общий `MarkerSafePhaseAsync`: при живом маркере H2 (`reissued`/`rotated-*`/`done`) фазы `invalid-secrets`, `rejected`, `waiting-*` не затирают `phase`, а пишут диагностику в `last_error`. Проверено в `H1_InvalidSecretsKeepsRequestAndNoRegeneration` и `H2_ReissuedMarkerPreventsSecondReissue`.
4. `N4 [Средняя]` Послезаписная сверка `RotateAsync` сравнивает прочитанное значение с собственным каноническим JSON; при чужой записи/RMW-конфликте возвращается `waiting-secrets` без значений чужого секрета. Проверено в `Rotate_ReissuesRootPasswordAndAccessKeysKeepingRootUser` (инъекция чужого writer через `OverrideValue`).
5. `N5 [Низкая]` Описание `git status` в артефакте приведено к факту (временный `merge-check.md` удалён лидом, добавлен `review-task-6.md`).

- Лёгкая Debug-проверка после правок: `t6-review-debug-build.log` (`Build succeeded, 0 Warning(s), 0 Error(s), EXIT=0`); `t6-review-debug-tests.log` (`Passed! - Failed: 0, Passed: 182, Skipped: 0, Total: 182, EXIT=0`); статика `t6-review-static.log` зелёная.
- Release-прогон после правок N1–N5 (отдельные команды, `--no-build` для тестов, env-префикс `/tmp` при каждой команде; слот отпущен сразу после прогона):
  - сборка `/tmp/datacluster-stage11-checks/t6-review-release-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 20 юнитов `/tmp/datacluster-stage11-checks/t6-review-release-tests.log`: `Passed! - Failed: 0, Passed: 20, Skipped: 0, Total: 20`, `EXIT=0`;
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t6-review-release-all-unit.log`: `Passed! - Failed: 0, Passed: 182, Skipped: 0, Total: 182`, `EXIT=0`.

## Статус проверок
- Красная фаза: пройдена (`EXIT=1`, `CS0246` о `CredentialsRotator`, `dotnet test --no-build` не запускался).
- Реализация: завершена; все 10 названных тестов подготовлены и сверены с каноном `arch/s3worker/04-security.md` §4, `processes/h-credentials-rotator.md` H0–H5, `arch/s3-clusters/06-secrets.md` §1, `enums.md` §3.
- Статика без сборки: `/tmp/datacluster-stage11-checks/t6-review-static.log` — `DIFFCHECK_EXIT=0`; `grep -rn 'Shared.Etcd\|IEtcdGateway\|/v3/kv/'` → пусто (`ETCD_GREP_EXIT=1`); `grep -rn 'DllImport\|LibraryImport'` → пусто (`PINVOKE_GREP_EXIT=1`); `2 + 8` новых тестовых методов; `git status` — только файлы Task 6 и документы `stage-11/` (`task-6-result.md`, `review-task-6.md`).
- Зелёная фаза: пройдена (Release-сборка `0 Warning(s), 0 Error(s)`; 20/20 юнитов; регрессия 182/182; Debug-проверка 182/182; после правок N1–N5 повторный Release-прогон `0 Warning(s), 0 Error(s)`, 20/20 и 182/182).
- Все 10 названных тестов: `Rotate_ReissuesRootPasswordAndAccessKeysKeepingRootUser`,
  `Rotate_EtcdBackupReusesSpecialPairAndRejectsHalfPair`, `H0_NoRequestIsNoOp`,
  `H1_InvalidSecretsKeepsRequestAndNoRegeneration`, `H2_ReissuedMarkerPreventsSecondReissue`,
  `H3_AtomicReplaceWithModRevisionCheck`, `H4_OneNodePerTickInOrdinalOrder`,
  `H4_FullEnvComparisonDetectsNewValues`, `H4_RecreateKeepsVolumeAndPki`,
  `H5_RequestDeletedOnlyAfterAllNodes`.

## Не проверено
- Подключение `CredentialsRotator` к Active-ветке `ReconcileLoop` и DI (Tasks 7–8).
- Живые docker-сценарии ротации с `owns3:dev` (Task 9).
- Release-сборка всей solution, 8 юнит-серий, `E2ePrepare`, интеграционные серии (Task 10).
