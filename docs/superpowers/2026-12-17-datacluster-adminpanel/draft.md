# Черновик: перенос AdminPanel из pg (только etcd/etcdNode)

Дата: 2026-12-17. Ветка: `feat-datacluster-adminpanel`.
Статус: наброски в ходе обсуждения; разделы спеки не согласованы.

## 0. Что есть в pg (факты)

- Проекты: `AdminPanel.Api` (53 .cs), `AdminPanel.Core` (91), `AdminPanel.Etcd` (50), `AdminPanel.Probes` (21), SPA `frontend/` (React/Mantine/Vite), тесты `AdminPanel.UnitTests`/`IntegrationTests`.
- etcd/etcdNode-связанное:
  - Api: `Inspection/EtcdDomainQuery`, `EtcdStatusQuery`, `WorkersCommands`/`WorkersModule` (restart, api-cert generate/upload/delete, effective-config), `Operations/Etcd/EtcdConfigCommands` (PUT /api/etcd/config), auth/healthz.
  - Etcd: `EtcdOptions`, `EtcdHealthCheck`, `Parsing/EtcdDomainParser`, `EtcdSnapshotsParser`, `WorkJournalParser`, `WorkerCertParser`, `WorkerEndpointsParser`, `ServiceParser`, `Workers/*` (WorkerApiGateway, WorkerCertService, WorkerHealthPoller, EtcdNodeHealthStore, WorkerNames), snapshot refresher/store (домен из etcd).
  - Core: `EtcdDomainInfo`, `EtcdStatus`, `EtcdSnapshot(Key)`, `EtcdBackupTargetInfo`, `WorkJournalInfo`, `WorkerApiCert/Endpoint/Health`, `Alert`/`AlertEngine` + etcd-rules.
  - SPA: `EtcdPage` (endpoints, состав, members/leader, DR-слепки, alarms, форма «Поддерживать N узлов»), `WorkersPage` (5 воркеров → нам нужен только etcdnode), `OverviewPage` (etcd+кластеры), `AlertsPage`.
- Данные панели берёт из etcd (снапшоты домена) и API агентов (mTLS).
- Стенд: панель в docker, порт 5050, cookie-логин admin/admin.

### 0.1. Имя сети в etcd

Имя сети уже хранится в `/settings/docker/network` (seed пишет при начальном заполнении; EtcdNode берёт оттуда сеть для новых инстансов). Это же имя входит в хэш пароля админ-панели (простая конкатенация «пароль + имя сети»).

### 0.2. Контейнер админ-панели

- Админ-панель поднимает EtcdNode (агент) в рамках функции отслеживания количества контейнеров: контейнер панели — такой же управляемый контейнер контура, как managed-узлы etcd.
- Клиентский серт для mTLS API админ-панели — СВОЙ (не `client.crt/key` оператора из ZIP): его выпускает EtcdNode и кладёт в etcd (`/workers/api_tls/clients/adminpanel`); панель читает его оттуда.

### 0.3. Закрытый ключ CA

- Старт-панель передаёт закрытый ключ CA seed'у (env `ETCDNODE_API_TLS_CLIENT_CA_KEY`), seed пишет его в etcd вместе с серверным сертом — поле `client_ca_key_pem` ключа `/workers/api_tls/etcdnode` (опциональное, как `client_ca_pem`).
- Любой агент (лидер, поднимающий контейнер панели) читает ключ CA из etcd и выпускает клиентский серт панели.
- ZIP старт-панели дополняется `tls/ca.key`: без него импорт архива в новом запуске не сможет выпускать клиентские серты тем же CA.

### 0.4. Образ панели и проверки старт-панели

- `datacluster/adminpanel:dev` — образ контура: старт-панель проверяет его наравне с `datacluster/etcdnode:dev` (шаг `docker-check` и кнопка проверки образов).
- Контейнер панели создаёт EtcdNode; отдельного compose для неё не требуется.

### 0.5. Здоровье контура

- «Контур запущен/здоров» — ровно N работающих `etcd-node-*`, seed отсутствует И работает контейнер админ-панели. Это же условие у шага `already-running` и финального `verify`.

### 0.6. Ветка управляемых сервисов

- Отдельная ветка `/settings/services/**` — декларация контейнеров-сервисов контура, которые EtcdNode отслеживает по количеству (лидер ensure-ит работающие контейнеры, пересоздаёт пропавшие/остановленные). Админ-панель — первый сервис; другие сервисы добавляются в ветку позже, без изменения механизма.
- Набросок ключей: `/settings/services/<name>/image`, `/settings/services/<name>/count`, `/settings/services/<name>/ports/<i>/{container,host}`, `/settings/services/<name>/env/<KEY>`; сеть — общая `/settings/docker/network`.
- Seed пишет декларацию `adminpanel` на bootstrap (txn только отсутствующих ключей, как весь `/settings/**`).

### 0.7. Пароль и ZIP

- Пароль админ-панели хранится в ZIP в открытом виде (`settings.json`, поле `password`) и восстанавливается импортом как остальные параметры формы; хэш (пароль + имя сети) считается при старте и пишется seed'ом в etcd. Пароль не логируется и не выводится в статусах шагов.
- Существующий хэш в etcd seed не перезаписывает (txn только отсутствующих ключей).

### 0.8. Серты — зона EtcdNode

- Внешней инициации выпуска сертов нет: EtcdNode сам знает, кому какой серт нужен, и выпускает. Потребность объявляется декларацией `/settings/services/<name>/api-client=true`; клиентские серты пишутся в `/workers/api_tls/clients/<name>`.
- Серверный серт API (`/workers/api_tls/etcdnode`) лидер сверяет (срок, EKU, подпись, SAN) и перевыпускает сам; после перевыпуска требуется штатный рестарт узлов.
- В панели кнопок «сгенерировать/загрузить/убрать серт» НЕТ (удаление сломало бы managed-узлы без env-фоллбека); остаётся read-only проверка, что все клиенты имеют валидные серты в etcd.

### 0.9. «Уже запущено» при живых узлах без панели

- Старт-панель не падает и не зачищает контур: ensure контейнера `adminpanel` (create при отсутствии, start при остановке) и ожидание docker-health `healthy` (healthcheck бьёт в `/api/healthz` панели) в бюджете `nodeBootSec`; узлы не трогаются.

## 1. Открытые вопросы

1. ~~Набор страниц~~ — решено: etcd-контур, Воркеры (только etcdnode), Алерты, Overview (обрезанный до etcd).
2. ~~`/settings/**` в панели~~ — решено: отдельной задачей, заведено в roadmap (`arch/roadmap/infrastructure.md` t04-adminpanel-settings).
3. ~~Порт админ-панели~~ — решено заказчиком: **7080**, публикация **из сети** (`0.0.0.0:7080`); нужен пароль для входа и SSL (HTTPS). 5050 не трогаем; правило «ниже 10000» на панели не действует.
4. ~~Клиентский серт для mTLS админ-панели~~ — решено: свой серт, выпускает EtcdNode и кладёт в etcd ([§0.2](#02-контейнер-админ-панели), [§0.8](#08-серты--зона-etcdnode)); закрытый ключ CA передаёт старт-панель и хранит etcd ([§0.3](#03-закрытый-ключ-ca)).
5. ~~Авторизация~~ — решено: старт-панель запрашивает пароль и передаёт для хранения в etcd **SHA-256 от простой конкатенации (пароль + имя сети)**; админ-панель проверяет пароль по этому хэшу. Пароль в открытом виде в etcd не хранится.
7. ~~SSL админ-панели~~ — решено: старт-панель генерирует **самоподписанный** серт для того хоста, к которому идёт docker-подключение (локально — имя локального хоста; по сети — указанное имя или IP), Organization = имя docker-сети; seed кладёт серт/ключ в etcd (ветка `/settings/adminpanel/tls/**`), админ-панель читает и поднимает HTTPS на 7080.
6. ~~Переименование~~ — решено: `DataCluster.AdminPanel.*`, образ `datacluster/adminpanel:dev`; SPA из pg с trim до страниц etcd-контура.
