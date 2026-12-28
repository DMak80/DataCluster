# Артефакт Task 2 этапа 9: конфигурация Docker, доменные модели, валидация, репозиторий настроек

Worktree: `.worktrees/feat-s3worker-stage-9`, ветка `feat-s3worker-stage-9`, база `8e895f9`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` §4 Task 2.
Спека: `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§3.4, §6, §7, §8).
Логи: `/tmp/datacluster-stage9-checks/`.

## Чек-лист

- [x] Шаг 1 (красная фаза — названные тесты): 2 файла на 12 случаев, сборка тест-проекта FAIL
- [x] Шаг 2 (минимальная зелёная реализация): `appsettings.json`, `S3WorkerConfig.cs`, `DomainValidation.cs`, `SettingsRepository.cs`, регистрация в `Program.cs`
- [x] Шаг 3 (зелёная фаза): отдельные сборка и тесты `--no-build`, `Passed: 12`, grep-проверки границ

## Шаг 1 (красная фаза)

Созданы `src/tests/DataCluster.S3Worker.UnitTests/DomainValidationTests.cs` (10 случаев) и
`src/tests/DataCluster.S3Worker.UnitTests/SettingsRepositoryTests.cs` (2 случая) с точными
именами из плана: `Name_PatternAndLength`, `Platform_MustBeOwns3`,
`Instances_0To9AndUnique`, `Placement_NotEmpty`, `Resources_CpuMemDiskBounds`,
`EtcdBackup_Uniqueness409`, `EtcdBackup_HalfPair422`, `Config_WithoutStateIsActive`,
`UnknownKeysAndFields_AreTolerated`, `BrokenJson_DoesNotThrow`,
`SettingsRepository_ReadWriteDeleteRoundTrip`, `SettingsRepository_ModRevisionTracked`.

Лог: `/tmp/datacluster-stage9-checks/t2-red-build.log`. Первый запуск без env-префикса упал на
инфраструктурной ошибке NU1900 (`Access to the path '/Users/demakaev/.local/share/NuGet/http-cache/...' is denied`);
по `AGENTS.build.md` применён обход только через `/tmp` без правок репозитория:
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache`,
`NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache`,
`NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch`, `-p:NuGetAudit=false`.
Повторный запуск дал ожидаемую красную фазу: `EXIT=1`, `Ошибок: 3`, `CS0246` о неопределённых
`CreateInstanceRequest`, `CreateClusterRequest` (дальнейший анализ остановлен каскадными ошибками).
`dotnet test --no-build` на этом шаге не запускался (артефакт не собран).

## Шаг 2 (реализация)

Созданы ровно файлы, указанные в плане (плюс регистрация в `Program.cs`):

| Файл | Содержание |
|---|---|
| `src/DataCluster.S3Worker.App/appsettings.json` | Дефолты `S3Worker:Docker` (`Plain`, `local` → `unix:///var/run/docker.sock`, `Images:OwnS3="owns3:dev"`, `ContourNetwork=""`, `TestLabelKey=""`, `TestLabelValue=""`) и `S3Worker:Api:EnableSeedEndpoint=false`; попадает в `bin/Release/net11.0/appsettings.json` |
| `src/DataCluster.S3Worker.Core/S3WorkerConfig.cs` | `S3WorkerDockerOptions` (включая `TestLabelKey`/`TestLabelValue`), `ClusterConfig`, `CreateClusterRequest`, `CreateInstanceRequest`, `ClusterSecrets`, `ClusterAccessKey`, `NodeResources`, `NodeUsage`, `PlacementSelector`, `ClusterDomainState`, `NodeDomainState`, `PortAllocRecord`, `WorkJournalRecord`, `DomainJson` (каноническая сериализация и толерантный разбор без утечки тела значения в ошибку) |
| `src/DataCluster.S3Worker.Core/DomainValidation.cs` | `ValidateCreate(request, existingConfigItems, specialPair, out statusCode)` → `200/400/409/422`: паттерн `^[a-z][a-z0-9_]{0,62}$`, `platform="owns3"`, 0..9 уникальных инстансов, непустая конъюнкция placement, `cpu` 0.01..64 и `mem`/`disk` 1..65536 GiB (`"<n>Gi"`), `version(config)==0` и единственность `etcd_backup=true` → 409, неполная спец-пара → 422; толерантные `TryParse*` для всех ключей домена; `IsActive` (`state==null` → Active) |
| `src/DataCluster.S3Worker.Core/SettingsRepository.cs` | Обёртка над `SettingsClient` с failover по `EtcdNodes`: `ReadRawAsync`, `ReadDomainAsync()` / `ReadDomainAsync(cluster)`, `ReadConfigsAsync`, `ReadModRevisionAsync`, `WriteBatchAsync`, `WriteObjectsAsync`, `DeleteAsync`; проекция `BuildDomainState` по `["/s3/clusters/", "/s3worker/"]` с сбором `UnknownKeys` и `*Error` на битом JSON, RMW-ревизии `ModRevision`/`Version` сохранены |
| `src/DataCluster.S3Worker.App/Program.cs` | Зарегистрированы `S3WorkerDockerOptions` из `S3Worker:Docker` и `SettingsRepository(channel3, options.EtcdNodes)` |

Доменные типы и сигнатуры соответствуют интерфейсам Tasks 3–6 из плана §4; прямого etcd-клиента
и ссылок `Shared.Etcd`/`IEtcdGateway` нет. Канон `arch/`, `Shared.*`, EtcdNode и прочие файлы
вне скоупа Task 2 не тронуты.

## Шаг 3 (зелёная фаза)

Сборка и тесты — двумя отдельными командами, тесты только с `--no-build`, env-префикс при самой
команде; полный вывод в файлы.

| Проверка | Лог | Факт |
|---|---|---|
| `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo` | `t2-green-build.log` | `EXIT=0`, `Предупреждений: 0`, `Ошибок: 0` |
| `dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~DomainValidationTests\|FullyQualifiedName~SettingsRepositoryTests"` | `t2-green-test.log` | `EXIT=0`, `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12` |
| `grep -c 'EnableSeedEndpoint' src/DataCluster.S3Worker.App/appsettings.json` | `t2-step3-checks.log` | `1`, `EXIT=0` |
| `grep -rn 'Shared.Etcd\|IEtcdGateway' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App` | `t2-step3-checks.log` | пусто, `EXIT=1` |
| `git diff --check` | `t2-step3-checks.log` | `EXIT=0` |

Полная серия `DataCluster.S3Worker.UnitTests` (`t2-full-series.log`): `Failed: 1, Passed: 39,
Skipped: 0, Total: 40`, `EXIT=1`. Единственный отказ — **существующий до Task 2** тест
`ImageHarnessTests.BranchTag_ForCurrentWorktree_IsFeatS3workerStage8`
(`src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs:15`): ожидает
`BranchImageTag.Current == "feat-s3worker-stage-8"`, а ветка worktree — `feat-s3worker-stage-9`.
Файл не входит в список Task 2 и не менялся (по плану `src/tests/BranchImageTag.cs` в границе
«не трогать»); о находке доложено лиду задачи для отдельного решения.

## Правки по первому ревью (N1–N6)

Исправления внесены только в файлы Task 2; `ImageHarnessTests.cs` и файлы вне скоупа не тронуты.

| Пункт | Что исправлено | Файлы |
|---|---|---|
| N1 (Средняя) | В `ValidateCreate` клэйм-проверка `key == ownConfigKey` (409) выполняется до разбора значения по `item.Version != 0`; при `request.EtcdBackup == true` нечитаемый существующий `config` с `Version > 0` не пропускается молча, а даёт 409 с диагностикой (консервативная единственность `etcd_backup=true`). Добавлены случаи с битым JSON по имени заявки и по чужому `config` в `EtcdBackup_Uniqueness409`. | `DomainValidation.cs`, `DomainValidationTests.cs` |
| N2 (Средняя) | `$` заменён на `\z` в `NameRegex` и `GiBRegex`; в `Name_PatternAndLength` добавлен негативный случай `"demo\n"`. | `DomainValidation.cs`, `DomainValidationTests.cs` |
| N3 (Средняя) | Добавлены `PkiError` в `NodeDomainState` и `NodeMutable`; `nodes/<I>/pki` проверяется как JSON-объект (`DecodeAndValidatePki`), при отказе `Pki = null` и фиксируется `PkiError`. Семантика полей сертификата оставлена этапу 10. | `S3WorkerConfig.cs`, `SettingsRepository.cs` |
| N4 (Средняя) | Без увеличения числа `[Fact]` (12): в `ReadWriteDeleteRoundTrip` добавлен неизвестный ключ `/s3/clusters/demo/future` с проверкой `UnknownKeys` (счётчики 13/13); в `ModRevisionTracked` записаны битые JSON в `config`, `secrets`, `endpoints`, `nodes/east1/resources`, `nodes/east1/pki` и проверены `*Error` при сохранении валидного `placement` и остальных ключей. | `SettingsRepositoryTests.cs` |
| N5 (Низкая) | Ссылка в комментарии к `WorkJournalRecord` исправлена на `arch/s3-clusters/08-coordination.md §1`. | `S3WorkerConfig.cs` |
| N6 (NIT) | Фикстура `/s3worker/claims/demo` переведена на канонический формат `{"instance":"instance-a","since_unix":1760156800}` (счётчик ключей 12→13 только за счёт добавленного в N4 неизвестного ключа). | `SettingsRepositoryTests.cs` |

### Повторная проверка после правок

Сборка и тесты — отдельными командами в фоне, тесты только с `--no-build`, полный вывод в файлы.
Зафиксированные `task_id`: сборка `bash-271ef42eb2eb4916`, тесты `bash-ab75420a668f4f2d`,
гигиена `bash-1b6426f2fadb4b14`.

| Проверка | Лог | Факт |
|---|---|---|
| `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:NuGetAudit=false` | `t2-reviewfix-build.log` | `EXIT=0`, `Предупреждений: 0`, `Ошибок: 0` |
| `dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~DomainValidationTests\|FullyQualifiedName~SettingsRepositoryTests"` | `t2-reviewfix-test.log` | `EXIT=0`, `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12` |
| `git diff --check`, `grep -c 'EnableSeedEndpoint'`, `grep -rn 'Shared.Etcd\|IEtcdGateway'`, `git status --short` | `t2-reviewfix-checks.log` | `EXIT=0`, `1`, `EXIT=1` (пусто), правки только в файлах Task 2 и артефакте |

## Итог и непроверенное

**Итог:** замечания N1–N6 первого ревью Task 2 исправлены в пределах 7 файлов Task 2;
`ImageHarnessTests.cs` и прочие файлы вне скоупа не тронуты. Число `[Fact]` сохранено (12),
сборка без предупреждений, все 12 тестов Task 2 зелёные, счётчики 0 Warning(s), 0 Error(s).

**Не проверено:** повторный прогон полной серии `DataCluster.S3Worker.UnitTests` после правок
(ранее красная из-за внескоупового хардкода тега ветки stage-8 в `ImageHarnessTests.cs:15`,
по нему открыт отдельный вопрос лиду); сборка и тесты остальных 7 юнит-серий, Release-сборка
всего решения, `DataCluster.E2ePrepare`, интеграционные серии, живой контур в docker,
`owns3:dev`, Tasks 3–7 не запускались (вне скоупа Task 2). Повторное ревью N1–N6 не проводилось.
