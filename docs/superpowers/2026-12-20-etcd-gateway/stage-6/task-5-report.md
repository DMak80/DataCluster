# Этап 6 — задача 5: отчёт исполнителя

Дата: 2026-12-24. Ветка: `feat-etcd-gateway`, worktree
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`.
Задание: только «Задача 5» из `stage-6/plan.md` (сквозные гейты §6: границы
диффа, канон/маршруты/обработчики, Release-сборка, юнит-серии,
`DataCluster.E2ePrepare`, полная интеграционная серия EtcdNode на свежем
Release, сверка счётчиков, зачистка, телеметрия). Код не меняется; коммит не
делается.

## Чек-лист

- [x] Каркас отчёта записан
- [x] Каталог артефактов `/tmp/datacluster-stage6-checks` и `docker-config/cli-plugins`
- [x] Сверка канон ↔ код чтением (шаг 1 задачи 5)
- [x] Гейт 1: границы диффа (`git diff --name-status b81e26c`)
- [x] Гейт 2: `grep`-проверки канона/маршрутов/обработчиков/тестов
- [x] Гейт 3: Release-сборка `dotnet build src/DataCluster.slnx -c Release` (0 ошибок / 0 предупреждений)
- [x] Гейт 4: юнит-серии `--no-build` (Shared.Etcd 126, EtcdNode 491, Shared.Core 70, Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110)
- [x] Гейт 5: `DataCluster.E2ePrepare` (три образа, `[PHASE]`, EXIT=0)
- [x] Гейт 6: полная интеграционная серия EtcdNode `--no-build` (92/0/0)
- [x] Сверка счётчиков: по одной строке `Passed!` на лог с ожидаемыми числами, `EXIT=0`
- [x] Зачистка: `docker ps -a`/network ls/volume ls без остатков прогона; телеметрия `/tmp/datacluster-etcd*` снята
- [x] Гейт 8–9: бюджеты (`Options.cs` не менялся), секреты (`ETCDNODE_ETCD_PASSWORD`), `TODO/FIXME`, `git diff --check`, `git status --short`
- [x] Итог и непроверенное

Примечание к зачистке: тесты сами не удалили 2 анонимных тома
`SharedContourIsolationTests` (см. §9, дефект существующего теста вне диффа
этапа 6); они удалены вручную как own-only страховочный гейт, после чего
состояние docker совпало с исходным. Код не менялся.

## Логи

Каталог артефактов: `/tmp/datacluster-stage6-checks/` (полные логи, `EXIT=` в
конце каждого). Env-префикс — литерально при каждой команде (не `export`).

## 1. Сверка канон ↔ код чтением

Прочитаны: `arch/etcdnode/07-api.md` (§1–§4), `arch/etcdnode/09-api-sections.md`
(§1–§7), `arch/etcdnode/08-operability.md` (§4, §5, §7), `arch/etcdnode/00-etcd-contract.md`
(§1, §2), `arch/etcdnode/10-etcd-auth.md` (§1–§4),
`arch/adminpanel/02-etcd-contract.md` (§1–§7); код: `ApiModule.cs`,
`EtcdApiMetrics.cs`, `AdminPanelKeyPolicy.cs`, `AdminPanelKeysHandler.cs`,
`AdminPanelClusterHandler.cs`, `Program.cs`, `EtcdNodeApiAuthMiddleware.cs`,
`EtcdDomainKeys.cs`, `Kv.cs`, `EtcdGateway.cs`; тесты: `AdminPanelKeysHandlerTests.cs`,
`AdminPanelKeysEndpointTests.cs` (выборочно по redaction/error).

Соответствия:

- `07-api.md` §2 (строки 47–52): 6 маршрутов `/api/admin-panel/*` с кодами
  200/400/409/503 (`GET config` — только 200); в `ApiModule.cs` — ровно 6
  `MapGet/MapPut/MapPost` (строки 84, 94, 120, 141, 156, 172), тела и коды
  совпадают: `GET config` → `EtcdNodeEffectiveConfig.From` (200),
  `PUT config` → `PutEtcdConfigHandler` (200/400/409/503), `keys` →
  `AdminPanelKeysHandler` (200/400/503), `cluster/*` → `AdminPanelClusterHandler`
  (200/503).
- `07-api.md` §2 «Тела операций» (строки 104–154) ↔ `AdminPanelKeysHandler.cs`:
  валидация `prefixes` (непустой массив строк с ведущим `/`, 400), фильтр
  `AdminPanelKeyPolicy.AllowAll` (`"/"` — все валидные префиксы), чтение
  `EtcdDomainKeys.LocalEndpoint` (`http://localhost:2379`) через gateway,
  дедупликация `SortedDictionary` с `StringComparer.Ordinal`, элемент
  `key/value_b64/mod_revision/version` или `key/error`; ошибка любого чтения —
  `Failed` → 503. `AdminPanelClusterHandler.cs`: members — `OrderBy(m => m.Id)`,
  hex `x` в нижнем регистре, `name ?? ""`; alarms — `OrderBy(MemberId)`,
  `ThenBy((int)Type)`, имя типа в верхнем регистре; maintenance — members по
  `id`, `endpoint = http://<name>:2379`, пустое имя → `endpoint=""`,
  `reachable=false`, `errors=["member name is empty"]`, статус через
  `gateway.StatusAsync(endpoint, ct)` (отказ — `reachable=false` в 200),
  `version/db_size/leader/raft_term` из `EtcdStatusPayload`.
- `09-api-sections.md` §5 (строки 73–99) ↔ `AdminPanelKeysHandler.TryRedact`:
  `/workers/api_tls/etcdnode` → удаляются `key_pem`, `client_ca_key_pem`;
  `/workers/api_tls/clients/adminpanel` → без redaction; любой другой ключ
  под `/workers/api_tls/clients/` → удаляется `key_pem`; не-JSON-объект
  редактируемого значения → `error = "value is not a JSON object; redaction
  required"` без значения и метаданных; несекретные ключи (в т.ч. битый JSON) —
  как есть. Покрыто `AdminPanelKeysHandlerTests` (redaction серверного/чужих/
  своего серта, не-JSON-объект, несекретный битый JSON) и
  `AdminPanelKeysEndpointTests` (живой etcd).
- `09-api-sections.md` §2, §6 ↔ middleware: `EtcdNodeApiAuthMiddleware.cs` не
  изменён (нет в диффе, `api/admin-panel` по строке не хардкодит: секция
  разбирается `SectionOf` по сегменту `admin-panel` → CN `adminpanel`,
  чужой CN — 403, без серта — 401, неизвестный раздел — 404). Живые CN-проверки —
  `ApiSectionsTests` (7 тестов, задача 4).
- `08-operability.md` §4 (строки 95–107) ↔ `EtcdApiMetrics.cs` и `ApiModule.cs`:
  `Track` инкрементирует `etcdnode_api_operations_total{operation,code}` в
  каждом из 6 маршрутов панели после формирования ответа с фактическим кодом;
  перечень операций в комментарии `EtcdApiMetrics.cs` содержит все 6 меток
  панели; `POST /api/etcd/stop` не учитывается.
- `00-etcd-contract.md` §1 ↔ `EtcdDomainKeys.cs`: `ConfigKey=/etcd/config`,
  `NodesPrefix=/etcd/nodes/`, `SnapshotsKey=/etcd/snapshots`,
  `CertKey=/workers/api_tls/etcdnode`, `ClientCertKey=/workers/api_tls/clients/etcdnode`,
  `LocalEndpoint=http://localhost:2379`; форматы ключей совпадают с
  `02-etcd-contract.md` §2.
- `10-etcd-auth.md` §2 ↔ `EtcdGateway.StatusAsync`: вызывает
  `SendAnonymousAsync<StatusResponse>(endpoint, "/v3/maintenance/status", ...)`
  — без токена и `Authorization`; `MemberListAsync`/`AlarmAsync`/`RangeAsync`
  идут через `PostAsync` с кредами gateway. `Kv.Version` (`ulong`) и
  `RangeKv`/`StatusResponse` с `JsonPropertyName("version")` — в диффе
  (4 совпадения по grep).
- `02-etcd-contract.md` §1–§3, §6–§7 ↔ серверная сторона: транспорт панели —
  только `/api/admin-panel/*`; `keys` отдаёт `value_b64` после redaction;
  `cluster/*` — метаданные etcd; мутации config — `PUT /api/admin-panel/config`;
  битый JSON — строка 111 согласована с `09` §5 и реализацией `TryRedact`.

Расхождений канон ↔ код чтением не выявлено.

## 2. Гейт 1 — границы диффа

Лог: `/tmp/datacluster-stage6-checks/gate-1-bounds.log`, `EXIT=0`.
HEAD при прогоне: `4aab367` (ветка `feat-etcd-gateway`).

- `git diff --name-status b81e26c -- arch/ src/ deploy/ docker/` — ровно 23 пути:
  4 `arch/` (`M` 02-etcd-contract, 07-api, 08-operability, 09-api-sections),
  8 продакшн `src/` (`M` ApiModule.cs, EtcdApiMetrics.cs, Program.cs,
  EtcdGateway.cs, Kv.cs; `A` AdminPanelClusterHandler.cs,
  AdminPanelKeyPolicy.cs, AdminPanelKeysHandler.cs) и 11 тестовых файлов
  (`A` AdminPanelClusterEndpointTests.cs, AdminPanelConfigEndpointTests.cs,
  AdminPanelKeysEndpointTests.cs, AdminPanelClusterHandlerTests.cs,
  AdminPanelKeysHandlerTests.cs, AdminPanelRouteTests.cs; `M` ApiSectionsTests.cs,
  DiscoveryRouteTests.cs, PasswordHandlerTests.cs, FakeEtcdGateway.cs,
  EtcdGatewayTests.cs) — совпадает с §6 п.1 плана.
- `git diff --name-status b81e26c -- docs/.../stage-6` — `A plan.md`,
  `A review.md` и уже закоммиченные в HEAD отчёты `A task-0..4-report.md`;
  в `git status --short` дополнительно только наш `?? .../task-5-report.md`
  и чужой untracked `?? src/.idea/` (не трогался).
- Неизменные области (`EtcdNode.Core`, `AdminPanel.*`, `StartupPanel.*`,
  `deploy`, `docker`, перечисленные `arch/*`) — пусто.
- Неизменные файлы (`EtcdNodeApiAuthMiddleware.cs`, `Options.cs`,
  `EtcdNodeApiFactory.cs`, `EtcdApiTests.cs`, `EtcdNodeEnvironment.cs`,
  `EtcdMembershipEnvironment.cs`, `ApiSectionsMiddlewareTests.cs`) — пусто.
- `git diff --check` — без замечаний (`EXIT_CHECK=0`).

## 3. Гейт 2 — `grep`-проверки канона, маршрутов, обработчиков, тестов

Лог: `/tmp/datacluster-stage6-checks/gate-2-canon-grep.log`, `EXIT=0`. Все
проверки §6 п.2 плана:

- `07-api.md`: `GET /api/admin-panel/config.*200, 503` — пусто (`rc=1`);
  `не является JSON-объектом|нестроковый элемент|member name is empty` —
  3 строки §2 (108, 122, 152);
- `09-api-sections.md`: `любой другой ключ под` (87) и `фиксированный` (95) —
  обе фразы;
- `08-operability.md`: `admin-cluster-members`, `admin-keys`,
  `admin-put-config` — все три в §4 (строки 103–104);
- `02-etcd-contract.md`: `секретного значения` и `raw base64` — обе строки 111 §7;
- `ApiModule.cs`: 6 маршрутов — по 1 совпадению каждого (84, 94, 120, 141, 156,
  172); `metrics.Track("admin-` — 6 совпадений (`admin-get-config`,
  `admin-put-config`, `admin-keys`, `admin-cluster-members`,
  `admin-cluster-alarms`, `admin-cluster-maintenance`, строки 87/112/135/150/165/181);
- `Program.cs`: `new AdminPanelKeysHandler|new AdminPanelClusterHandler|AdminPanelKeyPolicy.AllowAll`
  — 3 совпадения (211, 212, 214);
- регистрации в `PasswordHandlerTests.cs` (116–118) и `DiscoveryRouteTests.cs`
  (64–66) — по 3 строки в каждом;
- `AdminPanelKeysHandler.cs`: `LocalEndpoint`, `TryRedact`, `key_pem`,
  `client_ca_key_pem`, `clients/adminpanel`, `SortedDictionary`,
  `value is not a JSON object` — все элементы есть;
- `AdminPanelClusterHandler.cs`: `LocalEndpoint`, `http://`, `MemberListAsync`,
  `AlarmAsync`, `StatusAsync`, `member name is empty`, `OrderBy` — все есть;
- `Kv.cs`: `ulong Version` — 1 (строка 6); `EtcdGateway.cs`:
  `k.Version|JsonPropertyName("version")` — 4 (112, 123, 619, 671);
- `ApiSectionsTests.cs`: старое ожидание 404 — пусто (`rc=1`);
- `EtcdNodeApiAuthMiddleware.cs`: `api/admin-panel` — пусто (`rc=1`).

## 4. Гейт 3 — Release-сборка

Лог: `/tmp/datacluster-stage6-checks/gate-build-release.log`.

Команда §6 п.3 буквально:
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage6-checks/gate-build-release.log 2>&1; echo EXIT=$? >> ...`

Результат: «Сборка успешно завершена», `Предупреждений: 0`, `Ошибок: 0`,
время 00:00:04.28, `EXIT=0`. Обход не потребовался (restore локальный,
`api.nuget.org` не понадобился; `NUGET_PACKAGES` не переопределялся).

## 5. Гейт 4 — юнит-серии `--no-build`

После Release-сборки, отдельными командами с env-префиксом литерально и
`--no-build`, полные логи в `/tmp/datacluster-stage6-checks/gate-unit-*.log`
(сводка — `gate-unit-results.log`):

| Серия | Лог | Результат |
|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | `gate-unit-DataCluster.Shared.Etcd.UnitTests.log` | `Passed! - Failed: 0, Passed: 126, Skipped: 0, Total: 126` (964 ms), `EXIT=0` |
| `DataCluster.EtcdNode.UnitTests` | `gate-unit-DataCluster.EtcdNode.UnitTests.log` | `Passed! - Failed: 0, Passed: 491, Skipped: 0, Total: 491` (20 s), `EXIT=0` |
| `DataCluster.Shared.Core.UnitTests` | `gate-unit-DataCluster.Shared.Core.UnitTests.log` | `Passed! - Failed: 0, Passed: 70, Skipped: 0, Total: 70` (8 s), `EXIT=0` |
| `DataCluster.Shared.Docker.UnitTests` | `gate-unit-DataCluster.Shared.Docker.UnitTests.log` | `Passed! - Failed: 0, Passed: 82, Skipped: 0, Total: 82` (2 s), `EXIT=0` |
| `DataCluster.Shared.Metrics.UnitTests` | `gate-unit-DataCluster.Shared.Metrics.UnitTests.log` | `Passed! - Failed: 0, Passed: 28, Skipped: 0, Total: 28` (892 ms), `EXIT=0` |
| `DataCluster.AdminPanel.UnitTests` | `gate-unit-DataCluster.AdminPanel.UnitTests.log` | `Passed! - Failed: 0, Passed: 96, Skipped: 0, Total: 96` (4 s), `EXIT=0` |
| `DataCluster.StartupPanel.UnitTests` | `gate-unit-DataCluster.StartupPanel.UnitTests.log` | `Passed! - Failed: 0, Passed: 110, Skipped: 0, Total: 110` (13 s), `EXIT=0` |

`grep -nE '^(Passed|Failed)!' gate-unit-*.log` — ровно по одной строке
`Passed!` на каждый из 7 логов, числа совпадают с ожидаемыми (126/491/70/82/28/96/110),
`Failed: 0`, `Skipped: 0`, `Passed = Total`; строк `Failed!` нет. Юнит-серии
запускались параллельно (лёгкие прогоны); тяжёлые — по очереди ниже.

## 6. Гейт 5 — `DataCluster.E2ePrepare`

Лог: `/tmp/datacluster-stage6-checks/gate-e2eprepare.log`, `EXIT=0`.

Инфраструктурный обход по AGENTS.md (как в задаче 4): штатный
`dotnet publish` падает на записи runtime-пака
`microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` в `~/.nuget/packages`
(права/отсутствие пака; лог попытки задачи 4 —
`gate-e2eprepare-attempt1.log`). К команде §6 п.5 добавлен
`NUGET_PACKAGES=/tmp/datacluster-stage6-checks/nuget-packages` (кэш 334 МБ в
`/tmp`, версии пакетов и файлы репозитория не менялись); остальные
env-переменные — литерально при команде:
`NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... NUGET_PACKAGES=... DOCKER_CONFIG=... DOCKER_HOST=... dotnet run --project src/tests/DataCluster.E2ePrepare -c Release`.

Результат: три образа собраны на хосте из свежих publish-артефактов с
`[PHASE]`-таймингом: `datacluster/etcdnode:dev` (publish 7 с + docker 5 с),
`datacluster/startup-panel:dev` (publish 4 с + docker 5 с),
`datacluster/adminpanel:dev` (npm ci 2 с, SPA build 1 с, publish 6 с,
docker 20 с); service probe image уже присутствовал; `[PHASE] e2e-prepare:
done in 50 s — tests can be run`; `EXIT=0`.

## 7. Гейт 6 — полная интеграционная серия EtcdNode

Лог: `/tmp/datacluster-stage6-checks/gate-integration-etcdnode.log`.

Команда §6 п.6 буквально (env-префикс при команде, `--no-build`):
`... DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> ...`

Результат (строка 4 лога): `Passed!  - Failed:     0, Passed:    92, Skipped:     0, Total:    92, Duration: 4 m 26 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0` (строка 5). Строк `Failed!` нет. Длительность 4 м 26 с — в пределах 5 мин (база 4 м 42 с / 77 тестов; +15 тестов этапа 6).

Ход прогона: старт подтверждён по логу в течение ~15 с; во время прогона наблюдались контейнеры `etcd-node-1`/`etcd-node-2`/`etcd-node-3` (`datacluster/etcdnode:dev`), сервисные `etcdn-svc-4dbdade6-*` и etcd-узлы — тесты шли, зависания не было; финальная строка получена, зачистка проверена в §9. Перезапусков не было.

Телеметрия: новые каталоги этой серии (сравнение списка до/после —
`gate-docker-after-integration.log`, `telemetry-new.txt`):
`/tmp/datacluster-etcdl-it-e0b5584c` (логи node1–node3),
`/tmp/datacluster-etcdn-it-438f4fcd` (логи node1–node3),
`/tmp/datacluster-etcdn-services-4dbdade6` (логи + inspect.json контейнеров сервисов),
`/tmp/datacluster-etcds-it-05d01ace` (лог node-a-3).
Каталогов `/tmp/datacluster-etcdm-it-*` в этом прогоне не создано (до и после
списка — нет; префикс есть в `EtcdMembershipEnvironment.cs:128`, но серия его
не создала). Строк `[PHASE]` в новых каталогах нет (содержимое — docker-логи
и inspect); общая длительность серии 4 м 26 с < 5 мин.

## 8. Сверка счётчиков

Логи сверки: `/tmp/datacluster-stage6-checks/gate-9-skip-secrets.log` и
`unit-summary.log`. Команда `grep -nE '^(Passed|Failed)!' gate-unit-*.log gate-integration-etcdnode.log`
дала ровно по одной строке `Passed!` на каждый из 8 логов:

| Серия | Ожидалось | Фактически (`Failed/Passed/Skipped/Total`) | `EXIT` |
|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | 126 | `0 / 126 / 0 / 126` | 0 |
| `DataCluster.EtcdNode.UnitTests` | 491 | `0 / 491 / 0 / 491` | 0 |
| `DataCluster.Shared.Core.UnitTests` | 70 | `0 / 70 / 0 / 70` | 0 |
| `DataCluster.Shared.Docker.UnitTests` | 82 | `0 / 82 / 0 / 82` | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | 28 | `0 / 28 / 0 / 28` | 0 |
| `DataCluster.AdminPanel.UnitTests` | 96 | `0 / 96 / 0 / 96` | 0 |
| `DataCluster.StartupPanel.UnitTests` | 110 | `0 / 110 / 0 / 110` | 0 |
| `DataCluster.EtcdNode.IntegrationTests` | 92 | `0 / 92 / 0 / 92` | 0 |

Строк `Failed!` нет (`grep` вернул `rc=1` — пусто), строк `Passed!` с иными
числами нет, все `EXIT=0`. Счётчики совпали с §3.6/§6 пп.4,6,9 плана.

## 9. Зачистка и телеметрия

Логи: `gate-docker-before-integration.log`, `gate-docker-after-integration.log`,
`gate-volumes-new-inspect.log`, `gate-volumes-origin.log`,
`gate-telemetry-inspect.log`, `gate-telemetry-prefixes.log`,
`gate-cleanup-anon-volumes.log`; снимки `volumes-before.txt`,
`volumes-after.txt`, `volumes-after-safety.txt`, `telemetry-before.txt`,
`telemetry-after.txt`, `telemetry-new.txt`.

До серии (baseline): контейнеры — только чужие `some-postgres`, `some-redis`;
сети — `bridge`, `host`, `none`; томов 238 (анонимные + `pgw-panel-secrets`);
телеметрия — 332 каталога `/tmp/datacluster-etcd*`.

После серии (`gate-docker-after-integration.log`): контейнеров прогона нет
(`docker ps -a` — только чужие `some-postgres`, `some-redis`), сетей прогона
нет (`bridge`, `host`, `none`), сервисный `testcontainers-ryuk-*` удалён.
Телеметрия серии снята: 4 новых уникальных каталога (см. §7), содержимое —
логи и inspect.json контейнеров.

**Обнаруженный дефект зачистки (вне диффа этапа 6):** после серии появились
2 новых анонимных тома:
`2d59f518e1f492a16557bb0de68d02e776e4e0a83e2501c1b4cccb0d4fdd97af` и
`646bd0f65669063b306e923acf5f8415b460df66714f62cd1b1713b39e3e1833`
(`CreatedAt 2026-12-24T11:23:10Z`, labels `com.docker.volume.anonymous: ""`,
контейнеров, ссылающихся на них, нет). Причина: существующий тест
`SharedContourIsolationTests.ForeignContourObjects_InOtherNetwork_AreNotRemovedBySharedContour`
(`src/tests/DataCluster.EtcdNode.IntegrationTests/SharedContourIsolationTests.cs:37`)
создаёт sentinel-контейнер `docker create ... --volume {sentinelVolume}:/data datacluster/etcdnode:dev`;
образ `datacluster/etcdnode:dev` объявляет `VOLUME /etcd-data` и `/snapshots`
(`docker image inspect ... --format '{{json .Config.Volumes}}'` →
`{"/etcd-data":{},"/snapshots":{}}`), поэтому Docker создаёт для них 2
анонимных тома; в `finally` (строка 56) выполняется `docker rm -f {sentinelName}`
без `-v`, а анонимные тома не удаляются. Файл не входит в дифф этапа 6
(отсутствует в списке 23 путей гейта 1), тест существовал до этапа 6; это не
падение теста и не регрессия задачи 5. Код не менялся.

Как страховочный own-only гейт эти 2 анонимных тома удалены вручную
(`docker volume rm ...`, лог `gate-cleanup-anon-volumes.log`, `rm_exit=0`);
после этого `docker volume ls` — 238 томов, `comm` с baseline пуст в обе
стороны; контейнеры/сети — как в baseline. Дефект зафиксирован для решения
лида (отдельная задача/правка вне задачи 5).

Повторных запусков упавших тестов не было (падений нет); бюджеты не менялись.

## 10. Бюджеты, секреты, TODO, гигиена диффа

Лог: `/tmp/datacluster-stage6-checks/gate-9-skip-secrets.log` (`EXIT=0`),
`gate-2-canon-grep.log`.

- Скипы: во всех 8 логах прогонов `Skipped: 0`, `Failed: 0`, по одной строке
  `Passed!` с ожидаемыми числами, `EXIT=0`; строк `Failed!` нет.
- Секреты: `grep -rn 'ETCDNODE_ETCD_PASSWORD' src/` — пусто (`rc=1`);
  redaction `keys` проверена юнитами/WAF (см. §1), в `error` значения нет
  (фиксированный текст `value is not a JSON object; redaction required`).
- `TODO/FIXME` в диффе `src`: `git diff b81e26c -- src | grep -E '^\+.*(TODO|FIXME)'`
  — пусто (`rc=1`).
- P/Invoke в новом коде: `git diff b81e26c -- src | grep -E '^\+.*(DllImport|LibraryImport)'`
  — пусто (`rc=1`).
- `git diff --check` — `EXIT_CHECK=0`.
- Бюджеты: `git diff b81e26c -- src/DataCluster.EtcdNode.App/Options.cs` —
  пусто (`rc=0`); новых таймеров/циклов/`sleep` в диффе нет (новые
  обработчики используют существующий HttpClient; тесты — без sleep, кроме
  существующего `SharedContourIsolationTests.cs:40` вне диффа).
- Комментарии в новых файлах — по-русски (кириллица: `AdminPanelKeysHandler.cs`
  15 строк, `AdminPanelClusterHandler.cs` 8, `AdminPanelKeyPolicy.cs` 5).
- `git status --short` — только наш untracked
  `?? docs/superpowers/2026-12-20-etcd-gateway/stage-6/task-5-report.md` и
  чужой untracked `?? src/.idea/` (не трогался).
- Инфраструктурный обход: только `NUGET_PACKAGES=/tmp/datacluster-stage6-checks/nuget-packages`
  для `DataCluster.E2ePrepare` (причина — права/отсутствие runtime-пака
  .NET 11 в `~/.nuget/packages`, см. §6); build/юниты/интеграция выполнены
  литеральными командами §6 без обхода. Файлы репозитория при обходе не
  менялись, версии пакетов не менялись, результат гейта фактический.

## 11. Итог и непроверенное

**Итог:** задача 5 выполнена по гейтам §6 на свежем Release; код и тесты не
менялись, коммит не делался.

- Гейт 1 (границы): 23 пути (`4 arch + 8 prod src + 11 tests`) — совпадает с
  §6 п.1; чужие/неизменные области пусты; `git diff --check` — 0.
- Гейт 2 (`grep`): все проверки §6 п.2 прошли (канон, 6 маршрутов, 6 метрик,
  DI в 3 местах, обработчики, `Kv.Version`/`EtcdGateway`, отсутствие старых
  404 и хардкода middleware).
- Гейт 3 (Release-сборка): 0 ошибок, 0 предупреждений, `EXIT=0`.
- Гейт 4 (юнит-серии `--no-build`): 126 / 491 / 70 / 82 / 28 / 96 / 110
  passed, 0 failed, 0 skipped, `EXIT=0` в каждой.
- Гейт 5 (`DataCluster.E2ePrepare`): 3 образа (`etcdnode`, `startup-panel`,
  `adminpanel`), `[PHASE]`-тайминги, 50 с, `EXIT=0`; обход `NUGET_PACKAGES`
  в `/tmp` зафиксирован.
- Гейт 6 (интеграция EtcdNode `--no-build`): 92 passed / 0 failed / 0 skipped,
  4 м 26 с, `EXIT=0`.
- Счётчики: совпали с §3.6/§6; по одной строке `Passed!` на лог, `Failed!`
  нет.
- Зачистка: контейнеры/сети прогона удалены, телеметрия снята; выявлен и
  зафиксирован дефект существующего `SharedContourIsolationTests` (2
  анонимных тома от sentinel-контейнера), они удалены own-only вручную как
  страховочный гейт; после этого docker-состояние = baseline (238 томов,
  только чужие контейнеры/сети).
- Бюджеты/секреты/TODO/P/Invoke/комментарии — чисто.

**Изменённые файлы:** только
`docs/superpowers/2026-12-20-etcd-gateway/stage-6/task-5-report.md` (новый,
untracked; закоммитит лид). Чужой `src/.idea/` не трогался.

**Открытый вопрос лиду (дефект вне диффа этапа 6):** тест
`SharedContourIsolationTests.cs` (`ForeignContourObjects_InOtherNetwork_AreNotRemovedBySharedContour`,
строки 37 и 56) оставляет 2 анонимных тома на каждый полный прогон
(`docker create ... datacluster/etcdnode:dev` при `VOLUME /etcd-data` и
`/snapshots` в образе + `docker rm -f` без `-v`). Задача 5 код не правит;
нужно решение лида — отдельная задача/правка теста (например, `--rm`/`-v`
или явные `--volume` для этих путей/удаление анонимных томов sentinel в
`finally`). В рамках задачи 5 следы удалены вручную own-only.

**Непроверенное:** в рамках задачи 5 не осталось невыполненных гейтов §6;
приёмочный прогон стартовой панели и потребители этапов 7–13 вне задачи 5
(и вне её плана).
