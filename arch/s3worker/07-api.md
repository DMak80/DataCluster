# S3Worker: внешний HTTP API

Уровень 3. Функция «внешний интерфейс»: приём мутаций s3-домена от панели и
стендового сида, аутентификация грани, серверный серт и дискавери. Единственная
полная таблица прикладных операций зафиксирована в §1. Родитель —
[README.md](README.md); соседи — [01-placement.md](01-placement.md),
[02-cluster-lifecycle.md](02-cluster-lifecycle.md), [03-node-scaling.md](03-node-scaling.md),
[04-security.md](04-security.md), [05-mesh-governance.md](05-mesh-governance.md),
[06-sync-probes.md](06-sync-probes.md), [08-operability.md](08-operability.md),
[../s3-clusters/01-transport.md](../s3-clusters/01-transport.md),
[../s3-clusters/02-keys.md](../s3-clusters/02-keys.md),
[../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md),
[../s3-clusters/09-panel.md](../s3-clusters/09-panel.md).

## 1. Приём мутаций

Та же HTTPS-грань `:8080`, что `/healthz` и `/metrics` (§2). Все прикладные
операции образуют закрытую секцию `/api/admin-panel/*` в смысле авторизации по
CN `adminpanel` (по образцу EtcdNode); пути операций сохранены по переносимому
канону pg и перечислены целиком в таблице ниже. **Панель в etcd домена не пишет
ничего**: все мутации, чтение и удаление домена `/s3/clusters/**` и `/s3worker/**`
воркер выполняет через `POST /api/s3worker/settings`,
`POST /api/s3worker/settings/read` и `POST /api/s3worker/settings/delete` EtcdNode
([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1); guard'ы
читают актуальное состояние из опросного кэша, а не из панельного снапшота
([08-operability.md](08-operability.md) §1). Процессы, запускаемые мутациями —
[02-cluster-lifecycle.md](02-cluster-lifecycle.md), [03-node-scaling.md](03-node-scaling.md),
[04-security.md](04-security.md), [05-mesh-governance.md](05-mesh-governance.md),
[06-sync-probes.md](06-sync-probes.md).

| Метод+путь | Назначение | Коды |
|---|---|---|
| `POST /api/s3/clusters` | создание кластера: клэйм-проверка `version(config)==0` + пакет записи `config` (`nodes=len(instances)`) и `instances × {placement, resources, state=NOT_INITIALIZED}` (0 инстансов — только `config`) через одну атомарную батч-операцию `POST /api/s3worker/settings` (сбой не оставляет частичного состояния, компенсация не требуется); валидация §3 | 201 / 400 / 409 / 422 / 503 |
| `DELETE /api/s3/clusters/{c}` | перевод `config.state=TO_REMOVE` (read-modify-write через `POST /api/s3worker/settings/read` + `POST /api/s3worker/settings`; already → 204 без записи) | 202 / 204 / 404 / 503 |
| `POST /api/s3/clusters/{c}/nodes` | добавление инстанса с заданным именем (тело `{name, placement, resources}`, где `resources` и его поля опциональны): клэйм-проверка `version(nodes/<I>/state)==0`, запись `placement`/`resources`/`state=NOT_INITIALIZED` через `POST /api/s3worker/settings`; при отсутствии `resources` или его полей недостающие значения берутся из настроек приложения S3Worker (§3) и записываются полным набором в ключ `/s3/clusters/<C>/nodes/<I>/resources` той же записью канала 3 | 201 / 400 / 404 / 409 / 503 |
| `DELETE /api/s3/clusters/{c}/nodes/{n}` | маркер демонтажа инстанса `nodes/<n>/state=TO_REMOVE` (one-way; гварды: не последний инстанс кластера — 0 инстансов валиден только декларацией при создании, вывод последнего → 409; путь к кластеру без инстансов — снос кластера целиком) | 202 / 204 / 404 / 409 / 503 |
| `PUT /api/s3/clusters/{c}/nodes/{n}/resources` | мутация ресурсов инстанса (тело `{cpu?, mem?, disk?}`; `cpu`/`mem` — rolling-пересоздание надзором C, `disk` — декларация/наблюдение); отсутствующие поля дополняются из текущего значения узла в etcd по RMW (`mod_revision`), при отсутствии сохранённого значения — из настроек приложения S3Worker (§3); полный результат записывается в тот же ключ `/s3/clusters/<C>/nodes/<I>/resources` через `POST /api/s3worker/settings` ([03-node-scaling.md](03-node-scaling.md) §3) | 200 / 400 / 404 / 503 |
| `PUT /api/s3/clusters/{c}/links` | замена графа репликации целиком (тело `{links:[{a,b}…]}`, валидация §3); запись `links` через `POST /api/s3worker/settings`, применяет доводка G ([05-mesh-governance.md](05-mesh-governance.md)) | 202 / 400 / 404 / 503 |
| `POST /api/s3/clusters/{c}/nodes/{n}/deny` | отзыв ключа инстанса: добавление имени в `denylist` кластера через `POST /api/s3worker/settings` (доводка G: полная перезапись `PUT /replication/denylist` всем инстансам, связи с ним сносятся) | 202 / 204 / 404 / 409 / 503 |
| `POST /api/s3/clusters/{c}/nodes/{n}/allow` | снятие отзыва: удаление имени из `denylist` через `POST /api/s3worker/settings` | 202 / 204 / 404 / 409 / 503 |
| `POST /api/s3/clusters/{c}/rotations` | заявка ротации клиентских кредов кластера (`/s3worker/rotations/<C>`, клэйм-проверка + запись через `POST /api/s3worker/settings`); исполнение — H ([04-security.md](04-security.md) §4) | 201 / 200 / 404 / 503 |
| `POST /api/s3/clusters/{c}/sync-probe` | внеплановый зонд синхронности/связности: заявка `/s3worker/probes/<C>` через `POST /api/s3worker/settings` put-if-absent, already → 202 идемпотентно; исполняет F ([06-sync-probes.md](06-sync-probes.md)), результат — [../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md) | 202 / 404 / 409 / 503 |
| `GET /api/config` | эффективный конфиг установки (read-only): плоский JSON групп `thresholds`/`loops`/`parallelism` (фактические поля POCO Options), пометка `source:"env"` — применяется рестартом воркера; без секретов, TLS и endpoints; etcd не читается | 200 |
| `POST /api/seed/demo` | стендовый сид демо-кластера (флаг `S3Worker:Api:EnableSeedEndpoint`, default `false`; идемпотентен; флаг выключен → 404): домен пишется воркером через `POST /api/s3worker/settings` по тем же правилам, что создание кластера | 201 / 200 / 404 |

Открытые грани (без клиентского серта): `GET /healthz`, `GET /metrics`
([08-operability.md](08-operability.md) §4). Проверка 503 — отказ канала 3
(EtcdNode недоступен либо вернул ошибку etcd); проверка 409 — нарушение
единственности (конкурентная заявка, коллизия имени, `etcd_backup=true`).

## 2. Аутентификация и TLS

- **mTLS настройки S3-кластера**: клиентский серт панели с CN `adminpanel` из
  общего CA EtcdNode ([04-security.md](04-security.md) §5); серт панели
  перевыпуска не требует. Запрос на закрытый префикс `/api/*` без валидного
  клиентского серта — **401**, чужой CN (не `adminpanel`) — **403**. Открытые
  `GET /healthz` и `GET /metrics` серт не требуют.
- **Сеть и порт**: HTTPS `:8080` работает **внутри единой сети контура
  `/settings/docker/network`, без host-публикации** ([01-placement.md](01-placement.md)
  §6); доступ к грани — только для контейнеров этой сети, включая панель и
  Prometheus.
- **Серверный серт выпускается EtcdNode для КАЖДОГО контейнера воркера
  отдельно** (CN/SAN — сетевое имя именно этого контейнера, дочерний от главного
  CA, который никому не отдаётся): панель инициирует и проверяет генерацию через
  `POST`/`GET /api/admin-panel/workers/{type}/server-cert`, ответ содержит
  `"items"` с фактами генерации и временем по контейнерам (закрытый ключ не
  отдаётся); воркер забирает свой серт по mTLS-каналу к EtcdNode операцией
  `POST /api/s3worker/server-cert` с телом `{"instance":"<id>"}` (коды и
  ретраи — `arch/etcdnode/07-api.md` §2,
  `arch/etcdnode/processes/k-worker-server-cert.md` §2, именами файлов в тексте
  без ссылки; [04-security.md](04-security.md) §5). Клиентский
  серт самого воркера для этого канала инжектируется из env
  `S3WORKER_API__TLS__CLIENT_*` ([01-placement.md](01-placement.md) §6).
  Входящая грань использует полученный серт; исходящие вызовы (Docker Engine
  API, админ-грань ownS3, EtcdNode) его не используют. Коды авторизации и
  параметры выпуска сертов закреплены в `arch/etcdnode/07-api.md` §2,
  `arch/etcdnode/09-api-sections.md` §2/§5 и
  `arch/etcdnode/processes/k-worker-server-cert.md` §1–§3 (именами файлов в
  тексте без ссылок) и здесь не пересказываются.

## 3. Валидация

Сервер — источник истины (единственные форматы ключей —
[../s3-clusters/02-keys.md](../s3-clusters/02-keys.md) §1):

- `name` кластера и инстанса — паттерн `^[a-z][a-z0-9_]{0,62}$`; имя инстанса
  не зарезервировано (`orchestrator` зарезервировано в PKI,
  [../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md) §2), уникально в
  кластере (409 при коллизии);
- `platform` — единственное значение `owns3`; инстансы — **0..9** на кластер
  (рекомендация 2–3: гео-минимум и бюджет);
- `links` — оба имени существуют в кластере, `a≠b`, пары уникальны (400);
  `deny`/`allow` — имя инстанса существует (404);
- `placement` — обязательный валидный селектор для каждого инстанса (400,
  [../s3-clusters/04-placement.md](../s3-clusters/04-placement.md));
  `resources` — `cpu` 0.01..64, `mem`/`disk` 1..65536 GiB (400); источник
  дефолтов — настройки приложения S3Worker (`S3Worker:DefaultResources` в
  `appsettings.json`: `cpu="2"`, `mem="2Gi"`, `disk="20Gi"` в пределах тех же
  диапазонов), а не константы кода и не отдельная запись в etcd: при добавлении
  инстанса без `resources` или с частичным набором недостающие значения
  берутся из этой настройки и материализуются полным набором в
  `/s3/clusters/<C>/nodes/<I>/resources` через канал 3; при частичном
  `PUT .../resources` отсутствующие поля дополняются из текущего значения узла
  в etcd по RMW (`mod_revision`), а при отсутствии сохранённого значения — из
  той же настройки; указанные поля валидируются по диапазонам (400);
- `etcdBackup` — опциональный bool (default `false`); при `true` гварды:
  **единственность `etcd_backup=true`** в `/s3/clusters/` (чтение существующих
  `config` перед записью → **409**), признак фиксируется при создании навсегда и
  не снимается; **полнота спец-пары env** `S3W_ETCD_BACKUP_ACCESSKEY` и
  `S3W_ETCD_BACKUP_SECRETKEY` (обе непустые; отсутствие или полупара → **422**,
  [../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md) §1,
  [04-security.md](04-security.md) §1).

## 4. Адресация и дискавери

Панель **берёт адрес воркера из `GET /api/admin-panel/workers/{type}` EtcdNode**
(канал 1, [../s3-clusters/09-panel.md](../s3-clusters/09-panel.md) §1): ответ
`{"items":[{"instance":"<id>","address":"<url>","status":"<status>","leader":<bool>,"last_seen_unix":<int>}]}`
сортируется по `instance` (`Ordinal`). Обращение идёт по списку адресов живых
воркеров с **failover на следующий**; все адреса недоступны — 503 и critical-алерт
`worker-api-unreachable`. Адрес воркера панель никогда не добывает из домена etcd:
дискавери-ключ из pg-канона в DataCluster не переносится, адрес и статус выдаёт
EtcdNode по координационным отметкам, а серверный серт каждого контейнера —
EtcdNode (§2, [../s3-clusters/08-coordination.md](../s3-clusters/08-coordination.md) §3).

## 5. Потребители

- **AdminPanel** — единственный штатный клиент мутаций: читает адреса и статусы
  из канала 1, вызывает `/api/*` воркера по mTLS с CN `adminpanel`; проекцию
  `/s3/clusters/**` и статусы наблюдения читает через API EtcdNode
  ([../s3-clusters/09-panel.md](../s3-clusters/09-panel.md)).
- **Стендовый сид** — `POST /api/seed/demo` при включённом флаге
  `S3Worker:Api:EnableSeedEndpoint` ([08-operability.md](08-operability.md) §5).
- **Приложения** в API воркера не ходят: клиенты пула читают `config`,
  `endpoints`, `secrets` домена через агент EtcdNode
  ([../s3-clusters/07-client-pool.md](../s3-clusters/07-client-pool.md)).
