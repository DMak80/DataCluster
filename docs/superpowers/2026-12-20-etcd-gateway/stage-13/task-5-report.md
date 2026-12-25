# Этап 13, часть 1, задача 5 — отчёт: канон под Q1-a «Полная замена члена»

Worktree: `.worktrees/feat-etcd-gateway`. База: `4c3bdb6`. Спека: [`../spec.md`](../spec.md) §3.5/§6.2. План: [`plan-1.md`](plan-1.md) §4, §1.2 п.2, §2, §6. Коммиты не делаются (делает лид после ревью).

## Чек-лист: 14 файлов канона

- [x] 1. `arch/etcdnode/06-node-supervision.md`
- [x] 2. `arch/etcdnode/04-placement.md`
- [x] 3. `arch/etcdnode/processes/b-node-supervisor.md`
- [x] 4. `arch/etcdnode/processes/h-node-stop.md`
- [x] 5. `arch/etcdnode/05-membership.md`
- [x] 6. `arch/etcdnode/processes/a-membership.md`
- [x] 7. `arch/etcdnode/processes/enums.md`
- [x] 8. `arch/etcdnode/01-agent.md`
- [x] 9. `arch/etcdnode/07-api.md`
- [x] 10. `arch/etcdnode/README.md`
- [x] 11. `arch/etcdnode/08-operability.md`
- [x] 12. `arch/etcdnode/10-etcd-auth.md`
- [x] 13. `arch/etcdnode/processes/f-api-tls.md`
- [x] 14. `arch/roadmap/infrastructure.md` (t05)

## Чек-лист: проверки

- [x] Красная фаза (`task5-red.log`)
- [x] Зелёная фаза п.1 (`repair|Repair`)
- [x] Зелёная фаза п.2 (старые формулы)
- [x] Зелёная фаза п.3 (`восстановление` в 06/b)
- [x] Зелёная фаза п.4 (`environmentMissing`)
- [x] Зелёная фаза п.5 (`пересозд`)
- [x] Зелёная фаза п.6 (цикл обязательных формул)
- [x] Зелёная фаза п.7 (`REMOVING`, `task5-green-removing.log`)
- [x] Зелёная фаза п.8 (`git diff --check`, ссылки, N13)
- [x] Зелёная фаза п.9 (t05 roadmap)
- [x] `git diff --name-status` (14 M канон в скоупе + предсуществующее spec.md)

## Красная фаза (до правок)

Скрипт: `/tmp/datacluster-stage13-checks/task5-red.sh`, полный лог: `/tmp/datacluster-stage13-checks/task5-red.log` (job `bash-71ca614daa994f8a`, EXIT=0).

| Команда | Ожидание | Факт | EXIT |
|---|---|---|---|
| `grep -rn -E 'repair\|Repair' arch/etcdnode` | 28 строк в 10 файлах | 28 строк в 10 файлах (`06:37,51,52,71,76,77,83,91`, `07:167`, `05:71`, `b:1,10,30`, `f:97`, `h:48,50,70,76,78,79`, `01:37,183`, `08:24,46,63,228`, `04:44`, `10:50`) | 0 |
| `grep -rn -E 'с сохранённым volume\|сохранёнными volume\|Тома надзор не уничтожает\|переживает пересоздание\|ключи очистить\|восстановление окружения' arch/etcdnode` | строки старых формул найдены | 4 строки: `06:72`, `b:3`, `b:33`, `01:41` | 0 |
| `grep -rn 'пересозд' arch/etcdnode` | 28 строк, из них managed-места по плану | 28 строк, managed-места совпадают с планом (`06:44,83`, `05:104`, `b:33`, `enums:14,21,37,61`, `h:48,76`, `01:29,41`, `README:22,94`, `08:159,229`, `04:29,44`) | 0 |
| `grep -rn 'environmentMissing' arch/etcdnode` | `b:28` | `arch/etcdnode/processes/b-node-supervisor.md:28` | 0 |
| `grep -rn -E 'Полная замена члена\|tombstone\|newK > oldK\|DockerInspectionSucceeded\|ContainerNotRunning' arch/etcdnode` | пусто | пусто | 1 |
| `grep -nE 'надзор лидера\|поднимает только другой EtcdNode\|механику перезапуска EtcdNode' arch/roadmap/infrastructure.md` | старая посылка t05 найдена | `36: надзор лидера (остановившийся etcdNode-контейнер поднимает только другой` | 0 |

## Правки по файлам (1–14)

Порядок правки соответствовал нумерации плана §4 п.1–14; общий дифф — `/tmp/datacluster-stage13-checks/task5-diff.log`.

1. `arch/etcdnode/06-node-supervision.md` — вступление: «надзор» = наблюдение живости + orphan-cleanup, полную замену ведёт `05` §4; §1: `ManagedDeadFact`, `DockerInspectionSucceeded`, `ContainerNotRunning`, `ProblemSinceUnix`, `EnvironmentMissing` (только диагностика), формула `DetectDeadReplacement`, слепая инспекция = Failed-тик без факта/замены; §2 переименован в «Полная замена managed-члена» (положительный docker-факт немедленно без `NodeDeadSec` → `member remove` → удаление старого контейнера/атрибутированных томов → tombstone `REMOVING` → новый learner с новым member-ID/`newK > oldK`, новый контейнер/тома → health/пароль/catch-up/promote; seed/external не заменяются); §3 orphan-cleanup с атрибуцией, чужие/неатрибутированные не трогаются; §4 одна структурная операция за тик, тома живого члена неприкосновенны; §5 таблица и правила без `repair` (managed — полная замена через `MembershipProcess`).
2. `arch/etcdnode/04-placement.md` — «создание/замена managed-узла»; `<k>` сквозной, `newK > oldK`, при каждой замене новые контейнер/тома, старые удаляются только при атрибуции; убрано «data-dir старого при возврате» и «пересоздаёт repair лидера» → «заменяется полностью (не подъём в прежнем контейнере)» со ссылками на `06` §5 / `h-node-stop` §3.
3. `arch/etcdnode/processes/b-node-supervisor.md` — заголовок «B. NodeSupervisor (наблюдение и orphan-cleanup)»; B1: успешная инспекция задаёт `DockerInspectionSucceeded=true`, `ContainerNotRunning = inspect.Value is null or { Running: false }`, `EnvironmentMissing = ContainerNotRunning` (диагностика), слепая инспекция — Failed-тик без факта/замены, сохранён переход `UNREACHABLE`, формула `DetectDeadReplacement`) и новый формат факта в A3; B2 — только передача факта в membership, полная замена по контракту `05` §2/§4 без `newK > oldK`/`REMOVING` в этом файле; B3 — атрибутированный снос, включая snapshots-only; финальный инвариант — слепая инспекция и атрибуция томов.
4. `arch/etcdnode/processes/h-node-stop.md` — §3 и §5: managed после останова — Полная замена члена (`member remove` → удаление старого контейнера/атрибутированных томов → новый learner с новым member-ID/`newK > oldK` → новый контейнер/тома → catch-up/promote); §5 заголовок «Связь с seed-self-stop и полной заменой»; убраны `repair` и «пересоздаёт».
5. `arch/etcdnode/05-membership.md` — §1 `StatusFailoverAsync` + N26 (при успешном статусе, но неизвестном лидере листы нового `k` → tombstone `REMOVING`); §2 `newK = NextNumber(managed + nodes)`, `newK > oldK`, новый learner/new member-ID, новые контейнер/тома, отказы (member-add → tombstone `REMOVING` без очистки ключей; контейнер/пароль → member remove + удаление нового контейнера/атрибутированных томов + tombstone; transient promote не удаляет; откат при исчезнувшем члене/постоянном отказе), единое правило tombstone; §3 перебор `keepTombstone:false`; §4 «Полная замена члена» с одинаковой формулой `DetectDeadReplacement` и семантикой полей; §5 tombstone живёт до успешного нового члена; §6 резюм `PROVISIONING` (running — пароль/promote; stopped/absent не-лидер — полная замена без `EnsureNodeAsync` того же `k`; лидер/неизвестный лидер — Failed без удаления), «Новому контейнеру пароль выдаётся заново».
6. `arch/etcdnode/processes/a-membership.md` — A0 `StatusFailoverAsync` и отсутствие общего раннего выхода при `LeaderMemberId == null` (N26); A2 резюм `PROVISIONING` с полной заменой stopped/absent не-лидера; A3 формула `DetectDeadReplacement` с `DockerInspectionSucceeded`, `ContainerNotRunning`, `ProblemSinceUnix`, `EnvironmentMissing` (диагностика), `member remove` → удаление контейнера/атрибутированных томов → tombstone `REMOVING` → недобор с `newK > oldK`; A4 `keepTombstone:false` только для перебора; A5 `newK = NextNumber(managed + nodes)`, `newK > oldK`, новый learner/контейнер/тома, отказы с tombstone без очистки ключей, transient promote не удаляет; A6 orphan-ключи и tombstone удаляются только после успешного нового члена.
7. `arch/etcdnode/processes/enums.md` — §1: `REMOVING` = tombstone старого/неудавшегося `k` (ключи до следующего номера), `PROVISIONING` — новый learner/новый контейнер/новые тома, `RUNNING` — voting + подтверждённый auth, добавлены переходы по A; «`UNREACHABLE` само по себе не влечёт замены»; §3 `managed` — новый member-ID/`k`/контейнер/тома, старые не переиспользуются; §4 фазы `replacing`/`removing`/`add-learner`/`promoting` с tombstone и `keepTombstone`; §5 `managed` создан/заменён агентом-лидером, `same-k не поднимается`, ссылка на `06` §5 / `05` §2/§4.
8. `arch/etcdnode/01-agent.md` (N13) — роль `managed` «создаётся/заменяется лидером»; остановленный managed — полная замена члена; тома новые при замене, старые удаляются при атрибуции (убрано «переживает пересоздание»); §3 применение нового серта — Полная замена через `MembershipProcess`, seed/external — владелец; строка про сервисы (`пересоздании`) не тронута.
9. `arch/etcdnode/07-api.md` — §3 применение нового серта: `POST /api/etcd/stop` + Полная замена контейнера/томов/члена по `06` §5, `h-node-stop` §3, не подъём того же контейнера/члена.
10. `arch/etcdnode/README.md` — строки 21–22 «надзор и полная замена managed-узлов»; строка 94 «health-пробы, полная замена, снос осиротевших объектов»; строка 70 (внешние узлы «не пересоздаются») не тронута.
11. `arch/etcdnode/08-operability.md` (N13) — `ReconcileLoop`: кворум-гейт → наблюдение фактов → `MembershipProcess` (недобор/перебор/Полная замена) → orphan-cleanup; порядок в §1 без repair; §2 одна структурная операция/полная замена без отдельного шага подъёма; §3 потеря/отказ узла → Полная замена с новым member-ID/`k`/контейнером/томами; R4 «требует полной замены managed-узла (новый контейнер/тома/член)»; чеки §7 — лидер полностью заменяет managed-члена/контейнер/тома (`newK > oldK`).
12. `arch/etcdnode/10-etcd-auth.md` — §3 строка «managed, создание/полная замена члена», «контейнер новый/поднят, API отвечает, пароль выдаётся заново до promote»; правило о новой доставке пароля новому контейнеру до promote и подтверждении кредов/`instances` после promote (порядок как в `05` §2); строка 119 о нестойкости пароля не изменена.
13. `arch/etcdnode/processes/f-api-tls.md` — §6 managed применяет новый серт полной заменой члена/контейнера/новых томов (`member remove` → новый learner/новый `k` → promote), seed/external — владелец; `repair` убран; строки про `e-services` (`пересоздание` контейнеров сервисов) не тронуты.
14. `arch/roadmap/infrastructure.md` (t05) — «Почему отложено»: полная замена managed-члена уже реализована (остановленный/умерший managed-узел заменяется полностью, старый контейнер и атрибутированные тома удаляются, новый member/`k`/контейнер/тома — по 06 §5 и 05 §2); утилизация прочих остановившихся контейнеров вне managed-замены; «Граница»: только утилизация остановившихся контейнеров, полную замену managed-члена не меняет. `t04`/`t06` не тронуты.

## Зелёная фаза (9 проверок)

Скрипт: `/tmp/datacluster-stage13-checks/task5-green.sh`, полный лог: `/tmp/datacluster-stage13-checks/task5-green.log`, отдельный лог п.7: `/tmp/datacluster-stage13-checks/task5-green-removing.log` (финальный прогон — job `bash-97e8c0fc336248b5`, EXIT=0).

| № | Команда | Ожидание | Факт | EXIT |
|---|---|---|---|---|
| 1 | `grep -rn -E 'repair\|Repair' arch/etcdnode` | пусто | пусто | 1 |
| 2 | `grep -rn -E 'с сохранённым volume\|сохранёнными volume\|Тома надзор не уничтожает\|переживает пересоздание\|ключи очистить\|восстановление окружения' arch/etcdnode` | пусто | пусто | 1 |
| 3 | `grep -rn 'восстановление' arch/etcdnode/06-node-supervision.md arch/etcdnode/processes/b-node-supervisor.md` | пусто | пусто | 1 |
| 4 | `grep -rn 'environmentMissing' arch/etcdnode` | пусто | пусто | 1 |
| 5 | `grep -rn 'пересозд' arch/etcdnode` | только external/seed/сервисы | 10 строк: `f-api-tls.md:76,104`, `e-services.md:92,110,125,131,160`, `01-agent.md:69`, `00-etcd-contract.md:256`, `README.md:70`; в managed-каноне нет | 0 |
| 6 | цикл из 27 пар `файл\|формула`, `grep -qiF` + `test "$missing" -eq 0` | пустой stdout, `test` = 0 | пустой stdout, `EXIT=0` | 0 |
| 7 | `grep -rnw 'REMOVING' arch/etcdnode` | только `06`, `05`, `a`, `enums`, `00-etcd-contract.md:22` | 22 строки только в этих 4 файлах + неизменённом `00-etcd-contract.md:22` | 0 |
| 8 | `git diff --check` + проверка ссылок + сверка Q1-a/N22/N23/N28/N30 | пусто / ссылки валидны | `git diff --check` пуст (EXIT=0); `LINKS_BAD=0` (EXIT=0, лог `task5-links.log`); формула `DetectDeadReplacement` идентична в `06` §1, `05` §4, `a` A3, `b` B1 (`task5-extra.log`); CJK-вкраплений 0 | 0 |
| 9 | `grep -nE 'надзор лидера\|поднимает только другой EtcdNode\|механику перезапуска EtcdNode' arch/roadmap/infrastructure.md`; `grep -n 'полная замена managed-члена' arch/roadmap/infrastructure.md` | пусто / запись t05 найдена | пусто (EXIT=1); `35:- **Почему отложено**: полная замена managed-члена уже реализована —` (EXIT=0) | 1 / 0 |

## Гейты диффа и иерархии ссылок

`git diff --name-status` (лог `task5-green.log`, строки 64–79): ровно **14 M** канон в скоупе —
`arch/etcdnode/01-agent.md`, `04-placement.md`, `05-membership.md`, `06-node-supervision.md`,
`07-api.md`, `08-operability.md`, `10-etcd-auth.md`, `README.md`,
`processes/a-membership.md`, `processes/b-node-supervisor.md`, `processes/enums.md`,
`processes/f-api-tls.md`, `processes/h-node-stop.md`, `arch/roadmap/infrastructure.md` —
плюс предсуществующее `M docs/superpowers/2026-12-20-etcd-gateway/spec.md` вне скоупа (не трогался).
Удалений/добавлений нет; `git diff --check` пуст (EXIT=0).

Иерархия ссылок проверена скриптом `/tmp/datacluster-stage13-checks/task5-links.sh` (лог `task5-links.log`): все локальные markdown-ссылки в 14 файлах разрешаются в существующие файлы, перешагивания через уровень нет (`LINKS_BAD=0`, EXIT=0). Уровни: `README.md` — 2, `NN-*.md` и `arch/roadmap/infrastructure.md` — 3, `processes/*.md` — 4.

Сверка с контрактом §2: формула `DetectDeadReplacement` и семантика полей записаны одинаково в `06` §1, `b` B1, `05` §4, `a` A2/A3; единое правило tombstone (`REMOVING` при отказе member-add и откате контейнера/пароля, ключи не очищаются до следующего номера; `keepTombstone:false` только для перебора; transient promote не удаляет) — в `05` §2/§5, `a` A3/A5/A6, `enums` §1/§4; факты вне Q1-a (бутстрап, auth, DR-слепки, e-services, seed/external) не менялись.

## Правки по ревью (N1–N2)

Ревью: [`review-1.md`](review-1.md) (вердикт «правки нужны, блокеров нет», 2 пункта Средняя). Обе правки точечные, скоуп не расширялся, коммиты не делались.

- **N1 [Средняя] Ссылка на классификацию ошибок `member remove` ведёт в разделы, где её нет** — исправлено: компактная классификация из `plan-1.md` §2 (208–227) добавлена в `arch/etcdnode/processes/a-membership.md` A3 (строки 55–68, единое место для всех путей `RemoveAsync` A2/A3/A4/A5): `absent` («member not found» без учёта регистра по типизированным `StatusCode`/`Body` или `fresh is null` → вывод состоялся, продолжить `driver.RemoveNodeAsync` и tombstone/чистку по флагу), `transient` (не-`EtcdHttpException`, включая `EtcdUnreachableException`/`HttpRequestException`/`TimeoutException`/отмену не по вызывающему токену/`ApplicationException` резолва лидера, и `EtcdHttpException` 408/429/5xx → Failed без удаления ресурсов/ключей, повтор тиком), `permanent` (прочий `EtcdHttpException` 4xx → Failed без удаления, при откате ресурсы и tombstone сохраняются). Ссылка в `arch/etcdnode/05-membership.md:78-79` приведена к `A3`; дублирования классификации нет.
- **N2 [Средняя] Порядок `member add` и записи листов противоречит между `05` §2 и A5** — исправлено: `arch/etcdnode/05-membership.md:30-34` приведён к порядку A5 — сначала листы `/etcd/nodes/<newK>/{state=PROVISIONING,placed_on}`, затем `member add` learner'ом с новым member-ID; остальной текст §2 не менялся. Теперь `:58-61` (отказ `member add` → tombstone `REMOVING`) согласуется с `:30-34` и `a-membership.md:77-78`.

**Повторные проверки после правок (все 9 зелёных grep-гейтов плана §4 + ссылки/формула):**
скрипты `/tmp/datacluster-stage13-checks/task5-review-{green,links,extra}.sh`, полные логи `task5-review-green.log`, `task5-review-green-removing.log`, `task5-review-links.log`, `task5-review-extra.log` (job `bash-35cc0418d2b74676`, EXIT=0).

| Проверка | Ожидание | Факт | EXIT |
|---|---|---|---|
| п.1 `grep -rn -E 'repair\|Repair' arch/etcdnode` | пусто | пусто | 1 |
| п.2 старые формулы (`с сохранённым volume\|…\|восстановление окружения`) | пусто | пусто | 1 |
| п.3 `grep -rn 'восстановление' 06 b` | пусто | пусто | 1 |
| п.4 `grep -rn 'environmentMissing' arch/etcdnode` | пусто | пусто | 1 |
| п.5 `grep -rn 'пересозд' arch/etcdnode` | только external/seed/сервисы | те же 10 строк: `f-api-tls:76,104`, `e-services:92,110,125,131,160`, `01:69`, `00:256`, `README:70` | 0 |
| п.6 цикл 27 обязательных формул + `test "$missing" -eq 0` | пустой stdout | пустой stdout | 0 |
| п.7 `grep -rnw 'REMOVING' arch/etcdnode` (`task5-review-green-removing.log`) | только `06`, `05`, `a`, `enums`, `00:22` | 22 строки только в этих файлах | 0 |
| п.8 `git diff --check`; ссылки (`task5-review-links.log`); CJK/формула (`task5-review-extra.log`) | пусто / `LINKS_BAD=0` / `FORMULA_OK`×4 | `git diff --check` пуст; `LINKS_BAD=0`; `CJK_LINES=0`; `FORMULA_OK`×4 | 0 |
| п.9 t05 roadmap (старая посылка / «полная замена managed-члена») | пусто / строка 35 | пусто / `35: …полная замена managed-члена уже реализована —` | 1 / 0 |
| `git diff --name-status` | 14 M канон + предсуществующее spec.md | без изменений: 14 M канон + `M docs/.../spec.md` | 0 |

## Отклонения и непроверенное

- Отклонений от плана §4 нет. Нумерация строк в `f-api-tls.md` для сервисных «пересозданий» сдвинулась с `76,102` на `76,104` из-за добавления 2 строк в §6; это разрешённые места про `e-services`, не managed-канон.
- Первичная попытка проверки CJK через `grep -P` в `task5-links.sh` (неподдерживаемый флаг на macOS) заменена Python-проверкой в `task5-extra.log` (`CJK_LINES=0`, EXIT=0); скрипт `task5-links.sh` очищен, финальный лог `task5-links.log` не содержит ошибок.
- Не проверено: соответствие канона будущему production-коду задачи 6 (канон обновлён spec-first до кода, реализация и юнит/интеграционные прогоны — задача 6 и гейты части 1); живые прогоны docker/etcd для Q1-a не запускались (в задачу 5 не входят).
