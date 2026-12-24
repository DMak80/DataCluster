# Этап 11, задача 6 — отчёт исполнителя: гейты, зачистка, телеметрия

- **Worktree:** `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`
- **Ветка:** `feat-adminpanel`
- **HEAD на старте задачи:** `fd01726` «Этап 11, задача 2: исправлены N1–N3 ревью (ConcurrentBag фейка, keys.Value.Errors в TickUnchanged, комментарии)»
- **База diff-гейтов:** `5c0f067`
- **Каталог логов:** `/tmp/datacluster-stage11-checks/`
- **Дата:** 2026-12-24
- **Статус:** завершено — все гейты §11 пройдены, зачистка без остатков

## Чек-лист

- [x] §11.1 Границы диффа (ровно 76 путей, трек A пуст, docs/status/diff --check)
- [x] §11.1.3 Grep-гейты (канон/код/секреты/скипы)
- [x] §11.2 Release-сборка (0 ошибок / 0 предупреждений, EXIT=0)
- [x] §11.3 7 юнит-серий `--no-build` (126/511/70/82/28/160/111, 0 failed, 0 skipped, EXIT=0)
- [x] §11.4 `DataCluster.E2ePrepare` (три образа, `[PHASE]`, EXIT=0)
- [x] §11.5 Интеграция AdminPanel (10/0/0, EXIT=0) + телеметрия/зачистка
- [x] §11.5 Регрессия EtcdNode (93/0/0, EXIT=0) + телеметрия/зачистка
- [x] §11.6 Бюджеты/скипы/секреты/TODO/`git diff --check`/`git status`
- [x] §11.7 Итог: зачистка, телеметрия, непроверенное, дефекты

## 1. §11.1 Границы диффа (база `5c0f067`)

Команда (лог `/tmp/datacluster-stage11-checks/gate-boundaries.log`, полный вывод, EXIT=0):
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel && { echo '$ git diff --name-status 5c0f067 -- arch/ src/ frontend/ deploy/ docker/'; git diff --name-status 5c0f067 -- arch/ src/ frontend/ deploy/ docker/; echo EXIT=$?; } > /tmp/datacluster-stage11-checks/gate-boundaries.log 2>&1
```
Результат (`gate-boundaries-counts.log`): **ровно 76 путей** — `arch=4`, `frontend=2`, production `src/DataCluster.AdminPanel.*=35`, unit `src/tests/DataCluster.AdminPanel.UnitTests=23`, integration `src/tests/DataCluster.AdminPanel.IntegrationTests=12`, `other=0`; статусы: **13 A** (новые: `PanelTlsOptions.cs`, `ClusterModels.cs`, `PanelKey.cs`, 5 файлов `Etcd/Api/*`, `AdminPanelApiIntegrationTests.cs`, `FakeAdminPanelBackend.cs`, `PanelApiTestKit.cs`, 2 файла `UnitTests/Api/*`), **63 M**; удалённых (`D`) нет; `deploy/` и `docker/` — пусто. Перечень путей в логе совпадает с §11.1 плана.

Доп. проверки (`/tmp/datacluster-stage11-checks/gate-boundaries-extra.log`, EXIT=0):
- чужие области (`src/DataCluster.EtcdNode.* src/DataCluster.Shared.* src/DataCluster.StartupPanel.* src/tests/DataCluster.StartupPanel.* src/tests/DataCluster.Shared.{Etcd,Core,Docker,Metrics}.UnitTests arch/etcdnode arch/startup-panel deploy docker`) — **пусто**;
- трек A (`arch/startup-panel src/DataCluster.StartupPanel.* src/DataCluster.Shared.Docker deploy/startup-panel src/tests/DataCluster.StartupPanel.UnitTests src/tests/DataCluster.Shared.Docker.UnitTests`) — **пусто**;
- `src/DataCluster.EtcdNode.* src/DataCluster.Shared.{Etcd,Core,Tls,Metrics} arch/etcdnode deploy/etcd docker` — **пусто**;
- `docs/.../stage-11` (`git diff --name-status 5c0f067`): только `plan.md`, `review.md`, `task-0..5-report.md` (все `A`); `task-6-report.md` — untracked (этот отчёт, в `git diff` не входит);
- `git status --short`: ` M docs/.../stage-11/review.md` (правка лида, исполнителем не трогалась) и `?? docs/.../stage-11/task-6-report.md` (этот отчёт); чужих untracked нет;
- `git diff --check` — пусто (EXIT=0); `git diff --check 5c0f067` — пусто (EXIT=0).

## 2. §11.1.3 Grep-гейты

Полный вывод: `/tmp/datacluster-stage11-checks/gate-grep-canon.log`, `/tmp/datacluster-stage11-checks/gate-grep-secrets.log`, `/tmp/datacluster-stage11-checks/gate-grep-sleep-source.log` (скрипты `/tmp/datacluster-stage11-checks/run-grep-gates.sh`, `run-budgets-secrets.sh`).

| # | Гейт | Ожидается | Факт | EXIT |
|---|---|---|---|---:|
| G1 | `DataCluster.Shared.Etcd\|IEtcdGateway\|EtcdGateway\|EtcdEndpointFailover\|EtcdUnreachableException` в production Api/Core/Etcd | пусто | пусто | 1 |
| G2 | `DataCluster.Shared.Etcd` в 3 csproj AdminPanel | пусто | пусто | 1 |
| G3 | `"/api/admin-panel/config"` в Api+Etcd | 2 строки (`EtcdConfigCommands.cs:35`, `WorkerCommands.cs:29`) | 2 строки | 0 |
| G4 | `"/api/admin-panel/keys"\|"/api/admin-panel/cluster/` в `Etcd/Api/*.cs` | 4 строки | 4 (`AdminPanelDataGateway.cs:11,14,17,20`: keys, cluster/members, cluster/alarms, cluster/maintenance) | 0 |
| G5a | `"/api/restart"\|"/api/config"` в Api+Etcd | пусто | пусто | 1 |
| G5b | `"/api/etcd/config"` в Etcd | пусто | пусто | 1 |
| G5c | `"/api/etcd/config"` в `Operations/OperationsModule.cs` | 1 (UI-маршрут) | 1 (`:17 MapPut`) | 0 |
| G6 | `SendToAsync\|RestartAsync\|restartEtcdNode` в Api/Etcd/Core/frontend/src | пусто | пусто | 1 |
| G7a | `restartEtcdNode\|Подтвердите рестарт` в frontend/src | пусто | пусто | 1 |
| G7b | `Modal\|restartEtcdNode\|pendingRestart` в WorkersPage.tsx/queries.ts | пусто | пусто | 1 |
| G8 | `RequestTimeoutSeconds\|AdminPanel:Etcd:Endpoints\|ADMINPANEL_ETCD__ENDPOINTS` в AdminPanel.* + arch/adminpanel | пусто | пусто | 1 |
| G9a | `endpoint из настроек\|data reads are unaffected` в Core | пусто | пусто | 1 |
| G9b | `snapshot stays previous` в WorkerApiUnreachableRule.cs | 1 | 1 (`:20`) | 0 |
| G9c | `cluster/maintenance` в EtcdEndpointDownRule.cs | 1 | 1 (`:3`, XML-комментарий) | 0 |
| G9d | `failover over live endpoints` в EtcdEndpointDownRule.cs | пусто | пусто | 1 |
| G9e | `panel reads via EtcdNode API` в EtcdEndpointDownRule.cs | 1 | 1 (`:21`) | 0 |
| G10a | `ConfigurationKeyName("password_hash")` в AuthOptions.cs | 1 | 1 (`:18`) | 0 |
| G10b | `class PanelTlsOptions` в PanelTlsOptions.cs | 1 | 1 (`:8`) | 0 |
| G10c | `Configure<PanelTlsOptions>\|AddSingleton<IAdminPanelDataGateway>` в Program.cs | 2 | 2 (`:31`, `:47`) | 0 |
| G10d | `PanelKeyPrefixes.All` в SnapshotRefresher.cs | 1 | 1 (`:85`) | 0 |
| G10e | `"/settings/docker/network"` в PanelSettingsRefresher.cs | 1 | 1 (`:22`) | 0 |
| G11a | `применённая к достижимым` в 02-etcd-contract.md | 1 | 1 (`:62`) | 0 |
| G11b | `значения панелью не разбираются` в 02-etcd-contract.md | 1 | 1 (`:39`) | 0 |
| G11c | `точные префиксы из` в 02-etcd-contract.md | 1 | 1 (`:123`) | 0 |
| G11d | `PanelTlsOptions` в 01-architecture.md | 1 | 1 (`:128`) | 0 |
| G11e | `RequestTimeoutSeconds` в 01-architecture.md | пусто | пусто | 1 |
| G12 | `AddAdminPanelEnvironment\|AddSingleton<AdminPanelDataGateway>\|AddSingleton<IAdminPanelDataGateway>` в Program.cs | все 3 | 3 (`:26`, `:46`, `:47`) | 0 |
| G13 | `Thread.Sleep\|Task.Delay` в `src/DataCluster.AdminPanel.*` | пусто (как на базе) | **см. примечание** | 0/1 |
| G14 | `appsettings.json` diff | удалена строка `"RequestTimeoutSeconds": 2` и запятая `RefreshIntervalSeconds` | соответствует (`- "RefreshIntervalSeconds": 3,` / `- "RequestTimeoutSeconds": 2` / `+ "RefreshIntervalSeconds": 3`); JSON валиден (python json.load; блок Etcd = `{"RefreshIntervalSeconds": 3}`) | 0 |
| G14b | `git diff --name-only 5c0f067 -- arch/` | только 4 файла `arch/adminpanel/{README,01,02,03}.md` | ровно эти 4 | 0 |

**Примечание G13:** буквальный `grep -rn 'Thread.Sleep\|Task.Delay' src/DataCluster.AdminPanel.*` (без `--exclude-dir=bin`) нашёл только бинарный артефакт `src/DataCluster.AdminPanel.Api/bin/Release/net11.0/linux-arm64/System.Private.CoreLib.dll` (не исходник; EXIT=0 из-за бинарного совпадения). Проверка по исходникам `--include='*.cs' --exclude-dir=bin --exclude-dir=obj` — **пусто (EXIT=1)**; на базе `5c0f067` (`git grep` по `src/DataCluster.AdminPanel.*`) — пусто (EXIT=1). Совпадение в `bin/` — артефакт прежней сборки, не код.

## 3. §11.2 Release-сборка

Команда (лог `/tmp/datacluster-stage11-checks/gate-build-release.log`, полный вывод, 31 строка):
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage11-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-build-release.log
```
Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`; собраны все проекты решения (22 строки `-> ...dll`, включая `AdminPanel.Api/Core/Etcd`, `AdminPanel.UnitTests/IntegrationTests`, `EtcdNode.*`, `StartupPanel.*`, `E2ePrepare`). Обхода через `/tmp`-NuGet-конфиг не потребовалось; `NUGET_PACKAGES` не задавался.

## 4. §11.3 Юнит-серии

Скрипт `/tmp/datacluster-stage11-checks/run-unit-series.sh`: 7 отдельных команд `dotnet test src/tests/<Проект>/<Проект>.csproj -c Release --no-build` с буквальным env-префиксом §11 (`NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=...`), каждая — свой полный лог `gate-unit-<Проект>.log` с `EXIT=$?` в конце; шли последовательно (лёгкие, production-код не менялся). Сводка: `/tmp/datacluster-stage11-checks/unit-series-summary.log`.

| Серия | Лог | Ожидается | Факт (`Passed!` строка) | EXIT |
|---|---|---|---|---:|
| `DataCluster.Shared.Etcd.UnitTests` | `gate-unit-DataCluster.Shared.Etcd.UnitTests.log` | 126 / 0 / 0 | `Failed: 0, Passed: 126, Skipped: 0, Total: 126` | 0 |
| `DataCluster.EtcdNode.UnitTests` | `gate-unit-DataCluster.EtcdNode.UnitTests.log` | 511 / 0 / 0 | `Failed: 0, Passed: 511, Skipped: 0, Total: 511` | 0 |
| `DataCluster.Shared.Core.UnitTests` | `gate-unit-DataCluster.Shared.Core.UnitTests.log` | 70 / 0 / 0 | `Failed: 0, Passed: 70, Skipped: 0, Total: 70` | 0 |
| `DataCluster.Shared.Docker.UnitTests` | `gate-unit-DataCluster.Shared.Docker.UnitTests.log` | 82 / 0 / 0 | `Failed: 0, Passed: 82, Skipped: 0, Total: 82` | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | `gate-unit-DataCluster.Shared.Metrics.UnitTests.log` | 28 / 0 / 0 | `Failed: 0, Passed: 28, Skipped: 0, Total: 28` | 0 |
| `DataCluster.AdminPanel.UnitTests` | `gate-unit-DataCluster.AdminPanel.UnitTests.log` | **160** / 0 / 0 | `Failed: 0, Passed: 160, Skipped: 0, Total: 160` | 0 |
| `DataCluster.StartupPanel.UnitTests` | `gate-unit-DataCluster.StartupPanel.UnitTests.log` | 111 / 0 / 0 | `Failed: 0, Passed: 111, Skipped: 0, Total: 111` | 0 |

Проверка `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage11-checks/gate-unit-*.log`: ровно 7 строк `Passed!` с N = 126/511/70/82/28/160/111, строк `Failed!` нет, `Skipped: 0` у всех, `EXIT=0` у всех 7. Суммарное время серий ~53 с (21:15:30–21:16:23).

## 5. §11.4 `DataCluster.E2ePrepare`

Подготовка: `/tmp/datacluster-stage11-checks/nuget-packages` отсутствовал; известный инфраструктурный обход этапа 10/7 — копия кэша:
```
cp -R /tmp/datacluster-stage10-checks/nuget-packages /tmp/datacluster-stage11-checks/nuget-packages
```
(`/tmp/datacluster-stage11-checks/nuget-packages-copy.log`: `EXIT=0`, 24 пакета). Причина: `~/.nuget/packages` принадлежит пользователю, но план §11.4 предписывает `NUGET_PACKAGES=/tmp/datacluster-stage11-checks/nuget-packages` (известный обход этапа 10); версии/файлы репозитория не менялись. `~/.nuget/packages` существует (674 записи, `drwxr-xr-x demakaev`).

Команда (лог `/tmp/datacluster-stage11-checks/gate-e2eprepare.log`, полный вывод, 16 строк):
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch NUGET_PACKAGES=/tmp/datacluster-stage11-checks/nuget-packages DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage11-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-e2eprepare.log
```
Результат: `EXIT=0`; `[PHASE]`-строки с таймингом:
- `[PHASE] e2e-prepare: building static assets (publish + docker image)…`
- `etcdnode-image datacluster/etcdnode:dev`: dotnet publish EtcdNode.App self-contained linux-arm64 (host) 8 s → docker build (context root) → ready in 5 s;
- `panel-image datacluster/startup-panel:dev`: publish 5 s → docker build → ready in 5 s;
- `adminpanel-image datacluster/adminpanel:dev`: `npm ci` (host) 3 s → `npm run build` (host) 2 s → dotnet publish (host) 8 s → docker build (context root) 14 s;
- service probe `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`: already present;
- `[PHASE] e2e-prepare: done in 50 s — tests can be run`.

Сборка на хосте, в образ упаковываются артефакты (publish/npm на хосте, docker build из контекста без `COPY src/`/sdk-стадии). Три образа подтверждены `docker image inspect` (`/tmp/datacluster-stage11-checks/e2e-images-and-tmp-baseline.log`, EXIT=0):
- `datacluster/etcdnode:dev` sha256:124f179de1435707917d4e43ee67f89940e6076f32660cd204af80619d6645e8;
- `datacluster/startup-panel:dev` sha256:d2a97b2000518061bab68024dcd4ee16f281b2aa0c9dc89483193c41f473a77e;
- `datacluster/adminpanel:dev` sha256:53efee554eb7e894e22a9bc6738601125ecf5f7ee16f7f6146c8136b0ff0663c.

`npm ci`/`npm run build` в `adminpanel-image` прошли (SPA build ready in 2 s) — этим подтверждена сборка frontend (задача 5).

## 6. §11.5 Интеграционные серии

### 6.1 AdminPanel.IntegrationTests (10)

Команда (лог `/tmp/datacluster-stage11-checks/gate-integration-adminpanel.log`, полный вывод, 5 строк):
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-integration-adminpanel.log
```
Результат: `Passed!  - Failed: 0, Passed: 10, Skipped: 0, Total: 10, Duration: 3 s`, `EXIT=0`. Строка `[PHASE]` не появлялась (все фазы < 60 с).

Телеметрия и зачистка после серии (лог `/tmp/datacluster-stage11-checks/adminpanel-telemetry.log`, EXIT=0; baseline до серии — `/tmp/datacluster-stage11-checks/baseline-adminpanel-it-dirs.txt`, 152 старых каталога):
- **7 новых каталогов** `/tmp/datacluster-adminpanel-it-dcadm-*` (ровно 7 = число фикстура-классов: ApiGuard, Auth, CertChecks, EtcdSnapshot, Healthz, WorkerApi, AdminPanelApi):
  - `dcadm-5bc50142ba3b` (endpoint 127.0.0.1:57562)
  - `dcadm-744b15327ab6` (57560)
  - `dcadm-8a9d25ad1cad` (57567)
  - `dcadm-a2a28da8ba21` (57566)
  - `dcadm-b0ff53ab2f65` (57563)
  - `dcadm-c14f0835f439` (57573)
  - `dcadm-ded65482e9a4` (57570)
- у каждого `reason.txt=success`, сняты до удаления: `docker-inspect.txt` (~8 КБ), `docker-logs.txt` (~9.4 КБ), `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`, `environment.txt` (runTag/container/endpoint/writtenKeys), `docker-rm.txt` (24 байта — результат `docker rm -f`), `reason.txt`;
- контейнеров с префиксом `dcadm-` нет (`docker ps -a --filter name=dcadm-` пусто); сетей `datacluster-test-*` нет; после серии контейнеры только чужие `some-postgres`, `some-redis` (не тронуты); тома: до 242, после 242, новых/удалённых нет; сети `bridge/host/none` — как до прогона.

### 6.2 EtcdNode.IntegrationTests (93)

Команда (лог `/tmp/datacluster-stage11-checks/gate-integration-etcdnode.log`, полный вывод, 5 строк):
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/gate-integration-etcdnode.log
```
Результат: `Passed!  - Failed: 0, Passed: 93, Skipped: 0, Total: 93, Duration: 4 m 43 s`, `EXIT=0`. Строк `[PHASE]` в логе теста нет (фазы < 60 с; телеметрия docker-логов снята teardown'ом).

Телеметрия и зачистка после серии (логи `/tmp/datacluster-stage11-checks/etcdnode-telemetry.log`, `etcdnode-leftovers-inspect.log`, `etcdnode-cleanup.log`, `gate8-final.log`; baseline до прогона — `/tmp/datacluster-stage11-checks/baseline-etcd-dirs.txt`, 199 старых каталогов):
- **4 новых каталога** `/tmp/datacluster-etcd*`:
  - `/tmp/datacluster-etcdl-it-7fae470e` — `node1-7fae470e.log` 766631 Б, `node2-7fae470e.log` 105728 Б, `node3-7fae470e.log` 130955 Б;
  - `/tmp/datacluster-etcdn-it-285d6c9d` — `node1.log` 1549883 Б, `node2.log` 709242 Б, `node3.log` 233200 Б;
  - `/tmp/datacluster-etcdn-services-43ab105c` — 10 файлов: inspect/log контейнеров `etcdn-svc-43ab105c-{foreign,node1,node2,node3,svc-valid-tick-1}` (логи node1 223086 Б, node2 261889 Б, node3 108125 Б; foreign и svc-valid-tick-1 — пустые 0 Б; inspect-файлы 7.4–19.6 КБ);
  - `/tmp/datacluster-etcds-it-af5507f5` — `node-a-3.log` 124559 Б.
- Сразу после серии в `docker ps -a` был helper-контейнер Testcontainers `testcontainers-ryuk-0282b918-25c2-4095-8a0c-a730d14a79b6` (`testcontainers/ryuk:0.14.0`); после выхода процесса он удалён автоматически (`docker inspect` → `no such object`), в финале `docker ps -a` — только чужие `some-postgres`, `some-redis` (не тронуты); контейнеров/сетей `datacluster-*` прогона нет.
- Сети после серии: только `bridge`, `host`, `none` (как в baseline). Собственные именованные тома EtcdNode удалены teardown'ом (`EtcdNodeEnvironment.AssertCleanAsync`: сеть и 6 томов `*-node{1,2,3}-{data,snapshots}` отсутствуют — встроенный ассерт тестов пройден).
- Собственные анонимные тома прогона: после серии `docker volume ls -q` дал **244** против 242 в baseline — появились два новых dangling-тома `3336ff7208157ffdb00af637d7f9ff45ec7a69c3b6247283a5e07b5ede92bb67` и `c15075c18b78ff38f179a615c849321d65b27b02befb86e2d34ffca818ef98d1` (созданы `2026-12-24T18:22:03Z` во время серии EtcdNode, label `com.docker.volume.anonymous`, ссылающихся контейнеров нет — проверено `docker ps -a --filter volume=...`). Удалены own-only:
  `docker volume rm 3336ff... c15075...` → `EXIT=0`; после зачистки томов **242**, `diff` с baseline пуст (`DIFF_EXIT=0`).

## 7. §11.6 Бюджеты, скипы, секреты, TODO

Полный вывод: `/tmp/datacluster-stage11-checks/gate-grep-secrets.log` (EXIT скрипта 0), `/tmp/datacluster-stage11-checks/gate-grep-sleep-source.log`.

- **Бюджеты/этап 10 не тронуты:** `git diff --name-only 5c0f067 -- src/DataCluster.AdminPanel.Etcd/Discovery src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiOptions.cs` — пусто (EXIT=0). Новых численных бюджетов/ключей нет; тик панели `AdminPanel:Etcd:RefreshIntervalSeconds` 3 с, discovery 5 с, HTTP-таймаут API `AdminPanel:Workers:TimeoutSec` 10 с — без изменений; единственная правка бюджета настроек — удаление неиспользуемого `RequestTimeoutSeconds` (appsettings diff, §2 G14).
- **`AdminPanelEnvironmentSource.cs` — только комментарий:** фильтр исполняемых строк `git diff 5c0f067 -- ... | grep -E '^[+-][^+-]' | grep -vE '^[+-][[:space:]]*(///|//|$)'` — пусто (EXIT=1); полный diff — только 3 строки XML-комментария (`ADMINPANEL_ETCD__ENDPOINTS__0` → `ADMINPANEL_API__ENDPOINTS__0` и т. п.); `MapKey`/`Load` не менялись.
- **Скипы в изменённых тестах:** `git diff --name-only 5c0f067 -- src/tests/DataCluster.AdminPanel.UnitTests src/tests/DataCluster.AdminPanel.IntegrationTests | xargs grep -nE 'Skip[[:space:]]*=|\[(Fact|Theory)\(Skip'` — пусто (EXIT=1). В логах 9 серий (7 unit + 2 integration) `Skipped: 0`, `Failed: 0`, `EXIT=0`, по одной строке `Passed!` на лог (см. §4, §6, `/tmp/datacluster-stage11-checks/gate8-final.log`).
- **TODO/FIXME:** `git diff 5c0f067 -- src | grep -nE '^\+.*(TODO|FIXME)'` — пусто (EXIT=1).
- **Секреты:** `grep -rn 'LogWarning\|LogInformation\|LogError' src/DataCluster.AdminPanel.Etcd src/DataCluster.AdminPanel.Api --include='*.cs' --exclude-dir=obj` — 14 строк: только фиксированные шаблоны/пути/статусы (`SnapshotRefresher`/`PanelSettingsRefresher` — про интервал и `panel settings tick failed: {Reason}`; `[PHASE] adminpanel settings tick took {Seconds:F0} s`; `DiscoveryPoller` — recovered/Count и warning; `WorkerTlsMaterial` — incomplete/broken без PEM; `WorkerHealthPoller`; `PanelTlsLoader` — прежний шаблон `{Reason}`=`e.Message`; `AuthModule`; `AdminAuthenticator` — fail-closed; `Program` — пустой wwwroot). В новых/изменённых местах нет `{Cert}`/`{Key}`/`{Pem}`/тел; `AdminPanelDataGateway` — `grep -nE 'Log(Warning|Information|Error|Debug).*(Body|Value|Pem)|(InvalidOperationException|Exception)\(.*(Body|Value|Pem)'` пусто (EXIT=1), `grep -n 'parse(response.Body)'` — 1 (`AdminPanelDataGateway.cs:41`, единственное использование тела — парсер); `git diff 5c0f067 -- src | grep -nE '^\+.*(LogWarning|LogInformation|LogError).*\{.*(Cert|Key|Pem|Body|Value)'` — пусто (EXIT=1).
- **`git diff --check`** — пусто (EXIT=0); **`git diff --check 5c0f067`** — пусто (EXIT=0); **`git status --short`** (после restore побочного эффекта E2ePrepare, см. §8) — только ` M docs/.../stage-11/review.md` (правка лида, не трогалась) и `?? docs/.../stage-11/task-6-report.md` (этот отчёт); чужих untracked нет.
- **Ревью:** план принят до правок; исполнитель задачи 6 план/ревью не редактировал; коммитов не делал.

## 8. §11.7 Телеметрия и зачистка

- **Логи гейтов** (полные, в `/tmp/datacluster-stage11-checks/`): `gate-build-release.log`, 7 × `gate-unit-<Проект>.log`, `gate-e2eprepare.log`, `gate-integration-adminpanel.log`, `gate-integration-etcdnode.log`, `gate-boundaries.log` (+ `gate-boundaries-extra.log`, `gate-boundaries-counts.log`), `gate-grep-canon.log`, `gate-grep-secrets.log`, `gate-grep-sleep-source.log`, `gate8-final.log`; сводки — `unit-series-summary.log`, `adminpanel-telemetry.log`, `etcdnode-telemetry.log`, `etcdnode-leftovers-inspect.log`, `etcdnode-cleanup.log`, `wwwroot-*.log`, `docker-ps-before-e2eprepare.log`, `e2e-images-and-tmp-baseline.log`, `baseline-*-dirs.txt`, `volumes-before.txt`, `volumes-after-*.txt`, `volumes-final.txt`.
- **Телеметрия интеграционных серий:** AdminPanel — 7 новых каталогов `/tmp/datacluster-adminpanel-it-dcadm-*`, у всех `reason.txt=success`, до удаления сняты `docker-inspect/logs/ps/network-ls/volume-ls`, `environment.txt`, `docker-rm.txt`; EtcdNode — 4 новых каталога `/tmp/datacluster-etcd{l,n,s}-*` с docker-логами/inspect узлов до удаления. Детали — §6.1, §6.2.
- **Зачистка:** после AdminPanel — контейнеров `dcadm-*`, сетей `datacluster-test-*`, новых/удалённых томов нет (242 → 242), чужие `some-postgres`/`some-redis` не тронуты. После EtcdNode — helper Ryuk удалился сам после выхода процесса; собственные именованные тома и сеть удалены teardown'ом (ассерт чистоты внутри тестов пройден); два собственных анонимных dangling-тома прогона удалены own-only `docker volume rm` (`EXIT=0`), итог: контейнеры только `some-postgres`/`some-redis`, сети только `bridge/host/none`, томов 242 = baseline (`diff` пуст). Ручных `docker rm -f`/`prune` не применялось.
- **Побочный эффект `E2ePrepare` (зафиксировано, исправлено):** `npm run build` в `adminpanel-image` пишет SPA в `src/DataCluster.AdminPanel.Api/wwwroot` (vite `outDir`), из-за чего отслеживаемый `src/DataCluster.AdminPanel.Api/wwwroot/index.html` изменился (`index-DnU3vIbd.js` → `index-CyKTt7Rc.js`, 1 строка; `wwwroot/assets/` — ignored, обновлён сборкой). Это не входит в 76 путей §11.1 и не является правкой задачи; изменение откатано к HEAD командой `git restore -- src/DataCluster.AdminPanel.Api/wwwroot/index.html` (`EXIT=0`, лог `wwwroot-restore-and-final-status.log`), после чего `git status --short` снова содержит только `review.md` (лид) и этот отчёт; `git diff --name-only 5c0f067 -- src/DataCluster.AdminPanel.Api/wwwroot` пуст. Ignored-артефакты `wwwroot/assets/` не коммитятся.
- **Приложение/фазы:** `PanelSettingsRefresher` сохраняет `[PHASE]`-warning при тике >60 с; `SnapshotRefresher` таймер 3 с; warning `panel settings tick failed: {Reason}` без секретов; `AdminPanelDataGateway` в ошибках — только method/path/status/malformed response; `PanelTlsLoader` — прежний шаблон с `{Reason}`=`e.Message`. В логах 9 серий `[PHASE]`-строк не было (все фазы < 60 с); в `E2ePrepare` — 15 `[PHASE]`-строк с таймингом (§5).
- **Инфраструктурный обход:** для `E2ePrepare` использован `NUGET_PACKAGES=/tmp/datacluster-stage11-checks/nuget-packages` — копия кэша `/tmp/datacluster-stage10-checks/nuget-packages` (команда в §5); причина — предписанный планом `/tmp`-обход, версии/файлы репозитория не менялись. Release-сборка и юнит/интеграционные серии прошли без NuGet-обхода (только env-префикс §11).

## 9. Непроверенное / замечания / дефекты

- **Дефекты гейта:** не выявлены. Все ожидаемые счётчики совпали: build 0 ошибок / 0 предупреждений, unit 126/511/70/82/28/**160**/111 (Failed 0, Skipped 0, EXIT=0), integration 10 и 93 (Failed 0, Skipped 0, EXIT=0), `E2ePrepare` три образа + `[PHASE]` + EXIT=0, дифф ровно 76 путей, трек A пуст. Упавших/пропущенных/нестабильных тестов нет; перезапусков не было.
- **Замечание по G13:** буквальный `grep -rn 'Thread.Sleep\|Task.Delay' src/DataCluster.AdminPanel.*` (без `--exclude-dir=bin`) совпадает только с бинарным артефактом прежней сборки `src/DataCluster.AdminPanel.Api/bin/Release/net11.0/linux-arm64/System.Private.CoreLib.dll` (не исходник); по исходникам (`--include='*.cs' --exclude-dir=bin --exclude-dir=obj`) и на базе `5c0f067` — пусто. Это не дефект кода.
- **Замечание по `wwwroot/index.html`:** см. §8 — побочный эффект `E2ePrepare` откатан к HEAD; ignored `wwwroot/assets/` остаётся обновлённым build-артефактом. Лиду: при необходимости обновить tracked `wwwroot/index.html` в коммите — это отдельное решение вне задачи 6.
- **Непроверенное (по §12 плана):** живой реальный контур EtcdNode + панель в docker (аутентификация etcd, discovery по живым/умершим узлам, инжект env e-services, перевыпуск серта пересозданием контейнера, приёмочный прогон панели старта) — этап 13; redaction реального секретного ответа EtcdNode на стороне панели (проверены юниты парсера и стаб); frontend unit-тесты (`workerApplyStatus.test.ts`) в backend-серии не входят и не запускались; трек A в его worktree не проверялся (в этом worktree его файлы не менялись); живые логи контейнеров/агентов в живой интеграции — этап 13. Все эти пункты — вне объёма гейта задачи 6.
