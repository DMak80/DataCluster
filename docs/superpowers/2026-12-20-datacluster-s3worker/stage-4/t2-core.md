# Task 2 (этап 4, трек A) — ядро по-контейнерного выпуска, валидации и перечисления контейнеров

Статус: ГОТОВО (включая правки по ревью `review-t2-t3.md`)

## Чек-лист шагов

- [x] Прочтение обязательных документов и фактического кода
- [x] Шаг 1: канон до кода (Task 1 Шаг 3 пройден)
- [x] Шаг 2: TDD красная фаза (сборка и тесты отдельными командами)
- [x] Шаг 3: минимальная реализация по интерфейсам и сниппетам плана
- [x] Шаг 4: зелёная фаза (сборка и тесты отдельными командами, 14 тестов)
- [x] Критерии готовности, `git diff --check`, что непроверено
- [x] Полные логи команд из `/tmp/datacluster-stage4-checks/`
- [x] Правки по ревью Tasks 2/3 (`review-t2-t3.md`): 3 пункта, 15 тестов, повторные сборка/тесты

## Результаты

### Прочтение обязательных документов

Прочитаны до начала правок: `/Users/demakaev/ZCodeProject/AGENTS.base.md`, `/Users/demakaev/ZCodeProject/TASKS.md`, `/Users/demakaev/ZCodeProject/REVIEW.md`, `/Users/demakaev/ZCodeProject/TESTS.md`, `AGENTS.md` worktree, `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§8, HEAD `e8f91bf`), `draft.md`, `stage-4/plan.md` (Task 2, строки 192–295; карта файлов §2.1; границы §2.3), канон `arch/etcdnode/**` (`00-etcd-contract.md`, `07-api.md`, `09-api-sections.md`, `11-workers.md`, `processes/k-worker-server-cert.md`, `processes/enums.md`, `processes/f-api-tls.md`), фактический код `src/DataCluster.EtcdNode.Core/Tls/*`, `Etcd/EtcdDomainKeys.cs`, `Etcd/EtcdLeaderEndpoint.cs`, `IDockerEngine.cs`, `IEtcdGateway.cs`, `Result.cs`, `TestPki.cs`, `FakeEtcdGateway.cs`, `CapturingLogger.cs`, `ApiTlsMaterialTests.cs`. `memory.md` не читался и не искался.

### Шаг 1 — канон до кода

Канон приведён к по-контейнерному контракту Task 1 (отчёт `t1-canon.md`, гейт `t1-canon-green.log`: ни одной `MISSING:`, `NO_404_409`, `NO_STALE_KEY`). Ключ `/workers/api_tls/servers/<type>/<instance>`, CN/SAN = DNS-имя одного контейнера, EKU `serverAuth`, автомат K по экземпляру (`NotExists` / `ModRevisionEqual`), выдача прочитанного из etcd серта зафиксированы в `arch/etcdnode/**` до кода.

### Шаг 2 — TDD красная фаза

Созданы оба тестовых файла до реализации: `WorkerContainerListerTests.cs` (3 теста) и `WorkerServerCertIssuerTests.cs` (11 тестов). Сборка и тесты запускались отдельными командами, env-префикс при самой команде, полные логи в `/tmp/datacluster-stage4-checks/`:

- Первая сборка (job `bash-1ac12db53edf4b55`, `t2-red-build.log`, `EXIT=1`): `error CS0535` (недостающий `DeleteVolumeAsync` в тестовом фейке docker) и `error CS0246` для новых типов `WorkerServerCertIssuer`, `WorkerContainerInfo`; тестовый фейк дополнен, повторная сборка (job `bash-95615f0843204743`, тот же лог, `EXIT=1`) дала ожидаемые 4 × `error CS0246` на отсутствующие `WorkerServerCertIssuer`/`WorkerContainerInfo`.
- Для запуска тестов добавлены минимальные заглушки без логики во всех 6 производственных файлах (контракт из плана) и зафиксирована успешная сборка заглушек: job `bash-c7cab6ab7dc04464`, `t2-red-stubs-build.log`, `EXIT=0`, `Предупреждений: 0, Ошибок: 0` (промежуточные итерации `bash-a50240ea33fa451d`, `bash-5fa63eec2da745a8` устранили `CS9113` и опечатку в delegation `CompactAsync`).
- Красный прогон тестов (`--no-build`, job `bash-695b5277e50d4661`, `t2-red-test.log`, `EXIT=1`): `Failed: 12, Passed: 2, Skipped: 0, Total: 14`. Ключевой тест `GenerateAsync_IssuesSeparateCertPerContainer_WithOwnDnsNameCnAndSan` упал на отсутствии ключей `/workers/api_tls/servers/s3worker/*` (заглушка `NotImplementedException`), `GenerateAsync_NoClientCaKey_FailsWithoutSecretInLog` — на отсутствии `WorkerServerCertMissingCaException`; два негативных теста (`ListByTypeAsync_DockerError_ReturnsFailed`, `IssueForWorkerAsync_UnknownInstance_FailsWithoutKey`) прошли тривиально на `Failed`-заглушке.

### Шаг 3 — минимальная реализация

Реализованы 6 производственных файлов по интерфейсам и сниппетам плана (строки 261–282), без P/Invoke, комментарии по-русски, идентификаторы на английском:

- `ApiTlsCertificateFactory.cs`: `IssueWorkerServer(ca, dnsName, now)` → `CreateRequest(dnsName, "1.3.6.1.5.5.7.3.1", [dnsName], [])` + `Issue(...)`; `IssueServer`/`IssueClient` не менялись.
- `ApiTlsValidator.cs`: `IsWorkerServer(cert, ca, dnsName, now)` — точное совпадение CN с `dnsName` + `IsServer(cert, ca, [dnsName], [], now)`; `IsServer`/`IsClient` не менялись.
- `ApiTlsJson.cs`: `ApiTlsWorkerServerMaterial`, `ParseWorkerServer`/`SerializeWorkerServer` (поля `cert_pem`, `key_pem`, `updated_unix`, `updated_by`; без CA-полей); существующие методы не менялись.
- `EtcdDomainKeys.cs`: `WorkerServerCertPrefix = "/workers/api_tls/servers/"`, `WorkerServerCertKey(type, instance)`.
- `WorkerContainerLister.cs`: `ListContainersAsync("", all: true, ct)` → фильтр по трём меткам (`Ordinal`) → `InspectContainerAsync` и fail-closed проверка `inspect.Networks?.Contains(network, Ordinal) == true`; `DnsName = Names.FirstOrDefault()?.TrimStart('/')`; сортировка по `Instance` (`Ordinal`), дедупликация; ошибка docker → `Result.Failed` без исключения наружу.
- `WorkerServerCertIssuer.cs`: два пути issuance/перевыпуска (`TxnCompare.NotExists` / `TxnCompare.ModRevisionEqual(key, (long)read.Value.ModRevision)`) на лидер-эндпоинте из `EtcdLeaderEndpoint.ResolveAsync`; после txn серт всегда читается из etcd и валидируется `ApiTlsValidator.IsWorkerServer`; `GetStateAsync` → `Batch.Generated = items.All(i => i.Generated)` (`true` при пустом `items`), `GenerateAsync` → `items.Any(i => i.Generated)`; `IssueForWorkerAsync` резолвит `instance` из перечня контейнеров, при неизвестном `instance` → `Failed` без записи; CA_MISSING → `WorkerServerCertMissingCaException` и лог «выпуск невозможен» без значений; `ca_pem` = публичный `client_ca_pem`, закрытый `client_ca_key_pem` не покидает EtcdNode и не сериализуется в ключ экземпляра; `WorkerServerCertLeaderLostException` не вводится.

### Шаг 4 — зелёная фаза

Сборка и тесты — двумя ОТДЕЛЬНЫМИ командами, тесты только с `--no-build`, env-префикс при самой команде:

- Первый зелёный прогон (job `bash-272ba69cdcb542bb`, `t2-green-build.log`, `EXIT=0`, `Предупреждений: 0, Ошибок: 0`; job `bash-41dba23ae86547de`, `t2-green-test.log`, `EXIT=1`): `Failed: 2, Passed: 12` — обе ошибки в тестовой установке (в `GenerateAsync_OneMissingOrInvalidCert_ReissuesOnlyThatContainer` перед проверкой отказа записи был возвращён валидный серт вместо невалидного; в `IssueForWorkerAsync_ConcurrentIssuerLostTxn_ReturnsValidatedCertFromEtcd` обработчик параллельного выпуска перезаписывал Store валидным сертом в негативной части). Производственный код не менялся; исправлены оба теста.
- Финальная сборка (`dotnet build src/DataCluster.slnx -c Release`, job `bash-ba4cfcb6a90d4e71`, `t2-green-build.log`, `EXIT=0`): `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`.
- Финальный целевой прогон (`dotnet test ... -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertIssuerTests|FullyQualifiedName~WorkerContainerListerTests"`, job `bash-141f056fe27f4da7`, `t2-green-test.log`, `EXIT=0`): **`Passed: 14, Failed: 0, Skipped: 0, Total: 14`** (11 issuer + 3 lister).
- Дополнительно весь проект `DataCluster.EtcdNode.UnitTests` без фильтра (`--no-build`, job `bash-cf8c1d15a7744f7b`, `t2-green-test-all.log`, `EXIT=0`): `Passed: 568, Failed: 0, Skipped: 0, Total: 568` — регрессий нет.

### Критерии готовности и непроверенное

- `grep -rn 'client_ca_key_pem' src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs` (job `bash-7bc4b2e8a37747cf`, `t2-criteria.log`): только документация/сообщения об отсутствии CA-ключа и комментарий о запрете сериализации; в `/workers/api_tls/servers/<type>/<instance>` пишутся лишь `cert_pem`, `key_pem`, `updated_unix`, `updated_by`.
- `grep -rn 'DllImport\|LibraryImport'` по новым/изменённым файлам: `NO_PINVOKE`; `WorkerServerCertLeaderLostException`: `NO_LEADER_LOST_EXCEPTION`; `git diff --check`: `EXIT_DIFFCHECK=0`.
- 8 файлов строго по карте Task 2: 4 modify + 2 create + 2 test; файлы других треков/этапов, `arch/**`, `spec.md`, `AGENTS.md`, `Directory.Packages.props`, `memory.md` не трогались (в `git status` видны правки трека B `AdminPanelKeysHandler.cs`/`AdminPanelKeysHandlerTests.cs`, выполненные параллельным субагентом, и канон Task 1).
- Ошибок/недостатков канона в ходе реализации не обнаружено; arch-first правка не потребовалась.
- **Не проверено:** живой docker-контур (`IDockerEngine` на реальном `docker.sock`, сети и метки реальных контейнеров) и живой etcd с auth/txn-compare (проверено на фейках `FakeEtcdGateway` и `ControllableEtcdGateway`); маршруты/обработчики `POST/GET /api/admin-panel/workers/{type}/server-cert`, `POST /api/s3worker/server-cert`, redaction и интеграционные серии — за пределами Task 2 (Tasks 3–6, T7); `DataCluster.E2ePrepare` и интеграционные тесты не запускались (требуется готовность всех треков этапа 4).

### Правки по ревью Tasks 2/3 (`review-t2-t3.md`)

План точечных правок (только файлы Task 2, Task 3 не трогать):
1. [Средняя] `ApiTlsJson.cs`: `ParseWorkerServer` — заменить `updated.GetInt64()` на `updated.TryGetInt64(out var updatedValue) ? updatedValue : 0`; добавить юнит-тест на нецелое `updated_unix` (`1.5`, `1e30`) в `WorkerServerCertIssuerTests.cs`.
2. [Низкая] `WorkerServerCertIssuerTests.cs`: в `IssueForWorkerAsync_ExistingInvalidKey_ReissuesWithModRevisionCompare` оставить ключ `INVALID` (чужой DNS), установить `TxnHandler`, записывающий валидный параллельный JSON и возвращающий `TxnResult(false)`, ассертить возврат параллельного серта без повторного `TxnAsync` для `ModRevisionEqual`.
3. [Низкая] `WorkerServerCertIssuerTests.cs`: удалить устаревший комментарий «У inst-b серт чужого DNS-имени → INVALID».

Результаты правок (до запуска прогонов):

1. [x] `ApiTlsJson.cs`: `updated.GetInt64()` → `updated.TryGetInt64(out var updatedValue) ? updatedValue : 0`; добавлен тест `GetStateAsync_NonIntegerUpdatedUnix_IsToleratedAndCertIsInvalid` (`1.5`, `1e30` → парсер не бросает `FormatException`, `UpdatedUnix == 0`, `GetStateAsync` помечает серты невалидными, `GenerateAsync` перевыпускает).
2. [x] `WorkerServerCertIssuerTests.cs`: в `IssueForWorkerAsync_ExistingInvalidKey_ReissuesWithModRevisionCompare` ключ остаётся `INVALID` (чужой DNS), `TxnHandler` записывает валидный параллельный JSON и возвращает `TxnResult(false)`, ассертируются возврат параллельных `CertPem`/`KeyPem`/`UpdatedUnix=8888` и ровно один `TxnAsync` с `TxnCompare.ModRevisionEqual(key, 17)`.
3. [x] `WorkerServerCertIssuerTests.cs`: удалён устаревший комментарий «У inst-b серт чужого DNS-имени → INVALID».

- Промежуточный прогон после правок (job `bash-4afbe39c2806474f`, `t2-review-test.log`) выявил две ошибки в ожиданиях новых/изменённых тестов (не в production-коде): (а) толерантный парсер возвращает `UpdatedUnix=0` для нецелого `updated_unix`, поэтому серт остаётся валидным и `GetStateAsync` даёт `Generated=true`, `GenerateAsync` идемпотентен; (б) в тесте проигрыша `ModRevisionEqual` нужно засеять ключ `INVALID` перед повторным вызовом и учитывать третий txn в негативной части. Ожидания тестов уточнены.
- Финальная сборка (`dotnet build src/DataCluster.slnx -c Release`, job `bash-dde9fa1312d245d8`, `t2-review-build.log`, `EXIT=0`): `Предупреждений: 0, Ошибок: 0`.
- Финальный целевой прогон (`dotnet test ... -c Release --no-build --filter "FullyQualifiedName~WorkerServerCertIssuerTests|FullyQualifiedName~WorkerContainerListerTests"`, job `bash-e59eac54393448db`, `t2-review-test.log`, `EXIT=0`): **`Passed: 15, Failed: 0, Skipped: 0, Total: 15`**.
- Весь проект без фильтра (`--no-build`, job `bash-c716a2824c6e4d49`, `t2-review-test-all.log`, `EXIT=0`): `Passed: 569, Failed: 0, Skipped: 0, Total: 569`; `git diff --check` (`t2-review-diffcheck.log`, `EXIT=0`, вывод пуст).
- Непроверенное остаётся прежним: живой docker/etcd, маршруты, redaction, DI и интеграционные серии Tasks 3–6/T7.

### Полные логи команд из `/tmp/datacluster-stage4-checks/`

#### `/tmp/datacluster-stage4-checks/t2-red-build.log` (job `bash-95615f0843204743`; первая итерация `bash-1ac12db53edf4b55`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs(348,25): error CS0246: Не удалось найти тип или имя пространства имен "WorkerServerCertIssuer" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs(349,23): error CS0246: Не удалось найти тип или имя пространства имен "WorkerContainerInfo" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs(346,20): error CS0246: Не удалось найти тип или имя пространства имен "WorkerServerCertIssuer" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs(27,43): error CS0246: Не удалось найти тип или имя пространства имен "WorkerContainerInfo" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]

Ошибка сборки.

/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs(348,25): error CS0246: Не удалось найти тип или имя пространства имен "WorkerServerCertIssuer" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs(349,23): error CS0246: Не удалось найти тип или имя пространства имен "WorkerContainerInfo" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs(346,20): error CS0246: Не удалось найти тип или имя пространства имен "WorkerServerCertIssuer" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs(27,43): error CS0246: Не удалось найти тип или имя пространства имен "WorkerContainerInfo" (возможно, отсутствует директива using или ссылка на сборку). [/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj]
    Предупреждений: 0
    Ошибок: 4

Прошло времени 00:00:00.56
```

#### `/tmp/datacluster-stage4-checks/t2-red-stubs-build.log` (job `bash-c7cab6ab7dc04464`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:01.08
```

#### `/tmp/datacluster-stage4-checks/t2-red-test.log` (job `bash-695b5277e50d4661`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.
[xUnit.net 00:00:00.65]     DataCluster.EtcdNode.UnitTests.Docker.WorkerContainerListerTests.ListByTypeAsync_SortsByInstanceAndDeduplicates [FAIL]
[xUnit.net 00:00:00.65]     DataCluster.EtcdNode.UnitTests.Docker.WorkerContainerListerTests.ListByTypeAsync_ReturnsOnlyAttributedContainersInConfiguredNetwork [FAIL]
[xUnit.net 00:00:00.79]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_MissingKey_SelfIssuesAtomicallyAndReturnsReadFromEtcd [FAIL]
[xUnit.net 00:00:00.79]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_NoClientCaKey_FailsWithoutSecretInLog [FAIL]
[xUnit.net 00:00:00.80]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_IssuesSeparateCertPerContainer_WithOwnDnsNameCnAndSan [FAIL]
[xUnit.net 00:00:00.80]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_ConcurrentIssuerLostTxn_ReturnsValidatedCertFromEtcd [FAIL]
[xUnit.net 00:00:00.80]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GetStateAsync_EmptyContainerList_ReturnsGeneratedTrue [FAIL]
  Failed DataCluster.EtcdNode.UnitTests.Docker.WorkerContainerListerTests.ListByTypeAsync_SortsByInstanceAndDeduplicates [48 ms]
  Error Message:
   Expected result.IsSuccess to be True, but found False.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.BooleanAssertions`1.BeTrue(String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.Docker.WorkerContainerListerTests.ListByTypeAsync_SortsByInstanceAndDeduplicates() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs:line 50
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Docker.WorkerContainerListerTests.ListByTypeAsync_ReturnsOnlyAttributedContainersInConfiguredNetwork [1 ms]
  Error Message:
   Expected result.IsSuccess to be True, but found False.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.BooleanAssertions`1.BeTrue(String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.Docker.WorkerContainerListerTests.ListByTypeAsync_ReturnsOnlyAttributedContainersInConfiguredNetwork() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs:line 32
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_MissingKey_SelfIssuesAtomicallyAndReturnsReadFromEtcd [195 ms]
  Error Message:
   Expected result.IsSuccess to be True, but found False.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.BooleanAssertions`1.BeTrue(String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_MissingKey_SelfIssuesAtomicallyAndReturnsReadFromEtcd() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 209
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_NoClientCaKey_FailsWithoutSecretInLog [1 ms]
  Error Message:
   Expected type to be DataCluster.EtcdNode.Core.Tls.WorkerServerCertMissingCaException, but found System.NotImplementedException.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message)
   at FluentAssertions.Types.TypeAssertions.Be(Type expected, String because, Object[] becauseArgs)
   at FluentAssertions.Primitives.ReferenceTypeAssertions`2.BeOfType(Type expectedType, String because, Object[] becauseArgs)
   at FluentAssertions.Primitives.ReferenceTypeAssertions`2.BeOfType[T](String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_NoClientCaKey_FailsWithoutSecretInLog() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 148
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_IssuesSeparateCertPerContainer_WithOwnDnsNameCnAndSan [2 ms]
  Error Message:
   Expected result.IsSuccess to be True, but found False.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.BooleanAssertions`1.BeTrue(String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_IssuesSeparateCertPerContainer_WithOwnDnsNameCnAndSan() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 42
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_ConcurrentIssuerLostTxn_ReturnsValidatedCertFromEtcd [< 1 ms]
  Error Message:
   System.NotImplementedException : The method or operation is not implemented.
  Stack Trace:
     at DataCluster.EtcdNode.Core.Tls.ApiTlsCertificateFactory.IssueWorkerServer(ApiTlsCaMaterial ca, String dnsName, DateTimeOffset now) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs:line 36
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.StoreValidCert(ControllableEtcdGateway gateway, String instance, String dns, Int64 updatedUnix) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 355
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_ConcurrentIssuerLostTxn_ReturnsValidatedCertFromEtcd() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 239
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GetStateAsync_EmptyContainerList_ReturnsGeneratedTrue [2 ms]
  Error Message:
   Expected state.IsSuccess to be True, but found False.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.BooleanAssertions`1.BeTrue(String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GetStateAsync_EmptyContainerList_ReturnsGeneratedTrue() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 191
--- End of stack trace from previous location ---
[xUnit.net 00:00:00.82]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_EtcdUnavailable_ReturnsFailed [FAIL]
[xUnit.net 00:00:00.82]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GetStateAsync_PerContainerGeneratedAndUpdatedUnix [FAIL]
[xUnit.net 00:00:00.82]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_ExistingInvalidKey_ReissuesWithModRevisionCompare [FAIL]
[xUnit.net 00:00:00.82]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_OneMissingOrInvalidCert_ReissuesOnlyThatContainer [FAIL]
[xUnit.net 00:00:00.82]     DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_AllValidCerts_AreIdempotent [FAIL]
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_EtcdUnavailable_ReturnsFailed [2 ms]
  Error Message:
   Expected gateway.TxnCalls to contain a single item, but the collection is empty.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message)
   at FluentAssertions.Collections.GenericCollectionAssertions`3.ContainSingle(String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_EtcdUnavailable_ReturnsFailed() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 340
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GetStateAsync_PerContainerGeneratedAndUpdatedUnix [< 1 ms]
  Error Message:
   System.NotImplementedException : The method or operation is not implemented.
  Stack Trace:
     at DataCluster.EtcdNode.Core.Tls.ApiTlsCertificateFactory.IssueWorkerServer(ApiTlsCaMaterial ca, String dnsName, DateTimeOffset now) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs:line 36
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.StoreValidCert(ControllableEtcdGateway gateway, String instance, String dns, Int64 updatedUnix) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 355
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GetStateAsync_PerContainerGeneratedAndUpdatedUnix() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 160
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_ExistingInvalidKey_ReissuesWithModRevisionCompare [< 1 ms]
  Error Message:
   System.NotImplementedException : The method or operation is not implemented.
  Stack Trace:
     at DataCluster.EtcdNode.Core.Tls.ApiTlsCertificateFactory.IssueWorkerServer(ApiTlsCaMaterial ca, String dnsName, DateTimeOffset now) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs:line 36
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.StoreValidCert(ControllableEtcdGateway gateway, String instance, String dns, Int64 updatedUnix) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 355
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.IssueForWorkerAsync_ExistingInvalidKey_ReissuesWithModRevisionCompare() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 267
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_OneMissingOrInvalidCert_ReissuesOnlyThatContainer [< 1 ms]
  Error Message:
   System.NotImplementedException : The method or operation is not implemented.
  Stack Trace:
     at DataCluster.EtcdNode.Core.Tls.ApiTlsCertificateFactory.IssueWorkerServer(ApiTlsCaMaterial ca, String dnsName, DateTimeOffset now) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs:line 36
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.StoreValidCert(ControllableEtcdGateway gateway, String instance, String dns, Int64 updatedUnix) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 355
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_OneMissingOrInvalidCert_ReissuesOnlyThatContainer() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 99
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_AllValidCerts_AreIdempotent [< 1 ms]
  Error Message:
   System.NotImplementedException : The method or operation is not implemented.
  Stack Trace:
     at DataCluster.EtcdNode.Core.Tls.ApiTlsCertificateFactory.IssueWorkerServer(ApiTlsCaMaterial ca, String dnsName, DateTimeOffset now) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs:line 36
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.StoreValidCert(ControllableEtcdGateway gateway, String instance, String dns, Int64 updatedUnix) in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 355
   at DataCluster.EtcdNode.UnitTests.Tls.WorkerServerCertIssuerTests.GenerateAsync_AllValidCerts_AreIdempotent() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs:line 79
--- End of stack trace from previous location ---

Failed!  - Failed:    12, Passed:     2, Skipped:     0, Total:    14, Duration: 217 ms - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```

#### `/tmp/datacluster-stage4-checks/t2-green-build.log` (job `bash-ba4cfcb6a90d4e71`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:01.59
```

#### `/tmp/datacluster-stage4-checks/t2-green-test.log` (job `bash-141f056fe27f4da7`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:    14, Skipped:     0, Total:    14, Duration: 4 s - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```

#### `/tmp/datacluster-stage4-checks/t2-green-test-all.log` (job `bash-cf8c1d15a7744f7b`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:   568, Skipped:     0, Total:   568, Duration: 24 s - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```

#### `/tmp/datacluster-stage4-checks/t2-criteria.log` (job `bash-7bc4b2e8a37747cf`)

```text
=== CRITERION: client_ca_key_pem in WorkerServerCertIssuer.cs ===
src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs:22:/// Главный CA (/workers/api_tls/etcdnode: client_ca_pem + client_ca_key_pem)
src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs:81:            logger.LogWarning("выпуск невозможен: в главном ключе отсутствует client_ca_key_pem");
src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs:139:            logger.LogWarning("выпуск невозможен: в главном ключе отсутствует client_ca_key_pem");
src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs:239:    // Закрытый client_ca_key_pem используется только для подписи дочерних
EXIT_GREP=0
=== NO P/INVOKE ===
NO_PINVOKE
=== NO WorkerServerCertLeaderLostException ===
NO_LEADER_LOST_EXCEPTION
=== GIT DIFF CHECK ===
EXIT_DIFFCHECK=0
=== GIT STATUS ===
 M arch/etcdnode/00-etcd-contract.md
 M arch/etcdnode/07-api.md
 M arch/etcdnode/08-operability.md
 M arch/etcdnode/09-api-sections.md
 M arch/etcdnode/11-workers.md
 M arch/etcdnode/12-worker-coordination.md
 M arch/etcdnode/processes/enums.md
 M arch/etcdnode/processes/f-api-tls.md
 M src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs
 M src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs
 M src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs
?? docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/
?? src/DataCluster.EtcdNode.Core/Docker/WorkerContainerLister.cs
?? src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs
=== DIFF STAT (T2 MODIFIED FILES) ===
 .../Etcd/EtcdDomainKeys.cs                         |  7 ++++
 .../Tls/ApiTlsCertificateFactory.cs                | 11 ++++++
 src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs    | 42 ++++++++++++++++++++++
 src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs | 19 ++++++++++
 4 files changed, 79 insertions(+)
```

#### Логи повторных прогонов после правок по ревью

##### `/tmp/datacluster-stage4-checks/t2-review-build.log` (job `bash-dde9fa1312d245d8`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:01.30
```

##### `/tmp/datacluster-stage4-checks/t2-review-test.log` (job `bash-e59eac54393448db`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:    15, Skipped:     0, Total:    15, Duration: 5 s - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```

##### `/tmp/datacluster-stage4-checks/t2-review-test-all.log` (job `bash-c716a2824c6e4d49`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:   569, Skipped:     0, Total:   569, Duration: 24 s - DataCluster.EtcdNode.UnitTests.dll (net11.0)
```

##### `/tmp/datacluster-stage4-checks/t2-review-diffcheck.log` (job `bash-c716a2824c6e4d49`)

```text
(пусто; git diff --check EXIT=0)
```
