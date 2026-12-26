# EtcdNode: координация воркеров

Уровень 3. Родитель — [README.md](README.md); соседи —
[00-etcd-contract.md](00-etcd-contract.md), [07-api.md](07-api.md),
[11-workers.md](11-workers.md); дочерние —
[processes/enums.md](processes/enums.md),
[processes/j-worker-coordination.md](processes/j-worker-coordination.md),
[processes/k-worker-server-cert.md](processes/k-worker-server-cert.md).

## 1. Координационное пространство

Координационное пространство общее для всех типов воркеров: ключ
`/workers/coordination/<type>/heartbeats/<instance>`, формат и писатели —
[00-etcd-contract.md](00-etcd-contract.md) §1.

Запись отметок типа `s3worker` выполняется ТОЛЬКО через
`POST /api/s3worker/heartbeat` ([07-api.md](07-api.md) §2). Запись отметок
типа `etcdnode` выполняет лидер EtcdNode из lease-ключей
`/etcd/instances/<id>` и `/etcd/api/<id>`: `address` = поле `url` ключа
`/etcd/api/<id>`, `leader_claim` = `true` только для агента — держателя
`/etcd/leader`, `false` для остальных ([processes/j-worker-coordination.md](processes/j-worker-coordination.md) §1).
Ключ — обычный, без lease; удаляется при атрибутированной чистке выведенного
экземпляра ([11-workers.md](11-workers.md) §2).

Давность отметки считается как `now - unix` по часам агента; пороги
`activeSec` и `unreachableSec` — [00-etcd-contract.md](00-etcd-contract.md) §5.

## 2. Статусы

Единственная таблица всех значений статуса воркера и условий их вычисления —
[processes/enums.md](processes/enums.md) §10; настоящий документ эти условия
не повторяет. Источник `address` элемента `items` — поле `address` отметки
воркера, не docker-инспекция; `last_seen_unix` — поле `unix` отметки.

## 3. Наблюдение гонки за лидерство

Лидерство воркеров выбирают сами воркеры; EtcdNode не назначает лидера и не
привязывает к нему статус и адрес воркера. Источник `leader_claim` — отметка
воркера (`s3worker`) либо наблюдаемый факт удержания `/etcd/leader` агентом
(`etcdnode`, §1); при этом статус и адрес воркера по давности отметки к
лидерству etcd не привязаны.

Правило наблюдения: среди отметок со статусом `ACTIVE` и
`leader_claim=true` наблюдаемым лидером типа считается экземпляр с
минимальным `unix`, при равенстве — с минимальным `instance` (`Ordinal`); у
всех остальных `leader=false`; при отсутствии таких отметок `leader=false` у
всех. Флаг `leader` не меняет статус `ACTIVE`/`STALE`/`UNREACHABLE`.

## 4. Координация S3Worker

Состав координационных ключей `/s3worker/**` переносится из источника
`../pg/arch/s3-clusters/08-coordination.md` (имя файла приведено в тексте,
вне иерархии канона ссылка не ставится):

| Ключ | Назначение домена |
|---|---|
| `/s3worker/leader` | наблюдаемый лидер воркеров S3Worker |
| `/s3worker/claims/<C>` | заявки на лидерство по кластеру `<C>` |
| `/s3worker/instances/<id>` | состояние экземпляра S3Worker |
| `/s3worker/work/<C>` | журнал работ по кластеру `<C>` |
| `/s3worker/portalloc/<C>` | распределение портов инстансов кластера `<C>` |
| `/s3worker/locks/portalloc` | блокировка распределения портов |
| `/s3worker/rotations/<C>` | заявки ротации кредов кластера `<C>` |
| `/s3worker/probes/<C>` | результаты зондов кластера `<C>` |

Все ключи пишутся только через `POST /api/s3worker/settings` и удаляются
только через `POST /api/s3worker/settings/delete` (префикс `/s3worker/`),
EtcdNode не интерпретирует семантику. Ключ `/s3worker/api/<id>` из pg НЕ переносится: адрес и статус
выдаёт `GET /api/admin-panel/workers/{type}` по отметке
([07-api.md](07-api.md) §2), серверный серт выпускает EtcdNode
([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md)).
