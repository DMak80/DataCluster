# EtcdNode — агент etcd-узла и оркестратор etcd-контура установки

Уровень 2. Описание компонента, его обязанностей и перечень функций.
Уровень 3 — документы функций (`00`–`10`), уровень 4 — процессы и
перечисления в `processes/` (ссылки на них — из документов уровня 3).

## 1. Назначение

**EtcdNode** — единый компонент etcd-контура установки: контейнер `etcdNode`
(образ `datacluster/etcdnode:dev`: etcd + один агент `EtcdNode.App` под
supervisord, модель — [01-agent.md](01-agent.md)). Контейнер `etcdNode`
несёт каждый узел контура: managed-узлы `<name>` (формат —
[04-placement.md](04-placement.md) §2.1), seed `etcd-seed` и
внешние узлы (роль `external`, например `etcd1/2/3`). Отдельного
контейнера/сервиса/образа оркестратора-воркера нет.

Агент отвечает за свой etcd-узел и за контур:
- DR-слепки etcd со СВОЕГО узла, выгрузка в etcd-backup S3-кластер
  ([02-snapshots.md](02-snapshots.md)), ретенция, обслуживание контура
  (compact + defrag);
- доводку состава до декларации `/etcd/config`: добавление/вывод/замена
  членов etcd, learner/promote, надзор и полная замена managed-узлов,
  orphan-cleanup ([05-membership.md](05-membership.md),
  [06-node-supervision.md](06-node-supervision.md));
- HTTP API с mTLS (`/api/*`, `/healthz`, `/metrics` на `:8080`), keepalive/
  lease, журнал фаз ([07-api.md](07-api.md)). Единственный прямой клиент
  etcd: etcd-вызовы — с кредами `root`, кроме maintenance status
  ([10-etcd-auth.md](10-etcd-auth.md) §2). API-шлюз клиентов: секции по CN
  ([09-api-sections.md](09-api-sections.md) §2).

Один лидер на кластер: единый лидер-клейм `/etcd/leader` (lease TTL 15 с)
исполняет и состав/надзор, и DR-слепки/обслуживание; не-лидер продлевает
lease, держит API и пытается перехватить лидерство (takeover ≤ TTL + тик).
Лидером может стать агент только той ноды, где локальный etcd — лидер
etcd-кластера ([08-operability.md](08-operability.md) §1). Координация,
lease/клеймы, чтения, слепок/статус/бэкап — к своему узлу
`http://localhost:2379`; member-мутации — на клиентский URL лидера etcd
напрямую ([05-membership.md](05-membership.md) §6); все пять клиентских
API-мутаций (`PUT /api/etcd/config`, `PUT /api/admin-panel/config`,
`PUT /api/admin-panel/workers/{type}/count`,
`POST /api/admin-panel/workers/{type}/server-cert`,
`POST /api/s3worker/server-cert`) принимает обработчик ЛЮБОГО живого агента,
который сам адресует условный txn клиентскому URL лидера etcd
([07-api.md](07-api.md) §2 «Декларация состава»); при
неопределённости/недоступности лидера etcd — без fallback на localhost
(transient/503 по своей операции). `/etcd/leader` — внутренний клейм
лидерских циклов EtcdNode, но не гейт клиентских запросов: клиент (AdminPanel,
S3Worker) не знает, кто лидер etcd, не читает `/etcd/leader` и не ретраит по
503 «не-лидер». Обычные KV-записи (`/api/s3worker/settings`,
`/settings/delete`, `/heartbeat`) идут на локальный etcd без
`/etcd/leader`-гейта. Списка endpoints в конфиге агента нет.

**Граница бутстрапа**: контур поднимается с ОДНОГО seed-контейнера
`etcdNode` в режиме seed (имя `etcd-seed`, `ETCDNODE_ROLE=seed`,
`--initial-cluster-state=new`, external-член); оператор/панель ставит
декларацию `PUT /api/etcd/config {"nodes":N}`, после чего лидер доводит
состав до N managed-узлов `<name>`; seed выводится автоматически при
выполнении условия вывода (процесс — [08-operability.md](08-operability.md)
§7 и `processes/d-seed-lifecycle.md`). Реестра хостов в etcd нет; при
`N=0`/отсутствии декларации агенты работают в режиме наблюдения,
managed-узлы не создаются; внешние узлы автоматически не выводятся.

## 2. Обязанности и границы

- **Единственный писатель** домена `/etcd/*` и единственный клиент etcd
  (контракт — [00-etcd-contract.md](00-etcd-contract.md),
  [10-etcd-auth.md](10-etcd-auth.md) §2); панель и прочие клиенты — только
  через HTTP API по своей секции
  ([09-api-sections.md](09-api-sections.md) §2); панель etcd не читает.
   Клиентские мутации принимает любой живой агент, сам адресуя условный txn
   клиентскому URL лидера etcd ([07-api.md](07-api.md) §2 «Декларация состава»);
   клиент не знает лидера etcd и `/etcd/leader` не читает. Ветку
   `/workers/api_tls/**` пишут seed (bootstrap) и лидер EtcdNode; панель её не
   пишет. Ветки `/workers/counts/**`,
   `/workers/coordination/**`, `/workers/api_tls/servers/**` пишет EtcdNode;
   `/settings/services/**` сопровождает только сервисы, не переведённые на
   воркеров (`adminpanel`); главный CA (`client_ca_pem` +
   `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`) не отдаётся никому
   ([00-etcd-contract.md](00-etcd-contract.md) §1).
- **Единственный**, кто меняет состав кластера etcd (member add/remove/
  promote), создаёт/удаляет managed-контейнеры и их volume: образ узла —
  `datacluster/etcdnode:dev`, конфигурация доставляется env
  ([01-agent.md](01-agent.md), [04-placement.md](04-placement.md)).
- **Агент работает на каждом узле контура** (managed, seed, external):
  каждый поднимает mTLS API на `:8080` и пишет свои `/etcd/instances/<id>` и
  `/etcd/api/<id>`; функции агента, включая API и слепки, доступны на всех
  узлах (для managed — только после чтения постоянного серта из etcd и
  переключения на него, [01-agent.md](01-agent.md) §4). Внешние узлы
  (`etcd1/2/3`, seed) в managed-состав не входят, не
  пересоздаются и автоматически не выводятся (кроме seed по условию
  вывода); при `N=0` — режим наблюдения.
- **Несколько агентов работают одновременно**: координация — lease-клэймы
  в etcd (`/etcd/leader`), смерть лидера не роняет
  процессы (takeover ≤ TTL 15 с + тик); операции идемпотентны, значимое
  состояние — в etcd.
- **Не входит**: disaster-recovery при потере кворума (2/3 недоступны —
  автоматика без кворума невозможна); восстановление контура из слепка
  ([03-restore.md](03-restore.md)); Patroni-ноды и прочие потребители
  контура (их адресация — env поставки); S3-кластеры и их секреты — вне
  зоны ответственности EtcdNode.

## 3. Функции

| Функция | Содержание | Документ |
|---|---|---|
| Контракт домена | ключи `/etcd/*`, `/settings/**`, `/workers/api_tls/**`, их форматы, писатели, читатели и инварианты записи | [00-etcd-contract.md](00-etcd-contract.md) |
| Воркеры: ветка «тип + количество» | общий интерфейс имплементеров, спецификации `etcdnode` и `s3worker`, выравнивание и атрибутированная чистка | [11-workers.md](11-workers.md) |
| Координация воркеров | координационное пространство по типам, отметки живости, статусы по давности отметки и наблюдение гонки за лидерство | [12-worker-coordination.md](12-worker-coordination.md) |
| Сопровождение управляемых сервисов | ensure контейнеров по декларации `/settings/services/**` | [00-etcd-contract.md](00-etcd-contract.md) §6, [01-agent.md](01-agent.md) |
| Серты API: сверка и выпуск | серверный серт и клиентские серты сервисов пишет лидер; внешней инициации нет | [00-etcd-contract.md](00-etcd-contract.md) §1, [01-agent.md](01-agent.md) |
| Модель агента и контейнера | образ, supervisord, роли seed/external/managed, env-конфигурация, API и внутренние порты, тома, адресация | [01-agent.md](01-agent.md) |
| DR-слепки и выгрузка | расписание с фильтром важности изменений, снятие с localhost, экспорт, доводка, обслуживание контура | [02-snapshots.md](02-snapshots.md) |
| Восстановление из S3 | операторский runbook: диагностика, целостность, restore, контроль | [03-restore.md](03-restore.md) |
| Модель managed-узла и размещение | контейнер `<name>`, флаги etcd, тома, адресация по именам сети, Plain/Swarm | [04-placement.md](04-placement.md) |
| Доводка состава и кворум | недобор (learner → promote), rolling-вывод, авто-замена мёртвого члена, external-члены | [05-membership.md](05-membership.md) |
| Надзор managed-узлов | health-пробы, полная замена, снос осиротевших объектов | [06-node-supervision.md](06-node-supervision.md) |
| Внешний HTTP API | секции `/api/etcd/*`, `/api/admin-panel/*`, `/api/discovery/nodes`; config GET/PUT, stop, password, discovery; mTLS | [07-api.md](07-api.md), [09-api-sections.md](09-api-sections.md) |
| Эксплуатация | циклы и единое лидерство, надёжность, наблюдаемость, конфигурация, риски, HA-контур и вывод seed, восстановление | [08-operability.md](08-operability.md) |
| Модель секций и авторизация | секции по CN клиентского серта, клиентские серты, redaction секретов | [09-api-sections.md](09-api-sections.md) |
| Аутентификация etcd и бутстрап | auth etcd (`root`), доставка пароля, бутстрап seed; процесс G — `processes/g-etcd-auth.md` | [10-etcd-auth.md](10-etcd-auth.md) |
| Останов и подъём | политика останова/подъёма по ролям, операция `POST /api/etcd/stop`; процесс H — `processes/h-node-stop.md` | [06-node-supervision.md](06-node-supervision.md) §5 |

Точные автоматы — в процессах уровня 4 (`processes/`), перечисления — в
`processes/enums.md`.

## 4. Взаимодействие

- **Клиенты API**: панель — `/api/admin-panel/*`; EtcdNode-сосед —
   `/api/etcd/*`; S3Worker — `/api/s3worker/*`; discovery — открыт
   ([09-api-sections.md](09-api-sections.md) §2).
- **Три канала взаимодействия** (раскладка — [07-api.md](07-api.md) §2, §4):
   1. панель → EtcdNode (`/api/admin-panel/*`): задаёт количество воркеров по
      типам, запрашивает адреса и статус воркеров, генерацию и проверку
      серверного серта воркера типа;
   2. панель → S3Worker (`/api/admin-panel/*` воркера): прикладные операции
      настройки S3-кластера; адрес воркера панель берёт из канала 1;
   3. S3Worker → EtcdNode (`/api/s3worker/*`): батч-запись и чтение настроек,
      координационная отметка, запрос своего серверного серта.
- **EtcdNode → etcd**: к своему узлу `http://localhost:2379` (с кредами
  `root`, [10-etcd-auth.md](10-etcd-auth.md) §2) — координация, чтения
  (member list, status, KV), слепок `/v3/snapshot/save`; member-мутации
  (member add/remove/promote) — на клиентский URL лидера etcd напрямую
  ([05-membership.md](05-membership.md) §6), клиентские API-мутации (txn
  записи `/etcd/config`) — туда же ([07-api.md](07-api.md) §2
  «Декларация состава»); при неопределённости/недоступности лидера — без
  fallback на localhost (transient/503 по своей операции).
  Статус/экспорт/бэкап (status/revision, статус-ключ, снятие слепка) —
  только localhost; обслуживание контура (compact + defrag каждого члена) —
  по client-граням членов из member list ([01-agent.md](01-agent.md) §2,
  [08-operability.md](08-operability.md) §1).
- **EtcdNode → docker**: managed-контейнеры, self-stop seed, единая сеть
  контура установки и контейнеры объявленных сервисов —
  [04-placement.md](04-placement.md), [00-etcd-contract.md](00-etcd-contract.md) §6.
- **Панель → EtcdNode**: свой серт и ключ — через env (этап 2); проверка
  сертов — через API ([09-api-sections.md](09-api-sections.md) §2);
  мутации — только через HTTP API по своей секции
  ([07-api.md](07-api.md), [00-etcd-contract.md](00-etcd-contract.md) §1).
- **EtcdNode → S3**: DR-слепки в etcd-backup кластер — [02-snapshots.md](02-snapshots.md) §1.
- **Prometheus → EtcdNode**: `/metrics` на порту `:8080` каждого агента —
  открытая грань без клиентского серта ([07-api.md](07-api.md)).

## 5. Свойства, на которые опираются все функции

- Идемпотентность каждого шага: повторная сверка факта (member в списке?
  контейнер есть?) — [08-operability.md](08-operability.md) §2.
- Journal-before-manipulations, фиксированный порядок операций, клэймы и
  txn-сравнения — [00-etcd-contract.md](00-etcd-contract.md) §2.
- Операции состава — только при здоровом кворуме контура; недобор и замена
  идут через learner (кворум не проседает ни на одном шаге) —
  [05-membership.md](05-membership.md).
- Все лидерские функции — под одним общим лидер-клеймом `/etcd/leader`;
  операции сервисов идемпотентны по факту контейнера и ключей
  ([08-operability.md](08-operability.md) §1, [00-etcd-contract.md](00-etcd-contract.md) §2).
- Локальный data-dir узла и том слепков — кэш доводки без гарантий
  durability; гарантии строятся от кворума и от выгруженных в S3 слепков
  ([02-snapshots.md](02-snapshots.md) §2; [08-operability.md](08-operability.md) §3).
- Смерть агента не роняет узел: supervisord перезапускает процесс, etcd-член
  живёт независимо ([01-agent.md](01-agent.md) §1).
- Auth etcd и отсутствие docker-политики перезапуска —
   [10-etcd-auth.md](10-etcd-auth.md) §2 и
   [06-node-supervision.md](06-node-supervision.md) §5.
- Координация воркеров и вывод статусов не привязаны к лидерству etcd
   ([12-worker-coordination.md](12-worker-coordination.md) §3): статус и адрес
   воркера выводятся из давности отметки, а не из `/etcd/leader`.
- Атрибутированная чистка трогает только объекты с метками EtcdNode; чужие и
   неатрибутированные контейнеры, сети и тома не затрагиваются
   ([11-workers.md](11-workers.md) §3).
