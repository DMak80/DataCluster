# EtcdNode: модель managed-узла и размещение

Уровень 3. Как устроен managed-узел контура: контейнер `<name>` (`etcd-node-<i>-<n>`, формат — §2.1)
образа `datacluster/etcdnode:dev` (etcd + агент EtcdNode под supervisord), флаги
etcd, volume данных и слепков, имена, адресация по именам сети без
host-публикаций, размещение в Plain/Swarm. Модель агента и контейнера —
[01-agent.md](01-agent.md); контракт ключей — [00-etcd-contract.md](00-etcd-contract.md);
процессы, использующие модель, — [доводка состава](05-membership.md),
[надзор](06-node-supervision.md).

## 1. Транспорт docker и конфигурация

- **Транспорт** — общий `Shared.Docker` (unix/tcp+TLS/SSH), env-секреты
  `ETCDNODE_DOCKER_TLS_*`, `ETCDNODE_DOCKER_SSH_*`.
- **Конфиг** агента (env контейнера — [01-agent.md](01-agent.md) §3):
  `EtcdNode:Docker { Mode, Hosts[{Name,Endpoint}], SwarmManager,
  Network, Images{EtcdNode}, Tls, Ssh }`.
- **Режимы**: `Plain` — контур на ОДНОМ docker-хосте (`Hosts[]` — ровно один
  хост, fail-fast старта при большем: «мультихост — Swarm»); `Swarm` —
  managed-узлы поднимаются сервисами с placement constraint на
  `SwarmManager`. Реестра хостов в etcd нет; мультихост в Plain не
  поддерживается.

## 2. Узел = контейнер/сервис `<name>` (`etcd-node-<i>-<n>`)

Docker-настройки (hosts/endpoint, сеть контура, образ, TLS и SSH
транспортировки) берутся из `/settings/docker` (env-фоллбек; контракт —
[00-etcd-contract.md](00-etcd-contract.md) §5). Live-изменение применяется
при СЛЕДУЮЩЕЙ операции транспортировки (создание/замена
managed-узла); текущая операция завершается на прежних настройках
([01-agent.md](01-agent.md) §3).

### 2.1. Формат имени managed-узла (единственное место канона)

Имя managed-узла `<name>` состоит **ровно из трёх частей**, разделитель `-`:

| Сегмент | Формат | Источник / правило |
|---|---|---|
| `etcd-node` | префикс компонента | имя компонента EtcdNode; зарезервировано в `/settings/services/**` для сервисов, не переведённых на воркеров ([00-etcd-contract.md](00-etcd-contract.md) §6); managed-узлы EtcdNode как воркерский тип управляются отображением `/workers/counts/etcdnode` → `/etcd/config` ([11-workers.md](11-workers.md) §4, [00-etcd-contract.md](00-etcd-contract.md) §6.2); формат имени `<name>` и правила генерации `<n>` не меняются |
| `<i>` | `[0-9a-f]{4}` (4 строчных hex, 16 бит, ведущие нули сохраняются) | идентификатор установки `0x0000..0xffff`, один на кластер; генерируется seed-контейнером **при его старте** из `RandomNumberGenerator.GetBytes(2)` (`ushort`), публикуется через `/settings/etcdnode/installationId` (контракт ключа — [00-etcd-contract.md](00-etcd-contract.md) §5) |
| `<n>` | `[0-9a-f]{16}` (16 строчных hex, 64 бит) | полностью случайный идентификатор ноды: `RandomNumberGenerator.GetBytes(8)` → `ulong`, формат `x16`; генерируется **заново при каждом добавлении члена** (включая полную замену); при генерации проверяется отсутствие имени среди текущих ключей etcd (`/etcd/nodes/used/`, `/etcd/nodes/<n>/{state,placed_on}`), member list и docker-объектов, до 16 попыток, при совпадении `<n>` генерируется заново |

Полная формальная грамматика: `^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$` —
ровно три части, порядковый номер не используется. Пример:
`etcd-node-00a3-7f3c9a21b4e60d58` (31 символ; volume `…-data` = 36,
`…-snapshots` = 41 ≤ 63 по RFC 1123 DNS-label; `<n>` = `7f3c9a21b4e60d58`).

Состояние и размещение узла привязаны к `<n>`
(`/etcd/nodes/<n>/{state,placed_on}`), реестр **текущих** выданных имён —
`/etcd/nodes/used/<name>` со значением `<n>` (определения ключей и SAN-набор —
[00-etcd-contract.md](00-etcd-contract.md) §1/§5). Отдельного ключа
`/etcd/nodes/<n>/name` нет: `<n>` однозначно задаёт `<name>` при известном
`<i>` через формат настоящего раздела. Tombstone `REMOVING` по `<n>` и
`/etcd/nodes/used/<name>` сохраняются до успешного добавления нового члена,
после чего `CleanupOrphanKeysAsync` удаляет все три ключа для `<n>` без члена в
member list и без **активных/запущенных** docker-объектов (Plain:
running-контейнеры; Swarm: running-таски; stopped/exited и одни тома не
защищают ключи; [processes/a-membership.md](processes/a-membership.md) A6).
Детерминированный критерий выбора кандидата (перебор, полная замена,
move-leader, порядок endpoint-декларации) — минимальный `CreatedRevision` =
`Kv.ModRevision` текущей записи `/etcd/nodes/used/<name>`
([processes/a-membership.md](processes/a-membership.md) A0/A4/A5/A6,
[processes/b-node-supervisor.md](processes/b-node-supervisor.md) B3,
[processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md) §1).

- **Образ** — локально собираемый `Images{EtcdNode}` (дефолт
   `datacluster/etcdnode:dev`; сборка на хосте — [01-agent.md](01-agent.md) §1, в
   registry НЕ кладётся): внутри etcd + supervisord + агент EtcdNode. CMD
   контейнера — supervisord; флаги etcd передаются env `ETCD_ARGS` (агент и
   его env — [01-agent.md](01-agent.md) §3).
- **Имена**: контейнер/сервис `<name>`, volumes `<name>-data`
  (`/etcd-data`) и `<name>-snapshots` (`/snapshots`, кэш слепков
  агента); `<n>` — случайный идентификатор из имени (§2.1), генерируется
  заново при каждом добавлении члена, имена не переиспользуются; при каждой замене создаются
  новый контейнер и новые data/snapshots-тома, старые удаляются только при
  достоверной атрибуции ([05-membership.md](05-membership.md) §2,
  [06-node-supervision.md](06-node-supervision.md) §3).
  Label `etcdnode` на контейнере — перечисление своих объектов идёт по label
  (имена случайны и не переиспользуются после замены). Docker-политика перезапуска не ставится;
  остановленный managed-узел заменяется полностью (не подъём в прежнем
  контейнере)
  ([06-node-supervision.md](06-node-supervision.md) §5,
  [processes/h-node-stop.md](processes/h-node-stop.md) §3). Операция
  останова — `POST /api/etcd/stop`; рестарта контейнера нет.
   Идентификатор в `/etcd/instances/<id>` — полное имя узла `<name>`.
- **Флаги узла** (генерирует `EtcdNodeSpecBuilder` в `ETCD_ARGS`):

  | Флаг | Значение |
  |---|---|
  | `--name` | `<name>` |
  | `--data-dir` | `/etcd-data` (volume `<name>-data`) |
  | `--listen-peer-urls` | `http://0.0.0.0:2380` |
  | `--initial-advertise-peer-urls` | `http://<name>:2380` — только имя узла в сети контура |
  | `--listen-client-urls` | `http://0.0.0.0:2379` |
  | `--advertise-client-urls` | `http://<name>:2379` — единственный адрес клиентской грани узла |
  | `--initial-cluster` | полный состав started-членов по `Member.Name` + `<name>=http://<name>:2380` (без него etcd не может fetch cluster info при `existing`) |
  | `--initial-cluster-state` | `existing` — managed-узел всегда стартует присоединяясь (`new` — только seed-узел `etcd-seed`, [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md)) |
  | `--heartbeat-interval` | `250` |
  | `--election-timeout` | `2000` |
  | `--auto-compaction-retention` | `1` |
  | `--quota-backend-bytes` | `8589934592` (8 GiB) |

  Кроме `ETCD_ARGS`, контейнер получает `ETCDNODE_ROLE=managed`,
  `DC_IMAGE_TAG` (тег ветки от seed/лидера,
  [processes/m-branch-image-tag.md](processes/m-branch-image-tag.md) §1) и env
  `ETCDNODE_API_TLS_CERT`, `ETCDNODE_API_TLS_KEY`,
  `ETCDNODE_API_TLS_CLIENT_CA`, `ETCDNODE_API_TLS_CLIENT_CERT`,
  `ETCDNODE_API_TLS_CLIENT_KEY` ([01-agent.md](01-agent.md) §3); имя узла —
  hostname; пароля в env нет ([10-etcd-auth.md](10-etcd-auth.md) §2).

- **Лимиты** контейнера настройкой не задаются: ресурсы узла — переменная
  контура, а не декларация панели; заявка ресурсов у домена отсутствует.

## 3. Адресация: имена сети, а не хосты

- Узлы контура (managed + seed/внешние) живут в ОДНОЙ единой сети контура
  установки (имя — ключ поставки `Docker:Network` / env
  `DC_CONTOUR_NETWORK`):
  Plain — одна bridge-сеть на хост установки; Swarm — один overlay на всю
  установку; сеть создаёт поставка, агент только ensure-подключает
  (идемпотентно, 409 = успех).
- **Peer-адресация — только по именам узлов** (`http://<name>:2380`, формат — §2.1):
  имя docker-хоста в peer-адресах НЕ фигурирует. Peer-порт 2380 на хост НЕ
  публикуется — межузловой трафик остаётся внутри сети.
- **managed/external host-портов не имеют**: client 2379, peer 2380 и API
  `:8080` доступны только в сети контура. Исключение — seed на фазу
  бутстрапа: его API публикуется на host loopback (`127.0.0.1`), после
  бутстрапа публикация снимается (детали — этап 2).

## 4. Размещение

- **Plain** — ровно один docker-хост (`Hosts[]` — один хост, fail-fast при
  большем: «мультихост — Swarm»); managed-узлы размещаются на нём.
  Реестра хостов в etcd нет.
- **Swarm** — managed-узлы разносятся по swarm-нодам: анти-аффинити кворума
  (по разным нодам при числе нод ≥ N), иначе least-loaded по числу занятых
  тасков, tie-break по имени; факт выбора — в journal и панели.
- **`placed_on` фиксирован** (том данных привязан к машине): перепривязка на
  месте не допускается; перенос — замена члена
  ([05-membership.md](05-membership.md) §3).

## 5. Агент в узле контура

- Контейнер `etcdNode` (managed `<name>`, seed `etcd-seed`, внешний
  `etcd1/2/3`) несёт агент EtcdNode с `docker.sock` (или swarm-manager) и
  полной конфигурацией; отдельного контейнера-воркера с docker-доступом нет.
- Каждый агент поднимает API `:8080` (mTLS), пишет свой lease-ключ дискавери
  `/etcd/api/<id>` и ключ живости `/etcd/instances/<id>`
  ([07-api.md](07-api.md) §3; для managed — только после чтения постоянного
  серта и переключения на него, [01-agent.md](01-agent.md) §4); координация —
  lease-клеймы, лидер один
  (`/etcd/leader`, [08-operability.md](08-operability.md) §1).
- Вызовы соседних агентов — по `/api/etcd/*` с внутренним сертом
  `clients/etcdnode` ([09-api-sections.md](09-api-sections.md) §3).
