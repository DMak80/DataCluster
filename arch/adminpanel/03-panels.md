# AdminPanel: страницы, REST API и алерты

Уровень 3. REST API, DTO, UI-панели и каталог алертов. Родитель —
[README.md](README.md); архитектура — [01-architecture.md](01-architecture.md);
контракт данных — [02-etcd-contract.md](02-etcd-contract.md); мутации агента —
[../etcdnode/07-api.md](../etcdnode/07-api.md).

## 1. Список эндпоинтов

| Метод+путь | Назначение | Коды |
|---|---|---|
| `POST /api/auth/login` | вход: тело `{password}`; cookie-сессия | 204 + cookie / 401 |
| `POST /api/auth/logout` | погасить сессию | 204 |
| `GET /api/auth/me` | факт сессии | 200 / 401 |
| `GET /api/healthz` | живость панели; открыт без cookie | 200 |
| `GET /api/overview` | сводка etcd, узлов и алертов | 200 |
| `GET /api/etcd` | состояние etcd-контура | 200 |
| `GET /api/workers` | агенты `etcdnode`, health, серты, проверка сертов | 200 |
| `GET /api/alerts` | алерты; фильтры severity/kind | 200 |
| `PUT /api/etcd/config` | прокси декларации N (агент — `PUT /api/admin-panel/config`, [../etcdnode/07-api.md](../etcdnode/07-api.md) §2) | 200 / 400 / 409 / 503 |
| `GET /api/workers/etcdnode/effective-config` | read-only прокси: агент — `GET /api/admin-panel/config` | 200 / 503 |
| `PUT /api/workers/{type}/count` | задать число воркеров типа; прокси канала 1 — `PUT /api/admin-panel/workers/{type}/count` ([../etcdnode/07-api.md](../etcdnode/07-api.md) §2) | 200 / 400 / 404 / 409 / 503 |
| `GET /api/workers/{type}` | адреса и статус воркеров типа; прокси канала 1 — `GET /api/admin-panel/workers/{type}` ([../etcdnode/07-api.md](../etcdnode/07-api.md) §2) | 200 / 404 / 503 |
| `POST /api/workers/{type}/server-cert` | генерация серверных сертов воркеров по контейнерам; прокси канала 1 — `POST /api/admin-panel/workers/{type}/server-cert`; для `type=etcdnode` → 404 (процесс K для `etcdnode` не применяется, [../etcdnode/07-api.md](../etcdnode/07-api.md) §2) | 404 (`etcdnode`); 200 / 404 / 503 (`s3worker`) |
| `GET /api/workers/{type}/server-cert` | проверка серверных сертов воркеров по контейнерам; прокси канала 1 — `GET /api/admin-panel/workers/{type}/server-cert`; для `type=etcdnode` → 404 (процесс K для `etcdnode` не применяется, [../etcdnode/07-api.md](../etcdnode/07-api.md) §2) | 404 (`etcdnode`); 200 / 404 / 503 (`s3worker`) |
| `GET /api/workers/{type}/active-addresses` | только `ACTIVE` для канала 2; прокси канала 1 — `GET /api/admin-panel/workers/{type}` ([../etcdnode/07-api.md](../etcdnode/07-api.md) §2) | 200 / 404 / 503 |
| `GET /api/s3/clusters` | список S3-кластеров из `EtcdSnapshot.S3Clusters` | 200 / 503 |
| `GET /api/s3/clusters/{cluster}` | детали S3-кластера из `EtcdSnapshot.S3Clusters` | 200 / 404 / 503 |
| `POST /api/s3/clusters` | заявка создания кластера; прокси канала 2 — `POST /api/s3/clusters`, добавляет `platform:"owns3"` | 201 / 400 / 409 / 422 / 503 |
| `DELETE /api/s3/clusters/{cluster}` | заявка удаления (`TO_REMOVE`); прокси канала 2 — `DELETE /api/s3/clusters/{c}` | 202 / 204 / 404 / 503 |
| `POST /api/s3/clusters/{cluster}/nodes` | добавление инстанса; прокси канала 2 — `POST /api/s3/clusters/{c}/nodes` | 201 / 400 / 404 / 409 / 503 |
| `DELETE /api/s3/clusters/{cluster}/nodes/{node}` | демонтаж инстанса; прокси канала 2 — `DELETE /api/s3/clusters/{c}/nodes/{n}` | 202 / 204 / 404 / 409 / 503 |
| `PUT /api/s3/clusters/{cluster}/nodes/{node}/resources` | мутация ресурсов инстанса; прокси канала 2 — `PUT /api/s3/clusters/{c}/nodes/{n}/resources` | 200 / 400 / 404 / 503 |
| `PUT /api/s3/clusters/{cluster}/links` | замена графа репликации целиком; прокси канала 2 — `PUT /api/s3/clusters/{c}/links` | 202 / 400 / 404 / 503 |
| `POST /api/s3/clusters/{cluster}/nodes/{node}/deny` | отзыв ключа инстанса; прокси канала 2 — `POST /api/s3/clusters/{c}/nodes/{n}/deny` | 202 / 204 / 404 / 409 / 503 |
| `POST /api/s3/clusters/{cluster}/nodes/{node}/allow` | снятие отзыва; прокси канала 2 — `POST /api/s3/clusters/{c}/nodes/{n}/allow` | 202 / 204 / 404 / 409 / 503 |
| `POST /api/s3/clusters/{cluster}/rotations` | заявка ротации кредов кластера; прокси канала 2 — `POST /api/s3/clusters/{c}/rotations` | 200 / 201 / 404 / 503 |
| `POST /api/s3/clusters/{cluster}/sync-probe` | внеплановый зонд синхронности/связности; прокси канала 2 — `POST /api/s3/clusters/{c}/sync-probe` | 202 / 404 / 409 / 503 |

Все эндпоинты, кроме `login` и `healthz`, требуют cookie-сессию и без неё
возвращают 401. Проверка сертов клиентов/целевых сертов — поле `certs` ответа
`GET /api/workers`: отдельного эндпоинта проверки сертов клиентов/целевых
сертов по `keys` нет; проверка серверных сертов воркеров —
`GET /api/workers/{type}/server-cert`.

Все 12 эндпоинтов `/api/s3/*` требуют cookie-сессию (401 без неё): `GET`
читают `EtcdSnapshot.S3Clusters` (503 без снапшота); мутации идут по каналам
1+2 и отдают 503 при недоступности канала 1 или отсутствии `ACTIVE`-адресов
канала 2. Коды 201/202/204/400/404/409/422/503 пробрасываются от S3Worker
без подмены; пути и валидация воркера — `arch/s3worker/07-api.md` §1, §3
(именем файла в тексте без ссылки; тела здесь не дублируются). Процесс канала
2 — [processes/o-s3-worker-channel2.md](processes/o-s3-worker-channel2.md).

## 2. DTO

| DTO | Ключевые поля |
|---|---|
| `EtcdDomainInfo` | N, managed nodes (`state`, `placedOn`) |
| `EtcdStatus` | endpoints, members, leader, alarms, lastRefresh |
| `EtcdSnapshotExportInfo` | state, lastUploadedUnix, lastObject, lastSha256, sizeBytes, intervalMin, error |
| `WorkerApiCert` | subject, issuer, SAN, notBefore, notAfter, thumbprint, updatedUnix, updatedBy, validity; PEM не отдаётся |
| `WorkerEndpoint` | url, instance, sinceUnix, certThumbprint |
| `WorkerInstanceDto` | instance, url, sinceUnix, health, certThumbprint, `targetCertThumbprint`, `applyStatus` (`applied` \| `cert-error` \| `unknown`; таблица всех значений — §3) |
| `WorkerHealth` | instanceId, healthy, error, checkedUnix |
| `Alert` | kind, severity, target, message, details, sinceUnix, remedy |
| `WorkerCountResponse` | `type`, `count` |
| `WorkerAddressStatusItem` | `instance`, `address`, `status`, `leader`, `last_seen_unix` |
| `WorkerServerCertItem` | `instance`, `generated`, `updated_unix` (отсутствует при `generated=false` в GET) |
| `WorkerServerCertBatch` | `type`, `generated`, `items` (по контейнерам) |
| `ActiveWorkerAddressItem` | `instance`, `address` |
| `S3ClusterSummaryDto` | `name`, `state`, `nodesTotal`, `nodesRunning`, `endpoints`, `connectivityState`, `syncState`, `etcdBackup` |
| `S3ClusterDto` | `name`, `state`, `platform`, `nodesDeclared`, `etcdBackup`, `rootUser?`, `accessKeys[S3AccessKeyMetaDto]?`, `createdUnix`, `endpoints`, `nodes[S3NodeDto]`, `links[S3ReplicationLinkDto]`, `denylist[string]`, `connectivity[S3ConnectivityDto]?`, `sync[S3SyncDto]?` |
| `S3NodeDto` | `name`, `state`, `placedOn`, `placement[S3PlacementDto]?`, `resources[S3ResourcesDto]?`, `usage[S3UsageDto]?`, `denied` |
| `S3PlacementDto` | `dockerHost?`, `swarmNode?`, `swarmLabels?` |
| `S3ResourcesDto` | `cpu?`, `memGi?`, `diskGi?` |
| `S3UsageDto` | `usedBytes`, `totalBytes`, `updatedUnix` |
| `S3AccessKeyMetaDto` | `name`, `policy` |
| `S3ReplicationLinkDto` | `a`, `b` |
| `S3ConnectivityDto` | `state`, `checkedUnix`, `links<map<string,map<string,string>>>`, `probeError?` |
| `S3SyncPairDto` | `from`, `to`, `missing`, `extra`, `lagBytes?`, `lagObjects?` |
| `S3SyncDto` | `state`, `checkedUnix`, `pairs[S3SyncPairDto]`, `lastError?` |
| `OverviewS3Dto` | `clustersTotal`, `nodesRunning`, `nodesTotal`, `alertsCritical`, `alertsWarning`; счётчики `alertsCritical`/`alertsWarning` считаются по алертам снапшота с `Kind.StartsWith("s3-", StringComparison.Ordinal) \|\| Target == "s3worker"`, включая `worker-api-unreachable:s3worker` |
| `CreateS3ClusterPanelRequest` | `name`, `etcdBackup?`, `instances[{name, placement, resources?}]` |
| `AddS3NodePanelRequest` | `name`, `placement`, `resources` |
| `UpdateS3ResourcesPanelRequest` | `cpu?`, `memGi?`, `diskGi?` |
| `PutS3LinksPanelRequest` | `links[{a,b}]` |

Тип `WorkJournalInfo` не входит: ключ `/etcd/work` вне панельного контракта
([02-etcd-contract.md](02-etcd-contract.md) §4).

Все ответные поля панели — camelCase, по стилю `OverviewDto` /
`WorkerManagementDtos`; `snake_case` используется только в request-полях
воркера `docker_host`/`swarm_node`/`swarm_labels` и в канонических ключах
etcd. Значения секретов (`root_password`, `access_key`, `secret_key`,
`key_pem`, `client_ca_key_pem`, `client_ca_pem`, `pki/**`,
`nodes/<I>/pki`) ни в одном DTO не присутствуют: из `secrets` извлекаются
только `rootUser` и `accessKeys[].{name,policy}`.

## 3. Панели

| Панель | Что показывает и делает |
|---|---|
| Login | форма только с полем пароля; 401 — сообщение об ошибке |
| Обзор | здоровье etcd (reachable/endpoints), N, лидер, состояние DR-выгрузки, алерты, здоровье агентов `etcdnode` |
| etcd | endpoints, member list и лидер, managed-узлы, снапшоты, alarms; форма «Поддерживать N узлов» |
| Воркеры | карточки только `etcdnode`: instances/URL/uptime/health; метаданные целевого серта; эффективный конфиг read-only; список проверки сертов |
| S3Clusters (`/s3`) | список кластеров из `EtcdSnapshot.S3Clusters` (`S3ClusterSummaryDto`) со сводкой по составу, статусам связности и синхронности и признаком `etcdBackup`; форма создания кластера (`POST /api/s3/clusters`, ручной заказ etcd-backup через `etcdBackup` → 422 без спец-пары); confirm на удаление кластера; переход на детали; `canMutate` = Active |
| S3ClusterDetails (`/s3/:cluster`) | детали кластера (`S3ClusterDto`): `rootUser`, `accessKeys[].{name,policy}` без значений секретов, состав нод (placement, resources, usage, denied), `links`, `denylist`, `connectivity`, `sync`; мутации добавления/демонтажа ноды, ресурсов, `links`, deny/allow, ротации и внепланового зонда; confirm на удаление кластера/ноды/deny; `canMutate` = Active |
| Алерты | таблица всех алертов снапшота (etcd-контур, S3-домен и канал 2) с фильтрами severity/kind |

Карточка «Воркеры»:
- инстансы — URL, uptime (`since_unix`), health-бейдж;
- целевой серт — метаданные через `keys` с redaction
  ([../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5);
- эффективный конфиг — on-demand `GET /api/workers/etcdnode/effective-config`,
  read-only, форм ввода нет;
- останов/подъём узла — операции EtcdNode; в панели нет кнопок
  останова/подъёма узла;
- блок «Серты»: серверный `/workers/api_tls/etcdnode` плюс все сервисы
  `api-client=true` из `/settings/services/**`; статус зелёный/красный;
  кнопок «Загрузить», «Убрать сертификат» нет; закрытый ключ и главный CA
  не отдаются; выпуск серверных сертов по контейнерам через канал 1 —
  только для `s3worker`, см. «Секция «Управление воркерами»» ниже.

Статус применения серта инстанса (`applyStatus`) — единственная таблица всех
значений:

| `applyStatus` | Отображение | Условие |
|---|---|---|
| `applied` | «применён» (зелёный) | отпечаток инстанса есть и совпадает с отпечатком целевого серта |
| `cert-error` | «ошибка серта» (красный) | отпечаток инстанса есть, но целевой серт отсутствует либо отпечатки не совпадают |
| `unknown` | «—» (серый) | отпечаток инстанса отсутствует (нет данных discovery) |

Целевой серт инстанса: `/workers/api_tls/servers/etcdnode/<instance>` при
`<instance>` в `EtcdDomainInfo.UsedNames`, иначе `/workers/api_tls/etcdnode`
(реестр managed-имён — [02-etcd-contract.md](02-etcd-contract.md) §2, §4).

Статус ожидания рестарта, кнопка ручной замены и маршрут рестарта отсутствуют:
ротация автоматическая ([../etcdnode/08-operability.md](../etcdnode/08-operability.md) §1).
При наличии хотя бы одного `cert-error` показывается цветное предупреждение
со списком затронутых инстансов и пояснением, что выполняется/ожидается
автоматическая замена узла; предупреждение видно на всё время расхождения.
Предупреждение `mutationGate` не меняется.

### Секция «Управление воркерами» (страница «Воркеры»)

- Для каждого типа (`etcdnode`, `s3worker`): поле количества и кнопка
  «Задать количество» (`PUT /api/workers/{type}/count`), таблица
  `instance`/`address`/`status`/`leader`/`last_seen_unix`
  (`GET /api/workers/{type}`), выбор адреса для канала 2
  (`GET /api/workers/{type}/active-addresses`).
- Для `etcdnode` кнопки «Проверить серты»/«Сгенерировать серты» и таблица
  по-контейнерных фактов не отображаются: `GET`/`POST .../etcdnode/server-cert`
  → 404.
- Для `s3worker` раздел проверки/генерации сертов и таблица по-контейнерных
  фактов `instance`/`generated`/`updated_unix` сохраняются без изменений;
  кнопки «Проверить серты» (`GET /api/workers/s3worker/server-cert`) и
  «Сгенерировать серты» (`POST /api/workers/s3worker/server-cert`) —
  [processes/n-worker-server-cert-ui.md](processes/n-worker-server-cert-ui.md).
- Закрытый ключ и главный CA не отдаются: ни в API, ни в UI, ни в логи панели.
- Выбор адреса живого воркера с failover —
  [processes/m-worker-address-failover.md](processes/m-worker-address-failover.md).
- Генерация и проверка серверных сертов, отображение по-контейнерных фактов —
  [processes/n-worker-server-cert-ui.md](processes/n-worker-server-cert-ui.md).

## 4. Алерты

| kind | severity | Условие |
|---|---|---|
| `etcd-unreachable` | critical | EtcdNode API недоступен ≥ 2 тиков refresher |
| `etcd-no-quorum` | critical | raft-признаки отсутствия лидера или ошибки статуса |
| `etcd-endpoint-down` | warning | endpoint из cluster/maintenance (EtcdStatus.Endpoints) недоступен |
| `etcd-alarm` | critical | есть alarms etcd |
| `snapshot-stale` | warning | снапшот старше 3×интервала refresher |
| `etcd-snapshot-export-failed` | critical | статус DR-выгрузки `FAILED`; текст — `error` |
| `etcd-snapshot-export-stale` | warning | `last_uploaded_unix` отсутствует или старше одного `interval_min` |
| `worker-api-unreachable` | critical | список discovery пуст: все входные точки не отвечают; target `etcdnode` |
| `worker-unhealthy` | warning | живой endpoint, но `/healthz` агента не отвечает 200; target `etcdnode` |
| `worker-api-unreachable` | critical | нет `ACTIVE`-адресов `s3worker` при успешном ответе канала 1 (`S3WorkerAddressesKnown && S3WorkerActiveAddresses.Count == 0`), мутации канала 2 отдают 503; target `s3worker`, `id = worker-api-unreachable:s3worker` ([processes/q-s3-alerts.md](processes/q-s3-alerts.md) §2) |

Каждый алерт несёт `remedy`: автоматика/оператор через API/оператор в
runbook; тексты — в `message`/`details`. Таблица §4 охватывает только
etcd-контур и строку алерта канала 2; каталог S3-домена (13 алертов `s3-*`) и
условие алерта канала 2 — [processes/q-s3-alerts.md](processes/q-s3-alerts.md).

Тревога расхождения серта managed-узла `etcdnode` (`R8`,
`etcdnode-cert-mismatch`) определена в
[../etcdnode/08-operability.md](../etcdnode/08-operability.md) §3, §6;
в интерфейсе панели она отражается предупреждением страницы «Воркеров» (§3).
Каталог алертов S3-домена и алерта канала 2 (`s3-*`,
`worker-api-unreachable:s3worker`) — [processes/q-s3-alerts.md](processes/q-s3-alerts.md),
изменений бюджетов нет.

## 5. UI

- Polling — переключатель 2/5/15/выкл, по умолчанию 5 c; TanStack Query.
- Auth-guard при монтировании layout: `GET /api/auth/me`; любой 401 от API
  (кроме запроса формы логина) → редирект `/login`.
- При stale-снапшоте — бейдж возраста данных; проверка сертов при отсутствии
  клиентского серта красная, мутации недоступны.
- Выпуск серверных сертов воркеров — по контейнерам, из панели; закрытый
  ключ и главный CA не отдаются.
- После успешной мутации `/api/s3/*` (2xx) инвалидируются queries `/api/s3/*`,
  `/api/overview` и `/api/alerts`; проекция обновляется следующим тиком
  refresher. Ошибки 400/404/409/422/503 пробрасываются без подмены,
  cookie-сессия сохраняется.
- Проекция S3-домена и `unknownKeys`/`parseError` —
  [processes/p-s3-domain-projection.md](processes/p-s3-domain-projection.md);
  каталог алертов S3-домена и канала 2 —
  [processes/q-s3-alerts.md](processes/q-s3-alerts.md).
