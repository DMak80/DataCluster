# План этапа 4: Приёмка (индивидуальные серты управляемых узлов etcdNode)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Устранить блокер N18 arch-first (штатная передача лидерства etcd перед заменой узла-лидера при автоматической ротации сертов) и дефект регистрации фоновых сервисов managed-узла (три разных `DeferredHostedService<TLoop>`), затем провести полную приёмку объединённых этапов 1–3 на новом Release: конвейер гейтов, три локальных E2E-образа, обе интеграционные серии, приёмочный прогон панели старта и отдельный сквозной сценарий ротации трёх managed-узлов с проверкой обоих алертов и отсутствия осиротевших сертов.

**Architecture:** Сначала канон `arch/`, затем исправление регистрации трёх циклов managed-узла и код/тесты N18 (передача лидерства etcd по образцу [arch/etcdnode/processes/d-seed-lifecycle.md](arch/etcdnode/processes/d-seed-lifecycle.md) §2 `TRANSFERRING_LEADER` перед заменой узла-лидера); затем полный повтор приёмки на новом Release с пересборкой образа `datacluster/etcdnode`, телеметрией и own-only зачисткой после каждой серии. Сквозной сценарий опирается на канон [arch/etcdnode/processes/l-etcdnode-server-cert.md](arch/etcdnode/processes/l-etcdnode-server-cert.md) §2–§4, [arch/etcdnode/08-operability.md](arch/etcdnode/08-operability.md) §1, §3, §6 и [arch/adminpanel/03-panels.md](arch/adminpanel/03-panels.md) §3–§4; `arch/` правкой регистрации не меняется (канон [arch/etcdnode/01-agent.md](arch/etcdnode/01-agent.md) §4 и `08-operability.md` §1 уже требует всех трёх циклов на managed).

**Tech Stack:** .NET 11 / C#, `TreatWarningsAsErrors=true`, xUnit v3, Testcontainers, Docker Engine API, React/Vitest, curl, docker compose.

**Spec:** `../spec.md` (§7 «Этап 4»); в worktree этапа 4 `spec.md` отсутствует (неотслеживаемый файл базовой ветки), читать из соседнего worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs/docs/superpowers/2026-12-26-per-node-etcdnode-certs/spec.md` только для чтения, не копируя в репозиторий. Проектные правила: `AGENTS.md` worktree, [TESTS.md](/Users/demakaev/ZCodeProject/TESTS.md), [ARCH.md](/Users/demakaev/ZCodeProject/ARCH.md).

**Worktree:** `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-4`, ветка `feat-per-node-etcdnode-certs-stage-4`, HEAD `460e162` (этапы 1–3 приняты и мержены). ВНЕ своего worktree НЕ править ничего; НЕ коммитить, НЕ пушить, НЕ мержить; `AGENTS.md` и `memory.md` не трогать и не искать.

## Чек-лист ведения плана

- [x] 0. Прочитаны правила, спека §7, проектные `AGENTS.md`, `TESTS.md`, `FLOW.md`, `ARCH.md`, планы и журналы этапов 2–3, канон `arch/`, отчёты ревью с N1–N18, решения пользователя по N18 (вариант (а)) и по дефекту регистрации фоновых сервисов (вариант «а»)
- [x] 1. Каркас плана (шапка, чек-лист, таблица соответствия спеки и задач, порядок, пустые разделы) создан ДО проработки задач; расширен задачами N18
- [x] 2. Раздел «Границы и общие файлы НЕ менять»
- [x] 3. Раздел «Таблица спека → задача»
- [x] 4. Раздел «Порядок исполнения и параллельность»
- [x] 5. Раздел «Задачи» (Фронт N18 с задачами 0А/0В/0Б + 8 задач приёмки, результат записан по мере проработки)
- [x] 6. Раздел «Гейты, телеметрия, зачистка и обход»
- [x] 7. Раздел «Ревью, риски и откат»
- [x] 8. Самопроверка: 318 строк (≤500), без заглушек, ссылки на `arch/` и имена проверены
- [x] 9. Точечно внесён отдельный пункт о найденном и исправляемом нестабильном тесте `DataCluster.StartupPanel.UnitTests` (решение пользователя, [TESTS.md](/Users/demakaev/ZCodeProject/TESTS.md) §5); критерии приёмки, бюджеты и гейты G0–G9 без изменений

## Границы и общие файлы НЕ менять

**Скоуп этапа 4 с учётом решений по N18, дефекту регистрации (вариант «а») и пункту о флаке (вариант «а»):** в своём worktree меняются ТОЛЬКО файлы, перечисленные в задачах 0А–0Б (`arch/etcdnode/processes/l-etcdnode-server-cert.md`, `src/DataCluster.EtcdNode.App/Program.cs`, `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeCertRotationProcess.cs`, юнит-тесты `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/NodeCertRotationProcessTests.cs` и `src/tests/DataCluster.EtcdNode.UnitTests/App/ManagedDeferredLoopsRegistrationTests.cs`, живой интеграционный тест `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/PerNodeCertLiveTests.cs`), файлы отдельного пункта о флаке (`src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`, `src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs`) и `stage-4/plan.md`. `arch/` правкой регистрации НЕ меняется; `SingleLeaderTests.cs:93-103` уже допускает managed-держателя и не правится. Откат применённой правки регистрации к HEAD `460e162` НЕ выполняется. Задачи 1–8 приёмки production-код и канон не меняют. `stage-4/lead-log.md` и отчёты ревью ведутся лидом как неотслеживаемые артефакты (не коммитить). Все артефакты, журналы, кэши и временные обходные файлы — только в `/tmp/datacluster-stage4*` и `/tmp/datacluster-<run>-<guid>/`.

| Файл/ресурс | Причина запрета правки |
|---|---|
| `AGENTS.md`, `AGENTS.base.md`, `ARCH.md`, `TESTS.md` | Правила проекта и канон; читать, не править |
| `arch/**` (кроме `processes/l-etcdnode-server-cert.md`) | Канон принят этапами 1–3; правка arch-first только в рамках задачи 0А |
| `src/**`, `frontend/**`, `docker/**`, `deploy/**` (кроме файлов задач 0Б и файлов пункта о флаке: `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`, `src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs`) | Приёмка фиксированного HEAD `460e162` + точечных правок N18 и устранения флака по решению пользователя; прочие дефекты оформляются отдельной задачей |
| `Directory.Packages.props`, `Directory.Build.props`, `src/DataCluster.slnx` | Запрет правки версий, зависимостей и бюджетов |
| Бюджеты (таймауты/дедлайны) | Менять только по явному согласованию с пользователем; «расширить, чтобы прошло» запрещено |
| Чужие docker-контейнеры/сети/тома, registry `192.168.0.1:5000` | Локально собранные образы в registry класть категорически запрещено; чужое не трогать |
| `docs/superpowers/.../spec.md`, `stage-1..3/plan.md`, `stage-1..3/lead-log.md` | Только чтение |
| `arch/etcdnode/processes/a-membership.md` (A2/A3/A4), `MembershipProcess.ReplaceNamedAsync` | Запрет замены лидера НЕ ослаблять; передача лидерства происходит ДО вызова замены |
| `arch/etcdnode/processes/d-seed-lifecycle.md`, `SeedLifecycleProcess` | Образец move-leader, не менять |
| `arch/etcdnode/01-agent.md` §4, `arch/etcdnode/08-operability.md` §1 | Канон уже требует всех трёх циклов на managed; arch-first правка регистрации не требуется, `arch/**` вне правки 0В |
| `SingleLeaderTests.cs:93-103` | Уже допускает managed-держателя при сохранении проверки единственности `/etcd/leader`; правка не требуется |
| `spec.md`, `AGENTS.md`, `memory.md`, budgets, `Directory.Packages.props`, чужие worktree/контейнеры | Прямой запрет решения пользователя по N18 |

## Таблица «спека → задача»

| Пункт спеки §7 этап 4 / требование `AGENTS.md` | Задача | Артефакт-результат |
|---|---|---|
| Release-сборка на свежем Release, сборка и тесты двумя ОТДЕЛЬНЫМИ командами, env-префикс при команде | 2 | `gates/G1-build.log` (`0 Warning(s)`, `0 Error(s)`) |
| Юнит-серии (вкл. панель и frontend), 0 Skip | 3 | `gates/G2-*.log`, `gates/G2-summary.log` |
| Нестабильный тест `DataCluster.StartupPanel.UnitTests` (решение пользователя, [TESTS.md](/Users/demakaev/ZCodeProject/TESTS.md) §5): виртуальное время ожидания в `StartupOrchestrator.cs` → полный повтор `G0–G9` на свежем Release | «Отдельный пункт…» | `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`, `stage-4/artifacts/task-3.md`, `gates/G2-DataCluster.StartupPanel.UnitTests*.log` |
| `DataCluster.E2ePrepare`: три образа `etcdnode`, `startup-panel`, `adminpanel`; publish на хосте, в образ только артефакты; `[PHASE]` + тайминг | 4 | `gates/G3-prepare.log` |
| Интеграционные серии обеих тестовых точек (`AdminPanel.IntegrationTests`, `EtcdNode.IntegrationTests`), по одной за раз | 5, 6 | `gates/G4-admin-it.log`, `gates/G4-etcd.log` |
| Зачистка контейнеров и СЕТЕЙ после КАЖДОЙ серии; ассерт чистоты | 1, 5, 6, 7, 8 | `gates/G5-*.log`, `gates/G6-telemetry.log` |
| Телеметрия: docker-логи/inspect ДО удаления, `/tmp/datacluster-*`, `[PHASE]` при фазе >60 с, без перезапуска упавших тестов для выяснения причин | 5, 6, 7, 8 | `gates/G6-telemetry.log`, `/tmp/datacluster-stage4-accept-<guid>/commands.log` |
| Приёмочный прогон панели старта: compose → старт контура → проверки → повторный старт → export → stop → зачистка без остатков; `POST /api/check` | 7 | `/tmp/datacluster-stage4-accept-<guid>/commands.log`, `gates/G8-panel.log` |
| Отдельная сквозная проверка: 3 managed-узла строго по одному, полное восстановление после каждого, нет «требуется перезапуск», при расхождении горят оба алерта, серты удалённых узлов не остаются в etcd | 8 | `gates/G9-endtoend.log`, `/tmp/datacluster-stage4-e2e-<guid>/` |
| Гейт из трёх серий, динамические порты, обход через `/tmp` при недоступности ресурсов, запрет изменения бюджетов, скипов и фейлов вне области | 1–8, «Гейты…» | Все журналы `/tmp/datacluster-stage4*/` |
| N18 (решение пользователя, вариант (а)): штатная передача лидерства etcd перед заменой узла-лидера при ротации сертов, arch-first → код → тесты → ревью | 0А, 0Б, «Гейты…» | Канон `l-etcdnode-server-cert.md` §2–§4, `NodeCertRotationProcess.cs`, юнит + живой интеграционный тест, ревью канона и кода |
| Дефект регистрации фоновых сервисов managed-узла (решение «а», без правки `arch/`): три разных `DeferredHostedService<TLoop>` | 0В, 0Б, «Гейты…» | `Program.cs`, юнит-проверка 3 регистраций, ассерт работы `ReconcileLoop`/`SnapshotLoop` на managed, ревью кода новым ревьюером |

## Порядок исполнения и параллельность

```
Фронт N18 + регистрация циклов (строго последовательно, до приёмки):
  Задача 0А (проверка уже применённого канона l-etcdnode-server-cert.md §2, §4) → ревью канона
    └─> Задача 0В (проверка уже применённой регистрации DeferredHostedService<TLoop>)
          └─> Задача 0Б (зелёная проверка кода и 4 тестов move-leader + живого теста с держателем /etcd/leader среди managed)
                └─> ревью кода НОВЫМ ревьюером → новый Release
                └─> полный повтор Гейтов G0–G9:
Задача 1 (G0: база, гигиена, /tmp-обход)
  └─> Задача 2 (G1: Release-сборка)
        └─> Задача 3 (G2: 7 юнит-серий + frontend; 2–3 параллельно, разные проекты)
              └─> Задача 4 (G3: DataCluster.E2ePrepare, три образа)
                    └─> Задача 5 (G4a AdminPanel IT → G5a/G6a телеметрия+зачистка)
                          └─> Задача 6 (G4b EtcdNode IT → G5b/G6b телеметрия+зачистка)
                                └─> Задача 7 (G8: приёмка панели старта → зачистка)
                                      └─> Задача 8 (G9: сквозная проверка 3 managed-узлов → зачистка)
```

- Фронт N18, исправление регистрации (0В) и все проверки G0–G9 выполняются **в текущей задаче, без остановки приёмки и без выноса в отдельную задачу**; N1–N17 сохраняются без изменений.
- Задача 0В выполняется ДО живого теста 0Б шаг 2: без трёх работающих циклов на managed живой сценарий передачи лидерства и ротации не имеет исполнимой основы.
- Канон правится ДО кода; запрет на замену лидера в A2/A3/A4 и guard `MembershipProcess.ReplaceNamedAsync` не ослабляются; новых статус-ключей, клеймов, бюджетов, фаз `/etcd/work` и ручных runbook-команд нет.
- Тяжёлые прогоны (задачи 2, 4, 5, 6, 7, 8) идут **строго последовательно, один в момент времени**; следующая серия не начинается до финальной строки предыдущей, снятия телеметрии и ассерта чистоты.
- Параллельно допустимы только юнит-серии задачи 3 (не более 2–3 одновременно, каждый проект — отдельная команда со своим логом); общие файлы между ними отсутствуют.
- Каждая команда запускается ТОЛЬКО в фоне (`run_in_background: true`), identifier фиксируется сразу; ожидание любого фонового задания — не дольше 30 с (`job_output` с `wait` и `timeout_ms ≤ 30000`), полный вывод пишется в файл без обрезки.
- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами (`--no-build` для тестов), env-префикс ставится при самой команде, не `export`.

## Задачи

### Фронт N18. Штатная передача лидерства перед заменой узла-лидера (arch-first)

- **Подготовка env до задачи 0Б:** до зелёной проверки 0Б создать `/tmp/datacluster-stage4/nuget/{packages,http,plugins,scratch}` (при наличии скопировать проверенный кэш `/tmp/datacluster-stage1-final2/nuget-{packages,http,plugins,scratch}`, иначе `mkdir -p` и штатный restore) и `/tmp/datacluster-stage4/docker-config` с симлинком `cli-plugins` на `~/.docker/cli-plugins`; зафиксировать env-префикс (`NUGET_PACKAGES`, `NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`, `DOCKER_CONFIG`), который ставится ПРИ КАЖДОЙ сборке и тесте, не `export`; факт и причину обхода записать в `/tmp/datacluster-stage4/commands.log`. Файлы репозитория не менять.

#### Задача 0А. Проверка уже применённого канона процесса L ([arch/etcdnode/processes/l-etcdnode-server-cert.md](arch/etcdnode/processes/l-etcdnode-server-cert.md) §2, §4; правка уже применена)

- **Цель:** подтвердить уже применённую arch-first правку канона: кандидат на ротацию, являющийся текущим лидером etcd, сначала штатно передаёт лидерство здоровому голосующему managed-узлу, а заменяется уже новым держателем `/etcd/leader`; запрет замены лидера в A2/A3/A4 не ослабляется. Откат канона к HEAD `460e162` НЕ выполняется; `arch/` не правится, если канон уже приведён в соответствие (что подтверждено фактом `:43,46-64,116-122`).
- **Файлы (только один файл):** `arch/etcdnode/processes/l-etcdnode-server-cert.md` — только чтение и проверка, дублирующие правки не вносить.
- **Шаги:**
  1. Проверить §2 (`:43`, `:46-64`): в `CERT_MISMATCH` и под разделе «Кандидат на ротацию — текущий лидер etcd» зафиксированы условие кандидата-лидера, move-leader по образцу [d-seed-lifecycle.md](d-seed-lifecycle.md) §2 `TRANSFERRING_LEADER`, цель — детерминированный минимальный `CreatedRevision` среди здоровых голосующих managed-узлов (`state=RUNNING`, не learner, отвечает `/v3/maintenance/status`), отличных от текущего лидера, без предпочтения по отпечатку; при успехе тик завершается без `cert-rotation/start`, замену ведёт новый держатель `/etcd/leader` на следующем тике; при отсутствии цели/отказе замена не начинается, повтор тиком.
  2. Проверить §4 «Идемпотентность» (`:116-122`): повторы move-leader не меняют ключи и не начинают замену, новых статус-ключей, клеймов, бюджетов, фаз `/etcd/work` и ручных runbook-команд нет; приоритет дан ссылкой на [../08-operability.md](../08-operability.md) §1 без пересказа, гвард «лидер не заменяется» в [a-membership.md](a-membership.md) A2/A3/A4 сохранён без изменений.
- **Критерий проверки:** `grep -En "move-leader|CreatedRevision|TRANSFERRING_LEADER" arch/etcdnode/processes/l-etcdnode-server-cert.md` непусто; ссылки ведут на существующие документы и разделы; `git diff --check` EXIT=0; ревью канона отдельным ревьюером до вердикта «принимается».

#### Задача 0В. Регистрация трёх фоновых циклов managed-узла (`Program.cs:459,609-617`, без правки `arch/`; правка уже применена)

- **Цель:** подтвердить уже применённое в рабочем дереве исправление дефекта регистрации `DeferredHostedService`: обобщённая обёртка `DeferredHostedService<TLoop>` даёт три разных типа реализации, поэтому `TryAddEnumerable` не сливает их в одну регистрацию и на managed работают `KeepaliveLoop`, `ReconcileLoop` и `SnapshotLoop`. Канон [arch/etcdnode/01-agent.md](arch/etcdnode/01-agent.md) §4 и [arch/etcdnode/08-operability.md](arch/etcdnode/08-operability.md) §1 уже требует всех трёх циклов на managed, поэтому `arch/` не меняется; откат правки к HEAD `460e162` НЕ выполняется.
- **Файлы:**
  - Modify `src/DataCluster.EtcdNode.App/Program.cs` (уже применено: `AddManagedDeferredLoops` на `:459`, `:609-617`, `DeferredHostedService<TLoop>` на `:624`)
  - Test `src/tests/DataCluster.EtcdNode.UnitTests/App/ManagedDeferredLoopsRegistrationTests.cs` (уже применено, `:15-31` и `:37-60`)
- **Шаги:**
  1. **Зелёная проверка уже применённой правки:** `Program.cs:459` вызывает `AddManagedDeferredLoops(builder.Services, managedCertReady.Task)`, который регистрирует `DeferredHostedService<KeepaliveLoop>`, `DeferredHostedService<ReconcileLoop>`, `DeferredHostedService<SnapshotLoop>` (`Program.cs:609-617`); `ManagedDeferredLoopsRegistrationTests.cs:15-31` проверяет ровно три регистрации `IHostedService` с этими типами реализации и идемпотентность повторного вызова, `:37-60` (до открытия гейта `:49-51`, после открытия `:53-55`) — что ни один цикл не стартует до `managedCertReady` и все три стартуют после его открытия. ОТДЕЛЬНАЯ СБОРКА с env-префиксом из «Подготовки env до задачи 0Б» в `/tmp/datacluster-stage4/t0v-green-build.log`, затем `dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~ManagedDeferredLoopsRegistrationTests" > /tmp/datacluster-stage4/t0v-green.log 2>&1`. Ожидаемо PASS: `Passed: 2`, `Failed: 0`, `Skipped: 0`, `EXIT=0`. Гейт `managedCertReady`, точка открытия `EtcdAuthGate`, health-check'и, бюджеты и поведение seed/external сохраняются без изменений.
  2. В живом тесте 0Б шаг 2 и в задаче 8 (G9) проверить ассерт работы `ReconcileLoop`/`SnapshotLoop` на managed: журнал `/etcd/work` содержит фазы доводки/ротации от managed-лидера, а ключ `/etcd/snapshots` обновлён managed-лидером (наличие записи/Increment `ModRevision` без требования `state=OK`: на контуре без настроенного etcd-backup S3 статус `FAILED` с маркером `etcd-backup-missing` по [arch/etcdnode/02-snapshots.md](arch/etcdnode/02-snapshots.md) §1 и [arch/etcdnode/08-operability.md](arch/etcdnode/08-operability.md) §6 R7; `OK` требуется только при наличии настроенного etcd-backup).
- **Критерий проверки:** `git diff --check` EXIT=0; `grep -REn -e '\[Skip\]' -e '\[Ignore\]' src/tests` → 0; `arch/**` не изменён; health-check'и, гейт `managedCertReady`, `EtcdAuthGate`, бюджеты и поведение seed/external не изменены; сборка `0 Warning(s)`/`0 Error(s)`; `ManagedDeferredLoopsRegistrationTests` `Passed: 2`, `Failed: 0`, `Skipped: 0`.

#### Задача 0Б. Проверка уже применённого кода и тестов move-leader (`NodeCertRotationProcess.cs`; правка уже применена)

- **Цель:** подтвердить уже применённое в рабочем дереве исполнение канона задачи 0А в process L, не ослабляя A2/A3/A4 и guard `MembershipProcess.ReplaceNamedAsync`; откат к HEAD `460e162` НЕ выполняется.
- **Файлы:**
  - `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeCertRotationProcess.cs` (уже применено: `:296-376`, `MoveLeaderAsync` на `:317`, завершение тика на `:321-325`)
  - Test `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/NodeCertRotationProcessTests.cs` (уже применено: `:374`, `:398`, `:439`, `:472`, `RotationEtcdGateway` `:595-675`, `MoveLeaderAsync` `:611`, `:665-667`)
  - Test `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/PerNodeCertLiveTests.cs` (уже применено: `:919-1115`)
- **Шаги:**
  1. **Зелёная проверка уже применённого кода и четырёх юнит-тестов:** `NodeCertRotationProcess.TickAsync` (`:296-376`) при кандидате-лидере выбирает адресата с минимальным `CreatedRevision` среди здоровых голосующих managed-узлов (исключая текущего лидера), вызывает `gateway.MoveLeaderAsync(EtcdDomainKeys.LocalEndpoint, target.Member.Id, ct)` (`:317`) и при успехе завершает тик `Result.Success()` без `cert-rotation/start` и `ReplaceNamedAsync` (`:321-325`); при отсутствии цели/отказе повторяет на следующем тике без мутаций. В `NodeCertRotationProcessTests.cs` уже присутствуют тесты (а) `LeaderCandidate_TransfersLeaderToMinCreatedRevision_WithoutReplacing` (`:374`), (б) `LeaderCandidate_NoHealthyTarget_RetriesWithoutMutation` (`:398`), (в) `LeaderCandidate_MoveLeaderFails_NoReplacement` (`:439`), (г) `NonLeaderCandidate_ReplacesWithoutMoveLeader` (`:472`) и переопределение `MoveLeaderAsync` в `RotationEtcdGateway` (`:595-675`, `:611`, `:665-667`). ОТДЕЛЬНАЯ СБОРКА с env-префиксом из «Подготовки env до задачи 0Б» в `/tmp/datacluster-stage4/t0b-green-build.log`, затем `dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaderCandidate_|FullyQualifiedName~NonLeaderCandidate_ReplacesWithoutMoveLeader" > /tmp/datacluster-stage4/t0b-green.log 2>&1` (фильтр ровно на четыре новых теста move-leader, без шести ранее существующих `[Fact]` класса). Ожидаемо PASS: `Passed: 4`, `Failed: 0`, `Skipped: 0`, `EXIT=0`.
  2. **Зелёная проверка уже восстановленного живого теста:** `PerNodeCertLiveTests.cs:919-1115` содержит `[CollectionDefinition(..., DisableParallelization = true)]` (`:919-923`), `[Fact] Rotation_MissingAllThreeNodeCertKeys_ReplacesOneAtATime_UntilFullRecovery` (`:935-936`) с легальной проверкой ИСХОДНОГО состояния «initially the etcd leader and /etcd/leader claim holder is one of the external agents» (`:960-961`) — её сохранить, не удалять; затем передачу лидерства от внешнего лидера к самому старому managed (`:966-977`), ассерт работы `ReconcileLoop`/`SnapshotLoop` на managed (`:978-987`), удаление всех трёх персональных ключей (`:997-1007`), move-leader от кандидата-лидера к `ordered[1]` с проверкой лога `cert-rotation: transferred etcd leader` (`:1021-1037`), три последовательные замены с 5 условиями полного восстановления (`:1042-1079`), телеметрию до удаления (`:1106`) и own-only teardown (`:1110-1112`). `SingleLeaderTests.cs:93-103` уже допускает managed-держателя и не правится; ассерт `/etcd/snapshots=OK` в харнесе с S3 (`SingleLeaderTests.cs:109-113`) сохраняется, а послабление «без требования `state=OK`» относится только к контуру без S3 (G9). Исходные факты расхождения для условий `cert-error` и R8 и отсутствие `pending-restart`; активность и снятие обоих алертов в UI/мониторинге проверяются в задаче 8 (G9), т. к. харнес `EtcdNode.IntegrationTests` не поднимает AdminPanel/UI. ОТДЕЛЬНАЯ СБОРКА с env-префиксом из «Подготовки env до задачи 0Б»: `dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release -p:NuGetAudit=false > /tmp/datacluster-stage4/t0b-it-build.log 2>&1`, затем `--no-build` прогон: `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~PerNodeCertLeaderTransferTests" > /tmp/datacluster-stage4/t0b-it-green.log 2>&1`. Ожидаемо PASS: `Passed: 1`, `Failed: 0`, `Skipped: 0`, `EXIT=0`; телеметрия в `/tmp/datacluster-*`.
  3. Ревью кода **НОВЫМ** ревьюером (`s4-0b-rv`) до вердикта «принимается», 0 блокеров; отчёт ревью не коммитить.
- **Критерий проверки:** `git diff --check` EXIT=0; `grep -REn -e '\[Skip\]' -e '\[Ignore\]' src/tests` → 0; в диффе НЕТ `Directory.Packages.props`, `Directory.Build.props`, `src/DataCluster.slnx`, `AGENTS.md`, `spec.md`, правок бюджетов и guard `MembershipProcess.ReplaceNamedAsync`; обе сборки `0 Warning(s)`/`0 Error(s)`; юнит и живой тест `0 Failed`, `0 Skipped`; телеметрия снята до удаления; зачистка own-only до 0 объектов.

### Задача 1. База, гигиена и подготовка `/tmp`-обход (`G0`)

- **Цель:** зафиксировать исходное состояние (`460e162` + принятые правки N18 в рабочем дереве), подтвердить отсутствие скипов/запрещённых правок и подготовить проверенные `/tmp`-кэши NuGet/Docker без правки репозитория.
- **Файлы:** не меняет файлы репозитория; создаёт `/tmp/datacluster-stage4/`, `/tmp/datacluster-stage4-gates/` и `/tmp/datacluster-stage4/commands.log`.
- **Шаги:**
  1. Из корня worktree в фоне с полным логом `/tmp/datacluster-stage4-gates/G0-baseline.log`: `git rev-parse HEAD`, `git status --short`, `git diff --check`, `SKIPS=$(grep -REn -e '\[Skip\]' -e '\[Ignore\]' src/tests | wc -l | tr -d ' '); echo "SKIPS=$SKIPS"; test "$SKIPS" -eq 0 && echo NO_SKIPS`, `PINVOKE=$(grep -I --include='*.cs' -REn -e 'DllImport' -e 'LibraryImport' src | wc -l | tr -d ' '); echo "PINVOKE=$PINVOKE"; test "$PINVOKE" -eq 0 && echo NO_PINVOKE`, `docker ps -a`, `docker network ls`, `docker images --format '{{.Repository}}:{{.Tag}}'`. Ожидаемо: HEAD `460e162` + правки N18 в рабочем дереве, `git diff --check` EXIT=0, `SKIPS=0` и `NO_SKIPS`, `PINVOKE=0` и `NO_PINVOKE` (проверка только текстовых C#-исходников, без скомпилированных сборок в `bin`/`obj`); чужие объекты на хосте (включая сеть `datacluster-contour`) только зафиксированы в логе и не трогаются, собственных остатков этапа 4 / предыдущих серий нет.
  2. Использовать уже подготовленные в «Подготовке env до задачи 0Б» каталоги `/tmp/datacluster-stage4/nuget/{packages,http,plugins,scratch}` и `/tmp/datacluster-stage4/docker-config`, проверить их наличие и симлинк `cli-plugins`; при повторном запуске при необходимости восстановить из `/tmp/datacluster-stage1-final2/nuget-*`; факт и причину обхода записать в `/tmp/datacluster-stage4/commands.log`. Файлы репозитория не менять.
  3. Зафиксировать единый env-префикс, который ставится ПРИ КАЖДОЙ следующей команде (не `export`):

```bash
NUGET_PACKAGES=/tmp/datacluster-stage4/nuget/packages \
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4/nuget/http \
NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4/nuget/plugins \
NUGET_SCRATCH=/tmp/datacluster-stage4/nuget/scratch \
DOCKER_CONFIG=/tmp/datacluster-stage4/docker-config
```

- **Критерий проверки:** `G0-baseline.log`: `EXIT=0` по `git diff --check`, `SKIPS=0`/`NO_SKIPS`, `PINVOKE=0`/`NO_PINVOKE`, HEAD `460e162` + правки N18 и пункта о флаке; собственных остатков этапа нет, чужие объекты не тронуты; `/tmp/datacluster-stage4/commands.log` содержит запись об обходе; `git status --short` показывает только правки задач 0А/0В/0Б и пункта о флаке (`src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`, `src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs`) в отслеживаемых файлах и неотслеживаемую папку `stage-4/` (`plan.md`, `lead-log.md`, `review.md`).

### Задача 2. Release-сборка (`G1`)

- **Цель:** получить единый свежий Release для всех последующих серий гейта из трёх серий.
- **Файлы:** не меняет.
- **Шаги:**
  1. Из корня worktree ОТДЕЛЬНОЙ командой в фоне с env-префиксом из задачи 1: `dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false > /tmp/datacluster-stage4-gates/G1-build.log 2>&1`.
  2. Проверить полный лог: `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0`. При недоступности `api.nuget.org` — restore из локального кэша через временный `NuGet.offline.config` в `/tmp` (`-p:RestoreConfigFile=/tmp/datacluster-stage4/NuGet.offline.config -p:NuGetAudit=false`), версии пакетов и `Directory.Packages.props` не менять; факт обхода записать в `commands.log`.
- **Критерий проверки:** `gates/G1-build.log` — `0 Warning(s)`, `0 Error(s)`, `EXIT=0`; сборка и тесты выполнены разными командами.

### Задача 3. Юнит-серии, включая панель (`G2`)

- **Цель:** подтвердить зелёный статус всех 7 .NET-проектов юнит-тестов и frontend без единого Skip на собранном в задаче 2 Release.
- **Файлы:** не меняет (`--no-build`).
- **Шаги:**
  1. Запустить 7 ОТДЕЛЬНЫХ команд с `--no-build` и env-префиксом из задачи 1, каждая в фоне, полный лог в `/tmp/datacluster-stage4-gates/G2-<Project>.log`: `dotnet test src/tests/<Project>/<Project>.csproj -c Release --no-build` для `DataCluster.Shared.Core.UnitTests`, `DataCluster.Shared.Docker.UnitTests`, `DataCluster.Shared.Etcd.UnitTests`, `DataCluster.Shared.Metrics.UnitTests`, `DataCluster.EtcdNode.UnitTests`, `DataCluster.StartupPanel.UnitTests`, `DataCluster.AdminPanel.UnitTests`. Допускается параллельно не более 2–3 проектов (разные сборки, общих файлов нет).
  2. Из каталога `frontend` отдельной командой: `npm run test > /tmp/datacluster-stage4-gates/G2-frontend.log 2>&1`.
  3. Свести итог в `/tmp/datacluster-stage4-gates/G2-summary.log`: для 7 .NET-проектов `Failed: 0`, `Skipped: 0`; для frontend отдельно `Test Files 6 passed`, `Tests 19 passed` (≥19), `EXIT=0`, отсутствие строк `failed`/`skipped` (Vitest не печатает `Failed: 0`/`Skipped: 0`). Счётчики `Passed` не ниже зафиксированных в этапах 2–3 (`DataCluster.EtcdNode.UnitTests ≥755`, `DataCluster.AdminPanel.UnitTests ≥176`, frontend `≥19`).
  4. Любой фейл вне области этапа 4 не чинить и не перезапускать ради выяснения причин: зафиксировать тест, команду, коммит, ошибку, артефакты в отдельной записи для повтора и продолжить гейты.
- **Критерий проверки:** 7/7 .NET (`Failed: 0`, `Skipped: 0`) + frontend (`Test Files 6 passed`, `Tests ≥19 passed`, 0 failed/skipped, `EXIT=0`); полные логи в `gates/G2-*.log`.

### Отдельный пункт. Устранение нестабильности `DataCluster.StartupPanel.UnitTests` (решение пользователя, [TESTS.md](/Users/demakaev/ZCodeProject/TESTS.md) §5)

- **Файлы и суть правки:** `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — перевести ожидание в `WaitUntilAsync` (`:636-648`) и `EtcdPasswordAsync` (`:360-427`) на виртуальное время `TestTimeProvider` вместо реального `Task.Delay` (5 с = `LoopsScanIntervalSec`, `StartupDefaults.cs:45`); `src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs` — виртуальный таймер в `TestTimeProvider` для ожидания по виртуальному времени без реальной задержки.
- **Обстоятельства находки:** прогон G2 на свежем Release из G1 командой задачи 3 (`:163`, env-префикс `:139-145`) буквально: `dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage4-gates/G2-DataCluster.StartupPanel.UnitTests.log 2>&1`; состояние дерева HEAD `460e162` + принятые некоммиченные правки этапа 4 зафиксировано в `/tmp/datacluster-stage4-gates/G2-git-status.log`; `DataCluster.StartupPanel.UnitTests` (включая `StartupOrchestratorTests.cs:45`, `PanelReadyTests.cs:38`, `BootstrapTlsTests.cs:23`) даёт `TaskCanceledException` в `WaitFinishedAsync` по бюджету 10 с: прогон 1 (3 параллельные серии) `Passed: 170`, `Failed: 16`, `Skipped: 0`, `EXIT=1` (`/tmp/datacluster-stage4-gates/G2-DataCluster.StartupPanel.UnitTests.log`, полный список 16 упавших тестов в `:3-130`); прогон 2 (одиночно, разбор логов) `Passed: 183`, `Failed: 3`, `Skipped: 0`, `EXIT=1` (`/tmp/datacluster-stage4-gates/G2-DataCluster.StartupPanel.UnitTests-rerun-sequential.log`). Наборы упавших тестов различаются → подтверждённый флак. Фактическая причина по `reviews/task-3.md` (п. 1, открытый): все падения — по 10-с бюджету `WaitFinishedAsync` на фоне генерации RSA-ключей 4096/2048 (`TlsGenerator.cs:17`, `:32-89`), параллелизма классов внутри серии и 3 одновременно работавших .NET-серий; подтверждённый кодом путь с виртуальным дедлайном `_timeProvider` и реальным `Task.Delay(5 с)` (`StartupOrchestrator.cs:427`, `:646`) объясняет лишь часть сценариев и не объясняет большинство из 16+3 падений (во многих упавших тестах `TestTimeProvider` не передаётся, циклы ожидания не вызываются либо дедлайн срабатывает до `Task.Delay`). Источники: `stage-4/artifacts/task-3.md`, `stage-4/reviews/task-3.md`.
- **Действие и подтверждение:** устранить причину без изменения бюджетов (10 с в тестах, 5 с `LoopsScanIntervalSec`), скипов, ретраев и ослабления проверок; затем на свежем Release повторить полный конвейер `G0–G9` с телеметрией до удаления и own-only зачисткой. Критерии приёмки, включая G2 (7/7 .NET: `Failed: 0`, `Skipped: 0`; frontend `Test Files 6 passed`, `Tests ≥19 passed`), и решения N1–N35 остаются без изменений.

### Задача 4. Сборка трёх E2E-образов (`G3`)

- **Цель:** собрать локальные образы `datacluster/etcdnode:<тег>`, `datacluster/startup-panel:<тег>`, `datacluster/adminpanel:<тег>` (тег = `BranchImageTag.Current` для ветки `feat-per-node-etcdnode-certs-stage-4`, канонический дефолт `:dev`) на хосте, в образ упаковать только publish-артефакты.
- **Файлы:** не меняет репозиторий; `DataCluster.E2ePrepare` пишет временные publish-выходы и логи в `/tmp`.
- **Шаги:**
  1. Из корня worktree ОТДЕЛЬНОЙ командой с env-префиксом из задачи 1: `dotnet run --project src/tests/DataCluster.E2ePrepare -c Release --no-build > /tmp/datacluster-stage4-gates/G3-prepare.log 2>&1`. Порядок образов: etcdnode → startup-panel → adminpanel (плюс образ service-probe); каждая фаза с `[PHASE]`-меткой и таймингом, не «тихо».
  2. Проверить `G3-prepare.log`: `EXIT=0`, три образа собраны/переиспользованы по отпечатку входов, `COPY src/` и sdk-стадий с `dotnet publish` внутри контейнера нет, ни один локальный образ не запушен в `192.168.0.1:5000`, после prepare не осталось контейнеров/сетей/томов.
  3. Если `192.168.0.1:5000` недоступен — обход только через `/tmp` по правилу `AGENTS.md` (временный Dockerfile поверх имеющегося слоя, локальный тег под адрес из Dockerfile), файлы репозитория не менять, факт обхода записать в `commands.log`.
- **Критерий проверки:** `gates/G3-prepare.log` — `EXIT=0`, 8+ `[PHASE]`-строк, наличие трёх целевых образов в `docker images`; own-only контейнеров/сетей/томов prepare нет (чужие объекты хоста не трогать).

### Задача 5. Интеграционная серия AdminPanel + телеметрия и зачистка (`G4a`, `G5a`, `G6a`)

- **Цель:** прогнать интеграции панели на свежих образах из задачи 4, включая `WorkersCertStatusIntegrationTests` и 404 для `etcdnode` в процессе K ([arch/adminpanel/03-panels.md](arch/adminpanel/03-panels.md) §3–§4).
- **Файлы:** не меняет (тесты из этапа 3 приняты ревью).
- **Шаги:**
  1. Из корня worktree ОТДЕЛЬНОЙ командой с env-префиксом задачи 1 в фоне: `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage4-gates/G4-admin-it.log 2>&1`. Дождаться финальной строки прогона.
  2. **Телеметрия ДО удаления:** снять `docker logs` и `docker inspect` всех контейнеров серии, а также срезы etcd без секретов, в `/tmp/datacluster-*` (каталог собственного RunTag); любую фазу дольше 60 с сопроводить автоматическим сбором логов и строкой `[PHASE]` в `/tmp/datacluster-stage4/commands.log`, даже на зелёном прогоне. Упавший сценарий сохраняет контейнеры/тома/сети для разбора; перезапуск для выяснения «что было» запрещён без согласия пользователя.
  3. **Зачистка после серии:** удалить ТОЛЬКО own-only объекты с GUID серии (фикстура `EtcdContainerFixture` делает полный teardown в `finally`), затем страховочный гейт `docker rm -f`/`docker network rm` по своим RunTag, ассерт чистоты `docker ps -a` и `docker network ls` (чужие объекты и сеть `datacluster-contour` не трогать). Результат — `gates/G5a-clean.log` и `gates/G6a-telemetry.log`.
- **Критерий проверки:** `gates/G4-admin-it.log` — `Passed: 17` (16 базовых + 1 из этапа 3), `Failed: 0`, `Skipped: 0`, `EXIT=0`; `G5a-clean.log` — 0 own-only контейнеров/сетей/томов; телеметрия снята до удаления.

### Задача 6. Интеграционная серия EtcdNode + телеметрия и зачистка (`G4b`, `G5b`, `G6b`)

- **Цель:** прогнать интеграции EtcdNode на том же Release, включая живые сценарии процесса L `PerNodeCertLiveTests` (`Rotation_ReplacesStrictlyOneNodeAtATime_UntilFullRecovery`, `Rotation_WaitsForCompositionOperations_BeforeStartingNewCandidate`, выпуск до контейнера, fail-fast, удаление серта с ключами ноды).
- **Файлы:** не меняет (тесты этапов 1–2 приняты ревью).
- **Шаги:**
  1. Из корня worktree ОТДЕЛЬНОЙ командой с env-префиксом задачи 1 в фоне: `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage4-gates/G4-etcd.log 2>&1`. Дождаться финальной строки прогона. Порты харнесса динамические, бюджеты бутстрапа фикстур ≤100 с без изменений.
  2. **Телеметрия ДО удаления:** docker-логи/inspect всех контейнеров серии и срезы `/etcd/work`, `/etcd/api/<id>`, `/workers/api_tls/servers/etcdnode/**` без значений секретов — в `/tmp/datacluster-*`; `[PHASE]` и авто-сбор при фазе >60 с; упавший сценарий сохраняет объекты для разбора, повторный прогон без разбора логов запрещён.
  3. **Зачистка после серии:** own-only удаление всех контейнеров, томов, сетей и etcd-ключей по GUID/RUN_TAG через teardown фикстуры, затем страховочный гейт, ассерт чистоты. Результат — `gates/G5b-clean.log` и `gates/G6b-telemetry.log`.
  4. Фейлы вне области текущей задачи не чинить: зафиксировать тест, команду, коммит, ошибку, артефакты в отдельной записи для повтора и продолжить.
- **Критерий проверки:** `gates/G4-etcd.log` — `Passed: 129 + <число добавленных живых тестов N18>` (счётчик пересчитывается по факту добавленных тестов из задачи 0Б, без ослабления), `Failed: 0`, `Skipped: 0`, `EXIT=0`; `G5b-clean.log` — 0 own-only объектов; телеметрия снята до удаления.

### Задача 7. Приёмочный прогон панели старта (`G8`)

- **Цель:** подтвердить полный жизненный цикл панели старта в docker на реальном контуре из 3 managed-узлов по [arch/startup-panel/02-api.md](arch/startup-panel/02-api.md) §2–§3, [arch/startup-panel/03-startup-process.md](arch/startup-panel/03-startup-process.md) §3, [arch/startup-panel/05-deployment.md](arch/startup-panel/05-deployment.md) §2–§3.
- **Файлы:** не меняет; артефакты — `/tmp/datacluster-stage4-accept-<guid>/` с `commands.log` (все команды, вывод, время, `[PHASE]`-метки) и сводка `gates/G8-panel.log`.
- **Шаги:**
  1. **Подготовка:** зафиксировать `docker ps -a` (чужие объекты не трогать, собственных остатков этапа/предыдущих серий нет), тег `TAG=<тег ветки из BranchImageTag.Current>` (образы из задачи 4). Подъём с явным env-префиксом при команде: `DC_IMAGE_TAG=$TAG docker compose -f deploy/startup-panel/docker-compose.yml up -d` (только `127.0.0.1:5080`, без логина, только `docker.sock`, без сети ДЦ и restart-политики).
  2. **Проверка соединения и образов:** `POST http://127.0.0.1:5080/api/check` с телом docker-подключения (`Unix`, `unix:///var/run/docker.sock`): `docker.ok = true`, в `images` ровно два элемента `images[].image` = `BranchImageTag.Image("datacluster/etcdnode")` и `BranchImageTag.Image("datacluster/adminpanel")` (т. е. `datacluster/etcdnode:$TAG` и `datacluster/adminpanel:$TAG` по [arch/etcdnode/processes/m-branch-image-tag.md](arch/etcdnode/processes/m-branch-image-tag.md) §1, `StartupDefaults.Image`, `SystemImages.cs:22-26`), у обоих `present = true`; тот же список отдаёт `GET /api/images`. `:dev`-алиас не требуется.
  3. **Старт контура:** `PUT /api/startup` с `{"network":"datacluster-contour-<guid>","nodeCount":3,"tlsMode":"Generate","password":"<пароль>","etcdPassword":"<пароль etcd>","docker":{"connectionType":"Unix","endpoint":"unix:///var/run/docker.sock"}}`, затем `POST /api/start`; поллинг `GET /api/state` до `Completed` (13 шагов, интервалы polling ≤30 с, бюджеты не менять). Проверки по [arch/startup-panel/03-startup-process.md](arch/startup-panel/03-startup-process.md) §3: 3 managed-узла `RUNNING` + контейнер `adminpanel-<i>` `healthy` (docker health), контейнер `etcd-seed` отсутствует в сети контура и в member list (шаги `seed-exit`/`seed-remove` выполнены), `/healthz` 200, `GET /api/discovery/nodes` отдаёт отпечатки, `GET /api/workers` не содержит `pending-restart`/«требуется перезапуск». Проверка собранного UI-бандла (по образцу `stage-3/plan.md`, т. к. при `REUSE`/`TAG-FROM-BASE` задача 4 не создаёт `wwwroot/assets/index-*.js`): из `frontend` отдельной командой `npm run build`, из корня worktree `grep -Eo "ошибка серта|Выполняется/ожидается автоматическая замена узла" src/DataCluster.AdminPanel.Api/wwwroot/assets/index-*.js | wc -l` → ≥2 и `grep -Eo "требуется перезапуск|pending-restart|Заменить" src/DataCluster.AdminPanel.Api/wwwroot/assets/index-*.js | wc -l` → `0`, затем `git checkout -- src/DataCluster.AdminPanel.Api/wwwroot` и проверка `git status --short` (в `wwwroot` изменений нет). Активность и снятие баннера при расхождении проверяются в задаче 8 (здесь расхождения нет: персональные серты выпускаются до контейнеров).
  4. **Повторный старт:** повторный `POST /api/start` при живом контуре → ответ «уже запущено», контур не пересоздаётся.
  5. **Export:** `GET /api/export` → ZIP с `settings.json` и 6 файлами `tls/` (`ca.pem`, `ca.key`, `server.crt`, `server.key`, `client.crt`, `client.key`), сохранить в `/tmp/datacluster-stage4-accept-<guid>/` и проверить состав.
  6. **Stop и зачистка:** `POST /api/stop` (self-stop ТОЛЬКО панели, контур не трогается), `docker compose -f deploy/startup-panel/docker-compose.yml down`; снять docker-логи/inspect всех контейнеров прогона ДО удаления, затем own-only удалить контейнеры/тома/сеть `datacluster-contour-<guid>` (`etcd-node-*`, `etcd-seed*`, `adminpanel-*`), ассерт чистоты `docker ps -a` и `docker network ls` (чужая сеть `datacluster-contour` не трогать).
- **Критерий проверки:** `gates/G8-panel.log` и `commands.log` фиксируют все 6 шагов с `EXIT=0`; Contour `Completed`; 0 «требуется перезапуск»; ZIP содержит 7 файлов; после зачистки 0 own-only контейнеров/сетей/томов.

### Задача 8. Отдельная сквозная проверка: 3 managed-узла строго по одному (`G9`)

- **Цель:** на изолированном контуре подтвердить весь сквозной сценарий спеки §7 этап 4: три managed-узла переводятся на индивидуальные серты строго по одному, после каждого — полное восстановление, в панели нет «требуется перезапуск», при расхождении горят оба алерта, серты удалённых узлов не остаются в etcd.
- **Файлы:** не меняет production-код и канон; сценарий строится на compose панели старта на текущих образах `$TAG` (вариант (б) решения пользователя: все три managed-узла и координатор замены остаются на текущем коде); артефакты `/tmp/datacluster-stage4-e2e-<guid>/` + `gates/G9-endtoend.log`.
- **Шаги:**
  1. **Изолированный контур на текущем коде:** поднять GUID-контур через compose панели старта: `DC_IMAGE_TAG=$TAG docker compose -f deploy/startup-panel/docker-compose.yml up -d` → `PUT /api/startup` (сеть `datacluster-contour-<guid>`, `nodeCount:3`, `tlsMode:"Generate"`, пароль панели и etcd, docker Unix) → `POST /api/start` → `GET /api/state` до `Completed`. Старт-панель НЕ пишет etcd: она передаёт образ seed'у через env `ETCDNODE_DOCKER__IMAGES__ETCD_NODE` (`SeedSpecBuilder.cs:107`), а seed как bootstrap-писатель записывает `/settings/docker/image = datacluster/etcdnode:$TAG` ([arch/etcdnode/00-etcd-contract.md](arch/etcdnode/00-etcd-contract.md) §5). Все 3 managed-узла и держатель `/etcd/leader` работают на `$TAG` (`BranchImageTag.Current`, как в задаче 7) и несут процесс L; `/settings/docker/image` и образы на всём протяжении проверки НЕ меняются. Только динамические порты харнесса, прод-контур без host-портов, бюджеты бутстрапа ≤100 с и `scanIntervalSec`/`NodeBootSec`/`NodeDeadSec` не менять. **Доступ к `adminpanel` и UI:** фактический динамический host-порт HTTPS из `docker inspect` контейнера `adminpanel-<i>` (внутри `:8080`, публикация `0.0.0.0:7080` по [arch/adminpanel/01-architecture.md](arch/adminpanel/01-architecture.md) §5), адрес `https://127.0.0.1:<факт-порт>`; вход — пароль из `PUT /api/startup` (`POST /api/auth/login` → cookie), SPA отдаётся тем же контейнером из `wwwroot/assets/index-*.js`.
  2. **Штатный триггер первой замены:** взять в память материал клиентского серта CN `etcdnode` из env своего managed-контейнера (`ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY` — канонический `/workers/api_tls/clients/etcdnode`, и `ETCDNODE_API_TLS_CLIENT_CA` — публичный `client_ca_pem` из `/workers/api_tls/etcdnode`; [arch/etcdnode/09-api-sections.md](arch/etcdnode/09-api-sections.md) §2–§3, [arch/startup-panel/04-tls-zip.md](arch/startup-panel/04-tls-zip.md) §1) без записи закрытого материала в логи и файлы. Вызвать `POST /api/etcd/stop` → 202 к одному из трёх managed-узлов из одноразового контейнера-клиента в сети `datacluster-contour-<guid>` на образе `datacluster/adminpanel:$TAG` (`curl` есть в образе — `docker/adminpanel/Dockerfile.e2e:11`; `ENTRYPOINT ["./DataCluster.AdminPanel.Api"]` переопределяется через `--entrypoint sh` — строка 18). Адрес `https://localhost:8080/api/etcd/stop` с `--connect-to "localhost:8080:$TARGET:8080"` идёт по DNS-имени целевого узла внутри контура, цепочка проверяется `--cacert` к публичному CA, имя `localhost` входит в канонический SAN персонального серта (спека §2.1), `-k` не нужен ([arch/etcdnode/processes/h-node-stop.md](arch/etcdnode/processes/h-node-stop.md) §1, [arch/etcdnode/07-api.md](arch/etcdnode/07-api.md) §2):

```bash
docker run --rm --network datacluster-contour-<guid> --name stop-client-<guid> \
  --entrypoint sh \
  -e TARGET=<имя managed-узла> \
  -e CLIENT_CA="$CLIENT_CA" -e CLIENT_CERT="$CLIENT_CERT" -e CLIENT_KEY="$CLIENT_KEY" \
  datacluster/adminpanel:$TAG \
  -c 'd=$(mktemp -d); printf "%s" "$CLIENT_CA" > "$d/ca.pem"; \
    printf "%s" "$CLIENT_CERT" > "$d/cert.pem"; printf "%s" "$CLIENT_KEY" > "$d/key.pem"; \
    code=$(curl -sS -o /dev/null -w "%{http_code}" --cacert "$d/ca.pem" \
      --cert "$d/cert.pem" --key "$d/key.pem" -X POST \
      --connect-to "localhost:8080:$TARGET:8080" \
      "https://localhost:8080/api/etcd/stop"); rc=$?; rm -rf "$d"; \
    echo "HTTP=$code"; test "$rc" -eq 0 && test "$code" = "202"'
```

     - дождаться завершения полной замены лидером по A3/A5/A6: новый member promoted и `RUNNING`, `/healthz` 200, старые контейнер/тома/ключи ноды удалены, новый контейнер и его персональный ключ серта созданы на `$TAG` ([arch/etcdnode/processes/l-etcdnode-server-cert.md](arch/etcdnode/processes/l-etcdnode-server-cert.md) §2); проверить держателя `/etcd/leader` — образ его контейнера `$TAG`.
  3. **Инъекция исходного расхождения на трёх узлах текущей версии (вариант (б)):** рабочие агенты продолжают работать на `$TAG` и держат свой серт в памяти, поэтому удалить целевые ключи `/workers/api_tls/servers/etcdnode/<name>` всех трёх живых managed-узлов (имена брать из `/etcd/nodes/used/`) — это штатный кандидат `CERT_MISMATCH` по спеке §4.1 («отсутствие ключа серта»), при этом `/settings/**`, образы и версия координатора не меняются. Команда выполняется внутри контура через `etcdctl` (`docker/etcdnode/Dockerfile:29`, локальный etcd `http://0.0.0.0:2379` — `EtcdNodeSpecBuilder.cs:26`; пароль etcd из формы старта в памяти, в `commands.log` и артефактах маскируется):

```bash
docker exec -e ETCD_PW="$ETCD_PASSWORD" <свой managed-контейнер> \
  etcdctl --endpoints=http://127.0.0.1:2379 --user="root:$ETCD_PW" \
  del --prefix /workers/api_tls/servers/etcdnode/
docker exec -e ETCD_PW="$ETCD_PASSWORD" <свой managed-контейнер> \
  etcdctl --endpoints=http://127.0.0.1:2379 --user="root:$ETCD_PW" \
  get --prefix /workers/api_tls/servers/etcdnode/
```

     - до удаления проверить `get --prefix /workers/api_tls/servers/etcdnode/` → ровно 3 ключа живых managed-узлов; после удаления ожидаемо 0 ключей, а `/etcd/api/<id>` у всех трёх содержит отпечаток запущенного серта; держатель `/etcd/leader` остаётся на `$TAG`.
  4. **Оба алерта при расхождении:** зафиксировать **оба алерта активными**: (а) UI-алерт на странице «Воркеров» со списком затронутых инстансов и статусом «ошибка серта» (`cert-error` в `GET /api/workers`, отпечаток инстанса есть, `targetCertThumbprint` = null при отсутствии ключа); (б) тревогу R8 `etcdnode-cert-mismatch` в мониторинге ([arch/etcdnode/08-operability.md](arch/etcdnode/08-operability.md) §3, §6) по факту расхождения `/etcd/api/<id>` с `/workers/api_tls/servers/etcdnode/<name>`, диагностика через `GET /api/workers`, `GET /api/discovery/nodes`, `POST /api/admin-panel/keys` (redaction `key_pem`). Одновременно проверить: `pending-restart`/«требуется перезапуск» отсутствуют в `GET /api/workers` и в UI-бандле, `POST`/`GET /api/admin-panel/workers/etcdnode/server-cert` → 404, `s3worker` не затронут.
  5. **Ротация строго по одному процессом L:** держатель `/etcd/leader` (агент `$TAG` с процессом L) ставит 3 узла в очередь по `CreatedRevision` `/etcd/nodes/used/<name>` и заменяет их строго по одному (приоритет 3 после начатой замены и операций состава/надзора, [arch/etcdnode/08-operability.md](arch/etcdnode/08-operability.md) §1), выпуская персональный ключ для каждого нового `<name>` **до** создания контейнера; если очередной кандидат — текущий лидер etcd, до замены выполняется штатная передача лидерства по задаче 0А, [arch/etcdnode/processes/l-etcdnode-server-cert.md](arch/etcdnode/processes/l-etcdnode-server-cert.md) §2, §4 (§4 только идемпотентность) и [arch/etcdnode/processes/d-seed-lifecycle.md](arch/etcdnode/processes/d-seed-lifecycle.md) §2 (без новых фаз `/etcd/work`), после чего замену ведёт новый держатель на следующем тике. Снимать `/etcd/work`, `/etcd/api/<id>`, `/workers/api_tls/servers/etcdnode/**`, `/etcd/nodes/used/**` с короткими интервалами (≤30 с на ожидание, без слипов и без правки бюджетов). После КАЖДОГО из трёх узлов до начала следующего проверить **все 5 условий полного восстановления** по спеке §4.2: новый member promoted и `RUNNING`; `/healthz` нового узла 200; отпечаток `/etcd/api/<id>` совпадает с отпечатком `/workers/api_tls/servers/etcdnode/<new name>`; кворум и состав контура в норме (`external + N ≥ 3`, лидер etcd известен); старый контейнер, старые тома, `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<old name>` и `/workers/api_tls/servers/etcdnode/<old name>` удалены. Убедиться, что второй `cert-rotation/start` не появляется до завершения первого, а держатель `/etcd/leader` на всех трёх шагах — контейнер `$TAG` (параллельная/конвейерная замена и потеря координатора запрещены). Дополнительно проверить ассерт задачи 0В: журнал `/etcd/work` содержит фазы доводки/ротации от managed-лидера, а ключ `/etcd/snapshots` обновлён managed-лидером (наличие записи/Increment `ModRevision` без требования `state=OK` на контуре без S3: ожидаемо `FAILED` с маркером `etcd-backup-missing` по [arch/etcdnode/02-snapshots.md](arch/etcdnode/02-snapshots.md) §1 и [arch/etcdnode/08-operability.md](arch/etcdnode/08-operability.md) §6 R7).
  6. **Финальное состояние, телеметрия и зачистка:** 3/3 managed `applied`, оба алерта сняты (UI-предупреждение на странице «Воркеров» отсутствует, R8 неактивен), `cert-error = 0`, `pending-restart = 0`; в etcd ровно 3 ключа `/workers/api_tls/servers/etcdnode/<name>` для живых managed-узлов и **0 ключей серта для всех удалённых имён** (нет сироток); `client_ca_key_pem` и каноническая CA-пара никому не отдаются; seed/внешние на общем серте. Docker-логи/inspect всех контейнеров прогона и срезы ключей снять ДО удаления в `/tmp/datacluster-stage4-e2e-<guid>/`, `[PHASE]` при фазе >60 с, полный `commands.log`; затем own-only teardown контура и ассерт чистоты контейнеров/сетей/томов/ключей. Обнаруженный дефект фиксируется с доказательствами как отдельная задача, в приёмке не чинится.
- **Критерий проверки:** `gates/G9-endtoend.log` фиксирует 3 последовательные замены с 5 условиями после каждой, активность и снятие обоих алертов, отсутствие «требуется перезапуск», 0 осиротевших сертов, а также ассерт 0В (фазы `/etcd/work` от managed-лидера и обновление `/etcd/snapshots` без требования `state=OK` при отсутствии S3); `commands.log` и `/tmp/datacluster-stage4-e2e-<guid>/` содержат телеметрию до удаления; зачистка до 0 own-only объектов.

## Гейты, телеметрия, зачистка и обход

### Таблица измеримых гейтов

| Гейт | Команда (фон, полный лог в файл) | Ожидаемый результат |
|---|---|---|
| N18 + регистрация (0А/0В/0Б) | проверка уже применённого канона → ревью канона → зелёная проверка 0В (`--filter "FullyQualifiedName~ManagedDeferredLoopsRegistrationTests"`) и 0Б (`--filter "FullyQualifiedName~LeaderCandidate_\|FullyQualifiedName~NonLeaderCandidate_ReplacesWithoutMoveLeader"`, `--filter "FullyQualifiedName~PerNodeCertLeaderTransferTests"`) → ревью кода НОВЫМ ревьюером | `l-etcdnode-server-cert.md` §2 (переходы) и §4 (идемпотентность) уже дополнены; `Program.cs` регистрирует три `DeferredHostedService<TLoop>`; `MoveLeaderAsync` до замены лидера; A2/A3/A4 и guard `ReplaceNamedAsync` не ослаблены; `arch/` правкой 0В не тронут; `Passed: 2` (0В) + `Passed: 4` (0Б юнит) + `Passed: 1` (0Б живой), `Failed: 0`, `Skipped: 0`; 0 правок бюджетов/версий; вердикт «принимается» |
| G0 | `git rev-parse HEAD`, `git status --short`, `git diff --check`, `SKIPS=$(grep -REn -e '\[Skip\]' -e '\[Ignore\]' src/tests \| wc -l \| tr -d ' '); echo "SKIPS=$SKIPS"; test "$SKIPS" -eq 0 && echo NO_SKIPS`, `PINVOKE=$(grep -I --include='*.cs' -REn -e 'DllImport' -e 'LibraryImport' src \| wc -l \| tr -d ' '); echo "PINVOKE=$PINVOKE"; test "$PINVOKE" -eq 0 && echo NO_PINVOKE`, `docker ps -a`, `docker network ls` | HEAD `460e162` + правки N18, `git diff --check` `EXIT=0`, `SKIPS=0`/`NO_SKIPS`, `PINVOKE=0`/`NO_PINVOKE` (только текстовые C#-исходники); чужие объекты зафиксированы и не трогаются, собственных остатков нет |
| G1 | env-префикс + `dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false` | `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` |
| G2 | env-префикс + 7 × `dotnet test src/tests/<Project>.csproj -c Release --no-build`; в `frontend`: `npm run test` | 7/7 .NET: `Failed: 0`, `Skipped: 0`; frontend: `Test Files 6 passed`, `Tests ≥19 passed`, `EXIT=0`, нет `failed`/`skipped`; счётчики не ниже базы этапов 2–3 |
| G3 | env-префикс + `dotnet run --project src/tests/DataCluster.E2ePrepare -c Release --no-build` | `EXIT=0`, 3 образа (`etcdnode`, `startup-panel`, `adminpanel`), **пересборка `datacluster/etcdnode` обязательна** (не REUSE), `[PHASE]` + тайминг, без остатков docker-объектов |
| G4a/G5a/G6a | env-префикс + `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/... -c Release --no-build`; телеметрия → own-only зачистка | `Passed: 17`, `Failed: 0`, `Skipped: 0`; 0 own-only объектов; логи сняты до удаления |
| G4b/G5b/G6b | env-префикс + `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/... -c Release --no-build`; телеметрия → own-only зачистка | `Passed: 129 + N добавленных тестов N18` (счётчик по факту), `Failed: 0`, `Skipped: 0`; 0 own-only объектов; логи сняты до удаления |
| G7 | `git status --short`, `git diff --check`, `grep -REn -e '\[Skip\]' -e '\[Ignore\]' src/tests`, сверка с «Границами» | в отслеживаемых файлах — только правки задач 0А/0В/0Б и пункта о флаке (`src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`, `src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs`); в `stage-4/` допустимы только неотслеживаемые `plan.md`, `lead-log.md`, `review.md`, `artifacts/`, `reviews/`; 0 совпадений в `src/tests`; 0 правок бюджета/версий/`spec.md`/`AGENTS.md`/`arch/**` (кроме 0А) |
| G8 | `DC_IMAGE_TAG=$TAG docker compose up -d` → `/api/check` → `/api/startup` → `/api/start` → `/api/state` → `POST /api/start` → `/api/export` → `/api/stop` → `down` → зачистка | `Completed`, `etcd-seed` отсутствует, 3 managed + `adminpanel-<i>` healthy, 0 «требуется перезапуск», ZIP 7 файлов, 0 own-only остатков; `commands.log` |
| G9 | контур на `$TAG` + `adminpanel`/UI → штатный `POST /api/etcd/stop` (202) → инъекция расхождения удалением 3 персональных ключей серта → 3 ротации процесса L со штатной передачей лидерства при кандидате-лидере → телеметрия → зачистка | координатор на `$TAG` всё время; 3 замены строго по одному, 5 условий после каждой, 2 алерта горят и снимаются, 0 «требуется перезапуск», 0 сироток сертов, ассерт 0В (фазы `/etcd/work` и обновление `/etcd/snapshots` от managed-лидера, без требования `state=OK` при отсутствии S3) |

### Телеметрия прогонов (обязательна)

- По логам прогона ответ «что произошло» БЕЗ перезапуска тестов: `docker logs` и `docker inspect` всех контейнеров серии, срезы etcd без значений секретов снимаются в teardown **ДО любого удаления** в `/tmp/datacluster-*`.
- Каждая фаза дольше 60 с вызывает автоматический сбор логов и строку `[PHASE]` в `/tmp/datacluster-stage4/commands.log` (или `/tmp/datacluster-stage4-accept-<guid>/commands.log`), даже на зелёном прогоне.
- Упавший сценарий сохраняет контейнеры/тома/сети для разбора; перезапуск упавших тестов для выяснения «что было» запрещён без согласия пользователя — повторный прогон только после полного анализа логов и формулировки всех причин.
- Скипов в штатном прогоне нет: отчёт только из Passed/Failed; любой Skip — дефект. Фейлы вне области этапа 4 оформляются отдельной задачей (тест, команда, коммит, ошибка, артефакты), в текущем проходе не разбираются и не чинятся.

### Зачистка после КАЖДОЙ серии

- Дождаться финальной строки прогона → снять телеметрию → удалить ТОЛЬКО own-only контейнеры, тома, сети и etcd-ключи по GUID/RunTag → ассерт чистоты (`docker ps -a`, `docker network ls`, `docker volume ls`).
- Ручные `docker rm -f`/`docker network rm` — только страховочный гейт после штатного teardown фикстуры, не основной механизм. Чужие контейнеры, тома и сети (включая существующую `datacluster-contour`) не трогать.
- Следующая серия не запускается поверх незачищенной предыдущей.

### Порты, бюджеты и обход через `/tmp`

- Порты docker-контейнеров в тестах — динамические: тест получает фактический порт на рантайме и строит assertions на него; прод-контур EtcdNode host-портов не имеет (только DNS-имена внутри единой docker-сети). Бюджеты бутстрапа в интеграционных фикстурах — не более 100 с.
- **Бюджеты (таймауты/дедлайны) без согласования с пользователем не менять.** При долгой фазе — разбор причины по логам, не молчаливая правка числа.
- **P/Invoke запрещён** (`DllImport`/`LibraryImport`/нативные вызовы); приёмка проверяет их отсутствие в G0.
- Если недоступны `192.168.0.1:5000`, `api.nuget.org`, Docker Hub/MCR или не хватает прав на каталоги: временные кэши, конфиги, Dockerfile и логи — только в `/tmp` (`NUGET_*`, `DOCKER_CONFIG` с симлинком `cli-plugins`, `NuGet.offline.config`), файлы репозитория не менять, версии пакетов и `Directory.Packages.props` не менять, локально собранные образы в registry не класть. Факт, причина и команда обхода фиксируются в `commands.log`. Штатный гейт после обхода обязан реально пройти (`EXIT=0`, ожидаемые счётчики), результат не подделывается; если обход невозможен — остановиться, зафиксировать причину и лог, доложить лиду.

## Ревью, риски и откат

### Ревью и фиксация результата

1. План проходит ревью по [REVIEW.md](/Users/demakaev/ZCodeProject/REVIEW.md) §4 до старта задач; правки вносятся точечно ТОМ ЖЕ автором плана, при правках Высокой/Критичной важности — повторное ревью НОВЫМ ревьюером.
2. Фронт N18 + регистрация: отдельное ревью уже применённого канона задачи 0А, затем ревью уже применённых правок 0В и кода/тестов 0Б **НОВЫМ** ревьюером до вердикта «принимается», 0 блокеров; только после этого — полный повтор `G0–G9` на новом Release с пересборкой образа `datacluster/etcdnode`, телеметрией до удаления и own-only зачисткой, без изменения бюджетов, скипов и критериев приёмки; приёмка закрывается только при закрытом N18 и всех `G0–G9`.
3. Результат каждого гейта заносится в `stage-4/lead-log.md` лидом этапа с указанием команды, счётчиков, `EXIT`, пути полного лога и факта обхода (если был). `stage-4/lead-log.md` и отчёты ревью не коммитить.
4. Приёмка этапа считается завершённой при закрытом N18 и `G0–G9` с ожидаемыми результатами, 0 `Failed`, 0 `Skipped`, 0 остатков docker-объектов и 0 блокирующих замечаний ревью.

### Риски и откат

| Риск | Последствие | Обнаружение | Митигация / откат |
|---|---|---|---|
| Параллельный тяжёлый прогон чужого трека | Конфликт образов/контейнеров/сетей, ложные фейлы | G0 и проверка `docker ps -a` перед каждой серией | Тяжёлые задачи только последовательно; при чужом прогоне — пауза и доклад лиду, чужие объекты не трогать |
| Недоступен registry `192.168.0.1:5000` или `api.nuget.org` | Падение сборки/образа до тестов | G1/G3 | Обход через `/tmp` без правки репозитория и без ослабления гейта; при невозможности — остановка и доклад |
| Расхождение `DC_IMAGE_TAG` и списка образов `/api/check` | `docker-check` `Failed` до создания контура | Задача 7, шаги 1–2 | Передавать `DC_IMAGE_TAG=$TAG` префиксом при `docker compose` и сверять `images[].image` с `BranchImageTag.Image(...)`; `:dev`-алиас не создавать |
| Всплыл фейл вне области этапа 4 | Блокировка конвейера | G2/G4a/G4b | Не чинить в текущем проходе: зафиксировать все сведения для отдельной задачи и продолжить |
| Флак `DataCluster.StartupPanel.UnitTests` (`TaskCanceledException` в `WaitFinishedAsync`, 10 с): падения при RSA-генерации/нагрузке, путь с виртуальным дедлайном и реальным 5-с `Task.Delay` в `StartupOrchestrator.cs:427,646` не объясняет большинство из 16+3 падений (открытый п. 1 `reviews/task-3.md`) | Нестабильные падения G2 (16 и 3 фейла при разных наборах тестов), блокировка приёмки | Задача 3 (G2), `gates/G2-DataCluster.StartupPanel.UnitTests*.log`, `gates/G2-git-status.log`, `artifacts/task-3.md`, `reviews/task-3.md` | По решению пользователя перевести ожидание в `WaitUntilAsync`/`EtcdPasswordAsync` на виртуальное время `TestTimeProvider` (включая виртуальный таймер в `StepIdsTests.cs`) без правки бюджетов, скипов и проверок; повторить полный `G0–G9` на свежем Release (см. «Отдельный пункт…») |
| Сквозной сценарий показал расхождение с каноном | Дефект реализации этапов 1–3 | Задача 8 | Зафиксировать фазу, `/etcd/work`, логи и срезы etcd до удаления; передать отдельной задаче, production-код в приёмке не править |
| `wwwroot` или временные файлы попали в рабочее дерево | Лишние артефакты в диффе | G7, `git status --short` | Удалить только свои временные файлы/откатить сгенерированный бандл `git checkout -- src/DataCluster.AdminPanel.Api/wwwroot`; не трогать чужие изменения |

**Откат:** откат уже применённых и проверенных правок канона, кода и тестов к HEAD `460e162` ЗАПРЕЩЁН (решение пользователя по N28–N31); корректировки, если потребуются, выполняются точечно поверх текущего состояния дерева. Удаляются только собственные временные файлы/артефакты в `/tmp/datacluster-stage4*` и сгенерированный `wwwroot`. Необратимых операций (миграции, удаление чужих данных, пуш в registry) этап не выполняет.
