# План этапа 2 — тесты и статика (DataCluster: перенос etcdNode из pg)

Дата: 2026-12-17. Ветка/worktree: `feat-datacluster-etcdnode`
(`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-etcdnode`).
Спека: `docs/superpowers/2026-12-17-datacluster-etcdnode/spec.md` (разделы 2, 5, 8).
Основание: этап 1 слит в ветку (коммит `1ce5490`) — каркас `src/`,
7 проектов, Release-сборка зелёная; его план/ревью — `stage-1/`.

## 1. Цель этапа

Перенести из pg (`/Users/demakaev/ZCodeProject/pg`, только чтение) тесты
(юнит-тесты библиотек + EtcdNode) и подготовку docker-статики E2E:

- 4 проекта юнит-тестов библиотек: `Shared.{Core,Docker,Etcd,Metrics}.UnitTests`
  → `src/tests/DataCluster.Shared.*.UnitTests`;
- тесты агента: `EtcdNode.UnitTests` → `DataCluster.EtcdNode.UnitTests`,
  `EtcdNode.IntegrationTests` → `DataCluster.EtcdNode.IntegrationTests`;
- `PgWorker.E2ePrepare` → `DataCluster.E2ePrepare`, урезанный до минимума:
  под lock-файлом publish `DataCluster.EtcdNode.App` (self-contained, RID хоста)
  в `artifacts/e2e/etcdnode` + docker build образа `datacluster/etcdnode:dev`;
  `[PHASE]`-логи; fail-fast;
- docker-артефакты `docker/etcdnode/{Dockerfile,entrypoint.sh,supervisord.conf}`
  (решение лида: входят в этап 2 — без них E2ePrepare не соберёт образ и
  интеграционные тесты не пройдут; этап 3 — `deploy/etcd`, `deploy/tls`,
  документация, приёмочный прогон стенда);
- обновление `src/DataCluster.slnx`, при необходимости
  `src/Directory.Packages.props` и `.gitignore`.

Критерий приёмки: свежий Release build; E2ePrepare собирает образ;
все тестовые проекты (`--no-build`) дают только Passed/Failed без скипов;
после серий — чистота docker от артефактов прогонов.

## 2. Таблица «спека → шаг»

| Спека (раздел) | Требование | Шаг(и) плана |
|---|---|---|
| §2 Именование | `EtcdNode.*`/`Shared.*` → `DataCluster.EtcdNode.*`/`DataCluster.Shared.*`; тест-проекты по таблице; образ `datacluster/etcdnode:dev`; `pgworker/...`-данные → `/datacluster/...`; `PgWorker`→`DataCluster` в текстах | 3.1, 3.2, 3.3, 3.4, 3.5 |
| §2 Текстовые правила | `PGW_DOCKER_TLS_*` в сообщениях `Shared.Docker` → `ETCDNODE_DOCKER_TLS_*` | 3.2 (по факту переноса; в tests затрагивает ожидания сообщений) |
| §3 Структура | `src/tests/DataCluster.{EtcdNode.UnitTests,EtcdNode.IntegrationTests,E2ePrepare,Shared.*.UnitTests}`; solution-папка `/tests/` | 3.1, 3.5 |
| §3 Solution/сборка | `DataCluster.slnx` с `/tests/`; централизованные пакеты | 3.5 |
| §5 Юнит-тесты | перенос как есть; меняются только ns/сборки, образ в ожиданиях, тестовые данные | 3.2 |
| §5 Интеграционные | перенос как есть; GUID-сеть/тома, динамические порты, teardown + ассерт чистоты, образы `datacluster/etcdnode:dev`, registry-образ etcd, telemetry `/tmp/datacluster-etcdn-it-<RunTag>/`, owns3:dev лениво | 3.3 |
| §5 Подготовка статики | `DataCluster.E2ePrepare`: lock `artifacts/e2e/.prepare.lock`, publish self-contained RID хоста → `artifacts/e2e/etcdnode`, docker build, `[PHASE]`, fail-fast; без механизмов pgworker (штампы, NOBUILD, тег-клинап) | 3.4 |
| §5 Гейт статики | при отсутствии образа — fail-fast с командой `dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` | 3.3 |
| §5 Скипов нет | прогон — только Passed/Failed | 4 |
| Лид (доп. к §3/§8) | `docker/etcdnode/*` в этапе 2: пути к бинарю `DataCluster.EtcdNode.App`, образ `datacluster/etcdnode:dev` | 3.6 |
| §8 Этап 2 | прогон всех тестов на свежем Release, зачистка остатков | 4 |

## 3. Шаги реализации

Порядок шагов: 3.1 → 3.2 → 3.3 → 3.4 → 3.6 → 3.5 (solution в конце, чтобы
включить все проекты одним редактированием) → проверки раздела 4.
Копирование — из `/Users/demakaev/ZCodeProject/pg` (только чтение);
в `bin/`, `obj/`, `TestResults/` источников не заходить.

### 3.1. Каркас тестовых проектов (копирование каталогов)

Копировать целиком (без `bin/`, `obj/`):

| Источник (pg) | Приёмник (DataCluster) |
|---|---|
| `src/tests/Shared.Core.UnitTests` | `src/tests/DataCluster.Shared.Core.UnitTests` |
| `src/tests/Shared.Docker.UnitTests` | `src/tests/DataCluster.Shared.Docker.UnitTests` |
| `src/tests/Shared.Etcd.UnitTests` | `src/tests/DataCluster.Shared.Etcd.UnitTests` |
| `src/tests/Shared.Metrics.UnitTests` | `src/tests/DataCluster.Shared.Metrics.UnitTests` |
| `src/tests/EtcdNode.UnitTests` | `src/tests/DataCluster.EtcdNode.UnitTests` |
| `src/tests/EtcdNode.IntegrationTests` | `src/tests/DataCluster.EtcdNode.IntegrationTests` |

Правки `.csproj` приёмников — ссылки на переименованные проекты и глобальные `<Using Include>` (по спеке §4):

- `DataCluster.Shared.Core.UnitTests.csproj` → `..\..\DataCluster.Shared.Core\DataCluster.Shared.Core.csproj`; аналогично Docker/Etcd/Metrics;
- `DataCluster.EtcdNode.UnitTests.csproj` → `..\..\DataCluster.EtcdNode.Core\DataCluster.EtcdNode.Core.csproj`, `..\..\DataCluster.EtcdNode.App\DataCluster.EtcdNode.App.csproj`;
- `DataCluster.EtcdNode.IntegrationTests.csproj` → `DataCluster.Shared.Etcd`, `DataCluster.EtcdNode.Core`, `DataCluster.EtcdNode.App`;
- глобальные `<Using Include>`:
  - `DataCluster.EtcdNode.UnitTests.csproj` (pg `EtcdNode.UnitTests.csproj:28–33`): `Shared.Core` → `DataCluster.Shared.Core`, `Shared.Docker` → `DataCluster.Shared.Docker`, `Shared.Core.Planning` → `DataCluster.Shared.Core.Planning`, `Shared.Core.Writing` → `DataCluster.Shared.Core.Writing`, `Shared.Etcd.Maintenance` → `DataCluster.Shared.Etcd.Maintenance`, `Shared.Etcd.Coordination` → `DataCluster.Shared.Etcd.Coordination`;
  - `DataCluster.EtcdNode.IntegrationTests.csproj` (pg `EtcdNode.IntegrationTests.csproj:31–32`): `Shared.Core` → `DataCluster.Shared.Core`, `Shared.Etcd.Client` → `DataCluster.Shared.Etcd.Client`.

Пакетные ссылки (`Directory.Packages.props`) уже покрывают: `FluentAssertions`,
`Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.NET.Test.Sdk`, `Testcontainers`,
`coverlet.collector`, `xunit.runner.visualstudio`, `xunit.v3`,
`Microsoft.Extensions.{Configuration,DependencyInjection}` — сверить на шаге 3.5,
добавлять только недостающее.

### 3.2. Юнит-тесты: переименования в коде

Во всех 4 проектах юнит-тестов библиотек + `DataCluster.EtcdNode.UnitTests`:

- `using`/неймспейсы: `EtcdNode.*` → `DataCluster.EtcdNode.*`, `Shared.*` → `DataCluster.Shared.*` (в т.ч. `GlobalUsings.cs`, `Fakes`/`TestHost`; имена тестовых классов/коллекций НЕ переименовываются — префикс `DataCluster.` реализуется неймспейсами, см. 3.3);
- образы в ожиданиях: `pgworker/etcdnode:dev` → `datacluster/etcdnode:dev` (файлы: `Shared.Docker.UnitTests/DockerEngineServiceBodyTests.cs`, `Engine/ContainerSpecTests.cs`, `EtcdNode.UnitTests/App/EtcdNodeStartupChecksTests.cs`, `EtcdNodeEnvTests.cs`);
- тестовые ключи `/pgworker/...` → `/datacluster/...`: `PulseKeysTests.cs`, `ChangeMapDiffTests.cs`, `Shared.Etcd.UnitTests/EtcdGatewayTests.cs:92,93,288` и комментарий `:96` с base64 строки `"/pgworker/claims/shop"` (base64 пересчитать синхронно), `Shared.Etcd.UnitTests/Coordination/CoordinationTests.cs:7`;
- упоминания источника переноса в комментариях `PgWorker.UnitTests` (`PlacementPlannerTests.cs:4`, `PortAllocatorTests.cs:4`, `DockerEngineExecTests.cs:11`, `SshTunnelOptionsModelTests.cs:12`) — переписать текст без несуществующей сборки, например «юнит-тестах pg» (не механическое `PgWorker → DataCluster`);
- литералы под блочное переименование `pgworker → datacluster` — ТОЛЬКО указанные выше (образы, тестовые ключи, лейблы `ContainerSpecTests`); остальные текстовые литералы сверяются с кодом этапа 1 и НЕ меняются, в частности:
  - `DockerEngineFactoryTlsTests.cs:47`: ожидание секции конфига — `"EtcdNode:Docker:Tls"` (в pg `"PgWorker:Docker:Tls"`; в DataCluster `Shared.Docker` — `EtcdNode:Docker:Tls`);
  - env-имена `PGW_DOCKER_SSH_*` → `ETCDNODE_DOCKER_SSH_*` в комментариях `SshTunnelOptionsModelTests.cs:11,34` (код этапа 1 использует `ETCDNODE_DOCKER_SSH_*`);
  - `PGW_DOCKER_TLS_*` → `ETCDNODE_DOCKER_TLS_*`: в переносимых юнит-тестах вхождений нет (grep — 0), пункт зафиксирован на случай вхождений при переносе — не применяется к существующим файлам;
  - имена метрик `pgworker_ha_*`/`pgworker_backup_*` и ключ `/pgworker/backups/...` НЕ переименовываются — этап 1 их сохранил (см. `MetricsEndpointTests.cs:78–79`, комментарии `WorkerMetricsInstrumentationTests.cs`); ожидания совпадают с кодом этапа 1;
- ссылки на документы в комментариях по спеке §4:
  - `arch/pgworker/00-etcd-contract.md` → `arch/etcdnode/00-etcd-contract.md`; `arch/pgworker/01-placement.md` → `arch/etcdnode/04-placement.md`; `arch/pgworker/07-api.md` → `arch/etcdnode/07-api.md`; `arch/pgworker/08-operability.md` → `arch/etcdnode/08-operability.md`; `arch/pgworker/processes/<процесс>` → `arch/etcdnode/processes/<процесс>` (например, `PortAllocatorTests.cs:107,116`);
  - все прочие `arch/**` вне скоупа (kafka-clusters, synchronization, s3worker, s3-clusters, metrics, valkey-clusters, backups, testing и т.п.) — ссылка снимается, текст комментария остаётся (например, `DockerEngineFactoryCallTimeoutTests.cs:10`);
- логика и структура тестов не меняются.

### 3.3. Интеграционные тесты: переименования + образы + телеметрия

Проект `DataCluster.EtcdNode.IntegrationTests`, файлы как в pg
(`EtcdNodeEnvironment.cs`, `EtcdNodeLiveLeaderEnvironment.cs`,
`Docker/EtcdMembershipEnvironment.cs`, `Membership/MembershipProcessTests.cs`,
`SharedContourIsolationTests.cs`, `Api/*`, `Etcd/*`, остальные сценарии — как есть):

- неймспейсы/using: `EtcdNode.IntegrationTests` → `DataCluster.EtcdNode.IntegrationTests` (+ вложенные `EtcdNode.IntegrationTests.Docker` и т.п.); все `Shared.*` → `DataCluster.Shared.*`, в том числе `Shared.Core` → `DataCluster.Shared.Core`, `Shared.Etcd.Client` → `DataCluster.Shared.Etcd.Client`, `Shared.Etcd.Maintenance` → `DataCluster.Shared.Etcd.Maintenance` (`SnapshotExporterTests.cs:3`), `Shared.Etcd.Coordination` → `DataCluster.Shared.Etcd.Coordination` (`Membership/MembershipProcessTests.cs:9`), `Shared.Tls` → `DataCluster.Shared.Tls` (`Api/MtlsApiTests.cs:12`), `Shared.Docker` → `DataCluster.Shared.Docker`; `EtcdNode.Core` → `DataCluster.EtcdNode.Core`;
- имена тестовых классов/коллекций НЕ переименовываются (спека §2 «префикс `DataCluster.`» реализуется неймспейсами `DataCluster.EtcdNode.*`: `EtcdMembershipCollection`, `EtcdNodeEnvironment`, `EtcdNodeApiFactory`, `TestPki`, `FakeEtcdGateway` и т.п. остаются как в pg);
- ссылки на документы в комментариях — тот же перемап/снятие, что в 3.2 (`arch/pgworker/...` → `arch/etcdnode/...`, вне-скоуповые ссылки снимаются, текст остаётся); то же правило для строковых литералов-причин ассертов: `SnapshotAgentTests.cs:264,531`, `SnapshotExporterTests.cs:147` (`arch/backups/06-s3-layout.md`) — ссылка снимается, текст сообщения сохраняется;
- образ агента: все `pgworker/etcdnode:dev` → `datacluster/etcdnode:dev` (Builder'ы контуров, env `ETCDNODE_DOCKER__IMAGES__ETCD_NODE`, sentinel-кейс `SharedContourIsolationTests`);
- внешний etcd в `EtcdMembershipEnvironment`: `quay.io/coreos/etcd:v3.5.21` → `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` (оба ContainerBuilder'а, Dockerfile-независимо);
- телеметрия: `/tmp/pgw-etcdn-it-<RunTag>` → `/tmp/datacluster-etcdn-it-<RunTag>`; аналогично `pgw-etcdm-it-`, `pgw-etcdl-it-` → `datacluster-etcdm-it-`, `datacluster-etcdl-it-` (docker-логи до удаления, как в pg);
- сообщение гейта статики: «образ … отсутствует» + рецепт
  `Run: DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` (текст: `datacluster/etcdnode:dev image is missing — static assets are not prepared`);
- owns3: не трогать (`owns3:dev`, лениво) — внешний образ, предусловие;
- teardown/ассерты чистоты, GUID-сети/тома, динамические порты (окно 30100–30999), kill/start-логика — переносятся как есть.

### 3.4. DataCluster.E2ePrepare (урезанный)

Новый проект `src/tests/DataCluster.E2ePrepare/DataCluster.E2ePrepare.csproj`
+ `Program.cs`. Основа — логика publish+docker build из pg
(`src/tests/PgWorker.E2eTests/E2e/E2eEnvironment.cs::PrepareStaticAssetsAsync/EnsureStaticAsync`
и `E2ePrepareLock.cs`), но:

- lock-файл: `artifacts/e2e/.prepare.lock` — файловый лок (FileShare.None,
  поллинг 5 с, бюджет 10 мин, pid/started владельца в открытом файле) —
  переносится как в pg (класс `E2ePrepareLock` внутрь проекта E2ePrepare);
- один publish: `dotnet publish src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj -c Release -r <rid> --self-contained -o artifacts/e2e/etcdnode --nologo`, где `<rid>` = `linux-arm64`/`linux-x64` по архитектуре хоста; env-режим MSBuild без реюза (`/nodeReuse:false`, `UseSharedCompilation=false`, `MSBUILDDISABLENODEREUSE=1`) — как в pg;
- docker build: `docker build -q -f docker/etcdnode/Dockerfile --build-arg ETCDNODE_PUBLISH_DIR=artifacts/e2e/etcdnode -t datacluster/etcdnode:dev <root>`; контекст — корень репозитория (Dockerfile ссылается на `docker/etcdnode/*`);
- логи: `[PHASE]`-строки «publish …», «docker build …» с таймингами; вывод
  процессов — в файлы логов `/tmp/datacluster-e2e-static-process-<suffix>-<step>.log`
  (по образцу pg: `/tmp/pgw-e2e-static-process-<suffix>-<step>.log`);
  fail-fast на первой ошибке с текстом последней фазы;
- НЕ переносится: штамп `.prepared`, NOBUILD-режим, тег-клинап, сборка
  pgworker/node/backup/wal/sdgenerator, `E2eFixture`-зависимости (в тестах гейт
  образа локальный — шаг 3.3);
- ссылок на тестовые проекты у проекта нет (самодостаточный console-executable,
  `GenerateProgramFile` не нужен).

### 3.5. Solution и props

- `src/DataCluster.slnx`: добавить папку `/tests/` с 7 проектами
  (`DataCluster.E2ePrepare`, `DataCluster.EtcdNode.UnitTests`,
  `DataCluster.EtcdNode.IntegrationTests`, `DataCluster.Shared.{Core,Docker,Etcd,Metrics}.UnitTests`);
- `src/Directory.Packages.props`: сверить пакеты из `.csproj` всех 7 проектов;
  при нехватке — добавить (ожидается: всё уже есть);
- `.gitignore`: `artifacts/` уже есть — убедиться, что `artifacts/e2e/…` игнорируется; иных правок не требуется.

### 3.6. docker/etcdnode

Копировать из pg `docker/etcdnode/{Dockerfile,entrypoint.sh,supervisord.conf}`
→ `docker/etcdnode/` в DataCluster, правки:

- `Dockerfile`: `chmod +x /opt/etcdnode/EtcdNode.App` → `/opt/etcdnode/DataCluster.EtcdNode.App`; комментарий «образ pgworker/etcdnode:dev» и рецепт publish-команды — на `DataCluster.EtcdNode.App` / `datacluster/etcdnode:dev`; базовые образы (registry `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`, `…/mcr.microsoft.com/dotnet/runtime:10.0`) и `ARG ETCDNODE_PUBLISH_DIR` — без изменений;
- `supervisord.conf`: `command=/opt/etcdnode/EtcdNode.App` → `/opt/etcdnode/DataCluster.EtcdNode.App`;
- `entrypoint.sh`: без правок, кроме текста комментариев (`EtcdNode`-терминология сохраняется; `pgworker` → `datacluster`, если встречается).

## 4. Проверка (точные команды, порядок)

Все команды — из корня worktree. Порядок: сборка → юнит-серии → E2ePrepare →
интеграция → чистота docker. Промежуточные сборки для ускорения не вводятся —
проверка приёмки этапа идёт на свежем Release целиком.

1. Свежий Release build:
   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
   ```
2. Юнит-тесты (`--no-build`, проект за проектом; каждый — отдельная серия с
   ожиданием финальной строки и зачисткой после):
   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Core.UnitTests -c Release --no-build --nologo
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests -c Release --no-build --nologo
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests -c Release --no-build --nologo
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo
   ```
   Критерий: только Passed/Failed (0 Skipped/0 skipped), каждая серия
   завершена финальной строкой прогона.
3. Подготовка статики (собирает образ `datacluster/etcdnode:dev`):
   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release
   ```
   Критерий: `[PHASE]`-строки publish + docker build, exit 0, образ существует
   (`docker image inspect datacluster/etcdnode:dev`).
4. Интеграционные тесты (`--no-build`; предусловия: docker запущен, образ
   `owns3:dev` локально собран из `../OwnS3/deploy/build-image.sh` — внешний,
   вне этапа):
   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo
   ```
   Критерий: только Passed/Failed, без скипов; финальная строка прогона.
5. Чистота docker после каждой docker-серии (после шага 4 — обязательная
   проверка; после шага 3 контейнеров быть не должно):
   ```
   docker ps -a --format '{{.Names}}' | grep -E 'etcdn|etcdm|etcdl' || true
   docker network ls --format '{{.Name}}' | grep -E 'etcdn-|etcdm-|etcdl-' || true
   docker volume ls --format '{{.Name}}' | grep -E 'etcdn-|etcdm-|etcdl-' || true
   ```
   Критерий: пусто (нет контейнеров/сетей/томов с тегами прогонов).
6. Телеметрия-папки: `/tmp/datacluster-etcdn-it-*`, `/tmp/datacluster-etcdm-it-*`,
   `/tmp/datacluster-etcdl-it-*` — существуют при прогонах, в git не попадают
   (вне репозитория), удалять не требуется (следующий прогон создаёт свои по RunTag).

Отчёт по каждой серии: лог команды пишется в файл (`cmd > файл 2>&1`),
читается из файла; при падении — анализ лога, правка, повторный прогон
падавшей серии только после формулировки причин (правило бюджета/повтора).

## 4.1. Правило после серий

После каждого запуска docker-серии — дождаться финальной строки прогона и
проверить чистоту (п. 5). Запуск следующей серии поверх незачищенной — запрещён.

## 5. Риски

| Риск | Суть | Митигация |
|---|---|---|
| RID publish | self-contained publish требует корректного RID хоста (arm64/x64) | RID определяется по `RuntimeInformation.ProcessArchitecture`, как в pg; проверить в `[PHASE]`-строке |
| docker build context | Dockerfile копирует `docker/etcdnode/*` и publish-каталог — контекст должен быть корнем репозитория, а не каталогом publish | build-команда в E2ePrepare использует корень как context; проверить, что `docker/etcdnode/entrypoint.sh` имеет exec-бит после копирования |
| lock | параллельные запуски E2ePrepare в одном worktree ломают publish-каталог | файловый лок `artifacts/e2e/.prepare.lock` (FileShare.None, поллинг 5 с, бюджет 10 мин) — как в pg |
| owns3:dev | интеграционные кейсы слепков требуют внешний образ `owns3:dev` (вне скоупа этапа) | предусловие: собран заранее из `../OwnS3`; в плане не собирается; при отсутствии — соответствующие кейсы падают, это не дефект этапа, а известное предусловие |
| порты | интеграции используют динамические порты (окно 30100–30999, рандомные host-порты Testcontainers) | код переноса сохраняет логику окна и `assignRandomHostPort`; никаких литералов в assertions |
| Testcontainers etcd | в pg интеграционные member-тесты тянут `quay.io/coreos/etcd:v3.5.21` напрямую | в DataCluster — только `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` (оба места в `EtcdMembershipEnvironment`) |
| TreatWarningsAsErrors | любой warning в новых проектах ломает Release build | переносить исходники без изменений, кроме ns/имён; сборка на пункте 1 раздела 4 это покажет |
| конфликт сборки с локами MSBuild | publish из E2ePrepare параллельно с build-серверами | `/nodeReuse:false` + `MSBUILDDISABLENODEREUSE=1` (как в pg) |

## 6. Критерии готовности

- все 7 тестовых проектов + E2ePrepare в `src/DataCluster.slnx`;
- `docker/etcdnode/{Dockerfile,entrypoint.sh,supervisord.conf}` в репозитории;
- свежий Release build зелёный;
- E2ePrepare: `[PHASE]`-лог, lock-файл, publish в `artifacts/e2e/etcdnode`,
  образ `datacluster/etcdnode:dev` собран;
- юнит-проекты: только Passed/Failed, без скипов;
- интеграционный проект: только Passed/Failed, без скипов;
- после серий docker чист (контейнеры/сети/тома тегов прогонов отсутствуют);
- план/ревью — в `stage-2/` (этот файл + `review.md` после ревью).

## 7. Что не проверяется этапом 2

- deploy-контур (seed, `deploy/etcd`, `deploy/tls/gen.sh`, контурная сеть,
  mTLS-проверки стенда) — этап 3;
- документация (`arch/etcdnode/**`, `arch/README.md`, `README.md`, `AGENTS.md`) — этап 3;
- внешний образ `owns3:dev` — не собирается и не проверяется этапом
  (предусловие, собирается `../OwnS3`);
- содержимое `arch/` (правки канона) — не входят в этап; тесты переносятся
  как есть, с заменой только имён/путей/образов;
- поведение агента/библиотек — не меняется и не пере-проектируется: перенос
  «как есть» с правками именования (спека §4 — инвариант).
