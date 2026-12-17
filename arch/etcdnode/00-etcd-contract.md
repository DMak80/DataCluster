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
| `/etcd/locks/portalloc` | lease TTL 15 с | агент-лидер | агент | глобальный portalloc-клэйм |
| `/etcd/instances/<id>` | lease TTL 15 с; значение — имя узла (`etcd-node-<k>`, `etcd-seed`, внешние `etcdN`) | каждый агент — свой `<id>` | диагностика | живость агента; `<id>` — имя узла |
| `/etcd/api/<id>` | lease TTL 15 с, JSON `{"url","instance","since_unix","cert_thumbprint"?}` | каждый агент — свой `<id>` | панель | дискавери API; URL — `https://<имя узла>:8080` (`https://etcd-node-<k>:8080`, `https://etcd-seed:8080`) |
| `/etcd/portalloc` | JSON `{"<k>":{"host":"h1","client":18100}}` | агент-лидер | агент | закрепление host-портов клиентской грани managed-узлов (peer — имена сети, без host-портов; переживает rebuild) |
| `/etcd/work` | JSON `{"op","phase","updated_unix","instance","last_error"?}` | агент-лидер | диагностика | журнал фаз состава и надзора (journal-before-manipulations) |
| `/etcd/snapshots` | JSON `{"state":"OK"\|"FAILED","last_uploaded_unix"?,"last_object"?,"last_sha256"?,"size_bytes"?,"interval_min"?,"error"?}` | агент-лидер | панель | статус DR-выгрузки (семантика покрытия — §3) |
| `/workers/api_tls/etcdnode` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<unix>,"updated_by":"<username>"}` | панель | каждый агент | серверный серт mTLS API |

`/etcd/*` пишет только агент EtcdNode: каждый узел — свои
`/etcd/instances/<id>` и `/etcd/api/<id>`, лидер — общие ключи
(`/etcd/nodes/*`, `/etcd/portalloc`, `/etcd/work`, `/etcd/snapshots`,
`/etcd/locks/portalloc`), API-обработчик любого агента — `/etcd/config`.
Панель читает `/etcd/config`, `/etcd/nodes/*`, `/etcd/snapshots`,
`/etcd/api/*`; `/workers/api_tls/etcdnode` пишет панель. Координационные
ключи `/etcd/{leader,instances,locks/portalloc,portalloc,work}` вне
панельного контракта. Unknown-ключи — не ошибка (толерантные парсеры, как
pg/kafka/valkey/s3).

## 2. Инварианты записи

- **Декларация** — замещается целиком: RMW по `mod_revision` (ключа нет —
  txn `version==0`), `created_unix` исходной декларации сохраняется при
  каждой замене. Проигранная гонка — транзиент, клиент повторяет.
- **Журнал** — journal-before-manipulations: запись фазы предшествует
  docker/member-мутации; takeover продолжает фазу по фактам, а не по журналу
  вслепую. Ключ журнала — БЕЗ суффикса кластера (домен один).
- **portalloc** — закрепление переживает rebuild; довыделение — только под
  глобальным клэймом; освобождение — вместе с remove члена.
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
