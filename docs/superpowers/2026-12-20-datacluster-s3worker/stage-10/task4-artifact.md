# Артефакт Task 4 этапа 10: `OwnS3PeerPki` и `PkiStore` — репликационное PKI кластера

Worktree: `.worktrees/feat-s3worker-stage-10`, ветка `feat-s3worker-stage-10`, база `43a3045`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-10/plan.md` §4 Task 4.
Канон: `arch/s3worker/04-security.md` §2, `arch/s3-clusters/02-keys.md` §1–§2, `06-secrets.md` §2; источник механики — `../OwnS3/arch/owns3/07` §2, `../OwnS3/src/OwnS3.Protocol/PeerAuth/*`.
Логи: `/tmp/datacluster-stage10-checks/`.

## Чек-лист

- [x] Шаг 1 (красная фаза): 10 названных юнитов `PkiStoreTests`, сборка → FAIL
- [x] Шаг 2 (реализация): `OwnS3PeerPki`, `PkiStore` (ленивый выпуск, put-if-absent, проверка целостности)
- [x] Шаг 3 (зелёная фаза): отдельные сборка и тесты, grep-проверки

## Шаг 1 (красная фаза)

Создан `src/tests/DataCluster.S3Worker.UnitTests/PkiStoreTests.cs` с 10 названными тестами:
`PeerPki_CreateCaIssuesVerifiableCa`, `PeerPki_IssueServerIsPerpetualAndVerifies`,
`PeerPki_TamperedSignatureFailsVerify`, `Pki_EnsureClusterIssuesCaAndOrchestratorOnce`,
`Pki_EnsureNodeIssuesCertificateNamedInstance`, `Pki_ReRunReusesExistingKeys`,
`Pki_OrchestratorWithoutCaFails`, `Pki_CorruptCaIsDiagnostic`, `Pki_LostRaceUsesFirstWriter`,
`Pki_CertificateSurvivesNodeRecreate`. Сборка в фоне с полным логом
`/tmp/datacluster-stage10-checks/t4-red-build.log` (env-префикс `NUGET_HTTP_CACHE_PATH` во `/tmp`
и `-p:NuGetAudit=false` по `AGENTS.build.md`, как в Task 2/3): **FAIL** `EXIT=1`,
`Предупреждений: 0, Ошибок: 3` — `CS0246` о `PkiStore` (`:99`, `:102`) и параллельной
`ClusterSecretsStore` Task 3. `dotnet test --no-build` не запускался.

Общий слот сборки `bin/obj` согласован с исполнителем Task 3 (`s10-3-secrets`): красная сборка Tasks 3 и 4
выполнены последовательно, зелёные сборки также будут согласованы.

## Шаг 2 (реализация)

Созданы ровно 3 файла плана (общие файлы не тронуты):

1. `src/DataCluster.S3Worker.Core/OwnS3PeerPki.cs` — клиентская копия peer-PKI ownS3 без кросс-репо ссылки: `PeerCertificate` (camelCase JSON, `CanonicalForm()`, `IsExpired()`), `PeerTrustAnchor` (camelCase `{"name","publicKeyPem"}`), `CreateCa(name)` (ECDSA P-256, PKCS#8 PEM), `IssueServer(name, ca, caPrivatePem, at, expiresDays = 0)` (подпись SHA-256 P1363 base64, `expiresAtUnixMs = 0`), тотальная `Verify(cert, trust, now)` и внутренняя тотальная проверка пары ключей `KeyPairsMatch`.
2. `src/DataCluster.S3Worker.Core/PkiStore.cs` — `PkiStore(SettingsRepository repository, TimeProvider? time = null)` с `EnsureClusterPkiAsync`, `EnsureNodePkiAsync`, `TryReadCaAsync`, `TryReadNodePkiAsync`, `TryReadOrchestratorPkiAsync`. Канонические форматы `pki/ca`, `pki/orchestrator`, `nodes/<I>/pki` по `arch/s3-clusters/02-keys.md` §2 (экранированная строка `certificate`, PEM с LF). Ленивый put-if-absent одной батч-записью, послезаписная сверка/re-read при проигрыше гонки (первый записавший — истина), сирота `pki/orchestrator` без CA → отказ без перевыпуска, полная проверка целостности при чтении (ключ CA ↔ публичный, подпись ↔ trust-anchor своего кластера, имя, бессрочность, приватный ключ ↔ сертификат), диагностика без PEM и значений. Имя `orchestrator` для инстанса зарезервировано.
3. `src/tests/DataCluster.S3Worker.UnitTests/PkiStoreTests.cs` — 10 названных юнитов с in-memory каналом 3 (три операции `SettingsClient`), включая эмуляцию гонки `FirstWriterWins`.

## Шаг 3 (зелёная фаза)

- Отдельная сборка (`/tmp/datacluster-stage10-checks/t4-green-build.log`): `EXIT=0`, `Предупреждений: 0, Ошибок: 0`.
- Отдельные тесты (`--filter "FullyQualifiedName~PkiStoreTests"`, `--no-build`; `/tmp/datacluster-stage10-checks/t4-green-test.log`): `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`, `EXIT=0`.
- Контрольный прогон полной серии `DataCluster.S3Worker.UnitTests` (`/tmp/datacluster-stage10-checks/t4-green-checks.log`): `Passed! - Failed: 0, Passed: 116, Skipped: 0, Total: 116`, `EXIT=0` (база 86 + Task 2: 10 + Task 3: 10 + Task 4: 10).
- `grep -rn 'DllImport\|LibraryImport' src/DataCluster.S3Worker.Core/` → пусто, `EXIT=1`; `git diff --check` → `EXIT=0`.

| Проверка | Факт |
|---|---|
| `PkiStoreTests` | 10/10, `EXIT=0` |
| Полная серия `S3Worker.UnitTests` | 116/116, `EXIT=0` |
| Сборка | 0 Warning(s), 0 Error(s), `EXIT=0` |
| P/Invoke в Core | отсутствует (`EXIT=1`) |
| Область правок | только 3 новых файла Task 4 + отчёт `task4-artifact.md`; общие файлы не изменены |

## Итог и непроверенное

**Итог:** Task 4 выполнена целиком за один заход. Реализованы `OwnS3PeerPki` (точная клиентская копия peer-PKI ownS3: ECDSA P-256, P1363 SHA-256, каноническая строка, бессрочные сертификаты, тотальная `Verify`) и `PkiStore` (ленивый put-if-absent `pki/ca`, `pki/orchestrator`, `nodes/<I>/pki` через канал 3, послезаписная сверка при проигрыше гонки, отказ при сироте оркестратора и при любой битости/подмене без перевыпуска, диагностика без PEM и закрытых ключей). Красная фаза: `CS0246` о `PkiStore`; зелёная: 10/10 `PkiStoreTests`, 116/116 полной серии, 0 предупреждений.

**Интерфейс для Task 5:** `new PkiStore(repository, time)`; `ValueTask<Result<ClusterCaMaterial>> EnsureClusterPkiAsync(string cluster, CancellationToken ct)`; `ValueTask<Result<ClusterIssuedPki>> EnsureNodePkiAsync(string cluster, string instance, ClusterCaMaterial ca, CancellationToken ct)`; `ValueTask<Result<ClusterCaMaterial?>> TryReadCaAsync(string cluster, CancellationToken ct)`; `ValueTask<Result<ClusterIssuedPki?>> TryReadNodePkiAsync(string cluster, string instance, CancellationToken ct)`; `ValueTask<Result<ClusterIssuedPki?>> TryReadOrchestratorPkiAsync(string cluster, CancellationToken ct)`.

**Не проверено (по скоупу Task 4):** живая совместимость сертификатов с `owns3:dev` и docker-сценарии (Task 6), подключение в DI и сборка env инстанса (Task 5), итоговые гейты этапа (Task 7). Сборки запускались с инфраструктурным обходом `NUGET_HTTP_CACHE_PATH` во `/tmp` и `-p:NuGetAudit=false` (причина зафиксирована в Task 2/3, правок репозитория и подмены результата нет).
