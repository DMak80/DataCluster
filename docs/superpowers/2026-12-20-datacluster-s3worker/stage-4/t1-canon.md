# Task 1 (этап 4) — канон, spec-first

Статус: ГОТОВО

## Чек-лист шагов

- [x] Прочтение обязательных документов (AGENTS.base.md, TASKS.md, REVIEW.md, TESTS.md, AGENTS.md worktree, spec.md, draft.md, plan.md Task 1, arch/etcdnode/**)
- [x] Шаг 1: красная фаза канона (проверка отсутствия требуемых фактов / гейт до правок)
- [x] Шаг 2: точечные правки 9 файлов канона
  - [x] 00-etcd-contract.md
  - [x] 07-api.md
  - [x] 08-operability.md
  - [x] 09-api-sections.md
  - [x] 11-workers.md
  - [x] 12-worker-coordination.md
  - [x] processes/k-worker-server-cert.md
  - [x] processes/enums.md
  - [x] processes/f-api-tls.md
- [x] Шаг 3: зелёная фаза с гейтами
- [x] Итог и непроверенное

## Результаты

### Прочтение обязательных документов

Прочитаны до начала правок: `/Users/demakaev/ZCodeProject/AGENTS.base.md`, `/Users/demakaev/ZCodeProject/TASKS.md`, `/Users/demakaev/ZCodeProject/REVIEW.md`, `/Users/demakaev/ZCodeProject/TESTS.md`, `AGENTS.md` worktree, `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§8, HEAD `e8f91bf`), `draft.md`, `stage-4/plan.md` (Task 1, строки 118–188; карта файлов §2.1; границы §2.3), все 9 целевых файлов `arch/etcdnode/**`. `memory.md` не читался и не искался.

### Шаг 1 — красная фаза канона

Команда (фон, job `bash-b56ce09b5fed4ec6`, полный лог `/tmp/datacluster-stage4-checks/t1-canon-red.log`, `EXIT=0`) выполнена из корня worktree. Зафиксировано расхождение этапа 1 со спекой `e8f91bf`:

- общий ключ `/workers/api_tls/servers/<type>` (без `/<instance>`) присутствует в `00-etcd-contract.md:39,60,149`, `09-api-sections.md:83,99`, `processes/f-api-tls.md:133`, `processes/enums.md:165,170` (в `07-api.md` старого ключа нет);
- общий CN `<type>` и SAN на все контейнеры типа — `00-etcd-contract.md:60,64`;
- `07-api.md:58–59` ответы панельных POST/GET без `items`; `07-api.md:223–227` пустое тело `POST /api/s3worker/server-cert` и `404/409`;
- `NO_SETTINGS_DELETE` — `settings/delete` в каноне отсутствует.

Красный результат соответствует ожиданию плана (строки 128–136). Полный лог приведён ниже.

### Шаг 2 — точечные правки 9 файлов

- [x] `arch/etcdnode/00-etcd-contract.md` — §1 строка ключа заменена на `/workers/api_tls/servers/<type>/<instance>` с писателем «агент EtcdNode (процесс K)» (панельный POST лидером под `/etcd/leader` по всем атрибутированным контейнерам; выдача по `instance` любым живым агентом с адресацией мутации клиентскому URL лидера etcd), читателями (выдача всегда чтением из etcd, панели — только `generated`/`items` и redacted-значение), запретом на закрытый ключ в ответах и логах; §1 уточнён писатель `/workers/api_tls/**`; «Параметры выпуска сертов API»: один серт на `(type, instance)`, SAN = DNS-имя именно этого контейнера из docker-факта (метки — `11-workers.md` §3, имя/алиас — `11-workers.md` §5, `04-placement.md` §2.1), CN = `<dnsName>`, EKU `serverAuth`, 3650 дней, подпись `client_ca_key_pem`, `updated_by:"etcdnode"`, главный CA никому не отдаётся, публичный `client_ca_pem` для доверия; §2 инвариант «Серверный серт воркера» переведён на `/workers/api_tls/servers/<type>/<instance>` с двумя путями записи (`NotExists` / `ModRevisionEqual`), обязательной валидацией при выдаче и 503; добавлен инвариант границ доменов `/s3/clusters/` и `/s3worker/` для записи/чтения/удаления через `/api/s3worker/*` (400 при невалидном префиксе, 503 при ошибке etcd, stateless gateway-операция).
- [x] `arch/etcdnode/processes/k-worker-server-cert.md` — §1–§3 переведены на по-контейнерный автомат K: вход/выход `/workers/api_tls/servers/<type>/<instance>`, перечень `(instance, dnsName)` из docker-факта, панельный POST лидером под `/etcd/leader` по всем контейнерам, выдача по `{"instance":"<id>"}` любым живым агентом с адресацией мутации клиентскому URL лидера etcd; все 6 состояний таблицы привязаны к экземпляру, `NOT_GENERATED` — само-выпуск с `TxnCompare.NotExists(key)` и выдачей прочитанного из etcd, `INVALID` — перевыпуск по `TxnCompare.ModRevisionEqual(key, read.ModRevision)` с обязательной валидацией; `404/409` убраны, 503 — только недоступность/ошибка etcd; добавлены правила `generated` сверху/в `items`, `GET` (`true` при пустом `items`), сортировка `items` по `instance` (`Ordinal`); §3 — идемпотентность по факту каждого экземпляра, takeover, redaction, `ca_pem` = публичный `client_ca_pem`. §4 не менялся.
- [x] `arch/etcdnode/processes/enums.md` — §13 заголовок и все 6 состояний привязаны к `/workers/api_tls/servers/<type>/<instance>` и DNS-имени конкретного контейнера: `VALID` (CN/SAN = DNS-имя этого контейнера, EKU `serverAuth`, подпись по `client_ca_pem`), `INVALID` (CN/SAN не покрывают DNS-имя контейнера; перевыпуск при выдаче по `TxnCompare.ModRevisionEqual(key, read.ModRevision)` и валидации прочитанного из etcd серта), `ISSUED` (по `POST /api/s3worker/server-cert` с `instance`, серт прочитан из etcd и провалидирован), `NOT_GENERATED` (само-выпуск атомарно по клиентскому URL лидера etcd, 503 при недоступности). `404/409` убраны.
- [x] `arch/etcdnode/processes/f-api-tls.md` — §6 (бывшая строка 133): `... в /workers/api_tls/servers/<type>/<instance> (по экземпляру)`.
- [x] `arch/etcdnode/07-api.md` — §2 таблица и «Тела операций»: панельные POST/GET `/workers/{type}/server-cert` с `items` (`generated` сверху и в элементах, `updated_unix` опционален в GET, сортировка `Ordinal`, 503 при отсутствии CA/docker-факта/не-лидере/ошибке etcd); `POST /api/s3worker/server-cert` с телом `{"instance":"<id>"}`, само-выпуском (`NotExists` / `ModRevisionEqual`), выдачей прочитанного из etcd и провалидированного серта, 400/503 (коды 404 и 409 не используются), обработчик любого живого агента адресует мутацию клиентскому URL лидера etcd по правилу «Декларация состава»; добавлена канон-фиксация `POST /api/s3worker/settings/delete` (`{"prefixes":[...]}` → `{"deleted":<int>}`, точные префиксы в `/s3/clusters/` и `/s3worker/`, 400 целиком при любой невалидной записи, 503 при ошибке etcd, gateway `root`) — **без кода и тестов**; §4 «Потребители»: S3Worker — 5 операций §2.
- [x] `arch/etcdnode/08-operability.md` — §4: уточнено, что метки `admin-post-worker-server-cert`, `admin-get-worker-server-cert`, `s3worker-server-cert` учитывают по-контейнерные операции; набор имён меток не меняется, отдельная метка для `settings/delete` не вводится.
- [x] `arch/etcdnode/09-api-sections.md` — §2: 5 операций `/api/s3worker/*` с `POST /settings/delete` (CN `s3worker` без изменений); §5: redaction всех ключей `/workers/api_tls/servers/<type>/<instance>` (удаляется `key_pem`, остальные поля сохраняются), правило не-JSON-объекта `{"key","error"}` распространено на префикс `/workers/api_tls/servers/`; §7 уже фиксирует «главный CA не отдаётся, публичный `client_ca_pem` по правилу `00-etcd-contract.md` §1» — правка не потребовалась.
- [x] `arch/etcdnode/11-workers.md` — §5: серверный серт в env не инжектируется, доставка исключительно по `POST /api/s3worker/server-cert` с указанием своего `instance` (ссылка на `processes/k-worker-server-cert.md` §1–§3); метки §3 и имя `s3worker-<n>` не менялись.
- [x] `arch/etcdnode/12-worker-coordination.md` — §4: ключи `/s3worker/**` пишутся только через `POST /api/s3worker/settings` и удаляются только через `POST /api/s3worker/settings/delete`, EtcdNode не интерпретирует семантику; прочие строки таблицы §4 не менялись.

### Шаг 3 — зелёная фаза с гейтами

- Блок проверок из плана (строки 165–181), фон job `bash-29ec9cfc43ed40db`, полный лог `/tmp/datacluster-stage4-checks/t1-canon-green.log`, `EXIT=0`: **ни одной строки `MISSING:`**, `NO_404_409`, `NO_STALE_KEY`. Все assertions пройдены.
- Дополнительные проверки, фон job `bash-c14a6ff933264641`, полный лог `/tmp/datacluster-stage4-checks/t1-canon-extra.log`, `EXIT=0`: `grep -Fc 'зарезервирован без операций' arch/etcdnode/09-api-sections.md` = `0`; `git diff --stat arch/etcdnode/` = ровно 9 файлов из карты §2.1 (`152 insertions(+), 67 deletions(-)`); `git status --short` — только 9 канонических файлов + новая папка `stage-4/` (артефакт `t1-canon.md` и план лида); кода/тестов не менялись.
- Полный дифф канона сохранён в `/tmp/datacluster-stage4-checks/t1-canon-diff.log` (фон job `bash-8aef0acfa71e4ad1`, `EXIT=0`) и проверен чтением: правки точечные, по заданным разделам; ссылки строго иерархичны (уровень 3 ↔ уровень 3 / родитель уровня 4, уровень 4 → родитель уровня 3 / сосед уровня 4); единственное место параметров — `00-etcd-contract.md` §1, единственная таблица состояний — `processes/enums.md` §13, описание процесса — `processes/k-worker-server-cert.md`; факты не дублируются.

### Правка по ревью этапа 4 (N1 Низкая, канон первичен)

- `arch/etcdnode/00-etcd-contract.md:40` — в описании писателя `/workers/api_tls/servers/<type>/<instance>` добавлено «при `INVALID` — перевыпуск по `ModRevisionEqual`; оба пути txn — §2 настоящего документа» без пересказа деталей.
- `arch/etcdnode/processes/k-worker-server-cert.md:28–29` — в §1 добавлено «при `INVALID` — `TxnCompare.ModRevisionEqual` (§2 настоящего документа)» со ссылкой на таблицу переходов, без её пересказа.
- Проверки (фон job `bash-16463bca1ed44a99`, полный лог `/tmp/datacluster-stage4-checks/t1-canon-review-fix.log`, `EXIT=0`): `ModRevisionEqual` есть в обоих файлах; `git diff --check` чист (`DIFF_CHECK_EXIT=0`); повторный полный зелёный гейт — без `MISSING:`, `NO_404_409`, `NO_STALE_KEY`; дифф правки — 2 файла (`2 insertions(+), 1 deletion(-)`). Прочие файлы не тронуты.

### Полные логи команд из `/tmp/datacluster-stage4-checks/`

#### `/tmp/datacluster-stage4-checks/t1-canon-red.log` (job `bash-b56ce09b5fed4ec6`)

```text
arch/etcdnode/00-etcd-contract.md:39:| `/workers/api_tls/servers/<type>` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<int>,"updated_by":"etcdnode"}` | лидер EtcdNode по `POST /api/admin-panel/workers/{type}/server-cert` (процесс K) | API-обработчик секции `s3worker` (`POST /api/s3worker/server-cert`) и API-обработчик секции `admin-panel` — только `generated`/`updated_unix` в `GET /api/admin-panel/workers/{type}/server-cert` и redacted-значение в `POST /api/admin-panel/keys` (redaction — [09-api-sections.md](09-api-sections.md) §5); закрытый ключ и материал серта панели не отдаются | серверный серт воркера типа, дочерний от главного CA |
arch/etcdnode/00-etcd-contract.md:60:`/workers/api_tls/servers/<type>`: DNS-имена всех атрибутированных
arch/etcdnode/00-etcd-contract.md:149:- **Серверный серт воркера** `/workers/api_tls/servers/<type>` выпускается по
arch/etcdnode/09-api-sections.md:83:| `/workers/api_tls/servers/<type>` | `key_pem` (остальные поля, включая `cert_pem` и `updated_unix`, сохраняются) |
arch/etcdnode/09-api-sections.md:99:`/workers/api_tls/servers/<type>` и `/settings/s3worker/etcd-backup/**`.
arch/etcdnode/processes/f-api-tls.md:133:  [K](k-worker-server-cert.md) в `/workers/api_tls/servers/<type>`;
arch/etcdnode/processes/enums.md:165:Полная таблица состояний ключа `/workers/api_tls/servers/<type>`; все
arch/etcdnode/processes/enums.md:170:| `NOT_GENERATED` | Ключа `/workers/api_tls/servers/<type>` нет; `POST /api/s3worker/server-cert` до генерации панелью — 404/409, воркер повторяет |
60:`/workers/api_tls/servers/<type>`: DNS-имена всех атрибутированных
64:(см. ниже). Параметры выпуска серверного серта воркера: CN `<type>`, EKU
58:| `POST /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"updated_unix":<int>}` | 200, 404, 503 |
60:| `POST /api/s3worker/settings` | `{"items":[{"key":"<ключ>","value_b64":"<base64>"}]}` → `{"written":<int>}` | 200, 400, 503 |
61:| `POST /api/s3worker/settings/read` | `{"prefixes":["<префикс>",…]}` → `{"items":[{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}]}` | 200, 400, 503 |
188:- `POST /api/admin-panel/workers/{type}/server-cert`: ответ
201:- `POST /api/s3worker/settings`: тело
209:- `POST /api/s3worker/settings/read`: тело
NO_SETTINGS_DELETE
EXIT=0
```

#### `/tmp/datacluster-stage4-checks/t1-canon-green.log` (job `bash-29ec9cfc43ed40db`)

```text
NO_404_409
NO_STALE_KEY
EXIT=0
```

#### `/tmp/datacluster-stage4-checks/t1-canon-extra.log` (job `bash-c14a6ff933264641`)

```text
--- RESERVED_PHRASE_COUNT
0
--- DIFF_STAT
 arch/etcdnode/00-etcd-contract.md               | 47 ++++++++++++----
 arch/etcdnode/07-api.md                         | 63 ++++++++++++++++------
 arch/etcdnode/08-operability.md                 |  5 +-
 arch/etcdnode/09-api-sections.md                | 10 ++--
 arch/etcdnode/11-workers.md                     |  4 +-
 arch/etcdnode/12-worker-coordination.md         |  6 +--
 arch/etcdnode/processes/enums.md                | 10 ++--
 arch/etcdnode/processes/f-api-tls.md            |  3 +-
 arch/etcdnode/processes/k-worker-server-cert.md | 71 ++++++++++++++++---------
 9 files changed, 152 insertions(+), 67 deletions(-)
--- STATUS_SHORT
 M arch/etcdnode/00-etcd-contract.md
 M arch/etcdnode/07-api.md
 M arch/etcdnode/08-operability.md
 M arch/etcdnode/09-api-sections.md
 M arch/etcdnode/11-workers.md
 M arch/etcdnode/12-worker-coordination.md
 M arch/etcdnode/processes/enums.md
 M arch/etcdnode/processes/f-api-tls.md
 M arch/etcdnode/processes/k-worker-server-cert.md
?? docs/superpowers/2026-12-20-datacluster-s3worker/stage-4/
--- KEY_OCCURRENCES
      16
--- LINKS_TO_OWN_SECTION
     387
EXIT=0
```

#### `/tmp/datacluster-stage4-checks/t1-canon-diff.log` (job `bash-8aef0acfa71e4ad1`)

```text
diff --git a/arch/etcdnode/00-etcd-contract.md b/arch/etcdnode/00-etcd-contract.md
index c01c932..65cacc6 100644
--- a/arch/etcdnode/00-etcd-contract.md
+++ b/arch/etcdnode/00-etcd-contract.md
@@ -36,7 +36,7 @@
 | `/workers/api_tls/clients/s3worker` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<unix>,"updated_by":"etcdnode"}` | лидер EtcdNode (безусловно, вне декларации `/settings/services/**`, [processes/f-api-tls.md](processes/f-api-tls.md) §4) | сам сервис через env ([11-workers.md](11-workers.md) §5); API-обработчик `admin-panel` (redaction) | клиентский серт CN `s3worker` ([09-api-sections.md](09-api-sections.md) §3) |
 | `/workers/counts/<type>` | строковое представление целого `≥ 0` | API-обработчик секции `admin-panel` (`PUT /api/admin-panel/workers/{type}/count`, для `etcdnode` — отображение на `/etcd/config` по §6.2) | лидер EtcdNode (`ReconcileLoop`, процесс I) и API-обработчик секции `admin-panel` | желаемое число воркеров типа (`<type>` — [processes/enums.md](processes/enums.md) §9) |
 | `/workers/coordination/<type>/heartbeats/<instance>` | JSON `{"address":"<url>","leader_claim":<bool>,"unix":<int>,"updated_unix":<int>}` | API-обработчик секции `s3worker` (`POST /api/s3worker/heartbeat`, тип `s3worker`) либо лидер EtcdNode в процессе J (тип `etcdnode`, из lease-ключей `/etcd/instances/<id>` и `/etcd/api/<id>`) | процесс J и API-обработчик секции `admin-panel` (`GET /api/admin-panel/workers/{type}`) | последняя координационная отметка экземпляра, обычный ключ без lease (удаляется только атрибутированной чисткой) |
-| `/workers/api_tls/servers/<type>` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<int>,"updated_by":"etcdnode"}` | лидер EtcdNode по `POST /api/admin-panel/workers/{type}/server-cert` (процесс K) | API-обработчик секции `s3worker` (`POST /api/s3worker/server-cert`) и API-обработчик секции `admin-panel` — только `generated`/`updated_unix` в `GET /api/admin-panel/workers/{type}/server-cert` и redacted-значение в `POST /api/admin-panel/keys` (redaction — [09-api-sections.md](09-api-sections.md) §5); закрытый ключ и материал серта панели не отдаются | серверный серт воркера типа, дочерний от главного CA |
+| `/workers/api_tls/servers/<type>/<instance>` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<int>,"updated_by":"etcdnode"}` | агент EtcdNode (процесс K): по панельному `POST /api/admin-panel/workers/{type}/server-cert` (лидер под `/etcd/leader`) **для каждого атрибутированного контейнера типа**, либо по выдаче воркеру `POST /api/s3worker/server-cert` с `{"instance":"<id>"}` (обработчик любого живого агента, атомарная мутация txn по отсутствию ключа адресуется клиентскому URL лидера etcd по правилу [07-api.md](07-api.md) §2 «Декларация состава», не перезаписывая параллельный выпуск) | API-обработчик секции `s3worker` (`POST /api/s3worker/server-cert`, выдача всегда чтением из etcd) и API-обработчик секции `admin-panel` — только факты `generated`/`items` в `GET /api/admin-panel/workers/{type}/server-cert` и redacted-значение в `POST /api/admin-panel/keys` (redaction — [09-api-sections.md](09-api-sections.md) §5); закрытый ключ ни панели, ни в логи | серверный серт воркера конкретного контейнера `(type, instance)`, дочерний от главного CA |
 | `/settings/s3worker/etcd-backup/accesskey` | строка-секрет | seed на bootstrap (txn «ключа нет», перезаписи нет, оператор не управляет) | только лидер EtcdNode (имплементер `s3worker` инжектирует `S3W_ETCD_BACKUP_ACCESSKEY`) | спец-пара для ключа `backups` etcd-backup кластера, панели не отдаётся (redaction — [09-api-sections.md](09-api-sections.md) §5) |
 | `/settings/s3worker/etcd-backup/secretkey` | строка-секрет | seed на bootstrap (txn «ключа нет», перезаписи нет, оператор не управляет) | только лидер EtcdNode (имплементер `s3worker` инжектирует `S3W_ETCD_BACKUP_SECRETKEY`) | спец-пара для ключа `backups` etcd-backup кластера, панели не отдаётся (redaction — [09-api-sections.md](09-api-sections.md) §5) |
 
@@ -48,7 +48,9 @@
 агента — `/etcd/config`.
 `/workers/api_tls/**` панель НЕ пишет: серверный ключ
 `/workers/api_tls/etcdnode` пишут seed (bootstrap) и лидер EtcdNode,
-клиентские `/workers/api_tls/clients/<name>` — только лидер. Координационные
+клиентские `/workers/api_tls/clients/<name>` — только лидер, серверные серты
+воркеров `/workers/api_tls/servers/<type>/<instance>` — агент EtcdNode
+(процесс K). Координационные
 ключи `/etcd/{leader,instances,work}` вне
 панельного контракта. Unknown-ключи — не ошибка (толерантные парсеры, как
 pg/kafka/valkey/s3).
@@ -56,13 +58,16 @@ pg/kafka/valkey/s3).
 ### Параметры выпуска сертов API
 
 Единственное место канонических параметров и SAN серверного серта воркера —
-настоящий раздел §1. Канонический набор SAN серверного серта воркера типа
-`/workers/api_tls/servers/<type>`: DNS-имена всех атрибутированных
-контейнеров этого типа в сети `/settings/docker/network` по правилу
-имплементера ([11-workers.md](11-workers.md) §5 для `s3worker`), дубликаты
-убираются; канонический набор SAN для `/workers/api_tls/etcdnode` не меняется
-(см. ниже). Параметры выпуска серверного серта воркера: CN `<type>`, EKU
-`serverAuth`, срок 3650 дней, подпись `client_ca_key_pem` ключа
+настоящий раздел §1. **Один серт на атрибутированный контейнер**
+`(type, instance)`: канонический SAN-набор серверного серта воркера ключа
+`/workers/api_tls/servers/<type>/<instance>` = DNS-имя именно этого контейнера
+в сети `/settings/docker/network` из docker-факта атрибутированных
+контейнеров (метки — [11-workers.md](11-workers.md) §3; имя/сетевой алиас —
+[11-workers.md](11-workers.md) §5 для `s3worker`,
+[04-placement.md](04-placement.md) §2.1 для `etcdnode`, дубликаты
+убираются); канонический набор SAN для `/workers/api_tls/etcdnode` не меняется
+(см. ниже). Параметры выпуска серверного серта воркера: CN = `<dnsName>`
+этого контейнера, EKU `serverAuth`, срок 3650 дней, подпись `client_ca_key_pem` ключа
 `/workers/api_tls/etcdnode`, `updated_by:"etcdnode"`; при перевыпуске
 сохраняются `client_ca_pem` и `client_ca_key_pem`. Никому не отдаются закрытый
 материал `client_ca_key_pem` и каноническая пара (`client_ca_pem` +
@@ -146,9 +151,29 @@ bootstrap — `etcdnode-seed`; лидер при перевыпуске серв
   запись — RMW по `mod_revision` (ключа нет — txn `version==0`),
   проигранная гонка — 503 и повтор клиента; для `etcdnode` каноническое
   хранилище числа — `/etcd/config` (правило §6.2).
-- **Серверный серт воркера** `/workers/api_tls/servers/<type>` выпускается по
-  параметрам §1; закрытый `client_ca_key_pem` не покидает EtcdNode, публичный
+- **Серверный серт воркера** `/workers/api_tls/servers/<type>/<instance>`
+  выпускается **по экземпляру** по параметрам §1: панельный POST выполняет
+  лидер под `/etcd/leader`
+  ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §1),
+  выдачу воркеру принимает обработчик любого живого агента EtcdNode и адресует
+  атомарную мутацию клиентскому URL лидера etcd
+  ([07-api.md](07-api.md) §2 «Декларация состава»). Два пути записи:
+  (а) ключа нет — `txn version==0` (`NotExists`), не перезаписывая
+  параллельный выпуск; (б) ключ существует, но серт `INVALID` — перевыпуск
+  с условной заменой по `ModRevisionEqual(key, read.ModRevision)`, не трогая
+  валидный параллельный выпуск. Выдача всегда идёт чтением из etcd с
+  обязательной валидацией серта перед отдачей; при невозможности получить
+  валидный серт — 503 (недоступность/ошибка etcd), невалидный серт не
+  выдаётся; закрытый `client_ca_key_pem` не покидает EtcdNode, публичный
   `client_ca_pem` выдаётся по правилу §1.
+- **Домены воркера `/s3/clusters/` и `/s3worker/`** — доступны воркеру только
+  через `/api/s3worker/*` для записи, чтения и **удаления** строго внутри этих
+  доменов (точные префиксы, префикс, равный ключу, удаляет этот ключ; любой
+  префикс вне доменов или без ведущего `/` отклоняется целиком — 400; ошибка
+  etcd — 503; [07-api.md](07-api.md) §2,
+  [09-api-sections.md](09-api-sections.md) §2). Отдельный процесс или
+  перечисление состояний для удаления не вводится — stateless
+  gateway-операция.
 - **Координационные ключи `/workers/coordination/**`** пишут только
   API-обработчик heartbeat (тип `s3worker`) и процесс J (лидер EtcdNode, тип
   `etcdnode`, с `unix` = момент наблюдения lease-ключа и `updated_unix` =
diff --git a/arch/etcdnode/07-api.md b/arch/etcdnode/07-api.md
index e667e20..aac9bad 100644
--- a/arch/etcdnode/07-api.md
+++ b/arch/etcdnode/07-api.md
@@ -55,12 +55,13 @@ seed, external) на `:8080`; URL — `https://<имя узла>:8080`
 | `GET /api/admin-panel/cluster/maintenance` | статус обслуживания | 200, 503 |
 | `PUT /api/admin-panel/workers/{type}/count` | `{"count":N}` → `{"type":"<type>","count":N}` | 200, 400, 404, 409, 503 |
 | `GET /api/admin-panel/workers/{type}` | `{"items":[{"instance":"<id>","address":"<url>","status":"<status>","leader":<bool>,"last_seen_unix":<int>}]}` | 200, 404, 503 |
-| `POST /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"updated_unix":<int>}` | 200, 404, 503 |
-| `GET /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"updated_unix":<int>?}` | 200, 404, 503 |
+| `POST /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>}]}` | 200, 404, 503 |
+| `GET /api/admin-panel/workers/{type}/server-cert` | → `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>?}]}` | 200, 404, 503 |
 | `POST /api/s3worker/settings` | `{"items":[{"key":"<ключ>","value_b64":"<base64>"}]}` → `{"written":<int>}` | 200, 400, 503 |
 | `POST /api/s3worker/settings/read` | `{"prefixes":["<префикс>",…]}` → `{"items":[{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}]}` | 200, 400, 503 |
+| `POST /api/s3worker/settings/delete` | `{"prefixes":["<префикс>",…]}` → `{"deleted":<int>}` | 200, 400, 503 |
 | `POST /api/s3worker/heartbeat` | `{"instance":"<id>","address":"<url>","leader_claim":<bool>,"unix":<int>}` → `{"accepted":<bool>}` | 200, 400, 503 |
-| `POST /api/s3worker/server-cert` | пустое → `{"cert_pem":"<PEM>","key_pem":"<PEM>","ca_pem":"<PEM>","updated_unix":<int>}` | 200, 404, 409, 503 |
+| `POST /api/s3worker/server-cert` | `{"instance":"<id>"}` → `{"cert_pem":"<PEM>","key_pem":"<PEM>","ca_pem":"<PEM>","updated_unix":<int>}` | 200, 400, 503 |
 
 Прежние маршруты операции рестарта и публичного чтения конфига удалены без
 замены: с валидным клиентским сертом обращения к ним получают 404 (без
@@ -186,18 +187,27 @@ managed-узлов (по одному за тик, [05-membership.md](05-members
   поле `address` отметки, `last_seen_unix` = поле `unix` отметки
   ([processes/j-worker-coordination.md](processes/j-worker-coordination.md) §3).
 - `POST /api/admin-panel/workers/{type}/server-cert`: ответ
-  `{"type":"<type>","generated":<bool>,"updated_unix":<int>}`; 404 —
-  неизвестный тип; 503 — нет `client_ca_key_pem` или ошибка etcd; повтор
-  идемпотентен (`generated=false`, если валидный серт уже есть); закрытый
-  ключ не отдаётся ([09-api-sections.md](09-api-sections.md) §5;
-  [processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §2–§3).
+  `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>}]}`;
+  404 — неизвестный тип; 503 — нет `client_ca_key_pem`, нет docker-факта
+  атрибутированных контейнеров, не-лидер, ошибка etcd. Перебирает ВСЕ
+  атрибутированные контейнеры типа и идемпотентно выпускает серт только тем,
+  у кого нет `VALID` (по экземпляру `(type, instance)`, CN/SAN — DNS-имя
+  именно этого контейнера); `generated` сверху — был ли хотя бы один выпуск,
+  в `items` — был ли выпуск для этого контейнера; `items` сортируются по
+  `instance` (`Ordinal`); закрытый ключ не отдаётся
+  ([09-api-sections.md](09-api-sections.md) §5;
+  [processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §1–§3).
   Генерация выполняется только лидером под `/etcd/leader`
   ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §1):
   на агенте без клейма `/etcd/leader` возвращается 503 с повтором клиента.
 - `GET /api/admin-panel/workers/{type}/server-cert`: ответ
-  `{"type":"<type>","generated":<bool>,"updated_unix":<int>?}`
-  (`updated_unix` отсутствует при `generated=false`); 404 — неизвестный тип;
-  503 — etcd недоступен.
+  `{"type":"<type>","generated":<bool>,"items":[{"instance":"<id>","generated":<bool>,"updated_unix":<int>?}]}`;
+  `generated` сверху — все ли контейнеры обеспечены валидным сертом (`true`
+  при пустом `items`), `updated_unix` в элементе отсутствует при
+  `generated=false`; `items` сортируются по `instance` (`Ordinal`); 404 —
+  неизвестный тип; 503 — нет docker-факта атрибутированных контейнеров или
+  ошибка etcd; закрытый ключ не отдаётся
+  ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §2).
 - `POST /api/s3worker/settings`: тело
   `{"items":[{"key":"<ключ>","value_b64":"<base64>"}]}`; непустой массив,
   каждый `key` с ведущим `/` в пределах `/s3/clusters/` или `/s3worker/`,
@@ -212,6 +222,15 @@ managed-узлов (по одному за тик, [05-membership.md](05-members
   `{"items":[{"key":"<ключ>","value_b64":"<base64>","mod_revision":<int>,"version":<int>}]}`;
   порядок по ключу (`Ordinal`), пересечения не дублируются; пустой результат —
   200 `{"items":[]}`; невалидное тело/префикс — 400; ошибка etcd — 503.
+- `POST /api/s3worker/settings/delete`: тело
+  `{"prefixes":["<префикс>",…]}`; непустой массив непустых строк с ведущим
+  `/` строго в пределах доменов `/s3/clusters/` и `/s3worker/`; удаление по
+  точным префиксам (префикс, равный ключу, удаляет этот ключ); любая
+  невалидная запись (в т. ч. пустой массив, пустая/нестроковая строка,
+  префикс без ведущего `/` или вне доменов) отклоняет запрос целиком — 400;
+  ответ `{"deleted":<int>}` — число удалённых ключей; удаление выполняется
+  через gateway агента с кредами `root`
+  ([10-etcd-auth.md](10-etcd-auth.md) §2); ошибка etcd — 503.
 - `POST /api/s3worker/heartbeat`: тело
   `{"instance":"<id>","address":"<url>","leader_claim":<bool>,"unix":<int>}`;
   запись в `/workers/coordination/s3worker/heartbeats/<instance>`
@@ -220,10 +239,24 @@ managed-узлов (по одному за тик, [05-membership.md](05-members
   ответ `{"accepted":<bool>}`; 400 — невалидное тело (пустой `instance`,
   не-https-URL без хоста, не-bool `leader_claim`, `unix ≤ 0`); 503 — ошибка
   etcd.
-- `POST /api/s3worker/server-cert`: тело пустое; ответ
+- `POST /api/s3worker/server-cert`: тело `{"instance":"<id>"}`; ответ
   `{"cert_pem":"<PEM>","key_pem":"<PEM>","ca_pem":"<PEM>","updated_unix":<int>}`
-  по валидному клиентскому серту `s3worker`; до генерации панелью — 404/409,
-  воркер повторяет; 503 — ошибка etcd; полный автомат —
+  серта **своего** контейнера по валидному клиентскому серту `s3worker`
+  (`ca_pem` — публичный `client_ca_pem` ключа `/workers/api_tls/etcdnode`,
+  выдаётся для доверия по правилу
+  [00-etcd-contract.md](00-etcd-contract.md) §1). Если серта ещё нет,
+  EtcdNode выпускает его сам и атомарно записывает в etcd по ключу
+  `/workers/api_tls/servers/<type>/<instance>` с txn по отсутствию ключа
+  (`NotExists`), если существующий серт `INVALID` — перевыпускает с условной
+  заменой по `ModRevisionEqual(key, read.ModRevision)`, не перезаписывая
+  валидный параллельный выпуск; после чего отдаёт сертификат,
+  **прочитанный из etcd и провалидированный** (при невозможности получить
+  валидный серт — 503, невалидный серт не выдаётся). Запрос принимает
+  обработчик любого живого агента EtcdNode, сам адресующий мутацию
+  клиентскому URL лидера etcd по правилу «Декларация состава» настоящего §2;
+  400 — невалидное тело; 503 — недоступность/ошибка etcd (в т. ч. нет
+  `client_ca_key_pem` в etcd), воркер повторяет (коды 404 и 409 не
+  используются); полный автомат —
   [processes/k-worker-server-cert.md](processes/k-worker-server-cert.md).
 
 ## 3. Серверный серт, клиентские серты и дискавери
@@ -296,6 +329,6 @@ discovery. Конкретика клиента — его контракт (па
   (`GET /api/admin-panel/workers/{type}`).
 - **EtcdNode-сосед** — клиент секции `/api/etcd/*`: config, stop, password
    ([09-api-sections.md](09-api-sections.md) §2).
-- **S3Worker** — активный клиент секции `/api/s3worker/*`: 4 операции §2
+- **S3Worker** — активный клиент секции `/api/s3worker/*`: 5 операций §2
    ([09-api-sections.md](09-api-sections.md) §2).
 - **Приложения** в API не ходят.
diff --git a/arch/etcdnode/08-operability.md b/arch/etcdnode/08-operability.md
index b83919c..862f0b2 100644
--- a/arch/etcdnode/08-operability.md
+++ b/arch/etcdnode/08-operability.md
@@ -123,7 +123,10 @@ DR-выгрузки слепков — ключ `/etcd/snapshots` (панель
 `admin-get-workers`, `admin-post-worker-server-cert`,
 `admin-get-worker-server-cert`, `s3worker-settings`,
 `s3worker-settings-read`, `s3worker-heartbeat`, `s3worker-server-cert`;
-метка `code` — фактический код ответа ([07-api.md](07-api.md) §2).
+метка `code` — фактический код ответа ([07-api.md](07-api.md) §2). Метки
+`admin-post-worker-server-cert`, `admin-get-worker-server-cert` и
+`s3worker-server-cert` учитывают по-контейнерные операции; набор имён меток
+не меняется, отдельная метка для `settings/delete` не вводится.
 `POST /api/etcd/stop` не учитывается.
 
 ## 5. Конфигурация из etcd и fail-fast
diff --git a/arch/etcdnode/09-api-sections.md b/arch/etcdnode/09-api-sections.md
index 039fe36..be6097b 100644
--- a/arch/etcdnode/09-api-sections.md
+++ b/arch/etcdnode/09-api-sections.md
@@ -18,7 +18,7 @@
 |---|---|---|---|
 | `/api/etcd/*` | EtcdNode как клиент другого EtcdNode | `etcdnode` | config GET/PUT, stop, password |
 | `/api/admin-panel/*` | AdminPanel | `adminpanel` | config GET/PUT, keys, cluster members/alarms/maintenance; 4 операции воркеров (`PUT .../workers/{type}/count`, `GET .../workers/{type}`, `POST`/`GET .../workers/{type}/server-cert`) |
-| `/api/s3worker/*` | S3Worker | `s3worker` | 4 операции из [07-api.md](07-api.md) §2: `POST /settings`, `POST /settings/read`, `POST /heartbeat`, `POST /server-cert` |
+| `/api/s3worker/*` | S3Worker | `s3worker` | 5 операций из [07-api.md](07-api.md) §2: `POST /settings`, `POST /settings/read`, `POST /settings/delete`, `POST /heartbeat`, `POST /server-cert` |
 
 Правила авторизации:
 
@@ -80,7 +80,7 @@ Redaction секретов в ответах `POST /api/admin-panel/keys` — о
 | `/workers/api_tls/etcdnode` | `key_pem`, `client_ca_key_pem` |
 | `/workers/api_tls/clients/adminpanel` | ничего (свой серт и ключ панели) |
 | `/workers/api_tls/clients/<имя>` | `key_pem` |
-| `/workers/api_tls/servers/<type>` | `key_pem` (остальные поля, включая `cert_pem` и `updated_unix`, сохраняются) |
+| `/workers/api_tls/servers/<type>/<instance>` (все ключи под префиксом `/workers/api_tls/servers/`) | `key_pem` (остальные поля, включая `cert_pem` и `updated_unix`, сохраняются) |
 | `/settings/s3worker/etcd-backup/**` | значение полностью маскируется элементом `{"key","error"}` с фиксированным текстом без секрета |
 
 Redaction выполняется по JSON-полям значения: ключ
@@ -95,8 +95,10 @@ Redaction выполняется по JSON-полям значения: ключ
 (битый JSON, массив, строка, число и т. п.), не отдаётся: элемент
 возвращается как `{"key","error"}` (без `value_b64`, `mod_revision`,
 `version`), чтобы закрытый ключ не утёк; текст `error` фиксированный и
-значения не содержит. Это правило распространяется на оба префикса
-`/workers/api_tls/servers/<type>` и `/settings/s3worker/etcd-backup/**`.
+значения не содержит. Это правило распространяется на префикс
+`/workers/api_tls/servers/` (все ключи
+`/workers/api_tls/servers/<type>/<instance>`) и
+`/settings/s3worker/etcd-backup/**`.
 Несекретные ключи возвращаются как есть (в том
 числе невалидный JSON — raw base64). Список разрешённых префиксов на
 этапе 1 — все ключи; его сужение — roadmap `t06`, redaction от него не
diff --git a/arch/etcdnode/11-workers.md b/arch/etcdnode/11-workers.md
index f9c0979..d688c5a 100644
--- a/arch/etcdnode/11-workers.md
+++ b/arch/etcdnode/11-workers.md
@@ -92,7 +92,7 @@
   (из `/settings/s3worker/etcd-backup/**`; полупара — fail-fast старта,
   [00-etcd-contract.md](00-etcd-contract.md) §1).
 - Серверный серт в env НЕ инжектируется — доставка исключительно по
-  `POST /api/s3worker/server-cert`
-  ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md)).
+  `POST /api/s3worker/server-cert` с указанием своего `instance`
+  ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §1–§3).
 - Политика перезапуска контейнера не ставится: дрифт и подъём обеспечивает
   процесс I ([processes/i-worker-reconcile.md](processes/i-worker-reconcile.md)).
diff --git a/arch/etcdnode/12-worker-coordination.md b/arch/etcdnode/12-worker-coordination.md
index 4256fdf..3030b21 100644
--- a/arch/etcdnode/12-worker-coordination.md
+++ b/arch/etcdnode/12-worker-coordination.md
@@ -63,9 +63,9 @@
 | `/s3worker/rotations/<C>` | заявки ротации кредов кластера `<C>` |
 | `/s3worker/probes/<C>` | результаты зондов кластера `<C>` |
 
-Все ключи пишутся только через `POST /api/s3worker/settings` (префикс
-`/s3worker/`); EtcdNode проверяет только границы ключей и не интерпретирует
-семантику. Ключ `/s3worker/api/<id>` из pg НЕ переносится: адрес и статус
+Все ключи пишутся только через `POST /api/s3worker/settings` и удаляются
+только через `POST /api/s3worker/settings/delete` (префикс `/s3worker/`),
+EtcdNode не интерпретирует семантику. Ключ `/s3worker/api/<id>` из pg НЕ переносится: адрес и статус
 выдаёт `GET /api/admin-panel/workers/{type}` по отметке
 ([07-api.md](07-api.md) §2), серверный серт выпускает EtcdNode
 ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md)).
diff --git a/arch/etcdnode/processes/enums.md b/arch/etcdnode/processes/enums.md
index 37acf39..fed7d7b 100644
--- a/arch/etcdnode/processes/enums.md
+++ b/arch/etcdnode/processes/enums.md
@@ -162,14 +162,14 @@ Docker-политика перезапуска контейнеров EtcdNode 
 
 ## 13. Состояния серверного серта воркера
 
-Полная таблица состояний ключа `/workers/api_tls/servers/<type>`; все
+Полная таблица состояний ключа `/workers/api_tls/servers/<type>/<instance>`; все
 переходы и условия — [K](k-worker-server-cert.md) §2.
 
 | Значение | Условие |
 |---|---|
-| `NOT_GENERATED` | Ключа `/workers/api_tls/servers/<type>` нет; `POST /api/s3worker/server-cert` до генерации панелью — 404/409, воркер повторяет |
+| `NOT_GENERATED` | Ключа `/workers/api_tls/servers/<type>/<instance>` нет; при запросе воркера EtcdNode выпускает его сам атомарно (txn по отсутствию ключа по клиентскому URL лидера etcd), затем отдаёт серт, прочитанный из etcd и провалидированный; недоступность/ошибка etcd — 503, воркер повторяет |
 | `CA_MISSING` | `client_ca_key_pem` ключа `/workers/api_tls/etcdnode` отсутствует или не парсится; генерация невозможна, 503 |
 | `GENERATION_FAILED` | Ошибка выпуска или записи ключа; существующий ключ не меняется, 503 |
-| `VALID` | Серт парсится, не истёк, EKU `serverAuth`, подпись совпадает с `client_ca_pem`, SAN покрывает канонический набор |
-| `INVALID` | Битый PEM, истёк, неверный EKU, чужой CA или SAN не покрывает DNS-имена контейнеров; требуется перевыпуск |
-| `ISSUED` | Воркер получил `cert_pem`, `key_pem`, `ca_pem` и `updated_unix` по `POST /api/s3worker/server-cert`; состояние etcd не меняется |
+| `VALID` | Серт парсится, не истёк, CN/SAN = DNS-имя этого контейнера, EKU `serverAuth`, подпись совпадает с `client_ca_pem` |
+| `INVALID` | Битый PEM, истёк, неверный EKU, чужой CA или CN/SAN не покрывают DNS-имя контейнера; требуется перевыпуск с новым `updated_unix`, при выдаче воркеру — по `TxnCompare.ModRevisionEqual(key, read.ModRevision)` и обязательной валидации прочитанного из etcd серта (без валидного серта — 503) |
+| `ISSUED` | Воркер получил `cert_pem`, `key_pem`, `ca_pem` и `updated_unix` своего контейнера по `POST /api/s3worker/server-cert` с `instance`, серт прочитан из etcd и провалидирован; состояние etcd не меняется |
diff --git a/arch/etcdnode/processes/f-api-tls.md b/arch/etcdnode/processes/f-api-tls.md
index 2a7871b..657c602 100644
--- a/arch/etcdnode/processes/f-api-tls.md
+++ b/arch/etcdnode/processes/f-api-tls.md
@@ -130,7 +130,8 @@
   `e-services` пересоздаёт контейнер сервиса с актуальным env
    ([e-services.md](e-services.md) §5), панель проверяет через API (этап 2).
 - Серверные серты воркеров выпускает процесс
-  [K](k-worker-server-cert.md) в `/workers/api_tls/servers/<type>`;
+  [K](k-worker-server-cert.md) в `/workers/api_tls/servers/<type>/<instance>`
+  (по экземпляру);
   перевыпуск `/workers/api_tls/etcdnode` их не заменяет.
 
 ## 7. Идемпотентность и takeover
diff --git a/arch/etcdnode/processes/k-worker-server-cert.md b/arch/etcdnode/processes/k-worker-server-cert.md
index 504769e..779ad86 100644
--- a/arch/etcdnode/processes/k-worker-server-cert.md
+++ b/arch/etcdnode/processes/k-worker-server-cert.md
@@ -1,23 +1,32 @@
 # K. Выпуск и выдача серверного серта воркера
 
-Уровень 4. Отдельный процесс выпуска серверного серта воркера типа по запросу
-панели и выдачи его воркеру по mTLS. Контракт ключей и параметры выпуска —
-[../00-etcd-contract.md](../00-etcd-contract.md) §1–§2; API —
-[../07-api.md](../07-api.md) §2; redaction —
-[../09-api-sections.md](../09-api-sections.md) §5; состояния —
+Уровень 4. Отдельный процесс по-контейнерного выпуска серверного серта
+воркера по запросу панели и выдачи его воркеру по mTLS. Контракт ключей и
+параметры выпуска — [../00-etcd-contract.md](../00-etcd-contract.md) §1–§2;
+API — [../07-api.md](../07-api.md) §2; redaction —
+[../09-api-sections.md](../09-api-sections.md) §5; атрибуция и имена
+контейнеров — [../11-workers.md](../11-workers.md) §3, §5; состояния —
 [enums.md](enums.md) §13.
 
 ## 1. Исполнитель, вход и запреты
 
-- **Генерация** — только лидер под `/etcd/leader` по запросу панели
-  `POST /api/admin-panel/workers/{type}/server-cert`
+- **Вход** — главный CA `/workers/api_tls/etcdnode` (`client_ca_pem`,
+  `client_ca_key_pem`), перечень атрибутированных контейнеров типа
+  `(instance, dnsName)` из docker-факта (метки —
+  [../11-workers.md](../11-workers.md) §3), ключи
+  `/workers/api_tls/servers/<type>/<instance>`; **выход** — только
+  `/workers/api_tls/servers/<type>/<instance>`.
+- **Панельный `POST /api/admin-panel/workers/{type}/server-cert`** выполняет
+  лидер под `/etcd/leader` и перебирает ВСЕ атрибутированные контейнеры типа
   ([../07-api.md](../07-api.md) §2).
-- **Выдача** — API-обработчик секции `s3worker` по
-  `POST /api/s3worker/server-cert` через установленный mTLS-канал
-  (CN `s3worker`).
-- **Вход** — `/workers/api_tls/etcdnode` (`client_ca_pem`,
-  `client_ca_key_pem`), `/workers/api_tls/servers/<type>`; **выход** — только
-  `/workers/api_tls/servers/<type>`.
+- **Выдача воркеру `POST /api/s3worker/server-cert`** с телом
+  `{"instance":"<id>"}` (mTLS CN `s3worker`) принимает обработчик любого
+  живого агента EtcdNode: агент сам адресует мутацию клиентскому URL лидера
+  etcd по правилу «Декларация состава»
+  ([../07-api.md](../07-api.md) §2) и отдаёт сертификат, прочитанный из etcd
+  после атомарной записи.
+- **Запись атомарная**: txn по отсутствию ключа (`TxnCompare.NotExists`),
+  выдача — чтением записанного ключа из etcd с обязательной валидацией.
 - Единственное место параметров выпуска, SAN-набора и запрета отдачи закрытого
   CA-материала — [../00-etcd-contract.md](../00-etcd-contract.md) §1–§2;
   процесс на него ссылается без пересказа и сверяет ключ с этим каноном.
@@ -25,26 +34,38 @@
 ## 2. Состояния и переходы
 
 Полная таблица состояний — [enums.md](enums.md) §13; ниже все условия и
-переходы.
+переходы **по экземпляру `(type, instance)`**.
 
 | Состояние | Условие | Действие | Переход |
 |---|---|---|---|
-| `NOT_GENERATED` | Ключа `/workers/api_tls/servers/<type>` нет | Панель `POST` инициирует выпуск; `POST /api/s3worker/server-cert` — 404/409, воркер повторяет | `VALID` либо `CA_MISSING`/`GENERATION_FAILED` |
-| `CA_MISSING` | `client_ca_key_pem` отсутствует или не парсится | Лог «выпуск невозможен» без значений, 503; повтор `POST` панели; решение принимается по факту ключа на каждый запрос | `VALID` |
-| `GENERATION_FAILED` | Ошибка выпуска/записи; существующий ключ не меняется | 503; повтор `POST` панели; решение принимается по факту ключа на каждый запрос | `VALID` |
-| `VALID` | Парсится, не истёк, EKU `serverAuth`, подпись совпадает с `client_ca_pem`, SAN покрывает канонический набор | Повтор `POST` панели идемпотентен (`generated:false`); `POST /api/s3worker/server-cert` → выдача | `ISSUED` |
-| `INVALID` | Битый PEM / истёк / неверный EKU / чужой CA / SAN не покрывает имена контейнеров | Перевыпуск с новым `updated_unix` и `generated:true` | `VALID` либо `GENERATION_FAILED` |
-| `ISSUED` | Воркер получил `cert_pem`, `key_pem`, `ca_pem` = `client_ca_pem`, `updated_unix` | Состояние etcd не меняется | `VALID` |
+| `NOT_GENERATED` | Ключа `/workers/api_tls/servers/<type>/<instance>` нет | Панельный `POST` инициирует выпуск для этого контейнера. При `POST /api/s3worker/server-cert` EtcdNode **выпускает серт сам**, адресует атомарную запись txn по отсутствию ключа (`TxnCompare.NotExists(key)`) клиентскому URL лидера etcd по правилу [../07-api.md](../07-api.md) §2, не перезаписывая параллельный выпуск, затем отдаёт сертификат, **прочитанный из etcd** и провалидированный; недоступность/ошибка etcd — 503, воркер повторяет | `VALID`/`ISSUED` либо `CA_MISSING`/`GENERATION_FAILED`; при проигрыше сравнения — повторное чтение и валидация |
+| `CA_MISSING` | `client_ca_key_pem` отсутствует или не парсится | Лог «выпуск невозможен» без значений, 503; повтор `POST` панели или воркера; решение принимается по факту ключа на каждый запрос | `VALID` |
+| `GENERATION_FAILED` | Ошибка выпуска/записи; существующий ключ экземпляра не меняется | 503; повтор `POST` панели или воркера; решение принимается по факту ключа на каждый запрос | `VALID` |
+| `VALID` | Парсится, не истёк, EKU `serverAuth`, подпись совпадает с `client_ca_pem`, CN/SAN = DNS-имя именно этого контейнера | Повтор `POST` панели идемпотентен (`generated:false` для этого контейнера); `POST /api/s3worker/server-cert` → выдача серта, прочитанного из etcd и провалидированного | `ISSUED` |
+| `INVALID` | Битый PEM / истёк / неверный EKU / чужой CA / CN или SAN не совпадает с DNS-именем контейнера | Перевыпуск с новым `updated_unix`: при панельном `POST` — `generated:true` для этого контейнера; при выдаче воркеру — перевыпуск с условной заменой по `TxnCompare.ModRevisionEqual(key, read.ModRevision)`, не трогая валидный параллельный выпуск, затем обязательная валидация прочитанного из etcd серта; при проигрыше сравнения — повторное чтение и валидация, при невозможности получить валидный серт — 503 (недоступность/ошибка etcd), невалидный серт не выдаётся | `VALID` (`ISSUED` при выдаче) либо `GENERATION_FAILED` |
+| `ISSUED` | Воркер получил `cert_pem`, `key_pem`, `ca_pem` = публичный `client_ca_pem`, `updated_unix` **своего** контейнера, прочитанные из etcd | Состояние etcd не меняется | `VALID` |
+
+Правила перебора и ответов панели ([../07-api.md](../07-api.md) §2):
+
+- `POST` панели перебирает ВСЕ атрибутированные контейнеры типа и идемпотентно
+  выпускает только тем, у кого нет `VALID`; `generated` сверху = был ли хотя бы
+  один выпуск, в `items` — был ли выпуск для этого контейнера.
+- `GET` проверяет все контейнеры типа; `generated` сверху = все ли
+  контейнеры обеспечены валидным сертом (`true` при пустом `items`);
+  `items` сортируются по `instance` (`Ordinal`).
 
 ## 3. Идемпотентность, takeover и redaction
 
-Решение по факту ключа на каждый запрос; конкурентную генерацию исключает
-единый лидер-клейм `/etcd/leader`; новый лидер после takeover пересчитывает
-состояние по ключу. Панель получает `type`, `generated`, `updated_unix` без
-закрытого ключа ([../09-api-sections.md](../09-api-sections.md) §5); выдача
+Решение по факту ключа каждого экземпляра на каждый запрос; конкурентную
+генерацию исключают условные txn (`NotExists` / `ModRevisionEqual`) по
+клиентскому URL лидера etcd (панельный `POST` дополнительно под
+`/etcd/leader`); новый лидер после takeover пересчитывает состояние по факту.
+Панели — только `type`, `generated`, `items` без закрытого ключа
+([../09-api-sections.md](../09-api-sections.md) §5); выдача
 `cert_pem`/`key_pem` — только по валидному клиентскому серту `s3worker`
 ([../07-api.md](../07-api.md) §2). Публичный `client_ca_pem` выдаётся для
-доверия по правилу [../00-etcd-contract.md](../00-etcd-contract.md) §1.
+доверия по правилу [../00-etcd-contract.md](../00-etcd-contract.md) §1
+(в т. ч. полем `ca_pem` ответа `POST /api/s3worker/server-cert`).
 
 ## 4. Доверие на API воркера
 
EXIT=0
```

#### `/tmp/datacluster-stage4-checks/t1-canon-review-fix.log` (job `bash-16463bca1ed44a99`)

```text
--- MODREVISIONEQUAL
arch/etcdnode/00-etcd-contract.md:40:| `/workers/api_tls/servers/<type>/<instance>` | JSON `{"cert_pem":"<PEM>","key_pem":"<PEM>","updated_unix":<int>,"updated_by":"etcdnode"}` | агент EtcdNode (процесс K): по панельному `POST /api/admin-panel/workers/{type}/server-cert` (лидер под `/etcd/leader`) **для каждого атрибутированного контейнера типа**, либо по выдаче воркеру `POST /api/s3worker/server-cert` с `{"instance":"<id>"}` (обработчик любого живого агента, атомарная мутация txn по отсутствию ключа адресуется клиентскому URL лидера etcd по правилу [07-api.md](07-api.md) §2 «Декларация состава», не перезаписывая параллельный выпуск; при `INVALID` — перевыпуск по `ModRevisionEqual`; оба пути txn — §2 настоящего документа) | API-обработчик секции `s3worker` (`POST /api/s3worker/server-cert`, выдача всегда чтением из etcd) и API-обработчик секции `admin-panel` — только факты `generated`/`items` в `GET /api/admin-panel/workers/{type}/server-cert` и redacted-значение в `POST /api/admin-panel/keys` (redaction — [09-api-sections.md](09-api-sections.md) §5); закрытый ключ ни панели, ни в логи | серверный серт воркера конкретного контейнера `(type, instance)`, дочерний от главного CA |
arch/etcdnode/00-etcd-contract.md:165:  с условной заменой по `ModRevisionEqual(key, read.ModRevision)`, не трогая
arch/etcdnode/processes/k-worker-server-cert.md:29:  при `INVALID` — `TxnCompare.ModRevisionEqual` (§2 настоящего документа);
arch/etcdnode/processes/k-worker-server-cert.md:46:| `INVALID` | Битый PEM / истёк / неверный EKU / чужой CA / CN или SAN не совпадает с DNS-именем контейнера | Перевыпуск с новым `updated_unix`: при панельном `POST` — `generated:true` для этого контейнера; при выдаче воркеру — перевыпуск с условной заменой по `TxnCompare.ModRevisionEqual(key, read.ModRevision)`, не трогая валидный параллельный выпуск, затем обязательная валидация прочитанного из etcd серта; при проигрыше сравнения — повторное чтение и валидация, при невозможности получить валидный серт — 503 (недоступность/ошибка etcd), невалидный серт не выдаётся | `VALID` (`ISSUED` при выдаче) либо `GENERATION_FAILED` |
arch/etcdnode/processes/k-worker-server-cert.md:61:генерацию исключают условные txn (`NotExists` / `ModRevisionEqual`) по
--- DIFF_CHECK
DIFF_CHECK_EXIT=0
--- GREEN_GATE
NO_404_409
NO_STALE_KEY
--- DIFF_STAT
 arch/etcdnode/00-etcd-contract.md               | 2 +-
 arch/etcdnode/processes/k-worker-server-cert.md | 1 +
 2 files changed, 2 insertions(+), 1 deletion(-)
EXIT=0
```

### Итог и непроверенное

**Итог:** канон `arch/etcdnode/**` приведён к по-контейнерному контракту сертов и зафиксировал `POST /api/s3worker/settings/delete` **до кода**; ровно 9 файлов из карты §2.1; все проверки Шага 3 зелёные; код и тесты не трогались.

**Не проверено (явно):**
- Рантайм-поведение реализаций и интеграционные сценарии: по задаче код/тесты не менялись и сборка/тесты не запускались (канон-задача).
- Реализация и тесты `POST /api/s3worker/settings/delete` — только канон-фиксация, исполнение закреплено за этапом 5.
- Фактическая проверка иерархичности всех ссылок и отсутствия дублирования выполнена чтением диффа, а не автоматическим гейтом (автоматический гейт в плане не предусмотрен).
