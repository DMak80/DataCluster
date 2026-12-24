# Этап 5 — Discovery: план

Ветка задачи: `feat-etcd-gateway`.
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
План этапа 4 (образец формата и глубины): [`../stage-4/plan.md`](../stage-4/plan.md).
Этап: 5 — «Discovery» (код агента EtcdNode).
Зависимость: этап 4 [→ 4] — принят (пост-ревью коммит `f9c6f59`, HEAD ветки
на начало этапа 5).
Статус: план на ревью.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Исходное состояние и расхождения](#2-исходное-состояние-и-расхождения)
3. [Контрактные решения плана](#3-контрактные-решения-плана)
4. [Карта «спека → задачи»](#4-карта-спека--задачи)
5. [Задачи](#5-задачи)
6. [Проверки (гейты)](#6-проверки-гейты)
7. [Риски и непроверенное](#7-риски-и-непроверенное)
8. [Открытые вопросы](#8-открытые-вопросы)
9. [Передача этапам 6–13](#9-передача-этапам-613)

## 1. Цель и границы этапа

### 1.1. Цель

Кодовый этап ядрового трека: реализовать открытый эндпоинт
`GET /api/discovery/nodes` — агрегацию живых EtcdNode. Состав — ровно
формулировка спеки §7 «Этап 5»: «**Discovery.** `GET /api/discovery/nodes` —
агрегация живых EtcdNode. [→ 4]», раскрытая в спеке §4.4 и каноне
[`arch/etcdnode/07-api.md`](../../../../arch/etcdnode/07-api.md) §1–§3,
[`arch/etcdnode/09-api-sections.md`](../../../../arch/etcdnode/09-api-sections.md)
§1, §6–§7, [`arch/etcdnode/00-etcd-contract.md`](../../../../arch/etcdnode/00-etcd-contract.md)
§1, [`arch/etcdnode/01-agent.md`](../../../../arch/etcdnode/01-agent.md) §2, §4,
[`arch/etcdnode/08-operability.md`](../../../../arch/etcdnode/08-operability.md)
§1, §4, [`arch/etcdnode/10-etcd-auth.md`](../../../../arch/etcdnode/10-etcd-auth.md)
§2.

Что именно входит в этап 5:

1. **HTTP-маршрут** `GET /api/discovery/nodes` в `ApiModule.MapWorkerApi`:
   открытая зона (без клиентского сертификата, middleware этапа 4 уже
   пропускает точно `GET /api/discovery/nodes` и завершающий `/`); ответ
   `200` — JSON-массив всех живых EtcdNode; при недоступности etcd или
   неаутентифицированном агенте — `503` ProblemDetails (канон `07` §2–§3,
   `09` §6).
2. **Агрегация** — обработчик `DiscoveryHandler` читает префикс
   `/etcd/api/` локального etcd агента (`http://localhost:2379`) через
   `IEtcdGateway.RangeAsync` с кредами агента (`10` §2; тот же
   зарегистрированный gateway с общим `EtcdCredentialStore`, что и у
   остальных вызовов etcd). Никаких новых ключей etcd, lease или записей
   из discovery нет: ключи `/etcd/api/<id>` по-прежнему пишет `ClaimStore`
   каждого агента (lease TTL 15 с, `00` §1, `01` §4).
3. **Формат ответа** — массив элементов в текущем формате значения ключа
   `/etcd/api/<id>`: `{"url","instance","since_unix","cert_thumbprint"?}`;
   значения возвращаются как есть (необязательное поле `cert_thumbprint`
   отсутствует, если отсутствовало в ключе); порядок — по ключу
   `/etcd/api/<id>` по возрастанию; пустой набор живых ключей — `200` и
   `[]`; битые/невалидные значения ключей пропускаются и ответ не роняют
   (уточнения контракта — задача 0).
4. **Живость** — только по наличию lease-ключа `/etcd/api/<id>` в etcd:
   мёртвые агенты выпадают с истечением lease (TTL 15 с); discovery не
   опрашивает `/healthz` других узлов, не фильтрует их по статусу и не
   кэширует список — чтение выполняется на каждый HTTP-запрос.
5. **Наблюдаемость** — операция учитывается существующим счётчиком
   `etcdnode_api_operations_total{operation="discovery-nodes",code}` (`08`
   §4; фактический код `200` или `503`); новых серий метрик нет.
6. **Тесты** — юнит-тесты обработчика, юнит-тесты маршрута/метрики на
   Kestrel-хосте; интеграционные WAF-тесты формата/пустого ответа/
   фильтрации/истечения lease/503 и живой тест контура; обновление
   ожидания этапа 4 в `ApiSectionsTests` (`GET /api/discovery/nodes`: было
   `404` до появления маршрута — стало `200`).
7. **Канон до кода** — задача 0 уточняет в `07-api.md` §3 пустой ответ,
   порядок, пропуск невалидных значений, чтение на каждый запрос и метку
   счётчика. Остальной канон этапа 5 уже соответствует цели и не меняется.

### 1.2. Что НЕ делается (вне этапа 5)

- **Этап 6** — операции панели `/api/admin-panel/config` (GET/PUT),
  `/api/admin-panel/keys`, `/api/admin-panel/cluster/*` — не входят;
  `DiscoveryHandler` не трогает секцию панели.
- **Этап 7** — отсутствие docker-политики перезапуска у контейнеров
  EtcdNode, передача клиентского серта панели через env (e-services) — не
  входят.
- **Этапы 8–9** — StartupPanel (пароль оператора, временный CA, публикация
  API seed на host loopback) — не входят.
- **Этапы 10–11** — AdminPanel: входные точки API из декларации, опрос
  discovery раз в 5 с и хранение последнего полученного списка при сбое,
  серт из env, чтение ключей и кластерных метаданных через API, удаление
  etcd-клиента панели — не входят. В этапе 5 меняется только серверный
  ответ discovery; контракт потребителя (`arch/adminpanel/**`,
  `WorkerEndpointsParser`, `WorkerEndpoint`) только читается для сверки
  формата, код AdminPanel не меняется.
- **Этап 12** — харнесс в роли seed целиком; **этап 13** — интеграционная
  приёмка по всем покрытиям §6.2 и приёмочный прогон стартовой панели — не
  входят. В этапе 5 харнесс/фикстуры этапов 3–4 переиспользуются как есть.
- Не меняются: `EtcdNodeApiAuthMiddleware` и `ApiTrustSlot` (открытая зона
  `GET /api/discovery/nodes` уже реализована этапом 4), `ClaimStore`
  (`Shared.Etcd`), `EtcdDomainKeys`, `IEtcdGateway`/`EtcdGateway`,
  `Shared.*`, `AdminPanel.*`, `StartupPanel.*`, `EtcdNode.Core/**`,
  `deploy/**`, `docker/**`, `Options.cs` (новых таймеров/бюджетов нет).
- Не вводятся: новые ключи etcd, новые доменные метрики, новые численные
  бюджеты/таймауты, новые фоновые циклы, health-пробы узлов из discovery,
  кэш списка на агенте, изменение TTL 15 с или периода keepalive 5 с,
  P/Invoke, redaction новых полей (в `/etcd/api/<id>` секретов нет).
- Секции `/api/s3worker/*` (задел `feat-s3worker`) и roadmap `t04`–`t06` —
  вне этапа 5.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Все задачи §5 выполнены в порядке графа (задача 0 → задача 1 →
   задача 2 → задача 3).
2. Канон обновлён ДО кода (задача 0): `arch/etcdnode/07-api.md` §3
   дополнен точными правилами ответа discovery (см. задачу 0); остальные
   документы `arch/**` уже соответствуют этапу 5 и не меняются.
3. В коде: `DiscoveryHandler.HandleAsync` читает `/etcd/api/` через
   `IEtcdGateway.RangeAsync` у `http://localhost:2379`, возвращает массив
   валидных JSON-объектов в порядке ключей; `ApiModule` маппит
   `GET /api/discovery/nodes` (200/503, метка `discovery-nodes`);
   `Program.cs` регистрирует `DiscoveryHandler` singleton; middleware не
   изменён; `EtcdNodeApiFactory`, `EtcdApiTests`, `ApiSectionsMiddlewareTests`
   не изменены.
4. Тесты: `DataCluster.EtcdNode.UnitTests` — 469 passed / 0 failed / 0
   skipped (база 462: +5 `DiscoveryHandlerTests`, +2 `DiscoveryRouteTests`);
   `DataCluster.EtcdNode.IntegrationTests` — 77 passed / 0 failed / 0 skipped
   (база 71: +1 живой тест в `ApiSectionsTests`, +5
   `DiscoveryEndpointTests`; существующий тест `ApiSectionsTests` №3
   обновлён 404 → 200 без изменения счётчика); остальные юнит-серии без
   изменений счётчиков (Shared.Etcd 126, Shared.Core 70, Shared.Docker 82,
   Shared.Metrics 28, AdminPanel 96, StartupPanel 110).
5. Гейт EtcdNode-кода (AGENTS.md) пройден на свежем Release: Release-сборка
   (`dotnet build src/DataCluster.slnx -c Release`) — 0 ошибок / 0
   предупреждений (`TreatWarningsAsErrors`) → юнит-серии `--no-build` →
   `DataCluster.E2ePrepare` (три образа) → интеграционная серия EtcdNode
   `--no-build` — отдельными командами, env-префикс при команде, полные
   логи в файлы, зачистка и телеметрия по AGENTS.md/TESTS.md, скипов нет.
6. Границы диффа: только `arch/etcdnode/07-api.md`,
   `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`,
   `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`,
   `src/DataCluster.EtcdNode.App/Api/Operations/DiscoveryHandler.cs` (новый),
   `src/DataCluster.EtcdNode.App/Program.cs`,
   `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryHandlerTests.cs`
   (новый),
   `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs`
   (новый),
   `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs`,
   `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`,
   `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs`
   (новый), `docs/superpowers/2026-12-20-etcd-gateway/stage-5/{plan.md,review.md}`.
   `src/DataCluster.EtcdNode.Core/**`, `src/DataCluster.Shared.*/**`,
   `src/DataCluster.AdminPanel.*/**`, `src/DataCluster.StartupPanel.*/**`,
   `deploy/**`, `docker/**` не меняются.
7. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Исходное состояние и расхождения

### 2.1. Что уже есть в коде (вход этапа 5, HEAD `f9c6f59`)

- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (106 строк):
  - `MapPut("/api/etcd/config", ...)` — строки 24–44, метрика
    `put-etcd-config` (строка 42);
  - `MapGet("/api/etcd/config", ...)` — строки 49–54, метрика `get-config`
    (строка 52);
  - `MapPost("/api/etcd/stop", ...)` — строки 59–63, метрика не
    инкрементируется;
  - `MapPost("/api/etcd/password", ...)` — строки 69–95, метрика
    `password` (строка 93);
  - `MapGet("/api/discovery/nodes")` отсутствует; комментарий класса
    (строки 10–15) перечисляет 4 маршрута и 3 метки.
- `src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs` (190
  строка): шаг 3 `InvokeAsync` (строки 65–72) пропускает без серта
  `HttpMethods.IsGet(...) && IsDiscoveryNodes(path)`, где
  `IsDiscoveryNodes` (строки 142–144) — точный путь `/api/discovery/nodes`
  или `/api/discovery/nodes/` (`OrdinalIgnoreCase`); не-GET discovery идёт
  на шаг «нет `ClientCertificate`» → `401` (строки 74–80); при валидном
  серте не-GET discovery попадает в неизвестный раздел → `404` (строки
  110–115). **Этап 5 middleware не меняет.**
- `src/DataCluster.EtcdNode.App/Program.cs`: регистрация `IEtcdGateway` с
  `EtcdCredentialStore` и HttpClient etcd с таймаутом 7.5 с — строки
  102–108; `EtcdApiMetrics` — строка 206; `PutEtcdConfigHandler` — строки
  207–208; `DiscoveryHandler` не зарегистрирован; `MapWorkerApi()` —
  строка 368; `EtcdNodeApiAuthMiddleware` — строка 365.
- `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`: счётчик
  `etcdnode_api_operations_total{operation,code}` (строки 8–14); комментарий
  перечня операций (строка 12) — `put-etcd-config | get-config | password`.
- `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs`: `ApiPrefix =
  "/etcd/api/"` (строка 12), `LocalEndpoint = "http://localhost:2379"`
  (строка 19); `InstancesPrefix` (строка 11) — ключи `/etcd/instances/<id>`
  discovery **не** читает.
- `src/DataCluster.Shared.Etcd/Client/IEtcdGateway.cs`: `RangeAsync(string
  endpoint, string prefix, CancellationToken ct)` — строка 11 (возвращает
  `Result<IReadOnlyList<Kv>>`); `EtcdGateway` (реализация) ходит с токеном
  из `EtcdCredentialStore`, если креды установлены (`10` §2); таймаут —
  настроенный HttpClient 7.5 с.
- `src/DataCluster.Shared.Etcd/Coordination/ClaimStore.cs`: каждый агент
  держит instance lease TTL 15 с (`ClaimTtlSec`, строка 16; keepalive 5 с,
  строка 17) и ставит на нём `/etcd/instances/<id>` (строка 407) и
  `/etcd/api/<id>` (строки 417–422) со значением `ApiDiscoveryPayload`
  (строки 518–522): `url`, `instance`, `since_unix`, `cert_thumbprint?`
  (`null` не пишется — `PayloadJson` с `WhenWritingNull`). `<id>` —
  `InstanceId` = имя узла (`options.NodeName` передаётся из `Program.cs`
  строкой 184–187). Этап 5 запись ключей не меняет.
- Потребители (только чтение для сверки контракта, не меняются):
  `arch/adminpanel/02-etcd-contract.md` §4–§5, `01-architecture.md` §6;
  текущий `WorkerEndpointsParser` (`src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs`
  строки 19–71) разбирает значение `/etcd/api/<id>`: `url` (абсолютный
  `https` с хостом), `since_unix` (необязателен → 0), `cert_thumbprint`
  (необязателен → `null`), битый JSON/без `url` — ошибка парсера;
  `WorkerEndpoint` (`src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs:7`)
  хранит `InstanceId`, `Url`, `SinceUnix`, `CertThumbprint?`. Реальный
  переход панели на discovery — этапы 10–11, проверка связки — этап 13.
  `arch/startup-panel/**` discovery не потребляет.
- Тесты на базе `f9c6f59`:
  - `UnitTests/App/ApiSectionsMiddlewareTests.cs`: заглушка
    `app.MapGet("/api/discovery/nodes", () => Results.Ok())` (строка 59);
    `OpenZone_NoCert_Allowed` (строки 142–156) ожидает `200` без серта на
    `/api/discovery/nodes` и `/api/discovery/nodes/`; `NoClientCert_ClosedApi_401`
    (строки 101–116) содержит `POST /api/discovery/nodes` → `401`. Тесты
    этапа 4 соответствуют этапу 5 и **не меняются**.
  - `UnitTests/App/PasswordHandlerTests.cs`: `StartHost` вызывает
    `app.MapWorkerApi()` (строка 131) и регистрирует все зависимости
    маршрутов (строки 104–115); после появления маршрута discovery без
    регистрации `DiscoveryHandler` вывод параметров эндпоинтов (`DfaMatcher`)
    упадёт → 500 на **все** запросы password. Файл правится точечно
    (регистрация `DiscoveryHandler` с `FakeEtcdGateway`), сценарии 12 тестов
    не меняются.
  - `IntegrationTests/Api/EtcdNodeApiFactory.cs`: WAF-хост EtcdNode
    (`AllowInsecureHttp`, без TLS/middleware-авторизации), фоновые циклы
    сняты (`RemoveAll<IHostedService>`), `IEtcdGateway` заменён на
    `LocalhostRewritingGateway` (строки 32–37, 50–116), который рерайтят
    `http://localhost:2379` на `EtcdEndpoint` фикстуры. `EtcdApiFixture`
    (строки 118–138) — голый etcd (`enableAuth: false`, `EtcdMembershipEnvironment`),
    коллекция `EtcdApiCollection` (строки 141–144).
  - `IntegrationTests/Api/EtcdApiTests.cs`: 11 тестов WAF; образец 503 на
    мёртвом etcd — `PutConfig_EtcdDown_503` (строки 86–96), образец
    декоратора — `RacingGetGateway` (строки 165+). Не меняется.
  - `IntegrationTests/Api/ApiSectionsTests.cs`: 6 тестов на живом контуре
    `EtcdNodeCollection`/`EtcdNodeEnvironment` (3 узла с живыми агентами,
    auth включён, пароль роздан); тест 3
    `NoClientCert_ClosedApi_401_OpenZone_Not401_403` (строки 68–84)
    ожидает `discovery.StatusCode == NotFound` с комментарием «no route
    until stage 5» — **обновляется** на `200`; добавляется 1 живой тест
    discovery (+1 к счётчику).
  - `IntegrationTests/EtcdNodeEnvironment.cs`: узел `node1/2/3` с
    `ETCDNODE_API_ADVERTISE_URL=https://{name}:8080` (строка 114),
    mTLS-клиенты `CreateApiClient` (строка 161), `CreateEtcdNodeApiClient`
    (строка 187), `CreateApiClientWithCert` (строка 192), тестовый
    `Gateway` с паролем (`TestPassword`), `PutAsync/GetAsync` (строки
    677–682), `KillNodeAsync`/`StartNodeAsync` (строки 506–531). Не
    меняется.
  - `IntegrationTests/Docker/EtcdMembershipEnvironment.cs` (WAF-фикстура
    `EtcdApiFixture`): bare etcd с динамическим портом, `Gateway` с
    тестовыми кредами работает при выключенном auth; teardown удаляет свои
    ключи/контейнер/сеть и пишет телеметрию `/tmp/datacluster-etcdm-it-*`.
    Не меняется.
- База гейтов после этапа 4 (`f9c6f59`, журнал
  `/tmp/datacluster-stage4-impl-5.log`): Release-сборка 0 ошибок / 0
  предупреждений; юнит-серии Shared.Etcd 126, EtcdNode 462, Shared.Core 70,
  Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110;
  `DataCluster.E2ePrepare` — три образа (~39 с); интеграция EtcdNode
  71 passed / 0 failed / 0 skipped (~4 м 40 с).

### 2.2. Что переделывается, переносится, добавляется

| Объект на базе `f9c6f59` | Действие этапа 5 | Задача |
|---|---|---|
| `arch/etcdnode/07-api.md` §3 (строки 147–160) | дописываются правила ответа discovery: чтение на каждый запрос без кэша, порядок по ключу, пустой `[]`, пропуск невалидных значений, метка счётчика `discovery-nodes` | 0 |
| `src/DataCluster.EtcdNode.App/Api/Operations/DiscoveryHandler.cs` | создаётся: чтение `/etcd/api/` локального etcd, фильтрация/сортировка, `Result<IReadOnlyList<JsonElement>>` | 1 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryHandlerTests.cs` | создаётся: 5 юнит-фактов обработчика | 1 |
| `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | добавляется `MapGet("/api/discovery/nodes", ...)` (200/503, `metrics.Track("discovery-nodes", code)`); обновляется комментарий класса (строки 10–15) | 2 |
| `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` | только комментарий строки 12: перечень операций += `discovery-nodes` | 2 |
| `src/DataCluster.EtcdNode.App/Program.cs` | после `PutEtcdConfigHandler` (строки 207–208) регистрируется `DiscoveryHandler` factory через `IEtcdGateway` | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs` | в `StartHost` (после строки 112) регистрируется `DiscoveryHandler` с `FakeEtcdGateway`; сценарии 12 тестов без изменений | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs` | создаётся: 2 юнит-теста маршрута `MapWorkerApi` на Kestrel-хосте (200/503 и метрика) | 2 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs` | тест 3: discovery `404` → `200`; новый живой тест `Discovery_OpenWithoutCert_ReturnsAllLiveNodes` (+1 тест) | 2 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs` | создаётся: 5 WAF-интеграционных тестов (формат/порядок, пустой `[]`, пропуск битых, истечение lease/без кэша, 503) | 2 |
| `UnitTests/App/ApiSectionsMiddlewareTests.cs`, `IntegrationTests/Api/EtcdNodeApiFactory.cs`, `IntegrationTests/Api/EtcdApiTests.cs`, `IntegrationTests/EtcdNodeEnvironment.cs` | не меняются | — |

### 2.3. Расхождения канона, закрываемые задачей 0

Канон этапа 5 в основном уже приведён к итоговому состоянию этапом 1
(discovery без аутентификации, агрегация `/etcd/api/<id>`, формат массива,
TTL 15 с, 503, клиенты раз в 5 с, единая правда — `07` §2–§3, `09` §1,
§6–§7, `00` §1, `01` §2/§4, `08` §1/§4). При сверке на HEAD `f9c6f59`
выявлены недомолвки, которые задача 0 фиксирует в `07-api.md` §3 **до
кода** (spec-first; правило «мало описано в каноне — правь канон»):

1. не сказано, читается ли список на каждый запрос или кэшируется, и из
   какого etcd/какими кредами (следствие канона `01` §2/`10` §2 — свой
   локальный `http://localhost:2379`, аутентифицированный gateway; кэша
   нет);
2. не зафиксированы порядок массива (по ключу `/etcd/api/<id>` по
   возрастанию) и ответ при пустом наборе ключей (`200` и `[]`, не `503` и
   не `404`);
3. не описано поведение при битом/невалидном значении ключа `/etcd/api/*`
   (ключ с пустым `<id>` или значение не JSON-объект с непустым `url` —
   пропускается, здоровые элементы отдаются, ответ не роняется; отказ
   самого чтения etcd — `503`);
4. не названа операция счётчика `etcdnode_api_operations_total` для
   discovery (`discovery-nodes`; общее правило счётчика — `08` §4).

Остальной канон этапа 5 (`07` §1–§2, §4; `09` §1, §6–§7; `00` §1;
`01` §2, §4; `08` §1, §4; `10` §2; `arch/adminpanel/**`;
`arch/startup-panel/**`) уже соответствует цели и в этапе 5 НЕ меняется. В
`docs/**` этап 5 меняет только этот план (`stage-5/plan.md`; отчёт ревью
`stage-5/review.md` пишет ревьюер); спека, черновик и планы этапов 1–4 не
правятся.

### 2.4. Расхождения вне этапа 5 (не дефекты этапа 5)

- Операции `/api/admin-panel/*` — этап 6: секция уже разрешена middleware
  этапа 4 (CN `adminpanel` получает 404 до появления маршрутов); этап 5
  их не добавляет.
- AdminPanel на базе `f9c6f59` всё ещё читает etcd напрямую (включая
  `/etcd/api/*` через `SnapshotRefresher`/`WorkerEndpointsParser`) и не
  опрашивает discovery: по спеке §4.4/§7 переход панели на входные точки
  API, опрос discovery раз в 5 с и хранение последнего списка — этапы
  10–11. Тесты AdminPanel не затронуты (96 без изменений); связка панель ↔
  discovery проверяется на этапе 13.
- `GET /api/discovery/nodes` без серта на этапе 4 отдавал 404 (маршрута не
  было, middleware уже пропускал); на этапе 5 маршрут добавляется, тест
  `ApiSectionsTests` №3 обновляется.
- Остальные consumer-ожидания discovery (обновление списка раз в 5 с,
  хранение последнего списка при сбое опроса, failover по входным точкам)
  к коду агента этапа 5 не относятся — это клиентские этапы 10–11/13.

## 3. Контрактные решения плана

### 3.1. Матрица поведения `GET /api/discovery/nodes`

Канон — `07-api.md` §1–§3, `09-api-sections.md` §1, §6–§7,
`10-etcd-auth.md` §2; `EtcdNodeApiAuthMiddleware` этапа 4 не меняется.

| Условие | Ответ |
|---|---|
| `GET /api/discovery/nodes` (и завершающий `/`, если сматчилась маршрутизация) без клиентского серта или с любым сертом | middleware пропускает (открытая зона, шаг 3); обработчик читает etcd → `200` JSON-массив или `503` ProblemDetails |
| `GET /api/discovery/nodes` с невалидным/просроченным сертом | middleware не проверяет серт в открытой зоне (шаг 3 раньше шагов 4–8); ответ тот же `200`/`503` |
| иной метод (`POST`/`PUT`/`DELETE` …) без серта | middleware → `401` (канон `09` §1, §6; уже покрыто `ApiSectionsMiddlewareTests`) |
| иной метод с валидным сертом любого CN | middleware: первый сегмент после `/api/` — `discovery` (неизвестный раздел) → `404` (канон `09` §2; маршрута нет) |
| etcd локального агента недоступен, таймаут 7.5 с HttpClient etcd, отказ auth/токена (`10` §2), learner до promote, ошибка `RangeAsync` | `503` ProblemDetails (`title: "Etcd unavailable"`, `detail: <Message>`), метрика `code=503` |
| etcd доступен, ключей `/etcd/api/` нет | `200`, JSON `[]`, метрика `code=200` |
| etcd доступен, есть валидные и невалидные записи | `200`, JSON-массив только валидных записей в порядке ключей, метрика `code=200` |
| запрос отменён клиентом (`ct`) | `ct` передаётся в `RangeAsync`/`HttpClient`; отдельного кода контракта нет, ошибка чтения не превращается в `500` (ветка `_` в `ApiModule` — `503`) |

Детали:

- Маршрут `MapGet("/api/discovery/nodes", ...)` в `ApiModule` (секция не
  `/api/etcd/*`; middleware пропускает его до проверки серта/CN). Метод
  строго `GET` (Minimal API `MapGet`; не-GET обрабатывается middleware до
  маршрутизации: без серта `401`, с сертом `404`).
- Обработчик читает **ровно** `EtcdDomainKeys.ApiPrefix` (`"/etcd/api/"`)
  у `EtcdDomainKeys.LocalEndpoint` (`"http://localhost:2379"`) через
  внедрённый `IEtcdGateway` — тот же singleton с `EtcdCredentialStore`,
  что у `PutEtcdConfigHandler` и процессов (`Program.cs:102–108`); никаких
  других endpoints/ключей (`/etcd/instances/<id>`, `/etcd/nodes/*`,
  `/etcd/leader`, `/workers/api_tls/**`) discovery не читает. Один
  `RangeAsync` на запрос — одна атомарная операция чтения etcd;
  частичных подсчётов по узлам/health-проб нет.
- При ошибке `RangeAsync` (`IsSuccess == false`, включая `EtcdHttpException`
  auth/learner и `EtcdUnreachableException`/таймаут) обработчик возвращает
  `Result.Failed` с тем же `Error`; `ApiModule` отдаёт `503` с тем же
  `detail` (`error.Message`), что и `PUT /api/etcd/config` в ветке 503
  (`Results.Problem(statusCode: 503, title: "Etcd unavailable", detail:
  result.Error!.Message)`). Секретов в тексте ошибки нет (пароль не входит
  в URL/заголовки; `EtcdGateway` его не логирует).

### 3.2. Формат ответа и фильтрация значений

- Ответ `200` — JSON-массив объектов; элемент — исходное значение ключа
  `/etcd/api/<id>` как JSON-объект (`JsonElement.Clone()` из
  `JsonDocument.Parse`): поля `url`, `instance`, `since_unix`, при наличии
  `cert_thumbprint`; имена/порядок/необязательность полей не
  переименовываются и не дополняются — «в текущем формате ключа» (`00` §1,
  `07` §3). Поле `cert_thumbprint` при отсутствии в значении остаётся
  отсутствующим (не `null`).
- Порядок элементов — по ключу `/etcd/api/<id>` по возрастанию
  (`StringComparer.Ordinal`); обработчик сортирует явно (не полагается на
  порядок RangeAsync).
- Валидной записью считается: ключ строго длиннее префикса `/etcd/api/`
  (непустой `<id>`), значение парсится как JSON-объект, в нём есть
  строковое поле `url`, являющееся абсолютным `https`-URL с непустым
  хостом (`Uri.TryCreate(..., UriKind.Absolute)` + `Scheme == "https"` +
  непустой `Host`). Такая проверка совпадает с критерием допуска URL у
  потребителя `WorkerEndpointsParser` (`AdminPanel.Etcd`).
- Невалидные записи (битый JSON, не объект, нет/нестрока/пустой `url`,
  относительный/не-https URL, ключ `/etcd/api/` с пустым `<id>`)
  пропускаются; здоровые записи того же ответа отдаются; `200` не
  заменяется на `500`/`503` из-за одной битой записи. Ошибка самого чтения
  etcd — всегда `503` (см. §3.1).
- Liveness не проверяется отдельно: наличие ключа под lease — единственный
  критерий живости (`07` §3, `00` §1); TTL 15 с и keepalive 5 с не
  меняются; ключи с истёкшим lease отсутствуют в ответе etcd.
- Кэша на агенте нет: каждый `GET` выполняет новый `RangeAsync`; это же
  обеспечивает появление/исчезновение узлов сразу после изменения
  lease-ключей.

### 3.3. Метрика `discovery-nodes`

- В `ApiModule` для маршрута discovery — один вызов
  `metrics.Track("discovery-nodes", GetStatusCode(response))`: учитываются
  `200` и `503` с фактическим кодом (по аналогии с `get-config`/
  `put-etcd-config`). `POST /api/etcd/stop` по-прежнему не учитывается.
- Отдельной метрики/серии не вводится: используется существующий
  `etcdnode_api_operations_total{operation,code}` (`08` §4; `EtcdApiMetrics`
  не меняет сигнатуры, правится только комментарий перечня операций).
- Имя операции `discovery-nodes` — решение плана в рамках открытого набора
  значений `operation` (канон перечисляет счётчик, но не его метки);
  фиксируется в `07` §3 (задача 0) и тестах `DiscoveryRouteTests`.

### 3.4. Влияние на существующие тесты и фикстуры

| Файл тестов | Изменение | Счётчик |
|---|---|---|
| `UnitTests/App/DiscoveryHandlerTests.cs` (новый) | 5 фактов: формат/порядок/префикс/игнор чужих ключей; пустой список; пропуск невалидных; ошибка gateway; отсутствие кэша (2 чтения) | +5 |
| `UnitTests/App/DiscoveryRouteTests.cs` (новый) | 2 факта: `GET /api/discovery/nodes` на хосте `MapWorkerApi` без TLS → 200 JSON + метрика `discovery-nodes/200`; отказ gateway → 503 + метрика `discovery-nodes/503` | +2 |
| `UnitTests/App/PasswordHandlerTests.cs` | только регистрация `DiscoveryHandler` в `StartHost` (DI для вывода параметров `MapWorkerApi`); 12 сценариев без изменений ожиданий | 0 |
| `UnitTests/App/ApiSectionsMiddlewareTests.cs` | не меняется: заглушка маршрута `GET /api/discovery/nodes` → 200 (строка 59); открытая зона/`POST` → 401 уже покрыты | 0 |
| `IntegrationTests/Api/DiscoveryEndpointTests.cs` (новый, WAF `EtcdApiFixture`) | 5 фактов: формат/порядок/необязательный thumbprint; пустой `[]`; пропуск битых; lease TTL 3 с истёк → узел исчез (без кэша); мёртвый etcd → 503 | +5 |
| `IntegrationTests/Api/ApiSectionsTests.cs` | тест 3: discovery `404` → `200`; +1 живой тест `Discovery_OpenWithoutCert_ReturnsAllLiveNodes` (все 3 узла, формат, `POST` без серта → 401) | +1 |
| `IntegrationTests/Api/EtcdApiTests.cs` | не меняется (11 тестов WAF; discovery не проверяет) | 0 |
| `IntegrationTests/Api/EtcdNodeApiFactory.cs`, `EtcdNodeEnvironment.cs` | не меняются | 0 |
| `IntegrationTests/Api/PasswordEndpointTests.cs` | не меняется (6; живой password-контур — регрессия) | 0 |
| Остальные интеграционные тесты (`ApiMtlsEveryNodeTests`, `SettingsFromEtcdTests`, `SingleLeaderTests`, `Services/*`, `Membership/*`, `Snapshot*`, `KeyUnificationTests`, `SharedContourIsolationTests`, `MemberApiBehaviorTests`) | не меняются | 0 |

Панели (`AdminPanel.*`, `StartupPanel.*`) и `Shared.*` юнит-серии не
меняются. Регистрация `DiscoveryHandler` в `Program.cs` не влияет на
`PasswordEndpointTests` и живые узлы, кроме появления нового открытого
маршрута.

### 3.5. Счётчики тестов по шагам

| Точка | EtcdNode.UnitTests | EtcdNode.IntegrationTests | Прочие юнит-серии |
|---|---|---|---|
| База `f9c6f59` | 462 | 71 | 126 / 70 / 82 / 28 / 96 / 110 |
| После задачи 0 | 462 | 71 | без изменений |
| После задачи 1 | 467 (462 + 5 handler) | 71 | без изменений |
| После задачи 2 (итог) | 469 (467 + 2 route) | 77 (71 + 5 WAF + 1 live) | без изменений |
| После задачи 3 | 469 | 77 | без изменений |

Арифметика: `462 + 5 + 2 = 469`; `71 + 1 (ApiSectionsTests live) + 5
(DiscoveryEndpointTests) = 77`; `ApiSectionsTests`: было 6, стало 7; тест 3
изменён без изменения счётчика; `PasswordHandlerTests` 12 без изменений;
`ApiSectionsMiddlewareTests` 30 без изменений; `EtcdApiTests` 11 без
изменений.

## 4. Карта «спека → задачи»

| Пункт спеки / канона | Требование | Задачи этапа 5 | Вне этапа 5 |
|---|---|---|---|
| §2.8 (решение 8) | Discovery без аутентификации; клиенты опрашивают раз в 5 с и хранят последний список | 1, 2 (серверный эндпоинт и тесты открытой зоны) | этапы 10–11 (клиент AdminPanel: опрос 5 с, хранение последнего списка), этап 13 (приёмка) |
| §4.1 | Открыто без аутентификации `/api/discovery/nodes`, `/healthz`, `/metrics`; остальные `/api/*` закрыты | 2 (маршрут и тесты открытой зоны/401; middleware этапа 4 не меняется) | этап 6 (`/api/admin-panel/*`), `feat-s3worker` |
| §4.2 | Запрос в закрытый `/api/*` без серта — 401; discovery — открытая зона | 2 (регрессия `ApiSectionsMiddlewareTests`/`ApiSectionsTests`; `POST /api/discovery/nodes` без серта 401) | этапы 6–7, 10–11 |
| §4.3 | `GET /api/discovery/nodes` — все живые EtcdNode | 0 (канон), 1 (обработчик), 2 (маршрут, тесты) | этап 6 (остальные операции `/api/admin-panel/*`) |
| §4.4 | Discovery без аутентификации; агрегация lease-ключей `/etcd/api/<id>` (TTL 15 с); формат массива `url/instance/since_unix/cert_thumbprint`; мёртвые выпадают с lease | 0 (уточнения §3), 1 (чтение/фильтрация/порядок), 2 (маршрут 200/503, юнит/WAF/живые тесты, lease TTL 3 с в тесте) | этапы 10–11/13 (клиентская часть: входные точки из env, опрос раз в 5 с, хранение последнего списка, failover) |
| §4.4 / `07-api.md` §2–§3 | 200 / 503; etcd недоступен или агент не аутентифицирован — 503 | 1 (проброс ошибки gateway), 2 (503 ProblemDetails + тесты dead etcd/метрика) | — |
| §4.4 / `00-etcd-contract.md` §1 | `/etcd/api/<id>` — lease TTL 15 с, JSON-формат; URL из `AdvertiseUrl`; `/etcd/instances/<id>` discovery не читает | 1 (читается только `/etcd/api/`, payload как есть), 2 (тесты игнорируют `/etcd/instances/*` и возвращают формат) | запись ключей `ClaimStore` уже на `f9c6f59` (этап 3), не меняется |
| §4.4 / `01-agent.md` §2, §4; `08` §1 | Ключи ставит/продлевает каждый агент (keepalive 5 с); discovery только агрегирует | 1, 2 (тест lease expiry и отсутствия кэша) | — |
| §4.4 / `08-operability.md` §4 | Единая правда для клиентов — `GET /api/discovery/nodes`; счётчик операций API | 2 (метрика `discovery-nodes`, 200/503) | этапы 10–11 (клиент), этап 13 |
| §4.4 / `10-etcd-auth.md` §2 | Вызовы etcd агента с кредами `root`; отказ auth → 503 | 1 (gateway с кредами, ошибка → Failed), 2 (503) | — |
| §6.2 «Discovery» | Формат ответа; обновление списка; хранение последнего списка при сбое опроса | 1, 2 (формат, lease expiry, отсутствие кэша — сервер) | этапы 10–11 (обновление списка клиентом, хранение последнего списка), этап 13 (приёмка) |
| §6.2 «Секции и авторизация» | `/api/discovery/nodes`, `/healthz`, `/metrics` открыты; без серта закрытые — 401 | 2 (живой тест discovery без серта; `POST` без серта 401; существующие тесты middleware/секций — регрессия) | этап 6/13 (остальные операции/приёмка) |
| §6.3 | Юнит-серии EtcdNode/панелей; `E2ePrepare` три образа → интеграция на свежем Release | 3 (гейты этапа 5: Release 0/0, юниты 126/469/70/82/28/96/110, E2ePrepare, интеграция 77/0/0, зачистка) | этап 13 (приёмочный прогон стартовой панели) |
| §7 «Этап 5» | `GET /api/discovery/nodes` — агрегация живых EtcdNode `[→ 4]` | 0, 1, 2, 3 (весь объём) | — |
| §7 «Этапы 6–13» | операции панели, политика контейнеров/серт, StartupPanel, AdminPanel, харнесс, приёмка | — | этапы 6–13 |
| §1.3 «Вне объёма» | s3worker/pg, `/settings/**` из UI, утилизация, сужение префиксов, восстановление из бэкапа | — | roadmap `t04`–`t06`, `feat-s3worker`, будущие задачи |
| `arch/adminpanel/02-etcd-contract.md` §4–§5; `01-architecture.md` §6 | Потребитель: `WorkerEndpoint` (url, instance, sinceUnix, certThumbprint), опрос discovery раз в 5 с, хранение последнего | — (только сверка формата ответа; код/канон AdminPanel не меняются) | этапы 10–11, 13 |

## 5. Задачи

Порядок и параллельность:

- **Задача 0** — первой, последовательно (канон до кода, spec-first).
- **Задача 1** — после задачи 0: новый обработчик `DiscoveryHandler` и его
  юнит-тесты.
- **Задача 2** — после задачи 1: маршрут `ApiModule`, DI в `Program.cs`,
  регистрация в тест-хосте `PasswordHandlerTests`, юнит-тесты маршрута,
  интеграционные тесты и обновление `ApiSectionsTests`.
- **Задача 3** — после задачи 2: сквозная сверка, гейты §6, зачистка.

Параллельных задач нет: этап состоит из одной связной цепочки «канон →
обработчик → маршрут/интеграция → гейты»; задача 2 использует тип
`DiscoveryHandler` из задачи 1, а `PasswordHandlerTests.StartHost` и
`ApiSectionsTests` зависят от маршрута задачи 2. Одновременно исполняется
не более одной задачи; параллелить нечего (нет независимых файловых
треков). Тяжёлые прогоны (сборка/интеграция/E2E) — строго по очереди.

Строки файлов указаны по базовому коммиту `f9c6f59`; для файлов,
изменяемых предыдущими задачами, указаны текстовые якоря. Каждая задача
исполняется своим субагентом; после зелёной фазы субагент коммитит файлы
задачи (перед ревью задачи), не смешивая задачи. Правки после ревью —
точечные, тем же субагентом, что писал план/код (TASKS.md §6–§7).

### Задача 0 — уточнения канона discovery (spec-first), первой

**Цель:** зафиксировать в `07-api.md` §3 недомолвки контракта discovery
(чтение на каждый запрос, порядок, пустой ответ, пропуск невалидных
значений, метка счётчика) до кода; остальной канон этапа 5 уже
соответствует цели и не меняется.

**Файлы:**
- `arch/etcdnode/07-api.md` (единственный файл).

**Не менять:** `arch/etcdnode/{00-etcd-contract.md,01-agent.md,08-operability.md,09-api-sections.md,10-etcd-auth.md}`,
`arch/adminpanel/**`, `arch/startup-panel/**`, `docs/superpowers/**/spec.md`,
`docs/superpowers/**/draft.md`, планы этапов 1–4, любой код `src/**`.

**Точный состав изменений:**

1. В `arch/etcdnode/07-api.md` §3 в абзаце «**Дискавери** …» (строки
   147–160) после предложения «Мёртвые агенты выпадают вместе с истечением
   lease (TTL 15 с).» (строка 156) вставить следующий текст (остальные
   предложения абзаца не меняются):
   ```
   Чтение выполняется на каждый запрос (без кэша) из локального etcd
   агента (`http://localhost:2379`) через gateway агента с его кредами
   ([10-etcd-auth.md](10-etcd-auth.md) §2). Порядок элементов массива — по
   ключу `/etcd/api/<id>` по возрастанию (`Ordinal`). Пустой набор ключей —
   200 и `[]`. Ключи с пустым `<id>` и значения, не являющиеся
   JSON-объектом с непустым строковым полем `url` — абсолютным `https`-URL
   с хостом, пропускаются (ответ не роняется); остальные элементы
   возвращаются в формате значения ключа
   ([00-etcd-contract.md](00-etcd-contract.md) §1). Операция учитывается
   счётчиком `etcdnode_api_operations_total{operation="discovery-nodes",code}`
   ([08-operability.md](08-operability.md) §4).
   ```
   Ссылки — только соседние документы одного уровня (`10-etcd-auth.md`,
   `00-etcd-contract.md`, `08-operability.md`) и существующие §; ссылки
   `09-api-sections.md` §1 / `00` §1 уже есть в абзаце. Других правок
   (таблица §2, §1, §4, другие файлы) нет: `07` §2 уже содержит
   `GET /api/discovery/nodes` — `200, 503` (строка 42), `09` §1/§6–§7,
   `00` §1, `01` §2/§4, `08` §1/§4, `10` §2 уже соответствуют.

**TDD-фазы (проверки канона):**
- Красная (до правки):
  `grep -n 'Чтение выполняется на каждый запрос\|Пустой набор ключей\|operation="discovery-nodes"' arch/etcdnode/07-api.md`
  — пусто (exit 1); `grep -n 'пропускаются' arch/etcdnode/07-api.md` —
  пусто (exit 1).
- Зелёная (после правки): первая команда находит все три фрагмента
  (минимум 3 строки в §3); вторая — строку с «пропускаются»; `git diff
  --check` — без ошибок; `git diff --stat -- arch/` — ровно
  `arch/etcdnode/07-api.md` (1 файл).

**Негативные/граничные:** не дублировать в `07` §3 правила формата ключа
`00` §1 и механики lease/клиентов — только ссылки/уточнения; не менять
`07` §2 (коды `200, 503` уже верны) и `09` §1/§6/§7; не вносить в канон
сроки/таймауты новых клиентских этапов; не утверждать, что discovery
читает `/etcd/instances/<id>` или проверяет `/healthz` узлов.

**Проверка:** команды выше; `git status --short` — изменён только
`arch/etcdnode/07-api.md` (плюс план `stage-5/plan.md`, который ведёт
субагент плана; не коммитить чужие файлы).

**Критерий готовности/провала:** готово — вставка внесена, grep-проверки
зелёные, ссылки иерархичны, изменён ровно 1 файл канона; провал — любая
правка вне `07-api.md` §3, противоречие `00`/`09`/`10`/спека или
некомпилируемая/неоднозначная формулировка.

### Задача 1 — `DiscoveryHandler`: агрегация `/etcd/api/*` (после задачи 0)

**Цель:** реализовать обработчик discovery: один `RangeAsync` по префиксу
`/etcd/api/` у локального etcd через `IEtcdGateway`, фильтрация/порядок/
клон JSON-значений по §3.2, проброс ошибки чтения; покрыть 5 юнит-тестами.

**Файлы:**
- `src/DataCluster.EtcdNode.App/Api/Operations/DiscoveryHandler.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryHandlerTests.cs`
  (новый).

**Не менять:** `ApiModule.cs`, `Program.cs`, `EtcdApiMetrics.cs`,
`EtcdNodeApiAuthMiddleware.cs`, `PasswordHandlerTests.cs`,
`ApiSectionsTests.cs`, `EtcdNodeApiFactory.cs`, `EtcdApiTests.cs`,
`src/DataCluster.EtcdNode.Core/**`, `src/DataCluster.Shared.*/**`,
`src/tests/DataCluster.EtcdNode.UnitTests/Fakes/**`.

**Точный состав изменений:**

1. `DiscoveryHandler.cs` (namespace
   `DataCluster.EtcdNode.App.Api.Operations`; `using System.Text.Json; using
   DataCluster.EtcdNode.Core.Etcd; using DataCluster.Shared.Core; using
   DataCluster.Shared.Etcd.Client;`):
   ```csharp
   /// <summary>GET /api/discovery/nodes (07-api.md §3, 09 §1):
   /// агрегирует lease-ключи /etcd/api/&lt;id&gt; локального etcd агента через
   /// аутентифицированный gateway; 200-массив валидных значений ключей в
   /// порядке ключей, 503 — отказ чтения (маппинг в ApiModule); кэша нет,
   /// чтение на каждый запрос.</summary>
   public sealed class DiscoveryHandler(IEtcdGateway gateway)
   {
       public async Task<Result<IReadOnlyList<JsonElement>>> HandleAsync(CancellationToken ct)
       {
           var range = await gateway.RangeAsync(
               EtcdDomainKeys.LocalEndpoint, EtcdDomainKeys.ApiPrefix, ct);
           if (!range.IsSuccess)
               return Result<IReadOnlyList<JsonElement>>.Failed(range.Error!);

           var items = new List<JsonElement>();
           foreach (var kv in range.Value.OrderBy(k => k.Key, StringComparer.Ordinal))
           {
               // Ключ /etcd/api/ без <id> — не запись узла.
               if (kv.Key.Length <= EtcdDomainKeys.ApiPrefix.Length)
                   continue;

               JsonDocument doc;
               try
               {
                   doc = JsonDocument.Parse(kv.Value);
               }
               catch (JsonException)
               {
                   continue; // битое значение не роняет discovery
               }

               using (doc)
               {
                   var root = doc.RootElement;
                   if (root.ValueKind != JsonValueKind.Object)
                       continue;
                   if (!root.TryGetProperty("url", out var url)
                       || url.ValueKind != JsonValueKind.String
                       || url.GetString() is not { } rawUrl
                       || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsed)
                       || parsed.Scheme != Uri.UriSchemeHttps
                       || string.IsNullOrEmpty(parsed.Host))
                       continue;
                   items.Add(root.Clone()); // Clone — JsonElement переживает dispose документа
               }
           }

           return Result<IReadOnlyList<JsonElement>>.Success(items);
       }
   }
   ```
   Важно: `root.Clone()` обязателен до выхода `using (doc)`; значение не
   пересобирается и не переименовывает поля; `cert_thumbprint` сохраняет
   отсутствие; `RangeAsync` вызывается ровно один раз на `HandleAsync`;
   `ct` передаётся как есть; исключений из обработчика нет (все ошибки
   gateway — в `Result`).
2. `DiscoveryHandlerTests.cs` (namespace
   `DataCluster.EtcdNode.UnitTests.App`; `using System.Text.Json; using
   DataCluster.EtcdNode.App.Api.Operations; using
   DataCluster.EtcdNode.UnitTests.Fakes; using
   DataCluster.Shared.Etcd.Client;` + глобальные `FluentAssertions`,
   `Xunit`, `DataCluster.Shared.Core` из csproj) — 5 фактов (счётчик файла
   не меняется). Факты 2, 4, 5 используют существующий `FakeEtcdGateway`
   (его `RangeAsync` фильтрует по префиксу и сортирует по ключу;
   `RangeError` управляет отказом, `RangeCalls` считает чтения); факт 1
   использует тот же `FakeEtcdGateway`, обёрнутый локальной обёрткой
   `ReversedRangeGateway`, которая возвращает успешный `RangeAsync` в
   заведомо обратном порядке ключей (проверка явной сортировки в
   `DiscoveryHandler`, а не сортировки фейка/etcd). `Fakes/**` не
   меняется: обёртка лежит в `DiscoveryHandlerTests.cs` (namespace файла,
   вне класса тестов; `internal sealed`):
   ```csharp
   // Локальная обёртка шлюза для проверки явной сортировки DiscoveryHandler:
   // успешный RangeAsync отдаёт ключи в обратном порядке (заведомо
   // неотсортированный ответ шлюза), остальные методы делегируются inner.
   internal sealed class ReversedRangeGateway(IEtcdGateway inner) : IEtcdGateway
   {
       public async Task<Result<IReadOnlyList<Kv>>> RangeAsync(
           string endpoint, string prefix, CancellationToken ct)
       {
           var result = await inner.RangeAsync(endpoint, prefix, ct);
           return result.IsSuccess
               ? Result<IReadOnlyList<Kv>>.Success(result.Value.Reverse().ToList())
               : result;
       }

       public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
           => inner.GetAsync(endpoint, key, ct);

       public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
           => inner.PutAsync(endpoint, key, value, lease, ct);

       public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
           => inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);

       public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
           => inner.TxnAsync(endpoint, req, ct);

       public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
           => inner.LeaseGrantAsync(endpoint, ttlSec, ct);

       public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
           => inner.LeaseRevokeAsync(endpoint, lease, ct);

       public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
           => inner.LeaseKeepaliveAsync(endpoint, lease, ct);

       public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
           => inner.SnapshotSaveAsync(endpoint, ct);

       public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
           => inner.StatusAsync(endpoint, ct);

       public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
           => inner.MemberListAsync(endpoint, ct);

       public Task<Result<EtcdMember>> MemberAddAsync(
           string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, CancellationToken ct)
           => inner.MemberAddAsync(endpoint, peerUrls, isLearner, ct);

       public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
           => inner.MemberRemoveAsync(endpoint, memberId, ct);

       public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
           => inner.MemberPromoteAsync(endpoint, memberId, ct);

       public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
           => inner.MoveLeaderAsync(endpoint, targetMemberId, ct);

       public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
           => inner.AlarmAsync(endpoint, ct);

       public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
           => inner.CompactAsync(endpoint, revision, ct);

       public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
           => inner.DefragmentAsync(endpoint, ct);

       public Task<Result> AuthUserAddAsync(string endpoint, string user, string password, CancellationToken ct)
           => inner.AuthUserAddAsync(endpoint, user, password, ct);

       public Task<Result> AuthUserGrantRoleAsync(string endpoint, string user, string role, CancellationToken ct)
           => inner.AuthUserGrantRoleAsync(endpoint, user, role, ct);

       public Task<Result> AuthEnableAsync(string endpoint, CancellationToken ct)
           => inner.AuthEnableAsync(endpoint, ct);

       public Task<Result<EtcdAuthStatus>> AuthStatusAsync(string endpoint, CancellationToken ct)
           => inner.AuthStatusAsync(endpoint, ct);
   }
   ```
   Все типы обёртки доступны: `IEtcdGateway`, `Kv`, `EtcdMember`,
   `EtcdStatusPayload`, `EtcdAlarm`, `EtcdAuthStatus`, `TxnRequest`,
   `TxnResult` — из `using DataCluster.Shared.Etcd.Client;`; `Result` — из
   `using DataCluster.Shared.Core;` (и глобального using csproj);
   `Reverse()`/`ToList()`/`Task` — из implicit usings SDK (`System.Linq`,
   `System.Threading.Tasks`); `FakeEtcdGateway` — из
   `DataCluster.EtcdNode.UnitTests.Fakes` и передаётся в конструктор
   `ReversedRangeGateway(fake)` как `IEtcdGateway inner`.
   1. `HandleAsync_ReadsApiPrefix_ReturnsNodesInKeyOrder`:
      `Store` = `/etcd/api/etcd-node-2` c
      `{"url":"https://etcd-node-2:8080","instance":"etcd-node-2","since_unix":1756500002,"cert_thumbprint":"ab"}`,
      `/etcd/api/etcd-node-1` c
      `{"url":"https://etcd-node-1:8080","instance":"etcd-node-1","since_unix":1756500001}`
      (без `cert_thumbprint`), чужие ключи с валидными записями discovery:
      `/etcd/instances/etcd-node-9` =
      `{"url":"https://etcd-node-9:8080","instance":"etcd-node-9","since_unix":1}`
      и `/etcd/nodes/1/state` =
      `{"url":"https://etcd-node-8:8080","instance":"etcd-node-8","since_unix":1}`
      (значения — валидные записи по §3.2, поэтому чужие ключи отсеиваются
      только реальным чтением ровно `/etcd/api/`, а не проверкой `url`);
      `var fake = new FakeEtcdGateway(store); var gateway = new
      ReversedRangeGateway(fake); var handler = new DiscoveryHandler(gateway);`
      (`store` — `Dictionary<string,string>` с перечисленными парами);
      вызвать `HandleAsync(ct)` (`gateway.RangeAsync` вернёт ключи в порядке
      `/etcd/api/etcd-node-2`, `/etcd/api/etcd-node-1` — заведомо не по
      возрастанию); `result.IsSuccess == true`;
      `result.Value.Select(e => e.GetProperty("instance").GetString())` равно
      `["etcd-node-1","etcd-node-2"]` (явная сортировка `OrderBy` в
      обработчике обязательна: без неё порядок был бы
      `["etcd-node-2","etcd-node-1"]` и факт красный); `result.Value` длины
      2, `instance` не содержит `etcd-node-9`/`etcd-node-8`; у второго/первого
      проверены `url`, `since_unix`, наличие/отсутствие `cert_thumbprint`
      (`TryGetProperty` false у первого); `fake.RangeCalls == 1`; чужих
      ключей в ответе нет.
   2. `HandleAsync_EmptyPrefix_ReturnsSuccessEmptyList`: пустой `Store`;
      `result.IsSuccess == true`; `result.Value.Should().BeEmpty()`.
   3. `HandleAsync_SkipsMalformedAndInvalidEntries_KeepsValid`: `Store`:
      `/etcd/api/` =
      `{"url":"https://etcd-empty:8080","instance":"etcd-empty","since_unix":1}`
      (валидная запись узла; пустой `<id>` — ключ всё равно должен быть
      пропущен по длине ключа), `/etcd/api/broken` = `"{not-json"`,
      `/etcd/api/array` = `"[1,2]"`, `/etcd/api/no-url` =
      `{"instance":"x"}`, `/etcd/api/bad-url-type` = `{"url":123}`,
      `/etcd/api/blank-url` = `{"url":"  "}`, `/etcd/api/relative` =
      `{"url":"/api","instance":"x"}`, `/etcd/api/http` =
      `{"url":"http://etcd-node-1:8080","instance":"x"}`, и валидный
      `/etcd/api/good` =
      `{"url":"https://etcd-node-good:8080","instance":"etcd-node-good","since_unix":1}`;
      результат — ровно один элемент (`result.Value.Should().ContainSingle()`),
      его `instance == "etcd-node-good"`; элемента с
      `instance == "etcd-empty"` нет (без проверки
      `kv.Key.Length <= EtcdDomainKeys.ApiPrefix.Length` валидная запись
      `/etcd/api/` попала бы в ответ).
   4. `HandleAsync_GatewayFailure_ReturnsFailedWithSameError`: для двух
      случаев (цикл в одном факте) — `RangeError = new
      EtcdUnreachableException("etcd down")` и `RangeError = new
      EtcdHttpException("http://localhost:2379", 500, "etcdserver:
      authentication failed")`; `result.IsSuccess == false`,
      `result.Error.Should().BeSameAs(gateway.RangeError)` (тот же объект
      ошибки не теряется; маппинг в 503 — задача 2).
   5. `HandleAsync_EachCallReadsEtcd_NoCache`: `Store` с одним валидным
      ключом; первый вызов → 1 элемент; изменить `gateway.Store` (добавить
      второй ключ), второй вызов → 2 элемента; `gateway.RangeCalls == 2`
      (кэша нет, каждый вызов читает etcd заново).

**TDD-фазы:**
- Красная: создать `DiscoveryHandlerTests.cs` до `DiscoveryHandler.cs`;
  `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --filter "FullyQualifiedName~DiscoveryHandlerTests"`
  падает компиляцией: `error CS0246: The type or namespace name
  'DiscoveryHandler' could not be found` (ожидается ненулевой `EXIT`;
  summary тестов может отсутствовать из-за ошибки сборки).
- Зелёная: создать `DiscoveryHandler.cs` по п. 1; тот же фильтр — 5 passed
  / 0 failed / 0 skipped; полный `dotnet test
  src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build` — 467
  passed / 0 failed / 0 skipped (462 + 5; перед полным прогоном — сборка
  Release, см. §6). `FakeEtcdGateway` и прочие тесты не меняются.

**Негативные/граничные:** пустой `<id>` (`/etcd/api/`) и битые значения
пропускаются, а не дают `500`/`503`; `url` не строка/пустой/относительный/
`http` — пропуск; порядок не зависит от порядка ответа `RangeAsync`
(в факте 1 `ReversedRangeGateway` возвращает обратный порядок ключей;
`DiscoveryHandler` сортирует явно по ключу `Ordinal`); ошибка gateway
возвращается тем же `Error`; повторные
вызовы не используют кэш; JSON-значение клонируется до dispose
`JsonDocument` (иначе `ObjectDisposedException` при сериализации в
задаче 2).

**Проверка:** фильтр выше — 5 passed; `grep -n 'RangeAsync\|LocalEndpoint\|ApiPrefix\|root.Clone' src/DataCluster.EtcdNode.App/Api/Operations/DiscoveryHandler.cs`
— все элементы присутствуют; `git diff --check`; `git status --short` —
только два новых файла задачи 1 (и план/ревью-документы, если их трогает
проводящий).

**Критерий готовности/провала:** готово — обработчик и 5 тестов зелёные,
полный EtcdNode unit 467/0/0, `DiscoveryHandler` не зависит от
`ApiModule`/`Program`; провал — любой пропуск/приём невалидной записи,
потеря ошибки gateway, чтение не того префикса/endpoint или падение
существующих юнит-тестов.

### Задача 2 — маршрут `GET /api/discovery/nodes`, DI, метрика и интеграция (после задачи 1)

**Цель:** подключить `DiscoveryHandler` к HTTP API: `MapGet` в `ApiModule`
(200/503, метка `discovery-nodes`), регистрация в `Program.cs` и в
тест-хосте `PasswordHandlerTests`; покрыть маршрут/метрику юнит-тестами и
интеграционными тестами (WAF и живой контур); обновить ожидание этапа 4
`ApiSectionsTests` №3 с `404` на `200`.

**Файлы:**
- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (маршрут и комментарий);
- `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` (комментарий строки 12);
- `src/DataCluster.EtcdNode.App/Program.cs` (регистрация `DiscoveryHandler`);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs`
  (DI-регистрация в `StartHost`, строки 104–115);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`
  (тест 3 и +1 живой тест);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs`
  (новый).

**Не менять:** `EtcdNodeApiAuthMiddleware.cs`, `ApiTrustSlot.cs`,
`TlsEndpoints.cs`, `ApiSectionsMiddlewareTests.cs`, `EtcdApiTests.cs`,
`EtcdNodeApiFactory.cs`, `EtcdNodeEnvironment.cs`, `PasswordEndpointTests.cs`,
`MtlsApiTests.cs`, `Services/*`, `Api/Operations/{DiscoveryHandler,PasswordHandler,PutEtcdConfigHandler,EffectiveConfig}.cs`
(кроме уже созданного в задаче 1 `DiscoveryHandler`),
`src/DataCluster.Shared.*/**`, `src/DataCluster.EtcdNode.Core/**`,
`AdminPanel.*`, `StartupPanel.*`, `deploy/**`, `docker/**`.

**Точный состав изменений:**

1. `ApiModule.cs`:
   - обновить комментарий класса (строки 10–15): добавить маршрут
     `GET /api/discovery/nodes` (открытая зона discovery) и метку
     `discovery-nodes` в перечень операций; строку про `POST /api/etcd/stop`
     (счётчик не инкрементирует) сохранить.
   - после блока `GET /api/etcd/config` (после строки 54) добавить:
     ```csharp
     // GET /api/discovery/nodes — открытая зона discovery (07-api.md §3,
     // 09-api-sections.md §1): массив живых EtcdNode из lease-ключей
     // /etcd/api/* локального etcd агента; 200 / 503, без кэша; метрика —
     // операция discovery-nodes (фактический код 200/503).
     endpoints.MapGet("/api/discovery/nodes", async (
         DiscoveryHandler handler, CancellationToken ct) =>
     {
         var result = await handler.HandleAsync(ct);
         var response = result.IsSuccess
             ? Results.Ok(result.Value)
             : Results.Problem(
                 statusCode: StatusCodes.Status503ServiceUnavailable,
                 title: "Etcd unavailable", detail: result.Error!.Message);
         metrics.Track("discovery-nodes", GetStatusCode(response));
         return response;
     });
     ```
     `DiscoveryHandler` уже импортирован через `using
     DataCluster.EtcdNode.App.Api.Operations;` (строка 5); `MapWorkerApi`
     остаётся единственным местом маршрутов, middleware не меняется.
2. `EtcdApiMetrics.cs`: комментарий строки 12 заменить на
   `// operation ∈ put-etcd-config | get-config | password | discovery-nodes.`
   (сигнатура/поведение `Track` не меняются).
3. `Program.cs`: после регистрации `PutEtcdConfigHandler` (строки 207–208)
   добавить:
   ```csharp
   builder.Services.AddSingleton(sp => new DiscoveryHandler(
       sp.GetRequiredService<IEtcdGateway>()));
   ```
   (`using DataCluster.EtcdNode.App.Api.Operations;` уже есть, строка 4;
   фабрика резолвит `IEtcdGateway` на момент получения — WAF
   `EtcdNodeApiFactory`, заменяющий `IEtcdGateway`, получает свой
   `LocalhostRewritingGateway`). WAF `EtcdNodeApiFactory` не меняется.
4. `PasswordHandlerTests.cs`: в `StartHost`, после регистрации
   `PutEtcdConfigHandler` (строки 110–112), добавить:
   ```csharp
   builder.Services.AddSingleton(new DiscoveryHandler(
       new FakeEtcdGateway(new Dictionary<string, string>())));
   ```
   (используется для вывода параметров всех эндпоинтов `MapWorkerApi` в
   `DfaMatcher`; тела обработчиков password-тестами не вызываются; 12
   сценариев файла не меняются). Обновить комментарий строк 104–109, если
   нужно перечислить discovery среди «прочих обработчиков»; сценарии и
   ожидания не трогать.
5. `DiscoveryRouteTests.cs` (UnitTests, namespace
   `DataCluster.EtcdNode.UnitTests.App`; `using System.Collections.Concurrent;
   using System.Diagnostics.Metrics; using System.Net; using
   DataCluster.EtcdNode.App; using DataCluster.EtcdNode.App.Api; using
   DataCluster.EtcdNode.App.Api.Operations; using
   DataCluster.EtcdNode.Core.Docker.Drivers; using
   DataCluster.EtcdNode.Core.Provisioning.Processes; using
   DataCluster.EtcdNode.UnitTests.Fakes; using DataCluster.Shared.Core;
   using DataCluster.Shared.Etcd.Client; using Microsoft.AspNetCore.Builder;
   using Microsoft.AspNetCore.Hosting; using Microsoft.Extensions.DependencyInjection;
   using Microsoft.Extensions.Logging;`
   + глобальные `FluentAssertions`, `Xunit`):
   - локальный `Host(WebApplication App, MeterListener Listener,
     ConcurrentBag<(string Operation, string Code)> Measurements)` и
     `StartHostAsync(IEtcdGateway gateway, CancellationToken ct)`:
     Kestrel-хост `WebApplication.CreateBuilder()` с
     `builder.Logging.ClearProviders()`, `builder.WebHost.UseUrls("http://127.0.0.1:0")`,
     `MeterListener` как в `PasswordHandlerTests.StartHost` (строки
     68–92: `InstrumentPublished` для Meter, `SetMeasurementEventCallback<long>`,
     собирает теги `operation`/`code`), `builder.Services.AddSingleton(meter)`,
     `AddSingleton(new EtcdApiMetrics(meter))`,
     `AddSingleton(new DiscoveryHandler(gateway))`,
     `AddSingleton(new EtcdNodeOptionsProvider(new EtcdNodeOptions()))`,
     `AddSingleton(new PutEtcdConfigHandler(new FakeEtcdGateway(new
     Dictionary<string, string>()), ["http://localhost:2379"],
     TimeProvider.System))`,
     `AddSingleton<IContainerSelfStop>(new NoopSelfStop())`,
     `AddSingleton(sp => new NodeStopProcess(sp.GetRequiredService<IContainerSelfStop>(),
     "test-node"))`,
     `AddSingleton(new PasswordHandler(new EtcdCredentialStore(),
     new ApiTrustSlot(null, false), _ => { }))`; `app =
     builder.Build(); app.MapWorkerApi(); await app.StartAsync(ct);`; локальный
     `NoopSelfStop : IContainerSelfStop` возвращает `Result.Success()`.
   - факт 1 `Discovery_200_ReturnsJsonArray_TracksMetric`:
     `FakeEtcdGateway` с `Store["/etcd/api/etcd-node-1"] =
     """{"url":"https://etcd-node-1:8080","instance":"etcd-node-1","since_unix":1756500000}"""`
     (словарь `Dictionary<string,string>`); `var host = await
     StartHostAsync(gateway, ct)`; `using var client = new HttpClient {
     BaseAddress = new Uri(host.App.Urls.First()) }`; `GET
     /api/discovery/nodes` → `200`, тело содержит `"instance":"etcd-node-1"`
     и начинается с `[`; `host.Measurements` содержит `("discovery-nodes",
     "200")`; клиент/хост/листенер освобождаются `using`.
   - факт 2 `Discovery_GatewayFailure_503_TracksMetric`: `FakeEtcdGateway` с
     `RangeError = new EtcdUnreachableException("etcd down")`; `GET
     /api/discovery/nodes` → `503`; `host.Measurements` содержит
     `("discovery-nodes", "503")`.
6. `ApiSectionsTests.cs` (живой контур, `EtcdNodeCollection`):
   - в тесте 3 `NoClientCert_ClosedApi_401_OpenZone_Not401_403` (строки
     68–84) заменить ожидание discovery `NotFound` и комментарий этапа 4
     на `discovery.StatusCode.Should().Be(HttpStatusCode.OK,
     "GET /api/discovery/nodes is open without a client certificate and is
     implemented by stage 5");` (остальные проверки теста не меняются;
     счётчик теста — 1, было 6 тестов класса, станет 6 + 1 новый).
   - добавить `using System.Text.Json;` и факт
     `Discovery_OpenWithoutCert_ReturnsAllLiveNodes`:
     `using var anon = env.CreateApiClient(Node, withClientCert: false);`
     `GET /api/discovery/nodes` → `200`; `JsonDocument.Parse` тела:
     `RootElement.ValueKind == Array`, `GetArrayLength() == 3`;
     `EnumerateArray().Select(e => e.GetProperty("instance").GetString())`
     равно `["node1","node2","node3"]` (порядок ключей); для каждого
     элемента: `url == $"https://{instance}:8080"` (env
     `ETCDNODE_API_ADVERTISE_URL` строки 114 `EtcdNodeEnvironment`),
     `since_unix > 0`, `cert_thumbprint!.GetString()` соответствует
     `^[0-9a-f]{64}$` (nullable-предупреждений нет);
     `POST /api/discovery/nodes` без серта → `401` (открыта только
     `GET`-зона). Тест только читает, ничего не пишет/не чистит.
7. `DiscoveryEndpointTests.cs` (IntegrationTests, `[Collection(EtcdApiCollection.Name)]`,
   фикстура `EtcdApiFixture`; namespace
   `DataCluster.EtcdNode.IntegrationTests.Api`; `using System.Net; using
   System.Text.Json; using DataCluster.EtcdNode.Core.Etcd; using Xunit;` +
   глобальные) — 5 фактов на WAF `fx.Factory.CreateClient()` (без TLS
   middleware; `LocalhostRewritingGateway` перенаправляет localhost на
   `fx.Env.Endpoint` — голый etcd фикстуры):
   1. `Discovery_ReturnsApiKeyRecords_InKeyOrder_WithOptionalThumbprint`:
      `try/finally` (cleanup собственных ключей в `finally` — `DeleteAsync`
      по точным ключам, `CancellationToken.None`): в `fx.Env.Gateway` (кредами,
      auth выключен) положить `/etcd/api/etcd-node-2` =
      `{"url":"https://etcd-node-2:8080","instance":"etcd-node-2","since_unix":1756500002,"cert_thumbprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}`,
      `/etcd/api/etcd-node-1` =
      `{"url":"https://etcd-node-1:8080","instance":"etcd-node-1","since_unix":1756500001}`
      (без `cert_thumbprint`), чужой ключ `/etcd/instances/etcd-node-9` =
      `{"url":"https://etcd-node-9:8080","instance":"etcd-node-9","since_unix":1}`
      (валидная запись discovery, чтобы её отсекал именно фильтр префикса
      `/etcd/api/`); `GET /api/discovery/nodes` → `200`; parse array:
      длина 2, порядок `etcd-node-1`, `etcd-node-2`; `etcd-node-9` в ответе
      отсутствует; у первого нет свойства `cert_thumbprint`,
      `url`/`since_unix` совпадают; у второго `cert_thumbprint` — тот же;
      `/etcd/instances/*` в ответ не попал; в `finally` удалить точные ключи
      `/etcd/api/etcd-node-2`, `/etcd/api/etcd-node-1` и
      `/etcd/instances/etcd-node-9`.
   2. `Discovery_EmptyPrefix_Returns200_EmptyArray`: при отсутствии ключей
      `/etcd/api/*` (класс — единственный писатель префикса в общей
      `EtcdApiFixture`; свои ключи удаляются в `finally` каждого теста)
      `GET /api/discovery/nodes` → `200`, `RootElement` — массив длины 0
      (`[]`), не `404`/`503`.
   3. `Discovery_MalformedEntriesSkipped_ValidReturned`: положить ключи
      `/etcd/api/` =
      `{"url":"https://etcd-empty:8080","instance":"etcd-empty","since_unix":1}`
      (валидная запись узла; пустой `<id>` должен быть пропущен проверкой
      длины ключа), `/etcd/api/broken` = `"{not-json"`,
      `/etcd/api/array` = `"[1,2]"`, `/etcd/api/no-url` =
      `{"instance":"x"}`, `/etcd/api/http` =
      `{"url":"http://etcd-node-1:8080","instance":"x"}`, `/etcd/api/good` =
      `{"url":"https://etcd-node-good:8080","instance":"etcd-node-good","since_unix":1}`;
      `GET` → `200`, массив длины 1, его `instance == "etcd-node-good"`;
      `etcd-empty` в ответе отсутствует (без проверки длины ключа валидная
      запись `/etcd/api/` прошла бы фильтр значения и попала в массив); в
      `finally` удалить все свои ключи (в т.ч. `/etcd/api/` и `good`).
   4. `Discovery_LeaseExpiry_DropsDeadNode_NoCache`: `LeaseGrantAsync(
      fx.Env.Endpoint, 3, ct)` (TTL 3 с — тестовый lease, не менять
      продовый TTL 15 с) → `LeaseGrantAsync` success; `PutAsync(...,
      "/etcd/api/etcd-node-lease", """{"url":"https://etcd-node-lease:8080","instance":"etcd-node-lease","since_unix":1}""",
      lease, ct)` success; первый `GET /api/discovery/nodes` сразу →
      содержит `etcd-node-lease` (кэша нет — чтение на запрос); затем
      поллинг `GET` (новый `HttpResponseMessage` на итерацию) с шагом
      200 мс и дедлайном 15 с до исчезновения `etcd-node-lease`; если не
      исчез — `TimeoutException("lease-backed discovery key did not expire
      within 15 s")`; в `finally` `DeleteAsync` точного ключа и
      `LeaseRevokeAsync(lease)` (результат игнорировать — lease мог
      истечь).
   5. `Discovery_EtcdDown_503`: `using var dead = new EtcdNodeApiFactory {
      EtcdEndpoint = "http://localhost:1" }; using var client =
      dead.CreateClient();` `GET /api/discovery/nodes` → `503` (образец —
      `EtcdApiTests.PutConfig_EtcdDown_503`, строки 86–96); тело
      ProblemDetails, не `500`.

**TDD-фазы:**
- Красная (после задачи 1, до изменений пп. 1–4):
  - создать `DiscoveryRouteTests.cs` и `DiscoveryEndpointTests.cs`,
    обновить `ApiSectionsTests.cs` по пп. 5–7 (маршрута ещё нет):
    `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --filter "FullyQualifiedName~DiscoveryRouteTests"`
    → оба факта падают: `Expected response.StatusCode to be HttpStatusCode.OK, but found NotFound` и
    `Expected ... ServiceUnavailable, but found NotFound` (0 passed / 2 failed);
    `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --filter "FullyQualifiedName~DiscoveryEndpointTests"`
    → 0 passed / 5 failed (все `404` вместо `200`/`503`; тест lease не
    доходит до ассертов — `GET` 404);
    `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --filter "FullyQualifiedName~ApiSectionsTests"`
    → 5 passed / 2 failed: обновлённый тест 3 (`404` вместо ожидаемого
    `200`) и новый живой тест (`404`); остальные 5 тестов класса зелёные.
    (WAF/живые фикстуры поднимают docker-контейнеры; после команд —
    дождаться teardown/зачистки по AGENTS.md.)
  - `DiscoveryHandlerTests` и остальные существующие юнит-тесты в красной
    фазе не меняются и должны оставаться зелёными (467 unit).
- Зелёная: реализовать пп. 1–4 (в одном шаге, чтобы `MapWorkerApi` +
  `DiscoveryHandler` DI не оставил `PasswordHandlerTests` с 500) и пп.
  5–7; выполнить:
  - `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --filter "FullyQualifiedName~DiscoveryRouteTests"`
    → 2 passed / 0 failed / 0 skipped;
  - `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --filter "FullyQualifiedName~PasswordHandlerTests"`
    → 12 passed / 0 failed / 0 skipped (регрессия DI-вывода параметров);
  - `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~DiscoveryEndpointTests"`
    → 5 passed / 0 failed / 0 skipped;
  - `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~ApiSectionsTests"`
    → 7 passed / 0 failed / 0 skipped;
  - полный EtcdNode unit — 469 passed / 0 failed / 0 skipped; полная
    интеграционная серия — задача 3 (ожидается 77/0/0).
  (Перед `--no-build`-командами — Release-сборка `dotnet build
  src/DataCluster.slnx -c Release`, 0/0.)

**Негативные/граничные:** `MapGet` discovery не должен попасть под
CN-секцию (middleware этапа 4 открывает без серта только GET; маршрут
находится после `MapGet("/api/etcd/config")` в том же `MapWorkerApi`, но
открытая зона определяется middleware по пути, а не группой маршрутов);
`GET /api/discovery/nodes` с валидным/любым сертом проходит; `POST` без
серта → 401 (middleware, не маршрут); `DiscoveryRouteTests` проверяют
метрику `discovery-nodes` для обоих кодов; WAF `EtcdApiTests` (11) не
должен измениться/упасть; `PasswordHandlerTests` 12 не должен стать 500;
`ApiSectionsMiddlewareTests` 30 без изменений; `ApiSectionsTests` тест 3
не должен проверять discovery `404`; WAF-тесты discovery удаляют только
свои ключи `/etcd/api/...` в `finally` (не `prefix`-удаление чужих
ключей); `EtcdApiFixture` (голый etcd, auth выключен) и живой контур
(авторизованный gateway) не модифицируются; секретов в теле/логах нет.

**Проверка:** команды выше; `grep -n 'MapGet("/api/discovery/nodes"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
— 1 совпадение; `grep -n 'metrics.Track("discovery-nodes"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
— 1; `grep -n 'new DiscoveryHandler' src/DataCluster.EtcdNode.App/Program.cs src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs`
— по 1 совпадению; `grep -n 'operation ∈' src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`
— `discovery-nodes` в перечне; `git diff --check`.

**Критерий готовности/провала:** готово — маршрут/DI/метрика/тесты
зелёные по фильтрам (2/12/5/7), полный unit 469/0/0, `ApiSectionsTests`
№3 обновлён, существующие `EtcdApiTests`/`PasswordHandlerTests`/
`ApiSectionsMiddlewareTests` зелёные; провал — 500 на существующих
маршрутах из-за DI, неверный код/метрика, падение WAF/живых тестов,
изменение файлов вне списка.

### Задача 3 — сквозная сверка, гейты и зачистка (после задачи 2)

**Цель:** подтвердить этап 5 гейтом EtcdNode-кода (AGENTS.md),
счётчиками §3.5, границами диффа §1.3 и чистотой прогонов; исправить в
рамках этапа только то, что выявлено этими проверками (без расширения
скоупа).

**Файлы:** правок продукта/тестов не планируется; артефакты прогонов —
`/tmp/datacluster-stage5-checks/` и `/tmp/datacluster-etcd*` (телеметрия
фикстур); единственный документ этапа — `stage-5/plan.md` (и отчёт ревью
`stage-5/review.md`, который пишет ревьюер).

**Шаги:**

1. Сверка канон ↔ код чтением: `07-api.md` §2–§3 ↔ `ApiModule`/
   `DiscoveryHandler`/`Program`; `09` §1, §6–§7 ↔ middleware (не изменён)
   и `ApiSectionsTests`/`DiscoveryEndpointTests`; `00` §1 ↔ `ClaimStore`
   (`ApiPrefix`, lease TTL 15) и `DiscoveryHandler` (читает только
   `/etcd/api/`); `01` §2/§4, `08` §1/§4, `10` §2 ↔ gateway/метрика/
   `Program.cs`; формат элемента ↔ `WorkerEndpointsParser` (только
   чтение, AdminPanel не менялся).
2. Выполнить гейты §6 по порядку (команды — отдельными вызовами, вывод
   полностью в файлы `/tmp/datacluster-stage5-checks/gate-*.log`,
   env-префикс литерально при команде, не `export`).
3. Проверить счётчики: EtcdNode unit 469, EtcdNode integration 77, прочие
   серии — базовые 126/70/82/28/96/110; в каждом логе одна компактная
   строка результата `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N`
   (N — ожидаемый счётчик серии; `Failed` и `Skipped` — по 0) и `EXIT=0`
   (см. §6 пп. 4, 6, 9).
4. Проверить зачистку: после интеграционной серии `docker ps -a` — без
   контейнеров прогона; сети/тома прогона удалены; телеметрия
   `/tmp/datacluster-etcdn-it-*`, `/tmp/datacluster-etcdl-it-*`,
   `/tmp/datacluster-etcds-it-*`, `/tmp/datacluster-etcdn-services-*`,
   `/tmp/datacluster-etcdm-it-*` снята (по логам/каталогам); при падении —
   не перезапускать до анализа логов (AGENTS.md/TESTS.md §2–§5),
   оформить как дефект/вопрос лиду.
5. `git status --short` и `git diff --check`; границы §1.3 п.6; `grep`-гейты
   §6.

**TDD-фазы:** не применимо (проверочная задача); красная фаза — провал
любого гейта/счётчика/границы, зелёная — все гейты и счётчики совпали.

**Проверка:** результаты команд §6 в логах; критерий готовности/провала:
готово — все гейты `EXIT=0`, счётчики совпали, зачистка чистая, границы
соблюдены; провал — любой ненулевой код, ненулевые `Failed`/`Skipped`,
расхождение счётчиков, остатки контейнеров/сетей/томов или выход за
границы диффа (остановиться и доложить лиду).

## 6. Проверки (гейты)

Этап кодовый: гейт EtcdNode-кода (AGENTS.md) — три серии; сборка и тесты
ВСЕГДА двумя отдельными командами, тесты только с `--no-build`, env-префикс
при самой команде (не `export`). Все длинные прогоны — в фоне, вывод
полностью в файл (`cmd > лог-файл 2>&1`), анализ из файла; таймауты ожиданий
≤ 30 с; бюджеты не менять.

Каталог артефактов: `/tmp/datacluster-stage5-checks` (создать:
`mkdir -p /tmp/datacluster-stage5-checks/docker-config` и
`ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage5-checks/docker-config/cli-plugins`).
Env-префикс (в каждой команде ниже записан литерально при самой команде,
не `export`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

1. **Границы:** `git diff --name-status f9c6f59 -- arch/ src/ deploy/ docker/`
   — ровно 10 путей (M/A): `arch/etcdnode/07-api.md`,
   `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`,
   `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`,
   `src/DataCluster.EtcdNode.App/Api/Operations/DiscoveryHandler.cs`,
   `src/DataCluster.EtcdNode.App/Program.cs`,
   `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryHandlerTests.cs`,
   `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs`,
   `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs`,
   `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`,
   `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs`;
   в `arch/`/`src/`/`deploy/`/`docker/` больше ничего нет. Отдельно
   `git diff --name-status f9c6f59 -- docs/superpowers/2026-12-20-etcd-gateway/stage-5`
   — ровно `A .../stage-5/plan.md` и `A .../stage-5/review.md` (либо в
   `git status --short` — дополнительно только эти документы). Проверка
   неизменности чужих областей:
   `git diff --name-only f9c6f59 -- src/DataCluster.EtcdNode.Core src/DataCluster.Shared.* src/DataCluster.AdminPanel.* src/DataCluster.StartupPanel.* deploy docker`
   — пусто; `git diff --name-only f9c6f59 -- src/tests/DataCluster.EtcdNode.UnitTests/App/ApiSectionsMiddlewareTests.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs`
   — пусто.
2. **Канон и маршруты/обработчик:**
   `grep -n 'Чтение выполняется на каждый запрос\|Пустой набор ключей\|operation="discovery-nodes"' arch/etcdnode/07-api.md`
   — все три фрагмента в §3;
   `grep -n 'MapGet("/api/discovery/nodes"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
   — 1; `grep -n 'metrics.Track("discovery-nodes"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
   — 1; `grep -n 'new DiscoveryHandler' src/DataCluster.EtcdNode.App/Program.cs src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs`
   — по 1; `grep -n 'LocalEndpoint\|ApiPrefix\|RangeAsync\|root.Clone' src/DataCluster.EtcdNode.App/Api/Operations/DiscoveryHandler.cs`
   — все четыре; `grep -n 'discovery-nodes' src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`
   — 1; `grep -n 'discovery.*NotFound\|NotFound.*discovery' src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`
   — пусто (старое ожидание 404 убрано);
   `grep -n 'api/discovery/nodes' src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs`
   — открытая зона присутствует и middleware не изменён (см. п. 1: файла
   нет в диффе); `grep -n 'Метки\|discovery-nodes' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
   — комментарий и Track.
3. **Сборка:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage5-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-build-release.log
   ```
   — 0 ошибок, 0 предупреждений, `EXIT=0`. (Если restore пытается идти в
   сеть за `api.nuget.org` и падает — как в журнале этапа 4 — допустимо
   добавить к команде `-p:RestoreConfigFile=/tmp/datacluster-stage5-checks/NuGet.offline.config -p:NuGetAudit=false`
   с локальным конфигом в `/tmp`; файлы репозитория не меняются, ожидаемый
   результат тот же.)
4. **Юнит-серии** (отдельными командами, `--no-build`, после сборки; для
   каждой — свой лог и `EXIT=$?`; env-префикс — литерально перед `dotnet`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage5-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage5-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage5-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage5-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage5-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage5-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage5-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log
   ```
   Ожидаемые счётчики: Shared.Etcd 126, EtcdNode 469, Shared.Core 70,
   Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110.
   Фактический вывод .NET 11 (MTP) — одна компактная строка результата
   `Passed!  - Failed:     0, Passed: N, Skipped:     0, Total: N, Duration: ... - <dll> (net11.0)`
   (пробелы-выравнивание между полями могут отличаться; например,
   `Passed!  - Failed:     0, Passed:   469, Skipped:     0, Total:   469, Duration: 17 s - DataCluster.EtcdNode.UnitTests.dll (net11.0)`)
   и `EXIT=0` в последней строке лога. В каждом логе ровно одна строка
   результата `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N`
   (N — ожидаемый счётчик серии; `Passed` = `Total` = 126/469/70/82/
   28/96/110, `Failed: 0`, `Skipped: 0`); строк `Failed!`/`Passed!` с
   иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage5-checks/gate-unit-*.log`
   — ровно по одной строке `Passed!` на лог с ожидаемыми счётчиками;
   при расхождении — разбор до исправления, не «подгонка» (§3.5).
5. **E2ePrepare:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage5-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-e2eprepare.log
   ```
   — три образа (`datacluster/etcdnode:dev`,
   `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`), строки
   `[PHASE]` с таймингом, `EXIT=0` (база — ~39 с).
6. **Интеграционная серия EtcdNode:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage5-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-integration-etcdnode.log
   ```
   — одна компактная строка результата
   `Passed!  - Failed:     0, Passed:    77, Skipped:     0, Total:    77, Duration: ... - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`
   (`Failed: 0`, `Passed: 77`, `Skipped: 0`, `Total: 77`), `EXIT=0`;
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage5-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` с этими числами, строк `Failed!`/`Passed!`
   с иными числами нет;
   база — 4 м 40 с (71 тест); новые 6 тестов: 5 WAF-тестов (быстрые HTTP-
   проверки; один ждёт истечения lease TTL 3 с с поллингом ≤15 с) + 1
   живой тест (один открытый GET + один POST без серта); ожидаемая
   длительность ~4 м 43–45 с, в пределах 5 мин; при длительности > 5 мин —
   онлайн-анализ логов по TESTS.md §2, не перезапуск.
   Телеметрия: артефакты фикстур в `/tmp/datacluster-etcdn-it-*`,
   `/tmp/datacluster-etcdl-it-*`, `/tmp/datacluster-etcds-it-*`,
   `/tmp/datacluster-etcdn-services-*`, `/tmp/datacluster-etcdm-it-*`;
   зачистка контейнеров/сетей/томов после серии (AGENTS.md) — проверить
   `docker ps -a`, `docker network ls`, `docker volume ls` на отсутствие
   объектов прогона (own-only: чужие контейнеры/тома не трогать).
7. **Зачистка/наблюдения:** после каждой серии дождаться финальной строки и
   зачистить; упавший сценарий сохраняет контейнеры/тома/сети для разбора;
   повторный запуск упавшего теста — только после анализа логов и
   формулировки причин (AGENTS.md/TESTS.md §5); о нестабильном тесте —
   доклад лиду и запись в план отдельным пунктом (TASKS.md §7, TESTS.md §5).
8. **Бюджеты:** новых численных бюджетов нет; `Options.cs` не менялся
   (`git diff f9c6f59 -- src/DataCluster.EtcdNode.App/Options.cs` пусто;
   `ScanIntervalSec = 5` строка 85, `NodeBootSec = 100` строка 91);
   discovery использует существующий HttpClient etcd с таймаутом 7,5 с
   (`Program.cs:102`); TTL 15 с/keepalive 5 с не менялись; в тесте lease
   expiry используется собственный тестовый lease TTL 3 с и дедлайн
   поллинга 15 с (ожидание по факту, как существующие окна 30 с; не
   продуктовый бюджет).
9. **Скипы/секреты/TODO:** во всех логах прогонов (`gate-unit-*.log`,
   `gate-integration-etcdnode.log`) — одна компактная строка результата
   `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` с `Failed: 0`,
   `Skipped: 0`, `Passed` = `Total` = ожидаемому счётчику пп. 4, 6
   (126/469/70/82/28/96/110; 77), `EXIT=0`; строк `Failed!`/`Passed!` с
   иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage5-checks/gate-unit-*.log /tmp/datacluster-stage5-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` на лог с ожидаемыми числами;
   `grep -rn 'ETCDNODE_ETCD_PASSWORD' src/` — пусто; discovery не
   возвращает/не логирует пароль (значения `/etcd/api/*` содержат только
   url/instance/since_unix/cert_thumbprint); `git diff f9c6f59 -- src | grep -E '^\+.*(TODO|FIXME)'`
   — пусто; `git diff --check` — без ошибок.
10. **Ревью:** план принят до правок; после правок — ревью diff; любая
    правка после апрува аннулирует его.

## 7. Риски и непроверенное

1. **Добавление маршрута в `MapWorkerApi` ломает `PasswordHandlerTests`
   без DI-регистрации `DiscoveryHandler`.** Последствие: вывод параметров
   всех эндпоинтов (`DfaMatcher`) падает → 500 на каждом запросе password
   (12 тестов красные). Обнаружение: фильтр `PasswordHandlerTests` (12) в
   задаче 2; митигация: регистрация `DiscoveryHandler` в `StartHost` в том
   же шаге, что и маршрут; `Program.cs` — регистрация singleton через
   `IEtcdGateway` (WAF-декоратор сохраняется).
2. **`JsonElement` после dispose `JsonDocument`.** Последствие:
   `ObjectDisposedException` при сериализации ответа в `Results.Ok` → 500
   вместо 200. Обнаружение: `DiscoveryHandlerTests` (проверка значений
   после возврата) и WAF `DiscoveryEndpointTests`/живой тест; митигация:
   `root.Clone()` внутри `using (doc)` (сниппет задачи 1).
3. **Истечение тестового lease (TTL 3 с) под нагрузкой.** Последствие:
   ложное падение `Discovery_LeaseExpiry_DropsDeadNode_NoCache` на
   медленной машине, если первый GET не успел до истечения или etcd
   задержал expiry. Обнаружение: красный WAF-тест с сообщением
   `TimeoutException`; митигация: TTL 3 с, первый GET сразу после put,
   поллинг по факту с шагом 200 мс и дедлайном 15 с, без фиксированного
   sleep; при нестабильности — разбор причины по TESTS.md §5, не
   увеличение TTL/окон «до зелёного» и доклад лиду.
4. **Общий etcd WAF-фикстуры (`EtcdApiFixture`) и порядок тестов.**
   Последствие: ключи `/etcd/api/*`, оставленные failed-тестом, загрязнят
   `Discovery_EmptyPrefix_Returns200_EmptyArray`/другие тесты класса или
   `EtcdApiTests`. Обнаружение: WAF-тесты discovery после полной серии;
   митигация: уникальные ключи на тест, удаление ровно своих ключей в
   `finally` при любом исходе (не `prefix`-удаление всего `/etcd/api/` в
   рабочем тесте), класс — единственный писатель `/etcd/api/*` в общей
   `EtcdApiFixture`, `EtcdApiCollection` не параллелизуется; `EtcdApiTests`
   (11) и `EtcdNodeEnvironment` не меняются.
5. **Метрика `discovery-nodes` и формат `MeterListener`.** Последствие:
   метка не совпадает с перечнем/ожиданием, либо тест метрики ложно
   падает из-за тегов. Обнаружение: `DiscoveryRouteTests` (оба кода
   200/503); митигация: точное имя из сниппета задачи 2, тест собирает
   теги `operation`/`code` как `PasswordHandlerTests.StartHost`; серия
   `etcdnode_api_operations_total` одна, новых метрик нет; при
   несовпадении имени — правка до ревью кода, а не ослабление теста.
6. **Канон-уточнения задачи 0.** Последствие: если ревью не согласится с
   формулировками пустого `[]`, пропуска невалидных записей, порядка или
   имени операции `discovery-nodes`, план/код на них опираются. Риск
   снимается ревью плана до кода; правка — в `07-api.md` §3 (задача 0)
   до изменения `DiscoveryHandler`/тестов; ссылки на `10`/`00`/`08` —
   соседние уровни, дублирования нет. `07` §2, `09`, `00`, `01`, `08`,
   `10`, `arch/adminpanel/**`, `arch/startup-panel/**` уже соответствуют и
   не правятся; при трактовке ревью «канон уже достаточен» задача 0
   сводится к нулю правок, поведение задач 1–2 не меняется (кроме
   записи метки/фильтрации в тестах).
7. **Живой контур: discovery читает аутентифицированный etcd.** Последствие:
   если gateway в `Program.cs` окажется без кредов или маршрут попадёт в
   закрытую зону, живой тест получит 503/401. Обнаружение:
   `Discovery_OpenWithoutCert_ReturnsAllLiveNodes` (живой узел после
   раздачи пароля) и `ApiSectionsTests` №3; митигация: `DiscoveryHandler`
   получает существующий singleton `IEtcdGateway` (стор с root-паролем,
   `10` §2), open-zone middleware этапа 4 не меняется; WAF-тесты
   используют `LocalhostRewritingGateway` и голый etcd фикстуры.
8. **WAF-тест `Discovery_EtcdDown_503` и таймаут/соединение.** Последствие:
   `http://localhost:1` в окружении может не отказывать мгновенно (не
   закрыт ли порт) → тест зависит от среды. Обнаружение: существующий
   образец `EtcdApiTests.PutConfig_EtcdDown_503` (строки 86–96) уже
   использует этот приём; митигация: тот же паттерн, ожидание 503 без
   500; при проблеме окружения — разбор, не смена контракта.
9. **Бюджеты/длительность интеграции.** Последствие: новая lease-проверка
   добавляет ~3 с к серии 4 м 40 с; при превышении 5 мин — обязательный
   онлайн-анализ. Обнаружение: длительность в итоговой строке лога/
   `[PHASE]`; митигация: тест не спит фиксированно, TTL 3 с; бюджеты
   `Options.cs` и фикстур не меняются; перезапуск упавшего только после
   анализа логов (TESTS.md §2/§5).
10. **Consumer-контракт AdminPanel до этапов 10–11.** Последствие: реальная
    панель на базе `f9c6f59` всё ещё читает etcd `/etcd/api/*` напрямую
    (`SnapshotRefresher`) и не вызывает discovery; этап 5 это не меняет.
    Событие не является дефектом этапа 5; формат ответа сверен с
    `WorkerEndpointsParser`/`WorkerEndpoint` (url/instance/since_unix/
    cert_thumbprint); переход панели — этапы 10–11, связка — этап 13.
11. **Счётчики тестов.** Ожидаемые 469/77 выведены из §3.4–§3.5; если
    исполнитель добавляет/удаляет тесты вне плана — отклонение, требуется
    правка плана лидом; при фактическом расхождении без изменения состава
    тестов — разбор (не подгонка).
12. **Откат.** Необратимых шагов (миграций данных, удаления ключей etcd,
    изменения формата существующих ключей, удаления маршрутов/типов) нет:
    этап только добавляет новый открытый GET-маршрут, обработчик и тесты и
    уточняет один абзац канона. Откат — `git revert` коммитов задач
    (или удаление новых файлов/возврат изменённых `ApiModule.cs`,
    `Program.cs`, `EtcdApiMetrics.cs`, `PasswordHandlerTests.cs`,
    `ApiSectionsTests.cs`, `arch/etcdnode/07-api.md`); данные etcd и
    контракт потребителей не мигрируются, откат не требует действий в
    рантайме/на томах.

## 8. Открытые вопросы

Нет. Все решения этапа 5 выводятся из спеки §4.4, §6.2, §7 и канона
`arch/etcdnode/{07-api.md,09-api-sections.md,00-etcd-contract.md,01-agent.md,08-operability.md,10-etcd-auth.md}`;
недомолвки контракта (пустой ответ, порядок, пропуск невалидных значений,
чтение без кэша, метка счётчика `discovery-nodes`) фиксируются задачей 0
в `07-api.md` §3 до кода (spec-first). Если ревью плана не согласится с
какой-либо из этих формулировок — это вопрос к лиду до кода; поведение
задач 1–2 от них зависит только в объёме фильтра/тестов/метки.

## 9. Передача этапам 6–13

- **Этап 6 (операции панели):** этап 5 не трогает middleware и секцию
  `/api/admin-panel/*`; `ApiSectionsTests.AdminPanelCert_AdminPanelSection_404NoOps_EtcdSection_403`
  по-прежнему ожидает 404 на `GET /api/admin-panel/config` (на этапе 6
  станет 200/503). `GET /api/discovery/nodes` уже реализован и открыт;
  операции панели его не используют на сервере.
- **Этап 7 (политика контейнеров и серт):** discovery читает только
  `/etcd/api/*` и не зависит от `RestartPolicy`/e-services; этап 7 не
  меняет ключи `/etcd/api/*`, TTL 15 с и формат значения.
- **Этапы 8–9 (StartupPanel):** discovery не используется; бутстрап-фаза
  seed (открытая зона discovery до переключения доверия) не меняет
  middleware/обработчик.
- **Этапы 10–11 (AdminPanel):** серверная часть discovery готова:
  открытый `GET /api/discovery/nodes` без серта, ответ — JSON-массив
  элементов `WorkerEndpoint`-полей (`url`, `instance`, `since_unix`,
  `cert_thumbprint` опционально), 200/503, без кэша; панели остаётся
  реализовать входные точки API из env, опрос раз в 5 с и хранение
  последнего полученного списка при сбое (её контракт — `arch/adminpanel/**`,
  этапы 10–11), не меняя этот эндпоинт.
- **Этап 12 (харнесс в роли seed):** фикстуры этапа 5 переиспользуют
  существующий харнесс (`EtcdNodeEnvironment` с auth/паролем; WAF
  `EtcdMembershipEnvironment(enableAuth: false)`); новых фикстур/бюджетов
  этап 5 не ввёл.
- **Этап 13 (интеграция и приёмка):** покрытия §6.2 «Discovery: формат
  ответа» закрыты этапом 5; «обновление списка» и «хранение последнего
  списка при сбое опроса» проверяются на этапах 10–11/13; приёмочный
  прогон стартовой панели — этап 13.
