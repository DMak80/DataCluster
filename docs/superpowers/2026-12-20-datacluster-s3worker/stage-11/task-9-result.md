# Этап 11, Task 9: Живые docker-сценарии этапа 11

Ветка `feat-s3worker-stage-11`, worktree `.worktrees/feat-s3worker-stage-11`.

## План работы
- [x] Шаг 1 (подготовка харнесса, зонда и 8 сценариев без тяжёлых прогонов)
  - [x] `S3WorkerIntegrationEnvironment.cs`: env `S3WORKER_THRESHOLDS__SYNCINTERVALSEC=2`, `SYNCMAXPAGES=20`, опциональный `admin_status` в `probe.json` (0600); GUID-сеть, метка, динамический порт, телеметрия до удаления, ассерт имён сохранены
  - [x] Общий зонд `/tmp/datacluster-s3probe-build/src/Program.cs`: опциональный `admin_status` (SigV4 GET `/admin/replication/status`, сверка `neighbors[].name`), без правок репозитория
  - [x] `S3WorkerMeshScalingIntegrationTests.cs`: 8 живых сценариев с GUID-изоляцией, own-only teardown, `PreserveOnFailure`
  - [x] Лёгкая Debug-проверка компиляции интеграционного проекта и зонда до запроса слота
- [x] Шаг 2 (зелёная фаза по отдельно запрошенному слоту тяжёлых прогонов)
  - [x] Первый прогон по выданному слоту: перепубликация зонда, Release-сборка, 28 сценариев, снимки/телеметрия — провален на fail-fast `datacluster/s3worker:feat-s3worker-stage-11 image is missing` (требуется `E2ePrepare`, отдельный тяжёлый прогон); слот отпущен
  - [x] Прогон 2 (`E2ePrepare` + 28 сценариев): 20/28 green, 8 failures разобраны по телеметрии; слот отпущен
- [x] Исправлены все 8 причин падений (по телеметрии, без ослабления проверок/бюджетов/skip), Debug-сборка `0 Warning(s), 0 Error(s)`
- [x] Прогон 3: `27/28` green; единственный отказ — харнесс-хелпер `Denylist()` не допускал отсутствие ключа `denylist` (эквивалентно `[]`); слот отпущен, хелпер исправлен, Debug зелёный
- [x] Прогон 4 (финальный) по отдельному слоту: `Passed! - Failed: 0, Passed: 28, Skipped: 0, Total: 28`, 3 diff зачистки, телеметрия; слот отпущен

## Команды и счётчики

### Шаг 1 (лёгкие проверки, без слота тяжёлых прогонов)
- `$ENV dotnet build src/tests/DataCluster.S3Worker.IntegrationTests/DataCluster.S3Worker.IntegrationTests.csproj -c Debug --nologo -p:NuGetAudit=false`
  → `/tmp/datacluster-stage11-checks/t9-debug-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`.
- `$ENV dotnet build /tmp/datacluster-s3probe-build/src/S3Probe.csproj -c Debug --nologo -p:NuGetAudit=false`
  → `/tmp/datacluster-stage11-checks/t9-probe-debug-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`.
- Статика `/tmp/datacluster-stage11-checks/t9-static.log`: `git diff --check` → `DIFFCHECK_EXIT=0`;
  `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/DataCluster.S3Worker.IntegrationTests/` → пусто (`SKIP_GREP_EXIT=1`);
  `grep -rn 'DllImport\|LibraryImport' src/tests/DataCluster.S3Worker.IntegrationTests/` без `--include='*.cs'` дал 10 совпадений в бинарных `bin/Debug/*.dll` (`PINVOKE_GREP_EXIT=0`) и отдельно уточнён по исходникам: `grep -rn --include='*.cs' 'DllImport\|LibraryImport' src/tests/DataCluster.S3Worker.IntegrationTests/` → пусто (`PINVOKE_GREP_EXIT=1`); финальный гейт по всем исходникам `t9-cleanup4.log:28` → пусто (`PINVOKE_GREP_EXIT=1`), P/Invoke в исходниках нет;
  8 новых `[Fact]`-сценариев; env `S3WORKER_THRESHOLDS__SYNCINTERVALSEC=2`, `S3WORKER_THRESHOLDS__SYNCMAXPAGES=20`.

### Запрос слота тяжёлого прогона (точный состав команд)
`$ENV` = `DOTNET_CLI_UI_LANGUAGE=en NUGET_PACKAGES=/tmp/datacluster-stage11-checks/nuget-packages NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.
1. `$ENV dotnet publish /tmp/datacluster-s3probe-build/src/S3Probe.csproj -c Release --nologo -p:NuGetAudit=false -o /tmp/datacluster-s3probe-build/publish > /tmp/datacluster-stage11-checks/t9-probe-publish.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/t9-probe-publish.log`
2. `$ENV dotnet test src/tests/DataCluster.S3Worker.IntegrationTests/DataCluster.S3Worker.IntegrationTests.csproj -c Release --no-build --nologo > /tmp/datacluster-stage11-checks/t9-integration.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/t9-integration.log`
   (сборка `-c Release` интеграционного проекта отдельной командой перед `--no-build` при необходимости, без `-p:ExpectedBranch` на `dotnet test --no-build`).

### Прогон 1 (слот выдан и отпущен)
- `$ENV dotnet publish /tmp/datacluster-s3probe-build/src/S3Probe.csproj -c Release --nologo -p:NuGetAudit=false -o /tmp/datacluster-s3probe-build/publish`
  → `/tmp/datacluster-stage11-checks/t9-probe-publish.log`: `PUBLISH_EXIT=0`, `S3Probe.dll` в publish, `EXIT=0`.
- `$ENV dotnet build src/tests/DataCluster.S3Worker.IntegrationTests/DataCluster.S3Worker.IntegrationTests.csproj -c Release --nologo -p:NuGetAudit=false`
  → `/tmp/datacluster-stage11-checks/t9-integration-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`.
- `$ENV dotnet test src/tests/DataCluster.S3Worker.IntegrationTests/DataCluster.S3Worker.IntegrationTests.csproj -c Release --no-build --nologo`
  → `/tmp/datacluster-stage11-checks/t9-integration.log`: `Failed! - Failed: 28, Passed: 0, Skipped: 0, Total: 28`, `EXIT=1`.
  Причина у всех 28 (включая 20 унаследованных): `System.ApplicationException: datacluster/s3worker:feat-s3worker-stage-11 image is missing — static assets are not prepared. Run: DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` (`EnsureImagesAsync`, до создания контейнеров/сетей). `owns3:dev` присутствует.
- Слот тяжёлого прогона отпущен сразу после прогона.

### Прогон 2 (слот выдан и отпущен)
- `$ENV dotnet run --project src/tests/DataCluster.E2ePrepare -c Release`
  → `/tmp/datacluster-stage11-checks/t9-e2eprepare.log`: `preparing 4 local images`,
  `datacluster/s3worker:feat-s3worker-stage-11: REBUILD fingerprint=46f76b0af517980e`, `done in 263 s`, `E2EPREPARE_EXIT=0`, `EXIT=0`.
- `$ENV dotnet test src/tests/DataCluster.S3Worker.IntegrationTests/DataCluster.S3Worker.IntegrationTests.csproj -c Release --no-build --nologo`
  → `/tmp/datacluster-stage11-checks/t9-integration2.log`: `Failed! - Failed: 8, Passed: 20, Skipped: 0, Total: 28`, `EXIT=1` (4 m 16 s).
  - Прошли 3 из 8 новых: `Links_JoinCreatesTargetsAndSyncProbeReportsOk`, `Deny_IsolatesNodeAndRevokesDenylist`, `Api_ValidationAndCnIsolation`.
  - 4 новых: `AddNode_GrowsCompositionAndEndpoints`, `RemoveNode_ShrinksCompositionAndCleansKeys`, `ScalingGuards_LastNode409AndMaxNine409`, `Rotation_ReissuesCredentialsAndRollingRecreates` — дефект харнесса тестов: `DockerInspectAsync` не делал `.Trim()`, FluentAssertions отвергает завершающий `\n` (`"true\n"`).
  - 1 новый: `SyncProbe_PeriodicAndOnDemandAndFailureDiagnostic` — `TimeoutException` на ожидании `probe-failed`: внедрённая порча `secrets` ломала G (`mesh-governance failed: cluster secrets are missing`), а по `ReconcileLoop` ошибка G прерывает ветку до F; телеметрия `/tmp/datacluster-s3worker-it-ffb06617/fake-state.txt`, `container-fc29aabfc298.log`.
  - 3 унаследованных: `Create_ValidationAndMtlsCodes` (ожидает 404 на маршруты, реализованные в Task 8; фактически 409 на не-Active кластере), `Delete_DockerFirstThenExactPrefixes` и `Delete_CleansSecretsAndPkiKeys` (префикс-пересечение `/s3worker/claims/<C>` с чужим `<C>_other`, заявка/журнал чужого кластера пересоздаются тиком).
- Own-only зачистка сохранённых 8 упавших сценариев после разбора логов: `/tmp/datacluster-stage11-checks/t9-preserved-inventory.log`, `t9-cleanup2-after-analysis.log` (18 контейнеров, 8 томов, 8 сетей с меткой `datacluster.test.run=<RunTag>`); 3 diff чистые относительно базы, за исключением чужих `/some-postgres`, `/some-redis` и их анонимного тома, появившихся извне во время прогона и не тронутых.
- Слот тяжёлого прогона отпущен сразу после прогона.

## Статус проверок
- Шаг 1: пройден (Debug-сборка интеграционного проекта и зонда `0 Warning(s), 0 Error(s)`, статика зелёная, 8 сценариев готовы).
- Шаг 2, прогон 1: инфраструктурный блокер — отсутствует образ `datacluster/s3worker:feat-s3worker-stage-11`; 28/28 fail-fast до docker-мутаций.
- Шаг 2, прогон 2: `E2ePrepare` зелёный, 20/28; причины 8 failures установлены по телеметрии, исправления готовятся без ослабления проверок.

## 3 diff зачистки и телеметрия
- Снимки до/после прогона 1: `/tmp/datacluster-stage11-checks/t9-before-{ps,vol,net}.txt`, `t9-after-{ps,vol,net}.txt`, лог `/tmp/datacluster-stage11-checks/t9-cleanup.log`.
- `docker ps -aq`: diff пустой (`PS_DIFF_EXIT=0`, 0 строк до и после).
- `docker volume ls -q`: diff пустой (`VOL_DIFF_EXIT=0`, 1 строка до и после).
- `docker network ls -q`: `NET_DIFF_EXIT=1` — сменился ID встроенного `bridge` (`2745fe332ccb` → `a68a1771b717`, имена `bridge`/`host`/`none`, `docker network ls` без собственных сетей); собственных сетей теста не создавалось (fail-fast в `EnsureImagesAsync` до `network create`), чужие объекты не трогались.
- Телеметрия: `/tmp/datacluster-s3worker-it-<RunTag>/owned-inventory.txt` и `preserved.txt` (28 каталогов, `PreserveOnFailure` при fail-fast), `/tmp/datacluster-stage11-checks/t9-env-inspect.log`.

## Исправления после прогона 2
- `S3WorkerMeshScalingIntegrationTests.DockerInspectAsync`: `.Trim()` результата `docker inspect` (4 новых сценария).
- `FakeEtcdNodeMtlsServer`: добавлен узкий отказ внедрения `SetRejectWritePrefix(string?)` (503 на записи настроек по префиксу ключа, по образцу `SetRejectAllWrites`); файл вне списка «не трогать» §3.3.
- `SyncProbe_PeriodicAndOnDemandAndFailureDiagnostic`: при остановленном `e2` отказ записи `/s3/clusters/<C>/sync` (не блокирует G и диагностику `/connectivity`) → `probe-failed`, `connectivity.probe_error`, сохранение `state`/`checked_unix`, живая заявка до восстановления канала и `docker start e2`.
- `S3WorkerLifecycleIntegrationTests.Create_ValidationAndMtlsCodes`: 8 прикладных маршрутов этапа 11 проверяются на 409 (кластер вне Active-ветки после отказа канала 3) с сохранённой проверкой 401/403; 404 оставлены только для нереализованных `/api/seed/demo`, `/api/admin-panel/anything`, `POST .../resources`.
- `S3WorkerLifecycleIntegrationTests` и `S3WorkerSecretsBucketsIntegrationTests`:Foreign-кластер переименован с `<C>_other` на `x<RunTag>` (без префикс-пересечения с `/s3worker/claims/<C>` и `/s3worker/work/<C>`), проверка сохранности чужого ключа и точных префиксов удаления сохранена.
- Лёгкая Debug-сборка после исправлений: `/tmp/datacluster-stage11-checks/t9-debug-build2.log` — `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`.

### Прогон 3 (слот выдан и отпущен)
- Release-сборка `/tmp/datacluster-stage11-checks/t9-integration-build3.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`.
- `dotnet test -c Release --no-build` → `/tmp/datacluster-stage11-checks/t9-integration3.log`: `Failed! - Failed: 1, Passed: 27, Skipped: 0, Total: 28`, `EXIT=1` (3 m 48 s).
  - Единственный отказ: `RemoveNode_ShrinksCompositionAndCleansKeys` — `Denylist()` харнесс-хелпер вызывал `TryParseDenylist("")` на отсутствующем ключе `denylist` (по канону отсутствие ключа = пустой список, `[]`); все остальные 27 сценариев, включая 7 новых и 3 исправленных унаследованных, прошли.
  - Исправление: `Denylist()` возвращает `[]` при пустом значении; Debug-сборка `/tmp/datacluster-stage11-checks/t9-debug-build3.log` — `0 Warning(s), 0 Error(s)`, `EXIT=0`.
- Зачистка сохранённых объектов одного упавшего сценария (`d9f7d6a3`) после разбора: `/tmp/datacluster-stage11-checks/t9-cleanup3.log`, `t9-cleanup3-after-analysis.log`; собственные контейнеры/тома/сети удалены, `NET_DIFF_EXIT=0`, отличия `ps`/`vol` только по чужим `/some-postgres` (пересоздан извне) и его анонимному тому, не тронуты.

### Прогон 4 (финальный, слот выдан и отпущен)
- Release-сборка `/tmp/datacluster-stage11-checks/t9-integration-build4.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `BUILD_EXIT=0`, `EXIT=0`.
- `dotnet test -c Release --no-build` → `/tmp/datacluster-stage11-checks/t9-integration4.log`: `Passed! - Failed: 0, Passed: 28, Skipped: 0, Total: 28`, `EXIT=0` (3 m 51 s).
  Все 8 новых сценариев: `Links_JoinCreatesTargetsAndSyncProbeReportsOk`, `Deny_IsolatesNodeAndRevokesDenylist`, `AddNode_GrowsCompositionAndEndpoints`, `RemoveNode_ShrinksCompositionAndCleansKeys`, `ScalingGuards_LastNode409AndMaxNine409`, `Rotation_ReissuesCredentialsAndRollingRecreates`, `SyncProbe_PeriodicAndOnDemandAndFailureDiagnostic`, `Api_ValidationAndCnIsolation`.
- Статика `/tmp/datacluster-stage11-checks/t9-cleanup4.log`: `git diff --check` → `DIFFCHECK_EXIT=0`; `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/` → пусто (`SKIP_GREP_EXIT=1`); `grep -rn --include='*.cs' 'DllImport\|LibraryImport' src/` → пусто (`PINVOKE_GREP_EXIT=1`); env `S3WORKER_THRESHOLDS__SYNCINTERVALSEC=2`, `S3WORKER_THRESHOLDS__SYNCMAXPAGES=20` на месте.

## 3 diff зачистки и телеметрия (прогон 4)
- Снимки: `/tmp/datacluster-stage11-checks/t9-before4-{ps,vol,net}.txt`, `t9-after4-{ps,vol,net}.txt`; лог `/tmp/datacluster-stage11-checks/t9-cleanup4.log`.
- `docker network ls -q`: diff пустой (`NET_DIFF_EXIT=0`, 3 системные сети `bridge`/`host`/`none`, ни одной собственной `dc-s3w-it-*`).
- `docker ps -aq`: diff показывает только замену чужих контейнеров без метки `datacluster.test.run`: `/some-postgres` (`a5f5189edaee` → `6aba6788aadb`, пересоздан внешним процессом во время прогона), `/some-redis` (`eec9b371e6a2`) без изменений. Собственных контейнеров не осталось.
- `docker volume ls -q`: diff показывает только замену анонимного тома чужого `/some-postgres` (`0de08db...` → `7afb7ae...`); `pgw-panel-secrets` без изменений. Собственных томов `s3w-it*` не осталось.
- Чужие объекты не трогались; ассерт имён в харнессе (`IsOwnContainerName`/`IsOwnVolumeName`) гарантирует own-only удаление.
- Телеметрия: 29 новых каталогов `/tmp/datacluster-s3worker-it-<RunTag>/` с `owned-inventory.txt`, логами/инспектом контейнеров, томов и сети и `fake-state.txt` (28 сценариев + 2-е окружение в `ScalingGuards`); пер-сценарные `/tmp/datacluster-s3probe-<RunTag>/probe.json` (0600) удалены (`t9-telemetry-final.log`, `LEFTOVER=NONE`). Общий publish зонда `/tmp/datacluster-s3probe-build/publish/S3Probe.dll` сохранён.

## «Не проверено»
- Финальные гейты этапа 11 (Release-сборка всей solution, 8 юнит-серий, `E2ePrepare` в рамках Task 10, интеграционные серии `AdminPanel`/`EtcdNode` и повторная `S3Worker` в Task 10) — вне объёма Task 9.
- Стабильность при параллельных чужих пересозданиях docker-объектов (`/some-postgres`): собственные 3 diff зачистки при этом пустые, но полные 3 пустых diff без внешних изменений фиксируются в Task 10.
