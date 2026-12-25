# Этап 13, часть 1, задача 0 — отчёт исполнителя

Объект: `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs`
(единственный изменяемый файл). Worktree: `.worktrees/feat-etcd-gateway`. Коммиты не делаются.

## Чек-лист шагов

- [x] Подготовка `/tmp/datacluster-stage13-checks` (docker-config, cli-plugins)
- [x] Красная фаза: прогон `SeedBootstrapIntegrationTests` → `task0-red.log`, проверка отсутствия телеметрии
- [x] Правка `EtcdMembershipEnvironment.cs` (п.1–3 §3 плана)
- [x] Зелёная фаза: отдельная Release-сборка тестового проекта → `task0-green-build.log`
- [x] Зелёная фаза: прогон `--no-build` → `task0-green.log`, телеметрия, зачистка
- [x] Финальные гейты: `git diff --name-status`, `git diff --check`

## Подготовка

Команда (job `bash-ca3e5404e7e4497e`, лог `/tmp/datacluster-stage13-checks/task0-prep.log`):
`mkdir -p /tmp/datacluster-stage13-checks/docker-config && ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage13-checks/docker-config/cli-plugins && { ls -d /tmp/datacluster-etcdm-it-*; docker ps -a --filter name=etcdm- …; docker network ls --filter name=etcdm- …; docker volume ls --filter name=etcdm- …; }`

Факт: `ls -d /tmp/datacluster-etcdm-it-*` → `No such file or directory`, `EXIT=1`; контейнеров/сетей/томов `etcdm-*` нет (`EXIT=0` у списков, пустой вывод). Обход через `/tmp` (изоляция кэшей NuGet/Docker и симлинка `cli-plugins` по правилу ветки для недоступных системных каталогов/ресурсов) применён к запускам; правок репозитория для обхода нет.

## Красная фаза

Команда (job `bash-6cc087cca8ac48f8`, лог `/tmp/datacluster-stage13-checks/task0-red.log`, телеметрия/зачистка `/tmp/datacluster-stage13-checks/task0-red-telemetry.log`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~SeedBootstrapIntegrationTests"`

Ожидалось: `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1`, `EXIT=0`; `ls -d /tmp/datacluster-etcdm-it-*` пуст (`EXIT=1`).

Фактические результаты: `Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 129 ms - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0`; `ls -d /tmp/datacluster-etcdm-it-*` → `No such file or directory`, `EXIT=1`; контейнеров/сетей/томов `etcdm-*` нет (пустые списки, `EXIT=0`). Дефект воспроизведён: тест зелёный, телеметрия не создана.

## Правка файла

`src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs` — единственный изменяемый файл:
1. `DockerLogsAsync(string name)` теперь запускает `docker logs --tail 20000 {name}` с `RedirectStandardOutput=true`/`RedirectStandardError=true`, читает оба потока `ReadToEndAsync(CancellationToken.None)` до `WaitForExitAsync`, при `ExitCode != 0` возвращает `""`, иначе `stdout + stderr`. Новых таймаутов нет; `RunDockerAsync` не изменён (только уточнён комментарий: только stdout).
2. В `DisposeAsync` пустой `catch (Exception)` заменён на `catch (Exception ex)` с записью `ex.ToString()` в `{telemetryDir}/telemetry-error.txt`; вложенный `catch (Exception)` сохраняет продолжение teardown. Пароль/`PEM` в файл ошибки не добавляются; `docker logs` пароль не содержит.
3. Комментарии обновлены: `RunDockerAsync` — только stdout; `DockerLogsAsync` — захват stdout+stderr (etcd пишет в stderr). Логика логирования (условия `logs.Length > 0`, имена файлов) и teardown не изменены.

## Зелёная фаза: сборка

Команда (job `bash-b1833c0054334bba`, лог `/tmp/datacluster-stage13-checks/task0-green-build.log`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release`

Ожидалось: `EXIT=0`, 0 предупреждений / 0 ошибок. Факт: `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`, `EXIT=0` (6,98 с).

## Зелёная фаза: прогон, телеметрия и зачистка

Команда (job `bash-107eae2d81de4f97`, лог `/tmp/datacluster-stage13-checks/task0-green.log`, проверки телеметрии/зачистки `/tmp/datacluster-stage13-checks/task0-green-checks.log`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~SeedBootstrapIntegrationTests"`

Ожидалось: `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1`, `EXIT=0`; новый каталог `/tmp/datacluster-etcdm-it-<RunTag>` с непустым `etcd-seed.log`, `telemetry-error.txt` отсутствует; контейнеров/сетей/томов `etcdm-*` нет.

Фактические результаты: `Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 130 ms - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0`.

Телеметрия (лог `/tmp/datacluster-stage13-checks/task0-green-checks.log`):
- новый каталог `/tmp/datacluster-etcdm-it-a54d98b6` (`EXIT=0`);
- `etcd-seed.log` — 10006 байт (`EXIT=0`), содержит реальные строки etcd-логов (stderr), утечки тестового пароля: 0 вхождений (`grep -cF` → `0`, `EXIT=1` при отсутствии совпадений);
- `brave_mcnulty.log` — 10006 байт (второй контейнер сети, снятый циклом `ps --filter network=…`, пароль: 0 вхождений);
- `telemetry-error.txt` отсутствует (`No such file or directory`, `EXIT=1`) — ошибки телеметрии не было.

Зачистка: `docker ps -a --filter name=etcdm-`, `docker network ls --filter name=etcdm-`, `docker volume ls --filter name=etcdm-` — пустые (`EXIT=0` у списков, финальный `EXIT=0`); остатков контейнеров/сетей/томов `etcdm-*` нет.

## Финальные гейты

Команды (job `bash-7a98c3c6aa17440f`, лог `/tmp/datacluster-stage13-checks/task0-final-gates.log`; job `bash-44048dadf5324951`, лог `/tmp/datacluster-stage13-checks/task0-final-gates-scoped.log`):
- `git diff --name-status` → `EXIT=0`, 2 строки: `M docs/superpowers/2026-12-20-etcd-gateway/spec.md` (предсуществующее изменение другого субагента по плану §1.2/§6.1, задачей 0 не трогалось и в состав задачи 0 не входит) и `M src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs` — **ровно 1 M в скоупе задачи**: `git diff --name-status -- src/` и `git diff --name-status -- src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs` дают ровно одну строку `M …/EtcdMembershipEnvironment.cs`, `EXIT=0`.
- `git diff --check` → пустой вывод, `EXIT=0`.
- Дифф task 0: 34 строки (+/−), только `DockerLogsAsync`, `catch (Exception ex)` в `DisposeAsync` и комментарии; `RunDockerAsync`, бюджеты, логика логирования и teardown не изменены.

## Отклонения, обходы и непроверенное

- Обход через `/tmp`: по правилу ветки для недоступных системных/пользовательских каталогов и внешних ресурсов кэши NuGet (`NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`) и `DOCKER_CONFIG` с симлинком `cli-plugins` вынесены в `/tmp/datacluster-stage13-checks/`; правок файлов репозитория для обхода нет. `api.nuget.org` и registry не потребовались: restore/сборка из локального кэша прошли (`EXIT=0`, 0 предупреждений/ошибок).
- Отклонение от формулировки «`git diff --name-status` (ровно 1 M)»: глобально в worktree 2 M из-за предсуществующего `spec.md` (изменён отдельным субагентом до задачи 0, по плану §1.2/§6.1 не откатывается и не входит в 30 путей части 1); в текущей задаче ровно 1 M — `EtcdMembershipEnvironment.cs`.
- Не проверено: ветка записи `{telemetryDir}/telemetry-error.txt` при реальном исключении в блоке телеметрии (на зелёном прогоне исключений нет; файл отсутствует); полная интеграционная серия `EtcdNode.IntegrationTests` (94 теста) и гейты задач 5/6/части 1 — вне объёма задачи 0. Коммиты не делались.
