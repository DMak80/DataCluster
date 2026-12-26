# Журнал реализации этапа 1: Канон EtcdNode — контракт воркеров, API и сертификаты

Рабочий контур: `.worktrees/feat-s3worker-stage-1` (ветка `feat-s3worker-stage-1`).
Источник порядка и состава правок: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-1/plan.md`.
Объём: только `arch/etcdnode/**` (5 новых + 12 изменённых); код, тесты, спеку, план, `review.md`, `AGENTS.md`, `memory.md` не трогать; коммиты не выполнять.

## Чек-лист задач 1–7

- [x] Task 1: Фундамент — ключи воркеров и полные таблицы перечислений
- [x] Task 2: Ветка «тип + количество», интерфейс имплементеров и выравнивание
- [x] Task 3: Общая координация воркеров и статусы по давности отметки
- [x] Task 4: Процесс выпуска и выдачи серверного серта воркера
- [x] Task 5: API-операции воркеров, метрики, секции и redaction
- [x] Task 6: Сужение `e-services`, клиентские серты и bootstrap спец-пары
- [x] Task 7: Итоговое согласование модели агента, размещения и etcd-auth

## Лог проверок

### Проверки после Task 1

Статус: выполнено. Изменены `arch/etcdnode/README.md`, `arch/etcdnode/00-etcd-contract.md`, `arch/etcdnode/processes/enums.md` (Шаги 1–3: ключи и инварианты, таблицы §9–§13, строки функций и три канала в README).

Проверка 1 задачи — требует «все 10 строк найдены»:
- Команда: `grep -nE '/workers/counts/<type>|/workers/coordination/<type>/heartbeats/<instance>|/workers/api_tls/servers/<type>|/settings/s3worker/etcd-backup/accesskey|/settings/etcdnode/workers/activeSec|## 9\.|## 10\.|## 11\.|## 12\.|## 13\.' arch/etcdnode/00-etcd-contract.md arch/etcdnode/processes/enums.md > /tmp/dc-t1.log 2>&1; echo EXIT=$? >> /tmp/dc-t1.log`
- Лог: `/tmp/dc-t1.log`, 19 строк совпадений + `EXIT=0` (все 10 искомых токенов найдены, часть повторяется в нескольких местах).
- Ожидаемый/фактический вывод: `EXIT=0`, все 10 токенов найдены / `EXIT=0`, все 10 токенов найдены.

Проверка 2 задачи (проверка 4 плана, без `--strict`):
- Команда: `python3 /tmp/dc-stage1-links.py > /tmp/dc-t1-links.log 2>&1; echo EXIT=$? >> /tmp/dc-t1-links.log`
- Лог: `/tmp/dc-t1-links.log` → `DEFERRED=23`, `BAD_LINKS=0`, `EXIT=0`.
- Ожидаемый/фактический вывод: `EXIT=0`, `BAD_LINKS=0`, `DEFERRED` только на пять ещё не созданных файлов Tasks 2–4 / фактически `EXIT=0`, `BAD_LINKS=0`, `DEFERRED=23` (ссылки только на `11-workers.md`, `12-worker-coordination.md`, `processes/i,j,k-worker-*.md`).

### Проверки после Task 2

Статус: выполнено. Созданы `arch/etcdnode/11-workers.md` (Шаг 1: §1–§5, интерфейс из 5 элементов, атрибуция, имплементеры `etcdnode`/`s3worker`) и `arch/etcdnode/processes/i-worker-reconcile.md` (Шаг 2: §1–§5, полная таблица переходов).

Проверка 1 задачи:
- Команда: `grep -nE 'StartOneAsync|StopOneAsync|CompareDesiredWithFactAsync|GetAddressAndStatusAsync|datacluster\.worker\.type|S3W_ETCD_BACKUP_|DESIRED_UNKNOWN|IN_SYNC|START_ONE|STOP_ONE|FAILED' arch/etcdnode/11-workers.md arch/etcdnode/processes/i-worker-reconcile.md > /tmp/dc-t2.log 2>&1; echo EXIT=$? >> /tmp/dc-t2.log`
- Лог: `/tmp/dc-t2.log`, 14 строк совпадений + `EXIT=0` — все 11 имён найдены.
- Ожидаемый/фактический вывод: `EXIT=0`, все 11 имён найдены / `EXIT=0`, все 11 имён найдены.

Проверка 2 задачи:
- Команда: `grep -c '| \`[A-Z_]*\` |' arch/etcdnode/processes/i-worker-reconcile.md >> /tmp/dc-t2.log`
- Лог: `/tmp/dc-t2.log`, последняя строка `5`.
- Ожидаемый/фактический вывод: `≥ 5` / `5`.

Проверка 4 плана (без `--strict`):
- Команда: `python3 /tmp/dc-stage1-links.py > /tmp/dc-t2-links.log 2>&1; echo EXIT=$? >> /tmp/dc-t2-links.log`
- Лог: `/tmp/dc-t2-links.log` → `DEFERRED=17`, `BAD_LINKS=0`, `EXIT=0`.
- Ожидаемый/фактический вывод: `EXIT=0`, `BAD_LINKS=0`, `DEFERRED` только на ещё не созданные файлы Tasks 3–4 / `EXIT=0`, `BAD_LINKS=0`, `DEFERRED=17`.

### Проверки после Task 3

Статус: выполнено. Созданы `arch/etcdnode/12-worker-coordination.md` (§1–§4: пространство, ссылка на единственную таблицу статусов, наблюдение лидерства, ключи `/s3worker/**`) и `arch/etcdnode/processes/j-worker-coordination.md` (§1–§4: исполнитель, полная таблица переходов, ответ панели, чистка и независимость).

Проверка 1 задачи:
- Команда: `grep -nE 'ACTIVE|STALE|UNREACHABLE|leader_claim|HEARTBEAT_ACCEPTED|HEARTBEAT_REJECTED|LEADER_OBSERVED|NO_LEADER|STATUS_DERIVED|/s3worker/locks/portalloc' arch/etcdnode/12-worker-coordination.md arch/etcdnode/processes/j-worker-coordination.md > /tmp/dc-t3.log 2>&1; echo EXIT=$? >> /tmp/dc-t3.log`
- Лог: `/tmp/dc-t3.log`, 13 строк совпадений + `EXIT=0`, все 10 токенов найдены.
- Ожидаемый/фактический вывод: `EXIT=0`, все 10 токенов найдены / `EXIT=0`, все 10 токенов найдены.

Проверка 2 задачи:
- Команда: `grep -n 'processes/enums.md' arch/etcdnode/12-worker-coordination.md arch/etcdnode/processes/j-worker-coordination.md >> /tmp/dc-t3.log; echo DUP_ACTIVE=$(grep -c '| \`ACTIVE\` |' arch/etcdnode/12-worker-coordination.md) >> /tmp/dc-t3.log`
- Лог: `/tmp/dc-t3.log`, 6 строк ссылок на единственную таблицу статусов (по 3 в каждом файле), `DUP_ACTIVE=0`.
- Ожидаемый/фактический вывод: обе ссылки на единственную таблицу, `DUP_ACTIVE=0` / ссылки есть в обоих файлах, `DUP_ACTIVE=0`.

Проверка 4 плана (без `--strict`):
- Команда: `python3 /tmp/dc-stage1-links.py > /tmp/dc-t3-links.log 2>&1; echo EXIT=$? >> /tmp/dc-t3-links.log`
- Лог: `/tmp/dc-t3-links.log` → `DEFERRED=7`, `BAD_LINKS=0`, `EXIT=0` (все 7 отложенных ссылок — на `processes/k-worker-server-cert.md`).
- Ожидаемый/фактический вывод: `EXIT=0`, `BAD_LINKS=0` / `EXIT=0`, `BAD_LINKS=0`.

### Проверки после Task 4

Статус: выполнено. Создан `arch/etcdnode/processes/k-worker-server-cert.md` (§1–§4: исполнитель и запреты, полная таблица переходов, идемпотентность/redaction, доверие на API воркера).

Проверка 1 задачи:
- Команда: `grep -nE 'NOT_GENERATED|CA_MISSING|GENERATION_FAILED|VALID|INVALID|ISSUED' arch/etcdnode/processes/k-worker-server-cert.md > /tmp/dc-t4.log 2>&1; echo EXIT=$? >> /tmp/dc-t4.log`
- Лог: `/tmp/dc-t4.log`, 6 строк (все 6 состояний) + `EXIT=0`.
- Ожидаемый/фактический вывод: `EXIT=0`, все 6 состояний найдены / `EXIT=0`, все 6 состояний найдены.

Проверка 2 задачи:
- Команда: `grep -c '| \`' arch/etcdnode/processes/k-worker-server-cert.md >> /tmp/dc-t4.log`
- Лог: `/tmp/dc-t4.log`, последняя строка `6`.
- Ожидаемый/фактический вывод: `≥ 6` / `6`.

Проверка 4 плана (без `--strict`):
- Команда: `python3 /tmp/dc-stage1-links.py > /tmp/dc-t4-links.log 2>&1; echo EXIT=$? >> /tmp/dc-t4-links.log`
- Лог: `/tmp/dc-t4-links.log` → `DEFERRED=0`, `BAD_LINKS=0`, `EXIT=0`.
- Ожидаемый/фактический вывод: `EXIT=0`, `BAD_LINKS=0` / `EXIT=0`, `BAD_LINKS=0`.

### Проверки после Task 5

Статус: выполнено. Изменены `arch/etcdnode/07-api.md` (Шаги 1–2: 8 операций, тела/коды, §4 потребители), `arch/etcdnode/08-operability.md` (Шаг 3: `ReconcileLoop`, идемпотентность, 8 меток, live-пороги), `arch/etcdnode/09-api-sections.md` (Шаг 4: активная секция `s3worker`, клиентский серт, redaction, §7).

Проверка задачи (три команды из плана, объединены в один фоновый запуск):
- Команда: `for s in 'PUT /api/admin-panel/workers/{type}/count' ... 'POST /api/s3worker/server-cert'; do grep -Fq -e "$s" arch/etcdnode/07-api.md || echo "MISSING:$s"; done > /tmp/dc-t5.log 2>&1; for s in admin-put-worker-count ... s3worker-server-cert; do grep -Fq -e "$s" arch/etcdnode/08-operability.md || echo "MISSING:$s"; done >> /tmp/dc-t5.log 2>&1; for s in '/workers/api_tls/servers/<type>' '/settings/s3worker/etcd-backup/**' '/workers/api_tls/clients/s3worker'; do grep -Fq -e "$s" arch/etcdnode/09-api-sections.md || echo "MISSING:$s"; done >> /tmp/dc-t5.log 2>&1; grep -Fc 'зарезервирован без операций' arch/etcdnode/09-api-sections.md >> /tmp/dc-t5.log 2>&1; echo EXIT=$? >> /tmp/dc-t5.log`
- Лог: `/tmp/dc-t5.log` → `0` (совпадений «зарезервирован без операций» нет), `EXIT=1` (код `grep -Fc` при нуле совпадений; ни одной строки `MISSING:`).
- Ожидаемый/фактический вывод: три позиции найдены, последняя строка `0`, без `MISSING:` / `0`, без `MISSING:`, `EXIT=1` от `grep -Fc` при 0 совпадений.

Проверка 4 плана (без `--strict`):
- Команда: `python3 /tmp/dc-stage1-links.py > /tmp/dc-t5-links.log 2>&1; echo EXIT=$? >> /tmp/dc-t5-links.log`
- Лог: `/tmp/dc-t5-links.log` → `DEFERRED=0`, `BAD_LINKS=0`, `EXIT=0`.
- Ожидаемый/фактический вывод: `EXIT=0`, `BAD_LINKS=0` / `EXIT=0`, `BAD_LINKS=0`.

### Проверки после Task 6

Статус: выполнено. Изменены `arch/etcdnode/processes/f-api-tls.md` (Шаг 1: §1, §4, §5, §6, заголовок), `arch/etcdnode/processes/e-services.md` (Шаг 2: §1, §8, заголовок), `arch/etcdnode/processes/d-seed-lifecycle.md` (Шаг 3: подраздел «Bootstrap-записи» в §0).

Проверка 1 задачи:
- Команда: `grep -nE 'clients/s3worker|k-worker-server-cert|не переведённые на воркеров|i-worker-reconcile|etcd-backup/accesskey|etcd-backup/secretkey|НЕ пишет .*/workers/counts' arch/etcdnode/processes/f-api-tls.md arch/etcdnode/processes/e-services.md arch/etcdnode/processes/d-seed-lifecycle.md > /tmp/dc-t6.log 2>&1; echo EXIT=$? >> /tmp/dc-t6.log`
- Лог: `/tmp/dc-t6.log`, 12 строк совпадений + `EXIT=0`, все 7 токенов найдены.
- Ожидаемый/фактический вывод: `EXIT=0`, все 7 токенов найдены / `EXIT=0`, все 7 токенов найдены.

Проверка 2 задачи:
- Команда: `awk '/^## 4\./,/^## 5\./' arch/etcdnode/processes/f-api-tls.md | grep -nE '/workers/api_tls/clients/s3worker|безусловно|вне декларации' >> /tmp/dc-t6.log 2>&1; echo EXIT=$? >> /tmp/dc-t6.log`
- Лог: `/tmp/dc-t6.log`, 5 строк (15–22 в выборке) + `EXIT=0`: есть `/workers/api_tls/clients/s3worker`, «безусловно», «вне декларации».
- Ожидаемый/фактический вывод: `EXIT=0`, не менее 3 строк / `EXIT=0`, 5 строк.

Проверка 3 задачи:
- Команда: `grep -n 's3worker' arch/etcdnode/processes/e-services.md >> /tmp/dc-t6.log 2>&1; grep -Fc '/settings/services/s3worker' arch/etcdnode/processes/d-seed-lifecycle.md >> /tmp/dc-t6.log 2>&1`
- Лог: `/tmp/dc-t6.log`: строки `17` и `20` в `e-services.md` — только об исключении типа из области процесса; последняя строка `1`.
- Ожидаемый/фактический вывод: только строки об исключении, `1` / строки 17 и 20 (исключение), `1`.

Проверка 4 плана (без `--strict`):
- Команда: `python3 /tmp/dc-stage1-links.py > /tmp/dc-t6-links.log 2>&1; echo EXIT=$? >> /tmp/dc-t6-links.log`
- Лог: `/tmp/dc-t6-links.log` → `DEFERRED=0`, `BAD_LINKS=0`, `EXIT=0`.
- Ожидаемый/фактический вывод: `EXIT=0`, `BAD_LINKS=0` / `EXIT=0`, `BAD_LINKS=0`.

### Проверки после Task 7 (проверка задачи)

Статус: выполнено. Изменены `arch/etcdnode/01-agent.md` (Шаг 1: §3, §4, заголовок), `arch/etcdnode/04-placement.md` (Шаг 2: §2.1, строка `etcd-node`), `arch/etcdnode/10-etcd-auth.md` (Шаг 3: §2); Шаг 4 — сквозная сверка, все проверки 1–10 ниже.

- Команда: `grep -nE 'i-worker-reconcile|j-worker-coordination|/workers/counts|/workers/coordination|/settings/etcdnode/workers' arch/etcdnode/01-agent.md > /tmp/dc-t7.log 2>&1; echo EXIT=$? >> /tmp/dc-t7.log; grep -n '/workers/counts/etcdnode' arch/etcdnode/04-placement.md >> /tmp/dc-t7.log; grep -n '/api/s3worker/\*' arch/etcdnode/10-etcd-auth.md >> /tmp/dc-t7.log`
- Лог: `/tmp/dc-t7.log`, 7 строк по `01-agent.md` + `EXIT=0`, строка 39 в `04-placement.md`, строка 43 в `10-etcd-auth.md`.
- Ожидаемый/фактический вывод: `EXIT=0`, все три позиции найдены / `EXIT=0`, все три позиции найдены.

### Итоговые проверки (после Task 7, проверки 1–10)

Все команды запущены в фоне из корня worktree, полный вывод собран в `/tmp/dc-stage1-gate.log` (61 строка); каждый пункт также записан в свой лог `/tmp/dc-gateN*.log`.

| Проверка | Команда / лог | EXIT | Ожидаемый / фактический вывод |
|---|---|---|---|
| 1. Состав изменённых файлов | `git status --porcelain > /tmp/dc-gate1-raw.log; echo GIT_EXIT=$? > /tmp/dc-gate1.log; grep -vE ... >> /tmp/dc-gate1.log; echo EXIT=$? >> /tmp/dc-gate1.log; grep -nE '^.. (src/\|tests/\|spec\.md\|AGENTS\.md\|memory\.md)' /tmp/dc-gate1.log > /tmp/dc-gate1-forbidden.log 2>&1; echo FORBIDDEN_EXIT=$? >> /tmp/dc-gate1-forbidden.log` | `GIT_EXIT=0`, `EXIT=0`, `FORBIDDEN_EXIT=1` | Ожидаемо: ровно 17 строк из «Карты файлов» (5 `??` + 12 ` M` в `arch/etcdnode/**`), запрещённых файлов нет. Фактически: 17 строк из «Карты файлов» + 1 строка `?? docs/superpowers/2026-12-20-datacluster-s3worker/stage-1/` (обязательный по заданию лида `impl-log.md`, вне `arch/etcdnode/**`); запрещённых файлов нет. Примечание: команда `awk` из плана на macOS awk падает с `nonterminated character class`, поэтому фильтр служебных `review*.md` выполнен эквивалентным `grep -vE` без потери вывода. |
| 2. Объём плана | `wc -l .../stage-1/plan.md > /tmp/dc-gate2.log 2>&1; echo EXIT=$? >> /tmp/dc-gate2.log` | `EXIT=0` | Ожидаемо: ≤ 1000 / фактически `535`. |
| 3. Отсутствие неопределённостей | `grep -nEi '[T]BD\|[T]ODO\|разо[б]раться по месту\|пр[и]мерно\|пр[и] необходимости' arch/etcdnode/*.md arch/etcdnode/processes/*.md .../plan.md > /tmp/dc-gate3.log 2>&1; echo EXIT=$? >> /tmp/dc-gate3.log` | `EXIT=1` | Ожидаемо: только `EXIT=1` / фактически только `EXIT=1`. |
| 4. Иерархия ссылок (без `--strict`) | `python3 /tmp/dc-stage1-links.py > /tmp/dc-gate4.log 2>&1` | `EXIT=0` | Ожидаемо: `BAD_LINKS=0` / фактически `DEFERRED=0`, `BAD_LINKS=0`. |
| 4. Иерархия ссылок (`--strict`, после Task 7) | `python3 /tmp/dc-stage1-links.py --strict > /tmp/dc-gate4-strict.log 2>&1` | `EXIT=0` | Ожидаемо: `DEFERRED=0`, `BAD_LINKS=0` / фактически `DEFERRED=0`, `BAD_LINKS=0`. |
| 5. 8 операций API и 8 меток | 8 `grep -Fq` по `07-api.md` + 8 по `08-operability.md` → `/tmp/dc-gate5.log` | `EXIT=0` | Ожидаемо: только `EXIT=0` (нет `MISSING:`) / фактически только `EXIT=0`. |
| 6. Единственная таблица статусов | `awk '/^## 10\./,/^## 11\./' ... \| grep -nE ... > /tmp/dc-gate6.log; for f ...; done >> ...; echo EXIT=$? >> ...` | `EXIT=0` | Ожидаемо: 3 строки `ACTIVE`/`STALE`/`UNREACHABLE` из `enums.md` §10, ни одной `DUP:` / фактически 3 строки, ни одной `DUP:`. |
| 7. Отказ от `/settings/services/**` для воркеров | `grep -nE '/settings/services/(etcdnode\|s3worker)' arch/etcdnode/*.md arch/etcdnode/processes/*.md > /tmp/dc-gate7.log 2>&1; echo EXIT=$? >> /tmp/dc-gate7.log` | `EXIT=0` | Ожидаемо: ровно 2 строки (`09-api-sections.md:48` и `processes/d-seed-lifecycle.md`) / фактически 2 строки: `09-api-sections.md:48` и `processes/d-seed-lifecycle.md:41`. |
| 8. Отдельные файлы процессов и таблицы енумов | `ls .../i,j,k > /tmp/dc-gate8.log; grep -cE '^## (9\|10\|11\|12\|13)\.' ... >> ...; echo EXIT=$? >> ...` | `EXIT=0` | Ожидаемо: 3 имени файлов и строка `5` / фактически 3 имени и `5`. |
| 9. Redaction и главный CA | 3 `grep -Fq` по `09-api-sections.md`, `grep -Fc 'зарезервирован без операций'`, `grep -Fc '/api/s3worker/*'` по `10-etcd-auth.md` → `/tmp/dc-gate9.log` | `EXIT=0` | Ожидаемо: без `MISSING:`, `0`, `≥ 1` / фактически `0`, `1`, без `MISSING:`. |
| 10. Полнота состояний в файлах процессов | 5 + 5 + 6 `grep -Fq` по `i`/`j`/`k` → `/tmp/dc-gate10.log` | `EXIT=0` | Ожидаемо: только `EXIT=0` / фактически только `EXIT=0`. |

## Непроверенное

- Реализация этапов 2–6 и будущая работа кода/тестов: на этапе 1 код не правился, сборки и тесты по условию этапа не запускались — **не проверено**.
- Проверка 1 плана даёт 17 канонических строк `arch/etcdnode/**` плюс одну строку `?? docs/superpowers/.../stage-1/` из-за обязательного журнала `impl-log.md` (отклонение от ожидания «ровно 17 строк» вызвано дополнительным артефактом, затребованным лидом).
- Коммиты не выполнялись (по условию этапа коммит выполняет лид после приёмки ревью).

## Правки по первому ревью канона (`stage-1/review.md`, N1–N8)

Статус: все 8 пунктов закрыты точечно, файлы не переписывались; `review.md`, `plan.md`, спеку, код и тесты не трогали.

| Пункт | Файл:строка (после правки) | Что исправлено |
|---|---|---|
| N1 (Средняя) | `processes/i-worker-reconcile.md:30` | В условии `DESIRED_UNKNOWN` разведены источники: для `etcdnode` — `/etcd/config`, для остальных типов — `/workers/counts/<type>`; формулировка `processes/enums.md:144` оставлена общей |
| N2 (Средняя) | `07-api.md:194-196` | Для `POST /api/admin-panel/workers/{type}/server-cert` добавлено: генерация только лидером под `/etcd/leader`, на агенте без клейма — 503 с повтором клиента (согласовано с `processes/k-worker-server-cert.md:12`) |
| N3 (Средняя) | `00-etcd-contract.md:34, 36, 129-131` | Исключение «кроме безусловных `clients/etcdnode` и `clients/s3worker`, выпускаемых вне деклараций `/settings/services/**`» со ссылкой на `processes/f-api-tls.md` §4; добавлена отдельная строка `/workers/api_tls/clients/s3worker` в таблицу §1 |
| N4 (Низкая) | `processes/d-seed-lifecycle.md:13-15`, `01-agent.md:266-272` | Оговорка «после завершения bootstrap-записей (§0 / `[G](g-etcd-auth.md)` §4)» с явным перечислением bootstrap-ключей среди исключений |
| N5 (Низкая) | `processes/j-worker-coordination.md:51`, `12-worker-coordination.md:23` | Ссылка на удаление координационной отметки: `11-workers.md` §3 → §2 |
| N6 (Низкая) | `processes/e-services.md:195` | «всё сказанное ниже» → «всё сказанное выше (§2–§5)» |
| N7 (Низкая) | `processes/enums.md:127-128` | Убраны «(дефолт 30)» и «(дефолт 90)», оставлена ссылка на `00-etcd-contract.md` §5 |
| N8 (NIT) | `processes/j-worker-coordination.md:8, 29, 37, 44` | `[processes/enums.md](enums.md)` → `[enums.md](enums.md)` во всех четырёх вхождениях |

### Повторные статические проверки после правок

Все команды запущены в фоне, полный вывод (целевые проверки N1–N8 + проверки 1–10) — `/tmp/dc-stage1-recheck.log` (90 строк); каждый пункт 1–10 также обновил свой `/tmp/dc-gateN*.log`.

- Целевые проверки N1–N8: в `/tmp/dc-stage1-recheck.log` строки 1–29 подтверждены все 8 правок (в т. ч. `enums.md:144` без изменений, `07-api.md:194-196` с 503 на не-лидере, `j-worker-coordination.md` без `[processes/enums.md]`, обе ссылки на `11-workers.md` §2).
- Проверки 1–10 (после правок): 1 — `GIT_EXIT=0`, `EXIT=0`, `FORBIDDEN_EXIT=1`, 17 канонических строк + 1 строка `?? docs/.../stage-1/` (`impl-log.md`), как и до правок; 2 — `535`, `EXIT=0`; 3 — `EXIT=1` (совпадений нет); 4 — `DEFERRED=0`, `BAD_LINKS=0`, `EXIT=0` (и без `--strict`, и с `--strict`); 5 — только `EXIT=0`, без `MISSING:`; 6 — 3 строки `ACTIVE`/`STALE`/`UNREACHABLE`, без `DUP:`; 7 — 2 строки (`09-api-sections.md:48`, `processes/d-seed-lifecycle.md:41`), `EXIT=0`; 8 — 3 файла и `5`, `EXIT=0`; 9 — `0`, `1`, без `MISSING:`, `EXIT=0`; 10 — только `EXIT=0`.
- Примечание: бывшая разовая проверка Task 3 искала буквальную строку `processes/enums.md` в `processes/j-worker-coordination.md`; после закрытия N8 эта строка заменена на `[enums.md](enums.md)`, что не влияет на проверки 1–10 (`BAD_LINKS=0`).

Осталось непроверенным: повторное ревью канона (выполняет ревьюер), реализация этапов 2–6, сборки и тесты (на этапе 1 не запускаются), коммиты (не выполнялись).
