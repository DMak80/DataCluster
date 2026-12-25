# Этап 13, часть 2 — живые тесты бутстрапа seed и контура AdminPanel ↔ EtcdNode

Ветка задачи: `feat-etcd-gateway`, worktree
`.worktrees/feat-etcd-gateway`. **База части 2 — HEAD `dec16ca`** (приняты
часть 1 — [`plan-1.md`](plan-1.md), задачи 0, 5, 6, и этап 14 — новый
контракт имён `etcd-node-<i>-<n>`, [`../stage-14/plan.md`](../stage-14/plan.md)).
Исходная база дифф-гейтов этапа 13 — **`4c3bdb6`**; база задачи-гейта части 2 —
`dec16ca`; границы пересчитаны в §1.2.4 и §5.5. Спека:
[`../spec.md`](../spec.md) (на `dec16ca` == `1a437ec`). Черновик:
[`../draft.md`](../draft.md). Часть 1 — фундамент (телеметрия, канон и код
Q1-a); часть 3 — [`plan-3.md`](plan-3.md) (живой stop+замена, финальные
гейты, приёмка панели, отчёт). Отчёты исполнителей части 2:
`stage-13/task-1-report.md`, `stage-13/task-3-report.md`; сводка приведения
плана к базе `dec16ca` — [`part2-plan-revision.md`](part2-plan-revision.md).
Коммиты делает лид после ревью задачи; исполнители коммиты не делают.
**Статус: план на ревью** (приведён к `dec16ca`, ожидает
`stage-13/review-2.md`).

## Состав задач части 2

Порядок: **1 ∥ 3** (на базе `dec16ca`). Задачи 1 и 3 независимы и
могут исполняться параллельно двумя субагентами: файлы не пересекаются
(задача 1 — только новые файлы `EtcdNode.IntegrationTests/Bootstrap/…`,
задача 3 — только новые файлы `AdminPanel.IntegrationTests/…`). Тяжёлые
прогоны (сборка, live-тесты, `E2ePrepare`) выполняются строго по очереди:
одновременно идёт не более одной сборки/тестовой серии, а параллельно можно
вести только правки/ревью. Задача 2 (`StopRepairLiveTests`) в часть 2 не
входит — она в части 3 после обеих.

| Задача | Что делает | Файлы (состав) | Зависит от |
|---|---|---|---|
| 1 | живой бутстрап пароля seed по временному CA | A `Bootstrap/BootstrapSeedEnvironment.cs`, A `Bootstrap/BootstrapPasswordLiveTests.cs` | принятая часть 1; файлы не пересекаются с 3 |
| 3 | живой контур in-process AdminPanel ↔ настоящий EtcdNode | A `LiveEtcdNodeFixture.cs`, A `LiveEtcdNodeIntegrationTests.cs` | принятая часть 1; файлы не пересекаются с 1 |

Контракт Q1-a «Полная замена члена» части 1 (задачи 5/6), контракт имён
`etcd-node-<i>-<n>` и реестр `/etcd/nodes/used/<name>` этапа 14, а также
классификация transient promote (`not-in-sync` / фактический текст etcd 3.5.21
`in sync with leader`, `part-1-gate-fix-report.md:29–31,81–82`) уже приняты и
настоящими задачами не меняются; канон/код в части 2 не правятся.

## 1. Цель и границы части 2

### 1.1. Цель

Закрыть два оставшихся интеграционных пробела покрытий §6.2 спеки живыми
тестами, не дублируя уже покрытое этапами 3–12:

1. **Задача 1 — живой бутстрап пароля seed по временному CA.** Seed с
   `ETCDNODE_BOOTSTRAP_CA_PEM` и `ETCDNODE_API_TLS_CLIENT_CA_KEY=ApiCaKeyPem`
   принимает `POST /api/etcd/password` от клиента CN `seed` по временному CA
   (200), включает auth, создаёт `root`, пишет ключи конфигурации (в т.ч.
   `/settings/etcdnode/installationId`, `/workers/api_tls/etcdnode` с
   `client_ca_key_pem = ApiCaKeyPem`), переключает доверие API на CA контура;
   после переключения временный CA/CN `seed` отклоняется, CN `etcdnode` по CA
   контура принимается; секретов в логах нет.
2. **Задача 3 — живой контур AdminPanel ↔ настоящий EtcdNode.** In-process
    панель с реальным контейнером `datacluster/etcdnode:dev` получает входные
    точки из env, discovery по живому агенту заполняет `IDiscoveryStore`,
    данные `/api/overview`, `/api/etcd`, `/api/workers` приходят через
    `/api/admin-panel/*` реального агента, redaction реального ответа `keys`
    не отдаёт `key_pem`/`client_ca_key_pem` серверного серта, при остановке
    агента discovery-опрос неуспешен, последний список сохранён. Харнесс в
    роли seed (спека §6.1) пишет канонические ключи под контракт
    `etcd-node-<i>-<n>`: `/settings/etcdnode/installationId`,
    `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>` со значением
    `<n>`; остановленный/неактивный managed-контейнер ключи не защищает,
    защита — только активными контейнерами/свежим member list.

### 1.2. Критерий готовности части 2

1. **Задача 1:** `BootstrapPasswordLiveTests` — 1 passed / 0 failed / 0
   skipped, `EXIT=0`; созданы только два новых файла Bootstrap; все
   assertions задачи 1 зелёные; артефакты
   `/tmp/datacluster-etcdb-it-<RunTag>` сняты до удаления с
   `reason.txt=success` и санитизированным inspect (только несекретные поля),
   без `TestPassword` и `PRIVATE KEY`; контейнер/тома/сеть прогона удалены.
2. **Задача 3:** `LiveEtcdNodeIntegrationTests` — 1 passed / 0 failed / 0
   skipped, `EXIT=0`; созданы только два новых файла AdminPanel.IntegrationTests;
   артефакты нового каталога `/tmp/datacluster-adminpanel-it-dcadm-*`
   (`reason.txt=success`, логи обоих потоков, санитизированный inspect) сняты
   до удаления; контейнер, именованные тома `…-node-data`/`…-node-snapshots`
   и сеть прогона удалены, чужие не тронуты.
3. **Гейты части 2** (после обеих задач, на свежем Release и свежих образах
    на `dec16ca`): Release-сборка `src/DataCluster.slnx` — 0/0;
    семь юнит-серий `--no-build` — **128/549/70/89/28/160/154 = 1178**,
    0 failed/0 skipped; `DataCluster.E2ePrepare` — три образа
    (`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`,
    `datacluster/adminpanel:dev`), `[PHASE]`/тайминги, `EXIT=0`; интеграционные
    серии `--no-build` — **AdminPanel.IntegrationTests 12/0/0** (11/0/0 база
    на `dec16ca` + 1 тест задачи 3) и **EtcdNode.IntegrationTests 95/0/0**
    (94/0/0 база на `dec16ca` + 1 тест задачи 1); после каждой —
    телеметрия/зачистка; логи в `/tmp/datacluster-stage13-checks/`
    (`task1-*`, `task3-*`, `part2-gate-*`).
4. **Границы диффа части 2:** в гейт-скоупе
    `arch/ src/ frontend/ deploy/ docker/` (docs исключены, как в части 1)
    `git diff --name-status 4c3bdb6..dec16ca` — **126 путей (123 M + 3 A)**:
    все коммиты этапа 13 части 1 и этапа 14; 3 A на базе:
    `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeName.cs`,
    `src/tests/DataCluster.EtcdNode.UnitTests/Core/EtcdNodeNameTests.cs`,
    `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/VolumeInspectTests.cs`.
    Задача-гейт части 2 (исполнители не коммитят и не индексируют файлы,
    поэтому новые файлы видны в `git status --porcelain`, а не в `git diff`):
    `git diff --name-status dec16ca -- arch/ src/ frontend/ deploy/ docker/`
    — пусто (0 отслеживаемых M/A), и `git status --porcelain
    --untracked-files=all -- arch/ src/ frontend/ deploy/ docker/`
    (без чужого `src/.idea/`) — **ровно 4 строки `??`**:
    `A src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapSeedEnvironment.cs`,
    `A src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapPasswordLiveTests.cs`,
    `A src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeFixture.cs`,
    `A src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeIntegrationTests.cs`.
    Итого к `4c3bdb6` после индексации/коммита задач 1/3 — **130 путей
    (123 M + 7 A)** в гейт-скоупе.
    Остальные файлы, включая `EtcdNodeLiveLeaderEnvironment.cs` (будет изменён
    в части 3), production/канон, `.csproj`, бюджеты, не меняются.
5. Отчёты `task-1-report.md`, `task-3-report.md` содержат команды,
   ожидаемые/фактические счётчики, `EXIT`, пути логов, телеметрию/зачистку,
   отклонения/обходы/непроверенное. Исполнители коммиты не делают; правки
   тестов/фикстур/бюджетов вне двух новых файлов запрещены.

### 1.3. Что не делается в части 2

- Не правятся канон `arch/**`, production-код, часть 1 (`EtcdMembershipEnvironment`,
   unit-тесты, `MembershipProcessTests`), ничего из этапа 14 (`EtcdNodeName`,
   `SettingsKeys.InstallationId`, `ApiTlsProcess`, `MembershipProcess.IsTransientMemberError`
   и адаптированные тесты), `.csproj`, `Directory.Packages.props`,
   `Directory.Build.props`, `spec.md`, `draft.md`, `stage-13/review*.md` и
   планы/ревью других этапов.
- Не добавляются новые harness-проекты, NuGet-пакеты, ключи etcd, численные
  бюджеты/таймауты/циклы, P/Invoke, тестовые проекты; используются
  существующие бюджеты/паттерны и `TestPki`, `EtcdGateway`,
  `EtcdCredentialStore`, `EtcdHttpException.IsAuthError`, `PasswordHasher`,
  `DiscoveryPoller`, `IDiscoveryStore`, `WebApplicationFactory<Program>`.
- Не дублируются уже покрытые тесты: секции/CN/401/403/404, формат отсвета
  discovery, серверные `keys`/`cluster/*`, config-маршруты, fake-панель
  (`DiscoveryIntegrationTests`, `AdminPanelApiIntegrationTests`,
  `EtcdSnapshotIntegrationTests`, `WorkerApiIntegrationTests`,
  `CertChecksIntegrationTests`) остаются регрессией. Задача 1 не поднимает
  managed-контур (`ETCDNODE_NODES=0`): раздача пароля managed уже покрыта
  живыми фикстурами и приёмкой (`managed-nodes 3/3`). Задача 3 использует
  in-process панель + реальный контейнер EtcdNode; реальный контейнер
  AdminPanel проверяется приёмочным прогоном задачи 4 части 3.
- Вне объёма, как в спеке §1.3 и планах этапов 4–12: roadmap `t04`–`t06`,
  `/api/s3worker/*`, `/api/pg/*`, восстановление из бэкапа, браузерный
  UI-драйвер, `tcp://`/`ssh://` Docker, удалённый Docker-хост, поведение
  `host.docker.internal` на Linux.

## 2. Общие правила живых фикстур части 2

- **Изоляция и зачистка (TESTS.md §3–§4):** у каждого теста своё окружение с
  GUID в именах сети/контейнера/томов/артефактов; `.WithCleanUp(false)` —
  Testcontainers не удаляет контейнер при падении; при успехе фикстура сама
  удаляет только свои контейнер/тома/сеть и проверяет отсутствие; при
  падении `MarkFailed()`/`_failed` сохраняет контейнер, его тома и сеть,
  сняв до этого полную телеметрию; после разбора — own-only зачистка по
  `README-cleanup.txt`, чужие объекты не трогать. Повтор упавшего прогона —
  только после анализа логов и согласия лида (TESTS.md §5).
- **Динамические порты:** никаких литеральных host-портов/диапазонов; только
  фактические порты, выделенные Testcontainers/`TcpListener(loopback, 0)` на
  рантайме; assertions на фактические значения. Время ожидания — только
  существующие бюджеты/поллинг без фиксированных `Thread.Sleep` и новых
  чисел; `Task.Delay(1000/250)` внутри поллинга допустим как существующий
  паттерн. Тяжёлые прогоны — по очереди, после каждого — зачистка.
- **Телеметрия:** логи `docker logs` читают ОБА потока (stdout+stderr);
  сохраняются до удаления. `docker inspect` — только через `--format` с
  несекретными полями `State`/`State.Status`/`Ports`/`NetworkSettings.Ports`/
   `HostConfig.RestartPolicy`/`Mounts`/`Name`/`Id` (проверка наличия образа
   `docker image inspect --format '{{.Id}}' datacluster/etcdnode:dev` допустима,
   вывод не сохраняется); полный `docker inspect`
  (в `Config.Env` которого лежат PEM-ключи `ETCDNODE_API_TLS_KEY`,
  `ETCDNODE_API_TLS_CLIENT_KEY`, `ETCDNODE_API_TLS_CLIENT_CA_KEY`,
  `ETCDNODE_ADMINPANEL__TLS__KEY`) не сохранять и в файл не печатать; env-факты
  — только имена/булевы флаги без значений. В артефактах нет паролей/PEM;
  проверка grep по сохранённым артефактам — пусто.
- **Секреты:** тестовые пароли — константы только в фикстурах/тестах
  (`TestPassword`, `EtcdTestPassword`, `PanelPassword`), не логируются и не
  печатаются в отчёт; в отчёте — только имена символов. Новый код не пишет
  `LogInformation/LogWarning/LogError` с секретами; `docker exec … etcdctl`
   с паролем в аргументах не используется: доступ к etcd — только через
  `EtcdGateway`/`EtcdCredentialStore`.
- **Инфраструктура:** перед зелёными прогонами образ
   `datacluster/etcdnode:dev` должен быть свежим на `dec16ca` — выполнить
   `DataCluster.E2ePrepare` (сборка образов идёт на хосте, в контейнер
   копируются только артефакты; внешние образы — из локального registry;
   локально собранные образы в registry не класть). Если песочница запрещает
   запись в `~/.nuget/packages`, допустимый `/tmp`-обход из `AGENTS.md`:
   добавить к env-префиксу `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages
   NUGET_AUDIT=false` (как в `stage-14/task-7-report.md:44`), не меняя файлы
   репозитория и версии пакетов; факт/команда — в отчёт. Побочный эффект
   `E2ePrepare` — изменённый `src/DataCluster.AdminPanel.Api/wwwroot/index.html`
   — откатить к HEAD (`git restore -- src/DataCluster.AdminPanel.Api/wwwroot/index.html`)
   до дифф-гейта; ignored `wwwroot/assets/` не коммитить.

## 3. Задача 1 — живой бутстрап пароля seed по временному CA

**Цель:** живой тест seed-контура: seed с `ETCDNODE_BOOTSTRAP_CA_PEM`
принимает пароль от CN `seed` по временному CA, включает auth, создаёт
`root`, пишет ключи конфигурации, переключает доверие API на CA контура;
после переключения временный CA отклоняется, CN `etcdnode` по CA контура
принимается; секретов в логах нет.

**Файлы (единственные создаваемые):**
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapSeedEnvironment.cs`
  (namespace `DataCluster.EtcdNode.IntegrationTests.Bootstrap`, collection
  fixture `BootstrapSeedCollection` + `BootstrapSeedEnvironment : IAsyncLifetime`);
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapPasswordLiveTests.cs`
  (1 `[Fact]`, коллекция `BootstrapSeedCollection.Name`).
**Не менять:** существующие фикстуры/тесты, production, `.csproj`, канон,
бюджеты. Переиспользовать `DataCluster.EtcdNode.IntegrationTests.Api.TestPki`
(`GenerateCa`/`IssueCertificate`, `TestPki.cs:10,23–49`; `TestPki` сам добавляет
в SAN CN и `localhost`), `EtcdGateway` (`EtcdGateway.cs:87`),
`EtcdCredentialStore` (`EtcdCredentialStore.cs:7`),
`EtcdHttpException.IsAuthError` (`EtcdGateway.cs:28–33`), `Result` из
`DataCluster.Shared.Core`, `DataCluster.Shared.Tls.{TlsChain,TlsMaterial}`.

### 3.1. Контракт и точные шаги `BootstrapSeedEnvironment`

Коллекция `BootstrapSeedCollection`: `[CollectionDefinition(Name,
DisableParallelization = true)]`, имя `"etcdnode-bootstrap-seed-env"`.

- **Идентификаторы:** `RunTag = Guid.NewGuid().ToString("N")[..8]`;
  `NetworkName = $"etcdb-{RunTag}-net"`; `ContainerName =
  $"etcdb-{RunTag}-seed"`; тома `$"{NetworkName}-seed-data"` и
  `$"{NetworkName}-seed-snapshots"`; каталог артефактов
  `/tmp/datacluster-etcdb-it-{RunTag}`. Все имена уникальны (GUID).
- **Пароль и хэш панели:** `public const string TestPassword = "it-bootstrap-pw-7c4d21";`
   и `public const string PanelPassword = "adminpw";` — только в фикстуре/тесте,
   не логируются и не печатаются в отчёт. Канонический хэш для ключа
   `/settings/adminpanel/auth/passwordHash` (`arch/etcdnode/00-etcd-contract.md` §7)
   вычисляется в фикстуре без новой зависимости:
   `PanelPasswordHash = "$sha256$" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PanelPassword + NetworkName))).ToLowerInvariant();`
   (панель в задаче 1 не запускается; ключ нужен только для проверки
   bootstrap-записи).
- **Сертификаты (в `InitializeAsync`, `Api.TestPki`):**
   `ApiCaPem/ApiCaKeyPem = TestPki.GenerateCa("etcdnode-bootstrap-it")` — CA
   контура; `ServerCertPem/ServerKeyPem = TestPki.IssueCertificate(ApiCaPem,
   ApiCaKeyPem, "etcd-seed", "etcdnode", "host.docker.internal")` — канонический
    core SAN (`ApiTlsProcess.CanonicalDns`, `ApiTlsProcess.cs:305–316`: `etcdnode`,
    `etcd-seed`, `localhost`, `host.docker.internal`; статических `etcd-node-1..7`
    и любых `k`-имён нет). `Api.TestPki.IssueCertificate` добавляет только
    DNS-SAN, без EKU `serverAuth` и IP-SAN `127.0.0.1` (`TestPki.cs:27–44`),
    поэтому после включения auth лидер перевыпустит серверный серт через
    `ApiTlsProcess.TickAsync` (`ApiTlsValidator.cs:11–21`, `ApiTlsProcess.cs:140–184`);
   `EtcdNodeClientCertPem/EtcdNodeClientKeyPem = IssueCertificate(ApiCaPem,
   ApiCaKeyPem, "etcdnode")` — внутренний клиент CN `etcdnode` по CA контура;
   `BootstrapCaPem/BootstrapCaKeyPem = TestPki.GenerateCa("bootstrap-ca-it")`
   — временный CA; `BootstrapClientCertPem/BootstrapClientKeyPem =
   IssueCertificate(BootstrapCaPem, BootstrapCaKeyPem, "seed")` — клиент
   панели CN `seed` по временному CA; `PanelCertPem/PanelKeyPem =
   IssueCertificate(ApiCaPem, ApiCaKeyPem, "adminpanel")` — серт/ключ панели
   для записи `/settings/adminpanel/**` (панель не запускается; в харнесс-посев
   достаточно валидного PEM-значения).
- **Сеть и контейнер:** `NetworkBuilder().WithName(NetworkName).Build()` до
  контейнера; `ContainerBuilder("datacluster/etcdnode:dev")
  .WithName(ContainerName).WithCleanUp(false).WithNetwork(_network)
  .WithNetworkAliases("etcd-seed").WithPortBinding(2379,
  assignRandomHostPort: true).WithPortBinding(8080, assignRandomHostPort:
  true).WithVolumeMount($"{NetworkName}-seed-data", "/etcd-data")
  .WithVolumeMount($"{NetworkName}-seed-snapshots", "/snapshots")`.
  Docker-sock НЕ монтируется (`unix:///run/etcdnode-no-docker.sock`,
  `ETCDNODE_NODES=0`).
- **Env контейнера (полный список):** `ETCD_ARGS` =
  `--name=etcd-seed --data-dir=/etcd-data --listen-client-urls=http://0.0.0.0:2379
  --advertise-client-urls=http://etcd-seed:2379 --listen-peer-urls=http://0.0.0.0:2380
  --initial-advertise-peer-urls=http://etcd-seed:2380
  --initial-cluster=etcd-seed=http://etcd-seed:2380
  --initial-cluster-state=new`; `ETCDNODE_ROLE=seed`,
  `ETCDNODE_NODE_NAME=etcd-seed`, `ETCDNODE_API_ADVERTISE_URL=https://etcd-seed:8080`,
  `ETCDNODE_NODES=0`; `ETCDNODE_THRESHOLDS__NODE_BOOT_SEC=60`,
  `ETCDNODE_THRESHOLDS__NODE_DEAD_SEC=300`,
  `ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC=15`;
  `ETCDNODE_LOOPS__SCAN_INTERVAL_SEC=1`, `ETCDNODE_LOOPS__KEEPALIVE_SEC=2`,
  `ETCDNODE_LOOPS__WATCHDOG__ENABLED=true`,
  `ETCDNODE_LOOPS__WATCHDOG__MULTIPLIER=2`,
  `ETCDNODE_LOOPS__WATCHDOG__CHECK_INTERVAL_SEC=15`;
  `ETCDNODE_SNAPSHOTS__INTERVAL_MIN=360`,
  `ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC=1`,
  `ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC=5`,
  `ETCDNODE_SNAPSHOTS__TIMEOUT_SEC=10`,
  `ETCDNODE_SNAPSHOTS__RETENTION_FILES=3`,
  `ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS=3`,
  `ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN=60`;
  `ETCDNODE_DOCKER__MODE=Plain`, `ETCDNODE_DOCKER__HOSTS__0__NAME=local`,
  `ETCDNODE_DOCKER__HOSTS__0__ENDPOINT=unix:///run/etcdnode-no-docker.sock`,
  `ETCDNODE_DOCKER__NETWORK={NetworkName}`,
  `ETCDNODE_DOCKER__IMAGES__ETCD_NODE=datacluster/etcdnode:dev`;
  `ETCDNODE_API_TLS_CERT=ServerCertPem`, `ETCDNODE_API_TLS_KEY=ServerKeyPem`,
  `ETCDNODE_API_TLS_CLIENT_CA=ApiCaPem`,
  `ETCDNODE_API_TLS_CLIENT_CERT=EtcdNodeClientCertPem`,
  `ETCDNODE_API_TLS_CLIENT_KEY=EtcdNodeClientKeyPem`,
    `ETCDNODE_API_TLS_CLIENT_CA_KEY=ApiCaKeyPem` (обязателен:
    `Options.BuildApiCertJson`, `Options.cs:638–648`, пишет
    `client_ca_key_pem` в `/workers/api_tls/etcdnode` на bootstrap; без него
    `ApiTlsProcess.EnsureServerCertCoversAsync`/`TickAsync`,
    `ApiTlsProcess.cs:40–46,89–92`, отказывается перевыпускать серверный серт
    и выпускать клиентские, не теряя CA-материал),
   `ETCDNODE_BOOTSTRAP_CA_PEM=BootstrapCaPem`;
   `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH=PanelPasswordHash`,
  `ETCDNODE_ADMINPANEL__TLS__CERT=PanelCertPem`,
  `ETCDNODE_ADMINPANEL__TLS__KEY=PanelKeyPem`.
- **Готовность:** старт контейнера; фактические динамические порты
   (`GetMappedPublicPort(2379/8080)`); `EtcdEndpoint =
   $"http://127.0.0.1:{etcdPort}"`; `ApiEndpoint =
   $"https://localhost:{apiPort}"`; ждать etcd готовности POST
   `/v3/maintenance/status` (30 попыток × (3-с таймаут + 1 с), как
   `EtcdMembershipEnvironment.WaitReadyAsync`, `EtcdMembershipEnvironment.cs:349–373`);
    проверить наличие образа `datacluster/etcdnode:dev` fail-fast командой
    `docker image inspect --format '{{.Id}}' datacluster/etcdnode:dev` (паттерн
    `EnsureEtcdNodeImageAsync`, `EtcdMembershipEnvironment.cs:187–201`; вывод не
    сохраняется, секретов не содержит).
  Auth НЕ включается харнессом — его включает seed после
  `POST /api/etcd/password`.
- **Клиенты:** `CreateApiClientWithCert(certPem, keyPem)` — `HttpClient` с
   `SocketsHttpHandler`, `SslOptions.RemoteCertificateValidationCallback`
   проверяет сервер цепочкой по `ApiCaPem` (`TlsChain.ValidateChain`/
   `TlsMaterial.LoadPem`, как `EtcdNodeLiveLeaderEnvironment.CreateApiClientWithCert`,
   `EtcdNodeLiveLeaderEnvironment.cs:181–201`), клиентский серт/ключ из пары
   через `X509Certificate2.CreateFromPem` + `X509CertificateLoader.LoadPkcs12`;
   `CreateBootstrapApiClient()` — пара CN `seed` по временному CA;
   `CreateContourApiClient()` — CN `etcdnode` по CA контура;
   `BaseAddress = ApiEndpoint`. До и после переключения серверный серт подписан
   `ApiCaPem`; меняется только доверяемый клиентский CA на грани API
   (`TlsEndpoints.cs:66–70` → `ApiTrustSlot.SwapToContourCa`). `Gateway` —
   `EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(10) }, credentials)`
   с `EtcdCredentialStore.Set("root", TestPassword)`; анонимные проверки —
   `new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(3) })`.
- **Телеметрия/teardown:** `DockerLogsAsync` фикстуры читает оба потока
  (как задача 0 части 1). `DisposeAsync`: при `_failed` снять в
  `/tmp/datacluster-etcdb-it-{RunTag}` `seed.log` (оба потока), `docker ps -a`,
  `docker network ls`, `docker volume ls`, inspect только несекретных полей
  (`State`/`NetworkSettings.Ports`/`HostConfig.RestartPolicy`/`Mounts`/`Name`
  через `--format`), `reason.txt=failed`, `README-cleanup.txt`; контейнер,
  его тома и сеть НЕ удалять (Testcontainers `.WithCleanUp(false)`); иначе —
  те же артефакты с `reason.txt=success`, удалить контейнер, own-only
  `docker volume rm` его тома, сеть, проверить отсутствие. `environment.txt`
  (если пишется) — только имена/флаги без PEM/паролей. `MarkFailed()`
  вызывается в `catch` теста.

### 3.2. Тест `BootstrapPasswordLiveTests` (1 `[Fact]`)

`Bootstrap_AcceptsPasswordViaTempCa_EnablesAuth_SwitchesTrust_AndWritesKeys`:

   В начале теста объявить `var ct = TestContext.Current.CancellationToken;`
   и передавать `ct` во все вызовы `EtcdGateway` (`IEtcdGateway.cs:11–14,82–94`).
1. До пароля анонимный `EtcdGateway.RangeAsync(env.EtcdEndpoint, "/etcd/", ct)`
   успешен (`IsSuccess == true`) — auth выключен на свежем seed.
2. `using var bootstrap = env.CreateBootstrapApiClient();` POST
    `/api/etcd/password` с JSON `{"password":"<TestPassword>"}` (как
    `PasswordEndpointTests.Body`, `EtcdGateway.cs:11` /
    `PasswordHandler.cs:47–109`), повторы при `HttpRequestException`/
    `TaskCanceledException`/`401`/`403`/`503` до 30 попыток × 1 с; ожидается 200
    (`response.StatusCode.Should().Be(HttpStatusCode.OK)`), ответ не содержит
    пароль.
3. Дождаться включения auth (конец `BOOTSTRAP_AUTH`): поллинг анонимного
   `RangeAsync(env.EtcdEndpoint, "/etcd/config", ct)` до `IsSuccess == false`
   и `Error is EtcdHttpException { IsAuthError: true }` (≤30 с, шаг 1 с).
4. Дождаться завершения `BOOTSTRAP_WRITE` (`EtcdAuthProcess.cs:446–468`;
   auth уже включён на шаге 3, а bootstrap-ключи пишутся следующим переходом):
   поллинг credentialed `env.Gateway.GetAsync(env.EtcdEndpoint, "/etcd/config", ct)`
   и `env.Gateway.GetAsync(env.EtcdEndpoint, "/settings/etcdnode/installationId", ct)`
   до `IsSuccess == true` и непустых значений (≤30 с, шаг 1 с, существующий
   бюджет, без новых чисел); только после этого — assertions шага 5.
5. Credentialed assertions (`env.Gateway.GetAsync(env.EtcdEndpoint, <key>, ct)`):
   `/etcd/config` содержит `"nodes":0`; `/settings/mode` — `"docker"`;
   `/settings/etcdnode/installationId` — 4 строчных hex (16-битный installation
   ID, сгенерированный seed из 2 байт CSPRNG, `Options.cs:574–577`,
   `arch/etcdnode/00-etcd-contract.md` §5);
   `/settings/adminpanel/auth/passwordHash` — `env.PanelPasswordHash`
   (канонический `$sha256$…`); `/settings/docker/network` — `env.NetworkName`;
   `/workers/api_tls/etcdnode` — поллинг credentialed
   `env.Gateway.GetAsync(env.EtcdEndpoint, "/workers/api_tls/etcdnode", ct)`
   (≤30 с, шаг 1 с) до `"updated_by":"etcdnode"`: после открытия
   `EtcdAuthGate` (`Program.cs:436`) `ReconcileLoop` (`ReconcileLoop.cs:41–47,87–102,165`)
   берёт лидер-клейм и на первом же тике `ApiTlsProcess.TickAsync` перевыпускает
   серверный серт (`ApiTlsProcess.cs:23–71,140–184`, `ApiTlsProcess.cs:171–178`),
   потому что серт из `Api.TestPki.IssueCertificate` не проходит
   `ApiTlsValidator.IsServer` (нет EKU `serverAuth` и IP-SAN `127.0.0.1`,
   `ApiTlsValidator.cs:11–21`). При перевыпуске `client_ca_pem` и
   `client_ca_key_pem` сохраняются: ожидаем `"client_ca_pem" == env.ApiCaPem`
   и `"client_ca_key_pem" == env.ApiCaKeyPem` (`Options.cs:645–647`),
   `"cert_pem"` присутствует и отличается от исходного `env.ServerCertPem`.
   `/workers/api_tls/clients/etcdnode` содержит `"cert_pem"` (внутренний клиент
   CN `etcdnode` выпущен на бутстрапе `SeedBootstrapProcess.WriteMissingClientCertAsync`,
   `SeedBootstrapProcess.cs:99–106,128–158`, с `"updated_by":"etcdnode"`; при
   `ETCDNODE_NODES=0` `ApiTlsProcess.ProcessClientsAsync` сервисов не обрабатывает,
   `Options.cs:616–630`, `arch/etcdnode/00-etcd-contract.md:32`).
6. Переключение доверия: `using var contour = env.CreateContourApiClient();`
   поллинг `GET /api/etcd/config` до 200 (≤30 с, шаг 1 с), тело содержит
   `"source"` (`EffectiveConfig.cs:13`, `ApiModule.cs:56–61`); `using var bootstrap =
   env.CreateBootstrapApiClient();` `GET /api/etcd/config` →
   `HttpStatusCode.Unauthorized` (временный CA/CN `seed` после переключения не
   принимается); контурный клиент CN `etcdnode` `POST /api/etcd/password` с тем
   же паролем → 200 (идемпотентный повтор, `PasswordHandler.cs:93–98`).
7. Логи seed (оба потока, до удаления): ровно одна строка
   `etcd auth: пароль предложен (значение не логируется)`
   (`EtcdAuthProcess.cs:141`; идемпотентный повтор из п.6 логирует только
   `etcd password: идемпотентный повтор (без изменения)`, `PasswordHandler.cs:96`);
   ровно одна строка `BOOTSTRAP_WRITE: записано ключей:` и
   `доверие API переключено на CA контура` (`EtcdAuthProcess.cs:467`); строка
   `BOOTSTRAP_AUTH: учётка root создана, auth включён, клиент на кредах`
   (`EtcdAuthProcess.cs:441`) встречается раньше `BOOTSTRAP_WRITE:`; логи не
   содержат `TestPassword`, `PanelPassword` и `PRIVATE KEY`.
8. `catch { env.MarkFailed(); throw; }`.

### 3.3. TDD-фазы, критерий, коммит задачи 1

- **Красная:** создать фикстуру и тест, но временно НЕ добавлять в env
   контейнера `ETCDNODE_BOOTSTRAP_CA_PEM`; предварительно пересобрать образ
   на `dec16ca` командой `DataCluster.E2ePrepare` (обязательно до первого
   live-прогона части 2 на этом HEAD; если образ уже пересобран в этой части
   на том же HEAD — зафиксировать факт и не дублировать), пересобрать
   тестовый проект Release (`task1-red-build.log`, `EXIT=0`), запустить
   `--no-build --filter "FullyQualifiedName~BootstrapPasswordLiveTests"`
   (`task1-red.log`). Ожидается 1 failed: `POST /api/etcd/password` с сертом
   CN `seed` по временному CA получает 401 вместо 200 (слот доверия —
   CA контура, `TlsEndpoints.cs:66–70`, `ApiTrustSlot`); контейнер сохранён `MarkFailed`
  (`reason.txt=failed`), после разбора удалить только свой контейнер/тома/
  сеть по `README-cleanup.txt`.
- **Зелёная:** добавить `ETCDNODE_BOOTSTRAP_CA_PEM=BootstrapCaPem`; отдельной
  командой пересобрать тестовый проект Release (`task1-green-build.log`,
  `EXIT=0`), затем тот же прогон `--no-build` (`task1-green.log`): 1 passed/
  0 failed/0 skipped, `EXIT=0`, все assertions 3.2 зелёные; артефакты нового
  `/tmp/datacluster-etcdb-it-<RunTag>` с `reason.txt=success`, непустым
  `seed.log`, санитизированным inspect, без `TestPassword`/`PRIVATE KEY`;
  контейнер/тома/сеть отсутствуют. При падении assertion — разбор по
  `docker logs`, не ослабление проверки. Если тест зелёный с первого
  прогона — зафиксировать факт, тест не ослаблять.
- **Критерий:** 2 новых файла, 1/0/0, телеметрия до удаления, секретов нет;
  провал — правка существующих файлов/бюджетов, ослабление assertions,
  пароль/PEM в логе/отчёте, остатки. **Коммит лида:** `Этап 13, задача 1:
  живой тест бутстрапа пароля seed по временному CA`.

## 4. Задача 3 — живой контур AdminPanel ↔ настоящий EtcdNode

**Цель:** живой интеграционный тест реального кода панели с настоящим
контейнером `datacluster/etcdnode:dev`: входные точки из env, discovery по
живому агенту, данные `/api/overview`/`/api/etcd`/`/api/workers` через
`/api/admin-panel/*` реального агента, redaction реального ответа `keys`,
сохранение последнего списка discovery при остановке агента.

**Файлы (единственные создаваемые):**
- `src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeFixture.cs`
  (`LiveEtcdNodeFixture`, `LivePanelFactory`);
- `src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeIntegrationTests.cs`
  (1 `[Fact]`).
Namespace `DataCluster.AdminPanel.IntegrationTests`. Существующие файлы/проект
не меняются; ссылки `AdminPanel.*`, `Shared.Etcd`, Testcontainers уже есть.
Использовать `TestPki.GenerateCa/Issue/SelfSignedPanel` (`TestPki.cs:9–67`),
`PasswordHasher` (`DataCluster.AdminPanel.Core/PasswordHasher.cs:14`),
`DiscoveryPoller`/`IDiscoveryStore`/`WorkerEndpoint`
(`DiscoveryPoller.cs:39`, `DiscoveryStore.cs:6`, `WorkerEndpoint.cs:8`),
`EtcdGateway`, `EtcdCredentialStore`, `WebApplicationFactory<Program>`.

### 4.1. Контракт и точные шаги `LiveEtcdNodeFixture : IAsyncLifetime`

- **Идентификаторы:** `RunTag = "dcadm-" + Guid.NewGuid().ToString("N")[..12]`;
  `ContainerName = RunTag + "-node"`; `NetworkName = "datacluster-test-" + RunTag`;
  `ArtifactsDir = "/tmp/datacluster-adminpanel-it-" + RunTag` (каталог
  `/tmp/datacluster-adminpanel-it-dcadm-*`); `EtcdTestPassword =
  "it-live-node-pw-3f9a52"` (константа, не логируется); `PanelPassword =
   "adminpw"`; `PasswordHash = PasswordHasher.Compute(PanelPassword,
   NetworkName)`; `NodeName = "node1-" + RunTag` (внешний узел
   `ETCDNODE_ROLE=external` не маскируется под managed-имя `etcd-node-<i>-<n>`
   и не попадает в managed-состав `EtcdContourMembers.Build`).
   Для посева домена по контракту этапа 14 (`arch/etcdnode/00-etcd-contract.md`
   §1/§5): `InstallationId = Convert.ToHexString(RandomNumberGenerator.GetBytes(2))
   .ToLowerInvariant()` (4 строчных hex, 16 бит, один на сценарий),
   `NodeIds = ["7f3c9a21b4e60d58", "8f3c9a21b4e60d58", "9f3c9a21b4e60d58"]`
   (16-hex `<n>`), `ManagedName(i) = $"etcd-node-{InstallationId}-{NodeIds[i]}"`.
- **Сертификаты (`TestPki` AdminPanel-проекта):** `CaPem/CaKeyPem =
  TestPki.GenerateCa()`; `ServerCertPem/ServerKeyPem = TestPki.Issue(CaPem,
   CaKeyPem, "etcdnode", TestPki.ServerAuth, "etcd-seed", "localhost",
   "host.docker.internal")` (канонический core SAN, `ApiTlsProcess.cs:305–316`;
   TestPki добавляет SAN CN и `127.0.0.1`; статических `etcd-node-1..7` нет);
   `ClientCertPem/ClientKeyPem = TestPki.Issue(CaPem, CaKeyPem,
  "adminpanel", TestPki.ClientAuth)`; `EtcdNodeClientCertPem/EtcdNodeClientKeyPem =
  TestPki.Issue(CaPem, CaKeyPem, "etcdnode", TestPki.ClientAuth)`;
  `PanelCertPem/PanelKeyPem = TestPki.SelfSignedPanel("datacluster-panel")`.
- **Порты:** `EtcdPort`/`ApiPort` выбираются на рантайме свободными
   собственным локальным методом `ProbeFreeTcpPort` в `LiveEtcdNodeFixture`
   (`TcpListener(IPAddress.Loopback, 0)` + `Stop`, тот же паттерн, что
   `EtcdNodeServicesEnvironment.ProbeFreeTcpPort` в другом тестовом проекте —
   оттуда метод недоступен); контейнер публикует
  `.WithPortBinding(EtcdPort, 2379)` и `.WithPortBinding(ApiPort, 8080)`
  (фактические динамические порты, без литералов); `EtcdEndpoint =
  $"http://127.0.0.1:{EtcdPort}"`, `AgentUrl = $"https://localhost:{ApiPort}"`
  (совпадает с advertise-URL агента, чтобы discovery отдавал достижимый из
  теста URL).
- **Контейнер:** образ `datacluster/etcdnode:dev`, имя `ContainerName`, своя
  сеть `_network` (`NetworkBuilder().WithName(NetworkName).Build()`),
  `WithNetworkAliases(NodeName)`, `WithCleanUp(false)`,
  `.WithVolumeMount($"{NetworkName}-node-data", "/etcd-data")`,
  `.WithVolumeMount($"{NetworkName}-node-snapshots", "/snapshots")` (образ
  объявляет `VOLUME ["/etcd-data","/snapshots"]` — без именованных томов
   Docker создаст анонимные, не удаляемые `docker rm -f`). Docker-sock
  НЕ монтируется (`unix:///run/etcdnode-no-docker.sock`).
- **`ETCD_ARGS`:** одночленный new-кластер:
  `--name={NodeName} --data-dir=/etcd-data --listen-client-urls=http://0.0.0.0:2379
  --advertise-client-urls=http://{NodeName}:2379 --listen-peer-urls=http://0.0.0.0:2380
  --initial-advertise-peer-urls=http://{NodeName}:2380
  --initial-cluster={NodeName}=http://{NodeName}:2380 --initial-cluster-state=new`.
  Env: `ETCDNODE_ROLE=external`, `ETCDNODE_NODE_NAME={NodeName}`,
  `ETCDNODE_API_ADVERTISE_URL={AgentUrl}`, `ETCDNODE_API_TLS_CERT=ServerCertPem`,
  `ETCDNODE_API_TLS_KEY=ServerKeyPem`, `ETCDNODE_API_TLS_CLIENT_CA=CaPem`,
  `ETCDNODE_API_TLS_CLIENT_CERT=EtcdNodeClientCertPem`,
  `ETCDNODE_API_TLS_CLIENT_KEY=EtcdNodeClientKeyPem`,
  `ETCDNODE_DOCKER__MODE=Plain`, `ETCDNODE_DOCKER__HOSTS__0__NAME=local`,
  `ETCDNODE_DOCKER__HOSTS__0__ENDPOINT=unix:///run/etcdnode-no-docker.sock`,
  `ETCDNODE_DOCKER__NETWORK={NetworkName}`,
   `ETCDNODE_DOCKER__IMAGES__ETCD_NODE=datacluster/etcdnode:dev`, а также полный
   набор существующих env-значений из 3.1 (без изменений бюджетов):
   `ETCDNODE_THRESHOLDS__NODE_BOOT_SEC=60`, `...NODE_DEAD_SEC=300`,
   `...HEALTH_INTERVAL_SEC=15`; `ETCDNODE_LOOPS__SCAN_INTERVAL_SEC=1`,
   `...KEEPALIVE_SEC=2`, `...WATCHDOG__ENABLED=true`,
   `...WATCHDOG__MULTIPLIER=2`, `...WATCHDOG__CHECK_INTERVAL_SEC=15`;
   `ETCDNODE_SNAPSHOTS__INTERVAL_MIN=360`, `...MIN_INTERVAL_SEC=1`,
   `...RETRY_INTERVAL_SEC=5`, `...TIMEOUT_SEC=10`, `...RETENTION_FILES=3`,
   `...RETENTION_OBJECTS=3`, `...MAINTENANCE_INTERVAL_MIN=60`.
   `ETCDNODE_NODES`, `ETCDNODE_BOOTSTRAP_CA_PEM`,
   `ETCDNODE_API_TLS_CLIENT_CA_KEY`, `ETCDNODE_ADMINPANEL__*` НЕ задаются.
- **`InitializeAsync`:** старт контейнера; `EtcdEndpoint`/`AgentUrl`; ожидание
   etcd POST `/v3/maintenance/status` (30 попыток × (3-с таймаут + 1 с), как
   `Docker/EtcdMembershipEnvironment.WaitReadyAsync`, `EtcdMembershipEnvironment.cs:347–373`);
   `Gateway = new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(10) },
   credentials root+EtcdTestPassword)`; **до включения auth** записать
   credentialed `Gateway` (auth ещё выключен) ключи (все вызовы
   `Gateway.PutAsync`/`GetAsync` — с `ct = TestContext.Current.CancellationToken`):
   `/settings/mode=docker`, `/settings/docker/hosts/0/name=local`,
   `/settings/docker/hosts/0/endpoint=unix:///run/etcdnode-no-docker.sock`,
   `/settings/docker/network={NetworkName}`,
   `/settings/docker/image=datacluster/etcdnode:dev`,
   `/settings/etcdnode/installationId={InstallationId}`,
  `/settings/etcdnode/thresholds/nodeBootSec=60`, `.../nodeDeadSec=300`,
  `.../healthIntervalSec=15`, `.../loops/scanIntervalSec=1`,
  `.../keepaliveSec=2`, `.../watchdog/enabled=true`, `.../multiplier=2`,
  `.../checkIntervalSec=15`, `.../snapshots/intervalMin=360`,
  `.../minIntervalSec=1`, `.../retryIntervalSec=5`, `.../timeoutSec=10`,
  `.../retentionFiles=3`, `.../retentionObjects=3`,
  `.../maintenanceIntervalMin=60`, `/workers/api_tls/etcdnode` = JSON
  `{cert_pem=ServerCertPem,key_pem=ServerKeyPem,client_ca_pem=CaPem,
  client_ca_key_pem=CaKeyPem,updated_unix=now,updated_by="it-live"}`,
  `/workers/api_tls/clients/adminpanel` = JSON
  `{cert_pem=ClientCertPem,key_pem=ClientKeyPem,updated_unix=now,
  updated_by="etcdnode"}`, `/settings/adminpanel/auth/passwordHash=PasswordHash`,
  `/settings/adminpanel/tls/cert=PanelCertPem`,
  `/settings/adminpanel/tls/key=PanelKeyPem`,
  `/settings/services/adminpanel/api-client=true`,
   `/etcd/config={"nodes":0,"created_unix":now}`,
   для каждого `i` из `0..2`: `/etcd/nodes/{NodeIds[i]}/state=RUNNING`,
   `/etcd/nodes/{NodeIds[i]}/placed_on=local`,
   `/etcd/nodes/used/{ManagedName(i)}={NodeIds[i]}`
   (текущий реестр имён: значение = `<n>`, 16-hex; `segments[3]="used"`
   парсером `EtcdDomainParser.Parse` игнорируется, `EtcdDomainParser.cs:46–68`;
   числовых `/etcd/nodes/{1..3}/...` и `k` нет),
  `/etcd/snapshots={"state":"OK","last_uploaded_unix":1759330000,
  "last_object":"etcd/snapshot.db","last_sha256":"abc","size_bytes":2048,
  "interval_min":60}`.
- **Ожидание API агента:** `GET {AgentUrl}/healthz` TLS-клиентом с проверкой
  сервера по `CaPem`, без клиентского серта (30×1 с; `/healthz` открыт).
- **Включение auth:** `AuthUserAddAsync(EtcdEndpoint, "root", EtcdTestPassword, ct)`,
   `AuthUserGrantRoleAsync(EtcdEndpoint, "root", "root", ct)`,
   `AuthEnableAsync(EtcdEndpoint, ct)` (`IEtcdGateway.cs:82–94`), каждый
   `IsSuccess.Should().BeTrue(...)`; `ct = TestContext.Current.CancellationToken`.
- **Раздача пароля агенту:** клиент CN `etcdnode` по CA контура (валидация
  сервера по `CaPem`) POST `{AgentUrl}/api/etcd/password` с
  `EtcdTestPassword`, повторы 30×1 с до 200; дождаться, что
  агент аутентифицирован и перечитал конфигурацию: поллинг `GET
  {AgentUrl}/api/etcd/config` клиентом CN `etcdnode` до 200 **и** тела,
  содержащего `"source":"etcd"` (простой 200 вакуумен: `ApiModule.cs:56–61`
  отдаёт его из `EtcdNodeOptionsProvider.Current` до auth; `"source":"etcd"`
   появляется после фоновой перезагрузки после auth — `Program.cs:412–425`,
   `Options.cs:393`), а также появления `/etcd/api/{NodeName}` в etcd
   (credentialed `Gateway.GetAsync(EtcdEndpoint, $"/etcd/api/{NodeName}", ct)`,
   значение содержит `url`/`instance`;
   30×1 с). Оба условия обязательны; сохранить `DiscoveryUrl = AgentUrl`.
- **Методы:** `CreateAdminPanelApiClient()` — клиентский серт CN
   `adminpanel` (`ClientCertPem`/`ClientKeyPem`), проверка сервера по `CaPem`,
   BaseAddress `AgentUrl`;
  `StopAgentAsync()` — `docker stop {ContainerName}` (exit 0); `MarkFailed()`;
  `DisposeAsync`: при `_failed` — артефакты `reason.txt=failed`,
  `docker-inspect-safe.txt` (только `State`/`NetworkSettings.Ports`/
  `HostConfig.RestartPolicy`/`Mounts`/`Name`/`Id` через `docker inspect
  --format`, без `Config.Env`), `docker-logs.txt` (оба потока),
  `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`,
   `environment.txt` (только имена/флаги), `README-cleanup.txt`; контейнер,
  его тома и сеть сохранить. Иначе — те же артефакты с `reason.txt=success`
  (логи ДО удаления, inspect только несекретных полей), `docker rm -f
  ContainerName`, own-only удалить именованные тома
  `$"{NetworkName}-node-data"`/`$"{NetworkName}-node-snapshots"`, сеть,
  проверить отсутствие контейнера/сети/этих томов. Логи — оба потока.

### 4.2. `LivePanelFactory` и тест (1 `[Fact]`)

`LivePanelFactory : WebApplicationFactory<Program>` (в `LiveEtcdNodeFixture.cs`
или в тестовом файле; constructor `(LiveEtcdNodeFixture fixture)`). В
`ConfigureWebHost`: `UseSetting("AdminPanel:Api:Endpoints:0", fixture.AgentUrl)`,
`AdminPanel:Api:Tls:client_cert/client_key/client_ca_pem` из фикстуры,
`AdminPanel:Auth:password_hash = fixture.PasswordHash`,
`AdminPanel:Tls:cert/key = fixture.PanelCertPem/PanelKeyPem`,
`AdminPanel:Etcd:RefreshIntervalSeconds="1"`,
`AdminPanel:Auth:CookieSecurePolicy="None"`. В `ConfigureTestServices`:
`services.RemoveAll<IHostedService>()` (фоновые циклы не запускаются;
`DiscoveryStore`/`IDiscoveryStore`/`DiscoveryPoller` НЕ подменяются —
реальные из `Program.cs:41–44`). `EnsureRefreshedAsync(ct)`:
`_ = CreateClient();` получить `DiscoveryPoller`/`IDiscoveryStore`;
`var poll = await poller.PollOnceAsync(ct); poll.IsSuccess.Should().BeTrue(...)`;
`store.Current.Should().Contain(e => e.Url == fixture.AgentUrl &&
e.InstanceId == fixture.NodeName)`; получить `PanelSettingsRefresher` →
`RefreshOnceAsync(ct)` успех; `SnapshotRefresher` → `RefreshOnceAsync(ct)`
успех.

Тест `Panel_RealEtcdNode_DataViaApi_DiscoveryLive_Redaction_KeepsLastList`
(1 `[Fact]`, `IClassFixture<LiveEtcdNodeFixture>`):

1. `await using var factory = new LivePanelFactory(fixture);`
   `await factory.EnsureRefreshedAsync(ct);` — панель получила входную точку
   из env (аналог `ADMINPANEL_API__ENDPOINTS__0`), discovery по живому
   агенту сохранён, настройки и снапшот прочитаны через `/api/admin-panel/*`
   реального EtcdNode.
2. `using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
   { AllowAutoRedirect = false, HandleCookies = true });` login
   `POST /api/auth/login` `{ password = fixture.PanelPassword }` → 204.
3. `GET /api/workers` → 200, JSON `workers`; проверять не сам массив
   (`WorkersQuery.cs:41–62,79–80` всегда даёт один `WorkerViewDto`), а
   `workers[0].instances`: непустой массив, содержит объект с
    `instance == fixture.NodeName` и `url == fixture.AgentUrl`;
   `GET /api/etcd` → 200, JSON содержит `members` и `endpoints`;
   `GET /api/overview` → 200; `GET /api/workers/etcdnode/effective-config` →
   200, тело содержит `"source":"etcd"` (реальный `GET /api/admin-panel/config`).
4. Redaction реального ответа: `using var admin =
   fixture.CreateAdminPanelApiClient();` POST `{AgentUrl}/api/admin-panel/keys`
   с `{"prefixes":["/workers/api_tls/etcdnode","/workers/api_tls/clients/adminpanel"]}`
    → 200; разобрать `items`, сначала `items.Should().HaveCount(2)` (этот
    assertion задаёт красную фазу 4.3), затем декодировать `value_b64` из base64: элемент
   `/workers/api_tls/etcdnode` — JSON без `key_pem` и без
   `client_ca_key_pem` (есть `cert_pem`, `client_ca_pem`); элемент
   `/workers/api_tls/clients/adminpanel` — содержит `key_pem` и `cert_pem`
   (свой серт панели не редактируется); сырой ответ не содержит
   `ServerKeyPem`/`CaKeyPem` в открытом виде.
5. Хранение последнего списка при сбое: `var store =
   factory.Services.GetRequiredService<IDiscoveryStore>(); var before =
   store.Current.Should().ContainSingle().Subject;` `await
   fixture.StopAgentAsync();` `var failed =
   await factory.Services.GetRequiredService<DiscoveryPoller>().PollOnceAsync(ct);`
   `failed.IsSuccess.Should().BeFalse();` `store.Current.Should()
   .ContainSingle().Which.Should().Be(before);` (последний список сохранён).
6. `catch { fixture.MarkFailed(); throw; }`.

### 4.3. TDD-фазы, критерий, коммит задачи 3

- **Красная:** написать тест/фикстуру; первый прогон выполнить с
  «минимальным» seed: только `/settings/etcdnode/**` и docker-настройки
  (нужны агенту для старта), но **без** `/workers/api_tls/etcdnode`,
   `/workers/api_tls/clients/adminpanel` и `/settings/adminpanel/**`. Образ
   на `dec16ca` пересобран `DataCluster.E2ePrepare` до первого live-прогона
   части 2 (см. задачу 1; повторно на том же HEAD не запускать); собрать
  тестовый проект Release (`task3-red-build.log`, `EXIT=0`), запустить
  `--no-build --filter
  "FullyQualifiedName~LiveEtcdNodeIntegrationTests"` (`task3-red.log`).
  Ожидается 1 failed **на шаге 4** проверки redaction/`keys`: реальный
   EtcdNode вернёт `items` без элементов `/workers/api_tls/*` (ключей нет),
   assertion `items.Should().HaveCount(2)` падает с `Expected items to have
   2 item(s), but found 0`; `EnsureRefreshedAsync`,
   `/api/overview`/`/api/etcd`/`/api/workers` при этом могут быть зелёными:
   `PanelSettingsRefresher.cs:41–57` и `SnapshotRefresher.cs:93–95,192–208`
   возвращают Success при отсутствующих ключах, `AdminPanelKeysHandler`
  при отсутствии `/workers/api_tls/**` вернёт пустой `items`; контейнер
  сохранён `MarkFailed` (`reason.txt=failed`), после разбора удалить только
  свой контейнер/сеть/именованные тома по `README-cleanup.txt`.
- **Зелёная:** добавить полный seed ключей 4.1; пересобрать тестовый проект
  Release (`task3-green-build.log`, `EXIT=0`), затем `--no-build`
  (`task3-green.log`): 1 passed / 0 failed / 0 skipped, `EXIT=0`; артефакты
  нового каталога `/tmp/datacluster-adminpanel-it-dcadm-*` с
  `reason.txt=success`, логами и санитизированным inspect до удаления (без
   `Config.Env`/PEM), без паролей/PEM; контейнер, именованные тома и
  сеть прогона удалены, чужие не тронуты. Если тест зелёный с первого
  прогона — зафиксировать факт, не ослаблять.
- **Критерий:** 2 новых файла, 1/0/0, все пункты 4.2 зелёные, телеметрия до
  удаления, секретов/PEM нет; провал — правка существующих файлов/бюджетов,
  литеральные host-порты, утечка секретов/PEM, ослабление assertions,
  остатки контейнера/сети/томов. **Коммит лида:** `Этап 13, задача 3: живой
  тест панели с реальным EtcdNode — данные через API, discovery, redaction`.

## 5. Гейты части 2, телеметрия, риски, откат

**Env-префикс команд** — тот же, что в части 1: каталог
`/tmp/datacluster-stage13-checks/`, `docker-config` с симлинком
`cli-plugins` на `~/.docker/cli-plugins`, переменные
`NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`,
`DOCKER_CONFIG`, `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`
— литерально при каждой команде, не `export`; полные логи в файлы с
`EXIT=$?`; сборка и тесты раздельно, тесты только `--no-build`; тяжёлые
прогоны по очереди; ожидания ≤30 с; обходы NuGet/Docker — только через
`/tmp` с фиксацией в отчёте. Если `docker-config` ещё не создан:
`mkdir -p /tmp/datacluster-stage13-checks/docker-config && ln -s ~/.docker/cli-plugins /tmp/datacluster-stage13-checks/docker-config/cli-plugins`
(иначе `docker compose` не виден — `stage-14/task-7-report.md:72`).

**Гейты после задач 1 и 3 (задача-гейт части 2; финальные гейты задачи 4 —
в части 3):**
1. **Свежие образы на `dec16ca`:** `DataCluster.E2ePrepare` (штатная
   команда с env-префиксом; при отказе записи в `~/.nuget/packages` добавить
   `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages NUGET_AUDIT=false`,
   `stage-14/task-7-report.md:44`) — три образа, `[PHASE]` с таймингом, `EXIT=0`,
   лог `part2-gate-e2eprepare.log`; откатить
   `src/DataCluster.AdminPanel.Api/wwwroot/index.html` к HEAD.
2. **Release-сборка** `src/DataCluster.slnx -c Release` — 0 предупреждений/
   0 ошибок, `EXIT=0`, лог `part2-gate-build-release.log`.
3. **Семь юнит-серий** `--no-build` — `128/549/70/89/28/160/154` (итого 1178),
   0 failed/0 skipped, `EXIT=0`, отдельные логи `part2-gate-unit-<Проект>.log`.
4. **Интеграции по очереди** `--no-build`:
   - `AdminPanel.IntegrationTests` — `Passed! - Failed: 0, Passed: 12,
     Skipped: 0, Total: 12`, `EXIT=0` (11/0/0 база на `dec16ca` + 1 тест
     задачи 3); 9 каталогов
     `/tmp/datacluster-adminpanel-it-dcadm-*` (8 существующих fixture-классов
     + новый `LiveEtcdNodeFixture`) с `reason.txt=success`, снятыми до
     удаления артефактами; контейнеров `dcadm-*`/сетей/томов прогона нет.
   - `EtcdNode.IntegrationTests` — `Passed! - Failed: 0, Passed: 95,
     Skipped: 0, Total: 95`, `EXIT=0` (94/0/0 база на `dec16ca` + 1 Bootstrap);
     `etcdm-it-*` с непустым `etcd-seed.log`; новые `etcdb-it-*` с
     непустым `seed.log`/`reason.txt=success`; контейнеров/сетей/именованных
     томов прогона нет; собственные анонимные dangling-тома — own-only
     удалить, чужие не трогать. Логи `part2-gate-integration-adminpanel.log`,
     `part2-gate-integration-etcdnode.log`.
5. **Границы/гигиена:**
   - `git diff --name-status dec16ca -- arch/ src/ frontend/ deploy/ docker/`
      — пусто (0 отслеживаемых изменений); `git status --porcelain
      --untracked-files=all -- arch/ src/ frontend/ deploy/ docker/`
      — ровно 4 `??` из §1.2.4 плюс чужой `?? src/.idea/` (не трогать);
      `git diff --name-status 4c3bdb6 -- arch/ src/ frontend/ deploy/ docker/`
      — **126 путей (123 M + 3 A)** на базе `dec16ca`; после индексации
      4 новых файлов — **130 путей (123 M + 7 A)**;
      `docs/` в гейт не входит (легально меняются `plan-2.md`,
      `part2-plan-revision.md`, `review-2.md`, отчёты задач);
   - `deploy/`, `docker/`, `frontend/`, `arch/**`, production частью 2 не изменяются;
    `git diff --check` пуст; в новых файлах нет `TODO/FIXME`, `Skip =`/
    `[Fact(Skip`/`Thread.Sleep`; grep `inspect` в новых файлах — только
    `docker inspect --format` с несекретными полями (`State`/`Ports`/
    `RestartPolicy`/`Mounts`/`Name`/`Id`) либо обязательная проверка образа
    `docker image inspect --format '{{.Id}}' datacluster/etcdnode:dev` (вывод не
    сохраняется, секретов не содержит), без сохранения полного inspect и без
    `Config.Env`;
    grep `etcdctl` по новым файлам пуст; grep паролей — только
    объявления/использования в тестах, без логов/отчёта; grep
    `ADMINPANEL_ETCD__ENDPOINTS` в `LiveEtcdNode*.cs` пуст; grep старых имён и
   числовых ключей по 4 новым файлам пуст. Точные команды (все — в фоне,
   полный вывод в `/tmp/datacluster-stage13-checks/part2-gate-*.log`):
   ```
   git diff --check
   grep -rnE 'TODO|FIXME|Skip[[:space:]]*=|\[Fact\(Skip|Thread\.Sleep|etcdctl|ADMINPANEL_ETCD__ENDPOINTS' \
     src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapSeedEnvironment.cs \
     src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapPasswordLiveTests.cs \
     src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeFixture.cs \
     src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeIntegrationTests.cs
   grep -rnE 'etcd-node-1"|etcd-node-1\.\.|etcd-node-<k>|/etcd/nodes/\{1\.\.3\}|/etcd/nodes/[0-9]+/state|newK|NextNumber|append-only' \
     src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapSeedEnvironment.cs \
     src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapPasswordLiveTests.cs \
     src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeFixture.cs \
     src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeIntegrationTests.cs
   grep -rn 'inspect' \
     src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapSeedEnvironment.cs \
     src/tests/DataCluster.EtcdNode.IntegrationTests/Bootstrap/BootstrapPasswordLiveTests.cs \
     src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeFixture.cs \
     src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNodeIntegrationTests.cs
   ```
   `git diff --check` — `EXIT=0`; первые два `grep` — пустой вывод (`EXIT=1`);
    третий — пустой либо только разрешённые `docker inspect --format`-поля
    и/или строка `docker image inspect --format '{{.Id}}' datacluster/etcdnode:dev`
    без сохранения вывода и без `Config.Env`.
6. **Телеметрия/секреты/бюджеты:** после каждой серии — каталоги до
   удаления и проверка отсутствия остатков; в сохранённых артефактах и
   отчётах нет значений `TestPassword`/`EtcdTestPassword`/`PanelPassword` и
   `PRIVATE KEY`; численные бюджеты существующих фикстур не изменены;
   `Skipped: 0`/`Failed: 0`/`EXIT=0` во всех логах; упавший тест — только
   анализ логов и согласие лида на повтор. Отчёты `task-1-report.md`,
   `task-3-report.md` содержат команды/счётчики/`EXIT`/логи/отклонения/
   непроверенное.

**Телеметрия части 2:** каталоги `/tmp/datacluster-stage13-checks/` для
логов; `/tmp/datacluster-etcdb-it-*` (задача 1) и
`/tmp/datacluster-adminpanel-it-dcadm-*` (задача 3) — до удаления, логи
обоих потоков, санитизированный inspect, `reason.txt=success|failed`,
`README-cleanup.txt` при падении; упавшее окружение сохраняется
(`MarkFailed`/Testcontainers cleanup off), повтор — после анализа и
согласия; фазы >60 с — существующие `[PHASE]`/телеметрия, без подмены
результатов. Секреты — только константы в тестах/фикстурах; полный
`docker inspect` с `Config.Env` не сохраняется.

**Риски части 2:** (1) нестабильность/долгие live-контейнеры — существующие
бюджеты/поллинг без `sleep`, телеметрия до удаления, разбор по причине
(TESTS.md §5); (2) Env/SAN/порты bootstrap/агента неполны → агент
fail-fast/недоступен: точный список env 3.1/4.1, динамические порты,
`localhost` в SAN/advertise; проверка логов, не ослабление; (3) утечка PEM
через `Config.Env`/`docker inspect` → только `--format`-несекретные поля,
env-сборки маскировать/не сохранять; (4) fake-агент vs живой ответ:
redaction/discovery/config проверяются на реальном контейнере, при
расхождении — стоп, сохранить артефакты, не подменять тест; (5) остатки
контейнеров/томов/сетей → own-only зачистка, ассерт чистоты, baseline
томов; (6) инфраструктура NuGet/registry → `/tmp`-обход и отчёт; (7)
дефект production/канона, выявленный живым тестом → остановить задачу,
сохранить логи, доложить лиду, тест не ослаблять, правка — только по
решению лида (spec-first).

**Откат части 2:** новых миграций/данных нет; откат — `git revert` коммитов
задач 1/3 (или сброс ветки на принятый HEAD `dec16ca` до мержа) — удаляются
новые тестовые файлы и фикстуры, production/канон части 1 и этапа 14 остаются;
тестовые etcd-контейнеры/тома/сети эфемерны; побочный `wwwroot/index.html`
от `E2ePrepare` восстановить к HEAD; артефакты `/tmp` — own-only зачистка.

## 6. Спека → задачи части 2 и самопроверка

| Требование | Задача части 2 | Проверка |
|---|---|---|
| §6.2 «Бутстрап пароля»: seed принимает пароль по temp CA, auth/root/ключи/переключение доверия | 1 | живой `BootstrapPasswordLiveTests`, 1/0/0, логи без секретов |
| §6.2 «Аутентификация etcd»: аноним отклоняется после включения, агент с валидным паролем работает | 1, 3 | assertion 3.2 п.1/3/5/6/7; credentialed API агента в 4.2 |
| §6.2 «Секции и авторизация»: уже покрыто этапами 3–12, часть 2 не дублирует | — (регрессия) | `ApiSectionsTests`, `PasswordEndpointTests` |
| §6.2 «Discovery»: формат/обновление/последний список при сбое | 3 (живой агент + poller + сбой), 1 не дублирует | `EnsureRefreshedAsync`, `store.Current`, шаг 4.2 п.5 |
| §6.2 «Чтение ключей панелью», redaction | 3 | шаг 4.2 п.4 на реальном ответе |
| §6.2 «Панель»: входные точки из env, данные только через API | 3 | `LivePanelFactory`, шаги 4.2 п.1–3; реальный контейнер панели — задача 4 части 3 |
| §6.2 «Политика перезапуска» / Q1-a, контракт имён `etcd-node-<i>-<n>` и `/etcd/nodes/used/<name>` (этап 14), transient promote `not-in-sync`/`in sync with leader` | уже в части 1 и этапе 14; часть 2 не меняет | канон/код на `dec16ca`; живой stop+замена/новая запись `used` — задача 2 части 3 |
| §6.1 тестовый путь: харнесс в роли seed/панель, тестовый пароль только в харнессе | 1, 3 | фикстуры, секреты без логов, артефакты |

- [x] **Покрытие:** задачи 1 и 3 закрывают ровно два не покрытых §6.2
  пробела (bootstrap seed; живой контур панели с настоящим EtcdNode);
  остальные пункты уже покрыты и остаются регрессией; Q1-a/stop+замена
  отнесены к части 1/3 без дублирования.
- [x] **Нет заглушек:** все классы, env/ключи/сертификаты/порты/
  assertions/логи/критерии заданы; `LivePanelFactory` и `EnsureRefreshedAsync`
  описаны полностью; red/green фазы выполнимы.
- [x] **Требования телеметрии/изоляции:** `.WithCleanUp(false)`/`MarkFailed`
   и санитизированный `docker inspect --format` — обе фикстуры (3.1/4.1, §2, §5);
   именованные тома задачи 3 — 4.1; 200 + `"source":"etcd"` + `/etcd/api/…` —
   4.1/4.2; красная фаза на шаге 4 (`items.Should().HaveCount(2)`) — 4.3;
   проверка `workers[0].instances` — 4.2; `etcdctl` без пароля не используется —
   §2/§5.5; живой stop+замена и новый `/etcd/api` с `>=` порогом относятся к
   задаче 2 части 3 и не противоречат части 2.
- [x] **Порядок/файлы:** 1 ∥ 3, файлы не пересекаются; тяжёлые прогоны
  последовательно; часть 2 не меняет существующие файлы (кроме
  неотслеживаемых `wwwroot`, откатываемых к HEAD).
- [x] **Счётчики:** база `dec16ca` — юниты 128/549/70/89/28/160/154 = 1178,
   `EtcdNode.IntegrationTests` 94/0/0, `AdminPanel.IntegrationTests` 11/0/0;
   после задач 1 и 3 юниты не меняются (1178), интеграции — AdminPanel 12/0/0
   (11+1), EtcdNode 95/0/0 (94+1); к базе `4c3bdb6` в гейт-скоупе — 130 путей
   (126 на `dec16ca` + 4 A); фактические `Passed!` первичны, расхождение —
   разбор по логам, не подгонка.
- [x] **Непроверенное:** сборка/тесты/live-прогоны/`E2ePrepare` не
  запускались в планировании; фактические тексты ошибок, длительности и
  поведение контейнеров проверяются исполнителями по логам.
