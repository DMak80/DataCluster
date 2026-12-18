# AdminPanel: контракт etcd

Уровень 3. Чтение etcd, модель снапшота, poll и мутации панели. Родитель —
[README.md](README.md); архитектура — [01-architecture.md](01-architecture.md);
страницы и DTO — [03-panels.md](03-panels.md). Форматы ключей — только в
[../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
(§1, §5–§7); API агента — [../etcdnode/07-api.md](../etcdnode/07-api.md).

## 1. Транспорт

- HTTP JSON gateway `/v3/*` etcd (не gRPC): `POST /v3/kv/range` c
  base64-ключами и `range_end` для префикса; `POST /v3/cluster/member/list`,
  `POST /v3/maintenance/status`, `POST /v3/maintenance/alarm`.
- Watch не используется: обновление снапшота — poll-цикл (§5).

## 2. Читаемые ключи

| Ключ/префикс | В модель | Назначение | Канон |
|---|---|---|---|
| `/etcd/config` | `EtcdDomainInfo` | декларация N managed-узлов; отсутствие = 0 | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/etcd/nodes/*/state`, `/etcd/nodes/*/placed_on` | `EtcdDomainInfo` | состояния и размещение managed-узлов | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/etcd/snapshots` | `EtcdSnapshotExportInfo` | статус DR-выгрузки | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1, §3 |
| `/etcd/api/*` | `WorkerEndpoint[]` | живые URL API агентов для мутаций и health | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/workers/api_tls/etcdnode` | `WorkerApiCert` | серверный серт: только метаданные и `client_ca_pem`; `key_pem` и `client_ca_key_pem` панель не читает и не отдаёт | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/workers/api_tls/clients/<name>` | `WorkerApiCert` | свой `adminpanel` — `cert_pem`+`key_pem`; чужие клиенты — только `cert_pem` для проверки | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| `/settings/services/**` | проверка сертов | только имена сервисов и `api-client` | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6 |
| `/settings/adminpanel/**` | auth/HTTPS | хэш пароля, серт и ключ панели | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7 |
| `/settings/docker/network` | auth/сеть | имя сети для проверки пароля и отображения | [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §5 |

Панель никогда не пишет `/etcd/**` и `/workers/api_tls/**`. Свой
клиентский `key_pem` читается из `/workers/api_tls/clients/adminpanel`
для mTLS, но не отдаётся в API, UI и логи; чужие `cert_pem` используются
только для проверки.

## 3. Кластерные метаданные etcd

| Вызов gateway | В модель |
|---|---|
| `POST /v3/maintenance/status` на каждый endpoint | reachable, latency, version, dbSize, leader, raftTerm, errors |
| `POST /v3/cluster/member/list` на активный endpoint | `EtcdStatus.members`: id, name, peer/client URLs, признак лидера |
| `POST /v3/maintenance/alarm` на активный endpoint | alarms etcd |

Результат участвует в `EtcdStatus` и алертах
([03-panels.md](03-panels.md) §4).

## 4. Модель снапшота

Immutable records; состав полей:

| Тип | Поля |
|---|---|
| `EtcdStatus` | endpoints, members, leader, alarms, quorum, lastRefresh, consecutiveFailures |
| `EtcdDomainInfo` | config N; managed nodes (`state`, `placedOn`); snapshots export; API endpoints |
| `EtcdSnapshotExportInfo` | state, lastUploadedUnix, lastObject, lastSha256, sizeBytes, intervalMin, error |
| `WorkerApiCert` | subject, issuer, SAN, notBefore, notAfter, thumbprint, updatedUnix, updatedBy, validity |
| `WorkerEndpoint` | url, instance, sinceUnix, certThumbprint |
| `WorkerHealth` | instanceId, healthy, error, checkedUnix |
| `Alert` | kind, severity, target, message, details, sinceUnix, remedy |
| `EtcdSnapshot` | builtAt, etcdStatus, domain, workerCerts, workerEndpoints, workerHealth, alerts |

Журнал работ `/etcd/work` и тип `WorkJournalInfo` не входят: ключ вне
панельного контракта
([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1).

## 5. Стратегия poll

- Тик `SnapshotRefresher` — каждые `AdminPanel:Etcd:RefreshIntervalSeconds`
  (3 c).
- Тик читает наблюдаемые префиксы и метаданные; при изменении любого KV,
  member list, alarm или факта endpoint — пересборка снапшота, парсеры и
  `AlertEngine`; при полном совпадении — только штампы свежести.
- Замена снапшота в `SnapshotStore` — атомарная; сбойный опрос ничего не
  меняет, следующий тик и есть ретрай; при недоступности etcd остаётся
  прежний снапшот и появляется stale-алерт.

## 6. Мутации

Панель в etcd не пишет; все изменения идут через живой API EtcdNode.

| Действие | Реализация |
|---|---|
| «Поддерживать N узлов» | `PUT /api/etcd/config` панели → `PUT /api/etcd/config` живого агента; валидация 0..7 и гвард кворума на агенте, панель дублирует для UX; коды 200/400/409/503 |
| Рестарт узла | `POST /api/workers/etcdnode/{id}/restart` панели → `POST /api/restart` агента |
| Эффективный конфиг | `GET /api/workers/etcdnode/effective-config` → `GET /api/config` живого агента, read-only |
| Проверка сертов | часть ответа `GET /api/workers`: серверный серт и все сервисы `api-client=true`; read-only, отдельного эндпоинта нет |

Выпуска, загрузки и удаления сертов в панели нет: выпуск — зона EtcdNode
([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1).

## 7. Обработка сбоев

| Случай | Поведение |
|---|---|
| нет живых `/etcd/api/*` | мутации и on-demand конфиг — 503; critical-алерт `worker-api-unreachable` |
| endpoint умер между тиками | failover на следующий живой endpoint |
| кворума нет | алерт `etcd-no-quorum`; KV может быть stale |
| битый JSON | `ParseError`-запись, сам ключ не трогается |
| все endpoints недоступны | прежний снапшот, `reachable=false`, алерт `etcd-unreachable` |
