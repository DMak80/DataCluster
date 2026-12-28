# Этап 11, Task 10: Финальные гейты, отчёт и самопроверка плана

Ветка `feat-s3worker-stage-11`, worktree `.worktrees/feat-s3worker-stage-11`, база `ba6812b` (включает merge этапа 13 и блокирующие фиксы).

## План работы
- [x] Шаг 1.1: Release-сборка solution (тяжёлый прогон, отдельный слот №1, отпущен)
- [x] Шаг 1.2: 8 юнит-серий `--no-build` по очереди (без слота)
- [x] Шаг 1.3: `DataCluster.E2ePrepare` (тяжёлый прогон, отдельный слот №2, отпущен)
- [x] Шаг 1.4: 3 интеграционные серии по очереди, 3 snapshot/diff зачистки до/после каждой (отдельный слот на каждую серию)
- [x] Шаг 1.5: статические гейты (без слота) — выполнены до интеграционных серий
- [x] Шаг 2: самопроверка плана, фактические счётчики, расхождения с §2, «не проверено», риски и откат

## Общий env-префикс обхода `/tmp`

`DOTNET_CLI_UI_LANGUAGE=en NUGET_PACKAGES=/tmp/datacluster-stage11-checks/nuget-packages NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`

## Результаты гейтов

### Шаг 1.1. Release-сборка solution (слот №1)
- Команда: `$ENV dotnet build src/DataCluster.slnx -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11`
- Лог: `/tmp/datacluster-stage11-checks/t10-build-release.log` — `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`, `EXIT=0` (29 s). Слот отпущен сразу после завершения.

### Шаг 1.2. 8 юнит-серий `--no-build` (без слота)

Все команды вида `$ENV dotnet test src/tests/<P>/<P>.csproj -c Release --no-build --nologo`, лог `/tmp/datacluster-stage11-checks/t10-unit-<P>.log`.

| Проект | План §2 | Факт | Failed / Skipped | EXIT | Лог |
|---|---|---|---|---|---|
| `DataCluster.Shared.Core.UnitTests` | 82 | 82 | 0 / 0 | 0 | `t10-unit-DataCluster.Shared.Core.UnitTests.log` |
| `DataCluster.Shared.Docker.UnitTests` | 92 | 92 | 0 / 0 | 0 | `t10-unit-DataCluster.Shared.Docker.UnitTests.log` |
| `DataCluster.Shared.Etcd.UnitTests` | 128 | 128 | 0 / 0 | 0 | `t10-unit-DataCluster.Shared.Etcd.UnitTests.log` |
| `DataCluster.Shared.Metrics.UnitTests` | 28 | 28 | 0 / 0 | 0 | `t10-unit-DataCluster.Shared.Metrics.UnitTests.log` |
| `DataCluster.EtcdNode.UnitTests` | 802 | **812** | 0 / 0 | 0 | `t10-unit-DataCluster.EtcdNode.UnitTests.log` |
| `DataCluster.StartupPanel.UnitTests` | 186 | 186 | 0 / 0 | 0 | `t10-unit-DataCluster.StartupPanel.UnitTests.log` |
| `DataCluster.AdminPanel.UnitTests` | 176 | **214** | 0 / 0 | 0 | `t10-unit-DataCluster.AdminPanel.UnitTests.log` |
| `DataCluster.S3Worker.UnitTests` | 210 | 210 | 0 / 0 | 0 | `t10-unit-DataCluster.S3Worker.UnitTests.log` |
| **Суммарно** | **1704** | **1752** | **0 / 0** | — | — |

Расхождение +48 тестов относительно §2: `EtcdNode.UnitTests` +10, `AdminPanel.UnitTests` +38 — следствие merge базы `ba6812b` (этап 13 и блокирующие фиксы), а не правок этапа 11; счётчик `S3Worker.UnitTests` 210 (128 → 210, +82) в точности совпадает с планом.

### Шаг 1.3. `DataCluster.E2ePrepare` (слот №2)
- Команда: `$ENV dotnet run --project src/tests/DataCluster.E2ePrepare -c Release`
- Лог: `/tmp/datacluster-stage11-checks/t10-e2eprepare.log` — `preparing 4 local images`, 4× REUSE (`etcdnode`, `startup-panel`, `adminpanel`, `s3worker`), `done in 1 s`, `EXIT=0`.
- Проверка образа `datacluster/s3worker:feat-s3worker-stage-11`: `dc.image.inputs=46f76b0af517980e` совпадает с `REBUILD fingerprint=46f76b0af517980e` из Task 9 (`t9-e2eprepare.log`); `docker history` содержит только `COPY artifacts/e2e/s3worker /opt/s3worker/`, без `COPY src/` и без push в registry. Поскольку Task 10 не меняет `src/`, входные отпечатки не изменились и образ корректно переиспользован (`REUSE` вместо `REBUILD`); требование плана «REBUILD с новым `dc.image.inputs`» относится к случаю изменения входов. Слот отпущен сразу после завершения.

### Шаг 1.4. Интеграционные серии (по отдельному слоту на каждую)

#### Серия 1: `DataCluster.AdminPanel.IntegrationTests` (слот №3)
- Команда: `$ENV dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --nologo`
- Лог: `/tmp/datacluster-stage11-checks/t10-integration-DataCluster.AdminPanel.IntegrationTests.log` — `Passed! - Failed: 0, Passed: 24, Skipped: 0, Total: 24, Duration: 12 s`, `EXIT=0`. План §2: 17; факт 24 (+7 от merge базы `ba6812b`).
- 3 snapshot/diff до/после: `t10-admin-before-{ps,vol,net}.txt`, `t10-admin-after-{ps,vol,net}.txt`, `t10-admin-diff-{ps,vol,net}.log`, лог `t10-admin-cleanup.log`: `PS_DIFF_EXIT=0`, `VOL_DIFF_EXIT=0`, `NET_DIFF_EXIT=0` — все три diff пустые.
- Телеметрия: `t10-admin-telemetry.txt` — 12 каталогов `/tmp/datacluster-*`, созданных в интервале серии. Слот отпущен сразу после проверки diff.

#### Серия 2: `DataCluster.EtcdNode.IntegrationTests` (слот №4)
- Команда: `$ENV dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --nologo`
- Лог: `/tmp/datacluster-stage11-checks/t10-integration-DataCluster.EtcdNode.IntegrationTests.log` — `Passed! - Failed: 0, Passed: 136, Skipped: 0, Total: 136, Duration: 10 m 40 s`, `EXIT=0`. План §2: 136, совпадает.
- Мониторинг по `TESTS.md` §1–§2: старт подтверждён в первые 15 с (`t10-etcd-online-analysis.log`), проверки каждые ~2 мин, на 5-й минуте проведён онлайн-разбор логов и docker-активности без остановки теста: признаков зависания нет, контейнеры сценариев регулярно сменяются.
- 3 snapshot/diff до/после: `t10-etcd-before-{ps,vol,net}.txt`, `t10-etcd-after-{ps,vol,net}.txt`, `t10-etcd-diff-{ps,vol,net}.log`, лог `t10-etcd-cleanup.log`; повторные снимки `t10-etcd-after2-{ps,vol,net}.txt`.
  - `PS_DIFF_EXIT=1` (`t10-etcd-diff-ps.log:4` содержит `+b86e9cf09aaa` — transient-контейнер в первом снимке сразу после теста); чистым был только повторный снимок `t10-etcd-after2-ps.txt` против `t10-etcd-before-ps.txt` (`PS_DIFF2_EXIT=0`, контейнер к тому моменту исчез; лог `t10-etcd-diff2-ps.log`). `NET_DIFF_EXIT=0`.
  - `VOL_DIFF_EXIT=1`: появились 4 пустых анонимных тома без меток (`9e92eaf2e5f6…`, `278a8edff752…`, `457a23ceceab…`, `9431519698c0…`), по два в 16:36:43 и 16:38:25 MSK. Проверка `t10-etcd-anon-vol-inspect.log`: содержимое пустое; все `WithVolumeMount`/`--volume` в `DataCluster.EtcdNode.IntegrationTests` используют только именованные тома; в момент появления в `docker ps` фиксировались случайно именованные чужие контейнеры (`xenodochial_bhabha`, `nervous_shirley` и др.). Принадлежность к данному прогону не подтверждена, по правилу own-only тома не удалены и вошли в базу для следующей серии.
- Телеметрия: `t10-etcd-telemetry.txt` — 17 каталогов `/tmp/datacluster-*`, созданных в интервале серии; `t10-etcd-volume-events.log`, `t10-etcd-events-window.log` — трассировка событий томов. Слот отпущен сразу после проверки diff.

#### Серия 3: `DataCluster.S3Worker.IntegrationTests` (слот №5)
- Команда: `$ENV dotnet test src/tests/DataCluster.S3Worker.IntegrationTests/DataCluster.S3Worker.IntegrationTests.csproj -c Release --no-build --nologo`
- Лог: `/tmp/datacluster-stage11-checks/t10-integration-DataCluster.S3Worker.IntegrationTests.log` — `Passed! - Failed: 0, Passed: 28, Skipped: 0, Total: 28, Duration: 3 m 47 s`, `EXIT=0`. План §2: 28, совпадает (20 унаследованных + 8 новых этапа 11).
- Мониторинг по `TESTS.md` §1: старт подтверждён в первые 15 с, проверки каждые ~2 мин, признаков зависания нет.
- 3 snapshot/diff до/после: `t10-s3w-before-{ps,vol,net}.txt`, `t10-s3w-after-{ps,vol,net}.txt`, `t10-s3w-diff-{ps,vol,net}.log`, лог `t10-s3w-cleanup.log`: `PS_DIFF_EXIT=0`, `VOL_DIFF_EXIT=0`, `NET_DIFF_EXIT=0` — все три diff пустые.
- Телеметрия: `t10-s3w-telemetry.txt` — 29 каталогов `/tmp/datacluster-*` (28 сценариев + 2-е окружение в `ScalingGuards`), логи/инспект контейнеров и `fake-state.txt` до удаления. Слот отпущен сразу после проверки diff.

### Шаг 1.5. Статические гейты (без слота)
Лог: `/tmp/datacluster-stage11-checks/t10-static.log`, `EXIT=0`; финальная проверка `/tmp/datacluster-stage11-checks/t10-static-final.log`, `EXIT=0`. Выполнены до интеграционных серий, повторная проверка `git diff --check` и `git status --porcelain` — после записи отчёта.

| Гейт | Команда | Факт |
|---|---|---|
| Скипов нет | `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/` | пусто (`SKIP_GREP_EXIT=1`) |
| P/Invoke нет | `grep -rn 'DllImport\|LibraryImport' src/ --include='*.cs'` | пусто (`PINVOKE_GREP_EXIT=1`) |
| Прямого etcd в S3Worker нет | `grep -rn 'IEtcdGateway\|/v3/kv/\|Shared.Etcd' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App` | пусто (`ETCD_GREP_EXIT=1`) |
| Ссылки канона иерархичны | `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker/` | пусто (`ARCH_GREP_EXIT=1`) |
| ExpectedBranch metadata | `grep -c 'AssemblyMetadata Include="ExpectedBranch"' src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj` | `1` |
| Чистый diff | `git diff --check` | `DIFFCHECK_EXIT=0` |
| Состав изменений | `git status --porcelain` | только файлы этапа 11 из §3.1–§3.2, исправления харнесса/унаследованных тестов Task 9 и документы `docs/superpowers/2026-12-20-datacluster-s3worker/stage-11/`; `STATUS_EXIT=0` |

## Самопроверка плана §2, §6, §7

### Фактические счётчики и расхождения с таблицей §2

| Гейт | План §2 / Task 10 | Факт из логов | Расхождение |
|---|---|---|---|
| `DataCluster.Shared.Core.UnitTests` | 82 | 82 | 0 |
| `DataCluster.Shared.Docker.UnitTests` | 92 | 92 | 0 |
| `DataCluster.Shared.Etcd.UnitTests` | 128 | 128 | 0 |
| `DataCluster.Shared.Metrics.UnitTests` | 28 | 28 | 0 |
| `DataCluster.EtcdNode.UnitTests` | 802 | 812 | +10 |
| `DataCluster.StartupPanel.UnitTests` | 186 | 186 | 0 |
| `DataCluster.AdminPanel.UnitTests` | 176 | 214 | +38 |
| `DataCluster.S3Worker.UnitTests` | 210 | 210 | 0 (+82 к базе 128) |
| **8 юнит-серий, сумма** | **1704** | **1752** | **+48** |
| `DataCluster.AdminPanel.IntegrationTests` | 17 | 24 | +7 |
| `DataCluster.EtcdNode.IntegrationTests` | 136 | 136 | 0 |
| `DataCluster.S3Worker.IntegrationTests` | 28 | 28 | 0 (+8 к базе 20) |
| **3 интеграционные серии, сумма** | **181** | **188** | **+7** |
| **Всего тестов** | **1885** | **1940** | **+55** |

Причина расхождений: ветка `feat-s3worker-stage-11` включает merge `ba6812b` (этап 13 и блокирующие фиксы), тогда как оценки таблицы §2 плана были сделаны на базе `ff5150b`. Дополнительные +10 юнитов `EtcdNode`, +38 юнитов `AdminPanel` и +7 интеграций `AdminPanel` пришли из этой merge-базы, а не из правок этапа 11; счётчики этапа 11 (`S3Worker.UnitTests` 210 = 128 + 82, `S3Worker.IntegrationTests` 28 = 20 + 8, `EtcdNode.IntegrationTests` 136) совпадают с планом в точности. Счётчики зафиксированы из логов без подгонки и подмены.

### Подтверждённые гейты
- Release-сборка всей solution (`0 Warning(s), 0 Error(s)`, `EXIT=0`), 8 юнит-серий строго по очереди (`Failed: 0, Skipped: 0`, все `EXIT=0`), `E2ePrepare` (`EXIT=0`, 4 локальных образа, `dc.image.inputs` актуален, без `COPY src/` и push), 3 интеграционные серии строго по очереди (`Failed: 0, Skipped: 0`, все `EXIT=0`).
- Статические гейты зелёные (`t10-static.log`): скипов нет, P/Invoke нет, прямого etcd в `S3Worker.{Core,App}` нет, ссылки `arch/s3worker/` иерархичны, `AssemblyMetadata Include="ExpectedBranch"` = 1, `git diff --check` чистый, `git status --porcelain` не содержит файлов вне объёма этапа 11.
- Сборка и тесты всегда отдельными командами; тесты только `--no-build`; `-p:ExpectedBranch` не передавался на `dotnet test --no-build`; обход NuGet/Docker через `/tmp` и `-p:NuGetAudit=false` без правок репозитория; бюджеты и таймауты не менялись.
- Тяжёлые прогоны запрошены и отпущены по одному: слот №1 (Release-сборка), №2 (`E2ePrepare`), №3 (`AdminPanel`), №4 (`EtcdNode`), №5 (`S3Worker`).
- Зачистка: `AdminPanel` и `S3Worker` — 3 пустых diff каждая; `EtcdNode` — `NET_DIFF_EXIT=0`, первый `PS` diff `PS_DIFF_EXIT=1` (`+b86e9cf09aaa`, чистым стал лишь повторный снимок `PS_DIFF2_EXIT=0`), `VOL_DIFF_EXIT=1` (4 пустых анонимных тома без меток чужого происхождения, не удалены по правилу own-only); телеметрия всех серий сохранена в `/tmp/datacluster-*`.

### «Не проверено» и оговорки
- Повторного `REBUILD` образа `datacluster/s3worker` в `E2ePrepare` Task 10 не потребовалось: `dc.image.inputs=46f76b0af517980e` не изменился с Task 9 (Task 10 не правит `src/`), поэтому образ корректно переиспользован (`REUSE`). Актуальность publish-артефактов подтверждена `docker history` (`COPY artifacts/e2e/s3worker`) и 28 зелёными интеграциями.
- Принадлежность 4 пустых анонимных томов из серии `EtcdNode` данному прогону не подтверждена; по правилу own-only они не тронуты и вошли в базу для серии `S3Worker`, которая завершилась 3 пустыми diff.
- `git status --porcelain` содержит, помимо файлов §3.1–§3.2 и отчётов `stage-11/`, правки харнесса и трёх унаследованных интеграционных сценариев из Task 9 (`FakeEtcdNodeMtlsServer.cs`, `S3WorkerIntegrationEnvironment.cs`, `S3WorkerLifecycleIntegrationTests.cs`, `S3WorkerSecretsBucketsIntegrationTests.cs`) и уточнения `arch/s3worker/07-api.md` и `plan.md` из Tasks 1–8; все они внутри объёма этапа 11 и не затрагивают «не трогать» §3.3.

### Риски и откат
- Основной риск — внешняя активность в general-purpose Docker (`/some-postgres`, `/some-redis`, анонимные тома), способная исказить 3 diff зачистки; снят GUID-изоляцией, меткой `datacluster.test.run` и own-only удалением, отличия зафиксированы честно.
- Откат в обратном порядке: Task 10 → 9 → 8 → 7 → 6 → 5/4 → 3/2 → 1 (`git checkout -- <файлы из §3.2>`, удалить файлы из §3.1); до коммита в feature-ветке правки обратимы. Task 10 не вносил правок в `src/` и `arch/`.
