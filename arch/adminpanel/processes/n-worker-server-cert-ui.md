# N. Генерация и проверка серверных сертов воркеров из панели

Уровень 4. Отдельный процесс запроса генерации и проверки серверных сертов
воркеров по контейнерам из панели и отображения по-контейнерных фактов.
Родитель — [../03-panels.md](../03-panels.md); сосед —
[../02-etcd-contract.md](../02-etcd-contract.md).

## 1. Вход и правила канала 1

- `POST /api/workers/{type}/server-cert` → `POST /api/admin-panel/workers/{type}/server-cert`;
  `GET /api/workers/{type}/server-cert` →
  `GET /api/admin-panel/workers/{type}/server-cert`
  ([../02-etcd-contract.md](../02-etcd-contract.md) §6). Форматы запросов,
  ответов и коды 4 операций канала 1 — `arch/etcdnode/07-api.md` §2 (ссылка
  вне иерархии канона панели не ставится; тела здесь не дублируются).
- Канал 1 — mTLS, CN `adminpanel`; эндпоинты панели требуют cookie-сессию
  (401 без неё). Выпуск сертов выполняет EtcdNode, панель запрашивает и
  отображает только факты.
- Ответ панели: `type`, `generated`, `items` по контейнерам (`instance`,
  `generated`, `updated_unix`); сортировка `items` по `instance` (`Ordinal`);
  `updated_unix` отсутствует при `generated=false` в GET.
- Главный CA (`client_ca_pem`, `client_ca_key_pem`) и закрытый ключ
  (`key_pem`) не отдаются ни в API, ни в UI, ни в логи панели.
- `etcdnode` исключён из процесса K: `POST /api/workers/etcdnode/server-cert` и
  `GET /api/workers/etcdnode/server-cert` → 404, кнопки «Проверить серты» /
  «Сгенерировать серты» и таблица по-контейнерных фактов для `etcdnode` в UI
  не отображаются; серты managed-узлов `etcdnode` выпускаются только
  автоматически лидером EtcdNode; для `s3worker` правила процесса неизменны.

## 2. Состояния и переходы

Единственная таблица всех состояний процесса; все условия и действия:

| Состояние | Описание и условие | Действие | Переход |
|---|---|---|---|
| `CERT_CHECK_OK_ALL` | `GET` канала 1 вернул `generated=true`: все контейнеры типа обеспечены валидным сертом (`true` при пустом `items`) | Ответ панели 200 `{"type","generated":true,"items"}`; `updated_unix` в элементах с `generated=false` отсутствует | `CERT_CHECK_MISSING` при появлении контейнера без валидного серта; `CERT_UNAVAILABLE` при отказе канала 1 |
| `CERT_CHECK_MISSING` | `GET` канала 1 вернул `generated=false`: есть контейнеры без валидного серта | Ответ панели 200 `{"type","generated":false,"items"}` с по-контейнерными фактами; доступна кнопка «Сгенерировать серты» | `CERT_GENERATED` после `POST`; `CERT_CHECK_OK_ALL` при следующем `GET`, если серты обеспечены иначе |
| `CERT_GENERATED` | `POST` канала 1 выпустил хотя бы один серт (`generated=true` сверху = был выпуск; в `items` — был выпуск для этого контейнера) | Ответ панели 200 с `generated=true` и по-контейнерными `items` (`updated_unix` — время обновления); POST-факт «был выпуск» не смешивается с GET-фактом «все обеспечены» | `CERT_IDEMPOTENT` при повторном `POST`; `CERT_CHECK_OK_ALL` при следующем `GET` |
| `CERT_IDEMPOTENT` | `POST` канала 1 не выпустил ни одного серта (`generated=false` сверху): все контейнеры уже имели `VALID` | Ответ панели 200 с `generated=false` и `items` по контейнерам | `CERT_GENERATED` при появлении контейнера без серта или невалидном серте; `CERT_UNAVAILABLE` при отказе канала 1 |
| `CERT_UNAVAILABLE` | 404 неизвестный тип (404 для `etcdnode` не есть отказ канала 1 и не переводит процесс в `CERT_UNAVAILABLE`: операция для типа не существует) или 503 канала 1 (нет `client_ca_key_pem`, нет docker-факта атрибутированных контейнеров, лидер etcd не определён/недоступен, ошибка etcd), либо сетевой сбой / невалидный ответ канала 1 | 404 / 503 панели без деталей тела и без секретов; cookie-сессия сохраняется, снапшот не меняется, алерт `worker-api-unreachable` не меняется | `CERT_CHECK_OK_ALL` / `CERT_CHECK_MISSING` / `CERT_GENERATED` / `CERT_IDEMPOTENT` при восстановлении канала 1 на следующем запросе |

## 3. Отображение и redaction

- `items` — по контейнерам типа, порядок по `instance` (`Ordinal`); в UI
  показываются `instance`, `generated`, `updated_unix` (только при наличии).
- `generated` сверху имеет разные семантики: в `POST` — «был хотя бы один
  выпуск», в `GET` — «все контейнеры обеспечены валидным сертом» (`true` при
  пустом `items`); режимы не смешиваются.
- `updated_unix` в `GET` отсутствует при `generated=false` в элементе.
- Главный CA (`client_ca_pem`, `client_ca_key_pem`) и `key_pem` не отдаются ни
  в API, ни в UI, ни в логи: панель получает только `type`, `generated`,
  `items` с `instance`, `generated`, `updated_unix`.
- 404 и 503 канала 1 пробрасываются ответом панели; при 503 cookie-сессия
  сохраняется, снапшот не меняется.
