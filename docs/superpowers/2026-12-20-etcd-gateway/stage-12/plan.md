# Этап 12 — «Харнесс в роли seed»: план

Ветка задачи: `feat-etcd-gateway`, worktree
`.worktrees/feat-etcd-gateway`. База плана и дифф-гейтов: **`9b111bf`**
(HEAD ветки на начало этапа 12; этапы 1–11 приняты, этап 9 и этап 11
смержены). Спека: [`../spec.md`](../spec.md). Черновик:
[`../draft.md`](../draft.md). Образец формата и глубины:
[`../stage-11/plan.md`](../stage-11/plan.md). Статус: план на ревью.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Что не делается](#2-что-не-делается)
3. [Исходное состояние на 9b111bf и расхождения](#3-исходное-состояние-на-9b111bf-и-расхождения)
4. [Контрактные решения](#4-контрактные-решения)
5. [Спека → задача](#5-спека--задача)
6. [Задачи](#6-задачи)
7. [Порядок и параллельность](#7-порядок-и-параллельность)
8. [Риски](#8-риски)
9. [Откат](#9-откат)
10. [Телеметрия](#10-телеметрия)
11. [Гейты](#11-гейты)
12. [Непроверенное](#12-непроверенное)
13. [Самопроверка](#13-самопроверка)

## Чек-лист работы над планом

- [x] Создан каркас файла (шапка, состав задач, пустые разделы)
- [x] Прочитаны правила: `AGENTS.base.md`, `TASKS.md` (§5–§7), `REVIEW.md`
      (§3–§4), проектный `AGENTS.md` worktree
- [x] Прочитана спека целиком (§6.1–§6.3, §7), `draft.md` (решения и
      вопрос 12)
- [x] Прочитаны канон `arch/etcdnode/10-etcd-auth.md`,
      `processes/g-etcd-auth.md`, `00-etcd-contract.md`, `01-agent.md` (в
      объёме контракта auth/seed) и передачи этапам 10–12 из планов
      предыдущих этапов
- [x] Изучено фактическое состояние фикстур и тестов на `9b111bf`
- [x] Задачи 0–3, порядок и параллельность, риски, гейты, самопроверка

## 1. Цель и границы этапа

### 1.1. Цель

Реализовать формулировку спеки §7, этап 12 (`spec.md:439–442`):
«**Харнесс в роли seed.** Харнесс исполняет функцию seed (auth etcd,
учётка, все ключи конфигурации); обновление фикстур. [→ 3–7]» и раскрывающий
её §6.1 спеки (`spec.md:338–352`):

- интеграционные тесты не проходят полный стартовый флоу (стартовая панель →
  seed);
- тестовый харнесс **исполняет функцию seed-контейнера и задаёт все
  параметры**: создаёт учётную запись `root` с заданным тестовым паролем,
  включает аутентификацию etcd, записывает все ключи конфигурации
  (`/settings/**`, `/etcd/config`, TLS-материал), минуя стартовую панель и
  настоящий seed;
- фикстуры больше не подключаются к etcd «без пароля»: харнесс сам поднимает
  etcd с аутентификацией и выдаёт агентам тестовый пароль;
- тестовый пароль живёт только в харнессе и в памяти тестируемых агентов;
- правила тестов (динамические порты, полная зачистка, телеметрия, отсутствие
  скипов) сохраняются.

Что уже есть на `9b111bf` и что входит в этап 12:

1. **Канон до кода (задача 0).** В `arch/etcdnode/10-etcd-auth.md` §3
   строка таблицы «тестовый харнесс» (`:52`) всё ещё содержит временную
   оговорку «харнесс с auth — этап 3; полная роль seed (все ключи
   конфигурации через харнесс) — этап 12». Этап 12 заменяет её итоговым
   контрактом харнесса (роль seed: учётка `root` → включение auth → все ключи
   конфигурации; тестовый пароль — только в харнессе и памяти агентов).
2. **Фикстура AdminPanel-интеграции (задача 1).**
   `EtcdContainerFixture` поднимает etcd v3.5.21 **без auth**, её `_gateway`
   и `NewGateway()` работают **без кредов**, все ключи конфигурации
   (`/etcd/config`, `/settings/**`, `/workers/api_tls/**`) пишутся без
   аутентификации. Задача 1 переводит фикстуру в роль seed: `root` +
   тестовый пароль → включение auth → запись тех же ключей конфигурации
   credentialed-шлюзом; существующие интерфейсы (`PutAsync`,
   `DeleteKeyAsync`, `NewGateway`, `PanelFactory`, `EnsureRefreshedAsync`,
   `Keys`, `Password`, сертификаты) сохраняются; добавляется regression-тест,
   что анонимный запрос к etcd отклонён, а credentialed-шлюз работает.
3. **Фикстуры EtcdNode-интеграции (задача 2).** На `9b111bf` четыре
   агентные фикстуры и `EtcdMembershipEnvironment` уже включают auth,
   заводят `root`, раздают пароль и (там, где нужно) пишут `/settings/**` +
   `/workers/api_tls/etcdnode` (этап 3, задача 9). Остались два исключения:
   `EtcdMembershipEnvironment` имеет `internal`-конструктор с
   `enableAuth: false` (используется `EtcdApiFixture`), а `EtcdNodeApiFactory`
   и `EtcdApiTests` создают шлюз **без кредов**. Задача 2 убирает
   `enableAuth`-режим (auth включается всегда), переводит `EtcdApiFixture`
   на auth-enabled etcd, выдаёт кредам WAF-шлюз и racing-шлюз, обновляет
   устаревшие комментарии и добавляет regression-тест харнесса для
   `EtcdApiFixture`.
4. **Гейты, зачистка и отчёт (задача 3).** Release-сборка, 7 юнит-серий,
   `DataCluster.E2ePrepare` (три образа), интеграционные серии
   `AdminPanel.IntegrationTests` и `EtcdNode.IntegrationTests` на свежем
   Release; полные логи в `/tmp/datacluster-stage12-checks/`; проверка границ
   диффа, зачистки/телеметрии, бюджетов, скипов, секретов, TODO.

### 1.2. Критерий готовности этапа

Этап принят, когда одновременно:

1. Задача 0 выполнена первой: изменён только
   `arch/etcdnode/10-etcd-auth.md` §3; grep-гейты задачи 0 зелёные
   (`этап 12`/`этап 3`/`харнесс с auth` в каноне отсутствуют; строка
   «тестовый харнесс | харнесс (роль seed)» и фраза «все ключи конфигурации»
   присутствуют).
2. `EtcdContainerFixture` поднимает etcd, создаёт `root` с тестовым паролем,
   включает auth **до** записи ключей конфигурации; `_gateway` и
   `NewGateway()` используют креды; в etcd записаны все ключи `SeedAsync`
   (16 ключей, как на базе); анонимный `RangeAsync` отклоняется auth-ошибкой
   (`EtcdHttpException.IsAuthError`), credentialed-шлюз читает `/etcd/config`.
3. В `src/tests/DataCluster.EtcdNode.IntegrationTests` нет `enableAuth`
   (флаг и `internal`-конструктор удалены); `EtcdMembershipEnvironment`
   включает auth безусловно в `InitializeAsync` и `ResetSeedAsync`;
   `EtcdApiFixture` использует auth-enabled etcd; `EtcdNodeApiFactory`
   передаёт `EtcdGateway` креды `root` + `EtcdRootPassword`
   (по умолчанию `EtcdMembershipEnvironment.TestPassword`); `EtcdApiTests`
   racing-шлюз обёрнут вокруг `env.Gateway` с кредами.
4. Regression-тесты харнесса зелёные: `SeedHarnessIntegrationTests` в
   AdminPanel-интеграции и `HarnessSeedTests` в EtcdNode-интеграции
   (анонимный запрос отклонён, credentialed работает).
5. Счётчики: юнит-серии без изменений — `Shared.Etcd 126`,
   `EtcdNode 511`, `Shared.Core 70`, `Shared.Docker 85`, `Shared.Metrics 28`,
   `AdminPanel 160`, `StartupPanel 154` (0 failed / 0 skipped);
   `AdminPanel.IntegrationTests` — **11 passed / 0 failed / 0 skipped**
   (база 10 + 1 `[Fact]`); `EtcdNode.IntegrationTests` — **94 passed / 0 failed
   / 0 skipped** (база 93 + 1 `[Fact]`).
6. Гейт §11 пройден на свежем Release: сборка `src/DataCluster.slnx` 0/0 →
   7 юнит-серий `--no-build` → `DataCluster.E2ePrepare` (три образа) →
   интеграционные серии `--no-build` отдельными командами, env-префикс при
   команде, полные логи в файлы, телеметрия/зачистка, скипов нет.
7. Границы диффа: ровно 8 путей §11.1 (база `9b111bf`: 1 `arch/` + 2 новых
   тестовых файла + 5 изменённых тестовых файлов; production-код, `deploy/`,
   `docker/`, `frontend/`, юнит-тесты и чужие этапы не меняются).
8. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Что не делается

- **Не меняется production-код**: `src/DataCluster.EtcdNode.*`,
  `src/DataCluster.AdminPanel.*`, `src/DataCluster.StartupPanel.*`,
  `src/DataCluster.Shared.*` — ни одного изменения. Этап 12 — канон и
  тестовые фикстуры.
- **Не меняются** `deploy/**`, `docker/**`, `frontend/**`,
  `Directory.Packages.props`, `Directory.Build.props`, проектные `.csproj`
  (ссылка `DataCluster.AdminPanel.IntegrationTests` на
  `DataCluster.Shared.Etcd` нужна харнессу: сам харнесс ходит в etcd с
  кредами `root`; удалять её нельзя).
- **Не меняются** `docs/superpowers/2026-12-20-etcd-gateway/spec.md`,
  `draft.md`, планы/ревью других этапов. Документы этапа — только
  `stage-12/` (`plan.md` пишет планировщик, `review.md` — ревьюер,
  `task-*-report.md` — по указанию лида).
- **Не добавляются** новые фикстуры, новые численные бюджеты/таймауты, новые
  ключи etcd, новые тестовые проекты, общий test-harness-проект, P/Invoke.
  Все фикстуры сохраняют существующие бюджеты ожидания старта (например,
  `EtcdMembershipEnvironment.WaitReadyAsync` — 30 попыток × (проба с таймаутом
  3 с + пауза 1 с), худший случай ≈120 с по комментарию кода; новых таймеров
  и численных изменений нет).
- **Не переделываются** уже auth-enabled фикстуры этапа 3:
  - `EtcdNodeEnvironment` — намеренно env-контур без `/settings/**` и
    `/workers/api_tls/etcdnode`: тест `ApiMtlsEveryNodeTests`
    (`src/tests/DataCluster.EtcdNode.IntegrationTests/ApiMtlsEveryNodeTests.cs:25`)
    ассертит `"source":"env-fallback"` с пояснением «contour has no
    /settings/** keys — env fallback», а `KeyUnificationTests.cs:60–65`
    ассертит отсутствие `/workers/api_tls/etcdnode` («the contour uses env TLS
    fallback until the panel writes the managed style key»); посев этих
    ключей туда сломал бы зафиксированные сценарии и не требуется спекой
    (харнесс уже включает auth и раздаёт пароль; ключи конфигурации сидят
    фикстуры, которым они нужны);
  - `EtcdNodeLiveLeaderEnvironment` — уже пишет `/settings/**` +
    `/workers/api_tls/etcdnode`, включает auth и раздаёт пароль; новые ключи
    не нужны;
  - `EtcdNodeServicesEnvironment` — уже пишет `/settings/**` +
    `/workers/api_tls/etcdnode` (`SeedSettingsAsync`), включает auth и раздаёт
    пароль;
  - `EtcdSettingsEnvironment` (`SettingsFromEtcdTests.cs`) — уже пишет
    `/settings/**` + `/workers/api_tls/etcdnode`, включает auth после
    готовности API (сценарий «узел читает `/settings/**` до auth» — предмет
    теста) и раздаёт пароль.
- **`EtcdMembershipEnvironment` не получает предпосева ключей конфигурации**:
  это риг «голого etcd» для тестов состава/member-API и
  `SeedBootstrapIntegrationTests`, где запись отсутствующих ключей
  (`/settings/**`, `/etcd/config`, TLS) — сам сценарий
  (`SeedBootstrapProcess.WriteMissingAsync`). Харнесс здесь по-прежнему
  только включает auth/учётку `root`; посев ключей сломал бы проверку
  «bootstrap пишет отсутствующие ключи». После задачи 2 auth включается
  безусловно (включая WAF-хост).
- **Не реализуются покрытия §6.2 спеки целиком** (бутстрап временного CA,
  раздача пароля managed-узлам, discovery/polling панели, кластерные
  метаданные и т.д.) — это этап 13. Этап 12 добавляет только две
  regression-проверки самого харнесса (анонимный запрос отклонён,
  credentialed работает).
- **Не трогается** предсуществующий untracked `src/.idea/`, коммиты делает
  лид; исполнители задачи коммиты не делают.

## 3. Исходное состояние на 9b111bf и расхождения

### 3.1. Что уже есть (подтверждено чтением на `9b111bf`)

**Канон:**

- `arch/etcdnode/10-etcd-auth.md:44–53` §3 «Источники и доставка пароля» —
  таблица ролей; строка `:52`:
  `| тестовый харнесс | харнесс | напрямую в etcd | харнесс с auth — этап 3; полная роль seed (все ключи конфигурации через харнесс) — этап 12 |`.
- `arch/etcdnode/10-etcd-auth.md:54–66` — правила доставки; `§6` `:106–115` —
  создание учётки ДО включения auth (важно для харнесса).
- `arch/etcdnode/10-etcd-auth.md:30–35` — maintenance status
  (`POST /v3/maintenance/status`) не требует auth; `WaitReadyAsync` фикстур
  может использовать его без кредов.
- `arch/etcdnode/processes/g-etcd-auth.md` §3–§4 — автомат бутстрапа seed;
  `arch/etcdnode/00-etcd-contract.md:28–45` — ключи `/etcd/**`,
  `/settings/**`, `/workers/api_tls/**`; `01-agent.md` §3 — env-конфигурация.

**Фикстуры на `9b111bf`:**

| Фикстура | Где | Auth/учётка | Ключи конфигурации | Расхождение этапа 12 |
|---|---|---|---|---|
| `EtcdContainerFixture` (AdminPanel IT) | `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs` | **нет**: etcd без auth, `_gateway` без кредов | `SeedAsync` `:178–213` пишет 16 ключей (`/etcd/config`, `/etcd/nodes/*`, `/etcd/api/etcd-node-1`, `/etcd/snapshots`, `/workers/api_tls/etcdnode`, `/workers/api_tls/clients/adminpanel`, `/settings/adminpanel/auth/passwordHash`, `/settings/adminpanel/tls/cert`, `/settings/adminpanel/tls/key`, `/settings/docker/network`, `/settings/services/adminpanel/api-client`) | **есть:** нет auth/root/кредов; всё пишется/читается анонимно |
| `EtcdMembershipEnvironment` | `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs` | по умолчанию auth+root+пароль (`:65`, `:114–122`); **есть** `internal EtcdMembershipEnvironment(bool enableAuth)` `:71` и поле `_enableAuth` `:59`; при `false` auth не включается (`:107–108`, `:213–214`) | нет (риг для состава/bootstrap; ключи сидят сценарии) | **есть:** `enableAuth:false` для WAF-хоста делает etcd «голым» |
| `EtcdApiFixture` (WAF API) | `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs:118–138` | `Env = new(enableAuth: false)` `:123` — etcd без auth | нет | **есть:** должен быть auth-enabled; WAF-хосты и шлюзы без кредов |
| `EtcdNodeApiFactory` / `LocalhostRewritingGateway` | `.../Api/EtcdNodeApiFactory.cs:17–39` | — | — | **есть:** `new EtcdGateway(new HttpClient ..., no credentials)` `:33–35` |
| `EtcdApiTests.PutConfig_RmwRace_503` | `.../Api/EtcdApiTests.cs:99–123` | — | — | **есть:** `new EtcdGateway(new HttpClient ..., no credentials)` `:113` в `RacingGetGateway` |
| `EtcdNodeEnvironment` | `.../EtcdNodeEnvironment.cs` | auth+root+пароль `:264–320`; gateway с кредами `:88–90` | `/settings/**` намеренно нет (`ApiMtlsEveryNodeTests.cs:25` ждёт `env-fallback`) | расхождения нет — не трогается |
| `EtcdNodeLiveLeaderEnvironment` | `.../EtcdNodeLiveLeaderEnvironment.cs` | auth+root+пароль `:241–249,256–290` (вызовы в `InitializeAsync :234–235`) | `SeedContourSettingsAsync` — `/settings/**` + `/workers/api_tls/etcdnode` | расхождения нет — не трогается |
| `EtcdNodeServicesEnvironment` | `.../Services/EtcdNodeServicesEnvironment.cs` | auth+root+пароль | `SeedSettingsAsync` — `/settings/**` + `/workers/api_tls/etcdnode` | расхождения нет — не трогается |
| `EtcdSettingsEnvironment` (`SettingsFromEtcdTests.cs`) | `.../SettingsFromEtcdTests.cs` | auth+root+пароль после API ready | `SeedSettingsAsync` — `/settings/**` + `/workers/api_tls/etcdnode` | расхождения нет — не трогается |
| Остальные интеграционные/юнит-тесты | `src/tests/**` | `new EtcdGateway` с кредами либо fake `EtcdGateway` | — | по grep `new EtcdGateway` без кредов только перечисленные выше; `Shared.Etcd.UnitTests` — фейковый HTTP-хендлер |

**Тесты и счётчики на базе (из принятого отчёта stage-9 task-4,
объединённый HEAD `9b111bf`, подтверждено чтением тестов):**

- `DataCluster.AdminPanel.IntegrationTests` — **10** кейсов (10 `[Fact]`):
  Auth 1, ApiGuard 1, AdminPanelApi 1, CertChecks 1, Discovery 2,
  EtcdSnapshot 1, Healthz 1, Https 1, WorkerApi 1.
- `DataCluster.EtcdNode.IntegrationTests` — **93** кейса (18 классов/файлов
  с `[Fact]`/`[Theory]`; фактические счётчики stage-9: `Passed: 93`).
- Юнит-серии: `Shared.Etcd.UnitTests` 126, `EtcdNode.UnitTests` 511,
  `Shared.Core.UnitTests` 70, `Shared.Docker.UnitTests` 85,
  `Shared.Metrics.UnitTests` 28, `AdminPanel.UnitTests` 160,
  `StartupPanel.UnitTests` 154. Этап 12 их не меняет.

### 3.2. Расхождения, которые закрывает план

1. **`arch/etcdnode/10-etcd-auth.md:52`** — временная оговорка про этапы
   3/12 вместо итогового контракта харнесса.
2. **`EtcdContainerFixture`** — etcd без auth, gateway без кредов; нарушает
   §6.1 («фикстуры больше не подключаются к etcd «без пароля»»).
3. **`EtcdMembershipEnvironment`** — `enableAuth:false`-режим и
   `internal`-конструктор; нарушает §6.1 (в тестах остаётся etcd без
   пароля).
4. **`EtcdNodeApiFactory` / `EtcdApiTests`** — WAF-шлюзы без кредов; после
   перевода фикстуры на auth они получат auth-ошибку и 503 вместо
   выполнения операций.
5. **Устаревшие комментарии** `DiscoveryEndpointTests.cs:9–10`,
   `EtcdMembershipEnvironment.cs:18–24,54–59,61–64,69–71`,
   `EtcdNodeApiFactory.cs:120–123` описывают «голый etcd»/`enableAuth:false`.

## 4. Контрактные решения

### 4.1. Харнесс в роли seed (единый алгоритм фикстуры)

Для каждой фикстуры, поднимающей etcd (или риг с etcd), харнесс:

1. Поднимает etcd-контейнер (или контейнер узла с etcd) с динамическими
   портами и GUID/RunTag-именами — как на базе, без изменений изоляции.
2. Дожидается готовности etcd существующим ожиданием (maintenance status
   без auth — канон `10` §2; бюджеты не меняются).
3. Создаёт учётную запись `root` с **тестовым паролем харнесса** и роль
   `root`, **до** включения auth (`AuthUserAddAsync` →
   `AuthUserGrantRoleAsync` → `AuthEnableAsync`; канон `10` §6; идемпотентно).
4. Дальше все операции чтения/записи/удаления etcd ведёт шлюз с кредами
   (`EtcdCredentialStore` с `root` + тестовый пароль).
5. Пишет все ключи конфигурации, нужные сценарию фикстуры (для AdminPanel —
   полный `SeedAsync` из 16 ключей: `/etcd/config`, `/etcd/nodes/*`,
   `/etcd/api/*`, `/etcd/snapshots`, `/workers/api_tls/**`, `/settings/**`;
   для агентных фикстур — существующие `SeedSettingsAsync`/
   `SeedContourSettingsAsync`: `/settings/**` + `/workers/api_tls/etcdnode`),
   минуя стартовую панель и настоящий seed.
6. Там, где фикстура поднимает агентов, тот же тестовый пароль раздаётся
   агентам через `POST /api/etcd/password` по mTLS харнесс-сертом CN
   `etcdnode` (уже реализовано этапом 3; не переделывается).
7. Тестовый пароль — константа в коде фикстуры/харнесса; в логи, артефакты,
   ответы, env и на диск не пишется. Для AdminPanel-фикстуры агентов нет,
   но её `_gateway`/`NewGateway()` используют креды `root` + тестовый пароль.
8. Teardown — own-only: удаление/проверка ключей credentialed-шлюзом,
   снятие телеметрии до удаления, удаление своих контейнеров/томов/сети,
   ассерт чистоты — как на базе.

### 4.2. AdminPanel-фикстура (задача 1)

- Тестовый пароль etcd — `private const string EtcdTestPassword =
  "it-adminpanel-etcd-pw-4b7d92";` (отдельно от пароля входа панели
  `Password = "adminpw"`; не логируется).
- `CreateGateway()`:
  ```csharp
  private static EtcdGateway CreateGateway()
  {
      var credentials = new EtcdCredentialStore();
      credentials.Set("root", EtcdTestPassword);
      return new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(3) }, credentials);
  }
  ```
- `_gateway` создаётся `CreateGateway()`; `public EtcdGateway NewGateway() => CreateGateway();`
  (имя/сигнатура интерфейса сохранены; теперь шлюз с кредами — иначе после
  auth он не работает; тестов, ожидавших анонимный `NewGateway`, нет — grep
  по `AdminPanel.IntegrationTests` пуст).
- `InitializeAsync`: `await WaitReadyAsync(); await EnableAuthAsync(CancellationToken.None); await SeedAsync();`
  — auth до записи ключей.
- `EnableAuthAsync`: три вызова `_gateway.AuthUserAddAsync(Endpoint, "root",
  EtcdTestPassword, ct)`, `AuthUserGrantRoleAsync(Endpoint, "root", "root", ct)`,
  `AuthEnableAsync(Endpoint, ct)`; каждый `IsSuccess.Should().BeTrue(add.Error?.Message)`
  (как в фикстурах этапа 3).
- `WaitReadyAsync` остаётся без auth (maintenance status); `SeedAsync`,
  `PutAsync`, `DeleteKeyAsync`, `AssertOnlyWrittenKeysAsync` не меняют
  логику — идут credentialed-шлюзом.
- Новый тест `SeedHarnessIntegrationTests` (один `[Fact]`): анонимный
  `new EtcdGateway(http)` не может `RangeAsync(Endpoint, "/etcd/config")`
  (`IsSuccess == false`, `Error` — `EtcdHttpException`, `IsAuthError == true`);
  `fixture.NewGateway().RangeAsync(Endpoint, "/etcd/config")` успешен и
  содержит ключ `/etcd/config`.

### 4.3. EtcdNode-фикстуры (задача 2)

- `EtcdMembershipEnvironment`:
  - удалить `private readonly bool _enableAuth;` и `internal EtcdMembershipEnvironment(bool enableAuth)`;
  - оставить **единственный публичный конструктор без параметров** (требование
    xUnit к collection fixture), в нём те же `_network`, `_etcd` и `Gateway` с
    кредами;
  - в `InitializeAsync` и `ResetSeedAsync` вызывать `await EnableAuthAsync(ct);`
    безусловно;
  - `EnableAuthAsync` без изменений (root до auth; идемпотентно).
- `EtcdApiFixture`: `public EtcdMembershipEnvironment Env { get; } = new();`
  (auth-enabled по умолчанию; WAF-ключи и гейтвей получают креды).
- `EtcdNodeApiFactory`:
  - добавить `public string EtcdRootPassword { get; set; } = EtcdMembershipEnvironment.TestPassword;`
    (значение не логируется);
  - в `ConfigureWebHost` для `IEtcdGateway` создавать
    `EtcdCredentialStore` с `Set("root", EtcdRootPassword)` и передавать его в
    `new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) }, credentials)`
    внутри `LocalhostRewritingGateway` (декоратор рерайта не меняется).
- `EtcdApiTests.PutConfig_RmwRace_503`: внутренний шлюз —
  `env.Gateway` (уже с кредами `root` + `EtcdMembershipEnvironment.TestPassword`)
  в обёртке `LocalhostRewritingGateway`, затем `RacingGetGateway`:
  ```csharp
  new RacingGetGateway(new LocalhostRewritingGateway(
      env.Gateway,
      () => env.Endpoint))
  ```
  (вместо `new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) })`).
- Обновить только комментарии, ставшие ложными: `DiscoveryEndpointTests.cs:9–10`
  (etcd фикстуры теперь с auth), `EtcdMembershipEnvironment.cs:18–24,54–59,69–71`
  (auth безусловно), `EtcdNodeApiFactory.cs:120–123` (`EtcdApiFixture` —
  auth-enabled).
- Новый тест `Api/HarnessSeedTests.cs` (один `[Fact]`, коллекция
  `EtcdApiCollection` — делит фикстуру с остальными WAF-тестами): анонимный
  `new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(3) })`
  `RangeAsync(fx.Env.Endpoint, "/", ct)` → `IsSuccess == false`,
  `EtcdHttpException.IsAuthError == true`; `fx.Env.Gateway.RangeAsync(..., "/", ct)`
  → `IsSuccess == true`.
- `EtcdMembershipEnvironment` **не** получает посев `/settings/**`,
  `/etcd/config` или TLS-ключей: причина — §2 (bootstrap-тесты сами пишут
  ключи; риг — «голый etcd»). `EtcdNodeEnvironment` и остальные агентные
  фикстуры не меняются.

### 4.4. Принятые решения по неоднозначностям

1. **Порядок auth → ключи** в AdminPanel-фикстуре: спецификация §6.1
   перечисляет «root → auth → ключи»; фикстура следует этому порядку.
   В агентных фикстурах этапа 3 порядок «ключи → auth» сохранён намеренно:
   агенты стартуют в одном контейнере с etcd и сценарии (`SettingsFromEtcdTests`,
   `ApiMtlsEveryNodeTests`) зафиксировали это поведение; этап 12 их не
   переделывает.
2. **`NewGateway()` в AdminPanel-фикстуре** меняет поведение с анонимного на
   credentialed: после включения auth анонимный шлюз неработоспособен, а
   публичный контракт имени/сигнатуры сохраняется (см. §4.2).
3. **`EtcdRootPassword` в `EtcdNodeApiFactory`** — свойство со значением по
   умолчанию `EtcdMembershipEnvironment.TestPassword`: все существующие
   WAF-тесты используют эту константу; отдельный пароль не вводится.
4. **Новый тест для каждого проекта** — минимум для доказательства роли
   seed и защиты от отката на «голый etcd»; более широкие покрытия §6.2 —
   этап 13.

## 5. Спека → задача

| Пункт спеки | Что требуется | Задачи | Где проверяется |
|---|---|---|---|
| §6.1 (`spec.md:340–344`) | тесты не проходят стартовую панель/seed; харнесс исполняет роль seed: root с тестовым паролем, auth etcd, все ключи конфигурации (`/settings/**`, `/etcd/config`, TLS-материал) | 0, 1, 2 | Канон `10` §3; `EtcdContainerFixture.EnableAuthAsync` + `SeedAsync`; regression-тесты харнесса |
| §6.1 (`spec.md:348–350`) | фикстуры больше не подключаются к etcd без пароля; харнесс сам поднимает etcd с auth и выдаёт агентам тестовый пароль | 1, 2 | `EtcdContainerFixture` credentialed; `EtcdMembershipEnvironment` безусловный auth; `EtcdApiFixture` auth; `EtcdNodeApiFactory`/`EtcdApiTests` креды; grep `enableAuth` пуст |
| §6.1 (`spec.md:350`) | тестовый пароль только в харнессе и памяти агентов | 1, 2 | Константы фикстур, без логов/ответов/env; тестовые файлы не логируют пароль |
| §6.1 (`spec.md:351–352`) | правила тестов (динамические порты, зачистка, телеметрия, отсутствие скипов) сохраняются | 1, 2, 3 | Фикстуры не меняют порты/именование/teardown; гейты §11 (зачистка/телеметрия/`Skipped: 0`) |
| §6.2 «Аутентификация etcd» (`spec.md:356–357`) | запрос без кредов отклоняется; агент/шлюз с валидным паролем работает | 1, 2 (частично) | `SeedHarnessIntegrationTests`, `HarnessSeedTests`: анонимный `EtcdHttpException.IsAuthError`, credentialed range успешен; полная приёмка — этап 13 |
| §6.2 прочие покрытия (`spec.md:358–371`) | бутстрап, секции/CN, discovery, keys панели, политика перезапуска | — | вне этапа 12 (этап 13; существующие тесты этапов 3–11 остаются регрессией 94/11) |
| §6.3 (`spec.md:375–380`) | юнит-серии, `E2ePrepare`, интеграционные серии, приёмочный прогон панели | 3 (гейты), приёмка — этап 13 | §11; счётчики 126/511/70/85/28/160/154 и 11/94 |
| §7 этап 12 (`spec.md:441–442`) | харнесс в роли seed; обновление фикстур | 0, 1, 2 | Канон + фикстуры + regression-тесты |
| §7 зависимости (`spec.md:442,456`) | этап 12 после этапов 3–7 (агент/шлюз уже готовы) | — | Код этапов 3–7 на `9b111bf` принят; этап 12 production-код не меняет |

## 6. Задачи

Порядок: **0 → (1 ∥ 2) → 3**. Строки — по базе `9b111bf`; для файлов,
изменённых предыдущими шагами задачи, указаны текстовые якоря. Каждая задача
исполняется своим субагентом; коммиты делает лид (исполнители коммиты не
делают). Правки после ревью — точечные, тем же автором плана.

### Задача 0 — Канон `arch/etcdnode/10-etcd-auth.md`: харнесс исполняет роль seed (первой)

**Цель:** до любых правок `src/**` заменить временную оговорку о харнессе в
таблице §3 итоговым контрактом роли seed (spec-first).

**Файлы (единственный изменяемый):**
- `arch/etcdnode/10-etcd-auth.md` §3, строка таблицы `:52`.

**Не менять:** остальные строки/разделы `10-etcd-auth.md`,
`arch/etcdnode/**`, `arch/adminpanel/**`, `arch/startup-panel/**`,
`docs/**/spec.md`, `draft.md`, планы других этапов, любой `src/**`,
`deploy/**`, `docker/**`, `frontend/**`.

**Точный состав изменений:**

1. `arch/etcdnode/10-etcd-auth.md:52` заменить строку
   ```
   | тестовый харнесс | харнесс | напрямую в etcd | харнесс с auth — этап 3; полная роль seed (все ключи конфигурации через харнесс) — этап 12 |
   ```
   на
   ```
   | тестовый харнесс | харнесс (роль seed) | напрямую в etcd (root + тестовый пароль) | старт тестового etcd: учётка `root` → включение auth → все ключи конфигурации (`/settings/**`, `/etcd/config`, TLS-материал `/workers/api_tls/**`); тестовый пароль — только в харнессе и памяти тестируемых агентов |
   ```
   Формулировка не вводит новых рантайм-состояний/ключей/бюджетов: это
   тестовый путь §6.1 спеки; `10-etcd-auth.md` §2/§6 остаются неизменны.
2. Иных упоминаний этапа 12/харнесса в `arch/` нет: проверено
   `grep -rn 'этап 12\|этап 3\|харнесс' arch` на `9b111bf` — единственная
   строка `arch/etcdnode/10-etcd-auth.md:52`. Если при исполнении найдётся
   ещё одна — согласовать с лидом, спеку не править.

**TDD-фазы (проверки канона):**
- Красная (до правки):
  `grep -n 'этап 12\|харнесс с auth — этап 3' arch/etcdnode/10-etcd-auth.md`
  — 1 строка (есть); `grep -n 'харнесс (роль seed)' arch/etcdnode/10-etcd-auth.md`
  — пусто (exit 1); `grep -n 'все ключи конфигурации' arch/etcdnode/10-etcd-auth.md`
  — 1 строка (в старой формулировке есть слово «все ключи конфигурации»;
  после правки фраза должна остаться в целевой строке — проверка по
  совокупности с `харнесс (роль seed)`).
- Зелёная (после правки):
  `grep -n 'этап 12\|харнесс с auth' arch/etcdnode/10-etcd-auth.md` — пусто;
  `grep -n '| тестовый харнесс | харнесс (роль seed) | напрямую в etcd (root + тестовый пароль) |' arch/etcdnode/10-etcd-auth.md`
  — 1 строка; `grep -n 'все ключи конфигурации' arch/etcdnode/10-etcd-auth.md`
  — 1 строка; `git diff --name-only 9b111bf -- arch/` — только
  `arch/etcdnode/10-etcd-auth.md`; `git diff --check` — пусто.

**Критерий готовности/провала:** готово — одна строка таблицы заменена,
grep-гейты зелёные, ссылки/иерархия не нарушены; провал — правка вне
`10-etcd-auth.md`, изменение спеки/других `arch/`-файлов, осталась оговорка
«этап 12».

**Коммит (после ревью задачи, делает лид):**
`Этап 12, задача 0: канон — харнесс исполняет роль seed (10-etcd-auth.md §3)`

### Задача 1 — AdminPanel-интеграция: `EtcdContainerFixture` в роли seed и regression-тест

**Цель:** перевести `EtcdContainerFixture` на харнесс-роль seed: `root` +
тестовый пароль, включение auth, запись всех 16 ключей конфигурации
credentialed-шлюзом; сохранить интерфейсы фикстуры; доказать тестом, что
анонимный запрос отклонён, credentialed работает.

**Файлы (единственные изменяемые):**
- изменить `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs`
  (поля `:23–57`, `_gateway :26`, `NewGateway :124`, `InitializeAsync :95–106`,
  добавить `EnableAuthAsync` перед `SeedAsync :178`);
- создать `src/tests/DataCluster.AdminPanel.IntegrationTests/SeedHarnessIntegrationTests.cs`
  (1 `[Fact]`).

**Не менять:** `AdminPanel.IntegrationTests.csproj` (глобальные using уже
включают `DataCluster.Shared.Etcd.Client` и `DataCluster.Shared.Core`),
`FakeAdminPanelBackend.cs`, `FakeEtcdNodeAgent.cs`, `PanelApiTestKit.cs`,
`TestPki.cs`, существующие тестовые классы, `Directory.Packages.props`,
production `src/**`.

**Точный состав изменений:**

1. `EtcdContainerFixture.cs`:
   - в поля/константы добавить
     ```csharp
     private const string EtcdTestPassword = "it-adminpanel-etcd-pw-4b7d92";
     ```
     рядом с `_gateway :26`:
     ```csharp
     private readonly EtcdGateway _gateway = CreateGateway();
     ```
     (удалить старый `new HttpClient { Timeout = TimeSpan.FromSeconds(3) }` без
     кредов);
   - заменить `NewGateway()` `:124` на
     ```csharp
     public EtcdGateway NewGateway() => CreateGateway();
     ```
     и добавить `CreateGateway()`:
     ```csharp
     private static EtcdGateway CreateGateway()
     {
         var credentials = new EtcdCredentialStore();
         credentials.Set("root", EtcdTestPassword);
         return new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(3) }, credentials);
     }
     ```
   - `InitializeAsync` `:102–105`:
     ```csharp
     sw.Restart();
     await WaitReadyAsync();
     await EnableAuthAsync(CancellationToken.None);
     await SeedAsync();
     Phase("etcd seed", sw);
     ```
   - добавить перед `SeedAsync`:
     ```csharp
     // Харнесс в роли seed (спека §6.1): root с тестовым паролем, роль root
     // ДО включения auth (10-etcd-auth.md §6), затем все ключи конфигурации.
     private async Task EnableAuthAsync(CancellationToken ct)
     {
         var add = await _gateway.AuthUserAddAsync(Endpoint, "root", EtcdTestPassword, ct);
         add.IsSuccess.Should().BeTrue(add.Error?.Message);
         var grant = await _gateway.AuthUserGrantRoleAsync(Endpoint, "root", "root", ct);
         grant.IsSuccess.Should().BeTrue(grant.Error?.Message);
         var enable = await _gateway.AuthEnableAsync(Endpoint, ct);
         enable.IsSuccess.Should().BeTrue(enable.Error?.Message);
     }
     ```
   - `PutAsync`/`DeleteKeyAsync`/`AssertOnlyWrittenKeysAsync`/`DisposeAsync`
     не меняют логику: они уже используют `_gateway`, теперь с кредами;
     `WaitReadyAsync` оставить raw maintenance status (без auth — канон
     `10` §2); `SeedAsync` не менять (16 ключей, те же значения).
   - Обновить XML-комментарий класса `:17–22`: etcd поднимается харнессом в
     роли seed (auth до записи ключей); иначе текст противоречит поведению.
2. Создать `SeedHarnessIntegrationTests.cs`:
   ```csharp
   namespace DataCluster.AdminPanel.IntegrationTests;

   // Харнесс в роли seed (спека §6.1): etcd поднят с аутентификацией;
   // анонимный запрос отклоняется, credentialed-шлюз читает ключи.
   public sealed class SeedHarnessIntegrationTests(EtcdContainerFixture fixture)
       : IClassFixture<EtcdContainerFixture>
   {
       [Fact]
       public async Task HarnessSeed_EnablesAuth_AnonymousRejected_CredentialsAccepted()
       {
           try
           {
               var ct = TestContext.Current.CancellationToken;
               using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
               var anonymous = new EtcdGateway(http);
               var denied = await anonymous.RangeAsync(fixture.Endpoint, "/etcd/config", ct);
               denied.IsSuccess.Should().BeFalse("etcd requires credentials after the harness seed");
               denied.Error.Should().BeOfType<EtcdHttpException>()
                   .Which.IsAuthError.Should().BeTrue();

               var allowed = await fixture.NewGateway().RangeAsync(fixture.Endpoint, "/etcd/config", ct);
               allowed.IsSuccess.Should().BeTrue(allowed.Error?.Message);
               allowed.Value.Should().Contain(kv => kv.Key == "/etcd/config");
           }
           catch
           {
               fixture.MarkFailed();
               throw;
           }
       }
   }
   ```
   Глобальные using проекта уже дают `FluentAssertions`, `Xunit`,
   `DataCluster.Shared.Core`, `DataCluster.Shared.Etcd.Client`; новых using
   нет. Fixture-класс `IClassFixture<EtcdContainerFixture>` даёт свой etcd
   контейнер (ещё один `dcadm-*` на серию; teardown — существующий).
   `try/catch` с `fixture.MarkFailed()` обязателен по образцу всех 7
   существующих классов (`AuthIntegrationTests.cs:12–51` и др.): иначе упавший
   сценарий (включая штатную красную фазу) пойдёт по успешной ветке
   `DisposeAsync`, запишет `reason.txt=success` и удалит контейнер вместо
   сохранения артефактов для разбора.
3. **Не добавлять** новых бюджетов/таймеров; `HttpClient` 3 с — тот же
   таймаут, что у существующего `_gateway` фикстуры.

**TDD-фазы:**
- Красная (шаг 2, до шага 1): собрать тестовый проект и выполнить
  `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~SeedHarnessIntegrationTests"`
  (с env-префиксом §11.0, в фоне, лог
  `/tmp/datacluster-stage12-checks/task1-red.log`). Ожидается: 1 failed,
  причина — `Expected denied.IsSuccess to be False, but found True`:
  на базе auth etcd выключен, анонимный `RangeAsync` успешен. Падение
  красной фазы по `MarkFailed` сохраняет свой контейнер и артефакты
  `reason.txt=failed`; после фиксации причины (до перехода к зелёной фазе)
  удалить только свой контейнер по `README-cleanup.txt` в его артефактах,
  чужие контейнеры/артефакты не трогать.
- Зелёная (после шага 1): **отдельной командой пересобрать** тестовый проект
  (env-префикс §11.0, фон, полный лог):
  `dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release > /tmp/datacluster-stage12-checks/task1-green-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage12-checks/task1-green-build.log`
  (ожидается `EXIT=0`, `0 ошибок`/`0 предупреждений`), затем тот же прогон
  `--no-build` — **1 passed / 0 failed / 0 skipped**, `EXIT=0`; `denied` —
  `EtcdHttpException` с `IsAuthError=true`; `allowed` содержит `/etcd/config`.
  Дополнительно прогнать весь проект `DataCluster.AdminPanel.IntegrationTests`
  (или это делает задача 3): ожидается **11 passed / 0 failed / 0 skipped**
  (10 существующих + новый `[Fact]`), `EXIT=0`; восстановить/зачистить свои
  ресурсы. Без пересборки `--no-build` запустит старую сборку, и зелёная
  фаза останется красной.

**Критерий готовности/провала:** готово — фикстура поднимает etcd с auth,
создаёт root до auth, пишет 16 ключей через credentialed-шлюз, новый тест
зелёный, интерфейсы `PutAsync`/`DeleteKeyAsync`/`NewGateway`/`PanelFactory`/
`EnsureRefreshedAsync`/`Keys`/`Password`/сертификаты сохранены, полная
серия 11/0/0; провал — auth включается после записи ключей, анонимный
`_gateway`/`NewGateway`, удалён/переименован существующий интерфейс,
добавлены бюджеты, тест не красный до правки.

**Коммит (после ревью задачи, делает лид):**
`Этап 12, задача 1: харнесс в роли seed в AdminPanel-интеграции — auth/креды EtcdContainerFixture и regression-тест`

### Задача 2 — EtcdNode-интеграция: auth-enabled `EtcdApiFixture`, креды WAF-шлюза, regression-тест

**Цель:** убрать `enableAuth:false`/«голый etcd» из `EtcdNode.IntegrationTests`;
включить auth в `EtcdMembershipEnvironment` безусловно; перевести
`EtcdApiFixture`/WAF-шлюзы (`EtcdNodeApiFactory`, `EtcdApiTests` racing) на
креды `root` + тестовый пароль; доказать тестом харнесс-роль seed.

**Файлы (единственные изменяемые/создаваемые):**
- изменить `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs`
  (комментарий `:18–24`, поле/конструкторы `:54–97`, `InitializeAsync :107–108`,
  `ResetSeedAsync :213–214`);
- изменить `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs`
  (`:17–39` — `EtcdNodeApiFactory`; `:50–115` — `LocalhostRewritingGateway`, не
  меняется; `:117–138` — `EtcdApiFixture`, комментарии `:120–123`);
- изменить `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs`
  (`:108–115`, конкретно шлюз `:113`);
- изменить `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs`
  — только комментарий `:9–10`;
- создать `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/HarnessSeedTests.cs`
  (1 `[Fact]`).

**Не менять:** `EtcdNodeEnvironment.cs`, `EtcdNodeLiveLeaderEnvironment.cs`,
`Services/EtcdNodeServicesEnvironment.cs`, `SettingsFromEtcdTests.cs`
(они уже auth-enabled и с кредами; см. §2), `MemberApiBehaviorTests.cs`,
`MembershipProcessTests.cs` (кроме компиляционного эффекта удаления
`enableAuth` — его использует только `EtcdApiFixture`), `EtcdNode.UnitTests/**`,
production `src/**`, `.csproj`.

**Точный состав изменений:**

1. `Docker/EtcdMembershipEnvironment.cs`:
   - заменить комментарий `:18–24` о «голом etcd (WAF-хост EtcdApiFixture) —
     enableAuth:false» на: харнесс в роли seed включает auth риг-etcd всегда
     (учётка root ДО auth, роль root, enable; Gateway с кредами;
     `ResetSeedAsync` заново включает auth тем же паролем); WAF-хост
     `EtcdApiFixture` получает auth-enabled etcd, его шлюз — те же креды;
   - удалить `private readonly bool _enableAuth;` и комментарии `:54–59`;
   - переписать комментарий `:61–64` о публичном конструкторе без параметров:
     оставить только требование xUnit к collection fixture (публичный
     конструктор без параметров; активация рефлексией) **без слова
     `enableAuth`** — строка «unresolved constructor arguments: Boolean
     enableAuth» удаляется вместе с внутренним bool-конструктором;
   - удалить `public EtcdMembershipEnvironment() : this(enableAuth: true) { }`
     и `internal EtcdMembershipEnvironment(bool enableAuth)` `:65–97`;
     оставить **один** `public EtcdMembershipEnvironment()` с телом
     удалённого `internal`-конструктора (без `_enableAuth = enableAuth;`):
     тот же `_network = new NetworkBuilder()...; _etcd = new ContainerBuilder(...)...Build();`
     и `var credentials = new EtcdCredentialStore(); credentials.Set("root", TestPassword); Gateway = new EtcdGateway(_http, credentials);`;
   - `InitializeAsync :107–108`:
     ```csharp
     await WaitReadyAsync(ct);
     await EnableAuthAsync(ct);
     ```
   - `ResetSeedAsync :213–214`: то же `await EnableAuthAsync(ct);` без условия;
   - `EnableAuthAsync` не менять (три вызова с `Should().BeTrue(...)`).
2. `Api/EtcdNodeApiFactory.cs`:
   - в `EtcdNodeApiFactory` после `EtcdEndpoint` добавьте свойство:
     ```csharp
     // Пароль root тестового etcd (харнесс-роль seed): значение не логируется.
     public string EtcdRootPassword { get; set; } = EtcdMembershipEnvironment.TestPassword;
     ```
   - в `ConfigureWebHost` `:32–35` заменить регистрацию `IEtcdGateway` на:
     ```csharp
     services.RemoveAll<IEtcdGateway>();
     services.AddSingleton<IEtcdGateway>(_ =>
     {
         var credentials = new EtcdCredentialStore();
         credentials.Set("root", EtcdRootPassword);
         return new LocalhostRewritingGateway(
             new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) }, credentials),
             () => EtcdEndpoint);
     });
     ```
   - в `EtcdApiFixture` `:120–123` заменить комментарий/инициализацию:
     ```csharp
     // EtcdMembershipEnvironment поднимает etcd с auth (харнесс-роль seed):
     // WAF-хост и его шлюз ходят с кредами root (тот же тестовый пароль).
     public EtcdMembershipEnvironment Env { get; } = new();
     ```
     (оставшиеся `Factory`/`InitializeAsync`/`DisposeAsync` не меняются).
3. `Api/EtcdApiTests.cs` `:108–115`: в `services.AddSingleton<IEtcdGateway>(_ => ...)`
   заменить `new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) })`
   на `env.Gateway`:
   ```csharp
   services.RemoveAll<IEtcdGateway>();
   services.AddSingleton<IEtcdGateway>(_ =>
       new RacingGetGateway(new LocalhostRewritingGateway(
           env.Gateway,
           () => env.Endpoint)));
   ```
   (остальные `new EtcdNodeApiFactory { EtcdEndpoint = ... }` для мёртвого
   etcd используют новый `EtcdRootPassword` по умолчанию — это безопасно:
   endpoint недоступен, ожидаемые 503/202 не меняются).
4. `Api/DiscoveryEndpointTests.cs:9–10`: заменить обе строки согласованным
   комментарием без дублирования слова «фикстуры»:
   ```csharp
   // LocalhostRewritingGateway перенаправляет localhost:2379 на etcd
   // фикстуры (auth включён харнессом). Проверки: формат/порядок/необязательный thumbprint и отсечение
   ```
   (далее строки 11–13 без изменений).
5. Создать `Api/HarnessSeedTests.cs`:
   ```csharp
   using DataCluster.Shared.Etcd.Client;

   namespace DataCluster.EtcdNode.IntegrationTests.Api;

   // Харнесс в роли seed (спека §6.1): etcd фикстуры EtcdApiFixture поднят
   // с аутентификацией; анонимный запрос отклоняется, креды root работают.
   [Collection(EtcdApiCollection.Name)]
   public sealed class HarnessSeedTests(EtcdApiFixture fx)
   {
       [Fact]
       public async Task HarnessSeed_EnablesAuth_AnonymousRejected_CredentialsAccepted()
       {
           var ct = TestContext.Current.CancellationToken;
           using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
           var anonymous = new EtcdGateway(http);
           var denied = await anonymous.RangeAsync(fx.Env.Endpoint, "/", ct);
           denied.IsSuccess.Should().BeFalse("etcd requires credentials after the harness seed");
           denied.Error.Should().BeOfType<EtcdHttpException>()
               .Which.IsAuthError.Should().BeTrue();

           var allowed = await fx.Env.Gateway.RangeAsync(fx.Env.Endpoint, "/", ct);
           allowed.IsSuccess.Should().BeTrue(allowed.Error?.Message);
       }
   }
   ```
   `using DataCluster.Shared.Etcd.Client;` в проекте уже подключён глобально
   (`DataCluster.EtcdNode.IntegrationTests.csproj:31–32` — также
   `DataCluster.Shared.Core`); явный `using` в файле — допустимый дубль (как
   в `EtcdApiTests.cs:7`), можно не писать, компиляции не мешает.
6. **Не добавлять** новых ожиданий/таймаутов; `EtcdMembershipEnvironment`
   сохраняет `WaitReadyAsync` (maintenance status без auth) и все бюджеты.

**TDD-фазы:**
- Красная 1 (шаг 5, до любых правок шагов 1–3): собрать проект и выполнить
  `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~HarnessSeedTests"`
  (env-префикс §11.0, фон, лог
  `/tmp/datacluster-stage12-checks/task2-red1.log`). Ожидается: 1 failed —
  `Expected denied.IsSuccess to be False, but found True`: на базе
  `EtcdApiFixture` использует `enableAuth:false`, анонимный range успешен.
- Красная 2 (промежуточное состояние: `enableAuth`-ветка удалена и
  `EtcdApiFixture` переведён на `new()`, но креды в `EtcdNodeApiFactory` и
  racing-шлюз ещё не переданы): `EtcdApiTests.PutConfig_Valid_200`
  (или `AdminPanelClusterEndpointTests.Members_ReturnsLiveClusterMembers`)
  падает: WAF-шлюз без кредов получает auth-ошибку etcd → ответ 503 вместо
  200; после промежуточной правки **отдельно пересобрать** проект
  (env-префикс §11.0, в фоне, полный лог):
  `dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release > /tmp/datacluster-stage12-checks/task2-red2-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage12-checks/task2-red2-build.log`,
  затем команда `--no-build`:
  `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~EtcdApiTests.PutConfig_Valid_200"`
  (лог `/tmp/datacluster-stage12-checks/task2-red2.log`), ожидается
  `Expected response.StatusCode to be OK, but found ServiceUnavailable`.
  Это подтверждает необходимость передачи кредов в `EtcdNodeApiFactory` и
  racing-шлюз.
- Зелёная (после шагов 1–6): **отдельной командой пересобрать** тестовый
  проект (env-префикс §11.0, фон, лог):
  `dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release > /tmp/datacluster-stage12-checks/task2-green-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage12-checks/task2-green-build.log`
  (ожидается `EXIT=0`, `0 ошибок`/`0 предупреждений`), затем `--no-build`:
  фильтр `HarnessSeedTests` — 1 passed; фильтр по затронутым WAF-классам
  `FullyQualifiedName~EtcdApiTests|FullyQualifiedName~AdminPanelClusterEndpointTests|FullyQualifiedName~AdminPanelConfigEndpointTests|FullyQualifiedName~AdminPanelKeysEndpointTests|FullyQualifiedName~DiscoveryEndpointTests|FullyQualifiedName~HarnessSeedTests`
  — все passed, `EXIT=0`; полная серия этапа — задача 3:
  **94 passed / 0 failed / 0 skipped**.

**Критерий готовности/провала:** готово — `enableAuth` отсутствует в
`src/tests`, `EtcdMembershipEnvironment` всегда включает auth (Initialize и
ResetSeed), `EtcdApiFixture` auth-enabled, `EtcdNodeApiFactory` и racing-шлюз
используют креды, `HarnessSeedTests` зелёный, полная серия 94/0/0; провал —
остался `enableAuth:false`/анонимный шлюз в WAF-пути, изменены бюджеты или
агентные фикстуры вне задачи, `EtcdNodeEnvironment` получил `/settings/**`
(ломает `ApiMtlsEveryNodeTests`).

**Коммит (после ревью задачи, делает лид):**
`Этап 12, задача 2: EtcdNode-фикстуры — auth-enabled EtcdApiFixture и EtcdMembershipEnvironment, креды WAF-шлюза, regression-тест`

### Задача 3 — Гейты, зачистка, телеметрия, отчёт

**Цель:** выполнить гейт §11 на свежем Release, зафиксировать полные логи в
`/tmp/datacluster-stage12-checks/`, проверить границы диффа относительно
`9b111bf`, зачистку/телеметрию, бюджеты/скипы/секреты/TODO; код не менять
(кроме точечных исправлений ошибок исполнения — с отдельным разбором).

**Файлы:** только отчёт исполнителя (по указанию лида):
`docs/superpowers/2026-12-20-etcd-gateway/stage-12/task-3-report.md`; логи — в
`/tmp/datacluster-stage12-checks/` (в репозиторий не коммитить). План/ревью не
редактировать.

**Шаги:** выполнить §11 полностью: границы диффа, grep-гейты, Release-сборка,
7 юнит-серий, `DataCluster.E2ePrepare`, интеграционные серии AdminPanel (11)
и EtcdNode (94), телеметрия/зачистка, бюджеты/скипы/секреты/TODO. Любой
провал — разбор по логам; упавший тест не перезапускать без анализа;
нестабильный тест — отдельный пункт плана (вносит новый субагент по
указанию лида) и доклад лиду.

**Критерий готовности/провала:** готово — все ожидаемые счётчики/`EXIT=0`,
границы ровно 8 путей, production/deploy/docker/frontend/юнит-тесты не
затронуты, зачистка без остатков, отчёт полон; провал — несовпавший
счётчик/`EXIT!=0` без зафиксированной причины или изменённый файл вне
разрешённого диффа.

**Коммит (по указанию лида):**
`Этап 12, задача 3: гейты §11 зелёные — отчёт`

## 7. Порядок и параллельность

| Задача | Зависит от | Файлы (ключевые) | Параллельность |
|---|---|---|---|
| 0 Канон | — (первой) | `arch/etcdnode/10-etcd-auth.md` | строго первой (spec-first) |
| 1 AdminPanel-фикстура | 0 | `AdminPanel.IntegrationTests/EtcdContainerFixture.cs`, новый `SeedHarnessIntegrationTests.cs` | после 0; может идти параллельно с 2 (пересечений по файлам нет) |
| 2 EtcdNode-фикстуры | 0 | `Docker/EtcdMembershipEnvironment.cs`, `Api/EtcdNodeApiFactory.cs`, `Api/EtcdApiTests.cs`, `Api/DiscoveryEndpointTests.cs` (comment), новый `Api/HarnessSeedTests.cs` | после 0; параллельно с 1; на исполнении одновременно не более 2 задач |
| 3 Гейты/отчёт | 1, 2 | только `stage-12/task-3-report.md` + `/tmp` | последней, последовательно |

Правила исполнения: каждая задача — отдельный субагент, один заход, артефакт
в файл; тяжёлые прогоны (сборка/integration/`E2ePrepare`) — по очереди (только
один в момент времени); две параллельные задачи 1 ∥ 2 не должны одновременно
собирать/тестировать один worktree без координации — на исполнении
параллелить можно только правки/ревью; тестовые прогоны выполнять
последовательно (1, затем 2 или наоборот) — одновременно только один тяжёлый
прогон. Коммиты — только лид; файл плана/ревью не править
исполнителям. Правки по ревью плана — тем же автором плана, точечно.

## 8. Риски

| # | Риск | Последствие | Обнаружение / митигация |
|---|---|---|---|
| 1 | `EtcdContainerFixture` включает auth, но `_gateway`/`NewGateway()` остаются без кредов | Все AdminPanel-интеграционные тесты падают на seed (`AuthUserAddAsync`/`PutAsync` — auth-ошибка) или после seed | `CreateGateway()` с `EtcdCredentialStore` используется и полем `_gateway`, и `NewGateway()`; новый `SeedHarnessIntegrationTests`; зелёный прогон 11/0/0 |
| 2 | Auth включается после записи ключей | Нарушение §6.1 (ключи пишутся анонимно) даже при зелёных тестах | `InitializeAsync`: `WaitReadyAsync → EnableAuthAsync → SeedAsync`; grep/ревью порядка; новый тест анонимного доступа после init |
| 3 | `EtcdApiFixture` переведён на auth, но WAF-шлюз/racing-шлюз без кредов | WAF-тесты (`PutConfig`, `keys`, `discovery`, `cluster/members`) получают 503 вместо 200/ожидаемых 404/400 | Красная 2 задачи 2 фиксирует 503; `EtcdNodeApiFactory` создаёт `EtcdCredentialStore(root, EtcdRootPassword)`; `EtcdApiTests` использует `env.Gateway`; зелёный прогон WAF-фильтра и серии 94/0/0 |
| 4 | Удаление `internal EtcdMembershipEnvironment(bool)` ломает другие фикстуры/компиляцию | Несобираемый тестовый проект | Grep на базе: единственный вызов — `EtcdApiFixture:123`; компиляция задачи 2/3; удаление только `enableAuth`-ветки |
| 5 | Случайно засеяны `/settings/**` в `EtcdNodeEnvironment` или `EtcdMembershipEnvironment` | Ломается `ApiMtlsEveryNodeTests` (`env-fallback`) или `SeedBootstrapIntegrationTests` (bootstrap пишет отсутствующие ключи) | §2/§4.3 явно запрещают; diff-гейт production/чужих фикстур; полная серия EtcdNode 94/0/0 |
| 6 | Тестовый пароль попал в логи/артефакты/ответы | Утечка секрета в `/tmp`-артефакты и отчёты | Константы только в фикстурах/харнессе; `CreateGateway`/`EtcdRootPassword` не логируются; grep-гейты §11.1; отчёт без значения пароля |
| 7 | Рост времени старта фикстуры AdminPanel из-за 4 auth-вызовов или нового тестового класса (ещё один `dcadm-*` контейнер) | Серия дольше, возможен `[PHASE]` >60 с / остаточный контейнер | Бюджеты не меняются; auth-вызовы — 4 HTTP-запроса к локальному etcd; телеметрия/зачистка §10; `[PHASE]`-строки фиксируются; при превышении 60 с — разбор причины (не увеличение бюджетов) |
| 8 | Остаточные контейнеры/тома/сети после новых тестов | Искажение следующих серий | Оба новых теста используют существующие `IClassFixture`/`ICollectionFixture` с own-only teardown и ассертами чистоты; после каждой серии — дождаться финальной строки и проверить отсутствие `dcadm-*`/`etcdm-*`/`etcdl-*`/`etcdn-*`/`etcds-*` объектов прогона |
| 9 | Правка production-файлов/чужих этапов «заодно» | Нарушение границ этапа, ревью-блокер | Diff-гейт §11.1: ровно 8 путей; `git diff --name-only 9b111bf -- src/DataCluster.* deploy docker frontend` пуст; юнит-тесты не меняются |
| 10 | Изменённые/устаревшие комментарии оставляют ложный контракт «голый etcd» | Ревью/будущие исполнители вводятся в заблуждение | Обновлены `DiscoveryEndpointTests.cs:9–10`, `EtcdContainerFixture` XML-комментарий, комментарии `EtcdMembershipEnvironment`/`EtcdNodeApiFactory`; grep `enableAuth`/`голый etcd` пуст |
| 11 | Нестабильный/упавший тест серии | Провал гейта без причины | TESTS.md §5: разбор по логам, фиксация всех данных; нестабильность — отдельный пункт плана (новый субагент) и доклад лиду; перезапуск упавшего теста — только после анализа и согласия |

## 9. Откат

- Необратимых шагов нет: миграций/схем/данных, удаления ключей etcd,
  изменения production-контрактов/API/форматов нет. Этап меняет только
  канонический абзац и тестовые фикстуры/тесты.
- Код откатывается `git revert` коммитов задач 0–2 (или сбросом ветки
  `feat-etcd-gateway` на `9b111bf`, если этап не влит в ветку задачи);
  etcd-контейнеры эфемерны, данные тестовых etcd не требуют восстановления.
- Откат возвращает `EtcdContainerFixture` к etcd без auth и `EtcdApiFixture`
  к `enableAuth:false`; production-агенты и панель от этого не меняются
  (они уже работают с auth etcd этапов 3–11; старые тесты этапа 12 — только
  тестовый путь). Живой контур/приёмка этапа 13 от отката этапа 12 не
  зависят, кроме regression-проверок харнесса.

## 10. Телеметрия

- Каталог гейтов: `/tmp/datacluster-stage12-checks/`; все логи — полные,
  `cmd > лог 2>&1; echo EXIT=$? >> лог`; фоновые запуски, ожидания агента
  ≤30 с (существующие бюджеты фикстур, включая
  `EtcdMembershipEnvironment.WaitReadyAsync` ≈120 с worst case, не меняются).
- Телеметрия фикстур уже существующая:
  - `AdminPanel.IntegrationTests`: каждый класс-фикстура снимает
    `/tmp/datacluster-adminpanel-it-dcadm-*/` (`reason.txt`, docker
    inspect/logs/ps/network/volume) до удаления; новый класс
    `SeedHarnessIntegrationTests` использует тот же `EtcdContainerFixture` и
    тот же teardown; ожидается 8 новых каталогов (7 существующих классов + 1
    новый) с `reason.txt=success`; контейнеры `dcadm-*-etcd` удалены
    own-only; при падении нового теста `fixture.MarkFailed()` сохраняет
    контейнер и артефакты `reason.txt=failed`; при фазе >60 с —
    `[PHASE] adminpanel-it: ...` в логе;
  - `EtcdNode.IntegrationTests`: существующие `/tmp/datacluster-etcdn-it-*`,
    `/tmp/datacluster-etcdm-it-*`, `/tmp/datacluster-etcdl-it-*`,
    `/tmp/datacluster-etcds-it-*`, `/tmp/datacluster-etcdn-services-*` снимаются до
    удаления; новый `HarnessSeedTests` делит коллекционную фикстуру
    `EtcdApiFixture` (доп. контейнеров не создаёт); после серии проверить
    отсутствие контейнеров/сетей/томов своих RunTag.
- Фазы >60 с — автоматический сбор логов и `[PHASE]`-строка (уже в
  фикстурах этапов 3/10/11; новых механизмов не вводится).
- После каждой серии — дождаться финальной строки, снять/проверить
  артефакты, убедиться в чистоте; чужие контейнеры/тома/сети не трогать.

## 11. Гейты

Этап тестово-канонический (только `arch/` и `src/tests/.../IntegrationTests`).
Гейт: Release-сборка → 7 юнит-серий `--no-build` → `DataCluster.E2ePrepare`
(три образа) → интеграционные серии `--no-build` (AdminPanel 11, EtcdNode 94).
Сборка и тесты — всегда двумя отдельными командами; env-префикс литерально
при каждой команде (не `export`); длинные прогоны в фоне, полный вывод в файл;
ожидания агента ≤30 с; существующие бюджеты фикстур не менять (в т.ч.
`EtcdMembershipEnvironment.WaitReadyAsync` — 30 попыток × (3 с + 1 с),
худший случай ≈120 с). Каталог:
```
mkdir -p /tmp/datacluster-stage12-checks/docker-config
ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage12-checks/docker-config/cli-plugins
```
Env-префикс команд (литерально):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage12-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage12-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

### 11.1. Границы диффа (база `9b111bf`)

1. `git diff --name-status 9b111bf -- arch/ src/ frontend/ deploy/ docker/`
   — ровно **8 путей**: 1 `arch/` + 2 новых тестовых файла + 5 изменённых
   тестовых файлов; production-файлов нет, удалений нет:
   - `arch/etcdnode/10-etcd-auth.md` (M);
   - `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs` (M);
   - `src/tests/DataCluster.AdminPanel.IntegrationTests/SeedHarnessIntegrationTests.cs` (A);
   - `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs` (M);
   - `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs` (M);
   - `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs` (M);
   - `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs` (M, только комментарий `:9–10`);
   - `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/HarnessSeedTests.cs` (A).
2. **Чужие области (должны быть пусты):**
   - `git diff --name-only 9b111bf -- src/DataCluster.* deploy docker frontend` — пусто;
   - `git diff --name-only 9b111bf -- src/tests/DataCluster.*UnitTests` — пусто;
   - `git diff --name-only 9b111bf -- arch/adminpanel arch/startup-panel arch/roadmap` — пусто;
   - `git diff --name-only 9b111bf -- arch/etcdnode` — только `arch/etcdnode/10-etcd-auth.md`;
   - `git diff --name-only 9b111bf -- docs/superpowers/2026-12-20-etcd-gateway/spec.md docs/superpowers/2026-12-20-etcd-gateway/draft.md docs/superpowers/2026-12-20-etcd-gateway/stage-9 docs/superpowers/2026-12-20-etcd-gateway/stage-10 docs/superpowers/2026-12-20-etcd-gateway/stage-11` — пусто;
   - `git diff --diff-filter=D --name-only 9b111bf -- arch src deploy docker frontend` — пусто;
   - `git diff --name-status 9b111bf -- docs/superpowers/2026-12-20-etcd-gateway/stage-12`
     — только `plan.md`, `review.md`, `task-*-report.md`; чужие untracked
     (`src/.idea/` и т. п.) не трогать; `git status --short` — только ожидаемые
     изменения/документы этапа; `git diff --check` — пусто.
3. **Grep-гейты:**
   - `grep -rn 'enableAuth' src/tests --include='*.cs' --exclude-dir=obj --exclude-dir=bin`
     — пусто (exit 1);
   - `grep -rn 'этап 12\|харнесс с auth' arch/etcdnode/10-etcd-auth.md`
     — пусто; `grep -n '| тестовый харнесс | харнесс (роль seed) | напрямую в etcd (root + тестовый пароль) |' arch/etcdnode/10-etcd-auth.md`
     — 1 строка; `grep -n 'все ключи конфигурации' arch/etcdnode/10-etcd-auth.md`
     — 1 строка;
   - `grep -rn 'new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) })' src/tests --include='*.cs' --exclude-dir=obj --exclude-dir=bin`
     — пусто (WAF-шлюз теперь с `credentials`; racing — `env.Gateway`);
   - `grep -rn 'CreateGateway\|EtcdTestPassword\|EnableAuthAsync' src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs`
     — содержатся `CreateGateway` (поле + метод + `NewGateway`), `EtcdTestPassword`
     (константа + `credentials.Set` + `EnableAuthAsync`), `EnableAuthAsync`
     (определение + вызов в `InitializeAsync`);
   - `grep -n 'EtcdRootPassword' src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs`
     — 2 строки: объявление свойства и `credentials.Set("root", EtcdRootPassword)`;
   - `grep -n 'env.Gateway' src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs`
     — 2 строки: сид ключа в `PutConfig_RmwRace_503` (`:106`) и racing-шлюз
     (новая строка `env.Gateway` в `LocalhostRewritingGateway`);
   - `grep -rn 'голый etcd\|enableAuth: false' src/tests --include='*.cs' --exclude-dir=obj --exclude-dir=bin`
     — пусто;
   - `grep -rn 'ETCD_ARGS' src/tests --include='*.cs'` — не меняется; проверьте
     `git diff 9b111bf -- src/tests` — только 7 тестовых файлов §11.1;
   - `git diff 9b111bf -- src | grep -nE '^\+.*(TODO|FIXME)'` — пусто;
   - `grep -rn 'LogWarning\|LogInformation\|LogError' src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs`
     — пусто (новый код не логирует пароль/креды);
   - `git diff 9b111bf -- arch/etcdnode/10-etcd-auth.md` — одна строка таблицы
     заменена; иных изменений в `arch/` нет.

### 11.2. Release-сборка

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage12-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage12-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage12-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage12-checks/gate-build-release.log
```
Ожидается: `Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`,
`EXIT=0`; собраны все проекты решения, включая
`DataCluster.AdminPanel.IntegrationTests` и
`DataCluster.EtcdNode.IntegrationTests`. При недоступности `api.nuget.org` —
допустимо `-p:RestoreConfigFile=/tmp/datacluster-stage12-checks/NuGet.offline.config
-p:NuGetAudit=false` (файлы репозитория не меняются; факт обхода — в отчёт).

### 11.3. Юнит-серии (отдельными командами, `--no-build`, после сборки)

Команда каждого проекта — по шаблону:
`NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/<Проект>/<Проект>.csproj -c Release --no-build > /tmp/datacluster-stage12-checks/gate-unit-<Проект>.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage12-checks/gate-unit-<Проект>.log`
(буквально тот же env-префикс, что в 11.2; каждая серия — свой лог).
Ожидаемые счётчики (база `9b111bf`, фактические baseline-числа принятого
этапа 9 после мержа этапа 11):

| Серия | Ожидается |
|---|---:|
| `DataCluster.Shared.Etcd.UnitTests` | 126 passed / 0 failed / 0 skipped |
| `DataCluster.EtcdNode.UnitTests` | 511 passed / 0 failed / 0 skipped |
| `DataCluster.Shared.Core.UnitTests` | 70 passed / 0 failed / 0 skipped |
| `DataCluster.Shared.Docker.UnitTests` | 85 passed / 0 failed / 0 skipped |
| `DataCluster.Shared.Metrics.UnitTests` | 28 passed / 0 failed / 0 skipped |
| `DataCluster.AdminPanel.UnitTests` | 160 passed / 0 failed / 0 skipped |
| `DataCluster.StartupPanel.UnitTests` | 154 passed / 0 failed / 0 skipped |

Проверка: `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage12-checks/gate-unit-*.log`
— ровно 7 строк `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` с
`N = 126/511/70/85/28/160/154`; строк `Failed!`/иных чисел/`Skipped > 0` нет;
`EXIT=0` у всех 7. Этап 12 не меняет юнит-тесты; изменение счётчиков
означало бы выход за границы диффа — разбор, не подгонка.

### 11.4. `DataCluster.E2ePrepare` (три образа)

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage12-checks/nuget-scratch NUGET_PACKAGES=/tmp/datacluster-stage12-checks/nuget-packages DOCKER_CONFIG=/tmp/datacluster-stage12-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage12-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage12-checks/gate-e2eprepare.log
```
(при штатной записи в `~/.nuget/packages` допустимо без `NUGET_PACKAGES`;
известный инфраструктурный обход этапа 10/11 — копия кэша
`/tmp/datacluster-stage10-checks/nuget-packages` или
`/tmp/datacluster-stage7-checks/nuget-packages` в
`/tmp/datacluster-stage12-checks/nuget-packages`; файлы репозитория/версии не
менять; факт и команду — в отчёт). Ожидается: три образа
`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`,
`datacluster/adminpanel:dev`, строки `[PHASE]` с таймингом, `done in ... —
tests can be run`, `EXIT=0`.

### 11.5. Интеграционные серии (по очереди; после каждой — телеметрия и зачистка)

После сборки и `E2ePrepare` (и только после завершения предыдущей серии с
зачисткой):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage12-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage12-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage12-checks/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage12-checks/gate-integration-adminpanel.log
```
Ожидается: одна строка
`Passed! - Failed: 0, Passed: 11, Skipped: 0, Total: 11`, `EXIT=0`; после
финальной строки — телеметрия/зачистка: 8 новых каталогов
`/tmp/datacluster-adminpanel-it-dcadm-*` с `reason.txt=success` и снятыми до
удаления docker-артефактами (7 существующих fixture-классов + новый
`SeedHarnessIntegrationTests`), контейнеров `dcadm-*-etcd`/сетей/томов
прогона нет (own-only teardown), чужие не тронуты. Далее (после чистой
зачистки AdminPanel) — регрессия:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage12-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage12-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage12-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage12-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage12-checks/gate-integration-etcdnode.log
```
Ожидается: `Passed! - Failed: 0, Passed: 94, Skipped: 0, Total: 94`, `EXIT=0`
(база 93 + 1 `[Fact]` `HarnessSeedTests`); артефакты `/tmp/datacluster-etcd*`,
own-only зачистка (собственные анонимные тома прогона, если появились,
удалить только свои — как в этапе 10/11), телеметрия до удаления,
контейнеры/сети/именованные тома прогона отсутствуют. Проверка:
`grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage12-checks/gate-integration-*.log`
— ровно две строки `Passed!` с 11 и 94, `Failed: 0`, `Skipped: 0`; `EXIT=0`.
Любой `Failed!`/`Skipped > 0` — провал гейта; повтор упавшего теста — только
после анализа логов и формулировки причин (TESTS.md §5).

### 11.6. Бюджеты, скипы, секреты, TODO

- Бюджеты не меняются: `EtcdContainerFixture` — `WaitReadyAsync` 50×200 мс
  (существующий), `EtcdMembershipEnvironment` — `WaitReadyAsync` 30 попыток ×
  (проба с таймаутом 3 с + пауза 1 с), худший случай ≈120 с по комментарию
  кода (`:330–331`; существующий, не новый), `HttpClient` 3 с в новом тесте
  AdminPanel — как у существующего `_gateway`; `EtcdNodeApiFactory` — 7.5 с
  (существующий); новых таймеров/`Task.Delay` в новом коде нет;
  `git diff 9b111bf -- src` не содержит изменений численных бюджетов.
- В логах 9 серий (7 unit + 2 integration) `Skipped: 0`, `Failed: 0`,
  `EXIT=0`, по одной строке `Passed!` на лог; команда проверки скипов в
  изменённых тестовых файлах (пустой вывод, exit 1):
  `git diff --name-only 9b111bf -- src/tests/DataCluster.AdminPanel.IntegrationTests src/tests/DataCluster.EtcdNode.IntegrationTests | xargs grep -nE 'Skip[[:space:]]*=|\[(Fact|Theory)\(Skip'`
  — пусто.
- `git diff 9b111bf -- src | grep -nE '^\+.*(TODO|FIXME)'` — пусто.
- Секреты: тестовый пароль — константы только в харнессе/фикстурах
  (`EtcdTestPassword`, `EtcdMembershipEnvironment.TestPassword`,
  `EtcdRootPassword` по умолчанию), не логируется и не возвращается;
  `grep -rn 'EtcdTestPassword\|EtcdRootPassword\|TestPassword' src/tests/DataCluster.AdminPanel.IntegrationTests src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs`
  — только объявления/`Set`/`Should` с отсутствием значения в тексте ошибок;
  в отчёте/логах значения паролей не приводить.
- `git diff --check` — пусто; `git status --short` — только ожидаемые пути
  §11.1 + документы `stage-12/`; чужие untracked не трогать.
- Ревью: план принят до правок; после правок — ревью diff (REVIEW.md §5);
  любая правка после апрува аннулирует его.

## 12. Непроверенное

- **План построен только чтением** (стадия планирования): сборка, тесты,
  docker, `E2ePrepare` не запускались; baseline-счётчики 126/511/70/85/28/160/154,
  93/10 взяты из принятого отчёта stage-9 task-4 (объединённый HEAD после
  мержа этапа 11) и не перепроверялись; исполнитель задачи 3 подтверждает их
  заново на своём Release.
- Ожидаемые счётчики после этапа 12 (11 и 94) — арифметика от базы + по
  одному `[Fact]` в каждом новом тестовом файле; фактический `Passed!` —
  первичен, расхождение разбирается (не подгоняется).
- Фактическое поведение etcd v3.5.21 при включении auth/создании root в
  новых фикстурах по образцу действующих фикстур этапа 3 не запускалось;
  сообщения об ошибках (например, `Expected response.StatusCode to be OK,
  but found ServiceUnavailable` в красной 2) — ожидаемые по логике
  `Result`/HTTP, точный текст проверяется при исполнении и фиксируется в
  отчёте/логе.
- Время старта/длительности серий после добавления auth и одного нового
  контейнера AdminPanel-фикстуры не измерялось; бюджеты не менялись.
- `HarnessSeedTests`/`SeedHarnessIntegrationTests` положительные проверки
  credential-доступа: в AdminPanel — чтение `/etcd/config` после seed; в
  EtcdNode — range `/` (успех независимо от набора ключей).
- Этап 12 не проверяет живые контуры/приёмку панели старта — этап 13.

## 13. Самопроверка

- [x] **Спека → задачи:** §6.1 (харнесс-роль seed: root/auth/все ключи
  конфигурации; фикстуры без анонимного etcd; тестовый пароль; правила
  тестов) покрыт задачами 0–2; §6.2 полностью — этап 13, кроме двух
  regression-проверок харнесса (задачи 1–2); §6.3/§7 этап 12 — задачи 0–3;
  этап 13 явно вне объёма. Таблица §5 не оставляет пунктов без задачи или
  явного исключения.
- [x] **Буквальная исполнимость:** все пути существуют на `9b111bf` (или
  явно создаются); номера строк базовые, для изменяемых после предыдущих
  шагов указаны текстовые якоря; сниппеты используют существующие
  пространства имён/глобальные using/типы (`EtcdGateway`,
  `EtcdCredentialStore`, `EtcdHttpException`, `Result`); порядок задач
  0 → (1 ∥ 2) → 3 не оставляет несобираемых состояний между задачами;
  удаление `internal`-конструктора сопровождается правкой единственного
  вызова (`EtcdApiFixture`).
- [x] **TDD-фазы:** у задач 0–2 названы красные проверки/ожидаемые ошибки
  (`Expected denied.IsSuccess to be False, but found True`;
  `Expected response.StatusCode to be OK, but found ServiceUnavailable`) и
  зелёные команды с точными счётчиками (1/1, 11/0/0, 94/0/0); негативные
  сценарии — анонимный запрос отклонён, положительный — credentialed-доступ;
  тесты не тавтологичны, не спят фиксированное время, не зависят от порядка
  (новые классы используют существующие фикстуры/teardown).
- [x] **Гейты:** Release-сборка 0/0, 7 юнит-серий (126/511/70/85/28/160/154),
  `E2ePrepare` (три образа), интеграционные серии (11/94), телеметрия/
  зачистка, diff-границы ровно 8 путей, grep-гейты `enableAuth`/канон/
  креды/секреты/скипы/TODO — измеримы командами/ожидаемыми значениями;
  файлы логов в `/tmp/datacluster-stage12-checks/`.
- [x] **Границы/риски:** перечислены все 8 путей и коммиты задач 0–2/3;
  что не трогать (production `src/DataCluster.*`, `deploy/**`, `docker/**`,
  `frontend/**`, юнит-тесты, чужие этапы, `EtcdNodeEnvironment` с
  env-fallback, `EtcdMembershipEnvironment` без посева config-ключей);
  риски — с последствием/обнаружением/митигацией; откат — `git revert`,
  необратимых шагов нет.
- [x] **Чистота формулировок:** в плане нет `TBD`, «заполняется как статус»,
  «разобраться по месту»; все требования привязаны к спеке/канону/фактам
  базы; ссылки и имена файлов согласованы между разделами (сверено при
  финализации).

## Правки по первому ревью плана (N1–N9)

- **N1:** гейт `grep -n 'env.Gateway' ...EtcdApiTests.cs` ожидает 2 строки
  (`:106` — сид ключа, новая строка — racing-шлюз).
- **N2:** в точный состав задачи 2 добавлено переписывание комментария
  `EtcdMembershipEnvironment.cs:61–64` (убрать `enableAuth` и устаревшее
  «unresolved constructor arguments: Boolean enableAuth»);
  `grep enableAuth` по `src/tests` после правок пуст.
- **N3:** новый `SeedHarnessIntegrationTests` обёрнут в `try/catch` с
  `fixture.MarkFailed()` (как 7 существующих классов); красная фаза сохраняет
  свой контейнер/артефакты `reason.txt=failed` для разбора.
- **N4:** зелёные фазы задач 1 и 2 и промежуточная красная 2 содержат
  отдельную команду `dotnet build <проект> -c Release` перед
  `dotnet test ... --no-build`.
- **N5:** в таблице §3.1 диапазон `EtcdNodeLiveLeaderEnvironment` заменён на
  `:241–249,256–290` (вызовы в `InitializeAsync :234–235`).
- **N6:** убрано утверждение о «только FluentAssertions/Xunit»; отмечено, что
  `DataCluster.Shared.Etcd.Client` и `DataCluster.Shared.Core` уже подключены
  глобально (`csproj:31–32`), явный `using` — допустимый дубль.
- **N7:** каталог сервисной телеметрии исправлен на
  `/tmp/datacluster-etcdn-services-*`.
- **N8:** бюджет `EtcdMembershipEnvironment.WaitReadyAsync` описан фактически:
  30 попыток × (проба до 3 с + пауза 1 с), худший случай ≈120 с; упоминания
  «≤30 с на поллинг» заменены на «ожидания агента ≤30 с; бюджеты фикстур не
  меняются».
- **N9:** комментарий `DiscoveryEndpointTests.cs:9–10` заменяется обеими
  строками согласованно, без дублирования слова «фикстуры».

## Правки по повторному ревью (N5 частично, N10–N12)

- **N5 (остаток):** ссылка на вызовы в `InitializeAsync` исправлена на
  `:234–235` в §3.1 и в разделе правок первого ревью; диапазоны
  `:241–249,256–290` сохранены.
- **N10:** в перечне файлов задачи 2 диапазон поля/конструкторов
  `EtcdMembershipEnvironment` расширен до `:54–97`; `LocalhostRewritingGateway`
  вынесен отдельно (`:50–115`, не меняется), `:17–39` — только
  `EtcdNodeApiFactory`.
- **N11:** ссылка на `KeyUnificationTests` исправлена на `:60–65` (включает
  цитируемый ассерт `:65`).
- **N12:** комментарий `EtcdApiFixture` в сниппете больше не содержит
  идентификатора `EtcdRootPassword`; гейт `grep -n 'EtcdRootPassword'`
  ожидает ровно 2 строки (объявление свойства и
  `credentials.Set("root", EtcdRootPassword)`).
