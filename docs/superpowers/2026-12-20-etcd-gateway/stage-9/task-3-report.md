# Задача 3 этапа 9 — отчёт исполнителя

- Ветка: feat-etcd-gateway
- Worktree: /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway
- Задача: бутстрап-клиент, 13-й шаг etcd-password, публикация loopback в оркестраторе, compose и тесты (после задачи 2)
- Статус: выполнено (зелёная фаза; тяжёлые прогоны — задача 4)

## Чек-лист

- [x] Прочитаны обязательные правила и план (Задача 3, §1–§3, §6)
- [x] Каркас отчёта создан
- [x] Изучены существующие файлы-образцы и Modify-файлы
- [x] Красная фаза TDD зафиксирована (лог, EXIT, причины падений)
- [x] Реализация по плану выполнена
- [x] Зелёная фаза TDD зафиксирована (лог, EXIT, счётчики)
- [x] Shared.Docker проверен (85 без изменений)
- [x] Отчёт дополнен фактическими результатами

## 1. Прочитанные правила и план

Прочитаны: `/Users/demakaev/ZCodeProject/AGENTS.base.md` (полностью), `TASKS.md` (§5–§7), `TESTS.md` (полностью), `REVIEW.md` (полностью), `AGENTS.md` worktree (полностью), `docs/superpowers/2026-12-20-etcd-gateway/stage-9/plan.md` (§1–§3, Задача 3 строки 758–1239, §6). Загружены скиллы: test-driven-development, verification-before-completion, executing-plans.

## 2. Исходное состояние worktree

- pwd: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- `git log -3 --oneline`: `6bed7af Этап 9, задача 2: StartupPanel — внутренний клиент CN etcdnode, env seed с временным CA, публикация seed только на loopback`, `c9ec4b8`, `e1ed635`.
- `git status --short`: только `?? docs/.../stage-9/task-3-report.md` (этот отчёт) и чужой `?? src/.idea/`.
- `git diff --stat` пуст. Задача 2 в коде уже есть: `TlsGenerator.WithInternalClient`, `SeedSpecBuilder.BuildEnv(parameters, tls, bootstrap)`, `PortMap` с `HostIp`, `BuildSpec` с loopback-публикацией.
- Каркас отчёта создан первым действием до чтения правил/плана и любых команд.
- Артефакты: `/tmp/datacluster-stage9-checks/`, лог предпроверки `/tmp/datacluster-stage9-checks/task3-precheck.log`.

## 3. Красная фаза TDD

Сначала написаны/обновлены тесты (до реализации):
- созданы `FakeBootstrapPasswordClient.cs`, `EtcdBootstrapClientTests.cs` (6 Fact + 1 Theory × 3 InlineData = 9 кейсов);
- `StepIdsTests`: `All_MatchesThirteenStepCanon` (13 id, `EtcdPassword`, заголовок «Передача пароля etcd»);
- `StartupOrchestratorTests`: `BuildWithApi`, happy path на 13 шагов и проверку вызова API/портов/секретов, 7 новых кейсов `EtcdPassword_*` (Theory 400/409 = 2, 5 Fact);
- `PanelReadyTests`: фабрика фейкового клиента, захват bootstrap в `CreateHook`, `ClearBootstrap` после ошибки;
- `BootstrapTlsTests`: `Create`-helper с `FakeBootstrapPasswordClient`, проверки очистки bootstrap и 1 новый тест `RunFailureAfterTlsSettings_ClearsBootstrap`.

Команда красной фазы (фон, полный вывод в файл):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release > /tmp/datacluster-stage9-checks/task3-red.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/task3-red.log
```
Фактический итог из `/tmp/datacluster-stage9-checks/task3-red.log`: `EXIT=1`, сборка тестового проекта падает (8 ошибок компиляции) на отсутствии реализации:
- `CS0234` для `using DataCluster.StartupPanel.Core.Bootstrap` в `BootstrapTlsTests.cs`, `EtcdBootstrapClientTests.cs`, `FakeBootstrapPasswordClient.cs`, `PanelReadyTests.cs`, `StartupOrchestratorTests.cs`;
- `CS0246` для `IBootstrapPasswordClient`, `BootstrapPasswordResult` в `FakeBootstrapPasswordClient.cs`.
Причина: до реализации отсутствуют типы/namespace бутстрап-клиента (`IBootstrapPasswordClient.cs`, `EtcdBootstrapClient.cs`) и члены, добавляемые задачей (`StepIds.EtcdPassword`, пятый параметр `StartupOrchestrator`, новые члены `FakeStartupDocker`); по плану это ожидаемая красная фаза (CS0117/CS0246/CS1061/CS7036). Полный лог сохранён в файле, не обрезан. Поведенческие красные проверки (падают утверждения, а не компиляция) в этом проходе не запускались отдельно: временные заглушки без логики не вводились, чтобы не менять продовый код до его реализации и не плодить 10-секундные зависания фейковых прогонов; компиляционная красная фаза зафиксирована полностью.

## 4. Реализация

Выполнено по плану Задачи 3 (зелёная фаза):

- Создан `Bootstrap/IBootstrapPasswordClient.cs`: `BootstrapPasswordStatus` (`Accepted/Rejected/Unreachable`), `BootstrapPasswordResult` (`Success()`, `HttpRejected(int)`, `NetworkFailure(string)`), `IBootstrapPasswordClient : IDisposable` с `PostPasswordAsync(Uri, string, CancellationToken)`.
- Создан `Bootstrap/EtcdBootstrapClient.cs`: mTLS-клиент с бутстрап-клиентским сертом CN `seed` из `BootstrapTlsPackage`, доверием только CA контура из `TlsPackage` (`X509ChainTrustMode.CustomRootTrust`, `RevocationMode.NoCheck`) и отклонением `RemoteCertificateNameMismatch`; `POST` JSON `{"password":...}` на переданный endpoint; 200 → `Accepted`, любой не-200 → `HttpRejected(code)` без чтения тела; таймаут/сеть/TLS/IOException → `Unreachable` с безопасным сообщением; внешняя отмена `ct` пробрасывается; `Timeout = StartupDefaults.ThresholdsNodeBootSec` (100 с, новых бюджетов нет); `Dispose` освобождает `_http`, серт и CA; внутренние тестовые члены (`internal` конструктор с `HttpMessageHandler`, `ClientCertificate`, `TrustedCa`, `ValidateServerCertificate`, `IsServerCertificateAcceptable`).
- `DataCluster.StartupPanel.Core.csproj`: добавлен `<InternalsVisibleTo Include="DataCluster.StartupPanel.UnitTests"/>`.
- `StepIds`: добавлен `EtcdPassword = "etcd-password"` между `SeedCreate` и `EtcdInit`; `All` — 13 id; `Title(EtcdPassword) = "Передача пароля etcd"`; комментарии 12→13 в `StepIds.cs`, `StartupRunState.cs`, `StartupOrchestrator.cs`, `Program.cs`, `index.html` (в `Program.cs`/`index.html` иных правок нет).
- `StartupOrchestrator`: пятый необязательный параметр `bootstrapClientFactory` с default-фабрикой `EtcdBootstrapClient`; `RunAsync` вызывает `EtcdPasswordAsync` после `SeedCreateAsync` и очищает `_store.ClearBootstrap()` в `finally` до сброса `_running`; `EtcdPasswordAsync` реализован по псевдокоду §3.3 (inspect seed → Running/404 → проверка всех привязок 8080 на `HostIp == "127.0.0.1"` и ровно одной → `HostPort > 0` → URI `https://host.docker.internal:<HostPort>/api/etcd/password` → вызов с `parameters.EtcdPassword`; 200 → `MarkOk(step, "пароль etcd принят seed")`; Rejected → немедленный `ApplicationException($"seed отклонил пароль etcd: HTTP {result.HttpStatus}")`; Unreachable/отсутствие привязки/таймаут попытки → повтор через `LoopsScanIntervalSec` до `nodeBootSec`, затем `ApplicationException($"seed не принял пароль etcd за {StartupDefaults.ThresholdsNodeBootSec} с: {lastError}")`; non-loopback и множественные привязки — немедленный отказ без вызова API; `ClearBootstrap` в `finally` покрывает успех/ошибку/`PanelRepairFailedException`). `TlsSettingsAsync` и `SeedCreateAsync` не менялись (задача 2 уже внесла `WithInternalClient`/`GenerateBootstrap`/`BuildEnv` в `TlsSettingsAsync`).
- `deploy/startup-panel/docker-compose.yml`: в сервис `startup-panel` добавлен `extra_hosts: - "host.docker.internal:host-gateway"`; порт `127.0.0.1:5080:8080`, `docker.sock`, логирование без изменений; ключа `restart` нет.
- `FakeStartupDocker`: `ContainerRecord` получил `PortMap[]? Ports = null`; добавлены `BootstrapHostPort` (свободный loopback-порт через `TcpListener` на `127.0.0.1:0`), `PublishedBootstrapHostIp` (default `127.0.0.1`), `PublishBootstrapPortOnStart`, `DuplicateBootstrapHostPort`, `CompleteSeedBootstrap()`; `InspectContainerAsync` отдаёт `Ports`; старт seed публикует loopback-порт и оставляет seed `running` без создания managed/adminpanel; `StopContainerAsync` снимает публикацию (`Ports = []`).
- Обновлены тесты `StartupOrchestratorTests`, `PanelReadyTests`, `BootstrapTlsTests`, `StepIdsTests`; созданы `FakeBootstrapPasswordClient.cs`, `EtcdBootstrapClientTests.cs` (6 `[Fact]` + `[Theory]` с 3 `[InlineData]` = 9 кейсов). Все тесты используют фейковый бутстрап-клиент; реальный `EtcdBootstrapClient` в сеть в юнитах не ходит.

## 5. Зелёная фаза TDD

Каталог артефактов: `/tmp/datacluster-stage9-checks/`. Все команды запускались в фоне с полным выводом в файл и `echo EXIT=$? >> лог`.

1. Сборка всего решения Release (после финальной правки комментария в `FakeStartupDocker.cs`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage9-checks/task3-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/task3-build-release.log
```
Факт из лога: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

2. StartupPanel.UnitTests Release `--no-build` (после сборки; до этого также был зелёный прогон `dotnet test ... -c Release` без `--no-build`: `Passed: 154`, `EXIT=0`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/task3-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/task3-unit-DataCluster.StartupPanel.UnitTests.log
```
Фактическая строка итога: `Passed!  - Failed:     0, Passed:   154, Skipped:     0, Total:   154, Duration: 35 s - DataCluster.StartupPanel.UnitTests.dll (net11.0)`, `EXIT=0`. Ожидание 154/0/0 выполнено.

3. Итоговые логи: `/tmp/datacluster-stage9-checks/task3-green-startuppanel.log` (первый зелёный прогон 154/0/0, `EXIT=0`), `/tmp/datacluster-stage9-checks/task3-unit-DataCluster.StartupPanel.UnitTests.log` (финальный 154/0/0, `EXIT=0`).

## 6. Проверка Shared.Docker

Команда (после сборки Release, `--no-build`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/task3-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/task3-unit-DataCluster.Shared.Docker.UnitTests.log
```
Фактическая строка итога: `Passed!  - Failed:     0, Passed:    85, Skipped:     0, Total:    85, Duration: 2 s - DataCluster.Shared.Docker.UnitTests.dll (net11.0)`, `EXIT=0`. Код Shared.Docker в задаче 3 не менялся; 85/0/0 без изменений.

## 7. Изменённые файлы

Созданы (4 файла кода/тестов + этот отчёт):
- `src/DataCluster.StartupPanel.Core/Bootstrap/IBootstrapPasswordClient.cs`
- `src/DataCluster.StartupPanel.Core/Bootstrap/EtcdBootstrapClient.cs`
- `src/tests/DataCluster.StartupPanel.UnitTests/FakeBootstrapPasswordClient.cs`
- `src/tests/DataCluster.StartupPanel.UnitTests/EtcdBootstrapClientTests.cs`
- `docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-3-report.md` (этот отчёт)

Изменены (12 файлов):
- `src/DataCluster.StartupPanel.Core/DataCluster.StartupPanel.Core.csproj`
- `src/DataCluster.StartupPanel.Core/State/StepIds.cs`
- `src/DataCluster.StartupPanel.Core/State/StartupRunState.cs`
- `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`
- `src/DataCluster.StartupPanel.Api/Program.cs`
- `src/DataCluster.StartupPanel.Api/wwwroot/index.html`
- `deploy/startup-panel/docker-compose.yml`
- `src/tests/DataCluster.StartupPanel.UnitTests/FakeStartupDocker.cs`
- `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs`
- `src/tests/DataCluster.StartupPanel.UnitTests/PanelReadyTests.cs`
- `src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs`
- `src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs`

Проверки гигиены: `git diff --check` — `CHECK_EXIT=0` (лог `/tmp/datacluster-stage9-checks/task3-selfcheck.log` и финальный `/tmp/datacluster-stage9-checks/task3-final-git.log`); `grep` по `12 шагов` в `StartupPanel.Core`/`StartupPanel.Api` — пусто (exit 1); `extra_hosts`/`host.docker.internal:host-gateway` в compose есть, `restart` ключа нет (exit 1); `EtcdBootstrapClientTests.cs`: 6 `[Fact]`, 3 `[InlineData]`; `EtcdPasswordAsync`/`ClearBootstrap`/`PostPasswordAsync` и признаки `CustomRootTrust`/`RemoteCertificateNameMismatch` на месте. Коммиты не делались (по заданию коммитит лид). Файлы вне списка не правились; чужой `src/.idea/` и параллельно изменённый ревьюером `stage-9/review.md` не трогались. В промежуточном `git status` появлялись также `task-2-report.md` и `SeedEnvTests.cs` (изменение только комментария) — это не мои правки; к финальной проверке в рабочем дереве их изменений уже нет (вероятно, закоммичены лидом/ревью).

## 8. Замечания и непроверенное

- Тяжёлые прогоны (интеграционные/E2E/compose/приёмочный прогон панели, `DataCluster.E2ePrepare`) не запускались — по заданию они в задаче 4. Реальный mTLS-handshake `EtcdBootstrapClient` с живым seed и достижимость `host.docker.internal` → `127.0.0.1` в docker не проверялись; покрыты юнит-тесты клиента (FakeHandler и статическая проверка цепочки/имени) и оркестратора (FakeStartupDocker).
- Красная фаза зафиксирована как компиляционная (8 ошибок `CS0234`/`CS0246`, `EXIT=1`, полный лог `/tmp/datacluster-stage9-checks/task3-red.log`). Отдельный поведенческий красный прогон после временных заглушек без логики не выполнялся (заглушки не вводились, чтобы не менять продовый код до реализации и не провоцировать длительные 10-секундные ожидания фейковых сценариев); это отражено в разделе 3.
- Временные изменения `review.md`/`task-2-report.md`/`SeedEnvTests.cs` от параллельной работы задачи 2 не являлись частью задачи 3 и не правились; финальный `git status` содержит только мои файлы, этот отчёт, чужой `review.md` и чужой `src/.idea/`.
- Новых численных бюджетов/таймаутов нет: использованы `StartupDefaults.ThresholdsNodeBootSec` (100 с) и `StartupDefaults.LoopsScanIntervalSec` (5 с). `StartupPanel.UnitTests` финально прошёл за 35 с (< 60 с, строк `[PHASE]` не требовалось); `Shared.Docker.UnitTests` — 2 с.
- Не проверено (вне объёма задачи 3): полный Release-гейт остальных юнит-серий, интеграционные серии, `E2ePrepare`, приёмка compose, ревью кода этапа. Коммит не делался.
