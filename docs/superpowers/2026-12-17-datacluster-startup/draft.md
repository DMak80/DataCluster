# Черновик: требования прод-старта DataCluster и веб-панель запуска

Дата: 2026-12-17. Ветка: `feat-datacluster-startup`.
Статус: наброски в ходе обсуждения; разделы спеки ещё не согласованы.

## 0. Текущая база (уже в main)

Задача «DataCluster: только внутренняя docker-сеть, без host-портов» слита
в `main` (коммиты `c92e437`, `63648f6`, `f0a51b7`, `fe0b735`):

- portalloc, диапазон host-портов, host-публикации managed-узлов и
  health-пробы по `host.docker.internal` удалены из канона `arch/etcdnode`,
  кода, `deploy/etcd`, `README`/`AGENTS.md` и тестов;
- весь контур — одна docker-сеть установки по DNS-именам
  (`etcd-seed`, `etcd-node-<k>`); host-портов нет ни у одного контейнера;
- заведён `arch/roadmap` с отдельными задачами (Swarm/multi-host, порты для
  сервисов будущих воркеров, внешний порт админ-панели).

Поэтому требования прод-старта далее — уже без host-портов и portalloc.

## 1. Цель (черновик)

- Выделить требования, необходимые для старта DataCluster на проде
  (текущий состав — etcdNode: seed → managed-состав).
- Сделать веб-панель для запуска DataCluster. **Решено:** панель сама
  выполняет старт (bootstrap до появления etcd): проверки, создание сети,
  TLS, env, подъём seed через docker API, декларация состава, ожидание
  вывода seed.

## 2. Требования к прод-старту (наброски)

### 2.1. Docker и сеть

- Docker-хост; агенту seed нужен docker API (`unix:///var/run/docker.sock`):
  создание managed-узлов, self-stop seed.
- Одна сеть контура на установку — `DC_CONTOUR_NETWORK`, создаётся до seed;
  в ней живут `etcd-seed` и `etcd-node-<k>`. Пер-кластерных сетей нет.
- Host-публикаций нет: порты 2379/2380/8080 доступны только внутри сети по
  DNS-именам; проверки оператора — `etcdctl`/curl из контейнера в этой же
  сети.

### 2.2. Образ и данные

- Образ `datacluster/etcdnode:dev` собран на хосте (publish + docker build)
  или доставлен; локальный образ в registry не кладётся.
- `DATA_DIR` на хосте для данных etcd; том `etcd-seed-snapshots`;
  монтирование `docker.sock` и TLS-каталога.

### 2.3. TLS (per-install)

- CA `datacluster-install-ca`; серверный серт SAN `etcdnode`, `etcd-seed`,
  `etcd-node-1..7`, `localhost`, `host.docker.internal`, `127.0.0.1`;
  клиентский серт (seed/panel) для `/api`.
- PEM передаются seed в env одной строкой с `\n`; `*_PATH` для seed не
  годятся (managed-узлам каталог `/tls` недоступен).

### 2.4. Конфигурация seed

- `ETCD_ARGS` (имя `etcd-seed`, data-dir, peer/client URL, initial-cluster,
  token, state=new, квоты), `ETCDNODE_ROLE=seed`, `ETCDNODE_NODE_NAME=etcd-seed`,
  `ETCDNODE_API_ADVERTISE_URL=https://etcd-seed:8080`.
- Docker-транспорт Plain: host endpoint, сеть, образ (диапазона портов и
  advertised host больше нет).
- Пороги/циклы/слепки; `RETENTION_FILES ≥ 3` и `≤ RETENTION_OBJECTS`.

### 2.5. Доводка состава и доступ

- Декларация `PUT /api/etcd/config {"nodes":N}` (N 0..7, гвард кворума
  `external + N ≥ 3`; для прода обычно N=3) по mTLS.
- API доступен только внутри сети контура.
- Ожидание: learner→promote, `state=RUNNING`, вывод seed
  (move-leader/member remove/self-stop).

### 2.6. Веб-панель (набросок)

- Панель — отдельный контейнер с публикацией на машине **порту 5080**;
  имеет доступ к docker API (сокет); **вне сети ДЦ**; сама создаёт сеть ДЦ,
  seed и остальные объекты старта. Работает до появления etcd.
- **Seed в параметрах панели не выставляется** (нет отдельной сущности
  «seed-контейнер» и отдельного признака): seed — это тот же контейнер
  etcdNode с фиксированными доп. параметрами (образ, `ETCD_ARGS`,
  `ETCDNODE_ROLE=seed`, имя `etcd-seed`).
- Панель отслеживает жизненный цикл: seed сам выводится и останавливается
  после старта состава; панель фиксирует остановку и **удаляет** остановленный
  seed-контейнер.
- Чек успешного старта: в сети ДЦ есть работающие контейнеры etcdNode
  (managed `etcd-node-<k>`), а seed-контейнер остановлен и удалён.
- **Панель не вызывает API по сети.** Она передаёт seed-узлу etcdNode
  параметры старта, а агент etcdNode сам записывает нужное в etcd (декларацию
  состава) **до старта остальных узлов**. Это меняет текущий канон (сейчас
  seed декларацию не пишет): нужна arch-first правка — seed инициализирует
  `/etcd/config` из параметров, затем лидер доводит состав.
### 2.7. Параметры старта → etcd-ключи (набросок)

По канону (`arch/etcdnode/00-etcd-contract.md`, `07-api.md`,
`02-snapshots.md`) для нормального старта/работы контура нужны ключи:

| Параметр | etcd-ключ | Формат | Кто пишет сейчас | Кто пишет после |
|---|---|---|---|---|
| Число managed-узлов N | `/etcd/config` | `{"nodes":N,"created_unix":T}` | API `PUT /api/etcd/config` (панель/оператор) | seed при старте из параметра |
| Серверный серт/ключ API | `/workers/api_tls/etcdnode` | `{"cert_pem","key_pem","updated_unix","updated_by"}` | панель | seed из параметров (bootstrap) |
| Client CA (mTLS) | env `ETCDNODE_API_TLS_CLIENT_CA` (в env managed-узлов) | PEM | seed env → managed env | так же |
| S3-цель DR-слепков | `/s3/clusters/<C>/{config,endpoints,secrets}` | JSON (признак `etcd_backup=true`, endpoints, креды `backups`) | админ-панель (по своей инициативе, позже) | **вне старта**: при старте не создаётся; панель администрирования создаёт ключи позже, после чего DR-слепки идут автоматически |
| Пороги/циклы/слепки | env агента | env | поставка | панель → seed env → managed env |

**Решено:** запись делает только seed-контейнер, и только для начального
заполнения etcd. Другим (managed) узлам эти параметры НЕ передаются — они
берут всё уже из etcd.

**Принцип (решено):** etcd — единая точка правды конфигурации. seed пишет
свой env-конфиг в etcd; managed-узлы читают конфигурацию из etcd.
Правило: **где можно взять из etcd — берём из etcd, иначе — параметры
контейнера**. Минимальный env: `ETCD_ARGS` + `ETCDNODE_ROLE` (имя — из
hostname).

Открытые вопросы:
- семантика записи: только если ключа нет, либо перезапись при каждом старте;
- (S3-ключи при старте НЕ создаются — см. выше; запись остаётся за
  админ-панелью/S3-доменом.)
- структура ключа конфигурации: один JSON (например, `/etcd/settings`) или
  группы (`/etcd/settings/docker`, `/etcd/settings/loops`, …);
- граница секретов: что из конфига можно писать в etcd (TLS-ключ API уже
  лежит в `/workers/api_tls/etcdnode`, S3-креды — в `/s3/clusters/*`; docker
  TLS/SSH-секреты и клиентский CA — писать в общий конфиг или оставить в
  env/доменных ключах);
- семантика начального заполнения и обновления конфига при повторном
  старте seed (только если ключа нет; как менять потом).
- **Основа (решено):** берём незакоммиченный `StartupPanel` из pg
  (`src/StartupPanel.Api`, `src/StartupPanel.Core`, `wwwroot/index.html`) и
  развиваем: форма параметров (`/api/startup`), контрольные точки
  (`/api/checkpoints`), проверка образов (`/api/images`, `/api/images/check`
  через `docker image inspect`). Адаптация под DataCluster: только etcdNode
  (без PgWorker/KafkaWorker/ValkeyWorker/S3Worker), реальная оркестрация
  шагов старта вместо заглушек, имена DataCluster/DC_.

### 2.8. Что есть в env, но НЕ в etcd (сверка с текущим каноном)

Уже в etcd: `/etcd/config` (N), `/workers/api_tls/etcdnode` (серверный
серт/ключ API), `/s3/clusters/<C>/*` (S3-цель). В env, но не в etcd:

| Группа | Переменные |
|---|---|
| Идентичность узла | `ETCDNODE_ROLE` (поведение: seed самовыводится / managed создаётся лидером / external — наблюдение), `ETCDNODE_NODE_NAME` (id ключей `/etcd/instances/<id>`, `/etcd/api/<id>`, имя контейнера/DNS, логи), `ETCD_ARGS` (флаги процесса etcd в том же контейнере: имя, data-dir, peer/client URL, initial-cluster, token) — нужны ДО старта etcd, в etcd лежать не могут |
| API | `ETCDNODE_API_ADVERTISE_URL` — не хранится, вычисляется `https://<имя узла>:8080`; клиентский CA (`ETCDNODE_API_TLS_CLIENT_CA`) — **решено: в etcd**, новое поле `client_ca_pem` в ключе `/workers/api_tls/etcdnode` |
| Docker-транспорт | `ETCDNODE_DOCKER__MODE`, `HOSTS__*__NAME/ENDPOINT`, `SWARM_MANAGER`, `NETWORK`, `IMAGES__ETCD_NODE` |
| Docker-секреты | `ETCDNODE_DOCKER_TLS_{CA,CERT,KEY}`, `ETCDNODE_DOCKER_SSH_{KEY,FINGERPRINT}` (+ `*_PATH`) |
| Пороги | `ETCDNODE_THRESHOLDS__{NODE_BOOT_SEC,NODE_DEAD_SEC,HEALTH_INTERVAL_SEC}` |
| Циклы | `ETCDNODE_LOOPS__{SCAN_INTERVAL_SEC,KEEPALIVE_SEC}`, `WATCHDOG__*` |
| Слепки | `ETCDNODE_SNAPSHOTS__{INTERVAL_MIN,MIN_INTERVAL_SEC,RETRY_INTERVAL_SEC,TIMEOUT_SEC,RETENTION_FILES,RETENTION_OBJECTS,MAINTENANCE_INTERVAL_MIN}` |
| Прочее | `ETCDNODE_S3_CA_PEM`, `ETCDNODE_API_TLS_ALLOW_INSECURE_HTTP` (тестовый) |

### 2.9. Цепочка старта контейнера (почему часть параметров остаётся в env)

1. Контейнер стартует → supervisord → процесс etcd с флагами `ETCD_ARGS`
   (env; etcd ещё не запущен, поэтому из etcd их взять нельзя).
2. Агент стартует и подключается к СВОЕМУ etcd `http://localhost:2379`.
3. Агент читает общую конфигурацию из etcd и применяет её (docker-транспорт,
   пороги, циклы, слепки, TLS и т.п.).
4. Идентичность: `ETCDNODE_NODE_NAME` можно брать из hostname контейнера,
   `ETCDNODE_ROLE` (seed/managed/external) — минимальный env-флаг, без него
   контейнер не знает, что он seed (пишет конфиг, самовыводится) или managed.
   `ETCD_ARGS` — всегда env (нужны до etcd).

### 2.10. Ветка конфигурации в etcd

**Решено:** параметры конфигурации (docker-транспорт и его секреты, пороги,
циклы, слепки и т.п.) хранятся ОТДЕЛЬНОЙ веткой ключей в etcd (не
раскидываются по существующим ключам). Корень — `/settings/**`.

Структура: для docker и swarm — РАЗНЫЕ бэкенды управления. Сейчас
реализуется только docker: рабочая ветка — `/settings/docker/**` (hosts,
network, image, TLS/SSH-секреты). `/settings/swarm/**` — задел на будущее
(swarm-бэкенд, roadmap); в текущей задаче не реализуется.

Ключ выбора бэкенда: **`/settings/mode = docker|swarm`** (сейчас
`docker`; `swarm` — задел на будущее). Docker-секреты (TLS/SSH) — в
`/settings/docker/**`.

Компонентные настройки — по компоненту: **`/settings/etcdnode/**`**
(`thresholds/**`, `loops/**`, `snapshots/**`). У других воркеров будут свои
аналогичные ветки (`/settings/pgworker/**` и т.п.): слепки — только
etcdNode; циклы и пороги у каждого воркера свои.

### 2.11. Пороги / циклы / слепки (что это)

| Параметр | Смысл | Дефолт |
|---|---|---|
| `thresholds.nodeBootSec` | бюджет запуска нового managed-узла: дольше — узел считается не поднявшимся | 100 с |
| `thresholds.nodeDeadSec` | сколько узел должен быть недоступен, чтобы считаться мёртвым (замена) | 300 с |
| `thresholds.healthIntervalSec` | интервал health-проб managed-узлов | 15 с |
| `loops.scanIntervalSec` | тик лидера: доводка состава, надзор, DR-слепки | 5 с |
| `loops.keepaliveSec` | продление lease своих ключей (`/etcd/instances`, `/etcd/api`, лидер-клейм) | 5 с |
| `loops.watchdog.enabled/multiplier/checkIntervalSec` | сторож циклов: цикл не подаёт признак прогресса дольше multiplier×интервал — сигнал зависания | true / 2 / 15 с |
| `snapshots.intervalMin` | плановый интервал DR-слепков | 60 мин |
| `snapshots.minIntervalSec` | минимальный интервал между слепками (даже при важных изменениях) | 5 с |
| `snapshots.retryIntervalSec` | повтор после неудачной выгрузки | 300 с |
| `snapshots.timeoutSec` | таймаут операций S3 при выгрузке | 30 с |
| `snapshots.retentionFiles` | сколько локальных слепков хранить в томе | 3 |
| `snapshots.retentionObjects` | сколько объектов слепков хранить в S3 | 3 |
| `snapshots.maintenanceIntervalMin` | интервал обслуживания etcd (compact + defrag) | 60 мин |

Это «настройки поведения», не обязательные для старта: дефолты канона
достаточны; панель может показать их как расширенные параметры.

### 2.12. Поведение seed при старте (начальное заполнение)

**Решено:** при старте seed etcd всегда пустой — seed первый etcd в сети.
Если seed не первый (в сети уже есть рабочий контур/данные), он ничего не
делает и штатно завершается.

Признак «не первый»: после старта etcd seed читает member list; если в нём
есть другие члены (кроме него самого) — штатная остановка, инициализация не
выполняется. Если он один — проводит инициализацию (пишет конфигурацию).

**N (число managed-узлов):** параметр старта; если не задан — 3. Передаётся
seed в env; seed пишет `/etcd/config {"nodes":N,"created_unix":T}`.

**Формат `/settings/**`:** по ключу на параметр (строковые значения),
например `/settings/etcdnode/loops/scanIntervalSec = 5`.

### 2.13. TLS и сохранение настроек панели

**Решено:** TLS-пакет (CA, серверный серт/ключ, клиентский серт) генерирует
сама панель (кнопка «сгенерировать»). У панели есть механизм сохранения ВСЕХ
настроек в файл и чтения ВСЕХ настроек из файла: можно загрузить ранее
сохранённые настройки вместо генерации. Всё кладётся в ОДИН ZIP-архив,
сертификаты — отдельными файлами внутри архива.

### 2.14. Доступ к панели

**Решено:** панель доступна всем на локальном хосте — только `127.0.0.1`,
не из сети; логина нет. Публикация порта — `127.0.0.1:5080:8080`.

### 2.15. Модуль панели

**Решено:** `DataCluster.StartupPanel.Api`/`Core` (+ `wwwroot`), свой
Dockerfile/образ `datacluster/startup-panel:dev`, compose с
`127.0.0.1:5080:8080` и docker.sock.

### 2.16. Персистентность настроек панели

**Решено:** настройки между рестартами панели сохраняются ТОЛЬКО через ZIP
(ручной export/import); автосохранения в volume нет.

### 2.17. Никаких остаточных данных

**Решено:** после старта не должно оставаться никаких данных панели/seed:
панель хранит настройки только в памяти (+ ручной ZIP), seed использует
временные данные, которые удаляются после вывода seed. Всё остальное —
только показ/отображение и серверные операции без хранения данных.

## 3. Открытые вопросы

1. ~~Роль веб-панели~~ — решено: панель сама выполняет старт (bootstrap до
   etcd).
2. ~~Внешний доступ к панели~~ — решено: контейнер панели публикуется на
   порту 5080; панель вне сети ДЦ и создаёт сеть сама.
3. ~~Использовать/переработать StartupPanel из pg~~ — решено: берём основу
   и развиваем.
4. Где живёт панель и как аутентифицируется (docker-сеть контура, mTLS,
   собственный логин)?
5. Multi-host и Swarm — в текущем шаге не делаем (roadmap).
6. Что именно считать «стартом ДЦ»: только etcdNode-контур сейчас или сразу
   с будущими модулями (заглушки не создаём)?
