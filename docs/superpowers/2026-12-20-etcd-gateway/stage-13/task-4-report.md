# Этап 13, часть 3, задача 4 — отчёт: финальные гейты §11, сверка приёмки панели

- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **База:** HEAD `697f497` (задачи 0, 5, 6, 1, 3, 2 этапа 13 приняты ревью и закоммичены)
- **Скоуп:** только отчёт; код/канон/план/ревью не менять, budgets/P-Invoke/NuGet не трогать, коммиты не делать. Итоговые зелёные повторы и точечная правка тестового рига (`StopRepairLiveTests.cs`, `SingleLeaderTests.cs`) по решению лида вынесены в [`part-3-gate-fix-report.md`](part-3-gate-fix-report.md); счётчики ниже обновлены до итоговых
- **Env-префикс при каждой команде (не `export`):**
  `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`
- **Режим запуска:** все команды только в фоне (`run_in_background: true`), job id фиксируется, `job_output` `wait` ≤30 с; полный вывод в `/tmp/datacluster-stage13-checks/final/` через `cmd > лог 2>&1; echo EXIT=$? >> лог`, без обрезки; сборка и тесты двумя отдельными командами, тесты только `--no-build`, тяжёлые прогоны по очереди

## Чек-лист шагов

- [x] 1. Базлайн docker/портов (`precheck-*`), границы/гигиена, grep-гейты §3.2 п.1–п.2
- [x] 2. Release-сборка `src/DataCluster.slnx` — 0 warning / 0 error, `EXIT=0`
- [x] 3. Семь юнит-серий `--no-build`: 128/549/70/89/28/160/154 = 1178, 0/0, `EXIT=0` (StartupPanel повторен последовательно: 154/0/0)
- [x] 4. Интеграционные серии `--no-build`: AdminPanel 12/0/0; EtcdNode **96/0/0** (после точечной правки рига, см. [`part-3-gate-fix-report.md`](part-3-gate-fix-report.md)); телеметрия до удаления и own-only зачистка после каждой
- [x] 5. Сверка уже принятой приёмки панели (13/13 `Ok`), `E2ePrepare` (3 образа), живых тестов частей 1–2 (повторно не запускались)
- [x] 6. Финальная телеметрия/зачистка, секреты/PEM, `/tmp`-обходы и непроверенное

## 1. Предусловия/базлайн docker и границы диффа

- Базлайн (фон, job `bash-c45aa9c1736d41e2`, полный лог `/tmp/datacluster-stage13-checks/final/precheck-docker.log`, `EXIT=0`): HEAD `697f497024ecaa83a3918e265d7df39c4e99b4f7`; docker — **0 контейнеров**, **3 сети** (`bridge/host/none`), **243 тома** (включая чужой `pgw-panel-secrets`, не трогать); `lsof -nP -iTCP:5080 -iTCP:7080` пусто (`LSOF_EXIT=1`); `/tmp/datacluster-stage13-checks/docker-config/cli-plugins -> ~/.docker/cli-plugins` на месте.
- Образы свежие после `df24736` (`part-2-gates-report.md` §3, `IMG_EXIT=0`): `datacluster/etcdnode:dev` = `sha256:fabb11e3…`, `2026-12-25T15:45:31Z`; `datacluster/startup-panel:dev` = `sha256:7ab8477c…`, `2026-12-25T15:45:41Z`; `datacluster/adminpanel:dev` = `sha256:3b4ff36f…`, `2026-12-25T15:46:28Z`.
- Границы/гигиена (фон, job `bash-ce7fd80e42a94dea`, полный лог `/tmp/datacluster-stage13-checks/final/gate-boundaries.log`, `EXIT=0`):

| Гейт | Команда | Факт / EXIT |
|---|---|---|
| G1 | `git diff --name-status 4c3bdb6 -- arch/ src/ frontend/ deploy/ docker/` | **131 путь (123 M + 8 A, 0 D)** — полный список `/tmp/datacluster-stage13-checks/final/final-paths-4c3bdb6.txt` |
| G2 | `git diff --name-status df24736 -- arch/ src/ frontend/ deploy/ docker/` | **ровно 2 пути**: M `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs`, A `src/tests/DataCluster.EtcdNode.IntegrationTests/Supervision/StopRepairLiveTests.cs` (`final-paths-df24736.txt`) |
| G3 | `git diff --name-status 6a2323a df24736 -- arch/ src/ frontend/ deploy/ docker/` | **только 4 A-файла тестов** частей 1–2: `LiveEtcdNodeFixture.cs`, `LiveEtcdNodeIntegrationTests.cs`, `BootstrapPasswordLiveTests.cs`, `BootstrapSeedEnvironment.cs` (`final-paths-6a2323a-df24736.txt`); production/канон/`deploy/`/`docker/` не менялись с приёмки панели |
| G4 | Состав 131 пути по областям | `arch/` 21 M, `deploy/` 3 M, `docker/` 1 M, `frontend/` 0, `src/` 106 (34 M + 1 A production, 46 M + 2 A unit, 19 M + 5 A integration) |
| G5 | `git diff --diff-filter=D --name-only 4c3bdb6 -- arch src deploy docker frontend` | пусто, `G5_EXIT=0` |
| G6 | `git diff --check` | пусто, `G6_EXIT=0` |
| G7 | `git status --short --untracked-files=all -- docs/superpowers/.../stage-13` | только ожидаемые untracked `part3-plan-revision.md`, `plan-3.md`, `review-3.md` и настоящий `task-4-report.md`; `git diff` по untracked-документам не применялся |
| G8 | Старых `plan.md` / `part-1/plan.md` в каталоге | нет (`G8_EXIT=1`) |
| G9 | `Directory.Packages.props` | status/diff пусты, `G9_EXIT=0` |

- **Отклонение от плана (зафиксировано ревьюером задачи 2, отзыв `stage13-part3-task2-review`):** план §3.2 п.1 и §4.1 ожидает **132 пути (124 M + 8 A)** от `4c3bdb6`; фактический вывод — **131 путь (123 M + 8 A, 0 D)**. Причина: `EtcdNodeLiveLeaderEnvironment.cs` уже учтён в базе 130 (`/tmp/datacluster-stage13-checks/part2-gate-paths-total.txt:79` = `M src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs`), в плане посчитан дважды (добавлен и в базу, и в задачу 2). От `df24736` — ровно 2 пути, состав задач 2 подтверждён.

## 2. Grep-гейты §3.2 п.2

Все `grep -rnI` по дереву — с `--exclude-dir=bin/obj/.git/.idea/node_modules`; один фон job `bash-e700a784eb0e4c5b`, полный лог `/tmp/datacluster-stage13-checks/final/gate-grep-all.log`, `EXIT=0`. Переменная `NEW` = `src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/*.cs`, `src/tests/DataCluster.EtcdNode.IntegrationTests/Supervision/*.cs`, `src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNode*.cs`.

| Гейт | Ожидание | Факт / EXIT |
|---|---|---|
| `git diff df24736 -- src \| grep -nE '^\+.*(TODO\|FIXME)'` | пусто | пусто, `G1_EXIT=1` |
| `Skip` в `src/tests/` | пусто | пусто, `G2_EXIT=1` |
| Старый контракт имён (`newK\|oldK\|NextNumber\|...`) | пусто | пусто, `G3_EXIT=1` |
| `append-only\|никогда не удаляется\|история ВСЕХ\|...` | пусто | пусто, `G4_EXIT=1` |
| `ListRunningNodeIdsAsync\|RemoveNodeAsync(fullName, removeVolume: true` | непусто | 8 строк production (`EtcdNodeDriver.cs`, `MembershipProcess.cs`, `NodeSupervisor.cs`, `SettingsAwareEtcdNodeDriver.cs`), `G5_EXIT=0` |
| `DllImport\|LibraryImport` в `src/ --include='*.cs'` | пусто | пусто, `G6_EXIT=1` |
| `Thread.Sleep` по `NEW` | пусто | пусто, `G7_EXIT=1` |
| `EtcdTestPassword\|TestPassword\|PanelPassword` по `NEW` | только объявления/использования в тестах, без логирования | подтверждено, `G8_EXIT=0`; значения паролей в отчёт не переносятся |
| `ADMINPANEL_ETCD__ENDPOINTS` в `LiveEtcdNode*.cs` | пусто | пусто, `G9_EXIT=1` |
| `LogWarning\|LogInformation\|LogError` по `NEW` | пусто | пусто, `G10_EXIT=1` |
| `inspect` (N31) по `NEW` | только `docker [volume] inspect --format` с несекретными полями | подтверждено, `G11_EXIT=0`: `Id`, `State.Running`, `HostConfig.RestartPolicy.Name`, `HostConfig.PortBindings`, `NetworkSettings.Ports`, `Mounts`, `CreatedAt`, `Name`; полный `docker inspect` с `Config.Env` не сохраняется |
| `etcdctl` по `NEW` | пусто | пусто, `G12_EXIT=1` |
| N13 `repair\|Repair` по `arch/etcdnode` | пусто | пусто, `G13_EXIT=1` |
| Старые repair-формулы по `arch/etcdnode` | пусто | пусто, `G14_EXIT=1` |
| `восстановление` в `06-node-supervision.md`, `b-node-supervisor.md` | пусто | пусто, `G15_EXIT=1` |
| Новые формулы (`Полная замена члена\|REMOVING\|CreatedRevision\|etcd-node-<i>-<n>`) | присутствуют, 11 файлов | 56 строк, **11 файлов** (`gate-grep-canon-formulas.log`), `G16_LINES=56`, `G16_FILES=11` |
| Бюджеты в `git diff 4c3bdb6 -- src` | только существующие значения/паттерны | 28 строк: `HttpClient` 1/3/10 с, `Task.Delay(1000/500)`, `TimeSpan.FromSeconds(60)`, `deadline=+30 с`, `TimeoutException` (`G17_EXIT=0`); новых численных бюджетов нет |

## 3. Release-сборка

- Команда (фон, job `bash-86ef89e897a34803`, полный лог `/tmp/datacluster-stage13-checks/final/gate-build-release.log`, `EXIT=0`):
  `<env-префикс> dotnet build src/DataCluster.slnx -c Release --no-restore > /tmp/datacluster-stage13-checks/final/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage13-checks/final/gate-build-release.log`
- Факт (`gate-build-release.log:24–28`): `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`, `Прошло времени 00:00:40.81`, `EXIT=0`. Собраны все проекты решения, включая оба интеграционных (`DataCluster.AdminPanel.IntegrationTests`, `DataCluster.EtcdNode.IntegrationTests`) и `DataCluster.E2ePrepare`.
- `/tmp`-обход: `--no-restore` по сохранённым `obj/project.assets.json` (в задаче 2 и контрольном прогоне части 2 зафиксировано зависание restore на недоступном `api.nuget.org` >3–4 мин); файлы репозитория, версии пакетов, `Directory.Packages.props` и budgets не менялись.

## 4. Семь юнит-серий

Семь отдельных фоновых команд `<env-префикс> dotnet test src/tests/<P>/<P>.csproj -c Release --no-build > /tmp/datacluster-stage13-checks/final/gate-unit-<имя>.log 2>&1; echo EXIT=$? >> ...`; сводка `gate-unit-summary.log` (job `bash-0d369ed4c5144540`, `EXIT=0`).

| Проект | job id | Лог | `Passed!`/`Failed!` | `EXIT` |
|---|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | `bash-7a7eccf00f2f4458` | `gate-unit-shared-etcd.log` | Failed: 0, Passed: 128, Skipped: 0, Total: 128 (1 s) | 0 |
| `DataCluster.EtcdNode.UnitTests` | `bash-57617f11036441d0` | `gate-unit-etcdnode.log` | Failed: 0, Passed: 549, Skipped: 0, Total: 549 (59 s) | 0 |
| `DataCluster.Shared.Core.UnitTests` | `bash-b742cafb2bb44138` | `gate-unit-shared-core.log` | Failed: 0, Passed: 70, Skipped: 0, Total: 70 (8 s) | 0 |
| `DataCluster.Shared.Docker.UnitTests` | `bash-0d28bbf5351446f0` | `gate-unit-shared-docker.log` | Failed: 0, Passed: 89, Skipped: 0, Total: 89 (7 s) | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | `bash-19f633916f8d4b27` | `gate-unit-shared-metrics.log` | Failed: 0, Passed: 28, Skipped: 0, Total: 28 (2 s) | 0 |
| `DataCluster.AdminPanel.UnitTests` | `bash-a15103e972104f30` | `gate-unit-adminpanel.log` | Failed: 0, Passed: 160, Skipped: 0, Total: 160 (17 s) | 0 |
| `DataCluster.StartupPanel.UnitTests` | `bash-404c7ce9d9774615` | `gate-unit-startuppanel.log` | **Failed: 2, Passed: 152, Skipped: 0, Total: 154 (1 m 15 s)** | **1** |
| **Итого** | | | 1176 passed / 2 failed / 0 skipped в первом параллельном прогоне; **1178 passed / 0 failed / 0 skipped** после последовательного повтора | 0 |

**Разбор падения и повтор:** в `gate-unit-startuppanel.log:3–18` упали 2 теста `StartupOrchestratorTests` — `AlreadyRunning_NodeCountMismatch_IsNotAlreadyRunning` (10 s) и `EtcdPassword_UnreachableThenAccepted_RetriesWithinDeadline` (10 s); оба `System.Threading.Tasks.TaskCanceledException` в `WaitFinishedAsync` (`StartupOrchestratorTests.cs:42–48`, фиксированный `CancellationTokenSource(TimeSpan.FromSeconds(10))`), т. е. истёк 10-секундный бюджет ожидания на фоне параллельной нагрузки 7 одновременных `dotnet test` (длительность выросла с 34–40 с до 1 m 15 s). Разбор — [`part-3-gate-failure-analysis.md`](part-3-gate-failure-analysis.md) §«Факты по StartupPanel». **Итоговый зелёный повтор** (job `bash-ffd13498fe064b42`, `/tmp/datacluster-stage13-checks/final-fix-unit-startuppanel.log`): `Passed! - Failed: 0, Passed: 154, Skipped: 0, Total: 154, Duration: 36 s`, `EXIT=0`; все 7 юнит-серий последовательно — **1178/0/0**. Код/бюджеты не менялись.

## 5. Интеграционные серии, телеметрия и зачистка

### 5.1 `DataCluster.AdminPanel.IntegrationTests --no-build`

- Команда (фон, job `bash-79f9eb182bb244f3`, полный лог `/tmp/datacluster-stage13-checks/final/gate-integration-adminpanel.log`, `EXIT=0`):
  `<env-префикс> dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage13-checks/final/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> ...`
- Факт (`gate-integration-adminpanel.log:4`): `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12, Duration: 19 s`, `EXIT=0`. Повторов не было.
- Телеметрия и зачистка (фон, job `bash-86a6bf4e57c54bca`, полный лог `/tmp/datacluster-stage13-checks/final/gate-integration-adminpanel-telemetry.log`, `EXIT=0`): 9 каталогов `/tmp/datacluster-adminpanel-it-dcadm-*` текущего прогона (8 fixture-классов + `LiveEtcdNodeFixture` `1e3f0c2b82a3` с `docker-logs.txt` 143184 B, `docker-inspect-safe.txt` 632 B, `environment.txt` только имена env), у всех `reason.txt=success`; логи/санитизированный inspect сняты до удаления; grep по 9 каталогам и логу прогона на `PRIVATE KEY|BEGIN CERTIFICATE` и тестовые пароли — пусто (`SECRETS_GREP_EXIT=1`). Фикстурная own-only зачистка: `docker ps -a` пусто, 3 сети (`bridge/host/none`), 243 тома (diff с базой пуст, `VOL_DIFF_EXIT=0`), `lsof` 5080/7080 пусто (`LSOF_EXIT=1`). Чужие объекты не тронуты.

### 5.2 `DataCluster.EtcdNode.IntegrationTests --no-build`

- Команда (фон, job `bash-64c8db2e710c4920`, полный лог `/tmp/datacluster-stage13-checks/final/gate-integration-etcdnode.log`, `EXIT=1`):
  `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage13-checks/final/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> ...`
- Первый прогон (`gate-integration-etcdnode.log:16`): `Failed! - Failed: 1, Passed: 95, Skipped: 0, Total: 96, Duration: 7 m 4 s`, `EXIT=1`; упал `SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim` (`Expected converged to be True … N=2 within 3 steps of 30 s`). Причина по логам — дефект порядка уборки в тестовой риге (удаление `/etcd/nodes/` до `MemberRemoveAsync` оставляло «призрачного» voting-члена, блокировавшего 47 `member add` 503 `unhealthy cluster`); разбор — [`part-3-gate-failure-analysis.md`](part-3-gate-failure-analysis.md).
- **Итоговый зелёный повтор после точечной правки 2 тестовых файлов рига** (`StopRepairLiveTests.cs`, `SingleLeaderTests.cs`; отчёт — [`part-3-gate-fix-report.md`](part-3-gate-fix-report.md)): job `bash-a8263e56c1844997`, полный лог `/tmp/datacluster-stage13-checks/final-fix-integration-etcdnode.log`, **`Passed! - Failed: 0, Passed: 96, Skipped: 0, Total: 96, Duration: 5 m 14 s`, `EXIT=0`**.
- **Разбор по телеметрии до удаления** (`gate-integration-etcdnode-failed-fixture.log`, `failed-fixture-log-analysis.log`; каталог `/tmp/datacluster-etcdl-it-a0342a50/`, `node1` 5837 строк, `node2` 20000 строк, `node3` 5874 строки): `node2-a0342a50.log` с `17:48:42Z` по `17:49:37Z` — 47 отказов `member add` (`rejecting member add request; local member has not been connected to all peers, reconfigure breaks active quorum` / `503 unhealthy cluster`), смена лидера term 2 → 3 в `17:49:37Z` после истечения 90-с бюджета. Глубокий разбор ([`part-3-gate-failure-analysis.md`](part-3-gate-failure-analysis.md) §«Корень „призрачного“ пира») установил дефект порядка уборки в риге, а не transient кворума; production/канон не менялись, бюджет/assertions не менялись.
- Онлайн-наблюдение (без признаков зависания): `gate-integration-etcdnode-online1.log` (`17:47:52Z`, `etcdl-a0342a50-net`, 4 контейнера + ryuk), `online2.log` (`17:49:47Z`, `etcdn-svc-d227a66c-net`, 3 контейнера + ryuk), `online3.log` (`17:51:48Z`, `etcdm-907c4422-net`, seed + managed + ryuk).
- Телеметрия 8 каталогов текущего прогона (`gate-integration-etcdnode-cleanup2.log`): `/tmp/datacluster-etcdb-it-ec20b320` (`reason.txt=success`), `/tmp/datacluster-etcdl-it-1c245fa7` (StopRepairLiveTests), `/tmp/datacluster-etcdl-it-a0342a50` (упавший `SingleLeaderTests`), `/tmp/datacluster-etcdm-it-907c4422`, `/tmp/datacluster-etcdm-it-e63b74cf`, `/tmp/datacluster-etcdn-it-2a0a6d96`, `/tmp/datacluster-etcdn-services-d227a66c`, `/tmp/datacluster-etcds-it-0f8d9ff9`; логи сняты до удаления контейнеров.
- **Обнаруженная утечка секретов в артефактах фикстуры и маскирование:** 3 файла `/tmp/datacluster-etcdn-services-d227a66c/etcdn-svc-d227a66c-node{1,2,3}.inspect.json` (полный `docker inspect` с `Config.Env`, записанный штатной фикстурой `EtcdNodeServicesEnvironment`, не менялась задачами 0–6) содержали PEM/тестовые пароли. Файлы перезаписаны маской `[REDACTED: ...]` (`gate-integration-etcdnode-cleanup-final.log`, `REDACT_*_EXIT=0`); повторный grep по всем 8 каталогам и логу прогона — пусто (`SECRETS_FILES_EXIT=1`). Значения секретов/PEM в отчёт не переносятся.
- Зачистка (`gate-integration-etcdnode-cleanup-final.log`, job `bash-4b1d0e63e2f6475e`, `EXIT=0`): фикстуры удалили свои контейнеры/сети; 2 новых анонимных dangling-тома (`847bc795…`, `e8717771…`, `2026-12-25T17:54:11Z`, `com.docker.volume.anonymous`) удалены own-only (`RM_*_EXIT=0`); финально **0 контейнеров, 3 сети (`bridge/host/none`), 243 тома** (diff с базой пуст, `VOL_DIFF_EXIT=0`), `lsof` 5080/7080 пусто (`LSOF_EXIT=1`). Чужие объекты не тронуты.
- **Телеметрия и зачистка итогового зелёного прогона** (`final-fix-integration-etcdnode-cleanup.log`, `final-fix-secret-masking.log`, jobs `bash-a0c40861eff240f2`, `bash-3b0097671f9145eb`, `EXIT=0`): 7 каталогов `/tmp/datacluster-etcdl-it-6bf40eb7`, `-etcds-it-54c82507`, `-etcdn-services-30e9efb5`, `-etcdn-it-57355583`, `-etcdb-it-bd939c2f` (`reason.txt=success`), `-etcdm-it-74ec965e`, `-etcdm-it-494496dc`; логи сняты до удаления; 4 файла полного `inspect.json` фикстуры `EtcdNodeServicesEnvironment` замаскированы; 2 новых анонимных тома (`137e6d9b…`, `d2c9ae1a…`, `19:04:04Z`) удалены own-only; финально **0 контейнеров, 3 сети, 243 тома**, `lsof` пусто, маркеры PEM/паролей в каталогах и логах — 0 файлов.

## 6. Сверка принятой приёмки панели, `E2ePrepare` и живых тестов частей 1–2

**Повторно не запускались:** код с их приёмки не менялся — `git diff --name-status 6a2323a df24736 -- arch/ src/ frontend/ deploy/ docker/` = **ровно 4 A-файла тестов** (`LiveEtcdNodeFixture.cs`, `LiveEtcdNodeIntegrationTests.cs`, `Bootstrap/BootstrapPasswordLiveTests.cs`, `Bootstrap/BootstrapSeedEnvironment.cs`; `gate-boundaries.log` G3), production/канон/`deploy/`/`docker/` не менялись; от `df24736` — только 2 тестовых файла задачи 2 (G2).

| Приёмка (уже принята) | Источник | Зафиксированный факт |
|---|---|---|
| Стартовая панель, 13/13 `Ok` | [`../stage-14/task-7-report.md`](../stage-14/task-7-report.md) §7.5, `/tmp/datacluster-stage14-accept-a47c3165-534d-49ed-bdbf-cb3856cbec05/commands.log` | `run=Completed` за 77 с, 13/13 шагов `Ok` в каноническом порядке; `etcd-password` detail «пароль etcd принят seed», `managed-nodes` «3 из 3», `panel-ready` «adminpanel Running, health healthy»; 3 managed `etcd-node-<i>-<n>` с общим `<i>`, без host-публикаций, `etcd-seed` удалён; повторный `POST /api/start` 202 `already-running`, шаги 3–13 `Pending`, ID контейнеров неизменны; `GET /api/export` 7 записей (settings.json + 6 PEM, без bootstrap/InternalClient, SAN без legacy `DNS:etcd-node-7`); `POST /api/stop` 200 `{"stopping":true}`, панель exited, контур жив; own-only зачистка (4 контейнера/6 томов/сеть), три diff с precheck пусты, `lsof` 5080/7080 пусты; `[PHASE] phase=start-run elapsed=77s` + `live/phase-start-run-{logs.log,inspect.json}` до удаления |
| `DataCluster.E2ePrepare`, 3 образа | [`part-2-gates-report.md`](part-2-gates-report.md) §3, `part2-gate-e2eprepare2.log` | `[PHASE] e2e-prepare: done in 71 s`, `EXIT=0`; образы `datacluster/etcdnode:dev` (`fabb11e3…`), `startup-panel:dev` (`7ab8477c…`), `adminpanel:dev` (`3b4ff36f…`) свежие после `df24736` — подтверждено `docker image inspect` в `precheck-docker.log` (`IMG_EXIT=0`); в registry ничего не пушилось; побочный `wwwroot/index.html` возвращён `git restore --`; задача 2 не меняет production/канон, повтор не требуется |
| `BootstrapPasswordLiveTests` | [`task-1-report.md`](task-1-report.md) §3, `task1-green2.log`; [`part-2-gates-report.md`](part-2-gates-report.md) §5 | `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1`, `EXIT=0`; телеметрия `/tmp/datacluster-etcdb-it-3c955ea2` (`reason.txt=success`), зачистка без остатков |
| `LiveEtcdNodeIntegrationTests.Panel_RealEtcdNode_DataViaApi_DiscoveryLive_Redaction_KeepsLastList` | [`task-3-report.md`](task-3-report.md) §3–§5, `task3-test.log`, `task3-review-fix-test.log` | `Passed: 1, Failed: 0, Skipped: 0`, `EXIT=0`; login → 204, `/api/overview`, `/api/etcd`, `/api/workers`, `/api/workers/etcdnode/effective-config` (`"source":"etcd"`), redaction `key_pem`/`client_ca_key_pem`; телеметрия `/tmp/datacluster-adminpanel-it-dcadm-73fa5628db40` снята до удаления, зачистка без остатков |
| Контракт env `adminpanel` | `stage-14/task-7-report.md` §7.5, `plan-3.md` §3.3 | `ADMINPANEL_API__ENDPOINTS__0..N` = `https://<managedName>:8080` + `https://etcd-seed:8080`; `ADMINPANEL_ETCD__ENDPOINTS__*` отсутствует (подтверждено grep-гейтом G9); значения секретов/PEM в отчёт не переносятся |

## 7. Бюджеты/скипы/секреты/TODO, финальная зачистка

- **Бюджеты/P-Invoke/NuGet:** не менялись; `Directory.Packages.props` без изменений (G9), `DllImport|LibraryImport` пусто (G6), `Thread.Sleep` в новых файлах пусто (G7), новые ожидания — существующие поллинги ≤30 с (`Task.Delay(1000/500)`), `git diff 4c3bdb6 -- src` по таймаутам сверен (G17).
- **Итоговая сводка 9 серий** (`final-fix-*.log`, sequential повтор по [`part-3-gate-fix-report.md`](part-3-gate-fix-report.md)): 9 строк `Passed!`, `Failed: 0`, `Skipped: 0`, `EXIT=0` во всех; **1286 passed / 0 failed / 0 skipped** (7 юнит-серий 1178 + AdminPanel IT 12 + EtcdNode IT 96). Первоначальный параллельный прогон (1283/3/0) зафиксирован выше как история падений, устранённых последовательным повтором и правкой рига.
- **TODO/FIXME** в `git diff df24736 -- src`: пусто (`TODO_EXIT=1`); `git diff --check`: пусто (`GIT_DIFF_CHECK_EXIT=0`); `git status --short` — только ожидаемые untracked `stage-13/` (`plan-3.md`, `part3-plan-revision.md`, `review-3.md`, `task-4-report.md`) и чужой `src/.idea/` (не трогался).
- **Секреты/PEM:** grep по всем каталогам текущих прогонов `/tmp/datacluster-{etcdl,etcdn,etcdm,etcds,etcdb}-it-*`, `/tmp/datacluster-etcdn-services-*`, `/tmp/datacluster-adminpanel-it-dcadm-*`, `/tmp/datacluster-stage13-checks/final/` и настоящему отчёту на фактические значения тестовых паролей — пусто (`FINAL_PW_SCAN_EXIT=1`, `secret-masking2.log`); маркеры `PRIVATE KEY|BEGIN CERTIFICATE` встречаются в отчёте только как имена grep-паттернов. Маскирование выполнено для 3 файлов `etcdn-svc-d227a66c-node{1,2,3}.inspect.json` (полный `docker inspect` с `Config.Env` от штатной фикстуры) и 5 служебных логов `/tmp/datacluster-stage13-checks/final/` (`gate-integration-etcdnode-telemetry.log`, `gate-grep-all.log`, `telemetry-progress.log`, `secrets-classify.log`, `report-secret-pattern.log`), куда значения паролей попали при сканировании; `secret-masking.log`, `secret-masking2.log`.
- **Финальная зачистка** (`gate-final-hygiene.log`, `gate-integration-etcdnode-cleanup-final.log`): **0 контейнеров, 3 сети (`bridge/host/none`), 243 тома** (diff с базой пуст, `VOL_DIFF_EXIT=0`), `lsof` 5080/7080 пусто (`LSOF_EXIT=1`). Own-only удалены 2 новых анонимных тома EtcdNode-серии; чужие объекты (`pgw-panel-secrets`, `src/.idea/`) не тронуты.

## 8. Отклонения, инфраструктурные обходы и непроверенное

1. **Отклонение от плана по числу путей (131 вместо 132):** фактический `git diff --name-status 4c3bdb6 -- arch/ src/ frontend/ deploy/ docker/` = **131 (123 M + 8 A, 0 D)**; `EtcdNodeLiveLeaderEnvironment.cs` уже учтён в базе 130 (`part2-gate-paths-total.txt:79`), в плане посчитан дважды. Зафиксировано ревьюером задачи 2 (`stage13-part3-task2-review`); после правки рига от `df24736` — **3 пути** (2 базы задачи 2 + M `SingleLeaderTests.cs`), от `6a2323a df24736` — 4 A-файла.
2. **`/tmp`-обход сборки:** `--no-restore` по сохранённым `obj/project.assets.json` (недоступен `api.nuget.org`, зависание restore зафиксировано в задачах 2 и контрольном прогоне части 2); файлы репозитория, версии пакетов, budgets и assertions не менялись.
3. **Падание `StartupPanel.UnitTests` 152/2/0 (`EXIT=1`) — устранено повтором:** 2 `StartupOrchestratorTests` по `TaskCanceledException` на внутреннем 10-с бюджете `WaitFinishedAsync` при параллельном запуске 7 юнит-проектов; последовательный повтор без правок кода/бюджетов — **154/0/0, `EXIT=0`** (`final-fix-unit-startuppanel.log`).
4. **Падание `SingleLeaderTests` в `EtcdNode.IntegrationTests` 95/1/0 (`EXIT=1`) — устранено правкой рига:** дефект порядка teardown (`/etcd/nodes/` удалялся до `MemberRemoveAsync`, оставляя «призрачного» voting-члена); точечная правка 2 тестовых файлов + ассерт отсутствия своих peer-URL без правок production/канона/бюджетов → **96/0/0, `EXIT=0`** (`final-fix-integration-etcdnode.log`), подробности и обоснование порядка `/etcd/config` — в [`part-3-gate-fix-report.md`](part-3-gate-fix-report.md).
5. **Утечка секретов в /tmp-артефактах и маскирование:** 3 полных `inspect.json` фикстуры `EtcdNodeServicesEnvironment` и 5 служебных логов задачи 4 содержали PEM/тестовые пароли; замаскированы, значения в отчёт не переносятся. При принятом прогоне панели (`/tmp/datacluster-stage14-accept-a47c3165-534d-49ed-bdbf-cb3856cbec05/`) при повторном скане обнаружены PEM/Config.Env в `exported/tls/*` и `contour-*.json`/`live/*-inspect.json` — артефакты базы этапа 14, задачей 4 не создавались и не изменялись.
6. **Непроверенное в задаче 4 (в объём повторного запуска не входило):** повтор приёмки панели 13/13 `Ok`, `E2ePrepare` и живых тестов частей 1–2 (сверены по принятым отчётам; код с их приёмки не менялся); `MarkFailed` в `EtcdNodeLiveLeaderEnvironment` при падении (проверен чтением кода в задаче 2, падений сценария не было); Swarm-режим драйвера и браузерный UI-драйвер в живом контуре (вне объёма этапа 13). Коммиты не делались; HEAD `697f497`, в рабочем дереве — 2 тестовых файла рига и отчёты.
