# S3Worker: модель размещения и инстансы кластера

Уровень 3. Как устроены инстансы кластера и инстансы самого воркера:
docker-транспорт, контейнер ownS3 и volume данных, S3-порт,
placement-селекторы и привязка к хостам, адресация в единой сети, поставка
воркера. Процессы, использующие модель, — [жизненный цикл](02-cluster-lifecycle.md),
[масштабирование](03-node-scaling.md); секреты и PKI —
[безопасность](04-security.md); конфигурация воркера —
[08-operability.md](08-operability.md) §5. Родитель — [README.md](README.md);
соседи — [02-cluster-lifecycle.md](02-cluster-lifecycle.md),
[03-node-scaling.md](03-node-scaling.md), [04-security.md](04-security.md),
[05-mesh-governance.md](05-mesh-governance.md), [08-operability.md](08-operability.md).

## 1. Транспорт docker и конфигурация

- **Транспорт** — Docker Engine API через монтирование `docker.sock`
  (`unix:///var/run/docker.sock`) в контейнере воркера; в контуре
  Plain/single-host удалённые транспорты и их env-секреты не переносятся.
- **Конфиг** ([08-operability.md](08-operability.md) §5): `S3Worker:Docker`
  (`Mode`, `Hosts[{Name,Endpoint}]`, `Images{OwnS3}`, `ContourNetwork`),
  секции циклов, ownS3, порогов и параллелизма. Конфигурация прямого
  подключения к etcd и etcd-креды у воркера отсутствуют; диапазоны
  публикуемых портов и внешний advertised-host не переносятся — адресация
  строится на DNS-именах в единой сети (§4).
- **Режим Plain** (сегодняшний контур): `Hosts[{Name,Endpoint}]`, per-host
  клиент Engine API, контейнеры `s3w-<C>-<I>`, restart-политика
  `unless-stopped`. Swarm-ветка — будущая ветка (roadmap `t01`).
  Перечисление объектов кластера (сироты, занятость) — по префиксу
  `s3w-<C>-` + label `s3worker` (имена инстансов произвольные — перебор
  детерминированных имён невозможен).

## 2. Инстанс кластера = контейнер `s3w-<C>-<I>`

- **Образ** — `owns3:dev` (`S3Worker:Docker:Images{OwnS3}`): внешний,
  собирается репозиторием `../OwnS3` (`deploy/build-image.sh` там), в
  DataCluster не собирается и в registry не кладётся; его наличие —
  предусловие приёмки ([../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §1).
  Инстанс — ownS3 single-drive: данные в одном каталоге
  `OWNS3_DATA_DIR=/data`.
- **Volume данных** `s3w-<C>-<I>-data` → `/data`: данные объектов и
  targets/cursors репликации переживают пересоздание контейнера. Платформа —
  единственная: `platform=owns3` ([../s3-clusters/02-keys.md](../s3-clusters/02-keys.md) §1).
- **S3-порт**: контейнерный `9000` без публикации на docker-хост; клиентская
  грань и межнодовые линки адресуются DNS-именем инстанса и тем же портом
  `9000` (§4).
- **Лимиты** контейнера из `nodes/<I>/resources` (cpu/mem; `disk` —
  декларация целевого объёма volume и инфо-поле для квота-наблюдения,
  enforcement-примитива у docker-volume нет): расхождение живого контейнера
  с декларацией сводит надзор пересозданием
  ([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §4).
- **Bucket'ы инстанса** — пер-инстал `S3Worker:Bucket` на каждом инстансе и
  дополнительно `etcd-backups` у etcd-backup кластера; создаёт воркер,
  идемпотентно ([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §5).
- **Env** инстанса (креды клиентской грани, репликационный материал,
  параметры reconcile) генерирует воркер при создании — состав и правила
  доставки — [04-security.md](04-security.md) §3;
  `OWNS3_REPLICATION_ADVERTISED_ENDPOINT` строится по DNS-имени (§4).
- **Имя инстанса** задаётся декларацией (`nodes/<I>`), паттерн и
  уникальность — [07-api.md](07-api.md) §3; имена docker-объектов
  детерминированы от него.

## 3. Placement-селекторы и привязка к хостам

Контракт привязки — [../s3-clusters/04-placement.md](../s3-clusters/04-placement.md);
поведение воркера:

- **Атрибуты хоста**: plain — имя из `S3Worker:Docker:Hosts[]` (атрибут
  `docker_host`); swarm (будущая ветка) — hostname нод и `node.labels.*`
  (атрибуты `swarm_node` / `swarm_labels`, `GET /nodes`).
- **Резолюция селектора** — фаза планирования provisioning/add-node:
  конъюнкция равенств → список кандидатов → детерминированный выбор
  (least-loaded по числу занятых портов/тасков, tie-break по имени) → ключ
  `nodes/<I>/placed_on`. Ноль кандидатов — transient-фейл фазы (ретрай тиком:
  хост может появиться в конфигурации).
- **Привязка фиксирована**: размещение не перепривязывается на месте —
  перенос инстанса выполняется выводом и добавлением
  ([03-node-scaling.md](03-node-scaling.md)); отказ docker-хоста оставляет
  инстансы на нём `UNREACHABLE` до возврата машины
  ([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §4).
- **Анти-аффинити автоматикой не вводится**: раснос по площадкам —
  обязанность оператора (явные селекторы); канон фиксирует рекомендацию
  «ноды одного кластера — на разных хостах/площадках»
  ([../s3-clusters/04-placement.md](../s3-clusters/04-placement.md) §4).

## 4. Portalloc и адресация в единой сети

- **Логический S3-порт `9000`** — один на инстанс, закрепление в
  `/s3worker/portalloc/<C>` (переживает rebuild; семантика —
  [../s3-clusters/08-coordination.md](../s3-clusters/08-coordination.md) §1).
  Довыделение выполняется только держателем глобального клэйма
  `/s3worker/locks/portalloc` на обычном ключе через канал 3; не взял клэйм —
  InProgress (следующий тик), takeover после истечения TTL 15 с по `since_unix`
  без оператора (механизм — `processes/j-worker-leader-election.md`, уровень 4,
  текстом без ссылки). Полностью закреплённый portalloc (rebuild, повторный
  проход) клэйма не требует.
  Публикаций на docker-хост и внешнего advertised-host нет.
- **DNS-имя инстанса** `s3w-<C>-<I>` в единой сети контура
  `/settings/docker/network` (§5); закрепление DNS-привязки инстанса ведётся
  в `/s3worker/portalloc/<C>` и переживает пересоздание контейнера.
- **Восстановление адреса** безадресного инстанса — лестница: до любых
  деструктивных действий — portalloc → реконструкция из inspect живого
  контейнера (DNS-имя и контейнерный порт `9000`) → новая аллокация
  ([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §4).
- **Клиентская точка дискавери `endpoints`** — строка
  `"<dns-имя>:9000,<dns-имя>:9000,…"`, например
  `"s3w-backups-east1:9000,s3w-backups-east2:9000"`
  ([../s3-clusters/02-keys.md](../s3-clusters/02-keys.md) §1–§2);
  `OWNS3_REPLICATION_ADVERTISED_ENDPOINT` = `http://<dns-имя>:9000` — DNS-имя
  инстанса в `/settings/docker/network` и тот же контейнерный S3-порт `9000`
  ([../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md) §2,
  [../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §3).

## 5. Сеть

- Инстансы создаются в **единой сети контура установки**
  `/settings/docker/network` (ключ конфигурации `ContourNetwork`; имя сети
  поставки читается из `/settings/docker/network`). Per-cluster сеть не
  создаётся: межнодовая коммуникация mesh и клиенты идут по DNS-именам в
  едином namespace адресов. Домен не порождает `*-net-*` объектов.
- Контейнеры воркера `s3worker-<n>` и инстансы `s3w-<C>-<I>` находятся в той
  же единой сети; API воркера `:8080` и S3-грань инстансов `:9000` доступны
  только внутри неё.

## 6. Инстансы самого воркера

- **Поставка**: контейнер `s3worker-<n>` (где `<n>` — 16 строчных hex,
  случайный на каждое создание) образа `datacluster/s3worker` с тегом
  `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии env,
  `arch/etcdnode/processes/m-branch-image-tag.md` §1, именем файла в тексте
  без ссылки) под управлением EtcdNode по ветке «тип + количество»
  (`/workers/counts/s3worker`, `arch/etcdnode/11-workers.md` §5, именем
  файла в тексте без ссылки). Один контейнер за тик на тип; при `count = 0`
  выравнивание до нуля; политика перезапуска не ставится (дрифт и подъём
  обеспечивает EtcdNode), атрибутированная чистка не трогает чужие объекты.
- **Монтирование**: `/var/run/docker.sock:/var/run/docker.sock` (доступ к
  Docker Engine API для управления инстансами ownS3); единая сеть
  `/settings/docker/network`; API `:8080` внутри сети без host-публикации.
- **Env клиентского серта**: `S3WORKER_API__TLS__CLIENT_CERT`,
  `S3WORKER_API__TLS__CLIENT_KEY`, `S3WORKER_API__TLS__CLIENT_CA_PEM` (CN
  `s3worker`, выпускает лидер EtcdNode, инжектирует при создании контейнера
  имплементер `s3worker` EtcdNode). По этому серту воркер открывает mTLS-канал
  к `/api/s3worker/*`.
- **Env спец-пары**: `S3W_ETCD_BACKUP_ACCESSKEY` /
  `S3W_ETCD_BACKUP_SECRETKEY` из `/settings/s3worker/etcd-backup/**`;
  полупара — fail-fast старта S3Worker ([04-security.md](04-security.md) §1,
  [08-operability.md](08-operability.md) §5).
- **Серверный серт**: в env НЕ инжектируется — выдаётся EtcdNode **для
  каждого контейнера воркера отдельно** (CN/SAN — сетевое имя именно этого
  контейнера, дочерний от главного CA); панель инициирует и проверяет
  генерацию (`POST`/`GET /api/admin-panel/workers/{type}/server-cert`, ответ с
   `items`), воркер забирает свой серт по `POST /api/s3worker/server-cert` с
   телом `{"instance":"<id>"}` по уже установленному mTLS-каналу (коды и
   ретраи — `arch/etcdnode/07-api.md` §2,
   `arch/etcdnode/processes/k-worker-server-cert.md` §2, именами файлов в
   тексте без ссылки; [04-security.md](04-security.md) §5).
- **Где используется**: создание кластера (`processes/a-provisioning.md`),
  добавление инстанса (`processes/d-add-node.md`), пересоздание надзором
  (`processes/c-node-supervisor.md`), ротация кредов
  (`processes/h-credentials-rotator.md`) — имена файлов уровня 4 в тексте
  без ссылок.
