# Этап 8 — задача 3: отчёт исполнителя

- Ветка: `feat-etcd-gateway`, worktree: `.worktrees/feat-etcd-gateway`.
- Задание: выполнить только «Задачу 3» из `stage-8/plan.md` — сквозная сверка,
  гейты §6 (Release-сборка, все юнит-серии, `DataCluster.E2ePrepare` — три
  образа, интеграционная серия EtcdNode, сокращённый приёмочный прогон
  стартовой панели этапа 8), зачистка/телеметрия, отчёт.
- Вход: HEAD ветки `cb90e02` (задачи 0–2 этапа 8 приняты, коммиты `e158364`,
  `51c9ad7`, `10523d0`, `919272f`, `a038dda`), чужой untracked `src/.idea/` не
  трогается; код/канон не меняются; коммит не делается — его делает лид.
- Артефакты и логи: `/tmp/datacluster-stage8-checks/` (приёмочный прогон —
  `/tmp/datacluster-stage8-checks/accept/`).

## План работы (чек-лист)

- [x] Шаг 1: проверки §6 п.1–2 — границы диффа, неизменность чужих областей,
      `git diff --check`, grep канона/кода/секретов/TODO.
- [x] Шаг 2: Release-сборка `src/DataCluster.slnx` (§6 п.3) — 0 ошибок,
      0 предупреждений, `EXIT=0`; юнит-серии `--no-build` (§6 п.4) —
      Shared.Etcd 126, EtcdNode 511, Shared.Core 70, Shared.Docker 82,
      Shared.Metrics 28, AdminPanel 96, StartupPanel 131; `Failed: 0`,
      `Skipped: 0`, `EXIT=0`.
- [x] Шаг 3: `DataCluster.E2ePrepare` (§6 п.5) — три образа
      (`etcdnode`, `startup-panel`, `adminpanel`), `[PHASE]`-тайминги,
      `EXIT=0` (попытка 1 упала по правам на `~/.nuget/packages`; выполнен
      инфраструктурный обход через `/tmp` по AGENTS.md, попытка 2 зелёная).
- [x] Шаг 4: интеграционная серия EtcdNode `--no-build` (§6 п.6) — 93/0/0,
      `EXIT=0`, телеметрия и зачистка (после серии удалены два анонимных тома,
      созданных контейнером-сиротой прогона; список томов совпал с исходным).
- [x] Шаг 5: сокращённый приёмочный прогон стартовой панели этапа 8
      (§6 п.7): 7.1 предусловие чистого docker-хоста → compose up; 7.2
      доступность панели, UI-поле `etcd-password`; 7.3 PUT/GET
      `etcdPassword`; 7.4 export `etcdPassword` в `settings.json` и штатный
      отказ импорта без `tls/` (400); 7.5 штатный отказ `tls-settings` при
      пустом `etcdPassword` (JSON-разбор `detail`); 7.6 телеметрия
      (логи/inspect до удаления), self-stop, down, проверка отсутствия
      остатков.
- [x] Шаг 6: итог в отчёте, непроверенное, изменённые файлы (ожидается только
      отчёт).

## 1. Исходное состояние

- `git status --short` (`/tmp/datacluster-stage8-checks/precheck.log`, `gate-boundaries.log`): только чужой untracked `src/.idea/` (до создания отчёта); HEAD ветки — `cb90e02` («Этап 8, задача 2: код-ревью — принимается, замечаний нет»), история: `cb90e02`, `a038dda`, `919272f`, `10523d0`, `b72a85f`, `51c9ad7`, `e158364`, `bf23885`. Задачи 0–2 этапа 8 приняты, коммит не делается.
- Окружение: docker-сокет `/Users/demakaev/.docker/run/docker.sock` существует (использован `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`), `~/.docker/cli-plugins` существует; созданы `/tmp/datacluster-stage8-checks/docker-config/cli-plugins` (симлинк) и `/tmp/datacluster-stage8-checks/accept/`. Обход через `/tmp` (offline NuGet и т.п.) на момент старта не требовался; если появится — фиксируется ниже.
- Прочитаны обязательные правила и `stage-8/plan.md` (задача 3, §6, §7), образец отчёта — `stage-8/task-2-report.md`.

## 2. Гейт §6 п.1 — границы диффа

Логи: `/tmp/datacluster-stage8-checks/gate-boundaries.log` (полный вывод), `/tmp/datacluster-stage8-checks/precheck.log` (исходное состояние). База: `BASE=64ca91d4f87ab471070ec4d807f64cfc75c63706`.

Команды и результаты:
- `git diff --name-status $BASE -- arch/ src/ deploy/ docker/` — `EXIT=0`, ровно **19** строк (M/A):
  - `M arch/startup-panel/04-tls-zip.md`
  - `M src/DataCluster.StartupPanel.Api/Program.cs`
  - `M src/DataCluster.StartupPanel.Api/wwwroot/index.html`
  - `M src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`
  - `M src/DataCluster.StartupPanel.Core/StartupParameters.cs`
  - `M src/DataCluster.StartupPanel.Core/StartupParametersStore.cs`
  - `A src/DataCluster.StartupPanel.Core/Tls/BootstrapTlsPackage.cs`
  - `M src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs`
  - `M src/tests/DataCluster.StartupPanel.UnitTests/AdminPanelRepairTests.cs`
  - `A src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs`
  - `M src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj`
  - `A src/tests/DataCluster.StartupPanel.UnitTests/EtcdPasswordTests.cs`
  - `M src/tests/DataCluster.StartupPanel.UnitTests/PanelReadyTests.cs`
  - `M src/tests/DataCluster.StartupPanel.UnitTests/SeedEnvTests.cs`
  - `M src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs`
  - `A src/tests/DataCluster.StartupPanel.UnitTests/StartupPanelApiTests.cs`
  - `M src/tests/DataCluster.StartupPanel.UnitTests/StartupParametersDefaultsTests.cs`
  - `M src/tests/DataCluster.StartupPanel.UnitTests/StartupZipCodecTests.cs`
  - `M src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs`
  Состав совпадает с ожидаемым списком §6 п.1 (19 путей, статусы M/A совпадают).
- `git diff --name-status $BASE -- docs/superpowers/2026-12-20-etcd-gateway/stage-8` — `EXIT=0`: `A plan.md`, `A review.md`, `A task-0-report.md`, `A task-1-report.md`, `A task-2-report.md`. На момент проверки `task-3-report.md` (этот отчёт) — untracked (`??` в `git status --short`); других путей в `stage-8` нет. `stage-6/`, `stage-7/`, `src/.idea/` не трогались и в diff не входят.
- `git diff --name-only $BASE -- src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs src/DataCluster.StartupPanel.Core/Zip/StartupZipCodec.cs src/DataCluster.StartupPanel.Core/PasswordHasher.cs src/DataCluster.StartupPanel.Core/StartupDefaults.cs src/DataCluster.StartupPanel.Core/State/StepIds.cs src/DataCluster.AdminPanel.* src/DataCluster.EtcdNode.* src/DataCluster.Shared.* deploy docker` — пусто, `EXIT=0`.
- `git diff --name-only $BASE -- arch/etcdnode arch/adminpanel` — пусто, `EXIT=0`.
- `git diff --check` — без вывода, `EXIT=0`; дополнительно `git diff --check $BASE` (по закоммиченным правкам этапа) — без вывода, `EXIT=0`.
- `git status --short` — `?? docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-3-report.md`, `?? src/.idea/`; чужие файлы не трогались.

## 3. Гейт §6 п.2 — канон и код (grep)

Полный вывод: `/tmp/datacluster-stage8-checks/gate-grep.log`. Все проверки выполнены в worktree.

- `grep -n 'вопрос 8\.4\|вопрос 8\.5' arch/startup-panel/04-tls-zip.md` — пусто, `EXIT=1` (ожидание: пусто).
- `grep -n 'datacluster-bootstrap-ca\|RSA 4096, самоподписанный, срок 1 день\|RSA 2048, срок 1 день\|BootstrapCaCertPem\|etcdPassword.*открытом тексте' arch/startup-panel/04-tls-zip.md` — `EXIT=0`, найдены все 5 признаков: строка 20 (`datacluster-bootstrap-ca`, `RSA 4096, самоподписанный, срок 1 день`), строка 21 (`RSA 2048, срок 1 день`), строка 39 (`BootstrapCaCertPem`), строка 61 (`etcdPassword` в открытом тексте).
- `grep -n 'EtcdPassword' src/DataCluster.StartupPanel.Core/StartupParameters.cs` — 1 вхождение (`27: public string EtcdPassword { get; set; } = string.Empty;`), `EXIT=0` — 1 свойство.
- `grep -n 'пароль etcd обязателен' src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — 1 вхождение (`271`), `EXIT=0`.
- `grep -n 'etcd-password\|etcdPassword' src/DataCluster.StartupPanel.Api/wwwroot/index.html` — 4 вхождения, `EXIT=0`: label `etcd-password` (107), input `id="etcd-password" type="password"` (108), load `$('etcd-password').value = p.etcdPassword ?? ''` (268), save `etcdPassword: $('etcd-password').value` (278).
- `grep -n 'BootstrapCaCn\|GenerateBootstrap\|BootstrapDays' src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs` — `EXIT=0`: `BootstrapCaCn` (19), `BootstrapDays` (20), `GenerateBootstrap()` (95), использования на 99/103.
- `grep -n 'Bootstrap' src/DataCluster.StartupPanel.Core/StartupParametersStore.cs` — `EXIT=0`: `_bootstrap` (13), `Bootstrap` (61), `SetBootstrap` (73), `ClearBootstrap` (83) — свойство/методы.
- `grep -n 'ClearBootstrap\|SetBootstrap' src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — 2 вызова, `EXIT=0`: `_store.ClearBootstrap()` (63), `_store.SetBootstrap(TlsGenerator.GenerateBootstrap())` (283).
- `grep -rn 'ETCDNODE_BOOTSTRAP_CA_PEM\|ETCDNODE_ETCD_PASSWORD' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'` — пусто, `EXIT=1` (env seed StartupPanel не тронут, этап 9).
- `grep -n 'ETCDNODE_ETCD_PASSWORD' arch/startup-panel/04-tls-zip.md` — пусто, `EXIT=1`.
- `grep -rn 'EtcdPassword' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'` — только свойство `StartupParameters.cs:27` и проверка `StartupOrchestrator.cs:270` (+ само сообщение на 271), `EXIT=0`; логирования значения нет (UI-вхождения `etcdPassword` в `index.html` — только load/save/id, см. выше).
- `grep -n 'public partial class Program' src/DataCluster.StartupPanel.Api/Program.cs` — 1 (`153`), `EXIT=0`.
- `grep -n 'EtcdPassword' src/tests/DataCluster.StartupPanel.UnitTests/PanelReadyTests.cs` — `EXIT=0`: `Valid` (9) и тесты (59, 79, 89) + изменения параметров (62, 100).
- `grep -n 'EtcdPassword' src/tests/DataCluster.StartupPanel.UnitTests/StartupZipCodecTests.cs` — `EXIT=0`: 3 новых теста `Export_SettingsJson_ContainsEtcdPassword` (64), `Roundtrip_KeepsEtcdPassword` (72), `Import_ArchiveWithoutEtcdPassword_DefaultsToEmpty` (81) + проверки.
- `grep -n 'GenerateBootstrap' src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs` — `EXIT=0`: 4 теста (144, 163, 183, 195).
- `grep -n 'Bootstrap' src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs` — `EXIT=0`: 5 тестов (26, 47, 65, 82, 103), включая `TlsSettings_ImportMode_StillGeneratesFreshBootstrap` (103).
- `grep -n 'HappyPath_CompletesWithAllStepsOk' -A 8 src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs` — `EXIT=0`, ожидание 12 шагов не изменилось (`55: ...HaveCount(12)`).
- `git diff $BASE -- src | grep -E '^\+.*(TODO|FIXME)'` — пусто, `EXIT=1`.
- Итог §6 п.1–2: все проверки соответствуют ожиданиям плана.

## 4. Гейт §6 п.3 — Release-сборка

Команда (env-префикс литерально при команде; полный лог в файле):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage8-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-build-release.log
```

Результат (`/tmp/datacluster-stage8-checks/gate-build-release.log`, 31 строка):
- `Сборка успешно завершена.`
- `Предупреждений: 0`, `Ошибок: 0`.
- `EXIT=0`.
- Собраны все проекты решения (включая `DataCluster.Shared.*`, `DataCluster.EtcdNode.*`, `DataCluster.StartupPanel.Core`/`Api`/`UnitTests`, `DataCluster.AdminPanel.*`, `DataCluster.E2ePrepare`, `DataCluster.EtcdNode.IntegrationTests`); время сборки 5.27 с (инкрементальная Release-сборка, без изменений кода после задач 1–2).

## 5. Гейт §6 п.4 — юнит-серии (`--no-build`)

Все 7 серий запущены после Release-сборки отдельными командами с `--no-build` (последовательно, каждая в своём фоновом задании-скрипте; env-префикс литерально при каждой команде; полный вывод каждой — в свой лог). Шаблон команды:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test <проект>.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-unit-<имя>.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-<имя>.log
```

Фактические результаты (полные логи — `/tmp/datacluster-stage8-checks/gate-unit-*.log`, по 5 строк каждый; во всех ровно одна строка `Passed!` с `Failed: 0`, `Skipped: 0`, `Passed = Total`, `EXIT=0`):
| Проект | Лог | Результат |
|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | `gate-unit-DataCluster.Shared.Etcd.UnitTests.log` | `Passed: 126, Failed: 0, Skipped: 0, Total: 126`, Duration 932 ms, `EXIT=0` |
| `DataCluster.EtcdNode.UnitTests` | `gate-unit-DataCluster.EtcdNode.UnitTests.log` | `Passed: 511, Failed: 0, Skipped: 0, Total: 511`, Duration 19 s, `EXIT=0` |
| `DataCluster.Shared.Core.UnitTests` | `gate-unit-DataCluster.Shared.Core.UnitTests.log` | `Passed: 70, Failed: 0, Skipped: 0, Total: 70`, Duration 8 s, `EXIT=0` |
| `DataCluster.Shared.Docker.UnitTests` | `gate-unit-DataCluster.Shared.Docker.UnitTests.log` | `Passed: 82, Failed: 0, Skipped: 0, Total: 82`, Duration 2 s, `EXIT=0` |
| `DataCluster.Shared.Metrics.UnitTests` | `gate-unit-DataCluster.Shared.Metrics.UnitTests.log` | `Passed: 28, Failed: 0, Skipped: 0, Total: 28`, Duration 182 ms, `EXIT=0` |
| `DataCluster.AdminPanel.UnitTests` | `gate-unit-DataCluster.AdminPanel.UnitTests.log` | `Passed: 96, Failed: 0, Skipped: 0, Total: 96`, Duration 2 s, `EXIT=0` |
| `DataCluster.StartupPanel.UnitTests` | `gate-unit-DataCluster.StartupPanel.UnitTests.log` | `Passed: 131, Failed: 0, Skipped: 0, Total: 131`, Duration 18 s, `EXIT=0` |

Счётчики совпадают с ожидаемыми §6 п.4 (126/511/70/82/28/96/131); `Failed`/`Skipped`/`Failed!`-строк нет. Цикл `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage8-checks/gate-unit-*.log` — ровно по одной `Passed!` на лог (проверено в §9).

## 6. Гейт §6 п.5 — `DataCluster.E2ePrepare` (три образа)

### 6.1. Попытка 1 (штатная команда §6 п.5) — провал по правам на `~/.nuget/packages`

Команда:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage8-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-e2eprepare.log
```
Результат (`/tmp/datacluster-stage8-checks/gate-e2eprepare-attempt1.log`): `EXIT=134`, упало на первом шаге — `dotnet publish EtcdNode.App -c Release -r linux-arm64 --self-contained` вернул 1. Причина — в логе дочернего publish `/tmp/datacluster-e2e-static-process-fallback-78463-etcdnode-publish.log`:
```
/usr/local/share/dotnet/sdk/11.0.100/NuGet.targets(200,5): error : Access to the path '/Users/demakaev/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0' is denied.
/usr/local/share/dotnet/sdk/11.0.100/NuGet.targets(200,5): error :   Operation not permitted
```
Причина инфраструктурная: self-contained publish под `net11.0`/`linux-arm64` требует runtime-пакеты `microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0` (в `~/.nuget/packages` есть только 10.0.13–10.0.15, см. `nuget-runtimepacks.log`), а запись в `~/.nuget/packages` из окружения агента запрещена (`Operation not permitted`); не дефект кода/тестов этапа. Образы не собирались, контейнеры не запускались.

### 6.2. Инфраструктурный обход через `/tmp` (AGENTS.md, «не хватает прав»)

- Выполнено: `mkdir -p /tmp/datacluster-stage8-checks/nuget-packages && cp -cR ~/.nuget/packages/. /tmp/datacluster-stage8-checks/nuget-packages/` (`EXIT=0`, 12G, клон APFS; `/tmp/datacluster-stage8-checks/nuget-clone.log`). Каталог `~/.nuget/packages` не менялся.
- Повторный запуск E2ePrepare — с дополнительным env-префиксом `NUGET_PACKAGES=/tmp/datacluster-stage8-checks/nuget-packages` при самой команде (штатные env-переменные §6 сохранены); файлы репозитория не менялись, версии пакетов и бюджеты не менялись.
- Команда попытки 2 (полный лог — `/tmp/datacluster-stage8-checks/gate-e2eprepare.log`):
```
NUGET_PACKAGES=/tmp/datacluster-stage8-checks/nuget-packages NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage8-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-e2eprepare.log
```
- Результат попытки 2: **успех**, `EXIT=0`, полный лог 16 строк. Строки `[PHASE]`:
  - `etcdnode-image datacluster/etcdnode:dev`: publish self-contained `linux-arm64` (host) 30 с → docker build → `ready in 6 s`;
  - `panel-image datacluster/startup-panel:dev`: publish 5 с → docker build → `ready in 5 s`;
  - `adminpanel-image datacluster/adminpanel:dev`: `npm ci` 13 с → `npm run build` 2 с → `dotnet publish` 7 с → docker build → `ready in 25 s`;
  - service probe image `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`: `already present in 0 s`;
  - `[PHASE] e2e-prepare: done in 91 s — tests can be run`.
  Все три образа собраны; локальный registry не требовался (внешний probe-образ уже был локально). Prepare только собирает образы, контейнеры не запускает.
- Обход через `/tmp` (факт и причина): `NUGET_PACKAGES=/tmp/datacluster-stage8-checks/nuget-packages`; причина — отказ записи в `~/.nuget/packages` при восстановлении отсутствующих runtime-пакетов 11.0.0. Код/конфиги/версии пакетов/бюджеты не менялись, штатный гейт после обхода реально прошёл (`EXIT=0`, три образа, `[PHASE]`-тайминги).

## 7. Гейт §6 п.6 — интеграционная серия EtcdNode

Команда (env-префикс литерально; полный лог — `/tmp/datacluster-stage8-checks/gate-integration-etcdnode.log`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-integration-etcdnode.log
```

- Результат (`/tmp/datacluster-stage8-checks/gate-integration-etcdnode.log`, 5 строк):
  `Passed!  - Failed:     0, Passed:    93, Skipped:     0, Total:    93, Duration: 4 m 24 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0`.
  Ровно одна строка `Passed!` с ожидаемыми числами 93/0/0; `Failed!`-строк нет.
- Ход прогона: старт подтверждён по логу в течение 15 с после запуска (2 строки «Тестовый запуск…»/«A total of 1 test files…»); онлайн-монитор в 16:41:22 MSK (`/tmp/datacluster-stage8-checks/integration-monitor-164122.log`) видел живые контейнеры прогона `etcd-node-1/2` и `testcontainers-ryuk-…`, то есть серия шла, не зависла. Длительность 4 м 24 с укладывается в ожидание плана (~4–5 мин, §7 п.9).
- Телеметрия: артефакты фикстур прогона в `/tmp` (полный список — `/tmp/datacluster-stage8-checks/integration-artifacts.txt`, 188 каталогов всего за историю; новые за этот прогон — `/tmp/datacluster-etcdn-it-05ded83e`, `/tmp/datacluster-etcdn-services-1b7d9eb0`, `/tmp/datacluster-etcdl-it-2ae38490`, `/tmp/datacluster-etcds-it-76aac918`, см. `integration-artifacts-times.txt`/`integration-artifacts-recent.log`). Логи/inspect контейнеров сняты teardown'ом в `/tmp/datacluster-*-it-*` до удаления; упавших сценариев нет, поэтому контейнеры для разбора не сохранялись.
- Зачистка после серии (`/tmp/datacluster-stage8-checks/gate-integration-cleanup.log`): `docker ps -a` — только чужие `some-postgres`, `some-redis` (жили до прогона); `docker network ls` — только `bridge`, `host`, `none`; grep объектов прогона (`etcd-node-*`, `etcd-seed*`, `adminpanel`, `startup-panel`, `testcontainers-ryuk-*`) пуст (`EXIT=1`); grep не-базовых сетей пуст (`EXIT=1`).
- Наблюдение вне области задачи (не исправлялось, код/тесты не менялись): после серии в `docker volume ls` добавились **два анонимных тома** (`0a691ea0ceea6abce51ed6e37a99a27ab5241826c531b5567018f6d8fcf1ffc9`, `0f5dd3f76920196d3f38a2c78187c092248601a7041b79d023ce089dd58765c1`, `CreatedAt 2026-12-24T13:40:41Z`, метка `com.docker.volume.anonymous`), до прогона их не было (242 → 244 тома; `postintegration-volume-inspect.log`). По времени создания и артефактам это момент серии (`etcdn-it-05ded83e`); вероятный источник — sentinel-контейнер `SharedContourIsolationTests` из образа `datacluster/etcdnode:dev` (в образе `VOLUME ["/etcd-data", "/snapshots"]`, а sentinel монтирует только `--volume sentinelVolume:/data`, поэтому Docker создаёт два анонимных тома; тест удаляет контейнер и именованный том, но не анонимные). Это существующий код интеграционных тестов EtcdNode вне изменений этапа 8; не чинился (AGENTS.md: фейлы/дефекты вне области — отдельная задача). Как страховочная own-only зачистка прогона тома удалены вручную: `docker volume rm <оба id>` — `EXIT=0` (`gate-integration-volume-cleanup.log`); контейнеров, ссылающихся на них, не было (`docker ps -a` — только чужие postgres/redis); после удаления `docker volume ls` совпадает с исходным до прогона (242 тома, `diff` пуст, `EXIT=0`). Чужие контейнеры/тома не трогались.

## 8. Гейт §6 п.7 — сокращённый приёмочный прогон стартовой панели этапа 8

Все артефакты — в `/tmp/datacluster-stage8-checks/accept/`; полный журнал шагов — `accept/` (файлы перечислены в `/tmp/datacluster-stage8-checks/gate-final-checks.log`, список `accept`). Env-префикс docker-команд — `DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`. Имя сети прогона: `NET=dc-net-stage8-accept-1798119982` (`accept/net.txt`), создано по формуле плана `dc-net-stage8-accept-$(date +%s)`.

### 8.1. 7.1. Предусловие чистого docker-хоста и `compose up`

- `docker ps -a --format '{{.Names}}' > accept/precheck-containers.txt` — `PS_EXIT=0`, в списке только чужие `some-postgres`, `some-redis` (плюс техническая строка `PS_EXIT=0`).
- `docker volume ls --format '{{.Name}}' > accept/precheck-volumes.txt` — 242 тома до прогона (плюс техническая строка `VOLUMES_EXIT=0`).
- `grep -nE '^(etcd-node-|etcd-seed|adminpanel$|startup-panel$)' accept/precheck-containers.txt` — пусто, `EXIT=1` (ожидание выполнено).
- `grep -nE '^(etcd-node-|etcd-seed)' accept/precheck-volumes.txt` — пусто, `EXIT=1` (ожидание выполнено). Лог — `accept/precheck.log`.
- `DOCKER_CONFIG=... DOCKER_HOST=... docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage8-accept up -d > accept/compose-up.log 2>&1; echo EXIT=$? >> accept/compose-up.log` — `Network datacluster-stage8-accept_default Created`, `Container startup-panel Created/Starting/Started`, `EXIT=0` (`accept/compose-up.log`).

Команды:
```
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker ps -a --format '{{.Names}}' > /tmp/datacluster-stage8-checks/accept/precheck-containers.txt
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker volume ls --format '{{.Name}}' > /tmp/datacluster-stage8-checks/accept/precheck-volumes.txt
grep -nE '^(etcd-node-|etcd-seed|adminpanel$|startup-panel$)' /tmp/datacluster-stage8-checks/accept/precheck-containers.txt
grep -nE '^(etcd-node-|etcd-seed)' /tmp/datacluster-stage8-checks/accept/precheck-volumes.txt
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage8-accept up -d > /tmp/datacluster-stage8-checks/accept/compose-up.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/accept/compose-up.log
```

### 8.2. 7.2. Доступность панели и UI-поле `etcd-password`

- `timeout 30 bash -c 'until curl -fsS http://127.0.0.1:5080/api/startup -o .../accept/get-startup-initial.json; do sleep 1; done'` — `EXIT=0` (`accept/wait-panel.log`); `get-startup-initial.json` получен: параметры по умолчанию `network":"datacluster-contour"`, `etcdPassword":""`.
- `curl -fsS http://127.0.0.1:5080/ -o accept/panel-index.html` — `EXIT=0` (`accept/curl-index.log`).
- `grep -n 'id="etcd-password"' accept/panel-index.html` — строка 108 `<input id="etcd-password" type="password" autocomplete="new-password" />`, `EXIT=0` (`accept/grep-index-etcd-password.log`).
- `grep -n 'type="password"' accept/panel-index.html` — строки 104 (поле `password`) и 108 (поле `etcd-password`, без эха), `EXIT=0` (`accept/grep-index-type-password.log`).

Команды (`ACC=/tmp/datacluster-stage8-checks/accept`):
```
timeout 30 bash -c 'until curl -fsS http://127.0.0.1:5080/api/startup -o /tmp/datacluster-stage8-checks/accept/get-startup-initial.json; do sleep 1; done' > "$ACC/wait-panel.log" 2>&1; echo EXIT=$? >> "$ACC/wait-panel.log"
curl -fsS http://127.0.0.1:5080/ -o "$ACC/panel-index.html" > "$ACC/curl-index.log" 2>&1; echo EXIT=$? >> "$ACC/curl-index.log"
grep -n 'id="etcd-password"' "$ACC/panel-index.html" > "$ACC/grep-index-etcd-password.log" 2>&1; echo EXIT=$? >> "$ACC/grep-index-etcd-password.log"
grep -n 'type="password"' "$ACC/panel-index.html" > "$ACC/grep-index-type-password.log" 2>&1; echo EXIT=$? >> "$ACC/grep-index-type-password.log"
```

### 8.3. 7.3. PUT/GET `etcdPassword`

- `curl -fsS -X PUT http://127.0.0.1:5080/api/startup -H 'Content-Type: application/json' --data "{...\"network\":\"$NET\",\"nodeCount\":1,\"tlsMode\":\"Generate\",\"password\":\"panel-secret\",\"etcdPassword\":\"etcd-secret\"...}" > accept/put-startup.json` — `PUT_EXIT=0` (тело ответа сохранено в `accept/put-startup.json`).
- `curl -fsS http://127.0.0.1:5080/api/startup > accept/get-startup.json` — `GET_EXIT=0`.
- `grep -n '"etcdPassword":"etcd-secret"' accept/get-startup.json` — найдено (строка 1), `EXIT=0`; полный ответ содержит `"network":"dc-net-stage8-accept-1798119982","nodeCount":1,"password":"panel-secret","etcdPassword":"etcd-secret","tlsMode":"Generate"`. Лог — `accept/put-get.log`. Секреты в логи панели не искались/не логировались (см. 8.6 — отсутствуют).

Команды:
```
NET="dc-net-stage8-accept-$(date +%s)"; echo "$NET" > "$ACC/net.txt"
curl -fsS -X PUT http://127.0.0.1:5080/api/startup -H 'Content-Type: application/json' --data "{\"network\":\"$NET\",\"nodeCount\":1,\"tlsMode\":\"Generate\",\"password\":\"panel-secret\",\"etcdPassword\":\"etcd-secret\",\"docker\":{\"connectionType\":\"Unix\",\"endpoint\":\"unix:///var/run/docker.sock\"}}" > "$ACC/put-startup.json" 2> "$ACC/put-startup.stderr"; echo "PUT_EXIT=$?"
curl -fsS http://127.0.0.1:5080/api/startup > "$ACC/get-startup.json" 2> "$ACC/get-startup.stderr"; echo "GET_EXIT=$?"
grep -n '"etcdPassword":"etcd-secret"' "$ACC/get-startup.json"; echo "EXIT=$?"
```

### 8.4. 7.4. Export и штатный отказ импорта без `tls/`

- `curl -fsS -w '%{http_code}' http://127.0.0.1:5080/api/export -o accept/export.zip` — `EXPORT_EXIT=0`, `EXPORT_HTTP=200` (`accept/export.status`, архив 292 байта).
- `unzip -p accept/export.zip settings.json > accept/settings.json` — `UNZIP_EXIT=0`; `grep -n '"etcdPassword":"etcd-secret"' accept/settings.json` — найдено в строке 1 (файл с UTF-8 BOM), `EXIT=0`.
- `unzip -Z1 accept/export.zip > accept/export-entries.txt` — единственная запись `settings.json`; `grep -n '^tls/' accept/export-entries.txt` — пусто, `EXIT=1` (`tls/` в архиве отсутствует, пакет ещё не генерировался).
- После `PUT` с `etcdPassword="other"` (тот же `$NET`; `PUT_OTHER_EXIT=0`) выполнен `curl -sS -o accept/import-without-tls.json -w '%{http_code}' -X POST -F file=@accept/export.zip http://127.0.0.1:5080/api/import > accept/import-without-tls.status` — `IMPORT_CURL_EXIT=0`, в `accept/import-without-tls.status` записано `400` (`IMPORT_HTTP=400`). Тело ответа: `{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"Импорт не выполнен","status":400,"detail":"В архиве нет tls/ — импорт без сертов не применяется"}`.
- `GET /api/startup > accept/get-after-import.json` — `GET_AFTER_EXIT=0`; `grep -n '"etcdPassword":"other"' accept/get-after-import.json` — найдено (строка 1), `EXIT=0`: импорт не применён, параметры не изменились. Лог — `accept/export-import.log`.

Команды:
```
curl -fsS -w '%{http_code}' http://127.0.0.1:5080/api/export -o "$ACC/export.zip" > "$ACC/export.status" 2> "$ACC/export.stderr"; echo "EXPORT_EXIT=$?"
unzip -p "$ACC/export.zip" settings.json > "$ACC/settings.json"
grep -n '"etcdPassword":"etcd-secret"' "$ACC/settings.json"
unzip -Z1 "$ACC/export.zip" > "$ACC/export-entries.txt"; grep -n '^tls/' "$ACC/export-entries.txt"
curl -fsS -X PUT http://127.0.0.1:5080/api/startup -H 'Content-Type: application/json' --data "{\"network\":\"$NET\",\"nodeCount\":1,\"tlsMode\":\"Generate\",\"password\":\"panel-secret\",\"etcdPassword\":\"other\",\"docker\":{\"connectionType\":\"Unix\",\"endpoint\":\"unix:///var/run/docker.sock\"}}" > "$ACC/put-startup-other.json" 2> "$ACC/put-startup-other.stderr"
curl -sS -o "$ACC/import-without-tls.json" -w '%{http_code}' -X POST -F file=@"$ACC/export.zip" http://127.0.0.1:5080/api/import > "$ACC/import-without-tls.status" 2> "$ACC/import-without-tls.stderr"
curl -fsS http://127.0.0.1:5080/api/startup > "$ACC/get-after-import.json" 2> "$ACC/get-after-import.stderr"
grep -n '"etcdPassword":"other"' "$ACC/get-after-import.json"
```

### 8.5. 7.5. Штатный отказ `tls-settings` при пустом `etcdPassword`

- `PUT /api/startup` с `etcdPassword=""` и тем же `$NET` — `PUT_EMPTY_EXIT=0`.
- `curl -fsS -w '%{http_code}' -X POST http://127.0.0.1:5080/api/start -o accept/start-empty-password.json` — `START_CURL_EXIT=0`, `START_HTTP=202` (`accept/start-empty-password.status`); тело `accept/start-empty-password.json` — `run="Running"`, 12 шагов `Pending`.
- Опрос `GET /api/state` до `run=Failed` под `timeout 30 bash -c 'while true; do curl -fsS .../state > .../state-failed.json; grep -q "\"run\":\"Failed\"" ... && break; sleep 1; done'` — `WAIT_EXIT=0` (`accept/state-failed.json`).
- JSON-разбор `python3` (не grep по кириллице): `assert s['run']=='Failed'`, шаг `tls-settings` `state=='Failed'`, `detail=='пароль etcd обязателен'`, в `json.dumps(s, ensure_ascii=False)` нет `etcd-secret` и `panel-secret`; напечатано `OK`, `STATE_CHECK_EXIT=0` (`accept/start-empty-check.log`). В `state-failed.json`: `lastError="пароль etcd обязателен"`, `docker-check`/`already-running`/`cleanup-repeat`/`network` — `Ok`, `tls-settings` — `Failed`, остальные шаги — `Pending`.
- `docker ps -a --filter name=etcd-seed --format '{{.Names}}'` — вывод пуст (контейнер `etcd-seed` не создан); `docker network ls --filter name=dc-net-stage8-accept-1798119982 --format '{{.Name}}'` — вывод пуст (сеть `$NET` удалена зачисткой); `docker ps -a` — только `startup-panel` (Up) и чужие `some-postgres`/`some-redis`.

Команды (`$NET` прочитан из `$ACC/net.txt`):
```
curl -fsS -X PUT http://127.0.0.1:5080/api/startup -H 'Content-Type: application/json' --data "{\"network\":\"$NET\",\"nodeCount\":1,\"tlsMode\":\"Generate\",\"password\":\"panel-secret\",\"etcdPassword\":\"\",\"docker\":{\"connectionType\":\"Unix\",\"endpoint\":\"unix:///var/run/docker.sock\"}}" > "$ACC/put-startup-empty.json" 2> "$ACC/put-startup-empty.stderr"
curl -fsS -w '%{http_code}' -X POST http://127.0.0.1:5080/api/start -o "$ACC/start-empty-password.json" > "$ACC/start-empty-password.status" 2> "$ACC/start-empty-password.stderr"
timeout 30 bash -c 'while true; do curl -fsS http://127.0.0.1:5080/api/state > /tmp/datacluster-stage8-checks/accept/state-failed.json; grep -q "\"run\":\"Failed\"" /tmp/datacluster-stage8-checks/accept/state-failed.json && break; sleep 1; done'
python3 - <<'PY'
import json
s = json.load(open('/tmp/datacluster-stage8-checks/accept/state-failed.json', encoding='utf-8'))
step = next(x for x in s['steps'] if x['id'] == 'tls-settings')
assert s['run'] == 'Failed', s['run']
assert step['state'] == 'Failed', step['state']
assert step['detail'] == 'пароль etcd обязателен', step['detail']
raw = json.dumps(s, ensure_ascii=False)
assert 'etcd-secret' not in raw
assert 'panel-secret' not in raw
print('OK')
PY
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker ps -a --filter name=etcd-seed --format '{{.Names}}'
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker network ls --filter "name=$NET" --format '{{.Name}}'
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker ps -a --format '{{.Names}} | {{.Status}}'
```

### 8.6. 7.6. Телеметрия, self-stop, `down`, отсутствие остатков

- До удаления сняты: `docker logs startup-panel > accept/panel-logs.txt` (`LOGS_EXIT=0`, 8211 байт, 134 строки HTTP-логов панели), `docker inspect startup-panel > accept/panel-inspect.json` (`INSPECT_EXIT=0`, 9729 байт).
- `grep -nE 'etcd-secret|panel-secret' accept/panel-logs.txt` — пусто, `EXIT=1`: значения паролей в логах панели отсутствуют.
- `curl -fsS -w '%{http_code}' -X POST http://127.0.0.1:5080/api/stop -o accept/stop.json` — `STOP_CURL_EXIT=0`, `STOP_HTTP=200`, тело `{"stopping":true}` (`accept/stop.json`).
- `timeout 30 bash -c 'until [ "$(docker inspect -f "{{.State.Status}}" startup-panel)" = "exited" ]; do sleep 1; done'` (env-префикс docker передан в `timeout`) — `WAIT_EXIT=0`.
- `docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage8-accept down --remove-orphans > accept/compose-down.log 2>&1` — `DOWN_EXIT=0`: `Container startup-panel Removed`, `Network datacluster-stage8-accept_default Removed`. Лог шага — `accept/telemetry-stop.log`.
- Журнал шага и `[PHASE]`: отдельные фазы приёмки выполнялись короткими командами с `timeout 30` и завершались за секунды; ни одна фаза не длилась >60 с, поэтому автоматическая строка `[PHASE]` не требовалась. Телеметрия (логи/inspect) снята до удаления; упавших сценариев нет.
- Проверка остатков (`accept/cleanup.log`, 16:47:24 MSK): `docker ps -a` — только чужие `some-postgres | Up 4 hours | postgres:latest`, `some-redis | Up 4 hours | redis:latest`; grep `^(startup-panel$|etcd-node-|etcd-seed|adminpanel$)` по `postaccept-containers.txt` пуст, `EXIT=1`; `docker network ls` — только `bridge | bridge`, `host | host`, `none | null`; `docker network ls --filter name=$NET` пуст; grep не-базовых сетей по `postaccept-networks.txt` пуст, `EXIT=1`.
- Тома после приёмки: 242 (`accept/postaccept-volumes.txt`), `diff -u /tmp/datacluster-stage8-checks/preintegration-volumes-extracted.txt accept/postaccept-volumes.txt` пуст, `EXIT=0`; grep `^(etcd-node-|etcd-seed)` пуст, `EXIT=1`. Контейнеров/сетей/томов прогона не осталось; чужие объекты не трогались.
- Полный приёмочный прогон (старт контура с валидным `etcdPassword`, повторный старт и т.д.) в сокращённый гейт не входит и не выполнялся (см. §9).

Команды:
```
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker logs startup-panel > "$ACC/panel-logs.txt" 2>&1
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker inspect startup-panel > "$ACC/panel-inspect.json" 2>&1
grep -nE 'etcd-secret|panel-secret' "$ACC/panel-logs.txt"
curl -fsS -w '%{http_code}' -X POST http://127.0.0.1:5080/api/stop -o "$ACC/stop.json" > "$ACC/stop.status" 2> "$ACC/stop.stderr"
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock timeout 30 bash -c 'until [ "$(docker inspect -f "{{.State.Status}}" startup-panel)" = "exited" ]; do sleep 1; done'
DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage8-accept down --remove-orphans > "$ACC/compose-down.log" 2>&1
```

## 9. Итог, зачистка/телеметрия, непроверенное

**Статус: задача 3 выполнена — все гейты §6 зелёные; код/канон не менялись, коммит не делался.**

### 9.1. Сводка гейтов

| Гейт | Результат | Лог |
|---|---|---|
| §6 п.1 границы диффа | 19 путей (M/A) ровно по списку; чужие области пусты; `git diff --check`/`git diff --check BASE` без ошибок (`EXIT=0`) | `/tmp/datacluster-stage8-checks/gate-boundaries.log`, `gate-final-checks.log` |
| §6 п.2 канон/код grep | все проверки соответствуют ожиданиям (маркеры 8.4/8.5 пусты; 5 признаков канона; свойство/проверка/UI; `Bootstrap*`; env-переменных нет; TODO/FIXME нет) | `gate-grep.log`, `gate-grep-extra.log`, `gate-final-checks.log` |
| §6 п.3 Release-сборка | `Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0` | `gate-build-release.log` |
| §6 п.4 юнит-серии `--no-build` | Shared.Etcd **126**, EtcdNode **511**, Shared.Core **70**, Shared.Docker **82**, Shared.Metrics **28**, AdminPanel **96**, StartupPanel **131**; во всех `Failed: 0`, `Skipped: 0`, `Passed=Total`, `EXIT=0` | `gate-unit-*.log` |
| §6 п.5 `DataCluster.E2ePrepare` | попытка 1 — провал по правам `~/.nuget/packages` (`EXIT=134`); после обхода через `/tmp` (`NUGET_PACKAGES=.../nuget-packages`) — успех, `EXIT=0`, три образа (`etcdnode`, `startup-panel`, `adminpanel`) + probe уже локально; `[PHASE]`-тайминги, `done in 91 s` | `gate-e2eprepare-attempt1.log`, `gate-e2eprepare.log`, `nuget-clone.log` |
| §6 п.6 интеграция EtcdNode `--no-build` | **93 passed / 0 failed / 0 skipped**, `EXIT=0`, `Duration: 4 m 24 s`; телеметрия `/tmp/datacluster-*-it-*`; после страховочной own-only зачистки двух анонимных томов — `docker ps -a`/`network ls`/`volume ls` без объектов прогона (тома совпадают с исходными, `diff` пуст) | `gate-integration-etcdnode.log`, `gate-integration-cleanup.log`, `gate-integration-volume-cleanup.log` |
| §6 п.7 сокращённый приёмочный прогон панели | 7.1–7.6 выполнены: compose up, UI-поле `etcd-password` (type=password), PUT/GET `etcdPassword`, export 200 с `etcdPassword` в `settings.json`, импорт без `tls/` → 400 (не применён), старт с пустым `etcdPassword` → 202 → `run=Failed`, `tls-settings` `Failed` с `detail=пароль etcd обязателен`, секретов в state/логах нет, self-stop 200 `{"stopping":true}`, `down` без остатков | `/tmp/datacluster-stage8-checks/accept/*` (см. §8) |

Дополнительно: `docker image inspect` подтвердил три образа, собранные E2ePrepare: `datacluster/etcdnode:dev` (`sha256:78a161ca…`, created `2026-12-24T13:38:01Z`), `datacluster/startup-panel:dev` (`sha256:6253735a…`, `13:38:11Z`), `datacluster/adminpanel:dev` (`sha256:bdede41b…`, `13:38:55Z`) — `/tmp/datacluster-stage8-checks/gate-images-and-preintegration.log`.

### 9.2. Итоговые проверки §6 п.9 (бюджеты/секреты/TODO/скипы)

Полный вывод — `/tmp/datacluster-stage8-checks/gate-final-checks.log`:
- Во всех 7 юнит-логах и логе интеграции ровно одна строка `Passed!` с ожидаемыми числами; `Failed!`-строк нет; `grep -nE '^(Passed|Failed)!' .../gate-unit-*.log .../gate-integration-etcdnode.log` — 8 строк `Passed!`, `EXIT=0`.
- `grep -rn 'EtcdPassword' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'` — только свойство `StartupParameters.cs:27` и проверка `StartupOrchestrator.cs:270` (плюс сообщение на 271); логирования значения нет.
- `grep -rn 'BootstrapCaKeyPem\|BootstrapClientKeyPem' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'` — только запись `BootstrapTlsPackage.cs:9,11` и экспорт PEM в `TlsGenerator.cs:127,129`; `Console`/`ILogger` со значением нет. (Полный рекурсивный grep без `--include` после сборки дополнительно печатает `Binary file ... matches` для собранных `bin/Release`/`obj/Release` DLL — это артефакты сборки, не исходники.)
- `git diff 64ca91d -- src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`: добавлены только `_store.ClearBootstrap()`, проверка `string.IsNullOrEmpty(parameters.EtcdPassword)` с `throw new ApplicationException("пароль etcd обязателен")` и `_store.SetBootstrap(TlsGenerator.GenerateBootstrap())`; новых констант дедлайнов/опросов нет (`gate-grep-extra.log`).
- `git diff 64ca91d -- src | grep -E '^\+.*(TODO|FIXME)'` — пусто, `EXIT=1`.
- `git diff --check` и `git diff --check 64ca91d` — без вывода, `EXIT=0`.
- Скипов нет (`Skipped: 0` во всех сериях), бюджеты не менялись, P/Invoke не добавлялся, NuGet-версии/конфиги репозитория не менялись; единственный инфраструктурный обход — `/tmp`-клон NuGet-кэша для `E2ePrepare` (см. §6.2), факт и причина зафиксированы.

### 9.3. Изменённые файлы

- `git status --short` после всех прогонов: `?? docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-3-report.md` и чужой `?? src/.idea/` (не трогался). Других изменённых/новых файлов нет; коммит не делался.
- Изменённый файл этой задачи — только этот отчёт `docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-3-report.md` (untracked, будет закоммичен лидом). Планы/ревью/отчёты задач 0–2 (`plan.md`, `review.md`, `task-0-report.md`, `task-1-report.md`, `task-2-report.md`) уже присутствуют в `git diff BASE -- docs/.../stage-8` как `A` и этой задачей не менялись.
- `npm ci`/`npm run build` в составе `E2ePrepare` не изменили tracked-файлы (`git status --short` подтверждает); `artifacts/e2e/**`, `bin/Release`, `obj/Release` — игнорируемые артефакты сборки, в дифф не входят.

### 9.4. Непроверенное / вне объёма

- **Полный приёмочный прогон стартовой панели** (подъём compose → старт контура с валидным `etcdPassword` → проверки → повторный старт → export → stop → зачистка без остатков) не выполнялся — по решению пользователя от 2026-12-24 он обязательный следующий шаг **после этапа 9** в рамках одного трека 8→9 (нужны публикация API seed на loopback, `POST /api/etcd/password`, env seed). Сокращённый гейт этапа 8 его не заменяет.
- Живой mTLS seed по временному CA/серту CN `seed` — этап 9/этап 13; в этой задаче проверена только криптографическая цепочка unit-тестами (131/0/0).
- UI-взаимодействие проверено HTML/HTTP-запросами (поле `etcd-password` с `type="password"` присутствует в отдаваемой панели, load/save-привязки в исходнике подтверждены grep'ом и API PUT/GET), браузерным драйвером не проверялось.
- API-импорт полного ZIP с 6 файлами `tls/*` (восстановление `etcdPassword`) в приёмочном прогоне не проверялся — по плану покрыт unit-тестом `Roundtrip_KeepsEtcdPassword` и проверяется в полном прогоне после этапа 9; в сокращённом гейте проверен только отказ импорта без `tls/` (400) и восстановление `etcdPassword` из полного ZIP unit-тестом.
- Первая попытка `E2ePrepare` штатной командой не прошла из-за запрета записи в `~/.nuget/packages` (инфраструктура, не код); результат получен после разрешённого обхода через `/tmp` (`NUGET_PACKAGES`). Если в окружении лида запись в `~/.nuget/packages` доступна, штатная команда §6 п.5 должна пройти без этого префикса.
- Наблюдение вне области: два анонимных тома, созданных sentinel-контейнером `SharedContourIsolationTests` при интеграционной серии, удалены вручную own-only; код интеграционных тестов EtcdNode не менялся (вне задачи этапа 8).
