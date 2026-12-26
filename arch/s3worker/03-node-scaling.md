# S3Worker: масштабирование состава кластера

Уровень 3. Функция «масштабирование»: добавление инстанса (D), вывод инстанса
(E) и применение изменённых ресурсов. Родитель — [README.md](README.md); соседи —
[01-placement.md](01-placement.md), [02-cluster-lifecycle.md](02-cluster-lifecycle.md),
[04-security.md](04-security.md), [05-mesh-governance.md](05-mesh-governance.md),
[07-api.md](07-api.md), [08-operability.md](08-operability.md),
[../s3-clusters/01-transport.md](../s3-clusters/01-transport.md),
[../s3-clusters/02-keys.md](../s3-clusters/02-keys.md),
[../s3-clusters/04-placement.md](../s3-clusters/04-placement.md); дочерний уровень 4 —
[processes/d-add-node.md](processes/d-add-node.md),
[processes/e-remove-node.md](processes/e-remove-node.md).

Запись, чтение и удаление домена при масштабировании выполняются только через
`POST /api/s3worker/settings`, `POST /api/s3worker/settings/read` и
`POST /api/s3worker/settings/delete` EtcdNode
([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1): прямого
etcd-клиента у воркера нет, EtcdNode проверяет только границы префиксов и
формат запроса, семантику задаёт воркер.

## 1. Добавление инстанса (D)

Заявка панели на добавление инстанса приходит через прикладную операцию API
воркера ([07-api.md](07-api.md)) и записывается воркером в
`/s3/clusters/<C>/nodes/<I>/state=NOT_INITIALIZED` через
`POST /api/s3worker/settings` у Active-кластера (отсутствие `config.state` —
[02-cluster-lifecycle.md](02-cluster-lifecycle.md) §1,
[../s3-clusters/02-keys.md](../s3-clusters/02-keys.md) §1). Далее воркер
выполняет: резолв placement ([01-placement.md](01-placement.md) §3,
[../s3-clusters/04-placement.md](../s3-clusters/04-placement.md)) и закрепление
порта/DNS-имени в portalloc под глобальным клэймом
`/s3worker/locks/portalloc` ([01-placement.md](01-placement.md) §4), выпуск
PKI-материала инстанса ([04-security.md](04-security.md) §2), создание volume
`s3w-<C>-<I>-data` и контейнера `s3w-<C>-<I>` с env из текущих секретов
([04-security.md](04-security.md) §3), health-ожидание по DNS-имени
`s3w-<C>-<I>:9000` в единой сети `/settings/docker/network`, создание bucket'ов
инстанса `S3Worker:Bucket` и (у etcd-backup кластера) `etcd-backups`
([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §5) → переход инстанса в
`RUNNING` → read-modify-write `endpoints` и актуализация `config.nodes` через
`POST /api/s3worker/settings`. Включение в mesh выполняет доводка G по `links`
([05-mesh-governance.md](05-mesh-governance.md)): join недостающих пар и
backfill существующих объектов при появлении нового соседа.

**Гварды:**

- уникальность имени инстанса `<I>` в кластере (валидация API и проверка
  фактического состава);
- допустимый состав кластера **1..9** инстансов (предел — по фактическому
  составу, включая заявки);
- **один инстанс за тик** (добавление не распараллеливается внутри кластера);
- повторный проход идемпотентен по факту (закрепление из portalloc,
  `EnsureNode`/health/bucket — no-op).

Точные шаги и ожидания — [processes/d-add-node.md](processes/d-add-node.md).

## 2. Вывод инстанса (E)

Маркер панели `nodes/<I>/state=TO_REMOVE` (записывается воркером через
`POST /api/s3worker/settings`): **гварды до всякого деструктива** —

- не последний инстанс кластера (состав после вывода остаётся в пределах 1..9;
  пул не может стать пустым);
- наличие живой `RUNNING`-ноды, кроме выводимой (вывод не рвёт последнюю точку
  записи пула);
- один инстанс за тик.

При соблюдении гвардов инстанс переводится в `REMOVING`, сносятся контейнер и
volume данных `s3w-<C>-<I>-data`, через
`POST /api/s3worker/settings/delete` по точным префиксам удаляются ключи
инстанса `nodes/<I>/…` (включая `pki`), имя из `denylist` кластера и запись
portalloc; затем read-modify-write `endpoints` и `config.nodes` через
`POST /api/s3worker/settings`. Связи выводимого инстанса сносятся доводкой G
([05-mesh-governance.md](05-mesh-governance.md)): его имя исчезло из состава и
стало «лишним» в target-записях соседей.

Отказ данных осознан: volume инстанса сносится; копия — только на инстансах,
связанных с ним в `links` (без связей объекты теряются —
[08-operability.md](08-operability.md) §6).

Точные гварды и шаги — [processes/e-remove-node.md](processes/e-remove-node.md).

## 3. Применение ресурсов инстанса

Операция `PUT …/nodes/{n}/resources` ([07-api.md](07-api.md) §1) меняет
декларацию `nodes/<I>/resources` через `POST /api/s3worker/settings`.
Сходимость обеспечивает надзор C rolling-пересозданием контейнера с лимитами
декларации — volume, PKI и DNS-привязка сохраняются, пересоздание — одно за
тик ([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §4). `disk` — инфо-поле:
декларация целевого объёма volume и наблюдение (`usage`), действий не вызывает.

## 4. Транспорт и адресация

- `endpoints` — строка DNS-имён `"<dns-имя>:9000,…"` в единой сети
  контура ([01-placement.md](01-placement.md) §4), `config.nodes` — фактический
  состав; оба значения актуализируются воркером через
  `POST /api/s3worker/settings`, удаление записей инстанса — через
  `POST /api/s3worker/settings/delete`, чтение перед сверкой — через
  `POST /api/s3worker/settings/read`.
- Health-проба нового инстанса, join-адреса и клиентская грань используют
  DNS-имя инстанса в `/settings/docker/network` и контейнерный S3-порт `9000`;
  публикаций на docker-хост нет ([01-placement.md](01-placement.md) §4–§5,
  [../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §3).
