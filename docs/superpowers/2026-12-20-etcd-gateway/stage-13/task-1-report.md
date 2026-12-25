# Этап 13, часть 2, задача 1 — живой бутстрап пароля seed по временному CA

- **Ветка/worktree:** `feat-etcd-gateway`, `.worktrees/feat-etcd-gateway`
- **База:** HEAD `dec16ca` (часть 1 и этап 14 приняты; план части 2 принят ревью `review-2.md`, 0 замечаний)
- **Файловый скоуп (ровно 2 новых файла):**
  - `src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapSeedEnvironment.cs`
  - `src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapPasswordLiveTests.cs`
- **Env-префикс (при каждой команде, не `export`):**
  `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`

## Чек-лист шагов

- [x] Изучить референсные фикстуры/утилиты (`TestPki`, `EtcdGateway`, `EtcdCredentialStore`, `EtcdMembershipEnvironment`, `EtcdNodeLiveLeaderEnvironment`, `PasswordEndpointTests`, `EtcdAuthProcess`, `Options`)
- [x] Проверить образ `datacluster/etcdnode:dev` на `dec16ca` (свежесть / `DataCluster.E2ePrepare`)
- [x] Написать `BootstrapSeedEnvironment.cs` и `BootstrapPasswordLiveTests.cs` (каркас + красная фаза без `ETCDNODE_BOOTSTRAP_CA_PEM`)
- [x] Красная фаза: Release-сборка тестового проекта + `--no-build` прогон, разбор логов, телеметрия/зачистка
- [x] Зелёная фаза: добавить `ETCDNODE_BOOTSTRAP_CA_PEM`, Release-сборка + `--no-build` прогон (1/0/0, EXIT=0)
- [x] Телеметрия `/tmp/datacluster-etcdb-it-<RunTag>` (до удаления, `reason.txt=success`, санитизированный inspect, без секретов), зачистка контейнера/томов/сети
- [x] `git diff --check` и гигиена новых файлов

## Изучение референсов

Прочитаны (только чтение, правок нет): `Api/TestPki.cs` (`GenerateCa`/`IssueCertificate`, SAN = CN + `localhost` + extra DNS, без EKU `serverAuth` и IP-SAN), `Api/PasswordEndpointTests.cs` (формат `{"password":…}`), `Docker/EtcdMembershipEnvironment.cs` (`WaitReadyAsync` 30×(3 с+1 с), `EnsureEtcdNodeImageAsync`, `DockerLogsAsync` оба потока), `EtcdNodeLiveLeaderEnvironment.cs` (`CreateApiClientWithCert` через `TlsChain.ValidateChain`/`TlsMaterial.LoadPem` + `X509CertificateLoader.LoadPkcs12`), `EtcdContainerFixture.cs`, `EtcdGateway.cs` (`EtcdHttpException.IsAuthError`, `RangeAsync`/`GetAsync`), `EtcdAuthProcess.cs:141,412–470`, `SeedBootstrapProcess.cs:64–158`, `Options.cs:567–648`, `ApiTlsProcess.cs:23–71,140–184`, `TlsEndpoints.cs:59–71`, `EtcdNodeApiAuthMiddleware.cs:75–124`, `PasswordHandler.cs:47–109`, `SettingsKeys.cs`.

## Инфраструктура и образ `datacluster/etcdnode:dev`

- `/tmp/datacluster-stage13-checks/` и `docker-config/cli-plugins -> ~/.docker/cli-plugins` уже существуют; `nuget-http-cache`, `nuget-plugins-cache`, `nuget-scratch` на месте.
- Пред-состояние docker: 0 контейнеров, 3 сети (`bridge`/`host`/`none`), 243 тома (чужие не трогать).
- Образ `datacluster/etcdnode:dev` = `sha256:d49f605e…`, Created `2026-12-25T14:44:59Z` — свежий на `dec16ca` (собран в этапе 14, задача 7 на том же production-коде; `dec16ca` содержит только docs). Повторный `DataCluster.E2ePrepare` не требуется, дублирование не выполнялось.

## Красная фаза

Созданы 2 новых файла (без `ETCDNODE_BOOTSTRAP_CA_PEM` в env контейнера): `BootstrapSeedEnvironment.cs`, `BootstrapPasswordLiveTests.cs`.

- Release-сборка тестового проекта (без `ETCDNODE_BOOTSTRAP_CA_PEM`):
  `<env-префикс> dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release > /tmp/datacluster-stage13-checks/task1-red-build.log 2>&1`
  → `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (job `bash-657c230ad3fc40c5`).
- Прогон: `<env-префикс> dotnet test … -c Release --no-build --filter "FullyQualifiedName~BootstrapPasswordLiveTests" > /tmp/datacluster-stage13-checks/task1-red.log 2>&1`
  → `Failed! - Failed: 1, Passed: 0, Skipped: 0, Total: 1, Duration: 30 s`, `EXIT=1` (job `bash-2b5a3b70c1dc41ee`).
  Ожидаемая причина: `System.TimeoutException : POST /api/etcd/password did not return 200 within 30 s: HTTP 401` — слот доверия — CA контура (`TlsEndpoints.cs:66–70`), серт CN `seed` по временному CA не принимается.
- Телеметрия красного прогона до удаления: `/tmp/datacluster-etcdb-it-cf29148c` (`reason.txt=failed`, `seed.log` 21484 B, `environment.txt` только имена env, `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`, `README-cleanup.txt`); grep `TestPassword`/`PanelPassword`/`PRIVATE KEY` по каталогу — пусто (`SECRETS_CLEAN`).
  Обнаружен дефект телеметрии фикстуры: `docker-inspect-safe.txt` не создан, т.к. `ProcessStartInfo.Arguments` на Unix не разбирает одинарные кавычки вокруг `--format`. Исправлено в фикстуре: переход на `ProcessStartInfo.ArgumentList` с константным `SafeInspectFormat` (только `State.Status`/`Ports`/`RestartPolicy`/`Mounts`/`Name`/`Id`), проверено пробой `docker inspect` (`task1-red-cleanup.log:2`, `PROBE_EXIT=0`, без `Config.Env`).
- Own-only зачистка красного прогона по `README-cleanup.txt` (`/tmp/datacluster-stage13-checks/task1-red-cleanup.log`, `EXIT=0`, `RM_EXIT=0`, `VOL_EXIT=0`, `NET_EXIT=0`): удалены `etcdb-cf29148c-seed`, тома `etcdb-cf29148c-net-seed-data`/`…-seed-snapshots`, сеть `etcdb-cf29148c-net`; финальное состояние — 0 контейнеров, 3 сети, 243 тома (ровно пред-состояние).

### Зелёная фаза

Добавлена строка `.WithEnvironment("ETCDNODE_BOOTSTRAP_CA_PEM", BootstrapCaPem)` в `BootstrapSeedEnvironment.BuildContainer`.

- Первый зелёный прогон (`task1-green-build.log`, `EXIT=0`; `task1-green.log`, job `bash-6cc11570e865420a`): `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1, Duration: 2 s`, но `EXIT=1` из-за `[Test Collection Cleanup Failure (etcdnode-bootstrap-seed-env)] Xunit.Sdk.TestPipelineException` — все assertions теста зелёные, упал teardown фикстуры.
  Причина по логам/состоянию docker (`/tmp/datacluster-etcdb-it-829567eb`, `reason.txt=teardown-error`, `docker-inspect-safe.txt`, `task1-green-teardown-fix-cleanup.log`): при `.WithCleanUp(false)` `IContainer.DisposeAsync()` только останавливает контейнер (`SIGTERM`, `Exited (0)`), не удаляя его; последующий `docker volume rm` не смог удалить тома, занятые остановленным контейнером. Сеть была удалена (Testcontainers ryuk).
  Исправление ТОЛЬКО в фикстуре (assertions и бюджеты не менялись): в успешной ветке `DisposeAsync` добавлен явный own-only `docker rm -f ContainerName` до `docker volume rm`, замены всех `docker …` вызовов на `ProcessStartInfo.ArgumentList`, а удаление сети — на `docker network rm NetworkName` (`okWhenMissing: true`) с последующим `AssertCleanAsync`. Own-only зачистка остатков этого прогона (`task1-green-teardown-fix-cleanup.log`): `etcdb-829567eb-seed` и 2 тома удалены (`RM_EXIT=0`, `VOL_EXIT=0`), сеть уже отсутствовала; финальное состояние ровно пред-состояние (0 контейнеров, 3 сети, 243 тома).
- Финальный зелёный прогон: Release-сборка `task1-green-build2.log` (`Предупреждений: 0, Ошибок: 0`, `EXIT=0`, job `bash-083024e1197844f0`); `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~BootstrapPasswordLiveTests" > /tmp/datacluster-stage13-checks/task1-green2.log 2>&1` → `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1, Duration: 2 s`, `EXIT=0` (job `bash-beb74c288de8425c`).

Все assertions §3.2 пройдены: анонимный range до пароля; POST `/api/etcd/password` от CN `seed` по временному CA → 200 и пароль в ответе отсутствует; анонимный auth-отказ (`IsAuthError`) после `BOOTSTRAP_AUTH`; успешный polling `BOOTSTRAP_WRITE` по `/etcd/config` и `/settings/etcdnode/installationId`; `/etcd/config` `"nodes":0`, `/settings/mode=docker`, installationId 4 hex, `/settings/adminpanel/auth/passwordHash`, `/settings/docker/network`; polling `/workers/api_tls/etcdnode` до `"updated_by":"etcdnode"` с `client_ca_pem==ApiCaPem`, `client_ca_key_pem==ApiCaKeyPem` и новым `cert_pem != ServerCertPem`; `/workers/api_tls/clients/etcdnode` с `cert_pem` и `updated_by=etcdnode`; после переключения CN `etcdnode` по CA контура читает `/api/etcd/config` (`"source"`), CN `seed` по временному CA получает 401, идемпотентный POST тем же паролем → 200; логи seed содержат ровно одну строку «пароль предложен», ровно одну строку `BOOTSTRAP_WRITE` + «доверие API переключено на CA контура», `BOOTSTRAP_AUTH` раньше `BOOTSTRAP_WRITE:`, секретов нет.

## Телеметрия, секреты и зачистка

- Финальный каталог `/tmp/datacluster-etcdb-it-0eefb27e` снят ДО удаления контейнера: `reason.txt=success`, `seed.log` 132435 B (оба потока), `docker-inspect-safe.txt` 778 B (`Name`/`Id`/`Status`/`Ports`/`RestartPolicy`/`Mounts`, без `Config.Env`), `environment.txt` (только имена env-переменных, без PEM/паролей), `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`; `README-cleanup.txt` не создан (успех).
- Маркеры в `seed.log`: `:77` «etcd auth: пароль предложен (значение не логируется)», `:174` `BOOTSTRAP_AUTH: учётка root создана, auth включён, клиент на кредах`, `:416` `BOOTSTRAP_WRITE: записано ключей: 24; доверие API переключено на CA контура`, `:969` `API server certificate reissued — node restart required`, `:1489` «etcd password: идемпотентный повтор (без изменения)».
- Grep по сохранённым артефактам финального прогона на `TestPassword`, `PanelPassword`, `PRIVATE KEY` — пусто (`SECRETS_CLEAN`).
- Зачистка выполнена фикстурой при любом исходе; финальное состояние docker: 0 контейнеров, 3 сети (`bridge`/`host`/`none`), 243 тома — ровно пред-состояние; чужие объекты не трогались.
- Каталоги предыдущих прогонов: `/tmp/datacluster-etcdb-it-cf29148c` (красная фаза, `reason.txt=failed`, разобрана и зачищена own-only), `/tmp/datacluster-etcdb-it-829567eb` (первый зелёный прогон, `reason.txt=teardown-error`, разобран и зачищен own-only).

## Гигиена и границы диффа

Полный лог `/tmp/datacluster-stage13-checks/task1-hygiene.log` (`EXIT=0`):
- `git diff --check` — пусто, `EXIT=0`; HEAD = `dec16ca` (коммиты не делались).
- `git status --porcelain --untracked-files=all -- arch/ src/ frontend/ deploy/ docker/` в гейт-скоупе: ровно 2 новых файла задачи 1 (`BootstrapSeedEnvironment.cs`, `BootstrapPasswordLiveTests.cs`); дополнительно видны чужие `src/.idea/` и 2 файла параллельной задачи 3 (`LiveEtcdNodeFixture.cs`, `LiveEtcdNodeIntegrationTests.cs`) — не трогались.
- `grep -rnE 'TODO|FIXME|Skip[[:space:]]*=|\[Fact\(Skip|Thread\.Sleep|etcdctl|ADMINPANEL_ETCD__ENDPOINTS'` по 2 новым файлам — пусто (`EXIT=1`); grep старых имён/числовых ключей/`etcdnode-seed` — пусто (`EXIT=1`); `grep 'inspect'` — только `docker inspect --format` с несекретными полями (`SafeInspectFormat`), `docker image inspect --format '{{.Id}}' datacluster/etcdnode:dev` (вывод не сохраняется) и имена артефактов, без `Config.Env`.
- P/Invoke, новые NuGet-пакеты, правки `.csproj`, канона `arch/`, production-кода, существующих тестов/фикстур и численных бюджетов — нет.

## Отклонения, обходы и непроверенное

- **Обходы NuGet/Docker:** не потребовались; предписанный env-префикс использовался литерально при каждой команде, `NUGET_PACKAGES`/`RestoreConfigFile` не добавлялись.
- **Правки фикстуры по итогам красного/первого зелёного прогона (только 2 новых файла, без ослабления assertions/бюджетов):** (1) `docker inspect --format` переведён на `ProcessStartInfo.ArgumentList` (в Unix `Arguments` не разбирает одинарные кавычки → `docker-inspect-safe.txt` не создавался); (2) успешный teardown получил явный own-only `docker rm -f` до `docker volume rm`, т.к. `WithCleanUp(false)` + `DisposeAsync()` оставляет остановленный контейнер и блокирует удаление томов; удаление сети — `docker network rm` с `okWhenMissing: true`.
- **Отклонение от плана:** красная фаза дала ожидаемый 401 на шаге 2 (`POST /api/etcd/password`), зелёная фаза прошла со 2-го прогона после исправления teardown (сам тест был зелёным и в 1-м прогоне). `DataCluster.E2ePrepare` не перезапускался: образ `sha256:d49f605e…` на `dec16ca` уже свежий (собран в этапе 14, задача 7).
- **Правка по ревью задачи 1 (`stage-13/review-task-1.md`, 1 Средняя):** `PhaseAsync` при фазе >60 с больше не перезаписывает `reason.txt` меткой `slow-*`: `CaptureArtifactsAsync` получил параметр `writeReason = true`, а медленная фаза дописывает строку `[PHASE]` в `phases.log` и собирает логи с `writeReason: false`. Assertions/бюджеты/логика теста не менялись. `git diff --check` пусто (`GIT_DIFF_CHECK_EXIT=0`), Release-сборка `Предупреждений: 0, Ошибок: 0`, `BUILD_EXIT=0`, `EXIT=0` (`/tmp/datacluster-stage13-checks/task1-reason-fix.log`).
- **Не проверено в задаче 1:** полная интеграционная серия `EtcdNode.IntegrationTests` (95/0/0), семь юнит-серий (1178), `DataCluster.E2ePrepare`, гейты части 2 и приёмка панели — входят в финальные гейты части 2/3 (лид); живой контур AdminPanel ↔ EtcdNode — задача 3.
