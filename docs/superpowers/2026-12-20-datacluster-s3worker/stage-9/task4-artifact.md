# Артефакт Task 4 этапа 9: Provisioning (P0–P5), Deprovisioning (X0–X3) и швы этапов 10–11

**Роль:** ROLE_TASK_IMPLEMENTER.md
**Worktree / ветка:** `.worktrees/feat-s3worker-stage-9`, `feat-s3worker-stage-9`, база `8e895f9`
**План:** `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` §4, Task 4

## План работы

- [x] Шаг 1 (красная фаза): 14 юнитов в `ProvisioningProcessTests.cs` / `DeprovisioningProcessTests.cs`, сборка → FAIL (CS0246/CS0103)
- [x] Шаг 2 (реализация): `Stage9DeferredProviders.cs`, `ProvisioningProcess.cs`, `DeprovisioningProcess.cs`
- [x] Шаг 3 (зелёная фаза): отдельные сборка и отфильтрованная серия, `git diff --check`

## Ход выполнения

### Шаг 1 — красная фаза

Созданы 2 файла с 14 юнитами (11 в `ProvisioningProcessTests.cs`, 3 в `DeprovisioningProcessTests.cs`) и общий фейк канала 3 `Stage4SettingsStore` с `mod_revision`/`version`, хуками гонок и журналом удалений.

Сборка (в фоне, полный вывод в `/tmp/datacluster-stage9-checks/t4-red-build.log`):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD) -p:NuGetAudit=false`
→ `EXIT=1`, 5 ошибок `CS0246` о неопределённых `BaseInstanceEnvComposer`, `DeferredSecretsProvider`, `DeferredBucketProvisioner`, `DeferredMeshGovernor`, `ProvisioningProcess`. `dotnet test --no-build` не запускался (артефакт не собран). Обход NuGet — только env-префиксом в `/tmp` по `AGENTS.build.md`; код и бюджеты не менялись.

### Шаг 2 — реализация

Созданы 3 файла в `src/DataCluster.S3Worker.Core/`:

- `Stage9DeferredProviders.cs`: `DeferredSecretsProvider` (`EnsureAsync`/`TryReadAsync` → `Success(null)` + journal `secrets-deferred` без значений, ключ `secrets` не пишется), `BaseInstanceEnvComposer` (`OWNS3_DATA_DIR=/data`, `OWNS3_REPLICATION_ADVERTISED_ENDPOINT=http://<dns>:9000`), `DeferredBucketProvisioner` (journal `buckets-deferred`), `DeferredMeshGovernor` (journal `mesh-deferred`).
- `ProvisioningProcess.cs`: `RunAsync(cluster, ct)` — P0 (клэйм, journal `started`, снапшот «до», перечитка config, `TO_REMOVE` → `aborted-state-changed` с живым клэймом) → P1 (placement/`placed_on`, `PortAlloc.EnsureAsync` под `/s3worker/locks/portalloc`, гвард спец-пары `S3W_ETCD_BACKUP_*` → `invalid-secrets`, journal `planned`) → P2 (`secretsProvider.EnsureAsync`, `state=PROVISIONING` до docker-мутации, `EnsureNodeAsync`, re-run по docker-факту) → P2.5 (health-ожидание с бюджетом `NodeBootSec` и сохранением `first_seen` фазы `waiting-nodes` через ретраи P0–P2) → P3/P4 (швы; отказ P4 не отменяет P5) → P5 (RMW `config` по `mod_revision`, `endpoints` только при ≥1 инстансе, journal `done`, явный отзыв клэйма).
- `DeprovisioningProcess.cs`: `RunAsync(cluster, ct)` — X0 (клэйм, journal `started`, снапшот «до», отсутствие config → идемпотентный выход без пересоздания журнала) → X1 (`nodes/<I>/state=REMOVING` до docker-мутаций) → X2 (`ListNodeObjectsAsync` по префиксу `s3w-<C>-` + метке `s3worker=<C>`, `RemoveNodeAsync` на каждом `(host, instance)` с 404 = ок, очистка `/s3worker/portalloc/<C>`) → X3 (journal `done` до удаления, `DeleteAsync` с точными 6 префиксами, явный отзыв клэйма).

Контракты для Tasks 5–6: `new ProvisioningProcess(repository, claims, gateway, placement, portAlloc, secretsProvider, bucketProvisioner, meshGovernor, thresholds, workerInstance, getenv?, time?, delay?)`, `new DeprovisioningProcess(repository, claims, gateway, portAlloc, workerInstance, time?)`; оба возвращают `ValueTask<Result> RunAsync(string cluster, CancellationToken ct)`; waiting-фазы возвращают `Success` (InProgress), отказы и проигрыш гонки — `Failed`; список префиксов X3 доступен как `DeprovisioningProcess.DeletePrefixes(cluster)`.

### Шаг 3 — зелёная фаза и проверки

- Сборка (отдельная команда, `-p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD)`, полный вывод в `/tmp/datacluster-stage9-checks/t4-green-build.log`): `EXIT=0`, `0 Warning(s), 0 Error(s)`.
- Отфильтрованная серия (`dotnet test ... --no-build` без параметра, `--filter "FullyQualifiedName~ProvisioningProcessTests|FullyQualifiedName~DeprovisioningProcessTests"`, `/tmp/datacluster-stage9-checks/t4-green-test.log`): `EXIT=0`, `Failed: 0, Passed: 14, Skipped: 0, Total: 14`.
- Контрольный полный прогон того же проекта без `--filter` (`/tmp/datacluster-stage9-checks/t4-full-test.log`): `EXIT=0`, `Failed: 0, Passed: 68, Skipped: 0, Total: 68` (54 после Task 3 + 14 Task 4).
- Статика (`/tmp/datacluster-stage9-checks/t4-static.log`): `git diff --check` → `EXIT=0`; `Shared.Etcd|IEtcdGateway|/v3/kv/`, `DllImport|LibraryImport`, `Skip|[Skip]|[Ignore]` в `S3Worker.Core`/`App`/юнит-тестах → пусто (`EXIT=1`); `[Fact]` 11 + 3 = 14; `git status --porcelain` — только файлы Tasks 1–4/8 и папка `stage-9/`.

## Итог и непроверенное

**Итог:** Task 4 выполнена целиком: P0–P5, X0–X3 и отложенные провайдеры швов этапов 10–11 реализованы, 14 юнитов зелёные, сборка без предупреждений, канон `arch/`, `spec.md`, `plan.md`, Tasks 1–3/8, `Shared.*` и `Program.cs` не менялись. Обход NuGet — только env-префиксом `NUGET_HTTP_CACHE_PATH` в `/tmp` и `-p:NuGetAudit=false` по `AGENTS.build.md`; бюджеты и таймауты не менялись.

**Не проверено (вне скоупа Task 4):** регистрация процессов в `Program.cs` и запуск `ReconcileLoop` (Task 5), прикладные маршруты и `SeedDemo` (Task 6), живые Docker-сценарии и финальные гейты этапа 9 (Task 7).

## Правки по ревью Task 4 (`review-task4.md`, N1–N3)

- **N1 (Средняя, живая сверка клэйма и потеря владения):** в `ProvisioningProcess.cs` и `DeprovisioningProcess.cs` добавлен `EnsureOwnedAsync` (`_claims.VerifyAsync` с текущим `_time.GetUtcNow()`); при потере владения тик прерывается отказом `cluster claim lost during mutation` без записи в домен (журнал не перезаписывается, чтобы не мешать новому владельцу). Сверка выполняется перед критическими мутациями: в A — перед записью `placed_on`, `PortAlloc.EnsureAsync`, каждым `nodes/<I>/state=PROVISIONING` + `EnsureNodeAsync`, `endpoints` и RMW `config`; в B — перед `REMOVING`, каждым `RemoveNodeAsync`, очисткой portalloc, journal `done` и `DeleteAsync`. Покрытие добавлено внутрь существующих 14 `[Fact]`: потеря клэйма между P1/P2 (`P2_StateProvisioningWrittenBeforeDocker`), перед P5 (`P5_ReleasesClaimExplicitly`), между X1/X2 (`X1_RemovingMarkersBeforeDocker`) и между X2/X3 (`X3_ExactPrefixesDeletedAndIdempotent`) через `Stage4Rig.StealClaim`.
- **N2 (Низкая, `secrets-deferred` и `first_seen`):** `DeferredSecretsProvider` получил необязательный `SettingsRepository` и не пишет `secrets-deferred`, если фаза журнала уже `waiting-nodes`; вызов `_secretsProvider.EnsureAsync` в `ProvisioningProcess` обёрнут в `try/finally` с восстановлением `waiting-nodes` и исходного `updated_unix` (`first_seen`). Проверено в `P25_WaitingNodesBudgetNodeBootSec` (включая отказ шва P2 на ретрае).
- **N3 (Низкая, 404 при повторном сносе):** в `DeprovisioningProcessTests.cs` добавлены локальные `NotFoundTolerantDockerEngine`/`NotFoundTolerantFactory` (эмуляция 404-толерантности `DockerEngine.cs:299-322,447-455`; фейк Task 3 не менялся). Внутри `X2_DockerBeforeEtcdAndPrefixLabelOnly` проверены двойной `RemoveNodeAsync` на одном `(host, instance)` и повторный X2 с устаревшим листингом docker-объектов — оба `IsSuccess`, 404 зафиксированы счётчиком.

**Счётчики сохранены:** 14 `[Fact]` Task 4 (11 + 3), полная серия `DataCluster.S3Worker.UnitTests` = 68, план этапа 9 — 86. Проверки после правок (отдельные команды, полный вывод в `/tmp/datacluster-stage9-checks/t4-review-*.log`): сборка `EXIT=0`, `0 Warning(s), 0 Error(s)`; отфильтрованная серия `Failed: 0, Passed: 14, Skipped: 0, Total: 14`; полная серия `Failed: 0, Passed: 68, Skipped: 0, Total: 68`; `git diff --check` → `EXIT=0`; прямой etcd-клиент, P/Invoke, Skip → пусто (`EXIT=1`). `arch/`, `spec.md`, `plan.md`, Tasks 1–3/8, `Shared.*`, `Program.cs` не менялись.
