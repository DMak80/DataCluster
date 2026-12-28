# S3Worker — оркестратор S3-кластеров

Уровень 2. Описание компонента, его обязанностей и перечень функций.
Родитель — [../README.md](../README.md); сосед уровня 2 —
[../s3-clusters/README.md](../s3-clusters/README.md). Уровень 3 — документы
функций `01`–`08`; процессы и перечисления уровня 4 в `processes/` перечислены
текстом без ссылок. EtcdNode и AdminPanel упоминаются обычным текстом без
ссылок вне иерархии.

## 1. Назначение

**S3Worker** — фоновый сервис (.NET 11), исполнительная сторона декларативного
контракта [../s3-clusters/README.md](../s3-clusters/README.md). AdminPanel
**заявляет** кластер через прикладные операции HTTP API воркера
([07-api.md](07-api.md); `state=NOT_INITIALIZED`) — воркер **поднимает**
инстансы (volume данных + контейнер ownS3 на хосте из placement-селектора,
репликационный PKI из etcd — [../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md)),
создаёт bucket per-install (у etcd-backup кластера — дополнительно фиксированный
etcd-слепковый bucket, [../s3-clusters/05-platform.md](../s3-clusters/05-platform.md)),
доводит граф репликации (`links` → join) и deny-list до инстансов, публикует
`endpoints` и снимает `state`; перевод в `TO_REMOVE` — воркер демонтирует
кластер полностью.

Домен — пул S3-хранилища бэкапов и DR-слепков etcd: данные инстанса живут
только на его volume, копия — лишь у инстансов, связанных в `links`
([05-mesh-governance.md](05-mesh-governance.md)). Потребитель домена в
DataCluster — агент EtcdNode `EtcdBackupTargetResolver` (файл
`arch/etcdnode/02-snapshots.md` §1, именем файла в тексте без ссылки): он читает
`/s3/clusters/<C>/{config,endpoints,secrets}` и находит единственный кластер с
`etcd_backup=true`.

## 2. Обязанности и границы

- **Единственный писатель** префиксов `/s3/clusters/**` и `/s3worker/**`: все
  записи, чтения и удаления идут через пять операций `/api/s3worker/*` EtcdNode
  (`settings`, `settings/read`, `settings/delete`, `heartbeat`, `server-cert`)
  по mTLS с клиентским сертом CN `s3worker` ([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md)
  §1). **Прямого etcd-клиента и etcd-кредов у воркера нет**; EtcdNode
  проверяет только границы префиксов и формат запросов, семантику ключей
  задаёт воркер.
- **Жизненный цикл контейнера воркера** (`s3worker-<n>`, образ
   `datacluster/s3worker` с тегом `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии
   env, `arch/etcdnode/processes/m-branch-image-tag.md` §1, именем файла в
   тексте без ссылки), API `:8080` внутри единой сети без host-публикации)
   задаётся веткой «тип + количество» и управляется EtcdNode:
  EtcdNode поднимает и останавливает контейнеры по `/workers/counts/s3worker`,
  монтирует `docker.sock`, доставляет env клиентского серта
  `S3WORKER_API__TLS__CLIENT_*` и спец-пары `S3W_ETCD_BACKUP_*`
  (`arch/etcdnode/11-workers.md` §5, именем файла в тексте без ссылки).
- **Сертификаты**: клиентский серт S3Worker для канала к EtcdNode инжектируется
  в env при запуске. **Серверный серт выпускается EtcdNode для каждого
  контейнера воркера отдельно** (CN/SAN — сетевое имя именно этого контейнера,
  дочерний от главного CA); воркер забирает свой серт по
  `POST /api/s3worker/server-cert` с телом `{"instance":"<id>"}`, панель
  инициирует и проверяет генерацию с `items` в ответе. Главный CA хранится
  только в etcd и используется только EtcdNode, никому не отдаётся; серт
  панели из общего CA перевыпуска не требует ([01-placement.md](01-placement.md)
  §6, [04-security.md](04-security.md) §5).
- **Единственный**, кто создаёт/удаляет контейнеры инстансов `s3w-<C>-<I>` и
  volume данных, а также выпускает и хранит per-cluster секреты и
  репликационный PKI; фактическое состояние docker сверяет инспекцией,
  состояние системы — в etcd через канал 3.
- **Несколько инстансов воркера работают одновременно**: выбор лидерства
   воркеров и пер-кластерных клэймов описан в единственном месте —
   `processes/j-worker-leader-election.md` (уровень 4, текстом без ссылки,
   без копии правила выбора); операции идемпотентны, состояние переживает
   смерть контроллера (etcd). Статусы воркеров и наблюдение гонки за
   лидерство ведутся по общему механизму EtcdNode (`arch/etcdnode/12-worker-coordination.md`
   §2–§3, `arch/etcdnode/processes/enums.md` §10–§11, именами файлов в тексте
   без ссылок; состав ключей `/s3worker/**` — `arch/etcdnode/12-worker-coordination.md` §4).
- **Не входит**: механика mesh-репликации ownS3, S3-раздел AdminPanel,
  клиент пула (PgWorker вне объёма), плановая ротация ключей репликации и CA,
  enforcement квот диска (`resources.disk` — инфо-поле).

## 3. Функции

| Функция | Содержание | Документ |
|---|---|---|
| Модель размещения и инстансы | docker-транспорт `docker.sock`, контейнер ownS3 `s3w-<C>-<I>` и volume данных, контейнерный S3-порт `9000`, placement-селекторы, единая сеть и DNS-адресация, инстансы воркера под управлением EtcdNode | [01-placement.md](01-placement.md) |
| Жизненный цикл кластера | состояния кластера и инстанса, создание (A), демонтаж (B), надзор инстансов (C), bucket'ы `S3Worker:Bucket` и `etcd-backups`, запись и удаление домена через `/api/s3worker/*` | [02-cluster-lifecycle.md](02-cluster-lifecycle.md) |
| Масштабирование состава | добавление (D) и вывод (E) инстанса, гварды, применение ресурсов, актуализация `endpoints` и `config.nodes` | [03-node-scaling.md](03-node-scaling.md) |
| Безопасность и ротации | креды клиентской грани, спец-пара `S3W_ETCD_BACKUP_*`, репликационный PKI, env-доставка, mTLS с клиентским сертом из env и по-контейнерным серверным сертом, ротация кредов (H) | [04-security.md](04-security.md) |
| Доводка mesh | приведение графа репликации `links` и deny-list инстансов к декларации (G), изоляция deny-инстанса | [05-mesh-governance.md](05-mesh-governance.md) |
| Зонд связности и синхронности | периодические и внеплановые пробы (F), статусы `connectivity` и `sync`, заявки зонда | [06-sync-probes.md](06-sync-probes.md) |
| Внешний HTTP API | приём мутаций панели и сида в секции `/api/admin-panel/*`, mTLS CN `adminpanel`, валидация, дискавери через канал 1, `GET /api/config` | [07-api.md](07-api.md) |
| Эксплуатация | классификация тика, надёжность, наблюдаемость, конфигурация, риски | [08-operability.md](08-operability.md) |

Точные автоматы состояний и перечисления — отдельные документы уровня 4 в
`processes/` (`enums.md`, `a-provisioning.md`, `b-deprovisioning.md`,
`c-node-supervisor.md`, `d-add-node.md`, `e-remove-node.md`, `f-sync-probe.md`,
`g-mesh-governance.md`, `h-credentials-rotator.md`, `i-worker-startup.md`,
`j-worker-leader-election.md`); с уровня 2 ссылки на них не ставятся.

## 4. Взаимодействие

Три канала взаимодействия ([../s3-clusters/README.md](../s3-clusters/README.md)
§3, спека `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` §3.1, именем и разделом в тексте без ссылки):

1. **AdminPanel → EtcdNode** (`/api/admin-panel/*`, mTLS, CN `adminpanel`):
   задаётся только количество воркеров по типам
   (`PUT /api/admin-panel/workers/{type}/count`), запрашиваются адреса и
   статусы поднятых воркеров (`GET /api/admin-panel/workers/{type}`),
   инициируется и проверяется генерация серверного серта для каждого
   контейнера (`POST`/`GET /api/admin-panel/workers/{type}/server-cert`, ответ
   с `items`). Через этот канал настройка S3-кластера не идёт; панель в etcd
   не ходит.
2. **AdminPanel → S3Worker** (`/api/admin-panel/*`, mTLS, CN `adminpanel`):
   прикладные операции создания/удаления кластера, масштабирования,
   `links`, `deny`/`allow`, ротации, зонда и чтение проекции домена
   ([07-api.md](07-api.md)); адрес и статус воркера панель берёт из канала 1,
   failover — по списку адресов.
3. **S3Worker → EtcdNode** (`/api/s3worker/*`, mTLS, CN `s3worker`):
   батч-запись, чтение и удаление настроек по префиксам, координационная
   отметка и получение серверного серта своего контейнера
   ([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1).

- **S3Worker → docker / инстансы ownS3**: доступ к Docker Engine API через
  `docker.sock`, управление контейнерами и volume инстансов
  ([01-placement.md](01-placement.md), [02-cluster-lifecycle.md](02-cluster-lifecycle.md));
  админ-грань инстансов (`/healthz`, bucket'ы, replication/join/targets/
  denylist/probe) — только штатные протоколы ([05-mesh-governance.md](05-mesh-governance.md),
  [06-sync-probes.md](06-sync-probes.md)).
- **EtcdNode → пул S3**: агент EtcdNode `EtcdBackupTargetResolver` читает
  `/s3/clusters/<C>/{config,endpoints,secrets}` и выгружает DR-слепки в
  `etcd-backups` ([../s3-clusters/07-client-pool.md](../s3-clusters/07-client-pool.md)).
- **Prometheus → S3Worker**: открытые грани `GET /healthz`, `GET /metrics` на
  `:8080` внутри `/settings/docker/network` без host-публикации
  ([08-operability.md](08-operability.md) §4).

## 5. Свойства, на которые опираются все функции

- **Идемпотентность каждого шага**: повторная сверка факта (контейнер есть?
  health-грань отвечает? bucket существует? правило mesh стоит? `state` уже
  снят?) — [08-operability.md](08-operability.md) §2.
- **Journal-before-manipulations**, фиксированный порядок записей, клэймы и
  условные записи (RMW) — [08-operability.md](08-operability.md) §2;
  [../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §3.
- **Декларативная модель**: отсутствие `config.state` = Active-кластер;
  `NOT_INITIALIZED`/`TO_REMOVE` — заявки; полные таблицы состояний инстанса и
  кластера — в `processes/enums.md` (уровень 4, текстом без ссылки),
  семантика `config` — [../s3-clusters/02-keys.md](../s3-clusters/02-keys.md) §1.
- **Секреты и PKI — per-cluster в etcd** и переживают пересоздание
  контейнеров ([04-security.md](04-security.md) §1–§2); env инстанса —
  транспорт доставки значений, не хранилище.
- **Адресация — DNS-имена в единой сети контура** `/settings/docker/network`:
  контейнерный S3-порт `9000`, `endpoints` и репликационный advertised-endpoint
  по DNS-имени инстанса ([01-placement.md](01-placement.md) §4,
  [../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §3).
- **Гарантии — от реплицированных источников**: etcd (декларации и координация)
  и mesh-репликация; локальный volume инстанса копией не является
  ([08-operability.md](08-operability.md) §3).
