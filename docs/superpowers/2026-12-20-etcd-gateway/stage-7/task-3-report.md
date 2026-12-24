# Этап 7 — Задача 3 (живые интеграционные тесты: инжект env сервиса и политика контейнеров): отчёт исполнителя

- **Дата:** 2026-12-24
- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **Задание:** только «Задача 3» из `stage-7/plan.md` (`EtcdNodeServicesEnvironment.cs` — DTO `HostConfig`/`RestartPolicy`; `ManagedServicesLiveTests.cs` — `using` + ассерт `unless-stopped` + новый живой тест `Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv`; `SingleLeaderTests.cs` — ассерт политики managed-узла в цикле); собственные красная/зелёная фазы, `DataCluster.E2ePrepare`; коммит не делается.
- **Логи команд:** `/tmp/datacluster-stage7-checks/` (полные выводы и коды возврата) и `/tmp/datacluster-stage7-task3-*.log`.

## Чек-лист

- [x] Прочитаны правила и план (`AGENTS.base.md`, `AGENTS.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`, `stage-7/plan.md`, задача 3).
- [x] Каркас отчёта создан до правок и до дорогих действий.
- [x] Подготовка каталога артефактов `/tmp/datacluster-stage7-checks/docker-config` (симлинк `cli-plugins`).
- [x] Проверка исходного состояния: HEAD/ветка/`git status`, локальный образ `datacluster/etcdnode:dev` (собран до задач 1–2 — для красной фазы).
- [x] Красная фаза: правки тестов внесены, сборка тестового проекта Release отдельной командой, `dotnet test --no-build` с фильтром — 2 failed / 0 passed, `EXIT=1` (таймаут инжекта env; `unless-stopped` у managed-узла).
- [x] Зелёная фаза: Release-сборка `src/DataCluster.slnx` (0 ошибок / 0 предупреждений), `DataCluster.E2ePrepare` (три образа, `[PHASE]` с таймингом, обход `NUGET_PACKAGES` в `/tmp`), тесты `--no-build`: `ManagedServicesLiveTests` 7/0/0, `ApiTlsLiveTests` 6/0/0, `SingleLeaderTests` 2/0/0.
- [x] Телеметрия и зачистка после серий (контейнеры/сети/тома/`/tmp`-артефакты).
- [x] Grep-проверки плана, `git diff --check`, границы диффа; итог и непроверенное зафиксированы.

## Исходное состояние

Лог: `/tmp/datacluster-stage7-task3-initial-state.log` (`EXIT=0`); подготовка каталогов — `/tmp/datacluster-stage7-task3-prep.log`.

- HEAD: `ce5df114a95e2845f473d7c2e55a503db348db5e` — «Этап 7, задача 2: код-ревью — принимается, замечаний нет» (задачи 0–2 этапа 7 уже закоммичены: `184b7a9`, `db155ba`, `c3a2e5a`, `ce5df11` и др.).
- Ветка: `feat-etcd-gateway`. `git status --short` до правок: только чужой untracked `src/.idea/` и созданный каркас этого отчёта.
- Предыдущие запуски задачи 3 ничего не оставили: отчёта `task-3-report.md` в дереве не было, правок тестовых файлов задачи 3 нет (`git diff` пуст).
- Docker 29.10.2 доступен через `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`; в `docker ps -a` только чужие `some-postgres`/`some-redis` (не трогаются).
- Локальный образ `datacluster/etcdnode:dev` — `sha256:2100306019bc…`, создан `2026-12-24 14:18:38 MSK` (до коммитов задач 1–2 `14:43`/`14:54`), т.е. содержит код базы `b81e26c` без задач 1–2 — пригоден для красной фазы. Прочие образы: `datacluster/adminpanel:dev` `8ea04a088511`, `datacluster/startup-panel:dev` `fbb50de0caf5` (от приёмки этапа 6).
- Подготовлены `/tmp/datacluster-stage7-checks/docker-config` (симлинк `cli-plugins` → `~/.docker/cli-plugins`) и каталоги NuGet-кэшей `/tmp/datacluster-stage7-checks/nuget-{http-cache,plugins-cache,scratch}`.
- Env-префикс при самой команде (не `export`): `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

## Красная фаза

Правки тестов внесены до зелёной фазы; производственный код задач 1–2 уже в HEAD, но локальный образ `datacluster/etcdnode:dev` — старый (`2100306019bc`, до задач 1–2), поэтому живой контур работает на коде базы `b81e26c`.

### Сборка тестов (отдельная команда, фон)

Команда (полный лог `/tmp/datacluster-stage7-checks/red-task3-build.log`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release
```
Факты: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

### Тесты (отдельная команда, `--no-build`, фон)

Команда (полный лог `/tmp/datacluster-stage7-checks/red-task3-live.log`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~ManagedServicesLiveTests.Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv|FullyQualifiedName~SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim"
```
Результат: `Failed! - Failed: 2, Passed: 0, Skipped: 0, Total: 2, Duration: 50 s`, `EXIT=1` — ровно ожидаемая красная фаза:
1. `ManagedServicesLiveTests.Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv` — `System.TimeoutException : injected client cert/key/CA env in service container was not reached within 30 s` (строки 68/94 `ManagedServicesLiveTests.cs`; в env контейнера старого образа инжекта нет).
2. `SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim` — `Expected restartPolicy to be one of {"", "no"} because managed etcd-node-2 must have no docker restart policy (06-node-supervision.md §5), but found "unless-stopped".` (строка 79 `SingleLeaderTests.cs`; старый образ ставит `unless-stopped`).

Наблюдение: тест стартовал (контейнеры `etcdn-svc-1cb85635-node1..3`, `-foreign`, `-svc-inject` поднялись в течение ~15 с), финальная строка прогона получена; teardown фикстур снял телеметрию и удалил свои контейнеры/сети/тома.

### Зачистка/телеметрия после красной серии

Лог `/tmp/datacluster-stage7-checks/red-task3-after-cleanup.log`: `docker ps -a` — только чужие `some-postgres`/`some-redis` и `testcontainers-ryuk-e92f3a8a…` (собственные контейнеры прогона удалены); сети — только `bridge`/`host`/`none`; томов `etcdn-svc-*`/`etcdn-it-*` нет. Телеметрия снята до удаления: `/tmp/datacluster-etcdn-services-1cb85635/` (inspect/log `node1..3`, `-foreign`) и `/tmp/datacluster-etcdl-it-0e25e75e/`. Артефакт красного лога сохранён как `/tmp/datacluster-stage7-checks/red-task3-live.log`.

## Правки по файлам

1. `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs` — в `DockerInspectDto` добавлено `public DockerHostConfigDto HostConfig { get; set; } = new();`; после `DockerInspectDto` добавлены `DockerHostConfigDto` (`RestartPolicy`) и `DockerRestartPolicyDto` (`Name`). Остальные методы/teardown/сценарии не менялись.
2. `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` — добавлены `using DataCluster.EtcdNode.Core.Services;` и `using DataCluster.EtcdNode.Core.Tls;`; в `Leader_CreatesAndStartsService` после ассерта `SCENARIO={name}` добавлено `inspect.HostConfig.RestartPolicy.Name.Should().Be("unless-stopped", "managed service policy is preserved (06-node-supervision.md §5)");`; после него добавлен факт `Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv` по плану (сервис `api-client=true`, поллинг `PollUntilAsync` 30 с: клиентский серт/ключ из `/workers/api_tls/clients/<name>` и `client_ca_pem` серверного ключа `/workers/api_tls/etcdnode` совпадают с env контейнера по именам `ServiceClientEnv.ClientCert/ClientKey/ClientCa(name)`; затем `InspectServiceAsync` — `SCENARIO` и `RestartPolicy.Name == "unless-stopped"`; `finally` — `CleanupScenarioAsync("inject")`).
3. `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs` — в цикле по `managedKs` после проверок портов добавлена проверка `HostConfig.RestartPolicy.Name` ∈ `{"", "no"}` через `BeOneOf(new[] { "", "no" }, ...)`; существующая строка external-теста (`BeOneOf("", "no", ...)`) не менялась.

Продовый код и прочие файлы не менялись; реализация производства задач 1–2 уже в HEAD (`184b7a9`, `db155ba`).

## Зелёная фаза

### Release-сборка решения (отдельная команда, фон)

Команда (полный лог `/tmp/datacluster-stage7-checks/task3-build-release.log`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release
```
Факты: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

### DataCluster.E2ePrepare

Первая попытка (команда §5 плана литерально, фон, полный лог `/tmp/datacluster-stage7-checks/task3-e2eprepare-attempt1.log`): `EXIT=134`; `dotnet publish EtcdNode.App -r linux-arm64 --self-contained` завершился с кодом 1 — лог publish `/tmp/datacluster-e2e-static-process-fallback-52625-etcdnode-publish.log`:
```
/usr/local/share/dotnet/sdk/11.0.100/NuGet.targets(200,5): error : Access to the path '/Users/demakaev/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0' is denied. [...] Operation not permitted
```
(в `~/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/` есть только 10.0.13–10.0.15; запись в домашний кэш вне разрешённой области). Это тот же инфраструктурный случай, что в этапе 6 (задача 4/5 отчёта этапа 6).

**Инфраструктурный обход (AGENTS.md «Недоступны … не хватает прав»):** к команде `DataCluster.E2ePrepare` добавлен `NUGET_PACKAGES=/tmp/datacluster-stage7-checks/nuget-packages` — кэш пакетов .NET 11 перенесён в `/tmp` копированием из `/tmp/datacluster-stage6-checks/nuget-packages` (лог `/tmp/datacluster-stage7-checks/task3-nuget-packages-copy.log`); версии пакетов и файлы репозитория не менялись. Остальные env-переменные — литерально при самой команде.

Повторная попытка (фон, полный лог `/tmp/datacluster-stage7-checks/task3-e2eprepare.log`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch NUGET_PACKAGES=/tmp/datacluster-stage7-checks/nuget-packages DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release
```
Факты из лога: три образа собраны на хосте из publish-артефактов с `[PHASE]`-таймингом — `datacluster/etcdnode:dev` (publish 9 с + docker 5 с), `datacluster/startup-panel:dev` (publish 5 с + docker 5 с), `datacluster/adminpanel:dev` (npm ci 2 с, SPA build 2 с, publish 6 с, docker 20 с); service probe image уже присутствовал; `[PHASE] e2e-prepare: done in 53 s — tests can be run`, `EXIT=0`.

### Тесты `--no-build`

После `E2ePrepare` образы: `datacluster/etcdnode:dev` `2efa792a6603` (15:09:32), `datacluster/startup-panel:dev` `b2d97735cc26` (15:09:42), `datacluster/adminpanel:dev` `2f739502d428` (15:10:12) — лог `/tmp/datacluster-stage7-checks/task3-images-after-e2eprepare.log`. Каждая серия — отдельная фоновая команда с env-префиксом при самой команде, `--no-build`, полный вывод в свой лог с `EXIT=$?`; следующая серия запускалась только после финальной строки и проверки зачистки предыдущей.

| # | Команда (`dotnet test ...`) | Лог | Результат | EXIT |
|---|---|---|---|---|
| 1 | `... -c Release --no-build --filter "FullyQualifiedName~ManagedServicesLiveTests"` | `task3-managed-services.log` | `Passed! - Failed: 0, Passed: 7, Skipped: 0, Total: 7, Duration: 13 s` | 0 |
| 2 | `... -c Release --no-build --filter "FullyQualifiedName~ApiTlsLiveTests"` | `task3-api-tls.log` | `Passed! - Failed: 0, Passed: 6, Skipped: 0, Total: 6, Duration: 13 s` | 0 |
| 3 | `... -c Release --no-build --filter "FullyQualifiedName~SingleLeaderTests"` | `task3-single-leader.log` | `Passed! - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 18 s` | 0 |

После серии `ApiTlsLiveTests` (лог `/tmp/datacluster-stage7-checks/task3-after-api-tls.log`): собственных контейнеров/сетей/томов нет (только чужие `some-postgres`/`some-redis` и `testcontainers-ryuk-d1808f6d…`); телеметрия `/tmp/datacluster-etcdn-services-4a1731b0/` (включая `-svc-issue`, `-svc-foreign-api`).

После серии `ManagedServicesLiveTests` (лог `/tmp/datacluster-stage7-checks/task3-after-managed-services.log`): собственных контейнеров/сетей/томов прогона нет (в `docker ps -a` — только чужие `some-postgres`/`some-redis` и `testcontainers-ryuk-d6eff946…`); телеметрия снята: `/tmp/datacluster-etcdn-services-a09adbc6/` (inspect/log `node1..3`, `-foreign`).

После серии `SingleLeaderTests` (лог `/tmp/datacluster-stage7-checks/task3-after-single-leader.log`): собственных контейнеров/сетей/томов нет (только чужие `some-postgres`/`some-redis` и `testcontainers-ryuk-e13c541c…`); телеметрия `/tmp/datacluster-etcdl-it-80599363/` (`node1..3.log`). Финальная проверка через ~5 с (`/tmp/datacluster-stage7-checks/task3-final-docker-state.log`): в `docker ps -a` только чужие `some-postgres`/`some-redis` (ryuk завершился сам); сети — только `bridge`/`host`/`none`; томов проекта нет; все 5 каталогов телеметрии прогонов задачи 3 на месте (8/8/12/3/3 файла).

## Проверки и границы диффа

Все проверки — фоном, полный лог `/tmp/datacluster-stage7-checks/task3-verify-checks.log` (`EXIT=0`):

- `grep -n 'HostConfig' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs` — DTO: строка 642 `public DockerHostConfigDto HostConfig { get; set; } = new();`, строка 645 `public sealed class DockerHostConfigDto`.
- `grep -n 'Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` — 1 совпадение (строка 55).
- `grep -n 'RestartPolicy.Name' src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs` — 2 (строки 78 и 160: новая проверка в цикле managed-узлов и существующая строка external-теста, не менялась).
- `grep -n 'RestartPolicy.Name' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` — 2 (строки 44 и 90: в `Leader_CreatesAndStartsService` и в новом тесте). Итого по интеграционным тестам 4 совпадения.
- `git diff --check` — вывод пуст, `diff_check_exit=0`.
- `git status --short`: `M` — три тестовых файла (`EtcdNodeServicesEnvironment.cs`, `ManagedServicesLiveTests.cs`, `SingleLeaderTests.cs`), `??` — этот отчёт и чужой `src/.idea/` (не трогался). Продовый код, `ApiTlsLiveTests.cs`, `EtcdNodeEnvironment.cs`, `EtcdNodeLiveLeaderEnvironment.cs`, фикстуры этапов 3–5, `arch/`, `deploy/`, `docker/` не менялись.
- `git diff --stat`: `3 files changed, 63 insertions(+)`; `git diff --name-status` — ровно три пути из списка «Файлы» задачи 3.
- Сводка логов: `task3-managed-services.log` — `Passed! - Failed: 0, Passed: 7, Skipped: 0, Total: 7`; `task3-api-tls.log` — `6/0/0`; `task3-single-leader.log` — `2/0/0`; `red-task3-live.log` — `Failed! - Failed: 2, Passed: 0, Skipped: 0, Total: 2`; `EXIT=0` у зелёных и сборки/подготовки, `EXIT=1` у красного прогона. Скипов нет.
- В логах узлов зелёного `ManagedServicesLiveTests` (`/tmp/datacluster-etcdn-services-a09adbc6/*.log`) предупреждений `operation=client-cert-read`/`client-ca-read` и ошибок инжекта нет.
- Бюджеты/таймауты не менялись (`PollUntilAsync` — существующий дедлайн 30 с; `Options.cs` не менялся); `DataCluster.E2ePrepare` пересобрал образы на хосте из publish-артефактов (`[PHASE]`-тайминги в логе).

## Итог и непроверенное

**Итог задачи 3:** выполнена целиком по плану.
- Правки: только три тестовых файла из плана (+ отчёт): DTO `HostConfig`/`RestartPolicy` в `EtcdNodeServicesEnvironment.cs`; `using` + ассерт `unless-stopped` в `Leader_CreatesAndStartsService` + новый живой тест `Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv` в `ManagedServicesLiveTests.cs`; ассерт политики managed-узлов в цикле `SingleLeaderTests.cs`.
- Красная фаза (старый образ `2100306019bc` без задач 1–2): сборка тестов Release `EXIT=0`; `dotnet test --no-build` по фильтру — `Failed: 2, Passed: 0, Skipped: 0, Total: 2`, `EXIT=1` — таймаут инжекта env `injected client cert/key/CA env in service container was not reached within 30 s` и `Expected restartPolicy to be one of {"", "no"} … but found "unless-stopped"` для `etcd-node-2`.
- Зелёная фаза: Release-сборка `src/DataCluster.slnx` — 0 ошибок / 0 предупреждений, `EXIT=0`; `DataCluster.E2ePrepare` (обход `NUGET_PACKAGES` в `/tmp`) — три образа (`etcdnode:dev` `2efa792a6603`, `startup-panel:dev` `b2d97735cc26`, `adminpanel:dev` `2f739502d428`), `[PHASE]` с таймингами, `done in 53 s`, `EXIT=0`; `ManagedServicesLiveTests` — 7 passed / 0 failed / 0 skipped; `ApiTlsLiveTests` — 6/0/0; `SingleLeaderTests` — 2/0/0; все `EXIT=0`, скипов нет.
- Живой инжект подтверждён: контейнер сервиса `api-client=true` получил `ETCDN_SVC_<TAG>_SVC_INJECT_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` с фактическими PEM из etcd; managed-сервис — `unless-stopped`; managed-узлы EtcdNode — без docker restart-политики (`"no"`/`""`). Зачистка и телеметрия после каждой серии подтверждены; остатков контейнеров/сетей/томов нет. Коммит не делался (по указанию лида).

**Непроверенное (в рамках задачи 3 не запускалось):**
- Полная интеграционная серия EtcdNode (93 теста) — по плану выполняется в задаче 4 после свежих Release-сборки/`E2ePrepare` (повторный гейт); здесь запускались только три фильтра задачи 3 (7 + 6 + 2 = 15 тестов).
- Прочие юнит-серии и приёмочный прогон панели — вне задачи 3 (гейты задачи 4).
- Образ `datacluster/etcdnode:dev` пересобран в рамках задачи 3; при последующих задачах этапа (задача 4) его нужно пересобирать заново под актуальный HEAD.
- Инфраструктурное отклонение: `DataCluster.E2ePrepare` потребовал `NUGET_PACKAGES=/tmp/datacluster-stage7-checks/nuget-packages` из-за прав на `~/.nuget/packages/.../microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` (первая попытка `EXIT=134`, лог `task3-e2eprepare-attempt1.log`); после обхода гейт фактически прошёл (`EXIT=0`, три образа). Файлы репозитория и версии пакетов не менялись.
