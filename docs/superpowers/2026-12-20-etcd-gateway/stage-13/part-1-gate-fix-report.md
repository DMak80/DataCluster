# Этап 13, часть 1 — точечное исправление падений интеграционной серии

Ветка: `feat-etcd-gateway`, worktree `.worktrees/feat-etcd-gateway`, база HEAD = `14afbe4`.
Цель: устранить корневую причину падений `MembershipProcessTests` (6 фейлов), подтвердить полный прогон `EtcdNode.IntegrationTests` и гейты §6.1.
Разрешение пользователя на исправление ошибки сразу получено лидом; коммиты не делать, бюджеты/таймауты/P/Invoke/NuGet не менять.

Единый env-префикс при каждой команде (не `export`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage14-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage14-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage14-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage14-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`
Все команды — только в фоне (`run_in_background: true`), job id фиксируется, `job_output` `wait ≤ 30 с`, полные логи в `/tmp/datacluster-stage13-checks/` и `/tmp/datacluster-stage14-checks/`.

## Чек-лист

- [x] 1. Сверка с каноном (`arch/etcdnode/processes/a-membership.md` A3/A5, `arch/etcdnode/05-membership.md` §2, `plan-1.md` §2:256–263): `not-in-sync` уже transient; при необходимости — канон ПЕРЕД кодом
- [x] 2. `MembershipProcess.IsTransientMemberError`: `EtcdHttpException` с `not-in-sync` и фактическим текстом etcd 3.5.21 `in sync with leader` в теле (без учёта регистра) → transient независимо от статуса; русский комментарий; прочие Permanent-ветки и классификация `member remove` не тронуты
- [x] 3. Риг `MembershipProcessTests.RunUntilAsync`: логирование результата тика (`Result.IsSuccess/Error`) в телеметрию/сообщение таймаута без секретов/PEM; критерии сходимости и бюджеты не менять; при необходимости — минимальная правка `RecordingPasswordDelivery`
- [x] 4. Release-сборка `src/DataCluster.slnx` — 0 warning / 0 error
- [x] 5. Интеграционная серия `EtcdNode.IntegrationTests --no-build` до финальной строки (94 всего, 0 skipped, 94 passed или точный список/причины фейлов с телеметрией), телеметрия до удаления, own-only зачистка
- [x] 6. Гейты §6.1 по всему дереву (`git diff --check`, старые формулы/`append-only|никогда не удаляется|история ВСЕХ`, `Skip`, P/Invoke) + 7 юнит-серий `--no-build` (128/549/70/89/28/160/154 = 1178)

## Результаты

### 1. Сверка с каноном

Канон уже полностью и явно классифицирует отказ promote отстающего learner как transient, правка канона НЕ потребовалась (факт не дублируется):
- `arch/etcdnode/processes/a-membership.md:114–118`: «etcd отвергает промоут отстающего — transient, ретрай тик; уже-voting — сверка по факту ДО вызова», «transient promote (not-in-sync/5xx/транспорт/недоступность лидера) НЕ удаляет member/контейнер/тома: сохранить PROVISIONING, Failed, ретрай».
- `arch/etcdnode/05-membership.md:54–55`: «**catch-up**: тиковые попытки `member promote` (etcd сам отвергает промоут отстающего learner'а — отказ transient, ретрай тиком)»; `:80–86`: «**Promote**: transient-отказ (`not-in-sync`/отстающий learner, недоступность лидера etcd, HTTP 408/429/5xx, транспортная ошибка, гонка already-voting …) НЕ удаляет member/контейнер/тома: сохранить `PROVISIONING`, вернуть Failed и повторить promote следующим тиком».
- Контракт `stage-13/plan-1.md:256–263`: «Promote: transient-отказ (`not-in-sync`/отстающий learner, …) НЕ удаляет member/контейнер/тома: сохранить `PROVISIONING`, вернуть Failed и повторить promote следующим тиком».

### 2. Production-правка `MembershipProcess.IsTransientMemberError`

Файл: `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs:408–419`. К transient-ветке добавлены проверки тела `EtcdHttpException` (без учёта регистра, независимо от `StatusCode`, в т.ч. HTTP 400): `http.Body.Contains("not-in-sync", ...)` и фактический текст etcd v3.5.21 `http.Body.Contains("in sync with leader", ...)` («etcdserver: can only promote a learner member which is in sync with leader»); комментарий обновлён по-русски. Прочие Permanent-ветки (403/404 и т.п.) и `IsMemberAbsentError`/классификация `member remove` в `RemoveAsync` не менялись. Единственный вызывающий `IsTransientMemberError` — `RollbackOrTransientAsync` внутри `PromoteAsync` (`:346–350`), поэтому transient promote теперь возвращает `Result.Failed` без `RemoveAsync`, сохраняя `PROVISIONING` и ретрая тиками.

### 3. Правка рига `MembershipProcessTests.RunUntilAsync`

Файл: `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs:157–275`. Результат `TickAsync` больше не отбрасывается: `lastTickView = TickResultView(tickResult)` (`ok` либо `err:<тип>: <сообщение>` с отсечением PEM-блока и лимитом 400 символов); `tick=...` добавлен в сэмплы истории и `last tick: ...` — в текст `TimeoutException`. Критерии сходимости, `budgetSec`, задержки и assertions не менялись. `RecordingPasswordDelivery` правки не потребовала: transient promote ретраится на том же learner в `ResumeAsync`, пока он не догонит лидера; тест `AddAsync_PasswordDeliveryFailed_RollsBackMember` завершается на первом тике и `ContainSingle` сохраняется.

Дополнительные минимальные правки рига по итогам телеметрии (согласованы лидом, assertions/бюджеты не ослаблены):
- `RigGateway.ProbeAsync` (`:813`): `endpoint["http://".Length..^ProbeSuffix.Length]` — откусываются только `http://` и `:2379`, в `EtcdNodeName.TryParse` передаётся полное `etcd-node-<i>-<n>`; `IsProbe`/`Rewrite` не менялись.
- `AutoReplace_DeadNode_NewMember` (`:530–543`): в существующий предикат `RunUntilAsync` с тем же `budgetSec: 480` добавлено ожидание удаления ключей выведенного узла (`CleanupOrphanKeysAsync` по канону A6 исполняется следующим тиком после успешного нового члена); финальный `AssertNodeKeysRemovedAsync` сохранён без изменений.

### 4. Release-сборка и обновление образа

- `<env-префикс> dotnet build src/DataCluster.slnx -c Release` → `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`, `EXIT=0` (job `bash-7d2d50d1c76140f6`; полный лог `/tmp/datacluster-stage13-checks/stage13-fix-release-build.log`). Обход NuGet/registry не потребовался.
- Образ `datacluster/etcdnode:dev` до пересборки: `sha256:6fd33341…`, `2026-12-25T11:50:28Z` (устарел относительно правки production) → требуется `DataCluster.E2ePrepare` на свежем Release.
- Первая попытка `DataCluster.E2ePrepare` с предписанным env-префиксом (`stage13-fix-e2e-prepare.log`, `EXIT=134`) упала на `dotnet publish EtcdNode.App` из-за песочницы на `~/.nuget/packages` (инфраструктурный обход через `/tmp` разрешён правилами worktree). Повтор с добавленным `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages` (файлы репозитория и версии пакетов не менялись): `stage13-fix-e2e-prepare2.log`, `[PHASE] e2e-prepare: done in 64 s`, `EXIT=0`; новый образ `datacluster/etcdnode:dev` = `sha256:da92df1e…`, `2026-12-25T13:03:11Z`.
- Повторные Release-сборки после правок: `stage13-fix-release-build2.log` (правка пробы), `stage13-fix-release-build3.log` (расширение `IsTransientMemberError`), `stage13-fix-release-build4.log` (ожидание cleanup в риге) — везде `Предупреждений: 0, Ошибок: 0`, `EXIT=0`.
- После production-правки `IsTransientMemberError` образ пересобран: `stage13-fix-e2e-prepare3.log` (`[PHASE] e2e-prepare: done in 67 s`, `EXIT=0`), финальный `datacluster/etcdnode:dev` = `sha256:0cf3c67d…`, `2026-12-25T14:22:11Z`. После test-only правки (`build4`) образ не пересобирался.

### 5. Интеграционная серия

#### Прогон A (до правки `RigGateway.ProbeAsync`): 7 failed / 87 passed / 0 skipped

Команда (фон, job `bash-03e28ea299364b11`): `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage13-checks/stage13-fix-integration-etcdnode.log 2>&1`, `EXIT=1`.
Финальная строка: `Failed!  - Failed:     7, Passed:    87, Skipped:     0, Total:    94, Duration: 39 m 54 s`.
Пред-состояние (`stage13-fix-docker-pre.log`): 0 контейнеров, 3 сети (bridge/host/none), 243 тома + `pgw-panel-secrets` (чужие не трогать).

**Новая телеметрия (результат тика в риге) вскрыла истинную точку отказа** — не promote `not-in-sync`, а `EnsureNodeAsync` (health-ожидание 60 s):
`last tick: err:ApplicationException: etcd-node-13ad-...: client endpoint http://etcd-node-13ad-...:2379 did not come up within 60 s: bad probe endpoint: http://etcd-node-13ad-...:2379`.
Причина — баг рига `RigGateway.ProbeAsync` (`MembershipProcessTests.cs:813`): `endpoint[ProbePrefix.Length..^ProbeSuffix.Length]` при `ProbePrefix = "http://etcd-node-"` откусывает префикс имени, передавая в `EtcdNodeName.TryParse` строку `<i>-<n>` вместо полного `etcd-node-<i>-<n>`; проба всегда возвращала `bad probe endpoint` → 60 s ожидания → откат `RemoveAsync(..., keepTombstone:true)` → `REMOVING`/новый `<n>`.

Все 7 фейлов — `MembershipProcessTests`, одна причина:
1. `Orphan_ContainerWithoutMember_Removed` [8 m 15 s]
2. `Resume_PromotedMemberWithoutRunningState_Converges` [6 m 11 s]
3. `ScaleUp_TwoManagedNodes_AllStarted` [6 m 15 s]
4. `ScaleDown_RollingRemoval_KeepsQuorum` [4 m 7 s]
5. `SeedLifecycle_RealEtcd_MovesLeaderRemovesSelf_ThenSelfStop` [1 m 3 s]
6. `AutoReplace_DeadNode_NewMember` [8 m 18 s]
7. `AddAsync_PasswordDeliveryFailed_RollsBackMember` [3 m 5 s]

Телеметрия до удаления (`stage13-fix-docker-post1.log`): 1 собственный `testcontainers-ryuk-7a1f1ebc-…`, 3 сети, 245 томов (+2 собственных анонимных), фикстурные каталоги `/tmp/datacluster-etcdm-it-99b8210c/` (`etcd-seed.log` 10305 B) и `/tmp/datacluster-etcdm-it-2fb368e9/` (`etcd-seed.log` 103890 B, `nifty_roentgen.log` 103890 B).
Own-only зачистка (`stage13-fix-cleanup1.log`, `EXIT=0`): удалены свой ryuk-контейнер и 2 новых анонимных тома (`86665529…`, `b3bcad4d…`); финальное состояние ровно пред-состояние (`VOLUMES_EQUAL`, 0 контейнеров, 3 сети, 243 тома + `pgw-panel-secrets`).

#### Минимальная правка рига и прогон B: 6 failed / 88 passed / 0 skipped

Согласовано лидом (разрешение пользователя на исправление найденных ошибок сразу): `MembershipProcessTests.cs:813` — `var name = endpoint["http://".Length..^ProbeSuffix.Length];` (откусываются только `http://` и `:2379`, в `EtcdNodeName.TryParse` передаётся полное `etcd-node-<i>-<n>`); `IsProbe`/`Rewrite` и все assertions/бюджеты не менялись. Release пересобран (`stage13-fix-release-build2.log`, 0 warning/0 error, `EXIT=0`); образ `datacluster/etcdnode:dev` не менялся (production не правился).

Команда (фон, job `bash-00f709e1c3f14809`): `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage13-checks/stage13-fix-integration-etcdnode2.log 2>&1`, `EXIT=1`.
Финальная строка: `Failed!  - Failed:     6, Passed:    88, Skipped:     0, Total:    94, Duration: 34 m 52 s`.
Правка пробы устранила `bad probe endpoint` (все сэмплы `tick=ok`); `AddAsync_PasswordDeliveryFailed_RollsBackMember` начал проходить. Остались 6 исходных фейлов `MembershipProcessTests` (`Orphan_ContainerWithoutMember_Removed`, `Resume_PromotedMemberWithoutRunningState_Converges`, `ScaleUp_TwoManagedNodes_AllStarted`, `ScaleDown_RollingRemoval_KeepsQuorum`, `SeedLifecycle_RealEtcd_MovesLeaderRemovesSelf_ThenSelfStop`, `AutoReplace_DeadNode_NewMember`): `tick=ok`, но `states=[…=REMOVING]`, а в логах seed каждый `ConfChangeAddLearnerNode` через ~110 мс сменяется `ConfChangeRemoveNode` → `RollbackOrTransientAsync` классифицировал отказ promote как permanent.

**Точный текст отказа promote (etcd v3.5.21):** `etcdserver: can only promote a learner member which is in sync with leader` (HTTP 400) — подтверждён по бинарнику etcd из seed-контейнера (`stage13-fix-etcd-strings2.log:35`, `docker cp thirsty_elion:/usr/local/bin/etcd` + `strings`), а не `not-in-sync` с дефисом; поэтому проверка из п. 2 не сработала. Канон (`a-membership.md:114–118`, `05-membership.md:80–86`) использует `not-in-sync` как обозначение «отстающий learner», не предписывая буквальную подстроку HTTP-тела, поэтому канон не менялся (правило уже полное).
Production правка расширена (согласовано лидом): `IsTransientMemberError` дополнительно распознаёт `http.Body.Contains("in sync with leader", StringComparison.OrdinalIgnoreCase)` совместно с `not-in-sync` — независимо от статуса (в т.ч. 400); комментарий по-русски обновлён.

Телеметрия до удаления (`stage13-fix-docker-post2.log`): 0 контейнеров, 3 сети, 245 томов (+2 собственных анонимных); фикстурные каталоги `/tmp/datacluster-etcdm-it-aa6dd19d/` (`etcd-seed.log` 10305 B) и `/tmp/datacluster-etcdm-it-c3408cc7/` (`etcd-seed.log` 298555 B, `epic_goldstine.log` 298555 B).
Own-only зачистка (`stage13-fix-cleanup2.log`, `EXIT=0`): удалены 2 новых анонимных тома (`6c70ed17…`, `cbd50eba…`); финальное состояние ровно пред-состояние (`VOLUMES_EQUAL`, 0 контейнеров, 3 сети, 243 тома + `pgw-panel-secrets`).

#### Прогон C (после расширения `IsTransientMemberError`): 93 passed / 1 failed / 0 skipped

Команда (фон, job `bash-83e0b47fbf0b42b8`): `<env-префикс> dotnet test … -c Release --no-build > /tmp/datacluster-stage13-checks/stage13-fix-integration-etcdnode3.log 2>&1`, `EXIT=1`.
Финальная строка: `Failed!  - Failed:     1, Passed:    93, Skipped:     0, Total:    94, Duration: 4 m 28 s`. Все 6 исходных фейлов `MembershipProcessTests` ушли; единственный фейл — `AutoReplace_DeadNode_NewMember` [23 s] на `AssertNodeKeysRemovedAsync` (`MembershipProcessTests.cs:552`): tombstone выведенного узла `d3ee34a449ac6132` ещё не удалён, т.к. `CleanupOrphanKeysAsync` (A6) выполняется следующим тиком после сходимости managed=2, а предикат возвращался сразу на тике promote. Устранено добавлением ожидания удаления ключей в тот же предикат с тем же бюджетом 480 с (п. 3).
Телеметрия до удаления (`stage13-fix-docker-post3.log`): 0 контейнеров, 3 сети, 245 томов (+2 собственных), каталоги `/tmp/datacluster-etcdm-it-e3ba5abc/` и `/tmp/datacluster-etcdm-it-fb0f53bc/` (`etcd-seed.log` 57035 B, `condescending_napier.log` 57035 B). Own-only зачистка (`stage13-fix-cleanup3.log`, `EXIT=0`, `VOLUMES_EQUAL`): удалены 2 новых анонимных тома (`ac2379c8…`, `f86d209a…`).

#### Прогон D (финальный, после правки ожидания cleanup): 94 passed / 0 failed / 0 skipped

Команда (фон, job `bash-883ca1023f094e9d`): `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage13-checks/stage13-fix-integration-etcdnode4.log 2>&1`, `EXIT=0`.
Финальная строка: `Passed!  - Failed:     0, Passed:    94, Skipped:     0, Total:    94, Duration: 4 m 17 s`.
Телеметрия до удаления (`stage13-fix-docker-post4.log`): 0 контейнеров, 3 сети, 245 томов (+2 собственных анонимных), каталоги `/tmp/datacluster-etcdm-it-259e8c18/` (`etcd-seed.log` 10303 B) и `/tmp/datacluster-etcdm-it-ec780bfa/` (`etcd-seed.log` 55835 B, `youthful_ramanujan.log` 55835 B).
Own-only зачистка (`stage13-fix-cleanup4.log`, `EXIT=0`, `VOLUMES_EQUAL`): удалены 2 новых анонимных тома (`9342ed54…`, `9c6e0c4c…`); финальное состояние ровно пред-состояние (`stage13-fix-docker-pre.log`): 0 контейнеров, 3 сети (bridge/host/none), 243 тома + `pgw-panel-secrets` (чужие не трогались).

### 6. Гейты §6.1 и юнит-серии

Полный лог финальных статических гейтов по всему дереву: `/tmp/datacluster-stage13-checks/stage13-fix-grep-gates-final.log` (job `bash-e573399ab7034ca1`, `EXIT=0`; `--exclude-dir=bin/obj/.git/.idea/node_modules`, ослаблений по исходникам нет): `git diff --check` пусто (`G1_EXIT=0`); старые имена/формулы (`newK|oldK|NextNumber|etcd-node-<k>|<i>-<k>-<n>|least-k|по k`) — пусто (`G2_EXIT=1`); статический SAN — пусто (`G3_EXIT=1`); числовые ключи/`int K` — пусто (`G4_EXIT=1`); `append-only|никогда не удаляется|история выданных имён|история ВСЕХ|все когда-либо выданные` — пусто (`G5_EXIT=1`); `Skip =|\[Skip\]` в `src/tests` — пусто (`G6_EXIT=1`); `DllImport|LibraryImport` в `src` — пусто (`G7_EXIT=1`); `Directory.Packages.props` без изменений (`G8_EXIT=0`). Первый черновой прогон (`stage13-fix-grep-gates.log`) включил `plan-1.md`/`node_modules` и дал нерелевантные совпадения — отброшен.

Семь юнит-серий `--no-build` на финальном коде (каждая своей командой с env-префиксом, полные логи `stage13-fix-unit-<Проект>.log`, сводка `stage13-fix-unit-summary-final.log`, job `bash-dac8d2b6d9174987`, `EXIT=0`):

| Проект | `Passed!` | `EXIT` |
|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | Failed: 0, Passed: 128, Skipped: 0, Total: 128 | 0 |
| `DataCluster.EtcdNode.UnitTests` | Failed: 0, Passed: 549, Skipped: 0, Total: 549 | 0 |
| `DataCluster.Shared.Core.UnitTests` | Failed: 0, Passed: 70, Skipped: 0, Total: 70 | 0 |
| `DataCluster.Shared.Docker.UnitTests` | Failed: 0, Passed: 89, Skipped: 0, Total: 89 | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | Failed: 0, Passed: 28, Skipped: 0, Total: 28 | 0 |
| `DataCluster.AdminPanel.UnitTests` | Failed: 0, Passed: 160, Skipped: 0, Total: 160 | 0 |
| `DataCluster.StartupPanel.UnitTests` | Failed: 0, Passed: 154, Skipped: 0, Total: 154 | 0 |
| **Итого** | **1178 passed, 0 failed, 0 skipped** | **0** |

### 7. Отклонения, обходы и непроверенное

- **Обход NuGet (инфраструктурный):** `DataCluster.E2ePrepare` при сборке publish на хосте не может писать в `~/.nuget/packages` из-за песочницы (`stage13-fix-e2e-prepare.log`, `EXIT=134`); добавлен `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages` при сохранении предписанного env-префикса. Файлы репозитория, `Directory.Packages.props` и версии пакетов не менялись; сборка и тесты прошли штатно (`EXIT=0`).
- **Отклонение от исходной гипотезы лида:** корневых причин оказалось три, а не одна: (1) баг рига `RigGateway.ProbeAsync` (откушен префикс имени → `bad probe endpoint` → 60 s health-wait и откат); (2) несовпадение буквальной подстроки в production `IsTransientMemberError` (`not-in-sync` против фактического HTTP-тела etcd 3.5.21 `can only promote a learner member which is in sync with leader`, HTTP 400); (3) гонка в риге `AutoReplace_DeadNode_NewMember` (assert ключей до следующего тика `CleanupOrphanKeysAsync`). Все три устранены точечно, с согласования лида, без ослабления assertions и без изменения бюджетов.
- **Не проверено:** живые прогоны `DataCluster.AdminPanel.IntegrationTests` и приёмочный прогон стартовой панели (в задачу не входят); точный HTTP-текст promote не попал в текст `TimeoutException` на зелёном прогоне D (таймаутов нет), но подтверждён по бинарнику etcd v3.5.21 (`stage13-fix-etcd-strings2.log:35`) и факту устранения фейлов после распознавания `in sync with leader`.
- `DataCluster.E2ePrepare` перегенерировал `src/DataCluster.AdminPanel.Api/wwwroot/index.html` (хэш SPA-бандла); как непреднамеренный побочный эффект собрания образов файл возвращён (`git checkout --`, `RESTORE_EXIT=0`).
- Финальная сверка (`stage13-fix-final-status.log`): `git diff --check` пусто (`EXIT=0`), HEAD = `14afbe4` (коммиты не делались); канон `arch/` не менялся (правило «отстающий learner — transient» уже полностью описано); P/Invoke, NuGet, бюджеты/таймауты и `Skip` не добавлялись.
