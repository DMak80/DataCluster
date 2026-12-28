# Артефакт Task 3 этапа 9: Docker-транспорт, размещение, portalloc, клэймы и журнал

## Исходные данные

- Worktree: `.worktrees/feat-s3worker-stage-9`, ветка `feat-s3worker-stage-9`, база `8e895f9`.
- План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` §4, Task 3 (шаги 1–3).
- Канон: `arch/s3worker/**` первичен; Tasks 1, 2, 8 приняты и не переписываются; границы «не трогать» по §3.3 соблюдаются (`src/DataCluster.Shared.*`, `arch/**`, `spec.md`, `AGENTS.md`, бюджеты не менялись).
- Решения пользователя: 3 правки канона подтверждены (не трогать); хардкод имени ветки отклонён (`-p:ExpectedBranch` подставляется при компиляции, проверка строгая).

## План работы

- [x] Шаг 1 (красная фаза): 14 юнитов и провальная сборка тест-проекта.
- [x] Шаг 2 (реализация): `ProjectReference` на `Shared.Docker`, `DockerNodeGateway`, `PlacementResolver`, `PortAlloc`, `ClusterClaims`, `Stage9Seams`.
- [x] Шаг 3 (зелёная фаза): сборка, отфильтрованная серия 14 юнитов, статические проверки.

## Результаты

### Шаг 1 — красная фаза

Созданы 3 файла с 14 юнитами (`PlacementResolverTests` — 3, `PortAllocTests` — 4,
`ClusterClaimsTests` — 7, включая фейки канала 3 и `IDockerEngine`).

Сборка: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-9 -p:NuGetAudit=false`
→ `EXIT=1`, 23 ошибки `CS0246`/`CS0234` о неопределённых `PlacementResolver`, `PortAlloc`,
`ClusterClaims`, `IInstanceEnvComposer`, `DataCluster.Shared.Docker`, `DockerEngineFactory`,
`ContainerSpec` и др. `dotnet test --no-build` не запускался (артефакт не собран).

Обход инфраструктуры (по `AGENTS.build.md`): кэш NuGet вынесен в `/tmp` и отключён аудит
из-за отказа доступа к `/Users/demakaev/.local/share/NuGet/http-cache`; код и бюджеты не менялись.
Лог: `/tmp/datacluster-stage9-checks/t3-red-build.log`.

### Шаг 2 — реализация

Аддитивно добавлен `ProjectReference` на `DataCluster.Shared.Docker` в
`src/DataCluster.S3Worker.Core/DataCluster.S3Worker.Core.csproj` и
`src/DataCluster.S3Worker.App/DataCluster.S3Worker.App.csproj` (библиотека `Shared.Docker` не менялась).

Созданы:

- `src/DataCluster.S3Worker.Core/DockerNodeGateway.cs` — `DockerEngineFactory` по `S3Worker:Docker:Hosts[]`,
  `ResolveContourNetworkAsync` (env `S3WORKER_DOCKER__CONTOURNETWORK` → `ContourNetwork` → инспект
  собственного контейнера `Networks[0]`, fail-fast при пустом списке), `EnsureNodeAsync`,
  `RecreateNodeAsync`, `RemoveNodeAsync` (404 = ок), `ListNodeObjectsAsync` (фильтр `s3w-<C>-` +
  метка `s3worker=<C>` по контейнерам и томам), `ProbeHealthAsync` (GET `http://<dns>:9000/healthz`),
  `InspectResourcesAsync`, `BusyPortsAsync`, `EngineFor`, `BuildSpec`. Контейнер `s3w-<C>-<I>`:
  `owns3:dev` (fail-fast с подсказкой `../OwnS3/deploy/build-image.sh`), `Hostname`/`NetworkAliases=[dns]`,
  `Ports=[]`, `VolumeName=s3w-<C>-<I>-data` → `/data`, `RestartPolicy="unless-stopped"`,
  `CpuCores`/`MemoryBytes` из канонических строк, `Labels` = `s3worker` + `s3worker.instance` +
  конфигурируемая тестовая метка; том создаётся 4-аргументной перегрузкой
  `EnsureVolumeAsync(name, "s3worker", cluster, ct)`.
- `src/DataCluster.S3Worker.Core/PlacementResolver.cs` — конъюнкция атрибутов `docker_host`
  по `Hosts[]`, least-loaded по `BusyPortsAsync().Count`, tie-break `Ordinal`,
  ноль кандидатов — transient-фейл.
- `src/DataCluster.S3Worker.Core/PortAlloc.cs` — `/s3worker/portalloc/<C>` =
  `{"<I>":{"dns":"s3w-<C>-<I>","s3":9000}}` под `/s3worker/locks/portalloc`
  (TTL 15 с по `since_unix`, как `LeaderElection`), закрепление put-if-absent,
  `EnsureAsync`/`GetDnsAsync`/`ClearAsync`.
- `src/DataCluster.S3Worker.Core/ClusterClaims.cs` — `/s3worker/claims/<C>` и
  `/s3worker/work/<C>` (`op`, `phase`, `updated_unix`, `instance`, `last_error?`),
  TTL 15 с, повторная сверка перед действием, `AcquireAsync`/`VerifyAsync`/`ReleaseAsync`/
  `WriteJournalAsync`, маскирование секретов в `last_error`.
- `src/DataCluster.S3Worker.Core/Stage9Seams.cs` — `IClusterSecretsProvider`,
  `IInstanceEnvComposer`, `IBucketProvisioner`, `IMeshGovernor` (реализации — Task 4).

### Шаг 3 — зелёная фаза

- Сборка: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-9 -p:NuGetAudit=false`
  → `EXIT=0`, `Предупреждений: 0`, `Ошибок: 0` (`/tmp/datacluster-stage9-checks/t3-green-build.log`).
- Отфильтрованная серия: `dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~PlacementResolverTests|FullyQualifiedName~PortAllocTests|FullyQualifiedName~ClusterClaimsTests"`
  → `EXIT=0`, `Failed: 0, Passed: 14, Skipped: 0, Total: 14` (`/tmp/datacluster-stage9-checks/t3-green-test.log`).
- Контрольный полный прогон того же проекта (без `--filter`): `EXIT=0`,
  `Failed: 0, Passed: 54, Skipped: 0, Total: 54` (40 после Task 8 + 14 Task 3;
  `/tmp/datacluster-stage9-checks/t3-full-test.log`).
- Статика (`/tmp/datacluster-stage9-checks/t3-static.log`):
  `grep -rn 'Shared.Etcd\|IEtcdGateway' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App` → пусто (`EXIT=1`);
  `DllImport`/`LibraryImport` → пусто (`EXIT=1`); `git diff --check` → `EXIT=0`;
  счётчики `[Fact]`: 3 + 4 + 7 = 14.

## Правки по ревью Task 3 (`review-task3.md`, N1–N3)

- **N1 (`ClusterClaims.cs`):** `SecretAssignmentRegex` допускает кавычки вокруг имени
  ключа и строкового значения (JSON-форма ответов Docker Engine API), замена сохранена
  по имени `${key}=[redacted]` — секреты маскируются, имена ключей и диагностика
  сохраняются; в `Journal_FormatAndLastErrorRedacted` добавлена проверка JSON-формы.
- **N2 (`DockerNodeGateway.cs`):** `EngineFor` кэширует `IDockerEngine` по паре
  `(Name, Endpoint)` под локом на время жизни шлюза; `DockerNodeGateway` реализует
  `IAsyncDisposable`, освобождает кэшированные движки и созданный им `HttpClient`
  (вне тика 5 с); инжектированные фабрика и `HttpClient` не освобождает.
  В `Docker_ObjectsFilteredByPrefixAndLabel` проверен `CreateCalls == 1`,
  в `Docker_HealthProbeUsesDns9000` — освобождение движка через `DisposeAsync`.
- **N3 (`PortAlloc.cs`):** перед каждой мутацией в `EnsureAsync` и `ClearAsync`
  выполняется `_claims.VerifyKeyAsync(ClusterClaims.PortAllocLockKey, …)` с отказом
  без записи при утрате владения; `ClearAsync` обёрнут тем же клэймом с его захватом
  и отзывом (добавлена перегрузка с `nowUnix`, исходная сигнатура сохранена).
  В `PortAllocTests` проверены блокировка `ClearAsync` при чужом клэйме и потеря
  владения между захватом и записью для `EnsureAsync`/`ClearAsync`.

Проверка правок (отдельные команды, полный вывод в `/tmp/datacluster-stage9-checks/t3-review-*.log`):

- Сборка: `EXIT=0`, `Предупреждений: 0`, `Ошибок: 0` (`t3-review-build.log`).
- Отфильтрованная серия 14 юнитов: `EXIT=0`, `Failed: 0, Passed: 14, Skipped: 0, Total: 14` (`t3-review-test.log`).
- Полный прогон проекта: `EXIT=0`, `Failed: 0, Passed: 54, Skipped: 0, Total: 54` (`t3-review-full-test.log`).
- Статика (`t3-review-static.log`): `Shared.Etcd|IEtcdGateway` и P/Invoke — пусто (`EXIT=1`),
  `[Fact]` 3 + 4 + 7 = 14, `git diff --check` → `EXIT=0`. `arch/`, `spec.md`, `plan.md`,
  Tasks 1/2/8 и `Shared.*` не менялись.

## Не проверено

- Живые Docker-сценарии и гейты §6 — за Task 7 (в данную задачу не входят).
- Регистрация новых типов в `Program.cs` и запуск процессов A/B/C — за Tasks 4–6.
