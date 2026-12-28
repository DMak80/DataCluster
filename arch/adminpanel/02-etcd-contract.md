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
| `/s3/clusters/` | `S3Clusters` | проекция S3-домена (декларации, факт, статусы наблюдения): из `secrets` только `root_user` и `access_keys[].{name,policy}`; `pki/**` и `nodes/<I>/pki` игнорируются, `root_password`/`access_key`/`secret_key` не разбираются и не сохраняются | `arch/s3-clusters/02-keys.md` §1–§3, `arch/s3-clusters/03-observation-statuses.md` §1, `arch/s3-clusters/06-secrets.md` §1, `arch/s3-clusters/09-panel.md` §1–§2 (именами файлов в тексте без ссылок) |

Панель не пишет etcd, в том числе домен S3: свой `key_pem` живёт только в
env контейнера и в API, UI и логи панели не отдаётся; чужие `cert_pem`
используются только для проверки.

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
| `S3Clusters` | `IReadOnlyList<S3ClusterInfo>` — разобранная проекция `/s3/clusters/**` без секретов и адресов воркеров; состав полей `S3ClusterInfo` и производных — таблица «Модели проекции `S3Clusters`» ниже |
| `S3WorkerActiveAddresses` | только `ACTIVE`-адреса `s3worker` из канала 1 (`GET /api/workers/s3worker/active-addresses`), источник — только канал 1; для алерта канала 2, не для маршрутизации |
| `S3WorkerAddressesKnown` | `true` только при успешном ответе канала 1 (включая ответ `{"items":[]}`); источник — только канал 1, для алерта канала 2 (§5, §7) |
| `EtcdSnapshot` | builtAt, etcdStatus, domain, workerCerts, workerEndpoints, workerHealth, alerts, parseErrors, s3Clusters, s3WorkerActiveAddresses, s3WorkerAddressesKnown |

### Модели проекции `S3Clusters`

| Тип | Поля |
|---|---|
| `S3ClusterInfo` | `Name`, `State`, `Platform`, `NodesDeclared`, `EtcdBackup`, `RootUser?`, `AccessKeys` (`IReadOnlyList<S3AccessKeyMeta>`), `CreatedUnix`, `Endpoints`, `Nodes` (`IReadOnlyList<S3NodeInfo>`), `Links` (`IReadOnlyList<S3ReplicationLink>`), `Denylist` (`IReadOnlyList<string>`), `Connectivity` (`S3ConnectivityInfo?`), `Sync` (`S3SyncInfo?`), `UnknownKeys` |
| `S3NodeInfo` | `Name`, `State`, `PlacedOn`, `Placement` (`S3Placement?`), `Resources` (`S3Resources?`), `Usage` (`S3Usage?`), `Denied` |
| `S3Placement` | `DockerHost?`, `SwarmNode?`, `SwarmLabels?` |
| `S3Resources` | `Cpu?`, `Mem?`, `Disk?` |
| `S3Usage` | `UsedBytes`, `TotalBytes`, `UpdatedUnix` |
| `S3AccessKeyMeta` | `Name`, `Policy` |
| `S3ReplicationLink` | `A`, `B` |
| `S3ConnectivityInfo` | `State`, `CheckedUnix`, `Links` (`IReadOnlyDictionary<string,IReadOnlyDictionary<string,string>>`), `ProbeError?` |
| `S3SyncPair` | `From`, `To`, `Missing`, `Extra`, `LagBytes?`, `LagObjects?` |
| `S3SyncInfo` | `State`, `CheckedUnix`, `Pairs` (`IReadOnlyList<S3SyncPair>`), `LastError?` |

Ответные DTO панели (camelCase, без `UnknownKeys`) и request-DTO —
[03-panels.md](03-panels.md) §2.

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
- Запрос `keys` тика панели содержит префиксы из
  [../etcdnode/07-api.md](../etcdnode/07-api.md) §2 («Тела операций») и
  дополнительно `/s3/clusters/` (на стороне агента разрешены все ключи,
  сужение — roadmap `t06`, `arch/etcdnode/07-api.md` не меняется):
  `/etcd/config`, `/etcd/nodes/`, `/etcd/snapshots`, `/settings/services/`,
  `/settings/adminpanel/`, `/settings/docker/network`, `/workers/api_tls/`,
  `/s3/clusters/`;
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
- Проекция `/s3/clusters/**` разбирается толерантно: неизвестные ключи и
  поля дают счётчик `unknownKeys`, битый JSON — `parseError` в снапшоте без
  падения тика, отсутствие `config.state` означает Active-кластер, секреты и
  PKI изолированы ([03-panels.md](03-panels.md) §2, §5).
- `S3WorkerActiveAddresses` и `S3WorkerAddressesKnown` получаются в тике из
  канала 1 (`GET /api/workers/s3worker/active-addresses`): `true` только при
  успешном ответе канала 1; отказ канала 1 (включая первый тик при
  `previous == null`) сохраняет прежние значения (`[]`/`false` при
  `previous == null`), алерт канала 2 не поднимается, детали тела не
  логируются. Успешный ответ с пустым списком `ACTIVE` даёт
  `S3WorkerAddressesKnown = true` и пустой `S3WorkerActiveAddresses`
  (critical-алерт `worker-api-unreachable:s3worker`, §7).
- Замена снапшота в `SnapshotStore` атомарна; сбойный тик ничего не меняет,
  следующий тик и есть ретрай.
- Канал 1 (§6) не заменяет discovery агентов: `WorkerApiGateway` по-прежнему
  берёт URL агентов из последнего списка discovery, а не из ответа
  `GET /api/admin-panel/workers/{type}`, и не используется для
  маршрутизации канала 2 (канал 2 перечитывает канал 1 on-demand).

## 6. Мутации

Панель в etcd не пишет: изменения etcd-контура идут через живой API EtcdNode,
изменения S3-домена — через канал 2 к S3Worker (ниже).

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

Мутации S3-домена идут по каналам 1+2: адреса — только
`GET /api/workers/s3worker/active-addresses` (канал 1), вызовы — напрямую на
`/api/*` S3Worker с mTLS CN `adminpanel` (канал 2).

| Действие панели | Путь `/api/s3/*` | Путь S3Worker |
|---|---|---|
| Создание кластера | `POST /api/s3/clusters` | `POST /api/s3/clusters` |
| Заявка удаления кластера | `DELETE /api/s3/clusters/{cluster}` | `DELETE /api/s3/clusters/{c}` |
| Добавление инстанса | `POST /api/s3/clusters/{cluster}/nodes` | `POST /api/s3/clusters/{c}/nodes` |
| Демонтаж инстанса | `DELETE /api/s3/clusters/{cluster}/nodes/{node}` | `DELETE /api/s3/clusters/{c}/nodes/{n}` |
| Мутация ресурсов инстанса | `PUT /api/s3/clusters/{cluster}/nodes/{node}/resources` | `PUT /api/s3/clusters/{c}/nodes/{n}/resources` |
| Замена графа репликации | `PUT /api/s3/clusters/{cluster}/links` | `PUT /api/s3/clusters/{c}/links` |
| Отзыв ключа инстанса | `POST /api/s3/clusters/{cluster}/nodes/{node}/deny` | `POST /api/s3/clusters/{c}/nodes/{n}/deny` |
| Снятие отзыва | `POST /api/s3/clusters/{cluster}/nodes/{node}/allow` | `POST /api/s3/clusters/{c}/nodes/{n}/allow` |
| Заявка ротации кредов | `POST /api/s3/clusters/{cluster}/rotations` | `POST /api/s3/clusters/{c}/rotations` |
| Внеплановый зонд | `POST /api/s3/clusters/{cluster}/sync-probe` | `POST /api/s3/clusters/{c}/sync-probe` |

Пути и валидация воркера — `arch/s3worker/07-api.md` §1, §3 (именем файла в
тексте без ссылки; тела и коды здесь не дублируются); `POST /api/s3/clusters`
добавляет `platform:"owns3"` при проксировании. DTO и коды панели —
[03-panels.md](03-panels.md) §1–§2, §5.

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
| 503 etcd или лидер etcd не определён/недоступен (агент клиентского запроса не знает лидера и не получает 503 «не-лидер») | 503 панели; cookie-сессия сохраняется, алерт `worker-api-unreachable` не меняется |
| нет `ACTIVE`-адресов `s3worker` при успешном ответе канала 1 | 503 мутаций `/api/s3/*`, cookie-сессия сохраняется, critical-алерт `worker-api-unreachable` target `s3worker` ([03-panels.md](03-panels.md) §4) |
| отказ канала 1 в тике (включая первый тик при `previous == null`) | прежние `S3WorkerActiveAddresses`/`S3WorkerAddressesKnown` сохраняются (`[]`/`false` при `previous == null`), алерт `worker-api-unreachable:s3worker` не поднимается; при отказе канала 1 on-demand мутации `/api/s3/*` отдают 503 без деталей тела |
| не-2xx ответ S3Worker (400/404/409/422/503) | код и тело пробрасываются без повтора; failover только на сетевой сбой/таймаут/401/403 ([03-panels.md](03-panels.md) §5) |
| невалидный JSON проекции `/s3/clusters/**` | `parseError` в снапшоте, тик не падает, значение не подменяется и в etcd домена не пишется ([03-panels.md](03-panels.md) §5) |
| неизвестные ключи/поля `/s3/clusters/**` | счётчик `unknownKeys`, тик не падает ([03-panels.md](03-panels.md) §5) |
