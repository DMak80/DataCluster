# Этап 13, часть 3 — живой stop+полная замена, финальные гейты и приёмка панели

Ветка задачи: `feat-etcd-gateway`, worktree
`.worktrees/feat-etcd-gateway`. Часть 3 стартует только после принятия
части 2 ([`plan-2.md`](plan-2.md)) и её коммитов (задачи 1 и 3). База
дифф-гейтов этапа — **`4c3bdb6`**; база части 3 и её дифф-гейтов — HEAD
**`df24736`** (части 1–2 этапа 13 и этап 14 приняты). Спека:
[`../spec.md`](../spec.md) (`1a437ec`). Канон: `arch/etcdnode/**`
(`5251384`). План этапа 14: [`../stage-14/plan.md`](../stage-14/plan.md).
Часть 1 ([`plan-1.md`](plan-1.md)) — фундамент (телеметрия, канон и
production/unit Q1-a); часть 2 — живые тесты bootstrap seed и
AdminPanel ↔ EtcdNode. Отчёты исполнителей части 3:
`stage-13/task-2-report.md`, `stage-13/task-4-report.md`. Приведение плана
к базе `df24736` — [`part3-plan-revision.md`](part3-plan-revision.md).
Коммиты делает лид после ревью задачи; исполнители коммиты не делают.
**Статус: план на ревью** (ожидает `stage-13/review-3.md`).

## Состав задач части 3

Порядок: **2 → 4** (строго последовательно). Задача 2 выполняется на базе
`df24736` и проверяет Q1-a на живом лидере под контрактом имён
`etcd-node-<i>-<n>`; задача 4 — финальные гейты после задачи 2 и отчёт.
Параллельных задач в части 3 нет. Задача 2 не меняет production/канон;
задача 4 не меняет код (только отчёт и `/tmp`). Полный приёмочный прогон
стартовой панели (13/13 `Ok`), `DataCluster.E2ePrepare` (три образа) и живые
тесты бутстрапа/AdminPanel ↔ EtcdNode **уже выполнены и приняты** на
`6a2323a`/`df24736`; задача 4 не повторяет их, а фиксирует как базу и
проверяет неизменность соответствующего скоупа.

| Задача | Что делает | Файлы (состав) | Зависит от |
|---|---|---|---|
| 2 | живой тест `StopRepairLiveTests`: docker stop managed → полная замена члена/контейнера/томов по контракту `etcd-node-<i>-<n>` | A `Supervision/StopRepairLiveTests.cs`, M `EtcdNodeLiveLeaderEnvironment.cs` (`MarkFailed`/`_failed`) | `df24736` (код/канон Q1-a, этап 14, свежие образы) |
| 4 | финальные гейты §11 на свежем Release после задачи 2, сверка принятой приёмки панели, отчёт | только `stage-13/task-4-report.md` + `/tmp` | 2 (и все принятые задачи 0, 5, 6, 1, 3 этапа 13 и этап 14) |

## 1. Цель и границы части 3

### 1.1. Цель

1. **Задача 2 — живое подтверждение Q1-a.** На живом лидере EtcdNode с
   реальным managed-контейнером после `docker stop` проверить полную
   замену: старый member выведен (`member remove`), новый managed-член
   voting (`!IsLearner`) с новым member-ID и новым случайным именем
   `etcd-node-<i>-<n>` (новый 64-битный `<n>`, `newNodeId != oldNodeId`,
   `newCreatedRevision > oldCreatedRevision`), новый container ID
   (`afterId != beforeId`, старый контейнер удалён), новые
   `<newName>-data`/`-snapshots`-тома созданы, старые удалены,
   политика `""/"no"`, state `RUNNING`, томбстоун `REMOVING` и
   `/etcd/nodes/used/<oldName>` удалены после успешного нового члена,
   агент снова аутентифицирован новым ключом `/etcd/api/<newName>`;
   при успехе — own-only зачистка без остатков, при падении окружение
   сохранено (`MarkFailed`).
2. **Задача 4 — финальная приёмка этапа 13.** На итоговом HEAD после всех
   задач выполнить §6.3 спеки и гейты §3.2 настоящего плана: Release-сборка → 7 юнит-серий →
   интеграционные серии `AdminPanel.IntegrationTests` (12/0/0) и
   `EtcdNode.IntegrationTests` (96/0/0) → статические гейты и сверка
   принятой приёмки панели (`stage-14/task-7-report.md` §7.5: 13/13 `Ok`,
   7.1–7.7, зачистка без остатков; `E2ePrepare` — три образа в
   `part-2-gates-report.md` §3) → отчёт `task-4-report.md`.

### 1.2. Критерий готовности части 3 (и этапа 13)

1. **Задача 2:** `StopRepairLiveTests.StopManaged_FullReplacement_NewMemberAndContainer_OldDeleted`
   проходит 1 passed / 0 failed / 0 skipped, `EXIT=0`: старый member выведен,
   ровно один managed-член `etcd-node-<i>-<newN>` voting с
   `newNodeId != oldNodeId`, новым `<i> == env.InstallationId` и
   `newCreatedRevision > oldCreatedRevision`, `newMemberId != oldMemberId`;
   новый контейнер running с `afterId != beforeId`, старый контейнер/тома
   удалены, новые тома `<newName>-data/-snapshots` созданы заново и
   смонтированы; `/etcd/nodes/<newN>/state == RUNNING`, запись
   `/etcd/nodes/used/<newName>` со значением `<newN>`, tombstone старого
   `<oldN>` и `/etcd/nodes/used/<oldName>` удалены после успешного нового
   члена; политика нового контейнера `""/"no"`; новый
   `/etcd/api/<newName>` имеет `since_unix >= thresholdUnix` (N29);
   чужие/неатрибутированные тома не тронуты; при успехе — own-only зачистка
   без остатков; при падении `MarkFailed` сохраняет контейнеры/тома/сеть и
   телеметрию. Изменены ровно 2 файла задачи 2 (1 A + 1 M), счётчик
   EtcdNode.IntegrationTests после задачи 2 — **96/0/0** (95 база +
   StopRepair).
2. **Границы финального диффа:** на базе `df24736` задача 2 добавляет ровно
   2 пути (1 A + 1 M; `EtcdNodeLiveLeaderEnvironment.cs` уже изменён в базе).
   Относительно `4c3bdb6` — **132 пути (124 M + 8 A, удалений нет)** в
   гейт-скоупе `arch/ src/ frontend/ deploy/ docker/`: 16 M `arch/etcdnode/**`,
   3 M `deploy/`, 1 M `docker/`, `frontend/` пусто; 8 A = 5 новых файлов
   частей 1–2 + 2 новых файла этапа 14 + 1 новый файл задачи 2; полный
   перечень — §4.1. Полный приёмочный прогон панели не повторяется:
   `6a2323a..df24736` в `arch/ src/ frontend/ deploy/ docker/` — только
   4 новых A-файла тестов, production/канон/развёртывание не менялись.
3. **Гейты задачи 4 на свежем Release:** `src/DataCluster.slnx` — 0
   предупреждений / 0 ошибок, `EXIT=0`; 7 юнит-серий `--no-build` —
   **128/549/70/89/28/160/154 = 1178** (0 failed / 0 skipped);
   интеграционные серии `--no-build` — **AdminPanel.IntegrationTests
   12/0/0**, **EtcdNode.IntegrationTests 96/0/0**; `git diff --check` пуст;
   `Skipped: 0`/`Failed: 0`/`EXIT=0` во всех логах; полные логи в
   `/tmp/datacluster-stage13-checks/`. `DataCluster.E2ePrepare` (три образа)
   уже выполнен на базе `df24736` (`part-2-gates-report.md` §3) и не
   повторяется при неизменном production/каноне.
4. **Приёмка панели (база этапа 14, не повторяется):** `run=Completed`,
   13/13 шагов `Ok` в каноническом порядке, проверки 7.1–7.7 зелёные:
   `ADMINPANEL_API__ENDPOINTS__0..N` = `https://<managedName>:8080`
   (фактические случайные имена `etcd-node-<i>-<n>` в порядке
   `CreatedRevision`) + `https://etcd-seed:8080`, инъекция auth/TLS/
   клиентского серта, нет `ADMINPANEL_ETCD__ENDPOINTS__*`; повторный
   `POST /api/start` 202 `already-running`; `GET /api/export` 7 записей;
   self-stop 200, контур жив; own-only зачистка без остатков; секретов/PEM в
   сохранённых артефактах и отчёте нет, полный `docker inspect` с
   `Config.Env` не сохраняется (N4). Источник —
   [`../stage-14/task-7-report.md`](../stage-14/task-7-report.md) §7.5;
   live-проверки login/`/api/overview`/`/api/etcd`/`/api/workers`
   (непустые `instances`) через фактический HTTPS-порт панели —
   [`task-3-report.md`](task-3-report.md) §3–§5, бутстрап пароля —
   [`task-1-report.md`](task-1-report.md) и `part-2-gates-report.md` §5.
5. **Отчёт `stage-13/task-4-report.md`** содержит команды, ожидаемые/
   фактические счётчики, `EXIT`, пути логов, телеметрию/зачистку, ссылки на
   принятую приёмку панели (13/13 `Ok`), `E2ePrepare` и живые тесты частей
   1–2, отклонения/инфраструктурные обходы/непроверенное. Отчёт
   `task-2-report.md` содержит команды, факт первого зелёного
   (характеризующего) прогона с причиной, по которой красная фаза на старом
   коде не воспроизводится, длительности, телеметрию и зачистку. Ревью плана
   принято до правок; любая правка после апрува аннулирует его.

### 1.3. Что не делается в части 3

- Не меняются production/канон/unit-тесты/существующие интеграционные
  фикстуры, кроме явно перечисленных в задаче 2 (`StopRepairLiveTests.cs` —
  новый, `EtcdNodeLiveLeaderEnvironment.cs` — `MarkFailed`/`_failed`).
  `SingleLeaderTests.cs`, `MembershipProcessTests.cs`,
  `EtcdMembershipEnvironment.cs`, `EtcdNodeEnvironment.cs`,
  `EtcdNodeServicesEnvironment.cs`, `EtcdContainerFixture.cs`,
  `FakeEtcdNodeAgent.cs`, `TestPki.cs`, `PanelFactory`, `.csproj`,
  `Directory.Packages.props`, `Directory.Build.props` в части 3 не меняются.
- Не исправляются production-дефекты, выявленные приёмкой, без остановки
  задачи, сохранения артефактов и решения лида (spec-first); тесты не
  ослабляются, повтор упавшего прогона — только после анализа логов и
  согласия (TESTS.md §5).
- Не меняются `spec.md`, `draft.md`, `stage-13/review*.md`, планы/ревью
  других этапов; вне объёма — roadmap `t04`–`t06`, `/api/s3worker/*`,
  `/api/pg/*`, восстановление из бэкапа, браузерный UI-драйвер, `tcp://`/
  `ssh://` Docker, удалённый Docker-хост, Linux `host.docker.internal`.
- Не добавляются новые бюджеты/таймауты/циклы; используются существующие
  (3×30 с live-ожиданий, `Task.Delay(1000)`, `nodeBootSec=60`,
  `nodeDeadSec=300`, `scanIntervalSec=1`, TTL 15 с и т. п.).

## 2. Задача 2 — живой stop+полная замена managed-члена надзором лидера

**Контекст Q1-a (принят в части 1 и этапе 14):** остановленный/отсутствующий
managed-контейнер заменяется полностью: `member remove` старого → удаление
старого контейнера/атрибутированных томов → tombstone `REMOVING` старого
`<oldN>` с сохранением `/etcd/nodes/<oldN>/{state,placed_on}` и
`/etcd/nodes/used/<oldName>` → следующий тик новый learner с новым
member-ID и новым случайным именем `etcd-node-<i>-<newN>` (новый 64-битный
`<newN>`) → новый контейнер/новые тома → health/пароль/catch-up/promote →
`RUNNING` → `CleanupOrphanKeysAsync` удаляет три ключа старого узла
(защита только активными/запущенными docker-объектами; остановленные
контейнеры и одни тома не защищают). Канон/код уже реализованы задачами 5/6
и этапом 14, приняты; задача 2 их не меняет.

**Цель:** живой тест Q1-a: живой лидер EtcdNode создаёт managed-узел без
docker-политики перезапуска; после `docker stop` старый member выведен,
появляется новый managed-член voting с новым member-ID и новым случайным
`<n>` по контракту `etcd-node-<i>-<n>`, новый container ID, новые
data/snapshots-тома; старые контейнер и тома удалены; state `RUNNING`;
агент снова аутентифицирован. Сохранение старого member-ID/`<n>`/имени/
container ID/тома НЕ проверяется и не допускается.

**Файлы (2: 1 A + 1 M; N27 — изменяемый файл назван явно):**
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Supervision/StopRepairLiveTests.cs`
   (A; namespace `DataCluster.EtcdNode.IntegrationTests.Supervision`; 1
   `[Fact]`, коллекция `[Collection(EtcdNodeLiveLeaderCollection.Name)]`).
- `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs`
   (M): добавить `public void MarkFailed() => _failed = true;` и
   `private bool _failed;`; в текущем `DisposeAsync`
   (`EtcdNodeLiveLeaderEnvironment.cs:346–387`) при `_failed` по-прежнему
   снять телеметрию (логи всех узлов в `/tmp/datacluster-etcdl-it-{RunTag}`),
   но НЕ выполнять начальное удаление `/etcd/`, `/settings/`, `/s3/clusters/`,
   `/workers/api_tls/etcdnode` (`:348–354`), не вызывать
   `_node*.DisposeAsync`/`_ownS3.DisposeAsync`,
   `RemoveVolumeAsync`/`_network.DeleteAsync`/`AssertCleanAsync`
   (`:375–386`) — сохранить managed- и внешние контейнеры, их тома и сеть
   для разбора; при успехе (`_failed=false`) поведение прежнее (полная
   зачистка). `SingleLeaderTests` не вызывает `MarkFailed` — регрессия
   сохраняется. Счётчик серии этой правкой не меняется. Фраза «существующие
   файлы не меняются» к задаче 2 не относится: изменяется ровно этот
   integration-файл (N27).

**Не менять:** `SingleLeaderTests.cs`, `MembershipProcessTests.cs` (уже
изменён задачами 6 и частью 1: `RunUntilAsync`, `RigGateway.ProbeAsync`,
`AutoReplace_DeadNode_NewMember`), `EtcdNodeEnvironment.cs`, production,
`.csproj`, `arch/`, бюджеты. Использовать существующие методы/типы
`EtcdNodeLiveLeaderEnvironment` (`EtcdNodeLiveLeaderEnvironment.cs`):
`PutAsync` (`:485`), `GetAsync` (`:488`), `Gateway` (`:60`), `Endpoint`
(`:58`), `InstallationId` (`:34`), `InstallationIdHex` (`:37`),
   `DockerCliAsync` (`:427`), `CleanupOwnManagedObjectsAsync` (`:434`),
`MarkFailed` (добавляется задачей 2); `EtcdDomainKeys` (`ConfigKey`,
`NodesPrefix`, `StateKey(string)`, `PlacedOnKey(string)`, `UsedNameKey(string)`),
`EtcdConfigJson`, `EtcdNodesParser` (`Parse`, `ParseUsed`),
`EtcdContourMembers.Build(members, used, installationId)`,
`EtcdNodeName.TryParse/Format`, `ManagedNodeStates`, `Result`
(как в `SingleLeaderTests.cs:10–75,111–141,202–216`). Существующее
окружение: 3 внешних агента с docker-доступом, `/settings/etcdnode/installationId`
= `InstallationIdHex`, `/workers/api_tls/etcdnode` с
`client_ca_key_pem = ApiCaKeyPem` (`:334–343`; перевыпуск SAN лидером
сохраняет `client_ca_pem`/`client_ca_key_pem`), харнесс-auth, раздача пароля,
fail-fast на чужие `etcd-node-*`, own-only `CleanupOwnManagedObjectsAsync`.

**Тест `StopManaged_FullReplacement_NewMemberAndContainer_OldDeleted`:**

1. `var put = await env.PutAsync(EtcdDomainKeys.ConfigKey,
   EtcdConfigJson.Serialize(1, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));`
   `put.IsSuccess.Should().BeTrue(put.Error?.Message)`.
2. Дождаться managed-узла: поллинг `env.Gateway.MemberListAsync(env.Endpoint, ct)`
   + `env.Gateway.RangeAsync(env.Endpoint, EtcdDomainKeys.NodesPrefix, ct)`
   (`EtcdNodesParser.ParseUsed(kvs)` + `EtcdNodesParser.Parse(kvs)`) +
   `EtcdContourMembers.Build(members, used, env.InstallationId)` (как
   `SingleLeaderTests.cs:29–58`, 3 шага × 30 с, шаг 1 с): ровно один
   managed-член `oldMember`, voting (`!IsLearner`),
   `EtcdNodeName.TryParse(oldMember.Name, out var oldParts)`,
   `oldParts.InstallationId == env.InstallationId`,
   `oldNodeId = oldParts.NodeId.ToString("x16")`, `oldName = oldParts.Name`;
   `used` содержит запись `u.Name == oldName && u.NodeId == oldNodeId
   && u.ModRevision == oldMember.CreatedRevision`; `nodes` содержит
   `n.NodeId == oldNodeId && n.State == ManagedNodeStates.Running`
   и непустой `PlacedOn`. Запомнить `oldMemberId = oldMember.Member.Id`,
   `oldCreatedRevision = oldMember.CreatedRevision`, `oldName`, `oldNodeId`,
   имена/`CreatedAt` старых томов `<oldName>-data` и `<oldName>-snapshots`
   (`docker volume inspect --format "{{.CreatedAt}}" <vol>` или фактические
   имена из `Mounts` контейнера).
3. Проверить политику:
   `docker inspect --format "{{.HostConfig.RestartPolicy.Name}}" <oldName>`
   ∈ `{"", "no"}`; `beforeId = docker inspect --format "{{.Id}}" oldName`;
   `docker inspect --format "{{.State.Running}}" <oldName> == "true"`;
   **N29:** запомнить `oldSince` — `since_unix` старого значения
   `/etcd/api/<oldName>` (JSON credentialed `env.GetAsync`), если ключ уже
   есть; **всегда** перед остановом зафиксировать
   `stopUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()`;
   `thresholdUnix = oldSince ?? stopUnix`. Не требовать строгого `>`:
   новый ключ имеет новое имя `<newName>`, поэтому достаточно
   `since_unix >= thresholdUnix` (новая запись может прийти в ту же секунду).
4. `await env.DockerCliAsync($"stop {oldName}")` (docker CLI, exit 0;
   `oldName` — полное имя `etcd-node-<i>-<oldN>`).
   **Не проверять промежуточный `Running=false` немедленным inspect:**
   тик замены (`scanIntervalSec=1`) может уже удалить старый/создать новый
   контейнер между `docker stop` и inspect (N8); сразу переходить к
   ожиданию итогового состояния.
5. Ожидание результата (существующий бюджет 3 шага × 30 с, шаг 1 с; полная
   замена remove+add+promote может оказаться дольше — тогда стоп и
   согласование бюджета с лидом, не молчаливое увеличение):
   - **новый member-ID и новый `<n>`:** `MemberListAsync` не содержит старого
      `oldMemberId` и старого имени `oldName`; ровно один managed-член
      `newMember` по `EtcdContourMembers.Build(members, used, env.InstallationId)`,
      `EtcdNodeName.TryParse(newMember.Name, out var newParts)`,
      `newParts.InstallationId == env.InstallationId`,
      `newNodeId = newParts.NodeId.ToString("x16")`, `newNodeId != oldNodeId`
      (случайный 64-битный `<n>`, не `newK > oldK`),
      `newMember.CreatedRevision > oldCreatedRevision` (монотонная ревизия
      `/etcd/nodes/used/<name>`), `newMember.Member.Id != oldMemberId`,
      voting (`!IsLearner`), `newName = newParts.Name != oldName`;
      managed-членов ровно один; старый член выведен (`member remove`);
   - **новый container ID и удаление старого:** контейнер `newName`
      существует и `State.Running == true`, `afterId = docker inspect
      --format "{{.Id}}" <newName>` **не равен `beforeId`**; старый контейнер
      `beforeId`/`oldName` отсутствует (`docker inspect beforeId` → 404/
      ошибка «no such object»; полный вывод inspect не сохраняется — только
      факт/код, N4/N31); старый контейнер удалён; у нового нет host-портов
      (`HostConfig.PortBindings` пуст, `NetworkSettings.Ports` без `HostPort`,
      N24) и политика ∈ `{"", "no"}`;
   - **новые тома и удаление старых:** старые `<oldName>-data` и
      `<oldName>-snapshots` удалены (проверить `docker volume inspect`/
      список томов: старых имён нет); новые `<newName>-data` и
      `<newName>-snapshots` созданы заново (новые имена; `CreatedAt` не раньше
      `stopUnix` с допуском ≤2 с на формат/часы Docker), контейнер смонтирован
      с новыми томами (`docker inspect --format "{{json .Mounts}}" <newName>`
      — только несекретные поля, N4/N31); чужие/неатрибутированные тома
      не тронуты;
   - **ключи состояния и реестр:** `/etcd/nodes/<newNodeId>/state ==
      ManagedNodeStates.Running`, `/etcd/nodes/<newNodeId>/placed_on` непуст,
      `/etcd/nodes/used/<newName>` имеет значение `<newNodeId>` и
      `ModRevision == newMember.CreatedRevision`; tombstone `REMOVING` по
      `<oldNodeId>` и `/etcd/nodes/used/<oldName>` удалены после успешного
      нового члена (`CleanupOrphanKeysAsync`, A6, решение №5);
      сохранение старого member-ID/`<oldN>`/тома НЕ проверяется и не
      допускается.
   **`state == RUNNING` не доказывает доставку пароля** (N2:
   `MembershipProcess.PromoteAsync` пишет `RUNNING` по факту voting, не
   дожидаясь auth; `PasswordDeliveryProcess` пропускает доставку, пока жив
   старый `/etcd/instances/<oldName>` с TTL 15 с; после полной замены новый
   процесс пишет `/etcd/instances/<newName>` и `/etcd/api/<newName>`).
   Дождаться реального подтверждения агентом: credentialed
   `env.GetAsync($"/etcd/api/{newName}")` до существования нового ключа с
   `since_unix >= thresholdUnix` (N29; при отсутствии старого ключа
   `thresholdUnix=stopUnix`, при наличии — `oldSince`; новое имя уже
   доказывает новый процесс), бюджет 3 шага × 30 с с учётом TTL старого
   lease (15 с) и `scanIntervalSec=1`; это доказывает, что агент получил
   пароль и прошёл auth. Перевыпуск SAN лидером перед созданием контейнера
   сохраняет `client_ca_pem`/`client_ca_key_pem` из `ApiCaKeyPem`, поэтому
   доверие к API-CA сохраняется. Никакого
   `docker exec ... etcdctl --user=root:<пароль>` в тесте нет (N10: пароль в
   аргументах попал бы в исключение/лог при ненулевом exit; доступ к etcd —
   только `EtcdGateway`/credentialed `GetAsync`, без пароля в `args`).
6. `try/catch` (N19): в `catch` — `env.MarkFailed()` + повтор исключения;
   destructive cleanup выполняется **после** `try/catch` только при
   нормальном завершении (без исключения), по шагам
   `SingleLeaderTests.cs:111–141`: удалить `/etcd/config` и `/etcd/nodes/`
   (credentialed `env.Gateway`), поллинг вывода managed членов из raft
   (`MemberRemoveAsync` для всех managed, включая `newName`, до пустого
   managed-набора, ≤30 с), `await env.CleanupOwnManagedObjectsAsync(ct)`,
   удалить `/etcd/work`; проверить, что managed-членов не осталось. При
   падении destructive cleanup не выполняется: `EtcdNodeLiveLeaderEnvironment.MarkFailed()`
   сохраняет контейнеры/тома/сеть, телеметрия снимается до выхода
   (`DisposeAsync` при `_failed` пропускает удаление); после разбора —
   own-only зачистка по `README-cleanup.txt`. Ошибки teardown не глушить.
7. Никаких фиксированных `sleep`; ожидания — существующие 3 шага × 30 с с
   `Task.Delay(1000)`.

**TDD/прогон задачи 2:** к моменту исполнения части 3 Q1-a уже реализован
принятыми задачами 5/6 и этапом 14, поэтому «красная фаза на старом коде»
здесь не воспроизводится без отката принятого кода (запрещено). Первый прогон —
приёмочный (характеризующий): если он зелёный с первого раза — это
фиксируется в отчёте как факт, тест не ослабляется и не переписывается под
ответ; если падает — разбор по логам/канону, сохранение окружения
`MarkFailed`, без правок production/канона в задаче 2 без решения лида
(spec-first). Обязательна свежая сборка `src/DataCluster.slnx` Release
отдельной командой (`task2-green-build.log`, `EXIT=0`; образ
`datacluster/etcdnode:dev` — свежий после `E2ePrepare` части 2,
`part-2-gates-report.md` §3; при отсутствии/устаревании — `E2ePrepare`
по `part-2-gates-report.md` §3, не чаще одного раза), затем
`--no-build --filter "FullyQualifiedName~StopRepairLiveTests"`
(`task2-green.log`): ожидается **1 passed / 0 failed / 0 skipped**,
`EXIT=0`; длительность в пределах бюджета (при >60 с —
`[PHASE]`/телеметрия и разбор причины; если бюджета 3×30 с не хватает —
стоп и согласование с лидом, не молчаливое увеличение). Полная серия
`EtcdNode.IntegrationTests --no-build` после задачи 2 — **96/0/0**
(`task2-green-full.log`). После успеха
managed-контейнеров `etcd-node-*`/их томов нет, внешние узлы живы, сеть
`etcdl-*` удалена фикстурой, телеметрия
`/tmp/datacluster-etcdl-it-<RunTag>` снята.

**Критерий/провал:** готово — 1/0/0, все пункты §2 зелёные, изменены
ровно 2 файла (A `StopRepairLiveTests.cs`, M
`EtcdNodeLiveLeaderEnvironment.cs`), при падении окружение сохранено;
провал — ожидание сохранения старого member-ID/`<n>`/тома, ослабление
assertions, правка прочих фикстур/кода/бюджетов, остатки после успешного
прогона, утечка секретов. **Коммит лида:** `Этап 13, задача 2: живой тест
stop+замена managed-узла надзором лидера (etcd-node-<i>-<n>)`.

## 3. Задача 4 — финальные гейты §11, сверка приёмки панели, отчёт

**Задача 4** выполняется после принятых задач 0, 5, 6, 1, 3, 2 и задачи 2 на
итоговом HEAD (база `df24736` + 2 файла задачи 2): только тогда счётчики
1178/12/96, дифф 132 пути и ранее принятая приёмка складываются.

**Цель:** выполнить оставшиеся гейты §11 на свежем Release (сборка, 7
юнит-серий, 2 интеграционные серии, статические гейты и границы диффа),
зафиксировать полные логи/телеметрию/зачистку/отклонения и ссылки на уже
пройденную приёмку панели (13/13 `Ok`), `E2ePrepare` и живые тесты частей
1–2 в `docs/superpowers/2026-12-20-etcd-gateway/stage-13/task-4-report.md`.
Код не менять (кроме точечных исправлений ошибок исполнения — с отдельным
разбором и согласованием лида); при выявленном дефекте — стоп, артефакты,
доклад лиду, spec-first, тесты не ослаблять.

**Файлы:** только отчёт `stage-13/task-4-report.md`; логи —
`/tmp/datacluster-stage13-checks/` (в репозиторий не коммитятся); план/
ревью не редактировать.

### 3.1. Предусловия и команды

**Env-префикс (литерально при каждой команде, не `export`):** создать
`/tmp/datacluster-stage13-checks/docker-config` и симлинк
`cli-plugins -> ~/.docker/cli-plugins`; каждая `dotnet`-команда запускается
с префиксом
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.
Сборка и тесты — всегда двумя отдельными командами; тесты только
`--no-build` после сборки; тяжёлые прогоны — по очереди; полные логи в
файлы (`cmd > лог 2>&1; echo EXIT=$? >> лог`); ожидания агента ≤30 с. При
недоступности `api.nuget.org` допустим
`-p:RestoreConfigFile=/tmp/.../NuGet.offline.config -p:NuGetAudit=false`
(файлы/версии не менять, факт/команду — в отчёт); при недоступности
registry — штатный `/tmp`-обход из `AGENTS.md` с фиксацией факта/команды в
отчёте; честность гейта не ослаблять.

**Шаг 1. Предусловия/базлайн docker:** снять `docker ps -a`, `docker network
ls`, `docker volume ls`, `lsof -nP -iTCP:5080 -iTCP:7080` в
`/tmp/datacluster-stage13-checks/final/precheck-*`; убедиться, что своих
контейнеров/сетей/томов/слушателей нет (чужие не трогать). Образы
`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`,
`datacluster/adminpanel:dev` свежие после `df24736` (собраны в
`part-2-gates-report.md` §3; задача 2 не меняет production/канон, поэтому
`E2ePrepare` не повторяется).

### 3.2. Гейты §11 по порядку

1. **§11.1 Границы/гигиена (см. §4.1):** `git diff --name-status 4c3bdb6 --
   arch/ src/ frontend/ deploy/ docker/` — ровно **132 пути** (124 M + 8 A,
   удалений нет), полный перечень §4.1; отдельно проверить
   `git diff --name-status df24736 -- arch/ src/ frontend/ deploy/ docker/` —
   ровно **2 пути**: A
   `src/tests/DataCluster.EtcdNode.IntegrationTests/Supervision/StopRepairLiveTests.cs`
   и M `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs`;
   `git diff --name-status 6a2323a df24736 -- arch/ src/ frontend/ deploy/
   docker/` — только 4 A-файла тестов частей 1–2 (production/канон/
   развёртывание не менялись с приёмки панели); `frontend/` пусто;
   `deploy/` (3 M) и `docker/` (1 M) изменены только коммитами этапа 14;
   `git diff --diff-filter=D --name-only 4c3bdb6 -- arch src deploy docker
   frontend` пуст; `git diff --check` пуст; `git status --short
   --untracked-files=all -- docs/superpowers/2026-12-20-etcd-gateway/stage-13`
   — только ожидаемые `plan-1.md`, `plan-2.md`, `plan-3.md`,
   `part2-plan-revision.md`, `part3-plan-revision.md`, `part-1-*.md`,
   `part-2-*.md`, `review*.md` (не коммитятся), `task-*-report.md`; старых
   `plan.md`/`part-1/plan.md` в каталоге нет; `git diff` по
   untracked-документам не использовать (N6).
2. **Grep-гейты §11.1.3:**
   Все `grep -rnI` по дереву выполняются с
   `--exclude-dir=bin/obj/.git/.idea/node_modules` (иначе ложные срабатывания
   по бинарникам и сгенерированным файлам; `stage-14/task-7-report.md` §7.6):
   - `git diff df24736 -- src | grep -nE '^\+.*(TODO|FIXME)'` — пусто;
   - `grep -rnI --exclude-dir=bin/obj/.git/.idea/node_modules -E 'Skip[[:space:]]*=|\[(Fact|Theory)\(Skip' src/tests/`
     — пусто;
   - `grep -rnI --exclude-dir=bin/obj/.git/.idea/node_modules -E 'newK|oldK|NextNumber|/etcd/nodes/<k>|/etcd/nodes/\{k\}|etcd-node-<k>|etcd-node-\$"\{k\}"|etcd-node-\{k\}|<i>-<k>-<n>|по k|least-k' arch/ src/ deploy/ docker/`
     — пусто (EXIT=1; контракт имён этапа 14, `stage-14/plan.md` §6.1 G1);
   - `grep -rnI --exclude-dir=bin/obj/.git/.idea/node_modules -E 'append-only|никогда не удаляется|история ВСЕХ|история выданных имён|все когда-либо выданные' arch/ src/ docs/superpowers/2026-12-20-etcd-gateway/spec.md`
     — пусто (EXIT=1; `/etcd/nodes/used/<name>` — текущий реестр,
     удаляется при очистке, `stage-14/plan.md` §6.1 G4);
   - `grep -rnI --exclude-dir=bin/obj/.git/.idea/node_modules 'ListRunningNodeIdsAsync\|RemoveNodeAsync(fullName, removeVolume: true' src/DataCluster.EtcdNode.Core/ src/DataCluster.EtcdNode.App/`
     — непусто (защита ключей только активными объектами, G5);
   - `grep -rnI --exclude-dir=bin/obj/.git/.idea/node_modules 'DllImport\|LibraryImport' src/ --include='*.cs'` — пусто
     (EXIT=1); `Directory.Packages.props` без изменений;
   - `grep -rnI 'Thread.Sleep'` по новым файлам `Bootstrap`, `Supervision`,
     `LiveEtcdNode*.cs` — пусто;
   - `grep -rnI 'EtcdTestPassword\|TestPassword\|PanelPassword'` по ним же —
     только объявления/использования в тестах/фикстурах, без строк
     логирования/вывода; значения в отчёт не переносить;
   - `grep -rnI 'ADMINPANEL_ETCD__ENDPOINTS' src/tests/DataCluster.AdminPanel.IntegrationTests/LiveEtcdNode*.cs`
     — пусто;
   - `grep -rnI 'LogWarning\|LogInformation\|LogError'` по тем же новым
     файлам — пусто (новый код не логирует пароль/PEM);
   - **`inspect` (N31):** `grep -rnI 'inspect'` по новым файлам `Bootstrap`,
     `Supervision`, `LiveEtcdNode*.cs` — только `docker [volume] inspect
     --format` с несекретными полями (`Id`, `State`, `State.Status`,
     `HostConfig.RestartPolicy`, `HostConfig.PortBindings`,
     `NetworkSettings.Ports`, `Mounts`, `Name`, `CreatedAt`), без сохранения
     полного вывода `docker [volume] inspect` в файл и без `Config.Env`
     (N4). `CreatedAt` для проверки времени создания томов (§2 п.2/5),
     `.Id` для сравнения `beforeId`/`afterId` и проверки отсутствия
     контейнера по ID разрешены (N31);
   - `grep -rnI 'etcdctl'` по новым файлам — пусто (N10);
   - **N13 канон:** `grep -rnI -E 'repair|Repair' arch/etcdnode` — пусто
     (EXIT=1); старые формулы `с сохранённым volume|сохранёнными volume|Тома надзор не уничтожает|переживает пересоздание|ключи очистить|восстановление окружения`
     в `arch/etcdnode` — пусто; `grep -rnI 'восстановление' arch/etcdnode/06-node-supervision.md arch/etcdnode/processes/b-node-supervisor.md`
     — пусто (EXIT=1; DR-«восстановление из слепка» в
     `03-restore.md`/`02-snapshots.md`/README/08 §3 — другой контекст,
     проверить вручную); новые формулы `Полная замена члена|REMOVING|CreatedRevision|etcd-node-<i>-<n>`
     присутствуют в каноне (11 файлов по объединению формул,
     `part3-plan-formulas.log`); полный лог `gate-grep-canon.log`;
   - `git diff 4c3bdb6 -- src | grep -nE '^\+.*(TimeSpan\.FromSeconds|Task\.Delay|Timeout|deadline)'`
     — только существующие значения/паттерны (30 с, 1 с/250 мс, 3 с/10 с,
     480 с в `MembershipProcessTests`); новых численных бюджетов нет;
     сверить с §3.2 п.7.
3. **§11.2 Release-сборка:** `dotnet build src/DataCluster.slnx -c Release`
   (лог `gate-build-release.log`): `Сборка успешно завершена`,
   `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`; собраны все проекты
   решения, включая оба интеграционных.
4. **§11.3 Семь юнит-серий** (`--no-build`, отдельная команда/лог
   `gate-unit-<Проект>.log` на проект): `DataCluster.Shared.Etcd.UnitTests`
   — **128**; `DataCluster.EtcdNode.UnitTests` — **549**; `Shared.Core` —
   70; `Shared.Docker` — **89**; `Shared.Metrics` —
   28; `AdminPanel` — 160; `StartupPanel` — 154; 0 failed / 0 skipped,
   итого **1178**, `EXIT=0`. Проверка `grep -nE '^(Passed|Failed)!' gate-unit-*.log` — ровно
   7 строк `Passed!` с 128/549/70/89/28/160/154, `Failed: 0`, `Skipped: 0`; строк `Failed!`/
   иных чисел/`Skipped > 0` нет.
5. **§11.4 `DataCluster.E2ePrepare` (уже пройден на `df24736`, не
   повторяется):** три образа `datacluster/etcdnode:dev`,
   `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev` собраны в
   `part-2-gates-report.md` §3 (`part2-gate-e2eprepare2.log`,
   `[PHASE] e2e-prepare: done in 71 s`, `EXIT=0`; обход
   `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages
   NUGET_AUDIT=false` при отказе записи в `~/.nuget/packages`, побочный
   `wwwroot/index.html` возвращён `git restore --`). Задача 4 проверяет
   наличие свежих образов (`docker image inspect`) и ссылается на отчёт;
   повторный прогон и пересборка образов требуются только при изменении
   production/канона, чего в задаче 2 нет.
6. **§11.5 Интеграционные серии** (по очереди, после каждой — телеметрия и
   зачистка; `--no-build`, логи `gate-integration-adminpanel.log`,
   `gate-integration-etcdnode.log`):
   - `AdminPanel.IntegrationTests` — `Passed! - Failed: 0, Passed: 12,
     Skipped: 0, Total: 12`, `EXIT=0`; 9 каталогов
     `/tmp/datacluster-adminpanel-it-dcadm-*` (8 существующих fixture-классов
     + живой `LiveEtcdNodeFixture`) с `reason.txt=success` и артефактами до
     удаления; контейнеров `dcadm-*`/сетей/томов прогона нет.
   - `EtcdNode.IntegrationTests` — `Passed! - Failed: 0, Passed: 96,
      Skipped: 0, Total: 96`, `EXIT=0` (95 база `df24736` =
      94 этапа 14 + `BootstrapPasswordLiveTests` задачи 1, +
      `StopRepairLiveTests` задачи 2; `MembershipProcessTests` адаптирован
      под `etcd-node-<i>-<n>`/новый member-ID/snapshots-only orphan,
      `RigGateway.ProbeAsync`/`RunUntilAsync`/`AutoReplace_DeadNode_NewMember`
      исправлены в `part-1-gate-fix-report.md`; `EtcdNodeLiveLeaderEnvironment`
      получил `MarkFailed`, число тестов этой правкой не изменилось);
      6 префиксов телеметрии `etcdl-it-*`, `etcdn-it-*`,
      `etcdn-services-*`, `etcds-it-*`, `etcdm-it-*` (непустой
      `etcd-seed.log`), `etcdb-it-*` (Bootstrap); контейнеров/
      сетей/именованных томов прогона нет; собственные анонимные
      dangling-тома (если появились) удалены own-only `docker volume rm`,
      diff томов с baseline пуст; чужие не тронуты. Проверка:
     `grep -nE '^(Passed|Failed)!' gate-integration-*.log` — ровно две
     строки `Passed!` с 12 и 96, `Failed: 0`, `Skipped: 0`; `EXIT=0`.
     Любой `Failed!`/`Skipped > 0` — провал гейта; повтор упавшего теста —
     только после анализа логов и формулировки причин (TESTS.md §5).
7. **§11.6 Бюджеты/скипы/секреты/TODO:** численные бюджеты не изменены
   (`HttpClient` 3/10 с, `nodeBootSec=60`, `nodeDeadSec=300`,
   `healthIntervalSec=15`, `scanIntervalSec=1`, `keepaliveSec=2`, watchdog
   `2/15`, snapshots `360/1/5/10/3/3/60`, `budgetSec=480` в
   `MembershipProcessTests`; новые ожидания — существующие поллинги ≤30 с с
   `Task.Delay(1000/250)`, без `Thread.Sleep` и новых чисел); в логах 9 серий
   (7 unit + 2 integration) `Skipped: 0`, `Failed: 0`, `EXIT=0`, по одной
   строке `Passed!` на лог; `TODO/FIXME` в
   диффе нет; grep-скан логов `/tmp/datacluster-stage13-checks/`, артефактов
   `/tmp/datacluster-*it-*` и отчётов на значения
   `TestPassword`/`EtcdTestPassword`/`PanelPassword` и фактических значений
   тестовых паролей (в отчёт не писать) — пусто; при попадании
   — маскировать лог, зафиксировать (как этап 12 §9.4), значения в отчёт не
   приводить; `git diff --check` пуст; `git status --short` — только
   ожидаемые пути §4.1 + документы `stage-13/`; чужие untracked
   (`src/.idea/` и т. п.) не трогать.

### 3.3. §11.7 Приёмка панели (уже пройдена на базе этапа 14, не повторяется)

Полный приёмочный прогон стартовой панели выполнен на `6a2323a` и принят:
[`../stage-14/task-7-report.md`](../stage-14/task-7-report.md) §7.5
(`/tmp/datacluster-stage14-accept-a47c3165-534d-49ed-bdbf-cb3856cbec05/`,
журнал `commands.log`, сеть `dc-net-stage14-accept-1798210442`, проект
`datacluster-stage14-accept`). Процедура — по `stage-9/plan.md` §6 п.7 и
`stage-9/task-4-report.md` R6.3 (`phase_monitor.py` по фактическим переходам,
диспетчер `accept_checks.py`, семантика `managed-ports`, нормализация
`foreign.diff`); харнесс адаптирован под динамические имена
`etcd-node-<i>-<n>`.

**Зафиксированные факты базы (сверяются, не перезапускаются):**
`run=Completed`, 13/13 шагов `Ok` в каноническом порядке
(`docker-check`, `already-running`, `cleanup-repeat`, `network`,
`tls-settings`, `seed-create`, `etcd-password`, `etcd-init`, `managed-nodes`,
`panel-ready`, `seed-exit`, `seed-remove`, `verify`); `etcd-password` detail
«пароль etcd принят seed», `managed-nodes` «3 из 3», `panel-ready`
«adminpanel Running, health healthy»; 3 managed в `$NET` с общим `<i>` и
уникальными `<n>`, без host-публикаций, `etcd-seed` удалён; auth etcd
(без кредов отказ, с `root` и паролем оператора `/etcd/config nodes=3`);
повторный `POST /api/start` 202 `already-running`, шаги 3–13 `Pending`, ID
контейнеров неизменны; `GET /api/export` 7 записей (`settings.json` с
паролем/network/nodeCount, без bootstrap/InternalClient, SAN/`ca.key` без
legacy `DNS:etcd-node-7`); `POST /api/stop` 200 `{"stopping":true}`, панель
exited, контур жив; own-only зачистка (`compose down --remove-orphans`,
4 контейнера/6 томов/сеть, три diff с precheck, grep/lsof пусто, финально
0 контейнеров, 3 сети `bridge/host/none`, тома = precheck); `[PHASE]` только
по фактическим переходам (`phase=start-run elapsed=77s`, сняты
`live/phase-start-run-logs.log`/`inspect.json` до удаления); секретов/PEM в
артефактах нет, полный `docker inspect` с `Config.Env` не сохраняется (N4).

**Проверки контракта панели по принятым отчётам (не дублируются):**

- **env контейнера `adminpanel`:** `ADMINPANEL_API__ENDPOINTS__0..N` =
  `https://<managedName>:8080` (фактические случайные имена
  `etcd-node-<i>-<n>` в порядке `CreatedRevision` из `/etcd/nodes/used/`) и
  `https://etcd-seed:8080` (`SeedLifecycleProcess.cs:210–231`,
  `AdminPanelSpecBuilder.cs:15–30`); инъекция
  `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT/KEY`,
  `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`; **нет**
  `ADMINPANEL_ETCD__ENDPOINTS__*` (спека §5.2, §6.2 «Панель»). В артефакты
  писать только имена ключей и булевы «присутствует/отсутствует» (значения
  секретов/PEM маскировать).
- **данные панели через API:** живой тест
  [`task-3-report.md`](task-3-report.md) §3–§5
  (`LiveEtcdNodeIntegrationTests.Panel_RealEtcdNode_DataViaApi_DiscoveryLive_Redaction_KeepsLastList`)
  и бутстрап пароля — [`task-1-report.md`](task-1-report.md) и
  `part-2-gates-report.md` §5: login → 204; `/api/overview`, `/api/etcd`
  (`members`/`endpoints`), `/api/workers` (непустые `instances` с
  `instance`/`url`), `/api/workers/etcdnode/effective-config` (`"source":"etcd"`)
  через фактический HTTPS-порт панели, без прямого доступа к etcd, с
  сохранением последнего списка discovery и redaction
  `key_pem`/`client_ca_key_pem`.

Если гейт §3.2 п.1 покажет правки production/канона/`deploy/`/`docker/` после
`6a2323a` (кроме уже принятых A-файлов тестов), приёмка панели считается
непроверенной на итоговом HEAD: стоп, доклад лиду, решение о повторном
прогоне принимается лидом, без самовольного перезапуска.

### 3.4. Шаг 9 — отчёт `stage-13/task-4-report.md`

Отчёт содержит: команды (с env-префиксом/обходами), ожидаемые и фактические
счётчики/`EXIT`, пути логов, телеметрию и зачистку, ссылки на принятую
приёмку панели (13/13 `Ok`), `E2ePrepare` и живые тесты частей 1–2,
бюджеты/скипы/секреты/TODO, отклонения/инфраструктурные обходы/
непроверенное; значения паролей/PEM не приводит. Готовность: все счётчики/
`EXIT=0`, границы ровно 132 пути (и 2 пути от `df24736`), приёмка панели
13/13 `Ok` зафиксирована без правок production/развёртывания, зачистка без
остатков, отчёт полон. Провал — несовпавший счётчик/`EXIT!=0`/красная
приёмка без зафиксированной причины или изменённый файл вне разрешённого
диффа. **Коммит (по указанию лида):**
`Этап 13, задача 4: финальные гейты §11 и отчёт — приёмка панели 13/13 Ok`.

## 4. Границы финального диффа, риски, откат, телеметрия

### 4.1. Полный перечень 132 путей от `4c3bdb6` (база `df24736` + задача 2)

Авторитетный список — вывод `git diff --name-status 4c3bdb6 --
arch/ src/ frontend/ deploy/ docker/` на итоговом HEAD (не дублируется
поимённо; полный список базы сохранён в
`/tmp/datacluster-stage13-checks/part2-gate-paths-total.txt`). Состав по
категориям (`part3-plan-breakdown.log`, `part3-plan-breakdown2.log`):

| Область | База `df24736` | После задачи 2 | Комментарий |
|---|---|---|---|
| `arch/` | 21 M | 21 M | 16 M `arch/etcdnode/**` + `arch/README.md` + 3 M `arch/startup-panel/**` + 1 M `arch/roadmap/infrastructure.md` |
| `deploy/` | 3 M | 3 M | `deploy/etcd/docker-compose.yml`, `deploy/etcd/etcd.env.example`, `deploy/tls/gen.sh` (этап 14) |
| `docker/` | 1 M | 1 M | `docker/etcdnode/Dockerfile` (этап 14) |
| `frontend/` | 0 | 0 | не меняется |
| `src/` production | 34 M + 1 A | 34 M + 1 A | A `EtcdNodeName.cs` (этап 14); M — часть 1/этап 14 |
| `src/tests/*.UnitTests` | 46 M + 2 A | 46 M + 2 A | A `VolumeInspectTests.cs` (часть 1), `EtcdNodeNameTests.cs` (этап 14) |
| `src/tests/*.IntegrationTests` | 18 M + 4 A | **19 M + 5 A** | +A `Supervision/StopRepairLiveTests.cs`; +M `EtcdNodeLiveLeaderEnvironment.cs` уже учтён в базе |
| **Итого** | **130 (123 M + 7 A)** | **132 (124 M + 8 A)** | удалений нет |

8 A-файлов: 5 частей 1–2 (`VolumeInspectTests.cs`,
`Bootstrap/BootstrapSeedEnvironment.cs`, `Bootstrap/BootstrapPasswordLiveTests.cs`,
`LiveEtcdNodeFixture.cs`, `LiveEtcdNodeIntegrationTests.cs`),
2 этапа 14 (`EtcdNodeName.cs`, `EtcdNodeNameTests.cs`),
1 задача 2 (`Supervision/StopRepairLiveTests.cs`).
2 M-файла задачи 2 от `df24736`:
`src/tests/DataCluster.EtcdNode.IntegrationTests/Supervision/StopRepairLiveTests.cs` (A)
и `src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeLiveLeaderEnvironment.cs` (M).
`EtcdNodeProvisioner.cs` не меняется задачей 2 (уже изменён в базе
`df24736` и входит в 132 пути).
`docs/superpowers/2026-12-20-etcd-gateway/stage-13/` — планы
`plan-1.md`/`plan-2.md`/`plan-3.md`, `part2-plan-revision.md`,
`part3-plan-revision.md`, `review*.md` (не коммитятся), отчёты
`task-*-report.md` и `part-1-*.md`/`part-2-*.md`; старых
`plan.md`/`part-1/plan.md` в каталоге нет (копии в
`/tmp/dc-stage13-plan-backup/`).

### 4.2. Риски части 3 и откат

- **Риск 1:** живой stop+замена может превысить бюджет 3×30 с или упасть
  из-за таймингов — не увеличивать бюджет молча; `[PHASE]`/телеметрия,
  анализ логов/канона, при необходимости стоп и согласование с лидом;
  перезапуск упавшего — только после анализа и согласия (TESTS.md §5).
- **Риск 2:** живой лидер/кворум: замена лидера etcd запрещена; гварды
   `ResumeAsync`/`DetectDeadReplacement` (`leaderId is { } leader`); при
   неопределённом
   лидере тест не должен ожидать замену — разбор логов, не ослабление.
- **Риск 3:** приёмка панели 13/13 `Ok` вычислена на `6a2323a`: при правках
   production/канона/`deploy/`/`docker/` после этой базы результат перестаёт
   покрывать итоговый HEAD — стоп, доклад лиду, решение о повторном прогоне
   принимает лид (без самовольного перезапуска харнесса).
- **Риск 4:** расхождение динамических имён в декларации панели:
   `ADMINPANEL_API__ENDPOINTS__0..N` строятся из `/etcd/nodes/used/` по
   `CreatedRevision`, статических `etcd-node-1..3` нет; для живых проверок
   брать фактический host-порт из inspect (декларация `AdminPanelSpecBuilder.cs:13`
   — 7080), не менять публикацию/канон/сеть, при недоступности доложить лиду.
- **Риск 5:** утечка секретов через полный `docker inspect`/`Config.Env` в
   приёмке/логи — только несекретные поля/маскированный env (N4), grep
   артефактов на `PRIVATE KEY`/пароли пуст.
- **Риск 6:** остатки контейнеров/томов/сетей/портов после серий —
   own-only зачистка, diff с precheck, ассерт чистоты; чужие не трогать.
- **Риск 7:** инфраструктура NuGet/registry/Docker (`~/.nuget/packages`
   access denied при `E2ePrepare`, недоступность `api.nuget.org` для
   `dotnet build`) — `/tmp`-обход из `AGENTS.md` с фиксацией в отчёте;
   `NUGET_PACKAGES=/tmp/datacluster-stage14-checks/nuget-packages
   NUGET_AUDIT=false` или `--no-restore` по сохранённым
   `obj/project.assets.json`; `wwwroot/index.html` восстановить к HEAD до
   финального diff-гейта.
- **Риск 8:** нестабильный/упавший тест серии — TESTS.md §5: разбор по
   логам/телеметрии, фиксация всех данных; нестабильность — отдельный пункт
   плана (новый субагент) и доклад лиду; `skip`/ослабление запрещены.
- **Откат части 3:** необратимых миграций/данных нет. `git revert` коммита
   задачи 2 удаляет новый live-тест и возвращает
   `EtcdNodeLiveLeaderEnvironment` к состоянию `df24736` (после части 2);
   отчёт задачи 4 не влияет на код. Полный откат этапа 13 с учётом этапа 14 —
   revert коммитов задач 0–6 и этапа 14 (`b8fc870`..`dec16ca`) или сброс
   ветки на `4c3bdb6` до мержа (контракт имён несовместим со старыми `k`,
   миграция не выполняется); тестовые etcd-контейнеры/тома/сети эфемерны;
   артефакты `/tmp` — own-only зачистка; `wwwroot/index.html`, если менялся
   `E2ePrepare`, восстановлен к HEAD.

### 4.3. Телеметрия части 3

- **Логи задач/гейтов:** `/tmp/datacluster-stage13-checks/`: `task2-green-build.log`,
   `task2-green.log`, `task2-green-full.log`; гейты задачи 4 —
   `gate-build-release.log`, `gate-unit-<Проект>.log`,
   `gate-integration-adminpanel.log`, `gate-integration-etcdnode.log`,
   `gate-boundaries.log`, `gate-grep-*.log`, `final/precheck-*`.
   Ранее принятые артефакты (не пересоздаются): `part2-gate-e2eprepare2.log`,
   `part2-gate-integration-*.log`, `part2-verify-*.log` и
   `/tmp/datacluster-stage14-accept-a47c3165-534d-49ed-bdbf-cb3856cbec05/`.
- **Телеметрия фикстур:** `etcdl-it-*` (StopRepair и прочие live-лидеры),
   `etcdm-it-*` (непустой `etcd-seed.log`), `etcdb-it-*` (Bootstrap), новые
   `dcadm-*` каталоги `/tmp/datacluster-adminpanel-it-dcadm-*` — снимаются до
   удаления: логи обоих потоков, санитизированный inspect (`State`/`Ports`/
   `RestartPolicy`/`Mounts`/`Name`/`Id`, без `Config.Env`/PEM — N4),
   `ps`/`network`/`volume`, `reason.txt=success|failed`,
   `README-cleanup.txt` при падении. Упавший сценарий сохраняет окружение;
   повтор — после анализа и согласия; чужие объекты не трогать.
- **Приёмка (база этапа 14):** `stage-14/task-7-report.md` §7.5,
   `commands.log`, `live/phase-timeline.json`, safed inspect/logs,
   `state-failed.json` при падении; `[PHASE]` только по фактическим
   переходам; секреты/PEM не печатать; при случайном попадании — маскировать
   лог и зафиксировать факт (как этап 12 §9.4), значения в отчёт не вносить.
- **Бюджеты:** не меняются; новые ожидания — только существующие паттерны
   поллинга ≤30 с с `Task.Delay(1000/250)`, без `Thread.Sleep`.

## 5. Спека → задачи части 3 и самопроверка

| Требование | Задача части 3 / этап | Проверка |
|---|---|---|
| §6.2 «Политика перезапуска» / Q1-a: остановленный managed — полная замена на живом контуре | 2; канон/код — 5/6 части 1, контракт имён — этап 14 | `StopRepairLiveTests` 1/0/0, новый member-ID/`<n>`/container ID/тома/RUNNING/auth, tombstone `REMOVING` + удаление `used`; политика `""/"no"` |
| §6.2 «Контракт имён»: `etcd-node-<i>-<n>`, `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>` = `<n>`, удаление при очистке, защита только активными контейнерами | 2 (живые assertions), этап 14 (канон/код/юниты) | `EtcdNodeName.TryParse`, `EtcdContourMembers.Build`, `CreatedRevision`, `CleanupOrphanKeysAsync`; grep-гейты §3.2 п.2 |
| §6.3 «Приёмка»: юнит-серии, `E2ePrepare` три образа, интеграция на свежем Release, приёмочный прогон панели | 4 | гейты §3.2: 128/549/70/89/28/160/154 = 1178, 12/96, 3 образа (база), приёмка 13/13 `Ok` (база этапа 14, §3.3) |
| §7 этап 13 «Интеграция и приёмка» | 2/4 + части 1–2 + этап 14 | все задачи 0–6 покрыты частями 1–3; финальный дифф 132 пути (2 пути от `df24736`) |
| §6.2 «Панель»: реальный контейнер AdminPanel, env без etcd-эндпоинтов, данные через API | 4 (сверка принятой приёмки), 3 части 2 (живой контур) | `ADMINPANEL_API__ENDPOINTS__0..N` с динамическими именами, login/`overview`/`etcd`/`workers`/export; §3.3 |
| §6.2 «Бутстрап пароля», «Аутентификация etcd», «Discovery», «Чтение ключей» | 1/3 части 2 + 4 (регрессия/приёмка) | живые тесты частей 1–2 (`task-1-report.md`, `task-3-report.md`, `part-2-gates-report.md`) и приёмка 7.1–7.7 |
| transient promote `not-in-sync` / `in sync with leader`, `RigGateway.ProbeAsync`, `RunUntilAsync`, `AutoReplace_DeadNode_NewMember` | принято в `part-1-gate-fix-report.md`, этап 14 | 95/0/0 на `df24736`, 96/0/0 после задачи 2; без правок production/рига в части 3 |
| N13, N22–N31 | 5/6 части 1 (N13,N22–N26,N28,N30), задача 2 (N27,N29,N31) | канон-grep, 132 пути, live-тест/гейты; полный перечень ниже |

- [x] **Покрытие:** задача 2 закрывает единственный оставшийся живой
   сценарий Q1-a (§6.2 политика/Q1-a) под контрактом `etcd-node-<i>-<n>`;
   задача 4 — финальные §6.3 и сверка принятой приёмки панели;
   все 7 покрытий §6.2 имеют задачи в частях 1–3 и этапе 14.
- [x] **Нет заглушек:** файлы/классы/env/assertions/команды/ожидаемые
   счётчики/откат заданы; задача 2 явно описывает изменяемый
   `EtcdNodeLiveLeaderEnvironment.cs` (N27), невыполнимость «красной на
   старом коде» после задач 5/6 и этапа 14 и characterizing-прогон без
   ослабления; `TBD` и неопределённых ссылок нет.
- [x] **Замечания N13/N22–N31:** N13 — все 13 файлов, места
   `01-agent.md:182–184`, `08-operability.md:62–63`,
   `b-node-supervisor.md:1,3–4,10–11` и полный grep (задача 5 части 1);
   N22 — формула running+health-silence/`NodeDeadSec` + 2 decision-теста
   (часть 1); N23 — tombstone `REMOVING` без очистки ключей при отказе
   member-add/контейнера/пароля, синхронный канон/код (часть 1); N24 —
   доработанные `RunningDriver`/`RecordingGateway`/`RecordingDelivery` и
   Arrange (часть 1); N25 — `CapturingEngine` с состояниями/счётчиками и 6
   Arrange (часть 1); N26 — обновлён
   `Add_LeaderUndefined_Transient_NoMemberAddOnLocalhost` на tombstone
   (часть 1); N27 — в задаче 2 изменяется
   `EtcdNodeLiveLeaderEnvironment.cs` (`MarkFailed`/`_failed`, счётчик не
   меняется), сказано прямо; N28 — `RemoveAsync` идемпотентен к «member not
   found», классификация already-absent/transient/permanent и unit-тест
   (часть 1); N29 — `thresholdUnix = oldSince ?? stopUnix`, `since_unix >=
   thresholdUnix` для нового имени, зафиксировано в §2 п.3/5; N30 — формула
   `leaderId is { } leader`, тест «лидер не определён → null» (часть 1);
   N31 — grep `inspect` разрешает `.Id`/`State.Status`/`HostConfig.
   RestartPolicy` и др., полный inspect не сохраняется (§3.2 п.2).
- [x] **Порядок/файлы:** 2 → 4; задача 2 меняет 1 новый + 1 существующий
   integration-файл; задача 4 — только отчёт; после задачи 2 дифф к
   `df24736` ровно 2 пути, к `4c3bdb6` — 132 пути, пересечений с уже
   принятыми файлами нет.
- [x] **Гейты измеримы:** Release 0/0, юниты 128/**549**/70/**89**/28/160/
   154 = 1178, интеграции 12/**96**, `E2ePrepare` три образа (база),
   приёмка 13/13 `Ok` (база), 132 пути, телеметрия/зачистка/скипы/секреты/
   TODO — с командами/ожидаемыми значениями; учтены инфраструктурные обходы
   `/tmp`, анонимные тома, чужие untracked, `.Id` в inspect, старые
   repair-формулы и контракт имён этапа 14.
- [x] **Непроверенное:** сборка/тесты задачи 2 и финальные гейты задачи 4
   не запускались; фактические `Passed!`, длительности, тексты ошибок и
   поведение `StopRepairLiveTests` проверяются исполнителями и фиксируются
   в отчётах; Q1-a под новым контрактом имён подтверждён чтением кода/канона
   и принятыми прогонами (`part-1-gate-fix-report.md`, `stage-14/task-7-report.md`),
   живой `docker stop` + замена на живом лидере — только задачей 2.
