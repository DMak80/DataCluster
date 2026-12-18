# AdminPanel: архитектура

Уровень 3. Слои, снапшот, авторизация, HTTPS, mTLS, обработка отказов и
конфигурация панели. Родитель — [README.md](README.md); контракт данных —
[02-etcd-contract.md](02-etcd-contract.md); страницы и DTO —
[03-panels.md](03-panels.md). Сгенерированный TLS-материал панели и ZIP —
[../startup-panel/04-tls-zip.md](../startup-panel/04-tls-zip.md).

## 1. Слои и потоки

- Browser → SPA → REST `DataCluster.AdminPanel.Api` → CQRS-запросы →
  `SnapshotStore` (чтение из памяти).
- `SnapshotRefresher` (фоновый цикл) → etcd `/v3/*` (HTTP JSON gateway) →
  парсеры → immutable `EtcdSnapshot` → атомарная замена в store.
- Мутации → `WorkerApiGateway` → API EtcdNode по живым URL `/etcd/api/*`;
  результат появляется в снапшоте на следующем тике.
- API не ходит в etcd на каждый пользовательский запрос: только текущий
  снапшот; отказ etcd не роняет API.

## 2. Проекты

| Проект/часть | Роль |
|---|---|
| `src/DataCluster.AdminPanel.Api` | ASP.NET Core host: auth, REST, раздача SPA, `/api/healthz` |
| `src/DataCluster.AdminPanel.Core` | модель снапшота, `AlertEngine`, команды/запросы |
| `src/DataCluster.AdminPanel.Etcd` | gateway `/v3/*`, парсеры, `SnapshotRefresher`, `SnapshotStore`, mTLS-грань к агентам |
| `frontend/` | React/Vite/TypeScript, Mantine, TanStack Query; бандл в `wwwroot` |

Зависимости: `Api → Core/Etcd`; `Etcd → Core`, `Shared.Etcd`,
`Shared.Tls`. Отдельных live-проб компонента нет; runtime-состояние агентов
получается `/healthz` и `GET /api/config` API EtcdNode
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

## 4. Авторизация

- Форма входа — только пароль; имя пользователя не запрашивается.
- Хэш — ключ `/settings/adminpanel/auth/passwordHash`, формат и формула —
  [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7;
  сравнение constant-time.
- Отсутствие/битый хэш или отсутствие имени сети — fail-closed: вход
  невозможен.
- ASP.NET Core cookie auth: срок 8 ч, `Secure`, `HttpOnly`,
  `SameSite=Lax`; default-deny — всё `/api/*`, кроме `login` и
  `healthz`, без сессии возвращает 401.
- Fixed-window rate-limit логина: 5 попыток за 60 c на IP клиента; при
  превышении — HTTP 429 и `Retry-After` = остаток окна (1..60 c); лимит
  проверяется ДО проверки пароля.

## 5. HTTPS и порт

- Серт и ключ панели читаются из `/settings/adminpanel/tls/{cert,key}`
  при старте и по тику обновления настроек; формат —
  [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7.
- Внутри контейнера панель слушает `8080`; публикация `0.0.0.0:7080`
  выполняется EtcdNode по декларации сервиса
  ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6.1).
  HTTP-режима нет.
- В образе — docker HEALTHCHECK `curl -fk
  https://127.0.0.1:8080/api/healthz`; `/api/healthz` открыт без cookie и
  mTLS и является docker-фактом готовности для старт-панели.

## 6. mTLS к агентам

- Клиентский серт панели — `/workers/api_tls/clients/adminpanel`; панель
  читает `cert_pem` + `key_pem` и перечитывает их при изменении
  `updated_unix`; формат —
  [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1.
- Доверие серверному серту агентов — `client_ca_pem` из
  `/workers/api_tls/etcdnode`; серверный `key_pem` и
  `client_ca_key_pem` панель не читает.
- URL агентов — живые lease-ключи `/etcd/api/*` с failover по живым.
  Нет живых ключей — мутации и on-demand `GET /api/config` возвращают 503 и
  алерт `worker-api-unreachable` ([03-panels.md](03-panels.md) §4).
- Периодический `/healthz` агентов даёт `worker-unhealthy`
  ([03-panels.md](03-panels.md) §4).

## 7. Обработка отказов

| Отказ | Поведение |
|---|---|
| etcd недоступен | снапшот остаётся прежним, алерт `etcd-unreachable`, UI показывает бейдж stale; вход fail-closed |
| нет клиентского серта панели | etcd-чтение работает, мутации через mTLS недоступны, проверка сертов показывает красный статус |
| нет ключа CA | выпуск сертов невозможен — зона EtcdNode; панель показывает красный статус, изменения не вносит |
| битый JSON ключа | ключ не трогается, в снапшоте `ParseError` ([02-etcd-contract.md](02-etcd-contract.md) §7) |

## 8. Конфигурация

| Секция/ключи | Значение | Назначение |
|---|---|---|
| `ADMINPANEL_ETCD__ENDPOINTS__0..N-1` | env из декларации сервиса | endpoints etcd ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §6.1) |
| `AdminPanel:Etcd:RefreshIntervalSeconds` | 3 c | тик refresher |
| `AdminPanel:Etcd:RequestTimeoutSeconds` | 2 c | таймаут gateway |
| `AdminPanel:Workers:HealthIntervalSec` | 15 c | тик `/healthz` агентов |
| `AdminPanel:Auth:SessionHours` | 8 | срок cookie |

Пароль и TLS-ключи в конфигурации не хранятся: их источники — etcd
([02-etcd-contract.md](02-etcd-contract.md) §2).

## 9. Сборка и образ

- `docker/adminpanel/Dockerfile`: node-стадия собирает SPA, затем publish
  `DataCluster.AdminPanel.Api`, runtime-слой; образ
  `datacluster/adminpanel:dev` — локальный, в registry не кладётся.
- Для E2E-подготовки SPA и publish выполняются на хосте, в образ кладутся
  только артефакты.
