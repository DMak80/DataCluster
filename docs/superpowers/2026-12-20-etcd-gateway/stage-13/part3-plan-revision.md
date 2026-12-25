# Этап 13, часть 3 — приведение `plan-3.md` к буквально исполнимому плану: отчёт

**База сверки:** HEAD `df24736` (`Этап 13, часть 2: контрольный прогон AdminPanel.IntegrationTests 12/0/0`), worktree `.worktrees/feat-etcd-gateway`, ветка `feat-etcd-gateway`.
**Статус:** `plan-3.md` приведён к буквально исполнимому плану, статус «план на ревью»; ожидает ревью `stage-13/review-3.md`. Код/канон/юниты/`plan-1.md`/`plan-2.md`/`review-*.md` не трогались, коммиты не делались.
**Проверка:** только читающие команды в фоне (`run_in_background: true`), `job_output` `wait` ≤30 с, полные логи в `/tmp/datacluster-stage13-checks/part3-plan-*.log`.

## Чек-лист правок

- [x] 1. База `df24736`, статус «план на ревью», ссылки на принятые этапы/части и отчёт.
- [x] 2. Актуальные счётчики базы и после задачи 2: Release 0/0; 7 юнит-серий 128/549/70/89/28/160/154 = 1178; `EtcdNode.IntegrationTests` 95/0/0 → 96/0/0; `AdminPanel.IntegrationTests` 12/0/0; `E2ePrepare` 3 образа; приёмка панели 13/13 Ok (база этапа 14).
- [x] 3. Контракт имён `etcd-node-<i>-<n>` (16-битный installation ID от seed, случайный `<n>`, без `k`) во всех сущностях задачи 2: `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name> = <n>` (текущий реестр, удаление при очистке), tombstone `REMOVING`, защита только активными контейнерами, `CreatedRevision`, `client_ca_key_pem=ApiCaKeyPem`, transient promote `in sync with leader` / `not-in-sync`, `RigGateway.ProbeAsync`, `RunUntilAsync`, `AutoReplace`.
- [x] 4. Актуальные сигнатуры/пути/env-переменные/бюджеты/телеметрия/зачистка/откат, красная/зелёная фазы (характеризующий прогон задачи 2), таблица «спека → задача», ссылки; убрать «6 известных фейлов», `TBD` и неактуальные ожидания.
- [x] 5. Границы диффа: база `df24736`, 5 новых A-файлов частей 1–2 + 1 планируемый A задачи 2 (6 A этапа 13), 2 A этапа 14, 130 путей на `df24736` → 132 пути после задачи 2; учёт правок `deploy/`/`docker/` этапа 14.
- [x] 6. Не дублировать уже сделанное: приёмка панели 13/13 Ok (`stage-14/task-7-report.md`), `E2ePrepare` (`part-2-gates-report.md`), живые тесты бутстрапа и AdminPanel↔EtcdNode (`task-1-report.md`, `task-3-report.md`, `part-2-gates-report.md`).

## Сверка с HEAD `df24736`

| Факт | Подтверждение (файл / лог) |
|---|---|
| HEAD `df24736`; `spec.md` == `1a437ec`, `arch/etcdnode/**` == `5251384`; этап 14 принят (`dec16ca`), части 1–2 этапа 13 приняты (`3e56acd`, `b71ef00`, `118406f`, `df24736`) | `part3-plan-git.log:1–25`, `part3-plan-git.log:220–229` |
| Release-сборка 0 warning / 0 error | `stage-13/part-2-verify-report.md:18`, `part-2-gates-report.md:19–26` |
| 7 юнит-серий: 128/549/70/89/28/160/154 = **1178**, 0 failed / 0 skipped | `stage-14/task-7-report.md:13,30–39`, `part-2-gates-report.md:13,32–41` |
| База `DataCluster.EtcdNode.IntegrationTests` **95/0/0**, `AdminPanel.IntegrationTests` **12/0/0** (6 известных фейлов устранены в `part-1-gate-fix-report.md`, перезапуска не было) | `part-2-gates-report.md:16,59,71`, `part-2-verify-report.md:24`, `stage-14/task-7-report.md:15,58–59` |
| `DataCluster.E2ePrepare` — 3 образа на свежем Release | `part-2-gates-report.md:46–52` |
| Приёмка панели 13/13 `Ok`, 7.1–7.7, зачистка без остатков на `6a2323a`; `6a2323a..df24736` в `arch/ src/ frontend/ deploy/ docker/` — только 4 новых A-файла тестов | `stage-14/task-7-report.md:73–86`, `part3-plan-diffcounts.log` |
| Дифф `4c3bdb6..df24736` в гейт-скоупе `arch/ src/ frontend/ deploy/ docker/`: **130 путей (123 M + 7 A)**, удалений нет; 7 A = 2 этапа 14 + 5 частей 1–2; правки `deploy/` (3 M) и `docker/` (1 M) этапа 14 | `part3-plan-diffcounts.log`, `part3-plan-git.log:34–187` |
| Ожидается после задачи 2: +1 A `StopRepairLiveTests.cs` и +1 M `EtcdNodeLiveLeaderEnvironment.cs` → **132 пути (124 M + 8 A)** от `4c3bdb6`; относительно `df24736` — ровно 2 пути; EtcdNode.IntegrationTests **96/0/0** | расчёт по базе и 1 `[Fact]` в новом файле |
| Фактические сигнатуры: `EtcdContourMembers.Build(members, used, installationId)`, `EtcdDomainKeys.StateKey(string nodeId)`, `EtcdNodesParser.ParseUsed/Parse`, `EtcdNodeName.TryParse/Format(ushort, ulong)`, `env.InstallationId`, `env.Gateway`, `env.GetAsync`, `env.PutAsync`, `env.DockerCliAsync`, `env.CleanupOwnManagedObjectsAsync` | `src/DataCluster.EtcdNode.Core/Membership/EtcdContourMembers.cs:20–23`, `EtcdDomainKeys.cs:27–31`, `EtcdNodesParser.cs:19–25`, `EtcdNodeName.cs:23–46`, `SingleLeaderTests.cs:10–75,111–141`, `EtcdNodeLiveLeaderEnvironment.cs:30–37,278–290,346–387,427,434–460,485–489` |
| `client_ca_key_pem = ApiCaKeyPem` в посеве `/workers/api_tls/etcdnode`; transient promote `in sync with leader` / `not-in-sync`; `RigGateway.ProbeAsync`, `RunUntilAsync`, `AutoReplace` уже приняты | `EtcdNodeLiveLeaderEnvironment.cs:334–343`, `BootstrapPasswordLiveTests.cs:93–110`, `part-1-gate-fix-report.md:29–40`, `MembershipProcessTests.cs:161,487–558,813–820` |
| Канон `arch/etcdnode/**` (16 M от `4c3bdb6`) не содержит `repair|Repair`, старых формул, `восстановление` в `06-node-supervision.md`/`b-node-supervisor.md`; новые формулы в 11 файлах | `part3-plan-canon.log`, `part3-plan-formulas.log`, `part3-plan-diffcounts.log` |

## Список исправлений в `plan-3.md`

Все правки точечные, структура и состав задач **2 → 4** сохранены;
636 → 757 строк после приведения к `df24736`, → 761 строка после правок по
`review-3.md` (ниже 1000 строк, деления плана не требует).

1. **Шапка и статус (§1):** база `df24736` (вместо «HEAD после принятой
   части 2» и `4c3bdb6` как базы дифф-гейтов части 3), статус «план на
   ревью»; добавлены ссылки на `spec.md` (`1a437ec`), канон
   `arch/etcdnode/**` (`5251384`), `stage-14/plan.md`,
   `part3-plan-revision.md`; уточнён состав отчётов и зависимость задач.
2. **Счётчики (§1.1–1.2, §3.2, §5):** 7 юнит-серий
   `128/549/70/89/28/160/154 = 1178` (было `126/527/70/88/…`); база
   `EtcdNode.IntegrationTests 95/0/0` → `96/0/0` после задачи 2 (было
   «94 база + Bootstrap + StopRepair»); `AdminPanel.IntegrationTests
   12/0/0`; убрано ожидание «6 известных фейлов»; приёмка панели 13/13
   `Ok` и `E2ePrepare` (три образа) переведены в разряд принятых базовых
   фактов без повторного запуска.
3. **Контракт имён этапа 14 (§1.1–1.2, §2, §3.2, §4.2, §5):**
   `etcd-node-<i>-<n>` (16-битный installation ID от seed, случайный
   64-битный `<n>`, без `k`) во всех assertions задачи 2;
   `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>` со
   значением `<n>` и удалением после успешного нового члена, tombstone
   `REMOVING`, `CreatedRevision`, защита ключей только активными
   контейнерами, `client_ca_key_pem = ApiCaKeyPem`, transient promote
   `in sync with leader`/`not-in-sync`, `RigGateway.ProbeAsync`,
   `RunUntilAsync`, `AutoReplace_DeadNode_NewMember` — как принятые факты
   без повторной реализации.
4. **Фактические сигнатуры и пути на `df24736` (§2):** поллинг
   `EtcdContourMembers.Build(members, used, env.InstallationId)`,
   `EtcdNodesParser.Parse/ParseUsed`, `EtcdDomainKeys.StateKey(string)`,
   `EtcdNodeName.TryParse/Format`, `env.InstallationId`, `env.Gateway`,
   `env.GetAsync/PutAsync/DockerCliAsync/CleanupOwnManagedObjectsAsync`,
   ссылки на номера строк `SingleLeaderTests.cs` и
   `EtcdNodeLiveLeaderEnvironment.cs`; описана точная правка `MarkFailed`/
   `_failed` в `DisposeAsync`; уточнены N29 (`since_unix >=
   thresholdUnix`), N24 (нет host-портов), N31 (`--format` без
   `Config.Env`), characterizing-прогон задачи 2 и полная серия 96/0/0.
5. **Границы диффа (§1.2.2, §3.2 п.1, §4.1):** пересчитано в гейт-скоупе
   `arch/ src/ frontend/ deploy/ docker/`: `4c3bdb6..df24736` = 130 путей
   (123 M + 7 A), после задачи 2 = 132 пути (124 M + 8 A), от
   `df24736` — ровно 2 пути; перечислены 8 A-файлов (5 частей 1–2,
   2 этапа 14, 1 задача 2); убрано ложное «`deploy/`, `docker/`,
   `frontend/` пусты» — указаны 3 M `deploy/` и 1 M `docker/` этапа 14;
   `6a2323a..df24736` — только 4 A-файла тестов, что обосновывает
   сохранение приёмки панели.
6. **Гейты и статические проверки (§3.2):** добавлены гейты отсутствия
   старых имён/ключей/`append-only`, наличия `ListRunningNodeIdsAsync`,
   `DllImport`/`LibraryImport`, `Skip`; уточнён канон-grep (16 M
   `arch/etcdnode/**`, 11 файлов с новыми формулами вместо 13 и
   `newK > oldK`); все `grep -rnI` по дереву снабжены
   `--exclude-dir=bin/obj/.git/.idea/node_modules` во избежание ложных
   срабатываний на бинарниках (проверено на `df24736`,
   `part3-plan-gates-check2.log`: G1/G4/Skip/PInvoke/Repair `EXIT=1`,
   G5 `EXIT=0`).
7. **Приёмка панели и недублирование (§3.3, §4.2–4.3):** вместо
   повторного приёмочного прогона — сверка фактов
   `stage-14/task-7-report.md` §7.5 (`run=Completed`, 13/13 `Ok`,
   7.1–7.7, self-stop, зачистка, `[PHASE]`), env-декларации
   `ADMINPANEL_API__ENDPOINTS__0..N` с динамическими именами
   (`SeedLifecycleProcess.cs:210–231`, `AdminPanelSpecBuilder.cs:15–30`),
   live-проверок `task-3-report.md`/`task-1-report.md`; риск 3 —
   инвалидация приёмки при правках production после `6a2323a`;
   откат с учётом коммитов этапа 14; `/tmp`-обходы NuGet и
   `docker-config/cli-plugins`.
8. **Ссылки и самопроверка (§5):** таблица «спека → задача» дополнена
   контрактом имён и transient promote; все 11 внутренних markdown-ссылок
   проверены на существование (`part3-plan-verify.log`); убраны
   неактуальные ожидания и упоминания паролей в тексте плана.

**Не проверено (не входило в задачу):** исполнение задачи 2
(`StopRepairLiveTests`) и финальных гейтов задачи 4 не запускались;
результаты фиксируются исполнителями в `task-2-report.md` и
`task-4-report.md`; план ожидает ревью `stage-13/review-3.md`.

## Правки по первому ревью плана (`stage-13/review-3.md`, N1–N5)

Все 5 пунктов закрыты точечно, состав задач 2 → 4, база `df24736`,
счётчики и границы 132 пути не пересчитывались (остаются прежними):

| Пункт | Правка |
|---|---|
| N1 [Высокая] | Гейт `inspect` (§3.2 п.2) расширен до `docker [volume] inspect --format` и включает `CreatedAt` в список несекретных полей — согласно шагам §2 п.2/5 |
| N2 [Средняя] | `DockerCliAsync` (`:645` → `:427`) и `CleanupOwnManagedObjectsAsync` (`:652` → `:434`) исправлены в `plan-3.md` и в таблице сверки настоящего отчёта |
| N3 [Средняя] | Схема §2 п.6: `try/catch` вместо `try/catch/finally`; destructive cleanup выполняется после `try/catch` только при нормальном завершении, при исключении — `MarkFailed()` и сохранение окружения |
| N4 [Низкая] | §1.1 п.2: «§6.3 спеки и гейты §3.2 настоящего плана» вместо «§6.3/§11 спеки» |
| N5 [Низкая] | §4.1: «`EtcdNodeProvisioner.cs` не меняется задачей 2 (уже изменён в базе `df24736` и входит в 132 пути)» |

Статус: `plan-3.md` готов к повторному ревью НОВЫМ субагентом (высокая
важность пункта N1); повторное ревью, исполнение и коммиты не выполнялись.
