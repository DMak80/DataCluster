# Артефакт Task 9: исправление 4 отказов гейта §6.4 в EtcdNode

**Роль:** ROLE_TASK_IMPLEMENTER.md (ссылка на базовые правила: `../AGENTS.base.md`)
**Worktree / ветка:** `.worktrees/feat-s3worker-stage-9`, `feat-s3worker-stage-9`, база `8e895f9`
**План:** `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` :310–348, §6 :369–377
**Основание:** `gate64-rerun-artifact.md` §4, `/tmp/datacluster-stage9-checks/s9-gate64-rerun.log`, телеметрия `/tmp/datacluster-stage9-checks/s9-gate64-preserved-telemetry/` и `/tmp/datacluster-pernode-cert-{acddabb5,9bfc5103,a2fdf675}/`

## Чек-лист

- [x] 0. Изучение кода/логов/телеметрии, согласование слота тяжёлых прогонов
- [x] 1. Отказ 1: красная/зелёная фаза регрессионного теста `notBefore` + полная серия юнитов
- [x] 2. Отказы 2 и 3: красная/зелёная фаза динамического docker-хоста
- [x] 3. Отказ 4 (`TESTS.md` §5): диагностика и устранение причины голодания `cert-rotation`
- [x] 4. Полный гейт из трёх серий (`E2ePrepare` с реальной пересборкой образа), статические гейты §6.5
- [x] 5. Итог и отчёт лиду

## Ход выполнения

### 0. Изучение кода, логов и телеметрии

- Слот тяжёлых прогонов подтверждён лидом `s9-lifecycle-5` (фоновых команд нет, активны только лид и данный субагент).
- Отказ 1: `ApiTlsCertificateFactory.cs:87-91` вычисляет `notBefore = now.AddMinutes(-5)` без нижней границы по `issuer.NotBefore`; `SeedBootstrapProcess.cs:146` передаёт `createdUnix` (29.08.2025) в `IssueClient`, CA теста выпущен 27.12.2026 → `CertificateRequest.Create` бросает `ArgumentException`.
- Отказы 2 и 3: `Program.cs:281` (`IManagedServiceDocker`), `:297` (`WorkerContainerLister`), `:365` (`DockerEngine` для `IDockerEngine`/`IDockerVolumeInspector`/`IDockerImageInspector`) вызывают `docker.Hosts.First()` один раз при разрешении DI-синглтона на снапшоте `EtcdNodeOptionsProvider.Current`, где `Hosts = []` до `EtcdNodeSettingsApplier.ApplyReloaded` (`Program.cs:613`). Канон `arch/etcdnode/processes/e-services.md` §1 требует читать снапшот на каждую операцию и пересобирать движок при изменении `DockerOptions`; образец — `SettingsAwareServiceDocker`.
- Отказ 4: `NodeCertRotationProcess.TickAsync:245-349` не имеет диагностики ранних веток; по коду видно, что бюджет `"etcdnode"` общий для `LeaderTick.cs:70` (структурная операция membership), `EtcdNodeWorkerImplementer` и `NodeCertRotationProcess`. Точная ветка голодания будет установлена диагностическими логами в Шаге 3.

### 1. Отказ 1 — дата-зависимый `notBefore`

- **Красная:** добавлен регрессионный тест `ApiTlsMaterialTests.IssueClient_WithNowBeforeCaNotBefore_ClampsNotBeforeToIssuer` (`now = 1756500000`, свежий CA `TestPki.GenerateCa("api-tls-unit")`); сборка `t9-s1-red-build.log` `EXIT=0`, тест `t9-s1-red-test.log` → `Failed: 1, Passed: 11, Total: 12`, `EXIT=1`, точная ошибка `The requested notBefore value (29.08.2025 23:35:00) is earlier than issuerCertificate.NotBefore (27.12.2026 09:12:10)`.
- **Зелёная:** в `ApiTlsCertificateFactory.Issue` добавлен зажим `notBefore` снизу по `issuer.NotBefore` (`issuerNotBefore`) и fail-fast при пустом окне `notAfter < notBefore`; `updated_unix = createdUnix`, CN/EKU/SAN, 3650 дней и все три точки выпуска сохранены.
- **Проверки:** `t9-s1-green-build.log` `EXIT=0`, `0 Warning(s), 0 Error(s)`; `t9-s1-green-test.log` `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12` (`EXIT=0`); полная серия `t9-s1-green-full.log` `Passed! - Failed: 0, Passed: 801, Skipped: 0, Total: 801` (`EXIT=0`, база 800 + 1); `grep -c 'issuer.NotBefore'` = `1`; `git diff --check` → `EXIT=0`. Канон `arch/etcdnode/processes/f-api-tls.md` и `00-etcd-contract.md` не менялись.

### 2. Отказы 2 и 3 — `docker.Hosts.First()` на пустом списке

- **Причина:** в DI-синглтонах `Program.cs:281` (`IManagedServiceDocker`), `:297` (`WorkerContainerLister`) и `:365` (`DockerEngine` для трёх интерфейсов инспекции) хост брался один раз из стартового снапшота `EtcdNodeOptionsProvider.Current.Docker`, где `Hosts = []` до перечитывания `/settings/**` (`EtcdNodeSettingsApplier.ApplyReloaded`, `Program.cs:613`). `/healthz` отвечал 500 (`Sequence contains no elements`), два managed-агента аварийно завершались (`SIGABRT`).
- **Правка по канону `arch/etcdnode/processes/e-services.md` §1:** добавлен settings-aware хелпер `src/DataCluster.EtcdNode.App/SettingsAwareDockerEngine.cs` (`SettingsAwareDockerEngine`, `UnconfiguredDockerEngine`, `SettingsAwareWorkerContainerLister`). Сигнатура `DockerOptions` (через `SettingsAwareServiceDocker.Signature`) пересчитывается на каждую операцию; при изменении снапшота движок пересобирается; пока `Hosts` пусты, операции возвращают `Result.Failed` с диагностикой «docker hosts not configured yet», не роняя DI и `/healthz`. `Program.cs` лишён разового выбора первого хоста во всех трёх регистрациях; `WorkerServerCertIssuer` использует `SettingsAwareWorkerContainerLister.ListByTypeAsync` с актуальной сетью.
- **Проверки:** сборка `t9-s2-build.log` → `EXIT=0`, `0 Warning(s), 0 Error(s)`; `grep -rn 'docker.Hosts.First()\|Hosts.First()' src/DataCluster.EtcdNode.App/` → пусто (`EXIT=1`); `managed node server cert fail-fast without fallback` = `1`; `app.MapHealthChecks("/healthz")` = `1`; `git diff --check` → `EXIT=0`. Интеграционная проверка отказов 2 и 3 — в Шаге 4 (полная серия 136/136).

### 3. Отказ 4 — нестабильный тест (`TESTS.md` §5)

- **Тест:** `Membership.PerNodeCertRotationOneAtATimeTests.Rotation_ReplacesStrictlyOneNodeAtATime_UntilFullRecovery` (`PerNodeCertLiveTests.cs:526`).
- **Диагностика (красная фаза):** добавлены логи без секретов на все ранние ветки `NodeCertRotationProcess.TickAsync` и на списание бюджета в `LeaderTick.cs:70`. Сборка `t9-s3-diag-build.log` `EXIT=0`, `E2ePrepare` из обновлённых исходников `t9-s3-diag-e2eprepare.log` (`REBUILD fingerprint=c53889d77ce35aaa`), отфильтрованный тест `t9-s3-diag-test.log` → `Passed 1/1` (54 с), телеметрия `/tmp/datacluster-pernode-cert-a28e3a36` и `/tmp/datacluster-pernode-cert-1defe69e` зафиксировала точную ветку голодания: `cert-rotation: skipped — etcdnode reconcile budget already consumed` (10 раз), каждый раз совпадая с `leader membership structural op consumed reconcile budget for etcdnode` (10 раз). То есть приоритет (1)/(3) `NodeCertRotationProcess.TickAsync` делил один бюджет `"etcdnode"` с приоритетом (2) (`LeaderTick.cs:70` по `structuralOpProbe` и имплементер `etcdnode` в `WorkerReconcileProcess`), из-за чего проверка активной замены и старт кандидата пропускались тиками без единой записи `cert-rotation` в журнале. В диагностических прогонах также выявлен и исправлен дефект в `SettingsAwareDockerEngine.Build` (приведение к производному интерфейсу `IDockerTransport`, дававшее `InvalidCastException` в фазе `workers`).
- **Правка по причине:** `NodeCertRotationProcess.TickAsync` больше не списывает/не проверяет бюджет `"etcdnode"` на входе: приоритет (1) (активная замена, `done`) не блокируется структурными операциями состава/воркеров, что прямо соответствует `arch/etcdnode/08-operability.md` §1 («Начатую замену довести до конца — непрерываема ни операциями состава, ни новыми кандидатами»; при завершении не выполняется add/remove/replace); приоритет (3) (новый кандидат, `journal cert-rotation/start` + `ReplaceNamedAsync`) проверяет и списывает тот же бюджет перед стартом, сохраняя приоритет (2) и инвариант «одна структурная операция за тик». Бюджет 90 с, инвариант «строго одна замена за тик», ассерты, `Skip`/`Ignore` и общий контракт не менялись; канон и `spec.md` не правились (стоп-правило не сработало).
- **Регрессионный юнит:** `NodeCertRotationProcessTests.TickAsync_ActiveReplacementDone_IsNotBlockedByConsumedBudget` (бюджет списан приоритетом (2), `done` пишется).
- **Подтверждение:** `t9-s3-green-build.log` `EXIT=0`, `0 Warning(s), 0 Error(s)`; `t9-s3-green-unit.log` `Passed: 11, Skipped: 0, Total: 11`; `t9-s3-green-e2eprepare.log` `REBUILD fingerprint=62d9c83009365c83`; `t9-s3-green-test.log` `Passed: 1, Skipped: 0, Total: 1` (55 с); телеметрия `/tmp/datacluster-pernode-cert-395232ca` — 30 проверок активной замены при 10 списаниях бюджета приоритетом (2), 2 старта ротации, 0 `InvalidCastException`, 0 `skipped`; `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/` → пусто (`EXIT=1`), `git diff --check` → `EXIT=0`.

### 4. Полный гейт из трёх серий и статические гейты

- **Слот тяжёлых прогонов** подтверждён лидом до старта.
- **1. Release-сборка:** `t9-gate1-build.log` → `EXIT=0`, `0 Warning(s), 0 Error(s)` (`-p:ExpectedBranch=feat-s3worker-stage-9`).
- **2. 8 юнит-серий по очереди, `--no-build`:** `t9-gate2-<P>.log` (сводка `t9-gate2-summary.log`) — 8 × `EXIT=0`, `Failed: 0, Skipped: 0`: `Shared.Core` 82, `Shared.Docker` 92, `Shared.Etcd` 128, `Shared.Metrics` 28, `EtcdNode` 802, `StartupPanel` 186, `AdminPanel` 176, `S3Worker` 86; суммарно **1580** = база 1578 + 2 регрессионных юнита Task 9.
- **3. E2ePrepare:** `t9-gate3-e2eprepare.log` → `EXIT=0`, `preparing 4 local images`. Образ `datacluster/etcdnode:feat-s3worker-stage-9` **реально пересобран из обновлённых исходников** в `t9-s3-green-e2eprepare.log` (`REBUILD fingerprint=62d9c83009365c83`, 2026-12-28T06:24:56Z, `t9-gate3-imageinspect.log` `ID=sha256:bf8b3df650098e7490117475df55bf472985160f06026f13a89bce0e4c87075d`), в гейте 3 — `REUSE` того же свежего отпечатка; старый кешированный тег `ce966be672cd855c` не использовался. `datacluster/s3worker:feat-s3worker-stage-9` — `REUSE` (`7f726f657738f6e4`), без push.
- **4. 3 интеграционные серии строго по очереди, `--no-build`:**
  - `AdminPanel` (`t9-gate4-AdminPanel.log`): `Passed! - Failed: 0, Passed: 17, Skipped: 0, Total: 17`, `EXIT=0`; 3 diff против базового снимка пустые.
  - `EtcdNode` (`t9-gate4-EtcdNode.log`): `Passed! - Failed: 0, Passed: 136, Skipped: 0, Total: 136`, `EXIT=0`, `10 m 3 s`; мониторинг по `TESTS.md` §1 (старт ≤15 с, проверки каждые ~2 мин `t9-gate4-monitor1..7.log`, онлайн-разбор на 5-й мин `t9-gate4-online1.log`). **Сразу после серии 3 diff НЕ были пустыми одновременно:** снимок отличался от базы на 1 контейнер `e9979ebc8e17` (`t9-gate4-diff-etcdnode-containers.log:4-5`, `CONTAINERS_DIFF_EXIT=1`) и 4 анонимных тома (`t9-gate4-diff-etcdnode-volumes.log`, `VOLUMES_DIFF_EXIT=1`), сеть не изменилась (`NETWORKS_DIFF_EXIT=0`). Причина: асинхронное завершение собственной зачистки теста — контейнер был удалён до повторного инспекта (`t9-gate4-leftover-inspect.log:2-3`, `no such object`), а 4 анонимных тома с единственной меткой `com.docker.volume.anonymous`, созданные в 06:33:30Z и 06:34:56Z во время прогона (`t9-gate4-leftover-inspect.log:4-7`), штатным теardown не удалились; они удалены отдельной ручной own-only зачисткой (`t9-gate4-cleanup.log:1-8`). Только после неё 3 diff против базового снимка пустые (`t9-gate4-cleanup.log:9-11`: `CONTAINERS_DIFF_EXIT=0`, `VOLUMES_DIFF_EXIT=0`, `NETWORKS_DIFF_EXIT=0`).
  - `S3Worker` (`t9-gate4-S3Worker.log`): `Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`, `EXIT=0`; сразу после серии 3 diff пустые.
  - Базовые снимки: `t9-gate4-before-{containers,volumes,networks}.txt` (0 / 341 / 4). Чужие объекты не трогались.
- **5. Статические гейты §6.5:** 5 пустых `grep` → `EXIT=1`, `AssemblyMetadata Include="ExpectedBranch"` = `1`, `Name="RequireExpectedBranch"` = `1`, `git diff --check` → `EXIT=0`; `git status --porcelain` — только файлы Tasks 1–9, новый хелпер `SettingsAwareDockerEngine.cs` и каталог `docs/superpowers/.../stage-9/`.
- **Полное ревью диффа** (`TESTS.md` §5) выполнено: `t9-full-diff-stat.log` — правки Task 9 ограничены EtcdNode.{App,Core}, двумя юнит-тестовыми файлами и новым settings-aware хелпером; Tasks 1–8, три подтверждённые правки `arch/s3worker/**`, `spec.md` и общий контракт не затронуты.

### 5. Итог

- **Все 4 отказа гейта §6.4 устранены по причине:** дата-зависимый `notBefore` зажат по `issuer.NotBefore`; разовый `docker.Hosts.First()` заменён settings-aware выбором хоста и пересборкой движка с отказом «docker hosts not configured yet» до подхвата `/settings/**`; голодание фазы `cert-rotation` устранено разделением доступа к общему бюджету по приоритетам канона (приоритет (1) не блокируется, приоритет (3) списывает бюджет перед стартом).
- **Гейты:** Release-сборка `0 Warning(s), 0 Error(s)`; 8 юнит-серий 1580/1580; E2ePrepare с реальной пересборкой `datacluster/etcdnode:feat-s3worker-stage-9`; 3 интеграционные серии 17/17, **136/136**, 12/12; 3 пустых diff после `AdminPanel` и `S3Worker`, а после `EtcdNode` — только после ручной own-only зачистки 1 собственного контейнера и 4 анонимных томов (подробности в §4); статика §6.5 зелёная; без скипов, ретраев, правок бюджетов/таймаутов, P/Invoke, канона, спеки и общего контракта.
- **Доклад по `TESTS.md` §5:** нестабильный тест `Membership.PerNodeCertRotationOneAtATimeTests.Rotation_ReplacesStrictlyOneNodeAtATime_UntilFullRecovery` — причина: общий бюджет `"etcdnode"` с приоритетом (2) (`LeaderTick.cs:70` по `structuralOpProbe`) мог голодать `NodeCertRotationProcess.TickAsync` без записи `cert-rotation/start`; исправление: приоритет (1) освобождён от бюджета, приоритет (3) списывает бюджет только перед стартом кандидата, добавлены диагностические логи без секретов; подтверждение: 3 отфильтрованных прогона (`t9-s3-diag-test.log`, `t9-s3-diag2-test.log`, `t9-s3-green-test.log`) + полная серия 136/136 (`t9-gate4-EtcdNode.log`) + 11/11 юнитов `NodeCertRotationProcessTests` с новым регрессионным тестом.
- **Не проверено:** ничего из обязательных проверок; проверка `ps` заблокирована политикой песочницы в предыдущем заходе (слот подтверждён лидом и `job_list`).

## Правки по полному ревью этапа 9 (`review-stage.md`, N3/N5)

- [x] N3 (решение лида): границу не расширять, харнесс `DataCluster.EtcdNode.IntegrationTests` не трогать; зафиксировать, что 3 пустых diff после серии EtcdNode достигнуты отдельной ручной own-only зачисткой, и принять её как обязательный шаг гейта §6.4.
- [x] N5: полный лог статических гейтов §6.5 после всех правок сохранён в `/tmp/datacluster-stage9-checks/t9-gate5-static.log` и отмечен в артефакте.
- [x] Повторный полный гейт §6 целиком после правок (результаты и пути логов ниже).

### N3 — решение лида по границе и обязательному шагу зачистки §6.4

- Граница Tasks 1–9 не расширялась: харнесс `DataCluster.EtcdNode.IntegrationTests` и его тесты не трогались; гонка teardown и неперечисление анонимных томов не исправлялись в коде, принято решение лида зафиксировать ограничение и принять ручную own-only зачистку как обязательный шаг гейта §6.4.
- При повторном гейте §6.4 после серии `EtcdNode` (`136/136`, `EXIT=0`, `/tmp/datacluster-stage9-checks/r9-gate4-EtcdNode.log`) картина повторилась: сразу после серии `CONTAINERS_DIFF_EXIT=1` (1 собственный контейнер ryuk `5f604f297c95`, удалённый асинхронно до повторного инспекта — `r9-gate4-leftover-inspect.log:2-3`, `no such object`) и `VOLUMES_DIFF_EXIT=1` (4 анонимных тома с единственной меткой `com.docker.volume.anonymous`, созданные во время прогона в 07:03:29Z и 07:05:39Z — `r9-gate4-diff-EtcdNode-volumes.log`, `r9-gate4-leftover-inspect.log:4-57`), `NETWORKS_DIFF_EXIT=0`.
- Обязательный шаг гейта §6.4 — отдельная ручная own-only зачистка ровно по 4 ID из diff (`/tmp/datacluster-stage9-checks/r9-gate4-cleanup.log`, `RM_*_EXIT=0`); повторные снимки и diff (`r9-gate4-clean-diff-{containers,volumes,networks}.log`): `CONTAINERS_DIFF_EXIT=0`, `VOLUMES_DIFF_EXIT=0`, `NETWORKS_DIFF_EXIT=0`. Чужие объекты не трогались.

### N5 — полный лог статических гейтов §6.5 после всех правок

- `/tmp/datacluster-stage9-checks/t9-gate5-static.log`: 5 пустых `grep` → `EXIT=1`; `AssemblyMetadata Include="ExpectedBranch"` = `1`, `Name="RequireExpectedBranch"` = `1`; `git diff --check` → `EXIT=0`; `grep -rn 'ASPNETCORE_CONTENTROOT' src/tests/DataCluster.S3Worker.IntegrationTests/` → пусто (`EXIT=1`); `git status --porcelain` — только файлы Tasks 1–9 и `docs/superpowers/.../stage-9/`.

### Повторный полный гейт §6 после правок N1/N2/N4/N3/N5

1. **Release-сборка** (`/tmp/datacluster-stage9-checks/r9-gate1-build.log`, `-p:ExpectedBranch=feat-s3worker-stage-9`): `EXIT=0`, `0 Warning(s), 0 Error(s)`.
2. **8 юнит-серий по очереди, `--no-build`** (`r9-gate2-summary.log`, `r9-gate2-<P>.log`): 8 × `EXIT=0`, `Failed: 0, Skipped: 0`, 82/92/128/28/802/186/176/86 = **1580** (`S3Worker` = 86).
3. **E2ePrepare** (`r9-gate3-e2eprepare.log`, `r9-gate3-imageinspect.log`): `EXIT=0`, `preparing 4 local images`; `datacluster/s3worker:feat-s3worker-stage-9` **REBUILD** с новым отпечатком `dc.image.inputs=3a4dd6c88d732a8e` (`ID=sha256:56c65031c14c9e3d05219d5bfd78d1a590d8978429acae9dfe3a5bd4de1033ae`), `datacluster/etcdnode:feat-s3worker-stage-9` **REUSE** `62d9c83009365c83`, без push.
4. **3 интеграционные серии строго по очереди, `--no-build`** (`r9-gate4-summary.log`, `r9-gate4-<P>.log`): `AdminPanel` `17/17`, `EtcdNode` `136/136` (10 m 3 s, мониторинг по `TESTS.md` §1 — `r9-gate4-monitor1..4.log`, онлайн-разбор на 6-й мин `r9-gate4-online1.log`), `S3Worker` `12/12` (1 m 28 s, 6 живых сценариев без `ASPNETCORE_CONTENTROOT`) — 3 × `EXIT=0`, `Failed: 0, Skipped: 0`. 3 пустых diff после каждой серии (после `EtcdNode` — после обязательной ручной own-only зачистки, см. N3).
5. **Статические гейты §6.5 + `git diff --check`** (`/tmp/datacluster-stage9-checks/t9-gate5-static.log`, см. N5): зелёные.

**Итог:** все замечания `review-stage.md` (N1–N5) устранены или приняты по решению лида; повторный полный гейт §6 пройден целиком. Граница Tasks 1–9, budgets/таймауты, ассерты, skip/retry/P-Invoke, канон (кроме трёх подтверждённых правок `arch/s3worker/**`), `spec.md` и общий контракт не менялись.
