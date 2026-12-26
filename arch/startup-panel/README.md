# StartupPanel — панель старта контура

Уровень 2. Описание компонента, его обязанностей и перечень функций.
Детали — в документах уровня 3: [01-module.md](01-module.md) (модуль и
ограничения), [02-api.md](02-api.md) (HTTP API), [03-startup-process.md](03-startup-process.md)
(state machine старта), [04-tls-zip.md](04-tls-zip.md) (TLS и ZIP),
[05-deployment.md](05-deployment.md) (развёртывание).

## 1. Назначение

**StartupPanel** — веб-панель управляемого старта контура DataCluster на
чистом docker-хосте: сама поднимает etcd-контур (сеть, TLS, seed-контейнер
`etcdNode` (пароль etcd оператора передаётся seed'у бутстрап-вызовом
`POST /api/etcd/password` —
[03-startup-process.md](03-startup-process.md) §3), доводка
managed-состава, вывод и удаление seed) и проверяет работающий контур. Etcd — единая точка правды конфигурации: seed пишет
свой env-конфиг в `/settings/**`
([etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §5),
managed-узлы читают его из etcd ([etcdnode/01-agent.md](../etcdnode/01-agent.md) §3).

## 2. Обязанности

- Принять от оператора параметры старта (сеть, N managed-узлов, пароль,
  пароль etcd (`etcdPassword` — [02-api.md](02-api.md) §2),
  режим TLS, docker-подключение — способ unix/tcp/ssh + endpoint/TLS/SSH,
  [02-api.md](02-api.md) §2.1) и держать настройки ТОЛЬКО в памяти
  (перенос — ZIP export/import, [04-tls-zip.md](04-tls-zip.md)).
- Сгенерировать per-install TLS-пакет (CA `datacluster-install-ca` с его
  закрытым ключом, серверный и клиентский серты, самоподписанный HTTPS-серт
  панели) и временный CA с бутстрап-клиентским сертом панели
  ([04-tls-zip.md](04-tls-zip.md) §1) или принять импортированный.
- Исполнить процесс старта контура из 13 шагов
  ([03-startup-process.md](03-startup-process.md)) целиком через docker API:
  сеть, seed-контейнер, бутстрап-вызов пароля etcd seed'у, ожидание
  bootstrap и managed-состава, готовность управляемой админ-панели, удаление
  seed, финальная проверка.
- Показать оба образа контура (`datacluster/etcdnode:dev` и
  `datacluster/adminpanel:dev`) и проверить docker-соединение
  (версия/архитектура демона) по параметрам подключения (секции UI
  «Docker-подключение» и «Образы», `GET /api/images`, `POST /api/check`) —
  тот же docker-факт используется шагом `docker-check` ([02-api.md](02-api.md) §2.2).
- Показывать online-статусы 13 шагов старта; сообщать «уже запущено»;
  при живых узлах ремонтировать панель; при ошибке шага — штатная зачистка,
  кроме неудачи ремонта панели. Проверяемая/поднимаемая админ-панель —
  [../adminpanel/README.md](../adminpanel/README.md).
- Остановить саму себя по команде «Стоп» (self-stop); контур панель не
  трогает.

## 3. Функции (endpoints)

| Endpoint | Назначение |
|---|---|
| `GET/PUT /api/startup` | чтение/сохранение параметров формы |
| `GET /api/state` | состояние прогона старта, живой docker-факт контура (`contourAlive`) и статусы 13 шагов |
| `POST /api/start` | запуск процесса старта (одновременно один прогон) |
| `POST /api/stop` | self-stop контейнера панели |
| `GET /api/export` | выгрузка настроек + сертов в ZIP |
| `POST /api/import` | загрузка ZIP (настройки + серты) |
| `GET /api/images` | список образов контура (`datacluster/etcdnode:dev` и `datacluster/adminpanel:dev`) |
| `POST /api/check` | проверка docker-соединения (версия/архитектура демона) и обоих образов по параметрам подключения |

Полные контракты — [02-api.md](02-api.md); статическая страница —
`wwwroot/index.html` (форма, кнопки «Старт»/«Стоп», таблица шагов,
Export/Import, автосохранение параметров в память, проверка полноты
параметров перед стартом, ссылка на админ-панель после старта —
[02-api.md](02-api.md) §4).

## 4. Ограничения

- Панель — контейнер `datacluster/startup-panel:dev` ВНЕ сети ДЦ; доступ к
  docker ТОЛЬКО через `docker.sock` ([01-module.md](01-module.md)); развёртывание —
  [05-deployment.md](05-deployment.md).
- Панель не имеет сетевого доступа к контуру: статусы шагов вычисляются
  ТОЛЬКО docker-фактами; обращения к API узлов запрещены, ЕДИНСТВЕННОЕ
  исключение — бутстрап-вызов `POST /api/etcd/password` к seed по host
  loopback ([01-module.md](01-module.md) §4,
  [03-startup-process.md](03-startup-process.md) §3).
- Настройки — только в памяти: без volume, без сохранения на диск
  (изменения формы записываются автоматически); «Стоп» теряет их
  (восстановление — ZIP import); пароль и ключи не логируются.
- Пороги/циклы/слепки панелью не редактируются — всегда дефолты канона
  ([etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §5).
- Публикация ТОЛЬКО `127.0.0.1:5080`; логина нет.
- «Стоп» останавливает ТОЛЬКО контейнер панели; контур панель не трогает.
