# Этап 14: новый контракт имён членов (нод) EtcdNode — План

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Заменить порядковое имя `etcd-node-<k>` на контракт имени **ровно из трёх частей** — имя компонента, 16-битный идентификатор установки (случайный, один на кластер, генерируется seed-контейнером при старте) и полностью случайный идентификатор ноды, исключающий повтор имён при замене члена и между установками.

**Architecture:** Спека (уже обновлена в рабочем дереве) → канон `arch/` → production-код → юнит-тесты ∥ интеграционные фикстуры/риги → гейты и приёмка. `k` исключён полностью: состояние и размещение узла хранятся в `/etcd/nodes/<n>/{state,placed_on}`, где `<n>` — случайный идентификатор из имени `etcd-node-<i>-<n>`; реестр **текущих** выданных имён `/etcd/nodes/used/<name>` очищается вместе с томбстоунами после успешного добавления нового члена; все сетевые, контейнерные, томные и etcd-идентификаторы строятся из полного имени/`<n>`.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), Docker, etcd v3.5.21, xUnit, Testcontainers.

**Spec:** `docs/superpowers/2026-12-20-etcd-gateway/spec.md` (актуальная рабочая копия в worktree; таргетное дополнение по явному требованию пользователя — задача 1).

**База:** ветка `feat-etcd-gateway`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`; HEAD `1a437ec` (спека с решением №5), канон `e8e5fde`, ядро `808666f`, production `26120a4`; задачи 1–3 и production-часть 4 уже закоммичены, адаптация юнитов задачи 5 выполнена в рабочем дереве (1178 passed, `stage-14/task-5-report.md`). Остаток плана: уточнить контракт decisions №5 в production (задача 4) и юнитах (задача 5), адаптировать интеграции (задача 6), пройти гейты (задача 7).

## Глобальные ограничения

- Канон `arch/` — единственный источник истины; контракт фиксируется в `arch/` **до** кода; факты не дублируются, ссылки строго иерархичны (родитель / сосед / непосредственный ребёнок).
- Комментарии и документация — по-русски, идентификаторы в коде — на английском; `TreatWarningsAsErrors=true`; без P/Invoke, без новых NuGet-пакетов, без правок budgets/таймаутов.
- Компоненты только в docker; тесты — полная изоляция (GUID/уникальный `RunTag`), полный teardown, динамические порты, обязательная телеметрия, без `Skip`.
- План НЕ чинит падение 6 тестов `MembershipProcessTests` (кроме неизбежной адаптации рига под новые имена), НЕ добавляет диагностические логи расследования (это возврат к гейту этапа 13 части 1 **после** реализации настоящего плана), не трогает `stage-13/plan-2.md`, `stage-13/plan-3.md`, не коммитит.
- Любые команды/скрипты — только в фоне (`run_in_background: true`), фиксировать `job id`, `job_output` с `wait` ≤ 30 с, полный вывод в файл `/tmp/datacluster-stage14-checks/*.log`.

## Чек-лист разделов плана

- [x] Требование пользователя и точный формат имени
- [x] Базовое состояние и счётчики на HEAD `1a437ec` / `26120a4`
- [x] Состав задач, порядок и параллельность
- [x] Таблица «спека → задача»
- [x] Детальное описание задач (шаги, файлы, команды, счётчики, красная/зелёная фазы, критерии готовности)
- [x] Гейты и приёмка
- [x] Телеметрия, зачистка docker, откат
- [x] Границы плана и вопросы на решение лида

---

## 1. Требование пользователя и точный формат имени

**Буквальное требование (источник решения):**
> «Имя члена/ноды должно включать: имя компонента, идентификатор установки (случайный, один на весь кластер, задаётся seed-контейнером при его старте, случайная генерация, 16 бит), идентификатор ноды (полностью случайный — нода не должна повторяться с другими нодами того же компонента и установки)».

**Область (решение пользователя №2):** всё, что создаёт EtcdNode — managed-члены, их контейнеры/сервисы, тома `-data`/`-snapshots`, имена агентов (`/etcd/instances/<name>`), записи discovery (`/etcd/api/<name>`), SAN, пробы и доставка пароля. Seed (`etcd-seed`) и внешние/стендовые узлы (`etcd1/2/3`) создаются поставкой, а не EtcdNode, и остаются без изменений: seed — якорь бутстрапа для стартовой панели и compose; их имена зафиксированы в `arch/startup-panel/**`, `deploy/etcd/**`.

### 1.1. Точный формат (единственное место — `arch/etcdnode/04-placement.md` §2.1)

```
etcd-node-<i>-<n>
```

| Сегмент | Формат | Источник / правило |
|---|---|---|
| `etcd-node` | префикс компонента | имя компонента EtcdNode; зарезервировано в `/settings/services/**` (`arch/etcdnode/00-etcd-contract.md` §6) |
| `<i>` | `[0-9a-f]{4}` (4 строчных hex, 16 бит, ведущие нули сохраняются) | идентификатор установки `0x0000..0xffff`, один на кластер; генерируется seed-контейнером **при его старте** из `RandomNumberGenerator.GetBytes(2)` (`ushort`), публикуется через etcd-ключ `/settings/etcdnode/installationId` |
| `<n>` | `[0-9a-f]{16}` (16 строчных hex, 64 бит) | полностью случайный идентификатор ноды: `RandomNumberGenerator.GetBytes(8)` → `ulong`, формат `x16`; генерируется **заново при каждом добавлении члена** (включая полную замену) и проверяется на уникальность |

Полная формальная грамматика: `^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$` — **ровно три части, `k` исключён полностью** (решения пользователя №1, №4).
Пример: `etcd-node-00a3-7f3c9a21b4e60d58` (31 символ; volume `…‑data` = 36, `…‑snapshots` = 41 ≤ 63 по RFC 1123 DNS-label; `<n>` = `7f3c9a21b4e60d58`).

### 1.1.1. Ключи состояния по `<n>`, реестр текущих имён и детерминированный выбор кандидата (канон: `00-etcd-contract.md` §1/§5, `04-placement.md` §2.1, `processes/a-membership.md` A0/A4/A5/A6, `processes/b-node-supervisor.md` B3, `processes/d-seed-lifecycle.md` §1)

- **Ключи состояния/размещения:** `/etcd/nodes/<n>/{state,placed_on}` (JSON-строки, как прежде), где `<n>` — 64-битный случайный идентификатор ноды из имени (`[0-9a-f]{16}`). `AddAsync` пишет `/etcd/nodes/<n>/state="NOT_INITIALIZED"` и `/etcd/nodes/<n>/placed_on="<host>"` **до** `member add`; `CleanupKeysAsync(nodeId)` удаляет оба ключа (перебор/cleanup-orphans); tombstone `REMOVING` по `<n>` сохраняется до успешного нового члена. `EtcdNodesParser.ManagedNodeState(string NodeId, string? State, string? PlacedOn)` (ключ по `<n>`, без `int K`); `EtcdDomainKeys.StateKey(string nodeId)`, `PlacedOnKey(string nodeId)`. Отдельного `/etcd/nodes/<n>/name` **нет**: `<n>` уже однозначно задаёт `<name>` при известном `<i>` через `EtcdNodeName.Format(installationId, nodeId)` (дублирование факта запрещено).
- **Реестр текущих выданных имён `/etcd/nodes/used/<name>`** (НЕ append-only, решение №5): 5 сегментов, `segments[3]="used"` → `EtcdNodesParser.Parse` игнорирует как узел; значение = `<n>` (16-hex), записанное в `AddAsync` до `member add` транзакцией `NotExists` (однократно для имени). Реестр содержит **только ещё не очищенные** имена (активные члены и их tombstones `REMOVING`); удаляется `CleanupKeysAsync` вместе с `/etcd/nodes/<n>/{state,placed_on}` в момент очистки осиротевших ключей — в тике `MembershipProcess.TickAsync`, когда `managed.Count == config.Nodes` (после успешного добавления нового члена), либо сразу при переборе (`keepTombstone:false`). Tombstone `REMOVING` (`keepTombstone:true`) сохраняет `/etcd/nodes/<n>/{state,placed_on}` **и** соответствующий `/etcd/nodes/used/<name>` до этого момента, исключая повтор имени при замене.
- **Два правила активности docker-объектов (решение №5, уточнение пользователя):**
  1. *Защита ключей при `CleanupOrphanKeysAsync`:* `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` защищены **только** активными/запущенными контейнерами/сервисами (Plain: `Running == true`; Swarm: сервис с `State == "running"` таском) и свежим member list. Остановленные/неактивные контейнеры, сервисы без running-таска и одни лишь тома (`-data`/`-snapshots`) ключи **не** защищают.
  2. *Удаление неактивных managed-объектов:* остановленные/неактивные managed-контейнеры (и сервисы без running-таска) подлежат удалению **вместе со своими атрибутированными томами** (`etcdnode=member`, предикат атрибуции из Q1-a) через `driver.RemoveNodeAsync(fullName, removeVolume: true, ct)` в `NodeSupervisor.OrphanCleanupAsync` (B3) / полной замене; чужие и неатрибутированные тома не трогаются.
- **Детерминированный критерий выбора кандидата без `k` (принят в настоящем плане, не требует новых ключей/бюджетов):** порядком добавления служит `Kv.ModRevision` ключа `/etcd/nodes/used/<name>` — глобально монотонная ревизия etcd на момент однократной записи имени, неизменная до очистки ключа. `ManagedMember(string Name, string NodeId, ulong CreatedRevision, EtcdMember Member)` несёт `CreatedRevision` из `Kv.ModRevision`; `EtcdNodesParser.UsedName(string Name, string NodeId, ulong ModRevision)` разбирает реестр из того же range `/etcd/nodes/` (`NodeId` из значения `<n>` с фоллбеком `EtcdNodeName.TryParse(name)`), что позволяет `CleanupKeysAsync` удалить `/etcd/nodes/used/<name>` по `<n>`.
  - `MembershipDecisions.PickRemoveCandidate` (перебор): не-лидер с **минимальным `CreatedRevision`** (самый старый по порядку добавления), кворум-гвард ≥ 3 сохраняется.
  - `MembershipDecisions.DetectDeadReplacement` (полная замена): из кандидатов по формуле `ProblemSinceUnix / DockerInspectionSucceeded / ContainerNotRunning / leaderId` берётся **минимальный `CreatedRevision`**.
  - `SeedLifecycleProcess` (move-leader): здоровый voting managed-член с **минимальным `CreatedRevision`**.
  - `SeedLifecycleProcess` (декларация `ADMINPANEL_API__ENDPOINTS__0..N-1`): managed-имена в порядке возрастания `CreatedRevision`, затем `https://etcd-seed:8080`.
- **Классификация и разбор без `k`:**
  - `EtcdContourMembers.Build(members, used, installationId)` → `(Managed, External)`: из `PeerUrls` извлечь `<name>` по паттерну `http://etcd-node-<i>-<n>:2380` (с `<i>` == эффективный installation ID; `Member.Name`, если задан, обязан совпадать с `<name>`), затем потребовать наличие `<name>` в `used` и взять его `ModRevision` как `CreatedRevision`; `<n>` из parts; нет в `used` / чужой `<i>` / старый формат → `external`. `Name` канонический (из peer URL / `EtcdNodeName.Format`), а не `Member.Name` (у learner до promote может быть пустым).
  - `SeedLifecycleRules.ExactManaged(member, used, installationId)` — тот же разбор + проверка `used`; условие вывода seed (`d-seed-lifecycle.md` §1), выбор «самого старого» и проба `http://<name>:2379` работают через `ManagedMember`.
  - `MembershipProcess` (бывший `ParseNodeK`) и `NodeSupervisor.OrphanCleanupAsync`: разбирают базовое имя docker-объекта через `EtcdNodeName.TryParse` + проверку `<i>`, получают `<n>`; по правилу B3 (`b-node-supervisor.md:49–54`) объект считается сиротой, если его `<n>`/имя отсутствует в **свежем member list** (`ManagedMember.Name`, перечитанном на момент решения) — `/etcd/nodes/used/` **не** защищает сироты; снос по полному имени `driver.RemoveNodeAsync(fullName, true, ct)`. `/etcd/nodes/used/` остаётся источником `CreatedRevision`/`occupiedNames` и запрета переиспользования текущих имён.
  - `EtcdNodeDriver.ListNodeObjectsAsync` возвращает полные имена (префикс `etcd-node-` + label `etcdnode=member`); проверка формата и `<i>` выполняется вызывающими процессами через `EtcdNodeName.TryParse` (без дублирования регулярки).
- **Гарантия неповторения имени:** tombstone `REMOVING` по `<n>` + `/etcd/nodes/used/<name>` сохраняются до успешного нового члена и его очистки `CleanupOrphanKeysAsync`; `Generate` отклоняет любое имя из текущих ключей `/etcd/nodes/used/`, `/etcd/nodes/<n>/{state,placed_on}`, текущего member list и docker-объектов (до 16 попыток, затем transient-ошибка тика). После успешного добавления нового члена старые ключи удаляются, но новый member уже получил уникальный `<n>` (64-битный CSPRNG + проверка занятых имён). Между установками: `<i>` — независимый 16-битный CSPRNG от seed (совпадение `<i>` 1/65536), `<n>` — 64-битный CSPRNG (2^-64), явная проверка; при совпадении `<i>` имена разных установок всё равно различны с вероятностью 1 − 2^-64 на каждый node ID.

### 1.2. Идентификатор установки: публикация, чтение, отсутствие

- **Ключ-контракт:** `/settings/etcdnode/installationId` (таблица `/settings/**` в `arch/etcdnode/00-etcd-contract.md` §5; константа `SettingsKeys.InstallationId` в `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs`). Формат значения — строка из 4 строчных hex-символов (`[0-9a-f]{4}`), равная 16-битному числу.
- **Писатель:** seed-агент (`ETCDNODE_ROLE=seed`) при старте генерирует 16-битное значение (`RandomNumberGenerator.GetBytes(2)`) и кладёт его в словарь `BuildSeedSettings` → `SeedBootstrapProcess.WriteMissingAsync` пишет **только отсутствующий** ключ транзакцией `TxnCompare.NotExists(SettingsKeys.InstallationId)` (общий инвариант bootstrap-записи `arch/etcdnode/00-etcd-contract.md` §5). Если ключ уже есть (повторный seed с сохранёнными данными), seed **не перезаписывает** его, а перенимает существующее значение после `WriteMissingAsync`. Повторный полный перезапуск контура (`spec.md` §3.4) стирает данные etcd → seed генерирует новый installation ID.
- **Тестовый харнесс (роль seed по `spec.md` §6.1):** генерирует случайный 16-битный ID на прогон и записывает `/settings/etcdnode/installationId` при инициализации фикстуры (одно значение для всех узлов сценария).
- **Читатели:** агенты — через общий поллинг `/settings/**` (`arch/etcdnode/01-agent.md` §3); лидер при добавлении члена сверяет `<i>` членов с эффективным installation ID; харнесс — из своей фикстуры. Env-фоллбека для installation ID **нет** (в отличие от порогов/циклов): это идентичность установки, а не настройка.
- **При отсутствии / невалидном значении ключа:** `MembershipProcess.AddAsync` возвращает transient-ошибку тика **до** записи листов `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` и **до** `member add` (контейнер не создаётся); `SeedBootstrapProcess.WriteMissingAsync` при этом **не падает** (сохраняет идемпотентность bootstrap, `SettingsStore.cs:23–28` пишет только отсутствующие ключи), а при чтении `/settings/**` невалидное значение не применяется fail-closed для добавления. Операции над уже существующими членами (перебор, полная замена, надзор, orphan-cleanup) продолжаются по фактам. Запрещено «подставлять» локальный случайный ID на чтении: это расколол бы имя-пространство установки. Восстановление при невалидном уже записанном значении — явная правка ключа оператором на корректные 4 hex (`arch/etcdnode/00-etcd-contract.md` §5). Чужое `<i>` в peer-URL классифицируется как `external` и в доводке не участвует.

### 1.3. Генерация node ID и проверка уникальности

`EtcdNodeName.Generate(ushort installationId, IReadOnlyCollection<string> occupiedNames)` (новый файл `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeName.cs`):
1. Берёт 8 байт из `RandomNumberGenerator.GetBytes(8)` → `BinaryPrimitives.ReadUInt64BigEndian` → `nodeId:x16`.
2. Собирает `Format(...)` = `$"etcd-node-{installationId:x4}-{nodeId:x16}"`.
3. Отклоняет имя, если оно уже есть в `occupiedNames`; повторяет до 16 попыток; при исчерпании — transient-ошибка тика (без `member add`).
4. `occupiedNames` = объединение **текущих** ключей/объектов: (а) имён из `/etcd/nodes/used/` (текущий реестр, не история), (б) `EtcdNodeName.Format(installationId, n.NodeId)` по `nodes[].NodeId` из `/etcd/nodes/<n>/{state,placed_on}` (активные и tombstones), (в) `Name` всех членов из свежего `MemberListAsync`, (г) базовых имён managed-объектов из `driver.ListNodeObjectsAsync(ct)` (контейнеры/сервисы + тома `-data`/`-snapshots` с label `etcdnode=member`), (д) имён, уже сгенерированных в этом тике. При совпадении — новый `<n>` (до 16 попыток, затем transient-ошибка тика). 64-битный CSPRNG + явная проверка текущих ключей/объектов дают уникальность внутри компонента+установки при замене и между установками (§1.1.1); ссылок на «историю всех когда-либо выданных имён» нет.

### 1.4. Связь имени с `<n>` и всеми артефактами

| Артефакт | Было | Стало |
|---|---|---|
| `member add` | `{"peerURLs":["http://etcd-node-<k>:2380"],"isLearner":true}` | `{"peerURLs":["http://<name>:2380"],"isLearner":true,"name":"<name>"}` (`IEtcdGateway.MemberAddAsync` получает параметр `string? name`), `EtcdGateway` шлёт поле `name` только при непустом значении |
| Классификация managed/external | `EtcdContourMembers.ParseK` ищет `/etcd-node-<k>:` в `PeerUrls` | `EtcdContourMembers.Build(members, used, installationId)` извлекает `<name>`/`<n>` из `PeerUrls` по паттерну `http://etcd-node-<i>-<n>:2380` (с `<i>` == installation ID) и проверяет наличие `<name>` в `/etcd/nodes/used/` (откуда `CreatedRevision`); `SeedLifecycleRules.ExactManaged` — тот же разбор; всё прочее (старые `etcd-node-<k>`, `etcd-seed`, `etcdN`, чужой `<i>`, отсутствие в `used`) → `external` |
| Флаги etcd (`EtcdNodeSpecBuilder.Build`) | `--name=etcd-node-<k>`, `--initial-advertise-peer-urls=http://etcd-node-<k>:2380`, `--advertise-client-urls=http://etcd-node-<k>:2379`, `--initial-cluster=…,etcd-node-<k>=http://etcd-node-<k>:2380` | те же флаги с `<name>` во всех значениях; `--initial-cluster` = текущие члены по `Member.Name` + `<name>=http://<name>:2380` |
| Контейнер / Swarm-сервис, hostname | `etcd-node-<k>` | `<name>` (`ContainerSpec.Hostname`/service name = `<name>`) |
| Тома | `etcd-node-<k>-data`, `etcd-node-<k>-snapshots` | `<name>-data`, `<name>-snapshots` |
| Атрибуция томов / контейнеров | label `etcdnode=member` | без изменений; `PrepareVolumesAsync`/`RemoveAttributedVolumesAsync` сохраняют отказ трогать неатрибутированные тома |
| `/etcd/nodes/<k>/{state,placed_on}` | ключ по `k` | **заменён на `/etcd/nodes/<n>/{state,placed_on}`** (`<n>` из имени) + реестр текущих имён `/etcd/nodes/used/<name>` (`<n>` и `CreatedRevision`); tombstone `REMOVING` по `<n>` и запись `used` сохраняются до успешного нового члена; `CleanupOrphanKeysAsync` (тик `managed.Count == config.Nodes`) и `RemoveAsync(keepTombstone:false)` удаляют `state`/`placed_on`/`used` вместе; `NextNumber`/`newK > oldK` убраны |
| `/etcd/instances/<id>`, `/etcd/api/<id>` | `<id>` = `etcd-node-<k>` | `<id>` = `<name>`; `instance` в JSON discovery = `<name>`, `url` = `https://<name>:8080` |
| Health-проба / выдача пароля / provisioning | `http://etcd-node-<k>:2379`, `https://etcd-node-<k>:8080/api/etcd/password` | `http://<name>:2379`, `https://<name>:8080/api/etcd/password`; `DeliverAndConfirmAsync` принимает `string nodeName` |
| SAN серверного серта API | статический `etcd-node-1..7` + member list | статический core (`etcdnode`, `etcd-seed`, `localhost`, `host.docker.internal`, `IP:127.0.0.1`) + **все фактические имена из member list** + ** `<name>` нового члена ДО создания его контейнера** (`ApiTlsProcess.EnsureServerCertCoversAsync`, перевыпуск с сохранением `client_ca_pem`/`client_ca_key_pem`) |
| Входные точки `adminpanel` (решение пользователя №3: **не менять** декларацию «managed-узлы + seed» по `spec.md:294–296,346–349`) | seed пишет `https://etcd-node-<k>:8080` (k=1..N) в `/settings/services/adminpanel/env/ADMINPANEL_API__ENDPOINTS__*` | seed пишет `ADMINPANEL_API__ENDPOINTS__0..N-1` = `https://<managedName>:8080` (по `managed`, отсортированным по `CreatedRevision` из `/etcd/nodes/used/`) и `...__N` = `https://etcd-seed:8080`; случайные имена seed берёт **из etcd после создания managed-узлов лидером**, при достижении условия вывода (`d-seed-lifecycle.md` §1), до `TRANSFERRING_LEADER`/`REMOVING_SELF`; `e-services` применяет env по правилу DRIFTED (`processes/e-services.md` §4–§5). `Options.BuildSeedSettings` на bootstrap пишет только 5 ключей декларации без предсказуемых `etcd-node-<k>`; `StartupPanel.AdminPanelSpecBuilder` удаляет legacy-цикл `ADMINPANEL_ETCD__ENDPOINTS__*` |
| Seed self-stop / `stop` | по имени узла | без изменений (`etcd-seed` / `<name>` для managed) |
| StartupPanel шаги 8/9/13 и cleanup | фильтр по префиксу `etcd-node-`, точные имена `etcd-node-<k>-{data,snapshots}` | фильтр по префиксу `etcd-node-` (совпадает), cleanup по префиксу+содержимому списку (уже так в `ContourCleanup.cs`), точных `k`-имён нет; `ManagedPrefix` — префикс компонента, а не формат имени |

**Миграция не выполняется** (`arch/etcdnode/00-etcd-contract.md` вводная): старые member/контейнеры/keys в контуре с новым контрактом не сосуществуют; при полной замене/переборе новый member получает новое случайное `<n>` и новое имя.

---

## 2. Базовое состояние и счётчики на актуальных HEAD

Источник: `stage-14/task-5-report.md` и `stage-13/part-1-gates-report.md`. Актуальные коммиты: `e8e5fde` (канон `arch/`), `808666f` (ядро контракта), `26120a4` (production), `1a437ec` (спека с решением №5). Задачи 1–3 иproduction-часть задачи 4 **уже закоммичены**; юнит-часть задачи 5 **уже выполнена в рабочем дереве** (43 файла + 14 тестов, 1178 passed, не закоммичено).

| Гейт | Команда | База (`1a437ec` / `26120a4` + рабочее дерево) |
|---|---|---|
| Release-сборка | `dotnet build src/DataCluster.slnx -c Release` | production и 7 юнит-проектов: `0 warning / 0 error`; 4 ошибки `CS0535` только в интеграциях задачи 6 (`task5-release-build.log`) |
| Юниты (7 серий, `--no-build`) | `dotnet test src/tests/<P>/<P>.csproj -c Release --no-build` | `Shared.Etcd 128`, `EtcdNode 549`, `Shared.Core 70`, `Shared.Docker 89`, `Shared.Metrics 28`, `AdminPanel 160`, `StartupPanel 154` (все `Failed: 0, Skipped: 0`; итого **1178**) |
| Интеграция EtcdNode | `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/... -c Release --no-build` | `94` всего, `0` skipped; **88 passed / 6 failed** — все 6 из `MembershipProcessTests` (`Orphan_ContainerWithoutMember_Removed`, `Resume_PromotedMemberWithoutRunningState_Converges`, `ScaleUp_TwoManagedNodes_AllStarted`, `ScaleDown_RollingRemoval_KeepsQuorum`, `SeedLifecycle_RealEtcd_MovesLeaderRemovesSelf_ThenSelfStop`, `AutoReplace_DeadNode_NewMember`), отдельно расследуются на гейте этапа 13 части 1 |
| Образы E2E | `DataCluster.E2ePrepare` | `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev` |

Рабочее дерево на базе: `M` по 43 юнит-файлам и `?? src/tests/DataCluster.EtcdNode.UnitTests/Core/EtcdNodeNameTests.cs` — выполненная адаптация задачи 5 (1178 passed, см. `stage-14/task-5-report.md`); untracked: `stage-13/plan-1..3.md`, `part-1-*.md`, `stage-14/plan.md`, `stage-14/review.md`, `stage-14/task-5-report.md`, `src/.idea/`. **Не трогать** ничего сверх настоящего плана (кроме точечных правок собственного `stage-14/plan.md` по ревью).

Единый env-префикс (при самой команде, не `export`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage14-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage14-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage14-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage14-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock
```

---

## 3. Состав задач, порядок и параллельность

| № | Задача | Слой | Файловый скоуп (не_cross) | Предшественники |
|---|---|---|---|---|
| 1 | ~~Таргетная правка `spec.md`~~ **выполнена, правок не требует** (`1a437ec`) | спека | `docs/superpowers/2026-12-20-etcd-gateway/spec.md` | — |
| 2 | **Канон `arch/` spec-first под решение №5** (переоткрыта: `e8e5fde` ещё описывает `used` как append-only) | `arch/` | `arch/etcdnode/{00-etcd-contract,04-placement,05-membership,06-node-supervision}.md`, `arch/etcdnode/processes/{a-membership,b-node-supervisor,enums}.md` | 1 |
| 3 | ~~Ядро контракта~~ **выполнено** (`808666f`) | production (контракт) | `src/DataCluster.Shared.Etcd/Client/*`, `src/DataCluster.EtcdNode.Core/{Membership,Etcd}/*`, `src/DataCluster.EtcdNode.App/*` | 2 |
| 4 | Production под **новый контракт**: `ListRunningNodeIdsAsync` (только running-объекты), `CleanupKeysAsync` с удалением `/etcd/nodes/used/<name>`, `SettingsAwareEtcdNodeDriver`, обновление комментариев `src/` | production (потребители) | `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`, `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`, `src/DataCluster.EtcdNode.App/SettingsAwareEtcdNodeDriver.cs`, `src/DataCluster.EtcdNode.Core/{Etcd/EtcdNodesParser,Etcd/EtcdDomainKeys,Membership/EtcdContourMembers,Provisioning/Processes/NodeSupervisor}.cs` | 2, 3 |
| 5 | Юнит-тесты: **уточнение существующих 14 тестов и адаптаций** под новый контракт (без дублирования), +2 реализации `IEtcdNodeDriver` | unit tests | `src/tests/*.UnitTests/**` | 4 |
| 6 | Интеграционные фикстуры, риги, живые тесты (адаптация под контракт + 4 `CS0535`) | integration tests | `src/tests/*.IntegrationTests/**` | 4 |
| 7 | Гейты, приёмка, телеметрия, зачистка | приёмка | только логи/команды, файлы репозитория не меняются | 5, 6 |

**Порядок:** `1`, `3` уже выполнены → **`2` (spec-first, до кода)** → `4 → (5 ∥ 6) → 7`.
**Параллельность:** задачи 5 и 6 исполняются параллельно (разные проекты тестов, **пересечений по файлам нет**); задача 4 — до них. На исполнение одновременно не больше 2 задач; тяжёлые прогоны (Release-сборка, E2ePrepare, интеграции) — по очереди.

---

## 4. Таблица «спека → задача»

| Пункт спеки / требование пользователя | Где в спеке | Задача |
|---|---|---|
| Буквальное требование пользователя: компонент + 16-битный installation ID от seed + случайный node ID | новое в §0, §1.2, §2 п.7, §3.4–3.5, §6.2–6.3, §7 | 1 (фиксация), 2 (канон), 3–4 (реализация), 5–6 (тесты) |
| Seed хранит пароль только в памяти; bootstrap-запись отсутствующих ключей `/settings/**` (`txn version==0`) | §3.3, §6.1 | 2, 3 |
| Полная замена managed-члена: новый случайный `<n>`/member-ID, новый контейнер и тома, tombstone `REMOVING` по `<n>` с последующей чисткой `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` после успешного нового члена, атрибуция `etcdnode=member` | §1.2, §2 п.7, §3.5, §6.2 | 2, 3, 4, 6 |
| Discovery `/api/discovery/nodes` и входные точки из декларации (managed-узлы + seed, имена от seed из `/etcd/nodes/used/` по `CreatedRevision`) | §4.3, §4.4, §5.2 | 2, 3, 4, 6 |
| Бутстрап пароля, mTLS, SAN серверного серта | §3.3, §4.1–4.2 | 2, 4, 5, 6 |
| Харнесс в роли seed, задаёт все параметры | §6.1 | 6 |
| Покрытия и приёмка (юниты, E2ePrepare, интеграции, прогон панели) | §6.2, §6.3 | 5, 6, 7 |

---

## 5. Детальное описание задач

### Задача 1 — ~~Таргетная правка `spec.md`~~ **ВЫПОЛНЕНА (`1a437ec`), правок не требует**

Спека уже зафиксировала контракт `etcd-node-<i>-<n>` без `k` и решение №5 (`/etcd/nodes/used/<name>` — текущий реестр, удаляется при очистке осиротевших ключей). Шаг не исполняется; при проверке базы `grep -nE 'newK|NextNumber|etcd-node-<k>|/etcd/nodes/<k>|append-only|никогда не удаляется' docs/superpowers/2026-12-20-etcd-gateway/spec.md` даёт пустой вывод.

---

### Задача 2 — Канон `arch/` spec-first: привести `/etcd/nodes/used/` к решению №5 (переоткрыта)

**Цель:** до production-правок задача 4 исправить канон `e8e5fde`, где `/etcd/nodes/used/<name>` всё ещё описан как «append-only история ВСЕХ когда-либо выданных имён; никогда не удаляется; значение — пустая строка». Точечные правки в `arch/etcdnode/00-etcd-contract.md:24,75–81`, `04-placement.md:48–55`, `05-membership.md:38–39,90,100,156–162`, `06-node-supervision.md:70–72`, `processes/a-membership.md:81–82,92,123–125`, `processes/b-node-supervisor.md:56–58`, `processes/enums.md:17`:
- `/etcd/nodes/used/<name>` — **текущий реестр** выданных имён, значение = `<n>`, удаляется вместе с `/etcd/nodes/<n>/{state,placed_on}` при `CleanupOrphanKeysAsync` (тик `managed.Count == config.Nodes`) и при переборе (`keepTombstone:false`); tombstone `REMOVING` (`keepTombstone:true`) сохраняет все три ключа до успешного нового члена; убрать «append-only», «никогда не удаляется», «пустая строка».
- Защита ключей при `CleanupOrphanKeysAsync` — **только активные/запущенные** docker-объекты (Plain: running-контейнеры; Swarm: running-таски); остановленные/неактивные managed-объекты и сервисы без running-таска удаляются вместе с атрибутированными томами (`etcdnode=member`) в B3/замене.
- `occupiedNames` в A5 проверяет только текущие ключи etcd, member list и docker-объекты (без «истории всех когда-либо»); `CreatedRevision` = `Kv.ModRevision` текущей записи `/etcd/nodes/used/<name>`.
- Проверка: `grep -rnE 'append-only|никогда не удаляется|история ВСЕХ' arch/etcdnode/` → пусто (EXIT 1); общий гейт §6.1; `git diff --check` пусто. (`|пустая строка` исключён: совпадения в `10-etcd-auth.md:98`, `07-api.md:104,113`, `e-services.md:31,93` не относятся к `/etcd/nodes/used/<name>`.)

**Интерфейсы (канон → код):** задача 4 consumes `arch/etcdnode/04-placement.md` §2.1 (формат), `arch/etcdnode/00-etcd-contract.md` §1/§5 (ключи `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>`, `/settings/etcdnode/installationId`, SAN), `arch/etcdnode/processes/a-membership.md` A0/A4/A5/A6 (критерий `CreatedRevision`, удаление `used`, активные объекты).

**Интерфейсы (канон → код):** задача 3 consumes `arch/etcdnode/04-placement.md` §2.1 (формат), `arch/etcdnode/00-etcd-contract.md` §1/§5 (ключи `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>`, `/settings/etcdnode/installationId`, SAN), `arch/etcdnode/processes/a-membership.md` A4/A5 (критерий `CreatedRevision`).

**Файлы (точные правки):**
| Файл | Изменение |
|---|---|
| `arch/etcdnode/04-placement.md` | **единственное место формата** (§2.1): таблица ровно трёх частей `etcd-node-<i>-<n>` (без `k`), regex `^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$`, источник 16-битного `<i>`, генерация/уникальность `<n>`, пример, длина ≤ 63; состояние/размещение в `/etcd/nodes/<n>/{state,placed_on}`, реестр текущих `/etcd/nodes/used/<name>` (удаляется при очистке осиротевших ключей после успешного нового члена, НЕ append-only), tombstone `REMOVING` по `<n>` до этой очистки, **`CleanupOrphanKeysAsync` защищает ключи только по активным/запущенным docker-объектам** (A6), детерминированный выбор кандидата по `CreatedRevision` = `Kv.ModRevision` ключа `/etcd/nodes/used/<name>` (ссылка на `processes/a-membership.md` A0/A4/A5/A6, `b-node-supervisor.md` B3, `d-seed-lifecycle.md` §1); замена всех `etcd-node-<k>` и `k` во вводной (строка 3), §2, §3, §5 на `<name>`/`<n>` со ссылкой на §2.1; тома `<name>-data`/`<name>-snapshots`; флаги `--name`, `_urls`, initial-cluster; `/etcd/instances/<id>` |
| `arch/etcdnode/00-etcd-contract.md` | §1 (**единственное место SAN-набора**): `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>` (реестр текущих выданных имён, значение = `<n>`, удаляется вместе с `/etcd/nodes/<n>/{state,placed_on}` при очистке осиротевших ключей после успешного нового члена; `ModRevision` даёт порядок добавления для текущих узлов), `/etcd/instances/<id>` и `/etcd/api/<id>` — `<id>` = `<name>`; в «Параметрах выпуска сертов API» убрать `etcd-node-1..7`, добавить ожидаемое `<name>` нового члена к фактическим DNS-именам из member list; §5: добавить строку таблицы `/settings/etcdnode/installationId` (4 hex, seed, txn NotExists, env-фоллбека нет, fail-closed при добавлении, восстановление невалидного значения — явная правка ключа оператором); §6: зарезервированный префикс `etcd-node-`; §6.1: сохранить декларацию «managed-узлы + seed» по `spec.md:294–296,346–349`: seed записывает `ADMINPANEL_API__ENDPOINTS__0..N-1` = `https://<managedName>:8080` (managed в порядке `CreatedRevision` из `/etcd/nodes/used/`) и `...__N` = `https://etcd-seed:8080` при достижении условия вывода (`processes/d-seed-lifecycle.md` §1), до self-stop; bootstrap-деклерация содержит 5 ключей без предсказуемых имён (ссылка на `07-api.md` §3 / `09-api-sections.md` §3) |
| `arch/etcdnode/01-agent.md` | §1–§3: имена томов/контейнера/узла по `<name>` со ссылкой на `04-placement.md` §2.1; env managed — без installation ID (читается из `/settings/**`); DISCOVERY URL `https://<name>:8080`; condition вывода seed — ссылка на `processes/d-seed-lifecycle.md` §1 |
| `arch/etcdnode/05-membership.md` | §1, §2, §3, §4, §5: убрать `NextNumber`/`newK > oldK`/«старейший по k»; генерация `<name>` перед `member add`, передача `name` в `/v3/cluster/member/add`, запись `/etcd/nodes/<n>/{state=NOT_INITIALIZED,placed_on}` и `/etcd/nodes/used/<name>` до `member add`, проверка уникальности по текущим ключам/member list/docker-объектам (без «истории всех когда-либо»), `<i>` == установки, томбстоун `REMOVING` по `<n>` до успешного нового члена, кандидат на перебор/замену — минимальный `CreatedRevision` (`ModRevision` записи `/etcd/nodes/used/<name>`), external при чужом `<i>`/отсутствии в `used`; §5: `CleanupOrphanKeysAsync` удаляет `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` для `<n>` без члена в member list и без **активных/запущенных** docker-объектов (Plain: running-контейнеры; Swarm: сервисы с running-тасками; stopped/exited и одни тома не защищают ключи); остановленные/неактивные managed-контейнеры и сервисы без running-таска удаляются вместе с атрибутированными томами (`etcdnode=member`) в B3/замене |
| `arch/etcdnode/06-node-supervision.md` | §1–§3, §5: health-проба `http://<name>:2379`; orphan-cleanup разбирает полные имена через формат + `<i>` → `<n>` и сопоставляет **только** со свежим member list (`ManagedMember.Name`, перечитанным на момент решения); `/etcd/nodes/used/` **не** защищает сироты (B3); §3 явно: остановленные/неактивные managed-контейнеры и сервисы без running-таска удаляются вместе с атрибутированными томами (`etcdnode=member`, чужие/неатрибутированные не трогать), а защита ключей при `CleanupOrphanKeysAsync` — только активные/запущенные объекты; таблица ролей — managed `<name>` |
| `arch/etcdnode/07-api.md` | §2 (member/add с `name`, SAN), §3 (дискавери `https://<name>:8080`, пример JSON) |
| `arch/etcdnode/08-operability.md` | §1, §3, §7: managed `<name>`, условие вывода seed по полному peer-URL-паттерну, ссылка на `04-placement.md` §2.1 |
| `arch/etcdnode/README.md`, `arch/README.md` | сводные упоминания → `<name>` + ссылка на `04-placement.md` §2.1 (не копировать формат!) |
| `arch/etcdnode/processes/a-membership.md` | A0/A4/A5/A6: убрать `NextNumber`/`newK > oldK`/least-k; `member add` с `name`, генерация `<name>` из `/etcd/nodes/used/` + текущих объектов, запись `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` до `member add`, fail-closed при отсутствии installation ID, перевыпуск SAN до `EnsureNodeAsync`, кандидат перебора/замены — минимальный `CreatedRevision` (`ModRevision` `/etcd/nodes/used/<name>`), A6: `CleanupOrphanKeysAsync` (тик `managed.Count == config.Nodes`) удаляет `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` для `<n>` без члена в member list и без **активных/запущенных** docker-объектов (Plain: running-контейнеры; Swarm: running-таски; stopped/exited и тома не защищают ключи); остановленные/неактивные managed-объекты и сервисы без running-таска удаляются с атрибутированными томами (`etcdnode=member`) в B3/замене; при переборе (`keepTombstone:false`) `RemoveAsync` чистит сразу |
| `arch/etcdnode/processes/b-node-supervisor.md` | B1/B3: проба по `<name>`, orphan-cleanup по полному имени (формат + `<i>` → `<n>`) **только по текущему member list** (`/etcd/nodes/used/` не защищает сироты); убрать «минимальный k» → минимальный `CreatedRevision`; согласовать с A6: остановленные/неактивные managed-контейнеры (и сервисы без running-таска) удаляются вместе с атрибутированными томами (`etcdnode=member`, чужие/неатрибутированные не трогать) через `driver.RemoveNodeAsync(fullName, removeVolume: true, ct)`, защита ключей при cleanup — только активные/запущенные docker-объекты |
| `arch/etcdnode/processes/enums.md` | §1, §3, §5: `REMOVING` — tombstone по `<n>` (`/etcd/nodes/<n>/state`), managed — peer-URL паттерн `<i>-<n>` + наличие в `/etcd/nodes/used/`, роль managed — `<name>` |
| `arch/etcdnode/processes/d-seed-lifecycle.md` | §1–§2: условие вывода — managed по строгому peer-URL-паттерну `<i>-<n>` + `/etcd/nodes/used/`, состояния из `/etcd/nodes/<n>/state`; проба `http://<name>:2379`; выбор move-leader цели — минимальный `CreatedRevision`; **до `TRANSFERRING_LEADER`/`REMOVING_SELF` seed записывает `ADMINPANEL_API__ENDPOINTS__0..N`** = managed (по возрастанию `CreatedRevision`) + `https://etcd-seed:8080` (txn NotExists, без перезаписи) |
| `arch/etcdnode/processes/h-node-stop.md` | §3: managed `<name>` |
| `arch/etcdnode/processes/f-api-tls.md` | §3: **не повторять SAN-перечень**, оставить ссылку на `../00-etcd-contract.md` §1; удалить статический набор `etcd-node-1..7`; описать перевыпуск до создания контейнера нового члена (покрытие ожидаемого `<name>`) |
| `arch/etcdnode/processes/e-services.md` | §3–§5: для `adminpanel` входные точки из декларации seed (`ADMINPANEL_API__ENDPOINTS__0..N`: managed + seed), без хардкода `etcd-node-<k>`; появление/изменение env точек применяется правилом DRIFTED (`injected-env`/декларированный env) |
| `arch/startup-panel/01-module.md`, `03-startup-process.md` | шаги 8/9/13 и cleanup: проверка по префиксу `etcd-node-` и количеству N, без точных `etcd-node-<k>`; дрифт- имена томов по префиксу; ссылка на `../etcdnode/04-placement.md` §2.1 |
| `arch/startup-panel/04-tls-zip.md` | SAN bootstrap-пакета: core без `etcd-node-1..7`; динамические имена добавляет лидер (ссылка на `../etcdnode/00-etcd-contract.md` §1, уровень 3 → уровень 3, без перешагивания в `processes/*`) |

**Правила канона:** формат описан **только** в `04-placement.md` §2.1; ключи `/settings/etcdnode/installationId`, `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>` и SAN-набор серверного серта — **только** в `00-etcd-contract.md` §1/§5; во всех остальных файлах — ссылки строго иерархично (родитель / сосед / непосредственный ребёнок; ссылки `04-placement.md` §2.1 и `00-etcd-contract.md` §1 на `processes/*` допустимы как на непосредственных детей). Таблицы состояний в `processes/enums.md` не сокращать; ни одного `k`/`NextNumber`/`newK > oldK` в `arch/`.

**Команды проверки (фон, лог `task2-*.log`):**
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway
grep -rnE 'etcd-node-<k>|newK > oldK|NextNumber|/etcd/nodes/<k>|по k|по `k`|least-k|<i>-<k>-<n>' arch/
grep -rn 'etcd-node-1\.\.7\|etcd-node-{i}\|etcd-node-1", "etcd-node-2' arch/
grep -rn 'installationId\|/etcd/nodes/<n>/\|/etcd/nodes/used/' arch/
git diff --check
```
**Ожидаемый счётчик:** первая и вторая команды — пусто (EXIT 1); третья — только определения в `00-etcd-contract.md` §1/§5, `04-placement.md` §2.1 и ссылки на них; `git diff --check` пусто.

**Критерии готовности:** канон описывает новый контракт полностью, без дублирования формата, без старых формул в именах; ссылки иерархичны.

---

### Задача 3 — ~~Ядро контракта имён (production)~~ **ВЫПОЛНЕНА (`808666f`), правок не требует**

**Выполнено:** `EtcdNodeName.cs` уже создан, `IEtcdGateway.MemberAddAsync(..., string? name, CancellationToken ct)` реализован, `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` введены, installation ID публикуется seed-ом. Список Produces/файлов ниже сохранён как справочник; шаги не исполняются.

**Consumes:** `arch/etcdnode/04-placement.md` §2.1, `00-etcd-contract.md` §1/§5, `processes/a-membership.md` A4/A5, `processes/d-seed-lifecycle.md` §1–§2.
**Produces:**
- `EtcdNodeName.Format(ushort installationId, ulong nodeId) -> string` (ровно три части, без `k`)
- `EtcdNodeName.TryParse(string name, out EtcdNodeName.Parts parts) -> bool` (`Parts { ushort InstallationId, ulong NodeId, string Name }`)
- `EtcdNodeName.TryParsePeerUrl(string url, out EtcdNodeName.Parts parts) -> bool`
- `EtcdNodeName.Generate(ushort installationId, IReadOnlyCollection<string> occupiedNames) -> string`
- `SettingsKeys.InstallationId = "/settings/etcdnode/installationId"`
- `EtcdDomainKeys.StateKey(string nodeId) => $"{NodesPrefix}{nodeId}/state"`, `PlacedOnKey(string nodeId)`, `UsedNamesPrefix = "/etcd/nodes/used/"`, `UsedNameKey(string name)`
- `EtcdNodesParser.ManagedNodeState(string NodeId, string? State, string? PlacedOn)` (**закрыто `808666f`**); `EtcdNodesParser.UsedName(string Name, string NodeId, ulong ModRevision)` и `ParseUsed` с извлечением `NodeId` (**НЕ закрыто `808666f`**, выполняется в задаче 4)
- `ManagedMember(string Name, string NodeId, ulong CreatedRevision, EtcdMember Member)`
- `IEtcdGateway.MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)`
- `EtcdNodeSpecBuilder.Build(string nodeName, EtcdProvisioningOptions options, string? initialCluster = null)` и `InitialCluster(IReadOnlyList<EtcdMember> members, string nodeName)`

**Файлы и изменения:**
1. **Уже существует** `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeName.cs` (`808666f`): regex `^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$`, `Format`, `TryParsePeerUrl`, `Generate` (CSPRNG 8 байт, до 16 попыток). Не создавать повторно.
2. **Modify** `src/DataCluster.Shared.Etcd/Client/IEtcdGateway.cs:45` и `EtcdGateway.cs:286–303`: новая сигнатура с `string? name`; тело `object body = name is { Length: > 0 } ? new { peerURLs = peerUrls, isLearner, name } : new { peerURLs = peerUrls, isLearner };`.
3. **Modify** `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs`: `public const string InstallationId = Prefix + "etcdnode/installationId";`.
4. **Modify** `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs`: `StateKey(string nodeId)`, `PlacedOnKey(string nodeId)` (вместо `StateKey(int k)`/`PlacedOnKey(int k)`), `UsedNamesPrefix = NodesPrefix + "used/"`, `UsedNameKey(string name)` (без дублирования строки installation ID — используется `SettingsKeys`).
5. **Modify** `src/DataCluster.EtcdNode.Core/Etcd/EtcdNodesParser.cs`: `ManagedNodeState(string NodeId, string? State, string? PlacedOn)` — разбор `/etcd/nodes/<n>/{state,placed_on}` по 16-hex `<n>` вместо `int.TryParse(segments[3])` (**закрыто `808666f`**); переход `UsedName(string Name, ulong ModRevision)` → `UsedName(string Name, string NodeId, ulong ModRevision)` и `ParseUsed(kvs)` с извлечением `NodeId` из значения `<n>` (фоллбек `EtcdNodeName.TryParse(name)`) — **НЕ закрыто `808666f`, выполняется в задаче 4** (иначе `CleanupKeysAsync` не может найти имя по `nodeId`).
6. **Modify** `src/DataCluster.EtcdNode.Core/Membership/EtcdContourMembers.cs`: `ManagedMember(string Name, string NodeId, ulong CreatedRevision, EtcdMember Member)`; `Build(members, used, installationId)` — извлекает `<name>`/`<n>` из `PeerUrls` через `EtcdNodeName.TryParsePeerUrl`, проверяет `<i>` == installationId, ищет `<name>` в `used` и берёт `ModRevision` как `CreatedRevision`; нет в `used` / `null` installationId → `external`. Убрать `NamePrefix`/`ParseK`, заменить комментарий.
7. **Modify** `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeSpecBuilder.cs`: `Build(string nodeName, ...)` — все `--name`, `_urls`, `initial-cluster` по `nodeName` (без `k`); `InitialCluster(members, nodeName)` добавляет `$"{nodeName}=http://{nodeName}:2380"`.
8. **Modify** `src/DataCluster.EtcdNode.App/Options.cs`: `BuildSeedSettings` — сгенерировать 16-битный installation ID (`RandomNumberGenerator.GetBytes(2)`) и положить `dict[SettingsKeys.InstallationId] = id.ToString("x4")`; **убрать цикл `ADMINPANEL_API__ENDPOINTS__{k-1} = https://etcd-node-{k}:8080`** (декларацию «managed-узлы + seed» пишет seed-агент позже, когда имена известны — п.11).
9. **Modify** `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedBootstrapProcess.cs`: после `WriteMissingAsync` прочитать `SettingsKeys.InstallationId`, при валидном 4-hex перенимать фактическое значение; при отсутствии/невалидном **НЕ возвращать `Result.Failed`** (идемпотентность bootstrap по `SettingsStore.cs:23–28`), зафиксировать предупреждение без значения, fail-closed выполняется в `MembershipProcess.AddAsync`.
10. **Modify** `src/DataCluster.EtcdNode.App/EtcdNodeSettingsApplier.cs` + `src/DataCluster.EtcdNode.Core/Membership/EtcdProvisioningOptions.cs`: при применении `/settings/**` выставлять `provisioning.InstallationId` (`ushort?`), валидируя 4 hex; невалидное значение не применяется (fail-closed для `AddAsync`).
11. **Modify** `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedLifecycleProcess.cs`: при выполнении условия вывода (`d-seed-lifecycle.md` §1), **до** `TRANSFERRING_LEADER`/`REMOVING_SELF`, записать `/settings/services/adminpanel/env/ADMINPANEL_API__ENDPOINTS__0..N` = `https://<managedName>:8080` (managed в порядке `CreatedRevision` из `/etcd/nodes/used/`) + `https://etcd-seed:8080` txn `NotExists`; источник имён — `used` и member list, прочитанные тем же тиком.

**Красная/зелёная фаза (TDD) — команда 3 уже выполнена; красная фаза переносится на НОВЫЙ контракт задачи 4:**
- [ ] Красная (перед реализацией задачи 4): **только выполнимая мутация (1)** — временно заменить тело `EtcdNodeName.Generate` на `return Format(installationId, 0)` (игнорирует `occupiedNames`); `<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --filter Generate_AvoidsOccupiedNames` → ожидаемый FAIL `Expected occupied {...} to not contain "etcd-node-00a3-0000000000000000"` (как в `stage-14/task-5-report.md:65`); восстановить файл, пересобрать. Красные фазы для удаления `used` и `ListRunningNodeIdsAsync` — в задаче 5 **после** добавления assertions.
- [ ] Зелёная: после задач 4–5 `dotnet build src/DataCluster.slnx -c Release` → `0 warning / 0 error` для production и 7 юнит-проектов; финальная зелёная (включая интеграции) — в задаче 7.

**Команды проверки (фон, лог `task3-*.log`):**
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway
grep -rnE 'etcd-node-\$"\{k\}"|etcd-node-\{k\}|NextNumber|newK > oldK|<i>-<k>-<n>|/etcd/nodes/<k>' src/DataCluster.EtcdNode.Core/ src/DataCluster.EtcdNode.App/
grep -rln 'MemberAddAsync(' src/ --include='*.cs' | wc -l   # сверка: все 18 файлов с объявлением/вызовом обновлены в задачах 3–6
```
**Ожидаемый счётчик:** первая команда — пусто (EXIT 1); вторая — **18 файлов** (3 production: `IEtcdGateway.cs`, `EtcdGateway.cs`, `MembershipProcess.cs`; 15 тестовых: `EtcdGatewayTests.cs`, `FakeCoordinationGateway.cs`, `FakePollGateway.cs`, `MembershipProcessTests.cs`, `EtcdNodeApiFactory.cs`, `MemberApiBehaviorTests.cs`, `EtcdLeaderGateTests.cs`, `DiscoveryHandlerTests.cs`, `PutEtcdConfigHandlerTests.cs`, `FakeAuthGateway.cs`, `FakeSeedGateway.cs`, `FakeEtcdGateway.cs`, `EtcdNodeProvisionerProbeTests.cs`, `SeedBootstrapProcessTests.cs`, `MembershipProcessLeaderEndpointTests.cs`; перечень сверяется с фактическим выводом команды на актуальной базе `26120a4`).

**Критерии готовности:** новый тип и константы компилируются; все managed-имена строятся через `EtcdNodeName`; seed публикует installation ID идемпотентно.

---

### Задача 4 — Production: довести контракт до решения №5 (активные объекты и удаление `used`)

**Цель:** на базе `26120a4` добавить в `IEtcdNodeDriver` метод `ListRunningNodeIdsAsync` (только running-объекты) и прокси в `SettingsAwareEtcdNodeDriver`, а в `MembershipProcess` — удаление `/etcd/nodes/used/<name>` в `CleanupKeysAsync` при очистке ключей; всё остальное из таблицы ниже уже выполнено в `26120a4` (справочник).

**Consumes:** типы из задачи 3 (`808666f`), production `26120a4`.
**Produces:** `IEtcdNodeDriver.ListRunningNodeIdsAsync(CancellationToken ct)` (только `<n>` активных/запущенных docker-объектов) + прокси `SettingsAwareEtcdNodeDriver.ListRunningNodeIdsAsync`; `MembershipProcess.CleanupKeysAsync(string nodeId, IReadOnlyList<EtcdNodesParser.UsedName> used, CancellationToken ct)`.

**Файлы и изменения:**
| Файл | Изменение |
|---|---|
| `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` | `EtcdNodeSpec(string Name, string Host, ...)` (`K` удалён); `EnsureNodeAsync`/`RemoveNodeAsync`/`InspectNodeAsync` принимают `string nodeName` (него получают имя контейнера/сервиса и тома `<nodeName>-data`/`-snapshots`); `PlainEtcdNodeDriver.NodeName/VolumeName/SnapshotsVolumeName(string name)`; `ListNodeObjectsAsync` (все объекты для `occupiedNames` и для перечисления кандидатов B3: контейнеры/сервисы + тома `-data`/`-snapshots`) фильтрует по префиксу `etcd-node-` + `etcdnode=member`, **не** дублирует regex формата (проверка у вызывающих через `EtcdNodeName.TryParse`); **новый `ListRunningNodeIdsAsync(ct)`** возвращает `<n>` только активных/запущенных объектов: Plain — `ListContainersAsync(prefix, all: false, ct)` + `HasMemberLabel` + `EtcdNodeName.TryParse` + `<i>`; Swarm — сначала `_engine.ListServiceRecordsAsync("etcd-node-", ct)` + `PlainEtcdNodeDriver.HasMemberLabel(svc.Labels)`, затем для каждого сервиса `ListTasksAsync(svc.Name, ct)` и проверка наличия `State == "running"` таска, `<n>` из имени сервиса; stopped/exited-контейнеры, сервисы без running-тасков и одни тома **не** попадают; `SwarmEtcdNodeDriver` — те же изменения; `StopSelfAsync` — без изменений (имя узла) |
| `src/DataCluster.EtcdNode.Core/Etcd/EtcdNodesParser.cs` | переход `UsedName(string Name, ulong ModRevision)` → `UsedName(string Name, string NodeId, ulong ModRevision)`; `ParseUsed(kvs)` извлекает `NodeId` из значения `<n>` ключа `/etcd/nodes/used/<name>` с фоллбеком `EtcdNodeName.TryParse(name)`, чтобы `CleanupKeysAsync` мог удалить запись по `<n>` (не закрыто `808666f`) |
| `src/DataCluster.EtcdNode.App/SettingsAwareEtcdNodeDriver.cs` | новый прокси-метод `public Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(CancellationToken ct) => Inner.ListRunningNodeIdsAsync(ct);` (без него `CS0535` в production-сборке) |
| `src/DataCluster.EtcdNode.Core/Provisioning/EtcdNodeProvisioner.cs` | проба `http://{spec.Name}:2379`, сообщение об ошибке с `spec.Name` |
| `src/DataCluster.EtcdNode.Core/Membership/MembershipDecisions.cs` | удалить `NextNumber`; `PickRemoveCandidate` → не-лидер с минимальным `CreatedRevision`; `DetectDeadReplacement` → минимальный `CreatedRevision` среди кандидатов; `ManagedDeadFact` ссылается на `ManagedMember(Name, NodeId, CreatedRevision, Member)` |
| `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` | `TickAsync`: `EtcdContourMembers.Build(members, used, options.InstallationId)`; `AddAsync`: fail-closed при `options.InstallationId is null`; `occupiedNames` = текущие `/etcd/nodes/used/` + `EtcdNodeName.Format(installationId, n.NodeId)` по `nodes[].NodeId` + member names + `driver.ListNodeObjectsAsync` (без «истории всех когда-либо»); сгенерировать `nodeName = EtcdNodeName.Generate(options.InstallationId.Value, occupiedNames)` (до 16 попыток, затем transient), `nodeId = parts.NodeId` **ПЕРЕД** записью листов; записать `StateKey(nodeId)`, `PlacedOnKey(nodeId)`, `UsedNameKey(nodeName)` со значением `nodeId`; `member add` с `name: nodeName` и `http://{nodeName}:2380`; после успеха `options.ApiTlsMaterial = freshMaterial;` из `ApiTlsProcess.EnsureServerCertCoversAsync(nodeName, ct)` перед `EtcdNodeSpecBuilder.Build(nodeName, options, InitialCluster(allMembers, nodeName))`; `EtcdNodeSpec(nodeName, ...)`; `passwordDelivery.DeliverAndConfirmAsync(nodeName, ...)`; `RemoveAsync`/`ResumeAsync`/`PromoteAsync` передают `member.Name` в драйвер; `ParseNodeK` заменить на `EtcdNodeName.TryParse` + извлечение `<n>` (без `k`); `CleanupKeysAsync(string nodeId, IReadOnlyList<EtcdNodesParser.UsedName> used, CancellationToken ct)` удаляет `StateKey(nodeId)`, `PlacedOnKey(nodeId)` и `UsedNameKey(name)` (имя из `used` по `nodeId`); `RemoveAsync` при `keepTombstone:false` (перебор) получает свежий `used` из range `/etcd/nodes/` (`ParseUsed`), прочитанного тем же тиком, и передаёт его в `CleanupKeysAsync`; `CleanupOrphanKeysAsync` передаёт `used` из своего свежего range; `CleanupOrphanKeysAsync` вызывается в тике `TickAsync` при `managed.Count == config.Nodes`, кандидаты — `<n>` из `/etcd/nodes/<n>/{state,placed_on}` и из `used`, которых **нет** в свежем member list и **нет** в `driver.ListRunningNodeIdsAsync(ct)` (только активные/запущенные docker-объекты; stopped/exited и одни тома не защищают ключи); `RemoveAsync(keepTombstone:false)` (перебор) вызывает `CleanupKeysAsync` сразу; `RemoveAsync(keepTombstone:true)` сохраняет `state`/`placed_on`/`used` до успешного нового члена |
| `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeSupervisor.cs` | `_problemSince`/`_lastProbed` по `string nodeName`/`NodeId`; `StatusAsync($"http://{m.Name}:2379")`; `driver.InspectNodeAsync(m.Name)`; `OrphanCleanupAsync` разбирает имена через `EtcdNodeName.TryParse` + `<i>` == `options.InstallationId` → `<n>`, защищает **только** имена из свежего member list (`ManagedMember.Name`, перечитанного на момент решения по B3), **не** защищает по `/etcd/nodes/used/`; остановленные/неактивные managed-контейнеры и сервисы без running-таска (и осиротевшие тома) удаляет через `driver.RemoveNodeAsync(fullName, removeVolume: true, ct)` **вместе с атрибутированными томами `etcdnode=member`**, чужие и неатрибутированные тома не трогает |
| `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs:122,169,406`, `src/DataCluster.EtcdNode.Core/Etcd/EtcdNodesParser.cs:5–6,14`, `EtcdDomainKeys.cs:21`, `src/DataCluster.EtcdNode.Core/Membership/EtcdContourMembers.cs:15`, `src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeSupervisor.cs:104` | обновить комментарии под решение №5: `/etcd/nodes/used/<name>` — текущий реестр со значением `<n>`, удаляется при `CleanupOrphanKeysAsync`/`keepTombstone:false`, tombstone `REMOVING` до этого момента; убрать «append-only», «никогда не удаляется», «пустая строка», «история всех когда-либо» (иначе гейт 6.1 не проходит) |
| `src/DataCluster.EtcdNode.Core/Provisioning/IEtcdNodePasswordDelivery.cs`, `Processes/PasswordDeliveryProcess.cs` | `DeliverAndConfirmAsync(string nodeName, ...)`: URL `https://{nodeName}:8080/api/etcd/password`, instances-ключ `EtcdDomainKeys.InstancesPrefix + nodeName` (без сборки `$"etcd-node-{k}"`); `TickAsync` без изменений (использует `member.Name`) |
| `src/DataCluster.EtcdNode.Core/Provisioning/Processes/SeedLifecycleProcess.cs` | `ExactManaged` → `EtcdNodeName.TryParsePeerUrl` + `<i>` + проверка `/etcd/nodes/used/` (передать `ushort installationId` и `used` в `Evaluate`/процесс); состояния из `/etcd/nodes/<n>/state`; проба `http://{m.Name}:2379`; выбор move-leader цели и порядок endpoint-декларации — минимальный `CreatedRevision`; запись `ADMINPANEL_API__ENDPOINTS__0..N` перед выводом (из задачи 3 п.11) |
| `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` | `CanonicalDns(members, params string[] extra)`: core (`etcdnode`, `etcd-seed`, `localhost`, `host.docker.internal`) + `members[].Name` + `extra`, **убрать `Enumerable.Range(1,7).Select(i => $"etcd-node-{i}")`**; добавить `EnsureServerCertCoversAsync(string nodeName, ct)` (перевыпуск при отсутствии `nodeName` в SAN, с сохранением CA-полей, `updated_by:"etcdnode"`), вызываемый до `EnsureNodeAsync` |
| `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs` | `EtcdContourMembers.Build(members, used, provisioning.InstallationId)`; `ReadNodesAsync` читает range `/etcd/nodes/` и передаёт `Parse` + `ParseUsed`; порядок тика не менять (`Facts → Membership → Supervisor → Password → ApiTls → Services`) |
| `src/DataCluster.EtcdNode.Core/Etcd/ServiceCatalog.cs` | зарезервированный префикс `etcd-node-` оставить (новые имена начинаются с него) |
| `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs` | убрать `"etcd-node-1".."etcd-node-7"` из статического SAN; оставить core + seed + host.docker.internal |
| `src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs` | убрать генерацию `ADMINPANEL_ETCD__ENDPOINTS__{k-1} = http://etcd-node-{k}:2379` (устаревший etcd-эндпоинт с предсказуемым именем) |
| `src/DataCluster.StartupPanel.Core/Docker/ContourCleanup.cs`, `StartupParameters.cs` | комментарии: `etcd-node-<name>-{data,snapshots}`, префиксный поиск без предсказуемых `k` (логика уже префиксная) |
| `src/DataCluster.AdminPanel.Etcd/Parsing/EtcdDomainParser.cs` | заменить `!int.TryParse(segments[3], out var k) \|\| k <= 0` на проверку 16-hex `<n>` (`^[0-9a-f]{16}$`), `Dictionary<string, ManagedNodeView>` вместо `Dictionary<int, ...>`; игнорировать `/etcd/nodes/used/<name>` (`segments[3]="used"` не проходит проверку `<n>`) |
| `src/DataCluster.AdminPanel.Core/EtcdDomainInfo.cs` | `ManagedNodeView(string NodeId, string? State, string? PlacedOn)` вместо `ManagedNodeView(int K, ...)` |
| `src/DataCluster.AdminPanel.Api/Inspection/EtcdQuery.cs` | `EtcdManagedNodeDto` со строковым идентификатором `NodeId` вместо `int K` (`:36, :60`); проверить согласованность `OverviewQuery.cs:53` (счётчик managed-узлов), `SnapshotRefresher.cs:128,162` (чтение `/etcd/nodes/` → `EtcdDomainParser.Parse`), `AdminPanel.Api/Program.cs:58–59` (регистрация `SnapshotRefresher` как `BackgroundService`) |
| `deploy/tls/gen.sh` | `SERVER_SAN` = core + `DNS:etcd-seed`, `DNS:localhost`, `DNS:host.docker.internal`, `IP:127.0.0.1`; маркер перегенерации `DNS:host.docker.internal` вместо `DNS:etcd-node-7`; сообщение об успехе без `etcd-node-1..7` |
| `deploy/etcd/docker-compose.yml`, `deploy/etcd/etcd.env.example`, `docker/etcdnode/Dockerfile` | комментарии со ссылкой на `arch/etcdnode/04-placement.md` §2.1 вместо `etcd-node-<k>` |

**Красная/зелёная фаза:** красная фаза задачи 4 зафиксирована выше (мутация `EtcdNodeName.Generate`); зелёная фаза — после задачи 4, уточнения тестов задачи 5 и адаптации задачи 6 проходят все 7 юнит-серий и Release-сборка (задача 7).

**Команды проверки (фон, лог `task4-*.log`):**
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway
grep -rnE 'etcd-node-\$"\{k\}"|etcd-node-\{k\}|NextNumber|newK|oldK|ParseNodeK|ExactManagedK|/etcd/nodes/<k>|StateKey\(int|PlacedOnKey\(int|ManagedNodeView\(int|int\.TryParse\(segments\[3\]' src/DataCluster.EtcdNode.Core/ src/DataCluster.EtcdNode.App/ src/DataCluster.StartupPanel.Core/ src/DataCluster.AdminPanel.Etcd/ src/DataCluster.AdminPanel.Core/ src/DataCluster.AdminPanel.Api/ deploy/ docker/
grep -rn 'Enumerable.Range(1, 7).Select(i => \$"etcd-node-{i}")' src/
```
**Ожидаемый счётчик:** обе команды — пусто (EXIT 1).

**Критерии готовности:** `k`, `NextNumber`, `newK > oldK` и least-k полностью убраны из production; состояние/размещение по `<n>`, порядок добавления — `CreatedRevision` из `/etcd/nodes/used/<name>`; SAN нового члена перевыпускается до создания контейнера; StartupPanel не хардкодит managed-имена; seed объявляет «managed-узлы + seed».

---

### Задача 5 — Юнит-тесты (параллельно с задачей 6)

**Цель:** **уточнить уже выполненную адаптацию** (43 файла + 14 существующих тестов в рабочем дереве, 1178 passed, `stage-14/task-5-report.md`) под новый контракт решений №5: удаление `/etcd/nodes/used/<name>` в `CleanupKeysAsync`, `ListRunningNodeIdsAsync` (только running-объекты), 3-аргументный `UsedName`, и добавить метод в две тестовые реализации `IEtcdNodeDriver`. **Новые тесты НЕ создавать** (иначе `CS0111` дублирования имён); счётчики остаются 128/549/70/89/28/160/154 = 1178.

**Файлы (адаптация сигнатуры: 11 реализаций `IEtcdGateway` в юнит-проектах, 1 файл вызовов `EtcdGatewayTests.cs`, 3 файла интеграционных адаптаций — в задаче 6; итого 15 тестовых файлов из 18 с `MemberAddAsync(`):**
`src/tests/DataCluster.Shared.Etcd.UnitTests/Coordination/{FakeCoordinationGateway,FakePollGateway}.cs`, `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/{FakeAuthGateway,FakeEtcdGateway,FakeSeedGateway}.cs`, `src/tests/DataCluster.EtcdNode.UnitTests/App/{DiscoveryHandlerTests,PutEtcdConfigHandlerTests}.cs`, `Core/EtcdLeaderGateTests.cs`, `Provisioning/{EtcdNodeProvisionerProbeTests,MembershipProcessLeaderEndpointTests,SeedBootstrapProcessTests}.cs`, плюс вызовы в `DataCluster.Shared.Etcd.UnitTests/EtcdGatewayTests.cs`.

**Критерий полноты адаптации по актуальному состоянию `26120a4` + рабочего дерева (задача 5 + задача 6):** **36 юнит-файлов с `etcd-node-`** (0 дополнительных файлов с `NextNumber|StateKey(int|ManagedNodeState(|ManagedNodeView(int|\.K\b`) + **15 файлов интеграционных тестов** = **51**; перечень конкретных файлов ниже сохранён как справочник уже выполненной адаптации:
- **Адаптировать под семантику managed-имени** (единый пример `etcd-node-00a3-7f3c9a21b4e60d58`, installation `0x00a3`; `<n>` = `7f3c9a21b4e60d58`, ключи `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>`, `CreatedRevision` вместо `k`):
  - `DataCluster.EtcdNode.UnitTests` (22 файла): `Core/{EtcdContourMembersTests,EtcdNodeNeighborClientTests,EtcdNodeSpecBuilderTests}.cs`, `Docker/{EtcdNodeDriverContainerSpecTests,SwarmSelfStopTests}.cs`, `Etcd/ServiceCatalogTests.cs`, `EtcdNodeEnvTests.cs` (**обязательно**: `SeedSettings_AdminPanel_N3_WritesDeclarationAndEndpoints` — `BuildSeedSettings` теперь возвращает **5** ключей декларации без endpoint-енвов; проверка отсутствия `ADMINPANEL_API__ENDPOINTS__*`), `Keys/KeyContractTests.cs`, `Provisioning/{EtcdAuthProcessTests,EtcdNodeProvisionerProbeTests,EtcdWorkJournalTests,MembershipProcessLeaderEndpointTests,MembershipProcessProgressTests,NodeStopProcessTests,PasswordDeliveryProcessTests,SeedBootstrapProcessTests,SeedLifecycleProcessTests}.cs`, `Services/ApiTlsProcessTests.cs`, `Tls/ApiTlsMaterialTests.cs`, `App/EtcdNodeEnvRenderTests.cs`; из `App/{DiscoveryHandlerTests,DiscoveryRouteTests}.cs` — только сигнатуры `MemberAddAsync`.
  - `DataCluster.StartupPanel.UnitTests` (8 файлов адаптировано, из них **только 2 содержат `etcd-node-`** на `26120a4`: `FakeStartupDocker.cs:11`, `AdminPanelRepairTests.cs:156,175,275`; остальные 6 — `TlsGeneratorTests.cs`, `BootstrapTlsTests.cs`, `ContourHealthTests.cs`, `PanelReadyTests.cs`, `ContourCleanupTests.cs`, `StartupOrchestratorTests.cs` — правки ригов/SAN без литерала `etcd-node-` (`ContourCleanupTests.cs` использует `FakeStartupDocker.ManagedName(1)`)): `TlsGeneratorTests.cs`, `BootstrapTlsTests.cs`, `ContourHealthTests.cs`, `PanelReadyTests.cs`, `FakeStartupDocker.cs`, `ContourCleanupTests.cs`, `StartupOrchestratorTests.cs`, `AdminPanelRepairTests.cs` (последний — убрать проверку legacy `ADMINPANEL_ETCD__ENDPOINTS__*` с `etcd-node-<k>`; префиксные проверки `etcd-node-` сохранить).
  - `DataCluster.Shared.Docker.UnitTests` (3 файла): `Engine/ContainerSpecTests.cs`, `Engine/VolumeInspectTests.cs`, `DockerEngineServiceBodyTests.cs` — transient-литералы валидного DNS-имени; привести к новому формату для единообразия.
  - `DataCluster.AdminPanel.UnitTests` (3 файла с `etcd-node-` из группы 36: `Parsing/EtcdDomainParserTests.cs:59` содержит `etcd-node-` в негативе `/etcd/nodes/used/etcd-node-00a3-...`, `CoreSnapshotTests.cs`, `Etcd/SnapshotRefresherTests.cs`): `Parsing/EtcdDomainParserTests.cs` (4 `[Fact]` под 16-hex `<n>`/`.NodeId`, включая негатив на `/etcd/nodes/used/<name>`), `CoreSnapshotTests.cs:41–43` (`new ManagedNodeView("<n>", ...)`), `Etcd/SnapshotRefresherTests.cs:25–28` (содержит `etcd-node-`, разбор `/etcd/nodes/<n>/...`; убран из «не требуют правок»); счётчик **160 сохраняется без удалений**.
  - **Два файла из группы 36 (9 `[Fact]` уже переработаны под `<n>`/`CreatedRevision` в рабочем дереве, без удалений и без изменения счётчика 549):**
    - `Core/MembershipDecisionsTests.cs` (3 `[Fact]`, вместо удаляемого `NextNumber`): `PickRemoveCandidate_ChoosesOldestCreatedRevision_AmongNonLeaders` (два не-лидера с `CreatedRevision` 10 и 20 → выбран 10), `PickRemoveCandidate_LeaderExcluded_ChoosesOldestRemaining` (лидер с минимальной ревизией исключён → выбран следующий), `DetectDeadReplacement_ChoosesOldestCreatedRevision_AmongDeadFacts` (два `ManagedDeadFact` с 10 и 20 → выбран 10).
    - `Etcd/EtcdNodesParserTests.cs` (6 `[Fact]`): `Parse_StateAndPlacedOn_BuildsOneNode` (`/etcd/nodes/7f3c9a21b4e60d58/{state,placed_on}` → `ManagedNodeState("7f3c9a21b4e60d58","RUNNING","host-a")`), `Parse_TwoNodes_SortsByNodeId` (два 16-hex `<n>` → сортировка по `NodeId`), `Parse_JsonQuotedValue_StripsQuotes`, `Parse_BrokenNodeId_Ignored` (`/etcd/nodes/abc/state` отброшен, валидный `<n>` остался, `.NodeId`), `Parse_ForeignKeyScheme_Ignored` (+ `/etcd/nodes/used/<name>` не порождает узел), `Parse_UnknownLeaf_NoErrorAndNoData` (+ `ParseUsed` возвращает `UsedName(name, NodeId, ModRevision)` для `/etcd/nodes/used/<name>`, где `NodeId` = `<n>` из значения или из `<name>`).
- **Не требуют правок** (произвольные строки-примеры в парсерах discovery/URL/алертов, не проверяющие контракт managed-имени; оставить как есть, чтобы не расширять скоуп): `DataCluster.AdminPanel.UnitTests` (5 файлов: `Alerting/WorkerUnhealthyRuleTests.cs`, `Discovery/DiscoveryResponseParserTests.cs`, `Inspection/OverviewMapperTests.cs`, `Program/AdminPanelEnvironmentSourceTests.cs`, `Program/ApiOptionsTests.cs`).

**Уточнение существующих 14 тестов (НЕ создавать заново — все 14 уже есть в `26120a4` + рабочем дереве, см. `stage-14/task-5-report.md`; повторное добавление даст `CS0111`):**
**Дополнительные правки в задачах 4–5 под новый контракт:**
- Обновление устаревших комментариев/ассертов под решение №5 (иначе гейт §6.1 `append-only` по `src/` не проходим): `Core/EtcdContourMembersTests.cs:9` («append-only реестр» → «текущий реестр»), `Provisioning/MembershipProcessLeaderEndpointTests.cs:123,128,563` (комментарии `Append-only`/`append-only used` → «текущий реестр `used` + tombstone»; ассерт `:563` — «имя не переиспользуется (текущий реестр `used` + tombstone)»), а также значение `/etcd/nodes/used/<name>` в `:125,132` с `string.Empty` на `<n>` (string 16 hex).
- **ПОЛНЫЙ перечень перехода на 3-аргументный `UsedName(Name, NodeId, ModRevision)`** (получен чтением всех вхождений `UsedName(`, `UsedNameKey(`, `ParseUsed(` и хелперов `Used(` по всему `src/`; production-часть — в задаче 4, тестовая — здесь; без пропуска безопасна от `CS7036`):
  1. `src/DataCluster.EtcdNode.Core/Etcd/EtcdNodesParser.cs:16` (record `UsedName(string Name, string NodeId, ulong ModRevision)`) и `:61` (`new UsedName(segments[4], kv.ModRevision)` → `new UsedName(segments[4], nodeId, kv.ModRevision)`), где `nodeId` — **string 16 hex** из `kv.Value` (записанное в `AddAsync` значение `<n>`) с фоллбеком `EtcdNodeName.TryParse(segments[4], out var p)` → `p.NodeId.ToString("x16", CultureInfo.InvariantCulture)`, `kv.ModRevision` — `ulong`; **обязательные `using` в файле**: `using System.Globalization;` и `using DataCluster.EtcdNode.Core.Membership;` (сейчас их нет, иначе `CS0103`) — **задача 4**.
  2. `Core/EtcdNodeNameTests.cs:51`: `new EtcdNodesParser.UsedName(foreign.Name, 10)` → `new EtcdNodesParser.UsedName(foreign.Name, foreign.NodeId.ToString("x16", CultureInfo.InvariantCulture), 10)` (`foreign.NodeId` — `ulong`, поэтому обязателен `.ToString("x16", …)` → **string 16 hex**; `10` → `ulong` неявно; `using System.Globalization;` и `using DataCluster.EtcdNode.Core.Membership;` уже есть в `:1,3`) — **задача 5**.
  3. `Core/EtcdContourMembersTests.cs:24–25`: хелпер `Used(string n, ulong revision = 10)` → `new EtcdNodesParser.UsedName($"etcd-node-{Install:x4}-{n}", n, revision)` (`n` — **string 16 hex**, `revision` — `ulong`, `Install` — `ushort`) — **задача 5**.
  4. `Etcd/EtcdNodesParserTests.cs:118`: `new EtcdNodesParser.UsedName("etcd-node-00a3-7f3c9a21b4e60d58", 42)` → `new EtcdNodesParser.UsedName("etcd-node-00a3-7f3c9a21b4e60d58", "7f3c9a21b4e60d58", 42)` (оба — `string`, `42` → `ulong`) — **задача 5**.
  5. `Keys/KeyContractTests.cs:54`: `new EtcdNodesParser.UsedName(name, 42)` → `new EtcdNodesParser.UsedName(name, etcdNodeName.NodeId.ToString("x16", CultureInfo.InvariantCulture), 42)` (где `etcdNodeName` — результат `EtcdNodeName.TryParse(name, out var etcdNodeName)`, либо строковый литерал `"7f3c9a21b4e60d58"`, если `name` фиксирован; `name` — `string`, `42` → `ulong`); **обязательный `using System.Globalization;`** при использовании `CultureInfo.InvariantCulture` (`using DataCluster.EtcdNode.Core.Membership;` уже есть в `:3`; при выборе литерала `using System.Globalization;` не требуется) — **задача 5** (иначе `CS7036`, счётчик 549 недостижим).
  6. Значения `string.Empty` под `UsedNameKey` → `<n>`: `Provisioning/MembershipProcessProgressTests.cs:76`, `Provisioning/MembershipProcessLeaderEndpointTests.cs:125,132` — **задача 5** (по решению №5 значение ключа = `<n>`).
  7. `src/tests/*.IntegrationTests/**`: вхождений `UsedName(`/`ParseUsed(`/`UsedNameKey(` на базе **нет**; при добавлении assertions в задаче 6 использовать только 3-аргументный `UsedName` и `ParseUsed` из задачи 4.
- `Provisioning/MembershipProcessProgressTests.cs:47` и `Provisioning/MembershipProcessLeaderEndpointTests.cs:70`: добавить реализацию нового метода `ListRunningNodeIdsAsync(CancellationToken ct)` в обе тестовые реализации `IEtcdNodeDriver` (иначе `CS0535`).
- `Docker/EtcdNodeDriverContainerSpecTests.cs` (`EnsureNode_UsesFullNameForContainerAndVolumes`): добавить проверку `ListRunningNodeIdsAsync` (Plain — только running-контейнеры; Swarm — `ListServiceRecordsAsync` + `HasMemberLabel` + running-таски; stopped/exited и тома не попадают).
- `Provisioning/MembershipProcessLeaderEndpointTests.cs` (`AddAsync_PassesGeneratedNameToMemberAdd_AndWritesNodeStateAndUsedName`): уточнить assertions под удаление `/etcd/nodes/used/<name>` в `CleanupKeysAsync(nodeId, used, ct)`, включая передачу `used` из свежего range при `keepTombstone:false`, и негативные проверки (stopped-контейнер не защищает ключи и удаляется с атрибутированными томами).
- Список 14 существующих тестов (для сверки имен, без дублирования):
- `DataCluster.Shared.Etcd.UnitTests/EtcdGatewayTests.cs`: `MemberAddAsync_WithName_SendsNameInBody`, `MemberAddAsync_WithoutName_OmitsNameInBody` (+2).
- `DataCluster.EtcdNode.UnitTests`:
  - `Core/EtcdNodeNameTests.cs` (уже создан, не создавать повторно): `Format_UsesFourHexInstallAndSixteenHexNode_NoK`, `TryParsePeerUrl_ExtractsParts`, `TryParsePeerUrl_RejectsLegacyAndForeignInstall`, `Generate_AvoidsOccupiedNames` (+4; занятые имена — текущие ключи `used`/`state`/`placed_on`, member list и docker-объекты; при совпадении — новый `<n>`; без «истории всех когда-либо выданных имён»);
  - `Core/EtcdNodeSpecBuilderTests.cs`: `Build_UsesFullMemberNameInFlags` (+1);
  - `Core/EtcdContourMembersTests.cs`: `Build_UsesUsedRevisionAndCurrentInstallation` (+1; проверка `CreatedRevision` из `Kv.ModRevision`);
  - `Docker/EtcdNodeDriverContainerSpecTests.cs`: `EnsureNode_UsesFullNameForContainerAndVolumes` (+1; **дополнительно** `ListRunningNodeIdsAsync`: Plain — только running-контейнеры, Swarm — только running-таски, stopped/exited и тома не попадают);
  - `Provisioning/MembershipProcessLeaderEndpointTests.cs`: `AddAsync_PassesGeneratedNameToMemberAdd_AndWritesNodeStateAndUsedName` (+1; **дополнительно** `CleanupOrphanKeysAsync`: при `managed.Count == config.Nodes` удаляет `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` для `<n>` без члена в member list и без running-объекта; **негативные проверки**: stopped/exited-контейнер, сервис без running-таска и осиротевшие тома ключи не защищают, а остановленный managed-контейнер/сервис без running-таска удаляется через `RemoveNodeAsync(fullName, removeVolume: true)` вместе с атрибутированными томами `etcdnode=member` (чужие/неатрибутированные тома не трогаются); `RemoveAsync(keepTombstone:false)` чистит сразу, `keepTombstone:true` сохраняет до успешного нового члена);
  - `Provisioning/PasswordDeliveryProcessTests.cs`: `DeliverAndConfirmAsync_UsesMemberNameUrl` (+1);
  - `Provisioning/SeedBootstrapProcessTests.cs`: `WriteMissingAsync_WritesInstallationIdOnce` (+1);
  - `Provisioning/SeedLifecycleProcessTests.cs`: `SeedExit_WritesAdminPanelApiEndpointsByCreatedRevision` (+1);
  - `Services/ApiTlsProcessTests.cs`: `EnsureServerCertCoversAsync_ReissuesWithPendingMemberName` (+1). Итого +12.
  **Покрытие критерия минимального `CreatedRevision` (явления перебор, замена, move-leader, порядок endpoints) — явные assertions:**
  - *Перебор:* `MembershipDecisionsTests.PickRemoveCandidate_ChoosesOldestCreatedRevision_AmongNonLeaders` и `PickRemoveCandidate_LeaderExcluded_ChoosesOldestRemaining` (2 не-лидера, лидер исключён, выбран минимум ревизий).
  - *Полная замена:* `MembershipDecisionsTests.DetectDeadReplacement_ChoosesOldestCreatedRevision_AmongDeadFacts` (2 `ManagedDeadFact`, выбран минимум ревизий).
  - *Move-leader:* `SeedLifecycleProcessTests.SeedExit_WritesAdminPanelApiEndpointsByCreatedRevision` дополнен проверкой: при двух здоровых voting managed-членах с `CreatedRevision` 10 и 20 (seed не лидер etcd) `MoveLeaderAsync` вызывается для члена с ревизией 10, а `ADMINPANEL_API__ENDPOINTS__0..1` идут в порядке 10 → 20.
  - *Порядок endpoints:* та же проверка в `SeedExit_WritesAdminPanelApiEndpointsByCreatedRevision`.
  Итого 14 существующих тестов уточняются + 9 переработанных (`MembershipDecisionsTests`, `EtcdNodesParserTests`) без удалений и без новых имён → база и ожидание совпадают: `128 / 549 / 70 / 89 / 28 / 160 / 154` = 1178.

**Красная/зелёная фазы:** красная фаза `Generate` выполнена в задаче 4. Здесь, **после** добавления assertions в `MembershipProcessLeaderEndpointTests.cs` и `EtcdNodeDriverContainerSpecTests.cs` (пп. выше), выполняются две красные мутации с фиксацией в `/tmp/datacluster-stage14-checks/task5-red.log`:
1. `MembershipProcess.CleanupKeysAsync` не удаляет `UsedNameKey(name)` → фильтрованный прогон `AddAsync_PassesGeneratedNameToMemberAdd_AndWritesNodeStateAndUsedName` падает на `Expected gateway.Store to not contain key "/etcd/nodes/used/etcd-node-..."` (после `CleanupOrphanKeysAsync`/`keepTombstone:false`).
2. `EtcdNodeDriver.ListRunningNodeIdsAsync` возвращает все объекты вместо running → `EnsureNode_UsesFullNameForContainerAndVolumes` падает на `Expected ... to not contain "<n stopped-контейнера>"`.
Затем **восстановить** оба файла и пересобрать; зелёная фаза — 7 отдельных прогонов `<env-префикс> dotnet test … -c Release --no-build` с ожидаемыми счётчиками ниже.

**Команды проверки (фон, лог `task5-*.log`):** 7 отдельных команд `<env-префикс> dotnet test src/tests/<P>/<P>.csproj -c Release --no-build`.

**Ожидаемые счётчики (`Passed! - Failed: 0, Skipped: 0`):**
| Проект | База | Ожидание |
|---|---|---|
| `DataCluster.Shared.Etcd.UnitTests` | 128 | **128** |
| `DataCluster.EtcdNode.UnitTests` | 549 | **549** |
| `DataCluster.Shared.Core.UnitTests` | 70 | **70** |
| `DataCluster.Shared.Docker.UnitTests` | 89 | **89** |
| `DataCluster.Shared.Metrics.UnitTests` | 28 | **28** |
| `DataCluster.AdminPanel.UnitTests` | 160 | **160** |
| `DataCluster.StartupPanel.UnitTests` | 154 | **154** |

**Критерии готовности:** ровно 1178 passed / 0 failed / 0 skipped (14 существующих тестов уточнены, новых не добавлено); `grep -rn '\[Skip\]\|Skip =' src/tests/*.UnitTests` пусто.

---

### Задача 6 — Интеграционные фикстуры, риги, живые тесты (параллельно с задачей 5)

**Цель:** адаптировать харнесс (роль seed) и риги под installation ID и случайные имена, закрыть 4 ошибки `CS0535` сборки (`Api/EtcdNodeApiFactory.cs:58,175`, `Membership/MembershipProcessTests.cs:38,728`, `task5-release-build.log`), **не чиня** 6 известных падений `MembershipProcessTests` и **не добавляя** диагностических логов расследования.

**Файлы и изменения:**
| Файл | Изменение |
|---|---|
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs` | при инициализации (после `EnableAuthAsync`) записать сгенерированный на прогон 16-битный installation ID в `SettingsKeys.InstallationId` (4 hex); добавить публичное свойство `InstallationId`; в `DisposeAsync` удалить только свои ключи (уже `TestPrefix` + точечно этот ключ, если харнесс его создал) |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs` | `Rig`/`SeedSettingsAsync`: записать installation ID из `env.InstallationId`; `RecordingPasswordDelivery.DeliverAndConfirmAsync` → `(string nodeName, ...)`; assertions `m.Member.PeerUrls.Should().Contain(u => u == $"http://{m.Name}:2380")` и regex `EtcdNodeName` вместо `StartsWith("etcd-node-")`; проверить `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` (при добавлении проверок через `UsedName`/`ParseUsed` — только 3-аргументный `UsedName(Name, NodeId, ModRevision)` из задачи 4), а **после успешного нового члена** (`managed.Count == config.Nodes`) assertion удаления этих ключей для выведенного `<n>` (и при переборе `keepTombstone:false` — сразу); негативный assertion: остановленный/удалённый контейнер и осиротевшие тома не удерживают ключи, а остановленный managed-контейнер снимается вместе со своими атрибутированными томами (`etcdnode=member`), чужие/неатрибутированные тома не трогаются; `sentinelName`/`sentinelVolume` в `SharedContourIsolationTests.cs` — валидный новый формат `etcd-node-<i>-<n>` с уникальным `<n>` из `RunTag`; **не менять** `RunUntilAsync`/`DiagnoseAsync`/`AppendTickSample` (расследование 6 фейлов — отдельный гейт) |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs`, `Etcd/MemberApiBehaviorTests.cs` | обновить сигнатуру `MemberAddAsync(..., string? name, ...)`; в `MemberApiBehaviorTests` передавать валидные новые имена `etcd-node-<i>-<n>` с `<i>` = `env.InstallationId` и проверять поле `Name` в member list |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs`, `EtcdNodeLiveLeaderEnvironment.cs`, `SingleLeaderTests.cs`, `SharedContourIsolationTests.cs`, `Api/DiscoveryEndpointTests.cs`, `Services/{ApiTlsLiveTests,EtcdNodeServicesEnvironment}.cs` | заменить литералы/регулярки `etcd-node-<k>` на валидные `<name>` с общим `<i>`; `EtcdNodeLiveLeaderEnvironment.ManagedContainerNames` — `EtcdNodeName.TryParse` вместо `^etcd-node-(\d+)$`; `SingleLeaderTests` дополнительно проверить, что все managed-имена имеют одинаковый `<i>` = `InstallationId` и уникальный `<n>`, а состояние/размещение лежат в `/etcd/nodes/<n>/{state,placed_on}`; `ApiTlsLiveTests` SAN — core + фактические имена |
| `src/tests/DataCluster.AdminPanel.IntegrationTests/{EtcdContainerFixture,DiscoveryIntegrationTests,EtcdSnapshotIntegrationTests,WorkerApiIntegrationTests,CertChecksIntegrationTests,AdminPanelApiIntegrationTests}.cs` | заменить `etcd-node-1` на валидный `<name>` в discovery-фикстурах и SAN; **`EtcdContainerFixture.cs:205–209`** — писать `/etcd/nodes/<n>/{state,placed_on}` с 16-hex `<n>` вместо `/etcd/nodes/{k}/...`; **`EtcdSnapshotIntegrationTests.cs:43`** — проверять `ManagedNodeView.NodeId` вместо `int K` |
| `deploy/etcd/docker-compose.yml`, `deploy/etcd/etcd.env.example` | без предсказуемых managed-имён (только `etcd-seed`) |

**Красная/зелёная фазы:** красная — после задачи 4 интеграционная сборка падает на несовпадении сигнатур `MemberAddAsync`/`DeliverAndConfirmAsync` и на старых регулярках; зелёная для области плана — сборка 0/0 и все 88 ранее проходивших сценариев проходят; 6 известных фейлов остаются **теми же** (без попыток починить и без перезапуска для диагностики).

**Команды проверки (фон, лог `task6-*.log`):**
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway
<env-префикс> dotnet build src/DataCluster.slnx -c Release
grep -rn 'etcd-node-\$"{k}"\|etcd-node-\$"{sentinelK}"\|StartsWith("etcd-node-"' src/tests/ | grep -v 'etcdnode=member'
```
**Ожидаемый счётчик:** сборка `Предупреждений: 0, Ошибок: 0`; `grep` — пусто, кроме легитимных префиксных проверок в `AdminPanelRepairTests` (префиксные проверки `etcd-node-`, `:156,175,275`; `ContourCleanupTests.cs` использует `FakeStartupDocker.ManagedName(1)` и не содержит литерала; список явно перечислить в логе задачи).

**Критерии готовности:** харнесс пишет installation ID; все риги компилируются и работают с полными именами; 94 теста, 0 skipped, те же 6 известных фейлов вне области; телеметрия/зачистка по разделу 7.

---

### Задача 7 — Гейты и приёмка

**Цель:** подтвердить выполнение всех критериев и передать план/реализацию на ревью.

**Шаги:**
- [ ] 7.1 Release-сборка (`0 warning / 0 error`).
- [ ] 7.2 Семь юнит-серий с точными счётчиками из задачи 5 (128/549/70/89/28/160/154, итого 1178).
- [ ] 7.3 `DataCluster.E2ePrepare` (три образа, вывод с `[PHASE]` и таймингом; в registry ничего не пушить).
- [ ] 7.4 Интеграционная серия `DataCluster.EtcdNode.IntegrationTests --no-build` (94 всего, 0 skipped, 88 passed, 6 known failed) + телеметрия + зачистка; **без перезапуска упавших**.
- [ ] 7.5 Приёмочный прогон стартовой панели (подъём compose → старт контура с установкой пароля → проверки → повторный старт → export → stop → зачистка без остатков).
- [ ] 7.6 Канон/код-гейты отсутствия старых имён и формул (раздел 6.1).

**Критерии готовности:** все гейты с фиксированными счётчиками выполнены; расхождения (6 known failed) зафиксированы в отчёте с ссылкой на `part-1-gate-failure-analysis.md` и не отнесены к настоящему плану.

---

## 6. Гейты и приёмка

### 6.1. Гейты отсутствия старых имён/формул

| Проверка (фон, полный лог) | Ожидание |
|---|---|
| `grep -rnE 'newK|oldK|NextNumber|/etcd/nodes/<k>|/etcd/nodes/\{k\}|etcd-node-<k>|etcd-node-\$"\{k\}"|etcd-node-\{k\}|etcd-node-\{member\.K\}|etcd-node-\{sentinelK\}|<i>-<k>-<n>|по k|по \`k\`|least-k' arch/ src/ deploy/ docker/` | пусто (EXIT 1); `k` полностью исключён из спеки, канона, кода и тестов; допустимы только описания старого контракта в `draft.md`/`stage-13/**` (вне области grep) |
| `grep -rn 'Enumerable.Range(1, 7).Select(i => \$"etcd-node-{i}")\|DNS:etcd-node-7\|"etcd-node-1", "etcd-node-2"' arch/ src/ deploy/` | пусто (EXIT 1) |
| `grep -rnE '/etcd/nodes/[0-9]+/state|/etcd/nodes/\{k\}|StateKey\(int|PlacedOnKey\(int|ParseNodeK|ExactManagedK|NameKey\(int|ManagedNodeView\(int|int\.TryParse\(segments\[3\]' arch/ src/ deploy/ docker/ --include='*.cs' --include='*.md' --include='*.sh' --include='*.yml'` | пусто (EXIT 1); все ключи/разборы/DTO по 16-hex `<n>`/строковому `NodeId`, включая AdminPanel |
| `grep -rnE 'append-only|никогда не удаляется|история выданных имён|все когда-либо выданные|CleanupOrphanKeysAsync.*не трогает.*used' arch/ src/ docs/superpowers/2026-12-20-etcd-gateway/spec.md` | пусто (EXIT 1); `/etcd/nodes/used/` — реестр текущих имён, удаляется вместе с `/etcd/nodes/<n>/{state,placed_on}` |
| `grep -rn 'ListRunningNodeIdsAsync\|RemoveNodeAsync(fullName, removeVolume: true' src/DataCluster.EtcdNode.Core/ src/DataCluster.EtcdNode.App/` | непусто; защита ключей только по running-объектам, stopped/неактивные удаляются с атрибутированными томами |
| `grep -rn 'Skip =\|\[Skip\]' src/tests/` | пусто (EXIT 1) |
| `git diff --check` | пусто (EXIT 0) |
| `grep -rn 'DllImport\|LibraryImport' src/ --include='*.cs'` | пусто (EXIT 1); `Directory.Packages.props` без изменений |

### 6.2. Приёмочные команды (все — `run_in_background: true`, job id фиксируется, `job_output` `wait` ≤ 30 с)

```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway
# 1. Release-сборка
<env-префикс> dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage14-checks/release-build.log 2>&1
# 2. Юниты (7 ОТДЕЛЬНЫХ команд, всегда --no-build)
<env-префикс> dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/unit-shared-etcd.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/unit-etcdnode.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/unit-shared-core.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/unit-shared-docker.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/unit-shared-metrics.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/unit-adminpanel.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/unit-startuppanel.log 2>&1
# 3. Образы и интеграции (последовательно, на свежем Release)
<env-префикс> dotnet run --project src/tests/DataCluster.E2ePrepare/DataCluster.E2ePrepare.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/e2e-prepare.log 2>&1
<env-префикс> dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage14-checks/integration-etcdnode.log 2>&1
```
Путь `src/tests/DataCluster.E2ePrepare/DataCluster.E2ePrepare.csproj` сверен с `stage-13/plan-3.md:359–360` и фактческим расположением проекта; env-префикс — при каждой команде, не `export`.

### 6.3. Критерии успеха/провала

- **Успех задачи:** все её команды дают ожидаемые счётчики, `git diff --check` чист, гейты отсутствия старых формул пройдены.
- **Провал задачи:** несовпадение хотя бы одного счётчика, наличие `Skip`, warning в Release, не-clean тестовый контур → стоп, фиксация лога, откат по разделу 7, доклад лиду.
- **Известное исключение:** 6 падений `MembershipProcessTests` (первично зафиксированы на `561b557`, `part-1-gates-report.md:56–62`; актуальная база `1a437ec`/`26120a4`) остаются вне области; они не считаются провалом настоящего плана при условии, что все остальные 88 сценариев проходят и список упавших совпадает с `part-1-gates-report.md:56–62` побайтно.

---

## 7. Телеметрия, зачистка docker, откат

- **Телеметрия:** до любого удаления в teardown снимаются `docker logs`/`inspect` всех контейнеров серии в `/tmp/datacluster-etcdm-it-<RunTag>/` и `/tmp/datacluster-*`; журнал прогона пишет `[PHASE]` и тайминг каждой фазы (любая фаза > 60 с → автоматический сбор логов); артефакты задач — `/tmp/datacluster-stage14-checks/`. Упавший сценарий сохраняет контейнеры/тома/сети для разбора; **перезапуск упавших тестов без согласия лида запрещён**.
- **Зачистка:** после КАЖДОЙ тестовой серии — дождаться финальной строки → own-only проверка (`docker ps -a`, `docker network ls`, `docker volume ls`) → удалить остатки только с `RunTag`/GUID-current fixtures; чужие объекты (включая предсуществовавшие dangling-тома) не трогать. Ручной `docker rm -f`/`network prune` — только страховочный гейт, не основной механизм.
- **Откат (база `1a437ec`, канон `e8e5fde`, ядро `808666f`, production `26120a4`):** новые шаги не включают миграций данных и не меняют формат ключей. При провале откатывать только правки настоящих задач 2, 4–5, **сохраняя незакоммиченную адаптацию 43 юнит-файлов** (`stage-14/task-5-report.md`):
  - файлы **вне** рабочей адаптации (канон `arch/etcdnode/**`, `EtcdNodeDriver.cs`, `SettingsAwareEtcdNodeDriver.cs`, `EtcdNodesParser.cs`, `EtcdDomainKeys.cs`, `EtcdContourMembers.cs`,интеграционные файлы задачи 6): `git checkout -- <файлы>`;
  - файлы, **пересекающиеся** с адаптацией (`MembershipProcess.cs`, `NodeSupervisor.cs`, `MembershipProcessLeaderEndpointTests.cs`, `MembershipProcessProgressTests.cs`, `EtcdNodeDriverContainerSpecTests.cs`, `EtcdNodeNameTests.cs`): точечный откат **только** правок нового контракта (обратные правки по задачам 2/4/5: вернуть `used` как append-only с пустым значением, убрать `ListRunningNodeIdsAsync` и прокси, убрать добавленные assertions), **не** трогая адаптацию 43 файлов;
  - untracked `src/tests/DataCluster.EtcdNode.UnitTests/Core/EtcdNodeNameTests.cs`: при откате **не удаляется** (часть адаптации задачи 5, содержащая 4 из 14 тестов); удаляется только при полном откате этапа 14 до `561b557`.
  Затем сброс `/tmp/datacluster-stage14-checks/`, зачистка docker по текущему `RunTag`, повтор Release-сборки и базовых счётчиков (`128/549/70/89/28/160/154` = 1178, интеграции `94 = 88/6`). Полный откат этапа 14 до `561b557` — отдельная операция лида (`git restore --source=561b557 -- ...` + удаление `EtcdNodeName.cs`/`EtcdNodeNameTests.cs`); данные etcd не переносятся обратно (контракт несовместим со старыми именами и ключами, миграция не выполняется).

---

## 8. Границы плана и вопросы на решение лида

**Жёсткие границы:**
1. Не чиним 6 падений `MembershipProcessTests` (только неизбежная адаптация рига под `member add name`, `DeliverAndConfirmAsync(string)` и валидные имена); не добавляем `lastError`, `DiagnoseAsync`, логи расследования — это возврат к гейту этапа 13 части 1 **после** настоящего плана.
2. Не меняем budgets/таймауты (`NodeBootSec`, `NodeDeadSec`, `HealthIntervalSec`, `ScanIntervalSec`, `CallTimeout`, bootstrap 100 с), не добавляем P/Invoke и NuGet-пакеты.
3. Не трогаем `stage-13/plan-2.md`, `stage-13/plan-3.md`, `part-1-*.md`, `src/.idea/`, `memory.md` (не читать и не искать).
4. Не коммитим и не пушим; не меняем `AGENTS.md`.

**Принятые решения пользователя (открытых вопросов нет):**
1. **Формат имени — ровно три части, `<k>` запрещён:** `etcd-node-<i>-<n>` (компонент + 16-битный случайный installation ID + полностью случайный node ID).
2. **Область — всё, что создаёт EtcdNode:** managed-члены, контейнеры/сервисы, тома, имена агентов/инстансов и discovery; seed (`etcd-seed`) и внешние/стендовые узлы (`etcd1/2/3`) как объекты поставки остаются без изменений.
3. **Входные точки `adminpanel` не меняются:** seed объявляет «managed-узлы + seed» по `spec.md:294–296,346–349`; случайные имена managed-узлов seed берёт из `/etcd/nodes/used/` (записанного лидером до `member add`) при достижении условия вывода (`d-seed-lifecycle.md` §1), до self-stop, и записывает `ADMINPANEL_API__ENDPOINTS__0..N` txn `NotExists`.
4. **Монотонный `k` исключён полностью (решение №4):** `NextNumber`, `newK > oldK`, least-k и `/etcd/nodes/<k>/*` убраны из спеки, канона, кода и тестов; состояние/размещение — `/etcd/nodes/<n>/{state,placed_on}`; детерминированный критерий выбора кандидата на перебор/замену/move-leader/порядок endpoint-декларации — минимальный `CreatedRevision` = `Kv.ModRevision` ключа `/etcd/nodes/used/<name>` (новых численных бюджетов не вводит).
5. **`/etcd/nodes/used/<name>` НЕ append-only (решение №5):** реестр **текущих** выданных имён (значение = `<n>`); томбстоун `REMOVING` по `<n>` и запись `used` сохраняются до успешного добавления нового члена, затем `CleanupOrphanKeysAsync` в тике `managed.Count == config.Nodes` удаляет `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` для `<n>` без члена в member list и без **активных/запущенных** docker-объектов (Plain: running-контейнеры; Swarm: running-таски; stopped/exited и одни тома не защищают ключи); при переборе (`keepTombstone:false`) `RemoveAsync` чистит сразу. Остановленные/неактивные managed-контейнеры (и сервисы без running-таска) удаляются вместе с атрибутированными томами (`etcdnode=member`) через `driver.RemoveNodeAsync(fullName, removeVolume: true, ct)` в orphan-cleanup/замене; чужие и неатрибутированные тома не трогаются. `occupiedNames` в `EtcdNodeName.Generate` проверяет только текущие ключи etcd, member list и docker-объекты, без «истории всех когда-либо выданных имён».
