# EtcdNode: секции API и авторизация

Уровень 3. Секции API, авторизация по CN клиентского серта, клиентские серты
и redaction секретов. Родитель — [README.md](README.md); соседи —
[00-etcd-contract.md](00-etcd-contract.md), [07-api.md](07-api.md),
[10-etcd-auth.md](10-etcd-auth.md).

## 1. Грань и открытая зона

Та же mTLS-грань `:8080`, что и внешний API (канон —
[07-api.md](07-api.md) §1). Открыты без клиентского серта: `GET /healthz`,
`GET /metrics`, `GET /api/discovery/nodes`. Все остальные `/api/*` — закрытые:
требуют клиентский серт (для managed до переключения — [07-api.md](07-api.md) §1).

## 2. Секции и CN

| Секция | Клиент | CN клиентского серта | Что доступно |
|---|---|---|---|
| `/api/etcd/*` | EtcdNode как клиент другого EtcdNode | `etcdnode` | config GET/PUT, stop, password |
| `/api/admin-panel/*` | AdminPanel | `adminpanel` | config GET/PUT, keys, cluster members/alarms/maintenance; 4 операции воркеров (`PUT .../workers/{type}/count`, `GET .../workers/{type}`, `POST`/`GET .../workers/{type}/server-cert`) |
| `/api/s3worker/*` | S3Worker | `s3worker` | 5 операций из [07-api.md](07-api.md) §2: `POST /settings`, `POST /settings/read`, `POST /settings/delete`, `POST /heartbeat`, `POST /server-cert` |

Правила авторизации:

- клиент аутентифицируется клиентским сертом, подписанным CA из поля
  `client_ca_pem` ключа `/workers/api_tls/etcdnode`
  ([00-etcd-contract.md](00-etcd-contract.md) §1);
- CN сравнивается с секцией ТОЧНО: `adminpanel` → только
  `/api/admin-panel/*`, `etcdnode` → только `/api/etcd/*`, `s3worker` →
  только `/api/s3worker/*`;
- чужой CN, чужой раздел и неизвестный CN — 403; запрос в закрытый
  `/api/*` без валидного серта — 401; неизвестный раздел
  `/api/<неизвестный>/*` — 404 независимо от CN;
- подстановочных CN, сравнения по префиксу имени или роли нет; CN берётся
  только из subject клиентского серта;
- один серт не даёт доступа к двум секциям; панель с CN `adminpanel`
  получает 403 на `/api/etcd/*`, даже если операция там аналогична.
- клиентскую мутацию принимает обработчик ЛЮБОГО живого агента EtcdNode; агент
  сам резолвит клиентский URL лидера etcd и адресует ему условную мутацию
  (txn `NotExists` / `ModRevisionEqual` / `version==0`), чтения — к локальному
  etcd, лидер не определён/недоступен — transient 503 без fallback на localhost
  ([07-api.md](07-api.md) §2 «Декларация состава»). `/etcd/leader` — внутренний
  клейм лидерских циклов EtcdNode, не гейт клиентских запросов; клиент не
  знает лидера etcd, не читает `/etcd/leader` и не ретраит по 503 «не-лидер».

## 3. Клиентские серты

| Ключ | CN | EKU | Кто пишет | Кто читает |
|---|---|---|---|---|
| `/workers/api_tls/clients/adminpanel` | `adminpanel` | `clientAuth` | лидер EtcdNode | сам сервис через env (этап 2/7); агент API — для redaction |
| `/workers/api_tls/clients/etcdnode` | `etcdnode` | `clientAuth` | лидер; seed на бутстрапе, если ключа нет | каждый агент (вызовы другого EtcdNode); агент API — для redaction |
| `/workers/api_tls/clients/s3worker` | `s3worker` | `clientAuth` | лидер EtcdNode | сам сервис через env ([11-workers.md](11-workers.md) §5); API-обработчик — для redaction |

`etcdnode` — зарезервированное имя внутреннего клиента, а не декларация
сервиса `/settings/services/etcdnode`: ключ выпускается лидером безусловно,
декларация сервиса для него не нужна; seed выпускает его на бутстрапе при
отсутствии ключа. Внутренний клиентский серт передаётся managed-узлу и seed
в env при старте, чтобы агент мог вызвать соседа до чтения etcd; после
старта источник — ключ `/workers/api_tls/clients/etcdnode`.

## 4. Бутстрап-исключение

Только seed, только до включения auth:

| Условие | Значение |
|---|---|
| Временный CA | публичная часть в env `ETCDNODE_BOOTSTRAP_CA_PEM`; в фазе бутстрапа по нему проверяются клиентские серты (CA контура ещё не записан в etcd) |
| Клиентский серт стартовой панели | временный серт, который панель генерирует для фазы бутстрапа и подписывает временным CA; CN `seed`, EKU `clientAuth` |
| Разрешённая операция | только `POST /api/etcd/password` на seed |
| Срок | до подтверждённого включения auth и переключения доверия на CA контура; при обнаружении уже включённого auth у seed (перезапуск с сохранёнными данными etcd) — немедленно при переходе `AUTH_PROBE` → `ETCD_AUTH_ENABLED` ([10-etcd-auth.md](10-etcd-auth.md) §4) |
| После бутстрапа | временный CA больше не принимается; остаётся только CA контура |

На фазе бутстрапа правило §2 о CN подменяется единично: временный CA и CN
`seed` принимаются ТОЛЬКО для операции `POST /api/etcd/password`; после
переключения доверия на CA контура действует только правило §2. При уже
включённом auth у seed временный CA и CN `seed` не принимаются с момента
обнаружения auth: доверие переключено на CA контура, пароль принимается
только по CA контура с CN `etcdnode`.

## 5. Секреты в ответах

Redaction секретов в ответах `POST /api/admin-panel/keys` — обязательная,
независима от списка разрешённых префиксов:

| Префикс | Что вырезается |
|---|---|
| `/workers/api_tls/etcdnode` | `key_pem`, `client_ca_key_pem` |
| `/workers/api_tls/clients/adminpanel` | ничего (свой серт и ключ панели) |
| `/workers/api_tls/clients/<имя>` | `key_pem` |
| `/workers/api_tls/servers/` (все ключи `/workers/api_tls/servers/<type>/<instance>`, включая `etcdnode/<name>`) | `key_pem` (остальные поля, включая `cert_pem`, `updated_unix`, `updated_by`, сохраняются) |
| `/settings/s3worker/etcd-backup/**` | значение полностью маскируется элементом `{"key","error"}` с фиксированным текстом без секрета |

Redaction выполняется по JSON-полям значения: ключ
`/workers/api_tls/etcdnode` — удаляются поля `key_pem` и
`client_ca_key_pem`; ключ `/workers/api_tls/clients/adminpanel` — redaction
нет (свой серт и ключ панели); любой другой ключ под
`/workers/api_tls/clients/` (в том числе `.../clients/etcdnode` и
`.../clients/<имя>`) — удаляется поле `key_pem`. Остальные поля и их
значения сохраняются; отредактированный JSON-объект сериализуется
компактным UTF-8 JSON и кодируется в `value_b64`. Значение, которое
обязательно надо редактировать, но которое не является JSON-объектом
(битый JSON, массив, строка, число и т. п.), не отдаётся: элемент
возвращается как `{"key","error"}` (без `value_b64`, `mod_revision`,
`version`), чтобы закрытый ключ не утёк; текст `error` фиксированный и
значения не содержит. Это правило распространяется на префикс
`/workers/api_tls/servers/` (все ключи
`/workers/api_tls/servers/<type>/<instance>`, включая `etcdnode/<name>`) и
`/settings/s3worker/etcd-backup/**`.
Несекретные ключи возвращаются как есть (в том
числе невалидный JSON — raw base64). Список разрешённых префиксов на
этапе 1 — все ключи; его сужение — roadmap `t06`, redaction от него не
зависит.

## 6. Коды и запреты

- 401 — нет/невалидный серт в закрытом `/api/*`;
- 403 — CN не той секции (чужой CN, чужой раздел, неизвестный CN);
- 404 — неизвестный раздел `/api/<неизвестный>/*`;
- проверка CN — до обработчика;
- 503 — etcd недоступен, лидер etcd не определён/недоступен для клиентской
  мутации или агент не аутентифицирован в etcd (детали операции —
  [07-api.md](07-api.md) §2); 503 по признаку «агент не лидер» не выдаётся.

## 7. Ограничения

- Нет wildcard- и префиксных CN; сравнение только точное (§2).
- Панель etcd не читает: все её чтения и мутации — через API
  ([10-etcd-auth.md](10-etcd-auth.md) §1–§2).
- Главный серт `client_ca_pem` + `client_ca_key_pem` ключа
  `/workers/api_tls/etcdnode` панели и воркерам не отдаётся; публичный
  `client_ca_pem` выдаётся для доверия по
  [00-etcd-contract.md](00-etcd-contract.md) §1. Выдача серверного серта
  воркера — [processes/k-worker-server-cert.md](processes/k-worker-server-cert.md).
- CN `s3worker` проходит авторизацию только в `/api/s3worker/*`; чужой CN — 403.
- Discovery — без клиентского серта (`GET /api/discovery/nodes`, §1).
