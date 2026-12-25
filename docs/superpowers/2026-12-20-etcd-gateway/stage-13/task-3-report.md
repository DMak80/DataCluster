# Этап 13, часть 2, задача 3 — отчёт исполнителя

- **Дата:** 2026-12-25
- **Ветка / worktree:** `feat-etcd-gateway`, `.worktrees/feat-etcd-gateway`
- **База:** `dec16ca` (часть 1 и этап 14 приняты; план части 2 принят ревью `review-2.md`, 0 замечаний)
- **Файловый скоуп (ровно 2 новых файла, ничего больше не менять):**
  - `src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeFixture.cs`
  - `src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeIntegrationTests.cs`
- **Артефакт отчёта:** настоящий файл, ведётся по мере выполнения

## Чек-лист шагов

- [x] Прочитать обязательные правила и план/ревью
- [x] Написать два новых файла задачи 3 (фикстура + 1 `[Fact]`)
- [x] Зафиксировать готовность файлов к прогону и остановиться до сигнала лида (задача 1 освободит тяжёлые прогоны)
- [x] По сигналу лида: Release-сборка (фон, лог `task3-*.log`)
- [x] По сигналу лида: прогон `LiveEtcdNodeIntegrationTests` `--no-build` (1 passed / 0 failed / 0 skipped, `EXIT=0`)
- [x] Телеметрия `/tmp/datacluster-adminpanel-it-dcadm-*`: `reason.txt=success`, логи обоих потоков, санитизированный inspect — снята до удаления
- [x] Зачистка: контейнер, тома `…-node-data`/`…-node-snapshots`, сеть прогона удалены; чужие не тронуты
- [x] Гигиена: `git diff --check`, grep-гейты по новым файлам
- [x] Правки по ревью части 2 (2 пункта Средняя в `LiveEtcdNodeFixture.cs`) и повторные проверки

## 1. Исходное состояние и прочитанные документы

Прочитаны до начала работы: `/Users/demakaev/ZCodeProject/AGENTS.base.md`,
`/Users/demakaev/ZCodeProject/TASKS.md`, `/Users/demakaev/ZCodeProject/TESTS.md`,
`/Users/demakaev/ZCodeProject/AGENTS.md`, `AGENTS.md` worktree,
`docs/superpowers/2026-12-20-etcd-gateway/stage-13/plan-2.md` (цель, §1.2, §2, §3, §4, §5),
`docs/superpowers/2026-12-20-etcd-gateway/stage-13/review-2.md` (вердикт: принимается, 0 замечаний).

Сверены исходники: `TestPki.cs`, `EtcdContainerFixture.cs`, `DiscoveryIntegrationTests.cs`,
`AdminPanelApiIntegrationTests.cs`, `PanelApiTestKit.cs`, `DiscoveryPoller.cs`,
`DiscoveryResponseParser.cs`, `WorkerTlsHandler.cs`, `PanelSettingsRefresher.cs`,
`SnapshotRefresher.cs`, `WorkersQuery.cs`, `Program.cs` (AdminPanel.Api),
`ApiModule.cs`, `AdminPanelKeysHandler.cs`, `EtcdNodeApiAuthMiddleware.cs`,
`TlsEndpoints.cs`, `DiscoveryHandler.cs`, `KeepaliveLoop.cs`, `ClaimStore.cs`,
`EtcdNodeLiveLeaderEnvironment.cs`, `EtcdMembershipEnvironment.cs:347–373`,
`EtcdNodeServicesEnvironment.cs:341–353`.

## 2. Реализация двух файлов

Созданы ровно два новых файла (статическая проверка по исходникам до запуска прогонов):

- `src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeFixture.cs`
  — `LiveEtcdNodeFixture : IAsyncLifetime` и `LivePanelFactory : WebApplicationFactory<Program>`:
  - `RunTag = "dcadm-" + Guid[..12]`, `ContainerName = RunTag + "-node"`,
    `NetworkName = "datacluster-test-" + RunTag`, `ArtifactsDir = "/tmp/datacluster-adminpanel-it-" + RunTag`,
    `NodeName = "node1-" + RunTag`, `InstallationId` = 4 lowercase hex (2 байта CSPRNG),
    `NodeIds = ["7f3c9a21b4e60d58","8f3c9a21b4e60d58","9f3c9a21b4e60d58"]`,
    `ManagedName(i) = $"etcd-node-{InstallationId}-{NodeIds[i]}"`.
  - Сертификаты `TestPki` (`GenerateCa`, `Issue` с `ServerAuth`/`ClientAuth`, `SelfSignedPanel`),
    канонический core SAN без статических `etcd-node-1..7`; динамические порты
    `ProbeFreeTcpPort` + `.WithPortBinding(EtcdPort, 2379)` / `.WithPortBinding(ApiPort, 8080)`;
    `AgentUrl = $"https://localhost:{ApiPort}"`, `EtcdEndpoint = $"http://127.0.0.1:{EtcdPort}"`;
    именованные тома `{NetworkName}-node-data` / `{NetworkName}-node-snapshots`; docker.sock не монтируется.
  - `InitializeAsync`: `WaitReadyAsync` 30×(3-с таймаут + 1 с), полный seed канонических ключей
    (`/settings/**`, `/workers/api_tls/{etcdnode,clients/adminpanel}`, `/etcd/config`,
    `/etcd/nodes/<16-hex>/{state,placed_on}`, `/etcd/nodes/used/<name>`, `/etcd/snapshots`),
    ожидание `/healthz` (30×1 с), `AuthUserAdd`/`AuthUserGrantRole`/`AuthEnable`,
    раздача пароля CN `etcdnode` (30×1 с), ожидание `"source":"etcd"` + `/etcd/api/{NodeName}` (30×1 с).
    Все вызовы `EtcdGateway` получают `ct = TestContext.Current.CancellationToken`.
  - `CreateApiClient` (проверка цепочки по `CaPem`, опциональный клиентский серт),
    `CreateAdminPanelApiClient`, `CreateEtcdNodeApiClient`, `StopAgentAsync`, `MarkFailed`.
  - `DisposeAsync`: телеметрия до удаления (логи обоих потоков, `docker inspect --format`
    только несекретных полей, `environment.txt` только имена/флаги, `reason.txt=success|failed`,
    `README-cleanup.txt` при падении); при успехе — own-only удаление контейнера/томов/сети
    и ассерт чистоты; при падении — окружение сохраняется. `[PHASE]` при фазе >60 с.
  - `LivePanelFactory`: входные точки и TLS из env-эквивалента, реальные
    `DiscoveryPoller`/`IDiscoveryStore`/`PanelSettingsRefresher`/`SnapshotRefresher`,
    `services.RemoveAll<IHostedService>()`; `EnsureRefreshedAsync` проверяет discovery и оба тика.
- `src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeIntegrationTests.cs`
  — 1 `[Fact]` `Panel_RealEtcdNode_DataViaApi_DiscoveryLive_Redaction_KeepsLastList`:
  login → 204; `/api/workers` (`workers[0].instances` с `instance`/`url`), `/api/etcd`
  (`members`/`endpoints`), `/api/overview`, `/api/workers/etcdnode/effective-config`
  (`"source":"etcd"`); POST `/api/admin-panel/keys` с `items.EnumerateArray().Should().HaveCount(2)` первым
  assertion и проверкой redaction декодированных `value_b64` (нет `key_pem`/`client_ca_key_pem`
  у серверного серта, есть у своего клиентского; сырой ответ не содержит `ServerKeyPem`/`CaKeyPem`);
  `StopAgentAsync` → `PollOnceAsync` неуспешен, `store.Current` сохранён; `catch → MarkFailed`.

Статические гейты по двум файлам (grep): нет `TODO/FIXME`, `Skip`, `Thread.Sleep`, `etcdctl`,
`ADMINPANEL_ETCD__ENDPOINTS`, старых имён/числовых ключей; `inspect` — только
`docker inspect --format` с несекретными полями.

**Готовность:** оба файла написаны до сигнала лида и не запускались параллельно с задачей 1;
результаты проверок после сигнала — в §3–§5.

## 3. Команды, счётчики, EXIT, пути логов

Env-префикс при каждой команде (не `export`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.
Каталог `/tmp/datacluster-stage13-checks/docker-config` и симлинк `cli-plugins` на `~/.docker/cli-plugins` подготовлены до прогонов.
Все команды запускались только в фоне (`run_in_background: true`), job id фиксировались, ожидание — `job_output` ≤30 с.

| # | Команда (job id) | Результат | Лог |
|---|---|---|---|
| 1 | `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release` (`bash-175b801db0b0498e`) | **0 Warning(s) / 3 Error(s), EXIT=1** — три ошибки компиляции в новых файлах | `/tmp/datacluster-stage13-checks/task3-build-release-attempt1.log` |
| 2 | та же команда после правок (`bash-bb6a4ed6ec5646dc`) | **Build succeeded, 0 Warning(s) / 0 Error(s), EXIT=0** | `/tmp/datacluster-stage13-checks/task3-build-release.log` |
| 3 | `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~LiveEtcdNodeIntegrationTests" --logger "console;verbosity=normal"` (`bash-212c2dc477e7425f`) | **Total tests: 1, Passed: 1, Failed: 0, Skipped: 0; тест `[974 ms]`, общий прогон 6,2463 с; EXIT=0** | `/tmp/datacluster-stage13-checks/task3-test.log` |
| 4 | снятие телеметрии/базового состояния (`bash-fd0f5ffbc9a84c67`) | каталог `/tmp/datacluster-adminpanel-it-dcadm-73fa5628db40` | `/tmp/datacluster-stage13-checks/task3-telemetry-inspect.log` |
| 5 | гигиена/зачистка/grep-гейты (`bash-9f0a10915be6439d`) | все проверки пройдены | `/tmp/datacluster-stage13-checks/task3-hygiene.log` |

Три ошибки компиляции в attempt 1 (исправлены только в двух новых файлах, бюджетов/существующих файлов не касались):
1. `LiveEtcdNodeFixture.cs`: `SnapshotRefresher` находится в `DataCluster.AdminPanel.Etcd` — добавлен `using`.
2. `LiveEtcdNodeIntegrationTests.cs`: `PanelPassword` — `const`, обращение через `LiveEtcdNodeFixture.PanelPassword`.
3. `LiveEtcdNodeIntegrationTests.cs`: `items` — `JsonElement`, заменено `items.Should().HaveCount(2)` на `items.EnumerateArray().Should().HaveCount(2)` (эквивалентный assertion, первым в шаге redaction).

Повторного прогона теста после зелёного не требовалось; красная фаза §4.3 не запускалась по заданию лида (цель — зелёный прогон 1/0/0 на готовой фикстуре).

## 4. Телеметрия и зачистка

Каталог прогона: `/tmp/datacluster-adminpanel-it-dcadm-73fa5628db40` (RunTag `dcadm-73fa5628db40`, контейнер `dcadm-73fa5628db40-node`, сеть `datacluster-test-dcadm-73fa5628db40`, динамические порты `62198`/`62199`).
Снято ДО удаления контейнера/томов/сети:
- `reason.txt` = `success`;
- `docker-logs.txt` = 67 786 байт, оба потока (`=== stdout ===` строка 1, `=== stderr ===` строка 786); в логах — настоящий etcd 3.5.21 (`node1-dcadm-73fa5628db40`), `etcd auth: пароль предложен`, `креды приняты`, `EtcdNode: конфигурация перечитана после auth`, `keepalive loop started: instance node1-dcadm-73fa5628db40`, `GET /api/discovery/nodes 200`;
- `docker-inspect-safe.txt` = 632 байт, только `State`/`NetworkSettings.Ports`/`HostConfig.RestartPolicy`/`Mounts`/`Name`/`Id` (без `Config.Env` и PEM);
- `environment.txt` (543 байт) — только имена env-переменных и `dockerSockMounted=false`, без значений;
- `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`, `docker-stop.txt`, `docker-rm.txt`, `docker-volume-rm.txt`.

Секреты: grep по всем файлам каталога не нашёл `PRIVATE KEY`, значений тестовых паролей или PEM; единственное совпадение по шаблону `ETCDNODE_API_TLS_KEY` — имя переменной в `environment.txt` (разрешённые имена/флаги без значений).

Зачистка (own-only, `AssertCleanup` в `DisposeAsync` + внешняя проверка):
- `docker ps -a --filter name=dcadm-73fa5628db40` — пусто;
- `docker network ls --filter name=datacluster-test-dcadm-73fa5628db40` — пусто (общие `bridge`/`host`/`none` не тронуты);
- `docker volume ls --filter name=datacluster-test-dcadm-73fa5628db40` — пусто, в т.ч. `…-node-data` и `…-node-snapshots` удалены;
- чужие контейнеры/сети/именованные тома не удалялись; анонимные dangling-тома не трогались.

## 5. Гигиена и границы диффа

- `git diff --check` → `EXIT=0`, пустой вывод.
- `git status --porcelain --untracked-files=all -- arch/ src/ frontend/ deploy/ docker/` — ровно 4 `??` новых файла задач 1 и 3 (плюс чужой ignored-проект `src/.idea/` не трогался), отслеживаемых изменений 0:
  - `LiveEtcdNodeFixture.cs`, `LiveEtcdNodeIntegrationTests.cs`,
  - `BootstrapPasswordLiveTests.cs`, `BootstrapSeedEnvironment.cs` (задача 1).
- grep запрещённых паттернов (`TODO|FIXME|Skip[[:space:]]*=|\[Fact\(Skip|Thread\.Sleep|etcdctl|ADMINPANEL_ETCD__ENDPOINTS`) по двум новым файлам — пусто, `EXIT=1`.
- grep старых имён/числовых ключей (`etcd-node-1"|etcd-node-1\.\.|etcd-node-<k>|/etcd/nodes/\{1\.\.3\}|/etcd/nodes/[0-9]+/state|newK|NextNumber|append-only`) — пусто, `EXIT=1`.
- grep `inspect` — только комментарий и `docker inspect --format` с несекретными полями; полный inspect не сохраняется.
- `NUGET_PACKAGES`/`RestoreConfigFile`, P/Invoke, новые NuGet-пакеты, правки `.csproj`/бюджетов/production/канона — не применялись.

## 6. Отклонения, обходы, непроверенное

- Отклонения от `plan-2.md` §4 по смыслу проверок нет; три точечные правки компиляции описаны в §3 (иначе сборка недостижима): добавлен `using DataCluster.AdminPanel.Etcd`, `const`-поле использовано через имя типа, `items.Should().HaveCount(2)` → `items.EnumerateArray().Should().HaveCount(2)` (`JsonElement` не имеет `HaveCount`).
- Тест зелёный с первого живой прогона (после исправления компиляции), красная фаза §4.3 не запускалась по заданию лида; assertions не ослаблены.
- Обходы NuGet/Docker (`/tmp`-конфиги, офлайн-restore, ретегирование образов) не потребовались.
- Не проверено в задаче 3: полная интеграционная серия `AdminPanel.IntegrationTests` (12/0/0), `DataCluster.E2ePrepare`, семь юнит-серий, E2e-приёмка панели — относятся к общим гейтам части 2 / части 3 (лид).

## 7. Итог

Задача 3 выполнена: 2 новых файла, Release-сборка `0 Warning(s) / 0 Error(s)`, `LiveEtcdNodeIntegrationTests` — **1 passed / 0 failed / 0 skipped, `EXIT=0`**; телеметрия `/tmp/datacluster-adminpanel-it-dcadm-73fa5628db40` снята до удаления (`reason.txt=success`, логи обоих потоков, санитизированный inspect), собственные контейнер/тома/сеть удалены, `git diff --check` чист. Коммиты не делались.

## 8. Правки по ревью части 2 (`stage-13/review-2.md`, 2 пункта Средняя)

Правки точечные, только в `LiveEtcdNodeFixture.cs`; assertions, бюджеты и логика теста не менялись; коммиты не делались.

1. **Пункт 1 (`InitializeAsync`, former :161–177):** весь запуск контура обёрнут в `try { … } catch { _failed = true; throw; }`. При падении инициализации `DisposeAsync` теперь пишет `reason.txt=failed`, снимает телеметрию до удаления и сохраняет контейнер/тома/сеть для разбора (вместо прежнего `reason.txt=success` и удаления).
2. **Пункт 2 (`Phase`, former :544–550):** удалён fire-and-forget `_ = CaptureArtifactsAsync(...)`; введён `await PhaseAsync(name, sw)` во всех трёх точках вызова (`InitializeAsync` ×2, `DisposeAsync` ×1). `CaptureArtifactsAsync(string reason, bool writeReason = true)` вызывается из `PhaseAsync` с `writeReason: false`; `[PHASE]`-метка пишется в `phases.log` отдельно, `reason.txt` не перезаписывается, гонки с teardown нет. Паттерн приведён к `BootstrapSeedEnvironment.cs:234–238,306–316`.

Повторные проверки (все команды — фон, `run_in_background: true`, job id фиксировались, `job_output` wait ≤30 с, env-префикс при каждой команде, полные логи):

| Команда (job id) | Результат | Лог |
|---|---|---|
| `git diff --check` (`bash-55ae76b474814fed`) | `GIT_DIFF_CHECK_EXIT=0`, пустой вывод | `/tmp/datacluster-stage13-checks/task3-review-fix-git-check.log` |
| `dotnet build src/DataCluster.slnx -c Release` (`bash-55ae76b474814fed`, отменён `job_kill`) | restore завис на `api.nuget.org` после 1-го проекта ≈3 мин; повторён с `--no-restore` | `/tmp/datacluster-stage13-checks/task3-review-fix-build.log` |
| `dotnet build src/DataCluster.slnx -c Release --no-restore` (`bash-2bd07f3f89aa4155`) | **Build succeeded, 0 Warning(s) / 0 Error(s), EXIT=0** | `/tmp/datacluster-stage13-checks/task3-review-fix-build.log` |
| `dotnet test … -c Release --no-build --filter "FullyQualifiedName~LiveEtcdNodeIntegrationTests" --logger "console;verbosity=normal"` (`bash-524a115f24f44681`) | **Total tests: 1, Passed: 1, Failed: 0, Skipped: 0; тест `[1 s]`, общий прогон 9,8592 с; EXIT=0** | `/tmp/datacluster-stage13-checks/task3-review-fix-test.log` |
| снятие телеметрии/зачистки (`bash-524a115f24f44681`) | `reason.txt=success`, логи обоих потоков, санитизированный inspect, без секретов; собственные объекты удалены | `/tmp/datacluster-stage13-checks/task3-review-fix-telemetry.log` |

Телеметрия повторного прогона: `/tmp/datacluster-adminpanel-it-dcadm-c6461bdc8b55` (`reason.txt=success`, `docker-logs.txt` 79 850 байт с `=== stdout ===`/`=== stderr ===`, `docker-inspect-safe.txt` 632 байт без `Config.Env`, `phases.log` отсутствует — медленных фаз >60 с не было; grep по артефактам: `NO_SECRETS_FOUND`). `docker ps -a`/`network ls`/`volume ls` по имени `dcadm-c6461bdc8b55` / `datacluster-test-dcadm-c6461bdc8b55` — пусто, чужие объекты не тронуты.

Обход: из-за зависания NuGet restore на внешнем `api.nuget.org` сборка выполнена с `--no-restore` на уже сохранённых `obj/project.assets.json` (файлы репозитория, версии пакетов и `/tmp`-конфиги не менялись); гейт пройден честно (`0/0`, `EXIT=0`).

Непроверенное: ветка падения `InitializeAsync` (`reason.txt=failed`) и ветка медленной фазы `>60 с` (`phases.log`) не вызывались искусственно на зелёном прогоне — проверены чтением кода по аналогии с `BootstrapSeedEnvironment.cs`; полная серия `AdminPanel.IntegrationTests` (12/0/0) и общие гейты части 2 — за лидом/ревьюером `agent-20`.
