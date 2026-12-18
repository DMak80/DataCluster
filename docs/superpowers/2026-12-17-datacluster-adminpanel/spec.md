# DataCluster: админ-панель etcd-контура и управляемые сервисы EtcdNode

Дата: 2026-12-17. Ветка: `feat-datacluster-adminpanel`.
Основание: `draft.md` (решения согласованы с заказчиком в диалоге).
Статус: черновик спеки для ревью заказчиком.

## 0. Пожелания заказчика и где они учтены

| # | Пожелание (из обсуждения) | Где учтено |
|---|---|---|
| 1 | Перенести AdminPanel из pg; брать только etcd/etcdNode (etcdWorker в pg = наш EtcdNode) | §6 (состав переноса и trim) |
| 2 | Overview (в pg etcd + кластеры) включить, обрезать до etcd | §6.2 (страницы) |
| 3 | Управление `/settings/**` из панели — отдельная задача, в roadmap | §1.2; roadmap `t04-adminpanel-settings` (уже заведена) |
| 4 | Порт 5050 не трогать; админ-панель — 7080 (решение заказчика отменяет ограничение «ниже 10000») | §2, §3.1, §6.5 |
| 5 | Доступ из сети, вход по паролю, SSL | §6.4, §6.5, §3.1 |
| 6 | HTTPS-серт панели: самоподписанный, на хост docker-подключения (локально — имя локального хоста; по сети — указанное имя/IP), Organization = имя docker-сети; старт-панель создаёт, seed кладёт в etcd, панель читает | §5.2, §3.2 |
| 7 | Старт-панель спрашивает пароль; в etcd — хэш (пароль + имя сети); имя сети тоже в etcd | §5.1, §5.3, §3.2, §3.3 |
| 8 | У админ-панели свой клиентский серт (не `client.crt` оператора), выпускает EtcdNode при поднятии контейнера панели | §4.4 |
| 9 | Админ-панель поднимает EtcdNode в рамках функции отслеживания количества контейнеров | §4 (процесс), §3.1 |
| 10 | Закрытый ключ CA передаётся старт-панелью в seed и хранится в etcd | §5.2, §3.4 |
| 11 | `datacluster/adminpanel:dev` — образ контура; старт-панель проверяет его | §5.4, §6.8 |
| 12 | Здоровый контур включает работающую админ-панель (`verify` и «уже запущено») | §5.5 |
| 13 | Отдельная ветка etcd для функции поднятия контейнеров; EtcdNode её мониторит; другие сервисы — позже | §3.1, §4 |
| 14 | Пароль в ZIP в открытом виде, как имя сети; восстанавливается импортом как остальные параметры | §5.1, §5.7 |

Наследуемые правила проекта (не пожелания этой задачи, но обязательны):
docker-only, локальные образы не кладутся в registry, внешние образы — из
`192.168.0.1:5000`, arch-first, отсутствие скипов и полная own-only зачистка
тестов, динамические порты, GUID-изоляция, телеметрия прогонов.

## 1. Цель и границы

**Цель.** Перенести админ-панель pg в DataCluster в урезанном до
etcd-контура виде и сделать её управляемым контейнером контура: старт-панель
поднимает etcd, seed пишет конфигурацию, лидер EtcdNode создаёт контейнер
панели, панель поднимается по HTTPS на 7080 и работает с etcd и API агентов.
Механизм «EtcdNode держит задекларированный набор контейнеров-сервисов»
заводится общим (`/settings/services/**`), админ-панель — первый сервис.

### 1.1. Входит

- arch-first правки канона: `/settings/services/**`,
  `/settings/adminpanel/**`, `client_ca_key_pem` в
  `/workers/api_tls/etcdnode`, новый процесс сопровождения сервисов,
  изменения канона старт-панели; новый канон `arch/adminpanel/**` (trim).
- EtcdNode: парсер и валидатор декларации сервисов, лидерский процесс
  ensure-контейнеров, выпуск клиентского серта панели, seed-записи
  (декларация сервиса, хэш пароля, HTTPS-серт панели, ключ CA).
- EtcdNode API: выпуск серверного серта API узлов по запросу панели
  (для кнопки «сгенерировать серт» — см. §6.7).
- StartupPanel: поле пароля и его перенос в ZIP, закрытый ключ CA,
  HTTPS-серт панели, проверка образа админ-панели, проверка панели в
  здоровье контура, зачистка контейнера панели.
- AdminPanel: перенос `Api/Core/Etcd` + SPA, переименование, trim до
  etcd-контура, вход только по паролю, HTTPS, mTLS к агентам.
- Тесты (юнит, интеграционные, приёмка) и документация.

### 1.2. Не входит

- Редактирование `/settings/**` из панели — отдельная задача
  (`arch/roadmap/infrastructure.md`, `t04-adminpanel-settings`).
- Другие сервисы в `/settings/services/**` — механизм общий, наполнение
  позже отдельными задачами.
- Swarm/multi-host (roadmap), несколько docker-хостов в одной установке.
- Домены pg: кластеры PostgreSQL, шарды, бакеты, переезды, HA/Patroni, SQL-
  пробы, бэкапы, S3-кластеры, Kafka, Valkey, надёжность, события.
- Смена пароля и выпуск/ротация серта панели из UI.
- Внешний reverse-proxy, HTTP-доступ, авторизация по пользователям.

### 1.3. Критерий достижения

На чистом docker-хосте: compose старт-панели → «Старт» → сеть, seed,
N `etcd-node-*`, контейнер `adminpanel`, seed удалён, контур здоров;
`https://<host>:7080` открывается из сети, вход по введённому паролю,
страницы Обзор/etcd/Воркеры/Алерты показывают данные контура; рестарт узла
из панели работает; повторный «Старт» — «уже запущено»; при ошибке старта —
полная own-only зачистка без остатков.

## 2. Ключевые решения

1. **Админ-панель — управляемый сервис EtcdNode** (не отдельный compose):
   лидер контура обеспечивает её контейнер по декларации в etcd.
2. **Ветка `/settings/services/**`** — общая декларация контейнеров-сервисов;
   теперь поддерживается `count=1`, имя контейнера = имени сервиса.
3. **Свой клиентский серт панели**: выпускает лидер EtcdNode при создании
   контейнера, CN `adminpanel`, подпись установочным CA.
4. **Закрытый ключ CA — в etcd** (`client_ca_key_pem` ключа
   `/workers/api_tls/etcdnode`), передаёт старт-панель через seed.
5. **Пароль панели**: старт-панель считает PBKDF2-хэш (salt = имя сети) и
   передаёт seed'у; в etcd только хэш; в ZIP — открытый пароль.
6. **HTTPS панели**: самоподписанный серт на хост docker-подключения,
   Organization = имя сети; генерируется старт-панелью, хранится в etcd.
7. **Публикация 7080 из сети** (`0.0.0.0`), контейнерный порт 8080.
8. **Здоровье контура** включает работающий контейнер панели.
9. **Trim**: панель показывает и меняет только etcd-контур и агентов
   `etcdnode`; всё остальное из pg вырезается.

## 3. Контракт etcd

### 3.1. Ветка `/settings/services/**`

Декларация контейнеров-сервисов, которые отслеживает EtcdNode. Значения —
строки, один параметр — один ключ.

| Ключ | Формат / дефолт | Назначение |
|---|---|---|
| `/settings/services/<name>/image` | строка, обязателен | образ контейнера |
| `/settings/services/<name>/count` | целое, дефолт 1; сейчас допустимо только 1 | число контейнеров; при 1 имя контейнера = `<name>` |
| `/settings/services/<name>/ports/<i>/container` | целое, 1..65535 | порт в контейнере |
| `/settings/services/<name>/ports/<i>/host` | целое, 1..65535 | host-порт публикации; bind `0.0.0.0` |
| `/settings/services/<name>/env/<KEY>` | строка | env контейнера; массивы — `KEY__0`, `KEY__1`, … |

Имя `<name>`: `^[a-z0-9][a-z0-9-]{0,62}$`. Зарезервированы `etcd-seed`,
`etcd-node-*`, `startup-panel`, `datacluster-startup-panel` — декларация с
таким именем не применяется (лог, остальные сервисы обрабатываются).
Невалидный параметр делает невалидной только свою декларацию (лог; прочие
сервисы не блокируются). Удаление декларации не удаляет контейнер
(деструктивных действий без явной команды нет). Сеть — общая
`/settings/docker/network`; тома не поддерживаются (панель без хранения).

Писатель — seed на bootstrap (txn «ключа нет», как весь `/settings/**`);
читатель — лидер EtcdNode. Существующие ключи не перезаписываются.

### 3.2. Ветка `/settings/adminpanel/**`

| Ключ | Формат | Пишет | Читает |
|---|---|---|---|
| `/settings/adminpanel/auth/passwordHash` | `$pbkdf2-sha256$<iter>$<salt-b64>$<hash-b64>`, salt = UTF8(имя сети), iter = 210000, hash = 32 байта | seed (bootstrap) | панель |
| `/settings/adminpanel/tls/cert` | PEM самоподписанного серта панели | seed (bootstrap) | панель |
| `/settings/adminpanel/tls/key` | PEM ключа (PKCS#8) | seed (bootstrap) | панель |

### 3.3. Декларация `adminpanel` (пишет seed)

```
/settings/services/adminpanel/image                 datacluster/adminpanel:dev
/settings/services/adminpanel/count                 1
/settings/services/adminpanel/ports/0/container     8080
/settings/services/adminpanel/ports/0/host          7080
/settings/services/adminpanel/env/ADMINPANEL_ETCD__ENDPOINTS__0..N-1
                                     http://etcd-node-<k>:2379 (k=1..N)
```

При N=0 (наблюдательный контур) сервис не создаётся: панели некуда
подключиться; лог с причиной.

### 3.4. `/workers/api_tls/etcdnode`

JSON расширяется необязательным полем `client_ca_key_pem` (PEM закрытого
ключа CA клиентских сертов). Пишет seed (bootstrap) и панель (замена
серверного серта — §6.7); читают все агенты (серверный серт API, клиентский
CA и выпуск клиентских сертов). Инвариант: писатель, заменяющий
`cert_pem`/`key_pem`, СОХРАНЯЕТ `client_ca_key_pem` и `client_ca_pem`.

### 3.5. Существующие ключи

- `/settings/docker/network` — имя сети контура; соль хэша пароля и сеть
  контейнеров сервисов (уже есть, пишет seed).
- `/etcd/config`, `/etcd/nodes/*`, `/etcd/snapshots`, `/etcd/api/*` —
  домен EtcdNode, панель только читает (кроме мутации состава через API
  агента).

## 4. EtcdNode: сопровождение сервисов

### 4.1. Исполнитель и вход

Только лидер (`/etcd/leader`, тот же клейм, что состав и надзор) на каждом
тике `scanIntervalSec` читает `/settings/services/**` вместе с `/settings/**`
и для каждого валидного сервиса обеспечивает контейнер `<name>`.
Контейнер создаётся docker-транспортом из `/settings/docker/hosts/0`
(Plain), в сети `/settings/docker/network`, hostname и network-alias =
`<name>`, restart-политика `unless-stopped`, без томов, env — из
декларации плюс выданный клиентский серт (для `adminpanel`).

### 4.2. Состояния контейнера сервиса и переходы

| Состояние | Условие | Действие | Переход |
|---|---|---|---|
| `ABSENT` | контейнера нет (404) | выпуск серта (если нужен) → create → start | `RUNNING`; ошибка → `FAILED` |
| `STOPPED` | контейнер есть, не Running | start | `RUNNING`; ошибка → `FAILED` |
| `DRIFTED` | Running, но image ID, env или порты не совпадают с декларацией | remove force → create → start | `RUNNING`; ошибка → `FAILED` |
| `RUNNING` | Running и конфигурация совпадает | ничего | `RUNNING` |
| `FAILED` | операция не удалась | лог с причиной; повтор на следующем тике | `ABSENT`/`STOPPED`/`DRIFTED` по факту |

Дрифт образа сравнивается по ID (`/images/<name>/json` против
`inspect.Image`), а не по строке тега (пересборка с тем же тегом
обнаруживается). Смена лидера посреди операции безопасна: следующая
операция видит фактическое состояние; создание идемпотентно по имени.
Агент трогает ТОЛЬКО контейнеры объявленных имён; чужие контейнеры,
сети и тома не затрагиваются.

### 4.3. Ошибки и наблюдаемость

Каждый отказ — лог агента (сервис, операция, причина) и повтор на следующем
тике. Невалидная декларация — лог, сервис пропускается, остальные
обрабатываются. Счётчик/метрика отказов — по общим правилам метрик агента.

### 4.4. Клиентский серт админ-панели

Перед созданием контейнера `adminpanel` лидер читает
`/workers/api_tls/etcdnode`: `client_ca_pem` + `client_ca_key_pem`.
Выпускает серт CN `adminpanel`, EKU `clientAuth`, 3650 дней, и передаёт в
контейнер env:

```
ADMINPANEL_WORKERS_TLS_CERT       PEM клиентского серта
ADMINPANEL_WORKERS_TLS_KEY        PEM ключа (PKCS#8)
ADMINPANEL_WORKERS_TLS_SERVER_CA  PEM client_ca_pem (доверие серверу агента)
```

Нет ключа CA или серверного серта — контейнер не создаётся, лог с причиной;
остальные сервисы не блокируются. Серты в etcd не сохраняются: при
пересоздании контейнера выпускаются заново.

### 4.5. Выпуск серверного серта API (для кнопки «сгенерировать»)

Новый mTLS-эндпоинт агента `POST /api/api-tls/issue`:

- тело `{"hosts":["etcd-node-1",…,"etcd-seed"]}` (DNS-имена/IP для SAN);
- агент подписывает серверный серт (CN `etcdnode`, EKU `serverAuth`,
  keyUsage digitalSignature/keyEncipherment, 3650 дней) ключом
  `client_ca_key_pem`, возвращает `{"cert_pem","key_pem","thumbprint"}`;
- панель сама пишет `/workers/api_tls/etcdnode` (сохраняя `client_ca_pem`
  и `client_ca_key_pem`), затем оператор перезапускает узлы штатной кнопкой.

Эндпоинт нужен потому, что подписать серт установочным CA может только
агент (ключ CA у него); самоподписанный серт панель отвергает (§6.7).

### 4.6. Seed-записи

В `BOOTSTRAP_WRITE` добавляются (только отсутствующие ключи):
`/settings/services/adminpanel/**`, `/settings/adminpanel/auth/passwordHash`,
`/settings/adminpanel/tls/{cert,key}`, а в JSON `/workers/api_tls/etcdnode`
— поле `client_ca_key_pem`.

### 4.7. Канон

- `arch/etcdnode/00-etcd-contract.md` — ветки, поле, писатели/читатели.
- новый `arch/etcdnode/processes/e-services.md` — все состояния и переходы.
- `arch/etcdnode/01-agent.md` — лидерская функция сопровождения сервисов.
- `arch/etcdnode/07-api.md` — эндпоинт `POST /api/api-tls/issue`.
- `arch/etcdnode/README.md` — место функции в компоненте.

## 5. StartupPanel

### 5.1. Форма, пароль и ZIP

- Новое поле **пароль** (ввод, без эха; в `settings.json` ZIP хранится
  открытым текстом рядом с именем сети; в логи и статусы шагов не попадает).
- Пароль обязателен при старте нового контура (проверка на шаге
  `tls-settings`); при «уже запущено» не используется и не валидируется.
- Импорт ZIP подставляет пароль как остальные параметры формы.
- Хэш: `$pbkdf2-sha256$210000$<base64(UTF8(network))>$<base64(PBKDF2-SHA256(password, UTF8(network), 210000, 32))>`.

### 5.2. TLS-пакет

К существующим CA/серверному/клиентскому сертам добавляются:

- **закрытый ключ CA** (`CaKeyPem`) — env seed
  `ETCDNODE_API_TLS_CLIENT_CA_KEY`, ZIP-файл `tls/ca.key`;
- **HTTPS-серт панели**: самоподписанный, CN = хост, SAN = DNS-имя или IP
  хоста, Organization = имя docker-сети, EKU `serverAuth`, RSA 2048,
  3650 дней.

Хост для серта панели:

| Способ подключения | Хост |
|---|---|
| unix (локальный сокет) | имя docker-хоста из `GET /info` (`Name`) |
| tcp | хост из endpoint (`tcp://host:port`) |
| ssh | хост из endpoint (`ssh://[user@]host[:port]`) |

Серт панели генерируется КАЖДЫМ стартом под текущий хост и в ZIP не входит
(перенос на другой хост не ломает SAN). Env seed:
`ETCDNODE_ADMINPANEL__TLS__CERT`, `ETCDNODE_ADMINPANEL__TLS__KEY`.

### 5.3. env seed

Добавляются:

```
ETCDNODE_API_TLS_CLIENT_CA_KEY          PEM ключа CA
ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH  хэш (пароль + сеть)
ETCDNODE_ADMINPANEL__TLS__CERT             PEM серта панели
ETCDNODE_ADMINPANEL__TLS__KEY              PEM ключа панели
```

Декларация `/settings/services/adminpanel/**` собирается seed'ом из
параметров старта (N, сеть) и фиксированных дефолтов; отдельный env для неё
не нужен.

### 5.4. Образы и шаги

- Список образов: `datacluster/etcdnode:dev` и
  `datacluster/adminpanel:dev` (шаг `docker-check` и кнопка проверки).
- Шаг `docker-check` — оба образа обязательны; отсутствие любого — `Failed`
  до создания чего-либо.
- Остальные 10 шагов не меняются, кроме `verify`/`already-running` (§5.5).

### 5.5. Здоровье контура

Предикат «контур запущен и здоров»: сеть существует, ровно N работающих
`etcd-node-*`, контейнер `etcd-seed` отсутствует, контейнер `adminpanel`
работает.

- `already-running`: предикат истинен → `Ok` «Контур уже запущен», прогон
  `Completed`.
- `already-running`: managed-узлы работают, но предикат ложен →
  `Failed` с сообщением, ЧТО именно отсутствует/не работает, **без
  зачистки** (существующий контур не уничтожается).
- `verify`: предикат истинен → `Ok`; иначе `Failed` и штатная зачистка
  прогона (§5.6).

### 5.6. Зачистка при ошибке

К прежним объектам добавляется контейнер `adminpanel` (own-only, 404 =
успех). Тома и сеть — как раньше.

### 5.7. ZIP

```
settings.json        // network, nodeCount, tlsMode, docker{…}, password
tls/ca.pem
tls/ca.key           // новое: закрытый ключ CA
tls/server.crt
tls/server.key
tls/client.crt
tls/client.key
```

Импорт требует все 6 файлов `tls/*` (без `ca.key` выпуск клиентских сертов
невозможен — fail-fast). `password` — обычное поле формы: отсутствие при
старте нового контура — 400 на шаге `tls-settings`.

### 5.8. Канон

`arch/startup-panel/02-api.md` (пароль), `03-startup-process.md` (шаги,
здоровье, зачистка), `04-tls-zip.md` (CA-ключ, серт панели, формат ZIP),
`05-deployment.md` (образы), `01-module.md`/`README.md` — при необходимости.

## 6. AdminPanel

### 6.1. Состав и переименование

Переносится из pg (только чтение исходников):

| pg | DataCluster |
|---|---|
| `src/AdminPanel.Api` | `src/DataCluster.AdminPanel.Api` |
| `src/AdminPanel.Core` | `src/DataCluster.AdminPanel.Core` |
| `src/AdminPanel.Etcd` | `src/DataCluster.AdminPanel.Etcd` |
| `src/AdminPanel.Probes` | НЕ переносится (Patroni/SQL/S3-пробы вне домена) |
| `frontend/` | `frontend/` (React 19/Vite/Mantine/TanStack Query) |
| `src/tests/AdminPanel.UnitTests` | `src/tests/DataCluster.AdminPanel.UnitTests` |
| `src/tests/AdminPanel.IntegrationTests` | `src/tests/DataCluster.AdminPanel.IntegrationTests` |

Переименовываются: неймспейсы, имена сборок, заголовок SPA, env-префиксы
(`ADMINPANEL_*`), секции конфигурации (`AdminPanel:*`), образ
`datacluster/adminpanel:dev`. URL страниц сохраняются (`/`, `/etcd`,
`/workers`, `/alerts`, `/login`).

### 6.2. Что переносится и что вырезается

**Страницы:** Login (только пароль), Обзор (etcd-only), etcd, Воркеры
(только `etcdnode`), Алерты (только правила контура).
**Вырезаются:** Clusters/Cluster details/Shard, HA, Бэкапы, Надёжность,
События, Kafka, S3, Valkey и их API/DTD/парсеры/команды/тесты.

**Остаются (с адаптацией под `/etcd/*` и `/settings/**`):**

- `Api`: `Inspection/{EtcdDomainQuery,EtcdStatusQuery,OverviewQuery,AlertsQuery}`,
  `Operations/Etcd/EtcdConfigCommands`, `Operations/Workers*` (только
  `etcdnode`), `Auth/*`, `Healthz`.
- `Etcd`: `EtcdOptions`, `EtcdHealthCheck`, `SnapshotRefresher/Store`,
  `Parsing/{EtcdDomainParser,EtcdSnapshotsParser,WorkJournalParser,WorkerCertParser,WorkerEndpointsParser}`,
  `Workers/{WorkerApiGateway,WorkerCertService,WorkerHealthPoller,EtcdNodeHealthStore,WorkerNames,WorkerTlsHandler}`.
- `Core`: `EtcdDomainInfo`, `EtcdStatus`, `EtcdSnapshot(Key)`,
  `EtcdSnapshotExportInfo`, `WorkJournalInfo`, `WorkerApiCert/Endpoint/Health`,
  `Alert/AlertEngine`; правила: `etcd-unreachable`, `etcd-no-quorum`,
  `etcd-endpoint-down`, `etcd-alarm`, `snapshot-stale`,
  `etcd-snapshot-export-failed`, `etcd-snapshot-export-stale`,
  `worker-api-unreachable` (target `etcdnode`), `worker-unhealthy`
  (target `etcdnode`). Правила, требующие S3/кластеров, вырезаются.
- `frontend`: layout/nav, polling, auth, `EtcdPage`, `WorkersPage`,
  `OverviewPage`, `AlertsPage`, API-клиент и DTO — trim.

### 6.3. Данные

Читает из etcd: `/etcd/config`, `/etcd/nodes/*`, `/etcd/snapshots`,
`/etcd/api/*`, `/workers/api_tls/etcdnode`, `/settings/adminpanel/**`,
`/settings/docker/network`; кластерные метаданные — `/v3/maintenance/status`,
`/v3/cluster/member/list`, `/v3/maintenance/alarm`. Источник — HTTP JSON
gateway `/v3/*` (как в pg); endpoints — env
`ADMINPANEL_ETCD__ENDPOINTS__0..N-1`.

Снапшот в памяти, фоновый refresher — как в pg; при недоступности etcd
API отдаёт прежние данные, алерты `etcd-unreachable`/`snapshot-stale`.

### 6.4. Авторизация

- Форма входа — только пароль (имя пользователя не запрашивается).
- Хэш — `/settings/adminpanel/auth/passwordHash`; формат
  `$pbkdf2-sha256$<iter>$<salt-b64>$<hash-b64>`, constant-time, битый
  формат/отсутствие хэша — fail-closed (вход невозможен).
- Cookie-сессия (ASP.NET cookie auth), срок 8 ч, `Secure`, HTTPS-only;
  без сессии все `/api/*` кроме `login`/`healthz` — 401 (default-deny).
- Rate-limit логина — как в pg (`LoginRateLimiter`).

### 6.5. HTTPS и порт

- Серверный серт и ключ читаются из `/settings/adminpanel/tls/{cert,key}`
  при старте и при обновлении настроек (перечитывание по тику).
- Слушает `8080` в контейнере; публикация `0.0.0.0:7080` выполняется
  EtcdNode по декларации сервиса. HTTP-режима нет.
- Состояния панели — только в памяти; файлов/томов нет.

### 6.6. mTLS к агентам

- Клиентский серт — из env `ADMINPANEL_WORKERS_TLS_{CERT,KEY}`; доверие
  серверу — `ADMINPANEL_WORKERS_TLS_SERVER_CA` (установочный CA).
- URL инстансов — живые lease-ключи `/etcd/api/*` (failover по живым);
  нет живых — 503 + алерт `worker-api-unreachable` (target `etcdnode`).
- Периодический `/healthz` агентов — как в pg (`WorkerHealthPoller`),
  алерт `worker-unhealthy` (target `etcdnode`).

### 6.7. Мутации

| Действие | Реализация |
|---|---|
| «Поддерживать N узлов» | `PUT /api/etcd/config` панели → API агента `PUT /api/etcd/config` (через живой `/etcd/api/*`); валидация 0..7 и гвард кворума — на агенте, панель дублирует для UX |
| Рестарт узла | `POST /api/workers/etcdnode/{id}/restart` панели → `POST /api/restart` агента |
| Сгенерировать серт API | панель → `POST /api/api-tls/issue` агента → запись `/workers/api_tls/etcdnode` панелью (сохраняя CA-поля) |
| Загрузить серт API | валидация PEM (пара cert/key, сроки, не CA, EKU только serverAuth, есть SAN, цепочка до `client_ca_pem`) → запись ключа |
| «Убрать серт» | НЕ поддерживается: у managed-узлов нет env-фоллбека серта, удаление ключа оставит их без API. Кнопка вырезается (вместо неё — замена серта) |
| Эффективный конфиг | `GET /api/workers/etcdnode/effective-config` → `GET /api/config` живого агента, read-only |

### 6.8. Сборка и образ

`docker/adminpanel/Dockerfile`: SPA собирается внутри (node-стадия), затем
`dotnet publish` Api и runtime-слой; локальный образ
`datacluster/adminpanel:dev` в registry не кладётся. Для E2E
`DataCluster.E2ePrepare` собирает SPA и publish на хосте, в образ кладутся
только артефакты (правило «в контейнер — только артефакты»).

### 6.9. Канон

Новый `arch/adminpanel/`:

- `README.md` — назначение, состав, границы;
- `01-architecture.md` — слои, снапшот, auth, HTTPS, mTLS;
- `02-etcd-contract.md` — читаемые ключи `/etcd/*`, `/settings/**`,
  `/workers/api_tls/etcdnode`, мутации §6.7;
- `03-panels.md` — страницы, DTO, алерты контура.

`04-local-stand.md` не переносится. Ссылки — только родитель/сосед/ребёнок.

## 7. Тесты и приёмка

### 7.1. Юниты

- Парсер/валидатор `/settings/services/**`: ключи, дефолт `count`, границы
  портов, резерв имён, невалидные декларации не влияют на другие.
- Решения сопровождения: `ABSENT/STOPPED/DRIFTED/RUNNING/FAILED`,
  сравнение image ID, идемпотентность.
- Seed-записи: декларация сервиса, хэш, серт панели, `client_ca_key_pem`;
  существующие ключи не перезаписываются.
- Выпуск клиентского серта: CN/EKU/ключ CA; отсутствие ключа — отказ.
- Хэш пароля: формат, salt = сеть, неверный пароль.
- Хост для SAN: unix (`/info` Name), tcp, ssh (имя/IP).
- ZIP: пароль в `settings.json`, `tls/ca.key`, импорт без него — 400.
- Предикат здоровья/`already-running`, отсутствие зачистки при живом контуре.

### 7.2. Интеграционные

- Лидер создаёт/пересоздаёт/поднимает контейнер сервиса; смена лидера
  посреди операции; чужие контейнеры не трогаются.
- mTLS: панель вызывает агента выданным сертом; чужой серт — 401.
- Панель читает настройки из etcd и поднимает HTTPS; неверный/верный пароль.
- `POST /api/api-tls/issue` + перезапись ключа с сохранением CA-полей.

### 7.3. Приёмка (docker, полный контур)

1. `compose` старт-панели → `POST /api/start` (сеть, 3 узла, пароль).
2. Контур: 3 `etcd-node-*` Running, `adminpanel` Running, seed удалён.
3. `https://<host>:7080` из сети: вход неверным паролем — 401, верным — ок.
4. Обзор/etcd/Воркеры/Алерты: данные контура, member list, состав N,
   дискавери агентов, алерты.
5. Рестарт узла из панели → узел вернулся, лидер/состав в норме.
6. Экспорт ZIP: `settings.json` с паролем + 6 файлов `tls/`; импорт → повторный
   старт нового контура.
7. Повторный «Старт» — «уже запущено»; «Стоп» — только панель.
8. Зачистка: нет контейнеров/томов/сети прогона; логи и docker-факты сняты
   до удаления.

### 7.4. Обязательные правила тестов

Динамические порты, GUID во всех именах, own-only teardown при любом
исходе, ассерт чистоты, телеметрия до удаления, без скипов; сборка и тесты —
две отдельные команды, тесты с `--no-build`; после серий — зачистка.

## 8. Этапы

1. **arch-first:** контракты `/settings/services/**`, `/settings/adminpanel/**`,
   `client_ca_key_pem`, `POST /api/api-tls/issue`, процесс `e-services`,
   правки канона старт-панели; новый канон `arch/adminpanel/**`.
2. **EtcdNode:** парсер/валидатор сервисов, процесс сопровождения, выпуск
   сертов (клиентский панели, серверный по API), seed-записи, тесты.
3. **StartupPanel:** пароль и ZIP, CA-ключ, серт панели, образы, здоровье,
   зачистка, тесты.
4. **AdminPanel:** перенос/переименование/trim, auth, HTTPS, mTLS, сборка
   образа, тесты.
5. **Приёмка и документация:** полный прогон §7.3, README/roadmap, чистка.

## 9. Риски и краевые случаи

- Нет хоста в `GET /info` (unix) — шаг `tls-settings` падает с причиной.
- Порт 7080 занят — create контейнера панели падает, лог агента; `verify`
  старт-панели падает, зачистка прогона.
- Нет ключа CA в etcd (старая установка) — панель не создаётся, явный лог.
- Смена имени сети ломает соль хэша: старый пароль перестаёт подходить;
  лечится новой установкой/перезаписью ключа (вне UI).
- Пароль утерян — восстановления из UI нет (вне объёма).
- Панель падает — лидер пересоздаёт контейнер (новый клиентский серт).
- etcd недоступен на старте панели — retry refresher'а, вход fail-closed.
