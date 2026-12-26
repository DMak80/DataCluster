# Этап 12: AdminPanel — управление воркерами и сертами (Implementation Plan)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Реализовать в админ-панели управление воркерами и серверными сертами через канал 1 (EtcdNode HTTP API): задание количества по типам, получение адресов/статуса, генерация и проверка серверного серта, выбор адреса живого воркера с failover.

**Architecture:** Канон `arch/adminpanel/**` обновляется до кода (spec-first). Панель не подключается к etcd и не читает `/workers/coordination/**` или `/workers/counts/**`: все 4 операции и выбор адресов идут по каналу 1 (`/api/admin-panel/*` EtcdNode, mTLS CN `adminpanel`) через существующий `IWorkerApiGateway` (discovery + failover). Выбор адреса для канала 2 — чистая функция поверх ответа `GET /api/admin-panel/workers/{type}`: только `ACTIVE`, сортировка по `instance` (`Ordinal`). Отображение сертов — только по-контейнерные факты `items`/`generated`/`updated_unix`; закрытые ключи и главный CA не отдаются.

**Tech Stack:** .NET 11, C# (`TreatWarningsAsErrors=true`), ASP.NET Core Minimal API, xUnit v3 + FluentAssertions, Testcontainers, React 19 / Vite / TypeScript / Mantine / TanStack Query / Vitest, docker-only.

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§5, §7, §8), `docs/superpowers/2026-12-20-datacluster-s3worker/draft.md`; канон `arch/adminpanel/**` (обновляется задачей 1), канон `arch/etcdnode/**` (этапы 1–4, 7 и оба блокирующих фикса уже влиты, HEAD `cb9f6bd`, не переписывается). Навигация по правилам: `../../../TASKS.md`, `../../../TESTS.md`, `../../../REVIEW.md`.

## Global Constraints

- Строго буква приказа: этап 12 — «AdminPanel: управление воркерами и сертами. Задание количества по типам, получение адресов/статуса воркеров, генерация и проверка серверного серта, выбор адреса воркера с failover. [→ 2, 3, 4]». Вне объёма: редактирование `/settings/**` из панели (roadmap `t04`), S3-раздел панели (этап 13), правка канона `arch/etcdnode/**` и кода EtcdNode/S3Worker.
- Панель → EtcdNode (канал 1) ровно 4 операции из `arch/etcdnode/07-api.md` §2: `PUT /api/admin-panel/workers/{type}/count`, `GET /api/admin-panel/workers/{type}`, `POST /api/admin-panel/workers/{type}/server-cert`, `GET /api/admin-panel/workers/{type}/server-cert`. mTLS, CN `adminpanel`, доверие по `client_ca_pem` из env `ADMINPANEL_API__TLS__CLIENT_CA_PEM`.
- Адреса и статус воркеров НИКОГДА не добываются из etcd: в `PanelKeyPrefixes.All` не добавляются `/workers/coordination/**` и `/workers/counts/**`; `POST /api/admin-panel/keys` для адресов/статуса не вызывается.
- Главный CA (`client_ca_pem` + `client_ca_key_pem`) хранится только в etcd и используется только EtcdNode; закрытые ключи (`key_pem`, `client_ca_key_pem`) и публичный `client_ca_pem` в ответах панели не отдаются (`arch/etcdnode/09-api-sections.md` §5, §7).
- Отображение по-контейнерных фактов генерации: `items`, `generated` сверху и по контейнеру, `updated_unix`; `generated=true` при пустом `items` (GET проверка); POST-факт «был выпуск» не смешивается с GET-фактом «обеспечен валидным сертом» (`arch/etcdnode/processes/k-worker-server-cert.md` §2).
- .NET 11, C#, `Nullable=enable`, `TreatWarningsAsErrors=true`, централизованные версии пакетов (`Directory.Packages.props`), P/Invoke запрещён, комментарии и документация по-русски, идентификаторы на английском.
- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами, тесты только с `--no-build`, env-префикс при самой команде (не `export`), без скипов, бюджеты/таймауты не менять. Тяжёлые прогоны по очереди; слот подтверждает лид перед первым тяжёлым прогоном.
- Зачистка own-only после каждой серии, телеметрия (`/tmp/datacluster-*`, docker logs/inspect до удаления, `[PHASE]` при фазе > 60 с), упавший тест не перезапускается до разбора логов.

---

## План работы / чек-лист

- [x] Прочитать обязательные документы и канон (`AGENTS.base.md`, `TASKS.md` §5/§5.2/§5.3/§6, `REVIEW.md`, `TESTS.md`, `AGENTS.md` worktree, `spec.md`, `draft.md`, `arch/adminpanel/**`, `arch/etcdnode/**`, код AdminPanel).
- [x] Заполнить раздел «Анализ канона и границ».
- [x] Заполнить раздел «Карта файлов».
- [x] Заполнить раздел «Таблицу спека → задача» и порядок/параллельность.
- [x] Заполнить раздел «Задачи» (канон → код/тесты TDD → ревью).
- [x] Заполнить раздел «Измеримые критерии готовности».
- [x] Заполнить раздел «Гейты, риски и откат».
- [x] Самопроверка плана (покрытие спека, без TBD, консистентность типов и путей).

## Анализ канона и границ

### Что уже реализовано на HEAD `cb9f6bd` (не трогать)

- EtcdNode-сторона канала 1 полностью влита этапами 2–4: маршруты `PUT /api/admin-panel/workers/{type}/count`, `GET /api/admin-panel/workers/{type}`, `POST`/`GET /api/admin-panel/workers/{type}/server-cert` — `src/DataCluster.EtcdNode.App/Api/ApiModule.cs:192-294`, обработчики `WorkerCountHandler.cs`, `AdminPanelWorkersHandler.cs`, `WorkerServerCertHandler.cs`; коды 200/400/404/409/503 и метрики `admin-put-worker-count`, `admin-get-workers`, `admin-post-worker-server-cert`, `admin-get-worker-server-cert` (`EtcdApiMetrics.cs:13-15`).
- Типы воркеров `etcdnode`, `s3worker` — единственная таблица `arch/etcdnode/processes/enums.md` §9; статусы `ACTIVE`/`STALE`/`UNREACHABLE` — §10; пороги живости `/settings/etcdnode/workers/{activeSec,unreachableSec}` — `arch/etcdnode/00-etcd-contract.md` §5.
- Форматы запросов, ответов и коды 4 операций канала 1 — единственный источник `arch/etcdnode/07-api.md:172-210` (дополнительно: `processes/j-worker-coordination.md` §3, `processes/k-worker-server-cert.md` §2): `PUT .../count`, `GET .../workers/{type}`, `POST .../server-cert`, `GET .../server-cert`. Тела здесь не дублируются; примеры JSON приведены точечно в тестах задач 2–3.
- Панель уже имеет mTLS-грань к агентам: `WorkerTlsMaterial`, `WorkerTlsHandler`, `WorkerApiGateway` (failover по `IDiscoveryStore`, 401/403 агента → `WorkerApiUnavailableException` → 503 панели), `WorkerCommands.EffectiveConfigAsync` как образец проксирования с пробросом `WorkerProblemDetails`. Клиентский серт панели CN `adminpanel` из env, `client_ca_pem` из env (`arch/adminpanel/01-architecture.md` §6, §8).
- Существующие эндпоинты панели (`PUT /api/etcd/config`, `GET /api/workers/etcdnode/effective-config`, `GET /api/workers`, `GET /api/etcd` и др.) не меняются и не ломаются; `GET /api/workers` по-прежнему показывает агентов discovery.

### Что меняет этап 12 (только `arch/adminpanel/**` + код AdminPanel)

- `arch/adminpanel/README.md` §3: снять ограничение «выпуск сертов в панели нет» для серверных сертов воркеров (по-контейнерные факты, главный CA не отдаётся), добавить канал 1 и выбор адреса живого воркера с failover; оставить вне границ редактирование `/settings/**` и S3-раздел.
- `arch/adminpanel/01-architecture.md` §1–§3, §7: добавить поток «UI/REST → Channel1WorkerClient → `/api/admin-panel/workers/{type}*` → EtcdNode» и «WorkerAddressSelector → список адресов для канала 2»; уточнить, что источник адресов/статуса воркеров — канал 1, а не `EtcdSnapshot` и не etcd-ключи; описать отказ канала 1 (503, cookie не гасится).
- `arch/adminpanel/02-etcd-contract.md` §1, §5, §6, §7: зафиксировать, что канал 1 не использует `POST /api/admin-panel/keys` для адресов/статуса, перечислить 4 операции и их отображение в DTO панели, добавить таблицу «действие панели → путь панели → прокси канала 1» и поведение при 400/404/409/503/невалидном JSON upstairs.
- `arch/adminpanel/03-panels.md` §1–§3, §5: 5 новых эндпоинтов панели, DTO, секция «Управление воркерами» на странице «Воркеры», явно указать «закрытый ключ и главный CA не отдаются», заменить устаревшую надпись «серты не выпускаются из панели».
- Новые отдельные файлы процессов уровня 4 (правило отдельного файла на процесс и таблиц всех состояний):
  - `arch/adminpanel/processes/m-worker-address-failover.md`: состояния выбора адреса живого воркера, все условия и переходы, источник — только канал 1;
  - `arch/adminpanel/processes/n-worker-server-cert-ui.md`: состояния генерации/проверки серверного серта и отображения по-контейнерных фактов, все условия и переходы, запрет отдачи главного CA и закрытых ключей.
  Ссылки строго иерархичны: из `03-panels.md` (уровень 3) на оба процесса (непосредственные дети); из процессов — на родителя `../03-panels.md` и соседей того же уровня; из `README.md` (уровень 2) на уровни 4 не ссылаться.

### Обнаруженные расхождения (доложить лиду, в объём правок не включать)

- Корневой `README.md:140-146` («Админ-панель») утверждает «рестарт узла» и «проверка сертов клиентов — read-only», тогда как канон `arch/etcdnode/07-api.md` §2 удалил операцию рестарта, а этап 12 вводит генерацию серверных сертов воркеров из панели. Канон первичен; правка корневого `README.md` — вне буквы приказа этапа 12, не выполняется.
- Ошибок в каноне `arch/etcdnode/**` в части канала 1 не обнаружено: форматы, коды, статусы, redaction и по-контейнерный выпуск согласованы между `07-api.md`, `09-api-sections.md`, `11-workers.md`, `12-worker-coordination.md`, `00-etcd-contract.md`, `processes/enums.md`, `j-worker-coordination.md`, `k-worker-server-cert.md` и кодом на `cb9f6bd`.

## Карта файлов

| Файл | Действие | Задача | Ответственность |
|---|---|---|---|
| `arch/adminpanel/README.md` | modify | 1 | Границы компонента, канал 1, выбор адреса, серты |
| `arch/adminpanel/01-architecture.md` | modify | 1 | Слои, mTLS-грань, отказы, конфигурация |
| `arch/adminpanel/02-etcd-contract.md` | modify | 1 | Транспорт канала 1, мутации, сбои (без `/workers/coordination/**` в `keys`) |
| `arch/adminpanel/03-panels.md` | modify | 1 | 5 эндпоинтов, DTO, страница «Воркеры», ссылки на процессы |
| `arch/adminpanel/processes/m-worker-address-failover.md` | create | 1 | Процесс выбора адреса живого воркера, таблица состояний |
| `arch/adminpanel/processes/n-worker-server-cert-ui.md` | create | 1 | Процесс генерации/проверки серта, таблица состояний, redaction |
| `src/DataCluster.AdminPanel.Core/WorkerManagementModels.cs` | create | 2 | `WorkerTypes`, `WorkerAddressStatusItem`, `WorkerAddressStatus`, `WorkerServerCertItem`, `WorkerServerCertBatch`, `WorkerCountInfo`, `ActiveWorkerAddress` |
| `src/DataCluster.AdminPanel.Etcd/Api/Channel1WorkerModels.cs` | create | 2 | `IChannel1WorkerClient`, `Channel1ResponseFormatException`, `Channel1WorkerClient` (4 операции через `IWorkerApiGateway`) |
| `src/DataCluster.AdminPanel.Etcd/Api/Channel1WorkerParser.cs` | create | 2 | Строгий парсер ответов канала 1, whitelist полей, сортировка `Ordinal` |
| `src/DataCluster.AdminPanel.Etcd/Workers/WorkerAddressSelector.cs` | create | 2 | Отбор только `ACTIVE` + валидный `https`, порядок по `instance` (`Ordinal`) |
| `src/tests/DataCluster.AdminPanel.UnitTests/WorkerManagementParserTests.cs` | create | 2 | 5 тестов парсера и модели ответов |
| `src/tests/DataCluster.AdminPanel.UnitTests/WorkerAddressSelectorTests.cs` | create | 2 | 3 теста выбора адреса/failover |
| `src/DataCluster.AdminPanel.Api/Operations/WorkerCommands.cs` | modify | 3 | Команды: `PutCountAsync`, `GetWorkersAsync`, `PostServerCertAsync`, `GetServerCertAsync`, `GetActiveAddressesAsync` |
| `src/DataCluster.AdminPanel.Api/Operations/WorkerManagementDtos.cs` | create | 3 | Response-DTO панели с `[JsonPropertyName]` в `snake_case` для 5 эндпоинтов |
| `src/DataCluster.AdminPanel.Api/Operations/OperationsModule.cs` | modify | 3 | 5 маршрутов панели, валидация `count`, проброс кодов агента |
| `src/DataCluster.AdminPanel.Api/Program.cs` | modify | 3 | DI: `Channel1WorkerClient`, `IChannel1WorkerClient`, `WorkerAddressSelector` |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeAdminPanelBackend.cs` | modify | 3 | Состояние 4 новых маршрутов фейка, статусы, тела ответов |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs` | modify | 3 | 4 новых маршрута `/api/admin-panel/workers/{type}*` + проверка клиентского серта |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerManagementIntegrationTests.cs` | create | 3 | 4 интеграционных теста панели + канала 1 |
| `frontend/src/api/dto.ts` | modify | 4 | DTO воркеров, сертов, адресов |
| `frontend/src/api/queries.ts` | modify | 4 | 5 функций вызовов API панели |
| `frontend/src/utils/workerManagement.ts` | create | 4 | `parseCountInput`, `certSummary` (разные семантики POST/GET) |
| `frontend/src/utils/workerManagement.test.ts` | create | 4 | 4 теста чистых функций UI |
| `frontend/src/pages/WorkersPage.tsx` | modify | 4 | Секция «Управление воркерами», таблицы и кнопки |
| `docs/superpowers/2026-12-20-datacluster-s3worker/stage-12/review.md` | create/overwrite | 5 | Отчёт ревью кода/этапа (НЕ коммитить, удалить после приёмки) |

Не трогать: `PanelKeyPrefixes.All` (не добавлять координационные ключи), `arch/etcdnode/**`, `src/DataCluster.EtcdNode.*`, `src/DataCluster.S3Worker.*`, `deploy/**`, `docker/**`, `README.md`, `memory.md`, `lead-log.md`, файлы этапов 1–7/13.

## Таблица «спека → задача»

| Источник (спека/канон) | Требование | Задача |
|---|---|---|
| §1.2, §2.4, §3.1, §8 этап 12 | Панель → EtcdNode (канал 1), без прямого доступа к etcd, mTLS CN `adminpanel` | 1, 2, 3 |
| §3.2 | `PUT /api/admin-panel/workers/{type}/count`: `{"count":N}`, 400/404/409/503 | 1, 2, 3 |
| §3.1, §3.2, §4.4, §8 этап 12 | `GET /api/admin-panel/workers/{type}`: адреса/статус/`leader` по давности отметки, сортировка `Ordinal` | 1, 2, 3 |
| §3.1, §3.2, §5.4 | `POST`/`GET /api/admin-panel/workers/{type}/server-cert`: по-контейнерные факты, идемпотентность, `generated=true` при пустом `items` | 1, 2, 3, 4 |
| §3.1 | Выбор адреса живого воркера с failover по списку из канала 1 | 1, 2, 3 |
| §5.2, §5.5 | Главный CA никуда не отдаётся; закрытые ключи не попадают в ответы/логи; mTLS CN `adminpanel` | 1, 2, 3, 4 |
| §7 «покрытия», §8 этап 12 | Изоляция: адреса/статус не из etcd, чужой CN/section отклоняются | 1, 3 |
| §7, `AGENTS.md`, `TESTS.md` | Гейты: Release → юнит-серии → E2ePrepare → интеграционные серии → приёмка панели | 5 |

## Порядок и параллельность задач

```
Задача 1 (канон arch/adminpanel/**, spec-first)
   ├── Задача 2 (Core + Etcd + unit-тесты)  ──► Задача 3 (Api + интеграционные тесты)
   └── Задача 4 (frontend + vitest)                    │
                                                       ▼
                                          Задача 5 (ревью этапа и гейты)
```

- Задача 1 выполняется строго первой и принимается ревью до старта задач 2–4 (А2: канон до кода).
- После задачи 1 задачи 2 и 4 **могут идти параллельно** (пересечений по файлам нет: `src/DataCluster.AdminPanel.{Core,Etcd}/` + `UnitTests` против `frontend/`).
- Задача 3 **после задачи 2** (consumes `IChannel1WorkerClient`, `WorkerAddressSelector`, модели); по файлам не пересекается с задачей 4.
- Тяжёлые прогоны (Release-сборка, `DataCluster.E2ePrepare`, интеграционные серии, приёмка панели) — строго по очереди, один в момент времени; лёгкие юнит-тесты допустимы параллельно.

---

## Задачи

### Задача 1: Канон `arch/adminpanel/**` под управление воркерами и сертами (spec-first)

**Files:**
- Modify: `arch/adminpanel/README.md` (§3), `arch/adminpanel/01-architecture.md` (§1–§3, §7), `arch/adminpanel/02-etcd-contract.md` (§1, §5–§7), `arch/adminpanel/03-panels.md` (§1–§3, §5)
- Create: `arch/adminpanel/processes/m-worker-address-failover.md`, `arch/adminpanel/processes/n-worker-server-cert-ui.md`

**Interfaces:**
- Consumes: `arch/etcdnode/07-api.md` §2 (форматы/коды 4 операций канала 1), `09-api-sections.md` §2/§5/§7 (CN `adminpanel`, redaction, главный CA), `processes/enums.md` §9–§10 (типы и статусы), `processes/j-worker-coordination.md` §3, `processes/k-worker-server-cert.md` §2–§3; `arch/adminpanel/01-architecture.md` §6/§8 (mTLS-материал из env).
- Produces: канонический контракт 5 эндпоинтов панели и двух процессов, по которому пишутся задачи 2–4.

**Шаги:**
- [ ] **Шаг 1.** В `README.md` §3 заменить «выпуск, загрузка и удаление сертов в панели нет» на «панель запрашивает генерацию и проверку серверных сертов воркеров через канал 1 и отображает только по-контейнерные факты; главный CA и закрытые ключи не отдаются»; добавить «канал 1: задание количества по типам, получение адресов/статуса воркеров, выбор адреса с failover»; из списка «Вне границ» (`arch/adminpanel/README.md:43-45`) убрать «выпуск/загрузка/удаление сертов», оставив вне границ редактирование `/settings/**` из UI, S3-раздел и локальный dev-стенд панели (загрузка/удаление сертов в панели по-прежнему нет).
- [ ] **Шаг 2.** В `01-architecture.md` §1 добавить поток `Browser → SPA → REST → WorkerCommands → IChannel1WorkerClient → IWorkerApiGateway → EtcdNode /api/admin-panel/workers/{type}*` и `WorkerAddressSelector` (только `ACTIVE` из ответа канала 1, для канала 2); §2 – роль `Channel1WorkerClient`/парсера/селектора; §3 – явно: `EtcdSnapshot` не содержит адресов/статуса воркеров, источник — канал 1; §7 – строка отказа канала 1 (503, cookie-сессия сохраняется, алерт `worker-api-unreachable` не меняется); в `01-architecture.md:17-18` заменить «API не ходит в EtcdNode API на каждый пользовательский запрос: только текущий снапшот; отказ API не роняет UI» на «кроме 5 эндпоинтов канала 1, которые обращаются к EtcdNode on-demand на каждый запрос; при отказе канала 1 эти эндпоинты отдают 503, cookie-сессия сохраняется, снапшот не меняется».
- [ ] **Шаг 3.** В `02-etcd-contract.md` §1 добавить: «Адреса и статус воркеров панель не читает из etcd и не добавляет `/workers/coordination/**`, `/workers/counts/**` в `PanelKeyPrefixes.All`»; §5 – канал 1 не заменяет discovery агентов; §6 – таблица 5 действий панели → путь панели → прокси `/api/admin-panel/workers/{type}*` (со ссылкой на `../etcdnode/07-api.md` §2, тела не дублировать): `PUT /api/workers/{type}/count` → `PUT /api/admin-panel/workers/{type}/count`, `GET /api/workers/{type}` → `GET /api/admin-panel/workers/{type}`, `POST /api/workers/{type}/server-cert` → `POST /api/admin-panel/workers/{type}/server-cert`, `GET /api/workers/{type}/server-cert` → `GET /api/admin-panel/workers/{type}/server-cert`, `GET /api/workers/{type}/active-addresses` → `GET /api/admin-panel/workers/{type}`; в `02-etcd-contract.md:152-153` заменить «Выпуска, загрузки и удаления сертов в панели нет: выпуск — зона EtcdNode ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1).» на «выпуск серверных сертов воркеров по контейнерам вызывается из панели через канал 1; загрузка/удаление сертов в панели нет, выпуск выполняет EtcdNode»; в `02-etcd-contract.md:149` и `03-panels.md:24-25` уточнить «отдельного эндпоинта нет» как «отдельного эндпоинта проверки сертов клиентов/целевых сертов по `keys` нет; проверка серверных сертов воркеров — `GET /api/workers/{type}/server-cert`»; §7 – строки «невалидный ответ канала 1 / 404 неизвестный тип / 409 гвард кворума / 503 etcd или не-лидер».
- [ ] **Шаг 4.** В `03-panels.md` §1 добавить 5 строк эндпоинтов (таблица ниже), §2 — DTO `WorkerCountResponse`, `WorkerAddressStatusItem`, `WorkerServerCertItem`, `WorkerServerCertBatch`, `ActiveWorkerAddressItem`, §3 — секцию «Управление воркерами» на странице «Воркеры» с явной оговоркой «закрытый ключ и главный CA не отдаются»; в блоке «Серты» (`arch/adminpanel/03-panels.md:60-63`) заменить «кнопок «Сгенерировать», «Загрузить», «Убрать сертификат» нет — выпуск сертов не входит в панель» на «кнопок «Загрузить», «Убрать сертификат» нет; выпуск серверных сертов воркеров по контейнерам из панели («Сгенерировать» через канал 1); закрытый ключ и главный CA не отдаются»; §5 — убрать надпись «серты не выпускаются из панели», заменить на «Выпуск серверных сертов воркеров — по контейнерам, из панели; закрытый ключ и главный CA не отдаются». В §3 добавить ссылки на оба новых процесса (непосредственные дети).
- [ ] **Шаг 5.** Создать `processes/m-worker-address-failover.md` (уровень 4, родитель `../03-panels.md`, сосед `../02-etcd-contract.md`): единственная таблица всех состояний выбора (`ADDRESSES_EMPTY`, `NO_ACTIVE`, `ACTIVE_ORDERED`, `ADDRESS_SELECTED`, `CHANNEL1_UNAVAILABLE`) с описанием каждого и переходы; правила: источник только `GET /api/admin-panel/workers/{type}` (канал 1), отбор `status == ACTIVE` (статусы по канону EtcdNode, файл `arch/etcdnode/processes/enums.md` §10 приведён в тексте, ссылка вне иерархии не ставится), адрес — абсолютный `https`-URL с хостом, порядок по `instance` (`Ordinal`), `STALE`/`UNREACHABLE` не допускаются, пустой список/503 → 503 панели, без кэша и без обращения к etcd, без хардкода адресов/портов.
- [ ] **Шаг 6.** Создать `processes/n-worker-server-cert-ui.md` (уровень 4, родитель `../03-panels.md`): единственная таблица всех состояний (`CERT_CHECK_OK_ALL`, `CERT_CHECK_MISSING`, `CERT_GENERATED`, `CERT_IDEMPOTENT`, `CERT_UNAVAILABLE`) с описанием каждого и переходы; правила: POST/GET через канал 1, `items` по контейнерам, `generated` сверху = «был выпуск» (POST) / «все обеспечены, `true` при пустом `items`» (GET), `updated_unix` отсутствует при `generated=false` (GET), сортировка `Ordinal`, 404/503 → ответ панели, главный CA (`client_ca_pem`/`client_ca_key_pem`) и `key_pem` не отдаются ни в API, ни в UI, ни в логи; mTLS CN `adminpanel`.
- [ ] **Шаг 7 (проверка канона, без запуска команд).** Прочитать 4 изменённых и 2 новых файла: проверить иерархию ссылок (уровень 2 → 3, уровень 3 → 4, уровень 4 → 3/4), отсутствие дублирования форматов из `arch/etcdnode/07-api.md` (только ссылки), наличие таблиц всех состояний в обоих новых процессах.
- [ ] **Шаг 8 (коммит, до старта задач 2–4).** `git add arch/adminpanel/README.md arch/adminpanel/01-architecture.md arch/adminpanel/02-etcd-contract.md arch/adminpanel/03-panels.md arch/adminpanel/processes/m-worker-address-failover.md arch/adminpanel/processes/n-worker-server-cert-ui.md`, `git commit -m "Этап 12: канон панели для управления воркерами и сертами"`.

**Контракт эндпоинтов панели (канон задачи 1, реализуется задачами 2–4):**

| Метод+путь панели | Прокси канала 1 | Ответ панели | Коды |
|---|---|---|---|
| `PUT /api/workers/{type}/count` | `PUT /api/admin-panel/workers/{type}/count` | `{"type":"<type>","count":N}` | 200 / 400 / 404 / 409 / 503 |
| `GET /api/workers/{type}` | `GET /api/admin-panel/workers/{type}` | `{"items":[{"instance","address","status","leader","last_seen_unix"}]}` | 200 / 404 / 503 |
| `POST /api/workers/{type}/server-cert` | `POST /api/admin-panel/workers/{type}/server-cert` | `{"type","generated","items":[{"instance","generated","updated_unix"}]}` | 200 / 404 / 503 |
| `GET /api/workers/{type}/server-cert` | `GET /api/admin-panel/workers/{type}/server-cert` | `{"type","generated","items":[{"instance","generated","updated_unix"?}]}` | 200 / 404 / 503 |
| `GET /api/workers/{type}/active-addresses` | `GET /api/admin-panel/workers/{type}` | `{"items":[{"instance","address"}]}` — только `ACTIVE`, порядок `Ordinal` | 200 / 404 / 503 |

Все 5 эндпоинтов требуют cookie-сессию (401 без неё). Валидация `type` панелью — по реестру `arch/etcdnode/processes/enums.md` §9 (`etcdnode`, `s3worker`), 404 при неизвестном типе; `count` — целое ≥ 0, 400 при невалидном теле.

**Критерий готовности задачи 1:** ревью `stage-12/review.md` без замечаний; `grep -n "не выпускаются из панели" arch/adminpanel/03-panels.md` → 0 совпадений; в `arch/adminpanel/02-etcd-contract.md` нет `/workers/coordination/` в списке читаемых префиксов; оба новых файла содержат таблицы всех состояний и переходы.

---

### Задача 2: Клиент канала 1, парсеры и выбор адреса с failover (Core + Etcd, TDD)

**Files:**
- Create: `src/DataCluster.AdminPanel.Core/WorkerManagementModels.cs`
- Create: `src/DataCluster.AdminPanel.Etcd/Api/Channel1WorkerModels.cs`
- Create: `src/DataCluster.AdminPanel.Etcd/Api/Channel1WorkerParser.cs`
- Create: `src/DataCluster.AdminPanel.Etcd/Workers/WorkerAddressSelector.cs`
- Test: `src/tests/DataCluster.AdminPanel.UnitTests/WorkerManagementParserTests.cs`, `src/tests/DataCluster.AdminPanel.UnitTests/WorkerAddressSelectorTests.cs`

**Interfaces:**
- Consumes: `IWorkerApiGateway.SendAsync(HttpMethod, string, object?, string?, CancellationToken)` → `WorkerApiResult(int StatusCode, string? Body)`, `WorkerApiUnavailableException` (`src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs:4-18`); форматы канала 1 из `arch/etcdnode/07-api.md` §2.
- Produces (используются задачей 3):
  - `public static class WorkerTypes { public static IReadOnlySet<string> Known { get; } }` («etcdnode», «s3worker»);
  - `public enum WorkerAddressStatus { Active, Stale, Unreachable }`;
  - `public sealed record WorkerAddressStatusItem(string Instance, string Address, WorkerAddressStatus Status, bool Leader, long LastSeenUnix)`;
  - `public sealed record WorkerCountInfo(string Type, long Count)`;
  - `public sealed record WorkerServerCertItem(string Instance, bool Generated, long? UpdatedUnix)`;
  - `public sealed record WorkerServerCertBatch(string Type, bool Generated, IReadOnlyList<WorkerServerCertItem> Items)`;
  - `public sealed record ActiveWorkerAddress(string Instance, string Address)`;
  - `public interface IChannel1WorkerClient` с методами `Task<WorkerCountInfo> PutCountAsync(string type, long count, CancellationToken ct)`, `Task<IReadOnlyList<WorkerAddressStatusItem>> GetWorkersAsync(string type, CancellationToken ct)`, `Task<WorkerServerCertBatch> PostServerCertAsync(string type, CancellationToken ct)`, `Task<WorkerServerCertBatch> GetServerCertAsync(string type, CancellationToken ct)`;
  - `public sealed class Channel1AgentException(int StatusCode, string Body) : Exception` (не-2xx от агента канала 1; определён в `Channel1WorkerModels.cs`, слой `Etcd` не зависит от `Api`); `public sealed class Channel1WorkerClient(IWorkerApiGateway gateway) : IChannel1WorkerClient` (бросает `Channel1AgentException` при 400/404/409/503 агента, `WorkerApiUnavailableException` при сетевом сбое и `Channel1ResponseFormatException` при невалидном теле — оба ведут к 503 панели);
   - `public static class Channel1WorkerParser` (методы `ParseCount`, `ParseWorkers`, `ParseServerCert`; `Channel1ResponseFormatException` объявлен в `Channel1WorkerModels.cs`, парсер его выбрасывает);
  - `public sealed class WorkerAddressSelector` с `IReadOnlyList<ActiveWorkerAddress> Select(IEnumerable<WorkerAddressStatusItem> items)` и `ActiveWorkerAddress? FirstOrDefault(IEnumerable<WorkerAddressStatusItem> items)`.

- [ ] **Шаг 1 (красная фаза — тесты).** Создать `WorkerManagementParserTests.cs` (5 `[Fact]`):
  1. `ParseWorkers_ReadsAllFields_AndSortsByInstanceOrdinal` — вход `{"items":[{"instance":"b","address":"https://s3worker-b:8080","status":"ACTIVE","leader":false,"last_seen_unix":10},{"instance":"A","address":"https://s3worker-a:8080","status":"STALE","leader":true,"last_seen_unix":5}]}` → ожидаемо порядок `A`(`Stale`,`Leader=true`), `b`(`Active`,`Leader=false`), `LastSeenUnix` 5/10; неизвестные поля в JSON игнорируются.
  2. `ParseWorkers_AcceptsEmptyItems` — `{"items":[]}` → пустой список, исключений нет.
  3. `ParseWorkers_RejectsUnknownStatusAndNonHttpsAddress` — `status:"ALIVE"` → `Channel1ResponseFormatException`; `address:"http://s3worker:8080"` → `Channel1ResponseFormatException`.
  4. `ParseServerCert_GetWithEmptyItemsHasGeneratedTrue_AndOmitsUpdatedUnixWhenFalse` — `{"type":"s3worker","generated":true,"items":[]}` → `Generated=true`, `Items` пуст; `{"type":"s3worker","generated":false,"items":[{"instance":"i1","generated":false}]}` → `UpdatedUnix == null`.
  5. `ParseCount_RejectsNegativeOrFractional` — `{"type":"s3worker","count":-1}` и `{"type":"s3worker","count":1.5}` → `Channel1ResponseFormatException`; `{"type":"s3worker","count":0}` → `Count == 0`.
  Создать `WorkerAddressSelectorTests.cs` (3 `[Fact]`):
  6. `Select_KeepsOnlyActiveHttpsAddresses_InOrdinalOrder` — `ACTIVE` b/a, `STALE` c, `UNREACHABLE` d → `[a, b]`, `FirstOrDefault` = a.
  7. `Select_ReturnsEmpty_WhenNoActiveItems` — только `STALE`/`UNREACHABLE`/пустой список → пусто, `FirstOrDefault` = `null`.
  8. `Select_SkipsInvalidHttpsUrl_EvenWhenActive` — `ACTIVE` с `address:"https://"` → пропускается, валидный остаётся.
- [ ] **Шаг 2 (красная фаза — ожидаемое падение).** Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo` → **FAIL** `CS0246`: типы `Channel1WorkerParser`, `WorkerAddressSelector`, `WorkerAddressStatusItem`, `WorkerServerCertBatch` не найдены (перечисление/парсер ещё не созданы). Зафиксировать вывод в `stage-12/logs/`.
- [ ] **Шаг 3 (зелёная фаза — минимальная реализация).** Создать 4 файла: модели с whitelist полей (`WorkerManagementModels.cs`), `Channel1WorkerModels.cs` (`IChannel1WorkerClient`, `Channel1AgentException`, `Channel1WorkerClient` — вызовы `gateway.SendAsync` с путями `/api/admin-panel/workers/{Uri.EscapeDataString(type)}...`, `requestedBy: null`, `Channel1AgentException` при статусе ≥ 400, `Channel1ResponseFormatException` при пустом/невалидном теле), `Channel1WorkerParser` (`JsonDocument`, `ValueKind == Number && TryGetInt64`, `Uri.TryCreate(..., UriKind.Absolute)` + `Scheme == https` + непустой `Host`, `Ordinal`-сортировка, `status` из `WorkerAddressStatus` по canon enums §10), `WorkerAddressSelector` (чистая функция, без HTTP/etcd). В логах не печатать тела ответов и секреты.
- [ ] **Шаг 4 (зелёная фаза — проверка).** Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo` → **EXIT=0**; тесты: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo` → **Passed!**, `Failed: 0`, `Skipped` отсутствует, число пройденных = базовое + 8.
- [ ] **Шаг 5 (коммит).** `git add` 6 файлов задачи, `git commit -m "Этап 12: клиент канала 1 и выбор адреса воркера"`.

---

### Задача 3: Эндпоинты панели и интеграция с каналом 1 (Api, TDD)

**Files:**
- Modify: `src/DataCluster.AdminPanel.Api/Operations/WorkerCommands.cs`, `src/DataCluster.AdminPanel.Api/Operations/OperationsModule.cs`, `src/DataCluster.AdminPanel.Api/Program.cs`
- Create: `src/DataCluster.AdminPanel.Api/Operations/WorkerManagementDtos.cs`
- Modify: `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeAdminPanelBackend.cs`, `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs`
- Test: `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerManagementIntegrationTests.cs`

**Interfaces:**
- Consumes: `IChannel1WorkerClient`, `WorkerAddressSelector`, `WorkerTypes`, модели из задачи 2; `PanelFactory`, `EtcdContainerFixture`, `FakeEtcdNodeAgent`, `FakeAdminPanelBackend` (`src/tests/DataCluster.AdminPanel.IntegrationTests/`).
- Produces: 5 эндпоинтов панели из таблицы задачи 1; `WorkerCommands` methods `PutCountAsync`, `GetWorkersAsync`, `PostServerCertAsync`, `GetServerCertAsync`, `GetActiveAddressesAsync`; response-DTO в `WorkerManagementDtos.cs` с `[JsonPropertyName]` в `snake_case`: `WorkerCountResponseDto(string Type, long Count)`, `WorkerAddressStatusItemDto(string Instance, string Address, string Status, bool Leader, long LastSeenUnix)` (`Status` = `WorkerAddressStatus.ToString().ToUpperInvariant()`), `WorkerAddressesResponseDto(IReadOnlyList<WorkerAddressStatusItemDto> Items)`, `WorkerServerCertItemDto(string Instance, bool Generated, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? UpdatedUnix)`, `WorkerServerCertResponseDto(string Type, bool Generated, IReadOnlyList<WorkerServerCertItemDto> Items)`, `ActiveWorkerAddressDto(string Instance, string Address)`, `ActiveWorkerAddressesResponseDto(IReadOnlyList<ActiveWorkerAddressDto> Items)`.

- [ ] **Шаг 1 (красная фаза — тесты и фейк).** Расширить `FakeAdminPanelBackend` полями `WorkersJson`, `WorkersStatus`, `ServerCertPostJson`, `ServerCertGetJson`, `ServerCertStatus`, `CountPutStatus`, `WorkerCountBodies` (ConcurrentBag<string>), `WorkerRoutes` (ConcurrentBag<string>); дефолты: `WorkersJson = "{\"items\":[]}"`, `ServerCertGetJson = "{\"type\":\"s3worker\",\"generated\":true,\"items\":[]}"`, `CountPutStatus = 200`. В `FakeEtcdNodeAgent.StartAsync` добавить 4 маршрута (`PUT /api/admin-panel/workers/{type}/count`, `GET /api/admin-panel/workers/{type}`, `POST|GET /api/admin-panel/workers/{type}/server-cert`) с проверкой `context.Connection.ClientCertificate is not null` (иначе 401), записью маршрута и тела, возвратом соответствующего статуса/тела из бэкенда. Создать `WorkerManagementIntegrationTests.cs` (4 `[Fact]`, каждый в `try { ... } catch { fixture.MarkFailed(); throw; }` с шаблоном `await using var agent = await FakeEtcdNodeAgent.StartAsync(fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys)); await using var factory = new PanelFactory(agent.Url, fixture); var ct = TestContext.Current.CancellationToken; await factory.EnsureRefreshedAsync(ct); using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });` + `POST /api/auth/login`):
  1. `PutWorkerCount_ProxiesToChannel1_AndPreservesAgentStatusCodes` — `PUT /api/workers/s3worker/count {"count":2}` → 200 `{"type":"s3worker","count":2}`, `agent.AdminPanel.WorkerRoutes` содержит `PUT /api/admin-panel/workers/s3worker/count`, `WorkerCountBodies` = `{"count":2}`; `{"count":-1}` → 400 без вызова агента; `PUT /api/workers/unknown/count {"count":1}` → 404; при `CountPutStatus = 409` → 409, при `503` → 503.
  2. `GetWorkersAndActiveAddresses_ComeFromChannel1Only` — `WorkersJson` с 4 элементами в перемешанном порядке (`ACTIVE` `s3worker-b`, `ACTIVE` `s3worker-a`, `STALE` `s3worker-c`, `UNREACHABLE` `s3worker-d`); `GET /api/workers/s3worker` → 200 с 4 элементами, отсортированными по `instance` (`Ordinal`): `s3worker-a`, `s3worker-b`, `s3worker-c`, `s3worker-d`; `GET /api/workers/s3worker/active-addresses` → 200 ровно 2 элемента `[s3worker-a, s3worker-b]`; `agent.AdminPanel.KeyRequests` не содержит ни одного запроса с `/workers/coordination/` или `/workers/counts/`; `GET /api/workers/unknown` → 404.
  3. `ServerCertEndpoints_ExposeGenerationFactsOnly_AndEmptyItemsGeneratedTrue` — `GET /api/workers/s3worker/server-cert` с дефолтным пустым `items` → 200 `generated:true`, `items:[]`, в теле нет `client_ca_pem`, `client_ca_key_pem`, `key_pem`, `cert_pem`; `POST` с `items:[{"instance":"s3worker-a","generated":true,"updated_unix":1759330000}]` → 200 факты по контейнеру; при `ServerCertStatus = 503` оба → 503; `GET /api/workers/unknown/server-cert` → 404.
  4. `Channel1Unavailable_Returns503_WithoutDroppingCookieSession` — `discovery.Replace([])` (через `factory.Services.GetRequiredService<IDiscoveryStore>()`) → `PUT /api/workers/s3worker/count`, `GET /api/workers/s3worker`, `POST/GET .../server-cert` → 503, а `GET /api/auth/me` → 200 (сессия жива).
- [ ] **Шаг 2 (красная фаза — ожидаемое падение).** Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --nologo` → **EXIT=0** (фейк и тесты компилируются); тесты: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerManagementIntegrationTests"` → **FAIL**: `Expected HttpStatusCode.OK, found NotFound` на тестах 1–3 и `Expected HttpStatusCode.ServiceUnavailable, found NotFound` на тесте 4 — маршруты `/api/workers/{type}*` ещё не замаплены, fallback `Program.cs:122-123` отдаёт 404. Зафиксировать лог в `stage-12/logs/`.
- [ ] **Шаг 3 (зелёная фаза — минимальная реализация).** Создать `WorkerManagementDtos.cs` с response-DTO из раздела «Interfaces» (поля `snake_case` через `[JsonPropertyName]`, `updated_unix` с `JsonIgnoreCondition.WhenWritingNull`). В `Program.cs` зарегистрировать `builder.Services.AddSingleton<Channel1WorkerClient>(); AddSingleton<IChannel1WorkerClient>(sp => sp.GetRequiredService<Channel1WorkerClient>()); AddSingleton<WorkerAddressSelector>();` (в блоке рядом с `WorkerCommands`, `Program.cs:70-71`). В `WorkerCommands.cs` добавить 5 методов, возвращающих эти DTO: `Channel1AgentException` преобразуется в `Result<...>.Failed(new WorkerProblemDetails(e.StatusCode, e.Body))`, `WorkerApiUnavailableException`/`Channel1ResponseFormatException` — в `Result<...>.Failed(e)`; для `active-addresses` вызывать `GetWorkersAsync` + `WorkerAddressSelector.Select(...)`. Порядок элементов — по `instance` (`Ordinal`). В `OperationsModule.cs` замапить 5 маршрутов: `PUT /api/workers/{type}/count` (валидация `type` через `WorkerTypes.Known.Contains` → 404, `count` из `JsonElement` `Number`/`TryGetInt64`/`>= 0` → 400, затем `PutCountAsync`), `GET /api/workers/{type}`, `POST /api/workers/{type}/server-cert`, `GET /api/workers/{type}/server-cert`, `GET /api/workers/{type}/active-addresses`; в `Error(...)` добавить ветку `Channel1ResponseFormatException → 503` (не распечатывать тело ответа в detail).
- [ ] **Шаг 4 (зелёная фаза — проверка).** Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.AdminPanel.IntegrationTests -c Release --nologo` → **EXIT=0**; тесты: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerManagementIntegrationTests"` → **Passed!**, `Failed: 0`, `Skipped` отсутствует, число пройденных = базовое + 4; затем полная серия `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo` → **Passed!**, `Failed: 0`, `Skipped` отсутствует.
- [ ] **Шаг 5 (коммит).** `git add` 7 файлов задачи (`WorkerCommands.cs`, `WorkerManagementDtos.cs`, `OperationsModule.cs`, `Program.cs`, `FakeAdminPanelBackend.cs`, `FakeEtcdNodeAgent.cs`, `WorkerManagementIntegrationTests.cs`), `git commit -m "Этап 12: REST API управления воркерами и сертами панели"`.

---

### Задача 4: SPA — управление воркерами и отображение фактов сертов (TDD)

**Files:**
- Modify: `frontend/src/api/dto.ts`, `frontend/src/api/queries.ts`, `frontend/src/pages/WorkersPage.tsx`
- Create: `frontend/src/utils/workerManagement.ts`, `frontend/src/utils/workerManagement.test.ts`

**Interfaces:**
- Consumes: 5 эндпоинтов из таблицы задачи 1; `apiFetch` (`frontend/src/api/client.ts:49`); `useWorkers` (`queries.ts:24`).
- Produces: `parseCountInput(raw: string): number | null`, `certSummary(response: WorkerServerCertResponseDto, mode: 'get' | 'post'): string`, функции `putWorkerCount`, `getWorkerAddresses`, `getActiveWorkerAddresses`, `getWorkerServerCert`, `postWorkerServerCert`.

- [ ] **Шаг 1 (красная фаза — тесты).** Создать `frontend/src/utils/workerManagement.test.ts` (4 `it`):
  1. `parseCountInput` принимает `"0"`, `"3"` → `0`, `3`; отклоняет `""`, `"-1"`, `"1.5"`, `"abc"`, `"9007199254740992"` → `null`.
  2. `certSummary(get, generated:true, items:[])` → `"все контейнеры обеспечены сертами"`.
  3. `certSummary(get, generated:false, items:[{generated:false}])` → `"требуется генерация"`, а `certSummary(post, generated:true, items:[{generated:true,updated_unix:...}])` → `"выпущено >=1 серта"` (разные семантики POST/GET не смешиваются).
  4. `parseCountInput` нормализует пробелы (`" 2 " → 2`).
- [ ] **Шаг 2 (красная фаза — ожидаемое падение).** В `frontend`: `npm run test` → **FAIL** `Cannot find module './workerManagement'` (Vitest не резолвит модуль), 4 теста failed. Зафиксировать вывод в `stage-12/logs/`.
- [ ] **Шаг 3 (зелёная фаза — минимальная реализация).** Создать `workerManagement.ts` (`parseCountInput`: `trim`, `/^\d+$/`, `Number.isSafeInteger`, `>= 0`, иначе `null`; `certSummary`: термины по канону `processes/n-worker-server-cert-ui.md`). В `dto.ts` добавить `WorkerType = 'etcdnode' | 's3worker'`, `WorkerCountResponseDto`, `WorkerAddressStatusItemDto`, `WorkerServerCertItemDto`, `WorkerServerCertResponseDto`, `ActiveWorkerAddressItemDto` (все `snake_case` поля совпадают с ответом панели). В `queries.ts` добавить 5 функций через `apiFetch` с `assertSameOriginRelativePath` (relative paths только). В `WorkersPage.tsx` добавить секцию «Управление воркерами»: для каждого типа `['etcdnode','s3worker']` — поле количества + кнопка «Задать количество» (`putWorkerCount`, затем инвалидация corresponding query), таблица `instance/address/status/leader/last_seen_unix` (`getWorkerAddresses`), кнопки «Проверить серты» (`getWorkerServerCert`) и «Сгенерировать серты» (`postWorkerServerCert`), таблица по-контейнерных фактов (`instance`, `generated`, `updated_unix`), строка «закрытый ключ и главный CA не отдаются»; убрать текст «Серты не выпускаются из панели»; ошибки 400/404/409/503 показывать в `<Alert color="red">`, не сбрасывая сессию.
- [ ] **Шаг 4 (зелёная фаза — проверка).** В `frontend` отдельными командами: `npm run test` → **Passed** 4 новых + все существующие, `Failed: 0`; `npm run typecheck` → **EXIT=0**; `npm run build` → **EXIT=0** (собранный бандл в `wwwroot` при сборке образа).
- [ ] **Шаг 5 (коммит).** `git add` 5 файлов задачи, `git commit -m "Этап 12: UI управления воркерами и сертификатами"`.

---

### Задача 5: Ревью этапа и гейты приёмки

**Files:**
- Create/overwrite (не коммитить): `docs/superpowers/2026-12-20-datacluster-s3worker/stage-12/review.md`
- Проверяемые файлы: все из задач 1–4.

**Предусловие:** лид подтвердил слот для тяжёлых прогонов (один тяжёлый прогон в момент времени); до подтверждения задача 5 не запускается. `owns3:dev` — внешний образ из `../OwnS3` (предусловие интеграционных серий по `AGENTS.md`).

- [ ] **Шаг 1.** Ревью кода и канона каждой задачи и этапа целиком (отдельный субагент, `stage-12/review.md` перезаписывается по `../../../REVIEW.md` §5); файлы ревью удалить после приёмки, в коммиты не включать.
- [ ] **Шаг 2.** Гейты по порядку из раздела «Измеримые критерии готовности»: Release-сборка → юнит-серии (7 проектов, вкл. панель) → SPA (`npm run test`, `typecheck`, `build`) → `DataCluster.E2ePrepare` (три образа) → интеграционные серии (`AdminPanel`, `EtcdNode`) с own-only зачисткой и телеметрией между ними → приёмочный прогон панели (compose → старт контура → проверки → повторный старт → export → stop → зачистка без остатков). Сборка и тесты — отдельными командами, тесты только `--no-build`, env-префикс при команде, бюджеты не менять, скипов нет.

---

## Измеримые критерии готовности

Все команды запускаются только в фоне, полный вывод — в `stage-12/logs/`, ожидание ≤ 30 с, env-префикс при самой команде. Число `+N` отсчитывается от базового прогона, зафиксированного перед красной фазой соответствующей задачи.

| # | Команда | Ожидаемый результат |
|---|---|---|
| 1 | `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo` | `Build succeeded`, `0 Warning(s)`, `0 Error(s)` (`TreatWarningsAsErrors=true`) |
| 2 | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo` | `Passed!`, `Failed: 0`, нет `Skipped`, число `Passed` = базовое + 8 |
| 3 | По очереди для `p` в `Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel`: `DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo` | Все 7 серий: `Passed!`, `Failed: 0`, нет `Skipped` |
| 4 | `cd frontend && npm run test` (далее `npm run typecheck`, `npm run build` — отдельными командами) | `Test Files` все passed, `Tests` = базовое + 4, `Failed: 0`; `tsc` EXIT=0; `vite build` EXIT=0 |
| 5 | `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` | Завершение с `[PHASE] e2e-prepare: done`, образы `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev` в `docker images`; сборка на хосте, в контейнеры только publish-артефакты |
| 6 | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo` | `Passed!`, `Failed: 0`, нет `Skipped`, число `Passed` = базовое + 4; артефакты `/tmp/datacluster-adminpanel-it-*`, `[PHASE]` при фазе > 60 с |
| 7 | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo` | `Passed!`, `Failed: 0`, нет `Skipped` |
| 8 | После каждой интеграционной серии: `docker ps -a --filter 'name=dcadm-' --format '{{.Names}}'`; `docker network ls --filter 'name=datacluster-test-' --format '{{.Name}}'` | Оба вывода пустые (own-only зачистка, ассерт чистоты в teardown) |
| 9 | Приёмочный прогон панели (по `arch/startup-panel/02-api.md` §2–3, `03-startup-process.md` §3; `<guid>` — уникальный на прогон, пароли подставляет оператор):
  1. `docker compose -f deploy/startup-panel/docker-compose.yml up -d`; `curl -sS -X POST http://127.0.0.1:5080/api/check` → `200`, `docker.ok=true`, оба образа `present=true`;
  2. `curl -sS -X PUT http://127.0.0.1:5080/api/startup -H 'Content-Type: application/json' -d '{"network":"datacluster-contour-<guid>","nodeCount":3,"password":"<пароль панели>","etcdPassword":"<пароль etcd>","tlsMode":"Generate","docker":{"connectionType":"Unix","endpoint":"unix:///var/run/docker.sock"}}'` → `200` с сохранёнными параметрами;
  3. `curl -sS -X POST http://127.0.0.1:5080/api/start` → `202` и `"run":"Running"`; опрос `curl -sS http://127.0.0.1:5080/api/state` до `"run":"Completed"`, 13 шагов `state="Ok"`, `contourAlive=true`;
  4. `curl -sk -c /tmp/datacluster-s12-cookies -X POST https://127.0.0.1:7080/api/auth/login -H 'Content-Type: application/json' -d '{"password":"<пароль панели>"}'` → `204` + cookie;
  5. с `-b /tmp/datacluster-s12-cookies` на `https://127.0.0.1:7080`: `PUT /api/workers/s3worker/count` с `{"count":1}` → `200`; `GET /api/workers/s3worker` → `200`; `GET /api/workers/s3worker/active-addresses` → `200`; `POST /api/workers/s3worker/server-cert` и `GET /api/workers/s3worker/server-cert` → `200`; `GET /api/workers/etcdnode/server-cert` → `200`;
  6. повторный `POST http://127.0.0.1:5080/api/start` → `202` `"run":"Running"`, после опроса `/api/state` до `"run":"Completed"` шаг `already-running` содержит `detail` «уже запущено»;
  7. `curl -sS http://127.0.0.1:5080/api/export -o /tmp/datacluster-s12-<guid>.zip` → `200 application/zip`; `curl -sS -X POST http://127.0.0.1:5080/api/stop` → `200`;
  8. own-only зачистка контейнеров `adminpanel-*`, `etcd-node-*`, `etcd-seed`, их томов и сети `datacluster-contour-<guid>` | На шаге 5 — `200` на всех проверках канала 1, в ответах нет `client_ca_pem`/`client_ca_key_pem`/`key_pem` и `cert_pem`; шаг 6 — «уже запущено»; шаг 7 — ZIP; после шага 8 `docker ps -a --filter 'name=adminpanel-'`, `--filter 'name=etcd-node-'`, `--filter 'name=etcd-seed'` и `docker network ls --filter 'name=datacluster-contour-<guid>'` — пусто |
| 10 | `grep -n "/workers/coordination/\|/workers/counts/" src/DataCluster.AdminPanel.Etcd/Api/PanelKeyPrefixes.cs` | 0 совпадений (адреса/статус не из etcd) |

## Гейты, риски и откат

### Гейты

1. **Spec-first:** задача 1 принята ревью до любой правки кода (А2).
2. **TDD:** каждая кодовая задача имеет зафиксированный красный прогон с конкретной причиной падения перед зелёной реализацией.
3. **Ревью:** отдельный файл `review.md` на план и на код/этап, вердикт «принимается», файлы ревью не коммитятся и удаляются после приёмки.
4. **Гейты приёмки панели/развёртывания:** Release-сборка → юнит-серии (вкл. панель) → `DataCluster.E2ePrepare` (три образа) → интеграционные серии → приёмочный прогон панели; сборка и тесты отдельными командами; тесты `--no-build`; env-префикс; без скипов; бюджеты не менять; тяжёлые прогоны строго по очереди после подтверждения слота лидом.
5. **Изоляция и телеметрия:** own-only имена с GUID, динамические порты, teardown при любом исходе, снятие docker логов/inspect до удаления, артефакты в `/tmp/datacluster-*`, `[PHASE]` при фазе > 60 с, упавшие контейнеры сохраняются для разбора, перезапуск упавших тестов только после анализа логов.

### Риски

| Риск | Последствие | Обнаружение | Митигация |
|---|---|---|---|
| Панель начнёт читать `/workers/coordination/**` через `keys` | Нарушение границы «единственный прямой клиент etcd», адреса не из канала 1 | Критерий 10, тест 2 задачи 3, ревью `PanelKeyPrefixes.All` | Не расширять `PanelKeyPrefixes.All`; тест ассертит отсутствие координационных префиксов в `KeyRequests` |
| Смешаны семантики `generated` в POST и GET | UI покажет «все обеспечены» после выпуска или наоборот | Тесты 2–3 задачи 4, ревью `n-worker-server-cert-ui.md` | Раздельные режимы `certSummary(get|post)` и таблица состояний в каноне |
| Утечка закрытого ключа или главного CA в API/логи | Компрометация CA контура | Тест 3 задачи 3, проверка whitelist полей парсера, ревью | Парсер читает только whitelisted поля; `WorkerProblemDetails` не логирует тело; в ответе только `type/generated/items/updated_unix` |
| Невалидный JSON канала 1 упадёт с 500 или отдаст сырое тело | Утечка секретов / неопределённый статус | Тесты 3, 4, 5 задачи 2; тест 4 задачи 3 | `Channel1ResponseFormatException` → `WorkerApiUnavailableException` → 503 без деталей тела |
| Фейковый агент в интеграционных тестах разойдётся с реальным `ApiModule.cs` | Ложный зелёный тест | Ревью `FakeEtcdNodeAgent` против `arch/etcdnode/07-api.md` §2 | Фейк повторяет 4 маршрута и проверку клиентского серта один-в-один; канон не переписывается |
| Недоступен `owns3:dev` или registry `192.168.0.1:5000` | Интеграционные серии/prepare не пройдут | Первый тяжёлый прогон, fail-fast с подсказкой | Обход только через `/tmp` по правилам доступности ресурсов, без правок репозитория и без подмены результата; при недоступности апстрима — останов и доклад лиду |
| Остаточные контейнеры/сети между сериями | Искажение следующей серии | Критерий 8 | Own-only зачистка после каждой серии; ручная зачистка — только страховочный гейт |

### Откат

- Обратимость кода/канона: каждая задача — отдельный коммит в `feat-s3worker-stage-12`; откат одной задачи — `git revert <commit>` (канон откатывается вместе с кодом той же задачей, порядок отката: задача 3 → 2 → 4 → 1). Миграций БД, удаления данных etcd и изменений `/settings/**` нет.
- Откат приёмочного прогона: `POST /api/stop` (self-stop панели, контур не трогается), затем own-only удаление контейнеров `adminpanel-<i>`, `etcd-node-*`, `etcd-seed`, их томов и сети контура; артефакты `/tmp/datacluster-*` сохраняются до разбора при падении.
- При обнаружении ошибки в `arch/etcdnode/**` при исполнении: канон первичен (А2), остановить задачу и доложить лиду; не править чужой канон «заодно».

## Самопроверка

1. **Покрытие спека:** §3.1 (канал 1, выбор адреса с failover) → задачи 1–3; §3.2 (4 операции) → задачи 1–3; §5.2/§5.4/§5.5 (главный CA, по-контейнерные факты, mTLS CN `adminpanel`) → задачи 1–4; §7/§8 этап 12 → задача 5. Вне объёма (`/settings/**`, S3-раздел) в задачах отсутствует.
2. **Скан на заглушки:** `TBD`, «разобраться по месту», «при необходимости», «примерно» отсутствуют; все пути и сигнатуры конкретны; типы из задач 2–4 согласованы (`WorkerAddressStatusItem`, `WorkerServerCertBatch`, `IChannel1WorkerClient`, `ActiveWorkerAddress`, `WorkerTypes`, `Channel1ResponseFormatException`).
3. **Порядок и параллельность:** задача 1 до кода; 2 ‖ 4; 3 после 2; пересечений по файлам у параллельных задач нет; тяжёлые прогоны по очереди после подтверждения слота лидом.
4. **Непроверено при написании плана:** сборки, тесты, ревью и приёмка не запускались (по заданию); фактические базовые счётчики тестов и доступность docker/registry не измерялись — фиксируются на первом прогоне executor'ом.
