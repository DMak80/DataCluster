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
| `/api/startup` | GET | текущие параметры формы | 200 `StartupParameters` | — |
| `/api/startup` | PUT | заменить параметры (валидация: сеть непустая, N 1..7) | 200 сохранённые | 400 |
| `/api/state` | GET | состояние прогона + доска шагов (§3) | 200 `RunStateDto` | — |
| `/api/start` | POST | запустить прогон старта ([03-startup-process.md](03-startup-process.md)) | 202 `RunStateDto` (прогон `Running`) | 409 — прогон уже идёт; 400 — параметры невалидны |
| `/api/stop` | POST | self-stop контейнера панели (ответ уходит ДО останова) | 200 (останов запущен) | 409/409-текст — запуск не в контейнере: сообщение об ошибке, действий нет |
| `/api/export` | GET | ZIP настроек + сертов ([04-tls-zip.md](04-tls-zip.md)) | 200 `application/zip` (`Content-Disposition: attachment`) | 400 — экспорт нечего выгружать |
| `/api/import` | POST | multipart ZIP (поле `file`) | 200 — импортированные параметры и режим TLS | 400 — битый ZIP/невалидные настройки/серты |

`POST /api/stop` вне контейнера панели (нет имени/hostname своего
контейнера в окружении) — HTTP 409 с сообщением «панель запущена вне
docker — self-stop недоступен»; действий нет.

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

`GET /` — `wwwroot/index.html`: форма (сеть, N, TLS generate/import с
загрузкой ZIP), кнопки «Старт»/«Стоп», «Export»/«Import», таблица 11 шагов
с поллингом `GET /api/state`; сообщение «уже запущено» показывается из
`detail` шага `already-running`.
