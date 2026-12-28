# Артефакт Task 5 этапа 10: `InstanceEnvComposer`, `BucketProvisioner` и подключение швов в DI

Worktree: `.worktrees/feat-s3worker-stage-10`, ветка `feat-s3worker-stage-10`, база `43a3045`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-10/plan.md` §4 Task 5.
Канон: `arch/s3worker/04-security.md` §3, `arch/s3worker/08-operability.md` §5, `arch/s3worker/02-cluster-lifecycle.md` §5, `arch/s3-clusters/05-platform.md` §2, `06-secrets.md` §2, `arch/s3worker/processes/a-provisioning.md` P2–P3.
Логи: `/tmp/datacluster-stage10-checks/`.

## Чек-лист

- [x] Шаг 1 (красная фаза): 12 названных юнитов (`InstanceEnvComposerTests` 6 + `BucketProvisionerTests` 6), сборка → FAIL `EXIT≠0`
- [x] Шаг 2 (реализация): `InstanceEnvComposer`, `BucketProvisioner`, `AWSSDK.S3` в Core.csproj, замена швов в `Program.cs`
- [x] Шаг 3 (зелёная фаза): отдельные сборка и тесты, grep-проверки, критерии готовности

## Шаг 1 (красная фаза)

Созданы два тестовых файла с 12 названными юнитами:

- `src/tests/DataCluster.S3Worker.UnitTests/InstanceEnvComposerTests.cs` (6): `Env_ContainsRootAndIndexedAccessKeys`, `Env_ContainsReplicationCertKeyTrustAndAdvertisedEndpoint`, `Env_ReconcileIntervalOnlyWhenPositive`, `Env_MissingSecretsFailsNoRegeneration`, `Env_CorruptPkiFailsNoValuesInError`, `Env_ReusesNodePkiOnRecompose`. Фикстура — ин-мемориальный канал 3 с проверкой счётчика записей и подстановкой битого `value_b64`.
- `src/tests/DataCluster.S3Worker.UnitTests/BucketProvisionerTests.cs` (6): `Buckets_DefaultIsPerInstallOnly`, `Buckets_EtcdBackupAddsFixedEtcdBackups`, `Buckets_ExistsSkipsCreate`, `Buckets_AlreadyOwnedByYouIsSuccess`, `Buckets_UsesRootCredentialsAndDns9000`, `Buckets_InvalidPerInstallNameFailsFast`. Инъецируемая фабрика `IBucketClient` без Docker.

Лог `/tmp/datacluster-stage10-checks/t5-red-build.log`: сборка
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-10 -p:NuGetAudit=false`
→ **FAIL** `EXIT=1`, `Предупреждений: 0, Ошибок: 5` — `CS0246` о `InstanceEnvComposer`, `BucketProvisioner`, `IBucketClient`. `dotnet test --no-build` не запускался. Инфраструктурный обход NuGetAudit во `/tmp` (аналогично Tasks 2–4, правок репозитория и подмены результата нет).

## Шаг 2 (реализация)

Изменено 2 существующих файла и создано 2 файла плана (автоматы A/B/C, `ProvisioningProcess.cs`, `NodeSupervisor.cs`, `DockerNodeGateway.cs` и прочие файлы границы «не трогать» не изменены):

1. `src/DataCluster.S3Worker.Core/InstanceEnvComposer.cs` — `InstanceEnvComposer(SettingsRepository, IClusterSecretsProvider, PkiStore, S3WorkerOwnS3Options) : IInstanceEnvComposer`. `ComposeAsync`: через `secrets.TryReadAsync` получает `ClusterSecrets` и дополнительно проверяет `DomainValidation.IsCanonicalSecrets` (отсутствие/битость/неполнота → `Failed` с именем ключа `/s3/clusters/<C>/secrets`, без генерации и без записей в домен); через `pki.EnsureClusterPkiAsync` + `pki.EnsureNodePkiAsync` получает CA и материал инстанса (put-if-absent, переживает пересоздание контейнера). Собирает `OWNS3_DATA_DIR=/data`, `OWNS3_REPLICATION_ADVERTISED_ENDPOINT=http://<dns>:9000`, `OWNS3_ROOT_USER`/`OWNS3_ROOT_PASSWORD`, `OWNS3_ACCESS_KEYS__<i>__{ACCESSKEY,SECRETKEY,POLICY}` по порядку `secrets.AccessKeys`, `OWNS3_REPLICATION_CERT` (JSON сертификата), `OWNS3_REPLICATION_PRIVATE_KEY` (PEM), `OWNS3_REPLICATION_TRUST_CA` (`{"name","publicKeyPem"}`), а `OWNS3_REPLICATION_RECONCILE_INTERVAL_SECONDS` — только при `ReplicationReconcileIntervalSec > 0`. Состав mesh в env не передаётся; диагностика не содержит значений секретов, PEM и закрытых ключей.
2. `src/DataCluster.S3Worker.Core/BucketProvisioner.cs` — `BucketProvisioner(string perInstallBucket, Func<string, string, string, string, IBucketClient>? clientFactory = null) : IBucketProvisioner`, плюс интерфейс `IBucketClient` (тестовая граница) и `BucketAlreadyOwnedException`. Конструктор fail-fast проверяет `DomainValidation.IsValidBucketName(perInstallBucket)`. `EnsureAsync`: список `[perInstallBucket]` + (`etcdBackup` → `Shared.Core.EtcdSnapshotBucket.Name` = `"etcd-backups"`); для каждого имени `HeadBucketAsync` → при отсутствии `PutBucketAsync` через `AmazonS3Client` (`BasicAWSCredentials(secrets.RootUser, secrets.RootPassword)`, `ForcePathStyle=true`, `ServiceURL=http://<dns>:9000`, `Timeout=10 с`, `MaxErrorRetry=0`). `BucketAlreadyOwnedByYou`/`BucketAlreadyExists` и существующий бакет — успех; сетевая ошибка/таймаут → `Failed` с ретраем тиком P3 (фаза `buckets-failed`), в диагностику попадают только имя бакета, endpoint и код/тип ошибки, без кредов.
3. `src/DataCluster.S3Worker.Core/DataCluster.S3Worker.Core.csproj` — аддитивно `<PackageReference Include="AWSSDK.S3" />` (версия `3.7.511.8` из `src/Directory.Packages.props`).
4. `src/DataCluster.S3Worker.App/Program.cs` — до привязки `:8080` читает `S3Worker:Bucket` (env `S3Worker__Bucket` через `IConfiguration`) и fail-fast бросает при пустом/невалидном имени; читает `S3WorkerOwnS3Options` из `S3Worker:OwnS3`; создаёт `PkiStore`, `ClusterSecretsStore(repository, (options.EtcdBackupAccessKey, options.EtcdBackupSecretKey))`, `InstanceEnvComposer`, `BucketProvisioner`; передаёт `envComposer` в `DockerNodeGateway` и регистрирует `secretsProvider`, `envComposer`, `pkiStore`, `buckets` в DI; `mesh` остаётся `DeferredMeshGovernor`. `DeferredSecretsProvider`, `BaseInstanceEnvComposer`, `DeferredBucketProvisioner` из `Program.cs` удалены.

## Шаг 3 (зелёная фаза)

- Отдельная сборка (`/tmp/datacluster-stage10-checks/t5-green-build.log`): `EXIT=0`, `Предупреждений: 0, Ошибок: 0`. В ходе сборки устранены `CS8602` в `InstanceEnvComposer` (явная проверка `secrets is null`) и 12 ошибок анализатора xUnit `xUnit1051` в новых тестах (переход на `TestContext.Current.CancellationToken`).
- Отдельные тесты (`--filter "FullyQualifiedName~InstanceEnvComposerTests|FullyQualifiedName~BucketProvisionerTests"`, `--no-build`; `/tmp/datacluster-stage10-checks/t5-green-test.log`): `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`, `EXIT=0`. Первый прогон дал 4 падения по дефекту самой фикстуры `Factory` (метод `ClientFor` создавал новый `FakeBucketClient` при каждой проверке, счётчики обнулялись); исправлено кешированием клиента на бакет, повторный прогон — 12/12, перезапусков без исправления причин не было. Нестабильных тестов нет.
- Контрольный прогон полной серии `DataCluster.S3Worker.UnitTests` (`/tmp/datacluster-stage10-checks/t5-full-series.log`): `Passed! - Failed: 0, Passed: 128, Skipped: 0, Total: 128`, `EXIT=0` (база 86 + Tasks 2–5: 10 + 10 + 10 + 12 = 128).

| Проверка (`/tmp/datacluster-stage10-checks/t5-green-checks.log`) | Факт |
|---|---|
| `grep -c 'new ClusterSecretsStore(' src/DataCluster.S3Worker.App/Program.cs` → `1` | `1` |
| `grep -c 'new BucketProvisioner(' src/DataCluster.S3Worker.App/Program.cs` → `1` | `1` |
| `grep -c 'DeferredMeshGovernor' src/DataCluster.S3Worker.App/Program.cs` → `1` | `1` |
| `grep -rn 'DeferredSecretsProvider\|BaseInstanceEnvComposer\|DeferredBucketProvisioner' src/DataCluster.S3Worker.App/Program.cs` → пусто (`EXIT=1`) | пусто, `EXIT=1` |
| `grep -rn 'Shared.Etcd\|IEtcdGateway\|/v3/kv/\|DllImport\|LibraryImport' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App` → пусто (`EXIT=1`) | пусто, `EXIT=1` |
| `git diff --check` → `EXIT=0` | `EXIT=0` |

**Критерии готовности:** 12/12 юнитов, полная серия 128/128, 0 предупреждений; env и бакеты соответствуют канону `04-security.md` §3, `02-cluster-lifecycle.md` §5, `05-platform.md` §2; P2/P3 работают через реальные швы без правки `ProvisioningProcess.cs`; периметр правок Task 5 ограничен 6 файлами плана + отчётом.

## Итог и непроверенное

**Итог:** Task 5 выполнена целиком за один заход. Реализованы `InstanceEnvComposer` (полный env инстанса из канонических `secrets` и ленивого PKI, отказ без перегенерации, диагностика без секретов/PEM) и `BucketProvisioner` (идемпотентный `HeadBucket`/`PutBucket` root-кредом для `S3Worker:Bucket` и `etcd-backups`, fail-fast имени бакета, ретрай тиком при отказе S3-грани), подключены реальные швы в DI `Program.cs` с fail-fast `S3Worker:Bucket` до `:8080`; `DeferredMeshGovernor` сохранён. Красная фаза: `CS0246` о новых типах; зелёная: 12/12 Task 5 и 128/128 полной серии, 0 предупреждений.

**Не проверено (по скоупу Task 5):** живые docker-сценарии с `owns3:dev`, совместимость env/PKI/бакетов с реальным инстансом ownS3, работа `EtcdBackupTargetResolver` с созданным `etcd-backups`, старт воркера в контуре с заданным `S3Worker__Bucket` (Task 6); итоговые гейты этапа и полная зачистка (Task 7). Сборки запускались с инфраструктурным обходом `NUGET_HTTP_CACHE_PATH` во `/tmp` и `-p:NuGetAudit=false` (причина зафиксирована в Tasks 2–4, правок репозитория и подмены результата нет).
