# Этап 12, задача 2: клиент канала 1, парсеры и выбор адреса с failover — лог исполнения

Worktree: `.worktrees/feat-s3worker-stage-12`, ветка `feat-s3worker-stage-12`, HEAD `9348847`.
План: `stage-12/plan.md` (задача 2, шаги 1–5), канон задачи 1 принят (`stage-12/review.md`).
Объём: 4 файла кода (`Core`, `Etcd`) + 2 файла юнит-тестов; шаг 5 (коммит) НЕ выполняется.

## Чек-лист по шагам 1–5

- [x] Шаг 1 (красная фаза — тесты): создать `WorkerManagementParserTests.cs` (5 `[Fact]`) и `WorkerAddressSelectorTests.cs` (3 `[Fact]`)
- [x] Шаг 2 (красная фаза — ожидаемое падение): сборка `DataCluster.AdminPanel.UnitTests` → FAIL `CS0246`
- [x] Шаг 3 (зелёная фаза — минимальная реализация): создать 4 файла (`WorkerManagementModels.cs`, `Channel1WorkerModels.cs`, `Channel1WorkerParser.cs`, `WorkerAddressSelector.cs`)
- [x] Шаг 4 (зелёная фаза — проверка): сборка EXIT=0, тесты Passed, Failed: 0, без Skipped, базовое + 8
- [x] Правка N1 по ревью `stage-12/review-task2.md`: негативный тест + проверка `generated=true ⇒ updated_unix != null`, повторные сборка и тесты (базовое + 9)
- [ ] Шаг 5 (коммит): НЕ выполняется по заданию (коммитит лид этапа)

## Базовый счётчик тестов

`DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo` → `Passed! - Failed: 0, Passed: 160, Skipped: 0, Total: 160`, `EXIT=0`. Лог: `stage-12/logs/task2-baseline-test.log`.

Обход инфраструктуры: первый `dotnet build` без env-префикса упал на `NU1900` (`Access to the path '/Users/demakaev/.local/share/NuGet/http-cache/.../vuln_index.dat-new' is denied`, `TreatWarningsAsErrors=true`). По правилу доступности ресурсов кэш NuGet вынесен в `/tmp/datacluster-s12-task2-nuget/{http-cache,plugins-cache,scratch}` через env-префикс при команде (`NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`), файлы репозитория не менялись; сборка прошла `Build succeeded, 0 Warning(s), 0 Error(s)`. Логи: `stage-12/logs/task2-baseline-build.log`, `stage-12/logs/task2-baseline-build-nuget-tmp.log`. Ожидаемый счётчик после зелёной фазы: `160 + 8 = 168`; после негативного теста N1 — `160 + 9 = 169`.

## Результаты по шагам

### Шаг 1

Созданы 8 `[Fact]` строго по шагу 1 плана:
- `src/tests/DataCluster.AdminPanel.UnitTests/WorkerManagementParserTests.cs` (5): `ParseWorkers_ReadsAllFields_AndSortsByInstanceOrdinal` (включая игнорирование неизвестных полей), `ParseWorkers_AcceptsEmptyItems`, `ParseWorkers_RejectsUnknownStatusAndNonHttpsAddress`, `ParseServerCert_GetWithEmptyItemsHasGeneratedTrue_AndOmitsUpdatedUnixWhenFalse`, `ParseCount_RejectsNegativeOrFractional`.
- `src/tests/DataCluster.AdminPanel.UnitTests/WorkerAddressSelectorTests.cs` (3): `Select_KeepsOnlyActiveHttpsAddresses_InOrdinalOrder`, `Select_ReturnsEmpty_WhenNoActiveItems`, `Select_SkipsInvalidHttpsUrl_EvenWhenActive`.

### Шаг 2

Команда: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-s12-task2-nuget/http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-s12-task2-nuget/plugins-cache NUGET_SCRATCH=/tmp/datacluster-s12-task2-nuget/scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo`.
Результат: **FAIL**, `error CS0246: The type or namespace name 'WorkerAddressSelector' could not be found` (`WorkerAddressSelectorTests.cs(9,22)`), `0 Warning(s), 1 Error(s)`, `EXIT=1` — ожидаемое падение: типы парсера, селектора и моделей ещё не созданы. Полный вывод: `stage-12/logs/task2-step2-red-build.log`.

### Шаг 3

Созданы 4 файла строго по разделу Interfaces плана:
- `src/DataCluster.AdminPanel.Core/WorkerManagementModels.cs`: `WorkerTypes.Known` (`etcdnode`, `s3worker`), `WorkerAddressStatus` (`Active`, `Stale`, `Unreachable`), `WorkerAddressStatusItem`, `WorkerCountInfo`, `WorkerServerCertItem`, `WorkerServerCertBatch`, `ActiveWorkerAddress`.
- `src/DataCluster.AdminPanel.Etcd/Api/Channel1WorkerModels.cs`: единственное объявление `Channel1ResponseFormatException`, `Channel1AgentException(StatusCode, Body)`, `IChannel1WorkerClient`, `Channel1WorkerClient(IWorkerApiGateway)` — 4 операции через `gateway.SendAsync` с путями `/api/admin-panel/workers/{Uri.EscapeDataString(type)}...`, `requestedBy: null`, `Channel1AgentException` при статусе `< 200 || > 299`, `Channel1ResponseFormatException` при пустом теле; `WorkerApiUnavailableException` шлюза пробрасывается без перехвата; тела ответов и секреты в логи не пишутся.
- `src/DataCluster.AdminPanel.Etcd/Api/Channel1WorkerParser.cs`: `ParseCount`, `ParseWorkers`, `ParseServerCert`; `JsonDocument`, только whitelisted поля, `ValueKind == Number && TryGetInt64`, проверка абсолютного `https`-URL с непустым хостом, `status` из канона §10 (`ACTIVE`/`STALE`/`UNREACHABLE`), сортировка по `instance` (`StringComparer.Ordinal`), при нарушении контракта `Channel1ResponseFormatException`.
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerAddressSelector.cs`: чистая функция без HTTP/etcd — `Select` и `FirstOrDefault`, отбор только `Active` + валидный `https`, порядок по `instance` (`Ordinal`).

### Шаг 4

1. Сборка (отдельная команда, env-префикс): `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` — `stage-12/logs/task2-step4-green-build.log`.
2. Тесты (отдельная команда, `--no-build`): первый прогон дал `Failed: 1, Passed: 167, Skipped: 0` — детерминированный дефект утверждения в новом тесте `ParseServerCert_GetWithEmptyItemsHasGeneratedTrue_AndOmitsUpdatedUnixWhenFalse`: `FluentAssertions.Be` на `record` с `IReadOnlyList<WorkerServerCertItem>` сравнивает ссылки на списки, а не содержимое; production-код корректен (`stage-12/logs/task2-step4-green-test.log`). Утверждение заменено на проверку `Type`/`Generated`/`Items.Should().BeEmpty()`; это не нестабильный тест (флаков нет), повторного прогона без правки не было.
3. Повторная сборка: `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` — `stage-12/logs/task2-step4-green-build2.log`.
4. Повторные тесты: `Passed! - Failed: 0, Passed: 168, Skipped: 0, Total: 168`, `EXIT=0` — `stage-12/logs/task2-step4-green-test2.log`. Счётчик `160 + 8 = 168` совпал с ожидаемым, `Skipped` отсутствует.

### Правка N1 (по ревью `stage-12/review-task2.md`, вердикт «правки нужны, блокеров нет», Средняя 1)

- **Статус N1:** исправлено.
- Негативный тест `ParseServerCert_RejectsGeneratedTrueWithoutUpdatedUnix` добавлен в `WorkerManagementParserTests.cs` (проверяет отсутствие и `null` в `updated_unix` при `generated=true` в элементе).
- Красная фаза (по TDD): сборка `Build succeeded, 0 Warning(s), 0 Error(s)` (`stage-12/logs/task2-n1-red-build.log`), тесты `Failed: 1, Passed: 168, Skipped: 0, Total: 169`, `EXIT=1` — `Assert.Throws() Failure: No exception was thrown` на новом тесте (`stage-12/logs/task2-n1-red-test.log`).
- Точечная правка `Channel1WorkerParser.cs` (`ParseServerCert`): после чтения `updated_unix` добавлено `if (itemGenerated && updatedUnix is null) throw new Channel1ResponseFormatException();`; обработка `generated=false` без изменений.
- Повторная зелёная проверка (сборка и тесты отдельными командами, env-префикс при сборке, `--no-build` у тестов): `Build succeeded, 0 Warning(s), 0 Error(s)`, `EXIT=0` (`stage-12/logs/task2-n1-green-build.log`); `Passed! - Failed: 0, Passed: 169, Skipped: 0, Total: 169`, `EXIT=0` (`stage-12/logs/task2-n1-green-test.log`). Счётчик `160 + 9 = 169`, `Skipped` отсутствует.

### Шаг 5

Не выполняется по заданию (коммитит лид этапа).

## Итог и непроверенное

**Итог:** задача 2 выполнена по TDD (красная фаза `CS0246` → зелёная минимальная реализация → `Build succeeded`, `Passed 168`, `Failed 0`, `Skipped 0`), затем закрыт пункт ревью N1 с негативным тестом и повторной зелёной проверкой (`Passed 169`, `Failed 0`, `Skipped 0`). 6 файлов созданы, шаг 5 не выполнялся.

**Не проверено:** интеграционные сценарии и ревью этапа (задачи 3 и 5 плана), поведение `Channel1WorkerClient` на реальном/фейковом агенте канала 1 (юнит-тесты покрывают только парсеры и селектор); обход NuGet через `/tmp` потребовался из-за прав на `~/.local/share/NuGet/http-cache`, файлы репозитория не менялись.
