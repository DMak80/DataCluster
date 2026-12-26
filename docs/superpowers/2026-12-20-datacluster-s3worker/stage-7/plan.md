# План канона этапа 7 — S3Worker и S3-кластеры

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) или superpowers:executing-plans. Шаги отмечены чекбоксами (`- [ ]`).

**Цель:** перенести и адаптировать канон `../pg/arch/s3-clusters/**` (10 файлов) и `../pg/arch/s3worker/**` (18 файлов) в `arch/` DataCluster как `arch/s3-clusters/**`, `arch/s3worker/**` (включая `processes/**`) и точечно добавить два компонента в корневой `arch/README.md` (уровень 1), без переписывания канона `arch/etcdnode/**` и `arch/adminpanel/**` этапа 1.

**Архитектура:** SPEC-FIRST, только `arch/`, никакого кода. Канон этапа 1 остаётся источником контрактов EtcdNode/AdminPanel; переносимый канон задаёт семантику S3Worker и S3-кластеров, ссылаясь строго иерархично внутри своей ветки.

**Спека:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§6, §8), черновик рядом `draft.md`.

## Чек-лист работы планировщика

- [ ] Прочитать обязательные документы и источники переноса
- [ ] Зафиксировать карту файлов и адаптаций
- [ ] Записать задачи исполнения (одна задача — один субагент)
- [ ] Записать порядок, таблицу «задача → файлы → зависимости» и граф
- [ ] Записать таблицу «пункт спеки → задача»
- [ ] Записать явные адаптации и правила ссылок/енумов/процессов
- [ ] Записать статические проверки, риски, откат, критерий приёмки

## Global Constraints (обязательны для каждой задачи)

- Рабочий контур: `.worktrees/feat-s3worker-stage-7` (ветка `feat-s3worker-stage-7`). Этап 7 меняет ТОЛЬКО `arch/README.md` (точечно, уровень 1), создаёт `arch/s3-clusters/**` (10 файлов) и `arch/s3worker/**` (18 файлов, включая `processes/**`). Канон `arch/etcdnode/**` и `arch/adminpanel/**` этапа 1 НЕ ПЕРЕПИСЫВАТЬ; код, тесты, спеку, `AGENTS.md`, `memory.md`, `docs/` вне собственного отчёта не трогать.
- **Зависимость от обновления канона EtcdNode (этапы 1 и 4):** в текущем worktree `arch/etcdnode/**` фиксирует предыдущий контракт (4 операции в `/api/s3worker/*`, один серверный серт на тип). Изменения контракта по спеке коммита `643d388` — `POST /api/s3worker/settings/delete`, `POST /api/s3worker/server-cert` с `{"instance":"<id>"}`, серверный серт для каждого контейнера отдельно и `items` в операциях панели — этап 7 НЕ вносит: они закреплены за этапами 1 и 4 и обновляются отдельно. Источник нового контракта для канона этапа 7 — актуальная спека `643d388` (§3.2–§3.3, §5.4); после приёмки обновлённого канона этапа 4 этап 7 сверяется с ним, не редактируя `arch/etcdnode/**`. До приёмки этапа 4 НЕ ссылаться на `arch/etcdnode/07-api.md` §2, `00-etcd-contract.md` §1/§2 и `processes/k-worker-server-cert.md` как на уже обновлённое единственное место этих трёх фактов.
- SPEC-FIRST: источник идеи — `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§6, §8 этап 7), `draft.md` рядом; источник переноса — `/Users/demakaev/ZCodeProject/pg/arch/s3-clusters/**` (10 файлов) и `/Users/demakaev/ZCodeProject/pg/arch/s3worker/**` (18 файлов). В канон переносится полный набор функций домена и воркера.
- Каждый процесс — ОТДЕЛЬНЫЙ файл `arch/s3worker/processes/**` со ВСЕМИ состояниями и переходами, со всеми условиями и нюансами; сводить процессы в общий файл запрещено. Каждая сущность с ограниченным набором состояний — ТАБЛИЦА ВСЕХ значений в `arch/s3worker/processes/enums.md`.
- Информация хранится ТОЛЬКО в одном месте: нужен факт из другого места — ссылка, а не копия. Единственные места фактов закреплены в таблице ниже.
- Ссылки строго иерархичны: уровень 1 `arch/README.md`; уровень 2 `arch/<component>/README.md`; уровень 3 `arch/<component>/<NN>-*.md` и `arch/<component>/enums.md` (если есть); уровень 4 `arch/<component>/processes/*.md`. Из документа разрешена ссылка ТОЛЬКО на родительский (уровнем выше), соседний (тот же уровень) и непосредственный дочерний (ровно одним уровнем ниже) документ; перешагивать через уровень запрещено. В переносимый канон НЕ ставить ссылок на `../pg/...`, `arch/etcdnode/**`, `arch/adminpanel/**`, `../OwnS3/**`, `../backups/**`, `../metrics/**`, `../synchronization/**`, `../roadmap/**`, `../operations/**`: имя нужного файла и раздел приводятся обычным текстом без markdown-ссылки.
- Язык документации — русский; идентификаторы ключей, операций, статусов, env-переменных и имен файлов — как в спеке и каноне этапа 1.
- План ≤ 1000 строк; в плане и каноне отсутствуют неопределённости и отложенные решения (проверка 3).
- Сборки и тесты кода НЕ требуются и не запускаются; проверки этапа — статические (§5). Все команды запускаются в фоне, полный вывод — в лог-файл, таймаут ≤ 30 с.

### Единственные места фактов (не дублировать)

| Факт | Единственное место |
|---|---|
| Состав ключей `/s3worker/**` (8 ключей) | `arch/etcdnode/12-worker-coordination.md` §4 (упомянуть именем файла и разделом в тексте, без ссылки вне иерархии) |
| Статусы воркера `ACTIVE`/`STALE`/`UNREACHABLE`, состояния выравнивания и координации | `arch/etcdnode/processes/enums.md` §10–§12; наблюдение гонки — `arch/etcdnode/12-worker-coordination.md` §3 |
| Отметки `/workers/coordination/<type>/heartbeats/<instance>`, `/workers/counts/<type>`, `/workers/api_tls/servers/<type>`, `/settings/s3worker/etcd-backup/**`, 9 API-операций EtcdNode (4 в `/api/admin-panel/*` + 5 в `/api/s3worker/*`), SAN и параметры сертов | для неизменной части — `arch/etcdnode/00-etcd-contract.md` §1, §2, §6.2, `07-api.md` §2, `11-workers.md` §5, `processes/k-worker-server-cert.md`; для `settings/delete`, `server-cert` с `{"instance":"<id>"}` и по-контейнерных сертов — спека `643d388` §3.2–§3.3, §5.4 (канон EtcdNode обновляется этапом 4) |
| Таблица ключей `/s3/clusters/<C>/` и канонические примеры значений | `arch/s3-clusters/02-keys.md` |
| Форматы и агрегаты `connectivity`/`sync` | `arch/s3-clusters/03-observation-statuses.md` |
| Форматы и семантика `/s3worker/**` (без списка ключей) | `arch/s3-clusters/08-coordination.md` |
| Все таблицы ограниченных перечислений S3Worker (состояния инстанса, кластера, `op` журнала) | `arch/s3worker/processes/enums.md` |
| Полная таблица прикладных операций API S3Worker | `arch/s3worker/07-api.md` |

## 1. Карта файлов и адаптаций

### 1.1. Карта файлов (29 файлов: 28 создать, 1 изменить)

Уровни: 1 — `arch/README.md`; 2 — `arch/s3-clusters/README.md`, `arch/s3worker/README.md`; 3 — `arch/s3-clusters/01`–`09`, `arch/s3worker/01`–`08`; 4 — `arch/s3worker/processes/*` (9 файлов).

| Файл | Действие | Источник переноса | Задача | Содержание и адаптация |
|---|---|---|---|---|
| `arch/README.md` | изменить | — | T1 | §1: два новых пункта `S3Clusters` и `S3Worker` со ссылками на их README (уровень 2); замена строки «Остальные модули … планируемые» |
| `arch/s3-clusters/README.md` | создать | `s3-clusters/README.md` | T2 | уровень 2: назначение домена, имена `<C>`/`<I>`, разделение ответственности, состав канона, свойства; убрать ссылки на `backups`, `synchronization`, `s3worker` за пределы уровня 2 |
| `arch/s3-clusters/01-transport.md` | создать | `s3-clusters/01-transport.md` | T2 | транспорт ТОЛЬКО через 5 операций `/api/s3worker/*` EtcdNode (`settings`, `settings/read`, `settings/delete`, `heartbeat`, `server-cert`), poll без watch; удалить `/v3/kv/*`, gRPC-gateway, прямой etcd |
| `arch/s3-clusters/02-keys.md` | создать | `s3-clusters/02-keys.md` | T2 | ключи `/s3/clusters/<C>/`, примеры, толерантность парсеров; `endpoints` — DNS-имена в единой сети вместо `host:port`; `etcd_backup=true` единственен и фиксирован; writers — только воркер через канал 3 |
| `arch/s3-clusters/03-observation-statuses.md` | создать | `s3-clusters/03-observation-statuses.md` | T3 | `connectivity` (`OK`/`DEGRADED`/`DOWN`) и `sync` (`SYNCED`/`LAGGING`/`DIVERGED`), агрегаты, границы зонда; единственное место форматов |
| `arch/s3-clusters/04-placement.md` | создать | `s3-clusters/04-placement.md` | T3 | хост = набор атрибутов, предикат, резолюция, анти-аффинити, смена привязки; Plain/single-host сегодня, multi-host — roadmap `t01` |
| `arch/s3-clusters/05-platform.md` | создать | `s3-clusters/05-platform.md` | T3 | ownS3 single-drive (`OWNS3_DATA_DIR=/data`), внешний `owns3:dev`, `S3Worker:Bucket` и `etcd-backups`, mesh, DNS-адресация `:9000` вместо host-портов и `AdvertisedHost` |
| `arch/s3-clusters/06-secrets.md` | создать | `s3-clusters/06-secrets.md` | T3 | root-пара, `backups`/`panel`, спец-пара `S3W_ETCD_BACKUP_*` (полнота / 422 / fail-fast), репликационный PKI, ротация, `OWNS3_REPLICATION_ADVERTISED_ENDPOINT` по DNS |
| `arch/s3-clusters/07-client-pool.md` | создать | `s3-clusters/07-client-pool.md` | T4 | пул = обычные S3-серверы, граница реализации; единственный потребитель домена в DataCluster — `EtcdBackupTargetResolver` (`arch/etcdnode/02-snapshots.md` §1, именем файла в тексте), PgWorker вне объёма |
| `arch/s3-clusters/08-coordination.md` | создать | `s3-clusters/08-coordination.md` | T4 | семантика и форматы `/s3worker/**` (lease, `work`, `portalloc`, `locks/portalloc`, `rotations`, `probes`, `instances`, `leader`, `claims`) БЕЗ повтора списка ключей; транспорт — `POST /api/s3worker/settings`, `.../settings/delete`; ключ `/s3worker/api/<id>` исключён, дискавери — `GET /api/admin-panel/workers/{type}` |
| `arch/s3-clusters/09-panel.md` | создать | `s3-clusters/09-panel.md` | T4 | проекция панели: мутации через API S3Worker, чтение домена через API EtcdNode, unknownKeys/parseError/`state`-семантика; без чтения `/s3worker/api/` |
| `arch/s3worker/README.md` | создать | `s3worker/README.md` | T5 | уровень 2: назначение, границы (единственный писатель домена через `/api/s3worker/*`, прямой etcd отсутствует), 8 функций, 3 канала, свойства; ссылки только на уровень 1/2/3 |
| `arch/s3worker/01-placement.md` | создать | `s3worker/01-placement.md` | T5 | docker-транспорт `docker.sock`, образ `owns3:dev`, контейнер `s3w-<C>-<I>`, volume, placement, единая сеть `/settings/docker/network`, DNS-адресация `:9000`, контейнеры воркера под управлением EtcdNode (`arch/etcdnode/11-workers.md` §5 текстом) |
| `arch/s3worker/02-cluster-lifecycle.md` | создать | `s3worker/02-cluster-lifecycle.md` | T5 | состояния кластера/инстанса, создание A, демонтаж B, надзор C, bucket'ы `S3Worker:Bucket` и `etcd-backups`; запись и удаление домена — через `/api/s3worker/settings` и `/api/s3worker/settings/delete` |
| `arch/s3worker/03-node-scaling.md` | создать | `s3worker/03-node-scaling.md` | T6 | добавление D и вывод E инстанса, применение ресурсов; гварды 1..9, один инстанс за тик, DNS-адреса |
| `arch/s3worker/04-security.md` | создать | `s3worker/04-security.md` | T6 | креды, спец-пара `S3W_ETCD_BACKUP_*`, PKI, env-доставка, ротация H; mTLS: клиентский серт из env `S3WORKER_API__TLS__CLIENT_*`, серверный — `POST /api/s3worker/server-cert`, главный CA только в etcd |
| `arch/s3worker/05-mesh-governance.md` | создать | `s3worker/05-mesh-governance.md` | T6 | deny-доведение, сверка target-записей, join/delete, изоляция deny; endpoint для join — DNS-имя в единой сети |
| `arch/s3worker/06-sync-probes.md` | создать | `s3worker/06-sync-probes.md` | T7 | периодический и внеплановый зонд F, connectivity/sync-половины, заявка `/s3worker/probes/<C>` |
| `arch/s3worker/07-api.md` | создать | `s3worker/07-api.md` | T7 | секция `/api/admin-panel/*` (12 операций по §1, включая `POST /api/seed/demo` за флагом `EnableSeedEndpoint`), `/healthz`, `/metrics`, mTLS CN `adminpanel`, валидация (`platform="owns3"`, 0..9, 409/422), серверный серт от EtcdNode, без host-публикаций |
| `arch/s3worker/08-operability.md` | создать | `s3worker/08-operability.md` | T7 | тик и классификация веток, идемпотентность, takeover, отказы, наблюдаемость, конфигурация (`S3Worker:Bucket`, `S3WORKER_API__TLS__CLIENT_*`, `S3W_ETCD_BACKUP_*`; без `S3Worker:Etcd`, `AdvertisedHost`, `PortRange`), риски |
| `arch/s3worker/processes/enums.md` | создать | `s3worker/processes/enums.md` | T8 | таблицы ВСЕХ значений: состояние инстанса (6), состояние кластера (4), `op` журнала (8) |
| `arch/s3worker/processes/a-provisioning.md` | создать | `s3worker/processes/a-provisioning.md` | T8 | процесс A: P0–P5, все состояния и переходы |
| `arch/s3worker/processes/b-deprovisioning.md` | создать | `s3worker/processes/b-deprovisioning.md` | T8 | процесс B: X0–X3, все состояния и переходы |
| `arch/s3worker/processes/c-node-supervisor.md` | создать | `s3worker/processes/c-node-supervisor.md` | T8 | процесс C: надзор, пересоздание, `UNREACHABLE`, `usage`, восстановление адреса |
| `arch/s3worker/processes/d-add-node.md` | создать | `s3worker/processes/d-add-node.md` | T9 | процесс D: D0–D7, все состояния и переходы |
| `arch/s3worker/processes/e-remove-node.md` | создать | `s3worker/processes/e-remove-node.md` | T9 | процесс E: E0–E6, гварды и переходы |
| `arch/s3worker/processes/f-sync-probe.md` | создать | `s3worker/processes/f-sync-probe.md` | T9 | процесс F: F0–F4, все состояния и переходы |
| `arch/s3worker/processes/g-mesh-governance.md` | создать | `s3worker/processes/g-mesh-governance.md` | T10 | процесс G: G1–G3, все состояния и переходы |
| `arch/s3worker/processes/h-credentials-rotator.md` | создать | `s3worker/processes/h-credentials-rotator.md` | T10 | процесс H: H0–H5, все состояния и переходы |

Итого: 28 новых файлов + 1 изменённый; ни один файл не закреплён более чем за одной задачей.

### 1.2. Явная фиксация адаптаций (обязательна для всех задач)

| # | Пункт спеки | Адаптация в каноне этапа 7 |
|---|---|---|
| A1 | §3.5, §6.1 | Транспорт всех записей/чтений/удалений домена `/s3/clusters/**`, `/s3worker/**` — ТОЛЬКО через `/api/s3worker/{settings,settings/read,settings/delete,heartbeat,server-cert}` EtcdNode (спека `643d388` §3.3; канон EtcdNode обновляется этапом 4). `POST /api/s3worker/settings/delete` принимает `{"prefixes":[...]}` → `{"deleted":<int>}`: удаление по точным префиксам (префикс, равный ключу, удаляет этот ключ), непустой массив, префиксы с ведущим `/` строго внутри `/s3/clusters/` и `/s3worker/`, любая невалидная запись отклоняет запрос целиком (400). Прямого etcd-клиента у S3Worker нет: ни `/v3/kv/*`, ни gRPC-gateway, ни etcd-кредов, ни `S3Worker:Etcd`. EtcdNode проверяет только границы префиксов и формат запроса, семантику задаёт воркер. Чтения домена — polling-опрос по префиксам без watch. |
| A2 | §3.5, §6.3 | Единая docker-сеть контура (`/settings/docker/network`), DNS-имена вместо host-портов и `AdvertisedHost`: `endpoints` = список `<dns-имя>:9000`, `OWNS3_REPLICATION_ADVERTISED_ENDPOINT` = `http://<dns-имя>:9000`. Host-публикаций API и инстансов нет. Ключ `/s3worker/api/<id>` и дискавери панели заменены `GET /api/admin-panel/workers/{type}`; `/s3worker/portalloc/<C>` и `/s3worker/locks/portalloc` сохраняют закрепление логического S3-порта `9000` и DNS-привязки инстанса, без host-портов. |
| A3 | §5 | Только отличия адаптации от канона этапа 1 (для неизменной части — `arch/etcdnode/00-etcd-contract.md` §1–§2, `07-api.md` §2, `09-api-sections.md` §2/§5, `11-workers.md` §5, `processes/k-worker-server-cert.md`; для по-контейнерных сертов — спека `643d388` §3.2, §5.4, **канон EtcdNode обновляется этапом 4**): клиентский серт S3Worker из env `S3WORKER_API__TLS__CLIENT_*`; серверный серт выпускается **для каждого контейнера воркера отдельно**, CN/SAN — сетевое имя именно этого контейнера; панель `POST`/`GET /api/admin-panel/workers/{type}/server-cert` получает `{"type","generated","items":[{"instance","generated","updated_unix"?}]}`, воркер забирает свой серт по `POST /api/s3worker/server-cert` с телом `{"instance":"<id>"}`; главный CA и параметры выпуска по правилу канона этапа 1, никому не отдаётся; серт панели из общего CA перевыпуска не требует; pg-механизмы серверного серта и env-фолбека не переносятся. |
| A4 | §6.2 | Спец-пара `S3W_ETCD_BACKUP_ACCESSKEY`/`S3W_ETCD_BACKUP_SECRETKEY` доставляется EtcdNode в env из `/settings/s3worker/etcd-backup/**`; полупара — fail-fast старта S3Worker, создание etcd-backup кластера без полной пары — 422. Заказ etcd-backup кластера — ручной через S3-раздел панели, без bootstrap-автоматики; `etcd_backup=true` единственен в `/s3/clusters/` (409 при коллизии), фиксируется при создании навсегда и не снимается. |
| A5 | §6.3 | Бакеты: `S3Worker:Bucket` — per-install на каждом инстансе ownS3, `etcd-backups` — на каждом инстансе etcd-backup кластера; идемпотентный `CreateBucket` root-кредом из `secrets`. |
| A6 | §6.3 | Инстанс — ownS3 single-drive (`OWNS3_DATA_DIR=/data`), внешний образ `owns3:dev` (собирается репозиторием `../OwnS3`, в DataCluster не собирается). Всё остальное по запуску ownS3 (монтирование `docker.sock`,placement, ресурсы, health, mesh-репликация) — по pg-канону. Контур Plain/single-host; multi-host — roadmap `t01`. |
| A7 | §4.4 | Координация: отметки `/workers/coordination/<type>/heartbeats/<instance>`, статусы `ACTIVE`/`STALE`/`UNREACHABLE`, наблюдение гонки за лидерство — по `arch/etcdnode/12-worker-coordination.md` §2–§3 и `arch/etcdnode/processes/enums.md` §10–§11, НЕ дублировать. Состав ключей `/s3worker/**` уже перечислен в `arch/etcdnode/12-worker-coordination.md` §4 — использовать его как единственное место списка ключей (упомянуть именем файла и разделом в тексте, без ссылки вне иерархии); в переносимом каноне дать только семантику и форматы, список НЕ дублировать. |
| A8 | §3.5 | Процессы S3Worker: каждый процесс в ОТДЕЛЬНОМ файле `arch/s3worker/processes/**` со ВСЕМИ состояниями и переходами; таблицы ВСЕХ значений ограниченных перечислений — в `processes/enums.md`; информация в одном месте без дублирования; ссылки строго иерархичны, внеиерархические ссылки на `../pg/...` и `arch/etcdnode/**` не ставить (упоминать именем файла текстом). |

Примечание к A1–A3: в переносимом каноне не приводить литералы `/v3/kv/`, `S3Worker:Etcd`, `AdvertisedHost`, `S3W_API_TLS_`, `/workers/api_tls/s3worker`, `S3Worker:Docker:PortRange` ни в предписании, ни в отрицании; вместо них писать «прямой etcd-клиент отсутствует», «хостовые публикации и внешний advertised-host не переносятся», «серверный серт воркера выдаёт EtcdNode». Это делает проверку 7 однозначной. Обороты «без …», «никаких …», «не переносятся» в шагах задач означают исключение соответствующих механизмов из канона, а не перенос их литералов в текст.

## 2. Задачи исполнения

Каждая задача — один законченный результат под ОДНОГО субагента за один заход. Общие требования — «Global Constraints» и «Явная фиксация адаптаций» (§1.2, A1–A8); в шагах задач они не пересказываются, а применяются к конкретным файлам. Команды проверки запускаются в фоне, полный вывод — в лог, таймаут ≤ 30 с.

### T1: Корневой `arch/README.md` (уровень 1)

**Цель:** точечно добавить в состав системы два новых компонента канона этапа 7 — `S3Clusters` и `S3Worker` — без переписывания существующих пунктов про EtcdNode, StartupPanel и AdminPanel.

**Файлы:**
- Modify: `arch/README.md` (только §1 «Состав»).

**Шаги:**
1. В §1 после пункта `AdminPanel` добавить два пункта:
   - `S3Clusters` — контракт домена `/s3/clusters/**` и координации `/s3worker/**`: ключи, статусы наблюдения, размещение, платформа ownS3, секреты, клиентская грань; единственный писатель домена — S3Worker, все записи/чтения идут через `/api/s3worker/*` EtcdNode; описание — ссылка `[s3-clusters/README.md](s3-clusters/README.md)`.
   - `S3Worker` — оркестратор S3-кластеров и инстансов ownS3: жизненный цикл, масштабирование, секреты и PKI, mesh, зонды, собственный HTTP API с mTLS, отдельные процессы; запускается EtcdNode по ветке «тип + количество»; описание — ссылка `[s3worker/README.md](s3worker/README.md)`.
2. Заменить последнее предложение §1 («Остальные модули … планируемые; документов-заглушек для них нет») на предложение о планируемых модулях вне объёма канона этапа 7 (управление кластерами данных, DR-домены), не создавая заглушек.
3. §2 «Правила канона» не менять.

**Критерий готовности:**
- `grep -nE 's3-clusters/README\.md|s3worker/README\.md' arch/README.md > /tmp/dc-t1.log 2>&1; echo EXIT=$? >> /tmp/dc-t1.log` → `EXIT=0`, ровно 2 строки ссылок уровня 2.
- `grep -nE '\]\([^)]*(/0[1-9]-|/processes/)' arch/README.md > /tmp/dc-t1-links.log 2>&1; echo EXIT=$? >> /tmp/dc-t1-links.log` → `EXIT=1` (markdown-ссылок на документы уровня 3/4 из уровня 1 нет; упоминания путей обычным текстом допустимы).
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** все остальные файлы `arch/**`, `docs/`, код, `AGENTS.md`, `memory.md`, канон этапа 1.

### T2: Контракт домена: README, транспорт, ключи `/s3/clusters/<C>/`

**Цель:** перенести базовый контракт домена s3-clusters с адаптацией транспорта под API-шлюз EtcdNode и DNS-адресацию.

**Файлы (создать):**
- `arch/s3-clusters/README.md`
- `arch/s3-clusters/01-transport.md`
- `arch/s3-clusters/02-keys.md`

**Interfaces:** Consumes — канон этапа 1 (только чтением), спека §1.2, §2, §3.5, §6.1, A1, A2, A4, A7; Produces — единственная таблица ключей `/s3/clusters/<C>/`, правило транспорта для всех остальных задач.

**Шаги:**
1. `README.md` (уровень 2): заголовок, ссылка на родителя `../README.md` и соседа уровня 2 `../s3worker/README.md` (EtcdNode и AdminPanel упомянуть обычным текстом без ссылок), таблица разделов `01`–`09` со ссылками на непосредственных детей; §1 «Назначение» (пул S3 для DR-слепков etcd, потребитель — `EtcdBackupTargetResolver` из файла `arch/etcdnode/02-snapshots.md` §1, текстом без ссылки); §2 «Имена» (`<C>` и `<I>` — `^[a-z][a-z0-9_]{0,62}$`, 0..9 инстансов, `orchestrator` зарезервировано); §3 «Разделение ответственности» (панель заявляет через API S3Worker, S3Worker исполняет и единственный писатель домена через `/api/s3worker/*`, EtcdNode — единственный прямой клиент etcd); §4 «Свойства» (poll без watch, декларативная модель, толерантность парсеров, гарантии от etcd и mesh).
2. `01-transport.md` (уровень 3): заголовок со ссылками на родителя `README.md` и соседей `02-keys.md`, `08-coordination.md`; §1 «Транспорт через EtcdNode» — 5 операций `/api/s3worker/settings`, `/api/s3worker/settings/read`, `/api/s3worker/settings/delete`, `/api/s3worker/heartbeat`, `/api/s3worker/server-cert` (спека `643d388` §3.3, текстом без ссылки; **канон EtcdNode обновляется этапом 4**, в текущем `arch/etcdnode/07-api.md` §2 эти операции ещё не все зафиксированы), mTLS CN `s3worker`, ключи и префиксы с ведущим `/` строго в пределах `/s3/clusters/` и `/s3worker/`, `settings/delete` удаляет по точным префиксам и возвращает `{"deleted":<int>}` (непустой массив, любая невалидная запись отклоняет запрос целиком — 400), EtcdNode проверяет только границы префиксов и формат, семантику задаёт воркер; §2 «Корневые префиксы» (`/s3/`, `/s3worker/`); §3 «Poll без watch» (тик воркера 5 с, чтение по точным префиксам, порядок по `Ordinal`, батч-запись атомарна). Явно зафиксировать отсутствие прямого etcd-клиента и etcd-кредов у воркера.
3. `02-keys.md` (уровень 3): заголовок со ссылками на родителя `README.md`, соседей `01-transport.md`, `03-observation-statuses.md`, `06-secrets.md`, `08-coordination.md`, дочерний уровень не требуется; §1 «Ключи» — полная таблица всех ключей `/s3/clusters/<C>/` из pg с адаптацией: `config` (`platform="owns3"`, `nodes` 0..9, `etcd_backup` единственен и фиксирован навсегда, `state` только у невыполненных заявок, writer — воркер через `/api/s3worker/settings` по заявке панели), `secrets`, `nodes/<I>/{placement,resources,state,placed_on,usage,pki}`, `links`, `denylist`, `pki/{ca,orchestrator}`, `endpoints` (DNS-имена `<dns-имя>:9000` в единой сети `/settings/docker/network`, без `AdvertisedHost` и host-портов); §2 «Канонические примеры» с обновлённым форматом `endpoints` (`"s3w-backups-east1:9000,s3w-backups-east2:9000"`) и примером `config` с `etcd_backup:true`; §3 «Толерантность парсеров» (неизвестные ключи и поля, битый JSON). Ссылки на документы `s3worker` уровня 3 допустимы как соседние (`../s3worker/03-node-scaling.md` и т. п.) либо заменены текстовым упоминанием.

**Критерий готовности:**
- `ls arch/s3-clusters/README.md arch/s3-clusters/01-transport.md arch/s3-clusters/02-keys.md > /tmp/dc-t2.log 2>&1; echo EXIT=$? >> /tmp/dc-t2.log` → `EXIT=0`, 3 файла.
- `grep -cE '^\| \`(config|secrets|nodes/<I>/placement|nodes/<I>/resources|nodes/<I>/state|nodes/<I>/placed_on|nodes/<I>/usage|nodes/<I>/pki|links|denylist|pki/ca|pki/orchestrator|endpoints)\` \|' arch/s3-clusters/02-keys.md >> /tmp/dc-t2.log 2>&1` → `13`.
- `grep -cE '/api/s3worker/settings|/api/s3worker/settings/delete|/api/s3worker/server-cert' arch/s3-clusters/01-transport.md >> /tmp/dc-t2.log 2>&1` → `≥ 3`.
- `grep -cE '/v3/kv/|AdvertisedHost' arch/s3-clusters/*.md >> /tmp/dc-t2.log 2>&1; echo EXIT=$? >> /tmp/dc-t2.log` → `EXIT=1` (вхождений нет; в тексте адаптации отсутствие этих механизмов формулировать без указанных литералов).
- Проверка 4 (без `--strict`, §5): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, остальные файлы `arch/s3-clusters/**` и `arch/s3worker/**`, код.

### T3: Семантика домена: статусы, размещение, платформа, секреты

**Цель:** перенести наблюдение, размещение, платформу и секреты домена с адаптацией под единую сеть и спец-пару etcd-backup.

**Файлы (создать):**
- `arch/s3-clusters/03-observation-statuses.md`
- `arch/s3-clusters/04-placement.md`
- `arch/s3-clusters/05-platform.md`
- `arch/s3-clusters/06-secrets.md`

**Interfaces:** Consumes — `02-keys.md` (T2), A1–A6; Produces — единственная таблица форматов `connectivity`/`sync`, платформа и бакеты для всех остальных задач.

**Шаги:**
1. `03-observation-statuses.md`: форматы `/s3/clusters/<C>/connectivity` (`OK|DEGRADED|DOWN`) и `/s3/clusters/<C>/sync` (`SYNCED|LAGGING|DIVERGED`), агрегаты, границы зонда, толерантность к новым полям; единственное место этих таблиц (в `processes/enums.md` не повторять).
2. `04-placement.md`: хост = набор атрибутов (`docker_host` для Plain, `swarm_node`/`swarm_labels` для Swarm как будущая ветка), предикат-селектор, резолюция (0 кандидатов — transient, несколько — least-loaded + tie-break по имени, `placed_on`), анти-аффинити автоматикой не вводится, смена привязки только выводом/добавлением; контур Plain/single-host, multi-host — roadmap `t01`.
3. `05-platform.md`: owns3 single-drive (`OWNS3_DATA_DIR=/data`), образ `owns3:dev` внешний из `../OwnS3` (текстом, не ссылкой), health `/healthz`, `GET /admin/storage`, физические удаления без versioning; bucket `S3Worker:Bucket` per-install на каждом инстансе и `etcd-backups` на каждом инстансе etcd-backup кластера, идемпотентный `CreateBucket`; mesh-репликация по `links`; §3 адресация — контейнерный S3-порт `9000`, DNS-имя в `/settings/docker/network`, `endpoints` и `OWNS3_REPLICATION_ADVERTISED_ENDPOINT` по DNS-имени, без host-портов и `AdvertisedHost`.
4. `06-secrets.md`: root-пара (`s3w-<C>-root`), access keys `backups` (read-write) и `panel` (read-only), генерация криптостойких 32-символьных значений; для etcd-backup кластера ключ `backups` подставляется из спец-пары env `S3W_ETCD_BACKUP_ACCESSKEY`/`S3W_ETCD_BACKUP_SECRETKEY` (из `/settings/s3worker/etcd-backup/**`, полупара — fail-fast старта воркера, создание без полной пары — 422, оператор парой не управляет); доставка в инстансы env, значения не попадают в логи/API/UI; отсутствие/битость `secrets` — отказ фазы без тихой перегенерации; ротация через `/s3worker/rotations/<C>`; PKI репликации (ECDSA P-256, бессрочные сертификаты, `OWNS3_REPLICATION_*`, advertised endpoint по DNS); доверие и границы (mTLS API воркера по общему CA, закрытые ключи доступны только воркеру и EtcdNode).

**Критерий готовности:**
- `ls arch/s3-clusters/03-observation-statuses.md arch/s3-clusters/04-placement.md arch/s3-clusters/05-platform.md arch/s3-clusters/06-secrets.md > /tmp/dc-t3.log 2>&1; echo EXIT=$? >> /tmp/dc-t3.log` → `EXIT=0`, 4 файла.
- `grep -cE '^\| \`(OK|DEGRADED|DOWN|SYNCED|LAGGING|DIVERGED)\` \|' arch/s3-clusters/03-observation-statuses.md >> /tmp/dc-t3.log 2>&1` → `6` (все 6 значений статусов в таблицах).
- `grep -cE 'S3Worker:Bucket|etcd-backups|OWNS3_DATA_DIR=/data|owns3:dev' arch/s3-clusters/05-platform.md >> /tmp/dc-t3.log 2>&1` → `≥ 4`.
- `grep -cE 'S3W_ETCD_BACKUP_ACCESSKEY|S3W_ETCD_BACKUP_SECRETKEY|422' arch/s3-clusters/06-secrets.md >> /tmp/dc-t3.log 2>&1` → `≥ 3`.
- `grep -cE 'AdvertisedHost|/v3/kv/' arch/s3-clusters/0[3-6]-*.md >> /tmp/dc-t3.log 2>&1; echo EXIT=$? >> /tmp/dc-t3.log` → `EXIT=1`.
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, файлы T2, T4–T10, код.

### T4: Клиентская грань, координация `/s3worker/**`, проекция панели

**Цель:** перенести семантику координационных ключей и проекцию панели без дублирования списка ключей из канона этапа 1.

**Файлы (создать):**
- `arch/s3-clusters/07-client-pool.md`
- `arch/s3-clusters/08-coordination.md`
- `arch/s3-clusters/09-panel.md`

**Interfaces:** Consumes — `02-keys.md`, `03-observation-statuses.md`, `06-secrets.md` (T2–T3), A1, A2, A7; Produces — семантика и форматы `/s3worker/**` для всех процессных задач.

**Шаги:**
1. `07-client-pool.md`: пул = набор обычных S3-серверов (запись «любой доступный», чтение по приоритетам, синхронизация — зона mesh и зонда); реализация: в DataCluster потребителем `config`/`endpoints`/`secrets` (ключ `backups`) является агент EtcdNode `EtcdBackupTargetResolver` (файл `arch/etcdnode/02-snapshots.md` §1, текстом без ссылки), PgWorker вне объёма; адреса — DNS-имена из `endpoints`, прямой etcd у потребителей отсутствует.
2. `08-coordination.md`: §1 «Семантика и форматы» — для каждого координационного компонента (`leader`, `claims/<C>`, `work/<C>`, `portalloc/<C>`, `locks/portalloc`, `instances/<id>`, `rotations/<C>`, `probes/<C>`) дать тип (lease TTL 15 с / обычный), формат значения, назначение и писателя; **СПИСОК КЛЮЧЕЙ НЕ ПРИВОДИТЬ** — в начале раздела обычным текстом указать: «Состав ключей `/s3worker/**` приведён в единственном месте — `arch/etcdnode/12-worker-coordination.md` §4»; `portalloc/<C>` хранит закрепление логического S3-порта `9000` и DNS-привязки инстанса без host-портов; координация воркеров (отметки, статусы, гонка за лидерство) — по `arch/etcdnode/12-worker-coordination.md` §2–§3 и `arch/etcdnode/processes/enums.md` §10–§11, текстом без ссылки и без повтора таблиц; §2 «Писатель и транспорт» — весь префикс пишет и очищает только S3Worker через `POST /api/s3worker/settings`, `POST /api/s3worker/settings/delete` и `POST /api/s3worker/heartbeat`, EtcdNode проверяет только границы префиксов; §3 «Исключённые ключи» — `/s3worker/api/<id>` не переносится, адрес и статус выдаёт `GET /api/admin-panel/workers/{type}`, серверный серт — EtcdNode; панель не читает координационные ключи напрямую.
3. `09-panel.md`: панель читает проекцию `/s3/clusters/**` и статусы/адреса воркеров через `/api/admin-panel/workers/{type}` EtcdNode; все мутации — через `/api/admin-panel/*` S3Worker; в etcd домена панель не пишет; unknownKeys-толерантность, parseError, `state`-семантика «отсутствие = Active».

**Критерий готовности:**
- `ls arch/s3-clusters/07-client-pool.md arch/s3-clusters/08-coordination.md arch/s3-clusters/09-panel.md > /tmp/dc-t4.log 2>&1; echo EXIT=$? >> /tmp/dc-t4.log` → `EXIT=0`, 3 файла.
- `grep -c 'arch/etcdnode/12-worker-coordination.md' arch/s3-clusters/08-coordination.md >> /tmp/dc-t4.log 2>&1` → `≥ 1`.
- `grep -cE '^\| \`/s3worker/(leader|claims/|work/|portalloc/|locks/|instances/|api/|rotations/|probes/)' arch/s3-clusters/*.md >> /tmp/dc-t4.log 2>&1; echo EXIT=$? >> /tmp/dc-t4.log` → `EXIT=1` (список ключей не продублирован).
- `grep -cE '^\| \`(ACTIVE|STALE|UNREACHABLE)\` \|' arch/s3-clusters/*.md >> /tmp/dc-t4.log 2>&1; echo EXIT=$? >> /tmp/dc-t4.log` → `EXIT=1`.
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, файлы T2, T3, T5–T10, код.

### T5: Компонент S3Worker: README, размещение, жизненный цикл кластера

**Цель:** описать компонент уровня 2 и первые две функции воркера под управление EtcdNode и единую сеть.

**Файлы (создать):**
- `arch/s3worker/README.md`
- `arch/s3worker/01-placement.md`
- `arch/s3worker/02-cluster-lifecycle.md`

**Interfaces:** Consumes — `s3-clusters/02-keys.md`, `04-placement.md`, `05-platform.md` (T2–T3), A1–A8; Produces — границы компонента, модель инстанса и ссылки на процессы A/B/C для задач T8–T10.

**Шаги:**
1. `README.md` (уровень 2): заголовок, ссылки на родителя `../README.md` и соседа уровня 2 `../s3-clusters/README.md` (EtcdNode и AdminPanel упомянуть обычным текстом без ссылок), таблица 8 функций `01`–`08` со ссылками на детей уровня 3; §1 «Назначение» (исполнительная сторона домена из `s3-clusters`); §2 «Обязанности и границы» (единственный писатель `/s3/clusters/**` и `/s3worker/**` через `/api/s3worker/*`, прямого etcd нет, запуск/останов контейнера воркера и серверный серт — EtcdNode, клиентский серт — из env); §3 таблица функций; §4 «Взаимодействие» — три канала (панель → EtcdNode количество/адреса/серт, панель → S3Worker `/api/admin-panel/*`, S3Worker → EtcdNode `/api/s3worker/*`), docker/ownS3, Prometheus; §5 «Свойства» (идемпотентность, journal-before-manipulations, декларативная модель, секреты/API в etcd, гарантии от etcd + mesh); Processes и enums — отдельные файлы уровня 4 (перечисление текстом, без ссылки с уровня 2 на уровень 4).
2. `01-placement.md`: docker-транспорт через `docker.sock` (без `S3W_DOCKER_TLS_*`/SSH в контуре Plain), конфиг без `S3Worker:Etcd`, `PortRange` и `AdvertisedHost`; инстанс `s3w-<C>-<I>` образа `owns3:dev`, `OWNS3_DATA_DIR=/data`, volume `s3w-<C>-<I>-data`, лимиты cpu/mem, `disk` инфо; placement-селекторы; §4 «Адресация» — контейнерный S3-порт `9000`, DNS-имя `s3w-<C>-<I>` в `/settings/docker/network`, закрепление в `/s3worker/portalloc/<C>` без host-портов, `endpoints` и `OWNS3_REPLICATION_ADVERTISED_ENDPOINT` по DNS; §5 «Сеть» — единая сеть контура; §6 «Инстансы самого воркера» — контейнер `s3worker-<n>` образа `datacluster/s3worker:dev` под управлением EtcdNode (`arch/etcdnode/11-workers.md` §5, текстом без ссылки), `docker.sock`, env клиентского серта `S3WORKER_API__TLS__CLIENT_*` и спец-пары `S3W_ETCD_BACKUP_*`, API `:8080` без host-публикации, серверный серт по `POST /api/s3worker/server-cert` с телом `{"instance":"<id>"}` (CN/SAN — сетевое имя именно этого контейнера; спека `643d388` §3.3, §5.4, канон EtcdNode обновляется этапом 4).
3. `02-cluster-lifecycle.md`: состояния кластера/инстанса со ссылкой на `processes/enums.md` (дочерний уровень 4); создание (A), демонтаж (B, сначала docker потом etcd, удаление `/s3/clusters/<C>/` и `/s3worker/*/<C>` через `POST /api/s3worker/settings/delete` по точным префиксам, включая удаление заявок и журналов), надзор (C), bucket'ы `S3Worker:Bucket` и `etcd-backups`; все операции чтения/записи/удаления домена — через `/api/s3worker/settings`, `/api/s3worker/settings/read` и `/api/s3worker/settings/delete`; томбстоуны не применяются.

**Критерий готовности:**
- `ls arch/s3worker/README.md arch/s3worker/01-placement.md arch/s3worker/02-cluster-lifecycle.md > /tmp/dc-t5.log 2>&1; echo EXIT=$? >> /tmp/dc-t5.log` → `EXIT=0`, 3 файла.
- `grep -cE '^\| .*\[[0-9][0-9]-[^]]+\.md\]\(' arch/s3worker/README.md >> /tmp/dc-t5.log 2>&1` → `8` (ровно 8 строк таблицы функций `01`–`08` со ссылками на документы уровня 3).
- `grep -cE '/settings/docker/network|S3WORKER_API__TLS__CLIENT_|S3W_ETCD_BACKUP_' arch/s3worker/01-placement.md >> /tmp/dc-t5.log 2>&1` → `≥ 3`.
- `grep -cE 'S3Worker:Bucket|etcd-backups|/api/s3worker/settings/delete|/api/s3worker/settings/read' arch/s3worker/02-cluster-lifecycle.md >> /tmp/dc-t5.log 2>&1` → `≥ 4`.
- `grep -cE 'AdvertisedHost|S3Worker:Etcd|S3W_API_TLS_|/s3worker/api/' arch/s3worker/*.md >> /tmp/dc-t5.log 2>&1; echo EXIT=$? >> /tmp/dc-t5.log` → `EXIT=1`.
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, `arch/s3-clusters/**`, файлы T6–T10, код.

### T6: Масштабирование, безопасность и доводка mesh

**Цель:** перенести функции масштабирования, секретов/mTLS и mesh-доводки с адаптацией сертификатов и DNS-адресов.

**Файлы (создать):**
- `arch/s3worker/03-node-scaling.md`
- `arch/s3worker/04-security.md`
- `arch/s3worker/05-mesh-governance.md`

**Interfaces:** Consumes — `01-placement.md`, `02-cluster-lifecycle.md` (T5), `06-secrets.md` (T3), A1–A8; Produces — правила ротации, mTLS-грани воркера и доводки mesh для задач T7–T10.

**Шаги:**
1. `03-node-scaling.md`: добавление (D) и вывод (E) инстанса, применение ресурсов; гварды уникальности имени, состава 1..9, «не последний инстанс» и живой RUNNING-ноды; один инстанс за тик; `endpoints`, `config.nodes` и `denylist` — только через `/api/s3worker/settings`; принципы — по соседним `02-cluster-lifecycle.md` и `s3-clusters/04-placement.md`.
2. `04-security.md`: креды клиентской грани (`ClusterSecretsStore` Ensure/TryRead/Rotate), спец-пара `S3W_ETCD_BACKUP_*` (полнота / fail-fast / 422);
   репликационный PKI, env-доставка, rolling-ротация H; §5 «Границы доверия» — только отличия адаптации от канона этапа 1 (для неизменной части — `arch/etcdnode/00-etcd-contract.md` §1–§2, `07-api.md` §2, `09-api-sections.md` §2/§5, `11-workers.md` §5, `processes/k-worker-server-cert.md`; для по-контейнерных сертов — спека `643d388` §3.2, §5.4, **канон EtcdNode обновляется этапом 4**): клиентский серт S3Worker из env `S3WORKER_API__TLS__CLIENT_*`, серверный серт — отдельно для каждого контейнера с CN/SAN его сетевого имени; панель инициирует/проверяет генерацию (`POST`/`GET /api/admin-panel/workers/{type}/server-cert`, ответ с `items`), воркер забирает по `POST /api/s3worker/server-cert` с `{"instance":"<id>"}`; главный CA, параметры выпуска и коды авторизации не пересказываются; серт панели из общего CA; pg-механизмы серверного серта и env-фолбека не переносятся.
3. `05-mesh-governance.md`: deny-доведение, сверка target-записей по `links`, join/delete, изоляция deny-инстанса; endpoint для join — DNS-имя инстанса в единой сети (`http://<dns>:9000`), без `AdvertisedHost` и host-портов; один инстанс/пара за тик.

**Критерий готовности:**
- `ls arch/s3worker/03-node-scaling.md arch/s3worker/04-security.md arch/s3worker/05-mesh-governance.md > /tmp/dc-t6.log 2>&1; echo EXIT=$? >> /tmp/dc-t6.log` → `EXIT=0`, 3 файла.
- `grep -cE 'S3WORKER_API__TLS__CLIENT_|/api/s3worker/server-cert|client_ca_key_pem|422|S3W_ETCD_BACKUP_' arch/s3worker/04-security.md >> /tmp/dc-t6.log 2>&1` → `≥ 5`.
- `grep -cE '/workers/api_tls/s3worker|S3W_API_TLS_|AdvertisedHost' arch/s3worker/0[3-5]-*.md >> /tmp/dc-t6.log 2>&1; echo EXIT=$? >> /tmp/dc-t6.log` → `EXIT=1`.
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, `arch/s3-clusters/**`, файлы T5, T7–T10, код.

### T7: Зонд, HTTP API и эксплуатация S3Worker

**Цель:** зафиксировать полную таблицу прикладных операций API воркера под mTLS и эксплуатационные правила без pg-механизмов прямого etcd и host-публикаций.

**Файлы (создать):**
- `arch/s3worker/06-sync-probes.md`
- `arch/s3worker/07-api.md`
- `arch/s3worker/08-operability.md`

**Interfaces:** Consumes — `03-node-scaling.md`, `04-security.md`, `05-mesh-governance.md` (T6), `s3-clusters/03-observation-statuses.md` (T3), A1–A8; Produces — единственная таблица 12 операций `/api/admin-panel/*`, конфигурация воркера для проверок A1/A3.

**Шаги:**
1. `06-sync-probes.md`: периодический (гейт `SyncIntervalSec`) и внеплановый зонд (`POST .../sync-probe` → `/s3worker/probes/<C>`), connectivity- и sync-половины по форматам `s3-clusters/03-observation-statuses.md`, бюджет `SyncMaxPages`, зонд ничего не настраивает; все записи статусов/заявок — через `/api/s3worker/settings`.
2. `07-api.md`: §1 «Приём мутаций» — полная таблица 12 операций секции `/api/admin-panel/*` из pg `s3worker/07-api.md` §1 (создание кластера, удаление `TO_REMOVE`, добавление инстанса, демонтаж инстанса, мутация ресурсов, замена `links`, `deny`, `allow`, заявка ротации, внеплановый зонд, `GET /api/config`, `POST /api/seed/demo` за флагом `EnableSeedEndpoint`), с теми же кодами ответов, записью/удалением домена через `/api/s3worker/settings` и `/api/s3worker/settings/delete`; открытые грани `GET /healthz`, `GET /metrics`; §2 «Аутентификация и TLS» — mTLS: клиентский серт панели CN `adminpanel` из общего CA, закрытый `/api/*` без серта — 401, чужой CN — 403; API `:8080` внутри `/settings/docker/network` без host-публикации; серверный серт выпускается для каждого контейнера отдельно, воркер запрашивает его по `POST /api/s3worker/server-cert` с `{"instance":"<id>"}`, панель проверяет/инициирует генерацию с `items` в ответе, серт панели не перевыпускается; §3 «Валидация» — имена, `platform="owns3"`, 0..9, `etcd_backup=true` единственен (409), спец-пара `S3W_ETCD_BACKUP_*` (полупара или отсутствие → 422), `links`, `placement`, `resources`; §4 «Адресация и дискавери» — панель берёт адрес из `GET /api/admin-panel/workers/{type}` EtcdNode, failover по списку адресов, `/s3worker/api/<id>` отсутствует; §5 «Потребители».
3. `08-operability.md`: §1 тик и классификация веток (A/B/H/C/D/E/G/F), чтение настроек из опросного кэша, полученного через `/api/s3worker/settings/read`, запись через `/api/s3worker/settings` и удаление ключей через `/api/s3worker/settings/delete`; §2 клэймы/идемпотентность/takeover; §3 надёжность; §4 наблюдаемость (`/healthz` с секцией доступности `/api/s3worker/*`, `/metrics`, журнал `/s3worker/work/<C>`); §5 конфигурация — `S3Worker:Bucket`, `S3Worker:Docker`, `S3Worker:Loops`, `S3Worker:OwnS3`, `S3Worker:Thresholds`, `S3Worker:Parallelism`, `S3Worker:Api`, env `S3WORKER_API__TLS__CLIENT_{CERT,KEY,CLIENT_CA_PEM}` и `S3W_ETCD_BACKUP_{ACCESSKEY,SECRETKEY}`, fail-fast полупары, получение серверного серта с `"instance":"<id>"` в том же разделе конфигурации; никаких `S3Worker:Etcd` и `S3W_API_TLS_*`; §6 риски (включая DR-окно спец-пары, единую сеть, отсутствие реплики при частичном `links`, ротацию PKI).

**Критерий готовности:**
- `ls arch/s3worker/06-sync-probes.md arch/s3worker/07-api.md arch/s3worker/08-operability.md > /tmp/dc-t7.log 2>&1; echo EXIT=$? >> /tmp/dc-t7.log` → `EXIT=0`, 3 файла.
- `grep -cE '^\| .*(POST|DELETE|PUT|GET) /api/' arch/s3worker/07-api.md >> /tmp/dc-t7.log 2>&1` → `≥ 12` (все операции таблицы §1).
- `grep -cE 'S3WORKER_API__TLS__CLIENT_|S3W_ETCD_BACKUP_|/api/s3worker/settings/read|/api/s3worker/settings/delete|GET /api/admin-panel/workers/\{type\}|"instance":"<id>"|items' arch/s3worker/07-api.md arch/s3worker/08-operability.md >> /tmp/dc-t7.log 2>&1` → `≥ 7`.
- `grep -cE 'AdvertisedHost|S3Worker:Etcd|S3W_API_TLS_|S3Worker:Docker:PortRange|/s3worker/api/' arch/s3worker/*.md >> /tmp/dc-t7.log 2>&1; echo EXIT=$? >> /tmp/dc-t7.log` → `EXIT=1`.
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, `arch/s3-clusters/**`, файлы T5, T6, T8–T10, код.

### T8: Перечисления и процессы A, B, C

**Цель:** зафиксировать единственные таблицы всех ограниченных перечислений и первые три отдельных процесса со всеми состояниями и переходами.

**Файлы (создать):**
- `arch/s3worker/processes/enums.md`
- `arch/s3worker/processes/a-provisioning.md`
- `arch/s3worker/processes/b-deprovisioning.md`
- `arch/s3worker/processes/c-node-supervisor.md`

**Interfaces:** Consumes — `01-placement.md`, `02-cluster-lifecycle.md` (T5), `04-security.md`, `05-mesh-governance.md` (T6), A1, A8; Produces — единственная таблица енумов и перечень всех 8 процессов для проверок 5–6.

**Шаги:**
1. `processes/enums.md` (уровень 4): заголовок со ссылками на документ уровня 3 своего компонента `../02-cluster-lifecycle.md` и на соседей уровня 4 `a-provisioning.md`…`h-credentials-rotator.md` (ссылка с уровня 4 на `../README.md` уровня 2 запрещена); §1 «Состояние инстанса» — полная таблица 6 значений `NOT_INITIALIZED`, `PROVISIONING`, `RUNNING`, `UNREACHABLE`, `REMOVING`, `TO_REMOVE` с описанием, писателем и выходами; §2 «Состояние кластера» — полная таблица 4 строк (отсутствует, `NOT_INITIALIZED`, `TO_REMOVE`, незнакомое значение); §3 «Журнал фаз (`op`)» — полная таблица 8 значений `provision`, `deprovision`, `supervise`, `add-node`, `remove-node`, `mesh-governance`, `sync-probe`, `rotate-secrets`; набор `phase` описан в каждом процессе, статусы `connectivity`/`sync` и статусы воркера `ACTIVE`/`STALE`/`UNREACHABLE` НЕ дублируются.
2. `processes/a-provisioning.md`: P0–P5 полностью по pg с адаптацией: запись/чтение домена — только через `/api/s3worker/settings` и `/api/s3worker/settings/read`, `endpoints` — DNS-имена `:9000`, `portalloc` — логический порт без host-публикации, `P1` проверяет полноту спец-пары `S3W_ETCD_BACKUP_*` (422 при создании кластера, защита вглубину), `P2` подставляет ключ `backups` из спец-пары, `P3` создаёт `S3Worker:Bucket` и `etcd-backups`; все состояния и переходы, waiting-фазы и отказы.
3. `processes/b-deprovisioning.md`: X0–X3 полностью по pg с адаптацией: снос docker-объектов и удаление префиксов `/s3/clusters/<C>/`, `/s3worker/{work,rotations,probes}/<C>` через `POST /api/s3worker/settings/delete` (точные префиксы, непустой массив, границы префиксов проверяет EtcdNode; томбстоуны не применяются), все состояния и переходы.
4. `processes/c-node-supervisor.md`: полные правила надзора по pg (снесённый/остановленный контейнер, расхождение лимитов, одно пересоздание за тик, `UNREACHABLE` без деструктива, слепая инспекция, отказ/битость `secrets`, сбор `usage`, переход в `RUNNING`, восстановление адреса по portalloc/inspect, нетронутые состояния), все состояния и переходы со ссылкой на соседа `enums.md`; чтение/запись — через `/api/s3worker/*`, адреса — DNS.

**Критерий готовности:**
- `ls arch/s3worker/processes/enums.md arch/s3worker/processes/a-provisioning.md arch/s3worker/processes/b-deprovisioning.md arch/s3worker/processes/c-node-supervisor.md > /tmp/dc-t8.log 2>&1; echo EXIT=$? >> /tmp/dc-t8.log` → `EXIT=0`, 4 файла.
- `grep -cE '^\| \`(NOT_INITIALIZED|PROVISIONING|RUNNING|UNREACHABLE|REMOVING|TO_REMOVE)\` \|' arch/s3worker/processes/enums.md >> /tmp/dc-t8.log 2>&1` → `6`; `grep -cE '^\| \`(provision|deprovision|supervise|add-node|remove-node|mesh-governance|sync-probe|rotate-secrets)\` \|' arch/s3worker/processes/enums.md >> /tmp/dc-t8.log 2>&1` → `8`.
- `{ for s in P0 P1 P2 P2.5 P3 P4 P5; do grep -Fq -e "$s" arch/s3worker/processes/a-provisioning.md || echo "MISSING:A:$s"; done; for s in X0 X1 X2 X3; do grep -Fq -e "$s" arch/s3worker/processes/b-deprovisioning.md || echo "MISSING:B:$s"; done; } > /tmp/dc-t8-steps.log 2>&1; echo EXIT=$? >> /tmp/dc-t8-steps.log; grep -c '^MISSING:' /tmp/dc-t8-steps.log >> /tmp/dc-t8-steps.log` → в логе `EXIT=0` и `0` (ни одной `MISSING:`).
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, `arch/s3-clusters/**`, файлы T5–T7, T9–T10, код.

### T9: Процессы D, E, F

**Цель:** перенести отдельные процессы добавления/вывода инстанса и зонда со всеми состояниями и переходами.

**Файлы (создать):**
- `arch/s3worker/processes/d-add-node.md`
- `arch/s3worker/processes/e-remove-node.md`
- `arch/s3worker/processes/f-sync-probe.md`

**Interfaces:** Consumes — `03-node-scaling.md`, `06-sync-probes.md`, `processes/enums.md` (T6–T8), A1, A2, A8; Produces — полные автоматы D/E/F.

**Шаги:**
1. `d-add-node.md`: D0–D7 по pg с адаптацией (заявка `NOT_INITIALIZED` приходит через API воркера и записывается в `/s3/clusters/<C>/` через `/api/s3worker/settings`; `portalloc` — логический порт `9000` и DNS; health-проба по DNS-имени `s3w-<C>-<I>:9000`; `endpoints` и `config.nodes` — через `/api/s3worker/settings`); все состояния, гварды 1..9, один инстанс за тик.
2. `e-remove-node.md`: E0–E6 по pg (гварды до деструктива, `REMOVING`, снос контейнера/volume, удаление ключей инстанса `nodes/<I>/…` и записи `portalloc` через `POST /api/s3worker/settings/delete`, `denylist`, RMW `endpoints` и `config.nodes` через `/api/s3worker/settings`); все состояния и переходы.
3. `f-sync-probe.md`: F0–F4 по pg (гейт `checked_unix`, адреса DNS из `portalloc`, connectivity/sync-половины, запись обеих половин только после успеха, снос заявки `/s3worker/probes/<C>` через `POST /api/s3worker/settings/delete` после успешной записи, `last_error`/счётчики); все состояния и переходы.

**Критерий готовности:**
- `ls arch/s3worker/processes/d-add-node.md arch/s3worker/processes/e-remove-node.md arch/s3worker/processes/f-sync-probe.md > /tmp/dc-t9.log 2>&1; echo EXIT=$? >> /tmp/dc-t9.log` → `EXIT=0`, 3 файла.
- `{ for s in D0 D1 D2 D3 D4 D5 D6 D7; do grep -Fq -e "$s" arch/s3worker/processes/d-add-node.md || echo "MISSING:D:$s"; done; for s in E0 E1 E2 E3 E4 E5 E6; do grep -Fq -e "$s" arch/s3worker/processes/e-remove-node.md || echo "MISSING:E:$s"; done; for s in F0 F1 F2 F3 F4; do grep -Fq -e "$s" arch/s3worker/processes/f-sync-probe.md || echo "MISSING:F:$s"; done; } > /tmp/dc-t9-steps.log 2>&1; echo EXIT=$? >> /tmp/dc-t9-steps.log; grep -c '^MISSING:' /tmp/dc-t9-steps.log >> /tmp/dc-t9-steps.log` → в логе `EXIT=0` и `0` (ни одной `MISSING:`).
- `grep -cE 'AdvertisedHost|host-порт' arch/s3worker/processes/[def]-*.md >> /tmp/dc-t9.log 2>&1; echo EXIT=$? >> /tmp/dc-t9.log` → `EXIT=1`.
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, `arch/s3-clusters/**`, файлы T1–T8, T10, код.

### T10: Процессы G, H

**Цель:** перенести отдельные процессы доводки mesh и ротации кредов со всеми состояниями и переходами.

**Файлы (создать):**
- `arch/s3worker/processes/g-mesh-governance.md`
- `arch/s3worker/processes/h-credentials-rotator.md`

**Interfaces:** Consumes — `05-mesh-governance.md`, `04-security.md`, `07-api.md`, `processes/enums.md` (T6–T8), A1, A8; Produces — полные автоматы G/H, завершающие полноту `processes/` (9 файлов).

**Шаги:**
1. `g-mesh-governance.md`: G1–G3 по pg (deny-доведение, сверка target-записей, join/delete, изоляция deny, фазы `idle`/`waiting-join`, отказ по инстансу с `last_error`, один инстанс/пара за тик), endpoint для join — DNS-имя в `/settings/docker/network`; источник истины читается через `/api/s3worker/settings/read`.
2. `h-credentials-rotator.md`: H0–H5 по pg (заявка `/s3worker/rotations/<C>`, эксклюзивная ветка тика, однократность перевыпуска по journal-маркеру, замена `secrets` целиком через `/api/s3worker/settings` с подстановкой `backups` из спец-пары `S3W_ETCD_BACKUP_*` для etcd-backup кластера, rolling по одному инстансу за тик, env-сверка по ПОЛНЫМ значениям, удаление заявки через `POST /api/s3worker/settings/delete`); все состояния и переходы, значения секретов в диагностику не попадают.

**Критерий готовности:**
- `ls arch/s3worker/processes/g-mesh-governance.md arch/s3worker/processes/h-credentials-rotator.md > /tmp/dc-t10.log 2>&1; echo EXIT=$? >> /tmp/dc-t10.log` → `EXIT=0`, 2 файла.
- `{ for s in G1 G2 G3; do grep -Fq -e "$s" arch/s3worker/processes/g-mesh-governance.md || echo "MISSING:G:$s"; done; for s in H0 H1 H2 H3 H4 H5; do grep -Fq -e "$s" arch/s3worker/processes/h-credentials-rotator.md || echo "MISSING:H:$s"; done; } > /tmp/dc-t10-steps.log 2>&1; echo EXIT=$? >> /tmp/dc-t10-steps.log; grep -c '^MISSING:' /tmp/dc-t10-steps.log >> /tmp/dc-t10-steps.log` → в логе `EXIT=0` и `0` (ни одной `MISSING:`).
- `grep -cE 'S3W_ETCD_BACKUP_|/api/s3worker/settings|/settings/docker/network' arch/s3worker/processes/[gh]-*.md >> /tmp/dc-t10.log 2>&1` → `≥ 3`.
- Проверка 4 (без `--strict`): `BAD_LINKS=0`, `EXIT=0`.

**Что НЕ трогать:** `arch/README.md`, `arch/etcdnode/**`, `arch/adminpanel/**`, `arch/s3-clusters/**`, файлы T1–T9, код.

## 3. Порядок, параллельность и граф зависимостей

Все 10 задач закреплены за непересекающимися множествами файлов (29 файлов, один писатель на файл): **по файлам зависимости отсутствуют**, поэтому план построен на максимальную параллельность. Все адаптации (A1–A8), список файлов и единственные места фактов зафиксированы выше до старта задач; каждая задача пишет только свои файлы и на чужие файлы смотрит только чтением на предмет согласованности, не подменяя факты. Проверка ссылок после каждой задачи запускается без `--strict` (допускаются ссылки на ещё не созданные файлы из «Карты файлов»), полная строгая проверка — после всех задач.

| Задача | Файлы (создать / изменить) | Зависимости по файлам | Логическая опора (чтение) | Волна |
|---|---|---|---|---|
| T1 | изменить `arch/README.md` | нет | карта файлов (T2, T5 создают README компонентов) | 1 |
| T2 | создать `arch/s3-clusters/README.md`, `01-transport.md`, `02-keys.md` | нет | канон этапа 1, спека §1.2/§2/§3.5/§6.1 | 1 |
| T3 | создать `arch/s3-clusters/03-observation-statuses.md`, `04-placement.md`, `05-platform.md`, `06-secrets.md` | нет | T2 (`02-keys.md`) | 2 |
| T4 | создать `arch/s3-clusters/07-client-pool.md`, `08-coordination.md`, `09-panel.md` | нет | T2, T3 (`02`, `03`, `06`) | 3 |
| T5 | создать `arch/s3worker/README.md`, `01-placement.md`, `02-cluster-lifecycle.md` | нет | T2, T3 (`02`, `04`, `05`) | 3 |
| T6 | создать `arch/s3worker/03-node-scaling.md`, `04-security.md`, `05-mesh-governance.md` | нет | T3 (`06`), T5 (`01`, `02`) | 4 |
| T8 | создать `arch/s3worker/processes/enums.md`, `a-provisioning.md`, `b-deprovisioning.md`, `c-node-supervisor.md` | нет | T3 (`05`), T5 (`01`, `02`), T6 (`04`, `05`) | 5 |
| T7 | создать `arch/s3worker/06-sync-probes.md`, `07-api.md`, `08-operability.md` | нет | T3 (`03`), T6 (`03`, `04`, `05`), T8 (имена енумов) | 6 |
| T9 | создать `arch/s3worker/processes/d-add-node.md`, `e-remove-node.md`, `f-sync-probe.md` | нет | T6 (`03`), T7 (`06`), T8 (`enums.md`) | 7 |
| T10 | создать `arch/s3worker/processes/g-mesh-governance.md`, `h-credentials-rotator.md` | нет | T6 (`04`, `05`), T7 (`07`), T8 (`enums.md`) | 7 |

Граф (по файлам — полный параллельный веер; стрелки показывают логическую опору при чтении, волны — рекомендуемый порядок запуска при ограничении «одновременно не больше двух-трёх задач»):

```text
[Канон этапа 1: arch/etcdnode/**, arch/adminpanel/** (read-only)]
[Спека §1–§6, §8 + pg/arch/s3-clusters/**, pg/arch/s3worker/** (read-only)]
        │
        ├─► T1  (arch/README.md) ──────────────────────────────────────────────┐
        ├─► T2 ──► T3 ──┬──► T4                                                 │
        │               └──► T5 ──► T6 ──► T8 ──► T7 ──┬──► T9                 │
        │                                               └──► T10               │
        │                                                                      │
        └─► по файлам T1–T10 попарно не пересекаются, запуск веером по волнам ──┤
                                                                               ▼
                                                     [Итоговые статические проверки §5: 1–9]
```

- Последовательно по волнам: `{T1, T2}` → `{T3}` → `{T4, T5}` → `{T6}` → `{T8}` → `{T7}` → `{T9, T10}` → итоговые проверки §5. Волны разведены строго по логической опоре по чтению: каждая задача получает на вход только уже созданные файлы.
- Параллельно внутри волны: не более трёх задач одновременно; при нехватке ресурса волны разворачиваются по одной, файловая независимость задач от этого не меняется.
- После каждой задачи — ревью задачи; после всех задач и итоговых проверок — ревью этапа (отчёты в `stage-7/review.md`, в коммиты не включаются).
- Смена общего контракта в этапе 7 не производится: `arch/etcdnode/**` и `arch/adminpanel/**` этап 7 не редактирует. Обновление канона EtcdNode под контракт `643d388` (`POST /api/s3worker/settings/delete`, по-контейнерные серверные серты, `items` в операциях панели) закреплено за этапами 1 и 4 и выполняется отдельно; канон этапа 7 пишется по актуальной спеке `643d388` и подлежит сверке с обновлённым каноном этапа 4 после его приёмки (R9).

## 4. Покрытие спеки

| Пункт спеки | Требование к канону этапа 7 | Задача |
|---|---|---|
| §1.2 (в части канона этапа 7) | Полный перенос S3Worker и доменов `/s3/clusters/**`, `/s3worker/**` (ядро, инстансы, секреты, бакеты, API; mesh, links, deny-list; зонды, масштабирование, ротация), платформа ownS3, внешний `owns3:dev`; Docker-доступ через `docker.sock`, единая сеть, бакеты `S3Worker:Bucket` и `etcd-backups`; обновление `arch/` под контракты | T1–T10 (канон этапа 7 целиком) |
| §2 п. 1–2, 4–10 | Граница переноса, три канала, EtcdNode — единственный прямой клиент etcd, ручной etcd-backup кластер, выравнивание «тип + количество», общая координация, единый CA/mTLS, единая сеть, пер-инсталл и etcd-слепковый бакеты | T1, T2, T4, T5, T6, T7, T8 |
| §3.3 | Пять операций `/api/s3worker/*` EtcdNode (канал 3): `settings`, `settings/read`, `settings/delete` (`{"prefixes":[...]}` → `{"deleted":<int>}`, удаление по точным префиксам, 400 при невалидной записи), `heartbeat`, `server-cert` с `{"instance":"<id>"}`; EtcdNode проверяет только границы префиксов и формат, семантику задаёт воркер | T2 (`01-transport.md`, `02-keys.md`), T3 (`06-secrets.md`), T4 (`08-coordination.md`), T5 (`02-cluster-lifecycle.md`), T7 (`08-operability.md`), T8–T10 (процессы) |
| §3.4 | Собственный HTTP API S3Worker: секция `/api/admin-panel/*` (12 прикладных операций, включая `POST /api/seed/demo` за флагом `EnableSeedEndpoint`), `/healthz`, `/metrics`, mTLS CN `adminpanel`, валидация (`owns3`, 0..9, 409/422, links, placement, resources), запись и удаление домена через канал 3, адрес из канала 1 | T7 (`07-api.md`), T5 (`README.md`), T6 (`04-security.md`), T8–T10 (процессы) |
| §3.5 | Адаптация pg-канона: транспорт домена только через `/api/s3worker/*`, перенос автоматов процессами, DNS-имена вместо host-портов и `AdvertisedHost`, отказ от `/s3worker/api/<id>` и дискавери в пользу `GET /api/admin-panel/workers/{type}`, серверный серт выпускает EtcdNode | T2 (`01-transport.md`, `02-keys.md`), T3 (`05-platform.md`), T4 (`08-coordination.md`), T5 (`01-placement.md`), T6 (`04-security.md`), T7 (`07-api.md`, `08-operability.md`), T8–T10 |
| §4.4 | Общий механизм координации: отметки, статусы `ACTIVE`/`STALE`/`UNREACHABLE`, наблюдение гонки за лидерство без привязки к лидерству etcd, единственный список ключей `/s3worker/**` в `arch/etcdnode/12-worker-coordination.md` §4 (не дублировать), семантика/форматы в переносимом каноне | T4 (`08-coordination.md`, `09-panel.md`), T5 (`README.md`), T7 (`08-operability.md`), T9 (`f-sync-probe.md`) |
| §5 п. 1–6 | mTLS на всех гранях, главный CA только в etcd и только EtcdNode, клиентский серт S3Worker из env, серверный серт **для каждого контейнера отдельно** (CN/SAN — сетевое имя этого контейнера): панель `POST`/`GET /api/admin-panel/workers/{type}/server-cert` с `items`, воркер `POST /api/s3worker/server-cert` с `{"instance":"<id>"}`, доверие к серту панели без перевыпуска | T5 (`01-placement.md` §6), T6 (`04-security.md` §5), T7 (`07-api.md` §2, `08-operability.md`), T3 (`06-secrets.md`) |
| §6.1 | Полный набор функций домена `/s3/clusters/<C>/`, жизненный цикл, инстансы ownS3, секреты, mesh, зонды, масштабирование, наблюдаемость, толерантность парсеров; все записи/чтения через `/api/s3worker/*`, EtcdNode не подменяет семантику | T2, T3, T4, T5, T6, T7, T8, T9, T10 |
| §6.2 | Ручной заказ etcd-backup кластера, `etcd_backup=true` единственен и фиксирован навсегда, спец-пара `S3W_ETCD_BACKUP_*` (полупара — fail-fast старта, создание без полной пары — 422), бакет `etcd-backups` на каждом инстансе, потребитель `EtcdBackupTargetResolver` | T2 (`02-keys.md`), T3 (`06-secrets.md`, `05-platform.md`), T4 (`07-client-pool.md`), T6 (`04-security.md`), T7 (`07-api.md`), T8 (`a-provisioning.md`), T10 (`h-credentials-rotator.md`) |
| §6.3 | Бакеты `S3Worker:Bucket` и `etcd-backups`; ownS3 single-drive (`OWNS3_DATA_DIR=/data`), внешний `owns3:dev`, остальное запуска по pg-канону; единая сеть `/settings/docker/network`, DNS-имена, Plain/single-host, multi-host — roadmap t01 | T3 (`05-platform.md`), T4 (`08-coordination.md`), T5 (`01-placement.md`, `02-cluster-lifecycle.md`), T6 (`05-mesh-governance.md`) |
| §8 этап 7 | Канон S3-домена и S3Worker: перенос и адаптация 28 файлов + точечное добавление в `arch/README.md`; этап 1 не переписывается | T1–T10 |

## 5. Статические проверки (п. 5 флоу)

Все команды выполняются из корня worktree `.worktrees/feat-s3worker-stage-7` **только в фоне** (`run_in_background: true`), полный вывод перенаправляется в лог-файл (`> /tmp/... 2>&1`), таймаут каждой команды ≤ 30 с. Сборки и тесты кода не запускаются. Проверки 1–9 выполняются после всех задач T1–T10; проверка 4 дополнительно запускается после каждой задачи без `--strict` (пропускаются ссылки на ещё не созданные файлы из «Карты файлов»), после всех задач — с `--strict`.

### Подготовка (до старта T1): создание скрипта проверки 4

Скрипт создаётся ОДИН раз до первой задачи T1, чтобы вызов проверки 4 после каждой задачи был буквально исполнимым; затем используется и в итоговой проверке 4 с `--strict`.

```bash
cat > /tmp/dc-stage7-links.py <<'PY'
import os, re, sys
ROOT, ARCH = ".", "arch"
strict = "--strict" in sys.argv
future = {
    "arch/README.md",
    "arch/s3-clusters/README.md",
    "arch/s3-clusters/01-transport.md", "arch/s3-clusters/02-keys.md",
    "arch/s3-clusters/03-observation-statuses.md", "arch/s3-clusters/04-placement.md",
    "arch/s3-clusters/05-platform.md", "arch/s3-clusters/06-secrets.md",
    "arch/s3-clusters/07-client-pool.md", "arch/s3-clusters/08-coordination.md",
    "arch/s3-clusters/09-panel.md",
    "arch/s3worker/README.md",
    "arch/s3worker/01-placement.md", "arch/s3worker/02-cluster-lifecycle.md",
    "arch/s3worker/03-node-scaling.md", "arch/s3worker/04-security.md",
    "arch/s3worker/05-mesh-governance.md", "arch/s3worker/06-sync-probes.md",
    "arch/s3worker/07-api.md", "arch/s3worker/08-operability.md",
    "arch/s3worker/processes/enums.md",
    "arch/s3worker/processes/a-provisioning.md", "arch/s3worker/processes/b-deprovisioning.md",
    "arch/s3worker/processes/c-node-supervisor.md", "arch/s3worker/processes/d-add-node.md",
    "arch/s3worker/processes/e-remove-node.md", "arch/s3worker/processes/f-sync-probe.md",
    "arch/s3worker/processes/g-mesh-governance.md", "arch/s3worker/processes/h-credentials-rotator.md",
}
def level(path):
    rel = os.path.relpath(path, ARCH)
    parts = rel.split(os.sep)
    if rel == "README.md": return 1
    if len(parts) == 2 and parts[1] == "README.md": return 2
    if len(parts) == 2 and re.match(r"^\d\d-", parts[1]): return 3
    if len(parts) == 2 and parts[1] == "enums.md": return 3
    if len(parts) == 3 and parts[1] == "processes" and parts[2].endswith(".md"): return 4
    if len(parts) == 2 and parts[0] == "roadmap" and parts[1].endswith(".md"): return 3
    return None
files = []
for dp, _, ns in os.walk(ARCH):
    for n in ns:
        if n.endswith(".md"): files.append(os.path.join(dp, n))
files.sort()
errors, deferred, links = [], [], 0
for f in files:
    lv = level(f)
    if lv is None:
        errors.append("УРОВЕНЬ: " + os.path.relpath(f, ROOT)); continue
    text = open(f, encoding="utf-8").read()
    for m in re.finditer(r"\[[^\]]*\]\(([^)]+)\)", text):
        tgt = m.group(1).split("#", 1)[0].strip()
        if not tgt or "://" in tgt or tgt.startswith("mailto:"): continue
        full = os.path.normpath(os.path.join(os.path.dirname(f), tgt))
        if not full.startswith(ARCH + os.sep) and full != ARCH:
            errors.append("ВНЕ_КАНОНА: %s -> %s" % (os.path.relpath(f, ROOT), tgt)); continue
        links += 1
        if not os.path.isfile(full):
            if not strict and full in future:
                deferred.append((os.path.relpath(f, ROOT), tgt)); continue
            errors.append("БИТАЯ_ССЫЛКА: %s -> %s" % (os.path.relpath(f, ROOT), tgt)); continue
        tlv = level(full)
        if tlv is None or abs(tlv - lv) > 1:
            errors.append("ИЕРАРХИЯ: %s (ур.%s) -> %s (ур.%s)" % (os.path.relpath(f, ROOT), lv, tgt, tlv))
print("Файлов: %d, ссылок внутри arch: %d, DEFERRED=%d, BAD_LINKS=%d" % (len(files), links, len(deferred), len(errors)))
for e in errors: print("  " + e)
sys.exit(1 if errors else 0)
PY
```

Ожидаемо: `EXIT=0`, файл `/tmp/dc-stage7-links.py` создан до старта T1.

### Проверка 1. Состав файлов и untouched-канон этапа 1

```bash
git status --porcelain -uall > /tmp/dc-stage7-gate1-raw.log 2>&1; echo GIT_EXIT=$? > /tmp/dc-stage7-gate1-git.log
awk '!/^.. docs\/superpowers\/2026-12-20-datacluster-s3worker\/stage-7\//' /tmp/dc-stage7-gate1-raw.log > /tmp/dc-stage7-gate1.log
{
  git diff --name-status HEAD -- arch/ | awk '$1=="A" && $2 ~ /^arch\// {print "NEW", $2}'
  git ls-files --others --exclude-standard -- arch/ | awk '{print "NEW", $0}'
  git diff --name-status HEAD -- arch/README.md | awk '$1=="M" && $2=="arch/README.md" {print "MOD", $2}'
} > /tmp/dc-stage7-gate1-arch.log 2>&1
grep -c '^NEW arch/' /tmp/dc-stage7-gate1-arch.log > /tmp/dc-stage7-gate1-count.log 2>&1
grep -c '^MOD arch/README.md$' /tmp/dc-stage7-gate1-arch.log >> /tmp/dc-stage7-gate1-count.log 2>&1
{ git status --porcelain -uall; git diff --name-only HEAD; } | grep -nE '(^.. |^)(src/|tests/|spec\.md|AGENTS\.md|memory\.md|arch/etcdnode/|arch/adminpanel/)' > /tmp/dc-stage7-gate1-forbidden.log 2>&1; echo FORBIDDEN_EXIT=$? >> /tmp/dc-stage7-gate1-forbidden.log
git diff --exit-code HEAD -- arch/etcdnode arch/adminpanel > /tmp/dc-stage7-gate1-stage1.log 2>&1; echo STAGE1_EXIT=$? >> /tmp/dc-stage7-gate1-stage1.log
```

Ожидаемо: `/tmp/dc-stage7-gate1-git.log` содержит `GIT_EXIT=0`; в `/tmp/dc-stage7-gate1.log` все нескоммиченные строки статуса вне каталога `docs/superpowers/2026-12-20-datacluster-s3worker/stage-7/` (`plan.md`, `lead-log.md`, `review*.md`, логи проверок исключены; при полностью нескоммиченном этапе — ровно 29 строк: `28` `?? arch/...` + `1` ` M arch/README.md`); в `/tmp/dc-stage7-gate1-count.log` строки `28` и `1` — счётчики строятся относительно базового `HEAD` (`git diff --name-status HEAD` + `git ls-files --others --exclude-standard`), поэтому коммиты задач гейт не ломают; `/tmp/dc-stage7-gate1-forbidden.log` содержит только `FORBIDDEN_EXIT=1`; `/tmp/dc-stage7-gate1-stage1.log` содержит только `STAGE1_EXIT=0`.

### Проверка 2. Объём плана

```bash
wc -l docs/superpowers/2026-12-20-datacluster-s3worker/stage-7/plan.md > /tmp/dc-stage7-gate2.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate2.log
```

Ожидаемо: `EXIT=0`, число строк ≤ 1000.

### Проверка 3. Отсутствие неопределённостей

```bash
grep -nEi '[T]BD|[T]ODO|разо[б]раться по месту|пр[и]мерно|пр[и] необходимости' arch/README.md arch/s3-clusters/*.md arch/s3worker/*.md arch/s3worker/processes/*.md docs/superpowers/2026-12-20-datacluster-s3worker/stage-7/plan.md > /tmp/dc-stage7-gate3.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate3.log
```

Ожидаемо: `EXIT=1`, в логе только строка `EXIT=1` (совпадений нет; квадратные скобки исключают саму строку команды из совпадений).

### Проверка 4. Строгая иерархичность и существование ссылок

После каждой задачи: `python3 /tmp/dc-stage7-links.py > /tmp/dc-stage7-gate4.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate4.log` → `BAD_LINKS=0`, `EXIT=0` (`DEFERRED` содержит только ещё не созданные файлы из «Карты файлов»). После всех задач: `python3 /tmp/dc-stage7-links.py --strict > /tmp/dc-stage7-gate4-strict.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate4-strict.log` → `DEFERRED=0`, `BAD_LINKS=0`, `EXIT=0`.

```bash
python3 /tmp/dc-stage7-links.py > /tmp/dc-stage7-gate4.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate4.log
python3 /tmp/dc-stage7-links.py --strict > /tmp/dc-stage7-gate4-strict.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate4-strict.log
```

Ожидаемо: в `/tmp/dc-stage7-gate4.log` (нестрогий, после каждой задачи) `BAD_LINKS=0`, `EXIT=0`, `DEFERRED` содержит только ещё не созданные файлы из «Карты файлов»; в `/tmp/dc-stage7-gate4-strict.log` (после всех задач) `EXIT=0`, `Файлов: 67` (39 существующих + 28 новых), `DEFERRED=0`, `BAD_LINKS=0` (битых ссылок, перешагиваний через уровень, ссылок вне `arch/` нет). Допустимо также запустить подготовленный лидом `/tmp/stage-7-check-canon.py` с тем же ожидаемым результатом.

### Проверка 5. Таблицы ВСЕХ значений перечислений и отсутствие дублей

```bash
awk '/^## 1\./,/^## 2\./' arch/s3worker/processes/enums.md | grep -cE '^\| `(NOT_INITIALIZED|PROVISIONING|RUNNING|UNREACHABLE|REMOVING|TO_REMOVE)` \|' > /tmp/dc-stage7-gate5.log 2>&1
awk '/^## 2\./,/^## 3\./' arch/s3worker/processes/enums.md | grep -cE '^\| (отсутствует|`NOT_INITIALIZED`|`TO_REMOVE`|незнакомое)' >> /tmp/dc-stage7-gate5.log 2>&1
awk '/^## 3\./{f=1} f' arch/s3worker/processes/enums.md | grep -cE '^\| `(provision|deprovision|supervise|add-node|remove-node|mesh-governance|sync-probe|rotate-secrets)` \|' >> /tmp/dc-stage7-gate5.log 2>&1
for f in arch/s3-clusters/*.md arch/s3worker/*.md arch/s3worker/processes/*.md; do if [ "$f" != arch/s3worker/processes/enums.md ]; then c=$(grep -cE '^\| `(NOT_INITIALIZED|PROVISIONING|RUNNING|UNREACHABLE|REMOVING|TO_REMOVE)` \|' "$f"); if [ "$c" -gt 0 ]; then echo "DUP:$f:$c"; fi; fi; done >> /tmp/dc-stage7-gate5.log 2>&1
echo EXIT=$? >> /tmp/dc-stage7-gate5.log
```

Ожидаемо: `EXIT=0`; первые три строки — `6`, `4`, `8`; ни одной строки `DUP:` (единственная таблица состояний инстанса — `processes/enums.md` §1).

### Проверка 6. Полнота файлов процессов

```bash
ls arch/s3worker/processes/*.md > /tmp/dc-stage7-gate6.log 2>&1
grep -cE '^\| `(provision|deprovision|supervise|add-node|remove-node|mesh-governance|sync-probe|rotate-secrets)` \|' arch/s3worker/processes/enums.md >> /tmp/dc-stage7-gate6.log 2>&1
{
  for s in P0 P1 P2 P2.5 P3 P4 P5; do grep -Fq -e "$s" arch/s3worker/processes/a-provisioning.md || echo "MISSING:A:$s"; done
  for s in X0 X1 X2 X3; do grep -Fq -e "$s" arch/s3worker/processes/b-deprovisioning.md || echo "MISSING:B:$s"; done
  for s in D0 D1 D2 D3 D4 D5 D6 D7; do grep -Fq -e "$s" arch/s3worker/processes/d-add-node.md || echo "MISSING:D:$s"; done
  for s in E0 E1 E2 E3 E4 E5 E6; do grep -Fq -e "$s" arch/s3worker/processes/e-remove-node.md || echo "MISSING:E:$s"; done
  for s in F0 F1 F2 F3 F4; do grep -Fq -e "$s" arch/s3worker/processes/f-sync-probe.md || echo "MISSING:F:$s"; done
  for s in G1 G2 G3; do grep -Fq -e "$s" arch/s3worker/processes/g-mesh-governance.md || echo "MISSING:G:$s"; done
  for s in H0 H1 H2 H3 H4 H5; do grep -Fq -e "$s" arch/s3worker/processes/h-credentials-rotator.md || echo "MISSING:H:$s"; done
} > /tmp/dc-stage7-gate6-steps.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate6-steps.log; grep -c '^MISSING:' /tmp/dc-stage7-gate6-steps.log >> /tmp/dc-stage7-gate6-steps.log
```

Ожидаемо: `/tmp/dc-stage7-gate6.log` — 9 имён файлов (`enums.md` + `a`–`h`) и строка `8`; `/tmp/dc-stage7-gate6-steps.log` — `EXIT=0` и `0` (ни одной `MISSING:`).

### Проверка 7. Адаптации: запреты и обязательные литералы

```bash
{
  for s in '/v3/kv/' 'S3Worker:Etcd' 'AdvertisedHost' 'S3W_API_TLS_' '/workers/api_tls/s3worker' 'S3Worker:Docker:PortRange'; do grep -Fq -e "$s" arch/s3-clusters/*.md arch/s3worker/*.md arch/s3worker/processes/*.md && echo "FORBIDDEN:$s"; done
  for s in '/api/s3worker/settings' '/api/s3worker/settings/read' '/api/s3worker/settings/delete' '"deleted":<int>' '/api/s3worker/heartbeat' '/api/s3worker/server-cert' '"instance":"<id>"' '"items"' '/settings/docker/network' 'S3WORKER_API__TLS__CLIENT_CERT' 'S3WORKER_API__TLS__CLIENT_KEY' 'S3WORKER_API__TLS__CLIENT_CA_PEM' 'S3W_ETCD_BACKUP_ACCESSKEY' 'S3W_ETCD_BACKUP_SECRETKEY' 'S3Worker:Bucket' 'etcd-backups' 'owns3:dev' 'OWNS3_DATA_DIR=/data' 'GET /api/admin-panel/workers/{type}' 'POST /api/seed/demo' '422' '409'; do grep -Fq -e "$s" arch/s3-clusters/*.md arch/s3worker/*.md arch/s3worker/processes/*.md || echo "MISSING:$s"; done
} > /tmp/dc-stage7-gate7.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate7.log; grep -cE '^(FORBIDDEN|MISSING):' /tmp/dc-stage7-gate7.log >> /tmp/dc-stage7-gate7.log
```

Ожидаемо: `EXIT=0` и `0` (ни одной `FORBIDDEN:`, ни одной `MISSING:`). Запрещённые литералы не приводятся в каноне ни в предписании, ни в отрицании (см. примечание к A1–A3).

### Проверка 8. Единственное место списка ключей `/s3worker/**` и статусов воркера

```bash
grep -nE '^\| `/s3worker/(leader|claims/|work/|portalloc/|locks/|instances/|api/|rotations/|probes/)' arch/s3-clusters/*.md arch/s3worker/*.md arch/s3worker/processes/*.md > /tmp/dc-stage7-gate8.log 2>&1; echo LIST_EXIT=$? >> /tmp/dc-stage7-gate8.log
grep -nE '^\| `(ACTIVE|STALE|UNREACHABLE)` \|' arch/s3-clusters/*.md arch/s3worker/*.md >> /tmp/dc-stage7-gate8.log 2>&1; echo STATUS_EXIT=$? >> /tmp/dc-stage7-gate8.log
grep -c '12-worker-coordination.md' arch/s3-clusters/08-coordination.md >> /tmp/dc-stage7-gate8.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate8.log
```

Ожидаемо: `LIST_EXIT=1`, `STATUS_EXIT=1` (таблиц нет; `arch/s3worker/processes/*.md` исключены, так как обязательная строка `| \`UNREACHABLE\` |` в `processes/enums.md` §1 относится к состояниям инстанса, а не к статусам воркера), строка `≥ 1` и `EXIT=0` (упоминание единственного места списка ключей в тексте `08-coordination.md`).

### Проверка 9. Отсутствие внеиерархических ссылок

```bash
grep -nE '\]\(\.\./.*(pg|etcdnode|adminpanel|OwnS3|backups|synchronization|metrics|roadmap|operations)/' arch/README.md arch/s3-clusters/*.md arch/s3worker/*.md arch/s3worker/processes/*.md > /tmp/dc-stage7-gate9.log 2>&1; echo EXIT=$? >> /tmp/dc-stage7-gate9.log
```

Ожидаемо: `EXIT=1`, в логе только `EXIT=1` (все внешние файлы упомянуты текстом без markdown-ссылок).

Непроверенным остаётся только будущая реализация кода этапов 8–15: на этапе 7 кода нет, сборки и тесты не запускаются.

## 6. Риски, откат, критерий приёмки

### Риски

| # | Риск | Последствие | Способ обнаружения |
|---|---|---|---|
| R1 | Прямой etcd-клиент или `/v3/kv/*` остался в переносимом каноне | Контракт разойдётся с этапом 1 (`EtcdNode — единственный прямой клиент etcd`), у воркера появятся etcd-креды | Проверка 7 (`FORBIDDEN:`), чтение `s3-clusters/01-transport.md`, `s3worker/08-operability.md` §5 |
| R2 | Продублирован список ключей `/s3worker/**` или таблица `ACTIVE`/`STALE`/`UNREACHABLE` | Два источника истины, расхождение при смене контракта этапа 1 | Проверка 8, чтение `arch/etcdnode/12-worker-coordination.md` §4 |
| R3 | Продублированы таблицы состояний инстанса/кластера/`op` вне `processes/enums.md` | Нарушение правила «информация в одном месте», рассинхрон автоматов | Проверка 5 (`DUP:`), сверка §1–§3 `enums.md` с процессами |
| R4 | Host-порты, `AdvertisedHost` или `/s3worker/api/<id>` перенесены из pg | Расхождение с единой docker-сетью и дискавери через `GET /api/admin-panel/workers/{type}` | Проверки 4, 7, чтение `s3-clusters/05-platform.md` §3, `s3worker/01-placement.md` §4, `07-api.md` §4 |
| R5 | Серверный серт описан как общий на тип воркеров вместо отдельного на каждый контейнер, или главный CA отдан клиенту | Нарушение PKI-контракта этапа 1, сбой mTLS при нескольких контейнерах, утечка закрытого материала | Проверка 7 (`"instance":"<id>"`, `items`), чтение `s3worker/04-security.md` §5, `07-api.md` §2 |
| R6 | Полупара `S3W_ETCD_BACKUP_*` не вызывает fail-fast, а создание etcd-backup кластера без пары не отдаёт 422 | Нерабочий etcd-backup кластер, алерты `etcd-snapshot-export-failed`/`stale` не закрываются | Проверка 7, чтение `s3-clusters/06-secrets.md` §1, `s3worker/07-api.md` §3, `processes/a-provisioning.md` P1 |
| R7 | Процесс сведён в общий файл или потеряны состояния/переходы | Невозможно вычислить логическую ошибку канона до кода; дефект переходит в этапы 8–11 | Проверка 6, построчное сравнение 8 процессов с pg-источником |
| R8 | Нарушена иерархия ссылок (например, `processes/*` → `arch/s3worker/README.md` или ссылка на `../pg/...`) | Блокирующее замечание ревью канона | Проверки 4 и 9 (`BAD_LINKS=0`, `EXIT=1`) |
| R9 | Канон `arch/etcdnode/**` в этом worktree ещё не обновлён под `643d388` (`settings/delete`, по-контейнерные серты), а этап 7 не имеет права его править | Расхождение канона этапа 7 с каноном EtcdNode до приёмки этапа 4; риск воспроизведения старого 4-операционного контракта при чтении `07-api.md` §2 | Зависимость в Global Constraints и §3; A1/A3/T2/T5/T6 отсылают к спеке `643d388` с пометкой «канон EtcdNode обновляется этапом 4»; сверка с `arch/etcdnode/**` после приёмки этапа 4 |

### План отката

Канон этапа 7 — только документация: миграций, данных и docker-объектов не создаёт; до приёмки этапа 7 зависимые этапы 8–15 не стартуют.

1. По задачам, не закоммиченным: для каждого нового файла — `rm <файл>`; для `arch/README.md` — `git checkout -- arch/README.md`; состав взять из «Карты файлов» (§1.1) по имени задачи.
2. По закоммиченным задачам: откатить коммиты этапа в обратном порядке `git revert --no-commit <sha>` (от T10 к T1), не затрагивая коммиты вне `arch/README.md`, `arch/s3-clusters/**`, `arch/s3worker/**`.
3. После отката повторить проверки 1, 4, 9: рабочее дерево совпадает с базовым коммитом, `STAGE1_EXIT=0`, `BAD_LINKS=0`, `DEFERRED=0`, `EXIT=1`.
4. Если зависимые этапы уже начаты, откат этапа 7 запрещён до отката их правок: общий контракт меняется централизованно, затем треки подтягиваются к нему.

### Критерий приёмки этапа

1. Созданы ровно 28 файлов (`arch/s3-clusters/**` — 10, `arch/s3worker/**` — 18, включая `processes/**` — 9) и точечно изменён `arch/README.md`; `arch/etcdnode/**` и `arch/adminpanel/**` не изменены (`STAGE1_EXIT=0`); файлов `src/`, `tests/`, `spec.md`, `AGENTS.md`, `memory.md` в диффе нет.
2. Выполнены все требования A1–A8 (§1.2), включая удаление домена через `POST /api/s3worker/settings/delete` и серверный серт для каждого контейнера отдельно; таблица «пункт спеки → задача» (§4) покрывает §3.3, §3.4, §3.5, §4.4, §5, §6.1, §6.2, §6.3, а также §1.2 и §2 в части канона этапа 7.
3. Проверки 1–9 (§5) пройдены: все логи в `/tmp/dc-stage7-gate*.log` содержат ожидаемые счётчики, в проверке 4 (`--strict`) `DEFERRED=0`, `BAD_LINKS=0`; команды запускались в фоне, полный вывод сохранён, таймауты ≤ 30 с.
4. План ≤ 1000 строк; в плане и каноне нет неопределённостей и отложенных решений.
5. Сборки и тесты кода не требуются: этап 7 — канон (spec-first), ревью плана и ревью этапа — отдельными субагентами по правилам работы с задачей; отчёты ревью в коммиты не включаются.
