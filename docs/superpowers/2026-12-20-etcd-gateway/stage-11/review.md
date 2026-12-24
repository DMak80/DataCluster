# Ревью кода: задача 3 этапа 11 — Настройки/auth/HTTPS из env, удаление etcd-клиента из production панели

- **Вид ревью:** код, первое (REVIEW.md §5, §6, §7, §8).
- **Дата:** 2026-12-24.
- **Что ревьюится:** задача 3 плана `docs/superpowers/2026-12-20-etcd-gateway/stage-11/plan.md` (строки 1433–1742 и применимые §1–§6, §4.5, §11.3); коммит `a2283a6` (база `3d1e3d1`); diff-файл `/tmp/datacluster-lead/stage11-task3.diff` (полный diff `a2283a6`); отчёт исполнителя `docs/superpowers/2026-12-20-etcd-gateway/stage-11/task-3-report.md`.
- **Вне объёма:** задача 4 (`e5ab39e`), правка N1–N3 задачи 2 (`fd01726`), незакоммиченный `task-6-report.md`, `src/.idea/`; ранее принятые задачи 0/5/1/2; файлы вне diff `a2283a6`.
- **Статус:** ревью завершено.

## 1. Чек-лист ревью (результаты)

- [x] R0. Прочитаны правила, план (задача 3 + §1–§6, §4.5, §11.3), отчёт исполнителя, diff `a2283a6`, канон `arch/adminpanel/01-architecture.md`, `arch/adminpanel/02-etcd-contract.md`, `arch/etcdnode/00-etcd-contract.md` (§6.1/§7), `arch/adminpanel/README.md` §4, отчёты задач 2/4 в части контекста счётчиков.
- [x] R1. Auth/HTTPS из env: `AuthOptions` — `PasswordHash` с `[ConfigurationKeyName("password_hash")]` (`AuthOptions.cs:17–19`, diff `stage11-task3.diff:50–69`); маппинг `ADMINPANEL_AUTH__PASSWORD_HASH` → `AdminPanel:auth:password_hash` (`AdminPanelEnvironmentSource.cs:48–53`, тесты `AdminPanelEnvironmentSourceTests.cs:13–34`, `ApiOptionsTests.cs:51–78`); `AdminAuthenticator` — `IOptions<AuthOptions>`, `current.NetworkValid` + `PasswordHasher.IsCanonical(hash)`, fail-closed (`AdminAuthenticator.cs:18–42`); `PanelTlsOptions` — `[Config("AdminPanel:Tls")]`, `Cert`/`Key` (`PanelTlsOptions.cs:7–11`); `PanelTlsLoader` читает `tls.Value.Cert/Key` один раз (`PanelTlsLoader.cs:13–22,25–48`); `Program.cs:31,62–63` регистрирует `PanelTlsOptions` и hosted `PanelTlsLoader`; чтения etcd для настроек нет — refresher читает только `/settings/docker/network` через `data.ReadKeysAsync` (`PanelSettingsRefresher.cs:22,44–52`; старые ключи удалены, diff `:347–350`).
- [x] R2. Удаление etcd-клиента из production: `PanelSettingsRefresher` — только `IAdminPanelDataGateway` (`PanelSettingsRefresher.cs:16–22,41–58`); `PanelSettingsParser.Parse(PanelKey? network)` (`PanelSettingsParser.cs:8–12`); `PanelSettingsSnapshot(string? Network)` (`PanelSettingsSnapshot.cs:4–6`); `SnapshotBuilder` без `using DataCluster.Shared.Etcd.Client` (`SnapshotBuilder.cs:1–34`, diff `:425–434`); `EtcdOptions` — только `RefreshIntervalSeconds` (`EtcdOptions.cs:6–11`); `appsettings.json:2–5` — валидный JSON без `RequestTimeoutSeconds`; `DataCluster.AdminPanel.Etcd.csproj:7–10` — только `Core` и `Shared.Tls`; `Api.csproj:7–9`, `Core.csproj:7` — без `Shared.Etcd`; в `Program.cs:45–54` нет `AddHttpClient<EtcdGateway>`/`IEtcdGateway`; grep по production пуст для `DataCluster.Shared.Etcd|IEtcdGateway|EtcdGateway|EtcdEndpointFailover|EtcdUnreachableException|RequestTimeoutSeconds|AdminPanel:Etcd:Endpoints|ADMINPANEL_ETCD__ENDPOINTS|PasswordHashValid|PanelCertPem|PanelKeyPem`.
- [x] R3. Совместимость с каноном: `01-architecture.md:45–64` — хэш из env, §5 `:66–77` — серт/ключ из env один раз при старте, §8 `:109–137` — `PanelTlsOptions.Cert/Key`, `AuthOptions.PasswordHash` с `password_hash`, удалённый таймаут gateway, `RefreshIntervalSeconds` остаётся; `02-etcd-contract.md:13–16` — панель к etcd не подключается, `:24–44` — `/settings/adminpanel/**` входит в набор префиксов, но значения не разбираются, сеть читает тик настроек, `:123–139` — точные префиксы `keys` и сбойные тики; grep `arch/adminpanel` по старым ключам `RequestTimeoutSeconds|AdminPanel:Etcd:Endpoints|ADMINPANEL_ETCD__ENDPOINTS` пуст.
- [x] R4. env-контракт EtcdNode: `ServiceClientEnv.cs:16–18` — константы `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`; `:99–111` — чтение `SettingsKeys.AdminPanelPasswordHash/TlsCert/TlsKey` (`SettingsKeys.cs:16–18`, ключи `/settings/adminpanel/auth/passwordHash`, `/settings/adminpanel/tls/{cert,key}`) в эти env; `AdminPanelEnvironmentSource.cs:48–53` отображает их в `AdminPanel:auth:password_hash`, `AdminPanel:tls:cert`, `AdminPanel:tls:key`; `AuthOptions.cs:18` и `PanelTlsOptions.cs:10–11` — ровно эти поля; `EtcdNode`-файлы задачей 3 не менялись и в diff отсутствуют.
- [x] R5. Тесты: `PanelSettingsRefresherTests` 3→4 факта (`PanelSettingsRefresherTests.cs:13–94`; diff `:933–1033`), `PanelSettingsParserTests` 3→2 (`PanelSettingsParserTests.cs:8–32`; diff `:857–915`), `ApiOptionsTests` 1→2 (`ApiOptionsTests.cs:12,51`; diff `:815–842`), остальные изменённые файлы число фактов сохраняют (`AdminAuthenticatorTests.cs:22,32`, `AdminLoginServiceTests.cs:22,31`, `PanelTlsLoaderTests.cs:12,25,37`, `AdminPanelEnvironmentSourceTests.cs:12,36,54`, `PanelSettingsStoreTests.cs:7,19`; `SnapshotRefresherTests` — только удаление `StubEtcdGateway`/`using`, diff `:598–692`); чистый прирост +1. База 163 (`task-2-report.md:81`), фактические 164/0/0 (`task-3-report.md:108–110`), после N2 `fd01726` (+1) объединённое ожидание 165 (`task-2-report.md:194–195`). Skip/ignore/retry в изменённых тестах отсутствуют (diff не содержит `Skip`/`Ignore`, grep по unit-тестам не находит `[Fact(Skip`/`Retry` кроме `RetryAfterSeconds`). Адаптации без ослабления: `AdminAuthenticatorTests` расширены случаями null/битого хэша/сети (`:32–40`), `PanelSettingsParserTests` проверяет trim/кавычки и пустую сеть (`:9–31`), `PanelSettingsRefresherTests` проверяет единственный префикс и отсутствие auth/TLS-ключей (`:30,53–55`), `AdminPanelEnvironmentSourceTests`/`ApiOptionsTests` проверяют новые env-ключи и биндинг, интеграционные тесты используют тот же `data` и `discovery` с `agent.Url` (`CertChecksIntegrationTests.cs:21–40`, diff `:500–521`; `EtcdContainerFixture.cs:303–313`, diff `:481–495`).
- [x] R6. Границы diff `a2283a6`: в diff ровно 26 файлов — production 13 (`Https/PanelTlsOptions.cs` A; 12 M: `AdminAuthenticator.cs`, `AuthOptions.cs`, `AdminPanelEnvironmentSource.cs`, `PanelTlsLoader.cs`, `Program.cs`, `appsettings.json`, `DataCluster.AdminPanel.Etcd.csproj`, `EtcdOptions.cs`, `PanelSettingsParser.cs`, `PanelSettingsRefresher.cs`, `PanelSettingsSnapshot.cs`, `SnapshotBuilder.cs`), unit-тестов 9 (`Auth/AdminAuthenticatorTests.cs`, `Auth/AdminLoginServiceTests.cs`, `Etcd/SnapshotRefresherTests.cs`, `Https/PanelTlsLoaderTests.cs`, `Program/AdminPanelEnvironmentSourceTests.cs`, `Program/ApiOptionsTests.cs`, `Settings/PanelSettingsParserTests.cs`, `Settings/PanelSettingsRefresherTests.cs`, `Settings/PanelSettingsStoreTests.cs`), integration-тестов 4 (`DataCluster.AdminPanel.IntegrationTests.csproj`, `EtcdContainerFixture.cs`, `CertChecksIntegrationTests.cs`, `WorkerApiIntegrationTests.cs`); все перечислены в плане задачи 3 (`plan.md:1442–1470`); `arch/`, `frontend/`, `deploy/`, `docker/` в diff отсутствуют (diff `:1–1083`).
- [x] R7. Сборка по коду: `IAdminPanelDataGateway.ReadKeysAsync` возвращает `Result<KeysReadResult>` с `KeysReadResult.Items: IReadOnlyList<PanelKey>` и `Errors: IReadOnlyList<KeyParseError>` (`IAdminPanelDataGateway.cs:7–13`, `AdminPanelApiModels.cs:5–6`, `Core/PanelKey.cs:4`), используются `using DataCluster.AdminPanel.Etcd.Api`/`DataCluster.Shared.Core` (`PanelSettingsRefresher.cs:2–3`); `PanelTlsOptions`/`AuthOptions`/`PanelTlsLoader`/`AdminAuthenticator` типы и конструкторы совпадают с DI-регистрациями `Program.cs:28–33,45–75`; тестовые стабы реализуют все 4 метода интерфейса (`PanelSettingsRefresherTests.cs:98–122`), `Make` в тестах передаёт новые аргументы; `Shared.Tls`/`Microsoft.Extensions.Options` usings на месте (`PanelTlsLoader.cs:1–4`, `AdminAuthenticator.cs:1–4`); статических ошибок компиляции не найдено.
- [x] R8. Секреты/логи и ресурсы/отмена: `PanelSettingsRefresher.cs:45–48` логирует только `read.Error!.Message` и возвращает `Result.Failed`, `:44` передаёт `ct` в `ReadKeysAsync`; `PanelTlsLoader.cs:44–47` сохраняет прежний warning-шаблон с `e.Message` без содержимого PEM/ключей; `AdminAuthenticator.cs:26–36` логирует только общие warning-сообщения, хэш не выводится; `PeriodicTimer` в refresher с `using` (`:33–38`), `PanelTlsLoader` таймер удалён (`ExecuteAsync` возвращает `Task.CompletedTask`, `:18–22`); секретов в новых строках/тестах нет (тестовые `$sha256$x`, `CERT`, `KEY`, `adminpw` — фикстуры).
- [x] R9. Сформированы вердикт, счётчики по важностям, пункты по форме §6/§7, непроверенное.

## 2. Что сверялось

- **План:** `stage-11/plan.md`: §1 (цель/границы этапа, счётчики 122→155→164→165→160 unit, 9→10 integration — строки 116–118), §2 (что не делается), §4.5 «Настройки/auth/HTTPS из env» (612–666), задача 3 (1433–1742), §11.3 (счётчики юнит-серий, 2250–2290).
- **Канон:** `arch/adminpanel/01-architecture.md` §2, §4, §5, §7, §8; `arch/adminpanel/02-etcd-contract.md` §1, §2, §5, §6, §7; `arch/adminpanel/README.md` §4; `arch/etcdnode/00-etcd-contract.md` §6.1, §7; `arch/etcdnode/processes/e-services.md` §3 (имена env). Спека отдельно не перечитывалась — сверка по принятому плану и канону.
- **Код `a2283a6`:** diff-файл `/tmp/datacluster-lead/stage11-task3.diff` (1083 строки) — все изменения задачи 3; production-файлы `AdminPanel.Api` (`Program.cs`, `AuthOptions.cs`, `AdminAuthenticator.cs`, `Https/PanelTlsOptions.cs`, `Https/PanelTlsLoader.cs`, `Configuration/AdminPanelEnvironmentSource.cs`, `appsettings.json`), `AdminPanel.Etcd` (`EtcdOptions.cs`, `Settings/PanelSettingsSnapshot.cs`, `Settings/PanelSettingsParser.cs`, `Settings/PanelSettingsRefresher.cs`, `SnapshotBuilder.cs`, `DataCluster.AdminPanel.Etcd.csproj`), `Core.csproj`, `Api.csproj`; unit-тесты (9 файлов) и integration-тесты (4 файла) из diff.
- **Контракт EtcdNode:** `ServiceClientEnv.cs`, `SettingsKeys.cs` (не изменялись задачей 3; проверено соответствие имён).
- **Контекст счётчиков:** `task-2-report.md:81,159,194–195`, `task-4-report.md:111,138–140` (вне объёма задачи 3, только для сверки арифметики).
- **Вне объёма:** задача 4 (`e5ab39e`), правка N1–N3 задачи 2 (`fd01726`), `task-6-report.md`, `src/.idea/`. Замечено попутно: `src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs:19` (трек A) по-прежнему задаёт `ADMINPANEL_ETCD__ENDPOINTS__{k-1}`; по плану §2 файлы `StartupPanel.*` в задачу 3 не входят и не менялись — на вердикт задачи 3 не влияет, отдельный вопрос вне объёма.

## 3. Метод

- Прочитаны diff `a2283a6`, план задачи 3 с §4.5, канон `arch/adminpanel/**` и `arch/etcdnode/00-etcd-contract.md`, production-файлы и тесты (где файлы позже изменены задачей 4/правкой задачи 2 — доказательства по задаче 3 берутся из diff-файла/коммита `a2283a6`, текущее состояние использовано для неизменённых после задачи 3 файлов и для проверки отсутствия остатков).
- Выполнены только чтение и grep-поиск по файлам; сборка, тесты, docker и любые команды (включая git) ревьюером **не запускались** (REVIEW.md §3.1, §5.2). Всё, что требует исполнения, помечено в §4 как непроверенное.

## 4. Вердикт

**Принимается.**

| Важность | Количество |
|---|---:|
| Критично | 0 |
| Высокая | 0 |
| Средняя | 0 |
| Низкая | 0 |
| NIT | 0 |

Открытых пунктов нет.

**Примечание по счётчику (не дефект кода и не открытый пункт):** на коммите `a2283a6` фактическая база `3d1e3d1` содержала 163 теста (`task-2-report.md:81`); чистый прирост задачи 3 ровно +1 (см. R5), поэтому на `a2283a6` — 164 (`task-3-report.md:108–110`, `140–142`). Правка N2 задачи 2 (`fd01726`) добавила ещё один факт уже после задачи 3; объединённое состояние после задач 2 (с N2), 3 и 4 даёт 160 (`task-2-report.md:194–195`, `task-4-report.md:111`), то есть ожидание плана 165 после задачи 3 относится к объединённому состоянию с N2, а не к изолированному `a2283a6`. Отчёт исполнителя называет ожиданием 164 (по состоянию плана на момент исполнения); на код и критерий «+1 к фактической базе» это не влияет.

**Непроверенное (чтением не подтверждается):**
- Release-сборка `src/DataCluster.slnx` 0/0 и прогон `AdminPanel.UnitTests` 164/0/0 на `a2283a6` — по отчёту исполнителя (`task-3-report.md:90–110`); ревьюер не запускал. Статически проверены типы/сигнатуры/DI и арифметика фактов.
- `AdminPanel.IntegrationTests` в задаче 3 не запускались (отчёт `task-3-report.md:152–156`); рантайм адаптированных интеграционных сценариев и требование плана 9/0/0 не подтверждены. В задаче 4 на объединённом состоянии 10/10 (`task-4-report.md:114–116,138–140`), но это вне объёма задачи 3.
- `DataCluster.E2ePrepare`, compose-приёмка, регрессия `EtcdNode.IntegrationTests` и остальные юнит-серии — зона задачи 6; не проверялись.
- Красная фаза зафиксирована одной ошибкой `CS0246 PanelTlsOptions` (`task-3-report.md:49–55`), а не полным набором ожидаемых ошибок плана; это форма лога сборки, не поведенческий факт; тесты не запускались — не проверялось.

## 5. Проверка пунктов предыдущего ревью

Первое ревью задачи 3 — пунктов предыдущего ревью нет.

## 6. Пункты

Нет.

## 7. Итог

- Все пункты задачи 3 закрыты по коду: настройки/auth/HTTPS читаются из env контрактными именами и один раз при старте; сеть читается через `keys` только по `/settings/docker/network`; production-проекты панели свободны от `Shared.Etcd`/`IEtcdGateway`/`EtcdGateway`; старые опции и настройки удалены; тесты адаптированы без ослабления, чистый прирост +1 факт; границы diff соответствуют плану.
- Счётчики: Критично 0, Высокая 0, Средняя 0, Низкая 0, NIT 0. Открытых пунктов нет.
- Задача 3 может быть принята. Отчёт исполнителя и план сходятся по существу с учётом хронологии счётчика (164 на `a2283a6` из базы 163; 165 в объединённом состоянии после `fd01726`); исполнение сборки/юнит-тестов/интеграции ревьюером не проверялось (см. §4).
