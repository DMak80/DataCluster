# Этап 9 — Задача 1: Shared.Docker: HostIp и эфемерный HostPort в PortMap, разбор inspect, тесты — отчёт исполнителя

- Ветка / worktree: `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-9/plan.md` (задача 1, строки 351–522; также §1–§3, §6)
- База: коммит `b67abe5` (задача 0 — канон)
- Роль: исполнитель задачи 1 (трек A), коммиты не делаю

## Чек-лист

- [x] Прочитаны обязательные правила и план
- [x] Изучены изменяемые файлы и окружение тестов
- [x] Написан красный тест `PortBindingsTests.cs`
- [x] Снята красная фаза (лог, EXIT, причина падения)
- [x] Реализация в `IDockerEngine.cs` / `DockerEngine.cs`
- [x] Снята зелёная фаза (лог, EXIT, фактическая строка итога)
- [x] Проверено, что изменены только разрешённые файлы

## 1. Исходные материалы и план

- Прочитаны: `AGENTS.base.md`, `TASKS.md` (§5, §7), `TESTS.md`, `REVIEW.md`, `AGENTS.md` worktree, план этапа 9 (§1–§3, §6 в части задачи 1, строки 351–522).
- Задача 1: `Shared.Docker`: `PortMap` получает опциональный `HostIp = null` (третий позиционный параметр); `HostPort = 0` → `PortBindings.HostPort = ""` (эфемерный порт Docker); `HostIp != null` → поле `HostIp` в биндинге; `InspectContainerAsync` читает `HostIp` и нормализует `null`/пустую строку/`0.0.0.0`/`::` → `null`, остальное (включая `127.0.0.1`) сохраняет строкой.
- Разрешённые к изменению файлы: `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`, `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`, новый `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/PortBindingsTests.cs`, плюс этот отчёт.
- Исходный `git status --short` (лог `/tmp/datacluster-stage9-checks/task-1-pre-status.log`): ` M docs/superpowers/2026-12-20-etcd-gateway/stage-9/review.md`, `?? docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-1-report.md`, `?? src/.idea/`. Чужие `review.md` и `src/.idea/` не трогаю.
- Ветка `feat-etcd-gateway`, HEAD `b67abe5` (задача 0 — канон).

## 2. Красная фаза (TDD RED)

- Создан `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/PortBindingsTests.cs` строго по коду шага 1 плана (3 `[Fact]`: `CreateContainer_LoopbackDynamicPort_SendsHostIpAndEmptyHostPort`, `InspectContainer_ParsesLoopbackDynamicHostPort`, `InspectContainer_NormalizesWildcardHostIp_ToNull`).
- Команда (фон, полный лог `/tmp/datacluster-stage9-checks/task1-red-tests.log`):
  ```
  cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release > /tmp/datacluster-stage9-checks/task1-red-tests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/task1-red-tests.log
  ```
- Факт (строки 9–11 лога): сборка тестового проекта упала с **CS1729** в двух местах: `PortBindingsTests.cs(42,18)` и `PortBindingsTests.cs(72,36)` — «"PortMap" не содержит конструктор, который принимает аргументы 3»; **EXIT=1**. Причина: `PortMap(int ContainerPort, int HostPort)` без `HostIp`; до реализации тесты не компилируются (ожидаемая красная фаза плана). `dotnet test` без `--no-build` сам собрал зависимости (`Shared.Tls`, `Shared.Core`, `Shared.Docker` — успешно), тестовый проект — отказ компиляции.

## 3. Реализация

- `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`: `PortMap` заменён на `public sealed record PortMap(int ContainerPort, int HostPort, string? HostIp = null);` с комментарием о семантике (`HostIp=null` — адрес по умолчанию, `HostIp` не пишется; `HostPort=0` — эфемерный, `HostPort=""`; в inspect wildcard/пустой `HostIp` → `null`).
- `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`:
  - `InspectContainerAsync`: `ports.Add(new PortMap(containerPort, hostPort, NormalizeHostIp(binding.HostIp)));`; `ports.Distinct()` оставлен без изменений.
  - Добавлен приватный `NormalizeHostIp(string? hostIp)`: `string.IsNullOrWhiteSpace(hostIp) || hostIp is "0.0.0.0" or "::" ? null : hostIp` (после `ReadClientHostPort`).
  - `BuildContainerBody`: `PortBindings` строится словарём: `HostPort` = `p.HostPort > 0 ? p.HostPort.ToString(CultureInfo.InvariantCulture) : string.Empty`; `HostIp` пишется только при `p.HostIp is not null`.
- Других изменений в `DockerEngine.cs`/`IDockerEngine.cs` нет: `ContainerSpec`, `DockerContainerInspect`, `BuildServiceBody`, остальные методы не тронуты. `BuildServiceBody`/swarm-порта не изменялись (вне задачи).

## 4. Зелёная фаза (TDD GREEN)

1. Сборка Release по §6 (фон, полный лог `/tmp/datacluster-stage9-checks/gate-build-release.log`):
   ```
   cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage9-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-build-release.log
   ```
   Факт (строки 36–41 лога): `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
2. Юнит-серия Shared.Docker с `--no-build` по §6 (фон, полный лог `/tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log`):
   ```
   cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
   ```
   Фактическая строка итога (строка 4 лога):
   ```
   Passed!  - Failed:     0, Passed:    85, Skipped:     0, Total:    85, Duration: 2 s - DataCluster.Shared.Docker.UnitTests.dll (net11.0)
   ```
   `EXIT=0` (строка 5 лога). Ожидание плана **85 passed / 0 failed / 0 skipped** совпало: база 82 + 3 новых теста; существующие тесты (включая `DockerEngineTests.CreateContainer_SendsEnvPortsVolumeInBody`) зелёные без правок.
- Каталог артефактов и env-префикс — по §6: `/tmp/datacluster-stage9-checks`, `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock` (фактический сокет), `docker-config/cli-plugins` — симлинк на `~/.docker/cli-plugins`. Обхода через офлайн-конфиг не потребовалось (restore штатный, NuGet-пакеты не менялись).

## 5. Итоговая проверка изменений (git status / diff)

Лог `/tmp/datacluster-stage9-checks/task1-final-check.log`:
- `git status --short`:
  ```
   M docs/superpowers/2026-12-20-etcd-gateway/stage-9/review.md
   M src/DataCluster.Shared.Docker/Engine/DockerEngine.cs
   M src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs
  ?? docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-1-report.md
  ?? src/.idea/
  ?? src/tests/DataCluster.Shared.Docker.UnitTests/Engine/PortBindingsTests.cs
  ```
  Мои изменения ровно: `IDockerEngine.cs` (M), `DockerEngine.cs` (M), новый `PortBindingsTests.cs` (??), этот отчёт (??). `review.md` был изменён до старта задачи (зафиксировано в `task-1-pre-status.log`) и мною не трогался; `src/.idea/` — чужой untracked, не трогался.
- `git diff -- src/DataCluster.Shared.Docker` — только три описанных участка: inspect (`NormalizeHostIp` в `PortMap`), новый приватный `NormalizeHostIp`, блок `PortBindings` в `BuildContainerBody`. `git diff --check` — `DIFF_CHECK_EXIT=0` (ошибок пробелов/пробельных символов нет).
- `grep -c '\[Fact\]' src/tests/DataCluster.Shared.Docker.UnitTests/Engine/PortBindingsTests.cs` — `3`.
- Коммиты не делал (по заданию — коммитит лид).

## 6. Замечания и непроверенное

- Противоречий плана с фактом нет: все указанные участки совпали, красная фаза — `CS1729` в `PortBindingsTests.cs:42,72`, зелёная — 85/0/0, EXIT=0; сборка решения Release — 0 ошибок/0 предупреждений.
- Не проверялось (вне задачи 1, по плану — приёмочный прогон задачи 4 / интеграционные серии): фактическое выделение Docker эфемерного порта `HostPort=""` на живом Docker, inspect реального контейнера seed, loopback-публикация на живом контуре, интеграционные/E2E/compose-прогоны. В задаче 1 unit-тестами проверены только тело запроса `create` и разбор ответа `inspect`.
- Остальные юнит-серии (EtcdNode, StartupPanel, AdminPanel и т.д.) не запускались: они в гейтах задачи 4; при этом полная Release-сборка `src/DataCluster.slnx` с новым `PortMap` прошла без ошибок компиляции, то есть существующие потребители с двумя аргументами совместимы.
