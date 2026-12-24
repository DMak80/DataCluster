# Этап 10 — пост-мерж проверка ветки `feat-etcd-gateway` (объединённое состояние после мержа трека B `feat-adminpanel`) — отчёт

- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`, ветка `feat-etcd-gateway`.
- Объединённое состояние: на старте HEAD `91526d84775176a68fd38506338e2e1dbc4e6aec` — `Merge branch 'feat-adminpanel' into feat-etcd-gateway`; в ходе прогона HEAD дошёл до `6215c8bd8ef8c5c3455060c9be79f05e487c0e30` (закоммичен только `stage-9/plan.md`, `src` не менялся — см. §3 и §8).
- Каталог артефактов/логов: `/tmp/datacluster-post-merge-gates/`.
- Код, тесты, канон и бюджеты не меняются; коммит не делается. Единственный создаваемый файл — этот отчёт.
- Статус: выполнено; все прогоны зелёные (`EXIT=0`, `Failed: 0`, `Skipped: 0`), `git diff --check` чист, зачистка без остатков. Единственное расхождение — счётчик `StartupPanel.UnitTests` **131** против эталона **111**, причина разобрана в §3/§7 (база ветки `feat-etcd-gateway` содержит +20 тестов этапа 8); вердикт по эталону — за лидом. Коммит не делался.

## Чек-лист

- [x] Исходное состояние worktree/HEAD/окружения зафиксировано
- [x] Каркас отчёта создан
- [x] Release-сборка `src/DataCluster.slnx` — 0 ошибок / 0 предупреждений, `EXIT=0`
- [x] Семь юнит-серий `--no-build` — все `EXIT=0`, `Failed: 0`, `Skipped: 0`; счётчики: 126, 511, 70, 82, 28, 122, **131** (StartupPanel — расхождение с эталоном 111, разобрано в §3/§7)
- [x] `DataCluster.E2ePrepare` — три образа, `[PHASE]`, `EXIT=0`
- [x] `AdminPanel.IntegrationTests --no-build` — 9/0/0, телеметрия/зачистка
- [x] `EtcdNode.IntegrationTests --no-build` — 93/0/0, телеметрия/зачистка
- [x] Сверка счётчиков с эталоном выполнена: 8 из 9 совпали; `StartupPanel unit` факт **131** против эталона 111 — расхождение разобрано в §3/§7, требуется подтверждение эталона лидом
- [x] `git diff --check` — чисто (`diff_check_exit=0`; у нового отчёта пробельных замечаний нет)
- [x] Зачистка/телеметрия после каждой серии
- [x] Итог и непроверенное зафиксированы

## 1. Исходное состояние

Полный лог — `/tmp/datacluster-post-merge-gates/02-baseline.log` (`EXIT=0`).

- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`, ветка `feat-etcd-gateway`.
- HEAD `91526d84775176a68fd38506338e2e1dbc4e6aec` — `91526d8 Merge branch 'feat-adminpanel' into feat-etcd-gateway` (родители/история: `5c0f067` — код-ревью этапа 10, `6d9e190` — гейты задача 6, …).
- `git status --short` на старте: ` M docs/superpowers/2026-12-20-etcd-gateway/stage-9/plan.md`, `?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/post-merge-report.md` (созданный каркас этого отчёта), `?? docs/superpowers/2026-12-20-etcd-gateway/stage-9/review.md`, `?? src/.idea/`. Чужие изменения/untracked не трогались.
- `dotnet --version` — `11.0.100`.
- Docker до прогонов: контейнеры — только чужие `some-postgres`, `some-redis`; сети — только `bridge`/`host`/`none`; `docker volume ls` — 243 строки (сохранено в `/tmp/datacluster-post-merge-gates/pre-volumes.log`); каталогов `/tmp/datacluster-adminpanel-it-*` — 132, `/tmp/datacluster-etcd*` — 191.
- Процессов `dotnet`/`npm`/`vstest`/`testhost` на старте нет — тяжёлые прогоны не пересекались.
- Подготовлен каталог артефактов `/tmp/datacluster-post-merge-gates/`: `docker-config/cli-plugins` → `~/.docker/cli-plugins`, `nuget-http-cache`, `nuget-plugins-cache`, `nuget-scratch`.
- Env-префикс при каждой команде сборки/тестов (литерально, не `export`):
  `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-post-merge-gates/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-post-merge-gates/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

## 2. Release-сборка

Команда (фон; полный лог `/tmp/datacluster-post-merge-gates/gate-build-release.log`, 44 строки):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-post-merge-gates/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-post-merge-gates/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-post-merge-gates/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-post-merge-gates/gate-build-release.log
```

Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `Прошло времени 00:00:09.29`, `EXIT=0`. Восстановлены 9 из 22 проектов, собраны все проекты решения (включая AdminPanel.*, EtcdNode.*, StartupPanel.*, Shared.*, DataCluster.E2ePrepare); restore прошёл штатно, инфраструктурный обход NuGet на сборке не понадобился.

## 3. Юнит-серии

Все 7 серий запущены последовательно (фон) отдельными командами `dotnet test <csproj> -c Release --no-build`, каждая со своим логом `/tmp/datacluster-post-merge-gates/gate-unit-<Имя>.log` и `EXIT=$?` в конце; env-префикс — литерально перед каждой командой (тот же набор, что в §2). Сводная проверка — `/tmp/datacluster-post-merge-gates/04-unit-summary.log` (`EXIT=0`).

| Серия (лог) | Строка итога | EXIT | Эталон |
|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | `Passed!  - Failed:     0, Passed:   126, Skipped:     0, Total:   126, Duration: 934 ms` | 0 | 126 ✅ |
| `DataCluster.EtcdNode.UnitTests` | `Passed!  - Failed:     0, Passed:   511, Skipped:     0, Total:   511, Duration: 18 s` | 0 | 511 ✅ |
| `DataCluster.Shared.Core.UnitTests` | `Passed!  - Failed:     0, Passed:    70, Skipped:     0, Total:    70, Duration: 8 s` | 0 | 70 ✅ |
| `DataCluster.Shared.Docker.UnitTests` | `Passed!  - Failed:     0, Passed:    82, Skipped:     0, Total:    82, Duration: 2 s` | 0 | 82 ✅ |
| `DataCluster.Shared.Metrics.UnitTests` | `Passed!  - Failed:     0, Passed:    28, Skipped:     0, Total:    28, Duration: 180 ms` | 0 | 28 ✅ |
| `DataCluster.AdminPanel.UnitTests` | `Passed!  - Failed:     0, Passed:   122, Skipped:     0, Total:   122, Duration: 3 s` | 0 | 122 ✅ |
| `DataCluster.StartupPanel.UnitTests` | `Passed!  - Failed:     0, Passed:   131, Skipped:     0, Total:   131, Duration: 15 s` | 0 | 111 ❌ (факт 131) |

Проверка (`04-unit-summary.log`): ровно по одной строке `Passed!` в каждом из 7 логов, `Failed: 0` и `Skipped: 0` в каждом, `EXIT=0` у всех 7, строк `Failed!`/`Failed: >0`/`Skipped: >0` нет (`bad_grep_rc=1`). Все тесты запустились и завершились; зависаний нет. Падений тестов нет; расхождение только по числу прошедших тестов StartupPanel.

**Разбор расхождения StartupPanel (111 → 131), лог `/tmp/datacluster-post-merge-gates/06-merge-count-analysis.log`:**

- На момент старта проверки HEAD был `91526d8` (`Merge branch 'feat-adminpanel' into feat-etcd-gateway`), родители мержа: `91526d8^1 = 4436b67` (ветка `feat-etcd-gateway`) и `91526d8^2 = 5c0f067` (ветка `feat-adminpanel`).
- `git diff --stat 91526d8^1 91526d8 -- src/tests/DataCluster.StartupPanel.UnitTests` — пусто: в объединённое состояние вошли тесты StartupPanel из `feat-etcd-gateway` без изменений.
- `git diff --stat 91526d8^2 91526d8 -- src/tests/DataCluster.StartupPanel.UnitTests` — 11 файлов, +378/−1: эталон 111 — счётчик ветки `feat-adminpanel`, где не было коммитов `10523d0` («Этап 8, задача 1: etcdPassword … + тесты») и `a038dda` («Этап 8, задача 2: временный CA и бутстрап-серт CN seed … + тесты 131») ветки `feat-etcd-gateway`; документация этапа 8 (`stage-8/task-3-report.md`, `stage-8/plan.md`, `stage-8/review.md`) уже фиксирует StartupPanel **131** на ветке `feat-etcd-gateway`.
- Итог: 131 — фактическое число тестов StartupPanel в объединённом состоянии (база ветки `feat-etcd-gateway`), а не падение/потеря тестов; код и тесты не менялись и не перезапускались, вопрос сверки эталона с лидом.

**Примечание о HEAD во время прогона:** в ходе проверки другой агент/лид закоммитил изменения `docs/.../stage-9/plan.md` — HEAD стал `6215c8bd8ef8c5c3455060c9be79f05e487c0e30` (один родитель `91526d8`, изменён только `stage-9/plan.md`). `git diff --name-status 91526d8 HEAD -- src` — пусто, поэтому сборка и все прогоны относятся к тому же исходному коду объединённого состояния; закоммиченный план этапа 9 не влияет на код.

## 4. `DataCluster.E2ePrepare`

Команда (фон; полный лог `/tmp/datacluster-post-merge-gates/gate-e2eprepare.log`, 16 строк; тайминги — `/tmp/datacluster-post-merge-gates/gate-e2eprepare.times`):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-post-merge-gates/nuget-scratch NUGET_PACKAGES=/tmp/datacluster-post-merge-gates/nuget-packages DOCKER_CONFIG=/tmp/datacluster-post-merge-gates/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-post-merge-gates/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-post-merge-gates/gate-e2eprepare.log
```

Результат: `[PHASE] e2e-prepare: done in 54 s — tests can be run`, `EXIT=0`. Все три образа собраны на хосте с `[PHASE]`-метками и таймингом:
- `datacluster/etcdnode:dev`: publish 9 s → docker build → ready in 5 s;
- `datacluster/startup-panel:dev`: publish 4 s → docker build → ready in 5 s;
- `datacluster/adminpanel:dev`: `npm ci` 2 s → SPA build 1 s → publish 6 s → docker build → ready in 21 s;
- service probe `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`: already present in 0 s.

**Инфраструктурный обход NuGet (только `/tmp`, файлы репозитория/версии пакетов не менялись):** предварительная проверка (`/tmp/datacluster-post-merge-gates/03-nuget-precheck.log`) показала, что в `~/.nuget/packages` отсутствуют RID-пакеты `microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` и `microsoft.netcore.app.runtime.linux-arm64/11.0.0` (нужны для self-contained publish `-r linux-arm64`), а среда работает в workspace-write sandbox (запись в `~/.nuget` вне workspace недоступна — та же инфраструктурная причина `Access denied` зафиксирована в `stage-10/task-6-report.md` §6). Поэтому кэш пакетов скопирован из существующего `/tmp/datacluster-stage10-checks/nuget-packages` в собственный `/tmp/datacluster-post-merge-gates/nuget-packages` (`cp -R`, 332 МБ, `EXIT=0`, лог `07-nuget-packages-copy.log`; оба runtime-пакета 11.0.0 в копии есть), и в команду добавлен `NUGET_PACKAGES=/tmp/datacluster-post-merge-gates/nuget-packages`. Попыток без обхода и падений E2ePrepare не было. Проверка наличия образов — `/tmp/datacluster-post-merge-gates/e2eprepare-images.log`.

## 5. `AdminPanel.IntegrationTests`

Команда (фон; полный лог `/tmp/datacluster-post-merge-gates/gate-integration-adminpanel.log`, 5 строк; тайминги — `gate-integration-adminpanel.times`: START 17:53:21, END 17:53:26 MSK):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-post-merge-gates/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-post-merge-gates/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-post-merge-gates/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-post-merge-gates/gate-integration-adminpanel.log
```

Результат: `Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 2 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=0` — **9 passed / 0 failed / 0 skipped**, совпадает с эталоном. Тест стартовал и завершился за 5 с; признаков зависания нет, фаз >60 с нет. Запуск — после E2ePrepare (образы проверены: `datacluster/adminpanel:dev` `539b59a8a637`, `datacluster/startup-panel:dev` `fc18f02933c8`, `datacluster/etcdnode:dev` `0ba0082ef569`), до серии снято состояние `/tmp/datacluster-post-merge-gates/pre-integration-adminpanel-state.log`.

**Телеметрия и зачистка (лог `/tmp/datacluster-post-merge-gates/post-integration-adminpanel-cleanup.log`, 17:53:36 MSK, `EXIT=0`):**

- До серии (`pre-integration-adminpanel-state.log`, 17:53:14): контейнеры — только чужие `some-postgres`, `some-redis`; сети — только `bridge`/`host`/`none`; `docker volume ls` — 243 строки; каталогов `/tmp/datacluster-adminpanel-it-*` — 132, `/tmp/datacluster-etcd*` — 191.
- После серии: новых каталогов `/tmp/datacluster-adminpanel-it-*` ровно **6** (`dcadm-04bed2c66332`, `24f971eccb19`, `3512a336a386`, `46dc54088369`, `647781904511`, `9ed4aa5fddc9`), всего 138 = 132 + 6; в каждом `reason.txt = success` (7 байт), сняты до удаления `docker-inspect.txt` (~8 КБ), `docker-logs.txt` (9414 Б), `docker-network-ls.txt` (164 Б), `docker-ps.txt` (721–1874 Б), `docker-rm.txt` (24 Б), `docker-volume-ls.txt` (18125 Б), `environment.txt` (514 Б). Каталогов `/tmp/datacluster-etcd*` осталось 191 (новых нет).
- `docker ps -a` — только чужие `some-postgres`/`some-redis`; `docker ps -a --filter name=dcadm-` — пусто; `docker network ls` — только `bridge`/`host`/`none`; `docker network ls --filter name=datacluster` — пусто; `docker volume ls --filter name=dcadm` и `--filter name=datacluster` — пусто; `diff` полного списка томов до/после — пусто (`diff_rc=0`, 243 строки). Own-only teardown фикстуры отработал штатно; ручная зачистка/`docker rm -f`/prune не потребовались.

## 6. `EtcdNode.IntegrationTests`

Команда (фон; полный лог `/tmp/datacluster-post-merge-gates/gate-integration-etcdnode.log`, 5 строк; тайминги — `gate-integration-etcdnode.times`: START 17:54:03, END 17:58:29 MSK):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-post-merge-gates/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-post-merge-gates/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-post-merge-gates/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-post-merge-gates/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-post-merge-gates/gate-integration-etcdnode.log
```

Результат: `Passed!  - Failed:     0, Passed:    93, Skipped:     0, Total:    93, Duration: 4 m 23 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0` — **93 passed / 0 failed / 0 skipped**, совпадает с эталоном. Серия запущена после чистой зачистки AdminPanel-серии (предсерийное состояние — `/tmp/datacluster-post-merge-gates/pre-integration-etcdnode-state.log`, 17:53:52 MSK).

**Контроль отсутствия зависания:** старт подтверждён в течение первых секунд (`Тестовый запуск для ...`, `A total of 1 test files matched...`, лог 2 строки до финала). Длительность 4 м 23 с (< 5 мин); снимались read-only пробы прогресса (полные выводы в `/tmp/datacluster-post-merge-gates/etcdnode-it-progress-probe{1,2,3}.log`):
- 17:55:32 — работает контейнер `clever_antonelli` (`datacluster/etcdnode:dev`), `testcontainers-ryuk-d3aa90e3-…`; новый каталог `/tmp/datacluster-etcdn-it-7e0068d0`;
- 17:56:55 — работает контейнер `fervent_wozniak` (`192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`), новый каталог `/tmp/datacluster-etcds-it-7942c1f9`;
- 17:58:09 — работают `owns3:dev` (`optimistic_yalow`) и три узла `node1/node2/node3-71177b81` (`datacluster/etcdnode:dev`), новый каталог `/tmp/datacluster-etcdn-services-1998a31b`.

Сценарии сменяются, тест не завис; принудительных остановок и перезапусков не было.

**Телеметрия и зачистка (логи `/tmp/datacluster-post-merge-gates/post-integration-etcdnode-cleanup.log` 17:58:41 MSK `EXIT=0`, `post-etcdnode-own-volume-inspect.log`, `post-integration-etcdnode-own-volume-cleanup.log` 17:59:00 MSK `EXIT=0`):**

- До серии (`pre-integration-etcdnode-state.log`, 17:53:52): контейнеры — только чужие `some-postgres`, `some-redis`; сети — только `bridge`/`host`/`none`; `docker volume ls` — 243 строки; каталогов `/tmp/datacluster-etcd*` — 191 (полный список — `pre-etcdnode-dirs.log`), `/tmp/datacluster-adminpanel-it-*` — 138.
- Сразу после серии (`post-integration-etcdnode-cleanup.log`, 17:58:41): контейнеры — только чужие `some-postgres`/`some-redis`; `docker ps -a --filter name=etcdn` и `--filter name=testcontainers-ryuk` — пусто; сети — только `bridge`/`host`/`none`, `--filter name=datacluster` — пусто. Новых артефактов `/tmp/datacluster-etcd*` ровно **4** (итого 195 = 191 + 4), телеметрия снята в teardown до удаления:
  - `/tmp/datacluster-etcdl-it-71177b81`: `node1-71177b81.log` (650 255 Б), `node2-71177b81.log` (100 418 Б), `node3-71177b81.log` (133 479 Б);
  - `/tmp/datacluster-etcdn-it-7e0068d0`: `node1.log` (1 043 521 Б), `node2.log` (1 228 454 Б), `node3.log` (227 459 Б);
  - `/tmp/datacluster-etcdn-services-1998a31b`: 12 файлов — `inspect.json` и `.log` для `foreign` (7 412 / 0 Б), `node1` (19 647 / 387 149 Б), `node2` (19 637 / 156 909 Б), `node3` (19 637 / 112 494 Б), `svc-foreign-api` (11 780 / 0 Б), `svc-foreign` (7 561 / 0 Б);
  - `/tmp/datacluster-etcds-it-7942c1f9`: `node-a-3.log` (97 410 Б).
  Каталогов `/tmp/datacluster-adminpanel-it-*` осталось 138 (новых нет); артефакты — logs/inspect (файла `reason.txt` у EtcdNode-фикстур нет), оставлены в `/tmp` как телеметрия прогона.
- Именованных томов прогона нет: `docker volume ls --filter name=etcdn`, `--filter name=datacluster`, `--filter name=dcadm` — пусто. Однако `diff` полного списка томов до/после (`pre-etcdnode-volumes.log` → `post-etcdnode-volumes.log`) показал **2 новых анонимных тома** прогона: `5031ad1050cb2ab2092de7c7de2d9d3b3b4c05dc0dc3b81cba9d803100318864` и `e7566246aaaa534f88c8b81f996a3e2650bd3b98d02d67e7a7f0bc88275ebb97` (строк стало 245). `docker volume inspect` (`post-etcdnode-own-volume-inspect.log`) подтвердил: оба созданы `2026-12-24T14:55:19Z` (= 17:55:19 MSK, внутри окна серии 17:54:03–17:58:29), метка `com.docker.volume.anonymous`, контейнеров, ссылающихся на них, нет. Это собственные анонимные тома серии (Docker создаёт их для контейнеров без явного mount); чужие тома не трогались. Выполнено own-only удаление ровно этих двух томов: `docker volume rm <оба id>` → `volume_rm_rc=0` (`post-integration-etcdnode-own-volume-cleanup.log`).
- После own-only добора (17:59:00): контейнеры — только чужие `some-postgres`/`some-redis`; сети — только `bridge`/`host`/`none`; `docker volume ls` — снова **243** строки; `diff` полного списка томов «до серии vs финал» — пусто (`diff_rc=0`); фильтры `etcdn`/`datacluster`/`dcadm` — пусто. Ручной `docker rm -f`/`prune` не применялся.

## 7. Сверка счётчиков

Источник — итоговые строки логов серий и сводная проверка `/tmp/datacluster-post-merge-gates/final-checks.log` (`EXIT=0`, 17:59:13 MSK). Во всех 9 сериях: `Failed: 0`, `Skipped: 0`, одна строка `Passed!` на лог, `EXIT=0`; строк `Failed!`/`Failed: >0`/`Skipped: >0` нет (`bad_rc=1`).

| Серия | Эталон | Факт | Итог |
|---|---:|---:|---|
| AdminPanel unit (`DataCluster.AdminPanel.UnitTests`) | 122 | 122 | ✅ |
| StartupPanel unit (`DataCluster.StartupPanel.UnitTests`) | 111 | **131** | ❌ расхождение (разобрано в §3: база ветки `feat-etcd-gateway` содержит 131 тест, +20 тестов этапов 8; эталон 111 — счётчик ветки `feat-adminpanel`) |
| EtcdNode unit (`DataCluster.EtcdNode.UnitTests`) | 511 | 511 | ✅ |
| EtcdNode integration (`DataCluster.EtcdNode.IntegrationTests`) | 93 | 93 | ✅ |
| AdminPanel integration (`DataCluster.AdminPanel.IntegrationTests`) | 9 | 9 | ✅ |
| Shared.Etcd (`DataCluster.Shared.Etcd.UnitTests`) | 126 | 126 | ✅ |
| Shared.Core (`DataCluster.Shared.Core.UnitTests`) | 70 | 70 | ✅ |
| Shared.Docker (`DataCluster.Shared.Docker.UnitTests`) | 82 | 82 | ✅ |
| Shared.Metrics (`DataCluster.Shared.Metrics.UnitTests`) | 28 | 28 | ✅ |

Итого: **8 из 9** эталонных счётчиков совпали; все прогоны при этом успешны (`Passed`, `Failed: 0`, `Skipped: 0`, `EXIT=0`). Единственное расхождение — `StartupPanel.UnitTests` 131 вместо 111; упавших, пропущенных или потерянных тестов нет, перезапусков и правок не было. Подтверждение эталонного числа для объединённой ветки (`131`) — за лидом.

## 8. `git diff --check`

Лог — `/tmp/datacluster-post-merge-gates/final-checks.log` (17:59:13 MSK):

- `git diff --check` — вывод пуст, `diff_check_exit=0` (tracked-изменений в worktree нет).
- `git diff --no-index --check /dev/null docs/superpowers/2026-12-20-etcd-gateway/stage-10/post-merge-report.md` — пробельных замечаний нет; `report_check_exit=1` ожидаем для нового файла (есть различия с `/dev/null`).
- `git status --short` на финале: `?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/post-merge-report.md` (этот отчёт), `?? docs/superpowers/2026-12-20-etcd-gateway/stage-9/review.md` (чужой untracked), `?? src/.idea/` (чужой untracked). Tracked-изменений и изменений кода/тестов/канона/бюджетов нет; чужие `stage-9/review.md` и `src/.idea/` не трогались.
- HEAD на финале — `6215c8bd8ef8c5c3455060c9be79f05e487c0e30` (один родитель `91526d8`, изменён только `docs/.../stage-9/plan.md` — коммит сделан не в рамках этой проверки); `git diff --name-status 91526d8 HEAD -- src` — пусто (`src_diff_rc=0`), `git diff --name-status 91526d8 HEAD -- src` подтверждает, что все прогоны относятся к одному и тому же коду объединённого состояния.

## 9. Зачистка и телеметрия

Сводка по всем действиям:

- **E2ePrepare (§4):** собраны/проверены три образа `datacluster/etcdnode:dev` (`0ba0082ef569`), `datacluster/startup-panel:dev` (`fc18f02933c8`), `datacluster/adminpanel:dev` (`539b59a8a637`); контейнеров/сетей/томов не создавал. Инфраструктурный обход NuGet — только копия кэша в `/tmp/datacluster-post-merge-gates/nuget-packages` (332 МБ), репозиторий не менялся.
- **AdminPanel.IntegrationTests (§5):** 6 новых артефактов `/tmp/datacluster-adminpanel-it-dcadm-*` с `reason.txt=success` и полным набором `docker-*`/`environment.txt`, снятыми до удаления; после серии docker чист, полный diff томов пуст.
- **EtcdNode.IntegrationTests (§6):** 4 новых артефакта `/tmp/datacluster-etcd*` (логи/inspect узлов и сервисов) сняты до удаления; контейнеры/сети/именованные тома удалены own-only teardown; два собственных анонимных тома прогона (`5031ad1050cb…`, `e7566246aaaa…`) удалены вручную own-only после проверки `inspect` (созданы в окне прогона, метка anonymous, контейнеров нет).
- **Финальное состояние (17:59:00–17:59:13):** контейнеры — только чужие `some-postgres` и `some-redis`; сети — только `bridge`/`host`/`none`; томов ровно 243 строки, совпадает с исходным состоянием, `diff` пуст; фильтры `dcadm`/`etcdn`/`datacluster` пусты; артефактов прогонов `/tmp` — 138 adminpanel-it (+6) и 195 etcd (+4), они оставлены как телеметрия. Телеметрия доступна без перезапуска тестов; чужие объекты не трогались; `network prune`/`docker rm -f` не применялись.

## 10. Итог и непроверенное

**Изменённые файлы:** только новый untracked-отчёт `docs/superpowers/2026-12-20-etcd-gateway/stage-10/post-merge-report.md`; чужие untracked `stage-9/review.md` и `src/.idea/` не тронуты. Коммит не делался; код, тесты, канон и бюджеты не менялись.

**Итог:**

- Release-сборка `src/DataCluster.slnx`: `Сборка успешно завершена`, 0 предупреждений / 0 ошибок, `EXIT=0` (09.29 с).
- Юнит-серии `--no-build`: Shared.Etcd **126**, EtcdNode **511**, Shared.Core **70**, Shared.Docker **82**, Shared.Metrics **28**, AdminPanel **122**, StartupPanel **131** — все `Passed!`, `Failed: 0`, `Skipped: 0`, `EXIT=0`.
- `DataCluster.E2ePrepare`: три образа + service probe, `[PHASE]` с таймингом, `done in 54 s`, `EXIT=0` (с инфраструктурным NuGet-кэшем в `/tmp`).
- `AdminPanel.IntegrationTests --no-build`: **9/0/0**, `EXIT=0` (2 с), телеметрия снята, docker чист.
- `EtcdNode.IntegrationTests --no-build`: **93/0/0**, `EXIT=0` (4 м 23 с), телеметрия снята, docker чист, два собственных анонимных тома удалены own-only.
- Сверка счётчиков: **8 из 9** совпали; расхождение одно — `StartupPanel.UnitTests` **131** против эталона **111**; по git-истории это следствие объединения с веткой `feat-etcd-gateway`, где этапы 8 добавили 20 тестов StartupPanel (`10523d0`, `a038dda`), тесты родителя 1 в мерже сохранены без изменений; падений/пропусков нет, перезапусков не было.
- `git diff --check` — чисто (`diff_check_exit=0`), у нового отчёта пробельных замечаний нет; зачистка без остатков.

**Не проверено / вне объёма:**

- штатный запуск `DataCluster.E2ePrepare` без `NUGET_PACKAGES` в этом окружении не выполнялся: в `~/.nuget/packages` нет runtime-пакетов `…runtime.linux-arm64/11.0.0`, а workspace-write sandbox не даёт писать в `~/.nuget` (та же инфраструктурная причина, что в `stage-10/task-6-report.md` §6); использован обход только через `/tmp` (копия кэша + `NUGET_PACKAGES`), версии пакетов/файлы репозитория не менялись;
- эталон `StartupPanel unit 111` не подтверждён для объединённой ветки: фактический результат 131 обоснован историей мержа (§3/§7), решение о принятии эталона 131 — за лидом;
- приёмочный прогон панели старта (compose → старт контура → проверки → повторный старт → export → stop) в задание не входил и не выполнялся;
- упавших или нестабильных тестов не зафиксировано; перезапусков тестов и `E2ePrepare` не выполнялось;
- коммит и пуш не выполнялись.
