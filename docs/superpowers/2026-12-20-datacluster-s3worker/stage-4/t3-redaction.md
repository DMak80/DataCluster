# Task 3 (трек B): Redaction серверных сертов воркеров в `POST /api/admin-panel/keys`

- Дата: 2026-12-26
- Worktree: `.worktrees/feat-s3worker-stage-4`, HEAD `e8f91bf`
- Основа: план `stage-4/plan.md` Task 3 (строки 297–330), карта файлов §2.1, границы §2.3; канон `arch/etcdnode/09-api-sections.md` §5; спека `spec.md` §5.4, §7, §8
- Файлы задачи:
  - modify: `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` (`TryRedact`)
  - test: `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs`
- Отчёт: этот файл (пишется по мере выполнения)

## Чек-лист шагов

- [x] Шаг 1 (канон до кода): сверить `09-api-sections.md` §5 с префиксом `/workers/api_tls/servers/<type>/<instance>`
- [x] Шаг 2 (TDD красная фаза): 2 новых теста, сборка и тесты ОТДЕЛЬНЫМИ командами (`--no-build`)
- [x] Шаг 3 (минимальная реализация): ветка в `TryRedact` + комментарий по-русски
- [x] Шаг 4 (зелёная фаза): отдельные сборка и тесты, `Failed: 0, Skipped: 0`, `EXIT=0`
- [x] Критерии готовности: `grep -n 'key_pem'`, `git diff --check`, границы файлов

## Шаг 1 — канон до кода

Канон `arch/etcdnode/09-api-sections.md` §5 уже приведён Task 1 к по-контейнерному префиксу (проверено чтением файла на HEAD `e8f91bf` + незакоммиченные правки канона Task 1):

- строка 83: `/workers/api_tls/servers/<type>/<instance>` (все ключи под префиксом `/workers/api_tls/servers/`) → вырезается `key_pem`, остальные поля, включая `cert_pem` и `updated_unix`, сохраняются;
- строки 93–101: не-JSON-объект на обязательном к redaction ключе возвращается как `{"key","error"}` без `value_b64`, `mod_revision`, `version`; текст `error` фиксированный и значения не содержит; правило распространено на `/workers/api_tls/servers/`.

Правка канона в рамках Task 3 не требуется; переходим к коду.

## Шаг 2 — TDD красная фаза

В `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` добавлены 2 теста по плану Task 3 Шаг 2:

1. `Handle_RedactsAllWorkerServerCertKeys_KeepsCertAndUpdatedUnix` — два ключа `/workers/api_tls/servers/s3worker/inst-a` и `.../inst-b`, проверка отсутствия `key_pem`/`W-SECRET-A`/`W-SECRET-B` в `value_b64` и декодированном JSON, сохранение `cert_pem`, `updated_unix` (17/18), `updated_by`, `Error == null`.
2. `Handle_WorkerServerCertBrokenJson_ReturnsErrorItemWithoutValue` — значения `"not-json"` (`inst-b`) и `[1,2]` (`inst-c`), проверка `ValueB64 == null`, `ModRevision == null`, `Version == null`, фиксированного `Error` без значения.

Команды запускались отдельно, с единым env-префиксом из плана §T7 (без `export`), логи — в `/tmp/datacluster-stage4-checks/`:
- job `bash-121a274571314953`: `dotnet build src/DataCluster.slnx -c Release` → `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (`t3-red-build.log`).
- job `bash-298457f48e6843a2`: `dotnet test ... -c Release --no-build --filter "FullyQualifiedName~AdminPanelKeysHandlerTests"` → `Failed: 2, Passed: 9, Skipped: 0, Total: 11`, `EXIT=1` (`t3-red-test.log`).

Причина падения точно по плану: `TryRedact` возвращает `forbidden=null` для `/workers/api_tls/servers/s3worker/inst-a`, поэтому `key_pem` остаётся в `value_b64` (`Did not expect string "{"cert_pem":"W-CERT-A","key_pem":"W-SECRET-A",...}" to contain "W-SECRET-A"`), а не-JSON возвращается как raw base64 (`Expected ...item.ValueB64 to be <null>, but found "Im5vdC1qc29uIg=="`) вместо `error`. Красная фаза подтверждена.

## Шаг 3 — минимальная реализация

В `AdminPanelKeysHandler.TryRedact` добавлена ровно одна ветка до `default` (литерал для независимости трека B от трека A):

```csharp
            var k when k.StartsWith("/workers/api_tls/servers/", StringComparison.Ordinal)
                => new[] { "key_pem" },
```

Поясняющий комментарий `TryRedact` дополнен упоминанием по-контейнерных ключей `/workers/api_tls/servers/<type>/<instance>` (по-русски). Существующий механизм `JsonDocument.Parse` + проверка `ValueKind == Object` + фиксированный `error = "value is not a JSON object; redaction required"` переиспользован без изменений; `cert_pem` и `updated_unix` сохраняются; закрытый ключ не утёкёт ни при каком суффиксе под префиксом. P/Invoke нет, сигнатура `HandleAsync` не менялась.

## Шаг 4 — зелёная фаза

Команды запускались отдельно, с тем же env-префиксом, логи — в `/tmp/datacluster-stage4-checks/`:
- job `bash-54f92155e31f4943`: `dotnet build src/DataCluster.slnx -c Release` → `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (`t3-green-build.log`).
- job `bash-a382367308534963`: `dotnet test ... -c Release --no-build --filter "FullyQualifiedName~AdminPanelKeysHandlerTests"` → `Passed: 11, Failed: 0, Skipped: 0, Total: 11`, `EXIT=0` (`t3-green-test.log`).

Все 9 ранее существующих тестов `AdminPanelKeysHandlerTests` и оба новых теста проходят.

## Критерии готовности и гейты

- job `bash-760b41b9b2554e55` (`t3-gates.log`):
  - `grep -n 'key_pem' src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` → строки 103, 105 (комментарий), 112 (`EtcdDomainKeys.CertKey`), 115 (`clients/`), 117 (`/workers/api_tls/servers/`).
  - `git diff --check` → чисто (`GIT_DIFF_CHECK_EXIT=0`), `EXIT=0`.
  - `git diff --stat` по двум файлам задачи: `AdminPanelKeysHandler.cs` 9 +/-, `AdminPanelKeysHandlerTests.cs` 64 +.
  - В `git status --short` из кода изменены только два файла задачи; прочие модификации `arch/etcdnode/**` — незакоммиченный канон Task 1, `?? src/tests/.../Docker/WorkerContainerListerTests.cs` — параллельный трек A (не трогался).
- Сборка и тесты — отдельными командами, тесты только с `--no-build`; скипов нет; таймауты/бюджеты не менялись; P/Invoke нет; `TreatWarningsAsErrors=true`, предупреждений 0.

## Что осталось непроверенным

- Полный гейт EtcdNode из трёх серий (все юнит-проекты, `DataCluster.E2ePrepare`, интеграционные серии) этим заданием не запускался — Task 3 ограничена filtered-юнитами `AdminPanelKeysHandlerTests` и Release-сборкой решения; общие гейты этапа 4 проводятся отдельно (T7).
- Интеграционные прогоны с реальным etcd/панелью и живой маршрут `POST /api/admin-panel/keys` для префикса `/workers/api_tls/servers/` в рамках Task 3 не проверялись (покрытие интеграций — Task 6).
- Ревью кода задачи не запускалось (проводится лидом этапа после приёмки задачи).

## Полные логи команд из `/tmp/datacluster-stage4-checks/`

Все логи ниже приведены полностью, дословно из файлов, без обрезки.

### `t3-env-probe.log` (job `bash-3530fdc2206e4f69`)

```text
=== ls /tmp/datacluster-stage4-checks ===
total 680
drwxr-xr-x@   52 demakaev  wheel    1664 Dec 26 13:59 .
drwxrwxrwt  7180 root      wheel  229760 Dec 26 13:59 ..
-rw-------@    1 demakaev  wheel     205 Dec 23 22:36 NuGet.offline.config
-rw-r--r--@    1 demakaev  wheel     835 Dec 23 22:44 added-volumes-inspect.log
drwxr-xr-x@    4 demakaev  wheel     128 Dec 23 22:38 docker-config
-rw-r--r--@    1 demakaev  wheel    3070 Dec 23 22:35 gate-1-boundaries.log
-rw-r--r--@    1 demakaev  wheel    2610 Dec 23 22:35 gate-2-oldroutes.log
-rw-r--r--@    1 demakaev  wheel    6849 Dec 23 22:35 gate-3-sections.log
-rw-r--r--@    1 demakaev  wheel   18791 Dec 23 22:44 gate-8-cleanup.log
-rw-r--r--@    1 demakaev  wheel    3422 Dec 23 22:45 gate-9-10-final.log
-rw-r--r--@    1 demakaev  wheel    8657 Dec 23 22:36 gate-build-release.log
-rw-r--r--@    1 demakaev  wheel      50 Dec 23 22:36 gate-build.time
-rw-r--r--@    1 demakaev  wheel    1301 Dec 23 22:35 gate-diffcheck.log
-rw-r--r--@    1 demakaev  wheel    1626 Dec 23 22:39 gate-e2eprepare.log
-rw-r--r--@    1 demakaev  wheel      50 Dec 23 22:39 gate-e2eprepare.time
-rw-r--r--@    1 demakaev  wheel     452 Dec 23 22:44 gate-integration-etcdnode.log
-rw-r--r--@    1 demakaev  wheel     432 Dec 23 22:37 gate-unit-DataCluster.AdminPanel.UnitTests.log
-rw-r--r--@    1 demakaev  wheel     427 Dec 23 22:37 gate-unit-DataCluster.EtcdNode.UnitTests.log
-rw-r--r--@    1 demakaev  wheel     435 Dec 23 22:37 gate-unit-DataCluster.Shared.Core.UnitTests.log
-rw-r--r--@    1 demakaev  wheel     441 Dec 23 22:37 gate-unit-DataCluster.Shared.Docker.UnitTests.log
-rw-r--r--@    1 demakaev  wheel     438 Dec 23 22:36 gate-unit-DataCluster.Shared.Etcd.UnitTests.log
-rw-r--r--@    1 demakaev  wheel     447 Dec 23 22:37 gate-unit-DataCluster.Shared.Metrics.UnitTests.log
-rw-r--r--@    1 demakaev  wheel     439 Dec 23 22:38 gate-unit-DataCluster.StartupPanel.UnitTests.log
-rw-r--r--@    1 demakaev  wheel   22452 Dec 23 22:39 integration-pre-state.log
-rw-r--r--@    1 demakaev  wheel       5 Dec 23 22:44 integration.done
-rw-r--r--@    1 demakaev  wheel      24 Dec 23 22:44 integration.end
-rw-r--r--@    1 demakaev  wheel       2 Dec 23 22:44 integration.exit
-rw-r--r--@    1 demakaev  wheel       0 Dec 23 22:39 integration.nohup.out
-rw-r--r--@    1 demakaev  wheel       6 Dec 23 22:39 integration.pid
-rw-r--r--@    1 demakaev  wheel      26 Dec 23 22:39 integration.start
drwxr-xr-x@    3 demakaev  wheel      96 Dec 23 22:31 nuget-http-cache
drwxr-xr-x@    2 demakaev  wheel      64 Dec 23 22:15 nuget-plugins-cache
drwxr-xr-x@    3 demakaev  wheel      96 Dec 23 22:15 nuget-scratch
-rw-r--r--@    1 demakaev  wheel      67 Dec 23 22:45 owns3-image.log
-rw-r--r--@    1 demakaev  wheel    2364 Dec 23 22:46 plan-budget-refs.txt
-rw-r--r--@    1 demakaev  wheel   15656 Dec 23 22:34 plan-extract.txt
-rw-r--r--@    1 demakaev  wheel    5778 Dec 23 22:34 pre-analysis.txt
-rw-r--r--@    1 demakaev  wheel    9713 Dec 23 22:34 pre-analysis2.txt
-rw-r--r--@    1 demakaev  wheel   26437 Dec 23 22:34 prev-logs.txt
-rw-r--r--@    1 demakaev  wheel     172 Dec 23 22:45 recent-volumes.log
-rwx--x--x@    1 demakaev  wheel     981 Dec 23 22:39 run-integration.sh
-rw-r--r--@    1 demakaev  wheel    2368 Dec 23 22:34 setup.txt
-rw-r--r--@    1 demakaev  wheel    1021 Dec 26 13:48 t1-artifact-check.log
-rw-r--r--@    1 demakaev  wheel   44367 Dec 26 13:47 t1-canon-diff.log
-rw-r--r--@    1 demakaev  wheel      18 Dec 26 13:47 t1-canon-embed.log
-rw-r--r--@    1 demakaev  wheel    1154 Dec 26 13:47 t1-canon-extra.log
-rw-r--r--@    1 demakaev  wheel      31 Dec 26 13:47 t1-canon-green.log
-rw-r--r--@    1 demakaev  wheel    2747 Dec 26 13:44 t1-canon-red.log
-rw-r--r--@    1 demakaev  wheel      42 Dec 26 13:59 t3-env-probe.log
-rw-r--r--@    1 demakaev  wheel    1739 Dec 23 22:38 verify-unit-summary.log
-rw-r--r--@    1 demakaev  wheel   15423 Dec 23 22:44 volumes-post.txt
-rw-r--r--@    1 demakaev  wheel   15293 Dec 23 22:44 volumes-pre.txt
=== git status ===
 M arch/etcdnode/00-etcd-contract.md
 M arch/etcdnode/07-api.md
 M arch/etcdnode/08-operability.md
 M arch/etcdnode/09-api-sections.md
 M arch/etcdnode/11-workers.md
 M arch/etcdnode/12-worker-coordination.md
 M arch/etcdnode/processes/enums.md
 M arch/etcdnode/processes/f-api-tls.md
 M arch/etcdnode/processes/k-worker-server-cert.md
?? docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/
=== git log -1 ===
e8f91bf Спека: маршрутизацию выпуска серта к лидеру etcd выполняет агент EtcdNode, не воркер
=== env prefix clue ===
EXIT=0
```

### `t3-red-build.log` (job `bash-121a274571314953`)

```text
  Определение проектов для восстановления...
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/DataCluster.E2ePrepare.csproj (за 57 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/DataCluster.Shared.Tls.csproj (за 57 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/DataCluster.Shared.Core.csproj (за 590 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/DataCluster.Shared.Metrics.csproj (за 591 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/DataCluster.Shared.Etcd.csproj (за 590 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/DataCluster.AdminPanel.Core.csproj (за 547 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/DataCluster.Shared.Docker.csproj (за 590 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/DataCluster.StartupPanel.Core.csproj (за 590 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj (за 590 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj (за 590 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/DataCluster.StartupPanel.Api.csproj (за 590 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/DataCluster.EtcdNode.Core.csproj (за 590 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj (за 591 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj (за 582 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj (за 582 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj (за 660 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj (за 62 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj (за 659 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj (за 660 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj (за 660 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj (за 660 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj (за 63 мс).
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:10.83
EXIT=0
```

### `t3-red-test.log` (job `bash-298457f48e6843a2`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.
[xUnit.net 00:00:00.80]     DataCluster.EtcdNode.UnitTests.App.AdminPanelKeysHandlerTests.Handle_WorkerServerCertBrokenJson_ReturnsErrorItemWithoutValue [FAIL]
[xUnit.net 00:00:00.81]     DataCluster.EtcdNode.UnitTests.App.AdminPanelKeysHandlerTests.Handle_RedactsAllWorkerServerCertKeys_KeepsCertAndUpdatedUnix [FAIL]
  Failed DataCluster.EtcdNode.UnitTests.App.AdminPanelKeysHandlerTests.Handle_WorkerServerCertBrokenJson_ReturnsErrorItemWithoutValue [38 ms]
  Error Message:
   Expected var item in result.Value.Items){item.ValueB64 to be <null>, but found "Im5vdC1qc29uIg==".
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.ReferenceTypeAssertions`2.BeNull(String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.App.AdminPanelKeysHandlerTests.Handle_WorkerServerCertBrokenJson_ReturnsErrorItemWithoutValue() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs:line 314
--- End of stack trace from previous location ---
  Failed DataCluster.EtcdNode.UnitTests.App.AdminPanelKeysHandlerTests.Handle_RedactsAllWorkerServerCertKeys_KeepsCertAndUpdatedUnix [1 ms]
  Error Message:
   Did not expect string "{"cert_pem":"W-CERT-A","key_pem":"W-SECRET-A","updated_unix":17,"updated_by":"etcdnode"}" to contain "W-SECRET-A".
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.StringAssertions`1.NotContain(String unexpected, String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.UnitTests.App.AdminPanelKeysHandlerTests.Handle_RedactsAllWorkerServerCertKeys_KeepsCertAndUpdatedUnix() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs:line 290
--- End of stack trace from previous location ---

Failed!  - Failed:     2, Passed:     9, Skipped:     0, Total:    11, Duration: 105 ms - DataCluster.EtcdNode.UnitTests.dll (net11.0)
EXIT=1
```

### `t3-green-build.log` (job `bash-54f92155e31f4943`)

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:03.23
EXIT=0
```

### `t3-green-test.log` (job `bash-a382367308534963`)

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:    11, Skipped:     0, Total:    11, Duration: 71 ms - DataCluster.EtcdNode.UnitTests.dll (net11.0)
EXIT=0
```

### `t3-gates.log` (job `bash-760b41b9b2554e55`)

```text
=== grep -n 'key_pem' AdminPanelKeysHandler.cs ===
103:    // key_pem/client_ca_key_pem; чужой клиентский серт — key_pem; по-контейнерные
105:    // key_pem; свой серт панели (clients/adminpanel) не редактируется. Несекретное
112:            EtcdDomainKeys.CertKey => new[] { "key_pem", "client_ca_key_pem" },
115:                => new[] { "key_pem" },
117:                => new[] { "key_pem" },
=== git diff --check ===
GIT_DIFF_CHECK_EXIT=0
=== git status --short ===
 M arch/etcdnode/00-etcd-contract.md
 M arch/etcdnode/07-api.md
 M arch/etcdnode/08-operability.md
 M arch/etcdnode/09-api-sections.md
 M arch/etcdnode/11-workers.md
 M arch/etcdnode/12-worker-coordination.md
 M arch/etcdnode/processes/enums.md
 M arch/etcdnode/processes/f-api-tls.md
 M arch/etcdnode/processes/k-worker-server-cert.md
 M src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs
 M src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs
?? docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/
?? src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs
=== git diff --stat for two files ===
 .../Api/Operations/AdminPanelKeysHandler.cs        |  9 ++-
 .../App/AdminPanelKeysHandlerTests.cs              | 64 ++++++++++++++++++++++
 2 files changed, 70 insertions(+), 3 deletions(-)
EXIT=0
```
