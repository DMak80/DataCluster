# Task 7 этапа 3 — журнал выполнения

Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-3` (ветка `feat-s3worker-stage-3`).
Дата: 2026-12-26.

## Чек-лист шагов

- [x] Прочитать обязательные документы и код
- [x] Написать 4 интеграционных теста `Api/WorkerCountEndpointTests.cs`
- [x] Release-сборка (отдельная команда)
- [x] Юнит-тесты (отдельная команда, `--no-build`)
- [x] `DataCluster.E2ePrepare` (отдельная команда, `[PHASE]`)
- [x] Интеграционные тесты (отдельная команда, `--no-build`)
- [x] Зачистка own-only и телеметрия после каждой серии

## 1. Обязательные документы и код

Прочитаны: `AGENTS.base.md`, `TASKS.md` §5–§7, `REVIEW.md`, `TESTS.md`, `AGENTS.md` worktree; `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` §1–§5, §7, §8, `draft.md`; `arch/etcdnode/07-api.md` §2, `00-etcd-contract.md` §1/§2/§6.2, `09-api-sections.md` §2/§6; `stage-3/plan.md` Task 7 (строки 558–584), §6.2 (626–657), §6.3 (659–665); `EtcdNodeEnvironment.cs`, `Api/AdminPanelWorkersEndpointTests.cs`, `Api/TestPki.cs`, `Core/Workers/WorkerCountKeys.cs`; дополнительно `WorkerCountHandler.cs`, `PutEtcdConfigHandler.cs`, `ApiModule.cs`, `EtcdConfigJson.cs`, `EtcdContourMembers.cs`.

Ключевые факты:
- `EtcdNodeEnvironment` — 3 узла с auth etcd, mTLS-грань `:8080`, `ApiCaPem/ApiCaKeyPem` для выпуска сертов через `TestPki.IssueCertificate`; `/settings/installation_id` не сидится → `external = 3`, гвард кворума для `nodes=3`/`2` соблюдён.
- `EtcdNodeEnvironment` не монтирует docker.sock (`unix:///run/etcdnode-no-docker.sock`): создание/удаление контейнеров выравниванием в этой фикстуре не проверяется.
- `PUT /api/admin-panel/workers/{type}/count`: `{"count":N}` → `{"type":"...","count":N}`; для `etcdnode` RMW `/etcd/config` с сохранением `created_unix`, для `s3worker` RMW `/workers/counts/s3worker` по `mod_revision`; 400/404/409/503; 401/403 до обработчика.
- Общие ключи серии — `/workers/counts/s3worker` и `/etcd/config`; оба удаляются в `finally` с ассертом чистоты.

## 2. Реализация тестов

Создан `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerCountEndpointTests.cs` — ровно 4 теста по перечню плана Task 7 Шаг 1:
1. `AdminPanelCert_PutWorkersEtcdnodeCount_200_UpdatesEtcdConfig_PreservesCreatedUnix` — CN `adminpanel`, `{"count":3}` → 200 `{"type":"etcdnode","count":3}`, `/etcd/config` `nodes=3, created_unix>0`; `{"count":2}` → 200, `created_unix` сохранён; `/workers/counts/etcdnode` отсутствует; `finally` удаляет `/etcd/config` + ассерт `null`.
2. `AdminPanelCert_PutWorkersS3WorkerCount_200_WritesCountKey_Rmw` — `{"count":2}` → 200, ключ `"2"`; `{"count":0}` → 200, ключ `"0"`; `finally` удаляет `/workers/counts/s3worker` + ассерт отсутствия.
3. `AdminPanelCert_PutWorkersCount_InvalidBody_400_UnknownType_404` — `{"count":-1}`, `{"count":1.5}`, `{}`, `not-json` → 400; `/workers/unknown/count` → 404; ни один ключ не создан.
4. `ForeignCn_403_NoCert_401_OnWorkersCountPut` — CN `etcdnode`, CN `s3worker` → 403; без серта → 401; ключи не созданы.

Короткий поллинг до 30 с шагом 1 с без фиксированного sleep (`WaitForValueAsync`, `WaitForConfigAsync`), `[Collection(EtcdNodeCollection.Name)]`, own-only чистка в `finally` с ассертом чистоты ключей; контейнеры/тома/сеть и телеметрия — `EtcdNodeEnvironment.DisposeAsync`.

## 3. Release-сборка

Команда (отдельная, env-префикс при команде, полный лог):
`mkdir -p /tmp/datacluster-stage3-t7-nuget/http /tmp/datacluster-stage3-t7-nuget/plugins /tmp/datacluster-stage3-t7-nuget/scratch && DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-t7-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-t7-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-t7-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-t7-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7-build.log`

Результат: `/tmp/stage3-t7-build.log`, `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `Time Elapsed 00:00:01.27`.
Обход NuGet через `/tmp` применён превентивно по зафиксированной в Task 2–6 причине: системный NuGet http-cache `/Users/demakaev/.local/share/NuGet/http-cache` недоступен по правам (`NU1900`, `Warning As Error`); кэши вынесены в `/tmp/datacluster-stage3-t7-nuget/{http,plugins,scratch}`, `-p:NuGetAudit=false`; файлы репозитория не менялись, гейт не ослаблен (реальная сборка прошла).

## 4. Юнит-тесты

Отдельная команда, 7 серий, `--no-build`, env-префикс при каждой команде (полные логи `/tmp/stage3-t7-unit-<project>.log`, проверки `/tmp/stage3-t7-unit-<project>-check.log`, сводка `/tmp/stage3-t7-unit-loop.log`):
`for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo > "/tmp/stage3-t7-unit-$p.log" 2>&1; echo "EXIT=$?" >> "/tmp/stage3-t7-unit-$p.log"; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' "/tmp/stage3-t7-unit-$p.log" > "/tmp/stage3-t7-unit-$p-check.log" 2>&1; echo "EXIT=$?" >> "/tmp/stage3-t7-unit-$p-check.log"; done > /tmp/stage3-t7-unit-loop.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7-unit-loop.log`

Счётчики (`Failed: 0, Skipped: 0` во всех):
- Shared.Core: `Passed: 70`, EXIT=0, check EXIT=0
- Shared.Docker: `Passed: 92`, EXIT=0, check EXIT=0
- Shared.Etcd: `Passed: 128`, EXIT=0, check EXIT=0
- Shared.Metrics: `Passed: 28`, EXIT=0, check EXIT=0
- EtcdNode: `Passed: 616`, EXIT=0, check EXIT=0
- StartupPanel: `Passed: 177`, EXIT=0, check EXIT=0
- AdminPanel: `Passed: 160`, EXIT=0, check EXIT=0
- Итого **1271**, 7 `EXIT=0`, 7 check `EXIT=0`, loop `EXIT=0`.

Зачистка после серии (own-only snapshot §6.2): `/tmp/datacluster-stage3-cleanup-t7-unit.log`, `DIFF_ids_EXIT=0`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0`, пустой diff; снимки `/tmp/datacluster-stage3-before-t7-unit.{ids,vols,nets}` (5/257/5) и `/tmp/datacluster-stage3-after-cleanup-t7-unit.{ids,vols,nets}`. Новых docker-объектов серия не создавала; чужой живой контур не тронут.

## 5. DataCluster.E2ePrepare

Отдельная команда, полный лог в файл.

1. Попытка 1 (`/tmp/stage3-t7-e2eprepare.log`): `EXIT=134` (Unhandled `ApplicationException`, `dotnet publish` → 1). Причина — песочница запрещает запись в глобальный packages-каталог `/Users/demakaev/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` (`Access to the path ... is denied`, `Operation not permitted`), дочерний лог `/tmp/datacluster-e2e-static-process-fallback-30634-etcdnode-publish.log`. Инфраструктурная проблема прав, не дефект кода.
2. Повтор с обходом только через `/tmp` (по зафиксированному в этапе 2 рецепту, файлы репозитория/версии/бюджеты не меняются): `NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages` (готовый кэш с RID-пакетами 11.0.0), `NUGET_AUDIT=false`, `DOCKER_CONFIG=/tmp/datacluster-stage3-t7-docker-config` (симлинк `cli-plugins` → `~/.docker/cli-plugins`, копия `config.json`), `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

Точная команда:
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-t7-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-t7-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-t7-nuget/scratch NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages NUGET_AUDIT=false DOCKER_CONFIG=/tmp/datacluster-stage3-t7-docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/stage3-t7-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7-e2eprepare.log`

Результат: `/tmp/stage3-t7-e2eprepare.log`, `EXIT=0`, `[PHASE] e2e-prepare: done in 42 s — tests can be run`. Publish на хосте (self-contained `linux-arm64`), в образы — только publish-артефакты (`etcdnode:dev` 9 с publish + 5 с build; `startup-panel:dev` 5 с + 5 с; `adminpanel:dev` npm ci 2 с + npm build 1 с + publish 6 с + build 9 с; service-probe уже локально); статические логи `/tmp/datacluster-e2e-static-process-*.log`, ни одна фаза не превысила 60 с.
Побочный эффект npm build — изменение `src/DataCluster.AdminPanel.Api/wwwroot/index.html` (hash бандла) — откатан `git checkout --`, `/tmp/stage3-t7-restore-sideeffect.log`, `EXIT=0`.

## 6. Интеграционные тесты

Отдельная команда, `--no-build`, env-префикс при команде (полный лог `/tmp/stage3-t7-green-test.log`, гейт-проверка `/tmp/stage3-t7-green-test-check.log`):
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-t7-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-t7-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-t7-nuget/scratch NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages NUGET_AUDIT=false DOCKER_CONFIG=/tmp/datacluster-stage3-t7-docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerCountEndpointTests" > /tmp/stage3-t7-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage3-t7-green-test.log`

Результат: `Passed! - Failed: 0, Passed: 4, Skipped: 0, Total: 4, Duration: 2 s`, `EXIT=0`; `grep`-проверка точных счётчиков `/tmp/stage3-t7-green-test-check.log`: `EXIT=0`. Тесты не перезапускались.

Телеметрия (снята в `EtcdNodeEnvironment.DisposeAsync` ДО удаления контейнеров): `/tmp/datacluster-etcdn-it-04f8a581/node1.log` (245458 байт), `node2.log` (36614), `node3.log` (36615). В `node1.log` зафиксированы реальные запросы `PUT https://localhost:58511/api/admin-panel/workers/{etcdnode,s3worker}/count` с кодами 200/400/404/403/401 (18 совпадений по маршруту/метрике); динамический host-порт, литералов нет. Ни одна фаза не превысила 60 с, `[PHASE]`-метка зафиксирована в `/tmp/stage3-t7-e2eprepare.log` и `/tmp/datacluster-stage3-cleanup-t7-int.log`.

## 7. Зачистка, телеметрия, расхождения

- **После юнит-серии:** `/tmp/datacluster-stage3-cleanup-t7-unit.log`, `DIFF_ids_EXIT=0`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0`, пустой diff; снимки `/tmp/datacluster-stage3-{before,after,after-cleanup}-t7-unit.{ids,vols,nets}` (5/257/5 → 5/257/5). Новых docker-объектов не было.
- **После E2ePrepare + интеграционной серии:** `/tmp/datacluster-stage3-cleanup-t7-int.log`, `DIFF_ids_EXIT=0`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0`, пустой diff; снимки `/tmp/datacluster-stage3-{before,after,after-cleanup}-t7-int.{ids,vols,nets}`. Все объекты тест-контура (`etcdn-<run>-net`, `testcontainers-ryuk-*`, именованные тома) удалены самим teardown; страховочный гейт ничего удалять не потребовал. Чужой живой контур `startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, сети `datacluster-contour`, `startup-panel_default` не тронут.
- **Расхождения / инфраструктурные обходы:**
  1. Права на системный NuGet http-cache (`NU1900`) и глобальный packages-каталог `/Users/demakaev/.nuget/packages` (RID-пакет `linux-arm64` для self-contained publish), а также на `~/.docker/buildx/activity`: обход только через `/tmp` (`NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`, `NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages`, `NUGET_AUDIT=false`, `DOCKER_CONFIG=/tmp/datacluster-stage3-t7-docker-config`, `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`). Файлы репозитория, версии пакетов, таймауты/бюджеты и assertions не менялись; штатные гейты реально прошли (`EXIT=0`, ожидаемые счётчики).
  2. Во время серии внешним агентом пересоздан чужой контейнер `/adminpanel-8e52` (`d7486fca418a` → `9b4beaf890f3`). Он пропущен own-only гейтом (`SKIP foreign container ...`), а сравнение ID контейнеров выполнено по нормализованным именам (`/tmp/datacluster-stage3-norm-{before,after-cleanup}-t7-int.ids`) — три `DIFF_*_EXIT=0` при unchanged foreign contour по именам.
  3. Побочный эффект `npm run build` внутри `E2ePrepare` (hash в `src/DataCluster.AdminPanel.Api/wwwroot/index.html`) откатан; `/tmp/stage3-t7-restore-sideeffect.log`, `EXIT=0`.
- **Не проверено (вне скоупа Task 7 / ограничение фикстуры):** полная интеграционная серия EtcdNode (включая 4 известных внеобластных фейла из `stage-2/lead-log.md:170-175`) и AdminPanel-интеграции — Task 8; создание/удаление контейнеров выравниванием на живом контуре с docker.sock — `EtcdNodeEnvironment` не монтирует сокет (`unix:///run/etcdnode-no-docker.sock`), проверяется на этапах 6/14.

