# S3-кластеры: платформа инстансов

Уровень 3. Что за платформа обслуживает пул, какие bucket'ы живут на
инстансе, как устроена mesh-репликация и адресация в единой сети.
Модель размещения — [04-placement.md](04-placement.md); секреты и PKI —
[06-secrets.md](06-secrets.md). Родитель — [README.md](README.md); соседи —
[02-keys.md](02-keys.md), [03-observation-statuses.md](03-observation-statuses.md),
[04-placement.md](04-placement.md), [06-secrets.md](06-secrets.md),
[07-client-pool.md](07-client-pool.md), [08-coordination.md](08-coordination.md).

## 1. Платформа

**owns3** — единственная платформа пула:

- образ `owns3:dev` — внешний: собирается репозиторием `../OwnS3`
  (скрипт `deploy/build-image.sh` там), в DataCluster не собирается и в
  registry не кладётся; его наличие — предусловие приёмки (документ
  `s3worker/01-placement.md` §2, текстом без ссылки);
- инстанс — ownS3 single-drive (`OWNS3_DATA_DIR=/data`), данные инстанса
  лежат в собственном volume;
- health — `/healthz`; занятость диска — админ-грань `GET /admin/storage`;
- удаления ownS3 — физические (versioning отсутствует): ретенция работает
  напрямую, чистки версий не требуется;
- docker-доступ воркера — через `docker.sock`, запуск и ограничения
  контейнера инстанса — по документу `s3worker/01-placement.md` (текстом
  без ссылки).

## 2. Bucket'ы и mesh-репликация

- **bucket per-install `S3Worker:Bucket`** — на каждом инстансе ownS3,
  единое имя на всех инстансах кластера и установки (клиент с одним
  комплектом кредов работает с любым инстансом); имя — из ключа
  `/settings/s3worker/bucket` (`etcd-<installationId>`, EtcdNode пишет при
  создании воркера, S3Worker читает через канал 3; файл
  `arch/etcdnode/11-workers.md` §5 текстом без ссылки); создание/поддержание —
  обязанность оркестратора: идемпотентный `CreateBucket` root-кредом из
  `secrets` (документ `s3worker/02-cluster-lifecycle.md` §5, текстом
  без ссылки). Бакет сохраняется при переносе, даже несмотря на то что
  подсистема бэкапов PostgreSQL в DataCluster не переносится.
- **etcd-backup кластер** (`etcd_backup=true`, [02-keys.md](02-keys.md) §1):
  на каждом инстансе ДОПОЛНИТЕЛЬНО фиксированный etcd-слепковый bucket —
  имя-константа `etcd-backups`, одинаковое на всех установках (создаёт
  S3Worker тем же идемпотентным `CreateBucket`; потребитель — агент EtcdNode
  `EtcdBackupTargetResolver`, файл `arch/etcdnode/02-snapshots.md` §1,
  текстом без ссылки; имя не конфигурируется).
- **mesh-репликация** — внутренняя механика ownS3: состав mesh инстансов
  кластера доводит S3Worker по декларации `links` ([02-keys.md](02-keys.md) §1,
  PKI — [06-secrets.md](06-secrets.md) §2, доводка — документ
  `s3worker/05-mesh-governance.md`, текстом без ссылки). Локальный volume
  инстанса — НЕ копия: переживание отказа — только у инстансов, связанных
  в `links`. Наблюдение связности и синхронности —
  [03-observation-statuses.md](03-observation-statuses.md).

## 3. Адресация в единой сети

- Контейнерный S3-порт инстанса — `9000`; хостовые публикации и внешний
  advertised-host не переносятся.
- Инстансы и воркеры адресуются DNS-именами внутри единой сети контура
  `/settings/docker/network` (документ `s3worker/01-placement.md` §4,
  текстом без ссылки); закрепление логического S3-порта `9000` и
  DNS-привязки инстанса ведётся в `/s3worker/portalloc/<C>`
  ([08-coordination.md](08-coordination.md) §1).
- Клиентская точка дискавери `endpoints` — список `<dns-имя>:9000`
  ([02-keys.md](02-keys.md) §1–§2); адреса для подключения клиентов пула —
  [07-client-pool.md](07-client-pool.md).
- `OWNS3_REPLICATION_ADVERTISED_ENDPOINT` = `http://<dns-имя>:9000` —
  DNS-имя инстанса в `/settings/docker/network` и тот же контейнерный
  S3-порт `9000` ([06-secrets.md](06-secrets.md) §2).
