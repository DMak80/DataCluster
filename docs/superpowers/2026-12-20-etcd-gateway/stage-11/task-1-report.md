# Задача 1 — Слой данных API панели: локальные модели, парсер ответов, AdminPanelDataGateway

- Трек: B — AdminPanel, ветка `feat-adminpanel`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`.
- Статус: ВЫПОЛНЕНО (коммит — лид)
- Логи прогонов: `/tmp/datacluster-stage11-checks/`

## Чек-лист

- [x] Прочитаны обязательные документы (AGENTS.base.md, TASKS.md, TESTS.md, REVIEW.md, AGENTS.md worktree, plan.md §1–§6, §11, задача 1).
- [x] Изучен текущий код AdminPanel (модели, gateway, HTTP-клиент, UnitTests).
- [x] RED: тесты написаны и падают по ожидаемой причине.
- [x] GREEN: реализация по плану.
- [x] Сборка и прогон AdminPanel.UnitTests; счётчики зафиксированы.
- [x] Проверка git diff: изменены только разрешённые файлы и отчёт.

## 1. Исходные данные и план

- Ветка/worktree: `feat-adminpanel`, HEAD `06c2235` (задача 0 — канон AdminPanel закоммичен лидом).
- Прочитаны: `AGENTS.base.md`, `TASKS.md` (§5, §7), `TESTS.md`, `REVIEW.md`, `AGENTS.md` worktree; `stage-11/plan.md` §1–§6 (строки 1–1015) и §11 (строки 2072–2250).
- Задача 1 плана (строки 895–1015): новые локальные модели, `PanelKeyPrefixes`, модели/интерфейс/парсер/`AdminPanelDataGateway` слоя `/api/admin-panel/*`, два новых файла юнит-тестов (9 + 7 фактов).
- Разрешённые файлы: только 9 новых файлов из списка «Файлы» задачи 1 и этот отчёт. Существующие production-файлы, тесты, csproj, `Program.cs`, `Directory.Packages.props`, `deploy/**`, `docker/**`, `frontend/**`, `stage-11/review.md` не трогались.
- Параллельная задача 5 работает в `frontend/src/api/queries.ts` и `frontend/src/pages/WorkersPage.tsx` — не пересекаемся.
- Тяжёлые прогоны (интеграция, `E2ePrepare`, compose) не запускались.

## 2. Реализация (файлы, решения)

Созданы ровно 7 production-файлов и 2 тестовых файла:

1. `src/DataCluster.AdminPanel.Core/PanelKey.cs` — `PanelKey(string Key, string Value, ulong ModRevision = 0, ulong Version = 0)` без using.
2. `src/DataCluster.AdminPanel.Core/ClusterModels.cs` — `PanelMember`, `PanelAlarm`, `PanelAlarmType` (`None=0, NoSpace=1, Corrupt=2`) без using.
3. `src/DataCluster.AdminPanel.Etcd/Api/PanelKeyPrefixes.cs` — `All`: 7 префиксов канона в фиксированном порядке (`/etcd/config`, `/etcd/nodes/`, `/etcd/snapshots`, `/settings/services/`, `/settings/adminpanel/`, `/settings/docker/network`, `/workers/api_tls/`), без using.
4. `src/DataCluster.AdminPanel.Etcd/Api/AdminPanelApiModels.cs` — `KeysReadResult`, `MaintenanceMember`; using `DataCluster.AdminPanel.Core`.
5. `src/DataCluster.AdminPanel.Etcd/Api/IAdminPanelDataGateway.cs` — 4 метода чтения; using `DataCluster.AdminPanel.Core`, `DataCluster.Shared.Core`.
6. `src/DataCluster.AdminPanel.Etcd/Api/AdminPanelApiParser.cs` — `ParseKeys`, `ParseMembers`, `ParseAlarms`, `ParseMaintenance` и приватные `TryRoot`, `TryId`, `TryString`, `TryUrls` (+ `TryBool`, `TryRevision` для проверки типов); using `System.Globalization`, `System.Text`, `System.Text.Json`, `DataCluster.AdminPanel.Core`. На невалидном ответе возвращает `null`, наружу исключения не бросает: битый JSON/не-объект корня ловятся в `TryRoot` (`JsonException`), невалидный base64 — `FormatException` в `ParseKeys`.
7. `src/DataCluster.AdminPanel.Etcd/Api/AdminPanelDataGateway.cs` — единая обёртка `SendAsync<T>`: `gateway.SendAsync(method, path, body, requestedBy: null, ct)`, `WorkerApiUnavailableException` → `Result<T>.Failed(e)`, статус вне 2xx → `InvalidOperationException($"EtcdNode API {method} {path} returned HTTP {status}")`, `parse(response.Body) == null` → `InvalidOperationException($"EtcdNode API {method} {path} returned malformed response")`; тела/значения в сообщения не попадают; `OperationCanceledException` не перехватывается. Пути: `POST /api/admin-panel/keys` с `new { prefixes }`, `GET /api/admin-panel/cluster/members|alarms|maintenance` с телом `null`.
8. `src/tests/DataCluster.AdminPanel.UnitTests/Api/AdminPanelApiParserTests.cs` — 9 фактов (1–2 `[Fact]`, 3, 5, 7, 9 — `[Theory]` с перечисленными в плане случаями).
9. `src/tests/DataCluster.AdminPanel.UnitTests/Api/AdminPanelDataGatewayTests.cs` — 7 фактов; использует существующий `RecordingGateway` из `Operations/EtcdConfigCommandsTests.cs`.

Зависимостей на `DataCluster.Shared.Etcd`/`IEtcdGateway` нет; новых пакетов, csproj-правок, регистраций DI нет.

## 3. TDD: RED → GREEN

### RED

- До реализации добавлены оба тестовых файла.
- Команда (лог `/tmp/datacluster-stage11-checks/task1-red.log`):
  `NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --filter "FullyQualifiedName~AdminPanelApiParserTests|FullyQualifiedName~AdminPanelDataGatewayTests" > /tmp/datacluster-stage11-checks/task1-red.log 2>&1; echo EXIT=$? >> ...`
- Итог: `EXIT=1`; сборка упала, ни один тест не запускался. Фактические ошибки:
  `AdminPanelApiParserTests.cs(2,35): error CS0234: Тип или имя пространства имен "Api" не существует в пространстве имен "DataCluster.AdminPanel.Etcd"`;
  `AdminPanelDataGatewayTests.cs(2,35): error CS0234` (то же).
- Отличие от формулировки плана: план ожидал `CS0246` на типы `AdminPanelApiParser`/`IAdminPanelDataGateway`/`PanelKey`/`PanelMember`; фактически компилятор сначала падает на отсутствующем пространстве имён `DataCluster.AdminPanel.Etcd.Api` (`CS0234`), так как каталог/namespace `Api` ещё не существовал. Причина красной фазы та же — новые типы отсутствуют, тесты не запускаются; после создания файлов ошибки ушли.

### GREEN

- Созданы 7 production-файлов по §4.1–§4.3 плана.
- Сборка проекта юнит-тестов и прогон — см. раздел 4.

## 4. Результаты сборки и тестов

### Сборка проекта юнит-тестов

- Команда (лог `/tmp/datacluster-stage11-checks/task1-build.log`):
  `dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release > /tmp/datacluster-stage11-checks/task1-build.log 2>&1; echo EXIT=$? >> ...`
- Итог: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

### Прогон AdminPanel.UnitTests

- Команда (лог `/tmp/datacluster-stage11-checks/task1-green.log`):
  `dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/task1-green.log 2>&1; echo EXIT=$? >> ...`
- Итог: `Passed! - Failed: 0, Passed: 155, Skipped: 0, Total: 155`, `EXIT=0`.
- Только новые тесты (`--filter "FullyQualifiedName~AdminPanelApiParserTests|FullyQualifiedName~AdminPanelDataGatewayTests"`, лог `/tmp/datacluster-stage11-checks/task1-green-new.log`): `Passed! - Failed: 0, Passed: 33, Skipped: 0, Total: 33`, `EXIT=0`.
- Причина отличия от ориентира плана 138: в новых файлах ровно 9 + 7 = 16 тестовых методов, как в плане, но `[Theory]` разворачиваются xUnit в отдельные кейсы. В `AdminPanelApiParserTests` 5 `[Fact]` + 4 `[Theory]` (7+5+3+6 = 21 кейс) = 26 кейсов; в `AdminPanelDataGatewayTests` 7 `[Fact]` = 7 кейсов; итого новых кейсов 33. База без новых файлов — 122 кейса (119 методов, часть `[Theory]`), 122 + 33 = 155. Ориентир плана 138 = 122 + 16 посчитан по методам, а не по кейсам xUnit; счётчик `dotnet test` считает кейсы. Фактический итог после задачи 1: **155 passed / 0 failed / 0 skipped**.
- Итоговый ориентир этапа 142 в плане тоже требует пересчёта с учётом развёрнутых `[Theory]`; в этой задаче его не правил (план не входит в разрешённые файлы).

### Проверки

- `git diff --check` — пусто (`EXIT=0`); хвостовых пробелов в новых файлах нет.
- `grep` по новым production-файлам на `DataCluster.Shared.Etcd|IEtcdGateway|EtcdGateway|EtcdEndpointFailover|EtcdUnreachableException` — пусто (`EXIT=1`).
- `grep '"/api/admin-panel/keys"\|"/api/admin-panel/cluster/' src/DataCluster.AdminPanel.Etcd/Api/*.cs` — ровно 4 строки (`AdminPanelDataGateway.cs:11,14,17,20`: keys, cluster/members, cluster/alarms, cluster/maintenance).
- `git status --short`: наши изменения — только 9 новых файлов (`Core/PanelKey.cs`, `Core/ClusterModels.cs`, `Etcd/Api/*` 5 файлов, `UnitTests/Api/*` 2 файла) и `task-1-report.md`. Параллельно в worktree появились коммит задачи 5 `b820fc6` и изменение `stage-11/review.md` (чужой файл ревью) — не трогались.

## 5. Отклонения от плана / замечания

- RED-сообщение компилятора `CS0234` вместо `CS0246` (см. раздел 3) — не отклонение реализации, а фактический вывод компилятора на момент отсутствия namespace `DataCluster.AdminPanel.Etcd.Api`.
- В `AdminPanelApiParser.cs` сверх перечисленных в плане помощников добавлены приватные `TryBool` и `TryRevision` (проверка bool-полей и необязательных `ulong`-ревизий), поведение соответствует таблице §4.3; наружу они не видны.
- **Расхождение счётчиков плана:** план ожидал 138 passed (122 + 16 методов), фактически `dotnet test` показал 155 passed (122 базовых кейса + 33 новых кейса: 16 методов, из них 4 `[Theory]` дают 21 кейс вместо 4). Тестовые методы и их состав — ровно по плану (9 + 7). Также арифметика плана §11.3 пофайлово даёт 126+16=142, а не 122→138; фактическая база — 122 кейса. План/ориентир этапа не правились (вне разрешённых файлов задачи 1); вопрос пересчёта итогового ориентира 142 — к лиду.
- Во время работы HEAD worktree сдвинулся с `06c2235` на `b820fc6` (коммит задачи 5 лидом); `review.md` изменён параллельным ревьюером — наши файлы с ними не пересекаются.

## 6. Непроверенное

- Тяжёлые прогоны (интеграционные тесты, `DataCluster.E2ePrepare`, compose, живой контур) не запускались — по заданию вне объёма задачи 1.
- Полная Release-сборка всего `src/DataCluster.slnx` не запускалась; проверялась сборка `DataCluster.AdminPanel.UnitTests` (тянет Api/Core/Etcd).
- Поведение парсера/клиента против реального API EtcdNode в рантайме не проверялось (только юнит-тесты на фиксированных JSON и `RecordingGateway`).
