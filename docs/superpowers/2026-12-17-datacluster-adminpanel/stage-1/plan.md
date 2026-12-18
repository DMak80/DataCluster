# План этапа 1 — arch-first канон админ-панели и управляемых сервисов

Задача: «DataCluster: админ-панель etcd-контура и управляемые сервисы EtcdNode».
Спека: `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md` (§3–§6, §8).
Ветка/worktree: `feat-datacluster-adminpanel` —
`DataCluster/.worktrees/feat-datacluster-adminpanel`.
Дата: 2026-12-18. Этап 1 — только канон `arch/`; код, тесты, docker и deploy не
меняются.

## 0. Цель, границы, критерий

**Цель этапа.** Описать в `arch/` итоговое состояние контракта, по которому
EtcdNode сопровождает управляемые сервисы (`/settings/services/**`), выпускает
клиентские и перевыпускает серверный серт API, старт-панель передаёт хэш
пароля, ключ CA и HTTPS-серт панели, а админ-панель читает etcd-контур и
мутирует его только через API EtcdNode. Код этапом не трогается.

**Входит:**

- `arch/etcdnode/00-etcd-contract.md` — ветки `/settings/services/**`,
  `/settings/adminpanel/**`, поле `client_ca_key_pem`, ветка
  `/workers/api_tls/clients/<name>`;
- новые `arch/etcdnode/processes/e-services.md`,
  `arch/etcdnode/processes/f-api-tls.md`;
- `arch/etcdnode/processes/d-seed-lifecycle.md` — точечно: поле
  `client_ca_key_pem?` в перечне bootstrap-JSON;
- `arch/etcdnode/01-agent.md`, `arch/etcdnode/07-api.md`,
  `arch/etcdnode/08-operability.md`, `arch/etcdnode/README.md` — место
  функций, читатели/писатели, лидерские группы;
- `arch/startup-panel/README.md`, `01-module.md`, `02-api.md`,
  `03-startup-process.md`, `04-tls-zip.md`, `05-deployment.md`;
- новые `arch/adminpanel/README.md`, `01-architecture.md`,
  `02-etcd-contract.md`, `03-panels.md`;
- `arch/README.md` — состав компонентов.

**Не входит:** `src/**`, `docker/**`, `deploy/**`, тесты; `arch/roadmap/**`;
`arch/etcdnode/02-snapshots.md`, `03-restore.md`, `04-placement.md`,
`05-membership.md`, `06-node-supervision.md`,
`processes/a-membership.md`, `b-node-supervisor.md`,
`c-snapshot-export.md`, `processes/enums.md`;
`docs/superpowers/.../spec.md`, `draft.md`; `pg/**` — только чтение.

**Критерий достижения:** по каждому пункту спеки §3–§6 есть задача плана;
канон не противоречит `arch/etcdnode/00-etcd-contract.md` и
`arch/startup-panel/*`; все ссылки ведут на существующие документы и
иерархичны; в `arch/` нет дублей форматов ключей и исторических пассажей; в
диффе допустимы только `arch/**` (включая `arch/etcdnode/08-operability.md`),
`stage-1/plan.md`, `stage-1/review.md`,
`docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md`,
`docs/superpowers/2026-12-17-datacluster-adminpanel/draft.md` и
`arch/roadmap/infrastructure.md` (t04); иных файлов нет; `git diff --check`
чистый.

## 1. Таблица «пункт спеки → задача плана»

| Пункт спеки | Что именно покрывается | Задача |
|---|---|---|
| §3.1 | ветка `/settings/services/**`: ключи, `count=1`, regex имени, резерв имён, изоляция невалидной декларации, писатель seed, читатель лидер | T1 |
| §3.2 | ветка `/settings/adminpanel/**`: `passwordHash`, `tls/cert`, `tls/key`, писатель seed, читатель панель | T2 |
| §3.3 | декларация `adminpanel` (N, порты 8080/7080, env endpoints, `api-client=true`), N=0 — не пишется | T1 |
| §3.4 | `client_ca_key_pem` в `/workers/api_tls/etcdnode`, инвариант сохранения CA-полей, ограничения чтения панелью | T3 |
| §3.5 | `/workers/api_tls/clients/<name>`: JSON, писатель-лидер, читатели, удаление сервиса не удаляет ключ | T3 |
| §3.6 | существующие ключи: сеть в хэше и сеть сервисов; `/etcd/*` панель только читает, мутация состава — через API агента | T1, T2, T13 |
| §4.1–§4.3 | исполнитель (лидер), вход, состояния `ABSENT/STOPPED/DRIFTED/RUNNING/FAILED`, идемпотентность, ошибки | T4 |
| §4.4 | клиентские серты: состояния ключа и действия, выпуск лидером, нет внешней инициации | T5 |
| §4.5 | серверный серт: сверка и перевыпуск, SAN, сохранение CA-полей, рестарт узлов | T5 |
| §4.6 | seed-записи: декларация сервиса, хэш, HTTPS-серт панели, ключ CA | T1, T2, T3 |
| §4.7 | место функций в 01/07/README, процессы e/f | T4, T5, T6 |
| §5.1 | поле пароля, хэш `$sha256$`, ZIP, отсутствие пароля в логах | T7, T9 |
| §5.2 | ключ CA, самоподписанный серт панели, хост из docker-подключения, O=имя сети | T9 |
| §5.3 | env seed: `ETCDNODE_API_TLS_CLIENT_CA_KEY`, `ETCDNODE_ADMINPANEL__*` | T7, T8, T9 |
| §5.4 | 12 шагов, `panel-ready`, образ `datacluster/adminpanel:dev` в `docker-check` | T7, T8, T10 |
| §5.5 | здоровье контура с docker-health панели, ремонт при живых узлах | T8 |
| §5.6 | зачистка `adminpanel` при ошибке | T7, T8 |
| §5.7 | ZIP: `password`, `tls/ca.key`, 6 файлов `tls/*`, импорт fail-fast | T9 |
| §5.8 | правки канона старт-панели | T7–T10 |
| §6.1 | состав/переименование/trim до etcd-контура | T11–T14 |
| §6.2 | страницы Обзор/etcd/Воркеры/Алерты, вырезание не-etcd доменов | T14 |
| §6.3 | читаемые ключи etcd, снапшот, poll, сбои | T13 |
| §6.4 | auth только пароль, cookie, fail-closed | T12 |
| §6.5 | HTTPS 7080/8080, серт из etcd, healthcheck | T12 |
| §6.6 | mTLS сертом из etcd, `/etcd/api/*`, health-поллер | T12, T13 |
| §6.7 | мутации N/restart, effective-config, проверка сертов read-only | T13, T14 |
| §6.8 | сборка/образ `datacluster/adminpanel:dev` | T12 |
| §6.9 | новый канон `arch/adminpanel/**` с trim до etcd-контура | T11–T14 |
| §8, этап 1 | arch-first, код не тронут, ссылки иерархичны, канон непротиворечив | T15, T16 |

## 2. Задачи

### T1. Контракт `/settings/services/**`

**Цель.** Зафиксировать общую декларацию управляемых контейнеров-сервисов,
её bootstrap-писателя и единственного читателя.

**Файлы.** `arch/etcdnode/00-etcd-contract.md` (единственный).

**Что сделать.**

- Добавить новый раздел `## 6. Ветка /settings/services/** — декларация
  управляемых сервисов` после §5. Нумерацию §5 не менять: на неё ссылаются
  другие документы.
- В вводной части §5 уточнить область: таблица §5 — конфигурация агента;
  ветки §6 (сервисы) и §7 (админ-панель) — отдельные разделы, к
  env-фоллбеку агента не относятся.
- В §6 — таблица «Ключ | Формат / дефолт | Назначение» со строками:
  - `image` — строка, обязателен;
  - `count` — целое, дефолт 1; сейчас допустимо только 1;
  - `ports/<i>/container` — целое 1..65535;
  - `ports/<i>/host` — целое 1..65535; bind `0.0.0.0`;
  - `env/<KEY>` — строка; массивы — `KEY__0`, `KEY__1`, …;
  - `api-client` — `true|false`, дефолт `false`; сервису нужен клиентский
    серт API агентов.
- Зафиксировать правила имён и деклараций: `<name>` —
  `^[a-z0-9][a-z0-9-]{0,62}$`; зарезервированы `etcd-seed`, `etcd-node-*`,
  `startup-panel`, `datacluster-startup-panel`; декларация с
  зарезервированным именем не применяется (лог), остальные сервисы
  обрабатываются; невалидный параметр делает невалидной только свою
  декларацию; удаление декларации не удаляет контейнер; сеть — общая
  `/settings/docker/network`; тома не поддерживаются.
- Зафиксировать писателя и читателя: писатель — seed на bootstrap (txn
  «ключа нет», как весь `/settings/**`; существующие ключи не
  перезаписываются); читатель — лидер EtcdNode; панель читает только
  `api-client` и имена для проверки сертов (read-only).
- Добавить подраздел `### 6.1. Декларация adminpanel (seed)` с точными
  значениями: `image=datacluster/adminpanel:dev`, `count=1`,
  `ports/0/container=8080`, `ports/0/host=7080`, `api-client=true`,
  `env/ADMINPANEL_ETCD__ENDPOINTS__0..N-1=http://etcd-node-<k>:2379`
  (k=1..N). При N=0 декларация не пишется, причина — в лог seed.
- В §2 «Инварианты записи» добавить пункт: декларации сервисов пишет только
  seed на bootstrap; лидер их только читает; правка деклараций из UI в этот
  контракт не входит.
- Ссылка на процесс: `processes/e-services.md` (непосредственный дочерний
  документ).

**Проверка.**

- `grep -n '/settings/services' arch/etcdnode/00-etcd-contract.md` — все
  ключи спеки §3.1 присутствуют, формат описан только в §6.
- `grep -n 'etcd-seed\|etcd-node-\*\|startup-panel\|datacluster-startup-panel'
  arch/etcdnode/00-etcd-contract.md` — перечислены все четыре резерва.
- `grep -n 'count' arch/etcdnode/00-etcd-contract.md` — дефолт 1 и явное
  «только 1».
- В §6 нет утвердительного «том» (только «тома не поддерживаются»).

### T2. Контракт `/settings/adminpanel/**`

**Цель.** Зафиксировать хранение хэша пароля и HTTPS-материала панели.

**Файлы.** `arch/etcdnode/00-etcd-contract.md`.

**Что сделать.**

- Добавить новый раздел `## 7. Ветка /settings/adminpanel/** — настройки
  админ-панели` после §6.
- Таблица «Ключ | Формат | Пишет | Читает»:
  - `auth/passwordHash` — `$sha256$<hex>`, где hex = SHA-256(UTF8(пароль +
    имя сети из `/settings/docker/network`)); пишет seed (bootstrap),
    читает панель;
  - `tls/cert` — PEM самоподписанного серта панели; пишет seed, читает
    панель;
  - `tls/key` — PEM ключа (PKCS#8); пишет seed, читает панель.
- Инварианты: только отсутствующие ключи; открытый пароль в etcd не
  хранится; хэш битый/отсутствует или нет имени сети — вход панели
  fail-closed; панель эти ключи не пишет.
- Ссылки: генерация серта и ZIP — `../startup-panel/04-tls-zip.md`; имя сети
  — §5 того же файла. Формулу хэша не повторять в других документах —
  ссылаться на §7.

**Проверка.**

- `grep -n 'passwordHash\|sha256\|tls/cert\|tls/key'
  arch/etcdnode/00-etcd-contract.md` — ровно один блок с формулой.
- `grep -n 'adminpanel/password' arch/etcdnode/00-etcd-contract.md` — нет
  ключа с открытым паролем.
- `grep -ni 'открытый пароль' arch/etcdnode/00-etcd-contract.md` — только
  отрицание «в etcd не хранится».
- В §7 нет записи «панель пишет» для этих ключей.

### T3. Расширение `/workers/api_tls/etcdnode` и ветка клиентов

**Цель.** Зафиксировать CA-ключ, инвариант сохранения CA-полей и клиентские
серты сервисов.

**Файлы.** `arch/etcdnode/00-etcd-contract.md`.

**Что сделать.**

- В таблице §1 изменить строку `/workers/api_tls/etcdnode`: JSON
  `{"cert_pem":"<PEM>","key_pem":"<PEM>","client_ca_pem"?:"<PEM>",
  "client_ca_key_pem"?:"<PEM>","updated_unix":<unix>,
  "updated_by":"<username|etcdnode>"}`;
  писатель — seed (bootstrap) и лидер EtcdNode (перевыпуск серверного
  серта); читатели — каждый агент; панель читает только метаданные серта и
  `client_ca_pem`; закрытые ключи серверного серта (`key_pem`,
  `client_ca_key_pem`) панель не читает и не отдаёт. Свой клиентский серт
  и его `key_pem` панель читает из
  `/workers/api_tls/clients/adminpanel` (исключение для mTLS).
- В таблицу §1 добавить строку `/workers/api_tls/clients/<name>`: JSON
  `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<unix>,
  "updated_by":"etcdnode"}`; пишет только лидер EtcdNode; читает сам сервис
  (свой `cert_pem`+`key_pem`) и панель (свой
  `/workers/api_tls/clients/adminpanel` — `cert_pem`+`key_pem`; чужие
  клиенты — только `cert_pem` для проверки); удаление сервиса из
  декларации ключ не удаляет.
- Переписать абзац под таблицей §1 о писателях/читателях: панель НЕ пишет
  `/workers/api_tls/**`; серверный серт пишут seed и лидер; клиентские —
  только лидер.
- Уточнить `updated_by`: seed на bootstrap — существующее bootstrap-значение
  (`username`); лидер при перевыпуске — `"etcdnode"` (и серверный, и
  клиентские серты).
- В §1 добавить подраздел «Параметры выпуска сертов API»: серверный серт —
  CN `etcdnode`, EKU `serverAuth`, 3650 дней, канонический SAN-набор
  (`etcdnode`, `etcd-seed`, `etcd-node-1..7`, `localhost`,
  `host.docker.internal`, `127.0.0.1`); клиентские — CN `<name>`, EKU
  `clientAuth`, 3650 дней.
- В §2 добавить инварианты:
  - писатель, заменяющий `cert_pem`/`key_pem` серверного серта, СОХРАНЯЕТ
    `client_ca_pem` и `client_ca_key_pem`;
  - `client_ca_key_pem` опционален: ключ без поля валиден, но выпуск
    клиентских/серверного сертов без него невозможен (лог, повтор);
  - клиентские серты пишет только лидер, идемпотентно, без внешней
    инициации;
  - потеря лидерства прерывает ВСЕ лидерские функции (состав/надзор,
    сопровождение сервисов, сверка/выпуск сертов, слепки/обслуживание).
- В §2 пункт «Единый лидер»: заменить «обе лидерские функции
  (состав/надзор и слепки/обслуживание)» на полный перечень четырёх
  функций (состав/надзор, сопровождение сервисов, серты API,
  слепки/обслуживание).
- Ссылки: `processes/f-api-tls.md` — состояния и выпуск;
  `processes/e-services.md` — когда нужен клиентский серт.
- Согласование: `08-operability.md` §1 переписывается по T6 (две группы
  функций; `ReconcileLoop` включает e-services/f-api-tls); отдельного
  клейма/цикла нет (см. §9).

**Проверка.**

- `grep -n 'client_ca_key_pem\|СОХРАНЯЕТ\|clients/<name>'
  arch/etcdnode/00-etcd-contract.md` — поле, инвариант и ветка есть.
- `grep -n 'key_pem' arch/etcdnode/00-etcd-contract.md` — есть запрет
  серверного `key_pem` и исключение для `clients/adminpanel`.
- `grep -n 'clients/adminpanel' arch/etcdnode/00-etcd-contract.md` — есть
  исключение для собственного `cert_pem`+`key_pem` панели.
- `grep -ni 'удаление.*ключ' arch/etcdnode/00-etcd-contract.md` —
  зафиксировано, что удаление декларации не удаляет ключ.

### T4. Новый процесс `processes/e-services.md`

**Цель.** Описать сопровождение управляемых сервисов всеми состояниями и
переходами.

**Файлы.** `arch/etcdnode/processes/e-services.md` (новый).

**Что сделать.**

- Заголовок и шапка уровня 4: родитель — `../00-etcd-contract.md`
  (контракт), модель агента — `../01-agent.md`, docker-транспорт —
  `../04-placement.md` §1, серты — `f-api-tls.md`.
- Разделы:
  1. Исполнитель и вход: только лидер (`/etcd/leader`) на каждом тике
     `scanIntervalSec`; читает `/settings/services/**` и `/settings/docker/**`;
     новых клеймов и ключей не вводит.
  2. Валидация декларации: regex имени, резерв имён, `count=1`, образ,
     порты 1..65535, env; невалидная декларация — лог и пропуск только её.
  3. Спецификация контейнера: имя `<name>`, hostname и network-alias
     `<name>`, сеть `/settings/docker/network`, образ, порты (bind
     `0.0.0.0`), env из декларации, restart `unless-stopped`, без томов;
     контейнер создаётся docker-транспортом из `/settings/docker/hosts/0`
     (Plain); агент трогает только контейнеры объявленных имён.
  4. Таблица состояний `ABSENT`, `STOPPED`, `DRIFTED`, `RUNNING`, `FAILED`
     с колонками «Условие | Действие | Переход»; для `ABSENT` — попытка
     выпуска клиентского серта (если `api-client=true`), затем create →
     start; отказ выпуска серта не блокирует create/start (спека §4.4);
     ошибка операции контейнера — `FAILED`.
  5. Дрифт: сравнение image ID (`/images/<name>/json` против
     `inspect.Image`), env, портов; при расхождении — remove force → create
     → start.
  6. Идемпотентность и takeover: сверка факта, create 409 = успех, start
     уже Running = успех, remove 404 = успех; смена лидера посреди операции
     безопасна.
  7. Ошибки и наблюдаемость: лог «сервис, операция, причина», повтор на
     следующем тике; счётчик отказов — по общим правилам метрик агента
     (`08-operability.md` §4), новых доменных серий сверх общего паттерна
     не вводится.
  8. Удаление декларации: контейнер остаётся; деструктивных действий без
     явной команды нет.
- Явно указать, что сервис получает клиентский серт ИЗ etcd, env для серта
  не используется; контейнер создаётся независимо от наличия серта.

**Проверка.**

- В файле ровно пять состояний и у каждого есть условие, действие и
  переход.
- `grep -ni 'том' arch/etcdnode/processes/e-services.md` — только
  отрицания («без томов», «тома не поддерживаются»).
- `grep -ni 'env.*серт\|серт.*env' arch/etcdnode/processes/e-services.md` —
  есть явное отрицание env для серта.

### T5. Новый процесс `processes/f-api-tls.md`

**Цель.** Описать сверку/перевыпуск серверного серта и выпуск клиентских
сертов без внешней инициации.

**Файлы.** `arch/etcdnode/processes/f-api-tls.md` (новый).

**Что сделать.**

- Заголовок и шапка уровня 4: родитель — `../01-agent.md` (модель
  агента); контракт — `../00-etcd-contract.md` §1, §2, §6; API —
  `../07-api.md`.
- Разделы:
  1. Исполнитель: только лидер на каждом тике `scanIntervalSec`; читает
     `/workers/api_tls/etcdnode`, `/settings/services/**` и
     `/workers/api_tls/clients/<name>`; пишет только `/workers/api_tls/**`;
     внешней инициации (API, кнопок, оператора) нет.
  2. Серверный серт: таблица состояний «ключа нет / не парсится / истёк /
     неверный EKU или подпись / SAN не покрывает канонический набор /
     валиден» → действие → переход. Перевыпуск: параметры и формат —
     по `../00-etcd-contract.md` §1; подпись `client_ca_key_pem`, запись
     JSON с сохранением `client_ca_pem` и `client_ca_key_pem`,
     `updated_by:"etcdnode"`.
  3. SAN: канонический набор — по `../00-etcd-contract.md` §1, в процессе
     не переписывать; здесь — только проверка покрытия и добавление
     фактических DNS-имён членов из member list; дубликаты убираются.
  4. Клиентские серты: таблица состояний «отсутствует / не парсится /
     истёк / EKU не `clientAuth` / не сходится с `client_ca_pem` /
     валиден» → действие → переход; формат — по
     `../00-etcd-contract.md` §1; выпуск CN `<name>`, подпись
     `client_ca_key_pem`, JSON `updated_by:"etcdnode"`.
  5. Нет `client_ca_key_pem`: лог «выпуск невозможен», запись не
     выполняется, повтор на следующем тике; контейнер сервиса при этом
     создаётся (ссылка на `e-services.md`).
  6. После перевыпуска серверного серта: лог «требуется перезапуск
     узлов»; автоматического рестарта нет; рестарт — штатная операция
     панели.
  7. Идемпотентность и takeover: решения по факту ключа, повтор тика;
     потеря лидерства прерывает процесс.
- Параметры ключа — по `../00-etcd-contract.md` §1; не выдумывать новых
  численных бюджетов.

**Проверка.**

- В файле есть обе таблицы состояний (серверный и клиентский серт) и
  состояние «нет ключа CA».
- `grep -ni 'Сгенерировать\|Загрузить\|Убрать\|generate\|upload\|delete'
  arch/etcdnode/processes/f-api-tls.md` — пусто (внешней инициации нет).
- `grep -n 'client_ca_pem\|client_ca_key_pem\|updated_by'
  arch/etcdnode/processes/f-api-tls.md` — инвариант сохранения есть.

### T6. EtcdNode: место функций, читатели и писатели

**Цель.** Встроить сопровождение сервисов и серты API в модель агента, API и
карту обязанностей EtcdNode; убрать писательство сертов панелью.

**Файлы.** `arch/etcdnode/01-agent.md`, `arch/etcdnode/07-api.md`,
`arch/etcdnode/README.md`, `arch/etcdnode/08-operability.md`.

**Что сделать.**

- `01-agent.md`:
  - в шапку (список процессов) добавить `processes/e-services.md` и
    `processes/f-api-tls.md`;
  - в §2 «API, порты, адресация» добавить: клиентские серты сервисов агент
    не читает; агент доверяет `client_ca_pem` серверного ключа, а свой
    клиентский серт получает сам сервис из etcd;
  - в §3 «Конфигурация» зафиксировать: `/settings/services/**` и
    `/settings/adminpanel/**` — не конфигурация агента и в `GET /api/config`
    не входят; декларации сервисов читает лидер;
  - в §4 «Жизненный цикл агента» переписать «Лидер исполняет обе функции»:
    под единым клеймом `/etcd/leader` лидер исполняет состав/надзор,
    сопровождение сервисов (`e-services`), сверку/выпуск сертов
    (`f-api-tls`) и DR-слепки/обслуживание; отдельных клеймов нет;
    потеря лидерства прерывает все функции.
- `07-api.md`:
  - в §3 «Серверный серт и дискавери» заменить писателя: серверный серт
    пишут seed (bootstrap) и лидер EtcdNode (перевыпуск), панель — только
    читает; панель читает метаданные и `client_ca_pem` серверного ключа, но
    не его `key_pem` и не `client_ca_key_pem`; свой клиентский серт и
    `key_pem` панель читает из `/workers/api_tls/clients/adminpanel`;
  - добавить абзац о `/workers/api_tls/clients/<name>`: пишет только лидер,
    читают сервис и панель; внешней инициации выпуска нет;
  - в §4 «Потребители» зафиксировать: панель — клиент только мутаций
    состава и restart; серты не генерирует, не загружает и не удаляет;
  - в §2 «Эндпоинты» не добавлять новых эндпоинтов; `GET /api/config`
    остаётся конфигурацией агента без групп сервисов/панели.
- `README.md`:
  - в §2 «Обязанности и границы» убрать исключение «серверный серт пишет
    панель»: `/workers/api_tls/**` пишут seed (bootstrap) и лидер EtcdNode;
    панель не пишет;
  - в §3 «Функции» добавить строки «Сопровождение управляемых сервисов»
    (ссылка на `00-etcd-contract.md` §6 / `01-agent.md`) и «Серты API:
    сверка и выпуск» (ссылка на `00-etcd-contract.md` §1 / `01-agent.md`);
    на процессы уровня 4 из README напрямую не ссылаться;
  - в §4 «Взаимодействие» добавить: EtcdNode → docker создаёт контейнеры
    объявленных сервисов; панель читает `/workers/api_tls/**` только для
    проверки и своего mTLS;
  - в §5 «Свойства» зафиксировать: все лидерские функции — под одним
    клеймом; операции сервисов идемпотентны по факту.
- `08-operability.md` §1:
  - заменить ВСЕ три фразы: «Под единым лидер-клеймом работают две
    функции» → «Под единым лидер-клеймом работают две группы функций»;
    «Обе лидерские функции (`ReconcileLoop`, `SnapshotLoop`)
    прерываются…» → «Обе группы функций (`ReconcileLoop`, `SnapshotLoop`)
    прерываются…»; «DR-слепки и обслуживание контура — вторая функция
    того же лидера» → «…вторая группа функций того же лидера»;
  - общая рамка: `ReconcileLoop` — состав/надзор + сопровождение сервисов
    (`e-services`) + серты API (`f-api-tls`); `SnapshotLoop` —
    слепки/обслуживание;
  - в таблице §1 в строке `ReconcileLoop` добавить шаги сопровождения
    сервисов и сертов API. Других правок в 08 нет.

**Проверка.**

- `grep -Rni 'пишет панель' arch/etcdnode` — пусто (выполняется после
  T6).
- `grep -Rni 'обе лидерские функции' arch/etcdnode/00-etcd-contract.md
  arch/etcdnode/01-agent.md arch/etcdnode/07-api.md
  arch/etcdnode/README.md` — пусто.
- `grep -Rni 'обе лидерские функции\|вторая функция того же лидера\|
  две функции' arch/etcdnode/08-operability.md` — пусто.
- `grep -ni 'две группы функций' arch/etcdnode/08-operability.md` — новая
  формулировка есть; в строке `ReconcileLoop` таблицы §1 добавлены
  `e-services` и `f-api-tls`.
- `grep -Rni 'e-services\|f-api-tls' arch/etcdnode/01-agent.md
  arch/etcdnode/README.md` — процессы упомянуты, прямых ссылок README на
  уровень 4 нет.
- `grep -n 'GET /api/config' arch/etcdnode/07-api.md` — группы сервисов и
  панели не добавлены.

### T7. StartupPanel: API, модуль, README

**Цель.** Зафиксировать поле пароля, 12 шагов, проверку обоих образов и
границы модуля старт-панели.

**Файлы.** `arch/startup-panel/02-api.md`,
`arch/startup-panel/01-module.md`, `arch/startup-panel/README.md`.

**Что сделать.**

- `02-api.md`:
  - в §2 добавить поле `password` в `StartupParameters` (`GET/PUT
    /api/startup`): ввод без эха, хранение только в памяти; `PUT` не
    требует непустой пароль; при старте нового контура пустой пароль
    делает шаг `tls-settings` неуспешным (см. T8), при «уже запущено» не
    используется и не валидируется; пароль не попадает в `detail` шагов и
    логи;
  - в §2 `GET /api/images` и `POST /api/check` — оба образа:
    `datacluster/etcdnode:dev` и `datacluster/adminpanel:dev`; в §2.2
    пример ответа дополнить вторым образом;
  - в §3 `GET /api/state` — ровно 12 шагов; пример и перечень шагов
    согласовать с T8;
  - в §4 static UI — поле пароля, таблица 12 шагов, секция «Образы» с
    двумя образами, сообщение ремонта панели из `detail` шага
    `already-running`.
- `01-module.md`:
  - в §1 «Состав» добавить в Core: расчёт хэша пароля, закрытый ключ CA,
    самоподписанный серт панели; в `wwwroot` — поле пароля и 12 шагов;
  - в §3 «Доступ к docker» добавить операции с контейнером `adminpanel`
    (inspect/start/create/health) через тот же фасад; семантика 404/409/304
    остаётся в `Shared.Docker`;
  - в §4 «Инварианты» добавить `adminpanel` в own-only префиксы зачистки;
    зафиксировать, что пароль, ключ CA и ключ панели не пишутся в логи;
    здоровье панели — только docker-факт (health), без обращения в сеть ДЦ.
- `README.md`:
  - в §2 «Обязанности» добавить пароль, ключ CA, HTTPS-серт панели,
    проверку образа `datacluster/adminpanel:dev`, учёт панели в здоровье
    контура, ремонт панели и её зачистку;
  - в §3 «Функции» — 12 шагов; `GET /api/images`/`POST /api/check` — оба
    образа;
  - в §4 «Ограничения» — own-only включает `adminpanel`; панель не ходит в
    сеть ДЦ; пароль и ключи не логируются; 12 шагов вместо перечня прежней
    длины (исторических формулировок не писать).

**Проверка.**

- `grep -Rni 'datacluster/adminpanel:dev' arch/startup-panel` — образ есть
  в 01/02/README.
- `grep -Rni 'password' arch/startup-panel/02-api.md` — поле описано, но
  не выводится в `detail`.

### T8. StartupPanel: процесс старта, здоровье, ремонт, зачистка

**Цель.** Зафиксировать 12 шагов, здоровье контура с docker-health панели,
ремонт панели при живых узлах и зачистку `adminpanel`.

**Файлы.** `arch/startup-panel/03-startup-process.md`.

**Что сделать.**

- В §1 «Состояния прогона» обновить `Completed`: предикат включает
  `adminpanel` Running + docker-health `healthy`; `Failed` — обычная
  штатная зачистка, кроме неудачи ремонта панели (контур не уничтожается).
- В вводной части документа заменить «фиксированный перечень 11 шагов» на
  «12 шагов»; в таблице §1 в строке `Running` заменить «все 11 шагов `Ok`»
  на «все 12 шагов `Ok`».
- В §2 «Состояния шага» в строке `Failed` добавить исключение: неудача
  шага `already-running` (ремонт панели) даёт `Failed` БЕЗ зачистки;
  живой контур не уничтожается.
- В §3 «Фиксированные шаги» сделать ровно 12 шагов в порядке:
  1 `docker-check` (оба образа), 2 `already-running` (три ветви),
  3 `cleanup-repeat`, 4 `network`, 5 `tls-settings`, 6 `seed-create`,
  7 `etcd-init`, 8 `managed-nodes`, 9 `panel-ready`, 10 `seed-exit`,
  11 `seed-remove`, 12 `verify`.
- Заголовок §3 «Фиксированные 11 шагов (порядок канона)» заменить на
  «Фиксированные 12 шагов (порядок канона)».
- Детализировать:
  - `docker-check`: обязательны оба образа; отсутствие любого — `Failed`
    до создания чего-либо;
  - `already-running`: (а) предикат истинен → `Ok` «уже запущено»,
    прогон `Completed`; (б) managed-узлы работают, панели нет / не
    Running / не healthy → ремонт: ensure контейнера `adminpanel` канонической
    спекой (есть — start; нет — create, 409 имени = успех; конкуренция с
    лидером безопасна), ожидание docker-health `healthy` в бюджете
    `nodeBootSec`, опрос `scanIntervalSec`; успех → `Ok` «уже запущено» и
    `Completed`; неудача → `Failed` с причиной и БЕЗ зачистки; (в)
    managed-узлы не работают → `Ok` «не запущен» и обычный прогон;
  - `cleanup-repeat`: own-only зачистка включает контейнер `adminpanel`;
  - `tls-settings`: пароль → хэш по контракту
    `../etcdnode/00-etcd-contract.md` §7; сборка TLS-пакета с ключом CA и
    сертом панели; env seed:
    `ETCDNODE_API_TLS_CLIENT_CA_KEY`,
    `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH`,
    `ETCDNODE_ADMINPANEL__TLS__CERT`, `ETCDNODE_ADMINPANEL__TLS__KEY`;
    пустой пароль при новом контуре — шаг `Failed` с `detail` «пароль
    обязателен»;
  - `panel-ready`: контейнер `adminpanel` Running и его docker-health
    `healthy`; дедлайн `nodeBootSec`, опрос `scanIntervalSec`; в сеть ДЦ
    панель не ходит — только docker-факт;
  - `verify`: сеть существует, ровно N работающих `etcd-node-*`,
    `etcd-seed` отсутствует, `adminpanel` работает и `healthy`.
- В §4 «Зачистка при ошибке» добавить контейнер `adminpanel` (own-only,
  404 = успех); тома и сеть — как раньше. Там же явно оговорить: правило
  «ошибка любого шага → полная own-only зачистка» действует КРОМЕ неудачи
  ремонта панели (шаг `already-running`) — в этом случае зачистки нет.
- В §5 «Стоп» изменений нет; зафиксировать, что self-stop контур и панель
  не трогает.

**Проверка.**

- В таблице §3 ровно 12 строк; `panel-ready` стоит после `managed-nodes`;
  `seed-exit` — 10, `seed-remove` — 11, `verify` — 12.
- `grep -Rni '11 шаг\|11 шагов' arch/startup-panel` — пусто (выполняется
  после T8).
- `grep -n 'panel-ready\|nodeBootSec\|scanIntervalSec'
  arch/startup-panel/03-startup-process.md` — дедлайн и опрос указаны.
- В ветви ремонта явно написано «без зачистки».

### T9. StartupPanel: TLS-пакет и ZIP

**Цель.** Зафиксировать ключ CA, самоподписанный серт панели и новый формат
ZIP.

**Файлы.** `arch/startup-panel/04-tls-zip.md`.

**Что сделать.**

- В §1 «Генерация TLS» добавить в `TlsPackage`: `CaKeyPem`,
  `PanelCertPem`, `PanelKeyPem`; в таблицу сертов — строки:
  - закрытый ключ CA — RSA 4096, пара к CA `datacluster-install-ca`;
  - серт панели — CN = хост, SAN = DNS-имя или IP хоста, Organization =
    имя docker-сети, EKU `serverAuth`, RSA 2048, 3650 дней.
- В строке серверного серта существующее перечисление SAN заменить
  ссылкой на `../etcdnode/00-etcd-contract.md` §1; в 04 оставить только
  параметры генерации (RSA, CA/подпись), без дубля SAN-набора.
- Добавить таблицу хоста для серта панели: `unix` — имя docker-хоста из
  `GET /info` (`Name`); `tcp` — хост из endpoint; `ssh` — хост из endpoint.
  Серт генерируется КАЖДЫМ стартом под текущий хост и в ZIP не входит.
- В §2 «Формат ZIP»:
  - `settings.json` — добавить `password` (открытый текст, рядом с сетью);
  - добавить `tls/ca.key` (PEM закрытого ключа CA);
  - зафиксировать 6 файлов `tls/*`: `ca.pem`, `ca.key`, `server.crt`,
    `server.key`, `client.crt`, `client.key`;
  - импорт требует все 6 файлов; без `ca.key` — fail-fast (выпуск
    клиентских сертов невозможен); битый ZIP/JSON/неполный набор — 400,
    импорт не применяется;
  - `password` восстанавливается импортом как обычное поле формы;
    отсутствие пароля при старте нового контура — шаг `tls-settings`
    неуспешен (ссылка на T8);
  - экспорт — полный архив; если TLS-пакет не готов — только
    `settings.json`.
- Зафиксировать: приватные ключи (CA, серверный, клиентский, панели) и
  пароль в логи панели не пишутся; пароль в ZIP — открытым текстом.

**Проверка.**

- `grep -n 'tls/ca.key\|tls/ca.pem\|tls/server.crt\|tls/server.key\|
  tls/client.crt\|tls/client.key' arch/startup-panel/04-tls-zip.md` — ровно
  6 файлов.
- `grep -n 'Organization\|GET /info\|SAN' arch/startup-panel/04-tls-zip.md`
  — правила хоста и O=имя сети есть.
- В §2 нет утверждения, что серт панели входит в ZIP.

### T10. StartupPanel: развёртывание и образ adminpanel

**Цель.** Включить `datacluster/adminpanel:dev` в поставку и проверки
старт-панели.

**Файлы.** `arch/startup-panel/05-deployment.md`.

**Что сделать.**

- В §3 «Сборка образов — `DataCluster.E2ePrepare`» добавить третий образ
  `datacluster/adminpanel:dev`: SPA собирается и publish выполняется НА
  ХОСТЕ, в образ кладутся ТОЛЬКО артефакты; sdk-стадии и `COPY src/` нет.
- Зафиксировать порядок prepare: etcdnode → startup-panel → adminpanel;
  `[PHASE]`-логи и per-process журналы — общий механизм.
- В заключительном абзаце §3 заменить «образ узла» на оба образа контура:
  наличие `datacluster/etcdnode:dev` и `datacluster/adminpanel:dev`
  видно в секции «Образы»; `POST /api/check` проверяет оба.
- Зафиксировать: `datacluster/adminpanel:dev` — локальный образ, в
  registry не кладётся.

**Проверка.**

- `grep -n 'adminpanel' arch/startup-panel/05-deployment.md` — образ есть
  в §3.
- `grep -ni 'COPY src\|sdk-стад' arch/startup-panel/05-deployment.md` —
  только запрет/отсутствие, не инструкция копировать исходники.

### T11. Новый канон `arch/adminpanel/README.md`

**Цель.** Завести компонент админ-панели в каноне и очертить его границы.

**Файлы.** `arch/adminpanel/README.md` (новый).

**Что сделать.**

- Уровень 2: родитель — `../README.md`; дочерние — `01-architecture.md`,
  `02-etcd-contract.md`, `03-panels.md`; соседние компоненты —
  `../etcdnode/README.md`, `../startup-panel/README.md`.
- Разделы: назначение; состав (таблица трёх дочерних документов);
  границы; ключевые решения.
- Назначение: панель администрирования etcd-контура установки; контейнер
  `adminpanel` — управляемый сервис EtcdNode (декларация
  `/settings/services/adminpanel`), не отдельный compose.
- Границы: только etcd-контур и агенты `etcdnode`; страницы
  Обзор/etcd/Воркеры/Алерты; чтение etcd и мутации только через API
  EtcdNode (`N`, restart); проверка сертов клиентов read-only; вход только
  по паролю; HTTPS 7080 (контейнер 8080); mTLS сертом из etcd.
- Явно вне границ: кластеры данных, шарды, HA, бэкапы, S3, Kafka, Valkey,
  пробы Patroni/SQL; управление `/settings/**` из UI; выпуск/загрузка/
  удаление сертов; локальный dev-стенд (документ `04-local-stand.md` не
  заводится).
- Ключевые решения: единственный источник данных — etcd; снапшот в
  памяти; HTTP JSON gateway `/v3/*`; cookie-сессия; SPA React/Vite;
  образ `datacluster/adminpanel:dev`; пароль хранится только хэшем в
  etcd; серт панели создаёт старт-панель; клиентский серт — EtcdNode.
- Не писать «перенесено из pg», «ранее», «в pg» — только текущее
  состояние.

**Проверка.**

- В README есть ссылки ровно на три дочерних документа и два соседних
  компонента; ссылки на `04-local-stand.md` нет.
- `grep -ni 'pg\b\|перенес\|ранее\|раньше' arch/adminpanel/README.md` —
  пусто.

### T12. Новый канон `arch/adminpanel/01-architecture.md`

**Цель.** Описать слои, снапшот, auth, HTTPS, mTLS и отказы панели.

**Файлы.** `arch/adminpanel/01-architecture.md` (новый).

**Что сделать.**

- Источник — pg `arch/adminpanel/01-architecture.md`; переносить структуру
  разделов, но оставить только etcd-контур: убрать Clusters/HA/Probes/
  Backups/S3 и все pg-домены.
- Разделы:
  1. Слои и потоки: SPA → `DataCluster.AdminPanel.Api` → CQRS queries →
     `SnapshotStore`; `SnapshotRefresher` → etcd `/v3/*`; мутации →
     `WorkerApiGateway` → API EtcdNode по `/etcd/api/*`; API не ходит в
     etcd на каждый запрос.
  2. Проекты: `src/DataCluster.AdminPanel.Api/Core/Etcd`, `frontend/`;
     пробы не входят в компонент (в каноне — без имени pg-проекта);
     зависимости Api → Core/Etcd; Etcd → Core/Shared.Etcd/Shared.Tls.
  3. Снапшот: `EtcdSnapshot` только etcd-домен; полный состав типов и полей
     — в `02-etcd-contract.md` §4, здесь — только поток refresher → store →
     API. `WorkJournalInfo` и `/etcd/work` не входят в панельный контракт
     (ссылка на `../etcdnode/00-etcd-contract.md` §1).
  4. Auth: только пароль; хэш `$sha256$` из
     `/settings/adminpanel/auth/passwordHash` (формат — ссылка на
     `../etcdnode/00-etcd-contract.md` §7); constant-time; отсутствие/
     битый хэш или имя сети — fail-closed; cookie 8 ч, `Secure`,
     HttpOnly, SameSite=Lax; default-deny; fixed-window rate-limit логина:
     5 попыток за 60 c на IP клиента, при превышении — HTTP 429 с
     `Retry-After` = остаток окна (1..60 c), лимит проверяется ДО проверки
     пароля. В тексте канона pg не упоминать; источник значений в плане —
     pg `LoginRateLimiter` (`MaxAttempts=5`, `Window=60 c`).
  5. HTTPS: серт/ключ из `/settings/adminpanel/tls/{cert,key}` при старте
     и по тику; слушает 8080; публикация `0.0.0.0:7080` — EtcdNode по
     декларации; HTTP-режима нет; docker HEALTHCHECK
     `curl -fk https://127.0.0.1:8080/api/healthz`.
  6. mTLS: клиентский серт из `/workers/api_tls/clients/adminpanel` —
     панель читает `cert_pem`+`key_pem`, перечитывает по `updated_unix`;
     доверие `client_ca_pem` из `/workers/api_tls/etcdnode`; URL — живые
     `/etcd/api/*`; нет живых — 503 + `worker-api-unreachable`;
     периодический `/healthz` агентов → `worker-unhealthy`; серверный
     `key_pem`/`client_ca_key_pem` панель не читает.
  7. Отказы: etcd недоступен — снапшот жив, stale-алерт, вход
     fail-closed; нет клиентского серта — read-only etcd, мутации
     недоступны, проверка сертов красная; нет CA-ключа — выпуск
     невозможен (зона EtcdNode), панель показывает красный статус.
  8. Конфигурация: `ADMINPANEL_ETCD__ENDPOINTS__0..N-1`,
     `AdminPanel:Etcd:RefreshIntervalSeconds` (3 c),
     `AdminPanel:Etcd:RequestTimeoutSeconds` (2 c),
     `AdminPanel:Workers:HealthIntervalSec` (15 c),
     `AdminPanel:Auth:SessionHours` (8); пароль/ключи — не в конфиге.
  9. Сборка/образ: `docker/adminpanel/Dockerfile` — SPA (node) + publish
     Api + runtime; `datacluster/adminpanel:dev` локальный, в registry не
     кладётся; для E2E prepare SPA/publish на хосте, в образ — артефакты.

**Проверка.**

- `grep -ni 'Patroni\|Npgsql\|clusters\|/service/\|backup\|S3'
  arch/adminpanel/01-architecture.md` — пусто.
- Формула хэша не дублируется: есть ссылка на 00 §7.
- `grep -n '7080\|8080\|/api/healthz' arch/adminpanel/01-architecture.md` —
  порты и healthcheck указаны.

### T13. Новый канон `arch/adminpanel/02-etcd-contract.md`

**Цель.** Описать читаемые ключи etcd-контура, модель снапшота и мутации
панели без дублей форматов.

**Файлы.** `arch/adminpanel/02-etcd-contract.md` (новый).

**Что сделать.**

- Источник — pg `arch/adminpanel/02-etcd-contract.md`; переносить §1
  (транспорт), §2.3.6 (`/etcd/*`), §2.4 (кластерные метаданные), §2.3.5
  (on-demand API), §3 (модель снапшота), §4 (стратегия poll), §7
  (обработка сбоев), §9.14 (декларация N) — с trim до etcd-домена;
  остальное вырезать.
- Разделы:
  1. Транспорт: HTTP JSON gateway `/v3/*`, base64-ключи, без gRPC.
  2. Читаемые ключи — таблица «Ключ/префикс | В модель | Назначение |
     Канон»: `/etcd/config`, `/etcd/nodes/*/state|placed_on`,
     `/etcd/snapshots`, `/etcd/api/*`, `/workers/api_tls/etcdnode`
     (только метаданные и `client_ca_pem`; серверный `key_pem`/
     `client_ca_key_pem` не читает), `/workers/api_tls/clients/<name>`
     (свой `adminpanel` — `cert_pem`+`key_pem`; чужие — только `cert_pem`
     для проверки), `/settings/services/**`
     (только `api-client` и имена для проверки), `/settings/adminpanel/**`,
     `/settings/docker/network`. Форматы НЕ дублировать — ссылка на
     `../etcdnode/00-etcd-contract.md` §1/§5/§6/§7.
  3. Кластерные метаданные: `/v3/maintenance/status`,
     `/v3/cluster/member/list`, `/v3/maintenance/alarm` → `EtcdStatus`.
  4. Модель — состав полей (trim до etcd-домена):
     - `EtcdStatus`: endpoints, members, leader, alarms, quorum,
       lastRefresh, consecutiveFailures;
     - `EtcdDomainInfo`: config N, managed nodes (state, placedOn),
       snapshots export, API endpoints;
     - `EtcdSnapshotExportInfo`: state, lastUploadedUnix, lastObject,
       lastSha256, sizeBytes, intervalMin, error;
     - `WorkerApiCert`: subject, issuer, SAN, notBefore, notAfter,
       thumbprint, updatedUnix, updatedBy, validity;
     - `WorkerEndpoint`: url, instance, sinceUnix, certThumbprint;
     - `WorkerHealth`: instanceId, healthy, error, checkedUnix;
     - `Alert`: kind, severity, target, message, details, sinceUnix,
       remedy;
     - `EtcdSnapshot`: builtAt, etcdStatus, domain, workerCerts,
       workerEndpoints, workerHealth, alerts.
     `WorkJournalInfo`/`/etcd/work` не входят.
  5. Стратегия poll: refresher каждые `RefreshIntervalSeconds` (3 c),
     атомарная замена снапшота; при недоступности etcd — прежний снапшот +
     stale.
  6. Мутации (панель в etcd не пишет):
     - `PUT /api/etcd/config` панели → `PUT /api/etcd/config` живого
       агента EtcdNode; валидация 0..7 и гвард кворума на агенте, панель
       дублирует для UX; коды 200/400/409/503;
     - `POST /api/workers/etcdnode/{id}/restart` → `POST /api/restart`;
     - `GET /api/workers/etcdnode/effective-config` → `GET /api/config`;
     - проверка сертов read-only — часть `GET /api/workers`, без
       отдельного эндпоинта; выпуска/загрузки/удаления нет.
  7. Обработка сбоев: нет живых `/etcd/api/*` — 503 + critical
     `worker-api-unreachable`; битый JSON — parseError, ключ не трогаем.
- Явно: панель никогда не пишет `/etcd/**` и `/workers/api_tls/**`;
  серверный `key_pem`/`client_ca_key_pem` не читает и не отдаёт; свой
  клиентский `key_pem` читает из `/workers/api_tls/clients/adminpanel` для
  mTLS, но не отдаёт в API/UI/логи; `cert_pem` чужих клиентов читает
  только для проверки.

**Проверка.**

- `grep -ni 'clusters/\|/service/\|pgworker\|kafkaworker\|valkeyworker\|
  s3worker\|Patroni\|Npgsql' arch/adminpanel/02-etcd-contract.md` — пусто.
- `grep -n 'key_pem' arch/adminpanel/02-etcd-contract.md` — есть запрет
  для `/workers/api_tls/etcdnode` и исключение для
  `/workers/api_tls/clients/adminpanel` (`cert_pem`+`key_pem`).
- `grep -n 'client_ca_key_pem' arch/adminpanel/02-etcd-contract.md` — только
  запрет чтения/отдачи.
- В таблице ключей нет колонки с полным JSON-форматом: форматы — по
  ссылке на 00.

### T14. Новый канон `arch/adminpanel/03-panels.md`

**Цель.** Описать страницы, REST API, DTO и алерты панели и убрать
не-etcd домены.

**Файлы.** `arch/adminpanel/03-panels.md` (новый).

**Что сделать.**

- Источник — pg `arch/adminpanel/03-panels.md`; оставить только Login,
  Overview (etcd-only), etcd, Workers (только `etcdnode`), Alerts;
  удалить Clusters/Shard/HA/Backups/S3/Kafka/Valkey/SQL-пробы и их формы.
- §1 «Список эндпоинтов»:
  - `POST /api/auth/login` (тело `{password}`), `POST /api/auth/logout`,
    `GET /api/auth/me`;
  - `GET /api/overview`, `GET /api/etcd`, `GET /api/workers`,
    `GET /api/alerts`;
  - `PUT /api/etcd/config` (прокси `{"nodes":N}`);
  - `POST /api/workers/etcdnode/{id}/restart` (прокси);
  - `GET /api/workers/etcdnode/effective-config` (прокси);
  - `GET /api/healthz` (открыт);
  - проверка сертов — поле `certs` ответа `GET /api/workers`, отдельного
    эндпоинта нет.
- §2 «DTO»: только etcd-поля — `EtcdDomainInfo` (N, managed nodes
  state/placed_on), `EtcdStatus` (endpoints/members/leader/alarms/
  lastRefresh), `EtcdSnapshotExportInfo`, `WorkerApiCert` (метаданные и
  валидность; без PEM), `WorkerEndpoint`, `WorkerHealth`, `Alert`;
  `WorkJournalInfo` не включать.
- §3 «Панели»:
  - Login — только пароль, без имени пользователя;
  - Overview — здоровье etcd, N, leader, снапшоты, алерты, здоровье
    `etcdnode`; без кластеров;
  - etcd — endpoints, member list/leader, managed nodes, снапшоты,
    alarms, форма «Поддерживать N узлов»;
  - Workers — карточки только `etcdnode`: instances/URL/uptime/health,
    метаданные целевого серта, эффективный конфиг read-only, рестарт,
    список проверки сертов (серверный + все `api-client=true`);
    кнопок «Сгенерировать/Загрузить/Убрать сертификат» НЕТ;
  - Alerts — только правила etcd-контура.
- §4 «Алерты» — ровно 9 правил: `etcd-unreachable`, `etcd-no-quorum`,
  `etcd-endpoint-down`, `etcd-alarm`, `snapshot-stale`,
  `etcd-snapshot-export-failed`, `etcd-snapshot-export-stale`,
  `worker-api-unreachable` (target `etcdnode`), `worker-unhealthy`
  (target `etcdnode`); severity и условия — из pg `03-panels.md` §4,
  переносятся только для этих 9 правил; pg-правила других доменов не
  переносятся.
- §5 «UI»: polling 2/5/15/off (default 5 c), auth-guard, 401 → `/login`,
  бейдж stale, сообщение «серты не выпускаются из панели».

**Проверка.**

- В §4 ровно 9 `kind`; лишних pg-правил нет.
- `grep -ni 'Сгенерировать\|Загрузить\|Убрать сертификат'
  arch/adminpanel/03-panels.md` — только явные «кнопок нет».
- `grep -ni 'clusters\|shard\|Patroni\|SQL\|Kafka\|Valkey\|S3'
  arch/adminpanel/03-panels.md` — пусто.

### T15. `arch/README.md` — состав компонентов

**Цель.** Ввести админ-панель в состав системы и уточнить роль старт-панели.

**Файлы.** `arch/README.md`.

**Что сделать.**

- В §1 «Состав» добавить компонент **AdminPanel** — панель
  администрирования etcd-контура: страницы Обзор/etcd/Воркеры/Алерты,
  чтение etcd, мутации только через API EtcdNode (N, restart), проверка
  сертов read-only, HTTPS 7080, mTLS, управляемый сервис EtcdNode; ссылка
  `adminpanel/README.md`.
- В описании **StartupPanel** добавить, что панель также проверяет и
  поднимает управляемую админ-панель (в здоровье контура); детали — по
  ссылке `startup-panel/README.md`, не пересказывать.
- Удалить из `arch/README.md`:22–23 фразу «панель администрирования —
  планируемая» (безусловно; фраза есть в перечне планируемых модулей).
- Ссылки — только на дочерние README уровня 2.

**Проверка.**

- `grep -n 'adminpanel/README.md' arch/README.md` — ссылка есть.
- `grep -ni 'панель администрирования.*планируем\|adminpanel.*планируем'
  arch/README.md` — админ-панель больше не упоминается как планируемая.

### T16. Статические гейты этапа

**Цель.** Проверить, что канон внутренне непротиворечив, ссылки иерархичны,
дублей и исторических пассажей нет, код не тронут.

**Файлы.** Все файлы T1–T15; `stage-1/plan.md` и `stage-1/review.md` —
служебные, вне проверяемого объёма.

**Что сделать.**

1. **Состав диффа.** Гейты выполняются ДО коммитов либо после — сравнением
   с базой ветки: `BASE=$(git merge-base HEAD main)`,
   `git diff --name-only "$BASE"...HEAD` и `git status --short`.
   Допустимы только `arch/README.md`, `arch/etcdnode/00-etcd-contract.md`,
   `arch/etcdnode/01-agent.md`, `arch/etcdnode/07-api.md`,
   `arch/etcdnode/08-operability.md`, `arch/etcdnode/README.md`,
   `arch/etcdnode/processes/e-services.md`,
   `arch/etcdnode/processes/f-api-tls.md`,
   `arch/etcdnode/processes/d-seed-lifecycle.md`,
   `arch/startup-panel/README.md`,
   `arch/startup-panel/01-module.md`, `arch/startup-panel/02-api.md`,
   `arch/startup-panel/03-startup-process.md`,
   `arch/startup-panel/04-tls-zip.md`,
   `arch/startup-panel/05-deployment.md`, `arch/adminpanel/README.md`,
   `arch/adminpanel/01-architecture.md`,
   `arch/adminpanel/02-etcd-contract.md`,
   `arch/adminpanel/03-panels.md`, `stage-1/plan.md` и
   `stage-1/review.md`, а также легальные артефакты ветки до этапа 1:
   `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md`,
   `docs/superpowers/2026-12-17-datacluster-adminpanel/draft.md`,
   `arch/roadmap/infrastructure.md` (t04). Гейт по базе ветки допускает эти
   три файла и нарушением не считает.
2. **Существование ссылок.** Для каждого `arch/**/*.md` проверить, что
   каждая относительная ссылка `](...)` разрешается в существующий файл:

   ```
   find arch -name '*.md' | while IFS= read -r f; do
     grep -oE '\]\([^)#]+' "$f" | sed 's/^](//' | while read -r l; do
       case "$l" in http*) continue;; esac
       (cd "$(dirname "$f")" && [ -e "$l" ]) || echo "MISSING $f -> $l"
     done
   done
   ```

   Ожидание: пусто. Ссылки на `04-local-stand.md` нет.
3. **Иерархия ссылок.** Проверять только ссылки, добавленные/изменённые
   этим этапом. Разрешено: 1 → 2; 2 → 1/2/3, включая существующий образец
   `startup-panel/README.md` → `../etcdnode/00-etcd-contract.md` (2 → 3
   соседнего компонента); 3 → 2/3/4, включая cross-branch 3 → 3
   (`00-etcd-contract.md` → `../startup-panel/04-tls-zip.md`); 4 → 3/4
   (родительский уровень 3 и соседний 4). Запрещены перешагивания 4 → 2 и
   2 → 4. Из `arch/etcdnode/README.md` нет прямых ссылок на `processes/*`;
   из `arch/adminpanel/README.md` дочерние ссылки — только на 01–03;
   родитель `../README.md` и соседние `../etcdnode/README.md`,
   `../startup-panel/README.md` — по матрице §4.
4. **Якоря/разделы.** Проверять только §-ссылки в файлах,
   изменённых/созданных этапом (или только добавленные/изменённые ссылки):
   `grep -RnoE '§[0-9]+(\.[0-9]+)?' <изменённые файлы>`. Для каждой такой
   ссылки `§N` в целевом документе есть заголовок `## N.` или `### N.M.`;
   неизменённые документы вне проверки (например, доэтапная самоссылка
   `arch/etcdnode/02-snapshots.md` → `§3.1` не проверяется). Новые разделы
   00 — §6 и §7, §5 не перенумерован.
5. **Дубли фактов.** Форматы ключей `/settings/services/**`,
   `/settings/adminpanel/**`, `/workers/api_tls/**` описаны только в
   `arch/etcdnode/00-etcd-contract.md`; в `startup-panel/*` и
   `adminpanel/*` — только назначение и ссылка. Определение/формула хэша
   (SHA-256 от конкатенации и формат `$sha256$<hex>`) — только в 00 §7;
   в других документах допустимо упоминание префикса `$sha256$` со ссылкой
   на §7.
6. **Исторические пассажи.** `grep -RniE
   'перенес|из pg|в pg|ранее|раньше|прежде|истори|было 11|стало 12|новое'
   arch/adminpanel arch/startup-panel` — пусто (кроме допустимого
   «прежних доменов» в 00, если встречается).
7. **Код не тронут.** До коммитов `git status --short` не содержит путей
   `src/`, `docker/`, `deploy/`; после —
   `git diff --name-only "$BASE"...HEAD -- src docker deploy` (`BASE` из §1)
   — пусто.
8. **Пробелы/переносы.** До коммитов — `git diff --check`; после —
   `git diff --check "$BASE"...HEAD` (`BASE` из §1) — пусто.
9. **Точные строки.** Проверить наличие: `$sha256$`, `tls/ca.key`,
   `datacluster/adminpanel:dev`, `panel-ready`, `0.0.0.0:7080`,
   `client_ca_key_pem`, `etcd-seed`, `etcd-node-*`, `startup-panel`,
   `datacluster-startup-panel`; отсутствие `11 шагов`,
   `pgworker/etcdnode:dev`, `adminpanel:dev` без `datacluster/`.

**Проверка.** Все команды T16 дают ожидаемый результат; любое расхождение —
точечная правка соответствующей задачи, затем повторный прогон гейта.
Сборка и тесты НЕ запускаются: этап 1 — только канон.

## 3. Порядок работ

1. T1 → T2 → T3: контракт 00 (сначала ключи/ветки, затем инварианты).
2. T4 → T5: процессы e-services и f-api-tls; ссылки на 00 уже существуют.
3. T6: EtcdNode 01/07/README — место функций и читатели/писатели.
4. T7 → T8 → T9 → T10: старт-панель (API → процесс → TLS/ZIP →
   развёртывание); T8 опирается на формулировки T7, T9 — на T8.
5. T11 → T12 → T13 → T14: новый канон adminpanel (README → архитектура →
   контракт etcd → панели).
6. T15: `arch/README.md` — последним, когда все компоненты описаны.
7. T16: статические гейты; при находках — точечная правка своей задачи,
   повторный прогон гейтов.

Каждый шаг заканчивается записью в файл; результат в ответе не держится.

## 4. Матрица ссылок

| Документ | Уровень | Разрешённые цели (кроме самого себя) |
|---|---|---|
| `arch/README.md` | 1 | `etcdnode/README.md`, `startup-panel/README.md`, `adminpanel/README.md` |
| `arch/etcdnode/README.md` | 2 | `00`–`08` (3), без прямых ссылок на `processes/*` (4) |
| `arch/etcdnode/00-etcd-contract.md` | 3 | `README.md` (2), `01`–`08` (3), `../startup-panel/04-tls-zip.md` (3), `processes/e-services.md`, `processes/f-api-tls.md` (4) |
| `arch/etcdnode/01-agent.md` | 3 | `README.md` (2), `00`–`08` (3), `processes/e-services.md`, `processes/f-api-tls.md`, остальные процессы (4) |
| `arch/etcdnode/07-api.md` | 3 | `README.md` (2), `00`, `01` (3), `processes/f-api-tls.md` (4) |
| `arch/etcdnode/processes/e-services.md` | 4 | `../00-etcd-contract.md`, `../01-agent.md`, `../04-placement.md`, `../08-operability.md` (3), `f-api-tls.md` (4) |
| `arch/etcdnode/processes/f-api-tls.md` | 4 | `../00-etcd-contract.md`, `../01-agent.md`, `../07-api.md` (3), `e-services.md` (4) |
| `arch/startup-panel/README.md` | 2 | `../README.md` (1), `../etcdnode/README.md`, `../adminpanel/README.md` (2), `../etcdnode/00-etcd-contract.md`, `../etcdnode/01-agent.md` (3, существующий образец), `01`–`05` (3) |
| `arch/startup-panel/01-module.md` | 3 | `README.md` (2), `02`–`05` (3), `../etcdnode/00-etcd-contract.md` (3) |
| `arch/startup-panel/02-api.md` | 3 | `README.md` (2), `01`, `03`–`05` (3), `../etcdnode/00-etcd-contract.md` (3) |
| `arch/startup-panel/03-startup-process.md` | 3 | `README.md` (2), `01`, `02`, `04`, `05` (3), `../etcdnode/00-etcd-contract.md` (3) |
| `arch/startup-panel/04-tls-zip.md` | 3 | `README.md` (2), `01`–`03`, `05` (3), `../etcdnode/00-etcd-contract.md` (3) |
| `arch/startup-panel/05-deployment.md` | 3 | `README.md` (2), `01`–`04` (3) |
| `arch/adminpanel/README.md` | 2 | `../README.md` (1), `../etcdnode/README.md`, `../startup-panel/README.md` (2), `01`–`03` (3) |
| `arch/adminpanel/01-architecture.md` | 3 | `README.md` (2), `02`, `03` (3), `../etcdnode/00-etcd-contract.md`, `../startup-panel/04-tls-zip.md` (3) |
| `arch/adminpanel/02-etcd-contract.md` | 3 | `README.md` (2), `01`, `03` (3), `../etcdnode/00-etcd-contract.md`, `../etcdnode/07-api.md` (3) |
| `arch/adminpanel/03-panels.md` | 3 | `README.md` (2), `01`, `02` (3), `../etcdnode/07-api.md` (3) |

Правило: факты форматов ключей и формула хэша — только в
`arch/etcdnode/00-etcd-contract.md`; остальные документы дают назначение и
ссылку.

## 5. Гейты проверки

Гейты выполняются после записи всех файлов T1–T15 — ДО коммитов либо по
базе ветки; подробные команды — T16.

| Гейт | Что проверяет | Ожидание |
|---|---|---|
| Состав диффа | нет кода/тестов/docker/deploy; база ветки или состояние до коммитов | `arch/**` + `stage-1/plan.md` + `stage-1/review.md` + `spec.md`/`draft.md`/`arch/roadmap/infrastructure.md` |
| Ссылки | все относительные ссылки разрешаются | `MISSING` пусто |
| Иерархия | добавленные/изменённые ссылки | матрица §4 и T16 §3 соблюдены |
| Якоря | `§N` указывает на существующий раздел | все `§` разрешаются |
| Дубли | формат ключей и хэш — только в 00 | в остальных — ссылки |
| Непротиворечивость | 00 §5 не перенумерован; startup-panel 11→12; 08 §1 — две группы функций; писатель сертов — seed/лидер | расхождений нет |
| Историчность | нет «перенесено/ранее/было 11» | пусто |
| Точные строки | `$sha256$`, `tls/ca.key`, `panel-ready`, `0.0.0.0:7080`, `client_ca_key_pem` | присутствуют |
| Опечатки имён | `datacluster/adminpanel:dev`, `datacluster/etcdnode:dev` | без pg-префиксов |
| `git diff --check` | пробелы/конфликты (до коммитов или по базе) | пусто |

Сборка и тесты в этапе 1 не запускаются: изменяется только документация.

## 6. Риски

| Риск | Последствие | Обнаружение / митигация |
|---|---|---|
| Серт сервиса — из etcd, env не используется (спека §4.1/§4.4); риск — реализация попытается передать серт через env | Канон может закрепить лишний env и сломать mTLS | T4/§9.1: серт читается из `/workers/api_tls/clients/<name>`, env не используется; сверять с решениями спеки №3/№10 |
| `WorkJournalInfo` есть в списке Core §6.2, но `/etcd/work` вне панельного контракта 00 §1 | Панель получит мёртвый DTO или лишний ключ | Канон adminpanel не включает журнал (T12/T13); источник ключей — 00 §1 |
| Дублирование форматов ключей в startup-panel/adminpanel | Расхождение канона при будущих правках | Гейт T16 §5: форматы и хэш — только в 00; остальные — ссылки |
| Неверная иерархия cross-branch ссылок | Ссылка «через уровень» | Матрица §4; проверка T16 §3 |
| Исторические пассажи «перенесено из pg» | Нарушение правил канона | Гейт T16 §6 |
| Пропущен `tls/ca.key` в ZIP | Импорт без CA-ключа молча стартует и не выпускает серты | T9: 6 файлов, fail-fast; гейт по `grep` |
| 11/12 шагов расходятся между 02/03/README | Старт-панель и канон противоречат | T7/T8: 12 шагов, `panel-ready` после `managed-nodes`; T16 §9 |
| Перепутаны имена `datacluster/adminpanel:dev` и `pgworker/etcdnode:dev` | Проверка образа и compose смотрят не туда | T16 §9: точные строки, запрет pg-префиксов |
| Панель читает чужие/серверные ключи | Утечка `key_pem`/`client_ca_key_pem` в API | T3/T12/T13: серверный `key_pem`/`client_ca_key_pem` не читает; свой клиентский `key_pem` читает для mTLS, но не отдаёт; гейт `key_pem` проверяет исключение |
| Ремонт панели запускает зачистку | Живой контур уничтожается при неудаче ремонта | T8: неудача ремонта — `Failed` без зачистки |
| Численные бюджеты «подкручены» | Нарушение правил проекта | Новых бюджетов нет: `nodeBootSec`, `scanIntervalSec` — существующие |

## 7. Объём диффа и коммиты

**Файлы и оценка объёма (строки, ориентир):**

| Файл | Тип | Оценка |
|---|---|---|
| `arch/etcdnode/00-etcd-contract.md` | правка | +110…140 |
| `arch/etcdnode/processes/e-services.md` | новый | 140…180 |
| `arch/etcdnode/processes/f-api-tls.md` | новый | 130…170 |
| `arch/etcdnode/processes/d-seed-lifecycle.md` | правка | +1 |
| `arch/etcdnode/01-agent.md` | правка | +15…20 |
| `arch/etcdnode/07-api.md` | правка | +20…30 |
| `arch/etcdnode/README.md` | правка | +20…30 |
| `arch/etcdnode/08-operability.md` | правка | +5…8 |
| `arch/startup-panel/README.md` | правка | +12…18 |
| `arch/startup-panel/01-module.md` | правка | +10…15 |
| `arch/startup-panel/02-api.md` | правка | +15…20 |
| `arch/startup-panel/03-startup-process.md` | правка | +35…45 |
| `arch/startup-panel/04-tls-zip.md` | правка | +35…45 |
| `arch/startup-panel/05-deployment.md` | правка | +12…18 |
| `arch/adminpanel/README.md` | новый | 70…90 |
| `arch/adminpanel/01-architecture.md` | новый | 160…200 |
| `arch/adminpanel/02-etcd-contract.md` | новый | 160…200 |
| `arch/adminpanel/03-panels.md` | новый | 200…250 |
| `arch/README.md` | правка | +10…15 |

Итого: 19 файлов, оценка объёма — 1 160…1 495 строк; кода нет.

**Предлагаемые коммиты (выполняет лид/исполнитель; автор плана не
коммитит):**

| Коммит | Содержание | Файлы |
|---|---|---|
| C1 | контракт управляемых сервисов, CA-ключ и клиентские серты | 00, `d-seed-lifecycle.md`, `e-services.md`, `f-api-tls.md` |
| C2 | место функций в EtcdNode и читатели/писатели | 01, 07, 08, `etcdnode/README.md` |
| C3 | канон старт-панели: пароль, 12 шагов, CA-ключ, ремонт, образ | `startup-panel/*` (6 файлов) |
| C4 | канон админ-панели и состав компонентов | `adminpanel/*` (4 файла), `arch/README.md` |

C1 создаёт контракт и процессы; C2 ссылается на них; C3 ссылается на
00 §6/§7; C4 ссылается на EtcdNode/StartupPanel. Пуш и мерж — только по
отдельной команде.

## 8. Что НЕ трогать

- `src/**`, `docker/**`, `deploy/**`, `src/tests/**` — этап 1 без кода.
- `arch/roadmap/**` — `t04-adminpanel-settings` уже заведён; новых пунктов
  нет.
- `arch/etcdnode/02-snapshots.md`, `03-restore.md`, `04-placement.md`,
  `05-membership.md`, `06-node-supervision.md` — факты этих документов не
  переписываются.
- `arch/etcdnode/processes/a-membership.md`, `b-node-supervisor.md`,
  `c-snapshot-export.md`, `enums.md` — не правятся; перечни этих
  документов не дублируются в новых файлах.
- `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md` и
  `draft.md` — только чтение.
- `pg/**` — только чтение исходников для trim; в канон не переносится
  ничего pg-специфичного и никаких исторических атрибуций.
- `AGENTS.md` — не трогать никогда.
- Другие worktree и `main`-дерево DataCluster — не трогать.
- Коммиты, пуш и мерж — не выполняются автором плана.

## 9. Решения по неоднозначностям спеки

1. **Серт сервиса — только из etcd.** Спека §4.1/§4.4: клиентский серт
   сервиса в env не передаётся — сервис читает его из
   `/workers/api_tls/clients/<name>`; канон фиксирует это, env серта в
   декларации нет. Ссылка на решения спеки №3/№10.
2. **Журнал работ не входит в панель.** `/etcd/work` — координационный
   ключ вне панельного контракта 00 §1; `WorkJournalInfo` из списка §6.2
   в канон не переносится. Источник ключей — 00 §1.
3. **Пустой пароль.** `PUT /api/startup` принимает пустое поле; при старте
   нового контура шаг `tls-settings` завершается `Failed` с `detail`
   «пароль обязателен»; `POST /api/start` возвращает 202 (прогон принят),
   итог — в `GET /api/state`. При «уже запущено» пароль не используется и
   не валидируется. Это уточняет формулировку спеки «400 на шаге».
4. **`count` только 1.** Значение, отличное от 1, делает декларацию
   невалидной (лог, пропуск); другие сервисы обрабатываются.
5. **`client_ca_key_pem` опционален.** Ключ без поля валиден; без ключа
   CA выпуск сертов невозможен — лог и повтор, контейнер сервиса всё
   равно создаётся.
6. **Серт панели — каждый старт.** Генерируется под текущий хост
   docker-подключения, в ZIP не входит; при переносе на другой хост SAN
   не ломается.
7. **Декларация `adminpanel` при N=0** не пишется; причина — в лог seed;
   e-services нечего обеспечивать.
8. **Новые процессы — внутри существующего лидерского тика.** e-services
   и f-api-tls исполняются под тем же `/etcd/leader` и тем же
   `scanIntervalSec`, без нового клейма и без нового цикла. Поэтому 08
   §1 переписывается по T6: две группы функций, `ReconcileLoop` включает
   e-services/f-api-tls; README/01 фиксируют новые шаги.
9. **`d-seed-lifecycle.md` дополняется точечно.** Перечень полей
   bootstrap-JSON `/workers/api_tls/etcdnode` дополняется полем
   `client_ca_key_pem?`; формат остаётся в 00 §1. Других правок в
   d-seed-lifecycle нет.
10. **SAN серверного серта** = канонический набор + фактические DNS-имена
    членов из member list; дубликаты убираются. Число managed-узлов сверх
    7 покрывается фактическими именами.
11. **`updated_by`:** seed на bootstrap — прежнее bootstrap-значение;
    лидер при перевыпуске — `"etcdnode"` (и для серверного, и для
    клиентских сертов).
12. **Внешней инициации выпуска нет.** Ни панель, ни оператор не
    запрашивают генерацию; панель только читает и проверяет.
13. **Проверка сертов — часть `GET /api/workers`.** Отдельный эндпоинт
    не вводится; ответ содержит список серверного серта и всех
    `api-client=true` с зелёным/красным статусом.

Открытых вопросов, блокирующих план, нет. Спорное место решается по
спеке; если спека не отвечает — вопрос лиду, а не самовольная правка
канона.

## Правки по ревью

| Пункт | Что изменено |
|---|---|
| N1 | строка декларации `adminpanel` переведена на §3.3; добавлена строка §3.6 (сеть в хэше/сети сервисов, `/etcd/*` только чтение, мутация состава — через API агента) |
| N2 | матрица §4: 00 → `../startup-panel/04-tls-zip.md` разрешена; f-api-tls без `../../startup-panel/*` (актуально — 00 §1, см. N9); T16 §3 проверяет только добавленные/изменённые ссылки и явно допускает образец `startup-panel/README.md` → `../etcdnode/00-etcd-contract.md` |
| N3 | родители e-services/f-api-tls — документы уровня 3 (`../00-etcd-contract.md` / `../01-agent.md`); ссылки на `../README.md` из процессов убраны |
| N4 | `stage-1/review.md` добавлен в допустимые файлы T16 §1; критерий §0 расширен до `arch/**` + `plan.md` + `review.md` |
| N5 | rate-limit конкретизирован: 5 попыток за 60 c на IP клиента, HTTP 429 + `Retry-After` 1..60 c, до проверки пароля; pg упомянут только как источник значений в плане |
| N6 | T8 дополнен: вводная `03-startup-process.md` и строка `Running` таблицы §1 переводятся с 11 на 12 шагов |
| N7 | T16 §5 уточняет: формула/определение хэша — только в 00 §7; упоминание префикса `$sha256$` со ссылкой на §7 в других документах допустимо |
| N8 | T15 содержит безусловное удаление «панель администрирования — планируемая» из `arch/README.md`:22–23 |
| N9 | в T3 добавлен подраздел 00 §1 «Параметры выпуска сертов API» (CN/EKU/срок/SAN); T5 переведён на 00 §1; T9 заменяет SAN-перечень ссылкой на 00 §1 |
| N10 | T8 предписывает исключение в §2 и §4 `03-startup-process.md`: неудача ремонта панели (`already-running`) не влечёт зачистку |
| N11 | T13 дополнен источниками pg §3/§4/§7; в §4 нового документа предписан состав полей перенесённых типов |
| N12 | матрица §4: e-services → `../08-operability.md` (3) |
| N13 | глобальная проверка T3 перенесена в T6, проверка T7 «11 шаг» — в T8 |
| N14 | T8 правит заголовок §3 «Фиксированные 11 шагов» → «12 шагов» |
| N15 | T3 заменяет в 00 §2 «обе лидерские функции» полным перечнем четырёх; T6 проверяет 00 |
| N16 | T8: ветви already-running переформулированы по спеке: (б) managed-узлы работают, (в) managed-узлы не работают |
| N17 | T4 §3 дополнен созданием контейнера из `/settings/docker/hosts/0` (Plain) |
| N18 | T16 фиксирует базу гейтов: до коммитов или `git diff "$BASE"...HEAD` + `git status --short` |
| N19 | сводная таблица §5: «Состав диффа» включает `stage-1/review.md` |
| N20 | риск-строка и §9.1 переформулированы под текущую спеку §4.1/§4.4 (серт из etcd, env не используется); ссылка на решения №3/№10 |
| 08 §1 | T6 включает `08-operability.md`: две группы функций, `ReconcileLoop` + e-services/f-api-tls; §7/§8/T16/§0 обновлены, риск-строка удалена |
| N21 | T16 §1, §0 и §5 допускают по базе ветки `spec.md`, `draft.md`, `arch/roadmap/infrastructure.md` (t04) как легальные артефакты задачи |
| N22 | T6 перечисляет все три фразы 08 §1 и заменяет их на две группы функций; «Больше в 08 не менять» заменено на «Других правок в 08 нет» |
| N23 | итог §7 пересчитан по таблице: 1 159…1 494 строки |
| N24 | T16 §3: adminpanel/README ссылается на родителя и соседей по матрице §4, дочерние — только 01–03 |
| N25 | запрет `key_pem`/`client_ca_key_pem` сужен до серверного `/workers/api_tls/etcdnode`; T3/T6/T12/T13 и проверки фиксируют чтение своего `cert_pem`+`key_pem` из `/workers/api_tls/clients/adminpanel` |
| Код-ревью N7 | `d-seed-lifecycle.md` §0 дополняется полем `client_ca_key_pem?`; обновлены §0/§7/§8/T16/§9.9, риск-строка снята |
| Код-ревью N10 | T16 §4 проверяет §-ссылки только в изменённых/созданных этапом файлах; неизменённые документы вне проверки |

N1–N25, код-ревью N7/N10 и согласованность 08 §1 закрыты; новых требований
вне спеки не добавлено.
