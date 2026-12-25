# Этап 13, часть 1 — фундамент: телеметрия, канон и код «Полной замены члена»

Ветка задачи: `feat-etcd-gateway`, worktree
`.worktrees/feat-etcd-gateway`. База плана и дифф-гейтов части 1:
**`4c3bdb6`** (HEAD ветки на начало этапа 13; этапы 1–12 приняты и
закоммичены). Спека: [`../spec.md`](../spec.md). Черновик:
[`../draft.md`](../draft.md). Другие части этапа:
[`plan-2.md`](plan-2.md) — живые тесты бутстрапа, AdminPanel ↔ EtcdNode и
stop+замены (заготовка); [`plan-3.md`](plan-3.md) — живой stop+замена,
финальные гейты, приёмка панели и отчёт (заготовка). Части исполняются
строго последовательно. Отчёты исполнителей части 1:
`stage-13/task-0-report.md`, `task-5-report.md`, `task-6-report.md`.
Коммиты делает лид после ревью задачи; исполнители коммиты не делают.
**Статус: план части 1 на ревью.**

## Состав задач части 1

Порядок: **0 → 5 → 6**. Параллельных задач нет: 0 — первая по порядку
исполнения и не пересекается с остальными по файлам; 5 — канон spec-first
до кода; 6 зависит от 5 и меняет production/unit-тесты и интеграционный
риг `MembershipProcessTests`.

| Задача | Что делает | Файлы (состав) | Зависит от |
|---|---|---|---|
| 0 | `docker logs` со stderr в телеметрии `EtcdMembershipEnvironment` | 1 integration-файл (M) | —, первая |
| 5 | канон под Q1-a «Полная замена члена»: `arch/etcdnode/**` (13 файлов) + `arch/roadmap/infrastructure.md` (t05) | 14 канон-файлов (M) | 0 (порядок), спека §3.5/§6.2 |
| 6 | production-код и unit-тесты Q1-a + правка рига `MembershipProcessTests` | 9 production (M), 5 unit (4 M + 1 A), 1 integration (M) | 5 (spec-first) |

## 1. Цель и границы части 1

### 1.1. Цель

Заложить исполнимый фундамент этапа 13 «Интеграция и приёмка» (спека §1.2,
§2 п.7, §3.4–3.5, §4.3, §6.1–§6.3, §7; Q1-a «Полная замена члена»):

**Соотношение со спекой (N10):** актуальная `spec.md` уже содержит Q1-a
«Полная замена члена» — §1.2 (строки 50–57), §2 п.7 (88–96), §3.4–3.5
(156–196), §4.3 (260–261), §6.2 (401–408), §7 этапы 1/7/13 (433–435,
453–457, 483–485); слов `repair`/`надзор`/`пересозд` в ней нет. `spec.md`
обновлён отдельным субагентом по поручению пользователя и в части 1 не
переписывается. Старая repair-формулировка осталась только в рабочем
черновике `draft.md` (строки 74, 93, 258), который в части 1 не меняется.
Задачи 5/6 реализуют Q1-a по актуальной спеке; противоречия «спека старая»
нет.

1. Починить предсуществующий дефект телеметрии
   `EtcdMembershipEnvironment`: `docker logs` etcd пишутся в stderr, а
   `RunDockerAsync` возвращает только stdout, поэтому
   `/tmp/datacluster-etcdm-it-*` не создаётся. После задачи 0 каталог
   создаётся с непустым `etcd-seed.log`.
2. Привести канон `arch/etcdnode/**` (13 файлов) и запись `t05` в
   `arch/roadmap/infrastructure.md` в соответствие с Q1-a (спека §3.5/§6.2)
   целиком, без остаточных repair-формулировок: остановленный, умерший или
   отсутствующий managed-контейнер заменяется полностью; старый member
   выводится, новый добавляется learner'ом с новым member-ID и следующим
   номером `k` (`newK > oldK`), затем catch-up/promote; для нового члена
   всегда создаются новый контейнер и новые data/snapshots-тома; старые
   контейнер и тома удаляются только при достоверной атрибуции; чужие и
   неатрибутированные тома не трогаются.
3. Реализовать Q1-a в production-коде (9 файлов, включая типизированные
   `StatusCode`/`Body` у `EtcdHttpException`) и unit-тестах (драйвер,
   `MembershipDecisions`, `MembershipProcess` и инструментарий объёма
   `Shared.Docker`), обновить интеграционный риг `MembershipProcessTests`
   под новый `NodeSupervisor`, новый `k`/member-ID и snapshots-only сироту.
   Живые тесты задач 1/3/2 и финальная приёмка в часть 1 не входят.

### 1.2. Критерий готовности части 1

Часть 1 принята, когда одновременно выполнено:

1. **Задача 0:** тест `SeedBootstrapIntegrationTests` зелёный (1 passed),
   создан непустой `/tmp/datacluster-etcdm-it-<RunTag>/etcd-seed.log`;
   изменён только `EtcdMembershipEnvironment.cs`; поведение teardown и
   бюджеты не изменены; счётчик EtcdNode.IntegrationTests остаётся 94.
2. **Задача 5:** 13 файлов `arch/etcdnode/**` и
   `arch/roadmap/infrastructure.md` (t05) обновлены под Q1-a;
   `grep -rn -E 'repair|Repair' arch/etcdnode` пуст (EXIT=1); старые формулы
   «с сохранённым volume», «сохранёнными volume», «Тома надзор не
   уничтожает», «переживает пересоздание», «ключи очистить» в
   `arch/etcdnode/**` отсутствуют; `grep -rn 'environmentMissing'` пуст;
   grep `пересозд` чист по managed-местам (допустимы только
   external/seed/e-services); обязательные новые формулы по файлам
   присутствуют (цикл п.6 зелёной фазы задачи 5 — пустой stdout); `git diff
   --check` пуст; иерархические ссылки не нарушены; все 13 файлов
   `arch/etcdnode/**`, все места N13 и t05 обновлены (таблица задачи 5);
   `grep -nE 'надзор лидера|поднимает только другой EtcdNode|механику
   перезапуска EtcdNode' arch/roadmap/infrastructure.md` пуст (EXIT=1).
3. **Задача 6:** 9 production-файлов реализуют Q1-a по контракту §2;
   `EtcdNodeProvisioner.cs` и остальные production-файлы не изменены;
   `EtcdGateway.cs` меняется только добавлением `StatusCode`/`Body` в
   `EtcdHttpException`; `Shared.Docker.UnitTests` — **89/0/0**,
   `EtcdNode.UnitTests` — **537/0/0** (+10 фактов драйвера, +4
   MembershipDecision, +12 MembershipProcess-случаев, +4 Shared.Docker);
   обновлены существующие
   тесты старой семантики, включая `Add_LeaderUndefined_Transient_
   NoMemberAddOnLocalhost` (ждёт tombstone `REMOVING`, N26) и decision-тесты
   (поля факта и известный не-лидер, N22/N30); фейки `RunningDriver`,
   `RecordingGateway`, `RecordingDelivery`, `CapturingEngine` и `FakeEngine`
   (`EtcdNodeProvisionerProbeTests`) доработаны (N1/N24/N25);
   `MembershipProcessTests` обновлён под Q1-a без изменения числа тестов;
   `git diff --check` пуст.
4. **Гейты части 1** (после задач 0, 5, 6; на свежем Release): Release-
   сборка `src/DataCluster.slnx` — 0 предупреждений / 0 ошибок; семь
   юнит-серий `--no-build` — **126/537/70/89/28/160/154** (0 failed /
   0 skipped); интеграционная серия `EtcdNode.IntegrationTests`
   `--no-build` — **94/0/0** (новые live-тесты ещё не добавлены; правка
   `EtcdMembershipEnvironment` и `MembershipProcessTests` проверена),
   телеметрия `etcdm-it-*` непустая, зачистка без остатков; полные логи в
   `/tmp/datacluster-stage13-checks/` (`task0-*`, `task5-*`, `task6-*`,
   `part1-gate-*`).
5. **Границы диффа части 1:** относительно `4c3bdb6` — ровно **30 путей**
   (29 M + 1 A, удалений нет): 14 M канон (13 M `arch/etcdnode/**` + 1 M
   `arch/roadmap/infrastructure.md`), 9 M production, 1 A + 4 M unit,
   2 M integration (`EtcdMembershipEnvironment.cs`, `MembershipProcessTests.cs`).
   `deploy/`, `docker/`, `frontend/` и прочие файлы вне состава не изменены.
   `docs/superpowers/2026-12-20-etcd-gateway/spec.md` уже изменён в рабочем
   дереве отдельным субагентом по поручению пользователя (обновление под
   Q1-a) и в 30 путей части 1 не входит; гейт диффа части 1 ограничен
   `arch/ src/ frontend/ deploy/ docker/` (docs не входит), откатывать/править
   `spec.md` в части 1 нельзя.
6. Отчёты `task-0-report.md`, `task-5-report.md`, `task-6-report.md`
   содержат команды, ожидаемые/фактические счётчики, `EXIT`, пути логов,
   телеметрию/зачистку, отклонения и непроверенное. Правки по ревью плана
   и кода — точечные; любая правка после апрува аннулирует его.

### 1.3. Что не делается в части 1

- Живые тесты задач 1 (`Bootstrap/…`), 3 (`LiveEtcdNodeFixture`/
  `LiveEtcdNodeIntegrationTests`) и 2 (`Supervision/StopRepairLiveTests`,
  правка `EtcdNodeLiveLeaderEnvironment.cs`) — части 2/3.
- Финальная приёмка стартовой панели, обновление проверок env/API панели и
  отчёт `task-4-report.md` — часть 3 (задача 4).
- Не меняются `EtcdContainerFixture`, `FakeEtcdNodeAgent`, `PanelFactory`,
  `TestPki`, `EtcdNodeEnvironment`, `EtcdNodeServicesEnvironment`,
  `SettingsFromEtcdTests`, `SingleLeaderTests`, проектные `.csproj`,
  `Directory.Packages.props`, `Directory.Build.props`, `stage-13/review*.md`,
  планы/ревью других этапов. `spec.md` в части 1 не правится: он уже
  обновлён под Q1-a отдельным субагентом по поручению пользователя (см.
  §1.1); `draft.md` — рабочий черновик, старая формулировка осталась только
  в нём и в части 1 не меняется.
- Не добавляются новые production-фикстуры, harness-проект, NuGet-пакеты,
  ключи etcd, численные бюджеты/таймауты/циклы, P/Invoke, тестовые проекты.
  Вне объёма — реализация roadmap `t04`–`t06` (в части 1 только правка
  формулировки `t05` в `arch/roadmap/infrastructure.md` задачей 5),
  `/api/s3worker/*`, `/api/pg/*`, восстановление из бэкапа, UI-драйвер,
  `tcp://`/`ssh://` Docker, удалённый Docker-хост, Linux
  `host.docker.internal`.

## 2. Контракт Q1-a «Полная замена члена» (единый для задач 5 и 6)

**Q1-a «Полная замена члена» (спека §1.2, §2 п.7, §3.5, §6.2):**
остановленный или умерший managed-контейнер
удаляется; взамен **ВСЕГДА** создаётся новый контейнер (новый container ID)
с новыми data/snapshots-томами; старые контейнер и тома удаляются только при
достоверно установленной принадлежности умершему/выводимому контейнеру;
чужие/неатрибутированные не трогаются. Старый member выводится
(`member remove`), новый member добавляется learner'ом с новым member-ID и
следующим `k` (`newK > oldK`), затем catch-up/promote → `RUNNING`. Новый
`k`/member-ID/контейнер/тома никогда не переиспользуют старые.

**Факты наблюдения (N22):** `ManagedDeadFact` получает в конец записи
`bool ContainerNotRunning = false`, `bool DockerInspectionSucceeded = false`;
`EnvironmentMissing` остаётся диагностическим и в формуле не участвует.
`NodeSupervisor.ObserveAsync`:

- `InspectNodeAsync` вернул `!IsSuccess` → факт НЕ добавляется, замена НЕ
  запускается, метод возвращает `Result.Failed(inspect.Error!)` (слепой тик
  без действий);
- при успешной инспекции: `DockerInspectionSucceeded=true`,
  `ContainerNotRunning = inspect.Value is null or { Running: false }`
  (положительный факт остановки/отсутствия), `EnvironmentMissing =
  ContainerNotRunning` (только диагностика);
- running-контейнер с проваленной health-пробой — проблема с
  `ProblemSinceUnix`, `DockerInspectionSucceeded=true`,
  `ContainerNotRunning=false`, `EnvironmentMissing=false`.

**Формула `DetectDeadReplacement` (N22, N30):**
`ProblemSinceUnix is { } since && DockerInspectionSucceeded &&
(ContainerNotRunning || nowUnix - since >= nodeDeadSec) &&
leaderId is { } leader && member.Id != leader`.
Следствия: положительно остановленный/отсутствующий не-лидер — немедленный
кандидат на ближайшем тике без ожидания `NodeDeadSec`; running+health-
молчание — кандидат только при `now - since >= nodeDeadSec`; слепая
инспекция (`DockerInspectionSucceeded=false`) — кандидата нет никогда,
включая после `NodeDeadSec`; `leaderId == null`, лидер etcd и health-silence
до порога — кандидата нет; из нескольких кандидатов берётся минимальный
`k`. `MembershipProcess.TickAsync` перед заменой имеет healthy лидера/кворум
(успешный `StatusFailoverAsync` и известный `LeaderMemberId`); `ResumeAsync`
при `member.Id == leaderId` или неопределённом лидере возвращает Failed без
`member remove`/`RemoveNodeAsync`, при положительно остановленном/отсутствующем
не-лидере — полная замена (`RemoveAsync`; новый `k`/member-ID — только
следующим тиком); running — пароль/promote как прежде. Общего
раннего выхода TickAsync при `LeaderMemberId == null` для обычного недобора
не вводить: `AddAsync` записывает листы, `member add` при неизвестном лидере
терминально не проходит, и листы нового `k` становятся tombstone `REMOVING`
(N26).

**`RemoveAsync(k, memberId, phase, removeVolume, keepTombstone, ct)` (N23,
N28):** единственное правило чистки ключей — явный флаг `keepTombstone`.
Порядок: `member remove` через клиентский URL лидера etcd → при успехе или
absent (член уже отсутствует) `driver.RemoveNodeAsync(k, removeVolume)` (контейнер + только
атрибутированные тома) → если `keepTombstone:true`, записать/сохранить
`/etcd/nodes/<k>/state = REMOVING` и НЕ вызывать `CleanupKeysAsync`
(tombstone и placed_on живут до следующего `k`); если `keepTombstone:false`
(только перебор `removing`), удалить ключи `CleanupKeysAsync`; `phase` ключи
не выбирает. `keepTombstone:true` передаётся для `replacing` и для отката
неудавшегося добавления; `false` — только для перебора. Идемпотентность по
факту: ошибка `member remove` классифицируется так:

- **член уже отсутствует** — `EtcdHttpException` с `Body`, содержащим
  «member not found» (без учёта регистра; проверка по типизированным
  `StatusCode`/`Body`), или подтверждённое исчезновение члена
  (`fresh is null`): считать вывод состоявшимся, продолжить
  `driver.RemoveNodeAsync` и tombstone/чистку по флагу;
- **transient** — любая не-`EtcdHttpException` ошибка (`EtcdUnreachableException`,
  `HttpRequestException`, `TimeoutException`, отмена/`OperationCanceledException`
  не по вызывающему токену, `ApplicationException` резолва лидера
  `EtcdLeaderEndpoint.ResolveAsync`/недоступность лидера etcd) и
  `EtcdHttpException` со `StatusCode` 408/429/5xx (кроме явного «member not
  found»): вернуть Failed, НЕ удалять контейнер/тома и НЕ менять ключи,
  повтор следующим тиком;
- **постоянный отказ etcd** — прочий `EtcdHttpException` (4xx: 400/401/403/404
  и т.п., кроме body «member not found»): вернуть Failed без удаления
  контейнера/томов и без удаления ключей; для promote это терминальное
  условие отката (см. ниже). Если при откате `member remove` сам вернул
  постоянный/transient отказ, ресурсы сохраняются для разбора/повтора,
  tombstone не теряется.

**Полный поток замены:** `TickAsync` по `DetectDeadReplacement` →
`RemoveAsync(oldK, oldMemberId, "replacing", removeVolume:true,
keepTombstone:true)`; старый member выведен, старый контейнер и
атрибутированные тома удалены, старые ключи — tombstone `REMOVING`.
Следующий тик `AddAsync`: `newK = NextNumber(managed + nodes)` (tombstone в
`nodes` даёт `newK > oldK`); `member add` нового узла learner'ом (peer-urls
`http://etcd-node-<newK>:2380`, новый member-ID) → листы
`/etcd/nodes/<newK>/{state=PROVISIONING,placed_on}` → новый контейнер
`etcd-node-<newK>` и новые тома `etcd-node-<newK>-data`/`-snapshots` через
`EtcdNodeProvisioner` → health → пароль → catch-up/promote → `RUNNING`; после
успешного нового члена `CleanupOrphanKeysAsync` сносит старый tombstone (нет
члена, нет docker-объекта). Tombstone `REMOVING` не участвует в выборе
размещения.

**Отказы `AddAsync` (N23):**

- `member add` не прошёл (включая недоступность лидера до RPC): у нового `k`
  уже записаны листы — перевести state в `REMOVING` (tombstone без
  `member remove`, ключи НЕ удалять), тик Failed; следующий тик получает
  новый номер.
- контейнер не поднялся терминально (`EnsureNodeAsync`/бюджет `NodeBootSec`)
  или пароль терминально не доставлен: member уже есть —
  `RemoveAsync(newK, addedMember.Id, "removing", removeVolume:true,
  keepTombstone:true)`: `member remove` нового, удалить новый контейнер и
  его атрибутированные тома, оставить tombstone `REMOVING` нового `k`;
  повтор следующим тиком с `newK+1`. Ключи нового `k` не очищаются.

**Promote:** transient-отказ (`not-in-sync`/отстающий learner, недоступность
лидера etcd, HTTP 408/429/5xx/транспортная ошибка, гонка already-voting —
сверка по факту до вызова) НЕ удаляет member/контейнер/тома: сохранить
`PROVISIONING`, вернуть Failed и повторить promote следующим тиком.
`fresh is null` (член подтверждённо исчез) или постоянный отказ etcd (не
transient) → откат `RemoveAsync(newK, memberId, "removing", removeVolume:true,
keepTombstone:true)`; `RemoveAsync` идемпотентно переживает «member not
found». Новых численных бюджетов catch-up не вводить.

**Надзор и драйвер:** `NodeSupervisor.RepairAsync` удаляется; supervisor
только наблюдает, отдаёт факты и ведёт orphan-cleanup. `ReconcileLoop`:
наблюдение → `MembershipProcess` (полная замена) → orphan-cleanup. Драйвер:
running-контейнер `EnsureNodeAsync` — no-op; stopped/exited — Failed без
старта, создания и удаления томов; существующий Swarm-сервис — Failed без
создания сервиса/томов. Для нового `k` перед созданием проверить
существование `etcd-node-<newK>-data`/`-snapshots` (`GetVolumeLabelsAsync`
по каждому): `Success(null)` — тома нет (404), `Success(словарь)` — том
существует (в т.ч. пустой словарь для тома без меток); существующий с меткой
`etcdnode=member` атрибутирован старому/умершему managed-контейнеру —
удалить и создать новый; существующий без метки `etcdnode=member` (пустой
словарь/метки без `member`) — Failed без удаления/переиспользования;
отсутствующие тома создаются заново.

**Атрибуция томов при `RemoveNodeAsync(removeVolume:true)`:**

- Plain: ДО `StopContainerAsync`/`RemoveContainerAsync` на каждом движке
  снять `InspectContainerAsync(etcd-node-<k>)`; успех — сохранить
  `VolumeMounts`; 404 — контейнера нет (монтов-кандидатов нет); иной отказ
  инспекта — `Failed` без удаления контейнера/томов/ключей.
- Кандидаты томов для `k`: `VolumeMounts` снятого контейнера ∪
  `{etcd-node-<k>-data, etcd-node-<k>-snapshots}` (работает и когда
  контейнера уже нет — замена отсутствующего, откат до создания контейнера,
  snapshots-only сирота).
- Том удаляется, только если он существует (`GetVolumeLabelsAsync` вернул
  не null — словарь, возможно пустой), его имя входит в кандидаты и словарь
  содержит `etcdnode=member`; `Success(null)` — строго 404 (тома нет),
  существующий том без меток (`Success(пустой словарь)`), метки без
  `etcdnode=member` и тома вне кандидатов не трогаются. Ошибка
  `GetVolumeLabelsAsync`/отсутствие у движка `IDockerVolumeInspector` —
  Failed без удаления тома.
- Swarm: до `RemoveServiceAsync` снять mounts running-таска сервиса
  `etcd-node-<k>` (manager `ListTasksAsync` → `ContainerId`/`Host` →
  `_nodeEngines[Host].InspectContainerAsync(ContainerId)`; нет running-таска
  или 404 — mounts пусты; отказ `ListTasksAsync`/иной отказ инспекта —
  Failed без `RemoveServiceAsync`/удаления);
  после удаления сервиса применить тот же предикат на каждом движке
  `_nodeEngines.Values` и manager-движке; `removeVolume:false` тома не
  трогает.
- `ParseNodeK` в supervisor и `MembershipProcess`, а также
  `ListNodeObjectsAsync` разбирают оба суффикса `-data` и `-snapshots`;
  snapshots-only сирота (контейнера нет) удаляется по предикату: имя из
  фиксированных кандидатов + метка `etcdnode=member`. `ListVolumesAsync`/
  `ListNodeObjectsAsync` — только перечисление кандидатов, не удаление.

**Инструмент атрибуции (Shared.Docker):** в `DockerContainerInspect` —
nullable `IReadOnlyList<string>? VolumeMounts = null`; в `DockerEngine` —
`ContainerInspectDto.Mounts` (`ContainerMountDto.Type`, `.Name`), заполнение
`VolumeMounts` для `Type=="volume"` с непустым `Name`; новый
`IDockerVolumeInspector.GetVolumeLabelsAsync(name, ct)` (GET `/volumes/{name}`
→ существующий том: `Success(Labels ?? new Dictionary<string, string>())` —
не-null словарь, даже если в JSON `"Labels": null`; 404 → `Success(null)`;
иная ошибка → Failed), `DockerEngine` его реализует. Драйвер получает
интерфейс явным кастом `engine as IDockerVolumeInspector`; без него — Failed
с явной ошибкой, без удаления/переиспользования тома.

## 3. Задача 0 — телеметрия `EtcdMembershipEnvironment`

**Цель:** `docker logs` etcd (stderr) попадают в `etcd-seed.log`, ошибка
teardown диагностируется, а не глушится.

**Файл (единственный изменяемый):**
`src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs`
(`DisposeAsync:106–147`, `RunDockerAsync:340–356`, `DockerLogsAsync:358–359`).
**Не менять:** поведение teardown (`DeleteAsync(TestPrefix)`, dispose),
`RunDockerAsync`, бюджеты, прочие файлы.

**Точные изменения:**

1. `DockerLogsAsync(string name)` — запускать
   `docker logs --tail 20000 {name}` с `RedirectStandardOutput=true` и
   `RedirectStandardError=true`, читать оба потока асинхронно
   (`ReadToEndAsync(CancellationToken.None)`) до `WaitForExitAsync`, при
   `ExitCode != 0` вернуть `""`, иначе `stdout + stderr`. Никаких новых
   таймаутов; `RunDockerAsync` не менять (им пользуются `ps`/`volume`).
2. В `DisposeAsync` пустой `catch (Exception)` заменить на запись
   `{telemetryDir}/telemetry-error.txt` с `ex.ToString()`; вложенный
   `catch (Exception)` оставляет teardown продолжающимся. Пароль в
   `docker logs` не входит; PEM в файл ошибки не добавлять.
3. Обновить комментарий о захвате stdout+stderr; логику логирования и
   teardown не менять.

**Красная фаза:** запустить существующий тест (лог `task0-red.log`):
`dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~SeedBootstrapIntegrationTests"`
(env-префикс гейтов §6 — при самой команде). Ожидается `Passed! - Failed: 0,
Passed: 1, Skipped: 0, Total: 1`, `EXIT=0`, но `ls -d /tmp/datacluster-etcdm-it-*`
пуст (`EXIT=1`): телеметрия не создана. Контейнер после теста удалён
фикстурой; если остался — own-only удалить только свой.
**Зелёная фаза:** пересобрать тестовый проект Release отдельной командой
(`task0-green-build.log`, `EXIT=0`, 0 предупреждений/ошибок), затем тот же
прогон `--no-build` (`task0-green.log`): 1/0/0, `EXIT=0`; новый каталог
`/tmp/datacluster-etcdm-it-<RunTag>` с непустым `etcd-seed.log`,
`telemetry-error.txt` отсутствует; контейнеров/сетей/томов `etcdm-*` нет.
При пустом логе — разобрать `docker logs`/`telemetry-error`, тест не ослаблять.

**Критерий:** готово — каталог и непустой лог, 1/0/0, изменён один файл;
провал — другой файл, изменён бюджет/teardown, лог пуст/каталога нет.
**Коммит лида:** `Этап 13, задача 0: телеметрия EtcdMembershipEnvironment — docker logs со stderr`.

## 4. Задача 5 — канон под Q1-a (spec-first)

**Цель:** все 13 файлов `arch/etcdnode/**` и запись `t05` в
`arch/roadmap/infrastructure.md` описывают Q1-a и не содержат старых
repair/same-k/«том переживает пересоздание» формулировок. Канон меняется ДО
production-кода. Линии базы `4c3bdb6`; после задачи 0 они не сдвигаются
(задача 0 меняет только тестовый файл).

**Точный состав правок по файлам (включая все места N13):**

1. `arch/etcdnode/06-node-supervision.md`: вступление строки 1–11 — убрать
   «восстановление окружения» как функцию supervisor: наблюдение живости и
   orphan-cleanup, полную замену managed-члена ведёт `MembershipProcess`;
   §1 (30–35) — факты наблюдения
   (`DockerInspectionSucceeded`, `ContainerNotRunning`, `ProblemSinceUnix`,
   `EnvironmentMissing` как диагностика) и формула §2 контракта; заголовок §2
   (37) и весь блок 37–54 — «Полная замена managed-члена»: положительный
   docker-факт остановлен/отсутствует → `member remove` старого (не лидер;
   healthy лидер/кворум) → удалить старый контейнер и атрибутированные тома →
   tombstone `REMOVING` → следующий тик новый learner с новым member-ID/
   `newK > oldK` → новый контейнер/новые тома → health/пароль/catch-up/
   promote → `RUNNING`; строка 51 — полная замена не «воскрешает» старый
   member-ID/том; 52–54 — seed/external не заменяются. §3 (56–67) — orphan-
   cleanup сносит объекты без члена и тома, достоверно принадлежавшие
   умершему/выведенному контейнеру; живые/чужие не трогает. §4 (69–77) —
   один структурный шаг за тик вместо repair-шага; тома живого члена
   неприкосновенны, тома умершего удаляются при атрибуции; supervisor
   состав не меняет. §5 (79–92, строки 83, 91–92): managed после stop —
   полная замена контейнера/томов/члена силами лидера через
   `MembershipProcess`; seed/external — владелец/терминально; таблица и
   правила без `repair`.
2. `arch/etcdnode/04-placement.md`: §2 строки 28–48 — `<k>` сквозной,
   замена получает следующий `k` (`newK > oldK`); тома `-data`/`-snapshots`
   создаются новые при каждой замене, старые удаляются при достоверной
   атрибуции; строка 29 — «создание/замена managed-узла» (убрать
   «пересоздание»); строка 41 — убрать «data-dir старого при возврате»;
   строка 44 — остановленный managed-узел заменяется полностью (не repair
   лидера), ссылка на 06 §5/h §3. (Формулировка «переживает пересоздание» —
   в `01-agent.md:41`, правится item 8.)
3. `arch/etcdnode/processes/b-node-supervisor.md` (N13, N5): заголовок
   строка 1 — `# B. NodeSupervisor (наблюдение и orphan-cleanup)`; обзор
   3–4 — только наблюдение живости и снос осиротевших docker-объектов,
   полную замену ведёт `MembershipProcess`; 10–11 — наблюдение ДО
   `MembershipProcess`, orphan-cleanup после него, слово
   repair/«восстановление окружения» убрать; **B1 19–29** — положительный
   факт: при успешной docker-инспекции `DockerInspectionSucceeded=true`,
   `ContainerNotRunning = inspect.Value is null or { Running: false }`,
   `ProblemSinceUnix` — метка первого наблюдения, `EnvironmentMissing =
   ContainerNotRunning` только диагностика; слепая инспекция
   (`!inspect.IsSuccess`) — Failed-тик без факта и без замены; факт в A3
   передаётся в новой форме (те же поля, что в §2 контракта);
   B2 30–39 — supervisor наблюдает положительный факт и передаёт его
   в membership, сам не создаёт тот же `k` заново и не поднимает старый
   контейнер/том; полная замена по контракту §2; B3 40–44 — атрибутированный снос
   умершего/выведенного и snapshots-only, состав/объекты перечитываются;
   финальный инвариант 47–49 — слепая инспекция: тик Failed без действий;
   тома живого/чужого неприкосновенны, тома умершего — только по атрибуции.
4. `arch/etcdnode/processes/h-node-stop.md`: §3 48–50 и §5 70–80, строки
   48, 50, 76, 78–79 — managed после stop: полная замена контракта §2
   (`member remove` старого, удаление старого контейнера/томов, новый
   learner/новый `member-ID`/`newK > oldK`, новый контейнер/тома,
   catch-up/promote); заголовок §5 — «Связь с seed-self-stop и полной
   заменой»; stop+полная замена = штатная замена контейнера/томов/члена,
   в т.ч. применение нового серта. Упоминания repair и «пересоздаёт»
   (строки 48, 76) убрать.
5. `arch/etcdnode/05-membership.md` (N22, N23, N13): §1 гейт healthy лидера
   и одна структурная операция; §2 25–53 — новый learner с новым member-ID/
   `newK > oldK`, контейнер/новые тома, health/пароль/catch-up/promote;
   отказы: member-add не прошёл — листы в tombstone `REMOVING`, ключи НЕ
   удалять; контейнер не поднялся/пароль не доставлен — member remove
   нового + удалить новый контейнер/атрибутированные тома + tombstone
   `REMOVING`, повтор с новым номером; transient promote (not-in-sync/5xx/
   транспорт/недоступность лидера) — сохранить learner/контейнер/тома и
   `PROVISIONING`, ретрай; откат только при исчезнувшем члене/постоянном
   отказе; §3 55–62 — перебор `removing` чистит ключи (`keepTombstone:false`)
   и атрибутированные тома; §4 64–80 — заменить старую формулировку 66–73
   на формулу §2 контракта с дословным заголовком/формулой «Полная замена
   члена» и полями `DockerInspectionSucceeded`, `ContainerNotRunning`:
   stopped/absent немедленно, running+health-silence после `NodeDeadSec`,
   слепая инспекция без кандидата, лидер не заменяется/лидер неизвестен —
   ждать выборы; полная замена по §2 контракта, tombstone старого `k` до
   нового; §5 82–92 — tombstone
   сохраняется до доводки состава, orphan-cleanup ключей только после
   успешного нового члена; §6 94–106 — резюм `PROVISIONING`: running —
   пароль/promote; stopped/absent не-лидер — полная замена (без
   `EnsureNodeAsync` того же `k`), лидер/неизвестный лидер — Failed без
   удаления; строку 104 «После пересоздания контейнера пароль выдаётся
   заново» заменить на «новому контейнеру пароль выдаётся заново»; убрать
   repair/старый том/старый member-ID.
6. `arch/etcdnode/processes/a-membership.md`: A0 кворум/лидер; A2 резюм
   `PROVISIONING` (running — пароль/promote; stopped/absent не-лидер —
   полная замена, лидер/неизвестный лидер — Failed без remove/node remove);
   A3 28–30 — формула с полями `DockerInspectionSucceeded`,
   `ContainerNotRunning` и дословно `newK > oldK` и полная замена:
   `member remove` старого → удалить старый контейнер/атрибутированные
   тома → tombstone `REMOVING` → недобор следующим тиком; A4 перебор —
   `keepTombstone:false`; A5 33–53 — новый learner/новый `k` (дословно
   `newK > oldK`)/новый контейнер/новые тома/health/пароль/promote;
   member-add отказ → tombstone `REMOVING` без очистки; отказ контейнера/
   пароля → member remove нового + удалить новый контейнер/тома + tombstone
   `REMOVING`, повтор новым номером; transient promote не удаляет; A6 54–56
   — ключи-сироты чистятся после успешной доводки, tombstone старого `k`
   удаляется только после нового члена; в тексте нет «ключи очистить» при
   отказе добавления.
7. `arch/etcdnode/processes/enums.md`: §1 таблица 13–17 — `REMOVING` также
   tombstone старого/неудавшегося `k` (ключи сохраняются до следующего
   номера; вывод перебора/полная замена); `PROVISIONING` — новый learner,
   новый контейнер (создан заново)/новые тома; `RUNNING` — voting +
   подтверждённый auth; строка 21 — заменить на «`UNREACHABLE` само по себе
   не влечёт замены»; добавить/описать переходы согласно A;
   §3 строка 37 — managed всегда создаётся/заменяется/выводится с новым
   member-ID/`k`/контейнером/томами, старые не переиспользуются; §4
   строки 46–51 — `replacing`/`removing`/`add-learner`/`promoting` с Q1-a и
   tombstone; §5 строка 61 — managed-роль создан/заменён агентом-лидером,
   заменяется полностью доводкой, same-k не поднимается; строки 65–66 —
   подъём managed по 06 §5/полной замене.
8. `arch/etcdnode/01-agent.md` (N13, N6): §1 строка 29 — роль `managed`
   заменить «создаётся/пересоздаётся лидером» на «создаётся/заменяется
   лидером»; строки 36–38 —
   остановленный managed-узел поднимает полная замена члена (не repair
   лидера); строки 39–42 — тома `/etcd-data`/`/snapshots` новые при замене,
   старые удаляются при достоверной атрибуции, «переживает пересоздание»
   (строка 41) убрать; §3 строки 182–184 (место N13 `182–184`): применение
   нового серта managed — полная замена члена/контейнера/новых томов через
   `MembershipProcess`, seed/external — владелец; слово repair убрать.
9. `arch/etcdnode/07-api.md`: §3 строки 165–170 — managed stop+подъём
   владельцем = полная замена контейнера/томов/члена по 06 §5/
   h-node-stop §3, не repair того же контейнера/члена.
10. `arch/etcdnode/README.md`: строки 21–22 — «надзор и полная замена
    managed-узлов» (убрать «пересоздание»); строка 94 — «health-пробы,
    полная замена, снос осиротевших объектов»; строку 70 (внешние узлы
    «не пересоздаются») не менять — это про external/seed, не managed.
11. `arch/etcdnode/08-operability.md` (N13): строка 24 (таблица
    `ReconcileLoop`) — убрать `→ repair (один шаг)`, путь: кворум-гейт →
    наблюдение фактов → `MembershipProcess` (недобор/перебор/полная замена)
    → orphan-cleanup; строки 45–48 — исправить порядок (без repair);
    строки 62–63 (место N13) — «одна структурная операция за тик; полная
    замена — одна структурная операция, отдельного repair-шага нет»;
    §3 68–73 — потеря/отказ узла → полная замена члена (новый member-ID/
    `k`, контейнер/тома); строка 159 (R4) — «Обновление агента EtcdNode
    требует пересоздания узла» заменить на «…требует полной замены
    managed-узла (новый контейнер/тома/член)»; строки 227–229 — stop узла →
    лидер полностью заменяет managed-члена/контейнер/тома → 3/3, не repair
    пересоздаёт.
12. `arch/etcdnode/10-etcd-auth.md`: §3 строка 50 — «managed, создание/
    полная замена члена» вместо «создание/перезапуск/repair»; контейнер
    новый/поднят, API отвечает, агент ещё не аутентифицирован; в колонке
    «Когда» — «пароль выдаётся заново до promote»; в тексте — «новому
    контейнеру (новому члену) пароль выдаётся заново до promote — после
    подъёма API и до подтверждения доставки/промоута; после promote агент
    подтверждает креды (`ETCD_AUTHENTICATED`) и пишет `/etcd/instances/<id>`»
    (порядок — как в `05-membership.md` §2 и `MembershipProcess.cs:184–191`);
    строка 119 о нестойкости пароля к остановке остаётся согласованной
    (пароль — новая доставка новому контейнеру).
13. `arch/etcdnode/processes/f-api-tls.md`: §6 строки 94–99 — managed
    применяет новый серт полной заменой, дословно «полная замена»
    члена/контейнера/новых томов (member remove → learner/новый `k` →
    promote), seed/external — владелец; убрать repair.
14. `arch/roadmap/infrastructure.md` (t05, N10/спека §7 этап 1): запись
    `t05-cleanup-stopped-containers` (строки 32–39) содержит устаревшую
    посылку «подъём остановившихся EtcdNode-контейнеров обеспечивает надзор
    лидера; механику перезапуска EtcdNode не меняет» — заменить на
    актуальную: полная замена managed-члена — остановленный/умерший
    managed-узел заменяется полностью (старый контейнер и атрибутированные
    тома удаляются, новый member/`k`/контейнер/тома — по 06 §5 и 05 §2);
    «Почему отложено» — утилизация
    прочих остановившихся контейнеров на хосте вне managed-замены;
    «Граница» — только утилизация остановившихся контейнеров, полную замену
    managed-члена не меняет. `t04`/`t06` не трогать.

**Дополнительные требования к канону:** не менять факты вне Q1-a; ссылки —
только родитель/сосед/непосредственный дочерний документ; не дублировать
контракт между файлами, а ссылаться на 05/06; в `06` §1, `b` B1, `05` §4 и
`a` A2/A3 формула `DetectDeadReplacement` и семантика полей записаны
одинаково и одними именами (`DockerInspectionSucceeded`,
`ContainerNotRunning`, `ProblemSinceUnix`, `EnvironmentMissing` — только
диагностика); в `05`/`A`/`enums`
единое правило tombstone: `REMOVING` ставится при отказе member-add и при
откате контейнера/пароля, ключи не очищаются до следующего номера; при
`keepTombstone:false` — только перебор; transient promote не удаляет.

**Красная фаза (до правок):** `grep -rn -E 'repair|Repair' arch/etcdnode`
находит 28 строк в 10 файлах (полный список — строки `04:44`, `05:71`,
`06:37,51,52,71,76,77,83,91`, `07:167`, `08:24,46,63,228`,
`10:50`, `01:37,183`, `b-node-supervisor.md:1,10,30`,
`h-node-stop.md:48,50,70,76,78,79`, `f-api-tls.md:97`); grep старых формул
`с сохранённым volume|сохранёнными volume|Тома надзор не уничтожает|переживает пересоздание|ключи очистить`
находит строки; `grep -rn 'пересозд' arch/etcdnode` находит 28 строк (из них
managed-канон — `06:44,83`, `05:104`, `b:33`, `enums:14,21,37,61`, `h:48,76`,
`01:29,41`, `README:22,94`, `08:159,229`, `04:29,44`);
`grep -rn 'environmentMissing' arch/etcdnode` находит `b:28`; новые термины
`Полная замена члена`, `tombstone`, `newK > oldK`,
`DockerInspectionSucceeded`, `ContainerNotRunning` в каноне отсутствуют
(EXIT=1). Сохранить полный лог `task5-red.log`.

**Зелёная фаза:** все команды выполнить с полным логом `task5-green.log`
(каждая с `EXIT`):
1. `grep -rn -E 'repair|Repair' arch/etcdnode` пуст (EXIT=1).
2. `grep -rn -E 'с сохранённым volume|сохранёнными volume|Тома надзор не уничтожает|переживает пересоздание|ключи очистить|восстановление окружения' arch/etcdnode` пуст (EXIT=1; слово «восстановление» в DR-документах `03-restore.md`/`02-snapshots.md`/`08-operability.md` §3/README о восстановлении из слепка — другой контекст и в шаблон не входит).
3. `grep -rn 'восстановление' arch/etcdnode/06-node-supervision.md arch/etcdnode/processes/b-node-supervisor.md` пуст (EXIT=1).
4. `grep -rn 'environmentMissing' arch/etcdnode` пуст (EXIT=1): старое имя поля не остаётся; новое `EnvironmentMissing` — только диагностика.
5. `grep -rn 'пересозд' arch/etcdnode` — допустимы только места про external/seed и managed-сервисы: `README.md:70` (внешние узлы «не пересоздаются»), `processes/e-services.md` (строки 92,110,125,131,160 — контейнеры сервисов), `processes/f-api-tls.md:76,102` (сервисы), `01-agent.md:65` (сервисы), `00-etcd-contract.md:256` (env сервисов/панели); в managed-каноне (`06`, `05`, `04`, `01:29,41`, `enums`, `h`, `b`, `README:21–22,94`, `08:159,229`) слов «пересозд» нет; любой иной вывод — дефект.
6. Обязательные новые формулы по файлам — цикл (ожидаемый stdout пуст — ни одной строки `MISSING`, EXIT=0):
   ```
   missing=0
   for spec in \
     "arch/etcdnode/06-node-supervision.md|DockerInspectionSucceeded" \
     "arch/etcdnode/06-node-supervision.md|ContainerNotRunning" \
     "arch/etcdnode/06-node-supervision.md|Полная замена managed-члена" \
     "arch/etcdnode/06-node-supervision.md|newK > oldK" \
     "arch/etcdnode/06-node-supervision.md|REMOVING" \
     "arch/etcdnode/05-membership.md|DockerInspectionSucceeded" \
     "arch/etcdnode/05-membership.md|ContainerNotRunning" \
     "arch/etcdnode/05-membership.md|Полная замена члена" \
     "arch/etcdnode/05-membership.md|newK > oldK" \
     "arch/etcdnode/05-membership.md|REMOVING" \
     "arch/etcdnode/processes/a-membership.md|DockerInspectionSucceeded" \
     "arch/etcdnode/processes/a-membership.md|ContainerNotRunning" \
     "arch/etcdnode/processes/a-membership.md|newK > oldK" \
     "arch/etcdnode/processes/a-membership.md|REMOVING" \
     "arch/etcdnode/processes/b-node-supervisor.md|DockerInspectionSucceeded" \
     "arch/etcdnode/processes/b-node-supervisor.md|ContainerNotRunning" \
     "arch/etcdnode/processes/b-node-supervisor.md|Полная замена" \
     "arch/etcdnode/processes/enums.md|REMOVING" \
     "arch/etcdnode/04-placement.md|newK > oldK" \
     "arch/etcdnode/processes/h-node-stop.md|Полная замена" \
     "arch/etcdnode/processes/h-node-stop.md|newK > oldK" \
     "arch/etcdnode/01-agent.md|Полная замена" \
     "arch/etcdnode/07-api.md|Полная замена" \
     "arch/etcdnode/README.md|полная замена" \
     "arch/etcdnode/08-operability.md|Полная замена" \
     "arch/etcdnode/10-etcd-auth.md|полная замена" \
     "arch/etcdnode/processes/f-api-tls.md|полная замена" ; do
     f="${spec%%|*}"; p="${spec#*|}";
     grep -qiF -- "$p" "$f" || { echo "MISSING $f: $p"; missing=1; };
   done
   test "$missing" -eq 0
   ```
   Файлы без требования (`00-etcd-contract.md`, `02-snapshots.md`,
   `03-restore.md`, `09-api-sections.md`, `d-seed-lifecycle.md`,
   `c-snapshot-export.md`, `e-services.md`, `g-etcd-auth.md`) формулу не
   повторяют — только ссылаются на 05/06 (`REMOVING` в
   `00-etcd-contract.md:22` — только перечисление состояний); при пропуске
   цикла — строка `MISSING` и EXIT=1; `b-node-supervisor.md` — только
   ссылка на полную замену/контракт без `newK > oldK`/`REMOVING`.
7. `grep -rnw 'REMOVING' arch/etcdnode` — строки только в файлах
   `06-node-supervision.md`, `05-membership.md`, `processes/a-membership.md`,
   `processes/enums.md` (допустимо также `processes/b-node-supervisor.md`,
   `08-operability.md`) и неизменённом `00-etcd-contract.md:22` (перечисление
   состояний `…|REMOVING`; не править); `REMOVING_SELF` в
   `d-seed-lifecycle.md` не матчится `-w`. Лог `task5-green-removing.log`.
8. `git diff --check` пуст; иерархические ссылки валидны (родитель/сосед/
   непосредственный дочерний); в 13 файлах `arch/etcdnode/**` и
   `arch/roadmap/infrastructure.md` нет противоречий Q1-a/N22/N23/N28/N30;
   факты вне Q1-a не изменены.
9. `grep -nE 'надзор лидера|поднимает только другой EtcdNode|механику перезапуска EtcdNode' arch/roadmap/infrastructure.md` пуст (EXIT=1);
   `grep -n 'полная замена managed-члена' arch/roadmap/infrastructure.md`
   находит обновлённую запись t05 (EXIT=0).

**Критерий:** готово — 13 файлов `arch/etcdnode/**` и
`arch/roadmap/infrastructure.md` (t05) обновлены, все 28 вхождений repair и
старые формулировки заменены, обязательные новые формулы присутствуют
(цикл п.6 — пустой stdout, `test` EXIT=0), grep
`пересозд`/`environmentMissing` чист по managed-местам, t05 не содержит
старой посылки о подъёме надзором, diff-check пуст; провал — пропущен любой
файл/место N13, остался repair/same-k/старый том/member-ID/«пересоздание»
managed, канон противоречит спеке §3.5/§6.2 или изменён production.
**Коммит лида:** `Этап 13, задача 5: канон — полная замена члена (member remove → новый learner/новый k → новый контейнер/тома)`.

## 5. Задача 6 — production-код и unit-тесты Q1-a (после задачи 5)

**Файлы production (9 M):**
`src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`,
`src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`,
`src/DataCluster.Shared.Etcd/Client/EtcdGateway.cs`,
`src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`,
`src/DataCluster.EtcdNode.Core/Membership/MembershipDecisions.cs`,
`src/DataCluster.EtcdNode.Core/Provisioning/Processes/MembershipProcess.cs`,
`src/DataCluster.EtcdNode.Core/Provisioning/Processes/NodeSupervisor.cs`,
`src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`,
`src/DataCluster.EtcdNode.App/Program.cs`.
`EtcdNodeProvisioner.cs` проверен чтением: для нового `k` создаёт контейнер/
ждёт health как прежде, переиспользования томов/`k` нет — правок не требует
и в дифф не входит. `EtcdGateway.cs` меняется только добавлением
`StatusCode`/`Body` в `EtcdHttpException`; классификация ошибок
`member remove`/promote живёт в `MembershipProcess.cs`.

**Тестовые файлы (unit 5 = 1 A + 4 M; integration 1 M):**
- A `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/VolumeInspectTests.cs`
  — 4 `[Fact]`: `InspectContainer_ParsesVolumeMountNames`,
  `InspectVolume_ReturnsLabels`, `InspectVolume_NotFound_ReturnsNull`,
  `InspectVolume_NullLabels_ReturnsEmptyDictionary` (существующий том с
  `"Labels": null` → `Success` с не-null пустым словарём).
- M `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs`
  — 10 новых `[Fact]` (ниже) + доработка `CapturingEngine`.
- M `src/tests/DataCluster.EtcdNode.UnitTests/Core/MembershipDecisionTests.cs`
  — обновить helper/существующие тесты под новые поля/лидера; +4 `[Fact]`.
- M `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/MembershipProcessLeaderEndpointTests.cs`
  — +12 новых test-случаев (в т.ч. Theory-случаи), обновить существующий
  `Add_LeaderUndefined_Transient_NoMemberAddOnLocalhost`; +доработка фейков.
- M `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/EtcdNodeProvisionerProbeTests.cs`
  — доработать `FakeEngine`: реализовать `IDockerVolumeInspector`
  (`GetVolumeLabelsAsync` → `Success(null)`), `VolumeExistsAsync` →
  `Success(false)`, `ListVolumesAsync` → пустой список; тест
  `EnsureNode_ProbesNodeByName_NoHostPort` остаётся зелёным, число тестов
  не меняется.
- M `src/tests/DataCluster.EtcdNode.IntegrationTests/Membership/MembershipProcessTests.cs`
  — риг `NodeSupervisor(...)` без `provisioner`; ожидания `AutoReplace`:
  новый member-ID и `newK > dead.K`, старый `k` не переиспользуется
  (комментарий 482–486 обновить); обновить комментарии 426–428 (факты
  `DockerInspectionSucceeded`/`ContainerNotRunning`, немедленная замена
  stopped/absent без порога) и 667–669 (`removeVolume:true`, удаление
  контейнера/атрибутированных томов драйвером, tombstone `REMOVING` до
  следующего `k`, а не `CleanupAsync`); `Orphan_ContainerWithoutMember_Removed`
  оставляет только snapshots-том (контейнер и data-том удалены до
  orphan-cleanup): после member remove удалить контейнер
  `rig.Driver.RemoveNodeAsync(victim.K, removeVolume:false)` и data-том
  напрямую через `DockerEngineFactory` `DeleteVolumeAsync("etcd-node-<victim.K>-data")`,
  оставив только `etcd-node-<victim.K>-snapshots`; `OrphanCleanupAsync`
  удаляет snapshots-том; дополнительно создать own-only
  неатрибутированный том `etcd-node-9-data` (без метки `etcdnode=member`,
  через `EnsureVolumeAsync(name, ct)`; реальный Docker отдаёт по нему
  `Labels: null` → `Success(пустой словарь)`, не `Success(null)`),
  проверить, что orphan-cleanup его не
  удалил (`ListNodeObjectsAsync`/`VolumeExistsAsync`; существующий ассерт
  `OnlyContain(o => o.StartsWith("etcd-node-1"))` заменить на `NotContain`
  для `etcd-node-<victim.K>-*`, `Contain` для живого `etcd-node-1` и
  `Contain("etcd-node-9-data")`), и в `finally` после
  `CleanupAsync` удалить его напрямую `DeleteVolumeAsync("etcd-node-9-data")`
  с ассертом отсутствия (`VolumeExistsAsync == false`); локальный
  `ParseNodeK` в `CleanupAsync` (строки 347–350) снимает оба суффикса
  `-data`/`-snapshots`; число тестов не меняется (7 фактов файла).

**Точный состав изменений production и тестов:**

0. **`EtcdGateway.cs`:** в `EtcdHttpException` добавить
   `public int StatusCode { get; } = statusCode;` и
   `public string Body { get; } = body;` (по образцу `DockerHttpException`);
   прочие члены/поведение не менять. `Shared.Etcd.UnitTests` остаётся 126.
1. **Shared.Docker (п. «Инструмент атрибуции» §2):** `DockerContainerInspect`
   получает nullable `VolumeMounts`; `ContainerInspectDto`/`ContainerMountDto`
   читают `Mounts`; `InspectContainerAsync` заполняет `VolumeMounts` только
   для volume-монтов с непустым `Name` (иначе пустой список/null).
   `IDockerVolumeInspector` и его реализация в `DockerEngine`: GET
   `/volumes/{name}` → существующий том `Success(Labels ?? new
   Dictionary<string, string>())` (не-null словарь, даже если в JSON
   `"Labels": null`; объём `VolumeInspectDto` с `Labels`); 404 →
   `Success(null)`; ошибка иная — Failed. `VolumeInspectTests` проверяют
   парсинг `Mounts`, метки, 404 → null и `"Labels": null` → не-null пустой
   словарь на реальном `DockerEngine`. `EtcdNodeDriver` helper получает инспектор
   `engine as IDockerVolumeInspector`; отсутствие интерфейса — Failed с
   текстом «engine does not support volume labels», без удаления/
   переиспользования тома. Существующие методы `IDockerEngine` не менять.
2. **`EtcdNodeDriver.EnsureNodeAsync`:** Plain running-контейнер — no-op
   (success, ничего не создавать/запускать/удалять); stopped/exited
   контейнер — Failed без `StartContainerAsync`, без удаления/создания
   томов (замену ведёт `MembershipProcess`: старый `k` удаляется
   `RemoveNodeAsync`, новый `k` создаётся заново). Swarm: существующий
   сервис `etcd-node-<k>` (running или stopped, проверка точного имени через
   `ListServicesAsync`/`ListServiceRecordsAsync`) — Failed без
   `CreateServiceAsync`/`EnsureVolumeAsync`. Для нового `k` перед созданием
   проверить существование `etcd-node-<newK>-data`/`-snapshots`
   (`GetVolumeLabelsAsync` по каждому): `Success(null)` — тома нет (404);
   `Success(словарь)` — том существует (пустой словарь — том без меток); если
   хотя бы один существует без метки `etcdnode=member` — Failed без
   удаления/переиспользования и без создания; существующие с меткой
   `etcdnode=member` (атрибутированы старому/умершему managed-контейнеру)
   удалить и создать новые; отсутствующие создать заново. Затем новый
   контейнер/сервис (новый ID) с новыми именами.
   `EnsureNodeAsync` не удаляет тома старого `k` и не стартует stopped.
3. **`EtcdNodeDriver.RemoveNodeAsync`:** при `removeVolume:true` удалять
   только достоверно атрибутированные тома по предикату §2 «Атрибуция
   томов»: сначала (до `StopContainerAsync`/`RemoveContainerAsync`) снять
   `InspectContainerAsync` и сохранить `VolumeMounts`; 404 — контейнера нет;
   иной отказ инспекта — Failed без удаления. Кандидаты = mounts ∪
   `{etcd-node-<k>-data, -snapshots}`; удалять только существующий том
   (`GetVolumeLabelsAsync` не null — словарь; null только 404) из кандидатов
   с меткой `etcdnode=member` (пустой словарь/без метки не удалять);
   чужие/неатрибутированные не трогать; ошибка меток/отсутствие
   `IDockerVolumeInspector` — Failed без удаления тома; `removeVolume:false`
   тома не трогает. Swarm — снять mounts running-таска до
   `RemoveServiceAsync` и применить тот же предикат на `_nodeEngines` +
   manager (§2). `ParseNodeK` в `NodeSupervisor.OrphanCleanupAsync` и
   `MembershipProcess.ParseNodeK` снимает оба суффикса `-data` и
   `-snapshots` (числовой `k` до суффикса); `ListNodeObjectsAsync` уже
   перечисляет оба суффикса.
4. **`MembershipDecisions.cs`:** в `ManagedDeadFact` в конец добавить
   `bool ContainerNotRunning = false`, `bool DockerInspectionSucceeded = false`
   (новые параметры не ломают существующие позиционные конструкторы);
   `EnvironmentMissing` оставить для диагностики. Формула
   `DetectDeadReplacement` — строго из §2 контракта:
   `ProblemSinceUnix is { } since && DockerInspectionSucceeded &&
   (ContainerNotRunning || nowUnix - since >= nodeDeadSec) &&
   leaderId is { } leader && member.Id != leader`; выбор минимального `k` и
   XML-doc обновить. `PickRemoveCandidate`/`QuorumRemoveGuard` не менять.
5. **`NodeSupervisor.cs`:** `ObserveAsync` при `!inspect.IsSuccess`
   немедленно возвращает `Result.Failed(inspect.Error!)`, НЕ добавляет факт и
   ничего не меняет; при успехе заполняет `DockerInspectionSucceeded=true`,
   `ContainerNotRunning = inspect.Value is not { Running: true }`,
   `EnvironmentMissing = ContainerNotRunning`; при положительно остановленном
   running=false факт отдаётся с `ProblemSinceUnix`, formula выбирает
   немедленно; при running+health-silence факт отдаётся с `ContainerNotRunning
   = false`, `DockerInspectionSucceeded=true` (кандидат после `NodeDeadSec`).
   `RepairAsync` удалить полностью; из конструктора убрать `provisioner`;
   `OrphanCleanupAsync` использует атрибутированный `RemoveNodeAsync` и
   разбирает `-snapshots` (п.3); XML-doc обновить.
6. **`ReconcileLoop.cs`:** в `SupervisorPhase` оставить только
   `OrphanCleanupAsync`, убрать вызов `RepairAsync`; комментарий порядка:
   наблюдение → `MembershipProcess` (включая полную замену) →
   orphan-cleanup. **`Program.cs`:** DI-регистрация `NodeSupervisor` без
   `EtcdNodeProvisioner`. `MembershipProcessTests.cs` — правки из состава
   тестовых файлов; `SingleLeaderTests.cs` не менять (регрессия).
7. **`MembershipProcess.cs` (Q1-a, N22/N23/N28/N30):**
   - `TickAsync`: `StatusFailoverAsync` успешен (иначе Failed без действий);
     `DetectDeadReplacement` сам требует известного лидера и не-лидера
     (N30) → `RemoveAsync(replacing.K, replacing.Member.Id, "replacing",
     removeVolume:true, keepTombstone:true)`. Общего раннего выхода при
     `LeaderMemberId == null` для обычного недобора нет: `AddAsync`
     записывает листы, `member add` без лидера терминально не проходит, и
     state нового `k` переводится в tombstone `REMOVING` (N26).
   - `RemoveAsync(int k, ulong memberId, string phase, bool removeVolume,
     bool keepTombstone, CancellationToken ct)`: реализовать классификацию
     ошибок `member remove` из §2 helper'ом в `MembershipProcess.cs`:
     absent — `EtcdHttpException.Body` содержит «member not found» (без учёта
     регистра) (а `fresh is null` в `PromoteAsync` — отдельное
     подтверждённое отсутствие члена, ведущее к откату через `RemoveAsync`);
     transient — любая
     не-`EtcdHttpException` ошибка (`EtcdUnreachableException`,
     `HttpRequestException`, `TimeoutException`,
     `OperationCanceledException` не по вызывающему токену,
     `ApplicationException` резолва лидера) и `EtcdHttpException` со
     `StatusCode` 408/429/5xx; permanent — прочий `EtcdHttpException`
     (4xx: 400/401/403/404 и т.п., кроме body «member not found»).
     already-absent → продолжить; transient/permanent → Failed без удаления
     ресурсов/ключей. При успехе/absent — `driver.RemoveNodeAsync(k,
     removeVolume)`; ошибка драйвера → Failed без изменения ключей (ни
     tombstone, ни `CleanupKeysAsync`). При `keepTombstone:true` —
     записать/сохранить `state=REMOVING` (не `CleanupKeysAsync`); при
     `false` (только перебор `removing`) — прежняя `CleanupKeysAsync`;
     никаких веток по `phase` для ключей.
   - `AddAsync`: `newK = NextNumber(managed + nodes)`; placement по живым
     узлам (tombstone `REMOVING` не кандидат); `member add` нового learner с
     peer-urls `http://etcd-node-<newK>:2380`; листы/`PROVISIONING`;
     `EnsureNodeAsync` нового контейнера/новых томов; пароль; `PromoteAsync`;
     `CleanupOrphanKeysAsync` после успешного нового члена удаляет старый
     tombstone (нет члена и docker-объекта). Отказы строго по §2: member-add
     не прошёл — state нового `k` → `REMOVING` (ключи сохранить, тик Failed);
     терминальный отказ контейнера/пароля — `RemoveAsync(newK,
     addedMember.Id, "removing", removeVolume:true, keepTombstone:true)`;
     `CleanupOrphanKeys` убирает tombstone только после успешного состава.
     `CleanupKeysAsync` не вызывать при отказе добавления.
   - `PromoteAsync` (N11): transient `not-in-sync`/отстающий learner,
     недоступность лидера/408/429/5xx/транспорт/гонка already-voting — сохранить
     member/контейнер/тома, `PROVISIONING`, Failed, ретрай следующим тиком;
     `fresh is null` или постоянный отказ etcd — откат `RemoveAsync(newK,
     memberId, "removing", removeVolume:true, keepTombstone:true)`;
     `RemoveAsync` идемпотентно обрабатывает «member not found». Новых
     бюджетов catch-up нет.
   - `ResumeAsync`: `!inspect.IsSuccess` → Failed без действий; running —
     пароль/promote; stopped/absent — проверить `StatusFailoverAsync`,
     лидер известен и `member.Member.Id != leader`; иначе Failed без
     `MemberRemoveAsync`/`RemoveNodeAsync`; только не-лидер — полная замена
     `RemoveAsync(k, member.Id, "replacing", removeVolume:true,
     keepTombstone:true)` и вернуть её результат (Success/Failed); `AddAsync`
     с новым `k`/member-ID — только следующим тиком по обновлённым
     `managed`/`nodes` после `RemoveAsync`; в том же тике `AddAsync` не
     вызывать; никакого `EnsureNodeAsync` того же `k`.
   - `ParseNodeK`: оба суффикса `-data`/`-snapshots`; orphan-cleanup ключей
     после удаления тома и только при отсутствии члена и docker-объекта.
     Комментарии/XML-doc всех изменённых файлов обновить.

8. **Тест-фейки и тесты (N22/N24/N25/N26/N28/N30):**

   **`MembershipDecisionTests.cs`:** helper `DeadFact` расширить явными
   параметрами `ContainerNotRunning`, `DockerInspectionSucceeded` (и
   `EnvironmentMissing` оставить) — все старые вызовы обновить явно:
   - `DetectDeadReplacement_ProblemYoungerThanThreshold_ReturnsNull`:
     running+health-silence, `ProblemSinceUnix=Now-299`,
     `ContainerNotRunning=false`, `DockerInspectionSucceeded=true`,
     `EnvironmentMissing=false`, `leaderId=99` → null (проверяет порог);
   - `DetectDeadReplacement_UnstartedMemberYoungerThanThreshold_ReturnsNull`:
     то же для unstarted-члена (`Name=null`): `Now-299`,
     `ContainerNotRunning=false`, `DockerInspectionSucceeded=true`,
     `EnvironmentMissing=false`, `leaderId=99` → null;
   - `DetectDeadReplacement_ProblemAtThresholdAndEnvironmentMissing_ReturnsCandidate`
     переименовать в `DetectDeadReplacement_ProblemAtThreshold_ReturnsCandidate`:
     `ProblemSinceUnix=Now-300`, `ContainerNotRunning=false`,
     `DockerInspectionSucceeded=true`, `EnvironmentMissing=false`,
     `leaderId=99` → `k1` (порог истёк; не лидер; на старой формуле с
     `EnvironmentMissing=false` тест красный — входит в красную фазу (а));
   - `DetectDeadReplacement_NoProblemSince_ReturnsNull`: `ProblemSinceUnix=null`,
     `ContainerNotRunning=true`, `DockerInspectionSucceeded=true`,
     `EnvironmentMissing=true`, `leaderId=99` → null;
   - `DetectDeadReplacement_EnvironmentPresent_ReturnsNull` переформулировать
     и перенастроить как
     `DetectDeadReplacement_RunningHealthSilenceBeforeThreshold_ReturnsNull`:
     running, `ProblemSinceUnix=Now-299`, `ContainerNotRunning=false`,
     `DockerInspectionSucceeded=true`, `EnvironmentMissing=false`,
     `leaderId=99` → null (тот же один test-случай, не новый);
   - `DetectDeadReplacement_CandidateIsLeader_ReturnsNull`: `leaderId=42`,
     `ProblemSinceUnix=Now-300`, `ContainerNotRunning=true`,
     `DockerInspectionSucceeded=true`, `EnvironmentMissing=true` → null;
   - `DetectDeadReplacement_MultipleCandidates_ReturnsMinimalK`: `leaderId=99`,
     оба факта с `ContainerNotRunning=true`, `DockerInspectionSucceeded=true`,
     `EnvironmentMissing=true` (`k5` Now-300, `k2` Now-400) → `k2`.
   Новые `[Fact]` (4):
   - `DetectDeadReplacement_StoppedContainerYoungerThanThreshold_ReturnsCandidate`:
     `Now-1`, успешная инспекция, `ContainerNotRunning=true`,
     `EnvironmentMissing=true`, `leaderId=99` → `k1`;
   - `DetectDeadReplacement_BlindInspectionOlderThanThreshold_ReturnsNull`:
     `Now-300`, `ContainerNotRunning=true`, `DockerInspectionSucceeded=false`,
     `EnvironmentMissing=true`, `leaderId=99` → null (на старой формуле
     `EnvironmentMissing=true` + возраст дают кандидата → тест красный; новая
     — null из-за `DockerInspectionSucceeded=false`);
   - `DetectDeadReplacement_RunningHealthSilenceAfterThreshold_ReturnsCandidate`:
     `Now-300`, `ContainerNotRunning=false`, `DockerInspectionSucceeded=true`,
     `EnvironmentMissing=false`, `leaderId=99` → `k1`;
   - `DetectDeadReplacement_LeaderUndefined_ReturnsNull`: stopped/absent
     `Now-300`, `ContainerNotRunning=true`, `DockerInspectionSucceeded=true`,
     `EnvironmentMissing=true`, `leaderId=null` → null (на старой формуле
     `leaderId=null` + `EnvironmentMissing=true` + возраст дают кандидата →
     тест красный; новая — null из-за неопределённого лидера).
   Итого +4 `[Fact]` (13 базовых фактов decision-группы, один существующий
   переформулирован; 13 + 4 = 17 случаев; helper/остальные старые тесты
   счёт не меняют).

   **`MembershipProcessLeaderEndpointTests.cs`:** доработать фейки:
   - `RunningDriver`: добавлены `Func<int, Result<EtcdNodeInspection?>>?
     InspectOverride`, `Func<EtcdNodeSpec, Result>? EnsureOverride`,
     коллекции `List<EtcdNodeSpec> Ensured`, `List<(int K, bool
     RemoveVolume)> Removed`; по умолчанию `InspectNodeAsync` возвращает
     `Success(new EtcdNodeInspection("local", Running:true))`, `EnsureNodeAsync`
     — успех, `RemoveNodeAsync` — успех; override задаёт stopped
     (`Success(new EtcdNodeInspection("local", Running:false))`), absent
     (`Success(null)`), Failed или отказ Ensure. Перед вызовом Ensure/
     Remove/Inspect фиксировать вызовы/аргументы (в т.ч. `removeVolume`).
   - `RecordingGateway`: уже есть `MemberAddCalls`, `MemberRemoveCalls`,
     `MemberPromoteCalls`, `PromoteOverride`, `Store`, `Members`,
     `LeaderId`; добавить `Func<string, ulong, Result>?
     MemberRemoveOverride`, `Func<string, IReadOnlyList<string>, bool,
     Result<EtcdMember>>? MemberAddOverride`, `Func<string,
     Result<EtcdStatusPayload>>? StatusOverride`. Свойства `NodeHealthy`
     НЕТ: `StatusAsync` для `http://etcd-node-*` по умолчанию уже возвращает
     здоровый `Success`, для etcd — `LeaderId`; `StatusOverride` (если задан)
     может вернуть Failed health-пробы. `MemberRemoveOverride` может вернуть
     `Result.Failed(new EtcdHttpException(LeaderUrl, 400, "etcdserver:
     member not found"))`, `EtcdHttpException(LeaderUrl, 403/408/429/503, …)`
     или `Result.Failed(new EtcdUnreachableException("leader unavailable"))`;
     `MemberRemoveAsync` при override не меняет `Members`/не бросает,
     фиксирует вызов. `MemberAddCalls` уже пишется до возврата; при
     `MemberAddOverride` вернуть ошибку без добавления в `Members`.
   - `RecordingDelivery`: добавить `bool Fail { get; set; }` и
     `Action? OnDeliver { get; set; }`; `DeliverAndConfirmAsync` записывает
     `Delivered`, вызывает `OnDeliver?.Invoke()` и при `Fail=true` возвращает
     `Result.Failed(new ApplicationException("password delivery failed"))`;
     `TickAsync` — как прежде. `NewMembership` расширить сигнатурой
     `NewMembership(RecordingGateway gateway, RecordingDelivery? delivery =
     null, RunningDriver? driver = null)`: при `driver == null` создать
     `new RunningDriver()`, иначе использовать переданный; тесты создают
     `driver`/`delivery` локально, передают в `NewMembership` и проверяют
     `driver.Ensured`/`driver.Removed`/`delivery.Fail` на этих же
     экземплярах.
   - Новые тесты:
     * `Promote_NotInSync_KeepsMemberContainerAndVolumes_RetriesNextTick`:
       Arrange через `SeedProvisioningLearner(gateway, leaderId: 3)` (задаёт
       `ConfigKey` N=1, state k1 `PROVISIONING`, placed_on k1) +
       `gateway.Members.Add(ExternalSeed())` (id1),
       `gateway.Members.Add(Managed(2, 3))` (managed k=2, id3 — лидер etcd с
       непустым ClientUrls `http://etcd-node-2:2379`),
       `gateway.Members.Add(Managed(1, 2, learner: true))` (k1 learner id2);
       `InspectOverride` running, `PromoteOverride
       = (_,_) => Result.Failed(new ApplicationException("etcdserver:
       not-in-sync"))`, delivery успешна (health-проба по умолчанию
       успешна); `TickAsync([])` → `IsSuccess=false`; `MemberRemoveCalls`
       пуст, `Removed` пуст, `Ensured` пуст, state k1 остаётся
       `PROVISIONING`; затем `PromoteOverride=null`, повторный
       `TickAsync([])` → `IsSuccess=true`, state k1 == `RUNNING`,
       `MemberPromoteCalls` содержит 2 вызова, `MemberRemoveCalls`/`Removed`/
       `MemberAddCalls` пусты.
     * `Resume_ProvisioningVotingLeader_StoppedContainer_DoesNotReplace_RetriesNextTick`:
       Arrange через `SeedProvisioningLearner(gateway, leaderId: 2)` (задаёт
       `ConfigKey` N=1, state k1 `PROVISIONING`, placed_on k1) +
       `gateway.Members.Add(ExternalSeed())` (id1),
       `gateway.Members.Add(Managed(1, 2))` (managed k=1, id2 — лидер etcd,
       voting, не learner); `InspectOverride = _ =>
       Success(new EtcdNodeInspection("local", Running:false))`; `TickAsync`
       → Failed; `MemberRemoveCalls`/`Removed` пусты, state k1 остаётся
       `PROVISIONING`; API/контейнер не удалены.
     * `Rollback_AfterProvisioningFailure_KeepsTombstone_NextAddGetsNextK`
       (`[Theory]` с двумя `[InlineData]`-случаями `"ensure"` и `"delivery"`):
       `LeaderId=1`, external seed, config `N=1`, managed пуст, state k1
       отсутствует; случай `ensure`: `EnsureOverride = _ =>
       Result.Failed(new ApplicationException("ensure failed"))`; случай
       `delivery`: `RunningDriver` Ensure успешен (health-проба по умолчанию
       успешна), `RecordingDelivery.Fail=true`; `TickAsync([])` → Failed;
       проверяются: `MemberRemoveCalls` содержит id добавленного на leader
       URL, `Removed` содержит `(1, removeVolume:true)`, state key 1 ==
       `"\"REMOVING\""`, placed_on key 1 сохранён (не удалён); затем
       восстановить успех (override/null, `Fail=false`), снова `TickAsync([])`
       → новый `MemberAddCalls` с peer-URL `etcd-node-2:2380`, k=2 (старый
       tombstone дал `newK=2`), state k2 в итоге `RUNNING`.
     * `Remove_MemberNotFound_StillRemovesContainerVolumesAndKeepsTombstone`
       (N28): `LeaderId=1` external seed, managed k=1 id2, config N=1,
       `MemberRemoveOverride` возвращает Failed(EtcdHttpException 400
       «member not found»), `InspectOverride` running, `Removed` запись;
       `deadFacts` с k1 `ProblemSinceUnix=now-1`, `ContainerNotRunning=true`,
       `DockerInspectionSucceeded=true`; `TickAsync` → `IsSuccess=true`,
       `Removed` содержит `(1,true)`, `MemberRemoveCalls` содержит id2,
       `Store[StateKey(1)] == "\"REMOVING\""` (не удалён).
     * `Remove_MemberRemoveTransient_ReturnsFailedWithoutRemovingResources`
       (N28, transient-ветка классификации): те же Arrange с k1 id2 и
       `deadFacts` (включая `ConfigKey` N=1 из `Remove_MemberNotFound`),
       предварительно `Store[StateKey(1)] = "\"RUNNING\""`,
       но `MemberRemoveOverride` возвращает
       `Result.Failed(new EtcdUnreachableException("leader unavailable"))`;
       `TickAsync` → `IsSuccess=false`; `Removed` пуст (контейнер/тома не
       удалялись), `MemberRemoveCalls` содержит id2, `Store[StateKey(1)]`
       остаётся прежним `RUNNING` (не `REMOVING`, не удалён), запись
       tombstone не выполнена.
     * `Remove_MemberRemoveTransientStatus_ReturnsFailedWithoutRemovingResources`
       (`[Theory]`, `[InlineData(408)]`, `[InlineData(429)]`,
       `[InlineData(503)]`) (N2): те же Arrange, что и transient-тест, но
       `MemberRemoveOverride` возвращает `Result.Failed(new
       EtcdHttpException(LeaderUrl, status, "etcdserver: transient"))`;
       `TickAsync` → `IsSuccess=false`; `Removed` пуст, `MemberRemoveCalls`
       содержит id2, `Store[StateKey(1)]` остаётся `RUNNING` (ни tombstone,
       ни удаления ресурсов/ключей).
     * `Remove_MemberRemovePermanent_ReturnsFailedWithoutRemovingResources`
       (N2/N8): те же Arrange, но `MemberRemoveOverride` возвращает
       `Result.Failed(new EtcdHttpException(LeaderUrl, 403, "etcdserver:
       permission denied"))`; `TickAsync` → `IsSuccess=false`; `Removed` пуст,
       `MemberRemoveCalls` содержит id2, `Store[StateKey(1)]` остаётся
       `RUNNING`, `Store[PlacedOnKey(1)]` не изменён (ключи/ресурсы не
       удалены).
     * `Promote_MemberVanished_RollsBackToTombstone` (N8): `LeaderId=1`,
       Arrange через `SeedProvisioningLearner(gateway, leaderId: 1)` (задаёт
       `ConfigKey` N=1, state k1 `PROVISIONING`, placed_on k1) +
       `gateway.Members.Add(ExternalSeed())` (лидер id1),
       `gateway.Members.Add(Managed(1, 2, learner: true))` (k1 learner id2);
       `InspectOverride` running; `delivery = new
       RecordingDelivery { OnDeliver = () => gateway.Members.RemoveAll(m =>
       m.Id == 2) }` (learner исчез до promote → `fresh is null`);
       `TickAsync([])` → `IsSuccess=true` (откат выполнен);
       `MemberRemoveCalls` содержит id2 на leader URL, `Removed` содержит
       `(1, removeVolume:true)`, state k1 == `"\"REMOVING\""` (tombstone
       сохранён, не очищен), `MemberAddCalls` пуст.
     * `Resume_ProvisioningVotingNonLeader_StoppedContainer_Replaced` (N8):
       Arrange через `SeedProvisioningLearner(gateway, leaderId: 1)` (задаёт
       `ConfigKey` N=1, state k1 `PROVISIONING`, placed_on k1) +
       `gateway.Members.Add(ExternalSeed())` (лидер id1),
       `gateway.Members.Add(Managed(1, 2))` (managed k=1, id2 voting, не
       learner); `InspectOverride = _ =>
       Success(new EtcdNodeInspection("local", Running:false))`;
       `TickAsync` → `IsSuccess=true`: `MemberRemoveCalls` содержит id2 на
       leader URL, `Removed` содержит `(1, removeVolume:true)`, state k1 ==
       `"\"REMOVING\""`; следующий `TickAsync([])` → `MemberAddCalls` с
       peer-URL `etcd-node-2:2380` (k=2, `newK > oldK`), state k2 в итоге
       `RUNNING`, `EnsureNodeAsync` для k=1 не вызывался (`Ensured` содержит
       только спеку k=2).
     * Обновить существующий `Add_LeaderUndefined_Transient_NoMemberAddOnLocalhost`
       (N26): после `TickAsync` с `LeaderId=null` ожидать
       `gateway.Store[EtcdDomainKeys.StateKey(1)].Should().Be("\"REMOVING\"")`,
       комментарий «tombstone member-add: номер не переиспользуется»;
       `MemberAddCalls` пуст;
       число тестов файла сохраняется (плюс новые 12 случаев). Никаких
       удалений/`Skip`/ослаблений существующих тестов.
   - Итог: `EtcdNode.UnitTests`: 511 + 10 драйвера + 4 MembershipDecision +
     12 MembershipProcess-случаев = **537**; `Shared.Docker.UnitTests`: 85 + 4
     = **89**.

   **`EtcdNodeDriverContainerSpecTests.cs`:** `CapturingEngine` реализует
   `IDockerVolumeInspector`; состояния/ответы по умолчанию сохраняют три
   существующих теста (свежий `k`: контейнеров/сервисов/томов нет, все
   Ensure/Create/Start/Stop/Remove/Delete возвращают успех, `ListContainersAsync`/
   `ListServicesAsync`/`ListServiceRecordsAsync`/`ListVolumesAsync`/
   `ListTasksAsync` — пустые коллекции; `InspectContainerAsync` по умолчанию —
   `DockerHttpException(404)`
   для отсутствующего имени). Добавить настраиваемые: `List<DockerContainer>
   Containers` (State `"running"`/`"exited"`, Names, Labels), `List<DockerService>
   Services`, `Dictionary<string, DockerContainerInspect> Inspects` (с
   `VolumeMounts` и `Name`), `Dictionary<string, IReadOnlyDictionary<string,string>?>
   VolumeLabels` (значение null/пусто = том без меток; 404 — только когда
   имени нет в `Volumes`), `List<string> Volumes`;
   `List<DockerTask> Tasks` (по умолчанию пуст — `ListTasksAsync(serviceName)`
   возвращает `Success(Tasks)`; для `SwarmRemoveNode_AbsentTask_…` running-таска
   нет; существующие три теста `ListTasksAsync` не вызывают);
   `ListContainersAsync(prefix, all)` возвращает `Containers`, чьи `Names`
   начинаются с `prefix` (при пустом `prefix` — все), `ListServicesAsync`/
   `ListServiceRecordsAsync` — `Services` по префиксу имени,
   `ListVolumesAsync(prefix)` — `Volumes` по префиксу, `VolumeExistsAsync(name)`
   — `true` при наличии в `Volumes`; `InspectContainerAsync(name)` возвращает
   `Inspects[name]`, иначе `Result.Failed(new DockerHttpException(method,
   path, statusCode: 404, body))` (конструктор
   `DockerHttpException(string method, string path, int statusCode, string body)`
   из `IDockerEngine.cs:160`, method/path — фактические для Inspect);
   `GetVolumeLabelsAsync(name)`: если имени нет в `Volumes` — `Success(null)`
   (404); если есть — `Success(labels ?? new Dictionary<string, string>())`
   (не-null словарь, даже если `VolumeLabels[name]=null`/без меток); счётчики
   `List<string> EnsuredVolumes`,
   `List<string> DeletedVolumes`, `List<string> StartedContainers`,
   `List<string> RemovedContainers`, `List<string> RemovedServices`,
   `List<ContainerSpec> CreatedContainers` (сохранить `CreatedContainer`/
   `CreatedService` как последний). `EnsureVolumeAsync` добавляет имя в
   `EnsuredVolumes` и `Volumes`; `DeleteVolumeAsync` — в `DeletedVolumes` и
   возвращает успех, только если имя есть в `Volumes` (удаляет его из
   `Volumes` и `VolumeLabels`), иначе Failed(404); `RemoveContainerAsync`
   удаляет контейнер из `Containers` и запись из `Inspects` (после удаления
   `InspectContainerAsync` → 404), добавляет имя в `RemovedContainers` и
   возвращает успех; `StopContainerAsync` — успех; `StartContainerAsync` —
   в `StartedContainers`; `RemoveServiceAsync(name)` — в `RemovedServices` и
   успех. Arrange десяти фактов:
   * `PlainEnsureNode_ExistingStoppedContainer_ReturnsFailed_NoVolumeDeleteOrCreate`:
     `Containers=[etcd-node-1 State="exited"]`; Ensure → Failed;
     `CreatedContainers`/`StartedContainers`/`EnsuredVolumes`/`DeletedVolumes`
     пусты.
   * `PlainEnsureNode_ExistingRunningContainer_NotRecreated`:
     `Containers=[etcd-node-1 State="running"]`; Ensure → Success;
     `CreatedContainers`/`StartedContainers`/`EnsuredVolumes`/`DeletedVolumes`
     пусты.
   * `PlainEnsureNode_UnattributedVolume_NotDeleted_NoReuse`:
     контейнера нет; `Volumes=[etcd-node-1-data]`,
     `VolumeLabels["etcd-node-1-data"]=new Dictionary<string,string>()`
     (или метки без `etcdnode=member`; не null — существующий том без
     меток); Ensure → Failed; `DeletedVolumes` пуст;
     `CreatedContainers` пуст; `EnsuredVolumes` не содержит старый
     `etcd-node-1-data` (не переиспользован).
   * `PlainEnsureNode_AttributedExistingVolume_Recreated` (N8):
     контейнера нет; `Volumes=[etcd-node-1-data]`,
     `VolumeLabels["etcd-node-1-data"]={"etcdnode":"member"}`; EnsureNodeAsync
     (Spec(1)) → Success; `DeletedVolumes` содержит старый
     `etcd-node-1-data`; `CreatedContainers` содержит новую спеку k=1;
     `EnsuredVolumes` содержит `etcd-node-1-data` и
     `etcd-node-1-snapshots` (созданы заново).
   * `PlainRemoveNode_DeletesOnlyAttributedVolumes`:
     `Containers=[etcd-node-1]`,
     `Inspects["etcd-node-1"].VolumeMounts=["etcd-node-1-data",
     "etcd-node-1-snapshots","foreign-data","attributed-extra"]`;
     `Volumes=["etcd-node-1-data","etcd-node-1-snapshots","foreign-data",
     "attributed-extra"]`; `VolumeLabels["etcd-node-1-data"]={"etcdnode":
     "member"}`, `VolumeLabels["etcd-node-1-snapshots"]={"etcdnode":"member"}`,
     `VolumeLabels["foreign-data"]=new Dictionary<string,string>()`,
     `VolumeLabels["attributed-extra"]={"etcdnode":"member"}`;
     RemoveNodeAsync(1,true) → Success; `RemovedContainers` содержит
     `etcd-node-1`; `DeletedVolumes` содержит `etcd-node-1-data`,
     `etcd-node-1-snapshots`, `attributed-extra` и не содержит
     `foreign-data`; `Inspects` больше не содержит `etcd-node-1` (порядок
     «инспект до удаления» обязателен: при инспекте после удаления
     `attributed-extra` не удалился бы и тест красный).
   * `PlainRemoveNode_AbsentContainer_LabeledVolumeDeleted` (N4):
     контейнера нет (`Containers` пуст, `Inspects` пуст);
     `Volumes=["etcd-node-1-data","etcd-node-1-snapshots"]`,
     `VolumeLabels` обоих `{"etcdnode":"member"}`; RemoveNodeAsync(1,true) →
     Success; `DeletedVolumes` содержит оба тома.
   * `PlainRemoveNode_AbsentContainer_UnlabeledVolumeKept` (N4):
     контейнера нет; `Volumes=["etcd-node-1-data"]`,
     `VolumeLabels["etcd-node-1-data"]=new Dictionary<string,string>()`
     (или метки без `etcdnode=member`; не null);
     RemoveNodeAsync(1,true) → Success; `DeletedVolumes` пуст; том остаётся в
     `Volumes`.
   * `SwarmRemoveNode_AbsentTask_DeletesOnlyAttributedVolumes` (N4):
     `Services=[etcd-node-1]`, `Tasks` пуст (running-таска нет); на движке
     (node/manager) `Volumes=["etcd-node-1-data","etcd-node-1-snapshots",
     "foreign-data"]`; `VolumeLabels` data/snapshots `{"etcdnode":"member"}`,
     `foreign-data` `new Dictionary<string,string>()`; Swarm
     RemoveNodeAsync(1,true) → Success;
     `RemovedServices` содержит `etcd-node-1`; `DeletedVolumes` содержит
     оба `etcd-node-1-*` и не содержит `foreign-data`.
   * `SwarmEnsureNode_ExistingStoppedService_ReturnsFailed_NoVolumeDeleteOrCreate`:
     `Services=[etcd-node-1]` (stopped/без running task); Swarm Ensure →
     Failed (не считает 409/существование успехом); `CreatedService`/
     `CreatedContainers`/`EnsuredVolumes`/`DeletedVolumes` пусты.
   * `RemoveOldKThenEnsureNewK_CreatesFreshContainerAndNewVolumes`:
     `Containers=[etcd-node-1]` с attributed data/snapshots; удалить
     `RemoveNodeAsync(1,true)` → `RemovedContainers` содержит старый,
     `DeletedVolumes` — оба старых; затем `EnsureNodeAsync(Spec(2))` →
     Success, `CreatedContainers` содержит спеку с VolumeName
     `etcd-node-2-data`, Snapshots `etcd-node-2-snapshots`, `EnsuredVolumes`
     содержит новые имена, старые имена не переиспользуются; Inspect/тома
     старого `k` не затронуты повторно.
   - `VolumeInspectTests` (Shared.Docker) — 4 факта: реальный DTO с
     `Mounts` типов volume/bind (только volume с Name попадают в
     `VolumeMounts`); `GetVolumeLabelsAsync` возвращает labels; 404 → null;
     существующий том с `"Labels": null` → `Success` с не-null пустым
     словарём.

**Красная фаза:** новые/обновлённые unit-тесты написать первыми; собрать
`DataCluster.EtcdNode.UnitTests` и `DataCluster.Shared.Docker.UnitTests`
Release отдельными командами (логи `task6-red-build.log`, `EXIT=0` после
минимальных объявлений новых полей/интерфейса без логики — иначе
компиляция не проходит); запустить фильтры `VolumeInspectTests`,
`EtcdNodeDriverContainerSpecTests`, `MembershipDecisionTests`,
`MembershipProcessLeaderEndpointTests` (`task6-red.log`).
**(а) Действительно красные на старом коде (после минимальных объявлений):**
- decision: обновлённый `ProblemAtThreshold_ReturnsCandidate` (старая формула
  требует `EnvironmentMissing=true` → null), `StoppedContainerYoungerThanThreshold_ReturnsCandidate` (старая
  формула требует `NodeDeadSec` и `EnvironmentMissing` → null),
  `BlindInspectionOlderThanThreshold_ReturnsNull` (старая даёт кандидата),
  `RunningHealthSilenceAfterThreshold_ReturnsCandidate` (старая требует
  `EnvironmentMissing` → null), `LeaderUndefined_ReturnsNull` (старая при
  `leaderId=null` даёт кандидата);
- driver: `PlainEnsureNode_ExistingStoppedContainer_…` (старый стартует
  stopped → Success вместо Failed), `PlainEnsureNode_UnattributedVolume_…`
  (старый `EnsureVolumeAsync` 409=успех → создаёт контейнер вместо Failed),
  `PlainEnsureNode_AttributedExistingVolume_Recreated` (старый не удаляет
  старый том), `PlainRemoveNode_DeletesOnlyAttributedVolumes` (старый удаляет
  только фиксированные имена и не удаляет `attributed-extra`),
  `PlainRemoveNode_AbsentContainer_UnlabeledVolumeKept` (старый удаляет
  неатрибутированный том), `SwarmEnsureNode_ExistingStoppedService_…` (старый
  создаёт сервис/тома вместо Failed), `VolumeInspectTests` (нет
  `VolumeMounts`/различения 404 и пустых меток);
- process: `Remove_MemberNotFound_…` (старый возвращает Failed без драйвера),
  `Rollback_AfterProvisioningFailure_…` (старый откат `removeVolume:false` +
  `CleanupKeysAsync`, нет tombstone), `Promote_MemberVanished_…` (старый
  возвращает Failed без отката), `Resume_ProvisioningVotingLeader_…` (старый
  поднимает/промоутит тот же `k` и переводит state в `RUNNING` вместо
  `Failed`/`PROVISIONING`), `Resume_ProvisioningVotingNonLeader_…` (старый
  делает `EnsureNodeAsync`/promote того же `k`, нет remove/нового `k`),
  `Add_LeaderUndefined_…` (старый чистит ключи, нет `REMOVING`).
**(б) Регрессионные/характеризационные (ожидаемо зелёные на старом коде,
обязаны остаться зелёными после):** `Promote_NotInSync_…` (старый
`PromoteAsync` возвращает Failed без удаления), `Remove_MemberRemoveTransient_…`,
`Remove_MemberRemoveTransientStatus_…`, `Remove_MemberRemovePermanent_…`
(старый `RemoveAsync` возвращает Failed без удаления ресурсов/ключей),
`PlainEnsureNode_ExistingRunningContainer_NotRecreated`,
`PlainRemoveNode_AbsentContainer_LabeledVolumeDeleted`,
`SwarmRemoveNode_AbsentTask_…`, `RemoveOldKThenEnsureNewK_…` (старый драйвер
уже удаляет/создаёт фиксированные `-data`/`-snapshots`); обновлённые старые
decision-тесты `ProblemYoungerThanThreshold`, `UnstartedMemberYoungerThanThreshold`,
`NoProblemSince`, `RunningHealthSilenceBeforeThreshold`, `CandidateIsLeader`,
`MultipleCandidates` (на старой формуле зелёные). Зафиксировать
полный лог; при компиляционном провале без новых объявлений — исправить
минимальные объявления, не код логики.

**Зелёная фаза:** пересобрать оба тестовых проекта Release отдельными
командами (`task6-green-build.log`, `EXIT=0`), запустить те же фильтры
`--no-build` (`task6-green.log`): `VolumeInspectTests` 4 passed;
`EtcdNodeDriverContainerSpecTests` 10 новых + существующие; decision-тесты
+4; `MembershipProcessLeaderEndpointTests` +12 случаев; итог `EtcdNode.UnitTests`
537/0/0, `Shared.Docker.UnitTests` 89/0/0; `EtcdNodeProvisionerProbeTests`
(старый `EnsureNode_ProbesNodeByName_NoHostPort`) зелёный; `git diff --check`
пуст; тесты не ослаблены; старые тесты обновлены только по смыслу
Q1-a/N22–N30.

**Критерий:** готово (после задачи 5) — 9 production-файлов реализуют
контракт §2, `EtcdNodeProvisioner.cs` не изменён, `EtcdGateway.cs` изменён
только `StatusCode`/`Body` `EtcdHttpException`, все новые/обновлённые
unit-тесты и `MembershipProcessTests` зелёные в гейтах части 1; провал —
старт stopped-контейнера/переиспользование старого тома/`k`/member-ID,
удаление неатрибутированного/чужого тома, удаление learner при transient
promote, замена лидера/неизвестного лидера, потеря tombstone при отказе,
ослабление/удаление тестов, правка неразрешённых файлов.
**Коммит лида:** `Этап 13, задача 6: production — полная замена члена (member remove → новый learner/новый k → новый контейнер/новые тома)`.

## 6. Гейты части 1, телеметрия, риски, откат

**Единый env-префикс (литерально при каждой команде, не `export`):**
```
mkdir -p /tmp/datacluster-stage13-checks/docker-config
ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage13-checks/docker-config/cli-plugins
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage13-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage13-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage13-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock
```
Сборка и тесты — двумя отдельными командами; тесты только `--no-build`
после сборки; тяжёлые прогоны и тесты — по очереди; полные логи в файлы;
ожидания агента ≤30 с. При недоступности `api.nuget.org` допустим
`-p:RestoreConfigFile=/tmp/.../NuGet.offline.config -p:NuGetAudit=false`
(файлы/версии не менять, факт — в отчёт); при недоступности registry —
штатный `/tmp`-обход из `AGENTS.md`, факт/команда — в отчёт.

**Гейты после задач 0, 5, 6 (задача-гейт части 1, не заменяет задачу 4):**
1. `git diff --name-status 4c3bdb6 -- arch/ src/ frontend/ deploy/ docker/`
   — ровно 30 путей из §1.2; `git diff --check` пуст; `git diff 4c3bdb6 --
   src | grep -nE '^\+.*(TODO|FIXME)'` пуст; grep `Skip =|Skip` в
   изменённых тестовых файлах пуст. `git diff --name-status 4c3bdb6 --
   docs/` покажет отдельное изменение `spec.md` (обновлён под Q1-a
   отдельным субагентом по поручению пользователя) — в 30 путей части 1 не
   входит, не откатывать и не править.
2. Release-сборка `src/DataCluster.slnx` — 0 предупреждений/0 ошибок,
   `EXIT=0`, лог `part1-gate-build-release.log`.
3. Семь юнит-серий `--no-build` — строки `Passed! - Failed: 0, Passed: N,
   Skipped: 0, Total: N` с `N = 126/537/70/89/28/160/154`, `EXIT=0`;
   отдельные логи `part1-gate-unit-<Проект>.log`. При расхождении — разбор
   по логам, не подгонка.
4. `EtcdNode.IntegrationTests` `--no-build` — `Passed! - Failed: 0, Passed:
   94, Skipped: 0, Total: 94`, `EXIT=0`; логи `part1-gate-integration-etcdnode.log`;
   после прогона проверить новый `/tmp/datacluster-etcdm-it-*` с непустым
   `etcd-seed.log`; контейнеров/сетей/томов прогона нет (собственные
   анонимные dangling — own-only удалить, чужие не трогать). Упавший тест —
   только анализ логов и согласие лида на повтор.
5. `grep -rn -E 'repair|Repair' arch/etcdnode` пуст; старые формулы
   канона отсутствуют; обязательные новые формулы по таблице задачи 5
   присутствуют (цикл п.6 зелёной фазы — пустой stdout); grep
   `пересозд`/`environmentMissing` чист по managed-местам; запись `t05` в
   `arch/roadmap/infrastructure.md` не содержит старой посылки о подъёме
   надзором; `git diff --check` пуст.
6. Отчёт каждого исполнителя — `stage-13/task-0-report.md`,
   `task-5-report.md`, `task-6-report.md`; отчёт содержит команды,
   счётчики/`EXIT`, пути логов, телеметрию/зачистку, отклонения/обходы/
   непроверенное. Коммиты только лид после ревью задачи.

**Телеметрия:** все логи — в `/tmp/datacluster-stage13-checks/` (полные,
`cmd > лог 2>&1; echo EXIT=$? >> лог`), не обрезать; новые live-фикстуры
появятся в части 2/3. Упавший сценарий сохраняет окружение через
`MarkFailed`/`reason.txt=failed`; повтор — только после анализа и согласия;
секреты/PEM не писать в логи/отчёты/артефакты; полный `docker inspect` с
`Config.Env` не сохранять. В части 1 проверяется только непустой
`etcd-seed.log` задачи 0.

**Риски части 1:** (1) неверная формула/порог → замена живого узла или
отсутствие замены: покрыть decision-тестами stopped/running/blind/unknown
leader и не менять формулу без канона; (2) удаление неатрибутированных
томов или переиспользование старого `k`/тома → Failed/сохранение томов,
tombstone `REMOVING`, unit-тесты драйвера/rollback; (3) потеря кворума при
замене лидера/без healthy лидера → гварды `StatusFailoverAsync`/leader и
`ResumeAsync`; (4) transient promote/remove удаляет learner или ресурсы →
классификация ошибок и тесты; (5) фейки скрывают ветку → доработать
`RunningDriver`/`RecordingGateway`/`RecordingDelivery`/`CapturingEngine` и
проверить красную фазу; (6) утечка секретов в телеметрии → задача 0 не
логирует пароль/PEM, гейт §11.6 части 3; (7) инфраструктура NuGet/Docker →
`/tmp`-обход и отчёт. Риск `EtcdNodeProvisioner` не меняется; `EtcdGateway.cs`
меняется только `StatusCode`/`Body` `EtcdHttpException`: при обнаружении
другого дефекта — стоп и доклад лиду по spec-first.

**Откат части 1:** необратимых миграций/данных нет; откат — `git revert`
коммитов задач 0/5/6 возвращает старые канон/код (same-k repair) и teardown;
тестовые etcd-контейнеры/тома эфемерны. Отдельное изменение `spec.md` в
рабочем дереве (обновление под Q1-a отдельным субагентом по поручению
пользователя) в часть 1 не входит и при откате части 1 не откатывается.
`wwwroot/index.html` в части 1 не меняется; при случайном побочном
изменении — `git restore` к HEAD. После отката — повторный прогон гейтов
части 1/этапа по решению лида.

## 7. Спека → задачи части 1 и самопроверка

| Требование | Задача части 1 | Проверка |
|---|---|---|
| §1.2, §2 п.7, §3.4–3.5, §4.3, §6.2 «Политика перезапуска», §7 этапы 1/7/13: Q1-a «Полная замена члена» | 5 (канон: 13 файлов `arch/etcdnode/**` + roadmap t05), 6 (код/unit) | 14 канон-файлов, 9 production, 537/89 unit, риг |
| §6.1 тестовый путь, телеметрия без утечек | 0 | `etcdm-it-*`, непустой `etcd-seed.log`, 94/0/0 |
| §6.3 этап 13: канон/код фундамента до живых тестов и приёмки | 5, 6 | дифф 30 путей, гейты §6 |
| §7 этап 1: обновление `arch/etcdnode/**`; roadmap t06 (уже внесён) | 5 | 13 файлов `arch/etcdnode/**`; t06 не трогается; t05 приведён в соответствие §3.5 |
| Замечания N13, N22–N26, N28, N30, N27/N29/N31 (в части контракта) | 5, 6 | контракт §2, тесты и фейки ниже |

- [x] **Покрытие:** §6.1/§6.2/§6.3/§7 в части фундамента покрыты задачами
  0/5/6; живые тесты и приёмка явно отнесены к частям 2/3 без заглушек.
- [x] **Нет заглушек:** у каждой задачи есть файлы, шаги, команды,
  ожидаемые результаты, откат/критерий; новые env/типы/имена заданы.
- [x] **Замечания:** N13 закрыт явными местами 01:182–184, 08:62–63,
  b:1,3–4,10–11 и полным grep; N22 — формула §2, переформулированный
  running-before и новые running-after/stopped/blind/leader-undefined
  decision-тесты; N23 — tombstone без очистки при всех отказах и синхронный
  канон; N24 — конкретные фейки/Arrange; N25 — состояния `CapturingEngine`
  и 10 Arrange; N26 — явное обновление существующего теста; N27 — изменяемый
  `EtcdNodeLiveLeaderEnvironment.cs` прямо назван в задаче 2 части 3; N28 —
  классификация already-absent/transient/permanent и unit-тесты
  (`MemberNotFound`, `MemberRemoveTransient`, `MemberRemoveTransientStatus`,
  `MemberRemovePermanent`); N29 — в части 3; N30 — `leaderId is { } leader`
  и тест; N31 — обновлённый grep-гейт в части 3 (несекретное поле `Id`).
- [x] **Ревью части 1 (N1–N12):** N1 — `EtcdNodeProvisionerProbeTests.cs` в
  составе unit (5 = 1 A + 4 M), `FakeEngine` доработан;
  N2 — `EtcdHttpException.StatusCode`/`Body`, `EtcdGateway.cs` в
  production (9 M), тесты 408/429/503/403; N3 — инспект `VolumeMounts` до
  удаления контейнера, `CapturingEngine` удаляет Inspects/Containers,
  `attributed-extra` делает порядок проверяемым; N4 — точный предикат
  атрибуции (mounts ∪ фиксированные имена + метка `etcdnode=member`),
  отсутствующий контейнер и Swarm, 3 unit-факта; N5 — B1 в
  `b-node-supervisor.md` (19–29); N6 — остаточные «пересозд» в
  01:29/41, enums:14,21,37,61, 05:104, 04:29, README:21–22,94, 08:159;
  README:70 (external) не трогается; N7 — `NodeHealthy` убран, `Volumes`
  задан, `DeleteVolumeAsync`/`GetVolumeLabelsAsync` определены; N8 — 4
  новых факта (permanent 403, vanished learner, Resume не-лидера,
  атрибутированный том); N9 — зелёный канон измерим (цикл по файлам с
  `test "$missing" -eq 0` + точные grep-ожидания); N10 — `spec.md` уже
  содержит Q1-a (§1.2/§2 п.7/§3.5/§6.2/§7), старая формулировка только в
  `draft.md`; оговорка исправлена, таблица §7 разведена; N11 — `AddAsync`
  только следующим тиком;
  N12 — `CleanupAsync` снимает оба суффикса, чужой том own-only
  удаляется в `finally`.
- [x] **Повторное ревью (N9, N10, N13–N19):** N13 — `GetVolumeLabelsAsync`
  различает 404 (`Success(null)`) и существующий том без меток
  (`Success(пустой словарь)`), `EnsureNodeAsync`/предикат/фейки/Arrange
  обновлены, `VolumeInspectTests` +1 факт (4 факта, Shared.Docker 89);
  N14 — `00-etcd-contract.md:22` добавлен в допустимые строки `REMOVING`;
  N15 — инструкции 05/06/13 требуют точные подстроки, цикл возвращает
  EXIT=1 при `MISSING`; N16 — красная фаза разделена на действительно
  красные и регрессионные, ложные причины убраны; N17 — все старые
  decision-тесты получили явные значения полей; N18 — `CapturingEngine`
  получил `ListTasksAsync`/`Tasks`, отказ `ListTasksAsync` — Failed без
  `RemoveServiceAsync`; N19 — обновлены комментарии рига 426–428 и 667–669.
- [x] **Третье ревью (N20–N23):** N20 — четыре process-теста строят
  Arrange через `SeedProvisioningLearner` (задаёт `ConfigKey` N=1,
  state/placed_on), transient/permanent-тесты наследуют `ConfigKey` из
  `Remove_MemberNotFound`; N21 — в `Promote_NotInSync…` добавлен член-лидер
  `Managed(2, 3)` с ClientUrls; N22 — `EnvironmentMissing=true` для
  blind/leader-undefined, `ProblemAtThreshold` переименован и отнесён к
  красной фазе (а), старые decision-тесты — к (б); N23 — порядок пароля в
  `10-etcd-auth.md`: до promote, после promote — подтверждение кредов и
  `/etcd/instances/<id>`.
- [x] **Порядок/файлы:** 0 → 5 → 6; пересечений файлов нет (0 — integration
  env; 5 — только arch; 6 — production/unit + integration rig); параллельных
  задач в части 1 нет.
- [x] **Счётчики:** база 511/85 + 10 драйвера + 4 decision + 12 process = 537;
  Shared.Docker 85 + 4 = 89; интеграции части 1 остаются 94; все расчёты явные,
  фактический `Passed!` первичен.
- [x] **Непроверенное:** сборка/тесты/приёмка не запускались; это
  план по чтению; фактические тексты ошибок и прогоны — за исполнителями.
