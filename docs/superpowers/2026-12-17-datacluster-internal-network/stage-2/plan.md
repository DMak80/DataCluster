# План этапа 2 — DataCluster: только внутренняя docker-сеть (код и тесты)

Спека: `docs/superpowers/2026-12-17-datacluster-internal-network/spec.md`, разделы 4 (код), 6 (тесты), 7 (этапы).
Этап 1 слит (коммит 63648f6): канон `arch/etcdnode` уже без portalloc и host-публикаций — код приводится к канону.
Этап 2 НЕ трогает: `deploy/`, env-примеры, `README.md`, `AGENTS.md`, `docker/etcdnode` — всё это этап 3.

## 1. Цель этапа

- Убрать из кода EtcdNode управление host-портами: `EtcdNodeSpec` без `ClientHostPort`, драйверы без `PortMap`/`extra_hosts`, пробы — по `http://etcd-node-<k>:2379`.
- Удалить portalloc целиком: `EtcdPortAllocStore`, `PortAllocLock`, `EtcdPortAllocHealer`, `Planning/PortAllocator`, `PortRange`/`AdvertisedHost` из Options/env/`GET /api/config`.
- Обновить юнит- и интеграционные тесты; добавить проверку отсутствия `PortMap` у managed-узла и `docker inspect`-проверку пустых публикаций.
- Критерий этапа: Release-сборка зелёная, все юнит-серии и интеграция зелёные, без skip.

## 2. Таблица «спека → шаг»

| Спека | Требование | Шаг плана |
|---|---|---|
| §4 Core | `EtcdNodeSpec` без `ClientHostPort`; `EtcdNodeInspection` — только размещение и живость | Шаг 2 (правка драйвера) |
| §4 Core | Plain/Swarm: без `PortMap` и `extra_hosts`; inspect — только состояние | Шаг 2 |
| §4 Core | Удалить `EtcdPortAllocStore`, использование `PortAllocLock`, `EtcdPortAllocHealer` | Шаги 1, 3 |
| §4 Core | `MembershipProcess` без portalloc и порт-ключей; `EtcdNodeSpecBuilder` без порта и host-advertise | Шаг 3 |
| §4 Core | `NodeSupervisor`/`EtcdNodeProvisioner` — пробы по имени, без `ProbeHost`/конвергенции | Шаг 3 |
| §4 App | Options без `PortRange`/`AdvertisedHost`/env; StartupChecks, EffectiveConfig, Program, ReconcileLoop — без portalloc | Шаг 4 |
| §4 Shared | Удалить `Planning/PortAllocator`, `Coordination/PortAllocLock`, `Coordination/EtcdPortAllocHealer`; `Shared.Docker` (PortMap/ClientHostPort) — оставить | Шаг 1 |
| §6 Юниты | Удалить тесты удалённых классов; обновить ожидания (config, env, checks, builder, ключи, пульс) | Шаги 1, 5 |
| §6 Юниты | Пробы — по имени узла: юнит-тест probe-URL `http://etcd-node-<k>:2379` (`EtcdNodeProvisioner` на фейковом драйвере/гейтвее) | Шаг 5 |
| §6 Юниты | Добавить проверку: `ContainerSpec` managed-узла без `PortMap` | Шаг 5 |
| §6 Интеграция | Managed-узлы без host-публикаций (`docker inspect`: пустые PortBindings/Ports); membership/health внутри сети по DNS; без portalloc; харнесс может публиковать только свои контейнеры динамически | Шаг 6 |
| §7 Этап 2 | Release-сборка, юниты, интеграция зелёные, без skip | Шаги 7–8 |

## 3. Точный список файлов и символов

### 3.1 Удаления целиком (код)

- `src/DataCluster.EtcdNode.Core/Provisioning/EtcdPortAllocStore.cs` — весь файл.
- `src/DataCluster.Shared.Etcd/Coordination/PortAllocLock.cs` — весь файл (вместе с `PortLockBusyException`, объявленным в нём).
- `src/DataCluster.Shared.Etcd/Coordination/EtcdPortAllocHealer.cs` — весь файл (тестов не имеет).
- `src/DataCluster.Shared.Core/Planning/PortAllocator.cs` — весь файл (в `Planning/` остаётся `PlacementPlanner.cs`).

### 3.2 Удаления целиком (тесты)

- `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/EtcdPortAllocStoreTests.cs`
- `src/tests/DataCluster.Shared.Etcd.UnitTests/Coordination/PortAllocLockTests.cs`
- `src/tests/DataCluster.Shared.Core.UnitTests/Planning/PortAllocatorTests.cs`

### 3.3 Правки Core

- `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
  - `EtcdNodeSpec`: удалить свойство `ClientHostPort` (остаются `K`, `Host`, `Image`, `Cmd`, `Env`, `Network`).
  - `EtcdNodeInspection`: привести к `(string? PlacedOn, bool Running)` — без host-порта.
  - `IEtcdNodeDriver.GetBusyPortsAsync`: удалить метод (единственный потребитель — portalloc в MembershipProcess).
  - Plain-драйвер: убрать `new PortMap(ClientPortConst, spec.ClientHostPort)` → пустой список портов; убрать `ExtraHosts: ["host.docker.internal:host-gateway"]`; `InspectNodeAsync` — через `engine.InspectContainerAsync(<имя узла>)` с проверкой `DockerContainerInspect.Running` (вместо endpoint-инспекта по host-порту); правило: `DockerHttpException` 404 → `Success(null)` (docker-объекта нет — контракт «null = узла нет»), прочие ошибки → `Failed`.
  - Swarm-драйвер: то же в `template` (убрать `PortMap` и `ExtraHosts`); `InspectNodeAsync` — `InspectContainerAsync(ContainerId running-таска)` на движке ноды размещения (цель — `DockerTask.ContainerId` из того же `ListTasksAsync`-снимка, что даёт `PlacedOn`; НЕ manager, НЕ имя сервиса — контейнер таска называется `<сервис>.<слот>.<id>`); running-таска/`ContainerId`/движка ноды нет → `Success(null)` (не ошибка), 404 контейнера → `Success(null)`, прочие ошибки → `Failed`; убрать ветку `found.TaskHost is { } host`; `PlacedOn` — swarm-нода размещения из таска сервиса (`ListTasksAsync(<имя сервиса>)` → `NodeId`/`Host` таска либо инспект таска), НЕ из имени узла/сервиса.
- `src/DataCluster.EtcdNode.Core/Membership/EtcdProvisioningOptions.cs` — удалить `AdvertisedHost`, `PortFrom`, `PortTo`.
- `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeSpecBuilder.cs`
  - `Build(k, options, initialCluster)` — без clientHostPort; client advertise = `http://etcd-node-{k}:2379` (захардкожено по канону).
- `src/DataCluster.EtcdNode.Core/Provisioning/EtcdNodeProvisioner.cs`
  - `EnsureNodeAsync(spec, ct)` — без advertisedHost; probe = `http://{NodeName(spec.K)}:2379`; удалить `ProbeHost()`.
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeSupervisor.cs`
  - Убрать параметры `portAlloc` и `ports` из конструктора, `ObserveAsync`, `RepairAsync`.
  - Observe: probe `http://etcd-node-{m.K}:2379` для всех managed-узлов (убрать гейт «есть ли порт в portalloc»).
  - Repair: убрать сверку `ClientHostPort`; spec = `new EtcdNodeSpec(node.K, inspect.Value.PlacedOn ?? options.PlainHost, options.Image, cmd, env, options.Network)`.
  - OrphanCleanup: убрать `portAlloc.ReleaseAsync`; удалить `ProbeHost()`.
- `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`
  - Убрать `portAlloc` и `portLock` из конструктора.
  - `AddAsync`: убрать FreePortWindow/клэйм-секцию/`GetBusyPortsAsync`/`AllocateAsync`/`ReleaseAsync`; spec = `(k, host, options.Image, cmd, env, options.Network)`; вызов `EnsureNodeAsync(spec, ct)`.
  - `ResumeAsync`: убрать чтение portalloc; host = `PlacedOn` из `/etcd/nodes/<k>` или `options.PlainHost`; spec без порта.
  - `CleanupOrphanKeys`: убрать `portAlloc.ReadAllAsync`/`ReleaseAsync` (кандидаты — только из `nodes`).
  - PlacementFailover: убрать `portKvs` (размещение только из `nodes.PlacedOn`).
  - `RemoveAsync`: убрать `ReleaseAsync`.
- `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs` — удалить `PortAllocKey`.
- `src/DataCluster.EtcdNode.Core/PulseKeys.cs` — убрать из комментария упоминания `/etcd/portalloc` и `/etcd/locks/portalloc` (код IsPulse их не использует).

### 3.4 Правки App

- `src/DataCluster.EtcdNode.App/Options.cs` — удалить `PortRange`/`PortRangeOptions`, `AdvertisedHost`, чтение env `ETCDNODE_DOCKER__PORT_RANGE__*` и `ETCDNODE_DOCKER__ADVERTISED_HOST`; убрать соответствующие ключи из `RenderAgentEnv`.
- `src/DataCluster.EtcdNode.App/EtcdStartupChecks.cs` — удалить проверку `PortRange` из `EnsureValid`.
- `src/DataCluster.EtcdNode.App/Api/Operations/EffectiveConfig.cs` — группа `docker` = `{ mode, network, images { etcdNode } }` (без `portRange`, `advertisedHost`).
- `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs` — убрать `EtcdPortAllocStore portAlloc` и чтение портов в `TickLeaderAsync`; `ObserveAsync(managed, nodes, ct)`.
- `src/DataCluster.EtcdNode.App/Program.cs` — убрать DI-регистрации `PortAllocLock` и `EtcdPortAllocStore`; согласовать новые сигнатуры `EtcdProvisioningOptions`/`NodeSupervisor`/`MembershipProcess`; убрать упоминание `PortAllocLock` из комментария в `ClaimStore` (Program.cs).

### 3.5 Shared — не трогать

- `src/DataCluster.Shared.Docker` (в т.ч. `IDockerEngine`, `DockerEngine`, `PortMap`, `DockerNodeEndpoint`, `ContainerSpec.Ports`) — ОСТАВЛЯЕТСЯ как есть (generic-возможность docker API). Тесты Shared.Docker не меняются.
- Примечание: `Shared.Metrics.SuppressedOps` содержит `healing-portalloc` — вне скоупа этапа 2, не трогать.

### 3.6 Тесты — правки

Юнит-тесты:
- `src/tests/DataCluster.EtcdNode.UnitTests/EtcdNodeEnvTests.cs` — убрать ассерты `PortRange`/`AdvertisedHost`, в т.ч. проверку env-ключа `ETCDNODE_DOCKER__ADVERTISED_HOST`.
- `src/tests/DataCluster.EtcdNode.UnitTests/App/EffectiveConfigTests.cs` — docker-группа без `portRange`/`advertisedHost`.
- `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeStartupChecksTests.cs` — удалить PortRange-тесты и присвоения 23000/23999 в `Valid()`.
- `src/tests/DataCluster.EtcdNode.UnitTests/Core/EtcdNodeSpecBuilderTests.cs` — `Build` без порта; удалить `WithAdvertisedHost`-кейсы; ожидаемый advertise = `http://etcd-node-<k>:2379`.
- `src/tests/DataCluster.EtcdNode.UnitTests/Keys/KeyContractTests.cs` — убрать `PortAllocKey` и `EtcdPortAllocStore.Key`.
- `src/tests/DataCluster.EtcdNode.UnitTests/PulseKeysTests.cs` — убрать 2 InlineData-строки с портalloc-ключами.
- Новый юнит-тест `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/EtcdNodeProvisionerProbeTests.cs`: `EtcdNodeProvisioner.EnsureNodeAsync` на фейковом драйвере/гейтвее — проверяется, что `StatusAsync` вызывается с URL `http://etcd-node-<k>:2379` (ожидание спеки «пробы — по имени узла»).

Интеграционные тесты:
- `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs` и `EtcdNodeLiveLeaderEnvironment.cs` (оба в корне проекта) — убрать `PortRangeFrom/To`, `FreePortWindow`, env `PORT_RANGE`, builder-строки `ExtraHosts` (testcontainers); обновить комментарии.
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs` — Rig без `Ports`/`portLock`; `ObserveAsync` без портов; удалить тест `AddAsync_PortAllocLockHeld_TransientRefusal`; `CleanupAsync` без удаления portalloc-ключей.
  - **Механизм проб в риге (N2):** риг создаёт процессы в host-процессе теста, который НЕ резолвит DNS docker-сети; пробы supervisor/provisioner (`http://etcd-node-<k>:2379`) выполняются через фейковый пер-узловой гейтвей: на `StatusAsync("http://etcd-node-<k>:2379")` он отвечает по фактическому состоянию соответствующего узла (`InspectNodeAsync(k)`/`docker exec etcd-node-<k>` health-запрос) — живой узел → Success, мёртвый/отсутствующий → Failed. Общий рерайт probe-URL на один endpoint seed ЗАПРЕЩЁН (пробы всегда успешны, смерть узла не видна). Штатные операции membership (member list, add/remove learner) по-прежнему идут через рерайтер-гейтвей на endpoint риг-среды с динамически опубликованным портом.
  - **Live-этюд `SeedLifecycle_RealEtcd...` (N3):** декоратор гейтвея ОДИН И ТОТ ЖЕ для supervisor/provisioner и `SeedLifecycleProcess` (у процесса один `IEtcdGateway`): probe-URL `http://etcd-node-<k>:2379` (включая пробу кандидата в `PickHealthyManaged`) — через пер-узловой фейк по факту узла (правило N2; рерайтер probe-URL не накрывает), member-API и `http://localhost:2379` — через рерайтер на endpoint рига. Чтение member list ПОСЛЕ вывода seed — через `docker exec etcd-node-1 etcdctl member list` (изнутри сети, без рерайтера: рерайтер уводил бы запрос на мёртвый seed и ассерт стал бы невыполнимым).
- `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs` — заменить ассерт extraHosts на ассерт пустых публикаций: `docker inspect` ВСЕХ managed-узлов кейса (`etcd-node-1`, `etcd-node-2`): `HostConfig.PortBindings` и `NetworkSettings.Ports` пусты; убрать удаление `PortAllocKey`.

Новые проверки:
- Юнит (N5): `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs` — Plain-драйвер `EnsureNodeAsync` на фейковом `IDockerEngine`, перехватывающем передаваемый `ContainerSpec`: ассерт `Ports` пуст (нет `PortMap`); Swarm-template проверяется тем же способом на перехвате собираемого тела сервиса. `DockerEngine.BuildContainerBody` (`internal`, виден только `Shared.Docker.UnitTests`) НЕ используется.
- Интеграция (N8): после подъёма managed-узлов — `docker inspect` каждого managed-узла кейса (`etcd-node-1`, `etcd-node-2`): `HostConfig.PortBindings` пуст и `NetworkSettings.Ports` пуст (устойчиво к `{}` и отсутствию ключа; без литералов портов).

## 4. Порядок шагов

1. Удалить тесты удалённых классов (§3.2) и удалить общие классы (§3.1): `PortAllocator`, `PortAllocLock`, `EtcdPortAllocHealer`, `EtcdPortAllocStore`.
2. Core-драйвер (§3.3 `EtcdNodeDriver.cs`): spec/inspection/PortMap/extra_hosts/inspect.
3. Core-процессы (§3.3): SpecBuilder, Provisioner, NodeSupervisor, MembershipProcess, ключи.
4. App (§3.4): Options, StartupChecks, EffectiveConfig, ReconcileLoop, Program.
5. Юнит-тесты (§3.6 первая часть): обновить ожидания; добавить PortMap-проверку.
6. Интеграционные тесты (§3.6 вторая часть): окружения, membership-тесты, SingleLeader, docker inspect-ассерт.
7. Release-сборка; фикс ошибок компиляции (итеративно, без изменения скоупа).
8. Прогон юнит-серий и интеграции (команды §5); разбор падений — только по логам из файлов, без перезапуска до анализа.
9. Финальный контроль: `grep` на остаточные `portalloc`/`PortAlloc`/`ClientHostPort`/`PortRange`/`AdvertisedHost`/`ProbeHost`/`host.docker.internal` в коде EtcdNode — только допустимые попадания в Shared.Docker (generic) и Shared.Metrics (вне скоупа); отдельный гейт: `grep -rn "PortMap\|PortBindings" src/DataCluster.EtcdNode.*` — 0 попаданий (в `Shared.Docker` допустимо).

## 5. Команды проверки (лог — в файл)

Все команды — из корня worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-internal-network`, по одной, последовательно:

```
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/dc-stage2-build.log 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/dc-stage2-unit-etcdnode.log 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Core.UnitTests -c Release --no-build --nologo > /tmp/dc-stage2-unit-core.log 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests -c Release --no-build --nologo > /tmp/dc-stage2-unit-etcd.log 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo > /tmp/dc-stage2-unit-docker.log 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests -c Release --no-build --nologo > /tmp/dc-stage2-unit-metrics.log 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/dc-stage2-integration.log 2>&1
```

- `E2ePrepare` (`dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/dc-stage2-prepare.log 2>&1`) — только если интеграция падает по испорченному/устаревшему образу `datacluster/etcdnode:dev`: этап 2 правит код драйверов, но не Dockerfile; интеграционный образ собран на этапе 1. Решение о запуске prepare — по факту падения и лога, не профилактически.
- Прогон интеграции — только при чистом docker-контуре (серии не поверх остатков; own-only чистка фикстур сохраняется).
- Запрещено: менять численные таймауты, добавлять skip, глушить падения.

## 6. Риски

- **Компиляция (цепочка удалений).** `ClientHostPort`/portalloc тянутся в конструкторы и тесты; ожидаемые точки — Program.cs (DI), MembershipProcessTests (Rig), SingleLeaderTests, интеграционные окружения. Лечится последовательностью шагов 1→4 с одной сборкой после шага 7.
- **Осиротевшие тесты.** Удалённые классы могли упоминаться вне перечисленных тестов (косвенные usings, fixture-хелперы). Контроль — сборка всех проектов солюшена и финальный grep (шаг 9); any leftover — правка в рамках того же скоупа.
- **Swarm-путь.** Swarm-драйвер меняется «вслепую» (без Swarm-стенда): проверяется компиляцией и юнит-тестами; рантайм-поведение Swarm-ветки в интеграции не покрывается — фиксируется в «не проверяется».
- **Интеграционные проверки без host-портов.** Доступ к etcd из процесса теста раньше шёл через опубликованный host-порт из portalloc; после удаления — только `docker exec etcd-node-<k>` (etcdctl изнутри сети) или динамически опубликованный порт СОБСТВЕННОГО контейнера харнесса (seed/API). Риск: пропущенное место, где тест ещё ждёт host-порт; контроль — падение интеграции с явным адресом, правка по месту.
- **`docker inspect`-ассерт.** Разные версии docker API отдают `PortBindings` как `{}` или отсутствующий ключ; ассерт пишется устойчиво к обоим представлениям (пустая карта = отсутствие публикаций).
- **Пробы из host-процесса.** Host-процесс рига не резолвит DNS docker-сети — проба `http://etcd-node-<k>:2379` без механизма доступа недостижима в принципе; механизм зафиксирован в §3.6 (фейковый пер-узловой гейтвей для проб — по факту `InspectNodeAsync`/`docker exec` узла, `docker exec etcdctl` в live-этюде). Риск — пропущенное место, где проба не идёт через пер-узловой гейтвей; контроль — падение интеграции с неразрешимым адресом или ложной живостью узла, правка по месту. Существующие retry-механизмы фикстур сохраняются, новых таймаутов не вводится.

## 7. Критерии готовности

- `dotnet build -c Release` — 0 ошибок, 0 warnings-as-errors.
- Все перечисленные юнит-серии и интеграция — зелёные, 0 skipped.
- В интеграционном прогоне есть явный ассерт: у managed-узлов `HostConfig.PortBindings` и `NetworkSettings.Ports` пусты.
- В коде EtcdNode нет: `portalloc`/`PortAlloc*`, `ClientHostPort`, `PortRange`, `AdvertisedHost`, `ProbeHost`, `host.docker.internal`, а также `PortMap`/`PortBindings` (`grep` по `src/DataCluster.EtcdNode.*` — пусто); `Shared.Docker` не изменён.
- Файлы `deploy/`, env-примеры, `README.md`, `AGENTS.md`, `docker/etcdnode` — без изменений (этап 3).

## 8. Что не проверяется на этом этапе

- Приёмочный сценарий (seed → 3 managed → вывод seed → гашение) на реальном деплое — этап 3.
- `deploy/etcd`, env-примеры, README, AGENTS.md, docker-образ `etcdnode` — этап 3.
- Swarm-размещение на реальном Swarm-кластере — только компиляция/юниты; live-проверка вне скоупа.
- `Shared.Metrics.SuppressedOps` (упоминание `healing-portalloc`) — вне скоупа этапа 2.
