# J. Координация воркеров: отметки живости и статусы

Уровень 4. Отдельный процесс приёма/формирования отметок, наблюдения гонки за
лидерство и вывода статусов по давности отметки. Контракт ключей —
[../00-etcd-contract.md](../00-etcd-contract.md); API —
[../07-api.md](../07-api.md); интерфейс — [../11-workers.md](../11-workers.md);
правила — [../12-worker-coordination.md](../12-worker-coordination.md);
перечисления — [enums.md](enums.md).

## 1. Исполнитель и вход

- Приём heartbeat и запись отметок типа `s3worker` — API-обработчик секции
  `s3worker` на каждом агенте (`POST /api/s3worker/heartbeat`,
  [../07-api.md](../07-api.md) §2).
- Формирование и запись отметок
  `/workers/coordination/etcdnode/heartbeats/<instance>` — лидер EtcdNode под
  `/etcd/leader` в процессе J из `/etcd/instances/<id>` и `/etcd/api/<id>`:
  `address` = `url` ключа `/etcd/api/<id>`, `leader_claim` = `true` только для
  держателя `/etcd/leader`, `unix` = момент наблюдения lease-ключа,
  `updated_unix` = момент записи отметки.
- Выпуск ответа панели — API-обработчик секции `admin-panel` на каждом агенте
  (`GET /api/admin-panel/workers/{type}`).
- Чтение всегда из `/workers/coordination/<type>/heartbeats/**` без кэша;
  формат ключа и семантика полей — [../00-etcd-contract.md](../00-etcd-contract.md) §1.

## 2. Состояния и переходы

Полная таблица состояний координации —
[enums.md](enums.md) §12; ниже все условия и переходы.

| Состояние | Условие | Действие | Переход |
|---|---|---|---|
| `HEARTBEAT_ACCEPTED` | Валидное тело `instance`, `address`, `leader_claim`, `unix`, запись отметки с `updated_unix` для `s3worker`; для `etcdnode` — сформированная и записанная лидером отметка с `address` из `/etcd/api/<id>`, `leader_claim` = `true` только для держателя `/etcd/leader`, `unix` = момент наблюдения lease-ключа, `updated_unix` = момент записи | Отметка сохранена в `/workers/coordination/<type>/heartbeats/<instance>` | `LEADER_OBSERVED`/`NO_LEADER`/`STATUS_DERIVED` |
| `HEARTBEAT_REJECTED` | Невалидное тело heartbeat или отказ etcd при записи | 400 (невалидное тело) или 503 (ошибка etcd) | Повтор воркера |
| `LEADER_OBSERVED` | Есть `ACTIVE` с `leader_claim=true` | Наблюдаемый лидер типа определён по [../12-worker-coordination.md](../12-worker-coordination.md) §3 | `STATUS_DERIVED` |
| `NO_LEADER` | Нет `ACTIVE` с `leader_claim=true` | `leader=false` у всех экземпляров ([../12-worker-coordination.md](../12-worker-coordination.md) §3) | `STATUS_DERIVED` |
| `STATUS_DERIVED` | Для каждого экземпляра вычислены `status` по [enums.md](enums.md) §10 и `leader` по [../12-worker-coordination.md](../12-worker-coordination.md) §3 | Выдача `items` ответа панели (§3) | `LEADER_OBSERVED`/`NO_LEADER` на следующем запросе |

## 3. Формирование ответа панели

`items` сортируются по `instance` (`Ordinal`); `address` = поле `address`
отметки, `last_seen_unix` = поле `unix` отметки (по той же формуле давности
`now - unix`), `status` и `leader` — по
[enums.md](enums.md) §10 и
[../12-worker-coordination.md](../12-worker-coordination.md) §3. Пустой набор —
200 `{"items":[]}`; формат и коды — [../07-api.md](../07-api.md) §2.

## 4. Чистка и независимость

Отметка удаляется только атрибутированной чисткой
([../11-workers.md](../11-workers.md) §2) при удалении экземпляра. Истечение
`/etcd/leader` не меняет давность отметок и не делает воркеры `UNREACHABLE`;
новых ключей и клеймов процесс не вводит. Выборка статусов и лидерства
выполняется на каждом запросе (без кэша), независимо от лидерства etcd
([../12-worker-coordination.md](../12-worker-coordination.md) §3).
