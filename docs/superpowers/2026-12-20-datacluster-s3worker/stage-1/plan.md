# План этапа 1: Канон EtcdNode — контракт воркеров, API и сертификаты

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Привести канон `arch/etcdnode/**` в соответствие со спекой переноса S3Worker в части ветки «тип + количество», общего интерфейса имплементеров, выравнивания, координации, API-операций, серверных сертов воркеров и redaction — до начала какой-либо реализации кода.

**Architecture:** Только правка `arch/etcdnode/**` (spec-first, канон — единственный источник истины). Существующие документы дополняются и уточняются без дублирования фактов; каждый процесс получает отдельный файл со всеми состояниями и переходами, каждая сущность с ограниченным набором состояний — таблицу всех значений; ссылки строго иерархичны (родитель / сосед / непосредственный ребёнок).

**Tech Stack:** Документация канона (`markdown`), Docker-контур EtcdNode, mTLS, etcd, API-шлюз EtcdNode.

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§5, §8 этап 1).

## Global Constraints

- Рабочий контур: `.worktrees/feat-s3worker-stage-1` (ветка `feat-s3worker-stage-1`); артефакты этапа — в `docs/superpowers/2026-12-20-datacluster-s3worker/stage-1/`.
- Этап 1 меняет ТОЛЬКО `arch/etcdnode/**`; код, тесты, спеку, `AGENTS.md`, `memory.md` и другие worktree не трогать.
- Канон первичен: все изменения контрактов вносятся в `arch/etcdnode/**` до кода этапов 2–6.
- Процесс — отдельный файл со ВСЕМИ состояниями и переходами, со всеми условиями и нюансами; сводить процессы в общий файл запрещено.
- Сущность с ограниченным набором состояний — ТАБЛИЦА ВСЕХ значений с подробным описанием каждого.
- Информация хранится в одном месте: нужен факт из другого документа — ссылка, а не копия.
- Ссылки строго иерархичны: родитель (уровень выше), сосед (тот же уровень), непосредственный дочерний (ровно одним уровнем ниже); перешагивать через уровень запрещено.
- Язык документации — русский; идентификаторы ключей, операций и статусов — как в спеке.
- План ≤ 1000 строк (проверка 2); в плане и каноне отсутствуют неопределённости и отложенные решения (проверка 3).
- Коммиты выполняются только по разделу «Список коммитов» после приёмки соответствующих задач; файлы ревью в коммиты не включаются; сборки и тесты не запускаются; проверки этапа — статические (по файлам канона).

## Чек-лист разделов плана

- [x] Карта файлов `arch/etcdnode/**`: создаваемые и изменяемые
- [x] Таблица «спека → задача»
- [x] Порядок исполнения, последовательность и параллельность, границы по файлам
- [x] Задачи 1–7 (цель, файлы, шаги, проверка задачи)
- [x] Критерии готовности этапа (команды + ожидаемый результат)
- [x] Риски с последствием и способом обнаружения
- [x] План отката
- [x] Список коммитов

## Карта файлов `arch/etcdnode/**`

Уровни канона: уровень 2 — `arch/etcdnode/README.md`; уровень 3 — `arch/etcdnode/*.md`; уровень 4 — `arch/etcdnode/processes/*.md`. Ссылки допустимы только на родителя (уровнем выше), соседа (тот же уровень) и непосредственного ребёнка (ровно одним уровнем ниже).

| Файл | Действие | Задача | Содержание правок |
|---|---|---|---|
| `arch/etcdnode/README.md` | изменить | 1 | строки функций для `11-workers.md`, `12-worker-coordination.md`; граница `/settings/services/**` (только не-воркеры) и `/workers/counts/**` |
| `arch/etcdnode/00-etcd-contract.md` | изменить | 1 | ключи `/workers/counts/<type>`, `/workers/coordination/<type>/heartbeats/<instance>`, `/workers/api_tls/servers/<type>`, `/settings/s3worker/etcd-backup/{accesskey,secretkey}`, пороги живости в §5, инварианты §2, сужение §6; ссылки на `processes/i,j,k` |
| `arch/etcdnode/processes/enums.md` | изменить | 1 | полные таблицы всех значений: типы воркеров, статусы воркеров, состояния выравнивания, состояния координации, состояния серверного серта воркера; заголовок со ссылками на `i,j,k` |
| `arch/etcdnode/11-workers.md` | создать | 2 | ветка «тип + количество», общий интерфейс имплементеров, спецификации `etcdnode` и `s3worker`, атрибутированная чистка |
| `arch/etcdnode/processes/i-worker-reconcile.md` | создать | 2 | отдельный процесс выравнивания: все состояния и переходы, 1 контейнер на тип за тик, несколько типов, `count = 0`, идемпотентность, takeover |
| `arch/etcdnode/12-worker-coordination.md` | создать | 3 | координационное пространство по типам, отметки живости, правило наблюдения гонки за лидерство, состав ключей `/s3worker/**` |
| `arch/etcdnode/processes/j-worker-coordination.md` | создать | 3 | отдельный процесс координации: все состояния и переходы, вывод `ACTIVE`/`STALE`/`UNREACHABLE` по давности отметки |
| `arch/etcdnode/processes/k-worker-server-cert.md` | создать | 4 | отдельный процесс выпуска и выдачи серверного серта воркера: все состояния и переходы, идемпотентность, 404/409 до генерации |
| `arch/etcdnode/07-api.md` | изменить | 5 | 4 операции `/api/admin-panel/workers/*` и 4 операции `/api/s3worker/*` с фиксированными телами и кодами; §4 потребители |
| `arch/etcdnode/08-operability.md` | изменить | 5 | `ReconcileLoop` + выравнивание/координация воркеров, метки `etcdnode_api_operations_total` для 8 операций, live-пороги живости |
| `arch/etcdnode/09-api-sections.md` | изменить | 5 | секция `/api/s3worker/*`, клиентский серт `s3worker`, redaction `/workers/api_tls/servers/<type>` и `/settings/s3worker/etcd-backup/**` |
| `arch/etcdnode/processes/f-api-tls.md` | изменить | 6 | клиентский серт `s3worker`, исключительность главного CA, ссылка на `k-worker-server-cert.md` |
| `arch/etcdnode/processes/e-services.md` | изменить | 6 | сужение процесса до не-воркеров (segment `adminpanel`), явный отказ от управления `etcdnode`/`s3worker` |
| `arch/etcdnode/processes/d-seed-lifecycle.md` | изменить | 6 | bootstrap-запись спец-пары `S3W_ETCD_BACKUP_*` в `/settings/s3worker/etcd-backup/**`, ссылка на границу `e-services` |
| `arch/etcdnode/01-agent.md` | изменить | 7 | `/workers/counts/**` и `/settings/s3worker/**` вне конфигурации агента; лидерские функции + координация воркеров независимо от `/etcd/leader` |
| `arch/etcdnode/04-placement.md` | изменить | 7 | уточнение зарезервированных имён `/settings/services/**` (только не-воркеры) в §2.1 |
| `arch/etcdnode/10-etcd-auth.md` | изменить | 7 | явное распространение правила gateway `root` на операции `/api/s3worker/*` |

Итого: 5 новых файлов (`11-workers.md`, `12-worker-coordination.md`, `processes/i-worker-reconcile.md`, `processes/j-worker-coordination.md`, `processes/k-worker-server-cert.md`), 12 изменённых. Вне списка `arch/etcdnode/**` этап не меняет ни одного файла.

## Таблица «спека → задача»

| Пункт спеки | Требование этапа 1 | Задача |
|---|---|---|
| §1.1–§1.2 | Цель: EtcdNode единственный прямой клиент etcd; общий контракт воркеров, координация, API, серты до кода | 1–7 |
| §1.2 п. 4 | Ветка «тип + количество», общий интерфейс имплементеров, общий механизм координации, имплементер `s3worker`, операции `/api/admin-panel/*` и `/api/s3worker/*`, выпуск серверных сертов | 1–7 |
| §1.2 п. 6 | mTLS на всех гранях; главный серт (CA) хранится только в etcd и используется только EtcdNode | 1, 4, 5, 6 |
| §1.3 п. 5 | Общий интерфейс и общие механизмы создаются в этапе 1; подключается только `s3worker` | 1, 2, 3 |
| §2.4 | EtcdNode — единственный прямой клиент etcd; секции `/api/s3worker/*` и `/api/admin-panel/*` | 5, 7 |
| §2.5 | Три канала: панель → EtcdNode (количество/адреса/статус/серт), панель → S3Worker (прикладные операции), S3Worker → EtcdNode (батч-запись/чтение) | 2, 3, 5 |
| §2.6 | Одна ветка «тип + количество», имплементер по типу, по одному контейнеру на тип за тик, нескольких типов за тик | 1, 2 |
| §2.7 | Общий механизм координации, свой лидер без привязки к лидерству etcd, статус по давности отметки | 1, 3 |
| §2.8 | Единый CA; серверные серты воркеров дочерние от главного серта; клиентские серты от него же | 1, 4, 5, 6 |
| §3.1 | Раскладка каналов, авторизация по CN `adminpanel` / `s3worker`, источник адресов — канал 1 | 5, 7 |
| §3.2 | 4 операции `/api/admin-panel/workers/{type}`: `PUT .../count`, `GET ...`, `POST .../server-cert`, `GET .../server-cert`; redaction | 1, 4, 5 |
| §3.3 | 4 операции `/api/s3worker/*`: `POST /settings`, `POST /settings/read`, `POST /heartbeat`, `POST /server-cert`; ограничение префиксов | 1, 3, 4, 5, 7 |
| §3.5 | Замена `/s3worker/api/<id>` и дискавери панели операцией `GET /api/admin-panel/workers/{type}`; серверный серт выпускает EtcdNode | 3, 4, 5 |
| §4.1 | `/workers/counts/<type>` вне `/settings/**` и `/etcd/**`; отказ от `/settings/services/**` + `processes/e-services.md` для управляемых воркеров; типы `etcdnode`, `s3worker` | 1, 2, 6 |
| §4.2 | Общий интерфейс: тип, сравнение с фактом, поднять один, остановить один, адрес и статус; имплементеры `etcdnode` и `s3worker` | 1, 2, 5 |
| §4.3 | Выравнивание по тику в лидерском `ReconcileLoop`: 1 контейнер/тип/тик, несколько типов, `count = 0`, docker-факт и отметки, идемпотентность, takeover, атрибутированная чистка | 1, 2, 7 |
| §4.4 | Отметки живости, гонка за лидерство воркеров без привязки к `/etcd/leader`, таблица `ACTIVE`/`STALE`/`UNREACHABLE`, координационное пространство по типам, состав ключей `/s3worker/**` из `../pg/arch/s3-clusters/08-coordination.md` | 1, 3, 5 |
| §5.1 | mTLS на всех гранях; 401/403; открытые `GET /healthz`, `GET /metrics`, `GET /api/discovery/nodes` | 5, 6 |
| §5.2 | Главный серт `client_ca_pem` + `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`: только etcd, только EtcdNode, никому не отдаётся | 1, 4, 6 |
| §5.3 | Клиентский серт `/workers/api_tls/clients/s3worker` и env-инжект при старте контейнера | 1, 2, 6 |
| §5.4 | Выпуск серверного серта воркера по запросу панели, выдача воркеру по mTLS, `generated`/`updated_unix` панели без закрытого ключа | 1, 4, 5, 6 |
| §5.5 | Доверие на API воркера по общему CA без перевыпуска серта панели; redaction на ключи серверных сертов воркеров | 4, 5, 6 |
| §5.6 | Аутентификация etcd: учётка `root`, креды только у агентов EtcdNode | 7 |
| §6.2 (часть) | Генерация и хранение спец-пары `S3W_ETCD_BACKUP_*` seed на bootstrap и контракт ключей `/settings/s3worker/etcd-backup/{accesskey,secretkey}` | 1, 6 |
| §8 этап 1 | Канон EtcdNode: контракт воркеров, API и сертификаты; обновление `arch/etcdnode/**` | 1–7 |
| §8 граф | Этап 1 — фундамент: до его приёмки старт этапов 2–7 и зависимых треков запрещён | 1–7 (итоговый гейт) |

Границы этапа 1: §2.10, §3.4, остальной §6 (кроме §6.2 в части спец-пары), §7 реализуются каноном этапа 7 и последующими этапами; этап 1 фиксирует только контракт EtcdNode, необходимый им как вход.

## Порядок исполнения и параллельность

```text
Task 1 (фундамент ключей и перечислений; 3 файла)
   ├── Task 2 (ветка «тип + количество», интерфейс, выравнивание; 2 файла)
   ├── Task 3 (координация, статусы; 2 файла)
   └── Task 4 (процесс серверного серта; 1 файл)
                     │ после задач 2, 3, 4
                     ├── Task 5 (API, эксплуатация, секции/redaction; 3 файла)
                     └── Task 6 (e-services, f-api-tls, d-seed-lifecycle; 3 файла)
                                     │ после задач 5, 6
                                     └── Task 7 (согласование агента, размещения, auth; 3 файла)
```

-Последовательно: Task 1 → Tasks 2–4 → Tasks 5–6 → Task 7.
-Параллельно: `{2, 3, 4}` (не более трёх одновременно) и `{5, 6}` (не более двух одновременно).
-Правило «один файл — один трек» соблюдено: множества файлов Tasks 1–7 попарно не пересекаются; каждая задача имеет одного писателя на каждый свой файл.
- Завершение задачи = все её файлы записаны, проверка задачи пройдена; ревью задачи и ревью этапа — по правилам работы с задачей (`TASKS.md` §6–7 на уровень выше корня репозитория; файлы ревью не коммитятся).

## Задачи

### Task 1: Фундамент — ключи воркеров и полные таблицы перечислений

**Файлы:**
- Modify: `arch/etcdnode/README.md`
- Modify: `arch/etcdnode/00-etcd-contract.md`
- Modify: `arch/etcdnode/processes/enums.md`

**Interfaces:**
- Consumes: существующий канон `arch/etcdnode/**` на базовом коммите; спецификация §3.2–§3.3, §4.1, §4.4, §5.2–§5.4.
- Produces: канонические ключи `/workers/counts/<type>`, `/workers/coordination/<type>/heartbeats/<instance>`, `/workers/api_tls/servers/<type>`, `/settings/s3worker/etcd-backup/{accesskey,secretkey}`, `/settings/etcdnode/workers/{activeSec,unreachableSec}`; единственные таблицы всех значений енумов в `processes/enums.md` §9–§13; строки функций в `README.md` §3.

- [ ] **Шаг 1. `00-etcd-contract.md`: ключи и инварианты**
  - В §1 добавить строки таблицы (формат, писатель, читатель, назначение):
    - `/workers/counts/<type>` — строковое представление целого `≥ 0`; пишет API-обработчик секции `admin-panel` (`PUT /api/admin-panel/workers/{type}/count`, для `etcdnode` — отображение на `/etcd/config` по §6.2); читает лидер EtcdNode (`ReconcileLoop`, процесс I) и API-обработчик `admin-panel`; желаемое число воркеров типа.
    - `/workers/coordination/<type>/heartbeats/<instance>` — JSON `{"address":"<url>","leader_claim":<bool>,"unix":<int>,"updated_unix":<int>}`; пишет API-обработчик секции `s3worker` (`POST /api/s3worker/heartbeat`, тип `s3worker`) либо лидер EtcdNode в процессе J (тип `etcdnode`, из lease-ключей `/etcd/instances/<id>` и `/etcd/api/<id>`); читают процесс J и API-обработчик `admin-panel` (`GET /api/admin-panel/workers/{type}`); последняя координационная отметка экземпляра, обычный ключ без lease (удаляется только атрибутированной чисткой).
    - `/workers/api_tls/servers/<type>` — JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<int>,"updated_by":"etcdnode"}`; пишет лидер EtcdNode по `POST /api/admin-panel/workers/{type}/server-cert` (процесс K); читают API-обработчик секции `s3worker` (`POST /api/s3worker/server-cert`) и API-обработчик `admin-panel` — только `generated`/`updated_unix` в `GET /api/admin-panel/workers/{type}/server-cert` и redacted-значение в `POST /api/admin-panel/keys` (redaction — `09-api-sections.md` §5); закрытый ключ и материал серта панели не отдаются; серверный серт воркера типа, дочерний от главного CA.
    - `/settings/s3worker/etcd-backup/accesskey` и `/settings/s3worker/etcd-backup/secretkey` — строки-секреты; пишет seed на bootstrap (txn «ключа нет», перезаписи нет, оператор не управляет); читает только лидер EtcdNode (имплементер `s3worker` инжектирует `S3W_ETCD_BACKUP_ACCESSKEY`/`S3W_ETCD_BACKUP_SECRETKEY`); спец-пара для ключа `backups` etcd-backup кластера, панели не отдаётся (redaction — `09-api-sections.md` §5).
  - В §1 после таблицы зафиксировать единственное место канонических параметров и SAN серверного серта воркера: DNS-имена всех атрибутированных контейнеров этого типа в сети `/settings/docker/network` по правилу имплементера (`11-workers.md` §5 для `s3worker`), дубликаты убираются; канонический набор SAN для `/workers/api_tls/etcdnode` не меняется; параметры выпуска — CN `<type>`, EKU `serverAuth`, срок 3650 дней, подпись `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`, `updated_by:"etcdnode"`, при перевыпуске сохраняются `client_ca_pem` и `client_ca_key_pem`; никому не отдаются закрытый материал `client_ca_key_pem` и каноническая пара (`client_ca_pem` + `client_ca_key_pem`) целиком, тогда как публичный `client_ca_pem` выдаётся для доверия по правилу `00-etcd-contract.md` §1 (панели, env `S3WORKER_API__TLS__CLIENT_CA_PEM`, поле `ca_pem` ответа `POST /api/s3worker/server-cert`, спецификация §5.3–§5.4). Там же зафиксировать семантику полей отметки: `unix` — время отметки, по которому считается давность `now - unix` и которое возвращается в `last_seen_unix` ответа панели; `updated_unix` — время записи отметки агентом EtcdNode (диагностика).
  - В §5 таблицу `/settings/**` дополнить строками `/settings/etcdnode/workers/activeSec` (целое, дефолт `30`) и `/settings/etcdnode/workers/unreachableSec` (целое, дефолт `90`), читает агент; в «Инвариантах записи и live-обновления» добавить fail-fast условие `0 < activeSec < unreachableSec` и applicability правила «невалидный набор не применяется».
  - В §2 «Инварианты записи» добавить пункты: `/workers/counts/<type>` лежит вне `/settings/**` и `/etcd/**`, запись — RMW по `mod_revision` (ключа нет — txn `version==0`), проигранная гонка — 503 и повтор клиента; для `etcdnode` каноническое хранилище числа — `/etcd/config` (правило §6.2); `/workers/api_tls/servers/<type>` выпускается по параметрам §1, закрытый `client_ca_key_pem` не покидает EtcdNode, публичный `client_ca_pem` выдаётся по правилу §1; `/workers/coordination/**` пишут только API-обработчик heartbeat (тип `s3worker`) и процесс J (лидер EtcdNode, тип `etcdnode`, с `unix` = момент наблюдения lease-ключа и `updated_unix` = момент записи отметки, по `processes/j-worker-coordination.md` §1); seed пишет только отсутствующие `/settings/s3worker/etcd-backup/**`.
  - В §6 явно ограничить область `/settings/services/**` сервисами, не переведёнными на воркеров (сегодня — `adminpanel`, §6.1): декларации `etcdnode` и `s3worker` там не создаются и этим механизмом не сопровождаются.
  - Добавить §6.2 «Ветка `/workers/counts/<type>` — желаемое число воркеров»: формат ключа, писатель, отображение для `etcdnode` на `/etcd/config` (RMW с сохранением `created_unix` и гвардом кворума `07-api.md` §2, отдельный ключ `/workers/counts/etcdnode` не пишется), ссылка на реестр типов и интерфейс имплементеров (`11-workers.md`), на переходы (`processes/i-worker-reconcile.md`).
  - В заголовке добавить ссылки на `processes/i-worker-reconcile.md`, `processes/j-worker-coordination.md`, `processes/k-worker-server-cert.md`.

- [ ] **Шаг 2. `processes/enums.md`: таблицы ВСЕХ значений**
  - §9 «Тип воркера (`<type>`)»: таблица ровно двух значений `etcdnode` и `s3worker` с подробным описанием каждого и ссылкой на спецификацию имплементера (`../11-workers.md` §4–§5).
  - §10 «Статус воркера (`GET /api/admin-panel/workers/{type}`)»: единственная в каноне таблица всех трёх значений `ACTIVE` (возраст отметки `≤ activeSec`; воркер жив, адрес пригоден для обращений), `STALE` (`activeSec < возраст ≤ unreachableSec`; адрес не гарантирован, нужна повторная проверка/перезапуск), `UNREACHABLE` (отметки нет или возраст `> unreachableSec`; обращаться нельзя), с указанием источника давности (`unix` отметки и часы агента) и порогов (`00-etcd-contract.md` §5).
  - §11 «Состояния выравнивания воркера»: полная таблица `DESIRED_UNKNOWN`, `IN_SYNC`, `START_ONE`, `STOP_ONE`, `FAILED` с условием и ссылкой на `i-worker-reconcile.md`.
  - §12 «Состояния координации воркера»: полная таблица `HEARTBEAT_ACCEPTED`, `HEARTBEAT_REJECTED`, `LEADER_OBSERVED`, `NO_LEADER`, `STATUS_DERIVED` с условием и ссылкой на `j-worker-coordination.md`.
  - §13 «Состояния серверного серта воркера»: полная таблица `NOT_GENERATED`, `CA_MISSING`, `GENERATION_FAILED`, `VALID`, `INVALID`, `ISSUED` с условием и ссылкой на `k-worker-server-cert.md`.
  - В заголовке дописать ссылки на `[I](i-worker-reconcile.md)`, `[J](j-worker-coordination.md)`, `[K](k-worker-server-cert.md)`.

- [ ] **Шаг 3. `README.md` (уровень 2)**
  - В §2 «Обязанности и границы» добавить: `/workers/counts/**`, `/workers/coordination/**`, `/workers/api_tls/servers/**` пишет EtcdNode; `/settings/services/**` сопровождает только сервисы, не переведённые на воркеров (`adminpanel`); главный CA не отдаётся никому.
  - В §3 «Функции» добавить две строки с ссылками ТОЛЬКО на уровень 3: `11-workers.md` (ветка «тип + количество», общий интерфейс имплементеров, выравнивание) и `12-worker-coordination.md` (координация воркеров, статусы по давности отметки).
  - В §4 «Взаимодействие» отразить три канала из спеки §3.1 (панель → EtcdNode количество/адреса/серт; панель → S3Worker прикладные операции; S3Worker → EtcdNode батч настроек/heartbeat/серт) со ссылкой на `07-api.md`.
  - В §5 добавить: координация воркеров и вывод статусов не привязаны к лидерству etcd; атрибутированная чистка трогает только объекты с метками EtcdNode.

- [ ] **Проверка Task 1**
  - `grep -nE '/workers/counts/<type>|/workers/coordination/<type>/heartbeats/<instance>|/workers/api_tls/servers/<type>|/settings/s3worker/etcd-backup/accesskey|/settings/etcdnode/workers/activeSec|## 9\.|## 10\.|## 11\.|## 12\.|## 13\.' arch/etcdnode/00-etcd-contract.md arch/etcdnode/processes/enums.md > /tmp/dc-t1.log 2>&1` →EXIT=0, все 10 строк найдены.
  - Скрипт проверки иерархии ссылок (проверка 4, без `--strict`, с разрешёнными `DEFERRED`-целями из перечня пяти создаваемых файлов) на трёх файлах → `EXIT=0`, `BAD_LINKS=0`; `DEFERRED` содержит только ещё не созданные файлы из Tasks 2–4.

### Task 2: Ветка «тип + количество», интерфейс имплементеров и выравнивание

**Файлы:**
- Create: `arch/etcdnode/11-workers.md`
- Create: `arch/etcdnode/processes/i-worker-reconcile.md`

**Interfaces:**
- Consumes: ключи и инварианты из `00-etcd-contract.md` §1–§2, §6.2; таблицы типов/состояний из `processes/enums.md` §9, §11; модель managed-узла из `04-placement.md` §2.1; docker-транспорт из `04-placement.md` §1.
- Produces: контракт общего интерфейса имплементеров (5 пунктов), спецификации `etcdnode` и `s3worker`, правила атрибуции и чистки; процесс I для Tasks 5–7.

- [ ] **Шаг 1. `11-workers.md` (уровень 3)**
  - §1 «Ветка «тип + количество»»: ссылка на `00-etcd-contract.md` §6.2 и `processes/enums.md` §9; перечисление зарегистрированных типов без повтора таблицы енумов; явный отказ от `/settings/services/**` + `processes/e-services.md` для управляемых воркеров (ссылка на `00-etcd-contract.md` §6 и `processes/e-services.md` §1), сохранение `/settings/services/adminpanel/**`.
  - §2 «Общий интерфейс имплементеров»: пять обязательных элементов контракта с точными входами/выходами:
    1. `Type` — идентификатор `<type>` ключа `/workers/counts/<type>` и CN клиентского серта воркера;
    2. `CompareDesiredWithFactAsync` — вход: желаемое число из `/workers/counts/<type>` (или `/etcd/config` для `etcdnode`), docker-факт атрибутированных контейнеров, отметки из `/workers/coordination/<type>/heartbeats/`; выход: `desired`, `actual`, состояние `IN_SYNC|START_ONE|STOP_ONE` по `processes/enums.md` §11;
    3. `StartOneAsync` — спецификация одного docker-контейнера: образ, имя, hostname/network-alias, сеть `/settings/docker/network`, env, монтирования, метки атрибуции, политика перезапуска;
    4. `StopOneAsync` — порядок `stop` → `remove` → удаление только атрибутированных томов этого экземпляра и его отметки;
    5. `GetAddressAndStatusAsync` — сбор `items` для `GET /api/admin-panel/workers/{type}` из отметок, статус по `processes/enums.md` §10, `leader` по `12-worker-coordination.md` §3.
  - §3 «Атрибуция и чистка»: обязательные метки контейнеров/томов `datacluster.managed=true`, `datacluster.worker.type=<type>`, `datacluster.worker.instance=<id>`; правило own-only (чужие и неатрибутированные контейнеры, сети, тома не затрагиваются); при `count = 0` удаляются только атрибутированные объекты данного типа, разовая потеря отметки не влечёт удаление контейнера.
  - §4 «Имплементер `etcdnode`»: желаемое число берётся из `/etcd/config` (отображение из `00-etcd-contract.md` §6.2), имя контейнера `<name>` по `04-placement.md` §2.1, образ `datacluster/etcdnode:dev`, docker-политика перезапуска не ставится, удаление/добавление — полная замена managed-члена через `processes/a-membership.md` и `processes/b-node-supervisor.md`, не более одной структурной операции за тик; отметки для общего координационного пространства формирует лидер EtcdNode из `/etcd/instances/<id>` и `/etcd/api/<id>` без нового HTTP-оператора.
  - §5 «Имплементер `s3worker`»: имя контейнера `s3worker-<n>` (`<n>` — 16 строчных hex, случайный на каждое создание), образ `datacluster/s3worker:dev`, сеть `/settings/docker/network`, API `:8080` внутри сети без host-публикации, монтирование `/var/run/docker.sock:/var/run/docker.sock`, env клиентского серта `S3WORKER_API__TLS__CLIENT_CERT`, `S3WORKER_API__TLS__CLIENT_KEY`, `S3WORKER_API__TLS__CLIENT_CA_PEM` (из `/workers/api_tls/clients/s3worker` и `client_ca_pem` ключа `/workers/api_tls/etcdnode`), env `S3W_ETCD_BACKUP_ACCESSKEY`/`S3W_ETCD_BACKUP_SECRETKEY` (из `/settings/s3worker/etcd-backup/**`; полупара — fail-fast старта, `00-etcd-contract.md` §1); серверный серт в env НЕ инжектируется — доставка исключительно по `POST /api/s3worker/server-cert` (`processes/k-worker-server-cert.md`); политика перезапуска контейнера не ставится (дрифт/подъём обеспечивает процесс I).
  - Ссылки только на родителя `README.md`, соседей уровня 3 (`00-etcd-contract.md`, `04-placement.md`, `07-api.md`, `12-worker-coordination.md`) и дочерние `processes/a-membership.md`, `processes/b-node-supervisor.md`, `processes/e-services.md`, `processes/enums.md`, `processes/i-worker-reconcile.md`, `processes/k-worker-server-cert.md`.

- [ ] **Шаг 2. `processes/i-worker-reconcile.md` (уровень 4)**
  - §1 «Исполнитель и вход»: только лидер под `/etcd/leader` в `ReconcileLoop` каждый `ScanIntervalSec` после шагов `MembershipProcess`/orphan-cleanup/`e-services`/`f-api-tls`; вход — `/workers/counts/**` (и `/etcd/config` для `etcdnode`), docker-факт и `/workers/coordination/<type>/heartbeats/**`; решение по свежему факту, без локального кэша, без новых клеймов.
  - §2 «Состояния и переходы»: полная таблица по `processes/enums.md` §11 с условиями и действиями:
    - `DESIRED_UNKNOWN` (ключа нет, невалидное значение, etcd не читается) → `IN_SYNC`/`START_ONE`/`STOP_ONE` по факту следующего тика, действий нет;
    - `IN_SYNC` (`actual == desired`) → `START_ONE`/`STOP_ONE` при изменении желаемого или факта;
    - `START_ONE` (`actual < desired`) → `StartOneAsync` одного контейнера этого типа → `IN_SYNC` либо `FAILED`;
    - `STOP_ONE` (`actual > desired`, включая `desired = 0`) → `StopOneAsync` одного контейнера этого типа → `IN_SYNC` либо `FAILED`;
    - `FAILED` (ошибка docker/etcd) → лог «тип, операция, причина» без секретов → повтор по факту следующего тика.
  - §3 «Бюджет за тик»: не более одного действия (`START_ONE` или `STOP_ONE`) на каждый тип за тик; разных типов за один тик — несколько (по одному на тип); порядок типов — по возрастанию `<type>` (`Ordinal`).
  - §4 «Идемпотентность и takeover»: `create` при 409 «имя занято» проверяется инспекцией меток; `start` уже Running = успех; `remove` при 404 = успех; смена лидера доигрывает по факту docker-объектов и отметок, не по локальному журналу; потеря `/etcd/leader` прерывает тик cancellation-гвардом.
  - §5 «Ошибки и наблюдаемость»: повтор на следующем тике, отдельных бэкоффов нет; логи без значений секретов; новых статус-ключей в etcd процесс не вводит; связь с метриками `08-operability.md` §4.

- [ ] **Проверка Task 2**
  - `grep -nE 'StartOneAsync|StopOneAsync|CompareDesiredWithFactAsync|GetAddressAndStatusAsync|datacluster\.worker\.type|S3W_ETCD_BACKUP_|DESIRED_UNKNOWN|IN_SYNC|START_ONE|STOP_ONE|FAILED' arch/etcdnode/11-workers.md arch/etcdnode/processes/i-worker-reconcile.md > /tmp/dc-t2.log 2>&1` → EXIT=0, все 11 имени найдены.
  - `grep -c '| \`[A-Z_]*\` |' arch/etcdnode/processes/i-worker-reconcile.md` → ≥ 5 строк таблицы состояний.

### Task 3: Общая координация воркеров и статусы по давности отметки

**Файлы:**
- Create: `arch/etcdnode/12-worker-coordination.md`
- Create: `arch/etcdnode/processes/j-worker-coordination.md`

**Interfaces:**
- Consumes: `/workers/coordination/<type>/heartbeats/<instance>` и пороги из `00-etcd-contract.md` §1, §5; статусы из `processes/enums.md` §10; состояния из `processes/enums.md` §12; `GetAddressAndStatusAsync` из `11-workers.md` §2.
- Produces: правило наблюдения лидерства и вычисления статуса для `07-api.md` и `processes/j-worker-coordination.md`; состав ключей `/s3worker/**` для этапа 7.

- [ ] **Шаг 1. `12-worker-coordination.md` (уровень 3)**
  - §1 «Координационное пространство»: ключ `/workers/coordination/<type>/heartbeats/<instance>` (формат — `00-etcd-contract.md` §1) общий для всех типов; запись для `s3worker` — только через `POST /api/s3worker/heartbeat`, для `etcdnode` — лидером EtcdNode из `/etcd/instances/<id>` и `/etcd/api/<id>`: `address` = поле `url` ключа `/etcd/api/<id>`, `leader_claim` = `true` только для агента — держателя `/etcd/leader`, `false` для остальных; ключ без lease, удаляется при атрибутированной чистке выведенного экземпляра; давность считается как `now - unix` по часам агента, пороги `activeSec`/`unreachableSec` — `00-etcd-contract.md` §5.
  - §2 «Статусы»: ссылка на единственную таблицу всех значений `processes/enums.md` §10; без повтора формулировок условий; источник адреса — поле `address` отметки, не docker-инспекция.
  - §3 «Наблюдение гонки за лидерство»: лидерство воркеров выбирают сами воркеры; EtcdNode не назначает лидера; источник `leader_claim` — отметка воркера (`s3worker`) либо наблюдаемый факт удержания `/etcd/leader` агентом (`etcdnode`, §1), при этом статус и адрес воркера по давности отметки к лидерству etcd не привязаны; правило: среди отметок со статусом `ACTIVE` и `leader_claim=true` наблюдаемым лидером типа считается экземпляр с минимальным `unix`, при равенстве — с минимальным `instance` (`Ordinal`); у всех остальных `leader=false`; при отсутствии таких отметок `leader=false` у всех; флаг `leader` не меняет статус `ACTIVE`/`STALE`/`UNREACHABLE`.
  - §4 «Координация S3Worker»: состав ключей из `../pg/arch/s3-clusters/08-coordination.md` (указать источник именем файла в тексте, без ссылки вне иерархии): `/s3worker/leader`, `/s3worker/claims/<C>`, `/s3worker/instances/<id>`, `/s3worker/work/<C>`, `/s3worker/portalloc/<C>`, `/s3worker/locks/portalloc`, `/s3worker/rotations/<C>`, `/s3worker/probes/<C>`; все пишутся только через `POST /api/s3worker/settings` (префикс `/s3worker/`), EtcdNode проверяет только границы ключей и не интерпретирует семантику; ключ `/s3worker/api/<id>` из pg не переносится — адрес и статус выдаёт `GET /api/admin-panel/workers/{type}` по отметке, серверный серт выпускает EtcdNode (`k-worker-server-cert.md`).
  - Ссылки только на родителя `README.md`, соседей уровня 3 (`00-etcd-contract.md`, `07-api.md`, `11-workers.md`) и дочерние `processes/enums.md`, `processes/j-worker-coordination.md`, `processes/k-worker-server-cert.md`.

- [ ] **Шаг 2. `processes/j-worker-coordination.md` (уровень 4)**
  - §1 «Исполнитель и вход»: приём heartbeat и запись отметок типа `s3worker` — API-обработчик секции `s3worker` на каждом агенте; формирование и запись отметок `/workers/coordination/etcdnode/heartbeats/<instance>` — лидер EtcdNode под `/etcd/leader` в процессе J из `/etcd/instances/<id>` и `/etcd/api/<id>`: `address` = `url` ключа `/etcd/api/<id>`, `leader_claim` = `true` только для держателя `/etcd/leader`, `unix` = момент наблюдения lease-ключа, `updated_unix` = момент записи отметки; выпуск ответа панели — обработчик секции `admin-panel` на каждом агенте; чтение всегда из `/workers/coordination/<type>/heartbeats/**` (без кэша), контракт — `00-etcd-contract.md` §1.
  - §2 «Состояния и переходы»: полная таблица по `processes/enums.md` §12:
    - `HEARTBEAT_ACCEPTED` (валидное тело `instance`, `address`, `leader_claim`, `unix`, запись отметки с `updated_unix` для `s3worker`; для `etcdnode` — сформированная и записанная лидером отметка с `address` из `/etcd/api/<id>`, `leader_claim` = `true` только для держателя `/etcd/leader`, `unix` = момент наблюдения lease-ключа, `updated_unix` = момент записи) → `LEADER_OBSERVED`/`NO_LEADER`/`STATUS_DERIVED`;
    - `HEARTBEAT_REJECTED` (невалидное тело или отказ etcd → 400/503) → повтор воркера;
    - `LEADER_OBSERVED` (есть `ACTIVE` с `leader_claim=true`) → `STATUS_DERIVED`;
    - `NO_LEADER` (нет `ACTIVE` с `leader_claim=true`) → `STATUS_DERIVED`;
    - `STATUS_DERIVED` (для каждого экземпляра вычислены `status` по `processes/enums.md` §10 и `leader` по `12-worker-coordination.md` §3) → `LEADER_OBSERVED`/`NO_LEADER` на следующем запросе.
  - §3 «Формирование ответа панели»: `items` сортируются по `instance` (`Ordinal`), `address` = поле `address` отметки, `last_seen_unix` = поле `unix` отметки (по той же формуле давности `now - unix`), `status` и `leader` — по `processes/enums.md` §10 и `12-worker-coordination.md` §3; пустой набор — `{"items":[]}`; формат и коды — `07-api.md` §2.
  - §4 «Чистка и независимость»: отметка удаляется только атрибутированной чисткой (`11-workers.md` §3) при удалении экземпляра; истечение `/etcd/leader` не меняет давность отметок и не делает воркеры `UNREACHABLE`; новых ключей и клеймов процесс не вводит.

- [ ] **Проверка Task 3**
  - `grep -nE 'ACTIVE|STALE|UNREACHABLE|leader_claim|HEARTBEAT_ACCEPTED|HEARTBEAT_REJECTED|LEADER_OBSERVED|NO_LEADER|STATUS_DERIVED|/s3worker/locks/portalloc' arch/etcdnode/12-worker-coordination.md arch/etcdnode/processes/j-worker-coordination.md > /tmp/dc-t3.log 2>&1` → EXIT=0, все 10 строк найдены.
  - `grep -n 'processes/enums.md' arch/etcdnode/12-worker-coordination.md arch/etcdnode/processes/j-worker-coordination.md` → обе ссылки на единственную таблицу статусов; `grep -c '| \`ACTIVE\` |' arch/etcdnode/12-worker-coordination.md` → 0 (дублирования таблицы нет).

### Task 4: Процесс выпуска и выдачи серверного серта воркера

**Файлы:**
- Create: `arch/etcdnode/processes/k-worker-server-cert.md`

**Interfaces:**
- Consumes: `/workers/api_tls/servers/<type>` и правило SAN из `00-etcd-contract.md` §1–§2; главный CA `/workers/api_tls/etcdnode` (`client_ca_pem`, `client_ca_key_pem`); состояния из `processes/enums.md` §13; redaction из `09-api-sections.md` §5; форматы операций из `07-api.md` §2.
- Produces: полный автомат выдачи серверного серта для Tasks 5–7.

- [ ] **Шаг 1. Полное описание процесса (уровень 4)**
  - §1 «Исполнитель, вход и запреты»: генерация — только лидер под `/etcd/leader` по запросу панели `POST /api/admin-panel/workers/{type}/server-cert`; выдача — API-обработчик секции `s3worker` по `POST /api/s3worker/server-cert` через установленный mTLS-канал (CN `s3worker`); вход — `/workers/api_tls/etcdnode` (`client_ca_pem`, `client_ca_key_pem`), `/workers/api_tls/servers/<type>`; выход — только `/workers/api_tls/servers/<type>`; единственное место параметров выпуска, SAN-набора и запрета отдачи закрытого CA-материала — `../00-etcd-contract.md` §1–§2, процесс на него ссылается без пересказа и сверяет ключ с этим каноном.
  - §2 «Состояния и переходы»: полная таблица по `processes/enums.md` §13:
    - `NOT_GENERATED` (ключа нет; панель `POST` инициирует выпуск; `POST /api/s3worker/server-cert` — 404/409, воркер повторяет) → `VALID` либо `CA_MISSING`/`GENERATION_FAILED`;
    - `CA_MISSING` (`client_ca_key_pem` отсутствует/не парсится) → лог «выпуск невозможен» без значений, 503; повтор `POST` панели; решение принимается по факту ключа на каждый запрос → `VALID`;
    - `GENERATION_FAILED` (ошибка выпуска/записи; существующий ключ не меняется) → 503; повтор `POST` панели; решение принимается по факту ключа на каждый запрос → `VALID`;
    - `VALID` (парсится, не истёк, EKU `serverAuth`, подпись совпадает с `client_ca_pem`, SAN покрывает канонический набор) → повтор `POST` панели идемпотентен (`generated:false`); `POST /api/s3worker/server-cert` → `ISSUED`;
    - `INVALID` (битый PEM / истёк / неверный EKU / чужой CA / SAN не покрывает имена контейнеров) → перевыпуск с новым `updated_unix` и `generated:true` → `VALID` либо `GENERATION_FAILED`;
    - `ISSUED` (воркер получил `cert_pem`, `key_pem`, `ca_pem` = `client_ca_pem`, `updated_unix`; состояние etcd не меняется) → `VALID`.
  - §3 «Идемпотентность, takeover и redaction»: решение по факту ключа; конкурентную генерацию исключает единый лидер-клейм `/etcd/leader`; новый лидер после takeover пересчитывает состояние по ключу; панель получает `type`, `generated`, `updated_unix` без закрытого ключа (`09-api-sections.md` §5); выдача `cert_pem`/`key_pem` — только по валидному клиентскому серту `s3worker`.
  - §4 «Доверие на API воркера»: серверный серт принимает клиентские серты от того же CA, включая существующий серт панели без перевыпуска (`09-api-sections.md` §3); `:8080` S3Worker — mTLS; `/healthz`, `/metrics` воркера — открытая грань по `../pg/arch/s3worker/07-api.md` (указать источник именем файла в тексте, без ссылки вне иерархии).

- [ ] **Проверка Task 4**
  - `grep -nE 'NOT_GENERATED|CA_MISSING|GENERATION_FAILED|VALID|INVALID|ISSUED' arch/etcdnode/processes/k-worker-server-cert.md > /tmp/dc-t4.log 2>&1` → EXIT=0, все 6 состояний найдены.
  - `grep -c '| \`' arch/etcdnode/processes/k-worker-server-cert.md` → ≥ 6 строк таблицы состояний.

### Task 5: API-операции воркеров, метрики, секции и redaction

**Файлы:**
- Modify: `arch/etcdnode/07-api.md`
- Modify: `arch/etcdnode/08-operability.md`
- Modify: `arch/etcdnode/09-api-sections.md`

**Interfaces:**
- Consumes: ключи из `00-etcd-contract.md` §1–§2, §6.2; правила выравнивания из `11-workers.md` и `processes/i-worker-reconcile.md`; статусы/лидерство из `12-worker-coordination.md` и `processes/j-worker-coordination.md`; процесс серта из `processes/k-worker-server-cert.md`; таблицы `processes/enums.md` §9–§13.
- Produces: 8 фиксированных операций API (§3.2 и §3.3 спеки), 8 меток `operation`, обновлённые секции и redaction.

- [ ] **Шаг 1. `07-api.md`: 4 операции `/api/admin-panel/*`**
  - В таблице §2 заменить строку `/api/s3worker/*` «зарезервировано; операций нет» на 4 строки `/api/s3worker/*` и добавить 4 строки `/api/admin-panel/workers/{type}...` с кодами: `PUT .../count` — `200, 400, 404, 409, 503`; `GET ...` — `200, 404, 503`; `POST .../server-cert` — `200, 404, 503`; `GET .../server-cert` — `200, 404, 503`; общие коды 401/403 по `09-api-sections.md` §6, 503 при недоступности etcd или неаутентифицированном агенте.
  - В §2 «Тела операций» зафиксировать форматы (поля, типы, коды, валидация, маршрутизация):
    - `PUT /api/admin-panel/workers/{type}/count`: тело `{"count":N}`, `N` — целое `≥ 0`; ответ `{"type":"<type>","count":N}`; 400 — невалидное тело/отрицательное или дробное `N`; 404 — неизвестный тип (`processes/enums.md` §9); 409 — нарушение гварда кворума `0..7` / `external + N ≥ 3` при `type=etcdnode` (по правилу «Декларация состава» §2); запись — RMW по `mod_revision` (ключа нет — `version==0`), адресуется клиентскому URL лидера etcd напрямую по правилу «Декларация состава» §2, проигранная гонка — 503, клиент повторяет; для `etcdnode` — RMW по `/etcd/config` с сохранением `created_unix` и тем же гвардом кворума (`00-etcd-contract.md` §6.2).
    - `GET /api/admin-panel/workers/{type}`: ответ `{"items":[{"instance":"<id>","address":"<url>","status":"<status>","leader":<bool>,"last_seen_unix":<int>}]}`; сортировка по `instance` (`Ordinal`); пустой список — 200 `{"items":[]}`; 404 — неизвестный тип; 503 — etcd недоступен; `status` и `leader` — по `12-worker-coordination.md` §2–§3, `address` = поле `address` отметки, `last_seen_unix` = поле `unix` отметки (`processes/j-worker-coordination.md` §3).
    - `POST /api/admin-panel/workers/{type}/server-cert`: ответ `{"type":"<type>","generated":<bool>,"updated_unix":<int>}`; 404 — неизвестный тип; 503 — нет `client_ca_key_pem` или ошибка etcd; повтор идемпотентен (`generated=false`, если валидный серт уже есть); закрытый ключ не отдаётся (`09-api-sections.md` §5; `processes/k-worker-server-cert.md` §2–§3).
    - `GET /api/admin-panel/workers/{type}/server-cert`: ответ `{"type":"<type>","generated":<bool>,"updated_unix":<int>?}` (`updated_unix` отсутствует при `generated=false`); 404 — неизвестный тип; 503 — etcd недоступен.
  - В §4 «Потребители»: панель использует 4 новые операции плюс существующие; S3Worker — активный клиент секции `/api/s3worker/*`.

- [ ] **Шаг 2. `07-api.md`: 4 операции `/api/s3worker/*`**
  - В таблице §2 для этих четырёх строк указать коды: `POST /settings`, `POST /settings/read`, `POST /heartbeat` — `200, 400, 503`; `POST /server-cert` — `200, 404, 409, 503`.
  - `POST /api/s3worker/settings`: тело `{"items":[{"key":"<ключ>","value_b64":"<base64>"}]}`; непустой массив, каждый `key` с ведущим `/` в пределах `/s3/clusters/` или `/s3worker/`, `value_b64` — валидный base64; атомарная батч-запись одним txn через gateway агента с кредами `root` (`10-etcd-auth.md` §2); любая невалидная запись (в т. ч. `/settings/**`, `/workers/**`, `/etcd/**`) отклоняет батч целиком — 400; ответ `{"written":<int>}`; ошибка etcd — 503; семантику значений определяет воркер, EtcdNode её не проверяет.
  - `POST /api/s3worker/settings/read`: тело `{"prefixes":["<префикс>",…]}`; непустой массив непустых строк с ведущим `/` в пределах `/s3/clusters/` и `/s3worker/`; ответ `{"items":[{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}]}`; порядок по ключу (`Ordinal`), пересечения не дублируются; пустой результат — 200 `{"items":[]}`; невалидное тело/префикс — 400; ошибка etcd — 503.
  - `POST /api/s3worker/heartbeat`: тело `{"instance":"<id>","address":"<url>","leader_claim":<bool>,"unix":<int>}`; запись в `/workers/coordination/s3worker/heartbeats/<instance>` (`00-etcd-contract.md` §1, `processes/j-worker-coordination.md` §2); ответ `{"accepted":<bool>}`; 400 — невалидное тело (пустой `instance`, не-https-URL без хоста, не-bool `leader_claim`, `unix ≤ 0`); 503 — ошибка etcd.
  - `POST /api/s3worker/server-cert`: тело пустое; ответ `{"cert_pem":"<PEM>","key_pem":"<PEM>","ca_pem":"<PEM>","updated_unix":<int>}` по валидному клиентскому серту `s3worker`; до генерации панелью — 404/409, воркер повторяет; 503 — ошибка etcd; полный автомат — `processes/k-worker-server-cert.md`.

- [ ] **Шаг 3. `08-operability.md`: циклы и метрики**
  - В §1 таблицу циклов `ReconcileLoop` дополнить: после `e-services` и `f-api-tls` под тем же `/etcd/leader` (с cancellation-гвардом при потере лидерства) выполняются выравнивание воркеров (`processes/i-worker-reconcile.md`) и формирование/запись отметок типа `etcdnode` процессом J (`processes/j-worker-coordination.md` §1); приём heartbeat (`POST /api/s3worker/heartbeat`), вычисление статусов по давности отметок (`STATUS_DERIVED` на каждый запрос) и выдачу `GET /api/admin-panel/workers/{type}` зафиксировать отдельно как работу API-обработчиков на каждом агенте (`processes/j-worker-coordination.md` §1–§2), не прерываемую потерей `/etcd/leader`; статусы по давности отметок при смене лидера не сбрасываются.
  - В §2 добавить: идемпотентность и takeover распространяются на выравнивание по ветке «тип + количество» (по docker-факту и отметкам, без локального кэша).
  - В §4 список меток `etcdnode_api_operations_total` дополнить ровно восемью значениями: `admin-put-worker-count`, `admin-get-workers`, `admin-post-worker-server-cert`, `admin-get-worker-server-cert`, `s3worker-settings`, `s3worker-settings-read`, `s3worker-heartbeat`, `s3worker-server-cert`; метка `code` — фактический код ответа.
  - В §5 добавить live-применение `/settings/etcdnode/workers/{activeSec,unreachableSec}` со следующего тика и ссылку на `00-etcd-contract.md` §5; в заголовке дописать ссылки на `processes/i-worker-reconcile.md`, `processes/j-worker-coordination.md`, `processes/k-worker-server-cert.md`.

- [ ] **Шаг 4. `09-api-sections.md`: секции, серты, redaction**
  - В §2 таблице секций заменить строку `/api/s3worker/*` на активную: клиент S3Worker, CN `s3worker`, доступ — 4 операции из `07-api.md` §2; строку `/api/admin-panel/*` дополнить 4 операциями воркеров.
  - В §3 таблице клиентских сертов заменить строку `<будущий>` на `/workers/api_tls/clients/s3worker` (CN `s3worker`, EKU `clientAuth`, пишет лидер EtcdNode, читает сам сервис через env и API-обработчик для redaction); сохранить правило об `etcdnode`.
  - В §5 таблицу redaction дополнить строками: `/workers/api_tls/servers/<type>` — вырезается `key_pem` (остальные поля, включая `cert_pem` и `updated_unix`, сохраняются); `/settings/s3worker/etcd-backup/**` — значение полностью маскируется элементом `{"key","error"}` с фиксированным текстом без секрета; правило «битый JSON под.redacted-префиксом → `{"key","error"}`» распространяется на оба префикса.
  - В §7 убрать утверждение «`/api/s3worker/*` зарезервирован без операций»; зафиксировать: главный серт `client_ca_pem` + `client_ca_key_pem` панели и воркерам не отдаётся; выдача серверного серта воркера — `processes/k-worker-server-cert.md`.

- [ ] **Проверка Task 5**
  - `for s in 'PUT /api/admin-panel/workers/{type}/count' 'GET /api/admin-panel/workers/{type}' 'POST /api/admin-panel/workers/{type}/server-cert' 'GET /api/admin-panel/workers/{type}/server-cert' 'POST /api/s3worker/settings' 'POST /api/s3worker/settings/read' 'POST /api/s3worker/heartbeat' 'POST /api/s3worker/server-cert'; do grep -Fq -e "$s" arch/etcdnode/07-api.md || echo "MISSING:$s"; done > /tmp/dc-t5.log 2>&1` → EXIT=0, лог пуст.
  - `for s in admin-put-worker-count admin-get-workers admin-post-worker-server-cert admin-get-worker-server-cert s3worker-settings s3worker-settings-read s3worker-heartbeat s3worker-server-cert; do grep -Fq -e "$s" arch/etcdnode/08-operability.md || echo "MISSING:$s"; done >> /tmp/dc-t5.log 2>&1` → лог пуст.
  - `for s in '/workers/api_tls/servers/<type>' '/settings/s3worker/etcd-backup/**' '/workers/api_tls/clients/s3worker'; do grep -Fq -e "$s" arch/etcdnode/09-api-sections.md || echo "MISSING:$s"; done >> /tmp/dc-t5.log 2>&1; grep -Fc 'зарезервирован без операций' arch/etcdnode/09-api-sections.md >> /tmp/dc-t5.log 2>&1` → три позиции найдены, последняя строка `0`.

### Task 6: Сужение `e-services`, клиентские серты и bootstrap спец-пары

**Файлы:**
- Modify: `arch/etcdnode/processes/f-api-tls.md`
- Modify: `arch/etcdnode/processes/e-services.md`
- Modify: `arch/etcdnode/processes/d-seed-lifecycle.md`

**Interfaces:**
- Consumes: `11-workers.md` §2, §4–§5; `00-etcd-contract.md` §1, §6; `processes/k-worker-server-cert.md`.
- Produces: согласованные границы `e-services`/`f-api-tls`/`d-seed-lifecycle` без пересечения с управляемыми воркерами.

- [ ] **Шаг 1. `processes/f-api-tls.md`**
  - В §1 вход дополнить реестром типов воркеров (`../11-workers.md` §2, `../processes/enums.md` §9); выпуск клиентских сертов распространяется на `/workers/api_tls/clients/s3worker` (CN `s3worker`, EKU `clientAuth`, 3650 дней, подпись `client_ca_key_pem`), без внешней инициации; инжект env в контейнер `s3worker` выполняет имплементер (`../11-workers.md` §5).
  - В §4 точечно снять ограничение «только сервисы `/settings/services/**` с `api-client=true`» для `s3worker`: лидер **безусловно** выпускает `/workers/api_tls/clients/s3worker` **вне декларации `/settings/services/**`** по образцу безусловного выпуска `clients/etcdnode` в том же §4, с проверкой валидности ключа по таблице §4; декларация сервиса для `s3worker` не требуется и не создаётся (`../00-etcd-contract.md` §6).
  - В §5 явно указать: тот же `client_ca_key_pem` используется процессом K для серверных сертов воркеров; отсутствие ключа блокирует и клиентские, и серверные выпуски; никому не отдаются закрытый `client_ca_key_pem` и каноническая пара (`client_ca_pem` + `client_ca_key_pem`) целиком, тогда как публичный `client_ca_pem` выдаётся для доверия по `../00-etcd-contract.md` §1 (панели, env `S3WORKER_API__TLS__CLIENT_CA_PEM`, поле `ca_pem` ответа `POST /api/s3worker/server-cert`; спецификация §5.3–§5.4).
  - В §6 добавить: серверные серты воркеров выпускает процесс K в `/workers/api_tls/servers/<type>`, перевыпуск `/workers/api_tls/etcdnode` их не заменяет.
  - В заголовке добавить ссылку на соседний `[k-worker-server-cert.md](k-worker-server-cert.md)`.

- [ ] **Шаг 2. `processes/e-services.md`**
  - В §1 явно сузить область: процесс сопровождает ТОЛЬКО сервисы, не переведённые на воркеров (сегодня — `adminpanel`, `../00-etcd-contract.md` §6.1); типы `etcdnode` и `s3worker` не сопровождаются — для `etcdnode` желаемое число хранится в `/etcd/config` (отображение `../00-etcd-contract.md` §6.2), для `s3worker` — в `/workers/counts/s3worker` (`../11-workers.md`), переходы описаны в соседнем `[i-worker-reconcile.md](i-worker-reconcile.md)`.
  - В §2–§5 сохранить таблицы валидации, инжекта, состояний и дрифта для оставшихся деклараций, добавив в §1 и §8 явную оговорку о применимости; уже зафиксированный в §8 факт «удаление декларации не удаляет контейнер и серты» НЕ повторять, добавить только: для управляемых воркеров удаление контейнера выполняется процессом I при `count = 0` (`i-worker-reconcile.md`), а не удалением декларации `/settings/services/**`.
  - В заголовке добавить ссылку на соседний `[i-worker-reconcile.md](i-worker-reconcile.md)`.

- [ ] **Шаг 3. `processes/d-seed-lifecycle.md`**
  - В `processes/d-seed-lifecycle.md` §0 (добавить подраздел «Bootstrap-записи», со ссылкой на `g-etcd-auth.md` §4) добавить: seed генерирует и пишет txn «ключа нет» `/settings/s3worker/etcd-backup/accesskey` и `/settings/s3worker/etcd-backup/secretkey` (два независимых 16-байтовых CSPRNG-секрета в hex по 32 символа, не логируются, не перезаписываются, оператор ею не управляет; формат и читатель — `../00-etcd-contract.md` §1); при повторном seed с сохранёнными данными значения перенимаются из etcd.
  - Явно зафиксировать: seed НЕ пишет `/workers/counts/**` и НЕ создаёт декларации `/settings/services/etcdnode/**` или `/settings/services/s3worker/**`; запись `ADMINPANEL_API__ENDPOINTS__0..N` сохраняется только для не-воркера `adminpanel` (`../00-etcd-contract.md` §6.1, `[e-services.md](e-services.md)`).
  - В ссылках не перешагивать через уровень: из процесса уровня 4 допустимы `../00-etcd-contract.md`, `../11-workers.md`, соседние `e-services.md`/`i-worker-reconcile.md`.

- [ ] **Проверка Task 6**
  - `grep -nE 'clients/s3worker|k-worker-server-cert|не переведённые на воркеров|i-worker-reconcile|etcd-backup/accesskey|etcd-backup/secretkey|НЕ пишет .*/workers/counts' arch/etcdnode/processes/f-api-tls.md arch/etcdnode/processes/e-services.md arch/etcdnode/processes/d-seed-lifecycle.md > /tmp/dc-t6.log 2>&1` → EXIT=0, все 7 токенов найдены.
  - `awk '/^## 4\./,/^## 5\./' arch/etcdnode/processes/f-api-tls.md | grep -nE '/workers/api_tls/clients/s3worker|безусловно|вне декларации' >> /tmp/dc-t6.log 2>&1` → EXIT=0, в §4 не менее 3 строк: с `/workers/api_tls/clients/s3worker`, «безусловно» и «вне декларации» (исключение из условия `api-client=true` зафиксировано именно в §4).
  - `grep -n 's3worker' arch/etcdnode/processes/e-services.md` → только строки об ИСКЛЮЧЕНИИ типа из области процесса; `grep -Fc '/settings/services/s3worker' arch/etcdnode/processes/d-seed-lifecycle.md` → 1 (строка «НЕ создаёт»).

### Task 7: Итоговое согласование модели агента, размещения и etcd-auth

**Файлы:**
- Modify: `arch/etcdnode/01-agent.md`
- Modify: `arch/etcdnode/04-placement.md`
- Modify: `arch/etcdnode/10-etcd-auth.md`

**Interfaces:**
- Consumes: все файлы Tasks 1–6.
- Produces: непротиворечивый канон `arch/etcdnode/**` без дублирования фактов и с соблюдением иерархии ссылок.

- [ ] **Шаг 1. `01-agent.md`**
  - В §3 добавить: `/workers/counts/**`, `/workers/coordination/**`, `/workers/api_tls/servers/**` и `/settings/s3worker/etcd-backup/**` в эффективный конфиг агента не входят; env воркеров формирует соответствующий имплементер (`11-workers.md` §4–§5); пороги живости воркеров читаются из `/settings/etcdnode/workers/**` (`00-etcd-contract.md` §5).
  - В §4 дополнить перечень лидерских функций под `/etcd/leader` (с cancellation-гвардом при потере лидерства): выравнивание воркеров (`processes/i-worker-reconcile.md`) и формирование/запись отметок типа `etcdnode` процессом J (`processes/j-worker-coordination.md` §1); приём heartbeat (`POST /api/s3worker/heartbeat`), вычисление статусов по давности отметок и выдачу `GET /api/admin-panel/workers/{type}` зафиксировать отдельно как работу API-обработчиков на каждом агенте (`processes/j-worker-coordination.md` §1–§2), не прерываемую потерей `/etcd/leader`; статусы воркеров выводятся из давности отметок и от `/etcd/leader` не зависят (`12-worker-coordination.md` §3).
  - В заголовке добавить ссылки на `processes/i-worker-reconcile.md`, `processes/j-worker-coordination.md`, `processes/k-worker-server-cert.md`.

- [ ] **Шаг 2. `04-placement.md`**
  - В §2.1 таблице (строка `etcd-node`) уточнить: имя зарезервировано в `/settings/services/**` для сервисов, не переведённых на воркеров; managed-узлы EtcdNode как воркерский тип управляются отображением `/workers/counts/etcdnode` → `/etcd/config` (`11-workers.md` §4, `00-etcd-contract.md` §6.2); формат имени `<name>` и правила генерации `<n>` не меняются.

- [ ] **Шаг 3. `10-etcd-auth.md`**
  - В §2 добавить: все операции `/api/s3worker/*` (включая `POST /api/s3worker/heartbeat` и чтение/запись `/s3/clusters/**`, `/s3worker/**`) исполняются gateway агента с кредами `root`; EtcdNode остаётся единственным прямым клиентом etcd; сертификаты воркеров и панели доступа к etcd не дают.

- [ ] **Шаг 4. Сквозная сверка этапа**
  - Прогнать все проверки из раздела «Критерии готовности»; записать вывод полностью в `/tmp/dc-stage1-gate.log`.
  - Устранить найденные расхождения точечно в файлах Tasks 1–7, повторить проверки до `EXIT=0` по всем пунктам.

- [ ] **Проверка Task 7**
  - `grep -nE 'i-worker-reconcile|j-worker-coordination|/workers/counts|/workers/coordination|/settings/etcdnode/workers' arch/etcdnode/01-agent.md` → EXIT=0; `grep -n '/workers/counts/etcdnode' arch/etcdnode/04-placement.md` → EXIT=0; `grep -n '/api/s3worker/\*' arch/etcdnode/10-etcd-auth.md` → EXIT=0.

## Критерии готовности

Все команды исполняются из корня worktree `.worktrees/feat-s3worker-stage-1` в фоне (`run_in_background: true`), с полным выводом в лог-файл и таймаутом ≤ 30 с. Сборки и тесты не запускаются; коммиты выполняются только по разделу «Список коммитов». Проверки 1–10 выполняются после Task 7; проверка 4 дополнительно — после каждой задачи: без `--strict` (допускаются `DEFERRED`-цели из перечня пяти файлов, создаваемых Tasks 2–4), после Task 7 — только с `--strict` (`DEFERRED=0`, `BAD_LINKS=0`).

### Проверка 1. Состав изменённых файлов

```bash
git status --porcelain > /tmp/dc-gate1-raw.log 2>&1; echo GIT_EXIT=$? > /tmp/dc-gate1.log
awk '!/^.. docs\/superpowers\/2026-12-20-datacluster-s3worker\/stage-1\/review(-[^/]*)?\.md$/' /tmp/dc-gate1-raw.log >> /tmp/dc-gate1.log; echo EXIT=$? >> /tmp/dc-gate1.log
grep -nE '^.. (src/|tests/|spec\.md|AGENTS\.md|memory\.md)' /tmp/dc-gate1.log > /tmp/dc-gate1-forbidden.log 2>&1; echo FORBIDDEN_EXIT=$? >> /tmp/dc-gate1-forbidden.log
```

Ожидаемо: `GIT_EXIT=0`, `EXIT=0`, `FORBIDDEN_EXIT=1`; в `/tmp/dc-gate1.log` ровно 17 строк из «Карты файлов» (5 новых `??` и 12 изменённых ` M` в `arch/etcdnode/**`); служебные файлы ревью (`stage-1/review.md`, `stage-1/review-*.md`) исключены, `plan.md` отсутствует (закоммичен коммитом 0 до старта задач); нет файлов `src/`, `tests/`, `spec.md`, `AGENTS.md`, `memory.md`.

### Проверка 2. Объём плана

```bash
wc -l docs/superpowers/2026-12-20-datacluster-s3worker/stage-1/plan.md > /tmp/dc-gate2.log 2>&1; echo EXIT=$? >> /tmp/dc-gate2.log
```

Ожидаемо: `EXIT=0`, число строк ≤ 1000.

### Проверка 3. Отсутствие неопределённостей

```bash
grep -nEi '[T]BD|[T]ODO|разо[б]раться по месту|пр[и]мерно|пр[и] необходимости' arch/etcdnode/*.md arch/etcdnode/processes/*.md docs/superpowers/2026-12-20-datacluster-s3worker/stage-1/plan.md > /tmp/dc-gate3.log 2>&1; echo EXIT=$? >> /tmp/dc-gate3.log
```

Ожидаемо: `EXIT=1`, в логе только строка `EXIT=1` (совпадений нет; квадратные скобки в выражении исключают саму строку команды из совпадений).

### Проверка 4. Строгая иерархичность и существование ссылок

```bash
cat > /tmp/dc-stage1-links.py <<'PY'
import glob, os, re, sys
strict = "--strict" in sys.argv
future = {
    "arch/etcdnode/11-workers.md",
    "arch/etcdnode/12-worker-coordination.md",
    "arch/etcdnode/processes/i-worker-reconcile.md",
    "arch/etcdnode/processes/j-worker-coordination.md",
    "arch/etcdnode/processes/k-worker-server-cert.md",
}
bad = []
deferred = []
for p in glob.glob("arch/etcdnode/**/*.md", recursive=True):
    lvl = 2 if p.endswith("/README.md") else (4 if "/processes/" in p else 3)
    text = open(p, encoding="utf-8").read()
    for tgt in re.findall(r"\]\(([^)]+)\)", text):
        if tgt.startswith(("http://", "https://", "#")):
            continue
        rel = tgt.split("#")[0]
        full = os.path.normpath(os.path.join(os.path.dirname(p), rel))
        if not os.path.isfile(full):
            if not strict and full in future:
                deferred.append((p, tgt))
                continue
            bad.append((p, tgt, "MISSING"))
            continue
        if full.startswith("arch/"):
            tl = 2 if full.endswith("/README.md") else (4 if "/processes/" in full else 3)
            if abs(lvl - tl) > 1:
                bad.append((p, tgt, "LEVEL"))
print("DEFERRED=%d" % len(deferred))
print("BAD_LINKS=%d" % len(bad))
for b in bad:
    print(*b)
PY
python3 /tmp/dc-stage1-links.py > /tmp/dc-gate4.log 2>&1; echo EXIT=$? >> /tmp/dc-gate4.log
python3 /tmp/dc-stage1-links.py --strict > /tmp/dc-gate4-strict.log 2>&1; echo EXIT=$? >> /tmp/dc-gate4-strict.log
```

Ожидаемо после Tasks 1–6 (`/tmp/dc-gate4.log`, без `--strict`): `EXIT=0`, `BAD_LINKS=0`; `DEFERRED` может содержать только ссылки на пять файлов из `future` (создаются Tasks 2–4). Ожидаемо после Task 7 (`/tmp/dc-gate4-strict.log`, с `--strict`): `EXIT=0`, `DEFERRED=0`, `BAD_LINKS=0` (все ссылки существуют, перешагивания через уровень нет).

### Проверка 5. Все 8 операций API и 8 меток

```bash
for s in 'PUT /api/admin-panel/workers/{type}/count' 'GET /api/admin-panel/workers/{type}' 'POST /api/admin-panel/workers/{type}/server-cert' 'GET /api/admin-panel/workers/{type}/server-cert' 'POST /api/s3worker/settings' 'POST /api/s3worker/settings/read' 'POST /api/s3worker/heartbeat' 'POST /api/s3worker/server-cert'; do grep -Fq -e "$s" arch/etcdnode/07-api.md || echo "MISSING:$s"; done > /tmp/dc-gate5.log 2>&1
for s in admin-put-worker-count admin-get-workers admin-post-worker-server-cert admin-get-worker-server-cert s3worker-settings s3worker-settings-read s3worker-heartbeat s3worker-server-cert; do grep -Fq -e "$s" arch/etcdnode/08-operability.md || echo "MISSING:$s"; done >> /tmp/dc-gate5.log 2>&1
echo EXIT=$? >> /tmp/dc-gate5.log
```

Ожидаемо: `EXIT=0`, в логе только строка `EXIT=0` (ни одной `MISSING:`).

### Проверка 6. Единственная таблица статусов воркеров

```bash
awk '/^## 10\./,/^## 11\./' arch/etcdnode/processes/enums.md | grep -nE '^\| `(ACTIVE|STALE|UNREACHABLE)` \|' > /tmp/dc-gate6.log 2>&1
for f in arch/etcdnode/*.md arch/etcdnode/processes/*.md; do if [ "$f" != arch/etcdnode/processes/enums.md ]; then c=$(grep -cE '^\| `(ACTIVE|STALE|UNREACHABLE)` \|' "$f"); if [ "$c" -gt 0 ]; then echo "DUP:$f:$c"; fi; fi; done >> /tmp/dc-gate6.log 2>&1
echo EXIT=$? >> /tmp/dc-gate6.log
```

Ожидаемо: `EXIT=0`; первые 3 строки — `ACTIVE`, `STALE`, `UNREACHABLE` из раздела §10 `processes/enums.md` (строка `| \`UNREACHABLE\` |` из §1 «Состояние managed-узла» в выборку не попадает); ни одной строки `DUP:` — в остальных файлах таблицы статусов воркеров нет.

### Проверка 7. Отказ от `/settings/services/**` для воркеров

```bash
grep -nE '/settings/services/(etcdnode|s3worker)' arch/etcdnode/*.md arch/etcdnode/processes/*.md > /tmp/dc-gate7.log 2>&1; echo EXIT=$? >> /tmp/dc-gate7.log
```

Ожидаемо: `EXIT=0`, ровно 2 строки: `arch/etcdnode/09-api-sections.md:48` с отрицанием «а не декларация сервиса `/settings/services/etcdnode`» (сохранено по Task 5 Шаг 4) и строка из `processes/d-seed-lifecycle.md` с явным запретом на создание таких деклараций; деклараций в `00-etcd-contract.md` §6 и `processes/e-services.md` нет.

### Проверка 8. Отдельные файлы процессов и таблицы всех енумов

```bash
ls arch/etcdnode/processes/i-worker-reconcile.md arch/etcdnode/processes/j-worker-coordination.md arch/etcdnode/processes/k-worker-server-cert.md > /tmp/dc-gate8.log 2>&1
grep -cE '^## (9|10|11|12|13)\.' arch/etcdnode/processes/enums.md >> /tmp/dc-gate8.log 2>&1
echo EXIT=$? >> /tmp/dc-gate8.log
```

Ожидаемо: `EXIT=0`; 3 имени файлов и строка `5`.

### Проверка 9. Redaction и главный CA

```bash
for s in 'client_ca_key_pem' '/workers/api_tls/servers/<type>' '/settings/s3worker/etcd-backup/**'; do grep -Fq -e "$s" arch/etcdnode/09-api-sections.md || echo "MISSING:$s"; done > /tmp/dc-gate9.log 2>&1
grep -Fc 'зарезервирован без операций' arch/etcdnode/09-api-sections.md >> /tmp/dc-gate9.log 2>&1
grep -Fc '/api/s3worker/*' arch/etcdnode/10-etcd-auth.md >> /tmp/dc-gate9.log 2>&1
echo EXIT=$? >> /tmp/dc-gate9.log
```

Ожидаемо: `EXIT=0`; ни одной `MISSING:`; строка `0` (устаревшее «зарезервирован без операций» удалено); строка `≥ 1` для `/api/s3worker/*` в `10-etcd-auth.md`.

### Проверка 10. Полнота состояний в файлах процессов

```bash
for s in DESIRED_UNKNOWN IN_SYNC START_ONE STOP_ONE FAILED; do grep -Fq -e "$s" arch/etcdnode/processes/i-worker-reconcile.md || echo "MISSING:i:$s"; done > /tmp/dc-gate10.log 2>&1
for s in HEARTBEAT_ACCEPTED HEARTBEAT_REJECTED LEADER_OBSERVED NO_LEADER STATUS_DERIVED; do grep -Fq -e "$s" arch/etcdnode/processes/j-worker-coordination.md || echo "MISSING:j:$s"; done >> /tmp/dc-gate10.log 2>&1
for s in NOT_GENERATED CA_MISSING GENERATION_FAILED VALID INVALID ISSUED; do grep -Fq -e "$s" arch/etcdnode/processes/k-worker-server-cert.md || echo "MISSING:k:$s"; done >> /tmp/dc-gate10.log 2>&1
echo EXIT=$? >> /tmp/dc-gate10.log
```

Ожидаемо: `EXIT=0`, в логе только строка `EXIT=0`; все состояния из `processes/enums.md` §11–§13 присутствуют в своих файлах процессов.

Непроверенным остаётся только будущая реализация этапов 2–6: на этапе 1 кода нет, сборки и тесты не запускаются.

## Риски

| # | Риск | Последствие | Способ обнаружения |
|---|---|---|---|
| R1 | Дублирование декларации числа воркеров в `/workers/counts/**` и `/settings/services/**` | Два независимых контура выравнивания борются за одни контейнеры, нестабильный состав | Проверки 7 и `e-services.md` §1; чтение `00-etcd-contract.md` §6–§6.2 |
| R2 | Привязка статуса воркера или лидерства к `/etcd/leader` | При смене лидера etcd панель теряет статусы/адреса живых воркеров | Чтение `12-worker-coordination.md` §3 и `j-worker-coordination.md` §4; проверка отсутствия `/etcd/leader` в формуле статуса |
| R3 | Неполная таблица значений енума или отсутствие перехода в файле процесса | Логическая ошибка канона переходит в код этапов 2–6 и в нестабильные тесты | Проверка 8; сверка всех состояний из `enums.md` §9–§13 с таблицами в `i/j/k` |
| R4 | Нарушение иерархии ссылок (например, из `processes/` на `README.md`) | Блокирующее замечание ревью канона | Проверка 4 (`BAD_LINKS=0`) |
| R5 | Утечка `key_pem` серверного серта или спец-пары `S3W_ETCD_BACKUP_*` через `/api/admin-panel/keys` | Раскрытие закрытых ключей и кредов etcd-backup кластера | Проверка 9; чтение `09-api-sections.md` §5, `07-api.md` §2, `k-worker-server-cert.md` §3 |
| R6 | Чистка по имени контейнера без проверки меток атрибуции | Удаление чужих/неатрибутированных контейнеров и томов контура | Чтение `11-workers.md` §3 и `i-worker-reconcile.md` §2 (`StopOneAsync`, own-only) |
| R7 | SAN серверного серта не покрывает DNS-имена контейнеров воркеров | mTLS-handshake панели с S3Worker падает при любом новом экземпляре | Чтение `00-etcd-contract.md` §1 (правило SAN), `11-workers.md` §5, `k-worker-server-cert.md` §2 (`INVALID`) |
| R8 | Расхождение форматов полей в `07-api.md` со спекой §3.2–§3.3 | Несовместимость API между этапами 5, 8, 12 | Построчное сравнение 8 операций с таблицами спеки §3.2–§3.3; проверка 5 |
| R9 | Ключ `/workers/coordination/<type>/heartbeats/<instance>` получит lease TTL | При потере воркера ключ исчезнет, статус `STALE` станет невозможен, диагностика по давности сломается | Чтение `00-etcd-contract.md` §1 («обычный ключ без lease») и `12-worker-coordination.md` §1 |

## План отката

Канон этапа 1 — документация, миграций, данных и docker-объектов не создаёт; откат выполняется до старта зависимых этапов 2–7 (смена общего контракта останавливает параллель).

1. По задачам, не закоммиченным: для каждого изменённого файла — `git checkout -- <файл>`; для каждого нового файла — `rm <файл>`; список взять из «Карты файлов» по имени задачи.
2. По закоммиченным задачам: откатить коммиты этапа в обратном порядке `git revert --no-commit <sha>` (от Task 7 к Task 1), не затрагивая коммиты вне `arch/etcdnode/**`.
3. После отката повторить проверки 1, 4, 6–9: рабочее дерево в части `arch/etcdnode/**` совпадает с базовым коммитом, `BAD_LINKS=0`, ссылок на `processes/i,j,k` нет.
4. Если зависимые этапы 2–7 уже начаты, откат этапа 1 запрещён до отката их правок: контракт меняется централизованно, затем треки подтягиваются к нему.

## Список коммитов

Коммит 0 фиксирует план до старта задач; далее один коммит на задачу в порядке исполнения. В коммит включаются только файлы соответствующей задачи из «Карты файлов» (файлы ревью не включаются).

| # | Коммит | Файлы |
|---|---|---|
| 0 | `docs(etcdnode): добавить план этапа 1` | `docs/superpowers/2026-12-20-datacluster-s3worker/stage-1/plan.md` |
| 1 | `docs(etcdnode): зафиксировать ключи воркеров и полные таблицы перечислений` | `README.md`, `00-etcd-contract.md`, `processes/enums.md` |
| 2 | `docs(etcdnode): описать ветку «тип + количество», интерфейс и выравнивание воркеров` | `11-workers.md`, `processes/i-worker-reconcile.md` |
| 3 | `docs(etcdnode): описать общую координацию воркеров и статусы по давности` | `12-worker-coordination.md`, `processes/j-worker-coordination.md` |
| 4 | `docs(etcdnode): описать процесс выпуска и выдачи серверных сертов воркеров` | `processes/k-worker-server-cert.md` |
| 5 | `docs(etcdnode): зафиксировать API-операции воркеров, метрики и redaction` | `07-api.md`, `08-operability.md`, `09-api-sections.md` |
| 6 | `docs(etcdnode): сузить e-services и уточнить выпуск клиентских сертов` | `processes/f-api-tls.md`, `processes/e-services.md`, `processes/d-seed-lifecycle.md` |
| 7 | `docs(etcdnode): согласовать модель агента, размещение и etcd-auth` | `01-agent.md`, `04-placement.md`, `10-etcd-auth.md` |

Итого: 8 коммитов (коммит 0 плана + 7 коммитов задач), 17 файлов `arch/etcdnode/**`; `plan.md` закоммичен до старта Tasks 1–7 и исключён из проверки 1.
