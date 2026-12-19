# План этапа 5 — приёмка и документация

Дата: 2026-12-19.
Задача: «DataCluster: админ-панель etcd-контура и управляемые сервисы EtcdNode».
Спека: `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md` (§7.3, §7.4, §8 этап 5).
Ветка/worktree: `feat-datacluster-adminpanel` —
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel`.
Канон: `arch/startup-panel/01–05`, `arch/adminpanel/01–03`,
`arch/etcdnode/00-etcd-contract.md` §1, §5–§7, `arch/etcdnode/processes/e-services.md`,
`arch/etcdnode/processes/f-api-tls.md`, `arch/README.md`.

**Границы этапа.** Только приёмочный прогон на docker-хосте (живой контур) и
документация (`README.md`, `AGENTS.md`, `arch/roadmap/`). Код продукта,
канон `arch/**` (кроме разрешённого `arch/roadmap/`), образы, compose,
Dockerfile и численные бюджеты не меняются. Найденный дефект фиксируется в
`stage-5/report.md` и плане; исправление — отдельное решение лида.

**Итог этапа (гейт).** Release-сборка и все серии зелёные; приёмочный прогон
§7.3 пройден на живом контуре; docker после прогона чист (own-only); README,
AGENTS и roadmap согласованы со спекой и каноном, без дублей канона и
исторических пассажей.

## 0. Соответствие спеке: пункт → задача

| Пункт спеки / задания | Содержание | Задача |
|---|---|---|
| §7.3.1 | compose старт-панели → `POST /api/start` (сеть, 3 узла, пароль) | T8 |
| §7.3.2 | 3 `etcd-node-*` Running, `adminpanel` Running, seed удалён | T9 |
| §7.3.3 | `https://<host>:7080`: неверный пароль — 401, верный — cookie | T10 |
| §7.3.4 | Обзор/etcd/Воркеры/Алерты: данные, member list, N, дискавери, алерты | T10 |
| §7.3.5 | рестарт узла из панели → узел вернулся, лидер/состав в норме | T11 |
| §7.3.6 | ZIP: `settings.json` с паролем + 6 файлов `tls/`; импорт без запуска | T14 |
| §7.3.7 | повторный «Старт» — «уже запущено»; «Стоп» — только панель | T12, T15 |
| §7.3.8 | ремонт: удалить `adminpanel` при живых узлах → повторный «Старт» | T13 |
| §7.3.9 | зачистка: нет контейнеров/томов/сети прогона; факты сняты до удаления | T15 |
| §7.4 | динамические порты, GUID, own-only teardown, ассерт чистоты, телеметрия, без скипов | T1–T15 |
| §8 этап 5 | полный прогон §7.3, README/AGENTS/roadmap, docker чист | T8–T17 |
| Задание, п. 1 | Release-сборка, все юнит-серии, E2ePrepare (3 образа), docker/порты | T2–T7 |
| Задание, п. 5 | «Поддерживать N» (3→3), effective-config | T11 |
| Задание, п. 9 | README, AGENTS, roadmap (t03/t04), без дублей и истории | T16 |
| Задание, п. 10 | все серии зелёные, критерии, риски | §4, §5, T17 |

Дополнительно в «все серии» входят SPA-серия (`frontend`) и две
интеграционные серии — они уже входят в мерж-гейты этапов 3–4 и в критерий
«все серии зелёные»; поэтому T4 и T6 обязательны.

## 1. Правила исполнения приёмки

1. Приёмка идёт на **выделенном docker-хосте**: на нём не должно быть других
   контуров `etcd-node-*`, `etcd-seed*`, контейнера `adminpanel` и панели
   `startup-panel` — даже остановленных. Причина: own-only зачистка
   старт-панели работает по точным префиксам `etcd-node-*`/`etcd-seed*` и
   удалит чужие остатки; фиксированные имена `startup-panel`/`adminpanel` и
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
5. Провал любого гейта — остановка, полный разбор по логам, причины в
   `stage-5/report.md`; повторный прогон упавшей серии/приёмки — только после
   анализа и согласия лида. Скипы, ретраи «до зелёного», ослабление проверок
   запрещены.
6. Фейл вне области задачи не чинится и не заводится новой задачей roadmap
   без спеки: фиксируется в отчёте, решение — за лидом.
7. После каждой docker-серии — дождаться финальной строки, снять артефакты,
   проверить own-only чистоту; следующая серия не стартует поверх остатков.
8. Все артефакты приёмки — в `/tmp/datacluster-stage5-<guid>/`; в git они не
   попадают. Удаление docker-объектов — только после снятия логов/inspect.

## 2. Переменные, каталог артефактов

Все команды выполняются из корня worktree:

```bash
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel
umask 077
RUN_GUID=$(uuidgen | tr 'A-Z' 'a-z' | tr -d '-')
NET="datacluster-contour-$RUN_GUID"
ART="/tmp/datacluster-stage5-$RUN_GUID"
mkdir -p "$ART"
openssl rand -hex 16 > "$ART/password"
HOST_NAME=$(docker info --format '{{.Name}}')
HOST_ADDR=$( { ipconfig getifaddr en0 2>/dev/null || ipconfig getifaddr en1 2>/dev/null || hostname -I 2>/dev/null; } \
  | tr ' ' '\n' | grep -E '^[0-9]+(\.[0-9]+){3}$' | head -1 )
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
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel
git status --short > "$ART/git-status-start.txt" 2>&1
git log -1 --oneline > "$ART/git-head.txt" 2>&1
uname -a > "$ART/uname.txt" 2>&1
docker version > "$ART/docker-version.log" 2>&1
docker info --format '{{.Name}} {{.Architecture}} {{.OperatingSystem}}' > "$ART/docker-info.log" 2>&1
docker compose version > "$ART/compose-version.log" 2>&1
docker compose -f deploy/startup-panel/docker-compose.yml config -q > "$ART/compose-config.log" 2>&1
```

**Ожидание.** Ветка `feat-datacluster-adminpanel`; `git status --short`
содержит только незакоммиченные служебные файлы этапа 5 (`stage-5/plan.md`,
позже `report.md`) и не содержит правок `src/`, `docker/`, `deploy/`,
`frontend/`, `arch/` кроме `arch/roadmap/`. Docker доступен, compose-файл
валиден (код 0).

**Логи.** `$ART/git-status-start.txt`, `git-head.txt`, `uname.txt`,
`docker-version.log`, `docker-info.log`, `compose-version.log`,
`compose-config.log`.

### T2. Release-сборка

**Цель.** Собрать свежий Release-бинарь одним процессом; тесты дальше — только
с `--no-build`.

**Команда.**

```bash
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
for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do
  DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" \
    -c Release --no-build --nologo > "$ART/unit-$p.log" 2>&1 || exit 1
done
```

**Ожидание.** В каждом логе: финальная строка `Passed!`, `Failed: 0`,
`Skipped: 0`; ни одного `Failed!`/`Skipped` (кроме допустимого отсутствия
строки Skipped при 0 — проверяется `grep -E 'Skipped:\s+0'` или отсутствие
`Skipped:\s+[1-9]`).

**Гейт отсутствия скипов.**

```bash
grep -R -nE --include='*.cs' '\[(Fact|Theory)\(Skip|Skip\s*=' \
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
(
  cd frontend
  npm ci
  npm run test
  npm run typecheck
  npm run build
) > "$ART/frontend.log" 2>&1
```

**Ожидание.** Код 0; Vitest — все тесты passed, 0 failed; оба `tsc
--noEmit` без ошибок; `vite build` завершён. `frontend/node_modules`,
`frontend/dist`, `src/DataCluster.AdminPanel.Api/wwwroot` остаются
gitignore-мусором и в `git status` не попадают.

**Лог.** `$ART/frontend.log`.

### T5. `DataCluster.E2ePrepare`: три локальных образа и probe-образ

**Цель.** Собрать на хосте `datacluster/etcdnode:dev`,
`datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`; убедиться, что
probe-образ etcd доступен; prepare не оставляет контейнеров/сетей.

**Команда.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release \
  > "$ART/prepare.log" 2>&1
```

**Ожидание.** Код 0; в логе финальная строка
`[PHASE] e2e-prepare: done in … s — tests can be run`; per-process журналы —
`/tmp/datacluster-e2e-static-process-*.log`.

**Проверка образов.**

```bash
for img in datacluster/etcdnode:dev datacluster/startup-panel:dev \
           datacluster/adminpanel:dev 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21; do
  docker image inspect "$img" --format '{{.Id}} {{.Created}}' >> "$ART/images.log" 2>&1 \
    || { echo "missing image: $img" >> "$ART/images.log"; exit 1; }
done
```

**Ожидание.** `$ART/images.log` содержит 4 строки (три локальных образа +
probe-образ из локального registry). Prepare ничего не запускает: после него
нет контейнеров/сетей/томов контура (проверяется в T7).

**Логи.** `$ART/prepare.log`, `$ART/images.log`, per-process логи в `/tmp`.

### T6. Интеграционные серии (AdminPanel, затем EtcdNode)

**Цель.** Подтвердить «все серии зелёные» на свежем Release; каждая серия —
со своей GUID-изоляцией и own-only teardown.

**Предусловие.**

```bash
docker image inspect owns3:dev >/dev/null 2>&1 \
  || { echo "owns3:dev отсутствует — соберите его в ../OwnS3 (deploy/build-image.sh)"; exit 1; }
docker image inspect 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21 >/dev/null 2>&1 \
  || { echo "нет probe-образа etcd из локального registry"; exit 1; }
```

**AdminPanel-серия.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests \
  -c Release --no-build --nologo > "$ART/integration-adminpanel.log" 2>&1
```

Ожидание: код 0, `Failed: 0`, `Skipped: 0`; после прогона нет контейнеров с
префиксом `dcadm-`; при падении артефакты — в
`/tmp/datacluster-adminpanel-it-<RunTag>/`, контейнер сохранён фикстурой.

**EtcdNode-серия.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests \
  -c Release --no-build --nologo > "$ART/integration-etcdnode.log" 2>&1
```

Ожидание: код 0, `Failed: 0`, `Skipped: 0`; после прогона нет сетей `etcdn-*`
и контейнеров, подключённых к ним; артефакты падения — в
`/tmp/datacluster-etcdn-it-<RunTag>/`.

**Проверка чистоты между сериями и после.**

```bash
docker ps -a --format '{{.Names}}' | grep -E '^dcadm-' > "$ART/left-dcadm.txt" 2>&1 || true
docker network ls --format '{{.Name}}' | grep -E '^etcdn-' > "$ART/left-etcdn-net.txt" 2>&1 || true
docker ps -a --format '{{.Names}}' > "$ART/ps-after-integration.txt" 2>&1
```

**Ожидание.** `left-dcadm.txt` и `left-etcdn-net.txt` пусты. Ручной
`docker rm -f`/`network prune` между сериями не выполняется.

**Логи.** `$ART/integration-adminpanel.log`, `$ART/integration-etcdnode.log`,
`left-*.txt`, `ps-after-integration.txt`.

### T7. Docker/порты: предусловия приёмки

**Цель.** Убедиться, что живой прогон не столкнётся с чужими объектами и
занятыми портами; зафиксировать исходное состояние docker.

**Команды.**

```bash
docker ps -a --format '{{.Names}}' | sort > "$ART/docker-names-before.txt" 2>&1
docker network ls --format '{{.Name}}' | sort > "$ART/docker-networks-before.txt" 2>&1
docker volume ls --format '{{.Name}}' | sort > "$ART/docker-volumes-before.txt" 2>&1

if grep -qxE 'startup-panel|adminpanel|etcd-seed|etcd-node-[1-7]' "$ART/docker-names-before.txt"; then
  echo "STOP: на хосте уже есть объекты контура/панели — приёмка на этом хосте запрещена"
  grep -E 'startup-panel|adminpanel|etcd-seed|etcd-node-[1-7]' "$ART/docker-names-before.txt"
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
  ss -ltn 2>/dev/null | grep -E ':(5080|7080)\s' > "$ART/ports-before.txt" 2>&1 || true
fi
test ! -s "$ART/ports-before.txt" \
  || { echo "STOP: 5080/7080 заняты"; cat "$ART/ports-before.txt"; exit 1; }
test -n "$HOST_ADDR" || { echo "STOP: нет non-loopback IPv4 — доступ из сети не доказуем"; exit 1; }
```

**Ожидание.** Нет контейнеров `startup-panel`, `adminpanel`, `etcd-seed`,
`etcd-node-1..7`; сети `$NET` нет; порты 5080 и 7080 свободны; hostname
`$HOST_NAME` и non-loopback `$HOST_ADDR` получены (пустой `$HOST_ADDR` —
остановка: доступ «из сети» не доказуем).

**Логи.** `docker-*-before.txt`, `ports-before.txt`.

### T8. Подъём старт-панели, форма, «Старт» до `Completed`

**Цель.** Поднять панель `127.0.0.1:5080`, задать сеть с GUID, N=3,
случайный пароль, unix docker; выполнить старт до `Completed` с 12 шагами
`Ok`.

**Команды.**

```bash
docker compose -f deploy/startup-panel/docker-compose.yml up -d > "$ART/compose-up.log" 2>&1

for i in $(seq 1 6); do
  curl -fsS http://127.0.0.1:5080/api/state -o "$ART/state-initial.json" && break
  sleep 5
done
test -s "$ART/state-initial.json" || { echo "STOP: старт-панель не отвечает"; exit 1; }

jq -n --arg net "$NET" --arg pw "$(cat "$ART/password")" \
  '{network:$net,nodeCount:3,tlsMode:"Generate",password:$pw,
    docker:{connectionType:"unix",endpoint:"unix:///var/run/docker.sock"}}' \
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

Поллинг состояния порциями по 30 с (повторять до `Completed`/`Failed`; каждые
60 с — строка `[PHASE]` в `$ART/commands.log` с текущим `run` и последним
`Ok`-шагом):

```bash
for i in $(seq 1 6); do
  curl -sS http://127.0.0.1:5080/api/state -o "$ART/state-$i.json"
  jq -e '.run=="Completed" or .run=="Failed"' "$ART/state-$i.json" && break
  sleep 5
done
cp "$ART/state-$i.json" "$ART/state-final.json"
```

**Ожидание.** `POST /api/start` — 202; финальный `run=="Completed"`; ровно 12
шагов в каноническом порядке, все `Ok`; `detail` шага `verify` содержит
`adminpanel healthy, seed удалён`.

```bash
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

docker ps -a --format '{{.Names}}' | grep -qx 'etcd-seed' && { echo "seed остался"; exit 1; } || true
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
```

**Проверки данных.**

```bash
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

jq -e '.etcd.reachable==true and .etcd.endpointsOk==3 and .etcd.endpointsTotal==3
  and .declaredNodes==3 and .managedNodes==3 and .leader!=null and (.workers|length==3)' \
  "$ART/api-overview.json" > "$ART/overview-check.txt"

jq -e '(.members|length)==3 and ([.members[]|select(.isLeader==true)]|length)==1
  and (.alarms|length)==0 and .declaredNodes==3 and (.nodes|length)==3' \
  "$ART/api-etcd.json" > "$ART/etcd-check.txt"

jq -e '.workers|length==1 and .workers[0].worker=="etcdnode"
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

**Каталог 9 алертов (сверка с каноном).**

```bash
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
`login-*-code.txt`, `cookies.txt`, `api-*.json`, `*-check.txt`,
`alerts-catalog.txt`, `panel-cert.*`.

### T11. Мутации: «Поддерживать N» (3→3), effective-config, рестарт узла

**Цель.** Проверить три штатные операции панели через mTLS-прокси к EtcdNode.

**3→3 и effective-config.**

```bash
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
jq -e 'type=="object" and .source!=null and .docker.mode=="docker"
  and .thresholds.nodeBootSec==100 and .loops.scanIntervalSec==5' \
  "$ART/api-effective.json" > "$ART/effective-check.txt"
if grep -qi 'PRIVATE KEY' "$ART/api-effective.json"; then
  echo "STOP: секрет в effective-config"; exit 1
fi
```

**Рестарт лидера.**

```bash
LEADER=$(jq -r '[.members[]|select(.isLeader==true)][0].name // empty' "$ART/api-etcd.json")
test -n "$LEADER"
docker inspect -f '{{.Id}} {{.RestartCount}}' "$LEADER" > "$ART/restart-before.txt"
curl -k -sS -b "$ART/cookies.txt" -X POST \
  "https://$HOST_ADDR:7080/api/workers/etcdnode/$LEADER/restart" \
  -o "$ART/api-restart.json" -w '%{http_code}' > "$ART/restart-code.txt"
test "$(cat "$ART/restart-code.txt")" = "202"
```

Поллинг (порциями 30 с) до восстановления:

```bash
for i in $(seq 1 6); do
  curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/etcd" -o "$ART/api-etcd-after-$i.json"
  curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/workers" -o "$ART/api-workers-after-$i.json"
  jq -e '(.members|length)==3 and ([.members[]|select(.isLeader==true)]|length)==1
    and (.nodes|length)==3 and all(.nodes[]; .state=="RUNNING")' "$ART/api-etcd-after-$i.json" \
    && jq -e '(.workers[0].instances|length)==3 and all(.workers[0].instances[]; .health=="healthy")' \
         "$ART/api-workers-after-$i.json" && break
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

Ожидание: N 3→3 — 200, декларация осталась 3; effective-config — 200 и
канонические значения (`nodeBootSec=100`, `scanIntervalSec=5`), без секретов;
рестарт лидера — 202, контейнер вернулся тем же ID с выросшим `RestartCount`,
member list 3, ровно один лидер, все узлы `RUNNING`, три health-инстанса;
остальные узлы не тронуты.

**Логи.** `api-config-put.json`, `api-effective.json`,
`etcd-after-restart-check.txt`, `workers-after-restart-check.txt`,
`restart-*.txt`, `node-ids-*.txt`.

### T12. Повторный «Старт» при здоровом контуре

**Цель.** Проверить ветвь `already-running`: прогон `Completed` с сообщением
«уже запущено», шаги 3–12 не исполняются, docker-объекты не меняются.

**Команды.**

```bash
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
docker inspect -f '{{.Id}}' adminpanel > "$ART/adminpanel-id-before-repair.txt"
docker inspect -f '{{.Id}}' etcd-node-1 etcd-node-2 etcd-node-3 > "$ART/node-ids-before-repair.txt"

docker rm -f adminpanel > "$ART/repair-remove.log" 2>&1
curl -sS -X POST http://127.0.0.1:5080/api/start \
  -o "$ART/start-repair.json" -w '%{http_code}' > "$ART/start-repair-code.txt"
test "$(cat "$ART/start-repair-code.txt")" = "202"

for i in $(seq 1 6); do
  curl -sS http://127.0.0.1:5080/api/state -o "$ART/state-repair-$i.json"
  jq -e '.run=="Completed" or .run=="Failed"' "$ART/state-repair-$i.json" && break
  sleep 5
done

jq -e '.run=="Completed"
  and ([.steps[]|select(.id=="already-running")][0]
       | .state=="Ok" and (.detail|contains("уже запущен")))' \
  "$ART/state-repair-$i.json" > "$ART/repair-state-check.txt"

for i in $(seq 1 6); do
  st=$(docker inspect -f '{{.State.Status}} {{.State.Health.Status}}' adminpanel 2>/dev/null || true)
  [ "$st" = "running healthy" ] && break
  sleep 5
done
# Ожидание running healthy — не более 100 с (nodeBootSec, бюджет ремонта); истёк — Failed.
test "$st" = "running healthy"
docker inspect -f '{{.Id}}' adminpanel > "$ART/adminpanel-id-after-repair.txt"
test "$(cat "$ART/adminpanel-id-before-repair.txt")" != "$(cat "$ART/adminpanel-id-after-repair.txt")"
docker inspect -f '{{.Id}}' etcd-node-1 etcd-node-2 etcd-node-3 > "$ART/node-ids-after-repair.txt"
diff -u "$ART/node-ids-before-repair.txt" "$ART/node-ids-after-repair.txt"
docker inspect adminpanel --format '{{range $k,$v := .NetworkSettings.Networks}}{{$k}}{{"\n"}}{{end}}' \
  | grep -qx "$NET"
docker port adminpanel 8080/tcp | grep -q '0.0.0.0:7080'
```

**Повторный вход** (контейнер пересоздан — cookie прежней панели недействителен):

```bash
curl -k -sS -c "$ART/cookies.txt" -o /dev/null -w '%{http_code}' -X POST \
  -H 'Content-Type: application/json' --data-binary @"$ART/login.json" \
  "https://$HOST_ADDR:7080/api/auth/login" > "$ART/relogin-code.txt"
test "$(cat "$ART/relogin-code.txt")" = "204"
for i in $(seq 1 6); do
  curl -k -sS -b "$ART/cookies.txt" "https://$HOST_ADDR:7080/api/overview" \
    -o "$ART/api-overview-after-repair.json" -w '%{http_code}' > "$ART/overview-after-repair-code.txt"
  [ "$(cat "$ART/overview-after-repair-code.txt")" = "200" ] \
    && jq -e '.etcd.reachable==true and .declaredNodes==3 and .managedNodes==3' \
         "$ART/api-overview-after-repair.json" >> "$ART/overview-after-repair-check.txt" \
    && break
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

### T14. ZIP export и импорт без запуска нового контура

**Цель.** Проверить полный архив (`settings.json` с паролем + 6 файлов
`tls/`) и импорт в ту же панель без запуска старта.

**Команды.**

```bash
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
       and .password==$pw and .docker.connectionType=="unix"' \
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
восстановлены, `tlsMode` стал `Import`; `POST /api/start` после импорта НЕ
вызывается; docker-объекты не изменились.

**Логи.** `export.zip`, `export-entries.txt`, `export-settings-check.json`,
`import-response.json`, `startup-after-import.json`, `ids-*-import.txt`.

### T15. Телеметрия, self-stop, own-only зачистка, ассерт чистоты

**Цель.** Снять все docker-факты и логи ДО удаления, остановить панель,
удалить только объекты прогона, доказать чистоту.

**Снятие телеметрии (до удаления).**

```bash
docker ps -a --format '{{.Names}}\t{{.Status}}' > "$ART/ps-before-cleanup.txt" 2>&1
{
  docker inspect -f '{{.Name}} {{.State.Status}} {{.State.Health.Status}} {{.Config.Image}} {{.HostConfig.RestartPolicy.Name}}' \
    adminpanel etcd-node-1 etcd-node-2 etcd-node-3
  docker inspect -f '{{json .NetworkSettings.Networks}} {{json .HostConfig.PortBindings}}' \
    adminpanel etcd-node-1 etcd-node-2 etcd-node-3
} > "$ART/inspect-contour.txt" 2>&1
docker network inspect "$NET" > "$ART/network-before-cleanup.json" 2>&1
docker volume ls --format '{{.Name}}' > "$ART/volumes-before-cleanup.txt" 2>&1
for c in adminpanel etcd-node-1 etcd-node-2 etcd-node-3 startup-panel; do
  docker logs "$c" > "$ART/logs-$c.log" 2>&1 || true
done
curl -sS http://127.0.0.1:5080/api/state -o "$ART/state-before-cleanup.json" 2>&1 || true
```

**Self-stop и compose down.**

```bash
curl -sS -X POST http://127.0.0.1:5080/api/stop -o "$ART/stop.json" -w '%{http_code}' \
  > "$ART/stop-code.txt"
test "$(cat "$ART/stop-code.txt")" = "200"

for i in $(seq 1 15); do
  st=$(docker inspect -f '{{.State.Running}}' startup-panel 2>/dev/null || echo missing)
  [ "$st" = "false" ] && break
  sleep 2
done
test "$st" = "false"

docker compose -f deploy/startup-panel/docker-compose.yml down --remove-orphans \
  > "$ART/compose-down.log" 2>&1
docker network rm startup-panel_default >> "$ART/cleanup.log" 2>&1 || true
```

**Own-only guard и удаление контура.**

```bash
for c in adminpanel etcd-node-1 etcd-node-2 etcd-node-3; do
  docker inspect -f '{{range $k,$v := .NetworkSettings.Networks}}{{$k}}{{"\n"}}{{end}}' "$c" \
    | grep -qx "$NET" || { echo "STOP: $c не принадлежит сети $NET"; exit 1; }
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
{
  docker ps -a --format '{{.Names}}' | grep -E '^(startup-panel|adminpanel|etcd-seed|etcd-node-[1-7])$' || true
  docker volume ls --format '{{.Name}}' | grep -E '^(etcd-node-[1-7]-(data|snapshots)|etcd-seed-(data|snapshots))$' || true
  docker network ls --format '{{.Name}}' | grep -Fx "$NET" || true
  docker network ls --format '{{.Name}}' | grep -Fx 'startup-panel_default' || true
} > "$ART/clean-assert.txt" 2>&1
test ! -s "$ART/clean-assert.txt"

if command -v lsof >/dev/null 2>&1; then
  for i in $(seq 1 6); do
    { lsof -nP -iTCP:5080 -sTCP:LISTEN; lsof -nP -iTCP:7080 -sTCP:LISTEN; } \
      > "$ART/ports-after.txt" 2>&1 || true
    [ ! -s "$ART/ports-after.txt" ] && break
    sleep 5
  done
  test ! -s "$ART/ports-after.txt"
fi
```

**Ожидание.** `stop` — 200, контейнер панели остановлен; `compose down` — код
0; после удаления нет ни одного объекта прогона (контейнеры/тома/сеть), порты
5080/7080 свободны. Если зачистка упала — остатки перечислены в отчёте
точными именами; `docker network prune` без отдельного решения не выполняется.

**Логи.** `ps-before-cleanup.txt`, `inspect-contour.txt`,
`network-before-cleanup.json`, `logs-*.log`, `compose-down.log`,
`cleanup.log`, `clean-assert.txt`, `ports-after.txt`.

### T16. Документация: README, AGENTS, roadmap

**Цель.** Описать текущее состояние и штатные операции без дублей канона и
истории.

**T16.1. `README.md`.** Обновить:

1. Вступление — текущее состояние включает EtcdNode, StartupPanel и
   AdminPanel (ссылки на `arch/README.md`, `arch/adminpanel/README.md`).
2. Структура репозитория — добавить `src/DataCluster.AdminPanel.Api/Core/Etcd`,
   `frontend/`, `docker/adminpanel/`.
3. Сборка и тесты — Release-сборка; команда всех 7 юнит-серий циклом;
   `DataCluster.E2ePrepare` (три локальных образа: etcdnode, startup-panel,
   adminpanel + probe-образ etcd); две интеграционные серии; SPA-серия.
4. Панель старта — 12 шагов; поле пароля; оба образа контура; после старта
   панель поднимает `adminpanel`; повторный «Старт» — «уже запущено»;
   ремонт панели при живых узлах; `GET /api/export` — `settings.json` с
   паролем и 6 файлов `tls/` (включая `ca.key`).
5. Новый раздел «Админ-панель» — контейнер `adminpanel` управляется
   EtcdNode, отдельного compose нет; доступ `https://<docker-host>:7080`
   (самоподписанный серт: `curl -k`/предупреждение браузера), вход — пароль
   из формы старта; страницы Обзор/etcd/Воркеры/Алерты; мутации «Поддерживать
   N», рестарт узла, effective-config; проверка сертов read-only; правка
   `/settings/**` из панели не входит (roadmap `t04-adminpanel-settings`).
6. Зачистка — `POST /api/stop`, `docker compose … down`, удаление
   `adminpanel`, `etcd-node-*`, их томов и сети контура; предупреждение, что
   удаляются только объекты своего контура.
7. Ссылки — только на `arch/**`; формулы хэша, таблицы ключей и перечни
   состояний не пересказывать.

Штатные команды раздела (пример для README; пароль — вводимое значение):

```bash
docker compose -f deploy/startup-panel/docker-compose.yml up -d
curl -X PUT -H 'Content-Type: application/json' \
  -d '{"network":"datacluster-contour-<guid>","nodeCount":3,
       "password":"<пароль>","tlsMode":"Generate"}' \
  http://127.0.0.1:5080/api/startup
curl -X POST http://127.0.0.1:5080/api/start
# после Completed: https://<docker-host>:7080 (вход по введённому паролю)
```

**T16.2. `AGENTS.md`.** Точечно обновить раздел про панель:

1. Панель старта: prepare собирает три образа; проверяются
   `datacluster/etcdnode:dev` и `datacluster/adminpanel:dev`; приёмка —
   Release → юнит-серии → prepare → интеграционные серии → приёмочный прогон;
   логи `/tmp/datacluster-stage5-*.log`.
2. Добавить правила админ-панели: `adminpanel` — управляемый сервис EtcdNode,
   docker-only, отдельного compose нет; HTTPS `0.0.0.0:7080`, HTTP-режима
   нет; вход только по паролю (хэш в etcd), cookie; серты панели и клиента —
   зона старт-панели/EtcdNode; панель в etcd не пишет и `/settings/**` не
   редактирует; ремонт при живых узлах — повторный «Старт» без зачистки
   узлов; ссылка на `arch/adminpanel/README.md`.
3. Перед коммитом показать лиду точный diff `AGENTS.md` (правка — по прямому
   указанию заказчика в задании этапа).

**T16.3. `arch/roadmap/infrastructure.md`.** Проверить и привести к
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

### T17. Финальные гейты, отчёт, коммиты

**Цель.** Доказать, что этап 5 не изменил код/канон, все серии зелёные,
приёмка пройдена, docker чист, документы согласованы; оформить отчёт.

**Гейт объёма (только документация).**

```bash
BaseCommit=$(git log --format=%H -1 -- docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/plan.md)
test -n "$BaseCommit"

git diff --name-only "$BaseCommit"..HEAD -- src docker deploy frontend \
  > "$ART/scope-code.txt" 2>&1
test ! -s "$ART/scope-code.txt"

git diff --name-only "$BaseCommit"..HEAD -- arch \
  ':(exclude)arch/roadmap' > "$ART/scope-canon.txt" 2>&1
test ! -s "$ART/scope-canon.txt"

git diff --name-only "$BaseCommit"..HEAD \
  > "$ART/scope-all.txt" 2>&1
```

**Ожидание.** `scope-code.txt` и `scope-canon.txt` пусты; `scope-all.txt`
содержит только `README.md`, `AGENTS.md`, `arch/roadmap/infrastructure.md` и
`docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/{report.md,review.md}`
(`plan.md` — база сравнения, в дифф не входит); `git status --short` не
содержит ничего вне этого списка.

**Проверка зелёных серий по логам.**

```bash
for f in "$ART"/unit-*.log "$ART"/integration-*.log; do
  grep -E 'Failed:\s+0' "$f" >/dev/null || { echo "FAILED: $f"; exit 1; }
  grep -E 'Skipped:\s+0' "$f" >/dev/null || { echo "SKIP? $f"; exit 1; }
done
grep -E 'Build succeeded' "$ART/build.log" >/dev/null
grep -E '\[PHASE\] e2e-prepare: done' "$ART/prepare.log" >/dev/null
test -s "$ART/frontend.log"
! grep -E 'FAIL |error TS[0-9]+' "$ART/frontend.log"
```

**Отчёт `stage-5/report.md`.** Содержание:

1. Дата, коммит, ветка, docker host/version/arch, `$ART`.
2. Таблица гейтов: Release, 7 юнит-серий, SPA, prepare, 2 интеграционные
   серии — результат, лог, число passed/failed/skipped.
3. Чек-лист §7.3.1–§7.3.9 с результатом и файлом-доказательством.
4. Факты контура: сеть, имена, ID узлов/панели, публикация, серты, member
   list, алерты.
5. Найденные дефекты: перечень (симптом, воспроизведение, логи, важность,
   решение «не исправлялось на этапе 5») либо строка «дефектов не найдено».
6. Чистота docker: команды ассерта и пустой вывод.
7. Непроверенное/ограничения (например, доступ из другой машины не
   проверялся, если на хосте нет внешнего клиента).

**Коммиты (после приёмки и одобрения лида):**

1. `Этап 5: план приёмки и документации` — `stage-5/plan.md` (коммитит лид
   после ревью плана).
2. `Этап 5: приёмка — отчёт` — `stage-5/report.md`.
3. `Этап 5: документация — README/AGENTS/roadmap` — `README.md`,
   `AGENTS.md`, `arch/roadmap/infrastructure.md`.

Пуш и мерж — только по отдельному требованию лида.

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
| HTTPS/API | `$ART/api-*.json`, `panel-cert.*` | 401/204, cookie, 4 API 200, member list/alarms, 9 алертов, серты валидны |
| Мутации | `$ART/*-after-restart-*`, `api-config-put.json` | N 3→3, effective-config, рестарт вернул узел |
| Повторный старт | `$ART/state-repeat-*.json` | `Completed`, «уже запущено», объекты не изменены |
| Ремонт | `$ART/state-repair-*.json` | `Completed`, панель healthy, узлы не тронуты |
| ZIP | `$ART/export-*`, `import-*` | 7 записей, пароль в `settings.json`, импорт 200 без старта |
| Чистота docker | `$ART/clean-assert.txt` | пусто; порты 5080/7080 свободны |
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
| Долгий старт/рестарт (несколько минут) | Риск принять норму за зависание | Поллинг порциями 30 с; >5 мин — онлайн-разбор логов; бюджеты продукта не меняются |
| Docker-health `adminpanel` с дефолтным интервалом 30 с и 3 retry долго остаётся `starting` | `panel-ready` может упереться в `nodeBootSec`=100 с | T8/T9: зафиксировать тайминги шага `panel-ready`; при таймауте — дефект в отчёт (healthcheck-бюджет), код/бюджеты на этапе 5 не менять |
| Остатки сетей/томов после интеграционных серий | Следующие серии падают на подсетях | T6: проверка `etcdn-*`/`dcadm-*`; T15: own-only ассерт; `network prune` — только по решению лида |
| `owns3:dev` отсутствует | EtcdNode-интеграция падает | T6: fail-fast с подсказкой собрать `../OwnS3`; здесь не собирать |
| Локальный registry/NuGet/npm недоступны | Prepare/сборка/SPA-серия падают не по коду | T2/T4/T5: ошибка в лог, остановка; источник образов — `192.168.0.1:5000`, подмена на Docker Hub молча не выполняется |
| Секреты в логах (пароль, ключи, cookie) | Утечка | Payload-файлы `chmod 600`, без `set -x` вокруг секретов; проверка логов grep без печати значения |
| Дубли канона/история в документации | Блокирующее замечание ревью | T16: только ссылки и команды; grep-гейты; проверка ревьюером |

## 6. Объём и что не трогать

**Изменяемые/создаваемые файлы этапа 5:**

- `README.md`;
- `AGENTS.md`;
- `arch/roadmap/infrastructure.md`;
- `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/plan.md`;
- `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/report.md`
  (создаётся по итогам прогона).

**Не трогать:**

- `src/**` (включая тесты), `docker/**`, `deploy/**`, `frontend/**` — только
  сборка/запуск;
- `arch/**` кроме `arch/roadmap/infrastructure.md`;
- `AGENTS.base.md`, `TASKS.md`, `REVIEW.md`, `TESTS.md`;
- численные бюджеты, пороги, таймауты, compose/Dockerfile;
- локально собираемые образы в registry; пуш/мерж без требования лида;
- `pg/**` — только чтение.

## 7. Порядок исполнения и остановки

Строго: T1 → T2 → T3 → T4 → T5 → T6 → T7 → T8 → T9 → T10 → T11 → T12 →
T13 → T14 → T15 → T16 → T17.

- Провал сборки/юнитов/SPA/prepare/интеграции: остановка до следующей
  задачи, разбор лога, причина в отчёт; код в этапе 5 не правится.
- Провал старта (`Failed`): снять `lastError`, `state`, docker-логи/инспекты,
  выполнить T15; повтор — только после анализа и согласия лида.
- Провал любого шага приёмки: телеметрия и зачистка всё равно выполняются
  (T15), остатки перечисляются; `docker network prune` без решения не
  запускается.
- Откат документации — `git checkout -- README.md AGENTS.md
  arch/roadmap/infrastructure.md`; docker-откат не нужен, зачистка
  идемпотентна.

## 8. Что этим планом не проверено

До исполнения фактически неизвестны и проверяются задачами:

1. Фактическое наличие/свобода портов 5080/7080 и отсутствие чужих
   контейнеров на текущем хосте — T7.
2. Наличие `owns3:dev` и зеркал внешних образов — T5/T6.
3. Время полного старта/рестарта и фактическое состояние алертов без S3 —
   T8–T11.
4. Какая ветвь выиграет гонку ремонта (`adminpanel` восстановлена
   старт-панелью или лидером) — T13; критерий не зависит от победителя.
5. Доступ с другой физической машины: проверяется non-loopback адрес на
   docker-хосте; отдельный внешний клиент в план не входит.
