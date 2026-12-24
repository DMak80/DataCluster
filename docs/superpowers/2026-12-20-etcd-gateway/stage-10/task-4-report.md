# Этап 10 — Задача 4: потребители discovery, DI-регистрации, удаление `/etcd/api/*`-читателя и `WorkerEndpointsParser` — отчёт

- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`.
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md`, задача 4 (строки 1662–1873).
- Канон: `arch/adminpanel/02-etcd-contract.md` §4–§5, `arch/adminpanel/01-architecture.md` §6, §8.
- Логи команд: `/tmp/datacluster-stage10-task4-*.log`.
- Коммит не делается (закоммитит лид).
- Статус: выполнена (ожидает ревью и коммита лида).

## Чек-лист

- [x] Исходное состояние worktree/HEAD зафиксировано
- [x] Каркас отчёта создан
- [x] Красная фаза: новый факт `DiscoveryListChange_IsAppliedOnUnchangedTick` и адаптация unit-тестов
- [x] Красная фаза: лог падения/несборки зафиксирован (`red1`: 8 ошибок компиляции; `red2`: 1 failed / 121 passed)
- [x] Реализация: `WorkerApiGateway`, `IWorkerApiGateway`, `WorkerHealthPoller`
- [x] Реализация: `SnapshotRefresher`, `WorkerEndpoint`, `WorkerApiUnreachableRule`
- [x] Реализация: удаление `WorkerEndpointsParser` и его теста
- [x] Реализация: `Program.cs` — DI discovery
- [x] Зелёная фаза: Release-сборка `AdminPanel.UnitTests` и всего `src/DataCluster.slnx` — 0 ошибок / 0 предупреждений (логи)
- [x] Зелёная фаза: `AdminPanel.UnitTests` 122 passed / 0 failed / 0 skipped `--no-build` (логи: до и после сборки решения)
- [x] Интеграционные тесты адаптированы; `AdminPanel.IntegrationTests` 7 passed / 0 failed / 0 skipped (лог), телеметрия/зачистка проверены
- [x] Grep-проверки (нет `WorkerEndpointsParser`, нет `"/etcd/api/"` в production, один аргумент `WorkerTlsHandler`, DI discovery в `Program.cs`)
- [x] `git diff --check` без ошибок
- [x] Итоговый diff/файлы зафиксированы в отчёте

## 1. Исходное состояние

Команда (фон, лог `/tmp/datacluster-stage10-task4-status.log`): `git status --porcelain=v1 --branch`, `git log --oneline -10`, grep ссылок по `src/`.

- Ветка `feat-adminpanel`; HEAD `12c5a55` («Этап 10, задача 3: код-ревью — принимается, замечаний нет»), перед ним `685f47b` (задача 3), `e838251` (ревью задачи 2), `4768460` (задача 2), `9601772` (задача 1), `fce7000` (задача 0).
- Рабочее дерево чистое; перед началом создан только этот отчёт (`?? .../task-4-report.md`).
- Задачи 0–3 выполнены и приняты: `ApiOptions`/`ApiTlsOptions` и `WorkerTlsMaterial`/`WorkerTlsHandler` уже из env; `DiscoveryStore`/`IDiscoveryStore`, `DiscoveryResponseParser`, `DiscoveryPoller` существуют (`src/DataCluster.AdminPanel.Etcd/Discovery/`), но не подключены к `Program.cs` и потребителям.
- Потребители на базе: `WorkerApiGateway` (конструктор `IOptions<WorkerApiOptions>, IHttpClientFactory, ISnapshotStore`; `OrderedEndpoints` из `store.Current?.WorkerEndpoints`), `WorkerHealthPoller` (`ISnapshotStore store`; `RunOnceAsync` из `store.Current?.WorkerEndpoints`), `SnapshotRefresher` (конструктор без discovery; читает `/etcd/api/` и вызывает `WorkerEndpointsParser.Parse`), `Program.cs` без регистраций discovery.
- Каталоги NuGet-кэша для env-префикса: `/tmp/datacluster-stage10-task4/nuget-{http-cache,plugins-cache,scratch}`.

## 2. Красная фаза

### 2.1. Тесты до правок production (несборка)

До изменения production-кода обновлены/созданы тесты:
- `src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerApiGatewayTests.cs` — `SettableStore`/`ISnapshotStore`/`EtcdSnapshot` убраны, `MakeWithStatus` создаёт `DiscoveryStore` с `endpoints` и передаёт его в `WorkerApiGateway` (6 фактов, сценарии/ожидания те же);
- `.../Workers/WorkerHealthPollerTests.cs` — `SettableStore` убран, `Make` создаёт `DiscoveryStore` с переданными `WorkerEndpoint[]`, передаёт в `WorkerHealthPoller` (2 факта);
- `.../Etcd/SnapshotRefresherTests.cs` — во всех 5 фактах конструктор дополнен `DiscoveryStore` после `EtcdNodeHealthStore` (в фактах 1/5 засеян `WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1)`, в 2/3/4 пуст); из сидов `StubEtcdGateway` удалены строки `/etcd/api/etcd-node-1` (было 2: факты 1 и 5); добавлен 6-й факт `DiscoveryListChange_IsAppliedOnUnchangedTick` (сид etcd `{"/etcd/config": "{\"nodes\":1}"}`, discovery `[n1]`, health `[Healthy n1, Unreachable gone]`, первый тик → `WorkerEndpoints == [n1]`; затем discovery `[n2]` и health `[Unreachable n1, Healthy n2]`, второй тик при тех же etcd-данных → `IsSuccess`, `WorkerEndpoints == [n2]`, `WorkerHealth` содержит `n2` и не содержит `n1`);
- удалён `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/WorkerEndpointsParserTests.cs` (−4 факта).

Сборка (фон, лог `/tmp/datacluster-stage10-task4-red1-build.log`, выжимка `/tmp/datacluster-stage10-task4-red1-summary.txt`; env-префикс `NUGET_HTTP_CACHE_PATH/NUGET_PLUGINS_CACHE_PATH/NUGET_SCRATCH` → `/tmp/datacluster-stage10-task4/...` при самой команде):
```
dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
```
Результат: `Предупреждений: 0`, `Ошибок: 8`, `EXIT=1`: `CS1729: "SnapshotRefresher" не содержит конструктор, который принимает аргументы 8` (6 фактов `SnapshotRefresherTests`, строки 39/68/88/116/139/179), `CS1503: Аргумент 1: не удается преобразовать из "DiscoveryStore" в "ISnapshotStore"` (`WorkerHealthPollerTests.cs:24`), `CS1503: Аргумент 3: ... "DiscoveryStore" в "ISnapshotStore"` (`WorkerApiGatewayTests.cs:37`). Тесты не запускались — бинарник не собран.

### 2.2. Заглушка сигнатур без нового поведения (поведенческая краснота)

Внесены только сигнатурные/минимальные правки, чтобы тесты собрались, без удаления `/etcd/api/*`-пути и без обновления `TickUnchanged`: `WorkerApiGateway` и `WorkerHealthPoller` переведены на `IDiscoveryStore` (их сценарии уже ожидают discovery); `SnapshotRefresher` получил параметр `IDiscoveryStore discovery` и использует `discovered` только в ветке пересборки `SnapshotBuilder.Build`, а прежняя ветка `TickUnchanged` по-прежнему берёт `lastApplied.WorkerEndpoints`; чтение `/etcd/api/` и `WorkerEndpointsParser` пока остались.

Сборка (фон, лог `/tmp/datacluster-stage10-task4-red2-build.log`, выжимка `/tmp/datacluster-stage10-task4-red2-build-summary.txt`):
```
dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
```
Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

Прогон (фон, `--no-build`, отдельная команда; лог `/tmp/datacluster-stage10-task4-red2-test.log`, выжимка `/tmp/datacluster-stage10-task4-red2-test-summary.txt`):
```
dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --nologo
```
Результат: `Failed!  - Failed: 1, Passed: 121, Skipped: 0, Total: 122`, `EXIT=1`. Упал ровно новый факт `SnapshotRefresherTests.DiscoveryListChange_IsAppliedOnUnchangedTick`: `Expected store.Current!.WorkerEndpoints to be equal to [etcd-node-2 ...], but [etcd-node-1 ...] differs at index 0` (строка 198) — `TickUnchanged` не применяет новый список discovery. Красная фаза поведенческая подтверждена; остальные 121 (включая обновлённые gateway/health/refresher) зелёные.

## 3. Реализация

Production (`src/`):
1. `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs` — добавлен `using ...Etcd.Discovery`; конструктор: последний параметр `IDiscoveryStore discovery` вместо `ISnapshotStore store`; `OrderedEndpoints() => [.. discovery.Current.OrderBy(e => e.InstanceId, StringComparer.Ordinal)]`; комментарий класса — URL из последнего списка discovery, failover/401-403/503 без изменений.
2. `src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs` — комментарий `WorkerApiUnavailableException` про «нет живых endpoints последнего списка discovery / конкретного instance / агент отверг mTLS (401/403) — 503-ветка панели…»; интерфейс/сигнатуры не менялись.
3. `src/DataCluster.AdminPanel.Etcd/Workers/WorkerHealthPoller.cs` — `using ...Etcd.Discovery`; конструктор: первый параметр `IDiscoveryStore discovery` вместо `ISnapshotStore store`; `RunOnceAsync`: `var endpoints = discovery.Current.Where(e => TryUri(e.Url, out _)).ToArray();`; комментарий — `/healthz` по последнему списку discovery.
4. `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` — `using ...Etcd.Discovery`; конструктор: после `IEtcdNodeHealthStore healthStore` добавлен `IDiscoveryStore discovery`; после `var now = time.GetUtcNow()` — `var discovered = discovery.Current;`; удалены чтение `/etcd/api/` (`apiTask`, `await apiTask`, запись в `reads`, условие `!api.IsSuccess`), вызов `WorkerEndpointsParser.Parse` (`apiParsed`) и `parseErrors.AddRange(apiParsed.Errors)`; в ветке `TickUnchanged` `refreshed` теперь `WorkerEndpoints = discovered, WorkerHealth = LiveHealth(discovered, healthStore.Current)`; в `SnapshotBuilder.Build` передаются `discovered` и `LiveHealth(discovered, healthStore.Current)`. `FailTick`, `RememberTick`/`TickUnchanged` (алгоритм; теперь 6 префиксов в `reads` без `/etcd/api/`) и остальные чтения не менялись.
5. `src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs` — только комментарий: элемент последнего списка discovery (`GET /api/discovery/nodes`, `arch/adminpanel/02-etcd-contract.md` §4), `CertThumbprint` — sha256 серта на грани инстанса, null — старая версия не пишет; запись/сигнатуры без изменений.
6. Удалён `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs`.
7. `src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs` — комментарий/hint/Message про discovery: `"EtcdNode API unreachable: discovery list is empty — contour membership mutations return 503; data reads are unaffected"`, `Hint: "no live EtcdNode API endpoints in discovery list — all entry points unanswered"`; `Kind`, `Id` (`worker-api-unreachable:etcdnode`), severity, target, remedy не менялись.
8. `src/DataCluster.AdminPanel.Api/Program.cs` — добавлен `using DataCluster.AdminPanel.Etcd.Discovery;`; после регистрации `IEtcdNodeHealthStore` добавлены `AddSingleton<DiscoveryStore>()`, `AddSingleton<IDiscoveryStore>(sp => sp.GetRequiredService<DiscoveryStore>())`, `AddSingleton<DiscoveryPoller>()`, `AddHostedService(sp => sp.GetRequiredService<DiscoveryPoller>())`. Остальные строки `Program.cs` (env-опции, etcd gateway, `"workers"` HttpClient с `WorkerTlsHandler(material)`, регистрации refresher/poller) не менялись.

Интеграционные тесты (адаптация, без новых фактов; `FakeEtcdNodeAgent`/`EtcdContainerFixture` не менялись):
9. `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdSnapshotIntegrationTests.cs` — `using ...Discovery`; `DiscoveryStore` засеян `WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1)` и передан в `SnapshotRefresher` после `EtcdNodeHealthStore`; проверки `WorkerEndpoints` и остальные оставлены.
10. `.../CertChecksIntegrationTests.cs` — `using ...Discovery`; в `SnapshotRefresher` передан пустой `new DiscoveryStore()`; второй этап вместо удаления etcd-ключа `/workers/api_tls/clients/adminpanel` и повторных refresh использует `withoutOwn = new WorkerTlsMaterial(Options.Create(new ApiTlsOptions { ClientCaPem = fixture.CaPem }), NullLogger<WorkerTlsMaterial>.Instance)` и `redService = new CertificateCheckService(store, withoutOwn, TimeProvider.System)`: `adminpanel` красный с причиной `"own client certificate is missing in env"`, `etcdnode` зелёный. Снапшот/fixture не менялись.
11. `.../WorkerApiIntegrationTests.cs` — `using ...Discovery`; вместо `PutAsync("/etcd/api/etcd-node-1", ...)` создан `DiscoveryStore` с `WorkerEndpoint("etcd-node-1", agent.Url, 1759330000)` (фактический динамический URL агента); передан в `SnapshotRefresher` и в оба `WorkerApiGateway`; в конце вместо `DeleteKeyAsync("/etcd/api/etcd-node-1", ...)` — `discovery.Replace([]);`, далее прежние проверки `RefreshOnceAsync().IsSuccess` и алерта `worker-api-unreachable:etcdnode`; тест переименован в `PanelCallsAgent_WithOwnClientCertFromEnv_AndReturns503_WhenDiscoveryEmpty` (счётчик тот же); assert’ы 202/200/503 сохранены.

Unit-тесты и тесты — см. §2 (обновлены до production-правок); итоговые счётчики — §4.

## 4. Зелёная фаза и проверки

Все команды запущены в фоне из worktree `feat-adminpanel`, полный вывод — в файлы `/tmp/datacluster-stage10-task4-*.log`. Env-префикс при самой команде: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-task4/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-task4/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-task4/nuget-scratch`; для интеграционного прогона также `DOCKER_CONFIG=/tmp/datacluster-stage10-task4/docker-config` (симлинк `cli-plugins` → `~/.docker/cli-plugins`) и `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`. Инфраструктурных обходов через `/tmp` для NuGet не потребовалось (restore/сборка прошли штатно).

1. **Сборка `AdminPanel.UnitTests` (Release) после реализации** (лог `/tmp/datacluster-stage10-task4-green1-build-unit.log`, выжимка `/tmp/datacluster-stage10-task4-green1-build-unit-summary.txt`):
   ```
   dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
2. **Прогон `AdminPanel.UnitTests` (`--no-build`, отдельная команда)** (лог `/tmp/datacluster-stage10-task4-green1-test-unit.log`, выжимка `/tmp/datacluster-stage10-task4-green1-test-unit-summary.txt`):
   ```
   dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --nologo
   ```
   Результат: `Passed!  - Failed:     0, Passed:   122, Skipped:     0, Total:   122, Duration: 3 s - DataCluster.AdminPanel.UnitTests.dll (net11.0)`, `EXIT=0` — **122 passed / 0 failed / 0 skipped**. Арифметика: база 125 (после задачи 3) − 4 (удалён `WorkerEndpointsParserTests`) + 1 (новый факт `DiscoveryListChange_IsAppliedOnUnchangedTick`) = 122; по файлам: `SnapshotRefresherTests` 5→6, `WorkerApiGatewayTests` 6 (без изменений сценариев), `WorkerHealthPollerTests` 2, `WorkerEndpointsParserTests` удалён (−4).
3. **Release-сборка всего решения** (лог `/tmp/datacluster-stage10-task4-green2-build-sln.log`, выжимка `/tmp/datacluster-stage10-task4-green2-build-sln-summary.txt`):
   ```
   dotnet build src/DataCluster.slnx -c Release --nologo
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`; собраны в т.ч. `DataCluster.AdminPanel.UnitTests`, `DataCluster.AdminPanel.IntegrationTests`, `DataCluster.EtcdNode.IntegrationTests`.
4. **Повторный финальный прогон `AdminPanel.UnitTests` (`--no-build`) после сборки решения** (лог `/tmp/datacluster-stage10-task4-green4-test-unit-final.log`):
   ```
   dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --nologo
   ```
   Результат: `Passed!  - Failed:     0, Passed:   122, Skipped:     0, Total:   122, Duration: 3 s`, `EXIT=0` — финальный прогон **122 passed / 0 failed / 0 skipped**.
5. **Интеграционная серия `AdminPanel.IntegrationTests` (`--no-build`, существующие 7 фактов после адаптации)** (лог `/tmp/datacluster-stage10-task4-green3-it-adminpanel.log`):
   ```
   dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --nologo
   ```
   Результат: `Passed!  - Failed:     0, Passed:     7, Skipped:     0, Total:     7, Duration: 2 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=0`; `Skipped: 0`. Телеметрия/артефакты прогона: 6 новых каталогов `/tmp/datacluster-adminpanel-it-dcadm-*` с mtime `Dec 24 17:09:46–47 2026` и `reason.txt = success` (`93636b9a79ef`, `4e0213c1424e`, `f4158c695404`, `3a0fd48398d7`, `97617c78ccef`, `10b05499294b`; лог `/tmp/datacluster-stage10-task4-final-evidence.log`). Зачистка проверена (`/tmp/datacluster-stage10-task4-it-cleanup-check.log`): `docker ps -a` — только чужие `some-postgres`/`some-redis`, контейнеров `dcadm-*` нет; `docker network ls` — только `bridge`/`host`/`none`, тестовых сетей нет; собственных именованных томов прогона нет (в списке только исторические/чужие anonymous-тома и `pgw-panel-secrets`, не трогались). Исторические артефакты `/tmp/datacluster-adminpanel-it-*` других прогонов не удалялись (чужие/прошлых серий).
6. **Grep-проверки** (лог `/tmp/datacluster-stage10-task4-greps.log`, поиск с `--exclude-dir=bin --exclude-dir=obj`):
   - `grep -rn 'WorkerEndpointsParser' src/` → пусто (`grep_exit=1`);
   - `grep -rn '"/etcd/api/"' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd` → пусто (`grep_exit=1`); в AdminPanel-тестах остался только сид фикстуры `EtcdContainerFixture.cs:180` (разрешён планом, fixture не менялась); в `SnapshotRefresher.cs` `/etcd/api/` отсутствует;
   - `grep -rn 'new WorkerTlsHandler(' src/` → `Program.cs:58` и `WorkerApiIntegrationTests.cs:51,78` — все с одним аргументом;
   - `grep -n 'ISnapshotStore' src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs src/DataCluster.AdminPanel.Etcd/Workers/WorkerHealthPoller.cs` → пусто (`grep_exit=1`);
   - `Program.cs`: строки 41–44 — `AddSingleton<DiscoveryStore>()`, `AddSingleton<IDiscoveryStore>(sp => sp.GetRequiredService<DiscoveryStore>())`, `AddSingleton<DiscoveryPoller>()`, `AddHostedService(sp => sp.GetRequiredService<DiscoveryPoller>())`; `using DataCluster.AdminPanel.Etcd.Discovery` присутствует;
   - `IDiscoveryStore` в production используется в `DiscoveryPoller`, `DiscoveryStore`, `SnapshotRefresher`, `WorkerApiGateway`, `WorkerHealthPoller`, `Program.cs`;
   - `WorkerApiUnreachableRule.cs`: текст/hint про discovery (строки 3, 20, 23), `Kind`/`Id`/severity/target/remedy не менялись.
7. **`git diff --check`** → пусто, `EXIT=0`; пробелы/конфликтные маркеры в диффе отсутствуют (`/tmp/datacluster-stage10-task4-greps.log`).
8. **Полный diff задачи** — `/tmp/datacluster-stage10-task4-diff-src.log` (774 строки); проверен на соответствие плану: путей вне задачи нет.

## 5. Итог, границы диффа, не проверено

Изменённые/удалённые отслеживаемые файлы (`git status --short`, лог `/tmp/datacluster-stage10-task4-greps.log`; коммит не делался):

```
 M src/DataCluster.AdminPanel.Api/Program.cs
 M src/DataCluster.AdminPanel.Core/Alerting/Rules/WorkerApiUnreachableRule.cs
 M src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs
 D src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs
 M src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs
 M src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs
 M src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs
 M src/DataCluster.AdminPanel.Etcd/Workers/WorkerHealthPoller.cs
 M src/tests/DataCluster.AdminPanel.IntegrationTests/CertChecksIntegrationTests.cs
 M src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdSnapshotIntegrationTests.cs
 M src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs
 D src/tests/DataCluster.AdminPanel.UnitTests/Parsing/WorkerEndpointsParserTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerApiGatewayTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerHealthPollerTests.cs
?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-4-report.md
```

Итого 15 путей кода/тестов (8 production + 5 unit-тестов + 3 integration-теста; из них 2 удаления) + этот отчёт. `git diff --stat HEAD`: `15 files changed, 123 insertions(+), 219 deletions(-)`. Не менялись: `arch/**`, `FakeEtcdNodeAgent.cs`, `EtcdContainerFixture.cs`, `EtcdOptions.cs`, `WorkerApiOptions.cs`, `ApiOptions.cs`/`ApiTlsOptions.cs`, `AdminPanelEnvironmentSource.cs`, `appsettings.json`, `EtcdSnapshot.cs`, `SnapshotBuilder.cs`, `SnapshotStore.cs`, `deploy/**`, `docker/**`, `frontend/**`, EtcdNode/StartupPanel/Shared, `csproj`/`Directory.Packages.props`, задачи 5–6.

**Итог:** задача 4 выполнена — `WorkerApiGateway`, `WorkerHealthPoller` и `SnapshotRefresher` переведены на `IDiscoveryStore`; `SnapshotRefresher` больше не читает `/etcd/api/` и не использует `WorkerEndpointsParser` (парсер и его 4 unit-факта удалены); `WorkerEndpoints`/`WorkerHealth` обновляются из discovery и на неизменном KV-тике; `Program.cs` регистрирует `DiscoveryStore`/`IDiscoveryStore`/`DiscoveryPoller` (hosted); тексты `WorkerApiUnreachableRule`/`WorkerEndpoint`/`IWorkerApiGateway` приведены к discovery; unit-тесты `DataCluster.AdminPanel.UnitTests` — **122 passed / 0 failed / 0 skipped**; интеграционные `DataCluster.AdminPanel.IntegrationTests` — **7 passed / 0 failed / 0 skipped**; Release-сборка решения — **0 ошибок / 0 предупреждений**; `git diff --check` чист.

**Не проверено:**
- `DataCluster.E2ePrepare`, остальные юнит-серии и регрессия `EtcdNode.IntegrationTests` — гейты задачи 6 (в задаче 4 собиралась только Release-сборка решения и запускались `AdminPanel.UnitTests`/`AdminPanel.IntegrationTests`).
- Живой HTTPS-опрос discovery через `DiscoveryPoller` и `GET /api/discovery/nodes` в `FakeEtcdNodeAgent` — задача 5 (+2 интеграционных факта); в задаче 4 `DiscoveryPoller` в интеграции не запускался (он зарегистрирован в `Program.cs`, но `Program`/веб-приложение интеграционными тестами задачи 4 не поднимались).
- Реальный контур из контейнеров EtcdNode, приём env от `e-services`/seed, перевыпуск клиентского серта с пересозданием контейнера — этап 13; `/api/admin-panel/*`, удаление etcd-клиента — этап 11.
- Фоновый цикл `DiscoveryPoller.ExecuteAsync` (реальный `PeriodicTimer`) в рантайме не наблюдался — только `Interval`/`PollOnceAsync` юнитами задачи 3.
