# Task 2: Модели и толерантные парсеры `links`, `denylist`, статусов и заявок

Ветка `feat-s3worker-stage-11`, worktree `.worktrees/feat-s3worker-stage-11`, база `ff5150b`.

## План работы
- [x] Шаг 1 (красная фаза): 12 названных тестов `Stage11DomainTests`, Release-сборка FAIL (`CS0246`/`CS0103`/`CS0117`/`CS1061`)
- [x] Шаг 2 (реализация): `LinkModels.cs`, `DomainValidation`, `S3WorkerConfig.cs`, `SettingsRepository.BuildDomainState`
- [x] Шаг 3 (зелёная фаза): отдельные Release-сборка и тесты `--no-build`, проверка запретов

## Результаты

### Шаг 1 (красная фаза)
- Создан `src/tests/DataCluster.S3Worker.UnitTests/Stage11DomainTests.cs` — 12 названных тестов:
  `Links_CanonicalPartialGraphParses`, `Links_RejectsSelfLoopAndDuplicatePairs`,
  `Links_RejectsUnknownNodeNames`, `Links_BrokenJsonIsDiagnostic`,
  `Denylist_CanonicalArrayParses`, `Denylist_BrokenJsonIsDiagnostic`,
  `Connectivity_OkAndDegradedAggregatesParse`, `Connectivity_ProbeErrorPreservesState`,
  `Sync_SyncedAndDivergedPairsParse`, `Sync_UnknownStateFieldsAreTolerated`,
  `RequestStamp_ProbeAndRotationParse`, `Domain_Stage11KeysMappedWithoutUnknownKeys`.
- Сверены канонические примеры: `arch/s3-clusters/02-keys.md` §2 (`links`, `denylist`),
  `arch/s3-clusters/03-observation-statuses.md` §2 (`connectivity`, `sync`),
  `arch/s3-clusters/08-coordination.md` §1 (заявки), `arch/s3worker/07-api.md` §1/§3.
- Команда: `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11 -p:NuGetAudit=false`
  → `/tmp/datacluster-stage11-checks/t2-red-build.log`, `EXIT=1`, `Ошибок: 75`, `CS0246` о
  `LinkPair`/`LinksRequest`/`SyncPairDiff`/`RequestStamp`, `CS0103` о `ConnectivityStatus`/`SyncStatus`
  (строки 45, 53 и др. лога), `CS0117`/`CS1061` о новых методах и полях; `dotnet test --no-build`
  не запускался.

### Шаг 2 (реализация)
- Создан `src/DataCluster.S3Worker.Core/LinkModels.cs`: `LinkPair`, `LinksRequest`,
  `ConnectivityStatus` (`StateOk`/`StateDegraded`/`StateDown`), `SyncPairDiff`,
  `SyncStatus` (`StateSynced`/`StateLagging`/`StateDiverged`), `RequestStamp` с явными
  `JsonPropertyName` по канону.
- `src/DataCluster.S3Worker.Core/DomainValidation.cs`: `TryParseLinks`, `IsValidLinks`
  (оба имени существуют, `a≠b`, пары уникальны как неупорядоченные по `Ordinal`),
  `TryParseDenylist` (`IReadOnlyList<string>`), `TryParseConnectivity`,
  `TryParseSyncStatus`, `TryParseRequestStamp` через `DomainJson.TryParse`; диагностика без тела значения.
- `src/DataCluster.S3Worker.Core/S3WorkerConfig.cs`: 10 полей `ClusterDomainState`
  (`Links`, `LinksError`, `Denylist`, `DenylistError`, `Connectivity`, `ConnectivityError`,
  `Sync`, `SyncError`, `ProbeRequest`, `RotationRequest`).
- `src/DataCluster.S3Worker.Core/SettingsRepository.cs`: `BuildDomainState` разбирает
  `links`, `denylist`, `connectivity`, `sync`, а также `/s3worker/probes/<C>` и
  `/s3worker/rotations/<C>` в `ProbeRequest`/`RotationRequest`; битый JSON и `value_b64`
  фиксируются в `*Error`, `UnknownKeys` не содержит легальных ключей этапа 11.
- Парсеры этапов 9–10 и существующие поля проекции не изменены.

### Шаг 3 (зелёная фаза)
- Сборка (отдельная команда):
  `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11 -p:NuGetAudit=false`
  → `/tmp/datacluster-stage11-checks/t2-green-build.log`, `EXIT=0`, `Предупреждений: 0`, `Ошибок: 0`.
- Тесты (отдельная команда):
  `dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~Stage11DomainTests"`
  → `/tmp/datacluster-stage11-checks/t2-green-tests.log`,
  `EXIT=0`, `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`.
- Контрольная полная серия `DataCluster.S3Worker.UnitTests` (`--no-build`):
  `/tmp/datacluster-stage11-checks/t2-green-all-unit.log`, `EXIT=0`,
  `Passed! - Failed: 0, Passed: 140, Skipped: 0, Total: 140` (база 128 + 12).
- `grep -rn 'Shared.Etcd\|IEtcdGateway' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App`
  → пусто, `EXIT=1` (`/tmp/datacluster-stage11-checks/t2-static.log`).
- `git diff --check` → `EXIT=0`. `git status --short`: изменения только в 3 файлах Core,
  новых `LinkModels.cs`, `Stage11DomainTests.cs` и артефакте Task 2 (плюс правки `arch/` от Task 1).

### Инфраструктурный обход
- Без обхода первая сборка упала на `NU1900` (отказ доступа к системному NuGet http-cache).
- По `AGENTS.build.md` применён env-префикс `NUGET_HTTP_CACHE_PATH`,
  `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH` в `/tmp/datacluster-stage11-checks/` и
  `-p:NuGetAudit=false`; файлы репозитория, версии пакетов и таймауты не менялись.
- Режим красной фазы до получения слота зафиксирован дополнительно в
  `/tmp/datacluster-stage11-checks/t2-red-build-debug.log` (`EXIT=1`, 75 ошибок); затем
  после сигнала о слоте выполнены Шаги 1–3 строго в Release.

## Не проверено
- Живые docker-сценарии, интеграционные тесты, сборка solution/Release всего проекта,
  гейты Task 10 и потребление новых типов задачами Tasks 3–8 — вне скоупа Task 2.
