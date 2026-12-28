# EtcdNode: контракт домена `/etcd/*`

Уровень 3. Ключи домена и координационного слоя, их форматы, писатели,
читатели и инварианты записи. Модель агента — [01-agent.md](01-agent.md);
секции и авторизация — [09-api-sections.md](09-api-sections.md);
аутентификация etcd — [10-etcd-auth.md](10-etcd-auth.md); значения
перечислений — [processes/enums.md](processes/enums.md); процессы —
[processes/a-membership.md](processes/a-membership.md),
[processes/b-node-supervisor.md](processes/b-node-supervisor.md),
[processes/c-snapshot-export.md](processes/c-snapshot-export.md),
[processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md), [processes/e-services.md](processes/e-services.md), [processes/f-api-tls.md](processes/f-api-tls.md),
[processes/g-etcd-auth.md](processes/g-etcd-auth.md), [processes/h-node-stop.md](processes/h-node-stop.md),
[processes/i-worker-reconcile.md](processes/i-worker-reconcile.md),
[processes/j-worker-coordination.md](processes/j-worker-coordination.md),
[processes/k-worker-server-cert.md](processes/k-worker-server-cert.md),
[processes/l-dynamic-host-port.md](processes/l-dynamic-host-port.md),
[processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md).

Ключи прежних доменов и серт API прежнего воркера не читаются и не
пишутся; миграция не выполняется.

## 1. Ключи

| Ключ | Формат | Пишет | Читает | Назначение |
|---|---|---|---|---|
| `/etcd/config` | JSON `{"nodes":N,"created_unix":T}` | API-обработчик любого агента (`PUT /api/etcd/config`) | каждый агент (в т.ч. seed вне зависимости от лидер-клейма); API-обработчики секций `etcd` и `admin-panel` | декларация числа managed-узлов; 0/отсутствие — только наблюдение (external-контур, стенд) |
| `/etcd/nodes/<n>/state` | строка `NOT_INITIALIZED\|PROVISIONING\|RUNNING\|UNREACHABLE\|REMOVING`; `<n>` — 64-битный идентификатор ноды из имени managed-узла (формат — [04-placement.md](04-placement.md) §2.1) | агент-лидер | агент-лидер; API-обработчик `admin-panel` (`keys`) | жизненный цикл managed-узла; tombstone `REMOVING` по `<n>` сохраняется до успешного нового члена |
| `/etcd/nodes/<n>/placed_on` | строка — имя docker-хоста (Plain — единственный; Swarm — swarm-нода) | агент-лидер | агент-лидер; API-обработчик `admin-panel` (`keys`) | фактическое размещение (после резолва размещения, [04-placement.md](04-placement.md) §4) |
| `/etcd/nodes/used/<name>` | `<n>` (16-hex идентификатор ноды из имени); `<name>` — полное имя managed-узла ([04-placement.md](04-placement.md) §2.1); `segments[3]="used"` парсером узлов игнорируется | агент-лидер (однократная NotExists-запись в `AddAsync` до `member add`) | агент-лидер; классификация managed/external и `SeedLifecycleProcess` | **текущий реестр** выданных имён: удаляется вместе с `/etcd/nodes/<n>/{state,placed_on}` при `CleanupOrphanKeysAsync` (тик `managed.Count == config.Nodes`) и при переборе (`keepTombstone:false`); tombstone `REMOVING` (`keepTombstone:true`) сохраняет все три ключа до успешного нового члена; `Kv.ModRevision` этой записи = `CreatedRevision` узла — детерминированный порядок добавления для текущих узлов (перебор, замена, move-leader, endpoint-декларация; [processes/a-membership.md](processes/a-membership.md) A0/A4/A5/A6, [processes/b-node-supervisor.md](processes/b-node-supervisor.md) B3, [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md) §1). Защита docker-сирот по этому реестру НЕ выполняется — только по свежему member list |
| `/etcd/leader` | lease TTL 15 с | агент-лидер | агент | единый лидер-клейм на кластер: состав/надзор, сопровождение сервисов, сверка/выпуск сертов API и DR-слепки/обслуживание |
| `/etcd/instances/<id>` | lease TTL 15 с; значение — имя узла (`<name>`, `etcd-seed`, внешние `etcdN`) | каждый агент — свой `<id>`; для managed — только после чтения постоянного серта и переключения на него ([01-agent.md](01-agent.md) §4) | диагностика | живость агента; `<id>` — имя узла (формат — [04-placement.md](04-placement.md) §2.1) |
| `/etcd/api/<id>` | lease TTL 15 с, JSON `{"url","instance","since_unix","cert_thumbprint"?}` (`cert_thumbprint` — отпечаток постоянного серта) | каждый агент — свой `<id>`; для managed — только после чтения постоянного серта и переключения на него ([01-agent.md](01-agent.md) §4) | discovery-обработчик любого агента | источник `GET /api/discovery/nodes`; URL — `https://<имя узла>:8080` (`https://<name>:8080`, `https://etcd-seed:8080`), `instance` = `<name>` |
| `/etcd/work` | JSON `{"op","phase","updated_unix","instance","last_error"?}` | агент-лидер | диагностика | журнал фаз состава и надзора (journal-before-manipulations) |
| `/etcd/snapshots` | JSON `{"state":"OK"\|"FAILED","last_uploaded_unix"?,"last_object"?,"last_sha256"?,"size_bytes"?,"interval_min"?,"error"?}` | агент-лидер | агент-лидер; API-обработчик `admin-panel` (`keys`) | статус DR-выгрузки (семантика покрытия — §3) |
| `/workers/api_tls/etcdnode` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","client_ca_pem"?:"<PEM>","client_ca_key_pem"?:"<PEM>","updated_unix":<unix>,"updated_by":"<etcdnode-seed|etcdnode>"}` | seed (bootstrap — §5) и лидер EtcdNode (перевыпуск серверного серта) | каждый агент; API-обработчик `admin-panel` — только метаданные и `client_ca_pem` (redaction — [09-api-sections.md](09-api-sections.md) §5) | серверный серт mTLS API; `client_ca_pem` — CA клиентских сертов для mTLS; `client_ca_key_pem` — ключ выпуска этих сертов. Закрытые ключи серверного серта (`key_pem`, `client_ca_key_pem`) панель не читает и не отдаёт; свой клиентский серт панель получает через env (этап 2/7); redaction — 09 §5. Отсутствующее `client_ca_pem` — env-фоллбек ([01-agent.md](01-agent.md) §3) |
| `/workers/api_tls/clients/<name>` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<unix>,"updated_by":"etcdnode"}` | лидер EtcdNode | сам сервис (`<name>`) — получает `cert_pem`+`key_pem` через env при создании контейнера (лидер читает из etcd и подставляет в env; панель — этап 2/7; имена env — `processes/e-services.md` §3; для `adminpanel` — `../adminpanel/01-architecture.md` §8); API-обработчик `admin-panel` — redaction по [09-api-sections.md](09-api-sections.md) §5 | клиентский серт mTLS API для сервиса с `api-client=true` (§6), кроме безусловных `clients/etcdnode` и `clients/s3worker`, выпускаемых вне деклараций `/settings/services/**` ([processes/f-api-tls.md](processes/f-api-tls.md) §4); удаление сервиса из декларации ключ не удаляет |
| `/workers/api_tls/clients/etcdnode` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<unix>,"updated_by":"etcdnode"}` | лидер EtcdNode (seed — на бутстрапе, если ключа нет) | каждый агент (вызовы другого EtcdNode); API-обработчик `admin-panel` (redaction) | внутренний клиентский серт CN `etcdnode` ([09-api-sections.md](09-api-sections.md) §3) |
| `/workers/api_tls/clients/s3worker` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<unix>,"updated_by":"etcdnode"}` | лидер EtcdNode (безусловно, вне декларации `/settings/services/**`, [processes/f-api-tls.md](processes/f-api-tls.md) §4) | сам сервис через env ([11-workers.md](11-workers.md) §5); API-обработчик `admin-panel` (redaction) | клиентский серт CN `s3worker` ([09-api-sections.md](09-api-sections.md) §3) |
| `/workers/counts/<type>` | строковое представление целого `≥ 0` | API-обработчик секции `admin-panel` (`PUT /api/admin-panel/workers/{type}/count`, для `etcdnode` — отображение на `/etcd/config` по §6.2) | лидер EtcdNode (`ReconcileLoop`, процесс I) и API-обработчик секции `admin-panel` | желаемое число воркеров типа (`<type>` — [processes/enums.md](processes/enums.md) §9) |
| `/workers/coordination/<type>/heartbeats/<instance>` | JSON `{"address":"<url>","leader_claim":<bool>,"unix":<int>,"updated_unix":<int>}` | API-обработчик секции `s3worker` (`POST /api/s3worker/heartbeat`, тип `s3worker`) либо лидер EtcdNode в процессе J (тип `etcdnode`, из lease-ключей `/etcd/instances/<id>` и `/etcd/api/<id>`) | процесс J и API-обработчик секции `admin-panel` (`GET /api/admin-panel/workers/{type}`) | последняя координационная отметка экземпляра, обычный ключ без lease (удаляется только атрибутированной чисткой) |
| `/workers/api_tls/servers/<type>/<instance>` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<int>,"updated_by":"etcdnode"}` | агент EtcdNode (процесс K; для `type=etcdnode` публичная инициация K запрещена — 404, серты managed-узлов выпускает только процесс L, см. строку ниже): по панельному `POST /api/admin-panel/workers/{type}/server-cert` (лидер под `/etcd/leader`) **для каждого атрибутированного контейнера типа**, либо по выдаче воркеру `POST /api/s3worker/server-cert` с `{"instance":"<id>"}` (обработчик любого живого агента, атомарная мутация txn по отсутствию ключа адресуется клиентскому URL лидера etcd по правилу [07-api.md](07-api.md) §2 «Декларация состава», не перезаписывая параллельный выпуск; при `INVALID` — перевыпуск по `ModRevisionEqual`; оба пути txn — §2 настоящего документа) | API-обработчик секции `s3worker` (`POST /api/s3worker/server-cert`, выдача всегда чтением из etcd) и API-обработчик секции `admin-panel` — только факты `generated`/`items` в `GET /api/admin-panel/workers/{type}/server-cert` и redacted-значение в `POST /api/admin-panel/keys` (redaction — [09-api-sections.md](09-api-sections.md) §5); закрытый ключ ни панели, ни в логи | серверный серт воркера конкретного контейнера `(type, instance)`, дочерний от главного CA |
| `/workers/api_tls/servers/etcdnode/<name>` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<int>,"updated_by":"etcdnode"}`; `<name>` — имя managed-узла ([04-placement.md](04-placement.md) §2.1) | только лидер EtcdNode под `/etcd/leader` (процесс [L](processes/l-etcdnode-server-cert.md); публичная инициация K для `type=etcdnode` запрещена — [07-api.md](07-api.md) §2) | сам агент этого узла (полный материал, только из локального etcd; [01-agent.md](01-agent.md) §4); API-обработчик `admin-panel` — только метаданные и redacted-значение в `POST /api/admin-panel/keys` (redaction — [09-api-sections.md](09-api-sections.md) §5); `GET /api/workers` — метаданные целевого серта без закрытого ключа | серверный серт managed-узла `etcdnode`, частный случай общего пути `/workers/api_tls/servers/<type>/<instance>` для `type=etcdnode` с отдельным писателем и параметрами выпуска, дочерний от главного CA; параметры выпуска — ниже в §1, состояния и переходы — [processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md) |
| `/settings/s3worker/etcd-backup/accesskey` | строка-секрет | seed на bootstrap (txn «ключа нет», перезаписи нет, оператор не управляет) | только лидер EtcdNode (имплементер `s3worker` инжектирует `S3W_ETCD_BACKUP_ACCESSKEY`) | спец-пара для ключа `backups` etcd-backup кластера, панели не отдаётся (redaction — [09-api-sections.md](09-api-sections.md) §5) |
| `/settings/s3worker/etcd-backup/secretkey` | строка-секрет | seed на bootstrap (txn «ключа нет», перезаписи нет, оператор не управляет) | только лидер EtcdNode (имплементер `s3worker` инжектирует `S3W_ETCD_BACKUP_SECRETKEY`) | спец-пара для ключа `backups` etcd-backup кластера, панели не отдаётся (redaction — [09-api-sections.md](09-api-sections.md) §5) |
| `/settings/s3worker/bucket` | строка `etcd-<installationId>` (4 строчных hex) | лидер EtcdNode при создании S3Worker (txn «ключа нет», без перезаписи; [11-workers.md](11-workers.md) §5) | S3Worker через канал 3 `POST /api/s3worker/settings/read` ([07-api.md](07-api.md) §2) | источник имени per-install бакета `S3Worker:Bucket`, который воркер идемпотентно создаёт для приёма бэкапов от EtcdNode; в канал 3 доступен только этот точный ключ `/settings/**` |

Единственный клиент etcd — агенты EtcdNode; панель и прочие клиенты
ходят только через API ([09-api-sections.md](09-api-sections.md),
[10-etcd-auth.md](10-etcd-auth.md)). `/etcd/*` пишет только агент EtcdNode: каждый узел — свои
`/etcd/instances/<id>` и `/etcd/api/<id>`, лидер — общие ключи
(`/etcd/nodes/*`, `/etcd/work`, `/etcd/snapshots`), API-обработчик любого
агента — `/etcd/config`.
`/workers/api_tls/**` панель НЕ пишет: серверный ключ
`/workers/api_tls/etcdnode` пишут seed (bootstrap) и лидер EtcdNode,
клиентские `/workers/api_tls/clients/<name>` — только лидер, серверные серты
воркеров `/workers/api_tls/servers/<type>/<instance>` — агент EtcdNode
(процесс K). Координационные
ключи `/etcd/{leader,instances,work}` вне
панельного контракта. Unknown-ключи — не ошибка (толерантные парсеры, как
pg/kafka/valkey/s3).

### Параметры выпуска сертов API

Единственное место канонических параметров и SAN серверного серта воркера —
настоящий раздел §1. **Один серт на атрибутированный контейнер**
`(type, instance)` (процесс K; для `type=etcdnode` публичная инициация K
запрещена — 404): канонический SAN-набор серверного серта воркера ключа
`/workers/api_tls/servers/<type>/<instance>` = DNS-имя именно этого контейнера
в сети `/settings/docker/network` из docker-факта атрибутированных
контейнеров (метки — [11-workers.md](11-workers.md) §3; имя/сетевой алиас —
[11-workers.md](11-workers.md) §5 для `s3worker`,
[04-placement.md](04-placement.md) §2.1 для `etcdnode`, дубликаты
убираются); канонический набор SAN для `/workers/api_tls/etcdnode` не меняется
(см. ниже). Параметры выпуска серверного серта воркера: CN = `<dnsName>`
этого контейнера, EKU `serverAuth`, срок 3650 дней, подпись `client_ca_key_pem` ключа
`/workers/api_tls/etcdnode`, `updated_by:"etcdnode"`; при перевыпуске
сохраняются `client_ca_pem` и `client_ca_key_pem`. Никому не отдаются закрытый
материал `client_ca_key_pem` и каноническая пара (`client_ca_pem` +
`client_ca_key_pem`) целиком, тогда как публичный `client_ca_pem` выдаётся для
доверия по правилу настоящего §1 (панели, env
`S3WORKER_API__TLS__CLIENT_CA_PEM`, поле `ca_pem` ответа
`POST /api/s3worker/server-cert`; спецификация §5.3–§5.4).
Параметры выпуска серверного серта managed-узла `etcdnode`
`/workers/api_tls/servers/etcdnode/<name>` (процесс L) — полное описание ниже
в настоящем §1 («Серверный серт ключа `/workers/api_tls/servers/etcdnode/<name>`»).

Семантика полей координационной отметки
`/workers/coordination/<type>/heartbeats/<instance>`: `unix` — время отметки,
по которому считается давность `now - unix` и которое возвращается в
`last_seen_unix` ответа панели; `updated_unix` — время записи отметки агентом
EtcdNode (диагностика).

Серверный серт ключа `/workers/api_tls/etcdnode`: CN `etcdnode`, EKU
`serverAuth`, срок 3650 дней; **единственное место канонического SAN-набора** —
ядро `etcdnode`, `etcd-seed`, `localhost`, `host.docker.internal`,
`IP:127.0.0.1` плюс DNS-имена **внешних/стендовых** членов из member list
(дубликаты убираются; перевыпуск с сохранением `client_ca_pem`/`client_ca_key_pem`).
Автоматическое включение DNS-имён managed-членов и ожидаемого `<name>` нового
managed-узла в SAN общего серта исключено; серт конкретного managed-узла
выпускается отдельно в ключе `/workers/api_tls/servers/etcdnode/<name>`
([processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md)).
Серверный серт ключа `/workers/api_tls/servers/etcdnode/<name>`: CN `<name>`
([04-placement.md](04-placement.md) §2.1), EKU `serverAuth`, срок 3650 дней,
подпись `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`; SAN: `<name>`,
`localhost`, `host.docker.internal`, IP `127.0.0.1`. Поля
`client_ca_pem`/`client_ca_key_pem` в ключ узла не копируются;
`updated_by:"etcdnode"`, `updated_unix` обновляется при перевыпуске.
Временный серверный серт managed-узла: выпускается лидером только на имя новой
ноды `<name>` (CN `<name>`), EKU `serverAuth` (`1.3.6.1.5.5.7.3.1`), SAN только
`<name>`, подписывается `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`,
`notBefore=now`, `notAfter=now.AddMinutes(5)` (срок действия 5 минут), без записи
в etcd, передаётся через env контейнера ([01-agent.md](01-agent.md) §3). Доверие
на мTLS-грани и граница применения — [07-api.md](07-api.md) §1–§2 и
[10-etcd-auth.md](10-etcd-auth.md) §5; переключение на серт узла и забывание
env-серта — [01-agent.md](01-agent.md) §4.
Клиентский серт ключа `/workers/api_tls/clients/<name>`: CN
`<name>`, EKU `clientAuth`, срок 3650 дней. Значение `updated_by`: seed на
bootstrap — `etcdnode-seed`; лидер при перевыпуске серверного и при выпуске
клиентских сертов — `etcdnode`. Состояния и переходы —
[processes/f-api-tls.md](processes/f-api-tls.md); потребность сервиса —
[processes/e-services.md](processes/e-services.md).

## 2. Инварианты записи

- **Декларация** — замещается целиком: RMW по `mod_revision` (ключа нет —
  txn `version==0`), `created_unix` исходной декларации сохраняется при
  каждой замене. Проигранная гонка — transient 503; мутация адресуется
  клиентскому URL лидера etcd, клиент не знает лидера
  ([07-api.md](07-api.md) §2 «Декларация состава»). На
  бутстрапе seed пишет декларацию единожды — txn-гард `version==0`
  ([§5](#5-ветка-settings--конфигурация-контура)); существующая декларация
  seed-ом не перезаписывается.
- **Журнал** — journal-before-manipulations: запись фазы предшествует
  docker/member-мутации; takeover продолжает фазу по фактам, а не по журналу
  вслепую. Ключ журнала — БЕЗ суффикса кластера (домен один).
- **Состояния узла** — пишет только агент-лидер; переходы описаны в
  [processes/enums.md](processes/enums.md).
- **Реестр текущих выданных имён и порядок добавления** —
  `/etcd/nodes/used/<name>` со значением `<n>` пишется однократной
  NotExists-записью до `member add`; `CreatedRevision` = `Kv.ModRevision` этой
  записи. `CleanupOrphanKeysAsync` (тик `managed.Count == config.Nodes`) и
  перебор (`keepTombstone:false`) удаляют `/etcd/nodes/<n>/{state,placed_on}`
  и `/etcd/nodes/used/<name>` для `<n>` без члена в member list и без
  **активных/запущенных** docker-объектов (Plain: running-контейнеры; Swarm:
  running-таски; stopped/exited и одни тома не защищают ключи); tombstone
  `REMOVING` (`keepTombstone:true`) сохраняет все три ключа до успешного нового
  члена. При отсутствии/невалидном installation ID `AddAsync` возвращает
  transient-ошибку тика до записи листов и `member add`, а `WriteMissingAsync`
  bootstrap не падает (fail-closed для добавления).
- **Единый лидер** — txn-захват `/etcd/leader` `version==0` под lease TTL
  15 с; под ним исполняются состав/надзор, сопровождение сервисов,
  сверка/выпуск сертов API и DR-слепки/обслуживание. Потеря lease прерывает
  все эти функции (cancellation-гвард), клэйм переходит ≤ TTL + тик
  скана. Второго лидер-клейма для бэкапов нет.
- **Серверный серт API** — писатель, заменяющий `cert_pem`/`key_pem` ключа
  `/workers/api_tls/etcdnode`, СОХРАНЯЕТ `client_ca_pem` и
  `client_ca_key_pem`. Поле `client_ca_key_pem` опционально: ключ без поля
  валиден, но выпуск клиентских и серверного сертов без него невозможен
  (лог, повтор).
- **Клиентские серты API** — пишет только лидер, идемпотентно и без внешней
  инициации; потребность задаёт декларация сервиса (`api-client=true`, §6),
  кроме безусловных `clients/etcdnode` и `clients/s3worker`, выпускаемых вне
  деклараций `/settings/services/**`
  ([processes/f-api-tls.md](processes/f-api-tls.md) §4).
- **Удаление декларации сервиса** — не удаляет ключ клиентского серта
  `/workers/api_tls/clients/<name>`.
- **Декларации сервисов** — пишет только seed на bootstrap; лидер их только
  читает; правка деклараций из UI в этот контракт не входит; единственное
  исключение для `ports/<i>/host` — §6 настоящего документа.
- **Креды etcd** — etcd-вызовы агентов — с кредами `root`, кроме
  maintenance status ([10-etcd-auth.md](10-etcd-auth.md) §2); пароль — только
  в памяти процесса ([10-etcd-auth.md](10-etcd-auth.md) §2).
- **Панель** — etcd не читает и не пишет: только через API
  ([09-api-sections.md](09-api-sections.md) §2).
- **Останов узла** — `POST /api/etcd/stop`
   ([07-api.md](07-api.md) §2); операция restart не существует
   ([06-node-supervision.md](06-node-supervision.md) §5).
- **Ветка `/workers/counts/<type>`** лежит вне `/settings/**` и `/etcd/**`;
  запись — RMW по `mod_revision` (ключа нет — txn `version==0`),
  проигранная гонка — transient 503; мутация адресуется клиентскому URL
  лидера etcd, клиент не знает лидера
  ([07-api.md](07-api.md) §2 «Декларация состава»); для `etcdnode`
  каноническое хранилище числа — `/etcd/config` (правило §6.2).
- **Серверный серт воркера** `/workers/api_tls/servers/<type>/<instance>`
  выпускается **по экземпляру** по параметрам §1: и панельный POST, и выдачу
  воркеру принимает обработчик любого живого агента EtcdNode, который сам
  адресует атомарную мутацию клиентскому URL лидера etcd
  ([07-api.md](07-api.md) §2 «Декларация состава»); `/etcd/leader` не гейт
  клиентских запросов ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §1).
  Два пути записи:
  (а) ключа нет — `txn version==0` (`NotExists`), не перезаписывая
  параллельный выпуск; (б) ключ существует, но серт `INVALID` — перевыпуск
  с условной заменой по `ModRevisionEqual(key, read.ModRevision)`, не трогая
  валидный параллельный выпуск. Выдача всегда идёт чтением из etcd с
  обязательной валидацией серта перед отдачей; при невозможности получить
  валидный серт — 503 (недоступность/ошибка etcd), невалидный серт не
  выдаётся; закрытый `client_ca_key_pem` не покидает EtcdNode, публичный
  `client_ca_pem` выдаётся по правилу §1.
- **Серт managed-узла `etcdnode`** — `/workers/api_tls/servers/etcdnode/<name>`
   (формат, писатель и параметры выпуска — §1) удаляется в тех же точках, что
   `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>`: A4 при
   `keepTombstone:false`, A6 и `CleanupOrphanKeysAsync`
   ([processes/a-membership.md](processes/a-membership.md) A4/A6). При tombstone
   `REMOVING` (`keepTombstone:true`) серт не удаляется: старый узел ещё работает
   до завершения полной замены. Валидный серт не переписывается, ошибка выпуска
   не меняет существующее значение; состояния и переходы —
   [processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md).
- **Домены воркера `/s3/clusters/` и `/s3worker/`** — доступны воркеру только
   через `/api/s3worker/*` для записи, чтения и **удаления** строго внутри этих
   доменов (точные префиксы, префикс, равный ключу, удаляет этот ключ; любой
   префикс вне доменов или без ведущего `/` отклоняется целиком — 400; ошибка
   etcd — 503; [07-api.md](07-api.md) §2,
   [09-api-sections.md](09-api-sections.md) §2). Отдельный процесс или
   перечисление состояний для удаления не вводится — stateless
   gateway-операция.
- **Координационные ключи `/workers/coordination/**`** пишут только
  API-обработчик heartbeat (тип `s3worker`) и процесс J (лидер EtcdNode, тип
  `etcdnode`, с `unix` = момент наблюдения lease-ключа и `updated_unix` =
  момент записи отметки, по [processes/j-worker-coordination.md](processes/j-worker-coordination.md) §1);
  ключи — обычные, без lease.
- **Спец-пара etcd-backup** — seed пишет только отсутствующие
  `/settings/s3worker/etcd-backup/**` (txn «ключа нет», без перезаписи).
- **Имя бакета S3Worker** — лидер EtcdNode пишет только отсутствующий
  `/settings/s3worker/bucket` = `etcd-<installationId>` при создании S3Worker
  (txn «ключа нет», без перезаписи; [11-workers.md](11-workers.md) §5).

## 3. Статус DR-выгрузки

- `state` — `OK` (объект последнего слепка подтверждённо лежит в S3 —
  покрытие достигнуто; durable-гарантий до mesh-репликации нет, объект
  лежит на одной машине — [02-snapshots.md](02-snapshots.md) §4) либо
  `FAILED` (объекта нет: put не подтверждён; сообщение — в `error`, поля
  последнего успеха сохраняются). Ретенция — обслуживание после покрытия:
  выполняется независимо от исхода записи статус-ключа, её сбой/пропуск
  `state` НЕ меняют и покрытие не отменяют ([02-snapshots.md](02-snapshots.md) §4).
- **Сбой записи статус-ключа** — не меняет вердикт выгрузки: при
  подтверждённом put выгрузка УСПЕШНА (объект в S3), `FAILED` не пишется,
  ключ остаётся прежним (устаревает), панель показывает прежний `OK`,
  автоматического алерта нет; цикл получает ОТДЕЛЬНЫЙ сигнал повтора
  обслуживания (не `Result.Failed`: успех выгрузки от отказа различим) и на
  следующем проходе повторяет put того же ключа и запись статуса
  ([02-snapshots.md](02-snapshots.md) §4).
- `last_uploaded_unix` — метка покрываемого слепка, взятая из ИМЕНИ
  единственного объекта (время снятия, не время заливки): инвариант
  отставания сравнивает её с новейшим локальным слепком узла. Фактическое
  время заливки не хранится нигде — механизмам не требуется.
- `last_object` — ключ единственного объекта слепка, реально лежащего в S3
  (формат ключа — [02-snapshots.md](02-snapshots.md) §4);
  `last_sha256` и `size_bytes` считаются из загруженного файла: sha256 —
  контрольная сумма байтов (та же, что в поле `-s` имени), `size_bytes` —
  длина файла; `last_sha256` — наблюдаемость (в решении о записи не
  участвует).
- `interval_min` — эффективный плановый интервал для панельного
  stale-алерта (порог — один интервал).
- Поле `enabled` НЕ пишется: выгрузка безусловна, «не настроено» отражает
  `FAILED` с маркером `etcd-backup-missing` ([02-snapshots.md](02-snapshots.md) §1).

## 4. Читаемые ключи чужих доменов

Агент читает (и никогда не пишет) `/s3/clusters/<C>/{config,endpoints,secrets}`
etcd-backup кластера: признак `etcd_backup=true`, адреса инстансов и креды
ключа `backups` — живой резолв цели на каждую попытку выгрузки
([02-snapshots.md](02-snapshots.md) §1). Ключ `backups` для etcd-backup
кластера содержит спец-ключ из env S3Worker.

## 5. Ветка `/settings/**` — конфигурация контура

Конфигурация контура хранится в etcd — единая точка правды. Значения —
строки, один параметр — один ключ. Читатели — агенты (managed/external:
конфигурация из etcd, env-фоллбек при отсутствии ключей —
[01-agent.md](01-agent.md) §3); писатель — seed как bootstrap-писатель
(см. ниже). `/settings/swarm/**` — задел на будущее (не реализуется).
Таблица этого раздела — конфигурация агента; отдельные ветки
`/settings/services/**` (§6) и `/settings/adminpanel/**` (§7) к env-фоллбеку
агента не относятся.

| Ключ | Формат | Значение по умолчанию | Читает |
|---|---|---|---|
| `/settings/mode` | строка: `docker` (единственное значение; таблица — [processes/enums.md](processes/enums.md)) | — | агент (docker-транспорт) |
| `/settings/docker/hosts/<i>/name` | строка — имя docker-хоста | — | агент |
| `/settings/docker/hosts/<i>/endpoint` | строка — endpoint Engine API (`tcp://host:2375`, `unix:///var/run/docker.sock`) | — | агент |
| `/settings/docker/network` | строка — имя единой сети контура | — | агент |
| `/settings/docker/image` | строка — образ узла | `datacluster/etcdnode:dev` | агент |
| `/settings/docker/tls/ca` | PEM | — | агент |
| `/settings/docker/tls/cert` | PEM | — | агент |
| `/settings/docker/tls/key` | PEM | — | агент |
| `/settings/docker/ssh/key` | PEM | — | агент |
| `/settings/docker/ssh/fingerprint` | строка `sha256:<hex>` | — | агент |
| `/settings/etcdnode/thresholds/nodeBootSec` | целое | 100 | агент |
| `/settings/etcdnode/thresholds/nodeDeadSec` | целое | 300 | агент |
| `/settings/etcdnode/thresholds/healthIntervalSec` | целое | 15 | агент |
| `/settings/etcdnode/loops/scanIntervalSec` | целое | 5 | агент |
| `/settings/etcdnode/loops/keepaliveSec` | целое | 5 | агент |
| `/settings/etcdnode/loops/watchdog/enabled` | `true`\|`false` | `true` | агент |
| `/settings/etcdnode/loops/watchdog/multiplier` | целое | 2 | агент |
| `/settings/etcdnode/loops/watchdog/checkIntervalSec` | целое | 15 | агент |
| `/settings/etcdnode/installationId` | строка `[0-9a-f]{4}` (4 строчных hex, 16 бит, один на кластер) | — | агент (через поллинг `/settings/**`) |
| `/settings/etcdnode/snapshots/intervalMin` | целое | 60 | агент |
| `/settings/etcdnode/snapshots/minIntervalSec` | целое | 5 | агент |
| `/settings/etcdnode/snapshots/retryIntervalSec` | целое | 300 | агент |
| `/settings/etcdnode/snapshots/timeoutSec` | целое | 30 | агент |
| `/settings/etcdnode/snapshots/retentionFiles` | целое | 3 | агент |
| `/settings/etcdnode/snapshots/retentionObjects` | целое | 3 | агент |
| `/settings/etcdnode/snapshots/maintenanceIntervalMin` | целое | 60 | агент |
| `/settings/etcdnode/s3/caPem` | PEM (опциональный: ключа нет = «CA не задан», дефолта нет) | — | агент (доверие CA https-цели S3-слепков, [02-snapshots.md](02-snapshots.md) §1) |
| `/settings/etcdnode/workers/activeSec` | целое | 30 | агент (порог статуса `ACTIVE` воркеров, [processes/enums.md](processes/enums.md) §10) |
| `/settings/etcdnode/workers/unreachableSec` | целое | 90 | агент (порог статуса `UNREACHABLE` воркеров, [processes/enums.md](processes/enums.md) §10) |

Значение по умолчанию в таблице — дефолт канона
([01-agent.md](01-agent.md) §3): при отсутствии ключа агент берёт значение
из env-фоллбека, у env в свою очередь те же дефолты. Неизвестные ключи
префикса `/settings/` — не ошибка (толерантный парсинг, агент игнорирует).

### Инварианты записи и live-обновления

- **Seed — единственный bootstrap-писатель** ([processes/g-etcd-auth.md](processes/g-etcd-auth.md)
  §4, [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md) §0): member-list check
  ДО любых записей и ДО auth — auth включается ДО bootstrap-записей
  ([10-etcd-auth.md](10-etcd-auth.md) §4); если seed в member list не один —
  штатная остановка, ничего не пишется; если один — txn-записи ТОЛЬКО
   отсутствующих ключей (`/settings/**`, включая генерируемую seed-пару
   `/settings/s3worker/etcd-backup/{accesskey,secretkey}` —
   [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md) §0,
   `/workers/api_tls/etcdnode`, `/workers/api_tls/clients/etcdnode`,
   `/etcd/config`). Существующие ключи не
  перезаписываются — повторный seed НЕ затирает ручные/продовые настройки.
  Частичный успех допустим: каждый ключ — независимое txn-условие
  отсутствия. `/etcd/config` — txn-гард `version==0` (единственная запись
  декларации, см. §2).
- **Маршрутизация клиентских мутаций**: обработчик любого живого агента
  принимает клиентскую мутацию, сам резолвит клиентский URL лидера etcd и
  адресует ему условный txn (`NotExists` / `ModRevisionEqual` / `version==0`);
  чтения — к локальному etcd; лидер не определён/недоступен — transient 503
  ([07-api.md](07-api.md) §2 «Декларация состава»). Клиент не знает лидера
  etcd, не читает `/etcd/leader` и не ретраит по 503 «не-лидер».
- **Fail-fast инварианты конфигурации применяются и к значениям из etcd**:
  пороги (`NodeBootSec` ≤ 100 и > 0; `NodeDeadSec` > 0;
   `HealthIntervalSec` > 0), параметры слепков (`RetentionFiles` ≥ 3 и
   ≤ `RetentionObjects`; `RetentionObjects` ≥ 1; остальные > 0), watchdog-
   гард (`scan/keepalive` < `multiplier × check` — [01-agent.md](01-agent.md) §3).
   Пороги живости воркеров: `0 < activeSec < unreachableSec`
   ([processes/enums.md](processes/enums.md) §10).
   Невалидный набор не применяется: прежние значения сохраняются, факт
   отказа — в лог агента.
- **Live-обновление принимается атомарно**: агент читает весь префикс
  `/settings/`, валидирует набор (инварианты выше) и только затем
  применяет ([01-agent.md](01-agent.md) §3).
- **Installation ID** — генерируется seed-контейнером при старте из 2 байт
  CSPRNG и пишется транзакцией `NotExists`; повторный seed с сохранёнными
  данными не перезаписывает существующий ключ, а перенимает его значение;
  env-фоллбека для installation ID НЕТ. Невалидное значение не применяется
  fail-closed для добавления (`AddAsync`), не валидируется как ошибка
  bootstrap (`WriteMissingAsync` остаётся идемпотентным); восстановление
  уже записанного невалидного значения — явная правка ключа оператором на
  корректные 4 hex. Чужой `<i>` в peer-URL классифицируется как `external`.

## 6. Ветка `/settings/services/**` — декларация управляемых сервисов

Декларации описывают контейнеры-сервисы, которые лидер EtcdNode обеспечивает
наряду с managed-узлами. Область ветки ограничена сервисами, НЕ переведёнными
на воркеров (сегодня — `adminpanel`, §6.1): декларации `etcdnode` и `s3worker`
здесь не создаются и этим механизмом не сопровождаются (детали —
[11-workers.md](11-workers.md) §1, [processes/e-services.md](processes/e-services.md) §1).
Значения — строки, один параметр — один ключ.

| Ключ | Формат / дефолт | Назначение |
|---|---|---|
| `/settings/services/<name>/image` | строка, обязателен | образ контейнера |
| `/settings/services/<name>/count` | целое, дефолт 1; сейчас допустимо только 1 | число контейнеров; runtime-имя контейнера — `<name>-<i>` ([processes/e-services.md](processes/e-services.md) §3 и §6.1 настоящего документа) |
| `/settings/services/<name>/ports/<i>/container` | целое 1..65535 | порт в контейнере |
| `/settings/services/<name>/ports/<i>/host` | целое 1..65535, опционально | host-порт публикации; bind `0.0.0.0`; при отсутствии Docker выделяет динамически, лидер один раз фиксирует фактический порт — [processes/l-dynamic-host-port.md](processes/l-dynamic-host-port.md) |
| `/settings/services/<name>/env/<KEY>` | строка; массивы — `KEY__0`, `KEY__1`, … | env контейнера |
| `/settings/services/<name>/api-client` | `true`\|`false`, дефолт `false` | сервису нужен клиентский серт API агентов |

Имя `<name>` — `^[a-z0-9][a-z0-9-]{0,62}$`. Зарезервированы `etcd-seed`,
префикс `etcd-node-`, `startup-panel`, `datacluster-startup-panel`: декларация с
таким именем не применяется (лог), остальные сервисы обрабатываются.
Невалидный параметр делает невалидной только свою декларацию (лог); прочие
сервисы обрабатываются. Удаление декларации не удаляет контейнер.
Сеть — общая `/settings/docker/network`; тома не поддерживаются.

Писатель — seed на bootstrap (txn «ключа нет», как весь `/settings/**` §5);
существующие ключи не перезаписываются. Единственное исключение к правилу
«писатель /settings/** — seed»: write-once запись `ports/<i>/host` лидером
EtcdNode транзакцией `NotExists` (существующий ключ не перезаписывается;
состояния и переходы — [processes/l-dynamic-host-port.md](processes/l-dynamic-host-port.md)).
Единственный читатель — лидер EtcdNode; панель etcd не читает: проверка
сертов — через API/env (этап 2). Состояния и переходы —
[processes/e-services.md](processes/e-services.md).

### 6.1. Декларация `adminpanel` (seed)

На bootstrap seed пишет ровно 5 ключей декларации (без предсказуемых имён
managed-узлов; ссылка на [07-api.md](07-api.md) §3 /
[09-api-sections.md](09-api-sections.md) §3):

| Ключ | Значение |
|---|---|
| `/settings/services/adminpanel/image` | `datacluster/adminpanel:dev` |
| `/settings/services/adminpanel/count` | `1` |
| `/settings/services/adminpanel/ports/0/container` | `8080` |
| `/settings/services/adminpanel/ports/0/host` | `7080` |
| `/settings/services/adminpanel/api-client` | `true` |

Подстановка тега при работе харнесса из ветки —
[processes/m-branch-image-tag.md](processes/m-branch-image-tag.md).

Runtime-имя контейнера, hostname и network-alias сервиса — `adminpanel-<i>`,
где `<i>` — `/settings/etcdnode/installationId`
([processes/e-services.md](processes/e-services.md) §3);
ключи декларации и тип сервиса остаются `adminpanel`. До записи
`ADMINPANEL_API__ENDPOINTS__0..N` лидер не создаёт контейнер `adminpanel-<i>`
([processes/e-services.md](processes/e-services.md) §3).

Декларация «managed-узлы + seed» не меняется: при выполнении условия вывода
([processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md) §1), **до**
`TRANSFERRING_LEADER`/`REMOVING_SELF`, seed записывает txn `NotExists` (без
перезаписи) `/settings/services/adminpanel/env/ADMINPANEL_API__ENDPOINTS__0..N`:
`0..N-1` — `https://<managedName>:8080` (managed-имена в порядке возрастания
`CreatedRevision` из `/etcd/nodes/used/`), `...__N` —
`https://etcd-seed:8080`. Источник имён — `used` и member list, прочитанные
тем же тиком. Первое применение env — при создании контейнера после появления
ключей (`ABSENT` → `CreateStart`, [processes/e-services.md](processes/e-services.md)
§3–§4); последующее изменение — по правилу `DRIFTED` (§5).

## 6.2. Ветка `/workers/counts/<type>` — желаемое число воркеров

- Формат ключа, писатель и читатели — §1; инвариант записи — §2. Ветка лежит
  вне `/settings/**` и `/etcd/**`; `<type>` — зарегистрированный тип воркера
  ([processes/enums.md](processes/enums.md) §9).
- Для `etcdnode` каноническое хранилище числа — `/etcd/config`: операция
  `PUT /api/admin-panel/workers/etcdnode/count` выполняет RMW по `/etcd/config`
  с сохранением `created_unix` и гвардом кворума `0..7` /
  `external + N ≥ 3` ([07-api.md](07-api.md) §2 «Декларация состава»);
  отдельный ключ `/workers/counts/etcdnode` не пишется.
- Реестр типов и общий интерфейс имплементеров — [11-workers.md](11-workers.md);
  переходы выравнивания — [processes/i-worker-reconcile.md](processes/i-worker-reconcile.md).

## 7. Ветка `/settings/adminpanel/**` — настройки админ-панели

| Ключ | Формат | Пишет | Читает |
|---|---|---|---|
| `/settings/adminpanel/auth/passwordHash` | `$sha256$<hex>`, где `hex = SHA-256(UTF8(пароль + имя сети из /settings/docker/network))` | seed (bootstrap) | API-обработчик `admin-panel` (`keys`); лидер EtcdNode (процесс e-services — чтение для инжекта env, [processes/e-services.md](processes/e-services.md) §3) |
| `/settings/adminpanel/tls/cert` | PEM самоподписанного серта панели | seed (bootstrap) | API-обработчик `admin-panel` (`keys`); лидер EtcdNode (процесс e-services — чтение для инжекта env, [processes/e-services.md](processes/e-services.md) §3) |
| `/settings/adminpanel/tls/key` | PEM ключа (PKCS#8) | seed (bootstrap) | API-обработчик `admin-panel` (`keys`); лидер EtcdNode (процесс e-services — чтение для инжекта env, [processes/e-services.md](processes/e-services.md) §3) |

Форматы ключей не меняются; меняются только читатели и способ доставки:
значения доставляются панели через env контейнера при создании/пересоздании
контейнера сервиса `adminpanel` лидером EtcdNode (процесс e-services читает
эти ключи из etcd через аутентифицированный gateway и инжектирует env;
имена и правило сверки — [processes/e-services.md](processes/e-services.md)
§3, §5; имена env панели — канон
`arch/adminpanel/01-architecture.md` §8 (приняты по конвенции
`AdminPanelEnvironmentSource`: `ADMINPANEL_<NAME__...>` →
`AdminPanel:<Name>:...`); при отсутствии/битом ключе — лог
без значений, контейнер создаётся без этой переменной, повтор на следующем
тике).

Инварианты: seed пишет только отсутствующие ключи; открытый пароль в etcd
не хранится; битый/отсутствующий хэш или отсутствие имени сети — вход панели
fail-closed; панель эти ключи не пишет. Генерация серта панели и формат ZIP —
[../startup-panel/04-tls-zip.md](../startup-panel/04-tls-zip.md); имя сети —
§5 этого документа. Остальные документы ссылаются на §7 и не повторяют
формулу хэша.
