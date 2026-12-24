# Этап 10 — задача 1: отчёт

- **Задача:** env-опции входных точек и TLS (`ApiOptions`/`ApiTlsOptions`).
- **Ветка/worktree:** `feat-adminpanel`, `.worktrees/feat-adminpanel`.
- **База:** задача 0 принята (`fce7000`, ревью `1563585`); HEAD при старте задачи — `1563585`.
- **План:** `stage-10/plan.md` §5 «Задача 1» (строки 800–970), ревью `stage-10/review.md` — план принят.
- **Изменяемые файлы (единственные в задаче):**
  - создать `src/DataCluster.AdminPanel.Etcd/ApiOptions.cs`;
  - создать `src/DataCluster.AdminPanel.Etcd/ApiTlsOptions.cs`;
  - изменить `src/DataCluster.AdminPanel.Api/Program.cs` (строки 24–29);
  - изменить `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs`;
  - создать `src/tests/DataCluster.AdminPanel.UnitTests/Program/ApiOptionsTests.cs`.
- **Коммит:** не делался (закоммитит лид).

## Чек-лист

- [x] Каркас отчёта создан.
- [x] Красная фаза: тесты добавлены до типов; сборка `DataCluster.AdminPanel.UnitTests` падает с CS0246 (`ApiOptions`/`ApiTlsOptions`); лог в `/tmp`.
- [x] Реализация: `ApiOptions.cs`, `ApiTlsOptions.cs`.
- [x] Реализация: `Program.cs` — комментарий env, `Configure<ApiOptions>`, `Configure<ApiTlsOptions>`.
- [x] Зелёная фаза: Release-сборка `DataCluster.AdminPanel.UnitTests` — 0 ошибок / 0 предупреждений; лог в `/tmp`.
- [x] Зелёная фаза: тесты `DataCluster.AdminPanel.UnitTests --no-build` — 98 passed / 0 failed / 0 skipped; лог в `/tmp`.
- [x] Проверки: `git diff --check`, `git status --short`, границы диффа; лог в `/tmp`.
- [x] Итог и непроверенное записаны в отчёт.

## 1. Красная фаза (до типов)

Сначала до появления типов внесены правки тестов по плану (plan.md:866–947):

1. `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs`:
   - в том же файле объявлена коллекция `[CollectionDefinition("AdminPanelEnvironment", DisableParallelization = true)] public sealed class AdminPanelEnvironmentCollection;`;
   - класс помечен `[Collection("AdminPanelEnvironment")]`;
   - добавлен факт `Maps_ApiEndpointsArray` (маппинг `ADMINPANEL_API__ENDPOINTS__0` → `AdminPanel:Api:Endpoints:0`, снятие переменной в `finally`).
2. Создан `src/tests/DataCluster.AdminPanel.UnitTests/Program/ApiOptionsTests.cs` — класс `[Collection("AdminPanelEnvironment")]` с фактом `ApiAndTls_BindFromAdminPanelEnvironment` (привязка `ApiOptions.Endpoints` и `ApiTlsOptions.ClientCert/ClientKey/ClientCaPem` через `AddAdminPanelEnvironment` → `GetSection(...).Get<T>()`; имена env канонические, снятие в `finally`).

Типы `ApiOptions`/`ApiTlsOptions` ещё не созданы. Сборка тестового проекта (фон, лог `/tmp/datacluster-stage10-task1-red-build2.log`, команда с env-префиксом при самой команде):

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-task1/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-task1/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-task1/nuget-scratch dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo > /tmp/datacluster-stage10-task1-red-build2.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-task1-red-build2.log
```

Результат (`EXIT=1`): `Предупреждений: 0`, `Ошибок: 2` —
- `ApiOptionsTests.cs(34,63): error CS0246: Не удалось найти тип или имя пространства имен "ApiOptions"`;
- `ApiOptionsTests.cs(35,67): error CS0246: Не удалось найти тип или имя пространства имен "ApiTlsOptions"`.

Красная фаза подтверждена: проект `DataCluster.AdminPanel.UnitTests` не собирается целиком из-за отсутствующих типов, поэтому ни один тест проекта (включая `Maps_ApiEndpointsArray`) в красной фазе не запускался; `dotnet test --no-build` не запускался — свежий бинарник не собрался (по плану plan.md:951–958).

**Инфраструктурное замечание:** первая попытка сборки без переноса NuGet-кэша в `/tmp` (лог `/tmp/datacluster-stage10-task1-red-build.log`, `EXIT=1`) упала не на коде, а на `NU1900`: `Access to the path '/Users/demakaev/.local/share/NuGet/http-cache/.../vuln_index.dat-new' is denied` (предупреждение как ошибка). По разделу AGENTS.md о недоступных правах созданы каталоги `/tmp/datacluster-stage10-task1/{nuget-http-cache,nuget-plugins-cache,nuget-scratch}` (лог `/tmp/datacluster-stage10-task1-mkdir.log`, `EXIT=0`) и env-префикс `NUGET_HTTP_CACHE_PATH/NUGET_PLUGINS_CACHE_PATH/NUGET_SCRATCH` добавлен при самой команде; версии пакетов и файлы репозитория не менялись. Повторная сборка дала ожидаемую ошибку компиляции CS0246.

## 2. Реализация

1. Создан `src/DataCluster.AdminPanel.Etcd/ApiOptions.cs` дословно по плану (plan.md:817–830): `[Config("AdminPanel:Api")] public sealed class ApiOptions` с `public string[] Endpoints { get; set; } = [];`.
2. Создан `src/DataCluster.AdminPanel.Etcd/ApiTlsOptions.cs` дословно по плану (plan.md:831–857): `[Config("AdminPanel:Api:Tls")] public sealed class ApiTlsOptions` с `[ConfigurationKeyName("client_cert")] ClientCert`, `[ConfigurationKeyName("client_key")] ClientKey`, `[ConfigurationKeyName("client_ca_pem")] ClientCaPem` (все `string?`).
3. `src/DataCluster.AdminPanel.Api/Program.cs`:
   - существующая строка комментария (строка 24) оставлена, после неё добавлена строка по плану (plan.md:860): `// ADMINPANEL_API__ENDPOINTS__0 → AdminPanel:Api:Endpoints:0; ADMINPANEL_API__TLS__CLIENT_* → AdminPanel:Api:Tls:* (корень AdminPanel: сохраняется).`;
   - после `Configure<AuthOptions>` добавлены (plan.md:863–864):
     `builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection("AdminPanel:Api"));`
     `builder.Services.Configure<ApiTlsOptions>(builder.Configuration.GetSection("AdminPanel:Api:Tls"));`.

Не изменялись: `AdminPanelEnvironmentSource.cs`, `EtcdOptions.cs`, `WorkerApiOptions.cs`, `appsettings.json`, `Directory.Packages.props`, `deploy/**`, `docker/**`; новые ключи/бюджеты не вводились.

## 3. Зелёная фаза (после типов и Configure)

Все команды запущены в фоне из worktree `feat-adminpanel`, полный вывод — в файлы `/tmp/datacluster-stage10-task1-*.log`:

1. Сборка (лог `/tmp/datacluster-stage10-task1-green-build.log`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-task1/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-task1/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-task1/nuget-scratch dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --nologo > /tmp/datacluster-stage10-task1-green-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-task1-green-build.log
   ```
   Результат: `Сборка успешно завершена.`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`.
2. Тесты (`--no-build`, после сборки, отдельной командой; лог `/tmp/datacluster-stage10-task1-green-test.log`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-task1/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage10-task1/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage10-task1/nuget-scratch dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build --nologo > /tmp/datacluster-stage10-task1-green-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage10-task1-green-test.log
   ```
   Результат: `Passed!  - Failed:     0, Passed:    98, Skipped:     0, Total:    98, Duration: 3 s - DataCluster.AdminPanel.UnitTests.dll (net11.0)`, `EXIT=0` — 98 passed / 0 failed / 0 skipped (96 → 98, +2: `AdminPanelEnvironmentSourceTests.Maps_ApiEndpointsArray` и `ApiOptionsTests.ApiAndTls_BindFromAdminPanelEnvironment`; оба новых факта вошли в прогон, суммарный счётчик вырос ровно на 2).
3. `git diff --check` (лог `/tmp/datacluster-stage10-task1-diffcheck.log`): пусто, `EXIT=0` — ошибок нет.
4. `git diff --stat` (лог `/tmp/datacluster-stage10-task1-diffstat.log`): 2 файла, 22 вставки, 0 удалений (`Program.cs` +3, `AdminPanelEnvironmentSourceTests.cs` +19); полный diff — `/tmp/datacluster-stage10-task1-diff.log`.

## 4. Границы диффа и итог

`git status --short` (лог `/tmp/datacluster-stage10-task1-status.log`, `EXIT=0`):

```
 M src/DataCluster.AdminPanel.Api/Program.cs
 M src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs
?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-1-report.md
?? src/DataCluster.AdminPanel.Etcd/ApiOptions.cs
?? src/DataCluster.AdminPanel.Etcd/ApiTlsOptions.cs
?? src/tests/DataCluster.AdminPanel.UnitTests/Program/ApiOptionsTests.cs
```

- Изменены/созданы ровно 5 путей задачи из плана (2 новых production-типа, `Program.cs`, `AdminPanelEnvironmentSourceTests.cs`, новый `ApiOptionsTests.cs`) плюс этот отчёт.
- Не изменялись: `AdminPanelEnvironmentSource.cs`, `EtcdOptions.cs`, `WorkerApiOptions.cs`, `appsettings.json`, `Directory.Packages.props`, `deploy/**`, `docker/**`, `arch/**`, задачи 2–6 (`WorkerTls*`, `PanelSettings*`, `CertificateCheckService`, `Discovery*`, `SnapshotRefresher`, потребители discovery и т. д.).
- Коммит не делался (по указанию лида).

**Итог:** задача 1 выполнена — `ApiOptions` (секция `AdminPanel:Api`) и `ApiTlsOptions` (секция `AdminPanel:Api:Tls`, ключи `client_cert`/`client_key`/`client_ca_pem` через `[ConfigurationKeyName]`) созданы, зарегистрированы через `Configure<...>` в `Program.cs`; env `ADMINPANEL_API__ENDPOINTS__0..N` и `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` связаны; юнит-тесты `DataCluster.AdminPanel.UnitTests` — 98 passed / 0 failed / 0 skipped.

**Не проверено:**
- полная Release-сборка `src/DataCluster.slnx` (0/0) и остальные юнит-серии/интеграционные серии — это гейты задачи 6; в задаче 1 собрана Release только `DataCluster.AdminPanel.UnitTests` вместе с её зависимостями (`AdminPanel.Api`/`AdminPanel.Etcd`/`AdminPanel.Core` и др.) — 0 ошибок / 0 предупреждений;
- реальное связывание `IOptions<ApiOptions>`/`IOptions<ApiTlsOptions>` в запущенном DI-контейнере `Program` и потребление этих опций задачами 2–4 (в задаче 1 проверена привязка конфигурации через `AddAdminPanelEnvironment` → `GetSection(...).Get<T>()`);
- интеграционные тесты AdminPanel (7 фактов) не запускались — в задачу 1 не входили, их код не менялся.
