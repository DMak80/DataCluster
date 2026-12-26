# EtcdNode: эксплуатация

Уровень 3. Функция «эксплуатация»: циклы и единое лидерство, надёжность,
наблюдаемость, конфигурация и риски, HA-etcd контур, восстановление.
Процессы — [A](processes/a-membership.md), [B](processes/b-node-supervisor.md),
[C](processes/c-snapshot-export.md), [D](processes/d-seed-lifecycle.md),
[I](processes/i-worker-reconcile.md), [J](processes/j-worker-coordination.md),
[K](processes/k-worker-server-cert.md), [L](processes/l-etcdnode-server-cert.md);
перечисления — [processes/enums.md](processes/enums.md).

## 1. Циклы и лидерство

Агент EtcdNode работает в каждом контейнере узла etcd-контура (managed
`<name>`, seed `etcd-seed`, external `etcdN`; формат — [04-placement.md](04-placement.md) §2.1). Keepalive/lease-слой
(`ClaimStore`, lease TTL 15 с) работает на каждом узле независимо от
лидерства: продлевает удерживаемые lease, держит `/etcd/instances/<id>` и
`/etcd/api/<id>`, а также продлевает уже удерживаемый лидер-клейм
`/etcd/leader` (сам его не захватывает). Захват и удержание лидер-клейма
(условие ниже) — у `ReconcileLoop` и `SnapshotLoop` через `EtcdLeaderGate`.
Под единым лидер-клеймом работают две группы функций: состав/надзор +
сопровождение сервисов + серты API и DR-слепки/обслуживание.

| Цикл | Кто исполняет | Что делает | Сон |
|---|---|---|---|
| **KeepaliveLoop** | каждый агент | lease-клеймы, живость `/etcd/instances/<id>`, дискавери `/etcd/api/<id>`, продление удерживаемых lease (включая уже удерживаемый лидер-клейм `/etcd/leader`) | `KeepaliveSec` |
| **ReconcileLoop** | каждый агент (тик — только лидер) | гейт лидерства (`EtcdLeaderGate`, условие §1): захват/удержание `/etcd/leader`; у лидера — доводка состава и надзор: кворум-гейт (лидер etcd известен) → наблюдение фактов → `MembershipProcess` (недобор/перебор/Полная замена) → orphan-cleanup; далее сопровождение сервисов (`e-services`) и сверка/выпуск сертов API (`f-api-tls`), затем выравнивание воркеров ([I](processes/i-worker-reconcile.md)) и формирование/запись отметок типа `etcdnode` процессом J ([J](processes/j-worker-coordination.md) §1) — под тем же `/etcd/leader` с cancellation-гвардом при потере лидерства | `ScanIntervalSec` (пульсирующий) |
| **SnapshotLoop** | каждый агент (тик — только лидер) | гейт лидерства (`EtcdLeaderGate`, условие §1): захват/удержание `/etcd/leader`; у лидера — DR-слепки и обслуживание контура: доводка отставания, снятие/выгрузка/ретенция, compact + defrag, статус `/etcd/snapshots` | расписание слепков и обслуживания ([02-snapshots.md](02-snapshots.md) §3, [C](processes/c-snapshot-export.md)) |

Обе группы функций (`ReconcileLoop`, `SnapshotLoop`) прерываются при
потере лидерства (cancellation-гвард); takeover — ≤ TTL 15 с +
тик скана. Не-лидер только продлевает lease, держит API; захват
лидерства — только через `EtcdLeaderGate` в `ReconcileLoop`/`SnapshotLoop`
при подтверждённом локальном лидерстве etcd (условие ниже). Второго
лидер-клейма для бэкапов нет: слепки и обслуживание исполняет тот же лидер,
что и состав/надзор.

**Лидер-клейм `/etcd/leader` берёт и удерживает только агент, чей локальный
etcd — лидер etcd-кластера:** `/v3/maintenance/status` локальной ноды
(без аутентификации, [10-etcd-auth.md](10-etcd-auth.md) §2) →
`LeaderMemberId` равен ID своего члена member list (член по имени узла).
Не подтверждено (лидер etcd — другая нода или не известен, свой член не
найден, локальный etcd не читается) — клейм не берётся, а удерживаемый
освобождается (лидерские тики прерываются гвардом). Лидерские функции
исполняются только на ноде etcd-лидера; статус и бэкап — только к локальной
ноде (`http://localhost:2379`).

Порядок внутри тика доводки фиксирован: наблюдение (собирает факты ДО
доводки) → `MembershipProcess` (недобор/перебор/Полная замена члена) →
orphan-cleanup — два последних шага перечитывают состав и объекты на момент
решения ([06-node-supervision.md](06-node-supervision.md) §2–§3).

**Приоритет в цикле лидера и сериализация по типу ноды**
([07-api.md](07-api.md) §2, [11-workers.md](11-workers.md) §4,
[L](processes/l-etcdnode-server-cert.md) §2–§4):

1. **Начатую замену довести до конца** — непрерываема ни операциями состава,
   ни новыми кандидатами. При потере лидерства/перехвате новый лидер доигрывает
   начатую замену по факту member list, ключей ноды и docker-объектов
   ([05-membership.md](05-membership.md) §4, §6,
   [00-etcd-contract.md](00-etcd-contract.md) §2), tombstone `REMOVING`
   сохраняется до успешного нового члена, не начиная новую операцию поверх
   незавершённой.
2. **Операции состава/надзора и выравнивание процесса I** —
   `MembershipProcess`, orphan-cleanup, надзор
   [B](processes/b-node-supervisor.md),
   `PUT /api/admin-panel/workers/{type}/count`
   ([07-api.md](07-api.md) §2, [11-workers.md](11-workers.md) §4); важнее
   начала новой ротации.
3. **Новые кандидаты на ротацию** — только если нет (1) и нет (2) для типа
   `etcdnode`.

Сериализация по типу ноды: не более одной структурной операции за раз на тип
`etcdnode`; параллельная или конвейерная замена нескольких узлов `etcdnode`
запрещена. `s3worker` выравнивается процессом
[I](processes/i-worker-reconcile.md) независимо, не более одного действия на
каждый тип за тик ([I](processes/i-worker-reconcile.md) §3); это не является
нарушением ограничения для `etcdnode`. `managed` — способ управления, не тип
([processes/enums.md](processes/enums.md) §3, §9); seed и внешние узлы в
ротации не участвуют ([L](processes/l-etcdnode-server-cert.md) §1, §3).

**Признак полного восстановления узла** перед переходом к следующему
кандидату ([L](processes/l-etcdnode-server-cert.md) §2, §4) — выполняются
**все** условия:

1. новый member promoted и находится в состоянии `RUNNING` (`state`-ключ
   ноды);
2. агент нового узла отвечает на health-пробу `:8080/healthz`;
3. в discovery `/etcd/api/<id>` у нового узла отпечаток совпадает с
   отпечатком `/workers/api_tls/servers/etcdnode/<new name>`;
4. кворум и состав контура в норме (`external + N ≥ 3`, лидер etcd известен);
5. полная замена доведена до конца: старый контейнер, старые тома,
   `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<old name>` и
   `/workers/api_tls/servers/etcdnode/<old name>` удалены.

Приём heartbeat (`POST /api/s3worker/heartbeat`), вычисление статусов по
давности отметок (`STATUS_DERIVED` на каждый запрос) и выдача
`GET /api/admin-panel/workers/{type}` — работа API-обработчиков на каждом
агенте ([J](processes/j-worker-coordination.md) §1–§2), не прерываемая
потерей `/etcd/leader`; статусы по давности отметок при смене лидера не
сбрасываются.

DR-слепки и обслуживание контура — вторая группа функций того же лидера
(`SnapshotLoop`), а не цикл отдельного воркера.

## 2. Клэймы, идемпотентность, takeover

- **Идемпотентность**: каждый шаг перепроверяет факт (member в списке?
  learner уже voting? контейнер есть?); повтор тика
  доигрывает с записанной journal-фазы и фактического состояния.
- **Takeover** ≤ TTL 15 с: единый лидер-клейм `/etcd/leader`, журнал `/etcd/work` — в etcd; смерть
  лидера не оставляет «полу-руководства»: member-операции атомарны на
  стороне etcd, docker-операции идемпотентны, журнал — носитель возобновляемости
  ([00-etcd-contract.md](00-etcd-contract.md) §2).
- **Одна структурная операция за тик** (add/remove/replace) на тип `etcdnode`;
  приоритет и сериализация по типу ноды — §1. Полная замена — одна
  структурная операция, отдельного шага подъёма контейнера нет — кворум не
  проседает серией параллельных операций.
- **Атомарность**: декларация — RMW по `mod_revision`.
- **Выравнивание воркеров** по ветке «тип + количество»:
  идемпотентность и takeover — по docker-факту и отметкам, без локального
  кэша ([I](processes/i-worker-reconcile.md) §4,
  [00-etcd-contract.md](00-etcd-contract.md) §6.2).

## 3. Надёжность

- **Что теряется при отключении машины X**: data-dir узла на ней — локальное
  хранение без гарантий durability; переживание — кворум остальных узлов +
  DR-слепки в S3 (снимает и выгружает агент-лидер EtcdNode,
  [02-snapshots.md](02-snapshots.md); RPO = интервал
  выгрузки: 60 мин планово / ≈5 с при важных изменениях); потеря/отказ узла —
   Полная замена члена с новым member-ID/ `<n>`/`<name>`, новым контейнером и новыми
  томами автоматикой ([05-membership.md](05-membership.md) §4). Потеря кворума —
  заморозка контроль-плейна (датаплейн живёт сам), восстановление —
  [03-restore.md](03-restore.md).
- **Watchdog зависших циклов**, поллинг-инвариант долгих фаз (серия проб
  молчащих узлов отмечает прогресс между узлами).
- **Слепые пробы**: слепая health-проба не даёт фактов для авто-замены; слепая
  docker-инспекция — никаких действий ([06-node-supervision.md](06-node-supervision.md) §4).
- **Тревога расхождения серта managed-узла `etcdnode`** — `R8` /
  `etcdnode-cert-mismatch`, §6.

## 4. Наблюдаемость

`/healthz` на `:8080` каждого агента — секции: `etcd-reachable` (активная
проба range через `http://localhost:2379` своего узла), `docker-hosts` (ping
каждого хоста конфигурации), `loops-alive` (возраст последнего keepalive-тика;
порог — общий хелпер `LoopStaleness`). Недоступный etcd / docker-хост /
зависший цикл — `Degraded`; чек всегда отдаёт структуру (catch-all). Статус
DR-выгрузки слепков — ключ `/etcd/snapshots` (панельный алерт), health
агента не деградирует.
**Единая правда для клиентов**: `GET /api/discovery/nodes`
([07-api.md](07-api.md) §3); клиенты опрашивают discovery раз в 5 с и
хранят последний список. Панель
`/etcd/api/*` не читает.

Метрики — Meter `EtcdNode` (порт `:8080`, `/metrics` каждого агента):
серии общего воркер-паттерна `worker_*` и доменный
счётчик `etcdnode_api_operations_total{operation,code}` — операции HTTP API
агента по эндпоинтам и фактическим кодам ответа. Доменных серий сверх
этого агент не вводит — панельный канал статуса достаточен. Диагностика:
`/etcd/work`, `/etcd/nodes/<n>/state`, `/etcd/snapshots`.

Операции счётчика `etcdnode_api_operations_total` (метка `operation`):
`put-etcd-config`, `get-config`, `admin-get-config`, `admin-put-config`,
`admin-keys`, `admin-cluster-members`, `admin-cluster-alarms`,
`admin-cluster-maintenance`, `password`, `discovery-nodes`; метка `code`
— фактический код ответа обработчика (`200`/`400`/`409`/`503`).
Дополнительно 9 операций воркеров: `admin-put-worker-count`,
`admin-get-workers`, `admin-post-worker-server-cert`,
`admin-get-worker-server-cert`, `s3worker-settings`,
`s3worker-settings-read`, `s3worker-settings-delete`,
`s3worker-heartbeat`, `s3worker-server-cert`;
метка `code` — фактический код ответа ([07-api.md](07-api.md) §2). Метки
`admin-post-worker-server-cert`, `admin-get-worker-server-cert` и
`s3worker-server-cert` учитывают по-контейнерные операции; метка
`s3worker-settings-delete` учитывает операцию удаления настроек воркера.
`POST /api/etcd/stop` не учитывается.

## 5. Конфигурация из etcd и fail-fast

Источник правды конфигурации агента — ветка `/settings/**` в etcd
(ключи/форматы/дефолты — [00-etcd-contract.md](00-etcd-contract.md) §5);
env контейнера — минимальный старт и фоллбек
([01-agent.md](01-agent.md) §3). Секции
`EtcdNode:*`: `Docker`, `Api`, `Thresholds`, `Loops`, `Snapshots`; секции
`EtcdNode:Etcd` (список endpoints etcd) нет — свой узел всегда
`http://localhost:2379`, остальные члены — из member list.

- **Чтение**: managed/external агенты читают `/settings/**` на старте и
  поллингом (интервал `ScanIntervalSec`) далее; отсутствующий ключ —
  env-фоллбек. Наблюдение текущих значений — ключи `/settings/**` в etcd и
  `GET /api/etcd/config` или `GET /api/admin-panel/config` живого агента
  (одно тело, [07-api.md](07-api.md) §2; `source` различает `etcd` /
  `env-fallback`).
- **Live-применение** — атомарно, после полной валидации набора:
  пороги/циклы/слепки — со следующего тика цикла; docker-транспорт/образ/
  сеть — при следующей операции транспортировки; серверный серт API —
  `POST /api/etcd/stop` и подъём владельцем
  ([06-node-supervision.md](06-node-supervision.md) §5,
  [processes/h-node-stop.md](processes/h-node-stop.md) §3). Невалидный
  набор не применяется, прежние значения сохраняются, факт отказа — в лог.
- **Пороги живости воркеров** `/settings/etcdnode/workers/{activeSec,unreachableSec}`
  применяются со следующего тика после валидации `0 < activeSec < unreachableSec`
  ([00-etcd-contract.md](00-etcd-contract.md) §5, [processes/enums.md](processes/enums.md) §10).
- **Bootstrap**: seed пишет отсутствующие ключи `/settings/**`,
  `/workers/api_tls/etcdnode`, `/workers/api_tls/clients/etcdnode` и
  `/etcd/config`; member check и записи — после включения auth
  ([10-etcd-auth.md](10-etcd-auth.md) §4,
  [processes/g-etcd-auth.md](processes/g-etcd-auth.md) §4,
  [00-etcd-contract.md](00-etcd-contract.md) §5).

Fail-fast старта: `ETCDNODE_ROLE` — одно из значений `processes/enums.md` §5;
имя узла (hostname / `ETCDNODE_NODE_NAME`) непусто; `ETCDNODE_API_ADVERTISE_URL`
непуст и `https` (или `AllowInsecureHttp` для WAF-тестов); docker-топология
(Plain — ровно один `Hosts` + непустая `Network`; Swarm — `SwarmManager`); пороги
(`NodeBootSec` ≤ 100, `NodeDeadSec` > 0,
`HealthIntervalSec` > 0); параметры слепков (`IntervalMin` > 0,
`MinIntervalSec` > 0, `RetentionFiles` ≥ 3 строго и ≤ `RetentionObjects`
(`RetentionObjects` ≥ 1),
`RetryIntervalSec` > 0, `TimeoutSec` > 0, `MaintenanceIntervalMin` > 0);
полный перечень правил (включая watchdog-гард) —
[00-etcd-contract.md](00-etcd-contract.md) §5.
Per-install S3-пар НЕТ (цель резолвится из `/s3/`).

## 6. Риски

| # | Риск | Митигация |
|---|---|---|
| R1 | Ложная авто-замена при ребуте хоста дольше `NodeDeadSec` (member удалён, данные узла устарели) | принятый риск (решение авто-замены): порог настраиваем; кворум не проседает (learner + promote); осиротевший data-dir сносится при возврате хоста ([06-node-supervision.md](06-node-supervision.md) §3); данные контура — на кворуме + слепках |
| R2 | Операции состава разрушают кворум | гварды: операции только при здоровом кворуме; вывод перебора — не лидера и с остатком ≥ 3 членов; авто-замена — не лидера (≥3-гвард не применяется: замена сохраняет итоговый состав, мёртвый член не голосует — [05-membership.md](05-membership.md) §4); add — learner (безголосый) до catch-up |
| R3 | Клиенты (env endpoints) не знают адреса нового узла | клиенты работают по списку с failover — замена одного узла их не роняет; полный список обновляется env поставки (runbook-шаг после замены); панель показывает member list с DNS-именами сети |
| R4 | Обновление агента EtcdNode требует полной замены managed-узла (новый контейнер/тома/член) | managed-env минимален и стабилен; настройки агента живут в `/settings/**` и применяются на лету (пороги/циклы/слепки — со следующего тика, docker-транспорт — при следующей операции транспортировки, [01-agent.md](01-agent.md) §3); смена образа — штатная замена члена |
| R5 | Plain-контур живёт на ОДНОМ docker-хосте: потеря хоста = потеря всего контура (кворум не переживается) | осознанное следствие адресации по именам сети: переживание — DR-слепки в S3 (восстановление — [03-restore.md](03-restore.md)); отказоустойчивый контур = Swarm с разносом узлов по swarm-нодам ([04-placement.md](04-placement.md) §4) |
| R6 | Seed остаётся в контуре после достижения состава (деградация кворума при его незапланированной смерти) | автоматический вывод seed-агентом при выполнении условия: move-leader etcd (если seed — лидер), `member remove`, self-stop контейнера; повторы на следующем тике; условие и состояния — [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md); панель показывает состав (managed/external) — висящий seed виден |
| R7 | На external-контуре (стенд без etcd-backup S3-кластера) DR-выгрузка даёт `FAILED` с маркером `etcd-backup-missing` | принято: агент есть на каждом узле, слепки снимаются локально, выгрузка ждёт появления etcd-backup кластера; панель показывает `FAILED` с маркером «не настроено» по [02-snapshots.md](02-snapshots.md) §1; в режиме `N=0` managed-узлы не создаются |
| R8 | Расхождение отпечатка серта managed-узла `etcdnode` (`etcdnode-cert-mismatch`): отпечаток в `/etcd/api/<id>` отсутствует или не совпадает с отпечатком `/workers/api_tls/servers/etcdnode/<name>` | тревога активна, пока есть хотя бы один managed-узел с расхождением, включая штатную очередь ротации ([L](processes/l-etcdnode-server-cert.md) §2), и снимается, когда расхождений нет; автоматическая ротация строго по одному — §1, [L](processes/l-etcdnode-server-cert.md) §2, §4; источник факта — `/etcd/api/<id>` и `/workers/api_tls/servers/etcdnode/<name>` ([00-etcd-contract.md](00-etcd-contract.md) §1–§2, [07-api.md](07-api.md) §3); диагностика — `GET /api/workers`, `GET /api/discovery/nodes` и `POST /api/admin-panel/keys` с redaction ([09-api-sections.md](09-api-sections.md) §5); новых счётчиков и изменения бюджетов нет (§4, §5), события пишутся в логи лидера и журнал фаз `/etcd/work` по существующим правилам без значений секретов ([00-etcd-contract.md](00-etcd-contract.md) §2, [05-membership.md](05-membership.md) §6) |

## 7. HA-etcd контур: подъём, вывод seed, стендовое зеркало, чеки

Принципы: адресация по именам узлов в общей сети, бутстрап seed-узлом,
состав managed-узлов доводит агент EtcdNode; параметры, адресация
потребителей по именам сети, кворум-семантика, чек-лист.

- **Подъём (поставка seed)**: `deploy/etcd` поднимает ОДИН контейнер
  `etcdNode` образа `datacluster/etcdnode:dev` в режиме seed: `ETCDNODE_ROLE=seed`,
  имя узла `etcd-seed`, `ETCD_ARGS` с `--initial-cluster-state=new`, флаги
  etcd — через env; контейнер несёт полную конфигурацию агента (docker-
  транспорт, API advertise/TLS, пороги/интервалы, параметры слепков, S3 CA).
  Seed — external-член контура (`http://etcd-seed:2380`), API — `:8080`
  внутри сети контура (`https://etcd-seed:8080`), доступен панели по имени
  `etcd-seed`; managed/external host-портов не имеют; seed на фазу бутстрапа
  публикует API на `127.0.0.1`, после бутстрапа хост-публикация снимается
  (этап 2). Seed — bootstrap-писатель
  конфигурации: member check ДО любых записей, auth включается ДО
  bootstrap-записей — запись ТОЛЬКО отсутствующих ключей `/settings/**`,
  `/workers/api_tls/etcdnode`, `/workers/api_tls/clients/etcdnode`,
  `/etcd/config` ([10-etcd-auth.md](10-etcd-auth.md) §4,
  [processes/g-etcd-auth.md](processes/g-etcd-auth.md) §4,
  [00-etcd-contract.md](00-etcd-contract.md) §5); существующие ключи не
  перезаписываются. Агент при старте поднимает
  mTLS API, пишет свои `/etcd/instances/etcd-seed` и `/etcd/api/etcd-seed`,
  берёт лидер-клейм `/etcd/leader`, читает `/etcd/config`; при отсутствии
  декларации или `N=0` — только наблюдение; иных ключей
  (реестр хостов) не пишет.
- **Декларация и доводка**: оператор — `PUT /api/etcd/config`; панель —
  `PUT /api/admin-panel/config` (одна семантика,
  [07-api.md](07-api.md) §2; тело `{"nodes":N}`, N 0..7, гвард кворума
  external + N ≥ 3) любому живому агенту; агент-лидер под единым
   клеймом `/etcd/leader` доводит состав до N managed-узлов `<name>`
  (learner → promote, анти-аффинити/least-loaded в Swarm;
  [05-membership.md](05-membership.md), [06-node-supervision.md](06-node-supervision.md)).
- **Автоматический вывод seed**: условие вывода — валидная декларация
   `nodes=N`, N > 0; в etcd есть лидер; в member list ровно N managed-членов
   со строгим peer-URL-паттерном `http://etcd-node-<i>-<n>:2380`
   (`<i>` == эффективный installation ID, `<name>` есть в `/etcd/nodes/used/`;
   формат — [04-placement.md](04-placement.md) §2.1,
   контракт — [00-etcd-contract.md](00-etcd-contract.md) §1),
   все голосующие (не learner); для
   всех них `/etcd/nodes/<n>/state=RUNNING`. Seed-агент (независимо от того,
   лидер ли он как агент) при выполнении условия сначала записывает
   `ADMINPANEL_API__ENDPOINTS__0..N` ([00-etcd-contract.md](00-etcd-contract.md) §6.1),
   затем, если seed — лидер etcd-кластера, пытается передать лидерство etcd
   здоровому managed-члену с минимальным `CreatedRevision`
  (неудача — повтор на следующем тике, себя не выводит); после успешной
  передачи (или если seed не лидер etcd) вызывает `member remove` для себя,
  затем останавливает свой контейнер штатным self-stop через docker API
  (docker-политика перезапуска не ставится,
  [06-node-supervision.md](06-node-supervision.md) §5; контейнер не
  поднимается); повторы идемпотентны (член уже выведен
  — переход к остановке). До выполнения условия seed остаётся участником;
  при `N=0`/недостижении состава не выводится. После остановки seed
  оставшиеся N managed-узлов продолжают работу под своим агентом-лидером.
  Полный автомат — [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md).
- **Прочие внешние узлы**: узлы с ролью не seed (стенд `etcd1/2/3`)
  автоматически не выводятся: при `N=0` их агенты работают в режиме
  наблюдения, managed-узлы не создают; функции агента (включая API и
  слепки) на них доступны.
- **Пример зеркального контура**: установочный контур может содержать
  внешние узлы (`etcd1/2/3`, роль `external`, образ `datacluster/etcdnode:dev`,
  флаги etcd через `ETCD_ARGS`, полная конфигурация агента); имена узлов
  `etcd1/2/3`, API каждого агента `:8080` внутри сети контура, peer по
  именам сети; декларация `N=0` — режим наблюдения; отдельных
  сервисов-воркеров нет. Чек etcd-грани — read-only:
  `GET /api/workers` — ряд `etcdnode`; `GET /api/etcd` — страница etcd
  (UI-маршруты панели, не API EtcdNode); данные — через
  `/api/admin-panel/*` (этап 2).
- **Чеки** (member list
  3 started → stop узла: запись/healthz/master-ключ живы → лидер полностью
   заменяет managed-члена/контейнер/тома (новый member-ID/новый случайный `<n>`/`<name>`) → 3/3):
  member list — все peer-URL имена; `endpoint health --cluster`;
  панель показывает N членов/единый leader на странице etcd
  (`GET /api/etcd`); источник — `/api/admin-panel/cluster/*` (этап 2).
- **Потеря узла/кворума**: 1 узел — не-событие (кворум жив); большинство
  недоступно — контроль-плейн заморожен, датаплейн живёт сам, восстановление
  — [03-restore.md](03-restore.md);
  managed-узел навсегда — авто-замена агентом-лидером
  ([processes/b-node-supervisor.md](processes/b-node-supervisor.md),
  [05-membership.md](05-membership.md) §4); seed — автоматический вывод по
  условию ([processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md));
  внешние/стендовые — `member remove` руками (peer-URL нового — имя в той же
  сети контура).

## 8. Восстановление etcd из S3-выгрузки

Канон восстановления — [03-restore.md](03-restore.md) (слепки снимает и
выгружает агент-лидер EtcdNode — [02-snapshots.md](02-snapshots.md)).
