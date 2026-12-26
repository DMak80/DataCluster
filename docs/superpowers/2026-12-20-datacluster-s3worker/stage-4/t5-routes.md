# Task 5 (трек C2): маршруты панели `POST/GET /api/admin-panel/workers/{type}/server-cert` и метрики — отчёт

Дата: 2026-12-26
Worktree: `.worktrees/feat-s3worker-stage-4`, HEAD базы: `e8f91bf`
Файлы задачи:
- modify: `src/DataCluster.EtcdNode.App/Api/ApiModule.cs`
- create: `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs`

Итог: 5 новых Kestrel-тестов + 7 базовых `AdminPanelRouteTests` зелёные (`Passed: 12, Failed: 0, Skipped: 0`), сборка решения `Предупреждений: 0, Ошибок: 0`, все гейты чисты.

## Чек-лист шагов

- [x] Шаг 1: канон до кода (`07-api.md` §2, `08-operability.md` §4) — проверка готовности
- [x] Шаг 2: TDD красная фаза — 5 Kestrel-тестов, сборка и тесты отдельными командами, `404 NotFound`
- [x] Шаг 3: минимальная реализация в `ApiModule.cs` + заголовок-комментарий
- [x] Шаг 4: зелёная фаза — сборка и тесты отдельными командами, `Passed: 5 + 7, Failed: 0, Skipped: 0`
- [x] Критерии готовности и `git diff --check`

## Шаг 1: канон до кода

Канон готов (Task 1): `arch/etcdnode/07-api.md:58–59` фиксирует оба маршрута с телами `{"type","generated","items":[…]}` и кодами 200/404/503, `arch/etcdnode/07-api.md:189–210` — детали `items` и `updated_unix?`; `arch/etcdnode/08-operability.md:123–129` — метки `admin-post-worker-server-cert` и `admin-get-worker-server-cert`. `EtcdNodeApiAuthMiddleware.cs:109–133` уже ограничивает префикс `/api/admin-panel/*` для CN `adminpanel`, правка не требуется. Проверка: job `bash-0159b8e10f444901`, лог `t5-step1-canon.log`, `EXIT=0`.

## Шаг 2: TDD красная фаза

Создан `WorkerServerCertRouteTests.cs` с 5 Kestrel-тестами по образцу `AdminPanelRouteTests.StartHostAsync`: `UseUrls("http://127.0.0.1:0")`, `MeterListener` на `"etcdnode-worker-cert-route-test"`, `AddSingleton(new EtcdApiMetrics(meter))`, реальный `WorkerServerCertHandler` + `WorkerServerCertIssuer` на `FakeEtcdGateway` с главным CA (`TestPki.GenerateCa`), `app.MapWorkerApi()`. Артефакт N2 соблюдён: закрытые поля проверяются по множеству имён JSON-полей ответа (`root = {"type","generated","items"}`, `item = {"instance","generated","updated_unix"}` / `{"instance","generated"}`), литерала закрытого поля CA в исходнике теста нет; дополнительно проверяется отсутствие PEM-материала в тексте ошибок.

- job `bash-c4b945e521f84c71`: `dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release` → `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (`t5-red-build.log`).
- job `bash-e7ea802133134892`: `dotnet test ... -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertRouteTests"` → `Failed: 5, Passed: 0, Skipped: 0, Total: 5`, `EXIT=1` (`t5-red-test.log`). Все 5 тестов упали по причине незарегистрированных маршрутов: `HttpStatusCode.NotFound {value: 404}` / `host.Measurements {empty}`, метрики не пишутся — ожидаемая красная фаза.

Промежуточные проверки сборки до финальной красной: `bash-7fd28f4626ea4f48` (синтаксис object initializer), `bash-ad239a98decf4628` (`using DataCluster.EtcdNode.Core.Docker.Drivers`), `bash-af0c3f6448d0408f` (`using Microsoft.Extensions.Logging`) — логи в `t5-red-build.log`; все ошибки были в самом тестовом файле, не в реализации.

## Шаг 3: минимальная реализация

В `ApiModule.MapWorkerApi` добавлены два маршрута в конце секции `admin-panel` (до `POST /api/etcd/stop`) по сниппетам плана Task 5 Шаг 3:
- `MapPost("/api/admin-panel/workers/{type}/server-cert")` → `handler.GenerateAsync`, `200` / `404` (`WorkerServerCertUnknownTypeException`) / `503` (прочие ошибки), метрика `admin-post-worker-server-cert`.
- `MapGet("/api/admin-panel/workers/{type}/server-cert")` → `handler.GetAsync`, `200` / `404` / `503`, метрика `admin-get-worker-server-cert`.

Обновлён заголовок-комментарий `ApiModule.cs`: перечислены обе операции и обе метки. Маршруты `/api/s3worker/*` не добавлялись (этап 5).

**Точечное уточнение сниппета плана (не ошибка канона):** на параметр `WorkerServerCertHandler handler` в обоих новых маршрутах добавлен `[FromServices]` + `using Microsoft.AspNetCore.Mvc;`. Причина: в первом зелёном прогоне (`bash-0fb64a0330d04660`, `t5-green-test.log`, `Failed: 7, Passed: 5`) все 7 базовых `AdminPanelRouteTests` получили `500` с пустым телом, так как их WAF-хост не регистрирует `WorkerServerCertHandler`, и Minimal API при построении эндпоинтов трактовал незарегистрированный сложный параметр POST-обработчика как `<body>` (`InvalidOperationException: Body was inferred but the method does not allow inferred body parameters`, диагностика `bash-b27e515419144549`, `t5-diag-test.log`). Явный `[FromServices]` устраняет вывод тела и сохраняет DI-семантику; исправление выполнено в рамках файла задачи `ApiModule.cs`, без правки `AdminPanelRouteTests.cs`.

## Шаг 4: зелёная фаза

- job `bash-fede0576de624288` (до `[FromServices]`): `dotnet build src/DataCluster.slnx -c Release` → `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (`t5-green-build.log`).
- job `bash-0fb64a0330d04660` (до `[FromServices]`): `dotnet test ... --filter "FullyQualifiedName~WorkerServerCertRouteTests|FullyQualifiedName~AdminPanelRouteTests"` → `Failed: 7, Passed: 5, Skipped: 0, Total: 12`, `EXIT=1` (`t5-green-test.log`) — 5 новых тестов прошли, 7 базовых упали по причине инференса body (см. Шаг 3).
- job `bash-e143f025f2e04077` (финальная сборка): `dotnet build src/DataCluster.slnx -c Release` → `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (`t5-green-build.log`).
- job `bash-d0a617cc299e412b` (финальные тесты): `dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertRouteTests|FullyQualifiedName~AdminPanelRouteTests"` → `Passed: 12, Failed: 0, Skipped: 0, Total: 12`, `EXIT=0` (`t5-green-test.log`). Итого: 5 новых + 7 базовых `AdminPanelRouteTests`.

## Критерии готовности

- 5 новых и все 7 существующих route-тестов зелёные: `Passed: 12, Failed: 0, Skipped: 0`, `EXIT=0` (`t5-green-test.log`).
- `grep -n 's3worker/settings\|s3worker/heartbeat\|s3worker/server-cert' src/DataCluster.EtcdNode.App/Api/ApiModule.cs` → `EMPTY` (`t5-gates.log`).
- `grep -c 'metrics.Track("admin-post-worker-server-cert"'` = `1`; `grep -c 'metrics.Track("admin-get-worker-server-cert"'` = `1` (`t5-gates.log`).
- Литерала закрытого поля CA в исходнике теста нет (`NONE`, `t5-gates.log`).
- `git diff --check` чист: `GIT_DIFF_CHECK_EXIT=0` (`t5-gates.log`, `t5-final-state.log`).
- Дифф задачи: `ApiModule.cs` — 58 вставок / 2 удаления; новый `WorkerServerCertRouteTests.cs` (`t5-final-state.log`).

## Что осталось непроверенным

- Интеграционные и живые сценарии этапа 4 (настоящий etcd, docker-атрибуция, живой mTLS, `/metrics`-скрейп, CN-авторизация `adminpanel` на грани): не входят в Task 5, покрываются Task 6 и общим гейтом T7 (`DataCluster.E2ePrepare` + интеграционные серии).
- В Kestrel-тестах `EtcdNodeApiAuthMiddleware` не подключался (по образцу `AdminPanelRouteTests`); проверка кодов 401/403 не проводилась.
- Полная юнит-серия всего проекта `DataCluster.EtcdNode.UnitTests` и гейт из трёх серий этапа 4 целиком не запускались в рамках Task 5 (задача T7).

## Полные логи команд из `/tmp/datacluster-stage4-checks/`

Все логи ниже приведены полностью, дословно из файлов, без обрезки.

### `t5-step1-canon.log` (job `bash-0159b8e10f444901`, `EXIT=0`)

```text
=== 07-api.md §2 POST/GET server-cert ===
58:| `POST /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>}]}` | 200, 404, 503 |
59:| `GET /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>?}]}` | 200, 404, 503 |
189:- `POST /api/admin-panel/workers/{type}/server-cert`: ответ
203:- `GET /api/admin-panel/workers/{type}/server-cert`: ответ
=== 08-operability.md §4 metrics ===
123:`admin-get-workers`, `admin-post-worker-server-cert`,
124:`admin-get-worker-server-cert`, `s3worker-settings`,
127:`admin-post-worker-server-cert`, `admin-get-worker-server-cert` и
=== auth middleware admin-panel prefix ===
24:/// Вне бутстрапа секция пути (первый сегмент после /api/: etcd, admin-panel,
25:/// s3worker) определяет требуемый CN (etcdnode, adminpanel, s3worker):
28:/// к обработчику/маршрутизации (s3worker зарезервирован без операций → 404).
109:        // admin-panel или s3worker; иначе/нет сегмента → неизвестный раздел → 404.
118:        // чужой CN на известной секции — 403 (в т.ч. на /api/s3worker/*).
123:            ApiSection.S3Worker => "s3worker",
133:        // 9) Секция и CN совпали — к обработчику/маршрутизации (s3worker без
146:    // Первый сегмент после /api/: "etcd" → Etcd, "admin-panel" → AdminPanel,
147:    // "s3worker" → S3Worker; иначе/нет сегмента → null (неизвестный раздел).
158:        if (segment.Equals("admin-panel", StringComparison.OrdinalIgnoreCase))
160:        if (segment.Equals("s3worker", StringComparison.OrdinalIgnoreCase))
=== ApiModule existing routes count ===
31:        endpoints.MapPut("/api/etcd/config", async (
56:        endpoints.MapGet("/api/etcd/config", (EtcdNodeOptionsProvider provider)
67:        endpoints.MapGet("/api/discovery/nodes", async (
84:        endpoints.MapGet("/api/admin-panel/config", (EtcdNodeOptionsProvider provider) =>
94:        endpoints.MapPut("/api/admin-panel/config", async (
120:        endpoints.MapPost("/api/admin-panel/keys", async (
141:        endpoints.MapGet("/api/admin-panel/cluster/members", async (
156:        endpoints.MapGet("/api/admin-panel/cluster/alarms", async (
172:        endpoints.MapGet("/api/admin-panel/cluster/maintenance", async (
188:        endpoints.MapPost("/api/etcd/stop", (NodeStopProcess stop) =>
198:        endpoints.MapPost("/api/etcd/password", async (
EXIT=0
```

### `t5-red-build.log` (финальная красная сборка, job `bash-c4b945e521f84c71`, `EXIT=0`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:00.64
```

### `t5-red-test.log` (job `bash-e7ea802133134892`, `EXIT=1`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.
[xUnit.net 00:00:00.93]     DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_UnknownType404_AndEtcdError503 [FAIL]
[xUnit.net 00:00:01.09]     DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.PostServerCert_200_ReturnsTypeGeneratedItems_AndTracksMetric [FAIL]
[xUnit.net 00:00:01.10]     DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_EmptyItems_ReturnsGeneratedTrue_AndTracksMetric [FAIL]
[xUnit.net 00:00:01.12]     DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_200_OmitsUpdatedUnixWhenNotGenerated_AndTracksMetric [FAIL]
[xUnit.net 00:00:01.13]     DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.PostServerCert_UnknownType404_AndNotLeader503_TrackMetrics [FAIL]
  Failed DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_UnknownType404_AndEtcdError503 [285 ms]
  Error Message:
   Expected host.Measurements {empty} to contain
{
    Item1 = "admin-get-worker-server-cert",
    Item2 = "404"
}.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Collections.GenericCollectionAssertions`3.Contain(T expected, String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_UnknownType404_AndEtcdError503() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs:line 265
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.PostServerCert_200_ReturnsTypeGeneratedItems_AndTracksMetric [161 ms]
  Error Message:
   Expected response.StatusCode to be HttpStatusCode.OK {value: 200}, but found HttpStatusCode.NotFound {value: 404}.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.EnumAssertions`2.Be(TEnum expected, String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.PostServerCert_200_ReturnsTypeGeneratedItems_AndTracksMetric() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs:line 160
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_EmptyItems_ReturnsGeneratedTrue_AndTracksMetric [11 ms]
  Error Message:
   Expected the enum to be HttpStatusCode.OK {value: 200}, but found HttpStatusCode.NotFound {value: 404}.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.EnumAssertions`2.Be(TEnum expected, String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_EmptyItems_ReturnsGeneratedTrue_AndTracksMetric() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs:line 290
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_200_OmitsUpdatedUnixWhenNotGenerated_AndTracksMetric [10 ms]
  Error Message:
   Expected the enum to be HttpStatusCode.OK {value: 200}, but found HttpStatusCode.NotFound {value: 404}.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.EnumAssertions`2.Be(TEnum expected, String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.GetServerCert_200_OmitsUpdatedUnixWhenNotGenerated_AndTracksMetric() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs:line 238
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.PostServerCert_UnknownType404_AndNotLeader503_TrackMetrics [12 ms]
  Error Message:
   Expected host.Measurements {empty} to contain
{
    Item1 = "admin-post-worker-server-cert",
    Item2 = "404"
}.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Collections.GenericCollectionAssertions`3.Contain(T expected, String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.PostServerCert_UnknownType404_AndNotLeader503_TrackMetrics() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs:line 189
--- End of stack trace from previous location ---

Failed!  - Failed:     5, Passed:     0, Skipped:     0, Total:     5, Duration: 502 ms - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```

### `t5-diag-test.log` (диагностика 500 в базовых AdminPanelRouteTests, job `bash-b27e515419144549`, `EXIT=1`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.
[xUnit.net 00:00:01.00]     DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.Diag_AdminPanelHostWithoutHandler [FAIL]
  Failed DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.Diag_AdminPanelHostWithoutHandler [247 ms]
  Error Message:
   System.Exception : DIAG EX InvalidOperationException: Body was inferred but the method does not allow inferred body parameters.
Below is the list of parameters that we found:

Parameter           | Source                        
---------------------------------------------------------------------------------
type                | Route (Inferred)
handler             | Body (Inferred)


Did you mean to register the "Body (Inferred)" parameter(s) as a Service or apply the [FromServices] or [FromBody] attribute?

 / 
---- System.InvalidOperationException : Body was inferred but the method does not allow inferred body parameters.
Below is the list of parameters that we found:

Parameter           | Source                        
---------------------------------------------------------------------------------
type                | Route (Inferred)
handler             | Body (Inferred)


Did you mean to register the "Body (Inferred)" parameter(s) as a Service or apply the [FromServices] or [FromBody] attribute?


  Stack Trace:
     at DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.Diag_AdminPanelHostWithoutHandler() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs:line 329
--- End of stack trace from previous location ---
----- Inner Stack Trace -----
   at Microsoft.AspNetCore.Http.RequestDelegateFactory.CreateArguments(ParameterInfo[] parameters, RequestDelegateFactoryContext factoryContext)
   at Microsoft.AspNetCore.Http.RequestDelegateFactory.CreateArgumentsAndInferMetadata(MethodInfo methodInfo, RequestDelegateFactoryContext factoryContext)
   at Microsoft.AspNetCore.Http.RequestDelegateFactory.InferMetadata(MethodInfo methodInfo, RequestDelegateFactoryOptions options)
   at Microsoft.AspNetCore.Routing.RouteEndpointDataSource.CreateRouteEndpointBuilder(RouteEntry entry, RoutePattern groupPrefix, IReadOnlyList`1 groupConventions, IReadOnlyList`1 groupFinallyConventions)
   at Microsoft.AspNetCore.Routing.RouteEndpointDataSource.get_Endpoints()
   at Microsoft.AspNetCore.Routing.CompositeEndpointDataSource.CreateEndpointsUnsynchronized()
   at Microsoft.AspNetCore.Routing.CompositeEndpointDataSource.EnsureEndpointsInitialized()
   at Microsoft.AspNetCore.Routing.CompositeEndpointDataSource.get_Endpoints()
   at DataCluster.EtcdNode.UnitTests.App.WorkerServerCertRouteTests.Diag_AdminPanelHostWithoutHandler() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs:line 324

Failed!  - Failed:     1, Passed:     0, Skipped:     0, Total:     1, Duration: 261 ms - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```

### `t5-green-build.log` (финальная сборка, job `bash-e143f025f2e04077`, `EXIT=0`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:01.72
```

### `t5-green-test.log` (финальные тесты, job `bash-d0a617cc299e412b`, `EXIT=0`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:    12, Skipped:     0, Total:    12, Duration: 556 ms - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```

### `t5-gates.log` (job `bash-68b64aaafb0a415f`, `EXIT=0`)

```text
=== grep s3worker routes in ApiModule.cs ===
EMPTY
=== metric track counts ===
admin-post-worker-server-cert: 1
admin-get-worker-server-cert: 1
=== private key literal in route test ===
NONE
=== git diff --check ===
GIT_DIFF_CHECK_EXIT=0
```

### `t5-final-state.log` (job `bash-5f82a5422d924470`, `EXIT=0`)

```text
=== git status --short ===
 M arch/etcdnode/00-etcd-contract.md
 M arch/etcdnode/07-api.md
 M arch/etcdnode/08-operability.md
 M arch/etcdnode/09-api-sections.md
 M arch/etcdnode/11-workers.md
 M arch/etcdnode/12-worker-coordination.md
 M arch/etcdnode/processes/enums.md
 M arch/etcdnode/processes/f-api-tls.md
 M arch/etcdnode/processes/k-worker-server-cert.md
 M src/DataCluster.EtcdNode.App/Api/ApiModule.cs
 M src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs
 M src/DataCluster.EtcdNode.App/Program.cs
 M src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs
 M src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs
?? docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/
?? src/DataCluster.EtcdNode.App/Api/Operations/WorkerServerCertHandler.cs
?? src/DataCluster.EtcdNode.Core/Docker/WorkerContainerLister.cs
?? src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs
=== git diff --stat (ApiModule.cs) ===
 src/DataCluster.EtcdNode.App/Api/ApiModule.cs | 60 ++++++++++++++++++++++++++-
 1 file changed, 58 insertions(+), 2 deletions(-)
=== git diff --check ===
GIT_DIFF_CHECK_EXIT=0
```

### `t5-final-check.log` (job `bash-dbc342dca5b9438e`, `EXIT=0`)

```text
=== facts in route test ===
5
=== diag leftover ===
NONE
=== git diff --check ===
GIT_DIFF_CHECK_EXIT=0
```
