# Этап 10 — Задача 3: discovery: хранилище, парсер ответа, опрос раз в 5 с — отчёт

- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`.
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md`, задача 3 (строки 1312–1660).
- Канон: `arch/adminpanel/02-etcd-contract.md` §5 (строки 76–115), `arch/adminpanel/01-architecture.md` §6, §8.
- Логи команд: `/tmp/datacluster-stage10-task3-*.log`.
- Коммит не делается (закоммитит лид).
- Статус: выполнена (ожидает ревью и коммита лида).

## Чек-лист

- [x] Исходное состояние worktree/HEAD зафиксировано
- [x] Каркас отчёта создан
- [x] Красная фаза: тесты `DiscoveryStoreTests` (2), `DiscoveryResponseParserTests` (5), `DiscoveryPollerTests` (15) написаны до production-типов; сборка падает с `CS0246`/`CS0234` (лог)
- [x] Красная фаза: заглушки сигнатур без логики — тесты падают на утверждениях (17 failed), `Interval_IsFiveSeconds` проходит (лог)
- [x] Реализация: `Discovery/DiscoveryStore.cs`
- [x] Реализация: `Discovery/DiscoveryResponseParser.cs`
- [x] Реализация: `Discovery/DiscoveryPoller.cs`
- [x] Зелёная фаза: сборка Release `DataCluster.AdminPanel.UnitTests` 0/0 (лог)
- [x] Зелёная фаза: `AdminPanel.UnitTests` 125 passed / 0 failed / 0 skipped `--no-build` (лог)
- [x] Grep-проверки: нет `Thread.Sleep`/`Task.Delay`; в `DiscoveryPoller.cs` один `PeriodicTimer`/`Interval`; нет секретов/URL в логах
- [x] `git diff --check` без ошибок
- [x] Итоговый diff/файлы зафиксированы в отчёте

## 1. Исходное состояние

Команда (фон, лог `/tmp/datacluster-stage10-task3-status.log`): `git status --porcelain=v1 --branch`, `git log --oneline -8`.

- Ветка `feat-adminpanel`; HEAD `e838251` («Этап 10, задача 2: код-ревью — принимается, замечаний нет»), перед ним `4768460` (задача 2), `5530101` (ревью задачи 1), `9601772` (задача 1), `1563585` (ревью задачи 0), `fce7000` (задача 0), `2630226` (ревью плана).
- Рабочее дерево чистое; перед началом создан только этот отчёт (`?? .../task-3-report.md`).
- Задачи 0–2 выполнены и приняты: канон discovery и env TLS зафиксирован; `ApiOptions`/`ApiTlsOptions` и `WorkerTlsMaterial`/`WorkerTlsHandler` существуют. `Discovery/` в `DataCluster.AdminPanel.Etcd` и `Discovery/` в `DataCluster.AdminPanel.UnitTests` отсутствуют — создаются этой задачей.
- Каталоги NuGet-кэша для env-префикса: `/tmp/datacluster-stage10-task3/nuget-{http-cache,plugins-cache,scratch}`.

## 2. Красная фаза

### 2.1. Тесты до production-типов

Созданы три тестовых файла до появления каких-либо production-типов discovery:
- `src/tests/DataCluster.AdminPanel.UnitTests/Discovery/DiscoveryStoreTests.cs` — 2 факта (`Initial_IsEmpty`, `Replace_ReturnsLatestList`);
- `.../Discovery/DiscoveryResponseParserTests.cs` — 5 фактов (`ParsesValidArray_PreservesOrder`, `OptionalFields_Defaulted`, `InvalidElements_Skipped`, `NonArray_ReturnsNull`, `BrokenJson_ReturnsNull`);
- `.../Discovery/DiscoveryPollerTests.cs` — 15 фактов по §3.2 плана; stub `HttpMessageHandler` маршрутизирует по URL, отдаёт статус/тело или бросает `HttpRequestException`/`TaskCanceledException`, считает вызовы/методы/URI; `PollOnceAsync(CancellationToken.None)`, без sleep/задержек.

Сборка (фон, лог `/tmp/datacluster-stage10-task3-red1-build.log`, env-префикс `NUGET_HTTP_CACHE_PATH/NUGET_PLUGINS_CACHE_PATH/NUGET_SCRATCH` → `/tmp/datacluster-stage10-task3/...` при самой команде):
```
dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
```
Результат: `Ошибок: 5`, `EXIT=1`: `CS0234: Тип или имя пространства имен "Discovery" не существует в пространстве имен "DataCluster.AdminPanel.Etcd"` (все 3 тестовых файла), `CS0246: Не удалось найти тип или имя пространства имен "DiscoveryPoller"` и `"DiscoveryStore"` (`DiscoveryPollerTests.cs(45,...)`). Тесты в этой фазе не запускались — бинарник не собран.

### 2.2. Заглушки сигнатур без логики

Созданы `Discovery/DiscoveryStore.cs`, `Discovery/DiscoveryResponseParser.cs`, `Discovery/DiscoveryPoller.cs` только с сигнатурами/пустой логикой: `DiscoveryStore.Current => []`, `Replace` — no-op; `DiscoveryResponseParser.Parse => null`; `DiscoveryPoller` — конструктор с параметрами плана, `Interval = 5 с`, `ExecuteAsync => Task.CompletedTask`, `PollOnceAsync => Result.Failed("not implemented")`.

Сборка (фон, лог `/tmp/datacluster-stage10-task3-red2-build.log`):
```
dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
```
Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

Прогон (фон, `--no-build`, лог `/tmp/datacluster-stage10-task3-red2-test.log`, выжимка `/tmp/datacluster-stage10-task3-red2-test-summary.txt`):
```
dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --nologo
```
Результат: `Failed!  - Failed: 17, Passed: 108, Skipped: 0, Total: 125`, `EXIT=1`. Упали 17 новых фактов на утверждениях: `DiscoveryStoreTests.Replace_ReturnsLatestList` (`Expected store.Current to be equal to ...`); `DiscoveryResponseParserTests` 3 факта (`Expected object not to be <null>`); `DiscoveryPollerTests` 13 фактов (`Expected result.IsSuccess to be True, but found False`, `Expected store.Current to be equal to ...`, `Expected mixedResult...`, `PollOnce_Cancelled` — `Expected a <System.OperationCanceledException> to be thrown, but no exception was thrown`). Прошли на заглушках 5 новых фактов, чьи ожидания совпадают с их поведением по умолчанию: `Initial_IsEmpty`, `NonArray_ReturnsNull`, `BrokenJson_ReturnsNull`, `NoEntryPoints_FailsAndKeepsLastList` (заглушка всегда failed), `Interval_IsFiveSeconds`. Красная фаза подтверждена: 22 новых факта в пуле (125 = 103 + 22), все 17 поведенческих падений — на утверждениях, не на инфраструктуре.

## 3. Реализация

Все три production-файла созданы в `src/DataCluster.AdminPanel.Etcd/Discovery/` по §3.2–§3.3 и сниппетам задачи 3 плана; `Program.cs`, существующие production-файлы, `csproj` и потребители не менялись.

1. `Discovery/DiscoveryStore.cs` — `IDiscoveryStore` (`Current`, `Replace`) и `DiscoveryStore` с `private volatile IReadOnlyList<WorkerEndpoint> _current = []`; `Current` никогда не `null`, `Replace` атомарно заменяет ссылку без копирования и блокировок.
2. `Discovery/DiscoveryResponseParser.cs` — `DiscoveryParseResult(Endpoints, Skipped)` и `DiscoveryResponseParser.Parse(string?)`: `null` для пустой/whitespace строки, битого JSON (`JsonException`) и корня не-массива; элементы — только объекты с `url` (абсолютный `https` с непустым хостом) и непустым/не-whitespace `instance`; невалидные элементы `Skipped++`; `since_unix` — `Int64` или `0`; `cert_thumbprint` — строка или `null`; порядок ответа сохраняется; пустой/полностью невалидный массив — успешный результат с пустым `Endpoints`.
3. `Discovery/DiscoveryPoller.cs` — `BackgroundService` с `public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5)`; `ExecuteAsync` — `PeriodicTimer(Interval)` с первым опросом сразу при старте (`do { await PollOnceAsync(stoppingToken); } while (await timer.WaitForNextTickAsync(stoppingToken));`); `PollOnceAsync`:
   - кандидаты: валидные `https`-URL последнего списка (`store.Current`), затем входные точки `ApiOptions.Endpoints`; невалидные отфильтрованы, дубли по `StringComparer.Ordinal` убраны; при отсутствии кандидатов — warning один раз на серию отказов и `Result.Failed("AdminPanel:Api:Endpoints is not set or invalid")` без HTTP-запросов;
   - HTTP-клиент — named client `WorkerApiGateway.HttpClientName` (`"workers"`) через `IHttpClientFactory`, таймаут — существующий `WorkerApiOptions.TimeoutSec`, если `> 0`; запрос `GET new Uri(new Uri(candidate), "/api/discovery/nodes")`;
   - перебор последовательный до первого `200`: не-`200` (включая прочие 2xx вроде 202/201) — следующему кандидату; `HttpRequestException` → `"transport error"`, `TaskCanceledException` при неотменённом `ct` → `"request timeout"`; тело не JSON-массив/битый JSON → `"discovery response is not a JSON array"` и следующий кандидат; `ct.ThrowIfCancellationRequested()` до запроса — отмена пробрасывается, store не меняется;
   - успех (`200` + JSON-массив, включая `[]`) — `store.Replace(parsed.Endpoints)`, сброс `_failing` с info-логом `"discovery poll recovered ({Count} endpoints)"`; при исчерпании кандидатов — `WarnFailure(lastError)` (warning один раз на серию отказов, шаблон `"discovery poll failed — last known list kept ({Count} endpoints): {Reason}"`) и `Result.Failed("discovery poll failed: " + lastError)`; последний список не меняется;
   - `Reason` — только фиксированные строки; значения URL/PEM/сертов/ключей не логируются; `Thread.Sleep`/`Task.Delay` нет, `PeriodicTimer` один — на `Interval`.
4. Тесты (новые файлы, usings по плану):
   - `Discovery/DiscoveryStoreTests.cs` — 2 факта (`Initial_IsEmpty`, `Replace_ReturnsLatestList`: элементы последнего списка, отсутствие прежнего, ссылка на переданный список);
   - `Discovery/DiscoveryResponseParserTests.cs` — 5 фактов (`ParsesValidArray_PreservesOrder`, `OptionalFields_Defaulted`, `InvalidElements_Skipped` (8 пропущенных: относительный/http/без хоста `url`, без/пустой/whitespace `instance`, не-объекты; валидный с лишним полем сохранён), `NonArray_ReturnsNull` (`{}`, `"text"`, `123`, `null`, пусто, whitespace), `BrokenJson_ReturnsNull`);
   - `Discovery/DiscoveryPollerTests.cs` — 15 фактов по списку плана: stub `HttpMessageHandler` маршрутизирует по `RequestUri.Host`, возвращает статус/тело или бросает `HttpRequestException`/`TaskCanceledException`; `SharedHandlerFactory` выдаёт новый `HttpClient` на `CreateClient` и не диспозит общий stub (иначе повторный тик в тесте 11 падал бы на disposed handler); трекинг `Calls`/`Requests` (метод и URI); тесты 1–11, 13–15 без sleep и фиксированных задержек, `PollOnceAsync(CancellationToken.None)`; тест 15 — заранее отменённый `CancellationTokenSource`. В факте 13 вторая часть — один кандидат (`known` с URL `https://only:8080` + входная точка `https://only:8080`, дедупликация в один) отвечает `201` с валидным массивом `a`: результат failed, `store.Current` остаётся прежним `[known]`, handler вызван один раз.
5. Счётчики фактов в новых файлах (лог `/tmp/datacluster-stage10-task3-fact-counts.log`): `[Fact]` 2 / 5 / 15 = 22; итог `AdminPanel.UnitTests` 103 + 22 = 125.

## 4. Зелёная фаза и проверки

Все команды запущены в фоне из worktree `feat-adminpanel`, полный вывод — в файлы `/tmp/datacluster-stage10-task3-*.log`; env-префикс `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-task3/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-task3/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-task3/nuget-scratch` — при самой команде.

1. **Сборка `AdminPanel.UnitTests` (Release) после реализации** (лог `/tmp/datacluster-stage10-task3-green-build.log`):
   ```
   dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0` (собраны `Shared.Core/Tls/Etcd`, `AdminPanel.Core/Etcd/Api/UnitTests`).
2. **Прогон `AdminPanel.UnitTests` (`--no-build`, отдельная команда)** (лог `/tmp/datacluster-stage10-task3-green-test.log`):
   ```
   dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --nologo
   ```
   Результат: `Passed!  - Failed:     0, Passed:   125, Skipped:     0, Total:   125, Duration: 3 s - DataCluster.AdminPanel.UnitTests.dll (net11.0)`, `EXIT=0` — **125 passed / 0 failed / 0 skipped** (103 → 125, +22: store +2, parser +5, poller +15).
3. **Точечное уточнение теста 13** (вторая часть — ровно один кандидат с `201`, как в плане: `known` URL `https://only:8080` + входная точка `https://only:8080` дедуплицируются; ожидание `createdHandler.Calls.Should().ContainSingle()` вместо `HaveCount(2)`). После правки:
   - сборка Release (лог `/tmp/datacluster-stage10-task3-green-build2.log`): `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`;
   - прогон `--no-build` (лог `/tmp/datacluster-stage10-task3-green-test2.log`): `Passed!  - Failed:     0, Passed:   125, Skipped:     0, Total:   125, Duration: 3 s`, `EXIT=0` — **финальный прогон 125 passed / 0 failed / 0 skipped**.
4. **Grep-проверки** (логи `/tmp/datacluster-stage10-task3-grep-*.log`):
   - `grep -rnE 'Thread\.Sleep|Task\.Delay' src/DataCluster.AdminPanel.Etcd/Discovery src/tests/DataCluster.AdminPanel.UnitTests/Discovery` → вывод пуст, `EXIT=1` (`grep-sleep.log`, `grep-sleep-final.log`);
   - `grep -nE 'PeriodicTimer|TimeSpan\.FromSeconds|Interval|Thread\.Sleep|Task\.Delay' src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryPoller.cs` → строки 24 (`public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);`), 30 (`using var timer = new PeriodicTimer(Interval);`), 55 (`client.Timeout = TimeSpan.FromSeconds(seconds);` — существующий `TimeoutSec`), `EXIT=0` (`grep-timer.log`); один `PeriodicTimer` и одна константа `Interval` = 5 с, sleep/delay нет;
   - `grep -nE 'LogWarning|LogInformation|LogError' .../DiscoveryPoller.cs` → только строки 82 (`"discovery poll recovered ({Count} endpoints)"`, счётчик) и 105 (`WarnFailure` с шаблоном `"discovery poll failed — last known list kept ({Count} endpoints): {Reason}"`); значения URL/сертов/ключей/PEM не логируются (`grep-logs.log`).
5. **`git diff --check`** → пусто, `EXIT=0` (`/tmp/datacluster-stage10-task3-diffcheck-final.log`). Дополнительно проверка пробелов untracked-файлов (`git diff --no-index --check /dev/null <файл>` по каждому из 6 новых файлов кода/тестов и отчёту) — замечаний нет (`/tmp/datacluster-stage10-task3-whitespace-untracked.log`).
6. **Границы диффа** (лог `/tmp/datacluster-stage10-task3-status-final.log`): `git status --short --branch` — только `?? docs/.../task-3-report.md`, `?? src/DataCluster.AdminPanel.Etcd/Discovery/`, `?? src/tests/DataCluster.AdminPanel.UnitTests/Discovery/`; `git diff --stat` пуст (отслеживаемые файлы не изменены); `git diff --check` пуст.

## 5. Итог, границы диффа, не проверено

Untracked-файлы задачи (лог `/tmp/datacluster-stage10-task3-status-final.log`):

```
?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-3-report.md
?? src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryPoller.cs
?? src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryResponseParser.cs
?? src/DataCluster.AdminPanel.Etcd/Discovery/DiscoveryStore.cs
?? src/tests/DataCluster.AdminPanel.UnitTests/Discovery/DiscoveryPollerTests.cs
?? src/tests/DataCluster.AdminPanel.UnitTests/Discovery/DiscoveryResponseParserTests.cs
?? src/tests/DataCluster.AdminPanel.UnitTests/Discovery/DiscoveryStoreTests.cs
```

- Созданы ровно 3 production-файла (`Discovery/DiscoveryStore.cs`, `Discovery/DiscoveryResponseParser.cs`, `Discovery/DiscoveryPoller.cs`) + 3 unit-тестовых файла (`Discovery/DiscoveryStoreTests.cs` — 2, `DiscoveryResponseParserTests.cs` — 5, `DiscoveryPollerTests.cs` — 15) + этот отчёт. Итого 7 путей (6 кода/тестов + отчёт).
- Не изменялись: `arch/**`, `docs/**` кроме этого отчёта, `Program.cs`, `WorkerApiGateway.cs`, `WorkerHealthPoller.cs`, `SnapshotRefresher.cs`, `WorkerEndpointsParser.cs`, `ApiOptions.cs`, `ApiTlsOptions.cs`, `WorkerTlsMaterial.cs`, `WorkerTlsHandler.cs`, `csproj`, `appsettings.json`, `Directory.Packages.props`, `deploy/**`, `docker/**`, EtcdNode/StartupPanel/Shared, задачи 4–6 (DI/потребители/интеграционные тесты/харнесс и т. п.). Никаких коммитов не сделано.
- **Итог:** задача 3 выполнена — созданы самостоятельные типы discovery (`DiscoveryStore`/`IDiscoveryStore`, `DiscoveryResponseParser`, `DiscoveryPoller`) с алгоритмом §3.2–§3.3 плана (интервал 5 с, первый тик при старте, кандидаты «последний список → входные точки», толерантный разбор, сохранение последнего списка при отказе, отмена пробрасывается, логи без секретов/URL) и 22 юнит-теста; финальный прогон `DataCluster.AdminPanel.UnitTests` — **125 passed / 0 failed / 0 skipped**, сборка Release — **0 ошибок / 0 предупреждений**; `git diff --check` чист.

**Не проверено:**
- `Program.cs`/DI и существующие потребители (`WorkerApiGateway`, `WorkerHealthPoller`, `SnapshotRefresher`) в этой задаче не переключались и не проверялись — это задача 4; `DiscoveryPoller.ExecuteAsync` через реальный фоновый запуск/`PeriodicTimer` в юнит-тестах не проверялся (тесты покрывают `Interval`, `PollOnceAsync` и отсутствие sleep; интеграция/живой опрос — задачи 5–6).
- Реальный HTTPS/mTLS-опрос через `WorkerTlsHandler` и `IHttpClientFactory` в этой задаче не проверялся (unit-тесты используют stub `HttpMessageHandler`); живой HTTPS/failover/хранение последнего списка — интеграционные тесты задачи 5, полные гейты — задача 6.
- `DataCluster.AdminPanel.IntegrationTests` и остальные юнит-серии/`DataCluster.slnx`/`EtcdNode.IntegrationTests` не запускались (в задаче 3 по плану только `AdminPanel.UnitTests` Release); поведение на реальном etcd/агентах и приёмка панели — вне задачи 3.
- Лог warning/инфо «один раз на серию отказов/recovery» проверяется косвенно кодом (`_failing`), отдельного assert на логгер в тестах нет (план допускает не проверять лог).
