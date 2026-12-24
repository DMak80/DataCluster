# Этап 10 — Задача 5: живые интеграционные тесты discovery на реальном HTTPS — отчёт

- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`.
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md`, задача 5 (строки 1875–1998).
- Канон: `arch/adminpanel/02-etcd-contract.md` §5, `arch/etcdnode/07-api.md` §3.
- Логи команд: `/tmp/datacluster-stage10-task5-*.log`.
- Коммит не делается (закоммитит лид).
- Статус: выполнена (ожидает ревью и коммита лида).

## Чек-лист

- [x] Исходное состояние worktree/HEAD зафиксировано
- [x] Каркас отчёта создан
- [x] Красная фаза: создан `DiscoveryIntegrationTests.cs` (2 факта) до маршрута в `FakeEtcdNodeAgent`
- [x] Красная фаза: Release-сборка `AdminPanel.IntegrationTests` после добавления тестов
- [x] Красная фаза: прогон новых фактов до маршрута — 2 failed (`IsSuccess false`; маршрута нет → HTTP 404), лог зафиксирован
- [x] Реализация: `FakeEtcdNodeAgent` — открытый `GET /api/discovery/nodes`, свойства состояния и счётчик вызовов
- [x] Зелёная фаза: Release-сборка `AdminPanel.IntegrationTests` и решения — 0 ошибок / 0 предупреждений
- [x] Зелёная фаза: `DiscoveryIntegrationTests` — 2 passed / 0 failed / 0 skipped (лог)
- [x] Зелёная фаза: `AdminPanel.IntegrationTests` — 9 passed / 0 failed / 0 skipped (лог), телеметрия/зачистка
- [x] Проверки: `git diff --check`, границы диффа (только 2 пути задачи + отчёт), fixture/другие тесты/production не изменены
- [x] Итог и непроверенное зафиксированы

## 1. Исходное состояние

Команда (фон, лог `/tmp/datacluster-stage10-task5-baseline.log`): `pwd`, `git status --porcelain=v1 --branch`, `git log --oneline -8`, `git rev-parse HEAD`, `ls -la` каталога интеграционных тестов, `docker version`, `git diff --check`.

- Worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`; HEAD `d182f9c` («Этап 10, задача 4: код-ревью — принимается, N1 закрыт, замечаний нет»), перед ним `0b235b7`, `8ba9062` (задача 4), `12c5a55`, `685f47b` (задача 3), `e838251`, `4768460` (задача 2), `5530101`.
- Рабочее дерево чистое; перед началом создан только этот отчёт (`?? .../task-5-report.md`).
- Docker Engine 29.10.2 / Docker Desktop 4.103.0 доступен (`docker version` — Client и Server отвечают), `EXIT=0`.
- Подготовлен env-каталог: `/tmp/datacluster-stage10-task5-checks/{nuget-http-cache,nuget-plugins-cache,nuget-scratch,docker-config}`, симлинк `docker-config/cli-plugins` → `~/.docker/cli-plugins`. Инфраструктурных обходов через `/tmp` для NuGet и Docker-образов не потребовалось: restore/сборка и docker-прогоны выполнены штатно (подробности в §4).
- `EtcdContainerFixture.cs`, `TestPki.cs`, существующие 7 интеграционных тестов и production-код на момент начала задачи не менялись; `FakeEtcdNodeAgent.cs` (113 строк) маршрута `/api/discovery/nodes` не имеет.

## 2. Красная фаза

1. **Тесты до реализации маршрута.** Создан `src/tests/DataCluster.AdminPanel.IntegrationTests/DiscoveryIntegrationTests.cs` с двумя фактами:
   - `Poller_RealHttps_FailoverEntryPoints_StoresDiscoveryList`: `TestPki.GenerateCa` + `Issue` серверного (`etcdnode`, `ServerAuth`, `localhost`) и клиентского (`adminpanel`, `ClientAuth`) сертов; два `FakeEtcdNodeAgent.StartAsync`; `first.DiscoveryStatusCode = 503`, `second.DiscoveryStatusCode = 200`, `second.DiscoveryBody` — JSON-массив с `etcd-node-1`/`https://etcd-node-1:8080`/`since_unix=100`; `DiscoveryStore` пуст; материал `Material(caPem, clientPem, clientKey)`; `ServiceCollection` с `AddHttpClient(WorkerApiGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new WorkerTlsHandler(material))`; `await using var provider = services.BuildServiceProvider()`; `DiscoveryPoller` с `ApiOptions.Endpoints = [first.Url, second.Url]`, `WorkerApiOptions()` по умолчанию, `IDiscoveryStore` и `NullLogger`; `PollOnceAsync(TestContext.Current.CancellationToken)` → успех, `store.Current` — один `WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 100)`, `first.DiscoveryCalls == 1`, `second.DiscoveryCalls == 1`.
   - `Poller_RealHttps_KeepsLastList_WhenAllEndpointsFail`: один агент с `DiscoveryStatusCode = 200` и `DiscoveryBody` с фактическим динамическим `agent.Url` (`etcd-node-1`, `since_unix=1`); материал `Material(caPem)` (CA из env, без клиентского серта — discovery открыт); `Endpoints = [agent.Url]`; первый `PollOnceAsync` → успех, `store.Current` содержит `agent.Url`; затем `agent.DiscoveryStatusCode = 503` → второй `PollOnceAsync` неуспешен, `store.Current` сохраняет прежний `agent.Url`, `agent.DiscoveryCalls == 2`; затем `200` с `since_unix=2` → третий `PollOnceAsync` успешен, `store.Current` — `WorkerEndpoint("etcd-node-1", agent.Url, 2)`, `agent.DiscoveryCalls == 3`.

   В `FakeEtcdNodeAgent` до красной фазы добавлены только поля состояния (`DiscoveryStatus = 200`, `DiscoveryBody = "[]"`, `DiscoveryCalls = 0`) и свойства `DiscoveryStatusCode`/`DiscoveryBody`/`DiscoveryCalls`; маршрута `GET /api/discovery/nodes` ещё нет.

2. **Сборка (фон, `dotnet build ...IntegrationTests.csproj -c Release --nologo`).**
   - Первая попытка (лог `/tmp/datacluster-stage10-task5-red-build.log`): `EXIT=1`, 1 ошибка `CS0649: Полю "FakeEtcdNodeAgent.State.DiscoveryCalls" нигде не присваивается значение` (`TreatWarningsAsErrors=true`, маршрута-инкремента ещё нет). Для красной фазы поле инициализировано явно `public int DiscoveryCalls = 0;`.
   - Повторная сборка (лог `/tmp/datacluster-stage10-task5-red-build2.log`): `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

3. **Красный прогон (фон, `--no-build`, отдельная команда; лог `/tmp/datacluster-stage10-task5-red-test.log`):**
   ```
   dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~DiscoveryIntegrationTests"
   ```
   Результат: `Failed!  - Failed: 2, Passed: 0, Skipped: 0, Total: 2, Duration: 1 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=1`.
   - `Poller_RealHttps_FailoverEntryPoints_StoresDiscoveryList`: `Expected result.IsSuccess to be True, but found False.` (строка 59 теста).
   - `Poller_RealHttps_KeepsLastList_WhenAllEndpointsFail`: `Expected first.IsSuccess to be True, but found False.` (строка 88 теста).
   Маршрута `/api/discovery/nodes` в `FakeEtcdNodeAgent` на момент прогона нет: запрос к незарегистрированному пути Kestrel завершает 404, `DiscoveryPoller` возвращает failed (в выводе теста — `IsSuccess false`; точная причина `HTTP 404` пишется в warning-лог poller, который в тесте не собирается), `store.Current` остаётся пустым. Красная фаза поведенческая подтверждена. После добавления только маршрута (без изменения тестов/материала/HTTPS) оба факта проходят — см. §4, что подтверждает причину красноты (отсутствие маршрута, а не TLS/CA/клиент).

## 3. Реализация

- `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs`:
  - обновлён XML-комментарий класса: «отдаёт /healthz, /api/config, открытый /api/discovery/nodes и принимает /api/etcd/config, /api/restart»;
  - в `State` добавлены `public int DiscoveryStatus = StatusCodes.Status200OK;`, `public string DiscoveryBody = "[]";`, `public int DiscoveryCalls = 0;` (явная инициализация до появления маршрута — для сборки красной фазы без `CS0649`; после добавления маршрута поле инкрементируется);
  - свойства `DiscoveryStatusCode` (get/set `_state.DiscoveryStatus`), `DiscoveryBody` (get/set `_state.DiscoveryBody`), `DiscoveryCalls => _state.DiscoveryCalls`;
  - открытый маршрут (без проверки клиентского серта, Kestrel-подтверждение серта остаётся `AllowCertificate`):
    ```csharp
    app.MapGet("/api/discovery/nodes", (HttpContext context) =>
    {
        Interlocked.Increment(ref state.DiscoveryCalls);
        return Results.Text(state.DiscoveryBody, "application/json",
            System.Text.Encoding.UTF8, state.DiscoveryStatus);
    });
    ```
    Маршрут возвращает настроенные тестом статус/тело (`application/json`, UTF-8) и считает вызовы; существующие маршруты `/healthz`, `/api/config`, `PUT /api/etcd/config`, `POST /api/restart` и проверка клиентского серта не менялись.
- `src/tests/DataCluster.AdminPanel.IntegrationTests/DiscoveryIntegrationTests.cs` — новый файл (2 факта, см. §2); хелперы `Material(caPem, certPem = null, keyPem = null)` (строит `WorkerTlsMaterial` из `Options.Create(new ApiTlsOptions { ClientCaPem, ClientCert, ClientKey })` и `NullLogger<WorkerTlsMaterial>.Instance`) и `Poller(endpoints, store, provider)` (строит `DiscoveryPoller` из `Options.Create(new ApiOptions { Endpoints = endpoints })`, `Options.Create(new WorkerApiOptions())`, `IHttpClientFactory` из provider, store, `NullLogger<DiscoveryPoller>.Instance`). Отклонение от формулировки плана: хелпер `Poller` принимает `(endpoints, store, provider)` без неиспользуемого параметра `material` — материал уже захвачен в `WorkerTlsHandler` при регистрации `HttpClient`; поведение тестов соответствует плану.
- `EtcdContainerFixture.cs`, `TestPki.cs`, существующие 7 интеграционных тестов и production-код не менялись.

## 4. Зелёная фаза и проверки

Все команды запущены в фоне из worktree `feat-adminpanel`, полный вывод — в файлы `/tmp/datacluster-stage10-task5-*.log`. Env-префикс — литерально перед каждой командой: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-task5-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-task5-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-task5-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage10-task5-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`. Инфраструктурных обходов через `/tmp` не потребовалось: restore/сборка прошли штатно, образ etcd `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` доступен локально (контейнеры поднялись без ручных действий).

1. **Сборка `AdminPanel.IntegrationTests` (Release) после добавления маршрута** (лог `/tmp/datacluster-stage10-task5-green-build-it.log`):
   ```
   dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --nologo
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
2. **Прогон новых фактов (`--no-build`, отдельная команда)** (лог `/tmp/datacluster-stage10-task5-green-test-discovery.log`):
   ```
   dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~DiscoveryIntegrationTests"
   ```
   Результат: `Passed!  - Failed:     0, Passed:     2, Skipped:     0, Total:     2, Duration: 1 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=0`. Красная фаза (`Failed: 2`, `EXIT=1`) сменилась зелёной после добавления только маршрута `GET /api/discovery/nodes`; реальный HTTPS Kestrel + `WorkerTlsHandler` с CA из `ApiTlsOptions` работают, discovery без клиентского серта успешен (второй факт).
3. **Полная серия `AdminPanel.IntegrationTests` (`--no-build`, отдельная команда)** (лог `/tmp/datacluster-stage10-task5-green-test-all.log`):
   ```
   dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --nologo
   ```
   Результат: `Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 2 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=0` — **9 passed / 0 failed / 0 skipped** (7 существующих + 2 новых `DiscoveryIntegrationTests`).
4. **Release-сборка всего решения** (лог `/tmp/datacluster-stage10-task5-green-build-sln.log`):
   ```
   dotnet build src/DataCluster.slnx -c Release --nologo
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `Прошло времени 00:00:04.26`, `EXIT=0`.
5. **Финальная сборка после уточнения XML-комментария** `FakeEtcdNodeAgent` (лог `/tmp/datacluster-stage10-task5-final-build-sln.log`): та же команда `dotnet build src/DataCluster.slnx -c Release --nologo` — `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `Прошло времени 00:00:01.68`, `EXIT=0`.
6. **Финальный прогон `AdminPanel.IntegrationTests` (`--no-build`) после правки комментария** (лог `/tmp/datacluster-stage10-task5-final-test-all.log`): та же команда `dotnet test ...IntegrationTests.csproj -c Release --no-build --nologo` — `Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 3 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=0`. Скипов/фейлов нет; длительность 3 с (<60 с), строк `[PHASE]`/`Slow` нет.
7. **Телеметрия и зачистка.**
   - Полный прогон п.3 (17:19) создал 6 артефактов `/tmp/datacluster-adminpanel-it-dcadm-{d7f11ef08f99,fd2e7ac55c2f,6ea45c25c576,a1d994e8107d,0a425a1da148,f1e9f9a04910}` (лог `/tmp/datacluster-stage10-task5-telemetry-artifacts.log`): в каждом `reason.txt = success`, сняты `docker-inspect.txt`, `docker-logs.txt`, `docker-network-ls.txt`, `docker-ps.txt`, `docker-volume-ls.txt`, `docker-rm.txt`, `environment.txt` до удаления.
   - Финальный прогон п.6 (17:20) создал 6 новых артефактов `/tmp/datacluster-adminpanel-it-dcadm-{5a1040eb062f,90c98b9342d7,962d6b13fa54,9f6e9873a88f,a58283b75e27,bc8590f2e447}` (лог `/tmp/datacluster-stage10-task5-final-telemetry-cleanup.log`; в выборку `-mmin -4` также попали 6 артефактов прогона 17:19): у всех 12 `reason.txt = success`, полный набор docker-логов/inspect/environment снят. Каталоги `DiscoveryIntegrationTests` (in-process агенты) артефактов на диске не создают — только Kestrel в процессе теста.
   - После финального прогона (`final-telemetry-cleanup.log`): `docker ps -a --filter name=dcadm-` — пусто; `docker network ls --filter name=datacluster-test-` — пусто; `docker ps -a` — только чужие `some-postgres`/`some-redis` (не трогались); `docker network ls` — только `bridge`/`host`/`none`; собственных именованных томов прогона нет (`docker volume ls` — исторические anonymous и `pgw-panel-secrets`, не трогались; fixture именованных томов не создаёт). Ручная зачистка/`docker rm -f`/prune не потребовались — own-only teardown фикстуры отработал штатно.
8. **Итоговые проверки диффа/границ/паттернов** (лог `/tmp/datacluster-stage10-task5-final-greps.log`, полный diff `FakeEtcdNodeAgent` — `/tmp/datacluster-stage10-task5-final-diff-fake.log`):
   - `git status --short`: ` M src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs`, `?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-5-report.md`, `?? src/tests/DataCluster.AdminPanel.IntegrationTests/DiscoveryIntegrationTests.cs` — иных изменений/untracked нет;
   - `git diff --stat HEAD`: `1 file changed, 25 insertions(+), 1 deletion(-)` (только `FakeEtcdNodeAgent.cs`; новый тест 108 строк и отчёт — untracked);
   - `git diff --name-status HEAD -- arch src deploy docker frontend`: только `M src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs`;
   - production-код AdminPanel (`src/DataCluster.AdminPanel.Api`, `.Core`, `.Etcd`) — изменений нет; `EtcdContainerFixture.cs`, `TestPki.cs`, существующие 7 интеграционных тестов (включая адаптированные задачей 4 `CertChecksIntegrationTests`, `EtcdSnapshotIntegrationTests`, `WorkerApiIntegrationTests`) — изменений нет; `arch/`, `deploy/`, `docker/`, `frontend/` — не менялись;
   - `git diff --check` (tracked) — пусто, `diff_check_exit=0`; whitespace-проверка нового файла `git diff --no-index --check /dev/null .../DiscoveryIntegrationTests.cs` — пусто (код 1 ожидаем: есть различия);
   - grep маршрута/свойств: `FakeEtcdNodeAgent.cs:19` (XML-комментарий), `:30–32` поля `DiscoveryStatus`/`DiscoveryBody`/`DiscoveryCalls`, `:67–79` свойства `DiscoveryStatusCode`/`DiscoveryBody`/`DiscoveryCalls`, `:119–123` `app.MapGet("/api/discovery/nodes", ...)` с `Interlocked.Increment(ref state.DiscoveryCalls)` и `Results.Text(...)`;
   - запрещённые в тестах паттерны (`Thread.Sleep|Task.Delay|HttpClientHandler|DangerousAcceptAnyServerCertificateValidator|ServerCertificateCustomValidationCallback`) в `DiscoveryIntegrationTests.cs` и `FakeEtcdNodeAgent.cs` — пусто (`forbidden_grep_exit=1`); тесты используют `WorkerTlsHandler` и `TestPki`, фиксированных задержек нет.

## 5. Итог, границы диффа, не проверено

Изменённые/созданные файлы (коммит не делался):

```
 M src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs
?? src/tests/DataCluster.AdminPanel.IntegrationTests/DiscoveryIntegrationTests.cs
?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-5-report.md
```

Итого: 1 изменённый tracked-файл (`+25/−1`: XML-комментарий, 3 поля состояния, 3 свойства/счётчик, открытый маршрут `GET /api/discovery/nodes`), 1 новый интеграционный тест-файл (108 строк, 2 факта), отчёт задачи. Production-код, `arch/`, `EtcdContainerFixture.cs`, `TestPki.cs`, остальные тесты, `csproj`/`Directory.Packages.props` не менялись; задача 6 не затрагивалась.

**Итог:** задача 5 выполнена — `FakeEtcdNodeAgent` получил открытый `GET /api/discovery/nodes` с настраиваемыми статусом/телом и счётчиком вызовов; добавлены 2 живых интеграционных факта на реальном HTTPS (Kestrel + `WorkerTlsHandler`): (1) failover по входным точкам `503 → 200` с CA и клиентским сертом из env `ApiTlsOptions`, сохранение распарсенного списка; (2) сохранение последнего списка при `503` (опрос известного URL), отсутствие клиентского серта не мешает открытому discovery, восстановление при следующем `200` с обновлением `since_unix`. Красная фаза подтверждена (`Failed: 2`, `EXIT=1` до маршрута), зелёная — `DiscoveryIntegrationTests` 2/0/0; полная серия `DataCluster.AdminPanel.IntegrationTests` — **9 passed / 0 failed / 0 skipped** (`EXIT=0`, финальный прогон после последней правки); Release-сборка решения — 0 ошибок / 0 предупреждений; телеметрия снята, own-only зачистка чистая; `git diff --check` чист.

**Не проверено:**
- Сквозные гейты этапа (задача 6): `DataCluster.E2ePrepare`, остальные юнит-серии (в т.ч. повторный `AdminPanel.UnitTests` 122 — в задаче 5 production/unit-тесты не менялись), регрессия `EtcdNode.IntegrationTests`, проверка общего бюджета 44 путей и чужих областей — не запускались.
- Реальный контур из docker-контейнеров EtcdNode, приём env от `e-services`/seed, discovery по живым/умершим агентам, перевыпуск клиентского серта с пересозданием контейнера — этап 13; задача 5 проверяет discovery на in-process fake-агенте (реальный Kestrel HTTPS, `TestPki`, динамический порт `127.0.0.1:0`), как предписано планом.
- Фоновый цикл `DiscoveryPoller.ExecuteAsync` (`PeriodicTimer` 5 с) в рантайме не наблюдался — тесты вызывают `PollOnceAsync`; константа `Interval = 5 с` и юнит-факты `DiscoveryPollerTests` относятся к задаче 3.
- Повторный запуск упавших тестов не выполнялся: красная фаза — ожидаемое падение новых фактов до реализации маршрута, после анализа (маршрут отсутствует → 404) добавлен маршрут; нестабильных тестов не обнаружено.
