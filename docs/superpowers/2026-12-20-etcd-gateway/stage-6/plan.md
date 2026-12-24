# Этап 6 — операции панели: план

Ветка задачи: `feat-etcd-gateway`.
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
План этапа 5 (образец формата и глубины): [`../stage-5/plan.md`](../stage-5/plan.md).
Этап: 6 — «Операции панели» (код агента EtcdNode).
Зависимость: этап 4 [→ 4] — принят; этап 5 принят (коммит `12e184c`,
пост-ревью `cdbab2b`); базовый коммит этапа 6 — `b81e26c` (перевод на
.NET 11 и обновление документации).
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
9. [Передача этапам 7–13](#9-передача-этапам-713)

## 1. Цель и границы этапа

### 1.1. Цель

Кодовый этап ядрового трека: реализовать все операции секции
`/api/admin-panel/*` по спеке §7 «Этап 6»: «**Операции панели.**
`/api/admin-panel/config` (GET/PUT), `/api/admin-panel/keys` (префиксы +
список разрешённых), `/api/admin-panel/cluster/*` (members, alarms,
maintenance). [→ 4]», раскрытой в спеке §4.1–§4.5, §5.2, §6.2 и каноне
[`arch/etcdnode/07-api.md`](../../../../arch/etcdnode/07-api.md) §2,
[`arch/etcdnode/09-api-sections.md`](../../../../arch/etcdnode/09-api-sections.md)
§2, §5–§6,
[`arch/adminpanel/02-etcd-contract.md`](../../../../arch/adminpanel/02-etcd-contract.md)
§1–§3, §6–§7, с опорой на существующий код
`src/DataCluster.EtcdNode.App/Api/**`, `Program.cs`,
`src/DataCluster.Shared.Etcd/**` и тесты EtcdNode.

Что именно входит в этап 6:

1. **HTTP-маршруты** в `ApiModule.MapWorkerApi` (секция уже разрешена
   middleware этапа 4 для CN `adminpanel`; middleware НЕ меняется):
   - `GET /api/admin-panel/config` — 200, то же тело эффективного конфига,
     что `GET /api/etcd/config` (read-only, без etcd-обращений и секретов);
   - `PUT /api/admin-panel/config` — та же семантика, что
     `PUT /api/etcd/config`: 200 / 400 (N вне 0..7) / 409 (кворум-гвард) /
     503 (etcd-отказ/RMW-гонка); переиспользуется существующий
     `PutEtcdConfigHandler`;
   - `POST /api/admin-panel/keys` — чтение ключей по точным префиксам:
     200 / 400 / 503, redaction секретов, дедупликация, порядок по ключу,
     `value_b64`, `mod_revision`, `version`;
   - `GET /api/admin-panel/cluster/members` — 200 / 503, список членов etcd;
   - `GET /api/admin-panel/cluster/alarms` — 200 / 503, тревоги etcd;
   - `GET /api/admin-panel/cluster/maintenance` — 200 / 503, статус
     обслуживания по каждому члену.
2. **Чтение etcd — только через gateway агента** (`IEtcdGateway`) с
   локальным endpoint `EtcdDomainKeys.LocalEndpoint` (`http://localhost:2379`)
   и кредами агента (общий singleton с `EtcdCredentialStore`): `RangeAsync`
   для `keys`, `MemberListAsync` для members/maintenance, `AlarmAsync` для
   alarms, `StatusAsync` для статуса членов maintenance (анонимный вызов
   `maintenance/status`, `10-etcd-auth.md` §2). Прямых HTTP-вызовов etcd и
   новых ключей etcd нет.
3. **`version` в KV**: канон `07-api.md` §2 требует в элементе `keys` поле
   `version`, но текущий `Kv` (`src/DataCluster.Shared.Etcd/Client/Kv.cs:4`)
   хранит только `Key`, `Value`, `ModRevision`, а `EtcdGateway` не читает
   поле `version` из ответа `/v3/kv/range`. Этап 6 добавляет в `Kv`
   необязательное свойство `Version` (по умолчанию `0`, обратная
   совместимость всех существующих конструкторов) и маппинг `version` в
   `EtcdGateway.RangeAsync`/`GetAsync`; правка минимальна и не меняет
   поведение существующих потребителей.
4. **Redaction секретов** (`09-api-sections.md` §5) — обязательная и
   независимая от списка разрешённых префиксов: `/workers/api_tls/etcdnode`
   — вырезаются `key_pem`, `client_ca_key_pem`;
   `/workers/api_tls/clients/adminpanel` — ничего не вырезается; любой другой
   ключ под `/workers/api_tls/clients/` — вырезается `key_pem`. Значение,
   которое обязательно редактировать, но которое не является JSON-объектом,
   не отдаётся: элемент `{"key","error"}` без `value_b64` и метаданных.
5. **Список разрешённых префиксов** `keys` на этапе 6 — все ключи (любой
   валидный префикс с ведущим `/`); список выделен в `AdminPanelKeyPolicy`
   с возможностью сужения (roadmap `t06`), redaction от него не зависит.
   Неразрешённые префиксы не читаются и в ответ не попадают.
6. **Наблюдаемость** — существующий счётчик
   `etcdnode_api_operations_total{operation,code}` (`08-operability.md` §4);
   новые метки операций фиксируются задачей 0 и покрываются юнит-тестами
   маршрутов. Новых серий метрик нет.
7. **DI и тестовые хосты** — регистрация новых обработчиков и политики в
   `Program.cs`, а также в тест-хостах `PasswordHandlerTests.StartHost` и
   `DiscoveryRouteTests.StartHostAsync` (иначе вывод параметров всех
   эндпоинтов `MapWorkerApi` падает → 500 на существующих тестах).
8. **Тесты** — юнит-тесты обработчиков `keys` и `cluster/*`, юнит-тесты
   маршрутов/метрик на Kestrel-хосте, WAF-интеграционные тесты
   config/keys/cluster, обновление живого `ApiSectionsTests` (CN
   `adminpanel`: 404 → 200/400/200; CN `etcdnode`: 403 на всех операциях
   панели; без серта: 401), расширение существующих проверок `Kv.Version`
   в `Shared.Etcd.UnitTests`.
9. **Канон до кода** — задача 0 уточняет `07-api.md` §2 (тела операций,
   коды `GET /api/admin-panel/config`, форматы `keys`/`cluster/*`),
   `09-api-sections.md` §5 (точные правила redaction и сериализации),
   `08-operability.md` §4 (метки операций счётчика) и строку 111
   `arch/adminpanel/02-etcd-contract.md` §7 (согласовать «битый JSON» с
   правилом `09` §5: `{"key","error"}` только для секретного значения,
   несекретный битый JSON — raw base64). Остальной канон этапа 6 уже
   соответствует цели и не меняется.

### 1.2. Что НЕ делается (вне этапа 6)

- **Этап 7** — отсутствие docker-политики перезапуска у контейнеров
  EtcdNode, передача клиентского серта панели через env (e-services) — не
  входят. Этап 6 только читает/редактирует существующие ключи
  `/workers/api_tls/**` через `keys`; выпуск/хранение сертов и политика
  контейнеров не меняются.
- **Этапы 8–9** — StartupPanel (пароль оператора, временный CA, публикация
  API seed на host loopback) — не входят.
- **Этапы 10–11** — AdminPanel: входные точки API из декларации, опрос
  discovery раз в 5 с и хранение последнего списка, клиентский серт из env,
  чтение ключей и кластерных метаданных через API, удаление etcd-клиента
  панели — не входят. Код `src/DataCluster.AdminPanel.*`,
  `src/DataCluster.StartupPanel.*`, `arch/adminpanel/**` не меняется (кроме
  строки 111 `arch/adminpanel/02-etcd-contract.md` §7, согласуемой задачей
  0 с `09` §5); канон панели в остальном только читается для сверки
  форматов.
- **Этап 12** — харнесс в роли seed целиком; **этап 13** — интеграционная
  приёмка по всем покрытиям §6.2 и приёмочный прогон стартовой панели — не
  входят. В этапе 6 переиспользуются существующие фикстуры
  `EtcdApiFixture`/`EtcdNodeEnvironment` без изменения их бюджета и
  устройства.
- **Не меняются**: `EtcdNodeApiAuthMiddleware` и `ApiTrustSlot` (секция
  `/api/admin-panel/*` и CN `adminpanel` уже разрешены middleware этапа 4);
  `DiscoveryHandler`, `PutEtcdConfigHandler`, `EffectiveConfig`,
  `PasswordHandler`, `EtcdNode.Core/**`, `EtcdNodeOptionsProvider`,
  `Options.cs`; `Shared.*` кроме аддитивного `Kv.Version` и маппинга
  `version` в `EtcdGateway`; `AdminPanel.*`, `StartupPanel.*`, `deploy/**`,
  `docker/**`.
- Не вводятся: новые ключи etcd, новые доменные метрики, новые численные
  бюджеты/таймауты, новые фоновые циклы, health-пробы, кэш чтения ключей,
  новые маршруты `/api/etcd/*` или `/api/s3worker/*`, изменение `/api/restart`
  (уже удалён), P/Invoke.
- Секция `/api/s3worker/*` (задел `feat-s3worker`) и roadmap `t04`–`t06`
  (включая сужение списка разрешённых префиксов) — вне этапа 6.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Все задачи §5 выполнены в порядке графа (задача 0 → 1 → 2 → 3 → 4 → 5).
2. Канон обновлён ДО кода (задача 0): `arch/etcdnode/07-api.md` §2,
   `arch/etcdnode/09-api-sections.md` §5, `arch/etcdnode/08-operability.md`
   §4 и строка 111 `arch/adminpanel/02-etcd-contract.md` §7 обновлены ровно
   в объёме задачи 0; остальные документы `arch/**` не меняются.
3. В коде: все 6 маршрутов `/api/admin-panel/*` реализованы в `ApiModule`
   с кодами и телами §3; обработчики `AdminPanelKeysHandler`,
   `AdminPanelClusterHandler`, `AdminPanelKeyPolicy` созданы;
   `AdminPanelKeyPolicy.AllowAll` разрешает все валидные префиксы;
   redaction по §3.2; `Kv.Version` и маппинг `EtcdGateway` добавлены;
   `Program.cs` и оба тест-хоста регистрируют новые зависимости;
   middleware не изменён.
4. Тесты: `DataCluster.Shared.Etcd.UnitTests` — 126 passed / 0 failed / 0
   skipped (состав не менялся, расширены существующие проверки `Version`);
   `DataCluster.EtcdNode.UnitTests` — 491 passed / 0 failed / 0 skipped
   (база 469: +9 `AdminPanelKeysHandlerTests`, +6
   `AdminPanelClusterHandlerTests`, +7 `AdminPanelRouteTests`);
   `DataCluster.EtcdNode.IntegrationTests` — 92 passed / 0 failed / 0 skipped
   (база 77: +5 `AdminPanelConfigEndpointTests`, +6
   `AdminPanelKeysEndpointTests`, +4 `AdminPanelClusterEndpointTests`;
   `ApiSectionsTests` 7 тестов обновлены без изменения счётчика); остальные
   юнит-серии без изменений счётчиков (Shared.Core 70, Shared.Docker 82,
   Shared.Metrics 28, AdminPanel 96, StartupPanel 110).
5. Гейт EtcdNode-кода пройден на свежем Release: Release-сборка
   (`dotnet build src/DataCluster.slnx -c Release`) — 0 ошибок / 0
   предупреждений (`TreatWarningsAsErrors`) → юнит-серии `--no-build` →
   `DataCluster.E2ePrepare` (три образа) → интеграционная серия EtcdNode
   `--no-build` — отдельными командами, env-префикс при команде, полные
   логи в файлы `/tmp/datacluster-stage6-checks`, зачистка и телеметрия по
   AGENTS.md/TESTS.md, скипов нет.
6. Границы диффа: ровно пути из §6 п.1 (4 файла `arch/`, 8 файлов
   `src/`-продакшна, 11 тестовых файлов, план этапа и отчёт ревью).
   `src/DataCluster.EtcdNode.Core/**`, `src/DataCluster.AdminPanel.*/**`,
   `src/DataCluster.StartupPanel.*/**`, `deploy/**`, `docker/**`,
   `EtcdNodeApiAuthMiddleware.cs`, `EtcdNodeApiFactory.cs`, `EtcdApiTests.cs`,
   `EtcdNodeEnvironment.cs`, `EtcdMembershipEnvironment.cs`, `Options.cs` не
   меняются.
7. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Исходное состояние и расхождения

### 2.1. Что уже есть в коде (вход этапа 6, HEAD `b81e26c`)

- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (124 строки):
  - комментарий класса (строки 10–16) перечисляет 5 маршрутов и 4 метки
    (`put-etcd-config`, `get-config`, `password`, `discovery-nodes`);
  - `PUT /api/etcd/config` — строки 25–45, метрика `put-etcd-config`
    (строка 43); коды 200/400/409/503;
  - `GET /api/etcd/config` — строки 50–55, метрика `get-config` (строка 53);
  - `GET /api/discovery/nodes` — строки 61–72, метрика `discovery-nodes`
    (строка 70);
  - `POST /api/etcd/stop` — строки 77–81, метрика не инкрементируется;
  - `POST /api/etcd/password` — строки 87–113, метрика `password` (строка
    111);
  - маршрутов `/api/admin-panel/*` нет: с валидным сертом CN `adminpanel`
    middleware пропускает запрос, маршрутизации нет → 404 (это ожидание
    зафиксировано в `ApiSectionsTests` тест 2, строки 46–64).
- `src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs` (190
  строк): секция `admin-panel` уже распознаётся `SectionOf` (строки
  148–163), требуется CN `adminpanel` (строка 122), чужой CN → 403
  (строки 126–131), без серта → 401 (строки 75–80), неизвестный раздел →
  404 (строки 110–115). **Этап 6 middleware не меняет.**
- `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` (16 строк): счётчик
  `etcdnode_api_operations_total{operation,code}` (строки 8–15); комментарий
  перечня операций (строка 12) — `put-etcd-config | get-config | password |
  discovery-nodes`.
- `src/DataCluster.EtcdNode.App/Program.cs`: регистрация `EtcdGateway` с
  `EtcdCredentialStore` и HttpClient etcd с таймаутом 7.5 с — строки
  102–108; `EtcdApiMetrics` — строка 206; `PutEtcdConfigHandler` — строки
  207–208; `DiscoveryHandler` — строки 209–210; `MapWorkerApi()` — строка
  370; `EtcdNodeApiAuthMiddleware` — строка 367; `localEndpoints =
  ["http://localhost:2379"]` — строка 33.
- `src/DataCluster.EtcdNode.App/Api/Operations/PutEtcdConfigHandler.cs` (112
  строк): `PutEtcdConfigRequest(int Nodes)` — строка 11;
  `EtcdQuorumGuardException` — строки 14–15; `EtcdConfigValidationException`
  — строка 18; `HandleAsync` — строки 32–83 (валидация 0..7 — строки 34–36,
  гвард кворума `external + N ≥ 3` — строки 40–45, RMW `/etcd/config` по
  `mod_revision` — строки 47–82, запись txn на клиентский URL лидера etcd —
  строки 68–78). Готов к переиспользованию для
  `PUT /api/admin-panel/config` без изменений.
- `src/DataCluster.EtcdNode.App/Api/Operations/EffectiveConfig.cs` (51
  строка): `EtcdNodeEffectiveConfig.From(EtcdNodeOptions)` — строки 11–50;
  тело без секретов/TLS/endpoints. Готово к переиспользованию для
  `GET /api/admin-panel/config`.
- `src/DataCluster.EtcdNode.App/Api/Operations/DiscoveryHandler.cs` (57
  строк): образец обработчика через `IEtcdGateway`; не меняется.
- `src/DataCluster.Shared.Etcd/Client/IEtcdGateway.cs` (159 строк):
  `RangeAsync(endpoint, prefix, ct)` — строка 11; `StatusAsync(endpoint,
  ct)` — строка 38 (возвращает `EtcdStatusPayload`); `MemberListAsync` —
  строка 41; `AlarmAsync` — строка 66.
- `src/DataCluster.Shared.Etcd/Client/Kv.cs` (4 строки):
  `record Kv(string Key, string Value, ulong ModRevision)` — **поля
  `Version` нет**.
- `src/DataCluster.Shared.Etcd/Client/EtcdModels.cs` (32 строки):
  `EtcdStatusPayload(string? Version, long? DbSizeBytes, ulong?
  LeaderMemberId, ulong? RaftIndex, ulong? RaftTerm, ulong? Revision)` —
  строки 6–12; `EtcdMember(ulong Id, string? Name, IReadOnlyList<string>
  PeerUrls, IReadOnlyList<string> ClientUrls, bool IsLearner = false)` —
  строки 16–21; `EtcdAlarm(ulong MemberId, EtcdAlarmType Type)` — строка 24;
  `EtcdAlarmType { None = 0, NoSpace = 1, Corrupt = 2 }` — строки 27–32.
- `src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs` (790 строк):
  - `RangeAsync` — строки 106–114, маппит `RangeResponse.kvs` в
    `Kv(Key, Value, ModRevision)` без `version`; DTO `RangeKv` — строки
    608–618 (есть `key`, `value`, `mod_revision`, нет `version`);
  - `GetAsync` — строки 116–125, также без `version`;
  - `StatusAsync` — строки 264–271, анонимный вызов
    `/v3/maintenance/status` (без токена, `10-etcd-auth.md` §2), маппит
    `Version`, `DbSizeBytes`, `LeaderMemberId`, `RaftIndex`, `RaftTerm`,
    `Revision`;
  - `MemberListAsync` — строки 273–280, маппит `Id`, `Name`, `PeerUrls`,
    `ClientUrls`, `IsLearner`;
  - `AlarmAsync` — строки 325–332, маппит `MemberId` и `Type`;
  - JSON-опции `NumberHandling = AllowReadingFromString` (строки 87–90):
    protojson int64 (`mod_revision`, `version`, `dbSize`, `leader`,
    `raftTerm`) читаются из строк.
- `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs`:
  `CertKey = "/workers/api_tls/etcdnode"` — строка 13; `ClientCertKey =
  "/workers/api_tls/clients/etcdnode"` — строка 18; `LocalEndpoint =
  "http://localhost:2379"` — строка 19.
- Тесты на базе `b81e26c`:
  - `UnitTests/App/PasswordHandlerTests.cs`: `StartHost` (строки 57–136)
    регистрирует обработчики `MapWorkerApi` (строки 104–117: `EtcdNodeOptionsProvider`,
    `PutEtcdConfigHandler`, `DiscoveryHandler`, `NodeStopProcess`,
    `PasswordHandler`); 12 тестов. **После добавления маршрутов панели без
    регистрации новых обработчиков `DfaMatcher` упадёт → 500 на всех
    запросах; файл правится точечно.**
  - `UnitTests/App/DiscoveryRouteTests.cs`: `StartHostAsync` (строки 30–78)
    регистрирует `EtcdApiMetrics`, `DiscoveryHandler`, `EtcdNodeOptionsProvider`,
    `PutEtcdConfigHandler`, `NodeStopProcess`, `PasswordHandler`; 2 теста.
    **Аналогично правится точечно.**
  - `UnitTests/App/ApiSectionsMiddlewareTests.cs` (306 строк, 30 тестов):
    заглушки маршрутов (строки 54–61), включая `GET /api/admin-panel/config`
    и `POST /api/admin-panel/keys`; матрица CN × путь (строки 67–98) уже
    проверяет 403/200 для этих заглушек. **Не меняется** (middleware не
    меняется; заглушки покрывают секцию).
  - `UnitTests/Fakes/FakeEtcdGateway.cs` (154 строки): `RangeAsync` (строки
    35–47) создаёт `Kv(p.Key, p.Value, Revision)` без `Version`; `GetAsync`
    (строки 49–51) также; `StatusAsync` (строки 129–131) всегда возвращает
    `EtcdStatusPayload(null, null, null, null, null, null)`; `MemberListAsync`
    (строки 133–134) возвращает `Members`; `AlarmAsync` (строки 146–147)
    всегда пустой список; `Members` (строка 25) — только список. Для юнитов
    панели фейк расширяется аддитивно (см. задачи 2–3), существующие
    значения по умолчанию сохраняют поведение старых тестов.
  - `UnitTests/App/PutEtcdConfigHandlerTests.cs` (168 строк) — 5+ тестов
    семантики PUT config; не меняется.
  - `IntegrationTests/Api/EtcdApiFixture` (`EtcdNodeApiFactory.cs` строки
    118–144): голый etcd (`EtcdMembershipEnvironment(enableAuth: false)`),
    WAF-хост `EtcdNodeApiFactory` (`AllowInsecureHttp`, без TLS/middleware-
    авторизации), `IEtcdGateway` заменён на `LocalhostRewritingGateway`
    (строки 50–115): рерайтят `http://localhost:2379` и
    `http://etcd-seed:2379` на динамический `EtcdEndpoint` фикстуры.
    **Не меняется.**
  - `IntegrationTests/Docker/EtcdMembershipEnvironment.cs`: контейнер etcd с
    `--name=etcd-seed`, `--advertise-client-urls=http://etcd-seed:2379`
    (строки 77–96); динамический host-порт; телеметрия
    `/tmp/datacluster-etcdm-it-*`. **Не меняется.**
  - `IntegrationTests/Api/EtcdApiTests.cs` (173 строки, 11 тестов) — WAF
    семантика `/api/etcd/config` (200/400/409/503), stop, legacy routes;
    не меняется. Обратить внимание: тесты мутируют общий ключ
    `/etcd/config` в `EtcdApiFixture`; новые WAF-тесты config обязаны
    восстанавливать исходное значение ключа в `finally`.
  - `IntegrationTests/Api/ApiSectionsTests.cs` (180 строк, 7 тестов):
    - тест 1 `EtcdNodeCert_EtcdSection_200_AdminPanelSection_403` (строки
      31–44) — CN `etcdnode`: `GET /api/etcd/config` 200, `GET
      /api/admin-panel/config` 403;
    - тест 2 `AdminPanelCert_AdminPanelSection_404NoOps_EtcdSection_403`
      (строки 48–64) — CN `adminpanel`: `GET /api/admin-panel/config`
      **ожидает 404** («stage 4 has no admin-panel operations yet»);
      `/api/etcd/*` → 403; **обновляется** на 200 и проверки новых операций;
    - тест 3 `NoClientCert_ClosedApi_401_OpenZone_Not401_403` (строки
      68–85) — без серта `GET /api/admin-panel/config` → 401; discovery →
      200; расширяется проверкой новых операций панели → 401;
    - тесты 4–7 (строки 89–179) — неизвестный CN, s3worker, legacy routes,
      discovery; не меняются.
  - `IntegrationTests/EtcdNodeEnvironment.cs`: живой контур из 3 узлов
    `node1`, `node2`, `node3` (`ETCDNODE_NODE_NAME`, строки 109–112;
    advertise client URL `http://{name}:2379`, строка 109), mTLS-клиенты
    `CreateApiClient` (строка 161), `CreateApiClientWithCert` (строка 192),
    CA контура (`ApiCaPem/ApiCaKeyPem`), auth включён и пароль роздан
    (строки 243–265). **Не меняется**; живой тест maintenance ходит по
    `http://node1/2/3:2379` внутри docker-сети.
- База гейтов после этапа 5 (журнал `/tmp/datacluster-stage5-checks/`,
  .NET 10; коммит `b81e26c` — перевод на .NET 11 и документация, состав
  тестов не менял): Release-сборка 0 ошибок / 0 предупреждений; юнит-серии
  Shared.Etcd 126, EtcdNode 469, Shared.Core 70, Shared.Docker 82,
  Shared.Metrics 28, AdminPanel 96, StartupPanel 110; `DataCluster.E2ePrepare`
  — три образа (~39 с); интеграция EtcdNode 77 passed / 0 failed / 0
  skipped (~4 м 42 с). Ожидаемый фактический вывод .NET 11 (MTP) — строка
  `Passed!  - Failed:     0, Passed: N, Skipped:     0, Total: N, Duration:
  ... - <dll> (net11.0)` и `EXIT=0` в логе.

### 2.2. Что переделывается, переносится, добавляется

| Объект на базе `b81e26c` | Действие этапа 6 | Задача |
|---|---|---|
| `arch/etcdnode/07-api.md` §2 (строки 47–52, 94–116) | строка 47: `GET /api/admin-panel/config` — код `200` (без 503); тела `keys`, `members`, `alarms`, `maintenance` дополняются точными правилами валидации/форматов/порядка/503 | 0 |
| `arch/etcdnode/09-api-sections.md` §5 (строки 73–88) | точные правила redaction: какие поля вырезаются по ключам, компактная JSON-сериализация, не-JSON-объект → `error` без значения, фиксированный текст ошибки | 0 |
| `arch/etcdnode/08-operability.md` §4 (строки 95–100) | перечень меток `operation` счётчика, включая 6 новых меток панели | 0 |
| `arch/adminpanel/02-etcd-contract.md` §7 (строка 111) | строка «битый JSON»: `{"key","error"}` только для секретного значения, не являющегося JSON-объектом; несекретный битый JSON — raw base64 и ошибка парсинга панели | 0 |
| `src/DataCluster.Shared.Etcd/Client/Kv.cs` | `Kv` получает `ulong Version = 0` (необязательный параметр, обратная совместимость) | 1 |
| `src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs` | `RangeAsync`/`GetAsync` читают и маппят `version` из ответа etcd; `RangeKv` получает `Version` | 1 |
| `src/tests/DataCluster.Shared.Etcd.UnitTests/EtcdGatewayTests.cs` | существующие `Range_DecodesBase64Kvs`/`Get_SingleKey_DecodesKvOrNull` расширяются полем `version` (без изменения числа тестов) | 1 |
| `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeyPolicy.cs` | создаётся: список разрешённых префиксов (на этапе 1 — `AllowAll` = `["/"]`) | 2 |
| `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` | создаётся: `AdminPanelKeysRequest`, `AdminPanelKeysValidationException`, `AdminPanelKeysResponse`, `AdminPanelKeyItem`, `HandleAsync` с валидацией, фильтрацией политики, чтением через gateway, дедупликацией/сортировкой, redaction | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` | аддитивно: `Revision`/`Version`, `RangeRequests`; затем (задача 3) `MemberListError`, `AlarmError`, `Alarms`, `MemberListEndpoints`, `AlarmEndpoints`, `StatusEndpoints`, `StatusHandler`, `StatusPayload` | 2, 3 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` | создаётся: 9 юнит-фактов обработчика `keys` | 2 |
| `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelClusterHandler.cs` | создаётся: DTO/обработчик `MembersAsync`, `AlarmsAsync`, `MaintenanceAsync` | 3 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelClusterHandlerTests.cs` | создаётся: 6 юнит-фактов обработчика cluster | 3 |
| `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | 6 маршрутов `/api/admin-panel/*`, метрики, комментарий класса | 4 |
| `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` | только комментарий строки 12: перечень операций += 6 меток панели | 4 |
| `src/DataCluster.EtcdNode.App/Program.cs` | регистрация `AdminPanelKeyPolicy.AllowAll`, `AdminPanelKeysHandler`, `AdminPanelClusterHandler` после `DiscoveryHandler` | 4 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs` | только регистрация новых зависимостей в `StartHost`; 12 сценариев без изменений | 4 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs` | только регистрация новых зависимостей в `StartHostAsync`; 2 сценария без изменений | 4 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelRouteTests.cs` | создаётся: 7 юнит-тестов маршрутов/метрик на Kestrel-хосте | 4 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelConfigEndpointTests.cs` | создаётся: 5 WAF-тестов config (включая `GET` при мёртвом etcd → 200) | 4 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelKeysEndpointTests.cs` | создаётся: 6 WAF-тестов keys/redaction | 4 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelClusterEndpointTests.cs` | создаётся: 4 WAF-теста cluster | 4 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs` | тесты 1–3: CN `adminpanel` на всех операциях панели, CN `etcdnode` → 403, без серта → 401; счётчик 7 без изменений | 4 |
| `EtcdNodeApiAuthMiddleware.cs`, `EtcdNodeApiFactory.cs`, `EtcdApiTests.cs`, `EtcdNodeEnvironment.cs`, `EtcdMembershipEnvironment.cs`, `Options.cs`, `DataCluster.EtcdNode.Core/**`, `AdminPanel.*`, `StartupPanel.*`, `deploy/**`, `docker/**` | не меняются | — |

### 2.3. Расхождения канона, закрываемые задачей 0

Канон этапа 6 в основном уже приведён к итоговому состоянию этапами 1–2
(секция панели и CN `adminpanel` — `09` §2; маршруты и тела — `07` §2;
redaction — `09` §5; контракт потребителя — `arch/adminpanel/02-etcd-contract.md`
§1–§3, §6–§7). При сверке на HEAD `b81e26c` выявлены недомолвки и
противоречия, которые задача 0 фиксирует в каноне **до кода** (spec-first):

1. **`GET /api/admin-panel/config` и код 503.** Таблица `07-api.md` §2
   (строка 47) перечисляет для `GET /api/admin-panel/config` коды `200, 503`,
   хотя тело — тот же эффективный конфиг, что `GET /api/etcd/config`, и
   читается из текущего снапшота `EtcdNodeOptionsProvider` без обращений к
   etcd (строка 43 для `GET /api/etcd/config` уже исправлена этапом 4 на
   `200`; `EffectiveConfig.cs` не делает etcd-вызовов). Задача 0 исправляет
   строку 47 на `200`: 503 у `GET /api/admin-panel/config` недостижим.
   `PUT /api/admin-panel/config` сохраняет `200, 400, 409, 503` (строка 48).
2. **`POST /api/admin-panel/keys` — валидация, список разрешённых,
   дедупликация, формат элементов и redaction.** `07-api.md` §2 (строки
   104–110) задаёт общую форму, но не фиксирует: что отсутствующее поле
   `prefixes`, `null`, пустой элемент/без ведущего `/` — 400; что
   неразрешённые префиксы не читаются и не попадают в ответ; что пустой
   результат — 200 `{"items":[]}`; что `value_b64` — base64 UTF-8 байтов
   значения **после** redaction; что `mod_revision`/`version` — из KV etcd;
   что несекретное невалидное значение отдаётся как есть (raw base64), а
   не-JSON-объект для ключа, требующего redaction, — элемент `{"key","error"}`
   без метаданных. `09-api-sections.md` §5 (строки 73–88) не фиксирует
   точный матчинг ключей redaction (точный `/workers/api_tls/etcdnode`,
   точный `clients/adminpanel` без redaction, любой другой ключ под
   `/workers/api_tls/clients/`), удаление полей из JSON-объекта с
   сохранением остальных и компактную сериализацию UTF-8, а также
   фиксированный текст `error`. Задача 0 дописывает эти правила в `07` §2
   и `09` §5 (без дублирования: форма ответа — в `07`, правила redaction —
   в `09`).
3. **`GET /api/admin-panel/cluster/*` — форматы, порядок, частичный отказ
   maintenance.** `07-api.md` §2 (строки 111–116) задаёт JSON-формы, но не
   фиксирует: hex `id`/`member_id` — нижний регистр без ведущих нулей;
   отсутствующее `name` члена — `""`; порядок members/maintenance — по
   числовому `id`, alarms — по `member_id`, затем по типу; для maintenance
   `endpoint` — `http://<name>:2379`, статус — анонимный
   `maintenance/status` (`10` §2), `leader` — сравнение `LeaderMemberId` с
   `id` члена, отсутствующие поля статуса → `""`/`0`, отказ статуса
   отдельного члена — `reachable=false` и `errors` с сообщением ошибки в
   ответе 200 (не 503), ошибка чтения member list — 503; член с пустым
   `name` — `endpoint=""`, статус не запрашивается, `reachable=false`,
   `errors=["member name is empty"]`. Задача 0 дописывает это в `07` §2.
4. **Метки операций счётчика.** `08-operability.md` §4 (строки 95–100)
   называет счётчик `etcdnode_api_operations_total{operation,code}`, но не
   перечисляет значения `operation` для операций панели. Задача 0
   фиксирует перечень: `put-etcd-config`, `get-config`, `admin-get-config`,
   `admin-put-config`, `admin-keys`, `admin-cluster-members`,
   `admin-cluster-alarms`, `admin-cluster-maintenance`, `password`,
   `discovery-nodes`; `code` — фактический код ответа обработчика; `POST
   /api/etcd/stop` не учитывается. `EtcdApiMetrics.Track` не меняет
   сигнатуру.
5. **`arch/adminpanel/02-etcd-contract.md` §7 — «битый JSON».** Строка 111
   (`| битый JSON | элемент {"key","error"} в ответе keys ... |`) без
   оговорки относит любой битый JSON к `{"key","error"}`, тогда как новое
   правило `09` §5 и `07` §2 (п. 2) отдаёт `{"key","error"}` только для
   значения, которое обязательно редактировать (секретный ключ), и не
   является JSON-объектом; несекретный битый JSON возвращается как есть
   (raw base64). Задача 0 уточняет строку 111: `{"key","error"}` — только
   для редактируемого секретного значения, не являющегося JSON-объектом;
   несекретный битый JSON приходит raw base64 и разбирается панелью как
   ошибка парсинга. Это устраняет противоречие канона потребителя с `09`
   §5; код панели этапов 10–11 не меняется.

Остальной канон этапа 6 (`07` §1, §3–§4; `09` §1–§4, §6–§7; `00` §1, §7;
`08` §5, §7; `10` §2, §5, §8; `arch/adminpanel/**`, кроме строки 111
`02-etcd-contract.md` §7, которая правится задачей 0) уже соответствует
цели и в этапе 6 НЕ меняется. В `docs/**` этап 6 меняет только этот план
(`stage-6/plan.md`; отчёт ревью `stage-6/review.md` пишет ревьюер); спека,
черновик и планы этапов 1–5 не правятся.

### 2.4. Расхождения вне этапа 6 (не дефекты этапа 6)

- AdminPanel на базе `b81e26c` всё ещё читает etcd напрямую и не вызывает
  `/api/admin-panel/*` (кроме существующего прокси `PUT /api/etcd/config`
  панели, который ведёт в секцию `etcd` — путь панели меняется на этапе
  11): по спеке §5.2/§7 переход панели на API — этапы 10–11. Код и тесты
  AdminPanel (96) в этапе 6 не меняются; серверные форматы сверяются с
  `arch/adminpanel/02-etcd-contract.md` §1–§3, §6–§7.
- Этап 7 (политика контейнеров и серт) не входит; этап 6 не меняет
  выпуск/передачу сертов, только редактирует их значения в `keys`.
- Этапы 8–9, 12–13 не входят; харнесс/фикстуры этапа 6 переиспользуют
  существующие без изменений.

## 3. Контрактные решения плана

### 3.1. Матрица маршрутов `/api/admin-panel/*`

Канон — `07-api.md` §2, `09-api-sections.md` §2, §5–§6; middleware этапа 4
не меняется (CN `adminpanel` уже пропускается, чужой CN — 403, без серта —
401, проверка CN до обработчика).

| Метод+путь | Тело запроса | Успех 200 | Ошибки | Метка `operation` |
|---|---|---|---|---|
| `GET /api/admin-panel/config` | — | `EtcdNodeEffectiveConfig.From(provider.Current)` (то же, что `GET /api/etcd/config`) | — (503 недостижим; канон исправлен задачей 0) | `admin-get-config` |
| `PUT /api/admin-panel/config` | `{"nodes":N}` | `{"nodes":N}` после записи `/etcd/config` | 400 `Validation failed` (N вне 0..7), 409 `Unsafe membership` (external+N<3), 503 `Etcd unavailable` (отказ etcd/RMW-гонка) | `admin-put-config` |
| `POST /api/admin-panel/keys` | `{"prefixes":[...]}` | `{"items":[...]}` | 400 `Validation failed` (нет/пустой `prefixes`, пустой/нестроковый элемент или без ведущего `/`), 503 `Etcd unavailable` (ошибка любого `RangeAsync`) | `admin-keys` |
| `GET /api/admin-panel/cluster/members` | — | `{"members":[...]}` | 503 `Etcd unavailable` (ошибка `MemberListAsync`) | `admin-cluster-members` |
| `GET /api/admin-panel/cluster/alarms` | — | `{"alarms":[...]}` | 503 `Etcd unavailable` (ошибка `AlarmAsync`) | `admin-cluster-alarms` |
| `GET /api/admin-panel/cluster/maintenance` | — | `{"members":[...]}` (200 даже при `reachable=false` отдельных членов) | 503 `Etcd unavailable` (ошибка `MemberListAsync`) | `admin-cluster-maintenance` |

Детали:

- Все `ProblemDetails` 400/409/503 — с теми же `title`/`detail`, что у
  существующих маршрутов (`Validation failed`/`Unsafe membership`/`Etcd
  unavailable`, `detail` — `result.Error.Message`). Секретов в текстах
  ошибок нет: `EtcdGateway` не логирует пароль и не включает его в URL;
  ошибки redaction имеют фиксированный текст без значения.
- `PUT /api/admin-panel/config` вызывает тот же singleton
  `PutEtcdConfigHandler` (чтения — локально, txn — на клиентский URL лидера
  etcd); `GET` — тот же `EtcdNodeEffectiveConfig` и
  `EtcdNodeOptionsProvider`. Новых обработчиков config нет.
- `POST /api/admin-panel/keys` читает **локальный** etcd агента
  (`EtcdDomainKeys.LocalEndpoint`) через внедрённый singleton
  `IEtcdGateway` с кредами `EtcdCredentialStore`; в WAF-хосте
  `LocalhostRewritingGateway` рерайтят `http://localhost:2379` на etcd
  фикстуры. В живом узле gateway уже аутентифицирован root-паролем.
- `cluster/*` читают локальный etcd через тот же gateway:
  `MemberListAsync(LocalEndpoint)`, `AlarmAsync(LocalEndpoint)`,
  `StatusAsync("http://<name>:2379")` для maintenance (статус — анонимный
  по `10` §2). В WAF-фикстуре единственный член — `etcd-seed`, его endpoint
  `http://etcd-seed:2379` уже рерайтится `LocalhostRewritingGateway`; в
  живом контуре имена `node1/2/3` резолвятся внутри docker-сети.
- `metrics.Track(operation, GetStatusCode(response))` вызывается один раз в
  каждом новом маршруте после формирования ответа; 401/403/404 отдаёт
  middleware до обработчика и в счётчик не попадают (как у существующих
  маршрутов).

### 3.2. `POST /api/admin-panel/keys`: валидация, чтение, redaction

- **Запрос**: `{"prefixes":["..."]}`; тип `AdminPanelKeysRequest(JsonElement[]?
  Prefixes)` (как в сниппете задачи 2: `JsonElement[]?` позволяет отличить
  нестроковый/`null` элемент от строки и вернуть 400 из обработчика, а не
  полагаться на привязку модели minimal API). Валидация в обработчике до
  любых обращений к etcd: `Prefixes` отсутствует/`null`/пустой массив →
  400; любой элемент не строкового JSON-типа (`null`, число, объект, массив
  и т. п.), пустая строка или строка без ведущего `/` → 400. Дубликаты
  запрошенных префиксов схлопываются; порядок чтения — порядок первого
  появления.
- **Список разрешённых**: `AdminPanelKeyPolicy` хранит список префиксов
  разрешения; `AllowAll` = `["/"]`. Префикс запроса разрешён, если
  начинается с любого разрешённого (`StartsWith(..., Ordinal)`). На этапе 6
  разрешены все валидные префиксы (`/` — корень). Неразрешённые префиксы
  отбрасываются до чтения (в etcd не уходят, в ответ не попадают); если
  после фильтрации читать нечего — 200 `{"items":[]}` без вызовов gateway.
  Сужение списка — roadmap `t06`; redaction от политики не зависит.
- **Чтение**: для каждого разрешённого уникального префикса —
  `await gateway.RangeAsync(EtcdDomainKeys.LocalEndpoint, prefix, ct)`;
  ошибка любого чтения → `Result.Failed` с тем же `Error` → 503. Ключи из
  всех ответов складываются в `SortedDictionary<string, Kv>(Ordinal)` по
  `kv.Key` — пересечение префиксов не даёт дублей, порядок ответа — по
  ключу по возрастанию (`Ordinal`), не зависит от порядка ответа gateway.
- **Элемент значения**:
  `{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}`.
  `value_b64` — `Convert.ToBase64String(Encoding.UTF8.GetBytes(redacted))`;
  `mod_revision` — `kv.ModRevision`; `version` — `kv.Version` (из etcd).
  Поля с `null` не сериализуются (`JsonIgnoreCondition.WhenWritingNull`).
- **Redaction** (`TryRedact`):
  - ключ ровно `/workers/api_tls/etcdnode` (`EtcdDomainKeys.CertKey`) —
    из JSON-объекта удаляются поля `key_pem` и `client_ca_key_pem`;
    остальные поля (`cert_pem`, `client_ca_pem`, `updated_unix`,
    `updated_by`, …) сохраняются;
  - ключ ровно `/workers/api_tls/clients/adminpanel` — redaction нет,
    значение возвращается как есть (свой серт и ключ панели);
  - любой другой ключ, начинающийся с `/workers/api_tls/clients/` (в том
    числе `/workers/api_tls/clients/etcdnode` и
    `/workers/api_tls/clients/<чужое имя>`) — удаляется поле `key_pem`;
    остальные поля сохраняются;
  - остальные ключи — redaction нет, значение возвращается как есть (в том
    числе невалидный JSON — raw base64 без изменений);
  - для редактируемого ключа значение парсится `JsonDocument.Parse`; если
    это не JSON-объект (битый JSON, массив, строка, число и т. п.) —
    элемент `{"key":"<ключ>","error":"value is not a JSON object; redaction
    required"}` без `value_b64`/`mod_revision`/`version`; текст ошибки
    фиксированный, значение в него не попадает; исключение `JsonException`
    не выходит из обработчика;
  - отредактированный объект сериализуется компактно (`WriteIndented =
    false`) в UTF-8; порядок остальных полей сохраняется порядком входа.
- **Ответ**: `AdminPanelKeysResponse(IReadOnlyList<AdminPanelKeyItem>
  Items)` с `[JsonPropertyName("items")]`; пустой результат — 200
  `{"items":[]}`.

### 3.3. `GET /api/admin-panel/cluster/*`: форматы и семантика

- **members**: `MemberListAsync(LocalEndpoint)`; ошибка → 503. Каждый член:
  `{"id":"<hex>","name":"<имя>","peer_urls":[...],"client_urls":[...],
  "is_learner":<bool>}`. `id` — `member.Id.ToString("x",
  CultureInfo.InvariantCulture)` (нижний регистр, без ведущих нулей; `0` →
  `"0"`); `name` — `member.Name ?? ""`; массивы — `PeerUrls`/`ClientUrls`
  как пришли из gateway; `is_learner` — `IsLearner`. Порядок — по
  числовому `Id` по возрастанию.
- **alarms**: `AlarmAsync(LocalEndpoint)`; ошибка → 503. Каждая тревога:
  `{"member_id":"<hex>","alarm":"NONE|NOSPACE|CORRUPT"}`. `member_id` — тот
  же hex-формат; `alarm` — `Type.ToString().ToUpperInvariant()` (`None` →
  `NONE`, `NoSpace` → `NOSPACE`, `Corrupt` → `CORRUPT`). Порядок — по
  `MemberId` по возрастанию, затем по `(int)Type` (`NONE`, `NOSPACE`,
  `CORRUPT`). Пустой список — 200 `{"alarms":[]}`.
- **maintenance**: `MemberListAsync(LocalEndpoint)`; ошибка → 503. Члены
  обрабатываются по `Id` по возрастанию; для каждого:
  - `endpoint` = `string.IsNullOrWhiteSpace(member.Name) ? "" :
    $"http://{member.Name}:2379"`;
  - пустое/отсутствующее имя: статус не запрашивается, элемент
    `{"id":hex,"endpoint":"","reachable":false,"version":"","db_size":0,
    "leader":false,"raft_term":0,"errors":["member name is empty"]}`;
  - иначе `StatusAsync(endpoint, ct)` (анонимный вызов gateway):
    - успех: `reachable=true`, `version = payload.Version ?? ""`,
      `db_size = payload.DbSizeBytes ?? 0`, `leader =
      payload.LeaderMemberId is { } leader && leader == member.Id`,
      `raft_term = payload.RaftTerm ?? 0`, `errors=[]`;
    - отказ: `reachable=false`, `version=""`, `db_size=0`, `leader=false`,
      `raft_term=0`, `errors=[status.Error?.Message ?? "status unavailable"]`.
  - Ответ 200 `{"members":[...]}` даже при `reachable=false` у отдельных
    членов; 503 только при отказе чтения member list. `ct` передаётся во
    все вызовы gateway.

### 3.4. Метрики `etcdnode_api_operations_total`

- Один счётчик `EtcdApiMetrics` (`Meter` EtcdNode), без новых серий и без
  изменения сигнатуры `Track`.
- Метки `operation`: существующие `put-etcd-config`, `get-config`,
  `password`, `discovery-nodes` + новые `admin-get-config`,
  `admin-put-config`, `admin-keys`, `admin-cluster-members`,
  `admin-cluster-alarms`, `admin-cluster-maintenance` (фиксируются в `08`
  §4 задачей 0 и в комментарии `EtcdApiMetrics.cs` задачей 4).
- `code` — фактический код ответа обработчика: `200`, `400`, `409`, `503`;
  `POST /api/etcd/stop` не учитывается.

### 3.5. Влияние на существующие тесты и фикстуры

| Файл тестов | Изменение | Счётчик |
|---|---|---|
| `Shared.Etcd.UnitTests/EtcdGatewayTests.cs` | `Range_DecodesBase64Kvs` и `Get_SingleKey_DecodesKvOrNull` дополняются `version` в ответе и проверкой `kv.Version` | 0 (126) |
| `UnitTests/App/AdminPanelKeysHandlerTests.cs` (новый) | 9 фактов обработчика `keys` | +9 |
| `UnitTests/App/AdminPanelClusterHandlerTests.cs` (новый) | 6 фактов обработчика cluster | +6 |
| `UnitTests/App/AdminPanelRouteTests.cs` (новый) | 7 фактов маршрутов/метрик на Kestrel-хосте | +7 |
| `UnitTests/App/PasswordHandlerTests.cs` | только регистрация `AdminPanelKeyPolicy.AllowAll`, `AdminPanelKeysHandler`, `AdminPanelClusterHandler` в `StartHost`; 12 сценариев без изменений | 0 |
| `UnitTests/App/DiscoveryRouteTests.cs` | только регистрация тех же зависимостей в `StartHostAsync`; 2 сценария без изменений | 0 |
| `UnitTests/App/ApiSectionsMiddlewareTests.cs` | не меняется (заглушки секции уже есть) | 0 (30) |
| `UnitTests/Fakes/FakeEtcdGateway.cs` | аддитивное расширение (см. задачи 2–3) | 0 |
| `IntegrationTests/Api/AdminPanelConfigEndpointTests.cs` (новый, WAF `EtcdApiFixture`) | 5 фактов config | +5 |
| `IntegrationTests/Api/AdminPanelKeysEndpointTests.cs` (новый, WAF `EtcdApiFixture`) | 6 фактов keys/redaction | +6 |
| `IntegrationTests/Api/AdminPanelClusterEndpointTests.cs` (новый, WAF `EtcdApiFixture`) | 4 факта cluster | +4 |
| `IntegrationTests/Api/ApiSectionsTests.cs` | тесты 1–3 расширены на все операции панели; тест 2: 404 → 200/400/200 | 0 (7) |
| `IntegrationTests/Api/EtcdApiTests.cs` | не меняется (11 WAF) | 0 |
| `IntegrationTests/Api/EtcdNodeApiFactory.cs`, `EtcdNodeEnvironment.cs`, `EtcdMembershipEnvironment.cs`, остальные интеграционные тесты | не меняются | 0 |

### 3.6. Счётчики тестов по шагам

| Точка | EtcdNode.UnitTests | EtcdNode.IntegrationTests | Shared.Etcd.UnitTests | Прочие юнит-серии |
|---|---|---|---|---|
| База `b81e26c` | 469 | 77 | 126 | 70 / 82 / 28 / 96 / 110 |
| После задачи 0 | 469 | 77 | 126 | без изменений |
| После задачи 1 | 469 | 77 | 126 (2 существующих теста расширены) | без изменений |
| После задачи 2 | 478 (469 + 9) | 77 | 126 | без изменений |
| После задачи 3 | 484 (478 + 6) | 77 | 126 | без изменений |
| После задачи 4 | 491 (484 + 7) | 92 (77 + 5 + 6 + 4) — полный прогон в задаче 5 | 126 | без изменений |
| После задачи 5 | 491 | 92 | 126 | 70 / 82 / 28 / 96 / 110 |

Арифметика: `469 + 9 + 6 + 7 = 491`; `77 + 5 + 6 + 4 = 92`;
`ApiSectionsTests`: 7 без изменения счётчика; `PasswordHandlerTests`: 12;
`DiscoveryRouteTests`: 2; `ApiSectionsMiddlewareTests`: 30; `EtcdApiTests`:
11.

## 4. Карта «спека → задачи»

| Пункт спеки / канона | Требование | Задачи этапа 6 | Вне этапа 6 |
|---|---|---|---|
| §7 «Этап 6» | `/api/admin-panel/config` (GET/PUT), `/keys` (префиксы + список разрешённых), `/cluster/*` (members, alarms, maintenance) | 0–5 (весь объём) | — |
| §4.1 | Модель секций: `/api/admin-panel/*` — админ-панель; `/api/etcd/*` — EtcdNode; s3worker — задел | 4 (маршруты только в секции панели; middleware этапа 4 не меняется), 4 (CN-проверки живого `ApiSectionsTests`) | этап 7/`feat-s3worker` |
| §4.2 | Авторизация по CN: `adminpanel` → только секция панели; чужой CN/секция — 403; без серта — 401; панель только в `/api/admin-panel/*` | 4 (живые проверки CN `adminpanel`/`etcdnode`/без серта на всех операциях; middleware не изменён) | этапы 10–11 (клиент панели ходит только в свою секцию) |
| §4.3 | Раскладка операций панели: 6 маршрутов с указанными телами/кодами | 0 (канон тел/кодов), 2 (`keys`), 3 (`cluster/*`), 4 (`config` + маршруты/DI/метрики + тесты) | `/api/s3worker/*` — задел |
| §4.4 | Discovery — открытая зона; панель больше не читает `/etcd/api/*` напрямую | — (этап 5 уже принят; discovery не меняется) | этапы 10–11 (панель использует discovery вместо `/etcd/api/*`), 13 |
| §4.5 | Панель не имеет доступа к etcd; `POST /api/admin-panel/keys`: точные префиксы, фильтрация по списку разрешённых (пока все ключи), чтение агентом из etcd, отдача данных; кластерные метаданные — отдельные операции из кластерных API etcd | 0 (правила `keys`), 1 (`version` в KV), 2 (`keys` + политика + redaction + юниты), 4 (WAF/живые тесты), 5 (гейты) | этапы 10–11 (панель вызывает `keys`/`cluster/*`), 13 (приёмка) |
| §5.2 | Чтение панели через `keys` и `/cluster/*`; запись config через `PUT /api/admin-panel/config`; эффективный конфиг — `GET /api/admin-panel/config`; панель не вызывает старт/стоп | 0, 4 (серверные маршруты config/keys/cluster) | этапы 10–11 (перевод AdminPanel на API, удаление etcd-клиента), 13 |
| §6.2 «Секции и авторизация» | CN `adminpanel` → `/api/admin-panel/*` разрешена, чужая секция — 403, без серта — 401; открытые зоны не меняются | 4 (обновление `ApiSectionsTests` тесты 1–3; `ApiSectionsMiddlewareTests` без изменений) | этап 13 (общая приёмка) |
| §6.2 «Чтение ключей панелью» | Фильтрация по префиксам (пока список = все ключи); кластерные метаданные | 0, 1, 2, 3, 4, 5 (юниты, WAF, живой CN; redaction §09 §5) | этапы 10–11 (потребитель), 13 |
| §6.3 | Юнит-серии EtcdNode/панелей; `E2ePrepare` три образа → интеграция на свежем Release | 5 (Release 0/0, юниты 126/491/70/82/28/96/110, E2ePrepare, интеграция 92/0/0, зачистка) | этап 13 (приёмочный прогон стартовой панели) |
| `07-api.md` §2 (строки 47–52, 94–116) | Коды и тела 6 операций панели; redaction-ссылка | 0 (уточнения/исправление кода GET config), 2, 3, 4 | — |
| `09-api-sections.md` §2, §5–§6 | CN `adminpanel`; redaction секретов; коды/запреты | 0 (точные правила redaction), 2 (redaction), 4 (CN-тесты, 401/403/404 не меняются) | — |
| `08-operability.md` §4 | Счётчик `etcdnode_api_operations_total{operation,code}` — операции API по эндпоинтам и фактическим кодам | 0 (перечень меток), 4 (`ApiModule`, комментарий `EtcdApiMetrics`, `AdminPanelRouteTests`) | — |
| `arch/adminpanel/02-etcd-contract.md` §1–§3, §6–§7 | Транспорт панели — только API; читаемые ключи через `keys`; кластерные метаданные через `/cluster/*`; мутации config через `PUT /api/admin-panel/config`; «битый JSON» согласован с `09` §5 | 0 (сверка форматов и строка 111), 2, 3, 4 (серверная сторона контракта) | этапы 10–11 (реализация потребителя в AdminPanel), 13 |
| `00-etcd-contract.md` §1, §7 | Форматы ключей `/etcd/*`, `/workers/api_tls/**`, `/settings/**`; redaction серверного/клиентского сертов | 0, 2 (redaction по ключам), 4 (WAF на реальном etcd) | этап 7 (передача серта через env), 10–11 |
| `10-etcd-auth.md` §2, §5, §8 | Вызовы etcd агента с кредами root; maintenance status — без auth; пароль не логируется/не возвращается | 2, 3, 4 (gateway с кредами; `StatusAsync` анонимный), 5 (проверка секретов) | — |
| `07-api.md` §3 | Discovery не меняется | — | этап 5 принят |
| §1.3 «Вне объёма» | s3worker/pg, `/settings/**` из UI, утилизация, сужение префиксов, восстановление из бэкапа | — | roadmap `t04`–`t06`, `feat-s3worker`, будущие задачи |
| §7 «Этапы 7–13» | Политика контейнеров/серт, StartupPanel, AdminPanel, харнесс, приёмка | — | этапы 7–13 |

## 5. Задачи

Порядок и параллельность:

- **Задача 0** — первой, последовательно (канон до кода, spec-first).
- **Задача 1** — после задачи 0: аддитивное `Kv.Version` в `Shared.Etcd` и
  маппинг `version` в `EtcdGateway` (нужно для `version` в ответе `keys`).
- **Задача 2** — после задачи 1: `AdminPanelKeyPolicy`,
  `AdminPanelKeysHandler` и 9 юнит-фактов; аддитивное расширение
  `FakeEtcdGateway` (Range/Version/Revision).
- **Задача 3** — после задачи 2: `AdminPanelClusterHandler` и 6
  юнит-фактов; аддитивное расширение `FakeEtcdGateway` (members/alarms/
  status).
- **Задача 4** — после задачи 3: маршруты `/api/admin-panel/*` в
  `ApiModule`, DI в `Program.cs` и двух тест-хостах, метрики, 7 юнит-тестов
  маршрутов, 15 WAF-интеграционных тестов, обновление `ApiSectionsTests`.
- **Задача 5** — после задачи 4: сквозная сверка, гейты §6, зачистка.

Параллельных задач нет: задачи 2 и 3 обе расширяют `FakeEtcdGateway` и
сходятся в задаче 4 (общий `ApiModule`/`Program.cs`); задача 4 использует
типы из задач 1–3. Одновременно исполняется не более одной задачи; тяжёлые
прогоны (сборка/интеграция/E2E) — строго по очереди.

Строки файлов указаны по базовому коммиту `b81e26c`; для файлов,
изменяемых предыдущими задачами, указаны текстовые якоря. Каждая задача
исполняется своим субагентом; коммиты делает лид после приёмки задачи
(исполнитель не коммитит), не смешивая задачи. Правки после ревью —
точечные, тем же субагентом, что писал план/код (TASKS.md §6–§7).

### Задача 0 — уточнения канона операций панели (spec-first), первой

**Цель:** зафиксировать в каноне до кода недомолвки и противоречия контракта
операций `/api/admin-panel/*` (код `GET /api/admin-panel/config`, валидация и
формат `keys`, правила redaction, форматы/порядок/частичный отказ
`cluster/*`, метки счётчика, согласование «битого JSON» в контракте
потребителя), не меняя остальной канон.

**Файлы:**
- `arch/etcdnode/07-api.md` (строки 47, 104–116);
- `arch/etcdnode/09-api-sections.md` (строки 75–88);
- `arch/etcdnode/08-operability.md` (строки 95–100);
- `arch/adminpanel/02-etcd-contract.md` (строка 111, §7).

**Не менять:** `arch/etcdnode/{00-etcd-contract.md,01-agent.md,06-node-supervision.md,10-etcd-auth.md}`,
`arch/adminpanel/{01-architecture.md,03-panels.md,README.md}`,
`arch/startup-panel/**`, `docs/superpowers/**/spec.md`,
`docs/superpowers/**/draft.md`, планы этапов 1–5, любой код `src/**`.

**Точный состав изменений:**

1. В `arch/etcdnode/07-api.md` §2 в таблице эндпоинтов (строка 47) заменить
   ```
   | `GET /api/admin-panel/config` | эффективный конфиг (подраздел «Эффективный конфиг») | 200, 503 |
   ```
   на
   ```
   | `GET /api/admin-panel/config` | эффективный конфиг (подраздел «Эффективный конфиг») | 200 |
   ```
   (тот же эффективный конфиг, что `GET /api/etcd/config`; читается из
   текущего снапшота `EtcdNodeOptionsProvider` без etcd-обращений, 503
   недостижим). Остальные строки таблицы (включая `PUT
   /api/admin-panel/config` — `200, 400, 409, 503`) не меняются.
2. В `arch/etcdnode/07-api.md` §2 в подразделе «Тела операций» (строки
   104–110) заменить пункт `POST /api/admin-panel/keys` на:
   ```
   - `POST /api/admin-panel/keys`: тело —
     `{"prefixes":["/etcd/config","/etcd/nodes/","/etcd/snapshots","/settings/services/","/settings/adminpanel/","/settings/docker/network","/workers/api_tls/"]}`;
     `prefixes` — непустой массив непустых строк, каждая начинается с `/`
     (отсутствующее поле, `null`, пустой массив, пустая строка, `null`- или
     нестроковый элемент, префикс без ведущего `/` — 400). Запрошенные
     префиксы фильтруются по списку разрешённых: на этапе 1 разрешены все
     ключи (любой валидный префикс с ведущим `/`; сужение — roadmap `t06`);
     неразрешённые префиксы не читаются и в ответ не попадают. Каждый
     разрешённый префикс читается из локального etcd агента
     (`http://localhost:2379`) через gateway агента с его кредами; ошибка
     любого чтения — 503. Ответ — `{"items":[…]}`, элементы — по всем
     прочитанным ключам, ключи при пересечении префиксов не дублируются,
     порядок — по ключу (`Ordinal`). Элемент —
     `{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}`
     (`value_b64` — base64 UTF-8 байтов значения после redaction;
     `mod_revision` и `version` — из KV etcd) либо
     `{"key":"<ключ>","error":"<причина>"}` (без `value_b64`,
     `mod_revision`, `version`) для значения, которое обязательно надо
     редактировать, но которое не является JSON-объектом (redaction —
     [09-api-sections.md](09-api-sections.md) §5). Несекретные значения
     возвращаются как есть (в том числе невалидный JSON — raw base64).
     Пустой результат — 200 и `{"items":[]}`.
   ```
3. В `arch/etcdnode/07-api.md` §2 в подразделе «Тела операций» (строки
   111–116) заменить три пункта `cluster/members`, `cluster/alarms`,
   `cluster/maintenance` на:
   ```
   - `GET /api/admin-panel/cluster/members`:
     `{"members":[{"id":"<hex>","name":"<имя>","peer_urls":["..."],"client_urls":["..."],"is_learner":<bool>}]}`;
     `id` — шестнадцатеричная запись ID члена в нижнем регистре без ведущих
     нулей; отсутствующее `name` — `""`; массивы URL — как в member list;
     порядок элементов — по числовому `id` по возрастанию; чтение — из
     локального etcd агента через gateway агента, ошибка чтения — 503.
   - `GET /api/admin-panel/cluster/alarms`:
     `{"alarms":[{"member_id":"<hex>","alarm":"NONE|NOSPACE|CORRUPT"}]}`;
     `member_id` — тот же hex-формат; `alarm` — имя типа тревоги etcd;
     порядок — по `member_id` по возрастанию, затем по типу тревоги
     (`NONE`, `NOSPACE`, `CORRUPT`); чтение — локальный etcd через gateway,
     ошибка — 503; пустой список — 200 и `{"alarms":[]}`.
   - `GET /api/admin-panel/cluster/maintenance`:
     `{"members":[{"id":"<hex>","endpoint":"http://<имя>:2379","reachable":<bool>,"version":"<версия>","db_size":<int>,"leader":<bool>,"raft_term":<int>,"errors":["..."]}]}`;
     список членов читается из локального etcd агента; члены — по `id` по
     возрастанию; `endpoint` — `http://<имя>:2379` по `name` члена; статус
     каждого члена запрашивается через gateway агента (`maintenance/status`
     без аутентификации — [10-etcd-auth.md](10-etcd-auth.md) §2).
     `reachable=true` — статус получен: `version` — `version` статуса (при
     отсутствии `""`), `db_size` — `dbSize` (при отсутствии `0`), `leader`
     — `LeaderMemberId == id` члена, `raft_term` — `raftTerm` (при
     отсутствии `0`), `errors` — `[]`. `reachable=false` — статус не
     получен: `version=""`, `db_size=0`, `leader=false`, `raft_term=0`,
     `errors` — одна строка с сообщением ошибки. Член с пустым/отсутствующим
     `name`: `endpoint=""`, статус не запрашивается, `reachable=false`,
     `version=""`, `db_size=0`, `leader=false`, `raft_term=0`,
     `errors=["member name is empty"]`. Ошибка чтения списка членов — 503;
     отказ статуса отдельного члена — не 503, а `reachable=false` в ответе
     200.
   ```
   Ссылки — только соседние документы уровня 3 (`09-api-sections.md`,
   `10-etcd-auth.md`), уже присутствующие в документе; дублирования правил
   redaction нет — в `07` только ссылка на `09` §5.
4. В `arch/etcdnode/09-api-sections.md` §5 (строки 75–88) заменить абзац
   «Redaction выполняется по JSON-полям значения…» (строки 84–88) на:
   ```
   Redaction выполняется по JSON-полям значения: ключ
   `/workers/api_tls/etcdnode` — удаляются поля `key_pem` и
   `client_ca_key_pem`; ключ `/workers/api_tls/clients/adminpanel` — redaction
   нет (свой серт и ключ панели); любой другой ключ под
   `/workers/api_tls/clients/` (в том числе `.../clients/etcdnode` и
   `.../clients/<имя>`) — удаляется поле `key_pem`. Остальные поля и их
   значения сохраняются; отредактированный JSON-объект сериализуется
   компактным UTF-8 JSON и кодируется в `value_b64`. Значение, которое
   обязательно надо редактировать, но которое не является JSON-объектом
   (битый JSON, массив, строка, число и т. п.), не отдаётся: элемент
   возвращается как `{"key","error"}` (без `value_b64`, `mod_revision`,
   `version`), чтобы закрытый ключ не утёк; текст `error` фиксированный и
   значения не содержит. Несекретные ключи возвращаются как есть (в том
   числе невалидный JSON — raw base64). Список разрешённых префиксов на
   этапе 1 — все ключи; его сужение — roadmap `t06`, redaction от него не
   зависит.
   ```
   Таблица префиксов redaction (строки 78–82) и вводный абзац (строки
   75–77) сохраняются; уточняется только применение таблицы (точный матчинг,
   остальные поля, не-JSON-объект, raw base64).
5. В `arch/etcdnode/08-operability.md` §4 после абзаца про метрики (после
   строки 100, перед `## 5.`) добавить абзац:
   ```
   Операции счётчика `etcdnode_api_operations_total` (метка `operation`):
   `put-etcd-config`, `get-config`, `admin-get-config`, `admin-put-config`,
   `admin-keys`, `admin-cluster-members`, `admin-cluster-alarms`,
   `admin-cluster-maintenance`, `password`, `discovery-nodes`; метка `code`
   — фактический код ответа обработчика (`200`/`400`/`409`/`503`).
   `POST /api/etcd/stop` не учитывается.
   ```
   Остальные факты `08` §4 не дублировать; метки новых операций — только
   здесь (и в комментарии `EtcdApiMetrics.cs`, задача 4).
6. В `arch/adminpanel/02-etcd-contract.md` §7 (строка 111 таблицы «Обработка
   сбоев») заменить строку
   ```
   | битый JSON | элемент `{"key","error"}` в ответе `keys` ([../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5) |
   ```
   на
   ```
   | битый JSON | только для редактируемого секретного значения (ключа, требующего redaction), не являющегося JSON-объектом, — элемент `{"key","error"}` без `value_b64`; несекретный битый JSON приходит как есть (raw base64) и разбирается панелью как ошибка парсинга ([../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5) |
   ```
   Ссылка на `09` §5 сохраняется (соседний уровень: `arch/adminpanel` →
   `../etcdnode/09-api-sections.md`), остальные строки таблицы и §1–§6
   `02-etcd-contract.md` не меняются. Это согласует канон потребителя с
   правилом `09` §5 и `07` §2: `{"key","error"}` — только для секретного
   значения, не являющегося JSON-объектом; несекретный битый JSON — raw
   base64.

**TDD-фазы (проверки канона):**
- Красная (до правок):
  - `grep -n 'GET /api/admin-panel/config.*200, 503' arch/etcdnode/07-api.md`
    — находит старую строку 47;
  - `grep -n 'не является JSON-объектом\|нестроковый элемент\|member name is empty' arch/etcdnode/07-api.md`
    — пусто (exit 1);
  - `grep -n 'любой другой ключ под\|фиксированный' arch/etcdnode/09-api-sections.md`
    — пусто (exit 1);
  - `grep -n 'admin-cluster-members' arch/etcdnode/08-operability.md` —
    пусто (exit 1);
  - `grep -n 'секретного значения' arch/adminpanel/02-etcd-contract.md` —
    пусто (exit 1; старая строка 111 «битый JSON» без оговорки).
- Зелёная (после правок):
  - `grep -n 'GET /api/admin-panel/config.*200, 503' arch/etcdnode/07-api.md`
    — пусто;
  - `grep -n 'не является JSON-объектом\|нестроковый элемент\|member name is empty' arch/etcdnode/07-api.md`
    — минимум 3 строки в §2;
  - `grep -n 'любой другой ключ под\|фиксированный' arch/etcdnode/09-api-sections.md`
    — обе фразы;
  - `grep -n 'admin-cluster-members\|admin-keys\|admin-put-config' arch/etcdnode/08-operability.md`
    — все три в §4;
  - `grep -n 'секретного значения' arch/adminpanel/02-etcd-contract.md` —
    строка 111 §7 (и/или новые строки таблицы) с оговоркой «только для
    редактируемого секретного значения»; `grep -n 'raw base64'
    arch/adminpanel/02-etcd-contract.md` — строка 111;
  - `git diff --check` — без ошибок; `git diff --stat -- arch/` — ровно
    4 файла: `arch/etcdnode/{07-api.md,08-operability.md,09-api-sections.md}`
    и `arch/adminpanel/02-etcd-contract.md`.

**Негативные/граничные:** не менять `07` §1/§3/§4, `09` §1–§4/§6–§7,
`00`/`01`/`10`, `arch/adminpanel/{01-architecture.md,03-panels.md,README.md}`
и другие строки `02-etcd-contract.md` кроме строки 111; не дублировать
таблицу redaction и формат ответа в двух местах (форма `keys` — в `07`,
правила redaction — в `09`); не вводить новые коды/маршруты/метрики, не
описанные спекой; не менять строку `PUT /api/admin-panel/config` (`200, 400,
409, 503`).

**Проверка:** команды выше; `git status --short` — изменены только четыре
документа `arch/etcdnode/{07-api.md,08-operability.md,09-api-sections.md}` и
`arch/adminpanel/02-etcd-contract.md` (плюс план `stage-6/plan.md`, который
ведёт субагент плана).

**Критерий готовности/провала:** готово — правки внесены в 4 файла канона,
grep-проверки зелёные, ссылки иерархичны, дублирования нет; провал — любая
правка вне четырёх документов, противоречие `07`/`09`/`08`/`02`/спеке или
неоднозначная формулировка.

### Задача 1 — `Kv.Version` и маппинг `version` в `EtcdGateway` (после задачи 0)

**Цель:** дать API-операции `keys` поле `version` из KV etcd: аддитивно
расширить `Kv` необязательным `Version = 0` и читать `version` в
`EtcdGateway.RangeAsync`/`GetAsync`; расширить существующие проверки
`Shared.Etcd.UnitTests` без изменения их числа.

**Файлы:**
- `src/DataCluster.Shared.Etcd/Client/Kv.cs`;
- `src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs`;
- `src/tests/DataCluster.Shared.Etcd.UnitTests/EtcdGatewayTests.cs`.

**Не менять:** `IEtcdGateway.cs`, `EtcdModels.cs`, `DataCluster.EtcdNode.*`,
`AdminPanel.*`, другие тесты `Shared.Etcd`.

**Точный состав изменений:**

1. `Kv.cs` (строка 4) заменить запись на:
   ```csharp
   namespace DataCluster.Shared.Etcd.Client;

   // Декодированная пара KV: gateway снял base64, парсеры работают с plain-строками.
   // Version — поле version KV etcd (нужно API-операции keys панели; значение по
   // умолчанию 0 сохраняет обратную совместимость существующих конструкторов).
   public sealed record Kv(string Key, string Value, ulong ModRevision, ulong Version = 0);
   ```
   Все существующие вызовы `new Kv(key, value, revision)` (52 места в
   `src/**`, включая AdminPanel-тесты) компилируются без изменений: `Version`
   получает `0`.
2. `EtcdGateway.cs`:
   - в `RangeAsync` (строка 112) заменить
     `.Select(k => new Kv(FromB64(k.Key), FromB64(k.Value), k.ModRevision))`
     на
     `.Select(k => new Kv(FromB64(k.Key), FromB64(k.Value), k.ModRevision, k.Version))`;
   - в `GetAsync` (строка 123) — такую же замену;
   - в `RangeKv` (строки 608–618) добавить свойство:
     ```csharp
     [JsonPropertyName("version")]
     public ulong Version { get; set; }
     ```
     (protojson int64 приходит строкой; `Json` с `AllowReadingFromString`
     уже читает `version` в `ulong`; отсутствие поля — `0`).
3. `EtcdGatewayTests.cs`:
   - в `Range_DecodesBase64Kvs` (строки 300–316) ответ заменить на
     `{ "kvs": [ { "key": "L2EvYg==", "value": "dg==", "mod_revision": "42", "version": "7" } ] }`
     и после `kv.ModRevision.Should().Be(42);` добавить
     `kv.Version.Should().Be(7);`;
   - в `Get_SingleKey_DecodesKvOrNull` (строки 56–79) ответ заменить на
     `{"kvs":[{"key":"L2EvYg==","value":"dg==","mod_revision":"42","version":"5"}]}`
     и после `present.Value.ModRevision.Should().Be(42);` добавить
     `present.Value!.Version.Should().Be(5);`.

**TDD-фазы:**
- Красная: сначала внести п. 3 (тесты), `Kv.Version` ещё нет; отдельной
  командой `dotnet build src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release`
  (env-префикс §6, лог `/tmp/datacluster-stage6-checks/red-task1-build.log`)
  — сборка падает компиляцией `error CS1061: 'Kv' does not contain a
  definition for 'Version'`, ожидается ненулевой `EXIT`; `dotnet test` в
  красной фазе не запускается (сборка и тесты — отдельными командами,
  тесты только с `--no-build`).
- Зелёная: внести пп. 1–2; Release-сборка (см. §6, отдельная команда) —
  0 ошибок/0 предупреждений; затем `dotnet test
  src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build`
  — 126 passed / 0 failed / 0 skipped; фильтр `EtcdGatewayTests` зелёный.
  Проверить, что `EtcdNode.UnitTests`/`AdminPanel.UnitTests` собираются
  (аддитивное изменение `Kv`): полный EtcdNode unit на этой задаче — 469
  passed / 0 failed / 0 skipped, AdminPanel — 96.

**Негативные/граничные:** не менять сигнатуры `IEtcdGateway` и
`EtcdModels`; `Version` по умолчанию `0` (старые фейки/конструкторы не
меняются); `RangeAsync`/`GetAsync` не меняют поведение при отсутствии
`version` в ответе etcd (0); не трогать `mod_revision`; `GetAsync` также
маппит `version` (симметрия, тест `Get_SingleKey_DecodesKvOrNull`).

**Проверка:** команды выше; `grep -n 'ulong Version' src/DataCluster.Shared.Etcd/Client/Kv.cs`;
`grep -n 'k.Version' src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs` — 2
совпадения; `grep -n 'JsonPropertyName("version")' src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs`
— 2 (существующий `StatusResponse` + новый `RangeKv`); `git diff --check`.

**Критерий готовности/провала:** готово — `Kv` имеет `Version = 0`,
gateway маппит `version` в обоих чтениях, Shared.Etcd unit 126/0/0, EtcdNode
unit 469/0/0, AdminPanel 96/0/0; провал — сломанная сборка существующих
потребителей `Kv` или потеря/искажение `mod_revision`.

### Задача 2 — `AdminPanelKeyPolicy` и `AdminPanelKeysHandler` + юнит-тесты (после задачи 1)

**Цель:** реализовать `POST /api/admin-panel/keys` на уровне обработчика:
валидация тела, фильтрация префиксов по списку разрешённых, чтение
локального etcd через gateway, дедупликация/порядок, `value_b64`/
`mod_revision`/`version`, redaction секретов и элемент `error` для
нередактируемого значения; покрыть 9 юнит-фактами.

**Файлы:**
- `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeyPolicy.cs`
  (новый);
- `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs`
  (аддитивное расширение Range/Version/Revision);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs`
  (новый).

**Не менять:** `ApiModule.cs`, `Program.cs`, `EtcdApiMetrics.cs`,
`DiscoveryHandler.cs`, `PutEtcdConfigHandler.cs`, `EffectiveConfig.cs`,
`PasswordHandlerTests.cs`, `DiscoveryRouteTests.cs`, `ApiSectionsTests.cs`,
`Shared.*`, `EtcdNode.Core/**`, `AdminPanel.*`, `StartupPanel.*`.

**Точный состав изменений:**

1. `AdminPanelKeyPolicy.cs`:
   ```csharp
   namespace DataCluster.EtcdNode.App.Api.Operations;

   /// <summary>Список разрешённых префиксов чтения ключей панелью
   /// (arch/etcdnode/09-api-sections.md §5): на этапе 1 разрешены все ключи
   /// (любой валидный префикс с ведущим '/'), сужение — roadmap t06.
   /// Redaction от списка не зависит.</summary>
   public sealed class AdminPanelKeyPolicy
   {
       // Один корневой префикс "/" покрывает любой валидный ключ etcd.
       public static AdminPanelKeyPolicy AllowAll { get; } = new(["/"]);

       private readonly IReadOnlyList<string> _allowedPrefixes;

       public AdminPanelKeyPolicy(IReadOnlyList<string> allowedPrefixes)
           => _allowedPrefixes = allowedPrefixes;

       public bool IsAllowed(string prefix)
           => _allowedPrefixes.Any(allowed => prefix.StartsWith(allowed, StringComparison.Ordinal));
   }
   ```
2. `AdminPanelKeysHandler.cs`:
   ```csharp
   using System.Text;
   using System.Text.Json;
   using System.Text.Json.Serialization;
   using DataCluster.EtcdNode.Core.Etcd;
   using DataCluster.Shared.Core;
   using DataCluster.Shared.Etcd.Client;

   namespace DataCluster.EtcdNode.App.Api.Operations;

   // Тело POST /api/admin-panel/keys (arch/etcdnode/07-api.md §2 «Тела операций»):
   // {"prefixes":[...]} — точные префиксы чтения.
   public sealed record AdminPanelKeysRequest(
       [property: JsonPropertyName("prefixes")] JsonElement[]? Prefixes);

   // 400: нет/пустой список, пустой/null/нестроковый элемент или префикс без ведущего '/'.
   public sealed class AdminPanelKeysValidationException(string message) : Exception(message);

   // Ответ POST /api/admin-panel/keys: {"items":[...]} (07-api.md §2).
   public sealed record AdminPanelKeysResponse(
       [property: JsonPropertyName("items")] IReadOnlyList<AdminPanelKeyItem> Items);

   // Элемент ответа: значение (key/value_b64/mod_revision/version) либо ошибка
   // redaction (key/error без значения и метаданных). Null-поля не сериализуются.
   public sealed record AdminPanelKeyItem(
       [property: JsonPropertyName("key")] string Key,
       [property: JsonPropertyName("value_b64")]
       [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ValueB64,
       [property: JsonPropertyName("mod_revision")]
       [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? ModRevision,
       [property: JsonPropertyName("version")]
       [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? Version,
       [property: JsonPropertyName("error")]
       [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error);

   /// <summary>POST /api/admin-panel/keys (arch/etcdnode/07-api.md §2,
   /// 09-api-sections.md §5): валидация префиксов → фильтр политики → чтение
   /// локального etcd через gateway агента с кредами → дедупликация по ключу
   /// и порядок Ordinal → redaction секретов по JSON-полям → элементы
   /// value_b64/mod_revision/version либо error. Ошибка любого чтения — Failed
   /// (503 в ApiModule).</summary>
   public sealed class AdminPanelKeysHandler(
       IEtcdGateway gateway,
       AdminPanelKeyPolicy policy)
   {
       private static readonly JsonSerializerOptions RedactedJson = new()
       {
           WriteIndented = false,
       };

       public async Task<Result<AdminPanelKeysResponse>> HandleAsync(
           AdminPanelKeysRequest request, CancellationToken ct)
       {
           if (request.Prefixes is not { Length: > 0 } requested)
               return Result<AdminPanelKeysResponse>.Failed(new AdminPanelKeysValidationException(
                   "prefixes must be a non-empty array"));

           var prefixes = new List<string>();
           foreach (var element in requested)
           {
               if (element.ValueKind != JsonValueKind.String)
                   return Result<AdminPanelKeysResponse>.Failed(new AdminPanelKeysValidationException(
                       "each prefix must be a non-empty string starting with '/'"));
               var raw = element.GetString();
               if (string.IsNullOrEmpty(raw) || raw[0] != '/')
                   return Result<AdminPanelKeysResponse>.Failed(new AdminPanelKeysValidationException(
                       "each prefix must be a non-empty string starting with '/'"));
               if (policy.IsAllowed(raw) && !prefixes.Contains(raw))
                   prefixes.Add(raw);
           }

           var byKey = new SortedDictionary<string, Kv>(StringComparer.Ordinal);
           foreach (var prefix in prefixes)
           {
               var range = await gateway.RangeAsync(EtcdDomainKeys.LocalEndpoint, prefix, ct);
               if (!range.IsSuccess)
                   return Result<AdminPanelKeysResponse>.Failed(range.Error!);
               foreach (var kv in range.Value)
                   byKey[kv.Key] = kv;
           }

           var items = new List<AdminPanelKeyItem>(byKey.Count);
           foreach (var kv in byKey.Values)
           {
               if (TryRedact(kv.Key, kv.Value, out var redacted, out var error))
               {
                   items.Add(new AdminPanelKeyItem(
                       kv.Key,
                       Convert.ToBase64String(Encoding.UTF8.GetBytes(redacted)),
                       kv.ModRevision,
                       kv.Version,
                       null));
               }
               else
               {
                   items.Add(new AdminPanelKeyItem(kv.Key, null, null, null, error));
               }
           }

           return Result<AdminPanelKeysResponse>.Success(new AdminPanelKeysResponse(items));
       }

       // Redaction по JSON-полям значения (09-api-sections.md §5): серверный серт —
       // key_pem/client_ca_key_pem; чужой клиентский серт — key_pem; свой серт
       // панели (clients/adminpanel) не редактируется. Несекретное значение
       // возвращается как есть (в т.ч. невалидный JSON — raw base64).
       private static bool TryRedact(
           string key, string value, out string redacted, out string? error)
       {
           string[]? forbidden = key switch
           {
               EtcdDomainKeys.CertKey => new[] { "key_pem", "client_ca_key_pem" },
               "/workers/api_tls/clients/adminpanel" => null,
               var k when k.StartsWith("/workers/api_tls/clients/", StringComparison.Ordinal)
                   => new[] { "key_pem" },
               _ => null,
           };
           if (forbidden is null)
           {
               redacted = value;
               error = null;
               return true;
           }

           try
           {
               using var doc = JsonDocument.Parse(value);
               if (doc.RootElement.ValueKind != JsonValueKind.Object)
               {
                   redacted = string.Empty;
                   error = "value is not a JSON object; redaction required";
                   return false;
               }

               var kept = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
               foreach (var property in doc.RootElement.EnumerateObject())
               {
                   if (!forbidden.Contains(property.Name, StringComparer.Ordinal))
                       kept[property.Name] = property.Value.Clone();
               }
               redacted = JsonSerializer.Serialize(kept, RedactedJson);
               error = null;
               return true;
           }
           catch (JsonException)
           {
               redacted = string.Empty;
               error = "value is not a JSON object; redaction required";
               return false;
           }
       }
   }
   ```
   Важно: `TryRedact` не логирует и не возвращает значение в `error`;
   несекретные значения не пересобираются; `RangeAsync` вызывается ровно по
   одному разу на разрешённый уникальный префикс; `ct` передаётся как есть;
   `EtcdDomainKeys.LocalEndpoint` — локальный etcd агента.
3. `FakeEtcdGateway.cs` (аддитивно):
   - заменить `private const ulong Revision = 1;` на свойства
     ```csharp
     public ulong Revision { get; set; } = 1;
     public ulong Version { get; set; } = 1;
     public List<(string Endpoint, string Prefix)> RangeRequests { get; } = [];
     ```
   - в `RangeAsync` после `RangeCalls++;` добавить
     `RangeRequests.Add((endpoint, prefix));`, а `new Kv(p.Key, p.Value,
     Revision)` заменить на `new Kv(p.Key, p.Value, Revision, Version)`;
   - в `GetAsync` `new Kv(key, value, Revision)` заменить на
     `new Kv(key, value, Revision, Version)`.
   Поведение по умолчанию для старых тестов сохраняется (`Revision=1`,
   `Version=1`; старые тесты `Version` не проверяют).
4. `AdminPanelKeysHandlerTests.cs` (namespace
   `DataCluster.EtcdNode.UnitTests.App`; `using System.Text; using
   System.Text.Json; using DataCluster.EtcdNode.App.Api.Operations; using
   DataCluster.EtcdNode.Core.Etcd; using
   DataCluster.EtcdNode.UnitTests.Fakes; using DataCluster.Shared.Core;
   using DataCluster.Shared.Etcd.Client;` + глобальные `FluentAssertions`,
   `Xunit`) — 9 фактов:
   локальный хелпер для запросов:
   ```csharp
   private static AdminPanelKeysRequest Req(params string?[]? prefixes)
       => new(prefixes?.Select(p => p is null ? default : JsonSerializer.SerializeToElement(p)).ToArray());
   ```
   (`JsonElement[]?` в запросе позволяет отличить нестроковый/`null` элемент
   от строки и вернуть 400 из обработчика, а не полагаться на привязку
   модели minimal API; `default`/не-String — невалидный элемент).
   1. `Handle_ReadsRequestedPrefixes_ReturnsSortedDeduplicatedItemsWithMetadata`:
      `var fake = new FakeEtcdGateway(store) { Revision = 42, Version = 7 };`
      store: `/etcd/config` = `{"nodes":2,"created_unix":1}`, `/etcd/other` =
      `x`; запрос `Req("/etcd/", "/etcd/config")`; результат успешен;
      `Items` ровно 2 в порядке `/etcd/config`, `/etcd/other` (дубля
      `/etcd/config` нет); у `/etcd/config`: `ValueB64 ==
      Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"nodes\":2,\"created_unix\":1}"))`,
      `ModRevision == 42`, `Version == 7`, `Error == null`; `fake.RangeCalls
      == 2`, `fake.RangeRequests` все с endpoint
      `EtcdDomainKeys.LocalEndpoint` и префиксами `/etcd/`, `/etcd/config`.
   2. `Handle_EmptyOrInvalidPrefixes_ReturnsValidationFailure_WithoutReadingEtcd`:
      для `Req(null)`, `Req()`, `Req("")`, `Req("etcd/config")`,
      `Req("/etcd", null)`, `Req("/etcd", "x")` и `new
      AdminPanelKeysRequest([JsonSerializer.SerializeToElement(123)])` —
      `IsSuccess == false`, `Error` типа
      `AdminPanelKeysValidationException`, `fake.RangeCalls == 0`.
   3. `Handle_RedactsServerCertSecrets_KeepsCertAndClientCa`: store
      `/workers/api_tls/etcdnode` =
      `{"cert_pem":"CERT","key_pem":"SECRET-KEY","client_ca_pem":"CA","client_ca_key_pem":"SECRET-CA-KEY","updated_unix":1,"updated_by":"etcdnode"}`;
      запрос `Req("/workers/api_tls/etcdnode")`; элемент успешен; декодировать
      `ValueB64` из base64 в UTF-8, `JsonDocument.Parse`: нет свойств
      `key_pem`, `client_ca_key_pem`; есть `cert_pem == "CERT"`,
      `client_ca_pem == "CA"`, `updated_unix == 1`, `updated_by ==
      "etcdnode"`.
   4. `Handle_RedactsOtherClientKey_ButNotAdminPanelOwn`: store
      `/workers/api_tls/clients/adminpanel` =
      `{"cert_pem":"PANEL-CERT","key_pem":"PANEL-KEY"}`,
      `/workers/api_tls/clients/adminpanel-extra` =
      `{"cert_pem":"EXTRA-CERT","key_pem":"EXTRA-KEY"}`,
      `/workers/api_tls/clients/etcdnode` =
      `{"cert_pem":"NODE-CERT","key_pem":"NODE-KEY"}`,
      `/workers/api_tls/clients/other` =
      `{"cert_pem":"OTHER-CERT","key_pem":"OTHER-KEY"}`; запрос
      `Req("/workers/api_tls/clients/")`; декодировать все четыре: у
      `adminpanel` `key_pem == "PANEL-KEY"` и `cert_pem == "PANEL-CERT"`; у
      `adminpanel-extra`, `etcdnode` и `other` свойство `key_pem`
      отсутствует, `cert_pem` сохранён (`"EXTRA-CERT"`, `"NODE-CERT"`,
      `"OTHER-CERT"`). Это ловит ошибочный `StartsWith(".../clients/adminpanel")`:
      `adminpanel-extra` обязан редактироваться.
   5. `Handle_MalformedSecretBearingValue_ReturnsErrorItem_WithoutValue`:
      store `/workers/api_tls/etcdnode` = `{not-json`,
      `/workers/api_tls/clients/other` = `[1,2]`; запрос
      `Req("/workers/api_tls/etcdnode", "/workers/api_tls/clients/other")`;
      оба элемента: `Error` непустой и равен
      `"value is not a JSON object; redaction required"`, `ValueB64 == null`,
      `ModRevision == null`, `Version == null`; в ответе нет base64
      исходного значения.
   6. `Handle_MalformedNonSecretValue_ReturnsRawValueBase64`: store
      `/etcd/config` = `{not-json`; запрос `Req("/etcd/config")`; элемент
      успешен: `ValueB64 == Convert.ToBase64String(Encoding.UTF8.GetBytes("{not-json"))`,
      `Error == null`, метаданные заполнены.
   7. `Handle_AllowedPrefixPolicy_FiltersRequestedPrefixes`: store
      `/etcd/config` = `x`, `/settings/docker/network` = `net`; handler с
      `new AdminPanelKeyPolicy(["/etcd/"])`; запрос `Req("/etcd/config",
      "/settings/docker/network")` → только `/etcd/config`,
      `fake.RangeCalls == 1`, `RangeRequests` только `/etcd/config`; второй
      вызов с `Req("/settings/docker/network")` → успех, `Items` пуст,
      `fake.RangeCalls` остался 1 (неразрешённый префикс не читается).
   8. `Handle_NoMatchingKeys_ReturnsSuccessEmptyItems`: пустой store, запрос
      `Req("/etcd/config")` → успех, `Items` пуст, `RangeCalls == 1`.
   9. `Handle_GatewayFailure_ReturnsFailedWithSameError`: `fake.RangeError =
      new EtcdUnreachableException("etcd down")`; запрос `Req("/etcd/config")`;
      `IsSuccess == false`, `Error` тот же объект (`BeSameAs`).

**TDD-фазы:**
- Красная: создать `AdminPanelKeysHandlerTests.cs` и расширить
  `FakeEtcdGateway.cs` (п. 3) до `AdminPanelKeysHandler.cs`/политики;
  отдельной командой `dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release`
  (env-префикс §6, лог `/tmp/datacluster-stage6-checks/red-task2-build.log`)
  — сборка падает компиляцией `error CS0246: The type or namespace name
  'AdminPanelKeysHandler' could not be found` (и/или `AdminPanelKeyPolicy`),
  ожидается ненулевой `EXIT`; `dotnet test` в красной фазе не запускается.
- Зелёная: создать `AdminPanelKeyPolicy.cs` и `AdminPanelKeysHandler.cs` по
  пп. 1–2; Release-сборка (отдельная команда) 0/0; фильтр
  `AdminPanelKeysHandlerTests` — 9 passed / 0 failed / 0 skipped; полный
  `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build`
  — 478 passed / 0 failed / 0 skipped (469 + 9).

**Негативные/граничные:** невалидный JSON в несекретном ключе не роняет
обработчик (raw base64); не-JSON-объект в секретном ключе — `error` без
значения; `clients/adminpanel` — единственный клиент без redaction;
`clients/adminpanel-extra` и `clients/etcdnode` редактируются; `Version`
передаётся из `Kv`; `null`-элемент массива `prefixes` — 400; пересечение
префиксов не дублирует ключ; порядок ответа явный `Ordinal`; при отказе
gateway ошибка не теряется; в `error`/логах нет значения.

**Проверка:** фильтр 9 passed; `grep -n 'LocalEndpoint\|TryRedact\|key_pem\|client_ca_key_pem\|clients/adminpanel\|SortedDictionary\|value is not a JSON object'
src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` — все
элементы; `grep -n 'class AdminPanelKeyPolicy\|AllowAll\|IsAllowed' .../AdminPanelKeyPolicy.cs`;
`git diff --check`; `git status --short` — только файлы задачи 2 (и
документы этапа).

**Критерий готовности/провала:** готово — 9 фактов зелёные, полный EtcdNode
unit 478/0/0, Shared.Etcd 126/0/0; провал — утечка секрета в `value_b64`/
`error`, неверный код/порядок/дедупликация, падение существующих юнитов или
изменение файлов вне списка.

### Задача 3 — `AdminPanelClusterHandler` + юнит-тесты (после задачи 2)

**Цель:** реализовать `members`, `alarms`, `maintenance` на уровне
обработчика: чтение локального etcd через gateway, форматы/порядок по
`07-api.md` §2, частичный отказ maintenance (`reachable=false` в 200),
ошибка member list/alarms — `Failed` (503 в `ApiModule`); покрыть 6
юнит-фактами.

**Файлы:**
- `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelClusterHandler.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs`
  (аддитивное расширение members/alarms/status);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelClusterHandlerTests.cs`
  (новый).

**Не менять:** `ApiModule.cs`, `Program.cs`, `EtcdApiMetrics.cs`,
`AdminPanelKeyPolicy.cs`, `AdminPanelKeysHandler.cs`, `AdminPanelKeysHandlerTests.cs`,
`Shared.*`, `EtcdNode.Core/**`, `AdminPanel.*`, `StartupPanel.*`.

**Точный состав изменений:**

1. `AdminPanelClusterHandler.cs`:
   ```csharp
   using System.Globalization;
   using System.Text.Json.Serialization;
   using DataCluster.EtcdNode.Core.Etcd;
   using DataCluster.Shared.Core;
   using DataCluster.Shared.Etcd.Client;

   namespace DataCluster.EtcdNode.App.Api.Operations;

   // Ответы GET /api/admin-panel/cluster/* (arch/etcdnode/07-api.md §2
   // «Тела операций»): имена полей фиксированы каноном.
   public sealed record AdminPanelMembersResponse(
       [property: JsonPropertyName("members")] IReadOnlyList<AdminPanelMemberItem> Members);

   public sealed record AdminPanelMemberItem(
       [property: JsonPropertyName("id")] string Id,
       [property: JsonPropertyName("name")] string Name,
       [property: JsonPropertyName("peer_urls")] IReadOnlyList<string> PeerUrls,
       [property: JsonPropertyName("client_urls")] IReadOnlyList<string> ClientUrls,
       [property: JsonPropertyName("is_learner")] bool IsLearner);

   public sealed record AdminPanelAlarmsResponse(
       [property: JsonPropertyName("alarms")] IReadOnlyList<AdminPanelAlarmItem> Alarms);

   public sealed record AdminPanelAlarmItem(
       [property: JsonPropertyName("member_id")] string MemberId,
       [property: JsonPropertyName("alarm")] string Alarm);

   public sealed record AdminPanelMaintenanceResponse(
       [property: JsonPropertyName("members")] IReadOnlyList<AdminPanelMaintenanceMemberItem> Members);

   public sealed record AdminPanelMaintenanceMemberItem(
       [property: JsonPropertyName("id")] string Id,
       [property: JsonPropertyName("endpoint")] string Endpoint,
       [property: JsonPropertyName("reachable")] bool Reachable,
       [property: JsonPropertyName("version")] string Version,
       [property: JsonPropertyName("db_size")] long DbSize,
       [property: JsonPropertyName("leader")] bool Leader,
       [property: JsonPropertyName("raft_term")] ulong RaftTerm,
       [property: JsonPropertyName("errors")] IReadOnlyList<string> Errors);

   /// <summary>Кластерные метаданные секции панели (07-api.md §2):
   /// members/alarms/maintenance читают локальный etcd через gateway агента
   /// с кредами; maintenance опрашивает статус каждого члена по
   /// http://&lt;имя&gt;:2379 анонимным maintenance/status (10-etcd-auth.md §2).
   /// Ошибка member list/alarms — Failed (503 в ApiModule); отказ статуса
   /// отдельного члена — reachable=false в успешном ответе 200.</summary>
   public sealed class AdminPanelClusterHandler(IEtcdGateway gateway)
   {
       public async Task<Result<AdminPanelMembersResponse>> MembersAsync(CancellationToken ct)
       {
           var list = await gateway.MemberListAsync(EtcdDomainKeys.LocalEndpoint, ct);
           if (!list.IsSuccess)
               return Result<AdminPanelMembersResponse>.Failed(list.Error!);
           var members = list.Value
               .OrderBy(m => m.Id)
               .Select(m => new AdminPanelMemberItem(
                   Hex(m.Id),
                   m.Name ?? string.Empty,
                   m.PeerUrls,
                   m.ClientUrls,
                   m.IsLearner))
               .ToList();
           return Result<AdminPanelMembersResponse>.Success(new AdminPanelMembersResponse(members));
       }

       public async Task<Result<AdminPanelAlarmsResponse>> AlarmsAsync(CancellationToken ct)
       {
           var alarms = await gateway.AlarmAsync(EtcdDomainKeys.LocalEndpoint, ct);
           if (!alarms.IsSuccess)
               return Result<AdminPanelAlarmsResponse>.Failed(alarms.Error!);
           var items = alarms.Value
               .OrderBy(a => a.MemberId)
               .ThenBy(a => (int)a.Type)
               .Select(a => new AdminPanelAlarmItem(
                   Hex(a.MemberId),
                   a.Type.ToString().ToUpperInvariant()))
               .ToList();
           return Result<AdminPanelAlarmsResponse>.Success(new AdminPanelAlarmsResponse(items));
       }

       public async Task<Result<AdminPanelMaintenanceResponse>> MaintenanceAsync(CancellationToken ct)
       {
           var list = await gateway.MemberListAsync(EtcdDomainKeys.LocalEndpoint, ct);
           if (!list.IsSuccess)
               return Result<AdminPanelMaintenanceResponse>.Failed(list.Error!);

           var members = new List<AdminPanelMaintenanceMemberItem>();
           foreach (var member in list.Value.OrderBy(m => m.Id))
           {
               var endpoint = string.IsNullOrWhiteSpace(member.Name)
                   ? string.Empty
                   : $"http://{member.Name}:2379";
               if (endpoint.Length == 0)
               {
                   members.Add(new AdminPanelMaintenanceMemberItem(
                       Hex(member.Id), endpoint, false, string.Empty, 0, false, 0,
                       ["member name is empty"]));
                   continue;
               }

               var status = await gateway.StatusAsync(endpoint, ct);
               if (!status.IsSuccess)
               {
                   members.Add(new AdminPanelMaintenanceMemberItem(
                       Hex(member.Id), endpoint, false, string.Empty, 0, false, 0,
                       [status.Error?.Message ?? "status unavailable"]));
                   continue;
               }

               var payload = status.Value;
               members.Add(new AdminPanelMaintenanceMemberItem(
                   Hex(member.Id),
                   endpoint,
                   true,
                   payload.Version ?? string.Empty,
                   payload.DbSizeBytes ?? 0,
                   payload.LeaderMemberId is { } leader && leader == member.Id,
                   payload.RaftTerm ?? 0,
                   []));
           }

           return Result<AdminPanelMaintenanceResponse>.Success(new AdminPanelMaintenanceResponse(members));
       }

       private static string Hex(ulong id) => id.ToString("x", CultureInfo.InvariantCulture);
   }
   ```
2. `FakeEtcdGateway.cs` (аддитивно, поверх задачи 2):
   - свойства:
     ```csharp
     public Exception? MemberListError { get; set; }
     public Exception? AlarmError { get; set; }
     public List<EtcdAlarm> Alarms { get; } = [];
     public List<string> MemberListEndpoints { get; } = [];
     public List<string> AlarmEndpoints { get; } = [];
     public List<string> StatusEndpoints { get; } = [];
     public Func<string, Result<EtcdStatusPayload>>? StatusHandler { get; set; }
     public EtcdStatusPayload StatusPayload { get; set; } =
         new(null, null, null, null, null, null);
     ```
   - `StatusAsync` заменить на:
     ```csharp
     public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
     {
         StatusEndpoints.Add(endpoint);
         return Task.FromResult(StatusHandler is { } handler
             ? handler(endpoint)
             : Result<EtcdStatusPayload>.Success(StatusPayload));
     }
     ```
   - `MemberListAsync`:
     ```csharp
     public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
     {
         MemberListEndpoints.Add(endpoint);
         return Task.FromResult(MemberListError is { } error
             ? Result<IReadOnlyList<EtcdMember>>.Failed(error)
             : Result<IReadOnlyList<EtcdMember>>.Success(Members.ToList()));
     }
     ```
   - `AlarmAsync`:
     ```csharp
     public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
     {
         AlarmEndpoints.Add(endpoint);
         return Task.FromResult(AlarmError is { } error
             ? Result<IReadOnlyList<EtcdAlarm>>.Failed(error)
             : Result<IReadOnlyList<EtcdAlarm>>.Success(Alarms.ToList()));
     }
     ```
   Значения по умолчанию сохраняют поведение существующих тестов (пустой
   список членов/тревог, успешный пустой статус).
3. `AdminPanelClusterHandlerTests.cs` (namespace
   `DataCluster.EtcdNode.UnitTests.App`; `using DataCluster.EtcdNode.App.Api.Operations;
   using DataCluster.EtcdNode.Core.Etcd;
   using DataCluster.EtcdNode.UnitTests.Fakes; using DataCluster.Shared.Core;
   using DataCluster.Shared.Etcd.Client;` + глобальные `FluentAssertions`,
   `Xunit`) — 6 фактов:
   1. `Members_MapsAndSortsById_HexLowercase`: `fake.Members` = члены с
      `Id=0x100` (`Name="c"`, peer/client URL), `Id=0x1a` (`Name=null`,
      `IsLearner=true`), `Id=0x0b` (`Name="b"`); `MembersAsync(ct)` успешен;
      `Members` в порядке id `0x0b`, `0x1a`, `0x100`; `Id` строки `"b"`,
      `"1a"`, `"100"`; `Name` `"b"`, `""`, `"c"`; массивы URL сохранены;
      `IsLearner` только у `0x1a` true; `fake.MemberListEndpoints` равен
      `[EtcdDomainKeys.LocalEndpoint]`.
   2. `Members_GatewayFailure_ReturnsFailedWithSameError`: `fake.MemberListError
      = new EtcdHttpException("http://localhost:2379", 503, "down")`;
      `MembersAsync` → `IsSuccess == false`, `Error` тот же объект.
   3. `Alarms_MapsTypesAndSorts_ByMemberIdThenType`: `fake.Alarms` =
      `(0x10, Corrupt)`, `(0x2, NoSpace)`, `(0x2, None)`, `(0x1, NoSpace)`;
      `AlarmsAsync` успешен; `Alarms` в порядке `(0x1, NOSPACE)`, `(0x2,
      NONE)`, `(0x2, NOSPACE)`, `(0x10, CORRUPT)`; `MemberId` строки `"1"`,
      `"2"`, `"2"`, `"10"`; `Alarm` строки `"NOSPACE"`, `"NONE"`,
      `"NOSPACE"`, `"CORRUPT"`; `fake.AlarmEndpoints` равен
      `[EtcdDomainKeys.LocalEndpoint]`.
   4. `Alarms_GatewayFailure_ReturnsFailedWithSameError`: `fake.AlarmError =
      new EtcdUnreachableException("etcd down")`; `AlarmsAsync` → `Failed`
      с тем же объектом ошибки.
   5. `Maintenance_ProbesEachMemberStatus_ReportsReachableAndErrors`:
      `fake.Members` = `(Id=2, Name="node2", ...)`, `(Id=1, Name="node1",
      ...)`, `(Id=3, Name="", ...)`, `(Id=4, Name="node4", ...)`;
      `fake.StatusHandler = endpoint => endpoint switch { "http://node1:2379"
      => Result<EtcdStatusPayload>.Success(new EtcdStatusPayload("3.5.21", 2048, 1, 10, 5, 7)),
      "http://node2:2379" => Result<EtcdStatusPayload>.Failed(new EtcdUnreachableException("down")),
      "http://node4:2379" => Result<EtcdStatusPayload>.Success(new EtcdStatusPayload("3.5.21", 1024,
      1, 11, 5, 8)), _ => throw new InvalidOperationException(endpoint) }`;
      `MaintenanceAsync` успешен; `Members` в порядке id 1,2,3,4:
      - id1: `Endpoint=="http://node1:2379"`, `Reachable==true`, `Version=="3.5.21"`,
        `DbSize==2048`, `Leader==true`, `RaftTerm==5`, `Errors` пуст;
      - id2: `Endpoint=="http://node2:2379"`, `Reachable==false`, `Version==""`,
        `DbSize==0`, `Leader==false`, `RaftTerm==0`, `Errors == ["down"]`;
      - id3: `Endpoint==""`, `Reachable==false`, `Version==""`, `DbSize==0`,
        `Leader==false`, `RaftTerm==0`, `Errors == ["member name is empty"]`;
      - id4: `Endpoint=="http://node4:2379"`, `Reachable==true`, `Leader==false`
        (статусный лидер 1 ≠ id4), `DbSize==1024`, `RaftTerm==5`;
      `fake.MemberListEndpoints == [EtcdDomainKeys.LocalEndpoint]`;
      `fake.StatusEndpoints` содержит ровно `http://node1:2379`,
      `http://node2:2379`, `http://node4:2379` (для пустого имени статус не
      запрашивался).
   6. `Maintenance_MemberListFailure_ReturnsFailedWithSameError`:
      `fake.MemberListError = new EtcdUnreachableException("etcd down")`;
      `MaintenanceAsync` → `Failed` с тем же объектом ошибки;
      `StatusEndpoints` пуст.

**TDD-фазы:**
- Красная: создать `AdminPanelClusterHandlerTests.cs` и расширить
  `FakeEtcdGateway.cs` (п. 2) до `AdminPanelClusterHandler.cs`;
  отдельной командой `dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release`
  (env-префикс §6, лог `/tmp/datacluster-stage6-checks/red-task3-build.log`)
  — сборка падает компиляцией `error CS0246: The type or namespace name
  'AdminPanelClusterHandler' could not be found`, ожидается ненулевой `EXIT`;
  `dotnet test` в красной фазе не запускается.
- Зелёная: создать `AdminPanelClusterHandler.cs` по п. 1; Release-сборка
  0/0; фильтр — 6 passed / 0 failed / 0 skipped; полный EtcdNode unit —
  484 passed / 0 failed / 0 skipped (469 + 9 + 6).

**Негативные/граничные:** hex в нижнем регистре без ведущих нулей; `null`
`Name` → `""`; порядок members/maintenance по числовому id (не по строке);
alarms — по id, затем по типу; `leader` сравнивается с id члена (не просто
`LeaderMemberId != null`); отказ статуса одного члена не роняет ответ и не
превращается в 503; пустое имя не вызывает `StatusAsync`; ошибка member
list/alarms сохраняет тот же `Error`; `StatusAsync` вызывается с
`http://<name>:2379`, а не с `LocalEndpoint`.

**Проверка:** фильтр 6 passed; `grep -n 'LocalEndpoint\|http://\|MemberListAsync\|AlarmAsync\|StatusAsync\|member name is empty\|OrderBy'
src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelClusterHandler.cs` —
все элементы; `git diff --check`; `git status --short` — только файлы
задачи 3 (и документы этапа).

**Критерий готовности/провала:** готово — 6 фактов зелёные, полный EtcdNode
unit 484/0/0; провал — неверный порядок/hex/leader, падение на пустом имени,
потеря ошибки gateway, изменение файлов вне списка.

### Задача 4 — маршруты `/api/admin-panel/*`, DI, метрики, юнит-маршруты, WAF и живой CN (после задачи 3)

**Цель:** подключить обработчики к HTTP API: 6 маршрутов в `ApiModule` с
кодами/телами §3 и метками §3.4; регистрация в `Program.cs` и тест-хостах;
7 юнит-фактов маршрутов/метрик; 15 WAF-интеграционных фактов; обновление
живого `ApiSectionsTests` (404 → 200/400/200, CN/401 на всех операциях
панели). Middleware не меняется.

**Файлы:**
- `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (маршруты, комментарий);
- `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` (комментарий строки 12);
- `src/DataCluster.EtcdNode.App/Program.cs` (регистрация после `DiscoveryHandler`);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs`
  (регистрация в `StartHost`);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs`
  (регистрация в `StartHostAsync`);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelRouteTests.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelConfigEndpointTests.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelKeysEndpointTests.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelClusterEndpointTests.cs`
  (новый);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`
  (тесты 1–3).

**Не менять:** `EtcdNodeApiAuthMiddleware.cs`, `ApiTrustSlot.cs`,
`TlsEndpoints.cs`, `ApiSectionsMiddlewareTests.cs`, `EtcdApiTests.cs`,
`EtcdNodeApiFactory.cs`, `EtcdNodeEnvironment.cs`,
`EtcdMembershipEnvironment.cs`, `PasswordEndpointTests.cs`, `MtlsApiTests.cs`,
`Api/Operations/{AdminPanelKeyPolicy,AdminPanelKeysHandler,AdminPanelClusterHandler,DiscoveryHandler,PutEtcdConfigHandler,EffectiveConfig,PasswordHandler}.cs`
(кроме уже созданных в задачах 2–3), `FakeEtcdGateway.cs`, `Shared.*`,
`EtcdNode.Core/**`, `AdminPanel.*`, `StartupPanel.*`, `deploy/**`,
`docker/**`, `Options.cs`.

**Точный состав изменений:**

1. `ApiModule.cs`:
   - обновить комментарий класса (строки 10–16): перечислить 6 новых
     маршрутов `/api/admin-panel/*` и 6 новых меток `admin-get-config`,
     `admin-put-config`, `admin-keys`, `admin-cluster-members`,
     `admin-cluster-alarms`, `admin-cluster-maintenance`; строку про
     `POST /api/etcd/stop` (счётчик не инкрементирует) сохранить.
   - после блока `GET /api/discovery/nodes` (после строки 72, перед
     комментарием `POST /api/etcd/stop`) вставить:
     ```csharp
     // GET /api/admin-panel/config — секция панели (07-api.md §2,
     // 09-api-sections.md §2): то же тело эффективного конфига, что
     // GET /api/etcd/config (read-only, из текущего снапшота, без etcd);
     // 200; метрика admin-get-config.
     endpoints.MapGet("/api/admin-panel/config", (EtcdNodeOptionsProvider provider) =>
     {
         var response = Results.Ok(EtcdNodeEffectiveConfig.From(provider.Current));
         metrics.Track("admin-get-config", GetStatusCode(response));
         return response;
     });

     // PUT /api/admin-panel/config — та же семантика, что PUT /api/etcd/config
     // (07-api.md §2 «Декларация состава»): 200 / 400 (N вне 0..7) /
     // 409 (кворум-гвард) / 503 (etcd-отказ/RMW-гонка); метрика admin-put-config.
     endpoints.MapPut("/api/admin-panel/config", async (
         PutEtcdConfigRequest request, PutEtcdConfigHandler handler, CancellationToken ct) =>
     {
         var result = await handler.HandleAsync(request, ct);
         var response = result.IsSuccess
             ? Results.Ok(new { nodes = request.Nodes })
             : result.Error switch
             {
                 EtcdConfigValidationException => Results.Problem(
                     statusCode: StatusCodes.Status400BadRequest,
                     title: "Validation failed", detail: result.Error.Message),
                 EtcdQuorumGuardException => Results.Problem(
                     statusCode: StatusCodes.Status409Conflict,
                     title: "Unsafe membership", detail: result.Error.Message),
                 _ => Results.Problem(
                     statusCode: StatusCodes.Status503ServiceUnavailable,
                     title: "Etcd unavailable", detail: result.Error!.Message),
             };
         metrics.Track("admin-put-config", GetStatusCode(response));
         return response;
     });

     // POST /api/admin-panel/keys — чтение ключей по точным префиксам
     // (07-api.md §2, 09-api-sections.md §5): 200 / 400 (валидация) /
     // 503 (отказ чтения etcd); redaction и фильтр политики — в обработчике;
     // метрика admin-keys.
     endpoints.MapPost("/api/admin-panel/keys", async (
         AdminPanelKeysRequest request, AdminPanelKeysHandler handler, CancellationToken ct) =>
     {
         var result = await handler.HandleAsync(request, ct);
         var response = result.IsSuccess
             ? Results.Ok(result.Value)
             : result.Error switch
             {
                 AdminPanelKeysValidationException => Results.Problem(
                     statusCode: StatusCodes.Status400BadRequest,
                     title: "Validation failed", detail: result.Error.Message),
                 _ => Results.Problem(
                     statusCode: StatusCodes.Status503ServiceUnavailable,
                     title: "Etcd unavailable", detail: result.Error!.Message),
             };
         metrics.Track("admin-keys", GetStatusCode(response));
         return response;
     });

     // GET /api/admin-panel/cluster/members — список членов etcd
     // (07-api.md §2): 200 / 503; метрика admin-cluster-members.
     endpoints.MapGet("/api/admin-panel/cluster/members", async (
         AdminPanelClusterHandler handler, CancellationToken ct) =>
     {
         var result = await handler.MembersAsync(ct);
         var response = result.IsSuccess
             ? Results.Ok(result.Value)
             : Results.Problem(
                 statusCode: StatusCodes.Status503ServiceUnavailable,
                 title: "Etcd unavailable", detail: result.Error!.Message);
         metrics.Track("admin-cluster-members", GetStatusCode(response));
         return response;
     });

     // GET /api/admin-panel/cluster/alarms — тревоги etcd (07-api.md §2):
     // 200 / 503; метрика admin-cluster-alarms.
     endpoints.MapGet("/api/admin-panel/cluster/alarms", async (
         AdminPanelClusterHandler handler, CancellationToken ct) =>
     {
         var result = await handler.AlarmsAsync(ct);
         var response = result.IsSuccess
             ? Results.Ok(result.Value)
             : Results.Problem(
                 statusCode: StatusCodes.Status503ServiceUnavailable,
                 title: "Etcd unavailable", detail: result.Error!.Message);
         metrics.Track("admin-cluster-alarms", GetStatusCode(response));
         return response;
     });

     // GET /api/admin-panel/cluster/maintenance — статус обслуживания по
     // членам etcd (07-api.md §2): 200 (в т.ч. reachable=false отдельных
     // членов) / 503 (отказ member list); метрика admin-cluster-maintenance.
     endpoints.MapGet("/api/admin-panel/cluster/maintenance", async (
         AdminPanelClusterHandler handler, CancellationToken ct) =>
     {
         var result = await handler.MaintenanceAsync(ct);
         var response = result.IsSuccess
             ? Results.Ok(result.Value)
             : Results.Problem(
                 statusCode: StatusCodes.Status503ServiceUnavailable,
                 title: "Etcd unavailable", detail: result.Error!.Message);
         metrics.Track("admin-cluster-maintenance", GetStatusCode(response));
         return response;
     });
     ```
     `using DataCluster.EtcdNode.App.Api.Operations;` уже импортирован
     (строка 5); `MapWorkerApi` остаётся единственным местом маршрутов;
     middleware не меняется.
2. `EtcdApiMetrics.cs`: комментарий строки 12 заменить на:
   `// operation ∈ put-etcd-config | get-config | admin-get-config | admin-put-config | admin-keys | admin-cluster-members | admin-cluster-alarms | admin-cluster-maintenance | password | discovery-nodes.`
   Сигнатура/поведение `Track` не меняются.
3. `Program.cs`: после регистрации `DiscoveryHandler` (строки 209–210)
   добавить:
   ```csharp
   builder.Services.AddSingleton(AdminPanelKeyPolicy.AllowAll);
   builder.Services.AddSingleton(sp => new AdminPanelKeysHandler(
       sp.GetRequiredService<IEtcdGateway>(), sp.GetRequiredService<AdminPanelKeyPolicy>()));
   builder.Services.AddSingleton(sp => new AdminPanelClusterHandler(
       sp.GetRequiredService<IEtcdGateway>()));
   ```
   (`using DataCluster.EtcdNode.App.Api.Operations;` уже есть, строка 4;
   фабрики резолвят `IEtcdGateway` на момент получения — WAF
   `EtcdNodeApiFactory`, заменяющий `IEtcdGateway`, получает свой
   `LocalhostRewritingGateway`).
4. `PasswordHandlerTests.cs`: в `StartHost`, после регистрации
   `DiscoveryHandler` (строки 113–114), добавить:
   ```csharp
   var adminGateway = new FakeEtcdGateway(new Dictionary<string, string>());
   builder.Services.AddSingleton(AdminPanelKeyPolicy.AllowAll);
   builder.Services.AddSingleton(new AdminPanelKeysHandler(adminGateway, AdminPanelKeyPolicy.AllowAll));
   builder.Services.AddSingleton(new AdminPanelClusterHandler(adminGateway));
   ```
   Сценарии 12 тестов и ожидания не меняются (только DI-вывод параметров
   всех эндпоинтов `MapWorkerApi`).
5. `DiscoveryRouteTests.cs`: в `StartHostAsync`, после регистрации
   `DiscoveryHandler` (строка 63), добавить:
   ```csharp
   builder.Services.AddSingleton(AdminPanelKeyPolicy.AllowAll);
   builder.Services.AddSingleton(new AdminPanelKeysHandler(gateway, AdminPanelKeyPolicy.AllowAll));
   builder.Services.AddSingleton(new AdminPanelClusterHandler(gateway));
   ```
   Сценарии 2 тестов не меняются.
6. `AdminPanelRouteTests.cs` (UnitTests, namespace
   `DataCluster.EtcdNode.UnitTests.App`; `using System.Collections.Concurrent;
   using System.Diagnostics.Metrics; using System.Net; using
   DataCluster.EtcdNode.App; using DataCluster.EtcdNode.App.Api; using
   DataCluster.EtcdNode.App.Api.Operations; using
   DataCluster.EtcdNode.Core.Docker.Drivers; using
   DataCluster.EtcdNode.Core.Provisioning.Processes; using
   DataCluster.EtcdNode.UnitTests.Fakes; using DataCluster.Shared.Core; using
   DataCluster.Shared.Etcd.Client; using Microsoft.AspNetCore.Builder; using
   Microsoft.AspNetCore.Hosting; using Microsoft.Extensions.DependencyInjection;
   using Microsoft.Extensions.Logging;` + глобальные `FluentAssertions`,
   `Xunit`):
   - хост `StartHostAsync(IEtcdGateway gateway, CancellationToken ct)` —
     Kestrel `WebApplication.CreateBuilder()` с
     `builder.Logging.ClearProviders()`,
     `builder.WebHost.UseUrls("http://127.0.0.1:0")`, `MeterListener` как в
     `DiscoveryRouteTests.StartHostAsync` (строки 38–59: `InstrumentPublished`
     для Meter, `SetMeasurementEventCallback<long>`, теги `operation`/`code`),
     `builder.Services.AddSingleton(meter)`,
     `AddSingleton(new EtcdApiMetrics(meter))`,
     `AddSingleton(new DiscoveryHandler(gateway))`,
     `AddSingleton(new EtcdNodeOptionsProvider(new EtcdNodeOptions()))`,
     `AddSingleton(new PutEtcdConfigHandler(gateway, ["http://localhost:2379"],
     TimeProvider.System))`,
     `AddSingleton(AdminPanelKeyPolicy.AllowAll)`,
     `AddSingleton(new AdminPanelKeysHandler(gateway, AdminPanelKeyPolicy.AllowAll))`,
     `AddSingleton(new AdminPanelClusterHandler(gateway))`,
     `AddSingleton<IContainerSelfStop>(new NoopSelfStop())`,
     `AddSingleton(sp => new NodeStopProcess(sp.GetRequiredService<IContainerSelfStop>(), "test-node"))`,
     `AddSingleton(new PasswordHandler(new EtcdCredentialStore(), new ApiTrustSlot(null, false), _ => { }))`;
     `app = builder.Build(); app.MapWorkerApi(); await app.StartAsync(ct);`
     локальный `NoopSelfStop : IContainerSelfStop` возвращает
     `Result.Success()`.
   - 7 фактов (в каждом `HttpClient { BaseAddress = new Uri(host.App.Urls.First()) }`,
     `using` на ответ/хост/листенер/клиент):
     1. `Config_Get200_Put200_TracksMetrics`: `fake.Members` = один внешний
        член `new EtcdMember(1, "etcd-seed", ["http://etcd-seed:2380"],
        ["http://localhost:2379"])`; `fake.StatusPayload = new
        EtcdStatusPayload(null, null, 1, null, null, null)`; `GET
        /api/admin-panel/config` → 200, тело содержит `"source":"env-fallback"`,
        метрика `("admin-get-config","200")`; `PUT /api/admin-panel/config`
        с `{"nodes":2}` → 200, тело `{"nodes":2}`, `fake.Store["/etcd/config"]`
        содержит `"nodes":2`, метрика `("admin-put-config","200")`.
     2. `Config_PutValidation400_AndQuorum409_TracksMetrics`: тот же внешний
        член; `PUT {"nodes":8}` → 400, метрика `("admin-put-config","400")`;
        `PUT {"nodes":1}` → 409 (external 1 + 1 < 3), метрика
        `("admin-put-config","409")`; `/etcd/config` в `fake.Store` не
        появился.
     3. `Config_PutGatewayFailure_503_TracksMetric`: `fake.MemberListError =
        new EtcdUnreachableException("etcd down")`; `PUT {"nodes":3}` → 503,
        метрика `("admin-put-config","503")`.
     4. `Keys_200And400_TracksMetrics`: `fake.Store["/etcd/config"] = "{}"`;
        `POST /api/admin-panel/keys` с `{"prefixes":["/etcd/config"]}` → 200,
        тело содержит `"items"` и `"/etcd/config"`, метрика
        `("admin-keys","200")`; `POST` с `{"prefixes":[]}` → 400, метрика
        `("admin-keys","400")`.
     5. `Keys_GatewayFailure_503_TracksMetric`: `fake.RangeError = new
        EtcdUnreachableException("etcd down")`; `POST` с
        `{"prefixes":["/etcd/config"]}` → 503, метрика `("admin-keys","503")`.
     6. `Cluster_200_TracksMetrics`: `fake.Members` = один член `(1, "node1",
        ["http://node1:2380"], ["http://node1:2379"])`; `fake.Alarms.Add(new
        EtcdAlarm(1, EtcdAlarmType.NoSpace))`; `fake.StatusPayload = new
        EtcdStatusPayload("3.5.21", 1, 1, null, 1, null)`; `GET
        /api/admin-panel/cluster/members` → 200 (тело содержит `"node1"`),
        метрика `("admin-cluster-members","200")`; `GET .../alarms` → 200
        (тело содержит `"NOSPACE"`), метрика `("admin-cluster-alarms","200")`;
        `GET .../maintenance` → 200 (тело содержит `"reachable":true`),
        метрика `("admin-cluster-maintenance","200")`.
     7. `Cluster_GatewayFailure_503_TracksMetrics`: `fake.MemberListError =
        new EtcdUnreachableException("etcd down")`, `fake.AlarmError = new
        EtcdUnreachableException("etcd down")`; `GET .../members` → 503,
        метрика `("admin-cluster-members","503")`; `GET .../alarms` → 503,
        метрика `("admin-cluster-alarms","503")`; `GET .../maintenance` → 503,
        метрика `("admin-cluster-maintenance","503")`.
7. `AdminPanelConfigEndpointTests.cs` (IntegrationTests, `[Collection(EtcdApiCollection.Name)]`,
   фикстура `EtcdApiFixture`; namespace
   `DataCluster.EtcdNode.IntegrationTests.Api`; `using System.Net; using
   System.Net.Http.Json; using System.Text.Json; using
   DataCluster.EtcdNode.Core.Etcd; using Xunit;` + глобальные) — 5 фактов на
   WAF `fx.Factory.CreateClient()` (без TLS middleware; `LocalhostRewritingGateway`
   рерайтят localhost на `fx.Env.Endpoint`):
   1. `GetConfig_ReturnsEffectiveConfig_SameAsEtcdConfig`: `GET
      /api/admin-panel/config` → 200 и `GET /api/etcd/config` → 200; оба
      тела — JSON с `source == "env-fallback"`; raw JSON тел совпадают;
      в теле нет `endpoints`, `tls`, `key_pem`.
   2. `PutConfig_Valid_200_WritesDeclaration_RestoresOriginal`: в `try`
      `PUT /api/admin-panel/config` `{"nodes":2}` → 200, тело `nodes == 2`;
      `fx.Env.Gateway.GetAsync(fx.Env.Endpoint, EtcdDomainKeys.ConfigKey)`
      успешен, `EtcdConfigJson.Parse(...).Nodes == 2`; в `finally`
      восстановить исходное значение ключа: снять его `GetAsync` до `try`;
      если ключ был — `PutAsync` исходного `Value` с `lease: null`, иначе
      `DeleteAsync` точного ключа `prefix: false` (`CancellationToken.None`).
   3. `PutConfig_Invalid400_Quorum409_NoMutation`: снять `before` ключа
      `/etcd/config`; `PUT {"nodes":8}` → 400; `PUT {"nodes":1}` → 409
      (external seed=1 + 1 < 3); снять `after`: значение и `ModRevision`
      не изменились (`before.Value?.ModRevision == after.Value?.ModRevision`,
      значения равны; оба могут быть `null`).
   4. `PutConfig_EtcdDown_503`: `using var dead = new EtcdNodeApiFactory {
      EtcdEndpoint = "http://localhost:1" }; using var client =
      dead.CreateClient();` `PUT {"nodes":3}` → 503 (ProblemDetails, не 500).
   5. `GetConfig_EtcdDown_Still200_WithSource`: `using var dead = new
      EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" }; using var
      client = dead.CreateClient();` `GET /api/admin-panel/config` → 200 (не
      503/500); тело — JSON с `source == "env-fallback"`; это закрепляет
      исправление канона `07-api.md` §2 (`200` вместо `200, 503`) и
      отсутствие etcd-обращения в маршруте.
8. `AdminPanelKeysEndpointTests.cs` (IntegrationTests, `[Collection(EtcdApiCollection.Name)]`,
   фикстура `EtcdApiFixture`; namespace
   `DataCluster.EtcdNode.IntegrationTests.Api`; `using System.Net; using
   System.Text; using System.Text.Json; using DataCluster.Shared.Etcd.Client;
   using Xunit;` + глобальные) — 6 фактов; все свои ключи класть через
   `fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key, value, null, ct)` и удалять
   в `finally` точным `DeleteAsync(fx.Env.Endpoint, key, prefix: false,
   CancellationToken.None)` (не префиксным удалением чужих ключей):
   1. `Keys_ReturnsRequestedKeys_InOrder_NoDuplicates_WithMetadata`: уникальный
      префикс `"/it-admin-keys-" + Guid.NewGuid().ToString("N")[..8] + "/"`;
      положить `<prefix>b = "B"`, `<prefix>a = "A"`; `POST
      /api/admin-panel/keys` с `{"prefixes":["<prefix>","<prefix>a"]}` → 200;
      `items` длины 2, порядок ключей `<prefix>a`, `<prefix>b`; у `a`
      `value_b64 == base64("A")`, `mod_revision > 0`, `version > 0`; у `b`
      `value_b64 == base64("B")`; дублей `<prefix>a` нет; в `finally`
      удалить оба точных ключа.
   2. `Keys_RedactsServerCertAndOtherClients_PreservesAdminPanelKey`: ключи:
      `/workers/api_tls/etcdnode` =
      `{"cert_pem":"CERT","key_pem":"SECRET-KEY","client_ca_pem":"CA","client_ca_key_pem":"SECRET-CA-KEY","updated_unix":1,"updated_by":"etcdnode"}`,
      `/workers/api_tls/clients/adminpanel` =
      `{"cert_pem":"PANEL-CERT","key_pem":"PANEL-KEY","updated_unix":1}`,
      `/workers/api_tls/clients/etcdnode` =
      `{"cert_pem":"NODE-CERT","key_pem":"NODE-KEY","updated_unix":1}`,
      `/workers/api_tls/clients/adminpanel-extra` =
      `{"cert_pem":"EXTRA-CERT","key_pem":"EXTRA-KEY","updated_unix":1}`,
      `/workers/api_tls/clients/it-other-<guid>` =
      `{"cert_pem":"OTHER-CERT","key_pem":"OTHER-KEY","updated_unix":1}`;
      `POST keys` с точными префиксами всех пяти ключей → 200; для каждого
      элемента декодировать `value_b64` из base64 UTF-8 и распарсить JSON:
      у `etcdnode` (серверного) нет `key_pem`/`client_ca_key_pem`, есть
      `cert_pem == "CERT"` и `client_ca_pem == "CA"`; у
      `clients/adminpanel` `key_pem == "PANEL-KEY"` и `cert_pem ==
      "PANEL-CERT"`; у `clients/etcdnode`, `clients/adminpanel-extra` и
      `it-other-*` нет `key_pem`, `cert_pem` сохранён (`"NODE-CERT"`,
      `"EXTRA-CERT"`, `"OTHER-CERT"`); в `finally` удалить все пять точных
      ключей.
   3. `Keys_MalformedRedactedValue_ReturnsErrorItem_MalformedPlainValueRaw`:
      ключи `/workers/api_tls/etcdnode` = `{not-json`,
      `/workers/api_tls/clients/it-bad-<guid>` = `[1,2]`, `<prefix>plain` =
      `{not-json`; `POST keys` с префиксами `["/workers/api_tls/etcdnode",
      "/workers/api_tls/clients/it-bad-<guid>", "<prefix>"]` → 200; у первых
      двух элементов есть непустой `error`, нет `value_b64`, `mod_revision`,
      `version`; у `<prefix>plain` `value_b64 == base64("{not-json")`,
      `error` отсутствует; в `finally` удалить три точных ключа.
   4. `Keys_EmptyResult_200_EmptyItems`: уникальный префикс
      `"/it-admin-keys-empty-" + Guid... + "/"` без ключей; `POST keys` с
      `{"prefixes":["<prefix>"]}` → 200, `items` — пустой массив.
   5. `Keys_InvalidRequest_400`: `POST keys` с телами `{}`,
      `{"prefixes":[]}`, `{"prefixes":["etcd/config"]}`,
      `{"prefixes":[""]}`, `{"prefixes":[null]}` и `{"prefixes":[123]}` —
      каждый → 400 (ProblemDetails/400, не 500).
   6. `Keys_EtcdDown_503`: `using var dead = new EtcdNodeApiFactory {
      EtcdEndpoint = "http://localhost:1" }; using var client =
      dead.CreateClient();` `POST keys` с `{"prefixes":["/etcd/config"]}` →
      503 (ProblemDetails, не 500).
9. `AdminPanelClusterEndpointTests.cs` (IntegrationTests, `[Collection(EtcdApiCollection.Name)]`,
   фикстура `EtcdApiFixture`; namespace
   `DataCluster.EtcdNode.IntegrationTests.Api`; `using System.Net; using
   System.Text.Json; using Xunit;` + глобальные) — 4 факта на WAF
   `fx.Factory.CreateClient()`:
   1. `Members_ReturnsLiveClusterMembers`: `GET
      /api/admin-panel/cluster/members` → 200; `members` — массив длины 1;
      `id` соответствует `^[0-9a-f]+$`; `name == "etcd-seed"`; `peer_urls`
      содержит `http://etcd-seed:2380`; `client_urls` содержит
      `http://etcd-seed:2379`; `is_learner == false`.
   2. `Alarms_ReturnsEmptyArray_WhenNoAlarms`: `GET
      /api/admin-panel/cluster/alarms` → 200; `alarms` — массив длины 0
      (`{"alarms":[]}`).
   3. `Maintenance_ReturnsReachableMemberWithStatus`: `GET
      /api/admin-panel/cluster/maintenance` → 200; `members` длины 1;
      `id` — hex; `endpoint == "http://etcd-seed:2379"` (рерайт
      `LocalhostRewritingGateway` на etcd фикстуры); `reachable == true`;
      `version` непуст (начинается с `"3.5"`); `db_size > 0`; `leader ==
      true` (единственный член — лидер); `raft_term >= 1`; `errors` — пустой
      массив.
   4. `Cluster_EtcdDown_503_ForAllThreeRoutes`: `using var dead = new
      EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" }; using var
      client = dead.CreateClient();` для путей `members`, `alarms`,
      `maintenance` `GET` → 503 (ProblemDetails, не 500).
10. `ApiSectionsTests.cs` (живой контур, `EtcdNodeCollection`; счётчик
    7 тестов без изменений):
    - тест 1 `EtcdNodeCert_EtcdSection_200_AdminPanelSection_403` (строки
      31–44): к существующим проверкам добавить для CN `etcdnode` запросы
      `PUT /api/admin-panel/config` (`{"nodes":2}`),
      `POST /api/admin-panel/keys` (`{"prefixes":["/etcd/config"]}`),
      `GET /api/admin-panel/cluster/members|alarms|maintenance` — все
      `Forbidden` (403; middleware до обработчика, мутаций нет); `GET
      /api/etcd/config` остаётся 200.
    - тест 2 переименовать в
      `AdminPanelCert_AdminPanelSection_Available_EtcdSection_403` (строки
      48–64), комментарий обновить: CN `adminpanel` проходит авторизацию,
      операции этапа 6 доступны. Проверки:
      `GET /api/admin-panel/config` → 200 (тело содержит `"source"`);
      `PUT /api/admin-panel/config` с `{"nodes":8}` → 400 (валидация до
      etcd, декларация не меняется); `POST /api/admin-panel/keys` с
      `{"prefixes":[]}` → 400; `GET .../cluster/members` → 200 (тело
      содержит `"members"`); `GET .../cluster/alarms` → 200 (тело содержит
      `"alarms"`); `GET .../cluster/maintenance` → 200 (тело содержит
      `"members"`); `GET /api/etcd/config`, `POST /api/etcd/stop`, `POST
      /api/etcd/password` для CN `adminpanel` — по-прежнему 403.
    - тест 3 `NoClientCert_ClosedApi_401_OpenZone_Not401_403` (строки
      68–85): добавить без серта `PUT /api/admin-panel/config` (`{"nodes":2}`),
      `POST /api/admin-panel/keys` (`{"prefixes":["/etcd/config"]}`),
      `GET /api/admin-panel/cluster/members|alarms|maintenance` — все 401
      (закрытый `/api/*` без серта, middleware до маршрута); существующие
      проверки (`GET /api/admin-panel/config` 401, `/metrics` 200, discovery
      200, `POST /api/discovery/nodes` 401) сохранить.
    - тесты 4–7 не меняются.

**TDD-фазы:**
- Красная (после задач 1–3, до изменений `ApiModule`/`Program`/тест-хостов):
  1. создать `AdminPanelRouteTests.cs`, три WAF-файла и обновить
     `ApiSectionsTests.cs` по пп. 6–10;
  2. отдельной командой `dotnet build src/DataCluster.slnx -c Release`
     (env-префикс §6, лог `/tmp/datacluster-stage6-checks/red-task4-build.log`)
     — сборка проходит 0 ошибок/0 предупреждений (типы задач 1–3 есть,
     маршрутов панели ещё нет); затем тесты только с `--no-build`:
     `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --filter "FullyQualifiedName~AdminPanelRouteTests"`
     → 0 passed / 7 failed: каждый запрос получает `404 NotFound` (маршрутов
     панели ещё нет) вместо ожидаемого 200/400/409/503;
  3. `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~AdminPanelConfigEndpointTests"`
     → 0 passed / 5 failed (все `404`); `...~AdminPanelKeysEndpointTests` →
     0 passed / 6 failed (все `404`); `...~AdminPanelClusterEndpointTests`
     → 0 passed / 4 failed (все `404`); `...~ApiSectionsTests` → 6 passed /
     1 failed: обновлённый тест 2 получает `404` на `GET
     /api/admin-panel/config` вместо `200`; тесты 1 и 3 проходят (403/401
     даёт middleware до маршрутизации), тесты 4–7 зелёные.
  (WAF/живые фикстуры поднимают docker-контейнеры; после команд —
  дождаться teardown/зачистки по AGENTS.md; упавшие тесты не перезапускать
  до анализа логов.)
- Зелёная: реализовать пп. 1–5 (одним шагом, чтобы `MapWorkerApi` и DI не
  оставили тест-хосты с 500) и выполнить после Release-сборки:
  - `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --filter "FullyQualifiedName~AdminPanelRouteTests"`
    → 7 passed / 0 failed / 0 skipped;
  - `...~PasswordHandlerTests` → 12 passed / 0 failed / 0 skipped;
  - `...~DiscoveryRouteTests` → 2 passed / 0 failed / 0 skipped;
  - полный EtcdNode unit → 491 passed / 0 failed / 0 skipped;
  - `...~AdminPanelConfigEndpointTests` → 5 passed / 0 failed / 0 skipped;
  - `...~AdminPanelKeysEndpointTests` → 6 passed / 0 failed / 0 skipped;
  - `...~AdminPanelClusterEndpointTests` → 4 passed / 0 failed / 0 skipped;
  - **перед живым тестом — пересборка образа:** выполнить
    `DataCluster.E2ePrepare` (команда §6 п.5, лог
    `/tmp/datacluster-stage6-checks/gate-e2eprepare.log`; env-префикс §6;
    ожидаются три образа, строки `[PHASE]`, `EXIT=0`). Живой
    `ApiSectionsTests` поднимает узлы из образа `datacluster/etcdnode:dev`
    (`EtcdNodeEnvironment.cs:104`), а `EnsureEtcdNodeImageAsync` только
    проверяет наличие образа (`EtcdNodeEnvironment.cs:488–499`) и сам его
    не пересобирает; без пересборки остаётся образ этапа 5 без маршрутов
    панели → `GET /api/admin-panel/config` вернёт 404 и тест 2 упадёт.
  - `...~ApiSectionsTests` → 7 passed / 0 failed / 0 skipped;
  - полная интеграционная серия — задача 5 (ожидается 92/0/0).
  (Перед `--no-build`-командами — Release-сборка `dotnet build
  src/DataCluster.slnx -c Release`, 0/0; `dotnet test` — только с
  `--no-build`.)

**Негативные/граничные:** middleware не меняется — CN-проверки живого
`ApiSectionsTests` проходят через существующую секцию `admin-panel`;
`GET /api/admin-panel/config` не обращается к etcd — подтверждается
WAF-фактом 5 `AdminPanelConfigEndpointTests` (мёртвый etcd → 200,
`source == "env-fallback"`), поэтому 503 у этого GET недостижим;
`PUT /api/admin-panel/config` с невалидным N не трогает etcd; `keys` с
невалидным телом не вызывает gateway; WAF-тесты config восстанавливают
исходный `/etcd/config` в `finally`; WAF-тесты keys удаляют только свои
точные ключи (включая `/workers/api_tls/etcdnode`,
`/workers/api_tls/clients/adminpanel`, `/workers/api_tls/clients/etcdnode`,
`/workers/api_tls/clients/it-*`) в `finally`, не трогая чужие ключи;
WAF-тесты не меняют `EtcdApiTests` (11) и `EtcdApiFixture`; живые тесты не
вызывают `POST /api/etcd/stop` и не мутируют декларацию (`PUT` только с
`nodes=8` → 400); секретов в ответах/логах нет (redaction проверяется
декодированием; значения в тестах — фиктивные строки `SECRET-*`).

**Проверка:** команды выше; `grep -n 'MapGet("/api/admin-panel/config"\|MapPut("/api/admin-panel/config"\|MapPost("/api/admin-panel/keys"\|MapGet("/api/admin-panel/cluster/members"\|MapGet("/api/admin-panel/cluster/alarms"\|MapGet("/api/admin-panel/cluster/maintenance"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
— по 1 совпадению каждого; `grep -n 'metrics.Track("admin-' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
— 6 совпадений; `grep -n 'new AdminPanelKeysHandler\|new AdminPanelClusterHandler\|AdminPanelKeyPolicy.AllowAll' src/DataCluster.EtcdNode.App/Program.cs`
— 3; `grep -n 'AdminPanelKeysHandler\|AdminPanelClusterHandler\|AdminPanelKeyPolicy' src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs`
— регистрации в обоих; `grep -n '404NoOps\|stage 4 has no admin-panel operations' src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`
— пусто; `git diff --check`.

**Критерий готовности/провала:** готово — все 6 маршрутов и метки
реализованы, фильтры 7/12/2/5/6/4/7 зелёные, полный unit 491/0/0, образ
`datacluster/etcdnode:dev` пересобран `DataCluster.E2ePrepare` перед живым
`ApiSectionsTests`, WAF-тесты
не оставляют своих ключей/контейнеров; провал — 500 на существующих
маршрутах из-за DI, неверный код/тело/метка, утечка секрета, падение
`ApiSectionsTests`, изменение файлов вне списка.

### Задача 5 — сквозная сверка, гейты и зачистка (после задачи 4)

**Цель:** подтвердить этап 6 гейтом EtcdNode-кода (AGENTS.md), счётчиками
§3.6, границами диффа §1.3 и чистотой прогонов; исправить в рамках этапа
только то, что выявлено этими проверками (без расширения скоупа).

**Файлы:** правок продукта/тестов не планируется; артефакты прогонов —
`/tmp/datacluster-stage6-checks/` и `/tmp/datacluster-etcd*` (телеметрия
фикстур); единственный документ этапа — `stage-6/plan.md` (и отчёт ревью
`stage-6/review.md`, который пишет ревьюер).

**Шаги:**

1. Сверка канон ↔ код чтением: `07-api.md` §2 ↔ `ApiModule`/
  `AdminPanelKeysHandler`/`AdminPanelClusterHandler`/`Program`;
   `09-api-sections.md` §2, §5–§6 ↔ middleware (не изменён) и redaction в
   `AdminPanelKeysHandler`/тестах; `08-operability.md` §4 ↔ `EtcdApiMetrics`
   и `Track` в маршрутах; `00` §1 ↔ `EtcdDomainKeys`/форматы ключей;
   `10` §2 ↔ `StatusAsync` (анонимный) и gateway с кредами; формат ответов
   ↔ `arch/adminpanel/02-etcd-contract.md` §1–§3, §6–§7 (только чтение;
   строка 111 согласована задачей 0).
2. Выполнить гейты §6 по порядку (команды — отдельными вызовами, вывод
   полностью в файлы `/tmp/datacluster-stage6-checks/gate-*.log`,
   env-префикс литерально при команде, не `export`).
3. Проверить счётчики: Shared.Etcd 126, EtcdNode unit 491, Shared.Core 70,
   Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110,
   EtcdNode integration 92; в каждом логе одна компактная строка результата
   `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` (N — ожидаемый
   счётчик) и `EXIT=0` (см. §6 пп. 4, 6, 9).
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

Каталог артефактов: `/tmp/datacluster-stage6-checks` (создать:
`mkdir -p /tmp/datacluster-stage6-checks/docker-config` и
`ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage6-checks/docker-config/cli-plugins`).
Env-префикс (в каждой команде ниже записан литерально при самой команде,
не `export`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

1. **Границы:** `git diff --name-status b81e26c -- arch/ src/ deploy/ docker/`
   — ровно 23 пути (M/A):
   - `arch/` (4): `arch/etcdnode/07-api.md` (M),
     `arch/etcdnode/08-operability.md` (M),
     `arch/etcdnode/09-api-sections.md` (M),
     `arch/adminpanel/02-etcd-contract.md` (M);
   - `src/` продакшн (8): `src/DataCluster.Shared.Etcd/Client/Kv.cs` (M),
     `src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs` (M),
     `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeyPolicy.cs` (A),
     `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` (A),
     `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelClusterHandler.cs` (A),
     `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (M),
     `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` (M),
     `src/DataCluster.EtcdNode.App/Program.cs` (M);
   - `src/tests/` (11):
     `src/tests/DataCluster.Shared.Etcd.UnitTests/EtcdGatewayTests.cs` (M),
     `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` (M),
     `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` (A),
     `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelClusterHandlerTests.cs` (A),
     `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelRouteTests.cs` (A),
     `src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs` (M),
     `src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs` (M),
     `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelConfigEndpointTests.cs` (A),
     `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelKeysEndpointTests.cs` (A),
     `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelClusterEndpointTests.cs` (A),
     `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs` (M).
   В `arch/`/`src/`/`deploy/`/`docker/` больше ничего нет. Отдельно
   `git diff --name-status b81e26c -- docs/superpowers/2026-12-20-etcd-gateway/stage-6`
   — ровно `A .../stage-6/plan.md` и `A .../stage-6/review.md` (либо в
   `git status --short` — дополнительно только эти документы). Проверка
   неизменности чужих областей:
   `git diff --name-only b81e26c -- src/DataCluster.EtcdNode.Core src/DataCluster.AdminPanel.* src/DataCluster.StartupPanel.* deploy docker arch/adminpanel/01-architecture.md arch/adminpanel/03-panels.md arch/adminpanel/README.md arch/startup-panel arch/etcdnode/00-etcd-contract.md arch/etcdnode/01-agent.md arch/etcdnode/10-etcd-auth.md`
   — пусто;
   `git diff --name-only b81e26c -- src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs src/DataCluster.EtcdNode.App/Options.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs src/tests/DataCluster.EtcdNode.UnitTests/App/ApiSectionsMiddlewareTests.cs`
   — пусто.
2. **Канон, маршруты, обработчики:**
   - `grep -n 'GET /api/admin-panel/config.*200, 503' arch/etcdnode/07-api.md`
     — пусто;
   - `grep -n 'не является JSON-объектом\|нестроковый элемент\|member name is empty' arch/etcdnode/07-api.md`
     — минимум 3 строки в §2;
   - `grep -n 'любой другой ключ под\|фиксированный' arch/etcdnode/09-api-sections.md`
     — обе фразы;
   - `grep -n 'admin-cluster-members\|admin-keys\|admin-put-config' arch/etcdnode/08-operability.md`
     — все три в §4;
   - `grep -n 'секретного значения' arch/adminpanel/02-etcd-contract.md` —
     строка 111 §7; `grep -n 'raw base64' arch/adminpanel/02-etcd-contract.md`
     — строка 111;
   - `grep -n 'MapGet("/api/admin-panel/config"\|MapPut("/api/admin-panel/config"\|MapPost("/api/admin-panel/keys"\|MapGet("/api/admin-panel/cluster/members"\|MapGet("/api/admin-panel/cluster/alarms"\|MapGet("/api/admin-panel/cluster/maintenance"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
     — по 1 совпадению каждого;
   - `grep -n 'metrics.Track("admin-' src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
     — 6 совпадений (`admin-get-config`, `admin-put-config`, `admin-keys`,
     `admin-cluster-members`, `admin-cluster-alarms`,
     `admin-cluster-maintenance`);
   - `grep -n 'new AdminPanelKeysHandler\|new AdminPanelClusterHandler\|AdminPanelKeyPolicy.AllowAll' src/DataCluster.EtcdNode.App/Program.cs`
     — 3 совпадения;
   - `grep -n 'AdminPanelKeysHandler\|AdminPanelClusterHandler\|AdminPanelKeyPolicy' src/tests/DataCluster.EtcdNode.UnitTests/App/PasswordHandlerTests.cs src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryRouteTests.cs`
     — регистрации в обоих;
   - `grep -n 'LocalEndpoint\|TryRedact\|key_pem\|client_ca_key_pem\|clients/adminpanel\|SortedDictionary\|value is not a JSON object' src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs`
     — все элементы;
   - `grep -n 'LocalEndpoint\|http://\|MemberListAsync\|AlarmAsync\|StatusAsync\|member name is empty\|OrderBy' src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelClusterHandler.cs`
     — все элементы;
   - `grep -n 'ulong Version' src/DataCluster.Shared.Etcd/Client/Kv.cs`
     — 1; `grep -n 'k.Version\|JsonPropertyName("version")' src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs`
     — 4 (два маппинга `k.Version` в `RangeAsync`/`GetAsync` + два
     `JsonPropertyName("version")`: существующий `StatusResponse` и новый
     `RangeKv`);
   - `grep -n '404NoOps\|stage 4 has no admin-panel operations\|admin-panel.*NotFound' src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs`
     — пусто (старое ожидание 404 убрано);
   - `grep -n 'api/admin-panel' src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs`
     — пусто (middleware секцию по строке не хардкодит; файла нет в диффе,
     см. п. 1).
3. **Сборка:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage6-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-build-release.log
   ```
   — 0 ошибок, 0 предупреждений, `EXIT=0`. (Если restore пытается идти в
   сеть за `api.nuget.org` и падает — допустимо добавить к команде
   `-p:RestoreConfigFile=/tmp/datacluster-stage6-checks/NuGet.offline.config -p:NuGetAudit=false`
   с локальным конфигом в `/tmp`; файлы репозитория не меняются, ожидаемый
   результат тот же.)
4. **Юнит-серии** (отдельными командами, `--no-build`, после сборки; для
   каждой — свой лог и `EXIT=$?`; env-префикс — литерально перед `dotnet`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log
   ```
   Ожидаемые счётчики: Shared.Etcd 126, EtcdNode 491, Shared.Core 70,
   Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110.
   Фактический вывод .NET 11 (MTP) — одна компактная строка результата
   `Passed!  - Failed:     0, Passed: N, Skipped:     0, Total: N, Duration: ... - <dll> (net11.0)`
   (пробелы-выравнивание между полями могут отличаться) и `EXIT=0` в
   последней строке лога. В каждом логе ровно одна строка результата
   `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` (N — ожидаемый
   счётчик; `Passed` = `Total` = 126/491/70/82/28/96/110, `Failed: 0`,
   `Skipped: 0`); строк `Failed!`/`Passed!` с иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage6-checks/gate-unit-*.log`
   — ровно по одной строке `Passed!` на лог с ожидаемыми счётчиками;
   при расхождении — разбор до исправления, не «подгонка» (§3.6).
5. **E2ePrepare:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage6-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-e2eprepare.log
   ```
   — три образа (`datacluster/etcdnode:dev`,
   `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`), строки
   `[PHASE]` с таймингом, `EXIT=0` (база — ~39 с).
6. **Интеграционная серия EtcdNode:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage6-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-integration-etcdnode.log
   ```
   — одна компактная строка результата
   `Passed!  - Failed:     0, Passed:    92, Skipped:     0, Total:    92, Duration: ... - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`
   (`Failed: 0`, `Passed: 92`, `Skipped: 0`, `Total: 92`), `EXIT=0`;
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage6-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` с этими числами, строк `Failed!`/`Passed!`
   с иными числами нет; база — 4 м 42 с (77 тестов); новые 15 WAF-тестов
   (5 config + 6 keys + 4 cluster) быстрые (HTTP к уже поднятому etcd
   фикстуры; без ожиданий/снов) + живые проверки в `ApiSectionsTests` (несколько HTTP-вызовов, включая
   maintenance по 3 членам); ожидаемая длительность ~4 м 45–50 с, в пределах
   5 мин; при длительности > 5 мин — онлайн-анализ логов по TESTS.md §2, не
   перезапуск. Телеметрия: артефакты фикстур в `/tmp/datacluster-etcdn-it-*`,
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
   (`git diff b81e26c -- src/DataCluster.EtcdNode.App/Options.cs` пусто);
   новые обработчики используют существующий HttpClient etcd с таймаутом
   7,5 с (`Program.cs:102–108`); таймеры/фоновые циклы не добавлялись;
   WAF/юнит-тесты не используют фиксированных `sleep`/ожиданий.
9. **Скипы/секреты/TODO:** во всех логах прогонов (`gate-unit-*.log`,
   `gate-integration-etcdnode.log`) — одна компактная строка результата
   `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` с `Failed: 0`,
   `Skipped: 0`, `Passed` = `Total` = ожидаемому счётчику пп. 4, 6
   (126/491/70/82/28/96/110; 92), `EXIT=0`; строк `Failed!`/`Passed!` с
   иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage6-checks/gate-unit-*.log /tmp/datacluster-stage6-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` на лог с ожидаемыми числами;
   `grep -rn 'ETCDNODE_ETCD_PASSWORD' src/` — пусто; `keys` возвращает
   секреты только после redaction (проверено юнитами/WAF), в `error` и
   логах значения нет; в диффе `src` нет `TODO`/`FIXME`:
   `git diff b81e26c -- src | grep -E '^\+.*(TODO|FIXME)'` — пусто;
   `git diff --check` — без ошибок; P/Invoke в новом коде отсутствует;
   комментарии — по-русски.
10. **Ревью:** план принят до правок; после правок — ревью diff; любая
    правка после апрува аннулирует его.

## 7. Риски и непроверенное

1. **Добавление 6 маршрутов в `MapWorkerApi` ломает `PasswordHandlerTests`
   и `DiscoveryRouteTests` без DI-регистрации новых обработчиков.**
   Последствие: вывод параметров всех эндпоинтов (`DfaMatcher`) падает →
   500 на каждом запросе (12 + 2 существующих теста красные). Обнаружение:
   фильтры `PasswordHandlerTests` (12), `DiscoveryRouteTests` (2) в задаче 4;
   митигация: регистрация `AdminPanelKeyPolicy.AllowAll`,
   `AdminPanelKeysHandler`, `AdminPanelClusterHandler` в обоих тест-хостах в
   том же шаге, что и маршруты; `Program.cs` — singleton-фабрики через
   `IEtcdGateway` (WAF-декоратор сохраняется).
2. **`Kv.Version` как позиционный параметр записи.** Последствие: если
   добавить параметр без значения по умолчанию, ломается сборка ~52
   существующих вызовов `new Kv(key, value, revision)` (включая
   AdminPanel-тесты). Обнаружение: Release-сборка и юнит-серии после задачи
   1; митигация: `ulong Version = 0` в конце записи (все существующие вызовы
   компилируются; `EtcdGateway` передаёт реальное значение). При этом
   равенство записей включает `Version`; существующие тесты сравнивают поля,
   а не записи целиком — проверить прогоном Shared.Etcd/AdminPanel/EtcdNode.
3. **`version` в ответе etcd — protojson int64-строка.** Последствие:
   `ulong`-свойство не прочитается без `AllowReadingFromString` или упадёт
   на отсутствии поля. Обнаружение: `EtcdGatewayTests` (расширенные
   `Range_DecodesBase64Kvs`/`Get_SingleKey_DecodesKvOrNull`) и WAF `keys`
   (`version > 0` на реальном etcd); митигация: `Json` уже имеет
   `NumberHandling = AllowReadingFromString`; отсутствие поля → `0`
   (default). Не менять JSON-опции существующего gateway.
4. **Утечка секрета при redaction.** Последствие: закрытый ключ
   (`key_pem`/`client_ca_key_pem`) уходит панели в `value_b64`, либо
   невалидное значение отдаётся без redaction. Обнаружение: юнит-факты
   3–6 `AdminPanelKeysHandlerTests` и WAF-факты 2–3
   `AdminPanelKeysEndpointTests` (декодирование base64 и разбор JSON;
   отсутствие полей; `error` без `value_b64`); митигация: redaction по
   точному ключу до кодирования, фиксированный текст `error` без значения,
   ни один путь не логирует значение. `clients/adminpanel` — единственное
   исключение (свой серт/ключ панели, `09` §5).
5. **`clients/adminpanel` и граница матчинга.** Последствие: если
   редактировать по `StartsWith("/workers/api_tls/clients/adminpanel")`, то
   `clients/adminpanel-extra` ошибочно получит свой ключ. Обнаружение:
   юнит-факт 4 (точные `adminpanel`, `adminpanel-extra`, `etcdnode`,
   `other`; у `adminpanel-extra` `key_pem` отсутствует) и WAF-факт 2 (тот
   же ключ `adminpanel-extra` редактируется); митигация: точное равенство
   для `adminpanel` и `etcdnode`, для остальных —
   `StartsWith("/workers/api_tls/clients/")`; зафиксировано в `09` §5
   задачей 0.
6. **`GET /api/admin-panel/config` и код 503 в каноне.** Последствие: если
   оставить `200, 503` в `07` §2 строке 47, код (in-memory снапшот,
   `EffectiveConfig.cs`) никогда не отдаст 503 — расхождение канона и кода;
   если ревью считает 503 обязательным, это вопрос к лиду до кода.
   Митигация: задача 0 исправляет строку 47 на `200` (как уже сделано для
   `GET /api/etcd/config` этапом 4), `PUT` сохраняет 503; тесты config
   проверяют 200/400/409/503 у `PUT`. Риск снимается ревью плана до кода.
7. **Maintenance и endpoint `http://<name>:2379`.** Последствие: в
   WAF-хосте (вне docker-сети) имена членов не резолвятся; в живом
   контейнере резолвятся. Обнаружение: WAF-факт 3
   (`AdminPanelClusterEndpointTests`) и живой тест 2 `ApiSectionsTests`;
   митигация: WAF-фикстура — единственный член `etcd-seed`, уже
   рерайтится `LocalhostRewritingGateway`; живой контур — `node1/2/3` в
   docker-сети; отказ статуса отдельного члена не даёт 503 (юнит-факт 5,
   `reachable=false`). Если в WAF член `etcd-seed` не рерайтится (например,
   имя изменится) — тест упадёт `reachable=false`, разбор по логам, не
   ослабление контракта.
8. **Общий ключ `/etcd/config` в `EtcdApiFixture`.** Последствие:
   WAF-тест `PutConfig_Valid_200` оставит изменённую декларацию и повлияет
   на `EtcdApiTests`/другие тесты. Обнаружение: WAF config-тесты и полная
   серия; митигация: снять исходное значение до `try`, восстановить
   `PutAsync`/`DeleteAsync` точного ключа в `finally`; `PUT` с 400/409 не
   мутирует; ключи keys-тестов — уникальные с GUID и удаляются точным
   `DeleteAsync` в `finally`; WAF-тесты cluster ничего не пишут.
9. **Метки метрик и формат `MeterListener`.** Последствие: метка не
   совпадает с каноном/ожиданием теста. Обнаружение: `AdminPanelRouteTests`
   (7 фактов, все 6 операций и коды 200/400/409/503) и grep-гейт §6 п.2;
   митигация: точные имена из §3.4, зафиксированные задачей 0 в `08` §4 и
   комментарии `EtcdApiMetrics.cs`; тест собирает теги `operation`/`code`
   как `DiscoveryRouteTests`. Новых серий метрик нет.
10. **Счётчики тестов.** Ожидаемые 491/92/126 выведены из §3.6; база
    469/77/126 — из принятого этапа 5 (лог
    `/tmp/datacluster-stage5-checks`, .NET 10); `b81e26c` — перевод на
    .NET 11 без изменения состава тестов. Если фактический базовый счётчик
    на `b81e26c` иной — остановиться и доложить лиду, не подгонять тесты;
    при фактическом расхождении после задач — разбор.
11. **Длительность интеграции и телеметрия.** Последствие: новая живая
    maintenance-проверка (3 члена) и WAF-тесты могут добавить секунды;
    при > 5 мин — обязательный онлайн-анализ по TESTS.md §2, не
    перезапуск. Митигация: WAF-тесты без снов, используют уже поднятый
    etcd; бюджеты фикстур не меняются; телеметрия фикстур сохраняется.
12. **Откат.** Необратимых шагов (миграций данных, удаления ключей etcd,
    изменения формата существующих ключей, удаления маршрутов/типов) нет:
    этап добавляет 6 маршрутов, 3 типа обработчиков, аддитивное поле
    `Kv.Version` и тесты, уточняет 4 документа канона. Откат — `git revert`
    коммитов задач (или удаление новых файлов/возврат изменённых
    `ApiModule.cs`, `EtcdApiMetrics.cs`, `Program.cs`, `Kv.cs`,
    `EtcdGateway.cs`, `FakeEtcdGateway.cs`, `PasswordHandlerTests.cs`,
    `DiscoveryRouteTests.cs`, `EtcdGatewayTests.cs`, `ApiSectionsTests.cs`,
    трёх документов `arch/etcdnode/` и `arch/adminpanel/02-etcd-contract.md`);
    данные etcd и контракт существующих
    потребителей не мигрируются, откат не требует действий в
    рантайме/томах.

## 8. Открытые вопросы

Нет. Все решения этапа 6 выводятся из спеки §4.1–§4.5, §5.2, §6.2, §7 и
канона `arch/etcdnode/{07-api.md,08-operability.md,09-api-sections.md,00-etcd-contract.md,10-etcd-auth.md}`,
`arch/adminpanel/02-etcd-contract.md` §1–§3, §6–§7. Недомолвки и противоречия
канона (код `GET /api/admin-panel/config`, правила `keys`/redaction,
форматы/порядок/частичный отказ `cluster/*`, метки счётчика, строка 111
`02-etcd-contract.md` §7) фиксируются
задачей 0 до кода (spec-first). Если ревью плана не согласится с
исправлением кода `GET /api/admin-panel/config` на `200` или с какой-либо
из формулировок задачи 0 — это вопрос к лиду до кода; поведение задач 1–4
от них зависит только в объёме кодов/форматов/меток.

## 9. Передача этапам 7–13

- **Этап 7 (политика контейнеров и серт):** этап 6 не меняет выпуск,
  хранение и передачу сертов; `keys` только читает существующие ключи
  `/workers/api_tls/**` с redaction (`key_pem`/`client_ca_key_pem`
  вырезаются, свой `clients/adminpanel` — нет). Этап 7 не меняет форматы
  ответов `keys`/`cluster/*` и redaction; передача клиентского серта панели
  через env — его зона.
- **Этапы 8–9 (StartupPanel):** этап 6 не трогает StartupPanel и бутстрап;
  `POST /api/admin-panel/keys` и `cluster/*` работают на живом
  аутентифицированном агенте (gateway с кредами), на seed до включения auth
  не вызываются (панель подключается после бутстрапа).
- **Этапы 10–11 (AdminPanel):** серверная часть операций панели готова:
  - `GET /api/admin-panel/config` — то же тело, что `GET /api/etcd/config`
    (200, без 503);
  - `PUT /api/admin-panel/config` — `{"nodes":N}`, коды 200/400/409/503,
    та же семантика, что `PUT /api/etcd/config`;
  - `POST /api/admin-panel/keys` — тело `{"prefixes":[...]}` (непустой
    массив непустых строк с ведущим `/`), ответ `{"items":[...]}`; элемент
    значения `key`/`value_b64`/`mod_revision`/`version` (base64 UTF-8
    значения после redaction), элемент ошибки `key`/`error` без значения;
    redaction по `09` §5; ключи не дублируются, порядок по ключу;
  - `GET /api/admin-panel/cluster/members|alarms|maintenance` — тела по
    `07` §2 (см. §3.3); maintenance отдаёт `reachable=false`/`errors` по
    недоступным членам в 200, 503 — только при отказе member list.
  Панель ходит только в свою секцию с mTLS CN `adminpanel`; список
  разрешённых на агенте пока все ключи; сужение — `t06`. Панели остаётся
  реализовать входные точки API из env, discovery (раз в 5 с, хранение
  последнего списка), серт из env, перевод чтений/мутаций на эти операции и
  удаление etcd-клиента (этапы 10–11), не меняя серверные форматы.
- **Этап 12 (харнесс в роли seed):** этап 6 переиспользует существующие
  фикстуры (`EtcdApiFixture` — голый etcd без auth; `EtcdNodeEnvironment` —
  3 узла с auth и паролем); новых фикстур/бюджетов не введено. WAF-тесты
  `keys`/`config`/`cluster` опираются на член `etcd-seed` и рерайт
  `LocalhostRewritingGateway`; при переходе харнесса на полную роль seed
  контракт фикстур (`EtcdApiFixture`/`EtcdNodeEnvironment`) должен
  сохраняться.
- **Этап 13 (интеграция и приёмка):** покрытия §6.2 «Чтение ключей
  панелью: фильтрация по префиксам (пока список = все ключи); кластерные
  метаданные» закрыты этапом 6 (юниты, WAF, живой CN); «Панель: не ходит в
  etcd; все данные через API» и приёмочный прогон стартовой панели —
  этапы 10–11/13. `PUT /api/admin-panel/config` семантика совпадает с
  `PUT /api/etcd/config` (общий `PutEtcdConfigHandler`), поэтому прокси
  панели этапа 11 не требует изменений на агенте.
