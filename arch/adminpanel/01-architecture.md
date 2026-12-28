# AdminPanel: архитектура

Уровень 3. Слои, снапшот, авторизация, HTTPS, mTLS, обработка отказов и
конфигурация панели. Родитель — [README.md](README.md); контракт данных —
[02-etcd-contract.md](02-etcd-contract.md); страницы и DTO —
[03-panels.md](03-panels.md). Сгенерированный TLS-материал панели и ZIP —
[../startup-panel/04-tls-zip.md](../startup-panel/04-tls-zip.md).

## 1. Слои и потоки

- Browser → SPA → REST `DataCluster.AdminPanel.Api` → CQRS-запросы →
  `SnapshotStore` (чтение из памяти).
- `SnapshotRefresher` (фоновый цикл) → EtcdNode API (`keys` + `cluster/*`) →
  парсеры → immutable `EtcdSnapshot` → атомарная замена в store.
- Мутации → `WorkerApiGateway` → та же секция `/api/admin-panel/*` по URL из
  списка discovery; результат появляется в снапшоте на следующем тике.
- Канал 1: Browser → SPA → REST → `WorkerCommands` → `IChannel1WorkerClient` →
  `IWorkerApiGateway` → EtcdNode `/api/admin-panel/workers/{type}*`;
  `WorkerAddressSelector` (только `ACTIVE` из ответа канала 1) формирует
  список адресов для канала 2.
- Канал 2: Browser → SPA → REST `/api/s3/*` → `S3Commands` →
  `IChannel2S3WorkerClient` → S3Worker `/api/*` (mTLS CN `adminpanel`, адреса
  из канала 1, failover); проекция S3-домена:
  `SnapshotRefresher` → `POST /api/admin-panel/keys` (`"/s3/clusters/"`) →
  `S3ProjectionParser` → `EtcdSnapshot.S3Clusters`.
- API не ходит в EtcdNode API на каждый пользовательский запрос: только
  текущий снапшот; отказ API не роняет UI — кроме 5 эндпоинтов канала 1,
  которые обращаются к EtcdNode on-demand на каждый запрос; при отказе
  канала 1 эти эндпоинты отдают 503, cookie-сессия сохраняется, снапшот не
  меняется. `GET /api/s3/*` читают `EtcdSnapshot.S3Clusters` (503 без
  снапшота); мутации `/api/s3/*` обращаются к S3Worker on-demand по каналам
  1+2.

## 2. Проекты

| Проект/часть | Роль |
|---|---|
| `src/DataCluster.AdminPanel.Api` | ASP.NET Core host: auth, REST, раздача SPA, `/api/healthz` |
| `src/DataCluster.AdminPanel.Core` | модель снапшота, `AlertEngine`, команды/запросы |
| `src/DataCluster.AdminPanel.Etcd` | клиент EtcdNode API (`keys`, `cluster/*`, config), discovery, `SnapshotRefresher`, `SnapshotStore`, mTLS-грань к агентам |
| `Channel1WorkerClient`, парсер канала 1, `WorkerAddressSelector` (`src/DataCluster.AdminPanel.Etcd`) | роль: 4 операции канала 1 через `IWorkerApiGateway`, строгий разбор ответов, выбор адресов живого воркера из ответа канала 1 для канала 2 |
| `Channel2S3WorkerClient` (`src/DataCluster.AdminPanel.Etcd`) | канал 2: прямые `/api/*` S3Worker по mTLS CN `adminpanel` на `ACTIVE`-адреса из канала 1 с failover; проброс статусов и тела без повтора после ответа |
| `S3ProjectionParser` (`src/DataCluster.AdminPanel.Core`) | толерантный разбор проекции `/s3/clusters/**` в `EtcdSnapshot.S3Clusters`: `unknownKeys`, `parseError`, изоляция секретов и PKI |
| `frontend/` | React/Vite/TypeScript, Mantine, TanStack Query; бандл в `wwwroot` |

Зависимости: `Api → Core/Etcd`; `Etcd → Core`,
`Shared.Tls`. Отдельных live-проб компонента нет; runtime-состояние агентов
получается `/healthz` и `GET /api/admin-panel/config` API EtcdNode
([02-etcd-contract.md](02-etcd-contract.md) §6).

## 3. Снапшот

- `SnapshotRefresher` строит единственный immutable `EtcdSnapshot` etcd-
  домена; полный состав полей — [02-etcd-contract.md](02-etcd-contract.md)
  §4.
- Журнал работ `/etcd/work` не входит в панельный контракт
  ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1) и
  в снапшот не читается.
- Поток: refresher → store → API; все отображения и алерты — производные
  от снапшота.
- `EtcdSnapshot.S3Clusters` не содержит секретов и адресов воркеров: из
  `secrets` извлекаются только `root_user` и
  `access_keys[].{name,policy}`, ключи `pki/**` и `nodes/<I>/pki` не
  разбираются ([02-etcd-contract.md](02-etcd-contract.md) §2, §4).
- `EtcdSnapshot` не содержит адресов и статуса воркеров: источник — канал 1
  (`GET /api/admin-panel/workers/{type}`), а не снапшот и не ключи etcd
  ([02-etcd-contract.md](02-etcd-contract.md) §1, §6). Единственное
  исключение для алертов — `S3WorkerActiveAddresses` и флаг достоверности
  `S3WorkerAddressesKnown`: только `ACTIVE`-адреса `s3worker` из канала 1 и
  признак успешного опроса канала 1; не для маршрутизации (канал 2
  маршрутизирует on-demand), а для алерта канала 2
  ([02-etcd-contract.md](02-etcd-contract.md) §4, [03-panels.md](03-panels.md)
  §4).

## 4. Авторизация

- Форма входа — только пароль; имя пользователя не запрашивается.
- Хэш пароля — из env контейнера (`ADMINPANEL_AUTH__PASSWORD_HASH`, §8);
  формат и формула — [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7;
  сравнение constant-time.
- Источник хэша пароля и TLS-сертов панели — env контейнера
  (`ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
  `ADMINPANEL_TLS__KEY`; доставка — [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
  §7; инжектирует лидер EtcdNode — процесс e-services; имена по
  конвенции `AdminPanelEnvironmentSource`: `ADMINPANEL_<NAME__...>` →
  `AdminPanel:<Name>:...`).
- Отсутствие/битый хэш или отсутствие имени сети — fail-closed: вход
  невозможен.
- ASP.NET Core cookie auth: срок 8 ч, `Secure`, `HttpOnly`,
  `SameSite=Lax`; default-deny — всё `/api/*`, кроме `login` и
  `healthz`, без сессии возвращает 401.
- Fixed-window rate-limit логина: 5 попыток за 60 c на IP клиента; при
  превышении — HTTP 429 и `Retry-After` = остаток окна (1..60 c); лимит
  проверяется ДО проверки пароля.

## 5. HTTPS и порт

- Серт и ключ панели читаются из env контейнера при старте (доставка —
  [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
  §7; имена — `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`).
- Внутри контейнера панель слушает `8080`; публикация `0.0.0.0:7080`
  выполняется EtcdNode по декларации сервиса
  ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6.1).
  HTTP-режима нет.
- Имя контейнера, hostname и network-alias — `adminpanel-<i>` (тип сервиса
  `adminpanel`, `<i>` — идентификатор установки,
  [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6.1).
- В образе — docker HEALTHCHECK `curl -fk
  https://127.0.0.1:8080/api/healthz`; `/api/healthz` открыт без cookie и
  mTLS и является docker-фактом готовности для старт-панели.

## 6. mTLS к агентам

- Клиентский серт панели — env контейнера
  ([../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §3).
- Доверие серверным сертам агентов — `client_ca_pem`
  (`ADMINPANEL_API__TLS__CLIENT_CA_PEM`, инжектирует лидер EtcdNode);
  `key_pem`/`client_ca_key_pem` панель не получает (redaction —
  [../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §5).
- URL агентов — список discovery
  ([../etcdnode/07-api.md](../etcdnode/07-api.md) §3) с failover;
  нет живых — 503 и алерт `worker-api-unreachable`
  ([03-panels.md](03-panels.md) §4).
- Периодический `/healthz` агентов даёт `worker-unhealthy`
  ([03-panels.md](03-panels.md) §4).
- Клиентский серт/ключ и `client_ca_pem` читаются из env один раз при старте
  контейнера; на лету env не меняется — перевыпуск серта применяется
  пересозданием контейнера лидером EtcdNode (процесс e-services).
  Отсутствие/битый серт или ключ — клиентский серт не отправляется
  (mTLS-вызовы недоступны); отсутствие/битый CA — серверный серт
  отклоняется, HTTP-фоллбека нет.

## 7. Обработка отказов

| Отказ | Поведение |
|---|---|
| EtcdNode API недоступен | снапшот остаётся прежним, алерт `etcd-unreachable`, UI показывает бейдж stale; вход fail-closed |
| нет клиентского серта панели | вызовы EtcdNode API (чтение и мутации) недоступны: панель показывает «нет данных», вход fail-closed |
| нет `client_ca_pem` (env) | mTLS-вызовы недоступны, красный статус проверки сертов |
| отказ канала 1 | 5 эндпоинтов канала 1 отдают 503, cookie-сессия сохраняется, алерт `worker-api-unreachable` не меняется, снапшот не меняется |
| битый JSON ключа | ключ не трогается, в снапшоте `ParseError` ([02-etcd-contract.md](02-etcd-contract.md) §7) |
| нет `ACTIVE`-адресов `s3worker` при успешном ответе канала 1 | 503 мутаций канала 2 (`/api/s3/*`), cookie не гасится, critical-алерт `worker-api-unreachable` target `s3worker`; `GET /api/s3/*` из снапшота остаются доступны ([03-panels.md](03-panels.md) §4–§5) |
| отказ канала 1 в тике | прежние `S3WorkerActiveAddresses` и `S3WorkerAddressesKnown` сохраняются, алерт `worker-api-unreachable:s3worker` не меняется, детали тела не логируются ([02-etcd-contract.md](02-etcd-contract.md) §5, §7) |
| не-2xx ответ S3Worker (400/404/409/422/503) | код и тело пробрасываются без повтора; failover только на сетевой сбой/таймаут/401/403 ([03-panels.md](03-panels.md) §5) |
| невалидный JSON проекции `/s3/clusters/**` | `parseError` в снапшоте без падения тика, значение не подменяется ([03-panels.md](03-panels.md) §5) |

## 8. Конфигурация

| Секция/ключи | Значение | Назначение |
|---|---|---|
| `ADMINPANEL_API__ENDPOINTS__0..N` | env из декларации seed ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6.1) | входные точки API EtcdNode |
| `ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY` | инжектирует лидер EtcdNode при создании/пересоздании контейнера (e-services §3) из `/workers/api_tls/clients/adminpanel` | mTLS-клиент панели к агентам |
| `ADMINPANEL_API__TLS__CLIENT_CA_PEM` | инжектирует лидер EtcdNode из `client_ca_pem` ключа `/workers/api_tls/etcdnode` | доверие серверным сертам агентов |
| `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY` | инжектирует лидер EtcdNode при создании/пересоздании контейнера из `/settings/adminpanel/**` ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7) | login fail-closed, HTTPS (имена по конвенции `AdminPanelEnvironmentSource`, решение лида 2026-12-24) |
| `AdminPanel:Etcd:RefreshIntervalSeconds` | 3 c | тик опроса EtcdNode API |
| `AdminPanel:Workers:HealthIntervalSec` | 15 c | тик `/healthz` агентов |
| `AdminPanel:Auth:SessionHours` | 8 | срок cookie |
| `AdminPanel:S3Alerts` | `SyncStaleSec=300`, `DiskUsagePercent=85`, `ProvisioningGraceSec=60` | пороги алертов S3-домена — `processes/q-s3-alerts.md` §1 (именем файла в тексте без ссылки; прямая ссылка из §8 на процесс соседнего документа нарушила бы иерархию) |

Секции новых параметров панели: `AdminPanel:Api` (`ApiOptions.Endpoints`)
и `AdminPanel:Api:Tls` (`ApiTlsOptions.ClientCert`, `ClientKey`,
`ClientCaPem`); ключи сегмента `client_cert`/`client_key`/`client_ca_pem`
сохраняют `_` и связываются с полями через `[ConfigurationKeyName]` (имена
env и правило `AdminPanelEnvironmentSource` — §4 и таблица §8 выше, здесь
не повторяются).

Секция `AdminPanel:Tls` (`PanelTlsOptions.Cert`, `Key`) и хэш пароля в
секции `AdminPanel:Auth` (`AuthOptions.PasswordHash` с
`[ConfigurationKeyName("password_hash")]`) связывают env-ключи таблицы
выше; хэш и TLS-материал читаются из env при старте контейнера. Ключ
таймаута gateway из таблицы удалён вместе с etcd-клиентом панели;
`AdminPanel:Etcd:RefreshIntervalSeconds` остаётся тиком опроса API
EtcdNode.

Пароль и TLS-ключи в конфигурации не хранятся: их источники — env контейнера
([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7).

## 9. Сборка и образ

- `docker/adminpanel/Dockerfile`: node-стадия собирает SPA, затем publish
  `DataCluster.AdminPanel.Api`, runtime-слой; образ
  `datacluster/adminpanel:dev` — локальный, в registry не кладётся.
- Для E2E-подготовки SPA и publish выполняются на хосте, в образ кладутся
  только артефакты (`docker/adminpanel/Dockerfile.e2e`).
