# EtcdNode: воркеры — ветка «тип + количество» и интерфейс имплементеров

Уровень 3. Родитель — [README.md](README.md); соседи —
[00-etcd-contract.md](00-etcd-contract.md), [04-placement.md](04-placement.md),
[07-api.md](07-api.md), [12-worker-coordination.md](12-worker-coordination.md);
дочерние процессы и перечисления —
[processes/a-membership.md](processes/a-membership.md),
[processes/b-node-supervisor.md](processes/b-node-supervisor.md),
[processes/e-services.md](processes/e-services.md),
[processes/enums.md](processes/enums.md),
[processes/i-worker-reconcile.md](processes/i-worker-reconcile.md),
[processes/k-worker-server-cert.md](processes/k-worker-server-cert.md).

## 1. Ветка «тип + количество»

Желаемое число воркеров по типам хранится в одной ветке
`/workers/counts/<type>`; формат, писатель, читатели, инварианты записи и
отображение для `etcdnode` — [00-etcd-contract.md](00-etcd-contract.md) §1,
§2, §6.2. Зарегистрированные типы (ровно два) и их подробное описание —
единственная таблица [processes/enums.md](processes/enums.md) §9: `etcdnode`,
`s3worker`. Каждый тип выбирает свой имплементер общего интерфейса (§2).

Для управляемых воркеров (`etcdnode`, `s3worker`) механизм
`/settings/services/**` + [processes/e-services.md](processes/e-services.md)
НЕ применяется: декларации этих типов там не создаются и этим процессом не
сопровождаются ([00-etcd-contract.md](00-etcd-contract.md) §6,
[processes/e-services.md](processes/e-services.md) §1). Декларация
`/settings/services/adminpanel/**` сохраняется: `adminpanel` остаётся сервисом,
не переведённым на воркеров ([00-etcd-contract.md](00-etcd-contract.md) §6.1).
Переходы выравнивания — [processes/i-worker-reconcile.md](processes/i-worker-reconcile.md).

## 2. Общий интерфейс имплементеров

Каждый зарегистрированный тип воркера реализует пять обязательных элементов
контракта; решение принимается по свежему docker-факту и координационным
отметкам, без локального кэша ([processes/i-worker-reconcile.md](processes/i-worker-reconcile.md) §1).

| Элемент | Вход | Выход |
|---|---|---|
| `Type` | Зарегистрированный тип из [processes/enums.md](processes/enums.md) §9 | Идентификатор `<type>` ключа `/workers/counts/<type>` и CN клиентского серта воркера |
| `CompareDesiredWithFactAsync` | Желаемое число из `/workers/counts/<type>` (или `/etcd/config` для `etcdnode`), docker-факт атрибутированных контейнеров, отметки из `/workers/coordination/<type>/heartbeats/` | `desired`, `actual`, состояние `IN_SYNC\|START_ONE\|STOP_ONE` по [processes/enums.md](processes/enums.md) §11 |
| `StartOneAsync` | Спецификация одного docker-контейнера типа: образ, имя, hostname/network-alias, сеть `/settings/docker/network`, env, монтирования, метки атрибуции, политика перезапуска | Созданный и запущенный один контейнер типа либо ошибка docker/etcd (`FAILED`) |
| `StopOneAsync` | Один атрибутированный контейнер типа | Порядок `stop` → `remove` → удаление только атрибутированных томов этого экземпляра и его отметки из `/workers/coordination/<type>/heartbeats/<instance>`; либо ошибка (`FAILED`) |
| `GetAddressAndStatusAsync` | Отметки `/workers/coordination/<type>/heartbeats/**`, пороги живости из [00-etcd-contract.md](00-etcd-contract.md) §5 | `items` для `GET /api/admin-panel/workers/{type}` ([07-api.md](07-api.md) §2): `instance`, `address`, `status` по [processes/enums.md](processes/enums.md) §10, `leader` по [12-worker-coordination.md](12-worker-coordination.md) §3, `last_seen_unix` |

## 3. Атрибуция и чистка

Обязательные метки создаваемых атрибутированных контейнеров и томов:

| Метка | Значение |
|---|---|
| `datacluster.managed` | `true` |
| `datacluster.worker.type` | `<type>` |
| `datacluster.worker.instance` | `<id>` (идентификатор экземпляра из отметки) |

Правило own-only: чужие и неатрибутированные контейнеры, сети и тома не
затрагиваются; `StopOneAsync` удаляет только объекты с полным набором меток
этого экземпляра и типа. При `count = 0` выравнивание удаляет только
атрибутированные объекты данного типа ([processes/i-worker-reconcile.md](processes/i-worker-reconcile.md) §2).
Разовая потеря отметки в `/workers/coordination/**` не влечёт удаление
контейнера: фактическое число определяется по docker-факту атрибутированных
контейнеров, а не по числу отметок. Docker-факт числа воркеров считается
только в сети своего контура (`/settings/docker/network`) и, для типа
`etcdnode`, для контейнеров с `<i>` своего installation ID в имени
контейнера или метке `datacluster.worker.instance`
([04-placement.md](04-placement.md) §2.1,
[processes/a-membership.md](processes/a-membership.md) A6): контейнеры
других сетей и чужих `<i>` в фактическое число не входят.

## 4. Имплементер `etcdnode`

- Желаемое число берётся из `/etcd/config` (отображение
  `/workers/counts/etcdnode` → `/etcd/config` —
  [00-etcd-contract.md](00-etcd-contract.md) §6.2).
- Имя контейнера `<name>` и правила генерации `<n>` —
  [04-placement.md](04-placement.md) §2.1; образ — `datacluster/etcdnode` с
  тегом `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии env,
  [processes/m-branch-image-tag.md](processes/m-branch-image-tag.md) §1);
  Docker-политика перезапуска не ставится.
- Удаление/добавление — полная замена managed-члена через
  [processes/a-membership.md](processes/a-membership.md) и
  [processes/b-node-supervisor.md](processes/b-node-supervisor.md), не более
  одной структурной операции за тик ([processes/i-worker-reconcile.md](processes/i-worker-reconcile.md) §3).
- Отметки для общего координационного пространства
  `/workers/coordination/etcdnode/heartbeats/<instance>` формирует лидер
  EtcdNode из lease-ключей `/etcd/instances/<id>` и `/etcd/api/<id>` без нового
  HTTP-оператора ([processes/j-worker-coordination.md](processes/j-worker-coordination.md) §1).

## 5. Имплементер `s3worker`

- Имя контейнера `s3worker-<n>`, где `<n>` — 16 строчных hex, случайный на
  каждое создание; `<n>` генерируется заново при каждом создании и не
  совпадает с именами существующих docker-контейнеров; при совпадении
  генерация повторяется. Образ `datacluster/s3worker` с тегом `DC_IMAGE_TAG`
   из env managed-узла EtcdNode, инжектированного seed/лидером (дефолт `:dev`
   при отсутствии env,
   `arch/etcdnode/processes/m-branch-image-tag.md` §1, именем файла в тексте
   без ссылки); сеть
  `/settings/docker/network`; API `:8080` внутри сети без host-публикации.
- hostname и network-alias контейнера — `s3worker-<n>` (DNS-имя в сети
  `/settings/docker/network`, SAN серверного серта по
  [00-etcd-contract.md](00-etcd-contract.md) §1).
- Тома (если создаются) — только с тремя метками атрибуции из §3 настоящего
  документа.
- Монтирование `/var/run/docker.sock:/var/run/docker.sock`.
- Env клиентского серта: `S3WORKER_API__TLS__CLIENT_CERT`,
  `S3WORKER_API__TLS__CLIENT_KEY`, `S3WORKER_API__TLS__CLIENT_CA_PEM`
  (из `/workers/api_tls/clients/s3worker` и `client_ca_pem` ключа
  `/workers/api_tls/etcdnode`; [00-etcd-contract.md](00-etcd-contract.md) §1).
- Env спец-пары: `S3W_ETCD_BACKUP_ACCESSKEY` / `S3W_ETCD_BACKUP_SECRETKEY`
  (из `/settings/s3worker/etcd-backup/**`; полупара — fail-fast старта,
  [00-etcd-contract.md](00-etcd-contract.md) §1).
- Env доверия и текущих адресов EtcdNode: `S3WORKER_API__TLS__CLIENT_CA_PEM`
  (публичный `client_ca_pem` ключа `/workers/api_tls/etcdnode` — доверие к
  серверным сертам живых узлов EtcdNode) и `S3WORKER_API__ETCD_NODES` —
  `;`-разделённый список ВСЕХ текущих URL `https://<имя узла>:8080` из
  lease-ключей `/etcd/api/<id>` (источник `GET /api/discovery/nodes`,
  [00-etcd-contract.md](00-etcd-contract.md) §1, [07-api.md](07-api.md) §3).
  Адреса определяются по свежему факту при каждом создании контейнера и
  сверке дрифта спецификации; завязки на `etcd-seed`, удаляемый шагом
  seed-remove, нет ([processes/d-seed-lifecycle.md](processes/d-seed-lifecycle.md) §1).
- Env идентичности контейнера: `S3WORKER_API__INSTANCE` = `s3worker-<n>`,
  `S3WORKER_API__ADVERTISE_URL` = `https://s3worker-<n>:8080`. Итого 8 env
  (канон старта воркера — `arch/s3worker/processes/i-worker-startup.md` §1,
  именем файла в тексте без ссылки).
- Имя per-install бакета: до создания контейнера лидер EtcdNode записывает
  `/settings/s3worker/bucket` транзакцией «ключа нет» со значением
  `etcd-<installationId>` (4 строчных hex из
  `/settings/etcdnode/installationId`,
  [00-etcd-contract.md](00-etcd-contract.md) §5); ранее прописанный ключ не
  перезаписывается. S3Worker читает этот ключ через канал 3
  (`POST /api/s3worker/settings/read`, [07-api.md](07-api.md) §2), идемпотентно
  создаёт одноимённый бакет `S3Worker:Bucket` для приёма бэкапов от EtcdNode
  и дополнительно фиксированный `etcd-backups` у etcd-backup кластера
  (`arch/s3worker/02-cluster-lifecycle.md` §5, текстом без ссылки).
- Серверный серт в env НЕ инжектируется — доставка исключительно по
  `POST /api/s3worker/server-cert` с указанием своего `instance`
  ([processes/k-worker-server-cert.md](processes/k-worker-server-cert.md) §1–§3).
- Политика перезапуска контейнера — `"no"` (автоматический рестарт отключён;
  дрифт и подъём обеспечивает процесс I
  ([processes/i-worker-reconcile.md](processes/i-worker-reconcile.md))).
