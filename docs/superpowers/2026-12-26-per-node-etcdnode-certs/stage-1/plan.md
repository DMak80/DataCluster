# План этапа 1: Контракт серта узла — выпуск, чтение, удаление

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Зафиксировать в `arch/` и реализовать базовый контракт индивидуального серверного серта управляемого узла `etcdnode`: выпуск до контейнера, выбор серта агентом с fail-fast, удаление вместе с ключами ноды, сужение SAN общего серта, 404 для процесса K и redaction `key_pem`.

**Architecture:** Канон `arch/` обновляется до кода; лидер EtcdNode выпускает ключ `/workers/api_tls/servers/etcdnode/<name>` в точке A5 до создания контейнера и удаляет его в точках чистки ключей ноды; агент выбирает серт по роли/имени без фоллбэка; панель отдаёт метаданные целевого серта в снапшоте.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), Docker-only contour, etcd, X.509 (`System.Security.Cryptography.X509Certificates`), Testcontainers для интеграционных тестов.

**Spec:** `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs/docs/superpowers/2026-12-26-per-node-etcdnode-certs/spec.md` (разделы 1–3, §5.3, §5.4, §7 «Этап 1»); черновик `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs/docs/superpowers/2026-12-26-per-node-etcdnode-certs/draft.md` (в worktree `stage-1` этих файлов нет, источник — соседний worktree задачи).

**Worktree / base:** `feat-per-node-etcdnode-certs-stage-1`, база `f02fe2d`.

## Чек-лист проработки плана

- [x] Прочитать обязательные документы (`AGENTS.base.md`, `TASKS.md` §5, §6, `TESTS.md`, `REVIEW.md` §4, `AGENTS.md` worktree) и спеку.
- [x] Проверить фактические пути и разделы `arch/` и состояние кода на базовом коммите.
- [x] Заполнить таблицу «спека → задача» с покрытием всех пунктов этапа 1.
- [x] Сформулировать упорядоченные задачи (канон до кода, максимум параллели без пересечений по файлам).
- [x] У каждой задачи: цель, шаги, точные пути, ссылки на канон, критерий готовности (команда + ожидаемый результат), провал/откат, риски.
- [x] Добавить измеримые гейты этапа в конце плана.
- [x] Исправление третьего ревью: N19–N22 закрыты точечными правками (порядок `--no-build` после G1b, подготовка ключа в A4-тесте, расширение фильтров G5, откат задачи 17).
- [x] Исправление четвёртого ревью: N21 закрыт точечно — `docker ps` в G5 дополнительно покрывает `node1-<RunTag>`..`node3-<RunTag>` фикстуры `EtcdNodeLiveLeaderEnvironment`.
- [x] Исправление ревью после правки `:172`/`:356`: N23 закрыт точечно — задача 18 подготавливает `ApiTlsProcess` и засевает `/workers/api_tls/etcdnode` с CA, задача 15 сохраняет гвард `if (apiTls is not null)` для fail-closed чтения.
- [x] Самопроверка: отсутствие незаполненных мест и догадок, согласованность ссылок и путей, EXECUTABLE буквально.
- [x] Исправление первого ревью: N1–N13 закрыты точечными правками (имена субагентов, канон `01-agent.md` §4, собираемость, NuGet-обход и порядок G1, красная фаза 17–25, регрессия 22, ссылки на внешнюю спеку, G5, задача 3, `common`, цитаты A5, `cd` в G3/G4).

## Global Constraints

- Канон `arch/` — единственный источник истины; правка канона предшествует коду, ссылки в `arch/` строго иерархичны (родитель, сосед, непосредственный ребёнок).
- Бюджеты таймаутов/дедлайнов без согласования с пользователем не меняются; `NodeBootSec` ≤ 100 и > 0, `NodeDeadSec` > 0, `HealthIntervalSec` > 0, `scan/keepalive` < `multiplier × check`; бюджет бутстрапа интеграционных фикстур ≤ 100 с.
- P/Invoke (`DllImport`/`LibraryImport`) запрещён: только управляемый .NET API (`System.Security.Cryptography`, `System.Security.Cryptography.X509Certificates`).
- .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), версии пакетов — только `src/Directory.Packages.props`.
- Компоненты запускаются только в docker; прод-контур EtcdNode host-портов не имеет, API работает по DNS-именам внутри единой docker-сети.
- Внешние docker-образы — из локального registry `192.168.0.1:5000`; локально собираемые `datacluster/etcdnode:dev` в registry не кладутся; E2E-образы собираются publish-ом на хосте, в контейнер копируются только артефакты.
- Скипов в штатном прогоне тестового проекта нет; каждый интеграционный тест поднимает своё GUID-изолированное окружение и полностью чистит его в teardown при любом исходе; зачистка контейнеров/сетей после каждой тестовой серии обязательна; телеметрия логов снимается до удаления; перезапуск упавших тестов для выяснения причины без согласия запрещён.
- Сборка и тесты — двумя ОТДЕЛЬНЫМИ командами, тесты только с `--no-build`, env-префикс при самой команде (не `export`).
- Имена новых субагентов — только `[a-z0-9-]`, до 32 символов, начинаются с буквы, не `lead`, без пробелов и точек: `s1-<номер>-<название>` для задачи и `s1-<название>` для работы по всему этапу целиком; `<название>` на усмотрение запускающего.
- Обход `NU1900` (отказ прав на `~/.local/share/NuGet/http-cache`) во всех командах сборки, тестов и `dotnet run`: буквальный env-префикс при самой команде (без `export`, без правок файлов репозитория): `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en` плюс `-p:NuGetAudit=false`; факт и причина обхода фиксируются в журнале гейтов.
- Спека и черновик читаются из соседнего worktree по абсолютным путям из шапки; в worktree `stage-1` их нет.
- Запрещено изменять `main`, push, merge, править `spec.md`/`draft.md`, `memory.md`; работа только в worktree `feat-per-node-etcdnode-certs-stage-1` (база `f02fe2d`).

## Карта файлов и порядок исполнения

**Именование субагентов (TASKS.md §5.3, уточнённое требование пользователя):** каждой задаче соответствует субагент `s1-<номер>-<название>` из `[a-z0-9-]` до 32 символов (например `s1-1-00-etcd-contract`, `s1-12-apitls-process`, `s1-25-per-node-cert-live-tests`), ревью плана / ревью этапа / прогон гейтов — `s1-plan-review`, `s1-stage-review`, `s1-gates`. Номер задачи — стабильный идентификатор; порядок исполнения задаётся фронтами ниже (поэтому задача 26 во фронте A1 исполняется до фронта B0).

**Порядок (фронты):**

| Фронт | Задачи | Исполнение | Правило |
|---|---|---|---|
| A0. Фундамент канона | 1 | последовательно | `00-etcd-contract.md` задаёт ключ, SAN и инвариант удаления; остальные каноны ссылаются на его §1–§2 |
| A1. Канон (своя часть) | 2, 3, 4, 5, 6, 7, 26 | параллельно | один файл — один трек; задача 2 единственная владеет `l-etcdnode-server-cert.md` и `enums.md` §14; задача 26 единственная владеет `01-agent.md` §4; все — до кода |
| B0. Код: базовые типы и независимые модули | 8, 9, 10, 11 | параллельно | `EtcdDomainKeys.cs`, `ApiTlsCertificateFactory.cs`, `TlsEndpoints.cs`, `SnapshotRefresher.cs` |
| B1. Код: процессы и ридер/redaction | 12, 13, 14 | параллельно, после B0 | `ApiTlsProcess.cs`, `WorkerApiCertReader.cs`, `AdminPanelKeysHandler.cs` используют константы из задачи 8 |
| B2. Код: интеграция в A5 и старт агента | 15, 16 | параллельно, после B1 | `MembershipProcess.cs` использует контракт задачи 12; `Program.cs` — контракты задач 10, 13 |
| C. Тесты (юнит + интеграционные) | 17–25 | параллельно, после B2 | один тестовый файл — один трек; красная фаза проверяется относительно базы `f02fe2d` |
| G. Гейты этапа | G1 (до C), G1b (после C), G2–G7 (после G1b) | G1 сразу после B2, затем C, затем G1b, затем G2–G7 | измеримые проверки, не отдельные задачи вне спеки; `--no-build` критерии задач 9, 11 опираются на G1, `--no-build` критерии задач 17–25 проверяются после G1b (сборка после всех правок тестовых файлов фронта C, до G2/G4) |

**Пересечения по файлам:** отсутствуют внутри каждого фронта. Файлы, общие с этапами 2–4, в этапе 1 не меняются: `arch/etcdnode/08-operability.md`, `processes/i-worker-reconcile.md`, `processes/k-worker-server-cert.md`, `arch/adminpanel/**`, `src/DataCluster.AdminPanel.Api/Inspection/WorkersQuery.cs`, `frontend/**`. Канон `arch/etcdnode/01-agent.md` §4 обновляется в задаче 26 во фронте A1 до кода.

**Карта файлов:**

| Файл | Действие | Задача |
|---|---|---|
| `arch/etcdnode/00-etcd-contract.md` | Modify | 1 |
| `arch/etcdnode/processes/l-etcdnode-server-cert.md` | Create | 2 |
| `arch/etcdnode/processes/enums.md` | Modify (§13 уточнение, новый §14) | 2 |
| `arch/etcdnode/processes/f-api-tls.md` | Modify | 3 |
| `arch/etcdnode/processes/a-membership.md` | Modify | 4 |
| `arch/etcdnode/processes/b-node-supervisor.md` | Modify | 5 |
| `arch/etcdnode/07-api.md` | Modify | 6 |
| `arch/etcdnode/09-api-sections.md` | Modify | 7 |
| `arch/etcdnode/01-agent.md` | Modify (§4) | 26 |
| `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs` | Modify | 8 |
| `src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs` | Modify | 9 |
| `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs` | Modify | 10 |
| `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` | Modify | 11 |
| `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` | Modify | 12 |
| `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs` | Modify | 13 |
| `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` | Modify | 14 |
| `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` | Modify | 15 |
| `src/DataCluster.EtcdNode.App/Program.cs` | Modify | 16 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs` | Modify | 17 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessLeaderEndpointTests.cs` | Modify | 18 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerApiCertReaderTests.cs` | Modify | 19 |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` | Modify | 20 |
| `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs` | Modify | 21 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs` | Modify | 22 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelKeysEndpointTests.cs` | Modify | 23 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs` | Modify | 24 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/PerNodeCertLiveTests.cs` | Create | 25 |

## Таблица «спека → задача»

| Пункт спеки | Требование этапа 1 | Задачи (канон → код → тесты) |
|---|---|---|
| §1.3, §2.1 | Ключ `/workers/api_tls/servers/etcdnode/<name>`, JSON `{"cert_pem","key_pem","updated_unix","updated_by"}`, CN `<name>`, EKU `serverAuth`, 3650 дней, подпись `client_ca_key_pem`, SAN `<name>`, `localhost`, `host.docker.internal`, IP `127.0.0.1`, CA не копируется | 1, 2, 8, 9, 12, 17, 25 |
| §2.2 | SAN общего серта: ядро + DNS только внешних/стендовых членов; без managed-имён и ожидаемого `<name>` | 1, 3, 6, 12, 17, 24 |
| §2.3 | Общий корневой CA, запрет отдачи `client_ca_key_pem` и канонической пары; публичный `client_ca_pem` для доверия | 1, 3, 7, 10, 12, 13, 14, 20, 23 |
| §2.4 (часть 1) | Исключение `etcdnode` из процесса K: `/workers/api_tls/servers/etcdnode` не создаётся, `POST`/`GET .../workers/etcdnode/server-cert` → 404; таблица K (enums §13) только для типов с сертом на тип; `GET /workers/etcdnode` и `PUT .../count` без изменений | 2, 6, 22 |
| §2.4 (часть 2) | Redaction `key_pem` для `/workers/api_tls/servers/etcdnode/<name>` так же, как для `/workers/api_tls/servers/<type>`; не-JSON → `{"key","error"}` | 7, 14, 20, 23 |
| §2.5 | Удаление серта в точках A4 (`keepTombstone:false`), A6 и `CleanupOrphanKeysAsync`; запрет удаления при tombstone `REMOVING` (`keepTombstone:true`) | 1, 2, 4, 5, 15, 18, 25 |
| §3.1 | Исполнитель — только лидер под `/etcd/leader` в `ReconcileLoop`; вход/выход, cancellation-гвард, решение по факту ключей | 2, 3, 12 |
| §3.2 | Полная таблица 7 состояний (`ABSENT`, `ISSUE_FAILED`, `VALID`, `REISSUE_PENDING`, `APPLIED`, `CERT_MISMATCH`, `DELETED`) и переходы; на этапе 1 реализуются первые четыре + удаление (`DELETED` в точках чистки) | 2, 12, 15, 17, 18, 25 |
| §3.3 | Выпуск в A5 до создания контейнера; выбор серта агентом по роли/имени; fail-fast для managed без фоллбэка на общий серт; отпечаток из Kestrel в `/etcd/api/<id>` | 2, 4, 6, 10, 12, 13, 15, 16, 18, 19, 25, 26 |
| §3.4 | Идемпотентность: валидный ключ не переписывается, ошибка не меняет существующее значение, `updated_unix` только при перевыпуске, takeover по факту | 2, 3, 12, 15, 17, 25 |
| §5.3 | 404 для `POST`/`GET /api/admin-panel/workers/etcdnode/server-cert`; `s3worker` без изменений | 6, 22 |
| §5.4 (redaction, контракт этапа 1) | Redaction `key_pem` для новых ключей в `POST /api/admin-panel/keys` | 7, 14, 20, 23 |
| §7 «Этап 1», канон | Своя часть `arch/`: 00, новый `l-...`, `enums.md`, `f-...`, `a-...`, `b-...`, 07, 09, плюс `01-agent.md` §4 по §3.3 | 1–7, 26 |
| §7 «Этап 1», код | Выбор серта агентом, выпуск в A5, удаление с ключами ноды, метаданные целевого серта в снапшоте, 404 K, redaction | 8–16 |
| §7 «Этап 1», тесты | Юнит + интеграционные: выпуск до контейнера, старт на своём серте, fail-fast, удаление с ключами ноды, SAN общего серта, redaction, 404 K | 17–25, G1–G7 |

## Задачи

### Фронт A0: фундамент канона

#### Задача 1: `00-etcd-contract.md` (субагент `s1-1-00-etcd-contract`)

- **Порядок:** последовательно до задач 2–7; канон до кода.
- **Цель:** зафиксировать ключ серта узла, сужение SAN общего серта и инвариант удаления вместе с ключами ноды как единственный источник канонических параметров.
- **Файлы:** Modify `arch/etcdnode/00-etcd-contract.md` (§1 таблица ключей, строки 22–42; подраздел «Параметры выпуска сертов API», строки 56–91; §2 «Инварианты записи», строки 93–159; список ссылок на процессы в шапке, строки 3–15).
- **Ссылки на канон:** `arch/etcdnode/04-placement.md` §2.1 (имя `<name>`), `arch/etcdnode/processes/a-membership.md` A4/A5/A6, `arch/etcdnode/processes/f-api-tls.md` §2–§3, `arch/etcdnode/09-api-sections.md` §5.
- **Шаги:**
  - [ ] В шапке (после строки 15) добавить ссылку на новый процесс `[processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md)`.
  - [ ] В таблицу §1 добавить строку `/workers/api_tls/servers/etcdnode/<name>`: формат `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<int>,"updated_by":"etcdnode"}`; писатель — только лидер EtcdNode под `/etcd/leader`; читатели — сам агент этого узла при старте (полный материал), API-обработчик `admin-panel` — только метаданные и redacted-значение в `POST /api/admin-panel/keys`, `GET /api/workers` — метаданные целевого серта без закрытого ключа; ссылка на [04-placement.md](04-placement.md) §2.1 и [processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md).
  - [ ] В «Параметры выпуска сертов API» (§1, строки 80–85) заменить SAN общего серта: ядро `etcdnode`, `etcd-seed`, `localhost`, `host.docker.internal`, `IP:127.0.0.1` плюс DNS-имена **внешних/стендовых** членов из member list; явно исключить автоматическое включение DNS-имён managed-членов и ожидаемого `<name>` нового managed-узла; добавить параграф параметров серта узла: CN `<name>`, EKU `serverAuth`, 3650 дней, подпись `client_ca_key_pem` ключа `/workers/api_tls/etcdnode`, SAN `<name>`, `localhost`, `host.docker.internal`, IP `127.0.0.1`, `client_ca_pem`/`client_ca_key_pem` не копируются, `updated_by:"etcdnode"`.
  - [ ] В §2 добавить инвариант: ключ `/workers/api_tls/servers/etcdnode/<name>` удаляется в тех же точках, что `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` (A4 при `keepTombstone:false`, A6, `CleanupOrphanKeysAsync`); при tombstone `REMOVING` (`keepTombstone:true`) серт не удаляется; валидный серт не переписывается.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git diff --check && grep -n 'servers/etcdnode/<name>' arch/etcdnode/00-etcd-contract.md && grep -n 'внешних/стендовых' arch/etcdnode/00-etcd-contract.md` → `EXIT=0`, обе строки найдены, diff только в `arch/etcdnode/00-etcd-contract.md`.
- **Провал и откат:** любая ссылка на включение managed-имён или ожидаемого `<name>` в SAN общего серта либо удаление серта при `keepTombstone:true` — провал; откат `git checkout -- arch/etcdnode/00-etcd-contract.md`.
- **Риски:** подмена канонического SAN-набора при перевыпуске приведёт к расхождению отпечатков seed/внешних узлов; обнаружение — сверка текста §1 со спекой §2.2 и тестами 17, 24.

### Фронт A1: остальная часть канона (параллельно, без пересечений по файлам)

#### Задача 2: `l-etcdnode-server-cert.md` + `enums.md` (субагент `s1-2-l-etcdnode-server-cert`)

- **Порядок:** параллельно с задачами 3–7 после задачи 1; единственный владелец обоих файлов.
- **Цель:** завести отдельный файл процесса L со всеми состояниями и переходами по §3.2 спеки и полную таблицу 7 значений в `enums.md`; уточнить область таблицы K (§13).
- **Файлы:** Create `arch/etcdnode/processes/l-etcdnode-server-cert.md`; Modify `arch/etcdnode/processes/enums.md` (шапка, строки 3–8; §13, строки 163–175; новый §14 в конце).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1–§2, `arch/etcdnode/processes/f-api-tls.md` §2–§3, `arch/etcdnode/processes/a-membership.md` A4–A6, `arch/etcdnode/processes/enums.md` §13, `arch/etcdnode/processes/k-worker-server-cert.md` §1–§2.
- **Шаги:**
  - [ ] Создать `arch/etcdnode/processes/l-etcdnode-server-cert.md` (уровень 4, соседи — `f-api-tls.md`, `k-worker-server-cert.md`, `enums.md`; родители — `../00-etcd-contract.md`, `../07-api.md`, `../01-agent.md`) с разделами: «Исполнитель, вход, выход» (только лидер `/etcd/leader`, `ReconcileLoop`, тик `scanIntervalSec`, вход `/etcd/nodes/used/<name>`, `/workers/api_tls/etcdnode`, member list, `/etcd/api/<id>`, `/workers/api_tls/servers/etcdnode/<name>`, выход — только ветка `/workers/api_tls/servers/etcdnode/**` и логи, потеря лидерства прерывает действие cancellation-гвардом, повтор по факту ключей без локального кэша); «Все состояния и переходы» (полная таблица 7 строк из спеки §3.2 без сокращений с колонками Состояние / Условие / Действие / Переход); «Выпуск до контейнера, старт агента, fail-fast» (§3.3 спеки); «Идемпотентность» (§3.4 спеки); «Граница этапа 1» (реализуются `ABSENT`, `ISSUE_FAILED`, `VALID`, `REISSUE_PENDING` и удаление `DELETED` в точках A4/A6/`CleanupOrphanKeysAsync`; `APPLIED`, `CERT_MISMATCH` и переходы ротации добавляются этапом 2).
  - [ ] В `enums.md` шапку добавить ссылку `[L](l-etcdnode-server-cert.md)`; в §13 указать область ACTION таблицы K — типы с сертом на тип (сейчас `s3worker`), для `etcdnode` серт на тип не создаётся (`POST`/`GET .../workers/etcdnode/server-cert` → 404).
  - [ ] В `enums.md` добавить §14 «Состояния серта узла `etcdnode` (`/workers/api_tls/servers/etcdnode/<name>`)» с полной таблицей всех 7 значений (`ABSENT`, `ISSUE_FAILED`, `VALID`, `REISSUE_PENDING`, `APPLIED`, `CERT_MISMATCH`, `DELETED`) и подробным описанием условия каждого значения по §3.2 спеки; ссылка на переходы — `[L](l-etcdnode-server-cert.md)`.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git diff --check && grep -c '^| `' arch/etcdnode/processes/l-etcdnode-server-cert.md && grep -c '^| `' arch/etcdnode/processes/enums.md` → `EXIT=0`, в новом файле не менее 7 строк таблицы состояний, в `enums.md` §14 содержит ровно 7 строк состояний (проверка чтением с `read`).
- **Провал и откат:** менее 7 состояний или описание перехода без условия/действия — провал; откат `git checkout -- arch/etcdnode/processes/enums.md && rm arch/etcdnode/processes/l-etcdnode-server-cert.md`.
- **Риски:** расхождение текста §14 и таблицы в L при параллельном исполнении — устраняется единым владельцем обоих файлов; обнаружение — сверка имён 7 состояний в обоих файлах.

#### Задача 3: `f-api-tls.md` (субагент `s1-3-f-api-tls`)

- **Порядок:** параллельно с 2, 4, 5, 6, 7 после задачи 1.
- **Цель:** привести процесс F к сужённому SAN общего серта и убрать перевыпуск общего серта ради managed-узла.
- **Файлы:** Modify `arch/etcdnode/processes/f-api-tls.md` (§2 строки 32–50, §3 строки 52–63, §5 строки 98–108, §6 строки 118–134, шапка).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1–§2, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `arch/etcdnode/processes/a-membership.md` A5.
- **Шаги:**
  - [ ] В шапке добавить ссылку на `[l-etcdnode-server-cert.md](l-etcdnode-server-cert.md)`.
  - [ ] В §2 строку «SAN не покрывает канонический набор» оставить со ссылкой на `../00-etcd-contract.md` §1 (канонический набор внешних/стендовых имён); убрать любую формулировку о покрытии managed-имён.
  - [ ] В §3 убрать пункт «Ожидаемое `<name>` нового члена добавляется к SAN ... (`EnsureServerCertCoversAsync` в A5)»; заменить на ссылку: серт конкретного managed-узла выпускает процесс [L](l-etcdnode-server-cert.md) в точке A5 до создания контейнера; общий серт при этом не перевыпускается.
  - [ ] В §5 уточнить: отсутствие `client_ca_key_pem` блокирует выпуск общего/клиентских сертов и серта managed-узла (процесс L, `ISSUE_FAILED`); создание контейнера managed-узла при этом не начинается (в отличие от контейнеров сервисов).
  - [ ] В §6 уточнить: сообщение «требуется перезапуск узлов» после перевыпуска общего серта относится только к seed/внешним узлам; managed-узлы не перевыпускают общий серт.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git diff --check && ! grep -nE 'EnsureServerCertCoversAsync|ожидаемое `<name>`' arch/etcdnode/processes/f-api-tls.md && test "$(git diff --name-only)" = "arch/etcdnode/processes/f-api-tls.md"` → `EXIT=0`, совпадений нет (старая механика удалена), diff только в `arch/etcdnode/processes/f-api-tls.md`.
- **Провал и откат:** сохранение `EnsureServerCertCoversAsync` или добавления `<name>` в SAN общего серта — провал; откат `git checkout -- arch/etcdnode/processes/f-api-tls.md`.
- **Риски:** неверная область сообщения «требуется перезапуск узлов» введёт в заблуждение при перевыпуске; обнаружение — сверка §6 со спекой §2.2.

#### Задача 4: `a-membership.md` (субагент `s1-4-a-membership`)

- **Порядок:** параллельно с 2, 3, 5, 6, 7 после задачи 1.
- **Цель:** зафиксировать выпуск серта узла в A5 до создания контейнера и удаление в точках A4/A6/`CleanupOrphanKeysAsync` при сохранении серта на tombstone `REMOVING`.
- **Файлы:** Modify `arch/etcdnode/processes/a-membership.md` (A4 строки 77–82, A5 строки 83–120, A6 строки 121–130; шапка).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1–§2, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `arch/etcdnode/processes/f-api-tls.md` §3.
- **Шаги:**
  - [ ] В A4 (`keepTombstone:false`) добавить к удаляемым ключам `/workers/api_tls/servers/etcdnode/<name>` («вместе с ключами ноды»).
  - [ ] В A5 (`a-membership.md:95–96`) после однократной NotExists-записи листов и до создания контейнера заменить фактический текст «перевыпуск серверного серта API с покрытием ожидаемого `<name>` ДО создания контейнера ([f-api-tls.md](f-api-tls.md) §3)» на «выпуск ключа `/workers/api_tls/servers/etcdnode/<expected name>` процессом [L](l-etcdnode-server-cert.md); при `ISSUE_FAILED` создание контейнера не начинается, повтор на следующем тике; после успешной записи агент managed-узла при старте читает этот ключ из локального etcd по [L](l-etcdnode-server-cert.md) и [01-agent.md](01-agent.md) §4 с fail-fast без фоллбэка на общий серт, без передачи материала серта в env».
  - [ ] В примечаниях A5 об откате (`a-membership.md:99–100, 110–113`, «tombstone REMOVING … ключи НЕ удалять»; флаг `keepTombstone:true` определён в A2:42, A3:61, A6:127) явно указать: серт узла при tombstone НЕ удаляется (старый узел ещё работает до завершения полной замены).
  - [ ] В A6 (`CleanupOrphanKeysAsync`) добавить removal `/workers/api_tls/servers/etcdnode/<name>` (имя из `used` по `<n>`) для `<n>` без члена в member list и без активных/запущенных docker-объектов.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git diff --check && grep -n 'servers/etcdnode/<expected name>\|servers/etcdnode/<name>' arch/etcdnode/processes/a-membership.md` → `EXIT=0`, обе строки присутствуют в A5 и A4/A6.
- **Провал и откат:** удаление серта при `keepTombstone:true` или создание контейнера до успешной записи ключа — провал; откат `git checkout -- arch/etcdnode/processes/a-membership.md`.
- **Риски:** гонка «контейнер стартовал раньше ключа» приведёт к fail-fast агента и полной замене; обнаружение — порядок шагов A5 чтением и тест 25.

#### Задача 5: `b-node-supervisor.md` (субагент `s1-5-b-node-supervisor`)

- **Порядок:** параллельно с 2, 3, 4, 6, 7 после задачи 1.
- **Цель:** согласовать надзор B3 с удалением серта в A6: активные/запущенные docker-объекты защищают и ключи ноды, и серт узла; B наблюдает и передаёт факты, серт не удаляет.
- **Файлы:** Modify `arch/etcdnode/processes/b-node-supervisor.md` (B3 строки 49–64).
- **Ссылки на канон:** `arch/etcdnode/processes/a-membership.md` A6, `arch/etcdnode/00-etcd-contract.md` §1–§2.
- **Шаги:**
  - [ ] В B3 после предложения о согласованности с `CleanupOrphanKeysAsync` добавить: при отсутствии активных/запущенных docker-объектов и отсутствии члена в member list A6 удаляет вместе с `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` также `/workers/api_tls/servers/etcdnode/<name>`; активные объекты защищают серт наравне с ключами ноды; B серт не удаляет.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git diff --check && grep -n 'servers/etcdnode/<name>' arch/etcdnode/processes/b-node-supervisor.md` → `EXIT=0`, строка найдена в B3.
- **Провал и откат:** добавление удаления серта в B1/B3 (помимо ссылки на A6) — провал (дублирование ответственности); откат `git checkout -- arch/etcdnode/processes/b-node-supervisor.md`.
- **Риски:** рассинхрон защиты ключей и серта при сносе сирот — обнаружение — сверка с A6 и тестом 25.

#### Задача 6: `07-api.md` (субагент `s1-6-07-api`)

- **Порядок:** параллельно с 2, 3, 4, 5, 7 после задачи 1.
- **Цель:** зафиксировать 404 для процесса K по `etcdnode` и выбор серта агентом по роли/имени с fail-fast.
- **Файлы:** Modify `arch/etcdnode/07-api.md` (§2 таблица эндпоинтов строки 41–63; «Декларация состава» строки 104–108; «Тела операций» для `POST /api/admin-panel/workers/{type}/server-cert` строки 188–200; §3 строки 229–249; шапка).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `arch/etcdnode/processes/enums.md` §9, §13, §14.
- **Шаги:**
  - [ ] В §2 у строк `POST`/`GET /api/admin-panel/workers/{type}/server-cert` добавить: для `type=etcdnode` — 404 (серт на тип не выпускается, выдача только автоматическая процессом L); для `s3worker` — без изменений.
  - [ ] В §2 «Декларация состава» убрать перевыпуск общего серта с покрытием ожидаемого `<name>`; заменить ссылкой на A5 / процесс L (выпуск `/workers/api_tls/servers/etcdnode/<name>` до создания контейнера).
  - [ ] В §2 «Тела операций» для `POST`/`GET .../server-cert` указать 404 для `etcdnode`: серт на тип для `etcdnode` не выпускается, маршрут/обработчик для этого типа не регистрируется (404 от маршрутизации, без проверки `/etcd/leader`); `GET /api/admin-panel/workers/etcdnode` и `PUT /api/admin-panel/workers/etcdnode/count` сохраняются.
  - [ ] В §3 «Серверный серт API» заменить «каждый агент читает ключ `/workers/api_tls/etcdnode` при старте» на выбор по роли: `managed` → `/workers/api_tls/servers/etcdnode/<ETCDNODE_NODE_NAME>` из локального etcd; `seed`/`external` → `/workers/api_tls/etcdnode` как сейчас; при отсутствии/невалидности ключа managed-узла — fail-fast старта агента без фоллбэка на общий серт (API `:8080` не поднимается, узел подлежит полной замене); отпечаток поднимаемого на Kestrel серта публикуется в `/etcd/api/<id>` → discovery как сейчас. Общий `client_ca_pem` остаётся источником доверия клиентов для всех ролей.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git diff --check && grep -n 'ETCDNODE_NODE_NAME\|404 для\|fail-fast' arch/etcdnode/07-api.md` → `EXIT=0`, все три соответствия найдены.
- **Провал и откат:** сохранение фоллбэка managed на общий серт или 200/503 на `.../workers/etcdnode/server-cert` — провал; откат `git checkout -- arch/etcdnode/07-api.md`.
- **Риски:** неоднозначность кода 404 против 503 для K при отсутствии лидера — зафиксировано явно (404 до проверки лидерства); обнаружение — тест 22.

#### Задача 7: `09-api-sections.md` (субагент `s1-7-09-api-sections`)

- **Порядок:** параллельно с 2, 3, 4, 5, 6 после задачи 1.
- **Цель:** добавить redaction `key_pem` для `/workers/api_tls/servers/etcdnode/<name>` в таблицу §5.
- **Файлы:** Modify `arch/etcdnode/09-api-sections.md` (§5 таблица строки 78–84, пояснение строки 86–103).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1, `arch/etcdnode/07-api.md` §2 «Тела операций», `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2).
- **Шаги:**
  - [ ] В таблицу §5 добавить строку `/workers/api_tls/servers/etcdnode/<name>` → `key_pem` (остальные поля `cert_pem`, `updated_unix`, `updated_by` сохраняются).
  - [ ] В пояснение после таблицы включить новый префикс в предложение «Это правило распространяется на оба префикса `/workers/api_tls/servers/<type>`, `/workers/api_tls/servers/etcdnode/<name>` и `/settings/s3worker/etcd-backup/**`»: не-JSON-объект по этому префиксу отдаётся элементом `{"key","error"}` без `value_b64`, `mod_revision`, `version`.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git diff --check && grep -n 'servers/etcdnode/<name>' arch/etcdnode/09-api-sections.md` → `EXIT=0`, строка найдена в таблице §5 и в пояснении.
- **Провал и откат:** отсутствие строки в таблице или нераспространение правила `{"key","error"}` на новый префикс — провал; откат `git checkout -- arch/etcdnode/09-api-sections.md`.
- **Риски:** утечка `key_pem` через `POST /api/admin-panel/keys` — обнаружение — тесты 20, 23.

#### Задача 26: `01-agent.md` (субагент `s1-26-01-agent`)

- **Порядок:** параллельно с задачами 2–7 во фронте A1, до фронта B0; канон до кода; единственный владелец `arch/etcdnode/01-agent.md`.
- **Цель:** привести порядок старта managed-агента в `arch/etcdnode/01-agent.md` §4 в соответствие со спекой §3.3 (чтение серта узла из локального etcd и fail-fast без фоллбэка на общий/env-серт), чтобы код задач 10, 13, 16 не противоречил канону.
- **Файлы:** Modify `arch/etcdnode/01-agent.md` (§4, строки 213–228, особенно строки 215–224).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1 (новая строка задачи 1), `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `arch/etcdnode/07-api.md` §3 (задача 6), внешняя спеку `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs/docs/superpowers/2026-12-26-per-node-etcdnode-certs/spec.md` §3.3.
- **Шаги:**
  - [ ] В §4 (строки 215–224) заменить «для managed/external — API на env-серте → проба auth → пароль от лидера … стартовое чтение `/settings/**` и серта API до promote идёт по env-фоллбеку» на раздельные правила: `managed` — чтение `/workers/api_tls/servers/etcdnode/<ETCDNODE_NODE_NAME>` из локального etcd до поднятия Kestrel, при отсутствии/невалидности ключа fail-fast старта без фоллбэка на общий серт `/workers/api_tls/etcdnode` и без env-фоллбэка, `:8080` не поднимается, узел подлежит штатной полной замене; `client_ca_pem` берётся из `/workers/api_tls/etcdnode` (или env-фоллбек для CA доверия); стартовое чтение `/settings/**` до promote по-прежнему идёт по env-фоллбеку; `external` (и seed) — API на env-серте и env-фоллбек без изменений.
  - [ ] Сохранить остальные правила §4 (порядок старта, `/healthz`/`/api/etcd/password`, `AUTH_PROBE`, открытие гейта циклов после promote, fail-fast при ошибке шага) без изменений; не дублировать параметры ключа и SAN — ссылка на `00-etcd-contract.md` §1 и процесс L.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git diff --check && grep -nE 'servers/etcdnode/<ETCDNODE_NODE_NAME>|fail-fast' arch/etcdnode/01-agent.md && test "$(git diff --name-only)" = "arch/etcdnode/01-agent.md"` → `EXIT=0`, строки с ключом узла и fail-fast найдены, diff только в `arch/etcdnode/01-agent.md`.
- **Провал и откат:** сохранение env-фоллбэка серта API для managed или фоллбэка на общий серт — провал; откат `git checkout -- arch/etcdnode/01-agent.md`.
- **Риски:** несоответствие порядка старта managed-агента в коде (задачи 13, 16) и канону — устраняется этой задачей до кода; обнаружение — сверка §4 со спекой §3.3 и тест 25.

### Фронт B0: базовые типы и независимые модули (параллельно, после фронта A)

#### Задача 8: `EtcdDomainKeys.cs` (субагент `s1-8-etcd-domain-keys`)

- **Порядок:** параллельно с задачами 9, 10, 11; до задач 12, 13, 14.
- **Цель:** добавить единые константы и построитель ключа серта узла в `EtcdDomainKeys` (единственное место имён ключей).
- **Файлы:** Modify `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs` (после `UsedNamesPrefix`, строка 25).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1 (новая строка задачи 1), `arch/etcdnode/04-placement.md` §2.1.
- **Шаги:**
  - [ ] Добавить `public const string ServerCertsPrefix = "/workers/api_tls/servers/";`, `public const string EtcdNodeServerCertsPrefix = ServerCertsPrefix + "etcdnode/";`, `public static string NodeServerCertKey(string name) => $"{EtcdNodeServerCertsPrefix}{name}";` с комментарием на русском со ссылкой на `00-etcd-contract.md` §1.
  - [ ] Контракт для задач 12, 13, 14: `EtcdDomainKeys.NodeServerCertKey(nodeName)` возвращает `/workers/api_tls/servers/etcdnode/<nodeName>`.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false && git diff --check` → `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`.
- **Провал и откат:** несовпадение префикса со спекой §2.1 или ошибка сборки — провал; откат `git checkout -- src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs`.
- **Риски:** расхождение строкового ключа между лидером, агентом и redaction — обнаружение — `grep -n 'NodeServerCertKey' src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs` и тесты 17, 19, 20.

#### Задача 9: `ApiTlsCertificateFactory.cs` (субагент `s1-9-apitls-cert-factory`)

- **Порядок:** параллельно с задачами 8, 10, 11; до задачи 12.
- **Цель:** добавить выпуск серверного серта с произвольным CN `<name>` для серта узла, сохранив существующий выпуск общего серта.
- **Файлы:** Modify `src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs` (`IssueServer`, строки 14–23).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1 (параметры выпуска серта узла), `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2); запрет P/Invoke.
- **Шаги:**
  - [ ] Добавить перегрузку `public static (string CertPem, string KeyPem) IssueServer(ApiTlsCaMaterial ca, string commonName, IReadOnlyCollection<string> dnsNames, IReadOnlyCollection<System.Net.IPAddress> ipAddresses, DateTimeOffset now)`, делегирующую в `CreateRequest(commonName, "1.3.6.1.5.5.7.3.1", dnsNames, ipAddresses)` и `Issue(...)`.
  - [ ] Существующий `IssueServer(ca, dnsNames, ipAddresses, now)` оставить как вызов новой перегрузки с `commonName: "etcdnode"` (общий серт).
  - [ ] Параметры выпуска не меняются: RSA 2048, SHA256, EKU `serverAuth` (`1.3.6.1.5.5.7.3.1`), 3650 дней с ограничением `issuer.NotAfter` (строка 67), подпись `client_ca_key_pem`, SAN из `dnsNames` + `ipAddresses` без дублей.
  - [ ] Контракт для задачи 12: вызов `ApiTlsCertificateFactory.IssueServer(caMaterial, nodeName, [nodeName, "localhost", "host.docker.internal"], [IPAddress.Parse("127.0.0.1")], now)` даёт серт с CN `<name>` и SAN по §2.1 спеки.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~ApiTlsProcessTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (сборка G1 выполнена после фронта B2).
- **Провал и откат:** серт узла с CN `etcdnode` вместо `<name>` или изменение EKU/срока — провал; откат `git checkout -- src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs`.
- **Риски:** клиентская проверка не сверяет имя (mTLS по CA), поэтому неверный CN не ломает handshake, но ломает контракт §2.1; обнаружение — тест 17 (проверка `cert.Subject` == `CN=<name>`).

#### Задача 10: `TlsEndpoints.cs` (субагент `s1-10-tls-endpoints`)

- **Порядок:** параллельно с задачами 8, 9, 11; до задачи 16.
- **Цель:** сделать `ConfigureMtls` роль-зависимым: для `managed` — fail-fast без фоллбэка на env/общий серт, для `seed`/`external` — прежнее поведение.
- **Файлы:** Modify `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs` (`ConfigureMtls`, строки 11–81).
- **Ссылки на канон:** `arch/etcdnode/07-api.md` §3 (выбор серта по роли, fail-fast), `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `src/DataCluster.EtcdNode.App/Options.cs:14` (`EtcdNodeRole`), `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs:14–17` (`ManagedCertStatus`, `ManagedCertRead`).
- **Шаги:**
  - [ ] Добавить в сигнатуру `ConfigureMtls` необязательный параметр `EtcdNodeRole role = EtcdNodeRole.Seed` (существующие вызовы в тестах остаются совместимыми).
  - [ ] В `switch (managedCert?.Status)` добавить ветку до `case ManagedCertStatus.Found`: если `role == EtcdNodeRole.Managed` и статус не `Found` (`Missing`, `Broken`, `Unreachable` и `null`), бросить `ApplicationException` с текстом «EtcdNode:Api:Tls: managed node server certificate is <status> (<error>) — fail-fast without fallback to the shared certificate» и указанием ключа из `managedCert?.Key` (если известен).
  - [ ] Для `role == EtcdNodeRole.Managed` и `Found`: `serverCert = TlsMaterial.LoadPemPair(managedCert.CertPem!, managedCert.KeyPem!)`, `source = "etcd:" + (managedCert.Key ?? "/workers/api_tls/servers/etcdnode/<name>")`; клиентский CA — `managedCert.ClientCaPem` (публичный CA общего ключа), при отсутствии — `tls.ClientCaPem ?? TlsMaterial.ReadPemFile(tls.ClientCaPath)`, при отсутствии и его — fail-fast как сейчас (строка 54–56).
  - [ ] Для `role` отличного от `Managed`: оставить текущую логику (`Found` → `etcd:/workers/api_tls/etcdnode`, `Broken` → исключение, `Missing`/`Unreachable`/`null` → env-фоллбек с warning).
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false && git diff --check` → `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`.
- **Провал и откат:** managed-роль хотя бы раз доходит до `LoadServerCertificate(tls)` (env-фоллбек) или до общего ключа — провал; откат `git checkout -- src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs`.
- **Риски:** существующие юнит-тесты `ConfigureMtls` без `role` по умолчанию `Seed` — поведение сохранено; обнаружение регрессии — тест 19 и полная юнит-серия EtcdNode (Гейт G2).

#### Задача 11: `SnapshotRefresher.cs` (субагент `s1-11-snapshot-refresher`)

- **Порядок:** параллельно с задачами 8, 9, 10; после фронта A.
- **Цель:** положить метаданные целевых сертов managed-узлов из `/workers/api_tls/servers/etcdnode/<name>` в снапшот панели, не меняя контракт `GET /api/workers` (этап 3).
- **Файлы:** Modify `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` (`RefreshOnceAsync`, строки 126–208).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1 (читатели нового ключа), `arch/adminpanel/02-etcd-contract.md` §5; `src/DataCluster.AdminPanel.Etcd/Api/PanelKeyPrefixes.cs:6–15` (префикс `/workers/api_tls/` уже читается), `src/DataCluster.AdminPanel.Etcd/Parsing/WorkerCertParser.cs:22`, `src/DataCluster.AdminPanel.Core/WorkerApiCert.cs`.
- **Шаги:**
  - [ ] В `RefreshOnceAsync` после `var serverCertItems = Prefix(items, "/workers/api_tls/etcdnode");` (строка 130) добавить `var nodeServerCertItems = Prefix(items, "/workers/api_tls/servers/etcdnode/");` и включить `("/workers/api_tls/servers/etcdnode/", nodeServerCertItems)` в массив `reads` (строки 133–141), чтобы `TickUnchanged` реагировал на появление/изменение/удаление сертов узлов.
  - [ ] После блока `serverCertParsed` (строки 165–174) для каждого `kv` из `nodeServerCertItems` вызвать `WorkerCertParser.Parse(kv.Key, kv)`; при `Cert is { } cert` добавить `new WorkerCertEntry(kv.Key["/workers/api_tls/servers/etcdnode/".Length..], cert, parsed.RawData)` в `certs`; при `Error is { } error` добавить в `certErrors`.
  - [ ] Сохранить существующую запись `new("etcdnode", serverCertValue, serverCertParsed.RawData)` для общего серта и не изменять `WorkersMapper` / `CertificateCheckService`.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~SnapshotRefresherTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (сборка G1 выполнена после фронта B2).
- **Провал и откат:** серты узлов не попадают в `EtcdSnapshot.WorkerCerts` либо `TickUnchanged` игнорирует их изменение — провал; откат `git checkout -- src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs`.
- **Риски:** совпадение имени `<name>` managed-узла с именем сервиса `api-client` в `WorkerCerts` — имена managed-узлов имеют формат `etcd-node-<i>-<n>` (`arch/etcdnode/04-placement.md` §2.1) и не пересекаются с именами сервисов; обнаружение — тест 21.

### Фронт B1: процессы, ридер и redaction (параллельно, после B0)

#### Задача 12: `ApiTlsProcess.cs` (субагент `s1-12-apitls-process`)

- **Порядок:** после задач 8, 9; параллельно с задачами 13, 14.
- **Цель:** реализовать процесс L (`ABSENT`, `ISSUE_FAILED`, `VALID`, `REISSUE_PENDING`, удаление через A6) и сузить SAN общего серта до внешних/стендовых имён.
- **Файлы:** Modify `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` (весь файл, 337 строк; опорные точки: `EnsureServerCertCoversAsync` строки 74–116, `ReissueServerAsync` 157–184, `ValidateServerAsync` 186–206, `CanonicalDns` 305–316).
- **Ссылки на канон:** `arch/etcdnode/processes/f-api-tls.md` §2–§3, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `arch/etcdnode/00-etcd-contract.md` §1–§2, `arch/etcdnode/processes/enums.md` §14.
- **Шаги:**
  - [ ] **Собираемость (N3, N18):** НЕ удалять `EnsureServerCertCoversAsync` (строки 74–116) в этой задаче — оставить его без изменений как временную совместимую обёртку: вызов в `MembershipProcess.cs:212` удаляется только задачей 15 (фронт B2), а последний вызов в `ApiTlsProcessTests.cs:287` и сам метод удаляются одним шагом в задаче 17; до этого момента solution остаётся собираемым. Сигнатуры `ReissueServerAsync` и `ValidateServerAsync` СОХРАНИТЬ с `params string[] extraDns` до задачи 17 (обёртка на `ApiTlsProcess.cs:106, 114` передаёт `[nodeName]` без правки); новый `CanonicalDns` (следующий шаг) не принимает `extraDns` и не включает managed-имена в SAN общего серта, поэтому передаваемый `[nodeName]` игнорируется при расчёте SAN. После удаления обёртки в задаче 17 убрать `extraDns` из `ReissueServerAsync`/`ValidateServerAsync` и обновить вызовы `ProcessServerAsync` и `IssueNodeServerCertAsync`.
  - [ ] `CanonicalDns` (строки 305–316): ядро `etcdnode`, `etcd-seed`, `localhost`, `host.docker.internal` + DNS-имена членов member list, **исключая** имена из `/etcd/nodes/used/` (managed). Для получения `used` добавить чтение `EtcdDomainKeys.UsedNamesPrefix` через `gateway.RangeAsync` с failover по `endpoints` и разбор `EtcdNodesParser.ParseUsed`; при отказе чтения `used` вернуть `Result.Failed` без перевыпуска. `extra` не принимается.
  - [ ] Добавить `public async Task<Result<ApiTlsClientMaterial>> IssueNodeServerCertAsync(string nodeName, CancellationToken ct)` (реиспользует `ApiTlsClientMaterial` / `ApiTlsJson.ParseClient` / `SerializeClient` — формат JSON §2.1 совпадает, CA-поля не пишутся):
    - прочитать CA из `/workers/api_tls/etcdnode` через `ReadServerMaterialAsync`, проверить `ClientCaPem`/`ClientCaKeyPem` и создать `X509Certificate2.CreateFromPem`; при отсутствии/битом CA — лог «выпуск серта узла невозможен» без значений секретов, `Result.Failed` (`ISSUE_FAILED`), существующий ключ узла не меняется;
    - прочитать ключ `EtcdDomainKeys.NodeServerCertKey(nodeName)` через `ReadAsync` (битый JSON → `null` = ABSENT/REISSUE_PENDING), распарсить PEM;
    - проверить `VALID`: PEM парсится, `cert.NotAfter > now`, `ApiTlsValidator.IsServer(cert, ca, [nodeName, "localhost", "host.docker.internal"], [IPAddress.Parse("127.0.0.1")], now)` и `cert.Subject` содержит `CN=<nodeName>` (точное сравнение через `X500DistinguishedName` или разбор `Subject`); при валидности вернуть существующий `ApiTlsClientMaterial` без записи (идемпотентность);
    - при `ABSENT`/`REISSUE_PENDING` выпустить через `ApiTlsCertificateFactory.IssueServer(new ApiTlsCaMaterial(caPem, caKeyPem), nodeName, dns, ip, now)`, записать `ApiTlsJson.SerializeClient(new ApiTlsClientMaterial(certPem, keyPem, now.ToUnixTimeSeconds(), "etcdnode"))` с `updated_unix` = текущее время (`now` из `TimeProvider`), `updated_by:"etcdnode"`; при ошибке выпуска/записи — лог «выпуск серта узла невозможен» с причиной без секретов, `Result.Failed` (`ISSUE_FAILED`), существующее значение не меняется;
    - `ct.ThrowIfCancellationRequested()` после каждого etcd-вызова (cancellation-гвард потери лидерства).
  - [ ] В `ReissueServerAsync` лог «API server certificate reissued — node restart required» оставить для семантики seed/внешних узлов (общий серт больше не выпускается ради managed-узла).
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false` → `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)` (все вызовы `EnsureServerCertCoversAsync` по-прежнему компилируются); критерий поведения — тест 17.
- **Провал и откат:** общий серт перевыпускается при добавлении managed-узла, валидный ключ узла переписывается, `client_ca_key_pem` попадает в ключ узла — провал; откат `git checkout -- src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs`.
- **Риски:** `ApiTlsValidator.IsServer` не проверяет CN — без отдельной проверки `CN=<name>` серт одного managed-узла может быть Valid для другого; обнаружение — тест 17 (негативный сценарий с чужим CN).

#### Задача 13: `WorkerApiCertReader.cs` (субагент `s1-13-worker-api-cert-reader`)

- **Порядок:** после задачи 8; параллельно с 12, 14; до задачи 16.
- **Цель:** добавить чтение серта managed-узла по имени с полной валидацией до поднятия Kestrel.
- **Файлы:** Modify `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs` (весь файл, 112 строк; `ManagedCertRead` строка 17, `ReadCoreAsync` строки 46–77).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1, `arch/etcdnode/07-api.md` §3, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs:11`, `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs` (задача 8).
- **Шаги:**
  - [ ] Расширить `ManagedCertRead` необязательным полем `string? Key = null` в конце record (существующие конструкторы в тестах остаются совместимыми).
  - [ ] Добавить `public static async Task<ManagedCertRead> ReadNodeServerCertAsync(string[] endpoints, string nodeName, CancellationToken ct)`:
    - прочитать ключ `EtcdDomainKeys.NodeServerCertKey(nodeName)` failover по `endpoints` через `EtcdGateway.GetAsync`; при всех отказах → `ManagedCertStatus.Unreachable` с причиной;
    - при отсутствии значения → `ManagedCertStatus.Missing` (ключ `NodeServerCertKey(nodeName)`);
    - распарсить JSON ровно `{cert_pem, key_pem, updated_unix, updated_by}` (без CA-полей; кидать `ApplicationException` при не-объекте/отсутствии обязательных строковых полей — `Broken`);
    - прочитать публичный `client_ca_pem` из `/workers/api_tls/etcdnode` (`EtcdDomainKeys.CertKey`) failover по `endpoints`; при отсутствии/битом CA → `ManagedCertStatus.Broken` с причиной (без значений секретов);
    - проверить `X509Certificate2.CreateFromPem(certPem, keyPem)`, `ApiTlsValidator.IsServer(cert, ca, [nodeName, "localhost", "host.docker.internal"], [IPAddress.Parse("127.0.0.1")], DateTimeOffset.UtcNow)` и точное совпадение `CN=<nodeName>`; при непрохождении → `ManagedCertStatus.Broken`;
    - при успехе → `new(ManagedCertStatus.Found, certPem, keyPem, null, clientCaPem, null, EtcdDomainKeys.NodeServerCertKey(nodeName))`.
  - [ ] Существующий `ReadAsync` для `/workers/api_tls/etcdnode` не менять (seed/external).
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false && git diff --check` → `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`; критерий поведения — тест 19.
- **Провал и откат:** чтение общего ключа для managed-узла, приём серта с чужим CN/SAN, возврат `Found` при отсутствии `client_ca_pem` — провал; откат `git checkout -- src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs`.
- **Риски:** на старте managed-узла локальный etcd может быть learner (KV-RPC 503) и/или с включённым auth (401) → `Unreachable` и fail-fast без Kestrel, что блокирует доставку пароля до promote; последствие — старт managed-узла не сойдётся в интеграционном контуре; способ обнаружения — тест 25 и логи агента (телеметрия до удаления контейнеров).

#### Задача 14: `AdminPanelKeysHandler.cs` (субагент `s1-14-adminpanel-keys-handler`)

- **Порядок:** после задачи 8; параллельно с 12, 13.
- **Цель:** привести redaction `POST /api/admin-panel/keys` к канону §5 для `/workers/api_tls/servers/etcdnode/<name>` и `/workers/api_tls/servers/<type>`.
- **Файлы:** Modify `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` (`TryRedact`, строки 106–150).
- **Ссылки на канон:** `arch/etcdnode/09-api-sections.md` §5 (строка задачи 7), `arch/etcdnode/07-api.md` §2 «Тела операций».
- **Шаги:**
  - [ ] В `switch` метода `TryRedact` (строки 109–116) добавить перед `_ => null` ветку: `var k when k.StartsWith(EtcdDomainKeys.EtcdNodeServerCertsPrefix, StringComparison.Ordinal) || k.StartsWith(EtcdDomainKeys.ServerCertsPrefix, StringComparison.Ordinal) => new[] { "key_pem" },`.
  - [ ] Обновить комментарий метода: маскируется `key_pem` для `/workers/api_tls/servers/<type>` и `/workers/api_tls/servers/etcdnode/<name>`; не-JSON-объект по этим префиксам → `{"key","error"}` без `value_b64`, `mod_revision`, `version` (существующая логика строк 124–149 уже это обеспечивает).
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false && git diff --check` → `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`; критерий поведения — тесты 20, 23.
- **Провал и откат:** `key_pem` нового ключа или ключа `/workers/api_tls/servers/<type>` отдаётся в `value_b64`, либо битый JSON по новому префиксу отдаётся как raw base64 — провал; откат `git checkout -- src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs`.
- **Риски:** утечка закрытого ключа managed-узла через панель — обнаружение — тесты 20, 23 (ассерт отсутствия `key_pem` и `value_b64` для битых значений).

### Фронт B2: интеграция в A5 и старт агента (параллельно, после B1)

#### Задача 15: `MembershipProcess.cs` (субагент `s1-15-membership-process`)

- **Порядок:** после задачи 12 (и 8); параллельно с задачей 16.
- **Цель:** выпускать серт managed-узла в A5 до создания контейнера и удалять его в точках чистки ключей ноды (A4, A6), не трогая при tombstone `REMOVING`.
- **Файлы:** Modify `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` (A5 блок строк 207–219; `CleanupKeysAsync` строк 485–492; `RemoveAsync` строк 359–401 только чтением).
- **Ссылки на канон:** `arch/etcdnode/processes/a-membership.md` A4/A5/A6 (задача 4), `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `arch/etcdnode/00-etcd-contract.md` §1–§2.
- **Шаги:**
  - [ ] В A5 **внутри существующего гварда `if (apiTls is not null)`** (`MembershipProcess.cs:210`) заменить блок `apiTls.EnsureServerCertCoversAsync(nodeName, ct)` (строки 207–219) на `var nodeCert = await apiTls.IssueNodeServerCertAsync(nodeName, ct);`; при `!nodeCert.IsSuccess` вернуть `Result.Failed(nodeCert.Error!)` **до** `EtcdNodeSpecBuilder.Build` и `provisioner.EnsureNodeAsync` (контейнер не создаётся, повтор на следующем тике). Гвард сохраняется: существующие A5-юнит-тесты с `apiTls == null` не затрагиваются.
  - [ ] Внутри того же гварда `if (apiTls is not null)` при успехе fail-closed прочитать `/workers/api_tls/etcdnode`: `var commonRead = await GetFailoverAsync(EtcdDomainKeys.CertKey, ct);` → при `!commonRead.IsSuccess`, `commonRead.Value is null`, `ApiTlsJson.ParseServer(commonRead.Value.Value) is not { } common` или `string.IsNullOrWhiteSpace(common.ClientCaPem)` вернуть `Result.Failed(...)` **до** `EtcdNodeSpecBuilder.Build` и `provisioner.EnsureNodeAsync`; затем установить `options.ApiTlsMaterial = new ApiTlsMaterial(null, null, common.ClientCaPem, options.ApiTlsMaterial?.ClientCertPem, options.ApiTlsMaterial?.ClientKeyPem);` — в env managed-узла НЕ передаётся ни серт узла, ни общий серверный серт (`ServerCertPem`/`ServerKeyPem = null`, `PutIf` эти ключи не пишет); публичный `client_ca_pem` и внутренний клиентский серт передаются как раньше, а серверный серт агент читает из `/workers/api_tls/servers/etcdnode/<name>` в локальном etcd при старте по `arch/etcdnode/processes/l-etcdnode-server-cert.md` и `arch/etcdnode/01-agent.md` §4 с fail-fast без фоллбэка (задачи 13, 16; спеку §3.3).
  - [ ] В `CleanupKeysAsync` (строки 485–492) после удаления `used` для `nodeId` добавить для каждой записи `entry` с `u.NodeId == nodeId` вызов `DeleteFailoverAsync(EtcdDomainKeys.NodeServerCertKey(entry.Name), ct)`.
  - [ ] Подтвердить чтением: `RemoveAsync` с `keepTombstone:true` (A2/A3/A5-откат) не вызывает `CleanupKeysAsync`; `RemoveAsync` с `keepTombstone:false` (A4) и `CleanupOrphanKeysAsync` (A6) вызывают.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false && git diff --check` → `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`; критерий поведения — тесты 18, 25.
- **Провал и откат:** контейнер создан до записи серта, серт удалён при `keepTombstone:true`, серт остался после A4/A6 — провал; откат `git checkout -- src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`.
- **Риски:** `nodeCert` записан, но контейнер не стартовал (transient) → ключ серта остаётся до успешного добавления или чистки A6, что соответствует инварианту «у живого managed-узла ровно один ключ»; обнаружение — тест 18 (повтор тика без перезаписи валидного ключа).

#### Задача 16: `Program.cs` (субагент `s1-16-program`)

- **Порядок:** после задач 10, 13; параллельно с задачей 15.
- **Цель:** связать роль агента с выбором серта при старте и передать роль в `TlsEndpoints.ConfigureMtls`.
- **Файлы:** Modify `src/DataCluster.EtcdNode.App/Program.cs` (строки 111–118).
- **Ссылки на канон:** `arch/etcdnode/07-api.md` §3, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `src/DataCluster.EtcdNode.App/Options.cs:14` (`EtcdNodeRole`), `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs` (задача 13), `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs` (задача 10).
- **Шаги:**
  - [ ] Вместо безусловного `WorkerApiCertReader.ReadAsync(localEndpoints, "etcdnode", CancellationToken.None)` (строка 114) использовать: `options.Role == EtcdNodeRole.Managed ? await WorkerApiCertReader.ReadNodeServerCertAsync(localEndpoints, options.NodeName, CancellationToken.None) : await WorkerApiCertReader.ReadAsync(localEndpoints, "etcdnode", CancellationToken.None)`.
  - [ ] В вызов `TlsEndpoints.ConfigureMtls(builder, options.Api.Tls, port: 8080, managedCert)` (строка 115) добавить `role: options.Role`.
  - [ ] `apiCertThumbprint` (строки 116–118) оставить без изменений: отпечаток вычисляется из `apiTls.ServerCert`, то есть из фактического серта Kestrel, и уходит в `ClaimStore` → `/etcd/api/<id>` → discovery.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false && git diff --check` → `EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`; критерий поведения — тест 25.
- **Провал и откат:** managed-агент читает `/workers/api_tls/etcdnode` или поднимает env-серт — провал; откат `git checkout -- src/DataCluster.EtcdNode.App/Program.cs`.
- **Риски:** seed/external при отсутствии ключа продолжают env-фоллбек (канон сохранён); обнаружение — регрессия в интеграционных тестах `BootstrapPasswordLiveTests`, `SettingsFromEtcdTests` (Гейт G4).

### Фронт C: юнит- и интеграционные тесты (параллельно, после фронта B2)

**Общее правило красной фазы для задач 17–25:** добавленный тест обязан падать на базовом коммите `f02fe2d` (до правок задач 8–16) по конкретной причине, указанной в задаче в строке «Красная фаза на `f02fe2d`»; тест, проходящий на базе, не проверяет новое поведение и считается провалом. Исключения — регрессионные проверки сохранения/не создания ключа или маршрута: `RemoveAsync_KeepTombstoneTrue_KeepsNodeCert` в задаче 18 (база не удаляет ключ серта при tombstone, ассерт «ключ сохранён» проходит на базе), задача 22 (404 и отсутствие ключа типа по внешней спеке §2.4, §5.3), задача 24 (сужение SAN общего серта: фикстура `EtcdNodeServicesEnvironment` поднимает только три внешних узла и базовый `CanonicalDns` не читает `/etcd/nodes/used/`, поэтому оба теста проходят на базе); для них красная фаза не требуется, проверяется сохранение контракта после всех правок. Сборка (`Гейт G1`) выполняется сразу после фронта B2, до фронта C (её бинарники использует только `--no-build` задач 9, 11); повторная сборка (`Гейт G1b`) выполняется после фронта C, до G2/G4, и именно на её бинарниках проверяются `--no-build` критерии всех задач 17–25 (сборка и тесты — двумя отдельными командами).

#### Задача 17: `ApiTlsProcessTests.cs` (субагент `s1-17-apitls-process-tests`)

- **Порядок:** параллельно с 18–25; после B2.
- **Цель:** покрыть юнит-тестами SAN общего серта (без managed-имён) и все реализуемые состояния процесса L (`ABSENT`, `VALID`, `REISSUE_PENDING`, `ISSUE_FAILED`).
- **Файлы:** Modify `src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs` (существующие тесты `IncompleteServerKey_WithBothCaFields_IsReissuedWithFullSan`, `ServerIncompleteSan_IsReissued`, `ValidServer_IsNotRewritten`, `CanonicalDns`, `EnsureServerCertCoversAsync_ReissuesWithPendingMemberName`, строки 57–115, 264–296) и `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` (удаление совместимой обёртки `EnsureServerCertCoversAsync`, строки 74–116, и параметра `extraDns` одним шагом с последним вызовом в тесте; финальное состояние собирается повторной Release-сборкой G1b после фронта C).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1, `arch/etcdnode/processes/f-api-tls.md` §2–§3, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `arch/etcdnode/processes/enums.md` §14.
- **Шаги:**
  - [ ] Обновить `CanonicalDns()` (строки 264–272): убрать `Name1` из ожидаемого SAN; обновить `IncompleteServerKey_WithBothCaFields_IsReissuedWithFullSan` (строка 74) — SAN содержит `["etcdnode", "etcd-seed", "localhost", "host.docker.internal"]`, но НЕ `Name1` и НЕ `Name2`; добавить `/etcd/nodes/used/<Name1>` в `gateway.Store` для проверки фильтрации managed-имён.
  - [ ] Заменить `EnsureServerCertCoversAsync_ReissuesWithPendingMemberName` на `CommonServerCert_IsNotReissued_ForManagedUsedName`: при валидном общем серте и `/etcd/nodes/used/<Name1>` `TickAsync` не перевыпускает общий серт (`ServerCertReissued == false`, исходный JSON не изменён).
  - [ ] Добавить тесты `IssueNodeServerCertAsync`: `Absent_IssuesValidNodeCertWithCnAndExactSan` (ключ узла отсутствует → запись `/workers/api_tls/servers/etcdnode/<Name1>` с CN `<Name1>`, EKU `serverAuth`, SAN `<Name1>`, `localhost`, `host.docker.internal`, IP `127.0.0.1`, `updated_by:"etcdnode"`, без `client_ca_pem`/`client_ca_key_pem`); `Valid_IsNotRewritten` (повторный вызов не меняет `updated_unix` и PEM); `ReissuePending_InvalidSanOrForeignCnOrExpired_IsReissued` (три варианта: SAN без `<Name1>`, CN `etcdnode`, истёкший серт → новый `updated_unix`, валидный серт); `IssueFailed_NoCaKeyOrPutFailure_LeavesExistingKeyUnchanged` (нет `client_ca_key_pem` или `gateway.FailPutKeys` содержит ключ узла → `Result.Failed`, существующее значение не меняется, при отсутствии ключа ключ не создаётся).
  - [ ] После того как задача 15 убрала вызов в `MembershipProcess.cs:212`, удалить последний вызов `EnsureServerCertCoversAsync` из `ApiTlsProcessTests.cs:275–296`, сам метод `EnsureServerCertCoversAsync` из `ApiTlsProcess.cs:74–116` и параметр `extraDns` из `ReissueServerAsync`/`ValidateServerAsync` (обновив вызовы `ProcessServerAsync` и `IssueNodeServerCertAsync`) одним шагом; проверить `grep -nE 'EnsureServerCertCoversAsync|extraDns' src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs` → совпадений нет; финальный production-код проверяется гейтом G1b.
  - [ ] **Красная фаза на `f02fe2d`:** `Absent_IssuesValidNodeCertWithCnAndExactSan` падает на компиляции с `CS1061: 'ApiTlsProcess' does not contain a definition for 'IssueNodeServerCertAsync'`; `IncompleteServerKey_WithBothCaFields_IsReissuedWithFullSan` (обновлённый ассерт) падает на `Expected dns to contain ["etcdnode", "etcd-seed", "localhost", "host.docker.internal"]` / NotContain(Name1) — база включает managed-имя `Name1` в SAN общего серта; `CommonServerCert_IsNotReissued_ForManagedUsedName` падает на `Expected ServerCertReissued to be False` — база перевыпускает общий серт.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~ApiTlsProcessTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0`; в выводе присутствуют все новые тесты (проверка после сборки G1b).
- **Провал и откат:** красная фаза на базе не падает или зелёная фаза падает — провал; откат `git checkout -- src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` (возврат `extraDns` и метода `EnsureServerCertCoversAsync` выполняется тем же откатом; после отката solution собирается).
- **Риски:** проверка SAN только на наличие, без проверки отсутствия managed-имени — обнаружение — явный ассерт `.Should().NotContain(Name1)` на серте общего ключа.

#### Задача 18: `MembershipProcessLeaderEndpointTests.cs` (субагент `s1-18-membership-process-tests`)

- **Порядок:** параллельно с 17, 19–25; после B2.
- **Цель:** покрыть юнит-тестами порядок «выпуск серта → создание контейнера» в A5, блокировку контейнера при `ISSUE_FAILED`, удаление серта в A4/A6 и сохранение при tombstone `REMOVING`.
- **Файлы:** Modify `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessLeaderEndpointTests.cs` (опорные точки: `CleanupOrphanKeysAsync` в комментарии строки 348; фейки шлюза/драйвера в файле).
- **Ссылки на канон:** `arch/etcdnode/processes/a-membership.md` A4/A5/A6, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs` (задача 15).
- **Шаги:**
  - [ ] Добавить в фейк шлюза запись порядка операций (`List<string> Operations`) для `PutAsync` по `/workers/api_tls/servers/etcdnode/**` и для `EnsureNodeAsync` фейка драйвера.
  - [ ] **Подготовка фикстуры для нового A5 (N23):** расширить хелпер `NewMembership` (`MembershipProcessLeaderEndpointTests.cs:266–277`) параметром `ApiTlsProcess? apiTls = null` и передавать его последним аргументом в `MembershipProcess`; в `AddAsync_IssuesNodeCertBeforeContainerAndBlocksOnIssueFailure` создать `new ApiTlsProcess(gateway, [Endpoint], () => new ServiceCatalog([], []), TimeProvider.System, NullLogger<ApiTlsProcess>.Instance)` и передать в `NewMembership`; засеять `gateway.Store[EtcdDomainKeys.CertKey]` валидным JSON (`ApiTlsJson.SerializeServer`) с реальной парой CA из `TestPki.GenerateCa` и полями `cert_pem`, `key_pem`, `client_ca_pem`, `client_ca_key_pem`, чтобы fail-closed чтение из задачи 15 прошло; в этом же тесте ассертить отсутствие `ETCDNODE_API_TLS_CERT` и `ETCDNODE_API_TLS_KEY` в `EtcdNodeSpec.Env`.
  - [ ] Тест `AddAsync_IssuesNodeCertBeforeContainerAndBlocksOnIssueFailure`: при успешном выпуске порядок операций содержит запись ключа серта узла раньше `EnsureNodeAsync`; при `ISSUE_FAILED` (отказ записи ключа серта) `EnsureNodeAsync` не вызывается, тик возвращает `Failed`, повторный тик с успешной записью не переписывает валидный ключ.
  - [ ] Тест `RemoveAsync_KeepTombstoneFalse_DeletesNodeCertWithNodeKeys` (A4): предварительно записать в `gateway.Store` ключ `/workers/api_tls/servers/etcdnode/<name>`; после вывода удалены `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>` и `/workers/api_tls/servers/etcdnode/<name>`.
  - [ ] Тест `RemoveAsync_KeepTombstoneTrue_KeepsNodeCert` (A2/A3): tombstone `REMOVING` сохраняет серт узла вместе с ключами ноды.
  - [ ] Тест `CleanupOrphanKeysAsync_DeletesNodeCertForOrphanNode` (A6): предварительно записать в store ключ `/workers/api_tls/servers/etcdnode/<orphan name>`; для `<n>` без члена и без running-объекта удаляются ключи ноды и серт; для `<n>` с running-объектом серт не удаляется.
  - [ ] **Красная фаза на `f02fe2d`:** `AddAsync_IssuesNodeCertBeforeContainerAndBlocksOnIssueFailure` падает на ассерте порядка `Expected Operations.IndexOf("/workers/api_tls/servers/etcdnode/<name> put") to be less than Operations.IndexOf("EnsureNodeAsync")` (база не пишет ключ серта узла); `RemoveAsync_KeepTombstoneFalse_DeletesNodeCertWithNodeKeys` падает на `Expected gateway.Store not to contain key "/workers/api_tls/servers/etcdnode/<name>"` (база удаляет только ключи ноды); `CleanupOrphanKeysAsync_DeletesNodeCertForOrphanNode` падает на `Expected gateway.Store not to contain key "/workers/api_tls/servers/etcdnode/<orphan name>"` (база оставляет предварительно записанный ключ серта). `RemoveAsync_KeepTombstoneTrue_KeepsNodeCert` — регрессионная проверка по общему правилу выше.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~MembershipProcessLeaderEndpointTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (проверка после сборки G1b).
- **Провал и откат:** хронология «контейнер раньше ключа» или удаление серта при `keepTombstone:true` — провал; откат `git checkout -- src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessLeaderEndpointTests.cs`.
- **Риски:** фейк не фиксирует порядок вызовов — тест становится тавтологичным; обнаружение — явный ассерт индексов в `Operations`.

#### Задача 19: `WorkerApiCertReaderTests.cs` (субагент `s1-19-worker-cert-reader-tests`)

- **Порядок:** параллельно с 17, 18, 20–25; после B2.
- **Цель:** покрыть юнит-тестами чтение серта managed-узла по имени, валидацию CN/SAN/CA и fail-fast `TlsEndpoints.ConfigureMtls` для роли `Managed`.
- **Файлы:** Modify `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerApiCertReaderTests.cs` (существующий тест `BrokenManagedCert_MessageNamesLeaderReissue`, строки 128–149; `FakeHandler`/`FixedStatusHandler`, строки 12–32).
- **Ссылки на канон:** `arch/etcdnode/07-api.md` §3, `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs` (задача 13), `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs` (задача 10).
- **Шаги:**
  - [ ] Добавить фейк-обработчик, отдающий по `/v3/kv/range` JSON для `/workers/api_tls/servers/etcdnode/<node>` и `/workers/api_tls/etcdnode` (публичный `client_ca_pem`); серт выпустить через `ApiTlsCertificateFactory.IssueServer` с реальной парой CA из `TestPki.GenerateCa` (импорт из `DataCluster.EtcdNode.IntegrationTests.Api` уже используется в проекте).
  - [ ] Тесты `ReadNodeServerCertAsync`: `Found_ReadsNodeKeyAndClientCa` (запрошен точный ключ `/workers/api_tls/servers/etcdnode/<node>`, `Status=Found`, `Key` равен этому ключу, `ClientCaPem` из общего ключа); `Missing_WhenNodeKeyAbsent`; `Broken_WhenJsonOrPemOrCnOrSanOrCaInvalid` (битый JSON, чужой CN, SAN без `<node>`, чужой CA); `Unreachable_WhenEtcdFails`.
  - [ ] Тест `ManagedRole_FailFast_WithoutEnvOrCommonCertFallback`: для `ManagedCertStatus.Missing`, `Broken`, `Unreachable` и `null` вызов `TlsEndpoints.ConfigureMtls(..., role: EtcdNodeRole.Managed)` бросает `ApplicationException` с текстом fail-fast, даже если в `TlsOptions` заданы `ServerCertPem`/`ServerKeyPem`; для `role: EtcdNodeRole.Seed` прежний env-фоллбек работает.
  - [ ] **Красная фаза на `f02fe2d`:** `ReadNodeServerCertAsync_Found_ReadsNodeKeyAndClientCa` падает на компиляции с `CS0117: 'WorkerApiCertReader' does not contain a definition for 'ReadNodeServerCertAsync'`; `ManagedRole_FailFast_WithoutEnvOrCommonCertFallback` падает на `CS1739: не найден параметр с именем role` в вызове ConfigureMtls (на базе нет роль-зависимого fail-fast).
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~WorkerApiCertReaderTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (проверка после сборки G1b).
- **Провал и откат:** managed-роль принимает env-фоллбек или общий серт, либо `ReadNodeServerCertAsync` читает `/workers/api_tls/etcdnode` вместо ключа узла — провал; откат `git checkout -- src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerApiCertReaderTests.cs`.
- **Риски:** подмена валидации только парой PEM без проверки SAN/CN/CA — обнаружение — негативные тесты с каждым из четырёх нарушений.

#### Задача 20: `AdminPanelKeysHandlerTests.cs` (субагент `s1-20-adminpanel-keys-tests`)

- **Порядок:** параллельно с 17–19, 21–25; после B2.
- **Цель:** покрыть юнит-тестами redaction `key_pem` для `/workers/api_tls/servers/etcdnode/<name>` и `/workers/api_tls/servers/<type>`.
- **Файлы:** Modify `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` (после `Handle_RedactsServerCertSecrets_KeepsCertAndClientCa`, строки 96–117).
- **Ссылки на канон:** `arch/etcdnode/09-api-sections.md` §5 (задача 7), `arch/etcdnode/07-api.md` §2 «Тела операций».
- **Шаги:**
  - [ ] Тест `Handle_RedactsNodeAndWorkerTypeServerCerts_KeepsPublicFields`: store содержит `/workers/api_tls/servers/etcdnode/etcd-node-00a3-7f3c9a21b4e60d58` и `/workers/api_tls/servers/s3worker` с `cert_pem`, `key_pem`, `updated_unix`, `updated_by`; ассерт: `key_pem` отсутствует, `cert_pem`/`updated_unix`/`updated_by` сохранены, `mod_revision`/`version` не обнулены.
  - [ ] Тест `Handle_MalformedNodeServerCert_ReturnsErrorItem_WithoutValue`: для нового ключа со значением `{not-json` и `[1,2]` элемент содержит `error`, но не содержит `value_b64`, `mod_revision`, `version`; сериализованный ответ не содержит исходного значения.
  - [ ] **Красная фаза на `f02fe2d`:** `Handle_RedactsNodeAndWorkerTypeServerCerts_KeepsPublicFields` падает на `Expected root.TryGetProperty("key_pem", out _) to be False` (база не редактирует префиксы `/workers/api_tls/servers/`); `Handle_MalformedNodeServerCert_ReturnsErrorItem_WithoutValue` падает на `Expected item.Error to be "value is not a JSON object; redaction required"` (база отдаёт raw base64).
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~AdminPanelKeysHandlerTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (проверка после сборки G1b).
- **Провал и откат:** `key_pem` присутствует в `value_b64` любого из новых ключей или битый JSON отдан raw — провал; откат `git checkout -- src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs`.
- **Риски:** проверка только одного префикса без `/workers/api_tls/servers/<type>` — обнаружение — оба ключа в одном тесте.

#### Задача 21: `SnapshotRefresherTests.cs` (субагент `s1-21-snapshot-refresher-tests`)

- **Порядок:** параллельно с 17–20, 22–25; после B2.
- **Цель:** покрыть юнит-тестами попадание метаданных сертов managed-узлов в `EtcdSnapshot.WorkerCerts` и реакцию `TickUnchanged` на их изменение.
- **Файлы:** Modify `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs` (опорная точка: `CertJson` и тесты `"/workers/api_tls/etcdnode"`, строки 29, 417–429, 484–488).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1, `arch/adminpanel/02-etcd-contract.md` §5, `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs` (задача 11).
- **Шаги:**
  - [ ] Тест `RefreshOnceAsync_IncludesPerNodeEtcdnodeCerts`: в `keys` добавить `/workers/api_tls/servers/etcdnode/<name>` с валидным PEM/`updated_unix`/`updated_by` и общий `/workers/api_tls/etcdnode`; ассерт: `Snapshot.WorkerCerts` содержит запись с `Name == <name>` и ожидаемым `Thumbprint`/`UpdatedUnix`/`UpdatedBy`, а также прежнюю запись `Name == "etcdnode"` для общего серта.
  - [ ] Тест `RefreshOnceAsync_BrokenNodeCert_ReportsParseError`: битый PEM по новому префиксу даёт `KeyParseError` с этим ключом; `Snapshot.WorkerCerts` не содержит записи с этим именем.
  - [ ] **Красная фаза на `f02fe2d`:** `RefreshOnceAsync_IncludesPerNodeEtcdnodeCerts` падает на `Expected snapshot.WorkerCerts to contain a WorkerCertEntry with Name "<name>"` (база разбирает только `/workers/api_tls/etcdnode` и `/workers/api_tls/clients/`); `RefreshOnceAsync_BrokenNodeCert_ReportsParseError` падает на `Expected parseErrors to contain KeyParseError with Key "/workers/api_tls/servers/etcdnode/<name>"`.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.UnitTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~SnapshotRefresherTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (проверка после сборки G1b).
- **Провал и откат:** серт узла не попал в снапшот или сломал разбор общего серта — провал; откат `git checkout -- src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs`.
- **Риски:** затирание записи `"etcdnode"` общим сертом из-за совпадения имени — обнаружение — ассерт обеих записей в одном снапшоте.

#### Задача 22: `AdminPanelWorkersEndpointTests.cs` (субагент `s1-22-adminpanel-workers-tests`)

- **Порядок:** параллельно с 17–21, 23–25; после B2.
- **Цель:** интеграционно подтвердить 404 для `POST`/`GET /api/admin-panel/workers/etcdnode/server-cert` при валидном CN `adminpanel` и сохранность `GET /api/admin-panel/workers/etcdnode` и `PUT .../count`.
- **Файлы:** Modify `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs` (после `UnknownType_404_ForeignCn_403_NoCert_401`, строки 185–205).
- **Ссылки на канон:** `arch/etcdnode/07-api.md` §2 (задача 6), `arch/etcdnode/09-api-sections.md` §2, внешняя спеку из соседнего worktree (путь в шапке) §2.4, §5.3.
- **Шаги:**
  - [ ] Тест `ServerCertEtcdnode_404_ForPostAndGet`: с `ClientForCn("adminpanel")` выполнить `POST` и `GET` на `/api/admin-panel/workers/etcdnode/server-cert` (пустое тело для POST); оба ответа `HttpStatusCode.NotFound`; `GET /api/admin-panel/workers/etcdnode` возвращает 200.
  - [ ] В том же тесте проверить, что серт на тип `/workers/api_tls/servers/etcdnode` не создан: `env.Gateway.GetAsync(env.Endpoint, "/workers/api_tls/servers/etcdnode", ct)` → `Value is null` (GUID-префикс не нужен: ключ не должен существовать в чистом контуре).
  - [ ] **Регрессионная проверка (красная фаза не требуется):** на базе `f02fe2d` маршруты `server-cert` в `ApiModule.cs` отсутствуют, поэтому тест зелёный уже на базе; задача фиксирует контракт §2.4/§5.3 и проверяет, что после задач 8–16 маршрут/ключ типа не появились.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~AdminPanelWorkersEndpointTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (проверка после сборки G1b).
- **Провал и откат:** любой из двух эндпоинтов возвращает 200/503 вместо 404 или ключ типа создан — провал; откат `git checkout -- src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelWorkersEndpointTests.cs`.
- **Риски:** 404 маскируется ошибкой авторизации — ассерт CN `adminpanel` и параллельная проверка 200 на `GET /api/admin-panel/workers/etcdnode` исключают это; окружение поднимается и чистится фикстурой `EtcdNodeEnvironment.DisposeAsync`.

#### Задача 23: `AdminPanelKeysEndpointTests.cs` (субагент `s1-23-adminpanel-keys-tests`)

- **Порядок:** параллельно с 17–22, 24–25; после B2.
- **Цель:** интеграционно подтвердить redaction `key_pem` для `/workers/api_tls/servers/etcdnode/<name>` через `POST /api/admin-panel/keys` на настоящем etcd.
- **Файлы:** Modify `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelKeysEndpointTests.cs` (после `Keys_RedactsServerCertAndOtherClients_PreservesAdminPanelKey`, строки 77–150).
- **Ссылки на канон:** `arch/etcdnode/09-api-sections.md` §5 (задача 7), `arch/etcdnode/07-api.md` §2 «Тела операций».
- **Шаги:**
  - [ ] Тест `Keys_RedactsNodeServerCert_AndMalformedAsError`: записать GUID-изолированный ключ `/workers/api_tls/servers/etcdnode/etcd-node-00a3-<guid16>` с `cert_pem`/`key_pem`/`updated_unix`/`updated_by` и второй ключ со значением `"{not-json"`; запросить оба префикса; ассерт: для валидного — `key_pem` отсутствует, прочие поля сохранены, `mod_revision`/`version` присутствуют; для битого — `error` непуст, `value_b64`/`mod_revision`/`version` отсутствуют; в `finally` удалить оба ключа точным `DeleteExactAsync` и ассертнуть отсутствие.
  - [ ] **Красная фаза на `f02fe2d`:** `Keys_RedactsNodeServerCert_AndMalformedAsError` падает на `Expected root.TryGetProperty("key_pem", out _) to be False` (база отдаёт закрытый ключ нового префикса в `value_b64`) и на `Expected item.GetProperty("error").GetString().Should().NotBeNullOrEmpty()` для битых данных (база не редактирует префикс).
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~AdminPanelKeysEndpointTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (проверка после сборки G1b).
- **Провал и откат:** утечка `key_pem` или остаток GUID-ключей после teardown — провал; откат `git checkout -- src/tests/DataCluster.EtcdNode.IntegrationTests/Api/AdminPanelKeysEndpointTests.cs`.
- **Риски:** замусоривание ветки `/workers/api_tls/servers/etcdnode/` общим префиксом других тестов — изоляция GUID-именем и own-only чистка в `finally`.

#### Задача 24: `ApiTlsLiveTests.cs` (субагент `s1-24-apitls-live-tests`)

- **Порядок:** параллельно с 17–23, 25; после B2.
- **Цель:** интеграционно подтвердить сужение SAN общего серта: managed-члены и ожидаемое `<name>` не включаются в SAN, а канонические имена и имена внешних/стендовых членов покрываются.
- **Файлы:** Modify `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs` (`CanonicalDns`, строки 17–21; `IncompleteServerSan_IsReissued`, строки 104–162).
- **Ссылки на канон:** `arch/etcdnode/00-etcd-contract.md` §1, `arch/etcdnode/processes/f-api-tls.md` §2–§3, внешняя спеку из соседнего worktree (путь в шапке) §2.2.
- **Шаги:**
  - [ ] В `IncompleteServerSan_IsReissued` после ожидания перевыпуска добавить ассерт: SAN общего серта содержит ровно канонический набор `["etcdnode", "etcd-seed", "localhost", "host.docker.internal"]` + имена внешних узлов фикстуры `env.NodeName(1..3)` + IP `127.0.0.1`; не содержит имён из `/etcd/nodes/used/` (если есть) и не содержит тестового ожидаемого managed-имени `etcd-node-00a3-7f3c9a21b4e60d58`.
  - [ ] Добавить тест `CommonServerCert_NotReissued_WhenUsedManagedNameAppears`: записать ключ `/etcd/nodes/used/etcd-node-00a3-7f3c9a21b4e60d58` = `<n>` и проверить по прошествии двух тиков (без фиксированного sleep — поллинг с маркером), что `updated_unix`/`cert_pem`/`key_pem` общего серта не изменились; в `finally` удалить только свой `used`-ключ.
  - [ ] **Регрессионная проверка (красная фаза не требуется):** на базе `f02fe2d` `CanonicalDns` (`ApiTlsProcess.cs:305–316`) формирует SAN из member list и `extraDns`, не читая `/etcd/nodes/used/`, а фикстура `EtcdNodeServicesEnvironment` поднимает только три внешних узла `etcdn-svc-<RunTag>-node{1..3}`; поэтому оба теста проходят на базе. Задача фиксирует контракт §2.2 (managed-имена не попадают в SAN общего серта, общий серт не перевыпускается при появлении `used`-записи) и проверяет сохранение этого свойства после правок задач 1, 3, 6, 12, 17.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~ApiTlsLiveTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (проверка после сборки G1b).
- **Провал и откат:** SAN общего серта содержит managed-имя или общий серт перевыпущен при появлении `used`-записи — провал; откат `git checkout -- src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs`.
- **Риски:** тестовая фикстура использует внешние имена `nodeN-...`, которые совместимы с каноном §2.2; при изменении конфигурации фикстуры `CanonicalDns` нужно синхронизировать; окружение и телеметрия — `EtcdNodeServicesEnvironment`.

#### Задача 25: `PerNodeCertLiveTests.cs` (субагент `s1-25-per-node-cert-live-tests`)

- **Порядок:** параллельно с 17–24; после B2.
- **Цель:** интеграционно подтвердить полный контракт этапа 1 на живом лидере: выпуск до контейнера, старт managed-узла на своём серте, fail-fast при отсутствии ключа, удаление серта вместе с ключами ноды.
- **Файлы:** Create `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/PerNodeCertLiveTests.cs` (использует существующий `EtcdNodeLiveLeaderEnvironment` из `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs` только чтением/вызовами — файл не правится).
- **Ссылки на канон:** `arch/etcdnode/processes/l-etcdnode-server-cert.md` (задача 2), `arch/etcdnode/processes/a-membership.md` A4/A5/A6, `arch/etcdnode/07-api.md` §3, внешняя спеку из соседнего worktree (путь в шапке) §2.5, §3.2–§3.4; каноны тестов — `TESTS.md` §3–§4.
- **Шаги:**
  - [ ] Класс `[Collection(EtcdNodeLiveLeaderCollection.Name)]` с инъекцией `EtcdNodeLiveLeaderEnvironment env`; все сценарии работают на одном изолированном прогоне (`RunTag`/`InstallationId` уникальны на прогон), созданные объекты и ключи удаляются в `finally`.
  - [ ] Сценарий `NodeCert_IssuedBeforeContainer_AndAppliedOnStart`: выставить `/etcd/config` N=1 (или 2), поллить появление `/etcd/nodes/used/<name>` и `/workers/api_tls/servers/etcdnode/<name>`; ассертить, что в момент первого обнаружения docker-контейнера `<name>` ключ серта уже существует, `CN=<name>`, `SAN` покрывает `<name>`, `localhost`, `host.docker.internal`, `IP 127.0.0.1`, подпись от `client_ca_pem` общего ключа, `updated_by:"etcdnode"`, CA-поля не скопированы; после promote и появления `/etcd/api/<name>` ассертить совпадение `cert_thumbprint` с SHA-256 отпечатком серта узла и его отличие от отпечатка общего серта `/workers/api_tls/etcdnode`.
  - [ ] Сценарий `FailFast_WhenNodeCertMissing`: удалить ключ `/workers/api_tls/servers/etcdnode/<name>` для одного managed-узла, перезапустить его контейнер (`docker restart <name>`) и ассертить, что `:8080/healthz` не поднимается (fail-fast без фоллбэка на общий серт); снять docker-логи и `inspect` до восстановления; в `finally` восстановить ключ из сохранённого значения и перезапустить контейнер, дождаться health 200.
  - [ ] Сценарий `NodeCert_DeletedWithNodeKeys_OnScaleDown`: снизить `/etcd/config` до N=0 (или до числа меньше managed), дождаться завершения перебора A4/A6 и ассертить, что для удалённого `<name>` отсутствуют `/etcd/nodes/used/<name>` и `/workers/api_tls/servers/etcdnode/<name>`, а также что при tombstone `REMOVING` (`keepTombstone:true`) серт сохранялся до успешного удаления (проверка по логам/состоянию в момент tombstone либо отдельным юнит-тестом 18). В `finally` восстановить исходный `/etcd/config` и дождаться сходимости.
  - [ ] **Красная фаза на `f02fe2d`:** `NodeCert_IssuedBeforeContainer_AndAppliedOnStart` падает на `Expected GetAsync("/workers/api_tls/servers/etcdnode/<name>").Value to be not null` (база не создаёт ключ серта узла); `FailFast_WhenNodeCertMissing` падает на `Expected healthz status code to not be OK` (база поднимает managed-агента на env/общем серте без fail-fast); `NodeCert_DeletedWithNodeKeys_OnScaleDown` на базе не имеет ключа серта для проверки удаления, поэтому состояние красной фазы фиксируется первыми двумя сценариями.
- **Критерий готовности:** `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo -p:NuGetAudit=false --filter "FullyQualifiedName~PerNodeCertLiveTests"` → `EXIT=0`, `Passed!`, `Failed: 0`, `Skipped: 0` (проверка после сборки G1b); артефакты прогона в `/tmp/datacluster-*`, телеметрия снята до удаления.
- **Провал и откат:** серт создан после контейнера, managed-узел поднялся на общем серте, fail-fast не сработал, серт-сиротка остался после удаления узла — провал; откат — удалить созданный файл `rm src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/PerNodeCertLiveTests.cs` и восстановить ключи/контейнеры через `finally` сценария.
- **Риски:** описанный в задаче 13 риск старта managed-агента (learner 503 / auth 401 до promote) проявится именно здесь; последствие — сценарий `NodeCert_IssuedBeforeContainer_AndAppliedOnStart` не сойдётся; способ обнаружения — docker-логи managed-контейнера до удаления, `/etcd/work`, `/etcd/api/<id>`; перезапуск упавшего теста для выяснения запрещён без согласования — сначала полный разбор логов.

## Гейты этапа

Гейты — измеримые проверки этапа, не отдельные задачи вне спеки. Субагент прогона гейтов — `s1-gates`. G1 выполняется сразу после фронта B2 (до фронта C), G1b — после фронта C (после правки `ApiTlsProcess.cs` в задаче 17), G2–G7 — после G1b. Каждая команда запускается в фоне с фиксацией task_id; полный вывод пишется в файл под `/tmp/datacluster-stage1-<guid>/` без обрезки, анализ — из файла; таймаут ожидания одной проверки ≤ 30 с между повторными проверками, без sleep-поллинга дольше 30 с. Env-префикс `/tmp`-кэшей NuGet и `-p:NuGetAudit=false` обязателен при самой команде (без `export`), факт и причина обхода фиксируются в журнале гейтов.

| Гейт | Команда | Ожидаемый результат |
|---|---|---|
| G1 Release-сборка (после B2, до C) | `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/datacluster-stage1-<guid>/build.log 2>&1` | `EXIT=0`; в логе `Build succeeded`, `0 Warning(s)`, `0 Error(s)`; сборка и тесты — разные команды; сборка выполнена до любого `--no-build` |
| G1b Повторная Release-сборка (после C, до G2/G4) | `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/datacluster-stage1-<guid>/build-final.log 2>&1` | `EXIT=0`; в логе `Build succeeded`, `0 Warning(s)`, `0 Error(s)`; проверяет финальный production-код после удаления `EnsureServerCertCoversAsync` и `extraDns` в задаче 17; G2 и G4 запускаются только на этих бинарниках |
| G2 Юнит-тесты `--no-build` | `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo -p:NuGetAudit=false >> /tmp/datacluster-stage1-<guid>/units.log 2>&1 || exit 1; done` | `EXIT=0` для всех 7 проектов; в логе 7 блоков `Passed!`, `Failed: 0`, `Skipped: 0`; запуск в 15 с после старта подтверждён по логу, далее проверка отсутствия зависания каждые 2 мин |
| G3 `DataCluster.E2ePrepare` | `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release -p:NuGetAudit=false > /tmp/datacluster-stage1-<guid>/prepare.log 2>&1` | `EXIT=0`; в логе `[PHASE]`-метки с таймингом; образы `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev` собраны publish-ом на хосте с `COPY` только артефактов; внешние образы — из `192.168.0.1:5000`, локальные не пушатся |
| G4 Интеграционные серии (по очереди, на свежем Release) | `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo -p:NuGetAudit=false > /tmp/datacluster-stage1-<guid>/it-admin.log 2>&1`; затем `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage1-<guid>/nuget-plugins NUGET_SCRATCH=/tmp/datacluster-stage1-<guid>/nuget-scratch DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo -p:NuGetAudit=false > /tmp/datacluster-stage1-<guid>/it-etcd.log 2>&1` | `EXIT=0` для обеих команд; в обоих логах `Passed!`, `Failed: 0`, `Skipped: 0`; между сериями выполнена зачистка G5 |
| G5 Зачистка контейнеров/сетей после КАЖДОЙ серии | `docker ps -aq --filter 'name=^/etcd-node-' --filter 'name=^/etcd-seed' --filter 'name=^/adminpanel-' --filter 'name=^/etcdn-' --filter 'name=^/etcdl-' --filter 'name=^/etcds-' --filter 'name=^/etcdb-' --filter 'name=^/etcdm-' --filter 'name=^/dcadm-' --filter 'name=^/node[1-3]-'`, `docker network ls -q --filter 'name=^etcdn-' --filter 'name=^etcdl-' --filter 'name=^etcds-' --filter 'name=^etcdb-' --filter 'name=^etcdm-' --filter 'name=^etcdsvc-' --filter 'name=^etcdapi-' --filter 'name=^datacluster-test-'`, `docker volume ls -q --filter 'name=^(etcdn|etcdl|etcds|etcdb|etcdm|datacluster-test|etcd-node)-.*-(data|snapshots)$'`; при наличии остатков — own-only удаление в `finally` фикстуры и страховочный `docker rm -f`/`docker network rm`/`docker volume rm` по именам этой серии | после каждой серии все три команды возвращают пустой вывод; фильтры покрывают префиксы всех фикстур серий G4 (`etcdn`, `etcdl`, `etcds`, `etcdb`, `etcdm`, `dcadm`/`datacluster-test`, `etcdsvc`, `etcdapi`, `etcd-node`, `etcd-seed`, `adminpanel`, а также `node1-<RunTag>`..`node3-<RunTag>` из `EtcdNodeLiveLeaderEnvironment.cs:83, 98`); следующая серия не запускается поверх незачищенной предыдущей |
| G6 Телеметрия | проверка каталога `/tmp/datacluster-stage1-<guid>/` и `/tmp/datacluster-*`; `grep -n '\[PHASE\]' /tmp/datacluster-stage1-<guid>/*.log` | в логах есть `[PHASE]`-строки для фаз дольше 60 с (включая зелёные прогоны); docker-логи/inspect сняты в teardown ДО удаления; упавший сценарий сохраняет контейнеры/тома/сети для разбора; перезапуск упавших тестов для выяснения причин не выполнялся |
| G7 Без скипов и без изменения бюджетов | `cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-per-node-etcdnode-certs-stage-1 && git add -N arch/etcdnode/processes/l-etcdnode-server-cert.md src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/PerNodeCertLiveTests.cs && git status --porcelain > /tmp/datacluster-stage1-<guid>/status.log 2>&1 && git diff "$(cat /tmp/datacluster-stage1-<guid>/post-review-commit.sha)" -- src/tests > /tmp/datacluster-stage1-<guid>/tests-diff.log 2>&1` | `EXIT=0`; хэш пост-ревью коммита с принятым планом записан в `/tmp/datacluster-stage1-<guid>/post-review-commit.sha` и зафиксирован в журнале гейтов (`f02fe2d` — база ветки, не база сравнения G7); список путей из `status.log` после исключения служебных `docs/superpowers/2026-12-26-per-node-etcdnode-certs/stage-1/{plan.md,review.md,lead-log.md}` и `/tmp`-артефактов равен карте файлов (задачи 1–26, включая оба Create-файла, видимые через `git add -N`); в `tests-diff.log` нет `[Skip]`, `[Ignore]`, удалённых или ослабленных тестов; в диффе нет изменений численных бюджетов (`NodeBootSec`, `NodeDeadSec`, `HealthIntervalSec`, `scanIntervalSec`, таймаутов фикстур и тестов), `Directory.Packages.props` не менялся |

При недоступности внешнего ресурса (`192.168.0.1:5000`, `api.nuget.org`, Docker Hub/MCR) или прав на системный каталог (`NU1900` на `~/.local/share/NuGet/http-cache`): обход только через `/tmp` (`NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH`, `DOCKER_CONFIG`, временный `NuGet.offline.config`, временный Dockerfile) и `-p:NuGetAudit=false` при самой команде; файлы репозитория не меняются, версии пакетов и бюджеты не меняются, факт и причина обхода фиксируются в журнале; штатный гейт после обхода обязан реально пройти (`EXIT=0`, ожидаемые счётчики). Если обход невозможен — остановиться, зафиксировать точную причину и лог, доложить лиду.

## Самопроверка плана

- [x] Прочитаны обязательные документы (`AGENTS.base.md`, `TASKS.md` §5, §6, `TESTS.md`, `REVIEW.md` §4, `AGENTS.md` worktree) и спеку §1–3, §5.3, §5.4, §7 «Этап 1»; черновик `draft.md` использован для уточнения.
- [x] Проверены фактические пути и номера разделов `arch/` и состояние кода на базовом коммите `f02fe2d`; все упомянутые файлы существуют, кроме явно создаваемых `l-etcdnode-server-cert.md` и `PerNodeCertLiveTests.cs`.
- [x] Таблица «спека → задача» покрывает §2.1–2.5, §3.2–3.4, §5.3, redaction §2.4/§5.4 и §7 «Этап 1»; задач и требований вне спеки нет.
- [x] Задачи 1–26 пронумерованы, упорядочены по фронтам A0 → A1 → B0 → B1 → B2 → C → G (нумерация — стабильный идентификатор, порядок — по фронтам; задача 26 во фронте A1 исполняется до B0); канон до кода; параллельность максимальна при отсутствии пересечений по файлам внутри каждого фронта; имена субагентов соответствуют `s1-<номер>-<название>` и `s1-<название>` из `[a-z0-9-]` до 32 символов.
- [x] У каждой задачи есть цель, шаги, точные пути, ссылки на канон, измеримый критерий готовности (команда + ожидаемый результат), провал/откат и риски с последствием и способом обнаружения.
- [x] Гейты G1–G1b, G2–G7 сформулированы как отдельные измеримые проверки (G1 после B2 до C для задач 9, 11; G1b после C до G2/G4 для критериев задач 17–25 и финального production-кода; G2–G7 после G1b), с env-префиксом `/tmp`-кэшей NuGet и `-p:NuGetAudit=false`, `cd` в worktree, RE2-фильтрами G5 под все префиксы фикстур серий G4, пост-ревью базой и учётом Create-файлов в G7, без скипов и изменения бюджетов.
- [x] Повторное ревью (`stage-1/review.md`, N9 частично, N14–N18) закрыто точечными правками: N9 фильтр томов G5; N14 повторная сборка G1b после C; N15 и N16 уточнение регрессионных проверок и красных фаз задач 18, 22, 24; N17 пост-ревью база и `git status --porcelain` с `git add -N`; N18 сохранение `extraDns` до задачи 17.
- [x] В плане нет неопределённых формулировок и заполнителей; ссылки и имена файлов согласованы между разделами; план ссылается на канон, а не пересказывает его.
- [x] Первое ревью (`stage-1/review.md`, N1–N13) закрыто точечными правками: N1 имена субагентов; N2 задача 26 (`01-agent.md` §4) во фронте A1 до кода; N3 совместимая обёртка до задачи 17; N4 NuGet-обход во всех командах; N5 порядок G1; N6 красная фаза 17–25; N7 регрессия 22 и канон 07-api.md; N8 путь к внешней спеке; N9 RE2-фильтр G5; N10 устранено подавление отказа `git diff --check`; N11 объявление `common` и fail-closed; N12 точные цитаты A5; N13 `cd` в G3/G4.
- [x] Третье ревью (`stage-1/review.md`, N19–N22) закрыто точечными правками: N19 `--no-build` критерии задач 17–25 перенесены на сборку G1b; N20 предварительная запись ключа серта в A4-тесте задачи 18; N21 фильтры G5 расширены на все префиксы фикстур серий G4 (финальное закрытие — четвёртое ревью, добавлен `--filter 'name=^/node[1-3]-'` для контейнеров `node1-<RunTag>`..`node3-<RunTag>`); N22 откат задачи 17 включает `ApiTlsProcess.cs`.
- [x] Ревью после правки `:172`/`:356` (`stage-1/review.md`, N23) закрыто точечно: задача 15 явно сохраняет гвард `if (apiTls is not null)` вокруг fail-closed чтения `/workers/api_tls/etcdnode`, задача 18 расширяет `NewMembership` параметром `ApiTlsProcess?`, передаёт реальный `ApiTlsProcess` с фейком и засевает общий ключ с CA-материалом; ассерт на отсутствие `ETCDNODE_API_TLS_CERT`/`ETCDNODE_API_TLS_KEY` в `EtcdNodeSpec.Env` подтверждает запрет env-передачи серта.

**Непроверенное при составлении плана:** фактические прогоны команд Гейтов G1/G1b–G7 не выполнялись (роль планировщика: не запускать сборки/тесты/команды); поведение managed-агента при старте до promote (learner 503 / auth 401) при чтении ключа серта из локального etcd подлежит проверке при исполнении задач 13, 16, 25 на соответствие канону `arch/etcdnode/01-agent.md` §4 в редакции задачи 26.
