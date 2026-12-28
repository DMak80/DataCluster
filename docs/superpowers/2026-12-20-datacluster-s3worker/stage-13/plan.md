# Этап 13: AdminPanel — S3-раздел (Implementation Plan)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Реализовать в админ-панели S3-раздел: заявки и управление S3-кластерами через прямые вызовы канала 2 к S3Worker (`/api/*` под CN `adminpanel`), проекцию домена S3, составы, статусы и алерты `s3-*`.

**Architecture:** Канон `arch/adminpanel/**` обновляется до кода (spec-first). Проекция `/s3/clusters/**` читается панелью read-only через `POST /api/admin-panel/keys` EtcdNode (канал 1) толерантным парсером без хранения секретов; мутации идут напрямую в S3Worker по mTLS CN `adminpanel` (канал 2) на адреса `ACTIVE` из `GET /api/workers/s3worker/active-addresses` (канал 1) с failover. EtcdNode остаётся единственным прямым клиентом etcd, панель в etcd домена S3 не пишет.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), ASP.NET Core Minimal API, xUnit v3 + FluentAssertions, Testcontainers, React 19 / Vite / TypeScript / Mantine / TanStack Query / Vitest, docker-only.

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§3, §5–§8, этап 13); канон: `arch/adminpanel/**` (обновляется задачей 1), `arch/s3worker/**` и `arch/s3-clusters/**` (этап 7, не переписываются), `arch/etcdnode/**` (этапы 1–6, не переписываются). База: ветка `feat-s3worker-stage-13`, worktree `.worktrees/feat-s3worker-stage-13`, влиты этапы 1–9, 12.

## Global Constraints

- Буква приказа: этап 13 — «AdminPanel: S3-раздел. UI/API заявки и управления S3-кластерами, прямые вызовы `/api/admin-panel/*` S3Worker, отображение составов, статусов и алертов S3-домена. [→ 8, 12]». Вне объёма: редактирование `/settings/**` из UI (roadmap `t04`), правка `arch/etcdnode/**`, `arch/s3worker/**`, `arch/s3-clusters/**` и кода EtcdNode/S3Worker, автоматическое создание etcd-backup кластера, живой DR-слепок (этап 14).
- Канон `arch/` — единственный источник истины ([arch/README.md](../../../../arch/README.md)); ссылки в нём строго иерархичны (родитель, сосед, непосредственный дочерний документ); факты из чужих канонов не пересказываются, а упоминаются именем файла и разделом.
- Панель не имеет кредов etcd и не подключается к etcd: проекция — только `POST /api/admin-panel/keys` EtcdNode, мутации — только канал 2 к S3Worker по mTLS CN `adminpanel` из общего CA; адреса/статус воркеров — только канал 1, `/workers/coordination/**` и `/workers/counts/**` не читаются.
- В API/UI/логи панели никогда не попадают `root_password`, `access_key`, `secret_key`, `key_pem`, `client_ca_key_pem`, `client_ca_pem`, `pki/**`, `nodes/<I>/pki`: из `secrets` извлекаются только `root_user` и `access_keys[].{name,policy}`.
- На базе S3Worker реализованы `POST /api/s3/clusters`, `DELETE /api/s3/clusters/{c}`, `GET /api/config`, `POST /api/seed/demo`; остальные 8 прикладных маршрутов из `arch/s3worker/07-api.md` §1 приходят этапами 10–11. Панель реализует полный контракт канона и пробрасывает 404 воркера без подмены; живой контур полного управления проверяется этапом 14.
- .NET 11, C#, `Nullable=enable`, `TreatWarningsAsErrors=true`, централизованные версии пакетов (`Directory.Packages.props`), P/Invoke запрещён; комментарии и документация по-русски, идентификаторы на английском.
- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами, тесты только с `--no-build`, env-префикс при самой команде, без скипов, бюджеты/таймауты не менять. Тяжёлые прогоны по очереди, слот подтверждает лид перед первым.
- Все команды — только в фоне (`run_in_background: true`), полный вывод в файл (`cmd > лог 2>&1`), ожидание ≤ 30 с, без `tail`/`head`/тотальной фильтрации. После каждой серии — own-only зачистка и телеметрия (`/tmp/datacluster-*`, `[PHASE]` при фазе > 60 с).

---

## Чек-лист разделов

- [ ] Сверка канона и фактов кода на базе
- [ ] Карта файлов, границы «не трогать»
- [ ] Таблица «спека → задача» и порядок/параллельность
- [ ] Задачи 1–7 (TDD, интерфейсы, проверки, коммиты)
- [ ] Измеримые критерии готовности, гейты, риски, откат
- [ ] Самопроверка плана

## Сверка канона и фактов кода

### Что уже есть на базе (не трогать)

- Канал 1 этапа 12 полностью влит: `IChannel1WorkerClient`, `Channel1WorkerClient`, `Channel1WorkerParser`, `WorkerAddressSelector`, `WorkerTypes.Known` (`etcdnode`, `s3worker`), `WorkerTlsHandler`/`WorkerTlsMaterial` (mTLS CN `adminpanel`, доверие по `client_ca_pem` из env), 5 эндпоинтов `/api/workers/{type}*`, включая `GET /api/workers/s3worker/active-addresses` (`OperationsModule.cs:38-110`, `Program.cs:70-74`).
- Read-side: `PanelKeyPrefixes.All` (`PanelKeyPrefixes.cs:6-15`), `AdminPanelDataGateway`, `SnapshotRefresher` (`SnapshotRefresher.cs:66-220`), `SnapshotBuilder`, `EtcdSnapshot` (`EtcdSnapshot.cs:10-21`), `AlertEngine` + 9 правил (`CoreModule.cs:8-23`), `AlertsQueryHandler`, `OverviewMapper`.
- S3Worker на базе: `AdminPanelCnMiddleware` пропускает `/api/*` только с CN `adminpanel` (401 без серта, 403 чужой CN); `ClusterApiRoutes.cs:126-131` реализует `POST /api/s3/clusters`, `DELETE /api/s3/clusters/{c}`, `POST /api/seed/demo` (за флагом), `Program.cs:123` — `GET /api/config`. Запрос создания (`S3WorkerConfig.cs:49-68`): `{"name","platform":"owns3","instances":[{"name","placement":{"docker_host"|"swarm_node"|"swarm_labels"},"resources":{"cpu","mem","disk"}}],"etcdBackup"?}`. Остальные 8 маршрутов из `arch/s3worker/07-api.md` §1 — этапы 10–11, на базе 404.
- EtcdNode секция `/api/admin-panel/*` (канал 1) отдаёт ключи по префиксам с redaction только `/workers/api_tls/**` и `/settings/s3worker/etcd-backup/**` (`arch/etcdnode/09-api-sections.md` §5); `/s3/clusters/**` redaction не покрывается — секретные ключи отфильтровываются на стороне панели.

### Что меняет этап 13

- `arch/adminpanel/**`: S3-раздел в границах, канал 2, проекция `/s3/clusters/`, 12 эндпоинтов `/api/s3/*`, DTO, страницы, 13 алертов `s3-*`, 3 новых файла процессов уровня 4.
- `src/DataCluster.AdminPanel.Core`: модели проекции, `S3ProjectionParser`, `S3AlertsOptions`, 13 правил `IAlertRule`, поле `EtcdSnapshot.S3Clusters`, регистрация в `CoreModule`.
- `src/DataCluster.AdminPanel.Etcd`: `/s3/clusters/` в `PanelKeyPrefixes.All`, разбор проекции в `SnapshotRefresher`, `Channel2S3WorkerClient` (mTLS + failover по активным адресам канала 1).
- `src/DataCluster.AdminPanel.Api`: 12 маршрутов `/api/s3/*`, `S3Commands`/`S3Dtos`/`S3Module`, DI в `Program.cs`, S3-сводка в `OverviewDto`.
- `frontend/`: страницы `/s3` и `/s3/:cluster`, DTO/query, чистые функции валидации и утилиты, карточка S3 на «Обзоре», пункт навигации.

### Расхождения и ограничения (доложить лиду, в объём правок не включать)

- `arch/etcdnode/07-api.md` §2 и `arch/adminpanel/02-etcd-contract.md` §5 перечисляют префиксы `keys` тика без `/s3/clusters/`; на стороне агента разрешены все ключи (roadmap `t06`), правка EtcdNode не требуется. Канон `arch/etcdnode/**` не трогается.
- `spec.md` §8 называет вызовы «`/api/admin-panel/*` S3Worker»; фактические пути и авторизация зафиксированы в `arch/s3worker/07-api.md` §1–§2: закрытая грань `/api/*` по CN `adminpanel`, пути `/api/s3/clusters...`. Исполнитель использует точные пути канона.

## Карта файлов и границы

| Файл | Действие | Задача | Ответственность |
|---|---|---|---|
| `arch/adminpanel/README.md` | modify | 1 | Границы: S3-раздел, каналы 1/2, алерты `s3-*` |
| `arch/adminpanel/01-architecture.md` | modify | 1 | Потоки канала 2, проекция, отказы |
| `arch/adminpanel/02-etcd-contract.md` | modify | 1 | `/s3/clusters/`, изоляция секретов, таблица канала 2 |
| `arch/adminpanel/03-panels.md` | modify | 1 | 12 эндпоинтов, DTO, страницы, каталог `s3-*` |
| `arch/adminpanel/processes/o-s3-worker-channel2.md` | create | 1 | Выбор адреса/failover/коды канала 2 |
| `arch/adminpanel/processes/p-s3-domain-projection.md` | create | 1 | Состояния разбора проекции, unknownKeys/parseError/секреты |
| `arch/adminpanel/processes/q-s3-alerts.md` | create | 1 | Единственная таблица 13 алертов `s3-*` + `worker-api-unreachable` (target `s3worker`) |
| `src/DataCluster.AdminPanel.Core/S3DomainModels.cs` | create | 2 | `S3*Info`, `S3ProjectionResult` |
| `src/DataCluster.AdminPanel.Core/S3ProjectionParser.cs` | create | 2 | Толерантный парсер `/s3/clusters/**`, whitelist секретов |
| `src/DataCluster.AdminPanel.Core/S3AlertsOptions.cs` | create | 2 | Пороги `AdminPanel:S3Alerts` |
| `src/DataCluster.AdminPanel.Core/Alerting/Rules/S3AlertRules.cs`, `Alerting/Rules/S3WorkerApiUnreachableRule.cs` | create | 2 | 13 правил `s3-*`, правило `worker-api-unreachable` (target `s3worker`) |
| `src/DataCluster.AdminPanel.Core/EtcdSnapshot.cs`, `CoreModule.cs` | modify | 2 | `S3Clusters`, регистрация правил |
| `src/tests/DataCluster.AdminPanel.UnitTests/S3/S3ProjectionParserTests.cs`, `S3AlertRulesTests.cs`, `S3AlertCatalogTests.cs` | create | 2 | Парсер, алерты, состав каталога |
| `src/DataCluster.AdminPanel.Etcd/Api/PanelKeyPrefixes.cs`, `SnapshotRefresher.cs`, `SnapshotBuilder.cs` | modify | 3 | Чтение `/s3/clusters/`, сборка `S3Clusters` |
| `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotBuilderTests.cs`, `SnapshotRefresherTests.cs` | modify | 3 | Юниты тика и сборки |
| `src/DataCluster.AdminPanel.Etcd/Api/Channel2S3WorkerClient.cs` | create | 4 | `IChannel2S3WorkerClient`, `Channel2S3WorkerClient`, `Channel2AgentException` |
| `src/tests/DataCluster.AdminPanel.UnitTests/Channel2S3WorkerClientTests.cs` | create | 4 | Failover, CN-отказы, проброс статусов |
| `src/DataCluster.AdminPanel.Api/Operations/S3Dtos.cs`, `S3Commands.cs`, `S3Module.cs` | create | 5 | 12 маршрутов, request/response DTO, маппинг в пути воркера |
| `src/DataCluster.AdminPanel.Api/Program.cs`, `Inspection/OverviewQuery.cs` | modify | 5 | DI канала 2, `MapS3Api`, `OverviewS3Dto` |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeS3Worker.cs`, `S3SectionIntegrationTests.cs` | create | 5 | In-process mTLS-воркер, интеграции раздела |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeAdminPanelBackend.cs` | modify | 5 | статусы/пути канала 2, адреса воркера |
| `src/tests/DataCluster.AdminPanel.UnitTests/Inspection/OverviewMapperTests.cs` | modify | 5 | Сводка S3 |
| `frontend/src/api/dto.ts`, `queries.ts`, `App.tsx` | modify | 6 | S3 DTO/вызовы/маршруты |
| `frontend/src/layout/AppLayout.tsx`, `pages/OverviewPage.tsx` | modify | 6 | Навигация «S3», карточка сводки |
| `frontend/src/utils/s3Validation.ts`, `s3Validation.test.ts` | create | 6 | Чистые функции валидации |
| `frontend/src/pages/S3ClustersPage.tsx`, `S3ClusterDetailsPage.tsx` | create | 6 | Список, создание, детали, мутации |
| `docs/superpowers/2026-12-20-datacluster-s3worker/stage-13/review.md` | create (не коммитить) | 7 | Отчёт ревью плана этапа |

**Не трогать:** `arch/etcdnode/**`, `arch/s3worker/**`, `arch/s3-clusters/**`, `arch/startup-panel/**`, `arch/roadmap/**`, `spec.md`, `AGENTS.md`, `memory.md`, `src/DataCluster.Shared.*`, `src/DataCluster.EtcdNode.*`, `src/DataCluster.S3Worker.*`, `src/DataCluster.StartupPanel.*`, `deploy/**`, `docker/**`, `frontend/src/pages/AlertsPage.tsx` (показывает все `s3-*` из `/api/alerts` без правок), `src/tests/DataCluster.AdminPanel.UnitTests/Alerting/AlertCatalogTests.cs` (каталог 9 etcd-правил не меняется), `PanelKeyPrefixes.All` до задачи 3, budgets/таймауты.


## Таблица «спека → задача» и порядок

| Источник | Требование | Задача |
|---|---|---|
| §3.1, `arch/s3-clusters/09-panel.md` §1 | Проекция `/s3/clusters/**` через `POST /api/admin-panel/keys`, панель в etcd не пишет | 1–3 |
| §3.1, §3.4, `arch/s3worker/07-api.md` §1–§2 | Канал 2: прямые вызовы `/api/*` S3Worker по mTLS CN `adminpanel`, failover по активным адресам канала 1 | 1, 4, 5 |
| §8 этап 13 | Заявки и управление S3-кластерами (12 эндпоинтов `/api/s3/*`), UI | 1, 5, 6 |
| `arch/s3-clusters/02-keys.md` §1–§3, `09-panel.md` §2 | Составы, статусы, unknownKeys-толерантность, parseError, `state` «отсутствие = Active» | 1–3, 5, 6 |
| §5 (п. 5), `arch/s3-clusters/06-secrets.md` §1, `09-panel.md` §1 | Секреты не отдаются: только `root_user`, имена/политики; PKI игнорируется | 1, 2, 5, 6 |
| `arch/s3-clusters/03-observation-statuses.md`, `arch/s3worker/08-operability.md` §4, pg §12.4 (без `s3-rotation-*`, см. задачу 1 шаг 7) | Отображение статусов связности/синхронности и каталог алертов `s3-*` | 1, 2, 5, 6 |
| §6.2 | Ручной заказ etcd-backup кластера (`etcdBackup`) из UI, 422 без спец-пары | 5, 6 |
| §7, `AGENTS.testing.md`, `TESTS.md` | Гейты, изоляция, зачистка, телеметрия, без скипов | 7 |

**Порядок и параллельность (одновременно ≤ 3 задачи, файлы не пересекаются):**

```
Задача 1 (канон arch/adminpanel/**, spec-first, принимается ревью)
   ├── Задача 2 (Core: проекция + алерты) ──► Задача 3 (Etcd: проекция в снапшот) ──┐
   ├── Задача 4 (Etcd: клиент канала 2) ───────────────────────────────────────────┼──► Задача 5 (Api) ──► Задача 7
   └── Задача 6 (frontend: S3-раздел) ─────────────────────────────────────────────┘        (ревью, гейты)
```

- После задачи 1 **параллельно** стартуют задачи 2, 4, 6 (пересечений по файлам нет: `Core` + его тесты / `Etcd/Api/Channel2*` + его тесты / `frontend`).
- Задача 3 — после задачи 2, **может идти параллельно** с 4 и 6.
- Задача 5 — после задач 3 и 4; по файлам не пересекается с задачей 6.
- Задача 7 — после всех кодовых задач; тяжёлые прогоны строго по очереди после подтверждения слота лидом.

## Задачи

### Задача 1: Канон `arch/adminpanel/**` под S3-раздел (spec-first)

**Files:**
- Modify: `arch/adminpanel/README.md` (§3–§4), `arch/adminpanel/01-architecture.md` (§1–§3, §7), `arch/adminpanel/02-etcd-contract.md` (§1–§2, §4–§7), `arch/adminpanel/03-panels.md` (§1–§5)
- Create: `arch/adminpanel/processes/o-s3-worker-channel2.md`, `p-s3-domain-projection.md`, `q-s3-alerts.md`

**Interfaces:**
- Consumes: `spec.md` §3.1, §3.4, §5 (п. 5), §6.2, §8 этап 13; `arch/s3worker/07-api.md` §1–§4, `arch/s3-clusters/{02-keys,03-observation-statuses,06-secrets,09-panel}.md`; `arch/etcdnode/07-api.md` §2, `09-api-sections.md` §5; `arch/adminpanel/processes/m-worker-address-failover.md`.
- Produces: канонический контракт 12 эндпоинтов `/api/s3/*`, DTO, каналов 1/2, проекции и 13 алертов `s3-*`, по которому пишутся задачи 2–6.

- [ ] **Шаг 1.** В `README.md` §3 убрать «S3» и «S3-раздел» из списка «Вне границ» (`arch/adminpanel/README.md:47-50`), добавить: «Канал 2: панель читает проекцию `/s3/clusters/**` через `POST /api/admin-panel/keys` EtcdNode, мутации выполняет напрямую по `/api/*` S3Worker с mTLS CN `adminpanel` на адреса из канала 1; в etcd домена S3 панель не пишет; алерты `s3-*`»; оставить вне границ редактирование `/settings/**` из UI и локальный dev-стенд. В `README.md` §4 (`arch/adminpanel/README.md:54`) заменить «Единственный источник данных — API EtcdNode» на «Данные etcd-контура и проекция S3 — API EtcdNode (канал 1); мутации S3-домена — API S3Worker (канал 2), снапшот в памяти».
- [ ] **Шаг 2.** В `01-architecture.md` §1 добавить поток `Browser → SPA → REST /api/s3/* → S3Commands → IChannel2S3WorkerClient → S3Worker /api/*` и `SnapshotRefresher → POST /api/admin-panel/keys ("/s3/clusters/") → S3ProjectionParser → EtcdSnapshot.S3Clusters`; §2 — роль `Channel2S3WorkerClient` и `S3ProjectionParser`; §3 — `EtcdSnapshot.S3Clusters` не содержит секретов и адресов воркеров; единственное исключение для алертов — `S3WorkerActiveAddresses` и флаг достоверности `S3WorkerAddressesKnown`: только `ACTIVE`-адреса `s3worker` из канала 1 и признак успешного опроса канала 1 (не для маршрутизации, маршрутизация on-demand); §7 — строки отказа канала 2 (нет `ACTIVE`-адресов при успешном ответе канала 1 → 503 и critical-алерт `worker-api-unreachable` target `s3worker`, cookie не гасится; отказ канала 1 в тике сохраняет прежние адреса и алерт не меняется; 400/404/409/422/503 воркера пробрасываются без повтора).
- [ ] **Шаг 3.** В `02-etcd-contract.md` §2 добавить строку `/s3/clusters/` → `S3Clusters` (проекция, statuses, `secrets` только `root_user`/`access_keys[].{name,policy}`, `pki/**` и `nodes/<I>/pki` игнорируются); §4 — `S3Clusters`, `S3WorkerActiveAddresses` и `S3WorkerAddressesKnown` (источник — только канал 1, для алерта канала 2; флаг `true` только при успешном ответе канала 1) в модели снапшота; §5 — `/s3/clusters/` в список префиксов тика; §6 — таблицу «Действие панели → путь `/api/s3/*` → путь S3Worker» для всех 10 мутаций (пути воркера — `arch/s3worker/07-api.md` §1, тела не дублировать); §7 — строки 400/404/409/422/503 воркера, нет активных адресов, невалидный JSON проекции, неизвестные ключи.
- [ ] **Шаг 4.** В `03-panels.md` §1 добавить 12 эндпоинтов (`GET /api/s3/clusters`, `GET /api/s3/clusters/{cluster}`, `POST /api/s3/clusters`, `DELETE /api/s3/clusters/{cluster}`, `POST /api/s3/clusters/{cluster}/nodes`, `DELETE .../nodes/{node}`, `PUT .../nodes/{node}/resources`, `PUT .../links`, `POST .../nodes/{node}/deny`, `POST .../nodes/{node}/allow`, `POST .../rotations`, `POST .../sync-probe`) с кодами по `arch/s3worker/07-api.md` §1 и 503 при недоступности канала 2 / снапшота; §2 — DTO с ТОЧНЫМ составом полей (все ответные поля панели — camelCase, по стилю `OverviewDto`/`WorkerManagementDtos`; `snake_case` используется только в request-полях воркера `docker_host`/`swarm_node`/`swarm_labels` и в канонических ключах etcd): `S3ClusterSummaryDto(name, state, nodesTotal, nodesRunning, endpoints, connectivityState, syncState, etcdBackup)`, `S3ClusterDto(name, state, platform, nodesDeclared, etcdBackup, rootUser?, accessKeys[S3AccessKeyMetaDto]?, createdUnix, endpoints, nodes[S3NodeDto], links[S3ReplicationLinkDto], denylist[string], connectivity[S3ConnectivityDto]?, sync[S3SyncDto]?)`, `S3NodeDto(name, state, placedOn, placement[S3PlacementDto]?, resources[S3ResourcesDto]?, usage[S3UsageDto]?, denied)`, `S3PlacementDto(dockerHost?, swarmNode?, swarmLabels?)`, `S3ResourcesDto(cpu?, memGi?, diskGi?)`, `S3UsageDto(usedBytes, totalBytes, updatedUnix)`, `S3AccessKeyMetaDto(name, policy)`, `S3ReplicationLinkDto(a, b)`, `S3ConnectivityDto(state, checkedUnix, links<map<string,map<string,string>>>, probeError?)`, `S3SyncPairDto(from, to, missing, extra, lagBytes?, lagObjects?)`, `S3SyncDto(state, checkedUnix, pairs[S3SyncPairDto], lastError?)`, `OverviewS3Dto(clustersTotal, nodesRunning, nodesTotal, alertsCritical, alertsWarning)` (счётчики `alertsCritical`/`alertsWarning` считаются по алертам снапшота с `Kind.StartsWith("s3-", StringComparison.Ordinal) || Target == "s3worker"`, включая `worker-api-unreachable:s3worker`, и фиксируются в `03-panels.md` §2); request-DTO: `CreateS3ClusterPanelRequest(name, etcdBackup?, instances[{name, placement, resources?}])`, `AddS3NodePanelRequest(name, placement, resources)`, `UpdateS3ResourcesPanelRequest(cpu?, memGi?, diskGi?)`, `PutS3LinksPanelRequest(links[{a,b}])` (значения секретов ни в одном DTO не присутствуют); §3 — страницы «S3Clusters» (`/s3`) и «S3ClusterDetails» (`/s3/:cluster`), confirm на удаление кластера/ноды/deny, `canMutate` = Active; §4 — таблицу 13 алертов `s3-*` и строку `worker-api-unreachable` (critical, target `s3worker`; существующая строка с target `etcdnode` не меняется) из `q-s3-alerts.md`, уточнить `03-panels.md:135` «Других правил в этом контуре нет» → «таблица §4 охватывает только etcd-контур; каталог S3-домена и алерт канала 2 — [q-s3-alerts.md](processes/q-s3-alerts.md)» и заменить фразу «Новых правил каталога алертов … нет» (`03-panels.md:141`) на ссылку на S3-каталог; §5 — ошибки 400/404/409/422/503, инвалидация queries после мутации; добавить ссылки на 3 новых процесса (непосредственные дети).
- [ ] **Шаг 5.** Создать `processes/o-s3-worker-channel2.md` (уровень 4, родитель `../03-panels.md`, сосед `m-worker-address-failover.md`): единственная таблица всех состояний (`ADDRESSES_EMPTY`, `NO_ACTIVE`, `ACTIVE_ORDERED`, `REQUEST_SENT`, `RESPONSE_PROXIED`, `FAILOVER_NEXT`, `CHANNEL2_UNAVAILABLE`) и переходы; правила: адреса только из `GET /api/workers/s3worker/active-addresses` (канал 1), `ACTIVE` + `https`, порядок `Ordinal`, mTLS CN `adminpanel` из env, `/api/*` воркера, failover только на сетевой сбой/таймаут/401/403, любой HTTP-статус и тело пробрасываются как есть, повтор мутации после полученного ответа запрещён, пустой список → 503 панели, тела ответов и секреты в логи не пишутся.
- [ ] **Шаг 6.** Создать `processes/p-s3-domain-projection.md` (уровень 4, родитель `../03-panels.md`, сосед `../02-etcd-contract.md`): единственная таблица всех состояний (`EMPTY`, `PARSED`, `UNKNOWN_KEYS`, `PARSE_ERROR`, `SECRET_KEYS_IGNORED`, `STALE`) и переходы; правила: `unknownKeys`-толерантность со счётчиком, битый JSON → `parseError` без падения тика, `state` отсутствие = Active, из `secrets` только `root_user` и `access_keys[].{name,policy}`, ключи `pki/**` и `nodes/<I>/pki` не разбираются и не сохраняются, значения секретов не логируются.
- [ ] **Шаг 7.** Создать `processes/q-s3-alerts.md` (уровень 4, родитель `../03-panels.md`, сосед `../02-etcd-contract.md`): единственная таблица 13 алертов `s3-*` (`s3-cluster-not-initialized` info; `s3-cluster-to-remove` info; `s3-node-not-running` critical — Active-кластер, нода `state != "RUNNING"`, кроме fresh-PROVISIONING (< `ProvisioningGraceSec=60` с от `created_unix` кластера); `s3-endpoints-missing` critical; `s3-connectivity-degraded` warning; `s3-connectivity-down` critical; `s3-sync-lagging` warning; `s3-sync-diverged` critical; `s3-sync-stale` warning; `s3-node-disk-usage-high` warning — `used_bytes/total_bytes > DiskUsagePercent/100` или `used_bytes > resources.disk`-декларации (`GiB × 1024³`); `s3-nodes-same-host` warning; `s3-node-not-in-mesh` warning; `s3-key-malformed` warning — 13 строк) с условием, `severity` и `remedy`; пороги `AdminPanel:S3Alerts` (`SyncStaleSec=300`, `DiskUsagePercent=85`, `ProvisioningGraceSec=60`), `id = kind:target`, `sinceUnix` из прошлого снапшота. 14-я строка — `worker-api-unreachable` (critical, target `s3worker`, `id = worker-api-unreachable:s3worker`, условие: `snapshot.S3WorkerAddressesKnown && snapshot.S3WorkerActiveAddresses.Count == 0` (`S3WorkerAddressesKnown` = `true` только при успешном ответе канала 1 — нет `ACTIVE`-адресов `s3worker`, мутации канала 2 отдают 503; при отказе канала 1 в тике, включая первый тик при `previous == null`, сохраняются прежние `S3WorkerAddressesKnown`/`S3WorkerActiveAddresses`, провалы адресов не известны, алерт не поднимается, по `m-worker-address-failover.md`); источник требования — `arch/s3worker/07-api.md` §4 именем файла в тексте без ссылки). Явно зафиксировать исключение: `s3-rotation-pending` и `s3-rotation-stale` из pg §12.4 не переносятся, так как их источник `/s3worker/rotations/<C>` относится к координации воркера, которую панель не читает (`arch/s3-clusters/09-panel.md` §1); живая заявка ротации видна через `POST /api/s3/clusters/{c}/rotations` и проекцию домена.
- [ ] **Шаг 8 (проверка канона).** Прочитать 4 изменённых и 3 новых файла: проверить иерархию ссылок, отсутствие дублирования форматов из `arch/etcdnode/07-api.md` и `arch/s3worker/07-api.md`, наличие таблиц всех состояний в обоих новых процессах и полного каталога в `q-s3-alerts.md`.
- [ ] **Шаг 9 (коммит, до старта задач 2–4, 6).** `git add arch/adminpanel/`, `git commit -m "Этап 13: канон панели для S3-раздела"`.

**Контракт эндпоинтов панели (канон задачи 1, реализуется задачами 5–6):** все 12 требуют cookie-сессию (401 без неё), `GET` читают `EtcdSnapshot.S3Clusters` (503 без снапшота), мутации идут по каналам 1+2; `POST /api/s3/clusters` принимает `{"name","etcdBackup"?,"instances":[...]}` и добавляет `platform:"owns3"` при проксировании в `POST /api/s3/clusters` S3Worker; коды 201/202/204/400/404/409/422/503 пробрасываются от воркера.

**Критерий готовности задачи 1:** ревью канона задачи 1 в отдельном файле по `ROLE_REVIEWER.md` «Отчёт и ответ» без замечаний; в `arch/adminpanel/README.md` нет «S3» и «S3-раздел» во «Вне границ», §4 разделяет каналы 1/2; в `03-panels.md` 12 эндпоинтов, точные поля DTO и полный каталог `s3-*`; подписи таблиц состояний в обоих новых процессах и таблица алертов в `q-s3-alerts.md` на месте.

---

### Задача 2: Core — проекция S3 и каталог алертов `s3-*` (TDD)

**Files:**
- Create: `src/DataCluster.AdminPanel.Core/S3DomainModels.cs`, `S3ProjectionParser.cs`, `S3AlertsOptions.cs`, `Alerting/Rules/S3AlertRules.cs`, `Alerting/Rules/S3WorkerApiUnreachableRule.cs`
- Create: `src/tests/DataCluster.AdminPanel.UnitTests/S3/S3ProjectionParserTests.cs`, `S3AlertRulesTests.cs`, `S3AlertCatalogTests.cs`
- Modify: `src/DataCluster.AdminPanel.Core/EtcdSnapshot.cs`, `CoreModule.cs`

**Interfaces:**
- Consumes: `PanelKey(string Key, string Value, ulong ModRevision = 0, ulong Version = 0)`, `EtcdSnapshot`, `KeyParseError`, `IAlertRule`, `AlertContext`, `Alert`, `AlertSeverity`, `AlertRemedy` (`DataCluster.AdminPanel.Core`); `[Config]` из `Shared.Core.DI`.
- Produces (используются задачами 3, 5, 6):
  - `S3Placement(string? DockerHost, string? SwarmNode, IReadOnlyDictionary<string,string>? SwarmLabels)`, `S3Resources(string? Cpu, string? Mem, string? Disk)`, `S3Usage(long UsedBytes, long TotalBytes, long UpdatedUnix)`, `S3NodeInfo(string Name, string State, string? PlacedOn, S3Placement? Placement, S3Resources? Resources, S3Usage? Usage, bool Denied)`;
  - `S3AccessKeyMeta(string Name, string Policy)`, `S3ReplicationLink(string A, string B)`, `S3ConnectivityInfo(string State, long CheckedUnix, IReadOnlyDictionary<string,IReadOnlyDictionary<string,string>> Links, string? ProbeError)`, `S3SyncPair(string From, string To, long Missing, long Extra, long? LagBytes, long? LagObjects)`, `S3SyncInfo(string State, long CheckedUnix, IReadOnlyList<S3SyncPair> Pairs, string? LastError)`;
  - `S3ClusterInfo(string Name, string State, string Platform, int NodesDeclared, bool EtcdBackup, string? RootUser, IReadOnlyList<S3AccessKeyMeta> AccessKeys, long CreatedUnix, string? Endpoints, IReadOnlyList<S3NodeInfo> Nodes, IReadOnlyList<S3ReplicationLink> Links, IReadOnlyList<string> Denylist, S3ConnectivityInfo? Connectivity, S3SyncInfo? Sync, int UnknownKeys)`;
  - `S3ProjectionResult(IReadOnlyList<S3ClusterInfo> Clusters, IReadOnlyList<KeyParseError> Errors, int UnknownKeys)`;
  - `public static class S3ProjectionParser { public static S3ProjectionResult Parse(IReadOnlyList<PanelKey> items); }`;
  - `EtcdSnapshot` получает 12-й позиционный параметр `IReadOnlyList<S3ClusterInfo> S3Clusters = []`, 13-й `IReadOnlyList<ActiveWorkerAddress> S3WorkerActiveAddresses = []` и 14-й `bool S3WorkerAddressesKnown = false` (значения по умолчанию сохраняют совместимость существующих конструкторов; `false` означает, что адреса канала 1 ещё не были успешно прочитаны);
  - `S3AlertsOptions` (`[Config("AdminPanel:S3Alerts")]`: `SyncStaleSec=300`, `DiskUsagePercent=85`, `ProvisioningGraceSec=60`), 13 классов `IAlertRule` в `S3AlertRules.cs` с константами `KindName` и отдельный `S3WorkerApiUnreachableRule` (`Kind = "worker-api-unreachable"`, `Target = "s3worker"`, `Id = "worker-api-unreachable:s3worker"`, `Severity = Critical`, условие `snapshot.S3WorkerAddressesKnown && snapshot.S3WorkerActiveAddresses.Count == 0`), зарегистрированных в `CoreModule.AddAdminPanelCore`. Существующий `WorkerApiUnreachableRule` (target `etcdnode`) и тест `AlertCatalogTests.cs` не меняются.

- [ ] **Шаг 1 (красная фаза — тесты).** Создать 3 файла тестов:
  1. `S3ProjectionParserTests.cs` (10 `[Fact]`): `Config_WithoutStateIsActive`, `Config_NonInitializedAndToRemove`, `Nodes_ReadStateResourcesUsageAndPlacement`, `Endpoints_AndLinksAndDenylist`, `ConnectivityAndSync_ReadStatesAndMatrices`, `Secrets_ExposesOnlyRootUserAndKeyNamesPolicies` (вход с `root_password`/`access_key`/`secret_key`, ассерт: в `S3ClusterInfo` только `root_user`, `name`/`policy`, ни одного секретного значения), `PkiKeys_Ignored`, `UnknownKeysAndFields_IncrementUnknownKeys`, `BrokenJson_ProducesParseErrorWithoutThrow`, `EmptyItems_EmptyResult`.
  2. `S3AlertRulesTests.cs` (11 `[Fact]`): `NotInitialized_Info`, `ToRemove_Info`, `NonRunningNode_Critical`, `FreshProvisioning_IsNotAlerted` (нода `PROVISIONING`, `created_unix = nowUnix - 30` → алерта нет; при `nowUnix - 61` → critical), `EndpointsMissing_Critical`, `ConnectivityDown_AndDegraded`, `SyncDiverged_AndLagging`, `SyncStale_AndDiskUsageHigh`, `DiskUsageHigh_ByDeclaredDiskQuota` (`used_bytes > resources.disk`-декларации при `total_bytes > used_bytes` → warning), `SameHost_AndNodeNotInMesh_AndKeyMalformed`, `S3WorkerApiUnreachable_Critical` (`S3WorkerAddressesKnown = true`, пустой `S3WorkerActiveAddresses` → `worker-api-unreachable:s3worker`, target `s3worker`, critical; непустой список или `S3WorkerAddressesKnown = false` → алерта нет). Каждый тест строит `new EtcdSnapshot(...)` с нужным `S3Clusters`, вызывает `rule.Evaluate(snapshot, new AlertContext(null, nowUtc, 3))` и проверяет `Kind`, `Severity`, `Target`, `Id == "kind:target"`, `Remedy`/`RemedyText` непустые.
  3. `S3AlertCatalogTests.cs` (2 `[Fact]`): `Exact_ThirteenS3Kinds` — список 13 правил из `S3AlertRules.cs`, `HaveCount(13)`, уникальность `Kind`, точное совпадение с таблицей `q-s3-alerts.md` (строки `s3-*`); `Exact_OneS3WorkerChannel2Rule` — `new S3WorkerApiUnreachableRule()` при `S3WorkerAddressesKnown = true` и пустом `S3WorkerActiveAddresses` даёт 1 critical-алерт `worker-api-unreachable:s3worker`, не затрагивая `worker-api-unreachable:etcdnode`; при `S3WorkerAddressesKnown = false` алерта нет.
- [ ] **Шаг 2 (красная фаза — ожидаемое падение).** Создать каталог логов `mkdir -p /tmp/datacluster-stage13` (используется всеми последующими командами плана), затем:
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo > /tmp/datacluster-stage13/t2-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage13/t2-red-build.log` → **FAIL** `CS0246` (`S3ProjectionParser`, `S3ClusterInfo`, `S3AlertsOptions`, S3-правила не найдены).
- [ ] **Шаг 3 (зелёная фаза — минимальная реализация).** `S3DomainModels.cs`: записи из «Interfaces»; `S3ProjectionParser.Parse` группирует `PanelKey` по `/s3/clusters/<C>/` (имя — `^[a-z][a-z0-9_]{0,62}$`), читает только известные ключи (`config`, `secrets`, `nodes/<I>/{placement,resources,state,placed_on,usage}`, `links`, `denylist`, `endpoints`, `connectivity`, `sync`), игнорирует `pki/**` и `nodes/<I>/pki` целиком, `secrets` разбирает `JsonDocument` и извлекает только `root_user` и `access_keys[].{name,policy}`, неизвестные ключи/поля считает в `UnknownKeys`, битый JSON превращает в `KeyParseError(key, reason)` без исключения, `state` absent → `"ACTIVE"`. `S3AlertRules.cs`: 13 классов `IAlertRule`, чистые функции по `snapshot.S3Clusters` и `context.NowUtc`; `s3-node-not-running` — Active-кластер, нода `state != "RUNNING"`, кроме `PROVISIONING` с `created_unix` свежее `ProvisioningGraceSec` от `context.NowUtc`; `s3-sync-stale` — Active с RUNNING-нодами и отсутствующим/старым `checked_unix` (> `SyncStaleSec`); `s3-node-disk-usage-high` — `used_bytes/total_bytes > DiskUsagePercent/100` или `used_bytes > resources.disk`-декларации (`GiB × 1024³`); `s3-nodes-same-host` — ≥2 нод с одинаковым `placed_on`; `s3-node-not-in-mesh` — нода без пары в `links`; `s3-key-malformed` — по `snapshot.ParseErrors` с ключом `/s3/clusters/`. В `EtcdSnapshot.cs` добавить три параметра с дефолтами `[]`, `[]`, `false`; создать `S3WorkerApiUnreachableRule` по `q-s3-alerts.md` с проверкой `S3WorkerAddressesKnown && S3WorkerActiveAddresses.Count == 0`; в `CoreModule.cs` зарегистрировать `S3AlertsOptions`, 13 правил `s3-*` и `S3WorkerApiUnreachableRule` отдельно (без правки `AlertCatalogTests.cs`).
- [ ] **Шаг 4 (зелёная фаза — проверка).** Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo` → **EXIT=0**; тесты: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo` → **Passed!**, `Failed: 0`, нет `Skipped`, число `Passed` = базовое + 23.
- [ ] **Шаг 5 (коммит).** `git add` 10 файлов задачи, `git commit -m "Этап 13: Core — проекция S3 и алерты s3-*"`.

---

### Задача 3: Etcd — проекция S3 в снапшоте (TDD)

**Files:**
- Modify: `src/DataCluster.AdminPanel.Etcd/Api/PanelKeyPrefixes.cs`, `SnapshotRefresher.cs`, `SnapshotBuilder.cs`
- Modify: `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotBuilderTests.cs`, `SnapshotRefresherTests.cs`; `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdSnapshotIntegrationTests.cs`

**Interfaces:**
- Consumes: `S3ProjectionParser.Parse`, `S3ProjectionResult`, `S3ClusterInfo` (задача 2); `IChannel1WorkerClient`, `WorkerAddressSelector`, `ActiveWorkerAddress`, `Channel1AgentException`, `Channel1ResponseFormatException`; `PanelKeyPrefixes.All`, `SnapshotRefresher.RefreshOnceAsync`, `SnapshotBuilder.Build`.
- Produces: `PanelKeyPrefixes.All` содержит `/s3/clusters/`; каждый успешный `EtcdSnapshot` несёт разобранные `S3Clusters`, `ParseErrors` от S3-проекции, `S3WorkerActiveAddresses` (только `ACTIVE` из канала 1) и `S3WorkerAddressesKnown` (`true` только при успешном опросе канала 1) для critical-алерта канала 2; `FailTick` и отказ канала 1 сохраняют `S3Clusters`, `S3WorkerActiveAddresses` и `S3WorkerAddressesKnown` прежнего снапшота (или `[]`/`false` при `previous == null`).

- [ ] **Шаг 1 (красная фаза — тесты).** В `SnapshotBuilderTests.cs` добавить `[Fact] Build_PassesS3Clusters` (вызов `SnapshotBuilder.Build(..., s3Clusters, s3WorkerActiveAddresses, s3WorkerAddressesKnown, parseErrors)` → `snapshot.S3Clusters`, `snapshot.S3WorkerActiveAddresses` и `snapshot.S3WorkerAddressesKnown` равны входу). В `SnapshotRefresherTests.cs` добавить `[Fact] RefreshOnce_ReadsS3Prefix_AndPopulatesClusters` (фейк `IAdminPanelDataGateway` возвращает `PanelKey("/s3/clusters/backups/config", "{\"platform\":\"owns3\",\"nodes\":2,\"created_unix\":100}")` и `PanelKey("/s3/clusters/backups/secrets", "{\"root_user\":\"s3w-backups-root\"}")`; фейк `IChannel1WorkerClient` возвращает `ACTIVE` `s3worker-a` и `STALE` `s3worker-b`; ассерт: `PanelKeyPrefixes.All` содержит `/s3/clusters/`, `store.Current.S3Clusters` содержит `backups` с `RootUser="s3w-backups-root"` и без полей секретов, `S3WorkerActiveAddresses` содержит только `s3worker-a`, `S3WorkerAddressesKnown = true`). В `SnapshotRefresherTests.cs` добавить `[Fact] RefreshOnce_UpdatesS3WorkerAlertOnTickUnchanged` (KV и `cluster/*` идентичны на всех тиках, `AlertEngine([new S3WorkerApiUnreachableRule()])`: тик 0 при `previous == null` и отказе канала 1 `Channel1AgentException(503, "secret-body")` → `S3WorkerAddressesKnown = false`, `worker-api-unreachable:s3worker` НЕТ, текст исключения не логируется; тик 1 с `ACTIVE` `s3worker-a` → `S3WorkerAddressesKnown = true`, алерта нет; тик 2 с `{"items":[]}` → `TickUnchanged` сработал, `S3WorkerActiveAddresses` пуст и в `Alerts` появился `worker-api-unreachable:s3worker`; тик 3 с `ACTIVE` `s3worker-a` → алерт исчез; тик 4 с `Channel1AgentException(503, "secret-body")` → `S3WorkerActiveAddresses`/`S3WorkerAddressesKnown` и алерт сохраняются от тика 3). В `EtcdSnapshotIntegrationTests.cs` добавить `[Fact] S3ProjectionKeys_AreReadWithoutSecretExposure` (через `FakeEtcdNodeAgent` с S3-ключами; ассерт: `KeyRequests` содержит `/s3/clusters/`, в сериализованном снапшоте нет `root_password`/`access_key`/`secret_key`, и не запрошены `/workers/coordination/` или `/workers/counts/`).
- [ ] **Шаг 2 (красная фаза — ожидаемое падение).** Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo > /tmp/datacluster-stage13/t3-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage13/t3-red-build.log` → **FAIL** `CS1501`/`CS1061` (`S3Clusters` отсутствует, `Build` не принимает проекцию).
- [ ] **Шаг 3 (зелёная фаза — минимальная реализация).** В `PanelKeyPrefixes.All` добавить `"/s3/clusters/"` и ОБНОВИТЬ существующую проверку точного списка в `SnapshotRefresherTests.cs:49-51` (`PanelKeyPrefixes.All.Should().Equal(...)`, 7 → 8 префиксов, добавить `"/s3/clusters/"`), иначе `Reads_SeededDomain_And_BuildsSnapshot` упадёт; счётчик тестов не меняется. В `SnapshotBuilder.Build` добавить перед `parseErrors` три параметра — `IReadOnlyList<S3ClusterInfo> s3Clusters`, `IReadOnlyList<ActiveWorkerAddress> s3WorkerActiveAddresses` и `bool s3WorkerAddressesKnown` — и передать их в `EtcdSnapshot`, а также ОБНОВИТЬ существующий вызов в `SnapshotBuilderTests.cs:15-18` (`Build_AssemblesAllParts`: добавить `[]`, `[]`, `false` перед `parseErrors`, 10 → 13 аргументов), иначе сборка упадёт с `CS7036`. В `SnapshotRefresher` добавить в конец необязательные параметры `IChannel1WorkerClient? channel1 = null, WorkerAddressSelector? selector = null` (18 существующих вызовов конструктора в `SnapshotRefresherTests.cs` остаются совместимыми); в `RefreshOnceAsync` ПОЛУЧИТЬ `s3WorkerActiveAddresses` и `s3WorkerAddressesKnown` ДО ветки `TickUnchanged` (`SnapshotRefresher.cs:145-161`): при непустых зависимостях вызвать `channel1.GetWorkersAsync("s3worker", ct)` + `selector.Select(...)` и выставить `s3WorkerAddressesKnown = true` только при успешном ответе; при `Channel1AgentException`, `Channel1ResponseFormatException`, `WorkerApiUnavailableException` (отказ канала 1, включая первый тик при `previous == null`) НЕ обнулять адреса и НЕ менять снапшот/алерт — взять `previous?.S3WorkerActiveAddresses ?? []`, `previous?.S3WorkerAddressesKnown ?? false` и зафиксировать отказ только в диагностике без деталей тела и секретов (`arch/adminpanel/processes/m-worker-address-failover.md`); успешный ответ с пустым списком `ACTIVE` даёт `s3WorkerAddressesKnown = true` и пустой `s3WorkerActiveAddresses` (поднимает `worker-api-unreachable:s3worker`); затем `var s3Items = Prefix(items, "/s3/clusters/");` включить эту пару в `reads` (для `TickUnchanged`), вызвать `var s3Projection = S3ProjectionParser.Parse(s3Items);`, добавить `s3Projection.Errors` в `parseErrors`; в ветке `TickUnchanged` обновить `refreshed = lastApplied with { BuiltAtUtc = now, EtcdStatus = etcd, WorkerEndpoints = discovered, WorkerHealth = LiveHealth(...), S3WorkerActiveAddresses = s3WorkerActiveAddresses, S3WorkerAddressesKnown = s3WorkerAddressesKnown }` (по образцу `WorkerEndpoints = discovered`) и пересчитать алерты; при пересборке передать `s3Projection.Clusters`, `s3WorkerActiveAddresses` и `s3WorkerAddressesKnown` в `SnapshotBuilder.Build`; в `FailTick` сохранить `previous?.S3Clusters ?? []`, `previous?.S3WorkerActiveAddresses ?? []` и `previous?.S3WorkerAddressesKnown ?? false`.
- [ ] **Шаг 4 (зелёная фаза — проверка).** Сборка и тесты юнитов (`dotnet build`/`dotnet test --no-build` для `DataCluster.AdminPanel.UnitTests`), затем сборка и тесты `DataCluster.AdminPanel.IntegrationTests --filter "FullyQualifiedName~EtcdSnapshotIntegrationTests"` → все `Passed!`, `Failed: 0`, нет `Skipped`.
- [ ] **Шаг 5 (коммит).** `git add` 6 файлов задачи, `git commit -m "Этап 13: проекция S3 в снапшоте панели"`.

---

### Задача 4: Etcd — клиент канала 2 к S3Worker (TDD)

**Files:**
- Create: `src/DataCluster.AdminPanel.Etcd/Api/Channel2S3WorkerClient.cs`
- Test: `src/tests/DataCluster.AdminPanel.UnitTests/Channel2S3WorkerClientTests.cs`

**Interfaces:**
- Consumes: `IChannel1WorkerClient.GetWorkersAsync(string, CancellationToken)` → `IReadOnlyList<WorkerAddressStatusItem>`, `WorkerAddressSelector.Select`, `WorkerTypes`, `WorkerApiResult`, `WorkerApiUnavailableException`, `WorkerTlsHandler`, `WorkerApiOptions.TimeoutSec` (HEAD этапа 12).
- Produces:
  - `public sealed class Channel2AgentException(int statusCode, string body) : Exception` (не-2xx ответ воркера);
  - `public interface IChannel2S3WorkerClient { Task<WorkerApiResult> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct); }`;
  - `public sealed class Channel2S3WorkerClient(IChannel1WorkerClient channel1, WorkerAddressSelector selector, IHttpClientFactory factory, IOptions<WorkerApiOptions> options) : IChannel2S3WorkerClient`;
  - `public const string HttpClientName = "s3workers"` — именованный mTLS-клиент с `WorkerTlsHandler` (регистрация в задаче 5).

- [ ] **Шаг 1 (красная фаза — тесты).** Создать `Channel2S3WorkerClientTests.cs` (6 `[Fact]`, фейки `IChannel1WorkerClient` и `HttpMessageHandler`):
  1. `Send_UsesOnlyActiveAddresses_InOrdinalOrder` — канал 1 возвращает `ACTIVE` `s3worker-b`, `ACTIVE` `s3worker-a`, `STALE` `s3worker-c`; ассерт: запрос ушёл на `https://s3worker-a:8080/api/s3/clusters`, `STALE` не вызывался;
  2. `Send_FailsOverToNextActive_OnHttpRequestException` — первый адрес бросает `HttpRequestException`, второй отвечает 201 → результат 201;
  3. `Send_FailsOver_On401Or403_AndTreatsOtherStatusesAsResult` — 401 на первом, 409 на втором → `Channel2AgentException(409, body)`, третий не вызывался;
  4. `Send_ThrowsWorkerApiUnavailable_WhenNoActiveAddresses` — `items:[]` и только `STALE`/`UNREACHABLE` → `WorkerApiUnavailableException`, HTTP-клиент не вызывался;
   5. `Send_SerializesBodyAsJson_AndNeverRetriesAfterResponse` — `POST` с объектом тела, один вызов, тело JSON сериализовано, десериализуется в исходный объект.
   6. `Send_MapsChannel1FailuresToWorkerApiUnavailable` — `GetWorkersAsync` бросает `Channel1AgentException(503, "secret-body")` и `Channel1ResponseFormatException` → `SendAsync` бросает `WorkerApiUnavailableException` без деталей тела (проверка: текст исключения не содержит `secret-body`), HTTP-клиент не вызывался.
- [ ] **Шаг 2 (красная фаза — ожидаемое падение).** `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo > /tmp/datacluster-stage13/t4-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage13/t4-red-build.log` → **FAIL** `CS0246` (`Channel2S3WorkerClient`, `IChannel2S3WorkerClient`).
- [ ] **Шаг 3 (зелёная фаза — минимальная реализация).** `Channel2S3WorkerClient.SendAsync`: каждый вызов получает список через `channel1.GetWorkersAsync("s3worker", ct)` и `selector.Select(...)`, при пустом списке бросает `WorkerApiUnavailableException("no active s3worker addresses")`; исключения канала 1 `Channel1AgentException` и `Channel1ResponseFormatException` перехватываются и приводятся к `WorkerApiUnavailableException("channel 1 unavailable for s3worker addresses")` без деталей тела и секретов (`arch/adminpanel/02-etcd-contract.md` §7, `processes/m-worker-address-failover.md`); по порядку `Ordinal` шлёт запрос через `factory.CreateClient(HttpClientName)` (`Timeout = TimeSpan.FromSeconds(options.Value.TimeoutSec)` при `> 0`), `new Uri(new Uri(address), path)`, JSON-тело с `application/json` при `body is not null`; `HttpRequestException`, `TaskCanceledException` при `!ct.IsCancellationRequested`, 401 и 403 → следующий адрес; любой другой HTTP-статус ≥ 400 → `Channel2AgentException(status, body)`; 2xx → `WorkerApiResult(status, body)`. Тела ответов и исключения с деталями в логи не писать.
- [ ] **Шаг 4 (зелёная фаза — проверка).** `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.UnitTests -c Release --nologo` → **EXIT=0**; `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~Channel2S3WorkerClientTests"` → **Passed!**, 6/6, нет `Skipped`; полная серия юнитов → **Passed!**, `Failed: 0`.
- [ ] **Шаг 5 (коммит).** `git add` 2 файла задачи, `git commit -m "Этап 13: клиент канала 2 к S3Worker"`.

---

### Задача 5: Api — REST `/api/s3/*` и сводка S3 (TDD)

**Files:**
- Create: `src/DataCluster.AdminPanel.Api/Operations/S3Dtos.cs`, `S3Commands.cs`, `S3Module.cs`
- Create: `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeS3Worker.cs`, `S3SectionIntegrationTests.cs`
- Modify: `src/DataCluster.AdminPanel.Api/Program.cs`, `Inspection/OverviewQuery.cs`
- Modify: `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeAdminPanelBackend.cs`, `src/tests/DataCluster.AdminPanel.UnitTests/Inspection/OverviewMapperTests.cs`

**Interfaces:**
- Consumes: `IChannel2S3WorkerClient`, `Channel2AgentException`, `WorkerApiUnavailableException` (задача 4); `ISnapshotStore`, `EtcdSnapshot.S3Clusters`, `S3ClusterInfo` (задача 3); `WorkerProblemDetails`, `OperationsModule.Error` (`OperationsModule.cs:123-143`).
- Produces: 12 эндпоинтов из задачи 1; `S3Commands` с методами `ListAsync`, `GetAsync`, `CreateAsync`, `DeleteAsync`, `AddNodeAsync`, `RemoveNodeAsync`, `UpdateResourcesAsync`, `PutLinksAsync`, `DenyAsync`, `AllowAsync`, `RotationsAsync`, `SyncProbeAsync`; `OverviewDto.S3` (`OverviewS3Dto(ClustersTotal, NodesRunning, NodesTotal, AlertsCritical, AlertsWarning)`).

**Таблица проксирования канала 2 (пути воркера — `arch/s3worker/07-api.md` §1):**

| Путь панели | Метод + путь S3Worker | Тело, которое шлёт панель |
|---|---|---|
| `/api/s3/clusters` | `POST /api/s3/clusters` | `{"name","platform":"owns3","instances","etcdBackup"}` |
| `/api/s3/clusters/{cluster}` | `DELETE /api/s3/clusters/{c}` | — |
| `/api/s3/clusters/{cluster}/nodes` | `POST /api/s3/clusters/{c}/nodes` | `{"name","placement","resources"}` |
| `/api/s3/clusters/{cluster}/nodes/{node}` | `DELETE /api/s3/clusters/{c}/nodes/{n}` | — |
| `/api/s3/clusters/{cluster}/nodes/{node}/resources` | `PUT /api/s3/clusters/{c}/nodes/{n}/resources` | `{"cpu"?,"mem"?,"disk"?}` (`"8Gi"` для `memGi`/`diskGi`) |
| `/api/s3/clusters/{cluster}/links` | `PUT /api/s3/clusters/{c}/links` | `{"links":[{"a","b"}]}` |
| `/api/s3/clusters/{cluster}/nodes/{node}/deny` | `POST /api/s3/clusters/{c}/nodes/{n}/deny` | — |
| `/api/s3/clusters/{cluster}/nodes/{node}/allow` | `POST /api/s3/clusters/{c}/nodes/{n}/allow` | — |
| `/api/s3/clusters/{cluster}/rotations` | `POST /api/s3/clusters/{c}/rotations` | — |
| `/api/s3/clusters/{cluster}/sync-probe` | `POST /api/s3/clusters/{c}/sync-probe` | — |

- [ ] **Шаг 1 (красная фаза — тесты и фейк).** Создать `FakeS3Worker.cs` (In-process HTTPS, `ClientCertificateMode.RequireCertificate`, проверка цепочки по CA и CN `adminpanel`: нет серта → 401, чужой CN → 403; 10 маршрутов из таблицы выше; `StartAsync` после старта задаёт `backend.WorkersJson` с единственным `ACTIVE` `s3worker-a` на свой фактический URL). Расширить `FakeAdminPanelBackend` полями `S3WorkerStatus`, `S3WorkerBody`, `S3WorkerRoutes`, `S3WorkerBodies`. Создать `S3SectionIntegrationTests.cs` (5 `[Fact]` по шаблону `WorkerManagementIntegrationTests.cs`: `try/catch` + `fixture.MarkFailed()`, `PanelFactory`, `POST /api/auth/login`):
  1. `S3ClusterListAndDetails_ComeFromSnapshot_WithoutSecrets` — `Keys` с `/s3/clusters/backups/{config,secrets,nodes/east1/state,connectivity,sync}`; `GET /api/s3/clusters` → 200 сводка, `GET /api/s3/clusters/backups` → 200 детали с `rootUser`/`accessKeys[].name/policy`, в обоих телах нет `root_password`, `access_key`, `secret_key`, `private_key_pem`; `GET /api/s3/clusters/absent` → 404.
  2. `CreateCluster_ProxiesToChannel2_WithPlatformOwns3` — `POST /api/s3/clusters {"name":"backups","etcdBackup":true,"instances":[...]}` → 201; `S3WorkerRoutes` содержит `POST /api/s3/clusters`, тело содержит `"platform":"owns3"` и `"etcdBackup":true`; `S3WorkerStatus=422` → 422; `S3WorkerStatus=409` → 409; невалидное имя → 400 без вызова воркера.
  3. `DeleteAndAllMutations_ProxyStatusesAndPaths` — по очереди `DELETE /api/s3/clusters/backups` (202), `POST .../nodes` (201), `DELETE .../nodes/east1` (202), `PUT .../nodes/east1/resources` (200), `PUT .../links` (202), `POST .../nodes/east1/deny` (202), `.../allow` (202), `POST .../rotations` (201), `POST .../sync-probe` (202); ассерт путей/тел в `S3WorkerRoutes`/`S3WorkerBodies`; при `S3WorkerStatus=404` → 404, `503` → 503.
  4. `S3Mutations_RequireActiveChannel1Address_AndExpose401OnlyForCookie` — `WorkersJson = {"items":[]}` → все мутации 503, `GET /api/auth/me` → 200; без cookie `GET /api/s3/clusters` → 401.
  5. `Overview_IncludesS3Summary_AndAlertsIncludeS3Kinds` — `GET /api/overview` → поле `s3` с числами кластеров и critical/warning; `GET /api/alerts?kind=s3-node-not-running` → алерты из Snapshot.
  В `OverviewMapperTests.cs` добавить `[Fact] Map_IncludesS3Summary` (2 кластера, 3 ноды, 2 RUNNING, 1 critical `s3-*`, 1 warning `s3-*` и 1 critical `worker-api-unreachable:s3worker` → `s3.alertsCritical = 2`, `s3.alertsWarning = 1`; алерт `worker-api-unreachable:etcdnode` в счётчики S3 не входит).
- [ ] **Шаг 2 (красная фаза — ожидаемое падение).** Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --nologo > /tmp/datacluster-stage13/t5-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage13/t5-red-build.log` → **FAIL** `CS0246`/`CS1061` (`S3Commands`, `OverviewDto.S3`, поля `FakeAdminPanelBackend` ещё не объявлены).
- [ ] **Шаг 3 (зелёная фаза — минимальная реализация).** `S3Dtos.cs`: response-DTO и request-DTO с ТОЧНЫМ составом полей из задачи 1 шаг 4 (все ответные поля — camelCase; маппер `S3Dtos.FromCore`), request-DTO с валидацией имени `^[a-z][a-z0-9_]{0,62}$` и 0..9 инстансов (400 при нарушении). `S3Commands.cs`: `ListAsync`/`GetAsync` читают `store.Current` (503 при `null`, 404 при отсутствии кластера); мутации формируют JSON по таблице и вызывают `_channel2.SendAsync`, `Channel2AgentException` → `WorkerProblemDetails(e.StatusCode, e.Body)`, `WorkerApiUnavailableException` (включая приведённые к нему отказы канала 1 из задачи 4) → сбой 503. `S3Module.cs`: `MapS3Api()` маппит 12 маршрутов, экранирует `cluster`/`node` через `Uri.EscapeDataString`, отдаёт `Results.Text(problem.Body, "application/problem+json", Encoding.UTF8, problem.StatusCode)` или 503 без деталей тела. В `Program.cs` зарегистрировать `AddHttpClient(Channel2S3WorkerClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(sp => new WorkerTlsHandler(sp.GetRequiredService<WorkerTlsMaterial>()))`, `AddSingleton<Channel2S3WorkerClient>()`, `AddSingleton<IChannel2S3WorkerClient>(...)`, `AddSingleton<S3Commands>()`, `app.MapS3Api()`. В `OverviewQuery.cs` добавить `OverviewS3Dto S3` в `OverviewDto` и подсчёт `S3.AlertsCritical`/`S3.AlertsWarning` в `OverviewMapper.Map` по правилу `Kind.StartsWith("s3-", StringComparison.Ordinal) || Target == "s3worker"` (включая `worker-api-unreachable:s3worker`, исключая `worker-api-unreachable:etcdnode`), а также `ClustersTotal`/`NodesRunning`/`NodesTotal` по `snapshot.S3Clusters`.
- [ ] **Шаг 4 (зелёная фаза — проверка).** Сборка и тесты `DataCluster.AdminPanel.UnitTests` → **Passed!**, `Failed: 0`, базовое + 1; сборка и полная серия `DataCluster.AdminPanel.IntegrationTests --no-build` → **Passed!**, `Failed: 0`, базовое + 5, нет `Skipped`.
- [ ] **Шаг 5 (коммит).** `git add` 9 файлов задачи, `git commit -m "Этап 13: REST API S3-раздела панели"`.

---

### Задача 6: SPA — S3-раздел (TDD)

**Files:**
- Modify: `frontend/src/api/dto.ts`, `api/queries.ts`, `App.tsx`, `layout/AppLayout.tsx`, `pages/OverviewPage.tsx`
- Create: `frontend/src/utils/s3Validation.ts`, `utils/s3Validation.test.ts`, `pages/S3ClustersPage.tsx`, `pages/S3ClusterDetailsPage.tsx`

**Interfaces:**
- Consumes: 12 эндпоинтов из задачи 5; `apiFetch`, `assertSameOriginRelativePath` (`api/client.ts:43-47`), `usePollingMs`, `LoadState`, `formatUnix`, `ApiError`.
- Produces: `S3ClusterSummaryDto`, `S3ClusterDto`, `S3NodeDto`, `S3PlacementDto`, `S3ResourcesDto`, `S3UsageDto`, `S3AccessKeyMetaDto`, `S3ReplicationLinkDto`, `S3ConnectivityDto`, `S3SyncPairDto`, `S3SyncDto`, `CreateS3ClusterPanelRequest`, `OverviewS3Dto`; `useS3Clusters()`, `useS3Cluster(name)`, функции `createS3Cluster`, `deleteS3Cluster`, `addS3Node`, `removeS3Node`, `updateS3Resources`, `putS3Links`, `denyS3Node`, `allowS3Node`, `requestS3Rotations`, `requestS3SyncProbe`; `clusterState`, `validateCreateRequest`, `diskUsagePercent`.

- [ ] **Шаг 1 (красная фаза — тесты).** Создать `s3Validation.test.ts` (6 `it`): `clusterState` (`undefined` → `'ACTIVE'`, `NOT_INITIALIZED`, `TO_REMOVE`); `validateCreateRequest` принимает 0 инстансов и валидные имена, отклоняет пустое/невалидное имя, >9 инстансов, дубли имён, пустой placement; `diskUsagePercent(usage: S3UsageDto): number | null` использует `usage.usedBytes`/`usage.totalBytes` и возвращает `null` при `totalBytes<=0`.
- [ ] **Шаг 2 (красная фаза — ожидаемое падение).** `cd frontend && npm run test > /tmp/datacluster-stage13/t6-red-vitest.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage13/t6-red-vitest.log` → **FAIL** `Cannot find module './s3Validation'`.
- [ ] **Шаг 3 (зелёная фаза — минимальная реализация).** `s3Validation.ts`: чистые функции с сигнатурами из «Interfaces» (зеркало валидации `arch/s3worker/07-api.md` §3). `dto.ts` и `queries.ts`: S3 DTO и 12 вызовов через `apiFetch` с относительными путями. `S3ClustersPage.tsx`: таблица (имя, state-бейдж, `nodesRunning/nodesTotal`, `endpoints`, `connectivityState`, `syncState`, `etcdBackup`), кнопка «Создать кластер» → модал с `etcdBackup` и динамическим списком инстансов 0..9 (имя, `docker_host`, `cpu`/`memGi`/`diskGi`), ошибки 400/409/422/503 в `<Alert color="red">`, после успеха инвалидация `['s3-clusters']`. `S3ClusterDetailsPage.tsx`: шапка (state, `etcdBackup`, `endpoints`), карточка «Креды клиентской грани» (`rootUser` + `accessKeys[].{name,policy}`; подпись «значения секретов не отдаются»), кнопки «Проверить сейчас» (`sync-probe`), «Ротация секретов» (confirm), «Удалить кластер» (confirm о потере данных), вкладки «Ноды» (state/placed_on/placement/resources/usage%, Deny/Allow, «Добавить ноду», «Изменить ресурсы», «Убрать ноду» с confirm), «Репликация» (таблица пар + редактор `PUT links`), «Связность и синхронность» (матрица `connectivity.links`, `sync.pairs`); `canMutate = state === 'ACTIVE'`. `App.tsx`: маршруты `/s3`, `/s3/:cluster`; `AppLayout.tsx`: пункт «S3»; `OverviewPage.tsx`: карточка S3 (`clustersTotal`, `nodesRunning/nodesTotal`, критические/предупреждающие алерты S3).
- [ ] **Шаг 4 (зелёная фаза — проверка).** В `frontend` отдельными командами: `npm run test` → все `Test Files` passed, `Tests` = базовое + 6, `Failed: 0`; `npm run typecheck` → EXIT=0; `npm run build` → EXIT=0.
- [ ] **Шаг 5 (коммит).** `git add` 9 файлов задачи, `git commit -m "Этап 13: UI S3-раздела админ-панели"`.

---

### Задача 7: Ревью этапа и гейты приёмки

**Files:**
- Create (не коммитить, удалить после приёмки): `docs/superpowers/2026-12-20-datacluster-s3worker/stage-13/review.md` (ревью плана) и отдельные файлы ревью канона/кода каждой задачи и ревью этапа по `ROLE_REVIEWER.md` «Отчёт и ответ»
- Проверяемые файлы: все из задач 1–6.

**Предусловие:** лид подтвердил слот для тяжёлых прогонов (один в момент времени); внешний образ `owns3:dev` из `../OwnS3` присутствует (предусловие интеграционных серий).

- [ ] **Шаг 1.** Ревью плана — `stage-13/review.md`; ревью канона и кода каждой задачи и ревью этапа целиком — в СВОИ ОТДЕЛЬНЫЕ ФАЙЛЫ по `ROLE_REVIEWER.md` «Отчёт и ответ» (общий файл на несколько задач/этапов не используется; отчёты не коммитятся и удаляются после приёмки).
- [ ] **Шаг 2.** Гейты по порядку из раздела «Измеримые критерии готовности»: Release-сборка → юнит-серии → SPA (`test`, `typecheck`, `build`) → `DataCluster.E2ePrepare` → интеграционные серии (`AdminPanel`, `EtcdNode`) по очереди с own-only зачисткой и телеметрией → приёмочный прогон панели (S3-раздел: ручной заказ etcd-backup кластера, отображение составов/статусов/алертов; подтверждённая выгрузка DR-слепка — зона этапа 14). Сборка и тесты отдельными командами, тесты `--no-build`, env-префикс, budgets не менять, скипов нет.

---

## Измеримые критерии готовности

Все команды запускаются только в фоне, полный вывод — в `/tmp/datacluster-stage13/` (каталог создаётся в шаге 2 задачи 2: `mkdir -p /tmp/datacluster-stage13`), ожидание ≤ 30 с, env-префикс при самой команде, сборка и тесты — отдельными командами. Число `+N` отсчитывается от базового прогона, зафиксированного перед красной фазой соответствующей задачи.

| # | Команда | Ожидаемый результат |
|---|---|---|
| 1 | `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo` | `Build succeeded`, `0 Warning(s)`, `0 Error(s)` (`TreatWarningsAsErrors=true`) |
| 2 | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo` | `Passed!`, `Failed: 0`, нет `Skipped`, число `Passed` = базовое + 38 (23 `S3/` + 3 `SnapshotRefresher` + 8 `Channel2S3WorkerClient` + 1 `SnapshotBuilder` + 1 `OverviewMapper` + 2 `S3Commands`) |
| 3 | По очереди для `p` в `Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel S3Worker`: `DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo` | Все 8 серий: `Passed!`, `Failed: 0`, нет `Skipped` |
| 4 | `cd frontend && npm run test` (далее `npm run typecheck`, `npm run build` — отдельными командами) | `Test Files` все passed, `Tests` = базовое + 6, `Failed: 0`; `tsc` EXIT=0; `vite build` EXIT=0 |
| 5 | `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` | `[PHASE] e2e-prepare: done`, образы `datacluster/etcdnode:dev`, `datacluster/s3worker:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev` в `docker images` |
| 6 | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo` | `Passed!`, `Failed: 0`, нет `Skipped`, число `Passed` = базовое + 7 (1 проекция + 6 S3-раздел) |
| 7 | `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo` | `Passed!`, `Failed: 0`, нет `Skipped` |
| 8 | После каждой интеграционной серии: `docker ps -a --filter 'name=dcadm-' --format '{{.Names}}'`; `docker network ls --filter 'name=datacluster-test-' --format '{{.Name}}'` | Оба вывода пустые (own-only зачистка, ассерт чистоты в teardown) |
| 9 | Приёмочный прогон панели (compose старт-панели → `/api/start` → вход `POST /api/auth/login` → `GET /api/s3/clusters`, `POST /api/s3/clusters` с `etcdBackup:true`, `GET /api/s3/clusters/<C>`, `GET /api/alerts`, `GET /api/overview`; повторный `/api/start`, `/api/export`, `/api/stop`, own-only зачистка) | `200` на чтениях, `201` на создании etcd-backup кластера, `s3` в overview, в ответах нет `root_password`/`access_key`/`secret_key`/`client_ca_pem`/`key_pem`; повторный старт — «уже запущено»; export — ZIP; после зачистки нет остатков контейнеров/сетей |
| 10 | `grep -n "/workers/coordination/\|/workers/counts/" src/DataCluster.AdminPanel.Etcd/Api/PanelKeyPrefixes.cs` | 0 совпадений (адреса/статус не из etcd) |
| 11 | `grep -Fc '"/s3/clusters/"' src/DataCluster.AdminPanel.Etcd/Api/PanelKeyPrefixes.cs` | `1` (`PanelKeyPrefixes.All` содержит `/s3/clusters/`) |

## Гейты, риски и откат

### Гейты

1. **Spec-first:** задача 1 принята ревью до любой правки кода.
2. **TDD:** каждая кодовая задача (2–6) имеет зафиксированный красный прогон с конкретной причиной падения перед зелёной реализацией.
3. **Ревью:** `stage-13/review.md` на план; отдельные файлы на ревью канона/кода каждой задачи и ревью этапа по `ROLE_REVIEWER.md` «Отчёт и ответ», вердикт «принимается», файлы ревью не коммитятся и удаляются после приёмки.
4. **Гейты панели/развёртывания:** Release → юнит-серии → SPA → `DataCluster.E2ePrepare` → интеграционные серии → приёмочный прогон панели; тяжёлые прогоны по очереди после подтверждения слота лидом.
5. **Изоляция и телеметрия:** own-only GUID-имена, динамические порты, teardown при любом исходе, логи/inspect до удаления, артефакты `/tmp/datacluster-*`, `[PHASE]` при фазе > 60 с, без скипов, budgets не менять.

### Риски

| Риск | Последствие | Обнаружение | Митигация |
|---|---|---|---|
| Утечка `secrets`/`pki` из `/s3/clusters/` в API/UI/логи | Компрометация кредов и репликационного PKI кластера | Тесты 1 задачи 2, 1 задачи 3, 1 задачи 5; ревью `p-s3-domain-projection.md` | Парсер извлекает только `root_user` и `access_keys[].{name,policy}`, `pki/**` игнорирует, сырые значения не логируются |
| Панель начнёт читать `/workers/coordination/**` или писать в etcd | Нарушение «EtcdNode — единственный прямой клиент etcd» | Критерии 10–11, тест 1 задачи 3, ревью `PanelKeyPrefixes.All` | Только `/s3/clusters/` read-only; мутации — только канал 2 |
| Канал 2 получит адрес `STALE`/`UNREACHABLE` или неверный серт | Запрос уйдёт на мёртвый воркер / 503 панели | Тесты 1–4 задачи 4, ревью `o-s3-worker-channel2.md` | `WorkerAddressSelector` (только `ACTIVE`, `https`, `Ordinal`), mTLS `WorkerTlsHandler`, failover на сетевой сбой и 401/403 |
| Повтор мутации после полученного ответа канала 2 | Двойная заявка/перезапись | Тест 5 задачи 4 | Failover только до получения HTTP-ответа; любой ответ пробрасывается без повтора |
| Расхождение фейка `FakeS3Worker` с `arch/s3worker/07-api.md` §1 | Ложный зелёный интеграционный тест | Ревью фейка против канона | Фейк повторяет пути, CN `adminpanel` и коды канона один-в-один |
| На базе нет 8 маршрутов воркера из этапов 10–11 | Часть мутаций вернёт 404 в живом контуре до этапа 14 | Приёмочный прогон | Панель реализует полный контракт и пробрасывает 404 как есть; живое полное управление — этап 14 |
| Недоступен `owns3:dev` или registry | Интеграционные серии/prepare не пройдут | Первый тяжёлый прогон, fail-fast | Обход только через `/tmp` без правок репозитория и без подмены результата; при недоступности апстрима — останов и доклад лиду |

### Откат

- Обратимость кода/канона: каждая задача — отдельный коммит в `feat-s3worker-stage-13`; откат одной задачи — `git revert <commit>` (порядок: 5 → 6 → 4 → 3 → 2 → 1). Миграций БД, удаления данных etcd и изменений `/settings/**` нет.
- Откат приёмочного прогона: `POST /api/stop` (self-stop панели), затем own-only удаление контейнеров `adminpanel-<i>`, `etcd-node-*`, `etcd-seed`, `s3worker-*`, их томов и сети контура; артефакты `/tmp/datacluster-*` сохраняются до разбора при падении.
- При обнаружении ошибки в чужом каноне (`arch/etcdnode/**`, `arch/s3worker/**`, `arch/s3-clusters/**`): канон первичен, остановить задачу и доложить лиду, не править «заодно».

## Самопроверка

1. **Покрытие спека:** §3.1 → задачи 1–5; §3.4 → 1, 4, 5; §5 (п. 5) → 1, 2, 5, 6; §6.2 → 5, 6; §7 → 7; §8 этап 13 → все задачи. Вне объёма (`/settings/**`, этап 14) в задачах отсутствует.
2. **Скан на заглушки:** `TBD`, «разобраться по месту», «при необходимости» отсутствуют; все пути, сигнатуры и коды конкретны; типы `S3ProjectionResult`, `S3ClusterInfo`, `IChannel2S3WorkerClient`, `OverviewS3Dto` согласованы между задачами 2–6.
3. **Порядок и параллельность:** задача 1 до кода; 2 ‖ 4 ‖ 6; 3 после 2 (параллельно с 4 и 6); 5 после 3 и 4; пересечений по файлам у параллельных задач нет; тяжёлые прогоны по очереди после слота лида.
4. **Непроверено при написании плана:** сборки, тесты, ревью и приёмка не запускались; фактические базовые счётчики тестов и доступность docker/registry фиксируются executor'ом на первом прогоне.
