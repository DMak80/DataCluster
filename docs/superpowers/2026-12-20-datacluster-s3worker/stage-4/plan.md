# Этап 4: EtcdNode — серверные серты воркеров (Implementation Plan)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Выпуск дочернего от главного серта (`client_ca_pem` + `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`) серверного серта **отдельно для каждого контейнера воркера** в `/workers/api_tls/servers/<type>/<instance>` (CN/SAN — сетевое имя именно этого контейнера), операции генерации/проверки `POST/GET /api/admin-panel/workers/{type}/server-cert` с фактами по контейнерам, ядро выдачи воркеру по `instance` через mTLS (`POST /api/s3worker/server-cert` в части issuance/redaction) и redaction всех ключей сертов.

**Architecture:** Канон `arch/etcdnode/**` — единственный источник истины; этап 4 владеет точечной правкой общего контракта сертов в `arch/etcdnode/**` **до кода** (spec-first, А2): SAN-набор, путь ключа, автомат K, enums, форматы API, redaction, `11-workers.md` §5. Затем ядро выпуска в `DataCluster.EtcdNode.Core/Tls` + перечисление атрибутированных контейнеров типа (docker-факт), обработчик/маршруты панели в `DataCluster.EtcdNode.App/Api`, затем юнит- и интеграционные тесты. Секция `/api/s3worker/*` целиком (маршрут, обработчик, CN-авторизация, прочие операции) закреплена за этапом 5: этап 4 поставляет только переиспользуемое ядро issuance/redaction и его покрытие.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), управляемый `System.Security.Cryptography` (без P/Invoke), xUnit, Testcontainers, Docker-only контур, etcd v3.5.21 с auth `root`, mTLS.

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (HEAD `e8f91bf`: §3.1, §3.2, §3.3 issuance-часть + канон-фиксация `settings/delete`, §5.4, §7, §8 этап 4); канон `arch/etcdnode/**` — **подлежит точечной правке этапом 4 до кода** (9 файлов карты §2.1).

**База:** worktree `.worktrees/feat-s3worker-stage-4`, ветка `feat-s3worker-stage-4` (HEAD `e8f91bf`; этап 1 канона принят, спеку обновлена решениями «сертификат выпускается для каждого контейнера отдельно» (`74627d5`), `POST /api/s3worker/settings/delete` (`643d388`), `generated=true` при пустом `items` (`dd00649`), атомарным само-выпуском по запросу воркера (`bfd55f9`) и маршрутизацией мутации к лидеру etcd внутри агента (`e8f91bf`)).

## Global Constraints

- Работать ТОЛЬКО в worktree `.worktrees/feat-s3worker-stage-4`; файлы других этапов, worktree и `main` не трогать.
- Канон `arch/` первичен: этап 4 точечно обновляет общий контракт сертов в `arch/etcdnode/**` **до кода** (spec-first, А2); прочие разделы канона этапа 1 не переписывать без необходимости.
- Секция `/api/s3worker/*` целиком — этап 5; этап 4 в её части поставляет ТОЛЬКО ядро issuance/redaction (`WorkerServerCertIssuer` + тесты ядра), не добавляет маршруты/обработчики/CN-логику `/api/s3worker/*`.
- CA (`client_ca_pem` + `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`) хранится только в etcd, используется только EtcdNode, никому не отдаётся; наружу отдаётся только публичный `client_ca_pem` (`ca_pem` ответа `POST /api/s3worker/server-cert`, выдача для доверия по `00-etcd-contract.md` §1).
- Серверный серт воркера — **по экземпляру**: отдельный дочерний серт для каждого атрибутированного контейнера типа, CN и SAN = сетевое имя именно этого контейнера в `/settings/docker/network`, EKU `serverAuth`, срок 3650 дней, подпись `client_ca_key_pem`, `updated_by:"etcdnode"`, запись `/workers/api_tls/servers/<type>/<instance>`; закрытый `key_pem` панели не отдаётся ни в ответах, ни в логи.
- `TreatWarningsAsErrors=true`; .NET 11; P/Invoke (`DllImport`/`LibraryImport`) запрещён; `Directory.Packages.props` и budgets/таймауты без согласования не менять; комментарии и документация по-русски, идентификаторы на английском.
- EtcdNode-код — гейт из трёх серий: Release-сборка → юнит-тесты → `DataCluster.E2ePrepare` → интеграционные серии; сборка и тесты ВСЕГДА двумя ОТДЕЛЬНЫМИ командами, тесты только с `--no-build`, env-префикс при самой команде (не `export`).
- Команды/скрипты — только в фоне (`run_in_background: true`), фиксировать job id, ожидание `job_output` ≤ 30 с, полный вывод команд в файл, логи читать из файла; зачистка контейнеров/томов/сетей после КАЖДОЙ тестовой серии; телеметрия; скипов нет; таймауты ожидания ≤ 30 с; перезапуск упавших тестов для диагностики без согласия запрещён.
- Один файл — один трек: множества файлов задач попарно не пересекаются; общие с этапом 5 файлы (`ApiModule.cs`, `Program.cs`) передаются по очереди (этап 4 → этап 5), не параллельно.
- Что нельзя установить чтением — помечать «не проверено»; открытые вопросы фиксировать без «разумных дефолтов».

## Чек-лист работы планировщика
- [x] Прочитать обязательные документы (`AGENTS.base.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`, worktree `AGENTS.md`, `spec.md`, `draft.md`, канон `arch/etcdnode/**`)
- [x] Таблица «спека → задача» (§3.2, §3.3 issuance, §5, §7, §8)
- [x] Разбивка на задачи, порядок, максимальная параллельность по файлам
- [x] Детализация задач (цель, шаги, файлы, критерии готовности, риски, откат)
- [x] Гейты по `TESTS.md` и `AGENTS.md`
- [x] Проверки статуса / непроверенное / открытые вопросы / пересечения с другими этапами

## 1. Таблица «спека → задача»

| Пункт спеки / канона | Требование этапа 4 | Задача |
|---|---|---|
| §3.1 канал 1, §3.2 | `POST /api/admin-panel/workers/{type}/server-cert`, CN `adminpanel`, ответ `{"type","generated","items":[{"instance","generated","updated_unix"}]}`; `generated` сверху — был ли хотя бы один выпуск; выпуск отдельно для каждого атрибутированного контейнера без валидного серта; 404 неизвестный тип, 503 нет CA/не-лидер/ошибка etcd/docker, повтор идемпотентен | 1, 4, 5 |
| §3.2 | `GET /api/admin-panel/workers/{type}/server-cert`, ответ `{"type","generated","items":[{"instance","generated","updated_unix"?}]}`; `generated` сверху — все ли контейнеры обеспечены сертами; `updated_unix` отсутствует при `generated=false`; 404/503 | 1, 4, 5 |
| §3.2, `08-operability.md` §4 | Метрики `etcdnode_api_operations_total{operation,code}` с `admin-post-worker-server-cert` и `admin-get-worker-server-cert` | 5 |
| §3.3 (часть issuance), `07-api.md` §2, `processes/k-worker-server-cert.md` §1–§3 | Ядро выпуска/проверки/выдачи для `POST /api/s3worker/server-cert` (тело `{"instance":"<id>"}` → `cert_pem`,`key_pem`,`ca_pem`=`client_ca_pem`,`updated_unix` серта **своего** контейнера; при отсутствии серта EtcdNode выпускает его сам и атомарно записывает в etcd txn по отсутствию ключа, отдаёт прочитанный из etcd; запрос принимает обработчик любого живого агента EtcdNode, сам адресующий мутацию клиентскому URL лидера etcd по правилу «Декларация состава» (`07-api.md` §2); 503 — только недоступность etcd; выдача только по mTLS CN `s3worker`) — **только core-логика; маршрут/обработчик/CN — этап 5** | 1, 2, 6 |
| §5.2, `00-etcd-contract.md` §1–§2, `processes/f-api-tls.md` §5 | Главный CA (`client_ca_pem` + `client_ca_key_pem`) только в etcd и только EtcdNode; подпись каждого дочернего серта `client_ca_key_pem`; закрытый CA-материал и каноническая пара никому не отдаются; публичный `client_ca_pem` выдаётся для доверия | 1, 2, 4, 6 |
| §5.4, `00-etcd-contract.md` §1 «Параметры выпуска сертов API», `processes/k-worker-server-cert.md` §2, `processes/enums.md` §13 | Серт **для каждого контейнера отдельно**: CN/SAN = DNS-имя именно этого контейнера в единой сети контура, EKU `serverAuth`, 3650 дней, подпись `client_ca_key_pem`, ключ `/workers/api_tls/servers/<type>/<instance>`, `updated_by:"etcdnode"`; автомат `NOT_GENERATED`/`CA_MISSING`/`GENERATION_FAILED`/`VALID`/`INVALID`/`ISSUED` по экземпляру; панельный POST выполняется лидером под `/etcd/leader` (`07-api.md` §2), выдача воркеру принимается любым живым агентом и адресует txn create-if-absent клиентскому URL лидера etcd, затем читает серт из etcd; перечисление атрибутированных контейнеров типа по docker-факту | 1, 2, 4, 5 |
| §5.5, `09-api-sections.md` §5 | Redaction **всех** ключей `/workers/api_tls/servers/<type>/<instance>` в `POST /api/admin-panel/keys`: удалить `key_pem`, сохранить остальные поля (вкл. `cert_pem`, `updated_unix`); не-JSON-объект → `{"key","error"}` без `value_b64`/`mod_revision`/`version`; главный CA не отдаётся | 1, 3, 6 |
| §7 «Покрытия», «Гейты» | Покрытие EtcdNode: выпуск и выдача серверных сертов воркеров по контейнерам, redaction; Release → юниты → `DataCluster.E2ePrepare` → интеграции; зачистка, телеметрия, без скипов | 2, 3, 5, 6, 7 |
| §3.3 (канон-пункт, **без кода**) | `POST /api/s3worker/settings/delete`, тело `{"prefixes":[...]}`, ответ `{"deleted":<int>}`, точные префиксы строго внутри `/s3/clusters/` и `/s3worker/`, непустой массив, любая невалидная запись → 400 целиком, ошибка etcd → 503; **только фиксация в `arch/etcdnode/**`** (`07-api.md` §2, `00-etcd-contract.md`, `09-api-sections.md` §2, `12-worker-coordination.md` §4), реализация/тесты — этап 5 | **1 (только канон)** |
| §8 этап 4 | «EtcdNode: серверные серты воркеров. Выпуск дочернего от главного серта сертификата для каждого контейнера воркера отдельно, операции генерации/проверки в секции панели, выдача воркеру по mTLS, redaction. [→ 1]» | 1–7 |
| §8 граф | `1 → 4 → 5`; этап 4 не стартует до приёмки этапа 1 (принят, HEAD `e8f91bf`); этап 5 стартует после приёмки этапа 4 | 1–7 |

Границы: §3.2 `PUT .../count` и `GET .../workers/{type}` — этапы 2/3; **`POST /api/s3worker/settings/delete` (реализация и тесты), `POST /api/s3worker/settings`, `.../settings/read`, `.../heartbeat` и маршрут `POST /api/s3worker/server-cert` — этап 5** (этап 4 фиксирует в каноне только контракт `settings/delete`); имплементер `s3worker` и инжект env — этап 6; UI панели — этап 12; redaction `/settings/s3worker/etcd-backup/**` — этап 6 (пересечение по файлу отмечено в §5).

## 2. Структура файлов, порядок и параллельность

### 2.1. Карта файлов по трекам (один файл — один трек)

| Трек / Задача | Файл | Действие | Роль |
|---|---|---|---|
| T1 (канон, spec-first) | `arch/etcdnode/00-etcd-contract.md` | modify | §1–§2: ключ `/workers/api_tls/servers/<type>/<instance>`, канонический SAN = DNS-имя конкретного контейнера, CN `<dnsName>`, EKU `serverAuth`, 3650 дней; границы доменов `/s3/clusters/` и `/s3worker/` для чтения/записи/**удаления** по префиксам (канон `settings/delete`) |
| T1 | `arch/etcdnode/processes/k-worker-server-cert.md` | modify | §1–§3: по-контейнерный автомат K, перечисление атрибутированных контейнеров, `POST` по всем, `GET` по всем, выдача по `instance` |
| T1 | `arch/etcdnode/processes/enums.md` | modify | §13 (вкл. заголовок строки 165): состояния `VALID`/`NOT_GENERATED`/`ISSUED` привязаны к `/workers/api_tls/servers/<type>/<instance>` и DNS-имени контейнера |
| T1 | `arch/etcdnode/processes/f-api-tls.md` | modify | §6 (строка 133): серверные серты воркеров выпускаются в `/workers/api_tls/servers/<type>/<instance>` |
| T1 | `arch/etcdnode/07-api.md` | modify | §2: новые тела/ответы `POST/GET .../server-cert` с `items`, `POST /api/s3worker/server-cert` с `{"instance":"<id>"}` и канон-фиксация `POST /api/s3worker/settings/delete` |
| T1 | `arch/etcdnode/08-operability.md` | modify | §4: уточнение по-контейнерного характера меток `admin-post/get-worker-server-cert`, `s3worker-server-cert` |
| T1 | `arch/etcdnode/09-api-sections.md` | modify | §2: 5 операций `/api/s3worker/*` (вкл. `POST /settings/delete`); §5: redaction всех ключей `/workers/api_tls/servers/<type>/<instance>`; §7: главный CA не отдаётся |
| T1 | `arch/etcdnode/12-worker-coordination.md` | modify | §4: ключи `/s3worker/**` пишутся и **удаляются** только через `/api/s3worker/settings` и `/api/s3worker/settings/delete` |
| T1 | `arch/etcdnode/11-workers.md` | modify | §5: серверный серт в env не инжектируется, доставка по API с `instance` |
| A / T2 (ядро) | `src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs` | modify | `IssueWorkerServer`: CN и SAN = DNS-имя одного контейнера |
| A / T2 | `src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs` | modify | `IsWorkerServer`: CN == `<dnsName>` + SAN + EKU + цепочка к CA |
| A / T2 | `src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs` | modify | `ParseWorkerServer`/`SerializeWorkerServer` для `/workers/api_tls/servers/<type>/<instance>` |
| A / T2 | `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs` | modify | `WorkerServerCertPrefix`, `WorkerServerCertKey(string type, string instance)` |
| A / T2 | `src/DataCluster.EtcdNode.Core/Docker/WorkerContainerLister.cs` | create | перечисление атрибутированных контейнеров типа `(instance, dnsName)` по docker-факту (`IDockerEngine.ListContainersAsync` + метки `11-workers.md` §3) |
| A / T2 | `src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs` | create | процесс K: issuance/валидация/выдача по экземпляру, главный CA, результат без закрытых полей |
| A / T2 | `src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs` | create | юниты ядра и валидации на конкретное DNS-имя |
| A / T2 | `src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs` | create | юниты перечисления атрибутированных контейнеров |
| B / T3 (redaction) | `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` | modify | `TryRedact`: префикс `/workers/api_tls/servers/<type>/` (все экземпляры) |
| B / T3 | `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` | modify | юниты redaction для одного и нескольких `<instance>` |
| C1 / T4 (обработчик + DI) | `src/DataCluster.EtcdNode.App/Api/Operations/WorkerServerCertHandler.cs` | create | `POST`/`GET` панели по всем контейнерам, проверка типа и лидера, mapped-ошибки |
| C1 / T4 | `src/DataCluster.EtcdNode.App/Program.cs` | modify | DI: `WorkerContainerLister`, `WorkerServerCertIssuer`, `WorkerServerCertHandler` |
| C1 / T4 | `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs` | create | юниты обработчика |
| C2 / T5 (маршруты) | `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | modify | 2 маршрута панели + метрики `admin-post/get-worker-server-cert` |
| C2 / T5 | `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs` | create | Kestrel-тесты кодов/тел/метрик с `items` |
| D / T6 (интеграции) | `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerServerCertEndpointTests.cs` | create | WAF+etcd: POST/GET по контейнерам, идемпотентность, redaction, CA_MISSING, 404 |
| D / T6 | `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/WorkerServerCertLiveTests.cs` | create | живой mTLS: атрибутированный контейнер → свой серт → главный CA ↔ серт панели |

Итого: 26 файлов (9 канонических + 17 кода/тестов), 5 производственных треков (A, B, C1, C2, D) + канон-гейт T1. Множества файлов попарно не пересекаются.

### 2.2. Порядок и максимальная параллельность

```text
T1 (канон: по-контейнерный контракт сертов, ДО кода)
  │
  └── A (T2: ядро + перечисление контейнеров) ─┬── B (T3: redaction) ──────────┐
                                               ├── C1 (T4: handler + DI) ─────┤
                                               └── C2 (T5: ApiModule + routes)┤
                                                                               ▼
                                                                       D (T6: интеграции)
                                                                               │
                                                                               ▼
                                                                       T7 (гейты приёмки)
```

- **Последовательно:** `T1 → A` → (`B`, `C1`, `C2` после A) → `D` → `T7`.
- **Может параллельно:** `{B, C1, C2}` — ровно 3 трека, файлы попарно не пересекаются; `{A, B}` — 2 трека на первом шаге (B независим от A по файлам, но C1/C2 ждут контракт A).
- **Расчёт максимальной параллельности ПО ФАЙЛАМ:** 26 файлов (9 канона + 17 кода/тестов) распределены по 5 непересекающимся трекам; в графе зависимостей максимальный слой содержит **3 трека** (`B`, `C1`, `C2` ⇒ 7 файлов одновременно), на исполнении одновременно не больше 2–3 задач (правило уровня треков). Тяжёлые прогоны (Release-сборка, `DataCluster.E2ePrepare`, интеграционные серии) идут по очереди — один в момент времени; юнит-серии допустимы параллельно.
- **Q1/Q2/Q3 сняты:** Q1 — «сертификат выпускается для каждого контейнера отдельно»; Q2 — при отсутствии серта EtcdNode выпускает его сам при `POST /api/s3worker/server-cert`, атомарно записывает txn по отсутствию ключа и отдаёт прочитанный из etcd; запрос принимает любой живой агент и сам адресует мутацию клиентскому URL лидера etcd, 503 — только недоступность etcd; Q3 — `generated=true` при пустом `items`. Реализовано в T1 (канон) и A–D (ядро issuance/redaction); маршрут/обработчик `/api/s3worker/*` — этап 5.

### 2.3. Явные границы «не менять»

- `src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs` — CN-авторизация уже разрешает `/api/s3worker/*` для `s3worker` и `/api/admin-panel/*` для `adminpanel`; этап 4 не меняет.
- Все файлы `/api/s3worker/*` (маршрут, обработчик, секция `s3worker` в `ApiModule.cs`) и файлы этапов 2, 3, 5, 6, 12 — не трогать; **реализация и тесты `POST /api/s3worker/settings/delete` — этап 5, в план этапа 4 не входят**; в `ApiModule.cs` и `Program.cs` этап 4 добавляет ТОЛЬКО регистрации своей задачи, оставляя место для этапа 5.
- `arch/etcdnode/**` — только точечная правка 9 файлов из карты §2.1 под по-контейнерный контракт сертов (вкл. само-выпуск по запросу воркера) и канон-фиксацию `settings/delete`; прочие разделы канона этапа 1 не переписывать.
- `AGENTS.md`, `spec.md`, `draft.md`, `Directory.Packages.props`, `memory.md` (не читать и не искать) — не трогать.

## 3. Задачи

### Task 1 (T1): Канон `arch/etcdnode/**` — по-контейнерный контракт сертов и канон-фиксация `settings/delete` (spec-first)

**Цель:** **до касания кода** точечно привести 9 файлов канона этапа 1 в соответствие со спекой HEAD `e8f91bf`: (1) по-контейнерный серт (путь ключа, канонический SAN/CN, автомат K, enums, форматы API, redaction, `11-workers.md` §5, `processes/f-api-tls.md` §6); (2) **только канон-фиксация** `POST /api/s3worker/settings/delete` (реализация и тесты — этап 5). Прочие разделы канона этапа 1 не переписывать.

**Файлы:** 9 файлов из карты §2.1 (`00-etcd-contract.md`, `processes/k-worker-server-cert.md`, `processes/enums.md`, `processes/f-api-tls.md`, `07-api.md`, `08-operability.md`, `09-api-sections.md`, `12-worker-coordination.md`, `11-workers.md`).

**Interfaces:**
- Consumes: спека HEAD `e8f91bf` §3.1, §3.2, §3.3 (вкл. `settings/delete`), §5.4, §7, §8 этап 4; канон этапа 1.
- Produces: канонический контракт ключа `/workers/api_tls/servers/<type>/<instance>`, параметров выпуска на конкретное DNS-имя, автомата K по экземпляру, форматов API с `items`, redaction и канон-контракта `POST /api/s3worker/settings/delete` для Tasks 2–6 и этапа 5.

- [ ] **Шаг 1 (красная фаза канона): зафиксировать расхождение этапа 1 со спекой**
  - Выполнить из корня worktree (фон, полный лог `/tmp/datacluster-stage4-checks/t1-canon-red.log`):
    ```
    grep -n '/workers/api_tls/servers/<type>' arch/etcdnode/00-etcd-contract.md arch/etcdnode/09-api-sections.md arch/etcdnode/processes/f-api-tls.md arch/etcdnode/processes/enums.md
    grep -n 'CN `<type>`\|DNS-имена всех атрибутированных' arch/etcdnode/00-etcd-contract.md
    grep -n 'POST /api/admin-panel/workers/{type}/server-cert\|POST /api/s3worker/settings' arch/etcdnode/07-api.md
    grep -rn 'settings/delete' arch/etcdnode/ || echo "NO_SETTINGS_DELETE"
    ```
  - Ожидаемый красный результат: канон содержит общий ключ `/workers/api_tls/servers/<type>` (без `<instance>`) в перечисленных 4 файлах (`07-api.md` в этом grep не участвует: старого ключа там нет), общий CN `<type>` и SAN на все контейнеры типа; в `07-api.md` §2 ответы без `items` и нет `settings/delete`, в `09-api-sections.md` §5 префикс без `<instance>`, `NO_SETTINGS_DELETE` ⇒ расхождение со спекой `e8f91bf`.

- [ ] **Шаг 2 (зелёная фаза, точечные правки канона, до кода)**
  - `arch/etcdnode/00-etcd-contract.md`:
    - §1 строка `/workers/api_tls/servers/<type>` → `/workers/api_tls/servers/<type>/<instance>`: JSON `{"cert_pem","key_pem","updated_unix":<int>,"updated_by":"etcdnode"}`; пишет **агент EtcdNode** (процесс K): по панельному `POST /api/admin-panel/workers/{type}/server-cert` (лидер под `/etcd/leader`) **для каждого атрибутированного контейнера типа**, либо по выдаче воркеру `POST /api/s3worker/server-cert` с `{"instance":"<id>"}` (обработчик любого живого агента, атомарная мутация txn по отсутствию ключа адресуется клиентскому URL лидера etcd по правилу `07-api.md` §2 «Декларация состава», не перезаписывая параллельный выпуск); читают API-обработчик секции `s3worker` (выдача всегда чтением из etcd) и API-обработчик `admin-panel` — только факты `generated`/`items` и redacted-значение в `POST /api/admin-panel/keys`; закрытый ключ ни панели, ни в логи.
    - §1 «Параметры выпуска сертов API»: заменить «канонический набор SAN серверного серта воркера типа … DNS-имена всех атрибутированных контейнеров» на: **один серт на атрибутированный контейнер** `(type, instance)`; канонический SAN-набор = DNS-имя именно этого контейнера в сети `/settings/docker/network` из docker-факта атрибутированных контейнеров (метки — `11-workers.md` §3; имя/сетевой алиас — `11-workers.md` §5 для `s3worker`, `04-placement.md` §2.1 для `etcdnode`, дубликаты убираются); CN = `<dnsName>` этого контейнера, EKU `serverAuth`, срок 3650 дней, подпись `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`, `updated_by:"etcdnode"`; при перевыпуске сохраняются `client_ca_pem`/`client_ca_key_pem` главного ключа; никому не отдаются закрытый `client_ca_key_pem` и каноническая пара целиком, публичный `client_ca_pem` выдаётся для доверия по правилу §1 (в т. ч. `ca_pem` ответа `POST /api/s3worker/server-cert`).
    - §2 инвариант «Серверный серт воркера» (строка 149): `- **Серверный серт воркера** /workers/api_tls/servers/<type>` → `- **Серверный серт воркера** /workers/api_tls/servers/<type>/<instance>`; выпускается **по экземпляру** по параметрам §1: панельный POST выполняет лидер под `/etcd/leader`, выдачу воркеру принимает обработчик любого живого агента EtcdNode и адресует атомарную мутацию клиентскому URL лидера etcd (`07-api.md` §2 «Декларация состава»). Два пути записи: (а) ключа нет — `txn version==0` (`NotExists`), не перезаписывая параллельный выпуск; (б) ключ существует, но серт `INVALID` — перевыпуск с условной заменой по `ModRevisionEqual(key, read.ModRevision)`, не трогая валидный параллельный выпуск. Выдача всегда идёт чтением из etcd с обязательной валидацией серта перед отдачей; при невозможности получить валидный серт — 503 (недоступность/ошибка etcd), невалидный серт не выдаётся; закрытый `client_ca_key_pem` не покидает EtcdNode; публичный `client_ca_pem` выдаётся по правилу §1.
    - Границы доменов (§2/§4): явно зафиксировать, что домены `/s3/clusters/` и `/s3worker/` доступны воркеру только через `/api/s3worker/*` для записи, чтения и **удаления** строго внутри этих доменов (точные префиксы, префикс, равный ключу, удаляет этот ключ; любой префикс вне доменов или без ведущего `/` отклоняется целиком — 400; ошибка etcd — 503; отдельный процесс/перечисление состояний для удаления не вводится — stateless gateway-операция).
  - `arch/etcdnode/processes/k-worker-server-cert.md` (отдельный файл процесса — уже 존재ствует, добавить все переходы без сводки в общий файл):
    - §1: вход — главный CA (`/workers/api_tls/etcdnode`), перечень атрибутированных контейнеров типа `(instance, dnsName)` из docker-факта, ключи `/workers/api_tls/servers/<type>/<instance>`; выход — только `/workers/api_tls/servers/<type>/<instance>`; панельный `POST` выполняет лидер под `/etcd/leader`, `POST /api/s3worker/server-cert` с `{"instance":"<id>"}` (mTLS CN `s3worker`) принимает обработчик любого живого агента EtcdNode, который адресует мутацию клиентскому URL лидера etcd (`07-api.md` §2 «Декларация состава»); запись атомарная (txn по отсутствию ключа), выдача — чтением записанного ключа из etcd.
    - §2 таблица состояний **по экземпляру `(type, instance)`**: `NOT_GENERATED` (ключа `/workers/api_tls/servers/<type>/<instance>` нет; при `POST /api/s3worker/server-cert` EtcdNode **выпускает серт сам**, адресует атомарную запись txn по отсутствию ключа клиентскому URL лидера etcd, не перезаписывая параллельный выпуск, затем отдаёт сертификат, **прочитанный из etcd** → `VALID`/`ISSUED`; недоступность etcd — 503, воркер повторяет), `CA_MISSING` (503), `GENERATION_FAILED` (503), `VALID` (парсится, не истёк, EKU `serverAuth`, CN/SAN = DNS-имя именно этого контейнера, подпись совпадает с `client_ca_pem`), `INVALID` (битый PEM / истёк / неверный EKU / чужой CA / CN или SAN не совпадает с DNS-именем контейнера → перевыпуск с новым `updated_unix`), `ISSUED` (воркер получил `cert_pem`, `key_pem`, `ca_pem`, `updated_unix` своего контейнера, прочитанные из etcd; состояние etcd не меняется). Добавить явные правила: `POST` панели перебирает ВСЕ атрибутированные контейнеры типа и идемпотентно выпускает только тем, у кого нет `VALID`; `generated` сверху = был ли хотя бы один выпуск, в `items` — был ли выпуск для этого контейнера; `GET` проверяет все контейнеры, `generated` сверху = все ли обеспечены валидным сертом (`true` при пустом `items`), `items` сортируются по `instance` (`Ordinal`); при **`NOT_GENERATED`** (а) запись по `TxnCompare.NotExists(key)`, при **`INVALID`** (б) перевыпуск по `TxnCompare.ModRevisionEqual(key, read.ModRevision)`; при проигрыше сравнения — повторное чтение и валидация, при невозможности получить валидный серт — 503 (недоступность/ошибка etcd), невалидный серт не выдаётся.
    - §3: идемпотентность по факту ключа каждого экземпляра, конкурентную генерацию исключают условные txn (`NotExists` / `ModRevisionEqual`) по клиентскому URL лидера etcd (панельный POST дополнительно под `/etcd/leader`), takeover пересчитывает по факту; панели — только `type`, `generated`, `items` без закрытого ключа; `ca_pem` = публичный `client_ca_pem`.
  - `arch/etcdnode/processes/enums.md` §13: **заголовок строки 165** `Полная таблица состояний ключа /workers/api_tls/servers/<type>;` → `Полная таблица состояний ключа /workers/api_tls/servers/<type>/<instance>;`; условия в таблице 6 состояний привязать к `/workers/api_tls/servers/<type>/<instance>` и DNS-имени конкретного контейнера (`VALID`: «CN/SAN = DNS-имя этого контейнера, EKU `serverAuth`, подпись совпадает с `client_ca_pem`»; `INVALID`: «… CN/SAN не покрывают DNS-имя контейнера»; `ISSUED`: «… по `POST /api/s3worker/server-cert` с `instance`, серт прочитан из etcd и провалидирован»; `INVALID`: «… перевыпуск при выдаче воркеру по `TxnCompare.ModRevisionEqual(key, read.ModRevision)` и обязательной валидации прочитанного из etcd серта»; `NOT_GENERATED`: «ключа `/workers/api_tls/servers/<type>/<instance>` нет; при запросе воркера EtcdNode выпускает его сам атомарно (txn по отсутствию ключа по клиентскому URL лидера etcd), недоступность etcd — 503»).
  - `arch/etcdnode/processes/f-api-tls.md` §6 (строка 133): `Серверные серты воркеров выпускает процесс [K](k-worker-server-cert.md) в /workers/api_tls/servers/<type>;` → `... в /workers/api_tls/servers/<type>/<instance>;` (по экземпляру).
  - **Все вхождения старого ключа** `/workers/api_tls/servers/<type>` (без `/<instance>`) в указанных файлах заменить на `/workers/api_tls/servers/<type>/<instance>`: `00-etcd-contract.md:39,60,64,149`, `09-api-sections.md:83,99`, `processes/k-worker-server-cert.md:19–20,32–37`, `processes/enums.md:165,170,173–174`, `processes/f-api-tls.md:133` — чтобы гейт «никаких старых ключей в `arch/etcdnode/`» был буквально достижим. Строки `07-api.md:58–59,188–199,223–225` в этот перечень НЕ входят (там нет вхождений ключа); они правятся отдельно в пункте по форматам ответов API выше.
  - `arch/etcdnode/07-api.md` §2:
    - `POST /api/admin-panel/workers/{type}/server-cert` → `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>}]}`; 404 — неизвестный тип; 503 — нет `client_ca_key_pem`, нет docker-факта атрибутированных контейнеров, не-лидер, ошибка etcd; повтор идемпотентен.
    - `GET /api/admin-panel/workers/{type}/server-cert` → `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>?}]}`; `generated` сверху — все ли контейнеры обеспечены сертами; `updated_unix` отсутствует при `generated=false`; 404/503.
    - `POST /api/s3worker/server-cert`: тело `{"instance":"<id>"}` → `{"cert_pem","key_pem","ca_pem","updated_unix"}` серта своего контейнера; если серта ещё нет, EtcdNode выпускает его сам и атомарно записывает в etcd по ключу `/workers/api_tls/servers/<type>/<instance>` с txn по отсутствию ключа (`NotExists`), если существующий серт `INVALID` — перевыпускает с условной заменой по `ModRevisionEqual(key, read.ModRevision)`, не перезаписывая валидный параллельный выпуск; после чего отдаёт сертификат, **прочитанный из etcd и провалидированный** (при невозможности получить валидный серт — 503); запрос принимает обработчик любого живого агента EtcdNode, сам адресующий мутацию клиентскому URL лидера etcd по правилу «Декларация состава» настоящего §2; 400 — невалидное тело; 503 — недоступность/ошибка etcd (в т. ч. нет `client_ca_key_pem` в etcd), воркер повторяет (404/409 не используются).
    - «Тела операций»: конкретизировать три операции под `items` и по-контейнерную выдачу, ссылка на `processes/k-worker-server-cert.md`; убрать «404/409» из строки `POST /api/s3worker/server-cert` (`07-api.md:225`), а также из `processes/k-worker-server-cert.md:32` и `processes/enums.md:170` (заменены на само-выпуск любым живым агентом с адресацией мутации лидеру etcd по `07-api.md` §2; 503 — только недоступность/ошибка etcd), чтобы гейт `NO_404_409` в Шаге 3 был достижим.
    - **Канон-фиксация `POST /api/s3worker/settings/delete` (без кода и тестов в этапе 4):** тело `{"prefixes":["<префикс>",…]}`, ответ `{"deleted":<int>}`; точные префиксы (префикс, равный ключу, удаляет этот ключ); `prefixes` — непустой массив непустых строк с ведущим `/` строго внутри доменов `/s3/clusters/` и `/s3worker/`; любая невалидная запись отклоняет запрос целиком (400); `deleted` — число удалённых ключей; ошибка etcd — 503; удаление выполняется через gateway агента с кредами `root` (как запись/чтение настроек). Реализация и тесты — этап 5.
    - **§4 «Потребители» (строка 299):** `- **S3Worker** — активный клиент секции /api/s3worker/*: 4 операции §2` → `5 операций §2` (вместе с `09-api-sections.md` §2, чтобы канон не противоречил себе).
  - `arch/etcdnode/08-operability.md` §4: уточнить, что метки `admin-post-worker-server-cert`, `admin-get-worker-server-cert`, `s3worker-server-cert` учитывают по-контейнерные операции (набор имён меток не меняется; метка для `settings/delete` вводится этапом 5).
  - `arch/etcdnode/09-api-sections.md` §2: «4 операции из [07-api.md] §2» → «5 операций» с добавлением `POST /settings/delete` (CN `s3worker` без изменений); §5: в таблице redaction `/workers/api_tls/servers/<type>` → `/workers/api_tls/servers/<type>/<instance>` (все ключи под префиксом), вырезается `key_pem`, остальные поля сохраняются; в тексте правило не-JSON-объекта распространяется на префикс `/workers/api_tls/servers/`; §7 — главный CA не отдаётся, публичный `client_ca_pem` по правилу `00-etcd-contract.md` §1.
  - `arch/etcdnode/12-worker-coordination.md` §4: «Все ключи пишутся только через `POST /api/s3worker/settings` (префикс `/s3worker/`)» → «Все ключи пишутся только через `POST /api/s3worker/settings` и удаляются только через `POST /api/s3worker/settings/delete` (префикс `/s3worker/`), EtcdNode не интерпретирует семантику»; прочие строки таблицы §4 не меняются.
  - `arch/etcdnode/11-workers.md` §5: «Серверный серт в env НЕ инжектируется — доставка исключительно по `POST /api/s3worker/server-cert` с указанием своего `instance`» + ссылка на `processes/k-worker-server-cert.md`; атрибуция меток §3 и имя `s3worker-<n>` §5 не меняются.

- [ ] **Шаг 3 (проверка канона, зелёная фаза)**
  - Выполнить (фон, полный лог `/tmp/datacluster-stage4-checks/t1-canon-green.log`):
    ```
    for s in '/workers/api_tls/servers/<type>/<instance>' 'CN = `<dnsName>`' 'EKU `serverAuth`' '3650 дней' 'client_ca_key_pem' 'updated_by:"etcdnode"'; do grep -Fq -e "$s" arch/etcdnode/00-etcd-contract.md || echo "MISSING:00:$s"; done
    for s in 'POST /api/admin-panel/workers/{type}/server-cert' 'GET /api/admin-panel/workers/{type}/server-cert' 'items' '{"instance":"<id>"}'; do grep -Fq -e "$s" arch/etcdnode/07-api.md || echo "MISSING:07:$s"; done
    for s in 'admin-post-worker-server-cert' 'admin-get-worker-server-cert' 's3worker-server-cert'; do grep -Fq -e "$s" arch/etcdnode/08-operability.md || echo "MISSING:08:$s"; done
    for s in '/workers/api_tls/servers/<type>/<instance>' 'key_pem' '{"key","error"}'; do grep -Fq -e "$s" arch/etcdnode/09-api-sections.md || echo "MISSING:09:$s"; done
    for s in 'NOT_GENERATED' 'CA_MISSING' 'GENERATION_FAILED' 'VALID' 'INVALID' 'ISSUED'; do grep -Fq -e "$s" arch/etcdnode/processes/k-worker-server-cert.md || echo "MISSING:K:$s"; grep -Fq -e "$s" arch/etcdnode/processes/enums.md || echo "MISSING:ENUM:$s"; done
    grep -Fq '/workers/api_tls/servers/<type>/<instance>' arch/etcdnode/processes/f-api-tls.md || echo "MISSING:F:133"
    for s in 'POST /api/s3worker/settings/delete' '{"deleted":<int>}' '400' '503'; do grep -Fq -e "$s" arch/etcdnode/07-api.md || echo "MISSING:07-DEL:$s"; done
    grep -Fq 'settings/delete' arch/etcdnode/09-api-sections.md || echo "MISSING:09-DEL"
    grep -Fq 'settings/delete' arch/etcdnode/12-worker-coordination.md || echo "MISSING:12-DEL"
    grep -Fq 'прочитанный из etcd' arch/etcdnode/07-api.md || echo "MISSING:07-READ"
    grep -Fq 'txn по отсутствию ключа' arch/etcdnode/processes/k-worker-server-cert.md || echo "MISSING:K-TXN"
    grep -Fq 'ModRevisionEqual' arch/etcdnode/processes/k-worker-server-cert.md || echo "MISSING:K-REVID"
    grep -Fq 'ModRevisionEqual' arch/etcdnode/00-etcd-contract.md || echo "MISSING:00-REVID"
    grep -rn '404/409' arch/etcdnode/ || echo "NO_404_409"
    grep -rn '/workers/api_tls/servers/<type>[^/]' arch/etcdnode/ || echo "NO_STALE_KEY"
    ```
  - Ожидаемо: ни одной строки `MISSING:`, `NO_STALE_KEY`, `NO_404_409`; `grep -Fc 'зарезервирован без операций' arch/etcdnode/09-api-sections.md` = `0`; ссылки строго иерархичны (только родитель/сосед/непосредственный ребёнок), факты не дублируются (единственное место параметров — `00-etcd-contract.md` §1, единственная таблица состояний — `processes/enums.md` §13, единственный процесс — `processes/k-worker-server-cert.md`).

**Критерии готовности:** канон приведён к по-контейнерному контракту и зафиксировал `settings/delete` **до кода**; все проверки Шага 3 зелёные; `git diff --stat arch/etcdnode/` показывает ровно 9 файлов из карты §2.1; кода и тестов `settings/delete` в этапе 4 нет.

**Риски:** канон этапа 1 переписан шире necessity ⇒ блокер ревью (правки строго точечные, по заданным разделам); расхождение с этапом 6 по атрибуции ⇒ метки берутся из уже принятого `11-workers.md` §3, файлы этапа 6 не трогаются; Q3 не закрыт до фиксации канона ⇒ поднять уточнение лиду до старта Task 1 (без дефолта).

**Откат:** `git checkout -- arch/etcdnode/` (канон восстанавливается из HEAD `e8f91bf`, данных/миграций нет).

---

### Task 2 (трек A): Ядро по-контейнерного выпуска, валидации и перечисления контейнеров

**Цель:** реализовать процесс K на уровне ядра: перечисление атрибутированных контейнеров типа `(instance, dnsName)` из docker-факта, выпуск отдельного дочернего серта на сетевое имя каждого контейнера, валидацию серта на конкретное DNS-имя, идемпотентность и выдачу material своего контейнера без утечки `client_ca_key_pem`.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs`, `src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs`, `src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs`, `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs`
- Create: `src/DataCluster.EtcdNode.Core/Docker/WorkerContainerLister.cs`, `src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs`, `src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs`

**Interfaces:**
- Consumes: `IDockerEngine.ListContainersAsync` (`src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs:16`, `DockerContainer.Names`/`Labels`), метки `datacluster.managed=true`, `datacluster.worker.type=<type>`, `datacluster.worker.instance=<id>` (`11-workers.md` §3), имена контейнеров `s3worker-<n>` (`11-workers.md` §5) и `etcd-node-<i>-<n>` (`04-placement.md` §2.1); `IEtcdGateway` (`GetAsync`, `PutAsync`), `EtcdDomainKeys.CertKey` = `/workers/api_tls/etcdnode`, `ApiTlsServerMaterial`, `ApiTlsCaMaterial`, `TimeProvider`, `ILogger<...>`.
- Produces (контракт для Tasks 4, 5, 6 и этапа 5):
  ```csharp
  namespace DataCluster.EtcdNode.Core.Docker;

  public sealed record WorkerContainerInfo(string Instance, string DnsName);

  public sealed class WorkerContainerLister(
      IDockerEngine engine, string network, ILogger<WorkerContainerLister> logger)
  {
      public Task<Result<IReadOnlyList<WorkerContainerInfo>>> ListByTypeAsync(
          string type, CancellationToken ct);
  }

  namespace DataCluster.EtcdNode.Core.Tls;

  public sealed record WorkerServerCertItem(string Instance, bool Generated, long? UpdatedUnix);
  public sealed record WorkerServerCertBatch(
      string Type, bool Generated, IReadOnlyList<WorkerServerCertItem> Items);
  public sealed record WorkerServerCertIssuedMaterial(
      string Type, string Instance, string CertPem, string KeyPem, string CaPem, long UpdatedUnix);
  public sealed class WorkerServerCertMissingCaException(string message) : Exception(message);

  public sealed class WorkerServerCertIssuer(
      IEtcdGateway etcd,
      IReadOnlyList<string> endpoints,
      Func<string, CancellationToken, Task<Result<IReadOnlyList<WorkerContainerInfo>>>> containers,
      TimeProvider time,
      ILogger<WorkerServerCertIssuer> logger)
  {
      public Task<Result<WorkerServerCertBatch>> GetStateAsync(string type, CancellationToken ct);
      public Task<Result<WorkerServerCertBatch>> GenerateAsync(string type, CancellationToken ct);
      public Task<Result<WorkerServerCertIssuedMaterial>> IssueForWorkerAsync(
          string type, string instance, CancellationToken ct);
  }
  ```
  `GenerateAsync` вызывается ТОЛЬКО лидером под `/etcd/leader` (гарантия вызывающего кода в Task 4, канон `07-api.md:194–196`). `IssueForWorkerAsync` вызывается обработчиком **любого живого агента EtcdNode** (этап 5 передаёт `type="s3worker"` и `instance` из тела `{"instance":"<id>"}` по CN `s3worker`; воркер не знает о лидерстве EtcdNode): ядро само резолвит клиентский URL лидера etcd через существующий `EtcdLeaderEndpoint.ResolveAsync(etcd, endpoints, ct)` (`src/DataCluster.EtcdNode.Core/Etcd/EtcdLeaderEndpoint.cs:29`) и адресует ему атомарную мутацию по правилу «Декларация состава» (`07-api.md` §2). Два пути: (а) **ключа нет** — выпуск + `TxnCompare.NotExists(key)` + чтение из etcd; (б) **ключ есть, но `INVALID`** — перевыпуск + условная замена `TxnCompare.ModRevisionEqual(key, read.ModRevision)` (не трогая валидный параллельный выпуск), затем повторное чтение и обязательная валидация прочитанного серта перед выдачей; при проигрыше сравнения — повторное чтение/валидация, при невозможности получить валидный серт — `Failed` → 503, воркер повторяет. `503` — только недоступность/ошибка etcd (в т. ч. отсутствие `client_ca_key_pem`); неизвестный `instance` → `Failed` без записи ключа.

- [ ] **Шаг 1 (канон до кода):** Task 1 Шаг 3 пройден; канонический ключ `/workers/api_tls/servers/<type>/<instance>`, CN/SAN = DNS-имя одного контейнера, автомат K по экземпляру зафиксированы в `arch/etcdnode/**`.

- [ ] **Шаг 2 (TDD, красная фаза):** создать оба тестовых файла; сборка и тесты — **две отдельные команды**:
  ```
  <env-префикс> dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release > /tmp/datacluster-stage4-checks/t2-red-build.log 2>&1
  ```
  Ожидаемый красный результат сборки: `error CS0246` для новых типов `WorkerServerCertIssuer`, `WorkerContainerLister`, `WorkerServerCertItem`, `WorkerServerCertBatch`, `WorkerServerCertIssuedMaterial`, `WorkerServerCertMissingCaException`, `WorkerContainerInfo`; `error CS0117` для новых методов существующих типов `ApiTlsValidator.IsWorkerServer`, `ApiTlsJson.ParseWorkerServer`, `ApiTlsJson.SerializeWorkerServer`. `dotnet test ... -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertIssuerTests|FullyQualifiedName~WorkerContainerListerTests"` запускается ТОЛЬКО после успешной сборки (на минимальных заглушках без логики падает `GenerateAsync_IssuesSeparateCertPerContainer_WithOwnDnsNameCnAndSan` на отсутствии ключей `/workers/api_tls/servers/<type>/<instance>`).
  Минимальный набор тестов:
  1. `GenerateAsync_IssuesSeparateCertPerContainer_WithOwnDnsNameCnAndSan`: главный ключ с `client_ca_pem`+`client_ca_key_pem` из `TestPki.GenerateCa("api-tls-unit")`, контейнеры `[("inst-a","s3worker-0123456789abcdef"),("inst-b","s3worker-fedcba9876543210")]`; проверить: два ключа `/workers/api_tls/servers/s3worker/inst-a` и `.../inst-b`, `items` отсортированы по `instance`, у каждого `generated=true`, `updated_unix>0`, `updated_by="etcdnode"`, серт `CN=<dnsName конкретного контейнера>`, SAN = `[dnsName]`, `ApiTlsValidator.IsWorkerServer(cert, ca, ownDns, now)==true`, `IsWorkerServer(cert, ca, otherDns, now)==false`, `ApiTlsValidator.IsClient(cert, ca, now)==false` (EKU `serverAuth`), `ApiTlsJson.ParseWorkerServer` разбирает запись, `client_ca_key_pem` в записи отсутствует, `Batch.Generated==true`.
  2. `GenerateAsync_AllValidCerts_AreIdempotent`: повторный вызов не меняет PEM/`updated_unix` ни одного контейнера, все `items[].generated=false`, `Batch.Generated=false`.
  3. `GenerateAsync_OneMissingOrInvalidCert_ReissuesOnlyThatContainer`: один контейнер с валидным сертом, второй с битым PEM / чужим CA / чужим DNS-именем → `Batch.Generated=true`, только второй `generated=true` и имеет новый `updated_unix`, первый не изменён; при `FailPutKeys` на втором ключе результат `Failed`, старый ключ не меняется.
  4. `GenerateAsync_NoClientCaKey_FailsWithoutSecretInLog`: удалить `client_ca_key_pem` → `Failed(WorkerServerCertMissingCaException)`, ключи экземпляров не создаются, `CapturingLogger` не содержит фрагмента закрытого ключа.
  5. `GetStateAsync_PerContainerGeneratedAndUpdatedUnix`: для двух контейнеров (один валидный, один без ключа/с битой JSON) → у валидного `Generated=true, UpdatedUnix` из записи, у второго `Generated=false, UpdatedUnix=null`, `Batch.Generated=false`; когда оба валидны → `Batch.Generated=true`; `GetError` → `Failed`.
  5a. `GetStateAsync_EmptyContainerList_ReturnsGeneratedTrue`: `containers(type, ct)` возвращает `[]` → `Batch("s3worker", Generated: true, Items: [])` (по спеке §3.2: `true` при пустом `items`, `false` означает необходимость генерации); `GenerateAsync` при пустом списке → `Batch.Generated=false, Items: []`.
  6. `IssueForWorkerAsync_MissingKey_SelfIssuesAtomicallyAndReturnsReadFromEtcd`: ключа `/workers/api_tls/servers/s3worker/inst-a` нет; по `("s3worker","inst-a")` ядро резолвит лидер-эндпоинт etcd через `EtcdLeaderEndpoint.ResolveAsync`, само выпускает серт с `CN/SAN = "s3worker-0123456789abcdef"`, выполняет `TxnAsync` на лидер-эндпоинте с `TxnCompare.NotExists(key)` и `TxnOp.Put(key, json, null)` (`Succeeded == true`), затем **читает ключ из etcd** и возвращает `cert_pem`, `key_pem`, `ca_pem == client_ca_pem` главного ключа, `updated_unix`, `Instance=="inst-a"`; строковое представление результата не содержит `client_ca_key_pem`; записанный JSON не содержит `client_ca_key_pem`.
  7. `IssueForWorkerAsync_ConcurrentIssuerLostTxn_ReturnsValidatedCertFromEtcd`: `TxnAsync` возвращает `Succeeded=false` (параллельный выпуск уже записал ключ) → ядро НЕ перезаписывает ключ, повторно читает его из etcd и **валидирует `ApiTlsValidator.IsWorkerServer`** перед выдачей; валидный серт отдаётся, `CapturingLogger` не содержит PEM/ключей; если прочитанный серт невалиден → `Failed` (503).
  8. `IssueForWorkerAsync_ExistingInvalidKey_ReissuesWithModRevisionCompare`: ключ `/workers/api_tls/servers/s3worker/inst-a` существует с битым PEM / чужим CA / чужим DNS-именем (`read.ModRevision = R`); ядро читает его, выпускает новый, выполняет `TxnAsync` на лидер-эндпоинте с `TxnCompare.ModRevisionEqual(key, R)` и `TxnOp.Put(key, newJson, null)`; после успеха читает ключ из etcd и валидирует перед выдачей; при `Succeeded=false` (параллельный перевыпуск/обновление) — повторное чтение и валидация, при невозможности получить валидный серт — `Failed` (503), невалидный серт не выдаётся.
  9. `IssueForWorkerAsync_UnknownInstance_FailsWithoutKey`: `instance` отсутствует в перечне атрибутированных контейнеров → `Failed` без записи ключа.
  10. `IssueForWorkerAsync_EtcdUnavailable_ReturnsFailed`: `StatusHandler`/`MemberListError`/`GetError` имитируют недоступность etcd (нет лидера или отказ txn/get) → `Failed` (503, воркер повторяет), запись не выполняется.
  11. `WorkerContainerListerTests` (3 теста): `ListByTypeAsync` возвращает только контейнеры с полным набором меток `datacluster.managed=true`, `datacluster.worker.type=<type>`, непустым `datacluster.worker.instance` **и** `InspectContainerAsync.Networks`, содержащим параметр `network` (контейнеры вне сети контура и с `Networks == null` исключаются); `DnsName = Names[0].TrimStart('/')`; сортировка по `Instance` (`Ordinal`) и дедупликация; ошибка `IDockerEngine` → `Failed`.

- [ ] **Шаг 3 (зелёная фаза, минимальная реализация):**
  - `ApiTlsCertificateFactory.cs`: добавить `public static (string CertPem, string KeyPem) IssueWorkerServer(ApiTlsCaMaterial ca, string dnsName, DateTimeOffset now)`, вызывающий `CreateRequest(dnsName, "1.3.6.1.5.5.7.3.1", [dnsName], [])` и `Issue(...)`; существующий `IssueServer(..., "etcdnode", ...)` не менять.
  - `ApiTlsValidator.cs`: добавить `public static bool IsWorkerServer(X509Certificate2 cert, X509Certificate2 ca, string dnsName, DateTimeOffset now)` = точное совпадение `CN` (`X500DistinguishedName` / разбор `CN=` по образцу `ClientCertificateSubject` в `EtcdNodeApiAuthMiddleware`) с `dnsName` && `IsServer(cert, ca, [dnsName], [], now)`; не менять `IsServer`/`IsClient`.
  - `ApiTlsJson.cs`: добавить record `ApiTlsWorkerServerMaterial(string CertPem, string KeyPem, long UpdatedUnix, string UpdatedBy)`, `ParseWorkerServer(string json)` и `SerializeWorkerServer(ApiTlsWorkerServerMaterial material)` (поля `cert_pem`, `key_pem`, `updated_unix`, `updated_by`; без `client_ca_pem`/`client_ca_key_pem`); существующие методы не менять.
  - `EtcdDomainKeys.cs`: добавить `public const string WorkerServerCertPrefix = "/workers/api_tls/servers/";` и `public static string WorkerServerCertKey(string type, string instance) => $"{WorkerServerCertPrefix}{type}/{instance}";`.
  - `WorkerContainerLister.cs`: `engine.ListContainersAsync("", all: true, ct)` → фильтр по трём меткам (`Ordinal`) → для каждого кандидата `engine.InspectContainerAsync(c.Id, ct)` и проверка `inspect.Networks?.Contains(network, StringComparer.Ordinal) == true` (fail-closed: контейнер вне сети контура `/settings/docker/network` или без данных о сетях не попадает в перечень); `DnsName = Names.First().TrimStart('/')`, сортировка по `Instance` (`Ordinal`), дедупликация по `Instance`; при ошибке docker — `Result.Failed` без исключения наружу.
  - `WorkerServerCertIssuer.cs`: реализовать три метода по автомату K §2 по экземпляру; чтение главного ключа через `etcd.GetAsync(endpoints[0], CertKey, ct)`; `CA_MISSING` → лог «выпуск невозможен» без значений, `WorkerServerCertMissingCaException`; `VALID` для экземпляра = `ApiTlsJson.ParseWorkerServer` + `X509Certificate2.CreateFromPem` + `ApiTlsValidator.IsWorkerServer(cert, ca, dnsName, time.GetUtcNow())` (исключения парсинга → `INVALID`); перевыпуск = `ApiTlsCertificateFactory.IssueWorkerServer` + запись по ключу экземпляра с `updated_unix = time.GetUtcNow().ToUnixTimeSeconds()`, `updated_by="etcdnode"`; `GetStateAsync`/`GenerateAsync` всегда перебирают `containers(type, ct)` и выдают `items` по `instance` (`Ordinal`); `GetStateAsync` формирует `Batch.Generated = items.All(i => i.Generated)` (**`true` при пустом `items`**, `false` означает необходимость генерации, спека §3.2), `GenerateAsync` — `Batch.Generated = items.Any(i => i.Generated)`; `IssueForWorkerAsync` резолвит `dnsName` по `instance` из того же перечня, резолвит клиентский URL лидера etcd через `EtcdLeaderEndpoint.ResolveAsync(etcd, endpoints, ct)` (недоступность etcd → `Failed` → 503, воркер повторяет; воркер не знает о лидерстве EtcdNode) и различает **два пути**:
    - (а) **ключа нет** (`read.Value is null`) — выпуск + атомарная запись:
      ```csharp
      var key = EtcdDomainKeys.WorkerServerCertKey(type, instance);
      var txn = await etcd.TxnAsync(leaderUrl,
          TxnRequest.Of([TxnCompare.NotExists(key)],
              [new TxnOp.Put(key, ApiTlsJson.SerializeWorkerServer(material), null)]), ct);
      ```
    - (б) **ключ есть, но `INVALID`** — перевыпуск + условная замена по ревизии прочитанной записи:
      ```csharp
      var compare = TxnCompare.ModRevisionEqual(key, (long)read.Value.ModRevision);
      var txn = await etcd.TxnAsync(leaderUrl,
          TxnRequest.Of([compare],
              [new TxnOp.Put(key, ApiTlsJson.SerializeWorkerServer(material), null)]), ct);
      ```
    В обоих путях после txn серт **всегда читается из etcd** через `etcd.GetAsync(leaderUrl, key, ct)` → `ApiTlsJson.ParseWorkerServer` → обязательная проверка `ApiTlsValidator.IsWorkerServer(cert, ca, dnsName, time.GetUtcNow())` перед выдачей → `WorkerServerCertIssuedMaterial` с `ca_pem` = `client_ca_pem` главного ключа и без `client_ca_key_pem`; при `Succeeded == false` (прочитанный ключ изменился параллельно) — повторное чтение/валидация с ограниченным числом попыток (без фиксированного sleep), при невозможности получить валидный серт или недоступности etcd — `Failed` → 503, воркер повторяет; невалидный серт никогда не выдаётся. В логах — только тип/экземпляр/причина без PEM и ключей.

- [ ] **Шаг 4 (зелёная фаза, проверка — сборка и тесты ОТДЕЛЬНЫМИ командами):**
  ```
  <env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage4-checks/t2-green-build.log 2>&1
  <env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertIssuerTests|FullyQualifiedName~WorkerContainerListerTests" > /tmp/datacluster-stage4-checks/t2-green-test.log 2>&1
  ```
  Ожидаемо: сборка `Предупреждений: 0, Ошибок: 0`; тесты `Passed: 14, Failed: 0, Skipped: 0` (11 issuer + 3 lister), `EXIT=0`.

**Критерии готовности:** 14 тестов зелёные; `grep -rn 'client_ca_key_pem' src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs` показывает только чтение главного ключа и проверку отсутствия в ответе, но не сериализацию в `/workers/api_tls/servers/<type>/<instance>`; `git diff --check` чист.

**Риски:** (1) `IDockerEngine.ListContainersAsync("", all: true, ...)` требует docker-доступа у агента EtcdNode — в WAF-фикстурах без docker `POST/GET` возвращают 503; в production-контуре и `EtcdNodeServicesEnvironment` docker.sock смонтирован. (2) `X509Certificate2.CreateFromPem` на невалидном PEM бросает исключение ⇒ оборачивать в `catch (Exception e) when (e is not OperationCanceledException)` и трактовать как `INVALID`. (3) `ApiTlsCertificateFactory.Issue` ограничивает `notAfter` сроком issuer — при тестовом CA срок серта меньше 3650 дней, проверяется цепочкой, а не точным числом дней. (4) серт контейнера после пересоздания с тем же `instance` и другим `dnsName` станет `INVALID` по проверке CN/SAN и будет перевыпущен.

**Откат:** `git checkout -- src/DataCluster.EtcdNode.Core/Tls/ src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs`; удалить `WorkerServerCertIssuer.cs`, `WorkerContainerLister.cs`, `WorkerServerCertIssuerTests.cs`, `WorkerContainerListerTests.cs`. Обратное влияние на существующие тесты отсутствует (новые методы аддитивные).

### Task 3 (трек B): Redaction серверных сертов воркеров в `POST /api/admin-panel/keys`

**Цель:** закрыть утечку `key_pem` **всех** по-контейнерных ключей `/workers/api_tls/servers/<type>/<instance>` в ответах панели по канону `09-api-sections.md` §5, включая защиту от битого/не-объектного JSON.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` (`TryRedact`, строки 106–150)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs`

**Interfaces:**
- Consumes: `EtcdDomainKeys.WorkerServerCertPrefix` (Task 2) либо литерал `"/workers/api_tls/servers/"` — для независимости трека B от A использовать литерал в `TryRedact` (дублирования факта канона нет: в каноне префикс задан в `09-api-sections.md` §5, код лишь реализует правило); `AdminPanelKeysHandler.HandleAsync` (без изменения сигнатуры).
- Produces: `TryRedact` возвращает `false` с фиксированным `error` для любого ключа `/workers/api_tls/servers/<type>/<instance>`, если значение не JSON-объект; удаляет `key_pem` из JSON-объекта, сохраняя остальные поля.

- [ ] **Шаг 1 (канон до кода):** `09-api-sections.md` §5 приведён к префиксу `/workers/api_tls/servers/<type>/<instance>` в Task 1 Шаг 2; правка кода по канону.

- [ ] **Шаг 2 (TDD, красная фаза):** добавить в `AdminPanelKeysHandlerTests.cs` два теста:
  1. `Handle_RedactsAllWorkerServerCertKeys_KeepsCertAndUpdatedUnix`: засеять два ключа `/workers/api_tls/servers/s3worker/inst-a` = `{"cert_pem":"W-CERT-A","key_pem":"W-SECRET-A","updated_unix":17,"updated_by":"etcdnode"}` и `/workers/api_tls/servers/s3worker/inst-b` = `{"cert_pem":"W-CERT-B","key_pem":"W-SECRET-B","updated_unix":18,"updated_by":"etcdnode"}`; вызвать `HandleAsync(Req("/workers/api_tls/servers/"), ct)`; ожидать: `items` содержит 2 элемента, у каждого `Decode(item)` не имеет `key_pem`, `cert_pem`/`updated_unix` сохранены, `Error==null`, `ValueB64` не содержит `W-SECRET-A`/`W-SECRET-B`.
  2. `Handle_WorkerServerCertBrokenJson_ReturnsErrorItemWithoutValue`: засеять `/workers/api_tls/servers/s3worker/inst-b` со значением `"not-json"` и `[1,2]`; ожидать: `item.ValueB64==null`, `item.ModRevision==null`, `item.Version==null`, `item.Error` непустое и фиксированное (без значения), `item.Error` не содержит `not-json`.
  - Команды (сборка и тесты отдельно): `<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage4-checks/t3-red-build.log 2>&1`, затем `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~AdminPanelKeysHandlerTests"` → красная фаза: `Passed: <база>, Failed: 2`; причина падения: `TryRedact` возвращает `forbidden=null` для `/workers/api_tls/servers/s3worker/inst-a`, поэтому `key_pem` остаётся в `value_b64`, а не-JSON возвращается как raw base64 вместо `error`.

- [ ] **Шаг 3 (зелёная фаза, минимальная реализация):** в `AdminPanelKeysHandler.TryRedact` добавить в `switch` ветку до `default`:
  ```csharp
  var k when k.StartsWith("/workers/api_tls/servers/", StringComparison.Ordinal)
      => new[] { "key_pem" },
  ```
  и в поясняющий комментарий `TryRedact` указать по-контейнерные ключи `/workers/api_tls/servers/<type>/<instance>`; существующий механизм `JsonDocument.Parse` + проверка `ValueKind == Object` + `error = "value is not a JSON object; redaction required"` уже реализован и переиспользуется без изменений (канон `09-api-sections.md` §5 уже обновлён Task 1 до по-контейнерного префикса).

- [ ] **Шаг 4 (зелёная фаза, проверка):** отдельные `<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage4-checks/t3-green-build.log 2>&1` и `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~AdminPanelKeysHandlerTests"` → `Failed: 0, Skipped: 0`, `EXIT=0`; все ранее существующие тесты `AdminPanelKeysHandlerTests` сохраняют прохождение.

**Критерии готовности:** оба новых теста зелёные; `grep -n 'key_pem' src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` показывает ветку `/workers/api_tls/servers/`; `git diff --check` чист.

**Риски:** модель `key.StartsWith("/workers/api_tls/servers/", Ordinal)` покрывает любые ключи под префиксом, включая все `<type>/<instance>` — соответствует канону `09-api-sections.md` §5 и не ослабляет redaction; закрытый ключ не утёкёт ни при каком суффиксе.

**Откат:** `git checkout -- src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs`.

---

### Task 4 (трек C1): Обработчик `POST/GET .../server-cert` и DI-регистрация

**Цель:** обработчик операций секции панели по канону `07-api.md` §2 и `processes/k-worker-server-cert.md` §1–§3: проверка зарегистрированного типа (404), генерация только лидером (503), выпуск для всех атрибутированных контейнеров, ответ с фактами `items` без закрытых ключей, регистрация в DI.

**Файлы:**
- Create: `src/DataCluster.EtcdNode.App/Api/Operations/WorkerServerCertHandler.cs`
- Modify: `src/DataCluster.EtcdNode.App/Program.cs` (только DI-строки для `WorkerContainerLister`, `WorkerServerCertIssuer`, `WorkerServerCertHandler`)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs`

**Interfaces:**
- Consumes: `WorkerServerCertIssuer`, `WorkerServerCertBatch`, `WorkerServerCertItem`, `WorkerServerCertMissingCaException` (Task 2); `ClaimStore.IsLeader` (`src/DataCluster.Shared.Etcd/Coordination/ClaimStore.cs:150` — признак удержания `/etcd/leader` этим агентом); `EtcdNodeOptionsProvider.Current.Docker.Network` и `Docker.Hosts` для `WorkerContainerLister`.
- Produces:
  ```csharp
  namespace DataCluster.EtcdNode.App.Api.Operations;

  public sealed class WorkerServerCertUnknownTypeException(string message) : Exception(message);
  public sealed class WorkerServerCertNotLeaderException(string message) : Exception(message);

  public sealed record WorkerServerCertItemResponse(
      [property: JsonPropertyName("instance")] string Instance,
      [property: JsonPropertyName("generated")] bool Generated,
      [property: JsonPropertyName("updated_unix")]
      [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? UpdatedUnix);

  public sealed record WorkerServerCertResponse(
      [property: JsonPropertyName("type")] string Type,
      [property: JsonPropertyName("generated")] bool Generated,
      [property: JsonPropertyName("items")] IReadOnlyList<WorkerServerCertItemResponse> Items);

  public sealed class WorkerServerCertHandler(
      WorkerServerCertIssuer issuer,
      Func<bool> isLeader,
      IReadOnlyCollection<string> registeredTypes)
  {
      public Task<Result<WorkerServerCertResponse>> GenerateAsync(string type, CancellationToken ct);
      public Task<Result<WorkerServerCertResponse>> GetAsync(string type, CancellationToken ct);
  }
  ```
  `registeredTypes` — реестр типов из `processes/enums.md` §9 (`etcdnode`, `s3worker`), передаётся из `Program.cs`; сравнение `Ordinal`. `isLeader` = `sp.GetRequiredService<ClaimStore>().IsLeader` (без клейма `POST` → `Failed(WorkerServerCertNotLeaderException)` → 503). `WorkerServerCertIssuer` сам формирует `Batch.Generated` (`POST` — был ли хотя бы один выпуск; `GET` — все ли контейнеры обеспечены, **`true` при пустом `items`**, `false` означает необходимость генерации, спека §3.2), обработчик лишь мапит `Batch` в `WorkerServerCertResponse`.

- [ ] **Шаг 1 (канон до кода):** `07-api.md` §2, `09-api-sections.md` §2 и `processes/k-worker-server-cert.md` §1–§3 приведены к по-контейнерному контракту в Task 1 Шаг 2.

- [ ] **Шаг 2 (TDD, красная фаза):** создать `WorkerServerCertHandlerTests.cs` с 6 тестами:
  1. `GenerateAsync_UnknownType_ReturnsUnknownTypeException`: тип `"unknown"` → `Failed(WorkerServerCertUnknownTypeException)`, `issuer` не вызывался.
  2. `GenerateAsync_NonLeader_ReturnsNotLeaderException`: `isLeader=false` → `Failed(WorkerServerCertNotLeaderException)`, `issuer` не вызывался.
  3. `GenerateAsync_Leader_DelegatesToIssuer_AndReturnsItemsOnly`: `isLeader=true`, `issuer.GenerateAsync` возвращает `Batch("s3worker", true, [("inst-a",true,123),("inst-b",false,100)])` → `Type="s3worker", Generated=true`, `Items` в том же порядке; множество имён полей JSON-объекта ответа ровно `{"type","generated","items"}`, у каждого элемента ровно `{"instance","generated","updated_unix"}` (без литерала закрытого поля в исходнике теста); `updated_unix` присутствует у обоих.
  4. `GetAsync_NotGeneratedItem_OmitsUpdatedUnix`: `Batch("s3worker", false, [("inst-a",false,null)])` → `Generated=false`, `items[0].generated=false`, JSON не содержит `"updated_unix"`.
  5. `GetAsync_UnknownTypeAndEtcdError`: неизвестный тип → `UnknownTypeException`; `Failed(InvalidOperationException)` от issuer пробрасывается как `Failed` без подмены.
  6. `GetAsync_EmptyItems_ReturnsGeneratedTrue`: `Batch("s3worker", true, [])` → `Generated=true`, `Items` пуст (граничный случай по спека §3.2; `false` означает необходимость генерации).
  - Команды (сборка и тесты отдельно): `<env-префикс> dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release > /tmp/datacluster-stage4-checks/t4-red-build.log 2>&1` → красная фаза: `error CS0246` (`WorkerServerCertHandler`, `WorkerServerCertUnknownTypeException`, `WorkerServerCertNotLeaderException`, `WorkerServerCertResponse`, `WorkerServerCertItemResponse` не существуют); `dotnet test ... -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertHandlerTests"` запускается после успешной сборки.

- [ ] **Шаг 3 (зелёная фаза, минимальная реализация):** `WorkerServerCertHandler`: в обоих методах проверить `registeredTypes.Contains(type, StringComparer.Ordinal)` → `Failed(WorkerServerCertUnknownTypeException)`; в `GenerateAsync` проверить `isLeader()` → `Failed(WorkerServerCertNotLeaderException)`; делегировать в `issuer.GenerateAsync`/`GetStateAsync`; смапить `Items` 1-в-1 (включая пустой список без подмены `Batch.Generated`). В `Program.cs` добавить `using DataCluster.EtcdNode.Core.Docker;` (пространство имён `WorkerContainerLister`, отсутствует в `Program.cs:1–22` и глобальных using проекта ⇒ без этого `CS0103`) и точную DI-регистрацию по образцу `SettingsAwareServiceDocker` (`Program.cs:240–255`):
  ```csharp
  builder.Services.AddSingleton(sp =>
  {
      var provider = sp.GetRequiredService<EtcdNodeOptionsProvider>();
      var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
      var docker = provider.Current.Docker;
      var factory = new DockerEngineFactory(
          docker.Tls, docker.Ssh,
          loggerFactory.CreateLogger<DockerEngineFactory>(), loggerFactory);
      var host = docker.Hosts.First();
      return new WorkerContainerLister(
          (DockerEngine)factory.Create(host.Endpoint, host.Name),
          docker.Network,
          loggerFactory.CreateLogger<WorkerContainerLister>());
  });
  builder.Services.AddSingleton(sp => new WorkerServerCertIssuer(
      sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
      sp.GetRequiredService<WorkerContainerLister>().ListByTypeAsync,
      sp.GetRequiredService<TimeProvider>(),
      sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerServerCertIssuer>()));
  builder.Services.AddSingleton(sp => new WorkerServerCertHandler(
      sp.GetRequiredService<WorkerServerCertIssuer>(),
      () => sp.GetRequiredService<ClaimStore>().IsLeader,
      ["etcdnode", "s3worker"]));
  ```
  `docker.Network` из того же снапшота передаётся в `WorkerContainerLister` и используется для проверки `InspectContainerAsync.Networks` (Task 2 Шаг 3); `DockerEngineFactory` создаёт движок для `docker.Hosts[0]` так же, как регистрация `IManagedServiceDocker`.

- [ ] **Шаг 4 (зелёная фаза, проверка — сборка и тесты ОТДЕЛЬНЫМИ командами):**
  ```
  <env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage4-checks/t4-green-build.log 2>&1
  <env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertHandlerTests" > /tmp/datacluster-stage4-checks/t4-green-test.log 2>&1
  ```
  Ожидаемо: сборка `Предупреждений: 0, Ошибок: 0`; тесты `Passed: 6, Failed: 0, Skipped: 0`, `EXIT=0`.

**Критерии готовности:** 6 тестов зелёные; `Program.cs` содержит три регистрации; в ответе обработчика нет полей `cert_pem`/`key_pem`/`client_ca_key_pem`; `git diff --check` чист.

**Риски:** проверка лидерства через `ClaimStore.IsLeader` отражает факт удержания `/etcd/leader` (канон `07-api.md:194–196`), а не лидерство etcd вообще; без клейма панель получает 503 и повторяет на другом узле через discovery; при пустом списке `generated` в `GET` = `true` по спека §3.2 (Q3 закрыт).

**Откат:** `git checkout -- src/DataCluster.EtcdNode.App/Program.cs`; удалить `WorkerServerCertHandler.cs` и `WorkerServerCertHandlerTests.cs`.

---

### Task 5 (трек C2): Маршруты панели `POST/GET /api/admin-panel/workers/{type}/server-cert` и метрики

**Цель:** зарегистрировать два маршрута секции `admin-panel` с кодами и телами по `07-api.md` §2 и метками `admin-post-worker-server-cert` / `admin-get-worker-server-cert` по `08-operability.md` §4.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (добавить 2 `MapPost`/`MapGet` после `POST /api/admin-panel/keys` или в конец секции `admin-panel`, до `POST /api/etcd/stop`)
- Create: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs`

**Interfaces:**
- Consumes: `WorkerServerCertHandler`, `WorkerServerCertResponse`, `WorkerServerCertUnknownTypeException`, `WorkerServerCertNotLeaderException` (Task 4); `EtcdApiMetrics.Track(operation, statusCode)`; `IResult` → `IStatusCodeHttpResult` (`ApiModule.GetStatusCode`).
- Produces: маршруты `POST` и `GET` `/api/admin-panel/workers/{type}/server-cert` с кодами 200/404/503 и метриками.

- [ ] **Шаг 1 (канон до кода):** `07-api.md` §2 и `08-operability.md` §4 приведены к по-контейнерным ответам с `items` в Task 1 Шаг 2; `EtcdNodeApiAuthMiddleware` уже ограничивает префикс CN `adminpanel` (правка не требуется).

- [ ] **Шаг 2 (TDD, красная фаза):** в `WorkerServerCertRouteTests.cs` поднять Kestrel-хост по образцу `AdminPanelRouteTests.StartHostAsync` (`UseUrls("http://127.0.0.1:0")`, `MeterListener` на `"etcdnode-worker-cert-route-test"`, `AddSingleton(new EtcdApiMetrics(meter))`, `AddSingleton<WorkerServerCertHandler>(fakeHandler)`, `app.MapWorkerApi()`), тесты:
  1. `PostServerCert_200_ReturnsTypeGeneratedItems_AndTracksMetric`: `POST /api/admin-panel/workers/s3worker/server-cert` → 200, JSON `{"type":"s3worker","generated":true,"items":[{"instance":"inst-a","generated":true,"updated_unix":17},{"instance":"inst-b","generated":false,"updated_unix":10}]}`, метрика `("admin-post-worker-server-cert","200")`; отсутствие закрытых полей проверяется по множеству имён полей ответа (ровно `{"type","generated","items"}` и у каждого элемента ровно `{"instance","generated","updated_unix"}`) — **без литерала `client_ca_key_pem` в исходнике теста** (гейт N2).
  2. `PostServerCert_UnknownType404_AndNotLeader503_TrackMetrics`: `UnknownTypeException` → 404 + `("admin-post-worker-server-cert","404")`; `NotLeaderException`/другая ошибка → 503 + `("admin-post-worker-server-cert","503")`.
  3. `GetServerCert_200_OmitsUpdatedUnixWhenNotGenerated_AndTracksMetric`: `GET .../workers/s3worker/server-cert` с `Batch.Generated=false`, `items=[("inst-a",false,null)]` → 200, JSON `{"type":"s3worker","generated":false,"items":[{"instance":"inst-a","generated":false}]}`, метрика `("admin-get-worker-server-cert","200")`.
  4. `GetServerCert_UnknownType404_AndEtcdError503`: 404 и 503 с соответствующими метками.
  5. `GetServerCert_EmptyItems_ReturnsGeneratedTrue_AndTracksMetric`: `GET .../workers/s3worker/server-cert` с `Batch("s3worker", true, [])` → 200, JSON `{"type":"s3worker","generated":true,"items":[]}`, метрика `("admin-get-worker-server-cert","200")` (граничный случай по спека §3.2: `true` при пустом `items`, `false` означает необходимость генерации).
  - Команды (сборка и тесты отдельно): `<env-префикс> dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release > /tmp/datacluster-stage4-checks/t5-red-build.log 2>&1`, затем `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertRouteTests"` → красная фаза: `404 NotFound` на всех пяти тестах (маршруты не зарегистрированы), метрики не пишутся.

- [ ] **Шаг 3 (зелёная фаза, минимальная реализация):** в `ApiModule.MapWorkerApi` добавить:
  ```csharp
  endpoints.MapPost("/api/admin-panel/workers/{type}/server-cert", async (
      string type, WorkerServerCertHandler handler, CancellationToken ct) =>
  {
      var result = await handler.GenerateAsync(type, ct);
      var response = result.IsSuccess
          ? Results.Ok(result.Value)
          : result.Error switch
          {
              WorkerServerCertUnknownTypeException => Results.Problem(
                  statusCode: StatusCodes.Status404NotFound, title: "Unknown worker type",
                  detail: result.Error.Message),
              _ => Results.Problem(
                  statusCode: StatusCodes.Status503ServiceUnavailable,
                  title: "Worker server certificate unavailable", detail: result.Error!.Message),
          };
      metrics.Track("admin-post-worker-server-cert", GetStatusCode(response));
      return response;
  });

  endpoints.MapGet("/api/admin-panel/workers/{type}/server-cert", async (
      string type, WorkerServerCertHandler handler, CancellationToken ct) =>
  {
      var result = await handler.GetAsync(type, ct);
      var response = result.IsSuccess
          ? Results.Ok(result.Value)
          : result.Error switch
          {
              WorkerServerCertUnknownTypeException => Results.Problem(
                  statusCode: StatusCodes.Status404NotFound, title: "Unknown worker type",
                  detail: result.Error.Message),
              _ => Results.Problem(
                  statusCode: StatusCodes.Status503ServiceUnavailable,
                  title: "Etcd unavailable", detail: result.Error!.Message),
          };
      metrics.Track("admin-get-worker-server-cert", GetStatusCode(response));
      return response;
  });
  ```
  Обновить заголовок-комментарий `ApiModule.cs` (строки 10–22) перечислением двух новых операций и метрик; **не** добавлять маршруты `/api/s3worker/*` (этап 5).

- [ ] **Шаг 4 (зелёная фаза, проверка — сборка и тесты ОТДЕЛЬНЫМИ командами):**
  ```
  <env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage4-checks/t5-green-build.log 2>&1
  <env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertRouteTests|FullyQualifiedName~AdminPanelRouteTests" > /tmp/datacluster-stage4-checks/t5-green-test.log 2>&1
  ```
  Ожидаемо: сборка `Предупреждений: 0, Ошибок: 0`; тесты `Passed: 5 + <база AdminPanelRouteTests>, Failed: 0, Skipped: 0`, `EXIT=0`.

**Критерии готовности:** 5 новых и все существующие route-тесты зелёные; `grep -n 's3worker/settings\|s3worker/heartbeat\|s3worker/server-cert' src/DataCluster.EtcdNode.App/Api/ApiModule.cs` → пусто (этап 5); `git diff --check` чист.

**Риски:** `Results.Problem` в теле 503 может содержать текст ошибки etcd — запрещено включать PEM/ключи в сообщения об ошибках; в Task 2/4 сообщения об ошибках формируются без значений ключей, этого же правила придерживается Task 5.

**Откат:** `git checkout -- src/DataCluster.EtcdNode.App/Api/ApiModule.cs`; удалить `WorkerServerCertRouteTests.cs`.

### Task 6 (трек D): Интеграционные тесты по-контейнерного issuance, mTLS и redaction

**Цель:** подтвердить на настоящем etcd и живом агенте EtcdNode выпуск отдельного дочернего серта для каждого атрибутированного контейнера, идемпотентность, отказ при отсутствии CA-ключа, redaction всех ключей и принятие сертификата панели без перевыпуска.

**Файлы:**
- Create: `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerServerCertEndpointTests.cs`
- Create: `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/WorkerServerCertLiveTests.cs`

**Interfaces:**
- Consumes: `EtcdApiFixture` (`fx.Env.Gateway`, `fx.Env.Endpoint`, `EtcdApiCollection.Name`), `EtcdNodeServicesEnvironment` (`ApiEndpoint`, `Gateway`, `ApiCaPem`, `ApiCaKeyPem`, `ClientCertPem`, `ProbeImage`, `EtcdNodeServicesCollection.Name`), `ApiTlsJson.ParseWorkerServer`, `ApiTlsValidator.IsWorkerServer`, `ApiTlsValidator.IsClient`, `TestPki.GenerateCa`, `TestPki.IssueCertificate`, `TlsChain.ValidateChain`; маршруты Tasks 4–5 и `AdminPanelKeysHandler` Task 3. **`EtcdNodeApiFactory.cs` и `EtcdApiFixture` не трогать** (`fx.Factory` создан без `decorate` и является `ICollectionFixture` на всю коллекцию): каждый сценарий `WorkerServerCertEndpointTests` создаёт **собственный** `WebApplicationFactory` по образцу `EtcdApiTests.cs:108–115`:
  ```csharp
  using var factory = new EtcdNodeApiFactory(decorate: services =>
  {
      services.RemoveAll<WorkerServerCertHandler>();
      services.RemoveAll<WorkerServerCertIssuer>();
      services.AddSingleton<WorkerServerCertIssuer>(sp => new WorkerServerCertIssuer(
          sp.GetRequiredService<IEtcdGateway>(), ["http://localhost:2379"],
          (_, _) => Task.FromResult(Result<IReadOnlyList<WorkerContainerInfo>>.Success(containers)),
          TimeProvider.System,
          sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerServerCertIssuer>()));
      services.AddSingleton<WorkerServerCertHandler>(sp => new WorkerServerCertHandler(
          sp.GetRequiredService<WorkerServerCertIssuer>(),
          isLeader: () => true, ["etcdnode", "s3worker"]));
  }) { EtcdEndpoint = fx.Env.Endpoint };
  using var client = factory.CreateClient();
  ```
  где `containers` — список `WorkerContainerInfo` конкретного сценария: `[("inst-a","s3worker-0123456789abcdef"),("inst-b","s3worker-fedcba9876543210")]` для сценариев 1–3 либо `[]` для граничного случая сценария 4; настоящие `IEtcdGateway`/etcd сохраняются (`fx.Env.Endpoint`).
  **Живые сценарии 5/6 (панельный POST и держатель `/etcd/leader`):** `EtcdNodeServicesEnvironment.cs` и `EtcdNodeApiFactory.cs` **в карту файлов не включать**; `_apiPorts` приватна, `ApiEndpoint` — только узел 1, а держатель `/etcd/leader` определяется гонкой. Панельный `POST` (канон `07-api.md:194–196`) выполняется через общий helper в тестовом файле, который находит API-порты всех трёх узлов через docker inspect по префиксу `env.ObjectPrefix` и ретраит `POST` до 200 (`503` на не-лидере — штатный ответ):
  ```csharp
  await using var engine = new DockerEngineFactory();
  await using var docker = engine.Create("unix:///var/run/docker.sock");
  var nodesResult = await docker.ListContainersAsync(env.ObjectPrefix, all: true, ct);
  nodesResult.IsSuccess.Should().BeTrue(nodesResult.Error?.Message);
  var ports = new List<int>();
  foreach (var c in nodesResult.Value)
  {
      var inspectResult = await docker.InspectContainerAsync(c.Id, ct);
      inspectResult.IsSuccess.Should().BeTrue(inspectResult.Error?.Message);
      foreach (var p in inspectResult.Value.Ports.Where(p => p.ContainerPort == 8080 && p.HostPort > 0))
          if (!ports.Contains(p.HostPort)) ports.Add(p.HostPort);
  }
  ports.Should().HaveCount(3);
  using var ca = X509Certificate2.CreateFromPem(env.ApiCaPem);
  using var adminCert = TlsMaterial.LoadPemPair(adminCertPem, adminKeyPem);
  using var handler = new HttpClientHandler
  {
      ClientCertificates = { adminCert },
      ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
          cert is X509Certificate2 c && TlsChain.ValidateChain(c, ca),
  };
  using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
  string? body = null;
  foreach (var port in ports)
  {
      using var resp = await http.PostAsync(
          $"https://localhost:{port}/api/admin-panel/workers/s3worker/server-cert", null, ct);
      if (resp.StatusCode == HttpStatusCode.OK) { body = await resp.Content.ReadAsStringAsync(ct); break; }
      resp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
  }
  body.Should().NotBeNull();
  ```
  `engine`/`docker` освобождаются через `await using` (компиляторный `finally`), `http`/`handler`/`adminCert`/`ca` — через `using` в `finally` сценария; бюджет ретрая ≤ 30 с, без фиксированного sleep. В отличие от панельного POST, `POST /api/s3worker/server-cert` принимает обработчик **любого** живого агента EtcdNode, который сам адресует мутацию клиентскому URL лидера etcd (`e8f91bf`, `07-api.md` §2).
- Produces: 6 интеграционных сценариев (4 WAF+etcd, 2 живой mTLS) с полной own-only чисткой (ключи etcd и созданные контейнеры), без передачи состояния между сценариями.

- [ ] **Шаг 1 (канон до кода):** Tasks 1–5 приняты; `WorkerContainerLister`, `ApiTlsValidator.IsWorkerServer` и маршруты доступны.

- [ ] **Шаг 2 (TDD, красная фаза — воспроизводимый дефект конфигурации WAF):** записать оба файла тестов **без** перерегистрации `WorkerServerCertHandler` с `isLeader: () => true` в `decorate` (т. е. `isLeader` = `ClaimStore.IsLeader`, который в WAF-фабрике всегда `false`, т. к. `IHostedService` удалены, `KeepaliveLoop` не вызывает `claims.StartAsync`); выполнить две отдельные команды:
  ```
  <env-префикс> dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release > /tmp/datacluster-stage4-checks/t6-red-build.log 2>&1
  <env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkerServerCert" > /tmp/datacluster-stage4-checks/t6-red-test.log 2>&1
  ```
  Ожидаемый красный результат: `Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent` падает с `Expected: OK, Actual: ServiceUnavailable` (503, `Worker server certificate unavailable` из `WorkerServerCertNotLeaderException`), а `Post_WithoutClientCaKey_Returns503_AndLeavesKeysAbsent` проходит по той же причине, но не по `CA_MISSING` — причина падения именно в отсутствии лидер-клейма в WAF-хосте. Проверка не-лидера остаётся в юнитах Task 4 и в живом контуре.
  Сценарии `WorkerServerCertEndpointTests` (`[Collection(EtcdApiCollection.Name)]`, `EtcdApiFixture fx`; **каждый сценарий создаёт own `WebApplicationFactory`** по сниппету из Interfaces с `containers` = `[("inst-a","s3worker-0123456789abcdef"),("inst-b","s3worker-fedcba9876543210")]` для сценариев 1–3 и `containers = []` для граничного случая сценария 4; `isLeader: () => true`):
  1. `Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent`: засеять `/workers/api_tls/etcdnode` материалом `TestPki.GenerateCa("worker-cert-it")` (исходное значение сохранить и восстановить в `finally`, ключи `/workers/api_tls/servers/s3worker/` удалить точным `DeleteAsync`); `POST .../workers/s3worker/server-cert` → 200 `{"type":"s3worker","generated":true,"items":[{"instance":"inst-a","generated":true,"updated_unix":>0},{"instance":"inst-b","generated":true,"updated_unix":>0}]}`, множество полей ответа ровно `{"type","generated","items"}`, без закрытых полей; прочитать оба ключа `/workers/api_tls/servers/s3worker/inst-a` и `.../inst-b`, проверить `ApiTlsValidator.IsWorkerServer(cert, ca, ownDns, now)==true`, `IsWorkerServer(cert, ca, otherDns, now)==false`, `updated_by=="etcdnode"`, закрытый CA-ключ в записи отсутствует; повтор POST → `generated=false`, оба `items[].generated=false`, `updated_unix` не изменились; GET → `generated=true`.
  2. `Keys_RedactsAllWorkerServerCertKeys_AndBrokenJson`: засеять два ключа `/workers/api_tls/servers/s3worker/inst-{a,b}` с `key_pem` → `POST /api/admin-panel/keys` с префиксом `/workers/api_tls/servers/` → у обоих `key_pem` отсутствует, `cert_pem`/`updated_unix` сохранены; затем засеять `.../inst-b` со значением `"not-json"` → элемент `{"key","error"}` без `value_b64`/`mod_revision`/`version`.
  3. `Post_WithoutClientCaKey_Returns503_AndLeavesKeysAbsent`: в главном ключе только `client_ca_pem` → 503, ключи экземпляров не создаются, тело не содержит секретов.
  4. `PostAndGet_UnknownType404_GetMissingKeyGeneratedFalse`: `type=unknown` → 404; для `s3worker` при одном контейнере без ключа `GET` → 200 `{"type":"s3worker","generated":false,"items":[{"instance":"inst-a","generated":false}]}` без `updated_unix`; в отдельном собственном `WebApplicationFactory` этого же сценария с `containers = []` `GET` → 200 `{"type":"s3worker","generated":true,"items":[]}` (граничный случай по спеке §3.2: `false` означает необходимость генерации).
  Сценарии `WorkerServerCertLiveTests` (`[Collection(EtcdNodeServicesCollection.Name)]`, живой mTLS-агент с docker.sock; каждый сценарий создаёт и удаляет ТОЛЬКО своё окружение):
  5. `Live_PanelPost_SeparateCertsChainToMainCa_AndNoCaKeyLeak`: тест создаёт в docker один атрибутированный контейнер из `ProbeImage` **в сети фикстуры `.WithNetwork(env.NetworkName)`** (`EtcdNodeServicesEnvironment.cs:41,119,262`; без этого `WorkerContainerLister` отфильтрует контейнер по `InspectContainerAsync.Networks`, `plan.md:256`), с метками `datacluster.managed=true`, `datacluster.worker.type=s3worker`, `datacluster.worker.instance=<guid>` и уникальным именем `s3worker-<guid>`; выпускает из `env.ApiCaPem`/`env.ApiCaKeyPem` отдельный клиентский серт CN `adminpanel` через `TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "adminpanel")` (`env.ClientCertPem` имеет CN `panel` и на `/api/admin-panel/*` дал бы 403); вызывает панельный `POST` через helper из Interfaces (ретрай по API-портам всех трёх узлов до 200, `503` на не-лидере — штатный ответ) с этим сертом → 200 с `items` для `<guid>`; читает `/workers/api_tls/servers/s3worker/<guid>` через `env.Gateway`; проверяет `ApiTlsValidator.IsWorkerServer(cert, ca, "s3worker-<guid>", now)`; для проверки `ca_pem` тест создаёт **собственный экземпляр ядра** по сигнатуре `plan.md:219–236` (живой агент работает в отдельном docker-контейнере, DI-экземпляр агента из теста недоступен, маршрут `/api/s3worker/server-cert` в этапе 4 не добавляется; `IssueForWorkerAsync` принимается любым живым агентом, резолвит лидер-эндпоинт etcd, отдаёт сертификат, прочитанный из etcd и провалидированный, а при отсутствии ключа выпускает его сам атомарно с txn по отсутствию ключа; при существующем `INVALID` — перевыпуск по `ModRevisionEqual`; `503` — только недоступность/ошибка etcd; гонка параллельного выпуска и выдача прочитанного из etcd покрыты юнитами Task 2):
     Поскольку `EtcdLeaderEndpoint.ResolveAsync` возвращает `http://<NodeName(i)>:2379`, а внутренние DNS-имена узлов фикстуры в хост-процессе не резолвятся (прецедент `MembershipProcessTests.cs:833–843`, `EtcdNodeApiFactory.cs:58–68`), в ядро передаётся шлюз-обёртка над `env.Gateway`, рерайтящая `http://<NodeName(i)>:2379` и `http://localhost:2379` на `env.Endpoint` (реализует `IEtcdGateway`, все методы делегируют `inner` с `Rewrite(endpoint)` по образцу `LocalhostRewritingGateway`):
     ```csharp
     var leaderUrls = Enumerable.Range(1, 3)
         .Select(i => $"http://{env.NodeName(i)}:2379").ToHashSet(StringComparer.Ordinal);
     var gateway = new LeaderUrlRewritingGateway(env.Gateway, leaderUrls, env.Endpoint);
     var issuer = new WorkerServerCertIssuer(
         gateway, [env.Endpoint],
         (_, _) => Task.FromResult(Result<IReadOnlyList<WorkerContainerInfo>>.Success(
             [new WorkerContainerInfo(guid, $"s3worker-{guid}")])),
         TimeProvider.System, NullLogger<WorkerServerCertIssuer>.Instance);
     var issued = await issuer.IssueForWorkerAsync("s3worker", guid, ct);
     issued.IsSuccess.Should().BeTrue(issued.Error?.Message);
     issued.Value.CaPem.Should().Be(env.ApiCaPem);
     issued.Value.CaPem.Should().NotContain("PRIVATE KEY");
     ```
     где `Rewrite` обёртки:
     ```csharp
     private string Rewrite(string endpoint)
         => endpoint == "http://localhost:2379" || _leaderUrls.Contains(endpoint)
             ? _targetEndpoint
             : endpoint;
     ```
     `finally` — удаление ТОЛЬКО созданного контейнера и точного ключа `/workers/api_tls/servers/s3worker/<guid>`; сеть фикстуры `env.NetworkName` не трогается (её удаляет `DisposeAsync` фикстуры).
  6. `Live_ChildServerCert_AcceptsExistingPanelClientCert_OverMtls`: **полностью независимый сценарий** — создаёт свой GUID-контейнер из `ProbeImage` **в сети фикстуры `.WithNetwork(env.NetworkName)`** с теми же метками, свой клиентский серт CN `adminpanel` из `env.ApiCaPem`/`env.ApiCaKeyPem`, выполняет свой панельный POST через helper из Interfaces (ретрай по всем трём узлам до 200), читает свой ключ `/workers/api_tls/servers/s3worker/<guid>`; поднимает in-process `SslStream`-сервер на `127.0.0.1:0` с этим серверным сертом, `ClientCertificateRequired`, проверка клиента по `env.ApiCaPem`; подключается клиентом с `env.ClientCertPem` (существующий серт панели CN `panel` из общего CA, без перевыпуска; CN клиента в handshake не проверяется) → handshake успешен; для проверки чужого CA выпускается **клиентский лист** из чужого CA: `var foreign = TestPki.GenerateCa("foreign"); var (foreignCert, foreignKey) = TestPki.IssueCertificate(foreign.CaPem, foreign.CaKeyPem, "intruder");` (прецедент `MtlsApiTests.cs:157`), подключение этим листом → отклонено; `finally` — закрытие сокетов/потоков и удаление ТОЛЬКО своего контейнера и точного ключа, сеть фикстуры не трогается. Между сценариями 5 и 6 рантайм-стейт не передаётся.

- [ ] **Шаг 3 (зелёная фаза, проверка — сборка и тесты ОТДЕЛЬНЫМИ командами):** добавить в `decorate` собственных `WebApplicationFactory` перерегистрацию `WorkerServerCertIssuer` (с нужным `containers`) и `WorkerServerCertHandler` с `isLeader: () => true` (N6/N11), затем:
  ```
  <env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage4-checks/t6-green-build.log 2>&1
  <env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/t6-green-test.log 2>&1
  ```
  Ожидаемо: сборка `Предупреждений: 0, Ошибок: 0`; интеграции `Passed: 6 + <база>, Failed: 0, Skipped: 0` (при базовом наборе ~94 → ожидаемо ~100 сценариев, 0 skipped); телеметрия и зачистка по разделу 4.

**Критерии готовности:** 6 сценариев зелёные; каждый сценарий удаляет только созданные им ключи/контейнеры/сокеты; в логах нет PEM/закрытых ключей; `git diff --check` чист.

**Риски:** (1) сценарии 5/6 создают атрибутированный контейнер в общем docker live-контуре — уникальный GUID-идентификатор в имени/метке, чистка контейнера и точного ключа в `finally`, главный ключ `/workers/api_tls/etcdnode` не перезаписывается; (2) live-агент с `ApiTlsProcess` не трогает `/workers/api_tls/servers/**` (процесс F работает только с `/workers/api_tls/etcdnode` и `/workers/api_tls/clients/**`), гонки за ключ нет; (3) `WorkerContainerLister` в production требует docker-доступа у агента — в WAF-фикстуре подменяется только перечисление, реальный etcd и криптография не подменяются.

**Откат:** удалить оба новых файла; ключи etcd восстанавливаются сохранённым значением/удаляются сценарием в `finally`; созданные контейнеры удаляются сценарием, docker-объекты фикстур — их `DisposeAsync`.

---

### Task 7: Гейты приёмки этапа 4

**Цель:** подтвердить выполнение всех критериев спеки §7 и правил тестирования, передать этап на ревью.

**Шаги:** все команды из раздела 4 в указанном порядке, фиксация job id, полные логи в `/tmp/datacluster-stage4-checks/`, зачистка после КАЖДОЙ тестовой серии, телеметрия, без скипов и без изменения budgets.

**Критерии готовности:** Release-сборка `0 warning / 0 error`; все 7 юнит-серий `Failed: 0, Skipped: 0`; `DataCluster.E2ePrepare` — 3 образа с `[PHASE]` и таймингом; интеграционная серия `Failed: 0, Skipped: 0`; статические гейты раздела 4 пройдены; `git status --porcelain` содержит только файлы из карты §2.1 (плюс служебные `stage-4/*.md`).

**Риски:** снижение доступности registry `192.168.0.1:5000` / `api.nuget.org` — обход только через `/tmp` по правилу «Недоступны сетевые ресурсы», без правок файлов репозитория и без подмены результата; незачищенные контейнеры предыдущей серии — полная зачистка перед стартом следующей.

**Откат:** см. откат по каждой задаче §3; для полного отката этапа — `git checkout -- <файлы из карты §2.1>` и удаление созданных файлов, затем повтор базовых гейтов.

## 4. Гейты приёмки

### 4.1. Порядок гейтов (EtcdNode: три серии)

1. **Release-сборка** (отдельная команда): `dotnet build src/DataCluster.slnx -c Release`.
2. **Юнит-серии** (7 ОТДЕЛЬНЫХ команд, всегда `--no-build`, сборка и тесты разными командами).
3. **`DataCluster.E2ePrepare`** (три образа: `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`; только publish-артефакты в образ, `[PHASE]` и тайминг; в registry класть запрещено).
4. **Интеграционные серии** (отдельная команда, `--no-build`, на свежем Release).
5. **Приёмочный прогон панели** не требуется: этап 4 не меняет панель старта и развёртывание (применяется только при задачах, меняющих панель/развёртывание); при изменениях в `Program.cs` EtcdNode прогон образов и интеграций обязателен.

### 4.2. Команды и ожидаемый результат

Единый env-префикс **при каждой команде** (не `export`; при недоступности `DOCKER_HOST` из окружения фактический путь сокета уточняется перед прогоном):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock
```
Все команды запускаются из корня worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4`, **только в фоне** (`run_in_background: true`), job id фиксируется, `job_output` с `wait` ≤ 30 с, полный вывод пишется в файл:

```
# 1. Release-сборка
<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage4-checks/release-build.log 2>&1
# 2. Юниты — 7 отдельных команд, --no-build
<env-префикс> dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/unit-shared-etcd.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/unit-etcdnode.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/unit-shared-core.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/unit-shared-docker.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/unit-shared-metrics.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/unit-adminpanel.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/unit-startuppanel.log 2>&1
# 3. Образы E2E
<env-префикс> dotnet run --project src/tests/DataCluster.E2ePrepare/DataCluster.E2ePrepare.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/e2e-prepare.log 2>&1
# 4. Интеграции EtcdNode
<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage4-checks/integration-etcdnode.log 2>&1
```
- Сборка: `Предупреждений: 0, Ошибок: 0`, `EXIT=0`.
- Юниты: `Failed: 0, Skipped: 0` во всех 7 логах; по отчёту этапа 13/14 (`docs/superpowers/2026-12-20-etcd-gateway/stage-14/plan.md:122`) базовые счётчики `128/549/70/89/28/160/154` = **1178**; с 27 новыми тестами этапа 4 (14 Task 2 + 2 Task 3 + 6 Task 4 + 5 Task 5) ожидаемо `128/576/70/89/28/160/154` = **1205**. Фактическая база на HEAD `e8f91bf` **не проверена** — перед разработкой зафиксировать базовый прогон и сверять прирост, а не абсолютное число.
- E2EPrepare: строки `[PHASE] e2e-prepare: ...`, три образа готовы, `EXIT=0`, без пуша в registry.
- Интеграции EtcdNode: `Failed: 0, Skipped: 0`; база по отчёту этапа 14 — `94` (`stage-14/plan.md:122–123`), с 6 новыми сценариями ожидаемо `100`. База на `e8f91bf` **не проверена**.

### 4.3. Статические гейты

| Команда (фон, полный лог) | Ожидание |
|---|---|
| `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/` | пусто (`EXIT=1`) |
| `grep -rn 'DllImport\|LibraryImport' src/ --include='*.cs'` | пусто (`EXIT=1`) |
| `git diff --check` | пусто (`EXIT=0`) |
| `grep -rn 'client_ca_key_pem' src/DataCluster.EtcdNode.App/Api/Operations/WorkerServerCertHandler.cs src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | пусто (`EXIT=1`): закрытый CA-материал не попадает в производственный слой API; в `WorkerServerCertRouteTests.cs` отсутствие поля проверяется по множеству имён JSON-полей без литерала в исходнике теста |
| `grep -rn '/workers/api_tls/servers/<type>[^/]' arch/etcdnode/` | пусто (`EXIT=1`): в каноне только по-контейнерный ключ `/workers/api_tls/servers/<type>/<instance>` (включая `processes/f-api-tls.md` §6, `processes/enums.md:165`, `00-etcd-contract.md:149`) |
| `grep -c 'POST /api/s3worker/settings/delete' arch/etcdnode/07-api.md` | `≥ 2` (`EXIT=0`): канон-фиксация в таблице эндпоинтов §2 и в «Телах операций» §2 (канон-стиль дублирует операцию в двух местах, требование ровно 1 строки не предъявляется); реализации и тестов в коде нет (следующий гейт) |
| `grep -n 's3worker/settings\|s3worker/heartbeat\|s3worker/server-cert' src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | пусто (`EXIT=1`): секция `/api/s3worker/*` — этап 5 |
| `grep -c 'metrics.Track("admin-post-worker-server-cert"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs` и `grep -c 'metrics.Track("admin-get-worker-server-cert"' src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | `1` и `1` (`EXIT=0`): ровно по одному вызову на метку, комментарии не учитываются |
| `git status --porcelain` | только файлы карты §2.1 + `docs/superpowers/.../stage-4/`; `spec.md`, `Directory.Packages.props`, `AGENTS.md`, `memory.md` не изменены |

### 4.4. Наблюдение, телеметрия, зачистка

- После старта каждой команды — в течение 15 с проверить по логам, что тесты стартовали и не зависли; далее проверять каждые ≤ 2 мин; тест дольше 5 мин — онлайн-анализ логов без остановки и без увеличения таймаутов (TESTS.md §1–§2). Любой таймаут ожидания агента ≤ 30 с; budgets и таймауты не менять.
- Телеметрия: docker-логи/inspect всех контейнеров серии снимаются в teardown **до** удаления в `/tmp/datacluster-<run>-<guid>/`; `[PHASE]` и тайминг в журнале; фаза > 60 с → автоматический сбор логов. Упавший сценарий сохраняет контейнеры/тома/сети для разбора; **перезапуск упавших тестов для выяснения причин без согласия запрещён**.
- Зачистка после КАЖДОЙ тестовой серии: дождаться финальной строки → own-only проверка (`docker ps -a`, `docker network ls`, `docker volume ls`) → удалить только объекты текущего `RunTag`/GUID; ручной `docker rm -f`/`network prune` — только страховочный гейт, не основной механизм. Никогда не запускать следующую серию поверх незачищенной.
- Фейлы вне области задачи — отдельная задача, в текущем проходе не разбираются; фиксируются тест, команда, коммит, ошибка, артефакты (логи в `/tmp/datacluster-stage4-checks/`).

## 5. Пересечения с другими этапами, открытые вопросы, непроверенное

### 5.1. Решённые и открытые вопросы (без «разумных дефолтов»)

| ID | Вопрос | Влияние | Статус |
|---|---|---|---|
| **Q1 (снят)** | SAN/выпуск при случайных именах контейнеров `s3worker-<n>` | Решение пользователя (commit `74627d5`, §5.4): **сертификат выпускается для каждого контейнера отдельно**, CN/SAN = сетевое имя именно этого контейнера, ни перевыпуск общего серта, ни фиксированные алиасы | **ЗАКРЫТ**; реализован в Task 1 (канон) и Tasks 2–6 (код/тесты) |
| **Q2 (снят)** | Поведение `POST /api/s3worker/server-cert` до генерации серта (ранее «404/409») | Решение пользователя (commits `bfd55f9`, `e8f91bf`, §3.3, §5.4): при отсутствии серта EtcdNode **выпускает его сам** и атомарно записывает в etcd по `/workers/api_tls/servers/<type>/<instance>` txn по отсутствию ключа (не перезаписывая параллельный выпуск), при существующем `INVALID` — перевыпуск по `ModRevisionEqual` с валидацией прочитанного из etcd; запрос принимает обработчик **любого живого агента EtcdNode**, сам адресующий мутацию клиентскому URL лидера etcd (`07-api.md` §2 «Декларация состава»); 503 — только недоступность/ошибка etcd, воркер повторяет | **ЗАКРЫТ**; зафиксирован в Task 1 (канон) и Task 2 (`IssueForWorkerAsync`, тесты гонки/чтения из etcd); маршрут/обработчик — этап 5 |
| **Q3 (снят)** | Значение `generated` в `GET .../server-cert` при пустом списке контейнеров (`items: []`) | Решение пользователя (commit `dd00649`, §3.2): **`true` при пустом `items`**, `false` означает необходимость генерации | **ЗАКРЫТ**; зафиксирован в Task 1 (канон), Task 2 (`Batch.Generated`), Task 4/5 (контракт и тесты граничного случая), Task 6 (сценарий 4) |

Открытых вопросов нет; все решения зафиксированы в каноне и ядре до этапа 5.

### 5.2. Пересечения с другими этапами (доклад лиду)

1. **Этап 5 (`/api/s3worker/*`):** `POST /api/s3worker/server-cert` в объёме этапа 4 — только issuance/redaction в ядре (`WorkerServerCertIssuer.IssueForWorkerAsync(type, instance, ct)`), **по `instance` своего контейнера**. **`POST /api/s3worker/settings/delete` в объёме этапа 4 — ТОЛЬКО канон-фиксация в `arch/etcdnode/**` (Task 1); реализация, маршрут, обработчик, метрики и тесты — этап 5**. Маршрут, обработчик, CN-авторизация и остальные операции секции этап 4 **не трогает**. Файлы `ApiModule.cs` и `Program.cs` передаются этапу 5 последовательно после приёмки этапа 4; параллельной правки этих файлов нет.
2. **Этап 6 (имплементер `s3worker`):** в `AdminPanelKeysHandler.cs` канон `09-api-sections.md` §5 требует также маскирования `/settings/s3worker/etcd-backup/**`. Этап 4 добавляет в этот файл ТОЛЬКО правило `/workers/api_tls/servers/<type>/<instance>` (по букве приказа и §5.5 спеки); маскирование спец-пары `S3W_ETCD_BACKUP_*` остаётся за этапом 6 и потребует последовательной правки того же файла после приёмки этапа 4 (пересечение по файлу зафиксировано). Атрибутированные метки контейнеров (`11-workers.md` §3) и имя `s3worker-<n>` (§5) этап 4 только читает через `WorkerContainerLister`, файлы этапа 6 не меняет.
3. **Этап 3 (ветка «тип + количество»):** если этап 3 заведёт центральный реестр типов воркеров, минимальный список типов в `Program.cs` этапа 4 (`processes/enums.md` §9: `etcdnode`, `s3worker`) подлежит согласованию лидом при мерже; этап 4 не создаёт общий реестр и не трогает файлы этапа 3.
4. **Этап 1 (канон):** этап 4 владеет точечной правкой 9 файлов `arch/etcdnode/**` под по-контейнерный контракт и канон-фиксацию `settings/delete` (spec-first, до кода); прочие разделы канона этапа 1 переписыванию не подлежат.
5. **Этапы 2, 12 и др.:** файлы не затрагиваются.

### 5.3. Не проверено чтением

- Фактические базовые счётчики сборки/тестов на HEAD `e8f91bf` (указанные 1178 юнитов / 94 интеграции взяты из отчёта этапа 14 на другой базе) — **не проверено**; требуется базовый прогон.
- Доступность Docker daemon, пути `DOCKER_HOST`, локального registry `192.168.0.1:5000`, `api.nuget.org` и образа `owns3:dev` в этом worktree — **не проверено** (для этапа 4 `owns3:dev` не требуется).
- Компиляция предлагаемых сниппетов и прохождение тестов до реализации — **не проверено** (план не запускает сборки и тесты).
- Поведение в рантайме: перечисление атрибутированных контейнеров, mTLS-handshake с отдельным сертом контейнера, принятие серта панели, refusal при отсутствии `client_ca_key_pem`, отсутствие утечки закрытых полей в HTTP-ответах — **не проверено**; подтверждается Task 6.
- Ревью плана и коммиты — не выполнялись (выполняет лид по флоу).
