# S3-кластеры: ключи кластера `/s3/clusters/<C>/`

Уровень 3. Полный контракт ключей контроль-плейна домена, кто и когда пишет,
канонические примеры значений. Родитель — [README.md](README.md); соседи —
[01-transport.md](01-transport.md),
[03-observation-statuses.md](03-observation-statuses.md),
[06-secrets.md](06-secrets.md), [08-coordination.md](08-coordination.md).
Координация воркера — [08-coordination.md](08-coordination.md) и единственное
место списка ключей `/s3worker/**` в `arch/etcdnode/12-worker-coordination.md` §4
(именем файла в тексте без ссылки); детали масштабирования и ротации — в
документах `s3worker/03-node-scaling.md`, `s3worker/05-mesh-governance.md` и
`s3worker/processes/h-credentials-rotator.md` (текстом без ссылок).

Все записи, чтения и удаления ключей выполняет воркер через
`POST /api/s3worker/settings`, `POST /api/s3worker/settings/read` и
`POST /api/s3worker/settings/delete` EtcdNode ([01-transport.md](01-transport.md)
§1): декларативные ключи — по заявке панели в прикладной API воркера, ключи
факта — в ходе своих процессов. EtcdNode проверяет только границы префиксов и
формат запроса, семантику задаёт воркер.

## 1. Ключи

| Ключ | Формат значения | Пишет | Примечание |
|---|---|---|---|
| `config` | JSON `{"platform":"owns3","nodes":N,"etcd_backup"?:true,"created_unix":T,"state"?:"NOT_INITIALIZED"\|"TO_REMOVE"}` | воркер через `/api/s3worker/settings` (по заявке панели при создании, `TO_REMOVE`; снимает `state` после инициализации, актуализирует `nodes` при изменении состава, RMW по `mod_revision`) | `state` — только у невыполненных заявок: отсутствие = Active (семантика pg/kafka/valkey); `platform` — единственное значение `"owns3"` (фиксируется при создании навсегда; точка расширения контракта); `nodes` — число инстансов заявки при создании (0..9 — кластер без инстансов валиден), после добавления/вывода инстанса поддерживается воркером равным фактическому составу (структурный предел 0..9; вывод последнего инстанса запрещён, 0 достигается только созданием; операционная рекомендация 2–3 — гео-минимум и бюджет); `etcd_backup` — признак «бэкапный кластер etcd» (bool, default false, пишется только при `true`; фиксируется при создании навсегда — меняется пересозданием кластера, как `platform`; единственный в `/s3/clusters/` — валидация API создания, 409 при коллизии; требует полной спец-пары env воркера — [06-secrets.md](06-secrets.md) §1) |
| `secrets` | JSON `{"root_user","root_password","access_keys":[{"name","access_key","secret_key","policy"}…]}` — формат §2 | воркер через `/api/s3worker/settings` (лениво при provisioning, put-if-absent; ротация — замена целиком, RMW по `mod_revision`) | клиентские креды кластера ([06-secrets.md](06-secrets.md) §1): root-пара админ-грани + статические access keys (`backups` read-write, `panel` read-only; для etcd-backup кластера ключ `backups` подставляется из спец-пары env воркера); читатели — воркер (env инстансов, root админ-граней), `EtcdBackupTargetResolver` агента EtcdNode (ключ `backups`), панель (ключ `panel`); удаляется демонтажем кластера; значения — только env контейнеров и S3-клиенты процессов, никогда журнал/логи/API/UI |
| `nodes/<I>/placement` | JSON-селектор атрибутов хоста: `{"docker_host":"h1"}` (Plain) \| `{"swarm_node":"n1"}` \| `{"swarm_labels":{"geo":"dc1",...}}` \| комбинация атрибутов | воркер через `/api/s3worker/settings` (по заявке панели) | явная привязка инстанса; модель «хост = набор атрибутов» ([04-placement.md](04-placement.md)); привязка = предикат равенства по всем указанным атрибутам; изменение привязки живого инстанса — только выводом/добавлением инстанса (перепривязка на месте не допускается: данные тома привязаны к хосту) |
| `nodes/<I>/resources` | JSON `{"cpu":"2","mem":"4Gi","disk":"200Gi"}` | воркер через `/api/s3worker/settings` (по заявке панели на мутацию ресурсов) | cpu — десятичные ядра 0.01..64, mem/disk — целые GiB, в etcd `"<n>Gi"`; cpu/mem — лимиты контейнера; `disk` — целевой объём volume данных инстанса (декларация: создание volume и операционная квота-наблюдение; жёсткого enforcement-примитива у docker-volume нет — занятость наблюдается `usage` и алертами панели) |
| `nodes/<I>/state` | plain-строка без JSON-квотирования `NOT_INITIALIZED\|PROVISIONING\|RUNNING\|UNREACHABLE\|REMOVING\|TO_REMOVE` (полная таблица всех значений — `s3worker/processes/enums.md` §1) | воркер через `/api/s3worker/settings`: `NOT_INITIALIZED`/`TO_REMOVE` — по заявке панели, остальные — в ходе provisioning/надзора/демонтажа | жизненный цикл инстанса; `UNREACHABLE` ставит надзор по health-пробам (платформенные health-грани — [05-platform.md](05-platform.md) §1) |
| `nodes/<I>/placed_on` | plain-строка без JSON-квотирования — имя docker-хоста `h1` | воркер через `/api/s3worker/settings` (при резолюции placement) | фактическое размещение после резолва селектора ([04-placement.md](04-placement.md) §3); переживает rebuild (том инстанса живёт на этом хосте) |
| `nodes/<I>/usage` | JSON `{"used_bytes":N,"total_bytes":N,"updated_unix":T}` | воркер через `/api/s3worker/settings` (надзор, периодически) | занятость диска инстанса из платформенной админ-грани/метрик; питает квота-наблюдение `resources.disk` и панельные алерты |
| `nodes/<I>/pki` | JSON `{"certificate":"<PeerCertificate JSON>","private_key_pem":"-----BEGIN PRIVATE KEY-----…"}` | воркер через `/api/s3worker/settings` (ленивый выпуск, put-if-absent) | материал инстанса репликационного PKI ([06-secrets.md](06-secrets.md) §2): сертификат выпущен CA кластера, имя = `<I>`; **переживает provision/переезд контейнера** (контейнер пересоздаётся с тем же сертификатом); удаляется вместе с инстансом |
| `links` | JSON `[{"a":"<I1>","b":"<I2>"},…]` | воркер через `/api/s3worker/settings` (по заявке панели на замену целиком) | **граф репликации** — произвольный набор пар между инстансами; full-mesh не инвариант (частичный/незеркальный состав нормален: полнота и симметричность соседей не контролируются — настройка состава зона оркестратора, зонд сверяет только настроенные линки); связь пары реализуется join-механикой двусторонне; применяет воркер (`s3worker/05-mesh-governance.md`): join недостающих пар, снос лишних target-записей; валидация API: имена существуют, `a≠b`, уникальность пар |
| `denylist` | JSON `["<I1>",…]` | воркер через `/api/s3worker/settings` (по заявке панели deny/allow) | **отзыв ключей** кластера — источник истины в etcd; «инстанс в deny-list» = отзыв его ключа: join с ним невозможен, существующие связи с ним сносятся воркером; список доводится воркером до всех RUNNING-инстансов, КРОМЕ DenyList-имён (отозванному собственный список отзывов не нужен — изоляцию обеспечивают записи у соседей и запрет будущих join его сертификата); валидация API: имена существуют |
| `pki/ca` | JSON `{"name":"<C>","publicKeyPem":"-----BEGIN PUBLIC KEY-----…","private_key_pem":"-----BEGIN PRIVATE KEY-----…"}` | воркер через `/api/s3worker/settings` (ленивый выпуск при первом инстансе/deny, put-if-absent) | **CA кластера** репликации — ECDSA P-256; `publicKeyPem` — trust-anchor, передаётся каждому инстансу (`OWNS3_REPLICATION_TRUST_CA`); приватный ключ CA — только воркеру (выпуск сертификатов); ротация CA — вне текущего контракта |
| `pki/orchestrator` | JSON `{"certificate":"<PeerCertificate JSON>","private_key_pem":"…"}` | воркер через `/api/s3worker/settings` (ленивый выпуск вместе с CA) | сертификат оркестратора (имя `orchestrator`, CA кластера) — подпись до-join запросов воркера |
| `endpoints` | plain-строка без JSON-квотирования `<dns-имя>:9000,<dns-имя>:9000,…` | воркер через `/api/s3worker/settings` (после подъёма; RMW при изменении состава) | клиентские адреса пула — **точка дискавери клиентов**; DNS-имена инстансов в единой сети `/settings/docker/network` с контейнерным S3-портом `9000` (без хостовых публикаций); существует ⟺ ≥1 инстанс |

## 2. Канонические примеры значений (критерий приёмки парсеров)

`config` при создании (заявка, воркер по заявке панели):

```json
{"platform":"owns3","nodes":3,
 "created_unix":1760156800,"state":"NOT_INITIALIZED"}
```

`config` Active-кластера (после provisioning — поле `state` снято воркером):

```json
{"platform":"owns3","nodes":3,
 "created_unix":1760156800}
```

`config` с заявкой удаления: то же + `"state":"TO_REMOVE"`.

`config` кластера без инстансов (декларация без развёртывания; provisioning
проходит без docker-мутаций):

```json
{"platform":"owns3","nodes":0,
 "created_unix":1760156800}
```

`config` etcd-backup кластера (признак пишется только при `true`;
единственный в установке — 409 при коллизии):

```json
{"platform":"owns3","nodes":3,"etcd_backup":true,
 "created_unix":1760156800,"state":"NOT_INITIALIZED"}
```

`secrets` (клиентские креды кластера, [06-secrets.md](06-secrets.md) §1;
генерирует воркер; вместо «<32 симв [A-Za-z0-9]>» — криптостойкие
сгенерированные значения):

```json
{"root_user":"s3w-backups-root",
 "root_password":"<32 симв [A-Za-z0-9]>",
 "access_keys":[
   {"name":"backups","access_key":"<32 симв>","secret_key":"<32 симв>","policy":"read-write"},
   {"name":"panel","access_key":"<32 симв>","secret_key":"<32 симв>","policy":"read-only"}]}
```

`placement` — plain: `{"docker_host":"h1"}`; swarm: `{"swarm_node":"n1"}` и
`{"swarm_labels":{"geo":"dc1"}}` (комбинация атрибутов — конъюнкция,
[04-placement.md](04-placement.md) §1–§2).

`resources`: `{"cpu":"2","mem":"4Gi","disk":"200Gi"}`.

`state`: `RUNNING`; `placed_on`: `h1` (plain-строки без кавычек; кавычки в
JSON-объектах выше — часть синтаксиса JSON, а не значение ключа).

`nodes/<I>/pki` (значение — сертификат как экранированная JSON-строка):

```json
{"certificate":"{\"name\":\"east1\",\"publicKeyPem\":\"-----BEGIN PUBLIC KEY-----…\",\"issuedAtUnixMs\":1760156800000,\"expiresAtUnixMs\":0,\"caName\":\"backups\",\"signature\":\"…\"}",
 "private_key_pem":"-----BEGIN PRIVATE KEY-----…"}
```

`links` (частичный граф из трёх инстансов: east1↔east2, east1↔west1, связи
east2↔west1 нет):

```json
[{"a":"east1","b":"east2"},{"a":"east1","b":"west1"}]
```

`denylist`: `["west1"]`.

`pki/ca`:

```json
{"name":"backups",
 "publicKeyPem":"-----BEGIN PUBLIC KEY-----…",
 "private_key_pem":"-----BEGIN PRIVATE KEY-----…"}
```

`usage`:

```json
{"used_bytes":107374182400,"total_bytes":214748364800,
 "updated_unix":1760156860}
```

`endpoints` (DNS-имена инстансов в единой сети контура и контейнерный S3-порт
`9000`):

```text
s3w-backups-east1:9000,s3w-backups-east2:9000
```

## 3. Толерантность парсеров

- **Неизвестные ключи** внутри `/s3/clusters/` — не ошибка: лог + счётчик
  `unknownKeys` читателя (система развивается, парсеры не падают).
- **Новые поля JSON** не ломают чтение: парсеры читают известные поля
  ([03-observation-statuses.md](03-observation-statuses.md) §3,
  [09-panel.md](09-panel.md) §2).
- **Битый JSON** — `parseError`-запись панели без падения тика
  ([09-panel.md](09-panel.md) §2); воркер не перезаписывает нечитаемое значение
  вслепую.
