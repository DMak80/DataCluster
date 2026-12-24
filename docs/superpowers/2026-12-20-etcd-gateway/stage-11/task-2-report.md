# Отчёт исполнителя — этап 11, задача 2

- Ветка/worktree: `feat-adminpanel`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`
- Фактический HEAD на начало работы: `7a58bec` (задачи 0, 1, 5 закоммичены лидом; база задания `a46deba` сдвинута ревью-коммитом задачи 0)
- Дата: 2026-12-24
- Задача: «Задача 2 — SnapshotRefresher и модели снапшота на API-данных; маршруты /api/admin-panel/* в FakeEtcdNodeAgent» (план этапа 11, актуальная редакция: строки 1020–1403)

## Чек-лист

- [x] Прочитаны правила (AGENTS.base.md, TASKS.md §5/§7, TESTS.md, REVIEW.md, AGENTS.md worktree)
- [x] Прочитан план этапа 11 (§1–§6, §11, задача 2 — актуальная редакция от 20:57, задача 2: строки 1020–1403)
- [x] Изучены целевые файлы и тесты (задача 1, базовое состояние)
- [x] TDD красная фаза (тесты задачи 2 написаны, зафиксирован провал)
- [x] TDD зелёная фаза (реализация по плану)
- [x] Сборка Release (AdminPanel.UnitTests, IntegrationTests, весь `src/DataCluster.slnx` — 0/0)
- [x] Юнит-серии AdminPanel.UnitTests (163/0/0) и др. по плану задачи
- [x] Финальный отчёт заполнен

## 1. Вход и контекст

- Worktree/ветка: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, `feat-adminpanel`.
- HEAD на начало работы: `7a58bec` (задача 0 ревью; фактически HEAD `7a58bec`, коммиты `a46deba` — задача 1, `b820fc6` — задача 5, `06c2235` — задача 0).
- `git status --short` на начало: `M docs/.../stage-11/review.md` (параллельное ревью задачи 1 — не трогаем), `?? docs/.../stage-11/task-2-report.md` (этот отчёт).
- План этапа 11 обновлён автором в 20:57 (ожидаемый счётчик AdminPanel.UnitTests после задачи 2 пересчитан: **163 passed** = 155 + 8 `[Fact]`-кейсов; задача 2 теперь строки 1020–1403).
- Прочитан канон: `arch/adminpanel/02-etcd-contract.md` (актуальная редакция задачи 0), `arch/etcdnode/07-api.md` §2 (тела `keys`/`cluster/*`).
- Фактическая база счётчика AdminPanel.UnitTests — 155 (лид-рулинг; подтверждено `task-1-report.md:70–72`).
- Задача 1 фактически создала: `Core/PanelKey.cs`, `Core/ClusterModels.cs`, `Etcd/Api/{PanelKeyPrefixes,AdminPanelApiModels,IAdminPanelDataGateway,AdminPanelApiParser,AdminPanelDataGateway}.cs`, тесты `UnitTests/Api/*`.
- Тяжёлые прогоны (интеграционные тесты, `E2ePrepare`, compose) в задаче 2 не запускаются (задача 6); интеграционные тесты — только сборка.
- Каталог логов: `/tmp/datacluster-stage11-checks/` (создан `docker-config/cli-plugins` по §11 плана).

## 2. TDD красная фаза

Тесты написаны до правок production-кода:

- Юнит-тесты: `CoreSnapshotTests.cs`, `Alerting/EtcdAlarmRuleTests.cs`, `Inspection/EtcdMapperTests.cs`, `Etcd/SnapshotBuilderTests.cs`, `Certs/CertificateCheckServiceTests.cs`, `Parsing/{EtcdDomainParserTests,EtcdSnapshotsParserTests,ServicesParserTests,WorkerCertParserTests}.cs` переведены на `PanelKey`/`PanelMember`/`PanelAlarm`/`PanelAlarmType`; `Etcd/SnapshotRefresherTests.cs` переписан на `StubAdminPanelDataGateway : IAdminPanelDataGateway` (14 фактов, старый `StubEtcdGateway` оставлен в конце файла до задачи 3).
- Интеграционные тесты: созданы `FakeAdminPanelBackend.cs`, `PanelApiTestKit.cs`; изменены `FakeEtcdNodeAgent.cs` (новые маршруты `/api/admin-panel/*`, backend, `AdminPanel`), `EtcdContainerFixture.cs` (`_keys`/`Keys`, `PanelFactory(agentUrl, fixture)` с discovery), `AuthIntegrationTests.cs`, `ApiGuardIntegrationTests.cs`, `HealthzIntegrationTests.cs`, `CertChecksIntegrationTests.cs`, `EtcdSnapshotIntegrationTests.cs`, `WorkerApiIntegrationTests.cs`.

### Красная — UnitTests

- Команда (лог `/tmp/datacluster-stage11-checks/task2-red-unit-build.log`):
  `NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release > /tmp/datacluster-stage11-checks/task2-red-unit-build.log 2>&1; echo EXIT=$? >> ...`
- Итог: `EXIT=1`, `Ошибок: 37`, ни один тест не запускался. Фактические ошибки соответствуют ожиданию плана:
  - `CS1503: Аргумент 1: не удается преобразовать из "DataCluster.AdminPanel.UnitTests.StubAdminPanelDataGateway" в "DataCluster.Shared.Etcd.Client.IEtcdGateway"` — `SnapshotRefresherTests.cs` (все 14 конструкторов);
  - `CS0029: Не удается неявно преобразовать тип "DataCluster.AdminPanel.Core.PanelMember" в "DataCluster.Shared.Etcd.Client.EtcdMember"` — `CoreSnapshotTests.cs:68`;
  - `CS0029: ... "DataCluster.AdminPanel.Core.PanelAlarm" в "DataCluster.Shared.Etcd.Client.EtcdAlarm"` — `EtcdAlarmRuleTests.cs:17`, `EtcdMapperTests.cs:16`, `SnapshotRefresherTests.cs:373–374`;
  - `CS1503/CS0029: PanelKey → Kv` — `CertificateCheckServiceTests.cs:29`, `Parsing/*Tests.cs`.
- Отличие от плана: ошибки `CS0029/CS1503` также на `PanelKey → Kv` в парсер-тестах (план называл только `StubAdminPanelDataGateway → IEtcdGateway` и `PanelMember → EtcdMember`); причина та же — production-сигнатуры ещё на `Kv`/`Shared.Etcd`.

### Красная — IntegrationTests

- Команда (лог `/tmp/datacluster-stage11-checks/task2-red-integration-build.log`):
  `NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release > /tmp/datacluster-stage11-checks/task2-red-integration-build.log 2>&1; echo EXIT=$? >> ...`
- Итог: `EXIT=1`, `Ошибок: 3`, `Предупреждений: 0`; ни один тест не запускался:
  - `CS1503: Аргумент 1: не удается преобразовать из "DataCluster.AdminPanel.Etcd.Api.AdminPanelDataGateway" в "DataCluster.Shared.Etcd.Client.IEtcdGateway"` — `CertChecksIntegrationTests.cs:37`, `EtcdSnapshotIntegrationTests.cs:29`, `WorkerApiIntegrationTests.cs:40`.
- Отдельная под-фаза плана «новые факты падают на утверждениях после минимальной адаптации конструктора» не выполнялась: минимальная адаптация конструктора без переписывания тела `SnapshotRefresher` невозможна (старое тело вызывает `gateway.RangeAsync/StatusAsync/MemberListAsync/AlarmAsync`, которых нет в `IAdminPanelDataGateway`); красная фаза зафиксирована на компиляции, как основная формулировка плана. Новые факты 7/8/9/14 проверяют поведение, отличное от старого `FailTick`/meta-ошибок (см. раздел 3).

## 3. TDD зелёная фаза

Production-изменения по шагам 1–4, 7 плана (шаги 5–6 — тесты выше):

1. `Core/EtcdStatus.cs`: `Members` → `IReadOnlyList<PanelMember>`, `Alarms` → `IReadOnlyList<PanelAlarm>`, `using DataCluster.Shared.Etcd.Client;` удалён. `Core/Alerting/Rules/EtcdAlarmRule.cs`: `AlarmTypeName(PanelAlarmType)`, switch `PanelAlarmType.NoSpace/Corrupt`, XML-комментарий → `/api/admin-panel/cluster/alarms`, using удалён. `Core/DataCluster.AdminPanel.Core.csproj`: `ProjectReference` на `DataCluster.Shared.Etcd` удалён.
2. Парсеры: `EtcdDomainParser.Parse(PanelKey?, IReadOnlyList<PanelKey>)`, `EtcdSnapshotsParser.Parse(PanelKey?)`, `ServicesParser.Parse(IReadOnlyList<PanelKey>)`, `WorkerCertParser.Parse(string, PanelKey?, bool = false)`; using `Shared.Etcd.Client` удалён, тело не менялось, дублирующего `using DataCluster.AdminPanel.Core;` нет.
3. `Etcd/SnapshotRefresher.cs` переписан по §4.4: конструктор `IAdminPanelDataGateway data`; тик: `ReadMaintenanceAsync` (замер latency) → `ToEndpoint` (таблица §4.4: `LeaderMemberId = Leader ? Id : null`, `RaftIndex = null`, у недостижимого latency/version/dbSize/leader/term = null, Errors как пришли) → `alive`/`active` → параллельно `ReadKeysAsync(PanelKeyPrefixes.All)`, `ReadMembersAsync`, `ReadAlarmsAsync`; отказ maintenance/нет достижимых → `FailTick`; отказ keys → `FailTick` с причиной `"EtcdNode keys API read failed: " + keys.Error.Message`; отказ members/alarms → тик успешен, список пуст, meta-ошибки `"cluster/members: …"`/`"cluster/alarms: …"` в `Errors` активного endpoint; группировка `Prefix(items, prefix)` по 6 префиксам; `TickUnchanged`/`RememberTick` типизированы `PanelKey`/`PanelMember`/`PanelAlarm`; `parseErrors` = `keys.Value.Errors` + domain/export/services/cert; `FailTick(previous, statuses, now, reason, discovered)` берёт `WorkerEndpoints = discovered` и `WorkerHealth = LiveHealth(discovered, healthStore.Current)`, ошибка тика — `InvalidOperationException(reason)`; `EtcdUnreachableException`, `StatusOfAsync`, `WithFailoverAsync`, `ReadPrefixAsync`, `IsValidEndpoint`, `_endpointsWarned` удалены; `ExecuteAsync` (fallback 3 с + warning) и `EffectiveIntervalSeconds`/`IsRaftError` без изменений.
4. `Api/Program.cs`: добавлен `using DataCluster.AdminPanel.Etcd.Api;` и после `WorkerTlsMaterial` — `AddSingleton<AdminPanelDataGateway>()` + `AddSingleton<IAdminPanelDataGateway>(sp => sp.GetRequiredService<AdminPanelDataGateway>())`; регистрации `EtcdGateway` (строки 47–54 базового файла) не тронуты.
7. Тексты правил: `EtcdEndpointDownRule` (XML-комментарий `endpoint из cluster/maintenance`, message `etcd member unavailable: {url}`, hint про `panel reads via EtcdNode API`, remedy про `cluster membership (member list), not panel settings`), `WorkerApiUnreachableRule` message `…data reads (keys/cluster) and contour membership mutations/config proxy return 503; snapshot stays previous`; условия `Evaluate` не менялись.

Сборка и прогоны — раздел 4.

## 4. Сборка и тесты

### Сборка UnitTests (Release)

- Команда (лог `/tmp/datacluster-stage11-checks/task2-green-unit-build.log`):
  `NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release > ... 2>&1; echo EXIT=$? >> ...`
- Итог: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

### Прогон AdminPanel.UnitTests (Release, `--no-build`)

- Команда (лог `/tmp/datacluster-stage11-checks/task2-green-unit-tests.log`):
  `... dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > ... 2>&1; echo EXIT=$? >> ...`
- Итог: `Passed!  - Failed:     0, Passed:   163, Skipped:     0, Total:   163, Duration: 3 s - DataCluster.AdminPanel.UnitTests.dll (net11.0)`, `EXIT=0`.
- Счётчик совпал с обновлённым планом: **163 passed** = 155 (фактическая база после задачи 1) + 8 новых `[Fact]`-кейсов (`SnapshotRefresherTests`: 6 → 14 фактов, все `[Fact]`, `[Theory]` не добавлялись; остальные файлы тестов счётчики не меняли).

### Сборка IntegrationTests (Release)

- Команда (лог `/tmp/datacluster-stage11-checks/task2-green-integration-build.log`):
  `... dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release > ... 2>&1; echo EXIT=$? >> ...`
- Итог: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
- Интеграционные тесты **не запускались** (тяжёлый прогон, вне объёма задачи 2 — задача 6); проверена только сборка. Ожидание плана — 9 passed (существующие адаптированы, новых фактов нет) — не проверено.

### Release-сборка `src/DataCluster.slnx`

- Команда (лог `/tmp/datacluster-stage11-checks/task2-build-release.log`):
  `NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage11-checks/task2-build-release.log 2>&1; echo EXIT=$? >> ...`
- Итог: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`; собрано 22 проекта, включая `AdminPanel.Api/Core/Etcd/UnitTests/IntegrationTests` и `E2ePrepare`.
- Другие юнит-серии (`Shared.*`, `EtcdNode`, `StartupPanel`) в задаче 2 не запускались — вне объёма задачи (гейт задачи 6).

### Дополнительный прогон `SnapshotRefresherTests`

- `--no-build --filter "FullyQualifiedName~SnapshotRefresherTests"` (лог `/tmp/datacluster-stage11-checks/task2-green-refresher-tests.log`): `Passed! - Failed: 0, Passed: 14, Skipped: 0, Total: 14`, `EXIT=0` — 14 фактов, все `[Fact]`, новых `[Theory]` нет.

### Проверки

- `git diff --check` — пусто, `EXIT=0`.
- `git status --short` (наши пути): 29 изменённых + 2 новых (`FakeAdminPanelBackend.cs`, `PanelApiTestKit.cs`) + `task-2-report.md`; всё входит в список файлов задачи 2. Параллельный `stage-11/review.md` изменён ревьюером задачи 1 — не трогали; `plan.md` обновлён автором (20:57) — не трогали.
- `grep` по `SnapshotRefresher.cs`: `IEtcdGateway|EtcdGateway|DataCluster.Shared.Etcd|EtcdUnreachableException|EtcdEndpointFailover` — пусто; `PanelKeyPrefixes.All` — 1 строка (строка 84).
- `grep` по `src/DataCluster.AdminPanel.Core` (`DataCluster.Shared.Etcd|EtcdMember|EtcdAlarmType`, `--include=*.cs/*.csproj`) — пусто (`EXIT=1`).
- `grep` по `Parsing/*.cs`: `DataCluster.Shared.Etcd` — пусто; единственное вхождение `Kv` — комментарий `WorkerCertParser.cs:16` «Kv ключа» (план предписывал тело не менять; косметически не трогал).
- Правила: `endpoint из настроек|data reads are unaffected` в `Core` — пусто; `snapshot stays previous` — 1 (`WorkerApiUnreachableRule.cs:20`); `cluster/maintenance` — 1 (`EtcdEndpointDownRule.cs:3`); `failover over live endpoints` — пусто; `panel reads via EtcdNode API` — 1 (`EtcdEndpointDownRule.cs:21`).
- `Program.cs`: `using DataCluster.AdminPanel.Etcd.Api;` (строка 10), `AddSingleton<AdminPanelDataGateway>` (47), `AddSingleton<IAdminPanelDataGateway>` (48). Регистрации `EtcdGateway` не тронуты.
- Секреты/тела в новых сообщениях: `AdminPanelDataGateway` (задача 1) не менялся; `SnapshotRefresher` логирует только фиксированные строки/warning `RefreshIntervalSeconds <= 0`; `FakeEtcdNodeAgent` — тестовый дубль.
- `git diff --stat`: 29 tracked-файлов изменено (`+595/-228`), 2 новых файла интеграционных тестов и отчёт — untracked.

## 5. Изменённые и созданные файлы

Production (изменено 11):
- `src/DataCluster.AdminPanel.Api/Program.cs`
- `src/DataCluster.AdminPanel.Core/EtcdStatus.cs`
- `src/DataCluster.AdminPanel.Core/Alerting/Rules/EtcdAlarmRule.cs`
- `src/DataCluster.AdminPanel.Core/Alerting/Rules/EtcdEndpointDownRule.cs`
- `src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs`
- `src/DataCluster.AdminPanel.Core/DataCluster.AdminPanel.Core.csproj`
- `src/DataCluster.AdminPanel.Etcd/Parsing/EtcdDomainParser.cs`
- `src/DataCluster.AdminPanel.Etcd/Parsing/EtcdSnapshotsParser.cs`
- `src/DataCluster.AdminPanel.Etcd/Parsing/ServicesParser.cs`
- `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerCertParser.cs`
- `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs`

Юнит-тесты (изменено 10):
- `src/tests/DataCluster.AdminPanel.UnitTests/CoreSnapshotTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Alerting/EtcdAlarmRuleTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Inspection/EtcdMapperTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotBuilderTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Certs/CertificateCheckServiceTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/EtcdDomainParserTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/EtcdSnapshotsParserTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/ServicesParserTests.cs`
- `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/WorkerCertParserTests.cs`

Интеграционные тесты (создано 2, изменено 8):
- создано: `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeAdminPanelBackend.cs`
- создано: `src/tests/DataCluster.AdminPanel.IntegrationTests/PanelApiTestKit.cs`
- изменено: `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs`
- изменено: `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs`
- изменено: `src/tests/DataCluster.AdminPanel.IntegrationTests/AuthIntegrationTests.cs`
- изменено: `src/tests/DataCluster.AdminPanel.IntegrationTests/ApiGuardIntegrationTests.cs`
- изменено: `src/tests/DataCluster.AdminPanel.IntegrationTests/HealthzIntegrationTests.cs`
- изменено: `src/tests/DataCluster.AdminPanel.IntegrationTests/CertChecksIntegrationTests.cs`
- изменено: `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdSnapshotIntegrationTests.cs`
- изменено: `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs`

Отчёт (создан): `docs/superpowers/2026-12-20-etcd-gateway/stage-11/task-2-report.md`.

Ничего вне списка файлов задачи 2 не менялось. Коммиты не делались (коммитит лид).

## 6. Замечания и непроверенное

- **План обновлён автором в ходе работы (20:57):** ожидаемый счётчик `AdminPanel.UnitTests` после задачи 2 — 163 passed (155 + 8); фактически **163 passed / 0 failed / 0 skipped** — совпало.
- **Красная фаза:** зафиксирована на компиляции (UnitTests: 37 ошибок, IntegrationTests: 3 ошибки; все — ожидаемые `CS1503`/`CS0029` из плана + дополнительные `PanelKey → Kv` в парсер-тестах). Отдельная под-фаза «падение новых фактов на утверждениях после минимальной адаптации конструктора» не выполнялась: минимальная адаптация без переписывания тела `SnapshotRefresher` невозможна (старое тело вызывает методы `IEtcdGateway`, отсутствующие в `IAdminPanelDataGateway`). Поведенческая ценность новых фактов 7/8/9/14 подтверждается их логикой: старый `FailTick` сохранял `previous?.WorkerEndpoints` (факт 14), старые meta-ошибки были `"member/list: "`/`"alarm: "` (факты 8/9), факт 7 проверяет отказ `keys` как отказ тика с сохранением прежних Domain/WorkerCerts.
- **Не проверено:** запуск `AdminPanel.IntegrationTests` (9 passed) — тяжёлый прогон с docker, вне объёма задачи 2 (задача 6); проверена только Release-сборка проекта. Не проверены рантайм-поведение `FakeEtcdNodeAgent` по реальному HTTPS/mTLS и адаптированных интеграционных сценариев (только компиляция). `DataCluster.E2ePrepare`, compose, регрессия EtcdNode, остальные юнит-серии — не запускались (задача 6).
- **Мелкое замечание:** `Parsing/WorkerCertParser.cs:16` — XML-комментарий по-прежнему содержит «Kv ключа» (план предписывал тело не менять); на компиляцию/поведение не влияет, косметически не правил.
- `SnapshotBuilder.cs` (задача 3) пока сохраняет `using DataCluster.Shared.Etcd.Client;` — это вне списка файлов задачи 2; проект `Etcd` пока ссылается на `Shared.Etcd` (удаление — задача 3), поэтому сборка зелёная.
- В worktree параллельно изменён `stage-11/review.md` (ревью задачи 1) — не трогали; `plan.md` не редактировали.
- Новых численных бюджетов/ключей/пакетов нет; поведение `EtcdOptions` и настройки/auth/TLS не менялись (задача 3).

## Правка по ревью N1–N3

- Контекст: HEAD `b8efcbe` (план N2 закоммичен лидом; задачи 3 и 4 уже закоммичены в `e5ab39e`); их production-файлы не откатывались и не ломались. `plan.md` и `review.md` не редактировались. Коммиты не делались.
- Изменены только файлы задачи 2: `FakeAdminPanelBackend.cs`, `SnapshotRefresher.cs`, `SnapshotRefresherTests.cs`, `EtcdStatus.cs`, `WorkerCertParser.cs`; плюс этот отчёт.

### N1 (Средняя) — потокобезопасность `Routes`/`KeyRequests`

- `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeAdminPanelBackend.cs`: `KeyRequests` и `Routes` переведены с `List<T>` на `ConcurrentBag<string[]>` / `ConcurrentBag<string>` (`using System.Collections.Concurrent;`); в XML-комментарии зафиксировано, что коллекции потокобезопасны (панель шлёт keys/members/alarms параллельно) и что `Keys`/статусы между тиками не меняются во время запроса.
- `FakeEtcdNodeAgent.cs` не менялся: вызовы `.Add(...)` в обработчиках теперь идут в `ConcurrentBag<T>.Add` (потокобезопасно); чтение `Contain(...)` в `AdminPanelApiIntegrationTests`/`WorkerApiIntegrationTests` совместимо с `IEnumerable<T>`.
- Покрытие: `DataCluster.AdminPanel.IntegrationTests` собирается в составе Release-сборки (0/0); рантайм-прогон интеграции не запускался (задача 6).

### N2 (Средняя) — redaction-ошибки в сравнении неизменного тика

- `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs`: добавлено поле `private IReadOnlyList<KeyParseError>? _lastKeyErrors;`; `RememberTick(..., IReadOnlyList<KeyParseError> keyErrors)` запоминает `[.. keyErrors]`; `TickUnchanged(..., IReadOnlyList<KeyParseError> keyErrors)` проверяет `_lastKeyErrors is null` и сравнивает `keyErrors.SequenceEqual(_lastKeyErrors)` наравне с reads/members/alarms/statuses; оба вызова получают `keys.Value.Errors`. Изменение/появление/исчезновение redaction-ошибки при неизменных 6 списках `PanelKey`, members, alarms и endpoints теперь даёт `TickUnchanged == false` → снапшот пересобирается и `ParseErrors` строится заново (`keys.Value.Errors` + ошибки парсеров).
- Новый unit-факт (15-й в `SnapshotRefresherTests`): `RedactionErrorAppearsOrDisappears_RebuildsSnapshot` — 1-й тик без ошибок (`ParseErrors` пуст); добавление `KeyParseError("/workers/api_tls/etcdnode", "redacted value unavailable: value is not a JSON object; redaction required")` без изменения ключей/членов/тревог/endpoint'ов → 2-й тик: `ParseErrors` содержит эту запись, `Domain` пересобран (`NotBeSameAs`); очистка `KeyErrors` → 3-й тик: `ParseErrors` пуст, `Domain` пересобран; 4-й тик без изменений → неизменный тик (`Domain` тот же объект, `ParseErrors` пуст).
- TDD: красная фаза до правки — `dotnet test ... --no-build --filter "FullyQualifiedName~RedactionErrorAppearsOrDisappears_RebuildsSnapshot"` (лог `/tmp/datacluster-stage11-checks/task2-review2-red-test.log`): `Failed! - Failed: 1, Passed: 0, Skipped: 0, Total: 1`, `EXIT=1`, `Expected second.ParseErrors to contain a single item matching ..., but the collection is empty.`; после правки тот же фильтр (лог `/tmp/datacluster-stage11-checks/task2-review2-green-test.log`): `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1`, `EXIT=0`.

### N3 (Низкая) — устаревшие комментарии

- `src/DataCluster.AdminPanel.Core/EtcdStatus.cs:14`: `/// <summary>Результат GET /api/admin-panel/cluster/maintenance (или ошибки транспорта).</summary>`.
- `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerCertParser.cs:16`: `/// PanelKey ключа /workers/api_tls/&lt;name&gt; → публичные метаданные серта.`

### Команды и фактический вывод

- Сборка `AdminPanel.UnitTests` после правки (лог `/tmp/datacluster-stage11-checks/task2-review2-unit-build.log`): `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
- Прогон `AdminPanel.UnitTests` (лог `/tmp/datacluster-stage11-checks/task2-review2-unit-tests.log`):
  `NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/task2-review2-unit-tests.log 2>&1; echo EXIT=$? >> ...`
  → `Passed!  - Failed:     0, Passed:   160, Skipped:     0, Total:   160, Duration: 3 s - DataCluster.AdminPanel.UnitTests.dll (net11.0)`, `EXIT=0`.
  Примечание к ожиданию 164: на текущем HEAD (задачи 3 и 4 в `e5ab39e`) уже закоммичены задачи 3 (+1 факт) и 4 (−5 фактов): до правки было 159, +1 новый факт = **160**; это совпадает с итоговым ориентиром плана (`155 + 9 + 1 − 5 = 160`, plan.md §13). Ожидание «164» относится к состоянию сразу после задачи 2 (до задач 3–4).
- Release-сборка `src/DataCluster.slnx` (лог `/tmp/datacluster-stage11-checks/task2-review2-build-release.log`): `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`; собраны `AdminPanel.UnitTests`, `AdminPanel.IntegrationTests`, `DataCluster.E2ePrepare`.
- `git diff --check` — пусто, `EXIT=0`; изменённые файлы по этой правке: `EtcdStatus.cs`, `WorkerCertParser.cs`, `SnapshotRefresher.cs`, `FakeAdminPanelBackend.cs`, `SnapshotRefresherTests.cs` (и этот отчёт).
- Не проверено: рантайм-прогон `AdminPanel.IntegrationTests` (по правилам TESTS.md/задача 6) — только сборка; остальные юнит-серии/`E2ePrepare` не запускались (задача 6).
