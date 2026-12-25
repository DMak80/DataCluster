# Этап 14, задача 7 — Гейты и приёмка: отчёт исполнения

**Ветка:** `feat-etcd-gateway`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
**База:** HEAD `6a2323a` (задачи 1–6 приняты ревью и закоммичены)
**Скоуп:** только гейты и приёмка; файлы репозитория не менять (кроме настоящего отчёта и возврата побочного `wwwroot/index.html`), бюджеты/таймауты/P/Invoke/NuGet не менять, коммиты не делать.
**Env-префикс (при каждой команде, не `export`):**
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage14-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage14-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage14-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage14-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`
**Все команды:** только в фоне (`run_in_background: true`), job id фиксируется, `job_output` `wait` ≤ 30 с, полный вывод в `/tmp/datacluster-stage14-checks/part1-gate-*` / `task7-*.log` через `cmd > лог 2>&1; echo EXIT=$? >> лог`, без обрезки; тяжёлые прогоны по очереди.

## Чек-лист гейтов

- [x] 7.1 Release-сборка `src/DataCluster.slnx` — 0 warning / 0 error, `EXIT=0`
- [x] 7.2 Семь юнит-серий отдельными командами `--no-build`: 128 / 549 / 70 / 89 / 28 / 160 / 154 (итого 1178, 0 failed / 0 skipped)
- [x] 7.3 `DataCluster.E2ePrepare` на свежем Release — три образа, `[PHASE]` + тайминг, в registry ничего не пушить; при побочном изменении `wwwroot/index.html` вернуть его
- [x] 7.4 `DataCluster.EtcdNode.IntegrationTests --no-build` на свежем образе — **94 passed / 0 failed / 0 skipped** (положительное отклонение от старого ожидания плана 88/6 зафиксировать); телеметрия до удаления, own-only зачистка
- [x] 7.5 Приёмочный прогон стартовой панели (подъём compose → старт контура с установкой пароля → проверки → повторный старт → export → stop → зачистка без остатков); артефакты `/tmp/datacluster-<run>-<guid>/` с `commands.log`, телеметрия до удаления, секреты/PEM в логи не писать
- [x] 7.6 Статические гейты §6.1 по всему дереву (`arch/ src/ deploy/ docker/`), `git diff --check`, `Directory.Packages.props` без изменений

## 7.1 Release-сборка

Команда (фон, job `bash-c020870573c642f7`):
`<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage14-checks/task7-7.1-release-build.log 2>&1; echo EXIT=$? >> ...`

Факт (`task7-7.1-release-build.log:26–30`): `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`, `Прошло времени 00:00:06.28`, `EXIT=0`.

## 7.2 Семь юнит-серий

Семь отдельных фоновых команд `<env-префикс> dotnet test src/tests/<P>/<P>.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/task7-7.2-unit-<имя>.log 2>&1; echo EXIT=$? >> ...`:

| Проект | job id | Лог | `Passed!` | `EXIT` |
|---|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | `bash-b3a535f5e46d4465` | `task7-7.2-unit-shared-etcd.log` | Failed: 0, Passed: 128, Skipped: 0, Total: 128 (931 ms) | 0 |
| `DataCluster.EtcdNode.UnitTests` | `bash-a81694c35c0148c4` | `task7-7.2-unit-etcdnode.log` | Failed: 0, Passed: 549, Skipped: 0, Total: 549 (21 s) | 0 |
| `DataCluster.Shared.Core.UnitTests` | `bash-b42d52c4d12744d2` | `task7-7.2-unit-shared-core.log` | Failed: 0, Passed: 70, Skipped: 0, Total: 70 (8 s) | 0 |
| `DataCluster.Shared.Docker.UnitTests` | `bash-d5f9beeff8454e6b` | `task7-7.2-unit-shared-docker.log` | Failed: 0, Passed: 89, Skipped: 0, Total: 89 (2 s) | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | `bash-b5ccd8f8b2b848bf` | `task7-7.2-unit-shared-metrics.log` | Failed: 0, Passed: 28, Skipped: 0, Total: 28 (195 ms) | 0 |
| `DataCluster.AdminPanel.UnitTests` | `bash-80cc1d5b593345b6` | `task7-7.2-unit-adminpanel.log` | Failed: 0, Passed: 160, Skipped: 0, Total: 160 (3 s) | 0 |
| `DataCluster.StartupPanel.UnitTests` | `bash-9cd60e3e60d54428` | `task7-7.2-unit-startuppanel.log` | Failed: 0, Passed: 154, Skipped: 0, Total: 154 (34 s) | 0 |
| **Итого** | | | **1178 passed / 0 failed / 0 skipped** | **0** |

## 7.3 Образы E2E (`DataCluster.E2ePrepare`)

- Попытка 1 с предписанным env-префиксом (фон, job `bash-0ec6ed794ec94dda`, `task7-7.3-e2e-prepare.log`): `EXIT=134`. Причина — песочница запрещает запись в `~/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` при `dotnet publish -r linux-arm64 --self-contained` (полный лог `/tmp/datacluster-e2e-static-process-fallback-22749-etcdnode-publish.log`).
- Попытка 2 (фон, job `bash-7450ec3ef70b48cc`, `task7-7.3-e2e-prepare2.log`): к предписанному env-префиксу добавлены инфраструктурные `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages NUGET_AUDIT=false` (обход через `/tmp`, файлы репозитория и версии пакетов не менялись). `[PHASE] e2e-prepare: done in 185 s — tests can be run`, `EXIT=0`.
- Три образа пересобраны на свежем Release (`task7-7.3-side-effects.log`, job `bash-dddb8720b38a4df5`):
  - `datacluster/etcdnode:dev` = `sha256:d49f605e…`, `2026-12-25T14:44:59Z` (15 s);
  - `datacluster/startup-panel:dev` = `sha256:49da6d7a…`, `2026-12-25T14:45:14Z` (8 s);
  - `datacluster/adminpanel:dev` = `sha256:f7145186…`, `2026-12-25T14:47:42Z` (136 s, включая npm ci/build и publish);
  - service probe `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` — уже присутствует (0 s).
- В registry ничего не пушилось (в `DataCluster.E2ePrepare` только локальный `docker build`; `docker push` не вызывается).
- Побочный эффект: `npm run build` перегенерировал `src/DataCluster.AdminPanel.Api/wwwroot/index.html`; возвращён `git checkout --` (фон, job `bash-2faf23a733b64ea0`, `task7-7.3-restore-index.log`, `RESTORE_EXIT=0`); рабочее дерево по отслеживаемым файлам чистое.

## 7.4 Интеграционная серия `DataCluster.EtcdNode.IntegrationTests`

Команда (фон, job `bash-42985f1c1e104085`, на свежем образе `datacluster/etcdnode:dev` = `sha256:d49f605e…`):
`<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/task7-7.4-integration-etcdnode.log 2>&1; echo EXIT=$? >> ...`

Факт (`task7-7.4-integration-etcdnode.log:4–5`): `Passed!  - Failed: 0, Passed: 94, Skipped: 0, Total: 94, Duration: 4 m 23 s`, `EXIT=0`.
**Положительное отклонение от плана:** старое ожидание 88 passed / 6 known failed (`plan.md:123,424,471`, `part-1-gate-fix-report.md:56–62`) не подтвердилось — после разрешённых пользователем исправлений (`part-1-gate-fix-report.md`) и коммитов задач 1–6 все 94 сценария проходят, 0 failed / 0 skipped; перезапуск упавших тестов не требовался и не выполнялся.

**Телеметрия до удаления** (`/tmp/datacluster-stage14-checks/task7-7.4-telemetry/`, `task7-7.4-ongoing-telemetry/`):
- онлайн-снимок на 5-й минуте (`task7-7.4-ongoing-telemetry/ps.log`, `capture.log`, `cranky_hertz.log`, `silly_johnson.log`, `stupefied_clarke.log`, `trusting_almeida.log` + `.inspect.json`): 5 контейнеров, сеть `etcdn-37804200-net`, прогон активен (не завис);
- фикстурные логи `/tmp/datacluster-etcdn-it-37804200/` (`node1.log` 1147647 B, `node2.log` 998268 B, `node3.log` 238374 B), `/tmp/datacluster-etcdm-it-2c0820ae/` (`etcd-seed.log`, `practical_grothendieck.log` по 56169 B), `/tmp/datacluster-etcds-it-d76e6ef4/`, `/tmp/datacluster-etcdl-it-d12fd7e5/`;
- `docker-state.log` (PS / сети / тома / фикстурные каталоги), `pre-cleanup-details.log` (inspect 2 новых анонимных томов + ryuk).

**Own-only зачистка** (`task7-7.4-telemetry/cleanup.log`, `EXIT=0`): фикстуры и Testcontainers-реапер удалили все свои контейнеры и сети; удалены 2 новых анонимных тома (`02bcc2f6…`, `28960866…`, `com.docker.volume.anonymous`, `2026-12-25T14:52:29Z`), оба `EXIT=0`; `VOLUMES_DIFF_EXIT=0` — финальное состояние ровно пред-состояние: 0 контейнеров, 3 сети (`bridge/host/none`), 243 тома (чужие не тронуты).

## 7.5 Приёмочный прогон стартовой панели

Харнесс: `/tmp/datacluster-stage14-checks/task7-accept.sh` + `task7-accept-checks.py` + `task7-phase-monitor.py` (адаптированы под динамические managed-имена `etcd-node-<i>-<n>`; секреты/PEM в `commands.log` и verify-логи не пишутся).

- Попытка 1 (фон, job `bash-83f924665c824d80`, `task7-7.5-accept-run.log`, `/tmp/datacluster-stage14-accept-5fc44f13-14bb-4c30-968d-4c06ac1c7b23/`): `EXIT=1`, `compose up EXIT=125` — инфраструктура: `DOCKER_CONFIG=/tmp/datacluster-stage14-checks/docker-config` не существовал, поэтому Docker CLI не видел `cli-plugins` и не знал команды `compose`. Создан каталог с симлинком `cli-plugins -> ~/.docker/cli-plugins` (обход через `/tmp` по правилам worktree), `docker compose version` → `v5.8.1` (`task7-7.5-compose-fix.log`, `EXIT=0`). Контейнеров/сетей/томов попытка не оставила.
- Попытка 2 (фон, job `bash-9d145ff8f49245c7`, `task7-7.5-accept-run2.log`, `EXIT=0`, `ACCEPTANCE_DONE`): артефакты `/tmp/datacluster-stage14-accept-a47c3165-534d-49ed-bdbf-cb3856cbec05/` (журнал `commands.log`, `NET=dc-net-stage14-accept-1798210442`, `PROJECT=datacluster-stage14-accept`).

| Фаза | Результат |
|---|---|
| Подъём compose | `compose up EXIT=0`, `startup-panel running`, `GET /api/startup`/`/` доступны; UI `id="etcd-password"`/`type="password"`; `POST /api/check` → `docker.ok=true`, `datacluster/etcdnode:dev` и `datacluster/adminpanel:dev` `present=true` |
| PUT/GET и старт контура с паролем | `PUT /api/startup` HTTP 200 (`nodeCount=3`, `tlsMode=Generate`, `etcdPassword` задан, unix docker.sock); `POST /api/start` HTTP 202, `run=Running`, 13 шагов; `run=Completed` за **77 с** (`startedAt=1798210444`, `finishedAt=1798210521`); 13/13 шагов `Ok` в каноническом порядке, `etcd-password` detail «пароль etcd принят seed», паролей в `state-*.json`/`start.json` нет |
| Живой seed | `127.0.0.1:58772` (один loopback-биндинг 8080/tcp), `Hostname/Name=etcd-seed`; в логах seed нет секретов/PEM, ровно 1 строка пароля и 1 `BOOTSTRAP_WRITE` |
| Контур после Completed | 3 managed в `$NET` с общим `<i>=2a4e` и уникальными `<n>`: `etcd-node-2a4e-0e1224d89ba4e6a4`, `etcd-node-2a4e-21092f19d9b13dea`, `etcd-node-2a4e-aa059aa501f3d047`; `etcd-seed` удалён (`docker port` → `no such container`); `adminpanel running healthy`; managed без host-публикаций; etcd auth: без кредов отказ, с `root`–`<пароль>` EXIT=0 `/etcd/config nodes=3` |
| Повторный старт | `POST /api/start` 202; `already-running Ok` с точным detail, шаги 3–13 `Pending`; набор ID контейнеров неизменен (`all-ids-repeat.diff EXIT=0`) |
| Export | `GET /api/export` 200; ровно 7 записей (`settings.json` + 6 PEM); `settings.json` — `network`/`nodeCount=3`/пароль совпали, bootstrap/InternalClient отсутствуют; `tls/ca.key` непустой; SAN `server.crt` = `DNS:etcdnode, DNS:etcd-seed, DNS:localhost, DNS:host.docker.internal, IP Address:127.0.0.1` (без legacy `DNS:etcd-node-7`); все 3 managed-имени в контуре канонические с общим `<i>` |
| Self-stop | `POST /api/stop` 200 `{"stopping":true}`; `startup-panel exited` ≤30 с; контур жив: 3 managed `running`, `adminpanel running healthy` |
| Зачистка | `compose down --remove-orphans EXIT=0`; own-only удалены 4 контейнера, 6 томов (`<name>-data`/`-snapshots`) и сеть `$NET` — `11 EXIT=0`, 6 `inspect_after_rm_EXIT=1`; три diff pre/post (`containers`, `volumes`, `networks`) пусты `EXIT=0`; `lsof` 5080/7080 пусты; `commands-secrets-grep.log EXIT=1` |

- **Телеметрия `[PHASE]`:** `[PHASE] phase=start-run elapsed=77s` (`commands.log:9`) — прогон превысил 60 с, до удаления сняты `live/phase-start-run-logs.log` и `live/phase-start-run-inspect.json` всех контейнеров; `live/phase-timeline.json` (`panel-ready 45.0 s`, `managed-nodes 15.2 s`, `etcd-init 10.1 s`, `etcd-password 5.1 s`, `tls-settings 1.5 s`; ни один шаг не превысил 60 с); также `panel-logs.txt`, `panel-inspect.json`, `contour-*.log/.json` до удаления, `live/docker-events.jsonl` (93+ событий).

## 7.6 Статические гейты §6.1

Полный лог: `/tmp/datacluster-stage14-checks/task7-7.6-static-gates.log` (фон, job `bash-1d3aa8a58fe84c38`, `EXIT=0`; `grep -rnI` с `--exclude-dir=bin/obj/.git/node_modules/.idea`, ослаблений по исходникам нет):

| Гейт | Факт / EXIT |
|---|---|
| G1 старые имена/формулы (`etcd-node-<k>`, `newK`, `oldK`, `NextNumber`, `/etcd/nodes/<k>`, `<i>-<k>-<n>`, `по k`, `least-k`, …) по `arch/ src/ deploy/ docker/` | пусто, `G1_EXIT=1` |
| G2 статический SAN (`Enumerable.Range(1, 7)`, `DNS:etcd-node-7`, `"etcd-node-1", "etcd-node-2"`) | пусто, `G2_EXIT=1` |
| G3 числовые ключи / `int K` (`/etcd/nodes/[0-9]+/state`, `StateKey(int`, `ParseNodeK`, `ManagedNodeView(int`, …) | пусто, `G3_EXIT=1` |
| G4 `append-only|никогда не удаляется|история ВСЕХ|история выданных имён|все когда-либо выданные` | пусто, `G4_EXIT=1` |
| G5 `ListRunningNodeIdsAsync` / `RemoveNodeAsync(fullName, removeVolume: true` | 8 совпадений в production, `G5_EXIT=0` |
| G6 `Skip =|\[Skip\]` в `src/tests/` | пусто, `G6_EXIT=1` |
| G7 `git diff --check` | пусто, `G7_EXIT=0` |
| G8 `DllImport|LibraryImport` в `src/ --include='*.cs'` | пусто, `G8_EXIT=1` |
| G9 `Directory.Packages.props` | изменений нет (status/diff пусты), `G9_EXIT=0` |

## Телеметрия и зачистка

- **База до всех прогонов** (`task7-baseline.log`, job `bash-ee856a1891e84ec1`, HEAD `6a2323a`): 0 контейнеров, 3 сети (`bridge/host/none`), 243 тома (включая `pgw-panel-secrets` — чужие не трогать).
- **7.4:** онлайн-снимок на 5-й минуте + фикстурные логи `/tmp/datacluster-{etcdn,etcdm,etcds,etcdl}-it-*` сохранены до удаления; после серии собственные контейнеры/сети удалены фикстурами, удалены 2 новых анонимных тома (`02bcc2f6…`, `28960866…`), `VOLUMES_DIFF_EXIT=0` → 0 контейнеров, 3 сети, 243 тома.
- **7.5:** `[PHASE] phase=start-run elapsed=77s` + `live/phase-start-run-{logs.log,inspect.json}` сняты до удаления; `panel-logs.txt`, `panel-inspect.json`, `contour-*.log/.json`, `live/seed-logs-latest.txt`, `live/docker-events.jsonl` — в `/tmp/datacluster-stage14-accept-a47c3165-534d-49ed-bdbf-cb3856cbec05/`; own-only зачистка 11×`EXIT=0`, три diff pre/post пусты, `lsof` 5080/7080 пусты, секреты/PEM в логи не попадали.
- **Финальная сверка** (`task7-final-status.log`, job `bash-8747d64d64d74f13`): HEAD `6a2323a`, `git diff --check EXIT=0`, отслеживаемые файлы без изменений (только untracked отчёты/планы и `src/.idea/`); docker — **0 контейнеров, 3 сети (`bridge/host/none`), 243 тома**, `VOLUMES_DIFF_EXIT=0` — ровно пред-состояние, чужие объекты не тронуты.

## Отклонения и непроверенное

- **Положительное отклонение 7.4:** `94 passed / 0 failed / 0 skipped` вместо старого ожидания плана `88 passed / 6 known failed` (`plan.md:123,424,471`; `part-1-gate-fix-report.md:56–62`) — после разрешённых пользователем исправлений падения устранены; перезапуск тестов не выполнялся.
- **Инфраструктурные обходы через `/tmp` (файлы репозитория, версии пакетов, бюджеты и assertions не менялись):**
  1. `7.3`: `dotnet publish -r linux-arm64 --self-contained` не может писать в `~/.nuget/packages` (`Access to the path ... is denied`, `EXIT=134`) → добавлены `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages NUGET_AUDIT=false`; `[PHASE] e2e-prepare: done in 185 s`, `EXIT=0`. Побочный `wwwroot/index.html` возвращён `git checkout --`.
  2. `7.5` попытка 1: `DOCKER_CONFIG=/tmp/datacluster-stage14-checks/docker-config` отсутствовал → `docker compose` не найден (`EXIT=125`); создан каталог с симлинком `cli-plugins -> ~/.docker/cli-plugins`, повтор прошёл `EXIT=0`.
- **Не проверено:** живой прогон `DataCluster.AdminPanel.IntegrationTests` (в гейты задачи 7 не входит; AdminPanel-код проверен Release-сборкой, 160 юнитами и живым `adminpanel running healthy` в 7.5); Prerendered/SPA UI в браузере (проверены разметка пароля и API); Swarm-режим драйвера в живом контуре (только юнит-покрытие и логика `ListRunningNodeIdsAsync` в G5).
- Коммиты не делались; HEAD `6a2323a`; `Directory.Packages.props`, `AGENTS.md`, budgets/таймауты, P/Invoke, NuGet-пакеты не менялись.
