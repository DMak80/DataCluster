# Этап 7 — Задача 5 (исправление нестабильного теста `RemovingDeclaration_KeepsServiceAndClientCert`): отчёт исполнителя

- **Дата:** 2026-12-24
- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **Задание:** только «Задача 5» из `stage-7/plan.md` (строки 1881–1967): точечно исправить гонку в `ManagedServicesLiveTests.RemovingDeclaration_KeepsServiceAndClientCert` — после удаления декларации дождаться стабилизации контейнера поллингом `PollUntilAsync`/`ServiceRunningAsync` (существующий дедлайн 30 с), без фиксированного sleep, без ослабления/удаления/skip/ретраев; свежая Release-сборка и полный интеграционный прогон EtcdNode `--no-build` 93/0/0; коммит не делается.
- **Логи команд:** `/tmp/datacluster-stage7-checks/` (полные выводы и коды возврата).

## Чек-лист

- [x] Прочитаны правила и план (задача 5, `stage-7/plan.md:1881–1967`), `task-4-report.md` с анализом причины.
- [x] Каркас отчёта создан до правок.
- [x] Проверка исходного состояния: HEAD/ветка/`git status`, состояние `ManagedServicesLiveTests.cs`.
- [x] Правка теста: после `DeleteServiceDeclarationAsync(name)` — `PollUntilAsync(async () => await env.ServiceRunningAsync(name), ...)`, затем `InspectServiceAsync` и прежние проверки без ослабления; фиксированного sleep нет.
- [x] Свежая Release-сборка `src/DataCluster.slnx -c Release` (0 ошибок / 0 предупреждений, `EXIT=0`).
- [x] Полный интеграционный прогон EtcdNode `--no-build` (лог `gate-integration-etcdnode.log`) — 93 passed / 0 failed / 0 skipped, `EXIT=0`.
- [x] Телеметрия и зачистка после серии; `git diff --check`; итог и непроверенное зафиксированы.

## Исходное состояние

Лог: `/tmp/datacluster-stage7-task5-initial-state.log` (`EXIT=0`).

- HEAD: `c21011f43bacd078f36cf07a1aa3c6f8410db7ae` — «Этап 7: план — добавлена задача 5 (исправление флака RemovingDeclaration_KeepsServiceAndClientCert); отчёт гейтов задачи 4»; ветка `feat-etcd-gateway`. Задачи 0–3 этапа 7 закоммичены (`1cb2671` — задача 3, `bb46050` — ревью задачи 3).
- `git status --short` до правок: только чужой untracked `src/.idea/` и созданный каркас этого отчёта; `git diff` пуст.
- Предыдущий запуск задачи 5 следов не оставил: `task-5-report.md` не существовало, `ManagedServicesLiveTests.cs` был в состоянии HEAD (строки 238–239: `DeleteServiceDeclarationAsync` → одиночный `InspectServiceAsync`).
- Docker: только чужие `some-postgres`/`some-redis`; образы после задачи 4 — `datacluster/etcdnode:dev` `70bee9764a00` (15:19:31), `datacluster/startup-panel:dev` `95a74d07f22c`, `datacluster/adminpanel:dev` `166e3339374b`. Каталог `/tmp/datacluster-stage7-checks/` с `docker-config`/`nuget-packages` (обход прав из задачи 3) на месте; старый лог провального прогона `gate-integration-etcdnode.log` (93 total, 92 passed, 1 failed, `EXIT=1`, `RemovingDeclaration_KeepsServiceAndClientCert`, строка 243) прочитан перед перезаписью.
- Env-префикс при самой команде (не `export`): `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

## Причина и правка

Причина (из `task-4-report.md`, полный анализ без перезапуска): тест `RemovingDeclaration_KeepsServiceAndClientCert` ждал выпуска клиентского серта в etcd (строки 231–236), затем сразу удалял декларацию и одиночным `InspectServiceAsync(name)` проверял `State.Running` (строка 243). К этому моменту `e-services` на следующем тике видел доступный серт и отсутствие инжектированного env → штатный `Replace` по причине `injected-env` (`remove force` → `create` → `start`, `arch/etcdnode/processes/e-services.md` §4–§5; `ManagedServiceProcess.cs:123–133`); тест попадал в окно замены, когда контейнер уже создан, но ещё не запущен (`State.Running == false`). Это гонка теста, а не дефект продукта/канона; правка — только в тесте.

Правка (единственный изменённый файл — `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`, метод `RemovingDeclaration_KeepsServiceAndClientCert`): после `await env.DeleteServiceDeclarationAsync(name);` добавлено ожидание стабилизации контейнера существующим поллингом:
```csharp
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "service Running after declaration removal");
```
затем, как и раньше, `var containerAfterDelete = await env.InspectServiceAsync(name);` и прежние проверки без ослабления:
`containerAfterDelete.State.Running.Should().BeTrue("declaration removal is not a destructive action")` и `certAfterDelete.Value.Should().NotBeNull("client cert outlives its declaration")`. `ServiceRunningAsync` при отсутствии контейнера возвращает `false` (без исключения), при `Running=true` — `true`; `PollUntilAsync` использует существующий дедлайн 30 с (`EtcdNodeServicesEnvironment.cs:403–413`), новых бюджетов нет; фиксированного `Task.Delay`/`Thread.Sleep`, `skip`/`Ignore`/ретраев нет; число тестов не меняется (`ManagedServicesLiveTests` — 7, интеграционная серия — 93). Код/канон не менялись.

## Сборка и полный интеграционный прогон

### Свежая Release-сборка (отдельная команда, фон)

Команда (полный лог `/tmp/datacluster-stage7-checks/task5-build-release.log`, 44 строки):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release
```
Факты: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.

### Полный интеграционный прогон EtcdNode (`--no-build`, фон)

Старый лог провального прогона задачи 4 сохранён как `/tmp/datacluster-stage7-checks/gate-integration-etcdnode-failed-task4.log`. Команда §6 п.6 (полный лог `/tmp/datacluster-stage7-checks/gate-integration-etcdnode.log`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build
```

**Результат:** `Passed!  - Failed:     0, Passed:    93, Skipped:     0, Total:    93, Duration: 4 m 43 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0` — ровно ожидаемые 93/0/0, скипов нет, строк `Failed!`/`[FAIL]` нет. Прогон стартовал в течение ~10 с (появились контейнеры `etcdn-svc-de17ef0a-node1..3`, `-foreign`, `-svc-valid`/`-svc-valid-tick-2`); ход контролировался по логу и `docker ps` каждые ~30 с (в 15:30:31, 15:31:08, 15:31:43, 15:32:20, 15:32:56, 15:33:33, 15:34:08 — тесты шли: контейнеры `etcd-node-*`, случайные имена, `node1..3-cd4c2e2e`); зависания не было, финальная строка получена через 4 м 43 с (< 5 мин; на 1 с больше базы 4 м 42 с — в пределах ожидаемого, новых бюджетов нет). Перезапусков не было.

**Телеметрия/зачистка после серии** (логи `/tmp/datacluster-stage7-checks/task5-after-integration-cleanup.log`, `task5-telemetry-list.log`): `docker ps -a` — только чужие `some-postgres`/`some-redis`; сети — только `bridge`/`host`/`none`; именованных томов прогона нет (`grep -E 'etcdn|etcd-node|etcds-|etcdl-|svc-'` — пусто). Новые каталоги телеметрии этой серии: `/tmp/datacluster-etcds-it-c4d0154b/` (1 файл `node-a-3.log`), `/tmp/datacluster-etcdl-it-cd4c2e2e/` (3 файла `node1..3-cd4c2e2e.log`), `/tmp/datacluster-etcdn-it-f18ae8b1/` (3 файла `node1..3.log`), `/tmp/datacluster-etcdn-services-de17ef0a/` (12 файлов: inspect/log `node1..3`, `-foreign`, `-svc-foreign-api`, `-svc-issue`). Каталоги `/tmp/datacluster-etcdm-it-*` этой серией не создавались (их нет в списке `/tmp/datacluster-etcd*`); прочие каталоги старше 15:29 — от предыдущих прогонов и не трогались.

Наблюдение по тесту `removal` в зелёном прогоне (`task5-final-checks.log`): в логе лидера `/tmp/datacluster-etcdn-services-de17ef0a/etcdn-svc-de17ef0a-node1.log` по `svc-removal` есть только строка 4508 `service=etcdn-svc-de17ef0a-svc-removal state=ABSENT`, предупреждения `client-cert-read … is missing` нет — в этом прогоне серт уже был доступен на первом тике, замены контейнера не было, поллинг сразу увидел `Running=true`; тест прошёл. В провальном прогоне задачи 4 была та же гонка (серт появился на следующем тике → `Replace` по `injected-env`), и новая проверка ожидает завершения возможной замены вместо одиночного inspect в окне `remove`→`create`→`start`.

## Проверки и границы диффа

Лог `/tmp/datacluster-stage7-checks/task5-final-checks.log` (`EXIT=0`) и `task5-diff.patch.log`:

- `git diff --check` — пусто, `diff_check_exit=0`.
- `git status --short`: `M src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`, `?? docs/superpowers/2026-12-20-etcd-gateway/stage-7/task-5-report.md`, `?? src/.idea/` (чужой, не трогался).
- `git diff --stat` / `git diff --name-status`: один файл — `ManagedServicesLiveTests.cs`, `+2` строки: после `DeleteServiceDeclarationAsync(name)` добавлены `PollUntilAsync(async () => await env.ServiceRunningAsync(name), "service Running after declaration removal");` и её открывающая строка; прежние ассерты (`State.Running.Should().BeTrue(...)`, `certAfterDelete.Value.Should().NotBeNull(...)`) не менялись, `finally`/`CleanupScenarioAsync` не менялись.
- Счётчики: полная интеграционная серия — 93 total / 93 passed / 0 failed / 0 skipped; число тестов не изменилось; юнит-серии не затрагивались (код продукта/тестов других проектов не менялся).
- Бюджеты/таймауты не менялись: использован существующий `PollUntilAsync` (дедлайн 30 с), новых `Task.Delay`/`Thread.Sleep`/ретраев/skip нет.
- Правка только в тесте; канон/код продукта/прочие файлы не менялись; коммит не делался.

## Итог и непроверенное

**Итог задачи 5:** выполнена целиком по плану.
- Причина: гонка теста `RemovingDeclaration_KeepsServiceAndClientCert` с штатной заменой контейнера `e-services` по `injected-env` после выпуска клиентского серта (окно `remove`→`create`→`start`, `State.Running == false` при одиночном `InspectServiceAsync`).
- Правка: в `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` (+2 строки) после удаления декларации добавлен поллинг `EtcdNodeServicesEnvironment.PollUntilAsync(async () => await env.ServiceRunningAsync(name), "service Running after declaration removal")` (существующий дедлайн 30 с); затем прежние `InspectServiceAsync` и ассерты без ослабления. Фиксированного sleep, `skip`/`Ignore`/ретраев нет, тест не удалялся и не ослаблялся.
- Свежая Release-сборка `src/DataCluster.slnx -c Release` (лог `task5-build-release.log`): `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
- Полный интеграционный прогон EtcdNode `--no-build` (лог `gate-integration-etcdnode.log`): `Passed! - Failed: 0, Passed: 93, Skipped: 0, Total: 93, Duration: 4 m 43 s`, `EXIT=0`; старый провальный лог сохранён как `gate-integration-etcdnode-failed-task4.log`.
- Телеметрия снята (4 новых каталога), собственные контейнеры/сети/именованные тома прогона удалены; в `docker ps -a` только чужие `some-postgres`/`some-redis`. Коммит не делался (по указанию лида).

**Непроверенное (в рамках задачи 5 не запускалось):**
- Повторный прогон упавшего теста отдельно не выполнялся — план требует только полный интеграционный прогон после правки; он зелёный (93/0/0). В зелёном прогоне сценарий `removal` не потребовал замены контейнера (серт был доступен на первом тике), поэтому ветка ожидания при реальной замене проверена логикой правки и прежним анализом причины, а не воспроизведена отдельным прогоном.
- `DataCluster.E2ePrepare`, юнит-серии и прочие гейты задачи 4 в задаче 5 не перезапускались (план задачи 5 требует только свежую Release-сборку и полный интеграционный прогон; образы от `E2ePrepare` задачи 4 актуальны, т.к. код продукта с тех пор не менялся).
- Полное код-ревью этапа 7 заново (REVIEW.md §5.6) — задача ревьюера, не исполнителя.
