# Журнал Task 2 этапа 2: Пороги живости `activeSec` / `unreachableSec`

- Worktree: `.worktrees/feat-s3worker-stage-2`, ветка `feat-s3worker-stage-2`, база `643d388`
- Цель: чтение, env-фоллбек, bootstrap-запись, fail-fast и live-обновление порогов из `00-etcd-contract.md` §5 и `08-operability.md` §5
- Файлы (ровно 5):
  - Modify: `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs`
  - Modify: `src/DataCluster.EtcdNode.Core/Etcd/SettingsValidation.cs`
  - Modify: `src/DataCluster.EtcdNode.App/Options.cs`
  - Modify: `src/DataCluster.EtcdNode.App/EtcdStartupChecks.cs`
  - Create: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerLivenessSettingsTests.cs`

## Чек-лист

- [ ] Прочитать обязательные документы, канон и фактический код
- [x] Шаг 1 (RED): написать 4 теста, зафиксировать причину падения
- [x] Шаг 2 (GREEN): точечные правки четырёх файлов
- [x] Шаг 3 (GREEN): сборка, целевые тесты, регрессия юнитов EtcdNode

## Шаг 0: чтение документов и кода

Прочитаны: `AGENTS.base.md`, `TASKS.md`, `TESTS.md`, `REVIEW.md`, `AGENTS.md` worktree, `spec.md` §4.4/§8 п. 2, `draft.md`, `stage-2/plan.md` (Task 2, Global Constraints), `arch/etcdnode/00-etcd-contract.md` §5, `08-operability.md` §5, `processes/enums.md` §10, фактический код (`SettingsKeys.cs`, `SettingsValidation.cs`, `SettingsDocument.cs`, `Options.cs`, `EtcdStartupChecks.cs`, `EtcdNodeSettingsApplier.cs`, `EtcdNodeOptionsProvider.cs`), тесты (`EtcdNodeEnvTests.cs:205-294`, `SeedBootstrapProcessTests.cs`, стиль `App/*.cs`, `SettingsFromEtcdTests.cs:533-589`).

Контракт: ключи `/settings/etcdnode/workers/activeSec` (30) и `/settings/etcdnode/workers/unreachableSec` (90), env `ETCDNODE_WORKERS__ACTIVE_SEC` / `ETCDNODE_WORKERS__UNREACHABLE_SEC`, инвариант `0 < activeSec < unreachableSec`, fail-fast старта и live-обновлений, bootstrap-запись seed. Канон и чужие файлы не трогаем.

## Шаг 1 (RED)

Создан `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerLivenessSettingsTests.cs` (4 теста: дефолты/env, merge/фоллбек, fail-fast + live-отказ, bootstrap seed).

Обход NuGet: `NUGET_HTTP_CACHE_PATH=/tmp/stage2-t2-nuget-http`, `NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t2-nuget-plugins`, `NUGET_SCRATCH=/tmp/stage2-t2-nuget-scratch` (env-префикс при команде); лок `/tmp/stage2-build.lock`, `rmdir` после команды.

Команда: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t2-red.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-red.log` → `EXIT=1`, `0 Warning(s)`, `24 Error(s)`.
Причина падения (ожидаемая): `error CS0117: 'SettingsKeys' does not contain a definition for 'WorkersActiveSec'` / `'WorkersUnreachableSec'` и `error CS1061: 'EtcdNodeOptions' does not contain a definition for 'Workers'` — поля порогов ещё не добавлены. Посторонних ошибок сборки нет.

## Шаг 2 (GREEN)

Точечные правки ровно четырёх файлов:
- `SettingsKeys.cs`: `WorkersActiveSec`, `WorkersUnreachableSec`.
- `SettingsValidation.cs`: `WorkerLiveness(int,int)` — `activeSec > 0 && activeSec < unreachableSec`.
- `Options.cs`: `WorkerLivenessOptions` (30/90), свойство `EtcdNodeOptions.Workers`, чтение env в `LoadRaw`, `RenderFullEnv`, `Merge`, `Clone`, `BuildSeedSettings`.
- `EtcdStartupChecks.cs`: `WorkerLiveness(EtcdNodeOptions)` и проверка в `EnsureCommon` с сообщением `ETCDNODE_WORKERS__*: invalid worker liveness thresholds (0 < activeSec < unreachableSec)`.

Live-применение и fail-fast работают через существующий `EtcdNodeSettingsApplier.Apply` → `EtcdNodeStartupChecks.EnsureValid`.

## Шаг 3 (GREEN): проверка

Все команды — в фоне, вывод полностью в файлы, сборка и тесты раздельными командами, env-префикс при команде (`NUGET_HTTP_CACHE_PATH=/tmp/stage2-t2-nuget-http`, `NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t2-nuget-plugins`, `NUGET_SCRATCH=/tmp/stage2-t2-nuget-scratch`); перед сборкой лок `/tmp/stage2-build.lock` (20×1 с), `rmdir` после команды.

1. Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t2-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
2. Целевые тесты: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerLivenessSettingsTests" > /tmp/stage2-t2-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-green-test.log` → `EXIT=0`, `Failed:     0, Passed:     4, Skipped:     0, Total:     4`.
3. Регрессия юнитов EtcdNode: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/stage2-t2-regression.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-regression.log` → `EXIT=0`, `Failed:     0, Passed:   564, Skipped:     0, Total:   564` (включая 4 новых теста и 8 тестов Task 1, присутствующих в worktree).
4. Проверка сводки: `grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' /tmp/stage2-t2-regression.log > /tmp/stage2-t2-regression-check.log 2>&1; echo EXIT=$? >> /tmp/stage2-t2-regression-check.log` → `EXIT=0`.

Контроль объёма (`/tmp/stage2-t2-final-status.log`): 4 изменённых файла (+42 строки), 1 новый тест-файл; `arch/**`, общие файлы правил и файлы других задач не тронуты.

## Итог и непроверенное

Task 2 выполнена буквально по плану (RED → GREEN → проверка + регрессия), все гейты задачи `EXIT=0`.

Не проверено (за пределами задачи, гейты лида): `DataCluster.E2ePrepare`, интеграционные серии и живой контур с реальным etcd/bootstrap; ревью кода задачи.
