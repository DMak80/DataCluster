# План этапа 2 — панель старта и её развёртывание

Задача: «DataCluster: панель старта и etcd как источник конфигурации».
Спека: `docs/superpowers/2026-12-17-datacluster-startup/spec.md` (разделы 6–7, 9;
контекст — 2–3). Ветка/worktree: `feat-datacluster-startup` —
`DataCluster/.worktrees/feat-datacluster-startup`. Этап 1 слит (коммит 92354b7):
канон `arch/etcdnode` и код EtcdNode готовы, `arch/startup-panel/README.md`
существует (заготовка уровня 2).
Дата: 2026-12-18.

## 0. Цель, границы, критерий

**Цель этапа.** Модуль `DataCluster.StartupPanel.Api` (Web) +
`DataCluster.StartupPanel.Core` + `wwwroot` (перенос/переработка шаблона
`pg/src/StartupPanel.*`) с реальной docker-оркестрацией старта контура,
его развёртывание (Dockerfile/compose/образ), юнит-тесты и расширение
`DataCluster.E2ePrepare`. Канон `arch/startup-panel` доводится до уровня 3
ДО кода.

**Границы этапа (входит):**

- `arch/startup-panel/**` — README (переработка заготовки) + документы уровня 3
  (модуль, API, процесс старта, TLS/ZIP, развёртывание);
- `src/DataCluster.StartupPanel.Core`, `src/DataCluster.StartupPanel.Api`
  (+ `wwwroot`), запись обоих проектов в `src/DataCluster.slnx`;
- `src/DataCluster.Shared.Docker` — РОВНО одно расширение:
  `IDockerEngine.ImageExistsAsync` (+ реализация `DockerEngine`); иные правки
  `Shared.*` запрещены, если понадобится ещё — вопрос лиду;
- тесты `src/tests/DataCluster.StartupPanel.UnitTests` (+ запись в solution);
  правки существующих фейков `IDockerEngine`, которые ломает расширение
  интерфейса (перечень — B0);
- `docker/startup-panel/Dockerfile`, `deploy/startup-panel/docker-compose.yml`;
- расширение `src/tests/DataCluster.E2ePrepare` (publish панели + docker build
  обоих образов).

**Не входит (не трогать):** код `DataCluster.EtcdNode.*` (этап 1 слит, кроме
правок фейков в его юнит-тестах — см. B0), приёмочный прогон и README/AGENTS
(этап 3), `pg/src/StartupPanel.*` — ТОЛЬКО чтение (основа), swarm/multi-host,
S3-цели, админ-панель. Численные бюджеты/таймауты не вводить и не менять:
дедлайны ожиданий панели — только из дефолтов канона (`nodeBootSec`,
`scanIntervalSec` — см. B4).

**Критерий достижения:** канон `arch/startup-panel` записан ДО кода и без
противоречий с `arch/etcdnode`; Release-сборка решения зелёная (warnings=0);
юнит-серия панели зелёная; затронутые расширением интерфейса юнит-серии
(`Shared.Docker`, `EtcdNode.UnitTests`) зелёные; `E2ePrepare` зелёный —
собраны оба образа (`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`);
docker после работ чист от остатков; логи прогонов в `/tmp/datacluster-stage2-*.log`.

---

## 1. Таблица «спека → шаг»

| Пункт спеки | Что делаем | Шаг плана |
|---|---|---|
| §9 этап 2 (arch/startup-panel) | канон уровня 3: модуль, API, процесс старта (state machine), TLS/ZIP, развёртывание | A1–A6 |
| §6 Core: параметры формы, дефолты настроек | `StartupParameters`, `StartupDefaults`, store в памяти | B1 |
| §6 TLS генерация | генератор TLS на .NET (CA/сервер/клиент) | B2 |
| §6 ZIP export/import | `StartupZipCodec` (настройки + серты отдельными файлами) | B3 |
| §6 docker-оркестрация через `Shared.Docker` | фасад `IStartupDocker` + адаптер, seed-spec, orchestrator, зачистка; `ImageExistsAsync` | B0, B4 |
| §6 шаги «Старта», online-статусы, «уже запущено», зачистка при ошибке | state machine оркестратора | B4–B5 |
| §6 «Стоп» — self-stop панели | self-stop по имени своего контейнера | B5 |
| §6 seed-контейнер | env `ETCDNODE_*` (все настройки + N + TLS PEM), docker.sock, временные данные, без host-портов | B4 |
| §6 API + static wwwroot | endpoints `Program.cs`, UI-переработка `index.html` | B6 |
| §8 юнит-тесты панели | state machine (fake docker), ZIP roundtrip, TLS SAN/CN, дефолты формы; в solution | B7 |
| §7 Dockerfile/образ | `docker/startup-panel/Dockerfile` (publish на хосте, в образ — артефакты), `datacluster/startup-panel:dev` | C1 |
| §7 compose | `deploy/startup-panel/docker-compose.yml` (`127.0.0.1:5080:8080`, docker.sock, без сети ДЦ) | C2 |
| §7 сборка через prepare | расширение `DataCluster.E2ePrepare` | C3 |

---

## 2. Часть A — канон `arch/startup-panel` (ДО кода, порядок жёсткий)

Иерархия ссылок: документы уровня 3 ссылаются только на родительский README
(`../`-нет — они в одной папке: README уровня 2 → соседи уровня 3),
друг на друга и на непосредственные дочерние; факты контракта etcd не
дублируются — ссылки на `../etcdnode/00-etcd-contract.md` и соседей.

### A1. `arch/startup-panel/README.md`

Переработка заготовки: снять формулировку «заготовка, документы уровня 3 не
расписываются»; оставить назначение/ограничения (без дублирования деталей),
добавить перечень документов уровня 3 со ссылками. Обязанности и функции —
здесь, детали — в дочерних.

### A2. `arch/startup-panel/01-module.md`

Состав модуля (`DataCluster.StartupPanel.Api` Web + `.Core` + `wwwroot`),
жизнь в контейнере `datacluster/startup-panel:dev` ВНЕ сети ДЦ, доступ к
docker только через `docker.sock` (endpoint `unix:///var/run/docker.sock`,
API v1.44), настройки только в памяти (без volume/автосохранения), «Стоп» —
self-stop, зависимость от `Shared.Docker` (фасад/адаптер), от EtcdNode-кода
зависимостей НЕТ. Ограничение-инвариант: панель не имеет сетевого доступа к
контуру — любые статусы шагов вычисляются ТОЛЬКО docker-фактами
(существование/состояние контейнеров, exit seed), обращения к API узлов
запрещены.

### A3. `arch/startup-panel/02-api.md`

Таблица endpoints: `GET/PUT /api/startup`, `GET /api/state`,
`POST /api/start`, `POST /api/stop`, `GET /api/export`, `POST /api/import`,
static `wwwroot`; bind `127.0.0.1:5080` (локальный запуск) /
`0.0.0.0:8080` в контейнере (наружу — только публикация compose
`127.0.0.1:5080:8080`); без логина. Формат `/api/state` (прогон + статусы
шагов), коды ошибок (`POST /api/start` при идущем старте — конфликт),
`GET /api/export` — ZIP-файл, `POST /api/import` — multipart ZIP.

### A4. `arch/startup-panel/03-startup-process.md`

Процесс старта — ВСЕ состояния и переходы, обязательные таблицы:

- состояния прогона (`Idle`, `Running`, `Completed`, `Failed`) — таблица:
  условие входа, что показывает UI, переходы;
- состояния шага (`Pending`, `Running`, `Ok`, `Failed`) — таблица;
- фиксированный перечень 11 шагов (порядок канона README §3) с
  идентификаторами, действием и docker-фактом завершения каждого:
  1 `docker-check` (ping демона + наличие образа `datacluster/etcdnode:dev`);
  2 `already-running` (сеть существует И есть работающие контейнеры
  `etcd-node-*` → сообщение, без действий, прогон `Completed`);
  3 `cleanup-repeat` (сеть/объекты от прежней неудачи — зачистка);
  4 `network` (ensure сети из формы);
  5 `tls-settings` (генерация TLS или уже импортированный пакет; сборка env
  seed'а);
  6 `seed-create` (контейнер `etcd-seed`);
  7 `etcd-init` (ожидание: bootstrap seed'а дошёл до доводки состава —
  docker-факт: появился работающий managed-контейнер; временный дедлайн —
  дефолт канона `nodeBootSec`);
  8 `managed-nodes` (ожидание: все N контейнеров `etcd-node-<k>` Running;
  дедлайн `nodeBootSec`);
  9 `seed-exit` (ожидание штатного self-stop seed'а: контейнер Exited;
  дедлайн `nodeBootSec`, опрос — `scanIntervalSec`);
  10 `seed-remove` (панель удаляет остановленный контейнер seed'а);
  11 `verify` (ровно N работающих `etcd-node-*`, seed-контейнер отсутствует).
- полная зачистка при ошибке любого шага (удаление созданного этим прогоном:
  контейнеры `etcd-seed`/`etcd-node-*`, тома `etcd-node-*-data`,
  `etcd-node-*-snapshots`, временные тома seed'а, сеть) → прогон `Failed`,
  повторный «Старт» возможен; идемпотентность (404 = успех);
- «Стоп»: только self-stop контейнера панели (имя/hostname из окружения
  контейнера); контур не трогается; запуск НЕ в контейнере — сообщение об
  ошибке без действий.

### A5. `arch/startup-panel/04-tls-zip.md`

- Генерация TLS на .NET (без openssl/CLI): CA `datacluster-install-ca`
  (RSA 4096, 3650 дней); серверный серт CN `etcdnode` (RSA 2048, serverAuth,
  SAN ровно как `deploy/tls/gen.sh`: `etcdnode`, `etcd-seed`,
  `etcd-node-1..7`, `localhost`, `host.docker.internal`, IP `127.0.0.1`);
  клиентский серт CN `seed` (clientAuth) для `/api` — конвенции
  `deploy/tls/gen.sh` переносятся в .NET 1:1.
- Формат ZIP: `settings.json` (параметры формы: сеть, N, режим TLS) +
  файлы сертов ОТДЕЛЬНЫМИ файлами `tls/ca.pem`, `tls/server.crt`,
  `tls/server.key`, `tls/client.crt`, `tls/client.key`. Export — всегда
  полный архив (серты текущего пакета; если TLS ещё не готов — без `tls/`);
  import — при наличии `tls/` режим `import` и материал в память, иначе
  `generate`. Ключи в логи не пишутся.

### A6. `arch/startup-panel/05-deployment.md`

Dockerfile (publish на хосте, в образ только артефакты; сборка — через
`E2ePrepare`; база — внешний образ локального registry; запуск от root —
доступ к `docker.sock`), compose (сервис панели: образ, порт
`127.0.0.1:5080:8080`, `docker.sock`, БЕЗ сети ДЦ, БЕЗ restart-политики —
иначе self-stop бессмыслен), образ локальный `datacluster/startup-panel:dev`
(в registry НЕ класть), сборка обоих образов — `DataCluster.E2ePrepare`.

---

## 3. Часть B — модуль панели

Каталоги/файлы (все новые, кроме отмеченных):

### B0. `Shared.Docker` — единственное расширение

- `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs` — добавить
  `Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct);`
  (GET `/images/<name>/json`; 404 = false; идемпотентная семантика, как у
  остальных методов).
- `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` — реализация.
- Правки фейков `IDockerEngine`, которые ломает расширение (тривиальные
  заглушки; причина — расширение интерфейса):
  `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs`
  (CapturingEngine), `Docker/SwarmSelfStopTests.cs` (FakeEngine),
  `Provisioning/EtcdNodeProvisionerProbeTests.cs` (FakeEngine). Прогон
  `DataCluster.EtcdNode.UnitTests` — обязательный (§5).

### B1. `src/DataCluster.StartupPanel.Core/` — параметры и дефолты

- `StartupPanel.Core.csproj` — Sdk `Microsoft.NET.Sdk`; ссылки:
  `DataCluster.Shared.Docker` (типы `ContainerSpec`/`DockerContainer` для
  фасада), `DataCluster.Shared.Core` (тип `Result`).
- `StartupParameters.cs` — параметры формы: `Network` (дефолт
  `datacluster-contour`), `NodeCount` (дефолт 3, валидный диапазон 1..7),
  `TlsMode` (`Generate` | `Import`); валидация (имя сети непустое, N).
- `StartupDefaults.cs` — канонические дефолты настроек контура (пороги,
  циклы, watchdog, слепки; транспорт/образ) — значения 1:1 из
  `arch/etcdnode/00-etcd-contract.md` §5 (перечень фиксируется юнит-тестом).
- `StartupParametersStore.cs` — потокобезопасное хранилище в памяти
  (по образцу pg, без персистентности) + текущий TLS-пакет в памяти.

### B2. `src/DataCluster.StartupPanel.Core/Tls/`

- `TlsPackage.cs` — record CA/сервер/клиент (PEM-строки).
- `TlsGenerator.cs` — генерация на `System.Security.Cryptography.X509Certificates`
  (`CertificateRequest`, RSA; параметры — A5); P/Invoke запрещён — только
  управляемый .NET API.

### B3. `src/DataCluster.StartupPanel.Core/Zip/`

- `StartupZipCodec.cs` — export/import ZIP по формату A5
  (`System.IO.Compression`; настройки JSON + отдельные файлы сертов);
  импорт — валидация (десериализация настроек; при режиме import —
  парсинг всех трёх сертов, fail-fast).

### B4. `src/DataCluster.StartupPanel.Core/Docker/` — оркестрация

- `IStartupDocker.cs` — узкий фасад операций панели (ping, image exists,
  network ensure/delete, list контейнеров по префиксу, inspect сетей
  контейнера, create/start/stop/remove контейнера, list/remove томов),
  чтобы юнит-тесты фейкали фасад, а не весь `IDockerEngine`.
- `ContourDocker.cs` — адаптер фасада над `IDockerEngine`
  (`DockerEngineFactory`, endpoint `unix:///var/run/docker.sock`).
- `SeedSpecBuilder.cs` — env seed-контейнера: `ETCD_ARGS` (new-кластер
  `etcd-seed`, по образцу `EtcdNodeSpecBuilder`), `ETCDNODE_ROLE=seed`,
  `ETCDNODE_NODE_NAME=etcd-seed`,
  `ETCDNODE_API_ADVERTISE_URL=https://etcd-seed:8080`, `ETCDNODE_NODES=N`,
  ВСЕ настройки `ETCDNODE_*` из `StartupDefaults` (пороги/циклы/watchdog/
  слепки), транспорт (`ETCDNODE_DOCKER__MODE=Plain`, сеть из формы, образ,
  хост-запись `ETCDNODE_DOCKER__HOSTS__0__NAME/ENDPOINT` =
  local/`unix:///var/run/docker.sock`) и TLS PEM
  (`ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA` — многострочные значения env,
  `*_PATH` не используются — draft.md §2.3); спека контейнера: сеть из
  формы, docker.sock bind, временные данные (тома префикса seed'а),
  БЕЗ host-портов.
- `ContourCleanup.cs` — own-only зачистка: контейнеры `etcd-seed`,
  `etcd-node-*`; тома `etcd-node-<k>-data`, `etcd-node-<k>-snapshots`,
  тома seed'а; сеть. Идемпотентно (404 = успех); «свои» — только по
  точным префиксам, чужое не трогать.
- `StartupOrchestrator.cs` — исполнение 11 шагов по канону A4:
  последовательный автомат, online-обновление состояний, дедлайны ожиданий
  — дефолты канона (`nodeBootSec`), опрос — `scanIntervalSec`; при ошибке
  шага — `ContourCleanup` (полная) и прогон `Failed`; поток фоновый
  (одновременно один прогон).

### B5. `src/DataCluster.StartupPanel.Core/State/`

- `StartupRunState.cs` — состояние прогона + доска шагов (потокобезопасно),
  последняя ошибка; `StepIds.cs` — идентификаторы шагов.
- `PanelSelfStop.cs` — self-stop: имя/hostname своего контейнера из
  окружения, останов через фасад; ответ API уходит ДО самостопа.

### B6. `src/DataCluster.StartupPanel.Api/`

- `StartupPanel.Api.csproj` — Sdk `Microsoft.NET.Sdk.Web`; ссылка на Core.
- `Program.cs` — endpoints A3; DI (store, codec, orchestrator, adapter,
  self-stop); JSON-енумы строками (как в pg-шаблоне); Kestrel: локальный
  запуск `127.0.0.1:5080`, в контейнере — `ASPNETCORE_URLS` из Dockerfile
  (`http://0.0.0.0:8080`).
- `wwwroot/index.html` — переработка `pg/src/StartupPanel.Api/wwwroot/index.html`:
  форма (сеть, N, TLS generate/import с загрузкой ZIP), кнопки
  «Старт»/«Стоп», «Export»/«Import», таблица 11 шагов с online-статусами
  (поллинг `GET /api/state`), сообщение «уже запущено».

### B7. `src/tests/DataCluster.StartupPanel.UnitTests/`

- csproj по образцу `DataCluster.EtcdNode.UnitTests` (xunit.v3 +
  FluentAssertions); ссылка на Core (+ Api — для WebApplicationFactory не
  требуется; только Core-юниты).
- `StartupParametersDefaultsTests.cs` — дефолты формы (сеть, N=3, TLS
  generate) и ПОЛНЫЙ список `StartupDefaults` (значения канона).
- `TlsGeneratorTests.cs` — CN CA/сервера/клиента, SAN серверного серта
  (полный список, включая IP), EKU, валидность цепочки против CA.
- `StartupZipCodecTests.cs` — roundtrip (настройки + 5 файлов); импорт без
  сертов → generate; битый ZIP → fail-fast.
- `SeedEnvTests.cs` — env seed'а: все ключи `ETCDNODE_*`, N, TLS PEM,
  отсутствие host-портов в спеке контейнера.
- `StartupOrchestratorTests.cs` — state machine на fake `IStartupDocker`:
  happy path (последовательность и финальные статусы 11 шагов),
  «уже запущено» (без действий), зачистка при ошибке шага (все созданные
  объекты удалены, сеть удалена), очистка при повторе, запрет второго
  параллельного старта, валидация N (1..7, обоснование — §10).
- `PanelSelfStopTests.cs` — self-stop через fake `IStartupDocker`:
  останов СВОЕГО контейнера выполняется после завершения обработки запроса
  (ответ уходит до самостопа); запуск вне контейнера — ошибка без действий.
- `src/DataCluster.slnx` — добавить папку `/panel/` (Core, Api) и проект
  тестов в `/tests/`.

Порядок внутри B: B0 → B1 → B2 → B3 → B5 (типы состояний) → B4 → B6 → B7
(тесты пишутся вместе с шагами своего модуля; красная фаза не требуется —
это новые модули, каждый тест фиксирует каноническое поведение).

---

## 4. Часть C — развёртывание

### C1. `docker/startup-panel/Dockerfile`

- База — `192.168.0.1:5000/mcr.microsoft.com/dotnet/runtime:10.0` (как у
  `docker/etcdnode/Dockerfile`); aspnet-образ не нужен: publish панели —
  self-contained и включает ASP.NET Core runtime.
- `ARG STARTUP_PANEL_PUBLISH_DIR` → `COPY` publish-вывода в `/opt/startup-panel/`.
- `ENV ASPNETCORE_URLS=http://0.0.0.0:8080`; `EXPOSE 8080`; CMD — бинарник
  publish-вывода. Сборки/sdk-стадий из исходников НЕ допускать (канон
  «сборка на хосте, в контейнер — артефакты»). Комментарий: локальный образ,
  в registry не класть.

### C2. `deploy/startup-panel/docker-compose.yml`

Сервис `startup-panel`: `container_name: startup-panel`, образ
`datacluster/startup-panel:dev`, `127.0.0.1:5080:8080`, bind
`/var/run/docker.sock:/var/run/docker.sock`, БЕЗ внешней сети ДЦ (дефолтная
сеть compose-проекта), БЕЗ `restart` (self-stop должен удерживаться),
логирование json-file с ротацией. Комментарий-шапка: как собрать образ
(publish + docker build / E2ePrepare), как поднять.

### C3. `src/tests/DataCluster.E2ePrepare/Program.cs`

- Новый `EnsureStartupPanelImageAsync`: self-contained publish
  `DataCluster.StartupPanel.Api` (`-c Release -r linux-arm64|linux-x64
  --self-contained` — RID по архитектуре хоста, как etcdnode) в
  `artifacts/e2e/startup-panel` + `docker build -f
  docker/startup-panel/Dockerfile --build-arg STARTUP_PANEL_PUBLISH_DIR=...`
  → `datacluster/startup-panel:dev`; `[PHASE]`-логи и per-process журналы —
  существующий механизм `RunAsync`; общий лок подготовки сохраняется.
- Порядок: etcdnode-образ → panel-образ (один прогон prepare собирает оба).

---

## 5. Порядок работ

1. Часть A (A1 → A2 → A3 → A4 → A5 → A6) — arch ДО кода.
2. Часть B: B0 → B1 → B2 → B3 → B5 → B4 → B6 → B7 (юниты пишутся вместе со
   своим кодом; пороговые прогоны юнитов — после B3/B4/B7, из лог-файлов).
3. Часть C: C1 → C2 → C3.
4. Проверки (§6), чистота docker.
5. Фиксация: обновление этого плана (статусы шагов), отчёт лиду.

## 6. Точные команды проверки

Все команды — в фоне, полный вывод в лог-файл, ожидание порциями ≤ 30 с,
результат читается из файла. Корень — worktree
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-startup`.

```bash
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-startup

# 1) Сборка (Release, весь solution; после записи slnx-правок)
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage2-build.log 2>&1; echo exit=$? >> /tmp/datacluster-stage2-build.log

# 2) Юнит-серия панели (после сборки, --no-build)
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage2-unit-panel.log 2>&1; echo exit=$? >> /tmp/datacluster-stage2-unit-panel.log

# 3) Затронутые расширением интерфейса юнит-серии
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage2-unit-shared-docker.log 2>&1; echo exit=$? >> /tmp/datacluster-stage2-unit-shared-docker.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage2-unit-etcdnode.log 2>&1; echo exit=$? >> /tmp/datacluster-stage2-unit-etcdnode.log

# 4) Подготовка образов (publish панели + docker build ОБЕИХ образов)
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage2-prepare.log 2>&1; echo exit=$? >> /tmp/datacluster-stage2-prepare.log

# 5) Проверка P/Invoke (только исходники *.cs, bin/obj исключены):
# ожидаемый результат — файл ПУСТ и exit=1 (совпадений нет)
grep -R --include='*.cs' -nE 'DllImport|LibraryImport' --exclude-dir=bin --exclude-dir=obj src > /tmp/datacluster-stage2-pinvoke.log 2>&1; echo exit=$? >> /tmp/datacluster-stage2-pinvoke.log
```

Проверка чистоты docker после работ (читать вывод из файла):

```bash
docker ps -a --format '{{.Names}}' > /tmp/datacluster-stage2-docker-after.log 2>&1
docker network ls >> /tmp/datacluster-stage2-docker-after.log 2>&1
docker volume ls >> /tmp/datacluster-stage2-docker-after.log 2>&1
```

- В логе не должно появиться контейнеров/сетей/томов панели или контура
  (`etcd-seed`, `etcd-node-*`, `datacluster-contour*` и т.п.) — prepare
  только собирает образы и ничего не запускает.
- При провале любой команды — НЕ перезапускать: разбор лога из файла,
  фикс причин; перезапуск — только после формулировки всех причин.

## 7. Риски

| Риск | В чём опасность | Митигация в плане |
|---|---|---|
| docker API из контейнера панели | Панель живёт через `docker.sock`; права/gid и версия API демона на хосте могут отличаться | Фасад/адаптер над `Shared.Docker` (API v1.44 закреплён); контейнер панели без user-ограничения (root), compose монтирует сокет; сетевого доступа к контуру панели не нужно (A2) |
| Панель вне сети ДЦ | Попытки ходить по сети в API узлов зависнут/уязвимы | Инвариант A2: статусы шагов — только docker-факты (list/inspect/exit); канон фиксирует запрет обращений к API узлов |
| Self-stop панели | Restart-политика поднимет панель обратно; стоп до отправки ответа; запуск не в контейнере | Compose без restart (C2); ответ до самостопа (B5); вне контейнера — сообщение об ошибке (A4); юнит на последовательность |
| ZIP/TLS | Приватные ключи утекают в логи; импорт битого пакета ломает старт | Ключи в памяти, в логи не пишутся (A5); импорт — fail-fast валидация (B3); юниты roundtrip + SAN/CN (B7) |
| PEM в env seed'а | Многострочные значения в env контейнера — нестандартная передача | Решено в draft.md §2.3 (env одной строкой с `\n`, `*_PATH` не годятся); юнит на env seed'а (B7) сверяет состав ключей |
| Порт 5080 занят посторонним процессом | Compose-подъём упадёт «address already in use» — не ошибка панели | В этапе не решается; зафиксировано в приёмке этапа 3 (проверка занятости порта перед подъёмом и понятная диагностика) — пункт в план этапа 3 |
| Дрейф дефолтов | Дефолты панели расходятся с `arch/etcdnode/00-etcd-contract.md` | Полный список `StartupDefaults` фиксируется юнит-тестом (B1/B7); ревью сверяет с 00; расхождение — правка кода, не канона |
| Расширение `IDockerEngine` | Ломает существующие фейки юнит-тестов | B0 перечисляет все затронутые фейки; серии `Shared.Docker` и `EtcdNode.UnitTests` — обязательные проверки (§6.3) |
| Registry недоступен | База Dockerfile тянется из `192.168.0.1:5000` — build упадёт | Реальный префикс registry смотреть в `docker/etcdnode/Dockerfile`; падение prepare разбирается по логу, перезапуск — после причин |
| TreatWarningsAsErrors | Новые проекты сломают сборку warning'ом | Сборка — первый гейт (§6.1); правки без warning'ов |
| macOS/arm64 RID | Образ панели под чужой RID не запустится на тестовом хосте | RID по архитектуре хоста — тот же механизм, что у etcdnode (C3) |
| Дедлайны ожиданий панели | Соблазн завести новые таймауты | Дедлайны — только дефолты канона (`nodeBootSec`, опрос `scanIntervalSec`); новых чисел в коде нет |

## 8. Критерии готовности

- Часть A: `arch/startup-panel/README.md` переработан; документы 01–05
  записаны (полные таблицы состояний в 03); ссылочная иерархия соблюдена;
  противоречий с `arch/etcdnode` нет.
- Часть B: код записан; `Shared.Docker` расширен ровно на
  `ImageExistsAsync`; решение включает Core, Api и юнит-проект панели;
  P/Invoke отсутствует (`/tmp/datacluster-stage2-pinvoke.log` пуст,
  exit=1 — команда §6.5).
- Сборка: `exit=0`, warnings=0 (`/tmp/datacluster-stage2-build.log`).
- Юниты: панель, `Shared.Docker`, `EtcdNode.UnitTests` — `exit=0`,
  Failed=0, Skip=0.
- `E2ePrepare`: `exit=0`; в `/tmp/datacluster-stage2-prepare.log` — фазы
  publish/`docker build` обоих образов.
- Docker после работ: нет остатков контура/панели
  (`/tmp/datacluster-stage2-docker-after.log`).
- Логи прогонов сохранены в `/tmp/datacluster-stage2-*.log`.

## 9. Что НЕ проверяется

- Подъём панели compose, `POST /api/start`, реальный контур под панелью,
  «уже запущено»/«Стоп»/зачистка на живом docker — приёмка этапа 3.
- Запуск собранного образа панели (prepare проверяет только сборку).
- Сквозной ZIP-обмен через UI и self-stop в реальном контейнере — этап 3.
- Порт 5080 занят посторонним процессом — учтено в приёмке этапа 3 (§7).
- Интеграционные сценарии EtcdNode (этап 1, уже слиты) — не перезапускаются.
- Swarm/multi-host, S3-цели, админ-панель, миграция установок — вне задачи.

## 10. Решения и открытые вопросы

- **Канон уровня 3 в этапе 2.** Заготовка README (этап 1) прямо откладывает
  «модуль, API, state machine» на этап реализации панели; плюс arch-first —
  поэтому Часть A пишется ДО кода (спека §9 включает arch/startup-panel в
  этап 2).
- **Фасад `IStartupDocker`.** Фейк в юнитах — на узкий фасад панели, а не на
  весь `IDockerEngine` (~30 методов); адаптер в Core связывает фасад с
  `Shared.Docker`. Реальная docker-семантика остаётся в `Shared.Docker`.
- **Дефолты в панели.** По букве задачи Core держит дефолты настроек и
  передаёт seed ВСЕ настройки `ETCDNODE_*` (draft.md §2.23) — env seed'а
  самодостаточен и не зависит от env-фоллбека узла; дрейф закрыт юнит-тестом
  полного списка.
- **`ImageExistsAsync`.** Шаг `docker-check` обязан fail-fast'ить отсутствие
  образа ДО создания сети; возврат к docker CLI (как в pg-шаблоне)
  отвергнут — в контейнере панели CLI нет.
- **Состояния шагов 7–9.** Панель судит по docker-фактам: `etcd-init` —
  появился первый работающий managed-контейнер (bootstrap-запись сделана,
  доводка началась); `managed-nodes` — все N Running; `seed-exit` — контейнер
  seed'а Exited (self-stop по канону d-seed-lifecycle).
- **Временные данные seed'а.** Именованные тома префикса seed'а, создаваемые
  панелью и удаляемые зачисткой (вместе с контейнером seed'а) — «временные
  данные (удаляются)» спеки §6.
- **Диапазон N 1..7 в форме.** Решение лида: панель выполняет СТАРТ контура,
  а N=0 — режим наблюдения декларации без состава (d-seed-lifecycle §1/§2),
  стартом не является; канонически допустимые 0..7 для формы старта сужаются
  до 1..7 (верхняя граница — канон, 7 managed-узлов).
- Открытых вопросов, блокирующих план, нет; спорные места реализации
  решаются по спеке, иначе — вопрос лиду.

## 11. Статус исполнения (финал этапа)

- Часть A (A1–A6): выполнена — README переработан, 01–05 записаны до кода.
- Часть B: выполнена — B0 (ImageExistsAsync + 3 фейка), B1–B7; проект панели
  и юнит-проект в `src/DataCluster.slnx`.
- Часть C: выполнена — Dockerfile, compose, `EnsureStartupPanelImageAsync`.
- Проверки §6: build exit=0 (warnings=0); юнит-панель 33/33; Shared.Docker
  70/70; EtcdNode.UnitTests 246/246; E2ePrepare exit=0 (образы
  `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`);
  P/Invoke-гейт — 0 совпадений; docker после работ чист.
- Логи: `/tmp/datacluster-stage2-{build,unit-panel,unit-shared-docker,
  unit-etcdnode,prepare,pinvoke,docker-after}.log`.
