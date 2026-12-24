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

Все эндпоинты, кроме `login` и `healthz`, требуют cookie-сессию и без неё
возвращают 401. Проверка сертов — поле `certs` ответа `GET /api/workers`,
отдельного эндпоинта нет.

## 2. DTO

| DTO | Ключевые поля |
|---|---|
| `EtcdDomainInfo` | N, managed nodes (`state`, `placedOn`) |
| `EtcdStatus` | endpoints, members, leader, alarms, lastRefresh |
| `EtcdSnapshotExportInfo` | state, lastUploadedUnix, lastObject, lastSha256, sizeBytes, intervalMin, error |
| `WorkerApiCert` | subject, issuer, SAN, notBefore, notAfter, thumbprint, updatedUnix, updatedBy, validity; PEM не отдаётся |
| `WorkerEndpoint` | url, instance, sinceUnix, certThumbprint |
| `WorkerHealth` | instanceId, healthy, error, checkedUnix |
| `Alert` | kind, severity, target, message, details, sinceUnix, remedy |

Тип `WorkJournalInfo` не входит: ключ `/etcd/work` вне панельного контракта
([02-etcd-contract.md](02-etcd-contract.md) §4).

## 3. Панели

| Панель | Что показывает и делает |
|---|---|
| Login | форма только с полем пароля; 401 — сообщение об ошибке |
| Обзор | здоровье etcd (reachable/endpoints), N, лидер, состояние DR-выгрузки, алерты, здоровье агентов `etcdnode` |
| etcd | endpoints, member list и лидер, managed-узлы, снапшоты, alarms; форма «Поддерживать N узлов» |
| Воркеры | карточки только `etcdnode`: instances/URL/uptime/health; метаданные целевого серта; эффективный конфиг read-only; список проверки сертов |
| Алерты | таблица правил etcd-контура с фильтрами severity/kind |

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
  кнопок «Сгенерировать», «Загрузить», «Убрать сертификат» нет — выпуск
  сертов не входит в панель.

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

Каждый алерт несёт `remedy`: автоматика/оператор через API/оператор в
runbook; тексты — в `message`/`details`. Других правил в этом контуре нет.

## 5. UI

- Polling — переключатель 2/5/15/выкл, по умолчанию 5 c; TanStack Query.
- Auth-guard при монтировании layout: `GET /api/auth/me`; любой 401 от API
  (кроме запроса формы логина) → редирект `/login`.
- При stale-снапшоте — бейдж возраста данных; проверка сертов при отсутствии
  клиентского серта красная, мутации недоступны.
- В карточке сертов показывается сообщение «серты не выпускаются из панели».
