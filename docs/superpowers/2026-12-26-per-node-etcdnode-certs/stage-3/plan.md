# План этапа 3: Админ-панель и мониторинг (per-node etcdnode certs)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Привести канон `arch/adminpanel/**`, код и тесты AdminPanel к статусу `cert-error` / алерту на всё время расхождения серта managed-узла `etcdnode`, удалить `pending-restart` и ручную замену, закрыть 404 для `etcdnode` в процессе K и отразить тревогу R8 без дублирования факта и новых счётчиков.

**Architecture:** Канон `arch/adminpanel/**` обновляется до кода; панель определяет целевой серт инстанса по реестру `/etcd/nodes/used/<name>` и метаданным `/workers/api_tls/servers/etcdnode/<instance>` из уже читаемого префикса `/workers/api_tls/`, а для seed/внешних — `/workers/api_tls/etcdnode`; статус и UI-алерт вычисляются из `GET /api/workers` на каждом тике polling.

**Tech Stack:** .NET 11 / C# (`TreatWarningsAsErrors=true`), ASP.NET Core Minimal API, React/Vite/TypeScript (Mantine, TanStack Query), xUnit v3 + FluentAssertions, Vitest.

**Spec:** `../spec.md` (§1.3, §2.4, §5, §6, §7 «Этап 3»); черновик `../draft.md` (только чтение); фундамент — база `ae793b6` (`arch/etcdnode/08-operability.md` §3, §6, R8 уже принят).

**Worktree:** `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-3`, ветка `feat-per-node-etcdnode-certs-stage-3`, база `ae793b6`. ВНЕ своего worktree НЕ править ничего; НЕ коммитить, НЕ пушить, НЕ мержить.

## Чек-лист ведения плана

- [x] 0. Прочитаны правила, спека, черновик, лог этапа 1, `arch/etcdnode/08-operability.md`, `arch/adminpanel/**`, смежные каноны и код базы
- [x] 1. Каркас плана (шапка, чек-лист, пустые разделы) создан ДО проработки разделов
- [x] 2. Раздел «Границы и общие файлы НЕ менять»
- [x] 3. Раздел «Таблица спека → задача»
- [x] 4. Раздел «Порядок исполнения и параллельность»
- [x] 5. Раздел «Задачи» (канон → код → тесты, TDD red/green)
- [x] 6. Раздел «Гейты (отложены до сигнала лида)»
- [x] 7. Раздел «Ревью, риски и откат»
- [x] 8. Самопроверка: ≤1000 строк, без заглушек, линии/имена проверены

## Границы и общие файлы НЕ менять

### Скоуп этапа 3

Меняются ТОЛЬКО: `arch/adminpanel/**`, `src/DataCluster.AdminPanel.Core/**`,
`src/DataCluster.AdminPanel.Etcd/**`, `src/DataCluster.AdminPanel.Api/**`
(кроме `wwwroot/**`), `frontend/src/**`,
`src/tests/DataCluster.AdminPanel.UnitTests/**`,
`src/tests/DataCluster.AdminPanel.IntegrationTests/**` и этот файл `stage-3/plan.md`.
Канон правится ДО кода, только своя часть; `arch/etcdnode/08-operability.md`
не трогается — тревога R8 / `etcdnode-cert-mismatch` уже принята фундаментом
`ae793b6` (§3 строки 139–140, §6 строка 236), из `arch/adminpanel/03-panels.md`
даётся ТОЛЬКО ссылка по правилам иерархии (соседний уровень 3).

### Таблица общих файлов «НЕ менять»

| Файл/каталог | Причина |
|---|---|
| `arch/etcdnode/08-operability.md` | Фундамент `ae793b6`: R8 / `etcdnode-cert-mismatch` уже зафиксирован; только ссылка из `arch/adminpanel/03-panels.md` |
| `arch/etcdnode/processes/l-etcdnode-server-cert.md` | Трек этапа 2 (процесс L, состояния `APPLIED`/`CERT_MISMATCH`/`DELETED`) |
| `arch/etcdnode/**` (прочие файлы, включая `07-api.md`, `09-api-sections.md`, `00-etcd-contract.md`) | Треки этапов 1–2; 404 для `etcdnode` в K и redaction уже в каноне базы |
| `src/DataCluster.EtcdNode.Core/**`, `src/DataCluster.EtcdNode.App/**` | Трек этапов 1–2 (один файл — один трек) |
| `src/DataCluster.Shared.Core/**`, `Shared.Tls/**`, `Shared.Etcd/**`, `Shared.Docker/**`, `Shared.Metrics/**` | Общая инфраструктура, общий контракт не меняется |
| `src/tests/DataCluster.EtcdNode.UnitTests/**`, `src/tests/DataCluster.EtcdNode.IntegrationTests/**` | Тесты EtcdNode — трек этапа 2; база уже содержит доказательство 404 (`AdminPanelWorkersEndpointTests.cs:213–235`) |
| `src/tests/DataCluster.Shared.*.UnitTests/**`, `src/tests/DataCluster.StartupPanel.UnitTests/**`, `src/DataCluster.StartupPanel.*/**` | Вне этапа 3 |
| `Directory.Packages.props`, `Directory.Build.props`, `src/DataCluster.slnx`, `frontend/package.json`, `frontend/package-lock.json` | Запрет правки версий/бюджетов/зависимостей |
| `docker/**`, `deploy/**`, `AGENTS.md` | Сборка/развёртывание и правила не меняются |
| `docs/superpowers/2026-12-26-per-node-etcdnode-certs/spec.md`, `draft.md` | Только чтение из соседнего worktree |
| `src/DataCluster.AdminPanel.Api/wwwroot/**` | Генерируемый SPA-бандл: после проверки UI откатывается к HEAD (как в этапе 1, N3) |
| `stage-3/lead-log.md`, `stage-3/review.md` | Журнал лида и отчёт ревью этапа (не коммитить) |

### Проверка базы перед 404 в K

Проверено чтением на `ae793b6`: `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs:213–235`
утверждает, что `POST` и `GET /api/admin-panel/workers/etcdnode/server-cert`
не зарегистрированы и отдают 404 из роутинга (не 503 от лидер-гейта);
`arch/etcdnode/07-api.md` §2 и `spec.md` §2.4 уже исключают `etcdnode` из K.
Правка в `src/DataCluster.EtcdNode.App/**` НЕ требуется. Если при реализации
фактически понадобится правка чужого трека — поднять открытый вопрос лиду
задачи и встать на паузу, не править чужой трек.

## Таблица «спека → задача»

| Пункт спеки / требование лида | Задача | Артефакт-результат |
|---|---|---|
| §5.1: целевой серт инстанса (`/workers/api_tls/servers/etcdnode/<instance>` для managed, `/workers/api_tls/etcdnode` для seed/внешнего), статусы `applied`/`cert-error`/`unknown`, удаление `pending-restart` | 1, 4, 5 | Канон `02-etcd-contract.md` §2/§4, `03-panels.md` §3; `EtcdDomainInfo.UsedNames`, `WorkersMapper.ApplyStatus` + `TargetCertThumbprint` |
| §5.1: сохранение health, uptime, сертов, `mutationGate`, «Эффективного конфига» | 1, 2, 5, 8 | `WorkersViewDto.TargetCert` и `mutationGate` без изменений; UI-бейдж из `targetCertThumbprint` + `certThumbprint` (совпадает с `instance.applyStatus`) |
| §5.2: UI-алерт со списком затронутых инстансов на всё время расхождения, пояснение об автоматической замене | 2, 7, 8, 9, 10 | `03-panels.md` §3; `workerCertAlert.ts`, `WorkersPage.tsx`, integration API + проверка бандла |
| §5.1, §1.2 п.4, draft №8: удаление «требуется перезапуск», кнопки «Заменить» и маршрута рестарта | 1, 2, 5, 7, 8, 10 | Отсутствие `pending-restart`/«Заменить»/restart-маршрута в каноне, API и UI (гейт G7) |
| §5.3, §2.4: 404 для `etcdnode` в `POST`/`GET /api/admin-panel/workers/etcdnode/server-cert` и в панели; `s3worker` без изменений | 1, 2, 3, 6, 9 | `WorkerTypes.ServerCertTypes`, гвард в `OperationsModule`, гейт UI для `s3worker`, интеграционный тест 404 |
| §6, R8 в `arch/etcdnode/08-operability.md` §3/§6 (фундамент, НЕ трогать): отражение тревоги мониторинга без дублирования факта, без новых счётчиков и изменения бюджетов | 2 | Только ссылка `[../etcdnode/08-operability.md](../etcdnode/08-operability.md) §3, §6` в `03-panels.md` §4; гейт G7 |
| §7 «Этап 3» + `REVIEW.md` §5, `TASKS.md` §6–7: ревью каждой задачи, ревью этапа до «принимается», 0 блокеров | Ревью | `stage-3/review.md` (не коммитить), отчёты задач удаляются после приёмки |
| Гейты `AGENTS.md`, `TESTS.md`, сериализация тяжёлых прогонов | G1–G8 | Раздел «Гейты (сборка и юнит-тесты разрешены; тяжёлые прогоны отложены)» |

## Порядок исполнения и параллельность

### Граф зависимостей и порядок

```
Фронт A (канон, ДО кода; 3 параллельных задачи, разные файлы):
  Задача 1 (02-etcd-contract.md)  ┐
  Задача 2 (03-panels.md)         ├─> Ревью A → Фронт B1
  Задача 3 (processes/n-*.md)     ┘

Фронт B1 (код C#, цепочка 4 → 5 + независимая задача 6, разные файлы):
  Задача 6 (OperationsModule/404)  ─────────────────────────────┐
  Задача 4 (EtcdDomainInfo/Parser) ──> Задача 5 (WorkersMapper) ─┴─> Ревью B1 → Фронт B2

Проверка стартового состояния бандла (задача 10, шаг 1; разрешено без сигнала лида)
    │
    ▼
Фронт B2 (frontend, 2 параллельные задачи, разные файлы; после задачи 5):
  Задача 7 (applyStatus/dto/alert) ┐
  Задача 8 (WorkersPage/UI)        ┘─> Ревью B2 → Фронт C

Фронт C (интеграционные тесты и проверка UI, 2 параллельные задачи):
  Задача 9 (API-интеграция)                    ┐
  Задача 10 (UI-бандл/статика, шаги 2–3)       ┘─> Ревью C → Ревью этапа (s3-stage-review) → Гейты G1–G8
```

- Параллельность ПЛАНИРУЕТСЯ максимальной по разным файлам; на ИСПОЛНЕНИИ
  одновременно не более 2–3 задач (правило уровня треков). Один файл — один
  трек: задачи внутри фронта не пересекаются по файлам.
- Фронт A обязан быть принят ревью ДО начала Фронта B (канон раньше кода).
  Во Фронте B1 задача 4 (свойство `EtcdDomainInfo.UsedNames`) выполняется
  СТРОГО ДО задачи 5, чей красный тест использует этот параметр; задача 6
  независима и идёт параллельно с цепочкой `Задача 4 → Задача 5`.
  Задачи 7/8 зависят от контракта `WorkerInstanceDto.TargetCertThumbprint`
  из задачи 5, поэтому идут после B1.
  Шаг 1 задачи 10 (красная проверка бандла на базе `ae793b6`, `npm run build`)
  выполняется ДО задач 7–8; шаги 2–3 задачи 10 — в Фронте C после них.
  Перед каждым из обоих шагов `npm run build` выполняется отдельной командой
  (разрешено без сигнала лида).
- Сборка и юнит-тесты (G1/G2), включая отдельную сборку перед каждой
  красной/зелёной TDD-фазой, разрешены без сигнала лида задачи.
  Тяжёлые прогоны (`DataCluster.E2ePrepare` G3, интеграционные серии G4,
  телеметрия/зачистка этих серий G5/G6, приёмка панели старта G8) идут
  СТРОГО ПОСЛЕДОВАТЕЛЬНО, один в момент времени, и ТОЛЬКО после явного
  сигнала лида задачи (§ «Гейты»).
- Имена субагентов (только `[a-z0-9-]`, ≤32 символов), запуск исключительно
  в фоне с фиксацией идентификатора:
  `s3-1-canon-etcd-contract`, `s3-2-canon-panels`, `s3-3-canon-process-n`,
  `s3-4-domain-used-names`, `s3-5-workers-mapper`, `s3-6-worker-cert-404`,
  `s3-7-frontend-status`, `s3-8-frontend-workers-page`,
  `s3-9-it-workers-api`, `s3-10-it-ui-bundle`, `s3-stage-review`;
  ревью задач — `s3-<номер>-rv` (например `s3-5-workers-mapper-rv`).
- Каждая команда и каждый субагент запускаются ТОЛЬКО в фоне
  (`run_in_background: true`), идентификатор фиксируется сразу;
  ожидание любого фонового задания — не дольше 30 с (`job_output` с `wait` и
  `timeout_ms ≤ 30000`), полный вывод команд пишется в файл без обрезки.
  Субагент не ждётся: результат приходит уведомлением, пока он работает —
  продолжается полезная работа.

## Задачи

### Фронт A. Канон `arch/adminpanel/**` (до кода)

#### Задача 1. Контракт данных: managed-имена и индивидуальные серты инстансов (`s3-1-canon-etcd-contract`)

- **Цель:** зафиксировать в каноне данные, по которым панель отличает managed-узел от seed/внешнего и вычисляет целевой серт инстанса, без дублирования фактов из `arch/etcdnode/**`.
- **Файлы (только один файл):** Modify `arch/adminpanel/02-etcd-contract.md` (§2, §4, §6).
- **Шаги:**
  1. В §2 «Читаемые ключи» добавить строку таблицы `/etcd/nodes/used/<name>` → `EtcdDomainInfo.UsedNames` (реестр выданных managed-имён; классификация managed/external по `[../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1`, `[../etcdnode/05-membership.md](../etcdnode/05-membership.md) §5`), и строку `/workers/api_tls/servers/etcdnode/<name>` → `WorkerCertEntry` с ключом `<name>` (только метаданные и `cert_pem`, `key_pem` маскируется на агенте по `[../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5`; префикс уже входит в запрос `keys` §5).
  2. В §4 «Модель снапшота» дополнить `EtcdDomainInfo` полем `UsedNames` (managed-имена из `/etcd/nodes/used/`); уточнить, что `WorkerCerts` содержит запись `"etcdnode"` (общий серт `/workers/api_tls/etcdnode`) и записи `"<instance>"` (индивидуальные серты `/workers/api_tls/servers/etcdnode/<instance>`), а выбор целевого серта инстанса описан в `[03-panels.md](03-panels.md) §3`.
  3. В §6 «Мутации» у строк `POST /api/workers/{type}/server-cert` и `GET /api/workers/{type}/server-cert` добавить: для `etcdnode` → 404 (процесс K не применяется, `[../etcdnode/07-api.md](../etcdnode/07-api.md) §2`), для `s3worker` — без изменений; ссылка на уровень 4 из уровня 3 НЕ ставится.
- **Критерий проверки:** `grep -En "UsedNames|servers/etcdnode/<name>|404"` по `arch/adminpanel/02-etcd-contract.md` даёт все три дополнения; ссылки только на уровень 3 (`../etcdnode/00-etcd-contract.md`, `05-membership.md`, `09-api-sections.md`, `07-api.md`) и соседей/детей своего уровня; `git diff --check` EXIT=0.

#### Задача 2. Панели, DTO и алерты: `cert-error`, UI-алерт, 404 и ссылка на R8 (`s3-2-canon-panels`)

- **Цель:** описать в каноне контракт `GET /api/workers`, баннер на странице «Воркеров», удаление `pending-restart`/ручной замены, 404 для `etcdnode` в K и отражение R8 ссылкой без дублирования.
- **Файлы (только один файл):** Modify `arch/adminpanel/03-panels.md` (§1, §2, §3, §4).
- **Шаги:**
  1. В §1 уточнить в строках `POST/GET /api/workers/{type}/server-cert`, что для `type=etcdnode` код ответа 404 (процесс K для `etcdnode` не применяется, `[../etcdnode/07-api.md](../etcdnode/07-api.md) §2`); `s3worker` сохраняет коды 200/404/503.
  2. В §2 в `WorkerInstanceDto` добавить `targetCertThumbprint` и `applyStatus` (`applied | cert-error | unknown`); полная таблица всех трёх значений с условиями и отображением — в §3 (по правилу «одна таблица всех значений» в одном месте).
  3. В §3 «Карточка «Воркеры»»: заменить описание прежнего статуса ожидания рестарта таблицей всех значений `applyStatus`: `applied` → «применён» (зелёный), отпечаток инстанса есть и совпадает с отпечатком целевого серта; `cert-error` → «ошибка серта» (красный), отпечаток инстанса есть, но целевой серт отсутствует либо отпечатки не совпадают; `unknown` → «—» (серый), отпечаток инстанса отсутствует (нет данных discovery). Целевой серт инстанса: `/workers/api_tls/servers/etcdnode/<instance>` при `<instance>` в `EtcdDomainInfo.UsedNames`, иначе `/workers/api_tls/etcdnode`. Добавить: статус ожидания рестарта, кнопка ручной замены и маршрут рестарта отсутствуют (ротация автоматическая, `[../etcdnode/08-operability.md](../etcdnode/08-operability.md) §1`); при наличии хотя бы одного `cert-error` показывается цветное предупреждение со списком затронутых инстансов и пояснением, что выполняется/ожидается автоматическая замена узла, на всё время расхождения; `mutationGate` не меняется.
  4. В §3 «Секция «Управление воркерами»»: для `etcdnode` кнопки «Проверить серты»/«Сгенерировать серты» и таблица по-контейнерных фактов не отображаются (`GET`/`POST .../etcdnode/server-cert` → 404); для `s3worker` раздел сохраняется без изменений, ссылка на `[processes/n-worker-server-cert-ui.md](processes/n-worker-server-cert-ui.md)`.
  5. В §4 после таблицы алертов добавить ОДНУ ссылку: «Тревога расхождения серта managed-узла `etcdnode` (`R8`, `etcdnode-cert-mismatch`) определена в [../etcdnode/08-operability.md](../etcdnode/08-operability.md) §3, §6; в интерфейсе панели она отражается предупреждением страницы «Воркеров» (§3). Новых правил каталога алертов, счётчиков и изменений бюджетов нет». Условие активности, источник факта и диагностику НЕ пересказывать.
- **Критерий проверки:** `grep -En "cert-error|UsedNames|R8|404" arch/adminpanel/03-panels.md` показывает все дополнения; `grep -En "pending-restart|требуется перезапуск|Заменить" arch/adminpanel/03-panels.md` — пусто; ссылка на `../etcdnode/08-operability.md` только в §3/§4 (уровень 3 → уровень 3); `git diff --check` EXIT=0.

#### Задача 3. Процесс K в UI: 404 для `etcdnode` (`s3-3-canon-process-n`)

- **Цель:** зафиксировать исключение `etcdnode` из процесса K на уровне процесса панели, сохранив `s3worker`.
- **Файлы (только один файл):** Modify `arch/adminpanel/processes/n-worker-server-cert-ui.md` (§1, §2).
- **Шаги:**
  1. В §1 добавить пункт: `etcdnode` исключён из процесса K (`POST`/`GET .../etcdnode/server-cert` → 404, кнопки «Проверить серты»/«Сгенерировать серты» и таблица по-контейнерных фактов для `etcdnode` в UI не отображаются); серты managed-узлов `etcdnode` выпускаются только автоматически лидером EtcdNode; для `s3worker` правила процесса неизменны. Внешнюю ссылку на `arch/etcdnode/processes/k-worker-server-cert.md` НЕ ставить (перешагивание уровня), оставить принятую в файле форму упоминания без ссылки.
  2. В §2 в строке `CERT_UNAVAILABLE` уточнить, что 404 для `etcdnode` не есть отказ канала 1 и не переводит процесс в `CERT_UNAVAILABLE` (операция для типа не существует).
- **Критерий проверки:** `grep -En "etcdnode|404" arch/adminpanel/processes/n-worker-server-cert-ui.md` показывает исключение в §1 и §2; `grep -En "pending-restart|Заменить" arch/adminpanel/processes/n-worker-server-cert-ui.md` — пусто; `git diff --check` EXIT=0.

### Фронт B1. Код C#: реестр managed-имён, статусы, 404 (`s3-4`…`s3-6`)

#### Задача 4. Разбор реестра `/etcd/nodes/used/<name>` в домен (`s3-4-domain-used-names`)

- **Цель:** дать панели факт «инстанс managed» из уже читаемого префикса `/etcd/nodes/`, чтобы выбрать целевой серт по спеке §5.1.
- **Файлы:**
  - Modify `src/DataCluster.AdminPanel.Core/EtcdDomainInfo.cs`
  - Modify `src/DataCluster.AdminPanel.Etcd/Parsing/EtcdDomainParser.cs`
  - Test `src/tests/DataCluster.AdminPanel.UnitTests/Parsing/EtcdDomainParserTests.cs`
- **Шаги:**
  1. **Красная фаза TDD:** в `EtcdDomainParserTests.cs` расширить `UnknownLeafBadNodeIdAndUsedRegistry_AreIgnored` строкой `domain!.UsedNames.Should().Contain("etcd-node-00a3-7f3c9a21b4e60d58");` и добавить тест `Parses_UsedNames_AsManagedRegistry` с двумя ключами `/etcd/nodes/used/<name>` и проверкой `domain.UsedNames.Should().BeEquivalentTo(["etcd-node-00a3-1", "etcd-node-00a3-2"])` при `domain.Nodes.Should().BeEmpty()`. Причина падения: `EtcdDomainInfo` не имеет свойства `UsedNames`, парсер отбрасывает `segments[3]="used"` → ошибка компиляции CS1061 / пустая коллекция. Сначала ОТДЕЛЬНАЯ СБОРКА: `dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release -p:NuGetAudit=false` с env-префиксом из раздела «Проверенный обход прав NuGet/Docker», полный лог `/tmp/datacluster-stage3/t4-red-build.log`; затем `dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~EtcdDomainParserTests" > /tmp/datacluster-stage3/t4-red.log 2>&1`. Разрешено без сигнала лида.
  2. **Зелёная фаза:** в `EtcdDomainInfo` добавить 4-й необязательный параметр `IReadOnlySet<string>? UsedNames = null` (3-аргументные вызовы в `SnapshotBuilderTests.cs:16`, `CoreSnapshotTests.cs:39` сохраняются). В `EtcdDomainParser.Parse` в существующем цикле по `nodeKvs` при `segments.Length == 5 && segments[1] == "etcd" && segments[2] == "nodes" && segments[3] == "used"` и непустом `segments[4]` добавлять `segments[4]` в `HashSet<string>(StringComparer.Ordinal)` **до** проверки 16-hex `nodeId`; передать этот set в `EtcdDomainInfo` 4-м аргументом. `Nodes` и `Errors` не меняются.
  3. Перед зелёной фазой — ОТДЕЛЬНАЯ СБОРКА с тем же env-префиксом, полный лог `/tmp/datacluster-stage3/t4-green-build.log`; затем повторить команду теста из шага 1 в `/tmp/datacluster-stage3/t4-green.log`: ожидаемо `Passed: 5, Failed: 0, Skipped: 0` для `EtcdDomainParserTests`. Разрешено без сигнала лида.
- **Критерий проверки:** `git diff --check` EXIT=0; `grep -n "UsedNames" src/DataCluster.AdminPanel.Core/EtcdDomainInfo.cs src/DataCluster.AdminPanel.Etcd/Parsing/EtcdDomainParser.cs` непусто; `SnapshotRefresher.cs` не меняется (`nodeItems = Prefix(items, "/etcd/nodes/")` уже включает `/etcd/nodes/used/` и участвует в `TickUnchanged`); источник красного факта — `/tmp/datacluster-stage3/t4-red-build.log` (FAIL с CS1061 при отдельной сборке; `dotnet test --no-build` при проваленной сборке не запускается), зелёная фаза `/tmp/datacluster-stage3/t4-green.log` (`Passed: 5, 0 Failed, 0 Skipped`); до прогона — **не проверено**.

#### Задача 5. `WorkersMapper`/`ApplyStatus`: `applied` / `cert-error` / `unknown` по отпечатку целевого серта (`s3-5-workers-mapper`)

- **Цель:** заменить `pending-restart` на `cert-error`, выбрать целевой серт инстанса по `/etcd/nodes/used/` + `WorkerCerts`, передать `targetCertThumbprint` в UI.
- **Файлы:**
  - Modify `src/DataCluster.AdminPanel.Api/Inspection/WorkersQuery.cs`
  - Test `src/tests/DataCluster.AdminPanel.UnitTests/Inspection/WorkersMapperTests.cs`
  - Test `src/tests/DataCluster.AdminPanel.UnitTests/Inspection/WorkersDtoSerializationTests.cs`
- **Шаги:**
  1. **Красная фаза TDD:** в `WorkersMapperTests.cs` заменить `OnlyEtcdNode_AndApplyStatus` на `OnlyEtcdNode_AndPerInstanceApplyStatus` с `Domain = new EtcdDomainInfo(3, 1, [], UsedNames: (IReadOnlySet<string>)new HashSet<string>(["etcd-node-00a3-1", "etcd-node-00a3-2", "etcd-node-00a3-3"], StringComparer.Ordinal))`, `WorkerCerts = [new WorkerCertEntry("etcdnode", Cert("common")), new WorkerCertEntry("etcd-node-00a3-1", Cert("n1-cert")), new WorkerCertEntry("etcd-node-00a3-2", Cert("n2-cert"))]` и `WorkerEndpoints`:
     - `etcd-node-00a3-1` / `"n1-cert"` → `applied`, `TargetCertThumbprint == "n1-cert"`;
     - `etcd-node-00a3-2` / `"old"` → `cert-error`, `TargetCertThumbprint == "n2-cert"`;
     - `etcd-node-00a3-3` / `"common"` → `cert-error`, `TargetCertThumbprint == null` (managed без ключа серта);
     - `etcd-seed` / `"common"` → `applied`, `TargetCertThumbprint == "common"` (общий серт);
     - `etcd1` / `"old"` → `cert-error`, `TargetCertThumbprint == "common"`;
     - `etcd2` / `null` → `unknown`, `TargetCertThumbprint == "common"`.
     Добавить тест `ApplyStatus_AllThreeValues` с прямыми вызовами `WorkersMapper.ApplyStatus`: `(Cert("aa"), "aa") → "applied"`, `(Cert("aa"), "bb") → "cert-error"`, `(null, "aa") → "cert-error"`, `(Cert("aa"), null) → "unknown"`, `(null, null) → "unknown"`. Причина падения: текущий `ApplyStatus` возвращает `"pending-restart"` при расхождении и `"unknown"` при отсутствии целевого серта; `WorkerInstanceDto` не имеет `TargetCertThumbprint` → CS1061. Сначала ОТДЕЛЬНАЯ СБОРКА `dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release -p:NuGetAudit=false` с env-префиксом из раздела «Проверенный обход прав NuGet/Docker», лог `/tmp/datacluster-stage3/t5-red-build.log`; затем `dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkersMapperTests" > /tmp/datacluster-stage3/t5-red.log 2>&1`. Разрешено без сигнала лида.
  2. **Зелёная фаза:** в `WorkerInstanceDto` добавить последним параметром `string? TargetCertThumbprint = null`. В `WorkersMapper.Map`: `var usedNames = snapshot?.Domain?.UsedNames; var commonTarget = snapshot?.WorkerCerts.FirstOrDefault(e => e.Name == WorkerNames.EtcdNode)?.Cert;` и локальную функцию `TargetFor(string instance)`: если `usedNames?.Contains(instance) == true` → `snapshot?.WorkerCerts.FirstOrDefault(e => e.Name == instance)?.Cert`, иначе `commonTarget`. В `Select` подставить `TargetFor(e.InstanceId)`, передать `target?.Thumbprint` и `ApplyStatus(target, e.CertThumbprint)`. `WorkersViewDto.TargetCert` оставить = `commonTarget` (mutationGate и строка «Целевой серт» сохраняются). `ApplyStatus`:
     ```csharp
     if (instanceThumbprint is null) return "unknown";
     return target is not null && target.Thumbprint == instanceThumbprint ? "applied" : "cert-error";
     ```
     Обновить XML-комментарий (`applied | cert-error | unknown`).
   3. В `WorkersDtoSerializationTests.cs` в снапшот `TestSnapshots.Healthy(...)` явно добавить `WorkerEndpoints = [new WorkerEndpoint("etcd-node-00a3-1", "https://n1:8080", 1, "old")]` и `WorkerCerts` с `new WorkerCertEntry("etcd-node-00a3-1", new WorkerApiCert("aa", "CN=etcd-node-00a3-1", "CN=ca", ["etcd-node-00a3-1"], DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), 1, "etcdnode"))` (отпечаток инстанса `"old"` расходится с отпечатком `"aa"` целевого серта). Только после этого проверить, что сериализованный JSON не содержит `key_pem`/`BEGIN CERTIFICATE`, но содержит `"cert-error"` и `"targetCertThumbprint"`. Перед зелёной фазой — ОТДЕЛЬНАЯ СБОРКА с тем же env-префиксом, лог `/tmp/datacluster-stage3/t5-green-build.log`; затем повторить команду теста из шага 1 в `t5-green.log`: `WorkersMapperTests` + `WorkersDtoSerializationTests` all Passed, 0 Skipped. Разрешено без сигнала лида.
- **Критерий проверки:** `grep -En "pending-restart" src/DataCluster.AdminPanel.Api/Inspection/WorkersQuery.cs` — пусто; `grep -En "cert-error|TargetCertThumbprint" src/DataCluster.AdminPanel.Api/Inspection/WorkersQuery.cs` непусто; `git diff --check` EXIT=0; источник красного факта — `/tmp/datacluster-stage3/t5-red-build.log` (FAIL с CS1061 при отдельной сборке; `dotnet test --no-build` при проваленной сборке не запускается), зелёная фаза `/tmp/datacluster-stage3/t5-green.log` (0 Failed, 0 Skipped); до прогона — **не проверено**.

#### Задача 6. 404 для `etcdnode` в K на стороне панели (`s3-6-worker-cert-404`)

- **Цель:** закрыть `POST`/`GET /api/workers/etcdnode/server-cert` ответом 404 без вызова канала 1, сохранив `s3worker`.
- **Файлы:**
  - Modify `src/DataCluster.AdminPanel.Core/WorkerManagementModels.cs`
  - Modify `src/DataCluster.AdminPanel.Api/Operations/OperationsModule.cs`
  - Modify `src/DataCluster.AdminPanel.Api/Operations/WorkerCommands.cs`
  - Test `src/tests/DataCluster.AdminPanel.UnitTests/Operations/WorkerCommandsTests.cs`
- **Шаги:**
   1. **Красная фаза TDD:** в `WorkerCommandsTests.cs` добавить `ServerCert_EtcdNode_Returns404_WithoutAgentCall` (вызвать `PostServerCertAsync("etcdnode", ...)` и `GetServerCertAsync("etcdnode", ...)` с `RecordingGateway`, ожидать `result.Error` типа `WorkerProblemDetails` с `StatusCode == 404` и `gateway.SendCalls.Should().BeEmpty()`) и `ServerCert_S3Worker_ProxiesToChannel1` (`Result = new WorkerApiResult(200, """{"type":"s3worker","generated":true,"items":[]}""")`, ожидать `IsSuccess == true`, `SendCalls` содержит `POST`/`GET` на `/api/admin-panel/workers/s3worker/server-cert`). Причина падения: сейчас оба метода без гварда вызывают канал 1 и возвращают успех по ответу фейка. Сначала ОТДЕЛЬНАЯ СБОРКА `dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release -p:NuGetAudit=false` с env-префиксом из раздела «Проверенный обход прав NuGet/Docker», лог `/tmp/datacluster-stage3/t6-red-build.log`; затем `dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkerCommandsTests" > /tmp/datacluster-stage3/t6-red.log 2>&1`. Разрешено без сигнала лида.
   2. **Зелёная фаза:** в `WorkerTypes` добавить `public static IReadOnlySet<string> ServerCertTypes { get; } = new ReadOnlySet<string>(new HashSet<string>(["s3worker"], StringComparer.Ordinal));`; в `OperationsModule` в двух `Map*("/api/workers/{type}/server-cert")` заменить проверку на `if (!WorkerTypes.ServerCertTypes.Contains(type)) return UnknownType();`; в `WorkerCommands` добавить `using Microsoft.AspNetCore.Http;` и перевести `PostServerCertAsync`/`GetServerCertAsync` в блок-тело с точным гвардом (тип возврата — `Task<Result<WorkerServerCertResponseDto>>`, возвращается `Task.FromResult(...)`):
      ```csharp
      public Task<Result<WorkerServerCertResponseDto>> PostServerCertAsync(string type, CancellationToken ct)
      {
          if (!WorkerTypes.ServerCertTypes.Contains(type))
              return Task.FromResult(Result<WorkerServerCertResponseDto>.Failed(
                  new WorkerProblemDetails(StatusCodes.Status404NotFound, "")));
          return CallAsync(async () => ToDto(await _channel1.PostServerCertAsync(type, ct)));
      }
      ```
      и аналогично для `GetServerCertAsync` с `_channel1.GetServerCertAsync(type, ct)` (без обращения к gateway при 404). `PutCountAsync`, `GetWorkersAsync`, `GetActiveAddressesAsync` не трогать (`etcdnode` сохраняется).
   3. Перед зелёной фазой — ОТДЕЛЬНАЯ СБОРКА с тем же env-префиксом, лог `/tmp/datacluster-stage3/t6-green-build.log`; затем повторить команду теста из шага 1 в `t6-green.log`: `WorkerCommandsTests` all Passed, 0 Skipped. Разрешено без сигнала лида.
- **Критерий проверки:** `grep -En "ServerCertTypes" src/DataCluster.AdminPanel.Core/WorkerManagementModels.cs src/DataCluster.AdminPanel.Api/Operations/OperationsModule.cs src/DataCluster.AdminPanel.Api/Operations/WorkerCommands.cs` непусто; `git diff --check` EXIT=0; красная фаза `/tmp/datacluster-stage3/t6-red.log` (FAIL: 404 не возвращается), зелёная `/tmp/datacluster-stage3/t6-green.log` (0 Failed, 0 Skipped); до прогона — **не проверено**.

### Фронт B2. Frontend: статусы и алерт (`s3-7`, `s3-8`)

#### Задача 7. Утилиты UI: `cert-error`, `targetCertThumbprint`, построение алерта (`s3-7-frontend-status`)

- **Цель:** привести `applyStatus` и DTO frontend к контракту API и вынести чистую функцию формирования списка/текста алерта для тестирования без DOM.
- **Файлы:**
  - Modify `frontend/src/utils/workerApplyStatus.ts`
  - Modify `frontend/src/api/dto.ts`
  - Create `frontend/src/utils/workerCertAlert.ts`
  - Modify `frontend/src/utils/workerApplyStatus.test.ts`
  - Create `frontend/src/utils/workerCertAlert.test.ts`
- **Шаги:**
   1. **Красная фаза TDD:** в `workerApplyStatus.test.ts` заменить ожидание `'pending-restart'` на `'cert-error'`, добавить тесты `missing target with instance thumbprint is cert-error` (`applyStatus(null, 'bb') → 'cert-error'`) и `missing instance thumbprint is unknown` (`applyStatus(null, null) → 'unknown'`); создать `workerCertAlert.test.ts` с тестами `returns only cert-error instances` (смешанные `applied`/`cert-error`/`unknown`) и `alert message is null when no cert-error`, импортирующими `certErrorInstances`/`certErrorAlertMessage` из `./workerCertAlert`. Причина падения: текущий `applyStatus` возвращает `'pending-restart'`, модуль `workerCertAlert.ts` отсутствует → ошибка разрешения импорта. Команда в `frontend`: `npm run test > /tmp/datacluster-stage3/t7-red.log 2>&1`. Разрешено без сигнала лида.
  2. **Зелёная фаза:**
     - `workerApplyStatus.ts`: `export type ApplyStatus = 'applied' | 'cert-error' | 'unknown';` и `applyStatus(targetThumbprint, instanceThumbprint)`: `if (instanceThumbprint === null) return 'unknown'; return targetThumbprint === instanceThumbprint ? 'applied' : 'cert-error';` (точное совпадение с `WorkersMapper.ApplyStatus`, включая `null` против пустой строки).
     - `dto.ts`: в `WorkerInstanceDto` добавить `targetCertThumbprint: string | null;`.
     - Создать `workerCertAlert.ts` (комментарий по-русски, ссылка на `arch/adminpanel/03-panels.md` §3):
       ```ts
       import type { WorkersViewDto } from '../api/dto';
       import { applyStatus } from './workerApplyStatus';

       export function certErrorInstances(data: WorkersViewDto): string[] {
         return data.workers.flatMap(worker => worker.instances
           .filter(instance => applyStatus(instance.targetCertThumbprint, instance.certThumbprint) === 'cert-error')
           .map(instance => instance.instance));
       }

       export function certErrorAlertMessage(instances: string[]): string | null {
         if (instances.length === 0) return null;
         return `Ошибка серта: ${instances.join(', ')}. Выполняется/ожидается автоматическая замена узла.`;
       }
       ```
   3. Повторить `npm run test` в `/tmp/datacluster-stage3/t7-green.log`: `Test Files 6 passed`, `Tests ≥17 passed`, 0 failed; `npm run typecheck` → EXIT=0. Разрешено без сигнала лида.
- **Критерий проверки:** `grep -En "pending-restart" frontend/src/utils/workerApplyStatus.ts frontend/src/utils/workerCertAlert.ts frontend/src/utils/workerApplyStatus.test.ts frontend/src/utils/workerCertAlert.test.ts` — пусто; `git diff --check` EXIT=0; красная фаза `/tmp/datacluster-stage3/t7-red.log` (FAIL: `'pending-restart'` / импорт), зелёная `/tmp/datacluster-stage3/t7-green.log` (0 failed); до прогона — **не проверено**.

#### Задача 8. Страница «Воркеров»: баннер, красный статус, скрытие кнопок K для `etcdnode` (`s3-8-frontend-workers-page`)

- **Цель:** отобразить алерт на всё время расхождения, заменить «требуется перезапуск» на «ошибка серта», убрать кнопки процесса K для `etcdnode`, сохранить `mutationGate` и `s3worker`.
- **Файлы:**
  - Modify `frontend/src/utils/workerManagement.ts`
  - Modify `frontend/src/utils/workerManagement.test.ts`
  - Modify `frontend/src/pages/WorkersPage.tsx`
- **Шаги:**
   1. **Красная фаза TDD:** в `workerManagement.test.ts` добавить тесты `hasServerCertUi('etcdnode') === false` и `hasServerCertUi('s3worker') === true`. Причина падения: `hasServerCertUi` не экспортируется → TS-ошибка/TypeError. Команда: `npm run test > /tmp/datacluster-stage3/t8-red.log 2>&1`. Разрешено без сигнала лида.
  2. **Зелёная фаза:**
     - `workerManagement.ts`: импортировать `WorkerType`, добавить `export const SERVER_CERT_TYPES: readonly WorkerType[] = ['s3worker'];` и `export function hasServerCertUi(type: WorkerType): boolean { return SERVER_CERT_TYPES.includes(type); }`.
     - `WorkersPage.tsx`: импортировать `certErrorAlertMessage`, `certErrorInstances`, `applyStatus`, `hasServerCertUi`; в `WorkerManagementSection` обернуть блок кнопок «Проверить серты»/«Сгенерировать серты» и таблицу `cert` в `hasServerCertUi(type)`; в `WorkersPage` вычислить `const certAlert = certErrorAlertMessage(query.data ? certErrorInstances(query.data) : []);` и отобразить `{certAlert && <Alert color="red" mt="sm">{certAlert}</Alert>}` после `<LoadState .../>` (без состояния закрытия — баннер живёт всё время расхождения); в таблице инстансов заменить `applyStatus(worker.targetCert?.thumbprint ?? null, instance.certThumbprint)` на `applyStatus(instance.targetCertThumbprint, instance.certThumbprint)`, цвета `applied → green`, `cert-error → red`, `unknown → gray`, текст `applied → 'применён'`, `cert-error → 'ошибка серта'`, `unknown → '—'`. Блок `mutationGate`, «Эффективный конфиг», блок «Серты», «Задать количество», active-addresses не менять.
   3. Повторить `npm run test` в `/tmp/datacluster-stage3/t8-green.log` и `npm run typecheck` → EXIT=0; `grep -En "pending-restart|требуется перезапуск|Заменить" frontend/src/pages/WorkersPage.tsx` — пусто. Разрешено без сигнала лида.
- **Критерий проверки:** `git diff --check` EXIT=0; баннер conditionally рендерится из `useWorkers()` без dismiss; для `etcdnode` нет вызовов `getWorkerServerCert`/`postWorkerServerCert`; красная фаза `/tmp/datacluster-stage3/t8-red.log` (FAIL), зелёная `/tmp/datacluster-stage3/t8-green.log` (0 failed); до прогона — **не проверено**.

### Фронт C. Интеграционные тесты API и проверка UI-бандла (`s3-9`, `s3-10`)

#### Задача 9. Интеграция API: статусы по отпечаткам и 404 для `etcdnode` в K (`s3-9-it-workers-api`)

- **Цель:** доказать на реальном etcd + `PanelFactory` + `FakeEtcdNodeAgent`, что `GET /api/workers` отдаёт корректные `applyStatus`/`targetCertThumbprint` для managed и seed/внешних и что `etcdnode/server-cert` → 404, а `s3worker` не затронут.
- **Файлы:**
  - Create `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkersCertStatusIntegrationTests.cs`
  - Modify `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerManagementIntegrationTests.cs`
- **Шаги:**
  1. **Красная фаза TDD:** в `WorkerManagementIntegrationTests.cs` внутри `ServerCertEndpoints_ExposeGenerationFactsOnly_AndEmptyItemsGeneratedTrue` добавить перед проверкой `unknown`:
     ```csharp
     (await client.GetAsync("/api/workers/etcdnode/server-cert", ct)).StatusCode
         .Should().Be(HttpStatusCode.NotFound);
     (await client.PostAsync("/api/workers/etcdnode/server-cert", null, ct)).StatusCode
         .Should().Be(HttpStatusCode.NotFound);
     agent.AdminPanel.WorkerRoutes.Should().NotContain(r => r.Contains("/etcdnode/server-cert", StringComparison.Ordinal));
     ```
       и создать `WorkersCertStatusIntegrationTests.cs` с тестом `GetWorkers_UsesPerInstanceTargetForManaged_AndCommonForSeedExternal`: создать `new FakeAdminPanelBackend(fixture.Keys)`, засеять в его `Keys` ключ `/workers/api_tls/servers/etcdnode/<managed>` со значением `{"cert_pem":"<NodeCertPem>","key_pem":"<NodeKeyPem>","updated_unix":1759330000,"updated_by":"etcdnode"}`, где `(NodeCertPem, NodeKeyPem) = TestPki.Issue(fixture.CaPem, fixture.CaKeyPem, <managed>, TestPki.ServerAuth)`; поднять `FakeEtcdNodeAgent.StartAsync(fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, backend)` + `PanelFactory` (`EtcdContainerFixture.cs:336`, пример вызова и `EnsureRefreshedAsync` — `WorkerManagementIntegrationTests.cs:20–25`), подменить `IDiscoveryStore` списком из 6 `WorkerEndpoint` (managed applied / managed cert-error / managed без ключа серта / seed applied / external cert-error / external unknown) с `cert_thumbprint` = `Convert.ToHexString(SHA256.HashData(X509Certificate2.CreateFromPem(pem).RawData)).ToLowerInvariant()` для `pem` = `NodeCertPem` или `fixture.ServerCertPem` (общий серт) либо `null`, вызвать `factory.EnsureRefreshedAsync(ct)`, залогиниться и сделать `GET /api/workers`; ассерты по JSON: `applyStatus` = `applied`/`cert-error`/`unknown`, `targetCertThumbprint` = отпечаток нужного серта либо `null`, тело НЕ содержит `"pending-restart"`. Причина падения: панель сейчас не различает managed и общий серт, возвращает `pending-restart` и проксирует `etcdnode/server-cert` на агента (фейк отдаёт 200). Перед фазой — ОТДЕЛЬНАЯ СБОРКА `dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release -p:NuGetAudit=false` с env-префиксом из раздела «Проверенный обход прав NuGet/Docker», лог `/tmp/datacluster-stage3/t9-red-build.log`; вместе с прогоном `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage3/t9-red.log 2>&1` **ВСЯ ЗАДАЧА 9 ОТЛОЖЕНА до явного сигнала лида вместе с `DataCluster.E2ePrepare` и интеграционными сериями (G3/G4); не проверено (отложено до сигнала лида)**. Тестовые файлы задачи 9 пишутся заранее.
   2. **Зелёная фаза:** правки не требуются, если задачи 4–6 выполнены; при выявлении расхождения править ТОЛЬКО код AdminPanel в рамках задач 4–6 (не тесты ослаблять). Перед зелёной фазой — ОТДЕЛЬНАЯ СБОРКА с тем же env-префиксом, лог `/tmp/datacluster-stage3/t9-green-build.log`; прогон повторить в `/tmp/datacluster-stage3/t9-green.log`: `Passed: 17` (16 базовых + 1 новый), `Failed: 0`, `Skipped: 0`. **ОТЛОЖЕНО до явного сигнала лида вместе с задачей 9 и интеграционными сериями; не проверено (отложено до сигнала лида)**.
  3. Оба теста обёрнуты в `try { ... } catch { fixture.MarkFailed(); throw; }`; `EtcdContainerFixture` обеспечивает GUID-изоляцию, own-only teardown, телеметрию и `[PHASE]`-метки; вручную чужую зачистку не выполнять.
- **Критерий проверки:** `grep -En "cert-error|pending-restart|etcdnode/server-cert"` по новому файлу и `WorkerManagementIntegrationTests.cs` показывает все ассерты; `git diff --check` EXIT=0 (проверяется сейчас); полный лог серии `/tmp/datacluster-stage3/t9-green.log` и прогон красной/зелёной фаз — **не проверено (отложено до сигнала лида)**.

#### Задача 10. Интеграционная проверка UI-бандла и отсутствия legacy (`s3-10-it-ui-bundle`)

- **Цель:** подтвердить, что собранный SPA-бандл содержит алерт «ошибка серта» и не содержит `pending-restart`/«требуется перезапуск»/«Заменить», а также что `wwwroot` не попадает в коммит.
- **Файлы:** проверочная задача — исходники не меняет; читает `src/DataCluster.AdminPanel.Api/wwwroot` из корня worktree (путь сборки из `frontend/vite.config.ts`: `../src/DataCluster.AdminPanel.Api/wwwroot` относительно `frontend`).
- **Шаги (рабочие каталоги явно разделены: `npm run build`/`npm run typecheck`/`npm run test` — из `frontend`; grep-проверки бандла, `git checkout`/`git status` — из корня worktree):**
  1. **Красная фаза (проверка стартового состояния до задач 7–8):** из `frontend` запустить `npm run build > /tmp/datacluster-stage3/t10-red-build.log 2>&1`; из корня worktree: `grep -Eo "ошибка серта" src/DataCluster.AdminPanel.Api/wwwroot/assets/index-*.js | wc -l` → `0`, `grep -Eo "требуется перезапуск|pending-restart" src/DataCluster.AdminPanel.Api/wwwroot/assets/index-*.js | wc -l` → ≥2 (при работе из `frontend` использовать путь `../src/DataCluster.AdminPanel.Api/wwwroot/assets/index-*.js`). Разрешено без сигнала лида.
  2. **Зелёная фаза (в Фронте C, после задач 7–8):** из `frontend` запустить `npm run build > /tmp/datacluster-stage3/t10-green-build.log 2>&1` и `npm run typecheck` → EXIT=0; из корня worktree:
      - `grep -Eo "ошибка серта|Выполняется/ожидается автоматическая замена узла" src/DataCluster.AdminPanel.Api/wwwroot/assets/index-*.js | wc -l` → ≥2;
      - `grep -Eo "требуется перезапуск|pending-restart|Заменить" src/DataCluster.AdminPanel.Api/wwwroot/assets/index-*.js | wc -l` → `0`.
     Разрешено без сигнала лида.
  3. Из корня worktree откатить сгенерированный бандл к HEAD: `git checkout -- src/DataCluster.AdminPanel.Api/wwwroot`, затем `git status --short` не показывает `wwwroot` (аналогично этапу 1, N3). Полный вывод всех команд — в `/tmp/datacluster-stage3/t10-checks.log`.
- **Критерий проверки:** все три grep-проверки дают ожидаемые счётчики; `git status --short` чисто по `wwwroot`; `git diff --check` EXIT=0; красная проверка `/tmp/datacluster-stage3/t10-red-build.log`, зелёная `/tmp/datacluster-stage3/t10-green-build.log`; до прогона — **не проверено**.

## Гейты (сборка и юнит-тесты разрешены; тяжёлые прогоны отложены)

### СЕЙЧАС разрешено (сериализация с этапом 2)

- **(а) РАЗРЕШЕНО БЕЗ СИГНАЛА ЛИДА:** ведение плана, канон
  `arch/adminpanel/**`, код, тестовые файлы (включая файлы задачи 9),
  статические проверки `git diff --check`, Release-сборка проекта (G1) и
  прогон юнит-тестов (G2) перед каждой красной/зелёной TDD-фазой задач 4–8,
  а также `npm run build`/`npm run typecheck`/`npm run test` frontend и
  `npm run build` задачи 10. Отдельная сборка перед каждой красной/зелёной
  фазой — штатная часть TDD; сборка и тесты — ОТДЕЛЬНЫМИ командами, каждая
  в фоне с полным логом в `/tmp/datacluster-stage3/…`.
- **(б) ОТЛОЖЕНО ДО ЯВНОГО СИГНАЛА ЛИДА ЗАДАЧИ:** интеграционная серия
  задачи 9 (`DataCluster.AdminPanel.IntegrationTests` с etcd-контейнером,
  включая сборку перед её фазами и красную/зелёную фазы), `DataCluster.E2ePrepare`
  (G3), интеграционные серии (G4), телеметрия/own-only зачистка этих серий
  (G5/G6), приёмка панели старта (G8). Тяжёлые прогоны идут по очереди,
  один в момент времени; отложенные фазы помечены в плане как
  «не проверено (отложено до сигнала лида)». Тестовые файлы задачи 9
  пишутся заранее, до сигнала; после сигнала задача 9 выполняется в общем
  порядке гейтов.
- Открытый вопрос N4 из `stage-3/review.md` снят решением пользователя
  (дословно через лида задачи): «собирать проект и прогонять юнит тесты - да,
  если еще что то то надо уточнить еще». Уточнение лида задачи по задаче 9:
  разрешение буквально покрывает сборку и юнит-тесты перед TDD-фазами,
  интеграционная серия задачи 9 (с etcd-контейнером, G3/G4) в него не входит;
  дополнительных уточнений не требуется.

### Проверенный обход прав NuGet/Docker (только `/tmp`, файлы репозитория не менять)

Источник проверенных значений: `stage-3/lead-log.md`,
`/tmp/datacluster-stage1-final2/{nuget-packages,nuget-http,nuget-plugins,nuget-scratch,docker-config}`.
Env-префикс ставится ПРИ САМОЙ КОМАНДЕ (не `export`), сборка и тесты —
ОТДЕЛЬНЫМИ командами; при отсутствии `~/.docker/cli-plugins` в
`DOCKER_CONFIG` создаётся симлинк `cli-plugins`:

```bash
NUGET_PACKAGES=/tmp/datacluster-stage3/nuget/packages \
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3/nuget/http \
NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3/nuget/plugins \
NUGET_SCRATCH=/tmp/datacluster-stage3/nuget/scratch \
DOCKER_CONFIG=/tmp/datacluster-stage3/docker-config \
dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false \
  > /tmp/datacluster-stage3/gates/G1-build.log 2>&1
```

### Таблица измеримых гейтов (G0–G2 разрешены; G3–G8 отложены)

| Гейт | Команда (фон, полный лог в файл) | Ожидаемый результат | Статус |
|---|---|---|---|
| G0 | `git diff --check` | `EXIT=0` | разрешён сейчас |
| G1 Release-сборка (включая отдельную сборку перед каждой TDD-фазой задач 4–8, 10) | env-префикс выше + `dotnet build src/DataCluster.slnx -c Release -p:NuGetAudit=false` (перед фазой — сборка соответствующего тестового проекта с тем же префиксом) | `Build succeeded`, `0 Warning(s)`, `0 Error(s)`; `gates/G1-build.log`, `t<N>-<red|green>-build.log` | **РАЗРЕШЁН без сигнала лида; не проверено** |
| G2 юнит-серии | env-префикс выше + 7 × `dotnet test src/tests/<Project>.csproj -c Release --no-build > gates/G2-<Project>.log 2>&1` (`DataCluster.Shared.Core.UnitTests`, `DataCluster.Shared.Docker.UnitTests`, `DataCluster.Shared.Etcd.UnitTests`, `DataCluster.Shared.Metrics.UnitTests`, `DataCluster.EtcdNode.UnitTests`, `DataCluster.StartupPanel.UnitTests`, `DataCluster.AdminPanel.UnitTests`); в `frontend`: `npm run test > gates/G2-frontend.log 2>&1` | 7/7 проектов + frontend: `Failed: 0`, `Skipped: 0`; AdminPanel.UnitTests 176 (база 172 + 4 из задач 4–6), frontend 19 (база 13 + 6 из задач 7–8) | **РАЗРЕШЁН без сигнала лида; не проверено** |
| G3 E2E-образы | env-префикс + `dotnet run --project src/tests/DataCluster.E2ePrepare -c Release --no-build > gates/G3-prepare.log 2>&1` | `EXIT=0`, 3 образа, `[PHASE]`-метки и тайминг | **ОТЛОЖЕН до сигнала лида** |
| G4 интеграции AdminPanel (включая сборку и красную/зелёную фазы задачи 9) | env-префикс + `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > gates/G4-admin-it.log 2>&1` | `EXIT=0`, `Passed: 17` (16 базовых + 1 новый), `Failed: 0`, `Skipped: 0`; запускать ТОЛЬКО после G3 и только одну серию за раз; файлы тестов задачи 9 пишутся заранее | **ОТЛОЖЕН до сигнала лида** |
| G5 зачистка | после КАЖДОЙ серии: docker-логи/inspect всех контейнеров серии ДО удаления → удаление ТОЛЬКО own-only объектов с GUID серии → ассерт чистоты | `G5-*.log`: 0 own-only контейнеров/сетей/томов; чужие объекты не тронуты | **ОТЛОЖЕН до сигнала лида** |
| G6 телеметрия | сбор логов контейнеров, `[PHASE]` для фаз >60 с, артефакты `/tmp/datacluster-*` | `gates/G6-telemetry.log`, причины долгих фаз зафиксированы даже на зелёном прогоне | **ОТЛОЖЕН до сигнала лида** |
| G7 гигиена и границы | `grep -REn "\[Skip\]|\[Ignore\]"` по изменённым тестам; `git diff --stat`; `git diff --check` | 0 скипов; в диффе НЕТ `Directory.Packages.props`, `Directory.Build.props`, `src/DataCluster.slnx`, `arch/etcdnode/**`, `src/DataCluster.EtcdNode.*`, `src/tests/DataCluster.EtcdNode.*`, `wwwroot/**`, `stage-3/review.md`; `EXIT=0` | статическая часть (`git diff --check`) разрешена сейчас; полная проверка после прогонов — **ОТЛОЖЕНА до сигнала лида** |
| G8 приёмка панели старта | только по отдельному сигналу лида задачи: подъём compose → старт контура → проверки → повторный старт → export → stop → зачистка | по чек-листу проекта, без остатков | **ОТЛОЖЕН до сигнала лида** |

**Внескоуповый фейл (НЕ чинить):** `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite`
(`createdUnix=1756500000` от 2025-08-29 раньше `NotBefore` свежего CA 2026-12-26,
`ArgumentException` в `ApiTlsCertificateFactory.Issue`; зафиксирован в
`stage-1/lead-log.md` §6, лог `/tmp/datacluster-stage1-final2/G4-etcd-final.log`).
Для отдельной задачи: тест, команда, коммит, ошибка, артефакты. Этап 3 его
не запускает и не правит; если всплывёт на объединённом прогоне — зафиксировать
и продолжить.

## Ревью, риски и откат

### Ревью (обязательно, `REVIEW.md` §4–§7)

1. После каждой задачи 1–10 запускается СВОЙ ревьюер-субагент в фоне:
   `s3-<номер>-rv` (например `s3-5-workers-mapper-rv`), отчёт — отдельный файл
   `stage-3/review-task-<номер>.md` по шаблону `REVIEW.md` §7, вердикт в начале.
   Ревьюер только читает, доказательства с `файл:строка`, запуск команд запрещён.
2. Замечания исправляются ТОТ ЖЕ субагент, что писал задачу; повторное ревью —
   по `REVIEW.md` §4.7 / §5.6; при правках высокой/критичной важности — НОВЫЙ
   ревьюер. Файл `review-task-<номер>.md` УДАЛЯЕТСЯ сразу после приёмки задачи.
3. После приёмки всех 10 задач — ревью этапа целиком (`s3-stage-review`) в
   `stage-3/review.md` до вердикта «принимается», **0 блокеров**, с таблицей
   статусов прошлых пунктов. `stage-3/review.md` НЕ коммитить (не добавлять в индекс).
4. Ревью плана (`s3-plan-review`) выполняется по `REVIEW.md` §4 до начала
   Фронта A; правки плана вносит ТОТ ЖЕ субагент `s3-plan` точечно.

### Риски и откат

| Риск | Последствие | Обнаружение | Митигация / откат |
|---|---|---|---|
| 4-й параметр `EtcdDomainInfo.UsedNames` сломает существующие 3-аргументные вызовы | Ошибка компиляции в `SnapshotBuilderTests.cs:16`, `CoreSnapshotTests.cs:39` | G1 | Сделать параметр необязательным `= null`; откат — вернуть `EtcdDomainInfo.cs`, `EtcdDomainParser.cs`, `EtcdDomainParserTests.cs` к `ae793b6` |
| Managed-инстанс без `/workers/api_tls/servers/etcdnode/<name>` получит `cert-error` вместо фоллбэка на общий серт | По спеке §5.1 это корректно, но в переходный период алерт будет гореть до ротации | Интеграционный тест `t9` (managed без ключа серта), UI-бандл `t10` | Фоллбэк на общий серт ЗАПРЕЩЁН; откат только при отмене требования лидом |
| `wwwroot` (результат `npm run build`) попадёт в коммит | Артефакт сборки в репозитории, как N3 этапа 1 | `git status --short` в задаче 10, G7 | `git checkout -- src/DataCluster.AdminPanel.Api/wwwroot` после проверки бандла |
| Нет прав на NuGet/Docker при гейтах | Сборка/прогон падают до тестов | G1/G3/G4 | Обход через `/tmp` (env-префикс, временный `DOCKER_CONFIG`), файлы репозитория не менять; если недоступно и в `/tmp` — остановиться и доложить лиду с логом |
| Для 404 в K фактически потребуется правка `src/DataCluster.EtcdNode.App/**` | Нарушение границы «один файл — один трек» | Задача 9, проверка базы в разделе «Границы» | НЕ править чужой трек; поднять открытый вопрос лиду задачи и встать на паузу |
| Параллельный тяжёлый прогон этапа 2 | Конфликт образов/контейнеров/сетей, ложные фейлы | Сериализация лида задачи | G3–G8 ТОЛЬКО по явному сигналу лида (тяжёлые прогоны по очереди); G1/G2 разрешены без сигнала, own-only зачистка после КАЖДОЙ серии |
| Клиент `adminpanel` кэширует старый серт агента | Ложный `cert-error` после ротации | Интеграция с реальным discovery | Канон `01-architecture.md` §6: клиентский серт/CA читаются один раз при старте и перевыпускаются пересозданием контейнера; в скоуп этапа 3 не входит |

**Откат：** коммитов в worktree нет; откат выполняется точечно
`git checkout -- <список файлов задачи>` с сохранением `stage-3/plan.md`,
`stage-3/lead-log.md` и непроверяемого `stage-3/review.md`, затем
`git diff --check` EXIT=0. Необратимых операций (миграции, удаление данных,
чужих контейнеров/томов) этап не выполняет.
