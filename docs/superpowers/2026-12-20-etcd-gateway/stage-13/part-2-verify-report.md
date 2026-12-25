# Контрольный прогон после правки `LiveEtcdNodeFixture.cs` (часть 2 этапа 13)

- Ветка: `feat-etcd-gateway`, worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`, HEAD: `118406f`
- Цель: подтвердить Release-сборку `src/DataCluster.slnx` и интеграционную серию `DataCluster.AdminPanel.IntegrationTests` (12 тестов), проверить телеметрию и зачистку.
- Файлы репозитория не меняются (кроме настоящего отчёта), коммиты не выполняются.
- Единый env-префикс при каждой команде (не `export`):
  `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`

## Чек-лист

- [x] 1. Release-сборка `src/DataCluster.slnx` — 0 warning / 0 error, EXIT=0
- [x] 2. `dotnet test ... DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build` — `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`, EXIT=0
- [x] 3. Телеметрия 9 каталогов `/tmp/datacluster-adminpanel-it-dcadm-*` (`reason.txt=success`, логи обоих потоков, санитизированный inspect, без секретов/PEM), снятая до удаления, own-only зачистка (финально 0 контейнеров, 3 сети, 243 тома); `git diff --check`

## 1. Release-сборка

- Попытка 1 (`bash-583ccd3cf0414d2d`, отменена `job_kill`): `<env-префикс> dotnet build src/DataCluster.slnx -c Release` — зависла на `Определение проектов для восстановления...` (~3 мин, недоступен `api.nuget.org`), лог `/tmp/datacluster-stage13-checks/part2-verify-build-release.log` (перезаписан попыткой 2).
- Попытка 2 (`bash-68def5359a32438d`): `<env-префикс> dotnet build src/DataCluster.slnx -c Release --no-restore` — **Сборка успешно завершена, Предупреждений: 0, Ошибок: 0, 00:00:08.98, EXIT=0**, лог `/tmp/datacluster-stage13-checks/part2-verify-build-release.log`.
- Обход инфраструктурный: `--no-restore` по уже сохранённым `obj/project.assets.json`; файлы репозитория, версии пакетов и budgets не менялись.

## 2. Интеграционная серия AdminPanel

- Команда (`bash-c7a882f6163f4c27`): `<env-префикс> dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build`
- Результат: `Passed!  - Failed:     0, Passed:    12, Skipped:     0, Total:    12, Duration: 6 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, **EXIT=0**.
- Лог: `/tmp/datacluster-stage13-checks/part2-verify-integration-adminpanel.log`.

## 3. Телеметрия, зачистка, `git diff --check`

- 9 новых каталогов прогона (19:34 MSK, сняты до удаления контейнеров), у всех `reason.txt=success`:
  - `3b35c916402f` — живой узел (`LiveEtcdNodeFixture`): `docker-logs.txt` 870 строк с маркерами `=== stdout ===` (строка 1) и `=== stderr ===` (строка 870, stderr пуст), `docker-inspect-safe.txt` (632 байта, только ID/имя/статус/restart/тома), `docker-ps.txt`, `docker-network-ls.txt`, `docker-stop.txt`, `docker-rm.txt`, `docker-volume-rm.txt`, `environment.txt` (только имена env-переменных), `docker-volume-ls.txt`;
  - `5b9f46610225`, `b1f78c2dd1da`, `d3dda473b5e9`, `c9c80c0c09bb`, `7e47cad20cda`, `e28a86d75880`, `9f89915b6ea6`, `d27dd72a510d` — 8 каталогов Testcontainers-фикстур: `docker-logs.txt` по 48 строк, `docker-inspect.txt` (~7988 байт), `docker-ps.txt`, `docker-network-ls.txt`, `docker-rm.txt`, `environment.txt`, `docker-volume-ls.txt`.
- Секреты/PEM: скан всех 9 каталогов на `BEGIN ... PRIVATE KEY`, `BEGIN CERTIFICATE`, длинные base64-блоки ключей — `NO_PEM_OR_KEY_MATERIAL`. В `docker-inspect.txt` секции `Env` содержат только `PATH` и `SSL_CERT_FILE`; `environment.txt` — только имена env/ключей, без значений.
- own-only зачистка: `docker-rm.txt` в каждом каталоге содержит только GUID-контейнер самого сценария; `3b35c916402f` additionally удалил `dcadm-3b35c916402f-node`, 2 собственных тома (`...-node-data`, `...-node-snapshots`) и собственную сеть.
- Финальное состояние docker: **0 контейнеров, 3 сети (bridge/host/none), 243 тома** — совпадает с базовым снятием до прогона (`part2-verify-docker-pre.log` vs `part2-verify-docker-post.log`, тома поименно идентичны).
- `git diff --check`: **EXIT=0**, вывод пуст.
- Логи проверок: `/tmp/datacluster-stage13-checks/part2-verify-telemetry-check.log`, `part2-verify-telemetry-detail.log`, `part2-verify-secrets-check.log`, `part2-verify-secrets-check2.log`, `part2-verify-env-block.log`, `part2-verify-cleanup-final.log`, `part2-verify-docker-pre.log`, `part2-verify-docker-post.log`, `part2-verify-networks.log`.

## Отклонения и непроверенное

- Инфраструктурный обход сборки: `dotnet build ... -c Release` без `--no-restore` завис на недоступном `api.nuget.org`; повторён с `--no-restore` по сохранённым `obj/project.assets.json` → `0 Warning(s) / 0 Error(s), EXIT=0`. Файлы репозитория, версии пакетов и таймауты не менялись.
- Разметка потоков `=== stdout ===`/`=== stderr ===` присутствует только в каталоге живого узла `3b35c916402f` (stderr пуст); остальные 8 каталогов Testcontainers пишут объединённый docker-лог без разделения на потоки.
- В ходе прогона docker-демон пересоздал дефолтную сеть `bridge` (ID `d64f5cddfc7b` → `0b69307f2e97`, Created `2026-12-25T16:34:09Z`); тестовых сетей не осталось, итогово 3 дефолтные сети.
- Не проверялись: другие интеграционные/юнит-серии, `DataCluster.E2ePrepare`, приёмочный прогон панели старта (в задание не входили).
