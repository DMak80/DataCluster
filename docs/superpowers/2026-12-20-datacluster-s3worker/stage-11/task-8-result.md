# Этап 11, Task 8: Прикладные маршруты `/api/admin-panel/*` и DI-проводка

Ветка `feat-s3worker-stage-11`, worktree `.worktrees/feat-s3worker-stage-11`.

## План работы
- [x] Шаг 1 (красная фаза): 12 названных тестов `Stage11ApiRoutesTests`, Release-сборка FAIL, `dotnet test --no-build` не запускается
- [x] Шаг 2 (реализация): 8 маршрутов `ClusterApiRoutes`, полная DI-проводка в `Program.cs`, пульс живости `SyncProbeProcess`
- [x] Шаг 3 (зелёная фаза): отдельные Release-сборка и тесты `--no-build`, 19 юнитов, регрессия всей серии, статика

## Результаты

### Шаг 1 (красная фаза)
- Создан `src/tests/DataCluster.S3Worker.UnitTests/Stage11ApiRoutesTests.cs` — 12 названных тестов:
  `PostNode_201AndWritesNotInitialized`, `PostNode_400InvalidNameAnd409Collision`,
  `PostNode_404UnknownCluster`, `DeleteNode_202And409ForLastNode`,
  `DeleteNode_204AlreadyToRemove`, `PutResources_200ValidatesCpuMemDisk`,
  `PutLinks_202ValidatesExistingNodesAndUniquePairs`, `PutLinks_400BadPairsOrUnknownNames`,
  `DenyAllow_202And204And404UnknownNode`, `Rotations_201And200Idempotent`,
  `SyncProbe_202PutIfAbsentAnd409`, `UnauthorizedCn_401And403BeforeRoutes`.
- Лёгкая Debug-проверка перед запросом слота: `/tmp/datacluster-stage11-checks/t8-debug-pre-red-build.log`
  (`0 Warning(s), 47 Error(s)`, только `CS0117` об отсутствующих методах `ClusterApiRoutes`, `EXIT=1`).
- Release-сборка (фон, env-префикс `/tmp`, отдельная команда):
  `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11 -p:NuGetAudit=false`
  → `/tmp/datacluster-stage11-checks/t8-red-build.log`: `Build FAILED`,
  `0 Warning(s), 47 Error(s)`, `CS0117` о методах `ClusterApiRoutes`, `EXIT=1`;
  `dotnet test --no-build` не запускался.
- Слот тяжёлого прогона отпущен сразу после команды.

### Шаг 2 (реализация)
- `src/DataCluster.S3Worker.App/ClusterApiRoutes.cs`: добавлены 8 статических обработчиков
  по `arch/s3worker/07-api.md` §1/§3 — `AddNodeAsync`, `RemoveNodeAsync`,
  `UpdateResourcesAsync`, `PutLinksAsync`, `DenyAsync`, `AllowAsync`, `RotateAsync`, `ProbeAsync`.
  Все guard'ы читают актуальное состояние домена через `ReadDomainAsync`/`ReadModRevisionAsync`
  (канал 3), отказ канала 3 → 503; записи домена — одной батч-операцией
  `WriteObjectsAsync`; `links` — обёртка `LinksRequest` с валидацией `IsValidLinks`;
  `denylist` — массив имён; заявки `rotations`/`probes` — put-if-absent
  («чтение → проверка version==0 → запись → послезаписная сверка»).
  Унаследованные `CreateAsync`/`DeleteAsync`/`SeedDemoAsync` не изменены.
- `src/DataCluster.S3Worker.App/Program.cs`: `DeferredMeshGovernor` заменён на
  `MeshGovernor` (в т. ч. в `ProvisioningProcess`); зарегистрированы `OwnS3AdminClient`,
  `AddNodeProcess`, `RemoveNodeProcess`, `CredentialsRotator`, `SyncProbeProcess`,
  все переданы в `ReconcileLoop.Create`; замапированы 8 новых маршрутов
  `app.MapPost/MapDelete/MapPut` с `.ToResult()`; `AdminPanelCnMiddleware` и
  `ClientCertAuthMiddleware` не менялись; `GET /api/config` не менялся.
- Пульс живости `SyncProbeProcess` (правка ревью Task 7 N5): в `Program.cs` переданы
  `pulse: SyncProbePulse.Create(health)` и `pulsePeriod: WorkerLoopsHostedService.TickInterval` (5 с).
  `SyncProbePulse` (в `ClusterApiRoutes.cs`) через `health.Snapshot()` восстанавливает
  фактические `LeaderDecision` и `heartbeatOk`, записанные `WorkerLoopsHostedService`,
  и вызывает `health.MarkTick(...)` с теми же фактами — продлевается только давность
  `loops-alive`; при детали `MarkFailure` (отличной от `"heartbeat failed"`) пульс — no-op,
  чтобы не подменить состояние здоровья. Запрещённые `WorkerLoopsHostedService.cs` и
  `HealthState.cs` не менялись. Инвариантность всех остальных фактов `HealthState`
  (`api-s3worker`, `mtls`, `leader`, `detail`, `docker-hosts`, `claims`) проверена
  внутри теста `SyncProbe_202PutIfAbsentAnd409` (счётчик юнитов сохранён: 19).
- Лёгкая Debug-проверка после реализации: `t8-debug-green-build4.log`
  (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`);
  `t8-debug-green-tests3.log` (`Passed: 19, Failed: 0, Skipped: 0`, `EXIT=0`);
  `t8-debug-green-all-unit.log` (`Passed: 210, Failed: 0, Skipped: 0`, `EXIT=0`).
- Статика `/tmp/datacluster-stage11-checks/t8-static.log`: `DeferredMeshGovernor=0`,
  `new MeshGovernor(=1`, `SyncProbePulse.Create=1`, `WorkerLoopsHostedService.TickInterval=1`,
  `ETCD_GREP_EXIT=1`, `PINVOKE_GREP_EXIT=1`, `DIFFCHECK_EXIT=0`.

### Шаг 3 (зелёная фаза)
- Лёгкая Debug-проверка перед запросом слота: `t8-debug-green-build4.log`
  (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`),
  `t8-debug-green-tests3.log` (`Passed: 19, Failed: 0, Skipped: 0`, `EXIT=0`),
  `t8-debug-green-all-unit.log` (`Passed: 210, Failed: 0, Skipped: 0`, `EXIT=0`).
- Финальный зелёный прогон по выданному слоту (отдельные команды, `--no-build` для тестов,
  env-префикс `/tmp` при каждой команде):
  - сборка `/tmp/datacluster-stage11-checks/t8-green-build.log`: `Build succeeded`,
    `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 19 юнитов `/tmp/datacluster-stage11-checks/t8-green-tests.log`:
    `Passed! - Failed: 0, Passed: 19, Skipped: 0, Total: 19`, `EXIT=0`
    (7 базовых `ClusterApiRoutesTests` + 12 новых `Stage11ApiRoutesTests`);
  - регрессия всей серии `/tmp/datacluster-stage11-checks/t8-green-all-unit.log`:
    `Passed! - Failed: 0, Passed: 210, Skipped: 0, Total: 210`, `EXIT=0` (198 + 12 Task 8).
- Слот тяжёлого прогона отпущен сразу после команд.
- Статика `/tmp/datacluster-stage11-checks/t8-static.log`: `DeferredMeshGovernor=0`,
  `new MeshGovernor(=1`, `SyncProbePulse.Create=1`, `WorkerLoopsHostedService.TickInterval=1`,
  `grep -rn 'Shared.Etcd\|IEtcdGateway\|/v3/kv/'` → пусто (`ETCD_GREP_EXIT=1`),
  `grep -rn 'DllImport\|LibraryImport'` → пусто (`PINVOKE_GREP_EXIT=1`),
  `git diff --check` → `DIFFCHECK_EXIT=0`; `git status --porcelain` — только файлы
  из §3.1–§3.2, Tasks 6–7 и документы `stage-11/`.

## Статус проверок
- Красная фаза: пройдена (`EXIT=1`, `CS0117` о методах `ClusterApiRoutes`, `dotnet test --no-build` не запускался).
- Реализация: завершена; все 12 названных тестов и DI-проводка сверены с каноном `arch/s3worker/07-api.md` §1/§3 и контрактами Tasks 2–7; `AdminPanelCnMiddleware` и `ClientCertAuthMiddleware` не менялись.
- Зелёная фаза: пройдена (Release-сборка `0 Warning(s), 0 Error(s)`; 19/19 юнитов; регрессия 210/210; Debug 19/19 и 210/210; статика зелёная).
- Все 12 названных тестов: `PostNode_201AndWritesNotInitialized`,
  `PostNode_400InvalidNameAnd409Collision`, `PostNode_404UnknownCluster`,
  `DeleteNode_202And409ForLastNode`, `DeleteNode_204AlreadyToRemove`,
  `PutResources_200ValidatesCpuMemDisk`, `PutLinks_202ValidatesExistingNodesAndUniquePairs`,
  `PutLinks_400BadPairsOrUnknownNames`, `DenyAllow_202And204And404UnknownNode`,
  `Rotations_201And200Idempotent`, `SyncProbe_202PutIfAbsentAnd409`,
  `UnauthorizedCn_401And403BeforeRoutes`.

## Правки по ревью Task 8
- `N3 [Средняя]` Исправлен порядок проверок в `ReadActiveAsync`: сначала отсутствие ключа
  `config` (`Version==0` → 404), затем `ConfigError`/`Config is null` → 503. Проверено
  в `PostNode_404UnknownCluster` (`broken.Put(..., "{not-json")` → 503).
- `N4 [Средняя]` `UpdateDenylistAsync` переведён на RMW по `mod_revision` с ретраем
  (до 3 попыток): чтение → разбор → сверка свежего `mod_revision` перед записью →
  повтор при изменившемся ключе → 503 при исчерпании попыток/отказе канала 3.
  Проверено в `DenyAllow_202And204And404UnknownNode` инъекцией конкурентного
  `["e3"]` между чтением и сверкой (результат `["e3","e2"]`, затем allow → `["e2"]`).
- `N1/N2 [Высокая]` **Исправлено по варианту 1 (решение пользователя, arch-first).**
  - Канон `arch/s3worker/07-api.md` §1/§3 (единственный файл `arch/` в правке):
    зафиксированы опциональность `resources` и его полей на `POST .../nodes`,
    источник дефолтов — настройки приложения S3Worker (`S3Worker:DefaultResources`
    в `appsettings.json`: `cpu="2"`, `mem="2Gi"`, `disk="20Gi"`, не константы кода
    и не отдельная запись в etcd), материализация полного набора в
    `/s3/clusters/<C>/nodes/<I>/resources` через канал 3, а для `PUT .../resources` —
    RMW-дополнение отсутствующих полей из текущего значения узла в etcd
    (при отсутствии сохранённого значения — из той же настройки) с записью полного
    результата в тот же ключ.
  - `src/DataCluster.S3Worker.App/appsettings.json`: добавлена секция
    `"DefaultResources": { "Cpu": "2", "Mem": "2Gi", "Disk": "20Gi" }`;
    `Program.cs` читает её в `NodeResources` с fail-fast валидацией и передаёт
    в `ClusterApiRoutes.AddNodeAsync`/`UpdateResourcesAsync`; в коде констант дефолтов нет.
  - `ClusterApiRoutes.cs`: `MaterializeResources` берёт недостающие значения из
    переданной конфигурации (или из текущего значения узла при RMW); `UpdateResourcesAsync`
    переведён на RMW по `mod_revision` с ретраем до 3 попыток; указанные поля
    валидируются по диапазонам (400).
  - TDD-тесты в `Stage11ApiRoutesTests` (12 тестов, 19 в фильтре сохранены):
    `Defaults` загружается из `appsettings.json` через `ConfigurationBuilder`
    (проверка значений 2 / 2Gi / 20Gi); покрыты отсутствие `resources`, частичный
    набор, пустое `{}`, полный набор, невалидные поля и отсутствие сохранённых
    ресурсов. Красная Debug-проверка до реализации: `t8-defaults-debug-red-tests.log`
    (`Failed: 2, Passed: 17`, `EXIT=1`).
  - Панель этапа 13 и прочие файлы §3.3 (кроме `appsettings.json`) не менялись.
- Лёгкая Debug-проверка после всех правок:
  `t8-config-debug-build2.log` (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`),
  `t8-config-debug-tests19.log` (`Passed: 19, Failed: 0, Skipped: 0`, `EXIT=0`),
  `t8-config-debug-tests2.log` (`Passed: 210, Failed: 0, Skipped: 0`, `EXIT=0`).
  Статика `t8-config-static.log`: `DIFFCHECK_EXIT=0`, 1 файл `arch/`,
  `DeferredMeshGovernor=0`, `new MeshGovernor(=1`, `Shared.Etcd/IEtcdGateway`,
  `DllImport/LibraryImport` и запрещённые ссылки `arch/` — пусто.

## Не проверено
- Повторный Release-прогон после правок N1–N4: пройден (см. ниже).
- Живые docker-сценарии прикладных маршрутов, DI-проводки и пульса зонда (Task 9).
- Release-сборка всей solution, 8 юнит-серий, `E2ePrepare`, интеграционные серии (Task 10).

## Повторный Release-прогон после правок N1–N4
- По подтверждённому слоту (отдельные команды, `--no-build` для тестов, env-префикс `/tmp`):
  - сборка `/tmp/datacluster-stage11-checks/t8-review-release-build.log`: `Build succeeded`,
    `0 Warning(s), 0 Error(s)`, `EXIT=0`;
  - 19 юнитов `/tmp/datacluster-stage11-checks/t8-review-release-tests.log`:
    `Passed! - Failed: 0, Passed: 19, Skipped: 0, Total: 19`, `EXIT=0`;
  - регрессия `/tmp/datacluster-stage11-checks/t8-review-release-all-unit.log`:
    `Passed! - Failed: 0, Passed: 210, Skipped: 0, Total: 210`, `EXIT=0`.
- Слот тяжёлого прогона отпущен сразу после команд.
