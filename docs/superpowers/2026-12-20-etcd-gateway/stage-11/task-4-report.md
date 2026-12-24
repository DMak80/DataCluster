# Задача 4 — Config/мутации через /api/admin-panel/config, удаление рестарт-прокси и SendToAsync; живой интеграционный факт

## Шапка

- Этап: 11 (трек B — AdminPanel)
- Задача: 4
- Ветка: feat-adminpanel
- Worktree: /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel
- Дата: 2026-12-24
- Статус: выполнено; правка по ревью N1 (учёт unit-счётчика) внесена в отчёт (коммит делает лид)

## Чек-лист

- [x] Прочитаны правила и план
- [x] Создан каркас отчёта
- [x] TDD: красная фаза зафиксирована
- [x] Реализация по плану
- [x] TDD: зелёная фаза зафиксирована
- [x] Юнит-тесты AdminPanel.UnitTests
- [x] Интеграционный тест AdminPanel.IntegrationTests
- [x] Итоговые счётчики и EXIT
- [x] Замечания/непроверенное
- [x] Правка по ревью N1 (учёт unit-счётчика) внесена в отчёт

## Прочитанные документы

- `AGENTS.base.md`, `TASKS.md` (§5, §7), `TESTS.md`, `REVIEW.md`, `AGENTS.md` worktree.
- `docs/superpowers/2026-12-20-etcd-gateway/stage-11/plan.md`: §1–§6 (включая §4.6, §4.7, задачи 0–4) и §11 (гейты, границы диффа, логи).
- Текущее состояние worktree: HEAD `a2283a6` (задача 3), `review.md` изменён параллельным ревьюером — не трогается.

## Красная фаза (TDD)

Изменены только тестовые ожидания (до правок production):
- `EtcdConfigCommandsTests.ValidNodes_ProxiesToAgent` ожидает `Path == "/api/admin-panel/config"`;
- `WorkerCommandsTests.EffectiveConfig_FailoverProxy_ReturnsJson` ожидает `Path == "/api/admin-panel/config"`;
- создан `AdminPanelApiIntegrationTests` (факт `Panel_DataAndConfig_GoThroughAdminPanelApi_WithMtls`);
- `RecordingGateway` временно сохраняет `SendToAsync`, факты `Restart_*`/`SendToAsync_*` ещё компилируются со старым production (удаляются в зелёной фазе).

Сборка Release до красных прогонов: `dotnet build src/DataCluster.slnx -c Release` → «Сборка успешно завершена», «Предупреждений: 0», «Ошибок: 0», `EXIT=0` (лог `/tmp/datacluster-stage11-checks/task4-red-build.log`).

Красный юнит-прогон (фильтр `EtcdConfigCommandsTests|WorkerCommandsTests|WorkerApiGatewayTests`, `-c Release --no-build`, лог `/tmp/datacluster-stage11-checks/task4-red-unit.log`):
- `EtcdConfigCommandsTests.ValidNodes_ProxiesToAgent [FAIL]`: фактический путь `"/api/etcd/config"`, ожидаемый `"/api/admin-panel/config"` (строка 21);
- `WorkerCommandsTests.EffectiveConfig_FailoverProxy_ReturnsJson [FAIL]`: фактический путь `"/api/config"`, ожидаемый `"/api/admin-panel/config"` (строка 43);
- итог: `Failed! - Failed: 2, Passed: 11, Skipped: 0, Total: 13, Duration: 71 ms`, `EXIT=1`.
- Примечание: фактическая формулировка FluentAssertions — «Expected gateway.SendCalls[0].Path to be the same string, but they differ at index 5…» (вместо указанной в плане «…but "…" was found»); суть расхождения путей та же.

Красный интеграционный прогон нового факта (`--filter "FullyQualifiedName~AdminPanelApiIntegrationTests"`, `-c Release --no-build`, лог `/tmp/datacluster-stage11-checks/task4-red-integration.log`):
- `Panel_DataAndConfig_GoThroughAdminPanelApi_WithMtls [FAIL]` на строке 60: `Expected agent.AdminPanel.LastConfigBody to be "{"nodes":2}", but found <null>.`
- Причина: `PUT /api/etcd/config` в панели уходит старым путём `/api/etcd/config` в старый маршрут fake-агента, поэтому `AdminPanel.LastConfigBody` не заполняется (новый маршрут `/api/admin-panel/config` не вызывается); до проверки 404 на рестарт выполнение не дошло, но старый `POST /api/restart` ещё зарегистрирован и вернул бы 202.
- Итог: `Failed! - Failed: 1, Passed: 0, Skipped: 0, Total: 1, Duration: 794 ms`, `EXIT=1`.
- Телеметрия: фикстура сохранила `/tmp/datacluster-adminpanel-it-dcadm-6f8bbdeff9db` (`reason.txt=failed`, `environment.txt`, `docker-inspect.txt`, `docker-logs.txt`, `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`, `README-cleanup.txt`). После анализа причина зафиксирована, свой контейнер `dcadm-6f8bbdeff9db-etcd` удалён (`docker rm -f`, `rm_exit=0`), `docker ps -a --filter name=dcadm-6f8bbdeff9db` пуст (лог `/tmp/datacluster-stage11-checks/task4-red-cleanup.log`).

## Реализация

- `src/DataCluster.AdminPanel.Api/Operations/EtcdConfigCommands.cs`:
  `ApplyNodesAsync` шлёт `PUT /api/admin-panel/config` с телом `new { nodes }`;
  валидация 0..7 и коды 200/400/409/503 не менялись; XML-комментарии класса и
  `PutEtcdConfigRequest` обновлены (UI `PUT /api/etcd/config`, прокси в секцию
  `adminpanel`).
- `src/DataCluster.AdminPanel.Api/Operations/WorkerCommands.cs`: удалён
  `RestartAsync`; `EffectiveConfigAsync` шлёт `GET /api/admin-panel/config`;
  XML-комментарий класса — read-only эффективный конфиг EtcdNode через API
  (секция adminpanel, failover по discovery; панель не вызывает старт/стоп),
  комментарий метода обновлён на `GET /api/admin-panel/config`.
- `src/DataCluster.AdminPanel.Api/Operations/OperationsModule.cs`: удалён
  маршрут `MapPost("/api/workers/etcdnode/{id}/restart", ...)`; UI-маршруты
  `PUT /api/etcd/config` и `GET /api/workers/etcdnode/effective-config` и
  `Error`-маппинг не менялись.
- `src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs`: удалён
  `SendToAsync`; XML-комментарий интерфейса — только `SendAsync`; из summary
  `WorkerApiUnavailableException` убрано упоминание конкретного instance.
- `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs`: удалён
  `SendToAsync`; XML-комментарий класса описывает failover `SendAsync`;
  `SendAsync`, `SendCoreAsync`, `OrderedEndpoints`, `TryEndpointUri`,
  `IsAgentAuthFailure`, `CreateClient` не менялись.
- `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs`:
  удалены старые маршруты `GET /api/config`, `PUT /api/etcd/config`,
  `POST /api/restart`, состояние `RestartStatus`/`ConfigStatus`/`LastConfigBody`
  и свойства `RestartStatusCode`/`ConfigPutStatusCode`/`LastConfigBody`;
  `Discovery*`, `/healthz`, `/api/discovery/nodes`, `/api/admin-panel/*`
  сохранены; XML-комментарий класса обновлён.
- `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs`:
  вместо `SendToAsync("etcd-node-1", POST, "/api/restart", ...)` —
  `SendAsync(PUT, "/api/admin-panel/config", new { nodes = 2 }, null, ct)` с
  проверками `StatusCode == 200`, `AdminPanel.LastConfigBody == "{\"nodes\":2}"`,
  `Routes` содержит `PUT /api/admin-panel/config`; `GET /api/admin-panel/config`
  для effective-config; негативный mTLS-сценарий через `SendAsync(GET,
  "/api/admin-panel/config", ...)` → `WorkerApiUnavailableException`; финальная
  часть с пустым discovery без изменений.
- `src/tests/DataCluster.AdminPanel.IntegrationTests/AdminPanelApiIntegrationTests.cs`
  (новый, 1 факт `Panel_DataAndConfig_GoThroughAdminPanelApi_WithMtls`):
  вход по паролю, проверки чтения ключей (`PanelKeyPrefixes.All`,
  `/settings/docker/network`) и `/cluster/members|alarms|maintenance`,
  `GET /api/workers` (`apiClientServices` содержит `adminpanel`, `certs` непуст,
  `targetCert` не null), `GET /api/etcd` (`members` содержит `etcd1`,
  достижимый endpoint `http://etcd1:2379`), `PUT /api/etcd/config` → 200 и
  `AdminPanel.LastConfigBody`, `GET /api/workers/etcdnode/effective-config` →
  200 `"source":"etcd"` и `GET /api/admin-panel/config` в `Routes`,
  `POST /api/workers/etcdnode/etcd-node-1/restart` → 404.
- Юнит-тесты: `RecordingGateway` оставлен только с `SendAsync` (удалены
  `SendToCall`/`SendToCalls`/`SendToAsync`); в `WorkerCommandsTests` удалены 2
  факта `Restart_*` (осталось 2); в `WorkerApiGatewayTests` удалены 3 факта
  `SendToAsync_*` (осталось 3, пути в вызовах — `/api/admin-panel/config`).

## Зелёная фаза (TDD)

Сборка Release после реализации:
`Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`
(лог `/tmp/datacluster-stage11-checks/task4-green-build.log`).

Полный прогон `DataCluster.AdminPanel.UnitTests` (`-c Release --no-build`):
`Passed! - Failed: 0, Passed: 159, Skipped: 0, Total: 159, Duration: 3 s`,
`EXIT=0` (лог `/tmp/datacluster-stage11-checks/task4-green-unit.log`) — это факт
на коммите задачи 4 `e5ab39e`; плановый счётчик 160 относится к объединённому
финальному HEAD после `fd01726` (см. раздел «Правка по ревью N1»).

Полный прогон `DataCluster.AdminPanel.IntegrationTests` (`-c Release --no-build`):
`Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10, Duration: 3 s`,
`EXIT=0` (лог `/tmp/datacluster-stage11-checks/task4-green-integration.log`).

Grep/diff-гейты задачи 4 (лог `/tmp/datacluster-stage11-checks/task4-gates.log`):
- `grep -rn '"/api/restart"\|"/api/config"' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Etcd --include='*.cs' --exclude-dir=obj` — пусто, exit 1;
- `grep -rn 'SendToAsync\|RestartAsync\|restartEtcdNode' src --include='*.cs' --exclude-dir=obj --exclude-dir=bin` — пусто, exit 1;
- `grep -rn '"/api/admin-panel/config"' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Etcd --include='*.cs' --exclude-dir=obj` — 2 строки (`EtcdConfigCommands.cs:35`, `WorkerCommands.cs:29`), exit 0;
- `grep -rn '"/api/etcd/config"' src/DataCluster.AdminPanel.Etcd --include='*.cs' --exclude-dir=obj` — пусто, exit 1;
- `grep -n '"/api/etcd/config"' src/DataCluster.AdminPanel.Api/Operations/OperationsModule.cs` — 1 строка (`17`, UI-маршрут сохранён), exit 0;
- `grep -rn 'restartEtcdNode\|Подтвердите рестарт' frontend/src` — пусто, exit 1;
- `git diff --check` — пусто, exit 0.

## Юнит-тесты

- Проект: `DataCluster.AdminPanel.UnitTests`.
- Команда: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/task4-green-unit.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/task4-green-unit.log`.
- Факт: `Passed!  - Failed:     0, Passed:   159, Skipped:     0, Total:   159, Duration: 3 s - DataCluster.AdminPanel.UnitTests.dll (net11.0)`, `EXIT=0`.
- Учёт счётчика (исправлено по ревью N1): на коммите задачи 4 `e5ab39e` фактически **159 passed / 0 failed / 0 skipped**. База после задачи 3 — 164 кейса (163 после задачи 2 + 1 кейс задачи 3); задача 4 удаляет ровно 5 `[Fact]`-кейсов (`WorkerCommandsTests` −2, `WorkerApiGatewayTests` −3) и не добавляет unit-кейсов: 164 − 5 = 159. 160-й кейс добавляет `fd01726` (правка N2 задачи 2, вне объёма задачи 4). Действующий план требует на объединённом финальном HEAD **160 passed / 0 failed / 0 skipped** (164 + 1 − 5 = 160), что подтверждено задачей 6 (`task-6-report.md:97`). Прежнее утверждение о совпадении с плановым ожиданием 159 было неверным и удалено.
- Красная фаза (до реализации): `Failed! - Failed: 2, Passed: 11, Skipped: 0, Total: 13, Duration: 71 ms`, `EXIT=1` (лог `/tmp/datacluster-stage11-checks/task4-red-unit.log`).

## Интеграционные тесты

- Проект: `DataCluster.AdminPanel.IntegrationTests`.
- Команда: `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage11-checks/task4-green-integration.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-checks/task4-green-integration.log`.
- Факт: `Passed!  - Failed:     0, Passed:    10, Skipped:     0, Total:    10, Duration: 3 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=0`.
- Ожидание плана: 10 passed / 0 failed / 0 skipped (+1 новый факт) — совпало.
- Телеметрия зелёного прогона: создано 7 новых каталогов
  `/tmp/datacluster-adminpanel-it-dcadm-00993bece93a`,
  `...-88254ec1e7e2`, `...-3c66237b9b7a`, `...-eace41b5c16a`,
  `...-00caf0dfe488`, `...-1dd7dc9e00db`, `...-592614ce345c`; у каждого
  `reason.txt=success` и сняты до удаления `docker-inspect.txt`,
  `docker-logs.txt`, `docker-ps.txt`, `docker-network-ls.txt`,
  `docker-volume-ls.txt`, `environment.txt`, `docker-rm.txt` (лог
  `/tmp/datacluster-stage11-checks/task4-green-telemetry.log`).
  `docker ps -a --filter name=dcadm-`, `docker network ls --filter name=dcadm`,
  `docker volume ls --filter name=dcadm` — пусто; своих контейнеров/сетей/томов
  после teardown нет, чужие ресурсы не трогались.
- Красная фаза нового факта (`--filter "FullyQualifiedName~AdminPanelApiIntegrationTests"`):
  `Failed! - Failed: 1, Passed: 0, Skipped: 0, Total: 1, Duration: 794 ms`,
  `EXIT=1` (лог `/tmp/datacluster-stage11-checks/task4-red-integration.log`);
  упавший сценарий сохранил `/tmp/datacluster-adminpanel-it-dcadm-6f8bbdeff9db`
  (`reason.txt=failed`) с docker-артефактами; после разбора свой контейнер
  `dcadm-6f8bbdeff9db-etcd` удалён (`rm_exit=0`, лог
  `/tmp/datacluster-stage11-checks/task4-red-cleanup.log`).

## Команды и EXIT

Использовался литеральный env-префикс из §11 плана при каждой команде:
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.
Инфраструктурных обходов через `/tmp` (offline NuGet и т. п.) не потребовалось.

| Шаг | Команда (после env-префикса) | EXIT | Фактический итог | Лог |
|---|---|---:|---|---|
| Red build | `dotnet build src/DataCluster.slnx -c Release` | 0 | Сборка успешно завершена; Предупреждений: 0; Ошибок: 0 | `/tmp/datacluster-stage11-checks/task4-red-build.log` |
| Red unit | `dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~EtcdConfigCommandsTests\|FullyQualifiedName~WorkerCommandsTests\|FullyQualifiedName~WorkerApiGatewayTests"` | 1 | Failed: 2, Passed: 11, Skipped: 0, Total: 13 | `/tmp/datacluster-stage11-checks/task4-red-unit.log` |
| Red integration | `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~AdminPanelApiIntegrationTests"` | 1 | Failed: 1, Passed: 0, Skipped: 0, Total: 1 | `/tmp/datacluster-stage11-checks/task4-red-integration.log` |
| Green build | `dotnet build src/DataCluster.slnx -c Release` | 0 | Сборка успешно завершена; Предупреждений: 0; Ошибок: 0 | `/tmp/datacluster-stage11-checks/task4-green-build.log` |
| Green unit | `dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build` | 0 | На `e5ab39e`: Passed: 159, Failed: 0, Skipped: 0, Total: 159; план на объединённом HEAD — 160/0/0 после `fd01726` (см. «Правка по ревью N1») | `/tmp/datacluster-stage11-checks/task4-green-unit.log` |
| Green integration | `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build` | 0 | Passed: 10, Failed: 0, Skipped: 0, Total: 10 | `/tmp/datacluster-stage11-checks/task4-green-integration.log` |
| Grep/diff-гейты | см. раздел «Зелёная фаза (TDD)» | 0 (у пустых grep — ожидаемый 1) | все проверки соответствуют плану | `/tmp/datacluster-stage11-checks/task4-gates.log` |

## Замечания и непроверенное

- **Расхождение формулировки, не сути:** в красном юнит-прогоне FluentAssertions
  печатает «Expected gateway.SendCalls[0].Path to be the same string, but they
  differ at index 5…» вместо приведённой в плане «…but "/api/etcd/config" was
  found»; фактический и ожидаемый пути совпадают с планом.
- **Красный интеграционный факт остановился раньше проверки рестарта:** первое
  падение — на `agent.AdminPanel.LastConfigBody` (строка 60) из-за старого пути
  `/api/etcd/config`; проверка `POST .../restart → 404` в красном прогоне не
  выполнялась, но старый маршрут `/api/restart` ещё существовал. В зелёном
  прогоне обе проверки (config через `/api/admin-panel/config` и 404 на
  рестарт) прошли.
- **Файлы вне задачи:** `docs/superpowers/2026-12-20-etcd-gateway/stage-11/review.md`
  изменён параллельным ревьюером задачи 2; мной не трогался. Мои изменения —
  только 5 production-файлов, 3 unit-теста, 2 изменённых integration-файла,
  новый `AdminPanelApiIntegrationTests.cs` и этот отчёт. Коммиты не делались.
- **Не проверено в задаче 4:** остальные юнит-серии этапа, `DataCluster.E2ePrepare`,
  регрессия `EtcdNode.IntegrationTests` (93) и полный гейт границ диффа этапа
  относятся к задаче 6 и здесь не запускались; живой факт задачи 4 проверяет
  реальный HTTPS/mTLS к in-process fake-агенту EtcdNode с реальной фикстурой etcd
  (как предусмотрено планом), а не к docker-контейнеру EtcdNode (этап 13).
- **Счётчик unit на объединённом HEAD:** собственный прогон задачи 4 на `e5ab39e`
  дал 159/0/0; результат 160/0/0 на объединённом финальном HEAD после `fd01726`
  подтверждён отчётом задачи 6 (`task-6-report.md:97`), в задаче 4 не
  перезапускался.

## Правка по ревью N1

Ревью задачи 4 (`docs/superpowers/2026-12-20-etcd-gateway/stage-11/review.md`,
пункт N1, Средняя) указало на неверный учёт счётчика unit-тестов: отчёт
утверждал совпадение фактического результата 159 с плановым ожиданием 159 и не
фиксировал расхождение с действующим планом, который требует 160 на
объединённом финальном HEAD.

Факты и доказательства:
- На коммите задачи 4 `e5ab39e` (база `a2283a6`, после задачи 3) полный прогон
  `DataCluster.AdminPanel.UnitTests` дал
  `Passed!  - Failed:     0, Passed:   159, Skipped:     0, Total:   159`,
  `EXIT=0` (`/tmp/datacluster-stage11-checks/task4-green-unit.log:4`).
- Динамика кейсов xUnit: 163 после задачи 2 (`task-2-report.md:81`); +1 кейс
  задачи 3 → 164 после задачи 3 (`task-3-report.md:108–110`). Задача 4 удаляет
  ровно 5 `[Fact]`-кейсов: 2 в `WorkerCommandsTests` (`Restart_TargetsSelectedAgent`,
  `Restart_NoInstance_Unavailable`) и 3 в `WorkerApiGatewayTests`
  (`SendToAsync_*`), новых unit-кейсов не добавляет: 164 − 5 = 159 на `e5ab39e`.
- 160-й кейс добавляет коммит `fd01726` — правка N2 задачи 2, вне объёма
  задачи 4 (`task-2-report.md:181, 194–195`).
- Действующий план требует на объединённом финальном HEAD 160 кейсов
  (164 + 1 − 5 = 160); это подтверждено задачей 6:
  `DataCluster.AdminPanel.UnitTests` — `Failed: 0, Passed: 160, Skipped: 0,
  Total: 160` (`task-6-report.md:97`).

Исправлено в этом отчёте: убрано неверное утверждение о совпадении с планом
(ожидание 159 — не плановое); в разделах «Зелёная фаза (TDD)»,
«Юнит-тесты», таблице «Команды и EXIT» и «Замечания и непроверенное»
зафиксировано: 159/0/0 — факт на `e5ab39e`, плановый и подтверждённый задачей 6
счётчик на объединённом финальном HEAD — 160/0/0 после `fd01726`. Код, тесты,
план и прочие файлы не менялись; изменён только этот отчёт.
