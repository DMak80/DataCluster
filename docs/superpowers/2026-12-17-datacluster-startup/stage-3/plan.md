# План этапа 3 — приёмка и документация

Задача: «DataCluster: панель старта и etcd как источник конфигурации».
Спека: `docs/superpowers/2026-12-17-datacluster-startup/spec.md` (разделы 6–9;
контекст — 2–3). Ветка/worktree: `feat-datacluster-startup` —
`DataCluster/.worktrees/feat-datacluster-startup`. Этапы 1–2 слиты
(92354b7, 44868fb): канон и код EtcdNode, модуль панели, Dockerfile/compose,
юнит-серии панели — готовы. Порт 5080 свободен (дано лидом; проверка — B0).
Дата: 2026-12-18.

## 0. Цель, границы, критерий

**Цель этапа.** Документация панели старта (`README.md`, `AGENTS.md`) и
полный приёмочный прогон: панель поднимает живой контур через docker API
(сеть `datacluster-contour-<guid>`, 3 managed-узла), повторный старт —
«уже запущено», export ZIP, self-stop, полная зачистка без остатков.

**Границы этапа (входит):**

- `README.md` — раздел про панель старта и etcd как источник конфигурации;
- `AGENTS.md` — правила панели (docker-only, `127.0.0.1:5080`, без хранения,
  без логина, приёмка; конфигурация контура из etcd);
- приёмочный прогон по командам §3 с логами в `/tmp/datacluster-stage3-*`.

**Не входит (не трогать):** любой код (`src/**`, `docker/**`, `deploy/**`) —
этап 2 слит и в этапе 3 не меняется; `arch/**` — канон записан этапом 2 и
источник истины; `POST /api/import` в приёмочном прогоне (см. §6);
`deploy/etcd` (ручное развёртывание seed'а остаётся как есть).

**Критерий достижения:** документы внесены без дублирования канона; все
серии прогонов зелёные (exit=0, Failed=0, Skip=0); приёмочный сценарий
прошёл целиком (B5–B11); docker после зачистки чист, порт 5080 свободен;
логи в `/tmp/datacluster-stage3-*.log`.

## 1. Таблица «спека → шаг»

| Пункт спеки | Что делаем | Шаг плана |
|---|---|---|
| §9 этап 3 — документация | `README.md`: панель (сборка образа, compose, API, статусы, ZIP, стоп) + etcd как источник конфигурации | A1 |
| §9 этап 3 — документация | `AGENTS.md`: правила панели + конфигурация из etcd | A2 |
| §7 — сборка образа панели (publish на хосте, артефакты в образ) | `E2ePrepare` (оба образа: etcdnode → panel), проверка наличия образов | B3 |
| §7 — compose `127.0.0.1:5080` | подъём панели compose, готовность API | B5 |
| §6 — форма/параметры, `POST /api/start` | `PUT /api/startup` (сеть-<guid>, N=3) → `POST /api/start` | B6 |
| §6 — online-статусы шагов, 11 шагов | поллинг `GET /api/state` до `Completed`, доска шагов в лог | B6 |
| §6 — итог старта | docker-факты: сеть, 3 работающих `etcd-node-*`, seed остановлен и удалён, временных данных нет | B7 |
| §6 — «уже запущено» | повторный `POST /api/start`, шаг `already-running` | B8 |
| §6 — ZIP export | `GET /api/export` → состав архива (settings.json + tls/*) | B9 |
| §6 — «Стоп» self-stop | `POST /api/stop` → панель завершилась, контур не тронут | B10 |
| §6 — зачистка при ошибке шага | при `"Failed"` панель сама удаляет созданное — проверка docker-фактов чистоты; юнит-покрытие ветки ошибки — этап 2 (fake docker) | B6 |
| §6 — гигиена после штатного стопа | own-only зачистка контура, отсутствие остатков | B11–B12 |
| §8 — приёмка: свежий Release build → юниты → prepare → интеграция | B1–B4 |
| §2 — ограничения (docker-only, `127.0.0.1:5080`, без логина) | фиксируются в `AGENTS.md` (A2), проверяются подъёмом (B5) |

## 2. Часть A — документация

Правило А2: документы не пересказывают канон `arch/` — факты механики
даются ссылками; в README/AGENTS пишем только операционное «как запустить»
и правила проекта. Исторических пассажей нет.

### A1. `README.md`

- **Структура репозитория** — добавить строки:
  `src/DataCluster.StartupPanel.Api`, `src/DataCluster.StartupPanel.Core` —
  панель старта; `docker/startup-panel/` — Dockerfile образа панели;
  `deploy/startup-panel/` — развёртывание панели (docker-compose);
  ссылку на канон [arch/startup-panel/README.md](arch/startup-panel/README.md).
- **Новый раздел «Панель старта»** (после «Развёртывание seed-узла»):
  - одна-две строки назначения: веб-панель стартует контур целиком (сеть,
    TLS, seed, managed-узлы, вывод/удаление seed) и проверяет результат;
    детали механики — только ссылка на канон;
  - **сборка образа** — через подготовку E2E (обе команды, `datacluster/etcdnode:dev`
    и `datacluster/startup-panel:dev`):
    `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release`;
    образ локальный, в registry не кладётся;
  - **запуск** — `docker compose -f deploy/startup-panel/docker-compose.yml up -d`;
    панель — только на `http://127.0.0.1:5080`, без логина; контур панель
    создаёт сама (сеть ДЦ в compose отсутствует);
  - **работа**: `PUT /api/startup` (сеть, N, режим TLS) → `POST /api/start`
    → поллинг `GET /api/state` (состояние прогона + статусы 11 шагов);
    при живом контуре повторный старт отвечает «уже запущено»;
  - **ZIP**: `GET /api/export` — архив настроек (`settings.json`) и
    сертификатов (`tls/ca.pem`, `tls/server.*`, `tls/client.*`); настройки
    панель держит только в памяти (без volume), перенос — export/import;
  - **стоп**: `POST /api/stop` — панель завершает сама себя (self-stop),
    контур не трогает; после стопа контур останавливается/удаляется руками
    (контейнеры `etcd-node-<k>` и их тома, сеть контура);
  - ссылка на эндпоинты: [arch/startup-panel/02-api.md](arch/startup-panel/02-api.md),
    процесс старта: [arch/startup-panel/03-startup-process.md](arch/startup-panel/03-startup-process.md).
- **Новый подраздел/строки «Etcd — источник конфигурации»** (в раздел про
  панель или рядом с разделом про EtcdNode): seed пишет конфигурацию в
  `/settings/**`, managed-узлы читают её из etcd и применяют изменения на
  лету; панель и env-фоллбек — не источники конфигурации. Без пересказа
  ключей — ссылка на [arch/etcdnode/00-etcd-contract.md](arch/etcdnode/00-etcd-contract.md) §5
  и [arch/etcdnode/01-agent.md](arch/etcdnode/01-agent.md).

### A2. `AGENTS.md`

Добавить один ⚠️-блок «Панель старта» (после блока «Компоненты системы
запускаются ТОЛЬКО в docker»), кратко, с ссылкой на канон:

- панель запускается ТОЛЬКО в docker (контейнер `datacluster/startup-panel:dev`,
  compose `deploy/startup-panel/`); доступ к docker — ТОЛЬКО через
  `docker.sock`, вне сети ДЦ (сеть контура создаёт сама);
- публикация ТОЛЬКО `127.0.0.1:5080`; логина нет; в сеть ДЦ панель не ходит —
  статусы шагов только из docker-фактов;
- настройки — только в памяти (без volume/автосохранения); перенос — ZIP
  export/import; «Стоп» — только self-stop панели, контур не трогается;
- конфигурация контура — ИЗ etcd (`/settings/**`): seed пишет, managed-узлы
  читают и применяют на лету; ссылки: [arch/startup-panel/README.md](arch/startup-panel/README.md),
  [arch/etcdnode/00-etcd-contract.md](arch/etcdnode/00-etcd-contract.md);
- приёмка задач, меняющих панель/развёртывание: Release-сборка → юнит-серии
  (вкл. панель) → `DataCluster.E2ePrepare` (оба образа) → интеграционная
  серия EtcdNode → приёмочный прогон панели (подъём compose → старт контура
  → проверки → повторный старт → export → stop → зачистка без остатков),
  логи в `/tmp/datacluster-stage3-*`.

## 3. Часть B — приёмочный прогон

Все команды — в фоне, полный вывод в лог-файл (`> лог 2>&1`), ожидание
порциями ≤ 30 с, анализ ТОЛЬКО из файла. Корень — worktree
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-startup`.
Код на этапе 3 не меняется; все прогоны — на текущем HEAD (44868fb).

```bash
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-startup
GUID=$(uuidgen | tr 'A-Z' 'a-z' | tr -d '-')
NET="datacluster-contour-${GUID}"
```

`GUID`/`NET` фиксируются в `/tmp/datacluster-stage3-env.log` (все последующие
шаги используют именно эти значения).

### B0. Предусловия

- `git status --porcelain` — чисто, КРОМЕ незакоммиченной папки этапа
  `docs/superpowers/2026-12-17-datacluster-startup/stage-3/` (план и ревью не
  закоммичены — легальный артефакт задачи, не блокер); HEAD = 44868fb
  (`/tmp/datacluster-stage3-pre.log`).
- Порт 5080 свободен: `lsof -nP -iTCP:5080 -sTCP:LISTEN > /tmp/datacluster-stage3-port5080.log 2>&1`
  — ожидается пустой вывод (exit=1). Занят — СТОП: не убивать чужой процесс,
  вопрос лиду.
- Docker-чистота до старта: `docker ps -a`, `docker network ls`,
  `docker volume ls` → `/tmp/datacluster-stage3-docker-before.log` — не должно
  быть `etcd-seed`, `etcd-node-*`, `datacluster-contour-*`, `startup-panel`
  от чужих прогонов. Есть — СТОП: own-only разбор, вопрос лиду (слепая
  зачистка маской `etcd-node-*` запрещена — имена глобальные).
- `/Users/demakaev/ZCodeProject/OwnS3` существует (нужен интеграционной
  серии, B4).

### B1. Сборка

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage3-build.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-build.log
```

Ожидание: exit=0, warnings=0 (`TreatWarningsAsErrors=true`).

### B2. Юнит-серии (после B1, каждая — отдельной командой, `--no-build`)

Шесть серий, логи `/tmp/datacluster-stage3-unit-<имя>.log`:

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage3-unit-etcdnode.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-unit-etcdnode.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Core.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage3-unit-shared-core.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-unit-shared-core.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage3-unit-shared-docker.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-unit-shared-docker.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage3-unit-shared-etcd.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-unit-shared-etcd.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage3-unit-shared-metrics.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-unit-shared-metrics.log
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage3-unit-panel.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-unit-panel.log
```

Ожидание по каждой: exit=0, Failed=0, Skip=0.

### B3. Подготовка образов (оба: etcdnode → panel) — ДО интеграции

Порядок по спеке §8: интеграционная docker-серия стартует на свежем
Release-образе, поэтому prepare идёт раньше неё.

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage3-prepare.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-prepare.log
docker image inspect datacluster/etcdnode:dev > /tmp/datacluster-stage3-image-etcdnode.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-image-etcdnode.log
docker image inspect datacluster/startup-panel:dev > /tmp/datacluster-stage3-image-panel.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-image-panel.log
```

Ожидание: prepare exit=0, обе image-inspect команды exit=0.

### B4. Интеграционная серия EtcdNode (по спеке §8, после prepare)

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage3-integration-etcdnode.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-integration-etcdnode.log
```

Серия сама поднимает и чистит свой контур (этап 1); после финальной строки
прогона — проверка чистоты docker по её префиксам (лог
`/tmp/datacluster-stage3-docker-after-integration.log`).

### B5. Подъём панели

```bash
docker compose -f deploy/startup-panel/docker-compose.yml up -d > /tmp/datacluster-stage3-panel-up.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-panel-up.log
```

Готовность — поллинг порциями ≤ 30 с (контейнер стартует секунды):

```bash
curl -sf http://127.0.0.1:5080/api/state > /tmp/datacluster-stage3-state-initial.json; echo exit=$? >> /tmp/datacluster-stage3-state-initial.json
```

Ожидание: exit=0; `"run":"Idle"`; публикация только на 127.0.0.1:5080
(`docker port startup-panel` → `/tmp/datacluster-stage3-panel-port.log`).

### B6. Старт контура

```bash
curl -s -X PUT -H 'Content-Type: application/json' \
  -d '{"network":"'"${NET}"'","nodeCount":3,"tlsMode":"Generate"}' \
  http://127.0.0.1:5080/api/startup > /tmp/datacluster-stage3-put-startup.json; echo exit=$? >> /tmp/datacluster-stage3-put-startup.json
curl -s -X POST -w '
HTTP %{http_code}
' http://127.0.0.1:5080/api/start > /tmp/datacluster-stage3-post-start.log; echo exit=$? >> /tmp/datacluster-stage3-post-start.log
```

Ожидание: PUT 200 (сохранённые параметры), POST 202 (`"run":"Running"`).

Поллинг `GET /api/state` до завершения — циклом с паузами ≤ 30 с (бюджет —
дефолт канона `nodeBootSec`=100 с на ожидания шагов; новых таймаутов НЕ
вводить):

```bash
curl -s http://127.0.0.1:5080/api/state > /tmp/datacluster-stage3-state-final.json
```

Ожидание: `"run":"Completed"`; ВСЕ 11 шагов `"Ok"`.

При `"Failed"` — СТОП поллинга и проверка зачистки при ошибке старта (спека
§6: ошибка шага — панель сама удаляет всё созданное этим прогоном; юнит-покрытие
ветки ошибки — этап 2, fake docker). Порядок фиксирования, телеметрия ДО любых
ручных удалений:

```bash
docker ps -a --format '{{.Names}} {{.Status}}' > /tmp/datacluster-stage3-failed-logs.log 2>&1
for c in $(docker ps -aq --filter 'name=etcd-'); do docker logs "$c" > "/tmp/datacluster-stage3-failed-logs/$c.log" 2>&1; done
docker ps -a --filter 'name=etcd-' --format '{{.Names}}' > /tmp/datacluster-stage3-failed-cleanup.log 2>&1
docker network ls --format '{{.Name}}' | grep "${NET}" >> /tmp/datacluster-stage3-failed-cleanup.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-failed-cleanup.log
docker volume ls --format '{{.Name}}' | grep -E '^etcd-(seed|node)' >> /tmp/datacluster-stage3-failed-cleanup.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-failed-cleanup.log
```

Ожидание: логи оставшихся контейнеров — в `failed-logs/`; в
`failed-cleanup.log` НЕ осталось ни `${NET}`, ни `etcd-seed`/`etcd-node-*`, ни
томов `etcd-*` (панель выполнила own-only зачистку). Затем разбор
`state-final.json` (`lastError`, `detail` упавшего шага); перезапуск — только
после анализа и согласования.

### B7. Проверка контура (docker-факты)

```bash
docker network inspect "${NET}" > /tmp/datacluster-stage3-net.json 2>&1; echo exit=$? >> /tmp/datacluster-stage3-net.json
docker ps --filter 'name=etcd-node-' --filter 'status=running' --format '{{.Names}}' > /tmp/datacluster-stage3-nodes.log 2>&1
docker ps -a --filter 'name=etcd-seed' --format '{{.Names}} {{.Status}}' > /tmp/datacluster-stage3-seed.log 2>&1
docker volume ls --format '{{.Name}}' | grep -E '^etcd-node-' > /tmp/datacluster-stage3-volumes.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-volumes.log
```

Ожидание:

- сеть `${NET}` существует (exit=0);
- ровно 3 работающих контейнера `etcd-node-1..3`;
- `etcd-seed` отсутствует ВООБЩЕ (`docker ps -a` пусто — остановлен И удалён);
- тома seed'а отсутствуют («временных данных нет»); тома managed-узлов
  (`etcd-node-<k>-data`, `etcd-node-<k>-snapshots`) ПРИСУТСТВУЮТ — контур
  работает, их не трогаем. Список из `volumes.log` — основа own-only
  зачистки в B11.

### B8. Повторный старт — «уже запущено»

```bash
curl -s -X POST -w '
HTTP %{http_code}
' http://127.0.0.1:5080/api/start > /tmp/datacluster-stage3-post-start-repeat.log; echo exit=$? >> /tmp/datacluster-stage3-post-start-repeat.log
curl -s http://127.0.0.1:5080/api/state > /tmp/datacluster-stage3-state-repeat.json
```

Ожидание: POST 202; `"run":"Completed"`; шаг `already-running` — `"Ok"`, его
`detail` равен фактическому тексту оркестратора «Контур уже запущен —
действий не требуется»; docker-факты B7 НЕ изменились (те же 3 узла, сеть,
seed'а нет).

### B9. Export ZIP

```bash
curl -sf -o /tmp/datacluster-stage3-export.zip http://127.0.0.1:5080/api/export; echo exit=$? >> /tmp/datacluster-stage3-export.log
unzip -l /tmp/datacluster-stage3-export.zip >> /tmp/datacluster-stage3-export.log 2>&1; echo exit=$? >> /tmp/datacluster-stage3-export.log
```

Ожидание (TLS был сгенерирован на старте): `settings.json` +
`tls/ca.pem`, `tls/server.crt`, `tls/server.key`, `tls/client.crt`,
`tls/client.key`.

### B10. Стоп панели

```bash
curl -s -X POST -w '
HTTP %{http_code}
' http://127.0.0.1:5080/api/stop > /tmp/datacluster-stage3-post-stop.log; echo exit=$? >> /tmp/datacluster-stage3-post-stop.log
```

Ожидание: 200 `{"stopping":true}` — ответ уходит ДО самостопа. Останов
контейнера — поллинг порциями ≤ 30 с:

```bash
docker ps --filter 'name=startup-panel' --filter 'status=running' --format '{{.Names}}' > /tmp/datacluster-stage3-panel-running.log 2>&1
docker ps -a --filter 'name=startup-panel' --format '{{.Names}} {{.Status}}' > /tmp/datacluster-stage3-panel-status.log 2>&1
```

Ожидание: running-фильтр пуст; контейнер есть со статусом `Exited`.

Телеметрия ДО удаления (AGENTS: телеметрия до удаления):

```bash
docker logs startup-panel > /tmp/datacluster-stage3-panel-container.log 2>&1
```

Контур не тронут: повторить проверки B7 (сеть, 3 узла Running) →
`/tmp/datacluster-stage3-contour-after-stop.log`.

### B11. Зачистка контура (own-only, по собранным спискам)

```bash
docker rm -f etcd-node-1 etcd-node-2 etcd-node-3 > /tmp/datacluster-stage3-cleanup.log 2>&1
docker volume rm $(cat /tmp/datacluster-stage3-volumes.log) >> /tmp/datacluster-stage3-cleanup.log 2>&1
docker network rm "${NET}" >> /tmp/datacluster-stage3-cleanup.log 2>&1
docker compose -f deploy/startup-panel/docker-compose.yml down >> /tmp/datacluster-stage3-cleanup.log 2>&1
```

Тома — ТОЛЬКО по списку B7 (слепая маска `docker volume ls -q | xargs` —
запрещена); compose `down` удаляет контейнер панели и дефолтную сеть
compose-проекта. `docker rm -f` чистит контейнеры, но не сети — сеть
`${NET}` удаляется явно.

### B12. Проверка отсутствия остатков

```bash
docker ps -a --format '{{.Names}}' > /tmp/datacluster-stage3-docker-after.log 2>&1
docker network ls >> /tmp/datacluster-stage3-docker-after.log 2>&1
docker volume ls >> /tmp/datacluster-stage3-docker-after.log 2>&1
lsof -nP -iTCP:5080 -sTCP:LISTEN >> /tmp/datacluster-stage3-docker-after.log 2>&1; echo port5080_exit=$? >> /tmp/datacluster-stage3-docker-after.log
```

Ожидание: нет `etcd-seed`, `etcd-node-*`, `${NET}`, `startup-panel` и
сети compose-проекта панели; порт 5080 свободен (port5080_exit=1).

При провале ЛЮБОЙ команды приёмки — НЕ перезапускать: разбор лога из файла,
фикс причин; перезапуск — только после формулировки всех причин и
согласования (телеметрия — до зачистки).

## 4. Риски

| Риск | В чём опасность | Митигация в плане |
|---|---|---|
| docker.sock из контейнера панели | Права/gid и версия docker API на хосте могут отличаться; на macOS Docker Desktop сокет один и тот же путь, но демон другой | Если шаги старта падают на docker-операциях — разбор `state-final.json` (`detail`) и `panel-container.log`, СТОП, вопрос лиду; никаких правок кода «наугад» в этапе 3 |
| Self-stop панели | После `POST /api/stop` панель недоступна: последующие обращения невозможны | Порядок жёсткий: export (B9) ДО stop (B10); телеметрия `docker logs` до `compose down`; останов проверяем docker-фактами, не HTTP |
| Тайминги старта | Bootstrap и доводка состава занимают до `nodeBootSec` на ожидание (канон 100 с) | Поллинг порциями ≤ 30 с без новых таймаутов; `[долго]`-фазы разбираются по логам; при `Failed` — полная телеметрия до зачистки, перезапуск запрещён без согласования |
| Порт 5080 занят | Подъём compose упадёт «address already in use» — не ошибка панели | Пред-проверка B0 (`lsof`); занят — СТОП и вопрос лиду, чужой процесс не убивается |
| Глобальные имена | `etcd-node-*`, `etcd-seed`, тома — глобальные имена docker; слепая зачистка маской снесёт чужое | Пред-проверка чистоты B0; зачистка B11 — только по спискам, собранным в этом прогоне (B7); сеть — по `${NET}` |
| Сеть-остаток после `docker rm -f` | `rm -f` контейнеры чистит, сети оставляет — осиротевшие сети копятся | Сеть `${NET}` удаляется явно в B11; финальная проверка `docker network ls` в B12 |
| Registry/внешние образы | База Dockerfile и внешние образы E2E тянутся из `192.168.0.1:5000` — недоступность валит prepare | Падение prepare разбирается по логу без перезапуска; зеркалирование — вне этапа |
| `owns3:dev` отсутствует | Интеграционная серия B4 требует репозиторий `/Users/demakaev/ZCodeProject/OwnS3` (внешний образ `owns3:dev`) | Предусловие B0; отсутствует — B4 не запускается, вопрос лиду |
| Перезапуск упавшего прогона | Повторный прогон стирает картину сбоя | Запрещено без согласования; телеметрия (`state-final.json`, docker-логи) снимается до любых удалений |
| Дрейф документации от канона | README/AGENTS перескажут `arch/` и разойдутся с ним | Правило части A: только операционные шаги и правила, механика — ссылками на `arch/startup-panel/**` и `arch/etcdnode/00-etcd-contract.md` |

## 5. Критерии готовности

- Документация: README.md и AGENTS.md обновлены по A1/A2; канон
  `arch/**` не пересказан (ссылки, не копии); правки ограничены README.md,
  AGENTS.md и незакоммиченной папкой `stage-3/` (план/ревью) — правок кода
  нет (проверка `git status --porcelain` в B0).
- Сборка: `/tmp/datacluster-stage3-build.log` — exit=0, warnings=0.
- Юниты: все 6 серий B2 — exit=0, Failed=0, Skip=0.
- Интеграция: `/tmp/datacluster-stage3-integration-etcdnode.log` — exit=0,
  Failed=0, Skip=0; docker после серии чист.
- Prepare: exit=0; оба образа существуют (image inspect exit=0).
- Приёмка: PUT 200 → POST 202 → `state-final.json` `"run":"Completed"` со
  всеми 11 шагами `"Ok"` (ветка `"Failed"` при зелёном прогоне не возникает;
  её зачистка панелью при возникновении — проверяется docker-фактами B6 до
  разбора); сеть `${NET}` есть; ровно 3 работающих
  `etcd-node-1..3`; `etcd-seed` отсутствует в `docker ps -a`; тома seed'а
  отсутствуют; повторный старт — шаг `already-running` `"Ok"` с `detail`
  «Контур уже запущен — действий не требуется», docker-факты не изменились;
  export.zip содержит
  `settings.json` + 5 tls-файлов; `POST /api/stop` → 200, панель `Exited`,
  контур не тронут; после зачистки — ни контейнеров, ни томов, ни сети,
  порт 5080 свободен.
- Логи всех прогонов в `/tmp/datacluster-stage3-*.log`.

## 6. Что НЕ проверяется

- `POST /api/import` (сквозной импорт ZIP) — не в приёмочном перечне
  задачи; покрыт юнит-тестами ZIP roundtrip (этап 2).
- UI в браузере (форма, таблица шагов, кнопки) — приёмка только через HTTP
  API; отдача статики косвенно видна в доступности `127.0.0.1:5080`.
- Запуск панели вне docker (self-stop 409) и поведение вне контейнера —
  юнит-покрытие этапа 2.
- Нестабильность/повторяемость: приёмочный прогон выполняется один раз;
  повтор — только при провале и после разбора.
- DR-слепки S3, swarm/multi-host, миграция существующих установок,
  админ-панель — вне задачи (спека §1).
- Правки `arch/**` и кода на этапе 3 не выполняются и, соответственно, не
  перепроверяются.

## 7. Решения и открытые вопросы

- **Интеграционная серия в приёмке.** Перечень лидера называет «все
  юнит-серии», но не интеграцию; спека §8 прямо включает её в приёмку
  («свежий Release build → юниты → prepare → интеграция → подъём панели
  compose → …»). Спека — источник истины для состава приёмки → серия B4 (после
  prepare B3) включена. Если лидер считает иначе — пункт снимается правкой плана до
  исполнения (исполнение не начиналось).
- **Правка `AGENTS.md`.** А1 запрещает агенту самовольно править проектный
  AGENTS.md; здесь правка — буква приказа лидера и пункт спеки §9 («Этап 3 —
  README/AGENTS обновления»), содержание сведено к правилам панели и
  приёмке. Спорных редакций правил не вносим: только то, что названо в
  задании.
- **Порядок export → stop.** ZIP забирается до self-stop: после останова
  панель недоступна, повторно выгрузить было бы нечем.
- **Зачистка после стопа — руками.** «Стоп» по канону контур не трогает;
  удаление контура (узлы, тома, сеть) — отдельный шаг B11 own-only по
  собранным спискам. Это штатная ручная гигиена после приёмки, а не
  выдуманный runbook-вариант штатной операции.
- Открытых вопросов, блокирующих план, нет.
