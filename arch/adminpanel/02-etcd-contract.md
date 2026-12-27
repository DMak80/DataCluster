# AdminPanel: контракт данных через API EtcdNode

Уровень 3. Данные через API EtcdNode: читаемые ключи, кластерные метаданные,
модель снапшота, poll и discovery, мутации и сбои. Родитель —
[README.md](README.md); соседи — [01-architecture.md](01-architecture.md),
[03-panels.md](03-panels.md); канон операций —
[../etcdnode/07-api.md](../etcdnode/07-api.md),
секции/авторизация/redaction —
[../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md).

## 1. Транспорт

- Панель к etcd не подключается: не читает ключи, не выполняет кластерные
  вызовы etcd (список членов, статус, тревоги — операции секции), не
  использует lease-ключи живости агентов; единственный источник — API
  EtcdNode, секция `/api/admin-panel/*`, mTLS, CN `adminpanel`
  ([../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §2).
- Адреса и статус воркеров панель не читает из etcd и не добавляет
  `/workers/coordination/**`, `/workers/counts/**` в `PanelKeyPrefixes.All`;
  источник — канал 1 (§6).
- Клиентский серт — из env (`ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`;
  §2 «Читаемые ключи», строка `/workers/api_tls/clients/<name>`); доверие
  серверным сертам — `client_ca_pem` (`ADMINPANEL_API__TLS__CLIENT_CA_PEM`,
  инжектирует лидер EtcdNode).
- Watch нет: обновление снапшота — poll-цикл (§5).

## 2. Читаемые ключи

Чтение — `POST /api/admin-panel/keys` с точными префиксами панели; список
разрешённых на стороне агента = все ключи (сужение — roadmap `t06`); тело
операции и ответ — [../etcdnode/07-api.md](../etcdnode/07-api.md) §2 (не
дублировать). Таблица — маппинг «ключ/префикс → модель → канон»:

| Ключ/префикс | В модель | Назначение | Канон |
|---|---|---|---|
| `/etcd/config` | `EtcdDomainInfo` | декларация N managed-узлов; отсутствие = 0 | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/etcd/nodes/*/state`, `/etcd/nodes/*/placed_on` | `EtcdDomainInfo` | состояния и размещение managed-узлов | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/etcd/nodes/used/<name>` | `EtcdDomainInfo.UsedNames` | реестр выданных managed-имён; классификация managed/external | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1, [../etcdnode/05-membership.md](../etcdnode/05-membership.md) §5 |
| `/etcd/snapshots` | `EtcdSnapshotExportInfo` | статус DR-выгрузки | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1, §3 |
| `/workers/api_tls/etcdnode` | `WorkerApiCert` | серверный серт: только метаданные и `client_ca_pem`; `key_pem` и `client_ca_key_pem` панель не читает и не отдаёт | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/workers/api_tls/servers/etcdnode/<name>` | `WorkerCertEntry` с ключом `<name>` | индивидуальный серт managed-узла: только метаданные и `cert_pem`; `key_pem` маскируется на агенте; префикс уже входит в запрос `keys` (§5) | [../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5 |
| `/workers/api_tls/clients/<name>` | `WorkerApiCert` | свой `adminpanel` — `cert_pem`+`key_pem` получаются через env при создании контейнера ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1); чужие клиенты — только `cert_pem` через `keys` с redaction ([../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5) | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/settings/services/**` | проверка сертов | только имена сервисов и `api-client` | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6 |
| `/settings/adminpanel/**` | — | входит в точный набор префиксов запроса `keys` ([../etcdnode/07-api.md](../etcdnode/07-api.md) §2); значения панелью не разбираются: хэш пароля и TLS-материал панели приходят из env (`ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`); формат ключей — [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7 | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7 |
| `/settings/docker/network` | auth/сеть | имя сети для проверки пароля и отображения | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §5 |

Панель не пишет etcd: свой `key_pem` живёт только в env контейнера и в API,
UI и логи панели не отдаётся; чужие `cert_pem` используются только для
проверки.

## 3. Кластерные метаданные

- Кластерные метаданные — `GET /api/admin-panel/cluster/members|alarms|maintenance`;
  тела — [../etcdnode/07-api.md](../etcdnode/07-api.md) §2 (не дублировать).
- Маппинг в `EtcdStatus` (панельный факт): maintenance — reachable, latency,
  version, dbSize, leader, raftTerm, errors; members — `EtcdStatus.members`:
  id, name, peer_urls, client_urls, is_learner (лидер в PanelMember не хранится — вычисляется из maintenance.leader → LeaderMemberId); alarms — alarms etcd.

Результат участвует в `EtcdStatus` и алертах
([03-panels.md](03-panels.md) §4).

- Маппинг `GET /api/admin-panel/cluster/maintenance` в
  `EtcdStatus.Endpoints`: `url` = `endpoint`, `reachable` = `reachable`,
  `version` = `version`, `dbSizeBytes` = `db_size`, `leaderMemberId` = id
  члена при `leader=true` (иначе `null`), `raftTerm` = `raft_term`,
  `errors` = `errors`; `latencyMs` — длительность запроса
  `GET /api/admin-panel/cluster/maintenance`, применённая к достижимым
  членам; `raftIndex` — `null` (API его не отдаёт); у недостижимого члена
  `latencyMs`/`version`/`dbSizeBytes`/`leaderMemberId`/`raftTerm` — `null`.

## 4. Модель снапшота

Immutable records; состав полей:

| Тип | Поля |
|---|---|
| `EtcdStatus` | endpoints, members, leader, alarms, quorum, lastRefresh, consecutiveFailures |
| `EtcdDomainInfo` | config N; managed nodes (`state`, `placedOn`); `UsedNames` (managed-имена из `/etcd/nodes/used/`); snapshots export; API endpoints |
| `EtcdSnapshotExportInfo` | state, lastUploadedUnix, lastObject, lastSha256, sizeBytes, intervalMin, error |
| `WorkerApiCert` | subject, issuer, SAN, notBefore, notAfter, thumbprint, updatedUnix, updatedBy, validity |
| `WorkerCerts` | запись `"etcdnode"` (общий серт `/workers/api_tls/etcdnode`) и записи `"<instance>"` (индивидуальные серты `/workers/api_tls/servers/etcdnode/<instance>`); выбор целевого серта инстанса — [03-panels.md](03-panels.md) §3 |
| `WorkerEndpoint` | url, instance, sinceUnix, certThumbprint; источник — ответ discovery ([../etcdnode/07-api.md](../etcdnode/07-api.md) §3) |
| `WorkerHealth` | instanceId, healthy, error, checkedUnix |
| `Alert` | kind, severity, target, message, details, sinceUnix, remedy |
| `EtcdSnapshot` | builtAt, etcdStatus, domain, workerCerts, workerEndpoints, workerHealth, alerts |

Журнал работ `/etcd/work` и тип `WorkJournalInfo` не входят: ключ вне
панельного контракта
([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1).

## 5. Poll и discovery

- Тик refresher (`AdminPanel:Etcd:RefreshIntervalSeconds`, 3 c) вызывает
  `keys` + `cluster/*`.
- Входные точки — env `ADMINPANEL_API__ENDPOINTS__0..N`
  ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6.1 —
  единственное место).
- Порядок: входные точки опрашиваются, пока одна не ответит; далее discovery
  `GET /api/discovery/nodes` раз в 5 с; последний полученный список хранится
  и используется при сбое опроса; все входные точки мертвы — повтор опроса
  входных точек. Механика ключа и формат массива —
  [../etcdnode/07-api.md](../etcdnode/07-api.md) §3.
- Клиент discovery (панель): интервал опроса фиксирован — 5 с (не
  настраивается); первый опрос — при старте контейнера. Кандидаты одного
  тика: URL последнего полученного списка discovery (если список непуст),
  затем входные точки из env; невалидные и повторяющиеся URL
  пропускаются, перебор последовательный до первого ответа `200`. Ответ
  `200` с JSON-массивом (включая пустой `[]`) заменяет последний список
  целиком; при отказе всех кандидатов (сеть/таймаут/не `200`/тело не
  JSON-массив) сохраняется последний полученный список; пустой список —
  до первого успеха и после успешного `[]`.
- Элемент ответа discovery разбирается толерантно: принимаются только
  объекты с `url` — абсолютным `https`-URL с хостом — и `instance` —
  непустой строкой; `since_unix` отсутствует/не число → `0`;
  `cert_thumbprint` отсутствует/не строка → `null`; невалидные элементы
  пропускаются, валидные сохраняются в порядке ответа. Тело не JSON-массив
  или битый JSON — отказ опроса (последний список сохраняется).
- Запросы discovery идут по HTTPS через тот же mTLS-клиент панели:
  серверный серт проверяется по `ADMINPANEL_API__TLS__CLIENT_CA_PEM`,
  клиентский серт из env передаётся при наличии; discovery открыт без
  аутентификации ([../etcdnode/07-api.md](../etcdnode/07-api.md) §3),
  отсутствие клиентского серта не мешает опросу discovery.
- Последний список discovery — единственный источник
  `EtcdSnapshot.WorkerEndpoints` (§4) и адресов failover/health агентов
  (`WorkerApiGateway`, `WorkerHealthPoller`); `/etcd/api/*` панель не
  читает. Сбой discovery не отменяет использование последнего списка:
  API-вызовы продолжают failover по нему; пустой список — 503 мутаций и
  алерт `worker-api-unreachable` ([03-panels.md](03-panels.md) §4).
- Запрос `keys` тика панели содержит точные префиксы из
  [../etcdnode/07-api.md](../etcdnode/07-api.md) §2 («Тела операций»):
  `/etcd/config`, `/etcd/nodes/`, `/etcd/snapshots`, `/settings/services/`,
  `/settings/adminpanel/`, `/settings/docker/network`, `/workers/api_tls/`;
  значения `/settings/adminpanel/**` и `/settings/docker/network` из этого
  ответа снапшот не разбирает (сеть читает тик настроек панели). Ответ
  разбирается в KV-модель панели: элемент с `error` — `KeyParseError`, не
  отказ тика; прочие несоответствия контракту и ошибки чтения `keys` —
  отказ тика с сохранением прежнего снапшота. Сбой
  `cluster/members`/`cluster/alarms` не отменяет тик: соответствующий
  список пуст, в `errors` активного endpoint добавляется
  `cluster/members: …`/`cluster/alarms: …`; сбой `cluster/maintenance` или
  отсутствие достижимых членов — отказ тика (`etcd-unreachable`).
  В отказе тика `EtcdSnapshot.WorkerEndpoints` и `WorkerHealth` берутся из
  текущего последнего списка discovery.
- Замена снапшота в `SnapshotStore` атомарна; сбойный тик ничего не меняет,
  следующий тик и есть ретрай.
- Канал 1 (§6) не заменяет discovery агентов: `WorkerApiGateway` по-прежнему
  берёт URL агентов из последнего списка discovery, а не из ответа
  `GET /api/admin-panel/workers/{type}`.

## 6. Мутации

Панель в etcd не пишет; все изменения идут через живой API EtcdNode.

| Действие панели | Путь | Прокси на агент (секция `admin-panel`) |
|---|---|---|
| «Поддерживать N узлов» | UI `PUT /api/etcd/config` (путь панели не меняется; проксируется на живой агент, валидация и коды — на агенте, [../etcdnode/07-api.md](../etcdnode/07-api.md) §2) | `PUT /api/admin-panel/config` (тело и коды — [../etcdnode/07-api.md](../etcdnode/07-api.md) §2) |
| Эффективный конфиг | UI `GET /api/workers/etcdnode/effective-config` | `GET /api/admin-panel/config` |
| Проверка сертов | поле `certs` ответа `GET /api/workers` (отдельного эндпоинта проверки сертов клиентов/целевых сертов по `keys` нет; проверка серверных сертов воркеров — `GET /api/workers/{type}/server-cert`) | данные — из `POST /api/admin-panel/keys` с redaction ([../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5) |
| Останов/рестарт узла | НЕТ: операция EtcdNode, панель её не вызывает ([../etcdnode/07-api.md](../etcdnode/07-api.md) §2) | — |
| Задать число воркеров типа | `PUT /api/workers/{type}/count` | `PUT /api/admin-panel/workers/{type}/count` |
| Адреса и статус воркеров типа | `GET /api/workers/{type}` | `GET /api/admin-panel/workers/{type}` |
| Активные адреса воркеров типа | `GET /api/workers/{type}/active-addresses` | `GET /api/admin-panel/workers/{type}` |
| Генерация серверных сертов воркеров | `POST /api/workers/{type}/server-cert` (для `etcdnode` → 404: процесс K не применяется, [../etcdnode/07-api.md](../etcdnode/07-api.md) §2; для `s3worker` — без изменений) | `POST /api/admin-panel/workers/{type}/server-cert` |
| Проверка серверных сертов воркеров | `GET /api/workers/{type}/server-cert` (для `etcdnode` → 404: процесс K не применяется, [../etcdnode/07-api.md](../etcdnode/07-api.md) §2; для `s3worker` — без изменений) | `GET /api/admin-panel/workers/{type}/server-cert` |

Тела запросов, ответы и коды 4 операций канала 1 — единственный источник
[../etcdnode/07-api.md](../etcdnode/07-api.md) §2 (не дублировать); DTO панели
и коды её эндпоинтов — [03-panels.md](03-panels.md) §1–§2.

Выпуск серверных сертов воркеров по контейнерам вызывается из панели через
канал 1; загрузка/удаление сертов в панели нет, выпуск выполняет EtcdNode
([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1).

## 7. Обработка сбоев

| Случай | Поведение |
|---|---|
| список discovery пуст (все входные точки не отвечают) | мутации и чтение — 503; critical-алерт `worker-api-unreachable` |
| API-нода умерла между тиками | failover на следующий живой endpoint из списка discovery |
| кворума нет | алерт `etcd-no-quorum`; KV может быть stale |
| битый JSON | только для редактируемого секретного значения (ключа, требующего redaction), не являющегося JSON-объектом, — элемент `{"key","error"}` без `value_b64`; несекретный битый JSON приходит как есть (raw base64) и разбирается панелью как ошибка парсинга ([../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5) |
| все endpoints недоступны | прежний снапшот, `reachable=false`, алерт `etcd-unreachable` |
| нет клиентского серта | вызовы API недоступны (mTLS); панель в режиме «нет данных» (см. [01-architecture.md](01-architecture.md) §7) |
| невалидный ответ канала 1 | 503 панели без деталей тела; cookie-сессия сохраняется, снапшот не меняется ([01-architecture.md](01-architecture.md) §7) |
| 404 неизвестный тип | 404 панели (тип не в реестре `etcdnode`, `s3worker`) |
| 409 гвард кворума | 409 панели (проброс ответа канала 1) |
| 503 etcd или не-лидер | 503 панели; cookie-сессия сохраняется, алерт `worker-api-unreachable` не меняется |
