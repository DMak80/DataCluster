# Task 4 — журнал выполнения (этап 2)

Ветка: `feat-s3worker-stage-2`, база `643d388`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-2`.

## Чек-лист

- [x] Прочитать обязательные документы и канон `arch/etcdnode/**`
- [x] Изучить фактический код и тестовый харнесс
- [x] RED: написать 2 тестовых файла (7 тестов), зафиксировать падение
- [x] GREEN: создать `AdminPanelWorkersHandler.cs`, точечные правки `ApiModule.cs`, `EtcdApiMetrics.cs`
- [x] Проверка: сборка и юнит-тесты (`--no-build`), зафиксировать счётчики и EXIT

## Прочитанные документы

Прочитаны до начала реализации: `AGENTS.base.md`, `TASKS.md`, `TESTS.md`,
`REVIEW.md`, `AGENTS.md` worktree; `spec.md` §3.2, §4.4, §8 п. 2; `draft.md`
(поиск по координации); `stage-2/plan.md` Task 4 (строки 293–335), Global
Constraints (13–20) и гейты (§6, строки 432–500); канон `arch/etcdnode/`:
`07-api.md` §2, `09-api-sections.md` §2/§6, `08-operability.md` §4,
`12-worker-coordination.md` §1–§3, `processes/enums.md` §9–§10,
`processes/j-worker-coordination.md` §1–§4; код `ApiModule.cs`,
`EtcdApiMetrics.cs`, `EtcdNodeOptionsProvider.cs`, `Options.cs`,
`Workers/{WorkerCoordinationKeys,WorkerHeartbeat,WorkerStatus,WorkerCoordinationStore}.cs`,
`Etcd/EtcdDomainKeys.cs`, `AdminPanelRouteTests.cs`, `FakeEtcdGateway.cs`,
`FakeTimeProvider.cs`, `WorkerCoordinationStoreTests.cs`,
`WorkerLivenessSettingsTests.cs`.

Канон подтверждает: `GET /api/admin-panel/workers/{type}` → 200
`{"items":[{"instance","address","status","leader","last_seen_unix"}]}`,
404 (неизвестный тип), 503 (отказ etcd); метрика `admin-get-workers`
(`08-operability.md` §4); сортировка `instance` (`Ordinal`), `last_seen_unix`
= `unix` отметки (`J` §3). Замечено: `WorkerAddressStatusItem` из Task 1
не имеет `[JsonPropertyName("last_seen_unix")]`; для соблюдения канона и
теста маршрута сериализация поля будет обеспечена в рамках Task 4 без правки
файлов Task 1 (решение зафиксировано ниже).

## RED

Написаны 2 тестовых файла (7 тестов):
`src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelWorkersHandlerTests.cs`
(4 теста) и `AdminPanelWorkersRouteTests.cs` (3 теста, Kestrel-хост по образцу
`AdminPanelRouteTests.cs`, DI `EtcdApiMetrics`, `WorkerCoordinationStore`,
`AdminPanelWorkersHandler`, `EtcdNodeOptionsProvider`, `TimeProvider.System`,
`MeterListener`).

Команда: `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/stage2-t4-nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t4-nuget-plugins NUGET_SCRATCH=/tmp/stage2-t4-nuget-scratch dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/stage2-t4-red.log 2>&1; echo EXIT=$? >> /tmp/stage2-t4-red.log` (перед сборкой лок `/tmp/stage2-build.lock`, снят `rmdir`).

Результат: `EXIT=1`, `0 Warning(s)`, `1 Error(s)`:
`AdminPanelWorkersHandlerTests.cs(14,21): error CS0246: The type or namespace name 'AdminPanelWorkersHandler' could not be found` — причина совпадает с планом: обработчик ещё не создан.

## GREEN

Ровно 5 файлов задачи:

1. Create `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelWorkersHandler.cs`:
   `UnknownWorkerTypeException`, `AdminPanelWorkersResponse(IReadOnlyList<WorkerAddressStatusItem> Items)`,
   `AdminPanelWorkersHandler(WorkerCoordinationStore, EtcdNodeOptionsProvider, TimeProvider)`
   с `HandleAsync(string type, CancellationToken ct)` по шагу 2 плана.
2. Modify `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`: +1 маршрут
   `GET /api/admin-panel/workers/{type}` перед `MapPost("/api/etcd/stop", ...)`,
   коды 200/404/503, метрика `admin-get-workers` через `GetStatusCode(response)`.
3. Modify `src/DataCluster.EtcdNode.App/Api/EtcdApiMetrics.cs`: строка 12 —
   добавлен `admin-get-workers` в комментарий перечня `operation`; код счётчика не тронут.
4. Create `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelWorkersHandlerTests.cs` (4 теста).
5. Create `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelWorkersRouteTests.cs` (3 теста).

### Отклонения от буквального сниппета плана (в рамках 5 файлов)

1. **Сериализация `last_seen_unix`.** `WorkerAddressStatusItem` (Task 1) не имеет
   `[JsonPropertyName("last_seen_unix")]`, поэтому `Results.Ok(result.Value)` с
   настройками ASP.NET Core по умолчанию выдавал бы `lastSeenUnix` вместо
   контрактного `last_seen_unix` (`07-api.md` §2, `J` §3) и ломал тест 5 плана.
   Файл Task 1 не трогался: в `AdminPanelWorkersHandler.cs` добавлен
   `WorkerAddressStatusItemsConverter` (атрибут на свойстве `Items` ответа),
   пишущий элементы в snake_case с `last_seen_unix`. Сигнатура
   `AdminPanelWorkersResponse` и `Results.Ok(result.Value)` сохранены.
2. **DI-вывод параметров на .NET 11.** Сниппет плана с параметром
   `AdminPanelWorkersHandler handler` в лямбде маршрута вызывает
   `InvalidOperationException: Failure to infer one or more parameters` при
   первом request в ЛЮБОМ Kestrel-хосте, где `MapWorkerApi()` не регистрирует
   новый обработчик в DI: .NET 11 строит метаданные всех эндпоинтов сразу.
   Это ломало 21 существующий тест (`AdminPanelRouteTests`,
   `DiscoveryRouteTests`, `PasswordHandlerTests`). Вместо правки чужих хостов и
   `Program.cs` (задача 5) в `ApiModule.cs` обработчик резолвится из
   `context.RequestServices.GetRequiredService<AdminPanelWorkersHandler>()`
   при вызове нового маршрута; в тестовом хосте Task 4 обработчик зарегистрирован.
3. **DI тестового хоста.** Помимо перечисленных в плане 5 сервисов, в
   `AdminPanelWorkersRouteTests` зарегистрированы остальные обработчики
   `ApiModule` по образцу `AdminPanelRouteTests.cs:62-75` (требуется для вывода
   метаданных всех маршрутов на .NET 11).

## Проверка

Все команды — в фоне, полный вывод в файл; сборка и тесты раздельными
командами, тесты только с `--no-build`; env-префикс при команде;
`NUGET_HTTP_CACHE_PATH=/tmp/stage2-t4-nuget-http`,
`NUGET_PLUGINS_CACHE_PATH=/tmp/stage2-t4-nuget-plugins`,
`NUGET_SCRATCH=/tmp/stage2-t4-nuget-scratch` (обход NU1900 по правам,
без правок репозитория); перед каждой сборкой лок `/tmp/stage2-build.lock`
(ожидание ≤20 с, обязательный `rmdir` после).

- RED сборка `/tmp/stage2-t4-red.log`: `EXIT=1`, `0 Warning(s)`, `1 Error(s)`,
  `CS0246: AdminPanelWorkersHandler` — причина как в плане.
- GREEN сборка `/tmp/stage2-t4-green-build.log`: `EXIT=0`,
  `0 Warning(s)`, `0 Error(s)`.
- GREEN тесты `/tmp/stage2-t4-green-test.log`
  (`--filter "FullyQualifiedName~AdminPanelWorkers"`):
  `EXIT=0`, `Failed: 0, Passed: 7, Skipped: 0, Total: 7`.
- Регрессия полного юнит-проекта `/tmp/stage2-t4-unit-regression.log`:
  `EXIT=0`, `Failed: 0, Passed: 575, Skipped: 0, Total: 575`.

## Не проверено / решения

- Не запускались (запрещено заданием, гейты лида): `DataCluster.E2ePrepare`,
  интеграционные тесты, живой mTLS-контур CN `adminpanel`, остальные 6
  юнит-проектов.
- Решения зафиксированы в разделе «Отклонения от буквального сниппета плана»:
  конвертер `last_seen_unix` и резолв обработчика через `HttpContext.RequestServices`
  не требуют правок файлов других задач и `arch/**`.
- По пункту N1 ревью `stage-2/review.md`: точечно обновлена только шапка-перечень
  `ApiModule.cs:10-23` (добавлены `GET /api/admin-panel/workers/{type}` и метрика
  `admin-get-workers`); исполняемый код не менялся, проверка чтением `git diff`.

