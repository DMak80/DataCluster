# Этап 8 — задача 2: отчёт исполнителя

- Ветка: `feat-etcd-gateway`, worktree: `.worktrees/feat-etcd-gateway`.
- Задание: выполнить только «Задачу 2» из `stage-8/plan.md` (временный CA и
  бутстрап-клиентский серт панели: `TlsGenerator.GenerateBootstrap()`,
  `BootstrapTlsPackage`, хранение/очистка в памяти прогона, тесты).
- Вход: HEAD ветки `919272f` (задачи 0–1 этапа 8 приняты), чужой untracked
  `src/.idea/` не трогается. Коммит не делается — его делает лид.
- Логи: `/tmp/datacluster-stage8-task2-*.log`.

## План работы (чек-лист)

- [x] Шаг 1: красная фаза — тесты генератора (`TlsGeneratorTests.cs` +4 теста и
      помощник `Validates`) и `BootstrapTlsTests.cs` (5 тестов); запуск сборки
      тестового проекта и прогон StartupPanel.UnitTests; фиксация сообщений
      падения.
- [x] Шаг 2: зелёная фаза — `BootstrapTlsPackage.cs`, константы и
      `GenerateBootstrap()` в `TlsGenerator.cs`, `Bootstrap`/`SetBootstrap`/
      `ClearBootstrap` в `StartupParametersStore.cs`, `_store.ClearBootstrap()`
      в `StartupOrchestrator.RunAsync` и
      `_store.SetBootstrap(TlsGenerator.GenerateBootstrap())` в
      `TlsSettingsAsync`.
- [x] Шаг 3: зелёная проверка — прогон `DataCluster.StartupPanel.UnitTests`
      (ожидание **131 passed / 0 failed / 0 skipped**).
- [x] Проверки задачи: `git diff --check`, границы изменённых файлов, grep
      ключевых имён, `TreatWarningsAsErrors` (Release-сборка без ошибок).

## 1. Исходное состояние

- `git status --short --branch` (`/tmp/datacluster-stage8-task2-git-status.log`): ветка `feat-etcd-gateway`, только чужой untracked `src/.idea/`. HEAD — `919272f` (задача 1 принята ревью; `git log --oneline -8`, `/tmp/datacluster-stage8-task2-git-log.log`: `919272f`, `10523d0`, `b72a85f`, `51c9ad7`, `e158364`, ...).
- Окружение (`/tmp/datacluster-stage8-task2-setup.log`): `dotnet 11.0.100` (`/usr/local/share/dotnet/dotnet`), docker-сокет `unix:///Users/demakaev/.docker/run/docker.sock` существует. Каталог `/tmp/datacluster-stage8-task2-checks/{nuget-http-cache,nuget-plugins-cache,nuget-scratch,docker-config}` создан, `docker-config/cli-plugins` — симлинк на `~/.docker/cli-plugins`. Обход через `/tmp` не требовался (кэши и конфиг — свои, штатный путь).
- Прочитаны: `stage-8/plan.md` (задача 2, §3.2, §3.4, §6, §7), `TlsGenerator.cs` (132 строки), `TlsPackage.cs`, `StartupParametersStore.cs`, `StartupOrchestrator.cs` (после задачи 1: проверка `Password` на строке 267, `EtcdPassword` на 269), `TlsGeneratorTests.cs`, `DataCluster.StartupPanel.UnitTests.csproj` (ссылка на Api и пакет `Microsoft.AspNetCore.Mvc.Testing` уже добавлены задачей 1), `stage-8/task-1-report.md`.

## 2. Красная фаза (шаг 1)

### 2.1. Тесты по плану (до реализации)

- `src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs`: добавлены 4 теста перед `ReadCert` и приватный помощник `Validates(X509Certificate2 ca, X509Certificate2 leaf)` — `GenerateBootstrap_Ca_IsCanonicalAndOneDay`, `GenerateBootstrap_ClientCert_IsCanonicalAndOneDay`, `GenerateBootstrap_ClientCert_ValidatesAgainstBootstrapCa_NotInstallCa`, `GenerateBootstrap_IsFreshEveryCall` (код по плану, без изменений).
- Создан `src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs`: 5 тестов по плану — `TlsSettings_GeneratesBootstrapCaAndClientCert_InRunMemory`, `EachStart_GeneratesFreshBootstrapTls`, `TlsSettings_EmptyEtcdPassword_DoesNotGenerateBootstrap`, `NewRun_ClearsPreviousBootstrap_AndAlreadyRunningDoesNotGenerate`, `TlsSettings_ImportMode_StillGeneratesFreshBootstrap` (код по плану, без изменений).

### 2.2. Красная сборка

Команда (env-префикс при самой команде):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-task2-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-task2-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-task2-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-task2-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release > /tmp/datacluster-stage8-task2-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-task2-red-build.log
```

Результат (`/tmp/datacluster-stage8-task2-red-build.log`): сборка **красная**, `EXIT=1`, «Предупреждений: 0», «Ошибок: 23» — как и ожидалось планом:
- `CS1061` «"StartupParametersStore" не содержит определения "Bootstrap"» — `BootstrapTlsTests.cs` (строки 34–38, 53, 59–61, 77, 98, 115–119);
- `CS1061` «"StartupParametersStore" не содержит определения "SetBootstrap"» — `BootstrapTlsTests.cs:85`;
- `CS0117` «"TlsGenerator" не содержит определение для "GenerateBootstrap"» — `BootstrapTlsTests.cs:85`, `TlsGeneratorTests.cs` (строки 146, 165, 185, 197, 198).
- Отдельного `CS0246` по `BootstrapTlsPackage` в логе нет: тесты используют `var`/свойства, поэтому компилятор не называет отсутствующий тип; фактический список ошибок зафиксирован выше.
- Тесты запускались без реализации, поэтому поведенческого прогона красной фазы (когда тесты уже компилируются и падают по значению) нет: сборка красная на отсутствующих членах, как и предписывает план.

## 3. Зелёная фаза (шаг 2)

Внесено (минимальная реализация строго по плану):
1. Создан `src/DataCluster.StartupPanel.Core/Tls/BootstrapTlsPackage.cs` — `public sealed record BootstrapTlsPackage(string BootstrapCaCertPem, string BootstrapCaKeyPem, string BootstrapClientCertPem, string BootstrapClientKeyPem);` с XML-комментарием по плану.
2. `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs`: добавлены константы `BootstrapCaCn = "datacluster-bootstrap-ca"`, `BootstrapDays = 1` и метод `GenerateBootstrap()` перед `WithPanelCertificate` (CA: CN `datacluster-bootstrap-ca`, RSA 4096, SHA-256/PKCS#1, самоподписанный, BasicConstraints CA=true critical, KeyUsage KeyCertSign|CrlSign critical, `notBefore = UtcNow - 5 мин`, `notAfter = notBefore + 1 день`; клиентский серт: CN `seed`, RSA 2048, SHA-256/PKCS#1, BasicConstraints CA=false critical, KeyUsage DigitalSignature|KeyEncipherment critical, EKU clientAuth (`1.3.6.1.5.5.7.3.2`) non-critical, без SAN, подписан временным CA, `GenerateSerial()`; PEM-экспорт: `ExportCertificatePem`/`ExportPkcs8PrivateKeyPem`).
3. `src/DataCluster.StartupPanel.Core/StartupParametersStore.cs`: поле `_bootstrap` рядом с `_tls`; после `SetTls` добавлены свойство `Bootstrap` (`BootstrapTlsPackage?`, под `_gate`), `SetBootstrap(BootstrapTlsPackage)` (с `ArgumentNullException.ThrowIfNull`, под `_gate`) и `ClearBootstrap()` (под `_gate`).
4. `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`:
   - `RunAsync`: после `_seedEnv = null;` добавлено `_store.ClearBootstrap();` (очистка в начале каждого прогона);
   - `TlsSettingsAsync`: после `_store.SetTls(runtimeTls);` (строка 281) добавлено `_store.SetBootstrap(TlsGenerator.GenerateBootstrap());` до `_seedEnv = SeedSpecBuilder.BuildEnv(...)`; env seed не менялся.
5. Не трогались: `SeedSpecBuilder.cs`, `StepIds.cs`, `StartupRunState.cs`, `Program.cs`, `StartupZipCodec.cs`, `arch/**`, `deploy/**`, `docker/**`, `frontend/**`.

### 3.1. Сборка зелёной фазы

Команда (отдельно от тестов, env-префикс при самой команде):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-task2-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-task2-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-task2-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-task2-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release > /tmp/datacluster-stage8-task2-green-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-task2-green-build.log
```

Результат (`/tmp/datacluster-stage8-task2-green-build.log`): «Сборка успешно завершена», «Предупреждений: 0», «Ошибок: 0», `EXIT=0`; собраны `DataCluster.StartupPanel.Core`, `DataCluster.StartupPanel.Api`, `DataCluster.StartupPanel.UnitTests` (Release).

## 4. Зелёная проверка (шаг 3)

Команда (отдельная команда, только `--no-build`, env-префикс при самой команде):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage8-task2-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage8-task2-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage8-task2-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage8-task2-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage8-task2-green-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage8-task2-green-test.log
```

Результат (`/tmp/datacluster-stage8-task2-green-test.log`):
`Passed!  - Failed:     0, Passed:   131, Skipped:     0, Total:   131, Duration: 15 s - DataCluster.StartupPanel.UnitTests.dll (net11.0)`, `EXIT=0`.

Счётчик 131 = 122 после задачи 1 + 9 новых (`TlsGeneratorTests` +4, `BootstrapTlsTests` 5) — совпадает с планом §3.4. Все существующие тесты `TlsGeneratorTests`, `HappyPath_GeneratesTlsIntoStore`, `TlsSettings_FillsRuntimePackageAndSeedEnv` остались зелёными; скипов нет (`Skipped: 0`).

Покрытые сценарии (по плану):
- временный CA: CN `datacluster-bootstrap-ca`, CA=true, KeyUsage `KeyCertSign`, RSA 4096 (по приватному ключу PEM), срок ровно 1 день (`NotAfter - NotBefore`), самоподписанный;
- бутстрап-клиентский серт: CN `seed`, EKU `clientAuth` (`1.3.6.1.5.5.7.3.2`), SAN отсутствует, CA=false, RSA 2048, срок ровно 1 день;
- цепочка: клиентский серт валидируется временным CA и не валидируется install CA `TlsGenerator.Generate().CaPem`;
- свежесть: два вызова `GenerateBootstrap()` дают разные серийные номера CA и клиента;
- оркестратор: при пустом `EtcdPassword` шаг `tls-settings` падает до генерации (`store.Tls == null`, `store.Bootstrap == null`, контейнеры не созданы); новый прогон очищает предыдущий бутстрап, `already-running` новый не генерирует; при `TlsMode.Import` бутстрап генерируется заново, импортированный install-пакет сохраняется; ZIP export не содержит записей с `bootstrap` (только `settings.json` + `tls/*`).

## 5. Проверки и границы диффа

Логи гигиены: `/tmp/datacluster-stage8-task2-hygiene.log`, `/tmp/datacluster-stage8-task2-grep-bootstraptests.log`, полный дифф и содержимое новых файлов — `/tmp/datacluster-stage8-task2-diff.log`.

- `git diff --check` — без вывода, `EXIT=0`.
- `git status --short`: изменены 4 tracked-файла задачи 2 (`src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`, `src/DataCluster.StartupPanel.Core/StartupParametersStore.cs`, `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs`, `src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs`); новые untracked — `src/DataCluster.StartupPanel.Core/Tls/BootstrapTlsPackage.cs`, `src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs` и отчёт `docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-2-report.md`; чужой `src/.idea/` не трогался.
- `git diff --stat HEAD` по `src`: 4 файла, `155 insertions(+)` (новые untracked-файлы в stat не входят: `BootstrapTlsPackage.cs` — запись из 4 полей, `BootstrapTlsTests.cs` — 5 тестов). Ровно 6 путей кода/тестов из списка задачи 2 плана.
- grep: `TlsGenerator.cs` — `BootstrapCaCn` (19), `BootstrapDays` (20), `GenerateBootstrap()` (95); `StartupParametersStore.cs` — `_bootstrap` (13), `Bootstrap` (61), `SetBootstrap` (73), `ClearBootstrap` (83); `StartupOrchestrator.cs` — `_store.ClearBootstrap()` (63), `_store.SetBootstrap(TlsGenerator.GenerateBootstrap())` (283); `TlsGeneratorTests.cs` — 4 теста `GenerateBootstrap_*` (144, 163, 183, 195); `BootstrapTlsTests.cs` — 5 тестов (26, 47, 65, 82, 103), полный grep — `/tmp/datacluster-stage8-task2-grep-bootstraptests.log`.
- Секреты: имена полей `Bootstrap*` встречаются только в записи `BootstrapTlsPackage.cs` и в генераторе `TlsGenerator.cs` (экспорт PEM), без `Console`/`ILogger`/логирования и без изменений `detail` шага; `ETCDNODE_BOOTSTRAP_CA_PEM`/`ETCDNODE_ETCD_PASSWORD` в `StartupPanel.Core`/`StartupPanel.Api` отсутствуют (`grep` exit 1); добавленных строк `TODO`/`FIXME` в `src` нет (`grep` exit 1).
- Вне списка задачи 2 ничего не менялось: `SeedSpecBuilder.cs`, `StepIds.cs`, `StartupRunState.cs`, `Program.cs`, `StartupZipCodec.cs`, `arch/**`, `deploy/**`, `docker/**`, `frontend/**` не трогались. Коммит не делался.

## 6. Итог и непроверенное

**Статус: задача 2 выполнена.**
- `TlsGenerator.GenerateBootstrap()` возвращает `BootstrapTlsPackage` с временным CA (`CN datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок 1 день) и подписанным им клиентским сертом панели (`CN seed`, RSA 2048, EKU `clientAuth`, срок 1 день, без SAN).
- `StartupParametersStore` хранит `Bootstrap` только в памяти, с `SetBootstrap`/`ClearBootstrap` под `_gate`; `StartupOrchestrator.RunAsync` очищает старый материал в начале каждого прогона, `TlsSettingsAsync` после проверки обоих паролей и `SetTls` заполняет свежий бутстрап-материал; при `already-running` и при пустых паролях материал не генерируется; в ZIP и env seed не попадает.
- Сборка тестового проекта Release: 0 ошибок / 0 предупреждений (`EXIT=0`); `DataCluster.StartupPanel.UnitTests` — **131 passed / 0 failed / 0 skipped**, `EXIT=0`.
- Отклонения от буквы плана: отсутствуют (код и тесты внесены по сниппетам плана без изменений). Фактическое отличие от ожидания плана только в диагностике красной фазы: компилятор выдал `CS0117`/`CS1061` (без `CS0246` по `BootstrapTlsPackage`) — см. §2.2.

**Непроверенное (вне объёма задачи 2):**
- полная Release-сборка решения `src/DataCluster.slnx`, остальные юнит-серии (Shared.Etcd, EtcdNode, Shared.Core, Shared.Docker, Shared.Metrics, AdminPanel), `DataCluster.E2ePrepare`, интеграционная серия EtcdNode и сокращённый приёмочный прогон стартовой панели — гейты задачи 3 плана, не выполнялись;
- живой mTLS-приём временного CA/серта CN `seed` контейнером seed, передача `ETCDNODE_BOOTSTRAP_CA_PEM` и `POST /api/etcd/password` — этап 9 (и живая проверка этапа 13); в задаче 2 проверена только криптографическая цепочка unit-тестами;
- поведенческий прогон красной фазы (когда тесты компилируются и падают по значению) отдельно не выполнялся: красная сборка падает на отсутствующих членах, как и предписано планом; заглушки для него не добавлялись;
- UI/API/ZIP-поведение `EtcdPassword` (задача 1) в рамках задачи 2 не перепроверялось отдельно — его покрывают существующие тесты серии (все 131 зелёные).
