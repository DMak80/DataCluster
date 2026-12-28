# Артефакт Task 6 этапа 9: Прикладной API создания/удаления кластера и `POST /api/seed/demo`

**Роль:** ROLE_TASK_IMPLEMENTER.md
**Worktree / ветка:** `.worktrees/feat-s3worker-stage-9`, `feat-s3worker-stage-9`, база `8e895f9`
**План:** `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` §4, Task 6 (строки 267–291)

## План работы

- [x] Шаг 1 (красная фаза): 8 юнитов в `ClusterApiRoutesTests.cs` и `SeedDemoTests.cs`, сборка → FAIL (`CS0246`/`CS0103`)
- [x] Шаг 2 (реализация): `ClusterApiRoutes.cs`, `SeedDemo.cs`, подключение маршрутов в `Program.cs`
- [x] Шаг 3 (зелёная фаза): отдельные сборка и отфильтрованная серия, статика `EnableSeedEndpoint`

## Ход выполнения

### Шаг 1 — красная фаза

Созданы 2 файла тестов: `src/tests/DataCluster.S3Worker.UnitTests/ClusterApiRoutesTests.cs` (7 юнитов: `Create_ValidCluster_WritesAtomicBatch`, `Create_InvalidNameOrPlatform_400`, `Create_10Instances_400`, `Create_ExistingConfigOrEtcdBackupCollision_409`, `Create_HalfSpecialPair_422`, `Create_Channel3Unavailable_503`, `Delete_AlreadyToRemove_204`) и `src/tests/DataCluster.S3Worker.UnitTests/SeedDemoTests.cs` (1 юнит: `SeedDemo_DisabledByDefault_404`). Фейк канала 3 переиспользует `Stage4SettingsStore` из Tasks 3–5 без правок существующих тестов.

Сборка (в фоне, `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache`, `-p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD) -p:NuGetAudit=false`, полный вывод в `/tmp/datacluster-stage9-checks/t6-red-build.log`) → `EXIT=1`, `error CS0103: The name 'ClusterApiRoutes' does not exist in the current context`, `error CS0103: The name 'SeedDemo' does not exist in the current context`, `0 Warning(s), 27 Error(s)`. `dotnet test --no-build` не запускался (артефакт Task 6 не собран). Обход NuGet — только env-префиксом в `/tmp` по `AGENTS.build.md`; бюджеты и таймауты не менялись.

### Шаг 2 — реализация

Созданы 2 файла и точечно обновлён `Program.cs`:

- `src/DataCluster.S3Worker.Core/SeedDemo.cs`: `CreateClusterAsync` — общий путь заявки создания (`ReadConfigsAsync` → `DomainValidation.ValidateCreate` с `Version` и коллизией `etcd_backup=true` → одна атомарная батч-запись `config` и `instances × {placement, resources, state=NOT_INITIALIZED}`; 0 инстансов — только `config`; отказ канала 3 → 503); `RunAsync` — идемпотентный сид демо-кластера (`demo`, 2 инстанса `east1`/`east2` на `docker_host="local"`) тем же путём (201/200, при отказе канала 3 → `null` → 503).
- `src/DataCluster.S3Worker.App/ClusterApiRoutes.cs`: `ApiResponse` (`StatusCode`/`Body`/`ToResult`), `CreateAsync`, `DeleteAsync` (RMW `config.state="TO_REMOVE"` по `mod_revision` с повторной сверкой перед записью: 404 нет кластера, 204 уже `TO_REMOVE`, иначе 202, отказ канала 3 и проигрыш гонки → 503), `SeedDemoAsync` (флаг `S3Worker:Api:EnableSeedEndpoint`, выключен → 404).
- `src/DataCluster.S3Worker.App/Program.cs`: подключены `POST /api/s3/clusters` (спец-пара из `S3WorkerOptions`), `DELETE /api/s3/clusters/{c}`, `POST /api/seed/demo` (проверка флага `EnableSeedEndpoint`) до `app.RunAsync()`, после middleware CN `adminpanel`. Операции этапов 10–11 не зарегистрированы и остаются 404 после проверки CN.

### Шаг 3 — зелёная фаза и проверки

- Сборка (отдельная команда, `-p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD)`, полный вывод в `/tmp/datacluster-stage9-checks/t6-green-build.log`): `EXIT=0`, `0 Warning(s), 0 Error(s)`.
- Отфильтрованная серия (`dotnet test ... --no-build` без параметра, `--filter "FullyQualifiedName~ClusterApiRoutesTests|FullyQualifiedName~SeedDemoTests"`, `/tmp/datacluster-stage9-checks/t6-green-test.log`): `EXIT=0`, `Failed: 0, Passed: 8, Skipped: 0, Total: 8`.
- При первом прогоне 1 тест (`Create_ValidCluster_WritesAtomicBatch`) упал на ожидании сырой строки `NOT_INITIALIZED` вместо канонической JSON-строки `"NOT_INITIALIZED"` в `nodes/<I>/state`; исправлена проверка теста (`DomainValidation.TryParseString`), после отдельной пересборки и повторного прогона — 8/8 зелёные. Код задачи не менялся.
- Контрольный полный прогон проекта без `--filter` (`/tmp/datacluster-stage9-checks/t6-full-test.log`): `EXIT=0`, `Failed: 0, Passed: 86, Skipped: 0, Total: 86` (78 после Task 5 + 8 Task 6).
- Статика (`/tmp/datacluster-stage9-checks/t6-static.log`): `grep -c 'EnableSeedEndpoint' src/DataCluster.S3Worker.App/Program.cs` → `1`; `[Fact]` в двух файлах тестов → `7` + `1` = `8`; `git diff --check` → `EXIT=0`; прямой etcd-клиент, `Shared.Etcd`, `IEtcdGateway`, `/v3/kv/`, P/Invoke, Skip в коде/тестах этапа 9 → пусто (`EXIT=1`); `git status --porcelain` — только файлы Tasks 1–5/6/8 и папка `stage-9/`.

## Итог и непроверенное

**Итог:** Task 6 выполнена целиком: `POST /api/s3/clusters` (201/400/409/422/503), `DELETE /api/s3/clusters/{c}` (202/204/404/503) и `POST /api/seed/demo` (201/200/404, по умолчанию выключен) подключены до `app.RunAsync()` за middleware CN `adminpanel`; операции этапов 10–11 не зарегистрированы и остаются 404 после проверки CN. Заявка создания пишет `config` и `instances × {placement, resources, state=NOT_INITIALIZED}` одной атомарной батч-операцией канала 3, удаление — RMW `config.state=TO_REMOVE` по `mod_revision`, сид идемпотентен и использует тот же путь создания. 8 юнитов зелёные, сборка без предупреждений, полная серия `DataCluster.S3Worker.UnitTests` = 86. Канон `arch/`, `spec.md`, `plan.md`, Tasks 1–5/8, `Shared.*`, `EtcdNode`, `AdminPanel`, `StartupPanel`, `deploy/**`, `docker/**`, `frontend/**` не менялись. Обход NuGet — только env-префиксом `NUGET_HTTP_CACHE_PATH` в `/tmp` и `-p:NuGetAudit=false` по `AGENTS.build.md`; бюджеты и таймауты не менялись.

**Не проверено (вне скоупа Task 6):** живые Docker-сценарии с реальным EtcdNode/mTLS и проверкой кодов 401/403/404 для операций этапов 10–11, а также финальные гейты этапа 9 (Task 7). Юниты проверяют обработчики и флаг `EnableSeedEndpoint` на фейке канала 3, не поднимая реальный HTTPS-контур `:8080`.

## Правки по ревью Task 6 (`review-task6.md`, N1–N2)

- **N1 (Низкая, артефакт):** удалена заглушка «*(заполняется после запуска)*» и дублирующийся заголовок «### Шаг 3 — зелёная фаза и проверки»; остался единственный заполненный раздел с фактическими результатами и путями логов (`task6-artifact.md`).
- **N2 (NIT, неиспользуемые using):** удалён `using DataCluster.Shared.Core;` из `SeedDemo.cs:1` и `using System.Text;` из `ClusterApiRoutesTests.cs:1`.

Проверки после правок (все команды в фоне, полный вывод в файлы):

- Сборка (`-p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD)`, `/tmp/datacluster-stage9-checks/t6-reviewfix-build.log`): `EXIT=0`, `0 Warning(s), 0 Error(s)`.
- Отфильтрованная серия (`--no-build` без параметра, `--filter "FullyQualifiedName~ClusterApiRoutesTests|FullyQualifiedName~SeedDemoTests"`, `/tmp/datacluster-stage9-checks/t6-reviewfix-test.log`): `EXIT=0`, `Failed: 0, Passed: 8, Skipped: 0, Total: 8`.
- Полная серия `DataCluster.S3Worker.UnitTests` (`--no-build`, `/tmp/datacluster-stage9-checks/t6-reviewfix-full-test.log`): `EXIT=0`, `Failed: 0, Passed: 86, Skipped: 0, Total: 86`.
- Статика (`/tmp/datacluster-stage9-checks/t6-reviewfix-static.log`): `git diff --check` → `EXIT=0`; единственный заголовок Шага 3 без заглушки; `EnableSeedEndpoint` в `Program.cs` → `1`; удалённые using отсутствуют.

`arch/`, `spec.md`, `plan.md`, бюджеты и чужие файлы не менялись. Не проверено: живой HTTPS/mTLS-контур и Docker-сценарии (Task 7).
