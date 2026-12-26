# Task 4 (трек C1): обработчик `POST/GET .../server-cert` и DI-регистрация — отчёт

Дата: 2026-12-26
Worktree: `.worktrees/feat-s3worker-stage-4`, HEAD базы: `e8f91bf`

## Чек-лист шагов

- [x] Шаг 1: канон до кода (`07-api.md` §2, `09-api-sections.md` §2, `processes/k-worker-server-cert.md` §1–§3) — проверка готовности
- [x] Шаг 2: TDD красная фаза — 6 тестов, сборка и тесты отдельными командами
- [x] Шаг 3: минимальная реализация `WorkerServerCertHandler.cs` + DI в `Program.cs`
- [x] Шаг 4: зелёная фаза — сборка и тесты отдельными командами, `Passed: 6, Failed: 0, Skipped: 0`
- [x] Критерии готовности и `git diff --check`

## Шаг 1: канон до кода

Канон уже приведён Task 1 к по-контейнерному контракту (проверено чтением файлов в worktree, HEAD `e8f91bf` + незакоммиченная правка канона Task 1):

- `arch/etcdnode/07-api.md:189–210`: `POST/GET /api/admin-panel/workers/{type}/server-cert` с `{"type","generated","items":[...]}`; 404 — неизвестный тип, 503 — нет `client_ca_key_pem`, нет docker-факта, не-лидер, ошибка etcd; POST выполняет только лидер под `/etcd/leader`; `generated` сверху в GET = все ли контейнеры обеспечены (`true` при пустом `items`).
- `arch/etcdnode/processes/k-worker-server-cert.md:1–68`: вход — главный CA + перечень `(instance, dnsName)` по docker-факту, выход — только `/workers/api_tls/servers/<type>/<instance>`; перебор всех атрибутированных контейнеров, `items` сортируются по `instance` (`Ordinal`); панели — только `type`, `generated`, `items` без закрытого ключа.
- `arch/etcdnode/09-api-sections.md` §2 — секция `admin-panel` за CN `adminpanel` (правка middleware не требуется).
- Задачи по канону нет; ошибки/недостатка канона не обнаружено.

## Шаг 2: TDD красная фаза

Создан `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs` с 6 тестами строго по плану Task 4 Шаг 2:

1. `GenerateAsync_UnknownType_ReturnsUnknownTypeException` — `"unknown"` → `Failed(WorkerServerCertUnknownTypeException)`, `issuer` не вызывался (`gateway.GetCalls == 0`, `containerCalls == 0`).
2. `GenerateAsync_NonLeader_ReturnsNotLeaderException` — `isLeader=false` → `Failed(WorkerServerCertNotLeaderException)`, `issuer` не вызывался.
3. `GenerateAsync_Leader_DelegatesToIssuer_AndReturnsItemsOnly` — реальный `WorkerServerCertIssuer` на `FakeEtcdGateway` + `TestPki.GenerateCa` + фиксированном `TimeProvider`; для `inst-a` серта нет (выпуск, `updated_unix = NowUnix`), для `inst-b` засеян валидный серт с `updated_unix = 100`; проверка `Type`, `Generated`, порядка `Items`, точных множеств полей JSON ответа `{"type","generated","items"}` и элемента `{"instance","generated","updated_unix"}` без литерала закрытого поля в исходнике теста.
4. `GetAsync_NotGeneratedItem_OmitsUpdatedUnix` — отсутствие серта → `Generated=false`, `items[0].generated=false`, JSON элемента ровно `{"generated","instance"}` (без `updated_unix`).
5. `GetAsync_UnknownTypeAndEtcdError` — неизвестный тип → `UnknownTypeException`, `issuer` не вызывался; `FakeEtcdGateway.GetError = InvalidOperationException("etcd unavailable")` → `Failed` с тем же исключением без подмены.
6. `GetAsync_EmptyItems_ReturnsGeneratedTrue` — пустой список контейнеров → `Generated=true`, `Items` пуст.

Команды (сборка и тесты отдельными командами, единый env-префикс из плана §T7, логи в `/tmp/datacluster-stage4-checks/`):
- job `bash-405eed6ab4b648d8`: `dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release` → `Предупреждений: 0, Ошибок: 1`, `EXIT=1` (`t4-red-build.log`): `error CS0246: Не удалось найти тип или имя пространства имен "WorkerServerCertHandler"` — ожидаемая красная фаза по плану. Команда `dotnet test ... --no-build` в красной фазе не запускалась: по плану Task 4 Шаг 2 она запускается после успешной сборки (при `CS0246` тестовая сборка не создана).

## Шаг 3: минимальная реализация

Создан `src/DataCluster.EtcdNode.App/Api/Operations/WorkerServerCertHandler.cs` строго по интерфейсу плана:

- `WorkerServerCertUnknownTypeException`, `WorkerServerCertNotLeaderException`, `WorkerServerCertItemResponse`, `WorkerServerCertResponse` (JSON-имена `type`/`generated`/`items`, `instance`/`generated`/`updated_unix`, `WhenWritingNull`).
- `WorkerServerCertHandler(WorkerServerCertIssuer issuer, Func<bool> isLeader, IReadOnlyCollection<string> registeredTypes)` с `GenerateAsync` и `GetAsync`: `registeredTypes.Contains(type, StringComparer.Ordinal)` → `Failed(UnknownTypeException)`; в `GenerateAsync` `!isLeader()` → `Failed(NotLeaderException)`; делегирование `issuer.GenerateAsync`/`GetStateAsync`; маппинг `Items` 1-в-1 без подмены `Batch.Generated` (включая пустой список). Ошибки `Result` пробрасываются без подмены.

В `src/DataCluster.EtcdNode.App/Program.cs` добавлены только `using DataCluster.EtcdNode.Core.Docker;` и точный DI-сниппет из плана Task 4 Шаг 3 после регистрации `IManagedServiceDocker`: `WorkerContainerLister` (с `provider.Current.Docker` / `docker.Hosts.First()` / `docker.Network`), `WorkerServerCertIssuer` и `WorkerServerCertHandler` (`() => sp.GetRequiredService<ClaimStore>().IsLeader`, `["etcdnode", "s3worker"]`). Прочие строки `Program.cs` не менялись.

## Шаг 4: зелёная фаза

Команды запускались отдельно, с единым env-префиксом из плана §T7 (без `export`), логи — в `/tmp/datacluster-stage4-checks/`:
- job `bash-3369d26c39bc4094` (`t4-green-build-blocked.log`, сохранённая копия первой попытки): первая сборка решения дала `EXIT=1` на **чужом** файле параллельного трека C2 `WorkerServerCertRouteTests.cs(298,41): error CS0246: IContainerSelfStop` (наши `WorkerServerCertHandler.cs`, `Program.cs` и `WorkerServerCertHandlerTests.cs` ошибок не дали); файл трека C2 не трогался, об ошибке сообщено исполнителю C2, который её исправил.
- job `bash-6112ac84f5bc4ca5`: `<env-префикс> dotnet build src/DataCluster.slnx -c Release` → `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (`t4-green-build.log`).
- job `bash-05e28834b8424ed1`: `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertHandlerTests"` → `Passed: 6, Failed: 0, Skipped: 0, Total: 6`, `EXIT=0` (`t4-green-test.log`).

## Критерии готовности

- 6 тестов `WorkerServerCertHandlerTests` зелёные (`Passed: 6, Failed: 0, Skipped: 0`), сборка решения `Предупреждений: 0, Ошибок: 0`.
- `Program.cs` содержит ровно три регистрации задачи (`WorkerContainerLister`, `WorkerServerCertIssuer`, `WorkerServerCertHandler`) и `using DataCluster.EtcdNode.Core.Docker;` (27 добавленных строк, без правок остального файла).
- `grep -nE 'client_ca_key_pem|key_pem|cert_pem'` по `WorkerServerCertHandler.cs` и `WorkerServerCertHandlerTests.cs` → `NONE`: ни в ответе, ни в исходнике теста нет закрытых полей и их литералов; `registeredTypes = ["etcdnode","s3worker"]` (`Ordinal`), 404 при неизвестном типе, `GenerateAsync` требует `isLeader()` (503 без клейма через `NotLeaderException`), `GetAsync` без проверки лидера, `Batch.Generated` берётся от issuer (`true` при пустом `items` в GET).
- `git diff --check` чист (`GIT_DIFF_CHECK_EXIT=0`), job `bash-347c3eff5b6f489b` (`t4-gates.log`).
- Обмен интерфейсом с треком C2: точные публичные типы/сигнатура переданы исполнителю `stage4-t5-routes`; класс `WorkerServerCertHandler` и методы не `virtual`, `WorkerServerCertIssuer` `sealed`.

## Что осталось непроверенным

- Полный гейт EtcdNode из трёх серий (все юнит-проекты, `DataCluster.E2ePrepare`, интеграционные серии) в рамках Task 4 не запускался — проводится на уровне этапа (T7).
- Живое разрешение DI-графа `Program.cs` при старте агента и реальные HTTP-маршруты `POST/GET /api/admin-panel/workers/{type}/server-cert` не проверялись: маршруты и метрики — Task 5, интеграции с etcd/docker — Task 6.
- Ревью кода задачи не запускалось (проводится лидом этапа после приёмки задачи).

## Полные логи команд из `/tmp/datacluster-stage4-checks/`

Все логи ниже приведены полностью, дословно из файлов, без обрезки.

### `t4-pre-state.log` (job `bash-78ca71943ed8460b`)

```text
=== git status ===
 M arch/etcdnode/00-etcd-contract.md
 M arch/etcdnode/07-api.md
 M arch/etcdnode/08-operability.md
 M arch/etcdnode/09-api-sections.md
 M arch/etcdnode/11-workers.md
 M arch/etcdnode/12-worker-coordination.md
 M arch/etcdnode/processes/enums.md
 M arch/etcdnode/processes/f-api-tls.md
 M arch/etcdnode/processes/k-worker-server-cert.md
 M src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs
 M src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs
 M src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs
?? docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/
?? src/DataCluster.EtcdNode.Core/Docker/WorkerContainerLister.cs
?? src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs
=== git log -1 ===
e8f91bf Спека: маршрутизацию выпуска серта к лидеру etcd выполняет агент EtcdNode, не воркер
=== existing handler/test files ===
ls: src/DataCluster.EtcdNode.App/Api/Operations/WorkerServerCertHandler.cs: No such file or directory
ls: src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs: No such file or directory
```

### `t4-red-build.log` (job `bash-405eed6ab4b648d8`, `EXIT=1`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs(50,20): error CS0246: Не удалось найти тип или имя пространства имен "WorkerServerCertHandler" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]

Ошибка сборки.

/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs(50,20): error CS0246: Не удалось найти тип или имя пространства имен "WorkerServerCertHandler" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
    Предупреждений: 0
    Ошибок: 1

Прошло времени 00:00:00.62
```

### `t4-gates.log` (job `bash-347c3eff5b6f489b`, `EXIT=0`)

```text
=== grep private-key literals in handler & tests ===
NONE
=== Program.cs DI registrations ===
9:using DataCluster.EtcdNode.Core.Docker;
269:    return new WorkerContainerLister(
272:        loggerFactory.CreateLogger<WorkerContainerLister>());
274:builder.Services.AddSingleton(sp => new WorkerServerCertIssuer(
276:    sp.GetRequiredService<WorkerContainerLister>().ListByTypeAsync,
278:    sp.GetRequiredService<ILoggerFactory>().CreateLogger<WorkerServerCertIssuer>()));
279:builder.Services.AddSingleton(sp => new WorkerServerCertHandler(
280:    sp.GetRequiredService<WorkerServerCertIssuer>(),
=== git diff --check ===
GIT_DIFF_CHECK_EXIT=0
=== git diff --stat (Program.cs) ===
 src/DataCluster.EtcdNode.App/Program.cs | 27 +++++++++++++++++++++++++++
 1 file changed, 27 insertions(+)
=== git status --short (our files) ===
 M src/DataCluster.EtcdNode.App/Program.cs
?? src/DataCluster.EtcdNode.App/Api/Operations/WorkerServerCertHandler.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs
```

### `t4-green-build-blocked.log` (job `bash-3369d26c39bc4094`, `EXIT=1`, первая попытка; ошибка в файле трека C2)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs(298,41): error CS0246: Не удалось найти тип или имя пространства имен "IContainerSelfStop" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll

Ошибка сборки.

/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs(298,41): error CS0246: Не удалось найти тип или имя пространства имен "IContainerSelfStop" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
    Предупреждений: 0
    Ошибок: 1

Прошло времени 00:00:01.53
```

### `t4-green-build.log` (job `bash-6112ac84f5bc4ca5`, `EXIT=0`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:01.21
```

### `t4-green-test.log` (job `bash-05e28834b8424ed1`, `EXIT=0`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:     6, Skipped:     0, Total:     6, Duration: 559 ms - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```
