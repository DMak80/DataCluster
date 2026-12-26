# StartupPanel — HTTP API

Уровень 3. Контракты endpoints (родитель — [README.md](README.md);
состояния прогона — [03-startup-process.md](03-startup-process.md)).

## 1. Общее

- Bind: локальный запуск — `127.0.0.1:5080`; в контейнере —
  `http://0.0.0.0:8080` (`ASPNETCORE_URLS` образа); наружу — только
  публикация compose `127.0.0.1:5080:8080` ([05-deployment.md](05-deployment.md)).
- Без логина и авторизации: доступен только с localhost хоста.
- JSON: енумы — строками (`JsonStringEnumConverter`); static — `wwwroot`.
- Ошибки — кодом HTTP (`400` валидация, `404` нет объекта, `409` конфликт
  прогона); тело — `ProblemDetails`-совместимый JSON с сообщением.

## 2. Endpoints

| Endpoint | Метод | Назначение | Успех | Ошибки |
|---|---|---|---|---|
| `/api/startup` | GET | текущие параметры формы (включая `password`, `etcdPassword` — вход без эха, хранится только в памяти — и docker-подключение §2.1) плюс `tlsPresent` (есть ли TLS-пакет в памяти панели) | 200 `StartupParameters` + `tlsPresent` | — |
| `/api/startup` | PUT | заменить параметры (валидация: сеть непустая, N 1..7, docker-подключение §2.1; пустой `password` и пустой `etcdPassword` допускаются) | 200 сохранённые | 400 |
| `/api/state` | GET | состояние прогона + доска шагов (§3) | 200 `RunStateDto` | — |
| `/api/start` | POST | запустить прогон старта ([03-startup-process.md](03-startup-process.md)) | 202 `RunStateDto` (прогон `Running`) | 409 — прогон уже идёт; 400 — параметры невалидны |
| `/api/stop` | POST | self-stop контейнера панели (ответ уходит ДО останова) | 200 (останов запущен) | 409/409-текст — запуск не в контейнере: сообщение об ошибке, действий нет |
| `/api/export` | GET | ZIP настроек + сертов ([04-tls-zip.md](04-tls-zip.md)) | 200 `application/zip` (`Content-Disposition: attachment`) | 400 — экспорт нечего выгружать |
| `/api/import` | POST | multipart ZIP (поле `file`) | 200 — импортированные параметры и режим TLS | 400 — битый ZIP/невалидные настройки/серты |
| `/api/images` | GET | список образов контура (`datacluster/etcdnode:dev` и `datacluster/adminpanel:dev`) | 200 `[{image, origin}]` | — |
| `/api/check` | POST | проверка docker-соединения и образов по параметрам подключения из тела (`§2.1`): ping демона, версия/архитектура демона (`GET /version`), `ImageExistsAsync` образа списка | 200 `{docker:{ok, error?, version?, architecture?}, images:[{image, origin, present, error?}]}` | 400 — параметры подключения невалидны (endpoint/TLS) |

Поле `password` (`StartupParameters`) — ввод без эха, хранится только в
памяти панели. `PUT /api/startup` не требует непустого пароля; при старте
нового контура пустой пароль делает шаг `tls-settings` неуспешным
([03-startup-process.md](03-startup-process.md)); при `already-running`
пароль не используется и не валидируется. Пароль не попадает в `detail`
шагов и логи. Хэш создаётся в `tls-settings` по контракту
[../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7.
Пароль etcd (`etcdPassword`) — второй обязательный для нового контура
пароль: используется шагом `etcd-password`
([03-startup-process.md](03-startup-process.md) §3); в `detail` шагов и
логи не попадает; при `already-running` не используется и не валидируется.

`POST /api/stop` вне контейнера панели (нет имени/hostname своего
контейнера в окружении) — HTTP 409 с сообщением «панель запущена вне
docker — self-stop недоступен»; действий нет.

### 2.1. Docker-подключение

Поля docker-подключения — часть параметров формы (`PUT /api/startup`,
ZIP `settings.json` — [04-tls-zip.md](04-tls-zip.md) §2) и используются
одинаково `POST /api/check` и шагом `docker-check` Старта
([03-startup-process.md](03-startup-process.md) §3):

| Поле | Тип | Назначение |
|---|---|---|
| `docker.connectionType` | `unix \| tcp \| ssh` | способ подключения к Engine API (дефолт `unix`) |
| `docker.endpoint` | string | Engine API: `unix://<path>` (дефолт `unix:///var/run/docker.sock`), `tcp://host[:port]` (+TLS), `ssh://[user@]host[:port]` (туннель) |
| `docker.tls` | объект или null | mTLS для `tcp://`: `caPem`, `clientCertPem`, `clientKeyPem` (PEM-строки) |
| `docker.ssh` | объект или null | транспорт SSH: `keyPem` (приватный ключ PEM), `fingerprintSha256` (host-key pin, опционален — без него TOFU) |

Валидация по способу (`connectionType`):
- `unix` — endpoint схемы `unix://`; секции `tls`/`ssh` не задаются;
- `tcp` — endpoint схемы `tcp://`; `ssh` не задан; `tls` опционален, задан —
  все три PEM обязательны (частичная конфигурация — ошибка);
- `ssh` — endpoint схемы `ssh://`; `tls` не задан; `ssh.keyPem` обязателен,
  `fingerprintSha256` опционален.

Секции, не относящиеся к выбранному способу, — валидационная ошибка.

### 2.2. Формат `/api/check` и списка образов

`POST /api/check` принимает в теле docker-подключение (`§2.1`);
пустое тело (и тело без `docker`) — дефолтное подключение
(`unix`, локальный сокет). Ответ:

```json
{
  "docker": { "ok": true, "error": null, "version": "27.3.1", "architecture": "arm64" },
  "images": [
    { "image": "datacluster/etcdnode:dev", "origin": "local", "present": true, "error": null },
    { "image": "datacluster/adminpanel:dev", "origin": "local", "present": true, "error": null }
  ]
}
```

- `docker.version` / `docker.architecture` — версия и архитектура сервера
  docker (Engine API `GET /version`: `Version` / `Arch`); заполняются при
  `docker.ok=true`, при `ok=false` отсутствуют.

- `docker.ok=false` (демон недоступен по указанному подключению) — `error`
  с сообщением, `images` пустой (проверка образов не выполнялась).
- Список образов — оба образа контура:
  `datacluster/etcdnode:dev` и `datacluster/adminpanel:dev` (`origin` —
  `local`, локальная сборка).
- `present` (`true|false`); `error` присутствует только при сбое проверки
  (ошибка API) — в этом случае `present=false`. Отсутствие самого образа
  (404) — `present=false` БЕЗ `error` (это факт, а не сбой).

## 3. Формат `GET /api/state`

```json
{
  "run": "Idle",              // Idle | Running | Completed | Failed
  "startedAtUnix": 1760000000,
  "finishedAtUnix": null,
  "lastError": null,
  "contourAlive": false,      // живой docker-факт при run=Completed (§3)
  "steps": [
    { "id": "docker-check", "title": "Проверка docker и образов",
      "state": "Ok", "detail": "" }
    // … ровно 13 шагов [03-startup-process.md](03-startup-process.md)
  ]
}
```

`steps[*].state` — `Pending | Running | Ok | Failed`; `detail` —
человеческое сообщение шага (в т.ч. «уже запущено» шага `already-running`
и текст ошибки упавшего шага; TLS-материал и env в `detail` не попадают).

`contourAlive` — живой docker-факт, вычисляемый при каждом `GET /api/state`:
`true` ТОЛЬКО если `run=Completed`, панель помнит идентификатор установки
`<i>` запущенного контура и на docker-хосте есть РАБОТАЮЩИЙ контейнер
`etcd-node-<i>-<n>` в сети контура (формат имени —
[../etcdnode/04-placement.md](../etcdnode/04-placement.md) §2.1;
[03-startup-process.md](03-startup-process.md) §6). Иначе `false`
(в т.ч. при недоступности docker); `run` при этом остаётся историческим
состоянием последнего прогона.

## 4. Static UI

`GET /` — `wwwroot/index.html`: форма параметров (сеть, N, пароль без эха,
поле пароля etcd (без эха) рядом с полем пароля контура; у обоих полей
кнопка «глаз» для переключения показа/скрытия текста,
TLS generate/import с загрузкой ZIP), ОТДЕЛЬНАЯ секция «Docker-подключение»
(§2.1: способ unix/tcp/ssh с подсказками/примерами, поля только выбранного
способа, кнопка «Проверить соединение» → `POST /api/check` — статус, версия
и архитектура демона), секция «Образы» (оба образа из проверки), кнопки
«Старт»/«Стоп», «Export»/«Import», таблица 13 шагов с поллингом
`GET /api/state`; сообщение «уже запущено» и текст ремонта панели
показываются из `detail` шага `already-running`.

Кнопки «Сохранить параметры» нет: изменения полей формы автоматически
записываются в память панели (`PUT /api/startup`, без сохранения на диск);
перед нажатием «Старт» и «Export» несохранённые изменения сбрасываются тем же
`PUT /api/startup`, при ошибке сохранения действие не выполняется. При
`tlsMode=Import` наличие TLS-пакета после перезагрузки страницы восстанавливается
из `tlsPresent` (`GET /api/startup`, §2).

Перед `POST /api/start` UI проверяет, что заданы все параметры: имя сети,
N 1..7, пароль панели, пароль etcd, docker-подключение (§2.1), а при
`tlsMode=Import` — импортированный ZIP; при отсутствии любого значения
`POST /api/start` НЕ вызывается, показывается список незаданных полей.
Серверная валидация `POST /api/start` (§2) сохраняется.

При `run=Completed` UI показывает ссылку для входа в админ-панель
`https://127.0.0.1:7080` (публикация `0.0.0.0:7080` —
[../adminpanel/01-architecture.md](../adminpanel/01-architecture.md) §5,
[../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6.1),
вход по паролю панели; при новом прогоне или остановленном контуре
(`contourAlive=false`) ссылка скрывается. Поллинг `GET /api/state` идёт
непрерывно (каждые 2 с), а не только во время прогона, поэтому ссылка
появляется сразу после завершения старта и исчезает при остановке контура
без перезагрузки страницы.
