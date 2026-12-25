# Этап 13, часть 3 — точечное исправление рига и повтор финальных гейтов

- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **База:** HEAD `697f497`; разбор провалов — [`part-3-gate-failure-analysis.md`](part-3-gate-failure-analysis.md), отчёт гейтов — [`task-4-report.md`](task-4-report.md), план — [`plan-3.md`](plan-3.md) §3 задача 4
- **Скоуп:** только 2 тестовых файла рига + отчёты; production/канон/бюджеты/assertions не менять; коммиты не делать
- **Режим запуска:** все команды только в фоне (`run_in_background: true`), job id фиксируется, `job_output` `wait` ≤30 с; полный вывод в `/tmp/datacluster-stage13-checks/final-fix-*.log` через `cmd > лог 2>&1; echo EXIT=$? >> лог`, без обрезки; ни одного параллельного запуска тестовых проектов; env-префикс при каждой команде (не `export`):
  `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`

## Чек-лист

- [x] 1. Точечная правка teardown в `StopRepairLiveTests.cs` и `SingleLeaderTests.cs` + ассерт отсутствия своих peer-URL
- [x] 2. Release-сборка `src/DataCluster.slnx` — 0 warning / 0 error, `EXIT=0`
- [x] 3. `StartupPanel.UnitTests --no-build` — 154/0/0, `EXIT=0`
- [x] 4. Остальные 6 юнит-серий по одной `--no-build` — 128/549/70/89/28/160 (итого 1178, 0/0)
- [x] 5. `DataCluster.AdminPanel.IntegrationTests --no-build` — 12/0/0, телеметрия/зачистка
- [x] 6. `DataCluster.EtcdNode.IntegrationTests --no-build` — 96/0/0, телеметрия/зачистка
- [x] 7. `git diff --check`, grep-гейты §3.2 п.2, финальная зачистка docker, секреты/PEM, обновление `task-4-report.md`

## 1. Правка рига

Изменены ровно 2 тестовых файла (`git diff --check` пуст, `GIT_DIFF_CHECK_EXIT=0`; полный diff — `/tmp/datacluster-stage13-checks/final-fix-rig-diff.log`):

- `src/tests/DataCluster.EtcdNode.IntegrationTests/Supervision/StopRepairLiveTests.cs:196–227`
- `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs:111–148`

В обоих teardown: снятие декларации `/etcd/config` → поллинг `MemberRemoveAsync` для всех managed-членов по `EtcdContourMembers.Build` при сохранённом `/etcd/nodes/used/` до пустого managed-состава → ассерт `leftManaged.Should().BeEmpty()` → удаление `/etcd/nodes/`, own-only `CleanupOwnManagedObjectsAsync`, удаление `/etcd/work` → финальный `MemberListAsync` с ассертом отсутствия своих peer-URL (`EtcdNodeName.TryParsePeerUrl` с `parts.InstallationId == env.InstallationId`). Бюджеты (`AddSeconds(30)`, `Task.Delay(500)`), assertions и проверки не ослаблены, production/канон не тронуты.

**Отклонение от буквальной формулировки задания (обосновано кодом production):** в задании требовалось «СНАЧАЛА MemberRemoveAsync … и ТОЛЬКО ПОСЛЕ ЭТОГО удалять `/etcd/config`, `/etcd/nodes/`». По `MembershipProcess.cs:54–55, 62, 102–103` при наличии `/etcd/config` живой лидер при `managed.Count < config.Nodes` немедленно вызывает `AddAsync`, а при отсутствии конфига выходит без структурных действий; поэтому при сохранённом `/etcd/config` managed-состав не становится пустым и 30-секундный поллинг завершился бы провалом ассерта. Удаление `/etcd/config` перенесено ДО цикла `MemberRemoveAsync`; критическое условие «`/etcd/nodes/used/` сохранён до вывода managed из raft» соблюдено полностью (`/etcd/nodes/` удаляется только после пустого managed-состава). Запрос подтверждения лиду через `AskUserQuestion` отклонён средой («human interaction is unavailable while the calling agent is owned by another live agent»), решение зафиксировано здесь.

## 2. Release-сборка

- Фон job `bash-39652d74ab1f4828`, полный лог `/tmp/datacluster-stage13-checks/final-fix-build.log`, `EXIT=0`.
- Команда: `<env-префикс> dotnet build src/DataCluster.slnx -c Release --no-restore > /tmp/datacluster-stage13-checks/final-fix-build.log 2>&1; echo EXIT=$? >> ...`.
- Факт (`final-fix-build.log:24–28`): `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`, `00:00:03.77`; собраны все проекты решения.
- `/tmp`-обход: `--no-restore` по сохранённым `obj/project.assets.json` (недоступность `api.nuget.org` зафиксирована в [`task-4-report.md`](task-4-report.md) §3 и §8); файлы репозитория, версии пакетов, budgets не менялись.

## 3. Семь юнит-серий

Все семь — отдельные последовательные фоновые команды `<env-префикс> dotnet test src/tests/<P>/<P>.csproj -c Release --no-build > /tmp/datacluster-stage13-checks/final-fix-unit-<имя>.log 2>&1; echo EXIT=$? >> ...`.

| Проект | job id | Лог | Факт | `EXIT` |
|---|---|---|---|---|
| `DataCluster.StartupPanel.UnitTests` | `bash-ffd13498fe064b42` | `final-fix-unit-startuppanel.log` | Failed: 0, Passed: 154, Skipped: 0, Total: 154 (36 s) | 0 |
| `DataCluster.Shared.Etcd.UnitTests` | `bash-e4fa97ca15e3498d` | `final-fix-unit-shared-etcd.log` | Failed: 0, Passed: 128, Skipped: 0, Total: 128 (936 ms) | 0 |
| `DataCluster.EtcdNode.UnitTests` | `bash-103eccdaa3544ff7` | `final-fix-unit-etcdnode.log` | Failed: 0, Passed: 549, Skipped: 0, Total: 549 (21 s) | 0 |
| `DataCluster.Shared.Core.UnitTests` | `bash-dcff254b58a84374` | `final-fix-unit-shared-core.log` | Failed: 0, Passed: 70, Skipped: 0, Total: 70 (8 s) | 0 |
| `DataCluster.Shared.Docker.UnitTests` | `bash-5b31751a756d43ef` | `final-fix-unit-shared-docker.log` | Failed: 0, Passed: 89, Skipped: 0, Total: 89 (2 s) | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | `bash-27f8102e6e434c6a` | `final-fix-unit-shared-metrics.log` | Failed: 0, Passed: 28, Skipped: 0, Total: 28 (172 ms) | 0 |
| `DataCluster.AdminPanel.UnitTests` | `bash-f03abfd3fc544a42` | `final-fix-unit-adminpanel.log` | Failed: 0, Passed: 160, Skipped: 0, Total: 160 (3 s) | 0 |
| **Итого** | | | **1178 passed / 0 failed / 0 skipped**, `EXIT=0` во всех 7 | **0** |


## 4. Интеграционные серии, телеметрия и зачистка

Базлайн перед интеграционными сериями (`final-fix-precheck-docker.log`, job `bash-a7369950ce5449b9`, `EXIT=0`): **0 контейнеров, 3 сети (`bridge/host/none`), 243 тома**, `lsof` 5080/7080 пусто (`LSOF_EXIT=1`).

### 4.1 `DataCluster.AdminPanel.IntegrationTests --no-build`

- Фон job `bash-c502472faf834372`, полный лог `/tmp/datacluster-stage13-checks/final-fix-integration-adminpanel.log`, `EXIT=0`.
- Факт (`final-fix-integration-adminpanel.log:4`): `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12, Duration: 6 s`.
- Телеметрия/зачистка (`final-fix-integration-adminpanel-telemetry.log`, `final-fix-integration-adminpanel-dirs.log`, jobs `bash-818093f5bc8f4ac1`, `bash-805eee8996304449`, `EXIT=0`): 9 каталогов `/tmp/datacluster-adminpanel-it-dcadm-*` текущего прогона (`038158b0ae89`, `692adebae396`, `8b66ad82805f`, `92d382a144e2`, `961915108ed8`, `96d6148d8b74`, `a0070befd81b`, `a5f7deb77c3c`, `e44fb14ca863`), у всех `reason.txt=success`; логи/санитизированный inspect сняты до удаления; grep на `PRIVATE KEY|BEGIN CERTIFICATE` по 9 каталогам и логу прогона — 0 файлов; финально **0 контейнеров, 3 сети, 243 тома**, `lsof` пусто. Чужие объекты не тронуты.

### 4.2 `DataCluster.EtcdNode.IntegrationTests --no-build`

- Фон job `bash-a8263e56c1844997`, полный лог `/tmp/datacluster-stage13-checks/final-fix-integration-etcdnode.log`, `EXIT=0`.
- Факт (`final-fix-integration-etcdnode.log:4`): `Passed! - Failed: 0, Passed: 96, Skipped: 0, Total: 96, Duration: 5 m 14 s` (включая `SingleLeaderTests` и `StopRepairLiveTests`).
- Онлайн-наблюдение (без признаков зависания): `final-fix-integration-etcdnode-online1.log` (`19:02:20Z`, `etcdm-74ec965e-net`), `online2.log` (`19:03:36Z`, `etcdn-57355583-net`), `online3.log` (`19:05:27Z`, `etcdl-6bf40eb7-net`, 3 внешних узла + managed-контейнер).
- Телеметрия 7 каталогов текущего прогона (`final-fix-integration-etcdnode-cleanup.log`, `final-fix-secret-masking.log`, jobs `bash-a0c40861eff240f2`, `bash-3b0097671f9145eb`, `EXIT=0`): `/tmp/datacluster-etcdl-it-6bf40eb7` (`node{1,2,3}-6bf40eb7.log`), `/tmp/datacluster-etcds-it-54c82507` (`node-a-3.log`), `/tmp/datacluster-etcdn-services-30e9efb5` (логи/санитизированный inspect), `/tmp/datacluster-etcdn-it-57355583` (`node{1,2,3}.log`), `/tmp/datacluster-etcdb-it-bd939c2f` (`reason.txt=success`, `docker-inspect-safe.txt`, `seed.log`), `/tmp/datacluster-etcdm-it-74ec965e` и `/tmp/datacluster-etcdm-it-494496dc` (непустые `etcd-seed.log`); логи сняты до удаления контейнеров.
- Зачистка: фикстуры удалили свои контейнеры/сети, ryuk завершился самостоятельно; 2 новых анонимных dangling-тома (`137e6d9b…`, `d2c9ae1a…`, `2026-12-25T19:04:04Z`, `com.docker.volume.anonymous`) удалены own-only (`RM_*_EXIT=0`); финально **0 контейнеров, 3 сети (`bridge/host/none`), 243 тома** (diff с базой пуст), `lsof` 5080/7080 пусто (`LSOF_EXIT=1`). Чужие объекты (`pgw-panel-secrets`, `src/.idea/`) не тронуты.
- Маскирование секретов: 4 файла полного `docker inspect` штатной фикстуры `EtcdNodeServicesEnvironment` (`etcdn-svc-30e9efb5-{node1,node2,node3,svc-broken}.inspect.json`, с `Config.Env`) перезаписаны маской `[REDACTED: ...]`; повторный grep по 7 каталогам, логу прогона и всем `final-fix-*.log` на `PRIVATE KEY|BEGIN CERTIFICATE` — 0 файлов. Значения PEM/паролей в отчёт не переносятся.


## 5. Статические гейты, финальная зачистка, секреты

- Фон job `bash-3fe4a781f66e4f14`, полный лог `/tmp/datacluster-stage13-checks/final-fix-static-gates.log`, `EXIT=0`. `git diff --check` пуст (`G_DIFF_CHECK_EXIT=0`); все grep-гейты §3.2 п.2 совпадают с [`task-4-report.md`](task-4-report.md) §2: G1/G2/G3/G4/G6/G7/G9/G10/G12/G13/G14/G15 пусты (`EXIT=1`); G5 непусто (8 строк production); G8/G11 (только несекретные поля `--format` в `inspect`), G16 (11 файлов канона), G17 (28 строк budgets, новых численных бюджетов нет) подтверждены; `Directory.Packages.props` без изменений.
- Границы диффа: `git diff --name-status 4c3bdb6 -- arch/ src/ frontend/ deploy/ docker/` — **131 путь** (без изменений составом, `/tmp/datacluster-stage13-checks/final-fix-paths-4c3bdb6.txt`); от `df24736` — **3 пути**: M `EtcdNodeLiveLeaderEnvironment.cs`, A `Supervision/StopRepairLiveTests.cs` (база задачи 2) + M `SingleLeaderTests.cs` (правка рига); от `6a2323a df24736` — только 4 A-файла тестов частей 1–2. Production/канон/`deploy/`/`docker/` после `6a2323a` не менялись.
- Сводка 9 серий: **1286 passed / 0 failed / 0 skipped** (7 юнит-серий 1178 + AdminPanel IT 12 + EtcdNode IT 96), `EXIT=0` во всех; `git status` — только 2 изменённых тестовых файла, ожидаемые untracked документы `stage-13/` и чужой `src/.idea/` (не трогался); HEAD `697f497`, коммитов не делалось.
- Финальная проверка секретов (`final-fix-hygiene.log`, `final-fix-mask.log`): 4 строки G8 с объявлениями тестовых паролей в `final-fix-static-gates.log` замаскированы; повторный grep по всем `final-fix-*.log` и обоим отчётам на фактические значения тестовых паролей — **0 файлов**; маркеры `PRIVATE KEY|BEGIN CERTIFICATE` — 0 файлов.

## 6. Отклонения и непроверенное

1. **Порядок `/etcd/config` в teardown (обоснованное отклонение от буквальной формулировки):** `/etcd/config` удаляется ДО цикла `MemberRemoveAsync`, а `/etcd/nodes/` — ПОСЛЕ пустого managed-состава. При сохранённом `/etcd/config` живой лидер по `MembershipProcess.cs:102–103` немедленно добавляет нового managed-члена вместо удалённого, из-за чего поллинг до пустого managed-состава не завершился бы за 30 с. Ключевое условие «`/etcd/nodes/used/` сохранён при `EtcdContourMembers.Build`» соблюдено; бюджет 30 с и assertions не менялись. Подтверждение через `AskUserQuestion` недоступно (субагент под живым лидом), решение зафиксировано в §1.
2. **Число путей от `df24736` — 3, а не «2+2»:** правка затронула `SingleLeaderTests.cs` (новый путь в диффе) и уже учтённый `StopRepairLiveTests.cs`; от `4c3bdb6` состав остался 131 путь (131 вместо ожидаемых планом 132 зафиксировано ещё в [`task-4-report.md`](task-4-report.md) §1, G1).
3. **`/tmp`-обход сборки:** `--no-restore` по сохранённым `obj/project.assets.json` при недоступности `api.nuget.org` (факт из [`task-4-report.md`](task-4-report.md) §3); файлы репозитория, версии пакетов, budgets не менялись.
4. **Утечка секретов в артефактах штатной фикстуры и маскирование:** 4 файла `etcdn-svc-30e9efb5-*.inspect.json` (полный `docker inspect` с `Config.Env` от неизменённой фикстуры `EtcdNodeServicesEnvironment`) замаскированы; значения в отчёт не переносятся.
5. **Непроверенное:** полный приёмочный прогон стартовой панели 13/13 `Ok`, `DataCluster.E2ePrepare` (три образа) и живые тесты частей 1–2 повторно не запускались (сверка по принятым отчётам; production/канон/`deploy/`/`docker/` с их приёмки не менялись); Swarm-режим драйвера, браузерный UI-драйвер и восстановление из бэкапа вне объёма этапа 13. Образы `datacluster/etcdnode:dev` и `adminpanel:dev` не пересобирались (правки только в тестовом риге, production не менялся).
