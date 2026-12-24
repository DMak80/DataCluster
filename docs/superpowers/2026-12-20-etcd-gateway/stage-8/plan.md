# Этап 8 — Пароль оператора + временный CA: план

Ветка задачи: `feat-etcd-gateway`.
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
Образцы формата и глубины: [`../stage-5/plan.md`](../stage-5/plan.md), [`../stage-7/plan.md`](../stage-7/plan.md).
Этап: 8 — «Пароль оператора + временный CA» (трек A, StartupPanel).
Зависимость: этап 3 [→ 3] — принят (как и этапы 1, 2, 4–7).
Базовый коммит этапа 8: `64ca91d4f87ab471070ec4d807f64cfc75c63706` (HEAD ветки на начало этапа 8; проверено `git log -1`: «Этап 7: код-ревью реализации (первое) — принимается, замечаний и открытых пунктов 0»; `git status --short`: только чужой untracked `src/.idea/`).
Статус: план на ревью.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Исходное состояние и расхождения](#2-исходное-состояние-и-расхождения)
3. [Контрактные решения плана](#3-контрактные-решения-плана)
4. [Карта «спека → задачи»](#4-карта-спека--задачи)
5. [Задачи](#5-задачи)
6. [Проверки (гейты)](#6-проверки-гейты)
7. [Риски и непроверенное](#7-риски-и-непроверенное)
8. [Открытые вопросы](#8-открытые-вопросы)
9. [Передача этапам 9–13](#9-передача-этапам-913)

## 1. Цель и границы этапа

### 1.1. Цель

Реализовать формулировку спеки §7 «Этап 8»: «**Пароль оператора + временный CA.**
Установка пароля в стартовой панели; генерация временного CA и клиентского
сертификата для себя. [→ 3]», раскрытую в спеке §3.3, §3.6, §4.2, §6.2, §7 и
каноне:

- `arch/startup-panel/02-api.md` §2 (поля `password` и `etcdPassword`),
  §4 (static UI);
- `arch/startup-panel/03-startup-process.md` §3 (шаг `tls-settings`: проверка
  ДВУХ паролей, генерация временного CA и бутстрап-клиентского серта);
- `arch/startup-panel/04-tls-zip.md` §1 (параметры временного CA и
  бутстрап-клиентского серта, отдельная пара в памяти прогона) и §2
  (`etcdPassword` в `settings.json` ZIP);
- `arch/startup-panel/01-module.md` §4 (секреты не пишутся в логи/detail);
- `arch/etcdnode/09-api-sections.md` §4 (бутстрап-исключение: временный CA,
  клиентский серт панели CN `seed`, EKU `clientAuth`, только
  `POST /api/etcd/password` на seed);
- `arch/etcdnode/10-etcd-auth.md` §3–§5 (пароль задаёт оператор; передача
  пароля — только HTTP-вызовом, не через env).

Что именно входит в этап 8:

1. **Пароль etcd оператора (`etcdPassword`)** — отдельное поле параметров
   формы StartupPanel:
   - `StartupParameters.EtcdPassword` (строка, по умолчанию пустая), хранение
     только в памяти панели (`StartupParametersStore`), `PUT /api/startup`
     допускает пустое значение (как и `password`), `GET /api/startup` отдаёт
     поле в составе параметров;
   - UI стартовой панели: поле ввода пароля etcd без эха рядом с полем пароля
     контура; загрузка/сохранение через существующие `/api/startup`;
   - проверка при старте НОВОГО контура в шаге `tls-settings`: пустой
     `EtcdPassword` → `Failed` с `detail` «пароль etcd обязателен» (как
     `password` → «пароль обязателен»); при `already-running` пароль etcd не
     используется и не валидируется;
   - ZIP export/import: `etcdPassword` входит в `settings.json` открытым
     текстом (как `password`), импорт восстанавливает его; архив без
     `etcdPassword` (старые выгрузки) импортируется с пустым значением;
   - `etcdPassword` не попадает в `detail` шагов, логи и env контейнеров
     (в seed он передаётся только HTTP-вызовом `POST /api/etcd/password` —
     этап 9; на этапе 8 env seed не меняется).
2. **Временный CA и бутстрап-клиентский серт панели**:
   - генератор `TlsGenerator.GenerateBootstrap()` на управляемом .NET:
     временный CA CN `datacluster-bootstrap-ca`, RSA 4096, самоподписанный,
     срок 1 день; подписанный им клиентский серт панели CN `seed`, RSA 2048,
     EKU `clientAuth`, срок 1 день, без SAN;
   - отдельный тип `BootstrapTlsPackage` в памяти (`BootstrapCaCertPem`,
     `BootstrapCaKeyPem`, `BootstrapClientCertPem`, `BootstrapClientKeyPem`);
   - генерация на КАЖДОМ старте нового контура в шаге `tls-settings` (вместе
     с runtime-пакетом), хранение только в памяти панели/прогона, очистка
     старого бутстрап-материала в начале каждого прогона; в ZIP не входит;
   - при пустом `EtcdPassword` (или пустом `password`) бутстрап-материал не
     генерируется: шаг `tls-settings` падает до генерации.
3. **Канон до кода (задача 0, spec-first)**: снять оставшиеся маркеры
   «вопрос 8.4» и «вопрос 8.5» в `arch/startup-panel/04-tls-zip.md`, зафиксировать
   параметры временного CA и бутстрап-клиентского серта (CN, RSA, срок 1 день),
   полный список имён полей `Bootstrap*` и место `etcdPassword` в
   `settings.json`.
4. **Тесты StartupPanel** (юнит-серии): параметры/валидация, ZIP, шаг
   `tls-settings`, API `/api/startup` + `/api/export`, генератор TLS, жизненный
   цикл бутстрап-материала; обновление существующих тестовых хелперов, которым
   теперь нужен непустой `EtcdPassword` для нового контура.
5. **Гейты** (AGENTS.md): Release-сборка → юнит-серии (вкл. панель) →
   `DataCluster.E2ePrepare` (три образа) → интеграционная серия EtcdNode →
   сокращённый приёмочный прогон стартовой панели в объёме этапа 8 (compose →
   проверки API/UI/`etcdPassword`/export → штатный отказ `tls-settings` при
   пустом `etcdPassword` → stop → зачистка без остатков; см. §6 п.7);
   зачистка/телеметрия. **Решение пользователя (2026-12-24):** полный
   приёмочный прогон стартовой панели (подъём compose → старт контура →
   проверки → повторный старт → export → stop → зачистка без остатков)
   выполняется после этапа 9 в рамках одного трека 8→9; на этапе 8 он
   невозможен без работ этапа 9 (публикация API seed на loopback, вызов
   `POST /api/etcd/password`, env seed). Сокращённый гейт этапа 8 — явно
   согласованный гейт приёмки этапа 8; полный прогон не откладывается молча
   на этап 13.

### 1.2. Что НЕ делается (вне этапа 8)

- **Этап 9 — бутстрап.** Не реализуются: публикация API seed на host loopback
  (`127.0.0.1:<host-port>:8080`), вызов `POST /api/etcd/password` (13-й шаг
  `etcd-password`), env seed `ETCDNODE_BOOTSTRAP_CA_PEM`, серверный TLS-материал
  seed для бутстрапа, `extra_hosts: host.docker.internal:host-gateway` в
  `deploy/startup-panel/docker-compose.yml`, бутстрап-клиент EtcdNode API.
  В этапе 8 `StepIds`/`StartupRunState` остаются 12 шагов (13-й шаг добавит
  этап 9); `SeedSpecBuilder` не меняется (кроме уже принятого этапом 7
  `RestartPolicy: "no"`); `deploy/startup-panel/**` и `docker/startup-panel/**`
  не меняются.
- **Этапы 10–11** — AdminPanel (discovery, `/api/admin-panel/*`, удаление
  etcd-клиента) — не входят; `arch/adminpanel/**`, `src/DataCluster.AdminPanel.*`,
  `src/DataCluster.AdminPanel.Etcd` не меняются.
- **Этап 12** — тестовый харнесс в роли seed; **этап 13** — интеграционные
  покрытия §6.2 и финальная приёмка — не входят. Полный приёмочный прогон
  панели по решению пользователя (2026-12-24) выполняется после этапа 9 в
  рамках одного трека 8→9 (см. §6 п.7, §9).
- Не меняются: `arch/etcdnode/**` (канон приёма временного CA уже принят на
  этапе 2; задача 0 правит только `arch/startup-panel/04-tls-zip.md`),
  `src/DataCluster.EtcdNode.*`, `src/DataCluster.Shared.*`,
  `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs`,
  `src/DataCluster.StartupPanel.Core/Zip/StartupZipCodec.cs` (код не меняется:
  новое свойство параметров сериализуется автоматически; меняются только
  тесты), `src/DataCluster.StartupPanel.Core/PasswordHasher.cs`,
  `src/DataCluster.StartupPanel.Core/StartupDefaults.cs`,
  `deploy/**`, `docker/**`, `frontend/**`, чужие `src/.idea/` и планы других
  этапов.
- Не вводятся: новые численные бюджеты/таймауты, новые фоновые циклы, новые
  ключи etcd, новые доменные метрики, P/Invoke, новые пакеты (кроме уже
  централизованно объявленного `Microsoft.AspNetCore.Mvc.Testing` для
  API-тестов StartupPanel), изменение форматов ключей etcd или `/settings/**`.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Задача 0 выполнена первой: `arch/startup-panel/04-tls-zip.md` не содержит
   маркеров «вопрос 8.4/8.5», фиксирует параметры временного CA
   (`CN datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок 1 день),
   бутстрап-клиентского серта (CN `seed`, RSA 2048, срок 1 день, EKU
   `clientAuth`), полный набор полей `BootstrapCaCertPem`, `BootstrapCaKeyPem`,
   `BootstrapClientCertPem`, `BootstrapClientKeyPem`, а также
   `etcdPassword` в `settings.json` открытым текстом.
2. В коде:
   - `StartupParameters.EtcdPassword` (по умолчанию `string.Empty`), JSON
     camelCase `etcdPassword`; `StartupParameters.Validate()` допускает пустой
     `EtcdPassword`; `StartupOrchestrator.TlsSettingsAsync` проверяет
     `Password` («пароль обязателен»), затем `EtcdPassword` («пароль etcd
     обязателен»), затем генерирует TLS и бутстрап-материал;
   - `TlsGenerator.GenerateBootstrap()` возвращает `BootstrapTlsPackage` с
     временным CA и клиентским сертом CN `seed`/EKU `clientAuth`/срок 1 день;
     `StartupParametersStore` хранит `Bootstrap` в памяти, имеет
     `SetBootstrap`/`ClearBootstrap`; оркестратор очищает старый бутстрап в
     начале прогона и заполняет новым на `tls-settings`; в ZIP бутстрап не
     входит;
   - `index.html` содержит поле `etcd-password` типа `password`, загружает и
     сохраняет `etcdPassword`; `Program.cs` не меняет HTTP-контракт, добавляет
     только `public partial class Program;` для тестового хоста;
   - `etcdPassword` не попадает в `detail` шагов, логи, env seed.
3. Тесты: `DataCluster.StartupPanel.UnitTests` — **131 passed / 0 failed /
   0 skipped** (база после этапа 7 — 111; +11 в задаче 1, +9 в задаче 2);
   остальные юнит-серии без изменений счётчиков (Shared.Etcd 126, EtcdNode 511,
   Shared.Core 70, Shared.Docker 82, Shared.Metrics 28, AdminPanel 96);
   `DataCluster.EtcdNode.IntegrationTests` — 93 passed / 0 failed / 0 skipped
   (без изменений).
4. Гейт панели/развёртывания пройден на свежем Release: Release-сборка 0/0 →
   юнит-серии `--no-build` → `DataCluster.E2ePrepare` (три образа) →
   интеграционная серия EtcdNode `--no-build` → сокращённый приёмочный прогон
   стартовой панели в объёме этапа 8 (compose → проверки API/UI/пароля →
   export `etcdPassword` в `settings.json` → штатный отказ `tls-settings` при
   пустом пароле etcd → stop → зачистка без остатков; импорт без `tls/`
   отклоняется 400, восстановление полного ZIP — unit-тест
   `Roundtrip_KeepsEtcdPassword`; см. §6 п.7) — отдельными командами,
   env-префикс при команде, полные логи в файлы, зачистка и телеметрия,
   скипов нет. Полный приёмочный прогон стартовой панели (compose → старт
   контура → проверки → повторный старт → export → stop → зачистка)
   выполняется после этапа 9 в рамках одного трека 8→9 (решение пользователя
   2026-12-24; §6 п.7, §9) и не входит в сокращённый гейт этапа 8.
5. Границы диффа: ровно пути §6 п.1 (19 путей `arch/`, `src/` + план/отчёт
   ревью); остальной `StartupPanel.*`, `AdminPanel.*`, `EtcdNode.*`, `Shared.*`,
   `deploy/**`, `docker/**` не меняются.
6. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Исходное состояние и расхождения

### 2.1. Что уже есть в коде (вход этапа 8, HEAD `64ca91d`)

**Параметры формы и хранение:**

- `src/DataCluster.StartupPanel.Core/StartupParameters.cs:11-42`:
  - свойства `Network` (`:14`), `NodeCount` (`:18`), `Password` (`:22`),
    `TlsMode` (`:26`), `Docker` (`:30`);
  - `Validate()` (`:34-41`): проверяет `Network` непустой, `NodeCount` 1..7,
    `Docker.Validate()`; пароли не валидирует (пустой `Password` допускается,
    ошибка возникает на шаге `tls-settings`).
  - Поля `EtcdPassword` **нет**.
- `src/DataCluster.StartupPanel.Core/StartupParametersStore.cs:8-57`:
  - хранит `_current` (`:11`) и `_tls` (`:12`) в памяти; `Current` (`:15-24`),
    `Tls` (`:27-36`), `Update` (`:39-46`), `SetTls` (`:49-56`).
  - Хранилища бутстрап-материала **нет**.
- `src/DataCluster.StartupPanel.Core/PasswordHasher.cs:8-15`: хэш пароля панели
  `SHA-256(UTF8(password + network))`; `EtcdPassword` не участвует и не должен.

**HTTP API и UI:**

- `src/DataCluster.StartupPanel.Api/Program.cs`:
  - DI (`:23-27`): `StartupParametersStore`, `StartupRunState`,
    `IStartupDocker` (`new ContourDocker()`), `StartupOrchestrator`,
    `PanelSelfStop`;
  - `GET /api/startup` (`:39`) возвращает `store.Current`;
  - `PUT /api/startup` (`:42-49`) валидирует `parameters.Validate()` и делает
    `store.Update(parameters)`;
  - `GET /api/export` (`:115-119`) вызывает
    `StartupZipCodec.Export(store.Current, store.Tls)`;
  - `POST /api/import` (`:122-145`) вызывает `StartupZipCodec.Import`, затем
    `store.Update(parameters)` и `store.SetTls(tls)` при наличии;
  - `POST /api/start` (`:62-70`) берёт `store.Current`, валидирует и запускает
    `StartupOrchestrator.TryStart(parameters)`;
  - тип `Program` не объявлен `partial` (в конце файла только
    `DockerCheckRequest` — `:151`).
- `src/DataCluster.StartupPanel.Api/wwwroot/index.html`:
  - форма параметров `:86-110`: `network` (`:89`), `node-count` (`:93`),
    `tls-mode` (`:97-100`), `password` (`:103-104`), `tls-file` (`:108`);
  - загрузка `loadParameters` (`:258-265`): `password` берётся из
    `p.password` (`:263`);
  - сохранение `saveParameters` (`:267-286`): payload содержит `password`
    (`:272`), `etcdPassword` отсутствует.
  - Поля `etcd-password` **нет**.

**TLS-генератор и ZIP:**

- `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs`:
  - константы `CaCn`/`ServerCn`/`ClientCn`/`CaKeyBits`/`LeafKeyBits`/`Days`
    (`:13-18`), `ServerSanDns` (`:21-27`);
  - `Generate()` (`:29-87`): install CA CN `datacluster-install-ca` (RSA 4096,
    3650 дней), серверный серт CN `etcdnode`, клиентский серт CN `seed`
    (RSA 2048, 3650 дней, EKU `clientAuth`), закрытые ключи;
  - `WithPanelCertificate` (`:92-122`): самоподписанный серт панели;
  - `GenerateSerial` (`:124-131`).
  - Генератора временного CA и бутстрап-клиентского серта **нет**.
- `src/DataCluster.StartupPanel.Core/Tls/TlsPackage.cs:7-15`: запись
  `TlsPackage` (`CaPem`, `ServerCertPem`, `ServerKeyPem`, `ClientCertPem`,
  `ClientKeyPem`, `CaKeyPem?`, `PanelCertPem?`, `PanelKeyPem?`). Отдельного
  бутстрап-типа **нет**.
- `src/DataCluster.StartupPanel.Core/Zip/StartupZipCodec.cs`:
  - JSON-опции (`:23-29`): camelCase, `PropertyNameCaseInsensitive = true`,
    `JsonStringEnumConverter`;
  - `Export` (`:33-56`): пишет `settings.json` (сериализует
    `StartupParameters`) и при готовом TLS — ровно 6 файлов `tls/*`;
  - `Import` (`:60-114`): десериализует `settings.json` в
    `StartupParameters`, валидирует, читает 6 файлов `tls/*`; новые свойства
    `StartupParameters` подхватываются автоматически.
  - Код для `etcdPassword` менять не нужно; нужны тесты.

**Оркестратор:**

- `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`:
  - поля (`:19-27`): `_store`, `_state`, `_dockerFactory`, `_timeProvider`,
    `_running`, `_currentStep`, `_network`, `_engineError`, `_seedEnv`;
  - `TryStart` (`:46-57`): валидирует `parameters.Validate()`, ставит
    `_running`, `_state.BeginRun()`, запускает `RunAsync(parameters)`;
  - `RunAsync` (`:59-111`): сбрасывает `_seedEnv = null` (`:62`), создаёт
    движок, проходит шаги, при ошибке — зачистка и `MarkFailed`;
  - `TlsSettingsAsync` (`:262-282`): проверяет `string.IsNullOrEmpty(parameters.Password)`
    (`:267-268`, detail «пароль обязателен»), выбирает `TlsMode.Import` →
    `_store.Tls` или `TlsGenerator.Generate()`, проверяет наличие пакета
    (`:273-275`), определяет host (`:277`), добавляет серт панели (`:278`),
    `_store.SetTls(runtimeTls)` (`:279`), `_seedEnv = SeedSpecBuilder.BuildEnv(...)`
    (`:280`), `MarkOk(step, $"TLS: {parameters.TlsMode}, N={parameters.NodeCount}")`
    (`:281`);
  - `SeedCreateAsync` (`:284-309`): использует `_store.Tls` и `_seedEnv`,
    создаёт `etcd-seed` через `SeedSpecBuilder.BuildSpec`;
  - `AlreadyRunningAsync` (`:183-240`): при живом контуре возвращает `true`
    до шагов 3–12; `tls-settings` не исполняется.
  - Проверки `EtcdPassword` и генерации бутстрап-материала **нет**.
- `src/DataCluster.StartupPanel.Core/State/StepIds.cs:3-44`: 12 шагов
  (`docker-check` … `verify`), шага `etcd-password` нет (этап 9).
- `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs:18-116`:
  `BuildEnv` содержит `ETCDNODE_API_TLS_*`, `ETCDNODE_API_TLS_CLIENT_CA_KEY`,
  `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH`, `ETCDNODE_ADMINPANEL__TLS__*`;
  `ETCDNODE_BOOTSTRAP_CA_PEM` и пароля etcd нет (этап 9; этап 8 файл не
  трогает).

**Тесты StartupPanel (база 111 passed / 0 failed / 0 skipped, этап 7):**

- `StartupParametersDefaultsTests.cs:5-54`: дефолты формы (`Password` пустой,
  `:12`), диапазон `NodeCount` (`:15-22`), полный список `StartupDefaults`
  (`:29-54`). `EtcdPassword` не проверяется.
- `PasswordHashTests.cs:3-35`: пустой `Password` допускается `Validate`
  (`:5-11`), хэш (`:13-34`).
- `StartupZipCodecTests.cs:5-291`: roundtrip настроек и сертов (`:11-30`),
  ровно 6 файлов TLS без серта панели (`:32-48`), пароль и `ca.key` (`:50-61`),
  fail-fast импорта (`:63-130`), docker-настройки (`:132-175`), camelCase
  (`:177-200`), PascalCase-импорт (`:202-218`), невалидные настройки
  (`:272-290`). `etcdPassword` не проверяется.
- `PanelReadyTests.cs:4-154`:
  - `Valid()` (`:6-9`): `Password = "secret"`, `EtcdPassword` не задан;
  - `TlsSettings_EmptyPassword_FailsWithDetailPasswordRequired` (`:31-43`);
  - `TlsSettings_DetailDoesNotContainPassword` (`:45-55`);
  - `TlsSettings_FillsRuntimePackageAndSeedEnv` (`:57-78`);
  - `PanelReady_WaitsForRunningHealthyPanel` (`:80-91`);
  - `PanelReady_Timeout_FailsRun` (`:93-128`);
  - `PanelReady_RequiresExactName` (`:130-153`).
- `StartupOrchestratorTests.cs:4-289`:
  - `Valid(int nodeCount = 3)` (`:6-9`): `Password = "secret"`, без
    `EtcdPassword`;
  - `HappyPath_CompletesWithAllStepsOk` (`:46-63`, ждёт 12 шагов, `:54`);
  - `HappyPath_GeneratesTlsIntoStore` (`:65-79`);
  - `AlreadyRunning_*` (`:81-160`), `EngineCreationFails_RunFailsAndRunningResets`
    (`:162-182`), `StepFailure_CleansEverything_AndFailsRun` (`:184-205`),
    `DockerCheck_*` (`:207-235`), `CleanupRepeat_*` (`:237-252`),
    `SecondStart_WhileRunning_IsRejected` (`:254-275`),
    `Start_WithInvalidNodeCount_IsRejected` (`:277-288`).
- `AdminPanelRepairTests.cs:4-279`: `Valid()` (`:6-9`) без `EtcdPassword`;
  тесты ветки `already-running` и ремонта панели.
- `SeedEnvTests.cs:3-113`: `PasswordParameters` (`:6`) с `Password = "secret"`,
  без `EtcdPassword`; `Env_DoesNotContainPlainPassword` (`:83-89`) проверяет
  отсутствие `secret` и ключа `ETCDNODE_ADMINPANEL__AUTH__PASSWORD`; ключей
  `ETCDNODE_BOOTSTRAP_CA_PEM`/`ETCDNODE_ETCD_PASSWORD` нет.
- `TlsGeneratorTests.cs:6-151`: CN (`:8-15`), SAN (`:17-33`), EKU (`:35-48`),
  цепочка (`:50-69`), ключи (`:71-77`), `CaKeyPem` (`:79-84`), серт панели
  (`:86-141`). Тестов временного CA/бутстрап-серта нет.
- `DataCluster.StartupPanel.UnitTests.csproj:1-37`: ссылка только на
  `DataCluster.StartupPanel.Core` (`:23`), пакета
  `Microsoft.AspNetCore.Mvc.Testing` и ссылки на `DataCluster.StartupPanel.Api`
  нет.

**Канон (уже принят этапом 2, но с двумя маркерами):**

- `arch/startup-panel/04-tls-zip.md:20`: «временный CA (бутстрап) | параметры —
  вопрос 8.4; генерируется КАЖДЫМ стартом; только в памяти прогона; в ZIP не
  входит…» — маркер **не разрешён**.
- `arch/startup-panel/04-tls-zip.md:21`: бутстрап-клиентский серт — «CN `seed`,
  EKU `clientAuth`…; только в памяти прогона; в ZIP не входит» — нет
  RSA/срока.
- `arch/startup-panel/04-tls-zip.md:38-41`: перечислены только
  `BootstrapCaKeyPem`, `BootstrapClientCertPem`, `BootstrapClientKeyPem`;
  публичная часть временного CA (`BootstrapCaCertPem`) не названа.
- `arch/startup-panel/04-tls-zip.md:60`: «`etcdPassword` — вопрос 8.5» —
  маркер **не разрешён**; при этом строки `:48`, `:63` уже включают
  `etcdPassword` в `settings.json`, а `:84-87` описывают импорт.
- `arch/startup-panel/02-api.md:20-21,30-40,118-128`,
  `03-startup-process.md:39,58-72`, `01-module.md:13,68-70`,
  `arch/etcdnode/09-api-sections.md:54-71`,
  `arch/etcdnode/10-etcd-auth.md:44-53,87-104` — контракт этапа 8 уже описан
  и не требует изменений (кроме `04-tls-zip.md`).

### 2.2. Что переделывается, переносится, добавляется

| Область | Сейчас | После этапа 8 |
|---|---|---|
| `StartupParameters` | `Password`, без `EtcdPassword` | + `EtcdPassword` (по умолчанию `""`), `Validate` по-прежнему допускает пустые пароли |
| `StartupOrchestrator.TlsSettingsAsync` | проверяет только `Password` | проверяет `Password`, затем `EtcdPassword` («пароль etcd обязателен»), затем TLS + бутстрап-материал |
| `StartupParametersStore` | `Current`, `Tls` | + `Bootstrap`, `SetBootstrap`, `ClearBootstrap` (память, не ZIP) |
| `TlsGenerator` | install CA/серты/панель | + `GenerateBootstrap()`: временный CA CN `datacluster-bootstrap-ca` RSA 4096 1 день + клиентский серт CN `seed` RSA 2048 EKU `clientAuth` 1 день |
| `Tls/` | `TlsPackage` | + `BootstrapTlsPackage` (4 поля `Bootstrap*`) |
| `index.html` | поле `password` | + поле `etcd-password` (type=password), load/save |
| `Program.cs` | без `partial Program` | + `public partial class Program;` (для API-тестов); endpoints не меняются |
| ZIP | `password` в `settings.json` | + `etcdPassword` в `settings.json` (код не меняется, тесты) |
| `StepIds`/шаги | 12 шагов | остаются 12 (13-й `etcd-password` — этап 9) |
| `SeedSpecBuilder`/env seed | без `ETCDNODE_BOOTSTRAP_CA_PEM` | без изменений (этап 9) |

### 2.3. Расхождения канона, закрываемые задачей 0

1. `arch/startup-panel/04-tls-zip.md:20` — маркер «вопрос 8.4» вместо
   параметров временного CA. Ответ зафиксирован ещё планом этапа 2 (§8.4,
   §7.7): CN `datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок
   1 день; после приёмки этапа 2 маркер разрешим (так прямо указано в
   `stage-2/review.md:394-398`).
2. `arch/startup-panel/04-tls-zip.md:21` — у бутстрап-клиентского серта не
   зафиксированы RSA и срок; по контракту этапа 8 это RSA 2048 и срок 1 день
   (короткоживущий временный материал; CN `seed`, EKU `clientAuth` — из
   `arch/etcdnode/09-api-sections.md` §4).
3. `arch/startup-panel/04-tls-zip.md:38-41` — в списке полей отсутствует
   публичная часть временного CA; контракт этапа 8 требует
   `BootstrapCaCertPem` (публичная часть), `BootstrapCaKeyPem`,
   `BootstrapClientCertPem`, `BootstrapClientKeyPem`.
4. `arch/startup-panel/04-tls-zip.md:60` — маркер «вопрос 8.5» вместо решения:
   `etcdPassword` включается в `settings.json` открытым текстом рядом с
   `password` (прочтение плана этапа 2 §8.5 принято лидом, `stage-2/plan.md:1064-1068`).

## 3. Контрактные решения плана

### 3.1. `etcdPassword`: семантика, API, UI, ZIP

- Поле `StartupParameters.EtcdPassword` (C# `string`, инициализация
  `string.Empty`). JSON API: `etcdPassword` (camelCase по умолчанию ASP.NET
  Core / `StartupZipCodec`).
- `PUT /api/startup`:
  - принимает `etcdPassword` любой строкой, включая пустую; `Validate()` его не
    проверяет (как и `Password`), поэтому пустой `etcdPassword` не даёт 400 на
    `PUT`/`POST /api/start` — он доводит прогон до шага `tls-settings`, где
    новый контур получает `Failed` с `detail` «пароль etcd обязателен»;
  - сохраняет параметры в памяти через `store.Update` (без персистентности).
- `GET /api/startup`: возвращает `etcdPassword` в составе `StartupParameters`
  (как `password`; вход без эха в UI).
- UI (`wwwroot/index.html`): поле `etcd-password` типа `password` с
  `autocomplete="new-password"`, подпись «Пароль etcd»; загружается из
  `p.etcdPassword ?? ''`, сохраняется в payload `etcdPassword`.
- ZIP:
  - `settings.json` содержит `"etcdPassword":"…"` (открытым текстом, как
    `password`; канон `04-tls-zip.md` §2);
  - `Import` восстанавливает `EtcdPassword`; отсутствие поля в старом архиве
    даёт `string.Empty` (дефолт свойства), импорт не падает;
  - временный CA/бутстрап-серт в ZIP не входят и при импорте не требуются.
- Секреты: значение `EtcdPassword` не пишется в `detail` шагов, `lastError`,
  логи и env; `PasswordHasher` продолжает считать хэш только от `Password` +
  `Network`.
- Порядок проверок в `tls-settings`: сначала `Password` («пароль обязателен»),
  затем `EtcdPassword` («пароль etcd обязателен»). При `already-running` шаг
  `tls-settings` не исполняется, поэтому оба пароля не валидируются (канон
  `03-startup-process.md:84-87`).

### 3.2. Временный CA и бутстрап-клиентский серт

- Генератор: `TlsGenerator.GenerateBootstrap()` — чистый управляемый .NET
  (`CertificateRequest`, RSA), без openssl/CLI/P/Invoke, по образцу
  `TlsGenerator.Generate()`.
- Временный CA:
  - Subject `CN=datacluster-bootstrap-ca` (`TlsGenerator.BootstrapCaCn`);
  - RSA 4096 (`TlsGenerator.CaKeyBits`), SHA-256, PKCS#1;
  - самоподписанный (`CreateSelfSigned`), `BasicConstraints` CA=true critical,
    `KeyUsage` `KeyCertSign | CrlSign` critical;
  - срок 1 день: `notBefore = UtcNow.AddMinutes(-5)`,
    `notAfter = notBefore.AddDays(1)` (ровно 1 день между `NotBefore` и
    `NotAfter`; запас 5 минут на расхождение часов при немедленном
    использовании).
- Бутстрап-клиентский серт панели:
  - Subject `CN=seed` (`TlsGenerator.ClientCn`), RSA 2048 (`LeafKeyBits`),
    SHA-256, PKCS#1;
  - `BasicConstraints` CA=false critical; `KeyUsage`
    `DigitalSignature | KeyEncipherment` critical; EKU OID
    `1.3.6.1.5.5.7.3.2` (`clientAuth`), critical=false; SAN нет;
  - подписан временным CA (`caCert.SubjectName`,
    `X509SignatureGenerator.CreateForRSA(caRsa, Pkcs1)`), `GenerateSerial()`;
  - срок 1 день: те же `notBefore`/`notAfter`, что у временного CA.
- Тип `BootstrapTlsPackage` (новый файл `Tls/BootstrapTlsPackage.cs`):
  запись с полями `BootstrapCaCertPem`, `BootstrapCaKeyPem`,
  `BootstrapClientCertPem`, `BootstrapClientKeyPem` (PEM-строки; приватные
  ключи в логи не пишутся). Не наследует/не входит в `TlsPackage` и не
  сериализуется в ZIP.
- Хранение и жизненный цикл:
  - `StartupParametersStore.Bootstrap` (nullable), `SetBootstrap(package)`,
    `ClearBootstrap()`; всё под существующим `_gate`;
  - `StartupOrchestrator.RunAsync` в начале каждого прогона вызывает
    `_store.ClearBootstrap()` (старый материал не переживает новый прогон);
  - `TlsSettingsAsync` после проверки обоих паролей и после
    `_store.SetTls(runtimeTls)` вызывает
    `_store.SetBootstrap(TlsGenerator.GenerateBootstrap())` — КАЖДЫЙ старт
    нового контура генерирует свежую пару;
  - при `already-running` `tls-settings` не исполняется: старый материал
    очищен в начале прогона, новый не генерируется;
  - при пустом `Password`/`EtcdPassword` шаг падает до генерации: `store.Tls`
    и `store.Bootstrap` остаются `null`, контейнеры не создаются;
  - `SeedSpecBuilder`/env seed на этапе 8 бутстрап-материал не получают (этап 9
    добавит `ETCDNODE_BOOTSTRAP_CA_PEM` и вызов `POST /api/etcd/password`).

### 3.3. Влияние на существующие тесты

- `StartupOrchestratorTests.Valid`, `PanelReadyTests.Valid`,
  `AdminPanelRepairTests.Valid` получают `EtcdPassword = "etcd-secret"`:
  иначе существующие happy-path/ремонт-тесты нового контура начнут падать на
  новом обязательном пароле etcd. Это не ослабление тестов: проверка
  `Password` остаётся, добавляется второй пароль.
- `SeedEnvTests.PasswordParameters` получает `EtcdPassword = "etcd-secret"`;
  `Env_DoesNotContainPlainPassword` дополнительно проверяет отсутствие
  `etcd-secret` и ключей с `ETCD_PASSWORD` в env seed.
- `StartupOrchestratorTests.HappyPath_CompletesWithAllStepsOk` по-прежнему ждёт
  12 шагов (13-й шаг `etcd-password` появится на этапе 9); счётчик `:54` не
  меняется.
- `StartupZipCodecTests` не меняют существующих ассертов (ровно 6 файлов
  `tls/*`, `settings.json`), добавляют проверки `etcdPassword`.
- Новые API-тесты используют `WebApplicationFactory<Program>` (пакет
  `Microsoft.AspNetCore.Mvc.Testing` уже объявлен в
  `src/Directory.Packages.props:8`; образец — `EtcdNode.IntegrationTests`):
  `StartupPanel.UnitTests.csproj` получает ссылку на
  `DataCluster.StartupPanel.Api` и пакет; `Program.cs` получает
  `public partial class Program;`. Тесты не вызывают `/api/start`, `/api/check`
  и `/api/stop` (не создают реальный docker-контур).

### 3.4. Счётчики тестов по шагам

| Шаг | StartupPanel.UnitTests | Изменение |
|---|---|---|
| База (этап 7, HEAD `64ca91d`) | 111 | — |
| Задача 0 (канон) | 111 | 0 |
| Задача 1 (`etcdPassword`) | 122 | +11: `EtcdPasswordTests` 2, `StartupZipCodecTests` +3, `PanelReadyTests` +3, `StartupPanelApiTests` 3 |
| Задача 2 (временный CA) | 131 | +9: `TlsGeneratorTests` +4, `BootstrapTlsTests` 5 |
| Задача 3 (гейты) | 131 | 0 |

Остальные юнит-серии не меняются: Shared.Etcd 126, EtcdNode 511, Shared.Core 70,
Shared.Docker 82, Shared.Metrics 28, AdminPanel 96. Интеграционная серия
EtcdNode — 93 (без изменений).

## 4. Карта «спека → задачи»

| Пункт спеки / канона | Требование | Задачи этапа 8 | Вне этапа 8 |
|---|---|---|---|
| §3.3 | Пароль etcd всегда задаёт оператор в стартовой панели; панель удерживает/может сохранять; в контуре — только память | 0 (канон: убрать «вопрос 8.5», зафиксировать `etcdPassword` в ZIP), 1 (поле, UI, API, память, ZIP, проверка `tls-settings`), 2 (панель не передаёт пароль в env) | передача пароля seed/managed (`POST /api/etcd/password`) — этапы 3/9; хранение в контуре — этапы 3, 9 |
| §3.6 | Доступ панели к API seed на фазе бутстрапа (host loopback, публикация снимается) | — | этап 9 (публикация loopback, `extra_hosts`, снятие остановкой `seed-exit`), этап 13 (живая проверка) |
| §4.2 | mTLS-авторизация по CN; временный CA/CN `seed` — единичное бутстрап-исключение | 0 (канон генерации), 2 (генерация временного CA и серта CN `seed`/EKU `clientAuth`/1 день, проверка цепочки и отличия от install CA) | приём серта seed'ом и переключение доверия — этапы 3/9; проверка на живом seed — этап 13 |
| §5.2 | AdminPanel: чтение через API, discovery, серт из env | — | этапы 10–11; этап 8 не меняет AdminPanel |
| §6.2 «Бутстрап пароля» | seed принимает пароль по временному CA, включает auth, создаёт учётку; раздаёт managed; после бутстрапа CA контура | 0 (контракт), 1 (пароль оператора в панели), 2 (генерация временного CA/серта панели) | приём/включение auth/раздача — этапы 3, 9; покрытие живого бутстрапа — этапы 12–13 |
| §6.2 «Панель» | Не ходит в etcd; все данные получает через API; входные точки из декларации (AdminPanel) | — | вне этапа 8 — этапы 10–11 (AdminPanel); приёмка — этап 13 |
| §6.3 | Юнит-серии EtcdNode и панелей; `E2ePrepare` три образа → интеграция; приёмка панели с новым шагом пароля | 3 (Release, юниты 126/511/70/82/28/96/131, `E2ePrepare`, интеграция 93/0/0, сокращённый панельный прогон этапа 8, зачистка/телеметрия) | полный приёмочный прогон панели «старт контура → проверки → повторный старт → export → stop» — после этапа 9 в рамках одного трека 8→9 (решение пользователя 2026-12-24; см. §6 п.7, §9) |
| §7 «Этап 8» | Пароль оператора + временный CA: установка пароля в стартовой панели; генерация временного CA и клиентского серта для себя `[→ 3]` | 0, 1, 2, 3 (весь объём) | — |
| §7 «Этапы 9–13» | Бутстрап, AdminPanel, харнесс, приёмка | — | этапы 9–13 |
| §1.3 «Вне объёма» | s3worker/pg, `/settings/**` из UI, утилизация, сужение префиксов, восстановление из бэкапа | — | roadmap `t04`–`t06`, `feat-s3worker`, будущие задачи |

## 5. Задачи

Порядок и параллельность:

- **Задача 0** — первой, последовательно (канон до кода, spec-first).
- **Задача 1** — после задачи 0: `etcdPassword` (параметры, UI/API, ZIP,
  проверка `tls-settings`, тесты).
- **Задача 2** — после задачи 1: временный CA и бутстрап-клиентский серт
  (генератор, тип, хранилище, оркестратор, тесты).
- **Задача 3** — после задачи 2: сквозная сверка, гейты §6, приёмочный прогон
  панели в объёме этапа 8, зачистка, телеметрия.

Задачи 1 и 2 **не могут идти параллельно**: обе меняют
`src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` (правило «один
файл — один трек»); задача 2 также опирается на `EtcdPassword` в тестовых
хелперах задачи 1. Задача 1 внутри себя может исполняться одним субагентом;
задача 2 — следующим. Тяжёлые прогоны — по очереди. Строки указаны по
базовому коммиту `64ca91d`; для изменяемых файлов — текстовые якоря. Каждая
задача исполняется своим субагентом; коммиты этапа делает лид (в задании —
не коммитить); правки после ревью — точечные, тем же субагентом, что писал
план/код (TASKS.md §6–§7).

### Задача 0 — канон: параметры временного CA/бутстрап-серта и `etcdPassword` в ZIP (первой)

**Цель:** до кода снять маркеры «вопрос 8.4/8.5» и зафиксировать в каноне
точные параметры временного CA, бутстрап-клиентского серта, полный набор
полей `Bootstrap*` и место `etcdPassword` в `settings.json`.

**Файлы (единственный изменяемый в задаче):**
- `arch/startup-panel/04-tls-zip.md` (§1 строки 13–21, 34–41; §2 строки 48–63).

**Не менять:** остальные `arch/startup-panel/**` (`02-api.md`,
`03-startup-process.md`, `01-module.md`, `README.md`, `05-deployment.md` уже
соответствуют), `arch/etcdnode/**`, `arch/adminpanel/**`, спеку/черновик,
планы этапов 1–7, любой код `src/**`.

**Точный состав изменений:**

1. Строка 20 таблицы §1 — заменить строку временного CA на:
   ```
   | временный CA (бутстрап) | CN `datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок 1 день; генерируется КАЖДЫМ стартом; только в памяти прогона; в ZIP не входит; правила приёма seed — [../etcdnode/09](../etcdnode/09-api-sections.md) §4 |
   ```
2. Строка 21 таблицы §1 — заменить строку бутстрап-клиентского серта на:
   ```
   | бутстрап-клиентский серт панели | подписывается временным CA; CN `seed`, EKU `clientAuth` (единственное место — [../etcdnode/09](../etcdnode/09-api-sections.md) §4), RSA 2048, срок 1 день; только в памяти прогона; в ZIP не входит |
   ```
3. Абзац строк 38–41 — заменить перечень полей на полный:
   ```
   Временный CA и бутстрап-клиентский
   серт — отдельная пара в памяти прогона (`BootstrapCaCertPem` — публичная
   часть временного CA, `BootstrapCaKeyPem`, `BootstrapClientCertPem`,
   `BootstrapClientKeyPem`); приватные ключи — в
   логи не пишутся (общее правило §4 [01-module.md](01-module.md)).
   ```
   Сохранить смысл строк 36–38 о приватных ключах install-пакета; править
   только перечень бутстрап-полей и добавить пояснение `BootstrapCaCertPem`.
4. Строка 60 §2 — заменить фрагмент «`etcdPassword` — вопрос 8.5,» на
   «`etcdPassword` в открытом тексте (как `password`),»; остальной текст строк
   59–64 (camelCase, `etcdPassword` в JSON) сохранить. Строки 48, 63, 84–87
   уже соответствуют решению и не меняются.
5. Ссылки не трогать; новых заголовков/разделов не вводить.

**TDD-фазы (проверки канона):**
- Красная (до правок):
  - `grep -n 'вопрос 8\.4\|вопрос 8\.5' arch/startup-panel/04-tls-zip.md` —
    находит 2 строки (20 и 60);
  - `grep -n 'datacluster-bootstrap-ca\|BootstrapCaCertPem\|RSA 2048, срок 1 день' arch/startup-panel/04-tls-zip.md`
    — пусто (exit 1).
- Зелёная (после правок):
  - `grep -n 'вопрос 8\.4\|вопрос 8\.5' arch/startup-panel/04-tls-zip.md` —
    пусто (exit 1);
  - `grep -n 'datacluster-bootstrap-ca' arch/startup-panel/04-tls-zip.md` — 1;
  - `grep -n 'RSA 4096, самоподписанный, срок 1 день' arch/startup-panel/04-tls-zip.md`
    — 1; `grep -n 'RSA 2048, срок 1 день' arch/startup-panel/04-tls-zip.md` — 1;
  - `grep -n 'BootstrapCaCertPem' arch/startup-panel/04-tls-zip.md` — 1;
  - `grep -n 'etcdPassword.*открытом тексте' arch/startup-panel/04-tls-zip.md`
    — 1; `grep -n 'вопрос 8\.5' arch/startup-panel/04-tls-zip.md` — пусто;
  - `git diff --check`; `git diff --stat -- arch/` — ровно 1 файл
    (`arch/startup-panel/04-tls-zip.md`).

**Негативные/граничные:** не дублировать в `04-tls-zip.md` правила приёма
seed (они в `arch/etcdnode/09-api-sections.md` §4) и env seed (этап 9); не
менять `arch/startup-panel/02-api.md`/`03-startup-process.md`; не менять
`arch/etcdnode/**`; не вводить новых численных бюджетов/таймаутов (срок
сертификата — не таймаут); не переписывать таблицу §2 целиком; ссылки —
иерархичные (только существующие относительные ссылки).

**Проверка:** команды выше; `git status --short` — изменён только
`arch/startup-panel/04-tls-zip.md` (плюс план/ревью-документы, если их трогает
проводящий).

**Критерий готовности/провала:** готово — маркеры сняты, параметры и имена
полей однозначны, grep'ы зелёные; провал — любая правка вне
`arch/startup-panel/04-tls-zip.md`, противоречие спеке/`arch/etcdnode/09` §4
или неоднозначная формулировка.

### Задача 1 — пароль etcd оператора: параметр, UI/API, память, ZIP, проверка `tls-settings` (после задачи 0)

**Цель:** оператор задаёт `etcdPassword` в StartupPanel; поле хранится только в
памяти, переносится ZIP export/import, не попадает в логи/detail/env; новый
контур с пустым `etcdPassword` падает на `tls-settings` с `detail` «пароль etcd
обязателен», при `already-running` пароль не валидируется.

**Файлы (изменяемые/создаваемые в задаче):**
- Modify: `src/DataCluster.StartupPanel.Core/StartupParameters.cs:11-42`;
- Modify: `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs:262-282`;
- Modify: `src/DataCluster.StartupPanel.Api/Program.cs:147-151` (добавить
  `public partial class Program;` после `DockerCheckRequest`; endpoints не
  менять);
- Modify: `src/DataCluster.StartupPanel.Api/wwwroot/index.html:76-110,258-286`;
- Modify: `src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj`;
- Modify: `src/tests/DataCluster.StartupPanel.UnitTests/StartupParametersDefaultsTests.cs:5-13`;
- Create: `src/tests/DataCluster.StartupPanel.UnitTests/EtcdPasswordTests.cs`;
- Modify: `src/tests/DataCluster.StartupPanel.UnitTests/StartupZipCodecTests.cs:5-61,202-218,272-290`;
- Modify: `src/tests/DataCluster.StartupPanel.UnitTests/PanelReadyTests.cs:4-55`;
- Modify: `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs:6-9`;
- Modify: `src/tests/DataCluster.StartupPanel.UnitTests/AdminPanelRepairTests.cs:6-9`;
- Modify: `src/tests/DataCluster.StartupPanel.UnitTests/SeedEnvTests.cs:6,83-89`;
- Create: `src/tests/DataCluster.StartupPanel.UnitTests/StartupPanelApiTests.cs`.

**Интерфейсы:**
- Consumes: существующие `StartupParameters`, `StartupParametersStore.Current`,
  `StartupOrchestrator.TlsSettingsAsync`, `StartupZipCodec.Export/Import`,
  `SeedSpecBuilder.BuildEnv`, `PasswordHasher.Compute`.
- Produces: `StartupParameters.EtcdPassword` (`string`, default
  `string.Empty`); `StartupOrchestrator` бросает
  `ApplicationException("пароль etcd обязателен")` на `tls-settings` при пустом
  `EtcdPassword`; `public partial class Program;` в Api.

**Шаги:**

- [ ] **Шаг 1 (красная фаза — тесты и вспомогательные правки).** В тестовом
  проекте добавить в `DataCluster.StartupPanel.UnitTests.csproj`:
  ```xml
          <PackageReference Include="Microsoft.AspNetCore.Mvc.Testing"/>
  ```
  и в `ItemGroup` с `ProjectReference` (`:22-24`) добавить:
  ```xml
          <ProjectReference Include="..\..\DataCluster.StartupPanel.Api\DataCluster.StartupPanel.Api.csproj"/>
  ```
  Обновить хелперы `Valid()` в `StartupOrchestratorTests.cs:6-9`,
  `PanelReadyTests.cs:6-9`, `AdminPanelRepairTests.cs:6-9`: добавить
  `EtcdPassword = "etcd-secret",` рядом с `Password = "secret",`. В
  `SeedEnvTests.cs:6` добавить `EtcdPassword = "etcd-secret"` в
  `PasswordParameters`; в `Env_DoesNotContainPlainPassword` (`:84-89`) добавить:
  ```csharp
          env.Values.Should().NotContain("etcd-secret");
          env.Keys.Should().NotContain(k => k.Contains("ETCD_PASSWORD", StringComparison.OrdinalIgnoreCase));
  ```
  В `StartupParametersDefaultsTests.Defaults_AreCanonical` после проверки
  `Password` (`:12`) добавить `parameters.EtcdPassword.Should().BeEmpty();`.
  Создать
  `EtcdPasswordTests.cs`:
  ```csharp
  // Пароль etcd оператора: пустой допускается PUT /api/startup, не влияет на
  // хэш пароля панели (arch/startup-panel/02-api.md §2, 04-tls-zip.md §2).
  public class EtcdPasswordTests
  {
      [Fact]
      public void EtcdPassword_Default_IsEmpty_AndValidateAllowsIt()
      {
          var parameters = new StartupParameters();
          parameters.EtcdPassword.Should().BeEmpty();
          parameters.Validate().Should().BeNull("PUT /api/startup допускает пустой etcdPassword");
          new StartupParameters { EtcdPassword = "etcd-secret" }.Validate().Should().BeNull();
      }

      [Fact]
      public void EtcdPassword_DoesNotChangeAdminPanelPasswordHash()
      {
          var tls = new TlsPackage(
              "CA-PEM", "SERVER-CRT", "SERVER-KEY", "CLIENT-CRT", "CLIENT-KEY",
              "CA-KEY", "PANEL-CRT", "PANEL-KEY");
          var first = new StartupParameters { Network = "dc-net", Password = "secret", EtcdPassword = "etcd-a" };
          var second = new StartupParameters { Network = "dc-net", Password = "secret", EtcdPassword = "etcd-b" };
          var firstEnv = SeedSpecBuilder.BuildEnv(first, tls);
          var secondEnv = SeedSpecBuilder.BuildEnv(second, tls);

          firstEnv["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"]
              .Should().Be(PasswordHasher.Compute("secret", "dc-net"));
          secondEnv["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"]
              .Should().Be(firstEnv["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"]);
      }
  }
  ```
  В `StartupZipCodecTests.cs` добавить 3 теста (после `Roundtrip_KeepsPasswordAndCaKey`,
  до `Import_WithoutCaKey_IsRejected`):
  ```csharp
      [Fact]
      public void Export_SettingsJson_ContainsEtcdPassword()
      {
          var parameters = new StartupParameters { EtcdPassword = "etcd-secret" };
          ReadSettingsJson(StartupZipCodec.Export(parameters, Tls))
              .Should().Contain("\"etcdPassword\":\"etcd-secret\"");
      }

      [Fact]
      public void Roundtrip_KeepsEtcdPassword()
      {
          var parameters = new StartupParameters { Network = "dc-net", EtcdPassword = "etcd-secret" };
          var (imported, _) = StartupZipCodec.Import(
              new MemoryStream(StartupZipCodec.Export(parameters, Tls)));
          imported.EtcdPassword.Should().Be("etcd-secret");
      }

      [Fact]
      public void Import_ArchiveWithoutEtcdPassword_DefaultsToEmpty()
      {
          const string legacy = "{\"Network\":\"legacy-net\",\"NodeCount\":5,"
              + "\"TlsMode\":\"Generate\",\"Password\":\"secret\","
              + "\"Docker\":{\"ConnectionType\":\"Unix\",\"Endpoint\":\"unix:///var/run/docker.sock\"}}";
          var (imported, _) = StartupZipCodec.Import(new MemoryStream(BuildZipWithSettings(legacy)));
          imported.EtcdPassword.Should().BeEmpty();
      }
  ```
  В `PanelReadyTests.cs` добавить 3 теста:
  ```csharp
      [Fact]
      public async Task TlsSettings_EmptyEtcdPassword_FailsWithDetailEtcdPasswordRequired()
      {
          var parameters = Valid();
          parameters.EtcdPassword = string.Empty;
          var store = new StartupParametersStore();
          var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
          var state = new StartupRunState();
          var orchestrator = new StartupOrchestrator(store, state, _ => docker);

          orchestrator.TryStart(parameters).Should().BeTrue();
          await WaitFinishedAsync(orchestrator);

          Step(state, StepIds.TlsSettings).State.Should().Be(StartupStepState.Failed);
          Step(state, StepIds.TlsSettings).Detail.Should().Be("пароль etcd обязателен");
          state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
          store.Tls.Should().BeNull();
          docker.Created.Should().BeEmpty();
      }

      [Fact]
      public async Task TlsSettings_DetailDoesNotContainEtcdPassword()
      {
          var (_, orchestrator, state) = Build();
          orchestrator.TryStart(Valid()).Should().BeTrue();
          await WaitFinishedAsync(orchestrator);

          Step(state, StepIds.TlsSettings).Detail.Should().NotContain("etcd-secret");
      }

      [Fact]
      public async Task AlreadyRunning_EmptyEtcdPassword_IsNotValidated()
      {
          var docker = new FakeStartupDocker { Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage } };
          docker.Networks.Add("dc-net");
          for (var k = 1; k <= 3; k++)
              docker.Containers[$"etcd-node-{k}"] =
                  new FakeStartupDocker.ContainerRecord($"etcd-node-{k}", "running", ["dc-net"]);
          docker.Containers[FakeStartupDocker.AdminPanelName] = new FakeStartupDocker.ContainerRecord(
              FakeStartupDocker.AdminPanelName, "running", ["dc-net"], HealthStatus: "healthy");
          var parameters = Valid();
          parameters.Password = string.Empty;
          parameters.EtcdPassword = string.Empty;
          var (_, orchestrator, state) = Build(docker);

          orchestrator.TryStart(parameters).Should().BeTrue();
          await WaitFinishedAsync(orchestrator);

          state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
          Step(state, StepIds.AlreadyRunning).Detail.Should().Contain("уже запущен");
      }
  ```
  Создать `StartupPanelApiTests.cs` (3 теста; тестовый хост не вызывает
  `/api/start|check|stop`):
  ```csharp
  using System.IO.Compression;
  using System.Net;
  using System.Net.Http.Json;
  using System.Text.Json;
  using Microsoft.AspNetCore.Mvc.Testing;

  // HTTP-контракт StartupPanel: etcdPassword проходит PUT/GET и ZIP export
  // (arch/startup-panel/02-api.md §2, 04-tls-zip.md §2).
  public class StartupPanelApiTests : IClassFixture<WebApplicationFactory<Program>>
  {
      private readonly WebApplicationFactory<Program> _factory;

      public StartupPanelApiTests(WebApplicationFactory<Program> factory) => _factory = factory;

      private static object Payload(string etcdPassword) => new
      {
          network = "dc-net",
          nodeCount = 3,
          tlsMode = "Generate",
          password = "secret",
          etcdPassword,
          docker = new { connectionType = "Unix", endpoint = "unix:///var/run/docker.sock" },
      };

      [Fact]
      public async Task PutStartup_WithEtcdPassword_StoresInMemory_AndGetReturnsIt()
      {
          using var client = _factory.CreateClient();
          (await client.PutAsJsonAsync("/api/startup", Payload("etcd-secret")))
              .StatusCode.Should().Be(HttpStatusCode.OK);
          var get = await client.GetFromJsonAsync<JsonElement>("/api/startup");
          get.GetProperty("etcdPassword").GetString().Should().Be("etcd-secret");
      }

      [Fact]
      public async Task PutStartup_EmptyEtcdPassword_IsAllowed()
      {
          using var client = _factory.CreateClient();
          (await client.PutAsJsonAsync("/api/startup", Payload("")))
              .StatusCode.Should().Be(HttpStatusCode.OK);
      }

      [Fact]
      public async Task Export_ContainsEtcdPassword_InSettingsJson()
      {
          using var client = _factory.CreateClient();
          (await client.PutAsJsonAsync("/api/startup", Payload("etcd-secret")))
              .StatusCode.Should().Be(HttpStatusCode.OK);
          var bytes = await client.GetByteArrayAsync("/api/export");
          using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
          using var reader = new StreamReader(zip.GetEntry("settings.json")!.Open());
          (await reader.ReadToEndAsync()).Should().Contain("\"etcdPassword\":\"etcd-secret\"");
      }
  }
  ```
  Запустить красную фазу: сборка тестового проекта падает на отсутствующем
  `EtcdPassword` (`CS0117`) и `Program` (`CS0122`) — зафиксировать сообщения в
  отчёте. В шаге 2 сначала добавить только свойство `EtcdPassword` и
  `public partial class Program;` (без проверки в `TlsSettingsAsync` и без UI)
  и прогнать тесты ещё раз: красный ровно
  `TlsSettings_EmptyEtcdPassword_FailsWithDetailEtcdPasswordRequired` —
  `Run` равен `Completed` вместо `Failed` (проверки нет); остальные новые тесты
  (ZIP/API/`EtcdPasswordTests`) проходят, т.к. сериализация нового свойства
  работает автоматически. После этого добавить проверку `EtcdPassword` в
  `TlsSettingsAsync` и UI-поле.

- [ ] **Шаг 2 (зелёная фаза — минимальная реализация).** Сначала добавить
  только свойство `EtcdPassword` (ниже) и `public partial class Program;`,
  прогнать тесты (ожидаемо красный ровно
  `TlsSettings_EmptyEtcdPassword_FailsWithDetailEtcdPasswordRequired`), затем
  добавить проверку в `TlsSettingsAsync` и UI-поле. В
  `StartupParameters.cs` после `Password` добавить:
  ```csharp
      /// <summary>Пароль etcd (root) — задаёт оператор; только память панели;
      /// открытое значение — settings.json ZIP; в логи, detail и env не пишется
      /// (arch/startup-panel/02-api.md §2, 04-tls-zip.md §2).</summary>
      public string EtcdPassword { get; set; } = string.Empty;
  ```
  В `StartupOrchestrator.TlsSettingsAsync` после проверки `Password` (`:267-268`)
  добавить:
  ```csharp
          if (string.IsNullOrEmpty(parameters.EtcdPassword))
              throw new ApplicationException("пароль etcd обязателен");
  ```
  В `index.html` после блока `password` (`:102-105`) добавить:
  ```html
                  <div>
                      <label for="etcd-password">Пароль etcd</label>
                      <input id="etcd-password" type="password" autocomplete="new-password" />
                  </div>
  ```
  В `loadParameters` после `$('password').value = p.password ?? '';` (`:263`)
  добавить `$('etcd-password').value = p.etcdPassword ?? '';`; в payload
  `saveParameters` после `password: $('password').value,` (`:272`) добавить
  `etcdPassword: $('etcd-password').value,`. В шапке (`:78-80`) заменить
  «пароль панели, TLS» на «пароль панели, пароль etcd, TLS». В `Program.cs`
  после `public sealed record DockerCheckRequest(DockerSettings? Docker);`
  (`:151`) добавить `public partial class Program;`. Никаких других изменений
  (не трогать `StartupZipCodec.cs`, `SeedSpecBuilder.cs`, `StepIds.cs`,
  `Program.cs` endpoints).

- [ ] **Шаг 3 (зелёная проверка).** Собрать тестовый проект и прогнать
  `DataCluster.StartupPanel.UnitTests` (в фазе разработки — обычная команда
  теста; финальный гейт — §6):
  ```
  dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release
  ```
  Ожидание: **122 passed / 0 failed / 0 skipped** (база 111 + 11 новых).
  Если падает существующий тест — проверить, что его `Valid()` обновлён на
  `EtcdPassword`; ослаблять/удалять проверки запрещено.

**Негативные/граничные сценарии (покрыты тестами):**
- пустой `EtcdPassword` допустим `Validate` и `PUT /api/startup`, но новый
  контур падает на `tls-settings` с точным `detail` «пароль etcd обязателен»,
  без создания TLS/контейнеров;
- пустой `Password` при непустом `EtcdPassword` по-прежнему даёт «пароль
  обязателен» (порядок проверок; существующий тест `TlsSettings_EmptyPassword_*`
  остаётся зелёным);
- `already-running` с пустыми обоими паролями завершается `Completed` без
  валидации;
- `etcdPassword` не в `detail`, не в env seed (`SeedEnvTests`), не в
  `PasswordHasher`;
- старый ZIP без `etcdPassword` импортируется с пустым значением;
- секреты не логируются: в коде нет `Console.WriteLine`/`ILogger` со
  значением `EtcdPassword`; `detail` шага — только `TLS: {mode}, N=...`.

**Критерий готовности/провала:** готово — поле есть в модели/UI/API/ZIP,
проверка `tls-settings` даёт точный `detail`, тесты 122/0/0, `git diff --check`
чист; провал — пустой пароль не валидируется на новом контуре, пароль
попадает в `detail`/env/лог, меняется поведение `already-running`, тесты
ослаблены, затронуты файлы вне списка.

### Задача 2 — временный CA и бутстрап-клиентский серт панели (после задачи 1)

**Цель:** на каждом старте нового контура в шаге `tls-settings` генерировать
временный CA (`CN datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок
1 день) и подписанный им клиентский серт панели (`CN seed`, RSA 2048, EKU
`clientAuth`, срок 1 день, без SAN), хранить отдельной парой только в памяти
прогона, очищать в начале прогона, не включать в ZIP, не передавать в env seed
(этап 9).

**Файлы (изменяемые/создаваемые в задаче):**
- Create: `src/DataCluster.StartupPanel.Core/Tls/BootstrapTlsPackage.cs`;
- Modify: `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs:11-132`;
- Modify: `src/DataCluster.StartupPanel.Core/StartupParametersStore.cs:8-57`;
- Modify: `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs:59-63,262-284`
  (номера после вставки проверки `EtcdPassword` задачей 1; `RunAsync` — без
  сдвига, `TlsSettingsAsync` — `:262-284`);
- Modify: `src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs:6-151`;
- Create: `src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs`.

**Интерфейсы:**
- Consumes: `TlsGenerator.Generate()`, `StartupParametersStore.SetTls`,
  `StartupOrchestrator.TlsSettingsAsync`, `EtcdPassword`/`Password` из задачи 1.
- Produces:
  - `public sealed record BootstrapTlsPackage(string BootstrapCaCertPem,
    string BootstrapCaKeyPem, string BootstrapClientCertPem,
    string BootstrapClientKeyPem);`
  - `TlsGenerator.BootstrapCaCn = "datacluster-bootstrap-ca"`,
    `TlsGenerator.BootstrapDays = 1`,
    `TlsGenerator.GenerateBootstrap() -> BootstrapTlsPackage`;
  - `StartupParametersStore.Bootstrap` (`BootstrapTlsPackage?`),
    `SetBootstrap(BootstrapTlsPackage)`, `ClearBootstrap()`.

**Шаги:**

- [ ] **Шаг 1 (красная фаза — тесты генератора).** В
  `TlsGeneratorTests.cs` добавить 4 теста и приватный помощник:
  ```csharp
      [Fact]
      public void GenerateBootstrap_Ca_IsCanonicalAndOneDay()
      {
          var bootstrap = TlsGenerator.GenerateBootstrap();
          var ca = ReadCert(bootstrap.BootstrapCaCertPem);

          ca.Subject.Should().Be("CN=datacluster-bootstrap-ca");
          ca.Extensions.OfType<X509BasicConstraintsExtension>().Single()
              .CertificateAuthority.Should().BeTrue();
          ca.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages
              .Should().HaveFlag(X509KeyUsageFlags.KeyCertSign);
          (ca.NotAfter - ca.NotBefore).Should().Be(TimeSpan.FromDays(1));
          bootstrap.BootstrapCaKeyPem.Should().Contain("PRIVATE KEY");
          using var rsa = RSA.Create();
          rsa.ImportFromPem(bootstrap.BootstrapCaKeyPem);
          rsa.KeySize.Should().Be(4096);
          Validates(ca, ca).Should().BeTrue("временный CA самоподписан");
      }

      [Fact]
      public void GenerateBootstrap_ClientCert_IsCanonicalAndOneDay()
      {
          var bootstrap = TlsGenerator.GenerateBootstrap();
          var client = ReadCert(bootstrap.BootstrapClientCertPem);

          client.Subject.Should().Be("CN=seed");
          client.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
              .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
              .Should().Contain("1.3.6.1.5.5.7.3.2");
          client.Extensions.OfType<X509SubjectAlternativeNameExtension>().Should().BeEmpty();
          client.Extensions.OfType<X509BasicConstraintsExtension>().Single()
              .CertificateAuthority.Should().BeFalse();
          (client.NotAfter - client.NotBefore).Should().Be(TimeSpan.FromDays(1));
          bootstrap.BootstrapClientKeyPem.Should().Contain("PRIVATE KEY");
          using var rsa = RSA.Create();
          rsa.ImportFromPem(bootstrap.BootstrapClientKeyPem);
          rsa.KeySize.Should().Be(2048);
      }

      [Fact]
      public void GenerateBootstrap_ClientCert_ValidatesAgainstBootstrapCa_NotInstallCa()
      {
          var bootstrap = TlsGenerator.GenerateBootstrap();
          var ca = ReadCert(bootstrap.BootstrapCaCertPem);
          var client = ReadCert(bootstrap.BootstrapClientCertPem);

          Validates(ca, client).Should().BeTrue("клиентский серт подписан временным CA");
          Validates(ReadCert(TlsGenerator.Generate().CaPem), client)
              .Should().BeFalse("временный серт не валидируется install CA контура");
      }

      [Fact]
      public void GenerateBootstrap_IsFreshEveryCall()
      {
          var first = TlsGenerator.GenerateBootstrap();
          var second = TlsGenerator.GenerateBootstrap();

          ReadCert(first.BootstrapCaCertPem).SerialNumber
              .Should().NotBe(ReadCert(second.BootstrapCaCertPem).SerialNumber);
          ReadCert(first.BootstrapClientCertPem).SerialNumber
              .Should().NotBe(ReadCert(second.BootstrapClientCertPem).SerialNumber);
      }

      private static bool Validates(X509Certificate2 ca, X509Certificate2 leaf)
      {
          using var chain = new X509Chain
          {
              ChainPolicy = new X509ChainPolicy
              {
                  TrustMode = X509ChainTrustMode.CustomRootTrust,
                  RevocationMode = X509RevocationMode.NoCheck,
                  CustomTrustStore = { ca },
              },
          };
          return chain.Build(leaf);
      }
  ```
  Создать `BootstrapTlsTests.cs` (5 тестов):
  ```csharp
  using System.IO.Compression;

  // Временный CA и бутстрап-клиентский серт: генерируются каждым стартом,
  // только в памяти прогона, в ZIP не входят (arch/startup-panel/04-tls-zip.md §1).
  public class BootstrapTlsTests
  {
      private static StartupParameters Valid() => new()
      {
          Network = "dc-net", NodeCount = 3, TlsMode = StartupTlsMode.Generate,
          Password = "secret", EtcdPassword = "etcd-secret",
      };

      private static FakeStartupDocker NewDocker() => new()
      {
          Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
      };

      private static async Task WaitFinishedAsync(StartupOrchestrator orchestrator)
      {
          using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
          while (orchestrator.IsRunning)
              await Task.Delay(10, cts.Token);
      }

      [Fact]
      public async Task TlsSettings_GeneratesBootstrapCaAndClientCert_InRunMemory()
      {
          var store = new StartupParametersStore();
          var orchestrator = new StartupOrchestrator(store, new StartupRunState(), _ => NewDocker());

          orchestrator.TryStart(Valid()).Should().BeTrue();
          await WaitFinishedAsync(orchestrator);

          store.Bootstrap.Should().NotBeNull();
          store.Bootstrap!.BootstrapCaCertPem.Should().Contain("BEGIN CERTIFICATE");
          store.Bootstrap.BootstrapCaKeyPem.Should().Contain("PRIVATE KEY");
          store.Bootstrap.BootstrapClientCertPem.Should().Contain("BEGIN CERTIFICATE");
          store.Bootstrap.BootstrapClientKeyPem.Should().Contain("PRIVATE KEY");

          using var archive = new ZipArchive(
              new MemoryStream(StartupZipCodec.Export(Valid(), store.Tls)), ZipArchiveMode.Read);
          archive.Entries.Select(e => e.FullName)
              .Should().NotContain(n => n.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
      }

      [Fact]
      public async Task EachStart_GeneratesFreshBootstrapTls()
      {
          var store = new StartupParametersStore();
          var first = new StartupOrchestrator(store, new StartupRunState(), _ => NewDocker());
          first.TryStart(Valid()).Should().BeTrue();
          await WaitFinishedAsync(first);
          var firstBootstrap = store.Bootstrap!;

          var second = new StartupOrchestrator(store, new StartupRunState(), _ => NewDocker());
          second.TryStart(Valid()).Should().BeTrue();
          await WaitFinishedAsync(second);

          store.Bootstrap.Should().NotBeNull();
          store.Bootstrap!.BootstrapCaCertPem.Should().NotBe(firstBootstrap.BootstrapCaCertPem);
          store.Bootstrap.BootstrapClientCertPem.Should().NotBe(firstBootstrap.BootstrapClientCertPem);
      }

      [Fact]
      public async Task TlsSettings_EmptyEtcdPassword_DoesNotGenerateBootstrap()
      {
          var store = new StartupParametersStore();
          var docker = NewDocker();
          var orchestrator = new StartupOrchestrator(store, new StartupRunState(), _ => docker);
          var parameters = Valid();
          parameters.EtcdPassword = string.Empty;

          orchestrator.TryStart(parameters).Should().BeTrue();
          await WaitFinishedAsync(orchestrator);

          store.Tls.Should().BeNull();
          store.Bootstrap.Should().BeNull();
          docker.Created.Should().BeEmpty();
      }

      [Fact]
      public async Task NewRun_ClearsPreviousBootstrap_AndAlreadyRunningDoesNotGenerate()
      {
          var store = new StartupParametersStore();
          store.SetBootstrap(TlsGenerator.GenerateBootstrap());
          var docker = NewDocker();
          docker.Networks.Add("dc-net");
          for (var k = 1; k <= 3; k++)
              docker.Containers[$"etcd-node-{k}"] =
                  new FakeStartupDocker.ContainerRecord($"etcd-node-{k}", "running", ["dc-net"]);
          docker.Containers[FakeStartupDocker.AdminPanelName] = new FakeStartupDocker.ContainerRecord(
              FakeStartupDocker.AdminPanelName, "running", ["dc-net"], HealthStatus: "healthy");
          var orchestrator = new StartupOrchestrator(store, new StartupRunState(), _ => docker);

          orchestrator.TryStart(Valid()).Should().BeTrue();
          await WaitFinishedAsync(orchestrator);

          store.Bootstrap.Should().BeNull(
              "новый прогон очищает материал предыдущего; already-running tls-settings не исполняет");
      }

      [Fact]
      public async Task TlsSettings_ImportMode_StillGeneratesFreshBootstrap()
      {
          var store = new StartupParametersStore();
          var imported = TlsGenerator.Generate();
          store.SetTls(imported);
          var parameters = Valid();
          parameters.TlsMode = StartupTlsMode.Import;
          var orchestrator = new StartupOrchestrator(store, new StartupRunState(), _ => NewDocker());

          orchestrator.TryStart(parameters).Should().BeTrue();
          await WaitFinishedAsync(orchestrator);

          store.Bootstrap.Should().NotBeNull("временный CA генерируется заново и при импортированном пакете");
          store.Bootstrap!.BootstrapCaCertPem.Should().Contain("BEGIN CERTIFICATE");
          store.Bootstrap.BootstrapCaKeyPem.Should().Contain("PRIVATE KEY");
          store.Bootstrap.BootstrapClientCertPem.Should().Contain("BEGIN CERTIFICATE");
          store.Bootstrap.BootstrapClientKeyPem.Should().Contain("PRIVATE KEY");
          store.Tls!.CaPem.Should().Be(imported.CaPem, "импортированный install-пакет не заменяется");
          using var archive = new ZipArchive(
              new MemoryStream(StartupZipCodec.Export(parameters, store.Tls)), ZipArchiveMode.Read);
          archive.Entries.Select(e => e.FullName)
              .Should().NotContain(n => n.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
      }
  }
  ```
  Запустить красную фазу: сборка падает на отсутствующих
  `BootstrapTlsPackage`, `TlsGenerator.GenerateBootstrap`,
  `StartupParametersStore.Bootstrap/SetBootstrap/ClearBootstrap`
  (CS0246/CS0117/CS1061). После добавления заглушек (если нужно проверить
  красную по поведению) тесты падают: `store.Bootstrap` равен `null`;
  `GenerateBootstrap_Ca_IsCanonicalAndOneDay` — CN/срок/ключ не совпадают.
  Зафиксировать сообщения в отчёте.

- [ ] **Шаг 2 (зелёная фаза — минимальная реализация).**
  1. Создать `BootstrapTlsPackage.cs`:
     ```csharp
     namespace DataCluster.StartupPanel.Core.Tls;

     /// <summary>Временный бутстрап-материал прогона (arch/startup-panel/04-tls-zip.md §1):
     /// CA `datacluster-bootstrap-ca` (CN, RSA 4096, 1 день) и подписанный им
     /// клиентский серт панели CN `seed`, EKU clientAuth, RSA 2048, 1 день.
     /// Только в памяти прогона; в ZIP не входит; приватные ключи не логируются.</summary>
     public sealed record BootstrapTlsPackage(
         string BootstrapCaCertPem,
         string BootstrapCaKeyPem,
         string BootstrapClientCertPem,
         string BootstrapClientKeyPem);
     ```
  2. В `TlsGenerator.cs` добавить константы:
     ```csharp
         public const string BootstrapCaCn = "datacluster-bootstrap-ca";
         public const int BootstrapDays = 1;
     ```
     и метод `GenerateBootstrap()` (перед `WithPanelCertificate`):
     ```csharp
         /// <summary>Временный бутстрап-материал прогона (arch/startup-panel/04-tls-zip.md §1):
         /// CA CN `datacluster-bootstrap-ca` (RSA 4096, самоподписанный, 1 день) и
         /// клиентский серт CN `seed`, EKU clientAuth (RSA 2048, 1 день), без SAN.
         /// Генерируется каждым стартом; только в памяти прогона; в ZIP не входит.</summary>
         public static BootstrapTlsPackage GenerateBootstrap()
         {
             var now = DateTimeOffset.UtcNow;
             var notBefore = now.AddMinutes(-5);
             var notAfter = notBefore.AddDays(BootstrapDays);

             using var caRsa = RSA.Create(CaKeyBits);
             var caRequest = new CertificateRequest(
                 $"CN={BootstrapCaCn}", caRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
             caRequest.CertificateExtensions.Add(
                 new X509BasicConstraintsExtension(true, false, 0, true));
             caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
                 X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
             using var caCert = caRequest.CreateSelfSigned(notBefore, notAfter);

             using var clientRsa = RSA.Create(LeafKeyBits);
             var clientRequest = new CertificateRequest(
                 $"CN={ClientCn}", clientRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
             clientRequest.CertificateExtensions.Add(
                 new X509BasicConstraintsExtension(false, false, 0, true));
             clientRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
                 X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                 critical: true));
             clientRequest.CertificateExtensions.Add(
                 new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], critical: false));
             using var clientCert = clientRequest.Create(
                 caCert.SubjectName,
                 X509SignatureGenerator.CreateForRSA(caRsa, RSASignaturePadding.Pkcs1),
                 notBefore, notAfter, GenerateSerial());

             return new BootstrapTlsPackage(
                 BootstrapCaCertPem: caCert.ExportCertificatePem(),
                 BootstrapCaKeyPem: caRsa.ExportPkcs8PrivateKeyPem(),
                 BootstrapClientCertPem: clientCert.ExportCertificatePem(),
                 BootstrapClientKeyPem: clientRsa.ExportPkcs8PrivateKeyPem());
         }
     ```
  3. В `StartupParametersStore.cs` добавить поле `_bootstrap` и члены:
     ```csharp
         private BootstrapTlsPackage? _bootstrap;
     ```
     (рядом с `_tls`), после `SetTls`:
     ```csharp
         /// <summary>Временный бутстрап-материал текущего прогона: только память
         /// панели, в ZIP не входит (arch/startup-panel/04-tls-zip.md §1).</summary>
         public BootstrapTlsPackage? Bootstrap
         {
             get
             {
                 lock (_gate)
                 {
                     return _bootstrap;
                 }
             }
         }

         /// <summary>Положить/заменить бутстрап-материал прогона (генерация tls-settings).</summary>
         public void SetBootstrap(BootstrapTlsPackage package)
         {
             ArgumentNullException.ThrowIfNull(package);
             lock (_gate)
             {
                 _bootstrap = package;
             }
         }

         /// <summary>Очистить бутстрап-материал (начало нового прогона).</summary>
         public void ClearBootstrap()
         {
             lock (_gate)
             {
                 _bootstrap = null;
             }
         }
     ```
  4. В `StartupOrchestrator.RunAsync` после `_seedEnv = null;` (`:62`) добавить
     `_store.ClearBootstrap();`. В `TlsSettingsAsync` после
     `_store.SetTls(runtimeTls);` (`:281` — после вставки проверки
     `EtcdPassword` задачей 1; на базе `:279`) добавить
     `_store.SetBootstrap(TlsGenerator.GenerateBootstrap());` (до
     `_seedEnv = SeedSpecBuilder.BuildEnv(...)` — `:282`; env seed не
     меняется).
  5. `SeedSpecBuilder.cs`, `StepIds.cs`, `StartupRunState.cs`, `Program.cs`
     (кроме уже сделанного `partial`), `StartupZipCodec.cs` не трогать.

- [ ] **Шаг 3 (зелёная проверка).** Прогнать тесты StartupPanel:
  ```
  dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release
  ```
  Ожидание: **131 passed / 0 failed / 0 skipped** (122 после задачи 1 + 9
  новых). Существующие тесты `TlsGeneratorTests` (install CA/серты/панель)
  остаются зелёными; `HappyPath_GeneratesTlsIntoStore` и
  `TlsSettings_FillsRuntimePackageAndSeedEnv` не меняют ожиданий (env seed
  по-прежнему без бутстрап-переменных).

**Негативные/граничные сценарии (покрыты тестами):**
- временный CA: CN `datacluster-bootstrap-ca`, RSA 4096, самоподписанный,
  CA=true, KeyCertSign, срок ровно 1 день; клиентский серт: CN `seed`,
  RSA 2048, EKU `clientAuth`, SAN отсутствует, срок ровно 1 день;
- клиентский серт валидируется временным CA и НЕ валидируется install CA;
- два вызова `GenerateBootstrap()` дают разные серийные номера CA и клиента;
- при пустом `EtcdPassword` бутстрап не генерируется (`store.Bootstrap == null`,
  `store.Tls == null`, контейнеры не созданы);
- новый прогон очищает старый бутстрап; `already-running` не генерирует новый;
- при `TlsMode.Import` с полным импортированным `TlsPackage` (в т.ч.
  `CaKeyPem`) бутстрап-материал генерируется заново, импортированный
  install-пакет сохраняется, в ZIP бутстрап не входит;
- ZIP export не содержит бутстрап-материала (записи только `settings.json` +
  6 `tls/*`; отдельных `bootstrap*` нет);
- приватные ключи не попадают в `detail`/логи (в коде нет логирования
  `Bootstrap*`; `detail` шага не меняется).

**Критерий готовности/провала:** готово — генератор/тип/хранилище/оркестратор
реализованы, тесты 131/0/0, `git diff --check` чист; провал — неверные
CN/RSA/срок/EKU, бутстрап попадает в ZIP или env seed, старый материал не
очищается, затронуты файлы вне списка.

### Задача 3 — сквозная сверка, гейты и приёмочный прогон панели этапа 8 (после задачи 2)

**Цель:** проверить границы диффа, канон/код grep'ами, собрать свежий Release,
прогнать все юнит-серии, `DataCluster.E2ePrepare`, интеграционную серию
EtcdNode, выполнить приёмочный прогон стартовой панели в объёме этапа 8 с
зачисткой и телеметрией; зафиксировать отчёт в
`docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-3-report.md` (отчёт
исполнителя, не план).

**Файлы:** только отчёт задачи в `docs/superpowers/2026-12-20-etcd-gateway/stage-8/`
(если лид требует отдельный файл отчёта); код/канон не меняются, кроме
исправления найденных дефектов (с фиксацией в отчёте).

**Шаги:**
- [ ] **Шаг 1.** Выполнить все проверки §6 п.1–2 (границы, grep канона/кода).
- [ ] **Шаг 2.** Собрать Release и прогнать юнит-серии §6 п.3–4; зафиксировать
  счётчики 126/511/70/82/28/96/131, `Failed: 0`, `Skipped: 0`, `EXIT=0`.
- [ ] **Шаг 3.** Выполнить `DataCluster.E2ePrepare` (§6 п.5) — три образа,
  `[PHASE]`-тайминги, `EXIT=0`.
- [ ] **Шаг 4.** Выполнить интеграционную серию EtcdNode (§6 п.6) — 93/0/0,
  `EXIT=0`, зачистка/телеметрия.
- [ ] **Шаг 5.** Выполнить сокращённый приёмочный прогон стартовой панели
  этапа 8 (§6 п.7, решение пользователя 2026-12-24): предусловие чистого
  docker-хоста (7.1) → compose up → проверки API/UI/`etcdPassword` → export
  `etcdPassword` в `settings.json` и штатный отказ импорта без `tls/` (400) →
  штатный отказ `tls-settings` при пустом `etcdPassword` (JSON-разбор
  detail) → stop → down → проверка отсутствия остатков; снять
  docker-логи/inspect до удаления; записать `commands.log` и артефакты в
  `/tmp/datacluster-stage8-checks/accept/`.
- [ ] **Шаг 6.** Зафиксировать в отчёте все команды, `EXIT`, счётчики, пути
  логов, факт зачистки/телеметрии, непроверенное (полный приёмочный прогон с
  бутстрап-вызовом — обязательный следующий шаг после этапа 9 в рамках одного
  трека 8→9 по решению пользователя 2026-12-24; живой mTLS seed по временному
  CA — там же/этап 13; UI-взаимодействие — проверено HTML/HTTP, не браузерным
  драйвером).

**Критерий готовности/провала:** готово — все гейты §6 зелёные, логи в
`/tmp/datacluster-stage8-checks/`, зачистка чистая, отчёт записан; провал —
любой красный гейт без разбора причины, остатки контейнеров/сетей/томов
прогона, скипы, ослабление тестов, правки вне границ §6 п.1.

## 6. Проверки (гейты)

Этап меняет StartupPanel (Core + Api + wwwroot), поэтому приёмка по AGENTS.md:
Release-сборка → юнит-серии (вкл. панель) → `DataCluster.E2ePrepare` (три
образа: etcdnode, startup-panel, adminpanel) → интеграционная серия EtcdNode →
приёмочный прогон стартовой панели. Сборка и тесты ВСЕГДА двумя отдельными
командами, тесты только с `--no-build`, env-префикс при самой команде (не
`export`). Все длинные прогоны — в фоне, вывод полностью в файл
(`cmd > лог-файл 2>&1`), анализ из файла; таймауты ожиданий ≤ 30 с; бюджеты не
менять.

Каталог артефактов: `/tmp/datacluster-stage8-checks` (создать:
`mkdir -p /tmp/datacluster-stage8-checks/docker-config` и
`ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage8-checks/docker-config/cli-plugins`).
Env-префикс (в каждой команде ниже записан литерально при самой команде, не
`export`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.
При недоступности `api.nuget.org` — допустимо добавить
`-p:RestoreConfigFile=/tmp/datacluster-stage8-checks/NuGet.offline.config -p:NuGetAudit=false`
с локальным конфигом в `/tmp` (файлы репозитория не меняются, ожидаемый
результат тот же; факт обхода — в журнал). Если `DOCKER_HOST` на машине
исполнителя иной — использовать фактический сокет, зафиксировать в журнале.

1. **Границы:** `git diff --name-status 64ca91d4f87ab471070ec4d807f64cfc75c63706 -- arch/ src/ deploy/ docker/`
   — ровно 19 путей (M/A):
   - `arch/startup-panel/04-tls-zip.md` (M)
   - `src/DataCluster.StartupPanel.Core/StartupParameters.cs` (M)
   - `src/DataCluster.StartupPanel.Core/StartupParametersStore.cs` (M)
   - `src/DataCluster.StartupPanel.Core/Tls/BootstrapTlsPackage.cs` (A)
   - `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs` (M)
   - `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` (M)
   - `src/DataCluster.StartupPanel.Api/Program.cs` (M)
   - `src/DataCluster.StartupPanel.Api/wwwroot/index.html` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/EtcdPasswordTests.cs` (A)
   - `src/tests/DataCluster.StartupPanel.UnitTests/StartupPanelApiTests.cs` (A)
   - `src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs` (A)
   - `src/tests/DataCluster.StartupPanel.UnitTests/StartupParametersDefaultsTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/StartupZipCodecTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/PanelReadyTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/AdminPanelRepairTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/SeedEnvTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs` (M)
   В `arch/`/`src/`/`deploy/`/`docker/` больше ничего нет. Отдельно
   `git diff --name-status 64ca91d4f87ab471070ec4d807f64cfc75c63706 -- docs/superpowers/2026-12-20-etcd-gateway/stage-8`
   — только `A .../stage-8/plan.md` и `A .../stage-8/review.md` (и отчёты
   задач, если лид их добавит; `stage-6/`, `stage-7/` и `src/.idea/` — чужие,
   не трогать/не коммитить). Проверка неизменности чужих областей:
   `git diff --name-only 64ca91d4f87ab471070ec4d807f64cfc75c63706 -- src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs src/DataCluster.StartupPanel.Core/Zip/StartupZipCodec.cs src/DataCluster.StartupPanel.Core/PasswordHasher.cs src/DataCluster.StartupPanel.Core/StartupDefaults.cs src/DataCluster.StartupPanel.Core/State/StepIds.cs src/DataCluster.AdminPanel.* src/DataCluster.EtcdNode.* src/DataCluster.Shared.* deploy docker`
   — пусто; `git diff --name-only 64ca91d4f87ab471070ec4d807f64cfc75c63706 -- arch/etcdnode arch/adminpanel`
   — пусто; `git diff --check` — без ошибок.
2. **Канон и код (grep):**
   - `grep -n 'вопрос 8\.4\|вопрос 8\.5' arch/startup-panel/04-tls-zip.md`
     — пусто;
   - `grep -n 'datacluster-bootstrap-ca\|RSA 4096, самоподписанный, срок 1 день\|RSA 2048, срок 1 день\|BootstrapCaCertPem\|etcdPassword.*открытом тексте' arch/startup-panel/04-tls-zip.md`
     — находит все 5 признаков;
   - `grep -n 'EtcdPassword' src/DataCluster.StartupPanel.Core/StartupParameters.cs`
     — 1 свойство; `grep -n 'пароль etcd обязателен' src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`
     — 1; `grep -n 'etcd-password\|etcdPassword' src/DataCluster.StartupPanel.Api/wwwroot/index.html`
     — id/label, load, save (не менее 4 вхождений);
   - `grep -n 'BootstrapCaCn\|GenerateBootstrap\|BootstrapDays' src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs`
     — константы и метод; `grep -n 'Bootstrap' src/DataCluster.StartupPanel.Core/StartupParametersStore.cs`
     — свойство/методы; `grep -n 'ClearBootstrap\|SetBootstrap' src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`
     — 2 вызова;
   - `grep -rn 'ETCDNODE_BOOTSTRAP_CA_PEM\|ETCDNODE_ETCD_PASSWORD' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'`
     — пусто (env seed StartupPanel не тронут, этап 9; в неизменённом
     `src/DataCluster.EtcdNode.App/Options.cs` эта переменная уже есть и в
     проверку не входит); `grep -n 'ETCDNODE_ETCD_PASSWORD' arch/startup-panel/04-tls-zip.md`
     — пусто; `grep -rn 'EtcdPassword' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'`
     — только свойство/проверка/UI, без логирования значения;
   - `grep -n 'public partial class Program' src/DataCluster.StartupPanel.Api/Program.cs`
     — 1; `grep -n 'EtcdPassword' src/tests/DataCluster.StartupPanel.UnitTests/PanelReadyTests.cs`
     — тесты и `Valid`; `grep -n 'EtcdPassword' src/tests/DataCluster.StartupPanel.UnitTests/StartupZipCodecTests.cs`
     — 3 новых теста; `grep -n 'GenerateBootstrap' src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs`
     — 4 теста; `grep -n 'Bootstrap' src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs`
     — 5 тестов (включая `TlsSettings_ImportMode_StillGeneratesFreshBootstrap`);
   - `grep -n 'HappyPath_CompletesWithAllStepsOk' -A 8 src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs`
     — ожидание 12 шагов (`HaveCount(12)`) не изменилось;
   - `git diff 64ca91d4f87ab471070ec4d807f64cfc75c63706 -- src | grep -E '^\+.*(TODO|FIXME)'`
     — пусто.
3. **Сборка:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage8-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-build-release.log
   ```
   — 0 ошибок, 0 предупреждений (`TreatWarningsAsErrors=true`), `EXIT=0`.
4. **Юнит-серии** (отдельными командами, `--no-build`, после сборки; для
   каждой — свой лог и `EXIT=$?`; env-префикс — литерально перед `dotnet`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log
   ```
   Ожидаемые счётчики: Shared.Etcd 126, EtcdNode 511, Shared.Core 70,
   Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 131.
   Фактический вывод .NET 11 (MTP) — одна компактная строка
   `Passed!  - Failed:     0, Passed: N, Skipped:     0, Total: N, Duration: ... - <dll> (net11.0)`
   и `EXIT=0` в последней строке лога; в каждом логе ровно одна строка
   результата `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N`
   (`Passed` = `Total` = 126/511/70/82/28/96/131, `Failed: 0`,
   `Skipped: 0`); строк `Failed!`/`Passed!` с иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage8-checks/gate-unit-*.log`
   — ровно по одной строке `Passed!` на лог с ожидаемыми счётчиками.
5. **E2ePrepare:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage8-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-e2eprepare.log
   ```
   — три образа (`datacluster/etcdnode:dev`,
   `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`), строки
   `[PHASE]` с таймингом, `EXIT=0`. Prepare только собирает образы и ничего
   не запускает.
6. **Интеграционная серия EtcdNode (регрессия; код EtcdNode/Shared не менялся):**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage8-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/gate-integration-etcdnode.log
   ```
   — одна компактная строка результата
   `Passed!  - Failed:     0, Passed:    93, Skipped:     0, Total:    93, Duration: ... - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`
   (`Failed: 0`, `Passed: 93`, `Skipped: 0`, `Total: 93`), `EXIT=0`;
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage8-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` с этими числами. Телеметрия: артефакты
   фикстур в `/tmp/datacluster-etcdn-it-*`, `/tmp/datacluster-etcdl-it-*`,
   `/tmp/datacluster-etcds-it-*`, `/tmp/datacluster-etcdn-services-*`,
   `/tmp/datacluster-etcdm-it-*`; зачистка контейнеров/сетей/томов после
   серии (AGENTS.md) — проверить `docker ps -a`, `docker network ls`,
   `docker volume ls` на отсутствие объектов прогона (own-only: чужие
   контейнеры/тома не трогать).
7. **Приёмочный прогон стартовой панели: сокращённый гейт этапа 8; полный
   прогон — после этапа 9 в одном треке 8→9.** **Решение пользователя
   (2026-12-24):** полный приёмочный прогон стартовой панели (подъём compose →
   старт контура → проверки → повторный старт → export → stop → зачистка без
   остатков) выполняется после этапа 9 в рамках одного трека 8→9. На этапе 8
   полный старт контура с бутстрап-вызовом `POST /api/etcd/password`
   технически невозможен: публикация API seed на loopback, вызов пароля и env
   seed — этап 9. Поэтому гейт приёмки этапа 8 по явному решению пользователя —
   сокращённый панельный прогон, описанный ниже; он не заменяет полный прогон
   трека 8→9 и не откладывает его молча на этап 13 (см. §9). Команды (все
   артефакты — в `/tmp/datacluster-stage8-checks/accept/`, env-префикс
   литерально; `NET="dc-net-stage8-accept-$(date +%s)"` — уникальное имя сети
   прогона):
   - **7.1. Подготовка/подъём compose.** Перед `compose up` проверить
     отсутствие на docker-хосте любых контейнеров и томов контура
     (`etcd-node-*`, `etcd-seed*`, `adminpanel`) и чужого `startup-panel`.
     Проверка:
     ```
     docker ps -a --format '{{.Names}}' > /tmp/datacluster-stage8-checks/accept/precheck-containers.txt
     docker volume ls --format '{{.Name}}' > /tmp/datacluster-stage8-checks/accept/precheck-volumes.txt
     grep -nE '^(etcd-node-|etcd-seed|adminpanel$|startup-panel$)' /tmp/datacluster-stage8-checks/accept/precheck-containers.txt
     grep -nE '^(etcd-node-|etcd-seed)' /tmp/datacluster-stage8-checks/accept/precheck-volumes.txt
     ```
     Оба grep обязаны быть пусты (exit 1). Если найдено что-либо из
     перечисленного (в т.ч. живой контур в другой сети) — НЕ трогать, НЕ
     запускать `compose up`/`/api/start`, остановиться и доложить лиду;
     приёмочный прогон выполнять на выделенном чистом docker-хосте.
     `ContourCleanup` удаляет контейнеры/тома по этим префиксам независимо от
     сети `$NET` (`ContourCleanup.cs:16-44`), поэтому запуск без этой
     проверки мог бы удалить живой контур. Создать каталог `accept`, поднять:
     ```
     DOCKER_CONFIG=/tmp/datacluster-stage8-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage8-accept up -d > /tmp/datacluster-stage8-checks/accept/compose-up.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-checks/accept/compose-up.log
     ```
   - **7.2. Доступность панели.** `timeout 30 bash -c 'until curl -fsS http://127.0.0.1:5080/api/startup -o /tmp/datacluster-stage8-checks/accept/get-startup-initial.json; do sleep 1; done'`
     (не более 30 с; `curl` без падений на старте); `curl -fsS http://127.0.0.1:5080/ -o /tmp/datacluster-stage8-checks/accept/panel-index.html`;
     проверить `grep -n 'id="etcd-password"' .../panel-index.html` и
     `grep -n 'type="password"' .../panel-index.html` — поле без эха есть.
   - **7.3. PUT/GET `etcdPassword`.** PUT параметров с `network=$NET`,
     `nodeCount=1`, `tlsMode=Generate`, `password=panel-secret`,
     `etcdPassword=etcd-secret`:
     ```
     curl -fsS -X PUT http://127.0.0.1:5080/api/startup -H 'Content-Type: application/json' --data "{\"network\":\"$NET\",\"nodeCount\":1,\"tlsMode\":\"Generate\",\"password\":\"panel-secret\",\"etcdPassword\":\"etcd-secret\",\"docker\":{\"connectionType\":\"Unix\",\"endpoint\":\"unix:///var/run/docker.sock\"}}" > /tmp/datacluster-stage8-checks/accept/put-startup.json
     curl -fsS http://127.0.0.1:5080/api/startup > /tmp/datacluster-stage8-checks/accept/get-startup.json
     grep -n '"etcdPassword":"etcd-secret"' /tmp/datacluster-stage8-checks/accept/get-startup.json
     ```
     Ожидание: PUT/GET 200, поле `etcdPassword` возвращается; значение
     `panel-secret`/`etcd-secret` в логах панели не искать/не логировать.
   - **7.4. Export и штатный отказ импорта без `tls/`.** `curl -fsS http://127.0.0.1:5080/api/export -o .../accept/export.zip; unzip -p .../accept/export.zip settings.json > .../accept/settings.json; grep -n '"etcdPassword":"etcd-secret"' .../accept/settings.json`.
     Ожидание: export 200, в `settings.json` есть `etcdPassword`; `tls/` в
     архиве отсутствует (пакет ещё не генерировался). Такой архив без `tls/`
     канон и код отклоняют при импорте
     (`StartupZipCodec.cs:96-99`, `Program.cs:134-138`), поэтому:
     PUT с `etcdPassword=other` (тот же `$NET`);
     `curl -sS -o .../accept/import-without-tls.json -w '%{http_code}' -X POST -F file=@.../accept/export.zip http://127.0.0.1:5080/api/import > .../accept/import-without-tls.status`;
     ожидание статуса `400`; затем `GET /api/startup` →
     `grep -n '"etcdPassword":"other"' .../accept/get-after-import.json`
     (импорт не применён, параметры не изменились). Восстановление
     `etcdPassword` из полного ZIP с 6 файлами `tls/*` покрыто unit-тестом
     `Roundtrip_KeepsEtcdPassword` (задача 1); API-импорт полного архива
     проверяется в полном приёмочном прогоне после этапа 9 (трек 8→9).
   - **7.5. Штатный отказ `tls-settings` при пустом `etcdPassword`.** PUT
     параметров с `etcdPassword=""` и тем же `$NET`; `curl -fsS -X POST http://127.0.0.1:5080/api/start -o .../accept/start-empty-password.json`
     (202); опрос `GET /api/state` до `run=Failed` (не более 30 с:
     `timeout 30 bash -c 'while true; do curl -fsS http://127.0.0.1:5080/api/state > .../accept/state-failed.json; grep -q "\"run\":\"Failed\"" .../accept/state-failed.json && break; sleep 1; done'`).
     Проверить JSON разбором (не grep по кириллице: `System.Text.Json`
     экранирует не-ASCII в `\uXXXX`; `Program.cs:17-18` задаёт только
     `JsonStringEnumConverter`, Encoder не меняется):
     ```
     python3 - <<'PY' > /tmp/datacluster-stage8-checks/accept/state-check.log 2>&1
     import json
     s = json.load(open('/tmp/datacluster-stage8-checks/accept/state-failed.json', encoding='utf-8'))
     step = next(x for x in s['steps'] if x['id'] == 'tls-settings')
     assert s['run'] == 'Failed', s['run']
     assert step['state'] == 'Failed', step['state']
     assert step['detail'] == 'пароль etcd обязателен', step['detail']
     raw = json.dumps(s, ensure_ascii=False)
     assert 'etcd-secret' not in raw
     assert 'panel-secret' not in raw
     print('OK')
     PY
     ```
     Ожидание: `OK` в `state-check.log` (ASCII `"run":"Failed"` для поллинга
     допустим — экранирование его не меняет). Также проверить отсутствие
     `etcd-secret`/`panel-secret` в логах панели (`accept/panel-logs.txt`,
     снятых в 7.6); контейнер `etcd-seed` не создан
     (`docker ps -a --filter name=etcd-seed` пусто); сеть `$NET` удалена
     зачисткой (`docker network ls --filter name=$NET` пусто). Ожидание:
     `Failed` на `tls-settings`, зачистка без остатков.
   - **7.6. Телеметрия и self-stop.** Снять `docker logs startup-panel` и
     `docker inspect startup-panel` в `accept/panel-logs.txt`/`accept/panel-inspect.json`
     ДО удаления; `curl -fsS -X POST http://127.0.0.1:5080/api/stop -o .../accept/stop.json`
     (200 `{"stopping":true}`); дождаться статуса `exited` (не более 30 с:
     `timeout 30 bash -c 'until [ "$(docker inspect -f "{{.State.Status}}" startup-panel)" = "exited" ]; do sleep 1; done'`);
     `docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage8-accept down --remove-orphans`.
     Проверить отсутствие контейнера `startup-panel`, сети `$NET`, томов
     прогона; `docker ps -a`, `docker network ls`, `docker volume ls` — только
     чужие объекты/базовые сети; записать в `accept/cleanup.log`. Любая фаза
     > 60 с — автоматически снять docker-логи/inspect всех контейнеров и
     записать строку `[PHASE]` в журнал прогона (AGENTS.md); упавший сценарий
     сохраняет контейнеры/сети/логи для разбора (не удалять до анализа).
     **Не выполнять** старт с валидным `etcdPassword` в сокращённом гейте
     этапа 8: без этапа 9 seed не получит пароль и не завершит бутстрап.
     Полный приёмочный прогон с валидным паролем (подъём compose → старт
     контура → проверки → повторный старт → export → stop → зачистка без
     остатков) — обязательный следующий шаг после этапа 9 в рамках одного
     трека 8→9 (решение пользователя 2026-12-24); он не переносится на этап 13
     и не подменяется сокращённым прогоном.
8. **Зачистка/наблюдения:** после каждой серии дождаться финальной строки и
   зачистить; упавший сценарий сохраняет контейнеры/тома/сети для разбора;
   повторный запуск упавшего теста — только после анализа логов и
   формулировки причин (AGENTS.md/TESTS.md §5); о нестабильном тесте — доклад
   лиду и запись в план отдельным пунктом (TASKS.md §7, TESTS.md §5).
9. **Бюджеты/секреты/TODO/скипы:** новых численных бюджетов нет; новые
   проверки используют существующие дедлайны тестов (≤ 10 с) и `timeout 30`
   в приёмочных командах; `git diff 64ca91d -- src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`
   не добавляет новых констант дедлайнов/опросов; `grep -rn 'EtcdPassword'
   src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'`
   — только свойство, проверка, UI (нет логирования значения); `grep -rn
   'BootstrapCaKeyPem\|BootstrapClientKeyPem' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api`
   — только генератор/запись/хранилище, нет `Console`/`ILogger` со значением;
   во всех логах одна строка `Passed! - Failed: 0, Passed: N, Skipped: 0,
   Total: N` с `Failed: 0`, `Skipped: 0`, `Passed` = `Total` = ожидаемому
   счётчику (126/511/70/82/28/96/131; 93), `EXIT=0`; строк
   `Failed!`/`Passed!` с иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage8-checks/gate-unit-*.log /tmp/datacluster-stage8-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` на лог; `git diff 64ca91d -- src | grep -E '^\+.*(TODO|FIXME)'`
   — пусто; `git diff --check` — без ошибок.
10. **Ревью:** план принят до правок; после правок — ревью diff; любая
    правка после апрува аннулирует его.

## 7. Риски и непроверенное

1. **API-тесты через `WebApplicationFactory<Program>`.** Тестовый хост
   поднимает `DataCluster.StartupPanel.Api` в памяти; `Program.cs` регистрирует
   `new ContourDocker()` (создаёт движок, но не подключается к docker без
   запроса) и при отсутствии `ASPNETCORE_URLS` добавляет
   `http://127.0.0.1:5080`; TestServer это игнорирует. Риск: конфликт
   `app.Urls`/порта или отсутствие docker-сокета на хосте тестов. Обнаружение:
   красный `StartupPanelApiTests` на этапе задачи 1. Митигация: тесты не
   вызывают `/api/start|check|stop`; если `WebApplicationFactory` не поднимется
   из-за `app.Urls` — в тесте задать env `ASPNETCORE_URLS=http://127.0.0.1:0`
   через `WebApplicationFactory` `UseSetting`/фикстуру (без изменения
   продуктового `Program.cs`), либо (решение лида) перенести API-проверки в
   приёмочный прогон панели; план исходит из работоспособности стандартного
   паттерна (образец — `EtcdNodeApiFactory`). Непроверено планировщиком:
   реальный запуск теста не выполнялся (только чтение).
2. **Добавление ссылки на Web-проект в `StartupPanel.UnitTests`.** Проект
   становится тестом, ссылающимся на `DataCluster.StartupPanel.Api` и пакет
   `Microsoft.AspNetCore.Mvc.Testing` (версия 11.0.0 уже в
   `Directory.Packages.props:8`, пакет используется другими тестами). Риск:
   циклическая ссылка/восстановление пакета. Митигация: Api ссылается только
   на Core; пакет централизован; при недоступности NuGet — `/tmp`-конфиг по
   AGENTS.md. Обнаружение: Release-сборка/`dotnet test`.
3. **Проверка `etcdPassword` в существующих тестах.** После добавления
   обязательного `EtcdPassword` все существующие тесты нового контура без
   него падают на `tls-settings` («пароль etcd обязателен»). Митигация:
   обновить `Valid()` в трёх файлах (`StartupOrchestratorTests`,
   `PanelReadyTests`, `AdminPanelRepairTests`) и `PasswordParameters` в
   `SeedEnvTests`; это не ослабление — проверка `Password` остаётся. Обнаружение:
   красные тесты задачи 1 до обновления хелперов; после — 122/0/0.
4. **Временный CA: срок/часы.** Сертификат генерируется с
   `notBefore = UtcNow.AddMinutes(-5)`, `notAfter = notBefore.AddDays(1)`;
   тест проверяет ровно `TimeSpan.FromDays(1)` между `NotBefore`/`NotAfter`.
   Риск: на границе срока/при сильном расхождении часов seed (этап 9) серт
   может быть невалиден; 5 минут запаса покрывают расхождение одного хоста.
   На этапе 8 живой mTLS не проверяется (только цепочка unit-тестом).
   Обнаружение: unit-тест `GenerateBootstrap_*`; живая проверка — этап 13.
5. **Секреты в логах/ошибках.** `EtcdPassword` и PEM-ключи временного CA
   не должны попадать в `detail`, `lastError`, логи и env. Митигация: в
   `tls-settings` `detail` — только `TLS: {mode}, N=...`; проверка
   `TlsSettings_DetailDoesNotContainEtcdPassword`; `SeedEnvTests` проверяет
   отсутствие `etcd-secret`/`ETCD_PASSWORD` в env; grep-гейты §6 п.2/9.
   Непроверенное: системные логи ASP.NET Core (исключения криптографии не
   содержат PEM-значений; значений пароля в исключениях нет).
6. **Бутстрап-материал в памяти дольше прогона.** `StartupParametersStore`
   — синглтон в памяти панели; `Bootstrap` очищается в начале каждого
   прогона, но до конца жизни процесса может оставаться после завершённого
   прогона (в т.ч. `already-running` очищает старый). Канон: «только в памяти
   прогона; в ZIP не входит; после успешного бутстрапа не используются».
   Этап 8 не добавляет очистку после бутстрапа (этап 9 в треке 8→9 определит
   момент использования/очистки); риск — остаток в памяти процесса панели, не на
   диске и не в ZIP. Обнаружение: `BootstrapTlsTests` (очистка в начале,
   отсутствие в ZIP); уточнение жизненного цикла — этап 9.
7. **Полный приёмочный прогон панели выполняется после этапа 9 в треке 8→9
   (решение пользователя 2026-12-24).** Без публикации API seed на loopback,
   вызова `POST /api/etcd/password` и env seed (этап 9) seed не получает
   пароль и не завершает бутстрап; поэтому полный сценарий «подъём compose →
   старт контура → проверки → повторный старт → export → stop → зачистка без
   остатков» из AGENTS.md на этапе 8 технически невозможен. По явному решению
   пользователя (2026-12-24) он выполняется после этапа 9 в рамках одного
   трека 8→9 (не откладывается молча на этап 13); гейт приёмки этапа 8 —
   сокращённый панельный прогон §6 п.7 (compose → API/UI/`etcdPassword` →
   export и отказ импорта без `tls/` → штатный отказ `tls-settings` при пустом
   `etcdPassword` → stop → down → зачистка). Сокращённый прогон не заменяет
   полный прогон трека 8→9; решение зафиксировано в §1.1, §1.3, §4, §6 п.7,
   §9.
8. **Совместимость ZIP.** Старые архивы без `etcdPassword` импортируются с
   пустым значением; `StartupZipCodec` не меняется. Риск: регистр свойства
   (`PropertyNameCaseInsensitive=true` уже есть) — покрыт тестом
   `Import_ArchiveWithoutEtcdPassword_DefaultsToEmpty`; camelCase export —
   `Export_SettingsJson_ContainsEtcdPassword`.
9. **Бюджеты/длительность.** Новых численных бюджетов нет; API-тесты и
   unit-тесты быстрые; интеграционная серия EtcdNode ожидаемо ~4–5 мин
   (baseline 93 теста), при длительности > 5 мин — онлайн-анализ логов по
   TESTS.md §2, не перезапуск. Приёмочный панельный прогон — короткие
   команды с `timeout 30`; фаза > 60 с — автосбор логов и `[PHASE]`.
10. **Чужие области/пересечения.** `SeedSpecBuilder.cs` менялся этапом 7
    (RestartPolicy `"no"`); этап 8 его не трогает. Этап 9 будет менять
    `SeedSpecBuilder.cs`, `StartupOrchestrator.cs`, `StepIds.cs`,
    `deploy/startup-panel/docker-compose.yml` — пересечение по
    `StartupOrchestrator.cs` с этапом 8 учитывается в §9; этап 8 не должен
    оставлять в нём заготовок этапа 9. `arch/etcdnode/**` не меняется;
    `arch/startup-panel/04-tls-zip.md` после задачи 0 окончателен для этапа 8.
11. **Непроверенное планировщиком:** фактические счётчики тестов после
    реализации (база 111 взята из принятого `stage-7/review.md`; прогон не
    выполнялся — разрешены только читающие команды), работоспособность
    `WebApplicationFactory` для StartupPanel, доступность docker-хоста/registry
    при гейтах, поведение `app.Urls` под TestServer, фактический mTLS с
    временным CA на seed (полный прогон трека 8→9 после этапа 9 / этап 13).
12. **Разрушение живого контура при сокращённом приёмочном прогоне.**
    `POST /api/start` с новой сетью `$NET` проходит ветку `cleanup-repeat` и
    `ContourCleanup` удаляет контейнеры `etcd-node-*`, `etcd-seed`, точное имя
    `adminpanel` и тома с префиксами `etcd-node-`/`etcd-seed` НЕЗАВИСИМО от
    сети (`ContourCleanup.cs:16-44`; `StartupOrchestrator.cs:69-75`). Если на
    docker-хосте уже есть живой контур в другой сети, прогон молча удалит его
    контейнеры/тома (данные etcd), хотя проверка только `startup-panel` этого
    не ловит. Митигация: предусловие §6 п.7.1 — до `compose up` проверить
    отсутствие любых контейнеров `etcd-node-*`, `etcd-seed*`, `adminpanel` и
    томов `etcd-node-*`/`etcd-seed*`; при наличии — остановиться и доложить
    лиду, ничего не трогать; выполнять приёмку на выделенном чистом
    docker-хосте. Обнаружение: `precheck-containers.txt`/
    `precheck-volumes.txt` и оба grep §6 п.7.1 (обязаны быть пусты).
    Own-only семантику `ContourCleanup` в коде не ослаблять.

## 8. Открытые вопросы

Открытых вопросов нет: параметры временного CA/бутстрап-серта и
`etcdPassword` в ZIP зафиксированы принятыми ответами этапа 2 (§8.4/§8.5,
`stage-2/plan.md:1000-1002,1057-1068`) и переносятся в канон задачей 0.
Если ревью найдёт неоднозначность в параметрах бутстрап-серта (RSA/срок),
решение принимает лид до старта кода; план фиксирует RSA 2048 и срок 1 день
для бутстрап-клиентского серта и RSA 4096/1 день для временного CA.
Решение пользователя от 2026-12-24 по гейту приёмки зафиксировано явно:
гейт этапа 8 — сокращённый панельный прогон (§6 п.7); полный приёмочный
прогон стартовой панели выполняется после этапа 9 в рамках одного трека 8→9
(§1.1, §1.3, §4, §6 п.7, §7 п.7, §9) и не откладывается молча на этап 13.

## 9. Передача этапам 9–13

- **Этап 9 (бутстрап).** Потребляет из этапа 8:
  - `StartupParameters.EtcdPassword` — тело
    `POST /api/etcd/password` `{"password":"<EtcdPassword>"}`; пароль не
    логируется и не попадает в env;
  - `StartupParametersStore.Bootstrap` (`BootstrapTlsPackage`:
    `BootstrapCaCertPem` — публичная часть для env seed
    `ETCDNODE_BOOTSTRAP_CA_PEM`; `BootstrapClientCertPem`/`BootstrapClientKeyPem`
    — клиентский серт/ключ панели для mTLS-вызова; `BootstrapCaKeyPem` —
    закрытый ключ временного CA, в env не передаётся);
  - `TlsGenerator.GenerateBootstrap()` — генерация на каждом старте уже
    вызывается в `tls-settings`; этап 9 добавляет: публикацию API seed на
    `127.0.0.1:<host-port>:8080`, 13-й шаг `etcd-password` в `StepIds`/
    `StartupRunState`/`StartupOrchestrator`, `ETCDNODE_BOOTSTRAP_CA_PEM` в
    `SeedSpecBuilder.BuildEnv` (публичная часть временного CA), серверный
    TLS-материал seed для бутстрапа, `extra_hosts:
    host.docker.internal:host-gateway` в `deploy/startup-panel/docker-compose.yml`,
    бутстрап-клиент EtcdNode API; `tls-settings` уже проверяет оба пароля и
    генерирует бутстрап-материал — этапу 9 не нужно дублировать генерацию;
  - `SeedSpecBuilder.cs`, `StepIds.cs`, `StartupRunState.cs`,
    `StartupOrchestrator.cs`, `deploy/startup-panel/docker-compose.yml` —
    пересечение по этим файлам; этап 8 их не меняет (кроме оркестратора:
    `ClearBootstrap`/`SetBootstrap` и проверка `EtcdPassword`), этап 9
    продолжает с текущего HEAD после приёмки этапа 8.
  - **Полный приёмочный прогон стартовой панели** (решение пользователя
    2026-12-24): после этапа 9 в рамках одного трека 8→9 выполнить подъём
    compose → старт контура с валидным `etcdPassword` (установка пароля
    etcd через `POST /api/etcd/password`) → проверки → повторный старт →
    export → stop → зачистка без остатков; снять docker-логи/inspect до
    удаления, записать артефакты и телеметрию. Это обязательное продолжение
    приёмки трека 8→9, а не опциональная проверка этапа 13.
- **Этапы 10–11 (AdminPanel).** Не зависят от этапа 8; `arch/adminpanel/**`,
  `src/DataCluster.AdminPanel.*` не менялись.
- **Этап 12 (харнесс в роли seed).** Использует контракт канона
  `arch/startup-panel/04-tls-zip.md` (временный CA, бутстрап-серт) и
  `arch/etcdnode/09-api-sections.md` §4; код этапа 8 не требуется.
- **Этап 13 (интеграция и приёмка по спеке).** Интеграционные покрытия §6.2
  и финальная приёмка задачи; живые проверки: seed принимает пароль по
  временному CA/CN `seed`, после бутстрапа временный CA не принимается;
  `etcdPassword` сохраняется в памяти/export/import; UI-поле без эха. Полный
  приёмочный прогон стартовой панели (подъём compose → старт контура с
  установкой пароля etcd через этап 9 → проверки → повторный старт → export →
  stop → зачистка без остатков) по решению пользователя 2026-12-24 выполняется
  после этапа 9 в рамках одного трека 8→9 (см. выше и §6 п.7); этап 13 его не
  заменяет и не отменяет. Гейт этапа 8 §6 п.7 — сокращённый панельный прогон
  без валидного старта контура; он не заменяет полный прогон трека 8→9.
