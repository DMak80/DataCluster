# S3Worker: безопасность и ротации

Уровень 3. Функция «безопасность»: креды клиентской S3-грани, репликационный
PKI, доставка секретов в инстансы, ротация кредов и границы доверия. Родитель —
[README.md](README.md); соседи — [01-placement.md](01-placement.md),
[02-cluster-lifecycle.md](02-cluster-lifecycle.md), [03-node-scaling.md](03-node-scaling.md),
[05-mesh-governance.md](05-mesh-governance.md), [07-api.md](07-api.md),
[08-operability.md](08-operability.md),
[../s3-clusters/01-transport.md](../s3-clusters/01-transport.md),
[../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md); дочерний уровень 4 —
[processes/h-credentials-rotator.md](processes/h-credentials-rotator.md).

Единственный источник контракта форматов ключей `secrets`, `pki/*` и
`nodes/<I>/pki` — [../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md).
Все записи, чтения и удаления этих ключей воркер выполняет через
`POST /api/s3worker/settings`, `POST /api/s3worker/settings/read` и
`POST /api/s3worker/settings/delete` EtcdNode
([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1); прямого
etcd-клиента и etcd-кредов у воркера нет.

## 1. Креды клиентской S3-грани

Per-cluster ключ `/s3/clusters/<C>/secrets` — root-пара админ-грани плюс
статические access keys `backups` (read-write) и `panel` (read-only); состав и
формат — [../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md) §1.
Генерацию при provisioning и чтение для процессов инкапсулирует
`ClusterSecretsStore`:

- **Ensure** — выпуск / идемпотентное чтение (provisioning, put-if-absent,
  проигрыш гонки → re-read, первый записавший — истина);
- **TryRead** — надзор C, доводка G, зонд F, добавление/вывод инстанса,
  ротатор H: отсутствие, битость или неполнота ключа — journal-отказ с
  диагностикой БЕЗ значений (ретраи тиком), **не тихая перегенерация** (живые
  инстансы с прежним env разошлись бы с ключом);
- **Rotate** — генерация новых значений и замена ключа целиком по
  `mod_revision` (проигрыш — отложенный тик).

Для etcd-backup кластера (`config.etcd_backup=true`) ключ `backups` НЕ
генерируется, а подставляется из спец-пары env воркера
`S3W_ETCD_BACKUP_ACCESSKEY` / `S3W_ETCD_BACKUP_SECRETKEY`, которую EtcdNode
доставляет из `/settings/s3worker/etcd-backup/**` ([01-placement.md](01-placement.md)
§6). **Полупара — fail-fast старта S3Worker**; **создание etcd-backup кластера
без полной пары — 422** (основная валидация в API воркера,
[07-api.md](07-api.md) §3; проверка полноты в provisioning — защита вглубину,
[02-cluster-lifecycle.md](02-cluster-lifecycle.md) §2). Root-пара и ключ `panel`
генерируются как у всех кластеров; пару генерирует seed на bootstrap, оператор
ею не управляет.

Значения секретов никогда не попадают в журнал, API и UI панели.

## 2. Репликационный PKI

CA кластера (`pki/ca`), сертификат оркестратора (`pki/orchestrator`) и
сертификаты инстансов (`nodes/<I>/pki`) выпускает воркер (криптомеханика —
ECDSA P-256, peer-PKI ownS3) и хранит в etcd; материал переживает
provisioning и пересоздание/переезд контейнера. Выпуск — ленивый, по мере
надобности (первый инстанс, deny-доведение), put-if-absent. Сертификаты
**бессрочные**: отзыв компрометации — `denylist`
([05-mesh-governance.md](05-mesh-governance.md) §2), плановая ротация ключей и
CA — вне штатных операций. Приватные ключи читает только воркер; панель
управление ключами не показывает. PKI репликации и mTLS API воркера —
независимые контуры ([../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md) §2–§3).

## 3. Доставка в инстансы

Env контейнера инстанса собирает единая точка `InstanceEnvComposer` из
`secrets`-ключа и PKI при создании (значения, не пути):

- `OWNS3_ROOT_USER` / `OWNS3_ROOT_PASSWORD`;
- `OWNS3_ACCESS_KEYS__<i>__{ACCESSKEY,SECRETKEY,POLICY}` (по числу ключей);
- `OWNS3_REPLICATION_CERT`, `OWNS3_REPLICATION_PRIVATE_KEY`,
  `OWNS3_REPLICATION_TRUST_CA`,
  `OWNS3_REPLICATION_ADVERTISED_ENDPOINT` = `http://<dns-имя>:9000` — DNS-имя
  инстанса в `/settings/docker/network` и контейнерный S3-порт `9000`
  ([01-placement.md](01-placement.md) §4);
- `OWNS3_DATA_DIR=/data`,
  `OWNS3_REPLICATION_RECONCILE_INTERVAL_SECONDS` (из
  `S3Worker:OwnS3:ReplicationReconcileIntervalSec`; не задана/0 — переменная не
  ставится: прод-дефолт ownS3 3 ч).

Состав mesh в env НЕ передаётся — его доводит G
([05-mesh-governance.md](05-mesh-governance.md)). Env — транспорт доставки
значений, не хранилище (источник правды — etcd); ротация кредов пересобирает
env целиком.

## 4. Ротация клиентских кредов (H)

Заявка `/s3worker/rotations/<C>` ([07-api.md](07-api.md) §1): генерация новых
root+ключей и замена `secrets` целиком через `POST /api/s3worker/settings`
(для etcd-backup кластера спец-пара `S3W_ETCD_BACKUP_*` пере-подставляется из
env) — **однократно на заявку** (journal-маркер: повторный перевыпуск каждым
тиком обнулял бы rolling) → rolling-пересоздание инстансов по одному за тик с
новым env (volume не трогается, PKI и `root_user` переиспользуются) → удаление
заявки через `POST /api/s3worker/settings/delete`. Env-сверка контейнера — по
**ПОЛНЫМ** значениям (root-пара + каждый
`OWNS3_ACCESS_KEYS__<i>__{ACCESSKEY,SECRETKEY,POLICY}` + отсутствие лишних
индексов): состав при перевыпуске неизменен, значения новые — сверки по одному
составу недостаточно.

Ротация — эксклюзивная ветка тика (надзор, добавление/вывод инстанса в том
тике не идут; [08-operability.md](08-operability.md) §1). Отказ между шагами
безопасен: ключ заменён атомарно, инстансы доводятся следующими тиками по
journal-фазе; инстанс, ещё не пересозданный, работает со старыми значениями
(расхождение закрывает rolling). Полный автомат —
[processes/h-credentials-rotator.md](processes/h-credentials-rotator.md).

## 5. Границы доверия

Раздел фиксирует только отличия адаптации от канона EtcdNode. Для неизменной
части единственные места фактов — `arch/etcdnode/00-etcd-contract.md` §1–§2,
`arch/etcdnode/07-api.md` §2, `arch/etcdnode/09-api-sections.md` §2/§5,
`arch/etcdnode/11-workers.md` §5,
`arch/etcdnode/processes/k-worker-server-cert.md` §1–§3 (именами файлов в
тексте без ссылок), включая по-контейнерные серты и их выдачу воркеру. Основная
авторизация по CN, коды ответов, redaction и параметры выпуска сертов здесь не
пересказываются.

- **etcd** — хранилище per-cluster секретов и PKI: зона доверия контроль-плейна;
  единственный прямой клиент etcd — EtcdNode, доступ воркера — только через
  `/api/s3worker/*` по mTLS с клиентским сертом CN `s3worker`.
- **Клиентский серт S3Worker** для канала к EtcdNode инжектируется в env
  контейнера воркера при запуске: `S3WORKER_API__TLS__CLIENT_CERT`,
  `S3WORKER_API__TLS__CLIENT_KEY`, `S3WORKER_API__TLS__CLIENT_CA_PEM`
  ([01-placement.md](01-placement.md) §6). Канал 3 открывается по этому серту.
- **Серверный серт API воркера** выпускается EtcdNode **для каждого контейнера
  воркера отдельно** (сетевое имя именно этого контейнера), а не один на тип:
  панель инициирует и проверяет генерацию через
  `POST`/`GET /api/admin-panel/workers/{type}/server-cert`, ответ содержит
  `"items"` с фактами генерации и временем по контейнерам (закрытый ключ не
  отдаётся); воркер забирает свой серт по `POST /api/s3worker/server-cert` с
  телом `{"instance":"<id>"}` по уже установленному mTLS-каналу (коды и
  ретраи — `arch/etcdnode/07-api.md` §2,
  `arch/etcdnode/processes/k-worker-server-cert.md` §2, именами файлов в
  тексте без ссылки). Параметры выпуска и SAN-покрытие закреплены в
  `arch/etcdnode/00-etcd-contract.md` §1–§2 и здесь не пересказываются.
  Механизмы серверного серта из env и бутстрап-фолбека в DataCluster не
  переносятся ([01-placement.md](01-placement.md) §6).
- **Главный CA** (`client_ca_pem` + `client_ca_key_pem` ключа
  `/workers/api_tls/etcdnode`) хранится **только в etcd и используется только
  EtcdNode, никому не отдаётся**. От него выпускаются клиентские серты
  (`adminpanel`, `etcdnode`, `s3worker`) и серверные серты воркеров; серт
  панели из общего CA перевыпуска не требует ([07-api.md](07-api.md) §2).
- **Репликационный транспорт** инстансов — mTLS на peer-PKI (§2); клиентская
  S3-грань — SigV4 по статическим ключам (§1). Закрытые ключи доступны только
  воркеру и EtcdNode; штатные серты наружу не экспортируются.
