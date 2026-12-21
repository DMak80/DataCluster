# Этап 2 — Контракты панелей: план

Ветка задачи: `feat-etcd-gateway`.
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
План этапа 1 (образец структуры): [`../stage-1/plan.md`](../stage-1/plan.md).
Этап: 2 — «Контракты панелей» (канон `arch/adminpanel/**` и
`arch/startup-panel/**`, только документация). Зависимость: этап 1 [→ 1] —
принят (коммит `b7e27a3`, канон `arch/etcdnode/**` — `07`, `09`, `10`,
процессы `g`, `h`).
Статус: план на ревью.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Исходное состояние и расхождения](#2-исходное-состояние-и-расхождения)
3. [Контрактные решения плана](#3-контрактные-решения-плана)
4. [Карта «спека → задачи»](#4-карта-спека--задачи)
5. [Задачи по файлам](#5-задачи-по-файлам)
6. [Проверки (гейты)](#6-проверки-гейты)
7. [Риски и непроверенное](#7-риски-и-непроверенное)
8. [Вопросы](#8-вопросы)
9. [Передача этапу 3](#9-передача-этапу-3)

## 1. Цель и границы этапа

### 1.1. Цель

Канон панелей приведён в соответствие со спекой и принятым каноном EtcdNode:

- **AdminPanel**: панель полностью перестаёт подключаться к etcd — чтение
  ключей через `POST /api/admin-panel/keys` (точные префиксы + список
  разрешённых), кластерные метаданные через `/api/admin-panel/cluster/*`,
  запись декларации через `PUT /api/admin-panel/config`, входные точки API из
  env-декларации seed, клиентский сертификат через env, живой список узлов —
  из discovery (спека §5, §4.4–§4.5);
- **StartupPanel**: пароль etcd задаёт оператор в панели, панель генерирует
  временный CA и бутстрап-клиентский серт, передаёт пароль seed операцией
  `POST /api/etcd/password` на фазу бутстрапа (спека §3.3, §3.6, §7 п.2).

### 1.2. Что НЕ делается

- Код панелей, агента, харнесса, `deploy/`, `docker/`, `src/`, тесты —
  этапы 3–13 (этап docs-only).
- `arch/etcdnode/**` и `arch/README.md`: канон принята на этапе 1 и
  согласована с панелями по ссылкам; правки в неё этапом 2 НЕ вносятся
  (см. вопрос 8.6 про указатели «этап 2» в `arch/etcdnode/**`).
- Сужение списка разрешённых префиксов чтения панелью — roadmap `t06`
  (на этапе 2 список разрешённых = все ключи, как зафиксировано в
  `arch/etcdnode/09-api-sections.md` §5).
- Редактирование `/settings/**` из админ-панели — roadmap `t04`.
- Переименование файлов канона (в т.ч. `arch/adminpanel/02-etcd-contract.md`
  — имя сохраняется, меняется только содержание).
- Новые задачи roadmap, новые численные бюджеты, новые компоненты.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Обновлены все файлы из §5: `arch/adminpanel/{README,01-architecture,02-etcd-contract,03-panels}.md`,
   `arch/startup-panel/{README,01-module,02-api,03-startup-process,04-tls-zip,05-deployment}.md`.
2. В `arch/adminpanel/**` не осталось утверждений: «панель читает etcd»,
   `ADMINPANEL_ETCD__ENDPOINTS`, вызовов etcd-gateway (`/v3/*`),
   `POST /api/restart`, `POST /api/workers/etcdnode/{id}/restart`.
3. В `arch/startup-panel/**` не осталось: «12 шагов» (теперь 13),
   «обращения к API узлов запрещены» без бутстрап-исключения, «БЕЗ
   host-портов» у seed-шага без бутстрап-публикации; пароль etcd и временный
   CA описаны во всех Затронутых документах.
4. Факты не дублируются: тела операций EtcdNode — только `arch/etcdnode/07`
   §2; правила приёма временного CA — только `arch/etcdnode/09` §4; имена
   env входных точек — только `arch/etcdnode/00` §6.1; документы панелей
   на них ссылаются.
5. Ссылки строго иерархичны и разрешимы (гейты §6.6–§6.7).
6. Вопросы §8 закрыты ответом лида/заказчика; принятые ответы отражены в
   каноне (если ответ изменил прочтение — правки в задачи §5 до реализации).
7. `git status --short` показывает только `arch/adminpanel/**`,
   `arch/startup-panel/**` и файлы этого этапа `plan.md`, `review.md`.
8. Ревью плана и затем ревью правок канона приняли результат.

Сборка и тесты не запускаются: на этапе 2 исполняемого кода нет.

## 2. Исходное состояние и расхождения

### 2.1. Что уже есть в каноне (вход этапа 2)

Канон EtcdNode (этап 1, принят) — источник фактов, на который панели
ссылаются, не дублируя:

- `arch/etcdnode/07-api.md` §2 — таблица операций и тела
  (`POST /api/admin-panel/keys`, `GET/PUT /api/admin-panel/config`,
  `cluster/members|alarms|maintenance`, `POST /api/etcd/password`);
  §3 — discovery (формат массива, опрос раз в 5 с, хранение последнего
  списка);
- `arch/etcdnode/09-api-sections.md` §2–§5 — секции и CN (`adminpanel` →
  только `/api/admin-panel/*`), клиентские серты, бутстрап-исключение
  (временный CA, `ETCDNODE_BOOTSTRAP_CA_PEM`, серт панели CN `seed`, только
  `POST /api/etcd/password` на seed), redaction секретов;
- `arch/etcdnode/10-etcd-auth.md` §3 — источники пароля (стартовая панель —
  seed по временному CA);
- `arch/etcdnode/00-etcd-contract.md` §1 — ключи и читатели
  (`/workers/api_tls/clients/<name>` — сервис получает `cert_pem`+`key_pem`
  через env; `/settings/adminpanel/**` — доставляются панели через env);
  §6.1 — env входных точек `ADMINPANEL_API__ENDPOINTS__0..N`;
  §7 — форматы `/settings/adminpanel/**` и доставка через env;
- `arch/etcdnode/01-agent.md` §2–§3 — бутстрап-исключение seed (host
  loopback на фазу бутстрапа) и env seed, включая
  `ETCDNODE_BOOTSTRAP_CA_PEM`.

### 2.2. Расхождения AdminPanel (закрывает этап 2)

Нумерация — по текущему состоянию файлов worktree (принятый канон этапа 1).

| # | Где сейчас | Что противоречит спеке/канону | Задача |
|---|---|---|---|
| A-1 | `arch/adminpanel/README.md:12-14` | «читает etcd … управляет декларацией состава и рестартом узлов» | 4 |
| A-2 | `arch/adminpanel/README.md:30-32` | «Чтение etcd — по 02; мутации … (декларация N и рестарт узла)» | 4 |
| A-3 | `arch/adminpanel/README.md:35-36` | «mTLS к агентам сертом из etcd» | 4 |
| A-4 | `arch/adminpanel/README.md:44-45` | «Единственный источник данных — etcd» | 4 |
| B-1 | `arch/adminpanel/01-architecture.md:13-18` | `SnapshotRefresher` → etcd `/v3/*`; URL мутаций — `/etcd/api/*` | 2 |
| B-2 | `arch/adminpanel/01-architecture.md:26,29-32` | проект `Etcd` — «gateway /v3/*»; зависимость `Shared.Etcd` | 2 |
| B-3 | `arch/adminpanel/01-architecture.md:62-64` | серт/ключ панели читаются из etcd «по тику обновления настроек» | 2 |
| B-4 | `arch/adminpanel/01-architecture.md:75-84` | клиентский серт читается из etcd; доверие — `client_ca_pem` из etcd; URL — lease-ключи `/etcd/api/*` | 2 |
| B-5 | `arch/adminpanel/01-architecture.md:92-94` | отказы: «etcd недоступен», «etcd-чтение работает» без серта | 2 |
| B-6 | `arch/adminpanel/01-architecture.md:101,107-108` | env `ADMINPANEL_ETCD__ENDPOINTS__0..N-1`; «источники — etcd» | 2 |
| C-1 | `arch/adminpanel/02-etcd-contract.md:9-14` | транспорт — HTTP JSON gateway etcd `/v3/*` | 1 |
| C-2 | `arch/adminpanel/02-etcd-contract.md:16-33` | чтение ключей напрямую из etcd; `/etcd/api/*`; свой `key_pem` из etcd | 1 |
| C-3 | `arch/adminpanel/02-etcd-contract.md:35-44` | кластерные метаданные через `/v3/*` etcd | 1 |
| C-4 | `arch/adminpanel/02-etcd-contract.md:65-74` | poll читает etcd | 1 |
| C-5 | `arch/adminpanel/02-etcd-contract.md:80-86` | мутации: `PUT /api/etcd/config` агента; `POST /api/restart` | 1 |
| C-6 | `arch/adminpanel/02-etcd-contract.md:90-98` | сбои: «нет живых /etcd/api/*» | 1 |
| D-1 | `arch/adminpanel/03-panels.md:20-22` | UI-эндпоинты: прокси `PUT /api/etcd/config`; `POST …/restart`; прокси `GET /api/config` | 3 |
| D-2 | `arch/adminpanel/03-panels.md:50,53-63` | карточка «Воркеры»: рестарт; серты «через API» без redaction-канона | 3 |
| D-3 | `arch/adminpanel/03-panels.md:76` | алерт `worker-api-unreachable`: «нет живых /etcd/api/*» | 3 |

### 2.3. Расхождения StartupPanel (закрывает этап 2)

Полный перечень — §8 плана этапа 1 (передача этапу 2); сверено с текущим
состоянием файлов:

| # | Где сейчас | Что противоречит спеке/канону | Задача |
|---|---|---|---|
| E-1 | `arch/startup-panel/README.md:21-24` | параметры оператора — без пароля etcd | 10 |
| E-2 | `arch/startup-panel/README.md:25-27` | TLS-пакет — без временного CA | 10 |
| E-3 | `arch/startup-panel/README.md:66-67` | «обращения к API узлов запрещены» без бутстрап-исключения | 10 |
| F-1 | `arch/startup-panel/01-module.md:13` | состав Core — без пароля etcd, временного CA, вызова password | 8 |
| F-2 | `arch/startup-panel/01-module.md:18-19,51-55` | «панель ничего не … не вызывает API узлов» / «обращения … ЗАПРЕЩЕНЫ» без исключения | 8 |
| G-1 | `arch/startup-panel/02-api.md:20-21,30-36,116-123` | `StartupParameters` и форма — без пароля etcd | 6 |
| H-1 | `arch/startup-panel/03-startup-process.md:33-46` | 12 шагов: нет шага установки пароля etcd; шаг `seed-create` — «БЕЗ host-портов» без бутстрап-публикации; нет вызова `POST /api/etcd/password` | 7 |
| H-2 | `arch/startup-panel/03-startup-process.md:48-54` | env seed в `tls-settings` — без `ETCDNODE_BOOTSTRAP_CA_PEM` и временного CA | 7 |
| H-3 | `arch/startup-panel/03-startup-process.md:56-69` | ветвь `already-running` — молчит про пароль etcd | 7 |
| I-1 | `arch/startup-panel/04-tls-zip.md:13-19` | TLS-таблица — без временного CA и бутстрап-клиентского серта панели | 5 |
| I-2 | `arch/startup-panel/04-tls-zip.md:42-79` | ZIP `settings.json` — без пароля etcd (см. вопрос 8.5) | 5 |
| J-1 | `arch/startup-panel/05-deployment.md:21-33` | compose — нет маршрута панели к host loopback (bootstrap-вызов password) | 9 |

### 2.4. Расхождения вне этапа 2

- `arch/etcdnode/**`: канон этапа 1 принят; указатели «(этап 2)»/«(этап 2/7)»
  в нём — отсылки к работкам вне канона-этапа 2 (код этапов 7, 10–11) и
  остаются как есть; трогать `arch/etcdnode/**` на этапе 2 запрещено
  (вопрос 8.6).
- `AGENTS.md` проекта — не правится никогда.

## 3. Контрактные решения плана

Решения — то, что должно попасть в канон. Каждая таблица/факт указывает, в
каком файле он живёт ЕДИНСТВЕННЫЙ РАЗ; остальные документы ссылаются.

### 3.1. AdminPanel: источник данных и транспорт

Единственное место — `arch/adminpanel/02-etcd-contract.md` (имя файла
сохраняется; заголовок — «контент данных через API EtcdNode»); на него
ссылаются `01-architecture.md`, `03-panels.md`, `README.md`.

- Панель не подключается к etcd: ни ключей, ни кластерных вызовов, ни
  `/etcd/api/*`. Единственный источник данных — API EtcdNode, секция
  `/api/admin-panel/*` (mTLS, CN `adminpanel` —
  [arch/etcdnode/09-api-sections.md](../../../../arch/etcdnode/09-api-sections.md)
  §2; операции и тела —
  [arch/etcdnode/07-api.md](../../../../arch/etcdnode/07-api.md) §2).
- Чтение ключей — `POST /api/admin-panel/keys` с точными префиксами панели.
  Набор префиксов панели — строки первой колонки таблицы «Читаемые ключи»
  (маппинг ключ → модель снапшота — панельный факт, живёт в `02` §2); тело
  операции и ответ — канон `arch/etcdnode/07` §2 (не дублировать). Список
  разрешённых на стороне агента = все ключи (сужение — roadmap `t06`);
  redaction — `arch/etcdnode/09` §5 (не дублировать).
- Кластерные метаданные — `GET /api/admin-panel/cluster/{members,alarms,maintenance}`;
  JSON-формы — канон `arch/etcdnode/07` §2 (не дублировать); маппинг в
  модель `EtcdStatus` — панельный факт (`02` §3).
- Входные точки API — env-декларация seed
  `ADMINPANEL_API__ENDPOINTS__0..N` — единственное место имени:
  [arch/etcdnode/00-etcd-contract.md](../../../../arch/etcdnode/00-etcd-contract.md)
  §6.1 (не дублировать значение/состав).
- Клиентский сертификат панели — `cert_pem`+`key_pem` через env контейнера
  (инжектирует лидер EtcdNode при создании контейнера —
  [arch/etcdnode/00-etcd-contract.md](../../../../arch/etcdnode/00-etcd-contract.md)
  §1, [arch/etcdnode/09-api-sections.md](../../../../arch/etcdnode/09-api-sections.md)
  §3); имена env — вопрос 8.1.
- Доверие серверным сертам агентов — `client_ca_pem` (редaction-разрешённое
  поле `arch/etcdnode/09` §5); источник для панели на первых вызовах —
  вопрос 8.2.
- Живой список узлов — discovery: входные точки опрашиваются, пока одна не
  ответит; далее `GET /api/discovery/nodes` раз в 5 с; последний полученный
  список хранится и используется при сбое опроса. Механика ключа и формат
  массива — `arch/etcdnode/07` §3; поведение клиента-панели — единственное
  место `arch/adminpanel/02` §5.
- Внутренний UI-API панели (browser → `DataCluster.AdminPanel.Api`) не
  меняется: меняются только источники данных панели (спека §5.2).

### 3.2. AdminPanel: мутации и операции без панели-рестарта

Единственное место — `arch/adminpanel/02-etcd-contract.md` §6 и
`arch/adminpanel/03-panels.md` §1/§3.

| Действие панели | Путь | Прокси на агент (секция `admin-panel`) |
|---|---|---|
| «Поддерживать N узлов» | UI `PUT /api/etcd/config` (путь панели не меняется) | `PUT /api/admin-panel/config` (тело и коды — `arch/etcdnode/07` §2) |
| Эффективный конфиг | UI `GET /api/workers/etcdnode/effective-config` | `GET /api/admin-panel/config` |
| Проверка сертов | поле `certs` ответа `GET /api/workers` (отдельного эндпоинта нет) | данные — из `POST /api/admin-panel/keys` с redaction (`arch/etcdnode/09` §5) |
| Останов/рестарт узла | НЕТ: операция EtcdNode, панель её не вызывает (`arch/etcdnode/07` §2, `arch/etcdnode/README.md` §4) | — |

UI-маршрут `POST /api/workers/etcdnode/{id}/restart` и его прокси
`POST /api/restart` удаляются без замены (подтверждение рестарта в UI —
только текст об операции EtcdNode; кнопка убирается).

### 3.3. AdminPanel: конфиг и env панели

Единственное место списка env — `arch/adminpanel/01-architecture.md` §8.

| Env | Источник | Назначение |
|---|---|---|
| `ADMINPANEL_API__ENDPOINTS__0..N` | декларация seed (`arch/etcdnode/00` §6.1 — единственное место) | входные точки API EtcdNode |
| клиентский серт и ключ панели | лидер EtcdNode при создании контейнера (имена — вопрос 8.1) | mTLS-клиент к агентам |
| `client_ca_pem` | источник — вопрос 8.2 | доверие серверным сертам агентов |
| значения `/settings/adminpanel/**` (хэш пароля, TLS-серты) | env-доставка — `arch/etcdnode/00` §7 (единственное место) | login fail-closed, HTTPS |

Пароль etcd в env панели нет: панель пароль etcd не получает и не хранит
(он живёт только у стартовой панели и в памяти контура —
`arch/etcdnode/10-etcd-auth.md` §2).

### 3.4. AdminPanel: алерты (имена видов сохраняются)

Единственное место — `arch/adminpanel/03-panels.md` §4. Переименование
видов алертов НЕ вводится (UI-контракт вне этапа 2); меняются только
условия, где они опирались на etcd:

| kind | Новое условие |
|---|---|
| `etcd-unreachable` | EtcdNode API недоступен ≥ 2 тиков refresher (было: etcd недоступен) |
| `worker-api-unreachable` | список discovery пуст: все входные точки не отвечают (было: нет живых `/etcd/api/*`) |
| `etcd-endpoint-down`, `etcd-no-quorum`, `etcd-alarm`, `snapshot-*`, `worker-unhealthy` | без изменений |

### 3.5. StartupPanel: пароль etcd оператора

Единственные места: параметры — `arch/startup-panel/02-api.md` §2/§2.1;
генерация/хранение — `arch/startup-panel/04-tls-zip.md`; исполнение —
`arch/startup-panel/03-startup-process.md`.

- Параметр формы `etcdPassword` — отдельное поле рядом с паролем контура;
  хранится только в памяти панели; в `detail` шагов и логи не попадает
  (как остальные секреты — `arch/startup-panel/01-module.md` §4).
- Валидация: для НОВОГО контура пароль обязателен (шаг `tls-settings` —
  `Failed`, как и для пароля контура); при `already-running` пароль etcd не
  используется и не валидируется (пароль etcd уже установлен контуром,
  панель его не передаёт).
- ZIP export/import: поле `etcdPassword` в `settings.json` — решение по
  вопросу 8.5 (прочтение плана: включается, панель «хранит пароль и может
  его сохранять» — спека §3.3).
- Пароль etcd в env контейнеров НЕ передаётся: в seed он передаётся только
  HTTP-вызовом `POST /api/etcd/password` (`arch/etcdnode/10-etcd-auth.md`
  §2, §5); гейт §6.4.

### 3.6. StartupPanel: временный CA и бутстрап-серты

Единственные места: генерация — `arch/startup-panel/04-tls-zip.md` §1;
потребление/правила приёма — канон `arch/etcdnode/09-api-sections.md` §4 и
`arch/etcdnode/10-etcd-auth.md` §3–§4 (панели-документы на них ссылаются,
правила приёма не дублируют).

- Панель на каждом старте генерирует ВРЕМЕННЫЙ CA (параметры — вопрос 8.4)
  и бутстрап-клиентский серт: CN `seed`, EKU `clientAuth` (единственное
  место CN/EKU — `arch/etcdnode/09` §4; `04-tls-zip` только генерирует и
  ссылается).
- Временный CA и бутстрап-серт — только в памяти прогона; в ZIP НЕ входят;
  после успешного бутстрапа не используются.
- env seed дополнительно получает публичную часть временного CA —
  `ETCDNODE_BOOTSTRAP_CA_PEM` (единственное место env —
  `arch/etcdnode/01-agent.md` §3; `03-startup-process` §3 только перечисляет
  env-состав seed со ссылкой).
- серверный TLS-материал seed (серт/ключ API) панель генерит и передаёт в
  env seed как и сейчас (`arch/startup-panel/04-tls-zip.md` §1); SAN
  серверного серта — канонический набор с `host.docker.internal`/`127.0.0.1`
  (`arch/etcdnode/00-etcd-contract.md` §1 «Параметры выпуска сертов API»),
  чего достаточно для вызова через хост-шлюз панели.

### 3.7. StartupPanel: бутстрап-вызов password и публикация seed

Единственные места: шаги — `arch/startup-panel/03-startup-process.md` §3;
маршрут доступа — `arch/startup-panel/05-deployment.md` §2; правила приёма
на стороне seed — `arch/etcdnode/09` §4, `arch/etcdnode/01-agent.md` §2.

- Шаг `seed-create` создаёт контейнер `etcd-seed` с ПУБЛИКАЦИЕЙ API только
  на host loopback: `127.0.0.1:<host-port>:8080`; host-port — динамический
  свободный порт; иных host-портов нет.
- Новый шаг `etcd-password` (между `seed-create` и `etcd-init`; всего шагов
  13): вызов `POST /api/etcd/password` к API seed по host loopback через
  хост-шлюз (`host.docker.internal` — compose `extra_hosts`,
  `arch/startup-panel/05-deployment.md` §2) с бутстрап-клиентским сертом и
  временным CA; тело и коды — `arch/etcdnode/07` §2 / `10-etcd-auth.md` §5
  (не дублировать); docker-факт завершения — 200 на вызов; дедлайн —
  `nodeBootSec`, опрос — `scanIntervalSec` (новых бюджетов нет).
- Жизненный цикл публикации (решение заказчика, вопрос 8.3 закрыт):
  публикация вводится при создании seed-контейнера (`seed-create`), активна
  на время всего сид-процесса (бутстрап auth/учётки, записи ключей, доводка
  managed-состава, передача лидерства, самовывод seed из member list) и
  СНИМАЕТСЯ ВМЕСТЕ С ОСТАНОВКОЙ контейнера seed (`seed-exit`): у
  остановленного контейнера docker порт не транслирует; отдельной операции
  «снять публикацию» нет. Спека §3.6 верна как есть: «после бутстрапа
  публикация снимается» выполняется остановкой контейнера. Окно — только
  host loopback.
- Ветви `already-running`: пароль etcd не передаётся и не валидируется;
  ремонт панели (`already-running` ветвь (б)) — без изменений.

### 3.8. StartupPanel: инвариант «API узлов» с исключением

Единственное место формулировки — `arch/startup-panel/01-module.md` §4
(инварианты); `README.md` §4 и `01-module.md` §1 на неё ссылаются.

- Базовый инвариант сохраняется: панель вне сети ДЦ, статусы шагов —
  ТОЛЬКО docker-факты.
- Единственное исключение — фаза бутстрапа прогона: `POST /api/etcd/password`
  к API seed на host loopback (шаг `etcd-password`, §3.7). Исключение
  НЕ распространяется на discovery, чтение ключей и прочие вызовы: они
  остаются за EtcdNode/админ-панелью.

## 4. Карта «спека → задачи»

| Спека | Требование этапа 2 | Задачи |
|---|---|---|
| §7 п.2 (AdminPanel) | чтение через API: префиксы + список разрешённых | 1 (§1–§2) |
| §7 п.2 (AdminPanel) | кластерные метаданные | 1 (§3), 3 (§4) |
| §7 п.2 (AdminPanel) | входные точки API | 1 (§5), 2 (§8) |
| §7 п.2 (AdminPanel) | клиентский сертификат через env | 1 (§1), 2 (§5–§6), вопросы 8.1–8.2 |
| §7 п.2 (StartupPanel) | пароль оператора | 6, 7, 10 |
| §7 п.2 (StartupPanel) | временный CA | 5, 7, 10 |
| §3.3 п.1–2 | оператор задаёт пароль; панель генерит временный CA и env seed | 5, 6, 7 |
| §3.4 | полный перезапуск: панель заново передаёт пароль seed | 7 (шаг `etcd-password` идемпотентен к повторному прогону) |
| §3.6 | доступ панели к API seed через host loopback | 7, 9 |
| §4.4 | входные точки из декларации; discovery раз в 5 с; хранение последнего списка | 1 (§5) |
| §4.5 | чтение ключей панелью: точные префиксы, список разрешённых | 1 (§2) |
| §5.1 | панель полностью перестаёт подключаться к etcd | 1–4 |
| §5.2 | чтение/запись/discovery/сертификат через env; UI-API не меняется; etcd-клиент убирается | 1–3 |
| §5.3 | роль e-services и UI-логика без изменений; `/settings/**`-редактирование вне объёма | 4 |
| §6.3 | приёмка панели: новый шаг установки пароля etcd | 7 (13 шагов) |
| §2.4–2.5 (решения) | пароль задаёт оператор; бутстрап панель → seed | 5–7, 10 |

## 5. Задачи по файлам

### 5.0. Файлы и порядок задач

Файлы этапа (создание новых — нет; все правки in-place):

| Файл | Задача |
|---|---|
| `arch/adminpanel/02-etcd-contract.md` | 1 |
| `arch/adminpanel/01-architecture.md` | 2 |
| `arch/adminpanel/03-panels.md` | 3 |
| `arch/adminpanel/README.md` | 4 |
| `arch/startup-panel/04-tls-zip.md` | 5 |
| `arch/startup-panel/02-api.md` | 6 |
| `arch/startup-panel/03-startup-process.md` | 7 |
| `arch/startup-panel/01-module.md` | 8 |
| `arch/startup-panel/05-deployment.md` | 9 |
| `arch/startup-panel/README.md` | 10 |
| (сквозная сверка всех файлов выше) | 11 |

Порядок и зависимости:

- Трек AdminPanel: 1 → 2 → 3 → 4 (сначала контракт данных — источник
  фактов, на который ссылаются архитектура, страницы и README).
- Трек StartupPanel: 5 → 6 → 7 → 8 → 9 → 10 (сначала генерация TLS/параметры
  — источники фактов; процесс 7 ссылается на 5 и 6, инварианты 8 — на 7;
  README 10 — сводка последним).
- Задача 11 — после задач 1–10 (сквозная сверка).
- Треки независимы друг от друга (разные файлы — «один файл — один трек»);
  внутри трека — строго по порядку: новые/основные факты вводятся до
  правок, которые на них ссылаются.

Оговорка о временном расхождении (принцип «факты раньше ссылок»): задачи 7
и 8 ссылаются на `05-deployment.md` §2 (`extra_hosts`/`host.docker.internal`),
который вводит задача 9 (позже), а задача 2 ссылается на `03-panels.md` §4,
который правит задача 3 (позже). Обе цели ссылок СУЩЕСТВУЮТ в базовом
коммите — задачи правят их содержание, а не создают разделы; временное
расхождение содержания до завершения задач 3 и 9 допустимо и проверяется
задачей 11 (сквозная сверка после всех задач). Перестановка задач не
вводится: номера задач и карта §4 стабильны.

Запись ссылок в инструкциях задач (правило переноса в `arch/`): markdown-
ссылки в «точном составе изменений» записаны ТАК, КАК будут записаны в
канон-файл — текст ссылки И цель в скобках относительны каталога канона-
файла (например, `[../etcdnode/07-api.md](../etcdnode/07-api.md)` из
`arch/adminpanel/…`, `[03-startup-process.md](03-startup-process.md)` из
`arch/startup-panel/…`), а НЕ этого плана. При записи в `arch/` ссылку
копировать дословно; цели «план-относительные» (`../../../../arch/…`) в
канон НЕ переносятся. Ссылки самого плана (§§1–4, 6–9) — план-относительные,
это проза плана, не канон.

Каждый факт вводится в своём единственном месте (§3) и более нигде не
копируется.

Вопросы §8 закрыты (2026-12-21): прочтения 1, 2, 4, 5, 6 приняты лидом;
вопрос 3 решён заказчиком — публикация seed снимается остановкой
`seed-exit` (не удалением `seed-remove`); задачи ниже уже соответствуют
ответам; ссылки «(вопрос N)» в тексте — отсылки к зафиксированным ответам.

### Задача 1 — `arch/adminpanel/02-etcd-contract.md`

**Цель:** единственное место панельного контракта данных: чтение и
кластерные метаданные через API EtcdNode, discovery, мутации, сбои.
Имя файла сохраняется; заголовок и уровень-строка обновляются.

**Файл:** `arch/adminpanel/02-etcd-contract.md`.

**Точный состав изменений:**

1. Заголовок: «AdminPanel: контракт данных через API EtcdNode». Уровень-
   строка: родитель — [README.md](README.md); соседи —
   [01-architecture.md](01-architecture.md), [03-panels.md](03-panels.md);
   канон операций —
   [../etcdnode/07-api.md](../etcdnode/07-api.md),
   секции/авторизация/redaction —
   [../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md).
2. §1 «Транспорт» — заменить целиком: панель к etcd не подключается — не
   читает ключи, не выполняет кластерные вызовы etcd (список членов,
   статус, тревоги — операции секции), не использует lease-ключи живости
   агентов; единственный источник — API EtcdNode, секция
   `/api/admin-panel/*`, mTLS, CN `adminpanel` (ссылка на
   `arch/etcdnode/09` §2); клиентский серт — из env (§2 «Читаемые ключи»,
   строка `/workers/api_tls/clients/<name>`); доверие серверным сертам —
   `client_ca_pem` (источник — вопрос 8.2); watch нет, обновление —
   poll-цикл (§5).
3. §2 «Читаемые ключи» — сохранить таблицу маппинга «ключ/префикс → модель
   → канон» (это панельный факт), но: убрать строку `/etcd/api/*` (замена —
   §5 «Discovery»); строку `/workers/api_tls/clients/<name>` переписать:
   «свой `adminpanel` — `cert_pem`+`key_pem` получаются через env при
   создании контейнера ([../etcdnode/00](../etcdnode/00-etcd-contract.md)
   §1); чужие клиенты — только `cert_pem` через `keys` с redaction
   ([../etcdnode/09](../etcdnode/09-api-sections.md) §5)»;
   преамбулу таблицы: чтение — `POST /api/admin-panel/keys`, точные
   префиксы панели, список разрешённых на стороне агента = все ключи
   (сужение — roadmap `t06`), тело/ответ операции —
   [../etcdnode/07](../etcdnode/07-api.md) §2 (не
   дублировать); абзац после таблицы переписать: панель не пишет etcd;
   свой `key_pem` живёт только в env контейнера, в API/UI/логи панели не
   отдаётся.
4. §3 «Кластерные метаданные» — заменить таблицу вызовов `/v3/*` на строки:
   `GET /api/admin-panel/cluster/members|alarms|maintenance` (тело —
   [../etcdnode/07](../etcdnode/07-api.md) §2, не
   дублировать); маппинг в `EtcdStatus` — сохранить (панельный факт).
5. §4 «Модель снапшота» — без изменений, кроме строки `WorkerEndpoint`:
   источник — ответ discovery
   ([../etcdnode/07](../etcdnode/07-api.md) §3).
6. §5 «Poll и discovery» — переписать: тик refresher
   (`AdminPanel:Etcd:RefreshIntervalSeconds`, 3 c) вызывает `keys` +
   `cluster/*`; входные точки — env `ADMINPANEL_API__ENDPOINTS__0..N`
   (ссылка на [../etcdnode/00](../etcdnode/00-etcd-contract.md)
   §6.1 — единственное место); порядок: входные точки опрашиваются, пока
   одна не ответит; далее discovery `GET /api/discovery/nodes` раз в 5 с;
   последний полученный список хранится и используется при сбое опроса; все
   входные точки мертвы — повтор опроса входных точек; замена снапшота
   атомарна; сбойный тик ничего не меняет.
7. §6 «Мутации» — заменить таблицу ровно таблицей §3.2 этого плана; строку
   «Рестарт узла» УДАЛИТЬ (панель останов/подъём узла не вызывает —
   операция EtcdNode); «Поддерживать N узлов»: UI-путь панели
   `PUT /api/etcd/config` проксируется на `PUT /api/admin-panel/config`
   живого агента (валидация и коды — на агенте,
   [../etcdnode/07](../etcdnode/07-api.md) §2).
8. §7 «Обработка сбоев» — заменить таблицу: «список discovery пуст (все
   входные точки не отвечают)» → мутации и чтение — 503 + critical-алерт
   `worker-api-unreachable`; «API-нода умерла между тиками» → failover на
   следующий живой endpoint из списка discovery; «кворума нет» — без
   изменений; «битый JSON» → элемент `{"key","error"}` в ответе `keys`
   ([../etcdnode/09](../etcdnode/09-api-sections.md) §5);
   «все endpoints недоступны» → прежний снапшот, `reachable=false`, алерт
   `etcd-unreachable`; «нет клиентского серта» → вызовы API недоступны
   (mTLS), панель в режиме «нет данных» (см. задачу 2, п.5).

**Проверка:** `grep -n "/v3/\|ADMINPANEL_ETCD\|/etcd/api/\*\|POST /api/restart"
arch/adminpanel/02-etcd-contract.md` — пусто; `grep -n "keys\|cluster/"`
показывает строки-ссылки на `arch/etcdnode/07` §2; JSON-тела операций не
скопированы: `grep -n "value_b64\|prefixes\|member_id"
arch/adminpanel/02-etcd-contract.md` — пусто.

### Задача 2 — `arch/adminpanel/01-architecture.md`

**Цель:** архитектура панели: потоки через EtcdNode API, env-конфигурация,
mTLS-сертификат через env, отказы.

**Файл:** `arch/adminpanel/01-architecture.md`.

**Точный состав изменений:**

1. §1: `SnapshotRefresher` → EtcdNode API (`keys` + `cluster/*`), а не
   прямые вызовы etcd; мутации → та же секция `/api/admin-panel/*` по URL из списка
   discovery; «API не ходит в etcd на каждый пользовательский запрос» →
   «API не ходит в EtcdNode API на каждый пользовательский запрос: только
   текущий снапшот; отказ API не роняет UI».
2. §2: строка проекта `DataCluster.AdminPanel.Etcd` — роль «клиент EtcdNode
   API (`keys`, `cluster/*`, config), discovery, `SnapshotRefresher`,
   `SnapshotStore`, mTLS-грань к агентам»; в строке зависимостей убрать
   `Shared.Etcd` (клиент etcd из панели убирается — спека §5.2); runtime-
   состояние агентов — `/healthz` и `GET /api/admin-panel/config`
   (ссылка на [02-etcd-contract.md](02-etcd-contract.md) §6).
3. §5: серт/ключ панели читаются из env контейнера при старте
   (доставка — [../etcdnode/00](../etcdnode/00-etcd-contract.md)
   §7; имена — вопрос 8.1); «по тику обновления настроек» УДАЛИТЬ (источник
   — env, не etcd); публикация 7080 и HEALTHCHECK — без изменений.
4. §6: клиентский серт панели — env контейнера
   ([../etcdnode/09](../etcdnode/09-api-sections.md) §3);
   доверие серверным сертам — `client_ca_pem` (источник — вопрос 8.2),
   `key_pem`/`client_ca_key_pem` панель не получает (redaction —
   [../etcdnode/09](../etcdnode/09-api-sections.md) §5);
   URL агентов — список discovery
   ([../etcdnode/07](../etcdnode/07-api.md) §3) с failover;
   нет живых — 503 + `worker-api-unreachable` (ссылка на
   [03-panels.md](03-panels.md) §4); периодический `/healthz` — без
   изменений.
5. §7: строки таблицы отказов — «EtcdNode API недоступен» (было «etcd
   недоступен», поведение то же: прежний снапшот, stale-бейдж, вход
   fail-closed); «нет клиентского серта» → «вызовы EtcdNode API (чтение и
   мутации) недоступны: панель показывает «нет данных», вход fail-closed»
   (было «etcd-чтение работает»); строку «нет ключа CA» — заменить на
   «нет `client_ca_pem` (env) → mTLS-вызовы недоступны, красный статус
   проверки сертов».
6. §8: строку `ADMINPANEL_ETCD__ENDPOINTS__0..N-1` заменить на
   `ADMINPANEL_API__ENDPOINTS__0..N` со ссылкой на
   [../etcdnode/00](../etcdnode/00-etcd-contract.md) §6.1
   (значение/состав не дублировать); добавить строки env клиентского серта
   и ключа панели (имена — вопрос 8.1) и env `client_ca_pem` (вопрос 8.2);
   добавить строку «значения `/settings/adminpanel/**` (хэш пароля, TLS-
   серты панели) — env-доставка
   ([../etcdnode/00](../etcdnode/00-etcd-contract.md) §7 — единственное
   место)» (решение плана §3.3); `AdminPanel:Etcd:RefreshIntervalSeconds`
   — оставить имя, назначить «тик опроса EtcdNode API»; фразу «их
   источники — etcd» заменить на «их источники — env контейнера
   ([../etcdnode/00](../etcdnode/00-etcd-contract.md) §7)».
7. §4 «Авторизация»: добавить пометку «источник хэша пароля и TLS-сертов
   панели — env контейнера ([../etcdnode/00](../etcdnode/00-etcd-contract.md)
   §7)» БЕЗ дублирования формата (панель хэш больше не читает из etcd);
   остальные разделы (§3, §9) — без изменений.

**Проверка:** `grep -n "ADMINPANEL_ETCD\|Shared.Etcd\|/v3/\|читает.*из etcd\|из etcd"
arch/adminpanel/01-architecture.md` — пусто (кроме отрицаний «не читает
etcd»); `grep -n "ADMINPANEL_API__ENDPOINTS\|discovery"` непуст.

### Задача 3 — `arch/adminpanel/03-panels.md`

**Цель:** UI-контракт: прокси-маршруты через секцию `admin-panel`, убран
рестарт, алерты по новым условиям.

**Файл:** `arch/adminpanel/03-panels.md`.

**Точный состав изменений:**

1. §1: строку `PUT /api/etcd/config` — «прокси декларации N (агент —
   `PUT /api/admin-panel/config`,
   [../etcdnode/07](../etcdnode/07-api.md) §2)»; строку
   `POST /api/workers/etcdnode/{id}/restart` УДАЛИТЬ; строку
   `GET /api/workers/etcdnode/effective-config` — «read-only прокси: агент —
   `GET /api/admin-panel/config`».
2. §3: строку таблицы «Воркеры» («…эффективный конфиг read-only; рестарт;
   список проверки сертов») — УБРАТЬ «рестарт» (стало: «…эффективный конфиг
   read-only; список проверки сертов»); буллет «рестарт — подтверждение; …»
   УДАЛИТЬ; буллет «целевой серт» — «метаданные через `keys` с redaction
   ([../etcdnode/09](../etcdnode/09-api-sections.md) §5)»;
   добавить буллет: «останов/подъём узла — операции EtcdNode; в панели нет
   кнопок останова/подъёма узла».
3. §4: строку `worker-api-unreachable` — условие «список discovery пуст:
   все входные точки не отвечают»; строку `etcd-unreachable` — условие
   «EtcdNode API недоступен ≥ 2 тиков refresher»; остальные строки — без
   изменений (имена видов не переименовываются — §3.4 плана).
4. §2, §5 — без изменений.

**Проверка:** `grep -n "restart\|POST /api/restart\|рестарт"
arch/adminpanel/03-panels.md` — пусто; `grep -n "admin-panel/config"`
показывает две строки-ссылки.

### Задача 4 — `arch/adminpanel/README.md`

**Цель:** сводка компонента: панель не читает etcd; данные и мутации —
через API; серт — через env.

**Файл:** `arch/adminpanel/README.md`.

**Точный состав изменений:**

1. §1: «читает etcd, показывает состояние контура и управляет декларацией
   состава и рестартом узлов через API EtcdNode» заменить на «не читает etcd
   напрямую: данные — через API EtcdNode (ключи, кластерные метаданные,
   discovery), декларация состава — через `PUT /api/admin-panel/config`;
   останов узла — операция EtcdNode».
2. §3: «Чтение etcd — по [02-etcd-contract.md]» → «Чтение и запись — через
   API EtcdNode, контракт — [02-etcd-contract.md](02-etcd-contract.md)»;
   «(декларация N и рестарт узла)» → «(декларация N, чтение ключей,
   кластерные метаданные)»; «mTLS к агентам сертом из etcd» → «mTLS к
   агентам клиентским сертом из env контейнера».
3. §4: «Единственный источник данных — etcd» → «Единственный источник
   данных — API EtcdNode; снапшот в памяти»; «HTTP JSON gateway `/v3/*` без
   gRPC» — УДАЛИТЬ (заменено ссылкой на
   [02-etcd-contract.md](02-etcd-contract.md) §1); строку про серт панели
   («серт панели создаёт старт-панель, клиентский серт — EtcdNode») —
   дополнить «клиентский серт доставляется панели через env (этап 2/7)».
4. §2 — без изменений.

**Проверка:** `grep -n "читает etcd\|/v3/\|рестарт" arch/adminpanel/README.md`
— пусто (кроме отрицаний); `grep -n "API EtcdNode\|env"` непуст.

### Задача 5 — `arch/startup-panel/04-tls-zip.md`

**Цель:** генерация временного CA и бутстрап-клиентского серта панели;
параметры и состав ZIP.

**Файл:** `arch/startup-panel/04-tls-zip.md`.

**Точный состав изменений:**

1. §1, таблица TLS-пакета — добавить две строки:

   | Серт/материал | Параметры |
   |---|---|
   | временный CA (бутстрап) | параметры — вопрос 8.4; генерируется КАЖДЫМ стартом; только в памяти прогона; в ZIP не входит; правила приёма seed — [../etcdnode/09](../etcdnode/09-api-sections.md) §4 |
   | бутстрап-клиентский серт панели | подписывается временным CA; CN `seed`, EKU `clientAuth` (единственное место — [../etcdnode/09](../etcdnode/09-api-sections.md) §4); только в памяти прогона; в ZIP не входит |

2. §1, абзац «Результат — TlsPackage»: дополнить «временный CA и
   бутстрап-клиентский серт — отдельная пара в памяти прогона
   (`BootstrapCaKeyPem`, `BootstrapClientCertPem`, `BootstrapClientKeyPem`);
   приватные ключи — в логи не пишутся (общее правило §4
   [01-module.md](01-module.md))».
3. §2, формат ZIP: `settings.json` — дополнить полем `etcdPassword`
   (решение по вопросу 8.5: включается — панель «хранит пароль и может его
   сохранять», спека §3.3); строку про обязательность 6 файлов `tls/*` —
   без изменений (временный CA в архив не входит и при импорте не
   требуется: генерируется заново на старте).
4. §2, пункт импорта: дополнить «`etcdPassword` импортируется как обычное
   поле формы; при старте НОВОГО контура его отсутствие делает шаг
   `tls-settings` неуспешным ([03-startup-process.md](03-startup-process.md)
   §3) — наравне с паролем контура».
5. Сертификат панели (self-contained HTTPS) и хост-строка — без изменений.

**Проверка:** `grep -n "временный CA\|BootstrapCa" arch/startup-panel/04-tls-zip.md`
непуст; `grep -n "etcdPassword"` непуст; CN `seed` упомянут только со
ссылкой на `arch/etcdnode/09` §4 (правило приёма не дублируется:
`grep -n "POST /api/etcd/password" arch/startup-panel/04-tls-zip.md` —
пусто).

### Задача 6 — `arch/startup-panel/02-api.md`

**Цель:** параметр формы `etcdPassword`: контракты endpoints, валидация,
UI-форма.

**Файл:** `arch/startup-panel/02-api.md`.

**Точный состав изменений:**

1. §2, строки `/api/startup` GET и PUT: в описание `StartupParameters`
   добавить `etcdPassword` (вход без эха, хранится только в памяти);
   валидацию PUT — без изменений (пустой `etcdPassword` допускается, как и
   пустой `password`).
2. §2, абзац про поле `password` — дополнить: «Пароль etcd (`etcdPassword`)
   — второй обязательный для нового контура пароль: используется шагом
   `etcd-password` ([03-startup-process.md](03-startup-process.md) §3);
   в `detail` шагов и логи не попадает; при `already-running` не
   используется и не валидируется».
3. §3, формат `GET /api/state` — комментарий к `steps`: «ровно 13 шагов
   [03-startup-process.md](03-startup-process.md)» (было 12).
4. §4, статическая форма: в перечень секций добавить «поле пароля etcd
   (без эха) рядом с полем пароля контура»; фразу «таблица 12 шагов с
   поллингом» заменить на «таблица 13 шагов с поллингом».

**Проверка:** `grep -n "etcdPassword" arch/startup-panel/02-api.md` непуст
(≥3 вхождений); `grep -n "12 шагов\|12 шага" arch/startup-panel/02-api.md`
— пусто.

### Задача 7 — `arch/startup-panel/03-startup-process.md`

**Цель:** процесс старта: 13 шагов; пароль etcd в `tls-settings`;
бутстрап-публикация seed; шаг `etcd-password`; ветви `already-running`.

**Файл:** `arch/startup-panel/03-startup-process.md`.

**Точный состав изменений:**

1. Вводный абзац и §1: «12 шагов» → «13 шагов» (везде в файле: §1
   «все 12 шагов Ok», §3 заголовок «Фиксированные 12 шагов», §2/§4 — по
   тексту).
2. §3, таблица шагов — перестроить:

   - шаг 5 `tls-settings`: «проверка ДВУХ паролей нового контура (пароль
     контура и пароль etcd); TLS: генерация пакета ([04-tls-zip.md](04-tls-zip.md))
     или уже импортированный; временный CA и бутстрап-клиентский серт
     ([04-tls-zip.md](04-tls-zip.md) §1); сборка env seed'а
     (`SeedSpecBuilder`)»; docker-факт — «пакет и временный CA в памяти
     готовы, env seed'а собран»;
   - шаг 6 `seed-create`: формулировку «БЕЗ host-портов» ЗАМЕНИТЬ на
     бутстрап-публикацию: «создание и старт контейнера `etcd-seed` (env
     `ETCDNODE_*` + TLS PEM — состав env, включая
     `ETCDNODE_BOOTSTRAP_CA_PEM`, —
     [../etcdnode/01-agent.md](../etcdnode/01-agent.md) §3;
     сеть формы; docker.sock; временные тома seed'а; ПУБЛИКАЦИЯ API только
     на host loopback `127.0.0.1:<host-port>:8080`, host-port —
     динамический свободный; иных host-портов нет)»; docker-факт — без
     изменений;
   - новый шаг 7 `etcd-password`: «вызов `POST /api/etcd/password` к API
     seed по host loopback через хост-шлюз ([05-deployment.md](05-deployment.md)
     §2) с бутстрап-клиентским сертом и временным CA (правила приёма —
     [../etcdnode/09](../etcdnode/09-api-sections.md) §4;
     тело и коды — [../etcdnode/07](../etcdnode/07-api.md)
     §2); повторный вызов при том же прогоне не требуется: 200 идемпотентен
     ([../etcdnode/10-etcd-auth.md](../etcdnode/10-etcd-auth.md)
     §5)»; docker-факт завершения — «HTTP 200 на вызов»; дедлайн
     `nodeBootSec`, опрос `scanIntervalSec`; 400/409/сеть — `Failed` с
     `detail` БЕЗ пароля;
   - шаги 8–13 — прежние 7–12 сдвинуты на один номер (id без изменений:
     `etcd-init`, `managed-nodes`, `panel-ready`, `seed-exit`,
     `seed-remove`, `verify`); строку `seed-exit` ДОПОЛНИТЬ: «после
     остановки контейнера docker порт бутстрап-публикации не транслирует —
     публикация снимается вместе с остановкой (§3, абзац о публикации)».

3. §3, детализация `tls-settings`: дополнить «пароль etcd — второй
   обязательный пароль нового контура (пустой — `Failed`, `detail` «пароль
   etcd обязателен»); env seed'а содержит, помимо нынешнего списка,
   `ETCDNODE_BOOTSTRAP_CA_PEM` (публичная часть временного CA) и
   серверный TLS-материал с SAN-каноническим набором
   ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
   §1 «Параметры выпуска сертов API»;
   [04-tls-zip.md](04-tls-zip.md) §1). Пароль etcd в env НЕ входит.
4. §3, ветви `already-running`: в ветви (а) заменить «шаги 3–12 не
   исполняются» на «шаги 3–13 не исполняются» (шагов стало 13); в ветви
   (б) (ремонт панели) добавить «пароль etcd не передаётся и не
   валидируется: контур уже аутентифицирован в etcd, панель пароль не
   хранит по итогам прогона»; ветвь (в) — без изменений.
5. §3, после таблицы шагов — абзац про публикацию (решение заказчика,
   вопрос 8.3 закрыт): «Публикация API seed на host loopback вводится при
   создании контейнера (`seed-create`) и активна на время всего
   сид-процесса — бутстрап auth и учётки `etcdnode`, записи ключей,
   доводка managed-состава, передача лидерства, самовывод seed из member
   list; снимается ВМЕСТЕ С ОСТАНОВКОЙ контейнера (`seed-exit`): у
   остановленного контейнера docker порт не транслирует, отдельной
   операции «снять публикацию» нет; окно публикации — только host
   loopback; правила приёма на стороне seed —
   [../etcdnode/01-agent.md](../etcdnode/01-agent.md) §2».
6. §4 «Зачистка» — без изменений (публикация снята остановкой
   `seed-exit`; удаление контейнера `seed-remove` её не касается;
   own-only-префиксы не меняются).
7. §5 «Стоп» — без изменений.

**Проверка:** `grep -n "12 шагов\|12 шага\|3–12"
arch/startup-panel/03-startup-process.md` — пусто;
`grep -n "etcd-password" arch/startup-panel/03-startup-process.md`
непуст (≥2: таблица + детализация); `grep -n "БЕЗ host-портов"
arch/startup-panel/03-startup-process.md` — пусто (шаг 6 перевязан на
бутстрап-публикацию); нумерация шагов — 1..13 без пропусков (проверка
чтением); `grep -n "PASSWORD" arch/startup-panel/03-startup-process.md`
— только `…PASSWORD_HASH…` (хэш контура); пароль etcd в env не фигурирует;
в абзаце о публикации и строке `seed-exit` — «снимается вместе с
остановкой» (не «с удалением»).

### Задача 8 — `arch/startup-panel/01-module.md`

**Цель:** состав модуля и инварианты: пароль etcd, временный CA,
бутстрап-исключение «API узлов».

**Файл:** `arch/startup-panel/01-module.md`.

**Точный состав изменений:**

1. §1, строка `DataCluster.StartupPanel.Core`: в состав добавить «пароль
   etcd (`etcdPassword` — [02-api.md](02-api.md) §2), генератор временного
   CA и бутстрап-клиентского серта ([04-tls-zip.md](04-tls-zip.md) §1),
   бутстрап-клиент EtcdNode API (вызов `POST /api/etcd/password` шагом
   `etcd-password` — [03-startup-process.md](03-startup-process.md) §3)».
2. §1, абзац зависимостей: «Зависимостей от кода EtcdNode НЕТ: панель
   ничего не читает из etcd и не вызывает API узлов» — заменить на «…панель
   ничего не читает из etcd; API узлов не вызывает, с ЕДИНСТВЕННЫМ
   исключением фазы бутстрапа — `POST /api/etcd/password` к seed по host
   loopback (§4)».
3. §4, инвариант «Панель вне сети ДЦ — статусы только из docker-фактов»:
   сохранить; фразу «Обращения к API узлов … ЗАПРЕЩЕНЫ» дополнить
   исключением: «ЕДИНСТВЕННОЕ исключение — фаза бутстрапа прогона: шаг
   `etcd-password` ([03-startup-process.md](03-startup-process.md) §3)
   вызывает `POST /api/etcd/password` к API seed, опубликованному на host
   loopback ([05-deployment.md](05-deployment.md) §2); статусы шагов —
   по-прежнему docker-факты + HTTP-код вызова password; discovery, чтение
   ключей и прочие вызовы API узлов панели запрещены».
4. §4, инвариант «Секреты в логи не пишутся»: дополнить перечнем «пароль
   etcd (`etcdPassword`)».
5. §1, строка `wwwroot/index.html`: фразу «таблица 12 шагов с
   online-статусами» заменить на «таблица 13 шагов с online-статусами».
6. §2, §3 — без изменений.

**Проверка:** `grep -n "etcdPassword\|BOOTSTRAP" arch/startup-panel/01-module.md`
непуст; `grep -n "12 шагов\|12 шага" arch/startup-panel/01-module.md` —
пусто; `grep -n "ЗАПРЕЩЕНЫ" arch/startup-panel/01-module.md` — в строке
инварианта есть слово «исключени»; ссылки — только родитель/соседи.

### Задача 9 — `arch/startup-panel/05-deployment.md`

**Цель:** compose: маршрут панели к host loopback хоста для бутстрап-вызова.

**Файл:** `arch/startup-panel/05-deployment.md`.

**Точный состав изменений:**

1. §2, таблица compose — добавить строку: `extra_hosts` |
   `host.docker.internal:host-gateway` | маршрут из контейнера панели на
   host loopback хоста: бутстрап-вызов `POST /api/etcd/password` к API
   seed, который панель сама публикует на `127.0.0.1` при создании seed-
   контейнера ([03-startup-process.md](03-startup-process.md) §3);
   публикация seed — `127.0.0.1:<host-port>:8080`, host-port динамический;
   публикация вводится при `seed-create` и снимается остановкой контейнера
   seed (`seed-exit`) — жизненный цикл —
   [03-startup-process.md](03-startup-process.md) §3.
2. §2, строку «сети» — дополнить: «панель в сеть контура НЕ включается —
   доступ к API seed только через хост-шлюз (исключение бутстрапа —
   [01-module.md](01-module.md) §4)».
3. §1, §3 — без изменений.

**Проверка:** `grep -n "host-gateway\|host.docker.internal"
arch/startup-panel/05-deployment.md` непуст; `grep -n "5080"` — без
изменений (единственная публикация панели).

### Задача 10 — `arch/startup-panel/README.md`

**Цель:** сводка компонента: пароль etcd оператора, временный CA,
бутстрап-исключение, 13 шагов.

**Файл:** `arch/startup-panel/README.md`.

**Точный состав изменений:**

1. §1: в описание процесса — «…seed-контейнер `etcdNode` (пароль etcd
   оператора передаётся seed'у бутстрап-вызовом `POST /api/etcd/password` —
   [03-startup-process.md](03-startup-process.md) §3)…».
2. §2 «Обязанности»: параметры оператора — дополнить «пароль etcd
   (`etcdPassword` — [02-api.md](02-api.md) §2)»; пункт про TLS-пакет —
   дополнить «и временный CA с бутстрап-клиентским сертом панели
   ([04-tls-zip.md](04-tls-zip.md) §1)»; пункт про процесс старта —
   «13 шагов» и «бутстрап-вызов пароля etcd seed'у»; фразу «Показывать
   online-статусы 12 шагов старта» заменить на «Показывать online-статусы
   13 шагов старта» (она в §2, не в §4).
3. §3 «Функции (endpoints)» — состав endpoints без изменений (новый шаг —
   не endpoint); строку `GET /api/state` — «статусы 13 шагов».
4. §4 «Ограничения»: «обращения к API узлов запрещены ([01-module.md](01-module.md))»
   — заменить на «обращения к API узлов запрещены, ЕДИНСТВЕННОЕ исключение
   — бутстрап-вызов `POST /api/etcd/password` к seed по host loopback
   ([01-module.md](01-module.md) §4, [03-startup-process.md](03-startup-process.md)
   §3).
5. Остальные пункты §4 — без изменений.

**Проверка:** `grep -n "12 шагов\|12 шага" arch/startup-panel/README.md` —
пусто; `grep -n "etcdPassword\|etcd-password\|временный CA"
arch/startup-panel/README.md` непуст; `grep -n "запрещены"
arch/startup-panel/README.md` — в строке есть «исключени».

### Задача 11 — сквозная сверка

**Цель:** после задач 1–10 в `arch/adminpanel/**` и
`arch/startup-panel/**` не осталось старых формулировок, все относительные
ссылки разрешимы, факты не дублируются, иерархия соблюдена.

**Файлы:** все изменённые задачи 1–10; правки — только исправление
найденных расхождений, без новых фактов.

**Точный состав изменений:**

1. `grep -rn "ADMINPANEL_ETCD__ENDPOINTS\|POST /api/restart" arch/adminpanel
   arch/startup-panel` — пусто.
2. `grep -rn "читает etcd" arch/adminpanel | grep -v "не читает\|не
   читает etcd"` — пусто; многострочный перенос: `grep -rn -1 "панель"
   arch/adminpanel | grep "читает" | grep -v "не читает"` — пусто.
3. `grep -rn "/v3/" arch/adminpanel` — пусто.
4. `grep -rn "12 шагов\|12 шага\|12-шагов\|3–12" arch/startup-panel` —
   пусто.
5. `grep -rn "etcdPassword" arch/startup-panel` — непуст в `02-api.md`,
   `03-startup-process.md`, `04-tls-zip.md`, `01-module.md`, `README.md`;
   `grep -rn "ETCDNODE_ETCD_PASSWORD\|ETCD_PASSWORD" arch/` — пусто
   (пароль etcd в env нет ни у одной роли).
6. Разрешимость ссылок: для каждого файла из
   `git ls-files --modified --others --exclude-standard arch` извлечь
   относительные цели `](…)` (без `http`, `mailto:`, `#`), резолвить от
   каталога файла и проверить существование цели; якоря сверить с
   заголовками вручную. Эталон — короткий `python3`-проход по regex
   `\]\(([^)]+)\)`.
7. Иерархия: `adminpanel` уровень 3 (`01`, `02`, `03`) ссылается на
   родителя `README`, соседей и соседние компоненты уровня 3
   (`../etcdnode/00`,`../etcdnode/07`,`../etcdnode/09`,`../startup-panel/04`)
   — по действующему в каноне образцу межкомпонентных ссылок уровня 3
   (существующие связи `02`→`../etcdnode/00` и т.п.); `startup-panel/03`
   («уровень 4-подобный») — только родитель/соседи и существующие образцы
   (`../etcdnode/00` §6.1/§7); новых ссылок на уровень 4 чужих процессов и
   перешагиваний через уровень нет.
8. Один источник: тела и коды операций EtcdNode — только
   `arch/etcdnode/07` §2 (в панелях — только ссылки: `grep -rn
   "value_b64\|\"prefixes\"\|member_id" arch/adminpanel arch/startup-panel`
   — пусто); правила приёма временного CA и CN/EKU бутстрап-серта — только
   `arch/etcdnode/09` §4 (в `startup-panel` — только ссылки и генерация);
   имена env входных точек — только `arch/etcdnode/00` §6.1; env seed —
   только `arch/etcdnode/01-agent.md` §3; поведение клиента discovery —
   только `arch/adminpanel/02` §5; инвариант «API узлов» с исключением —
   только `arch/startup-panel/01-module.md` §4.
9. «Нет заглушек»: `grep -rn "TBD\|заполняется\|при необходимости\|примерно"
   arch/adminpanel arch/startup-panel` — пусто в изменённых формулировках
   (существующие вхождения, не затронутые задачей, не трогать; если
   вхождении в затронутых строках — исправить).
10. Ответы на вопросы §8: каждый закрытый вопрос сверен с текстом канона —
    принятое прочтение отражено; расхождения исправлены точечно.

**Проверка:** все grep-команды дают указанный результат; скрипт ссылок не
находит отсутствующих целей; `git status --short` — только `arch/adminpanel/**`,
`arch/startup-panel/**` и файлы этого этапа `plan.md`, `review.md`.

## 6. Проверки (гейты)

Этап docs-only: сборка и тесты не запускаются; гейты — границы diff,
текстовые проверки и разрешимость ссылок.

1. **Границы:** `git status --short` показывает только `arch/adminpanel/**`,
   `arch/startup-panel/**` и файлы этого этапа `plan.md`, `review.md`;
   `arch/etcdnode/**`, `arch/README.md`, `src/`, `deploy/`, `docker/`,
   `tests/` не менялись.
2. **Панель и etcd:** `grep -rn "ADMINPANEL_ETCD__ENDPOINTS" arch/` —
   пусто; `grep -rn "/v3/" arch/adminpanel` — пусто;
   `grep -rn "POST /api/restart" arch/adminpanel` — пусто;
   `grep -rn "читает etcd" arch/adminpanel | grep -v "не читает"` — пусто;
   `grep -n "restart\|рестарт" arch/adminpanel/03-panels.md` — пусто.
3. **Шаги старта:** `grep -rn "12 шагов\|12 шага\|3–12" arch/startup-panel` —
   пусто; `grep -n "etcd-password" arch/startup-panel/03-startup-process.md`
   непуст; `grep -n "БЕЗ host-портов" arch/startup-panel` — пусто (шаг 6
   перевязан на бутстрап-публикацию); в таблице §3
   `03-startup-process.md` ровно 13 строк шагов (нумерация 1..13 —
   проверка чтением); жизненный цикл публикации — «вводится при
   `seed-create`, снимается остановкой `seed-exit`»: в `03-startup-process.md`
   нет формулировки снятия публикации при `seed-remove`
   (`grep -n "seed-remove" arch/startup-panel/03-startup-process.md` —
   строки только про удаление контейнера/томов, без «публикац*/порт*»).
4. **Пароль etcd:** `grep -rn "etcdPassword" arch/startup-panel` непуст
   (≥5 файлов из задач 5–10); `grep -rn "ETCDNODE_ETCD_PASSWORD\|ETCD_PASSWORD"
   arch/` — пусто; в env-составе seed (`03-startup-process.md` §3) пароля
   etcd нет — только `PASSWORD_HASH` контура.
5. **Один источник:** `grep -rn "value_b64\|\"prefixes\"\|member_id"
   arch/adminpanel arch/startup-panel` — пусто (тела операций — только
   `arch/etcdnode/07` §2); `grep -rn "ETCDNODE_BOOTSTRAP_CA_PEM"
   arch/startup-panel` — только упоминания env-состава seed со ссылкой на
   `arch/etcdnode/01-agent.md` §3 (правила приёма — только
   `arch/etcdnode/09` §4); `grep -rn "ADMINPANEL_API__ENDPOINTS" arch/` —
   определение только в `arch/etcdnode/00` §6.1, в панелях — ссылки.
6. **Ссылки:** для каждого файла из
   `git ls-files --modified --others --exclude-standard arch` относительные
   цели `](…)` резолвятся от каталога файла и существуют; якоря сверены с
   заголовками (скрипт — задача 11, п.6).
7. **Иерархия:** новые и изменённые ссылки — только родитель/сосед/
   непосредственный дочерний уровень и действующий образец межкомпонентных
   ссылок уровня 3 (`arch/adminpanel/02` → `arch/etcdnode/00` и т.п.);
   перешагиваний через уровень нет.
8. **Нет заглушек:** `grep -rn "TBD\|заполняется" arch/adminpanel
   arch/startup-panel` — пусто.
9. **Вопросы §8 закрыты (2026-12-21):** вопросы 1, 2, 4, 5, 6 — прочтения
   плана приняты лидом; вопрос 3 — решён заказчиком (публикация seed
   снимается остановкой `seed-exit`, не удалением `seed-remove`); задачи §5
   и гейты соответствуют ответам. Проверка чтением: у каждого из шести
   вопросов §8 есть строка «Ответ (2026-12-21)»; в §3, §5, §7 нет
   незакрытых прочтений (пометок «требует решения/подтверждения»).
10. **Ревью:** план принят до правок канона; после правок — ревью diff;
    любая правка после апрува аннулирует его.

## 7. Риски и непроверенное

1. **Контракты не проверены кодом:** этап docs-only; расхождения проявятся
   на этапах 8–11 (код панелей).
2. **Вопросы §8 закрыты (2026-12-21):** вопросы 1, 2, 4, 5, 6 — прочтения
   плана приняты лидом без изменений; вопрос 3 — решён заказчиком, прежнее
   прочтение плана ОТКЛОНЕНО (публикация seed снимается остановкой
   контейнера `seed-exit`, а не удалением `seed-remove`); задачи §5
   приведены к верному прочтению — расхождений с ответами нет.
3. **Публикация seed (вопрос 8.3 — закрыт):** публикация вводится при
   `seed-create`, активна на время сид-процесса и снимается ВМЕСТЕ С
   ОСТАНОВКОЙ контейнера seed (`seed-exit`): у остановленного контейнера
   docker порт не транслирует; спека §3.6 верна как есть, противоречия с
   docker нет; отдельной операции «снять публикацию» нет. Остаточный риск —
   фактическое поведение docker (порт не транслируется у Exited-контейнера)
   не проверено кодом: проверка — этап 13 (приёмочный прогон).
4. **Доверие панели к серверным сертам (вопрос 8.2 — прочтение принято):**
   chicken-and-egg первого вызова решается инжектом `client_ca_pem` лидером
   в env панели; поведение при отсутствующем/битом `client_ca_pem` в env —
   проверка этапов 10–11.
5. **Имена env клиентского серта (вопрос 8.1 — прочтение принято):**
   `ADMINPANEL_API__TLS__CLIENT_CERT/KEY` (+`_CLIENT_CA_PEM`, вопрос 8.2);
   канон `arch/etcdnode/00` §1/§7 фиксирует способ доставки, имена вводит
   этап 2.
6. **Пароль etcd в ZIP (вопрос 8.5 — прочтение принято):** включается в
   `settings.json`; временный CA и бутстрап-серты — не включаются.
7. **Параметры временного CA (вопрос 8.4 — прочтение принято):** CN
   `datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок 1 день
   (значение подтверждено лидом вместе с прочтением).
8. **Имена видов алертов сохранены** (`etcd-unreachable` и др. при новом
   источнике данных): косметическое расхождение с новым источником данных
   принято как минимизация диффа; переименование — отдельная задача.
9. **Численные бюджеты не меняются:** `nodeBootSec` (100 с),
   `scanIntervalSec` (5 с), 3 с refresher, 5 с discovery — существующие
   значения спеки/канона; новых бюджетов этап не вводит.
10. **Не проверено:** фактическая достижимость `host.docker.internal` из
    контейнера панели на целевых хостах (linux: требует `extra_hosts` —
    зафиксировано в задаче 9); поведение docker при публикации `127.0.0.1` на
    случайном свободном порту.

## 8. Вопросы

Неоднозначности спеки и канона; по каждому — прочтение плана и ответ.
СТАТУС: все шесть вопросов закрыты (2026-12-21) — вопросы 1, 2, 4, 5, 6:
прочтения плана ПРИНЯТЫ лидом без изменений; вопрос 3: решён заказчиком,
прежнее прочтение плана ОТКЛОНЕНО. Задачи §5 и гейты §6 приведены в
соответствие с ответами.

1. **Имена env клиентского серта и ключа панели.** Спека §5.2 и канон
   `arch/etcdnode/00` §1/§7 фиксируют доставку «через env», но имена не
   называют. Прочтение плана: конвенция `ADMINPANEL_*` (как
   `ADMINPANEL_API__ENDPOINTS__*`): `ADMINPANEL_API__TLS__CLIENT_CERT`,
   `ADMINPANEL_API__TLS__CLIENT_KEY` (PEM-строки); инжектирует лидер
   EtcdNode при создании контейнера (механизм e-services — уже в каноне
   `arch/etcdnode/processes/e-services.md` §3/§5).
   **Ответ (2026-12-21): прочтение принято лидом без изменений.**
2. **Источник `client_ca_pem` для доверия панели на первом вызове.** Панель
   не читает etcd; `client_ca_pem` лежит в `/workers/api_tls/etcdnode`,
   который читается только через `keys` — но для вызова `keys` уже нужно
   доверие серверному серту агента. Прочтение плана: лидер инжектирует
   `client_ca_pem` в env панели вместе с клиентским сертом
   (`ADMINPANEL_API__TLS__CLIENT_CA_PEM`); альтернатива — доверие
   thumbprint из discovery (ослабление, не предлагаю).
   **Ответ (2026-12-21): прочтение принято лидом без изменений.**
3. **Механизм и порт публикации seed на фазу бутстрапа.** Спека §3.6:
   «после бутстрапа публикация снимается»; docker не умеет снимать
   публикацию у работающего контейнера. Прочтение плана (ОТКЛОНЕНО):
   публикация `127.0.0.1:<host-port>:8080` добавляется при создании
   seed-контейнера (шаг `seed-create`) и исчезает при его удалении
   (`seed-remove`); host-port — динамический свободный порт.
   **Ответ (2026-12-21): решено заказчиком; прежнее прочтение ОТКЛОНЕНО.**
   Верно: seed-контейнер отрабатывает весь сид-процесс (бутстрап: auth и
   учётная запись `etcdnode`, записи ключей, доводка managed-состава,
   передача лидерства, самовывод из member list) и по завершении
   останавливается сам — штатная остановка без docker-политики перезапуска
   (автомат D `d-seed-lifecycle.md`: `STOPPED` терминально; шаг `seed-exit`
   старта → контейнер `Exited`). Публикация снимается ВМЕСТЕ С ОСТАНОВКОЙ:
   у остановленного контейнера docker не транслирует порт; отдельной
   операции «снять публикацию» нет. Спека §3.6 ВЕРНА как есть —
   «после бутстрапа публикация снимается» выполняется остановкой
   контейнера, спека НЕ правится. Итог для канона: публикация вводится при
   `seed-create`, активна на время сид-процесса, снимается остановкой
   `seed-exit` (не `seed-remove`); host-port — динамический свободный порт.
4. **Параметры временного CA.** Спека не фиксирует CN/алгоритм/срок.
   Прочтение плана: по образцу строки CA таблицы `04-tls-zip.md` §1 —
   CN `datacluster-bootstrap-ca`, RSA 4096, самоподписанный; срок —
   короче, чем у install-сертификатов (предложение: 1 день — бутстрап-материал
   живёт часы); численное значение принято вместе с прочтением (новый
   бюджет не вводится — это срок сертификата, не таймаут).
   **Ответ (2026-12-21): прочтение принято лидом без изменений.**
5. **Пароль etcd в ZIP export/import.** Спека §3.3: панель «пароль
   удерживает и может сохранять ("она знает всё")». Прочтение плана:
   поле `etcdPassword` включается в `settings.json` ZIP; временный CA и
   бутстрап-серты в ZIP НЕ входят (генерируются заново каждым стартом).
   **Ответ (2026-12-21): прочтение принято лидом без изменений.**
6. **Указатели «(этап 2)» в `arch/etcdnode/**`.** Объём этапа 2 по спеке
   §7 п.2 — только `arch/adminpanel/**` и `arch/startup-panel/**`;
   указатели вида «панель получает серт через env (этап 2/7)» в
   `arch/etcdnode/**` остаются без правок (относятся к работкам кода
   этапов 7/10–11). Если лид хочет перенаправить их на документы панелей —
   это правка `arch/etcdnode/**` вне объёма этапа 2.
   **Ответ (2026-12-21): прочтение принято лидом без изменений —
   указатели «(этап 2)» в `arch/etcdnode/**` не трогаем.**

## 9. Передача этапу 3

После приёмки канона этапа 2:

- Этап 3 (аутентификация etcd + бутстрап пароля, код) опирается на:
  `arch/etcdnode/10-etcd-auth.md`, `processes/g-etcd-auth.md` (приняты) и
  контракты этапа 2 — `arch/startup-panel/03-startup-process.md` §3 (шаг
  `etcd-password`, env seed), `arch/startup-panel/04-tls-zip.md` §1
  (временный CA).
- Ответы на вопросы §8 фиксируются в каноне до старта этапа 3 (пароль
  etcd: кто кому и чем передаёт — уже в `arch/etcdnode/10` §3; панельная
  сторона — в `arch/startup-panel/**`).
- Трек B (этапы 10–11, AdminPanel код) опирается на `arch/adminpanel/02`
  §5 (discovery-поведение) и `01-architecture.md` §8 (env-состав); имена
  env (вопросы 8.1–8.2 — прочтения приняты 2026-12-21) обязательны для
  этапа 10.