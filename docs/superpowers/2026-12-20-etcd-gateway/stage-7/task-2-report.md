# Этап 7 — Задача 2 (инжект клиентского серта/CA и настроек панели в env сервиса): отчёт исполнителя

- **Дата:** 2026-12-24
- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **Задание:** только «Задача 2» из `stage-7/plan.md` (новый `ServiceClientEnv.cs` — имена env и `ServiceClientEnvReader`; чтение через `IEtcdGateway` в `ManagedServiceProcess`; `ServiceDecision` с `injectedEnv`; DI в `Program.cs`; `FakeEtcdGateway` `GetError`/`GetCalls`; +14 фактов `ManagedServiceProcessTests` и +5 `ServiceDecisionTests`); коммит не делается.
- **Логи команд:** `/tmp/datacluster-stage7-task2/` (полные выводы и коды возврата).

## Чек-лист

- [x] Прочитаны правила и план (`AGENTS.base.md`, `AGENTS.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`, `stage-7/plan.md`, задача 2; канон `arch/etcdnode/processes/e-services.md` §3–§5).
- [x] Каркас отчёта создан до правок.
- [x] Красная фаза: добавлены 5 фактов `ServiceDecisionTests` и 14 фактов `ManagedServiceProcessTests` (обновлён конструктор/`NewProcess`, `FakeServiceDocker.ImageId`), сборка Release отдельной командой — ошибки компиляции CS1501/CS1729/CS1061/CS0117/CS0103 и `EXIT=1` (см. раздел).
- [x] Реализация: `ServiceClientEnv.cs` (новый), `ManagedServiceProcess.cs`, `ServiceDecision.cs`, `Program.cs`, `FakeEtcdGateway.cs`.
- [x] Зелёная фаза: Release-сборка `src/DataCluster.slnx` — 0 ошибок / 0 предупреждений; фильтр `ManagedServiceProcessTests` 26/0/0; фильтр `ServiceDecisionTests` 15/0/0; полный `EtcdNode.UnitTests` 511/0/0; `ApiTlsProcessTests` 11, `DiscoveryHandlerTests` 5, `PasswordHandlerTests` 12 — без изменений.
- [x] Grep-проверки плана, `git diff --check`, границы диффа; итог и непроверенное зафиксированы.

## Исходное состояние

Лог: `/tmp/datacluster-stage7-task2/initial-state.log` (EXIT=0).

- HEAD: `c3a2e5a` — «Этап 7, задача 1: код-ревью — принимается, N1–N2 закрыты, открытых пунктов 0» (задача 1 этапа 7 принята и закоммичена).
- Ветка: `feat-etcd-gateway`; `git status --short` до правок: только чужой untracked `src/.idea/` и созданный каркас этого отчёта.
- `dotnet` 11.0.100 (`/usr/local/share/dotnet/dotnet`).
- Команды сборки/тестов — с env-префиксом при самой команде: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/task2/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/task2/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/task2/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`; сборка и тесты — отдельными командами, тесты — только `--no-build` после сборки; все команды — в фоне, полный вывод в лог с `EXIT=$?`.

## Красная фаза

Тесты добавлены до правок производства: 5 новых фактов в `ServiceDecisionTests.cs` (4-й аргумент `Decide` — `injectedEnv`), 14 новых фактов в `ManagedServiceProcessTests.cs` (конструктор с `IEtcdGateway`/`endpoints`, helper `ValidApiTls`, `using DataCluster.EtcdNode.Core.Tls`/`DataCluster.EtcdNode.IntegrationTests.Api`/`DataCluster.Shared.Etcd.Client`), обновлены 3 прямых вызова конструктора и `NewProcess`, `FakeServiceDocker.CreateContainerAsync` — `ImageId: "sha256:image-id"`.

- Сборка (фон, лог `/tmp/datacluster-stage7-task2/red-build-unit.log`): `dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release` — `Ошибок: 15`, `Предупреждений: 0`, `EXIT=1`.
- Ошибки ожидаемые: `CS1501` — `Decide` не принимает 4 аргумента (4 места в `ServiceDecisionTests.cs`); `CS1729` — `ManagedServiceProcess` не содержит конструктор с 7 аргументами (3 прямых вызова + `NewProcess`, 4 места); `CS1061`/`CS0117` — `FakeEtcdGateway` без `GetCalls`/`GetError`; `CS0103` — `ServiceClientEnv` не существует (3 ассерта констант).
- Сборка красной фазы падает на компиляции новых тестов — это и есть подтверждение красной фазы по плану (summary тестов при ошибке сборки отсутствует); `dotnet test --no-build` в красной фазе не запускался, т.к. свежий бинарник не собрался.

## Правки по файлам

1. `src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` — создан по плану: `ServiceClientEnv` (константы `AdminPanelName`, `AdminPanelPasswordHash`, `AdminPanelTlsCert`, `AdminPanelTlsKey`; `Prefix`, `ClientCert`, `ClientKey`, `ClientCa`) и `internal sealed class ServiceClientEnvReader` (чтение TLS-тройки для `api-client=true` через `/workers/api_tls/clients/<name>` и `/workers/api_tls/etcdnode`, независимое чтение трёх настроек `adminpanel`, валидация PEM-пары/CA, warning-лог без значений при отсутствии/битом материале/ошибке gateway, без исключений кроме отмены).
2. `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` — `using DataCluster.Shared.Etcd.Client;`; конструктор получил `IEtcdGateway etcd`, `string[] endpoints` перед `logger`, поле `_clientEnv = new(etcd, endpoints, logger)`; в `ProcessServiceAsync` после получения `imageId` перед `ServiceDecision.Decide` — `var injectedEnv = await _clientEnv.ReadAsync(declaration, ct);` и `Decide(..., injectedEnv)`; ветки `CreateStart`/`Replace` передают `Spec(declaration, networkName, injectedEnv)`; `Spec` сливает `declaration.Env` и `injectedEnv` (инжект перекрывает одноимённые ключи), `RestartPolicy: "unless-stopped"` сохранён.
3. `src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs` — `Decide` получил необязательный `IReadOnlyDictionary<string, string>? injectedEnv = null`; цикл по `declaration.Env` пропускает ключи, присутствующие в `injected`; добавлен цикл по `injected` с причиной `injected-env`; порядок причин `image-id`, `ports`, `env`, `injected-env`.
4. `src/DataCluster.EtcdNode.App/Program.cs` — в регистрацию `ManagedServiceProcess` перед `logger` добавлены `sp.GetRequiredService<IEtcdGateway>()` и `localEndpoints`.
5. `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` — после `RangeError` добавлены `GetError`/`GetCalls`; `GetAsync` инкрементит `GetCalls` и при `GetError` возвращает `Result<Kv?>.Failed(error)`.

Не менялись: `ApiTlsProcess.cs`, `ServiceCatalog.cs`, `Options.cs`, `EtcdNodeDriver.cs`, `Api/**`, `Shared.*`, `StartupPanel.*`, `AdminPanel.*`, `deploy/**`, `docker/**`, `ApiTlsProcessTests.cs`, `DiscoveryHandlerTests.cs`.

## Зелёная фаза

### Release-сборка (отдельная команда)

Команда (фон, полный лог `/tmp/datacluster-stage7-task2/green-build-release.log`):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/task2/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/task2/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/task2/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage7-task2/green-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-task2/green-build-release.log
```

Факты из лога: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

### Тесты (отдельные команды, `--no-build` после сборки)

Первый прогон фильтров после Release-сборки (лог `/tmp/datacluster-stage7-task2/green-managed-service-process-filter.log`, `green-service-decision-filter.log`):

- `ManagedServiceProcessTests` — `Failed: 1, Passed: 25, Skipped: 0, Total: 26`, `EXIT=1`: `NextTick_ClientCertAppears_ReplacesContainerToInject` — `Expected docker.Removed to contain a single item, but the collection is empty` (строка 483).
- `ServiceDecisionTests` — `Passed: 15, Failed: 0, Skipped: 0, Total: 15`, `EXIT=0`.

**Разбор падения:** дефект тестовой фикстуры, не производства. В `FakeServiceDocker.InspectContainerAsync` `InspectError` проверяется раньше `Containers`; в новом факте 8 был выставлен `InspectError = NotFound()`, который не сбрасывался, поэтому второй тик снова видел `ABSENT` и делал `CreateStart` вместо `Replace` (`Removed` пуст). Исправлено в тесте: `var docker = new FakeServiceDocker();` без `InspectError` — отсутствие контейнера в `Containers` и так даёт 404, а после create/start второй тик инспектирует созданный контейнер. Производственный код не менялся.

Повторная Release-сборка после исправления фикстуры (фон, полный лог `/tmp/datacluster-stage7-task2/green-build-release-after-fixture-fix.log`): `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

Финальные тесты (каждая — отдельная фоновая команда с env-префиксом при самой команде, `--no-build` после свежей Release-сборки, полный вывод в свой лог с `EXIT=$?`):

| # | Команда (`dotnet test ...`) | Лог | Результат | EXIT |
|---|---|---|---|---|
| 1 | `src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~ManagedServiceProcessTests"` | `final-managed-service-process-filter.log` | `Passed! - Failed: 0, Passed: 26, Skipped: 0, Total: 26` | 0 |
| 2 | `... --filter "FullyQualifiedName~ServiceDecisionTests"` | `final-service-decision-filter.log` | `Passed! - Failed: 0, Passed: 15, Skipped: 0, Total: 15` | 0 |
| 3 | `... -c Release --no-build` (полный) | `final-etcdnode-unit-full.log` | `Passed! - Failed: 0, Passed: 511, Skipped: 0, Total: 511` | 0 |
| 4 | `... --filter "FullyQualifiedName~ApiTlsProcessTests"` | `final-api-tls-process-filter.log` | `Passed! - Failed: 0, Passed: 11, Skipped: 0, Total: 11` | 0 |
| 5 | `... --filter "FullyQualifiedName~DiscoveryHandlerTests"` | `final-discovery-handler-filter.log` | `Passed! - Failed: 0, Passed: 5, Skipped: 0, Total: 5` | 0 |
| 6 | `... --filter "FullyQualifiedName~PasswordHandlerTests"` | `final-password-handler-filter.log` | `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12` | 0 |

Скипов нет (`Skipped: 0` во всех логах), `[FAIL]` в финальных логах нет. Юнит-серии docker-контейнеров/сетей/томов не поднимают — зачистка не требовалась.

## Проверки и границы диффа

Все проверки — фоном, полные логи в `/tmp/datacluster-stage7-task2/`:

- `verify-greps.log` (EXIT=0):
  - `grep -n '_API__TLS__CLIENT_' src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` — 3 совпадения: строки 24, 27, 30 (`ClientCert`, `ClientKey`, `ClientCa`; литералов `ADMINPANEL_API__TLS*` в файле нет — имена строятся через `Prefix`).
  - `grep -n 'ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY' src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` — 3 константы: строки 16–18.
  - `grep -n 'injected-env' src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs` — 1 совпадение: строка 58.
  - `grep -n 'new ManagedServiceProcess' -A 10 src/DataCluster.EtcdNode.App/Program.cs` — строки 264–271: есть `sp.GetRequiredService<IEtcdGateway>()` (269) и `localEndpoints` (270).
  - `grep -n 'RestartPolicy: "unless-stopped"' src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` — 1 совпадение: строка 175 (управляемые сервисы сохраняют политику).
  - Точные имена `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` проверены юнит-ассертами факта 9 (`AdminPanelService_InjectsSettingsAndTlsEnv`) — тест зелёный.
- `verify-diff-check.log` (EXIT=0): `git diff --check` — вывод пуст, `diff_check_exit=0`; `git status --short` — 6 изменённых отслеживаемых файлов + новый `ServiceClientEnv.cs` + этот отчёт + чужой untracked `src/.idea/` (не трогался); `git diff --stat` — `6 files changed, 566 insertions(+), 11 deletions(-)`.
- `verify-diff-full.patch.log` — полный `git diff` отслеживаемых файлов; `verify-prod-diff.log` — diff `Program.cs`, `ManagedServiceProcess.cs`, `ServiceDecision.cs`, `FakeEtcdGateway.cs` (по плану).
- Границы диффа: изменены только файлы из списка задачи 2 плана — `src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` (новый), `ManagedServiceProcess.cs`, `ServiceDecision.cs`, `src/DataCluster.EtcdNode.App/Program.cs`, `FakeEtcdGateway.cs`, `ManagedServiceProcessTests.cs`, `ServiceDecisionTests.cs`, плюс этот отчёт. Не менялись: `ApiTlsProcess.cs`, `ServiceCatalog.cs`, `Options.cs`, `EtcdNodeDriver.cs`, `Api/**`, `Shared.*`, `StartupPanel.*`, `AdminPanel.*`, `deploy/**`, `docker/**`, `ApiTlsProcessTests.cs`, `DiscoveryHandlerTests.cs`.

## Итог и непроверенное

**Итог задачи 2:** выполнена целиком по плану — красная фаза (сборка новых тестов падала с ожидаемыми ошибками компиляции CS1501/CS1729/CS1061/CS0117/CS0103), реализация (`ServiceClientEnv.cs`, `ManagedServiceProcess.cs`, `ServiceDecision.cs`, `Program.cs`, `FakeEtcdGateway.cs`), зелёная фаза: Release-сборка `src/DataCluster.slnx` — 0 ошибок / 0 предупреждений; `ManagedServiceProcessTests` — 26 passed / 0 failed / 0 skipped; `ServiceDecisionTests` — 15 passed / 0 failed / 0 skipped; полный `EtcdNode.UnitTests` — 511 passed / 0 failed / 0 skipped; `ApiTlsProcessTests` 11, `DiscoveryHandlerTests` 5, `PasswordHandlerTests` 12 — без изменений. Коммит не делался (по указанию лида).

**Примечание по красной фазе:** в плане ожидались `CS1501` и `CS7036`; фактически `CS1501` (4 аргумента `Decide`) и `CS1729` (конструктор `ManagedServiceProcess` с 7 аргументами не найден) — эквивалентная причина, т.к. существующие вызовы конструктора в тестах обновлены на 7 аргументов по плану. `dotnet test --no-build` в красной фазе не запускался: свежий бинарник с новыми тестами не собрался (по плану summary тестов при ошибке сборки может отсутствовать).

**Примечание по первому зелёному прогону:** один новый факт (`NextTick_ClientCertAppears_ReplacesContainerToInject`) упал из-за тестовой фикстуры (`InspectError = NotFound()` в `FakeServiceDocker` перекрывает `Containers` и на втором тике); исправлен тест (без изменения производства), после повторной Release-сборки все серии зелёные.

**Непроверенное (в рамках задачи 2 не запускалось):**
- Интеграционные серии EtcdNode (живые тесты `ManagedServicesLiveTests` и др.), `DataCluster.E2ePrepare`, остальные юнит-серии (`StartupPanel`, `AdminPanel`, `Shared.*`) — не входят в задачу 2 по плану, это задачи 3–4.
- Поведение с реальным etcd/docker-транспортом (живой инжект env в контейнер) — проверяется в задаче 3; здесь только юнит-уровень с фейками.
- Счётчик `EtcdNode.UnitTests` 511 совпал с планом (база 492 + 14 + 5).
