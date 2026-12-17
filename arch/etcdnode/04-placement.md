# EtcdNode: модель managed-узла и размещение

Уровень 3. Как устроен managed-узел контура: контейнер `etcd-node-<k>`
образа `datacluster/etcdnode:dev` (etcd + агент EtcdNode под supervisord), флаги
etcd, volume данных и слепков, имена, адресация по именам сети и публикации
client-портов, размещение в Plain/Swarm, portalloc. Модель агента и контейнера —
[01-agent.md](01-agent.md); контракт ключей — [00-etcd-contract.md](00-etcd-contract.md);
процессы, использующие модель, — [доводка состава](05-membership.md),
[надзор](06-node-supervision.md).

## 1. Транспорт docker и конфигурация

- **Транспорт** — общий `Shared.Docker` (unix/tcp+TLS/SSH), env-секреты
  `ETCDNODE_DOCKER_TLS_*`, `ETCDNODE_DOCKER_SSH_*`.
- **Конфиг** агента (env контейнера — [01-agent.md](01-agent.md) §3):
  `EtcdNode:Docker { Mode, Hosts[{Name,Endpoint}], SwarmManager,
  Network, PortRange{From=18100,To=18199}, Images{EtcdNode}, Tls, Ssh,
  AdvertisedHost }`.
- **Режимы**: `Plain` — контур на ОДНОМ docker-хосте (`Hosts[]` — ровно один
  хост, fail-fast старта при большем: «мультихост — Swarm»); `Swarm` —
  managed-узлы поднимаются сервисами с placement constraint на
  `SwarmManager`. Реестра хостов в etcd нет; мультихост в Plain не
  поддерживается.

## 2. Узел = контейнер/сервис `etcd-node-<k>`

- **Образ** — локально собираемый `Images{EtcdNode}` (дефолт
  `datacluster/etcdnode:dev`; сборка на хосте — [01-agent.md](01-agent.md) §1, в
  registry НЕ кладётся): внутри etcd + supervisord + агент EtcdNode. CMD
  контейнера — supervisord; флаги etcd передаются env `ETCD_ARGS` (агент и
  его env — [01-agent.md](01-agent.md) §3).
- **Имена**: контейнер `etcd-node-<k>`, volumes `etcd-node-<k>-data`
  (`/etcd-data`) и `etcd-node-<k>-snapshots` (`/snapshots`, кэш слепков
  агента); `<k>` — сквозной номер: замена узла получает СЛЕДУЮЩИЙ номер,
  имена не переиспользуются (data-dir старого при возврате не конфликтует).
  Label `etcdnode` на контейнере — перечисление своих объектов идёт по label
  (имена произвольны после замены). Restart-политика `unless-stopped`.
  Идентификатор в `/etcd/instances/<id>` — имя узла `etcd-node-<k>`.
- **Флаги узла** (генерирует `EtcdNodeSpecBuilder` в `ETCD_ARGS`):

  | Флаг | Значение |
  |---|---|
  | `--name` | `etcd-node-<k>` |
  | `--data-dir` | `/etcd-data` (volume `etcd-node-<k>-data`) |
  | `--listen-peer-urls` | `http://0.0.0.0:2380` |
  | `--initial-advertise-peer-urls` | `http://etcd-node-<k>:2380` — только имя узла в сети контура |
  | `--listen-client-urls` | `http://0.0.0.0:2379` |
  | `--advertise-client-urls` | СПИСОК `http://etcd-node-<k>:2379` + (при заданном `AdvertisedHost`) `http://<advertised-host>:<client-port>` |
  | `--initial-cluster` | полный состав started-членов + сам узел (без него etcd не может fetch cluster info при `existing`) |
  | `--initial-cluster-state` | `existing` — managed-узел всегда стартует присоединяясь (`new` — только seed-узел `etcd-seed`, [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md)) |
  | `--heartbeat-interval` | `250` |
  | `--election-timeout` | `2000` |
  | `--auto-compaction-retention` | `1` |
  | `--quota-backend-bytes` | `8589934592` (8 GiB) |

- **Лимиты** контейнера настройкой не задаются: ресурсы узла — переменная
  контура, а не декларация панели; заявка ресурсов у домена отсутствует.

## 3. Адресация: имена сети, а не хосты

- Узлы контура (managed + seed/внешние) живут в ОДНОЙ единой сети контура
  установки (имя — ключ поставки `Docker:Network` / env
  `DC_CONTOUR_NETWORK`):
  Plain — одна bridge-сеть на хост установки; Swarm — один overlay на всю
  установку; сеть создаёт поставка, агент только ensure-подключает
  (идемпотентно, 409 = успех).
- **Peer-адресация — только по именам узлов** (`http://etcd-node-<k>:2380`):
  имя docker-хоста и
  `AdvertisedHost` в peer-адресах НЕ фигурируют. Peer-порт 2380 на хост НЕ
  публикуется — межузловой трафик остаётся внутри сети.
- **Клиентский порт 2379 публикуется** на host-порт из `PortRange` —
  единственный канал потребителей вне сети; закрепление
  `/etcd/portalloc` переживает rebuild ([00-etcd-contract.md](00-etcd-contract.md) §1).
- `--advertise-client-urls` — список «имя сети + advertised-host:client-port»:
  потребители внутри сети ходят по имени, потребители на хосте — по
  публикации; в список попадают только резолвимые URL (правило NXDOMAIN).
- **Смена адресов публикаций** (`AdvertisedHost`, `PortRange`): peer-URL
  членов не меняются, переиздание client-публикаций переживает rebuild;
  `advertise-client-urls` существующего члена фиксируется в кластере —
  плановая смена клиентского адреса отдельного члена вне штатных операций
  (замена члена пишет адреса нового, [08-operability.md](08-operability.md) §3).

## 4. Размещение

- **Plain** — ровно один docker-хост (`Hosts[]` — один хост, fail-fast при
  большем: «мультихост — Swarm»); managed-узлы размещаются на нём.
  Реестра хостов в etcd нет.
- **Swarm** — managed-узлы разносятся по swarm-нодам: анти-аффинити кворума
  (по разным нодам при числе нод ≥ N), иначе least-loaded по числу занятых
  тасков/портов, tie-break по имени; факт выбора — в journal и панели.
- **`placed_on` фиксирован** (том данных привязан к машине): перепривязка на
  месте не допускается; перенос — замена члена
  ([05-membership.md](05-membership.md) §3).

## 5. Portalloc

- **Диапазон** `18100–18199`, **1 client-порт на узел**; закрепление —
  `/etcd/portalloc` (переживает rebuild,
  [00-etcd-contract.md](00-etcd-contract.md) §1).
- **Занятость** для довыделения = docker-публикации ∪ записи portalloc;
  довыделение и member-add выполняются в одной секции под глобальным
  клэймом `/etcd/locks/portalloc` (взаимоисключение «выбор порта →
  запись порта → member add»): не взял клэйм — transient-отказ тика, ретрай
  следующим; смерть держателя гасит lease ≤ 15 с.
- **Освобождение** — только вместе с remove члена; осиротевшая запись
  (члена и docker-объекта нет) чистится reconcile-доводкой
  ([05-membership.md](05-membership.md) §5).

## 6. Агент в узле контура

- Контейнер `etcdNode` (managed `etcd-node-<k>`, seed `etcd-seed`, внешний
  `etcd1/2/3`) несёт агент EtcdNode с `docker.sock` (или swarm-manager) и
  полной конфигурацией; отдельного контейнера-воркера с docker-доступом нет.
- Каждый агент поднимает API `:8080` (mTLS), пишет свой lease-ключ дискавери
  `/etcd/api/<id>` и ключ живости `/etcd/instances/<id>`
  ([07-api.md](07-api.md) §3); координация — lease-клеймы, лидер один
  (`/etcd/leader`, [08-operability.md](08-operability.md) §1).
