# Этап 13, часть 2 — отчёт гейтов

- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **База:** HEAD `b71ef00` (задачи 1 `3e56acd` и 3 `b71ef00` приняты ревью и закоммичены)
- **Скоуп:** только гейты §1.2 п.3, §4–§5 `plan-2.md`; файлы репозитория не менять (кроме настоящего отчёта и возврата побочного `wwwroot/index.html`), коммиты не делать
- **Env-префикс при каждой команде (не `export`):**
  `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`
- **Режим запуска:** все команды только в фоне (`run_in_background: true`), job id фиксируется, ожидание `job_output` `wait` ≤30 с, полный вывод в `/tmp/datacluster-stage13-checks/part2-gate-*.log` через `cmd > лог 2>&1; echo EXIT=$? >> лог`; тяжёлые прогоны строго по очереди

## Чек-лист гейтов

- [x] 1. Release-сборка `src/DataCluster.slnx` — 0 warning / 0 error, `EXIT=0`
- [x] 2. Семь юнит-серий `--no-build`: 128 / 549 / 70 / 89 / 28 / 160 / 154 = 1178, 0 failed / 0 skipped
- [x] 3. `DataCluster.E2ePrepare` на свежем Release — три образа, `[PHASE]`/тайминги, `EXIT=0`, в registry не пушить; при побочном `wwwroot/index.html` вернуть
- [x] 4. `DataCluster.AdminPanel.IntegrationTests --no-build` — 12 passed / 0 failed / 0 skipped, `EXIT=0`; телеметрия до удаления, own-only зачистка
- [x] 5. `DataCluster.EtcdNode.IntegrationTests --no-build` — 95 passed / 0 failed / 0 skipped, `EXIT=0`; телеметрия до удаления, own-only зачистка
- [x] 6. Статические гейты плана §4–§5: `git diff --check`, grep старых формул/`append-only|никогда не удаляется|история ВСЕХ`, `Skip`, P/Invoke, составун 4 новых A-файлов, `Directory.Packages.props` без изменений, границы диффа части 2 (126 путей `4c3bdb6..dec16ca` + 4 новых A от `dec16ca` в гейт-скоупе)

## 1. Release-сборка

Исходное состояние (фон, job `bash-deacdf04d7064c5d`, `/tmp/datacluster-stage13-checks/part2-gate-baseline.log`, `EXIT=0`): HEAD `b71ef003020dca2b6209970198ed41d92868b3de`, docker — 0 контейнеров, 3 сети (`bridge/host/none`), 243 тома; `/tmp/datacluster-stage13-checks/docker-config/cli-plugins -> ~/.docker/cli-plugins` на месте.

Команда (фон, job `bash-b5c9398e47fa46f0`, лог `/tmp/datacluster-stage13-checks/part2-gate-build-release.log`):
`<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage13-checks/part2-gate-build-release.log 2>&1; echo EXIT=$? >> ...`

Факт (`part2-gate-build-release.log:26–31`): `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`, `Прошло времени 00:00:03.16`, `EXIT=0`.

## 2. Семь юнит-серий

Семь отдельных фоновых команд `<env-префикс> dotnet test src/tests/<P>/<P>.csproj -c Release --no-build > /tmp/datacluster-stage13-checks/part2-gate-unit-<имя>.log 2>&1; echo EXIT=$? >> ...`:

| Проект | job id | Лог | `Passed!` | `EXIT` |
|---|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | `bash-0b64e979fada4c1f` | `part2-gate-unit-shared-etcd.log` | Failed: 0, Passed: 128, Skipped: 0, Total: 128 (931 ms) | 0 |
| `DataCluster.EtcdNode.UnitTests` | `bash-b897cce3b09d4d1c` | `part2-gate-unit-etcdnode.log` | Failed: 0, Passed: 549, Skipped: 0, Total: 549 (21 s) | 0 |
| `DataCluster.Shared.Core.UnitTests` | `bash-a17df3cd8f524d51` | `part2-gate-unit-shared-core.log` | Failed: 0, Passed: 70, Skipped: 0, Total: 70 (8 s) | 0 |
| `DataCluster.Shared.Docker.UnitTests` | `bash-0e8a401701234b1c` | `part2-gate-unit-shared-docker.log` | Failed: 0, Passed: 89, Skipped: 0, Total: 89 (2 s) | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | `bash-0e743652f6b14e33` | `part2-gate-unit-shared-metrics.log` | Failed: 0, Passed: 28, Skipped: 0, Total: 28 (209 ms) | 0 |
| `DataCluster.AdminPanel.UnitTests` | `bash-4ecf4181996f4bef` | `part2-gate-unit-adminpanel.log` | Failed: 0, Passed: 160, Skipped: 0, Total: 160 (3 s) | 0 |
| `DataCluster.StartupPanel.UnitTests` | `bash-48ac79cd03e24140` | `part2-gate-unit-startuppanel.log` | Failed: 0, Passed: 154, Skipped: 0, Total: 154 (40 s) | 0 |
| **Итого** | | | **1178 passed / 0 failed / 0 skipped** | **0** |

## 3. `DataCluster.E2ePrepare`

- Попытка 1 с предписанным env-префиксом (фон, job `bash-8a8314598dfe4946`, `/tmp/datacluster-stage13-checks/part2-gate-e2eprepare.log`): `EXIT=134`. Причина (`part2-gate-e2eprepare-diag.log`, `/tmp/datacluster-e2e-static-process-fallback-36208-etcdnode-publish.log:2–3`): `dotnet publish -r linux-arm64 --self-contained` не может писать в `/Users/demakaev/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` — `Access to the path ... is denied` / `Operation not permitted`. Инфраструктурный обход через `/tmp` по `plan-2.md` §5 и `AGENTS.md` (файлы репозитория, версии пакетов, бюджеты не меняются): добавлены `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages NUGET_AUDIT=false`.
- Попытка 2 (фон, job `bash-3a6b78112a934a7e`, `/tmp/datacluster-stage13-checks/part2-gate-e2eprepare2.log`): `[PHASE] e2e-prepare: done in 71 s — tests can be run`, `EXIT=0`. Три образа пересобраны на свежем Release (`part2-gate-e2eprepare-side-effects.log`, job `bash-f27854c20da540c5`):
  - `datacluster/etcdnode:dev` = `sha256:fabb11e3…`, `2026-12-25T15:45:31Z` (7 s);
  - `datacluster/startup-panel:dev` = `sha256:7ab8477c…`, `2026-12-25T15:45:41Z` (5 s);
  - `datacluster/adminpanel:dev` = `sha256:3b4ff36f…`, `2026-12-25T15:46:28Z` (35 s, включая npm ci/build и publish);
  - service probe `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` — уже присутствует (0 s).
- В registry ничего не пушилось (`DataCluster.E2ePrepare` только локальный `docker build`, `docker push` не вызывается).
- Побочный эффект: `npm run build` изменил `src/DataCluster.AdminPanel.Api/wwwroot/index.html`; возвращён `git restore --` (`RESTORE_EXIT=0`, `POST STATUS` пусто). Docker после прогона: 0 контейнеров, 3 сети (`bridge/host/none`), 243 тома.

## 4. `DataCluster.AdminPanel.IntegrationTests`

Команда (фон, job `bash-c16ac4e7ba944d36`, лог `/tmp/datacluster-stage13-checks/part2-gate-integration-adminpanel.log`):
`<env-префикс> dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > ...; echo EXIT=$? >> ...`

Факт (`part2-gate-integration-adminpanel.log:4–5`): `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12, Duration: 5 s`, `EXIT=0`. Перезапусков не было.

Телеметрия и зачистка (`part2-gate-integration-adminpanel-telemetry.log`, job `bash-b3201e7917ad4f38`; `part2-gate-integration-adminpanel-telemetry2.log`, job `bash-ca257ac260314feb`):
- ровно **9** каталогов текущего прогона `/tmp/datacluster-adminpanel-it-dcadm-*` (8 существующих fixture-классов + новый `LiveEtcdNodeFixture`), все `reason.txt=success`, артефакты сняты до удаления; каталог нового фикстурного теста — `/tmp/datacluster-adminpanel-it-dcadm-bb1e75784bb7` (`docker-logs.txt` 77531 B, `docker-inspect-safe.txt` 632 B только несекретных полей, `environment.txt` 543 B только имена env, `docker-stop.txt`, `docker-rm.txt`, `docker-volume-rm.txt`, `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`).
- grep по 9 каталогам на `PRIVATE KEY`, `it-live-node-pw-3f9a52`, `adminpw` — пусто (`SECRETS_GREP_EXIT=1`).
- own-only зачистка фикстурами: `docker ps -a` пусто, `docker network ls` — 3 общие (`bridge/host/none`), `docker volume ls` = 243 (ровно пред-состояние); чужие объекты не трогались.

## 5. `DataCluster.EtcdNode.IntegrationTests`

Команда (фон, job `bash-7e5abb4068864151`, лог `/tmp/datacluster-stage13-checks/part2-gate-integration-etcdnode.log`):
`<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > ...; echo EXIT=$? >> ...`

Факт (`part2-gate-integration-etcdnode.log:4–5`): `Passed! - Failed: 0, Passed: 95, Skipped: 0, Total: 95, Duration: 4 m 38 s`, `EXIT=0`. Повторного прогона не было (фоновая задача завершилась успешно во время обрыва транспорта, финальная строка сверена по логу).

Онлайн-наблюдение (телеметрия до удаления, без признаков зависания):
- `part2-gate-integration-etcdnode-online1.log` (job `bash-defa389368b34b04`, `15:48:17Z`): контейнер `tender_gauss` (`datacluster/etcdnode:dev`, Up 4 s) + `testcontainers-ryuk`, сеть `etcds-26948b66-net`, прогон активен;
- `part2-gate-integration-etcdnode-online2.log` (job `bash-8c4a1132e3864b2f`, `15:50:09Z`): 4 контейнера (`owns3:dev`, 3× `datacluster/etcdnode:dev`) + ryuk, сеть `etcdn-2ad3336d-net`, прогон активен.

Телеметрия и зачистка (`part2-gate-integration-etcdnode-telemetry.log`, job `bash-3d18d4026d4e4ed0`; `part2-gate-integration-etcdnode-cleanup.log`, job `bash-87e1e7d70e124ddf`; `part2-gate-telemetry-all2.log`, job `bash-f8c6245daadb4258`):
- новый каталог задачи 1 `/tmp/datacluster-etcdb-it-3c955ea2`: `reason.txt=success`, `seed.log` 133103 B (оба потока), `docker-inspect-safe.txt` 778 B (только несекретные поля, без `Config.Env`), `environment.txt` 666 B (только имена env), `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`; снят до удаления контейнера;
- прочие фикстурные логи прогона: `/tmp/datacluster-etcdn-it-2ad3336d/` (`node1.log` 270737 B, `node2.log` 1292475 B, `node3.log` 979099 B), `/tmp/datacluster-etcdm-it-54030212/` (`etcd-seed.log` 55573 B), `/tmp/datacluster-etcdm-it-6e26efd6/` (`etcd-seed.log` 10305 B), `/tmp/datacluster-etcdl-it-a3d3d277/` (3 лога), `/tmp/datacluster-etcds-it-26948b66/` (`node-a-3.log` 63031 B);
- grep по всем 15 каталогов текущего прогона на `PRIVATE KEY`, `it-bootstrap-pw-7c4d21`, `adminpw`, `it-live-node-pw-3f9a52` — пусто (`SECRETS_GREP_EXIT=1`);
- собственные контейнеры/сети/именованные тома удалены фикстурами; два новых анонимных dangling-тома (`78406acd…`, `fbffc166…`, `com.docker.volume.anonymous`, `2026-12-25T15:50:22Z`) удалены own-only (`RM_EXIT=0` каждый); финальное состояние docker — 0 контейнеров, 3 сети (`bridge/host/none`), 243 тома (ровно пред-состояние), чужие объекты не тронуты.

## 6. Статические гейты и границы диффа

Полный лог: `/tmp/datacluster-stage13-checks/part2-gate-static.log` (фон, job `bash-e606030779a34a91`, `EXIT=0`).

| Гейт | Факт / EXIT |
|---|---|
| G1 `git diff --check` | пусто, `G1_EXIT=0` |
| G2 старые формулы и `append-only|никогда не удаляется|история ВСЕХ|история выданных имён|все когда-либо выданные` по `arch/ src/ deploy/ docker/` | пусто, `G2_EXIT=1` |
| G3 `Skip[[:space:]]*=|\[Skip\]|\[Fact\(Skip` в `src/tests/` | пусто, `G3_EXIT=1` |
| G4 `DllImport|LibraryImport` в `src/ --include='*.cs'` | пусто, `G4_EXIT=1` |
| G5 `TODO|FIXME|Skip|Thread.Sleep|etcdctl|ADMINPANEL_ETCD__ENDPOINTS` по 4 новым файлам | пусто, `G5_EXIT=1` |
| G6 старые имена/числовые ключи/`append-only` по 4 новым файлам | пусто, `G6_EXIT=1` |
| G7 `inspect` по 4 новым файлам | только `docker inspect --format` с несекретными полями (`SafeInspectFormat` / `safeFormat`) и `docker image inspect --format "{{.Id}}" datacluster/etcdnode:dev` (вывод не сохраняется), без `Config.Env`, `G7_EXIT=0` |
| G8 пароли по 4 новым файлам | только объявления/использования констант в тестах и проверки отсутствия в логах, без логирования секретов (вывод редактирован), `G8_EXIT=0` |
| G9 `Directory.Packages.props` | status/diff пусты относительно `4c3bdb6`, `dec16ca`, HEAD; `G9_STATUS_EXIT=0`, `G9_BASE_EXIT=0`, `G9_PART2_EXIT=0` |
| G10 `git diff --name-status 4c3bdb6..dec16ca -- arch/ src/ frontend/ deploy/ docker/` | **126 путей (123 M + 3 A)**, список в `part2-gate-paths-base.txt` |
| G11 `git diff --name-status dec16ca..HEAD -- arch/ src/ frontend/ deploy/ docker/` | **ровно 4 A**: `LiveEtcdNodeFixture.cs`, `LiveEtcdNodeIntegrationTests.cs`, `BootstrapPasswordLiveTests.cs`, `BootstrapSeedEnvironment.cs` (`part2-gate-paths-part2.txt`) |
| G12 `git diff --name-status 4c3bdb6..HEAD -- arch/ src/ frontend/ deploy/ docker/` | **130 путей (123 M + 7 A)**, список в `part2-gate-paths-total.txt` |
| G13 `git status --porcelain --untracked-files=all -- arch/ src/ frontend/ deploy/ docker/` | отслеживаемых изменений 0; только чужой `?? src/.idea/...` (5 файлов, не трогались) |

## Телеметрия, зачистка и секреты

- **База (`part2-gate-baseline.log`, `EXIT=0`):** HEAD `b71ef003020dca2b6209970198ed41d92868b3de`, 0 контейнеров, 3 сети (`bridge/host/none`), 243 тома.
- **AdminPanel.IntegrationTests (12/0/0):** 9 каталогов `/tmp/datacluster-adminpanel-it-dcadm-*` текущего прогона, все `reason.txt=success`, логи обоих потоков и санитизированный/штатный inspect сняты до удаления; новый `LiveEtcdNodeFixture` — `/tmp/datacluster-adminpanel-it-dcadm-bb1e75784bb7` (`docker-inspect-safe.txt` 632 B, `docker-logs.txt` 77531 B, `environment.txt` только имена env); own-only зачистка, чужие объекты не тронуты.
- **EtcdNode.IntegrationTests (95/0/0):** 2 онлайн-снимка во время прогона; новый `/tmp/datacluster-etcdb-it-3c955ea2` (`reason.txt=success`, `seed.log` 133103 B, `docker-inspect-safe.txt` 778 B) и логи остальных фикстур сняты до удаления; own-only удалены 2 новых анонимных тома; финальное состояние ровно базовое.
- **Секреты:** grep по всем 15 каталогам артефактов прогона на `PRIVATE KEY`, `it-bootstrap-pw-7c4d21`, `adminpw`, `it-live-node-pw-3f9a52` — пусто (`SECRETS_GREP_EXIT=1`); полный `docker inspect` с `Config.Env` и пароли/PEM в логи и отчёт не попадали.
- **Финальная сверка (`part2-gate-integration-etcdnode-cleanup.log`, `EXIT=0`):** HEAD `b71ef00`, `git diff --check` пусто (`GIT_DIFF_CHECK_EXIT=0`), отслеживаемых изменений 0 (только untracked docs, чужой `src/.idea/` и настоящий отчёт), docker — 0 контейнеров / 3 сети / 243 тома.

## Отклонения и непроверенное

- **Инфраструктурный обход `E2ePrepare` (попытка 1 `EXIT=134`):** `dotnet publish -r linux-arm64 --self-contained` не смог записать в `~/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` (`Access to the path ... is denied`); добавлены только `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages NUGET_AUDIT=false` (`plan-2.md` §5), повтор — `[PHASE] e2e-prepare: done in 71 s`, `EXIT=0`. Файлы репозитория, версии пакетов, `Directory.Packages.props`, бюджеты и assertions не менялись. Побочный `wwwroot/index.html` возвращён `git restore --`.
- **Обрыв транспорта во время §5:** фоновая задача `bash-7e5abb4068864151` завершилась успешно (`Passed! - Failed: 0, Passed: 95, Skipped: 0, Total: 95`, `EXIT=0`) до возобновления сессии; повторного прогона по логам не потребовалось.
- **Вне объёма гейтов части 2 (проверяется в части 3):** финальные гейты задачи 4 и приёмка панели, живой stop+замена члена (`StopRepairLiveTests`), браузерный UI-драйвер, Swarm-режим драйвера, roadmap `t04`–`t06` и `/api/s3worker/*`, `/api/pg/*`. Коммиты не делались; HEAD `b71ef00`.
