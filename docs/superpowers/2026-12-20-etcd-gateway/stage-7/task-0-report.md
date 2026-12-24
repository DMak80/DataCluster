# Этап 7 — Задача 0 (канон): отчёт исполнителя

- **Дата:** 2026-12-24
- **Ветка/worktree:** `feat-etcd-gateway`, `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- **Задание:** только «Задача 0» из `stage-7/plan.md` (канон до кода); код `src/**` не меняется, коммит не делается.
- **Логи команд:** `/tmp/datacluster-stage7-checks/task0/` (полные выводы и коды возврата).

## Чек-лист

- [x] Прочитаны правила и план/ревью (`AGENTS.base.md`, `AGENTS.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`, `stage-7/plan.md`, `stage-7/review.md`).
- [x] Каркас отчёта создан до правок.
- [x] Красная фаза: grep-проверки до правок (полные логи в `/tmp`).
- [x] `arch/etcdnode/01-agent.md` §2: убрать противоречие о читателях клиентских сертов.
- [x] `arch/etcdnode/00-etcd-contract.md` §7 (и §1): доставка `/settings/adminpanel/**` через env лидером, ссылки на имена/процесс.
- [x] `arch/etcdnode/processes/e-services.md` §3–§5: точные имена env, источник/чтение, отсутствие/битый ключ, сверка/`injected-env`, перекрытие декларации.
- [x] `arch/etcdnode/processes/f-api-tls.md` §4, §6: согласовать с e-services §5.
- [x] `arch/adminpanel/01-architecture.md` §4–§6, §8: снять «вопрос 8.1/8.2», вписать точные env и источник-лидера.
- [x] `arch/adminpanel/02-etcd-contract.md` §1–§2: снять «вопрос 8.2», вписать `ADMINPANEL_API__TLS__CLIENT_CA_PEM` и env настроек.
- [x] Зелёная фаза: все grep-проверки плана (полные логи в `/tmp`).
- [x] `git diff --check`; `git diff --stat -- arch/` — ровно 6 файлов; `git status --short` — изменены только 6 файлов `arch/**` (+ этот отчёт).
- [x] Итог и непроверенное зафиксированы.
- [x] Правки по ревью задачи 0 (N1, N2) внесены и проверены; отчёт ревью не трогался.
- [x] Правка по полному код-ревью этапа 7 (N1, `01-agent.md` §3) внесена и проверена; отчёт ревью не трогался.

## Исходное состояние

Лог: `/tmp/datacluster-stage7-checks/task0/initial-state.log` (EXIT=0).

- HEAD: `9ffaacd4772b35370b5c3e460ed446b3ad7ded93` — «Этап 6: код-ревью реализации (первое) — принимается, замечаний и открытых пунктов 0» (этап 6 принят и закоммичен; план этапа 7 указывал базу `b81e26c`, но после него добавлены коммиты ревью этапа 6).
- Ветка: `feat-etcd-gateway`.
- `git status --short` до правок: `?? docs/superpowers/2026-12-20-etcd-gateway/stage-7/task-0-report.md` (созданный каркас этого отчёта) и чужой `?? src/.idea/` (не трогается).

## Красная фаза (до правок)

Все три команды — из плана (задача 0, «TDD-фазы»), запущены до правок; полные логи в `/tmp/datacluster-stage7-checks/task0/`.

| # | Команда | Лог | Факт | EXIT |
|---|---|---|---|---|
| 1 | `grep -n 'серты сервисов агент не читает' arch/etcdnode/01-agent.md` | `red-1-agent-reader.log` | `63:  серты сервисов агент не читает. Клиентский серт обязателен для закрытых` | 0 |
| 2 | `grep -n 'ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY\|injected-env' arch/etcdnode/processes/e-services.md arch/adminpanel/01-architecture.md` | `red-2-env-injected.log` | пусто | 1 |
| 3 | `grep -n 'вопрос 8\.1\|вопрос 8\.2' arch/adminpanel/01-architecture.md arch/adminpanel/02-etcd-contract.md` | `red-3-vopros.log` | 5 совпадений: `01-architecture.md:66,79,103,104`, `02-etcd-contract.md:20` | 0 |

Красная фаза подтверждена: противоречие в `01-agent.md` есть, имён env/`injected-env` в `e-services.md` и `adminpanel/01-architecture.md` нет, пометки «вопрос 8.1/8.2» есть.

## Правки по файлам

### `arch/etcdnode/01-agent.md`

- §2 (строки 62–69): абзац о читателях клиентских сертов заменён по плану: клиентские серты сервисов читают только лидерские процессы EtcdNode — `f-api-tls` (проверка/выпуск/перевыпуск) и `e-services` (инжект в env контейнера сервиса с `api-client=true` при создании/пересоздании вместе с `client_ca_pem` ключа `/workers/api_tls/etcdnode`); не-лидеры их не читают; API-обработчик секции `admin-panel` читает ключи для redaction; фраза про обязательность клиентского серта для закрытых `/api/*` сохранена. Фраза «серты сервисов читают только лидерские процессы» — на одной строке (строка 63).
- Противоречие «серты сервисов агент не читает» снято; собственный внутренний серт `clients/etcdnode` по-прежнему читает каждый агент (строки 59–61 не менялись).

### `arch/etcdnode/00-etcd-contract.md`

- §1, строка 30 (строка `/workers/api_tls/clients/<name>`): в конец скобки добавлены имена env — `processes/e-services.md` §3; для `adminpanel` — `../adminpanel/01-architecture.md` §8; остальной текст строки не менялся.
- §7 (строки 255–265): «значения доставляются панели через env контейнера (этап 2)» заменено на доставку при создании/пересоздании контейнера сервиса `adminpanel` лидером EtcdNode (процесс e-services читает эти ключи из etcd через аутентифицированный gateway и инжектирует env; имена и правило сверки — `processes/e-services.md` §3, §5; имена env панели — канон `arch/adminpanel/01-architecture.md` §8 по конвенции `AdminPanelEnvironmentSource`; при отсутствии/битом ключе — лог без значений, контейнер создаётся без этой переменной, повтор на следующем тике).

### `arch/etcdnode/processes/e-services.md`

- §3 (строки 67–94): после абзаца о доставке серта добавлен блок «Инжектируемые лидером env (в декларацию `env/<KEY>` не входят)»:
  - для сервиса с `api-client=true` (`<name>`) — `<PREFIX>_API__TLS__CLIENT_CERT`, `<PREFIX>_API__TLS__CLIENT_KEY`, `<PREFIX>_API__TLS__CLIENT_CA_PEM` (`<PREFIX>` — имя в верхнем регистре, `-` → `_`; для `adminpanel` — канонические `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`); источник — чтение лидером через аутентифицированный gateway `/workers/api_tls/clients/<name>` (`cert_pem`, `key_pem`) и `/workers/api_tls/etcdnode` (`client_ca_pem`); тройка инжектируется целиком только при валидной PEM-паре и непустом валидном `client_ca_pem`;
  - для `adminpanel` дополнительно (независимо от `api-client`) — `ADMINPANEL_AUTH__PASSWORD_HASH` (из `/settings/adminpanel/auth/passwordHash`), `ADMINPANEL_TLS__CERT` (из `/settings/adminpanel/tls/cert`), `ADMINPANEL_TLS__KEY` (из `/settings/adminpanel/tls/key`) — каждая доступная непустая строка отдельно; имена по конвенции `AdminPanelEnvironmentSource`, решение лида 2026-12-24;
  - инжектированные значения перекрывают одноимённые `env/<KEY>` декларации; отсутствие/битый ключ/CA или отказ чтения etcd — лог без значений (имя сервиса, операция, причина), контейнер создаётся/пересоздаётся без недоступной части; docker-операция не считается неудачной, повтор чтения — на следующем тике.
- §4: в строке `ABSENT` уточнено: при `api-client=true` — сначала попытка выпуска клиентского серта (фаза `f-api-tls` до `e-services` в том же лидерском тике; выпуск — `f-api-tls.md`), затем чтение текущего ключа и `create` → `start`. В абзаце после таблицы добавлено: `e-services` повторяет чтение ключа/CA и настроек на следующем тике; когда материал появился/изменился, контейнер пересоздаётся с актуальным инжектом (§5), без серта мутации через mTLS API недоступны.
- §5: абзац про дрифт env заменён на два правила:
  - env сравнивается только с декларацией `env/<KEY>`; инжектированные лидером env (`api-client=true`, `/settings/adminpanel/**`) не считаются лишними и дрифтом по декларации не являются — контейнер с совпадающими инжектированными значениями не пересоздаётся;
  - если доступен актуальный материал, а инжектированные значения отсутствуют/устарели (в т.ч. после перевыпуска — изменение `updated_unix`), это отдельный повод `remove force` → `create` → `start` с причиной `injected-env`; при недоступном материале инжектированных требований нет и пересоздания нет — повтор на следующем тике; инжект перекрывает одноимённый `env/<KEY>` декларации (ключ декларации в сверке пропускается).
  - остальные пункты §5 (image ID, «Расхождение — remove force…», FAILED) сохранены.

### `arch/etcdnode/processes/f-api-tls.md`

- §4 (строки 75–78): к «перестройка клиентского сервиса происходит по изменению `updated_unix`» добавлено уточнение: пересоздание контейнера с новым инжектом выполняет `e-services` по несовпадению инжектированного env — §5 `[e-services.md](e-services.md)`.
- §6 (строки 100–103): после «свой серт сервис получает через env при создании контейнера» добавлено: при перевыпуске/появлении серта `e-services` пересоздаёт контейнер сервиса с актуальным env (`[e-services.md](e-services.md)` §5).

### `arch/adminpanel/01-architecture.md`

- §4 (строки 51–56): источник хэша пароля и TLS-сертов панели — env контейнера с именами `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`; доставка — `../etcdnode/00-etcd-contract.md` §7; инжектирует лидер EtcdNode — процесс e-services; имена по конвенции `AdminPanelEnvironmentSource`.
- §5 (строки 68–70): «имена — вопрос 8.1» заменено на `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`.
- §6 (строки 83–84): «(источник — вопрос 8.2)» заменено на `ADMINPANEL_API__TLS__CLIENT_CA_PEM`, инжектирует лидер EtcdNode.
- §8 (строки 108–110): строка TLS-пары клиента — инжектирует лидер EtcdNode при создании/пересоздании контейнера (e-services §3) из `/workers/api_tls/clients/adminpanel`; строка `ADMINPANEL_API__TLS__CLIENT_CA_PEM` — инжектирует лидер EtcdNode из `client_ca_pem` ключа `/workers/api_tls/etcdnode`; строка настроек — `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`, инжектирует лидер EtcdNode при создании/пересоздании контейнера из `/settings/adminpanel/**` (`../etcdnode/00-etcd-contract.md` §7), назначение login fail-closed, HTTPS (имена по конвенции `AdminPanelEnvironmentSource`, решение лида 2026-12-24). Пометки «(вопрос 8.1)»/«(вопрос 8.2)» удалены.

### `arch/adminpanel/02-etcd-contract.md`

- §1 (строки 18–21): клиентский серт — из env (`ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`; §2, строка `/workers/api_tls/clients/<name>`); доверие серверным сертам — `client_ca_pem` (`ADMINPANEL_API__TLS__CLIENT_CA_PEM`, инжектирует лидер EtcdNode). «Вопрос 8.2» удалён.
- §2 (строка 39): в назначение строки `/settings/adminpanel/**` добавлены env панели: `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`; канон-ссылка сохранена.

## Зелёная фаза (после правок)

Все команды — из плана (задача 0, «TDD-фазы»), выполнены после финальных правок; полные логи в `/tmp/datacluster-stage7-checks/task0/`.

| # | Команда | Лог | Факт | EXIT |
|---|---|---|---|---|
| 1a | `grep -n 'серты сервисов агент не читает' arch/etcdnode/01-agent.md` | `green-1a-old-phrase.log` | пусто | 1 |
| 1b | `grep -n 'серты сервисов читают только лидерские процессы' arch/etcdnode/01-agent.md` | `green-1b-new-phrase.log` | 1 совпадение: `63:  серты сервисов читают только лидерские процессы EtcdNode — \`f-api-tls\`` | 0 |
| 2 | `grep -n 'ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY\|injected-env' arch/etcdnode/processes/e-services.md arch/adminpanel/01-architecture.md` | `green-2-env-injected.log` | 8 совпадений: `e-services.md:82,83,84,130`; `01-architecture.md:52,53,70,110` | 0 |
| 3 | `grep -n 'вопрос 8\.1\|вопрос 8\.2' arch/adminpanel/01-architecture.md arch/adminpanel/02-etcd-contract.md` | `green-3-vopros.log` | пусто | 1 |
| 4 | `grep -n 'ADMINPANEL_API__TLS__CLIENT_CERT\|ADMINPANEL_API__TLS__CLIENT_KEY\|ADMINPANEL_API__TLS__CLIENT_CA_PEM' arch/adminpanel/01-architecture.md` | `green-4-client-env.log` | 3 совпадения: `01-architecture.md:84` (§6, CA), `108` (§8, CERT/KEY), `109` (§8, CA); «вопрос» отсутствует | 0 |
| 5 | `git diff --check` | `green-5-diff-check.log` | пусто | 0 |
| 6 | `git diff --stat -- arch/` | `green-6-diff-stat-arch.log` | ровно 6 файлов: `01-architecture.md`, `02-etcd-contract.md`, `00-etcd-contract.md`, `01-agent.md`, `e-services.md`, `f-api-tls.md`; `90 insertions(+), 25 deletions(-)` | 0 |
| 7 | `git status --short` | `green-7-status.log` | 6 изменённых `arch/**`; `?? .../stage-7/task-0-report.md`; чужой `?? src/.idea/` | 0 |
| 8 | `git diff --name-only` | `green-8-diff-names.log` | те же 6 путей `arch/**`, других изменённых файлов нет | 0 |
| 9 | `git diff -- arch/` | `green-9-diff-arch.patch.log` | полный diff 6 файлов (прочитан, соответствует плану) | 0 |
| 10 | `grep -n 'вопрос 8'` по всем 6 изменённым файлам | `green-10-no-vopros-all6.log` | пусто | 1 |

Примечание: `arch/adminpanel/02-etcd-contract.md` до правок не имел перевода строки в конце файла; после правки перевод строки в конце добавлен (без изменения текста последней строки). `git diff --check` — 0.

## Правки по ревью задачи 0 (N1, N2)

Ревью: `stage-7/review.md` (первое код-ревью задачи 0) — «правки нужны, блокеров нет»; открыты 2 Средние (N1, N2). Отчёт ревью не изменялся. Правки внесены после коммита лида `04fc144` («Этап 7, задача 0: уточнения канона (seed restart, инжект env серта/настроек панели, injected-env, читатели сертов)»); на момент правок HEAD = `04fc144fb2ac200be3db53166f7dc1203300dc72` (лог `review-fix-git-state.log`).

- **N1 (`arch/etcdnode/00-etcd-contract.md:251–253`)** — в колонке «Читает» таблицы §7 для всех трёх ключей `/settings/adminpanel/**` добавлен второй читатель: «лидер EtcdNode (процесс e-services — чтение для инжекта env, [processes/e-services.md](processes/e-services.md) §3)». Теперь таблица согласована с абзацем §7 (строки 256–258) и `e-services.md` §3.
- **N2 (`arch/etcdnode/processes/e-services.md:102–103`)** — в условии строки `DRIFTED` таблицы §4 добавлено второе основание: «…либо при доступном актуальном материале инжектированные значения отсутствуют/устарели в env (причина `injected-env`)»; в строке `RUNNING` условие уточнено: конфигурация совпадает с декларацией, а при доступном актуальном материале — и фактические инжектированные значения с актуальным материалом. Согласовано с §5 (строки 126–134).
- Остальные 4 файла канона не менялись; новых правок вне N1/N2 нет.

Проверки после правок (логи в `/tmp/datacluster-stage7-checks/task0/`):

| Команда | Лог | Факт | EXIT |
|---|---|---|---|
| `grep -n 'лидер EtcdNode (процесс e-services — чтение для инжекта env' arch/etcdnode/00-etcd-contract.md` | `review-fix-n1-readers.log` | 3 совпадения: строки 251, 252, 253 | 0 |
| `grep -n 'DRIFTED\|RUNNING' arch/etcdnode/processes/e-services.md` | `review-fix-n2-states.log` | строка 102 (`DRIFTED`) содержит `injected-env`; строка 103 (`RUNNING`) содержит условие про фактические инжектированные значения | 0 |
| `grep -n 'injected-env' arch/etcdnode/processes/e-services.md` | `review-fix-n2-injected.log` | 2 совпадения: строки 102 (§4 `DRIFTED`) и 130 (§5) | 0 |
| `git diff --check` | `review-fix-diff-check.log` | пусто | 0 |
| `git diff --stat -- arch/` | `review-fix-diff-stat-arch.log` | относительно HEAD `04fc144`: 2 файла (`00-etcd-contract.md`, `e-services.md`), `5 insertions(+), 5 deletions(-)` | 0 |
| `git status --short` | `review-fix-status.log` | `M` 2 файла `arch/**`; `M` `review.md` (изменён ревьюером, не трогался); `?? src/.idea/`; этот отчёт — `M` после обновления | 0 |
| `git diff --name-only` | `review-fix-diff-names.log` | 2 файла `arch/**` + `review.md` (не наш) | 0 |
| `git diff -- arch/` | `review-fix-diff-arch.patch.log` | полный diff правок N1/N2 (2 файла) | 0 |

## Правка по полному код-ревью этапа 7 (N1)

Ревью: `stage-7/review.md` (полное код-ревью этапа 7 после исправления нестабильного теста) — «правки нужны, блокеров нет», открыт 1 Средний пункт N1. Отчёт ревью не изменялся; код не менялся. На момент правки HEAD = `56e3eb94d318e159e1b08e093231ddf991fcfc0a`, в рабочем дереве уже был `M review.md` (изменён ревьюером) и чужой `?? src/.idea/` (лог `stage-review-n1-state-before.log`).

- **N1 (`arch/etcdnode/01-agent.md:158–165`)** — предложение о том, кто читает `/settings/adminpanel/**`, исправлено: декларации сервисов читает лидер (`00-etcd-contract.md` §6), значения `/settings/adminpanel/**` — лидер (процесс `e-services` через аутентифицированный gateway для инжекта env; `00-etcd-contract.md` §7, `processes/e-services.md` §3, §5); панель получает их через env контейнера. Утверждение «настройки панели — панель» удалено; формулировка согласована с `00-etcd-contract.md` §7 и `e-services.md` §3/§5, ссылки иерархичны (соседний `00-etcd-contract.md`, непосредственно дочерний `processes/e-services.md`), факты не продублированы (полное правило инжекта — в `e-services.md`).
- Остальные файлы канона и код не менялись; новых правок вне N1 нет.

Проверки после правки (логи в `/tmp/datacluster-stage7-checks/task0/`):

| Команда | Лог | Факт | EXIT |
|---|---|---|---|
| `grep -n 'настройки панели —' arch/etcdnode/01-agent.md` (до правки) | `stage-review-n1-red.log` | `160:  лидер (...), настройки панели —` (старая формулировка) | 0 |
| `grep -n 'настройки панели —' arch/etcdnode/01-agent.md` (после) | `stage-review-n1-green-old.log` | пусто | 1 |
| `grep -n 'получает их через env контейнера' arch/etcdnode/01-agent.md` | `stage-review-n1-green-new.log` | 1 совпадение: строка 165 | 0 |
| `grep -n 'processes/e-services.md' arch/etcdnode/01-agent.md` | `stage-review-n1-green-link.log` | 3 совпадения: строки 10 (шапка), 164 (новая ссылка §3, §5), 220 (существующая ссылка) | 0 |
| `git diff --check` | `stage-review-n1-diff-check.log` | пусто | 0 |
| `git diff --stat -- arch/` | `stage-review-n1-diff-stat-arch.log` | относительно HEAD `56e3eb9`: 1 файл (`arch/etcdnode/01-agent.md`), `6 insertions(+), 2 deletions(-)` | 0 |
| `git diff -- arch/` | `stage-review-n1-diff-arch.patch.log` | полный diff правки N1 (1 файл, только строки §3) | 0 |

## Границы диффа и гигиена

- Вся задача 0 меняет только 6 файлов `arch/**` из списка задачи 0 (закоммичены лидом в `04fc144`); правки по ревью N1/N2 меняют 2 из них (`00-etcd-contract.md`, `e-services.md`), новых файлов вне списка нет.
- Не менялись: `arch/etcdnode/06-node-supervision.md`, `07-api.md`, `09-api-sections.md`, `04-placement.md`, `README.md`, `arch/startup-panel/**`, `docs/superpowers/**/spec.md`, `draft.md`, планы этапов 1–6, любой код `src/**` (включая тесты и `deploy/**`).
- Создан/ведётся только отчёт `docs/superpowers/2026-12-20-etcd-gateway/stage-7/task-0-report.md`; чужой untracked `src/.idea/` не трогался.
- Коммит не делался (по заданию лида; закоммитит лид).
- Сборка/тесты не запускались: задача 0 — только канон (`arch/**`), код не меняется; план для неё предусматривает только grep/git-проверки.

## Итог

**Задача 0 выполнена; замечания ревью задачи 0 (N1, N2) и полного код-ревью этапа 7 (N1) исправлены точечно.** Все 6 файлов канона обновлены строго по «Точному составу изменений» плана: снято противоречие `01-agent.md` §2 о читателях клиентских сертов; зафиксированы точные имена env (`ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`, `<PREFIX>_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`, `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`), доставка лидером EtcdNode через e-services, поведение при отсутствии/битом ключе/ошибке чтения, правило сверки/пересоздания `injected-env` и перекрытие декларации; убраны пометки «вопрос 8.1/8.2». Красная фаза подтверждена до правок, зелёная — после; `git diff --check` чист. По ревью задачи 0: N1 — колонка «Читает» таблицы `/settings/adminpanel/**` теперь указывает и лидера EtcdNode (e-services); N2 — таблица состояний §4 относит отсутствие/устаревание инжектированного env при доступном актуальном материале к `DRIFTED` с причиной `injected-env` и уточняет условие `RUNNING`. По полному ревью этапа 7: N1 — `01-agent.md` §3 больше не утверждает, что `/settings/adminpanel/**` читает панель; указано, что значения читает лидер (процесс `e-services` через аутентифицированный gateway для инжекта env, ссылки на `00-etcd-contract.md` §7 и `processes/e-services.md` §3, §5), а панель получает их через env контейнера. Отчёт ревью не изменялся, коммит правок не делался.

## Не проверено

- Сборка и тесты не запускались (задача только каноническая, код не менялся; плановые проверки задачи 0 — grep и git-проверки).
- Фактическая реализация описанного поведения в коде (`ManagedServiceProcess`, `ServiceDecision`, `EtcdNodeDriver`, `SeedSpecBuilder`, `deploy/etcd/docker-compose.yml`) — вне задачи 0 (задачи 1–4 этапа 7), не проверялась.
- Рендеринг Markdown-документов и проверка ссылок внешним валидатором не выполнялись; проверены только grep-гейты плана, полнота diff чтением и `git diff --check`.
- Коммит не создавался — оставлено лиду.
