# Ревью плана этапа 5 — приёмка и документация (четвёртое, после N19/N24–N26)

Дата: 2026-12-19.
Вид ревью: план, повторное, полное (после правок высокой важности N19/N24
перечитывается весь план).
Предмет: `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/plan.md`
(коммит `b8c7d00`), спека §7.3/§7.4/§8, канон `arch/`, прошлый отчёт
(N1–N26), фактический код и конфиги, на которые ссылается план.
Ветка/worktree: `feat-datacluster-adminpanel`,
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel`.

## 1. Что сверялось и метод

- спека: §7.3 (приёмка), §7.4 (правила тестов), §8 (этап 5), а также §5–§6
  (поведение панели/EtcdNode, на которое опирается приёмка);
- план: целиком, §0–§8, T1–T18, на текущем коммите;
- канон: `arch/README.md`, `arch/startup-panel/01–05`, `arch/adminpanel/01–03`,
  `arch/etcdnode/00-etcd-contract.md`, `arch/etcdnode/07-api.md`,
  `arch/roadmap/README.md`, `arch/roadmap/infrastructure.md`;
- код/конфиги, на которые опирается план: `DataCluster.StartupPanel.Core`
  (`StartupOrchestrator`, `ContourCleanup`, `ContourHealth`,
  `AdminPanelSpecBuilder`, `SeedSpecBuilder`, `StartupZipCodec`, `TlsGenerator`,
  `StartupParameters(Store)`, `StepIds`, `PanelSelfStop`), `StartupPanel.Api`
  `Program.cs`, `DataCluster.AdminPanel.Api` (`Program.cs`, `Auth/AuthModule.cs`,
  `Inspection/*`, `Operations/*`, `Certs/CertificateCheckService.cs`),
  `AdminPanel.Core/Alerting/Rules/*`, `AdminPanel.Etcd/Workers/*`,
  `EtcdNode.App` (`Options.cs`, `Api/ApiModule.cs`,
  `Api/Operations/EffectiveConfig.cs`, `Api/Operations/RestartHandler.cs`),
  `EtcdNode.Core` (`EtcdNodeDriver`, `ManagedServiceProcess`,
  `EtcdNodeSpecBuilder`, `ApiTlsProcess`, `ApiTlsCertificateFactory`,
  `SettingsKeys`), `docker/adminpanel/Dockerfile`,
  `docker/startup-panel/Dockerfile`, `docker/etcdnode/Dockerfile` +
  `supervisord.conf`, `deploy/startup-panel/docker-compose.yml`,
  `frontend/package.json`, `frontend/src/App.tsx`;
- тесты/фикстуры: `EtcdContainerFixture`, `EtcdNodeEnvironment`,
  `EtcdMembershipEnvironment`, `EtcdNodeLiveLeaderEnvironment`,
  `SettingsFromEtcdTests`, `EtcdNodeServicesEnvironment`;
- документы: `README.md`, `AGENTS.md`, `arch/roadmap/infrastructure.md`;
- фактический формат вывода `dotnet test` проверен read-only по сохранённому
  логу `/tmp/datacluster-stage3-n3final-tests-startuppanel.log:4`
  (`Passed!  - Failed:     0, Passed:   110, Skipped:     0, Total:   110`).

Сборка, тесты, docker-прогоны и приёмка не запускались. Фактическое поведение
рантайма (тайминги старта/рестарта/ремонта, состояние алертов без S3,
победитель гонки ремонта, занятость портов на текущем хосте) чтением не
установлено. Вне объёма: `pg/**`, неизменённый код вне связей с планом.

## 2. Вердикт

**Принимается.**

Счётчики: Критично — 0, Высокая — 0, Средняя — 0, Низкая — 0, NIT — 0.
Открытых пунктов — 0.

N1–N26 закрыты; новых дефектов не выявлено. Правки N19 (формат `dotnet test`)
и N24 (положительные проверки «Стоп — только панель» только при `Completed`)
выполнены в точности и подтверждены фактическим кодом и логом. Успешный путь
приёмки исполним; выполнимость пути отказа подтверждена кодом оркестратора
(`ContourCleanup` в `catch`), а его положительные проверки теперь не
исполняются при `Failed`.

## 3. Проверка пунктов предыдущего ревью (N1–N26)

| Пункт | Важность | Статус | Доказательство |
|---|---|---|---|
| N1 | Критично | исправлено | T16 — импорт ZIP в новый запуск панели, старт нового контура на том же свободном `$NET`, 12/12 `Ok`, docker-факты и own-only зачистка (`plan.md:1204-1385`); T14 прямо разрешает старт после импорта (`plan.md:1061-1066`). |
| N2 | Критично | исправлено | T7 fail-fast по контейнерам и томам с префиксами `etcd-node-`/`etcd-seed` (`plan.md:431-441`); ожидание включает `etcd-node-8`/`etcd-seed-*` (`plan.md:470-472`). |
| N3 | Высокая | исправлено | T11 читает `/settings/mode` через `etcdctl` и требует `docker` (`plan.md:818-823`), effective-config — `docker.mode=Plain` (`plan.md:814-820`, `plan.md:877-879`); код: `Options.cs:58` (Plain-дефолт), `Options.cs:356` (mode читается, не применяется), `EffectiveConfig.cs:43`. |
| N4 | Высокая | исправлено | T11 и T13 поллят `20 × 5` с = 100 с (`nodeBootSec`) с явным Failed по истечении (`plan.md:859`, `plan.md:971`; assert после цикла). |
| N5 | Высокая | исправлено | 40 исполняемых bash-блоков начинаются с `set -euo pipefail`; 41-й — README-пример, приёмкой не исполняется (`plan.md:1428-1433`); T15/T16 объявлены выполняемыми при любом исходе (`plan.md:111-116`). |
| N6 | Высокая | исправлено | T15 снимает `contour-after-stop.txt` до `compose down` (`plan.md:1120-1124`), проверяет `adminpanel` Running+healthy и три узла (`plan.md:1166-1168`); T16 — то же (`plan.md:1330-1334`, `plan.md:1366-1368`). |
| N7 | Средняя | исправлено | T6 проверяет контейнеры `dcadm-` и сети `etcdn-`/`etcds-`/`etcdm-`/`etcdl-`/`datacluster-test-dcadm-` после AdminPanel и после EtcdNode (`plan.md:365-386`); имена фикстур подтверждены (`EtcdContainerFixture.cs:28-51`, `EtcdNodeEnvironment.cs:27`, `EtcdMembershipEnvironment.cs:23`, `EtcdNodeLiveLeaderEnvironment.cs:21`, `SettingsFromEtcdTests.cs:26`). |
| N8 | Средняя | исправлено | T10 запрашивает `/`, `/etcd`, `/workers`, `/alerts`, `/login` и требует пять `200` (`plan.md:685-690`); маршруты есть в `frontend/src/App.tsx:10-19`. |
| N9 | Средняя | исправлено | T15/T16 grep-ят docker-логи на пароль и приватные ключи без печати значений (`plan.md:1096-1097`, `plan.md:1312-1313`). |
| N10 | Средняя | исправлено | T17.2 оставляет только операционные правила и ссылку на `arch/adminpanel/README.md` (`plan.md:1437-1448`). |
| N11 | Средняя | исправлено | `[PHASE]` каждые 60 с и снятие docker-логов в T8 (`plan.md:538-539`), T11 (`plan.md:854`), T13 (`plan.md:951`, `plan.md:966`, `plan.md:998`), T16 (`plan.md:1256-1257`). |
| N12 | Низкая | исправлено | T4/T5 фиксируют статус `wwwroot` и восстанавливают `index.html` (`plan.md:290-302`, `plan.md:318-322`); T18.2 ассертит пустой `scope-wwwroot` (`plan.md:1563-1565`); `wwwroot/index.html` отслеживается git. |
| N13 | Низкая | исправлено | Каталог `/tmp/datacluster-stage5-<guid>/` и журнал `commands.log` (`plan.md:122`, `plan.md:135`, `plan.md:1442-1443`). |
| N14 | Низкая | исправлено | T13: `docker rm -f adminpanel` и `POST /api/start` одной командной строкой (`plan.md:942-944`). |
| N15 | Низкая | исправлено | T15: fallback `ss -ltn` при отсутствии `lsof` (`plan.md:459`, `plan.md:1188-1190`). |
| N16 | Низкая | исправлено | T7: `HOST_NAME` непуст и не `localhost` (`plan.md:463-465`). |
| N17 | Высокая | исправлено | T14 сравнивает `connectionType` через `ascii_downcase` (`plan.md:1040`); код сериализует `Unix` (`DockerSettings.cs:10-18`). |
| N18 | Высокая | исправлено | T15/T16 снимают health только у `adminpanel`; у `etcd-node-*` — `Name/Status` без `.State.Health` (`plan.md:1085-1090`, `plan.md:1120-1124`, `plan.md:1330-1334`). |
| N19 | Высокая | исправлено | T3/T18: `grep -E 'Failed:[[:space:]]+0'` и `Skipped:[[:space:]]+0` (`plan.md:252-255`, `plan.md:1580-1581`); фактический вывод — `Passed!  - Failed:     0, ...` (`/tmp/datacluster-stage3-n3final-tests-startuppanel.log:4`), regex совпадает. |
| N20 | Высокая | исправлено | Отчёт создаётся до гейта (`plan.md:1520-1521`); объём — по рабочему дереву: `git diff` без `..HEAD`, `git ls-files --others`, `git status -uall` (`plan.md:1523-1571`); повторный гейт (`plan.md:1591-1596`). |
| N21 | Средняя | исправлено | T6 проверяет чистоту после AdminPanel-серии (до EtcdNode) и после EtcdNode-серии (`plan.md:365-386`). |
| N22 | Средняя | исправлено | README: выделенный хост и предупреждение о префиксной зачистке `cleanup-repeat` (`plan.md:1413-1417`). |
| N23 | Низкая | исправлено | T17.1 перечисляет реальные каталоги `src/DataCluster.AdminPanel.{Api,Core,Etcd}` (`plan.md:1396-1398`); каталоги существуют. |
| N24 | Высокая | исправлено | T15/T16: положительные проверки «Стоп — только панель» под `run_completed`/`second_run_completed` (`plan.md:1099-1102`, `plan.md:1163-1170`, `plan.md:1314-1317`, `plan.md:1363-1370`); телеметрия, self-stop, own-only зачистка и clean-assert остаются безусловными; статус берётся из `state-final.json`/`second-state-final.json`. |
| N25 | Средняя | исправлено | README: `POST /api/stop` — только панель, `compose down` — панель и её сеть, контур — own-only зачистка (`plan.md:1413-1419`); совпадает с каноном (`arch/startup-panel/README.md:73`) и кодом (`StartupPanel.Api/Program.cs:72-80`). |
| N26 | Низкая | исправлено | Из содержимого README/AGENTS убраны `T7` и «показать diff лиду»; проверка чужих объектов описана операционно (`plan.md:1413-1416`), показ diff вынесен в исполнительский шаг вне документа (`plan.md:1450-1452`). |

## 4. Открытые пункты

Нет. Новых дефектов не выявлено.

## 5. Проверка приёмки по существу

- **Fail-fast и чужие объекты.** T7 останавливает приёмку при чужих
  контейнерах `startup-panel`/`adminpanel`/`etcd-node-*`/`etcd-seed*`, их
  томах, занятых 5080/7080, пустом или `localhost` `HOST_NAME`
  (`plan.md:431-465`); чужие объекты не удаляются.
- **100 с.** Рестарт и ремонт ограничены 20 × 5 с = 100 с с явным Failed
  (`plan.md:859`, `plan.md:971`); бюджеты продукта не меняются.
- **Импорт ZIP → повторный старт.** T14 проверяет архив (7 записей:
  `settings.json` + 6 `tls/`, открытый пароль, `tlsMode=Import`) и импорт без
  старта (`plan.md:1018-1068`); T16 импортирует архив в новый запуск панели и
  поднимает новый контур на свободном `$NET` до `Completed` с 12/12 `Ok`
  (`plan.md:1204-1385`).
- **«Стоп — только панель».** T15 при `Completed` требует `stop=200`,
  остановленный контейнер панели и живой контур (adminpanel healthy + три
  узла running) (`plan.md:1163-1168`); при `Failed` этот блок не исполняется.
- **HTTPS/curl -k, cookie, страницы/API.** T10: HTTPS `/api/healthz` — 200,
  HTTP — не 200; неверный пароль — 401, верный — 204 и cookie
  `datacluster_adminpanel_session` (`plan.md:641-671`); 4 API (`overview`,
  `etcd`, `workers`, `alerts`) — 200 (`plan.md:676-682`); SPA-маршруты `/`,
  `/etcd`, `/workers`, `/alerts`, `/login` — 200 (`plan.md:685-690`).
- **Member list/alarms, 9 алертов.** T10 требует `.members|length==3`,
  `.alarms|length==0`, `.nodes|length==3`, одного лидера
  (`plan.md:713-714`), каталог ровно 9 `KindName` и их наличие в каноне и коде
  (`plan.md:742-751`), массивы алертов и фильтры severity/kind
  (`plan.md:726-737`).
- **N/рестарт/effective-config.** T11: `PUT /api/etcd/config {"nodes":3}` —
  200; effective-config — 200 с `docker.mode=Plain`, `nodeBootSec=100`,
  `scanIntervalSec=5`; `/settings/mode=docker` через `etcdctl`; рестарт
  лидера — 202, тот же ID с выросшим `RestartCount`, member list 3, один
  лидер, все узлы `RUNNING`, три healthy-инстанса (`plan.md:800-884`).
- **Ремонт.** T13 удаляет `adminpanel` при живых узлах, повторный «Старт»
  даёт 202 и `Completed` (`already-running` с «уже запущен»), панель
  Running+healthy, ID панели новый, ID узлов не изменились, повторный вход
  работает (`plan.md:930-1016`).
- **Зачистка и ассерт.** T15/T16 снимают docker-факты и логи до удаления,
  делают self-stop, own-only удаление контейнеров/томов/сети и проверяют
  пустой `clean-assert.txt` и свободные порты (`plan.md:1071-1201`,
  `plan.md:1304-1378`); после каждой интеграционной серии — проверка чистоты
  (`plan.md:365-386`).
- **Положительные проверки только при `Completed`.** T15/T16 исполняют блок
  «Стоп — только панель» только при `run_completed`/`second_run_completed`
  (`plan.md:1099-1102`, `plan.md:1163-1170`, `plan.md:1314-1317`,
  `plan.md:1363-1370`).
- **Документация.** T17 обновляет только `README.md`, `AGENTS.md` и
  `arch/roadmap/infrastructure.md` (`plan.md:1387-1462`); README получает
  AdminPanel, 12 шагов, три образа, корректное описание self-stop/зачистки;
  AGENTS — операционные правила без пересказа канона; из roadmap удаляется
  реализованный `t03`, `t04` остаётся; grep-гейты истории/5050/t03 достижимы
  на текущем содержимом (`plan.md:1470-1495`).
- **Формальные требования.** `TBD`/«разобраться по месту»/«при необходимости»
  в плане нет; задачи T1–T18 упорядочены; объём ограничен тремя документами и
  артефактами `docs/superpowers` (`plan.md:1649-1668`); у необратимых шагов
  (удаление контура) есть fail-fast/guard и идемпотентная зачистка; риски
  описаны с обнаружением (`plan.md:1629-1648`).

## 6. Что не проверено

- Фактические тайминги старта, рестарта и ремонта на живом docker-хосте
  (T8/T11/T13/T16) — только бюджеты плана, не измерение.
- Docker-факты хоста: свободны ли 5080/7080 и нет ли чужих `etcd-node-*`/
  `etcd-seed*`/`adminpanel`/`startup-panel` — T7.
- Фактическое состояние алертов без S3 (`etcd-snapshot-export-failed`/`-stale`)
  — ожидаемое поведение по спеке, проверяется T10.
- Какая ветвь выиграет гонку ремонта (старт-панель или лидер EtcdNode) —
  T13; критерий не зависит от победителя.
- Доступ с другой физической машины: проверяется non-loopback адрес на
  docker-хосте; отдельный внешний клиент в план не входит.
- Возможный риск `adminpanel` healthcheck (интервал 30 с, 3 retry) уложиться
  в `nodeBootSec`=100 с — вынесен в §5 плана как риск с фиксацией таймингов
  `panel-ready`, код/бюджеты на этапе 5 не меняются.

## 7. Итог

Правки N19 и N24–N26 выполнены; N1–N23 по-прежнему закрыты. Открытых пунктов
нет, блокеров нет. План принимается к исполнению: успешный путь §7.3 покрыт
исполнимыми шагами, зачистка и ассерт чистоты own-only, положительные
проверки «Стоп — только панель» не исполняются на упавшем прогоне.
