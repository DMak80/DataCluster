# EtcdNode: агент и контейнер узла

Уровень 3. Как устроен контейнер `etcdNode` с агентом EtcdNode: образ,
supervisord, роли узла, env-конфигурация, API и адресация, жизненный цикл
агента. Модель managed-узла и размещение — [04-placement.md](04-placement.md);
контракт ключей — [00-etcd-contract.md](00-etcd-contract.md); API —
[07-api.md](07-api.md); процессы — [processes/a-membership.md](processes/a-membership.md),
[processes/b-node-supervisor.md](processes/b-node-supervisor.md),
[processes/c-snapshot-export.md](processes/c-snapshot-export.md),
[processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md), [processes/e-services.md](processes/e-services.md), [processes/f-api-tls.md](processes/f-api-tls.md),
[processes/i-worker-reconcile.md](processes/i-worker-reconcile.md),
[processes/j-worker-coordination.md](processes/j-worker-coordination.md),
[processes/k-worker-server-cert.md](processes/k-worker-server-cert.md),
[processes/m-branch-image-tag.md](processes/m-branch-image-tag.md).

## 1. Единый контейнер и образ

- **Один компонент — `EtcdNode`; один образ — `datacluster/etcdnode:dev`**,
  локально собираемый (docker-файл `docker/etcdnode/`): база — внешний образ
  etcd (канон `quay.io/coreos/etcd:v3.5.21`, зеркалируется в локальный
  registry)
  + self-contained publish агента `EtcdNode.App` (канон поставки: publish НА
  ХОСТЕ, в контейнер — ТОЛЬКО артефакты) + `supervisord`.
  В registry локальный образ НЕ кладётся.
  `:dev` — канонический дефолт; при работе харнесса из ветки образ получает
  стабильный тег ветки —
  [processes/m-branch-image-tag.md](processes/m-branch-image-tag.md).
- **Один и тот же образ/агент несёт каждый узел контура etcd**: managed-узлы
   `<name>` (формат — [04-placement.md](04-placement.md) §2.1), seed `etcd-seed`, внешние узлы стенда `etcd1/2/3`. Голый
  etcd-образ в контуре не поднимается; отдельного контейнера/сервиса/образа
  оркестратора-воркера нет.
- **Роли узла** — значение env `ETCDNODE_ROLE`; таблица всех значений —
  [processes/enums.md](processes/enums.md). Роль `seed` включает
  seed-режим и автоматический вывод по [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md);
  роль `external` — внешний узел (стенд), автоматически не выводится;
  роль `managed` — managed-узел, создаётся/заменяется лидером.
- **Supervisord** — CMD контейнера, две программы, `autorestart=true`:
  - `etcd` — флаги из env `ETCD_ARGS` (managed-узел — таблица флагов
    [04-placement.md](04-placement.md) §2; seed — `--name etcd-seed`,
    `--initial-cluster-state=new`, [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md));
  - `etcdnode` — объединённый агент `EtcdNode.App` (env `ETCDNODE_*`, §3).
  Смерть любого процесса — перезапуск supervisord; etcd-член живёт
  независимо от агента и наоборот. Docker-политика перезапуска контейнера
  не ставится; остановленный managed-узел заменяется полностью
  (Полная замена члена — [05-membership.md](05-membership.md) §2/§4,
  [06-node-supervision.md](06-node-supervision.md) §5), seed/external —
  владелец.
- **Тома**: `/etcd-data` (volume `<name>-data` — данные etcd; у seed
   и внешних узлов имена томов — поставки) и `/snapshots` (volume
   `<name>-snapshots` — локальный кэш слепков). При полной замене
  managed-узла создаются НОВЫЕ тома, старые удаляются только при достоверной
  атрибуции ([05-membership.md](05-membership.md) §2,
  [06-node-supervision.md](06-node-supervision.md) §3).
- **Все узлы полноценные**: лидером может стать агент любой ноды, но только
  ноды, где локальный etcd — лидер etcd-кластера
  ([08-operability.md](08-operability.md) §1). Источник правды
  конфигурации агента — ветка `/settings/**` в etcd
  ([00-etcd-contract.md](00-etcd-contract.md) §5); env контейнера — минимальный
  старт + фоллбек (§3). Лидер создаёт managed-узлы с env из §3
  (`ETCD_ARGS`, роль, TLS-материал API, внутренний клиентский серт),
  идентичность узла (имя, advertise-URL) агент вычисляет из hostname.

## 2. API, порты, адресация и наблюдаемость

- **API поднимает каждый агент** на порту `:8080` — одна и та же mTLS-грань:
  `/api/*`, `/healthz`, `/metrics` (контракт — [07-api.md](07-api.md) §1–§2).
  Клиентскую мутацию принимает обработчик ЛЮБОГО живого агента: агент сам
  резолвит клиентский URL лидера etcd и адресует ему условную мутацию
  (txn `NotExists` / `ModRevisionEqual` / `version==0`), чтения — к локальному
  etcd, лидер не определён/недоступен — transient 503 без fallback на localhost
  ([07-api.md](07-api.md) §2 «Декларация состава»). `/etcd/leader` — внутренний
  клейм лидерских циклов EtcdNode, не гейт клиентских запросов; клиент
  (AdminPanel, S3Worker) не знает лидера etcd, не читает `/etcd/leader` и не
  ретраит по 503 «не-лидер». Обычные KV-записи (`/api/s3worker/settings`,
  `/settings/delete`, `/heartbeat`) идут на локальный etcd без
  `/etcd/leader`-гейта.
  Серверный серт — по роли ([07-api.md](07-api.md) §3,
  [00-etcd-contract.md](00-etcd-contract.md) §1): `managed` — временный серт
  из env, затем постоянный серт
  `/workers/api_tls/servers/etcdnode/<ETCDNODE_NODE_NAME>` из локального etcd;
  `seed`/`external` — `/workers/api_tls/etcdnode` (env-фоллбек
  `ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA}`). Агент доверяет публичному
  `client_ca_pem` ключа `/workers/api_tls/etcdnode`
  ([00-etcd-contract.md](00-etcd-contract.md) §1);
  агент читает свой внутренний клиентский серт
  `/workers/api_tls/clients/etcdnode` (env-фоллбек
  `ETCDNODE_API_TLS_CLIENT_CERT/KEY`) и вызывает соседей по секции
  `/api/etcd/*` ([09-api-sections.md](09-api-sections.md) §3); клиентские
  серты сервисов читают только лидерские процессы EtcdNode — `f-api-tls`
  (проверка/выпуск/перевыпуск) и `e-services` (инжект в env контейнера
  сервиса с `api-client=true` при создании/пересоздании вместе с
  `client_ca_pem` ключа `/workers/api_tls/etcdnode`); не-лидеры их не
  читают; API-обработчик секции `admin-panel` читает ключи для redaction
  ([09-api-sections.md](09-api-sections.md) §5). Клиентский серт обязателен
  для закрытых `/api/*` (открытая зона — [09-api-sections.md](09-api-sections.md) §1).
- **Дискавери API**: каждый агент пишет свой lease-ключ `/etcd/api/<id>`
   (`<id>` — имя узла: `<name>`, `etcd-seed`, `etcd1/2/3`) и свой ключ
   живости `/etcd/instances/<id>` со значением — именем узла
   ([00-etcd-contract.md](00-etcd-contract.md) §1); для managed — только после
   чтения постоянного серта и переключения на него (§4). URL в ключе дискавери —
   `https://<имя узла>:8080`, в частности `https://<name>:8080` и
  `https://etcd-seed:8080`. Хост-публикация API не вводится: API доступен
  внутри сети контура по имени узла; прежние хост-порты 8087/8088 не
  используются. Исключение — фаза бутстрапа seed: API seed публикуется на
  host loopback (`127.0.0.1`), после бутстрапа публикация снимается;
  managed/external host-портов не имеют (детали — этап 2).
- **Взаимодействие с etcd**: свой узел — всегда `http://localhost:2379`
  (координация, lease/клеймы, member list, чтение
  `/etcd/config`, снятие слепка `/v3/snapshot/save`). Исключение — мутации:
  member-RPC — на клиентский URL лидера etcd
  ([05-membership.md](05-membership.md) §6); клиентские API-мутации (txn
  записи `/etcd/config`, например PUT `/api/etcd/config`) — туда же напрямую
  ([07-api.md](07-api.md) §2 «Декларация состава»). Списка endpoints в
  конфиге агента НЕТ. Статус/экспорт/бэкап (status/revision, статус-ключ,
  снятие слепка) — только к локальной ноде (`http://localhost:2379`);
  обслуживание контура (compact + defrag каждого члена) — по client-граням
   членов из member list (имена сети `http://<name>:2379` — канон
  адресации контура, [04-placement.md](04-placement.md) §3); состав
  перечитывается с localhost на старте тика.
- **Host-публикаций нет**: client-порт 2379, peer-порт 2380 и API `:8080`
  доступны только внутри сети контура — все адреса — DNS-имена сети
  ([04-placement.md](04-placement.md) §3).
- **Наблюдаемость агента**: ключи `/etcd/instances/<id>`, `/etcd/api/<id>`,
  `/etcd/snapshots` (лидер), `/healthz` и `/metrics` на `:8080`
  ([08-operability.md](08-operability.md) §4) и логи контейнера; для managed —
  только после чтения постоянного серта и переключения на него (§4).

## 3. Конфигурация: `/settings/**` + минимальный env

Источник правды конфигурации агента — ветка `/settings/**` в etcd
(перечень ключей, форматы и дефолты — [00-etcd-contract.md](00-etcd-contract.md) §5).
Env контейнера — минимальный старт и фоллбек:

- **managed-узел** — env РОВНО из переменных: `ETCD_ARGS` (флаги etcd,
  [04-placement.md](04-placement.md) §2), `ETCDNODE_ROLE=managed`,
  `DC_IMAGE_TAG` (тег локальных образов ветки, который seed/лидер передаёт
  managed-узлу; [processes/m-branch-image-tag.md](processes/m-branch-image-tag.md) §1;
  агент managed-узла использует его для образа `datacluster/s3worker` —
  [11-workers.md](11-workers.md) §5, и образов сервисов),
  `ETCDNODE_API_TLS_CERT`, `ETCDNODE_API_TLS_KEY`, `ETCDNODE_API_TLS_CLIENT_CA`,
  `ETCDNODE_API_TLS_CLIENT_CERT`, `ETCDNODE_API_TLS_CLIENT_KEY`:
  `ETCDNODE_API_TLS_{CERT,KEY}` — временный серт
  ([00-etcd-contract.md](00-etcd-contract.md) §1,
  [10-etcd-auth.md](10-etcd-auth.md) §5);
  `ETCDNODE_API_TLS_CLIENT_CA` — публичный `client_ca_pem`; внутренний
  клиентский серт CN `etcdnode` лидер читает из etcd и подставляет в env
  при создании контейнера ([09-api-sections.md](09-api-sections.md) §3).
  Имя узла —
   hostname контейнера (`<name>`); `ETCDNODE_API_ADVERTISE_URL`
   вычисляется агентом как `https://<hostname>:8080`; всё остальное (пороги,
   циклы/watchdog, параметры слепков, docker-транспорт, S3 CA) читается из
   `/settings/**`; installation ID агент читает из `/settings/**`
   ([00-etcd-contract.md](00-etcd-contract.md) §5), env-фоллбека для него нет.
- **seed-контейнер** — исключение: env передаётся полностью (панель старта
  кладёт все настройки `ETCDNODE_*` + TLS PEM + N узлов + публичную часть
  временного CA; панель старта — отдельный компонент, сводка —
  [README.md](README.md) §1); помимо общего набора (ниже), env seed'а
  содержат `ETCDNODE_BOOTSTRAP_CA_PEM` (публичная часть временного CA
  (PEM)) и `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY`
  (внутренний клиентский серт CN `etcdnode` (PEM; при отсутствии ключей
  seed выпускает их из `client_ca_key_pem`)); seed конфигурируется только
  по env и на бутстрапе пишет свои настройки в `/settings/**`
  ([00-etcd-contract.md](00-etcd-contract.md) §5).
- **external-узлы** (стенд) — полный env поставки; набор
  `ETCDNODE_API_TLS_*` — тот же, что у seed, но без `ETCDNODE_BOOTSTRAP_CA_PEM`
  (временный CA нужен только фазе бутстрапа seed); при отсутствии ключей
  `/settings/**` конфигурация берётся из env-фоллбека (секции `EtcdNode:*`,
  значения по умолчанию — как в каноне).

Env-фоллбек действует при ОТСУТСТВИИ ключа в etcd: отсутствующий ключ →
значение из env (`ETCDNODE_*`), у env — дефолт канона. Источник
эффективного конфигурации различим (`GET /api/etcd/config` или
`GET /api/admin-panel/config`, одно тело — [07-api.md](07-api.md) §2;
`source` = `etcd` | `env-fallback`).

```
ETCD_ARGS=<флаги etcd: --name, --data-dir, peer/client URLs, ...>
ETCDNODE_ROLE=managed|seed|external
                                    # роль узла; значения — processes/enums.md
DC_IMAGE_TAG=<тег локальных образов ветки; дефолт dev при отсутствии env>
                                    # передаётся compose/seed/лидером
```

Полный env seed/external-контейнеров (панель/поставка) — те же секции
`ETCDNODE_*`, что и раньше: `ETCDNODE_NODE_NAME`,
`ETCDNODE_API_ADVERTISE_URL`, `ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA}`,
`ETCDNODE_BOOTSTRAP_CA_PEM` (только seed),
`ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY` (внутренний
клиентский серт CN `etcdnode`),
`ETCDNODE_DOCKER__*` (TLS/SSH/hosts/network/images),
`ETCDNODE_THRESHOLDS__*`, `ETCDNODE_LOOPS__*` (вкл. watchdog),
`ETCDNODE_SNAPSHOTS__*`, `ETCDNODE_S3_CA_PEM`, `ETCDNODE_NODES` (seed —
декларация N для bootstrap-записи `/etcd/config`). Пароль etcd в env ни у
одной роли не передаётся (переменной пароля в env нет —
[10-etcd-auth.md](10-etcd-auth.md) §2).

- **`/settings/services/**` и `/settings/adminpanel/**` — не конфигурация
  агента** и в эффективный конфиг не входят: декларации сервисов читает
  лидер ([00-etcd-contract.md](00-etcd-contract.md) §6), значения
  `/settings/adminpanel/**` — лидер (процесс `e-services` через
  аутентифицированный gateway для инжекта env;
  [00-etcd-contract.md](00-etcd-contract.md) §7,
   [processes/e-services.md](processes/e-services.md) §3, §5); панель
   получает их через env контейнера.
- **`/workers/counts/**`, `/workers/coordination/**`,
  `/workers/api_tls/servers/**` и `/settings/s3worker/etcd-backup/**` — не
  конфигурация агента** и в эффективный конфиг не входят: env воркеров
  формирует соответствующий имплементер ([11-workers.md](11-workers.md) §4–§5);
  пороги живости воркеров читаются из `/settings/etcdnode/workers/**`
  ([00-etcd-contract.md](00-etcd-contract.md) §5).
- **Секции `EtcdNode:Etcd` (endpoints etcd) нет** — свой узел всегда
  `http://localhost:2379`. `GET /api/etcd/config` или
  `GET /api/admin-panel/config` отдают группы `thresholds`,
  `loops`, `nodeSnapshot`, `docker` ([07-api.md](07-api.md) §2).
- **Креды/endpoints/bucket S3 в конфигурации НЕТ** — цель слепков агент
  резолвит из `/s3/clusters/` ([02-snapshots.md](02-snapshots.md) §1).
- **Live-применение настроек**: механизм наблюдения — периодическое чтение
  (поллинг) префикса `/settings/**` с интервалом `ScanIntervalSec`
  (watch-стрима у gateway агента нет; слово «watcher» реализуется поллингом).
  Обновление принимается атомарно: прочитан весь префикс → провалидирован
  (fail-fast инварианты [00-etcd-contract.md](00-etcd-contract.md) §5) →
  применён. Применение:
  - пороги/циклы/слепки — сразу, со следующего тика соответствующего цикла
    ([08-operability.md](08-operability.md) §1);
  - docker-транспорт/образ/сеть — при следующей операции транспортировки
    ([04-placement.md](04-placement.md) §2);
  - серверный серт API — `POST /api/etcd/stop` и дальнейшая Полная замена:
    managed — полная замена члена/контейнера/новых томов через
    `MembershipProcess` ([05-membership.md](05-membership.md) §2/§4,
    [processes/f-api-tls.md](processes/f-api-tls.md) §6); seed/external —
    владелец ([06-node-supervision.md](06-node-supervision.md) §5);
  - невалидный набор не применяется, прежние значения сохраняются, факт
    отказа — в лог агента.
- **Fail-fast старта** (полный перечень правил — [08-operability.md](08-operability.md) §5):
  `ETCDNODE_ROLE` — одно из значений таблицы, имя узла (hostname /
  `ETCDNODE_NODE_NAME`) непусто, `ETCDNODE_API_ADVERTISE_URL` непуст и
  `https` (или `AllowInsecureHttp` для WAF-тестов), docker-топология
  (Plain — ровно один хост + непустая `Network`; Swarm — `SwarmManager`),
  пороги и интервалы валидны; полный перечень правил (включая watchdog-гард) —
  [00-etcd-contract.md](00-etcd-contract.md) §5. Инварианты применяются к
  эффективному набору (etcd + фоллбек) на старте и при каждом
  live-обновлении.

## 4. Жизненный цикл агента

- **Порядок старта**: локальный etcd → API на временном env-серте (для
  `POST /api/etcd/password`; [00-etcd-contract.md](00-etcd-contract.md) §1,
  [07-api.md](07-api.md) §1) → проба auth
  ([processes/g-etcd-auth.md](processes/g-etcd-auth.md)). Далее правила по роли:
  - `managed`: env-серт служит ИСКЛЮЧИТЕЛЬНО для `POST /api/etcd/password`
    ([10-etcd-auth.md](10-etcd-auth.md) §5); после получения пароля лидер
    промоутит learner, агент ждёт полной готовности локального etcd, читает
    `/workers/api_tls/servers/etcdnode/<ETCDNODE_NODE_NAME>` из локального etcd
    ([00-etcd-contract.md](00-etcd-contract.md) §1,
    [processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md) §3),
    переключается на него для всех запросов и забывает env-серт (подстановка
    серта для новых соединений на каждом соединении, без перезапуска сервера и
    агента, [07-api.md](07-api.md) §3); только после
    этого агент работает, декларирует доступность и статус ноды переходит в
    `RUNNING` ([05-membership.md](05-membership.md) §2,
    [processes/enums.md](processes/enums.md) §1). До чтения постоянного серта
    агент НЕ работает и НЕ декларируется: граница доступа на временном серте —
    [07-api.md](07-api.md) §1; `/etcd/api/<id>` и `/etcd/instances/<id>`
    не пишутся, статус ноды не поднимается выше `PROVISIONING`; на этапе learner
    запросы по клиентскому сертификату отвергаются, пока не станет членом группы
    ([05-membership.md](05-membership.md) §2). Если
    ключ отсутствует, не парсится или не валиден — постоянный серт не
    применяется без фоллбэка на общий серт `/workers/api_tls/etcdnode` и без
    env-фоллбэка ([07-api.md](07-api.md) §3); `client_ca_pem` для доверия mTLS
    берётся из `/workers/api_tls/etcdnode` (или env-фоллбек
    `ETCDNODE_API_TLS_CLIENT_CA`). После переключения агент подтверждает креды
    (`ETCD_AUTHENTICATED`), пишет `/etcd/instances/<id>` и `/etcd/api/<id>`,
    и открывает гейт циклов.
  - `seed`: ожидание пароля от стартовой панели → member check → bootstrap auth →
    bootstrap-записи → переключение доверия API на CA контура → циклы
    ([processes/g-etcd-auth.md](processes/g-etcd-auth.md) §4); API на env-серте
    и env-фоллбек без изменений ([07-api.md](07-api.md) §3).
  - `external`: API на env-серте и env-фоллбек без изменений
    ([07-api.md](07-api.md) §3).
  Ошибка любого шага — fail-fast (supervisord перезапускает агента,
  `autorestart=true`).
- **Старт после готовности к работе**: ClaimStore ставит и продлевает
  lease-ключи `/etcd/instances/<id>` и `/etcd/api/<id>` (lease TTL 15 с,
  keepalive-цикл 5 с), пытается захватить единый лидер-клейм `/etcd/leader`
  (txn `version==0`, lease TTL 15 с) — только при подтверждённом локальном
  лидерстве etcd ([08-operability.md](08-operability.md) §1); для managed —
  только после переключения на постоянный серт (см. выше); API `:8080`
  поднимается на каждом агенте (для managed — сначала на временном env-серте);
  агент читает `/etcd/config` с localhost.
- **Лидер** исполняет состав/надзор, сопровождение сервисов
  ([processes/e-services.md](processes/e-services.md)), сверку/выпуск сертов
   API ([processes/f-api-tls.md](processes/f-api-tls.md)) и DR-слепки/
   обслуживание — под единым клейм-ключом `/etcd/leader`
   ([08-operability.md](08-operability.md) §1). Отдельных клеймов нет.
   Дополнительно под `/etcd/leader` (с cancellation-гвардом при потере
   лидерства) исполняются выравнивание воркеров
   ([processes/i-worker-reconcile.md](processes/i-worker-reconcile.md)) и
   формирование/запись отметок типа `etcdnode` процессом J
   ([processes/j-worker-coordination.md](processes/j-worker-coordination.md) §1).
   Приём heartbeat (`POST /api/s3worker/heartbeat`), вычисление статусов по
   давности отметок и выдача `GET /api/admin-panel/workers/{type}` — работа
   API-обработчиков на каждом агенте
   ([processes/j-worker-coordination.md](processes/j-worker-coordination.md) §1–§2),
   не прерываемая потерей `/etcd/leader`; статусы воркеров выводятся из
   давности отметок и от `/etcd/leader` не зависят
   ([12-worker-coordination.md](12-worker-coordination.md) §3).
   **Не-лидер** только продлевает lease, держит API и пытается перехватить
  лидерство ≤ TTL + тик (если локальный etcd — лидер etcd-кластера). Потеря
  лидерства (включая потерю локальным etcd лидерства etcd-кластера — клейм
  освобождается) прерывает все лидерские функции cancellation-гвардом.
- **Свой etcd недоступен**: тик работы не исполняет (warning); lease не
  продлевается и гаснет ≤ 15 с; статус `FAILED` умерший лидер не пишет —
  его пишет новый лидер первым же тиком.
- **Seed-режим**: агент seed работает как полноценный (API, ключи, лидерство,
   чтение `/etcd/config`); при выполнении условия вывода (валидная декларация
   `N>0`, лидер etcd есть, ровно N managed-членов voting по peer-URL
   `http://<name>:2380` со строгим форматом `<i>-<n>` и наличием в
   `/etcd/nodes/used/`, все `/etcd/nodes/<n>/state=RUNNING`; условие —
   [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md) §1) выводит
   себя: move-leader etcd (если seed — лидер etcd), `member remove`, self-stop
   контейнера через docker API. После завершения bootstrap-записей
   ([processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md) §0,
   [processes/g-etcd-auth.md](processes/g-etcd-auth.md) §4, включая
   `/settings/s3worker/etcd-backup/**`) и до вывода seed записывает только
   `ADMINPANEL_API__ENDPOINTS__0..N` декларации `adminpanel`
   ([00-etcd-contract.md](00-etcd-contract.md) §6.1); других ключей, кроме своих
   `instances`/`api` и bootstrap-записей, не пишет. Полный процесс — [processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md);
  сводка — [08-operability.md](08-operability.md) §7.
- **Остановка контейнера** (снос/замена узла, self-stop seed): lease истекают
  ≤ 15 с; лидерство и живость уходят без ручных шагов.
