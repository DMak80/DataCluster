# Task 6 — журнал выполнения (этап 2)

Ветка: `feat-s3worker-stage-2`, база `643d388`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-2`.

## Чек-лист

- [x] Прочитать обязательные документы, план Task 6, Global Constraints, §6 и канон `arch/etcdnode/**`
- [x] Изучить харнесс и код Tasks 1–5, снять snapshot до серии
- [x] Написать `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs` (3 теста)
- [x] Шаг 1 (GREEN/verify): Release-сборка (отдельная команда, лок `/tmp/stage2-build.lock`)
- [x] Шаг 2 (GREEN/verify): `DataCluster.E2ePrepare` (отдельная команда, `[PHASE]` + тайминг)
- [x] Шаг 3 (GREEN/verify): интеграционный тест `--no-build` (отдельная команда)
- [x] Шаг 4: полная зачистка own-only по snapshot-методу §6.2, `diff -u` по ids/vols/nets, телеметрия

## Прочитанные документы

До начала работы прочитаны: `AGENTS.base.md`, `TASKS.md`, `TESTS.md`, `REVIEW.md`,
`AGENTS.md` worktree; `spec.md` §4.4, §7, §8 п. 2; `draft.md`; `stage-2/plan.md`
Task 6 (строки 376–399), Global Constraints (13–20), §6 «Гейты и тесты»
(432–500); канон `arch/etcdnode/`: `00-etcd-contract.md` §1, `07-api.md` §2,
`09-api-sections.md` §2/§6, `12-worker-coordination.md` §1–§3,
`processes/enums.md` §9–§10, `processes/j-worker-coordination.md` §1–§4;
харнесс `EtcdNodeEnvironment.cs`, `Api/{ApiSectionsTests,TestPki,EtcdNodeApiFactory}.cs`,
`Core/Etcd/EtcdDomainKeys.cs`, `Shared.Etcd/Client/IEtcdGateway.cs`, `EtcdGateway.cs`.

Канон подтверждает: отметки `etcdnode` формирует лидер из `/etcd/instances/<id>`,
`/etcd/api/<id>` (`address` = `url`, `leader_claim` = держатель `/etcd/leader`,
`unix` = момент наблюдения, `updated_unix` = момент записи); статус по давности
`now - unix` с порогами `activeSec=30`/`unreachableSec=90`; наблюдаемый лидер —
единственный `ACTIVE` с `leader_claim=true` и минимальным `unix` (при равенстве —
мин. `instance` Ordinal); `items` сортируются по `instance` (Ordinal);
`GET /api/admin-panel/workers/{type}` отдаёт 200/404/503, CN-проверка до
обработчика (401 без серта, 403 чужой CN).

## Харнесс и код Tasks 1–5

`EtcdNodeEnvironment` поднимает три узла `node1/node2/node3` образа
`datacluster/etcdnode:dev` в сети `etcdn-<RunTag>-net` (GUID-тег), динамические
host-порты, auth etcd, `DisposeAsync` снимает docker-логи в
`/tmp/datacluster-etcdn-it-<RunTag>` ДО удаления и выполняет ассерт чистоты
контейнеров/томов/сети. `CreateApiClientWithCert(name, certPem, keyPem)` и
`TestPki.IssueCertificate(caPem, caKeyPem, cn)`
позволяют выпустить клиентский серт нужного CN от CA контура; `Gateway` —
аутентифицированный доступ к etcd (`RangeAsync`, `PutAsync`, `DeleteAsync`).

Код Tasks 1–5 на месте: `Core/Workers/{WorkerCoordinationKeys,WorkerHeartbeat,
WorkerStatus,WorkerCoordinationStore}.cs`, `App/Loops/WorkerCoordinationProcess.cs`,
`App/Api/Operations/AdminPanelWorkersHandler.cs`, маршрут в `ApiModule.cs:188–204`.
`WorkerHeartbeat.TryParse` проверяет абсолютный `https`-URL и положительные
`unix`/`updated_unix`; `WorkerCoordinationRules.BuildItems` реализует сортировку
и правило наблюдаемого лидера; `WorkerCoordinationStore` читает/пишет обычные
ключи без кэша и без lease; процесс J подключён в фазу `coordination` лидерского
тика после `services`.

## Снимок docker до серии

Снят фоновой командой `bash-f89f09e4363b4bed`, полный лог
`/tmp/datacluster-stage2-snapshot-before-task6.log`, списки
`/tmp/datacluster-stage2-before-task6.{ids,vols,nets}`.
Чужой живой контур присутствует и не трогается: `startup-panel`,
`adminpanel-8e52`, `etcd-node-8e52-abeb2ca63a27b5ba`,
`etcd-node-8e52-4e831b7e711592df`, `etcd-node-8e52-f39dbcca2221b955`,
сети `datacluster-contour`, `startup-panel_default`; образ
`datacluster/etcdnode:dev` (`b37bfcdf8ef1`) локально есть.

## Написание тестов

Создан `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs`
(`[Collection(EtcdNodeCollection.Name)]`, 3 `[Fact]`):

1. `AdminPanelCert_GetWorkersEtcdnode_200_FromProcessJ` — CN `adminpanel`,
   поллинг 1 с / бюджет ≤ 30 с до 200 с 3 элементами и совпадением с прямым
   чтением `/workers/coordination/etcdnode/heartbeats/**`; ассерты сортировки
   Ordinal, `ACTIVE`, абсолютного `https://<instance>:8080`, ровно одного
   `leader=true`, `last_seen_unix > 0`, полей `address`/`leader_claim`/`unix`/
   `updated_unix` в etcd.
2. `AdminPanelCert_GetWorkersS3Worker_200_StatusesAndObservedLeader` — 4
   own-only отметки с GUID-префиксом (`now-5/20/50/100`, `leader_claim=true`) и
   адресами `https://<id>:8080`; ассерты `ACTIVE`/`ACTIVE`+лидер `b`/
   `STALE`/`UNREACHABLE`, `address`, `last_seen_unix`; в `finally` — удаление
   только своего префикса и ассерт чистоты.
3. `UnknownType_404_ForeignCn_403_NoCert_401` — 404 / 403 / 401.

RED-фаза не применяется (план строка 387). Бюджеты бутстрапа и таймауты не
менялись; фиксированных sleeps нет (шаг поллинга 1 с).

## Шаг 1: Release-сборка

Отдельная фоновая команда, лок `/tmp/stage2-build.lock` захвачен (≤20 с) и
обязательно снят `rmdir` после сборки; env-префикс при команде, NuGet-кэши в
`/tmp/stage2-t6-nuget-*`, полный вывод в файл:

`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage2-t6-nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t6-nuget-plugins NUGET_SCRATCH=/tmp/stage2-t6-nuget-scratch dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t6-green-build-3.log 2>&1; echo EXIT=$? >> /tmp/stage2-t6-green-build-3.log`

Попытки 1–2 (`/tmp/stage2-t6-green-build.log`, `-2.log`) выявили две ошибки
именования positional-аргументов `WorkerHeartbeat` в новом тесте
(`leaderClaim` → `LeaderClaim`, `unix`/`updatedUnix` → `Unix`/`UpdatedUnix`),
исправлены в тест-файле; Production-код Tasks 1–5 не менялся.

Итог: `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0`
(`/tmp/stage2-t6-green-build-3.log:26–31`; обёртка лока —
`/tmp/stage2-t6-build-wrapper-3.log`).

## Шаг 2: DataCluster.E2ePrepare

Отдельная фоновая команда, полный лог в файл.

1. Попытка 1 (`bash-aa9fcfe3f3ef4189`, `/tmp/stage2-t6-e2eprepare.log`):
   `EXIT=134`. Причина — `dotnet publish -r linux-arm64 --self-contained` не
   смог создать `/Users/demakaev/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0`
   (`Access to the path ... is denied`, дочерний лог
   `/tmp/datacluster-e2e-static-process-fallback-95120-etcdnode-publish.log`).
2. Попытка 2 (`bash-6c43d257bd4c4047`, `/tmp/stage2-t6-e2eprepare-2.log`):
   `EXIT=134`. Publish прошёл, но `docker build` не смог писать в
   `/Users/demakaev/.docker/buildx/activity/.tmp-...` (`operation not permitted`).
3. Попытка 3 (`bash-c9357e4505b64523`, `/tmp/stage2-t6-e2eprepare-3.log`):
   `EXIT=0`, `[PHASE] e2e-prepare: done in 36 s — tests can be run`; три образа
   пересобраны на хосте из publish-артефактов (`etcdnode:dev` 3 с publish + 5 с
   docker build, `startup-panel:dev` 5 с + 5 с, `adminpanel:dev` npm ci 2 с +
   npm build 2 с + publish 6 с + docker build 10 с), service-probe уже локально.

**Инфраструктурный обход только через `/tmp`** (файлы репозитория, версии
пакетов, бюджеты и assertions не менялись; согласован с лидом): добавлены
`NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages` (готовый кэш с
RID-пакетами 11.0.0), `NUGET_AUDIT=false`, `DOCKER_CONFIG=/tmp/datacluster-stage2-checks/docker-config`
(симлинк `cli-plugins` → `~/.docker/cli-plugins`, лог
`/tmp/stage2-t6-docker-config-setup.log`) и
`DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`. Штатный гейт
после обхода реально прошёл (`EXIT=0`). Побочный эффект npm build — изменение
`src/DataCluster.AdminPanel.Api/wwwroot/index.html` — откатан
(`/tmp/stage2-t6-restore-sideeffect.log`, `EXIT=0`).

Точная команда успешного запуска:

`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage2-t6-nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t6-nuget-plugins NUGET_SCRATCH=/tmp/stage2-t6-nuget-scratch NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages NUGET_AUDIT=false DOCKER_CONFIG=/tmp/datacluster-stage2-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/stage2-t6-e2eprepare-3.log 2>&1; echo EXIT=$? >> /tmp/stage2-t6-e2eprepare-3.log`

## Шаг 3: интеграционный прогон

Отдельная фоновая команда `bash-ff681506d564487c`, `--no-build`, env-префикс
при команде, полный лог `/tmp/stage2-t6-green-test.log`:

`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage2-t6-nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t6-nuget-plugins NUGET_SCRATCH=/tmp/stage2-t6-nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage2-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~AdminPanelWorkersEndpointTests" > /tmp/stage2-t6-green-test.log 2>&1; echo EXIT=$? >> /tmp/stage2-t6-green-test.log`

Результат: `Passed! - Failed: 0, Passed: 3, Skipped: 0, Total: 3, Duration: 2 s`,
`EXIT=0` (`/tmp/stage2-t6-green-test.log:4–5`). Тестами подтверждены:
отметки `etcdnode` от процесса J с прямым чтением из etcd, статусы
`ACTIVE`/`STALE`/`UNREACHABLE` и наблюдаемый лидер `s3worker` с own-only
чисткой GUID-префикса, коды 404/403/401.

## Шаг 4: зачистка и телеметрия

Snapshot-зачистка own-only по §6.2 (`bash-d9b20939f56b4a36`), полный лог
`/tmp/datacluster-stage2-cleanup-task6.log`:
- до серии: `/tmp/datacluster-stage2-before-task6.{ids,vols,nets}`;
- после финальной строки прогона: `/tmp/datacluster-stage2-after-task6.{ids,vols,nets}`;
- `comm -13` дал один новый ID `1d410de3610c` — это **пересозданный внешним
  контуром** контейнер `/adminpanel-8e52` (после пересборки образа
  `datacluster/adminpanel:dev` в `E2ePrepare`); он НЕ удалён
  (`SKIP_EXTERNAL`), чужие контейнеры/сети не тронуты;
- тестовый `testcontainers-ryuk-*` уже завершился к моменту зачистки;
- `REMOVE_VOLS_EXIT=0`, `REMOVE_NETS_EXIT=0`;
- `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0`;
- `DIFF_ids_EXIT=1` **исключительно по внешнему контуру**: старый ID
  `84f601917aca` заменён на `1d410de3610c` у того же `adminpanel-8e52`;
  собственных контейнеров/томов/сетей после серии нет (список имён в
  `/tmp/datacluster-stage2-cleanup-task6.log:26–31` совпадает с до-серийным).
- телеметрия: `EtcdNodeEnvironment.DisposeAsync` снял docker-логи всех трёх
  узлов ДО удаления в `/tmp/datacluster-etcdn-it-6b777b58/{node1,node2,node3}.log`;
  `inspect`/`logs` единственного нового (внешнего) контейнера сохранены в
  `/tmp/datacluster-stage2-{inspect,logs}-task6-1d410de3610c.*`, ассерт чистоты
  фикстуры пройден (иначе тест не был бы зелёным).

## Итог

`Passed: 3, Failed: 0, Skipped: 0, Total: 3`, `EXIT=0` на всех трёх гейтах
(сборка, E2ePrepare, тест). Файлы:
`docs/superpowers/2026-12-20-datacluster-s3worker/stage-2/task-6-log.md`,
`src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs`.
`arch/**` и файлы других задач не менялись; бюджет бутстрапа не менялся.

## Правка по ревью N1 (средняя важность)

В `AdminPanelWorkersEndpointTests.cs:134` `try` перенесён ПЕРЕД циклом записи 4
отметок `s3worker` (`finally` с удалением только своего GUID-префикса и
ассертом чистоты не менялся); assertions, таймауты и другие файлы не менялись.

Проверка после правки (все команды в фоне, полный лог в файл, отдельные
сборка и тест, env-префикс при команде, `/tmp`-обход как в Шаге 2):
- Release-сборка с локом `/tmp/stage2-build.lock` (захвачен/снят,
  `/tmp/stage2-t6-fix-build-wrapper.log`): `/tmp/stage2-t6-fix-build.log` —
  `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0`.
- Целевой интеграционный тест `--no-build`: `/tmp/stage2-t6-fix-test.log` —
  `Passed! - Failed: 0, Passed: 3, Skipped: 0, Total: 3, Duration: 1 s`,
  `EXIT=0`.
- Own-only зачистка по snapshot-методу: `/tmp/datacluster-stage2-cleanup-task6-fix.log` —
  удалён только тестовый `testcontainers-ryuk-*`, `DIFF_ids_EXIT=0`,
  `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0`; телеметрия до удаления —
  `/tmp/datacluster-stage2-{inspect,logs}-task6-fix-f6072317bedb.*` и
  `/tmp/datacluster-etcdn-it-717f32ad/{node1,node2,node3}.log`; чужие
  контейнеры/сети не тронуты.

## Не проверено

- `503` на отказе etcd в живом контуре не вызывался (покрыто юнитами Tasks 1 и 4
  по плану строка 399).
- `diff -u` по ID контейнеров не пустой из-за независимого пересоздания
  внешнего `adminpanel-8e52` после пересборки образа `E2ePrepare`; собственных
  объектов теста не осталось, `vols`/`nets` — пустой diff.
- Штатный прогон `DataCluster.E2ePrepare` без `/tmp`-обходов в этой песочнице
  не проходит из-за прав на `~/.nuget/packages` и `~/.docker/buildx/activity`;
  полный гейт этапа 2 (Task 7) и полная интеграционная серия (99 тестов) за
  пределами задачи 6.
