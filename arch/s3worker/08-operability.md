# S3Worker: эксплуатация

Уровень 3. Функция «эксплуатация»: классификация тика и владение клэймом,
надёжность, наблюдаемость, конфигурация и риски. Процессы —
[processes/a-provisioning.md](processes/a-provisioning.md)…
[processes/h-credentials-rotator.md](processes/h-credentials-rotator.md),
а также `processes/i-worker-startup.md`, `processes/j-worker-leader-election.md`
(именами файлов в тексте без ссылок, уровень 4); единственные таблицы
перечислений — [processes/enums.md](processes/enums.md).
Родитель — [README.md](README.md); соседи — [01-placement.md](01-placement.md),
[02-cluster-lifecycle.md](02-cluster-lifecycle.md), [03-node-scaling.md](03-node-scaling.md),
[04-security.md](04-security.md), [05-mesh-governance.md](05-mesh-governance.md),
[06-sync-probes.md](06-sync-probes.md), [07-api.md](07-api.md),
[../s3-clusters/01-transport.md](../s3-clusters/01-transport.md),
[../s3-clusters/02-keys.md](../s3-clusters/02-keys.md),
[../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md),
[../s3-clusters/04-placement.md](../s3-clusters/04-placement.md),
[../s3-clusters/08-coordination.md](../s3-clusters/08-coordination.md);
дочерний уровень 4 — [processes/enums.md](processes/enums.md),
[processes/a-provisioning.md](processes/a-provisioning.md),
[processes/b-deprovisioning.md](processes/b-deprovisioning.md),
[processes/c-node-supervisor.md](processes/c-node-supervisor.md),
[processes/d-add-node.md](processes/d-add-node.md),
[processes/e-remove-node.md](processes/e-remove-node.md),
[processes/f-sync-probe.md](processes/f-sync-probe.md),
[processes/g-mesh-governance.md](processes/g-mesh-governance.md),
[processes/h-credentials-rotator.md](processes/h-credentials-rotator.md),
`processes/i-worker-startup.md`, `processes/j-worker-leader-election.md`
(именами файлов в тексте без ссылок, уровень 4).

## 1. Тик и порядок веток

Полные таблицы состояний инстанса и кластера — [processes/enums.md](processes/enums.md)
§1–§2 (здесь не дублируются). Заявки создания и удаления кластера и инстанса
приходят через прикладной API воркера ([07-api.md](07-api.md) §1) и записываются
воркером в домен через `POST /api/s3worker/settings`.

Тик ReconcileLoop работает **каждый тик, без гейтов по дельте** (self-healing:
provision/надзор/зонд ждут не-etcd события — health-грань инстанса, docker-факты).
Контроль-плейн берётся из **опросного кэша**, полученного через
`POST /api/s3worker/settings/read` EtcdNode по точным префиксам (poll без watch,
[../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §3): в тике
дополнительный опрос etcd не выполняется. Заявки ротации кредов, заявки
внепланового зонда, клэймы и portalloc-клэйм процессы читают через
`POST /api/s3worker/settings/read` при исполнении. Применения etcd-значений
процессами (ensure секретов/PKI, read-modify-write, снятие `state`) — только по
факту изменения значения. Журналы `/s3worker/work/<C>` воркер пишет сам — в
опросный кэш домена они не входят. Владение клэймами истекает по TTL 15 с по
`since_unix` на обычных ключах через `POST /api/s3worker/settings`; takeover —
очередным тиком после истечения TTL ([J](processes/j-worker-leader-election.md) §2).

Классификация тика по `config.state`:

| Условие | Ветка |
|---|---|
| `config.state=NOT_INITIALIZED` | Provisioning — [A](processes/a-provisioning.md) |
| `config.state=TO_REMOVE` | Deprovisioning — [B](processes/b-deprovisioning.md) |
| битый или отсутствующий `config` | пропуск с логом |
| иначе (Active-кластер, включая незнакомое значение `state` с сохранением raw-строки) | Active-ветка в порядке ниже |

Active-ветка: **живая заявка ротации — эксклюзивная ветка**
([H](processes/h-credentials-rotator.md): надзор, добавление/вывод инстанса и
доводка в этом тике не идут — дисциплина «одно пересоздание за тик»); без заявки —
надзор [C](processes/c-node-supervisor.md) → add-node
[D](processes/d-add-node.md) → remove-node [E](processes/e-remove-node.md) →
доводка состава [G](processes/g-mesh-governance.md) → зонд
[F](processes/f-sync-probe.md). Ошибка G прерывает ветку до зонда (заявка зонда
живёт до исполнения); все прочие стадии независимы. Все записи домена —
`POST /api/s3worker/settings`, физическое удаление key/префиксов —
`POST /api/s3worker/settings/delete` ([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1).

Все операции — только под живым клэймом `<C>`; владение держится на всём
протяжении мутации: потеря владения (истечение TTL по `since_unix`,
[J](processes/j-worker-leader-election.md) §2) прерывает исполняющийся тик
(cancellation-гвард), критические шаги — после живой сверки клэйма;
journal-before-manipulations (`/s3worker/work/<C>`).

## 2. Клэймы, идемпотентность, takeover

- **Идемпотентность**: каждый шаг перепроверяет факт (контейнер есть?
  health-грань отвечает? bucket существует? правило mesh стоит? `state` уже
  снят?); отказ между фазами — ретрай тиком по journal-фазе.
- **Takeover после истечения TTL 15 с по `since_unix`**: клэймы (обычные ключи
  через `POST /api/s3worker/settings`), journal, состояния, заявки и portalloc
  хранятся в etcd; после истечения TTL владелец теряет клэйм, другой инстанс
  продолжает с записанной фазы; двойной контроллер невозможен (операции — только
  после живой сверки клэйма; механизм —
  [J](processes/j-worker-leader-election.md) §2).
- **Условные записи и атомарность**: переходы защищены сверкой `mod_revision`
  `config`, `version==0` клэймов и заявок; RMW `endpoints` — по значению,
  прочитанному через `POST /api/s3worker/settings/read`; батч
  `POST /api/s3worker/settings` атомарен; удаление по точным префиксам через
  `POST /api/s3worker/settings/delete` (непустой массив, любая невалидная запись
  отклоняет запрос целиком — 400). Инвариант — любые записи в `/s3/clusters/**`
  и `/s3worker/**` делает только держатель клэйма `<C>`
  ([../s3-clusters/08-coordination.md](../s3-clusters/08-coordination.md) §2).
- **Порядок записей**: `endpoints` снимается/ставится в завершающем окне
  процессов; `state` инстанса меняется до docker-мутаций (`PROVISIONING`,
  `REMOVING`) — незавершённый тик виден следующему по журналу и состояниям.

## 3. Надёжность

- **Отказ docker-хоста**: инстансы на нём `UNREACHABLE`, размещение не меняется
  (`placed_on` фиксирован — перепривязка на месте не допускается,
  [../s3-clusters/04-placement.md](../s3-clusters/04-placement.md)); новые инстансы —
  только на резолвируемые хосты.
- **Что теряется при отключении машины X**: volume инстанса — локальное хранение
  без гарантий durability, доступность его доли теряется до возврата машины;
  переживание отказа — с точностью до лага доставки (RPO = лаг репликации) ТОЛЬКО
  для связей, настроенных в `links` (инстанс без входящих связей теряет долю
  безвозвратно); восстановление полноты — backfill из живых инстансов
  (reconcile-механика ownS3,
  [../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §2). Гарантии
  строятся от реплицированных источников (etcd + mesh), не от локальных volume.
- **Отказ EtcdNode / канала 3**: контроль-плейн заморожен (записи и чтения
  через `/api/s3worker/*` недоступны — 503), живые инстансы S3 от него не
  зависят (клиенты пишут по последним `endpoints`); после восстановления тик
  доигрывает декларацию по факту.
- **Снапшоты контроль-плейна**: `/s3/clusters/**` + `/s3worker/**` снимаются
  лидером периодически (`S3Worker:Loops:SnapshotIntervalMin`,
  `S3Worker:Snapshots:Dir`, retention) и процессами в точках изменений «до/после»
  — provisioning (P0/P5), deprovisioning (X0/X3), add-node и remove-node
  (старт/финал).
- **Ретраи**: короткие сетевые — Polly jitter; ожидание подъёма инстанса —
  транзиент-толерантный цикл с бюджетом `NodeBootSec`; пробы — per-попыточный
  таймаут + пульс живости ([06-sync-probes.md](06-sync-probes.md) §4).
- **Watchdog зависших циклов**: инварианты живости/поллинга обязательны и для
  циклов S3Worker; долгие фазы Active-ветки (последовательные пробы молчащих
  инстансов) отмечаются прогресс-отметками, чтобы живой тик не принимался за
  зависание; «пульс конечного внешнего вызова» (S3-операции зонда) — тот же канон.

## 4. Наблюдаемость

- `GET /healthz` — честный health по канону воркеров: секция доступности
  `/api/s3worker/*` (канал 3 к EtcdNode), `docker-hosts` (per-host ping),
  `loops-alive` (reconcile/keepalive/snapshot), `claims`. Healthz отдаёт
  последнее состояние цикла, а не первый сбой; сетевое исключение пробы —
  `Degraded` с данными секций, а не исключение чека.
- **Единая правда для панели**: опрос `/healthz` живых инстансов по адресам из
  `GET /api/admin-panel/workers/{type}` EtcdNode ([07-api.md](07-api.md) §4),
  failover по списку адресов.
- Prometheus-метрики — `/metrics` на порту API `:8080` внутри
  `/settings/docker/network`: циклы/клэймы/фазы процессов/операции воркера
  (`s3worker_*` в Meter-именах), счётчики API по эндпоинтам и фактическим
  кодам. Телеметрия самих нод — метрики ownS3; scrape-механика — вне канона.
- **Диагностика фаз** — `/s3worker/work/<C>` (`op`/`phase`/`updated_unix`/
  `instance`/`last_error`, полный набор `op` — [processes/enums.md](processes/enums.md)
  §3) и `nodes/<I>/state`; операции доводки G — счётчики `mesh_*`
  (join/удаления/deny-перезаписи: accepted/conflict/cleaned); операции зонда F —
  счётчики `sync_probe_*` (прогоны по исходам, линки ok/offline, пары
  synced/lagging/diverged). Значения секретов в диагностику не попадают.

## 5. Конфигурация (appsettings + env)

```
S3Worker:Bucket                                    # логическое имя per-install бакета установки;
                                                     #   источник значения — ключ /settings/s3worker/bucket
                                                     #   (`etcd-<installationId>`), который EtcdNode пишет при
                                                     #   создании воркера, а воркер читает через канал 3
                                                     #   (`POST /api/s3worker/settings/read`) до bind :8080;
                                                     #   appsettings.json/env НЕ задают имя и при пустом
                                                     #   S3Worker:Bucket fail-fast НЕ вызывается;
                                                     #   fail-fast — при отсутствии/невалидности ключа в etcd
                                                     #   по паттерну S3-бакета (3–63 `[a-z0-9-]`, края — буква/цифра);
                                                     #   одно имя на всех инстансах и кластерах установки;
                                                     #   per-install bucket создаётся оркестратором
                                                     #   на каждом инстансе ownS3 ([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §5)
S3Worker:Docker { Mode: Plain|Swarm, Hosts[{Name,Endpoint}], SwarmManager,
                  Images{OwnS3="owns3:dev"}, ContourNetwork,
                  TestLabelKey="", TestLabelValue="" }
                                                    # docker-транспорт через docker.sock ([01-placement.md](01-placement.md) §1, §5);
                                                    #   ContourNetwork — имя единой сети контура /settings/docker/network;
                                                    #   два последних ключа — необязательные ключи тестовой атрибуции
                                                    #   docker-объектов для GUID-изоляции интеграционных прогонов,
                                                    #   по умолчанию пустые; в прод-контуре не задаются
S3Worker:Loops { ScanIntervalSec=5, KeepaliveSec=5, ErrorDelayMs=2000,
                 SnapshotIntervalMin=360,
                 Watchdog { Enabled=true, Multiplier=2, CheckIntervalSec=15, StopDelaySec=1 } }
                                                   # watchdog: порог сноса = Multiplier × CheckIntervalSec;
                                                   #   ScanIntervalSec/KeepaliveSec < порога — fail-fast старта
S3Worker:OwnS3 { ReplicationReconcileIntervalSec=0 }  # env OWNS3_REPLICATION_RECONCILE_INTERVAL_SECONDS;
                                                   #   0 — не ставится, дефолт OwnS3 3 ч ([04-security.md](04-security.md) §3)
S3Worker:Thresholds { NodeBootSec=100, NodeDeadSec=90, HealthIntervalSec=15,
                      SyncIntervalSec=60, SyncMaxPages=20 }
                                                   # SyncIntervalSec — гейт периода зонда F по checked_unix ([06-sync-probes.md](06-sync-probes.md) §1);
                                                   # SyncMaxPages — бюджет страниц сверки на сторону пары (06 §3);
                                                   # HealthIntervalSec — гейт сбора usage и health-проб надзора
S3Worker:Parallelism { MaxClusters=4 }
S3Worker:Snapshots { Dir="/snapshots", RetentionFiles=10, MaintenanceIntervalMin=60 }
S3Worker:Api { EnableSeedEndpoint=false, Tls{...},
               Instance="<hostname>", AdvertiseUrl="https://<hostname>:8080",
               EtcdNodes="<текущие URL EtcdNode через ';'>" }
                                                     # HTTPS-грань :8080, mTLS обязателен на /api/* ([07-api.md](07-api.md) §2);
                                                     #   Instance/AdvertiseUrl/EtcdNodes — env S3WORKER_API__INSTANCE
                                                     #   (= s3worker-<n>), S3WORKER_API__ADVERTISE_URL
                                                     #   (https://s3worker-<n>:8080), S3WORKER_API__ETCD_NODES
                                                     #   (все текущие URL EtcdNode из /etcd/api/<id> для
                                                     #   GET /api/discovery/nodes), инжектируются EtcdNode;
                                                     #   дефолта https://etcd-seed:8080 нет (seed удаляется
                                                     #   шагом seed-remove), при отсутствии env — fail-fast
#   образ воркера datacluster/s3worker с тегом DC_IMAGE_TAG (дефолт :dev при отсутствии env,
#   arch/etcdnode/processes/m-branch-image-tag.md §1, именем файла в тексте без ссылки)
# env-секреты и доставка сертов:
#   S3WORKER_API__TLS__CLIENT_CERT, S3WORKER_API__TLS__CLIENT_KEY,
#   S3WORKER_API__TLS__CLIENT_CA_PEM  — клиентский серт CN s3worker для канала к EtcdNode ([01-placement.md](01-placement.md) §6)
#   S3W_ETCD_BACKUP_ACCESSKEY, S3W_ETCD_BACKUP_SECRETKEY — спец-пара из /settings/s3worker/etcd-backup/**
#   полупара S3W_ETCD_BACKUP_* — fail-fast старта ([04-security.md](04-security.md) §1);
#   получение серверного серта своего контейнера — POST /api/s3worker/server-cert
#   с телом {"instance":"<id>"} (EtcdNode, ответ воркера — четыре поля
#   cert_pem/key_pem/ca_pem/updated_unix; ответ панели с "items" относится к
#   POST/GET /api/admin-panel/workers/{type}/server-cert, [07-api.md](07-api.md) §2)
```

Fail-fast валидации старта — неполные секретные пары (в т. ч. полупара
`S3W_ETCD_BACKUP_*`), отсутствие/невалидность `S3WORKER_API__ETCD_NODES`,
отсутствие/невалидное имя бакета из `/settings/s3worker/bucket`, отрицательные
пороги, невыполнение watchdog-условия;
`EnableSeedEndpoint` — default `false` ([07-api.md](07-api.md) §1). Конфигурация
прямого подключения к etcd и etcd-креды у воркера отсутствуют; хостовые
публикации и внешний advertised-host не переносятся — адресация строится на
DNS-именах в единой сети контура ([01-placement.md](01-placement.md) §4, §6).

## 6. Риски

| # | Риск | Митигация |
|---|---|---|
| R1 | Инстанс без входящих связей в `links` (частичный граф) или единственный инстанс: гибель его диска — потеря доли данных без реплики | рекомендация N≥2/3 и full-связность гео-групп (операционная, [../s3-clusters/02-keys.md](../s3-clusters/02-keys.md) §1); панель — индикация состава связей; риск осознан декларативностью, не запретом |
| R2 | Снос кластера/вывод инстанса уничтожает данные бэкапов его инстансов | осознанное действие оператора: панель — confirm ([02-cluster-lifecycle.md](02-cluster-lifecycle.md) §3, [03-node-scaling.md](03-node-scaling.md) §2); вывод последнего инстанса запрещён гвардой E (кластер без инстансов — только созданием) |
| R3 | Собственный зонд — единственный честный источник синхронности | зонд F ([06-sync-probes.md](06-sync-probes.md), форматы [../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md)); метрики доставки ownS3 — наблюдаемость механики, не источник истины о данных |
| R4 | Единая сеть контура установки не изолирует домены: межнодовые линки зависят от DNS-имён в `/settings/docker/network` | ограничение фиксируется явно ([01-placement.md](01-placement.md) §5); раснос по площадкам — явные селекторы оператора |
| R5 | Ротация ключей репликации/CA не автоматизирована (сертификаты бессрочные) | отзыв компрометации — deny-list ([05-mesh-governance.md](05-mesh-governance.md) §2), мгновенный; плановая ротация — roadmap; enterprise-CRL — вне |
| R6 | DR-окно ротации спец-ключа бэкапа etcd: спец-ключ живёт в env воркера и (копией) в secrets-ключе etcd; слепок etcd, снятый до ротации, несёт старое значение — восстановление из него даёт воркерам устаревший ключ до первой свежей записи | фиксируется риск-строкой; оперативное лечение — пере-подстановка значения через заявку ротации (зона выгрузки — `arch/etcdnode/02-snapshots.md` §1, восстановление — `arch/etcdnode/03-restore.md`, именами файлов в тексте без ссылок); механик DR нет |
| R7 | Отказ канала 3 (`/api/s3worker/*`) замораживает контроль-плейн при живых инстансах S3 | секция доступности `/api/s3worker/*` в `/healthz` (§4), 503 на мутациях ([07-api.md](07-api.md) §1), ретраи после восстановления EtcdNode; клиенты продолжают писать по последним `endpoints` (§3) |
