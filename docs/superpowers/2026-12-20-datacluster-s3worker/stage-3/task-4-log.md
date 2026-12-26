# Task 4 log — stage 3 (s3worker)

Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-3` (branch `feat-s3worker-stage-3`)

## Чек-лист шагов

- [x] Чтение обязательных документов и кода
- [x] Каркас артефакта создан
- [x] Шаг 1: RED-сборка (ожидаемая CS0246)
- [x] Шаг 2: Реализация WorkerCountHandler + аддитивные правки ApiModule.cs / EtcdApiMetrics.cs
- [x] Шаг 3: GREEN-сборка
- [x] Шаг 4: Целевые тесты (9)
- [x] Шаг 5: Регрессия DataCluster.EtcdNode.UnitTests

## Результаты по шагам

### Чтение документов и кода

Прочитано: `AGENTS.base.md`, `TASKS.md` (§5–§7), `REVIEW.md`, `TESTS.md`, `AGENTS.md` worktree; `spec.md` (§1–§5, §7, §8), `draft.md`; канон `arch/etcdnode/07-api.md` §2, `00-etcd-contract.md` §1/§2/§6.2, `08-operability.md` §4, `09-api-sections.md` §2, `processes/enums.md` §9; `stage-3/plan.md` (Task 4 целиком, строки 366–429); код `ApiModule.cs`, `EtcdApiMetrics.cs`, `PutEtcdConfigHandler.cs`, `EtcdDomainKeys.cs`, `EtcdLeaderEndpoint.cs`, `AdminPanelWorkersRouteTests.cs`, `Fakes/FakeEtcdGateway.cs`, `PutEtcdConfigHandlerTests.cs`, `Workers/WorkerCountKeys.cs`, `Workers/WorkerCoordinationKeys.cs`, `Shared.Etcd/Client/IEtcdGateway.cs`, `Shared.Core/Result.cs`.

Состояние worktree перед стартом (`/tmp/stage3-t4-precheck.log`, EXIT=0): HEAD `f02fe2d`, файлы Tasks 2 и 3 уже созданы/изменены, `ApiModule.cs` и `EtcdApiMetrics.cs` не тронуты этапом 4, расхождений с планом Task 4 нет.
Статус: выполнено.

### Шаг 1: RED-сборка

Написаны 9 тестов:
- `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerCountHandlerTests.cs` (6 тестов, локальный `CountGateway` по образцу `PutEtcdConfigHandlerTests.ConfigGateway` с управляемыми `ModRevision` и `TxnOverride`);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerCountRouteTests.cs` (3 теста на Kestrel-хосте, полный DI из `AdminPanelWorkersRouteTests.cs:64-83` + `WorkerCountHandler`, `Meter`/`MeterListener` до `EtcdApiMetrics`).

Команда (обход NuGet через `/tmp`, зафиксированный в Tasks 2/3):
`mkdir -p /tmp/stage3-t4-nuget/http /tmp/stage3-t4-nuget/plugins /tmp/stage3-t4-nuget/scratch; DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t4-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t4-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t4-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t4-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t4-red-build.log`

Полный лог: `/tmp/stage3-t4-red-build.log`; `EXIT=1`, `0 Warning(s)`, `1 Error(s)`:
`src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerCountHandlerTests.cs(123,20): error CS0246: The type or namespace name 'WorkerCountHandler' could not be found` — ожидаемая причина: обработчик ещё не создан.
Статус: RED подтверждён.

### Шаг 2: Реализация

- Создан `src/DataCluster.EtcdNode.App/Api/Operations/WorkerCountHandler.cs` с точными сигнатурами плана: `WorkerCountResponse`, `WorkerCountValidationException`, `WorkerCountHandler.HandleAsync(string type, Stream body, CancellationToken ct)`. Валидация через `JsonDocument.ParseAsync` (`JsonException` → 400), `WorkerTypes.IsKnown` → `UnknownWorkerTypeException` (404), `etcdnode` → `PutEtcdConfigHandler` с пробросом `EtcdQuorumGuardException` (409) и маппингом `EtcdConfigValidationException` → `WorkerCountValidationException` (400), `s3worker` → RMW по `mod_revision` (`NotExists` при отсутствии ключа) с `EtcdLeaderEndpoint.ResolveAsync` и `TxnAsync` только на URL лидера, проигранная гонка → `Failed` (503).
- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`: АДДИТИВНАЯ вставка нового блока `endpoints.MapPut("/api/admin-panel/workers/{type}/count", ...)` перед комментарием к `MapGet("/api/admin-panel/workers/{type}"` (размен 400/404/409/503, метрика `admin-put-worker-count`). Существующие строки не переставлены и не переписаны.
- `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`: АДДИТИВНАЯ вставка одной строки комментария с `admin-put-worker-count` после строки 12; код счётчика не менялся.
- Расхождения с планом, требующие неаддитивной правки общих файлов или выхода за скоуп: нет.
Статус: выполнено.

### Шаг 3: GREEN-сборка

Команда: `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t4-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t4-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t4-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t4-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t4-green-build.log`
Полный лог: `/tmp/stage3-t4-green-build.log`; `EXIT=0`, `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`.
Статус: GREEN подтверждён.


### Шаг 4: Целевые тесты (9)

Расхождение с планом (обоснование): буквальный фильтр плана `FullyQualifiedName~WorkerCount` теперь задевает и 3 тестовых случая `WorkerCountKeysTests` из Task 2 (в первый прогон `/tmp/stage3-t4-green-test.log` дал `Passed: 18`, `EXIT=0`; плюс 7 вариантов невалидного тела в `[Theory]` дали 15 кейсов вместо 9). Тест 5 приведён к одному `[Fact]` с перебором всех 7 невалидных тел (покрытие сохранено), а фильтр сужен до `FullyQualifiedName~WorkerCountHandlerTests|FullyQualifiedName~WorkerCountRouteTests`, чтобы измерить ровно 9 тестов Task 4 без правки файлов Task 2.

Команда: `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t4-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t4-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t4-nuget/scratch dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerCountHandlerTests|FullyQualifiedName~WorkerCountRouteTests" > /tmp/stage3-t4-green-test2.log 2>&1; echo EXIT=$? >> /tmp/stage3-t4-green-test2.log`
Полный лог: `/tmp/stage3-t4-green-test2.log`; `EXIT=0`, `Failed: 0, Passed: 9, Skipped: 0, Total: 9`.
Пересборка после правки теста: `/tmp/stage3-t4-green-build2.log`, `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
Статус: выполнено.

### Шаг 5: Регрессия

Команда: `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t4-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t4-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t4-nuget/scratch dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/stage3-t4-reg-etcd.log 2>&1; echo EXIT=$? >> /tmp/stage3-t4-reg-etcd.log`
Полный лог: `/tmp/stage3-t4-reg-etcd.log`; `EXIT=0`, `Failed: 0, Passed: 601, Skipped: 0, Total: 601` (578 база `f02fe2d` + 11 Task 2 + 3 Task 3 + 9 Task 4).
Проверка аддитивности (`/tmp/stage3-t4-diffcheck.log`, `EXIT=0`): `ApiModule.cs` и `EtcdApiMetrics.cs` — только вставки новых строк, существующие строки не переставлены и не переписаны; прочие файлы в `git status` принадлежат Tasks 2/3 и Task 4; `arch/`, сертный код этапа 4, `memory.md`, файлы Tasks 2/3/5–8 не тронуты.
Статус: выполнено.

## Итог

- RED: `EXIT=1`, ожидаемая `CS0246` (`WorkerCountHandler`), `/tmp/stage3-t4-red-build.log`.
- GREEN: `EXIT=0`, `0 Warning(s)`, `0 Error(s)`, `/tmp/stage3-t4-green-build.log` (+ `/tmp/stage3-t4-green-build2.log`).
- Целевые тесты Task 4: `Failed: 0, Passed: 9, Skipped: 0, Total: 9`, `EXIT=0`, `/tmp/stage3-t4-green-test2.log`.
- Регрессия `DataCluster.EtcdNode.UnitTests`: `Failed: 0, Passed: 601, Skipped: 0, Total: 601`, `EXIT=0`, `/tmp/stage3-t4-reg-etcd.log`.
- Обход NuGet: `/tmp/stage3-t4-nuget/{http,plugins,scratch}` + `-p:NuGetAudit=false` (по образцу Tasks 2/3; `-p:RestoreConfigFile` не потребовался).

## Не проверено

- Интеграционные тесты на живом контуре (Task 7), `DataCluster.E2ePrepare` и итоговые гейты этапа 3 (Task 8) — вне скоупа Task 4.
- Реальное поведение `PUT /api/admin-panel/workers/{type}/count` с mTLS CN `adminpanel` и auth etcd на живых контейнерах (проверяется Task 7).
- Итоговый merge с параллельным этапом 4 в общих файлах `ApiModule.cs` / `EtcdApiMetrics.cs` (проверяется лидом этапа).
- Прочие 6 юнит-серий этапа 3 — не запускались в рамках Task 4 (регрессия требовалась только для `DataCluster.EtcdNode.UnitTests`).
