# EtcdNode: контракт домена `/etcd/*`

Уровень 3. Ключи домена и координационного слоя, их форматы, писатели,
читатели и инварианты записи. Модель агента — [01-agent.md](01-agent.md);
значения перечислений — [processes/enums.md](processes/enums.md); процессы —
[processes/a-membership.md](processes/a-membership.md),
[processes/b-node-supervisor.md](processes/b-node-supervisor.md),
[processes/c-snapshot-export.md](processes/c-snapshot-export.md),
[processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md).

Ключи прежних доменов и серт API прежнего воркера не читаются и не
пишутся; миграция не выполняется.

## 1. Ключи

| Ключ | Формат | Пишет | Читает | Назначение |
|---|---|---|---|---|
| `/etcd/config` | JSON `{"nodes":N,"created_unix":T}` | API-обработчик любого агента (`PUT /api/etcd/config`) | каждый агент (в т.ч. seed вне зависимости от лидер-клейма); панель | декларация числа managed-узлов; 0/отсутствие — только наблюдение (external-контур, стенд) |
| `/etcd/nodes/<k>/state` | строка `NOT_INITIALIZED\|PROVISIONING\|RUNNING\|UNREACHABLE\|REMOVING` | агент-лидер | панель | жизненный цикл managed-узла |
| `/etcd/nodes/<k>/placed_on` | строка — имя docker-хоста (Plain — единственный; Swarm — swarm-нода) | агент-лидер | панель | фактическое размещение (после резолва размещения, [04-placement.md](04-placement.md) §4) |
| `/etcd/leader` | lease TTL 15 с | агент-лидер | агент | единый лидер-клейм на кластер: состав/надзор и DR-слепки/обслуживание |
| `/etcd/instances/<id>` | lease TTL 15 с; значение — имя узла (`etcd-node-<k>`, `etcd-seed`, внешние `etcdN`) | каждый агент — свой `<id>` | диагностика | живость агента; `<id>` — имя узла |
| `/etcd/api/<id>` | lease TTL 15 с, JSON `{"url","instance","since_unix","cert_thumbprint"?}` | каждый агент — свой `<id>` | панель | дискавери API; URL — `https://<имя узла>:8080` (`https://etcd-node-<k>:8080`, `https://etcd-seed:8080`) |
| `/etcd/work` | JSON `{"op","phase","updated_unix","instance","last_error"?}` | агент-лидер | диагностика | журнал фаз состава и надзора (journal-before-manipulations) |
| `/etcd/snapshots` | JSON `{"state":"OK"\|"FAILED","last_uploaded_unix"?,"last_object"?,"last_sha256"?,"size_bytes"?,"interval_min"?,"error"?}` | агент-лидер | панель | статус DR-выгрузки (семантика покрытия — §3) |
| `/workers/api_tls/etcdnode` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","client_ca_pem"?:"<PEM>","updated_unix":<unix>,"updated_by":"<username>"}` | панель; seed (bootstrap — §5) | каждый агент | серверный серт mTLS API; `client_ca_pem` — CA клиентских сертов для mTLS (опционально: ключ без поля валиден, CA тогда берётся из env-фоллбека — [01-agent.md](01-agent.md) §3) |

`/etcd/*` пишет только агент EtcdNode: каждый узел — свои
`/etcd/instances/<id>` и `/etcd/api/<id>`, лидер — общие ключи
(`/etcd/nodes/*`, `/etcd/work`, `/etcd/snapshots`), API-обработчик любого
агента — `/etcd/config`.
Панель читает `/etcd/config`, `/etcd/nodes/*`, `/etcd/snapshots`,
`/etcd/api/*`; `/workers/api_tls/etcdnode` пишет панель, а на бутстрапе — seed ([§5](#5-ветка-settings--конфигурация-контура)). Координационные
ключи `/etcd/{leader,instances,work}` вне
панельного контракта. Unknown-ключи — не ошибка (толерантные парсеры, как
pg/kafka/valkey/s3).

## 2. Инварианты записи

- **Декларация** — замещается целиком: RMW по `mod_revision` (ключа нет —
  txn `version==0`), `created_unix` исходной декларации сохраняется при
  каждой замене. Проигранная гонка — транзиент, клиент повторяет. На
  бутстрапе seed пишет декларацию единожды — txn-гард `version==0`
  ([§5](#5-ветка-settings--конфигурация-контура)); существующая декларация
  seed-ом не перезаписывается.
- **Журнал** — journal-before-manipulations: запись фазы предшествует
  docker/member-мутации; takeover продолжает фазу по фактам, а не по журналу
  вслепую. Ключ журнала — БЕЗ суффикса кластера (домен один).
- **Состояния узла** — пишет только агент-лидер; переходы описаны в
  [processes/enums.md](processes/enums.md).
- **Единый лидер** — txn-захват `/etcd/leader` `version==0` под lease TTL
  15 с; потеря lease прерывает обе лидерские функции (состав/надзор и
  слепки/обслуживание; cancellation-гвард), клэйм переходит ≤ TTL + тик
  скана. Второго лидер-клейма для бэкапов нет.

## 3. Статус DR-выгрузки

- `state` — `OK` (объект последнего слепка подтверждённо лежит в S3 —
  покрытие достигнуто; durable-гарантий до mesh-репликации нет, объект
  лежит на одной машине — [02-snapshots.md](02-snapshots.md) §4) либо
  `FAILED` (объекта нет: put не подтверждён; сообщение — в `error`, поля
  последнего успеха сохраняются). Ретенция — обслуживание после покрытия:
  выполняется независимо от исхода записи статус-ключа, её сбой/пропуск
  `state` НЕ меняют и покрытие не отменяют ([02-snapshots.md](02-snapshots.md) §4).
- **Сбой записи статус-ключа** — не меняет вердикт выгрузки: при
  подтверждённом put выгрузка УСПЕШНА (объект в S3), `FAILED` не пишется,
  ключ остаётся прежним (устаревает), панель показывает прежний `OK`,
  автоматического алерта нет; цикл получает ОТДЕЛЬНЫЙ сигнал повтора
  обслуживания (не `Result.Failed`: успех выгрузки от отказа различим) и на
  следующем проходе повторяет put того же ключа и запись статуса
  ([02-snapshots.md](02-snapshots.md) §4).
- `last_uploaded_unix` — метка покрываемого слепка, взятая из ИМЕНИ
  единственного объекта (время снятия, не время заливки): инвариант
  отставания сравнивает её с новейшим локальным слепком узла. Фактическое
  время заливки не хранится нигде — механизмам не требуется.
- `last_object` — ключ единственного объекта слепка, реально лежащего в S3
  (формат ключа — [02-snapshots.md](02-snapshots.md) §4);
  `last_sha256` и `size_bytes` считаются из загруженного файла: sha256 —
  контрольная сумма байтов (та же, что в поле `-s` имени), `size_bytes` —
  длина файла; `last_sha256` — наблюдаемость (в решении о записи не
  участвует).
- `interval_min` — эффективный плановый интервал для панельного
  stale-алерта (порог — один интервал).
- Поле `enabled` НЕ пишется: выгрузка безусловна, «не настроено» отражает
  `FAILED` с маркером `etcd-backup-missing` ([02-snapshots.md](02-snapshots.md) §1).

## 4. Читаемые ключи чужих доменов

Агент читает (и никогда не пишет) `/s3/clusters/<C>/{config,endpoints,secrets}`
etcd-backup кластера: признак `etcd_backup=true`, адреса инстансов и креды
ключа `backups` — живой резолв цели на каждую попытку выгрузки
([02-snapshots.md](02-snapshots.md) §1). Ключ `backups` для etcd-backup
кластера содержит спец-ключ из env S3Worker.

## 5. Ветка `/settings/**` — конфигурация контура

Конфигурация контура хранится в etcd — единая точка правды. Значения —
строки, один параметр — один ключ. Читатели — агенты (managed/external:
конфигурация из etcd, env-фоллбек при отсутствии ключей —
[01-agent.md](01-agent.md) §3); писатель — seed как bootstrap-писатель
(см. ниже). `/settings/swarm/**` — задел на будущее (не реализуется).

| Ключ | Формат | Значение по умолчанию | Читает |
|---|---|---|---|
| `/settings/mode` | строка: `docker` (единственное значение; таблица — [processes/enums.md](processes/enums.md)) | — | агент (docker-транспорт) |
| `/settings/docker/hosts/<i>/name` | строка — имя docker-хоста | — | агент |
| `/settings/docker/hosts/<i>/endpoint` | строка — endpoint Engine API (`tcp://host:2375`, `unix:///var/run/docker.sock`) | — | агент |
| `/settings/docker/network` | строка — имя единой сети контура | — | агент |
| `/settings/docker/image` | строка — образ узла | `datacluster/etcdnode:dev` | агент |
| `/settings/docker/tls/ca` | PEM | — | агент |
| `/settings/docker/tls/cert` | PEM | — | агент |
| `/settings/docker/tls/key` | PEM | — | агент |
| `/settings/docker/ssh/key` | PEM | — | агент |
| `/settings/docker/ssh/fingerprint` | строка `sha256:<hex>` | — | агент |
| `/settings/etcdnode/thresholds/nodeBootSec` | целое | 100 | агент |
| `/settings/etcdnode/thresholds/nodeDeadSec` | целое | 300 | агент |
| `/settings/etcdnode/thresholds/healthIntervalSec` | целое | 15 | агент |
| `/settings/etcdnode/loops/scanIntervalSec` | целое | 5 | агент |
| `/settings/etcdnode/loops/keepaliveSec` | целое | 5 | агент |
| `/settings/etcdnode/loops/watchdog/enabled` | `true`\|`false` | `true` | агент |
| `/settings/etcdnode/loops/watchdog/multiplier` | целое | 2 | агент |
| `/settings/etcdnode/loops/watchdog/checkIntervalSec` | целое | 15 | агент |
| `/settings/etcdnode/snapshots/intervalMin` | целое | 60 | агент |
| `/settings/etcdnode/snapshots/minIntervalSec` | целое | 5 | агент |
| `/settings/etcdnode/snapshots/retryIntervalSec` | целое | 300 | агент |
| `/settings/etcdnode/snapshots/timeoutSec` | целое | 30 | агент |
| `/settings/etcdnode/snapshots/retentionFiles` | целое | 3 | агент |
| `/settings/etcdnode/snapshots/retentionObjects` | целое | 3 | агент |
| `/settings/etcdnode/snapshots/maintenanceIntervalMin` | целое | 60 | агент |
| `/settings/etcdnode/s3/caPem` | PEM (опциональный: ключа нет = «CA не задан», дефолта нет) | — | агент (доверие CA https-цели S3-слепков, [02-snapshots.md](02-snapshots.md) §1) |

Значение по умолчанию в таблице — дефолт канона
([01-agent.md](01-agent.md) §3): при отсутствии ключа агент берёт значение
из env-фоллбека, у env в свою очередь те же дефолты. Неизвестные ключи
префикса `/settings/` — не ошибка (толерантный парсинг, агент игнорирует).

### Инварианты записи и live-обновления

- **Seed — единственный bootstrap-писатель** ([processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md)
  §0): member-list check ДО любых записей; если seed в member list не один —
  штатная остановка, ничего не пишется; если один — txn-записи ТОЛЬКО
  отсутствующих ключей (`/settings/**`, `/workers/api_tls/etcdnode`,
  `/etcd/config`). Существующие ключи не перезаписываются — повторный seed
  НЕ затирает ручные/продовые настройки. Частичный успех допустим: каждый
  ключ — независимое txn-условие отсутствия. `/etcd/config` — txn-гард
  `version==0` (единственная запись декларации, см. §2).
- **Fail-fast инварианты конфигурации применяются и к значениям из etcd**:
  пороги (`NodeBootSec` ≤ 100 и > 0; `NodeDeadSec` > 0;
  `HealthIntervalSec` > 0), параметры слепков (`RetentionFiles` ≥ 3 и
  ≤ `RetentionObjects`; `RetentionObjects` ≥ 1; остальные > 0), watchdog-
  гард (`scan/keepalive` < `multiplier × check` — [01-agent.md](01-agent.md) §3).
  Невалидный набор не применяется: прежние значения сохраняются, факт
  отказа — в лог агента.
- **Live-обновление принимается атомарно**: агент читает весь префикс
  `/settings/`, валидирует набор (инварианты выше) и только затем
  применяет ([01-agent.md](01-agent.md) §3).
