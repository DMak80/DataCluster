# План этапа 4 — AdminPanel (перенос/переименование/trim)

Задача: «DataCluster: админ-панель etcd-контура и управляемые сервисы EtcdNode».
Спека: `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md` (§6.1–§6.9,
§7, §8 этап 4). Канон: `arch/adminpanel/{README,01-architecture,02-etcd-contract,
03-panels}.md`, `arch/etcdnode/{00,07}.md`. Ветка/worktree:
`feat-datacluster-adminpanel` — `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/
feat-datacluster-adminpanel`. Дата: 2026-12-19.

Этап 4 — только код AdminPanel, SPA, тесты, docker-образ и подготовка образа
в `DataCluster.E2ePrepare`. Канон `arch/**` не правится. StartupPanel и EtcdNode
не правятся; допустимо только добавление нового шага подготовки в тестовый
проект `DataCluster.E2ePrepare` и связанная сборка нового образа.

## Правки по ревью

Отчёт `stage-4/review.md`: 15 пунктов — 3 критичных, 4 высоких, 7 средних,
1 низкая. Все пункты учтены без расширения границ этапа:

- **N1 (критично).** T1 создаёт минимальный компилируемый
  `DataCluster.AdminPanel.Api/Program.cs`; T7/T12 только изменяют его.
- **N2 (критично).** T4 строит снапшот без `AlertEngine` и
  `EtcdNodeHealthStore`; T5 и T9 подключают их отдельными шагами.
- **N3 (критично).** T16 публикует Api с linux-RID и `--self-contained`, как
  существующие шаги E2ePrepare.
- **N4 (высокая).** T15 фиксирует `WORKDIR` node-стадии и точный путь
  `/src/src/DataCluster.AdminPanel.Api/wwwroot`.
- **N5 (высокая).** `.dockerignore` исключает host `node_modules`/`dist`/
  сгенерированный `wwwroot`/`bin`/`obj`; production-образ ставит зависимости в
  контейнере.
- **N6 (высокая).** `Dockerfile.e2e` получает `WORKDIR /opt/adminpanel`.
- **N7 (высокая).** T16 использует `npm --prefix <root>/frontend`, абсолютный
  publish-путь и `NoMsBuildReuseEnv`.
- **N8 (средняя).** Один источник данных: `PanelSettingsSnapshot` — только
  auth/HTTPS/own mTLS; `EtcdSnapshot.WorkerCerts` — все проверяемые серты,
  `EtcdSnapshot.ServerClientCaPem` — единственный `client_ca_pem`.
- **N9 (средняя).** T13 проверяет `frontend/src`, не `src/frontend`.
- **N10 (средняя).** T14 использует отдельный etcd-контейнер на сценарий без
  фиктивного префикса и проверяет реально записанные канонические ключи.
- **N11 (средняя).** T17 ищет write-вызовы `PutAsync|DeleteAsync|TxnAsync` и
  `KeyOf(...)`, включая `/etcd/**`.
- **N12 (средняя).** §0.1 фиксирует отказ от `WorkerCertService` и
  `EtcdSnapshotKey`.
- **N13 (средняя).** T3/T6–T12/T14 называют первый красный тест и ожидаемое
  падение.
- **N14 (средняя).** `.gitignore` исключает `node_modules/`, `dist/` и
  сгенерированный `wwwroot`.
- **N15 (низкая).** Из T5/T12 убраны формулировки «при необходимости».

**Повторное ревью (N16–N24).** 9 пунктов: 0 критичных, 1 высокая (N16),
5 средних (N17–N21), 2 низких (N22–N23), 1 NIT (N24). N13 закрыт полностью
через N19. Все пункты учтены:

- **N16.** T15 получает `WORKDIR /app` до `COPY`; проверка — наличие DLL в
  образе.
- **N17.** T5 создаёт `IAlertEngine.cs` и `CoreModule.AddAdminPanelCore()`;
  T12 вызывает регистрацию до построения хоста. `KeyParseError` объявлен в
  `EtcdSnapshot.cs` (T2).
- **N18.** T9 явно меняет `SnapshotRefresher.cs` и
  `SnapshotRefresherTests.cs` под `IEtcdNodeHealthStore`.
- **N19.** T2/T5/T13 получают первый красный тест, причину и ожидаемое
  падение.
- **N20.** T14 получает каталог артефактов, `[PHASE]`-телеметрию и
  сохранение контейнера/ключей при падении.
- **N21.** T10/T13 добавляют `applyStatus` и бейдж «требуется перезапуск»
  на карточке `etcdnode`.
- **N22.** §0 больше не содержит условности про
  `Directory.Packages.props`.
- **N23.** `.gitignore` игнорирует только `node_modules`, `dist` и
  `wwwroot/assets`; `wwwroot/index.html` не игнорируется.
- **N24.** Тавтологичный тест T2 удалён; проверка PEM/ключей перенесена на
  сериализацию реальных DTO в T10.

**Третье ревью (N25–N34).** 10 пунктов: 0 критичных, 2 высоких (N25–N26),
6 средних (N27–N32), 2 низких (N33–N34), NIT — 0. N26–N34 закрыты, N25 —
остаточно N36:

- **N25.** §2 и риск T14 приведены к TESTS.md: успех — own-only teardown,
  падение — артефакты/контейнеры/сеть сохраняются до ручного разбора.
- **N26.** T17 grep ограничен `*.cs`/`*.ts(x)` и исключает
  `bin`/`obj`/`node_modules`.
- **N27.** T17 diff использует зафиксированный `BaseCommit` и исключает
  служебные `plan.md`/`review.md`.
- **N28.** T1 добавляет `Microsoft.NET.Test.Sdk` и
  `xunit.runner.visualstudio` в оба тестовых csproj.
- **N29.** T8 создаёт `IWorkerApiGateway.cs`; T12 регистрирует
  `IWorkerApiGateway -> WorkerApiGateway` singleton.
- **N30.** Попытка параметризовать имя клиента через
  `PanelSettingsSnapshot.ServiceName` отменена N38: канонический ключ —
  `/workers/api_tls/clients/adminpanel`.
- **N31.** Фильтры T4/T5/T9 включают `ServicesParserTests`/
  `SnapshotRefresherTests`, которые эти задачи создают или меняют.
- **N32.** T13 фиксирует login только с паролем и проверку отсутствия
  `username`.
- **N33.** T13 разделяет `PollingContext.tsx` и `pollingOptions.ts`.
- **N34.** Таблица §1 связывает страницы §6.2 с T13.

**Четвёртое ревью (N35–N40).** 6 пунктов: 1 критичный (N35), 1 высокая
(N36), 3 средних (N37–N39), 1 низкая (N40). N25 закрыт остатком N36:

- **N35.** Core получает `ProjectReference` на `DataCluster.Shared.Etcd`
  (и `Shared.Core`); T2/T5 собираются.
- **N36.** Успешный T14 teardown сначала делает range-ассерт по живому etcd,
  затем один раз удаляет контейнер, тома и сеть; failure сохраняет всё.
- **N37.** T12 явно регистрирует `IEtcdGateway`/HttpClient, `EtcdOptions` и
  `TimeProvider.System`.
- **N38.** Возвращён канонический
  `/workers/api_tls/clients/adminpanel`; `AdminPanel:ServiceName` удалён.
- **N39.** `ApiGuardIntegrationTests` перенесены в IntegrationTests с
  `WebApplicationFactory<Program>`.
- **N40.** T17 сам определяет непустой `BaseCommit` и проверяет его перед
  diff.

**Пятое ревью (N36/N25, N41–N44).** Открыто 5 пунктов: 1 критичный (N41),
3 высоких (N36, N42, N43), 1 средняя (N44), NIT — 0. Все закрыты:

- **N36.** T14 удаляет/ассертит только `OwnedObjects` фикстуры; range по etcd
  выполняется до удаления; предсуществующие сети/тома не трогаются.
- **N41.** `IWorkerApiGateway.SendToAsync(instanceId, ...)` адресует рестарт
  конкретному агенту; T11 использует его, T8 тестирует выбор/503.
- **N42.** `AuthIntegrationTests` используют тестовую
  `CookieSecurePolicy.Never`; production остаётся `Always`.
- **N43.** T12 регистрирует `WorkerApiOptions`, `WorkerTlsMaterial` и
  named `HttpClient` с `WorkerTlsHandler` для gateway/health poller.
- **N44.** Seed пишет ключ `/settings/services/adminpanel/api-client` со
  значением `true`; `WrittenKeys` хранит ключ без `=true`.

**Шестое ревью (N45–N46).** 2 пункта: 0 критичных, 0 высоких, 1 средняя
(N45), 1 низкая (N46), NIT — 0:

- **N45.** T13 dev-proxy целится в `https://localhost:7080`; `secure: false`
  указан только для самоподписанного dev-серта.
- **N46.** Unknown `/api/*` без сессии — 401 по default-deny; под валидной
  cookie — 404 ProblemDetails; T12/T14 синхронизированы.

**Код-ревью N12 (остаток).** Плановый перечень приведён к итоговому коду:
удалены `AlertsOptions`, `SendAllAsync` и `HostPortAllocator`; `alertRoutes`
выведен из целевого состава T13 как неиспользуемый.

Счётчики плана: задач по-прежнему 17 (T1–T17); объём — около 95–115
новых/изменённых файлов.

## 0. Цель, границы, критерий

**Цель этапа.** Реализовать по принятому канону:

1. `src/DataCluster.AdminPanel.{Api,Core,Etcd}`, `frontend/`, тестовые проекты
   `src/tests/DataCluster.AdminPanel.{UnitTests,IntegrationTests}`;
2. etcd-only снапшот и refresher по `/etcd/*`, `/settings/**` и
   `/workers/api_tls/**` (read-only);
3. auth по паролю с хэшем `$sha256$`, cookie-сессией, default-deny и
   rate-limit 5/60 с;
4. HTTPS-грань панели на `:8080`, без HTTP, с серверным сертом из etcd;
5. mTLS-грань к агентам EtcdNode, failover по живым `/etcd/api/*`, health-поллер
   и read-only проверку сертов;
6. четыре страницы SPA + login, polling 2/5/15/off;
7. образ `datacluster/adminpanel:dev` и artifact-only E2E-образ;
8. юнит- и интеграционные тесты без скипов.

**Входит:**

- новые проекты:
  - `src/DataCluster.AdminPanel.Api/**`;
  - `src/DataCluster.AdminPanel.Core/**`;
  - `src/DataCluster.AdminPanel.Etcd/**`;
  - `frontend/**`;
  - `src/tests/DataCluster.AdminPanel.UnitTests/**`;
  - `src/tests/DataCluster.AdminPanel.IntegrationTests/**`;
- solution:
  - `src/DataCluster.slnx` — добавить `/admin/` и два тестовых проекта в
    существующую `/tests/`;
- docker:
  - `docker/adminpanel/Dockerfile`;
  - `docker/adminpanel/Dockerfile.e2e`;
- подготовка E2E:
  - `src/tests/DataCluster.E2ePrepare/Program.cs` — только новый шаг
    `EnsureAdminPanelImageAsync`;
- инфраструктура сборочного контекста:
  - `.gitignore` — сгенерированные `frontend/node_modules`, `frontend/dist`,
    `src/DataCluster.AdminPanel.Api/wwwroot/assets`; `wwwroot/index.html`
    не игнорируется;
  - `.dockerignore` — host `node_modules`/`dist`/`bin`/`obj`;
- `src/Directory.Packages.props` не меняется: все нужные пакеты уже есть,
  новые пакеты не добавляются.

**Не входит:**

- `src/AdminPanel.Probes` и любые Patroni/SQL/S3/Kafka/Valkey/pg-домены;
- кластеры, шарды, HA, бэкапы PG, S3, Kafka, Valkey, события, reliability,
  SQL-пробы;
- правки `arch/**`, `AGENTS.md`, StartupPanel, EtcdNode;
- правка численных бюджетов и существующих таймаутов;
- пуш образа `datacluster/adminpanel:dev` в registry;
- реальный полный приёмочный прогон §7.3 — этап 5.

**Критерий достижения.** Release-сборка `src/DataCluster.slnx` зелёная; юниты
всех серий зелёные; интеграционные тесты AdminPanel зелёные с полным teardown;
`DataCluster.E2ePrepare` зелёный и собирает три образа
(`etcdnode`, `startup-panel`, `adminpanel`); production Dockerfile собирается;
SPA `npm ci`, `npm run typecheck`, `npm run build` зелёные; в новых исходниках
нет pg-доменов и write-операций в `/etcd/**` и `/workers/api_tls/**`;
skipped=0; `git status` после работы исполнителя чистый по его коммитам.

## 0.1. Решения по неоднозначностям

- `WorkJournalParser` и `WorkJournalInfo` не переносятся: канон
  `arch/adminpanel/01-architecture.md` §3 и `02-etcd-contract.md` §2/§4 явно
  исключает `/etcd/work` из панельного контракта. Формулировка §6.2 спеки
  рассматривается как унаследованный список pg; блокирующего расхождения с
  каноном нет, потому что план следует канону.
- `WorkerCertService` из pg не переносится: он содержит generate/PUT/DELETE
  сертов, запрещённые §6.7 и `arch/adminpanel/03-panels.md`. Его read-only
  функция проверки заменяется `CertificateCheckService` (T9), источник —
  только `EtcdSnapshot.WorkerCerts`.
- `EtcdSnapshotKey` не переносится: панель читает статус `/etcd/snapshots`, а
  грамматика имён объектов S3 относится к домену выгрузки EtcdNode, не к
  AdminPanel.
- Вместо двух отдельных эндпоинтов pg `GET /api/etcd/status` и
  `GET /api/etcd/domain` используется канонический один `GET /api/etcd`; внутри
  он проецирует и `EtcdStatus`, и `EtcdDomainInfo` из снапшота.
- Проверка сертов — не отдельный эндпоинт, а поле `certs` ответа
  `GET /api/workers`, как требует `arch/adminpanel/03-panels.md` §1.
- `/api/healthz` — открытый liveness-факт. `EtcdHealthCheck` не помечается
  тегом `live`; недоступность etcd не переводит healthz в неуспех, иначе
  healthcheck контейнера перестаёт быть фактом живости панели.
- В интеграционных тестах HTTP не вводится: auth/API-контракты проверяются
  через `TestServer`, а отдельный тест поднимает реальный Kestrel только по
  HTTPS на динамическом свободном порту.
- E2E-образ `datacluster/adminpanel:dev` собирается artifact-only. Production
  multi-stage Dockerfile собирается гейтом под вспомогательным тегом
  `datacluster/adminpanel:dev-prod-build`, чтобы не перетирать E2E-образ.
- Не переносятся метрики/OpenAPI/S3-клиенты/Kafka-клиенты/SQL-клиенты:
  DataCluster-канон их не описывает.

## 1. Таблица «пункт спеки/канона → задача»

| Пункт спеки/канона | Что покрывается | Задачи |
|---|---|---|
| §6.1; adminpanel README §2; 01 §2 | проекты, неймспейсы, solution, без `Probes` | T1, T12 |
| §6.2; adminpanel 01 §1–§3; 02 §2 | Core-модель, парсеры, Etcd-слой, страницы Login/Обзор/etcd/Воркеры/Алерты, trim pg-доменов | T2–T5, T10–T11, T13 |
| §6.3; adminpanel 02 §1–§5 | read-only etcd, метаданные, снапшот/refresher | T3, T4 |
| §6.4; adminpanel 01 §4 | password hash, cookie, default-deny, rate-limit | T6, T12 |
| §6.5; adminpanel 01 §5 | HTTPS 8080, no HTTP, healthcheck, no volumes | T7, T12, T15, T16 |
| §6.6; adminpanel 01 §6; etcdnode 07 | mTLS, discovery, failover, health | T8, T9 |
| §6.7; adminpanel 02 §6; etcdnode 07 §2 | config proxy, restart, effective config, certs | T9, T11 |
| §6.8; adminpanel 01 §9 | production Dockerfile, artifact-only E2E, локальный образ | T15, T16 |
| §6.9 | канон уже обновлён этапом 1; правки не требуются | — |
| §7.1 | юниты auth/hash/парсеров/снапшота/алертов/обрезки | T2–T13 |
| §7.2 | интеграции Testcontainers и HTTPS/mTLS | T14 |
| §7.4 | GUID, динамические порты, teardown, no skips | T14–T16, T17 |
| §8 этап 4 | Release, все юниты, E2ePrepare, интеграции, образ | T17 |

## 2. Правила исполнения

- До первой правки кода зафиксировать `BaseCommit=$(git rev-parse HEAD)`.
- `pg/` используется только на чтение как источник переносимого кода. В рабочем
  дереве DataCluster не создаются ссылки на `pg/`.
- Каждая содержательная задача начинается с юнитов: красная фаза — сначала
  компиляционная ошибка на новом типе/методе, затем падение первого
  поведенческого ассерта; зелёная фаза — минимальная реализация, оставляющая
  решение собираемым.
- Названия и структура файлов ниже — целевые. Не переименовывать по ходу без
  правки этого плана.
- `Nullable=enable`, `TreatWarningsAsErrors=true`, централизованные версии
  пакетов сохраняются. P/Invoke запрещён.
- Существующие бюджеты не меняются. Новый шаг E2ePrepare использует уже
  принятые в этом файле бюджеты publish/docker-build (`TimeSpan.FromMinutes(10)`
  для каждого внешнего процесса), не ужимая и не расширяя существующие шаги.
- Интеграционные тесты:
  - GUID `RunTag = dcadm-<guid>` во всех именах контейнеров/сетей;
  - etcd и любой контейнер стартуют с `assignRandomHostPort: true` или
    динамически выбранным свободным портом;
  - при успехе teardown выполняется в `finally`/`IAsyncDisposable`, чистит
    только собственные объекты фикстуры и ассертит их отсутствие; сети/тома,
    созданные до прогона (default/Testcontainers runner/dev-стенд), не
    удаляются;
  - при падении тест вызывает `fixture.MarkFailed()`: контейнеры, тома, сеть
    и артефакты сохраняются для разбора; `docker inspect`/`logs` и
    `README-cleanup.txt` снимаются до любого удаления;
  - удаление и ассерт отсутствия после падения — только после ручного анализа;
  - `Skip` запрещён.
- Docker-образы не пушатся. Внешние базовые образы берутся через
  `192.168.0.1:5000/...`.

## 3. Задачи

### T1. Каркас проектов и solution

**Цель.** Создать три сборки AdminPanel и два тестовых проекта с зависимостями,
ничего не ломая в существующем решении.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Core/DataCluster.AdminPanel.Core.csproj`;
- создать `src/DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj`;
- создать `src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj`;
- создать `src/DataCluster.AdminPanel.Api/Program.cs`;
- создать `src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj`;
- создать `src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj`;
- изменить `src/DataCluster.slnx`;
- изменить `.gitignore`;
- создать `.dockerignore`.

**Шаги.**

1. Core — `Microsoft.NET.Sdk`, ссылки на `DataCluster.Shared.Core` и
   `DataCluster.Shared.Etcd` (типы `EtcdMember`/`EtcdAlarm` в
   `EtcdStatus`), `InternalsVisibleTo` обоим тестовым проектам AdminPanel.
2. Etcd — ссылки на AdminPanel.Core, `DataCluster.Shared.Etcd`,
   `DataCluster.Shared.Tls`; пакеты `Microsoft.Extensions.Hosting.Abstractions`
   и `Microsoft.Extensions.Http`.
3. Api — `Microsoft.NET.Sdk.Web`, ссылки на AdminPanel.Core/Etcd и
   `DataCluster.Shared.Core`; без `AdminPanel.Probes`, `Shared.Metrics` и
   OpenAPI.
4. `Program.cs` — минимальный компилируемый host:
   `WebApplication.CreateBuilder(args)`, `app.Run()` и
   `public partial class Program;`. Позже T7/T12 изменяют только его
   композицию.
5. `.gitignore` — добавить `frontend/node_modules/`, `frontend/dist/`,
   `src/DataCluster.AdminPanel.Api/wwwroot/assets/`. Не игнорировать
   `wwwroot/index.html`.
6. `.dockerignore` — добавить `frontend/node_modules/`, `frontend/dist/`,
   `src/DataCluster.AdminPanel.Api/wwwroot/`, `**/bin/`, `**/obj/`.
   `artifacts/` не исключать: E2E-образы собираются из `artifacts/e2e/*`.
7. UnitTests — `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`,
   `xunit.v3`, `FluentAssertions`, ссылка на AdminPanel.Api/Etcd/Core.
8. IntegrationTests — `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`,
   `xunit.v3`, `FluentAssertions`, `Microsoft.AspNetCore.Mvc.Testing`,
   `Testcontainers`, ссылки на все три проекта.
   Версии берутся из `Directory.Packages.props`; новые версии не вводятся.
9. В `DataCluster.slnx` добавить `/admin/` с тремя проектами AdminPanel и два
   новых тестовых проекта в `/tests/`.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
```

Ожидается: сборка зелёная, в solution пять новых проектов, `AdminPanel.Probes`
отсутствует.

---

### T2. Trim-модель и парсеры etcd-домена

**Цель.** Перенести только DataCluster-домен: модель снапшота, парсеры
`/etcd/*`, `/etcd/api/*` и TLS-ключей.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Core/EtcdSnapshot.cs`;
- создать `src/DataCluster.AdminPanel.Core/EtcdStatus.cs`;
- создать `src/DataCluster.AdminPanel.Core/EtcdDomainInfo.cs`;
- создать `src/DataCluster.AdminPanel.Core/EtcdSnapshotExportInfo.cs`;
- создать `src/DataCluster.AdminPanel.Core/WorkerApiCert.cs`;
- создать `src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs`;
- создать `src/DataCluster.AdminPanel.Core/WorkerHealth.cs`;
- создать `src/DataCluster.AdminPanel.Core/Alert.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Parsing/JsonValues.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Parsing/EtcdDomainParser.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Parsing/EtcdSnapshotsParser.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerEndpointsParser.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerCertParser.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/{EtcdDomainParserTests,
  EtcdSnapshotsParserTests,WorkerEndpointsParserTests,WorkerCertParserTests}.cs`;
- создать тесты `src/tests/DataCluster.AdminPanel.UnitTests/CoreSnapshotTests.cs`.

**Шаги.**

1. Красная фаза: `EtcdDomainParserTests.Parses_Config_And_ManagedNodes` не
   компилируется (`CS0246: EtcdDomainParser/KeyParseError not found`). После
   компиляционной заглушки тест падает:
   `Domain.DeclaredNodes is null`, ожидалось `3`.
2. Модель — immutable records по `arch/adminpanel/02-etcd-contract.md` §4:
   `EtcdSnapshot(BuiltAtUtc, EtcdStatus, Domain, SnapshotExport, WorkerCerts,
   ApiClientServices, ServerClientCaPem, WorkerEndpoints, WorkerHealth, Alerts,
   ParseErrors)`. `ServerClientCaPem` — внутреннее поле для mTLS; в API/DTO не
   сериализуется. `KeyParseError` объявляется в `EtcdSnapshot.cs`.
3. `EtcdDomainParser.Parse` читает точечный `/etcd/config` и префикс
   `/etcd/nodes/*`; `nodes` и `created_unix` — JSON; `state`/`placed_on` —
   строки; битый JSON даёт `KeyParseError`, тик не роняет.
4. `EtcdSnapshotsParser.Parse` разбирает `/etcd/snapshots` только как статус
   DR-выгрузки. Грамматика объектов S3 и `EtcdSnapshotKey` не переносятся.
5. `WorkerEndpointsParser.Parse` разбирает живые `/etcd/api/<id>`
   (`url`, `instance`, `since_unix`, `cert_thumbprint`).
6. `WorkerCertParser.Parse`:
   - читает только `cert_pem`-метаданные публичных сертов;
   - собственный клиентский `key_pem` здесь не читается: он принадлежит
     runtime-снапшоту T3;
   - для серверного ключа дополнительно выделяет `client_ca_pem` во внутреннее
     поле снапшота `ServerClientCaPem`;
   - битый JSON/PEM даёт `KeyParseError`.
7. Отдельного теста на отсутствие полей в самом `WorkerApiCert` нет: проверка
   утечек PEM выполняется в T10 на сериализации реальных DTO.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~EtcdDomainParserTests|FullyQualifiedName~EtcdSnapshotsParserTests|FullyQualifiedName~WorkerEndpointsParserTests|FullyQualifiedName~WorkerCertParserTests|FullyQualifiedName~CoreSnapshotTests"
```

Ожидается: все новые тесты passed, 0 failed, 0 skipped.

---

### T3. Runtime-настройки панели: auth, HTTPS и own mTLS

**Цель.** Отдельный runtime-снапшот только для auth/HTTPS/own mTLS. Проверка
сертов и все публичные серты живут в `EtcdSnapshot` (T4).

**Файлы:**

- создать `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsSnapshot.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsParser.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsStore.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/EtcdOptions.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Settings/{PanelSettingsParserTests,
  PanelSettingsStoreTests,PanelSettingsRefresherTests}.cs`.

**Шаги.**

1. Красная фаза: `PanelSettingsParserTests.Parses_OwnClientCert_And_PanelTls`
   не компилируется (`CS0246: PanelSettingsParser not found`). После
   компиляционной заглушки падает с `ActualCertificate`/`OwnClientCertPem =
   null` вместо ожидаемой пары.
2. `PanelSettingsSnapshot` — immutable:
   - `Network`;
   - `PasswordHash`;
   - `PanelCertPem`, `PanelKeyPem`;
   - `OwnClientCertPem`, `OwnClientKeyPem`, `OwnClientUpdatedUnix`;
   - флаги `PasswordHashValid`, `NetworkValid`.
3. `PanelSettingsParser.Parse(...)` читает:
   - `/settings/docker/network`;
   - `/settings/adminpanel/auth/passwordHash`;
   - `/settings/adminpanel/tls/{cert,key}`;
   - `/workers/api_tls/clients/adminpanel` — только `cert_pem` + `key_pem` +
     `updated_unix` для mTLS панели.
   - `/workers/api_tls/etcdnode`, `/workers/api_tls/clients/*` и
     `/settings/services/**` здесь НЕ читаются.
4. `PanelSettingsStore.Replace` публикует новый снапшот атомарно. При отказе
   etcd старый снапшот не очищается.
5. `PanelSettingsRefresher` — `BackgroundService` с тиком
   `AdminPanel:Etcd:RefreshIntervalSeconds` (3 c). Он не пишет etcd и не
   обрабатывает `/etcd/work`.
6. Тесты:
   - парсинг auth/HTTPS и собственного client cert+key из
     `/workers/api_tls/clients/adminpanel`;
   - битые JSON/PEM → parse error, остальные ключи сохраняются;
   - отказ gateway не затирает предыдущий снапшот;
   - отсутствие сети/hash — `PasswordHashValid=false`, `NetworkValid=false`.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~PanelSettings"
```

Ожидается: новые тесты passed, 0 failed, 0 skipped.

---

### T4. Etcd-only снапшот и refresher

**Цель.** Один immutable снапшот домена с метаданными etcd, живыми агентами и
публичными сертами для проверки. На этом шаге `Alerts` и `WorkerHealth` пусты:
их владельцы подключаются в T5/T9, чтобы T4 оставался собираемым сам по себе.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Etcd/SnapshotStore.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/SnapshotBuilder.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Parsing/ServicesParser.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/EtcdHealthCheck.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/{SnapshotBuilderTests,
  SnapshotRefresherTests,SnapshotStoreTests}.cs`;
- создать тест
  `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/ServicesParserTests.cs`.

**Шаги.**

1. Красная фаза: `SnapshotRefresherTests.Reads_SeededDomain_And_BuildsSnapshot`
   не компилируется (`CS0246: SnapshotRefresher/ISnapshotStore not found`).
   После заглушки падает: `store.Current is null`, ожидался снапшот с
   `Domain.DeclaredNodes == 3`.
2. `SnapshotRefresher` на каждом тике:
   - `POST /v3/maintenance/status` на каждый endpoint;
   - `POST /v3/cluster/member/list` и `POST /v3/maintenance/alarm` на активный
     endpoint;
   - префиксы `/etcd/config`, `/etcd/nodes/*`, `/etcd/snapshots`, `/etcd/api/*`,
     `/workers/api_tls/etcdnode`, `/workers/api_tls/clients/*`,
     `/settings/services/**`;
   - строит `EtcdSnapshot` через `SnapshotBuilder`;
   - атомарно заменяет снапшот.
3. При полном совпадении KV и метаданных обновляются только штампы свежести.
   При отказе etcd предыдущий снапшот сохраняется, `ConsecutiveFailures`
   увеличивается, `BuiltAtUtc` не форсируется.
4. `EtcdHealthCheck` возвращает статус refresher, но не помечается `live`.
5. `WorkerCerts` содержит публичные метаданные серверного и клиентских сертов;
   `ServerClientCaPem` — внутреннее поле для mTLS; `ApiClientServices` — только
   имена из ключей `/settings/services/**/api-client` со значением `true`,
   разобранные
   `ServicesParser`. `Alerts = []`,
   `WorkerHealth = []`.
6. Тесты:
   - успешный тик строит канонический снапшот;
   - отказ одного endpoint даёт failover;
   - отказ всех endpoints сохраняет прежний снапшот;
   - битые ключи попадают в `ParseErrors`;
   - store заменяет снапшот атомарно;
   - T4 не требует типов T5/T9.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~SnapshotBuilderTests|FullyQualifiedName~SnapshotRefresherTests|FullyQualifiedName~SnapshotStoreTests|FullyQualifiedName~ServicesParserTests"
```

Ожидается: новые тесты passed, 0 failed, 0 skipped.

---

### T5. AlertEngine — ровно девять правил

**Цель.** Перенести только правила DataCluster-канона и запретить pg-правила.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Core/Alerting/IAlertEngine.cs`;
- создать `src/DataCluster.AdminPanel.Core/Alerting/AlertEngine.cs`;
- создать `src/DataCluster.AdminPanel.Core/CoreModule.cs`;
- создать каталог
  `src/DataCluster.AdminPanel.Core/Alerting/Rules/{EtcdUnreachableRule,
  EtcdNoQuorumRule,EtcdEndpointDownRule,EtcdAlarmRule,SnapshotStaleRule,
  EtcdSnapshotExportFailedRule,EtcdSnapshotExportStaleRule,
  WorkerApiUnreachableRule,WorkerUnhealthyRule}.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Alerting/{AlertEngineTests,
  AlertCatalogTests,EtcdUnreachableRuleTests,EtcdNoQuorumRuleTests,
  EtcdEndpointDownRuleTests,EtcdAlarmRuleTests,SnapshotStaleRuleTests,
  EtcdSnapshotExportFailedRuleTests,EtcdSnapshotExportStaleRuleTests,
  WorkerApiUnreachableRuleTests,WorkerUnhealthyRuleTests}.cs`;
- изменить `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` —
  подключить `IAlertEngine`.
- изменить
  `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs` —
  передавать stub `IAlertEngine`.

**Шаги.**

1. Красная фаза: `AlertCatalogTests.Exact_NineKinds` не компилируется
   (`CS0246: IAlertRule not found`). После заглушки падает:
   `Expected count 9 but found 0`.
2. `AlertEngine` переносится по pg: deterministic sort и `SinceUnix` по
   `Id` из прошлого снапшота.
3. `IAlertEngine`, `IAlertRule` и `AlertContext` объявляются в
   `Alerting/IAlertEngine.cs`. `CoreModule.AddAdminPanelCore` регистрирует
   `IAlertEngine` singleton и все девять `IAlertRule`; T12
   вызывает регистрацию до `SnapshotRefresher`, поэтому движок доступен в DI
   при построении хоста.
4. Правила:
   - `etcd-unreachable` — critical, `consecutiveFailures >= 2`;
   - `etcd-no-quorum` — critical;
   - `etcd-endpoint-down` — warning;
   - `etcd-alarm` — critical;
   - `snapshot-stale` — warning, 3×refresh;
   - `etcd-snapshot-export-failed` — critical;
   - `etcd-snapshot-export-stale` — warning, 1×`interval_min`;
   - `worker-api-unreachable` — critical, target `etcdnode`;
   - `worker-unhealthy` — warning, target `etcdnode`.
5. Удалить pg-ссылки из remedy-текстов; тексты адаптируются под DataCluster и
   `arch/adminpanel/03-panels.md`.
6. После T5 `SnapshotRefresher` получает `IAlertEngine` и заполняет
   `EtcdSnapshot.Alerts`; `WorkerHealth` остаётся пустым до T9. Тесты T4
   обновляются в этом же шаге под новый конструктор.
7. Тест-кейсы:
   - точный каталог `Kind`;
   - порог каждого правила;
   - target `etcdnode` у worker-алертов;
   - уникальность и сортировка;
   - сохранение `SinceUnix` по `Id`.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~Alerting|FullyQualifiedName~SnapshotRefresherTests"
```

Ожидается: тесты passed, 0 failed, 0 skipped.

---

### T6. Auth по паролю и rate-limit

**Цель.** Реализовать fail-closed авторизацию и фиксированный лимит логина.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Core/PasswordHasher.cs`;
- создать `src/DataCluster.AdminPanel.Api/Auth/{AuthOptions,AdminAuthenticator,
  AdminLoginService,LoginRateLimiter,MeQuery,AuthModule}.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Auth/{PasswordHashTests,
  AdminAuthenticatorTests,AdminLoginServiceTests,LoginRateLimiterTests}.cs`.

**Шаги.**

1. Красная фаза: `PasswordHashTests.Compute_MatchesCanonicalSha256` не
   компилируется (`CS0246: PasswordHasher not found`). После заглушки падает:
   ожидался `$sha256$<64 hex>`, получено `null`.
2. `PasswordHasher.Compute(password, network)` — `UTF8(password + network)`,
   hex lowercase, формат `$sha256$<64 hex>`.
3. `AdminAuthenticator`:
   - хэш и сеть берутся из `PanelSettingsStore`, не из конфигурации;
   - проверка constant-time;
   - отсутствующий/битый хэш или сеть — reject;
   - логин возможен только по паролю, username не существует.
4. `LoginRateLimiter` — fixed window 5/60 с на IP, лимит до проверки пароля,
   `Retry-After = 1..60`.
5. `AuthModule`:
   - cookie-схема, срок 8 ч, `Secure`, `HttpOnly`, `SameSite=Lax`;
   - login 204/401/429 + `Retry-After`;
   - logout 204;
   - `/api/auth/me` 200/401, тело — только факт сессии (`authenticated: true`);
   - редиректов нет, только 401.
6. Тесты:
   - верный/неверный пароль;
   - смена сети меняет хэш;
   - битый формат, пустой хэш, пустая сеть fail-closed;
   - 5 попыток разрешены, шестая 429;
   - после срабатывания лимита auth не вызывается.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~PasswordHashTests|FullyQualifiedName~AdminAuthenticatorTests|FullyQualifiedName~AdminLoginServiceTests|FullyQualifiedName~LoginRateLimiterTests"
```

Ожидается: тесты passed, 0 failed, 0 skipped.

---

### T7. HTTPS 8080 без HTTP

**Цель.** Поднять панель только по HTTPS, серверный серт — из etcd и обновляется
по тику.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Api/Https/{PanelTlsStore,PanelTlsLoader}.cs`;
- изменить существующий `src/DataCluster.AdminPanel.Api/Program.cs` — расширить
  host-builder HTTPS-конфигурацией;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Https/{PanelTlsStoreTests,
  PanelTlsLoaderTests}.cs`.

**Шаги.**

1. Красная фаза: `PanelTlsLoaderTests.Loads_ValidPemPair` не компилируется
   (`CS0246: PanelTlsLoader not found`). После заглушки падает:
   `ActiveCertificate is null`, ожидался серт с отпечатком тестовой пары.
2. `PanelTlsLoader` читает cert/key из `PanelSettingsStore.Current`, парсит
   PEM-пару через `DataCluster.Shared.Tls.TlsMaterial.LoadPemPair`.
3. `PanelTlsStore` публикует `X509Certificate2` и fingerprint; повторная загрузка
   выполняется при изменении материала, а не по значению обновления etcd.
4. Kestrel конфигурируется через `ServerCertificateSelector`; HTTP-слушателя нет.
   Пока валидного серта нет, панель не готова к HTTPS-рукопожатию и healthcheck
   не проходит.
5. Никаких `AllowHttp`, томов и локальных файлов. Тестовый серт создаётся в
   памяти теста.
6. Тесты:
   - корректная пара загружается;
   - битый cert/key не публикуется;
   - смена материала меняет активный сертификат;
   - старый материал не возвращается.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~PanelTlsStoreTests|FullyQualifiedName~PanelTlsLoaderTests"
```

Ожидается: тесты passed, 0 failed, 0 skipped.

---

### T8. mTLS-клиент к агентам EtcdNode

**Цель.** Исходящие вызовы агентов идут с клиентским сертом панели и доверием
`client_ca_pem`, с перечитыванием по `updated_unix`.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Workers/IWorkerApiGateway.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiGateway.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Workers/WorkerApiOptions.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Workers/WorkerNames.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Workers/{WorkerTlsHandlerTests,
  WorkerApiGatewayTests}.cs`.

**Шаги.**

1. Красная фаза: `WorkerTlsHandlerTests.Applies_ClientCert_And_ServerCa` не
   компилируется (`CS0246: WorkerTlsHandler not found`). После заглушки падает:
   `SslOptions.ClientCertificates` пуст, ожидался клиентский серт панели.
2. `WorkerTlsMaterial` держит только `X509Certificate2` клиента панели;
   входной ключ обновления — `OwnClientUpdatedUnix` из
   `/workers/api_tls/clients/adminpanel`.
3. `WorkerTlsHandler` создаёт `SocketsHttpHandler`:
   - client certificate = материал панели;
   - remote certificate validation = цепочка к `EtcdSnapshot.ServerClientCaPem`
     (единственный источник `client_ca_pem`, выделенный T4 из
     `/workers/api_tls/etcdnode`);
   - при смене `updated_unix` пересоздаёт активный handler; старый disposal
     безопасен после текущих запросов.
4. `IWorkerApiGateway` объявляет:
   `SendAsync` для failover и `SendToAsync(string instanceId, HttpMethod method,
   string path, object? body, string? requestedBy, CancellationToken ct)` для
   точного instance. `WorkerApiGateway` реализует интерфейс, принимает только
   `etcdnode`, берёт endpoints из `ISnapshotStore`;
   `SendToAsync` выбирает endpoint по `InstanceId`, не делает failover и
   возвращает 503 при отсутствии instance; `SendAsync` работает как раньше:
   - любой ответ агента — результат с HTTP-кодом;
   - сеть/таймаут — следующий endpoint;
   - нет живых/все недоступны — `WorkerApiUnavailableException` → 503.
5. Env-секреты клиента не читаются. Panel не вызывает etcd-put и не отправляет
   запросы на `/workers/*` как HTTP-агенту.
6. Тесты:
   - валидный client cert и CA применяются;
   - `SendToAsync` вызывает только выбранный instance;
   - `SendToAsync` с неизвестным instance — 503;
   - обновление `updated_unix` меняет материал;
   - отсутствие материала даёт явно неавторизованный/failed handler, а не
     HTTP-фоллбек;
   - failover и 503 при пустом списке.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~WorkerTlsHandlerTests|FullyQualifiedName~WorkerApiGatewayTests"
```

Ожидается: тесты passed, 0 failed, 0 skipped.

---

### T9. Health-поллер и read-only проверка сертов

**Цель.** Обновлять health агентов и вычислять green/red статусы сертов.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Etcd/Workers/WorkerHealthPoller.cs`;
- создать `src/DataCluster.AdminPanel.Etcd/Workers/EtcdNodeHealthStore.cs`;
- создать `src/DataCluster.AdminPanel.Api/Certs/CertificateCheckService.cs`;
- создать DTO `src/DataCluster.AdminPanel.Core/CertCheck.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Workers/{WorkerHealthPollerTests,
  EtcdNodeHealthStoreTests}.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Certs/CertificateCheckServiceTests.cs`;
- изменить `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs`;
- изменить
  `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs` —
  передавать stub `IEtcdNodeHealthStore` и проверять внесение `WorkerHealth`.

**Шаги.**

1. Красная фаза: `CertificateCheckServiceTests.Missing_ClientCert_IsRed` не
   компилируется (`CS0246: CertificateCheckService not found`). После заглушки
   падает: ожидался `Red`, получен `null`.
2. `WorkerHealthPoller` — фоновый цикл с интервалом
   `AdminPanel:Workers:HealthIntervalSec` (15 c):
   - берёт живые `/etcd/api/*` из снапшота;
   - берёт `IHttpClientFactory`-клиент `WorkerApiGateway.HttpClientName`
     с `WorkerTlsHandler`;
   - вызывает `GET /healthz` через этот mTLS-клиент;
   - 200 → healthy, 503 → degraded, сеть/таймаут → unreachable;
   - пишет результат в `EtcdNodeHealthStore`.
3. `CertificateCheckService` вычисляет публичные проверки ТОЛЬКО по
   `EtcdSnapshot.WorkerCerts` и `EtcdSnapshot.ApiClientServices`:
   - валидность серверного `/workers/api_tls/etcdnode`;
   - для каждого имени `ApiClientServices` наличие и валидность
     `/workers/api_tls/clients/<name>`;
   - не истёк, EKU `clientAuth` у клиентских, `serverAuth` у серверного,
     цепочка к `ServerClientCaPem`;
   - отдельный флаг собственного ключа читается из
     `PanelSettingsStore.Current` для канонического
     `/workers/api_tls/clients/adminpanel`.
4. `SnapshotRefresher` получает `IEtcdNodeHealthStore` и вносит health в
   `EtcdSnapshot.WorkerHealth`; до T9 использовался пустой список. Тесты T4
   обновляются в этом же шаге под новый конструктор.
5. Панель не предлагает и не выполняет выпуск/загрузку/удаление. Методов write
   в `/workers/api_tls/**` в AdminPanel нет.
6. Тесты:
   - изоляция сценария обеспечивается отдельным etcd-контейнером,
     имя клиента — каноническое `adminpanel`;
   - valid cert → green;
   - expired/broken/missing/нет EKU/нет цепочки → red;
   - серверный серт и клиентские проверки не смешиваются;
   - health 200/503/network.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~WorkerHealthPollerTests|FullyQualifiedName~EtcdNodeHealthStoreTests|FullyQualifiedName~CertificateCheckServiceTests|FullyQualifiedName~SnapshotRefresherTests"
```

Ожидается: тесты passed, 0 failed, 0 skipped.

---

### T10. Inspection API

**Цель.** Открыть только канонические read-only эндпоинты.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Api/Inspection/{OverviewQuery,EtcdQuery,
  WorkersQuery,AlertsQuery,InspectionModule}.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Inspection/{OverviewMapperTests,
  EtcdMapperTests,WorkersMapperTests,AlertsMapperTests}.cs`;
- создать тест
  `src/tests/DataCluster.AdminPanel.UnitTests/Inspection/WorkersDtoSerializationTests.cs`.

**Шаги.**

1. Красная фаза: `OverviewMapperTests.Maps_EtcdOnlySnapshot` не компилируется
   (`CS0246: OverviewQuery/Mapper not found`). После заглушки падает:
   `actual is null`, ожидался DTO с `DeclaredNodes == 3`.
2. Все handler читают только `ISnapshotStore.Current` и не ходят в etcd на
   пользовательский запрос.
3. `GET /api/overview` возвращает health etcd, N, managed nodes, leader,
   export status, health агентов, алерты.
4. `GET /api/etcd` возвращает endpoints, member list, alarms, declaration,
   managed nodes и snapshots export.
5. `GET /api/workers` возвращает только `etcdnode`: endpoints, health, целевой
   серт, эффективный client список, поле `certs` из
   `CertificateCheckService` и `applyStatus` для каждого endpoint:
   `pending-restart`, если `WorkerEndpoint.CertThumbprint` не совпадает с
   `WorkerApiCert.Thumbprint` целевого серта; `applied` при совпадении;
   `unknown`, если `CertThumbprint` отсутствует.
6. `GET /api/alerts` возвращает алерты с фильтрами `severity`/`kind`.
7. DTO не содержат PEM/ключей; метаданные сертов — только публичные поля.
   `WorkersDtoSerializationTests` сериализует реальные ответы `/api/workers`,
   `/api/overview` и проверяет отсутствие `key_pem`, `client_ca_key_pem`,
   `ServerClientCaPem`, `OwnClientKeyPem` и PEM-маркеров.
8. Тесты:
   - пустой/`null` снапшот — безопасные пустые DTO;
   - leader в member list определяется по `EtcdStatus`;
   - только `etcdnode`;
   - `certs` читается из service checker;
   - `applyStatus` различает applied/pending-restart;
   - PEM отсутствует в сериализованных DTO.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~OverviewMapperTests|FullyQualifiedName~EtcdMapperTests|FullyQualifiedName~WorkersMapperTests|FullyQualifiedName~AlertsMapperTests|FullyQualifiedName~WorkersDtoSerializationTests"
```

Ожидается: тесты passed, 0 failed, 0 skipped.

---

### T11. Мутации через агентов

**Цель.** Сделать только три канонических прокси-действия.

**Файлы:**

- создать `src/DataCluster.AdminPanel.Api/Operations/{EtcdConfigCommands,
  WorkerCommands,OperationsModule}.cs`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Operations/{EtcdConfigCommandsTests,
  WorkerCommandsTests}.cs`.

**Шаги.**

1. Красная фаза: `EtcdConfigCommandsTests.ValidNodes_ProxiesToAgent` не
   компилируется (`CS0246: EtcdConfigCommands not found`). После заглушки
   падает: `gateway.Calls == 0`, ожидался один `PUT /api/etcd/config`.
2. `PUT /api/etcd/config`:
   - body `{"nodes":N}`;
   - панель дублирует UX-валидацию целого `0..7`;
   - вызов агента `PUT /api/etcd/config`;
   - коды панели 200/400/409/503.
3. `POST /api/workers/etcdnode/{id}/restart`:
   - вызывает `IWorkerApiGateway.SendToAsync(id, POST, "/api/restart", ...)`;
   - gateway выбирает endpoint с `InstanceId == id` и вызывает
     `POST /api/restart` без failover;
   - 202 при успехе;
   - нет такого endpoint/нет живых — 503.
4. `GET /api/workers/etcdnode/effective-config`:
   - failover на живой agent;
   - `GET /api/config`, read-only;
   - 200/503.
5. Никаких мутаций сертов, кластеров, шардов, S3, Kafka, Valkey.
6. Тесты:
   - тесты подменяют `IWorkerApiGateway`, а не конкретный
     `WorkerApiGateway`;
   - валидная N уходит агенту;
   - invalid N не доходит до gateway;
   - HTTP 400/409 проксируется;
   - restart идёт в выбранного агента;
   - нет живых endpoint → 503.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~EtcdConfigCommandsTests|FullyQualifiedName~WorkerCommandsTests"
```

Ожидается: тесты passed, 0 failed, 0 skipped.

---

### T12. Program, env-конфигурация и guards

**Цель.** Собрать хост: auth, HTTPS, refresher, healthz, API, SPA и правильный
env-маппинг.

**Файлы:**

- изменить `src/DataCluster.AdminPanel.Api/Program.cs`;
- создать `src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs`;
- создать `src/DataCluster.AdminPanel.Api/appsettings.json`;
- создать тесты
  `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs`.

**Шаги.**

1. Красная фаза:
   `AdminPanelEnvironmentSourceTests.Maps_EndpointsArray` не компилируется
   (`CS0246: AdminPanelEnvironmentSource not found`). После заглушки падает:
   ключ `AdminPanel:Etcd:Endpoints:0` отсутствует в `IConfiguration`.
2. `AdminPanelEnvironmentSource` отображает `ADMINPANEL_ETCD__ENDPOINTS__0`
   в `AdminPanel:Etcd:Endpoints:0`; `ADMINPANEL_<NAME__...>` →
   `AdminPanel:<Name>:...`. Напрямую `AddEnvironmentVariables("ADMINPANEL_")`
   не используется, потому что теряет корень `AdminPanel:`.
3. Конфигурация:
   - `AdminPanel:Etcd:RefreshIntervalSeconds = 3`;
   - `AdminPanel:Etcd:RequestTimeoutSeconds = 2`;
   - `AdminPanel:Workers:HealthIntervalSec = 15`;
   - `AdminPanel:Auth:SessionHours = 8`.
4. DI: `AddAdminPanelCore()` (T5) до регистрации `SnapshotRefresher`; явно
   зарегистрировать `Configure<EtcdOptions>` из `AdminPanel:Etcd`,
   named `HttpClient`/`IEtcdGateway -> EtcdGateway` singleton,
   `AddSingleton(TimeProvider.System)`, `Configure<WorkerApiOptions>` из
   `AdminPanel:Workers`, `WorkerTlsMaterial` singleton и
   `AddHttpClient(WorkerApiGateway.HttpClientName)` с primary handler
   `WorkerTlsHandler` (клиентский серт из `/workers/api_tls/clients/adminpanel`,
   CA из `EtcdSnapshot.ServerClientCaPem`); затем settings/snapshot refresher,
   health poller, auth, `IWorkerApiGateway -> WorkerApiGateway` singleton,
   cert checker. Background-сервисы запускаются из DI.
5. Cookie auth и `UseApiAuthorization` до mapping API.
6. default-deny `/api/*`, кроме `/api/auth/login` и `/api/healthz`:
   без сессии неизвестный `/api/*` — 401; под валидной cookie — 404
   ProblemDetails. `/api/healthz` — только live-чек.
7. SPA из `wwwroot` после сборки T13; `index.html` не игнорируется git и
   отдаётся с `no-cache`, unknown SPA-path fallback. В T12 placeholder не
   создаётся; отсутствие бандла — предупреждение, API продолжает работать.
8. Тесты:
   - env-маппинг ровно по каноническому префиксу;
   - host-level guard/healthz/404 проверяются в
     `DataCluster.AdminPanel.IntegrationTests/ApiGuardIntegrationTests.cs`
     (T14), где доступен `WebApplicationFactory<Program>`.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~AdminPanelEnvironmentSourceTests"
```

Ожидается: тесты passed, 0 failed, 0 skipped.

---

### T13. SPA: trim до четырёх страниц и login

**Цель.** Перенести React/Vite/Mantine/TanStack SPA без pg-доменов.

**Файлы:**

- создать `frontend/package.json`;
- создать `frontend/package-lock.json`;
- создать `frontend/{.npmrc,index.html,vite.config.ts,tsconfig.json,
  tsconfig.app.json,tsconfig.node.json}`;
- создать `frontend/src/{main.tsx,App.tsx,vite-env.d.ts}`;
- создать `frontend/src/api/{client,dto,queries}.ts`;
- создать `frontend/src/auth/LoginPage.tsx`;
- создать `frontend/src/layout/{AppLayout,FreshnessBadges,PollingToggle}.tsx`;
- создать `frontend/src/polling/PollingContext.tsx`;
- создать `frontend/src/polling/pollingOptions.ts`;
- создать `frontend/src/pages/{OverviewPage,EtcdPage,WorkersPage,AlertsPage}.tsx`;
- создать `frontend/src/components/{LoadState,AlertSeverityBadge,AlertRemedyBadge}.tsx`;
- создать `frontend/src/utils/{etcdMembers,format,workerApplyStatus}.ts`;
- создать тесты `frontend/src/polling/pollingOptions.test.ts`,
  `frontend/src/utils/{etcdMembers,workerApplyStatus}.test.ts`,
  `frontend/src/api/client.test.ts`.

**Шаги.**

1. За основу берётся pg `frontend/` (только чтение), затем удаляются все
   pg-домены: clusters, cluster-details, shard, HA, backups, reliability,
   events, Kafka, S3, Valkey, SQL-пробы и кнопки сертов.
   `alertRoutes.ts`/`alertRoutes.test.ts` в целевой состав не входят: файл не
   используется страницами и не переносится.
2. Оставить страницы:
   - `/login`;
   - `/` — Обзор;
   - `/etcd`;
   - `/workers`;
   - `/alerts`.
3. Заголовок — «DataCluster AdminPanel».
4. Polling:
   - 2/5/15/off;
   - default 5 c;
   - TanStack Query refetchInterval берёт значение из polling-context.
5. API-client:
   - `GET /api/auth/me` при монтировании layout;
   - любой 401, кроме запроса логина, редиректит на `/login`;
   - запросы мутаций блокируются, когда проверка сертов красная и
     клиентский серт отсутствует.
6. Login:
   - `LoginPage.tsx` содержит только `PasswordInput`, без поля `Username`;
   - `LoginRequest`/DTO не содержат `username`;
   - grep `frontend/src/auth` и `frontend/src/api` по
     `Username|username` пуст.
7. Воркеры:
   - только `etcdnode`;
   - health, endpoints, целевой серт, effective config, restart;
   - бейдж «требуется перезапуск» при `applyStatus = pending-restart`:
     `WorkerEndpoint.CertThumbprint` не совпадает с thumbprint целевого серта;
   - бейдж `applied`, когда thumbprint совпадает;
   - список сертов read-only;
   - текст «серты не выпускаются из панели»;
   - кнопок generate/upload/delete нет.
8. Красная фаза:
   `frontend/src/polling/pollingOptions.test.ts > default polling is 5 seconds`
   не компилируется/падает на отсутствующем `defaultPollingMs`; после
   заглушки получено `0`, ожидалось `5000`.
   `workerApplyStatus.test.ts > mismatched thumbprint is pending-restart`
   падает на отсутствующей функции, затем на `undefined` вместо
   `pending-restart`. После зелёной фазы `npm run build` включает typecheck.
9. Обновить `vite.config.ts`: outDir
   `../src/DataCluster.AdminPanel.Api/wwwroot`, dev-proxy `/api` →
   `https://localhost:7080` (публикуемый host-порт; внутри контейнера
   `8080`), `secure: false` — только для dev-прокси к самоподписанному
   серту. `npm run build` создаёт
   `src/DataCluster.AdminPanel.Api/wwwroot/index.html` (tracked) и
   `wwwroot/assets/**` (ignored).

**Проверка.**

```bash
cd frontend && npm ci && npm run test && npm run typecheck && npm run build
```

Ожидается: тесты/typecheck/build зелёные; в `src/DataCluster.AdminPanel.Api/wwwroot`
есть свежий `index.html` и хешированные ассеты; grep по `frontend/src` не находит
`BackupsPage`, `HaPage`, `Kafka`, `S3ClustersPage`, `ValkeyClustersPage`,
`UploadWorkerCertModal`, `EventsPage`; grep по `frontend/src/auth` и
`frontend/src/api` не находит `Username|username`.

---

### T14. Интеграционные тесты AdminPanel

**Цель.** Проверить снапшот, auth, HTTPS, mTLS и 503 против живого etcd/фейкового
агента.

**Файлы:**

- создать `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs`;
- создать `src/tests/DataCluster.AdminPanel.IntegrationTests/TestPki.cs`;
- создать `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeEtcdNodeAgent.cs`;
- создать тесты:
  - `EtcdSnapshotIntegrationTests.cs`;
  - `AuthIntegrationTests.cs`;
  - `ApiGuardIntegrationTests.cs`;
  - `HealthzIntegrationTests.cs`;
  - `HttpsIntegrationTests.cs`;
  - `WorkerApiIntegrationTests.cs`;
  - `CertChecksIntegrationTests.cs`.

**Шаги.**

1. Красная фаза: `EtcdSnapshotIntegrationTests.Refresher_Reads_SeededEtcd`
   сначала не компилируется (`EtcdContainerFixture not found`). После
   заглушек падает: `store.Current is null`, ожидался
   `Domain.DeclaredNodes == 3`.
2. `EtcdContainerFixture`:
   - образ `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`;
   - отдельный etcd-контейнер на каждый тестовый класс/сценарий, GUID в имени;
   - клиентский порт `assignRandomHostPort: true`;
   - изоляция — сам контейнер; фиктивного namespace-префикса нет;
   - каталог артефактов `/tmp/datacluster-adminpanel-it-<RunTag>/`: до любого
     удаления сохраняются `docker inspect`, `docker logs`, список контейнеров,
     сетей, томов, тестовое окружение и `README-cleanup.txt`;
   - фаза дольше 60 с печатает строку `[PHASE] adminpanel-it: ...` с таймингом
     и автоматически вызывает `CaptureArtifacts()` (старт etcd, seed, старт
     host, mTLS-вызов, teardown);
   - фикстура ведёт `HashSet<string> WrittenKeys` и при seed добавляет туда
     каждый реально записанный канонический ключ;
   - при успешном исходе teardown ПОКА etcd-контейнер жив делает range по
     `/etcd/`, `/settings/` и `/workers/api_tls/` и ассертит, что множество
     ключей ровно равно `WrittenKeys`;
   - затем ОДИН раз удаляет/освобождает только `OwnedObjects`: свой
     etcd-контейнер и только те сети/тома, которые создала сама фикстура;
   - предсуществующие сети/тома (Docker default, Testcontainers runner,
     dev-стенд) не удаляются и не ассертятся; отсутствие проверяется только для
     объектов из `OwnedObjects`;
   - при падении тест вызывает `fixture.MarkFailed()`: teardown ОСТАВЛЯЕТ
     свои контейнеры/тома/сеть, пишет `README-cleanup.txt`; удаление и ассерт
     чистоты выполняются только после разбора и не повторяются автоматически.
3. `TestPki` создаёт CA, серверный и клиентские серты в памяти. Исходник можно
   взять из pg только чтением и переименовать namespace.
4. `FakeEtcdNodeAgent` — in-process HTTPS-агент:
   - динамический свободный порт;
   - серверный серт из TestPki;
   - `/healthz` 200/503;
   - `/api/config`, `/api/etcd/config`, `/api/restart`;
   - проверяет клиентский серт и CA.
5. Seed в etcd (каждый ключ попадает в `WrittenKeys`):
   - `/etcd/config`, `/etcd/nodes/1/state`, `/etcd/api/<id>`;
   - `/workers/api_tls/etcdnode`;
   - `/workers/api_tls/clients/adminpanel`;
   - `/settings/adminpanel/{auth/tls}`;
   - `/settings/docker/network`;
   - ключ `/settings/services/adminpanel/api-client` со значением `true`
     (в `WrittenKeys` попадает именно ключ без `=true`).
6. Тесты:
   - refresher строит снапшот из живого etcd;
   - `/api/healthz` открыт;
   - без сессии защищённые API — 401;
   - host-level guard: login/healthz исключены; unknown `/api/foo` без cookie —
     401, под валидной cookie — 404;
   - `AuthIntegrationTests` на TestServer: только в тестовой фабрике
     `CookieSecurePolicy.Never` (production остаётся `Always`); неверный пароль
     401, верный 204, `/api/auth/me` 200 с той же cookie;
   - шестой логин с одного IP — 429 + `Retry-After`;
   - реальный Kestrel слушает только HTTPS на динамическом порту;
   - панель вызывает fake agent своим клиентским сертом;
   - серт берётся из канонического
     `/workers/api_tls/clients/adminpanel`;
   - чужой/отсутствующий клиентский серт — отказ fake агента;
   - нет живых `/etcd/api/*` → мутации и effective-config 503 +
     алерт `worker-api-unreachable`;
   - check cert показывает valid/invalid клиентов;
   - панель не создаёт записи в `/etcd/**` и `/workers/api_tls/**`.
7. Серия не содержит Skip. Если etcd/агент не поднялся — тест падает и
   сохраняет окружение по N20; повторный прогон — только после разбора
   сохранённых логов.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo
```

Ожидается: 0 failed, 0 skipped; при успехе после прогона нет контейнеров,
ключей и своих объектов прогона; при падении артефакты и контейнеры сохранены
в `/tmp/datacluster-adminpanel-it-<RunTag>/` для разбора.

---

### T15. Production Dockerfile

**Цель.** Собрать production multi-stage образ с node-build, publish и runtime.

**Файлы:**

- создать `docker/adminpanel/Dockerfile`.

**Шаги.**

1. Стадия frontend:
   - `FROM 192.168.0.1:5000/library/node:22-alpine`;
   - `WORKDIR /src/frontend`;
   - `COPY frontend/package.json frontend/package-lock.json frontend/.npmrc ./`;
   - `RUN npm ci`;
   - `COPY frontend/ ./`;
   - `RUN npm run build` — результат ровно в
     `/src/src/DataCluster.AdminPanel.Api/wwwroot` (vite outDir
     `../src/DataCluster.AdminPanel.Api/wwwroot` от `/src/frontend`).
2. Стадия publish:
   - `FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/sdk:10.0`;
   - `COPY src/ ./src/`;
   - `dotnet publish src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj
     -c Release -o /app --nologo`.
3. Runtime:
   - `FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/aspnet:10.0`;
   - установить `curl`;
   - `WORKDIR /app` до копирования publish-вывода;
   - `COPY --from=publish /app ./`;
   - `COPY --from=frontend /src/src/DataCluster.AdminPanel.Api/wwwroot ./wwwroot`;
   - `ASPNETCORE_URLS=https://0.0.0.0:8080`;
   - `EXPOSE 8080`;
   - no `VOLUME`;
   - non-root `USER app`;
   - `HEALTHCHECK CMD curl -fk https://127.0.0.1:8080/api/healthz || exit 1`;
   - entrypoint `dotnet /app/DataCluster.AdminPanel.Api.dll`.
4. Никаких исходников, sdk и node_modules в runtime-слое.
5. `.dockerignore` из T1 не даёт `COPY frontend/` затащить host
   `node_modules`/`dist`, а `COPY src/` — сгенерированный `wwwroot`;
   зависимости ставятся только `npm ci` в контейнере.
6. Образ локальный. В registry не пушить.

**Проверка.**

```bash
docker build -f docker/adminpanel/Dockerfile -t datacluster/adminpanel:dev-prod-build .
docker image inspect datacluster/adminpanel:dev-prod-build
docker run --rm --entrypoint test datacluster/adminpanel:dev-prod-build -f /app/DataCluster.AdminPanel.Api.dll
```

Ожидается: build, inspect и `test -f` успешны; `Config.WorkingDir` содержит
`/app`. Тег вспомогательный, не registry.

---

### T16. E2ePrepare: artifact-only образ AdminPanel

**Цель.** Собрать SPA и publish на хосте, в docker-образ положить только
артефакты.

**Файлы:**

- создать `docker/adminpanel/Dockerfile.e2e`;
- изменить `src/tests/DataCluster.E2ePrepare/Program.cs`.

**Шаги.**

1. `Dockerfile.e2e`:
   - база `192.168.0.1:5000/mcr.microsoft.com/dotnet/aspnet:10.0`;
   - `ARG ADMINPANEL_PUBLISH_DIR=artifacts/e2e/adminpanel`;
   - `COPY ${ADMINPANEL_PUBLISH_DIR} /opt/adminpanel/`;
   - `RUN chmod +x /opt/adminpanel/DataCluster.AdminPanel.Api`;
   - install curl;
   - `WORKDIR /opt/adminpanel`;
   - `ENV ASPNETCORE_URLS=https://0.0.0.0:8080`;
   - `EXPOSE 8080`;
   - no volumes;
   - `HEALTHCHECK CMD curl -fk https://127.0.0.1:8080/api/healthz || exit 1`;
   - `ENTRYPOINT ["./DataCluster.AdminPanel.Api"]`.
2. В `Program.cs` добавить `EnsureAdminPanelImageAsync` после StartupPanel:
   - вычислить RID как в `EnsureEtcdNodeImageAsync`: `linux-arm64` для
     `Architecture.Arm64`, иначе `linux-x64`;
   - `npm --prefix $"{root}/frontend" ci`;
   - `npm --prefix $"{root}/frontend" run build`;
   - `dotnet publish $"{root}/src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj"
     -c Release -r {rid} --self-contained -o $"{root}/artifacts/e2e/adminpanel"
     --nologo /nodeReuse:false`, с `env: NoMsBuildReuseEnv`;
   - `docker build -q -f $"{root}/docker/adminpanel/Dockerfile.e2e"
     --build-arg ADMINPANEL_PUBLISH_DIR=artifacts/e2e/adminpanel
     -t datacluster/adminpanel:dev $"{root}"`.
3. Все шаги выводят `[PHASE]` и тайминг, пишут per-process логи через
   существующий `RunAsync`/`StaticPhase`; lock подготовки и порядок
   существующих шагов не менять.
4. Никаких `COPY src/`, sdk-стадии и `dotnet publish` внутри E2E-образа.
5. Образ не пушить в registry.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release
docker image inspect datacluster/adminpanel:dev
```

Ожидается: три образа — `datacluster/etcdnode:dev`,
`datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`; лог содержит
`[PHASE]` AdminPanel; в образе нет исходников/sdk/node_modules.

---

### T17. Trim-аудит и финальные гейты

**Цель.** Доказать отсутствие pg-доменов и получить все зелёные серии этапа.

**Файлы:**

- код не меняется, кроме исправлений по результатам гейтов;
- артефакт прогона — вывод команд в отчёт код-ревью.

**Шаги.**

1. Grep-аудит по новым исходникам:

```bash
grep -R -nE --include='*.cs' --exclude-dir=bin --exclude-dir=obj --exclude-dir=node_modules \
  'AdminPanel\.Probes|ClustersQuery|ClusterDetailsQuery|HaQuery|BackupsStorageQuery|KafkaQuery|S3Query|ValkeyQuery|ReliabilityQuery|PatroniRestProbe|SqlProbe' \
  src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd || true
grep -R -nE --include='*.ts' --include='*.tsx' --include='*.json' \
  --exclude-dir=node_modules --exclude-dir=dist \
  'UploadWorkerCertModal|GenerateCert|UploadCert|DeleteCert|ClustersPage|HaPage|EventsPage|Kafka|S3ClustersPage|ValkeyClustersPage' \
  frontend/src || true

grep -R -nE --include='*.cs' --exclude-dir=bin --exclude-dir=obj \
  'PutAsync|DeleteAsync|TxnAsync|KeyOf\(' \
  src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd || true
grep -R -nE --include='*.cs' --exclude-dir=bin --exclude-dir=obj \
  '/etcd/|/workers/api_tls/' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd \
  | grep -E 'PutAsync|DeleteAsync|TxnAsync|KeyOf\(' || true
```

Ожидание: первый и второй — только комментарии о запрете pg-доменов, если
есть; третий и четвёртый — пусто. Аудит идёт только по исходникам;
`bin/`, `obj/` и `node_modules` исключены. Это ловит `KeyOf(...)`-формы pg и
любые `PutAsync`/`DeleteAsync`/`TxnAsync`, включая записи в `/etcd/**` и
`/workers/api_tls/**`.

2. Release-сборка:

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
```

3. Все юнит-серии, включая новые AdminPanel и существующие:

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Core.UnitTests -c Release --no-build --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests -c Release --no-build --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests -c Release --no-build --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --no-build --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo
```

4. Интеграционная серия AdminPanel:

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo
```

5. E2ePrepare:

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release
```

6. SPA:

```bash
cd frontend && npm ci && npm run test && npm run typecheck && npm run build
```

7. Проверить объём:

```bash
BaseCommit=$(git log --format=%H -1 -- docs/superpowers/2026-12-17-datacluster-adminpanel/stage-4/plan.md)
test -n "$BaseCommit" || { echo "BaseCommit is empty: commit the plan first"; exit 1; }
git diff --name-only "$BaseCommit"..HEAD -- \
  . ':(exclude)docs/superpowers/2026-12-17-datacluster-adminpanel/stage-4/plan.md' \
  ':(exclude)docs/superpowers/2026-12-17-datacluster-adminpanel/stage-4/review.md'
```

Ожидание: только файлы §0 «Входит»; `plan.md`/`review.md` — служебные и
исключены из проверки объёма; StartupPanel/EtcdNode не изменены; `arch/**`
не изменён; `git status --short` не содержит
`frontend/node_modules`, `frontend/dist` или
`src/DataCluster.AdminPanel.Api/wwwroot/assets`.

## 4. Риски и митигации

| Риск | Митигация |
|---|---|
| `ADMINPANEL_ETCD__ENDPOINTS__0` не попадёт в секцию `AdminPanel:Etcd` | T12 реализует и тестирует явный custom provider, а не наивный env-prefix |
| Kestrel без серта начнёт HTTP или примет пустой handshake | T7/T14: только HTTPS-конфигурация, отдельный реальный Kestrel-тест, healthcheck по `-k https://127.0.0.1:8080/api/healthz` |
| mTLS-handler останется со старым сертом после обновления | T8 перечитывает по `updated_unix`, тест замены материала |
| Panel начнёт писать в `/etcd/**` или `/workers/api_tls/**` | T2/T8/T11/T17: только read-парсеры; grep и интеграционный ассерт отсутствия записей |
| В SPA затесались pg-домены | T13 удаляет их на уровне файлов, T17 grep-аудит |
| Production Dockerfile копирует лишнее или соберёт другой образ | T15 multi-stage; runtime-слой только `/app` и SPA; вспомогательный тег не перетирает E2E |
| E2ePrepare затрёт образ, собранный production-стадией | production build использует `dev-prod-build`, artifact-only — `dev` |
| Интеграционные остатки в docker/etcd | T14 отдельный etcd-контейнер на сценарий с GUID-именем, `WrittenKeys`, проверка реальных ключей до удаления; при успехе — own-only teardown, при падении — сохранение артефактов/окружения до ручного разбора |
| Не совпадают версии npm из pg | берётся `package-lock.json` из pg, `npm ci` в гейте |
| NuGet-пакет пригодится только для pg-домена | T1 запрещает доменные пакеты; добавления только по фактической потребности AdminPanel |

## 5. Объём и коммиты

**Ожидаемый объём:** около 95–115 новых/изменённых файлов, в том числе:

- 3 проекта AdminPanel;
- 2 тестовых проекта;
- 1 frontend;
- 2 Dockerfile;
- 1 правка `DataCluster.slnx`;
- 1 правка `DataCluster.E2ePrepare/Program.cs`.
- 1 правка `.gitignore`; 1 новый `.dockerignore`; минимальный
  `Program.cs`, `IAlertEngine.cs`, `CoreModule.cs` и 9 тестовых файлов правил
  алертов.

**Рекомендуемые коммиты исполнителя:**

1. `codex/adminpanel-skeleton` — T1.
2. `codex/adminpanel-domain` — T2–T5.
3. `codex/adminpanel-security` — T6–T9.
4. `codex/adminpanel-api` — T10–T12.
5. `codex/adminpanel-spa` — T13.
6. `codex/adminpanel-integration` — T14.
7. `codex/adminpanel-images` — T15–T16.
8. `codex/adminpanel-stage4-gates` — T17 и мелкие исправления гейтов.

Каждый коммит должен оставлять решение собираемым и содержать тесты,
относящиеся к его задачам.

## 6. Что не трогать

- `arch/**` — канон уже принят; правки запрещены.
- `AGENTS.md`, `docs/**` вне `docs/superpowers/2026-12-17-datacluster-adminpanel/
  stage-4/{plan,review}.md`.
- `src/DataCluster.StartupPanel.*` и `src/DataCluster.EtcdNode.*`.
- существующие тестовые фикстуры EtcdNode и StartupPanel, кроме запуска их
  серий.
- численные бюджеты, таймауты, пороги и существующие значения канона.
- registry и локально собираемые образы — не пушить.
- `pg/**` — только чтение.

## 7. Непроверенные допущения

- Фактическое наличие в локальном registry зеркал `node:22-alpine`,
  `dotnet/sdk:10.0`, `dotnet/aspnet:10.0` в этот план не проверялось; гейт
  production-build и E2ePrepare это покажет.
- Сборка `npm ci` из перенесённого `package-lock.json` и полная совместимость
  React/Vite/Mantine/TanStack под trim не выполнялись; гейт SPA-сборки
  обязательный.
- Точное число тестовых методов будет зафиксировано код-ревью; план задаёт
  обязательные файлы и поведенческие кейсы, но не все имена методов.
