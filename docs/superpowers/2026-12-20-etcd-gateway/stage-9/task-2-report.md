# Задача 2 — StartupPanel: внутренний клиент CN etcdnode, env seed с временным CA, публикация seed только на loopback — отчёт исполнителя

- Ветка: feat-etcd-gateway (worktree `.worktrees/feat-etcd-gateway`)
- Дата: 2026-12-24
- Статус: выполнено (задача 2; ожидает ревью, коммит делает лид)

## Чек-лист

- [x] Прочитаны обязательные файлы правил и план этапа 9
- [x] Проверено исходное состояние worktree и базовые счётчики
- [x] Красная фаза TDD зафиксирована (что падает и почему)
- [x] Реализация выполнена строго по плану
- [x] Зелёная фаза зафиксирована
- [x] Итоговые счётчики и EXIT зафиксированы

## 1. Исходное состояние

- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`, ветка `feat-etcd-gateway`.
- HEAD на старте: `e1ed635` (задача 0 — код-ревью), предыдущие: `bd75509` (задача 1 — Shared.Docker), `b67abe5` (задача 0 — канон).
- `git status --short` до правок: `M docs/superpowers/2026-12-20-etcd-gateway/stage-9/review.md` (чужой файл ревьюера — не трогался), `?? src/.idea/` (чужой untracked — не трогался), создан `?? docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-2-report.md` (этот отчёт).
- `git diff --cached` пуст. Лог: `/tmp/datacluster-stage9-checks/task2-initial.log`.
- Ожидаемая база по плану §3.4: `StartupPanel.UnitTests` — 131 passed / 0 failed / 0 skipped; `Shared.Docker.UnitTests` — 85 passed / 0 failed / 0 skipped (после задачи 1); задача 2 добавляет +4 `TlsGeneratorTests`, +2 `SeedEnvTests` (итого 137). Базовые счётчики до правок отдельным прогоном не перепроверялись (зафиксированы по плану и коммитам задач 0–1); красная фаза подтверждает, что новые тесты не проходят до реализации.
- Во время работы HEAD сдвинут лидом/ревьюером на `c9ec4b8` («задача 1: код-ревью — принимается»); изменённый ранее `review.md` закоммичен не нами, наши файлы задачи 2 и этот отчёт не тронуты.

## 2. Красная фаза

Сначала изменены только тесты (по плану, шаг 1): `TlsGeneratorTests.cs` (+4 теста `WithInternalClient_*`, `using System.IO.Compression`), `SeedEnvTests.cs` (10 полей `TlsPackage`, `Bootstrap`, все `BuildEnv` на 3 аргумента, тест спеки переименован и проверяет ровно `[PortMap(8080, 0, "127.0.0.1")]`, +2 теста), `SeedSpecBuilderTests.cs`, `EtcdPasswordTests.cs`, `PanelReadyTests.cs` (проверка `InternalClient*`/`Bootstrap` и ожидаемый env с 3 аргументами). Продакшн-код на момент красной фазы не менялся.

Команда (фон, полный вывод в файл):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release > /tmp/datacluster-stage9-checks/task2-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/task2-red-build.log
```
Фактический результат: **EXIT=1**, «Ошибок: 29», «Предупреждений: 0», лог `/tmp/datacluster-stage9-checks/task2-red-build.log`.
Причины падения (отсутствует реализация нового контракта):
- `CS1729` — `TlsPackage` не содержит конструктор с 10 аргументами (`SeedEnvTests.cs:5`, `SeedSpecBuilderTests.cs:5`, `EtcdPasswordTests.cs:17`);
- `CS0117`/`CS1061` — нет `TlsGenerator.WithInternalClient` (`TlsGeneratorTests.cs:210,234,246,247,267`) и полей `TlsPackage.InternalClientCertPem/InternalClientKeyPem` (`SeedEnvTests.cs:125,126`, `PanelReadyTests.cs:128,129`);
- `CS1501`/`CS1503` — нет трёхаргументного `SeedSpecBuilder.BuildEnv(parameters, tls, bootstrap)` и 3-аргументного `BuildSpec(..., bootstrap)` (`SeedEnvTests.cs:16,27,38,...`, `EtcdPasswordTests.cs:24,25`, `SeedSpecBuilderTests.cs:16,20`, `PanelReadyTests.cs:132`).
Промежуточная заглушка без логики не создавалась: красная фаза — отсутствие новых типов/методов/сигнатур до реализации; ожидаемые поведенческие падения покрыты зелёной фазой и зелёным прогоном.

## 3. Реализация

Изменены только файлы из списка задачи 2 (плюс этот отчёт):
- `src/DataCluster.StartupPanel.Core/Tls/TlsPackage.cs` — добавлены опциональные позиционные поля `InternalClientCertPem = null`, `InternalClientKeyPem = null` в конец записи; комментарий о runtime-only/непопадании в ZIP.
- `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs` — `public const string InternalClientCn = "etcdnode"`; `WithInternalClient(TlsPackage tls)`: требует `CaKeyPem` (иначе `ApplicationException("TLS runtime package incomplete: CA key is missing")`), выпускает CN `etcdnode`, EKU `clientAuth` (1.3.6.1.5.5.7.3.2), RSA 2048, SHA-256/PKCS#1, BasicConstraints(false,false,0,true), KeyUsage DigitalSignature|KeyEncipherment critical, без SAN, срок `-1 день .. +Days (3650)`, подпись CA контура из `CaPem`/`CaKeyPem`, `notBefore/notAfter` от `UtcNow`; возвращает `tls with { InternalClientCertPem, InternalClientKeyPem }`, остальные поля сохраняются; каждый вызов генерирует новый ключ/серийный.
- `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` — константы `ApiContainerPort = 8080`, `BootstrapHostIp = "127.0.0.1"`; `BuildEnv(parameters, tls, bootstrap)` с проверкой `InternalClientCertPem`/`InternalClientKeyPem` (`ApplicationException` с именем поля) и `ArgumentNullException.ThrowIfNull(bootstrap)`; добавлены `ETCDNODE_BOOTSTRAP_CA_PEM = bootstrap.BootstrapCaCertPem`, `ETCDNODE_API_TLS_CLIENT_CERT = internalClientCert`, `ETCDNODE_API_TLS_CLIENT_KEY = internalClientKey`; серверный TLS (`CERT/KEY/CLIENT_CA`), `CLIENT_CA_KEY`, adminpanel hash/cert/key, `ETCDNODE_NODES`, дефолты сохранены; секреты (`EtcdPassword`, `BootstrapCaKeyPem`, `BootstrapClientCert/KeyPem`, ключи с `ETCD_PASSWORD`) не передаются; обе перегрузки `BuildSpec` задают `Ports: [new PortMap(ApiContainerPort, HostPort: 0, HostIp: BootstrapHostIp)]`, `RestartPolicy: "no"` и прочие поля без изменений; удобная перегрузка `BuildSpec(parameters, tls, bootstrap)` делегирует в `BuildSpec(parameters, tls, BuildEnv(...))`; XML-комментарии обновлены.
- `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — только `TlsSettingsAsync`: `WithPanelCertificate` → `WithInternalClient` → `GenerateBootstrap` в локальную `bootstrap` → `SetTls(runtimeTls)`, `SetBootstrap(bootstrap)`, `BuildEnv(parameters, runtimeTls, bootstrap)`. `RunAsync`, `SeedCreateAsync`, шаги, `StepIds` не менялись (13-й шаг/клиент/очистка — задача 3).
- Тесты: `TlsGeneratorTests.cs` (+4), `SeedEnvTests.cs` (фикстуры/вызовы, +2, переименован и обновлён тест публикации), `SeedSpecBuilderTests.cs` (фикстуры/вызовы, проверка портов обеих перегрузок), `EtcdPasswordTests.cs` (фикстуры/вызовы), `PanelReadyTests.cs` (ожидание env и проверка runtime-полей/бутстрапа).
- ZIP-кодек не менялся: `StartupZipCodec` пишет/читает только прежние 6 `tls/*` и не трогает новые поля (подтверждено тестом `WithInternalClient_IsFreshEachCall_PreservesPackage_AndIsAbsentFromZip`).

## 4. Зелёная фаза

Команды по §6 плана (фон, полный вывод в файлы, env-префикс при самой команде):
1. Сборка Release:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage9-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-build-release.log
```
Факт: «Сборка успешно завершена.», «Предупреждений: 0», «Ошибок: 0», **EXIT=0** (лог `/tmp/datacluster-stage9-checks/gate-build-release.log`, строки 26–31).
2. StartupPanel unit (после сборки, `--no-build`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log
```
Факт: `Passed!  - Failed:     0, Passed:   137, Skipped:     0, Total:   137, Duration: 22 s - DataCluster.StartupPanel.UnitTests.dll (net11.0)`, **EXIT=0**.
3. Shared.Docker unit (регрессия, `--no-build`):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
```
Факт: `Passed!  - Failed:     0, Passed:    85, Skipped:     0, Total:    85, Duration: 2 s - DataCluster.Shared.Docker.UnitTests.dll (net11.0)`, **EXIT=0**.
4. Границы/чистота диффа: `git status --short` — изменены ровно 9 файлов из задачи 2 (`Tls/TlsPackage.cs`, `Tls/TlsGenerator.cs`, `Docker/SeedSpecBuilder.cs`, `Docker/StartupOrchestrator.cs`, `TlsGeneratorTests.cs`, `SeedEnvTests.cs`, `SeedSpecBuilderTests.cs`, `EtcdPasswordTests.cs`, `PanelReadyTests.cs`), плюс untracked `task-2-report.md`; чужой `src/.idea/` не тронут. `git diff --check` — без вывода, `DIFF_CHECK_EXIT=0`. Лог: `/tmp/datacluster-stage9-checks/task2-verify.log`. Прочие файлы/канон/планы/`review.md` не менялись.
5. Проверки grep (плана §6 в части задачи 2): `InternalClientCn`/`WithInternalClient`/`InternalClientCertPem` — определены в `TlsGenerator.cs`, поля в `TlsPackage.cs`, вызов в `StartupOrchestrator.cs:282`; `ETCDNODE_BOOTSTRAP_CA_PEM`, `ETCDNODE_API_TLS_CLIENT_CERT`, `ETCDNODE_API_TLS_CLIENT_KEY` — в `SeedSpecBuilder.cs:116-118`; `Ports: [new PortMap(ApiContainerPort, HostPort: 0, HostIp: BootstrapHostIp)]` в `SeedSpecBuilder.cs:144`, `Ports: []` в `SeedSpecBuilder.cs` отсутствует; 4 теста `WithInternalClient_*`, 2 новых env-теста и переименованный тест публикации присутствуют. Секретные поля (`BootstrapCaKeyPem`, `BootstrapClient*`, `EtcdPassword`) в `SeedSpecBuilder.cs` не упоминаются.

## 5. Замечания и непроверенное

- Отклонений от плана задачи 2 нет; противоречий плана факту не обнаружено. Изменённые файлы строго из списка задачи 2; 13-й шаг, клиент, очистка в `finally`, `compose` и прочие задачи не затрагивались.
- Не проверено (вне задачи 2 / по плану — задача 4): живой Docker/фактическое выделение эфемерного порта, живой mTLS-вызов `POST /api/etcd/password`, интеграционные/E2E/compose/приёмочный прогон, `DataCluster.E2ePrepare`; тяжёлые прогоны не запускались.
- Базовые счётчики до правок (131/85) взяты из плана §3.4 и коммитов задач 0–1; после правок фактически подтверждены 137/0/0 (StartupPanel) и 85/0/0 (Shared.Docker), Release-сборка 0 ошибок/0 предупреждений.
- Промежуточная заглушка для красной фазы не создавалась: красная фаза — 29 ошибок компиляции из-за отсутствующих типов/методов/сигнатур (подробно в §2).

## Правка по ревью N1

N1 [Низкая]: устаревший заголовочный комментарий `SeedEnvTests.cs:1-2` утверждал «без host-портов», что противоречило спеке seed с единственной loopback-публикацией `PortMap(8080, 0, "127.0.0.1")` и тесту в том же файле.

Что сделано: в `src/tests/DataCluster.StartupPanel.UnitTests/SeedEnvTests.cs` изменена ровно одна строка комментария (строка 2): фрагмент «без host-портов» заменён на «единственная host-публикация — API seed 8080 только на `127.0.0.1` с эфемерным портом»; остальной текст строки (сеть из формы, docker.sock bind, ссылка на шаг 6) сохранён. Код тестов, продакшн-код и прочие файлы не менялись; коммит не делался.

Проверка: затронутая юнит-серия `StartupPanel.UnitTests` перезапущена фоном, полный вывод в файл; собрана/запущена на существующем Release-бинаре worktree (в нём параллельно присутствуют изменения задачи 3, поэтому фактический счётчик — 154, не 137).
Команда:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/task2-n1-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/task2-n1-unit-DataCluster.StartupPanel.UnitTests.log
```
Фактический вывод: `Passed!  - Failed:     0, Passed:   154, Skipped:     0, Total:   154, Duration: 37 s - DataCluster.StartupPanel.UnitTests.dll (net11.0)`, **EXIT=0** (лог `/tmp/datacluster-stage9-checks/task2-n1-unit-DataCluster.StartupPanel.UnitTests.log`).
`git diff --check` — без ошибок, `DIFF_CHECK_EXIT=0`; `git diff` по `SeedEnvTests.cs` содержит ровно одну заменённую строку комментария (лог `/tmp/datacluster-stage9-checks/task2-n1-verify.log`). Тестовый код и поведение не менялись — правка комментария покрыта повторным прогоном затронутого тестового проекта; существующие тесты env/`Spec_HasOnlyLoopbackBootstrapPublication_...` остаются зелёными.
