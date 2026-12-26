# Task 6 (трек D): интеграционные тесты по-контейнерного issuance, mTLS и redaction — отчёт

**Дата:** 2026-12-26
**Worktree:** `.worktrees/feat-s3worker-stage-4`, HEAD базы: `e8f91bf`
**Файлы задачи:**
- create: `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerServerCertEndpointTests.cs`
- create: `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/WorkerServerCertLiveTests.cs`
- отчёт: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/t6-integration.md`

**Итог:** 6 новых интеграционных сценариев (4 WAF+etcd, 2 живой mTLS-агент): красная фаза `Failed: 1, Passed: 5, Skipped: 0, Total: 6` (ровно предписанный планом дефект конфигурации WAF — 503 не-лидера), зелёная фаза `Passed: 6, Failed: 0, Skipped: 0, Total: 6`, `EXIT=0`; Release-сборка решения `Предупреждений: 0, Ошибок: 0`; телеметрия снята, ассерт чистоты own-only пройден, скипов и флаков нет.

## Чек-лист шагов

- [x] 0. Прочитать обязательные документы, спеку/черновик, канон, код Tasks 1–5 и фикстуры
- [x] 1. Каркас отчёта записан до дорогих действий
- [x] 2. Написать оба файла тестов (красная фаза: без `isLeader: () => true` в decorate)
- [x] 3. Красная фаза: сборка и тест отдельными командами, полные логи
- [x] 4. Зелёная фаза: добавить `isLeader: () => true` в decorate, сборка и тест отдельными командами, полные логи
- [x] 5. Критерии готовности, телеметрия и зачистка
- [x] 6. Что осталось непроверенным
- [x] 7. Правки по ревью `review-t6.md` (3 пункта), повторная сборка/тесты/гейты

## 1. Прочитанные материалы и отправная точка

- Обязательные правила: `AGENTS.base.md` (А1–А5), `TASKS.md`, `REVIEW.md`, `TESTS.md` §1–§5, worktree `AGENTS.md`.
- Спека `spec.md` (HEAD `e8f91bf`) §1–§5, §7, §8 и `draft.md`; канон `arch/etcdnode/07-api.md` §2, `09-api-sections.md` §5, `processes/k-worker-server-cert.md` (Task 1 принят).
- План `stage-4/plan.md`: Task 6 (504–619), карта файлов §2.1, гейты §4, границы §2.3.
- Реализация Tasks 1–5: `WorkerServerCertIssuer.cs`, `WorkerContainerLister.cs`, `ApiTlsJson.cs`, `ApiTlsValidator.cs`, `WorkerServerCertHandler.cs`, `ApiModule.cs`, `AdminPanelKeysHandler.cs`, `Program.cs`.
- Фикстуры: `EtcdNodeApiFactory.cs`, `EtcdApiTests.cs`, `EtcdNodeServicesEnvironment.cs`, `ApiTlsLiveTests.cs`, `TestPki.cs`, `TlsChain.cs`, `MtlsApiTests.cs`, `AdminPanelKeysEndpointTests.cs`.
- Docker: `docker version` → `29.10.2`, `EXIT=0`; сокет `/Users/demakaev/.docker/run/docker.sock` (`/var/run/docker.sock` — симлинк).
- Env-префикс **при каждой команде** (не `export`): `NUGET_PACKAGES=/tmp/datacluster-stage4-checks/nuget-packages NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage4-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage4-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage4-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.
- Запрещённые файлы не трогались: `EtcdNodeApiFactory.cs`, `EtcdApiFixture`, `EtcdNodeServicesEnvironment.cs`, `Program.cs`, `ApiModule.cs`, любой production-код, `arch/**`, `spec.md`, `AGENTS.md`, `Directory.Packages.props`, `memory.md`. Модификации в `git status --porcelain` относятся к карте Tasks 1–6 (`plan.md:58–85`) и каталогу `docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/`; из Task 6 добавлены только два новых тестовых файла. Побочная правка `src/DataCluster.AdminPanel.Api/wwwroot/index.html` от `DataCluster.E2ePrepare` (пересборка SPA) откачена `git checkout --`, полный список `git status --porcelain` сверяется гейтом с картой Tasks 1–6, а не только `??`-файлы.

## 2. Красная фаза (TDD)

Оба файла записаны **без** перерегистрации `WorkerServerCertHandler` с `isLeader: () => true`: `CreateFactory` подменяет только `WorkerServerCertIssuer` списком `WorkerContainerInfo` конкретного сценария, оставляя production-обработчик с `isLeader = ClaimStore.IsLeader` (в WAF-хосте всегда `false`, т. к. `IHostedService` удалены).

- Первый прогон сборки (`bash-ca2d2895693e42f2`): `CS0738` в `LeaderUrlRewritingGateway.MemberPromoteAsync` — неверный тип возврата `Task<Result<EtcdMember>>` вместо `Task<Result>`; исправлено в файле теста.
- Второй прогон сборки (`bash-0995e989f0c245ac`): `CS9105` (primary constructor `env` в static-методах), `CS0117` (`SslServerAuthenticationOptions.ClientCertificateValidationCallback` — валидатор клиентского серта передаётся в конструктор `SslStream`), `xUnit1051` (`Task.Run` без токена); исправлено в файле теста.
- Третий прогон сборки (`bash-42c2176a496d4428`): `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (`t6-red-build.log`).
- Первый прогон тестов (`bash-ba849be13bec4104`): `Failed: 3, Passed: 3, Skipped: 0, Total: 6`, `EXIT=1` (`t6-red-test.log` до обновления образа):
  - `Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent` → `Expected: OK, Actual: ServiceUnavailable` (`503`, `detail: "генерацию выполняет только лидер под /etcd/leader"`) — **ожидаемая красная причина по плану `plan.md:575`**;
  - `Post_WithoutClientCaKey_Returns503_AndLeavesKeysAbsent` → `Passed` по той же причине (503 не-лидера, не `CA_MISSING`) — **ожидаемо по плану**;
  - `Keys_RedactsAllWorkerServerCertKeys_AndBrokenJson`, `PostAndGet_UnknownType404_GetMissingKeyGeneratedFalse` → `Passed`;
  - `Live_PanelPost_SeparateCertsChainToMainCa_AndNoCaKeyLeak` и `Live_ChildServerCert_AcceptsExistingPanelClientCert_OverMtls` → `Expected: 503, Actual: 404` на `/api/admin-panel/workers/s3worker/server-cert`: локальный образ `datacluster/etcdnode:dev` собран до Tasks 4–5 и не содержит новых маршрутов. Причина инфраструктурная, не дефект тестов/кода; по гейту §4.1 требуется `DataCluster.E2ePrepare` на свежем Release перед интеграционной серией.

**Обход инфраструктуры через `/tmp` (без правок репозитория):** `dotnet publish -r linux-arm64 --self-contained` в `DataCluster.E2ePrepare` падал с `Access to the path '.../microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0' is denied` (`~/.nuget/packages` недоступен на запись). Создан `/tmp/datacluster-stage4-checks/nuget-packages` (672 каталога пакетов с симлинками на 2751 существующую версию, сами каталоги реальные для записи новых версий), `NUGET_PACKAGES` добавлен к env-префиксу. `DataCluster.E2ePrepare` (`bash-f470bc2f48444c1d`, `t6-e2e-prepare.log`): 3 образа (`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`) пересобраны с `[PHASE]` и таймингом за 42 с, `EXIT=0`, без пуша в registry; образ пробы уже присутствовал.

Повтор красной фазы после обновления образа (`bash-ed29be2e51fa4ffd`, `t6-red-test.log`): **`Failed: 1, Passed: 5, Skipped: 0, Total: 6`, `EXIT=1`** — ровно предписанный планом результат: падает только `Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent` с `Expected: OK, Actual: 503` (`{"title":"Worker server certificate unavailable","detail":"генерацию выполняет только лидер под /etcd/leader"}`), а `Post_WithoutClientCaKey_Returns503_AndLeavesKeysAbsent` проходит по той же причине (503 не-лидера, не `CA_MISSING`); оба живых сценария 5/6 зелёные на свежем образе.

## 3. Реализация (зелёная правка тестов)

В `WorkerServerCertEndpointTests.CreateFactory` добавлены ровно две строки по `plan.md:515–527` / `plan.md:608`:
```csharp
services.RemoveAll<WorkerServerCertHandler>();
services.AddSingleton<WorkerServerCertHandler>(sp => new WorkerServerCertHandler(
    sp.GetRequiredService<WorkerServerCertIssuer>(),
    isLeader: () => true, ["etcdnode", "s3worker"]));
```
Ни production-код, ни фикстуры, ни budgets не менялись.

В ходе телеметрической проверки живых сценариев найден и исправлен дефект собственного тестового хелпера: `ProcessStartInfo("docker", args)` получал `args` с повторным префиксом `docker ` (`docker docker logs ...` → exit 125), из-за чего файлы телеметрии своего контейнера и ассерт отсутствия контейнера не срабатывали честно. Исправлено: префикс убран, stdout/stderr читаются параллельно, `AssertContainerAbsentAsync` теперь реально проверяет `docker inspect <name>`.

## 4. Зелёная фаза: сборка и тесты

- Release-сборка решения (`bash-d54856003fbb46f3` → финальная `bash-2ac4d0ecf6f440c2`, `t6-green-build.log`): `Предупреждений: 0, Ошибок: 0`, `EXIT=0`.
- Полная интеграционная серия (`bash-6f2228b87c04458a`, `t6-full-suite.log`, 4 м 32 с, мониторинг каждые ≤30 с по логам и `docker ps`): `Failed: 3, Passed: 99, Skipped: 0, Total: 102`. Все 6 сценариев Task 6 прошли. Три фейла **вне области задачи** — `StopRepairLiveTests.StopManaged_FullReplacement_NewMemberAndContainer_OldDeleted`, `SingleLeaderTests.StopApi_ExternalNode_Returns202_StopsContainer_NoAutoRestart`, `SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim`: фикстура `EtcdNodeLiveLeaderEnvironment.InitializeAsync` (`EtcdNodeLiveLeaderEnvironment.cs:219`) отказала из-за чужого контура `etcd-node-8e52-*` (контейнеры + 6 томов) на docker-хосте, поднятого параллельно внешним прогоном. По правилу «фейлы вне области — отдельная задача» не разбирались и не перезапускались; сведения зафиксированы для лида.
- Финальный зелёный прогон 6 сценариев Task 6 (`bash-436ac3e065be47c4`, `t6-green-test.log`): **`Passed: 6, Failed: 0, Skipped: 0, Total: 6`, `EXIT=0`**, Duration 8 s.
- Дополнительная проверка телеметрии (`bash-04a9b5d9d97446e4`, `t6-live-telemetry-check.log`): `Passed: 1, Failed: 0, Skipped: 0, Total: 1`, `EXIT=0`; после исправления хелпера — `t6-<guid>.log` и `t6-<guid>.inspect.json` для обоих GUID-контейнеров записаны (`t6-0a1377de8ae2.*`, `t6-e89c7f3584b6.*`).

## 5. Критерии готовности

| Критерий (`plan.md:615`, §4.3) | Факт | Доказательство |
|---|---|---|
| 6 сценариев зелёные | `Passed: 6, Failed: 0, Skipped: 0`, `EXIT=0` | `t6-green-test.log` |
| Release-сборка `0 warning / 0 error` | `Предупреждений: 0, Ошибок: 0` | `t6-green-build.log` |
| Каждый сценарий удаляет только созданные им ключи/контейнеры/сокеты | WAF: точный `DeleteAsync` ключей экземпляров + восстановление главного ключа в `finally`; live: точный ключ `/workers/api_tls/servers/s3worker/<guid>`, `container.DisposeAsync()`, закрытие `SslStream`/`TcpClient`/`TcpListener` в `finally`; сеть фикстуры не трогается | код обоих файлов; `t6-gates.log` (own docker objects = 0) |
| В логах нет PEM/закрытых ключей | автопроверки `NotContain("PRIVATE KEY")`, `NotContain("BEGIN CERTIFICATE")`, `NotContain(caPem)`, отсутствие `client_ca_key_pem` в записях экземпляров; `t6-*.log` не содержат PEM | код тестов, `t6-green-test.log` |
| `git diff --check` чист | `GIT_DIFF_CHECK_EXIT=0` | `t6-gates.log` |
| Скипов и P/Invoke нет | обе проверки `EMPTY` | `t6-gates.log` |
| `git status --porcelain` — только файлы карты Tasks 1–6 + `stage-4/` | полная сверка всех строк статуса (включая ` M`), побочная правка `wwwroot/index.html` откачена | `t6-gates.log` (`STATUS_GATE=OK`), §9 |
| Телеметрия и зачистка | см. §6 | `t6-gates.log`, `t6-e2e-prepare.log` |

## 6. Телеметрия и зачистка

- Наблюдение: после старта каждой команды проверка лога в течение ≤15 с, далее каждые ≤30 с (`job_output` с `wait` ≤ 30 с), по логам и `docker ps` признаков зависания нет; полная серия 4 м 32 с — близко к порогу 5 мин, без увеличения таймаутов и без остановки тестов.
- Телеметрия живых сценариев: до удаления своего контейнера снимаются `docker logs --tail 20000 <name>` и `docker inspect <name>` в `/tmp/datacluster-stage4-checks/t6-<guid>.{log,inspect.json}`; фикстура `EtcdNodeServicesEnvironment` снимает логи/inspect всех контейнеров контура в `/tmp/datacluster-etcdn-services-<RunTag>/` ДО удаления (`94ccca77`, `f1596da4`, `dee1d591` для прогонов Task 6).
- `[PHASE]` и тайминг: `t6-e2e-prepare.log` (42 с, 3 образа, без пуша в registry).
- Зачистка после КАЖДОЙ серии: финальная строка прогона дождалась, затем own-only ассерт `docker ps -a --filter name=etcdn-svc`, `volume ls --filter name=etcdn-svc`, `network ls --filter name=etcdn-svc` → `containers=0 volumes=0 networks=0`; ассерты фикстуры `AssertDockerPrefixCleanAsync` и `AssertEtcdPrefixesEmptyAsync` отработали внутри прогонов. Чужой контур `8e52` (adminpanel/startup-panel/etcd-node-8e52-*) не трогался.
- budgets и таймауты не менялись; перезапуск упавших тестов для диагностики не производился (единственный повтор красной фазы — после устранения инфраструктурной причины 404 пересборкой образа, зафиксирован выше; 3 фейла вне области не перезапускались).

## 7. Что осталось непроверенным

- Полная интеграционная серия `DataCluster.EtcdNode.IntegrationTests` на текущем хосте не зелёная целиком: 3 фейла фикстуры `etcdnode-live-leader-env` из-за чужого контура `etcd-node-8e52-*` (вне области Task 6). Для гейта Task 7 лиду требуется остановить/зачистить чужой контур `8e52` и повторить полную серию.
- Маршрут `POST /api/s3worker/server-cert` в этапе 4 не добавляется (этап 5): выдача `IssueForWorkerAsync` проверена в сценарии 5 напрямую на экземпляре ядра с `LeaderUrlRewritingGateway`, а не через HTTP-маршрут воркера.
- Не проверялись: метрики `admin-post/get-worker-server-cert` на живом `/metrics`-скрейпе (покрыты юнитами Task 5), реальный воркер `s3worker` (этапы 5–6), simultaneous competition нескольких агентов за `/etcd/leader` при панельном POST (покрыто ретраем по 3 узлам и юнитами Task 2), CN-авторизация `adminpanel` в Kestrel-юнитах (живая грань проверена сценариями 5/6).

## 8. Полные логи команд из `/tmp/datacluster-stage4-checks/`

Все логи ниже приведены полностью, дословно из файлов, без обрезки.

### `t6-red-build.log`

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:00.73
EXIT=0
```

### `t6-red-test.log`

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.
[xUnit.net 00:00:03.21]     DataCluster.EtcdNode.IntegrationTests.Api.WorkerServerCertEndpointTests.Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent [FAIL]
  Failed DataCluster.EtcdNode.IntegrationTests.Api.WorkerServerCertEndpointTests.Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent [215 ms]
  Error Message:
   Expected first.StatusCode to be HttpStatusCode.OK {value: 200} because {"type":"https://tools.ietf.org/html/rfc9110#section-15.6.4","title":"Worker server certificate unavailable","status":503,"detail":"генерацию выполняет только лидер под /etcd/leader"}, but found HttpStatusCode.ServiceUnavailable {value: 503}.
  Stack Trace:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.TestFrameworkProvider.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(Func`1 failReasonFunc)
   at FluentAssertions.Execution.AssertionScope.FailWith(String message, Object[] args)
   at FluentAssertions.Primitives.EnumAssertions`2.Be(TEnum expected, String because, Object[] becauseArgs)
   at DataCluster.EtcdNode.IntegrationTests.Api.WorkerServerCertEndpointTests.Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerServerCertEndpointTests.cs:line 122
   at DataCluster.EtcdNode.IntegrationTests.Api.WorkerServerCertEndpointTests.Post_GeneratesSeparateChildCertPerContainer_GetReportsGenerated_RepeatIsIdempotent()
--- End of stack trace from previous location ---

Failed!  - Failed:     1, Passed:     5, Skipped:     0, Total:     6, Duration: 8 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)
EXIT=1
```

### `t6-prepare-build.log`

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:01.00
EXIT=0
```

### `t6-e2e-prepare.log`

```text
[PHASE] e2e-prepare: building static assets (publish + docker image)…
11:56:49 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: dotnet publish EtcdNode.App self-contained linux-arm64 (host)…
11:56:57 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: publish ready in 8 s — docker build (context root)…
11:57:02 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: ready in 5 s
11:57:02 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: dotnet publish StartupPanel.Api self-contained linux-arm64 (host)…
11:57:07 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: publish ready in 5 s — docker build (context root)…
11:57:12 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: ready in 5 s
11:57:12 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: npm ci (host)…
11:57:14 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: npm ci ready in 2 s — npm run build (host)…
11:57:15 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: SPA build ready in 1 s — dotnet publish (host)…
11:57:21 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: publish ready in 6 s — docker build (context root)…
11:57:30 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: ready in 9 s
11:57:30 [PHASE] e2e-static: service probe image 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21: docker image inspect…
11:57:30 [PHASE] e2e-static: service probe image 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21: already present in 0 s
[PHASE] e2e-prepare: done in 42 s — tests can be run
EXIT=0
```

### `t6-green-build.log`

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:01.31
EXIT=0
```

### `t6-full-suite.log`

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.
[xUnit.net 00:04:32.77]     DataCluster.EtcdNode.IntegrationTests.Supervision.StopRepairLiveTests.StopManaged_FullReplacement_NewMemberAndContainer_OldDeleted [FAIL]
[xUnit.net 00:04:32.77]     DataCluster.EtcdNode.IntegrationTests.SingleLeaderTests.StopApi_ExternalNode_Returns202_StopsContainer_NoAutoRestart [FAIL]
[xUnit.net 00:04:32.77]     DataCluster.EtcdNode.IntegrationTests.SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim [FAIL]
[xUnit.net 00:04:32.79]     [Test Collection Cleanup Failure (etcdnode-live-leader-env)] Xunit.Sdk.TestPipelineException
  Failed DataCluster.EtcdNode.IntegrationTests.Supervision.StopRepairLiveTests.StopManaged_FullReplacement_NewMemberAndContainer_OldDeleted [1 ms]
  Error Message:
   Collection fixture type 'DataCluster.EtcdNode.IntegrationTests.EtcdNodeLiveLeaderEnvironment' threw in InitializeAsync
---- System.InvalidOperationException : foreign etcd-node-* objects exist on the docker host — stop the foreign contour or clean it manually before running live-leader tests; containers=[etcd-node-8e52-abeb2ca63a27b5ba,etcd-node-8e52-4e831b7e711592df,etcd-node-8e52-f39dbcca2221b955] volumes=[etcd-node-8e52-4e831b7e711592df-data,etcd-node-8e52-4e831b7e711592df-snapshots,etcd-node-8e52-abeb2ca63a27b5ba-data,etcd-node-8e52-abeb2ca63a27b5ba-snapshots,etcd-node-8e52-f39dbcca2221b955-data,etcd-node-8e52-f39dbcca2221b955-snapshots]
  Stack Trace:
  
----- Inner Stack Trace -----
   at DataCluster.EtcdNode.IntegrationTests.EtcdNodeLiveLeaderEnvironment.InitializeAsync() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs:line 219
  Failed DataCluster.EtcdNode.IntegrationTests.SingleLeaderTests.StopApi_ExternalNode_Returns202_StopsContainer_NoAutoRestart [1 ms]
  Error Message:
   Collection fixture type 'DataCluster.EtcdNode.IntegrationTests.EtcdNodeLiveLeaderEnvironment' threw in InitializeAsync
---- System.InvalidOperationException : foreign etcd-node-* objects exist on the docker host — stop the foreign contour or clean it manually before running live-leader tests; containers=[etcd-node-8e52-abeb2ca63a27b5ba,etcd-node-8e52-4e831b7e711592df,etcd-node-8e52-f39dbcca2221b955] volumes=[etcd-node-8e52-4e831b7e711592df-data,etcd-node-8e52-4e831b7e711592df-snapshots,etcd-node-8e52-abeb2ca63a27b5ba-data,etcd-node-8e52-abeb2ca63a27b5ba-snapshots,etcd-node-8e52-f39dbcca2221b955-data,etcd-node-8e52-f39dbcca2221b955-snapshots]
  Stack Trace:
  
----- Inner Stack Trace -----
   at DataCluster.EtcdNode.IntegrationTests.EtcdNodeLiveLeaderEnvironment.InitializeAsync() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs:line 219
  Failed DataCluster.EtcdNode.IntegrationTests.SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim [1 ms]
  Error Message:
   Collection fixture type 'DataCluster.EtcdNode.IntegrationTests.EtcdNodeLiveLeaderEnvironment' threw in InitializeAsync
---- System.InvalidOperationException : foreign etcd-node-* objects exist on the docker host — stop the foreign contour or clean it manually before running live-leader tests; containers=[etcd-node-8e52-abeb2ca63a27b5ba,etcd-node-8e52-4e831b7e711592df,etcd-node-8e52-f39dbcca2221b955] volumes=[etcd-node-8e52-4e831b7e711592df-data,etcd-node-8e52-4e831b7e711592df-snapshots,etcd-node-8e52-abeb2ca63a27b5ba-data,etcd-node-8e52-abeb2ca63a27b5ba-snapshots,etcd-node-8e52-f39dbcca2221b955-data,etcd-node-8e52-f39dbcca2221b955-snapshots]
  Stack Trace:
  
----- Inner Stack Trace -----
   at DataCluster.EtcdNode.IntegrationTests.EtcdNodeLiveLeaderEnvironment.InitializeAsync() in /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs:line 219

Failed!  - Failed:     3, Passed:    99, Skipped:     0, Total:   102, Duration: 4 m 32 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)
EXIT=1
```

### `t6-green-test.log`

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:     6, Skipped:     0, Total:     6, Duration: 8 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)
EXIT=0
```

### `t6-live-telemetry-check.log`

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 1 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)
EXIT=0
```

### `t6-gates.log`

```text
=== git diff --check ===
GIT_DIFF_CHECK_EXIT=0
=== skip check ===
EMPTY
=== P/Invoke check ===
EMPTY
=== t6 files ===
?? src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerServerCertEndpointTests.cs
?? src/tests/DataCluster.EtcdNode.IntegrationTests/Services/WorkerServerCertLiveTests.cs
=== HEAD ===
e8f91bf
=== own docker objects ===
containers=       0 volumes=       0 networks=       0
=== t6 logs ===
/tmp/datacluster-stage4-checks/t6-0a1377de8ae2.inspect.json
/tmp/datacluster-stage4-checks/t6-0a1377de8ae2.log
/tmp/datacluster-stage4-checks/t6-e2e-prepare.log
/tmp/datacluster-stage4-checks/t6-e89c7f3584b6.inspect.json
/tmp/datacluster-stage4-checks/t6-e89c7f3584b6.log
/tmp/datacluster-stage4-checks/t6-gates.log
/tmp/datacluster-stage4-checks/t6-green-build.log
/tmp/datacluster-stage4-checks/t6-green-test.log
/tmp/datacluster-stage4-checks/t6-live-telemetry-check.log
/tmp/datacluster-stage4-checks/t6-prepare-build.log
/tmp/datacluster-stage4-checks/t6-red-build.log
/tmp/datacluster-stage4-checks/t6-red-test.log
EXIT=0
```

## 9. Правки по ревью `stage-4/review-t6.md` (3 пункта)

1. **[Средняя] Независимые шаги teardown в живых сценариях** (`WorkerServerCertLiveTests.cs`): добавлен общий хелпер `CleanupScenarioAsync(name, guid, key, container)`, в котором `CaptureOwnTelemetryAsync`, `DeleteExactKeyAsync`, `container.DisposeAsync()` и `AssertContainerAbsentAsync` выполняются в отдельных `try/catch` с накоплением первого исключения и его перевыбросом через `ExceptionDispatchInfo.Capture(...).Throw()` в конце. Оба живых сценария вызывают этот хелпер из `finally`. В сценарии 6 при ожидании `serverTask` перехватываются `OperationCanceledException`, `SocketException`, `ObjectDisposedException` (ожидаемое завершение `AcceptTcpClientAsync` при `cts.Cancel()`/`listener.Stop()`), а неожиданные исключения из тела сервера сохраняются в `serverStopFailure` и перевыбрасываются после `CleanupScenarioAsync` в его `finally` — не маскируются и не отменяют чистку.
2. **[Средняя] Побочная правка `wwwroot/index.html`**: `git checkout -- src/DataCluster.AdminPanel.Api/wwwroot/index.html` выполнен (дважды: после первого `E2ePrepare` и после повторного при устранении коллизии образа). Статический гейт усилен: `/tmp/datacluster-stage4-checks/t6-status-gate.py` сверяет **все** строки `git status --porcelain` (включая ` M`) с картой Tasks 1–6 (`plan.md:58–85`) и каталогом `stage-4/`, результат `STATUS_GATE=OK` (`TOTAL_STATUS_LINES=27`). §1 и §5 отчёта уточнены.
3. **[Низкая] Счётчик проверки телеметрии**: `t6-integration.md` §4 исправлен с `Passed: 2` на `Passed: 1, Failed: 0, Skipped: 0, Total: 1` по факту `t6-live-telemetry-check.log:4`.

**Коллизия общего тега образа (зафиксирована для лида):** при первом пост-ревью прогоне (`15:11`) живые сценарии снова дали `404` на `/api/admin-panel/workers/s3worker/server-cert`: в `15:07` другой worktree (`feat-s3worker-stage-3`, лог `/tmp/datacluster-e2e-static-process-fallback-30833-etcdnode-publish.log`) пересобрал общий тег `datacluster/etcdnode:dev` без маршрутов Tasks 4–5 (`docker image inspect` → `Created=2026-12-26T12:07:14Z`). После повторного `DataCluster.E2ePrepare` из текущего worktree (`t6-review-e2e-prepare.log`, 26 с, `EXIT=0`) и повторного отката `wwwroot/index.html` финальный прогон дал `Passed: 6, Failed: 0, Skipped: 0`, `EXIT=0` (`t6-review-test.log`).

**Пост-ревью проверки:** `dotnet build src/DataCluster.slnx -c Release` → `Предупреждений: 0, Ошибок: 0`; `dotnet test ... --no-build --filter "FullyQualifiedName~WorkerServerCertEndpointTests|FullyQualifiedName~WorkerServerCertLiveTests"` → `Passed: 6, Failed: 0, Skipped: 0`; `git diff --check` чист; `t6-review-gates.log` — `STATUS_GATE=OK`, Skip/PInvoke/PEM `EMPTY`, own docker objects `0`, телеметрия своих GUID-контейнеров снята (`t6-02c7db6db419.*`, `t6-36d3f67b8d8a.*`).

### Логи пост-ревью прогонов


### `t6-review-build.log`

```text
  Определение проектов для восстановления...
  Все проекты обновлены для восстановления.
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:01.22
EXIT=0
```

### `t6-review-e2e-prepare.log`

```text
[PHASE] e2e-prepare: building static assets (publish + docker image)…
12:12:25 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: dotnet publish EtcdNode.App self-contained linux-arm64 (host)…
12:12:28 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: publish ready in 3 s — docker build (context root)…
12:12:29 [PHASE] e2e-static: etcdnode-image datacluster/etcdnode:dev: ready in 2 s
12:12:29 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: dotnet publish StartupPanel.Api self-contained linux-arm64 (host)…
12:12:32 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: publish ready in 3 s — docker build (context root)…
12:12:34 [PHASE] e2e-static: panel-image datacluster/startup-panel:dev: ready in 1 s
12:12:34 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: npm ci (host)…
12:12:36 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: npm ci ready in 2 s — npm run build (host)…
12:12:37 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: SPA build ready in 1 s — dotnet publish (host)…
12:12:41 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: publish ready in 4 s — docker build (context root)…
12:12:51 [PHASE] e2e-static: adminpanel-image datacluster/adminpanel:dev: ready in 10 s
12:12:51 [PHASE] e2e-static: service probe image 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21: docker image inspect…
12:12:51 [PHASE] e2e-static: service probe image 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21: already present in 0 s
[PHASE] e2e-prepare: done in 26 s — tests can be run
EXIT=0
```

### `t6-review-test.log`

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:     6, Skipped:     0, Total:     6, Duration: 8 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)
EXIT=0
```

### `t6-review-gates.log`

```text
=== git diff --check ===
GIT_DIFF_CHECK_EXIT=0
=== skip check ===
EMPTY
=== P/Invoke check ===
EMPTY
=== PEM in t6 logs ===
EMPTY
=== own docker objects ===
containers=       0 volumes=       0 networks=       0 stray_s3worker=       0
=== own telemetry files (latest) ===
-rw-r--r--@ 1 demakaev  wheel  7493 Dec 26 15:13 /tmp/datacluster-stage4-checks/t6-02c7db6db419.inspect.json
-rw-r--r--@ 1 demakaev  wheel  7493 Dec 26 15:13 /tmp/datacluster-stage4-checks/t6-36d3f67b8d8a.inspect.json
-rw-r--r--@ 1 demakaev  wheel  7493 Dec 26 15:11 /tmp/datacluster-stage4-checks/t6-4b26fc172f20.inspect.json
-rw-r--r--@ 1 demakaev  wheel  7493 Dec 26 15:11 /tmp/datacluster-stage4-checks/t6-3c73a8142b49.inspect.json
=== full status gate ===
=== full git status --porcelain ===
 M arch/etcdnode/00-etcd-contract.md
 M arch/etcdnode/07-api.md
 M arch/etcdnode/08-operability.md
 M arch/etcdnode/09-api-sections.md
 M arch/etcdnode/11-workers.md
 M arch/etcdnode/12-worker-coordination.md
 M arch/etcdnode/processes/enums.md
 M arch/etcdnode/processes/f-api-tls.md
 M arch/etcdnode/processes/k-worker-server-cert.md
 M src/DataCluster.EtcdNode.App/Api/ApiModule.cs
 M src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs
 M src/DataCluster.EtcdNode.App/Program.cs
 M src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs
 M src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs
 M src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs
?? docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/
?? src/DataCluster.EtcdNode.App/Api/Operations/WorkerServerCertHandler.cs
?? src/DataCluster.EtcdNode.Core/Docker/WorkerContainerLister.cs
?? src/DataCluster.EtcdNode.Core/Tls/WorkerServerCertIssuer.cs
?? src/tests/DataCluster.EtcdNode.IntegrationTests/Api/WorkerServerCertEndpointTests.cs
?? src/tests/DataCluster.EtcdNode.IntegrationTests/Services/WorkerServerCertLiveTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertHandlerTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerServerCertRouteTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/Docker/WorkerContainerListerTests.cs
?? src/tests/DataCluster.EtcdNode.UnitTests/Tls/WorkerServerCertIssuerTests.cs
TOTAL_STATUS_LINES= 27
STATUS_GATE=OK
EXIT=0
```

## 10. Исправление дефекта discovery API-портов (финальный гейт Task 7)

**Причина:** полная интеграционная серия на свежем образе из ветки `feat-s3worker-stage-4` дала `Failed: 2, Passed: 110, Skipped: 0`; оба фейла — в `WorkerServerCertLiveTests.PostPanelServerCertAsync` (`Expected ports to contain 3 item(s), but found 2`): хард-ассерт `ports.Should().HaveCount(3)` на однократный docker inspect по `env.ObjectPrefix` не устойчив, когда published host-порт 8080 у третьего узла ещё не появился.

**Правка (только `PostPanelServerCertAsync` + локальные хелперы в `WorkerServerCertLiveTests.cs`):** убран хард-ассерт на 3 порта; в рамках существующего бюджета ретрая ≤30 с без фиксированного sleep каждый проход перечитывает docker-факт (`DiscoverApiPortsAsync`) и собирает фактически опубликованные host-порты для `ContainerPort == 8080`; требуется лишь непустой набор портов, затем POST ретраится по всем найденным портам до 200; 503 на не-лидере — штатный ответ, иные статусы и transitive сетевые ошибки не рвут цикл, а добавляются в журнал попыток; при исчерпании бюджета — informative failure с последними портами/статусами/телами через `SafeDetail` (PEM/закрытые ключи маскируются). Budgets, dynamic ports, own-only чистка и телеметрия сохранены; скипов нет.

**Проверка:** `dotnet build src/DataCluster.slnx -c Release` → `Предупреждений: 0, Ошибок: 0`, `EXIT=0` (`t6-discovery-build.log`); `dotnet test ... --no-build --filter "FullyQualifiedName~WorkerServerCertEndpointTests|FullyQualifiedName~WorkerServerCertLiveTests"` → `Passed: 6, Failed: 0, Skipped: 0, Total: 6`, `EXIT=0` (`t6-discovery-test.log`, 8 с); `git diff --check` чист, `STATUS_GATE=OK` (полный `git status --porcelain`: только `WorkerServerCertLiveTests.cs` и `t6-integration.md` относительно текущего HEAD; `t6-discovery-gates.log`); own docker objects `0`, телеметрия своих GUID-контейнеров снята (`t6-daa00d7fb34c.*`, `t6-1d1d164f4562.*`), PEM в логах нет. Прочие файлы Task 6 не менялись.

### Логи проверки discovery-исправления

### `t6-discovery-build.log`

```text
  Определение проектов для восстановления...
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/DataCluster.Shared.Tls.csproj (за 4 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj (за 21 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/DataCluster.StartupPanel.Api.csproj (за 22 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/DataCluster.AdminPanel.Core.csproj (за 9 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/DataCluster.Shared.Core.csproj (за 24 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/DataCluster.Shared.Docker.csproj (за 24 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/DataCluster.Shared.Etcd.csproj (за 30 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/DataCluster.StartupPanel.Core.csproj (за 23 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/DataCluster.Shared.Metrics.csproj (за 18 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj (за 30 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/DataCluster.EtcdNode.Core.csproj (за 30 мс).
  Восстановлен /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj (за 32 мс).
  Проектов обновлено для восстановления: 10 из 22.
  DataCluster.E2ePrepare -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.E2ePrepare/bin/Release/net11.0/DataCluster.E2ePrepare.dll
  DataCluster.Shared.Tls -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Tls/bin/Release/net11.0/DataCluster.Shared.Tls.dll
  DataCluster.Shared.Metrics -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Metrics/bin/Release/net11.0/DataCluster.Shared.Metrics.dll
  DataCluster.Shared.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Core/bin/Release/net11.0/DataCluster.Shared.Core.dll
  DataCluster.Shared.Core.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Core.UnitTests/bin/Release/net11.0/DataCluster.Shared.Core.UnitTests.dll
  DataCluster.AdminPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Core/bin/Release/net11.0/DataCluster.AdminPanel.Core.dll
  DataCluster.Shared.Docker -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Docker/bin/Release/net11.0/DataCluster.Shared.Docker.dll
  DataCluster.Shared.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.Shared.Etcd/bin/Release/net11.0/DataCluster.Shared.Etcd.dll
  DataCluster.Shared.Metrics.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Metrics.UnitTests/bin/Release/net11.0/DataCluster.Shared.Metrics.UnitTests.dll
  DataCluster.AdminPanel.Etcd -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Etcd/bin/Release/net11.0/DataCluster.AdminPanel.Etcd.dll
  DataCluster.Shared.Docker.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Docker.UnitTests/bin/Release/net11.0/DataCluster.Shared.Docker.UnitTests.dll
  DataCluster.StartupPanel.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Core/bin/Release/net11.0/DataCluster.StartupPanel.Core.dll
  DataCluster.Shared.Etcd.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.Shared.Etcd.UnitTests/bin/Release/net11.0/DataCluster.Shared.Etcd.UnitTests.dll
  DataCluster.EtcdNode.Core -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.Core/bin/Release/net11.0/DataCluster.EtcdNode.Core.dll
  DataCluster.AdminPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.AdminPanel.Api/bin/Release/net11.0/DataCluster.AdminPanel.Api.dll
  DataCluster.AdminPanel.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.IntegrationTests/bin/Release/net11.0/DataCluster.AdminPanel.IntegrationTests.dll
  DataCluster.AdminPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.AdminPanel.UnitTests/bin/Release/net11.0/DataCluster.AdminPanel.UnitTests.dll
  DataCluster.EtcdNode.App -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.EtcdNode.App/bin/Release/net11.0/DataCluster.EtcdNode.App.dll
  DataCluster.StartupPanel.Api -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/DataCluster.StartupPanel.Api/bin/Release/net11.0/DataCluster.StartupPanel.Api.dll
  DataCluster.EtcdNode.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.UnitTests/bin/Release/net11.0/DataCluster.EtcdNode.UnitTests.dll
  DataCluster.StartupPanel.UnitTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.StartupPanel.UnitTests/bin/Release/net11.0/DataCluster.StartupPanel.UnitTests.dll
  DataCluster.EtcdNode.IntegrationTests -> /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll

Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

Прошло времени 00:00:03.90
EXIT=0
```

### `t6-discovery-test.log`

```text
Тестовый запуск для /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-4/src/tests/DataCluster.EtcdNode.IntegrationTests/bin/Release/net11.0/DataCluster.EtcdNode.IntegrationTests.dll (.NETCoreApp,Version=v11.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:     6, Skipped:     0, Total:     6, Duration: 8 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)
EXIT=0
```

### `t6-discovery-gates.log`

```text
=== git diff --check ===
GIT_DIFF_CHECK_EXIT=0
=== skip check ===
EMPTY
=== P/Invoke check ===
EMPTY
=== PEM in t6 logs ===
EMPTY
=== own docker objects ===
containers=       0 volumes=       0 networks=       0 stray_s3worker=       0
=== full status gate ===
=== full git status --porcelain ===
 M docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/t6-integration.md
 M src/tests/DataCluster.EtcdNode.IntegrationTests/Services/WorkerServerCertLiveTests.cs
TOTAL_STATUS_LINES= 2
STATUS_GATE=OK
EXIT=0
```
