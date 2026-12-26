# План этапа 8: S3Worker — каркас, mTLS и API

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Создать сервис S3Worker (docker-only) с каркасом, стартом по клиентскому серту из env, запросом серверного серта у EtcdNode, mTLS API `/api/admin-panel/*` (CN `adminpanel`), открытыми `/healthz` и `/metrics`, клиентом канала 3 к `/api/s3worker/*`, координационными отметками и выборами лидерства воркеров без привязки к лидерству etcd.

**Architecture:** Канон `arch/**` — единственный источник истины; Task 1 устраняет расхождения канона **до кода**, включая разрешённые правки `arch/etcdnode/processes/m-branch-image-tag.md`, `11-workers.md` §5, `processes/enums.md` §9 и `arch/s3-clusters/{01-transport,08-coordination}.md` под принятую спеку и канон EtcdNode. Новый сервис `src/DataCluster.S3Worker.*` добавляется в `src/DataCluster.slnx` аддитивно; канал 3 идёт только через EtcdNode, прямого доступа к etcd нет. Образ `datacluster/s3worker` собирается на хосте (runtime-слой с publish-артефактами) под общим тегом ветки `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии env, `arch/etcdnode/processes/m-branch-image-tag.md` §1); `DataCluster.E2ePrepare` дополняется точечно аддитивно под 4-й образ.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), ASP.NET Core minimal API, mTLS по CN, `HttpClient`/`HttpClientHandler` + `X509Certificate2`, `TimeProvider`, xUnit + FluentAssertions, Docker/testcontainers, `DC_IMAGE_TAG`.

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§3.1, §3.3, §3.4, §4.4, §5, §7, §8 этап 8); канон: `arch/s3worker/**` (этап 7), `arch/etcdnode/**` (этапы 1, 4, 5 приняты и влиты), `arch/s3-clusters/**` (этап 7).
**Worktree / ветка:** `.worktrees/feat-s3worker-stage-8`, ветка `feat-s3worker-stage-8`, база `f9f0ed7` (актуальный `feat-s3worker`).

## Global Constraints

- Работать ТОЛЬКО в worktree `.worktrees/feat-s3worker-stage-8`; `main`, другие worktrees, чужие контейнеры/сети/тома не трогать.
- Буква приказа: ТОЛЬКО каркас S3Worker, mTLS/серты, `/api/admin-panel/*` (без прикладных операций S3-домена), `/healthz`, `/metrics`, клиент канала 3, координационные отметки и лидерство. Создание кластера, инстансы, секреты, бакеты, mesh, зонды, ротация — этапы 9–11, в этом этапе НЕ реализовывать.
- Канон первичен: сначала `arch/**` (Task 1), потом код. Разрешено точечно править `arch/s3worker/**`, `arch/etcdnode/processes/m-branch-image-tag.md`, `arch/etcdnode/11-workers.md` §5, `arch/etcdnode/processes/enums.md` §9 и `arch/s3-clusters/{01-transport,08-coordination}.md` (решения пользователя по N1/N3 и N8). Прочие файлы `arch/etcdnode/**`, `arch/adminpanel/**`, `spec.md`, `AGENTS.md`, `memory.md`, код EtcdNode и панели НЕ трогать.
- Ссылки в `arch/s3worker/**` строго иерархичны: канон EtcdNode упоминать именем файла и разделом в тексте без markdown-ссылки; дублирование фактов из канона EtcdNode не допускается.
- `src/DataCluster.slnx` и `DataCluster.E2ePrepare` — ТОЛЬКО аддитивно; `docker/s3worker/Dockerfile` — runtime-слой с COPY publish-артефактов, без `COPY src/` и без sdk-стадии; образ `datacluster/s3worker` собирается под тем же тегом ветки `DC_IMAGE_TAG`, что и остальные три локальных образа (дефолт `:dev` при отсутствии env), по правилу `arch/etcdnode/processes/m-branch-image-tag.md` §1–§3.
- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами; тесты только с `--no-build`; env-префикс при самой команде (не `export`).
- Команды и скрипты — только в фоне, job id фиксируется, полный вывод в файл (без `tail`/`head`/фильтрации), ожидание `job_output` ≤ 30 с.
- Тяжёлые прогоны (Release-сборка, `DataCluster.E2ePrepare`, интеграционные серии) идут ПО ОЧЕРЕДИ — один в момент времени — и требуют подтверждения слота у лида задачи ПЕРЕД первым тяжёлым прогоном. План лишь перечисляет команды; тяжёлые прогоны при планировании НЕ запускаются.
- Зачистка контейнеров/томов/сетей после КАЖДОЙ тестовой серии own-only по GUID; телеметрия прогонов обязательна; скипов нет; budgets/таймауты не менять; P/Invoke запрещён; обход недоступных ресурсов — только через `/tmp` без правок репозитория и без подмены результата.

## Чек-лист разделов плана

- [ ] Сверка канона `arch/s3worker/**` со спекой, каноном EtcdNode и кодом на базе `f9f0ed7`
- [ ] Таблица «спека → задача» и счётчики тестов
- [ ] Карта файлов, порядок и параллельность, границы по файлам
- [ ] Задачи 1–6 (цель, шаги, TDD-фазы, файлы, проверка, риски, откат)
- [ ] Негативные и граничные сценарии
- [ ] Гейты, команды и измеримые критерии готовности
- [ ] Объём файлов, риски, откат, «не проверено на этапе планирования»

## 1. Сверка канона и фактического состояния кода (база `f9f0ed7`)

### 1.1. Устаревшие места канона `arch/s3worker/**` (исправляются Task 1 ДО кода)

| Файл:строки | Что написано | Факт принятого канона EtcdNode (этапы 1, 4, 5) | Правка Task 1 |
|---|---|---|---|
| `arch/s3worker/07-api.md:68-69` | «до генерации — 404/409, воркер повторяет» | `arch/etcdnode/07-api.md` §2, `processes/k-worker-server-cert.md` §2 — единственные места фактов | Убрать устаревшую формулировку, дать ссылку именем файла и разделом в тексте без markdown-ссылки, не пересказывая механизм и коды |
| `arch/s3worker/07-api.md:75` | «канон EtcdNode обновляется этапом 4» | `arch/etcdnode/00-etcd-contract.md` §1, `07-api.md` §2, `processes/k-worker-server-cert.md` §1–§3 приняты и влиты | Заменить на точные имена файлов и разделов в тексте без ссылки |
| `arch/s3worker/01-placement.md:148-150` | «до генерации — 404/409, воркер повторяет; спека `643d388` §3.3, §5.4, канон EtcdNode обновляется этапом 4» | `arch/etcdnode/07-api.md` §2, `processes/k-worker-server-cert.md` §2 | Заменить на ссылку текстом на оба файла/раздела; убрать 404/409 и пересказ механизма |
| `arch/s3worker/04-security.md:113-114` | «`643d388` §3.2, §5.4 (канон EtcdNode обновляется этапом 4)» | `arch/etcdnode/00-etcd-contract.md` §1–§2, `07-api.md` §2, `09-api-sections.md` §2/§5, `11-workers.md` §5, `processes/k-worker-server-cert.md` §1–§3 | Заменить на точный перечень уже обновлённых файлов/разделов в тексте без markdown-ссылки (как `04-security.md:109-116`) |
| `arch/s3worker/04-security.md:131-133` | «до генерации воркер повторяет запрос», «канон EtcdNode (обновляется этапом 4)» | `arch/etcdnode/07-api.md` §2, `processes/k-worker-server-cert.md` §2 | Убрать 404/409 и «обновляется этапом 4», оставить ссылку текстом на канон EtcdNode без пересказа кодов и txn-примитивов |
| `arch/s3worker/README.md:62-64` | «координация — lease-клэймы в `/s3worker/**`» | `arch/etcdnode/07-api.md` §2, `arch/etcdnode/12-worker-coordination.md` §3; единственное место механизма воркера — `processes/j-worker-leader-election.md` | Дать ссылку на `processes/j-worker-leader-election.md` **без копии механизма** (уровень 2 → уровень 4 текстом без markdown-ссылки) |
| `arch/s3worker/README.md:85-89`, `08-operability.md:5-7,17-25` | перечень процессов `a`–`h` | этап 8 вводит старт/получение серта и выбор лидерства | Добавить в текстовые перечни уровня 2/3 `i-worker-startup.md`, `j-worker-leader-election.md` **без markdown-ссылок** (уровень 4) |
| `arch/s3worker/01-placement.md:125`, `README.md:42`, `08-operability.md` §5 | «образ `datacluster/s3worker:dev`» как фиксированный тег | `arch/etcdnode/processes/m-branch-image-tag.md` §1–§3: общий тег ветки `DC_IMAGE_TAG`, дефолт `:dev` при отсутствии env | Привести три места к формулировке «`datacluster/s3worker` с тегом `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии env, `arch/etcdnode/processes/m-branch-image-tag.md` §1)» |
| `arch/s3worker/08-operability.md:167-175` | нет env адресов EtcdNode для discovery и `instance` воркера | `arch/etcdnode/07-api.md` §3 (`GET /api/discovery/nodes`), `11-workers.md` §5 (`s3worker-<n>`, env клиентского серта) | Добавить `S3Worker:Api:EtcdNodes` (env `S3WORKER_API__ETCD_NODES`, по умолчанию `https://etcd-seed:8080`), `S3Worker:Api:Instance` (env `S3WORKER_API__INSTANCE`, по умолчанию hostname контейнера) и `S3WORKER_API__ADVERTISE_URL` (`https://<hostname>:8080`) |

### 1.2. Недостающие процессы и таблицы енумов (создаются Task 1)

| Файл | Причина | Содержание |
|---|---|---|
| `arch/s3worker/processes/i-worker-startup.md` | `arch/s3worker/processes/**` содержит `a`–`h` (18 файлов всего), нет отдельного файла старта и получения серверного серта | Все состояния и переходы: `LOAD_CLIENT_ENV` (fail-fast при отсутствии PEM или полупаре `S3W_ETCD_BACKUP_*`) → `DISCOVER_ETCD` (`GET /api/discovery/nodes`, retry 5 с) → `REQUEST_SERVER_CERT` (`POST /api/s3worker/server-cert`, `{"instance":"<id>"}`; коды/ретраи — ссылкой на канон EtcdNode) → `BIND_MTLS` (Kestrel `:8080` на полученном серте; параметры грани, 401/403 и открытые пути — ссылкой текстом на `07-api.md` §2) → `READY`; закрытые ключи не логируются |
| `arch/s3worker/processes/j-worker-leader-election.md` | нет отдельного файла выбора лидерства воркеров; `arch/s3-clusters/08-coordination.md:26,36,73,77,84` описывает lease TTL 15 с, а канал 3 lease не поддерживает | Все состояния и переходы: `CANDIDATE` → `CLAIM_READ` (`POST /api/s3worker/settings/read` по `/s3worker/leader`) → `CLAIM_ACQUIRE`/`CLAIM_RENEW`/`CLAIM_LOST`/`CLAIM_STALE` с записью `{"instance","since_unix"}` через `POST /api/s3worker/settings`, таймаутом 15 с по `since_unix`, повторной сверкой перед действием, `leader_claim=true` в heartbeat только при удержании; наблюдение гонки EtcdNode — ссылкой текстом на `arch/etcdnode/12-worker-coordination.md` §3 без копии правила выбора (без привязки к лидерству etcd) |
| `arch/s3worker/processes/enums.md` | в файле (68 строк) только §1 состояние инстанса (6), §2 состояние кластера (4), §3 `op` журнала (8); таблиц старта и лидерства нет | Добавить §4 «Состояния старта воркера» (6 значений, включая терминальное `FAILED`) и §5 «Состояния выбора лидерства воркера» (6 значений) с полным описанием каждого; ссылки на соседние процессы `i`/`j` того же уровня |

### 1.3. Ссылки, решения по канону и фактическое состояние кода

- Проверка `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker` на базе `f9f0ed7` — пусто: ссылки иерархичны, канон EtcdNode упоминается именем файла и разделом в тексте без markdown-ссылки. Task 1 сохраняет это правило.
- **Решение 1 (N1/N3, разрешено этапу 8):** обновить `arch/etcdnode/processes/m-branch-image-tag.md` (§1, §2, §3: 4 локальных образа, отпечаток `dc.image.inputs`, `TEST_READY` для `datacluster/{etcdnode,startup-panel,adminpanel,s3worker}`), `arch/etcdnode/11-workers.md` §5, `arch/etcdnode/processes/enums.md` §9 и `arch/s3worker/{01-placement.md:125,README.md:42,08-operability.md §5}` к общему правилу `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии env по `m-branch-image-tag.md` §1); 4-й образ собирается харнессом под тем же тегом ветки, что и остальные три. Включается в Task 1 ДО кода.
- **Решение 2 (N8, разрешено этапу 8):** обновить `arch/s3-clusters/01-transport.md:13-14,22` и `arch/s3-clusters/08-coordination.md:26,36,73,77,84` под принятую спеку и канон EtcdNode — убрать отсылки «канон EtcdNode обновляется этапом 4», 404/409, `put-with-lease` и lease TTL 15 с; зафиксировать TTL 15 с по `since_unix` на обычных ключах через `POST /api/s3worker/settings` (без второго противоречащего описания). Включается в Task 1 ДО кода.
- **Фактическое состояние кода на базе `f9f0ed7`:** проектов `DataCluster.S3Worker.*` нет (`src/DataCluster.slnx:1-36`), `docker/s3worker/` нет, `DataCluster.S3Worker.UnitTests` и `DataCluster.S3Worker.IntegrationTests` нет; `src/tests/BranchImageTag.cs:34-54` и `src/tests/DataCluster.E2ePrepare/Program.cs:50-56` знают ровно 3 локальных образа. Канал 3 EtcdNode полностью реализован (`src/DataCluster.EtcdNode.App/Api/ApiModule.cs`, `S3WorkerSettingsHandler.cs`, `S3WorkerHeartbeatHandler.cs`, `S3WorkerServerCertHandler.cs`), `GET /api/discovery/nodes` реализован; этап 8 добавляет клиентскую сторону.

## 2. Таблица «спека → задача» и счётчики тестов

| Пункт спеки / канона | Требование этапа 8 | Задача | Тесты |
|---|---|---|---|
| §8 этап 8, §5.4, `07-api.md:68-69,75`, `01-placement.md:148-150`, `04-security.md:113-114,131-133`, `m-branch-image-tag.md`, `01-transport.md`, `08-coordination.md` | Канон `arch/**` сверён с принятым каноном EtcdNode до кода, включая 4-й образ и lease-free TTL 15 с; отдельные процессы старта/серта и лидерства + таблицы енумов | Task 1 | красная/зелёная grep-проверки |
| §3.1 канал 3, §1.2, §5.3, `arch/etcdnode/11-workers.md` §5, `m-branch-image-tag.md` §2–§3 | Каркас `DataCluster.S3Worker.{Core,App}`, аддитивно в `slnx`, `docker/s3worker/Dockerfile`, 4-й образ в `BranchImageTag` и `DataCluster.E2ePrepare` | Task 2 | 2 юнита |
| §3.1 канал 3, §5.1–§5.3, `07-api.md` §2, `08-operability.md` §5, `processes/i-worker-startup.md` | Старт с клиентским сертом из env `S3WORKER_API__TLS__CLIENT_*`, discovery EtcdNode, `POST /api/s3worker/server-cert`, mTLS-сервер, CN `adminpanel`, `/healthz`, `/metrics` | Task 3 | 12 юнитов |
| §3.3, §3.4, §4.4, `08-coordination.md` §1–§2, `12-worker-coordination.md` §3, `processes/j-worker-leader-election.md` | Клиент канала 3 (батч-запись/чтение/удаление, heartbeat), координационные отметки и гонка за лидерство воркеров без привязки к лидерству etcd | Task 4 | 14 юнитов |
| §3.1, §3.3, §3.4, §5, §7, `TESTS.md` §3–§4 | Живой контур в docker: mTLS-старт, 401/403/200, round-trip настроек и heartbeat | Task 5 | 6 интеграций |
| §7, `README.md:33-57`, `TESTS.md` | Release-сборка, 8 юнит-серий, `E2ePrepare` (4 образа), 3 интеграционные серии, зачистка, телеметрия, без скипов | Task 6 | — |

**Счётчики тестов (база `f9f0ed7` по `[Fact]`+`[InlineData]` и финальному гейту этапа 5 `stage-5/task7-gates.log:34`: `82 / 92 / 128 / 28 / 698 / 186 / 169 = 1383`):**

| Набор | База | Новых | Итого ожидаемо |
|---|---|---|---|
| Task 2 (`ImageHarnessTests`) | 0 | 2 | 2 |
| Task 3 (`S3WorkerEnvTests`, `AdminPanelCnMiddlewareTests`, `EtcdChannel3ClientTests`) | 0 | 5 + 4 + 3 = 12 | 12 |
| Task 4 (`SettingsClientTests`, `HeartbeatLoopTests`, `LeaderElectionTests`) | 0 | 5 + 4 + 5 = 14 | 14 |
| `DataCluster.S3Worker.UnitTests` (8-я серия) | 0 | 28 | **28** |
| Все 8 юнит-серий (`82 / 92 / 128 / 28 / 698 / 186 / 169` + 28) | 1383 | 28 | **1411** |
| `DataCluster.AdminPanel.IntegrationTests` | 16 | 0 | **16** |
| `DataCluster.EtcdNode.IntegrationTests` | 121 | 0 | **121** (допустимо 120 + 1 известный дата-зависимый фейл, см. Task 6 Шаг 4) |
| `DataCluster.S3Worker.IntegrationTests` | 0 | 6 | **6** |

При старте реализации записать фактическую базу `f9f0ed7` в лог и ожидать `база + 28` (не смешивать с прогонами этапа 5 и `2e50f83`).

## 3. Карта файлов, порядок и параллельность

### 3.1. Создаёт этап 8

| Файл | Задача | Ответственность |
|---|---|---|
| `arch/s3worker/processes/i-worker-startup.md` | 1 | Процесс старта: env клиентского серта, discovery, получение серверного серта, mTLS-грань |
| `arch/s3worker/processes/j-worker-leader-election.md` | 1 | Процесс гонки за лидерство воркеров через канал 3 (без etcd-lease) |
| `src/DataCluster.S3Worker.Core/DataCluster.S3Worker.Core.csproj` | 2 | Чистая логика канала 3 и координации; **без ссылки на `Shared.Etcd`**; `<ProjectReference>` на `Shared.Core` и `Shared.Tls` (`TlsMaterial`/`TlsChain`) |
| `src/DataCluster.S3Worker.App/DataCluster.S3Worker.App.csproj` | 2 | ASP.NET Core host, mTLS `:8080`, `/healthz`, `/metrics` |
| `src/DataCluster.S3Worker.App/Program.cs` | 2, 3, 4 | Точка входа, DI, Kestrel, маршруты (аддитивно по задачам) |
| `docker/s3worker/Dockerfile` | 2 | Runtime-слой: `FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/runtime:11.0`, `ARG S3WORKER_PUBLISH_DIR=artifacts/e2e/s3worker`, `COPY ${S3WORKER_PUBLISH_DIR} /opt/s3worker/`, `EXPOSE 8080`, `ENTRYPOINT`; без `COPY src/`, без sdk-стадии |
| `src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj` | 2 | 8-я юнит-серия; `<Compile Include="..\BranchImageTag.cs" Link="BranchImageTag.cs" />`, `<Compile Include="..\DataCluster.EtcdNode.IntegrationTests\Api\TestPki.cs" Link="Api\TestPki.cs" />`; `<ProjectReference>` на `DataCluster.S3Worker.Core`, `DataCluster.S3Worker.App`, `DataCluster.Shared.Core`, `DataCluster.Shared.Tls` |
| `src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs` | 2 | 2 теста харнесса 4-го образа |
| `src/DataCluster.S3Worker.Core/S3WorkerEnv.cs` | 3 | Разбор env клиентского серта, `S3W_ETCD_BACKUP_*`, адресов EtcdNode, `instance`/`address`; fail-fast |
| `src/DataCluster.S3Worker.Core/EtcdChannel3Client.cs` | 3 | mTLS `HttpClient` (клиентский серт из env, доверие по `ca_pem`), `GET /api/discovery/nodes`, `POST /api/s3worker/server-cert`, DTO ровно из 4 полей, `Result<T>` |
| `src/DataCluster.S3Worker.App/AdminPanelCnMiddleware.cs` | 3 | 403 на не-`adminpanel` CN после `ClientCertAuthMiddleware` (401) |
| `src/DataCluster.S3Worker.App/WorkerStartup.cs` | 3 | Автомат `i-worker-startup.md`: env → discovery → серт → Kestrel mTLS → READY |
| `src/tests/DataCluster.S3Worker.UnitTests/{S3WorkerEnvTests,AdminPanelCnMiddlewareTests,EtcdChannel3ClientTests}.cs` | 3 | 5 + 4 + 3 = 12 юнитов |
| `src/DataCluster.S3Worker.Core/SettingsClient.cs` | 4 | `POST /api/s3worker/settings`, `.../settings/read`, `.../settings/delete`; валидация доменов, `Result<T>` |
| `src/DataCluster.S3Worker.Core/LeaderElection.cs` | 4 | Автомат `j-worker-leader-election.md`: `/s3worker/leader`, TTL 15 с по `since_unix`, tie-break |
| `src/DataCluster.S3Worker.App/HeartbeatLoop.cs` | 4 | `POST /api/s3worker/heartbeat` с `instance`, `address`, `leader_claim`, `unix` (`TimeProvider`) |
| `src/DataCluster.S3Worker.App/WorkerLoopsHostedService.cs` | 4 | Тик 5 с, `CancellationToken`, логика гонки + heartbeat |
| `src/DataCluster.S3Worker.App/HealthState.cs`, `WorkerMetrics.cs` | 4 | `/healthz` (секции `api-s3worker`, `mtls`, `leader`, `loops-alive`), `/metrics` (`s3worker_*`) |
| `src/tests/DataCluster.S3Worker.UnitTests/{SettingsClientTests,HeartbeatLoopTests,LeaderElectionTests}.cs` | 4 | 5 + 4 + 5 = 14 юнитов |
| `src/tests/DataCluster.S3Worker.IntegrationTests/{DataCluster.S3Worker.IntegrationTests.csproj,FakeEtcdNodeMtlsServer.cs,S3WorkerIntegrationEnvironment.cs,S3WorkerStartupMtlsTests.cs}` | 5 | 6 живых сценариев в docker с динамическим портом и own-only teardown; `.csproj` создаётся в Шаге 1: `<ProjectReference>` на `S3Worker.Core`/`S3Worker.App`, `Shared.Tls`, `<Compile Include="..\BranchImageTag.cs" Link="BranchImageTag.cs" />`, `<Compile Include="..\DataCluster.EtcdNode.IntegrationTests\Api\TestPki.cs" Link="TestPki.cs" />`, `<FrameworkReference Include="Microsoft.AspNetCore.App" />`, пакет `Testcontainers` при использовании |
| `docs/superpowers/2026-12-20-datacluster-s3worker/stage-8/plan.md` | 0 | Единственный артефакт этапа планирования |

### 3.2. Изменяет этап 8 (точечно)

| Файл | Задача | Что меняется |
|---|---|---|
| `arch/s3worker/{01-placement,04-security,07-api,08-operability,README}.md`, `arch/s3worker/processes/enums.md` | 1 | Устранение устаревших отсылок без дублирования фактов EtcdNode; текстовые перечни `i`/`j`; таблицы §4–§5 енумов; env discovery; тег `DC_IMAGE_TAG` (`:125`, `:42`, §5) |
| `arch/etcdnode/processes/m-branch-image-tag.md` | 1 | 3 → 4 локальных образа (добавлен `datacluster/s3worker`): §1 перечень, §2 отпечаток `dc.image.inputs`, §3 `FINGERPRINT_READY`/`TEST_READY` и `[PHASE]`-телеметрия для четырёх образов; дефолт `:dev` при отсутствии `DC_IMAGE_TAG` сохраняется |
| `arch/etcdnode/11-workers.md` §5, `arch/etcdnode/processes/enums.md` §9 | 1 | Образ `datacluster/s3worker` с тегом `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии env) по `m-branch-image-tag.md` §1 |
| `arch/s3-clusters/01-transport.md` | 1 | `:13-14,22`: убрать «канон EtcdNode обновляется этапом 4» и «до генерации панелью — 404/409»; дать ссылку на принятый канон EtcdNode без пересказа кодов |
| `arch/s3-clusters/08-coordination.md` | 1 | `:26,36,73,77,84`: убрать `lease TTL 15 с` и `put-with-lease`; зафиксировать TTL 15 с по `since_unix` на обычных ключах через `POST /api/s3worker/settings` (единственное описание — `arch/s3worker/processes/j-worker-leader-election.md`) |
| `src/DataCluster.slnx` | 2, 5 | Добавить `<Folder Name="/s3worker/">` с 2 проектами; в `/tests/` — 2 тест-проекта |
| `src/tests/BranchImageTag.cs` | 2 | В `Inputs` добавить `"s3worker"` (директории `src/DataCluster.S3Worker.{App,Core}`, `docker/s3worker`; Dockerfile `docker/s3worker/Dockerfile`), комментарий «трёх» → «четырёх» |
| `src/tests/DataCluster.E2ePrepare/Program.cs` | 2 | `PrepareAsync`: 3 → 4 образа, вызов `EnsureS3WorkerImageAsync`; новый метод по образцу `EnsureEtcdNodeImageAsync` с publish `-r <rid> --self-contained -o artifacts/e2e/s3worker` и `docker build --label dc.image.inputs=<hash>` |

### 3.3. Границы «не трогать» и порядок

- **Не трогать:** прочие файлы `arch/etcdnode/**` (кроме `processes/m-branch-image-tag.md`, `11-workers.md` §5, `processes/enums.md` §9), прочие файлы `arch/s3-clusters/**` (кроме `01-transport.md`, `08-coordination.md`), `arch/adminpanel/**`, `arch/startup-panel/**`, `spec.md`, `AGENTS.md`, `memory.md`, `src/DataCluster.EtcdNode.*`, `src/DataCluster.AdminPanel.*`, `src/DataCluster.StartupPanel.*`, `src/Shared.*`, `frontend/**`, `deploy/**`, `docker/{etcdnode,adminpanel,startup-panel}/**`, budgets/таймауты, `DataCluster.E2ePrepare` сверх точного добавления 4-го образа.
- **Цепочка (строго по порядку):** `Task 1 (канон, вкл. 4-й образ и arch/s3-clusters)` → `Task 2 (каркас+харнесс)` → `Task 3 (env/серты/mTLS)` → `Task 4 (канал 3/координация)` → `Task 5 Шаг 0 (E2ePrepare: 4 образа)` → `Task 5 Шаги 1–3 (интеграции)` → `Task 6 (финальные гейты incl. повторный E2ePrepare при REUSE/REBUILD)`. Каждая задача заканчивается зелёной сборкой и своим тест-отчётом; репозиторий не остаётся несобираемым между задачами.
- **Параллельность внутри задач (максимальная, без пересечений по файлам):** в Task 3 после создания `S3WorkerEnv.cs` и `EtcdChannel3Client.cs` три файла юнит-тестов пишутся независимо; в Task 4 после `SettingsClient.cs` и `LeaderElection.cs` три файла юнит-тестов пишутся независимо; в Task 1 правки `01-placement.md`, `04-security.md`, `07-api.md` не пересекаются по файлам. Тяжёлые прогоны (Release-сборка solution, `E2ePrepare`, интеграционные серии) — строго по очереди.
- **Вне скоупа этапа 8 (этапы 9–11):** прикладные операции `07-api.md` §1 (`POST /api/s3/clusters`, `DELETE /api/s3/clusters/{c}`, `nodes`, `links`, `deny`/`allow`, `rotations`, `sync-probe`, `POST /api/seed/demo`), docker-управление инстансами ownS3, секреты/PKI, бакеты, mesh, зонды. В этапе 8 под `/api/admin-panel/*` доступна только `GET /api/config` (read-only, `07-api.md:43`), остальные пути — 404 после проверки CN.

## 4. Задачи

### Task 1: Канон `arch/**` — сверка, 4-й образ, lease-free TTL, процессы и таблицы енумов

**Files:** modify `arch/s3worker/01-placement.md:125,148-150`, `04-security.md:113-114,131-133`, `07-api.md:68-69,75`, `08-operability.md:5-7,17-25,167-175`, `README.md:42,62-64,85-89`, `processes/enums.md:1-8,47-68`; `arch/etcdnode/processes/m-branch-image-tag.md`, `arch/etcdnode/11-workers.md` §5, `arch/etcdnode/processes/enums.md` §9; `arch/s3-clusters/01-transport.md:13-14,22`, `arch/s3-clusters/08-coordination.md:26,36,73,77,84`; плюс по решению лида (`lead-log.md:22`, `task1-canon.log:148-188`) 7 унаследованных процессных файлов `arch/s3worker/processes/{a-provisioning,b-deprovisioning,d-add-node,e-remove-node,f-sync-probe,g-mesh-governance,h-credentials-rotator}.md` (lease-free формулировки); create `arch/s3worker/processes/i-worker-startup.md`, `arch/s3worker/processes/j-worker-leader-election.md`.
**Interfaces:** Produces: канон старта (`i-worker-startup.md` §2: `LOAD_CLIENT_ENV` → `DISCOVER_ETCD` → `REQUEST_SERVER_CERT` → `BIND_MTLS` → `READY`), канон лидерства (`j-worker-leader-election.md` §2: `CANDIDATE`/`CLAIM_READ`/`CLAIM_ACQUIRE`/`CLAIM_RENEW`/`CLAIM_LOST`/`CLAIM_STALE`), таблицы `processes/enums.md` §4–§5, env `S3Worker:Api:{EtcdNodes,Instance,AdvertiseUrl}`, 4 образа в `m-branch-image-tag.md`, lease-free TTL 15 с в `arch/s3-clusters/**`; Task 2–4 реализуют их в коде.

- [ ] **Шаг 1 (красная фаза канона).** Команды:
  `mkdir -p /tmp/datacluster-stage8-checks; grep -rn '404/409\|обновляется этапом 4' arch/s3worker/ > /tmp/datacluster-stage8-checks/canon-red.log 2>&1; echo EXIT=$?; wc -l < /tmp/datacluster-stage8-checks/canon-red.log`
  → `EXIT=0`, **6 строк** (устаревшие отсылки из §1.1; `EXIT=$?` печатается в stdout, не в лог). Затем `grep -c 'Все три образа' arch/etcdnode/processes/m-branch-image-tag.md` → `1`; `grep -c 'put-with-lease' arch/s3-clusters/08-coordination.md` → `1`; `test -f arch/s3worker/processes/i-worker-startup.md && test -f arch/s3worker/processes/j-worker-leader-election.md; echo EXIT=$?` → `EXIT=1`.
- [ ] **Шаг 2 (зелёная фаза канона — править ДО кода).** Решение 1: в `arch/etcdnode/processes/m-branch-image-tag.md` (§1, §2, §3) заменить «три» на «четыре», добавить `datacluster/s3worker` в перечень локальных образов, отпечаток `dc.image.inputs` по входам `src/DataCluster.S3Worker.{App,Core}`, `docker/s3worker`, `TEST_READY` и `[PHASE]`-телеметрию для 4-х образов, сохранив дефолт `:dev` при отсутствии `DC_IMAGE_TAG`; в `arch/etcdnode/11-workers.md` §5 и `arch/etcdnode/processes/enums.md` §9, а также `arch/s3worker/{01-placement.md:125,README.md:42,08-operability.md §5}` привести тег к «`datacluster/s3worker` с тегом `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии env, `arch/etcdnode/processes/m-branch-image-tag.md` §1)». Решение 2: в `arch/s3-clusters/01-transport.md:13-14,22` убрать «канон EtcdNode обновляется этапом 4» и «404/409» (ссылка текстом на принятый канон EtcdNode без пересказа кодов); в `arch/s3-clusters/08-coordination.md` во всех разделах `:26-32,36-42,73-80,84-89` полностью убрать lease-семантику: «lease TTL 15 с», «держатель lease», «обновление lease», «освобождение lease», «takeover после истечения TTL», «активный lease», `put-with-lease`; привести формат значения `:85` к `{"instance":"<id>","since_unix":T}` и зафиксировать TTL 15 с по `since_unix` на обычных ключах через `POST /api/s3worker/settings` со ссылкой на `arch/s3worker/processes/j-worker-leader-election.md` как единственное описание механизма. В `arch/s3worker/{01-placement.md,04-security.md,07-api.md}` убрать 404/409 и «обновляется этапом 4», оставив **только точные имена файлов и разделов канона EtcdNode текстом без markdown-ссылки** (`arch/etcdnode/07-api.md` §2, `00-etcd-contract.md` §1–§2, `09-api-sections.md` §2/§5, `11-workers.md` §5, `processes/k-worker-server-cert.md` §1–§3) — без пересказа `TxnCompare.NotExists`/`ModRevisionEqual`/400/503 (по образцу `04-security.md:109-116`). В `README.md:62-64` дать ссылку на `processes/j-worker-leader-election.md` **без копии правила выбора лидера**. В `08-operability.md` §5 добавить строки конфигурации:
  ```
  S3Worker:Api { Instance="<hostname>", AdvertiseUrl="https://<hostname>:8080",
                 EtcdNodes="https://etcd-seed:8080" }  # стартовые URL EtcdNode для GET /api/discovery/nodes
  ```
- [ ] **Шаг 3 (отдельные файлы процессов, все состояния и переходы).** Создать `i-worker-startup.md` (уровень 4; соседи `enums.md`, `h-credentials-rotator.md`; родитель `../08-operability.md`; канон EtcdNode упоминать текстом без ссылки): `LOAD_CLIENT_ENV` (fail-fast при отсутствии PEM или полупаре `S3W_ETCD_BACKUP_*`) → `DISCOVER_ETCD` (`GET /api/discovery/nodes` по `S3Worker:Api:EtcdNodes`, retry 5 с, таймаут 30 с) → `REQUEST_SERVER_CERT` (`POST /api/s3worker/server-cert` с `{"instance":"<id>"}`, коды и ретраи — ссылкой на `arch/etcdnode/07-api.md` §2 и `processes/k-worker-server-cert.md` §2) → `BIND_MTLS` (Kestrel `:8080` на полученном серте; параметры грани, 401/403 и открытые пути — ссылкой текстом на `07-api.md` §2) → `READY`; закрытые ключи в логи не пишутся. Создать `j-worker-leader-election.md`: `CANDIDATE`, `CLAIM_READ` (`POST /api/s3worker/settings/read` по `/s3worker/leader`), `CLAIM_ACQUIRE` (нет ключа или `now - since_unix > 15` → запись `{"instance","since_unix"}` через `POST /api/s3worker/settings` с повторной сверкой перед действием), `CLAIM_RENEW`, `CLAIM_LOST` (`leader_claim=false` в heartbeat), `CLAIM_STALE`; наблюдение гонки EtcdNode — ссылкой текстом на `arch/etcdnode/12-worker-coordination.md` §3 без копии правила выбора (без привязки к `/etcd/leader`).
- [ ] **Шаг 4 (таблицы енумов и перечни процессов).** В `processes/enums.md` добавить в заголовок ссылки на `[I](i-worker-startup.md)`, `[J](j-worker-leader-election.md)` (соседи того же уровня) и §4 «Состояния старта воркера» (6 значений с подробным описанием каждого, включая терминальное `FAILED`: fail-fast до `:8080` при невалидном PEM, 400 `server-cert`, ошибке bind/загрузки серта; перезапуск контейнера выравниванием EtcdNode), §5 «Состояния выбора лидерства воркера» (6 значений). В `README.md:85-89` и `08-operability.md:5-7,17-25` добавить имена `i-worker-startup.md`, `j-worker-leader-election.md` **текстом без markdown-ссылок** (уровень 2/3 → уровень 4).
- [ ] **Шаг 5 (зелёная фаза — проверки).**
  `grep -rn '404/409\|обновляется этапом 4' arch/s3worker/ arch/s3-clusters/ > /tmp/datacluster-stage8-checks/canon-green.log 2>&1; echo EXIT=$?` → пусто, `EXIT=1`;
  `grep -c 'Все три образа' arch/etcdnode/processes/m-branch-image-tag.md` → `0`;
  `grep -c 'lease TTL 15 с\|put-with-lease\|обновление lease\|держатель lease' arch/s3-clusters/08-coordination.md` → `0`;
  `grep -q 'datacluster/s3worker' arch/etcdnode/processes/m-branch-image-tag.md; echo EXIT=$?` → `EXIT=0`;
  `test -f arch/s3worker/processes/i-worker-startup.md && test -f arch/s3worker/processes/j-worker-leader-election.md; echo EXIT=$?` → `EXIT=0`;
  `grep -c '^## [45]\.' arch/s3worker/processes/enums.md` → `2`;
  `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker/ > /tmp/datacluster-stage8-checks/canon-links.log 2>&1` → пусто (`EXIT=1`);
  `git diff --check` → пусто (`EXIT=0`).

**Критерии готовности:** все проверки Шага 5; `git diff --stat arch/` — 18 изменённых + 2 новых файла (включая расширение по `lead-log.md:22`, `task1-canon.log:148-188`), правок вне карты §3.2 и согласованного расширения нет.
**Негативные/граничные:** битый/неполный PEM клиентского серта, полупара `S3W_ETCD_BACKUP_*`, отказы discovery/server-cert, 15-секундная граница `since_unix`, равные `since_unix` у двух претендентов, потеря связи с каналом 3 при удержании лидерства — все описаны в §2 процессов.
**Риски и откат:** риск — неверная трактовка lease-семантики при отсутствии lease в канале 3 (снят Решением 2); обнаружение — ревью канона и Task 4 тесты; откат `git checkout -- arch/s3worker/ arch/etcdnode/processes/m-branch-image-tag.md arch/etcdnode/11-workers.md arch/etcdnode/processes/enums.md arch/s3-clusters/01-transport.md arch/s3-clusters/08-coordination.md` + удаление двух новых файлов (до кода необратимых шагов нет).

### Task 2: Каркас `DataCluster.S3Worker.{Core,App}`, Dockerfile и 4-й образ в харнессе

**Files:** create `src/DataCluster.S3Worker.Core/DataCluster.S3Worker.Core.csproj`, `src/DataCluster.S3Worker.App/DataCluster.S3Worker.App.csproj`, `src/DataCluster.S3Worker.App/Program.cs`, `docker/s3worker/Dockerfile`, `src/tests/DataCluster.S3Worker.UnitTests/{DataCluster.S3Worker.UnitTests.csproj,ImageHarnessTests.cs}`; modify `src/DataCluster.slnx`, `src/tests/BranchImageTag.cs`, `src/tests/DataCluster.E2ePrepare/Program.cs`.
**Interfaces:** Consumes: `BranchImageTag.InputsFingerprint(string root, string service)`, `BranchImageTag.Current`, `Prepare.TryReuseOrTagFromBaseAsync`, `Prepare.BuildArgs` (существующие сигнатуры неизменны). Produces: проекты `DataCluster.S3Worker.Core`/`App` в solution, образ `datacluster/s3worker:<DC_IMAGE_TAG>` (дефолт `:dev`, харнесс собирает под тегом ветки `feat-s3worker-stage-8`) с Label `dc.image.inputs`, `GET /healthz` → 200 `"ok"`, `GET /metrics` → 200 Prometheus-текст.

- [ ] **Шаг 1 (красная фаза — названный тест).** Сначала создать минимальные `DataCluster.S3Worker.Core.csproj` и `DataCluster.S3Worker.App.csproj` по Шагу 2 **вместе с минимальным `Program.cs`** (код ниже, Шаг 2; `Microsoft.NET.Sdk.Web` задаёт `OutputType=Exe`, без `Program.cs` красная сборка упадёт с `CS5001` вместо ожидаемого `EXIT=0`), затем `DataCluster.S3Worker.UnitTests.csproj` (`Microsoft.NET.Sdk`, `Using Include="Xunit"`, `Using Include="FluentAssertions"`, пакеты `Microsoft.NET.Test.Sdk`, `xunit.v3`, `xunit.runner.visualstudio`, `coverlet.collector` как в `DataCluster.EtcdNode.UnitTests.csproj:9-21`, `<Compile Include="..\BranchImageTag.cs" Link="BranchImageTag.cs" />`, `<Compile Include="..\DataCluster.EtcdNode.IntegrationTests\Api\TestPki.cs" Link="Api\TestPki.cs" />`, `<ProjectReference>` на `..\..\DataCluster.S3Worker.Core\DataCluster.S3Worker.Core.csproj`, `..\..\DataCluster.S3Worker.App\DataCluster.S3Worker.App.csproj`, `..\..\DataCluster.Shared.Core\DataCluster.Shared.Core.csproj`, `..\..\DataCluster.Shared.Tls\DataCluster.Shared.Tls.csproj`) и `ImageHarnessTests.cs`:
  ```csharp
  using FluentAssertions;
  using Xunit;

  namespace DataCluster.S3Worker.UnitTests;

  public sealed class ImageHarnessTests
  {
      [Fact]
      public void S3Worker_Fingerprint_IsRegistered()
          => ((Action)(() => BranchImageTag.InputsFingerprint(BranchImageTag.Root, "s3worker")))
             .Should().NotThrow();

      [Fact]
      public void BranchTag_ForCurrentWorktree_IsFeatS3workerStage8()
          => BranchImageTag.Current.Should().Be("feat-s3worker-stage-8");
  }
  ```
  Команды (раздельно):
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo > /tmp/datacluster-stage8-checks/t2-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t2-red-build.log` → `EXIT=0`;
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/t2-red-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t2-red-test.log` → **FAIL** `Failed: 1, Passed: 1, Skipped: 0, Total: 2`; причина: в `src/tests/BranchImageTag.cs:126` `Inputs.TryGetValue("s3worker", ...)` даёт `false`, исключение `System.ApplicationException: unknown local image service 's3worker'` (in `ImageHarnessTests.S3Worker_Fingerprint_IsRegistered`).
- [ ] **Шаг 2 (минимальная зелёная реализация).** В `src/tests/BranchImageTag.cs` в словарь `Inputs` добавить:
  ```csharp
  ["s3worker"] = (
      ["src/DataCluster.S3Worker.App", "src/DataCluster.S3Worker.Core", "docker/s3worker"],
      ["src/DataCluster.S3Worker.App/DataCluster.S3Worker.App.csproj"],
      "docker/s3worker/Dockerfile"),
  ```
  и поправить комментарии «трёх» → «четырёх». В `src/tests/DataCluster.E2ePrepare/Program.cs:50-56` заменить «3 local images» на «4 local images», добавить `await Prepare.EnsureS3WorkerImageAsync(root, tag, baseTag, ct);` и метод по образцу `EnsureEtcdNodeImageAsync` (`:95-132`) с `service="s3worker"`, `repository="datacluster/s3worker"`, publish `-r <rid> --self-contained -o artifacts/e2e/s3worker`, `BuildArgs(root, "docker/s3worker/Dockerfile", "S3WORKER_PUBLISH_DIR=artifacts/e2e/s3worker", image, fingerprint)`. Создать `docker/s3worker/Dockerfile`:
  ```dockerfile
  FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/runtime:11.0
  ARG S3WORKER_PUBLISH_DIR=artifacts/e2e/s3worker
  COPY ${S3WORKER_PUBLISH_DIR} /opt/s3worker/
  RUN chmod +x /opt/s3worker/DataCluster.S3Worker.App
  EXPOSE 8080
  ENTRYPOINT ["/opt/s3worker/DataCluster.S3Worker.App"]
  ```
  Уточнить созданные в Шаге 1 `DataCluster.S3Worker.Core.csproj` (`Microsoft.NET.Sdk`, `<ProjectReference Include="..\DataCluster.Shared.Core\DataCluster.Shared.Core.csproj" />` и `<ProjectReference Include="..\DataCluster.Shared.Tls\DataCluster.Shared.Tls.csproj" />` — `Shared.Core` на `Shared.Tls` не ссылается, а `S3WorkerEnv.cs`/`EtcdChannel3Client.cs` используют `TlsMaterial`/`TlsChain`) и `DataCluster.S3Worker.App.csproj` (`Microsoft.NET.Sdk.Web`, `ProjectReference` на Core, `Shared.Core`, `Shared.Metrics`, `Shared.Tls`; `InternalsVisibleTo Include="DataCluster.S3Worker.UnitTests"` и `"DataCluster.S3Worker.IntegrationTests"`; без `Shared.Etcd`); минимальный `Program.cs` создаётся в Шаге 1 со следующим содержимым (в Шаге 2 не пересоздаётся):
  ```csharp
  var builder = WebApplication.CreateBuilder(args);
  var app = builder.Build();
  app.MapGet("/healthz", () => Results.Text("ok", "text/plain"));
  app.MapGet("/metrics", () => Results.Text("# TYPE s3worker_up gauge\ns3worker_up 1\n", "text/plain; version=0.0.4"));
  await app.RunAsync();
  ```
  В `src/DataCluster.slnx` аддитивно добавить `<Folder Name="/s3worker/">` с двумя проектами и строку тест-проекта в `/tests/`.
- [ ] **Шаг 3 (зелёная фаза — проверки).** Сборка и тесты ОТДЕЛЬНЫМИ командами:
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage8-checks/t2-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t2-build.log` → `EXIT=0`, `0 Warning(s), 0 Error(s)`;
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/t2-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t2-test.log` → `Passed: 2, Failed: 0, Skipped: 0, Total: 2`;
  `grep -c '"s3worker"' src/tests/BranchImageTag.cs` → `1`; `grep -c 'EnsureS3WorkerImageAsync' src/tests/DataCluster.E2ePrepare/Program.cs` → `2`; `grep -n 'COPY src/\|FROM .*sdk' docker/s3worker/Dockerfile` → пусто (`EXIT=1`); `grep -n 'Shared.Etcd' src/DataCluster.S3Worker.App/DataCluster.S3Worker.App.csproj src/DataCluster.S3Worker.Core/DataCluster.S3Worker.Core.csproj` → пусто (`EXIT=1`).

**Критерии готовности:** 5 проверок Шага 3; `E2ePrepare` (Task 5 Шаг 0 / Task 6) печатает 4 образа.
**Негативные/граничные:** detached HEAD → `BranchImageTag.Current` fail-fast (унаследовано); неизвестный `service` → `ApplicationException`; отсутствие базового FROM-образа → отпечаток `null` → fail-safe `REBUILD` без Label.
**Риски и откат:** риск — перезапись чужого тега при параллельных worktree снимается тегом ветки (`m-branch-image-tag.md`); риск — `Shared.Etcd` случайно затянет etcd-клиент, проверяется grep’ом Шага 3. Откат: `git checkout -- src/DataCluster.slnx src/tests/BranchImageTag.cs src/tests/DataCluster.E2ePrepare/Program.cs` + удалить новые файлы Task 2.

### Task 3: Старт с клиентским сертом из env, получение серверного серта, mTLS-грань

**Files:** create `src/DataCluster.S3Worker.Core/S3WorkerEnv.cs`, `src/DataCluster.S3Worker.Core/EtcdChannel3Client.cs`, `src/DataCluster.S3Worker.App/AdminPanelCnMiddleware.cs`, `src/DataCluster.S3Worker.App/WorkerStartup.cs`, `src/tests/DataCluster.S3Worker.UnitTests/{S3WorkerEnvTests,AdminPanelCnMiddlewareTests,EtcdChannel3ClientTests}.cs`; modify `src/DataCluster.S3Worker.App/Program.cs`.
**Interfaces:** Consumes: `Result<T>` (`DataCluster.Shared.Core/Result.cs:131`), `TlsMaterial.LoadPemPair/LoadPem` (`Shared.Tls/TlsMaterial.cs:10,17`), `TlsChain.ValidateChain(X509Certificate?, X509Certificate2)` (`Shared.Tls/TlsChain.cs:11`), `ClientCertAuthOptions`/`ClientCertAuthMiddleware` (`Shared.Tls/ClientCertAuthMiddleware.cs:22,24`), `TestPki.GenerateCa/IssueCertificate` (`DataCluster.EtcdNode.IntegrationTests/Api/TestPki.cs:10,28`, подключается ссылкой в тест-проект). Produces: `S3WorkerOptions`, `EtcdChannel3Client.CreateHandler/CreateHttpClient/DiscoverAsync/RequestServerCertAsync`, `ServerCertPayload`, `DiscoveryNode`, `AdminPanelCnMiddleware`, `WorkerStartup.AcquireServerCertAsync`.

- [ ] **Шаг 1 (красная фаза — названные тесты).** Создать 3 файла тестов (все используют `DataCluster.S3Worker.Core` / `DataCluster.S3Worker.App`, `Xunit`, `FluentAssertions`, `DataCluster.EtcdNode.IntegrationTests.Api` для `TestPki`), например:
  ```csharp
  [Fact]
  public void MissingClientCert_FailsFast()
  {
      var result = S3WorkerEnv.Load(_ => null);
      result.IsSuccess.Should().BeFalse();
      result.Error!.Message.Should().Contain("S3WORKER_API__TLS__CLIENT_CERT");
  }
  ```
  Команды (раздельно):
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo > /tmp/datacluster-stage8-checks/t3-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t3-red-build.log` → **FAIL** `error CS0103: The name 'S3WorkerEnv' does not exist in the current context`, `error CS0246: The type or namespace name 'AdminPanelCnMiddleware' could not be found` и `error CS0246: The type or namespace name 'EtcdChannel3Client' could not be found` (`TestPki` уже подключён ссылкой в `DataCluster.S3Worker.UnitTests.csproj` из Task 2, поэтому `CS0246` на `TestPki` нет); тесты не запускаются до зелёной сборки.
- [ ] **Шаг 2 (минимальная реализация).** `S3WorkerEnv.Load(Func<string, string?> getenv)` → `Result<S3WorkerOptions>`: обязательны `S3WORKER_API__TLS__CLIENT_CERT`, `..._CLIENT_KEY`, `..._CLIENT_CA_PEM`; каждый PEM проверяется `TlsMaterial.LoadPemPair`/`LoadPem` до старта Kestrel (ошибка → `Result.Failed(new ApplicationException("S3WORKER_API__TLS__CLIENT_CERT/KEY/CA_PEM is required or invalid PEM"))`, без вывода значений); `S3W_ETCD_BACKUP_ACCESSKEY`/`..._SECRETKEY` — полупара → fail-fast `ApplicationException("S3W_ETCD_BACKUP_* half pair is not allowed")`; `S3WORKER_API__ETCD_NODES` (по умолчанию `https://etcd-seed:8080`, split `;`, только `https://` с хостом); `S3WORKER_API__INSTANCE` (по умолчанию `Environment.MachineName`, в docker — hostname контейнера); `S3WORKER_API__ADVERTISE_URL` (по умолчанию `https://<instance>:8080`). `EtcdChannel3Client.CreateHandler(S3WorkerOptions)` → `HttpClientHandler` с `ClientCertificates.Add(TlsMaterial.LoadPemPair(...))`, `ServerCertificateCustomValidationCallback = (_, cert, _, _) => TlsChain.ValidateChain(cert, TlsMaterial.LoadPem(options.ClientCaPem))`, `SslProtocols = SslProtocols.None`; `CreateHttpClient` задаёт `Timeout = TimeSpan.FromSeconds(10)`. `RequestServerCertAsync(HttpClient, string, string, CancellationToken)` POST `{"instance":"<id>"}` на `/api/s3worker/server-cert`, DTO `[JsonPropertyName("cert_pem")]`, `key_pem`, `ca_pem`, `updated_unix`; 400 → `Result.Failed(new ApplicationException("server-cert request rejected: 400"))`, 503 → `Result.Failed(new ApplicationException("server-cert unavailable: 503"))`, 200 + неполный JSON → `Result.Failed`; серт/ключ не логируются. `DiscoverAsync` перебирает стартовые URL, GET `/api/discovery/nodes`, разбирает массив `{"url","instance"}`, при полном отказе → `Result.Failed(new ApplicationException("discovery nodes unavailable"))`. `AdminPanelCnMiddleware` проверяет `CN` точным сравнением (`OrdinalIgnoreCase`) с `adminpanel` на `/api/*`: нет серта → 401, чужой CN → 403; `ClientCertAuthMiddleware` (401 по цепочке к `ca_pem`) ставится перед ним. `WorkerStartup.AcquireServerCertAsync` — цикл `DISCOVER_ETCD` → `REQUEST_SERVER_CERT` с тиком 5 с на `TimeProvider`, запрос серта сразу на каждый адрес из discovery до первого успеха; `Result` на успех с `ServerCertPayload`. В `Program.cs` (аддитивно): `S3WorkerEnv.Load` → fail-fast, `WorkerStartup.AcquireServerCertAsync` → `TlsMaterial.LoadPemPair(cert, key)` → `ConfigureKestrel(ListenAnyIP(8080, UseHttps(new HttpsConnectionAdapterOptions { ServerCertificate = ..., ClientCertificateMode = AllowCertificate })))` + `AllowAnyClientCertificate()`; DI `ClientCertAuthOptions(true, TlsMaterial.LoadPem(payload.CaPem))`, `TimeProvider.System`; `UseMiddleware<ClientCertAuthMiddleware>()`, `UseMiddleware<AdminPanelCnMiddleware>()`; `GET /api/config` возвращает `{"source":"env",...}` без TLS/секретов/endpoints; `/healthz`, `/metrics` остаются открытыми.
- [ ] **Шаг 3 (зелёная фаза — проверки).**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo > /tmp/datacluster-stage8-checks/t3-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t3-build.log` → `EXIT=0`, `0 Warning(s), 0 Error(s)`;
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/t3-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t3-test.log` → `Passed: 14` (2 из Task 2 + 12 новых), `Failed: 0, Skipped: 0, Total: 14`;
  `grep -n 'Shared.Etcd' src/DataCluster.S3Worker.Core/*.cs src/DataCluster.S3Worker.App/*.cs` → пусто (`EXIT=1`).

**Критерии готовности:** 12 названных тестов (5 `S3WorkerEnvTests`, 4 `AdminPanelCnMiddlewareTests`, 3 `EtcdChannel3ClientTests`) + зелёная сборка solution; `/api/s3worker/server-cert` вызывается с телом `{"instance":"<id>"}`; серверный серт не инжектируется в env и не логируется.
**Негативные/граничные:** отсутствие любого из трёх `S3WORKER_API__TLS__CLIENT_*`, битый PEM, полупара `S3W_ETCD_BACKUP_*`, URL без `https://`, 400/503/битый JSON от `server-cert`, пустой список discovery, чужой CN/чужая цепочка.
**Риски и откат:** риск — macOS ре-импорт `CreateFromPem` решается `TlsMaterial.LoadPemPair`; риск — утечка PEM в логи: проверяется ревью и тестом на отсутствие `"BEGIN "` в логгер-выводе. Откат: удалить 7 новых файлов Task 3, вернуть `Program.cs` к состоянию Tasks 2 (`git checkout -- src/DataCluster.S3Worker.App/Program.cs` не применим — файл новый, восстановить из коммита Task 2).

### Task 4: Клиент канала 3, heartbeat, лидерство, `/healthz` и `/metrics`

**Files:** create `src/DataCluster.S3Worker.Core/SettingsClient.cs`, `src/DataCluster.S3Worker.Core/LeaderElection.cs`, `src/DataCluster.S3Worker.App/HeartbeatLoop.cs`, `src/DataCluster.S3Worker.App/WorkerLoopsHostedService.cs`, `src/DataCluster.S3Worker.App/HealthState.cs`, `src/DataCluster.S3Worker.App/WorkerMetrics.cs`, `src/tests/DataCluster.S3Worker.UnitTests/{SettingsClientTests,HeartbeatLoopTests,LeaderElectionTests}.cs`; modify `src/DataCluster.S3Worker.App/Program.cs`.
**Interfaces:** Consumes: `Result<T>` (`Shared.Core/Result.cs:131`), `EtcdChannel3Client.CreateHttpClient`, `S3WorkerOptions`, `TimeProvider`. Produces: `SettingsItem`, `SettingsClient.{IsDomainKey,IsDomainPrefix,WriteBatchAsync,ReadAsync,DeleteAsync}`, `LeaderClaim`, `LeaderDecision`, `LeaderElection.EvaluateAsync`, `HeartbeatPayload`, `HeartbeatLoop.Build/SendAsync`, `HealthState`, `WorkerMetrics`.

- [ ] **Шаг 1 (красная фаза — названные тесты).** Создать 3 файла тестов с `HttpMessageHandler`-фейком (без сети), например:
  ```csharp
  [Fact]
  public async Task WriteBatch_EncodesBase64AndPostsAtomicBatch()
  {
      var handler = new CaptureHandler("{\"written\":1}");
      var http = new HttpClient(handler);
      var result = await SettingsClient.WriteBatchAsync(
          http, "https://etcd-seed:8080",
          [("/s3worker/leader", "{\"instance\":\"a\"}")], CancellationToken.None);
      result.IsSuccess.Should().BeTrue();
      result.Value.Should().Be(1);
      handler.Body.Should().Contain("eyJpbnN0YW5jZSI6ImEifQ==");
  }
  ```
  Команды (раздельно):
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo > /tmp/datacluster-stage8-checks/t4-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t4-red-build.log` → **FAIL** `error CS0103: The name 'SettingsClient' does not exist in the current context` (и `CS0103` для `LeaderElection`, `HeartbeatLoop`).
- [ ] **Шаг 2 (минимальная реализация).** `SettingsClient`: `IsDomainKey(k)` — ведущий `/`, строго внутри `/s3/clusters/` или `/s3worker/` (корень домена как ключ запрещён); `IsDomainPrefix(p)` — то же, корень допустим; `WriteBatchAsync` — непустой массив, валидация всех ключей до запроса, `{"items":[{"key":...,"value_b64":...}]}`, `Convert.ToBase64String(Encoding.UTF8.GetBytes(value))`, ответ `{"written":int}`; `ReadAsync` — непустой массив префиксов, `{"prefixes":[...]}` → `{"items":[{"key","value_b64","mod_revision","version"}]}`; `DeleteAsync` — `{"prefixes":[...]}` → `{"deleted":int}`; 400 → `Result.Failed`, 503 → `Result.Failed`, невалидный JSON → `Result.Failed`; доменную семантику значений не интерпретировать. `LeaderElection` (`/s3worker/leader`, TTL 15 с по `since_unix`): `Parse` читает `{"instance","since_unix"}`; `IsExpired(claim, nowUnix)` = `nowUnix - claim.SinceUnix > 15`; `ShouldClaim(instance, current, nowUnix)` = `current is null || current.Instance == instance || IsExpired(...)`; запасной tie-break по `instance` (`Ordinal`) **только при равных `since_unix`**; свежий чужой клэйм (`now - since_unix ≤ 15`) не вытесняется при любом `since_unix` претендента; `EvaluateAsync(http, baseUrl, instance, nowUnix, ct)` читает ключ через `SettingsClient.ReadAsync` и при `ShouldClaim` записывает `{"instance","since_unix"}` через `WriteBatchAsync`, возвращая `Result<LeaderDecision>` (`Acquired`, `Renewed`, `Lost`, `Unavailable`); действие над доменом выполняется только после успешной повторной сверки прочитанного значения. `HeartbeatLoop.Build(instance, address, leaderClaim, clock)` валидирует непустой `instance`, абсолютный `https`-URL с хостом и `unix > 0`, иначе `Result.Failed(new ArgumentException(...))`; `SendAsync` POST `/api/s3worker/heartbeat` с `{"instance","address","leader_claim","unix"}` → `{"accepted":true}`, 400/503 → `Result.Failed`. `WorkerLoopsHostedService` (`BackgroundService`, `PeriodicTimer(TimeSpan.FromSeconds(5))`, `TimeProvider`): читает `S3WorkerOptions` и `HealthState`, на тике вызывает `LeaderElection.EvaluateAsync` по текущему baseUrl EtcdNode и `HeartbeatLoop.SendAsync` с `leader_claim = decision is Acquired or Renewed`, обновляет `HealthState` (секции `api-s3worker`, `mtls`, `leader`, `loops-alive`) и счётчики `WorkerMetrics` (`s3worker_api_operations_total`, `s3worker_leader_transitions_total`), отмена через `CancellationToken` доходит до HTTP. `Program.cs` (аддитивно): `AddSingleton<HealthState>`, `AddSingleton<WorkerMetrics>`, `AddHostedService<WorkerLoopsHostedService>`, `/healthz` → 200 JSON `{"status":"OK"|"Degraded", "sections":{"api-s3worker":...,"mtls":...,"leader":...,"loops-alive":...}}` (сетевое исключение пробы → `Degraded`, не 500), `/metrics` → Prometheus-текст со счётчиками `WorkerMetrics` (без секретов).
- [ ] **Шаг 3 (зелёная фаза — проверки).**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage8-checks/t4-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t4-build.log` → `EXIT=0`, `0 Warning(s), 0 Error(s)`;
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/t4-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t4-test.log` → `Passed: 28`, `Failed: 0, Skipped: 0, Total: 28`;
  `grep -n 'GetAsync\|PutAsync\|TxnAsync\|IEtcdGateway\|Shared.Etcd' src/DataCluster.S3Worker.Core/*.cs src/DataCluster.S3Worker.App/*.cs` → пусто (`EXIT=1`).

**Критерии готовности:** 14 названных тестов (5 `SettingsClientTests`, 4 `HeartbeatLoopTests`, 5 `LeaderElectionTests`), `/healthz` и `/metrics` отдают секции/счётчики, лидерство воркеров не читает `/etcd/leader` и не зависит от лидерства etcd.
**Негативные/граничные:** пустой массив `items`/`prefixes`, ключ `/settings/**`/`/workers/**`/`/etcd/**`, ключ без ведущего `/`, корень домена как ключ записи, 400/503/битый JSON, «никто не живёт» → `NO_LEADER`, просроченный `since_unix > 15`, равные `since_unix` у двух претендентов, `address` без `https://`, отсутствие серта на `/api/*` (401) и чужой CN (403) сохраняются.
**Риски и откат:** риск — расхождение с pg lease-семантикой без lease-примитивов в канале 3; обнаружение — Task 1 канон + 5 тестов `LeaderElectionTests` + Task 5; риск — часы воркера и EtcdNode для `unix`/`since_unix`: канонную формулу `now - unix` не менять, в тестах фиксированный `TimeProvider`. Откат: удалить 10 новых файлов Task 4, вернуть `Program.cs` к состоянию Task 3.

### Task 5: Интеграционная серия `DataCluster.S3Worker.IntegrationTests` (живой mTLS-контур)

**Files:** create `src/tests/DataCluster.S3Worker.IntegrationTests/{DataCluster.S3Worker.IntegrationTests.csproj,FakeEtcdNodeMtlsServer.cs,S3WorkerIntegrationEnvironment.cs,S3WorkerStartupMtlsTests.cs}`; modify `src/DataCluster.slnx` (аддитивно).
**Interfaces:** Consumes: `BranchImageTag.Image("datacluster/s3worker")`, `TestPki.GenerateCa/IssueCertificate` (`<Compile Include="..\DataCluster.EtcdNode.IntegrationTests\Api\TestPki.cs" Link="TestPki.cs" />`, namespace `DataCluster.EtcdNode.IntegrationTests.Api`), `TlsChain.ValidateChain`, `S3WorkerOptions` env-контракт. Produces: 6 интеграционных сценариев, подтверждающих старт, mTLS и канал 3 в docker.

- [ ] **Шаг 0 (сборка 4-го образа до интеграций; разрыв цикла Task 5 ↔ Task 6).**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage8-checks/t5-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t5-e2eprepare.log` → `EXIT=0`, `[PHASE] e2e-prepare: done in ... s — tests can be run`, `preparing 4 local images`, образ `datacluster/s3worker:feat-s3worker-stage-8` с Label `dc.image.inputs` готов до запуска сценариев.
- [ ] **Шаг 1 (красная фаза — названный тест).** Создать `src/tests/DataCluster.S3Worker.IntegrationTests/DataCluster.S3Worker.IntegrationTests.csproj` (`Microsoft.NET.Sdk`, `<Compile Include="..\BranchImageTag.cs" Link="BranchImageTag.cs" />`, `<Compile Include="..\DataCluster.EtcdNode.IntegrationTests\Api\TestPki.cs" Link="TestPki.cs" />`, `<FrameworkReference Include="Microsoft.AspNetCore.App" />`, `<ProjectReference>` на `DataCluster.S3Worker.Core` и `DataCluster.S3Worker.App` и `DataCluster.Shared.Tls`, пакет `Testcontainers` при использовании) и аддитивно добавить его в `src/DataCluster.slnx` в `/tests/`; затем создать `S3WorkerStartupMtlsTests.cs` с вызовом `await using var env = new S3WorkerIntegrationEnvironment();` и первым тестом `Startup_RequestsServerCert_AndServesHealthz`, не создавая ещё `S3WorkerIntegrationEnvironment.cs`. Команды (раздельно):
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.S3Worker.IntegrationTests -c Release --nologo > /tmp/datacluster-stage8-checks/t5-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t5-red-build.log` → **FAIL** `error CS0246: The type or namespace name 'S3WorkerIntegrationEnvironment' could not be found (are you missing a using directive or an assembly reference?)` (`S3WorkerStartupMtlsTests.cs`, в `Startup_RequestsServerCert_AndServesHealthz`).
- [ ] **Шаг 2 (минимальный харнесс и 6 сценариев).** `FakeEtcdNodeMtlsServer`: in-process Kestrel на динамическом порту (`ListenAnyIP(0, ...)` + `app.Urls.First()`, не `ListenLocalhost`), `HttpsConnectionAdapterOptions` с `ClientCertificateMode.AllowCertificate` (как `TlsEndpoints.cs:76`, чтобы `GET /api/discovery/nodes` оставался открытым) и 3-параметровой лямбдой `ClientCertificateValidation = (cert, _, _) => cert is not null && TlsChain.ValidateChain(cert, ca)` по образцу `FakeEtcdNodeAgent.cs:85-86` (без `AllowAnyClientCertificate()`, который перезаписал бы проверку цепочки); проверка CN `s3worker` выполняется в обработчиках `/api/s3worker/*`; routes: `GET /api/discovery/nodes` (открытый, возвращает `[{"url":"<fakeUrl>","instance":"fake-etcd"}]`, где `<fakeUrl>` = `https://host.docker.internal:<port>`), `POST /api/s3worker/server-cert` (проверяет CN `s3worker` и тело `{"instance"}`, отдаёт 4 поля `cert_pem`/`key_pem`/`ca_pem`/`updated_unix` с сертом для имени контейнера `s3worker-<guid>`), `POST /api/s3worker/settings` ( требует CN `s3worker`, валидирует домены `/s3/clusters/`, `/s3worker/`, записывает в словарь, отдаёт `{"written":N}`), `POST /api/s3worker/settings/read` (префиксный поиск, порядок `Ordinal`, `{"items":[...]}`), `POST /api/s3worker/settings/delete` (`{"deleted":N}`), `POST /api/s3worker/heartbeat` (записывает последнюю отметку, отдаёт `{"accepted":true}`). `S3WorkerIntegrationEnvironment` (`IAsyncDisposable`): GUID `<guid>` = 8 hex, генерирует CA + клиентские серты `s3worker`/`adminpanel`/`intruder` + серверный серт `s3worker-<guid>` + серт фейка `host.docker.internal` (SAN покрывает `host.docker.internal` и `localhost`); стартует фейк; поднимает контейнер из `BranchImageTag.Image("datacluster/s3worker")` командой `docker run -d --name s3worker-<guid> --label datacluster.test.run=<guid> --add-host=host.docker.internal:host-gateway -p 127.0.0.1::8080` (`--add-host` для Linux, где имя не резолвится) с env `S3WORKER_API__TLS__CLIENT_CERT/KEY/CA_PEM`, `S3WORKER_API__ETCD_NODES=https://host.docker.internal:<port>`, `S3WORKER_API__INSTANCE=s3worker-<guid>`, `S3WORKER_API__ADVERTISE_URL=https://s3worker-<guid>:8080`, `S3W_ETCD_BACKUP_ACCESSKEY=test`, `S3W_ETCD_BACKUP_SECRETKEY=test`; читает фактический динамический host-порт через `docker port` (без литералов), ждёт `/healthz` 200 ≤ 30 с (poll 250 мс); в teardown **ДО удаления** снимает `docker logs` и `docker inspect` в `/tmp/datacluster-s3worker-it-<guid>/`, удаляет только свой контейнер по имени и метке, останавливает фейк, ассертит пустоту `docker ps -aq --filter label=datacluster.test.run=<guid>`; при падении теста контейнер сохраняется для разбора. 6 тестов: `Startup_RequestsServerCert_AndServesHealthz`, `Metrics_IsOpenAndContainsWorkerCounters`, `ApiWithoutClientCert_Returns401`, `ApiWithAdminpanelCn_Returns200`, `ApiWithForeignCn_Returns403`, `HeartbeatAndLeaderClaim_WriteThroughChannel3`.
- [ ] **Шаг 3 (зелёная фаза — проверки; после Шага 0 и Шага 2).**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage8-checks/t5-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t5-build.log` → `EXIT=0`, `0 Warning(s), 0 Error(s)`;
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.S3Worker.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/t5-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/t5-test.log` → `Passed: 6, Failed: 0, Skipped: 0, Total: 6`;
  `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/DataCluster.S3Worker.IntegrationTests/` → пусто (`EXIT=1`).

**Критерии готовности:** 6 зелёных сценариев + ассерт чистоты own-only + телеметрия `/tmp/datacluster-s3worker-it-<guid>/` (логи/inspect до удаления); `/api/config` с CN `adminpanel` → 200, без серта → 401, чужой CN → 403; heartbeat и `/s3worker/leader` записаны через канал 3.
**Негативные/граничные:** битый PEM из env (fail-fast старта, контейнер не поднимает `/healthz`), полупара `S3W_ETCD_BACKUP_*`, 503 от фейка (воркер повторяет), чужой CN на `/api/*`, запрос без серта на `/api/*`, динамический хост-порт.
**Риски и откат:** риск — `host.docker.internal` не резолвится из контейнера: снимается `ListenAnyIP(0, ...)` на фейке + `--add-host=host.docker.internal:host-gateway` в `docker run` и SAN-покрытием серта фейка, динамический порт без хардкода; риск — дата-зависимый сертификат (`TestPki` выпускает `NotBefore = UtcNow - 1 day`, не зависит от 2025 года). Откат: удалить 4 новых файла Task 5 и строку в `slnx`.

### Task 6: Гейты, телеметрия, зачистка и статические проверки

**Files:** только логи `/tmp/datacluster-stage8-checks/` и `/tmp/datacluster-*`, правок репозитория нет.
**Interfaces:** Consumes: все результаты Tasks 1–5.
**Предусловие:** лид задачи подтвердил слот для тяжёлых прогонов (один тяжёлый прогон в момент времени); `owns3:dev` для этого этапа не требуется (инстансы ownS3 — этапы 9–11).

- [ ] **Шаг 1 (Release-сборка — отдельная команда).**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage8-checks/gate-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-build.log` → `EXIT=0`, `Build succeeded. 0 Warning(s), 0 Error(s)`.
- [ ] **Шаг 2 (8 юнит-серий — отдельные команды, только `--no-build`).** Для `p` в `Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel S3Worker` по очереди:
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/gate-unit-$p.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-$p.log`
  → 8 × `EXIT=0`, `Failed: 0`, `Skipped` отсутствует; база `f9f0ed7` по `[Fact]`+`[InlineData]` и `stage-5/task7-gates.log:34` `82 / 92 / 128 / 28 / 698 / 186 / 169` = **1383**, ожидается **база + 28 = 1411** (`82 / 92 / 128 / 28 / 698 / 186 / 169 / 28`); при старте реализации записать фактическую базу `f9f0ed7` в лог и ожидать `база + 28`; `grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+28, Skipped:[[:space:]]+0, Total:[[:space:]]+28' /tmp/datacluster-stage8-checks/gate-unit-S3Worker.log` → `EXIT=0`.
- [ ] **Шаг 3 (`DataCluster.E2ePrepare` финальный гейт — отдельная команда; повтор Шага 0 Task 5).**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage8-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-e2eprepare.log` → `EXIT=0`, `[PHASE] e2e-prepare: done in ... s — tests can be run`, `preparing 4 local images`, 4 образа `datacluster/{etcdnode,startup-panel,adminpanel,s3worker}:feat-s3worker-stage-8` с Label `dc.image.inputs` (решение `REUSE` / `TAG-FROM-BASE` / `REBUILD` по каждому; при `REBUILD` образ `s3worker` пересобирается до финальных интеграций), publish на хосте, без `COPY src/`, без push в registry.
- [ ] **Шаг 4 (3 интеграционные серии — отдельные команды, `--no-build`, по одной в момент времени).**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/gate-int-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-int-adminpanel.log` → `EXIT=0`, `Passed: 16, Failed: 0, Skipped: 0, Total: 16`;
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/gate-int-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-int-etcdnode.log` → допустимый исход: `Passed: 121, Failed: 0, Skipped: 0, Total: 121` (`EXIT=0`) **либо** `120 + 1 известный дата-зависимый фейл` `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite` (`SettingsFromEtcdTests.cs:553`, `ApiTlsCertificateFactory.cs:80`: `ArgumentException: The requested notBefore value (29.08.2025 23:35:00) is earlier than issuerCertificate.NotBefore`) при отсутствии новых фейлов; в последнем случае обязательно зафиксировать тест, команду, коммит, точную ошибку и артефакты `/tmp/datacluster-*` и признать этап принятым (фейл вне области этапа, не чинить и не перезапускать без согласия);
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.S3Worker.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage8-checks/gate-int-s3worker.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-int-s3worker.log` → `EXIT=0`, `Passed: 6, Failed: 0, Skipped: 0, Total: 6`.
  После КАЖДОЙ серии: snapshot `docker ps -aq`, `docker volume ls -q`, `docker network ls -q` до/после → удаление только новых own-объектов → `diff -u` по трём спискам (`DIFF_ids_EXIT=0`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0`, пустой вывод); docker-логи/inspect снимаются в teardown ДО любого удаления; `[PHASE]` при фазе > 60 с; упавшие тесты НЕ перезапускаются до разбора логов; фейлы вне области этапа фиксируются отдельной задачей.
- [ ] **Шаг 5 (статические гейты и объём).**
  `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/ > /tmp/datacluster-stage8-checks/gate-skip.log 2>&1` → пусто (`EXIT=1`);
  `grep -rn 'DllImport\|LibraryImport' src/ --include='*.cs' > /tmp/datacluster-stage8-checks/gate-pinvoke.log 2>&1` → пусто (`EXIT=1`);
  `grep -rn 'IEtcdGateway\|/v3/kv/\|Shared.Etcd' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App > /tmp/datacluster-stage8-checks/gate-direct-etcd.log 2>&1` → пусто (`EXIT=1`);
  `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker/ > /tmp/datacluster-stage8-checks/gate-links.log 2>&1` → пусто (`EXIT=1`);
  `git diff --check` → пусто (`EXIT=0`); `git status --porcelain` → только файлы из §3.1–§3.2 + `docs/superpowers/2026-12-20-datacluster-s3worker/stage-8/`.

**Env и обходы (применяется к Шагам 1–4):** env-префикс при самой команде, не `export`:
`DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock <команда> > /tmp/datacluster-stage8-checks/<лог>.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/<лог>.log`.
Фактический `DOCKER_HOST` уточняется перед первым тяжёлым прогоном; при недоступности `192.168.0.1:5000`, `api.nuget.org`, Docker Hub/MCR или прав на каталоги — обход только через `/tmp` (`NuGet.offline.config` с `-p:RestoreConfigFile=... -p:NuGetAudit=false`, временный `DOCKER_CONFIG` с симлинком `cli-plugins`), без правок файлов репозитория, версий пакетов и подмены результата; факт и причину обхода записать в журнал. Все команды — в фоне, job id фиксируется, полный вывод в файл, `job_output` с `wait` ≤ 30 с; после старта в течение 15 с проверить старт тестов, далее каждые ≤ 2 мин проверять отсутствие зависаний; тест дольше 5 мин — онлайн-анализ логов без остановки и без увеличения таймаутов. Бюджеты не менять.

## 5. Негативные и граничные сценарии (покрытие Tasks 1–5)

| Сценарий | Ожидаемый результат | Тесты / задача |
|---|---|---|
| Нет `S3WORKER_API__TLS__CLIENT_CERT`/`KEY`/`CA_PEM` или битый PEM | fail-fast старта до Kestrel, без логов секретов | Task 3 `S3WorkerEnvTests` №1–3; Task 5 |
| Полупара `S3W_ETCD_BACKUP_ACCESSKEY`/`SECRETKEY` | fail-fast старта, сервис не поднимает `:8080` | Task 3 `S3WorkerEnvTests` №4; Task 5 |
| `S3WORKER_API__ETCD_NODES` с `http://` или без хоста | fail-fast конфигурации | Task 3 `S3WorkerEnvTests` №5 |
| `GET /api/discovery/nodes` недоступен на всех адресах | `Result.Failed("discovery nodes unavailable")`, repeat тиком 5 с | Task 3 `EtcdChannel3ClientTests`, `WorkerStartup` |
| `POST /api/s3worker/server-cert` → 400 / 503 / битый JSON | 400 — fail-fast; 503 — повтор в цикле; битый JSON — `Result.Failed`, невалидный серт не используется | Task 3 `EtcdChannel3ClientTests` №1–2; Task 5 |
| Запрос на `/api/*` без клиентского серта | 401 до обработчика | Task 3 `AdminPanelCnMiddlewareTests` №1; Task 5 №3 |
| Клиентский серт чужого CA на `/api/*` | 401 (`TlsChain.ValidateChain`) | Task 3 `ClientCertAuthMiddleware` (Shared.Tls); Task 5 |
| Валидный серт с CN `s3worker`/`intruder` на `/api/*` | 403; на `/api/admin-panel/*` допускается только `adminpanel` | Task 3 `AdminPanelCnMiddlewareTests` №3; Task 5 №5 |
| `/healthz`, `/metrics` без серта | 200, открытая грань | Task 3 `AdminPanelCnMiddlewareTests` №4; Task 5 №1–2 |
| `GET /api/config` с CN `adminpanel` | 200 `{"source":"env",...}`, без TLS/секретов/endpoints | Task 5 №4 |
| Любой другой `/api/admin-panel/*` (прикладные операции этапов 9–11) | 404 после проверки CN; не реализовывать | Task 3 `Program.cs` |
| Пустой `items`/`prefixes`, ключ без `/`, `/settings/**`, `/workers/**`, `/etcd/**`, корень домена как ключ записи | отказ до HTTP-запроса, `Result.Failed` | Task 4 `SettingsClientTests` №1–5 |
| 400 / 503 / невалидный JSON от `settings`, `settings/read`, `settings/delete`, `heartbeat` | `Result.Failed`, без частичных мутаций, повтор тиком | Task 4 `SettingsClientTests`, `HeartbeatLoopTests` |
| `address` heartbeat без `https://` или без хоста, пустой `instance`, `unix ≤ 0` | `Result.Failed(new ArgumentException(...))` | Task 4 `HeartbeatLoopTests` |
| Нет активного `/s3worker/leader`, `since_unix` старше 15 с, равные `since_unix` у двух инстансов | захват/перехват с повторной сверкой; tie-break по `instance` (`Ordinal`) только при равных `since_unix`, свежий чужой клэйм не вытесняется при любом `since_unix`; `leader_claim=true` только у держателя | Task 4 `LeaderElectionTests` №1–5 |
| Потеря канала 3 при удержании лидерства | `CLAIM_STALE`/`Unavailable`, `leader_claim=false`, `/healthz` → `Degraded` | Task 4 `LeaderElectionTests`, `HealthState` |
| Отказ docker-образа/registry при `E2ePrepare` | fail-safe `REBUILD`, `[PHASE]`-строка с отпечатком, обход только через `/tmp` | Task 2, Task 6 |

## 6. Гейты, команды и критерии готовности

Порядок и точные команды — **Task 6 Шаги 1–5**; краткая сводка измеримых критериев:

| Критерий | Команда | Ожидаемый результат |
|---|---|---|
| Канон до кода | `grep -rn '404/409\|обновляется этапом 4' arch/s3worker/`; `test -f arch/s3worker/processes/{i-worker-startup,j-worker-leader-election}.md` | пусто (`EXIT=1`); `EXIT=0`; `grep -c '^## [45]\.' arch/s3worker/processes/enums.md` → `2` |
| 4-й образ в харнессе | `grep -c '"s3worker"' src/tests/BranchImageTag.cs`; `grep -c 'EnsureS3WorkerImageAsync' src/tests/DataCluster.E2ePrepare/Program.cs` | `1`; `2` |
| Release-сборка | `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo` | `EXIT=0`, `0 Warning(s), 0 Error(s)` |
| 8 юнит-серий | 8 × `dotnet test src/tests/DataCluster.<p>.UnitTests -c Release --no-build --nologo` | 8 × `EXIT=0`, база `f9f0ed7` **1383** + 28 = **1411** (`82 / 92 / 128 / 28 / 698 / 186 / 169 / 28`; страховка: при старте записать фактическую базу и ожидать `база + 28`), `Failed: 0`, `Skipped` нет |
| `DataCluster.E2ePrepare` (до Task 5 и финально в Task 6) | `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` | `EXIT=0`, `[PHASE] e2e-prepare: done`, `preparing 4 local images`, 4 образа `datacluster/*:feat-s3worker-stage-8` |
| 3 интеграционные серии | 3 × `dotnet test src/tests/DataCluster.<p>.IntegrationTests -c Release --no-build --nologo` | `AdminPanel 16`, `EtcdNode 121` либо `120 + 1 известный дата-зависимый фейл` с фиксацией и отсутствием новых фейлов, `S3Worker 6`; `Skipped` нет |
| Изоляция / телеметрия | snapshot `docker ps -aq`/`volume ls -q`/`network ls -q` до/после каждой серии; `/tmp/datacluster-s3worker-it-<guid>/` | три пустых `diff`, docker-логи/inspect сняты ДО удаления, `[PHASE]` при фазе > 60 с |
| Гигиена | `git diff --check`; `git status --porcelain`; grep `Skip`/`DllImport`/`Shared.Etcd`/межветочных ссылок | `EXIT=0`; только файлы §3.1–§3.2 + `stage-8/`; 4 grep’а пустые (`EXIT=1`) |

## 7. Объём файлов, риски, откат, непроверенное

**Объём:** 28 новых файлов (Task 1 — 2, Task 2 — 6, Task 3 — 7, Task 4 — 9, Task 5 — 4) и 21 изменяемый (18 `arch/` = 13 `arch/s3worker/**` + 3 `arch/etcdnode/**` + 2 `arch/s3-clusters/**`, а также `src/DataCluster.slnx`, `src/tests/BranchImageTag.cs`, `src/tests/DataCluster.E2ePrepare/Program.cs`; расширение Task 1 на 7 процессных файлов `arch/s3worker/processes/{a,b,d,e,f,g,h}*.md` — по `lead-log.md:22` и `task1-canon.log:148-188`). Итого 49 файлов. Все пути из §3.1–§3.2 и согласованного расширения существуют на `f9f0ed7` либо явно создаются этапом; правок вне карты нет.

| Риск | Последствие | Обнаружение | Митигация / откат |
|---|---|---|---|
| Канон `arch/**` правится после начала кода | сломанный контракт (spec-first) | Task 1 Шаг 5 до Task 2 | Строгий порядок Tasks 1 → 2; откат Task 1 до кода |
| Случайная ссылка на `Shared.Etcd` / `IEtcdGateway` | прямое обращение к etcd, нарушение «EtcdNode — единственный клиент etcd» | Task 2/4/6 grep `Shared.Etcd` | Не добавлять `ProjectReference` на `Shared.Etcd`; откат правок |
| Утечка PEM в логи или `/api/config` | компрометация клиентского серта/ключа | Task 3/5 тесты, ревью кода | Не логировать PEM, `/api/config` без TLS/секретов, откат |
| Серверный серт выдаётся с чужим CN/SAN | панель не сможет подключиться по mTLS | Task 5 №1–4 | EtcdNode выпускает по `instance` = имени контейнера (`00-etcd-contract.md` §1); проверить SAN в тесте |
| `host.docker.internal` не резолвится из контейнера | старт не дождётся discovery | Task 5 первый прогон | `ListenAnyIP(0, ...)` на фейке + `--add-host=host.docker.internal:host-gateway` + SAN фейка; динамический порт |
| Коллизия тегов локальных образов между worktree | тест поднимет чужой образ `datacluster/s3worker` | `E2ePrepare` `[PHASE]` + `dc.image.inputs`, `docker image inspect` | Общий тег ветки `feat-s3worker-stage-8` через `DC_IMAGE_TAG` + отпечаток входов; пересборка при несовпадении |
| Дата-зависимый фейл `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite` (`SettingsFromEtcdTests.cs:553`, `ApiTlsCertificateFactory.cs:80`, зафиксирован в `lead-tasks/branch-image-tag.md:183`) | красная интеграционная серия EtcdNode вне области этапа | Task 6 Шаг 4 | Допустимый исход `120 + 1 известный фейл` при отсутствии новых фейлов; не чинить и не перезапускать без разбора логов; зафиксировать тест/команду/коммит/ошибку/артефакты как задачу вне области |
| Часовое расхождение воркера и EtcdNode для `unix`/`since_unix` | неверная давность отметки/лидерства | Task 4 `LeaderElectionTests` с фиксированным `TimeProvider` | Формулу `now - unix` канона не менять; в тестах запасы порогов |

**Откат этапа целиком:** `git checkout -- arch/s3worker/ arch/etcdnode/processes/m-branch-image-tag.md arch/etcdnode/11-workers.md arch/etcdnode/processes/enums.md arch/s3-clusters/01-transport.md arch/s3-clusters/08-coordination.md src/DataCluster.slnx src/tests/BranchImageTag.cs src/tests/DataCluster.E2ePrepare/Program.cs` и удалить все новые каталоги/файлы из §3.1 (кроме `stage-8/plan.md`); повторить Release-сборку и 7 исходных юнит-серий на `f9f0ed7`. Необратимых миграций, удаления данных, изменения бюджетов этап не выполняет.

**Не проверено на этапе планирования (выполняется при реализации/гейтах):**
- Сами сборки, юнит- и интеграционные прогоны, реальные счётчики `Passed`; доступность Docker daemon, `DOCKER_HOST`, registry `192.168.0.1:5000`, `api.nuget.org` и базового FROM-образа в этом worktree.
- Компиляция новых C#-сниппетов в реальном контексте и поведение mTLS/канала 3 в рантайме (подтверждается Tasks 3–5).
- Поведение `host.docker.internal` в тестовом контуре и фактический отпечаток `dc.image.inputs` для 4-го образа.
- Ревью плана, ревью кода и коммиты (выполняет лид по флоу).

## Чек-лист выполнения

- [ ] Task 1: канон `arch/s3worker/**` сверён, 2 новых процесса и таблицы §4–§5 енумов созданы до кода
- [ ] Task 2: каркас `DataCluster.S3Worker.{Core,App}`, `Dockerfile`, `slnx`, 4-й образ в `BranchImageTag`/`E2ePrepare` (2 юнита)
- [ ] Task 3: env клиентского серта, discovery, `POST /api/s3worker/server-cert`, mTLS `:8080`, CN `adminpanel`, `/healthz`, `/metrics` (12 юнитов)
- [ ] Task 4: клиент канала 3, heartbeat, лидерство без привязки к лидерству etcd, health/metrics (14 юнитов)
- [ ] Task 5: 6 интеграционных сценариев в docker с own-only зачисткой и телеметрией
- [ ] Task 6: гейты (Release, 8 юнит-серий, `E2ePrepare` 4 образа, 3 интеграционные серии), зачистка, статические проверки
