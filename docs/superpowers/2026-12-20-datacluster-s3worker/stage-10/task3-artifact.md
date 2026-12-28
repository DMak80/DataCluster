# Артефакт Task 3 этапа 10: `ClusterSecretsStore` — root-пара, access keys, спец-пара `S3W_ETCD_BACKUP_*`

Worktree: `.worktrees/feat-s3worker-stage-10`, ветка `feat-s3worker-stage-10`, база `43a3045`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-10/plan.md` §4 Task 3.
Канон: `arch/s3worker/04-security.md` §1, `arch/s3-clusters/06-secrets.md` §1, `arch/s3-clusters/02-keys.md` §1–§2, `arch/s3worker/processes/a-provisioning.md` P2.
Логи: `/tmp/datacluster-stage10-checks/`.
Параллельность: Task 4 (`OwnS3PeerPki`/`PkiStore`) — без пересечений по файлам; сборки UnitTests сериализуются сообщениями.

## Чек-лист

- [x] Шаг 1 (красная фаза): 10 названных юнитов `ClusterSecretsStoreTests`, сборка → FAIL `EXIT≠0`
- [x] Шаг 2 (реализация): `ClusterSecretsStore` по `04-security.md` §1 и `06-secrets.md` §1
- [x] Шаг 3 (зелёная фаза): отдельные сборка и тесты, grep-проверки, критерии готовности

## Шаг 1 (красная фаза)

Создан `src/tests/DataCluster.S3Worker.UnitTests/ClusterSecretsStoreTests.cs` с 10 названными тестами:
`Ensure_GeneratesCanonicalRootUserAndAccessKeys`, `Ensure_ValuesAre32CharAlnum`,
`Ensure_ExistingKeyIsIdempotent`, `Ensure_EtcdBackupUsesSpecialPairForBackups`,
`Ensure_GeneratesRootAndPanelForEtcdBackup`, `Ensure_HalfSpecialPairFailsWithoutValues`,
`TryRead_CorruptOrIncompleteFailsNoRegeneration`, `TryRead_AbsentReturnsNull`,
`Ensure_LostRaceReturnsFirstWriter`, `Diagnostic_NoSecretValuesInError`.
Фикстура — ин-мемориальный обработчик трёх операций канала 3 (`/api/s3worker/settings[/read|/delete]`)
с `mod_revision`/`version`, инъекцией проигрыша гонки записи и сырым значением для негативных кейсов.

Лог: `/tmp/datacluster-stage10-checks/t3-red-build.log`. Сборка
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage10-checks/nuget-http-cache dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-10 -p:NuGetAudit=false`
→ **FAIL** `EXIT=1`, `Предупреждений: 0, Ошибок: 3`: `CS0246` о `ClusterSecretsStore`
(строка 118; остальные два — `PkiStore` из параллельной Task 4, общие файлы не тронуты).
`dotnet test --no-build` не запускался. Инфраструктурный обход NuGetAudit через `/tmp`
(аналогично Task 2, причина — нет прав записи в системный http-cache уязвимостей):
правок репозитория и подмены результата нет.

## Шаг 2 (реализация)

Создан ровно один файл `src/DataCluster.S3Worker.Core/ClusterSecretsStore.cs` (общие файлы не меняются):

- `ClusterSecretsStore(SettingsRepository repository, (string AccessKey, string SecretKey) specialPair, Func<string, string?>? getenv = null) : IClusterSecretsProvider` — обе операции через `ReadModRevisionAsync` / `WriteObjectsAsync` канала 3; прямого etcd-клиента нет.
- `Generate(cluster, etcdBackup, special)`: `root_user = "s3w-<C>-root"`, `root_password` и все `access_key`/`secret_key` — CSPRNG ровно 32 символа `[A-Za-z0-9]` (`RandomNumberGenerator.GetInt32`, без `Random` и P/Invoke); `access_keys` = `backups` (`read-write`), `panel` (`read-only`) в порядке канона `02-keys.md` §2; для `etcd_backup=true` (признак из `/s3/clusters/<C>/config`) `backups` подставляется из полной спец-пары, `root_password` и `panel` генерируются как у всех.
- `EnsureAsync`: чтение `/s3/clusters/<C>/secrets`; при наличии ключа — `DomainValidation.TryParseSecrets` + `IsCanonicalSecrets`, битость/неполнота → `Failed` без записи; при отсутствии — чтение и проверка `config` (отсутствие/битый JSON/неполные обязательные поля `platform` и `created_unix` → `Failed`, без генерации секретов), проверка полноты спец-пары для etcd-backup (полупара/отсутствие → `Failed` с именами `S3W_ETCD_BACKUP_ACCESSKEY`/`S3W_ETCD_BACKUP_SECRETKEY`), одна батч-запись `WriteObjectsAsync([(key, secrets)])`, послезаписная сверка re-read (проигрыш гонки → первый записавший; исчезновение ключа → `Failed` с ретраем тика).
- `TryReadAsync`: отсутствие → `Success(null)`; битость/неканоничность → `Failed` **без тихой перегенерации**.
- Сериализация — `DomainJson.Canonical` через `WriteObjectsAsync`; все диагностические тексты фиксированы и содержат только имена ключей/переменных, без значений секретов и PEM.

## Шаг 3 (зелёная фаза)

- Отдельная сборка (`/tmp/datacluster-stage10-checks/t3-green-build.log`): `EXIT=0`, `Предупреждений: 0, Ошибок: 0`. В той же сборке компилировались файлы параллельной Task 4 (`OwnS3PeerPki.cs`, `PkiStore.cs`, `PkiStoreTests.cs`); общие файлы Task 3 не менял, слоты сборок сериализованы с Task 4 через сообщения.
- Отдельные тесты (`--filter "FullyQualifiedName~ClusterSecretsStoreTests"`, `--no-build`; `/tmp/datacluster-stage10-checks/t3-green-test.log`): `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`, `EXIT=0`.
- Контрольный прогон полной серии `DataCluster.S3Worker.UnitTests` (`/tmp/datacluster-stage10-checks/t3-full-series.log`): `Passed! - Failed: 0, Passed: 116, Skipped: 0, Total: 116`, `EXIT=0` (96 после Task 2 + 10 Task 3 + 10 Task 4).
- Первый прогон фильтра (`/tmp/datacluster-stage10-checks/t3-green-test.log`, 6 падений) выявил дефекты фикстуры самого теста и один пробел в реализации: `Fixture` не создавал `config` для обычного кластера и неверно выставлял `etcd_backup` по умолчанию; сравнение `record` с массивом `AccessKeys` через `Be` оказалось ссылочным; в проверке etcd-backup special pair ошибочно сравнивался со всеми сгенерированными значениями; в тесте отсутствия `config` он был записан валидным. В реализации добавлена проверка обязательных полей `config` (`platform`, `created_unix`), т. к. `DomainJson.TryParseConfig("{}")` возвращает record с null/0 вместо ошибки. После правок — 10/10 и 116/116; перезапусков без исправления причин не было.

| Проверка | Факт (лог `/tmp/datacluster-stage10-checks/t3-green-checks.log`) |
|---|---|
| `grep -rn 'DllImport\|LibraryImport' src/DataCluster.S3Worker.Core/` → пусто (`EXIT=1`) | пусто, `EXIT=1` |
| `grep -rn 'Shared.Etcd\|IEtcdGateway\|/v3/kv/' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App` → пусто | пусто, `EXIT=1` |
| `git diff --check` → `EXIT=0` | `EXIT=0` |
| Область правок | ровно 2 файла плана (`ClusterSecretsStore.cs`, `ClusterSecretsStoreTests.cs`) + отчёт Task 3; общие файлы не тронуты |

**Критерии готовности:** 10/10 юнитов; формат `secrets` совпадает с каноническим примером `02-keys.md` §2 (порядок полей и ключей проверен тестом); `backups` etcd-backup кластера совпадает со спец-парой; полупара, битый `value_b64`, битый JSON, неполный `secrets`, отсутствие/невалидность `config`, проигрыш гонки и отсутствие утечек значений в диагностике покрыты тестами; периметр правок ограничен Task 3.

## Устранение замечаний ревью N1–N3

Отчёт ревью: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-10/review-task3.md` (Средняя — 2, NIT — 1, блокеров нет). Правки затронули только `ClusterSecretsStoreTests.cs` и настоящий отчёт; реализация `ClusterSecretsStore.cs` не менялась.

- **N1 (битый `value_b64` недостижим).** В `InMemorySettingsHandler` убраны неразличимые `SetRaw`/`SetB64`; введены `SetValue` (доменное значение, которое ответ `/api/s3worker/settings/read` кодирует в `value_b64`) и `SetValueB64` (готовое `value_b64`, которое ответ отдаёт без перекодирования; флаг `IsEncodedB64` в хранимой записи). Кейс `"not-base64!!!"` в `TryRead_CorruptOrIncompleteFailsNoRegeneration` и маркер `base64Sentinel` в `Diagnostic_NoSecretValuesInError` теперь задаются через `SetValueB64`, поэтому ветка `catch (FormatException)` (`ClusterSecretsStore.cs:108-110`) реально исполняется; в обоих тестах добавлена проверка диагностики `"value_b64 is invalid"` и отсутствия маркерных значений.
- **N2 (вакуумная проверка неутёчки спец-пары).** В `Diagnostic_NoSecretValuesInError` создаётся `Fixture` с полным `config` (`etcd_backup=true`), явной полупарой `specialPair: (specialAccessSentinel, "")` и `getenv`, возвращающим `specialSecretSentinel` для `S3W_ETCD_BACKUP_SECRETKEY`: отказ на ветке `ClusterSecretsStore.cs:57-62` работает с обоими маркерными значениями на входе, и проверка `.NotContain(specialAccessSentinel).And.NotContain(specialSecretSentinel)` стала содержательной.
- **NIT (дублирующий незаполненный раздел).** Повторный заголовок «Итог и непроверенное» с заглушкой удалён.

Проверки после правок (логи `/tmp/datacluster-stage10-checks/t3-fix-*.log`):

| Проверка | Факт |
|---|---|
| Отдельная сборка `DataCluster.S3Worker.UnitTests` (`-c Release`, `-p:ExpectedBranch=feat-s3worker-stage-10`, обход NuGetAudit через `/tmp`; `t3-fix-build.log`) | `EXIT=0`, `Предупреждений: 0, Ошибок: 0` |
| Отдельные тесты `--filter "FullyQualifiedName~ClusterSecretsStoreTests" --no-build` (`t3-fix-test.log`) | `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10`, `EXIT=0` |
| Контрольный прогон полной серии `--no-build` (`t3-fix-full-series.log`) | `Passed! - Failed: 0, Passed: 116, Skipped: 0, Total: 116`, `EXIT=0` |
| `grep -rn 'DllImport\|LibraryImport' src/DataCluster.S3Worker.Core/` (`t3-fix-checks.log`) | пусто, `EXIT=1` |
| `grep -rn 'Shared.Etcd\|IEtcdGateway\|/v3/kv/' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App` | пусто, `EXIT=1` |
| `git diff --check` | `EXIT=0` |
| Периметр правок | только `ClusterSecretsStoreTests.cs` и `task3-artifact.md`; `ClusterSecretsStore.cs` и общие файлы не менялись |

## Итог и непроверенное

**Итог:** Task 3 выполнена целиком за один заход: создан `ClusterSecretsStore` (`IClusterSecretsProvider`) с генерацией канонической root-пары и access keys `backups`/`panel`, подстановкой спец-пары `S3W_ETCD_BACKUP_*` для etcd-backup кластера, идемпотентным `EnsureAsync` (put-if-absent через канал 3 с послезаписной сверкой) и `TryReadAsync` без тихой перегенерации; 10 named unit-тестов зелёные, полная серия 116/116, сборка без предупреждений, P/Invoke и прямой etcd-клиент отсутствуют. Открытые пункты ревью N1–N3 устранены точечными правками тестовой фикстуры и отчёта.

**Не проверено (по скоупу Task 3):** подключение `ClusterSecretsStore` в DI `Program.cs` и работа с живым EtcdNode/каналом 3 (Task 5), сборка env инстанса и создание бакетов (Task 5), живые docker-сценарии и интеграции (Tasks 6–7), ротация кредов (H, этап 11). Сборка выполнялась с тем же инфраструктурным обходом NuGetAudit через `/tmp`, что и в Task 2 (причина зафиксирована в Шаге 1).
