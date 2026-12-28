# Этап 11, Task 4: MeshGovernor — deny-доведение и сверка target-записей (G1–G3)

Ветка `feat-s3worker-stage-11`, worktree `.worktrees/feat-s3worker-stage-11`.

## План работы
- [x] Шаг 1 (красная фаза): 10 названных тестов `MeshGovernorTests`, Release-сборка FAIL (`CS0246` о `MeshGovernor`), `--no-build` не запускается
- [x] Шаг 2 (реализация): `src/DataCluster.S3Worker.Core/MeshGovernor.cs` (`ConvergeAsync`, `ConvergeActiveAsync`, `DrainCounts`)
- [x] Шаг 3 (зелёная фаза): отдельные Release-сборка и тесты `--no-build`, регрессия всей юнит-серии

## Результаты

### Шаг 1 (красная фаза)
- Создан `src/tests/DataCluster.S3Worker.UnitTests/MeshGovernorTests.cs` — 10 названных тестов:
  `G1_DenyReplacedOnAllRunningExceptDenied`, `G1_UsesOrchestratorCertificateAndPkiPublicKeys`,
  `G1_TransientErrorDoesNotPartialWrite`, `G2_MissingLinkTriggersJoinWithDnsEndpoint`,
  `G2_JoinConflictDeletesConflictingTarget`, `G2_ExcessTargetDeletedOnBothSides`,
  `G2_DenyNodeIsIsolated`, `G2_OnePairPerTick`, `G2_WaitingJoinWhenPeerNotRunning`,
  `G3_JournalOpAndDrainCounts`.
- Команда (фон, env-префикс обхода `/tmp`, отдельная сборка):
  `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11`
  → `/tmp/datacluster-stage11-checks/t4-red-build.log`: `Build FAILED`, `0 Warning(s), 1 Error(s)`,
  `CS0246` о `MeshGovernor` (:160), `EXIT=1`; `dotnet test --no-build` не запускался.

### Шаг 2 (реализация)
- Создан `src/DataCluster.S3Worker.Core/MeshGovernor.cs`: `MeshGovernor(SettingsRepository, ClusterClaims, PkiStore, IOwnS3AdminClient, string workerInstance, TimeProvider? = null) : IMeshGovernor`,
  `ConvergeAsync` (P4), `ConvergeActiveAsync` (Active-G), `DrainCounts()` (`accepted`, `conflict`, `cleaned`).
- Источник истины — `SettingsRepository.ReadDomainAsync` (опросный кэш канала 3):
  `links`, `denylist`, `nodes/<I>/state`, `secrets`, `/s3worker/portalloc/<C>`; факт — `StatusAsync`.
- G1: для каждого `RUNNING` инстанса, кроме имён `denylist`, полная перезапись
  `ReplaceDenylistAsync` телом из `DenyReplaceEntry`; `publicKeyPem` из `nodes/<I>/pki`
  через `PkiStore.TryReadNodePkiAsync`, подпись оркестратором (`pki/orchestrator` + `pki/ca`),
  один инстанс за тик, отказ без перевыпуска при отсутствии `pki/ca`.
- G2: желаемые target-записи = соседи по `links` минус `denylist` минус не-`RUNNING`/
  незакреплённые; одна пара за тик; 409 → delete конфликтующей записи + ретрай тиком,
  403/502 → transient-отказ без частичной записи; `waiting-join` при неготовности сторон.
- G3: связи с deny-инстансом не джойнятся, лишние записи сносятся на каждой стороне пары.
- Все мутации под живым клэймом `<C>` (`ClusterClaims.VerifyAsync` перед каждой);
  journal `op=mesh-governance` (`started`, `deny-replaced`, `joined`, `cleaned`, `conflict`,
  `waiting-join`, `idle`, `failed` с `last_error` без PEM/секретов).

### Шаг 3 (зелёная фаза)
- Первый прогон по выданному слоту:
  - сборка `/tmp/datacluster-stage11-checks/t4-green-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - тесты `/tmp/datacluster-stage11-checks/t4-green-tests.log`: `Failed: 4, Passed: 6, Skipped: 0, Total: 10`, `EXIT=1`.
  - Причины — только дефекты утверждений в тестах (не реализации): в трёх тестах строка «потому что» передана третьим аргументом `Equal(...)` и принята за ожидаемый элемент; в `G3_JournalOpAndDrainCounts` не был выполнен завершающий тик `idle` после успешного join. Утверждения исправлены, реализация `MeshGovernor.cs` не менялась.
- Повторный прогон по выданному слоту (отдельные команды, `--no-build` для тестов):
  - сборка `/tmp/datacluster-stage11-checks/t4-green2-build.log`: `Build succeeded`,
    `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 10 юнитов `/tmp/datacluster-stage11-checks/t4-green2-tests.log`:
    `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`, `EXIT=0`;
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t4-green2-all-unit.log`:
    `Passed! - Failed: 0, Passed: 160, Skipped: 0, Total: 160`, `EXIT=0`
    (база 128 + 12 Task 2 + 10 Task 3 + 10 Task 4).
- env-префикс обхода `/tmp` (`NUGET_*`, `DOCKER_CONFIG`, `DOCKER_HOST`, `DOTNET_CLI_UI_LANGUAGE=en`);
  файлы репозитория, версии пакетов и таймауты не менялись.

## Правки по ревью

1. `[Критично]` G1 теперь выполняется и при пустом `denylist`: `{entries:[]}` рассылается всем
   `RUNNING`-инстансам по одному за тик, поэтому `allow` снимает отзыв (`05-mesh-governance.md` §2).
2. `[Критично]` При 409 join конфликтная запись удаляется на той стороне, где она реально есть
   по факту `StatusAsync` (по `JoinPeerService.HandleIncoming` — запись имени `a` на `b`),
   404 при удалении не считается фатальным; ретрай тиком.
3. `[Высокая]` `LinksError`/`DenylistError` до мутаций прерывают тик с записью диагностики в journal.
4. `[Средняя]` Второй delete на паре выполняется только при наличии записи в факте второй стороны.
5. `[Средняя]` Добавлены сценарии в существующие 10 тестов: `denylist` с несуществующим именем,
   потеря клэйма посреди сверки, join 403/502, пустой `denylist` (allow), 409 на нужной стороне,
   односторонняя лишняя запись.
6. `[Низкая]` Отмечен чекбокс Шага 2.

- Первый прогон после правок ревью: `t4-review-build.log` `Build succeeded, 0 Warning(s), 0 Error(s)`, `EXIT=0`;
  `t4-review-tests.log` `Failed: 4, Passed: 6, Total: 10`, `EXIT=1` — все 4 падения в тестовых
  ожиданиях после включения G1 при пустом denylist (недостаточно тиков G1: 2 инстанса → 2 тика;
  асимметричный факт у e3 в `G2_DenyNodeIsIsolated`). Реализация не менялась, тесты скорректированы.
- Второй прогон после уточнения тиков: `t4-review2-build.log` `Build succeeded, 0 Warning(s), 0 Error(s)`, `EXIT=0`;
  `t4-review2-tests.log` `Failed: 1, Passed: 9, Total: 10`, `EXIT=1` — единственная ошибка:
  в `G2_JoinConflictDeletesConflictingTarget` после успешного ретрая ожидался 1 join вместо 2
  (409-join + ретрай). Утверждение исправлено, реализация не менялась.
- Финальная проверка после правок ревью (отдельные команды, `--no-build` для тестов):
  - сборка `/tmp/datacluster-stage11-checks/t4-final-build.log`: `Build succeeded`,
    `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 10 юнитов `/tmp/datacluster-stage11-checks/t4-final-tests.log`:
    `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`, `EXIT=0`;
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t4-final-all-unit.log`:
    `Passed! - Failed: 0, Passed: 160, Skipped: 0, Total: 160`, `EXIT=0`.
- Статика после правок: `git diff --check` → `EXIT=0`, запреты (`Shared.Etcd`, `IEtcdGateway`,
  `DllImport`, `LibraryImport`) пусто (`EXIT=1`), 10 тестовых методов.

## Правки по повторному ревью (N7)

- `FakeAdmin.DeleteTargetAsync` теперь возвращает 404 для отсутствующей target-записи, как
  `OwnS3 ReplicationAdminHandlers.HandleDeleteTargetAsync`; все существующие сценарии сверены с фактом.
- В рамках 10 названных тестов добавлены сценарии: битые `links` и `denylist` (отказ до мутаций,
  journal `failed` с диагностикой без тела значения), 404 при удалении первого/второго delete
  на паре и 404 при удалении конфликтной записи после 409 — все ветки `LinksError`/`DenylistError`
  и `IsNotFound` исполняются. Проверка после правок (отдельные команды, `--no-build` для тестов):
  `t4-n7-build.log` `Build succeeded, 0 Warning(s), 0 Error(s)`, `EXIT=0`;
  `t4-n7-tests.log` `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`, `EXIT=0`;
  `t4-n7-all-unit.log` `Passed! - Failed: 0, Passed: 160, Skipped: 0, Total: 160`, `EXIT=0`.

## Статус проверок

- Красная фаза: пройдена (`EXIT=1`, `CS0246` о `MeshGovernor`, `dotnet test --no-build` не запускался).
- Реализация: завершена; все 10 названных тестов подготовлены и сверены с каноном и контрактом
  `IOwnS3AdminClient` (Task 3) / моделями `LinkModels.cs` (Task 2).
- Статика без сборки: `/tmp/datacluster-stage11-checks/t4-static.log` —
  `git diff --check` → `DIFFCHECK_EXIT=0`; `grep -rn 'Shared.Etcd\|IEtcdGateway\|/v3/kv/'`
  → пусто (`ETCD_GREP_EXIT=1`); `grep -rn 'DllImport\|LibraryImport'`
  → пусто (`PINVOKE_GREP_EXIT=1`); 10 тестовых методов в `MeshGovernorTests.cs`.
- Зелёная фаза (включая все правки по ревью и повторному ревью N7): пройдена
  (сборка `0 Warning(s), 0 Error(s)`; 10/10 юнитов; регрессия 160/160; статика зелёная).
- Все 10 названных тестов: `G1_DenyReplacedOnAllRunningExceptDenied`,
  `G1_UsesOrchestratorCertificateAndPkiPublicKeys`, `G1_TransientErrorDoesNotPartialWrite`,
  `G2_MissingLinkTriggersJoinWithDnsEndpoint`, `G2_JoinConflictDeletesConflictingTarget`,
  `G2_ExcessTargetDeletedOnBothSides`, `G2_DenyNodeIsIsolated`, `G2_OnePairPerTick`,
  `G2_WaitingJoinWhenPeerNotRunning`, `G3_JournalOpAndDrainCounts`.

## Не проверено

- Живая совместимость deny-replace / join / delete с `owns3:dev` (Task 9).
- Подключение `MeshGovernor` к `ReconcileLoop` и DI, метрики `mesh_*` (Tasks 7–8).
- Release-сборка всей solution, 8 юнит-серий, `E2ePrepare`, интеграционные серии (Task 10).
