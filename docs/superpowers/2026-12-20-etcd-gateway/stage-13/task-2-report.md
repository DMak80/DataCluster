# Этап 13, часть 3, задача 2 — отчёт: живой stop+полная замена managed-узла

- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **База:** HEAD `df24736` (части 1–2 этапа 13 и этап 14 приняты)
- **Скоуп (ровно 2 файла: 1 A + 1 M):**
  - A `src/tests/DataCluster.EtcdNode.IntegrationTests/Supervision/StopRepairLiveTests.cs` (1 `[Fact]`, `[Collection(EtcdNodeLiveLeaderCollection.Name)]`)
  - M `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs` (`MarkFailed`/`_failed`)
- **Env-префикс при каждой команде (не `export`):**
  `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`
- **Режим запуска:** все команды только в фоне (`run_in_background: true`), job id фиксируется, `job_output` `wait` ≤30 с; полный вывод в `/tmp/datacluster-stage13-checks/task2-*.log`; сборка и тесты — отдельными командами, тесты только `--no-build`.

## Чек-лист шагов 1–7 теста и правок фикстуры

- [x] Фикстура `EtcdNodeLiveLeaderEnvironment.cs`: `public void MarkFailed() => _failed = true;`, `private bool _failed;`; при `_failed` в `DisposeAsync` — телеметрия снимается, начальное удаление ключей и destructive cleanup пропускаются; при успехе поведение прежнее
- [x] Шаг 1: `/etcd/config` = `EtcdConfigJson.Serialize(1, UtcNow.ToUnixTimeSeconds())`, `put.IsSuccess`
- [x] Шаг 2: поллинг (3×30 с, шаг 1 с) managed-узла `oldMember` (voting, `EtcdNodeName.TryParse`, `<i> == env.InstallationId`), `used`/`nodes` согласованы, `RUNNING` + `PlacedOn`; фиксация `oldMemberId`, `oldCreatedRevision`, `oldName`, `oldNodeId`, старых томов и `CreatedAt`
- [x] Шаг 3: политика `{"", "no"}`, `beforeId`, `State.Running == true`, `oldSince` (`/etcd/api/<oldName>`), `stopUnix`, `thresholdUnix = oldSince ?? stopUnix`
- [x] Шаг 4: `docker stop <oldName>` (exit 0), без немедленного inspect `Running=false`
- [x] Шаг 5: ожидание полной замены — новый member-ID/`<n>`/имя/`CreatedRevision`, новый container ID `afterId != beforeId`, старый контейнер/тома удалены, новые тома созданы заново и смонтированы, без host-портов, ключи `RUNNING`/`used`/удаление tombstone+`used/<oldName>`, credentialed `/etcd/api/<newName>` с `since_unix >= thresholdUnix`
- [x] Шаг 6: `try/catch` (`catch` → `env.MarkFailed()` + rethrow), destructive cleanup после `try/catch` только при успехе
- [x] Шаг 7: без фиксированных `sleep`, без пароля в аргументах docker, без правок production/канона/бюджетов

## 1. Предусловия и базлайн

- Фон, job `bash-4736c7d757c64318`, полный лог `/tmp/datacluster-stage13-checks/task2-baseline.log`, `EXIT=0`.
- HEAD `df247362ff34a26c3f40084ec4e55bec25cc2d9a`; `git status --short` — только untracked документы `stage-13/` и чужой `src/.idea/`.
- Docker: 0 контейнеров, 3 сети (`bridge/host/none`), 243 тома; образ `datacluster/etcdnode:dev` = `sha256:fabb11e3b94c0b000c5a83a1a8ad6abb231153eec10402417412821f1d38ea67`, created `2026-12-25T15:45:31.275976292Z` — свежий после `DataCluster.E2ePrepare` части 2 (`part-2-gates-report.md` §3), пересборка не требуется.
- Каталог `/tmp/datacluster-stage13-checks/{nuget-http-cache,nuget-plugins-cache,nuget-scratch,docker-config}` и симлинк `docker-config/cli-plugins -> ~/.docker/cli-plugins` на месте.

## 2. Реализация файлов задачи 2

- **M** `EtcdNodeLiveLeaderEnvironment.cs`: добавлены `private bool _failed;` и `public void MarkFailed() => _failed = true;`; в `DisposeAsync` начальное удаление `/etcd/`, `/settings/`, `/s3/clusters/`, `/workers/api_tls/etcdnode` и весь destructive cleanup (`_node*.DisposeAsync`, `_ownS3.DisposeAsync`, `RemoveVolumeAsync`, `_network.DeleteAsync`, `AssertCleanAsync`) обёрнуты условием `!_failed`; снятие телеметрии `/tmp/datacluster-etcdl-it-{RunTag}` выполняется при любом исходе до удаления; при `_failed` после `_http.Dispose()` — ранний `return`. `SingleLeaderTests` не вызывает `MarkFailed` — поведение при успехе неизменено.
- **A** `Supervision/StopRepairLiveTests.cs`: один `[Fact]` `StopManaged_FullReplacement_NewMemberAndContainer_OldDeleted`, `[Collection(EtcdNodeLiveLeaderCollection.Name)]`, namespace `DataCluster.EtcdNode.IntegrationTests.Supervision`; шаги 1–7 по плану §2; поллинги только существующие 3×30 с с `Task.Delay(1000)`/`Task.Delay(500)`; `docker inspect`/`docker volume inspect --format` только несекретных полей (`Id`, `State.Running`, `HostConfig.RestartPolicy.Name`, `HostConfig.PortBindings`, `NetworkSettings.Ports`, `Mounts`, `CreatedAt`, `Name`), полный `inspect` не сохраняется; пароль в аргументах docker отсутствует; `etcdctl` не используется; `try/catch` с `env.MarkFailed()` + rethrow, destructive cleanup только после `try/catch` при успехе.

## 3. Сборка Release

- Попытка 1 (фон, job `bash-f33509cc9b5e46af`, лог `/tmp/datacluster-stage13-checks/task2-green-build-restore-stall.log`): `dotnet build src/DataCluster.slnx -c Release` зависла на «Определение проектов для восстановления...» (>4 мин, причина — недоступность NuGet-источника в сети); задание отменено (`job_kill`), файлы репозитория/версии не менялись.
- Попытка 2 (фон, job `bash-57236830c2964f67`, лог `/tmp/datacluster-stage13-checks/task2-green-build.log`): `<env-префикс> dotnet build src/DataCluster.slnx -c Release --no-restore` по сохранённым `obj/project.assets.json` (обход из `AGENTS.md`, честность гейта сохранена). Факт: `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`, `Прошло времени 00:00:07.24`, `EXIT=0`; собраны все проекты решения, включая `DataCluster.EtcdNode.IntegrationTests` с новым `StopRepairLiveTests.cs`.

## 4. Прогон `StopRepairLiveTests --no-build`

- Фон, job `bash-4b1174c9db6e4df8`, полный лог `/tmp/datacluster-stage13-checks/task2-green.log`, `EXIT=0`.
- Команда: `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~StopRepairLiveTests"`.
- Факт (`task2-green.log:4`): `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1, Duration: 32 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0`.
- Первый прогон — приёмочный (характеризующий): Q1-a реализован принятыми задачами 5/6 и этапом 14, «красная фаза на старом коде» без отката принятого кода не воспроизводится; тест зелёный с первого раза, assertions не ослаблялись, повторных прогонов не было. Длительность 32 с < 60 с → `[PHASE]`-метка не требуется.
- Онлайн-наблюдение (фон, job `bash-65ade709f05b430b`, `/tmp/datacluster-stage13-checks/task2-online1.log`, `EXIT=0`): за ~18 с до финала контур `node1/2/3-1c245fa7` + `testcontainers-ryuk`, `etcd-node-9130-c79de9ab728a079e Exited (0) 7 seconds ago` — `docker stop` выполнен, замена в процессе; признаков зависания нет.
- События по телеметрии (`/tmp/datacluster-stage13-checks/task2-telemetry-events.log`): старый `<oldName>` `etcd-node-9130-c79de9ab728a079e` → итоговый новый `<newName>` `etcd-node-9130-40b7b78da9064f1f`, promotion `199fe3138829ae97`/`e36fe0fdc6c4b4bb`; до успешного member-add etcd трижды отклонял transient попытки (`rejecting member add request; local member has not been connected to all peers`) — штатный transient, финальная замена и доставка пароля прошли.

## 5. Телеметрия и зачистка

- Фон, job `bash-01c8ba6be1e94d1b`, полный лог `/tmp/datacluster-stage13-checks/task2-telemetry-cleanup.log`, `EXIT=0`.
- Телеметрия снята в `DisposeAsync` **до** удаления: `/tmp/datacluster-etcdl-it-1c245fa7/` — `node1-1c245fa7.log` 129848 B, `node2-1c245fa7.log` 552375 B, `node3-1c245fa7.log` 129825 B (даты 20:35 local).
- Grep по телеметрии (`PRIVATE KEY|TestPassword|PanelPassword` и фактические значения тестовых паролей) — пусто (`SECRETS_GREP_EXIT=1`); grep по `task2-green.log` — пусто (`LOG_SECRETS_GREP_EXIT=1`). Полный `docker inspect` с `Config.Env` не сохранялся; значения паролей/PEM в отчёт не переносятся.
- Own-only зачистка при успехе: `docker ps -a` пусто, `docker network ls` — 3 общие (`bridge/host/none`), `docker volume ls -q` = **243** (ровно базлайн), `docker ps -a --filter name=etcd-node-` и `docker volume ls --filter name=etcd-node-` пусты. Чужие объекты не тронуты.
- `MarkFailed` не срабатывал: падений/сохранённых контуров нет.

## 6. Статические гейты и границы диффа

- Фон, job `bash-87a9475e875e4cb7`, полный лог `/tmp/datacluster-stage13-checks/task2-static-gates.log`, `EXIT=0`; финальная сверка — job `bash-c39f430abe634ee4`, `/tmp/datacluster-stage13-checks/task2-final-checks.log`, `EXIT=0`.
- `git diff --check` — пусто (`G1_EXIT=0`); trailing whitespace в новом A-файле — пусто (`WS_EXIT=1`).
- Границы от `df24736` в гейт-скоупе `arch/ src/ frontend/ deploy/ docker/`: ровно **2 пути** — M `EtcdNodeLiveLeaderEnvironment.cs` (отслеживаемый) + A `Supervision/StopRepairLiveTests.cs` (untracked до коммита лида); `git diff` видит 1 отслеживаемый M, второе — untracked A (`git status --porcelain`).
- От `4c3bdb6` в том же скоупе: `git diff` — 130 путей (123 M + 7 A, 0 D) + 1 untracked A = **132 пути (124 M + 8 A)**, список `/tmp/datacluster-stage13-checks/task2-paths-total.txt`; production/канон/`deploy/`/`docker/`/`.csproj`/бюджеты не менялись.
- Grep-гейты: `TODO|FIXME` в диффе `df24736 -- src` — пусто; `Skip[[:space:]]*=|\[(Fact|Theory)\(Skip` в `src/tests/` — пусто; `DllImport|LibraryImport` в `src/` — пусто; `etcdctl|Thread\.Sleep|TODO|FIXME|Skip|Config\.Env` в новом тесте — пусто; пароли в новом тесте — пусто; старый контракт имён (`newK|oldK|...`) по `arch/ src/ deploy/ docker/` — пусто; `inspect` в новом тесте — только `docker [volume] inspect --format` с несекретными полями (`Id`, `State.Running`, `HostConfig.RestartPolicy.Name`, `HostConfig.PortBindings`, `NetworkSettings.Ports`, `Mounts`, `CreatedAt`, `Name`), `G8_EXIT=0`.

## 7. Отклонения и непроверенное

- **Инфраструктурный обход сборки:** первая `dotnet build src/DataCluster.slnx -c Release` без `--no-restore` зависла на восстановлении (`api.nuget.org` недоступен, >4 мин, лог `task2-green-build-restore-stall.log`); задание отменено, повтор с `--no-restore` по сохранённым `obj/project.assets.json` дал `0/0`, `EXIT=0`. Файлы репозитория, версии пакетов, `Directory.Packages.props`, бюджеты и assertions не менялись.
- **Непроверено в задаче 2:** полная серия `DataCluster.EtcdNode.IntegrationTests --no-build` (ожидается 96/0/0) и финальные гейты §3.2 — за задачей 4; `MarkFailed` при падении проверен чтением кода (падений в прогоне не было, контур не сохранялся); `DataCluster.E2ePrepare` не повторялся (образ `datacluster/etcdnode:dev` свежий после части 2, production/канон не менялись).
- Коммиты не делались; HEAD `df24736`.
