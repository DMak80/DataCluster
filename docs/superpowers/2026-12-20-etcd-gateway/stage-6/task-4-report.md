# Этап 6 — задача 4: отчёт исполнителя

Дата: 2026-12-24. Ветка: `feat-etcd-gateway`, worktree
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`.
Задание: только «Задача 4» из `stage-6/plan.md` (маршруты
`/api/admin-panel/*`, DI, метрики, юнит-маршруты, WAF, живой CN,
пересборка `DataCluster.E2ePrepare` перед `ApiSectionsTests`). Коммит не
делается.

## Чек-лист

- [x] Прочитать план (задача 4), канон и текущее состояние кода/тестов
- [x] Красная фаза: тесты (юнит-маршруты, WAF config/keys/cluster, `ApiSectionsTests`)
- [x] Красная фаза: сборка + прогоны с `--no-build` (ожидаемо 404/провал теста 2)
- [x] Реализация: `ApiModule.cs` (6 маршрутов), `EtcdApiMetrics.cs`, `Program.cs`, тест-хосты
- [x] Зелёная фаза: Release-сборка 0/0
- [x] Зелёная фаза: юнит-фильтры и полный EtcdNode unit (491)
- [x] Зелёная фаза: WAF-фильтры 5/6/4
- [x] Зелёная фаза: `DataCluster.E2ePrepare` (3 образа)
- [x] Зелёная фаза: `ApiSectionsTests` 7 passed
- [x] Проверки `grep`/`git diff --check`/границы файлов
- [x] Зачистка/телеметрия, итог и непроверенное

## Логи

Каталог логов: `/tmp/datacluster-stage6-checks/` (полные логи, `EXIT=` в
конце каждого). Создан для этой задачи; при необходимости общие гейты
задачи 5 используют тот же каталог.

## 1. Исходное состояние

- HEAD: `4319ca7` («Этап 6, задача 3: код-ревью — принимается, замечаний нет»),
  ветка `feat-etcd-gateway`; `git status --short`: только untracked
  `src/.idea/` (чужой, не трогается) и этот отчёт.
- Задачи 1–3 в коде: `Kv.Version`/маппинг `version` в `EtcdGateway`
  (`f7de943`), `AdminPanelKeyPolicy`/`AdminPanelKeysHandler` (`728237d`),
  `AdminPanelClusterHandler` (`6524a6b`). `FakeEtcdGateway` уже расширен
  `Revision`/`Version`/`RangeRequests`/`MemberListError`/`AlarmError`/
  `Alarms`/`MemberListEndpoints`/`AlarmEndpoints`/`StatusEndpoints`/
  `StatusHandler`/`StatusPayload`.
- На HEAD маршрутов `/api/admin-panel/*` нет: `ApiModule.cs` 124 строки,
  `EtcdApiMetrics.cs` комментарий операций без меток панели, `Program.cs`
  регистрирует `DiscoveryHandler` на строках 209–210 без новых зависимостей;
  `PasswordHandlerTests.StartHost` и `DiscoveryRouteTests.StartHostAsync`
  новых зависимостей не регистрируют; `ApiSectionsTests` тест 2 ожидает 404
  (`stage 4 has no admin-panel operations yet`).
- Канон задачи 0 в HEAD: `07-api.md` §2 (`GET /api/admin-panel/config` — 200;
  тела `keys`/`cluster/*`), `08-operability.md` §4 (10 меток `operation`),
  `09-api-sections.md` §5 (redaction), `arch/adminpanel/02-etcd-contract.md`
  §7 (битый JSON) — прочитан, соответствует тестам задачи 4.
- Каталог логов `/tmp/datacluster-stage6-checks/` создан, symlink
  `docker-config/cli-plugins` настроен.

## 2. Красная фаза

Тесты внесены до изменений `ApiModule`/`Program`/тест-хостов:

- создан `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelRouteTests.cs`
  (7 фактов: config GET/PUT 200, 400/409, 503; keys 200/400, 503; cluster
  200 и 503 с метриками);
- созданы WAF-файлы `AdminPanelConfigEndpointTests.cs` (5 фактов),
  `AdminPanelKeysEndpointTests.cs` (6 фактов, невалидные тела — один факт с
  циклом), `AdminPanelClusterEndpointTests.cs` (4 факта);
- обновлён `ApiSectionsTests.cs`: тест 1 — CN `etcdnode` 403 на всех
  операциях панели; тест 2 переименован в
  `AdminPanelCert_AdminPanelSection_Available_EtcdSection_403` (GET config
  200 с `source`; PUT nodes=8 → 400; keys пустой prefixes → 400; cluster/* →
  200; `/api/etcd/*` → 403); тест 3 — без серта 401 на всех операциях панели.

### Красная сборка

- Первая попытка: `dotnet build src/DataCluster.slnx -c Release` →
  `EXIT=1`, 2 ошибки компиляции теста `AdminPanelKeysEndpointTests`:
  `CS9105` (статический helper `DeleteExactAsync` обращался к параметру
  основного конструктора `fx`). Исправлено: helper стал экземплярным
  методом; также `.EnumerateArray().ToArray().Should().BeEmpty()` в трёх
  местах для однозначности FluentAssertions.
- Повторная красная сборка (лог
  `/tmp/datacluster-stage6-checks/red-task4-build.log`): 0 ошибок,
  0 предупреждений, `EXIT=0` — тесты компилируются с существующими типами
  задач 1–3, маршрутов панели ещё нет.

### Красные прогоны

Все команды — `dotnet test ... -c Release --no-build --filter ...`,
env-префикс литерально при команде, полные логи в
`/tmp/datacluster-stage6-checks/red-task4-*.log`:

| Прогон | Лог | Результат |
|---|---|---|
| `AdminPanelRouteTests` (unit) | `red-task4-unit-route.log` | `Failed: 7, Passed: 0, Skipped: 0, Total: 7`, `EXIT=1`; все — `404 NotFound` вместо 200/400/409/503 |
| `AdminPanelConfigEndpointTests` (WAF) | `red-task4-integration-config.log` | `Failed: 5, Passed: 0, Skipped: 0, Total: 5`, `EXIT=1`; все — `404` |
| `AdminPanelKeysEndpointTests` (WAF) | `red-task4-integration-keys.log` | `Failed: 6, Passed: 0, Skipped: 0, Total: 6`, `EXIT=1`; все — `404` |
| `AdminPanelClusterEndpointTests` (WAF) | `red-task4-integration-cluster.log` | `Failed: 4, Passed: 0, Skipped: 0, Total: 4`, `EXIT=1`; все — `404` |
| `ApiSectionsTests` (живой контур) | `red-task4-integration-apisections.log` | `Failed: 1, Passed: 6, Skipped: 0, Total: 7`, `EXIT=1`; упал только тест 2 (`AdminPanelCert_AdminPanelSection_Available_EtcdSection_403`): `GET /api/admin-panel/config` → `404` вместо `200` (образ `datacluster/etcdnode:dev` ещё без маршрутов панели); тесты 1 и 3 (403/401 от middleware) и 4–7 зелёные |

Зачистка после WAF-прогонов (docker ps/network ls в
`cleanup-after-red-*-ps.log`/`cleanup-after-red-*-net.log`): контейнеров и
сетей контура `etcdm-*` не осталось; видны только чужие `some-postgres`/
`some-redis` и служебные `testcontainers-ryuk-*` (не контур прогона, не
трогались).

## 3. Реализация

- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`: обновлён комментарий класса
  (6 маршрутов панели и 6 новых меток); после `GET /api/discovery/nodes`
  добавлены 6 маршрутов `/api/admin-panel/*` по §3.1 плана:
  - `GET /api/admin-panel/config` → `EtcdNodeEffectiveConfig.From(provider.Current)`,
    метрика `admin-get-config`;
  - `PUT /api/admin-panel/config` → общий `PutEtcdConfigHandler`, коды
    200/400/409/503, метрика `admin-put-config`;
  - `POST /api/admin-panel/keys` → `AdminPanelKeysHandler`, коды 200/400/503,
    метрика `admin-keys`;
  - `GET /api/admin-panel/cluster/members|alarms|maintenance` →
    `AdminPanelClusterHandler`, коды 200/503, метрики
    `admin-cluster-members|alarms|maintenance`.
  `metrics.Track` — один раз в каждом маршруте после формирования ответа.
- `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`: только комментарий
  перечня `operation` (добавлены 6 меток панели); сигнатура/поведение `Track`
  не менялись.
- `src/DataCluster.EtcdNode.App/Program.cs`: после `DiscoveryHandler`
  зарегистрированы `AdminPanelKeyPolicy.AllowAll`, singleton-фабрики
  `AdminPanelKeysHandler` и `AdminPanelClusterHandler` через
  `sp.GetRequiredService<IEtcdGateway>()` (WAF-декоратор gateway сохраняется).
- `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs`:
  в `StartHost` после `DiscoveryHandler` зарегистрированы
  `AdminPanelKeyPolicy.AllowAll`, `AdminPanelKeysHandler` и
  `AdminPanelClusterHandler` на `FakeEtcdGateway`; сценарии 12 тестов не
  менялись.
- `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs`:
  в `StartHostAsync` зарегистрированы те же три зависимости на переданном
  `gateway`; сценарии 2 тестов не менялись.
- Middleware, `PutEtcdConfigHandler`, `EffectiveConfig`, `DiscoveryHandler`,
  `AdminPanel*Handler`/`AdminPanelKeyPolicy`, `Shared.*`, `EtcdNode.Core/**`,
  фикстуры и бюджеты не менялись.

## 4. Зелёная фаза

### Release-сборка

`dotnet build src/DataCluster.slnx -c Release` (лог
`/tmp/datacluster-stage6-checks/green-task4-build.log`): 0 ошибок,
0 предупреждений, `EXIT=0`.

### Юнит-фильтры и полный EtcdNode unit (`--no-build`)

| Прогон | Лог | Результат |
|---|---|---|
| `AdminPanelRouteTests` | `green-task4-unit-route.log` | `Passed: 7, Failed: 0, Skipped: 0, Total: 7`, `EXIT=0` |
| `PasswordHandlerTests` | `green-task4-unit-password.log` | `Passed: 12, Failed: 0, Skipped: 0, Total: 12`, `EXIT=0` |
| `DiscoveryRouteTests` | `green-task4-unit-discovery.log` | `Passed: 2, Failed: 0, Skipped: 0, Total: 2`, `EXIT=0` |
| полный `DataCluster.EtcdNode.UnitTests` | `green-task4-unit-full.log` | `Passed: 491, Failed: 0, Skipped: 0, Total: 491`, `EXIT=0` |

### WAF-фильтры (`--no-build`)

| Прогон | Лог | Результат |
|---|---|---|
| `AdminPanelConfigEndpointTests` | `green-task4-integration-config.log` | `Passed: 5, Failed: 0, Skipped: 0, Total: 5`, `EXIT=0` |
| `AdminPanelKeysEndpointTests` | `green-task4-integration-keys.log` | `Passed: 6, Failed: 0, Skipped: 0, Total: 6`, `EXIT=0` |
| `AdminPanelClusterEndpointTests` | `green-task4-integration-cluster.log` | `Passed: 4, Failed: 0, Skipped: 0, Total: 4`, `EXIT=0` |

Зачистка после зелёных WAF-прогонов (docker ps/network ls в
`cleanup-after-green-*-ps.log`/`-net.log`): контейнеров/сетей контура
`etcdm-*` не осталось; только чужие `some-postgres`/`some-redis` и
служебный `testcontainers-ryuk-*`.

### Пересборка образов `DataCluster.E2ePrepare`

- Первая попытка (`gate-e2eprepare-attempt1.log`): `EXIT=134`, publish
  `DataCluster.EtcdNode.App` упал на restore runtime-пака
  `microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0`:
  `Access to the path '/Users/demakaev/.nuget/packages/.../11.0.0' is denied.
  Operation not permitted` (в `~/.nuget/packages` есть только 10.x, запись в
  домашний кэш вне разрешённой области; лог publish —
  `gate-e2eprepare-attempt1-publish.log`).
- Инфраструктурный обход по AGENTS.md (права/сеть — только `/tmp`, файлы
  репозитория не меняются): добавлен `NUGET_PACKAGES=/tmp/datacluster-stage6-checks/nuget-packages`
  к команде `dotnet run --project src/tests/DataCluster.E2ePrepare -c Release`
  (пакеты .NET 11 восстановлены в `/tmp`, ~300+ МБ; версии в
  `Directory.Packages.props` не менялись). Полный лог — `gate-e2eprepare.log`.

`EXIT=0`, `[PHASE] e2e-prepare: done in 79 s — tests
can be run`; три образа собраны на хосте из свежих publish-артефактов:
`datacluster/etcdnode:dev` (publish 36 с + docker 5 с),
`datacluster/startup-panel:dev` (publish 4 с + docker 5 с),
`datacluster/adminpanel:dev` (npm ci 2 с, SPA build 2 с, publish 6 с,
docker 20 с); service probe image уже присутствовал. Обход `NUGET_PACKAGES`
в `/tmp` — единственное отклонение от литеральной команды §6 п.5, результат
гейта фактический (`EXIT=0`, три образа).

### Живой `ApiSectionsTests`

`dotnet test ...DataCluster.EtcdNode.IntegrationTests.csproj -c Release
--no-build --filter "FullyQualifiedName~ApiSectionsTests"` после пересборки
образа (лог `green-task4-integration-apisections.log`): `Passed: 7, Failed: 0,
Skipped: 0, Total: 7`, `EXIT=0` (тест 2
`AdminPanelCert_AdminPanelSection_Available_EtcdSection_403` зелёный на новом
образе `datacluster/etcdnode:dev`).

Зачистка после живого прогона (`cleanup-after-green-apisections-ps.log`,
`-net.log`, `-vol.log`): контейнеров прогона нет (только чужие
`some-postgres`/`some-redis`), сетей `etcdm-*`/`etcdnode-*` нет (только
`bridge`/`host`/`none`), именованных томов прогона нет (в списке только
давние анонимные тома и чужой `pgw-panel-secrets`, не трогались).

## 5. Проверки и границы

Лог `green-task4-checks.log`:

- маршруты `ApiModule.cs` — по 1 совпадению каждого из 6 (`MapGet/MapPut`
  `config`, `MapPost keys`, `MapGet cluster/members|alarms|maintenance`);
- `metrics.Track("admin-` — 6 совпадений (`admin-get-config`,
  `admin-put-config`, `admin-keys`, `admin-cluster-members`,
  `admin-cluster-alarms`, `admin-cluster-maintenance`);
- DI в `Program.cs` — 3 совпадения (`AdminPanelKeyPolicy.AllowAll`,
  `new AdminPanelKeysHandler`, `new AdminPanelClusterHandler`);
- регистрации в `PasswordHandlerTests.cs` и `DiscoveryRouteTests.cs` — по 3
  строки в каждом;
- `grep -n '404NoOps\|stage 4 has no admin-panel operations\|admin-panel.*NotFound'`
  в `ApiSectionsTests.cs` — пусто (exit 1);
- `grep -n 'api/admin-panel'` в `EtcdNodeApiAuthMiddleware.cs` — пусто
  (middleware не менялся, в дифф не входит);
- `git diff --check` — exit 0;
- `git status --short`: изменены только
  `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`,
  `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`,
  `src/DataCluster.EtcdNode.App/Program.cs`,
  `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`,
  `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs`,
  `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs`;
  новые untracked (наши): `AdminPanelRouteTests.cs`,
  `AdminPanelConfigEndpointTests.cs`, `AdminPanelKeysEndpointTests.cs`,
  `AdminPanelClusterEndpointTests.cs`, `stage-6/task-4-report.md`; чужой
  `src/.idea/` не трогался;
- `git diff --stat HEAD`: 6 файлов, 185 insertions(+), 17 deletions(-);
- в диффе задачи 4 нет изменений `AdminPanel*Handler`/`AdminPanelKeyPolicy`
  (они уже закоммичены задачами 2–3), `Shared.*`, `EtcdNode.Core/**`,
  фикстур, `Options.cs`, `deploy/**`, `docker/**`, middleware; коммит не
  делался.

## 6. Итог и непроверенное

**Итог:** задача 4 выполнена: 6 маршрутов `/api/admin-panel/*` с кодами,
телами и метками §3.1/§3.4 плана; DI в `Program.cs` и обоих тест-хостах;
7 юнит-фактов маршрутов/метрик, 15 WAF-фактов (5 config + 6 keys + 4
cluster), обновлены тесты 1–3 `ApiSectionsTests` (счётчик 7 сохранён).

**Счётчики зелёных прогонов:**

- `AdminPanelRouteTests` — 7 passed / 0 failed / 0 skipped;
- `PasswordHandlerTests` — 12 passed / 0 failed / 0 skipped;
- `DiscoveryRouteTests` — 2 passed / 0 failed / 0 skipped;
- полный `DataCluster.EtcdNode.UnitTests` — 491 passed / 0 failed /
  0 skipped (`EXIT=0`);
- `AdminPanelConfigEndpointTests` — 5 passed / 0 failed / 0 skipped;
- `AdminPanelKeysEndpointTests` — 6 passed / 0 failed / 0 skipped;
- `AdminPanelClusterEndpointTests` — 4 passed / 0 failed / 0 skipped;
- `ApiSectionsTests` — 7 passed / 0 failed / 0 skipped;
- `DataCluster.E2ePrepare` — 3 образа, `[PHASE]`, `EXIT=0` (79 с, с
  NuGet-кэшем в `/tmp`).

**Непроверенное / вне задачи 4:**

- полная интеграционная серия `DataCluster.EtcdNode.IntegrationTests`
  (ожидается 92/0/0) — задача 5; в задаче 4 прогонялись только фильтры
  `AdminPanelConfigEndpointTests`, `AdminPanelKeysEndpointTests`,
  `AdminPanelClusterEndpointTests`, `ApiSectionsTests`;
- остальные юнит-серии (Shared.Etcd 126, Shared.Core 70, Shared.Docker 82,
  Shared.Metrics 28, AdminPanel 96, StartupPanel 110) в задаче 4 не
  перезапускались — их проверка в задаче 5; код этих серий задачей 4 не
  менялся;
- повторный/полный прогон сквозных гейтов §6 плана — задача 5;
- обход `NUGET_PACKAGES=/tmp/datacluster-stage6-checks/nuget-packages` для
  `DataCluster.E2ePrepare` вызван недоступностью записи в `~/.nuget/packages`
  (там нет runtime-паков .NET 11); файлы репозитория не менялись, образы
  пересобраны реально (`EXIT=0`).
