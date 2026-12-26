# Журнал Task 1 этапа 2: Core — ключи, модель отметки, чистые правила статусов/лидерства и store

- Дата: 2026-12-26
- Worktree: `.worktrees/feat-s3worker-stage-2`, ветка `feat-s3worker-stage-2`, база `643d388`
- План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-2/plan.md` §5 Task 1 (строки 119–216)
- Канон: `arch/etcdnode/00-etcd-contract.md` §1, `12-worker-coordination.md` §1–§3, `processes/enums.md` §9–§10, §12, `07-api.md` §2–§3, `processes/j-worker-coordination.md`
- Объём: ровно 8 новых файлов (4 Core + 4 тест); существующие файлы и `arch/**` не трогаются

## Чек-лист шагов

- [x] Шаг 0: прочитать обязательные документы и код контрактов
- [x] Шаг 1 (RED): написать 8 тестов, зафиксировать причину падения сборки
- [x] Шаг 2 (GREEN): минимальная реализация четырёх Core-файлов
- [x] Шаг 3 (GREEN): сборка и тесты, зафиксировать счётчики и EXIT

## Шаг 0: прочитанные документы и код

Прочитаны: `AGENTS.base.md`, `TASKS.md`, `TESTS.md`, `REVIEW.md`, `AGENTS.md` worktree;
`spec.md` §4.4, §8 п. 2 и `draft.md` (строки 105–123); `stage-2/plan.md` Global Constraints,
разделы 1–4, Task 1 (строки 119–216), Task 7/§6 (гейты, для контекста);
`arch/etcdnode/00-etcd-contract.md` §1, `12-worker-coordination.md` §1–§3,
`processes/enums.md` §9–§10, §12, `07-api.md` §2–§3, `processes/j-worker-coordination.md`.
Фактический код: `IEtcdGateway.cs`, `EtcdModels.cs`, `Kv.cs`, `Result.cs`,
`EtcdDomainKeys.cs`, `FakeEtcdGateway.cs`, `EtcdConfigJsonTests.cs`,
`AdminPanelClusterHandlerTests.cs`, `EtcdWorkJournal.cs`, `*.csproj`, `Directory.Build.props`.
Расхождений канона со спекой и планом для Task 1 нет.

## Шаг 1 (RED): тесты и причина падения

Написаны 8 тестов в 4 файлах (`WorkerStatusDerivationTests` — 3, `WorkerCoordinationKeysTests` — 1,
`WorkerHeartbeatTests` — 1, `WorkerCoordinationStoreTests` — 3) строго по плану Task 1 Шаг 1.

Команда (с захватом `/tmp/stage2-build.lock`, полный лог `/tmp/stage2-t1-red.log`):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage2-t1-nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t1-nuget-plugins NUGET_SCRATCH=/tmp/stage2-t1-nuget-scratch dotnet build src/DataCluster.slnx -c Release --nologo`

Результат: `EXIT=1`, `0 Warning(s)`, `4 Error(s)` — `error CS0234: The type or namespace name 'Workers' does not exist in the namespace 'DataCluster.EtcdNode.Core'` в каждом из 4 тест-файлов (`/tmp/stage2-t1-red.log:43-46`). Причина: новый namespace/типы ещё не созданы. `--no-build` на красном шаге не запускался.

Обход инфраструктуры: первая попытка сборки (`/tmp/stage2-t1-red.log`, перезаписан) дала `NU1900: Access to the path '/Users/demakaev/.local/share/NuGet/http-cache/...' is denied` при restore. По правилу обхода через `/tmp` env-префикс перенаправил `NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH` в `/tmp/stage2-t1-nuget-*`; файлы репозитория, версии пакетов и проверки не менялись.

## Шаг 2 (GREEN): реализация Core

Созданы 4 файла в `src/DataCluster.EtcdNode.Core/Workers/`:
- `WorkerCoordinationKeys.cs` — `WorkerTypes.All`/`IsKnown`, `WorkerCoordinationKeys.Prefix`, `HeartbeatsPrefix`, `Heartbeat`, `TryParseHeartbeat` (ровно 3 сегмента `[type,"heartbeats",instance]`, непустые, известный `type`).
- `WorkerHeartbeat.cs` — record с `[JsonPropertyName]` (snake_case), `TryParse` (`JsonDocument.Parse`, обязательные абсолютный `https`-URL с хостом, `leader_claim` bool, `unix > 0`, `updated_unix > 0`; `JsonException` → `null`), `ToJson` (`JsonSerializer.Serialize`).
- `WorkerStatus.cs` — `WorkerAddressStatusItem`, `WorkerStatus.Derive` (`ageSec <= activeSec → ACTIVE`, `<= unreachableSec → STALE`, иначе `UNREACHABLE`), `WorkerCoordinationRules.BuildItems` (сортировка `instance` `Ordinal`, наблюдаемый лидер по минимальному `(unix, instance)` среди `ACTIVE && leader_claim`).
- `WorkerCoordinationStore.cs` — `ReadHeartbeatsAsync` (`RangeAsync` по префиксу, отказ → `Failed`, битые/чужого типа записи пропускаются) и `WriteHeartbeatAsync` (`PutAsync` с `lease: null`).

Существующие файлы и `arch/**` не трогались.

## Шаг 3 (GREEN): проверка

Сборка (отдельная команда, с захватом `/tmp/stage2-build.lock`, полный лог `/tmp/stage2-t1-green-build.log`):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage2-t1-nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t1-nuget-plugins NUGET_SCRATCH=/tmp/stage2-t1-nuget-scratch dotnet build src/DataCluster.slnx -c Release --nologo`
Первый запуск выявил пропущенный `using DataCluster.EtcdNode.Core.Etcd;` в `WorkerCoordinationStoreTests.cs` (`CS0103`, `EXIT=1`); после точечной правки тест-файла повторная сборка: `EXIT=0`, `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`.

Тесты (отдельная команда, `--no-build`, полный лог `/tmp/stage2-t1-green-test.log`):
`DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~DataCluster.EtcdNode.UnitTests.Workers"`
Результат: `EXIT=0`, `Passed! - Failed: 0, Passed: 8, Skipped: 0, Total: 8, Duration: 33 ms`.

Проверка объёма (`/tmp/stage2-t1-status.log`, `EXIT=0`): только `docs/.../stage-2/`, `src/DataCluster.EtcdNode.Core/Workers/`, `src/tests/DataCluster.EtcdNode.UnitTests/Workers/`; `arch/**`, `Program.cs`, `ApiModule.cs`, `Options.cs` и чужие файлы не менялись.

## Итог и непроверенное

Готово ровно 8 файлов Task 1 (4 Core + 4 теста), RED → GREEN пройдены, 8/8 тестов зелёные, сборка `0 Warning(s) / 0 Error(s)`.

Не проверено в рамках Task 1 (относится к финальным гейтам лида): полная регрессия всех 7 юнит-проектов, `DataCluster.E2ePrepare`, интеграционные серии, поведение в живом контуре; ревью кода задачи и этапа.
