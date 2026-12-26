# Task 3 — журнал реализации: аддитивная поддержка трёх канонических меток в Docker-транспорте

Рабочий контур: `.worktrees/feat-s3worker-stage-3`, ветка `feat-s3worker-stage-3`, база `f02fe2d`.
Скоуп: ровно Task 3 плана `docs/superpowers/2026-12-20-datacluster-s3worker/stage-3/plan.md` (строки 324–362).

## Чек-лист шагов

- [x] Шаг 0: прочитать обязательные правила, спеку, канон, план Task 3, код и артефакты Task 2
- [x] Шаг 1 (RED): написать 6 тестов, RED-сборка, полный лог, EXIT и ожидаемые CS1739/CS1501/CS0246
- [x] Шаг 2 (GREEN): аддитивная реализация в трёх файлах
- [x] Шаг 3 (GREEN): сборка, 2 целевых теста (3+3), регрессия Shared.Docker (92) и EtcdNode (Failed 0, Skipped 0)
- [x] Шаг 4: итог, расхождения, непроверенное

## Шаг 0 — чтение исходных документов

Прочитаны: `/Users/demakaev/ZCodeProject/AGENTS.base.md`, `/Users/demakaev/ZCodeProject/TASKS.md` (§5–§7), `/Users/demakaev/ZCodeProject/REVIEW.md`, `/Users/demakaev/ZCodeProject/TESTS.md`, `AGENTS.md` worktree; `spec.md` (§1–§5, §7, §8), `draft.md`; `arch/etcdnode/11-workers.md` §3, `processes/i-worker-reconcile.md`, `00-etcd-contract.md` §1/§6.2; `stage-3/plan.md` Task 3 целиком (строки 324–362, гейты §6); `IDockerEngine.cs` (ContainerSpec:182–197), `DockerEngine.cs` (EnsureVolumeAsync:388–409, BuildContainerBody:1127–1131), `EtcdNodeDriver.cs` (Plain:131–152, Swarm:441–464), `WorkerAttribution.cs` (Task 2, 41 строка, 4 метки для `etcdnode`).

Расхождений, требующих выхода за скоуп или неаддитивной правки: на шаге 0 нет. `git status --porcelain` на старте: 15 untracked файлов (7 Core + 4 теста Task 2 + папка `stage-3/`); HEAD `f02fe2d`.

## Шаг 1 — RED

Созданы 6 тестов:
- `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/ContainerSpecLabelsTests.cs` (3): `BuildContainerBody_MergesSpecLabelsWithLegacyLabelPair`, `EnsureVolumeAsync_WithLabelsDictionary_SendsAllLabels`, `ContainerSpec_LabelsIsOptionalLastParameter_ExistingCallsUnchanged`.
- `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverAttributionLabelsTests.cs` (3): `PlainDriver_CreateNodeAsync_PassesCanonicalAndLegacyLabels`, `PlainDriver_EnsureVolumeAsync_WithDockerEngine_SendsCanonicalLabels`, `PlainDriver_CreateNodeAsync_OnNonDockerEngine_FallsBackToSingleLabel`.

Команда RED-сборки (фоновая, task_id `bash-906f1bc2153f477e`, лог `/tmp/stage3-t3-red-build.log`):
`DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage3-t3-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-red-build.log`
Первый прогон: `EXIT=1`, `20 Error(s)` — до компиляции не дошло: `NU1900: Warning As Error: Error occurred while getting package vulnerability data: Access to the path '/Users/demakaev/.local/share/NuGet/http-cache/.../vuln_index.dat-new' is denied` (нет прав на системный NuGet http-cache). Обход через `/tmp` по зафиксированному в Task 2 рецепту (файлы репозитория не меняются), task_id `bash-6e27a4f690634d93`, тот же лог `/tmp/stage3-t3-red-build.log` (перезаписан):
`mkdir -p /tmp/datacluster-stage3-t3-nuget/{http,plugins,scratch}; DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-t3-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-t3-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-t3-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t3-red-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-red-build.log`

Результат RED (повторный прогон с обходом `/tmp`): `EXIT=1`, `0 Warning(s)`, `5 Error(s)`, полный лог `/tmp/stage3-t3-red-build.log`:
- `ContainerSpecLabelsTests.cs(44,13): error CS1739: The best overload for 'ContainerSpec' does not have a parameter named 'Labels'`
- `ContainerSpecLabelsTests.cs(75,35): error CS7036: There is no argument given that corresponds to the required parameter 'ct' of 'DockerEngine.EnsureVolumeAsync(string, string, string, CancellationToken)'` — причина: 3-аргументный вызов (`name, labels, ct`) резолвится в существующую 4-параметровую перегрузку со строковым `labelKey`; план ожидал `CS1501`/`CS1739`, фактически компилятор выдал `CS7036` (тот же отсутствующий аддитивный член).
- `ContainerSpecLabelsTests.cs(94,14)`, `EtcdNodeDriverAttributionLabelsTests.cs(133,17)`, `(134,39): error CS1061: 'ContainerSpec' does not contain a definition for 'Labels'` (план перечислял `CS1739`/`CS1501`/`CS0246`; `CS1061` — то же отсутствие `ContainerSpec.Labels`).
- `CS0246` для `WorkerAttribution` НЕ возник: файл Task 2 `src/DataCluster.EtcdNode.Core/Workers/WorkerAttribution.cs` уже присутствует в worktree и не является частью RED-отсутствия.

Причина падения ровно та, что запланирована: аддитивные члены `ContainerSpec.Labels` и `EnsureVolumeAsync(name, labels, ct)` ещё не внесены.

## Шаг 2 — GREEN (реализация)

Выполнено строго аддитивно, существующие строки не переставлены:
- `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`: в конец `record ContainerSpec` добавлен последний необязательный параметр `IReadOnlyDictionary<string, string>? Labels = null`.
- `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`: после `EnsureVolumeAsync(string, string, string, CancellationToken)` добавлена перегрузка `EnsureVolumeAsync(string name, IReadOnlyDictionary<string, string> labels, CancellationToken ct)` с тем же обработчиком 409; в `BuildContainerBody` legacy-пара и `spec.Labels` собираются в один словарь, `body["Labels"]` пишется только при `labels.Count > 0` (старые вызовы дают прежний JSON).
- `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`: добавлен `using DataCluster.EtcdNode.Core.Workers;`; в `PlainEtcdNodeDriver.EnsureNodeAsync` и `SwarmEtcdNodeDriver.EnsureNodeAsync` введено `nodeLabels = WorkerAttribution.LabelsFor("etcdnode", name)` (3 канонические + legacy `etcdnode=member`), тома идут через новую перегрузку при `engine is DockerEngine`, иначе прежний single-label вызов; `Labels: nodeLabels` добавлено в `ContainerSpec` обоих драйверов при сохранении `LabelKey`/`LabelValue`. `HasMemberLabel` не менялся. `BuildServiceBody` не трогался (вне скоупа плана).

## Шаг 3 — GREEN (сборка и тесты)

GREEN-сборка (фоновая, task_id `bash-aa9bf9b5a2d54de7`, лог `/tmp/stage3-t3-green-build.log`):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-t3-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-t3-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-t3-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t3-green-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-green-build.log`

Результат GREEN-сборки: `EXIT=0`, `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`. Полный лог `/tmp/stage3-t3-green-build.log`.

Целевые тесты (отдельные команды, `--no-build`, env-префикс):
- `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~ContainerSpecLabelsTests" > /tmp/stage3-t3-green-docker.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-green-docker.log` — task_id `bash-eea1cbd4277f4fe7`
- `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~EtcdNodeDriverAttributionLabelsTests" > /tmp/stage3-t3-green-etcd.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-green-etcd.log` — task_id `bash-d05d2dfcdd414190`

Результаты целевых тестов:
- `/tmp/stage3-t3-green-docker.log`: `EXIT=0`, `Failed: 0, Passed: 3, Skipped: 0, Total: 3`.
- `/tmp/stage3-t3-green-etcd.log`: `EXIT=0`, `Failed: 0, Passed: 3, Skipped: 0, Total: 3`.

Регрессия (отдельные команды, `--no-build`):
- `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo > /tmp/stage3-t3-reg-docker.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-reg-docker.log` — task_id `bash-3010939e86334ce6`
- `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/stage3-t3-reg-etcd.log 2>&1; echo EXIT=$? >> /tmp/stage3-t3-reg-etcd.log` — task_id `bash-b60b851af8a04c8b`

Результаты регрессии:
- `/tmp/stage3-t3-reg-docker.log`: `EXIT=0`, `Failed: 0, Passed: 92, Skipped: 0, Total: 92` (89 база + 3 новых, совпало с планом).
- `/tmp/stage3-t3-reg-etcd.log`: `EXIT=0`, `Failed: 0, Passed: 592, Skipped: 0, Total: 592` (578 база + 11 Task 2 + 3 Task 3; `Failed 0, Skipped 0`, совпало с критерием плана).

## Шаг 4 — итог, расхождения, непроверенное

**Итог:** Task 3 выполнен ровно в скоупе. RED: `EXIT=1`, `5 Error(s)` (CS1739, CS7036, CS1061×3). GREEN: сборка `EXIT=0`, `0 Warning(s)`, `0 Error(s)`; целевые тесты 3 + 3 (`EXIT=0`, `Failed: 0, Skipped: 0`); регрессия `Shared.Docker.UnitTests` 92/92 и `EtcdNode.UnitTests` 592/592 (`Failed: 0, Skipped: 0`).

**Расхождения с планом (не требуют выхода за скоуп и неаддитивных правок):**
1. Системный NuGet http-cache `/Users/demakaev/.local/share/NuGet/http-cache` недоступен по правам (`NU1900`, `20 Error(s)` на первой RED-сборке). Применён зафиксированный в Task 2 обход через `/tmp/datacluster-stage3-t3-nuget/{http,plugins,scratch}` + `-p:NuGetAudit=false` (env-префикс, файлы репозитория не менялись). Факт и причина зафиксированы выше.
2. План ожидал в RED `CS1739`/`CS1501`/`CS0246`; фактически получены `CS1739`, `CS7036` (вместо `CS1501` — 3-аргументный вызов `EnsureVolumeAsync(name, labels, ct)` резолвится в существующую 4-параметровую перегрузку) и `CS1061` (вместо `CS0246` — `WorkerAttribution` из Task 2 уже создан в worktree). Причина падения та же: отсутствие аддитивных членов `ContainerSpec.Labels` и `EnsureVolumeAsync(name, labels, ct)`.
3. `BuildServiceBody` не менялся: план предписывает `Labels:` в шаблоне `SwarmEtcdNodeDriver`, но слияние словаря меток только в `BuildContainerBody`; legacy-пара `etcdnode=member` в Swarm-сервисе сохраняется, `HasMemberLabel` не тронут.

**Границы изменений:** `git status --porcelain` — изменены ровно три файла из §1.3 (`IDockerEngine.cs`, `DockerEngine.cs`, `EtcdNodeDriver.cs`), добавлены два тест-файла из §1.2 и настоящий журнал; канон `arch/`, сертный код, `memory.md`, файлы Tasks 2/4–8 не тронуты.

**Не проверено (вне скоупа Task 3):** `DataCluster.E2ePrepare`, интеграционные серии, остальные 5 юнит-проектов, поведение на живом docker-демоне и MERGE с этапом 4 — проверяются Tasks 7–8 и лидом этапа.
