# План этапа 5: EtcdNode — секция `/api/s3worker/*`

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

<!-- Точечные правки по открытым пунктам stage-5/review.md (задачи 1–7, карта файлов, счётчики и порядок не меняются):
- [x] N1 IsValidBase64: `value is not null`, пустая строка допустима
- [x] N2 WriteBatchAsync: `new TxnOp.Put(i.Key, i.Value, null)` без повторного декодирования
- [x] N3 ParseBodyAsync: проверку типов элементов перенести в вызывающие
- [x] N4 S3WorkerReadItem: `[property: JsonPropertyName]` для всех 4 полей
- [x] N5 Task 6 красная фаза: отдельная сборка перед `--no-build`
- [x] N6 S3WorkerSectionMtlsTests: `EtcdNodeServicesCollection` / `EtcdNodeServicesEnvironment`
- [x] N7 ParseBodyAsync: `element.Clone()` для времени жизни `JsonDocument`
- [x] N8 Task 5 Kestrel-хост: `StatusPayload` + `Members` лидера
- [x] N9 Task 2 красная фаза: убрать ожидание `CS0234`
- [x] N10 Перечень неаддитивных мест: + `ApiSectionsTests.cs:10,149–150,165`
- [x] N11 «دون» → «без»
- [x] N12 Task 5 №7 и §5: инъекция отказа 503 по каждой из 5 операций
- [x] N13 Task 4 WriteAsync: `List<(string Key, string Value)>` с декодированием base64
- [x] N14 §7: ожидаемое `grep -c 's3worker-settings-delete'` → `2`
- [x] N15 `using`: Interfaces Task 3/4 + `ApiModule.cs` после строки 6
- [x] N16 Task 3 `S3WorkerServerCertHandlerTests`: засев `StatusPayload`/`Members` лидера
- [x] N17 `using` в Interfaces Task 2–4
- [x] N18 Task 1 Шаг 1: ожидаемый вывод второго `grep`
- [x] N19 Task 6 красная фаза: `Failed: 8, Passed: 1, Skipped: 0, Total: 9`
-->

**Goal:** Реализовать в EtcdNode все 5 операций секции `/api/s3worker/*` с CN-авторизацией `s3worker`, границами ключей строго внутри `/s3/clusters/` и `/s3worker/`, координационной отметкой и выдачей серверного серта своего контейнера.

**Architecture:** Канон `arch/etcdnode/**` — единственный источник истины; Task 1 устраняет найденное расхождение канона **до кода**. Новый код — в `DataCluster.EtcdNode.Core/Workers` (валидация доменов, store настроек) и `DataCluster.EtcdNode.App/Api/Operations` (три обработчика), переиспользует готовые `WorkerCoordinationStore` (этап 2) и `WorkerServerCertIssuer` (этап 4). Общие файлы регистрации (`ApiModule.cs`, `EtcdApiMetrics.cs`, `Program.cs`) правятся ТОЛЬКО аддитивно.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), ASP.NET Core minimal API, mTLS по CN, `IEtcdGateway` (etcd v3 txn/range/delete), `TimeProvider`, xUnit + FluentAssertions, Docker/testcontainers.

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§5, §7, §8 этап 5); канон: `arch/etcdnode/**` (этапы 1 и 4 приняты и влиты).
**Worktree / ветка:** `.worktrees/feat-s3worker-stage-5`, ветка `feat-s3worker-stage-5`, база `cb9f6bd` (мерж этапа 4).

## Global Constraints

- Работать ТОЛЬКО в worktree `.worktrees/feat-s3worker-stage-5`; `main`, другие worktrees, чужие контейнеры/сети/тома (`startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, `datacluster-contour`, `startup-panel_default`) не трогать.
- Буква приказа: ТОЛЬКО 5 операций `/api/s3worker/*`, CN-авторизация `s3worker` (реализация/проверка), границы ключей, координационная отметка, получение серверного серта. Канон `settings/delete` и issuance/redaction серта этапов 1 и 4 не переписывать без причины; ядро `WorkerServerCertIssuer` и панельные маршруты этапа 4 не переписывать.
- Канон первичен: сначала `arch/`, потом код. Найденное расхождение в `arch/etcdnode/08-operability.md` §4 исправляется Task 1 до кода.
- Общие файлы регистрации (`Program.cs`, `ApiModule.cs`, `EtcdApiMetrics.cs`, `LeaderTick.cs`, `ReconcileLoop.cs`, `Options.cs`, `SettingsKeys.cs`, `SettingsValidation.cs`, `EtcdStartupChecks.cs`, `LeaderTickTests.cs`) править ТОЛЬКО аддитивно, не переставляя существующие строки. Если при реализации выяснится необходимость неаддитивной правки — остановиться и доложить лиду точное место (`файл:строка`, что было/что стало), не применяя правку самовольно.
- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами; тесты только с `--no-build`; env-префикс при самой команде (не `export`).
- Команды и скрипты — только в фоне, job id фиксируется, полный вывод в файл (без `tail`/`head`/фильтрации), ожидание `job_output` ≤ 30 с.
- Тяжёлые прогоны (Release-сборка, `DataCluster.E2ePrepare`, интеграционные серии) идут ПО ОЧЕРЕДИ — один в момент времени — и требуют подтверждения слота у лида задачи ПЕРЕД первым тяжёлым прогоном. План лишь перечисляет команды; тяжёлые прогоны при планировании НЕ запускаются.
- Зачистка контейнеров/томов/сетей после КАЖДОЙ тестовой серии own-only по GUID; телеметрия прогонов обязательна; скипов нет; budgets/таймауты не менять; P/Invoke запрещён; обход недоступных ресурсов — только через `/tmp` без правок репозитория и без подмены результата.

## Чек-лист разделов плана

- [ ] Сверка канона `arch/etcdnode/**` со спекой и фактическим кодом на базе `cb9f6bd`
- [ ] Таблица «спека → задача» и счётчики тестов
- [ ] Карта файлов, порядок и параллельность, границы по файлам
- [ ] Задачи 1–7 (цель, шаги, TDD-фазы, файлы, проверка, риски, откат)
- [ ] Негативные и граничные сценарии
- [ ] Гейты, команды и измеримые критерии готовности
- [ ] Объём файлов, риски, откат, непроверенное

## 1. Сверка канона и фактического состояния кода (база `cb9f6bd`)

| Факт этапа 5 | Канон (точный раздел) | Состояние кода |
|---|---|---|
| 5 операций `/api/s3worker/*`, тела/ответы/коды 200/400/503 | `07-api.md` §2 (таблица и «Тела операций»), `09-api-sections.md` §2 | Маршруты не зарегистрированы (`ApiModule.cs` — только `/api/etcd/*`, `/api/admin-panel/*`, discovery); `grep -n 's3worker/settings\|s3worker/heartbeat\|s3worker/server-cert' ApiModule.cs` пуст |
| CN `s3worker` только в `/api/s3worker/*`; 401 без серта, 403 чужой CN, 404 неизвестный раздел | `09-api-sections.md` §2, §6, §7 | `EtcdNodeApiAuthMiddleware.cs:108–135` уже реализует секцию `ApiSection.S3Worker`; юниты `ApiSectionsMiddlewareTests.cs:73,79–87`, интеграции `ApiSectionsTests.cs:149–166` |
| Домены `/s3/clusters/` и `/s3worker/`, точные префиксы, запись/чтение/удаление через `root`, ошибка etcd → 503 | `00-etcd-contract.md` §1–§2, `07-api.md` §2, `09-api-sections.md` §2, `12-worker-coordination.md` §4 | `IEtcdGateway` (`RangeAsync`/`GetAsync`/`PutAsync`/`DeleteAsync`/`TxnAsync`) готов; доменных ключей/валидации в EtcdNode нет |
| Отметка `/workers/coordination/s3worker/heartbeats/<instance>`, поля `address`,`leader_claim`,`unix`,`updated_unix`, обычный ключ без lease | `00-etcd-contract.md` §1–§2, `12-worker-coordination.md` §1, `processes/j-worker-coordination.md` §1–§2, `enums.md` §12 | `WorkerCoordinationStore.cs:31–38` (`WriteHeartbeatAsync`), `WorkerHeartbeat.cs` (парс/сериализация), `WorkerStatus.cs` готовы этапом 2 |
| Выдача серверного серта своего контейнера по `instance`, само-выпуск txn NotExists / `ModRevisionEqual`, чтение из etcd, `ca_pem` = публичный `client_ca_pem`, 400/503 | `07-api.md` §2, `00-etcd-contract.md` §1–§2, `processes/k-worker-server-cert.md` §1–§3, `enums.md` §13 | `WorkerServerCertIssuer.IssueForWorkerAsync` (`WorkerServerCertIssuer.cs:130–202`) и `WorkerContainerLister` готовы этапом 4; маршрут/обработчик не добавлены |
| Redaction серверных сертов воркеров, главный CA не отдаётся | `09-api-sections.md` §5, §7 | `AdminPanelKeysHandler.TryRedact` (`AdminPanelKeysHandler.cs:116–117`) готов этапом 4 |
| Метрики `etcdnode_api_operations_total{operation,code}` для 5 операций | `08-operability.md` §4 | **РАСХОЖДЕНИЕ:** `08-operability.md:122–129` называет «8 операций воркеров» и перечисляет 4 `s3worker-*`, пропустив `s3worker-settings-delete`, и фиксирует «отдельная метка для `settings/delete` не вводится»; `07-api.md` §2 и `09-api-sections.md` §2 уже содержат 5 операций. Исправляется каноном первично в Task 1; `EtcdApiMetrics.cs` — универсальный счётчик, код не меняется, добавляется строка комментария |

**Итог сверки:** единственная ошибка канона — `08-operability.md` §4 (неполный перечень меток для 5-й операции). Остальной контракт этапа 5 полностью зафиксирован этапами 1 и 4; маршруты и обработчики отсутствуют — это и есть содержание этапа.

**Неаддитивные правки, которые НЕ выполняются в этом этапе (зафиксировать и доложить лиду):**
1. `src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs:28` — комментарий «s3worker зарезервирован без операций → 404»;
2. `src/DataCluster.EtcdNode.App/Api/EtcdNodeApiAuthMiddleware.cs:133–134` — комментарий «(s3worker без операций → 404, §7)»;
3. `src/tests/DataCluster.EtcdNode.UnitTests/App/ApiSectionsMiddlewareTests.cs:21` — комментарий «`/api/s3worker/*` не маппится (секция зарезервирована, операций нет — §7)».
4. `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/ApiSectionsTests.cs:10,149–150,165` — комментарии «зарезервированная секция s3worker» и «Секция s3worker зарезервирована (09 §7): … операций нет».
Поведенческого расхождения нет: тесты `ApiSectionsMiddlewareTests.cs:80` (`s3worker` → `/api/s3worker/ping` 404) и `ApiSectionsTests.cs:152–166` остаются корректными, т. к. `/api/s3worker/ping` не существует.

## 2. Таблица «спека → задача» и счётчики тестов

| Пункт спеки / канона | Требование этапа 5 | Задача | Тесты |
|---|---|---|---|
| §8 п. 5, `07` §2, `09` §2, `08` §4 | 5 операций секции `/api/s3worker/*` и их метрики; исправление перечня меток в каноне | Task 1, Task 5 | — / 7 |
| §3.3, `00` §1–§2, `07` §2 | Границы ключей `/s3/clusters/` и `/s3worker/`, валидация base64, дедупликация префиксов, порядок `Ordinal` | Task 2, Task 4 | 13 + 8 |
| §3.1 канал 3, `09` §2/§6/§7, `07` §1 | CN-авторизация `s3worker`: 401 без серта, 403 чужой CN/чужая секция, 404 неизвестный раздел, 200/400 на 5 операциях | Task 5 (маршруты), Task 6 (проверка на живом mTLS) | 4 |
| §3.3, `00` §1–§2, `J` §1–§2, `enums` §12 | `POST /api/s3worker/heartbeat`: валидация, запись обычного ключа с `updated_unix`, `{"accepted":true}`, 400/503 | Task 3 | 4 |
| §3.3, §5.4, `00` §1–§2, `K` §1–§3, `enums` §13 | `POST /api/s3worker/server-cert`: `{"instance"}` → `cert_pem`/`key_pem`/`ca_pem`/`updated_unix`, само-выпуск, идемпотентность, 400/503 | Task 3, Task 6 | 4 + 2 |
| §7, `README.md:33-57`, `TESTS.md` | Гейты из трёх серий, зачистка, телеметрия, без скипов | Task 7 | — |

**Счётчики тестов (согласованы с шагами задач; база `cb9f6bd` по финальным гейтам этапа 4):**

| Набор | База | Новых | Итого ожидаемо |
|---|---|---|---|
| Task 2 (`S3WorkerSettingsKeysTests`, `S3WorkerSettingsStoreTests`) | 0 | 6 + 7 = 13 | 13 |
| Task 3 (`S3WorkerHeartbeatHandlerTests`, `S3WorkerServerCertHandlerTests`) | 0 | 4 + 4 = 8 | 8 |
| Task 4 (`S3WorkerSettingsHandlerTests`) | 0 | 8 | 8 |
| Task 5 (`S3WorkerRoutesTests`) | 0 | 7 | 7 |
| `DataCluster.EtcdNode.UnitTests` | 660 | 36 | **696** |
| Все 7 юнит-серий (`70 / 92 / 128 / 28 / 660 / 177 / 160`) | 1315 | 36 | **1351** |
| `DataCluster.EtcdNode.IntegrationTests` | 112 | 9 | **121** |
| `DataCluster.AdminPanel.IntegrationTests` | 12 | 0 | **12** |

## 3. Карта файлов, порядок и параллельность

### 3.1. Создаёт этап 5 (новые файлы)

| Файл | Задача | Ответственность |
|---|---|---|
| `src/DataCluster.EtcdNode.Core/Workers/S3WorkerSettingsKeys.cs` | Task 2 | Константы доменов `/s3/clusters/`, `/s3worker/`; `IsDomainKey`, `IsDomainPrefix`, `S3WorkerValidationException` |
| `src/DataCluster.EtcdNode.Core/Workers/S3WorkerSettingsStore.cs` | Task 2 | Атомарная батч-запись одним txn, чтение по точным префиксам (дедупликация, `Ordinal`), удаление по точным префиксам с подсчётом `deleted` |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/S3WorkerSettingsKeysTests.cs` | Task 2 | 6 тестов границ доменов и base64 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/S3WorkerSettingsStoreTests.cs` | Task 2 | 7 тестов store на `FakeEtcdGateway` |
| `src/DataCluster.EtcdNode.App/Api/Operations/S3WorkerHeartbeatHandler.cs` | Task 3 | Валидация тела heartbeat, запись через `WorkerCoordinationStore`, `{"accepted":true}`, 400/503 |
| `src/DataCluster.EtcdNode.App/Api/Operations/S3WorkerServerCertHandler.cs` | Task 3 | Валидация `{"instance"}`, вызов `WorkerServerCertIssuer.IssueForWorkerAsync("s3worker", …)`, DTO ровно из 4 полей, 400/503 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/S3WorkerHeartbeatHandlerTests.cs` | Task 3 | 4 теста обработчика heartbeat |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/S3WorkerServerCertHandlerTests.cs` | Task 3 | 4 теста обработчика выдачи серта |
| `src/DataCluster.EtcdNode.App/Api/Operations/S3WorkerSettingsHandler.cs` | Task 4 | Парс/валидация всех трёх тел настроек, DTO `written`/`items`/`deleted`, 400/503 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/S3WorkerSettingsHandlerTests.cs` | Task 4 | 8 тестов обработчика настроек |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/S3WorkerRoutesTests.cs` | Task 5 | 7 Kestrel-тестов маршрутов, кодов и метрик |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/S3WorkerSettingsEndpointTests.cs` | Task 6 | 5 WAF+etcd сценариев настроек/heartbeat/sert на настоящем etcd |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/S3WorkerSectionMtlsTests.cs` | Task 6 | 4 живых mTLS-сценария: CN `s3worker` × 5 операций, чужой CN, без серта, получения серта |

### 3.2. Изменяет этап 5 (только аддитивные вставки / точечный канон)

| Файл | Задача | Объём правки |
|---|---|---|
| `arch/etcdnode/08-operability.md` | Task 1 | §4 строки 122–129: «8 операций» → «9 операций», добавить `s3worker-settings-delete`, заменить «отдельная метка для `settings/delete` не вводится» на указание метки `s3worker-settings-delete` |
| `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | Task 5 | +5 блоков `MapPost("/api/s3worker/...")` и +строки заголовка-комментария; существующие строки не переставлять |
| `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` | Task 5 | +1 строка комментария с `s3worker-*` после строки 15; код счётчика не менять |
| `src/DataCluster.EtcdNode.App/Program.cs` | Task 5 | +4 регистрации DI после последней регистрации `WorkerReconcileProcess`; существующие строки не переставлять |

### 3.3. Файлы, которые этап 5 НЕ ТРОГАЕТ

- Весь `arch/etcdnode/**`, кроме `08-operability.md` §4; `spec.md`, `draft.md`, `stage-1/*`…`stage-4/*`, `stage-7/*`, `AGENTS.md`, `README.md`, `src/Directory.*.props`, `src/DataCluster.slnx`, `docker/**`, `deploy/**`, `frontend/**`.
- `EtcdNodeApiAuthMiddleware.cs` (CN-логика уже готова; комментарии — см. §1, неаддитивные правки не выполняются), `WorkerServerCertIssuer.cs`, `WorkerContainerLister.cs`, `WorkerCoordinationStore.cs`, `AdminPanelKeysHandler.cs`, `WorkerCountHandler.cs`, `AdminPanelWorkersHandler.cs`, `LeaderTick.cs`, `ReconcileLoop.cs`, `Options.cs`, `SettingsKeys.cs`, `SettingsValidation.cs`, `EtcdStartupChecks.cs`, `LeaderTickTests.cs`.
- Панель, StartupPanel, Shared.* (кроме чтения existing `IEtcdGateway`), все тесты этапов 2–4.

### 3.4. Порядок исполнения и параллельность

```text
Task 1 (канон 08-operability.md §4, ДО кода)
   │
   ├── Task 2 (Core: S3WorkerSettingsKeys + S3WorkerSettingsStore + юниты) ──┐
   └── Task 3 (App: S3WorkerHeartbeatHandler + S3WorkerServerCertHandler) ──┤
                       │                                                    │
                       └──> Task 4 (App: S3WorkerSettingsHandler) ──────────┤
                                                                            ▼
                                     Task 5 (ApiModule + EtcdApiMetrics + Program.cs + route-тесты)
                                                                            │
                                                                            ▼
                                     Task 6 (интеграции WAF+etcd и живой mTLS)
                                                                            │
                                                                            ▼
                                                                     Task 7 (гейты)
```

- **Последовательно:** `1` → `{2, 3}` → `4` (ждёт 2, может идти параллельно с 3) → `5` (ждёт 2, 3, 4) → `6` → `7`.
- **Параллельно (до 2 задач одновременно, файлы попарно не пересекаются):** `Task 2 + Task 3`; `Task 3 + Task 4` (если Task 3 ещё работает). Множества файлов Tasks 2–6 попарно не пересекаются; Task 7 файлов не меняет.
- Тяжёлые прогоны (Release-сборка, `E2ePrepare`, интеграционные серии) идут по очереди, один в момент времени; лёгкие юнит-тесты допустимы параллельно. Подтверждение слота у лида задачи требуется до первого тяжёлого прогона.

## 4. Задачи

### Task 1: Канон до кода — метрика 5-й операции `/api/s3worker/settings/delete`

**Цель:** устранить расхождение `08-operability.md` §4 с `07-api.md` §2 и `09-api-sections.md` §2 до касания кода.

**Файлы:** Modify `arch/etcdnode/08-operability.md` (§4, строки 122–129).

**Шаги:**
- [ ] **Шаг 1 (красная фаза канона):** `grep -n 's3worker-settings-delete' arch/etcdnode/08-operability.md > /tmp/datacluster-stage5-checks/t1-canon-red.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t1-canon-red.log` → `EXIT=1`, пустой вывод: метка 5-й операции в перечне отсутствует; `grep -n '8 операций воркеров\|отдельная метка для' arch/etcdnode/08-operability.md` → две строки (`122` — «Дополнительно 8 операций воркеров», `129` — «отдельная метка для `settings/delete` не вводится»; причина расхождения; шаблон без обратных кавычек, т. к. в каноне `settings/delete` взят в них).
- [ ] **Шаг 2 (зелёная фаза, точечная правка):** в §4 заменить «Дополнительно 8 операций воркеров» на «Дополнительно 9 операций воркеров»; в перечень после `s3worker-settings-read` вставить `s3worker-settings-delete`; строку «Метки `admin-post-worker-server-cert`, `admin-get-worker-server-cert` и `s3worker-server-cert` учитывают по-контейнерные операции; набор имён меток не меняется, отдельная метка для `settings/delete` не вводится.» заменить на «Метки `admin-post-worker-server-cert`, `admin-get-worker-server-cert` и `s3worker-server-cert` учитывают по-контейнерные операции; метка `s3worker-settings-delete` учитывает операцию удаления настроек воркера.» Прочие разделы канона не менять.
- [ ] **Шаг 3 (проверка канона):** `grep -nE '9 операций воркеров|s3worker-settings|s3worker-heartbeat|s3worker-server-cert|s3worker-settings-delete' arch/etcdnode/08-operability.md > /tmp/datacluster-stage5-checks/t1-canon-green.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t1-canon-green.log` → `EXIT=0`, все 5 подстрок (`s3worker-settings` встречается в трёх метках) найдены; `git diff --stat arch/etcdnode/` → ровно 1 файл `08-operability.md`.

**Критерии готовности:** канон описывает ровно 5 `s3worker-*` метрик, `git diff` канона — только §4 `08-operability.md`; код не тронут.

**Риски:** правка шире §4 заденет сертные разделы этапа 4 → правка строго в 3 фрагментах §4. **Откат:** `git checkout -- arch/etcdnode/08-operability.md`.

---

### Task 2: Core — границы доменов `/s3/clusters/` и `/s3worker/` и store настроек

**Цель:** создать контрактный слой доменных ключей и gateway-операций записи/чтения/удаления с атомарностью батча и строгой границей префиксов (`00-etcd-contract.md` §1–§2, `07-api.md` §2).

**Файлы:**
- Create: `src/DataCluster.EtcdNode.Core/Workers/S3WorkerSettingsKeys.cs`
- Create: `src/DataCluster.EtcdNode.Core/Workers/S3WorkerSettingsStore.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/S3WorkerSettingsKeysTests.cs` (6 тестов)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/Workers/S3WorkerSettingsStoreTests.cs` (7 тестов)

**Interfaces:**
```csharp
using System.Text.Json.Serialization;
using DataCluster.Shared.Etcd.Client;
namespace DataCluster.EtcdNode.Core.Workers;

public sealed class S3WorkerValidationException(string message) : Exception(message);

public static class S3WorkerSettingsKeys
{
    public const string ClustersPrefix = "/s3/clusters/";
    public const string WorkerPrefix = "/s3worker/";
    // Ключ ЗАПИСИ: начинается с одного из доменов и имеет НЕПУСТОЙ хвост после префикса.
    public static bool IsDomainKey(string? key);
    // Префикс ЧТЕНИЯ/УДАЛЕНИЯ: начинается с одного из доменов (корень домена допустим).
    public static bool IsDomainPrefix(string? prefix);
    // Строгий base64 без пробелов: Convert.TryFromBase64String.
    public static bool IsValidBase64(string? value);
}

public sealed record S3WorkerSettingItem(string Key, string ValueB64);
public sealed record S3WorkerReadItem(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value_b64")] string ValueB64,
    [property: JsonPropertyName("mod_revision")] ulong ModRevision,
    [property: JsonPropertyName("version")] ulong Version);

public sealed class S3WorkerSettingsStore(IEtcdGateway gateway)
{
    // Один txn без compare со всеми TxnOp.Put(key, decodedBase64Utf8, null);
    //return Written == items.Count (или Failed при отказе txn).
    public Task<Result<int>> WriteBatchAsync(
        IReadOnlyList<(string Key, string Value)> items, CancellationToken ct);
    // RangeAsync по каждому уникальному префиксу, дедупликация по ключу,
    // сортировка Ordinal; ValueB64 = base64 UTF-8 байтов значения из etcd.
    public Task<Result<IReadOnlyList<S3WorkerReadItem>>> ReadAsync(
        IReadOnlyList<string> prefixes, CancellationToken ct);
    // RangeAsync по уникальным префиксам → один txn с TxnOp.Delete(key, Prefix:false)
    // по каждому уникальному ключу; deleted = число выбранных ключей (0 → без txn).
    public Task<Result<int>> DeleteAsync(
        IReadOnlyList<string> prefixes, CancellationToken ct);
}
```
Все вызовы gateway — на `EtcdDomainKeys.LocalEndpoint` (локальный etcd агента через gateway с кредами `root`, `00-etcd-contract.md` §2, `07-api.md` §2). Значение `value_b64` декодируется в UTF-8 строку для записи; при чтении кодируется обратно в base64. Ключи доменов и валидация — только здесь, без дублирования в обработчике.

- [ ] **Шаг 1 (RED): написать 13 тестов и зафиксировать причину падения**
  - `S3WorkerSettingsKeysTests` (6):
    1. `IsDomainKey_AllowsOnlyInsideTwoDomains_WithNonEmptyTail`: `/s3/clusters/c1/config`, `/s3worker/leader`, `/s3worker/claims/c1` → `true`; `/s3/clusters/`, `/s3worker/`, `/s3/clusters`, `/s3worker`, `/settings/x`, `/workers/x`, `/etcd/config`, `s3/clusters/c1/config`, `/s3/clusters-extra/x`, `/s3worker-extra/x`, `""`, `null` → `false`.
    2. `IsDomainPrefix_AllowsDomainRoots_RejectsOutsideAndWithoutLeadingSlash`: `/s3/clusters/`, `/s3worker/`, `/s3/clusters/c1/`, `/s3/clusters/c1/config`, `/s3worker/leader` → `true`; `/s3/clusters`, `/s3worker`, `/s3`, `/settings/`, `/workers/`, `/etcd/`, `/api/`, `s3/clusters/`, `""`, `null` → `false`.
    3. `IsValidBase64_AcceptsEmptyAndValid_RejectsWhitespaceAndGarbage`: `""`, `"e30="` (`{}`), `"AQID"` → `true`; `"!!!"`, `"e30= "`, `"ab c"`, `"A"`, `null` → `false`.
    4. `ValidationException_IsPublic` — проверка типа `S3WorkerValidationException : Exception`.
    5. `DomainPrefixes_AreOrdinal_NotCaseInsensitive`: `/S3/CLUSTERS/x`, `/s3worker/X` (второе `true`, первое `false` — сравнение `StringComparison.Ordinal`).
    6. `S3WorkerSettingItem_AndReadItem_RecordsExposeExpectedFields`: проверка полей `Key`, `ValueB64`, `ModRevision`, `Version`.
  - `S3WorkerSettingsStoreTests` (7, `FakeEtcdGateway`):
    7. `WriteBatch_SingleTxnWithAllPuts_DecodesBase64Utf8`: 3 записи в двух доменах → `Written == 3`, `fake.TxnCalls == 1`, в `req.Success` ровно 3 `TxnOp.Put` с декодированными UTF-8 значениями, `req.Compare` пуст, `Put.Lease == null`.
    8. `WriteBatch_TxnErrorOrFailure_ReturnsFailedWithoutPartialStore`: `TxnError` → `Failed`, `Store` не изменён; `TxnRequest` с `Succeeded=false` (через локальный декоратор gateway) → `Failed`, `Store` не изменён.
    9. `Read_OverlappingPrefixes_Deduplicates_SortsOrdinal_AndEncodesBase64`: `/s3/clusters/g1/`, `/s3/clusters/g1/config`, `/s3worker/leader`; засеять 3 ключа + чужой `/settings/x` → 3 элемента в порядке `Ordinal`, `value_b64` соответствует значению, `mod_revision`/`version` из `Kv`, `RangeRequests[].Endpoint == "http://localhost:2379"`, префиксы не повторяются.
    10. `Read_EmptyResult_ReturnsEmptyList_Success`: совпадений нет → `Success([])`, `RangeAsync` вызывался.
    11. `Read_RangeError_ReturnsFailed`: `RangeError` → `Failed`.
    12. `Delete_ExactKeyPrefix_DeletesOnlyMatchingKeys_AndCountsUnique`: засеять `/s3/clusters/g1/config`, `/s3/clusters/g1/endpoints`, `/s3/clusters/g2/config`, `/s3worker/leader`, `/settings/x`; префиксы `["/s3/clusters/g1/config", "/s3/clusters/g1/", "/s3/clusters/g1/"]` → `deleted == 2`, удалены только два ключа `g1`, `txn` один с 2 `TxnOp.Delete(key, Prefix:false)`, `/settings/x` и `g2` целы.
    13. `Delete_NoMatches_ReturnsZero_WithoutTxn_AndPropagatesEtcdError`: пусто → `deleted == 0`, `TxnCalls == 0`; `RangeError` → `Failed`; `TxnError` → `Failed`.
  - Команда красной фазы (сборка отдельно от тестов):
    `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage5-checks/t2-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t2-red-build.log`
   - Ожидаемо: `EXIT=1`, `error CS0246: The type or namespace name 'S3WorkerSettingsKeys' could not be found` и `error CS0246: ... 'S3WorkerSettingsStore' could not be found` (причина: новые типы ещё не созданы; пространство имён `DataCluster.EtcdNode.Core.Workers` уже существует, `WorkerCoordinationStore.cs:3`).

- [ ] **Шаг 2 (GREEN): минимальная реализация**
   - `S3WorkerSettingsKeys`: `StartsWith(prefix, StringComparison.Ordinal)`; `IsDomainKey` требует `key.Length > prefix.Length`; `IsDomainPrefix` допускает `key == prefix`; `IsValidBase64` — `value is not null && value.All(c => !char.IsWhiteSpace(c)) && Convert.TryFromBase64String(value, new byte[(value.Length * 3 + 3) / 4], out _)` (пустая строка `""` допустима, пробелы запрещены; согласовано с тестом №3 и `07-api.md:212`).
   - `S3WorkerSettingsStore`: `WriteBatchAsync` — один `TxnAsync(LocalEndpoint, TxnRequest.Of([], items.Select(i => new TxnOp.Put(i.Key, i.Value, null)).ToArray()))` (значения уже декодированы в UTF-8 вызывающим `S3WorkerSettingsHandler`, повторного декодирования нет); при `IsSuccess == false` возвращает `Failed`; при `Succeeded == false` — `Failed(new ApplicationException("settings batch txn rejected"))`; иначе `Success(items.Count)`. `ReadAsync` — `SortedDictionary<string, Kv>(StringComparer.Ordinal)` по уникальным префиксам; `RangeAsync` при ошибке сразу `Failed`; `ValueB64` = `Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value))`, `ModRevision`/`Version` из `Kv`. `DeleteAsync` — тот же сбор ключей по уникальным префиксам; при `Count == 0` → `Success(0)`; иначе один `TxnRequest.Of([], keys.Select(k => new TxnOp.Delete(k, Prefix:false)).ToArray())` → `Success(keys.Count)` либо `Failed`.

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage5-checks/t2-green-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t2-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~S3WorkerSettings" > /tmp/datacluster-stage5-checks/t2-green-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t2-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 13, Skipped: 0, Total: 13`.

**Риски:** неверная трактовка доменной границы может открыть `/settings/**` → тесты 1–2 и 12 проверяют точные списки; неатомарный батч (несколько `PutAsync`) → тест 7 требует ровно один txn. **Откат:** удалить 4 новых файла.

---

### Task 3: App — обработчики `POST /api/s3worker/heartbeat` и `POST /api/s3worker/server-cert`

**Цель:** реализовать валидацию и обработку координационной отметки (`00-etcd-contract.md` §1, `J` §1–§2) и выдачу серверного серта своего контейнера через ядро этапа 4 (`07-api.md` §2, `K` §1–§3).

**Файлы:**
- Create: `src/DataCluster.EtcdNode.App/Api/Operations/S3WorkerHeartbeatHandler.cs`
- Create: `src/DataCluster.EtcdNode.App/Api/Operations/S3WorkerServerCertHandler.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/S3WorkerHeartbeatHandlerTests.cs` (4 теста)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/S3WorkerServerCertHandlerTests.cs` (4 теста)

**Interfaces:**
```csharp
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
namespace DataCluster.EtcdNode.App.Api.Operations;

public sealed record S3WorkerHeartbeatResponse(
    [property: JsonPropertyName("accepted")] bool Accepted);

public sealed class S3WorkerHeartbeatHandler(
    WorkerCoordinationStore store, TimeProvider time)
{
    // 400 — S3WorkerValidationException; 503 — прочий Result.Failed.
    public Task<Result<S3WorkerHeartbeatResponse>> HandleAsync(Stream body, CancellationToken ct);
}

public sealed record S3WorkerServerCertResponse(
    [property: JsonPropertyName("cert_pem")] string CertPem,
    [property: JsonPropertyName("key_pem")] string KeyPem,
    [property: JsonPropertyName("ca_pem")] string CaPem,
    [property: JsonPropertyName("updated_unix")] long UpdatedUnix);

public sealed class S3WorkerServerCertHandler(WorkerServerCertIssuer issuer)
{
    // 400 — S3WorkerValidationException; 503 — любой отказ issuer (404/409 не используются).
    public Task<Result<S3WorkerServerCertResponse>> HandleAsync(Stream body, CancellationToken ct);
}
```
`S3WorkerValidationException` — из `DataCluster.EtcdNode.Core.Workers` (Task 2); Task 3 ссылается на неё, но не создаёт повторно.

- [ ] **Шаг 1 (RED): написать 8 тестов и зафиксировать причину падения**
  - `S3WorkerHeartbeatHandlerTests` (4):
    1. `Handle_ValidBody_WritesPlainHeartbeatWithUpdatedUnix_AndReturnsAccepted`: `FakeTimeProvider(T)`, тело `{"instance":"w1","address":"https://s3worker-0123456789abcdef:8080","leader_claim":true,"unix":T-5}` → `Success(Accepted: true)`, в `fake.Store["/workers/coordination/s3worker/heartbeats/w1"]` JSON с `address`, `leader_claim=true`, `unix=T-5`, `updated_unix=T`; `PutAsync` с `lease: null`, `Endpoint == "http://localhost:2379"`.
    2. `Handle_InvalidBody_Returns400_WithoutEtcdCalls`: пустой `instance`, `http://s3worker:8080`, `https://`, `""`, `leader_claim:"true"`, `unix:0`, `unix:-1`, отсутствующие поля, `{}`, `not-json`, `null` → `Error is S3WorkerValidationException`, `fake.Store` пуст.
    3. `Handle_EtcdFailure_ReturnsFailed`: `FailPutKeys` на ключе отметки → `IsSuccess == false`, `Error is not S3WorkerValidationException` (503).
    4. `Handle_ResponseContainsOnlyAcceptedField`: сериализация ответа имеет ровно поле `accepted`.
   - `S3WorkerServerCertHandlerTests` (4, поддельный `Func<...>` контейнеров + настоящий `WorkerServerCertIssuer` с `FakeEtcdGateway` и `TestPki.GenerateCa`; обязательно засеять `fake.StatusPayload` с непустым `LeaderMemberId` и `fake.Members` с записью лидера и непустым `ClientUrls[0]` по образцу `WorkerServerCertIssuerTests.cs:425–431`, как в Task 5 Шаг 1, иначе `EtcdLeaderEndpoint.ResolveAsync` даст 503 вместо `Success` в тестах №5–6):
    5. `Handle_ValidInstance_DelegatesToIssuer_AndReturnsOnlyFourFields`: `POST {"instance":"inst-a"}` → `Success`, JSON имеет ровно `{"cert_pem","key_pem","ca_pem","updated_unix"}`, `ca_pem == client_ca_pem` главного ключа, строка ответа не содержит `client_ca_key_pem`, в etcd создан `/workers/api_tls/servers/s3worker/inst-a` с CN/SAN DNS-имени контейнера.
    6. `Handle_Repeat_IsIdempotent`: повтор возвращает те же `cert_pem`, `key_pem`, `updated_unix`.
    7. `Handle_InvalidBody_Returns400_WithoutIssuerCalls`: `{}`, `{"instance":""}`, `{"instance":null}`, `{"instance":5}`, `not-json` → `S3WorkerValidationException`, ключи не создаются.
    8. `Handle_MissingCaOrEtcdFailure_ReturnsFailed_503Mapping`: удалить `client_ca_key_pem` → `Failed(WorkerServerCertMissingCaException)`; `GetError` → `Failed`; ни в одном ответе нет секретов.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage5-checks/t3-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t3-red-build.log`
  - Ожидаемо: `EXIT=1`, `error CS0246: The type or namespace name 'S3WorkerHeartbeatHandler' could not be found`, `error CS0246: ... 'S3WorkerServerCertHandler' could not be found` (причина: обработчики ещё не созданы).

- [ ] **Шаг 2 (GREEN): минимальная реализация**
  - Оба обработчика читают тело через `JsonDocument.ParseAsync(body, cancellationToken: ct)` в `try/catch (JsonException)`, требуют `RootElement.ValueKind == Object`, проверяют типы полей (`JsonValueKind.String`/`True`/`False`/`Number`), при нарушении возвращают `Failed(new S3WorkerValidationException("..."))` без обращения к etcd.
  - `S3WorkerHeartbeatHandler`: `instance` непустой (`!string.IsNullOrWhiteSpace`), `address` — абсолютный `https`-URL с непустым хостом (`Uri.TryCreate(..., UriKind.Absolute)` + `uri.Scheme == Uri.UriSchemeHttps`), `leader_claim` строго bool, `unix` int64 `> 0`; `updated_unix = time.GetUtcNow().ToUnixTimeSeconds()`; вызов `store.WriteHeartbeatAsync("s3worker", instance, new WorkerHeartbeat(address, claim, unix, updatedUnix), EtcdDomainKeys.LocalEndpoint, ct)`; результат → `Result<S3WorkerHeartbeatResponse>.Success(new(true))` либо `Failed(error)`.
  - `S3WorkerServerCertHandler`: `instance` непустой; вызов `issuer.IssueForWorkerAsync("s3worker", instance, ct)`; при успехе мапим 4 поля в `S3WorkerServerCertResponse` (без `Type`/`Instance`), при отказе пробрасываем `error` (маршрут мапит любой отказ в 503).

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~S3WorkerHeartbeatHandlerTests|FullyQualifiedName~S3WorkerServerCertHandlerTests" > /tmp/datacluster-stage5-checks/t3-green-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t3-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 8, Skipped: 0, Total: 8`.

**Риски:** `WorkerServerCertIssuer` требует перечисления атрибутированных контейнеров — в WAF-тестах подменяется только `containers`, в живых сценариях Task 6 используется настоящий docker-факт; утечка `client_ca_key_pem` в ответе исключена DTO из 4 полей (тест 5). **Откат:** удалить 4 новых файла.

---

### Task 4: App — обработчик `POST /api/s3worker/settings`, `/settings/read`, `/settings/delete`

**Цель:** валидация трёх тел операций настроек и делегирование в `S3WorkerSettingsStore` с кодами 400/503 (`07-api.md` §2).

**Файлы:**
- Create: `src/DataCluster.EtcdNode.App/Api/Operations/S3WorkerSettingsHandler.cs`
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/S3WorkerSettingsHandlerTests.cs` (8 тестов)

**Interfaces:**
```csharp
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Workers;
namespace DataCluster.EtcdNode.App.Api.Operations;

public sealed record S3WorkerWriteResponse(
    [property: JsonPropertyName("written")] int Written);
public sealed record S3WorkerReadResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<S3WorkerReadItem> Items);
public sealed record S3WorkerDeleteResponse(
    [property: JsonPropertyName("deleted")] int Deleted);

public sealed class S3WorkerSettingsHandler(S3WorkerSettingsStore store)
{
    public Task<Result<S3WorkerWriteResponse>> WriteAsync(Stream body, CancellationToken ct);
    public Task<Result<S3WorkerReadResponse>> ReadAsync(Stream body, CancellationToken ct);
    public Task<Result<S3WorkerDeleteResponse>> DeleteAsync(Stream body, CancellationToken ct);
}
```
`S3WorkerReadItem`, `S3WorkerValidationException`, `IsDomainKey`, `IsDomainPrefix`, `IsValidBase64` — из `DataCluster.EtcdNode.Core.Workers` (Task 2).

- [ ] **Шаг 1 (RED): написать 8 тестов и зафиксировать причину падения**
  1. `Write_ValidBatch_ReturnsWritten_AndDelegatesDecodedValues`: `{"items":[{"key":"/s3/clusters/g1/config","value_b64":"e30="},{"key":"/s3worker/leader","value_b64":""}]}` → `Success(Written: 2)`, `fake.Store` содержит `"{}"` и `""`, ответ `{"written":2}`.
  2. `Write_EmptyArrayOrMissingItemsOrMalformedJson_400_WithoutEtcdCalls`: `{"items":[]}`, `{}`, `{"items":null}`, `{"items":"x"}`, `{"items":[null]}`, `not-json`, `""` → `S3WorkerValidationException`, `fake.TxnCalls == 0`.
  3. `Write_AnyInvalidEntry_RejectsWholeBatch_400`: валидная первая запись + вторая с ключом `/settings/x`, `/workers/x`, `/etcd/config`, `/s3/clusters`, `s3/clusters/g1/config`, `""`, невалидным `value_b64` (`"!!!"`), отсутствующим `key`/`value_b64`, нестроковым `key` → `S3WorkerValidationException`, `fake.Store` пуст, `TxnCalls == 0`.
  4. `Write_EtcdFailure_503`: `TxnError` → `Error is not S3WorkerValidationException` (503).
  5. `Read_ValidPrefixes_ReturnsItemsSortedOrdinal_NoDuplicates`: пересекающиеся префиксы `/s3/clusters/g1/` и `/s3/clusters/g1/config` + `/s3worker/leader` → `Items` без дублей, `Ordinal`, `value_b64`/`mod_revision`/`version` корректны; пустой результат → `Success(Items: [])`.
  6. `Read_InvalidPrefixes_400_WithoutEtcdCalls`: `{"prefixes":[]}`, `{}`, `{"prefixes":["/settings/"]}`, `{"prefixes":["/workers/"]}`, `{"prefixes":["/etcd/"]}`, `{"prefixes":["s3/clusters/g1/"]}`, `{"prefixes":["/s3/clusters"]}`, `{"prefixes":[null]}`, `{"prefixes":[5]}`, `not-json` → `S3WorkerValidationException`, `fake.RangeCalls == 0`.
  7. `Delete_ValidPrefixes_ReturnsDeletedCount_AndExactKeyPrefixDeletesOne`: засеять 3 ключа + `/settings/x`; `{"prefixes":["/s3/clusters/g1/config","/s3/clusters/g1/"]}` → `Success(Deleted: 2)`, `/settings/x` цел; `{"prefixes":["/s3worker/leader"]}` → `Deleted: 1`, удалён только точный ключ.
  8. `Delete_InvalidPrefixes_400_AndEtcdFailure_503`: пустой массив, `"/settings/"`, `"/workers/"`, `"/etcd/"`, без `/`, нестроковый элемент, битый JSON → `400` без etcd-вызовов; `RangeError` → `Failed` (503).
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage5-checks/t4-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t4-red-build.log`
  - Ожидаемо: `EXIT=1`, `error CS0246: The type or namespace name 'S3WorkerSettingsHandler' could not be found` (причина: обработчик ещё не создан).

- [ ] **Шаг 2 (GREEN): минимальная реализация**
   - Общий приватный `ParseBodyAsync(Stream, string field, CancellationToken)` → `JsonElement[]`: `JsonDocument.ParseAsync`, `RootElement.ValueKind == Object`, `TryGetProperty(field)`, `ValueKind == Array`, `GetArrayLength() > 0`, `element.Clone()` для каждого элемента (время жизни `JsonDocument` не выходит за метод, `JsonElement[]` не ссылается на освобождённый буфер), иначе `S3WorkerValidationException`; проверку типа элементов выполняют вызывающие методы (все элементы/materializуются до обращения к store — гарантия «любая невалидная запись отклоняет запрос целиком»).
   - `WriteAsync`: каждый элемент требует `ValueKind == Object` и строковые `key` и `value_b64`, `IsDomainKey(key)`, `IsValidBase64(value_b64)`; собрать `List<(string Key, string Value)> items` из проверенных элементов, декодировав значение через `Encoding.UTF8.GetString(Convert.FromBase64String(value_b64))`, и передать его в `store.WriteBatchAsync(items, ct)` → `S3WorkerWriteResponse` (повторного декодирования в store нет, `plan.md:209,211–212,247`; тест №1 ожидает `"{}"` и `""`).
   - `ReadAsync`/`DeleteAsync`: каждый элемент требует `ValueKind == String`, `GetString()` с `IsDomainPrefix`; затем `store.ReadAsync`/`store.DeleteAsync` → `S3WorkerReadResponse`/`S3WorkerDeleteResponse`.

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~S3WorkerSettingsHandlerTests" > /tmp/datacluster-stage5-checks/t4-green-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t4-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 8, Skipped: 0, Total: 8`.

**Риски:** partially applied batch при ошибке валидации → все проверки выполняются до вызова store (тесты 2–3, 6, 8); неверный base64 (`Convert.FromBase64String` игнорирует пробелы) → строгий `IsValidBase64` (тест 3). **Откат:** удалить 2 новых файла.

---

### Task 5: Маршруты `/api/s3worker/*`, метрики и DI

**Цель:** аддитивно зарегистрировать 5 POST-маршрутов с кодами 200/400/503 и метриками `etcdnode_api_operations_total`, подключить обработчики в DI.

**Файлы:**
- Modify: `src/DataCluster.EtcdNode.App/Api/ApiModule.cs` (после строки 294, до `POST /api/etcd/stop`)
- Modify: `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs` (+1 строка комментария после строки 15)
- Modify: `src/DataCluster.EtcdNode.App/Program.cs` (+4 регистрации DI после регистрации `WorkerReconcileProcess`)
- Test: `src/tests/DataCluster.EtcdNode.UnitTests/App/S3WorkerRoutesTests.cs` (7 тестов)

**Interfaces:** маршруты (резолв обработчиков через `context.RequestServices.GetRequiredService<T>()`, как `WorkerCountHandler` в `ApiModule.cs:195–221`, чтобы не ломать DI существующих Kestrel-хостов):

| Маршрут | Метрика `operation` | Коды |
|---|---|---|
| `POST /api/s3worker/settings` | `s3worker-settings` | 200, 400, 503 |
| `POST /api/s3worker/settings/read` | `s3worker-settings-read` | 200, 400, 503 |
| `POST /api/s3worker/settings/delete` | `s3worker-settings-delete` | 200, 400, 503 |
| `POST /api/s3worker/heartbeat` | `s3worker-heartbeat` | 200, 400, 503 |
| `POST /api/s3worker/server-cert` | `s3worker-server-cert` | 200, 400, 503 |

`S3WorkerValidationException` → 400, все прочие ошибки → 503; `metrics.Track(operation, GetStatusCode(response))` в каждом маршруте.

- [ ] **Шаг 1 (RED): написать 7 тестов и зафиксировать причину падения**
   Kestrel-хост по образцу `WorkerCountRouteTests.cs:32–91` (Meter + MeterListener ДО `EtcdApiMetrics`, `UseUrls("http://127.0.0.1:0")`, DI с `FakeEtcdGateway`, `WorkerCoordinationStore`, `S3WorkerSettingsStore`, тремя обработчиками и `WorkerServerCertIssuer` с переопределённым `containers`; `FakeEtcdGateway.StatusPayload` с непустым `LeaderMemberId` и `Members` с записью лидера и непустым `ClientUrls[0]` по образцу `WorkerServerCertIssuerTests.cs:425–431`, иначе `EtcdLeaderEndpoint.ResolveAsync` даст 503 вместо 200):
  1. `SettingsPost_200_WrittenAndMetric`: `{"items":[{"key":"/s3/clusters/g1/config","value_b64":"e30="}]}` → 200 `{"written":1}`, метрика `("s3worker-settings","200")`.
  2. `SettingsReadPost_200_ItemsAndMetric`: засеять ключ → 200 `{"items":[...]}`, метрика `("s3worker-settings-read","200")`.
  3. `SettingsDeletePost_200_DeletedAndMetric`: засеять ключ → 200 `{"deleted":1}`, метрика `("s3worker-settings-delete","200")`.
  4. `HeartbeatPost_200_AcceptedAndMetric`: валидное тело → 200 `{"accepted":true}`, метрика `("s3worker-heartbeat","200")`.
   5. `ServerCertPost_200_FourFieldsAndMetric`: засеять главный CA (в `/workers/api_tls/etcdnode`, с `client_ca_key_pem`), `StatusPayload`/`Members` лидера заданы в хосте, `POST {"instance":"inst-a"}` → 200 ровно 4 поля, метрика `("s3worker-server-cert","200")`.
  6. `AllRoutes_InvalidBody_400_AndMetrics`: для каждого из 5 маршрутов `{}` / `{"items":[]}` / `{"prefixes":[]}` → 400 и метрика `"400"`; `POST /api/s3worker/ping` → 404 (неизвестная операция).
   7. `AllRoutes_EtcdFailure_503_AndMetrics`: отдельная инъекция отказа нужного метода `FakeEtcdGateway` для каждой из 5 операций → 503 и метрика `"503"`:
     - `POST /settings` → `fake.TxnError` (отказ `TxnAsync` батч-записи);
     - `POST /settings/read` → `fake.RangeError` (отказ `RangeAsync`);
     - `POST /settings/delete` → `fake.RangeError` (или `fake.TxnError` при отказе на удалении);
     - `POST /heartbeat` → точный ключ `/workers/coordination/s3worker/heartbeats/<instance>` в `fake.FailPutKeys` (`PutAsync` через `WorkerCoordinationStore.WriteHeartbeatAsync`, `FakeEtcdGateway.cs:29,90–97`; `TxnError`/`RangeError` на heartbeat не влияют);
     - `POST /server-cert` → `fake.GetError` (отказ чтения главного CA, `WorkerServerCertIssuer.cs:206`) либо `fake.TxnError` (отказ атомарной записи серта, `WorkerServerCertIssuer.cs:183`); `RangeError` на server-cert не влияет.
  - Команда красной фазы: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage5-checks/t5-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t5-red-build.log` (сборка `EXIT=0`, т. к. тесты используют только существующие типы), затем:
    `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~S3WorkerRoutesTests" > /tmp/datacluster-stage5-checks/t5-red-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t5-red-test.log`
  - Ожидаемый красный результат: `Failed: 7, Passed: 0, Skipped: 0, Total: 7`; причина падения — `Expected: OK, Actual: NotFound` (маршруты `/api/s3worker/*` ещё не зарегистрированы, метрики не пишутся).

- [ ] **Шаг 2 (GREEN): аддитивная реализация**
  - `ApiModule.cs`: аддитивно вставить `using DataCluster.EtcdNode.Core.Workers;` после строки 6 (`using DataCluster.EtcdNode.App.Api.Operations;`) для `S3WorkerValidationException`; вставить 5 блоков `endpoints.MapPost(...)` перед `POST /api/etcd/stop`; в заголовок-комментарий дописать строку «Секция `/api/s3worker/*`: POST settings, settings/read, settings/delete, heartbeat, server-cert» и 5 имён метрик (только новые строки; существующие строки не переставлять).
  - `EtcdApiMetrics.cs`: дописать строку комментария с 5 `s3worker-*` операциями (код не менять).
  - `Program.cs`: после последней регистрации `WorkerReconcileProcess` добавить:
    - `builder.Services.AddSingleton<S3WorkerSettingsStore>();`
    - `builder.Services.AddSingleton<S3WorkerSettingsHandler>();`
    - `builder.Services.AddSingleton<S3WorkerHeartbeatHandler>(sp => new S3WorkerHeartbeatHandler(sp.GetRequiredService<WorkerCoordinationStore>(), sp.GetRequiredService<TimeProvider>()));`
    - `builder.Services.AddSingleton<S3WorkerServerCertHandler>(sp => new S3WorkerServerCertHandler(sp.GetRequiredService<WorkerServerCertIssuer>()));`

- [ ] **Шаг 3 (GREEN): проверка**
  - Сборка → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  - Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~S3WorkerRoutesTests" > /tmp/datacluster-stage5-checks/t5-green-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t5-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 7, Skipped: 0, Total: 7`.
  - Регрессия: полный `DataCluster.EtcdNode.UnitTests` → `Failed: 0, Passed: 696, Skipped: 0, Total: 696`.

**Риски:** добавление маршрутов в `ApiModule` может потребовать новые DI-регистрации в чужих хостах → резолв через `RequestServices` только при запросе; неаддитивная правка `ApiModule.cs`/`Program.cs` не требуется. **Откат:** `git checkout -- ApiModule.cs EtcdApiMetrics.cs Program.cs`, удалить `S3WorkerRoutesTests.cs`.

---

### Task 6: Интеграционные тесты — WAF+etcd и живой mTLS

**Цель:** подтвердить на настоящем etcd и живом mTLS-узле все 5 операций, CN-авторизацию `s3worker`, границы ключей, отметки и получение серверного серта своего контейнера, полную own-only чистку.

**Файлы:**
- Create: `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/S3WorkerSettingsEndpointTests.cs` (5 сценариев)
- Create: `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/S3WorkerSectionMtlsTests.cs` (4 сценария)

**Interfaces:**
- `S3WorkerSettingsEndpointTests` (`[Collection(EtcdApiCollection.Name)]`, `EtcdApiFixture fx`; каждый сценарий создаёт СОБСТВЕННЫЙ `EtcdNodeApiFactory`, `EtcdEndpoint = fx.Env.Endpoint`; в сценарии 5 decorate подменяет только `containers` у `WorkerServerCertIssuer` по образцу `WorkerServerCertEndpointTests.cs:54–68`): все ключи сценария — с GUID-префиксом `/s3/clusters/<guid>-.../` и `/s3worker/<guid>-.../`; `finally` удаляет только свои ключи и ассертит чистоту (как `WorkerServerCertEndpointTests.cs:70–95`).
- `S3WorkerSectionMtlsTests` (`[Collection(EtcdNodeServicesCollection.Name)]`, `EtcdNodeServicesEnvironment env`, `TestPki.IssueCertificate`): контур с `docker.sock` (`EtcdNodeServicesEnvironment.cs:100,118`) и главным CA в `/workers/api_tls/etcdnode` (`EtcdNodeServicesEnvironment.cs:279–287`) по образцу `WorkerServerCertLiveTests.cs:27–28`; клиент — `HttpClient` с `HttpClientHandler` (`ClientCertificates` с `TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, cn)`, `ServerCertificateCustomValidationCallback` по `env.ApiCaPem`) к `env.ApiEndpoint` (API node1) по образцу `WorkerServerCertLiveTests.cs:66–74`; все 4 сценария (6–9, включая CN-авторизацию на живом mTLS) остаются в этом выбранном контуре; для сценариев получения серта — свой GUID-контейнер из `EtcdNodeServicesEnvironment.ProbeImage` в сети `env.NetworkName` с тремя метками атрибуции (`datacluster.managed=true`, `datacluster.worker.type=s3worker`, `datacluster.worker.instance=<guid>`), создаётся/удаляется через host `DockerEngineFactory` по образцу `WorkerServerCertLiveTests.cs` (с polling до 30 с, без фиксированного sleep); точные ключи etcd читаются/удаляются через `env.Gateway` на `env.Endpoint`.

- [ ] **Шаг 1 (красная фаза / воспроизводимый дефект образа):** записать оба файла и выполнить на базовом образе до `DataCluster.E2ePrepare`; сборка и тесты — ОТДЕЛЬНЫМИ командами:
  Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage5-checks/t6-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t6-red-build.log` → `EXIT=0` (оба новых файла скомпилированы в `DataCluster.EtcdNode.IntegrationTests.dll`).
  Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~S3Worker" > /tmp/datacluster-stage5-checks/t6-red-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t6-red-test.log`
  Ожидаемо: `Failed: 8, Passed: 1, Skipped: 0, Total: 9` — сценарий 7 (`ForeignCn_403_NoCert_401_UnknownSection_404_AndS3WorkerCrossSection403`, проверка только CN-авторизации и 404 неизвестных путей) проходит уже на базовом образе (`EtcdNodeApiAuthMiddleware.cs:74–81,108–135`, `ApiSectionsTests.cs:149–166`); причина `Expected: OK, Actual: NotFound` (маршруты `/api/s3worker/*` отсутствуют в собранном образе) относится к остальным 8 сценариям (1–6, 8–9).

- [ ] **Шаг 2 (сценарии, 9 тестов):**
  - `S3WorkerSettingsEndpointTests` (WAF + настоящий etcd):
    1. `Settings_WriteReadDelete_RoundTrip_WithOverlappingPrefixes`: записать батч из 3 ключей (`/s3/clusters/<guid>/config`, `/s3/clusters/<guid>/nodes/n1/state`, `/s3worker/<guid>/leader`) → `{"written":3}`; прочитать по перекрывающимся префиксам → 3 элемента в `Ordinal`, без дублей, `value_b64`/`mod_revision`/`version` корректны; удалить по точному ключу и по префиксу → `{"deleted":3}`, повторный read → `{"items":[]}`.
    2. `Settings_EmptyArraysAndForeignPrefixes_400_NoEtcdMutations`: для write `{"items":[]}`, для read/delete `{"prefixes":[]}`, плюс `/settings/`, `/workers/`, `/etcd/`, `s3/clusters/<guid>/config` (без `/`), `/s3/clusters` (без `/`), `/s3worker-other/<guid>/x` → 400, заранее засеянный ключ не изменён/не удалён.
    3. `SettingsWrite_OneBadEntry_RejectsWholeBatch_400`: валидный первый + `/settings/<guid>/mode` второй → 400, ни один ключ не записан.
    4. `Heartbeat_WritesCoordinationKey_AndPanelSeesStatus`: `{"instance":"<guid>","address":"https://s3worker-<guid>:8080","leader_claim":true,"unix":now}` → `{"accepted":true}`; читаем `/workers/coordination/s3worker/heartbeats/<guid>` через `env.Gateway` → 4 поля, `updated_unix > 0`; `GET /api/admin-panel/workers/s3worker` содержит `<guid>` со статусом `ACTIVE` и `leader=true` (связка с этапом 2, `J` §2–§3); `finally` удалить точный ключ и ассертить чистоту.
    5. `ServerCert_SelfIssuesReadsFromEtcd_AndIdempotent`: главный CA `TestPki.GenerateCa`, containers `[("<guid>","s3worker-<guid>")]`; `POST {"instance":"<guid>"}` → 200 ровно 4 поля, `ca_pem == client_ca_pem`, `ApiTlsValidator.IsWorkerServer(cert, ca, "s3worker-<guid>", now)`, `client_ca_key_pem` не в теле/ключах; повтор → те же `cert_pem`/`key_pem`/`updated_unix`; `{"instance":"unknown"}` и `{}` → 400-не-503? По канону `07-api.md:258–260`: 400 — невалидное тело; неизвестный `instance` → 503 (отказ issuer). Проверить `{}` → 400, `{"instance":"unknown"}` → 503, без создания ключа; `CA_MISSING` → 503. `finally` восстановить главный ключ и удалить точный ключ серта.
   - `S3WorkerSectionMtlsTests` (живой контур `EtcdNodeServicesEnvironment`, `env.ApiEndpoint` = API node1):
    6. `S3WorkerCert_AllFiveOperations_Authorized_200Or400`: CN `s3worker` → `POST /settings` с GUID-ключом → 200, `.../settings/read` → 200, `.../settings/delete` → 200, `.../heartbeat` с GUID-instance → 200 `{"accepted":true}`, `.../server-cert` с `{}` → 400 (маршрут достигнут под mTLS); `finally` удалить GUID-ключи настроек и отметки, ассерт чистоты.
    7. `ForeignCn_403_NoCert_401_UnknownSection_404_AndS3WorkerCrossSection403`: CN `adminpanel`, `etcdnode`, `panel`, `intruder` → 403 на всех 5 путях; без серта → 401 на всех 5; CN `s3worker` на `/api/admin-panel/config` и `/api/etcd/config` → 403; `/api/unknown/x` → 404; `/api/s3worker/ping` с CN `s3worker` → 404.
     8. `Live_ServerCert_AttributedContainer_ReceivesOwnCert_ChainToMainCa_Idempotent`: свой GUID-контейнер из `EtcdNodeServicesEnvironment.ProbeImage` в `env.NetworkName` с 3 метками; `POST /api/s3worker/server-cert {"instance":"<guid>"}` с CN `s3worker` → 200, ровно 4 поля, `ca_pem == env.ApiCaPem` (главный CA контура `EtcdNodeServicesEnvironment`), серт по ключу `/workers/api_tls/servers/s3worker/<guid>` валиден на DNS-имя своего контейнера (`ApiTlsValidator.IsWorkerServer`), повтор идемпотентен; `finally` удалить только свой контейнер и точный ключ через `env.Gateway`, снять телеметрию ДО удаления.
     9. `Live_ServerCert_UnknownInstance_503_Without404Or409`: `{"instance":"<guid>-absent"}` с CN `s3worker` → 503 (не 404/409; главный CA и docker-факт доступны, отказ issuer по неизвестному `instance`), ключ не создан, теле ответа без PEM/секретов.

- [ ] **Шаг 3 (зелёная фаза, проверка — сборка и тесты ОТДЕЛЬНЫМИ командами):**
  Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage5-checks/t6-green-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t6-green-build.log` → `EXIT=0`.
  Пересборка образа (обязательна после правок agента): `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage5-checks/t6-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t6-e2eprepare.log` → `EXIT=0`, `[PHASE] e2e-prepare: done in ...`.
  Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~S3Worker" > /tmp/datacluster-stage5-checks/t6-green-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/t6-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 9, Skipped: 0, Total: 9`.
  Зачистка snapshot-методом §6.2 после серии, лог `/tmp/datacluster-stage5-checks/t6-cleanup.log`, три `DIFF_*_EXIT=0`.

**Риски:** (1) коллизия общего тега `datacluster/etcdnode:dev` с другими worktree (зафиксировано в `stage-4/lead-log.md:31,36`) — перед интеграциями обязательна пересборка `E2ePrepare` из этого worktree; (2) чужой живой контур `etcd-node-8e52-*` может дать фейлы вне области этапа — не чинить, зафиксировать; (3) `WorkerContainerLister` фильтрует контейнер по `InspectContainerAsync.Networks` — GUID-контейнер создаётся в `env.NetworkName`; (4) часы воркера и агента могут расходиться на 1–2 с — в сценарии 4 `unix=now`, пороги 30/90 с с запасом. **Откат:** удалить 2 новых файла; ключи/контейнеры удаляются `finally` сценариев.

---

### Task 7: Финальные гейты этапа 5

**Цель:** прогнать полный гейт EtcdNode-кода из трёх серий на свежем Release, зафиксировать телеметрию и итоговый объём изменений, без скипов и без изменения бюджетов.

**Условие старта:** подтверждение слота у лида задачи ПЕРЕД первым тяжёлым прогоном; прогоны строго по очереди, один в момент времени.

**Файлы:** нет (только логи `/tmp/datacluster-stage5-checks/`).

- [ ] **Шаг 1. Release-сборка (отдельная команда)**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage5-checks/gate-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
- [ ] **Шаг 2. Все 7 юнит-серий (отдельные команды, `--no-build`)**
  `for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo > "/tmp/datacluster-stage5-checks/gate-unit-$p.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage5-checks/gate-unit-$p.log"; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' "/tmp/datacluster-stage5-checks/gate-unit-$p.log" > "/tmp/datacluster-stage5-checks/gate-unit-$p-check.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage5-checks/gate-unit-$p-check.log"; done > /tmp/datacluster-stage5-checks/gate-unit-loop.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-unit-loop.log`
  → 7 логов `EXIT=0` и 7 `grep`-проверок `EXIT=0` (две независимые проверки: `Failed: 0` и `Skipped: 0`); счётчики `70 / 92 / 128 / 28 / 696 / 177 / 160` = **1351**.
- [ ] **Шаг 3. `DataCluster.E2ePrepare` (отдельная команда)**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage5-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-e2eprepare.log` → `EXIT=0`, `[PHASE] e2e-prepare: done in … s — tests can be run`; 3 образа (etcdnode, startup-panel, adminpanel), publish на хосте, в образ только артефакты, без пуша в registry.
- [ ] **Шаг 4. Интеграции AdminPanel + зачистка**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage5-checks/gate-int-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-int-adminpanel.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+12, Skipped:[[:space:]]+0, Total:[[:space:]]+12' /tmp/datacluster-stage5-checks/gate-int-adminpanel.log > /tmp/datacluster-stage5-checks/gate-int-adminpanel-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-int-adminpanel-check.log` → `EXIT=0`, `grep`-проверка `EXIT=0`; зачистка по §6.2.
- [ ] **Шаг 5. Интеграции EtcdNode + зачистка**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage5-checks/gate-int-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-int-etcdnode.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+121, Skipped:[[:space:]]+0, Total:[[:space:]]+121' /tmp/datacluster-stage5-checks/gate-int-etcdnode.log > /tmp/datacluster-stage5-checks/gate-int-etcdnode-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-int-etcdnode-check.log` → `EXIT=0`, `grep`-проверка `EXIT=0`; отдельный гейт Task 6 (`--filter "FullyQualifiedName~S3Worker"` → `Passed: 9`) и зачистка по §6.2. Фейлы вне области этапа не чинить: зафиксировать тест, команду, коммит, ошибку, артефакты.
- [ ] **Шаг 6. Статические гейты и объём изменений**
  - `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/ > /tmp/datacluster-stage5-checks/gate-skip.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-skip.log` → пусто (`EXIT=1`).
  - `grep -rn 'DllImport\|LibraryImport' src/ --include='*.cs' > /tmp/datacluster-stage5-checks/gate-pinvoke.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-pinvoke.log` → пусто (`EXIT=1`).
  - `grep -rn 'client_ca_key_pem' src/DataCluster.EtcdNode.App/Api/Operations/S3Worker*.cs src/DataCluster.EtcdNode.App/Api/ApiModule.cs > /tmp/datacluster-stage5-checks/gate-ca.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-ca.log` → пусто (`EXIT=1`).
  - `grep -c 'metrics.Track("s3worker-' src/DataCluster.EtcdNode.App/Api/ApiModule.cs` → `5`.
  - `git diff --check` → пусто (`EXIT=0`).
  - `git status --porcelain > /tmp/datacluster-stage5-checks/gate-status.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage5-checks/gate-status.log` → только файлы из §3.1–§3.2 и артефакты `docs/.../stage-5/`; правок вне карты нет.

## 5. Негативные и граничные сценарии (покрытие Tasks 2–6)

| Сценарий | Ожидаемый результат | Тесты |
|---|---|---|
| Чужой CN (`adminpanel`, `etcdnode`, `panel`, `intruder`) на любом из 5 путей | 403 до обработчика, мутаций etcd нет | Task 6 №7 |
| CN `s3worker` в `/api/admin-panel/*` и `/api/etcd/*` | 403 | Task 6 №7 |
| Запрос без клиентского серта на любом из 5 путей | 401 | Task 6 №7 |
| Неизвестный раздел `/api/unknown/x`, неизвестная операция `/api/s3worker/ping` | 404 при валидном CN; 401 без серта | Task 5 №6, Task 6 №7 |
| Чужая секция ключей `/settings/**`, `/workers/**`, `/etcd/**` | 400 целиком, без etcd-вызовов/мутаций | Task 2 №1–2, Task 4 №3/6/8, Task 6 №2–3 |
| Префикс без ведущего `/`, пустая строка, `null`, нестроковый элемент | 400 | Task 2 №1–2, Task 3 №2, Task 4 №2–3/6/8 |
| Пустой массив `items: []` / `prefixes: []`, отсутствующее поле | 400 | Task 4 №2/6/8, Task 6 №2 |
| Domain root `/s3/clusters/` и `/s3worker/`: как префикс чтения/удаления допустим; как ключ записи — 400 | read/delete 200; write 400 | Task 2 №1–2, Task 4 №3/6/8 |
| Границы `/s3/clusters`, `/s3worker`, `/s3/clusters-extra/...`, `/s3worker-extra/...`, `/S3/CLUSTERS/...`, `s3/clusters/...` | 400 | Task 2 №1–2/5, Task 4 №3/6/8 |
| Невалидный base64, пробелы в base64, пустой `value_b64` (`""` допустим) | невалидный → 400 целиком; `""` → запись пустой строки | Task 2 №3, Task 4 №3 |
| Пересечения префиксов при чтении и удалении, префикс, равный ключу | дедупликация, порядок `Ordinal`, `deleted` = число уникальных удалённых ключей | Task 2 №9/12, Task 4 №5/7, Task 6 №1 |
| Пустой результат чтения, удаление при отсутствии совпадений | 200 `{"items":[]}` / 200 `{"deleted":0}` без txn | Task 2 №10/13, Task 4 №5 |
| Ошибка etcd (`FailPutKeys` для heartbeat; `GetError`/`TxnError` для server-cert; `TxnError` для settings; `RangeError`/`TxnError` для settings/read и settings/delete; `Succeeded=false`, нет лидера) | 503 во всех 5 операциях, без частичных записей | Task 2 №8/11/13, Task 3 №3/8, Task 4 №4/8, Task 5 №7 |
| Валидация heartbeat: пустой `instance`, `http://`, `https://` без хоста, не-bool `leader_claim`, `unix ≤ 0`, битый JSON | 400, без записи etcd | Task 3 №2, Task 5 №6 |
| Валидный heartbeat → обычный ключ с `updated_unix`, видимость в `GET /api/admin-panel/workers/s3worker` (`ACTIVE`, `leader=true`) | `{"accepted":true}`, ключ без lease, статус `ACTIVE` | Task 3 №1, Task 6 №4 |
| Идемпотентность серта, параллельный выпуск (`Succeeded=false`), чтение из etcd + валидация перед выдачей | тот же `cert_pem`/`key_pem`/`updated_unix`; невалидный серт не выдаётся | Task 3 №5–6, Task 6 №5/8 |
| `POST /api/s3worker/server-cert`: `client_ca_key_pem` отсутствует, неизвестный `instance`, невалидное тело | 503 / 503 / 400; 404 и 409 не используются; ключ не создаётся | Task 3 №7–8, Task 6 №5/9 |
| Redaction: публичный `ca_pem` в ответе, закрытый `client_ca_key_pem` и `key_pem` панельных ключей не утекают; логи без PEM | ровно 4 поля ответа, `ca_pem == client_ca_pem`, главный CA не отдаётся | Task 3 №5/8, Task 6 №5/8, `09-api-sections.md` §5 (этап 4) |

## 6. Гейты, прогоны и телеметрия

Точные команды — `README.md:33-57`, `TESTS.md` §1–§4, `AGENTS.md` («EtcdNode-код — гейт из трёх серий»). Порядок: **Release-сборка → 7 юнит-серий → `DataCluster.E2ePrepare` → 2 интеграционные серии**; приёмка панели не требуется (этап не меняет панель и развёртывание).

- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами; тесты — только с `--no-build`; env-префикс при самой команде (не `export`), например:
  `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock <dotnet-команда> > /tmp/datacluster-stage5-checks/<лог>.log 2>&1`
  Фактический `DOCKER_HOST` уточняется перед первым тяжёлым прогоном в этом worktree; при недоступности `192.168.0.1:5000`, `api.nuget.org`, Docker Hub/MCR или прав на каталоги — обход только через `/tmp` (`NUGET_HTTP_CACHE_PATH`, временный `NuGet.offline.config` с `-p:RestoreConfigFile=... -p:NuGetAudit=false`, временный `DOCKER_CONFIG` с симлинком `cli-plugins`), без правок файлов репозитория, без изменения версий и без подмены результата; факт и причину обхода фиксировать в журнале.
- Все команды — только в фоне, job id фиксируется, полный вывод в файл, `job_output` с `wait` ≤ 30 с; после старта — в течение 15 с проверить по логам, что тесты стартовали; далее каждые ≤ 2 мин проверять отсутствие зависаний; тест дольше 5 мин — онлайн-анализ логов без остановки и без увеличения таймаутов (`TESTS.md` §1–§2).
- **Тяжёлые прогоны по очереди, один в момент времени, только после подтверждения слота у лида задачи.**
- Зачистка после КАЖДОЙ серии: дождаться финальной строки → snapshot `docker ps -aq`, `docker volume ls -q`, `docker network ls -q` до и после → `comm -13` + удаление ТОЛЬКО новых own-объектов → `diff -u` по трём спискам (`DIFF_ids_EXIT=0`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0`, пустой вывод). Ручная зачистка — только страховочный гейт; основной механизм — полный teardown в каждом тесте (`finally`, GUID-имена, ассерт чистоты). Никогда не запускать следующую серию поверх незачищенной.
- Телеметрия: docker-логи и `inspect` всех контейнеров серии снимаются в teardown **ДО** удаления в `/tmp/datacluster-<run>-<guid>/`; `[PHASE]` и тайминг в журнале; любая фаза > 60 с → автоматический сбор логов и строка `[PHASE]` даже на зелёном прогоне; упавший сценарий сохраняет контейнеры/тома/сети для разбора. **Перезапуск упавших тестов для выяснения причин без согласия запрещён** — повтор только после разбора логов и формулировки всех причин.
- Динамические хост-порты (без литералов), бюджет бутстрапа фикстур ≤ 100 с, таймауты и budgets не менять, скипов нет (`Skipped: 0`, `Failed: 0` в каждом отчёте). Фейлы вне области этапа — отдельная задача: фиксируются тест, команда, коммит, ошибка, артефакты и работа продолжается.

## 7. Измеримые критерии готовности

| Критерий | Команда | Ожидаемый результат |
|---|---|---|
| Канон исправлен до кода | `grep -c 's3worker-settings-delete' arch/etcdnode/08-operability.md` | `2` (`EXIT=0`: по одной строке в перечне меток и в пояснении Task 1 Шаг 2), `git diff --stat arch/etcdnode/` — 1 файл |
| 5 маршрутов зарегистрированы | `grep -c 'MapPost("/api/s3worker/' src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | `5` |
| 5 метрик учтены | `grep -c 'metrics.Track("s3worker-' src/DataCluster.EtcdNode.App/Api/ApiModule.cs` | `5` |
| Release-сборка | `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo` | `EXIT=0`, `0 Warning(s)`, `0 Error(s)` |
| Юнит-серии | 7 отдельных `dotnet test ... -c Release --no-build --nologo` | 7 × `EXIT=0`, `Failed: 0, Skipped: 0`, `70 / 92 / 128 / 28 / 696 / 177 / 160` = **1351** |
| Образы E2E | `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` | `EXIT=0`, `[PHASE] e2e-prepare: done in ...`, 3 образа, publish на хосте |
| Интеграции AdminPanel | `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo` | `EXIT=0`, `Failed: 0, Passed: 12, Skipped: 0` |
| Интеграции EtcdNode | `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo` | `EXIT=0`, `Failed: 0, Passed: 121, Skipped: 0`; фильтр `~S3Worker` → `Passed: 9` |
| Зачистка и гигиена | snapshot `diff` по ids/vols/nets, `git diff --check`, `git status --porcelain` | три `DIFF_*_EXIT=0`, `git diff --check` пуст, статус — только файлы карты §3.1–§3.2 + `stage-5/` |

## 8. Объём файлов, риски, откат, непроверенное

**Объём:** 13 новых файлов (2 Core + 3 App/Operations + 6 юнит-тестов + 2 интеграционных теста) и 4 изменяемых (1 канон + 3 аддитивные регистрации). Итого 17 файлов. Вне карты §3.1–§3.2 правок нет.

| Риск | Последствие | Обнаружение | Митигация / откат |
|---|---|---|---|
| Канон `08-operability.md` §4 неполон (8 вместо 9 операций) | расхождение канона с 5 операциями этапа 5 | Task 1 Шаг 1 | Исправить канон первично до кода (Task 1); откат `git checkout -- arch/etcdnode/08-operability.md` |
| Устаревшие комментарии о «зарезервированной» секции s3worker | вводящие в заблуждение комментарии, но без дефекта поведения | чтение `EtcdNodeApiAuthMiddleware.cs:28,133–134`, `ApiSectionsMiddlewareTests.cs:21`, `ApiSectionsTests.cs:10,149–150,165` | Неаддитивные правки не выполнять; зафиксировать точные места и доложить лиду |
| Коллизия тега `datacluster/etcdnode:dev` между worktree | 404 на новых маршрутах в живых интеграциях (`stage-4/lead-log.md:31,36`) | `docker image inspect`, первые интеграционные сценарии | Пересобрать `E2ePrepare` из этого worktree перед запуском интеграций, не трогать чужие образы |
| Чужой живой контур `etcd-node-8e52-*` на docker-хосте | фейлы живых фикстур вне области этапа | полная интеграционная серия | Не чинить и не перезапускать без разбора; зафиксировать тест/команду/ошибку/артефакты |
| Неатомарная или частичная валидация батча | частичная запись при одной невалидной строке | Task 2 №7–8, Task 4 №2–3, Task 6 №3 | Все проверки до etcd, один txn на весь батч |
| Расхождение `deleted` при конкурирующем удалении между read и txn | счётчик может включать уже удалённый ключ | Task 2 №12, Task 6 №1 | Точные `TxnOp.Delete(key, Prefix:false)` по прочитанному множеству; сценарии с конкуренцией не требуются каноном |
| `IssueForWorkerAsync` требует docker-факт атрибутированного контейнера | 503 в WAF-хосте без подмены `containers` | Task 3 №5–6, Task 6 №5/8 | В WAF decorate только `containers`; в живых — свой GUID-контейнер в `env.NetworkName` с тремя метками |
| Часовое расхождение воркера и агента для `unix` | неверная давность отметки | Task 6 №4 | В тесте `unix=now` с запасом порогов 30/90 с; канонную формулу `now - unix` не менять |

**Откат этапа целиком:** `git checkout -- arch/etcdnode/08-operability.md src/DataCluster.EtcdNode.App/Api/ApiModule.cs src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs src/DataCluster.EtcdNode.App/Program.cs` и удалить 13 новых файлов из §3.1; повторить сборку и 7 юнит-серий на чистой базе `cb9f6bd`. Необратимых миграций, удаления данных или изменения бюджетов этап не выполняет.

**Не проверено на этапе планирования (выполняется при реализации/гейтах):**
- Сами сборки, юнит- и интеграционные прогоны, реальные счётчики `Passed` после добавления 36 юнитов и 9 интеграций.
- Доступность Docker daemon, `DOCKER_HOST`, registry `192.168.0.1:5000`, `api.nuget.org` и образа `owns3:dev` в этом worktree.
- Компиляция предлагаемых сигнатур и поведение в рантайме (mTLS CN `s3worker`, выдача серта своего контейнера, redaction — подтверждаются Tasks 5–6).
- Ревью плана, ревью кода и коммиты (выполняет лид по флоу).

## Чек-лист выполнения

- [ ] Task 1: канон `08-operability.md` §4 исправлен до кода
- [ ] Task 2: Core границ доменов и store настроек (13 юнитов)
- [ ] Task 3: обработчики heartbeat и server-cert (8 юнитов)
- [ ] Task 4: обработчик настроек (8 юнитов)
- [ ] Task 5: 5 маршрутов, 5 метрик, DI (7 route-тестов)
- [ ] Task 6: 9 интеграционных сценариев (WAF+etcd, живой mTLS)
- [ ] Task 7: гейты из трёх серий, зачистка, телеметрия, статические проверки
