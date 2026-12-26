# Task 5 — журнал точечных правок по ревью

Рабочая директория: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-3`

## План работы
- [x] Прочитать обязательные правила, спеку, канон, план, ревью, лог Task 5 и код/тесты.
- [x] Пункт 1 [Средняя]: `EtcdNodeWorkerImplementer.cs:73-79` — отказ чтения `/etcd/config` → `Result<WorkerReconcileDecision>.Success(new WorkerReconcileDecision(0, actual, WorkerReconcileState.DesiredUnknown))`; `Result.Failed` только для отказа docker-листинга; тест на отказ чтения `/etcd/config` → `DESIRED_UNKNOWN`.
- [x] Пункт 2 [Низкая]: `EtcdNodeWorkerImplementer.cs:96-98,107-110,116-119` — убрать дублирующий `LogWarning` из `StartOneAsync`/`StopOneAsync`, оставить логирование в `WorkerReconcileProcess.TickAsync`.
- [x] Release-сборка и тесты отдельными командами, полные логи в файлы, счётчики и EXIT.

## Результаты правок

### Пункт 1 [Средняя] — закрыт (код + тест, проверка сборкой/тестами ниже)

- `src/DataCluster.EtcdNode.App/Workers/EtcdNodeWorkerImplementer.cs` (`CompareDesiredWithFactAsync`): при `!knownDesired` всегда возвращается
  `Result<WorkerReconcileDecision>.Success(new WorkerReconcileDecision(0, actual, WorkerReconcileState.DesiredUnknown))`
  независимо от `last.IsSuccess`; при отказе чтения пишется один `LogWarning` без секретов
  (`"worker reconcile desired config unavailable: type={Type}"`). `Result.Failed` сохранён только для отказа
  `ListContainersAsync` docker-листинга.
- Основание: `arch/etcdnode/processes/i-worker-reconcile.md:30`, `arch/etcdnode/processes/enums.md:144`,
  `stage-3/plan.md:500`, `stage-3/review.md` пункт 1.
- Тест: `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeWorkerImplementerTests.cs`
  (`CompareDesiredWithFact_MissingOrBrokenConfig_ReturnsDesiredUnknown_WithDockerFact`) дополнен третьим случаем:
  `/etcd/config` валиден, но чтение падает (`GetFailedKeys`) → `(0, 2, DESIRED_UNKNOWN)`, `budget` неconsumed.
  Аддитивное поле `GetFailedKeys` добавлено в тестовый стенд `SingleActionEtcdGateway`
  (`src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessSingleActionTests.cs`).
- Счётчик тестов сохранён: 13 целевых / 614 регрессионных (новый `[Fact]` не добавлялся).

### Пункт 2 [Низкая] — закрыт (код, проверка сборкой/тестами ниже)

- `src/DataCluster.EtcdNode.App/Workers/EtcdNodeWorkerImplementer.cs`: удалены три `LogWarning` из
  `StartOneAsync` (отказ `AddOneAsync`) и `StopOneAsync` (отказ `RemoveOneAsync`, отказ
  `DeleteHeartbeatAsync`). Единственное логирование отказа действия осталось в
  `WorkerReconcileProcess.TickAsync` (`WorkerReconcileProcess.cs:41-46`), как предписано `stage-3/plan.md:504`.
- Поле `_logger` сохранено в сигнатуре конструктора (`plan.md:451-456`) и используется для предупреждения
  из пункта 1 (без секретов).

## Проверки

### Release-сборка

Команда (в фоне, отдельная от тестов, обход NuGet через `/tmp`, без правок репозитория):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t5-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t5-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t5-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t5-fix-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-fix-build.log`

Полный лог: `/tmp/stage3-t5-fix-build.log`, `EXIT=0`, `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`.

### Целевые тесты

Команда (отдельная от сборки, `--no-build`, env-префикс при команде):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t5-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t5-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t5-nuget/scratch dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~EtcdNodeWorkerImplementer|FullyQualifiedName~WorkerReconcileProcess|FullyQualifiedName~MembershipProcessSingleAction" > /tmp/stage3-t5-fix-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-fix-test.log`

Полный лог: `/tmp/stage3-t5-fix-test.log`, `EXIT=0`, `Failed: 0, Passed: 13, Skipped: 0, Total: 13`.

### Регрессия DataCluster.EtcdNode.UnitTests

Команда (отдельная от сборки, `--no-build`, env-префикс при команде):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t5-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t5-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t5-nuget/scratch dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/stage3-t5-fix-regression.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-fix-regression.log`

Полный лог: `/tmp/stage3-t5-fix-regression.log`, `EXIT=0`, `Failed: 0, Passed: 616, Skipped: 0, Total: 616`.

### Сводка счётчиков

| Проверка | Лог | EXIT | Warning(s) | Error(s) | Failed / Passed / Skipped / Total |
|---|---|---|---|---|---|
| Release-сборка `src/DataCluster.slnx` | `/tmp/stage3-t5-fix-build.log` | 0 | 0 | 0 | — |
| Целевые тесты Task 5 | `/tmp/stage3-t5-fix-test.log` | 0 | — | — | 0 / 13 / 0 / 13 |
| Регрессия `DataCluster.EtcdNode.UnitTests` | `/tmp/stage3-t5-fix-regression.log` | 0 | — | — | 0 / 616 / 0 / 616 |

`NU1900` не возник: использован обход NuGet через `/tmp` (`NUGET_HTTP_CACHE_PATH`,
`NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`, `-p:NuGetAudit=false`), файлы репозитория не менялись.
Проверка границ правок: `/tmp/stage3-t5-fix-status.log`, `EXIT=0`; в этой правке затронуты только
`EtcdNodeWorkerImplementer.cs`, `EtcdNodeWorkerImplementerTests.cs`, `MembershipProcessSingleActionTests.cs`
и настоящий журнал; `arch/`, общие файлы регистрации, сертный код этапа 4, `memory.md` не тронуты.

## Не проверено

- Повторное ревью кода после правок (проводится лидом отдельно).
- `DataCluster.E2ePrepare`, интеграционные серии и живой контур с docker.sock (вне скоупа точечных правок).
