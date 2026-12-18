# EtcdNode: внешний HTTP API

Уровень 3. Функция «внешний интерфейс»: приём декларации состава, управление
контейнером узла, серверный серт и дискавери. Ключи домена —
[00-etcd-contract.md](00-etcd-contract.md); модель агента —
[01-agent.md](01-agent.md).

## 1. Грань и аутентификация

Та же mTLS-грань, что `/healthz` и `/metrics` (порт `:8080`): клиентский
сертификат на TLS-хендшейке опционален, но для префикса `/api` обязателен — клиенты
(панель) аутентифицируются клиентским сертом per-install API-CA; запрос
`/api` без валидного серта — 401. `/healthz` и `/metrics` — открытая грань
доверенной docker-сети (паттерн Patroni REST; скрейп метрик — `https` +
`ca_file`).

Грань поднимает **каждый агент** в каждом контейнере `etcdNode` (managed,
seed, external) на `:8080`; URL — `https://<имя узла>:8080`
(`https://etcd-node-<k>:8080`, `https://etcd-seed:8080`, стенд —
`https://etcd1:8080` и т. д.).

## 2. Эндпоинты

| Метод+путь | Назначение | Коды |
|---|---|---|
| `PUT /api/etcd/config` | декларация состава: тело `{"nodes":N}` → put `/etcd/config` (замещение целиком; 0 — managed-узлов нет, только наблюдение). Валидация `N` — целое 0..7; гвард кворума — итоговое число членов (external + N) ≥ 3; понижение N запускает rolling-вывод managed-узлов (по одному за тик, [05-membership.md](05-membership.md) §3) | 200 / 400 / 409 / 503 |
| `POST /api/restart` | штатный graceful-stop контейнера `etcdNode` (агент и etcd): 202, затем остановка контейнера; docker-политика `unless-stopped` поднимает контейнер заново; серт и конфиг применяются при следующем старте; lease гаснут ≤ 15 с, если узел был лидером — лидерство уходит другому агенту | 202 |
| `GET /api/config` | эффективный конфиг агента (read-only, mTLS-зона `/api`): тело-объект с полем `source` — `etcd` (значения из `/settings/**`) либо `env-fallback` (ключей нет — env контейнера; контракт — [00-etcd-contract.md](00-etcd-contract.md) §5) + группы camelCase — `thresholds{nodeBootSec,nodeDeadSec,healthIntervalSec}`, `loops{scanIntervalSec,keepaliveSec,watchdog{...}}`, `nodeSnapshot{intervalMin,minIntervalSec,maintenanceIntervalMin,retentionFiles,retentionObjects,retryIntervalSec,timeoutSec}` (параметры агента EtcdNode из `/settings/**` — [01-agent.md](01-agent.md) §3), `docker{mode,network,images{etcdNode}}`. Наружу НЕ выходят: `Api`/TLS, `Docker.Tls`/`Ssh`, S3 CA-бандл. Пороги/циклы/слепки применяются на лету (поллинг `/settings/**`, [01-agent.md](01-agent.md) §3); рестарт — только для серта API | 200 |

Протокол записи декларации: RMW по `mod_revision` (ключа нет — txn
`version==0`), `created_unix` исходной декларации сохраняется; проигранная
гонка — 503, клиент повторяет ([00-etcd-contract.md](00-etcd-contract.md) §2).
Запись декларации выполняет API-обработчик любого живого агента.

## 3. Серверный серт и дискавери

**Серверный серт API** — ключ `/workers/api_tls/etcdnode` (канон ключа —
[00-etcd-contract.md](00-etcd-contract.md) §1; пишут seed на бутстрапе и
лидер EtcdNode при перевыпуске): каждый агент читает ключ при старте и
поднимает грань на этом серте; клиентский CA для mTLS берётся из поля
`client_ca_pem` того же ключа (поле опционально: ключ без него валиден —
обратная совместимость); env-секреты
`ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA}` — бутстрап-фолбэк при отсутствии
ключа/поля. Серт — материал входящей грани: исходящие коммуникации агента
(etcd, docker, S3) его не используют. Обновление серта — по канону рестартом
(`POST /api/restart`). Панель читает только метаданные серта и
`client_ca_pem`; его `key_pem` и `client_ca_key_pem` панель не читает и не
отдаёт.

**Клиентские серты** — ключи `/workers/api_tls/clients/<name>`
([00-etcd-contract.md](00-etcd-contract.md) §1): пишет только лидер EtcdNode
по декларации сервиса (`api-client=true`); внешней инициации выпуска нет.
Читает сам сервис свой `cert_pem`+`key_pem` из etcd; панель читает свой
`/workers/api_tls/clients/adminpanel` для mTLS и чужие клиентские серты —
только `cert_pem` для проверки.

**Дискавери API** — lease-ключ `/etcd/api/<id>` (TTL 15 с;
[00-etcd-contract.md](00-etcd-contract.md) §1): каждый агент ставит его сам
при старте; `<id>` — имя узла (`etcd-node-<k>`, `etcd-seed`, `etcd1/2/3`);
URL — из `EtcdNode:Api:AdvertiseUrl` (env `ETCDNODE_API_ADVERTISE_URL`,
достижим панелью, `https`). Панель зовёт любой живой ключ (failover на
следующий; все умерли — 503 + critical-алерт `worker-api-unreachable`,
target `etcdnode`).

## 4. Потребители

- **AdminPanel** — клиент мутаций состава и restart и читатель
  `GET /api/config`; наблюдает `/healthz`, `/metrics`, `/etcd/api/*` и
  проекцию домена. Серты API панель не генерирует, не загружает и не
  удаляет: проверка — read-only, материал mTLS — из etcd
  ([00-etcd-contract.md](00-etcd-contract.md) §1, §7).
- **Приложения** в API не ходят: потребители контура подключаются к etcd по
  env endpoints поставки (их адресация — вне домена задачи).
