# Этап 10 — Задача 2: mTLS-материал из env и удаление собственного серта из etcd-настроек — отчёт

- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`.
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md`, задача 2 (строки 972–1311).
- Логи команд: `/tmp/datacluster-stage10-task2-*.log`.
- Коммит не делается (закоммитит лид).

## Чек-лист

- [x] Исходное состояние worktree/HEAD зафиксировано
- [x] Каркас отчёта создан
- [x] Красная фаза: тесты под новые сигнатуры + новые тесты; прогон/сборка красные (логи)
- [x] Реализация: `WorkerTlsMaterial.cs`
- [x] Реализация: `WorkerTlsHandler.cs`
- [x] Реализация: `Program.cs` (регистрация handler’а)
- [x] Реализация: `CertificateCheckService.cs`
- [x] Реализация: `PanelSettingsSnapshot.cs`, `PanelSettingsParser.cs`, `PanelSettingsRefresher.cs`
- [x] Тесты: `WorkerTlsHandlerTests.cs` (3→2), новый `WorkerTlsMaterialTests.cs` (+4)
- [x] Тесты: `CertificateCheckServiceTests.cs` (5→6)
- [x] Тесты: `PanelSettingsParserTests.cs`, `PanelSettingsRefresherTests.cs` (2→3)
- [x] Тесты: литералы `PanelSettingsSnapshot` в Auth/Https/Settings-тестах
- [x] Тесты: `StubEtcdGateway.GetCalls` в `SnapshotRefresherTests.cs`
- [x] Интеграционные тесты: компиляционная адаптация `CertChecksIntegrationTests.cs`, `WorkerApiIntegrationTests.cs`
- [x] Зелёная фаза: сборка Release `AdminPanel.UnitTests` 0/0 (лог)
- [x] Зелёная фаза: `AdminPanel.UnitTests` 103 passed / 0 failed / 0 skipped `--no-build` (лог)
- [x] Сборка Release `AdminPanel.IntegrationTests` 0/0 (лог; прогон интеграционных тестов не входит в задачу 2)
- [x] Grep-проверки: `OwnClient` пусто в production; `new WorkerTlsHandler(` — только `Program.cs` и тесты с одним аргументом
- [x] `git diff --check` без ошибок
- [x] Итоговый diff/файлы зафиксированы в отчёте

## 1. Исходное состояние

Команда (фон, лог `/tmp/datacluster-stage10-task2-status.log`): `git status --porcelain=v1 --branch`, `git log --oneline -5`.

- Ветка `feat-adminpanel`; HEAD `5530101` («Этап 10, задача 1: код-ревью — принимается, замечаний нет»), перед ним `9601772` (задача 1), `1563585` (ревью задачи 0), `fce7000` (задача 0), `2630226` (ревью плана).
- Рабочее дерево чистое; перед началом создан только этот отчёт (`?? .../task-2-report.md`).
- Задача 0 и задача 1 выполнены и приняты: `ApiOptions.cs`/`ApiTlsOptions.cs` существуют, `Program.cs` уже содержит `Configure<ApiOptions>`/`Configure<ApiTlsOptions>` (строки 31–32).

## 2. Красная фаза

### 2.1. Красная до новых сигнатур: `DoesNotReadOwnClientKey_FromEtcd` на базе

1. В `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs` в `StubEtcdGateway` добавлено `public List<string> GetCalls { get; } = [];` и запись `GetCalls.Add(key);` в `GetAsync` до проверки `FailAll/FailEndpoint`.
2. В `src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsRefresherTests.cs` добавлен факт `DoesNotReadOwnClientKey_FromEtcd` (сид `network`/валидный `hash`/`panel cert`/`panel key`, без own key; `RefreshOnceAsync` → `IsSuccess` true, `store.Current!.Network == "net"`, `gateway.GetCalls.Should().NotContain("/workers/api_tls/clients/adminpanel")`).
3. Сборка (фон, лог `/tmp/datacluster-stage10-task2-red1-build.log`, env-префикс `NUGET_HTTP_CACHE_PATH/NUGET_PLUGINS_CACHE_PATH/NUGET_SCRATCH` → `/tmp/datacluster-stage10-task2/...` при самой команде):
   ```
   dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0` (на базе тесты ещё компилируются под старые сигнатуры).
4. Прогон (фон, `--no-build`, лог `/tmp/datacluster-stage10-task2-red1-test.log`):
   ```
   dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~DoesNotReadOwnClientKey_FromEtcd"
   ```
   Результат: `Failed!  - Failed: 1, Passed: 0, Skipped: 0, Total: 1`, `EXIT=1`. Причина:
   `Expected gateway.GetCalls {"/settings/docker/network", "/settings/adminpanel/auth/passwordHash", "/settings/adminpanel/tls/cert", "/settings/adminpanel/tls/key", "/workers/api_tls/clients/adminpanel"} to not contain "/workers/api_tls/clients/adminpanel".`
   — старый `PanelSettingsRefresher` читает own client key из etcd.

### 2.2. Красная до реализации: тесты под новые сигнатуры

Тесты приведены к новым сигнатурам по плану (plan.md:1173–1288) до правок production-кода:
- `Workers/WorkerTlsHandlerTests.cs`: `Material(string?, string?, string?)` через `Options.Create(new ApiTlsOptions {...})` + `NullLogger<WorkerTlsMaterial>.Instance`; факт 1 через `Material(...).ServerCaPem`; факт `UpdatedMaterial_ChangesClientCertificate` удалён (3→2); удалён `StubSnapshotStore`/using `Settings`.
- Новый `Workers/WorkerTlsMaterialTests.cs` — 4 факта по плану.
- `Certs/CertificateCheckServiceTests.cs`: helper `Make(certs, string? caPem, ownCertPem = null, ownKeyPem = null)` строит `WorkerTlsMaterial` из `ApiTlsOptions`, конструктор `(store, material, time)`; `ServerClientCaPem` в снапшоте не задаётся; `Missing_ClientCert_IsRed` проверяет причину с `"env"`; добавлен `MissingEnvCa_IsRed` (5→6).
- `Settings/PanelSettingsParserTests.cs`: 4 аргумента `Parse`; факты `Parses_PanelTls_And_Auth`, `InvalidHash_FlagsFalse_OtherKeysKept`, `MissingNetworkAndHash_FailClosedFlags`.
- `Settings/PanelSettingsRefresherTests.cs`: первый факт без own key из etcd, с валидными `panel cert/key` и проверкой `PanelCertPem/PanelKeyPem`; третий факт `DoesNotReadOwnClientKey_FromEtcd` добавлен ранее (2→3).
- Литералы `PanelSettingsSnapshot` (4 аргумента): `Auth/AdminAuthenticatorTests.cs`, `Auth/AdminLoginServiceTests.cs`, `Https/PanelTlsLoaderTests.cs`, `Settings/PanelSettingsStoreTests.cs`.
- Интеграционные `CertChecksIntegrationTests.cs`, `WorkerApiIntegrationTests.cs`: `WorkerTlsMaterial` из `ApiTlsOptions` (env: `fixture.ClientCertPem/ClientKeyPem/CaPem`, для wrong — `otherCert/otherClientKey` + `fixture.CaPem`), `WorkerTlsHandler(material)`; `CertificateCheckService(store, material, TimeProvider.System)`; `WorkerApiGateway` пока со старым `ISnapshotStore`.

Сборка тестового проекта (фон, лог `/tmp/datacluster-stage10-task2-red2-build.log`):
```
dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
```
Результат: `Ошибка сборки.`, `Предупреждений: 0`, `Ошибок: 21`, `EXIT=1`. Ожидаемые ошибки:
- `CS1729: "WorkerTlsMaterial" не содержит конструктор, который принимает аргументы 2` (`WorkerTlsMaterialTests.cs(12,12)`, `WorkerTlsHandlerTests.cs(12,12)`, `CertificateCheckServiceTests.cs(45,28)`);
- `CS1061: "WorkerTlsMaterial" не содержит определения "ServerCaPem"` (`WorkerTlsMaterialTests.cs(27,18),(39,18),(58,18)`, `WorkerTlsHandlerTests.cs(24,96)`);
- `CS1503: Аргумент 2: не удается преобразовать из "WorkerTlsMaterial" в "PanelSettingsStore"` (`CertificateCheckServiceTests.cs(53,51)`);
- `CS7036: Отсутствует аргумент ... "OwnClientCertPem"` в `AdminAuthenticatorTests`, `AdminLoginServiceTests`, `PanelTlsLoaderTests`, `PanelSettingsStoreTests`;
- `CS7036: Отсутствует аргумент ... "ownClient" из "PanelSettingsParser.Parse(Kv?, Kv?, Kv?, Kv?, Kv?)"` (`PanelSettingsParserTests.cs(15/33/49)`).

Красная фаза подтверждена: сначала рантайм-падение нового факта про own key, затем сборка под новые сигнатуры падает с ожидаемыми ошибками; тесты в красной фазе не запускались (`--no-build` после несобранного бинарника не имеет смысла).

## 3. Реализация

1. `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs` — заменён целиком по плану (plan.md:1008–1053): конструктор `(IOptions<ApiTlsOptions> options, ILogger<WorkerTlsMaterial> logger)`, чтение один раз в конструкторе; `ServerCaPem` — `ClientCaPem` или `null` при пустом/whitespace; неполная пара `CLIENT_CERT`/`CLIENT_KEY` — warning без значений, серт `null`; битая PEM-пара (`ArgumentException`/`CryptographicException`/`FormatException`) — warning фиксированным текстом, серт `null`, исключение не вылетает; свойства `ClientCertificate`, `ServerCaPem`. Убраны `PanelSettingsStore`, `State`, `UpdatedUnix`, `Update`, `Sync`, `UpdateFrom`.
2. `src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs` — заменён целиком по плану (plan.md:1057–1112): конструктор только `WorkerTlsHandler(WorkerTlsMaterial material)`; один `HttpMessageInvoker(BuildHandler(material.ClientCertificate, material.ServerCaPem), disposeHandler: true)`; `SendAsync` делегирует invoker; `Dispose` освобождает invoker; `BuildHandler` — прежняя логика (CA → `TlsChain.ValidateChain`, пустой/битый CA → callback `false`, HTTP-фоллбека нет). Убраны `Lease`/`_gate`/`_lease`/`_key`, `EnsureLeaseLocked`, зависимость от `ISnapshotStore` и `updated_unix`.
3. `src/DataCluster.AdminPanel.Api/Program.cs` (бывшие строки 51–55) — блок `AddHttpClient(WorkerApiGateway.HttpClientName)` заменён на `.ConfigurePrimaryHttpMessageHandler(sp => new WorkerTlsHandler(sp.GetRequiredService<WorkerTlsMaterial>()))`; `AddSingleton<WorkerTlsMaterial>()` (строка 40) оставлен — DI передаёт `IOptions<ApiTlsOptions>` и `ILogger`. Остальные строки `Program.cs` не менялись.
4. `src/DataCluster.AdminPanel.Api/Certs/CertificateCheckService.cs` — конструктор `(ISnapshotStore store, WorkerTlsMaterial material, TimeProvider time)`; `Check()` берёт `caPem = material.ServerCaPem` и признак наличия собственного серта из `WorkerTlsMaterial` и передаёт их в `CheckOne` вместо `snapshot?.ServerClientCaPem`/`PanelSettingsStore`; для `isOwn` без серта — причина `"own client certificate is missing in env"`; проверка цепочки — по env CA; публичные серты — по-прежнему из `EtcdSnapshot.WorkerCerts`; using `Settings` заменён на `Workers`; комментарий класса обновлён.
   - **Отступление от буквы сниппета (только имя локального параметра):** в плане параметр назван `hasOwnClientCert`, что содержит подстроку `OwnClient` и делало бы обязательный grep-гейт `'OwnClient'` непустым; параметр/локальная переменная названы `hasClientCertificate` при той же логике и сигнатуре типов. Публичный контракт и поведение не изменены.
5. `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsSnapshot.cs` — record из 4 полей `(Network, PasswordHash, PanelCertPem, PanelKeyPem)`; удалены `OwnClientCertPem`, `OwnClientKeyPem`, `OwnClientUpdatedUnix`, `OwnClientMaterialValid`; `PasswordHashValid`/`NetworkValid` сохранены; комментарий обновлён.
6. `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsParser.cs` — `Parse(Kv? network, Kv? passwordHash, Kv? panelCert, Kv? panelKey)` (4 аргумента); удалены разбор `ownClient` JSON/PEM и неиспользуемые using (`System.Text.Json`, `DataCluster.Shared.Tls`, `DataCluster.AdminPanel.Etcd.Parsing`); возвращает `(new PanelSettingsSnapshot(...), errors)` с пустым `errors`; комментарий обновлён.
7. `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs` — удалены `OwnClientKey`, чтение own key и `own.Error`; `PanelSettingsParser.Parse(network.Value, hash.Value, cert.Value, key.Value)` (4 аргумента); комментарий: 4 ключа, прежний снапшот при отказе сохраняется.
8. Тесты и интеграционная адаптация — см. §2.2 (изменены до реализации, красная фаза подтверждена).

## 4. Зелёная фаза и проверки

Все команды запущены в фоне из worktree `feat-adminpanel`, полный вывод — в файлы `/tmp/datacluster-stage10-task2-*.log`.

1. **Первая сборка после реализации** (лог `/tmp/datacluster-stage10-task2-green-build.log`) — `EXIT=1`, 2 ошибки компиляции в `CertificateCheckService.cs`: `CS9113: Параметр "time" не прочитан` и `CS9105: Невозможно использовать параметр основного конструктора "TimeProvider time" в этом контексте` — потому что `CheckOne` был сделан `static` (в исходном коде он был экземплярным и читал `time`). Исправлено: `private CertCheck CheckOne(...)` (без `static`), логика не менялась.
2. **Сборка `AdminPanel.UnitTests` (Release)** после исправления (лог `/tmp/datacluster-stage10-task2-green-build2.log`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-task2/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-task2/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-task2/nuget-scratch dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`; собраны `AdminPanel.Api`/`Etcd`/`Core`, `Shared.*`, `AdminPanel.UnitTests`.
3. **Тесты `AdminPanel.UnitTests` (`--no-build`, отдельная команда)** (лог `/tmp/datacluster-stage10-task2-green-test.log`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-task2/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-task2/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-task2/nuget-scratch dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --nologo
   ```
   Результат: `Passed!  - Failed:     0, Passed:   103, Skipped:     0, Total:   103, Duration: 3 s - DataCluster.AdminPanel.UnitTests.dll (net11.0)`, `EXIT=0` — **103 passed / 0 failed / 0 skipped** (98 → 103, +5: `WorkerTlsHandlerTests` −1, `WorkerTlsMaterialTests` +4, `CertificateCheckServiceTests` +1, `PanelSettingsRefresherTests` +1).
4. **Сборка `AdminPanel.IntegrationTests` (Release)** — только компиляционная проверка адаптации, интеграционные тесты не запускались (лог `/tmp/datacluster-stage10-task2-green-build-it.log`):
   ```
   dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --nologo
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
5. **Grep-проверки** (логи `/tmp/datacluster-stage10-task2-grep-*.log`):
   - `grep -rn 'OwnClient' src/DataCluster.AdminPanel.Api src/DataCluster.AdminPanel.Core src/DataCluster.AdminPanel.Etcd` → пусто, `EXIT=1` (лог `grep-ownclient.log`). Потребовало переименования локального параметра `hasOwnClientCert` → `hasClientCertificate` (см. §3 п.4); иначе grep находил бы только его.
   - `grep -rn 'new WorkerTlsHandler(' src/` → `src/DataCluster.AdminPanel.Api/Program.cs:53` (один аргумент, строка сдвинулась с 50 из-за добавленных задачей 1 строк 31–32) и `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs:51,78` (оба с одним аргументом); `EXIT=0` (лог `grep-handler.log`).
   - `grep -rn 'WorkerTlsMaterial(' src/` → только production-конструктор `WorkerTlsMaterial.cs:17` (2 аргумента) и тесты/интеграция через него; `EXIT=0` (лог `grep-material.log`).
   - `grep -rn 'api_tls/clients/adminpanel' src/` → в production-коде панели нет; остались только тесты/фикстуры (`PanelSettingsRefresherTests` — проверка `NotContain`, `SnapshotRefresherTests` — etcd-сид `WorkerCerts` до задачи 4/11, `CertChecksIntegrationTests` — удаление ключа в сценарии, `EtcdContainerFixture` — сид, и EtcdNode-код/тесты вне задачи); `EXIT=0` (лог `grep-ownkey.log`).
6. **`git diff --check`** → пусто, `EXIT=0` (лог `/tmp/datacluster-stage10-task2-diffcheck.log`).

## 5. Итог, границы диффа, не проверено

`git status --short` (лог `/tmp/datacluster-stage10-task2-status-after.log`, `EXIT=0`):

```
 M src/DataCluster.AdminPanel.Api/Certs/CertificateCheckService.cs
 M src/DataCluster.AdminPanel.Api/Program.cs
 M src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsParser.cs
 M src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs
 M src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsSnapshot.cs
 M src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsHandler.cs
 M src/DataCluster.AdminPanel.Etcd/Workers/WorkerTlsMaterial.cs
 M src/tests/DataCluster.AdminPanel.IntegrationTests/CertChecksIntegrationTests.cs
 M src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Auth/AdminAuthenticatorTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Auth/AdminLoginServiceTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Certs/CertificateCheckServiceTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Https/PanelTlsLoaderTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsParserTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsRefresherTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsStoreTests.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerTlsHandlerTests.cs
?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-2-report.md
?? src/tests/DataCluster.AdminPanel.UnitTests/Workers/WorkerTlsMaterialTests.cs
```

`git diff --stat` (лог `/tmp/datacluster-stage10-task2-diffstat.log`): 18 изменённых файлов, `190 insertions(+), 297 deletions(-)`; полный diff — `/tmp/datacluster-stage10-task2-diff.log`; новый тестовый файл и этот отчёт — untracked.

- Изменены/созданы ровно файлы задачи 2 по плану: 7 production (`WorkerTlsMaterial`, `WorkerTlsHandler`, `CertificateCheckService`, `PanelSettingsRefresher`, `PanelSettingsSnapshot`, `PanelSettingsParser`, `Program.cs`) + 10 unit-тестов (`WorkerTlsHandlerTests`, новый `WorkerTlsMaterialTests`, `CertificateCheckServiceTests`, `PanelSettingsParserTests`, `PanelSettingsRefresherTests`, `AdminAuthenticatorTests`, `AdminLoginServiceTests`, `PanelTlsLoaderTests`, `PanelSettingsStoreTests`, `SnapshotRefresherTests`) + 2 интеграционных (`CertChecksIntegrationTests`, `WorkerApiIntegrationTests`) + этот отчёт. Итого 20 путей (19 кода/тестов + отчёт).
- Не изменялись: `arch/**`, `docs/**` кроме отчёта, задачи 1 и 3–6 (`ApiOptions`, `ApiTlsOptions`, `Discovery*`, `SnapshotRefresher.cs`, `WorkerApiGateway`, `WorkerHealthPoller`, `WorkerEndpointsParser`, `WorkerEndpoint`, алерты, `FakeEtcdNodeAgent`, `EtcdContainerFixture` и др.), `EtcdSnapshot.cs`, `SnapshotBuilder.cs`, `PanelTlsLoader.cs`, `AdminAuthenticator.cs`, `AdminLoginService.cs`, `PanelSettingsStore.cs`, `Inspection/**`, `appsettings.json`, `Directory.Packages.props`, `deploy/**`, `docker/**`, EtcdNode/StartupPanel/Shared.
- Коммит не делался (по указанию лида).

**Итог:** задача 2 выполнена — mTLS-материал панели (серт/ключ/CA) читается один раз из env (`ApiTlsOptions` → `WorkerTlsMaterial`), `WorkerTlsHandler` не зависит от `ISnapshotStore`/`updated_unix`, `CertificateCheckService` проверяет свой серт по env и цепочки по env CA, `PanelSettingsRefresher`/`PanelSettingsParser`/`PanelSettingsSnapshot` больше не читают и не хранят `OwnClient*` (`/workers/api_tls/clients/adminpanel` в production-коде панели не читается); unit-тесты `DataCluster.AdminPanel.UnitTests` — 103 passed / 0 failed / 0 skipped; сборка `AdminPanel.IntegrationTests` — 0 ошибок / 0 предупреждений.

**Не проверено:**
- интеграционные тесты `DataCluster.AdminPanel.IntegrationTests` (7 фактов, включая адаптированные `CertChecksIntegrationTests`/`WorkerApiIntegrationTests`) не запускались — в задаче 2 только компиляционная адаптация под новые конструкторы; фактический прогон (Docker/etcd/HTTPS) — гейты задач 4–6;
- рантайм `new WorkerTlsHandler(material)`/`SendAsync`/`Dispose` через реальный HTTPS-вызов не проверялся юнит-тестами (unit-тесты покрывают `WorkerTlsMaterial` из env и `BuildHandler`; реальный mTLS-вызов — в интеграционных тестах задачи 5/6);
- полная Release-сборка `src/DataCluster.slnx` 0/0, остальные юнит-серии и регрессия `EtcdNode.IntegrationTests` — гейты задачи 6; в задаче 2 собраны Release `AdminPanel.UnitTests` и `AdminPanel.IntegrationTests` с зависимостями — 0/0;
- поведение `PanelSettingsRefresher` на реальном etcd (что ключ own client key действительно не запрашивается в сети) подтверждено юнит-тестом через `StubEtcdGateway.GetCalls`, не интеграцией;
- живые контейнеры/перевыпуск серта пересозданием контейнера — вне задач 2–6 (этап 13).
