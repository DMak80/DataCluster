# Артефакт Task 2 этапа 10: модели и парсеры секретов/PKI, конфиг пер-инстал бакета

Worktree: `.worktrees/feat-s3worker-stage-10`, ветка `feat-s3worker-stage-10`, база `43a3045`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-10/plan.md` §4 Task 2.
Канон: `arch/s3-clusters/02-keys.md` §1–§3, `06-secrets.md` §1–§2, `arch/s3worker/04-security.md` §1–§3, `08-operability.md` §5.
Логи: `/tmp/datacluster-stage10-checks/`.

## Чек-лист

- [x] Шаг 1 (красная фаза): 10 названных юнитов `SecretsPkiParsingTests`, сборка → FAIL
- [x] Шаг 2 (реализация): модели, парсеры, разбор `pki/*` и `nodes/<I>/pki`, `appsettings.json`
- [x] Шаг 3 (зелёная фаза): отдельные сборка и тесты, grep-проверки

## Шаг 1 (красная фаза)

Создан `src/tests/DataCluster.S3Worker.UnitTests/SecretsPkiParsingTests.cs` с 10 названными тестами:
`Secrets_CanonicalExampleParses`, `Secrets_CanonicalCheckRequiresBackupsRwAndPanelRo`,
`Secrets_BrokenJsonIsDiagnostic`, `Ca_MixedCaseFieldsAndKeyMatchParses`,
`Ca_KeyMismatchIsDiagnostic`, `IssuedPki_EscapedCertificateJsonParses`,
`IssuedPki_MissingPrivateKeyIsDiagnostic`, `Domain_PkiCaAndOrchestratorMapped`,
`Domain_NodePkiIssuedMapped`, `Bucket_Pattern3To63LowerDigitsHyphen`.

Лог: `/tmp/datacluster-stage10-checks/t2-red-build.log`. Сборка `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-10`
→ **FAIL** `EXIT=1`, `Предупреждений: 0, Ошибок: 30`: `CS0246` (`ClusterCaMaterial`, `ClusterIssuedPki`),
`CS0117` (`IsCanonicalSecrets`, `TryParseCa`, `TryParseIssuedPki`, `IsValidBucketName`),
`CS1061` (`ClusterDomainState.PkiCa/PkiCaError/PkiOrchestrator/PkiOrchestratorError`,
`NodeDomainState.PkiIssued/PkiIssuedError`). `dotnet test --no-build` не запускался.

**Инфраструктурный обход (зафиксирован по `AGENTS.build.md`):** первый запуск той же команды
упал на `NU1900` — нет прав записи в кэш уязвимостей NuGet
`/Users/demakaev/.local/share/NuGet/http-cache/.../vuln_index.dat-new` (лог перезаписан вторым запуском,
причина сохранена здесь). Повтор выполнен с env-префиксом `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache`
и `-p:NuGetAudit=false`: только `/tmp`, правок репозитория и подмены результата нет, гейт реально показал
ожидаемые ошибки компиляции красная фазы.

## Шаг 2 (реализация)

Изменены ровно 4 файла плана:

1. `src/DataCluster.S3Worker.Core/S3WorkerConfig.cs`: добавлены `record ClusterCaMaterial(string Name, string PublicKeyPem, string CaPrivateKeyPem)`, `record ClusterIssuedPki(string CertificateJson, string PrivateKeyPem)`, класс `S3WorkerOwnS3Options` (`ReplicationReconcileIntervalSec`); в `ClusterDomainState` — `PkiCa`/`PkiCaError`/`PkiOrchestrator`/`PkiOrchestratorError`, в `NodeDomainState` — `PkiIssued`/`PkiIssuedError`, существующие `Pki`/`PkiError` сохранены как сырой JSON-follower.
2. `src/DataCluster.S3Worker.Core/DomainValidation.cs`: `IsValidBucketName` (`^[a-z0-9][a-z0-9-]{1,61}[a-z0-9]\z`), `IsCanonicalSecrets(ClusterSecrets?)` (непустые `root_user`/`root_password` + `backups`=`read-write` + `panel`=`read-only`; толерантный `TryParseSecrets` не изменён), `TryParseCa` (регистронезависимый разбор `{"name","publicKeyPem","private_key_pem"}`, нормализация `\r\n`, проверка соответствия приватного ключа `publicKeyPem` через `ECDsa.ImportFromPem` + сравнение SPKI), `TryParseIssuedPki` (`{"certificate","private_key_pem"}`, `certificate` — экранированная JSON-строка, непустой PEM). Ошибки парсеров — диагностические, без значений и PEM.
3. `src/DataCluster.S3Worker.Core/SettingsRepository.cs`: `BuildDomainState` разбирает `pki/ca` через `TryParseCa` и `pki/orchestrator` через `TryParseIssuedPki` (вместо пустого `case`), `ApplyNodeField` дополнительно заполняет `PkiIssued`/`PkiIssuedError` через `TryParseIssuedPki`, сохраняя `Pki`/`PkiError`.
4. `src/DataCluster.S3Worker.App/appsettings.json`: добавлены `"Bucket": ""` и `"OwnS3": { "ReplicationReconcileIntervalSec": 0 }`, остальные ключи не тронуты.

## Шаг 3 (зелёная фаза)

- Отдельная сборка (`/tmp/datacluster-stage10-checks/t2-green-build.log`): `EXIT=0`, `Предупреждений: 0, Ошибок: 0`.
- Отдельные тесты (`--filter "FullyQualifiedName~SecretsPkiParsingTests"`, `--no-build`; `/tmp/datacluster-stage10-checks/t2-green-test.log`): `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`, `EXIT=0`.
- Первый прогон фильтра выявил два дефекта фикстуры самого теста (подстановочные значения по 36 символов вместо 32; `JsonSerializer.Serialize` по умолчанию экранирует кавычки как `\u0022`, а не `\"`); исправлены длины канонических значений и `Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping`. Реализация не менялась.
- Контрольный прогон полной серии `DataCluster.S3Worker.UnitTests` (`/tmp/datacluster-stage10-checks/t2-full-series.log`): `Passed! - Failed: 0, Passed: 96, Skipped: 0, Total: 96`, `EXIT=0` — парсеры этапа 9 не сломаны.

| Проверка | Факт (лог `/tmp/datacluster-stage10-checks/t2-green-checks.log`) |
|---|---|
| `grep -c '"Bucket": ""' src/DataCluster.S3Worker.App/appsettings.json` → `1` | `1`, `EXIT=0` |
| `grep -rn 'Shared.Etcd\|IEtcdGateway' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App` → пусто | пусто, `EXIT=1` |
| `git diff --check` → `EXIT=0` | `EXIT=0` |
| Область правок | 4 файла плана + новый тест + отчёт Task 2 (канон Task 1 не тронут) |

## Итог и непроверенное

**Итог:** Task 2 выполнена целиком за один заход: добавлены модели `ClusterCaMaterial`, `ClusterIssuedPki`, `S3WorkerOwnS3Options`, поля домена `PkiCa`/`PkiCaError`/`PkiOrchestrator`/`PkiOrchestratorError`/`PkiIssued`/`PkiIssuedError`, валидаторы `IsValidBucketName`/`IsCanonicalSecrets`, толерантные парсеры `TryParseCa`/`TryParseIssuedPki` с проверкой соответствия CA-ключа, разбор `pki/*` и `nodes/<I>/pki` в `SettingsRepository`, дефолты `Bucket` и `OwnS3` в `appsettings.json`. Красная фаза дала ожидаемые `CS0246`/`CS0117`; зелёная — 10/10 юнитов и 96/96 полной серии, 0 предупреждений. Существующий толерантный `TryParseSecrets` и три тестовых файла этапа 9 не изменены.

**Не проверено (по скоупу Task 2):** `ClusterSecretsStore`, `OwnS3PeerPki`/`PkiStore`, `InstanceEnvComposer`, `BucketProvisioner`, fail-fast `S3Worker:Bucket` в `Program.cs`, DI-подмена и живые docker-сценарии (Tasks 3–7); сборка и тесты запускались с инфраструктурным обходом NuGetAudit через `/tmp` (причина зафиксирована в Шаге 1).
