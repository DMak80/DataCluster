# Этап 7 — Задача 4 (сквозная сверка, гейты и зачистка): отчёт исполнителя

- **Дата:** 2026-12-24
- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **Задание:** только «Задача 4» из `stage-7/plan.md` (§5 «Задача 4», §6 «Проверки (гейты)»): сквозные гейты этапа 7 — границы диффа, grep-гейты, Release-сборка, все юнит-серии, `DataCluster.E2ePrepare`, полная интеграционная серия EtcdNode на свежем Release, сверка счётчиков, зачистка и телеметрия. Код не меняется, коммит не делается; единственный изменённый файл — этот отчёт.
- **Логи команд:** `/tmp/datacluster-stage7-checks/gate-*.log` (полные выводы и `EXIT=` в последней строке), вспомогательные — `/tmp/datacluster-stage7-checks/task4-*.log`.
- **Env-префикс при самой команде (не `export`):** `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

## Чек-лист

- [ ] Прочитаны правила и план (`AGENTS.base.md`, `AGENTS.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`, `stage-7/plan.md` §5 задача 4, §6).
- [ ] Каркас отчёта создан до дорогих действий.
- [ ] Исходное состояние зафиксировано (HEAD/ветка/`git status`, `/tmp`, docker).
- [ ] Подготовка каталога артефактов `/tmp/datacluster-stage7-checks/docker-config` (симлинк `cli-plugins`).
- [x] Шаг 1: сверка канон ↔ код чтением (grep-гейты §6 п.2).
- [x] §6 п.1: границы диффа (`git diff --name-status b81e26c -- arch/ src/ deploy/ docker/` — 42 пути из-за этапа 6; фактическая база этапа 7 `9ffaacd` — ровно 22 пути; docs stage-7; чужие области пусты).
- [x] §6 п.3: Release-сборка `dotnet build src/DataCluster.slnx -c Release` — 0 ошибок / 0 предупреждений, `EXIT=0`.
- [x] §6 п.4: юнит-серии `--no-build` (7 серий, счётчики 126/511/70/82/28/96/111, все `EXIT=0`, Skipped: 0).
- [x] §6 п.5: `DataCluster.E2ePrepare` (три образа, `[PHASE]` с таймингом, `EXIT=0`).
- [x] §6 п.6: полная интеграционная серия EtcdNode `--no-build` — **ПРОВАЛ**: `Failed: 1, Passed: 92, Skipped: 0, Total: 93`, `EXIT=1`; упал `RemovingDeclaration_KeepsServiceAndClientCert` (анализ ниже; не перезапускался, код не менялся, лид уведомлён).
- [x] §6 п.7: телеметрия и зачистка после серии (контейнеры/сети/именованные тома прогона удалены; телеметрия снята).
- [x] §6 п.8: бюджеты не менялись (`Options.cs` пусто).
- [x] §6 п.9: скипы/секреты/TODO — grep-проверки (скипов 0; секреты/TODO не найдены).
- [x] `git status --short` и `git diff --check`; итог и непроверенное зафиксированы.

## Исходное состояние

Лог: `/tmp/datacluster-stage7-checks/task4-initial-state.log` (`EXIT=0`); история — `/tmp/datacluster-stage7-checks/task4-history.log` (`EXIT=0`).

- HEAD на старте: `bb46050` «Этап 7, задача 3: код-ревью — принимается, замечаний нет»; ветка `feat-etcd-gateway`.
- `git status --short` до создания отчёта: только чужой untracked `src/.idea/` (не трогается). Отчёт `stage-7/task-4-report.md` создан первым действием (каркас/чек-лист до дорогих действий).
- Каталог артефактов `/tmp/datacluster-stage7-checks/` уже подготовлен задачей 3: `docker-config/cli-plugins` → `~/.docker/cli-plugins`, кэши `nuget-http-cache`/`nuget-plugins-cache`/`nuget-scratch`, а также `nuget-packages` (обход прав `~/.nuget/packages` из задачи 3, см. §6 п.5).
- История: `b81e26c` — база этапа 7 в плане, но после неё в ветку вошёл этап 6 (коммиты `e3674d5`…`9ffaacd`, принят `9ffaacd`), затем этап 7 (`04fc144` — родитель `9ffaacd`). Поэтому `git diff b81e26c` включает и этап 6 (см. раздел границ).

## Шаг 1. Сверка канон ↔ код и grep-гейты (§6 п.2)

Полный лог: `/tmp/datacluster-stage7-checks/gate-grep-canon-code.log` (`SCRIPT_EXIT=0`). Сверено чтением:

- `arch/etcdnode/01-agent.md` §2 ↔ `ServiceClientEnvReader`/`ManagedServiceProcess`: фраза «серты сервисов читают только лидерские процессы EtcdNode — `f-api-tls` … и `e-services` (инжект в env контейнера сервиса с `api-client=true` …)» на строке 63; `ManagedServiceProcess` вызывает `ServiceClientEnvReader.ReadAsync` только в лидерском процессе (`ProcessServiceAsync`, строка 107); `Program.cs:264–271` передаёт `IEtcdGateway` и `localEndpoints`.
- `arch/etcdnode/processes/e-services.md` §3–§5 ↔ `ManagedServiceProcess`/`ServiceDecision`/`Program.cs`: `ReadAsync` читает TLS-тройку только при `ApiClient` и настройки `adminpanel` независимо от него; тройка инжектируется целиком при валидной PEM-паре и валидном `client_ca_pem`; ошибки/отсутствие — warning без значений, без исключения, повтор на следующем тике; `ServiceDecision.Decide(..., injectedEnv)` пропускает перекрытые декларативные ключи, требует актуальные инжектированные значения, при несовпадении добавляет `injected-env`; `ManagedServiceProcess.Spec` кладёт `declaration.Env`, затем перекрывает инжектом.
- `arch/adminpanel/01-architecture.md` §8 ↔ `ServiceClientEnv`/`ManagedServiceProcessTests`: шесть имён — `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` (строятся через `Prefix`, литералов `ADMINPANEL_API__TLS` в `ServiceClientEnv.cs` нет) и `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY` (константы строк 16–18); пометок «вопрос 8.1/8.2» нет.
- `arch/etcdnode/00-etcd-contract.md` §7 ↔ чтение `/settings/adminpanel/**` (`ServiceClientEnvReader.ReadAdminPanelSettingsAsync`: `SettingsKeys.AdminPanelPasswordHash/AdminPanelTlsCert/AdminPanelTlsKey`).
- `arch/etcdnode/06-node-supervision.md` §5 ↔ `EtcdNodeDriver.cs` (строка 129 — единственное `RestartPolicy: "no"`; `grep -n 'RestartPolicy'` даёт только строку 129), `ManagedServiceProcess.cs` (`RestartPolicy: "unless-stopped"` — 1 вхождение, строка 175), `DockerEngine.cs` (`spec.RestartPolicy ?? "unless-stopped"` — строка 1013), `SeedSpecBuilder.cs` (2 вхождения `RestartPolicy: "no"` — строки 143 и 164, оба `BuildSpec`), `deploy/etcd/docker-compose.yml` (нет `restart:`), `BuildServiceBody` (без `RestartPolicy`; тест Swarm `Template.RestartPolicy == null` — в юнит-серии).

Факты grep-гейтов:
- `grep 'серты сервисов агент не читает' arch/etcdnode/01-agent.md` — пусто (`EXIT=1`); `grep 'серты сервисов читают только лидерские процессы'` — 1 (строка 63).
- `grep` шести имён в `arch/adminpanel/01-architecture.md` — все 6 (строки 52–53, 70, 84, 108–110); `grep 'вопрос 8\.1\|вопрос 8\.2'` по `adminpanel/01` и `02` — пусто (`EXIT=1`).
- `grep 'injected-env\|ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY' arch/etcdnode/processes/e-services.md` — все (строки 82–84, 102, 130).
- `EtcdNodeDriver.cs` `RestartPolicy: "no"` — 1 (129); `SeedSpecBuilder.cs` — 2 (143, 164); `deploy/etcd/docker-compose.yml` `restart:` — пусто (`EXIT=1`); `ManagedServiceProcess.cs` `RestartPolicy: "unless-stopped"` — 1 (175); `EtcdNodeDriver.cs` `RestartPolicy` — только строка 129.
- `ServiceClientEnv.cs` `_API__TLS__CLIENT_` — 3 метода (24, 27, 30); литералов `ADMINPANEL_API__TLS` — нет (`EXIT=1`); константы настроек — 3 (16–18); `ServiceDecision.cs` `injected-env` — 1 (58).
- `Program.cs` `new ManagedServiceProcess` — строки 264–271, есть `IEtcdGateway` (269) и `localEndpoints` (270).
- `EtcdNodeServicesEnvironment.cs` `HostConfig` — DTO (642, 645); `Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv` — 1 (строка 55); `SingleLeaderTests.cs` `RestartPolicy.Name` — 2 (78, 160); `ManagedServicesLiveTests.cs` `RestartPolicy.Name` — 2 (44, 90); итого 4.
- `DockerEngine.cs` `spec.RestartPolicy ?? "unless-stopped"` — строка 1013.

## §6 п.1. Границы диффа

Логи: `/tmp/datacluster-stage7-checks/gate-boundaries.log` (`SCRIPT_EXIT=0`) и `/tmp/datacluster-stage7-checks/gate-boundaries-stage6base.log` (`SCRIPT_EXIT=0`).

- Команда плана `git diff --name-status b81e26c -- arch/ src/ deploy/ docker/` даёт **42 пути**: 22 пути этапа 7 из §6 п.1 плюс 20 путей этапа 6 (`arch/etcdnode/07-api.md`, `08-operability.md`, `09-api-sections.md`, `ApiModule.cs`, `EtcdApiMetrics.cs`, `Operations/AdminPanelClusterHandler.cs`, `AdminPanelKeyPolicy.cs`, `AdminPanelKeysHandler.cs`, `EtcdGateway.cs`, `Kv.cs`, 4 интеграционных `Api/*` теста, 5 юнит-тестов `App/*`, `EtcdGatewayTests.cs`), потому что `b81e26c` — общая база до коммитов этапа 6 (`git log b81e26c..HEAD`: этап 6 `e3674d5`…`9ffaacd`, затем этап 7 `04fc144` — родитель `9ffaacd`). Устаревшая база плана — расхождение плана, не дефект кода этапа 7.
- Фактическая база этапа 7 `9ffaacd` (принятый этап 6, родитель первого коммита задачи 0 `04fc144`): `git diff --name-status 9ffaacd -- arch/ src/ deploy/ docker/` — **ровно 22 пути (M/A)**, состав и статусы совпадают со списком §6 п.1 построчно (6 `arch/**`, `deploy/etcd/docker-compose.yml`, 16 `src/**`/тестовых путей; `ServiceClientEnv.cs` и `SeedSpecBuilderTests.cs` — `A`).
- `git diff --name-only 9ffaacd -- src/DataCluster.AdminPanel.* src/DataCluster.EtcdNode.App/Api src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs src/DataCluster.EtcdNode.Core/Etcd/ServiceCatalog.cs src/DataCluster.EtcdNode.App/Options.cs docker src/tests/DataCluster.Shared.Docker.UnitTests` — пусто.
- `git diff --name-only 9ffaacd -- src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryHandlerTests.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs` — пусто. (Против `b81e26c` те же проверки дают изменения этапа 6, не этапа 7.)
- `git diff --name-status 9ffaacd -- docs/superpowers/2026-12-20-etcd-gateway/stage-7`: `plan.md`, `review.md`, `task-0-report.md`…`task-3-report.md` — `A`; плюс текущий untracked `task-4-report.md` (этот отчёт). Чужой `src/.idea/` не трогался.
- `git diff --check` и `git diff --check 9ffaacd` — пусто, `EXIT=0`. `git diff b81e26c -- src/DataCluster.EtcdNode.App/Options.cs` и `9ffaacd` — пусто.
- Итог: границы этапа 7 соблюдены (22 пути); отклонение счётчика команды плана объяснено базой `b81e26c` до этапа 6.

## §6 п.3. Release-сборка

Команда (фон, полный лог `/tmp/datacluster-stage7-checks/gate-build-release.log`, 44 строки):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage7-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-build-release.log
```
Факты из лога: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`. Обход `/tmp` не потребовался (restore штатный).

## §6 п.4. Юнит-серии (`--no-build`)

Семь отдельных команд `dotnet test <csproj> -c Release --no-build` выполнены последовательно в фоне (15:18:13–15:19:07 MSK); у каждой свой лог `/tmp/datacluster-stage7-checks/gate-unit-<name>.log` с `EXIT=$?` в последней строке; env-префикс (`NUGET_HTTP_CACHE_PATH=… NUGET_PLUGINS_CACHE_PATH=… NUGET_SCRATCH=… DOCKER_CONFIG=… DOCKER_HOST=…`) передан при самой команде (не `export`). Сводка — `/tmp/datacluster-stage7-checks/task4-unit-summary.log` (`EXIT=0`), прогресс — `task4-unit-progress.log`.

| Серия | Лог | Строка результата | EXIT |
|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | `gate-unit-DataCluster.Shared.Etcd.UnitTests.log` | `Passed! - Failed: 0, Passed: 126, Skipped: 0, Total: 126, Duration: 931 ms` | 0 |
| `DataCluster.EtcdNode.UnitTests` | `gate-unit-DataCluster.EtcdNode.UnitTests.log` | `Passed! - Failed: 0, Passed: 511, Skipped: 0, Total: 511, Duration: 18 s` | 0 |
| `DataCluster.Shared.Core.UnitTests` | `gate-unit-DataCluster.Shared.Core.UnitTests.log` | `Passed! - Failed: 0, Passed: 70, Skipped: 0, Total: 70, Duration: 8 s` | 0 |
| `DataCluster.Shared.Docker.UnitTests` | `gate-unit-DataCluster.Shared.Docker.UnitTests.log` | `Passed! - Failed: 0, Passed: 82, Skipped: 0, Total: 82, Duration: 2 s` | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | `gate-unit-DataCluster.Shared.Metrics.UnitTests.log` | `Passed! - Failed: 0, Passed: 28, Skipped: 0, Total: 28, Duration: 175 ms` | 0 |
| `DataCluster.AdminPanel.UnitTests` | `gate-unit-DataCluster.AdminPanel.UnitTests.log` | `Passed! - Failed: 0, Passed: 96, Skipped: 0, Total: 96, Duration: 2 s` | 0 |
| `DataCluster.StartupPanel.UnitTests` | `gate-unit-DataCluster.StartupPanel.UnitTests.log` | `Passed! - Failed: 0, Passed: 111, Skipped: 0, Total: 111, Duration: 10 s` | 0 |

Счётчики совпали с ожидаемыми (126 / 511 / 70 / 82 / 28 / 96 / 111); в каждом логе ровно одна строка `Passed!`, `Failed: 0`, `Skipped: 0`, `Passed = Total`; строк `Failed!`/`Passed!` с иными числами нет (`grep -nE '^(Passed|Failed)!' gate-unit-*.log` — 7 строк, по одной на лог); `grep -nE 'Failed!|error |Error Message|\[FAIL\]'` — пусто (`grep_exit=1`); все `EXIT=0`. Скипов нет. Сборка не запускалась (`--no-build`).

## §6 п.5. `DataCluster.E2ePrepare`

Команда (фон, полный лог `/tmp/datacluster-stage7-checks/gate-e2eprepare.log`, 16 строк):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch NUGET_PACKAGES=/tmp/datacluster-stage7-checks/nuget-packages DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage7-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-e2eprepare.log
```
Факты из лога: `[PHASE]` с таймингами — `datacluster/etcdnode:dev` (publish 7 с + docker 5 с), `datacluster/startup-panel:dev` (publish 4 с + docker 5 с), `datacluster/adminpanel:dev` (npm ci 2 с, SPA build 2 с, publish 6 с, docker 18 с); service probe image `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` уже присутствовал; `[PHASE] e2e-prepare: done in 49 s — tests can be run`, `EXIT=0`. Три образа пересобраны на хосте из publish-артефактов на свежем HEAD.

**Инфраструктурный обход (AGENTS.md «Недоступны … не хватает прав»):** добавлен `NUGET_PACKAGES=/tmp/datacluster-stage7-checks/nuget-packages` — кэш пакетов .NET 11 в `/tmp` (подготовлен в задаче 3 копированием из `/tmp/datacluster-stage6-checks/nuget-packages`, лог `task3-nuget-packages-copy.log`), потому что запись в `~/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` запрещена (в задаче 3 первая попытка без обхода дала `EXIT=134` с `Access to the path … is denied`, лог `task3-e2eprepare-attempt1.log`). Версии пакетов и файлы репозитория не менялись; остальные env-переменные — литерально при команде.

## §6 п.6. Интеграционная серия EtcdNode (`--no-build`)

Команда (фон, полный лог `/tmp/datacluster-stage7-checks/gate-integration-etcdnode.log`, 17 строк):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-integration-etcdnode.log
```
**Результат — ПРОВАЛ гейта:** `Failed!  - Failed:     1, Passed:    92, Skipped:     0, Total:    93, Duration: 4 m 25 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=1`. Сводка — `task4-integration-summary.log`. Ожидалось 93 passed / 0 failed / 0 skipped. Новый живой тест задачи 3 и остальные 92 теста прошли (в логе единственный `[FAIL]` — существующий `RemovingDeclaration_KeepsServiceAndClientCert`); скипов 0.

### Упавший тест и анализ без перезапуска

- Тест: `DataCluster.EtcdNode.IntegrationTests.Services.ManagedServicesLiveTests.RemovingDeclaration_KeepsServiceAndClientCert` (строки 220–250 `ManagedServicesLiveTests.cs`; тест существовал на базе этапа 6, задача 3 его не меняла — см. `task4-failure-analysis-context.log`).
- Ошибка: `Expected containerAfterDelete.State.Running to be True because declaration removal is not a destructive action, but found False.` — строка 243 (`InspectServiceAsync(name)` сразу после `DeleteServiceDeclarationAsync`, без поллинга), стек до `finally` строки 248; длительность 2 с, `[xUnit.net 00:02:42.98]`.
- Телеметрия серии: новые каталоги `/tmp/datacluster-etcdn-services-55a6776a/` (12 файлов: inspect/log `node1..3`, `-foreign`, `-svc-foreign-api`, `-svc-valid-tick-1`), `/tmp/datacluster-etcdn-it-6efbcb28/` (3), `/tmp/datacluster-etcdl-it-21382504/` (3), `/tmp/datacluster-etcds-it-da9850c2/` (1); сняты teardown'ом до удаления (см. `task4-after-diff.log`, `task4-final-checks.log`).
- Логи узла-лидера (`/tmp/datacluster-etcdn-services-55a6776a/etcdn-svc-55a6776a-node1.log`; лидер — node1, строка 293 `etcdnode leadership acquired: etcdn-svc-55a6776a-node1`):
  - строка 4366: `service=etcdn-svc-55a6776a-svc-removal state=ABSENT` — первый тик e-services по новой декларации `removal`;
  - строка 4376: `warn: … ManagedServiceProcess … service=etcdn-svc-55a6776a-svc-removal operation=client-cert-read reason=/workers/api_tls/clients/etcdn-svc-55a6776a-svc-removal is missing` — на этом тике контейнер создаётся **без** клиентского серта (api-tls-фаза этого же тика прошла до появления декларации; декларация пишется несколькими `put` — гонка с тиком лидера);
  - больше строк `svc-removal`/`injected-env`/`operation=` по этому сценарию в логах node1–node3 нет (`task4-failure-analysis-services.log`, `task4-failure-analysis-tls.log`); в логе node1 нет других `warn/fail/crit` в окне 4300–4700 кроме этой строки (`task4-failure-analysis-more.log`), т.е. docker-отказ отсутствует.
- Механизм: на следующем тике лидера `f-api-tls` выпускает клиентский серт (тест ждёт его появления в etcd — строки 231–236), затем `e-services` по новому правилу задачи 2 видит доступный материал и отсутствие инжектированного env → `ServiceDecision` `DRIFTED` с причиной `injected-env` → `Replace` (`remove force` → `create` → `start`, `ManagedServiceProcess.cs:123–133`). Тест после `DeleteServiceDeclarationAsync` сразу вызывает `InspectServiceAsync` (строка 239) и попал в окно замены: контейнер уже создан, но ещё не запущен → `State.Running == false` (строка 243). На базе этапа 6 такого `Replace` не было, поэтому тест был стабилен; это гонка существующего теста, проявившаяся из-за нового поведения `injected-env` (задача 2), а не флак рантайма. Косвенно подтверждается тем, что в том же прогоне у сценария `inject` предупреждения `client-cert-read … is missing` нет (строка 4204 только `state=ABSENT`), а у `removal` — есть.
- Согласно заданию и правилам: код/тесты не менялись, упавший тест **не перезапускался** (повтор — только после анализа и согласия; анализ завершён), лид уведомлён сообщением. Это дефект/гонка теста (либо требует ожидания стабильного состояния контейнера после выпуска серта), решение — за лидом; гейт §6 п.6 считается проваленным.
- Наблюдение: во время серии в `docker ps` появлялись контейнеры со случайными именами (`condescending_brattain`, `upbeat_kowalevski`, `sad_perlman`, `clever_mcclintock`, `silly_ride`) — к завершению серии они удалены; в `docker ps -a` после серии только чужие `some-postgres`/`some-redis` и кратковременно `testcontainers-ryuk-…` (завершился сам). Исходные снимки docker до/после — `task4-before-integration.log`, `task4-after-integration-docker.log`.

## §6 п.7. Телеметрия и зачистка

- До серии: `task4-before-integration.log` — образы после `E2ePrepare` (`datacluster/etcdnode:dev` `sha256:70bee9764a00…` 12:19:31Z, `datacluster/startup-panel:dev` `sha256:95a74d07f22c…` 12:19:40Z, `datacluster/adminpanel:dev` `sha256:166e3339374b…` 12:20:08Z), контейнеры только `some-postgres`/`some-redis`, сети `bridge/host/none`, 237 томов (накопленные анонимные), список `/tmp/datacluster-etcd*` до прогона.
- После серии (`task4-after-integration-docker.log`, `task4-final-checks.log`): `docker ps -a` — только чужие `some-postgres`/`some-redis` (ryuk завершился); `docker network ls` — только `bridge`/`host`/`none`; `docker volume ls` — нет ни одного именованного тома прогона (`grep -E 'etcdn|etcd-node|etcds-|etcdl-|svc-'` — пусто, `grep_exit=1`). Собственные контейнеры/сети/именованные тома фикстур удалены teardown'ом.
- Телеметрия снята до удаления: новые каталоги `/tmp/datacluster-etcdn-it-6efbcb28/` (3 файла), `/tmp/datacluster-etcdl-it-21382504/` (3), `/tmp/datacluster-etcds-it-da9850c2/` (1), `/tmp/datacluster-etcdn-services-55a6776a/` (12); см. `task4-after-diff.log` (diff списков до/после) и `task4-final-checks.log`.
- Наблюдение по анонимным томам: в снимке после серии на 2 анонимных тома больше (`9320133b…`, `de018da8…`, `com.docker.volume.anonymous`, созданы 12:24:35Z), ещё один анонимный том появился позже при неизменных контейнерах/сетях (239→240); они не привязаны к контейнерам/томам телеметрии (`task4-volume-grep.log` — пусто), не имеют меток/имён прогона и принадлежат общему docker-хосту; чужие/неатрибутируемые объекты не трогались. Именованных остатков прогона нет.
- Падение сценария: контейнеры/тома/сети сохранены не были — фикстура выполнила свой teardown в `finally` (и это правильно для чистоты хоста); для разбора остались телеметрия и полный лог теста.

## §6 п.8–9. Бюджеты, скипы, секреты, TODO

Лог проверок: `/tmp/datacluster-stage7-checks/task4-grep-checks.log` (`SCRIPT_EXIT=0`).

- Бюджеты: `git diff b81e26c -- src/DataCluster.EtcdNode.App/Options.cs` и `git diff 9ffaacd -- …Options.cs` — пусто (0 строк); `Options.cs:85` — `ScanIntervalSec … = 5`, `Options.cs:91` — `NodeBootSec … = 100` (не менялись); `Program.cs:103` — `AddHttpClient("etcd", c => c.Timeout = TimeSpan.FromSeconds(7.5))`; `EtcdNodeServicesEnvironment.cs:405` — `PollUntilAsync` deadline `AddSeconds(30)` (не менялся). Бюджеты не менялись.
- Скипы: во всех 7 юнит-логах и логе интеграции `Skipped: 0`; строк `Failed!`/`Passed!` с иными числами нет. В интеграционном логе одна строка `Failed!  - Failed:     1, Passed:    92, Skipped:     0, Total:    93` (провал зафиксирован).
- `grep -rn 'ETCDNODE_ETCD_PASSWORD' src/` — пусто (`EXIT=1`).
- `git diff b81e26c -- src | grep -E '^\+.*(TODO|FIXME)'` — пусто (`EXIT=1`); по `9ffaacd` — тоже пусто.
- Логирование секретов: `ServiceClientEnv.cs` — единственный `LogWarning` (строка 151) с шаблоном `"service={Name} operation={Operation} reason={Reason}"`; `ManagedServiceProcess.cs` — `LogWarning`/`LogInformation` логируют только `{Name}`, `{Operation}`, `{Reason}`/`{Message}` (`mode`, `state=ABSENT`, ошибки docker/gateway); значения `cert_pem`/`key_pem`/`client_ca_pem`/`passwordHash`/TLS-серта/ключа панели не логируются.
- `git diff --check` и `git diff --check 9ffaacd` — пусто, `EXIT=0`; `git status --short` — только untracked этот отчёт `?? docs/superpowers/2026-12-20-etcd-gateway/stage-7/task-4-report.md` и чужой `?? src/.idea/` (не трогался); HEAD `bb46050`, ветка `feat-etcd-gateway`.

## Итог и непроверенное

**Итог задачи 4:** гейт этапа 7 **не пройден** — один тест интеграционной серии упал; остальные проверки зелёные. Код/тесты не менялись; единственный изменённый файл — этот отчёт (`task-4-report.md`), коммит не делался.

- Release-сборка `src/DataCluster.slnx -c Release`: `EXIT=0`, 0 ошибок / 0 предупреждений.
- Юнит-серии `--no-build`: Shared.Etcd 126/0/0, EtcdNode 511/0/0, Shared.Core 70/0/0, Shared.Docker 82/0/0, Shared.Metrics 28/0/0, AdminPanel 96/0/0, StartupPanel 111/0/0 — все счётчики совпали, все `EXIT=0`.
- `DataCluster.E2ePrepare`: три образа пересобраны на хосте с `[PHASE]`-таймингом, `done in 49 s`, `EXIT=0` (обход `NUGET_PACKAGES` в `/tmp` зафиксирован).
- Интеграционная серия EtcdNode `--no-build`: **93 total, 92 passed, 1 failed, 0 skipped, `EXIT=1`** — `ManagedServicesLiveTests.RemovingDeclaration_KeepsServiceAndClientCert` (гонка: контейнер `api-client=true` создан без серта на первом тике, затем на следующем тике пересоздан по `injected-env`; тест инспектирует контейнер в окне replace и видит `Running=false`). Анализ выполнен по логам/телеметрии без перезапуска; лид уведомлён; требуется решение лида (правка теста/ожидания — задача вне задачи 4; код не менялся).
- Границы: фактическая база этапа 7 `9ffaacd` — ровно 22 пути §6 п.1; команда плана от `b81e26c` даёт 42 пути, потому что в ветке после `b81e26c` вошёл принятый этап 6 (20 путей); это устаревшая база плана, не выход за границы этапа 7. Чужие области (AdminPanel, Api, ApiTlsProcess, ServiceCatalog, Options, docker, Shared.Docker тесты, ApiTlsProcessTests, DiscoveryHandlerTests, IntegrationTests/Api, EtcdNodeEnvironment) относительно `9ffaacd` не менялись.
- Зачистка: контейнеры, сети и именованные тома прогона удалены; телеметрия снята в 4 новых каталогах `/tmp/datacluster-etcd*`; именованных остатков нет. Анонимные тома общего docker-хоста не атрибутируются прогону и не трогались.
- Grep-гейты канона/кода, бюджеты, секреты, TODO — все соответствуют плану.

**Непроверенное / не выполнялось:**
- Повторный запуск интеграционной серии или упавшего теста — запрещён без согласия пользователя (не выполнялся).
- Исправление гонки теста/поведения `injected-env` — вне задачи 4 (задача 4 только фиксирует результат; правок кода нет).
- Приёмочный прогон стартовой панели (этап 13) и прочие вне гейта задачи 4 прогоны — не выполнялись.
