# StartupPanel — процесс старта

Уровень 4-подобный документ компонента (родитель — [README.md](README.md);
endpoints — [02-api.md](02-api.md); модуль — [01-module.md](01-module.md)).
Процесс старта контура: состояния прогона, состояния шага, фиксированный
перечень 13 шагов с docker-фактами завершения, зачистка при ошибке, «Стоп».

Исполнитель — `StartupOrchestrator` (Core): фоновый поток, одновременно
один прогон; дедлайны ожиданий — ТОЛЬКО дефолты канона: `nodeBootSec`
(100 с) для ожиданий фаз, опрос — `scanIntervalSec` (5 с). Новых численных
бюджетов процесс не вводит.

## 1. Состояния прогона (`run`)

| Состояние | Условие входа | Что показывает UI | Переходы |
|---|---|---|---|
| `Idle` | старт панели; после зачистки упавшего/завершённого прогона при новом `POST /api/start` | кнопка «Старт» активна, шаги `Pending` | `POST /api/start` → `Running` |
| `Running` | прогон принят оркестратором (параметры валидны, второго прогона нет) | шаги обновляются online, «Старт» неактивен (409) | все 13 шагов `Ok` → `Completed`; ошибка шага → `Failed` |
| `Completed` | шаг `verify` закрыт: сеть есть, ровно N работающих `etcd-node-*`, seed отсутствует, `adminpanel` Running и docker-health `healthy` | все шаги зелёные; сообщение шага `already-running` — «—» | новый `POST /api/start` → `Running` (шаг `already-running` сообщит «уже запущено») |
| `Failed` | любой шаг вернул ошибку (docker-факт недостижим в свой дедлайн или операция failed) | шаг `Failed` с текстом ошибки в `detail`, остальные — как есть | обычная штатная зачистка (§4); исключение — неудача ремонта панели в шаге `already-running`: зачистки нет |

## 2. Состояния шага (`steps[*].state`)

| Состояние | Условие | UI |
|---|---|---|
| `Pending` | шаг ещё не начат (прогон не дошёл) | серый «ожидает» |
| `Running` | шаг исполняется (включая поллинг-ожидание в дедлайн) | синий «выполняется» |
| `Ok` | docker-факт завершения шага достигнут (см. таблицу §3) | зелёный |
| `Failed` | операция вернула ошибку либо дедлайн ожидания истёк; `detail` — причина; прогон → `Failed` + зачистка (§4), кроме неудачи ремонта панели в `already-running` | красный |

## 3. Фиксированные 13 шагов (порядок канона)

| # | id | Действие | Docker-факт завершения (`Ok`) |
|---|---|---|---|
| 1 | `docker-check` | ping демона и проверка обоих образов по параметрам docker-подключения формы ([02-api.md](02-api.md) §2.1) — тот же движок и механизм, что у `POST /api/check`; весь прогон старта работает через ЭТОТ движок | ping успех И образы `datacluster/etcdnode:dev` и `datacluster/adminpanel:dev` есть; отсутствие любого — `Failed` ДО создания чего-либо |
| 2 | `already-running` | расчёт предиката здоровья ([03-startup-process.md](03-startup-process.md) §1) и ветви (а)–(в) ниже | ветвь ниже |
| 3 | `cleanup-repeat` | own-only зачистка остатков прежней неудачи: контейнеры/тома/сеть (§4), идемпотентно | зачистка завершилась без ошибки |
| 4 | `network` | ensure сети из формы | сеть существует/создана (409 = успех) |
| 5 | `tls-settings` | проверка ДВУХ паролей нового контура (пароль контура и пароль etcd); TLS: генерация пакета ([04-tls-zip.md](04-tls-zip.md)) или уже импортированный; временный CA и бутстрап-клиентский серт ([04-tls-zip.md](04-tls-zip.md) §1); сборка env seed'а (`SeedSpecBuilder`) | пакет и временный CA в памяти готовы, env seed'а собран |
| 6 | `seed-create` | создание и старт контейнера `etcd-seed` (env `ETCDNODE_*` + TLS PEM — состав env, включая `ETCDNODE_BOOTSTRAP_CA_PEM`, — [../etcdnode/01-agent.md](../etcdnode/01-agent.md) §3; сеть формы; docker.sock; временные тома seed'а; ПУБЛИКАЦИЯ API только на host loopback `127.0.0.1:<host-port>:8080`, host-port — динамический свободный; иных host-портов нет; хост-порт выделяет docker эфемерной привязкой `HostIp=127.0.0.1`, `HostPort=""`; фактический порт панель читает из inspect `NetworkSettings.Ports["8080/tcp"]`; привязка 8080 вне `127.0.0.1` — `Failed` шага `etcd-password` без вызова API; отсутствие loopback-привязки — повтор inspect в шаге `etcd-password` до дедлайна, затем `Failed`) | контейнер создан и стартован (start 304 = успех) |
| 7 | `etcd-password` | вызов `POST /api/etcd/password` к API seed по `https://host.docker.internal:<host-port>/api/etcd/password` через хост-шлюз ([05-deployment.md](05-deployment.md) §2) с бутстрап-клиентским сертом CN `seed`, подписанным временным CA (клиентская сторона mTLS; правила приёма — [../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §4); серверный серт seed проверяется бутстрап-клиентом по CA контура из install-пакета (не по временному CA, системное доверие не используется), имя — `host.docker.internal`; тело и коды — [../etcdnode/07-api.md](../etcdnode/07-api.md) §2; повторный вызов при том же прогоне не требуется: 200 идемпотентен ([../etcdnode/10-etcd-auth.md](../etcdnode/10-etcd-auth.md) §5); дедлайн `nodeBootSec`, опрос `scanIntervalSec`: 200 → `Ok`; 400/409 и любой иной не-200 HTTP-ответ → `Failed` сразу; сетевые/TLS-ошибки без HTTP-ответа и отсутствие фактической loopback-привязки порта в inspect — повтор до дедлайна, исчерпание → `Failed`; `detail` БЕЗ пароля и PEM | HTTP 200 на вызов |
| 8 | `etcd-init` | ожидание: bootstrap seed'а дошёл до доводки состава | появился первый РАБОТАЮЩИЙ managed-контейнер `etcd-node-*` (bootstrap-запись сделана, лидер доводит состав); дедлайн `nodeBootSec`, опрос `scanIntervalSec` |
| 9 | `managed-nodes` | ожидание | все N контейнеров с префиксом `etcd-node-` Running (формат managed-имени — [../etcdnode/04-placement.md](../etcdnode/04-placement.md) §2.1); дедлайн `nodeBootSec`, опрос `scanIntervalSec` |
| 10 | `panel-ready` | ожидание управляемой панели | контейнер `adminpanel` Running И docker-health `healthy`; дедлайн `nodeBootSec`, опрос `scanIntervalSec` |
| 11 | `seed-exit` | ожидание штатного self-stop seed'а (самовывод seed'а — «вывод и удаление seed» в родительском [README.md](README.md) §1); после остановки контейнера docker порт бутстрап-публикации не транслирует — публикация снимается вместе с остановкой (§3, абзац о публикации) | контейнер `etcd-seed` Exited; дедлайн `nodeBootSec`, опрос `scanIntervalSec` |
| 12 | `seed-remove` | удаление остановленного контейнера `etcd-seed` и его временных томов | контейнера нет (404 = успех), тома seed'а удалены |
| 13 | `verify` | финальная проверка | сеть существует, ровно N работающих `etcd-node-*`, `etcd-seed` отсутствует, `adminpanel` Running и docker-health `healthy` |

Публикация API seed на host loopback вводится при создании контейнера
(`seed-create`) и активна на время всего сид-процесса — бутстрап auth и
учётки `root`, записи ключей, доводка managed-состава, передача
лидерства, самовывод seed из member list; снимается ВМЕСТЕ С ОСТАНОВКОЙ
контейнера (`seed-exit`): у остановленного контейнера docker порт не
транслирует, отдельной операции «снять публикацию» нет; окно публикации —
только host loopback; правила приёма на стороне seed —
[../etcdnode/01-agent.md](../etcdnode/01-agent.md) §2.

Временный бутстрап-материал панели (`BootstrapTlsPackage`: временный CA, его
закрытый ключ, бутстрап-клиентский серт/ключ CN `seed`) очищается из памяти
панели по завершении прогона — и при успехе, и при ошибке (`ClearBootstrap` в
завершении `RunAsync`); seed получает в env только публичную часть временного
CA и держит её в памяти до своей остановки. При `already-running` шаг
`etcd-password`, как и `tls-settings`, не исполняется; API seed не вызывается.

Детализация шага `tls-settings`: пустой пароль при новом контуре →
`Failed` с `detail` «пароль обязателен»; пароль etcd (`etcdPassword`) —
второй обязательный пароль нового контура (пустой — `Failed`, `detail`
«пароль etcd обязателен»; передача seed'у — шаг `etcd-password`); пароль
превращается в хэш по
контракту [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
§7. TLS-пакет включает ключ CA и серт панели; env seed'а содержит
`ETCDNODE_API_TLS_CLIENT_CA_KEY`,
`ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH`,
`ETCDNODE_ADMINPANEL__TLS__CERT`, `ETCDNODE_ADMINPANEL__TLS__KEY` — и,
помимо нынешнего списка, `ETCDNODE_BOOTSTRAP_CA_PEM` (публичная часть
временного CA) и серверный TLS-материал с SAN-каноническим набором
([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
§1 «Параметры выпуска сертов API»;
[04-tls-zip.md](04-tls-zip.md) §1). Пароль etcd в env НЕ входит.

Внутренний клиентский серт CN `etcdnode` (EKU `clientAuth`, подписан CA
контура) выпускается панелью из `CaKeyPem` на КАЖДОМ `tls-settings` (включая
режим `Import`) и передаётся seed'у в env
`ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY`; в ZIP он не
входит ([04-tls-zip.md](04-tls-zip.md) §1). Серверный TLS-материал
(`ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA`) и `ETCDNODE_API_TLS_CLIENT_CA_KEY`
остаются в env seed'а; `ETCDNODE_BOOTSTRAP_CA_PEM` — публичная часть
временного CA. Приватный ключ временного CA (`BootstrapCaKeyPem`) и
бутстрап-клиентский серт/ключ панели CN `seed` в env seed'а не передаются.

Ветви шага `already-running`:

- (а) предикат истинен → `Ok` с `detail` «Контур уже запущен», прогон сразу
  `Completed`, шаги 3–13 не исполняются;
- (б) managed-узлы работают, но панели нет, она не Running или docker-health
  не `healthy` → ремонт: ensure контейнера `adminpanel` канонической спекой
  сервиса ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
  §6.1; есть — `start`, нет — `create`, 409 имени = успех; конкуренция с
  лидером EtcdNode безопасна), затем ожидание docker-health `healthy` в
  бюджете `nodeBootSec` с опросом `scanIntervalSec`. Успех → `Ok`
  «уже запущено» и `Completed`; неудача → `Failed` с причиной БЕЗ зачистки
  (живой контур не уничтожается); пароль etcd не передаётся и не
  валидируется: контур уже аутентифицирован в etcd, панель пароль не
  хранит по итогам прогона;
- (в) managed-узлы не работают → `Ok` с `detail` «не запущен» и обычный
  прогон с шага `cleanup-repeat`.

Имена шагов-объектов: managed — префикс `etcd-node-` (формат —
[../etcdnode/04-placement.md](../etcdnode/04-placement.md) §2.1; точных
предсказуемых имён нет), сеть — из формы (дефолт `datacluster-contour`);
образ managed/seed — фиксированный `datacluster/etcdnode:dev`.

## 4. Зачистка при ошибке и идемпотентность

Ошибка любого шага (результат операции failed ИЛИ истёкший дедлайн
ожидания) → оркестратор выполняет ПОЛНУЮ own-only зачистку созданного этим
прогоном, КРОМЕ неудачи ремонта панели в шаге `already-running` — в этом
случае зачистки нет, потому что живой контур не уничтожается:

1. контейнеры `etcd-seed`, `etcd-node-*` и `adminpanel` (remove force;
   404 = успех);
2. тома managed-узлов по префиксу `etcd-node-*` с содержимым `-data`/
   `-snapshots` и временные тома seed'а (404 = успех);
3. сеть контура (404 = успех; «active endpoints» — контейнеры уже удалены
   шагом 1).

После зачистки прогон → `Failed` (текст ошибки — `lastError` и `detail`
упавшего шага). Повторный «Старт» возможен: шаг `cleanup-repeat` идемпотентно
удаляет остатки, если что-то уцелело. Панель трогает только свои точные
префиксы (`etcd-seed`, `etcd-node-*`, тома managed-узлов по префиксу
`etcd-node-*` с `-data`/`-snapshots`, тома seed'а, `adminpanel`, сеть из формы)
— чужие объекты docker не затрагиваются; формат managed-имени —
[../etcdnode/04-placement.md](../etcdnode/04-placement.md) §2.1.

Идемпотентность всех удалений: 404 = успех (объекта уже нет).

## 5. «Стоп» — self-stop панели

- Команда `POST /api/stop` возвращает ответ ДО останова (обещание
  остановиться после завершения обработки запроса).
- Имя своего контейнера панель берёт из окружения (имя/hostname
  контейнера; Dockerfield задаётся compose `container_name: startup-panel`).
- Останов — штатный stop через фасад СВОЕГО контейнера; грейс-период
  останова — канонический тик `ScanIntervalSec` (нового бюджета self-stop не
  вводится); контур (сеть, узлы, тома) панель НЕ трогает.
- Запуск вне docker-контейнера (нет признака имени/hostname) — сообщение
  об ошибке «панель запущена вне docker — self-stop недоступен», действий
  нет.
- Compose панели — БЕЗ `restart`-политики ([05-deployment.md](05-deployment.md)):
  иначе self-stop бессмыслен.
