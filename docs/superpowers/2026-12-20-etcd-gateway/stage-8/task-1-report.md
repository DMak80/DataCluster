# Этап 8 — Задача 1: отчёт исполнителя

- **Задача:** пароль etcd оператора (`etcdPassword`): параметр, UI/API, память, ZIP, проверка `tls-settings`, тесты (задача 1 плана этапа 8).
- **Worktree:** `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`, ветка `feat-etcd-gateway`.
- **План:** `docs/superpowers/2026-12-20-etcd-gateway/stage-8/plan.md` §5 «Задача 1»; ревью плана — `stage-8/review.md` («принимается»).
- **Коммит:** не делается (закоммитит лид).

## Чек-лист

- [x] Каркас отчёта создан.
- [x] Шаг 1 (красная фаза): правки тестового проекта и тестов; сборка/тесты — лог в `/tmp`, результат зафиксирован.
- [x] Шаг 2a: только свойство `EtcdPassword` и `public partial class Program;`; прогон — красный ровно `TlsSettings_EmptyEtcdPassword_FailsWithDetailEtcdPasswordRequired`; зафиксировано.
- [x] Шаг 2b: проверка `EtcdPassword` в `TlsSettingsAsync` и UI-поле `etcd-password` (load/save, шапка).
- [x] Шаг 3 (зелёная фаза): сборка + `DataCluster.StartupPanel.UnitTests` 122 passed / 0 failed / 0 skipped — логи в `/tmp`, зафиксировано.
- [x] Гигиена диффа (`git diff --check`, границы изменённых файлов).
- [x] Итог и непроверенное записаны.

## 1. Красная фаза

### 1.1. Правки шага 1 (тесты и вспомогательные хелперы)

Внесены правки плана задачи 1, шаг 1:
- `src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj` — добавлены `PackageReference Include="Microsoft.AspNetCore.Mvc.Testing"` и `ProjectReference` на `DataCluster.StartupPanel.Api`.
- `StartupOrchestratorTests.cs` (`Valid`), `PanelReadyTests.cs` (`Valid`), `AdminPanelRepairTests.cs` (`Valid`) — добавлено `EtcdPassword = "etcd-secret",` рядом с `Password = "secret",`.
- `SeedEnvTests.cs` — `PasswordParameters` получил `EtcdPassword = "etcd-secret"`; в `Env_DoesNotContainPlainPassword` добавлены две проверки: `env.Values.Should().NotContain("etcd-secret")` и `env.Keys.Should().NotContain(k => k.Contains("ETCD_PASSWORD", StringComparison.OrdinalIgnoreCase))`.
- `StartupParametersDefaultsTests.cs` — в `Defaults_AreCanonical` после проверки `Password` добавлено `parameters.EtcdPassword.Should().BeEmpty();`.
- Создан `EtcdPasswordTests.cs` (2 теста, код по плану).
- `StartupZipCodecTests.cs` — добавлены 3 теста после `Roundtrip_KeepsPasswordAndCaKey` до `Import_WithoutCaKey_IsRejected`: `Export_SettingsJson_ContainsEtcdPassword`, `Roundtrip_KeepsEtcdPassword`, `Import_ArchiveWithoutEtcdPassword_DefaultsToEmpty`.
- `PanelReadyTests.cs` — добавлены 3 теста после `TlsSettings_DetailDoesNotContainPassword`: `TlsSettings_EmptyEtcdPassword_FailsWithDetailEtcdPasswordRequired`, `TlsSettings_DetailDoesNotContainEtcdPassword`, `AlreadyRunning_EmptyEtcdPassword_IsNotValidated`.
- Создан `StartupPanelApiTests.cs` (3 теста, код по плану; `WebApplicationFactory<Program>`).

### 1.2. Сборка красной фазы

Лог: `/tmp/datacluster-stage8-task1-red-build.log`. Команда: `dotnet build src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release` с env-префиксом из §6 плана (пути `/tmp/datacluster-stage8-task1-checks/...`, `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock` — сокет существует, см. `/tmp/datacluster-stage8-task1-setup.log`).

Результат: сборка **красная**, `EXIT=1`, «Ошибок: 21», «Предупреждений: 0». Фактические ошибки (лог):
- `CS0117`/`CS1061` «"StartupParameters" не содержит определение для "EtcdPassword"» — в `SeedEnvTests.cs(6)`, `StartupOrchestratorTests.cs(9)`, `PanelReadyTests.cs(9,62,100)`, `AdminPanelRepairTests.cs(9)`, `StartupParametersDefaultsTests.cs(13)`, `EtcdPasswordTests.cs(9,11,20,21)`, `StartupZipCodecTests.cs(66,74,77,87)` — как и ожидалось планом (отсутствующее свойство `EtcdPassword`).
- `xUnit1051` (анализатор xunit v3, `TreatWarningsAsErrors=true`) — в `StartupPanelApiTests.cs` вызовы `PutAsJsonAsync`/`GetFromJsonAsync`/`GetByteArrayAsync`/`ReadToEndAsync` без `CancellationToken` (строки 29,31,39,47,49,52). Это механическая правка относительно сниппета плана: в тест передаётся `TestContext.Current.CancellationToken` (без изменения смысла проверок), иначе проект не собирается с `TreatWarningsAsErrors=true`. Правка внесена в `StartupPanelApiTests.cs` до следующей сборки.
- Отдельного `CS0122` по `Program` в этом логе нет (ожидание плана не подтвердилось буквально); после добавления свойства и `partial Program` сборка перепроверяется.

Исправление `xUnit1051` в `StartupPanelApiTests.cs`: `var ct = TestContext.Current.CancellationToken;` в каждом тесте и передача `ct` в `PutAsJsonAsync`, `GetFromJsonAsync`, `GetByteArrayAsync`, `ReadToEndAsync`.



## 2. Реализация

### 2.1. Шаг 2a: только свойство `EtcdPassword` и `public partial class Program;`

Внесено (до проверки в оркестраторе и UI):
- `src/DataCluster.StartupPanel.Core/StartupParameters.cs` — после `Password` добавлено свойство `EtcdPassword` с XML-комментарием по плану (значение по умолчанию `string.Empty`).
- `src/DataCluster.StartupPanel.Api/Program.cs` — после `public sealed record DockerCheckRequest(DockerSettings? Docker);` добавлено `public partial class Program;`; endpoints не менялись.

Сборка: `dotnet build src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release` (env-префикс из §6 плана), лог `/tmp/datacluster-stage8-task1-mid-build.log` — «Сборка успешно завершена», «Предупреждений: 0», «Ошибок: 0», `EXIT=0`. Отдельный `CS0122` по `Program` при сборке без `partial` не проявился (лог красной фазы), а с `partial` сборка зелёная.

Тесты промежуточного состояния: `dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build` (env-префикс из §6 плана), лог `/tmp/datacluster-stage8-task1-mid-test.log`:
- `Failed!  - Failed: 1, Passed: 121, Skipped: 0, Total: 122`, `EXIT=1`.
- Упал ровно один тест — `PanelReadyTests.TlsSettings_EmptyEtcdPassword_FailsWithDetailEtcdPasswordRequired`: «Expected Step(state, StepIds.TlsSettings).State to be StartupStepState.Failed {value: 3}, but found StartupStepState.Ok {value: 2}.» (проверки `EtcdPassword` в оркестраторе ещё нет; тест падает на первой проверке состояния шага, а не на `Run == Completed`, как предполагал план — фактическое сообщение зафиксировано).
- Остальные новые тесты (`EtcdPasswordTests` 2, ZIP +3, `StartupPanelApiTests` 3, остальные `PanelReadyTests` +2) прошли, т.к. сериализация нового свойства и HTTP-контракт работают автоматически.

### 2.2. Шаг 2b: проверка `EtcdPassword` в `TlsSettingsAsync` и UI-поле

Внесено:
- `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — в `TlsSettingsAsync` после проверки `Password` (`throw new ApplicationException("пароль обязателен")`) добавлено:
  ```csharp
  if (string.IsNullOrEmpty(parameters.EtcdPassword))
      throw new ApplicationException("пароль etcd обязателен");
  ```
- `src/DataCluster.StartupPanel.Api/wwwroot/index.html`:
  - шапка: «пароль панели, TLS» → «пароль панели, пароль etcd, TLS»;
  - после блока `password` добавлен блок `<div><label for="etcd-password">Пароль etcd</label><input id="etcd-password" type="password" autocomplete="new-password" /></div>`;
  - в `loadParameters` после `$('password').value = p.password ?? '';` добавлено `$('etcd-password').value = p.etcdPassword ?? '';`;
  - в `saveParameters` payload после `password: $('password').value,` добавлено `etcdPassword: $('etcd-password').value,`.
- Других изменений нет: `StartupZipCodec.cs`, `SeedSpecBuilder.cs`, `StepIds.cs`, endpoints `Program.cs` не трогались.

## 3. Зелёная фаза

Сборка (отдельная команда): `dotnet build src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release` с env-префиксом из §6 плана, лог `/tmp/datacluster-stage8-task1-green-build.log` — «Сборка успешно завершена», «Предупреждений: 0», «Ошибок: 0», `EXIT=0`.

Тесты (отдельная команда, только `--no-build`): `dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build` с env-префиксом из §6 плана, лог `/tmp/datacluster-stage8-task1-green-test.log`:
- `Passed!  - Failed:     0, Passed:   122, Skipped:     0, Total:   122, Duration: 10 s - DataCluster.StartupPanel.UnitTests.dll (net11.0)`, `EXIT=0`.
- Счётчик 122 = база 111 + 11 новых (`EtcdPasswordTests` 2, `StartupZipCodecTests` +3, `PanelReadyTests` +3, `StartupPanelApiTests` 3) — совпадает с планом §3.4.

Покрытые сценарии (по плану):
- пустой `EtcdPassword` допускается `Validate()` и `PUT /api/startup` (200), но новый контур падает на `tls-settings` с точным `detail` «пароль etcd обязателен», `Run=Failed`, `store.Tls == null`, контейнеры не созданы (`docker.Created` пуст);
- пустой `Password` при непустом `EtcdPassword` по-прежнему даёт «пароль обязателен» (существующий `TlsSettings_EmptyPassword_FailsWithDetailPasswordRequired` зелёный);
- `already-running` с пустыми обоими паролями — `Completed`, без валидации (`AlreadyRunning_EmptyEtcdPassword_IsNotValidated`);
- `etcdPassword` не в `detail` шага (`TlsSettings_DetailDoesNotContainEtcdPassword`), не в env seed (`SeedEnvTests` — добавлены проверки отсутствия `etcd-secret` и ключей с `ETCD_PASSWORD`), не влияет на `PasswordHasher` (`EtcdPassword_DoesNotChangeAdminPanelPasswordHash`);
- ZIP: `settings.json` содержит `"etcdPassword":"etcd-secret"`, roundtrip сохраняет, старый архив без поля импортируется с пустым значением; `StartupZipCodec.cs` не менялся;
- API: `PUT/GET /api/startup` возвращает `etcdPassword`, пустой допустим, `/api/export` содержит `etcdPassword` в `settings.json`.

## 4. Гигиена диффа

Логи: `/tmp/datacluster-stage8-task1-hygiene.log`, полный дифф — `/tmp/datacluster-stage8-task1-diff.log`.
- `git diff --check` — без вывода, `EXIT=0`.
- `git diff --stat` (tracked): 11 файлов, `104 insertions(+), 2 deletions(-)`; плюс 2 новых untracked тестовых файла (`EtcdPasswordTests.cs`, `StartupPanelApiTests.cs`) — всего 13 путей задачи 1, ровно список плана.
- `git status --short`: изменены 11 tracked-файлов (`src/DataCluster.StartupPanel.Api/Program.cs`, `src/DataCluster.StartupPanel.Api/wwwroot/index.html`, `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`, `src/DataCluster.StartupPanel.Core/StartupParameters.cs`, `src/tests/DataCluster.StartupPanel.UnitTests/AdminPanelRepairTests.cs`, `.../DataCluster.StartupPanel.UnitTests.csproj`, `.../PanelReadyTests.cs`, `.../SeedEnvTests.cs`, `.../StartupOrchestratorTests.cs`, `.../StartupParametersDefaultsTests.cs`, `.../StartupZipCodecTests.cs`), добавлены `.../EtcdPasswordTests.cs`, `.../StartupPanelApiTests.cs`; артефакт-отчёт `docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-1-report.md`; чужой `src/.idea/` не трогался.
- grep: `EtcdPassword` в `StartupPanel.Core`/`StartupPanel.Api` — только свойство (`StartupParameters.cs:27`) и проверка (`StartupOrchestrator.cs:269`), без логирования значения; `etcd-password`/`etcdPassword` в `index.html` — label/id (строки 107–108), load (268), save (278); `public partial class Program` — `Program.cs:153`; `ETCDNODE_BOOTSTRAP_CA_PEM|ETCDNODE_ETCD_PASSWORD` в `StartupPanel.Core`/`StartupPanel.Api` — пусто (`EXIT=1`); добавленных строк `TODO`/`FIXME` в `src` нет.
- Вне списка плана ничего не менялось: `StartupZipCodec.cs`, `SeedSpecBuilder.cs`, `PasswordHasher.cs`, `StartupDefaults.cs`, `StepIds.cs`, `deploy/**`, `docker/**`, `frontend/**`, `arch/**` не трогались. Коммит не делался.

## 5. Итог и непроверенное

**Статус: задача 1 выполнена.**
- `StartupParameters.EtcdPassword` (`string.Empty` по умолчанию) добавлен; `Validate()` пустой допускает.
- `StartupOrchestrator.TlsSettingsAsync`: проверка `Password` («пароль обязателен»), затем `EtcdPassword` («пароль etcd обязателен»), затем существующая генерация/импорт TLS; при `already-running` шаг не исполняется.
- `index.html`: поле `etcd-password` типа `password` с подписью «Пароль etcd», `autocomplete="new-password"`; загрузка `p.etcdPassword ?? ''`; сохранение `etcdPassword`; шапка обновлена.
- `Program.cs`: добавлен `public partial class Program;` (endpoints не менялись).
- ZIP export/import и API `/api/startup` + `/api/export` покрыты тестами; `etcdPassword` в `settings.json` открытым текстом, старый архив без поля — пустое значение.
- Тесты: сборка 0 ошибок / 0 предупреждений (`EXIT=0`); `DataCluster.StartupPanel.UnitTests` — **122 passed / 0 failed / 0 skipped**, `EXIT=0`.
- Отклонения от буквы плана (зафиксированы выше): (1) в `StartupPanelApiTests.cs` для устранения ошибок анализатора `xUnit1051` (xunit v3, `TreatWarningsAsErrors=true`) в HTTP-вызовы добавлен `TestContext.Current.CancellationToken`; (2) сообщение промежуточного падения — на первой проверке состояния шага (`Ok` вместо `Failed`), а не на `Run == Completed`; (3) отдельного `CS0122` по `Program` в красном логе не было — красная сборка упала на `CS0117`/`CS1061` (`EtcdPassword`) и `xUnit1051`.

**Непроверенное (вне объёма задачи 1):**
- полная Release-сборка решения `src/DataCluster.slnx`, остальные юнит-серии, `DataCluster.E2ePrepare`, интеграционная серия EtcdNode, сокращённый приёмочный прогон панели (compose/HTTP/export/stop/зачистка) — гейты задачи 3 плана, не запускались;
- UI в браузере (ввод/сохранение/загрузка поля) не проверялось браузерным драйвером — проверены статический HTML (grep) и HTTP-контракт через `WebApplicationFactory`; визуальный ввод без эха — по атрибуту `type="password"`;
- импорт полного ZIP с `tls/*` через `POST /api/import` на API-уровне не тестировался (покрыт unit-roundtrip `Roundtrip_KeepsEtcdPassword`); отказ импорта архива без `tls/` — существующий тест `Import_WithoutTlsDirectory_IsValidationError`;
- временный CA/бутстрап-материал и передача пароля в seed (`POST /api/etcd/password`, env) — задачи 2 и этап 9, не входят в задачу 1.
