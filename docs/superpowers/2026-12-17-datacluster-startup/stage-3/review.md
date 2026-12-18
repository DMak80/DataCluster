# Ревью кода — этап 3 (документация и приёмка панели старта)

- Вид: ревью кода (документация + приёмочные доказательства), первое, дата: 2026-12-18.
- Ревьюится: незакоммиченный дифф на HEAD `44868fb` (`AGENTS.md`, `README.md`) против
  `spec.md` (разделы 6–9) и `stage-3/plan.md`; приёмочные доказательства по логам
  `/tmp/datacluster-stage3-*` (только чтение, ничего не запускалось).

## Чек-лист проверок и результаты

1. **Отсутствие правок кода вне docs** — ОК. `git status --porcelain`: только
   `M AGENTS.md`, `M README.md`, `?? docs/superpowers/2026-12-17-datacluster-startup/stage-3/`
   (план/ревью этапа — легальный артефакт по предусловию B0). Дифф — 2 файла,
   +59/−1; `src/**`, `docker/**`, `deploy/**`, `arch/**` не тронуты.
2. **README против спеки §6–7 и плана A1** — ОК. Структура репозитория дополнена
   (README.md:12–18): `docker/startup-panel/`, `src/DataCluster.StartupPanel.*`,
   `deploy/startup-panel/`, ссылка на канон. Раздел «Панель старта» (README.md:74–110):
   назначение одной фразой + ссылки на `arch/startup-panel/03-startup-process.md`
   и `02-api.md`; сборка через `DataCluster.E2ePrepare` (оба образа), запуск
   `deploy/startup-panel/docker-compose.yml`, `127.0.0.1:5080` без логина,
   сеть контура создаёт панелью сама; API-последовательность PUT→POST→поллинг
   state; ZIP-состав; self-stop с ручным гашением контура. Блок «Etcd — источник
   конфигурации» — два предложения + ссылки на `00-etcd-contract.md` §5 и
   `01-agent.md`, ключи `/settings/**` не пересказаны. Канон не дублируется,
   исторических пассажей нет.
3. **AGENTS.md против плана A2** — ОК. Один ⚠️-блок «Панель старта» (AGENTS.md:46–62)
   добавлен сразу после блока «Компоненты … ТОЛЬКО в docker» — по плану; содержание
   дословно соответствует пунктам A2 (docker-only, docker.sock, 127.0.0.1:5080,
   без логина, память+ZIP, self-stop, конфигурация из etcd `/settings/**`,
   порядок приёмки, путь логов). Пересказа канона и дублей нет; правка
   санкционирована заданием лидера и спекой §9 (зафиксировано в plan.md §7).
4. **B0 предусловия** — ОК. `pre.log`: HEAD=44868fb, статус совпадает с текущим,
   OwnS3 есть; `port5080.log`: exit=1 (порт свободен); `docker-before.log`: нет
   `etcd-seed`/`etcd-node-*`/`datacluster-contour-*`/`startup-panel` (чужие —
   только some-redis/some-postgres).
5. **B1–B4 серии** — ОК, без скипов и ослаблений. build: exit=0; 6 юнит-серий:
   exit=0, Failed=0, Skipped=0 (итоги 246/33/70/70/98/28 passed); prepare exit=0,
   оба image-inspect exit=0; интеграция EtcdNode: Passed 43, Failed 0, Skipped 0,
   exit=0; `docker-after-integration.log` — ps/net пусты.
6. **B5–B7 старт контура** — ОК. `panel-port.log`: единственная публикация
   `8080/tcp -> 127.0.0.1:5080`; `state-initial.json`: `"run":"Idle"`;
   `state-final.json`: `"run":"Completed"`, 11 шагов, все `"Ok"`
   (docker-check, already-running, cleanup-repeat, network, tls-settings,
   seed-create, etcd-init, managed-nodes, seed-exit, seed-remove, verify —
   соответствует 11 шагам спеки §6); `net.json`: сеть
   `datacluster-contour-531b3bb29c1549dc91b6852a33394aa3` существует, 3 узла;
   `nodes.log`: ровно etcd-node-1..3; `seed.log`: пуст (`etcd-seed` отсутствует
   в `docker ps -a` — остановлен и удалён); в cleanup-списке 6 томов
   `etcd-node-*-{data,snapshots}` (томов seed'а нет).
7. **B8 «уже запущено»** — ОК. `post-start-repeat.log`: HTTP 202;
   `state-repeat.json`: шаг `already-running` `"Ok"` с detail «Контур уже запущен —
   действий не требуется» — совпадает с фактическим текстом оркестратора
   (`src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs:123`);
   docker-факты не изменились (3 узла, сеть, seed'а нет — `contour-after-stop.log`).
8. **B9 export** — ОК. `export.log`: curl exit=0, unzip: ровно 6 файлов —
   `settings.json` + `tls/ca.pem`, `tls/server.crt`, `tls/server.key`,
   `tls/client.crt`, `tls/client.key`.
9. **B10 stop** — ОК. `post-stop.log`: HTTP 200 `{"stopping":true}`;
   `panel-running.log` пуст, `panel-status.log`: `startup-panel Exited (137)`;
   телеметрия `panel-container.log` снята до удаления; контур после стопа не
   тронут (`contour-after-stop.log`: сеть + 3 узла, seed_count=0).
10. **B11–B12 зачистка и чистота** — ОК (с отклонением B11, см. пункт 1 замечаний).
    `docker-after.log`: нет `etcd-seed`, `etcd-node-*`, `${NET}`, `startup-panel`
    и сети `startup-panel_default`; порт 5080 свободен (`port5080_exit=1`).
    Сеть удалена явно (`rm_net_exit=0`), compose down удалил панель и её сеть.
11. **Скипы/ослабления** — отсутствуют: все серии Skipped=0, ветка Failed в
    прогоне не возникала, ручных удалений до телеметрии нет (порядок
    экспорт→стоп→телеметрия→зачистка соблюдён).

## Замечания

1. **[NIT] План B7/B11: exit-код дописывается в файл, используемый как список
   аргументов `docker volume rm`**
   - **Где:** `stage-3/plan.md` §B7 (`echo exit=$? >> …volumes.log`) и §B11
     (`docker volume rm $(cat /tmp/datacluster-stage3-volumes.log)`).
   - **Почему дефект:** при буквальном исполнении плана `$(cat volumes.log)`
     включает строку `exit=0`, docker получает лишний аргумент и команда
     завершается с ошибкой — это видно в `cleanup.log`: «Error response from
     daemon: get exit=0: no such volume», `rm_volumes_exit=1`.
   - **Последствие:** отсутствует — все 6 реальных томов удалены, B12 чист,
     own-only не нарушен (лишний аргумент не маска, а невалидное имя).
     Отклонение от плана — не расширение, а буквальное исполнение дефектной
     команды; плану на будущее: exit-код писать в отдельный файл, список томов
     держать чистым.
   - **Доказательство:** `/tmp/datacluster-stage3-cleanup.log` (цитата выше);
     `/tmp/datacluster-stage3-docker-after.log` — томов `etcd-node-*` нет.

## Вердикт

**Принимается.** Критично: 0. Высокая: 0. Средняя: 0. Низкая: 0. NIT: 1
(дефект команды B11 в плане, последствия не имеет, приёмка этим не искажена).

Непроверенное чтением: поведение UI в браузере и сквозной `POST /api/import` —
вне приёмочного перечня плана (§6), не проверялось.
