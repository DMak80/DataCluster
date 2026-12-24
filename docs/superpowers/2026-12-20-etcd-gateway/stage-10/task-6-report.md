# Этап 10 — Задача 6: сквозная сверка, гейты и зачистка — отчёт

- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`.
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md`, задача 6 (строки 2000–2022), §6 «Проверки (гейты)» (строки 2024–2190).
- База диффа: `64ca91d` (начало этапа 10); производственные коммиты задач 0–5 и ревью — до `b1a5c4f`.
- Каталог артефактов: `/tmp/datacluster-stage10-checks/`.
- Коммит не делается (закоммитит лид). Код не меняется; артефакт — только этот отчёт.
- Статус: выполнена (все гейты §6 пройдены, зачистка и телеметрия сняты; ожидает ревью и коммита лида).

## Чек-лист

- [x] Исходное состояние worktree/HEAD зафиксировано
- [x] Каркас отчёта создан
- [x] Гейт 1: границы диффа (44 пути, чужие области пусты, `git diff --check`)
- [x] Гейт 2: grep-гейты канона/кода
- [x] Гейт 3: Release-сборка `src/DataCluster.slnx` — 0 ошибок / 0 предупреждений, `EXIT=0`
- [x] Гейт 4: семь юнит-серий `--no-build` — ожидаемые счётчики, `EXIT=0`
- [x] Гейт 5: `DataCluster.E2ePrepare` — три образа, `[PHASE]`, `EXIT=0`
- [x] Гейт 6а: `AdminPanel.IntegrationTests` — 9/0/0, телеметрия/зачистка
- [x] Гейт 6б: `EtcdNode.IntegrationTests` (регрессия) — 93/0/0, телеметрия/зачистка
- [x] Гейт 8: бюджеты/скипы/секреты/TODO/`git diff --check`
- [x] Итог и непроверенное зафиксированы

## 1. Исходное состояние

Команда (фон; лог `/tmp/datacluster-stage10-checks/gate-baseline.log`, `EXIT=0`): `pwd`, `git status --porcelain=v1 --branch`, `git log --oneline -8`, `git rev-parse HEAD`, `dotnet --version`.

- Worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`.
- HEAD `b1a5c4f4c159baa8d897087b33eed880d68636ba` («Этап 10, задача 5: код-ревью — принимается, замечаний нет»); история задач 0–5 и ревью на месте (`dd6c1c7`, `d182f9c`, `0b235b7`, `8ba9062`, `12c5a55`, `685f47b`, `e838251`, `4768460`, `5530101`, `fce7000`, `9601772`, …).
- `git status --short` на старте: только `?? docs/.../stage-10/task-6-report.md` (созданный каркас этого отчёта); tracked-изменений и иных untracked нет.
- `dotnet --version` — `11.0.100`; docker-сокет `unix:///Users/demakaev/.docker/run/docker.sock` существует.
- Подготовлен каталог артефактов `/tmp/datacluster-stage10-checks/` и симлинк `docker-config/cli-plugins` → `~/.docker/cli-plugins` (см. §6 плана). Инфраструктурных обходов через `/tmp` на текущий момент не потребовалось: restore/сборка прошли штатно; наличие `/tmp/datacluster-stage7-checks/nuget-packages` зафиксировано на случай отказа записи в `~/.nuget/packages` при `E2ePrepare`.

## 2. Гейт 1 — границы диффа

Команда (фон; полный лог `/tmp/datacluster-stage10-checks/gate-boundaries.log`, `EXIT=0`):

```
git diff --name-status 64ca91d -- arch/ src/ deploy/ docker/
git diff --name-status 64ca91d -- src/DataCluster.EtcdNode.* src/DataCluster.StartupPanel.* src/DataCluster.Shared.* ... deploy docker frontend   # чужие области из §6 п.1
git diff --name-status 64ca91d -- docs/superpowers/2026-12-20-etcd-gateway/stage-10
git status --short
git diff --check
```

Результат:

- `git diff --name-status 64ca91d -- arch/ src/ deploy/ docker/` — **44 пути**: `11 A`, `2 D`, `31 M`; по группам: 2 `arch/` (`01-architecture.md` M, `02-etcd-contract.md` M), 19 production `src/` (17 M/A + 2 D: `WorkerEndpointsParser.cs`, `Parsing/WorkerEndpointsParserTests.cs`), 18 unit-тестов `src/tests/DataCluster.AdminPanel.UnitTests/`, 5 integration-тестов `src/tests/DataCluster.AdminPanel.IntegrationTests/` (`DiscoveryIntegrationTests.cs` A, `FakeEtcdNodeAgent.cs` M, `CertChecksIntegrationTests.cs` M, `EtcdSnapshotIntegrationTests.cs` M, `WorkerApiIntegrationTests.cs` M). Список построчно совпадает с перечнем §6 п.1 плана (2 канон + 19 production + 18 unit + 5 integration = 44).
- `deploy/`, `docker/` — пусто; чужие области (`src/DataCluster.EtcdNode.*`, `src/DataCluster.StartupPanel.*`, `src/DataCluster.Shared.*`, `EtcdSnapshot.cs`, `SnapshotBuilder.cs`, `SnapshotStore.cs`, `EtcdOptions.cs`, `WorkerApiOptions.cs`, `AdminPanelEnvironmentSource.cs`, `appsettings.json`, `Api/Https|Auth|Inspection|Operations`, `PanelSettingsStore.cs`, `EtcdHealthCheck.cs`, неизменённые integration-тесты `EtcdContainerFixture`/`HttpsIntegrationTests`/`AuthIntegrationTests`/`ApiGuardIntegrationTests`/`HealthzIntegrationTests`, `deploy`, `docker`, `frontend`) — пусто.
- Документы этапа: `plan.md`, `review.md`, `task-0-report.md`…`task-5-report.md` добавлены (A), плюс untracked `task-6-report.md`; других файлов в `stage-10/` нет. Чужой untracked `src/.idea/` не трогался.
- `git diff --check` — пусто, `diff_check_exit=0`; проверка нового отчёта `git diff --no-index --check /dev/null .../task-6-report.md` — замечаний по пробелам нет (код 1 ожидаем: есть различия нового файла).

## 3. Гейт 2 — grep-гейты канона/кода

Команда (фон; полный лог `/tmp/datacluster-stage10-checks/gate-grep-canon-code.log`, `EXIT=0`; перепроверка `Program.cs` — `/tmp/datacluster-stage10-checks/gate-grep-program-ere.log` и `gate-grep-program-recheck.log`):

| Проверка §6 п.2 | Факт | Итог |
|---|---|---|
| `grep -n 'интервал опроса фиксирован' arch/adminpanel/02-etcd-contract.md` | строка 88, 1 совпадение | ✅ |
| `grep -n 'невалидные элементы' arch/adminpanel/02-etcd-contract.md` | строка 100, 1 совпадение (≥1) | ✅ |
| `grep -n 'читаются из env один раз при старте' arch/adminpanel/01-architecture.md` | строка 93, 1 совпадение | ✅ |
| `grep -n 'AdminPanel:Api:Tls' arch/adminpanel/01-architecture.md` | строка 123, 1 совпадение (≥1) | ✅ |
| `grep -rn 'вопрос 8\.1\|вопрос 8\.2' arch/adminpanel/01-architecture.md arch/adminpanel/02-etcd-contract.md` | пусто (`rc=1`) | ✅ |
| `grep -rn 'WorkerEndpointsParser' src/` | пусто (`rc=1`) | ✅ |
| `grep -rn 'OwnClient' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd` | пусто (`rc=1`) | ✅ |
| `grep -rn '"/etcd/api/"' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd` | пусто (`rc=1`) | ✅ |
| `grep -rn 'new WorkerTlsHandler(' src/` | `Program.cs:58–59` (один аргумент `WorkerTlsMaterial`), тесты: `DiscoveryIntegrationTests.cs:53,83` (`material`), `WorkerApiIntegrationTests.cs:51` (`material`), `:78` (`wrongMaterial`) — везде один аргумент, второго `ISnapshotStore` нет | ✅ |
| `grep -n 'TimeSpan.FromSeconds(5)' src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryPoller.cs` | строка 24, 1 совпадение | ✅ |
| `grep -rn 'Thread.Sleep\|Task.Delay' src/DataCluster.AdminPanel.*` | пусто (`rc=1`) | ✅ |
| `grep -n 'Configure<ApiOptions>\|Configure<ApiTlsOptions>\|AddHostedService(sp => sp.GetRequiredService<DiscoveryPoller>)' src/DataCluster.AdminPanel.Api/Program.cs` | исходная combined-команда BSD grep напечатала только строки 32 и 33 (2 из 3); отдельная проверка (`grep -n 'AddHostedService...'`) и ERE-проверка подтверждают строку 44 `AddHostedService(sp => sp.GetRequiredService<DiscoveryPoller>())` — присутствуют все 3 шаблона (`32`, `33`, `44`) | ✅ (оракул — отдельные проверки; см. `gate-grep-program-*.log`) |
| `grep -n 'ServerCaPem\|ClientCertificate' src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs` | строки 19, 28 — используются из `WorkerTlsMaterial` | ✅ |
| `grep -n 'ISnapshotStore' src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs` | пусто (`rc=1`) | ✅ |
| `grep -n 'ADMINPANEL_API__TLS__CLIENT_CERT\|ADMINPANEL_API__TLS__CLIENT_KEY\|ADMINPANEL_API__TLS__CLIENT_CA_PEM' arch/adminpanel/01-architecture.md` | строки 84 (`CLIENT_CA_PEM`), 114 (`CLIENT_CERT`, `CLIENT_KEY`), 115 (`CLIENT_CA_PEM`) — все три присутствуют | ✅ |
| `git diff 64ca91d -- arch/` | только `arch/adminpanel/01-architecture.md` (M) и `arch/adminpanel/02-etcd-contract.md` (M) | ✅ |

## 4. Гейт 3 — Release-сборка

Команда (фон; полный лог `/tmp/datacluster-stage10-checks/gate-build-release.log`, 31 строка; сводка — `gate-build-release-summary.log`):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage10-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-build-release.log
```

Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `Прошло времени 00:00:02.55`, `EXIT=0`. Собраны все 22 проекта решения, включая `DataCluster.AdminPanel.Api`, `DataCluster.AdminPanel.UnitTests`, `DataCluster.AdminPanel.IntegrationTests`, `DataCluster.E2ePrepare`. Restore прошёл штатно (инфраструктурный обход NuGet не понадобился).

## 5. Гейт 4 — юнит-серии

Все 7 серий запущены отдельными командами `dotnet test ... -c Release --no-build` последовательно (фон), каждая со своим логом `/tmp/datacluster-stage10-checks/gate-unit-<Имя>.log` и `EXIT=$?` в конце; env-префикс — литерально перед каждой командой (тот же набор, что в §4 плана §6 п.3: `NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`, `DOCKER_CONFIG`, `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`). Сборка перед сериями — отдельной командой (гейт 3); между сериями production-код не менялся.

| Серия (лог) | Строка итога | EXIT |
|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` (`gate-unit-DataCluster.Shared.Etcd.UnitTests.log`) | `Passed!  - Failed:     0, Passed:   126, Skipped:     0, Total:   126, Duration: 930 ms` | 0 |
| `DataCluster.EtcdNode.UnitTests` (`...EtcdNode.UnitTests.log`) | `Passed!  - Failed:     0, Passed:   511, Skipped:     0, Total:   511, Duration: 20 s` | 0 |
| `DataCluster.Shared.Core.UnitTests` (`...Shared.Core.UnitTests.log`) | `Passed!  - Failed:     0, Passed:    70, Skipped:     0, Total:    70, Duration: 8 s` | 0 |
| `DataCluster.Shared.Docker.UnitTests` (`...Shared.Docker.UnitTests.log`) | `Passed!  - Failed:     0, Passed:    82, Skipped:     0, Total:    82, Duration: 2 s` | 0 |
| `DataCluster.Shared.Metrics.UnitTests` (`...Shared.Metrics.UnitTests.log`) | `Passed!  - Failed:     0, Passed:    28, Skipped:     0, Total:    28, Duration: 195 ms` | 0 |
| `DataCluster.AdminPanel.UnitTests` (`...AdminPanel.UnitTests.log`) | `Passed!  - Failed:     0, Passed:   122, Skipped:     0, Total:   122, Duration: 3 s` | 0 |
| `DataCluster.StartupPanel.UnitTests` (`...StartupPanel.UnitTests.log`) | `Passed!  - Failed:     0, Passed:   111, Skipped:     0, Total:   111, Duration: 11 s` | 0 |

Сверка (`grep -nE '^(Passed|Failed)!' .../gate-unit-*.log` и производные проверки — `/tmp/datacluster-stage10-checks/gate-unit-direct-check.log`): ровно 7 строк `Passed!` в 7 логах серий (по одной на лог), строк `Failed!` нет; числа совпадают с ожидаемыми §6 п.4 плана: 126, 511, 70, 82, 28, **122**, 111; в каждом логе `Skipped: 0`, `Failed: 0`, `EXIT=0`. (В `gate-unit-*.log`-glob также попадают вспомогательные `gate-unit-summary.log`/`gate-unit-direct-check.log` без строк `Passed!`/`EXIT=` — они не являются логами серий; в `gate-unit-direct-check.log` проверка `grep -cE '^Passed!'` по каждому из 7 логов серий = 1, по вспомогательным = 0.)

## 6. Гейт 5 — `DataCluster.E2ePrepare` (три образа)

Команда по плану (фон; лог `/tmp/datacluster-stage10-checks/gate-e2eprepare.log`):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage10-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-e2eprepare.log
```

**Попытка 1 — инфраструктурный отказ (не дефект кода), `EXIT=134`.** Полный лог сохранён как `/tmp/datacluster-stage10-checks/gate-e2eprepare-attempt1.log`:

- `[PHASE] e2e-prepare: building static assets (publish + docker image)…`;
- `[PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: dotnet publish EtcdNode.App self-contained linux-arm64 (host)…`;
- `Unhandled exception. System.ApplicationException: dotnet publish .../src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj -c Release -r linux-arm64 --self-contained -o .../artifacts/e2e/etcdnode --nologo /nodeReuse:false → 1` (`Program.cs:303`, `EnsureEtcdNodeImageAsync` строка 75).

Причина — из лога самого publish-процесса `/tmp/datacluster-e2e-static-process-fallback-89379-etcdnode-publish.log` (копия — `gate-e2eprepare-attempt1-etcdnode-publish.log`):

```
error : Access to the path '/Users/demakaev/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0' is denied.
error :   Operation not permitted
```

`dotnet publish --self-contained -r linux-arm64` требует RID-пакеты `microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` и `microsoft.netcore.app.runtime.linux-arm64/11.0.0`; в `~/.nuget/packages` для 11.0.0 их нет/запись запрещена (в наличии только 10.0.x), поэтому restore падает с `Operation not permitted`. Это предусмотренный §6 п.5 плана известный инфраструктурный обход этапа 7.

**Инфраструктурный обход (только `/tmp`, файлы репозитория/версии пакетов не меняются):** `cp -R /tmp/datacluster-stage7-checks/nuget-packages /tmp/datacluster-stage10-checks/nuget-packages` (332 МБ, 24 пакета, включая оба `*.runtime.linux-arm64/11.0.0`; лог копирования — `/tmp/datacluster-stage10-checks/e2eprepare-workaround-copy.log`), к команде добавлен `NUGET_PACKAGES=/tmp/datacluster-stage10-checks/nuget-packages`. Точная команда попытки 2:

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch NUGET_PACKAGES=/tmp/datacluster-stage10-checks/nuget-packages DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage10-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-e2eprepare.log
```

**Попытка 2 — успех, `EXIT=0`, 54 с.** Полный лог — `/tmp/datacluster-stage10-checks/gate-e2eprepare.log` (16 строк):

```
[PHASE] e2e-prepare: building static assets (publish + docker image)…
14:29:29 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: dotnet publish EtcdNode.App self-contained linux-arm64 (host)…
14:29:37 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: publish ready in 8 s — docker build (context root)…
14:29:42 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: ready in 5 s
14:29:42 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: dotnet publish StartupPanel.Api self-contained linux-arm64 (host)…
14:29:47 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: publish ready in 5 s — docker build (context root)…
14:29:51 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: ready in 5 s
14:29:51 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: npm ci (host)…
14:29:53 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: npm ci ready in 2 s — npm run build (host)…
14:29:55 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: SPA build ready in 2 s — dotnet publish (host)…
14:30:01 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: publish ready in 6 s — docker build (context root)…
14:30:23 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: ready in 22 s
14:30:23 [PHASE] e2e-static: service probe image 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21: docker image inspect…
14:30:23 [PHASE] e2e-static: service probe image 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21: already present in 0 s
[PHASE] e2e-prepare: done in 54 s — tests can be run
EXIT=0
```

Подтверждение образов (`/tmp/datacluster-stage10-checks/e2eprepare-progress-probe2.log`, `docker images --filter 'reference=datacluster/*'`): `datacluster/adminpanel:dev` (`f8d17edd38ed`), `datacluster/etcdnode:dev` (`ba5ed79cb299`), `datacluster/startup-panel:dev` (`8fd367f022bd`). Все три образа собраны на хосте (publish/npm — на хосте, в образ — только `COPY` артефактов), вывод с `[PHASE]` и таймингом; образ service-probe `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` уже локально. Повторный прогон `E2ePrepare` не требовался; после попытки 1 код/файлы репозитория не менялись, только добавлен `NUGET_PACKAGES` в `/tmp` и скопирован кэш пакетов в `/tmp`.

## 7. Гейт 6а — `AdminPanel.IntegrationTests`

Команда (фон; лог `/tmp/datacluster-stage10-checks/gate-integration-adminpanel.log`, 5 строк):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-integration-adminpanel.log
```

Результат: `Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 3 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=0` — **9 passed / 0 failed / 0 skipped** (7 прежних + 2 новых `DiscoveryIntegrationTests`). Строка `Failed!` отсутствует, `Skipped: 0`. Длительность 3 с (< 60 с), фаз `[PHASE]`/«долго» нет; тест запущен и завершился, признаков зависания нет.

**Телеметрия и зачистка (до/после):**

- До серии (`pre-integration-adminpanel-state.log`, 17:30:50): контейнеры — только чужие `some-postgres`, `some-redis`; сети — только `bridge`/`host`/`none`; каталогов `/tmp/datacluster-adminpanel-it-*` — 126 (накопленные прошлыми прогонами).
- После серии (`post-integration-adminpanel-cleanup.log`, `post-integration-adminpanel-telemetry.log`, 17:31:21–17:31:31): новых каталогов ровно **6** — `dcadm-41c5cb3272d6`, `72a5afdeb239`, `a932e41326ae`, `b8782637066f`, `dc0da25214aa`, `efd68c71fbbb` (итого 132 = 126 + 6). В каждом `reason.txt = success`, сняты и лежат до удаления: `docker-inspect.txt` (~8 КБ), `docker-logs.txt` (~9.4 КБ), `docker-network-ls.txt`, `docker-ps.txt`, `docker-rm.txt`, `docker-volume-ls.txt`, `environment.txt`. Два новых discovery-теста работают на in-process Kestrel-агентах и docker-артефактов не создают, как и в задаче 5.
- После серии: `docker ps -a` — только чужие `some-postgres`/`some-redis` (не трогались); `docker ps -a --filter name=dcadm-` — пусто; `docker network ls` — только `bridge`/`host`/`none`; `docker network ls --filter name=datacluster` — пусто; `docker volume ls --filter name=dcadm` и `--filter name=datacluster` — пусто; именованных томов прогона нет. Own-only teardown фикстуры отработал штатно, ручная зачистка/`docker rm -f`/prune не потребовались.

## 8. Гейт 6б — `EtcdNode.IntegrationTests` (регрессия)

Команда (фон; лог `/tmp/datacluster-stage10-checks/gate-integration-etcdnode.log`, 5 строк; запущена после чистой зачистки AdminPanel-серии):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage10-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-checks/gate-integration-etcdnode.log
```

Результат: `Passed!  - Failed:     0, Passed:    93, Skipped:     0, Total:    93, Duration: 4 m 20 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0` — **93 passed / 0 failed / 0 skipped**. Строки `Failed!` нет, `Skipped: 0`. Длительность 4 м 20 с (< 5 мин), запуск подтверждён в течение первых секунд (лог `...Тестовый запуск для ...`, 2 matched pattern); в ходе прогона снимались read-only пробы прогресса (`etcdnode-it-progress-probe*.log`): сценарии сменяются (контейнеры `svc-valid-tick`, `etcd-node-1/2`, затем owns3+etcdnode-сценарий, затем `reverent_cohen`), тест не завис; перезапуски/`Exited (137)` отдельных узлов — штатное поведение сценариев (проверяется восстановление/членство), не ошибки. Успешное завершение через 4 м 20 с это подтверждает. Повторных запусков упавших тестов не было.

**Телеметрия и зачистка:**

- До серии (`pre-integration-etcdnode-state.log`, `pre-integration-etcdnode-volumes.log`): контейнеры — только чужие `some-postgres`/`some-redis`; сети — `bridge`/`host`/`none`; каталогов `/tmp/datacluster-etcd*` — 187 (накоплено прошлыми прогонами); снят полный список томов (243 строки `docker volume ls` = шапка + 241 анонимный + именованный `pgw-panel-secrets`).
- Телеметрия прогона снята до удаления (`post-integration-etcdnode-cleanup.log`): новых артефактов ровно **4**:
  - `/private/tmp/datacluster-etcdl-it-fa486eba` — `node1-fa486eba.log` (706 594 Б), `node2-fa486eba.log` (103 236 Б), `node3-fa486eba.log` (130 571 Б);
  - `/private/tmp/datacluster-etcdn-it-508f56c3` — `node1.log` (1 551 887 Б), `node2.log` (646 110 Б), `node3.log` (233 423 Б);
  - `/private/tmp/datacluster-etcdn-services-8d21d9cd` — 12 файлов: inspect+log для `etcdn-svc-8d21d9cd-foreign`, `-node1`, `-node2`, `-node3`, `-svc-valid-tick-1` (например, `node1.inspect.json` 19 637 Б, `node1.log` 196 342 Б, `node2.log` 260 288 Б, `node3.log` 96 035 Б);
  - `/private/tmp/datacluster-etcds-it-6d652d23` — `node-a-3.log` (136 040 Б).
  Артефакты этих EtcdNode-фикстур — логи/inspect (файла `reason.txt` в них не предусмотрено, в отличие от AdminPanel-фикстуры); телеметрия зафиксирована в полном логе до удаления. Новых каталогов других EtcdNode-фикстур (`etcdm-it-*` и т. п.) нет.
- Сразу после выхода `dotnet test` (`post-integration-etcdnode-cleanup.log`, 17:36:21) контейнеры сценариев уже удалены; `testcontainers-ryuk-a1676dab-6990-4898-b5a0-4dbc72b48c64` ещё завершался; сети — только `bridge`/`host`/`none`.
- Повторная проверка в 17:36:55 (`post-integration-etcdnode-followup.log`): `docker ps -a` — только чужие `some-postgres`/`some-redis`; `docker ps -a --filter name=etcdn` и `--filter name=testcontainers-ryuk` — пусто; `docker network ls` — только `bridge`/`host`/`none`. Именованных томов прогона нет: `docker volume ls --filter name=datacluster|etcdn|dcadm|etcd-node-` — пусто.
- **Наблюдение и own-only добор:** при сравнении `docker volume ls` до/после нашлись 2 новых **анонимных** тома с меткой `com.docker.volume.anonymous` (без имени): `82be2778…` и `ad744ef7…`, созданы `2026-12-24T14:34:44Z` в окне прогона EtcdNode-регрессии (Docker сам создаёт их для контейнеров без явного mount; фикстуры EtcdNode создают/удаляют свои именованные `…-data`/`…-snapshots`, они удалены и в фильтрах отсутствуют). Чужие объекты не трогались; удалены только эти два собственных анонимных тома прогона (`docker volume rm <оба id>`, `volume_rm_exit=0`, `post-integration-etcdnode-own-volume-cleanup.log`, 17:37:30). После этого `diff` полного списка томов до/после серии пуст (`diff_after_rc=0`, 243 строки = шапка + 241 анонимный historical + `pgw-panel-secrets` не изменились), контейнеры — только чужие `some-postgres`/`some-redis`, сети — только `bridge`/`host`/`none`, фильтры томов пусты. Ручной `docker rm -f`/`prune` не применялся.

## 9. Гейт 7/8 — зачистка, телеметрия, бюджеты/скипы/секреты/TODO

Полная сводка — `/tmp/datacluster-stage10-checks/gate8-final.log` (17:37:49), бюджетов/секретов/TODO — `gate-budget-skips-secrets-todo.log`.

1. **Зачистка/телеметрия:** см. §7 и §8. После каждой серии дождались финальной строки `Passed!` и `EXIT=0`; свои контейнеры/сети удалены teardown фикстур (собственных именованных томов нет), телеметрия снята до удаления; после AdminPanel и EtcdNode серий в docker не осталось объектов прогона (у EtcdNode дополнительно удалены 2 собственных анонимных тома прогона, см. §8), чужие `some-postgres`/`some-redis` не тронуты. Страховочный ручной `docker rm -f`/`prune` не требовался.
2. **Бюджеты:** `git diff 64ca91d -- src/DataCluster.AdminPanel.Api/appsettings.json src/DataCluster.AdminPanel.Etcd/EtcdOptions.cs src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiOptions.cs src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs` — пусто (`budget_diff_rc=0`); новых численных бюджетов/ключей нет: интервал discovery — канонические 5 с (только `DiscoveryPoller.Interval`, см. §3), HTTP-таймаут discovery — существующий `WorkerApiOptions.TimeoutSec` (10 с), etcd gateway — существующий `RequestTimeoutSeconds` (2 с), опции/`appsettings`/`AdminPanelEnvironmentSource` не менялись.
3. **Скипы/фейлы/EXIT:** в 9 логах серий (7 unit + 2 integration) по одной строке `Passed!`: 126, 511, 70, 82, 28, **122**, 111 и **9**, **93**; `Failed: 0`, `Skipped: 0` в каждом, `Failed!`/больных `Skipped > 0` нет (`bad_rc=1` — проверка `Failed: +[1-9]|Skipped: +[1-9]` пуста); `EXIT=0` у всех 9 серий, а также у Release-сборки (`gate-build-release.log:31`) и `E2ePrepare` (`gate-e2eprepare.log:16`). Скипов нет.
4. **TODO/FIXME:** `git diff 64ca91d -- src | grep -nE '^\+.*(TODO|FIXME)'` — пусто (`todo_rc=1`).
5. **Секреты в логах:** в `WorkerTlsMaterial.cs` только фиксированные warning-сообщения без PEM/исключения (`:24`, `:33` — «ADMINPANEL_API__TLS__CLIENT_CERT/CLIENT_KEY is incomplete/broken — mTLS client certificate is not used»); в `DiscoveryPoller.cs` — `LogInformation("discovery poll recovered ({Count} endpoints)", parsed.Endpoints.Count)` (`:82`) и `LogWarning("discovery poll failed — last known list kept ({Count} endpoints): {Reason}", store.Current.Count, reason)` (`:105–107`), где `reason` — только фиксированные строки: «AdminPanel:Api:Endpoints is not set or invalid», «no candidates», «HTTP <код>», «discovery response is not a JSON array», «transport error», «request timeout» (`:48,57,67,74,88,92`); тела/URL/PEM/исключения не логируются. Шаблонов `{Cert}`/`{Key}`/`{Pem}` в этих файлах нет (`template_rc=1`). В `Program.cs` единственный warning — про пустой `wwwroot` (`:103`); `CertificateCheckService` не логирует cert/key/материал; в `DiscoveryPoller`/`WorkerTlsMaterial` секретов нет. (Широкая grep-проверка по именам свойств `ClientCert`/`ClientKey`/`ClientCaPem` в §6 п.8 находит только использования свойств в коде загрузки материала, не в аргументах логов.)
6. **`git diff --check`:** пусто, `diff_check_exit=0`; замечаний по пробелам в новом отчёте нет.

## 10. Итог, изменённые файлы, не проверено

**Изменённые файлы:** только новый untracked-файл отчёта:

```
?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-6-report.md
```

`git status --short` — только этот файл; tracked-дифф относительно `64ca91d` не менялся и остаётся ровно 44 пути §6 п.1 (2 `arch/` + 19 production `src/` + 18 unit + 5 integration); `deploy/`/`docker/`/`frontend/` и чужие области — пусто; `git diff --check` чист; коммит не делался (закоммитит лид). Телеметрия/логи — только в `/tmp/datacluster-stage10-checks/` и `/tmp/datacluster-e2e-static-process-fallback-89492-*.log` (в репозиторий не добавлялись).

**Итог:** задача 6 выполнена — все гейты §6 пройдены на свежем Release без изменения кода:

- границы диффа: 44 пути, чужие области пусты, `git diff --check` чист;
- grep-гейты канона/кода: все ожидаемые совпадения/пустоты подтверждены (по `Program.cs` combined-BRE grep BSD напечатал 2 строки, отдельная и ERE-проверки подтвердили все 3: `Configure<ApiOptions>` :32, `Configure<ApiTlsOptions>` :33, `AddHostedService(sp => sp.GetRequiredService<DiscoveryPoller>())` :44);
- Release-сборка `src/DataCluster.slnx`: `Сборка успешно завершена`, 0 ошибок / 0 предупреждений, `EXIT=0`;
- юнит-серии `--no-build`: Shared.Etcd **126**, EtcdNode **511**, Shared.Core **70**, Shared.Docker **82**, Shared.Metrics **28**, AdminPanel **122**, StartupPanel **111** — все `Failed: 0 / Skipped: 0 / EXIT=0`;
- `DataCluster.E2ePrepare`: три образа (`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`) + service-probe, `[PHASE]` с таймингом, 54 с, `EXIT=0` (попытка 1 — инфраструктурный `Access denied` к `~/.nuget/packages/...runtime.linux-arm64/11.0.0`; обход только в `/tmp`: копия кэша пакетов stage7 в `/tmp/datacluster-stage10-checks/nuget-packages` и `NUGET_PACKAGES=...` в команде; версии/файлы репозитория не менялись);
- интеграционные серии `--no-build`: `AdminPanel.IntegrationTests` **9/0/0** (`EXIT=0`, 6 артефактов телеметрии, docker чист), регрессия `EtcdNode.IntegrationTests` **93/0/0** (`EXIT=0`, 4 артефакта телеметрии, 2 собственных анонимных тома прогона удалены own-only, docker чист);
- бюджеты/скипы/секреты/TODO — без нарушений; ручных правок кода/тестов/бюджетов не было.

**Не проверено / вне задачи 6:**
- реальный живой контур из docker-контейнеров EtcdNode, приём env от `e-services`/seed, discovery по живым/умершим агентам и перевыпуск клиентского серта — этап 13 (как в §7 плана);
- фоновый цикл `DiscoveryPoller.ExecuteAsync` (`PeriodicTimer` 5 с) в живом процессе не наблюдался: тесты вызывают `PollOnceAsync`; константа интервала и юнит-факты — задача 3;
- прогон приёмочной панели старта/самого compose-контура не входит в задачу 6 (гейты этапа 10 — только перечисленные серии); ревью этапа и коммит — за лидом;
- нестабильных тестов в этом прогоне не выявлено; упавших тестов не было, перезапусков тестов не выполнялось (повтор `E2ePrepare` — только после инфраструктурного обхода NuGet, см. §6).
