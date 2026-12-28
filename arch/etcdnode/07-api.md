# EtcdNode: внешний HTTP API

Уровень 3. Функция «внешний интерфейс»: секции API, приём декларации состава,
останов контейнера узла, серверный серт и дискавери. Ключи домена —
[00-etcd-contract.md](00-etcd-contract.md); модель агента —
[01-agent.md](01-agent.md); секции и авторизация —
[09-api-sections.md](09-api-sections.md); аутентификация etcd —
[10-etcd-auth.md](10-etcd-auth.md); процессы —
[processes/g-etcd-auth.md](processes/g-etcd-auth.md),
[processes/h-node-stop.md](processes/h-node-stop.md),
[processes/i-worker-reconcile.md](processes/i-worker-reconcile.md),
[processes/j-worker-coordination.md](processes/j-worker-coordination.md),
[processes/k-worker-server-cert.md](processes/k-worker-server-cert.md),
[processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md).

## 1. Грань и аутентификация

Та же mTLS-грань, что `/healthz` и `/metrics` (порт `:8080`): клиентский
сертификат на TLS-хендшейке опционален, но для префикса `/api` (кроме
discovery) обязателен — клиент аутентифицируется клиентским сертом; CN
определяет секцию ([09-api-sections.md](09-api-sections.md) §2). Открыты:
`GET /healthz`, `GET /metrics`,
`GET /api/discovery/nodes`; остальные `/api/*` — закрытые: запрос в
`/api` без валидного серта — 401. `/healthz` и `/metrics` — открытая грань
доверенной docker-сети (паттерн Patroni REST; скрейп метрик — `https` +
`ca_file`).

Грань поднимает **каждый агент** в каждом контейнере `etcdNode` (managed,
seed, external) на `:8080`; URL — `https://<имя узла>:8080`
(`https://<name>:8080`, `https://etcd-seed:8080`, стенд —
`https://etcd1:8080` и т. д.).

Для managed-узла до переключения на постоянный серт из локального etcd
мTLS-грань работает на временном серте из env
([00-etcd-contract.md](00-etcd-contract.md) §1): на нём принимаются клиентские
сертификаты с тем же корневым CA, но из запросов, доступных по клиентскому
сертификату, работает ИСКЛЮЧИТЕЛЬНО `POST /api/etcd/password`; остальные
запросы по клиентскому сертификату отвергаются с HTTP 403
([10-etcd-auth.md](10-etcd-auth.md) §5, [01-agent.md](01-agent.md) §4).
Ограничение временного серта не распространяется
на открытые грани без клиентского серта (`GET /healthz`, `GET /metrics`,
`GET /api/discovery/nodes`): `/healthz` — проверка готовности узла принимать
запросы с новым сертом ([01-agent.md](01-agent.md) §4).

## 2. Эндпоинты

Общие коды: 401/403 применяются до обработчика для всех закрытых строк
([09-api-sections.md](09-api-sections.md) §6); 503 — etcd недоступен или
агент не аутентифицирован в etcd (для операций, обращающихся к etcd;
`POST /api/etcd/stop` и `POST /api/etcd/password` к etcd не обращаются и
503 не отдают — [processes/h-node-stop.md](processes/h-node-stop.md) §1, §4,
[10-etcd-auth.md](10-etcd-auth.md) §5).

| Метод+путь | Тело/ответ | Коды |
|---|---|---|
| `GET /healthz` | health-секции агента | 200 |
| `GET /metrics` | Prometheus | 200 |
| `GET /api/discovery/nodes` | массив живых EtcdNode | 200, 503 |
| `GET /api/etcd/config` | эффективный конфиг (подраздел «Эффективный конфиг») | 200 |
| `PUT /api/etcd/config` | `{"nodes":N}` (подраздел «Декларация состава») | 200, 400, 409, 503 |
| `POST /api/etcd/stop` | пусто; 202 до останова | 202 |
| `POST /api/etcd/password` | `{"password":"<строка>"}` | 200, 400, 409 |
| `GET /api/admin-panel/config` | эффективный конфиг (подраздел «Эффективный конфиг») | 200 |
| `PUT /api/admin-panel/config` | `{"nodes":N}` (подраздел «Декларация состава») | 200, 400, 409, 503 |
| `POST /api/admin-panel/keys` | `{"prefixes":[...]}` → `{"items":[...]}` | 200, 400, 503 |
| `GET /api/admin-panel/cluster/members` | члены etcd | 200, 503 |
| `GET /api/admin-panel/cluster/alarms` | тревоги etcd | 200, 503 |
| `GET /api/admin-panel/cluster/maintenance` | статус обслуживания | 200, 503 |
| `PUT /api/admin-panel/workers/{type}/count` | `{"count":N}` → `{"type":"<type>","count":N}` | 200, 400, 404, 409, 503 |
| `GET /api/admin-panel/workers/{type}` | `{"items":[{"instance":"<id>","address":"<url>","status":"<status>","leader":<bool>,"last_seen_unix":<int>}]}` | 200, 404, 503 |
| `POST /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>}]}`; для `type=etcdnode` — 404 от маршрутизации без гейта лидерства, серты managed-узлов выпускает только процесс [L](processes/l-etcdnode-server-cert.md) | 200, 404, 503 (для `etcdnode` — только 404) |
| `GET /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>?}]}`; для `type=etcdnode` — 404 от маршрутизации без гейта лидерства, серты managed-узлов выпускает только процесс [L](processes/l-etcdnode-server-cert.md) | 200, 404, 503 (для `etcdnode` — только 404) |
| `POST /api/s3worker/settings` | `{"items":[{"key":"<ключ>","value_b64":"<base64>"}]}` → `{"written":<int>}` | 200, 400, 503 |
| `POST /api/s3worker/settings/read` | `{"prefixes":["<префикс>",…]}` → `{"items":[{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}]}` | 200, 400, 503 |
| `POST /api/s3worker/settings/delete` | `{"prefixes":["<префикс>",…]}` → `{"deleted":<int>}` | 200, 400, 503 |
| `POST /api/s3worker/heartbeat` | `{"instance":"<id>","address":"<url>","leader_claim":<bool>,"unix":<int>}` → `{"accepted":<bool>}` | 200, 400, 503 |
| `POST /api/s3worker/server-cert` | `{"instance":"<id>"}` → `{"cert_pem":"<PEM>","key_pem":"<PEM>","ca_pem":"<PEM>","updated_unix":<int>}` | 200, 400, 503 |

Прежние маршруты операции рестарта и публичного чтения конфига удалены без
замены: с валидным клиентским сертом обращения к ним получают 404 (без
серта — 401, [09-api-sections.md](09-api-sections.md) §1, §6). Замена
операции рестарта — `POST /api/etcd/stop` плюс подъём владельцем
([06-node-supervision.md](06-node-supervision.md) §5,
[processes/h-node-stop.md](processes/h-node-stop.md)).

### Эффективный конфиг

Тело ответа `GET /api/etcd/config` и `GET /api/admin-panel/config` — одно
и то же: объект с полем `source` — `etcd` (значения из `/settings/**`) либо
`env-fallback` (ключей нет — env контейнера; контракт —
[00-etcd-contract.md](00-etcd-contract.md) §5) + группы camelCase —
`thresholds{nodeBootSec,nodeDeadSec,healthIntervalSec}`,
`loops{scanIntervalSec,keepaliveSec,watchdog{...}}`,
`nodeSnapshot{intervalMin,minIntervalSec,maintenanceIntervalMin,retentionFiles,retentionObjects,retryIntervalSec,timeoutSec}`
(параметры агента EtcdNode из `/settings/**` —
[01-agent.md](01-agent.md) §3), `docker{mode,network,images{etcdNode}}`.
Наружу НЕ выходят: `Api`/TLS, `Docker.Tls`/`Ssh`, S3 CA-бандл.
Пороги/циклы/слепки применяются на лету (поллинг `/settings/**`,
[01-agent.md](01-agent.md) §3); применение нового серверного серта —
`POST /api/etcd/stop` и подъём владельцем (§3).

### Декларация состава

**Маршрутизация клиентских мутаций** (якорь правила): любую из пяти
клиентских мутаций — `PUT /api/etcd/config`, `PUT /api/admin-panel/config`,
`PUT /api/admin-panel/workers/{type}/count`,
`POST /api/admin-panel/workers/{type}/server-cert`,
`POST /api/s3worker/server-cert` — принимает обработчик ЛЮБОГО живого агента
EtcdNode; агент сам определяет клиентский URL лидера etcd
(`/v3/maintenance/status` → `LeaderMemberId` → member list → `ClientUrls[0]`,
[00-etcd-contract.md](00-etcd-contract.md) §2) и адресует ему условную
мутацию (txn `NotExists` / `ModRevisionEqual` / `version==0`); чтения — к
локальному etcd; лидер не определён/недоступен — transient 503 без fallback
на localhost. Клиент (AdminPanel, S3Worker) не знает, кто лидер etcd и кто
держит `/etcd/leader`: не читает `/etcd/leader`, не получает 503 по признаку
«не-лидер» и не повторяет по 503 «не-лидер». `/etcd/leader` остаётся
внутренним клеймом лидерских циклов EtcdNode, но не гейтом клиентских
запросов. Обычные KV-записи (`POST /api/s3worker/settings`,
`POST /api/s3worker/settings/delete`, `POST /api/s3worker/heartbeat`) идут на
локальный etcd без `/etcd/leader`-гейта.

Тело `PUT /api/etcd/config` и `PUT /api/admin-panel/config` —
`{"nodes":N}`: put `/etcd/config` (замещение целиком; 0 — managed-узлов нет,
только наблюдение). Валидация `N` — целое 0..7; гвард кворума — итоговое
число членов (external + N) ≥ 3; понижение N запускает rolling-вывод
managed-узлов (по одному за тик, [05-membership.md](05-membership.md) §3).
Протокол записи: RMW по `mod_revision` (ключа нет — txn `version==0`),
`created_unix` исходной декларации сохраняется; проигранная гонка — transient
503 ([00-etcd-contract.md](00-etcd-contract.md) §2). Запись
   декларации выполняет API-обработчик любого живого агента; сама мутация
   (txn) адресуется клиентскому URL лидера etcd напрямую, чтения — к
   локальному etcd; лидер не определён/недоступен — 503 (без fallback на
   localhost). Панель ходит только в свою секцию `/api/admin-panel/*`;
   `/api/etcd/*` — секция EtcdNode ([09-api-sections.md](09-api-sections.md) §2).

   При доводке недобора лидер добавляет learner через `member add` с полем
   `name` = `<name>` и peer-URL `http://<name>:2380` (формат —
   [04-placement.md](04-placement.md) §2.1); до создания контейнера нового
   члена в точке A5 лидер выпускает ключ
   `/workers/api_tls/servers/etcdnode/<name>` процессом
   [L](processes/l-etcdnode-server-cert.md)
   ([processes/a-membership.md](processes/a-membership.md) A5), общий серт
   `/workers/api_tls/etcdnode` при этом не перевыпускается
   ([processes/f-api-tls.md](processes/f-api-tls.md) §3).

### Тела операций

- `POST /api/etcd/password`: пароль не логируется, не возвращается и не
  пишется на диск; повтор с тем же паролем — 200; другой пароль при уже
  установленном — 409 без изменения; пустая строка — 400 (контракт —
  [10-etcd-auth.md](10-etcd-auth.md) §5).
- `POST /api/etcd/stop`: тело не читается; 202 отдаётся до останова;
  повторный вызов на останавливаемом/остановленном контейнере — 202
  (идемпотентно); 409 не используется: операция разрешена всем ролям
  ([processes/h-node-stop.md](processes/h-node-stop.md) §4).
- `POST /api/admin-panel/keys`: тело —
  `{"prefixes":["/etcd/config","/etcd/nodes/","/etcd/snapshots","/settings/services/","/settings/adminpanel/","/settings/docker/network","/workers/api_tls/"]}`;
  `prefixes` — непустой массив непустых строк, каждая начинается с `/`
  (отсутствующее поле, `null`, пустой массив, пустая строка, `null`- или
  нестроковый элемент, префикс без ведущего `/` — 400). Запрошенные
  префиксы фильтруются по списку разрешённых: на этапе 1 разрешены все
  ключи (любой валидный префикс с ведущим `/`; сужение — roadmap `t06`);
  неразрешённые префиксы не читаются и в ответ не попадают. Каждый
  разрешённый префикс читается из локального etcd агента
  (`http://localhost:2379`) через gateway агента с его кредами; ошибка
  любого чтения — 503. Ответ — `{"items":[…]}`, элементы — по всем
  прочитанным ключам, ключи при пересечении префиксов не дублируются,
  порядок — по ключу (`Ordinal`). Элемент —
  `{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}`
  (`value_b64` — base64 UTF-8 байтов значения после redaction;
  `mod_revision` и `version` — из KV etcd) либо
  `{"key":"<ключ>","error":"<причина>"}` (без `value_b64`,
  `mod_revision`, `version`) для значения, которое обязательно надо
  редактировать, но которое не является JSON-объектом (redaction —
  [09-api-sections.md](09-api-sections.md) §5). Несекретные значения
  возвращаются как есть (в том числе невалидный JSON — raw base64).
  Пустой результат — 200 и `{"items":[]}`.
- `GET /api/admin-panel/cluster/members`:
  `{"members":[{"id":"<hex>","name":"<имя>","peer_urls":["..."],"client_urls":["..."],"is_learner":<bool>}]}`;
  `id` — шестнадцатеричная запись ID члена в нижнем регистре без ведущих
  нулей; отсутствующее `name` — `""`; массивы URL — как в member list;
  порядок элементов — по числовому `id` по возрастанию; чтение — из
  локального etcd агента через gateway агента, ошибка чтения — 503.
- `GET /api/admin-panel/cluster/alarms`:
  `{"alarms":[{"member_id":"<hex>","alarm":"NONE|NOSPACE|CORRUPT"}]}`;
  `member_id` — тот же hex-формат; `alarm` — имя типа тревоги etcd;
  порядок — по `member_id` по возрастанию, затем по типу тревоги
  (`NONE`, `NOSPACE`, `CORRUPT`); чтение — локальный etcd через gateway,
  ошибка — 503; пустой список — 200 и `{"alarms":[]}`.
- `GET /api/admin-panel/cluster/maintenance`:
  `{"members":[{"id":"<hex>","endpoint":"http://<имя>:2379","reachable":<bool>,"version":"<версия>","db_size":<int>,"leader":<bool>,"raft_term":<int>,"errors":["..."]}]}`;
  список членов читается из локального etcd агента; члены — по `id` по
  возрастанию; `endpoint` — `http://<имя>:2379` по `name` члена; статус
  каждого члена запрашивается через gateway агента (`maintenance/status`
  без аутентификации — [10-etcd-auth.md](10-etcd-auth.md) §2).
  `reachable=true` — статус получен: `version` — `version` статуса (при
  отсутствии `""`), `db_size` — `dbSize` (при отсутствии `0`), `leader`
  — `LeaderMemberId == id` члена, `raft_term` — `raftTerm` (при
  отсутствии `0`), `errors` — `[]`. `reachable=false` — статус не
  получен: `version=""`, `db_size=0`, `leader=false`, `raft_term=0`,
  `errors` — одна строка с сообщением ошибки. Член с пустым/отсутствующим
  `name`: `endpoint=""`, статус не запрашивается, `reachable=false`,
  `version=""`, `db_size=0`, `leader=false`, `raft_term=0`,
  `errors=["member name is empty"]`. Ошибка чтения списка членов — 503;
   отказ статуса отдельного члена — не 503, а `reachable=false` в ответе
   200.
- `PUT /api/admin-panel/workers/{type}/count`: тело `{"count":N}`, `N` —
  целое `≥ 0`; ответ `{"type":"<type>","count":N}`; 400 — невалидное тело,
  отрицательное или дробное `N`; 404 — неизвестный тип
  ([processes/enums.md](processes/enums.md) §9); 409 — нарушение гварда
  кворума `0..7` / `external + N ≥ 3` при `type=etcdnode` (по правилу
  «Декларация состава» §2); запись — RMW по `mod_revision` (ключа нет — txn
   `version==0`), адресуется клиентскому URL лидера etcd напрямую по правилу
   «Декларация состава» §2, проигранная гонка — transient 503; для
   `etcdnode` — RMW по `/etcd/config` с сохранением `created_unix` и тем же
  гвардом кворума ([00-etcd-contract.md](00-etcd-contract.md) §6.2).
- `GET /api/admin-panel/workers/{type}`: ответ
  `{"items":[{"instance":"<id>","address":"<url>","status":"<status>","leader":<bool>,"last_seen_unix":<int>}]}`;
  сортировка по `instance` (`Ordinal`); пустой список — 200 `{"items":[]}`;
  404 — неизвестный тип; 503 — etcd недоступен; `status` и `leader` — по
  [12-worker-coordination.md](12-worker-coordination.md) §2–§3, `address` =
  поле `address` отметки, `last_seen_unix` = поле `unix` отметки
  ([processes/j-worker-coordination.md](processes/j-worker-coordination.md) §3).
- `POST /api/admin-panel/workers/{type}/server-cert`: ответ
   `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>}]}`;
   404 — неизвестный тип; 503 — нет `client_ca_key_pem`, нет docker-факта
   атрибутированных контейнеров, лидер etcd не определён/недоступен, ошибка
   etcd. Перебирает ВСЕ
   атрибутированные контейнеры типа и идемпотентно выпускает серт только тем,
   у кого нет `VALID` (по экземпляру `(type, instance)`, CN/SAN — DNS-имя
   именно этого контейнера); `generated` сверху — был ли хотя бы один выпуск,
   в `items` — был ли выпуск для этого контейнера; `items` сортируются по
   `instance` (`Ordinal`); закрытый ключ не отдаётся
   ([09-api-sections.md](09-api-sections.md) §5;
   [processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §1–§3).
   Запрос принимает обработчик любого живого агента EtcdNode; агент сам
   резолвит клиентский URL лидера etcd и адресует ему условную мутацию
   (txn `NotExists` / `ModRevisionEqual`) по правилу «Декларация состава»
   настоящего §2, не требуя клейма `/etcd/leader`. Клиент не знает лидера etcd,
   не читает `/etcd/leader` и не получает 503 по признаку «не-лидер».
- `GET /api/admin-panel/workers/{type}/server-cert`: ответ
  `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>?}]}`;
  `generated` сверху — все ли контейнеры обеспечены валидным сертом (`true`
  при пустом `items`), `updated_unix` в элементе отсутствует при
  `generated=false`; `items` сортируются по `instance` (`Ordinal`); 404 —
  неизвестный тип; 503 — нет docker-факта атрибутированных контейнеров или
  ошибка etcd; закрытый ключ не отдаётся
  ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §2).
- Для `type=etcdnode` `POST`/`GET /api/admin-panel/workers/etcdnode/server-cert`
  возвращают 404 для обоих методов: серт на тип для `etcdnode` не выпускается,
  маршрут/обработчик для этого типа не регистрируется
  ([processes/enums.md](processes/enums.md) §13,
   [processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §1–§2),
   поэтому 404 отдаётся от маршрутизации, без проверки лидерства агента (не
   503 при отсутствии `/etcd/leader`); серты managed-узлов выпускает только автоматически
   процесс [L](processes/l-etcdnode-server-cert.md), без инициации панелью.
  `GET /api/admin-panel/workers/etcdnode` (координация) и
  `PUT /api/admin-panel/workers/etcdnode/count` (отображение на `/etcd/config`)
  сохраняются без изменений ([processes/enums.md](processes/enums.md) §9,
  [00-etcd-contract.md](00-etcd-contract.md) §6.2).
- `POST /api/s3worker/settings`: тело
  `{"items":[{"key":"<ключ>","value_b64":"<base64>"}]}`; непустой массив,
  каждый `key` с ведущим `/` в пределах `/s3/clusters/` или `/s3worker/`,
  `value_b64` — валидный base64; атомарная батч-запись одним txn через
  gateway агента с кредами `root` ([10-etcd-auth.md](10-etcd-auth.md) §2);
  любая невалидная запись (в т. ч. `/settings/**`, `/workers/**`, `/etcd/**`)
  отклоняет батч целиком — 400; ответ `{"written":<int>}`; ошибка etcd — 503;
  семантику значений определяет воркер, EtcdNode её не проверяет.
- `POST /api/s3worker/settings/read`: тело
  `{"prefixes":["<префикс>",…]}`; непустой массив непустых строк с ведущим
  `/` в пределах `/s3/clusters/` и `/s3worker/`, а также точный ключ
  `/settings/s3worker/bucket` (имя per-install бакета, записанное EtcdNode);
  `/settings/s3worker/etcd-backup/**` и прочие `/settings/**` чтению запрещены;
  ответ
  `{"items":[{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}]}`;
  порядок по ключу (`Ordinal`), пересечения не дублируются; пустой результат —
  200 `{"items":[]}`; невалидное тело/префикс — 400; ошибка etcd — 503.
- `POST /api/s3worker/settings/delete`: тело
  `{"prefixes":["<префикс>",…]}`; непустой массив непустых строк с ведущим
  `/` строго в пределах доменов `/s3/clusters/` и `/s3worker/`; удаление по
  точным префиксам (префикс, равный ключу, удаляет этот ключ); любая
  невалидная запись (в т. ч. пустой массив, пустая/нестроковая строка,
  префикс без ведущего `/` или вне доменов) отклоняет запрос целиком — 400;
  ответ `{"deleted":<int>}` — число удалённых ключей; удаление выполняется
  через gateway агента с кредами `root`
  ([10-etcd-auth.md](10-etcd-auth.md) §2); ошибка etcd — 503.
- `POST /api/s3worker/heartbeat`: тело
  `{"instance":"<id>","address":"<url>","leader_claim":<bool>,"unix":<int>}`;
  запись в `/workers/coordination/s3worker/heartbeats/<instance>`
  ([00-etcd-contract.md](00-etcd-contract.md) §1,
  [processes/j-worker-coordination.md](processes/j-worker-coordination.md) §2);
  ответ `{"accepted":<bool>}`; 400 — невалидное тело (пустой `instance`,
  не-https-URL без хоста, не-bool `leader_claim`, `unix ≤ 0`); 503 — ошибка
  etcd.
- `POST /api/s3worker/server-cert`: тело `{"instance":"<id>"}`; ответ
  `{"cert_pem":"<PEM>","key_pem":"<PEM>","ca_pem":"<PEM>","updated_unix":<int>}`
  серта **своего** контейнера по валидному клиентскому серту `s3worker`
  (`ca_pem` — публичный `client_ca_pem` ключа `/workers/api_tls/etcdnode`,
  выдаётся для доверия по правилу
  [00-etcd-contract.md](00-etcd-contract.md) §1). Если серта ещё нет,
  EtcdNode выпускает его сам и атомарно записывает в etcd по ключу
  `/workers/api_tls/servers/<type>/<instance>` с txn по отсутствию ключа
  (`NotExists`), если существующий серт `INVALID` — перевыпускает с условной
  заменой по `ModRevisionEqual(key, read.ModRevision)`, не перезаписывая
  валидный параллельный выпуск; после чего отдаёт сертификат,
  **прочитанный из etcd и провалидированный** (при невозможности получить
  валидный серт — 503, невалидный серт не выдаётся). Запрос принимает
   обработчик любого живого агента EtcdNode, сам адресующий мутацию
   клиентскому URL лидера etcd по правилу «Декларация состава» настоящего §2;
   400 — невалидное тело; 503 — недоступность/ошибка etcd (в т. ч. нет
   `client_ca_key_pem` в etcd, лидер etcd не определён/недоступен), воркер
   повторяет при transient-отказе, но не по признаку «не-лидер» (коды 404 и
   409 не используются); полный автомат —
  [processes/k-worker-server-cert.md](processes/k-worker-server-cert.md).

## 3. Серверный серт, клиентские серты и дискавери

**Серверный серт API** — выбор источника по роли
([processes/enums.md](processes/enums.md) §5,
[processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md) §3,
[01-agent.md](01-agent.md) §4):

| Роль | Источник серверного серта |
|---|---|
| `managed` | постоянный серт — только `/workers/api_tls/servers/etcdnode/<ETCDNODE_NODE_NAME>` из локального etcd, без фоллбэка на общий серт `/workers/api_tls/etcdnode` и без env-фоллбэка ([00-etcd-contract.md](00-etcd-contract.md) §1, [processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md) §3); до переключения на него — временный серт из env (§1) |
| `seed` / `external` | `/workers/api_tls/etcdnode` (как сейчас) |

Серверный серт выбирается на каждом новом соединении: после чтения постоянного
серта managed-узла из локального etcd он подставляется для новых соединений
вместо временного env-серта, без перезапуска сервера и агента; env-серт
забывается. Пока подставляется временный env-серт, действует 403-гейт §1;
после подстановки постоянного серта гейт снимается и все запросы обслуживаются
постоянным сертом ([01-agent.md](01-agent.md) §4).

Общий `client_ca_pem` ключа `/workers/api_tls/etcdnode` остаётся источником
доверия клиентов для всех ролей; env-секреты
`ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA}` — бутстрап-фоллбэк при отсутствии
ключа/поля для `seed`/`external` и для CA доверия ([01-agent.md](01-agent.md) §4).
Канон ключа и SAN-наборов — [00-etcd-contract.md](00-etcd-contract.md) §1;
общий серт пишут seed на бутстрапе и лидер EtcdNode при перевыпуске по
[processes/f-api-tls.md](processes/f-api-tls.md) §2–§3, серт managed-узла —
только лидер EtcdNode под `/etcd/leader`
([processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md) §1).
Серт — материал входящей грани: исходящие коммуникации агента (etcd, docker,
S3) его не используют. Отпечаток постоянного серта публикуется в
`/etcd/api/<id>` → `GET /api/discovery/nodes` только после переключения на него
([01-agent.md](01-agent.md) §4; раздел «Дискавери»).
Применение нового серверного серта — `POST /api/etcd/stop` и дальнейшая
Полная замена: managed — полная замена контейнера/томов/члена по
[06-node-supervision.md](06-node-supervision.md) §5 и
[processes/h-node-stop.md](processes/h-node-stop.md) §3 (не подъём того же
контейнера/члена), seed/external — владелец. Метаданные серта и
`client_ca_pem` панель видит только через API с redaction
([09-api-sections.md](09-api-sections.md) §5); `key_pem` и
`client_ca_key_pem` не отдаются.

**Клиентские серты** — ключи `/workers/api_tls/clients/<name>`
([00-etcd-contract.md](00-etcd-contract.md) §1): пишет только лидер EtcdNode;
внешней инициации выпуска нет. Свой `cert_pem`+`key_pem` каждый сервис
получает через env контейнера при создании (лидер читает из etcd и
подставляет в env); панель получает свой серт и ключ через env контейнера
(этап 2/7); API-обработчик `admin-panel` отдаёт redacted-значения
([09-api-sections.md](09-api-sections.md) §5). Внутренний клиент
`clients/etcdnode` (CN `etcdnode`) читает каждый агент — для вызовов
соседей-EtcdNode ([09-api-sections.md](09-api-sections.md) §3).

**Дискавери** — `GET /api/discovery/nodes` (открытая зона,
[09-api-sections.md](09-api-sections.md) §1): агрегирует lease-ключи
`/etcd/api/<id>` (TTL 15 с;
[00-etcd-contract.md](00-etcd-contract.md) §1; каждый агент ставит свой ключ
при старте, для managed — только после чтения постоянного серта и переключения
на него ([01-agent.md](01-agent.md) §4); `<id>` — имя узла (`<name>`,
`etcd-seed`, `etcd1/2/3`)) и
отдаёт массив
`[{"url":"https://etcd-node-00a3-7f3c9a21b4e60d58:8080","instance":"etcd-node-00a3-7f3c9a21b4e60d58","since_unix":0,"cert_thumbprint":"…"}]`;
URL — из `EtcdNode:Api:AdvertiseUrl` (env `ETCDNODE_API_ADVERTISE_URL`,
`https`). Etcd недоступен / агент не аутентифицирован — 503. Мёртвые агенты
выпадают вместе с истечением lease (TTL 15 с).
Чтение выполняется на каждый запрос (без кэша) из локального etcd агента
(`http://localhost:2379`) через gateway агента с его кредами
([10-etcd-auth.md](10-etcd-auth.md) §2). Порядок
элементов массива — по ключу `/etcd/api/<id>` по возрастанию (`Ordinal`).
Пустой набор ключей — 200 и `[]`. Ключи с пустым `<id>` и значения, не
являющиеся JSON-объектом с непустым строковым полем `url` — абсолютным
`https`-URL с хостом, пропускаются (ответ не роняется); остальные элементы
возвращаются в формате значения ключа
([00-etcd-contract.md](00-etcd-contract.md) §1). Операция учитывается
счётчиком `etcdnode_api_operations_total{operation="discovery-nodes",code}`
([08-operability.md](08-operability.md) §4). Клиенты (панель, будущие
воркеры) опрашивают discovery раз в 5 с и хранят последний полученный
список; панель больше не читает
`/etcd/api/*` напрямую из etcd — источник —
discovery. Конкретика клиента — его контракт (панель — этап 2).

## 4. Потребители

- **AdminPanel** — клиент только секции `/api/admin-panel/*`: декларация
  состава, чтение конфига, чтение ключей, кластерные метаданные плюс 4 новые
  операции воркеров (`count`, `GET /workers/{type}`, генерация и проверка
  серверного серта воркера, §2;
  [09-api-sections.md](09-api-sections.md) §2). Панель etcd не читает, не
  знает, кто лидер etcd и кто держит `/etcd/leader`, не читает `/etcd/leader`
  и не ретраит по 503 «не-лидер»: она обращается к любому живому агенту
  (failover только по сетевому сбою/mTLS), а агент сам адресует условную
  мутацию клиентскому URL лидера etcd (§2 «Декларация состава»). Панель
  рестарт не вызывает; источник живых узлов — discovery
  (`GET /api/discovery/nodes`, §3), адресов и статусов воркеров — канал 1
  (`GET /api/admin-panel/workers/{type}`).
- **EtcdNode-сосед** — клиент секции `/api/etcd/*`: config, stop, password
   ([09-api-sections.md](09-api-sections.md) §2).
- **S3Worker** — активный клиент секции `/api/s3worker/*`: 5 операций §2
   ([09-api-sections.md](09-api-sections.md) §2); не знает, кто лидер etcd и
   кто держит `/etcd/leader`, не читает `/etcd/leader` и не ретраит по 503
   «не-лидер»: серт воркеру выдаёт обработчик любого живого агента, сам
   адресующий условную мутацию клиентскому URL лидера etcd (§2).
- **Приложения** в API не ходят.
