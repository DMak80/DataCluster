# Этап 7 — Задача 1 (docker restart-политика managed Plain и seed): отчёт исполнителя

- **Дата:** 2026-12-24
- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **Задание:** только «Задача 1» из `stage-7/plan.md` (managed Plain `RestartPolicy: "no"`, Swarm-тест, seed `SeedSpecBuilder` оба `BuildSpec` → `"no"`, удаление `restart` из `deploy/etcd/docker-compose.yml`, тесты `EtcdNodeDriverContainerSpecTests` и новый `SeedSpecBuilderTests`); коммит не делается.
- **Логи команд:** `/tmp/datacluster-stage7-checks/task1/` (полные выводы и коды возврата).

## Чек-лист

- [x] Прочитаны правила и план (`AGENTS.base.md`, `AGENTS.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`, `stage-7/plan.md`, задача 1).
- [x] Каркас отчёта создан до правок.
- [x] Красная фаза EtcdNode: тест `PlainEnsureNode_HasNoDockerRestartPolicy` (+ Swarm `Template.RestartPolicy == null`), сборка Release отдельной командой, `dotnet test --no-build` по фильтру — 1 failed / 2 passed / 0 skipped, `EXIT=1`.
- [x] Красная фаза StartupPanel: новый `SeedSpecBuilderTests`, сборка Release отдельной командой, `dotnet test --no-build` по фильтру — 1 failed / 0 passed / 0 skipped, `EXIT=1`.
- [x] `EtcdNodeDriver.cs`: `RestartPolicy: "no"` (строка 129).
- [x] `DockerEngine.cs`: только комментарий строк 1009–1012.
- [x] `SeedSpecBuilder.cs`: оба `BuildSpec` передают `RestartPolicy: "no"`.
- [x] `deploy/etcd/docker-compose.yml`: удалена строка `restart: unless-stopped` у `etcd-seed`.
- [x] Зелёная фаза: фильтр EtcdNode — 3 passed / 0 failed / 0 skipped; фильтр StartupPanel — 1 passed / 0 failed / 0 skipped.
- [x] Полная Release-сборка `src/DataCluster.slnx` — 0 ошибок / 0 предупреждений.
- [x] Полные `EtcdNode.UnitTests` — 492 passed / 0 failed / 0 skipped (фактическая база HEAD 491 + 1; см. примечание о счётчике); `StartupPanel.UnitTests` — 111 passed / 0 failed / 0 skipped; `ManagedServiceProcessTests` (12) и `Shared.Docker.UnitTests` (82) — без изменений счётчиков, зелёные.
- [x] Grep-проверки плана, `git diff --check`, границы диффа; итог и непроверенное зафиксированы.

## Исходное состояние

Лог: `/tmp/datacluster-stage7-checks/task1/initial-state.log` (EXIT=0).

- HEAD: `1b4238748ef8d1100222e9494b9448b8527d117e` — «Этап 7, задача 0: код-ревью — принимается, N1–N2 закрыты» (задача 0 этапа 7 принята и закоммичена).
- Ветка: `feat-etcd-gateway`.
- `git status --short` до правок: `?? src/.idea/` (чужой untracked, не трогается); после создания каркаса отчёта и красных тестов — `M src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs`, `?? docs/superpowers/2026-12-20-etcd-gateway/stage-7/task-1-report.md`, `?? src/tests/DataCluster.StartupPanel.UnitTests/SeedSpecBuilderTests.cs`.
- Команды сборки/тестов — с env-префиксом при самой команде: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/task1/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/task1/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/task1/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`; сборка и тесты — отдельными командами, тесты — только `--no-build` после сборки; все команды — в фоне, полный вывод в лог с `EXIT=$?`.

## Красная фаза

Тесты добавлены до правок производства: новый факт `PlainEnsureNode_HasNoDockerRestartPolicy` и проверка `Template.RestartPolicy.Should().BeNull()` в Swarm-факте `EtcdNodeDriverContainerSpecTests.cs`; новый файл `SeedSpecBuilderTests.cs` (`SeedSpec_HasNoDockerRestartPolicy`).

### EtcdNode

- Сборка (фон, лог `/tmp/datacluster-stage7-checks/task1/red-build-etcdnode-unit.log`): `dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release` — «Сборка успешно завершена», `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
- Тесты (фон, лог `/tmp/datacluster-stage7-checks/task1/red-etcdnode-restart.log`): `dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~EtcdNodeDriverContainerSpecTests"` — `Failed! - Failed: 1, Passed: 2, Skipped: 0, Total: 3`, `EXIT=1`.
- Факт падения: `PlainEnsureNode_HasNoDockerRestartPolicy` — `Expected engine.CreatedContainer!.RestartPolicy to be the same string because managed etcd node must not have a docker restart policy (06-node-supervision.md §5), but they differ at index 0: "unless-stopped" (actual) vs "no" (expected)`; строка `EtcdNodeDriverContainerSpecTests.cs:114`. Swarm-факт с `BeNull()` прошёл (политика уже отсутствует — фиксируется тестом).

### StartupPanel

- Сборка (фон, лог `/tmp/datacluster-stage7-checks/task1/red-build-startuppanel-unit.log`): `dotnet build src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release` — «Сборка успешно завершена», `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
- Тесты (фон, лог `/tmp/datacluster-stage7-checks/task1/red-seed-restart.log`): `dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~SeedSpecBuilderTests"` — `Failed! - Failed: 1, Passed: 0, Skipped: 0, Total: 1`, `EXIT=1`.
- Факт падения: `SeedSpec_HasNoDockerRestartPolicy` — `Expected SeedSpecBuilder.BuildSpec(Parameters, Tls).RestartPolicy to be "no" because seed etcd-seed must not have a docker restart policy (06-node-supervision.md §5), but found <null>.`; строка `SeedSpecBuilderTests.cs:14`.

Обе красные фазы подтверждены: тесты падают по ожидаемой причине (до правок производства), `dotnet test` в красной фазе — с `--no-build` после отдельной сборки.

## Правки по файлам

1. `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs:129` — `RestartPolicy: "unless-stopped"` заменено на `RestartPolicy: "no", // Docker restart-политика не ставится (06-node-supervision.md §5): null = unless-stopped` (строка осталась 129, остальные аргументы `ContainerSpec` не менялись).
2. `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs:1009–1012` — обновлён только комментарий (ровно 4 строки): default `unless-stopped` для pg/kfw/vwk-узлов; etcd managed/seed передают явно `"no"`; ephemeral-джобы бэкапов — `"no"`. Строка 1013 (`spec.RestartPolicy ?? "unless-stopped"`) и остальное тело не менялись.
3. `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` — в обоих `BuildSpec` (`BuildSpec(parameters, tls, env)` и `BuildSpec(parameters, tls)`) в `new ContainerSpec(...)` добавлен именованный аргумент `RestartPolicy: "no"` рядом с `NetworkAliases: [SeedName]`; остальные аргументы/строки, `BuildEnv` и константы не менялись.
4. `deploy/etcd/docker-compose.yml` — удалена строка `restart: unless-stopped` у сервиса `etcd-seed` (без замены на другую политику; остальные ключи/комментарии не менялись).
5. `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs` — добавлен факт `PlainEnsureNode_HasNoDockerRestartPolicy` (после `PlainEnsureNode_ContainerSpecWithoutPortMapAndExtraHosts`); в `SwarmEnsureNode_ServiceTemplateWithoutPortMapAndExtraHosts` добавлена проверка `service.Template.RestartPolicy.Should().BeNull(...)`.
6. `src/tests/DataCluster.StartupPanel.UnitTests/SeedSpecBuilderTests.cs` — создан новый файл по плану: факт `SeedSpec_HasNoDockerRestartPolicy` проверяет `RestartPolicy == "no"` у обоих `BuildSpec` (`BuildSpec(Parameters, Tls)` и `BuildSpec(Parameters, Tls, env)`).

Не менялись: `SwarmEtcdNodeDriver`, `ManagedServiceProcess.cs`, `Shared.Docker` тесты, `AdminPanelSpecBuilder.cs`, остальной `StartupPanel.*`, остальной `deploy/**`, `docker/**`, `Options.cs`, `Program.cs`.

## Зелёная фаза

### Release-сборка (отдельная команда)

Команда (фон, полный лог `/tmp/datacluster-stage7-checks/task1/green-build-release.log`):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/task1/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/task1/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/task1/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage7-checks/task1/green-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/task1/green-build-release.log
```

Факты из лога: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

### Тесты (отдельные команды, `--no-build` после сборки)

Каждая — фоном, с env-префиксом при самой команде, полный вывод в свой лог с `EXIT=$?`:

| # | Команда (`dotnet test ...`) | Лог | Результат | EXIT |
|---|---|---|---|---|
| 1 | `src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~EtcdNodeDriverContainerSpecTests"` | `green-etcdnode-restart-filter.log` | `Passed! - Failed: 0, Passed: 3, Skipped: 0, Total: 3` | 0 |
| 2 | `src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~SeedSpecBuilderTests"` | `green-seed-restart-filter.log` | `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1` | 0 |
| 3 | `src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build` | `green-etcdnode-unit-full.log` | `Passed! - Failed: 0, Passed: 492, Skipped: 0, Total: 492` | 0 |
| 4 | `src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build` | `green-startuppanel-unit-full.log` | `Passed! - Failed: 0, Passed: 111, Skipped: 0, Total: 111` | 0 |
| 5 | `src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~ManagedServiceProcessTests"` | `green-managed-service-process-filter.log` | `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12` | 0 |
| 6 | `src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build` | `green-shared-docker-unit.log` | `Passed! - Failed: 0, Passed: 82, Skipped: 0, Total: 82` | 0 |

Скипов нет (`Skipped: 0` во всех логах), `Failed!`/`[FAIL]` в зелёных логах нет. Юнит-серии docker-контейнеров/сетей/томов не поднимают — зачистка не требовалась. Логи полные, команды завершились за ~22 с.

**Примечание о счётчике `EtcdNode.UnitTests`:** план (база `b81e26c`) ожидал 470 = 469 + 1. Фактический HEAD ветки на начало задачи — `1b42387` (задача 0 этапа 7 поверх принятого этапа 6, где `EtcdNode.UnitTests` уже 491, см. коммит `f1084b6`); с +1 новым фактом задачи 1 полный прогон даёт **492 passed / 0 failed / 0 skipped**. `StartupPanel.UnitTests` — 111 = 110 + 1, совпадает с планом. Счётчик 492 надо учесть в задаче 4 (гейты этапа) вместо 470; кода/тестов задачи 1 это не меняет.

## Проверки и границы диффа

Все проверки — фоном, полные логи в `/tmp/datacluster-stage7-checks/task1/`:

- `verify-greps.log` (EXIT=0):
  - `grep -n 'RestartPolicy: "no"' src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` — 1 совпадение: строка 129 (`RestartPolicy: "no", // Docker restart-политика не ставится (06-node-supervision.md §5): null = unless-stopped`).
  - `grep -n 'RestartPolicy: "no"' src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` — 2 совпадения: строки 143 и 164 (оба `BuildSpec`).
  - `grep -n 'restart:' deploy/etcd/docker-compose.yml` — пусто (`EXIT=1`).
  - `grep -n 'RestartPolicy: "unless-stopped"' src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` — 1 совпадение: строка 162 (управляемые сервисы сохраняют политику).
  - `AdminPanelSpecBuilder.cs` — `RestartPolicy: "unless-stopped"` на строке 30 (не менялся).
  - Swarm-шаблон `SwarmEtcdNodeDriver` (`EtcdNodeDriver.cs:317–328`) — `RestartPolicy` не задаёт; единственное вхождение `RestartPolicy` в драйвере — строка 129 Plain; `BuildServiceBody` в `DockerEngine.cs` `RestartPolicy` не сериализует (в файле только комментарий 1009 и строка 1013 `BuildContainerBody`).
  - `DockerEngine.cs:1009–1012` — обновлённый 4-строчный комментарий; строка 1013 не изменилась.
- `verify-diff-check.log`: `git diff --check` — вывод пуст, `EXIT=0`.
- `verify-diff-stat.log`: `git diff --stat` — 5 отслеживаемых файлов: `deploy/etcd/docker-compose.yml` (−1), `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` (+1/−1), `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` (+4/−4, только комментарий), `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` (+4/−2), `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs` (+17); итог `5 files changed, 26 insertions(+), 8 deletions(-)`. Плюс неотслеживаемые новый `src/tests/DataCluster.StartupPanel.UnitTests/SeedSpecBuilderTests.cs` (по плану) и этот отчёт.
- `verify-status.log`: изменены только 5 файлов выше + новый `SeedSpecBuilderTests.cs` + отчёт; чужой `?? src/.idea/` не трогался.
- `verify-diff-full.patch.log`: полный `git diff` отслеживаемых файлов.
- Границы: `SwarmEtcdNodeDriver`, `ManagedServiceProcess.cs`, тесты `Shared.Docker`, `AdminPanelSpecBuilder.cs`, остальной `StartupPanel.*`, остальной `deploy/**`, `docker/**`, `Options.cs`, `Program.cs` не менялись.

## Итог и непроверенное

**Итог задачи 1:** выполнена целиком по плану — красная фаза (оба теста падали по ожидаемой причине), реализация (managed Plain `"no"`, Swarm-шаблон без политики, оба seed `BuildSpec` `"no"`, `restart` удалён из `deploy/etcd/docker-compose.yml`), зелёная фаза: Release-сборка решения 0 ошибок / 0 предупреждений; EtcdNode фильтр 3/0/0, StartupPanel фильтр 1/0/0; полные `EtcdNode.UnitTests` 492/0/0, `StartupPanel.UnitTests` 111/0/0, `ManagedServiceProcessTests` 12/0/0, `Shared.Docker.UnitTests` 82/0/0. Коммит не делался (по указанию лида).

**Непроверенное (в рамках задачи 1 не запускалось):**
- Интеграционные серии EtcdNode и `DataCluster.E2ePrepare` (и прочие юнит-серии, кроме перечисленных) — не входят в задачу 1 по плану, это гейты задачи 4.
- `deploy/etcd/docker-compose.yml` проверен только grep'ом и диффом (`restart:` отсутствует); запуск `docker compose config`/подъём compose не выполнялись.
- Фактический счётчик `EtcdNode.UnitTests` 492 вместо 470 из плана — из-за устаревшей базы плана `b81e26c`; на HEAD `1b42387` база 491. Требуется учесть в задаче 4.
