# Task 7 fix log — review item 1

Рабочий worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-3`

## План работы

- [x] Прочитать обязательные документы и целевой тест-файл
- [x] Правка `WorkerCountEndpointTests.cs` (пункт 1 ревью)
- [ ] Release-сборка отдельной командой (полный лог, EXIT=0, 0 Warning/Error)
- [ ] Целевая интеграционная серия отдельной командой (`--no-build`, `--filter "FullyQualifiedName~WorkerCountEndpointTests"`, EXIT=0, Passed: 4)
- [ ] Полная own-only зачистка контейнеров/томов/сетей по snapshot-методу §6.2

## Результаты

### 1. Обязательное чтение

Прочитаны: `/Users/demakaev/ZCodeProject/AGENTS.base.md`, `/Users/demakaev/ZCodeProject/TASKS.md` §5–§7, `/Users/demakaev/ZCodeProject/REVIEW.md`, `/Users/demakaev/ZCodeProject/TESTS.md`, `AGENTS.md` worktree; `stage-3/review-task-7.md` (п. 1), `stage-3/plan.md` (Task 7, §6.2/§6.3), `stage-3/task-7-log.md`; `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerCountEndpointTests.cs`.

### 2. Правка (пункт 1 ревью, рекомендуемый вариант — явные value-ассерты)

Файл: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-3/src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerCountEndpointTests.cs`.

Добавлены 3 точные проверки после ожиданий (без изменения хелперов, бюджетов/таймаутов 30 с, скипов и ретраев):
- `:96` `config3!.Nodes.Should().Be(3, "/etcd/config nodes must be 3 after PUT .../etcdnode/count");`
- `:107` `config2!.Nodes.Should().Be(2, "/etcd/config nodes must be 2 after the second PUT");`
- `:142` `stored2!.Value.Should().Be("2", $"{key} must be 2 after the first PUT");`

Все остальные места поллинга уже имеют точные ассерты (`parsed.Should().Be(0)`, `remaining.Should().BeNull(...)`). Ложный зелёный при истечении 30 с и неверном значении ключа устранён: хелпер вернёт `current`, а value-ассерт упадёт с фактическим значением.

### 3. Release-сборка

Отдельная команда (фон, env-префикс при команде, полный лог в файл):
`mkdir -p /tmp/datacluster-stage3-t7fix-nuget/http /tmp/datacluster-stage3-t7fix-nuget/plugins /tmp/datacluster-stage3-t7fix-nuget/scratch && DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-t7fix-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-t7fix-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-t7fix-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t7fix-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7fix-build.log`

Результат: `/tmp/stage3-t7fix-build.log`, `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `Time Elapsed 00:00:01.56`. Обход NuGet через `/tmp` (кэши вынесены из недоступного по правам системного http-cache, `-p:NuGetAudit=false`); файлы репозитория не менялись, сборка реальная.

### 4. Целевая интеграционная серия

Снимок до серии: `/tmp/datacluster-stage3-before-t7fix-int.{ids,vols,nets}` (`IDS_EXIT=0`, `VOLS_EXIT=0`, `NETS_EXIT=0`).

Отдельная команда (фон, `--no-build`, env-префикс при команде, полный лог):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-t7fix-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-t7fix-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-t7fix-nuget/scratch NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages NUGET_AUDIT=false DOCKER_CONFIG=/tmp/datacluster-stage3-t7-docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerCountEndpointTests" > /tmp/stage3-t7fix-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7fix-test.log`

Результат: `/tmp/stage3-t7fix-test.log`, `EXIT=1`, `Failed: 3, Passed: 1, Skipped: 0, Total: 4, Duration: 1 s`. Ожидаемый зелёный гейт (`Failed: 0, Passed: 4`) **НЕ достигнут**.

Причина (полный разбор по телеметрии, без перезапуска «наугад»):
- `/tmp/datacluster-etcdn-it-b977cf76/node1.log`: `PUT .../api/admin-panel/workers/{etcdnode,s3worker}/count` от CN `adminpanel` завершаются `404 0`, `Request reached the end of the middleware pipeline without being handled by application code`; 403/401-проверки прошли. Маршрут Task 4 в работающем образе отсутствует.
- `/tmp/datacluster-etcdn-it-04f8a581/node1.log` (серия Task 7 в 15:08, до пересборки образа): те же запросы выполняли `Executing endpoint 'HTTP: PUT /api/admin-panel/workers/{type}/count'` → 200/400/404/403/401.
- `/tmp/datacluster-e2e-static-process-fallback-32824-etcdnode-publish.log` (15:12): параллельный агент этапа 4 из worktree `feat-s3worker-stage-4` выполнил publish `DataCluster.EtcdNode.App` и пересобрал общий образ `datacluster/etcdnode:dev` (`sha256:a8c25c763899`, `-image.log`), в котором нет маршрута Task 4 (ветка stage-4 не содержит кода Task 4 этапа 3).
- Код приложения и образ в нашем worktree не менялись; правка затронула только тест-файл. Падение вызвано коллизией общего docker-образа при параллельном тяжёлом прогоне, а не value-ассертами (достигнуты только строки 91/137/174 до новых ассертов `:96/:107/:142`).
- Диагностика: `/tmp/datacluster-stage3-t7fix-diag.log`, `/tmp/datacluster-stage3-t7fix-image.log`, `/tmp/datacluster-stage3-t7fix-telem.log`.

### 5. Зачистка own-only

Снимки после серии: `/tmp/datacluster-stage3-after-t7fix-int.{ids,vols,nets}`; страховочный гейт по snapshot-методу §6.2 (без `xargs -r`): `/tmp/datacluster-stage3-cleanup-t7fix-int.log`, итоговая сверка `/tmp/datacluster-stage3-cleanup-t7fix-int-summary.log`, инспекция `/tmp/datacluster-stage3-t7fix-inspect.log`.

Гейт удалил ТОЛЬКО 1 новый объект нашей серии — контейнер `2f9adcef37b2` (testcontainers ryuk): `new ids=1`, `new vols=0`, `new nets=0`. Чужой живой контур (`adminpanel-8e52`, `startup-panel`, `etcd-node-8e52-*`, `datacluster-contour`, `startup-panel_default`) не тронут.

`DIFF_ids_EXIT=1`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=1` (в логе `/tmp/datacluster-stage3-cleanup-t7fix-int.log` метки `DIFF_=…` из-за `$k_EXIT` в шаблоне плана §6.2; корректные метки в `-summary.log`): во время серии внешним агентом удалены контейнер `a21541cf0991` и сеть `0bd716872113`, присутствовавшие в до-снимке; нашим гейтом они не удалялись. Критерий «три DIFF_*_EXIT=0 и пустой diff» из-за внешней активности не выполнен, own-only чистота нашей серии подтверждена.

## Не проверено

- Зелёный прогон целевой серии (`Failed: 0, Passed: 4, Skipped: 0, Total: 4`) — не проверено: блокируется пересборкой общего образа `datacluster/etcdnode:dev` параллельным агентом этапа 4. Вопрос о восстановлении образа из нашего worktree и повторе серии отправлен лиду этапа 3.
- Полная интеграционная серия EtcdNode (`DataCluster.E2ePrepare`, все тесты) — вне скоупа правки, не запускалась.
