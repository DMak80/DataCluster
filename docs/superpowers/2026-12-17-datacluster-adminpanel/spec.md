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
| 8 | У админ-панели свой клиентский серт (не `client.crt` оператора), выпускает EtcdNode | §4.4 |
| 9 | Админ-панель поднимает EtcdNode в рамках функции отслеживания количества контейнеров | §4 (процесс), §3.1 |
| 10 | Закрытый ключ CA передаётся старт-панелью в seed и хранится в etcd | §5.2, §3.4 |
| 11 | `datacluster/adminpanel:dev` — образ контура; старт-панель проверяет его | §5.4, §6.8 |
| 12 | Здоровый контур включает работающую админ-панель (`verify` и «уже запущено»); при живых узлах и отсутствии панели — поднять её и дождаться `/healthz` | §5.4–5.5 |
| 13 | Отдельная ветка etcd для функции поднятия контейнеров; EtcdNode её мониторит; другие сервисы — позже | §3.1, §4 |
| 14 | Пароль в ZIP в открытом виде, как имя сети; восстанавливается импортом как остальные параметры | §5.1, §5.7 |
| 15 | Никакой внешней инициации выпуска сертов: EtcdNode сам знает, кому какой серт нужен, и выпускает его; панель может только проверить, что серты всех клиентов прописаны в etcd | §2, §4.4, §4.5, §6.7 |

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
- EtcdNode: самостоятельный выпуск клиентских сертов и сверка/перевыпуск
  серверного серта API (без внешней инициации, §4.4–§4.5).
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
3. **Свои клиентские серты — зона EtcdNode**: лидер сам выпускает серты
   клиентам API по их декларации (`api-client=true`) и кладёт их в etcd;
   внешней инициации выпуска нет. У админ-панели свой серт CN `adminpanel`.
4. **Закрытый ключ CA — в etcd** (`client_ca_key_pem` ключа
   `/workers/api_tls/etcdnode`), передаёт старт-панель через seed.
5. **Пароль панели**: старт-панель считает простой хэш конкатенации
   (пароль + имя сети) и передаёт seed'у; в etcd только хэш; в ZIP —
   открытый пароль.
6. **HTTPS панели**: самоподписанный серт на хост docker-подключения,
   Organization = имя сети; генерируется старт-панелью, хранится в etcd.
7. **Публикация 7080 из сети** (`0.0.0.0`), контейнерный порт 8080.
8. **Здоровье контура** включает работающий контейнер панели.
9. **Trim**: панель показывает и меняет только etcd-контур и агентов
   `etcdnode`; всё остальное из pg вырезается.
10. **Серверный серт API — тоже зона EtcdNode**: bootstrap-серт пишет seed,
    лидер проверяет его полноту/срок и сам перевыпускает при необходимости;
    внешних кнопок выпуска нет.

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
| `/settings/services/<name>/api-client` | `true`\|`false`, дефолт `false` | сервису нужен клиентский серт API агентов; EtcdNode сам выпускает его в etcd |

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
| `/settings/adminpanel/auth/passwordHash` | `$sha256$<hex>`, hex = SHA-256(UTF8(пароль + имя сети)) | seed (bootstrap) | панель |
| `/settings/adminpanel/tls/cert` | PEM самоподписанного серта панели | seed (bootstrap) | панель |
| `/settings/adminpanel/tls/key` | PEM ключа (PKCS#8) | seed (bootstrap) | панель |

### 3.3. Декларация `adminpanel` (пишет seed)

```
/settings/services/adminpanel/image                 datacluster/adminpanel:dev
/settings/services/adminpanel/count                 1
/settings/services/adminpanel/ports/0/container     8080
/settings/services/adminpanel/ports/0/host          7080
/settings/services/adminpanel/api-client            true
/settings/services/adminpanel/env/ADMINPANEL_ETCD__ENDPOINTS__0..N-1
                                     http://etcd-node-<k>:2379 (k=1..N)
```

При N=0 (наблюдательный контур) сервис не создаётся: панели некуда
подключиться; лог с причиной.

### 3.4. `/workers/api_tls/etcdnode`

JSON расширяется необязательным полем `client_ca_key_pem` (PEM закрытого
ключа CA клиентских сертов). Пишет seed (bootstrap) и лидер EtcdNode
(перевыпуск серверного серта — §4.5); читают все агенты (серверный серт API,
клиентский CA и выпуск клиентских сертов). Инвариант: писатель, заменяющий
`cert_pem`/`key_pem`, СОХРАНЯЕТ `client_ca_key_pem` и `client_ca_pem`.
Панель читает из ключа ТОЛЬКО метаданные серта и `client_ca_pem`; закрытые
ключи (`key_pem`, `client_ca_key_pem`) панель не читает и не отдаёт.

### 3.5. `/workers/api_tls/clients/<name>`

Клиентские серты сервисов API (`api-client=true`). JSON:
`{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<unix>,"updated_by":"etcdnode"}`.
Пишет только лидер EtcdNode (выпуск/замена); читает сам сервис (панель
читает свой ключ `adminpanel`) и панель — для проверки наличия/валидности
сертов всех клиентов. Удаление сервиса из декларации ключ не удаляет.

### 3.6. Существующие ключи

- `/settings/docker/network` — имя сети контура; входит в хэш пароля и сеть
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

### 4.4. Клиентские серты API — сам выпускает EtcdNode

Лидер на каждом тике по декларации сервисов (`api-client=true`) обеспечивает
ключ `/workers/api_tls/clients/<name>`:

| Состояние ключа | Действие |
|---|---|
| отсутствует | выпустить серт CN `<name>`, EKU `clientAuth`, 3650 дней, подпись ключом `client_ca_key_pem`; записать JSON |
| не парсится / истёк / EKU не clientAuth / не сходится с `client_ca_pem` | перевыпустить и записать |
| валиден | ничего |

Внешней инициации выпуска нет: ни панель, ни оператор не запрашивают
генерацию; сервис лишь объявляет потребность (`api-client`), EtcdNode сам
знает, кому и что выпустить. Источник CA-материала —
`/workers/api_tls/etcdnode` (`client_ca_pem` + `client_ca_key_pem`); нет
ключа CA — лог «выпуск невозможен», повтор на следующем тике.

Сервис получает свой серт ИЗ etcd (env не используется): панель читает
`/workers/api_tls/clients/adminpanel`, перечитывает при изменении
`updated_unix` и перестраивает mTLS-клиент. Контейнер сервиса создаётся
независимо от наличия серта: без серта панель работает read-only по etcd
(мутации агентов недоступны и видны как ошибка проверки).

### 4.5. Серверный серт API — проверка и перевыпуск EtcdNode

Лидер сверяет `/workers/api_tls/etcdnode` с каноном серта: парсится,
не истёк, EKU `serverAuth`, подписан `client_ca_pem`, SAN покрывает
канонический набор (`etcdnode`, `etcd-seed`, `etcd-node-1..7`, `localhost`,
`host.docker.internal`, `127.0.0.1`) и фактические имена узлов.

| Состояние | Действие |
|---|---|
| ключа нет / не парсится / истёк / неверный EKU или подпись | выпустить серт CN `etcdnode` (EKU `serverAuth`, 3650 дней) ключом `client_ca_key_pem`, записать JSON с сохранением `client_ca_pem` и `client_ca_key_pem`, `updated_by: "etcdnode"` |
| SAN не покрывает канонический набор | перевыпустить с полным набором SAN |
| всё валидно | ничего |

Агенты применяют серверный серт при старте (канон API), поэтому после
перевыпуска лидер пишет в лог «требуется перезапуск узлов»; перезапуск —
штатная операция панели, автоматического рестарта в этой задаче нет.
Внешних кнопок выпуска/загрузки/удаления серта в панели нет (§6.7).

### 4.6. Seed-записи

В `BOOTSTRAP_WRITE` добавляются (только отсутствующие ключи):
`/settings/services/adminpanel/**`, `/settings/adminpanel/auth/passwordHash`,
`/settings/adminpanel/tls/{cert,key}`, а в JSON `/workers/api_tls/etcdnode`
— поле `client_ca_key_pem`.

### 4.7. Канон

- `arch/etcdnode/00-etcd-contract.md` — ветки, поле, писатели/читатели.
- новый `arch/etcdnode/processes/e-services.md` — все состояния и переходы.
- новый `arch/etcdnode/processes/f-api-tls.md` — состояния/переходы сверки и
  перевыпуска сертов (серверный и клиентские).
- `arch/etcdnode/01-agent.md` — лидерская функция сопровождения сервисов.
- `arch/etcdnode/07-api.md` — серт/дискавери: кто пишет, кто читает.
- `arch/etcdnode/README.md` — место функции в компоненте.

## 5. StartupPanel

### 5.1. Форма, пароль и ZIP

- Новое поле **пароль** (ввод, без эха; в `settings.json` ZIP хранится
  открытым текстом рядом с именем сети; в логи и статусы шагов не попадает).
- Пароль обязателен при старте нового контура (проверка на шаге
  `tls-settings`); при «уже запущено» не используется и не валидируется.
- Импорт ZIP подставляет пароль как остальные параметры формы.
- Хэш: `$sha256$<hex>`, hex = SHA-256(UTF8(password + network)) — простая
  конкатенация пароля и имени сети без соли.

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
- Перечень шагов становится 12: после `managed-nodes` добавлен
  `panel-ready` (контейнер `adminpanel` Running и docker-health `healthy`,
  дедлайн `nodeBootSec`, опрос `scanIntervalSec`), дальше `seed-exit`,
  `seed-remove`, `verify`.
- `already-running` при живых узлах и нездоровой панели выполняет ремонт
  (§5.5), а не просто падает.

### 5.5. Здоровье контура

Предикат «контур запущен и здоров»: сеть существует, ровно N работающих
`etcd-node-*`, контейнер `etcd-seed` отсутствует, контейнер `adminpanel`
работает и его docker-health — `healthy` (healthcheck образа бьёт в
собственный `/api/healthz` панели; для старт-панели это docker-факт, в сеть
ДЦ она не ходит).

- `already-running`: предикат истинен → `Ok` «Контур уже запущен», прогон
  `Completed`.
- `already-running`: managed-узлы работают, но панели нет/она не Running →
  **ремонт без зачистки узлов**: ensure контейнера `adminpanel` канонической
  спекой сервиса (есть — start; нет — create, 409 имени = успех; конкуренция
  с лидером EtcdNode безопасна), затем ожидание docker-health `healthy` в
  бюджете `nodeBootSec`; после — пересчёт предиката → `Completed`
  «уже запущено». Не поднялась за бюджет → `Failed` с причиной, **без
  зачистки** (живой контур не уничтожается).
- `already-running`: managed-узлы не работают → обычный прогон (cleanup
  остатков и полный старт).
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
`/etcd/api/*`, `/workers/api_tls/etcdnode` (только метаданные и
`client_ca_pem`), `/workers/api_tls/clients/*` (свой серт и проверка
клиентов), `/settings/adminpanel/**`, `/settings/services/**` (для проверки
клиентов), `/settings/docker/network`; кластерные метаданные —
`/v3/maintenance/status`, `/v3/cluster/member/list`,
`/v3/maintenance/alarm`. Источник — HTTP JSON gateway `/v3/*` (как в pg);
endpoints — env `ADMINPANEL_ETCD__ENDPOINTS__0..N-1`.

Снапшот в памяти, фоновый refresher — как в pg; при недоступности etcd
API отдаёт прежние данные, алерты `etcd-unreachable`/`snapshot-stale`.

### 6.4. Авторизация

- Форма входа — только пароль (имя пользователя не запрашивается).
- Хэш — `/settings/adminpanel/auth/passwordHash`; формат
  `$sha256$<hex>`, hex = SHA-256(UTF8(пароль + имя сети из
  `/settings/docker/network`)); сравнение constant-time, битый формат/
  отсутствие хэша/имени сети — fail-closed (вход невозможен).
- Cookie-сессия (ASP.NET cookie auth), срок 8 ч, `Secure`, HTTPS-only;
  без сессии все `/api/*` кроме `login`/`healthz` — 401 (default-deny).
- Rate-limit логина — как в pg (`LoginRateLimiter`).

### 6.5. HTTPS и порт

- Серверный серт и ключ читаются из `/settings/adminpanel/tls/{cert,key}`
  при старте и при обновлении настроек (перечитывание по тику).
- Слушает `8080` в контейнере; публикация `0.0.0.0:7080` выполняется
  EtcdNode по декларации сервиса. HTTP-режима нет.
- В образе — docker HEALTHCHECK: `curl -fk https://127.0.0.1:8080/api/healthz`;
  `/api/healthz` открыт (без cookie/mTLS), это docker-факт готовности для
  старт-панели (§5.5).
- Состояния панели — только в памяти; файлов/томов нет.

### 6.6. mTLS к агентам

- Клиентский серт — из etcd `/workers/api_tls/clients/adminpanel` (выпущен
  EtcdNode; env не используется), перечитывается при смене `updated_unix`.
- Доверие серверу — `client_ca_pem` из `/workers/api_tls/etcdnode`.
- URL инстансов — живые lease-ключи `/etcd/api/*` (failover по живым);
  нет живых — 503 + алерт `worker-api-unreachable` (target `etcdnode`).
- Периодический `/healthz` агентов — как в pg (`WorkerHealthPoller`),
  алерт `worker-unhealthy` (target `etcdnode`).

### 6.7. Мутации

| Действие | Реализация |
|---|---|
| «Поддерживать N узлов» | `PUT /api/etcd/config` панели → API агента `PUT /api/etcd/config` (через живой `/etcd/api/*`); валидация 0..7 и гвард кворума — на агенте, панель дублирует для UX |
| Рестарт узла | `POST /api/workers/etcdnode/{id}/restart` панели → `POST /api/restart` агента |
| Эффективный конфиг | `GET /api/workers/etcdnode/effective-config` → `GET /api/config` живого агента, read-only |
| Проверка сертов (read-only) | для каждого `/settings/services/*` с `api-client=true` проверить наличие и валидность `/workers/api_tls/clients/<name>` (парсится, не истёк, EKU clientAuth, сходится с `client_ca_pem`); плюс валидность серверного `/workers/api_tls/etcdnode`; результат — зелёный/красный список |

Кнопок выпуска/загрузки/удаления сертов в панели НЕТ: выпуск — зона
EtcdNode (§4.4–§4.5), «убрать серт» сломало бы managed-узлы (нет
env-фоллбека). Панель только показывает состояние и перезапускает узлы.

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
- Выпуск сертов лидером: клиентские по `api-client=true` (CN/EKU/ключ CA),
  серверный (проверка/перевыпуск SAN/срока/EKU); отсутствие ключа CA — лог.
- Хэш пароля: `$sha256$` от конкатенации, смена имени сети меняет хэш,
  неверный пароль.
- Хост для SAN: unix (`/info` Name), tcp, ssh (имя/IP).
- ZIP: пароль в `settings.json`, `tls/ca.key`, импорт без него — 400.
- Предикат здоровья/`already-running`; ремонт панели при живых узлах
  (create/start + ожидание `healthy`); отсутствие зачистки узлов.

### 7.2. Интеграционные

- Лидер создаёт/пересоздаёт/поднимает контейнер сервиса; смена лидера
  посреди операции; чужие контейнеры не трогаются.
- Лидер сам выпускает клиентские серты в etcd; валидный не перевыпускает,
  битый/истёкший — перевыпускает; серверный серт с неполным SAN —
  перевыпускает.
- mTLS: панель вызывает агента сертом из etcd; чужой серт — 401.
- Панель читает настройки из etcd и поднимает HTTPS; неверный/верный пароль.
- Панель: проверка сертов клиентов (все объявленные с `api-client` имеют
  валидный серт; отсутствие — красный статус, мутации недоступны).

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
8. Ремонт: остановить/удалить контейнер `adminpanel` при живых узлах →
   повторный «Старт» поднимает панель и ждёт `healthy`, узлы не тронуты.
9. Зачистка: нет контейнеров/томов/сети прогона; логи и docker-факты сняты
   до удаления.

### 7.4. Обязательные правила тестов

Динамические порты, GUID во всех именах, own-only teardown при любом
исходе, ассерт чистоты, телеметрия до удаления, без скипов; сборка и тесты —
две отдельные команды, тесты с `--no-build`; после серий — зачистка.

## 8. Этапы

1. **arch-first:** контракты `/settings/services/**`, `/settings/adminpanel/**`,
   `client_ca_key_pem`, `/workers/api_tls/clients/<name>`, процессы
   `e-services` и `f-api-tls`, правки канона старт-панели; новый канон
   `arch/adminpanel/**`.
2. **EtcdNode:** парсер/валидатор сервисов, процесс сопровождения, выпуск
   и сверка сертов, seed-записи, тесты.
3. **StartupPanel:** пароль и ZIP, CA-ключ, серт панели, образы, здоровье,
   зачистка, тесты.
4. **AdminPanel:** перенос/переименование/trim, auth, HTTPS, mTLS, сборка
   образа, тесты.
5. **Приёмка и документация:** полный прогон §7.3, README/roadmap, чистка.

## 9. Риски и краевые случаи

- Нет хоста в `GET /info` (unix) — шаг `tls-settings` падает с причиной.
- Порт 7080 занят — create контейнера панели падает, лог агента; `verify`
  старт-панели падает, зачистка прогона.
- Нет ключа CA в etcd (старая установка) — серты не выпускаются, явный лог;
  панель работает read-only по etcd, проверка сертов красная.
- Смена имени сети ломает хэш пароля: старый пароль перестаёт подходить;
  лечится новой установкой/перезаписью ключа (вне UI).
- Пароль утерян — восстановления из UI нет (вне объёма).
- Панель падает — лидер пересоздаёт контейнер (новый клиентский серт).
- etcd недоступен на старте панели — retry refresher'а, вход fail-closed.
