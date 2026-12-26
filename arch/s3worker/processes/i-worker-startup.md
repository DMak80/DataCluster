# I. Старт воркера и получение серверного серта

Уровень 4. Процесс старта контейнера S3Worker: разбор env клиентского серта и
спец-пары, discovery EtcdNode, получение по-контейнерного серверного серта и
подъём mTLS-грани. Родитель — [эксплуатация](../08-operability.md) §5;
соседи того же уровня — [enums.md](enums.md) §4 (единственная таблица
состояний), [H](h-credentials-rotator.md), [J](j-worker-leader-election.md).
Контракт EtcdNode (`arch/etcdnode/07-api.md` §2–§3,
`arch/etcdnode/00-etcd-contract.md` §1–§2,
`arch/etcdnode/processes/k-worker-server-cert.md` §1–§3) и параметры грани
(`arch/s3worker/07-api.md` §2, `arch/s3worker/README.md` §2) упоминаются
именами файлов и разделами в тексте без ссылок вне иерархии.

## 1. Вход, выход и запреты

- **Вход** — env контейнера `s3worker-<n>`: `S3WORKER_API__TLS__CLIENT_CERT`,
  `S3WORKER_API__TLS__CLIENT_KEY`, `S3WORKER_API__TLS__CLIENT_CA_PEM` (CN
  `s3worker`, инжектирует имплементер `s3worker` EtcdNode), спец-пара
  `S3W_ETCD_BACKUP_ACCESSKEY` / `S3W_ETCD_BACKUP_SECRETKEY`, а также
  `S3Worker:Api:{Instance,AdvertiseUrl,EtcdNodes}` (env
  `S3WORKER_API__INSTANCE`, `S3WORKER_API__ADVERTISE_URL`,
  `S3WORKER_API__ETCD_NODES`; [эксплуатация](../08-operability.md) §5).
- **Выход** — поднятая HTTPS-грань `:8080` на полученном серверном серте в
  состоянии `READY`, после чего запускаются циклы координации по
  [J](j-worker-leader-election.md).
- **Запреты**: прямого etcd-клиента и etcd-кредов у воркера нет; главный CA
  (`client_ca_key_pem`) не запрашивается и не хранится; закрытые ключи
  (`S3WORKER_API__TLS__CLIENT_KEY`, `key_pem` ответа серверного серта) в логи
  и диагностику не попадают; до `READY` закрытые `/api/*` не обслуживаются.

## 2. Состояния и переходы

Полная таблица всех значений — [enums.md](enums.md) §4. Ниже все условия,
действия и граничные случаи переходов.

| Состояние | Условие входа | Действие | Переход |
|---|---|---|---|
| `LOAD_CLIENT_ENV` | Старт процесса контейнера `s3worker-<n>` | Прочитать PEM-пару клиентского серта, публичный `ca_pem`, спец-пару `S3W_ETCD_BACKUP_*`, `Instance`, `AdvertiseUrl`, `EtcdNodes`; проверить полноту и парсинг PEM | `DISCOVER_ETCD` — полная валидная конфигурация; terminal `FAILED` (fail-fast до любых сетевых вызовов и подъёма грани) — отсутствие/битость PEM, неполная пара `S3WORKER_API__TLS__CLIENT_*` или полупара `S3W_ETCD_BACKUP_*` |
| `DISCOVER_ETCD` | `LOAD_CLIENT_ENV` прошёл | `GET /api/discovery/nodes` по стартовым URL `S3Worker:Api:EtcdNodes` (по умолчанию `https://etcd-seed:8080`); метод открытый, клиентский серт не требуется; формат ответа — `arch/etcdnode/07-api.md` §2–§3 (именем файла в тексте без ссылки); повтор каждые 5 с, таймаут одного запроса 30 с | `REQUEST_SERVER_CERT` — получен непустой список живых EtcdNode; повтор `DISCOVER_ETCD` — 503, таймаут, сетевой отказ или пустой список (без отката на `:dev` и без обхода грани) |
| `REQUEST_SERVER_CERT` | Список EtcdNode получен | `POST /api/s3worker/server-cert` с телом `{"instance":"<instance>"}` по mTLS клиентским сертом CN `s3worker` на один из адресов discovery; коды ответов, выпуск при отсутствии серта и ретраи — `arch/etcdnode/07-api.md` §2 и `arch/etcdnode/processes/k-worker-server-cert.md` §2 (именами файлов в тексте без ссылок); воркер не знает о лидерстве EtcdNode. Ответ — ровно четыре поля `cert_pem`, `key_pem`, `ca_pem`, `updated_unix`; валидировать PEM до использования, закрытый ключ не логировать | `BIND_MTLS` — валидный ответ; повтор `REQUEST_SERVER_CERT` (перебор адресов discovery, ретрай 5 с) — отказ/503/таймаут; terminal `FAILED` — код 400 (запрос отклонён) или невалидный материал серта в ответе (невалидный серт не поднимается) |
| `BIND_MTLS` | Серверный серт своего контейнера получен и валидирован | Поднять Kestrel на `:8080` с полученным `cert_pem`/`key_pem`, доверие входящих клиентских сертов по `ca_pem`; параметры грани, 401/403 и открытые пути `GET /healthz`, `GET /metrics` — `arch/s3worker/07-api.md` §2 (именем файла в тексте без ссылки); `Instance` и `AdvertiseUrl` используются координационными отметками [J](j-worker-leader-election.md) | `READY` — bind и валидация цепочки прошли; terminal `FAILED` — ошибка bind/загрузки серта (контейнер пересоздаётся выравниванием EtcdNode) |
| `READY` | mTLS-грань слушает `:8080` | Запустить циклы координации [J](j-worker-leader-election.md); `/healthz` отражает доступность канала 3 ([эксплуатация](../08-operability.md) §4) | terminal `READY` на всё время жизни контейнера; отказ канала 3 после `READY` не роняет грань и не переводит обратно в `DISCOVER_ETCD` — повтор запросов идёт внутри циклов по [J](j-worker-leader-election.md) |

## 3. Негативные и граничные условия

- **Битый или неполный PEM / полупара `S3W_ETCD_BACKUP_*`**: fail-fast в
  `LOAD_CLIENT_ENV` без попытки discovery и без подъёма `:8080`; лог содержит
  имена переменных, но не значения секретов и ключей.
- **Отказы discovery и `POST /api/s3worker/server-cert`**: 503 и сетевые
  таймауты транзиентны (EtcdNode выпускает серт сам при отсутствии); повтор с
  интервалом 5 с и перебором живых адресов из `GET /api/discovery/nodes`;
  коды запроса не пересказываются — источник `arch/etcdnode/07-api.md` §2 и
  `arch/etcdnode/processes/k-worker-server-cert.md` §2 (именами файлов в тексте
  без ссылок).
- **Отказ `POST /api/s3worker/server-cert` с кодом 400**: терминальное
  `FAILED` до подъёма `:8080` без повтора и без PEM в сообщении об ошибке;
  контейнер перезапускается выравниванием EtcdNode.
- **Повторный старт контейнера с тем же `instance`**: серверный серт читается
  из etcd по тому же ключу `/workers/api_tls/servers/<type>/<instance>`;
  воркер не перевыпускает его сам и не принимает невалидный серт.
- **Идемпотентность**: повтор любого шага до `READY` не меняет состояние etcd
  (выпуск серта идемпотентен на стороне EtcdNode по факту ключа).
