# Этап 11, Task 3: OwnS3AdminClient — итог

## Каркас и план работы

- [x] Шаг 1 (красная фаза): 10 названных тестов `OwnS3AdminClientTests`, сборка `FAIL` (`CS0246` о `OwnS3AdminClient`), `--no-build` не запускается.
- [x] Шаг 2 (реализация): `src/DataCluster.S3Worker.Core/OwnS3AdminClient.cs` — SigV4, OWNS3-PEER, админ-грань ownS3, `ListObjectsV2`.
- [x] Шаг 3 (зелёная фаза): отдельные сборка и тесты (`--filter "FullyQualifiedName~OwnS3AdminClientTests"`, `--no-build`), статический гейт `DllImport`/`LibraryImport`.

## Контракт для Tasks 4 и 7

`IOwnS3AdminClient` (адреса строятся как `http://<dns>:9000`; таймаут одного запроса ≤ 10 с, `ct` пробрасывается):

- `StatusAsync(string dns, ClusterSecrets secrets, CancellationToken ct = default)` → `Result<ReplicationStatus>` (`Active`, `Neighbors: IReadOnlyList<ReplicationNeighbor>` с `Name`, `Online`, `AcceptedSeqNo`, `QueueDepth`, `DeliveryLagSeconds`, `FetchQueueDepth`, `FetchLagSeconds`, `FetchPaused`, `ReconcileRunning`, `ReconcilePosition`).
- `JoinAsync(string dns, string endpoint, ClusterSecrets secrets, CancellationToken ct = default)` → `Result`.
- `DeleteTargetAsync(string dns, string targetName, ClusterSecrets secrets, CancellationToken ct = default)` → `Result`.
- `ReplaceDenylistAsync(string dns, IReadOnlyList<DenyReplaceEntry> entries, ClusterIssuedPki orchestrator, ClusterCaMaterial ca, CancellationToken ct = default)` → `Result` (проверяет доверие оркестратора к `pki/ca` и соответствие ключа сертификату, подписывает `OWNS3-PEER-ECC-P256-SHA256`).
- `ProbeAsync(string dns, ClusterSecrets secrets, CancellationToken ct = default)` → `Result<ProbeReport>` (`Active`, `Targets: IReadOnlyList<ProbeTarget>` с `Name`, `Reachable`, `RttMs`).
- `SyncReportAsync(string dns, string bucket, string? marker, ClusterSecrets secrets, CancellationToken ct = default)` → `Result<SyncReportPage>` (`Count`, `AggregateHash`, `NextMarker`, `FirstKey`, `FirstModTime`, `LastKey`, `LastModTime`).
- `ListBucketEntriesAsync(string dns, string bucket, ClusterSecrets secrets, CancellationToken ct = default)` → `Result<IReadOnlyList<BucketEntry>>` (`Key`, `ModTimeUnixMs`, `Size`).

Отказы: `OwnS3AdminException` с `StatusCode` (`HttpStatusCode?`), `IsConflict` (409), `IsNotFound` (404), `IsTransient` (403/502/503/504/429/сетевой отказ/таймаут). Текст исключения содержит только метод, путь и код — без кредов и PEM.

## Команды и счётчики

Все команды — в фоне (`run_in_background`), полный вывод в файл; env-префикс `/tmp` (`DOTNET_CLI_UI_LANGUAGE=en`, `NUGET_*`, `DOCKER_CONFIG`, `DOCKER_HOST`), сборка и тесты отдельными командами, тесты только `--no-build`.

- Красная фаза: `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-11` → `/tmp/datacluster-stage11-checks/t3-red-build.log`: `Build FAILED`, `0 Warning(s), 21 Error(s)`, `CS0246` о `OwnS3AdminClient`/`DenyReplaceEntry`/`OwnS3AdminException`, `EXIT=1`; `dotnet test --no-build` не запускался.
- Зелёная фаза, сборка: та же команда → `/tmp/datacluster-stage11-checks/t3-green-build.log`: `Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`.
- Зелёная фаза, тесты: `dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~OwnS3AdminClientTests"` → `/tmp/datacluster-stage11-checks/t3-green-tests.log`: `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`, `EXIT=0`.
- Регрессия всей серии: `dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo` → `/tmp/datacluster-stage11-checks/t3-green-all-unit.log`: `Passed! - Failed: 0, Passed: 150, Skipped: 0, Total: 150`, `EXIT=0` (128 база + 12 Task 2 + 10 Task 3).
- Статика: `/tmp/datacluster-stage11-checks/t3-static.log` — `grep -rn 'DllImport\|LibraryImport' src/DataCluster.S3Worker.Core/` пусто (`STATIC_EXIT=1`), `git diff --check` → `DIFFCHECK_EXIT=0`.
- Повторный прогон после правок ревью (те же команды, отдельно): `t3-review-build.log` (`Build succeeded`, `0 Warning(s), 0 Error(s)`, `EXIT=0`), `t3-review-tests.log` (`Passed: 10, Failed: 0, Skipped: 0`, `EXIT=0`), `t3-review-all-unit.log` (`Passed: 150, Failed: 0, Skipped: 0`, `EXIT=0`), `t3-review-static.log` (`STATIC_EXIT=1`, `DIFFCHECK_EXIT=0`).

## Правки по ревью

1. `[Средняя]` `ExecuteAsync` освобождает `HttpResponseMessage` на не-2xx до возврата ошибки; проверка добавлена в `Join_409IsConflictAnd403IsTransient` (чтение `Content` после ответа бросает `ObjectDisposedException`).
2. `[Низкая]` `ReplicationStatus.Neighbors` и `ProbeReport.Targets` получили безопасные `= []` по умолчанию (свойства с инициализатором и конструктор с нормализацией `null`); добавлены проверки урезанного JSON 200 и явного `null` в `Status_ParsesNeighborsAndDeliveryLag` и `Probe_ParsesReachableAndRtt`.

Бюджеты и проверки не ослаблены; счётчики тестов не изменились (10 и 150).

## Статус проверок

- Красная фаза: пройдена (`EXIT=1`, 21 × `CS0246`).
- Реализация: завершена; независимый канонизатор в тестах выявил и помог исправить расхождение peer-подписи с `OwnS3.Protocol/Auth/CanonicalRequestBuilder.cs` (пустая строка между блоком канонических заголовков и `SignedHeaders` в `OWNS3-PEER-ECC-P256-SHA256`), после чего обе peer-подписи проверяются ECDSA P-256 P1363.
- Зелёная фаза: пройдена (сборка `0 Warning(s), 0 Error(s)`; 10/10 юнитов; регрессия 150/150; статика зелёная).
- Все 10 названных тестов: `SigV4_CanonicalHeadersAndAuthorizationMatchOwnS3`, `PeerSign_OrchestratorCertificateAndAuthorizationHeaders`, `Status_ParsesNeighborsAndDeliveryLag`, `Join_PostsEndpointToDns9000`, `Join_409IsConflictAnd403IsTransient`, `DeleteTarget_UsesEscapedNameAndAccepts202`, `Denylist_PutsEntriesWithOrchestratorSignature`, `Denylist_403And502AreTransient`, `Probe_ParsesReachableAndRtt`, `SyncReport_ParsesHashAndPagination`.

## Не проверено

- Живая совместимость подписей и разборов с `owns3:dev` (проверяется интеграционными сценариями Task 9).
- `ListBucketEntriesAsync` на живом S3-листинге (покрытие только компиляцией; детальный прогон — Task 7/9).
- Release-сборка всей solution, 8 юнит-серий, `E2ePrepare`, интеграционные серии (Task 10).
