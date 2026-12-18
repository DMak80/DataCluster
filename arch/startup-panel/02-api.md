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
| `/api/startup` | GET | текущие параметры формы (включая docker-подключение §2.1) | 200 `StartupParameters` | — |
| `/api/startup` | PUT | заменить параметры (валидация: сеть непустая, N 1..7, docker-подключение §2.1) | 200 сохранённые | 400 |
| `/api/state` | GET | состояние прогона + доска шагов (§3) | 200 `RunStateDto` | — |
| `/api/start` | POST | запустить прогон старта ([03-startup-process.md](03-startup-process.md)) | 202 `RunStateDto` (прогон `Running`) | 409 — прогон уже идёт; 400 — параметры невалидны |
| `/api/stop` | POST | self-stop контейнера панели (ответ уходит ДО останова) | 200 (останов запущен) | 409/409-текст — запуск не в контейнере: сообщение об ошибке, действий нет |
| `/api/export` | GET | ZIP настроек + сертов ([04-tls-zip.md](04-tls-zip.md)) | 200 `application/zip` (`Content-Disposition: attachment`) | 400 — экспорт нечего выгружать |
| `/api/import` | POST | multipart ZIP (поле `file`) | 200 — импортированные параметры и режим TLS | 400 — битый ZIP/невалидные настройки/серты |
| `/api/images` | GET | список образов контура (образ узла) | 200 `[{image, origin}]` | — |
| `/api/check` | POST | проверка docker-соединения и образов по параметрам подключения из тела (`§2.1`): ping демона, версия/архитектура демона (`GET /version`), `ImageExistsAsync` образа списка | 200 `{docker:{ok, error?, version?, architecture?}, images:[{image, origin, present, error?}]}` | 400 — параметры подключения невалидны (endpoint/TLS) |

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
  "images": [ { "image": "datacluster/etcdnode:dev", "origin": "local", "present": true, "error": null } ]
}
```

- `docker.version` / `docker.architecture` — версия и архитектура сервера
  docker (Engine API `GET /version`: `Version` / `Arch`); заполняются при
  `docker.ok=true`, при `ok=false` отсутствуют.

- `docker.ok=false` (демон недоступен по указанному подключению) — `error`
  с сообщением, `images` пустой (проверка образов не выполнялась).
- Список образов — ТОЛЬКО используемый контуром образ узла
  `datacluster/etcdnode:dev` (`origin` — `local`, образ локальной сборки).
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
  "steps": [
    { "id": "docker-check", "title": "Проверка docker и образа",
      "state": "Ok", "detail": "" }
    // … ровно 11 шагов [03-startup-process.md](03-startup-process.md)
  ]
}
```

`steps[*].state` — `Pending | Running | Ok | Failed`; `detail` —
человеческое сообщение шага (в т.ч. «уже запущено» шага `already-running`
и текст ошибки упавшего шага; TLS-материал и env в `detail` не попадают).

## 4. Static UI

`GET /` — `wwwroot/index.html`: форма параметров (сеть, N, TLS
generate/import с загрузкой ZIP), ОТДЕЛЬНАЯ секция «Docker-подключение»
(§2.1: способ unix/tcp/ssh с подсказками/примерами, поля только выбранного
способа, кнопка «Проверить соединение» → `POST /api/check` — статус, версия
и архитектура демона), секция «Образы» (таблица образа узла из проверки),
кнопки «Старт»/«Стоп», «Export»/«Import», таблица 11 шагов с поллингом
`GET /api/state`; сообщение «уже запущено» показывается из `detail` шага
`already-running`.
