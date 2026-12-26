# S3Worker: доводка mesh

Уровень 3. Функция «доводка mesh»: приведение фактического состава репликации
инстансов к декларации `links` + `denylist`. Родитель — [README.md](README.md);
соседи — [01-placement.md](01-placement.md), [02-cluster-lifecycle.md](02-cluster-lifecycle.md),
[03-node-scaling.md](03-node-scaling.md), [04-security.md](04-security.md),
[06-sync-probes.md](06-sync-probes.md), [07-api.md](07-api.md),
[08-operability.md](08-operability.md),
[../s3-clusters/02-keys.md](../s3-clusters/02-keys.md),
[../s3-clusters/05-platform.md](../s3-clusters/05-platform.md); дочерний уровень 4 —
[processes/g-mesh-governance.md](processes/g-mesh-governance.md).

Механизм тот же для фазы P4 provisioning ([02-cluster-lifecycle.md](02-cluster-lifecycle.md)
§2, `processes/a-provisioning.md` текстом без ссылки). Декларации `links` и
`denylist` и их семантика — [../s3-clusters/02-keys.md](../s3-clusters/02-keys.md)
§1; воркер читает их через `POST /api/s3worker/settings/read` и не имеет
прямого etcd-клиента
([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1).

## 1. Источник истины и факт

- **Источник истины** — etcd: `links`, `denylist`, `nodes/<I>/pki`
  ([04-security.md](04-security.md) §2), читаемые через
  `POST /api/s3worker/settings/read`.
- **Факт** — админ-грань инстанса `GET /admin/replication/status` (состав
  target-записей).
- Доводка идемпотентна, ретраи — тиками; структурные операции выполняются не
  пачкой: **один инстанс / одна пара за тик**
  ([processes/g-mesh-governance.md](processes/g-mesh-governance.md)).

## 2. Deny-доведение

Для каждого `RUNNING`-инстанса, **кроме** имён из `denylist` (отозванному
собственный список отзывов не нужен: изоляцию обеспечивают записи у его
соседей и запрет будущих join его сертификата), воркер выполняет полную
перезапись `PUT /replication/denylist` телом
`{entries:[{name, publicKeyPem}]}` из `denylist` кластера; значения
`publicKeyPem` берутся из `nodes/<I>/pki`. Подпись до-join контура —
сертификатом оркестратора (`pki/orchestrator`, схема OWNS3-PEER,
[../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md) §2). Инстанс
недоступен — transient-ошибка, ретрай следующим тиком без частичной записи.

## 3. Сверка target-записей

**Желаемые target-записи инстанса X** = имена соседей по `links` минус
`denylist` минус несуществующие и не-`RUNNING` имена (связь с ещё
`PROVISIONING`-инстансом доводится после перехода того в `RUNNING`). Сверка с
фактом `GET /admin/replication/status`:

- **Недостающая связь `{a,b}`** → `POST /admin/replication/join` с телом
  `{"endpoint": <b>}` на инстансе `a` (root-креды из `secrets`-ключа кластера —
  [04-security.md](04-security.md) §1). Endpoint для join — **DNS-имя инстанса в
  единой сети контура** `/settings/docker/network`:
  `http://<dns-имя>:9000`, где `<dns-имя>` берётся из portalloc инстанса `b`
  ([01-placement.md](01-placement.md) §4,
  [../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §3). Join
  двусторонний — обе стороны получают target-записи (курсор нового соседа −1 +
  reconcile-забор — механика репликации ownS3). Конфликт 409 (имя с другим
  публичным ключом) → `DELETE` конфликтующей target-записи с ретраем на
  следующем тике; 403/502 — transient, ретрай.
- **Лишняя запись** (имя не в желаемых: убрана из `links`, отозвана через
  `deny`, инстанс выведен) → `DELETE /admin/replication/targets/{name}` на
  каждой стороне пары (курсор сохраняется — возврат соседа продолжится с
  места).
- **Изоляция deny-инстанса**: связи с ним не джойнятся, существующие записи
  его имени у соседей и его собственные записи сносятся (имя не в желаемых).

Живость сторон перед join — по состоянию `RUNNING` и health-факту надзора
([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §4); join к недоступному —
transient-ретрай.

## 4. Пределы

- **Full-mesh не инвариант**: доводка строит ровно заданный `links`
  (частичный и незеркальный граф нормален; зеркальность пары обеспечивает
  join-механика ownS3).
- Состав доводится только по декларации: полнота графа — ответственность
  оператора; наблюдение связности и синхронности — зонд F
  ([06-sync-probes.md](06-sync-probes.md),
  [../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md)).
- Диагностика — journal-фазы (`op=mesh-governance`: `idle`, `waiting-join`,
  отказ по инстансу с `last_error`) и метрики `mesh_*`
  ([08-operability.md](08-operability.md) §4). Полные состояния и переходы —
  [processes/g-mesh-governance.md](processes/g-mesh-governance.md).
