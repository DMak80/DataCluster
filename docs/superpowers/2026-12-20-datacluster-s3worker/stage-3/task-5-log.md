# Task 5 — Execution Log (EtcdNodeWorkerImplementer + WorkerReconcileProcess)

Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-3`
Branch: `feat-s3worker-stage-3`
Scope: Task 5 of `docs/superpowers/2026-12-20-datacluster-s3worker/stage-3/plan.md` ONLY.

## Чек-лист шагов

- [x] 0. Обязательное чтение документов и кода
- [x] 1. Каркас артефакта создан
- [x] 2. RED: тесты (13) + RED-сборка (полный лог, EXIT, ожидаемые ошибки)
- [x] 3. GREEN: реализация Task 5 + GREEN-сборка
- [x] 4. Целевые тесты (13)
- [x] 5. Регрессия полного `DataCluster.EtcdNode.UnitTests` (Failed 0, Skipped 0)
- [x] 6. Итог, расхождения, непроверенное

## 0. Обязательное чтение

Прочитано до начала правок:
- `/Users/demakaev/ZCodeProject/AGENTS.base.md`, `/Users/demakaev/ZCodeProject/TASKS.md` (§5–§7), `/Users/demakaev/ZCodeProject/REVIEW.md`, `/Users/demakaev/ZCodeProject/TESTS.md`, `AGENTS.md` worktree;
- `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§5, §7, §8), `draft.md`;
- `arch/etcdnode/11-workers.md`, `processes/i-worker-reconcile.md`, `processes/enums.md` (§9/§11), `00-etcd-contract.md` (§6.2), `processes/a-membership.md`, `processes/b-node-supervisor.md`;
- `docs/superpowers/2026-12-20-datacluster-s3worker/stage-3/plan.md` (Task 5, строки 432–511, и таблицы §1.2/§1.3);
- код Tasks 2–4 (`Core/Workers/*.cs`, `Docker/Drivers/EtcdNodeDriver.cs`, `Api/Operations/WorkerCountHandler.cs`), `MembershipProcess.cs`, `WorkerCoordinationStore.cs`, `Etcd/{EtcdDomainKeys,EtcdLeaderEndpoint}.cs`, `MembershipProcessLeaderEndpointTests.cs`, `FakeEtcdGateway.cs`, `IEtcdGateway.cs`, `IDockerEngine.cs`.

Расхождения с планом на этапе чтения: не найдено.

## 1. Каркас артефакта

Создан в начале захода до дорогих действий: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-3/task-5-log.md`.

## 2. RED

Написаны 13 тестов в 3 новых файлах (строго по плану Task 5):
- `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeWorkerImplementerTests.cs` — 5 тестов (1–5);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerReconcileProcessTests.cs` — 6 тестов (6–11);
- `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessSingleActionTests.cs` — 2 теста (12–13) + общие тестовые стенды (`SingleActionEtcdGateway`, `SingleActionRig`, `SingleActionEtcdNodeDriver`, `SingleActionDocker`, `SingleActionPasswordDelivery`).

В тестах 4 и 6 проверяется реальная связка `WorkerReconcileProcess` + `EtcdNodeWorkerImplementer` на одном синглтоне `WorkerReconcileBudget` (ровно одно структурное действие `etcdnode` за тик, двойного `TryConsume` нет).

Команда RED-сборки (обход NuGet через `/tmp`, по образцу Tasks 2–4):
`mkdir -p /tmp/stage3-t5-nuget/http /tmp/stage3-t5-nuget/plugins /tmp/stage3-t5-nuget/scratch; DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t5-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t5-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t5-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t5-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-red-build.log`

Результат: `/tmp/stage3-t5-red-build.log`, `EXIT=1`, `0 Warning(s)`, `6 Error(s)` (первый прогон, до уточнения двух `using` в тестах). Повторный зачищенный RED: `/tmp/stage3-t5-red-build2.log`, `EXIT=1`, `0 Warning(s)`, `4 Error(s)`:
- `error CS0234: The type or namespace name 'Workers' does not exist in the namespace 'DataCluster.EtcdNode.App'` (2 файла тестов);
- `error CS0246: The type or namespace name 'EtcdNodeWorkerImplementer' could not be found` (`EtcdNodeWorkerImplementerTests.cs:29`);
- `error CS0246: The type or namespace name 'WorkerReconcileProcess' could not be found` (`WorkerReconcileProcessTests.cs:64`).

Причина ожидаемая: новые классы ещё не созданы; компилятор не доходит до тел методов, где будут `CS1061` на `AddOneAsync`/`RemoveOneAsync`/`LastStructuralOp`/`DeleteHeartbeatAsync`. RED подтверждён.

## 3. GREEN

Реализация (строго по плану Task 5):
- `src/DataCluster.EtcdNode.Core/Workers/WorkerCoordinationStore.cs`: аддитивный метод `DeleteHeartbeatAsync(type, instance, endpoint, ct)` → `gateway.DeleteAsync(..., prefix: false, ct)`.
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`: ТОЛЬКО вставки — свойство `LastStructuralOp`, сброс в начале `TickAsync`/`AddOneAsync`/`RemoveOneAsync`, присваивание `"add"` (AddAsync), `"remove"` (RemoveAsync), `"promote"` (PromoteAsync, 2 точки) перед успешными возвратами; публичные `AddOneAsync`/`RemoveOneAsync` в конце класса, переиспользующие приватные `StatusFailoverAsync`/`MemberListFailoverAsync`/`GetFailoverAsync`/`RangeFailoverAsync`/`AddAsync`/`RemoveAsync`/`ResumeAsync` и `MembershipDecisions.PickRemoveCandidate`/`QuorumRemoveGuard`.
- `src/DataCluster.EtcdNode.App/Workers/EtcdNodeWorkerImplementer.cs` (new): `Type => "etcdnode"`, `CompareDesiredWithFactAsync` (failover `/etcd/config`, `EtcdConfigJson.Parse`, docker-факт по `IsAttributed || IsLegacyEtcdNode` — каждый контейнер ровно один раз), `StartOneAsync`/`StopOneAsync` с единственным `budget.TryConsume(Type)` и удалением отметки только удалённого экземпляра, 5-й элемент унаследован от `WorkerImplementerBase`.
- `src/DataCluster.EtcdNode.App/Loops/WorkerReconcileProcess.cs` (new): обход `implementers.Keys.OrderBy(..., StringComparer.Ordinal)`, `ct.ThrowIfCancellationRequested()`, `budget.IsConsumed(type)` без повторного `TryConsume`, ≤1 действия на тип за тик, несколько типов за тик, `FAILED` с логированием без секретов и продолжением остальных типов.

Команда GREEN-сборки:
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t5-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t5-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t5-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t5-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-green-build.log`

Результат: GREEN-сборка `/tmp/stage3-t5-green-build.log` (`EXIT=1`, `CS9107` захвата `store` в primary constructor и `CS0165` в `CompareDesiredWithFactAsync`), `/tmp/stage3-t5-green-build2.log` (`EXIT=1`, пропущен `using ...Fakes` в тесте), финальная `/tmp/stage3-t5-green-build3.log`: `EXIT=0`, `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`. `EtcdNodeWorkerImplementer` объявлен с явным конструктором с точной сигнатурой плана (вместо primary constructor) — правка внутри нового файла, публичный контракт не изменён; общие файлы регистрации (Program.cs, LeaderTick.cs, ReconcileLoop.cs, ApiModule.cs, LeaderTickTests.cs) не тронуты. GREEN подтверждён.

## 4. Целевые тесты (13)

Команда (из плана Task 5, `--no-build`, отдельная от сборки):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t5-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t5-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t5-nuget/scratch dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~EtcdNodeWorkerImplementer|FullyQualifiedName~WorkerReconcileProcess|FullyQualifiedName~MembershipProcessSingleAction" > /tmp/stage3-t5-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-green-test.log`

Результат: первый прогон `/tmp/stage3-t5-green-test.log` (`EXIT=1`, `Failed: 1, Passed: 12` — дефект ассерта теста 5: `gateway.DeleteCalls.Single()` падал на ключах очистки `CleanupKeysAsync`, а не только на отметке), второй `/tmp/stage3-t5-green-test2.log` (`EXIT=1`, `Failed: 1, Passed: 12` — дефект ассерта теста 5: перед проверкой занятого бюджета не сделан `budget.Reset()` после предыдущего вызова StopOneAsync), финальный `/tmp/stage3-t5-green-test3.log` (пересборка `/tmp/stage3-t5-green-build5.log`, `EXIT=0`, `0 Warning(s)`, `0 Error(s)`): `EXIT=0`, `Failed: 0, Passed: 13, Skipped: 0, Total: 13`.

## 5. Регрессия полного DataCluster.EtcdNode.UnitTests

Команда (отдельная от сборки, `--no-build`):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage3-t5-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/stage3-t5-nuget/plugins NUGET_SCRATCH=/tmp/stage3-t5-nuget/scratch dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/stage3-t5-reg-etcd.log 2>&1; echo EXIT=$? >> /tmp/stage3-t5-reg-etcd.log`

Результат: `/tmp/stage3-t5-reg-etcd.log`, `EXIT=0`, `Failed: 0, Passed: 614, Skipped: 0, Total: 614` (601 до Task 5 + 13 новых).

Проверка скоупа (`/tmp/stage3-t5-diffcheck.log`, `EXIT=0`): `MembershipProcess.cs` (+87 строк) и `WorkerCoordinationStore.cs` (+5 строк) — ТОЛЬКО вставки, существующие строки не переписаны и не переставлены; из общих файлов Task 5 менял только эти два. Новых файлов Task 5: 2 прод (`EtcdNodeWorkerImplementer.cs`, `WorkerReconcileProcess.cs`) + 3 теста. `arch/`, сертный код/разделы этапа 4, `memory.md`, файлы Tasks 2–4/6–8, `Program.cs`, `LeaderTick.cs`, `ReconcileLoop.cs`, `ApiModule.cs`, `LeaderTickTests.cs` не тронуты.

## 6. Итог, расхождения, непроверенное

- RED: `EXIT=1`, `0 Warning(s)`, `4 Error(s)` (CS0234 `DataCluster.EtcdNode.App.Workers` ×2, CS0246 `EtcdNodeWorkerImplementer`, `WorkerReconcileProcess`) — `/tmp/stage3-t5-red-build.log`, `/tmp/stage3-t5-red-build2.log`.
- GREEN: `EXIT=0`, `0 Warning(s)`, `0 Error(s)` — `/tmp/stage3-t5-green-build3.log` (финальная после правок тестов `/tmp/stage3-t5-green-build4.log`, `/tmp/stage3-t5-green-build5.log`).
- Целевые тесты Task 5: `Failed: 0, Passed: 13, Skipped: 0, Total: 13`, `EXIT=0` — `/tmp/stage3-t5-green-test3.log`.
- Регрессия `DataCluster.EtcdNode.UnitTests`: `Failed: 0, Passed: 614, Skipped: 0, Total: 614`, `EXIT=0` — `/tmp/stage3-t5-reg-etcd.log`.
- Обход NuGet: `/tmp/stage3-t5-nuget/{http,plugins,scratch}` + `-p:NuGetAudit=false` (по образцу Tasks 2–4); файлы репозитория не менялись.

Расхождения с планом:
1. `EtcdNodeWorkerImplementer` реализован с явным конструктором с точной сигнатурой плана вместо primary constructor: primary constructor с `store`, переданным одновременно в `base(...)` и используемым в `StopOneAsync`, даёт `CS9107` при `TreatWarningsAsErrors=true`. Публичный контракт, поведение и скоуп не изменены.
2. Два уточнения в тесте 5 (ассерт на удаление отметки среди всех `DeleteCalls` и `budget.Reset()` перед проверкой занятого бюджета) — исправлены только в новом тестовом файле Task 5; счётчик тестов и проверяемое поведение сохранены.
3. Расхождений, требующих выхода за скоуп или неаддитивной правки общего файла, НЕТ.

Не проверено (вне скоупа Task 5):
- Подключение фазы `Workers` в `LeaderTick`/`ReconcileLoop` и DI-регистрация (Task 6).
- Интеграционные тесты на живом контуре с docker.sock / mTLS CN `adminpanel` (Task 7).
- `DataCluster.E2ePrepare`, остальные 6 юнит-серий и итоговые гейты этапа 3 (Task 8).
- Реальный merge с параллельным этапом 4 в общих файлах регистрации.
