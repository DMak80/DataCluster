# EtcdNode: агент и контейнер узла

Уровень 3. Как устроен контейнер `etcdNode` с агентом EtcdNode: образ,
supervisord, роли узла, env-конфигурация, API и адресация, жизненный цикл
агента. Модель managed-узла и размещение — [04-placement.md](04-placement.md);
контракт ключей — [00-etcd-contract.md](00-etcd-contract.md); API —
[07-api.md](07-api.md); процессы — [processes/a-membership.md](processes/a-membership.md),
[processes/b-node-supervisor.md](processes/b-node-supervisor.md),
[processes/c-snapshot-export.md](processes/c-snapshot-export.md),
[processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md).

## 1. Единый контейнер и образ

- **Один компонент — `EtcdNode`; один образ — `datacluster/etcdnode:dev`**,
  локально собираемый (docker-файл `docker/etcdnode/`): база — внешний образ
  etcd (канон `quay.io/coreos/etcd:v3.5.21`, зеркалируется в локальный
  registry)
  + self-contained publish агента `EtcdNode.App` (канон поставки: publish НА
  ХОСТЕ, в контейнер — ТОЛЬКО артефакты) + `supervisord`.
  В registry локальный образ НЕ кладётся.
- **Один и тот же образ/агент несёт каждый узел контура etcd**: managed-узлы
  `etcd-node-<k>`, seed `etcd-seed`, внешние узлы стенда `etcd1/2/3`. Голый
  etcd-образ в контуре не поднимается; отдельного контейнера/сервиса/образа
  оркестратора-воркера нет.
- **Роли узла** — значение env `ETCDNODE_ROLE`; таблица всех значений —
  [processes/enums.md](processes/enums.md). Роль `seed` включает
  seed-режим и автоматический вывод по [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md);
  роль `external` — внешний узел (стенд), автоматически не выводится;
  роль `managed` — managed-узел, создаётся/пересоздаётся лидером.
- **Supervisord** — CMD контейнера, две программы, `autorestart=true`:
  - `etcd` — флаги из env `ETCD_ARGS` (managed-узел — таблица флагов
    [04-placement.md](04-placement.md) §2; seed — `--name etcd-seed`,
    `--initial-cluster-state=new`, [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md));
  - `etcdnode` — объединённый агент `EtcdNode.App` (env `ETCDNODE_*`, §3).
  Смерть любого процесса — перезапуск supervisord; etcd-член живёт
  независимо от агента и наоборот. Restart-политика контейнера
  `unless-stopped`.
- **Тома**: `/etcd-data` (volume `etcd-node-<k>-data` — данные etcd; у seed
  и внешних узлов имена томов — поставки) и `/snapshots` (volume
  `etcd-node-<k>-snapshots` — локальный кэш слепков; переживает пересоздание
  контейнера, сносится вместе с узлом).
- **Все узлы полноценные**: любой агент может стать лидером; каждый контейнер
  несёт полную конфигурацию агента (docker-транспорт, API-TLS, параметры
  слепков, пороги/интервалы). Лидер создаёт managed-узлы с той же
  конфигурацией плюс идентичность узла (имя, номер, `ETCD_ARGS`).

## 2. API, порты, адресация и наблюдаемость

- **API поднимает каждый агент** на порту `:8080` — одна и та же mTLS-грань:
  `/api/*`, `/healthz`, `/metrics` (контракт — [07-api.md](07-api.md) §1–§2).
  Серверный серт — ключ `/workers/api_tls/etcdnode` (читается при старте;
  env-фоллбек — `ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA}`,
  [07-api.md](07-api.md) §3); клиентский серт обязателен для `/api`.
- **Дискавери API**: каждый агент пишет свой lease-ключ `/etcd/api/<id>`
  (`<id>` — имя узла: `etcd-node-<k>`, `etcd-seed`, `etcd1/2/3`) и свой ключ
  живости `/etcd/instances/<id>` со значением — именем узла
  ([00-etcd-contract.md](00-etcd-contract.md) §1). URL в ключе дискавери —
  `https://<имя узла>:8080`, в частности `https://etcd-node-<k>:8080` и
  `https://etcd-seed:8080`. Хост-публикация API не вводится: API доступен
  внутри сети контура по имени узла; прежние хост-порты 8087/8088 не
  используются.
- **Взаимодействие с etcd**: свой узел — всегда `http://localhost:2379`
  (координация, lease/клеймы, member-API `/v3/cluster/*`, чтение
  `/etcd/config`, снятие слепка `/v3/snapshot/save`). Списка endpoints в
  конфиге агента НЕТ. Статус/экспорт и обслуживание контура (compact +
  defrag) — клиент с failover: `localhost:2379` первым + client-грани членов
  из member list (имена сети `http://etcd-node-<j>:2379` — канон адресации
  контура, [04-placement.md](04-placement.md) §3); состав перечитывается с
  localhost на старте тика.
- **Наружу узел публикует** только client-порт 2379 (host-публикация — по
  portalloc, [04-placement.md](04-placement.md) §5); peer-порт 2380 — только
  внутри сети контура. API `:8080` — внутри сети контура.
- **Наблюдаемость агента**: ключи `/etcd/instances/<id>`, `/etcd/api/<id>`,
  `/etcd/snapshots` (лидер), `/healthz` и `/metrics` на `:8080`
  ([08-operability.md](08-operability.md) §4) и логи контейнера.

## 3. Конфигурация (env контейнера)

Полная конфигурация агента живёт в env контейнера `etcdNode`; её читают
секции `EtcdNode:*`. Env иммутабелен в жизни контейнера: смена параметров
агента применяется пересозданием контейнера узла (существующий механизм
замены/рестарта); ротация API-серта — через `/workers/api_tls/etcdnode` и
рестарт контейнера (`POST /api/restart`).

```
ETCD_ARGS=<флаги etcd: --name, --data-dir, peer/client URLs, ...>
ETCDNODE_ROLE=seed|external|managed
                                    # роль узла; значения — processes/enums.md
ETCDNODE_NODE_NAME=etcd-node-<k>|etcd-seed|etcd1|etcd2|etcd3
                                    # имя СВОЕГО узла: id ключей
                                    # /etcd/instances/<id>, /etcd/api/<id>,
                                    # instanceId ClaimStore и логи
ETCDNODE_API_ADVERTISE_URL=https://<имя узла>:8080
ETCDNODE_API_TLS_CERT=...           # fallback серверного серта API (PEM или *_PATH)
ETCDNODE_API_TLS_KEY=...
ETCDNODE_API_TLS_CLIENT_CA=...      # CA клиентских сертов per-install API-CA
ETCDNODE_DOCKER_TLS_CA=...          # секреты транспорта Shared.Docker
ETCDNODE_DOCKER_TLS_CERT=...
ETCDNODE_DOCKER_TLS_KEY=...
ETCDNODE_DOCKER_SSH_KEY=...
ETCDNODE_DOCKER_SSH_FINGERPRINT=...
ETCDNODE_DOCKER__MODE=Plain|Swarm
ETCDNODE_DOCKER__HOSTS__0__NAME=h1
ETCDNODE_DOCKER__HOSTS__0__ENDPOINT=tcp://host:2375
ETCDNODE_DOCKER__SWARM_MANAGER=<endpoint manager-узла swarm>
ETCDNODE_DOCKER__NETWORK=<имя единой сети контура>
ETCDNODE_DOCKER__ADVERTISED_HOST=<advertised-хост клиентской грани>
ETCDNODE_DOCKER__PORT_RANGE__FROM=18100
ETCDNODE_DOCKER__PORT_RANGE__TO=18199
ETCDNODE_DOCKER__IMAGES__ETCD_NODE=datacluster/etcdnode:dev
ETCDNODE_THRESHOLDS__NODE_BOOT_SEC=100
ETCDNODE_THRESHOLDS__NODE_DEAD_SEC=300
ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC=15
ETCDNODE_LOOPS__SCAN_INTERVAL_SEC=5
ETCDNODE_LOOPS__KEEPALIVE_SEC=5
ETCDNODE_LOOPS__WATCHDOG__ENABLED=true
ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER=2
ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC=15
ETCDNODE_SNAPSHOTS__INTERVAL_MIN=60
ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC=5
ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC=300
ETCDNODE_SNAPSHOTS__TIMEOUT_SEC=30
ETCDNODE_SNAPSHOTS__RETENTION_FILES=3
ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS=3
ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN=60
ETCDNODE_S3_CA_PEM=<?>              # содержимое PEM per-install CA https-цели
                                    # (опц.; S3 CA-бандл)
```

- Значения по умолчанию и состав секций зафиксированы здесь; секция
  `EtcdNode:Etcd` (endpoints etcd) отсутствует. `GET /api/config` отдаёт
  группы `thresholds`, `loops`, `nodeSnapshot`, `docker` ([07-api.md](07-api.md) §2).
- **Доставка**: поставка задаёт полный env seed/external-контейнерам;
  лидер при создании/пересоздании managed-узла доставляет в его env ту же
  полную конфигурацию плюс идентичность узла (имя `etcd-node-<k>`, номер
  `<k>`, `ETCD_ARGS` по [04-placement.md](04-placement.md) §2). Креды/
  endpoints/bucket S3 в env НЕ передаются — цель слепков агент резолвит из
  `/s3/clusters/` ([02-snapshots.md](02-snapshots.md) §1).
- **Fail-fast старта** (полный перечень правил — [08-operability.md](08-operability.md) §5):
  `ETCDNODE_ROLE` — одно из значений таблицы, `ETCDNODE_NODE_NAME` непуст,
  `ETCDNODE_API_ADVERTISE_URL` непуст и `https` (или `AllowInsecureHttp`
  для WAF-тестов), docker-топология (Plain — ровно один хост + непустая
  `Network`; Swarm — `SwarmManager`), `PortRange` (0 < From < To ≤ 65535),
  пороги и интервалы валидны; `RetentionFiles` ≥ 3 строго и ≤
  `RetentionObjects` (`RetentionObjects` ≥ 1).

## 4. Жизненный цикл агента

- **Старт**: ClaimStore ставит и продлевает lease-ключи `/etcd/instances/<id>`
  и `/etcd/api/<id>` (lease TTL 15 с, keepalive-цикл 5 с), пытается
  захватить единый лидер-клейм `/etcd/leader` (txn `version==0`, lease TTL
  15 с); API `:8080` поднимается на каждом агенте; агент читает
  `/etcd/config` с localhost.
- **Лидер** исполняет обе функции: состав/надзор (`ReconcileLoop`) и
  DR-слепки/обслуживание (`SnapshotLoop`) — [08-operability.md](08-operability.md) §1.
  **Не-лидер** только продлевает lease, держит API и пытается перехватить
  лидерство ≤ TTL + тик. Потеря лидерства прерывает обе лидерские функции
  cancellation-гвардом.
- **Свой etcd недоступен**: тик работы не исполняет (warning); lease не
  продлевается и гаснет ≤ 15 с; статус `FAILED` умерший лидер не пишет —
  его пишет новый лидер первым же тиком.
- **Seed-режим**: агент seed работает как полноценный (API, ключи, лидерство,
  чтение `/etcd/config`); при выполнении условия вывода (валидная декларация
  `N>0`, лидер etcd есть, ровно N managed-членов voting по peer-URL
  `http://etcd-node-<k>:2380`, все `/etcd/nodes/<k>/state=RUNNING`) выводит
  себя: move-leader etcd (если seed — лидер etcd), `member remove`, self-stop
  контейнера через docker API. Дополнительных ключей, кроме своих
  `instances`/`api`, не пишет. Полный процесс — [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md);
  сводка — [08-operability.md](08-operability.md) §7.
- **Остановка контейнера** (снос/замена узла, self-stop seed): lease истекают
  ≤ 15 с; лидерство и живость уходят без ручных шагов.
