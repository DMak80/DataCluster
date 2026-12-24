# Ревью кода этапа 10 — задача 1 (env-опции входных точек и TLS): первое

- **Вид:** код, первое ревью задачи 1.
- **Дата:** 2026-12-24.
- **Что ревьюится:** реализация «Задачи 1» плана `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md` (`plan.md:800–970`): новые `src/DataCluster.AdminPanel.Etcd/ApiOptions.cs`, `src/DataCluster.AdminPanel.Etcd/ApiTlsOptions.cs`, изменённый `src/DataCluster.AdminPanel.Api/Program.cs`, тесты `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs` и новый `src/tests/DataCluster.AdminPanel.UnitTests/Program/ApiOptionsTests.cs`; отчёт исполнителя `docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-1-report.md`. Ветка `feat-adminpanel`, worktree `.worktrees/feat-adminpanel`, база — принятая задача 0 (`fce7000`/ревью `1563585` по `task-1-report.md:5`); по логу `/tmp/datacluster-stage10-task1-commit.log:1–6` результат закоммичен как `9601772`.

## Чек-лист проверок

- [x] **Каркас отчёта создан.** Сначала записаны шапка, чек-лист и пустые разделы этого отчёта; затем по каждому пункту вписаны результат и доказательства.
- [x] **Сверка с задачей 1 плана: состав файлов и дословность.** Изменены ровно 5 путей задачи; новые типы, регистрации и тесты совпадают с планом:
  - `ApiOptions.cs:1–11` дословно совпадает с `plan.md:819–829` (класс `sealed`, `[Config("AdminPanel:Api")]`, `string[] Endpoints = []`, русские XML-комментарии);
  - `ApiTlsOptions.cs:1–24` дословно совпадает с `plan.md:833–856` (`[Config("AdminPanel:Api:Tls")]`, `string?` для `ClientCert`/`ClientKey`/`ClientCaPem`, `[ConfigurationKeyName("client_cert"/"client_key"/"client_ca_pem")]` на строках 14, 18, 22);
  - `Program.cs:25` — добавленный комментарий дословно по `plan.md:860`; существующая строка `Program.cs:24` сохранена (план говорит «дополнить», текст нового комментария присутствует полностью; на исполнение не влияет); `Program.cs:31–32` — две регистрации `Configure<ApiOptions>`/`Configure<ApiTlsOptions>` дословно по `plan.md:863–864` сразу после `Configure<AuthOptions>` (`Program.cs:30`);
  - `AdminPanelEnvironmentSourceTests.cs:6–9` — определение коллекции и атрибуты по `plan.md:872–876`; факт `Maps_ApiEndpointsArray` (`:48–61`) дословно по `plan.md:880–893`; существующие два факта (`:12–46`) не тронуты (дифф `diff.log:35–38` — только добавление);
  - `ApiOptionsTests.cs:1–48` дословно по `plan.md:900–947`, включая `[Collection("AdminPanelEnvironment")]` (`:7`), канонические имена env (`:15–19`) и снятие переменных в `finally` (`:42–46`);
  - `git diff --stat` (`/tmp/datacluster-stage10-task1-diffstat.log:1–4`): 2 изменённых файла, 22 вставки, 0 удалений (`Program.cs` +3, тест +19); полный дифф `/tmp/datacluster-stage10-task1-diff.log:1–54` других изменений не содержит.
- [x] **Имена env и привязка конфигурации.** Противоречий нет:
  - `ADMINPANEL_API__ENDPOINTS__0..N`: `AdminPanelEnvironmentSource.cs:48–53` делит остаток по `__`, приводит сегменты к нижнему регистру и сохраняет `_`; для `ADMINPANEL_API__ENDPOINTS__0` получается `AdminPanel:api:endpoints:0`, что связывается с секцией `AdminPanel:Api` (`Program.cs:31`) и `ApiOptions.Endpoints` (`ApiOptions.cs:10`) без учёта регистра; тест маппинга `AdminPanelEnvironmentSourceTests.cs:48–61`;
  - `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`: при сохранении `_` (`AdminPanelEnvironmentSource.cs:50–52`) ключи становятся `AdminPanel:api:tls:client_cert`/`client_key`/`client_ca_pem`; без `[ConfigurationKeyName]` свойства `ClientCert`/`ClientKey`/`ClientCaPem` не связались бы, атрибуты стоят (`ApiTlsOptions.cs:14–23`), секция `AdminPanel:Api:Tls` зарегистрирована (`Program.cs:32`);
  - имена и ключи соответствуют плану §3.1 (`plan.md:523–535`), канону `arch/adminpanel/01-architecture.md:111–127` (имена env — строки 113–116, секции/поля/`ConfigurationKeyName` — строки 122–127) и `arch/adminpanel/02-etcd-contract.md:80–81,103–105`;
  - `ApiOptionsTests.cs:33–40` проверяет фактическую связку через `AddAdminPanelEnvironment()` → `GetSection(...).Get<T>()` для обоих массивов входных точек и всех трёх TLS-полей; без `[ConfigurationKeyName]` или с неверными именами env тест упал бы.
- [x] **Соответствие спеке, черновику и канону.** Противоречий нет:
  - спека §4.4 (`spec.md:247–270`) и §5.2 (`spec.md:315–323`): входные точки API панели — из env декларации, клиентский серт/ключ — через env контейнера; §6.2 (`spec.md:368–369`) — входные точки из декларации; §7 «Этап 10» (`spec.md:432–434`) — входные точки API из декларации и клиентский сертификат из env. Задача 1 регистрирует именно опции этих источников; потребление их в `WorkerTlsMaterial`/discovery — задачи 2–4 плана (`plan.md:972+`, `:447–478`), вне объёма задачи 1;
  - черновик: решения о discovery/входных точках из env (`draft.md:76–83,235–245`) и о замене etcd-эндпоинтов на API-эндпоинты (`draft.md:145–147`) согласуются с именами `ADMINPANEL_API__ENDPOINTS__*` и TLS-env;
  - канон: `01-architecture.md:79–98` (mTLS из env, CA `ADMINPANEL_API__TLS__CLIENT_CA_PEM`), `01-architecture.md:109–127` (секции `AdminPanel:Api`, `AdminPanel:Api:Tls`, поля и `[ConfigurationKeyName]`), `02-etcd-contract.md:76–115` (discovery и env-эндпоинты, TLS) — код зеркалит канон; `arch/` в задаче 1 не менялся, что соответствует плану (`plan.md:806–813`; канон обновлён задачей 0).
- [x] **Тесты: логика, изоляция env, красная/зелёная фазы, счётчик 98.** Замечаний нет:
  - оба новых факта проверяют поведение: `AdminPanelEnvironmentSourceTests.Maps_ApiEndpointsArray` (`:48–61`) — маппинг env в ключ конфигурации; `ApiOptionsTests.ApiAndTls_BindFromAdminPanelEnvironment` (`:10–47`) — привязку массива из двух входных точек и трёх TLS-значений к типам опций через `ConfigurationBinder`; тавтологией не являются, от порядка запуска не зависят, фиксированных sleep и `skip`/`Ignore` нет;
  - изоляция env от параллельного xUnit: в `AdminPanelEnvironmentSourceTests.cs:6–7` объявлена `[CollectionDefinition("AdminPanelEnvironment", DisableParallelization = true)]`, ею помечены и `AdminPanelEnvironmentSourceTests` (`:9`), и `ApiOptionsTests` (`ApiOptionsTests.cs:7`); оба тестовых класса в одной непараллельной коллекции; все переменные снимаются в `finally` (`AdminPanelEnvironmentSourceTests.cs:24–27,42–45,57–60`; `ApiOptionsTests.cs:42–46`), утечки состояния между тестами нет; тесты чисто юнит-локальные, без docker/E2E, динамических портов и внешних ресурсов;
  - красная фаза: `/tmp/datacluster-stage10-task1-red-build2.log:15–16,22–26` — `EXIT=1`, 0 предупреждений, 2 ошибки `CS0246` на `ApiOptionsTests.cs(34,63)` и `(35,67)` для отсутствующих `ApiOptions`/`ApiTlsOptions`; соответствует плану `plan.md:951–958` (в красной фазе проект не собирается целиком, `dotnet test` не запускается — `task-1-report.md:46`);
  - зелёная фаза: `/tmp/datacluster-stage10-task1-green-build.log:9–16` — сборка `DataCluster.AdminPanel.UnitTests` и зависимостей успешна, 0 предупреждений / 0 ошибок, `EXIT=0`; `/tmp/datacluster-stage10-task1-green-test.log:4–5` — `Passed! Failed: 0, Passed: 98, Skipped: 0, Total: 98`, `EXIT=0`; +2 к базовым 96 ровно по двум добавленным фактам (`plan.md:959–961`), удалённых/ослабленных тестов нет (`diff.log:20–54` — только вставки);
  - `git diff --check` — пусто, `EXIT=0` (`/tmp/datacluster-stage10-task1-diffcheck.log:1`).
- [x] **Сборка по коду: типы, using, DI, nullable, атрибуты.** Ошибок компиляции по чтению не видно:
  - `ApiOptions.cs:1–3` и `ApiTlsOptions.cs:1–4` — корректные `using` (`DataCluster.Shared.Core.DI` есть у `EtcdOptions.cs:1`, `Microsoft.Extensions.Configuration` — для `ConfigurationKeyName`), namespace `DataCluster.AdminPanel.Etcd` совпадает с `Program.cs:9` (`using DataCluster.AdminPanel.Etcd;`), поэтому типы в `Program.cs:31–32` разрешаются; `[Config]` определён в `ConfigAttribute.cs:3–7` и используется по образцу `EtcdOptions.cs:6`/`AuthOptions.cs:7`;
  - `Program.cs:26` подключает env-источник до регистраций (`:28–32`), секции `"AdminPanel:Api"` и `"AdminPanel:Api:Tls"` непустые и совпадают с `[Config]`-именами (`ApiOptions.cs:6`, `ApiTlsOptions.cs:10`); регистрация `Configure<T>` в DI соответствует плану `plan.md:861–865` и не требует новых пакетов; `Microsoft.Extensions.Configuration.Binder` доступен тестовому проекту транзитивно через `FrameworkReference` `DataCluster.AdminPanel.Api.csproj:1` (`Sdk.Web`) → `UnitTests.csproj:23` (`plan.md:962–965`);
  - nullable: `ApiTlsOptions` поля `string?` (`ApiTlsOptions.cs:15,19,23`) — корректно для отсутствующего env; `ApiOptions.Endpoints` не-nullable с инициализатором `[]` (`ApiOptions.cs:10`), как `EtcdOptions.cs:10`; warning-as-error (`src/Directory.Build.props:6–7`) не нарушается; `ImplicitUsings` и `Xunit`/`FluentAssertions` (`UnitTests.csproj:3–5`) покрывают `Environment`, `[Fact]`, `[Collection*]`, `Should()`;
  - факт успешной Release-сборки подтверждается логом `/tmp/datacluster-stage10-task1-green-build.log:11–16` (ревьюер сам сборку не запускал).
- [x] **Границы диффа, гигиена, отчёт исполнителя и логи.** Замечаний нет:
  - `/tmp/datacluster-stage10-task1-status.log:1–7`: изменены только `src/DataCluster.AdminPanel.Api/Program.cs` и `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs`, созданы только `ApiOptions.cs`, `ApiTlsOptions.cs`, `ApiOptionsTests.cs` и отчёт; в задачу 1 не входят и не изменены `AdminPanelEnvironmentSource.cs`, `EtcdOptions.cs`, `WorkerApiOptions.cs`, `appsettings.json`, `Directory.Packages.props`, `deploy/**`, `docker/**`, `arch/**` (прочитанное содержимое и `diff.log:1–54` это подтверждают);
  - `/tmp/datacluster-stage10-task1-commit.log:1–6`: коммит `9601772` — 6 файлов, 206 вставок (11 + 24 + 48 + 101 строки новых файлов/отчёта + 22 вставки изменённых = 206), других путей нет; отчёт `task-1-report.md:13` на момент передачи говорил «коммит не делался», лог коммита относится к последующему коммиту лида с тем же составом;
  - мёртвого кода, закомментированных блоков, отладочных логов, `TODO`, P/Invoke, новых бюджетов/ключей `appsettings.json` нет; комментарии на русском (`ApiOptions.cs:5,9`; `ApiTlsOptions.cs:6–9,13,17,21`); секреты в тестах — фиктивные литералы `CERT-PEM`/`KEY-PEM`/`CA-PEM` (`ApiOptionsTests.cs:25–27`), реальных секретов и их логирования нет;
  - утверждения `task-1-report.md:52–58,66–77,81–90` сверены с файлами и логами: имена/строки типов и регистраций, 98/0/0, `git diff --stat` 2 файла/22 вставки, `git diff --check` пусто, 5 путей задачи + отчёт — совпадают; непроверенное в отчёте честно перечислено (`task-1-report.md:98–101`).
- [x] **Вердикт и счётчики по важностям.** См. раздел «Вердикт».

## Что сверялось

- **План:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md` — задача 1 (`:800–970`), контракт env → опции §3.1 (`:521–535`), карта изменений §2.2 (`:447–451`), цель этапа (`:28–127`), последующие задачи 2–4 в части границ (`:972–1005`).
- **Спека:** `docs/superpowers/2026-12-20-etcd-gateway/spec.md` §4.4 (`:247–270`), §5.2 (`:307–328`), §5.3 (`:330–334`), §6.2 (`:354–371`), §7 «Этап 10» (`:430–434`).
- **Черновик:** `docs/superpowers/2026-12-20-etcd-gateway/draft.md` (`:76–83,145–147,235–245`).
- **Канон:** `arch/adminpanel/01-architecture.md` §6, §8 (`:79–98,109–127`), `arch/adminpanel/02-etcd-contract.md` §1, §5, §7 (`:11–22,76–115,131–140`).
- **Отчёт исполнителя:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-1-report.md` целиком.
- **Код и тесты:** `ApiOptions.cs`, `ApiTlsOptions.cs`, `Program.cs`, `AdminPanelEnvironmentSource.cs`, `AdminPanelEnvironmentSourceTests.cs`, `ApiOptionsTests.cs`, `EtcdOptions.cs`, `WorkerApiOptions.cs`, `AuthOptions.cs`, `ConfigAttribute.cs`, `CoreModule.cs`, `DataCluster.AdminPanel.Api.csproj`, `DataCluster.AdminPanel.Etcd.csproj`, `DataCluster.AdminPanel.UnitTests.csproj`, `src/Directory.Build.props`, `src/Directory.Packages.props`.
- **Логи (только чтение):** `/tmp/datacluster-stage10-task1-red-build2.log`, `-green-build.log`, `-green-test.log`, `-diffcheck.log`, `-status.log`, `-diffstat.log`, `-diff.log`, `-commit.log`.
- **Вне объёма:** задачи 2–6 этапа 10 (потребители опций, discovery, интеграционные тесты, полная сборка решения и гейты), этапы 11–13, фактическая сборка/тесты/рантайм.

## Метод

Прочитаны перечисленные файлы целиком или указанные разделы; содержимое новых файлов, изменённых мест и тестов сверено с планом, спекой, каноном и логами по строкам. Сборка, тесты, `git`/`grep`/shell-команды ревьюером не запускались; единственный изменённый файл — этот отчёт. Логи исполнителя из `/tmp` прочитаны как файлы; их достоверность проверена согласованностью с текущим кодом и диффом.

## Вердикт

**Принимается.**

- Критично: **0**
- Высокая: **0**
- Средняя: **0**
- Низкая: **0**
- NIT: **0**

Открытых пунктов: **0**.

**Непроверенное чтением:** фактический запуск сборки, тестов и рантайма не выполнялся (запрещён ревьюеру); успешная Release-сборка `DataCluster.AdminPanel.UnitTests` и 98/0/0 подтверждены только прочитанными логами `/tmp/datacluster-stage10-task1-green-*.log`, красная фаза — `-red-build2.log`. Не проверялось живое связывание `IOptions<ApiOptions>`/`IOptions<ApiTlsOptions>` в запущенном DI-контейнере `Program` — это предмет задач 2–4 и интеграционных гейтов; задача 1 по плану проверяет привязку через `AddAdminPanelEnvironment` → `Get<T>()` (`ApiOptionsTests.cs:33–40`). `git status`/`git diff` инструментально не перезапускались — границы подтверждены прочитанным кодом, диффом и логами `-status`/`-diff`/`-commit`.

## Проверка пунктов предыдущих ревью

Не применимо: это первое код-ревью задачи 1. Предыдущее содержимое `review.md` относилось к код-ревью задачи 0 (вердикт «принимается», 0 открытых пунктов) и по TASKS.md §6–§7 перезаписано отчётом по задаче 1; открытых пунктов предыдущего ревью нет.

## Пункты

Открытых пунктов нет. Новых замечаний по важностям нет; номера N1…n не заводились.

## Итог

- Всего открытых пунктов: **0** (Критично 0, Высокая 0, Средняя 0, Низкая 0, NIT 0).
- Задача 1 выполнена по плану: `ApiOptions` (`AdminPanel:Api`) и `ApiTlsOptions` (`AdminPanel:Api:Tls` с `[ConfigurationKeyName]`) созданы, зарегистрированы в `Program.cs:31–32`, env `ADMINPANEL_API__ENDPOINTS__0..N` и `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` связаны; два новых теста изолированы в непараллельной коллекции с очисткой env; по логам красная фаза — `CS0246` (2 ошибки), зелёная — 98 passed / 0 failed / 0 skipped, 0 предупреждений/ошибок сборки; границы диффа — 5 путей задачи + отчёт, без правок вне задачи.
- Задача 1 **принимается**; открытых замечаний нет.
- Не проверялось (в силу запрета на запуск): фактический прогон сборки/тестов/рантайма ревьюером, живое DI-связывание опций в запущенном `Program`, `git`-статус напрямую; подтверждение — по чтению файлов и логам исполнителя.
