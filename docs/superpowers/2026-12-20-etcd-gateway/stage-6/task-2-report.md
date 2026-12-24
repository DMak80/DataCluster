# Отчёт исполнителя — этап 6, задача 2 (`feat-etcd-gateway`)

- Задача: «Задача 2 — `AdminPanelKeyPolicy` и `AdminPanelKeysHandler` + юнит-тесты (после задачи 1)»
  из [`plan.md`](plan.md) (строки 964–1294); задачи 0–1 приняты.
- Дата: 2026-12-24.
- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`,
  ветка `feat-etcd-gateway`.
- Область: только задача 2 (`AdminPanelKeyPolicy.cs`, `AdminPanelKeysHandler.cs`,
  `FakeEtcdGateway.cs` аддитивно, `AdminPanelKeysHandlerTests.cs`); задачи 3–5
  не выполняются. Коммит не делается (коммитит лид).
- Логи команд: `/tmp/datacluster-stage6-task2-checks/` (красная сборка
  дополнительно продублирована в `/tmp/datacluster-stage6-checks/red-task2-build.log`).

## Чек-лист

- [x] Исходное состояние: ветка/HEAD, `git status`, состояние целевых файлов
- [x] Красная фаза: тесты + расширение `FakeEtcdGateway`, сборка `EtcdNode.UnitTests` — падение компиляцией `CS0246` по новым типам задачи 2 (`AdminPanelKeysRequest`/`AdminPanelKeyItem`), `EXIT=1`; `dotnet test` в красной фазе не запускается
- [x] Реализация п. 1: `AdminPanelKeyPolicy.cs`
- [x] Реализация п. 2: `AdminPanelKeysHandler.cs`
- [x] Реализация п. 3: `FakeEtcdGateway.cs` (Revision/Version/RangeRequests)
- [x] Реализация п. 4: `AdminPanelKeysHandlerTests.cs` (9 фактов)
- [x] Зелёная фаза: Release-сборка (отдельная команда) — 0 ошибок / 0 предупреждений
- [x] Зелёная фаза: фильтр `AdminPanelKeysHandlerTests` — 9 passed / 0 failed / 0 skipped
- [x] Зелёная фаза: полный `EtcdNode.UnitTests --no-build` — 478 passed / 0 failed / 0 skipped
- [x] Проверка `Shared.Etcd.UnitTests` — 126 passed / 0 failed / 0 skipped
- [x] Проверки: grep по плану, `git diff --check`, границы диффа
- [x] Итог и непроверенное

## 1. Исходное состояние

Команда (фон, полный лог `/tmp/datacluster-stage6-task2-checks/00-initial.log`): снятие `pwd`, ветки, `git log -5 --oneline`, `git status --short`, листинга `stage-6` и целевых каталогов, `git diff --stat HEAD` по целевым файлам.

Факты из лога:
- `pwd` — `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`; ветка `feat-etcd-gateway`.
- `HEAD` — `45575e2` («Этап 6, задача 1: код-ревью — принимается, замечаний нет»), ранее `f7de943` (задача 1) и `5903d57` (задача 0).
- `git status --short` на старте — только чужой untracked `src/.idea/`; изменённых отслеживаемых файлов нет. Целевые файлы (`AdminPanelKeyPolicy.cs`, `AdminPanelKeysHandler.cs`, `AdminPanelKeysHandlerTests.cs`) отсутствуют, `FakeEtcdGateway.cs` не отличается от `HEAD` (лог `00-initial.log`, строки 60–61). Отчёт создан первым действием (каркас).
- `Operations/` содержит только `DiscoveryHandler.cs`, `EffectiveConfig.cs`, `PasswordHandler.cs`, `PutEtcdConfigHandler.cs`.
- Прочитаны: обязательные правила, `stage-6/plan.md` (задача 2 — строки 964–1294, контекст §3, §6), `task-1-report.md`, `FakeEtcdGateway.cs`, `DiscoveryHandler.cs`, `DiscoveryHandlerTests.cs`, `EtcdDomainKeys.cs`.

## 2. Красная фаза

До создания продакшн-файлов внесены:
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` (п. 3 плана, аддитивно): `private const ulong Revision = 1;` заменён на свойства `public ulong Revision { get; set; } = 1;`, `public ulong Version { get; set; } = 1;` и `public List<(string Endpoint, string Prefix)> RangeRequests { get; } = [];`; в `RangeAsync` после `RangeCalls++` добавлено `RangeRequests.Add((endpoint, prefix));`, `new Kv(p.Key, p.Value, Revision)` заменён на `new Kv(p.Key, p.Value, Revision, Version)`; в `GetAsync` — `new Kv(key, value, Revision, Version)`.
- `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` (п. 4 плана, новый): 9 фактов `AdminPanelKeysHandlerTests`, локальные хелперы `Req`, `Store`, `Decode`.

Команда (фон, полный лог `/tmp/datacluster-stage6-task2-checks/red-task2-build.log`, копия — `/tmp/datacluster-stage6-checks/red-task2-build.log`; `dotnet test` в красной фазе не запускался):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release > /tmp/datacluster-stage6-task2-checks/red-task2-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-task2-checks/red-task2-build.log
```

Факты из лога (21 строка, полный лог сохранён):
- сборка упала компиляцией: `AdminPanelKeysHandlerTests.cs(17,20): error CS0246: Не удалось найти тип или имя пространства имен "AdminPanelKeysRequest"` и `AdminPanelKeysHandlerTests.cs(28,40): error CS0246: ... "AdminPanelKeyItem"` (в русскоязычном выводе SDK; смысл — types not found), `Предупреждений: 0`, `Ошибок: 2`, `EXIT=1`.
- Причина падения — отсутствие новых типов задачи 2 (`AdminPanelKeysRequest`/`AdminPanelKeyItem` объявлены в создаваемом `AdminPanelKeysHandler.cs`); компилятор остановился на первом уровне ошибок, до `AdminPanelKeysHandler`/`AdminPanelKeyPolicy` не дошёл по порядку вывода. Тест не запускался.

Красная фаза совпала с ожидаемой планом (компиляция падает из-за отсутствующих типов задачи 2, `EXIT=1`).

## 3. Реализация

Внесены пп. 1–2 «Точного состава изменений» задачи 2 (дословно по плану):

1. **`src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeyPolicy.cs`** (новый):
   `public sealed class AdminPanelKeyPolicy` с `AllowAll = new(["/"])`,
   конструктором от `IReadOnlyList<string>` и `IsAllowed(prefix)` через
   `StartsWith(allowed, StringComparison.Ordinal)`.
2. **`src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs`** (новый):
   `AdminPanelKeysRequest`, `AdminPanelKeysValidationException`,
   `AdminPanelKeysResponse`, `AdminPanelKeyItem`, `AdminPanelKeysHandler.HandleAsync`
   (валидация префиксов до чтения etcd, фильтр политики, дедупликация
   `List.Contains`, чтение `gateway.RangeAsync(EtcdDomainKeys.LocalEndpoint, ...)`,
   `SortedDictionary<string, Kv>(StringComparer.Ordinal)`, `value_b64` base64
   UTF-8 после redaction, `mod_revision`/`version` из `Kv`, `error`-элемент без
   значения/метаданных), `TryRedact` (серt-ключ — `key_pem` +
   `client_ca_key_pem`; `clients/adminpanel` — без redaction; прочие
   `clients/*` — `key_pem`; не-JSON-объект/`JsonException` — фиксированный
   `error` без значения; компактная сериализация `WriteIndented = false`).
3. **`src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs`** — п. 3
   плана (внесён в красной фазе, см. §2): `Revision`/`Version`/`RangeRequests`,
   передача `Version` в `Kv` из `RangeAsync`/`GetAsync`.
4. **`src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs`** —
   п. 4 плана (внесён в красной фазе, см. §2): 9 фактов.
   `ApiModule.cs`, `Program.cs`, `EtcdApiMetrics.cs`, `DiscoveryHandler.cs`,
   `PutEtcdConfigHandler.cs`, `EffectiveConfig.cs`, `PasswordHandlerTests.cs`,
   `DiscoveryRouteTests.cs`, `ApiSectionsTests.cs`, `Shared.*`,
   `EtcdNode.Core/**`, `AdminPanel.*`, `StartupPanel.*` не менялись.

## 4. Зелёная фаза

### 4.1. Release-сборка

Команда (фон, полный лог `/tmp/datacluster-stage6-task2-checks/green-task2-build-release.log`):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage6-task2-checks/green-task2-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-task2-checks/green-task2-build-release.log
```

Факты из лога: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `Прошло времени 00:00:02.86`, `EXIT=0`. Собраны все проекты решения, включая `DataCluster.EtcdNode.App`, `DataCluster.EtcdNode.UnitTests`, `DataCluster.Shared.Etcd.UnitTests`, `DataCluster.EtcdNode.IntegrationTests`; restore прошёл локально, обход не применялся.

### 4.2. Тесты (отдельные команды, `--no-build`, после сборки 4.1)

Env-префикс во всех командах — `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock` (литерально при каждой команде).

| # | Команда (после env-префикса и `dotnet`) | Лог | Результат | EXIT |
|---|---|---|---|---|
| 1 | `test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build --filter "FullyQualifiedName~AdminPanelKeysHandlerTests"` | `/tmp/datacluster-stage6-task2-checks/green-unit-etcdnode-keys-filter.log` | `Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 69 ms` | 0 |
| 2 | `test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build` | `/tmp/datacluster-stage6-task2-checks/green-unit-etcdnode.log` | `Passed!  - Failed:     0, Passed:   478, Skipped:     0, Total:   478, Duration: 18 s` | 0 |
| 3 | `test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build` | `/tmp/datacluster-stage6-task2-checks/green-unit-shared-etcd.log` | `Passed!  - Failed:     0, Passed:   126, Skipped:     0, Total:   126, Duration: 942 ms` | 0 |

Все ожидания плана выполнены: фильтр `AdminPanelKeysHandlerTests` — 9 passed / 0 failed / 0 skipped; полный `EtcdNode.UnitTests` — 478 passed / 0 failed / 0 skipped (469 + 9); `Shared.Etcd.UnitTests` — 126 passed / 0 failed / 0 skipped. Строк `Failed!` и ненулевых `Skipped` нет. Прогоны стартовали сразу (логи заполнялись в течение 15 с), зависаний не было. Юнит-серии docker-контейнеры/сети/тома не поднимают, зачистка не требовалась.

## 5. Границы диффа и итог

Полный лог проверок — `/tmp/datacluster-stage6-task2-checks/05-verify.log` (84 строки, `EXIT=0`).

- `git status --short`:

```
 M src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs
?? docs/superpowers/2026-12-20-etcd-gateway/stage-6/task-2-report.md
?? src/.idea/
?? src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeyPolicy.cs
?? src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs
```

- Изменённые отслеживаемые файлы: только `FakeEtcdGateway.cs` (`git diff --stat HEAD`: 1 file changed, 11 insertions(+), 4 deletions(-)); три новых файла задачи 2 — untracked (коммит не делался); отчёт — untracked. Чужой untracked `src/.idea/` не трогался. `git diff --name-only HEAD` по запрещённым планом областям (`ApiModule.cs`, `Program.cs`, `EtcdApiMetrics.cs`, `DiscoveryHandler.cs`, `PutEtcdConfigHandler.cs`, `EffectiveConfig.cs`, `PasswordHandlerTests.cs`, `DiscoveryRouteTests.cs`, `ApiSectionsTests.cs`, `Shared.Etcd`, `EtcdNode.Core`, `AdminPanel.*`, `StartupPanel.*`) — пусто.
- `git diff --check`: вывод пуст, `DIFF_CHECK_EXIT=0`.
- Grep-проверки плана:
  - `grep -n 'LocalEndpoint\|TryRedact\|key_pem\|client_ca_key_pem\|clients/adminpanel\|SortedDictionary\|value is not a JSON object' src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` — все элементы найдены (строки 71, 74, 84, 103–104, 106, 111–112, 114, 130, 147), `EXIT=0`;
  - `grep -n 'class AdminPanelKeyPolicy\|AllowAll\|IsAllowed' src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeyPolicy.cs` — строки 7, 10, 17.
- Коммит не делался (по указанию лида коммитит лид).

**Итог:** задача 2 выполнена полностью по плану: красная фаза (сборка `EtcdNode.UnitTests` упала `CS0246` по новым типам задачи 2, `EXIT=1`, тесты не запускались), созданы `AdminPanelKeyPolicy.cs` (`AllowAll`, `IsAllowed`) и `AdminPanelKeysHandler.cs` (валидация → политика → чтение `LocalEndpoint` через gateway → дедупликация/порядок Ordinal → redaction → `value_b64`/`mod_revision`/`version` либо `error`), аддитивно расширен `FakeEtcdGateway.cs` (`Revision`/`Version`/`RangeRequests`, `Version` в `Kv`), добавлены 9 юнит-фактов `AdminPanelKeysHandlerTests`; зелёная фаза: Release-сборка решения 0 ошибок / 0 предупреждений, фильтр 9/0/0, `EtcdNode.UnitTests` 478/0/0, `Shared.Etcd.UnitTests` 126/0/0; grep и `git diff --check` чистые, границы диффа соблюдены.

## Непроверенное

- Интеграционные тесты (`DataCluster.EtcdNode.IntegrationTests`), `DataCluster.E2ePrepare`, E2E и живой etcd не запускались: план задачи 2 их не требует (WAF/живые тесты — задача 4, полный гейт — задача 5); чтение реального etcd через gateway и HTTP-коды `POST /api/admin-panel/keys` (маршрут ещё не добавлен — задача 4) не проверялись.
- Остальные юнит-серии (`Shared.Core` 70, `Shared.Docker` 82, `Shared.Metrics` 28, `AdminPanel` 96, `StartupPanel` 110) не запускались: задача 2 их не затрагивает; план требует только `EtcdNode.UnitTests` 478 и `Shared.Etcd.UnitTests` 126.
- Маршруты `/api/admin-panel/*`, `AdminPanelClusterHandler`, DI/метрики (задачи 3–4) не выполнялись — вне области задачи 2.
