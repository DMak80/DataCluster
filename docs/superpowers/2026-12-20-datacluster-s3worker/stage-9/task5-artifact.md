# Артефакт Task 5 этапа 9: Надзор инстансов (C), тик реконсиляции, `/healthz` и `/metrics`

**Роль:** ROLE_TASK_IMPLEMENTER.md
**Worktree / ветка:** `.worktrees/feat-s3worker-stage-9`, `feat-s3worker-stage-9`, база `8e895f9`
**План:** `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` §4, Task 5 (строки 254–265)

## План работы

- [x] Шаг 1 (красная фаза): 10 юнитов в `NodeSupervisorTests.cs`, сборка → FAIL (`CS0246`/`CS0103`)
- [x] Шаг 2 (реализация): `NodeSupervisor.cs`, `ReconcileLoop.cs`, точечные правки `Program.cs`, `HealthState.cs`, `WorkerMetrics.cs`, `WorkerLoopsHostedService.cs`
- [x] Шаг 3 (зелёная фаза): отдельные сборка и отфильтрованная серия, статика `docker-hosts`

## Ход выполнения

### Шаг 1 — красная фаза

Создан `src/tests/DataCluster.S3Worker.UnitTests/NodeSupervisorTests.cs` с 10 юнитами (`Supervise_*` × 9 и `Reconcile_BranchClassificationByConfigState`), локальными фейками docker-хоста/health-грани/секретов и ригом на базе `Stage4SettingsStore` (общие фейки Tasks 2–4 не менялись).

Сборка (в фоне, `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache`, `-p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD) -p:NuGetAudit=false`, полный вывод в `/tmp/datacluster-stage9-checks/t5-red-build.log`) → `EXIT=1`, `error CS0246: The type or namespace name 'NodeSupervisor' could not be found`, `0 Warning(s), 1 Error(s)`. `dotnet test --no-build` не запускался (артефакт не собран). Обход NuGet — только env-префиксом в `/tmp` по `AGENTS.build.md`; бюджеты и таймауты не менялись.

### Шаг 2 — реализация

Созданы 2 файла и точечно обновлены 4 файла `DataCluster.S3Worker.App`:

- `src/DataCluster.S3Worker.Core/NodeSupervisor.cs`: `RunAsync(cluster, cached?, ct)` — опросный кэш домена, лестница восстановления адреса (portalloc → inspect → ошибка тика) до деструктивных действий, положительный docker-факт (отсутствие/не-`Running`) и расхождение `NanoCpus`/`MemoryBytes` с `resources` → `state=PROVISIONING` до docker-мутации и **одно пересоздание за тик** на фиксированном `placed_on` с сохранением volume; «слепая» инспекция и отказ health-пробы — ошибка тика без пересозданий; трек молчания `first_seen` в journal `op=supervise` и `state=UNREACHABLE` по `NodeDeadSec=90` без деструктива; переход `PROVISIONING`/`UNREACHABLE` → `RUNNING` по зрячей health-пробе; сбор `usage` с гейтом `HealthIntervalSec=15` по `/admin/storage` (ошибка грани — warning); отсутствие/битость `secrets` — journal `secrets-deferred` без значений и без тихой перегенерации, пересоздание отложено; нетронутые состояния `TO_REMOVE`/`REMOVING`/`NOT_INITIALIZED`, чужой `PROVISIONING` не пересоздаётся. Счётчики фаз доступны через `PhaseCounts`/`DrainPhaseCounts`.
- `src/DataCluster.S3Worker.App/ReconcileLoop.cs`: `TickAsync(ct)` — тик 5 с, один опросный кэш `ReadDomainAsync` без watch, классификация `config.state` (`NOT_INITIALIZED` → A, `TO_REMOVE` → B, битый/отсутствующий `config` → пропуск с логом, иначе Active → C), владение клэймом `<C>` на всём протяжении Active-мутации с живой сверкой (cancellation-гвард) и явным отзывом, ping docker-хостов, `ReconcileLoop.Create` связывает реальные процессы A/B/C.
- `HealthState.cs`: сохранены 4 существующие секции, добавлены `docker-hosts` (per-host ping) и `claims` (активные/потерянные); `WorkerMetrics.cs`: добавлены `s3worker_reconcile_ticks_total`, `s3worker_reconcile_errors_total`, `s3worker_reconcile_branches_total`, `s3worker_reconcile_claims_total`, `s3worker_reconcile_phases_total` с нормализацией меток; `WorkerLoopsHostedService.cs`: тик реконсиляции запускается после координационного тика; `Program.cs`: регистрация всех процессов, швов и `ReconcileLoop` (без правки `/healthz`, `/metrics`, `/api/config`).

Контракты для Tasks 6–7: `new NodeSupervisor(repository, claims, gateway, portAlloc, secretsProvider, thresholds, workerInstance, time?, usageHttpClient?, recreateBudget?)`, `new ReconcileLoop(...)` / `ReconcileLoop.Create(...)`, `NodeSupervisor.Op = "supervise"`.

### Шаг 3 — зелёная фаза и проверки

- Сборка (отдельная команда, `-p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD)`, полный вывод в `/tmp/datacluster-stage9-checks/t5-green-build.log`): `EXIT=0`, `0 Warning(s), 0 Error(s)`.
- Отфильтрованная серия (`dotnet test ... --no-build` без параметра, `--filter "FullyQualifiedName~NodeSupervisorTests"`, `/tmp/datacluster-stage9-checks/t5-green-test.log`): `EXIT=0`, `Failed: 0, Passed: 10, Skipped: 0, Total: 10`.
- Контрольный полный прогон того же проекта без `--filter` (`/tmp/datacluster-stage9-checks/t5-full-test.log`): `EXIT=0`, `Failed: 0, Passed: 78, Skipped: 0, Total: 78` (68 после Task 4 + 10 Task 5).
- Статика (`/tmp/datacluster-stage9-checks/t5-static.log`): `grep -c 'docker-hosts' src/DataCluster.S3Worker.App/HealthState.cs` → `1`; `grep -c 's3worker_reconcile' src/DataCluster.S3Worker.App/WorkerMetrics.cs` → `11`; `[Fact]` в `NodeSupervisorTests.cs` → `10`; `git diff --check` → `EXIT=0`; прямой etcd-клиент, P/Invoke, Skip в `S3Worker.Core`/`App`/юнит-тестах → пусто (`EXIT=1`); `git status --porcelain` — только файлы Tasks 1–5/8 и папка `stage-9/`.

## Итог и непроверенное

**Итог:** Task 5 выполнена целиком: надзор C (`NodeSupervisor`), тик реконсиляции (`ReconcileLoop`), честные секции `docker-hosts`/`claims` в `/healthz` и счётчики `s3worker_reconcile_*` в `/metrics` реализованы; 10 юнитов зелёные, сборка без предупреждений, полная серия `DataCluster.S3Worker.UnitTests` = 78. Инвариант «одно пересоздание за тик», положительный docker-факт, «слепая» инспекция без пересозданий, трек молчания `first_seen`, гейт `usage`, лестница восстановления адреса и диагностика `secrets-deferred` без тихой перегенерации соблюдены. Канон `arch/`, `spec.md`, `plan.md`, Tasks 1–4/8, `Shared.*`, `EtcdNode`, `AdminPanel`, `StartupPanel`, `deploy/**`, `docker/**`, `frontend/**` не менялись. Обход NuGet — только env-префиксом `NUGET_HTTP_CACHE_PATH` в `/tmp` и `-p:NuGetAudit=false` по `AGENTS.build.md`; бюджеты и таймауты не менялись.

**Не проверено (вне скоупа Task 5):** прикладные маршруты `POST /api/s3/clusters`, `DELETE /api/s3/clusters/{c}`, `POST /api/seed/demo` и `SeedDemo` (Task 6), живые Docker-сценарии и финальные гейты этапа 9, включая реальный `GET /admin/storage` образа `owns3:dev` и регрессию stage-8 интеграций `/healthz` (Task 7).

## Правки по ревью Task 5 (`review-task5.md`, N1–N4)

- **N1 (Критично, реконструкция portalloc из inspect):** в `NodeSupervisor.RecoverAddressAsync` ветка inspect теперь закрепляет запись через глобальный клэйм `/s3worker/locks/portalloc` (`AcquireKeyAsync` → повторная сверка владения `VerifyKeyAsync` перед записью → `ReleaseKeyAsync` в `finally`), читает текущий `/s3worker/portalloc/<C>` и сливает с ним по put-if-absent, сохраняя закрепления остальных инстансов; перед любым portalloc-мутацией добавлена живая сверка кластерного клэйма `<C>`. В `Supervise_AddressRecoveryLadder` проверен 2-инстантный кластер с повреждённой записью `e1` и валидной `e2`: обе записи сохраняются, глобальная блокировка отпускается.
- **N2 (Средняя, cancellation-гuard при отказе `VerifyAsync`):** в `ReconcileLoop.TickAsync` условие заменено на `if (!owned.IsSuccess || !owned.Value)`; `claimsLost++`, `metrics?.ReconcileClaim("error"|"lost")`, предупреждение и `continue` до Active-ветки (с сохранением `ReleaseAsync` в `finally`), счётчик `claimsActive` увеличивается только после успешной сверки. В `Reconcile_BranchClassificationByConfigState` добавлена проверка отказа `VerifyAsync`: ветка `Supervise` не вызывается, секция `claims` = `Degraded`, метрика `result="error"` = 1.
- **N3 (Средняя, стационарный трек `first_seen`):** трек молчания сохраняется в `last_error` журнала `op=supervise` как конверт `{"track":{<I>:<first_seen>},"warning":"..."}` при **любой** фазе тика; `updated_unix` журнала = `min(first_seen)` пока трек непуст; `ReadSilenceTrackAsync` читает трек независимо от `phase`, успешная health-проба снимает запись инстанса. Через `JournalAsync(..., track, ct)` проходят все записи надзора (включая `recreating-*`, `usage-unavailable`, `blind-inspect`, `secrets-deferred`, `address-recovery-failed`). В `Supervise_SilenceMarksUnreachableNoDestructive` добавлен 2-инстантный сценарий: `e1` молчит >90 с, `e2` выдаёт `usage-unavailable` каждый тик — `first_seen` не сбрасывается, `e1` переходит в `UNREACHABLE`.
- **N4 (Низкая, строгая граница `NodeDeadSec`):** в `NodeSupervisor` порог изменён с `>=` на `>`; в `Supervise_SilenceMarksUnreachableNoDestructive` добавлена граничная проверка ровно 90 с (ещё `RUNNING`) и 91 с (`UNREACHABLE`).

Счётчик `[Fact]` в `NodeSupervisorTests.cs` сохранён: 10.

- Сборка после правок (отдельная команда, `-p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD)`, `/tmp/datacluster-stage9-checks/t5-reviewfix-build.log`): `EXIT=0`, `0 Warning(s), 0 Error(s)`.
- Отфильтрованная серия `--no-build` без параметра (`--filter "FullyQualifiedName~NodeSupervisorTests"`, `/tmp/datacluster-stage9-checks/t5-reviewfix-test.log`): `EXIT=0`, `Failed: 0, Passed: 10, Skipped: 0, Total: 10`.
- Полная серия `DataCluster.S3Worker.UnitTests` (`--no-build`, `/tmp/datacluster-stage9-checks/t5-reviewfix-full-test.log`): `EXIT=0`, `Failed: 0, Passed: 78, Skipped: 0, Total: 78`.
- Статика (`/tmp/datacluster-stage9-checks/t5-reviewfix-static.log`): `git diff --check` → `EXIT=0`; `[Fact]` в `NodeSupervisorTests.cs` → `10`; `docker-hosts` в `HealthState.cs` → `1`; прямой etcd-клиент, P/Invoke, Skip → пусто (`EXIT=1`). `git status --porcelain` — только файлы Tasks 1–5/8 и папка `stage-9/`, `arch/`, `spec.md`, `plan.md` и чужие файлы после ревью не менялись.
