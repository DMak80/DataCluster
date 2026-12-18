# План этапа 1 — канон `arch/` и код EtcdNode

Задача: «DataCluster: панель старта и etcd как источник конфигурации».
Спека: `docs/superpowers/2026-12-17-datacluster-startup/spec.md` (разделы 3–5, 9).
Ветка/worktree: `feat-datacluster-startup` — `DataCluster/.worktrees/feat-datacluster-startup`.
Дата: 2026-12-17.

## 0. Цель, границы, критерий

**Цель этапа.** Перевести конфигурацию etcdNode в etcd как единую точку правды:
канон `arch/etcdnode` описывает ветку `/settings/**`, `client_ca_pem` в
`/workers/api_tls/etcdnode`, seed как bootstrap-писателя, минимальный env и
live-применение настроек; код `DataCluster.EtcdNode.App/Core` зеркалит канон;
тесты покрывают новые решения. Спека §4 → §5, arch строго ДО кода.

**Границы этапа (входит):**

- `arch/etcdnode/**` (00, 01, 02, 04, 05, 06, 07, 08, `processes/*`), новый
  `arch/startup-panel/README.md` (заготовка компонента), `arch/README.md`;
- код `src/DataCluster.EtcdNode.App`, `src/DataCluster.EtcdNode.Core`,
  модель/парсер/писатель настроек, загрузка из etcd, поллинг
  и live-применение, bootstrap seed'а, минимальный env, API TLS с `client_ca`;
- правки `src/DataCluster.Shared.Core` — ТОЛЬКО по явному перечню:
  `Hosting/LoopWatchdog.cs` и `Hosting/LoopWatchdogServiceCollectionExtensions.cs`
  (live-опции watchdog из снапшота настроек, шаг B3). Иные правки
  `Shared.*` запрещены; если при реализации понадобится ещё — вопрос лиду,
  не самодеятельность;
- тесты `src/tests/DataCluster.EtcdNode.UnitTests`,
  `src/tests/DataCluster.EtcdNode.IntegrationTests` (+ правки Fakes).

**Не входит (не трогать в этом этапе):** модуль `DataCluster.StartupPanel.*`,
`docker/startup-panel/Dockerfile`, `deploy/startup-panel/**`, приёмочный
прогон (этапы 2–3); `pg/src/StartupPanel.*` — ТОЛЬКО чтение;
`arch/roadmap/**` (нужные пункты уже есть); `arch/etcdnode/03-restore.md`
(спекой не задан). Изменять численные бюджеты/таймауты тестов запрещено.

**Критерий достижения:** канон согласован сам с собой (ни один шаг этапа не
противоречит `arch/`); Release-сборка решения зелёная; юнит-серии EtcdNode
и Shared зелёные; `DataCluster.E2ePrepare` зелёный; интеграционная серия
EtcdNode зелёная с Skip=0; docker после серий чист (own-only, проверка
чистоты); все логи прогонов в файлах `/tmp/datacluster-stage1-*.log`.

---

## 1. Таблица «спека → шаг»

| Пункт спеки | Что делаем | Шаг плана |
|---|---|---|
| §4, 00-etcd-contract | контракт `/settings/**` (ключи/форматы/писатель/читатели/инварианты), `client_ca_pem` в `/workers/api_tls/etcdnode`, seed — bootstrap-писатель | A1 |
| §4, 01-agent | минимальный env, конфигурация из etcd + env-фоллбек, live-применение, порядок старта | A2 |
| §4, 02-snapshots | параметры слепков из `/settings/etcdnode/snapshots` | A3 |
| §4, 04-placement | docker-настройки из `/settings/docker` | A4 |
| §4, 05/06 | пороги/циклы из `/settings/etcdnode/**`, live-применение | A5 |
| §4, 07-api | клиентский CA из `client_ca_pem` ключа API TLS | A6 |
| §4, 08-operability | раздел «конфигурация из etcd»: источники, фоллбек, наблюдение | A7 |
| §4, processes/* | bootstrap-фаза seed'а (d), ссылки на настройки и live-применение (a, b, c), enums — без правок (фиксация) | A8–A9 |
| §4, startup-panel | новый `arch/startup-panel/README.md` + запись в `arch/README.md` | A10–A11 |
| §5 модель/парсер/писатель `/settings/**` | `SettingsKeys`/`SettingsDocument`/`SettingsStore` в Core | B1 |
| §5 `EtcdNodeOptions.Load` | managed/external — из etcd, env-фоллбек; seed — env | B2 |
| §5 watcher / live-apply | поллинг-наблюдатель `/settings/**`, применение в циклы | B3 |
| §5 bootstrap seed | `SeedBootstrapProcess`: member check + запись отсутствующих ключей | B4 |
| §5 минимальный env | сокращение шаблона managed-узла в `EtcdNodeSpecBuilder`/`RenderAgentEnv` | B5 |
| §5 API TLS | `WorkerApiCertReader` + `TlsEndpoints`: cert/key/client_ca из ключа, env-фоллбек | B6 |
| §5 порядок старта | `Program.cs`/`EtcdStartupChecks`: etcd → bootstrap/загрузка → серт → API → циклы | B7 |
| §5 тесты | юниты (парсер, seed, минимальный env, live-apply, API-ключ) + интеграционные сценарии | B8 |

---


## 2. Часть A — канон `arch/` (выполняется ДО кода, порядок жёсткий)

Все правки — в worktree `DataCluster/.worktrees/feat-datacluster-startup`.
Иерархия ссылок соблюдается: из документа — только родитель, сосед или
непосредственный дочерний; дублирование фактов запрещено — вместо копии
ключей в соседних файлах даём ссылку на 00.

### A1. `arch/etcdnode/00-etcd-contract.md`

- Новый раздел «`/settings/**` — конфигурация контура»: полный перечень
  ключей спеки §3.1 в виде таблицы (ключ, формат значения, значение по
  умолчанию = дефолтам канона, кто пишет, кто читает); значения — строки,
  один параметр — один ключ; `/settings/swarm/**` — задел, не реализуется.
  Дополнительно (решение лида): опциональный ключ
  `/settings/etcdnode/s3/caPem` — доверие CA https-цели S3-слепков; seed
  пишет его ТОЛЬКО если в его env задан `ETCDNODE_S3_CA_PEM`, ключ
  отсутствует в etcd — значит «CA не задан» (не дефолт); S3-цель старта
  не создаётся (админ-панель позже) — в этапе описывается только доставка
  CA.
- Писатели и читатели: **seed — единственный bootstrap-писатель** (пишет
  только ОТСУТСТВУЮЩИЕ ключи, существующие не перезаписывает, запись —
  txn-ом с условием отсутствия); читатели — managed/external агенты
  (конфигурация из etcd, env-фоллбек при отсутствии ключей).
- Инварианты, сохраняемые при live-обновлении: fail-fast проверки конфига
  (`RetentionFiles` ≥ 3 и ≤ `RetentionObjects`; watchdog-guard
  scan/keepalive < multiplier × check) применяются и к значениям из etcd;
  невалидный набор не применяется, прежние значения сохраняются, факт
  отказа — в лог.
- Расширение `/workers/api_tls/etcdnode`: JSON дополняется полем
  `client_ca_pem` (CA клиентских сертов для mTLS); поле опционально —
  ключ без него валиден (обратная совместимость), CA тогда берётся из
  env-фоллбека; писатель — seed, читатель — агент при старте API.
- Seed как bootstrap-писатель: инвариант member-list check ДО любых записей;
  `/etcd/config` — txn `version == 0` (единственная запись декларации).

### A2. `arch/etcdnode/01-agent.md`

- Минимальный env контейнера managed-узла: `ETCD_ARGS` + `ETCDNODE_ROLE`;
  имя узла — hostname; `ETCDNODE_API_ADVERTISE_URL` вычисляется как
  `https://<hostname>:8080`. Seed-контейнер — исключение: ему env передаётся
  полностью (панель кладёт все настройки `ETCDNODE_*` + TLS PEM + N).
- Конфигурация из etcd: managed/external агенты читают `/settings/**`
  (при отсутствии ключей — env-фоллбек), seed стартует только по env.
- Live-применение: механизм наблюдения — ПЕРИОДИЧЕСКОЕ ЧТЕНИЕ (поллинг)
  префикса `/settings/**` (gateway etcdNode не имеет watch-стрима; слово
  «watcher» в спеке реализуется поллингом). Применение: пороги/циклы/
  слепки — сразу, со следующего тика соответствующего цикла; docker-
  транспорт/образ/сеть — при следующей операции транспортировки; серт API —
  по канону рестартом (`POST /api/restart`). Обновление принимается
  атомарно: сначала прочитан весь префикс, затем провалидирован (fail-fast
  инварианты), затем применён.
- Порядок старта: локальный etcd → процессы агента → (seed) member check →
  bootstrap-запись → чтение конфигурации → чтение серта API → API → циклы.
- Зачистка противоречащих пассажей: §1 («каждый контейнер несёт полную
  конфигурацию агента») переписывается — env = минимальный старт + фоллбек,
  источник правды — `/settings/**`; §3 («Env иммутабелен в жизни контейнера:
  смена параметров агента применяется пересозданием контейнера»)
  переписывается: параметры (пороги/циклы/слепки) применяются на лету из
  etcd, docker-транспорт — при следующей операции, серт API — рестартом.

### A3. `arch/etcdnode/02-snapshots.md`

Параметры слепков (интервалы, retry, timeout, retention, maintenance)
берутся из `/settings/etcdnode/snapshots` (env-фоллбек); таблица дефолтов
не дублируется — ссылка на 00. Live-изменение расписания применяется с
очередного цикла SnapshotLoop. Доверие CA https-цели S3 — из
`/settings/etcdnode/s3/caPem` (env-фоллбек `ETCDNODE_S3_CA_PEM` при
отсутствии ключа; ссылка на 00), вместо прежнего чтения только из env.

### A4. `arch/etcdnode/04-placement.md`

Docker-настройки (hosts/endpoint, сеть, образ, TLS и SSH транспортировки)
берутся из `/settings/docker` (env-фоллбек); live-изменение применяется при
СЛЕДУЮЩЕЙ операции транспортировки, текущая операция завершается на прежних
настройках.

### A5. `arch/etcdnode/05-membership.md`, `06-node-supervision.md`

Точечные правки: пороги/циклы membership-процесса и надзора нод берутся из
`/settings/etcdnode/thresholds|loops` (env-фоллбек), live-применение —
ссылка на 01; новые значения валидируются теми же fail-fast проверками.

### A6. `arch/etcdnode/07-api.md`

mTLS API: клиентский CA берётся из `client_ca_pem` ключа
`/workers/api_tls/etcdnode` (env-фоллбек при отсутствии поля); обновление
серта — по канону рестартом. Ссылка на 00.
Зачистка противоречащего пассажа §2 (`GET /api/config`: `source:"env"`,
«Применяется рестартом контейнера; etcd не читается»): описание переписывается
— источник эффективного конфигурации `/settings/**` с env-фоллбеком
(`source` различает `etcd`/`env-fallback`); применение на лету для
порогов/циклов/слепков, рестарт — только для серта API.

### A7. `arch/etcdnode/08-operability.md`

Раздел «Конфигурация из etcd»: источник правды, env-фоллбек, как наблюдать
текущие значения (`/settings/**`), live-применение и рестарт серта, что
применяется сразу, а что — при следующей операции.
Зачистка противоречащих пассажей §5 и связного текста («Полная конфигурация
агента — env контейнера» и т.п.): переписываются на «env — минимальный
старт/фоллбек; полная конфигурация — `/settings/**` в etcd».

### A8. `arch/etcdnode/processes/d-seed-lifecycle.md`

Новая начальная фаза ПЕРЕД существующими фазами процесса seed'а:

- `ETCD_STARTING` — ожидание доступности локального etcd (существующая
  логика);
- `MEMBER_CHECK` — чтение member list; если есть другие члены → переход
  `GRACEFUL_STOP` (штатная остановка, НИЧЕГО не писать); если seed один →
  `BOOTSTRAP_WRITE`;
- `BOOTSTRAP_WRITE` — txn-записи ТОЛЬКО отсутствующих ключей `/settings/**`
  и `/workers/api_tls/etcdnode` (cert/key/client_ca_pem), затем
  `/etcd/config` (`{"nodes":N,"created_unix":T}`) c гардом `version == 0`;
  частичный успех допустим (каждый ключ — независимое условие отсутствия);
- далее — существующие фазы процесса без изменения их содержимого.

Все состояния и переходы описать таблицей значений (А2: сущность с
ограниченным набором состояний — таблица ВСЕХ значений с описанием каждого).

### A9. `arch/etcdnode/processes/*` — покрытие каталога

- `a-membership.md`, `b-node-supervisor.md`: точечные ссылки — параметры
  процессов читаются из `/settings/**` (00), live-применение (01). Без
  пересказа содержимого.
- `c-snapshot-export.md`: добавить ссылку на источник параметров слепков —
  `/settings/etcdnode/snapshots` (00; сейчас параметры упоминаются только
  через 02-snapshots.md и 00 §3 без ветки настроек).
- `enums.md`: значений, зависящих от контракта `/settings/**`, не содержит
  (ссылка на 00-etcd-contract сохраняет силу) — правка НЕ требуется,
  файл явно не трогается (фиксация, чтобы покрытие каталога `processes/*`
  было проверяемым).

### A10. Новый `arch/startup-panel/README.md` (заготовка компонента)

Уровень 2 (дочерний `arch/README.md` — допустимая ссылка). Содержание
этапа 1: назначение (панель старта контура), контейнер, доступ к
`docker.sock`, публикация только `127.0.0.1:5080`, вне сети ДЦ (сеть
создаёт панель); перечень шагов «Старта» из спеки §6; ZIP export/import;
настройки только в памяти, без хранения; «Стоп» останавливает только панель,
контур не трогает. Детали реализации панели (модуль, API, state machine) —
этап 2, в README заготовке не расписывать.

### A11. `arch/README.md`

Панель старта добавлена в состав системы и в список компонентов (ссылка на
`startup-panel/README.md`).

### A12. Не трогать

`arch/roadmap/infrastructure.md` (пункты уже есть), `arch/etcdnode/03-restore.md`,
`pg/**` (только чтение), `AGENTS.md` — никогда.

---


## 3. Часть B — код и тесты (после части A)

Пишется только после записи части A в файлы. Всё — managed .NET, без
P/Invoke. Идентификаторы — английские, комментарии — русские;
`TreatWarningsAsErrors` — новых предупреждений нет.

### B1. Модель / парсер / писатель `/settings/**` — Core

Новые файлы в `src/DataCluster.EtcdNode.Core/Etcd/`:

- `SettingsKeys.cs` — полный список ключей спеки §3.1 (константы + префиксы)
  плюс `/settings/etcdnode/s3/caPem` (опциональный, решение лида), состав
  дефолтов канона (source of truth значений — 00-etcd-contract);
- `SettingsDocument.cs` — разбор Range-ответа префикса `/settings/**`:
  `Dictionary<string,string>`, толерантный парсинг (неизвестные ключи
  префикса игнорируются), типизированный доступ к группам (thresholds,
  loops/watchdog, snapshots, docker);
- `SettingsStore.cs` — писатель: формирование txn-операций
  `Put(..., NotExists)` по отсутствующим ключам (через существующий
  gateway-контракт txn в `DataCluster.Shared.Etcd`); частичное применение
  допустимо (каждый ключ — отдельное условие).

Валидация набора — НОВЫЙ файл `src/DataCluster.EtcdNode.Core/Etcd/SettingsValidation.cs`:
fail-fast предикаты (пороги, циклы, watchdog-guard
scan/keepalive < multiplier × check, retention ≥3 и ≤ объектов) переносятся
сюда из App; `App/EtcdStartupChecks.cs` (`EtcdNodeStartupChecks`) становится
тонкой обёрткой над Core-предикатами. Из Core ссылок на классы App нет
(зависимость направленная App → Core).

### B2. `EtcdNodeOptions.Load` — `src/DataCluster.EtcdNode.App/Options.cs`

- Роль `seed` — конфигурация только из env (без изменений).
- Роли `managed`/`external` — после старта/доступности локального etcd:
  загрузка `/settings/**` через `SettingsDocument`; отсутствующий ключ →
  env-фоллбек (текущие значения env сохраняются как фоллбек-источник);
  результат — та же структура `EtcdNodeOptions`.
- Порядок вызова в `Program.cs` сдвигается: сначала локальный etcd, затем
  Load-from-etcd, затем провалидированные пороги (`EtcdNodeStartupChecks`).

### B3. Поллинг-наблюдатель и live-применение — Core/App

Новый файл `src/DataCluster.EtcdNode.Core/Etcd/SettingsPoller.cs`:

- периодическое чтение префикса `/settings/**` (интервал — существующий
  `scanIntervalSec`, НОВЫХ таймаутов не вводим);
- снапшот применяется атомарно: прочитан весь префикс → провалидирован
  (`SettingsValidation`, Core — см. B1) → заменён текущий `SettingsSnapshot`;
  невалидный набор — не применяется, прежний снапшот сохраняется, отказ
  фиксируется в логе;
- циклы `App/Loops/{ReconcileLoop,SnapshotLoop,KeepaliveLoop}.cs` и
  `EtcdNodeLoopsVitality.cs` читают актуальные пороги/циклы/слепки из
  провайдера снапшота (вместо замороженных значений конструктора);
  docker-транспорт (`Core/Docker/Drivers/EtcdNodeDriver.cs`,
  `Membership/EtcdProvisioningOptions.cs`) — из снапшота при следующей
  операции; серт API — по канону рестартом (в коде этапа — только чтение
  ключа при старте);
- live-apply watchdog: `LoopWatchdog` (`Shared.Core/Hosting/LoopWatchdog.cs`)
  сегодня держит `WatchdogOptions`, собранные на старте, и
  `WatchdogConfigGuard` валидирует однократно. Правка: watchdog перечитывает
  актуальные опции из провайдера снапшота на каждом цикле проверки
  (поставка опций делегируется — `LoopWatchdogServiceCollectionExtensions.cs`
  регистрирует провайдер вместо фикс. значений); `WatchdogConfigGuard`
  валидирует КАЖДЫЙ новый набор (guard-инвариант scan/keepalive <
  multiplier × check); невалидный набор из etcd отвергается снапшотом
  (B1/B3), до watchdog не доходит. Затрагиваемые файлы Shared.Core
  перечислены в границах (§0) — других правок Shared нет.

### B4. Bootstrap seed — Core/Provisioning/Processes

Новый файл `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs`:

- member-list check через gateway: другие члены присутствуют → штатное
  завершение без записей; seed один → запись;
- запись отсутствующих ключей: `/settings/**` (из env seed'а через
  `SettingsStore`; `/settings/etcdnode/s3/caPem` — только если в env seed'а
  задан `ETCDNODE_S3_CA_PEM`, при отсутствии — ключ не создаётся),
  `/workers/api_tls/etcdnode` — JSON
  `{cert_pem,key_pem,client_ca_pem,updated_unix,updated_by}` (client_ca из
  env seed'а; поле опционально при отсутствии);
- `/etcd/config` — `EtcdDomainKeys.EtcdConfigJson`, txn-гард `version == 0`;
- подключение в seed-путь `Program.cs` ДО `SeedLifecycleProcess`
  (порядок канона d-seed-lifecycle). Гонка двух seed'ов закрывается
  member check + txn-условиями отсутствия.

### B5. Минимальный env managed-узла — `Core/Membership/EtcdNodeSpecBuilder.cs`

- Шаблон `RenderAgentEnv` для managed-узла = РОВНО две переменные:
  `ETCD_ARGS` + `ETCDNODE_ROLE=managed` (спека §3.3). Прочие переменные
  текущего шаблона (`ETCDNODE_NODE_NAME`, `ETCDNODE_API_ADVERTISE_URL`,
  `ETCDNODE_INITIAL_CLUSTER` и т.д. — всего 4) из шаблона удаляются:
  имя узла (`NodeName`) и advertise-URL (`https://<hostname>:8080`) агент
  вычисляет в рантайме из hostname контейнера; в env они не пишутся.
- Seed-контейнер формируется без сокращения (полный env — панелью в
  этапе 2; текущая передача env seed'у сохраняется).
- `EtcdProvisioningOptions` остаётся носителем дефолтов/фоллбеков; живые
  значения — через `SettingsPoller` (B3).

### B6. API TLS — `App/Api/WorkerApiCertReader.cs`, `App/Api/TlsEndpoints.cs`

- `WorkerApiCertReader` читает `/workers/api_tls/etcdnode` и дополнительно
  `client_ca_pem`; статус отсутствия поля — как «ключ есть, CA нет» →
  env-фоллбек клиентского CA; существующие статусы
  Found/Missing/Unreachable/Broken сохраняются.
- `TlsEndpoints.ConfigureMtls` принимает клиентский CA из ключа; env-фоллбек
  сохраняется как ветка обратной совместимости (старые ключи без поля).

### B7. Порядок старта — `App/Program.cs`, `App/EtcdStartupChecks.cs`

Финальный порядок: локальный etcd → (seed: bootstrap-запись / managed:
загрузка `/settings/**`) → валидация порогов → чтение серта API (ключ +
env-фоллбек) → Kestrel/mTLS → старт циклов с провайдером снапшота → старт
поллера настроек. Ошибка на любом шаге — fail-fast с существующей
телеметрией.

### B8. Тесты

Юниты `src/tests/DataCluster.EtcdNode.UnitTests` (Fakes расширяются).

**Красная фаза** — тесты каждой группы пишутся ДО/ВМЕСТЕ с кодом своего шага
(B1/B4/B5/B3/B6), до правки фиксируется падение в лог-файл, затем код.
Ожидаемые падения до правки:

- парсер/писатель и валидация (`SettingsKeys/Document/Store/Validation`):
  до B1 тесты падают компиляцией — типы не существуют («CS0246: type not
  found»); это фиксированное красное состояние для новых типов;
- решения seed (`SeedBootstrapProcessTests`): до B4 падают ассертом — процесс
  отсутствует/не пишет: «префикс `/settings/**` пуст после bootstrap» и
  «перезапись существующего ключа не выполнена»; кейс «другие члены — без
  записей» падает, т.к. текущий seed-путь не делает member check перед
  записью;
- минимальный env (`RenderAgentEnv`): падает ассертом на существующем
  шаблоне — env содержит `ETCDNODE_NODE_NAME`/прочие переменные сверх
  `ETCD_ARGS`+`ETCDNODE_ROLE`;
- live-apply (снапшот + watchdog): падает ассертом — `EtcdNodeOptions`
  заморожены в конструкторе, обновление `/settings/**` не меняет
  `WatchdogOptions`/интервалы циклов; кейс «невалидный watchdog-набор
  отвергается» падает, т.к. guard валидирует однократно на старте;
- API-ключ: кейс «`client_ca_pem` из ключа» падает — `WorkerApiCertReader`
  не читает поле, всегда env-фоллбек.

Сценарии:

- парсер/писатель `/settings/**`: полный набор ключей + дефолты
  (включая опциональный `/settings/etcdnode/s3/caPem`), толерантный
  парс (неизвестные ключи), txn NotExists-семантика, частичное отсутствие;
- решения seed: один член — пишет; другие члены — штатная остановка без
  записи; существующие ключи не перезаписываются; `/etcd/config` — только
  version==0; `s3/caPem` пишется при заданном env и не создаётся без него;
- минимальный env: managed-шаблон = ровно 2 переменные (`ETCD_ARGS` +
  `ETCDNODE_ROLE=managed`), никаких других переменных; `NodeName`/адрес
  агент вычисляет из hostname в рантайме; seed env без сокращения;
- live-apply: обновление порогов/циклов/слепков применяется; watchdog-
  параметры (multiplier/checkInterval/enabled) применяются guard'ом к
  новому набору; docker-настройки — «при следующей операции»; невалидный
  набор (watchdog-guard, retention) отвергается, прежний снапшот жив;
- API-ключ: cert/key/client_ca читаются; отсутствие `client_ca_pem` →
  env-фоллбек; ключ без поля валиден.

Существующие юнит-тесты, которые ломает этап (правятся в этом же этапе,
причина — новая семантика):

- `App/EtcdNodeEnvRenderTests.cs` — шаблон env сокращается (B5);
- `App/EffectiveConfigTests.cs` — источник effective-config теперь
  `/settings/**` + env-фоллбек (B2/B3);
- `App/EtcdNodeStartupChecksTests.cs` — валидация переносится в Core
  (`SettingsValidation`), App-класс — обёртка (B1);
- `Core/EtcdNodeSpecBuilderTests.cs` — минимальный managed-шаблон (B5);
- `Keys/KeyContractTests.cs` — новые ключи `/settings/**` и поле
  `client_ca_pem` (B1/B4/B6).

Интеграция `src/tests/DataCluster.EtcdNode.IntegrationTests`:

- **Фактическая реализация (фиксируется):** покрытие «конфигурация из etcd
  + серт API из ключа» реализовано новой фикстурой `EtcdSettingsEnvironment`
  (`SettingsFromEtcdTests.cs`): узел стартует с минимальным env
  (`ETCD_ARGS` + `ETCDNODE_ROLE`; имя — hostname через
  `WithHostname(NodeName)`; docker-транспорт — env-фоллбеком тестового
  контура); после доступности etcd фикстура сеет `/settings/**` и
  `/workers/api_tls/etcdnode` — оба кейса: с `client_ca_pem` и без поля
  (обратная совместимость → CA из env); применение проверяется через
  `/api/config` и healthz. Посев не выполняется «до старта узлов»: узел
  и есть etcd-контейнер (etcd и агент стартуют вместе supervisord'ом);
- **Env-фоллбек-сценарии:** `EtcdNodeEnvironment.cs`,
  `EtcdNodeLiveLeaderEnvironment.cs`, rig-и в `Membership/` и mTLS-фикстуры
  (`ApiMtlsEveryNodeTests.cs`, `Api/`-фикстуры `EtcdApiFixture`) остаются
  на полном env — на минимальный env не переводятся и `/settings/**` не
  сеют; в `ApiMtlsEveryNodeTests.cs` правка ожидания — `source:"env-fallback"`
  в effective-config; отдельный кейс mTLS-ключа без `client_ca_pem` → CA
  из env покрыт `EtcdSettingsEnvironment`;
- `KeyUnificationTests.cs`, `SharedContourIsolationTests.cs`,
  `SnapshotAgentTests.cs`, `SnapshotExporterTests.cs`, `SingleLeaderTests.cs`,
  `Docker/`, `Etcd/` — правок не потребовали, проходят зелёными;
- teardown (существующие правила): docker-логи/inspect в teardown до
  удаления, own-only чистка, ассерт чистоты, Skip=0; существующие
  таймауты/бюджеты не меняются.

---

## 4. Порядок работ

1. Часть A: A1 → A2 → A3 → A4 → A5 → A6 → A7 → A8 → A9 → A10 → A11
   (arch ДО кода; A10/A11 — после правок etcdnode, чтобы README корня
   ссылался на согласованный канон).
2. Часть B с красной фазой: тесты каждой группы пишутся ДО/ВМЕСТЕ с кодом
   своего шага (красное падение фиксируется в лог до правки — см. B8):
   B1 (+тесты парсера/валидации) → B2 → B5 (+тесты минимального env) →
   B6 (+тесты API-ключа) → B4 (+тесты seed) → B3 (+тесты live-apply) → B7;
   по ходу юниты запускаются порциями после каждого шага — из лог-файлов.
3. Проверки: сборка → юнит-серии → prepare → интеграция (§5), чистота docker.
4. Фиксация результата: обновление этого плана (статусы шагов), отчёт лиду.

## 10. Статус выполнения (итог этапа)

- Часть A (A1–A11) — выполнена (arch/ записан до кода).
- Часть B (B1–B8) — выполнена; тесты юнит + интеграция зелёные.
- Проверки: Release build exit=0 (0 warnings); юнит-серии exit=0
  (EtcdNode 244, Shared.Core 70, Shared.Etcd/Docker/Metrics — без правок после
  зелёного прогона); E2ePrepare exit=0; полная интеграционная серия exit=0 —
  Passed 43, Failed 0, Skipped 0; docker после серий чист (own-only).
- Логи прогонов: /tmp/datacluster-stage1-*.log (финальные —
  build8, unit-*-final, prepare2, integration-final, docker-after2).
- По ходу прогонов исправлены дефекты (без изменения бюджетов): DI-регистрация
  DockerEngineFactory в Program.cs; устаревший образ etcdnode:dev (повторный
  prepare); ожидание source в EtcdApiTests; фикстура EtcdSettingsEnvironment
  (один живой узел, свежий том на узел, полный teardown); транзиентный таймаут
  пробы etcd; ассерт nodeBootSec на сеемое значение. Подробно —
  /tmp/datacluster-stage1/report.md.



## 5. Точные команды проверки

Все команды — в фоне, полный вывод в лог-файл, ожидание порциями ≤ 30 с,
результат читается из файла. Корень — worktree
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-startup`.

```bash
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-startup

# 1) Сборка (Release, весь solution)
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage1-build.log 2>&1; echo exit=$? >> /tmp/datacluster-stage1-build.log

# 2) Юнит-серии (по --no-build после сборки)
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage1-unit-etcdnode.log 2>&1; echo exit=$? >> /tmp/datacluster-stage1-unit-etcdnode.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Core.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage1-unit-shared-core.log 2>&1; echo exit=$? >> /tmp/datacluster-stage1-unit-shared-core.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage1-unit-shared-etcd.log 2>&1; echo exit=$? >> /tmp/datacluster-stage1-unit-shared-etcd.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage1-unit-shared-docker.log 2>&1; echo exit=$? >> /tmp/datacluster-stage1-unit-shared-docker.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage1-unit-shared-metrics.log 2>&1; echo exit=$? >> /tmp/datacluster-stage1-unit-shared-metrics.log

# 3) Подготовка статических артефактов E2E (образы etcdNode) — ДО интеграции
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage1-prepare.log 2>&1; echo exit=$? >> /tmp/datacluster-stage1-prepare.log

# 4) Интеграционная серия
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage1-integration.log 2>&1; echo exit=$? >> /tmp/datacluster-stage1-integration.log
```

Проверки чистоты после docker-серий (читать вывод в файл/лог):

```bash
docker ps -a --format '{{.Names}}' > /tmp/datacluster-stage1-docker-after.log 2>&1
docker network ls >> /tmp/datacluster-stage1-docker-after.log 2>&1
docker volume ls >> /tmp/datacluster-stage1-docker-after.log 2>&1
```

- В `/tmp/datacluster-stage1-docker-after.log` не должно остаться
  контейнеров/сетей/томов префиксов интеграционной серии (guid-идентификатор
  прогона — смотреть в логе серии и teardown-отчёте).
- `docker network prune -f` — только страховочный гейт при осиротевших
  сетях серии, не основной механизм.
- При провале любой серии — НЕ перезапускать: разбор лога из файла,
  фикс причин и решения; перезапуск серии — только после формулировки всех
  причин (правила телеметрии/перезапусков).

---

## 6. Риски

| Риск | В чём опасность | Митигация в плане |
|---|---|---|
| Совместимость интеграционных тестов | Фикстуры передают узлам полный env; после сокращения managed-env до `ETCD_ARGS`+роль агент, стартовавший до посева, fail-fast'ится | Посев `/settings/**` после доступности etcd первого узла + `autorestart` supervisord'а (B8); env-фоллбек покрыт отдельными external-сценариями; правка фикстур — часть этапа |
| Live-apply без watch-стрима | `EtcdGateway` не поддерживает watch; задержка/разрыв применения | Канон фиксирует поллинг (A2); интервал = существующий `scanIntervalSec`, новых бюджетов нет; снапшот применяется атомарно после полного чтения |
| Порядок bootstrap | Запись настроек до member check конфликтует с существующим контуром; гонка двух seed | Канон d-seed-lifecycle: member check строго до записи (A8); txn NotExists/version==0; тесты B4 покрывают оба исхода |
| Перезапись существующих ключей | Повторный seed затирает ручные/продовые настройки | Только txn-записи отсутствующих ключей; юнит-тест «существующие не перезаписываются» |
| Обратная совместимость `client_ca_pem` | Старые ключи `/workers/api_tls/etcdnode` без поля перестанут читаться | Поле опционально в контракте (A1); env-фоллбек в `WorkerApiCertReader` (B6); юнит- и интеграционный кейс ключа без поля |
| Watchdog-guard при live-обновлении | Невалидная комбинация интервалов из etcd ломает надзор; `LoopWatchdog` держит опции, собранные на старте | Валидация полного набора перед применением; невалидный набор отвергается, прежний снапшот сохраняется (B3, A2); watchdog перечитывает опции из снапшота на каждом цикле, guard валидирует каждый набор |
| Сдвиг порядка старта | Чтение etcd до его доступности → падение старта | Порядок B7: etcd → bootstrap/загрузка → серт → API; существующие проверки доступности сохраняются |
| TreatWarningsAsErrors | Новые файлы сломают сборку warning'ом | Сборка — первый гейт (§5.1); правки без warning'ов |
| Бюджеты тестов | Соблазн «подвинуть» таймаут под упавший кейс | Изменение численных бюджетов запрещено; причины долготы разбираются по логам |

---

## 7. Критерии готовности

- `arch/etcdnode/**` правлен по A1–A9; `arch/startup-panel/README.md` и
  `arch/README.md` — по A10–A11; ссылочная иерархия соблюдена; в каноне нет
  упоминаний противоречащих новому контракту.
- Код B1–B7 записан; все новые файлы в перечисленных каталогах; P/Invoke
  отсутствует.
- Сборка: `exit=0`, warnings=0 в `/tmp/datacluster-stage1-build.log`.
- Юнит-серии: EtcdNode + 4 Shared-проекта — `exit=0`, Failed=0, Skip=0.
- `E2ePrepare`: `exit=0`.
- Интеграция: `exit=0`, Failed=0, Skip=0 в
  `/tmp/datacluster-stage1-integration.log`.
- Docker после серий: нет остатков префиксов прогона
  (`/tmp/datacluster-stage1-docker-after.log`).
- Все логи прогонов сохранены в `/tmp/datacluster-stage1-*.log`.

## 8. Что НЕ проверяется

- Веб-панель: модуль, API, state machine, ZIP, Dockerfile, compose, подъём
  контура панелью — этапы 2–3.
- Приёмочный прогон на чистом docker-хосте — этап 3.
- Swarm/multi-host, S3-цели DR-слепков, админ-панель — вне задачи.
- Рестарт API при live-изменении серта (только канон + чтение ключа) —
  сквозной кейс панели/приёмки, этап 3.
- Прод-развёртывание и миграция существующих установок — вне задачи.

## 9. Решения и открытые вопросы

- **Поллинг вместо watch.** Gateway etcdNode не имеет watch-стрима; «watcher»
  спеки реализуется периодическим чтением префикса `/settings/**` с
  существующим интервалом `scanIntervalSec` (новых бюджетов нет). Канон
  описывает это явно (A2).
- **Интеграционные фикстуры.** Фактическая реализация: путь «конфигурация
  из etcd + серт API из ключа» покрывает `EtcdSettingsEnvironment`
  (`SettingsFromEtcdTests.cs`) — узел с минимальным env, посев `/settings/**`
  и `/workers/api_tls/etcdnode` после доступности его etcd (тот же порядок,
  что в проде: seed пишет после старта своего etcd и до managed-узлов);
  существующие фикстуры (`EtcdNodeEnvironment`, mTLS, `Membership/`) остаются
  env-фоллбек-сценариями. Оба пути покрыты.
- **Bootstrap — отдельный процесс.** `SeedBootstrapProcess` (B4) вызывается
  из seed-пути до `SeedLifecycleProcess`; состояния описаны в каноне
  d-seed-lifecycle, код зеркалит фазы.
- **Инвариант обращения с ключами.** Seed пишет только отсутствующие ключи;
  `/etcd/config` — единственная запись (version==0); это фиксируется и в
  контракте, и тестами.
- **S3 CA.** Решение лида: ключ `/settings/etcdnode/s3/caPem` — опциональный,
  seed пишет только при заданном `ETCDNODE_S3_CA_PEM`; S3-цель по-прежнему
  вне старта (админ-панель позже).
- **`arch/startup-panel`.** Двусмысленность спеки (§4 против §9) разрешена
  лидом: в этапе 1 — только заготовка `arch/startup-panel/README.md`
  (A10) и запись в `arch/README.md` (A11); модуль, Dockerfile/compose и
  детали панели — этап 2.
- Открытых вопросов, блокирующих план, нет; спорные места реализации

  решаются по спеке, иначе — вопрос лиду.
