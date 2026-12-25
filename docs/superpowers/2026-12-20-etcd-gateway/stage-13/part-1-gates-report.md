# Этап 13, часть 1 — отчёт о прогоне гейтов

Ветка: `feat-etcd-gateway`, worktree `.worktrees/feat-etcd-gateway`, HEAD = `561b557` (задачи 0 `c2da5f8`, 5 `41b835a`, 6 `561b557`).
План: `stage-13/plan-1.md` §1.2 п.4–5, §4 п.6, §6.
Логи: `/tmp/datacluster-stage13-checks/part1-gate-*`.
Единый env-префикс при каждой команде (не `export`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`

## Чек-лист гейтов

- [x] Гейт 1: границы диффа (30 путей), `git diff --check`, TODO/FIXME, Skip
- [x] Гейт 2: Release-сборка `src/DataCluster.slnx` (0 warning / 0 error)
- [x] Гейт 3: семь юнит-серий `--no-build` (126/537/70/89/28/160/154)
- [ ] Гейт 4: `EtcdNode.IntegrationTests` `--no-build` (94/0/0), телеметрия, зачистка
- [x] Гейт 5: канон-гейты (`arch/etcdnode`, t05, цикл новых формул)

## Гейт 1 — границы диффа

| Команда | Ожидание | Факт | Лог |
|---|---|---|---|
| `git diff --name-status 4c3bdb6 -- arch/ src/ frontend/ deploy/ docker/` | ровно 30 путей: 29 M + 1 A, D нет | 30 строк: 29 M + 1 A, D нет (14 M канон, 9 M production, 1 A + 4 M unit, 2 M integration), `EXIT=0` | `part1-gate-diff-paths.log` |
| `git diff --check` | пусто | пусто, `EXIT=0` | `part1-gate-diff-check.log` |
| `git diff 4c3bdb6 -- src \| grep -nE '^\+.*(TODO\|FIXME)'` | пусто | пусто, `EXIT=1` (нет совпадений) | `part1-gate-diff-todo.log` |
| `git diff --name-only 4c3bdb6 -- src/tests \| xargs grep -nE 'Skip =\|\[Skip\]'` | пусто | пусто, `EXIT=1` (нет совпадений) | `part1-gate-diff-skip.log` |

`docs/superpowers/2026-12-20-etcd-gateway/spec.md` значится как `M` в `git status` (`part1-gate-git-status.log`) — предсуществующее отдельное изменение вне состава 30 путей; не откатывалось и не правилось.

## Гейт 2 — Release-сборка

Команда: `<env-префикс> dotnet build src/DataCluster.slnx -c Release` → `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`, `EXIT=0`. Лог: `part1-gate-build-release.log`. Обход NuGet/registry не потребовался.

## Гейт 3 — юнит-серии

Каждая серия — отдельная команда `<env-префикс> dotnet test src/tests/<Проект>/<Проект>.csproj -c Release --no-build`, последовательно, полный лог `part1-gate-unit-<Проект>.log`.

| Проект | Ожидаемый `Passed!` | Фактический `Passed!` | `EXIT` | Лог |
|---|---|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | Failed: 0, Passed: 126, Skipped: 0, Total: 126 | Failed: 0, Passed: 126, Skipped: 0, Total: 126 | 0 | `part1-gate-unit-DataCluster.Shared.Etcd.UnitTests.log` |
| `DataCluster.EtcdNode.UnitTests` | Failed: 0, Passed: 537, Skipped: 0, Total: 537 | Failed: 0, Passed: 537, Skipped: 0, Total: 537 | 0 | `part1-gate-unit-DataCluster.EtcdNode.UnitTests.log` |
| `DataCluster.Shared.Core.UnitTests` | Failed: 0, Passed: 70, Skipped: 0, Total: 70 | Failed: 0, Passed: 70, Skipped: 0, Total: 70 | 0 | `part1-gate-unit-DataCluster.Shared.Core.UnitTests.log` |
| `DataCluster.Shared.Docker.UnitTests` | Failed: 0, Passed: 89, Skipped: 0, Total: 89 | Failed: 0, Passed: 89, Skipped: 0, Total: 89 | 0 | `part1-gate-unit-DataCluster.Shared.Docker.UnitTests.log` |
| `DataCluster.Shared.Metrics.UnitTests` | Failed: 0, Passed: 28, Skipped: 0, Total: 28 | Failed: 0, Passed: 28, Skipped: 0, Total: 28 | 0 | `part1-gate-unit-DataCluster.Shared.Metrics.UnitTests.log` |
| `DataCluster.AdminPanel.UnitTests` | Failed: 0, Passed: 160, Skipped: 0, Total: 160 | Failed: 0, Passed: 160, Skipped: 0, Total: 160 | 0 | `part1-gate-unit-DataCluster.AdminPanel.UnitTests.log` |
| `DataCluster.StartupPanel.UnitTests` | Failed: 0, Passed: 154, Skipped: 0, Total: 154 | Failed: 0, Passed: 154, Skipped: 0, Total: 154 | 0 | `part1-gate-unit-DataCluster.StartupPanel.UnitTests.log` |

## Гейт 4 — интеграционная серия, телеметрия и зачистка

**ГЕЙТ НЕ ПРОЙДЕН (6 failed / 88 passed / 0 skipped, `EXIT=1`).** Перезапуск не выполнялся: требуется анализ логов и согласие лида.

Команда: `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build`, полный лог `part1-gate-integration-etcdnode.log`.
Ожидание: `Passed! - Failed: 0, Passed: 94, Skipped: 0, Total: 94`, `EXIT=0`.
Факт: `Failed!  - Failed:     6, Passed:    88, Skipped:     0, Total:    94, Duration: 35 m 7 s`, `EXIT=1`.

Пред-проверка (`part1-gate-docker-pre.log`, `part1-gate-network-pre.log`, `part1-gate-volume-pre.log`): `docker ps -a` пуст (`EXIT=0`), сетей test-контура нет (только bridge/host/none), предсуществовали 242 анонимных dangling-тома и `pgw-panel-secrets` — чужие не трогались. Остатков от прерванного прогона лида с GUID-именами `etcdm-*`/`etcd-node-*` не было.

Упавшие 6 сценариев — все из `MembershipProcessTests`, одна и та же причина (`System.TimeoutException: membership did not converge ...; last range error: ; deadFacts=[]; leader=1507539787551785700; member[etcd-seed/V:http://etcd-seed:2380]`; в `states` накапливаются `k1=REMOVING, k2=REMOVING, …, k55=REMOVING`, `managed=[]`):
1. `Orphan_ContainerWithoutMember_Removed` [8 m 2 s] — `2 managed started members`, стек `MembershipProcessTests.cs:188` ← `:516`.
2. `Resume_PromotedMemberWithoutRunningState_Converges` [6 m 3 s] — `1 managed started voting member`.
3. `ScaleUp_TwoManagedNodes_AllStarted` [6 m 4 s] — `2 managed started members`.
4. `ScaleDown_RollingRemoval_KeepsQuorum` [3 m 23 s] — `3 managed started members`.
5. `SeedLifecycle_RealEtcd_MovesLeaderRemovesSelf_ThenSelfStop` [33 s] — `1 managed voting started member for seed lifecycle`.
6. `AutoReplace_DeadNode_NewMember` [8 m 9 s] — `2 managed started members`.

Анализ по телеметрии (`/tmp/datacluster-etcdm-it-874b2547/etcd-seed.log`, строки 1352–1372): etcd действительно применяет `ConfChangeAddLearnerNode` для очередного `etcd-node-<k>`, а через ~112 мс — `ConfChangeRemoveNode` того же learner'а. То есть `member add` проходит, затем `AddAsync` откатывает нового члена (`RemoveAsync(..., keepTombstone:true)`), оставляя tombstone `REMOVING` и каждый тик беря следующий `k`. Точный текст ошибки тика (`EnsureNodeAsync`/доставка пароля) в `part1-gate-integration-etcdnode.log` отсутствует: `RunUntilAsync` записывает в `lastError` только ошибку `RangeAsync`, а не результат `MembershipProcess.TickAsync` (`MembershipProcessTests.cs:143–188`).

Телеметрия и зачистка:
- Новый каталог `/tmp/datacluster-etcdm-it-c7770753` (09:56): `etcd-seed.log` 10305 байт, `suspicious_johnson.log` 10305 байт, `telemetry-error.txt` нет.
- Новый каталог `/tmp/datacluster-etcdm-it-874b2547` (10:28, упавшие сценарии): `etcd-seed.log` 300582 байта, `boring_brattain.log` 300582 байта, `telemetry-error.txt` нет.
- После прогона (`part1-gate-docker-post.log`, `part1-gate-network-post.log`, `part1-gate-volume-post.log`): контейнеров test-контура нет, остался только `testcontainers-ryuk-652f8668-...` (собственный, создан прогоном); сетей test-контура нет; появились 2 собственных анонимных dangling-тома (`748ada08…`, `92caa931…`), чужие 242 тома не трогались.
- Own-only зачистка (`part1-gate-cleanup.log`): удалены оба новых анонимных тома (`EXIT=0`) и ryuk-контейнер (`EXIT=0`). Финальное состояние (`part1-gate-docker-final.log`, `part1-gate-network-final.log`, `part1-gate-volume-final.log`): контейнеров 0, сети только bridge/host/none, томов 242 (ровно как до прогона).

## Гейт 5 — канон-гейты

Все команды выполнялись с env-префиксом, полные логи `part1-gate-canon-*.log`.

| Команда | Ожидание | Факт | Лог |
|---|---|---|---|
| `grep -rn -E 'repair\|Repair' arch/etcdnode` | пусто | пусто, `EXIT=1` | `canon-repair.log` |
| `grep -rn -E 'с сохранённым volume\|сохранёнными volume\|Тома надзор не уничтожает\|переживает пересоздание\|ключи очистить\|восстановление окружения' arch/etcdnode` | пусто | пусто, `EXIT=1` | `canon-old-phrases.log` |
| `grep -rn 'восстановление' arch/etcdnode/06-node-supervision.md arch/etcdnode/processes/b-node-supervisor.md` | пусто | пусто, `EXIT=1` | `canon-restoration.log` |
| `grep -rn 'environmentMissing' arch/etcdnode` | пусто | пусто, `EXIT=1` | `canon-env-missing.log` |
| Цикл обязательных новых формул `plan-1.md` §4 п.6 (27 пар файл\|подстрока, `/tmp/datacluster-stage13-checks/canon-formulas.sh`) | пустой stdout, `EXIT=0` | пустой stdout, `EXIT=0` | `canon-formulas.log` |
| `grep -rn 'пересозд' arch/etcdnode` | только external/seed/e-services | 10 строк: `f-api-tls.md:76,104`, `e-services.md:92,110,125,131,160`, `01-agent.md:69`, `00-etcd-contract.md:256`, `README.md:70` — все в разрешённых контекстах (номера строк сдвинуты правками канона), `EXIT=0` | `canon-peresozd.log` |
| `grep -rnw 'REMOVING' arch/etcdnode` | только 06/05/a/enums/00:22 (допустимо b, 08) | строки только в `06`, `05`, `processes/a-membership.md`, `processes/enums.md` и неизменённом `00-etcd-contract.md:22`, `EXIT=0` | `canon-removing.log` |
| `grep -nE 'надзор лидера\|поднимает только другой EtcdNode\|механику перезапуска EtcdNode' arch/roadmap/infrastructure.md` | пусто | пусто, `EXIT=1` | `canon-roadmap-old.log` |
| `grep -n 'полная замена managed-члена' arch/roadmap/infrastructure.md` | обновлённая t05 | строка 35 (`- **Почему отложено**: полная замена managed-члена уже реализована —`), `EXIT=0` | `canon-roadmap-new.log` |
| `git diff --check` | пусто | пусто, `EXIT=0` | `canon-diff-check.log` |

## Отклонения, обходы и непроверенное

- **Отклонение (блокирующее):** гейт 4 не пройден — 6 из 7 тестов `MembershipProcessTests` упали по таймауту сходимости (`Failed: 6, Passed: 88, Skipped: 0, Total: 94`, `EXIT=1`). Причина по логам: `member add` (learner) успешен, затем ~112 мс спустя `member remove` (откат в `AddAsync`), `state` нового `k` → `REMOVING`, `k` растёт до ~55; точная ошибка шага между `member add` и откатом в журнал прогона не попала. Повтор прогона не выполнялся (нужен анализ и согласие лида).
- Шпаргалка `/tmp/datacluster-stage13-checks/part1-gate.sh` использована только для сверки команд: фактически гейты запускались по отдельным командам с именами логов по плану (`part1-gate-unit-<Проект>.log`, `part1-gate-integration-etcdnode.log`), добавлены цикл новых формул §4 п.6 и проверка `пересозд`.
- Обходы NuGet/registry не потребовались: Restore и сборка прошли штатно с предписанным env-префиксом (`api.nuget.org` доступен), `/tmp`-обход не применялся. `DOCKER_CONFIG` с симлинком `cli-plugins` создан в `/tmp/datacluster-stage13-checks/docker-config`.
- Незначительное расхождение номеров строк в `grep 'пересозд'` с таблицей задачи 5 (`f-api-tls.md:76,104`, `01-agent.md:69` вместо `:102`, `:65`): все вхождения остаются в разрешённых файлах/контекстах (external/seed/e-services), managed-канон чист.
- Не проверено: живые тесты задач 1/3/2 и финальная приёмка панели (части 2/3 плана); повторный прогон интеграции после устранения причины падения; `DataCluster.E2ePrepare` (в части 1 не входит).
