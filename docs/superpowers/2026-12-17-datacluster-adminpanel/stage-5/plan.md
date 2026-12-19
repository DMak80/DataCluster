# План этапа 5 — приёмка и документация

Дата: 2026-12-19.
Задача: «DataCluster: админ-панель etcd-контура и управляемые сервисы EtcdNode».
Спека: `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md` (§7.3, §7.4, §8 этап 5).
Ветка/worktree: `feat-datacluster-adminpanel` —
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel`.
Канон: `arch/startup-panel/01–05`, `arch/adminpanel/01–03`,
`arch/etcdnode/00-etcd-contract.md` §1, §5–§7, `arch/etcdnode/processes/e-services.md`,
`arch/etcdnode/processes/f-api-tls.md`, `arch/README.md`.

**Границы этапа.** Приёмочный прогон на docker-хосте (живой контур),
документация (`README.md`, `AGENTS.md`, `arch/roadmap/`) и исправление
найденного приёмкой дефекта — T19 (`Options.cs` + тесты) по разрешению лида.
Канон `arch/**` (кроме разрешённого `arch/roadmap/`), образы, compose,
Dockerfile и численные бюджеты не меняются; прочий код продукта не
затрагивается. Дефект и ход исправления фиксируются в `stage-5/report.md`.

**Итог этапа (гейт).** T19 исправлен и закоммичен; Release-сборка и все серии
зелёные; приёмочный прогон §7.3 повторно пройден на живом контуре; docker
после прогона чист (own-only); README, AGENTS и roadmap согласованы со спекой
и каноном, без дублей канона и исторических пассажей.

## 0.1. Правки по ревью

Первый отчёт `stage-5/review.md`: 16 пунктов — 2 Критично, 4 Высокая,
5 Средняя, 5 Низкая. Повторный отчёт: 7 пунктов — 0 Критично, 4 Высокая,
2 Средняя, 1 Низкая. Третий отчёт: 4 пункта — 0 Критично, 2 Высокая,
1 Средняя, 1 Низкая (N19 не был закрыт, N24–N26 новые). Пятый отчёт по T19:
4 пункта — 1 Критично, 1 Высокая, 2 Средняя. Шестой отчёт по приёмке T10:
1 пункт — 0 Критично, 0 Высокая, 1 Средняя (N31). Все 31 пункт N1–N31
закрыты в этом плане:

| N | Важность | Правка |
|---|---|---|
| N1 | Критично | T16: после зачистки T15 — импорт ZIP в новый запуск старт-панели и повторный старт нового контура на свободном `$NET` до `Completed`; T14 больше не запрещает этот старт |
| N2 | Критично | T7: fail-fast по префиксам `etcd-node-`/`etcd-seed` для контейнеров и томов, не только по 1..7 |
| N3 | Высокая | T11: `/settings/mode` (канон) = `docker`, а `effective-config.docker.mode` = `Plain` (фактическая топология) — проверяются оба ключа, чтобы не путать |
| N4 | Высокая | T11/T13: поллинг 20×5 с = 100 с (`nodeBootSec`), явный Failed по истечении |
| N5 | Высокая | все исполняемые блоки — `set -euo pipefail`; T15/T16 выполняются при любом исходе |
| N6 | Высокая | T15: до `compose down` снимается `contour-after-stop.txt`; гейт проверяет, что `adminpanel` Running+healthy и три `etcd-node-*` живы |
| N7 | Средняя | T6: проверка сетей `etcdn-`, `etcds-`, `etcdm-`, `etcdl-`, `datacluster-test-dcadm-` и контейнеров `dcadm-*` |
| N8 | Средняя | T10: проверка SPA-маршрутов `/`, `/etcd`, `/workers`, `/alerts`, `/login` (200) |
| N9 | Средняя | T15/T16: grep docker-логов на пароль и приватные ключи без печати значений |
| N10 | Средняя | T17.2: в `AGENTS.md` только операционные правила и ссылка на `arch/adminpanel/README.md`, без пересказа HTTPS/auth/сертов |
| N11 | Средняя | T8/T11/T13/T16: `[PHASE]` не реже 60 с и снятие docker-логов долгих фаз |
| N12 | Низкая | T4/T5: `wwwroot/index.html` отслеживается git — после SPA-сборки восстановлен `git checkout --`, факт в артефакте |
| N13 | Низкая | T17.2: путь артефактов — каталог `/tmp/datacluster-stage5-<guid>/`, журнал `commands.log` |
| N14 | Низкая | T13: `docker rm -f adminpanel && curl …/api/start` одной командной строкой |
| N15 | Низкая | T15: fallback `ss -ltn` при отсутствии `lsof` |
| N16 | Низкая | T7: `HOST_NAME` непуст и не `localhost` |
| N17 | Высокая | T14: `connectionType` сравнивается регистронезависимо (`ascii_downcase`) — сериализуется `Unix` |
| N18 | Высокая | T15/T16: health снимается только у `adminpanel`; у `etcd-node-*` — `Name/Status` без `.State.Health` |
| N19 | Высокая | T3/T18: `grep -E 'Failed:[[:space:]]+0'` / `Skipped:[[:space:]]+0` — выдерживает несколько пробелов `dotnet test` |
| N20 | Высокая | T18: отчёт создаётся до гейта; объём проверяется по рабочему дереву (`git diff` без `..HEAD` + `git ls-files --others` + `git status -uall`) |
| N21 | Средняя | T6: чистота проверяется после AdminPanel-серии (до EtcdNode) и после EtcdNode-серии |
| N22 | Средняя | T17.1: README требует выделенный хост и прямо говорит, что `cleanup-repeat` удаляет все префиксы `etcd-node-`/`etcd-seed` |
| N23 | Низкая | T17.1: реальные каталоги `src/DataCluster.AdminPanel.{Api,Core,Etcd}`, а не `Api/Core/Etcd` |
| N24 | Высокая | T15/T16: положительные проверки «Стоп — только панель» выполняются только при `run=Completed`; при `Failed` — телеметрия, self-stop, own-only зачистка и ассерт отсутствия остатков |
| N25 | Средняя | T17.1: `POST /api/stop` останавливает только панель, `compose down` убирает панель; контур удаляется отдельной own-only зачисткой фиксированных имён/томов/сети |
| N26 | Низкая | T17.1/T17.2: убраны план-внутренние отсылки `T7` и «показать diff лиду» из содержимого README/AGENTS; проверка чужих объектов описана операционно, показ diff — исполнительский шаг вне документа |
| N27 | Критично | T19: `RangeCalls` добавлен в `FakeEtcdGateway` в красной фазе до сборки; тесты компилируются и падают по поведению |
| N28 | Высокая | T19: убраны retry/ожидание/параметр `delay`/тест ожидания; managed — `LoadRaw` → один `RangeAsync` → merge → `EnsureValid`, отказ Range — прежний fail-fast |
| N29 | Средняя | T19: после prepare сохраняется статус `wwwroot` и восстанавливается `wwwroot/index.html` до T1 |
| N30 | Средняя | T19: перед prepare/integration — fail-fast проверка `docker image inspect owns3:dev` с подсказкой `../OwnS3` |
| N31 | Средняя | T10–T14: сравнения длины обёрнуты — `(.workers|length)==N`, `([...]|length)==N`; pipe не уводит массив вправо (`jq -e` не падает на зелёном) |

**Дефект живой приёмки (T19).** 2026-12-19 приёмка на
`/tmp/datacluster-stage5-5f85dc10dec141b79c5c45102890bea5/` поймала
crash-loop managed-узлов (`defect.md`): `EtcdNodeEnv.LoadAsync` валидирует
минимальный managed-env до merge `/settings/**`. Исправление добавлено
задачей T19 по разрешению лида: `LoadRaw` без валидации для managed, один
`RangeAsync`, merge `/settings/**`, затем `EnsureValid`; seed/external —
прежний env-валидируемый путь. T19 выполняется и коммитится до повторной
приёмки T1–T18.

**Гонка снапшота T10 (приёмка).** На повторной приёмке `/api/workers` уже
показывал 3 healthy инстанса, а `/api/overview.workers` ещё содержал
`etcd-seed` (lease TTL 15 с + refresh 3 с) — это не дефект продукта, а
слишком ранний ассерт. T10 теперь после проверки `/api/workers` выполняет
bounded-поллинг `/api/overview` до `(.workers|length)==3` (≤30 с, шаг 3 с);
таймаут — fail с диагностикой `workers/snapshotAgeMs/stale`, без маскировки.

**Счётчики плана.** Задач — 19 (T1–T19); T16 — повторный старт из ZIP,
T19 — исправление дефекта managed-env по разрешению лида; документация и
финальные гейты сдвинуты в T17/T18. Объём: те же три документа плюс три файла
T19 (`Options.cs`, `SettingsFromEtcdTests.cs`, `FakeEtcdGateway.cs`); канон
не меняется. T19 — минимальный фикс порядка без retry/ожидания etcd. Правки
N17–N31 не добавляют задач, только уточняют проверки и текст документов.

## 0. Соответствие спеке: пункт → задача

| Пункт спеки / задания | Содержание | Задача |
|---|---|---|
| §7.3.1 | compose старт-панели → `POST /api/start` (сеть, 3 узла, пароль) | T8 |
| §7.3.2 | 3 `etcd-node-*` Running, `adminpanel` Running, seed удалён | T9 |
| §7.3.3 | `https://<host>:7080`: неверный пароль — 401, верный — cookie | T10 |
| §7.3.4 | Обзор/etcd/Воркеры/Алерты: данные, member list, N, дискавери, алерты | T10 |
| §7.3.5 | рестарт узла из панели → узел вернулся, лидер/состав в норме | T11 |
| §7.3.6 | ZIP: `settings.json` с паролем + 6 файлов `tls/`; импорт → повторный старт нового контура | T14, T16 |
| §7.3.7 | повторный «Старт» — «уже запущено»; «Стоп» — только панель | T12, T15 |
| §7.3.8 | ремонт: удалить `adminpanel` при живых узлах → повторный «Старт» | T13 |
| §7.3.9 | зачистка: нет контейнеров/томов/сети прогона; факты сняты до удаления | T15, T16 |
| §7.4 | динамические порты, GUID, own-only teardown, ассерт чистоты, телеметрия, без скипов | T1–T16 |
| §8 этап 5 | T19 (дефект managed-env) → полный прогон §7.3, README/AGENTS/roadmap, docker чист | T19, T1–T18 |
| Задание, п. 1 | Release-сборка, все юнит-серии, E2ePrepare (3 образа), docker/порты | T2–T7 |
| Задание, п. 5 | «Поддерживать N» (3→3), effective-config | T11 |
| Задание, п. 9 | README, AGENTS, roadmap (t03/t04), без дублей и истории | T17 |
| Задание, п. 10 | все серии зелёные, критерии, риски | §4, §5, T18 |
| Дефект приёмки | managed env валидируется до merge `/settings/**` → crash-loop | T19 |

Дополнительно в «все серии» входят SPA-серия (`frontend`) и две
интеграционные серии — они уже входят в мерж-гейты этапов 3–4 и в критерий
«все серии зелёные»; поэтому T4 и T6 обязательны.

## 1. Правила исполнения приёмки

1. Приёмка идёт на **выделенном docker-хосте**: на нём не должно быть других
   контуров `etcd-node-*`, `etcd-seed*`, контейнера `adminpanel` и панели
   `startup-panel` — даже остановленных. Причина: префиксная зачистка
   старт-панели (`cleanup-repeat`) удаляет ВСЕ объекты по префиксам
   `etcd-node-*`/`etcd-seed*`, включая чужие; фиксированные имена
   `startup-panel`/`adminpanel` и
   порт 7080 не допускают параллельной приёмки. Найдено чужое — остановка,
   перечень в отчёт; чужое не удаляется.
2. Все долгие команды (сборка, prepare, серии, прогон) — в фоне; исполнитель
   фиксирует идентификатор, не блокируется, полный вывод — только в файл.
   Никаких `tail`/`head`/фильтров, теряющих вывод.
3. Ожидания — порциями не более 30 с (поллинг 5 с); при отсутствии прогресса
   >5 мин — онлайн-разбор логов, тест/прогон не останавливать. Численные
   бюджеты продукта (`nodeBootSec`=100 с, `scanIntervalSec`=5 с и др.) не
   меняются.
4. Секреты (пароль, приватные ключи, cookie) не попадают в журнал: payload с
   паролем — файл `chmod 600`, curl — `--data-binary @file`; в логах нет
   `set -x` вокруг секретных команд; проверка — `grep` по логам без печати
   самого секрета.
5. Каждый исполняемый блок начинается с `set -euo pipefail`: первый
   неуспешный `test`/`jq -e`/`grep` немедленно прекращает сценарий. Провал
   любого гейта — остановка, полный разбор по логам, причины в
   `stage-5/report.md`; повторный прогон упавшей серии/приёмки — только после
   анализа и согласия лида. T15 выполняется при любом исходе T8–T14, T16 —
   при любом исходе второго старта; сценарий после провала не продолжается.
   Скипы, ретраи «до зелёного», ослабление проверок запрещены.
6. Фейл вне области задачи не чинится и не заводится новой задачей roadmap
   без спеки: фиксируется в отчёте, решение — за лидом.
7. После каждой docker-серии — дождаться финальной строки, снять артефакты,
   проверить own-only чистоту; следующая серия не стартует поверх остатков.
8. Все артефакты приёмки — в `/tmp/datacluster-stage5-<guid>/`; в git они не
   попадают. Удаление docker-объектов — только после снятия логов/inspect.

## 2. Переменные, каталог артефактов

Все команды выполняются из корня worktree:

```bash
set -euo pipefail
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel
umask 077
RUN_GUID=$(uuidgen | tr 'A-Z' 'a-z' | tr -d '-')
NET="datacluster-contour-$RUN_GUID"
ART="/tmp/datacluster-stage5-$RUN_GUID"
mkdir -p "$ART"
openssl rand -hex 16 > "$ART/password"
HOST_NAME=$(docker info --format '{{.Name}}')
HOST_ADDR=$( { ipconfig getifaddr en0 2>/dev/null || ipconfig getifaddr en1 2>/dev/null || hostname -I 2>/dev/null; } \
  | tr ' ' '\n' | grep -E '^[0-9]+(\.[0-9]+){3}$' | sed -n '1p' )
git rev-parse --abbrev-ref HEAD > "$ART/branch.txt"
git rev-parse HEAD > "$ART/commit.txt"
date -u +%Y-%m-%dT%H:%M:%SZ > "$ART/started-at.txt"
```

Структура `$ART` (создаётся по ходу):

```
password                 — случайный пароль (chmod 600, в git не попадает)
branch.txt commit.txt    — ветка и коммит приёмки
started-at.txt           — UTC-начало
commands.log             — сводный журнал ключевых команд (без секретов)
build.log                — Release-сборка
unit-<Project>.log       — 7 юнит-серий
frontend.log             — npm ci/test/typecheck/build
prepare.log              — DataCluster.E2ePrepare
images.log               — факты по 4 образам
integration-adminpanel.log, integration-etcdnode.log
docker-*-before.txt      — docker ps -a / network ls / volume ls до приёмки
ports-before.txt         — занятость 5080/7080 до приёмки
compose-up.log           — подъём старт-панели
startup-params.json      — параметры формы (без пароля в логах)
check.json               — POST /api/check
state-*.json             — снимки GET /api/state
state-final.json         — финальный Completed
contour-names.txt, adminpanel-*.txt, node-*.txt — docker-факты контура
api-*.json               — ответы панели
cookies.txt              — cookie сессии (chmod 600)
login.json               — тело логина (chmod 600)
panel-cert.pem/.txt, panel-cert-selfsigned.txt — серт панели и его разбор
target-cert-check.txt, target-cert-san-check.txt — серверный серт API
alerts-catalog.txt       — каталог 9 правил
export.zip               — ZIP export (chmod 600)
export-entries.txt       — список файлов ZIP
export-settings-check.json — проверка settings.json
import-response.json     — ответ импорта
second-*                 — повторный старт нового контура из ZIP (T16)
phase-*.log              — логи долгих фаз старта/рестарта/ремонта
t19-*.log                — красная/зелёная фаза и гейты T19
ps-before-cleanup.txt, inspect-contour.txt, logs-*.log — телеметрия до удаления
cleanup.log              — зачистка
clean-assert.txt         — ассерт чистоты docker
```

Пароль генерируется случайным (`openssl rand -hex 16`), в командах
подставляется только через `$(cat "$ART/password")`; сам пароль не печатается.

## 3. Задачи

### T1. Рабочее пространство и фиксация исходного состояния

**Цель.** Зафиксировать ветку/коммит, инструменты, отсутствие посторонних
изменений; создать каталог артефактов.

**Шаги и команды.**

```bash
set -euo pipefail
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel
git status --short > "$ART/git-status-start.txt" 2>&1
git log -1 --oneline > "$ART/git-head.txt" 2>&1
git rev-parse HEAD > "$ART/commit.txt" 2>&1
uname -a > "$ART/uname.txt" 2>&1
docker version > "$ART/docker-version.log" 2>&1
docker info --format '{{.Name}} {{.Architecture}} {{.OperatingSystem}}' > "$ART/docker-info.log" 2>&1
docker compose version > "$ART/compose-version.log" 2>&1
docker compose -f deploy/startup-panel/docker-compose.yml config -q > "$ART/compose-config.log" 2>&1
```

**Ожидание.** T19 уже закоммичен; ветка `feat-datacluster-adminpanel`;
`git status --short` пуст, кроме untracked `stage-5/review.md` (отчёт
ревью); правок `src/`, `docker/`, `deploy/`, `frontend/`, `arch/` кроме
`arch/roadmap/` нет. `$ART/commit.txt` — HEAD после T19 (база приёмки).
Docker доступен, compose-файл валиден (код 0).

**Логи.** `$ART/git-status-start.txt`, `git-head.txt`, `uname.txt`,
`docker-version.log`, `docker-info.log`, `compose-version.log`,
`compose-config.log`.

### T2. Release-сборка

**Цель.** Собрать свежий Release-бинарь одним процессом; тесты дальше — только
с `--no-build`.

**Команда.**

```bash
set -euo pipefail
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo \
  > "$ART/build.log" 2>&1
```

**Ожидание.** Код 0; в логе `Build succeeded` и `0 Error(s)`; нет
предупреждений, трактуемых как ошибки (`TreatWarningsAsErrors=true`). Провал —
остановка: тесты на старом бинаре не запускаются.

**Лог.** `$ART/build.log` (полный).

### T3. Все юнит-серии (7 проектов, последовательно)

**Цель.** Прогнать все юнит-серии на свежем Release без скипов.

**Команды.**

```bash
set -euo pipefail
for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do
  DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" \
    -c Release --no-build --nologo > "$ART/unit-$p.log" 2>&1 || exit 1
done
```

**Ожидание.** В каждом логе: финальная строка `Passed!`,
`grep -E 'Failed:[[:space:]]+0'` и `grep -E 'Skipped:[[:space:]]+0'`; ни
одного `Failed!`/`Skipped` (кроме допустимого отсутствия строки Skipped при
0 — проверяется `grep -E 'Skipped:[[:space:]]+0'` или отсутствие
`grep -E 'Skipped:[[:space:]]+[1-9]'`).

**Гейт отсутствия скипов.**

```bash
set -euo pipefail
grep -R -nE --include='*.cs' '\[(Fact|Theory)\(Skip|Skip[[:space:]]*=' \
  src/tests/DataCluster.Shared.Core.UnitTests \
  src/tests/DataCluster.Shared.Docker.UnitTests \
  src/tests/DataCluster.Shared.Etcd.UnitTests \
  src/tests/DataCluster.Shared.Metrics.UnitTests \
  src/tests/DataCluster.EtcdNode.UnitTests \
  src/tests/DataCluster.StartupPanel.UnitTests \
  src/tests/DataCluster.AdminPanel.UnitTests > "$ART/unit-skips.txt" 2>&1 || true
```

**Ожидание.** `$ART/unit-skips.txt` пуст.

**Логи.** `$ART/unit-<Project>.log`, `$ART/unit-skips.txt`.

### T4. SPA-серия (frontend)

**Цель.** Проверить тесты, типы и сборку SPA до приёмки.

**Команда.**

```bash
set -euo pipefail
(
  cd frontend
  npm ci
  npm run test
  npm run typecheck
  npm run build
) > "$ART/frontend.log" 2>&1
git status --short src/DataCluster.AdminPanel.Api/wwwroot \
  > "$ART/spa-wwwroot-status.txt" 2>&1 || true
if ! git diff --quiet -- src/DataCluster.AdminPanel.Api/wwwroot/index.html; then
  git checkout -- src/DataCluster.AdminPanel.Api/wwwroot/index.html
fi
```

**Ожидание.** Код 0; Vitest — все тесты passed, 0 failed; оба `tsc
--noEmit` без ошибок; `vite build` завершён. `frontend/node_modules`,
`frontend/dist`, `src/DataCluster.AdminPanel.Api/wwwroot/assets` — ignored;
`wwwroot/index.html` отслеживается git: если сборка изменила его из-за хешей
ассетов, он восстановлен `git checkout --` (правка SPA не входит в этап 5),
факт — в `$ART/spa-wwwroot-status.txt`; в `git status` нет изменений `wwwroot`.

**Логи.** `$ART/frontend.log`, `$ART/spa-wwwroot-status.txt`.

### T5. `DataCluster.E2ePrepare`: три локальных образа и probe-образ

**Цель.** Собрать на хосте `datacluster/etcdnode:dev`,
`datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`; убедиться, что
probe-образ etcd доступен; prepare не оставляет контейнеров/сетей.

**Команда.**

```bash
set -euo pipefail
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release \
  > "$ART/prepare.log" 2>&1
git status --short src/DataCluster.AdminPanel.Api/wwwroot \
  > "$ART/prepare-wwwroot-status.txt" 2>&1 || true
if ! git diff --quiet -- src/DataCluster.AdminPanel.Api/wwwroot/index.html; then
  git checkout -- src/DataCluster.AdminPanel.Api/wwwroot/index.html
fi
```

**Ожидание.** Код 0; в логе финальная строка
`[PHASE] e2e-prepare: done in … s — tests can be run`; per-process журналы —
`/tmp/datacluster-e2e-static-process-*.log`.

**Проверка образов.**

```bash
set -euo pipefail
for img in datacluster/etcdnode:dev datacluster/startup-panel:dev \
           datacluster/adminpanel:dev 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21; do
  docker image inspect "$img" --format '{{.Id}} {{.Created}}' >> "$ART/images.log" 2>&1 \
    || { echo "missing image: $img" >> "$ART/images.log"; exit 1; }
done
```

**Ожидание.** `$ART/images.log` содержит 4 строки (три локальных образа +
probe-образ из локального registry). Prepare ничего не запускает: после него
нет контейнеров/сетей/томов контура (проверяется в T7).

**Логи.** `$ART/prepare.log`, `$ART/images.log`,
`$ART/prepare-wwwroot-status.txt`, per-process логи в `/tmp`.

### T6. Интеграционные серии (AdminPanel, затем EtcdNode)

**Цель.** Подтвердить «все серии зелёные» на свежем Release; каждая серия —
со своей GUID-изоляцией и own-only teardown.

**Предусловие.**

```bash
set -euo pipefail
docker image inspect owns3:dev >/dev/null 2>&1 \
  || { echo "owns3:dev отсутствует — соберите его в ../OwnS3 (deploy/build-image.sh)"; exit 1; }
docker image inspect 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21 >/dev/null 2>&1 \
  || { echo "нет probe-образа etcd из локального registry"; exit 1; }
```

**AdminPanel-серия.**

```bash
set -euo pipefail
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests \
  -c Release --no-build --nologo > "$ART/integration-adminpanel.log" 2>&1
docker ps -a --format '{{.Names}}' | grep -E '^dcadm-' \
  > "$ART/left-dcadm-adminpanel.txt" 2>&1 || true
docker network ls --format '{{.Name}}' \
  | grep -E '^(etcdn-|etcds-|etcdm-|etcdl-|datacluster-test-dcadm-)' \
  > "$ART/left-test-nets-adminpanel.txt" 2>&1 || true
test ! -s "$ART/left-dcadm-adminpanel.txt"
test ! -s "$ART/left-test-nets-adminpanel.txt"
```

Ожидание: код 0, `Failed: 0`, `Skipped: 0`; после прогона нет контейнеров с
префиксом `dcadm-`; при падении артефакты — в
`/tmp/datacluster-adminpanel-it-<RunTag>/`, контейнер сохранён фикстурой.

**EtcdNode-серия.**

```bash
set -euo pipefail
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests \
  -c Release --no-build --nologo > "$ART/integration-etcdnode.log" 2>&1
docker ps -a --format '{{.Names}}' | grep -E '^dcadm-' \
  > "$ART/left-dcadm-etcdnode.txt" 2>&1 || true
docker network ls --format '{{.Name}}' \
  | grep -E '^(etcdn-|etcds-|etcdm-|etcdl-|datacluster-test-dcadm-)' \
  > "$ART/left-test-nets-etcdnode.txt" 2>&1 || true
test ! -s "$ART/left-dcadm-etcdnode.txt"
test ! -s "$ART/left-test-nets-etcdnode.txt"
```

Ожидание: код 0, `Failed: 0`, `Skipped: 0`; после прогона нет сетей
`etcdn-*`, `etcds-*`, `etcdm-*`, `etcdl-*`, `datacluster-test-dcadm-*` и
контейнеров, подключённых к ним; артефакты падения — в
`/tmp/datacluster-etcdn-it-<RunTag>/`.

**Снимок docker после обеих серий.**

```bash
set -euo pipefail
docker ps -a --format '{{.Names}}' > "$ART/ps-after-integration.txt" 2>&1
```

**Ожидание.** Одинаковые проверки выполнены после AdminPanel-серии (до старта
EtcdNode) и после EtcdNode-серии: обе пары файлов пусты — не осталось
контейнеров `dcadm-*` и сетей `etcdn-*`, `etcds-*`, `etcdm-*`, `etcdl-*`,
`datacluster-test-dcadm-*`. Ручной `docker rm -f`/`network prune` между
сериями не выполняется.

**Логи.** `$ART/integration-adminpanel.log`, `$ART/integration-etcdnode.log`,
`left-dcadm-{adminpanel,etcdnode}.txt`,
`left-test-nets-{adminpanel,etcdnode}.txt`, `ps-after-integration.txt`.

### T7. Docker/порты: предусловия приёмки

**Цель.** Убедиться, что живой прогон не столкнётся с чужими объектами и
занятыми портами; зафиксировать исходное состояние docker.

**Команды.**

```bash
set -euo pipefail
docker ps -a --format '{{.Names}}' | sort > "$ART/docker-names-before.txt" 2>&1
docker network ls --format '{{.Name}}' | sort > "$ART/docker-networks-before.txt" 2>&1
docker volume ls --format '{{.Name}}' | sort > "$ART/docker-volumes-before.txt" 2>&1

if grep -qxE 'startup-panel|adminpanel' "$ART/docker-names-before.txt" \
   || grep -qE '^(etcd-node-|etcd-seed)' "$ART/docker-names-before.txt"; then
  echo "STOP: на хосте уже есть объекты контура/панели — приёмка на этом хосте запрещена"
  grep -E '^(startup-panel|adminpanel|etcd-node-|etcd-seed)' "$ART/docker-names-before.txt"
  exit 1
fi

if grep -qE '^(etcd-node-|etcd-seed)' "$ART/docker-volumes-before.txt"; then
  echo "STOP: на хосте есть тома чужого контура etcd-node-*/etcd-seed*"
  grep -E '^(etcd-node-|etcd-seed)' "$ART/docker-volumes-before.txt"
  exit 1
fi

if grep -qx "$NET" "$ART/docker-networks-before.txt"; then
  echo "STOP: сеть $NET уже существует"
  exit 1
fi

if docker network inspect startup-panel_default >/dev/null 2>&1; then
  test "$(docker network inspect -f '{{len .Containers}}' startup-panel_default)" = "0" \
    || { echo "STOP: сеть startup-panel_default занята контейнерами"; exit 1; }
  docker network rm startup-panel_default >> "$ART/cleanup.log" 2>&1
fi

if command -v lsof >/dev/null 2>&1; then
  { lsof -nP -iTCP:5080 -sTCP:LISTEN; lsof -nP -iTCP:7080 -sTCP:LISTEN; } \
    > "$ART/ports-before.txt" 2>&1 || true
else
  ss -ltn 2>/dev/null | grep -E ':(5080|7080)[[:space:]]' > "$ART/ports-before.txt" 2>&1 || true
fi
test ! -s "$ART/ports-before.txt" \
  || { echo "STOP: 5080/7080 заняты"; cat "$ART/ports-before.txt"; exit 1; }
test -n "$HOST_NAME" || { echo "STOP: docker info Name пуст — SAN серта не проверить"; exit 1; }
test "$HOST_NAME" != "localhost" \
  || { echo "STOP: docker info Name=localhost — SAN серта не доказателен"; exit 1; }
test -n "$HOST_ADDR" || { echo "STOP: нет non-loopback IPv4 — доступ из сети не доказуем"; exit 1; }
```

**Ожидание.** Нет контейнеров `startup-panel`, `adminpanel` и НИ ОДНОГО
контейнера с префиксами `etcd-node-`/`etcd-seed` (включая `etcd-node-8`,
`etcd-seed-*`); нет томов с теми же префиксами; сети `$NET` нет; порты 5080 и
7080 свободны; `$HOST_NAME` непуст и не `localhost`, non-loopback `$HOST_ADDR`
получен (пустой — остановка: доступ «из сети» не доказуем).

**Логи.** `docker-*-before.txt`, `ports-before.txt`.

### T8. Подъём старт-панели, форма, «Старт» до `Completed`

**Цель.** Поднять панель `127.0.0.1:5080`, задать сеть с GUID, N=3,
случайный пароль, unix docker; выполнить старт до `Completed` с 12 шагами
`Ok`.

**Команды.**

```bash
set -euo pipefail
docker compose -f deploy/startup-panel/docker-compose.yml up -d > "$ART/compose-up.log" 2>&1

for i in $(seq 1 6); do
  curl -fsS http://127.0.0.1:5080/api/state -o "$ART/state-initial.json" && break
  sleep 5
done
test -s "$ART/state-initial.json" || { echo "STOP: старт-панель не отвечает"; exit 1; }

jq -n --arg net "$NET" --arg pw "$(cat "$ART/password")" \
  '{network:$net,nodeCount:3,tlsMode:"Generate",password:$pw,
    docker:{connectionType:"Unix",endpoint:"unix:///var/run/docker.sock"}}' \
  > "$ART/startup.json"
chmod 600 "$ART/startup.json"

curl -sS -X PUT -H 'Content-Type: application/json' --data-binary @"$ART/startup.json" \
  http://127.0.0.1:5080/api/startup -o "$ART/startup-params.json" -w '%{http_code}' \
  > "$ART/startup-put-code.txt"
test "$(cat "$ART/startup-put-code.txt")" = "200"
chmod 600 "$ART/startup-params.json"

jq -e --arg net "$NET" --arg pw "$(cat "$ART/password")" \
  '.network==$net and .nodeCount==3 and .tlsMode=="Generate" and .password==$pw' \
  "$ART/startup-params.json" > "$ART/startup-params-check.txt"

curl -sS -X POST -H 'Content-Type: application/json' -d '{}' \
  http://127.0.0.1:5080/api/check -o "$ART/check.json" -w '%{http_code}' \
  > "$ART/check-code.txt"
test "$(cat "$ART/check-code.txt")" = "200"
jq -e '.docker.ok==true and ([.images[]|select(.present==true)]|length)==2' \
  "$ART/check.json" > "$ART/check-assert.txt"

curl -sS -X POST http://127.0.0.1:5080/api/start \
  -o "$ART/start-response.json" -w '%{http_code}' > "$ART/start-code.txt"
test "$(cat "$ART/start-code.txt")" = "202"
```

Поллинг состояния — до 1200 с (12 шагов × `nodeBootSec`), шаг 5 с; каждые 60 с
— строка `[PHASE]` в `$ART/commands.log` с текущим `run` и последним
`Ok`-шагом; после 1200 с `run=Running` — Failed:

```bash
set -euo pipefail
started=$(date +%s)
last_phase=$started
run=""
for i in $(seq 1 240); do
  curl -sS http://127.0.0.1:5080/api/state -o "$ART/state-$i.json"
  run=$(jq -r '.run' "$ART/state-$i.json")
  now=$(date +%s)
  if [ $((now - last_phase)) -ge 60 ]; then
    last_ok=$(jq -r '[.steps[]|select(.state=="Ok")][-1].id // "-"' "$ART/state-$i.json")
    echo "[PHASE] start: run=$run elapsed=$((now-started))s last-ok=$last_ok" \
      | tee -a "$ART/commands.log"
    for c in startup-panel etcd-seed adminpanel etcd-node-1 etcd-node-2 etcd-node-3; do
      docker logs "$c" > "$ART/phase-start-$c.log" 2>&1 || true
    done
    last_phase=$now
  fi
  case "$run" in
    Completed|Failed) break ;;
  esac
  sleep 5
done
cp "$ART/state-$i.json" "$ART/state-final.json"
[ "$run" = "Completed" ] \
  || { echo "FAIL: start run=$run (state=$ART/state-final.json)"; exit 1; }
```

**Ожидание.** `POST /api/start` — 202; финальный `run=="Completed"`; ровно 12
шагов в каноническом порядке, все `Ok`; `detail` шага `verify` содержит
`adminpanel healthy, seed удалён`.

```bash
set -euo pipefail
jq -e '
  .run=="Completed" and
  ([.steps[].state] | all(.=="Ok")) and
  ([.steps[].id] == ["docker-check","already-running","cleanup-repeat","network",
    "tls-settings","seed-create","etcd-init","managed-nodes","panel-ready",
    "seed-exit","seed-remove","verify"])
' "$ART/state-final.json" > "$ART/state-final-check.txt"

jq -e '.steps[] | select(.id=="verify") | (.state=="Ok" and (.detail|contains("adminpanel healthy, seed удалён")))' \
  "$ART/state-final.json" > "$ART/verify-detail-check.txt"
```

При `Failed` — не перезапускать: снять `lastError`/`detail`, docker-факты,
перейти к T15 (телеметрия и зачистка); причины — в отчёт.

**Логи.** `$ART/compose-up.log`, `state-*.json`, `startup-params.json`,
`check.json`, `start-code.txt`, `state-final-check.txt`.

### T9. Docker-факты контура

**Цель.** Доказать docker-фактами: сеть с GUID, 3 managed-узла, `adminpanel`
Running+healthy, seed и его тома удалены.

**Команды.**

```bash
set -euo pipefail
docker network inspect "$NET" > "$ART/network-$NET.json" 2>&1
docker network inspect "$NET" --format '{{len .Containers}}' > "$ART/network-containers.txt" 2>&1
test "$(cat "$ART/network-containers.txt")" = "4"

docker ps --filter "network=$NET" --format '{{.Names}}' | sort > "$ART/contour-names.txt" 2>&1
printf '%s\n' adminpanel etcd-node-1 etcd-node-2 etcd-node-3 | sort > "$ART/contour-expected.txt"
diff -u "$ART/contour-expected.txt" "$ART/contour-names.txt"

docker inspect adminpanel --format '{{.State.Status}} {{.State.Health.Status}}' > "$ART/adminpanel-state.txt" 2>&1
test "$(cat "$ART/adminpanel-state.txt")" = "running healthy"
docker port adminpanel 8080/tcp > "$ART/adminpanel-port.txt" 2>&1
grep -q '0.0.0.0:7080' "$ART/adminpanel-port.txt"

for k in 1 2 3; do
  docker inspect "etcd-node-$k" --format '{{.State.Status}} {{.Config.Image}} {{.HostConfig.RestartPolicy.Name}}' \
    > "$ART/node-$k-state.txt" 2>&1
  test "$(cat "$ART/node-$k-state.txt")" = "running datacluster/etcdnode:dev unless-stopped"
done

docker ps -a --format '{{.Names}}' | grep -x 'etcd-seed' >/dev/null && { echo "seed остался"; exit 1; } || true
docker volume ls --format '{{.Name}}' | grep -E '^etcd-seed-(data|snapshots)$' > "$ART/seed-volumes.txt" 2>&1 || true
test ! -s "$ART/seed-volumes.txt"
docker volume ls --format '{{.Name}}' | grep -E '^etcd-node-[1-3]-(data|snapshots)$' | sort > "$ART/node-volumes.txt" 2>&1
test "$(wc -l < "$ART/node-volumes.txt" | tr -d ' ')" = "6"

docker inspect adminpanel --format '{{json .Config.Env}}' > "$ART/adminpanel-env.json" 2>&1
grep -q 'ADMINPANEL_ETCD__ENDPOINTS__2=http://etcd-node-3:2379' "$ART/adminpanel-env.json"
if grep -qi 'PRIVATE KEY\|password' "$ART/adminpanel-env.json"; then
  echo "STOP: секреты в env adminpanel"; exit 1
fi
```

**Ожидание.** Сеть содержит 4 контейнера; имена ровно `adminpanel`,
`etcd-node-1..3`; `adminpanel` — `running healthy`, публикация `0.0.0.0:7080`;
узлы Running на образе `datacluster/etcdnode:dev` с `unless-stopped`; seed и
его тома отсутствуют; 6 томов managed-узлов; env панели содержит три etcd
endpoint и не содержит секретов.

**Логи.** `$ART/network-*.json`, `contour-names.txt`, `adminpanel-state.txt`,
`adminpanel-port.txt`, `node-*-state.txt`, `node-volumes.txt`,
`adminpanel-env.json`.

### T10. HTTPS из сети, аутентификация, страницы, member list, алерты, серты

**Цель.** Проверить доступ `https://<host>:7080` по non-loopback адресу,
401/204, cookie, четыре страницы, member list/alarms, состав N, дискавери
агентов, каталог 9 алертов и серты.

**Хост и публикация.**

```bash
set -euo pipefail
test -n "$HOST_ADDR"
curl -k -sS -o "$ART/healthz.json" -w '%{http_code}' \
  "https://$HOST_ADDR:7080/api/healthz" > "$ART/healthz-code.txt" 2>&1
test "$(cat "$ART/healthz-code.txt")" = "200"

curl -sS --max-time 5 -o /dev/null -w '%{http_code}' \
  "http://$HOST_ADDR:7080/api/healthz" > "$ART/http-code.txt" 2>&1 || true
test "$(cat "$ART/http-code.txt")" != "200"
```

Ожидание: HTTPS `/api/healthz` — 200 без cookie; HTTP на 7080 не обслуживается.

**401/204 и cookie.**

```bash
set -euo pipefail
curl -k -sS -o /dev/null -w '%{http_code}' \
  "https://$HOST_ADDR:7080/api/overview" > "$ART/overview-unauth-code.txt"
test "$(cat "$ART/overview-unauth-code.txt")" = "401"

curl -k -sS -o "$ART/login-wrong.json" -w '%{http_code}' -X POST \
  -H 'Content-Type: application/json' -d '{"password":"wrong"}' \
  "https://$HOST_ADDR:7080/api/auth/login" > "$ART/login-wrong-code.txt"
test "$(cat "$ART/login-wrong-code.txt")" = "401"

jq -n --arg pw "$(cat "$ART/password")" '{password:$pw}' > "$ART/login.json"
chmod 600 "$ART/login.json"
curl -k -sS -c "$ART/cookies.txt" -o /dev/null -w '%{http_code}' -X POST \
  -H 'Content-Type: application/json' --data-binary @"$ART/login.json" \
  "https://$HOST_ADDR:7080/api/auth/login" > "$ART/login-code.txt"
test "$(cat "$ART/login-code.txt")" = "204"
grep -q 'datacluster_adminpanel_session' "$ART/cookies.txt"
chmod 600 "$ART/cookies.txt"

for i in $(seq 1 6); do
  : > "$ART/api-codes.txt"
  for ep in overview etcd workers alerts; do
    curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/$ep" \
      -o "$ART/api-$ep.json" -w '%{http_code}\n' >> "$ART/api-codes.txt"
  done
  [ "$(sort -u "$ART/api-codes.txt" | tr -d '\n')" = "200" ] && break
  sleep 5
done
test "$(sort -u "$ART/api-codes.txt" | tr -d '\n')" = "200"

for path in / /etcd /workers /alerts /login; do
  curl -k -sS -b "$ART/cookies.txt" -o /dev/null -w '%{http_code}\n' \
    "https://$HOST_ADDR:7080$path" >> "$ART/spa-codes.txt"
done
test "$(grep -c '^200$' "$ART/spa-codes.txt")" = "5"
```

**Проверки данных.**

```bash
set -euo pipefail
for i in $(seq 1 6); do
  curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/workers" \
    -o "$ART/api-workers.json"
  jq -e '(.workers[0].instances|length)==3
    and all(.workers[0].instances[]; .health=="healthy")
    and ([.workers[0].certs[]|select(.name=="adminpanel" and .valid==true)]|length)==1' \
    "$ART/api-workers.json" && break
  sleep 5
done

# Поллинг workers — не более 30 с (тик health 15 с, refresh снапшота 3 с);
# не дождались трёх healthy-инстансов и валидного клиентского серта — Failed.

# overview — отдельный снапшот: seed lease TTL 15 с + refresh 3 с может
# ещё показывать etcd-seed. Bounded-поллинг до трёх workers (≤30 с, шаг 3 с).
for i in $(seq 1 10); do
  curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/overview" \
    -o "$ART/api-overview.json"
  jq -e '(.workers|length)==3' "$ART/api-overview.json" && break
  sleep 3
done
if ! jq -e '(.workers|length)==3' "$ART/api-overview.json" >/dev/null; then
  echo "FAIL: overview.workers != 3 (гонка снапшота не разрешилась за 30 с)"
  jq '{workers:.workers, snapshotAgeMs:.snapshotAgeMs, stale:.stale}' \
    "$ART/api-overview.json" || true
  exit 1
fi

jq -e '.etcd.reachable==true and .etcd.endpointsOk==3 and .etcd.endpointsTotal==3
  and .declaredNodes==3 and .managedNodes==3 and .leader!=null and ((.workers|length)==3)' \
  "$ART/api-overview.json" > "$ART/overview-check.txt"

jq -e '(.members|length)==3 and ([.members[]|select(.isLeader==true)]|length)==1
  and (.alarms|length)==0 and .declaredNodes==3 and (.nodes|length)==3' \
  "$ART/api-etcd.json" > "$ART/etcd-check.txt"

jq -e '(.workers|length)==1 and .workers[0].worker=="etcdnode"
  and (.workers[0].instances|length)==3
  and all(.workers[0].instances[]; .health=="healthy")
  and (.workers[0].targetCert!=null)
  and ([.workers[0].certs[]|select(.valid==true)]|length)>=2
  and ([.workers[0].certs[]|select(.name=="adminpanel" and .valid==true)]|length)==1' \
  "$ART/api-workers.json" > "$ART/workers-check.txt"

jq -e 'type=="array" and all(.[];
  (.kind|length>0) and (.severity=="critical" or .severity=="warning" or .severity=="info")
  and (.target|length>0) and (.message|length>0) and (.remedy|length>0))' \
  "$ART/api-alerts.json" > "$ART/alerts-check.txt"

curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/alerts?severity=critical" \
  -o "$ART/api-alerts-critical.json" -w '%{http_code}' > "$ART/alerts-filter-code.txt"
test "$(cat "$ART/alerts-filter-code.txt")" = "200"
curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/alerts?kind=worker-api-unreachable" \
  -o "$ART/api-alerts-kind.json" -w '%{http_code}' > "$ART/alerts-kind-code.txt"
test "$(cat "$ART/alerts-kind-code.txt")" = "200"
jq -e 'type=="array"' "$ART/api-alerts-critical.json" >/dev/null
jq -e 'type=="array"' "$ART/api-alerts-kind.json" >/dev/null
```

**Ожидание (гонка снапшота).** `/api/workers` уже может показывать 3 healthy
инстанса, а `/api/overview.workers` ещё содержит `etcd-seed` (lease TTL 15 с
+ refresh снапшота 3 с). Перед ассертом overview выполняется bounded-поллинг
до `(.workers|length)==3` (≤30 с, шаг 3 с); таймаут — fail с диагностикой
`workers/snapshotAgeMs/stale` (не маскируется). После поллинга действуют
обычные проверки overview/etcd/workers/алертов.

**Каталог 9 алертов (сверка с каноном).**

```bash
set -euo pipefail
grep -h 'public const string KindName' src/DataCluster.AdminPanel.Core/Alerting/Rules/*.cs \
  | wc -l | tr -d ' ' > "$ART/alerts-catalog.txt"
test "$(cat "$ART/alerts-catalog.txt")" = "9"
for k in etcd-unreachable etcd-no-quorum etcd-endpoint-down etcd-alarm snapshot-stale \
         etcd-snapshot-export-failed etcd-snapshot-export-stale worker-api-unreachable worker-unhealthy; do
  grep -q "\`$k\`" arch/adminpanel/03-panels.md
  grep -q "KindName = \"$k\"" src/DataCluster.AdminPanel.Core/Alerting/Rules/*.cs
done
```

Ожидание: `/api/alerts` — 200 и массив; фильтры severity/kind — 200; каталог
ровно 9 правил, каждый kind есть и в каноне, и в коде. Активные алерты в
приёмочном контуре (без S3-цели) могут включать
`etcd-snapshot-export-failed`/`etcd-snapshot-export-stale` — это ожидаемое
состояние контура без S3, а не дефект панели; фиксируется в отчёте.

**Серты.**

```bash
set -euo pipefail
openssl s_client -connect 127.0.0.1:7080 -servername "$HOST_NAME" </dev/null 2>/dev/null \
  | openssl x509 -outform PEM > "$ART/panel-cert.pem"
openssl x509 -in "$ART/panel-cert.pem" -noout -subject -issuer -dates -ext subjectAltName \
  > "$ART/panel-cert.txt" 2>&1
grep -q "CN *= *$HOST_NAME" "$ART/panel-cert.txt"
grep -q "O *= *$NET" "$ART/panel-cert.txt"
grep -q "DNS:$HOST_NAME" "$ART/panel-cert.txt"
{
  openssl x509 -in "$ART/panel-cert.pem" -noout -subject
  openssl x509 -in "$ART/panel-cert.pem" -noout -issuer
} > "$ART/panel-cert-selfsigned.txt" 2>&1
subj=$(openssl x509 -in "$ART/panel-cert.pem" -noout -subject | sed 's/^subject=//')
iss=$(openssl x509 -in "$ART/panel-cert.pem" -noout -issuer | sed 's/^issuer=//')
test "$subj" = "$iss"

jq -e --argjson now "$(date +%s)" '.workers[0].targetCert.notAfterUnix > $now' \
  "$ART/api-workers.json" > "$ART/target-cert-check.txt"
jq -e '.workers[0].targetCert.san
  | (index("etcd-node-1")!=null and index("etcd-node-3")!=null)' \
  "$ART/api-workers.json" > "$ART/target-cert-san-check.txt"
if grep -R -l -- 'BEGIN .*PRIVATE KEY' "$ART"/api-*.json "$ART/panel-cert.txt"; then
  echo "STOP: приватный ключ в ответах панели"; exit 1
fi
```

Ожидание: серт самоподписан (`subject == issuer`), CN и SAN = `$HOST_NAME`,
Organization = `$NET`; серверный серт API не истёк и его SAN покрывает
`etcd-node-1..3`; в ответах панели нет приватных ключей.

**Логи.** `healthz-code.txt`, `http-code.txt`, `overview-unauth-code.txt`,
`login-*-code.txt`, `cookies.txt`, `api-*.json`, `spa-codes.txt`,
`*-check.txt`, `alerts-catalog.txt`, `panel-cert.*`.

### T11. Мутации: «Поддерживать N» (3→3), effective-config, рестарт узла

**Цель.** Проверить три штатные операции панели через mTLS-прокси к EtcdNode.

**3→3 и effective-config.**

```bash
set -euo pipefail
docker inspect -f '{{.Id}}' etcd-node-1 etcd-node-2 etcd-node-3 > "$ART/node-ids-before-mutations.txt"
docker inspect -f '{{.Id}}' adminpanel > "$ART/adminpanel-id-before-mutations.txt"

curl -k -sS -b "$ART/cookies.txt" -X PUT -H 'Content-Type: application/json' \
  -d '{"nodes":3}' "https://$HOST_ADDR:7080/api/etcd/config" \
  -o "$ART/api-config-put.json" -w '%{http_code}' > "$ART/config-put-code.txt"
test "$(cat "$ART/config-put-code.txt")" = "200"
jq -e '.nodes==3' "$ART/api-config-put.json" > "$ART/config-put-check.txt"

curl -k -sS -b "$ART/cookies.txt" \
  "https://$HOST_ADDR:7080/api/workers/etcdnode/effective-config" \
  -o "$ART/api-effective.json" -w '%{http_code}' > "$ART/effective-code.txt"
test "$(cat "$ART/effective-code.txt")" = "200"
jq -e 'type=="object" and .source!=null and .docker.mode=="Plain"
  and .thresholds.nodeBootSec==100 and .loops.scanIntervalSec==5' \
  "$ART/api-effective.json" > "$ART/effective-check.txt"
docker exec etcd-node-1 etcdctl --endpoints=http://127.0.0.1:2379 \
  get /settings/mode --print-value-only > "$ART/settings-mode.txt"
test "$(cat "$ART/settings-mode.txt")" = "docker"
if grep -qi 'PRIVATE KEY' "$ART/api-effective.json"; then
  echo "STOP: секрет в effective-config"; exit 1
fi
```

**Рестарт лидера.**

```bash
set -euo pipefail
LEADER=$(jq -r '[.members[]|select(.isLeader==true)][0].name // empty' "$ART/api-etcd.json")
test -n "$LEADER"
docker inspect -f '{{.Id}} {{.RestartCount}}' "$LEADER" > "$ART/restart-before.txt"
curl -k -sS -b "$ART/cookies.txt" -X POST \
  "https://$HOST_ADDR:7080/api/workers/etcdnode/$LEADER/restart" \
  -o "$ART/api-restart.json" -w '%{http_code}' > "$ART/restart-code.txt"
test "$(cat "$ART/restart-code.txt")" = "202"
```

**Гонка проверки рестарта (приёмка).** На прогоне
`/tmp/datacluster-stage5-83a1fe7775274b359cb9aeee40caa8fd/t11-restart-race.md`
`POST /api/restart` вернул 202, но `RestartCount` остался `0→0`: агент
останавливает контейнер отложенно (через 1 с), а поллинг восстановления
завершился на первом тике по ещё не устаревшему снапшоту (3 healthy / 3
RUNNING). Это гонка проверки, не дефект продукта. После 202 — bounded-ожидание
роста `RestartCount` (≤30 с, шаг 1 с), доказывающее фактический рестарт; только
затем существующий поллинг восстановления и неизменные проверки ID/rc.

```bash
set -euo pipefail
# Рестарт отложен агентом (1 с) и выполняется docker-политикой: сначала
# доказываем фактический рестарт ростом RestartCount, затем ждём восстановление.
before_rc=$(cut -d' ' -f2 "$ART/restart-before.txt")
restart_rc="$before_rc"
for i in $(seq 1 30); do
  restart_rc=$(docker inspect -f '{{.RestartCount}}' "$LEADER")
  [ "$restart_rc" -gt "$before_rc" ] && break
  sleep 1
done
[ "$restart_rc" -gt "$before_rc" ] \
  || { echo "FAIL: restart did not happen (RestartCount=$restart_rc)"; exit 1; }
```

Поллинг (порциями 30 с) до восстановления:

```bash
set -euo pipefail
for i in $(seq 1 20); do
  curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/etcd" -o "$ART/api-etcd-after-$i.json"
  curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/workers" -o "$ART/api-workers-after-$i.json"
  jq -e '(.members|length)==3 and ([.members[]|select(.isLeader==true)]|length)==1
    and (.nodes|length)==3 and all(.nodes[]; .state=="RUNNING")' "$ART/api-etcd-after-$i.json" \
    && jq -e '(.workers[0].instances|length)==3 and all(.workers[0].instances[]; .health=="healthy")' \
         "$ART/api-workers-after-$i.json" && break
  if [ $((i % 12)) -eq 0 ]; then
    echo "[PHASE] restart-restore: i=$i elapsed=$((i*5))s" | tee -a "$ART/commands.log"
    docker logs "$LEADER" > "$ART/phase-restart-$LEADER.log" 2>&1 || true
  fi
  sleep 5
done
# Ожидание восстановления — не более 100 с (nodeBootSec); истёк — Failed.
jq -e '(.members|length)==3 and ([.members[]|select(.isLeader==true)]|length)==1
  and (.nodes|length)==3 and all(.nodes[]; .state=="RUNNING")' "$ART/api-etcd-after-$i.json" \
  > "$ART/etcd-after-restart-check.txt"
jq -e '(.workers[0].instances|length)==3 and all(.workers[0].instances[]; .health=="healthy")' \
  "$ART/api-workers-after-$i.json" > "$ART/workers-after-restart-check.txt"

docker inspect -f '{{.Id}} {{.RestartCount}}' "$LEADER" > "$ART/restart-after.txt"
before_id=$(cut -d' ' -f1 "$ART/restart-before.txt"); after_id=$(cut -d' ' -f1 "$ART/restart-after.txt")
before_rc=$(cut -d' ' -f2 "$ART/restart-before.txt"); after_rc=$(cut -d' ' -f2 "$ART/restart-after.txt")
test "$before_id" = "$after_id"
test "$after_rc" -gt "$before_rc"

docker inspect -f '{{.Id}}' etcd-node-1 etcd-node-2 etcd-node-3 > "$ART/node-ids-after-mutations.txt"
diff -u "$ART/node-ids-before-mutations.txt" "$ART/node-ids-after-mutations.txt"
```

Ожидание: N 3→3 — 200, декларация осталась 3; effective-config — 200,
`/settings/mode=docker` (ключ канона, читается из etcd),
`effective-config.docker.mode=Plain` (фактическая Plain-топология — отдельное
поле, не путать с `/settings/mode`), `nodeBootSec=100`, `scanIntervalSec=5`,
без секретов;
рестарт лидера — 202, контейнер вернулся тем же ID с выросшим `RestartCount`,
member list 3, ровно один лидер, все узлы `RUNNING`, три health-инстанса;
остальные узлы не тронуты.

**Логи.** `api-config-put.json`, `api-effective.json`,
`settings-mode.txt`, `etcd-after-restart-check.txt`,
`workers-after-restart-check.txt`, `restart-*.txt`, `node-ids-*.txt`.

### T12. Повторный «Старт» при здоровом контуре

**Цель.** Проверить ветвь `already-running`: прогон `Completed` с сообщением
«уже запущено», шаги 3–12 не исполняются, docker-объекты не меняются.

**Команды.**

```bash
set -euo pipefail
docker inspect -f '{{.Id}}' adminpanel etcd-node-1 etcd-node-2 etcd-node-3 > "$ART/ids-before-repeat.txt"
curl -sS -X POST http://127.0.0.1:5080/api/start \
  -o "$ART/start-repeat.json" -w '%{http_code}' > "$ART/start-repeat-code.txt"
test "$(cat "$ART/start-repeat-code.txt")" = "202"

for i in $(seq 1 6); do
  curl -sS http://127.0.0.1:5080/api/state -o "$ART/state-repeat-$i.json"
  jq -e '.run=="Completed" or .run=="Failed"' "$ART/state-repeat-$i.json" && break
  sleep 5
done

# Ожидание Completed — не более 30 с (ветвь already-running); истёк — Failed.
jq -e '.run=="Completed"
  and ([.steps[]|select(.state=="Failed")]|length)==0
  and ([.steps[]|select(.id=="already-running")][0]
       | .state=="Ok" and (.detail|contains("уже запущен")))
  and ([.steps[]|select(.id!="docker-check" and .id!="already-running"
       and .state!="Pending")]|length)==0' \
  "$ART/state-repeat-$i.json" > "$ART/repeat-check.txt"

docker inspect -f '{{.Id}}' adminpanel etcd-node-1 etcd-node-2 etcd-node-3 > "$ART/ids-after-repeat.txt"
diff -u "$ART/ids-before-repeat.txt" "$ART/ids-after-repeat.txt"
```

**Ожидание.** 202; `Completed`; `already-running` — `Ok` и detail содержит
«уже запущен» (ветвь здорового контура: «Контур уже запущен — действий не
требуется»); ни одного Failed; шаги, кроме `docker-check` и
`already-running`, — `Pending`; ID контейнеров не изменились.

**Логи.** `start-repeat.json`, `state-repeat-*.json`, `repeat-check.txt`,
`ids-before/after-repeat.txt`.

### T13. Ремонт `adminpanel` при живых узлах

**Цель.** Удалить контейнер панели при живых узлах и повторным «Старт»
получить Running+healthy; узлы не тронуты.

**Команды.**

```bash
set -euo pipefail
docker inspect -f '{{.Id}}' adminpanel > "$ART/adminpanel-id-before-repair.txt"
docker inspect -f '{{.Id}}' etcd-node-1 etcd-node-2 etcd-node-3 > "$ART/node-ids-before-repair.txt"

docker rm -f adminpanel > "$ART/repair-remove.log" 2>&1 && \
curl -sS -X POST http://127.0.0.1:5080/api/start \
  -o "$ART/start-repair.json" -w '%{http_code}' > "$ART/start-repair-code.txt"
test "$(cat "$ART/start-repair-code.txt")" = "202"

for i in $(seq 1 20); do
  curl -sS http://127.0.0.1:5080/api/state -o "$ART/state-repair-$i.json"
  jq -e '.run=="Completed" or .run=="Failed"' "$ART/state-repair-$i.json" && break
  if [ $((i % 12)) -eq 0 ]; then
    echo "[PHASE] repair-state: i=$i elapsed=$((i*5))s" | tee -a "$ART/commands.log"
    docker logs adminpanel > "$ART/phase-repair-adminpanel.log" 2>&1 || true
  fi
  sleep 5
done

jq -e '.run=="Completed"
  and ([.steps[]|select(.id=="already-running")][0]
       | .state=="Ok" and (.detail|contains("уже запущен")))' \
  "$ART/state-repair-$i.json" > "$ART/repair-state-check.txt"

for i in $(seq 1 20); do
  st=$(docker inspect -f '{{.State.Status}} {{.State.Health.Status}}' adminpanel 2>/dev/null || true)
  [ "$st" = "running healthy" ] && break
  if [ $((i % 12)) -eq 0 ]; then
    echo "[PHASE] repair-health: i=$i elapsed=$((i*5))s state=$st" | tee -a "$ART/commands.log"
    docker logs adminpanel > "$ART/phase-repair-adminpanel.log" 2>&1 || true
  fi
  sleep 5
done
# Ожидание running healthy — не более 100 с (nodeBootSec, бюджет ремонта); истёк — Failed.
test "$st" = "running healthy"
docker inspect -f '{{.Id}}' adminpanel > "$ART/adminpanel-id-after-repair.txt"
test "$(cat "$ART/adminpanel-id-before-repair.txt")" != "$(cat "$ART/adminpanel-id-after-repair.txt")"
docker inspect -f '{{.Id}}' etcd-node-1 etcd-node-2 etcd-node-3 > "$ART/node-ids-after-repair.txt"
diff -u "$ART/node-ids-before-repair.txt" "$ART/node-ids-after-repair.txt"
docker inspect adminpanel --format '{{range $k,$v := .NetworkSettings.Networks}}{{$k}}{{"\n"}}{{end}}' \
  | grep -x "$NET" >/dev/null
docker port adminpanel 8080/tcp | grep -x '0.0.0.0:7080' >/dev/null
```

**Повторный вход** (контейнер пересоздан — cookie прежней панели недействителен):

```bash
set -euo pipefail
curl -k -sS -c "$ART/cookies.txt" -o /dev/null -w '%{http_code}' -X POST \
  -H 'Content-Type: application/json' --data-binary @"$ART/login.json" \
  "https://$HOST_ADDR:7080/api/auth/login" > "$ART/relogin-code.txt"
test "$(cat "$ART/relogin-code.txt")" = "204"
for i in $(seq 1 20); do
  curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/overview" \
    -o "$ART/api-overview-after-repair.json" -w '%{http_code}' > "$ART/overview-after-repair-code.txt"
  [ "$(cat "$ART/overview-after-repair-code.txt")" = "200" ] \
    && jq -e '.etcd.reachable==true and .declaredNodes==3 and .managedNodes==3' \
         "$ART/api-overview-after-repair.json" >> "$ART/overview-after-repair-check.txt" \
    && break
  if [ $((i % 12)) -eq 0 ]; then
    echo "[PHASE] repair-overview: i=$i elapsed=$((i*5))s" | tee -a "$ART/commands.log"
    docker logs adminpanel > "$ART/phase-repair-adminpanel.log" 2>&1 || true
  fi
  sleep 5
done
test "$(cat "$ART/overview-after-repair-code.txt")" = "200"
grep -q 'true' "$ART/overview-after-repair-check.txt"
```

**Ожидание.** Повторный старт — 202 и `Completed`; `already-running` — `Ok`,
detail содержит «уже запущен» (допустимы оба исхода конкуренции с лидером:
«Контур уже запущен — действий не требуется» либо «уже запущено — adminpanel
восстановлена»); панель Running+healthy, в сети `$NET`, публикация
`0.0.0.0:7080`; ID `adminpanel` новый; ID всех трёх узлов не изменились;
вход тем же паролем снова работает.

**Логи.** `repair-*.log`, `state-repair-*.json`, `repair-state-check.txt`,
`adminpanel-id-*.txt`, `node-ids-*-repair.txt`, `relogin-code.txt`,
`api-overview-after-repair.json`.

### T14. ZIP export и импорт (без немедленного старта)

**Цель.** Проверить полный архив (`settings.json` с паролем + 6 файлов
`tls/`) и импорт в ту же панель без запуска старта.

**Команды.**

```bash
set -euo pipefail
curl -sS -o "$ART/export.zip" -w '%{http_code}' http://127.0.0.1:5080/api/export \
  > "$ART/export-code.txt"
test "$(cat "$ART/export-code.txt")" = "200"
chmod 600 "$ART/export.zip"

unzip -Z1 "$ART/export.zip" | sort > "$ART/export-entries.txt"
printf '%s\n' settings.json tls/ca.key tls/ca.pem tls/client.crt tls/client.key \
  tls/server.crt tls/server.key | sort > "$ART/export-expected.txt"
diff -u "$ART/export-expected.txt" "$ART/export-entries.txt"

unzip -p "$ART/export.zip" settings.json \
  | jq -e --arg net "$NET" --arg pw "$(cat "$ART/password")" \
      '.network==$net and .nodeCount==3 and .tlsMode=="Generate"
       and .password==$pw and ((.docker.connectionType|ascii_downcase)=="unix")' \
  > "$ART/export-settings-check.json"

docker inspect -f '{{.Id}}' adminpanel etcd-node-1 etcd-node-2 etcd-node-3 \
  > "$ART/ids-before-import.txt"
curl -sS -o "$ART/import-response.json" -w '%{http_code}' \
  -F "file=@$ART/export.zip" http://127.0.0.1:5080/api/import > "$ART/import-code.txt"
test "$(cat "$ART/import-code.txt")" = "200"
chmod 600 "$ART/import-response.json"

curl -sS http://127.0.0.1:5080/api/startup -o "$ART/startup-after-import.json"
chmod 600 "$ART/startup-after-import.json"
jq -e --arg net "$NET" --arg pw "$(cat "$ART/password")" \
  '.network==$net and .nodeCount==3 and .tlsMode=="Import" and .password==$pw' \
  "$ART/startup-after-import.json" > "$ART/import-params-check.txt"

docker inspect -f '{{.Id}}' adminpanel etcd-node-1 etcd-node-2 etcd-node-3 \
  > "$ART/ids-after-import.txt"
diff -u "$ART/ids-before-import.txt" "$ART/ids-after-import.txt"
```

**Ожидание.** ZIP содержит ровно 7 записей; `settings.json` — сеть, N=3,
`tlsMode=Generate`, открытый пароль, unix docker; импорт — 200, параметры
восстановлены, `tlsMode` стал `Import`; на этом шаге `POST /api/start` не
вызывается (проверяется сам импорт), запрета на старт после импорта нет:
повторный старт НОВОГО контура из этого ZIP выполняет T16 после зачистки
T15; docker-объекты текущего контура не изменились.

**Логи.** `export.zip`, `export-entries.txt`, `export-settings-check.json`,
`import-response.json`, `startup-after-import.json`, `ids-*-import.txt`.

### T15. Телеметрия, self-stop, own-only зачистка, ассерт чистоты

**Цель.** Снять все docker-факты и логи ДО удаления, остановить панель,
удалить только объекты прогона, доказать чистоту. Выполняется при любом
исходе T8–T14.

**Снятие телеметрии (до удаления).**

```bash
set -euo pipefail
docker ps -a --format '{{.Names}}\t{{.Status}}' > "$ART/ps-before-cleanup.txt" 2>&1
{
  docker inspect -f '{{.Name}} {{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}} {{.Config.Image}} {{.HostConfig.RestartPolicy.Name}}' \
    adminpanel
  docker inspect -f '{{.Name}} {{.State.Status}} {{.Config.Image}} {{.HostConfig.RestartPolicy.Name}}' \
    etcd-node-1 etcd-node-2 etcd-node-3
  docker inspect -f '{{json .NetworkSettings.Networks}} {{json .HostConfig.PortBindings}}' \
    adminpanel etcd-node-1 etcd-node-2 etcd-node-3
} > "$ART/inspect-contour.txt" 2>&1 || true
docker network inspect "$NET" > "$ART/network-before-cleanup.json" 2>&1 || true
docker volume ls --format '{{.Name}}' > "$ART/volumes-before-cleanup.txt" 2>&1 || true
for c in adminpanel etcd-node-1 etcd-node-2 etcd-node-3 startup-panel; do
  docker logs "$c" > "$ART/logs-$c.log" 2>&1 || true
done
password_leak=0; key_leak=0
grep -R -l -F -- "$(cat "$ART/password")" "$ART"/logs-*.log && password_leak=1 || true
grep -R -l -- 'BEGIN .*PRIVATE KEY' "$ART"/logs-*.log && key_leak=1 || true
curl -sS http://127.0.0.1:5080/api/state -o "$ART/state-before-cleanup.json" 2>&1 || true
run_completed=0
if [ -s "$ART/state-final.json" ] \
   && [ "$(jq -r '.run' "$ART/state-final.json")" = "Completed" ]; then
  run_completed=1
fi
```

**Self-stop и compose down.**

```bash
set -euo pipefail
stop_code=$(curl -sS -X POST http://127.0.0.1:5080/api/stop -o "$ART/stop.json" \
  -w '%{http_code}' 2>/dev/null || echo 000)
printf '%s' "$stop_code" > "$ART/stop-code.txt"
st="skipped"

if [ "$stop_code" = "200" ]; then
  for i in $(seq 1 15); do
    st=$(docker inspect -f '{{.State.Running}}' startup-panel 2>/dev/null || echo missing)
    [ "$st" = "false" ] && break
    sleep 2
  done
  docker inspect -f '{{.Name}} {{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' \
    adminpanel > "$ART/contour-after-stop.txt" 2>&1 || true
  docker inspect -f '{{.Name}} {{.State.Status}}' \
    etcd-node-1 etcd-node-2 etcd-node-3 >> "$ART/contour-after-stop.txt" 2>&1 || true
fi

docker compose -f deploy/startup-panel/docker-compose.yml down --remove-orphans \
  > "$ART/compose-down.log" 2>&1 || true
docker network rm startup-panel_default >> "$ART/cleanup.log" 2>&1 || true
```

**Own-only guard и удаление контура.**

```bash
set -euo pipefail
for c in adminpanel etcd-node-1 etcd-node-2 etcd-node-3; do
  if docker inspect "$c" >/dev/null 2>&1; then
    docker inspect -f '{{range $k,$v := .NetworkSettings.Networks}}{{$k}}{{"\n"}}{{end}}' "$c" \
      | grep -x "$NET" >/dev/null || { echo "STOP: $c не принадлежит сети $NET"; exit 1; }
  fi
done

docker rm -f adminpanel etcd-node-1 etcd-node-2 etcd-node-3 >> "$ART/cleanup.log" 2>&1 || true
docker rm -f etcd-seed >> "$ART/cleanup.log" 2>&1 || true
docker volume rm etcd-node-1-data etcd-node-1-snapshots \
  etcd-node-2-data etcd-node-2-snapshots \
  etcd-node-3-data etcd-node-3-snapshots >> "$ART/cleanup.log" 2>&1 || true
docker volume rm etcd-seed-data etcd-seed-snapshots >> "$ART/cleanup.log" 2>&1 || true
docker network rm "$NET" >> "$ART/cleanup.log" 2>&1 || true
```

**Ассерт чистоты.**

```bash
set -euo pipefail
{
  docker ps -a --format '{{.Names}}' | grep -E '^(startup-panel|adminpanel|etcd-seed|etcd-node-)' || true
  docker volume ls --format '{{.Name}}' | grep -E '^(etcd-node-|etcd-seed)' || true
  docker network ls --format '{{.Name}}' | grep -Fx "$NET" || true
  docker network ls --format '{{.Name}}' | grep -Fx 'startup-panel_default' || true
} > "$ART/clean-assert.txt" 2>&1
test ! -s "$ART/clean-assert.txt"
if [ "$run_completed" = "1" ]; then
  test "$stop_code" = "200"
  test "${st:-skipped}" = "false" || test "$st" = "missing"
  grep -qx '/adminpanel running healthy' "$ART/contour-after-stop.txt"
  for k in 1 2 3; do
    grep -q "^/etcd-node-$k running" "$ART/contour-after-stop.txt"
  done
fi
test "$password_leak" = "0"
test "$key_leak" = "0"

if command -v lsof >/dev/null 2>&1; then
  for i in $(seq 1 6); do
    { lsof -nP -iTCP:5080 -sTCP:LISTEN; lsof -nP -iTCP:7080 -sTCP:LISTEN; } \
      > "$ART/ports-after.txt" 2>&1 || true
    [ ! -s "$ART/ports-after.txt" ] && break
    sleep 5
  done
else
  for i in $(seq 1 6); do
    ss -ltn 2>/dev/null | grep -E ':(5080|7080)[[:space:]]' > "$ART/ports-after.txt" 2>&1 || true
    [ ! -s "$ART/ports-after.txt" ] && break
    sleep 5
  done
fi
test ! -s "$ART/ports-after.txt"
```

**Ожидание.** При `run=Completed`: `stop` — 200, контейнер панели остановлен,
а контур ЖИВ (`adminpanel` — `running healthy`, все три `etcd-node-*` —
`running`). При `run=Failed` положительные проверки «Стоп — только панель» не
выполняются (оркестратор уже мог удалить контур): проверяются только
телеметрия, self-stop и отсутствие остатков. В обоих случаях `compose down` —
код 0; после удаления нет ни одного объекта прогона (контейнеры/тома/сеть),
порты 5080/7080 свободны. Если зачистка упала — остатки перечислены в отчёте
точными именами; `docker network prune` без отдельного решения не выполняется.

**Логи.** `ps-before-cleanup.txt`, `inspect-contour.txt`,
`network-before-cleanup.json`, `logs-*.log`, `compose-down.log`,
`contour-after-stop.txt`, `cleanup.log`, `clean-assert.txt`, `ports-after.txt`.

### T16. Повторный старт нового контура из импортированного ZIP (§7.3.6)

**Цель.** После успешной зачистки первого контура (T15) доказать, что ZIP,
экспортированный в T14, поднимает НОВЫЙ контур: импорт в новый запуск
старт-панели → «Старт» → `Completed` → docker-факты → own-only зачистка.
Зачистка второго контура выполняется при любом исходе его старта.

**Предусловие.** T15 завершён: контура и старт-панели нет, `$NET` свободна,
`$ART/export.zip` существует и имеет `chmod 600`.

**Шаги и команды.**

1. Новый запуск старт-панели и импорт архива:

```bash
set -euo pipefail
docker compose -f deploy/startup-panel/docker-compose.yml up -d > "$ART/second-compose-up.log" 2>&1
for i in $(seq 1 6); do
  curl -fsS http://127.0.0.1:5080/api/state -o "$ART/second-state-initial.json" && break
  sleep 5
done
test -s "$ART/second-state-initial.json"

curl -sS -o "$ART/second-import.json" -w '%{http_code}' \
  -F "file=@$ART/export.zip" http://127.0.0.1:5080/api/import \
  > "$ART/second-import-code.txt"
test "$(cat "$ART/second-import-code.txt")" = "200"
chmod 600 "$ART/second-import.json"

curl -sS http://127.0.0.1:5080/api/startup -o "$ART/second-startup.json"
chmod 600 "$ART/second-startup.json"
jq -e --arg net "$NET" --arg pw "$(cat "$ART/password")" \
  '.network==$net and .nodeCount==3 and .tlsMode=="Import" and .password==$pw' \
  "$ART/second-startup.json" > "$ART/second-import-params-check.txt"
```

2. Старт нового контура (имя сети — то же свободное `$NET`; импорт
   восстановил его из ZIP):

```bash
set -euo pipefail
curl -sS -X POST http://127.0.0.1:5080/api/start \
  -o "$ART/second-start.json" -w '%{http_code}' > "$ART/second-start-code.txt"
test "$(cat "$ART/second-start-code.txt")" = "202"

started=$(date +%s); last_phase=$started; run=""
for i in $(seq 1 240); do
  curl -sS http://127.0.0.1:5080/api/state -o "$ART/second-state-$i.json"
  run=$(jq -r '.run' "$ART/second-state-$i.json")
  now=$(date +%s)
  if [ $((now - last_phase)) -ge 60 ]; then
    last_ok=$(jq -r '[.steps[]|select(.state=="Ok")][-1].id // "-"' "$ART/second-state-$i.json")
    echo "[PHASE] second-start: run=$run elapsed=$((now-started))s last-ok=$last_ok" \
      | tee -a "$ART/commands.log"
    for c in startup-panel etcd-seed adminpanel etcd-node-1 etcd-node-2 etcd-node-3; do
      docker logs "$c" > "$ART/second-phase-$c.log" 2>&1 || true
    done
    last_phase=$now
  fi
  case "$run" in
    Completed|Failed) break ;;
  esac
  sleep 5
done
cp "$ART/second-state-$i.json" "$ART/second-state-final.json"
[ "$run" = "Completed" ] \
  || { echo "FAIL: second start run=$run"; exit 1; }

jq -e '
  .run=="Completed" and
  ([.steps[].state] | all(.=="Ok")) and
  ([.steps[].id] == ["docker-check","already-running","cleanup-repeat","network",
    "tls-settings","seed-create","etcd-init","managed-nodes","panel-ready",
    "seed-exit","seed-remove","verify"])
' "$ART/second-state-final.json" > "$ART/second-state-check.txt"
```

3. Docker-факты нового контура:

```bash
set -euo pipefail
docker network inspect "$NET" --format '{{len .Containers}}' > "$ART/second-network-containers.txt"
test "$(cat "$ART/second-network-containers.txt")" = "4"
docker ps --filter "network=$NET" --format '{{.Names}}' | sort > "$ART/second-contour-names.txt"
printf '%s\n' adminpanel etcd-node-1 etcd-node-2 etcd-node-3 | sort > "$ART/second-expected-names.txt"
diff -u "$ART/second-expected-names.txt" "$ART/second-contour-names.txt"
docker inspect adminpanel --format '{{.State.Status}} {{.State.Health.Status}}' \
  > "$ART/second-adminpanel-state.txt"
test "$(cat "$ART/second-adminpanel-state.txt")" = "running healthy"
docker port adminpanel 8080/tcp | grep -x '0.0.0.0:7080' >/dev/null
docker ps -a --format '{{.Names}}' | grep -x 'etcd-seed' >/dev/null \
  && { echo "FAIL: seed остался"; exit 1; } || true
curl -k -sS -o /dev/null -w '%{http_code}' "https://$HOST_ADDR:7080/api/healthz" \
  > "$ART/second-healthz-code.txt"
test "$(cat "$ART/second-healthz-code.txt")" = "200"
```

4. Телеметрия и own-only зачистка второго контура:

```bash
set -euo pipefail
docker ps -a --format '{{.Names}}\t{{.Status}}' > "$ART/second-ps-before-cleanup.txt"
docker network inspect "$NET" > "$ART/second-network-before-cleanup.json" 2>&1 || true
docker volume ls --format '{{.Name}}' > "$ART/second-volumes-before-cleanup.txt" 2>&1 || true
for c in adminpanel etcd-node-1 etcd-node-2 etcd-node-3 startup-panel; do
  docker logs "$c" > "$ART/second-logs-$c.log" 2>&1 || true
done
second_password_leak=0; second_key_leak=0
grep -R -l -F -- "$(cat "$ART/password")" "$ART"/second-logs-*.log && second_password_leak=1 || true
grep -R -l -- 'BEGIN .*PRIVATE KEY' "$ART"/second-logs-*.log && second_key_leak=1 || true
second_run_completed=0
if [ -s "$ART/second-state-final.json" ] \
   && [ "$(jq -r '.run' "$ART/second-state-final.json")" = "Completed" ]; then
  second_run_completed=1
fi

second_stop_code=$(curl -sS -X POST http://127.0.0.1:5080/api/stop \
  -o "$ART/second-stop.json" -w '%{http_code}' 2>/dev/null || echo 000)
printf '%s' "$second_stop_code" > "$ART/second-stop-code.txt"
st="skipped"

if [ "$second_stop_code" = "200" ]; then
  for i in $(seq 1 15); do
    st=$(docker inspect -f '{{.State.Running}}' startup-panel 2>/dev/null || echo missing)
    [ "$st" = "false" ] && break
    sleep 2
  done
  docker inspect -f '{{.Name}} {{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' \
    adminpanel > "$ART/second-contour-after-stop.txt" 2>&1 || true
  docker inspect -f '{{.Name}} {{.State.Status}}' \
    etcd-node-1 etcd-node-2 etcd-node-3 >> "$ART/second-contour-after-stop.txt" 2>&1 || true
fi

docker compose -f deploy/startup-panel/docker-compose.yml down --remove-orphans \
  > "$ART/second-compose-down.log" 2>&1 || true
docker network rm startup-panel_default >> "$ART/second-cleanup.log" 2>&1 || true

for c in adminpanel etcd-node-1 etcd-node-2 etcd-node-3; do
  if docker inspect "$c" >/dev/null 2>&1; then
    docker inspect -f '{{range $k,$v := .NetworkSettings.Networks}}{{$k}}{{"\n"}}{{end}}' "$c" \
      | grep -x "$NET" >/dev/null \
      || { echo "STOP: $c не принадлежит сети $NET"; exit 1; }
  fi
done
docker rm -f adminpanel etcd-node-1 etcd-node-2 etcd-node-3 >> "$ART/second-cleanup.log" 2>&1 || true
docker rm -f etcd-seed >> "$ART/second-cleanup.log" 2>&1 || true
docker volume rm etcd-node-1-data etcd-node-1-snapshots \
  etcd-node-2-data etcd-node-2-snapshots \
  etcd-node-3-data etcd-node-3-snapshots >> "$ART/second-cleanup.log" 2>&1 || true
docker volume rm etcd-seed-data etcd-seed-snapshots >> "$ART/second-cleanup.log" 2>&1 || true
docker network rm "$NET" >> "$ART/second-cleanup.log" 2>&1 || true

{
  docker ps -a --format '{{.Names}}' | grep -E '^(startup-panel|adminpanel|etcd-node-|etcd-seed)' || true
  docker volume ls --format '{{.Name}}' | grep -E '^(etcd-node-|etcd-seed)' || true
  docker network ls --format '{{.Name}}' | grep -Fx "$NET" || true
  docker network ls --format '{{.Name}}' | grep -Fx 'startup-panel_default' || true
} > "$ART/second-clean-assert.txt" 2>&1
test ! -s "$ART/second-clean-assert.txt"
if [ "$second_run_completed" = "1" ]; then
  test "$second_stop_code" = "200"
  test "${st:-skipped}" = "false" || test "$st" = "missing"
  grep -qx '/adminpanel running healthy' "$ART/second-contour-after-stop.txt"
  for k in 1 2 3; do
    grep -q "^/etcd-node-$k running" "$ART/second-contour-after-stop.txt"
  done
fi
test "$second_password_leak" = "0"
test "$second_key_leak" = "0"
```

**Ожидание.** Импорт — 200 и `tlsMode=Import`; старт — 202 и `Completed`
(12/12 `Ok`); новый контур на `$NET`: 3 узла, `adminpanel` Running+healthy,
seed удалён, `/api/healthz` — 200; при `Completed` self-stop останавливает
только панель, а контур остаётся жив; при `Failed` положительные проверки
«Стоп — только панель» не выполняются (оркестратор уже мог удалить контур),
проверяются только телеметрия, self-stop и отсутствие остатков; после
зачистки нет контейнеров/томов/сети прогона.
Провал импорта или старта — не продолжать шаги 2–3, сразу выполнить шаг 4
(телеметрия и зачистка), затем отчёт.

**Логи.** `second-*`.

### T17. Документация: README, AGENTS, roadmap

**Цель.** Описать текущее состояние и штатные операции без дублей канона и
истории.

**T17.1. `README.md`.** Обновить:

1. Вступление — текущее состояние включает EtcdNode, StartupPanel и
   AdminPanel (ссылки на `arch/README.md`, `arch/adminpanel/README.md`).
2. Структура репозитория — добавить `src/DataCluster.AdminPanel.Api`,
   `src/DataCluster.AdminPanel.Core`, `src/DataCluster.AdminPanel.Etcd`,
   `frontend/`, `docker/adminpanel/`.
3. Сборка и тесты — Release-сборка; команда всех 7 юнит-серий циклом;
   `DataCluster.E2ePrepare` (три локальных образа: etcdnode, startup-panel,
   adminpanel + probe-образ etcd); две интеграционные серии; SPA-серия.
4. Панель старта — 12 шагов; поле пароля; оба образа контура; после старта
   панель поднимает `adminpanel`; повторный «Старт» — «уже запущено»;
   ремонт панели при живых узлах; `GET /api/export` — `settings.json` с
   паролем и 6 файлов `tls/` (включая `ca.key`); импорт ZIP и повторный
   старт нового контура из него.
5. Новый раздел «Админ-панель» — контейнер `adminpanel` управляется
   EtcdNode, отдельного compose нет; доступ `https://<docker-host>:7080`
   (самоподписанный серт: `curl -k`/предупреждение браузера), вход — пароль
   из формы старта; страницы Обзор/etcd/Воркеры/Алерты; мутации «Поддерживать
   N», рестарт узла, effective-config; проверка сертов read-only; правка
   `/settings/**` из панели не входит (roadmap `t04-adminpanel-settings`).
6. Зачистка и предупреждение: приёмка/старт — только на выделенном
   docker-хосте; перед стартом операционно убедиться, что на хосте нет чужих
   `etcd-node-*`/`etcd-seed*`, `adminpanel`, `startup-panel` (cleanup-repeat
   удаляет ВСЕ объекты по префиксам). `POST /api/stop` останавливает ТОЛЬКО
   панель; `docker compose … down` убирает панель и её сеть; контур удаляется
   отдельной own-only зачисткой: `docker rm -f adminpanel etcd-node-1
   etcd-node-2 etcd-node-3`, `docker volume rm
   etcd-node-{1..3}-{data,snapshots}`, `docker network rm <сеть>`.
7. Ссылки — только на `arch/**`; формулы хэша, таблицы ключей и перечни
   состояний не пересказывать.

Штатные команды раздела (пример для README, приёмкой не исполняется; пароль —
вводимое значение):

```bash
docker compose -f deploy/startup-panel/docker-compose.yml up -d
curl -X PUT -H 'Content-Type: application/json' \
  -d '{"network":"datacluster-contour-<guid>","nodeCount":3,
       "password":"<пароль>","tlsMode":"Generate"}' \
  http://127.0.0.1:5080/api/startup
curl -X POST http://127.0.0.1:5080/api/start
# после Completed: https://<docker-host>:7080 (вход по введённому паролю)
```

**T17.2. `AGENTS.md`.** Точечно обновить раздел про панель:

1. Панель старта: prepare собирает три образа; проверяются
   `datacluster/etcdnode:dev` и `datacluster/adminpanel:dev`; приёмка —
   Release → юнит-серии → prepare → интеграционные серии → приёмочный прогон;
   артефакты — каталог `/tmp/datacluster-stage5-<guid>/`, журнал
   `commands.log`.
2. Добавить только операционные правила админ-панели: `adminpanel` —
   управляемый сервис EtcdNode, docker-only, отдельного compose нет;
   self-stop и ремонт при живых узлах — штатные операции старт-панели.
   Детали HTTPS/auth/сертов/контракта не пересказывать — ссылка на
   `arch/adminpanel/README.md`.

Исполнительский шаг (не содержимое `AGENTS.md`): перед коммитом показать лиду
точный diff `AGENTS.md` (правка — по прямому указанию заказчика в задании
этапа).

**T17.3. `arch/roadmap/infrastructure.md`.** Проверить и привести к
текущему состоянию:

1. Удалить `t03-adminpanel-public-port`: публикация `0.0.0.0:7080` уже
   поставлена этой задачей; по правилам roadmap реализованный пункт удаляется
   тем же коммитом.
2. Оставить `t04-adminpanel-settings` без изменения смысла; формулировку
   «почему отложено» перевести в текущее состояние: админ-панель etcd-only,
   управление `/settings/**` из неё не входит; настройки пишет seed.
3. `t01`, `t02` не трогать; новых пунктов без спеки не добавлять.

**Проверки документации.**

```bash
set -euo pipefail
grep -R -n -E '11 шагов|11 steps|stage3|этап 3|этап 4' README.md AGENTS.md arch/roadmap \
  > "$ART/docs-history.txt" 2>&1 || true
test ! -s "$ART/docs-history.txt"

grep -R -n '5050' README.md AGENTS.md > "$ART/docs-5050.txt" 2>&1 || true
test ! -s "$ART/docs-5050.txt"

grep -R -n 't03-adminpanel-public-port' arch/roadmap > "$ART/docs-t03.txt" 2>&1 || true
test ! -s "$ART/docs-t03.txt"

grep -q 't04-adminpanel-settings' arch/roadmap/infrastructure.md

grep -n -E '7080|5080' README.md AGENTS.md > "$ART/docs-ports.txt"
grep -q '7080' "$ART/docs-ports.txt"
grep -q '5080' "$ART/docs-ports.txt"

git diff --name-only -- README.md AGENTS.md arch/roadmap/infrastructure.md \
  > "$ART/docs-files.txt" 2>&1
```

**Ожидание.** Нет исторических пассажей и упоминаний 11 шагов/5050/`t03`;
`t04` на месте; в README/AGENTS есть 7080 и 5080; изменены только три
документа. Дублирование канона (таблицы ключей, формулы, перечни состояний)
в README/AGENTS отсутствует — только ссылки и штатные команды.

**Логи.** `docs-history.txt`, `docs-5050.txt`, `docs-t03.txt`,
`docs-ports.txt`, `docs-files.txt`.

### T18. Финальные гейты, отчёт, коммиты

**Цель.** Доказать, что после T19 приёмка не изменила код/канон, все серии
зелёные, приёмка пройдена, docker чист, документы согласованы; оформить
отчёт.

**T18.1. Отчёт (черновик) до гейта объёма.**

Создать `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/report.md`
с разделами:

1. Дата, коммит, ветка, docker host/version/arch, `$ART`.
2. Таблица гейтов: Release, 7 юнит-серий, SPA, prepare, 2 интеграционные
   серии — результат, лог, число passed/failed/skipped.
3. Чек-лист §7.3.1–§7.3.9 с результатом и файлом-доказательством, включая
   повторный старт нового контура из ZIP (T16).
4. Факты обоих контуров: сеть, имена, ID узлов/панели, публикация, серты,
   member list, алерты.
5. Найденные дефекты: перечень (симптом, воспроизведение, логи, важность,
   решение «не исправлялось на этапе 5») либо строка «дефектов не найдено».
6. Чистота docker: команды ассерта и пустой вывод.
7. Непроверенное/ограничения (например, доступ из другой машины не
   проверялся, если на хосте нет внешнего клиента).

Отчёт создаётся ДО гейта объёма, чтобы `scope-all` видел его; результаты
T18.2–T18.3 вписываются в разделы 2 и 6 после их выполнения.

**T18.2. Гейт объёма по рабочему дереву.**

```bash
set -euo pipefail
BaseCommit=$(cat "$ART/commit.txt")
test -n "$BaseCommit"
git status --short -uall > "$ART/scope-status.txt" 2>&1

{
  git diff --name-only "$BaseCommit" -- src docker deploy frontend
  git ls-files --others --exclude-standard -- src docker deploy frontend
} | sort -u > "$ART/scope-code.txt"
test ! -s "$ART/scope-code.txt"

{
  git diff --name-only "$BaseCommit" -- arch
  git ls-files --others --exclude-standard -- arch
} | awk '!/^arch\/roadmap\//' | sort -u > "$ART/scope-canon.txt"
test ! -s "$ART/scope-canon.txt"

{
  git diff --name-only "$BaseCommit" --
  git ls-files --others --exclude-standard
} | sort -u > "$ART/scope-all.txt"

while IFS= read -r f; do
  case "$f" in
    README.md|AGENTS.md|arch/roadmap/infrastructure.md) ;;
    docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/plan.md) ;;
    docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/report.md) ;;
    docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/review.md) ;;
    docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/review-fixes.md) ;;
    *) echo "unexpected path: $f"; exit 1 ;;
  esac
done < "$ART/scope-all.txt"

for f in README.md AGENTS.md arch/roadmap/infrastructure.md \
         docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/report.md; do
  grep -qx "$f" "$ART/scope-all.txt"
done

git status --short -uall -- src/DataCluster.AdminPanel.Api/wwwroot \
  > "$ART/scope-wwwroot.txt" 2>&1
test ! -s "$ART/scope-wwwroot.txt"
```

**Ожидание.** `scope-code.txt`, `scope-canon.txt` и `scope-wwwroot.txt` пусты;
`scope-all.txt` содержит только разрешённые пути (`README.md`, `AGENTS.md`,
`arch/roadmap/infrastructure.md`,
`stage-5/{plan,report,review,review-fixes}.md`), причём
`README.md`, `AGENTS.md`, `arch/roadmap/infrastructure.md` и `report.md`
обязательны. Гейт видит и незакоммиченные правки (`git diff` без `..HEAD`), и
untracked-файлы (`git ls-files --others`).

**T18.3. Проверка зелёных серий по логам.**

```bash
set -euo pipefail
for f in "$ART"/unit-*.log "$ART"/integration-*.log; do
  grep -E 'Failed:[[:space:]]+0' "$f" >/dev/null || { echo "FAILED: $f"; exit 1; }
  grep -E 'Skipped:[[:space:]]+0' "$f" >/dev/null || { echo "SKIP? $f"; exit 1; }
done
grep -E 'Build succeeded' "$ART/build.log" >/dev/null
grep -E '\[PHASE\] e2e-prepare: done' "$ART/prepare.log" >/dev/null
test -s "$ART/frontend.log"
if grep -E 'FAIL |error TS[0-9]+' "$ART/frontend.log"; then
  echo "FAIL: frontend log содержит ошибки"; exit 1
fi
```

**T18.4. Финализация отчёта и повторный гейт.**

Вписать в `report.md` результаты T18.2–T18.3 и вывод ассертов чистоты; после
записи повторно выполнить T18.2 (`report.md` — разрешённый путь) и убедиться,
что `scope-code.txt`/`scope-canon.txt`/`scope-wwwroot.txt` по-прежнему пусты,
а `scope-all.txt` содержит только разрешённые пути.

**Коммиты (после приёмки и одобрения лида):**

1. `Этап 5: план приёмки и документации` — `stage-5/plan.md` (коммитит лид
   после ревью плана).
2. `Этап 5: T19 — managed env merge before validation` — `Options.cs`,
   `SettingsFromEtcdTests.cs`, `FakeEtcdGateway.cs`, `stage-5/plan.md`
   (коммитится ДО T1).
3. `Этап 5: приёмка — отчёт` — `stage-5/report.md`.
4. `Этап 5: документация — README/AGENTS/roadmap` — `README.md`,
   `AGENTS.md`, `arch/roadmap/infrastructure.md`.
5. `Этап 5: правки код-ревью N32–N39` — `Options.cs`,
   `SettingsFromEtcdTests.cs`, `SnapshotExporterTests.cs`, `README.md`,
   `AGENTS.md`, `stage-5/{plan,report,review-fixes}.md`.

Пуш и мерж — только по отдельному требованию лида.

### T19. Исправление порядка загрузки конфигурации managed-узла (дефект приёмки)

**Выполняется ПЕРЕД T1.** Основание — дефект живой приёмки:
`/tmp/datacluster-stage5-5f85dc10dec141b79c5c45102890bea5/defect.md`
(логи `defect-logs-etcd-node-{1,2,3}.log`,
`defect-api-workers.json`, `state-final.json`).

**Симптом.** `etcd-node-1..3` crash-loop с
`InvalidOperationException: ETCDNODE_DOCKER__*: invalid topology` (129/119/112
повторов в логах); старт-панель при этом получает `Completed` (12/12 `Ok`),
но `/api/workers.instances` пуст, `/api/overview.workers` пуст, активен
`worker-api-unreachable`. T10–T11 не проходят.

**Причина.** `EtcdNodeEnv.LoadAsync` вызывает env-only `Load` → `EnsureValid`
ДО чтения/merge `/settings/**`. Env агента managed-узла — только
`ETCDNODE_ROLE=managed` (`RenderManagedEnv`); `ETCD_ARGS` — флаги
etcd-процесса (добавляет `EtcdNodeSpecBuilder`); топология и конфигурация
агента — `/settings/**`. Топология в env пустая, поэтому `EnsureValid` падает
до etcd. Юнит
`LoadAsync_ManagedReadsEtcd_SeedUsesEnvOnly` подсовывает богатый env и дефект
не ловит.

**Файлы.**

- `src/DataCluster.EtcdNode.App/Options.cs` — разделить `Load` на
  `LoadRaw` (без `EnsureValid`) и `Load` (raw + `EnsureValid`); изменить
  порядок в `LoadAsync`;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs` —
  регрессионные юниты;
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` —
  счётчик `RangeCalls` (тестовая инфраструктура, добавляется в красной фазе).

**Красная фаза.** Сначала добавить тестовую инфраструктуру, чтобы тесты
КОМПИЛИРОВАЛИСЬ на текущем коде: в `FakeEtcdGateway` — `public int
RangeCalls` и инкремент в `RangeAsync` (`FailRangeRemaining` не вводится:
тест ожидания снят по N28). Затем добавить тесты:

1. `LoadAsync_ManagedMinimalEnv_MergesEtcdBeforeValidation`: env — только
   `ETCDNODE_ROLE=managed`; gateway отдаёт валидные
   `/settings/docker/hosts/0/{name,endpoint}` и `/settings/docker/network`;
   остальные значения — дефолты `LoadRaw` (валидны). Ожидание — успешная
   загрузка, `ConfigSource=etcd`, `RangeCalls==1`.
2. `LoadAsync_ManagedMinimalEnv_InvalidMergedSettingsFailsAfterRange`: env —
   только роль; gateway отдаёт валидную топологию, но невалидный
   `ETCDNODE_THRESHOLDS__NODE_BOOT_SEC`/retention. Ожидание — исключение
   `invalid thresholds`/`invalid intervals` и `RangeCalls==1`; если
   `EnsureValid` вызван до merge, будет `invalid topology` и `RangeCalls==0`.
3. `LoadAsync_SeedUsesEnvOnly_NoRange`: seed с полным env; ожидание —
   `ConfigSource=env-fallback`, `RangeCalls==0`; существующий тест
   `LoadAsync_ManagedReadsEtcd_SeedUsesEnvOnly` разделить/обновить:
   managed-часть — с минимальным env, seed-часть — с полным.

Команда красной фазы:

```bash
set -euo pipefail
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo \
  > "$ART/t19-build-red.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests \
  -c Release --no-build --nologo \
  --filter "FullyQualifiedName~SettingsFromEtcdTests" \
  > "$ART/t19-unit-red.log" 2>&1
```

Ожидание красной фазы: сборка УСПЕШНА (поля фейка уже есть); managed-тесты
1–2 и обновлённая managed-часть падают по поведению — `invalid topology` при
`RangeCalls==0`; seed-тест 3 проходит. Логи — в `$ART/t19-unit-red.log`.

**Зелёная фаза.**

1. В `Options.cs` ввести `private static EtcdNodeOptions LoadRaw(
   Func<string,string?> getenv, string? s3CaPemPath)` — ровно текущий разбор
   env без `EnsureValid`; `Load` = `var o = LoadRaw(...);
   EtcdNodeStartupChecks.EnsureValid(o); return o;`.
2. `LoadAsync`:
   - `insecure` (WAF) и `seed` — `Load` (env-only, с валидацией), как сейчас;
   - `external` — без изменения поведения: `Load` (env-валидация) →
     range/merge → `EnsureValid(merged)`;
   - `managed` — `LoadRaw` (без `EnsureValid`), ОДИН `RangeAsync`, затем
     merge `/settings/**`, fail-fast watchdog-гарда и `EnsureValid(merged)`;
     при отказе Range —
     прежний fail-fast с сообщением `local etcd must be up before the agent
     reads /settings/**` (supervisord перезапустит агента).
3. Никакого retry/ожидания/`delay` нет: меняется только порядок
   env-разбора и etcd-merge для managed; seed/external/stand не меняются.
4. После успешного Range — существующий `Merge`, проверка результата
   `WatchdogGuard` с fail-fast (сообщение `invalid watchdog`), затем
   `EnsureValid(merged)`; при ошибке merge/валидации — fail-fast.

**Проверка зелёной фазы.**

```bash
set -euo pipefail
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo \
  > "$ART/t19-build-green.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests \
  -c Release --no-build --nologo \
  > "$ART/t19-unit-green.log" 2>&1
```

Ожидание: все `SettingsFromEtcdTests` passed, 0 failed, 0 skipped; тесты 1–2
зелёные; seed-тест подтверждает `RangeCalls==0`.

**Гейты T19 (до повторной приёмки).**

```bash
set -euo pipefail
docker image inspect owns3:dev >/dev/null 2>&1 \
  || { echo "owns3:dev отсутствует — соберите его в ../OwnS3 (deploy/build-image.sh)"; exit 1; }
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release \
  > "$ART/t19-prepare.log" 2>&1
git status --short src/DataCluster.AdminPanel.Api/wwwroot \
  > "$ART/t19-wwwroot-status.txt" 2>&1 || true
if ! git diff --quiet -- src/DataCluster.AdminPanel.Api/wwwroot/index.html; then
  git checkout -- src/DataCluster.AdminPanel.Api/wwwroot/index.html
fi
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests \
  -c Release --no-build --nologo > "$ART/t19-integration-etcdnode.log" 2>&1
```

Ожидание: prepare — `[PHASE] e2e-prepare: done`; интеграция EtcdNode —
`Failed: 0`, `Skipped: 0`, own-only чистота; `wwwroot/index.html` восстановлен
до T1 (статус — `t19-wwwroot-status.txt`). Перед prepare проверено наличие
`owns3:dev` (иначе fail-fast с подсказкой `../OwnS3`).

**Коммит.** `Этап 5: T19 — managed env merge before validation` —
`Options.cs`, `SettingsFromEtcdTests.cs`, `FakeEtcdGateway.cs`, `plan.md`.
После коммита — T1 (фиксирует новый HEAD как базу приёмки) и полная
приёмка T1–T18 повторно.

### Правки по код-ревью N32–N38

Основание — `stage-5/review.md` (ревью кода, первое): 7 открытых пунктов.
Полный повторный приёмочный прогон T1–T18 в этой серии правок не
выполняется: он идёт после коммита правок и повторного ревью.

**Файлы и правки.**

- N32 — `src/DataCluster.EtcdNode.App/Options.cs`: в managed/external пути
  после merge проверять результат watchdog-гарда и падать fail-fast с
  сообщением `invalid watchdog`; `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs`:
  red/green регрессионный тест
  `LoadAsync_ManagedMinimalEnv_InvalidWatchdogFailsAfterRange` (минимальный
  managed-env, валидная топология, невалидный watchdog, `RangeCalls == 1`,
  исключение).
- N33/N34/N35 — `stage-5/report.md`: T19 — продуктовый дефект, найденный
  живой приёмкой и исправленный в `Options.cs`; seed — env-only, external —
  env-валидация + merge `/settings/**`; результаты прогона относятся к
  рабочему дереву (`b31bed8` + незакоммиченный T19) и помечены
  предварительными; финальный прогон на коммите ещё предстоит.
- N35/N38 — `src/DataCluster.EtcdNode.App/Options.cs`: комментарии о
  managed-env: env агента — только `ETCDNODE_ROLE`; `ETCD_ARGS` — флаги
  etcd-процесса (добавляет `EtcdNodeSpecBuilder`); топология и конфигурация
  агента — `/settings/**`; seed/WAF-stand — env-only, external —
  env-валидация и merge `/settings/**`.
- N36 — `AGENTS.md`: нейтральный путь артефактов
  `/tmp/datacluster-<run>-<guid>/`.
- N37 — `README.md`: пример зачистки циклом по фактическому N (1..7).
- N38 — `stage-5/plan.md` (этот раздел и T19) и
  `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs`:
  та же формулировка про env агента и `ETCD_ARGS`.

**Гейты.**

```bash
docker image inspect owns3:dev
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo
```

Сборка и тесты — отдельными командами, тесты — только `--no-build`; полные
логи — `/tmp/datacluster-stage5-reviewfix-<guid>/`. Полный приёмочный прогон
T1–T18 не запускается.

Результаты прогонов и падение вне области правок —
`docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/review-fixes.md`.

### Правки по ревью N39: нестабильный интеграционный тест

Основание — TESTS.md §5: нестабильный тест фиксируется в плане отдельным
пунктом до ревью; правка устраняет причину и не ослабляет проверку продукта.
Меняется только тест; продуктовый код и бюджеты не меняются.

**N39 [Средняя] — `SnapshotExporterTests.TransientTarget_FailedThenCatchUp`
нестабилен: гонка общего `/etcd/snapshots` с живым агентом.**

- **Где:** `SnapshotExporterTests` — кейс
  `TransientTarget_FailedThenCatchUp`, решающий ассерт —
  `value.State.Should().Be("OK")`.
- **Состояние:** ветка `feat-datacluster-adminpanel`, коммит
  `4a1a94f209af101fe9508b6ae2434f490a13b483` + незакоммиченные правки
  N32–N38.
- **Команда фактического падения** — полная интеграционная серия; сборка и
  тесты отдельными командами, тесты — только с `--no-build`:

  ```bash
  DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
  DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo \
    > integration-etcdnode.log 2>&1
  ```

  Целевой повтор — только для локальной отладки и только по согласию лида;
  решающим гейтом он не является:

  ```bash
  DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo \
    --filter "FullyQualifiedName~SnapshotExporterTests.TransientTarget_FailedThenCatchUp"
  ```

- **Текст ошибки:**

  ```
  Expected value.State to be "OK" with a length of 2, but "FAILED" has a length of 6, differs near "FAI" (index 0).
  ```

  Стек — кейс `TransientTarget_FailedThenCatchUp`, ассерт
  `value.State.Should().Be("OK")`; серия —
  `Failed: 1, Passed: 54, Skipped: 0, Total: 55` (6 m 17 s). Тот же тест в
  предыдущей приёмке прошёл: `prior-integration-etcdnode-pass.log` —
  `Failed: 0, Passed: 55, Skipped: 0, Total: 55`. Нестабильность
  подтверждена.
- **Причина:** кейс делит статус-ключ `/etcd/snapshots` и bucket с ЖИВЫМ
  агентом контура (комментарий класса `SnapshotExporterTests`). После
  `SeedEtcdBackupClusterBrokenEndpointsAsync()` на битую цель
  выгружаются оба — хостовой экспортёр кейса и живой агент node1. Живой
  агент пишет свой `FAILED` в общий ключ вне бюджета попытки
  (`SnapshotExporter.FailAsync`), и эта запись не упорядочена
  с записью `OK` от `CatchUpAsync` кейса. После восстановления цели
  (`SeedEtcdBackupClusterAsync`) и успешного `CatchUpAsync` запоздавший
  `FAILED` живого агента может лечь ПОСЛЕ `OK` доводки; немедленное чтение
  статуса тогда видит `FAILED`, хотя продукт отработал верно.
- **Доказательства:**
  - `integration-etcdnode.log` — падение
    `TransientTarget_FailedThenCatchUp [3 s]`, ассерт
    `value.State.Should().Be("OK")`, итог
    `Failed: 1, Passed: 54, Skipped: 0`.
  - `telemetry-7cc8e33e/node1.log:6189-6190` — живой агент снял слепок
    `2026-12-19T15:45:38`; `:6806-6807` — его выгрузка на битую цель упала:
    `etcd snapshot export failed: S3 pool exhausted: ... Connection refused
    (localhost:1)`; `:8532-8533` — следующий слепок агента
    `2026-12-19T15:45:45`. Финальное чтение кейса попало в окно после
    `FAILED` агента и до следующего цикла агента, поэтому общий ключ был
    `FAILED` при успешной доводке кейса.
- **Ожидаемое поведение:** после восстановления цели и успешного
  `CatchUpAsync` статус `/etcd/snapshots` в итоге становится `OK` (живой
  агент выполняет следующий успешный цикл) и остаётся `OK`; финальный
  ассерт видит `OK`. Продуктовый код менять не требуется.
- **Точечная правка теста:** после `SeedEtcdBackupClusterAsync()` и
  успешного `CatchUpAsync`, до финального чтения статуса, дождаться
  стабилизации живого лидера — bounded-поллинг статуса `OK` со строгой
  границей:
  `LastUploadedUnix > Math.Max(restoredAtUnix, failedTaken)`, где
  `restoredAtUnix` — unix-время восстановления цели, `failedTaken` — метка
  из `failedKey`. То есть принимается `OK` от слепка, снятого СТРОГО ПОСЛЕ
  восстановления и старого слепка, а не `OK` доводки старого слепка. Бюджет
  и шаг — существующие, как в `WaitLiveLeaderSettledAsync`: 30 с, 500 мс;
  helper получает необязательный параметр `afterTakenUnix` (строгая
  граница), вызов до поломки остаётся прежним. После такого `OK`
  запоздавший `FAILED` битой фазы уже записан (цикл агента
  последовательный), и финальные ассерты не гоняются с агентом.

  **Запрещено:** фиксированный `Task.Delay`, ослабление или удаление
  `value.State.Should().Be("OK")`, ретраи вместо ожидания, `skip`/
  `Ignore`. Строгие проверки `caughtUp.IsSuccess`/`caughtUp.Value`,
  ключа в S3, отсутствия `.meta.json` и SHA-256 не меняются.
- **После исправления — полный повторный прогон интеграционной серии** (не
  только целевой фильтр), на свежем Release; сборка и тесты — отдельными
  командами:

  ```bash
  DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
  DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo \
    > integration-etcdnode.log 2>&1
  ```

  Успех — `Failed: 0`, `Skipped: 0`, own-only чистота контейнеров, сетей и
  томов после серии; полные логи — в каталоге артефактов прогона.

## 4. Критерии готовности

| Критерий | Проверка | Успех |
|---|---|---|
| Release-сборка | `$ART/build.log` | код 0, `Build succeeded`, 0 ошибок |
| Юнит-серии | 7 логов `unit-*.log` | все `Passed!`, `Failed: 0`, `Skipped: 0`; скипов в коде нет |
| SPA | `$ART/frontend.log` | test/typecheck/build — код 0 |
| Prepare | `$ART/prepare.log`, `$ART/images.log` | `[PHASE] done`, 3 локальных образа + probe |
| Интеграционные серии | 2 лога | `Failed: 0`, `Skipped: 0`; own-only чисто |
| Старт контура | `$ART/state-final.json` | `Completed`, 12/12 `Ok` |
| Docker-факты | `$ART/contour-*`, `network-*` | сеть, 3 узла, adminpanel healthy, seed/тома удалены |
| HTTPS/API | `$ART/api-*.json`, `spa-codes.txt`, `panel-cert.*` | 401/204, cookie, 4 API 200, SPA-маршруты 200, member list/alarms, 9 алертов, серты валидны |
| Мутации | `$ART/*-after-restart-*`, `api-config-put.json` | N 3→3, effective-config, рестарт вернул узел |
| Повторный старт | `$ART/state-repeat-*.json` | `Completed`, «уже запущено», объекты не изменены |
| Ремонт | `$ART/state-repair-*.json` | `Completed`, панель healthy, узлы не тронуты |
| ZIP | `$ART/export-*`, `import-*` | 7 записей, пароль в `settings.json`, импорт 200 |
| Повторный старт из ZIP | `$ART/second-*` | импорт 200, `Completed`, 12/12 `Ok`, контур healthy |
| Чистота docker | `$ART/clean-assert.txt`, `$ART/second-clean-assert.txt` | пусто; порты 5080/7080 свободны |
| Документация | `$ART/docs-*`, `scope-*` | t03 удалён, t04 на месте, нет истории/дублей, код не изменён |
| Отчёт | `stage-5/report.md` | все пункты §7.3 и гейты с доказательствами |

## 5. Риски и способы обнаружения

| Риск | Последствие | Обнаружение/митигация |
|---|---|---|
| На хосте есть чужой контур/панель (`etcd-node-*`, `etcd-seed*`, `adminpanel`, `startup-panel`) | Префиксная зачистка старт-панели удалит чужое; фиксированные имена конфликтуют | T7: стоп до запуска, перечень в отчёт; чужое не удаляется |
| Порт 5080 занят (другая старт-панель/процесс) | compose не поднимется | T7: `lsof`/`ss`, стоп с перечнем |
| Порт 7080 занят (другая adminpanel/процесс) | create контейнера панели падает, старт → Failed + зачистка | T7: `lsof`/`ss` до старта; при появлении после старта — разбор `lastError` |
| Самоподписанный серт и SAN = имя docker-хоста (`docker info Name`), а доступ идёт по IP | Браузер/curl без `-k` отвергает серт | T10: доступ `curl -k` к non-loopback адресу; SAN проверяется `openssl`; это штатное поведение спеки |
| Rate-limit логина (5/60 с на IP) | Серия неверных попыток даёт 429 и маскирует проверку | T10: ровно одна неверная попытка, затем верная; при 429 — пауза окна и повтор только верной |
| Лидер EtcdNode пересоздаёт `adminpanel` раньше старт-панели | Ветвь ремонта не исполняется, detail «Контур уже запущен» | T13: `docker rm -f adminpanel` и `POST /api/start` одной командой; критерий — `Completed`, «уже запущено», панель healthy, узлы не тронуты; оба detail допустимы по канону |
| Cookie сессии недействителен после пересоздания `adminpanel` | API после ремонта отвечает 401 | T13: повторный логин тем же паролем перед проверками |
| Контур без S3-цели даёт `etcd-snapshot-export-failed`/`-stale` | Алерты выглядят как дефект | T10: алерты фиксируются; причина — отсутствие S3 в приёмочном контуре; каталог 9 правил проверяется отдельно |
| Долгий старт/рестарт (несколько минут) | Риск принять норму за зависание | T8/T11/T13/T16: поллинг 5 с, `[PHASE]` каждые 60 с, бюджет старта 1200 с (12×`nodeBootSec`); бюджеты продукта не меняются |
| Docker-health `adminpanel` с дефолтным интервалом 30 с и 3 retry долго остаётся `starting` | `panel-ready` может упереться в `nodeBootSec`=100 с | T8/T9: зафиксировать тайминги шага `panel-ready`; при таймауте — дефект в отчёт (healthcheck-бюджет), код/бюджеты на этапе 5 не менять |
| Остатки сетей/томов после интеграционных серий | Следующие серии падают на подсетях | T6: проверка `etcdn-*`, `etcds-*`, `etcdm-*`, `etcdl-*`, `datacluster-test-dcadm-*`, `dcadm-*`; T15/T16: own-only ассерт; `network prune` — только по решению лида |
| `owns3:dev` отсутствует | EtcdNode-интеграция падает | T6: fail-fast с подсказкой собрать `../OwnS3`; здесь не собирать |
| Локальный registry/NuGet/npm недоступны | Prepare/сборка/SPA-серия падают не по коду | T2/T4/T5: ошибка в лог, остановка; источник образов — `192.168.0.1:5000`, подмена на Docker Hub молча не выполняется |
| Секреты в логах (пароль, ключи, cookie) | Утечка | Payload-файлы `chmod 600`, без `set -x` вокруг секретов; проверка логов grep без печати значения |
| Дубли канона/история в документации | Блокирующее замечание ревью | T17: только ссылки и команды; grep-гейты; проверка ревьюером |

## 6. Объём и что не трогать

**Изменяемые/создаваемые файлы этапа 5:**

- `src/DataCluster.EtcdNode.App/Options.cs` — T19 (разрешено лидом);
- `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs` — T19;
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` — T19;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/SnapshotExporterTests.cs` — N39;
- `README.md`;
- `AGENTS.md`;
- `arch/roadmap/infrastructure.md`;
- `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/plan.md`;
- `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/report.md`
  (создаётся по итогам прогона).
- `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/review-fixes.md`
  (отчёт правок N32–N39).

**Не трогать:**

- `src/**` кроме трёх файлов T19 и `SnapshotExporterTests.cs` (N39),
  `docker/**`, `deploy/**`, `frontend/**` — только сборка/запуск;
- `arch/**` кроме `arch/roadmap/infrastructure.md`;
- `AGENTS.base.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`;
- численные бюджеты, пороги, таймауты, compose/Dockerfile;
- локально собираемые образы в registry; пуш/мерж без требования лида;
- `pg/**` — только чтение.

## 7. Порядок исполнения и остановки

Строго: T19 (фикс + коммит) → T1 → T2 → T3 → T4 → T5 → T6 → T7 → T8 →
T9 → T10 → T11 → T12 → T13 → T14 → T15 → T16 → T17 → T18.

- T19 выполняется и коммитится ДО T1; повторная приёмка T1–T18 идёт на
  закоммиченном T19 (база `$ART/commit.txt`).
- Провал T19 (красная фаза не воспроизвела дефект, зелёная не прошла,
  EtcdNode unit/integration красные): остановка, разбор логов; приёмка
  T1–T18 не начинается.
- Провал сборки/юнитов/SPA/prepare/интеграции: остановка до следующей
  задачи, разбор лога, причина в отчёт; код в этапе 5 не правится (кроме
  T19, разрешённого лидом).
- Провал старта (`Failed`): снять `lastError`, `state`, docker-логи/инспекты,
  выполнить T15 (первый контур) или зачистку T16 (второй контур); повтор —
  только после анализа и согласия лида.
- Провал любого шага приёмки: телеметрия и зачистка всё равно выполняются
  (T15 и/или T16), остатки перечисляются; `docker network prune` без решения
  не запускается.
- Откат документации — `git checkout -- README.md AGENTS.md
  arch/roadmap/infrastructure.md`; docker-откат не нужен, зачистка
  идемпотентна.

## 8. Что этим планом не проверено

До исполнения фактически неизвестны и проверяются задачами:

1. Фактическое наличие/свобода портов 5080/7080 и отсутствие чужих
   контейнеров на текущем хосте — T7.
2. Наличие `owns3:dev` и зеркал внешних образов — T5/T6.
3. Время полного старта/рестарта и фактическое состояние алертов без S3 —
   T8–T11, T13, T16.
4. Какая ветвь выиграет гонку ремонта (`adminpanel` восстановлена
   старт-панелью или лидером) — T13; критерий не зависит от победителя.
5. Доступ с другой физической машины: проверяется non-loopback адрес на
   docker-хосте; отдельный внешний клиент в план не входит.
6. Исправление T19 до исполнения не проверено: порядок env→etcd и fail-fast
   при отказе Range подтверждаются красной/зелёной фазами, EtcdNode
   unit/integration и повторной приёмкой T1–T18.
