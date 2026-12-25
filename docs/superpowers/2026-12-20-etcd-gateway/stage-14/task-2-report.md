# Этап 14, задача 2 — Канон `arch/` (spec-first): отчёт

**Ветка:** `feat-etcd-gateway`, worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`, HEAD `b8fc870`.
**Скоуп:** только `arch/**` + настоящий отчёт. Код/тесты/`spec.md`/`stage-13/plan-2.md`/`stage-13/plan-3.md`/`review*.md` не трогать; коммиты не делать.
**Логи:** `/tmp/datacluster-stage14-checks/task2-*.log`.

## Чек-лист файлов (20)

- [x] `arch/etcdnode/04-placement.md` — единственное место формата `etcd-node-<i>-<n>` (§2.1)
- [x] `arch/etcdnode/00-etcd-contract.md` — единственное место ключей `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>`, `/settings/etcdnode/installationId`, SAN-набора (§1/§2/§5/§6/§6.1)
- [x] `arch/etcdnode/01-agent.md`
- [x] `arch/etcdnode/05-membership.md`
- [x] `arch/etcdnode/06-node-supervision.md`
- [x] `arch/etcdnode/07-api.md`
- [x] `arch/etcdnode/08-operability.md`
- [x] `arch/etcdnode/README.md`
- [x] `arch/README.md`
- [x] `arch/etcdnode/processes/a-membership.md`
- [x] `arch/etcdnode/processes/b-node-supervisor.md`
- [x] `arch/etcdnode/processes/enums.md`
- [x] `arch/etcdnode/processes/d-seed-lifecycle.md`
- [x] `arch/etcdnode/processes/h-node-stop.md`
- [x] `arch/etcdnode/processes/f-api-tls.md`
- [x] `arch/etcdnode/processes/e-services.md`
- [x] `arch/startup-panel/01-module.md`
- [x] `arch/startup-panel/03-startup-process.md`
- [x] `arch/startup-panel/04-tls-zip.md`
- [x] `arch/roadmap/infrastructure.md`

## Чек-лист grep-гейтов

- [x] Красная фаза: старые формулы зафиксированы до правок (`task2-red.log`)
- [x] §5 задача 2 grep 1: `etcd-node-<k>|newK > oldK|NextNumber|/etcd/nodes/<k>|по k|по \`k\`|least-k|<i>-<k>-<n>` → пусто (EXIT 1)
- [x] §5 задача 2 grep 2: `etcd-node-1\.\.7|etcd-node-{i}|etcd-node-1", "etcd-node-2` → пусто (EXIT 1)
- [x] §5 задача 2 grep 3: `installationId|/etcd/nodes/<n>/|/etcd/nodes/used/` → определения в `00-etcd-contract.md` §1/§5, `04-placement.md` §2.1 и ссылки/упоминания в остальных файлах (`task2-green.log`, G3)
- [x] §6.1 gate 1: `newK|oldK|NextNumber|/etcd/nodes/<k>|...` → пусто (EXIT 1)
- [x] §6.1 gate 2: `Enumerable.Range(1, 7)...|DNS:etcd-node-7|"etcd-node-1", "etcd-node-2"` → пусто по `arch/` (EXIT 1); вне скоупа (`src/`, `deploy/`) осталось 16 совпадений — задачи 4 и 7
- [x] §6.1 gate 3: `/etcd/nodes/[0-9]+/state|...|StateKey\(int|PlacedOnKey\(int|ParseNodeK|ExactManagedK|...` → пусто по `arch/` (EXIT 1); вне скоупа (`src/`, `deploy/`) осталось 28 совпадений — задачи 4 и 7
- [x] `git diff --check` → пусто (EXIT 0)
- [x] Проверка иерархии ссылок `arch/` (уровень 3 не ссылается на `processes/*`): `BAD_LINKS=0`, `task2-hierarchy.log`
- [x] `git diff --name-status` → только 20 файлов `arch/**` + untracked отчёт (`task2-final.log`)

## 1. Красная фаза (до правок)

Лог: `/tmp/datacluster-stage14-checks/task2-red.log` (job `bash-1251c622e946425a`), HEAD `b8fc870`, до внесения правок.

| Команда | EXIT | Факт до правок |
|---|---|---|
| §5 задача 2 grep 1 (`etcd-node-<k>\|newK > oldK\|NextNumber\|/etcd/nodes/<k>\|по k\|least-k\|<i>-<k>-<n>`) | 0 | 72 совпадения в 15 файлах `arch/` (`04-placement`, `00-etcd-contract`, `01-agent`, `05-membership`, `06-node-supervision`, `07-api`, `08-operability`, `README`, `etcdnode/README`, `processes/{a,b,d,h,enums}`, `startup-panel/{01-module,03-startup-process}`) |
| §5 задача 2 grep 2 (`etcd-node-1\.\.7\|etcd-node-{i}\|etcd-node-1", "etcd-node-2`) | 0 | 2 совпадения: `arch/etcdnode/00-etcd-contract.md:50`, `arch/etcdnode/processes/f-api-tls.md:52` |
| §6.1 gate 1 | 0 | те же + `newK`, `newK+1`, `etcd-node-<newK>`, `/etcd/nodes/<newK>/{...}`, `etcd-node-<k>-data` |
| §6.1 gate 2 (включая `src/`, `deploy/`) | 0 | 16 совпадений (вне скоупа задачи: `src/`, `deploy/`) |
| §6.1 gate 3 (включая `src/`, `deploy/`, `docker/`) | 0 | 28 совпадений (вне скоупа задачи: `src/`, `deploy/`) |
| Дополнительный скан `\bk\b\|etcd-node-\|/etcd/nodes/\|installationId\|CreatedRevision\|used/` по `arch/` | 0 | выявлены также `arch/roadmap/infrastructure.md:37` (`новый member/\`k\`/контейнер/тома`), `arch/etcdnode/07-api.md:191` (`etcd-node-1`), `arch/etcdnode/01-agent.md:94` (`etcd-node-<j>`), `arch/etcdnode/05-membership.md:16,154`, `arch/etcdnode/processes/a-membership.md:21,36,59`, `arch/etcdnode/processes/f-api-tls.md:98`, `arch/etcdnode/08-operability.md:74` — включены в скоуп 20 файлов; `arch/startup-panel/04-tls-zip.md` и `arch/etcdnode/processes/e-services.md` старых формул не содержат, но проверены на SAN/иерархию ссылок |

Инвентарь: `/tmp/datacluster-stage14-checks/task2-inventory.log` (job `bash-9f181c6e69bc4740`), `34` файла в `arch/`, `git status` — только untracked из плана/отчётов этапа 13/14 и `src/.idea/`.

## 2. Правки по файлам

| Файл | Что сделано |
|---|---|
| `arch/etcdnode/04-placement.md` | Вводная, §2, §3, §5 → `<name>`/`<n>` со ссылкой на §2.1. Новый §2.1 — **единственное место формата**: таблица ровно трёх частей `etcd-node-<i>-<n>`, regex `^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$`, источник 16-битного `<i>` (seed, CSPRNG 2 байта, `/settings/etcdnode/installationId`), генерация/уникальность `<n>` (CSPRNG 8 байт, `x16`), пример `etcd-node-00a3-7f3c9a21b4e60d58`, длина ≤ 63, связь с `/etcd/nodes/<n>/{state,placed_on}`, append-only `/etcd/nodes/used/<name>`, tombstone `REMOVING` по `<n>`, критерий `CreatedRevision` = `Kv.ModRevision` однократной NotExists-записи (ссылки на `00-etcd-contract.md` §1/§5, `processes/{a,b,d}`). Таблица флагов с `<name>` (включая `initial-cluster` по `Member.Name`), тома `<name>-data`/`-snapshots`, `/etcd/instances/<id>` = `<name>` |
| `arch/etcdnode/00-etcd-contract.md` | §1: `/etcd/nodes/<n>/{state,placed_on}` и append-only `/etcd/nodes/used/<name>` (никогда не удаляется, `segments[3]="used"` игнорируется, `CreatedRevision` = `ModRevision`, не защищает docker-сирот), `<id>` = `<name>` в instances/api; **единственное место SAN-набора** — ядро `etcdnode`, `etcd-seed`, `localhost`, `host.docker.internal`, `IP:127.0.0.1` + фактические имена из member list + ожидаемое `<name>` нового члена ДО создания контейнера. §2: инвариант истории имён, fail-closed `AddAsync` при невалидном installation ID. §5: строка `/settings/etcdnode/installationId` (4 hex, seed, txn NotExists, без env-фоллбека, восстановление — правка ключа оператором). §6: зарезервирован префикс `etcd-node-`. §6.1: bootstrap — 5 ключей без предсказуемых имён; декларация «managed-узлы + seed» записывается seed при достижении условия вывода до self-stop |
| `arch/etcdnode/01-agent.md` | §1–§3: тома/контейнер/hostname/discovery по `<name>` со ссылкой на `04-placement.md` §2.1; managed-env без installation ID (читается из `/settings/**`); §4: условие вывода seed по строгому `<i>-<n>` + `/etcd/nodes/used/`, ссылка на `d-seed-lifecycle.md` §1, запись endpoint-декларации до вывода |
| `arch/etcdnode/05-membership.md` | §1–§6: убраны `NextNumber`, `newK > oldK`, least-k; `<name>` генерируется до `member add` с проверкой уникальности по истории+текущим объектам, `<i>` == установки; запись `/etcd/nodes/<n>/{state=NOT_INITIALIZED,placed_on}` и `/etcd/nodes/used/<name>` до `member add`; `member add` с полем `name`; перевыпуск SAN до контейнера; тома `<name>-data`/`-snapshots`; tombstone `REMOVING` по `<n>`; кандидат перебора/замены — минимальный `CreatedRevision`; external при чужом `<i>`/отсутствии в `used`; reconcile-чистка не трогает `/etcd/nodes/used/`; `MemberAddAsync` с `name` |
| `arch/etcdnode/06-node-supervision.md` | §1–§3, §5: health-проба `http://<name>:2379`; полная замена с новым `<n>`/`<name>`; orphan-cleanup разбирает полные имена через формат + `<i>` → `<n>` и защищает **только** свежий member list (B3), append-only `/etcd/nodes/used/` не защищает сироты; таблица ролей — managed `<name>` |
| `arch/etcdnode/07-api.md` | §1: URL `https://<name>:8080`; §2: `member add` с `name` и перевыпуск SAN до контейнера; §3: SAN по `00-etcd-contract.md` §1, discovery `https://<name>:8080` и пример JSON с валидным именем `etcd-node-00a3-7f3c9a21b4e60d58` |
| `arch/etcdnode/08-operability.md` | §1, §3, §7: managed `<name>`, `/etcd/nodes/<n>/state`, полная замена с новым `<n>`/`<name>`, условие вывода seed по строгому peer-URL-паттерну `<i>-<n>` + `/etcd/nodes/used/` и запись endpoint-декларации до вывода, ссылка на `04-placement.md` §2.1 |
| `arch/etcdnode/README.md`, `arch/README.md` | Сводные упоминания → `<name>` + ссылка на `04-placement.md` §2.1 (формат не дублируется); в `arch/README.md` (уровень 1) ссылка только на уровень 2, путь к `04-placement.md` указан текстом без перешагивания уровня |
| `arch/etcdnode/processes/a-membership.md` | A0/A2/A3/A4/A5/A6: fail-closed при отсутствии installation ID до записи листов; managed по строгому `<i>-<n>` + `used` (`CreatedRevision`); генерация `<name>`/`occupiedNames`, запись `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` до `member add`, перевыпуск SAN до `EnsureNodeAsync`, `member add` с `name`, `driver.RemoveNodeAsync(fullName, ...)`; кандидат перебора/замены — минимальный `CreatedRevision`; чистка `state`/`placed_on` без удаления `/etcd/nodes/used/` |
| `arch/etcdnode/processes/b-node-supervisor.md` | B1/B2/B3: проба `http://<name>:2379`; полная замена с новым `<n>`/`<name>`; orphan-cleanup по полному имени (формат + `<i>` → `<n>`) **только по свежему member list**, `/etcd/nodes/used/` не защищает сироты |
| `arch/etcdnode/processes/enums.md` | §1, §3, §4, §5: таблицы состояний сохранены полностью; `REMOVING` — tombstone по `<n>`, managed — строгий peer-URL `<i>-<n>` + `used`, роль managed — `<name>`, фазы без `newK > oldK`/`k` |
| `arch/etcdnode/processes/d-seed-lifecycle.md` | §1–§3: условие вывода по строгому `<i>-<n>` + `/etcd/nodes/used/`, состояния из `/etcd/nodes/<n>/state`, выбор move-leader по минимальному `CreatedRevision`, запись `ADMINPANEL_API__ENDPOINTS__0..N` (managed по `CreatedRevision` + seed, txn NotExists) до `TRANSFERRING_LEADER`/`REMOVING_SELF`; уточнено, что кроме этой декларации seed ключей не пишет |
| `arch/etcdnode/processes/h-node-stop.md` | §3, §5: managed `<name>`, полная замена с новым `<n>`/`<name>` |
| `arch/etcdnode/processes/f-api-tls.md` | §3: статический набор `etcd-node-1..7` удалён, SAN-перечень не повторяется (ссылка на `../00-etcd-contract.md` §1); перевыпуск с покрытием ожидаемого `<name>` до создания контейнера; §6 — новый `<n>`/`<name>` |
| `arch/etcdnode/processes/e-services.md` | §3–§5: входные точки `adminpanel` из декларации seed `ADMINPANEL_API__ENDPOINTS__0..N` (managed + seed), без хардкода managed-имён; появление/изменение декларированного env — `DRIFTED`, изменение инжектированных значений — `injected-env` |
| `arch/startup-panel/01-module.md`, `03-startup-process.md` | Шаги 8/9/13 и cleanup: проверка по префиксу `etcd-node-` и числу N, тома по префиксу с `-data`/`-snapshots`, без точных `etcd-node-<k>`; ссылка на `../etcdnode/04-placement.md` §2.1 |
| `arch/startup-panel/04-tls-zip.md` | Уточнено, что bootstrap-пакет несёт только ядро SAN (`../etcdnode/00-etcd-contract.md` §1) без предсказуемых managed-имён; динамические SAN добавляет лидер (ссылка уровень 3 → уровень 3) |
| `arch/roadmap/infrastructure.md` | Убран след канона этапа 13 (`новый member/\`k\`/контейнер/тома`) → «новый member/контейнер/тома со случайным именем» |

## 3. Зелёные гейты и команды

Все команды — в фоне (`run_in_background: true`), полный вывод в файлы `/tmp/datacluster-stage14-checks/task2-*.log`, job id зафиксированы.

| Лог / job | Команда (сокращённо, выполнялась в worktree) | EXIT / результат |
|---|---|---|
| `task2-red.log` / `bash-1251c622e946425a` | красная фаза: 6 grep-команд до правок | 0 (старые формулы зафиксированы) |
| `task2-green.log` / `bash-c38ca497bb474a3f` | G1–G10: grep-гейты §5 задача 2 и §6.1, `git diff --check`, `git diff --name-status`, скан `\bk\b`, список ссылок | G1=1, G2=1, G4=1, G7=0, G8=0; G3/G5/G6/G9/G10 — informational |
| `task2-green-extra.log` / `bash-32f3d58036f14ade` | G5a/G6a (arch-only), `git status`, `git diff --stat` | G5a=1, G6a=1, G12=0, G13=0 (20 файлов, +383/−211) |
| `task2-hierarchy.log` / `bash-0f2dfe26459d4a18` | проверка иерархии ссылок `arch/` (уровни 1→2→3→4, перешагивание запрещено) + отсутствие ссылок на `../etcdnode/processes/` из `startup-panel`/`roadmap` | `BAD_LINKS=0`, EXIT=0; foreign process links EXIT=1 |
| `task2-final.log` / `bash-f2a9f31735a34fc1` | финальный прогон FINAL1–FINAL8 после двух точечных уточнений | FINAL1=1, FINAL2=1, FINAL3=1, FINAL4=1, FINAL5=1, FINAL6=0, FINAL7=0, FINAL8=0 |

Итог: все grep-гейты на `arch/` зелёные (пусто, EXIT 1), `git diff --check` чист (EXIT 0), `git diff --name-status` — ровно 20 файлов `arch/**`, в `git status` добавлен только untracked `task-2-report.md` (остальные untracked — пресуществовавшие).

## 4. Правка по решению №5 (used + активные docker-объекты)

**База:** HEAD `1a437ec` (спека обновлена в `1a437ec`, канон — `e8e5fde`), план §5 задача 2 переоткрыта.
**Логи:** `/tmp/datacluster-stage14-checks/task2-fix-*.log`.

### 4.1. Красная фаза (до правок)

Лог `/tmp/datacluster-stage14-checks/task2-fix-red.log` (job `bash-bd5d3dbbfbdf4acf`):

| Команда | EXIT | Факт |
|---|---|---|
| `grep -rnE 'append-only\|никогда не удаляется\|история ВСЕХ' arch/etcdnode/` | 0 | 4 строки: `00-etcd-contract.md:24`, `04-placement.md:49,55`, `processes/b-node-supervisor.md:56` |
| §6.1 gate 4 (`append-only\|никогда не удаляется\|история выданных имён\|все когда-либо выданные\|CleanupOrphanKeysAsync.*не трогает.*used` по `arch/`, `src/`, `spec.md`) | 0 | 5 строк в `arch/etcdnode/` + 5 строк в `src/` (задача 4) |
| Дополнительный скан `история\|когда-либо\|пустая строка\|не очищается\|не трогает\|CleanupOrphanKeys\|occupiedNames` по `arch/` | 0 | дополнительно `06-node-supervision.md:70–72`, `05-membership.md:38–39,100,161`, `00-etcd-contract.md:75–81`, `processes/a-membership.md:81–82,92,123–125`, `processes/enums.md:17` |

### 4.2. Правки по файлам (8 файлов `arch/etcdnode/**`)

| Файл | Что исправлено |
|---|---|
| `arch/etcdnode/00-etcd-contract.md` (§1, §2) | `/etcd/nodes/used/<name>` — значение `<n>`, **текущий реестр** выданных имён; удаляется вместе с `/etcd/nodes/<n>/{state,placed_on}` при `CleanupOrphanKeysAsync` (тик `managed.Count == config.Nodes`) и при переборе (`keepTombstone:false`); tombstone `REMOVING` (`keepTombstone:true`) сохраняет все три ключа до успешного нового члена; `Kv.ModRevision` = `CreatedRevision` для текущих узлов; §2 — инвариант реестра и защиты ключей только по активным/запущенным docker-объектам (Plain: running-контейнеры; Swarm: running-таски; stopped/exited и одни тома не защищают ключи) |
| `arch/etcdnode/04-placement.md` (§2.1) | В таблице `<n>`: CSPRNG, до 16 попыток, проверка отсутствия имени среди текущих ключей etcd (`used`, `state`/`placed_on`), member list и docker-объектов; текст §2.1 — текущий реестр `used` со значением `<n>`, удаление всех трёх ключей после успешного нового члена, tombstone до этой очистки, `CleanupOrphanKeysAsync` защищает ключи только по активным/запущенным docker-объектам |
| `arch/etcdnode/05-membership.md` (§2, §3, §5) | Генерация `<name>`: до 16 попыток, проверка текущих ключей etcd/member list/docker-объектов; запись `used` со значением `<n>`; отказы и tombstone сохраняют все три ключа; §3 (`keepTombstone:false`) — удаление `used` сразу; §5 `CleanupOrphanKeysAsync` удаляет `state`/`placed_on` + `used` при отсутствии члена и активных/запущенных docker-объектов; остановленные/неактивные managed-объекты и сервисы без running-таска удаляются через `driver.RemoveNodeAsync(fullName, removeVolume: true, ct)` с атрибутированными томами `etcdnode=member` |
| `arch/etcdnode/06-node-supervision.md` (§3) | Убраны «append-only» и «все когда-либо выданные»: реестр `used` не защищает сироты; остановленные/неактивные контейнеры и сервисы без running-таска удаляются с атрибутированными томами (`etcdnode=member`), чужие/неатрибутированные не трогаются; защита ключей в `CleanupOrphanKeysAsync` — только активные/запущенные объекты |
| `arch/etcdnode/processes/a-membership.md` (A4–A6) | A4: `keepTombstone:false` удаляет `state`/`placed_on` и `used` сразу; A5: `occupiedNames` из текущих ключей etcd/member list/docker-объектов, до 16 попыток, `used=<n>`; A6: `CleanupOrphanKeysAsync` в тике `managed.Count == config.Nodes` удаляет все три ключа для `<n>` без члена и без активных/запущенных docker-объектов, tombstone сохраняется до успешного нового члена; остановленные/неактивные объекты удаляются с атрибутированными томами в B3/замене |
| `arch/etcdnode/processes/b-node-supervisor.md` (B3) | Убран «append-only»; остановленные/неактивные managed-контейнеры и сервисы без running-таска удаляются через `driver.RemoveNodeAsync(fullName, removeVolume: true, ct)` вместе с атрибутированными томами `etcdnode=member`, чужие/неатрибутированные не трогаются; ключи защищают только активные/запущенные объекты (согласование с A6) |
| `arch/etcdnode/processes/enums.md` (§1, строка `REMOVING`) | Tombstone `<n>` сохраняет все три ключа (`state`, `placed_on`, `used`) до успешного нового члена; удаление при переборе (`keepTombstone:false`) сразу либо в A6 после успешного нового члена при отсутствии члена и активных/запущенных docker-объектов |
| `arch/etcdnode/processes/d-seed-lifecycle.md` (§1) | Уточнение «текущий реестр `/etcd/nodes/used/`» в условии вывода seed |

### 4.3. Зелёные гейты

Лог `/tmp/datacluster-stage14-checks/task2-fix-green.log` (job `bash-ef779f45591e41c2`):

| Проверка | EXIT | Результат |
|---|---|---|
| `grep -rnE 'append-only\|никогда не удаляется\|история ВСЕХ' arch/etcdnode/` (проверка задачи 2) | 1 | пусто |
| §6.1 gate 4 по `arch/` | 1 | пусто |
| §5 задача 2 grep 1 / grep 2 по `arch/` | 1 / 1 | пусто |
| §5 задача 2 grep 3 (`installationId\|/etcd/nodes/<n>/\|/etcd/nodes/used/`) | 0 | только определения в `00-etcd-contract.md` §1/§5, `04-placement.md` §2.1 и ссылки/использование в каноне |
| §6.1 gate 1 / gate 2 / gate 3 по `arch/` | 1 / 1 / 1 | пусто |
| `git diff --check` | 0 | пусто |
| Проверка иерархии ссылок `arch/` (G13) + ограничение `04-tls-zip.md` без `processes/*` (G14) | 0 / 1 | `BAD_LINKS=0`; `processes/` в `04-tls-zip.md` нет |
| Скоуп правок | — | 8 файлов `arch/etcdnode/**` + `task-2-report.md`; остальные `M` в `git diff --name-status` — пресуществовавшие правки тестов других задач, не трогались |

## 5. Отклонения / непроверенное

- **Отклонение от числа файлов в заголовке плана (первый проход):** план §5 задача 2 говорит «21 документ», но в его таблице перечислено 19 путей; красная фаза выявила 20-й файл с косвенным следом `k` — `arch/roadmap/infrastructure.md:37` (плюс `arch/etcdnode/07-api.md:191`, `arch/etcdnode/01-agent.md:94` и др. внутри уже перечисленных файлов). Обработаны все 20 файлов; `arch/startup-panel/04-tls-zip.md` и `arch/etcdnode/processes/e-services.md` правились по SAN/декларации endpoint-ов.
- **Гейты §6.1 gate 2 и gate 3 в полном объёме (`arch/ src/ deploy/ docker/`) НЕ зелёные:** 16 и 28 совпадений соответственно остаются в `src/` и `deploy/` (production-код, тесты и `deploy/tls/gen.sh`) — это скооп задач 4, 5, 6 и финального гейта 7, в задачу 2 не входит. По `arch/` обе команды пусты (EXIT 1).
- **§6.1 gate 4 в полном объёме (`arch/ src/ spec.md`) НЕ зелёный:** 7 совпадений `append-only` остаются в `src/` (`MembershipProcess.cs:122,169`, `EtcdNodesParser.cs:5,14`, `EtcdContourMembers.cs:15`, `EtcdContourMembersTests.cs:9`, `MembershipProcessLeaderEndpointTests.cs:563`) — скооп задач 4 и 5; по `arch/` и `spec.md` пусто (EXIT 1).
- **Не проверено:** сборка/тесты/P/Invoke-гейт/`Skip`-гейт — не запускались (не требуются для arch-only задачи и вне скоупа).
- **Коммиты не делались** — передаётся лиду после ревью.
