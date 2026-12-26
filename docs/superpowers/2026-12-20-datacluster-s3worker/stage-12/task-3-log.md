# Этап 12, задача 3: Эндпоинты панели и интеграция с каналом 1 — лог исполнения

Worktree: `.worktrees/feat-s3worker-stage-12`, ветка `feat-s3worker-stage-12`, коммит `fb82e6a`.
План: `stage-12/plan.md` (задача 3, шаги 1–5), канон задачи 1 принят, клиент канала 1 задачи 2 и SPA задачи 4 уже в worktree.
Объём: 3 файла Api (modify) + 1 файл DTO (create) + 2 файла интеграционного харнесса (modify) + 1 файл интеграционных тестов (create); шаг 5 (коммит) НЕ выполняется.

## Чек-лист по шагам 1–5

- [x] Шаг 1 (красная фаза — тесты и фейк): расширить `FakeAdminPanelBackend`, `FakeEtcdNodeAgent`, создать `WorkerManagementIntegrationTests.cs` (4 `[Fact]`)
- [x] Шаг 2 (красная фаза — ожидаемое падение): сборка `DataCluster.AdminPanel.IntegrationTests` → EXIT=0; тесты с фильтром → FAIL `Expected HttpStatusCode.OK, found NotFound` (1–3), `Expected HttpStatusCode.ServiceUnavailable, found NotFound` (4)
- [x] Шаг 3 (зелёная фаза — минимальная реализация): `WorkerManagementDtos.cs`, `WorkerCommands.cs`, `OperationsModule.cs`, `Program.cs`
- [x] Шаг 4 (зелёная фаза — проверка): сборка EXIT=0; тесты с фильтром + полная серия `DataCluster.AdminPanel.IntegrationTests` Passed, Failed: 0, без Skipped (базовое + 4)
- [ ] Шаг 5 (коммит): НЕ выполняется по заданию (коммитит лид этапа)

## Базовый счётчик тестов

Сборка (отдельная команда, env-префикс с кэшем NuGet в `/tmp/datacluster-s12-task2-nuget` из задачи 2 — обход прав на `~/.local/share/NuGet/http-cache`): `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` — `stage-12/logs/task3-baseline-build.log`.
Тесты (`--no-build`, отдельная команда): `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`, `EXIT=0` — `stage-12/logs/task3-baseline-test.log`.
Ожидаемый счётчик после зелёной фазы: `12 + 4 = 16`.

## Результаты по шагам

### Шаг 1

Расширены фейки:
- `FakeAdminPanelBackend.cs`: поля `WorkersJson` (`{"items":[]}`), `WorkersStatus` (200), `ServerCertPostJson` (`{"type":"s3worker","generated":false,"items":[]}`), `ServerCertGetJson` (`{"type":"s3worker","generated":true,"items":[]}`), `ServerCertStatus` (200), `CountPutStatus` (200), `WorkerCountBodies`, `WorkerRoutes`.
- `FakeEtcdNodeAgent.cs`: 4 маршрута `/api/admin-panel/workers/{type}*` с проверкой `context.Connection.ClientCertificate is not null` (401), записью маршрута и тела, возвратом статуса/тела из бэкенда; `PUT .../count` при 200 отдаёт `{"type":"<type>","count":N}`.

Создан `WorkerManagementIntegrationTests.cs` (4 `[Fact]` по шагу 1 плана, каждый в `try { ... } catch { fixture.MarkFailed(); throw; }` с `FakeEtcdNodeAgent` + `PanelFactory` + `POST /api/auth/login`):
1. `PutWorkerCount_ProxiesToChannel1_AndPreservesAgentStatusCodes`
2. `GetWorkersAndActiveAddresses_ComeFromChannel1Only`
3. `ServerCertEndpoints_ExposeGenerationFactsOnly_AndEmptyItemsGeneratedTrue`
4. `Channel1Unavailable_Returns503_WithoutDroppingCookieSession`

### Шаг 2

1. Сборка (отдельная команда, env-префикс с кэшем NuGet в `/tmp/datacluster-s12-task2-nuget`): после добавления недостающего `using Microsoft.AspNetCore.Http;` в тестовом файле — `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0`. Полные выводы: `stage-12/logs/task3-step2-red-build.log` (первая попытка, `CS0103` из-за пропущенного `using` в тесте), `stage-12/logs/task3-step2-red-build2.log` (итоговая красная сборка).
2. Тесты (отдельная команда, `--no-build`, фильтр `FullyQualifiedName~WorkerManagementIntegrationTests`): `Failed! - Failed: 4, Passed: 0, Skipped: 0, Total: 4`, `EXIT=1` — ожидаемое падение: `Expected the enum to be HttpStatusCode.OK {value: 200}, but found HttpStatusCode.NotFound {value: 404}` на тестах 1–3 и `Expected ... to be HttpStatusCode.ServiceUnavailable {value: 503}, but found HttpStatusCode.NotFound {value: 404}` на тесте 4; маршруты панели ещё не замаплены, fallback `Program.cs:122-123` отдаёт 404. Полный вывод: `stage-12/logs/task3-step2-red-test.log`.

### Шаг 3

Минимальная реализация по разделу «Interfaces» плана:
- Создан `WorkerManagementDtos.cs`: 7 response-DTO с `[JsonPropertyName]` в `snake_case`, `updated_unix` с `JsonIgnoreCondition.WhenWritingNull`.
- `WorkerCommands.cs`: конструктор принимает `IChannel1WorkerClient?` и `WorkerAddressSelector?` (необязательные параметры для совместимости с `WorkerApiIntegrationTests.cs:83`, при DI подставляются зарегистрированные экземпляры); добавлены 5 методов (`PutCountAsync`, `GetWorkersAsync`, `PostServerCertAsync`, `GetServerCertAsync`, `GetActiveAddressesAsync`), общий `CallAsync` преобразует `Channel1AgentException` → `WorkerProblemDetails(status, body)`, `WorkerApiUnavailableException`/`Channel1ResponseFormatException` → `Result.Failed`; `Status` = `ToString().ToUpperInvariant()`, сортировка `Ordinal`, `active-addresses` = `selector.Select(...)`.
- `OperationsModule.cs`: замаплены 5 маршрутов; валидация `type` по `WorkerTypes.Known` → 404, `count` (`JsonElement.Number`/`TryGetInt64`/`>= 0`) → 400; в `Error(...)` добавлена ветка `Channel1ResponseFormatException → 503` без текста ответа в detail.
- `Program.cs`: DI `Channel1WorkerClient`, `IChannel1WorkerClient`, `WorkerAddressSelector`.

Зачистка после красного прогона: телеметрия сохранена в `/tmp/datacluster-adminpanel-it-dcadm-f8fc9f2f2aaf/` (`docker-logs.txt`, `docker-inspect.txt`, `red-phase-docker-logs.txt`, `red-phase-docker-inspect.txt`), собственный контейнер `dcadm-f8fc9f2f2aaf-etcd` удалён (`red-phase-docker-rm.txt`).

### Шаг 4

1. Сборка (отдельная команда, env-префикс с кэшем NuGet в `/tmp/datacluster-s12-task2-nuget`): `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` — `stage-12/logs/task3-step4-green-build3.log`. Предшествовавшие попытки: `task3-step4-green-build.log` (`CS0103: Channel1ResponseFormatException` — добавлен `using DataCluster.AdminPanel.Etcd.Api;`), `task3-step4-green-build2.log` (`CS7036` в существующем `WorkerApiIntegrationTests.cs:83` — сигнатура `WorkerCommands` сделана с необязательными параметрами `channel1`/`selector` с дефолтной конструкцией из `gateway`, DI-регистрации из плана сохранены).
2. Тесты с фильтром (отдельная команда, `--no-build`): первый прогон `Failed: 2, Passed: 2, Skipped: 0` — детерминированный дефект фейка: три новые GET/POST-ветки канала 1 вызывали `JsonRoute`, который писал маршрут в `Routes`, а не в `WorkerRoutes` (`stage-12/logs/task3-step4-green-test.log`). В `FakeEtcdNodeAgent` добавлен `WorkerRoute` с записью в `WorkerRoutes` и проверкой клиентского серта; телеметрия провалившегося прогона снята в `/tmp/datacluster-adminpanel-it-dcadm-46fd657a4eda/` (`green1-docker-logs.txt`, `green1-docker-inspect.txt`), собственный контейнер удалён. Нестабильных тестов (флаков) нет, повторного прогона без правки не было.
3. Повторная сборка: `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` — `stage-12/logs/task3-step4-green-build4.log`.
4. Повторные тесты с фильтром: `Passed! - Failed: 0, Passed: 4, Skipped: 0, Total: 4`, `EXIT=0` — `stage-12/logs/task3-step4-green-test2.log`.
5. Полная серия `DataCluster.AdminPanel.IntegrationTests` (`--no-build`): `Passed! - Failed: 0, Passed: 16, Skipped: 0, Total: 16`, `EXIT=0` — `stage-12/logs/task3-step4-green-full-test.log`. Счётчик `12 + 4 = 16` совпал с ожидаемым, `Skipped` отсутствует.
6. Зачистка после полной серии: `docker ps -a --filter "name=dcadm-"` пуст (own-only), артефакты сняты фикстурой в `/tmp/datacluster-adminpanel-it-*` до удаления контейнеров; фаз дольше 60 с не было (`[PHASE]` не требовался).

### Шаг 5

Не выполняется по заданию (коммитит лид этапа).

## Правки по ревью `stage-12/review.md` (вердикт «блокеры есть», Критично 1 / NIT 1)

### N1 [Критично] — `GET /api/workers/{type}/active-addresses` при пустом отборе

- **Статус:** исправлено.
- **Красная фаза (TDD):** в `WorkerManagementIntegrationTests.GetWorkersAndActiveAddresses_ComeFromChannel1Only` добавлены проверки `WorkersJson = "{\"items\":[]}"` и списка только `STALE`/`UNREACHABLE` → `503` на `GET /api/workers/s3worker/active-addresses`, а также `GET /api/auth/me` → `200` (сессия жива). Сборка: `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` (`stage-12/logs/task3-n1-red-build.log`); тесты с фильтром: `Failed: 1, Passed: 3, Skipped: 0, Total: 4`, `EXIT=1` — `Expected ... to be HttpStatusCode.ServiceUnavailable {value: 503}, but found HttpStatusCode.OK {value: 200}` (`stage-12/logs/task3-n1-red-test.log`).
- **Правка:** в `WorkerCommands.GetActiveAddressesAsync` при `selected.Count == 0` выбрасывается `WorkerApiUnavailableException("no active worker addresses")`; `CallAsync` превращает его в `Result.Failed`, а существующая ветка `Error` возвращает 503 без деталей тела ответа и без сброса cookie (`arch/adminpanel/processes/m-worker-address-failover.md:39-40,52-54`).
- **Зелёная фаза:** сборка (отдельная команда, env-префикс с кэшем NuGet в `/tmp/datacluster-s12-task2-nuget`): `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` (`stage-12/logs/task3-n1-green-build.log`). Полная серия `DataCluster.AdminPanel.IntegrationTests` (`--no-build`, отдельная команда): `Passed! - Failed: 0, Passed: 16, Skipped: 0, Total: 16`, `EXIT=0` (`stage-12/logs/task3-n1-green-full-test.log`); счётчик `12 + 4 = 16` сохранён, `Skipped` отсутствует.
- **Телеметрия/зачистка:** телеметрия красного прогона снята в `/tmp/datacluster-adminpanel-it-dcadm-376f9e79a8a3/` (`n1-red-docker-logs.txt`, `n1-red-docker-inspect.txt`), контейнер `dcadm-376f9e79a8a3-etcd` удалён (`n1-red-docker-rm.txt`); после зелёной серии `docker ps -a --filter "name=dcadm-"` пуст, артефакты сняты фикстурой до удаления, `[PHASE]` не требовался (фаз > 60 с нет). Нестабильных тестов (флаков) нет.

### N2 [NIT] — устаревшие XML-комментарии фейков

- **Статус:** исправлено.
- Дополнены сводки: `FakeEtcdNodeAgent.cs` — 4 маршрута канала 1 `/api/admin-panel/workers/{type}*`; `FakeAdminPanelBackend.cs` — потокобезопасные `WorkerRoutes`/`WorkerCountBodies`. Правка не меняет поведение; проверена той же зелёной сборкой и полной серией (`16/16`, `Failed: 0`, `Skipped: 0`).

## Итог и непроверенное

**Итог:** задача 3 выполнена по TDD (красная фаза EXIT=0 + `Failed: 4` с ожидаемыми `NotFound` → зелёная минимальная реализация → `Build succeeded`, `Passed 4` по фильтру, полная серия `Passed 16, Failed 0, Skipped 0`), затем закрыты оба пункта ревью `stage-12/review.md`: N1 (Критично) с негативным тестом и повторной зелёной проверкой (`Passed 16, Failed 0, Skipped 0`), N2 (NIT). Замаплены 5 эндпоинтов панели с валидацией `type`/`count`, пробросом кодов агента 400/404/409/503, `Channel1ResponseFormatException → 503` без текста ответа в detail, `active-addresses → 503` при пустом отборе и сохранением cookie-сессии; добавлены DTO в `snake_case`, DI и 4 интеграционных теста. Нарушений в каноне (`arch/`) и коде EtcdNode/S3Worker нет, файлы не трогались.

**Обход инфраструктуры:** сборки выполнены с env-префиксом `NUGET_HTTP_CACHE_PATH`/`NUGET_PLUGINS_CACHE_PATH`/`NUGET_SCRATCH` → `/tmp/datacluster-s12-task2-nuget/...` (кэш NuGet задачи 2 из-за прав на `~/.local/share/NuGet/http-cache`, `NU1900`); файлы репозитория при обходе не менялись.

**Не проверено:** повторное ревью после правок N1–N2 (задача 5 плана), приёмочный прогон панели и полный гейт этапа 12 (Release-сборка всего решения, юнит-серии, `DataCluster.E2ePrepare`, приёмка панели), работа 5 эндпоинтов на реальном агенте EtcdNode и в живой SPA (интеграционные тесты используют in-process фейк агента), ветки кода агента 400 и невалидного JSON канала 1 в интеграционных тестах; коммит не выполнялся.
