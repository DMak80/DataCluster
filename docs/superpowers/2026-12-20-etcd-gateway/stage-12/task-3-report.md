# Этап 12, задача 3 — отчёт: гейты, зачистка, телеметрия

- **Ветка:** `feat-etcd-gateway`
- **Worktree:** `.worktrees/feat-etcd-gateway`
- **HEAD:** `cab0725` (`cab07254075bbb5fabb5679d00d02bf4c3bf405e`)
- **База диффа:** `9b111bf`
- **Дата начала:** 2026-12-24T22:46:39+03:00
- **Исполнитель:** субагент `stage12-task3`
- **Каталог логов:** `/tmp/datacluster-stage12-checks/`
- **Статус:** выполнено (с отклонением: телеметрия `/tmp/datacluster-etcdm-it-*` не снимается — предсуществующий дефект телеметрии `EtcdMembershipEnvironment` вне диффа задачи 12; вынесено лиду, см. §9.5)
- **Итог:** гейты §11 по диффу/grep/сборке/счётчикам/`EXIT` пройдены; выявлено отклонение §10/§11.5 — отсутствие `etcdm-it`-телеметрии (предсуществующий дефект вне диффа задачи 12, вынесен лиду); код не менялся, коммиты не делались (см. §9–§11)

## 1. Чек-лист гейтов

| # | Гейт | Ожидается | Результат | Статус |
|---|---|---|---|---|
| 1 | Границы диффа §11.1 | ровно 8 путей; чужие области пусты | ровно 8 путей (1 `arch/` + 2 A + 5 M в `src/tests`), чужие области пусты, удалений нет, `git diff --check` пуст | пройден |
| 2 | Grep-гейты §11.1.3 | все как в плане | все совпали (подробно §3) | пройден |
| 3 | Release-сборка §11.2 | 0 предупреждений / 0 ошибок, `EXIT=0` | `Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0` (3.60 с); собраны все проекты, включая оба интеграционных | пройден |
| 4 | Юнит-серии §11.3 (7 шт.) | 126/511/70/85/28/160/154, 0 failed / 0 skipped, `EXIT=0` | все 7 `Passed!`, счётчики 126/511/70/85/28/160/154, `Failed: 0`, `Skipped: 0`, `EXIT=0` | пройден |
| 5 | `DataCluster.E2ePrepare` §11.4 | три образа, `[PHASE]`, `done in ... — tests can be run`, `EXIT=0` | три образа собраны (`etcdnode`, `startup-panel`, `adminpanel`), `[PHASE]` с таймингами, `done in 40 s — tests can be run`, `EXIT=0` | пройден |
| 6 | `AdminPanel.IntegrationTests` §11.5 | 11 passed / 0 failed / 0 skipped, `EXIT=0`, телеметрия/зачистка | `Passed! - Failed: 0, Passed: 11, Skipped: 0, Total: 11` (3 s), `EXIT=0`; 8 новых артефакт-каталогов `reason.txt=success`, контейнеров/сетей/новых томов нет | пройден |
| 7 | `EtcdNode.IntegrationTests` §11.5 | 94 passed / 0 failed / 0 skipped, `EXIT=0`, телеметрия/зачистка | `Passed! - Failed: 0, Passed: 94, Skipped: 0, Total: 94` (4 m 21 s), `EXIT=0`; 4 новых артефакт-каталога с логами/inspect; контейнеров/сетей нет; 2 собственных анонимных тома удалены own-only, томов 241 = baseline. **Отклонение:** `/tmp/datacluster-etcdm-it-*` не создан — телеметрия membership-фикстуры не снята (предсуществующий дефект вне диффа задачи 12, §9.5) | пройден по счётчикам/зачистке, с отклонением по телеметрии §10/§11.5 (вынесено лиду) |
| 8 | §11.6 бюджеты/скипы/секреты/TODO | без изменений/пусто/значений паролей нет | бюджеты не менялись; скипов 0; секреты только в константах/`Set`, в логах/артефактах/отчёте значений нет; TODO/FIXME нет; `git diff --check` пуст | пройден |

## 2. Границы диффа (§11.1)

Лог: `/tmp/datacluster-stage12-checks/11.1-diff-and-grep-gates.log` (значение тестового пароля в выводе grep замаскировано; см. §8). Команды — из плана §11.1.1–§11.1.2, рабочая директория — worktree.

### 2.1. Дифф `arch/ src/ frontend/ deploy/ docker/`

`git diff --name-status 9b111bf -- arch/ src/ frontend/ deploy/ docker/` — ровно **8 путей**, совпадают с ожидаемым списком:

| Статус | Путь |
|---|---|
| M | `arch/etcdnode/10-etcd-auth.md` |
| M | `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs` |
| A | `src/tests/DataCluster.AdminPanel.IntegrationTests/SeedHarnessIntegrationTests.cs` |
| M | `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs` |
| M | `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs` |
| M | `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs` |
| A | `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/HarnessSeedTests.cs` |
| M | `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs` |

Production-файлов (`src/DataCluster.*`), изменений `deploy/`, `docker/`, `frontend/`, юнит-тестов — нет; удалений нет.

### 2.2. Чужие области

| Проверка | Вывод | EXIT | Итог |
|---|---|---|---|
| `git diff --name-only 9b111bf -- src/DataCluster.* deploy docker frontend` | пусто | 0 | ✓ |
| `git diff --name-only 9b111bf -- src/tests/DataCluster.*UnitTests` | пусто | 0 | ✓ |
| `git diff --name-only 9b111bf -- arch/adminpanel arch/startup-panel arch/roadmap` | пусто | 0 | ✓ |
| `git diff --name-only 9b111bf -- arch/etcdnode` | только `arch/etcdnode/10-etcd-auth.md` | 0 | ✓ |
| `git diff --name-only 9b111bf -- docs/.../spec.md docs/.../draft.md docs/.../stage-9 stage-10 stage-11` | пусто | 0 | ✓ |
| `git diff --diff-filter=D --name-only 9b111bf -- arch src deploy docker frontend` | пусто | 0 | ✓ |
| `git diff --name-status 9b111bf -- docs/.../stage-12` | `A plan.md`, `A task-0-report.md`, `A task-1-report.md`, `A task-2-report.md` | 0 | ✓ (см. примечание) |
| `git status --short` | `?? docs/.../stage-12/review.md`, `?? docs/.../stage-12/task-3-report.md`, `?? src/.idea/` | 0 | ✓ (см. примечание) |
| `git diff --check` | пусто | 0 | ✓ |

Примечание: `review.md` (отчёт ревью) и `task-3-report.md` — untracked, поэтому в `git diff` не входят, но видны в `git status --short`; оба относятся к документам этапа `stage-12/`. `src/.idea/` — предсуществующий чужой untracked, не трогался. Коммиты не делались.

## 3. Grep-гейты (§11.1.3)

| Гейт | Фактический вывод | EXIT | Итог |
|---|---|---|---|
| `grep -rn 'enableAuth' src/tests --include='*.cs' --exclude-dir=obj --exclude-dir=bin` | пусто | 1 | ✓ |
| `grep -rn 'этап 12\|харнесс с auth' arch/etcdnode/10-etcd-auth.md` | пусто | 1 | ✓ |
| `grep -n '\| тестовый харнесс \| харнесс (роль seed) \| напрямую в etcd (root + тестовый пароль) \|' arch/etcdnode/10-etcd-auth.md` | 1 строка: `52:...` | 0 | ✓ |
| `grep -n 'все ключи конфигурации' arch/etcdnode/10-etcd-auth.md` | 1 строка: `52:...` | 0 | ✓ |
| `grep -rn 'new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) })' src/tests --include='*.cs' --exclude-dir=obj --exclude-dir=bin` | пусто | 1 | ✓ |
| `grep -rn 'CreateGateway\|EtcdTestPassword\|EnableAuthAsync' .../EtcdContainerFixture.cs` | 8 строк: `:27` (константа, значение замаскировано), `:29` (`CreateGateway()` в поле), `:107` (`EnableAuthAsync` в `InitializeAsync`), `:128` (`NewGateway() => CreateGateway()`), `:130` (метод `CreateGateway`), `:133` (`credentials.Set("root", EtcdTestPassword)`), `:191` (определение `EnableAuthAsync`), `:193` (`AuthUserAddAsync(..., EtcdTestPassword, ...)`) | 0 | ✓ |
| `grep -n 'EtcdRootPassword' .../Api/EtcdNodeApiFactory.cs` | 2 строки: `24` (объявление свойства), `39` (`credentials.Set("root", EtcdRootPassword)`) | 0 | ✓ |
| `grep -n 'env.Gateway' .../Api/EtcdApiTests.cs` | 2 строки: `106` (сид ключа в `PutConfig_RmwRace_503`), `113` (racing-шлюз) | 0 | ✓ |
| `grep -rn 'голый etcd\|enableAuth: false' src/tests --include='*.cs' --exclude-dir=obj --exclude-dir=bin` | пусто | 1 | ✓ |
| `grep -rn 'ETCD_ARGS' src/tests --include='*.cs'` | 15 строк (существующие тесты/фикстуры; в диффе не менялись) | 0 | ✓ |
| `git diff 9b111bf -- src \| grep -nE '^\+.*(TODO\|FIXME)'` | пусто | 1 | ✓ |
| `grep -rn 'LogWarning\|LogInformation\|LogError' <4 файла>` | пусто | 1 | ✓ |
| `git diff 9b111bf -- arch/etcdnode/10-etcd-auth.md` | ровно одна строка таблицы заменена (`:52`); иных изменений в `arch/` нет | 0 | ✓ |

## 4. Release-сборка (§11.2)

Команда — буквально из плана §11.2 (env-префикс литерально, без `export`, без `NUGET_PACKAGES`), полный лог: `/tmp/datacluster-stage12-checks/gate-build-release.log`.

- `Сборка успешно завершена.`
- `Предупреждений: 0`, `Ошибок: 0`, `Прошло времени 00:00:03.60`
- `EXIT=0`
- Собраны все проекты решения, включая `DataCluster.AdminPanel.IntegrationTests` и `DataCluster.EtcdNode.IntegrationTests` (лог, строки 22 и 26), а также `DataCluster.E2ePrepare` и 7 юнит-проектов.
- Инфраструктурных обходов не потребовалось (restore прошёл штатно, без `RestoreConfigFile`/`NuGetAudit=false`).

## 5. Юнит-серии (§11.3)

Семь отдельных команд `dotnet test ... -c Release --no-build` с литеральным env-префиксом §11.2, каждая в свой лог `/tmp/datacluster-stage12-checks/gate-unit-<Проект>.log` (запускались последовательно скриптом `/tmp/datacluster-stage12-checks/unit-series.sh`; сводная проверка — `/tmp/datacluster-stage12-checks/11.3-unit-verification.log`). Все логи содержат ровно одну строку `Passed!`, строк `Failed!` нет, `Skipped` везде 0, `EXIT=0`.

| Серия | Passed | Failed | Skipped | Total | EXIT | Лог |
|---|---:|---:|---:|---:|---:|---|
| `DataCluster.Shared.Etcd.UnitTests` | 126 | 0 | 0 | 126 | 0 | `gate-unit-DataCluster.Shared.Etcd.UnitTests.log` |
| `DataCluster.EtcdNode.UnitTests` | 511 | 0 | 0 | 511 | 0 | `gate-unit-DataCluster.EtcdNode.UnitTests.log` |
| `DataCluster.Shared.Core.UnitTests` | 70 | 0 | 0 | 70 | 0 | `gate-unit-DataCluster.Shared.Core.UnitTests.log` |
| `DataCluster.Shared.Docker.UnitTests` | 85 | 0 | 0 | 85 | 0 | `gate-unit-DataCluster.Shared.Docker.UnitTests.log` |
| `DataCluster.Shared.Metrics.UnitTests` | 28 | 0 | 0 | 28 | 0 | `gate-unit-DataCluster.Shared.Metrics.UnitTests.log` |
| `DataCluster.AdminPanel.UnitTests` | 160 | 0 | 0 | 160 | 0 | `gate-unit-DataCluster.AdminPanel.UnitTests.log` |
| `DataCluster.StartupPanel.UnitTests` | 154 | 0 | 0 | 154 | 0 | `gate-unit-DataCluster.StartupPanel.UnitTests.log` |

Счётчики совпали с ожидаемыми; юнит-тесты этапом 12 не менялись. Длительности: 931 ms / 18 s / 8 s / 2 s / 168 ms / 3 s / 35 s.

## 6. `DataCluster.E2ePrepare` (§11.4)

Команда — буквально из плана §11.4 (с `NUGET_PACKAGES=/tmp/datacluster-stage12-checks/nuget-packages`), полный лог: `/tmp/datacluster-stage12-checks/gate-e2eprepare.log`.

- Инфраструктурный обход: каталог `NUGET_PACKAGES=/tmp/datacluster-stage12-checks/nuget-packages` создан копией из `/tmp/datacluster-stage10-checks/nuget-packages` (332 MB, 24 пакета; лог `/tmp/datacluster-stage12-checks/00-nuget-cache-copy.log`, `EXIT=0`), как предусмотрено планом §11.4 и AGENTS.md; файлы репозитория/версии пакетов не менялись.
- `[PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev`: publish 6 s, docker build → `ready in 6 s`.
- `[PHASE] e2e-static: panel-image datacluster/startup-panel:dev`: publish 4 s, docker build → `ready in 5 s`.
- `[PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev`: `npm ci` 2 s, SPA build 1 s, publish 6 s, docker build → `ready in 9 s`.
- `[PHASE] e2e-static: service probe image 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`: `already present in 0 s`.
- `[PHASE] e2e-prepare: done in 40 s — tests can be run`
- `EXIT=0`.

Все три образа (`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`) пересобраны на хосте с `[PHASE]`-метками и таймингом; в образы упаковываются только артефакты publish (SDK-стадии в контейнере нет — по логу `dotnet publish ... (host)`).

## 7. Интеграционные серии (§11.5): телеметрия и зачистка

### 7.1. `AdminPanel.IntegrationTests`

Команда — буквально из плана §11.5, полный лог: `/tmp/datacluster-stage12-checks/gate-integration-adminpanel.log`.

- `Passed!  - Failed:     0, Passed:    11, Skipped:     0, Total:    11, Duration: 3 s`
- `EXIT=0`
- Строк `Failed!`/`Skipped > 0` нет. Новый `SeedHarnessIntegrationTests` входит в 11 passed (10 существующих + 1 `[Fact]`).

Телеметрия и зачистка (лог `/tmp/datacluster-stage12-checks/11.5-adminpanel-post-check.log`, детали артефактов — `11.5-adminpanel-artifacts-detail.log`):

- До серии: 176 каталогов `/tmp/datacluster-adminpanel-it-dcadm-*`, контейнеров нет, сетей кроме `bridge/host/none` нет, томов 241.
- После серии: 184 каталога, то есть **8 новых** (список — `adminpanel-new-dirs.txt`): `dcadm-02e453b9843d`, `dcadm-2f9f78f9eb87`, `dcadm-36c6de9be2b7`, `dcadm-52add38009c0`, `dcadm-84c8be28b20d`, `dcadm-92a117ef88ce`, `dcadm-b88019846071`, `dcadm-ba3fa3ffe026`.
- У всех 8 новых каталогов `reason.txt=success`; присутствуют `docker-inspect.txt` (~8 KB, контейнер `dcadm-<tag>-etcd`, `State.Status=running`), `docker-logs.txt` (~9.8 KB, лог etcd), `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`, `docker-rm.txt`, `environment.txt` (16 записанных ключей `/etcd/**`, `/settings/**`, `/workers/api_tls/**` — как в `SeedAsync`), `reason.txt`. Телеметрия снята до удаления (inspect/logs содержат живой контейнер и лог etcd).
- После серии контейнеров `dcadm-*` — 0; сетей кроме `bridge/host/none` — нет; новых томов относительно pre-state — 0 (241 → 241).
- `[PHASE]`-строк в логе нет (серия 3 с; ни одна фаза не превысила 60 с).
- Секреты: значение тестового пароля в новых артефакт-каталогах и в логе серии не встречается (скан по префиксу, только имена файлов — пусто).
- Чужие ресурсы не трогались; own-only teardown сработал (ассерт чистоты внутри фикстуры + внешняя проверка docker).

### 7.2. `EtcdNode.IntegrationTests`

Команда — буквально из плана §11.5, полный лог: `/tmp/datacluster-stage12-checks/gate-integration-etcdnode.log`. Запущена после завершения и чистой зачистки AdminPanel-серии.

- `Passed!  - Failed:     0, Passed:    94, Skipped:     0, Total:    94, Duration: 4 m 21 s`
- `EXIT=0`
- Строк `Failed!`/`Skipped > 0` нет; 94 = база 93 + 1 `[Fact]` `HarnessSeedTests`. Серия шла 4 m 21 s (< 5 мин), мониторинг старта/хода — по логам и docker-фактам (`etcdnode-progress1..7.log`): на старте подняты `datacluster/etcdnode:dev` и Ryuk, далее активные запросы к etcd/OwnS3 (GET snapshot 200, etcd range 200), признаков зависания не было; по завершении helper Ryuk удалился сам.

Телеметрия и зачистка (логи `/tmp/datacluster-stage12-checks/11.5-etcdnode-post-check.log`, `etcdnode-volumes-inspect.log`, `11.5-etcdnode-cleanup.log`, `11.5-etcdnode-pre-state.log`):

- До серии: 1066 каталогов `/tmp/datacluster-*` (из них 207 `/tmp/datacluster-etcd*`), контейнеров 0, сети только `bridge/host/none`, томов 241.
- После серии появились **4 новых** артефакт-каталога (список — `etcdnode-new-dirs.txt`), все с непустыми логами, снятыми до удаления контейнеров:
  - `/tmp/datacluster-etcdl-it-0aea98a5`: `node1-0aea98a5.log` 641 695 B, `node2-0aea98a5.log` 100 415 B, `node3-0aea98a5.log` 133 305 B;
  - `/tmp/datacluster-etcdn-it-3f4551e2`: `node1.log` 1 254 379 B, `node2.log` 229 003 B, `node3.log` 990 284 B;
  - `/tmp/datacluster-etcdn-services-e1466133`: inspect+log для `node1`, `node2`, `node3` и `foreign` (inspect 18–19 KB и 7 411 B; логи 128 559 / 96 806 / 323 877 B, `foreign.log` 0 B);
  - `/tmp/datacluster-etcds-it-07e48b7f`: `node-a-3.log` 97 421 B.
- **Отклонение §10/§11.5 — телеметрия membership-фикстуры не снята:** `/tmp/datacluster-etcdm-it-*` в этом прогоне не создан (0 каталогов; в baseline и во всех прошлых прогонах — 0). Фикстура `EtcdMembershipEnvironment` использовалась тестами состава (`SettingsFromEtcdTests.cs:528`, `MemberApiBehaviorTests.cs:14`, `MembershipProcessTests.cs:20`), серия прошла 94/94; её `DisposeAsync` (`EtcdMembershipEnvironment.cs:108–135`) должен снимать docker-логи etcd-seed и контейнеров сети до удаления. Доказано, что это **предсуществующий дефект телеметрии вне диффа задачи 12**: блок `:108–135` в диффе не менялся (`git diff 9b111bf` по телеметрии пуст; `git log -L 108,136:...` — единственный коммит `95f15f4` этапа 2), каталогов `etcdm-it-*` нет и в истории (`stage-3/review.md`, `stage-6/task-5-report.md:234`, `stage-7/task-5-report.md:59`, `stage-10/task-6-report.md:188`, `stage-11-checks/etcdnode-telemetry.log` — только 4 других каталога, `task-2-report.md:71`). По имеющимся логам причина — либо пустой вывод `DockerLogsAsync` (`:114–118`), либо проглоченное `catch (Exception) {}` (`:132–135`) исключение/сбой сбора; отличить их по логам нельзя, `catch` не пишет диагностику. Косвенно: etcd того же образа в AdminPanel-фикстуре даёт ~9.8 KB docker-логов на каждый из 8 контейнеров (`11.5-adminpanel-artifacts-detail.log`), поэтому пустой вывод маловероятен, вероятнее проглоченное исключение/сбой сбора. Точная причина без инструментирования не доказана; диагностика membership-падений по этим артефактам сейчас невозможна. Вынесено лиду как отдельный дефект (§9.5, логи расследования `12-review-N1-investigation-1..3.log`).
- `[PHASE]`-строк в логе серии нет; новых/изменённых бюджетов нет.
- После серии: контейнеров 0 (включая Ryuk), сети только `bridge/host/none`, новых сетей нет.
- Тома: 241 → 243 после серии; два новых dangling-тома `157ac6e80bf86df33272c15d987e4f123cc0206a557aada69cf42d98f7f05cbf` и `3c32828ec6cc1185e2362a4b6ab0958107eb070b24a98868ec8e4f730fe4bee1`, созданы `2026-12-24T19:54:47Z` (в окне серии), label `com.docker.volume.anonymous`, ссылающихся контейнеров нет. Удалены own-only `docker volume rm` → `RM_EXIT=0`; после зачистки томов **241**, `diff` с pre-state пуст (`DIFF_EXIT=0`), фильтр по своим тегам `dcadm|etcdm|etcdl|etcdn|etcds|datacluster` пуст.
- Секреты: значения тестового пароля в новых артефакт-каталогах и в логе серии не встречаются (скан по префиксам, только имена файлов — пусто).
- Чужие контейнеры/тома/сети не трогались; ручные `docker rm -f`/`prune` не применялись.

## 8. Проверки §11.6: бюджеты, скипы, секреты, TODO

Логи проверок (значения паролей замаскированы): `/tmp/datacluster-stage12-checks/11.6-checks.log` (первый проход) и `/tmp/datacluster-stage12-checks/11.6-final-checks.log` (повтор на финальном чистом состоянии после отката побочного эффекта `E2ePrepare`, см. §9); финальный статус и скан секретов — `00-final-state-and-secret-scan.log`.

### 8.1. Бюджеты

Прочитан весь дифф `git diff 9b111bf -- src` (в маскированном виде — логи `11.6-checks.log` и `11.6-final-checks.log`):

- `EtcdContainerFixture`: `WaitReadyAsync` не изменён (50 попыток × 200 мс, `HttpClient` 2 с); новый `CreateGateway()` использует тот же `HttpClient { Timeout = TimeSpan.FromSeconds(3) }`, что и прежний `_gateway`/`NewGateway()`; `EnableAuthAsync` — три существующих auth-вызова, новых таймеров/`Task.Delay` нет.
- `EtcdMembershipEnvironment`: `WaitReadyAsync` не изменён (30 попыток × (проба 3 с + пауза 1 с), ≈120 с worst case); удалён только `_enableAuth`-режим; `HttpClient` 10 с, `WaitOwnS3ReadyAsync` 30 × 1 с, таймауты S3 7.5 с — без изменений.
- `EtcdNodeApiFactory`: `HttpClient { Timeout = TimeSpan.FromSeconds(7.5) }` сохранён (существующий), добавлены только `EtcdCredentialStore`/`EtcdRootPassword`.
- `EtcdApiTests`: удалён анонимный `EtcdGateway` с 7.5 с, заменён на `env.Gateway` (тот же кредовый шлюз фикстуры).
- Новые тесты: `SeedHarnessIntegrationTests` — `HttpClient` 3 с (как у существующего `_gateway`), `HarnessSeedTests` — `HttpClient` 3 с (существующий бюджет); новых таймеров/`Task.Delay` нет.
- Изменений численных бюджетов в диффе нет; `git diff 9b111bf -- src` содержит только 7 тестовых файлов (см. §2/§3).

### 8.2. Скипы и результаты 9 серий

- 7 юнит-логов (§5) и 2 интеграционных лога (§7): в каждом ровно одна строка `Passed!`, `Failed: 0`, `Skipped: 0`, `EXIT=0`.
- Скан изменённых тестовых проектов на `Skip =`/`[Fact(Skip`/`[Theory(Skip`: `git diff --name-only 9b111bf -- src/tests/DataCluster.AdminPanel.IntegrationTests src/tests/DataCluster.EtcdNode.IntegrationTests | xargs grep -nE 'Skip[[:space:]]*=|\[(Fact|Theory)\(Skip'` — пусто, `EXIT=1`.

### 8.3. Секреты

- Значения тестовых паролей — только в константах фикстур (`EtcdTestPassword` в `EtcdContainerFixture.cs:27`, `TestPassword` в `EtcdMembershipEnvironment.cs:31`) и в `credentials.Set(...)`/`AuthUserAddAsync(...)`; в `EtcdNodeApiFactory` — свойство `EtcdRootPassword` со значением по умолчанию `EtcdMembershipEnvironment.TestPassword` (`:24`) и `credentials.Set("root", EtcdRootPassword)` (`:39`), значение не логируется и не возвращается.
- Grep по символам `EtcdTestPassword|EtcdRootPassword|TestPassword` в указанных планом путях: в исходниках — только объявления/`Set`/`AuthUserAddAsync`/`Should` (строки `EtcdContainerFixture.cs:27,133,193`; `EtcdMembershipEnvironment.cs:31,78,98`; `EtcdNodeApiFactory.cs:24,39`); плюс ожидаемые совпадения в скомпилированных бинарниках `obj/`/`bin/` (grep печатает только «Binary file … matches», без содержимого). В текстах ошибок/логах значений нет.
- В отчёте и в логах значения паролей не приводятся. При съёме grep-гейта §11.1 в лог попала строка с литералом константы — она замаскирована (`***MASKED***`, лог `11.1-sanitize2.log`, проверка: вхождений литерала 0); последующие проверки секретов выполняются с маскированием. Скан артефактов и логов AdminPanel и EtcdNode на литералы — пусто (только имена файлов, §7.1/§7.2). Финальный скан всех `*.log` в `/tmp/datacluster-stage12-checks/` и самого отчёта на префиксы тестовых паролей — `NONE` (`00-final-state-and-secret-scan.log`).

### 8.4. TODO/FIXME и гигиена

- `git diff 9b111bf -- src | grep -nE '^\+.*(TODO|FIXME)'` — пусто, `EXIT=1`.
- `git diff --check` — пусто, `EXIT=0`.
- `git status --short` на финальном состоянии — см. §9 (ожидаемые untracked документы этапа + чужой `src/.idea/`).
- Ревью: план принят до правок; после правок — ревью diff (`REVIEW.md` §5); любая правка после апрува аннулирует его. Исполнитель задачи 3 код не менял, коммиты не делал.

## 9. Отклонения, провалы, инфраструктурные обходы

### 9.1. Провалы/флаки

- Провалов тестов, скипов, несовпавших счётчиков и `EXIT!=0` нет: все 7 юнит-серий, обе интеграционные серии, Release-сборка и `E2ePrepare` завершились с ожидаемыми результатами с первого прогона. Перезапусков не было; нестабильных тестов не обнаружено.

### 9.2. Побочный эффект `E2ePrepare` — `wwwroot/index.html` (откачен к HEAD)

- `DataCluster.E2ePrepare` (`adminpanel-image`, `npm run build` на хосте) пишет SPA в `src/DataCluster.AdminPanel.Api/wwwroot`; из-за этого отслеживаемый `src/DataCluster.AdminPanel.Api/wwwroot/index.html` изменился (`index-DnU3vIbd.js` → `index-CyKTt7Rc.js`, 1 строка; diff снят в `00-wwwroot-state.log`). Это побочный эффект сборки, а не правка задачи 12 (как и на этапах 9/10/11); `wwwroot/assets/` — git-ignored и в дифф не входит.
- Изменение откатано к HEAD: `git restore -- src/DataCluster.AdminPanel.Api/wwwroot/index.html` → `RESTORE_EXIT=0` (`00-wwwroot-restore.log`); после отката `git status --short` — только `?? review.md`, `?? task-3-report.md`, `?? src/.idea/`; финальный `git diff --name-only 9b111bf -- src/DataCluster.AdminPanel.Api/wwwroot` пуст. Финальные проверки §11.1/§11.6 перезапущены на чистом состоянии (`11.1-final-diff-and-grep-gates.log`, `11.6-final-checks.log`, `00-final-state-and-secret-scan.log`) — ровно 8 путей, `src/DataCluster.*` пусто.
- Ignored-артефакты `src/DataCluster.AdminPanel.Api/wwwroot/assets/` обновлены сборкой и не коммитятся. Лиду: при необходимости обновить tracked `index.html` — отдельное решение вне задачи 3.

### 9.3. Инфраструктурный обход NuGet для `E2ePrepare`

- `NUGET_PACKAGES=/tmp/datacluster-stage12-checks/nuget-packages` заполнен копией из `/tmp/datacluster-stage10-checks/nuget-packages` (332 MB, 24 пакета; `00-nuget-cache-copy.log`, `EXIT=0`), как предусмотрено планом §11.4/AGENTS.md; версии пакетов и `Directory.Packages.props` не менялись, штатный гейт реально прошёл (`EXIT=0`, три образа). Release-сборка и тесты прошли без `RestoreConfigFile`/`NuGetAudit=false`.

### 9.4. Маскирование секрета в логе

- При первом съёме grep-гейта §11.1 (`CreateGateway|EtcdTestPassword|EnableAuthAsync`) grep вывел строку `EtcdContainerFixture.cs:27` с литералом константы. Лог немедленно замаскирован (`***MASKED***`, `11.1-sanitize2.log`: вхождений литерала 0), скрипт гейтов исправлен на маскирование, финальные проверки выполнены с маскированием; в отчёте и остальных логах значений паролей нет (`00-final-state-and-secret-scan.log` — `NONE`).

### 9.5. Отклонение §10/§11.5 — предсуществующий дефект телеметрии `EtcdMembershipEnvironment` (`etcdm-it`)

- **Квалификация:** отсутствие каталогов `/tmp/datacluster-etcdm-it-*` — это отклонение/неполное выполнение §10 и §11.5 в части обязательной телеметрии membership-фикстуры (план `plan.md:877–880,1026–1030` перечисляет `etcdm-it-*` среди артефактов, снимаемых до удаления). Снято бездоказательное «не провал гейта §11.5»: счётчики серии (`94/0/0`, `EXIT=0`) и зачистка контейнеров/сетей/томов чистые, но телеметрия этой фикстуры за прогон не подтверждена; при падении membership-тестов диагностировать его по артефактам было бы нечем.
- **Факты этого прогона:** до серии `etcdm-it: 0` (`etcdnode-artifact-structure.log:34–40`), после серии `etcdm-it: 0` (`11.5-etcdnode-post-check.log:46–51`), `ls -d /tmp/*etcdm*` — `NONE` (`etcdnode-volumes-inspect.log:36–37`). Остальные 4 префикса созданы с непустыми логами/inspect (§7.2). Фикстура `EtcdMembershipEnvironment` использовалась (`SettingsFromEtcdTests.cs:528`, `MemberApiBehaviorTests.cs:14`, `MembershipProcessTests.cs:20`), тесты серии прошли.
- **Почему это дефект телеметрии, а не «пустые логи»:** `EtcdMembershipEnvironment.DisposeAsync` (`:108–135`) снимает `docker logs --tail 20000` с etcd-seed и контейнеров сети до удаления; каталог создаётся при `seedLogs.Length > 0` (`:114–118`), а любое исключение глушится `catch (Exception) { }` (`:132–135`) без записи. По логам нельзя отличить пустой вывод `DockerLogsAsync` от проглоченного исключения/сбоя сбора; косвенно пустой вывод маловероятен — etcd того же образа в AdminPanel-фикстуре дал ~9.8 KB логов на каждый из 8 контейнеров (`11.5-adminpanel-artifacts-detail.log:2–9,51–53`). Точная причина (какой вызов/исключение) из имеющихся артефактов не устанавливается: в `catch` нет диагностики, инструментирование/перезапуск не выполнялись.
- **Предсуществование (вне диффа задачи 12):** код телеметрии `:108–135` не менялся — `git diff 9b111bf` по этим строкам пуст (`NO_CHANGES_TO_TELEMETRY`, `12-review-N1-investigation-2.log:50–51`), `git log -L 108,136` показывает единственный коммит `95f15f4` «Этап 2: тесты, DataCluster.E2ePrepare и образ узла» (`:48–49`); `etcdm-it-*` отсутствовал во всех исторических прогонах: `stage-3/review.md` (несколько проходов), `stage-6/task-5-report.md:234`, `stage-7/task-5-report.md:59`, `stage-10/task-6-report.md:188`, `stage-11-checks/etcdnode-telemetry.log` (4 каталога, без `etcdm-it`), `stage-12/task-2-report.md:71,78`; в baseline этапа 12 — 0.
- **Вывод для лида:** это отдельный предсуществующий дефект телеметрии `EtcdMembershipEnvironment` (вероятно, проглоченное исключение/сбой сбора `docker logs`; точная причина требует инструментирования), не регрессия задач 0–2; исправление — отдельной задачей вне этапа 12 (код в задаче 3 не меняется). Гейт §11.5 по счётчикам и зачистке пройден, но требование §10/§11.5 о телеметрии `etcdm-it-*` в этом прогоне не выполнено и вынесено лиду.

## 10. Непроверенное

- Живой контур/приёмочный прогон стартовой панели (этап 13) не проверялся — вне объёма этапа 12 (план §2, §12).
- Ревью плана/диффа и приёмка этапа — за ревьюером/лидом; исполнитель задачи 3 код не правил и коммиты не делал.
- Повторные прогоны серий (стабильность во времени) не выполнялись: все серии зелёные с первого прогона, оснований для повторов/анализа флаков не было.
- Точная причина отсутствия каталога `/tmp/datacluster-etcdm-it-*` (пустой вывод `DockerLogsAsync` либо проглоченное исключение/сбой сбора в `EtcdMembershipEnvironment.cs:132–135`) по имеющимся логам не различима: `catch (Exception)` не пишет диагностику; инструментирование и перезапуск не выполнялись. Доказано, что дефект предсуществующий (вне диффа задачи 12; `git log -L` → `95f15f4`, история этапов 3–11); исправление — отдельная задача вне этапа 12 (§9.5).
- Значения тестовых паролей в отчёте намеренно не приводятся; проверка секретов выполнена по символам/префиксам без раскрытия значений.

## 11. Итог

- **Гейт §11 по диффу, grep, сборке и счётчикам пройден:** границы диффа — ровно 8 путей §11.1 (1 `arch/` + 2 A + 5 M в `src/tests`), production/deploy/docker/frontend/юнит-тесты/чужие этапы не затронуты; все grep-гейты совпали; Release-сборка 0 предупреждений/0 ошибок (`EXIT=0`); 7 юнит-серий 126/511/70/85/28/160/154 (0 failed/0 skipped, `EXIT=0`); `E2ePrepare` — три образа, `done in 40 s — tests can be run`, `EXIT=0`; `AdminPanel.IntegrationTests` — 11 passed (3 s), `EXIT=0`; `EtcdNode.IntegrationTests` — 94 passed (4 m 21 s), `EXIT=0`.
- **Отклонение §10/§11.5:** телеметрия `/tmp/datacluster-etcdm-it-*` не снята (0 каталогов в этом прогоне, baseline и истории этапов 3–11) — предсуществующий дефект телеметрии `EtcdMembershipEnvironment` (`EtcdMembershipEnvironment.cs:108–135`, вне диффа задачи 12; `git log -L` → `95f15f4` этапа 2; вероятно проглоченное `catch (Exception)` исключение/сбой сбора, точная причина без инструментирования не доказана). Неполное выполнение §10/§11.5 в части телеметрии membership-фикстуры; вынесено лиду как отдельный дефект (§9.5).
- **Телеметрия/зачистка:** AdminPanel — 8 новых артефакт-каталогов `reason.txt=success` с docker inspect/logs/ps/network/volume, контейнеров/сетей/новых томов нет; EtcdNode — 4 новых артефакт-каталога с логами/inspect (etcdl/etcdn/etcdn-services/etcds; без `etcdm-it`, см. отклонение выше), контейнеров/сетей нет, 2 собственных анонимных dangling-тома удалены own-only, томов 241 = baseline; чужие ресурсы не тронуты.
- **Флаков/провалов:** нет. **Секреты:** в отчёт и логи значения не попали (маскирование применено, финальный скан пуст). **Коммиты:** не делались.
- **Файлы:** единственный изменённый/созданный отслеживаемый файл в репозитории — этот отчёт `docs/superpowers/2026-12-20-etcd-gateway/stage-12/task-3-report.md`; ignored `src/DataCluster.AdminPanel.Api/wwwroot/assets/` обновлены сборкой `E2ePrepare` и не коммитятся (см. §9.2); полные логи — в `/tmp/datacluster-stage12-checks/`.
