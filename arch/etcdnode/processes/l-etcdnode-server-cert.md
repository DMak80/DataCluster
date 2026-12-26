# L. Серверный серт managed-узла `etcdnode`

Уровень 4. Отдельный процесс выпуска, проверки и удаления индивидуального
серверного серта managed-узла `etcdnode`. Контракт ключа, формат и параметры
выпуска — [../00-etcd-contract.md](../00-etcd-contract.md) §1–§2; API и выбор
серта агентом — [../07-api.md](../07-api.md) §2–§3; порядок старта агента —
[../01-agent.md](../01-agent.md) §4; точки выпуска и удаления —
[a-membership.md](a-membership.md) A4–A6; полная таблица значений —
[enums.md](enums.md) §14; исключение `etcdnode` из процесса K —
[k-worker-server-cert.md](k-worker-server-cert.md) §1–§2 и
[enums.md](enums.md) §13.

## 1. Исполнитель, вход, выход

- Исполнитель — только лидер под `/etcd/leader` внутри `ReconcileLoop` на
  каждом тике `scanIntervalSec` ([../01-agent.md](../01-agent.md) §4). Потеря
  лидерства прерывает текущее действие cancellation-гвардом
  ([../00-etcd-contract.md](../00-etcd-contract.md) §2); повтор после takeover
  начинается по факту ключей, без локального кэша и новых клеймов.
- Вход: `/etcd/nodes/used/<name>`, `/workers/api_tls/etcdnode` (CA),
  member list, `/etcd/api/<id>` (discovery),
  `/workers/api_tls/servers/etcdnode/<name>`.
- Выход: только ветка `/workers/api_tls/servers/etcdnode/**` и логи (без
  значений секретов); прямого чтения/записи etcd панель не выполняет
  ([../07-api.md](../07-api.md) §2,
  [../09-api-sections.md](../09-api-sections.md) §5).
- Формат ключа, писатель, читатели и параметры выпуска заданы в
  [../00-etcd-contract.md](../00-etcd-contract.md) §1–§2; процесс на них
  ссылается и не повторяет их.

## 2. Все состояния и переходы

Полная таблица всех значений — [enums.md](enums.md) §14; ниже все состояния и
переходы процесса с условиями, действиями и переходами.

| Состояние | Условие | Действие | Переход |
|---|---|---|---|
| `ABSENT` | managed-узел запланирован/создаётся, ключа `/workers/api_tls/servers/etcdnode/<name>` нет | Выпустить серт на `<name>` и записать ключ **до** создания контейнера | `VALID` либо `ISSUE_FAILED` |
| `ISSUE_FAILED` | Нет/не парсится `client_ca_key_pem`, либо ошибка выпуска или записи; существующий ключ не меняется | Лог «выпуск серта узла невозможен» с причиной без значений секретов; создание контейнера не начинается; повтор на следующем тике | `VALID` |
| `VALID` | Ключ парсится, не истёк, EKU `serverAuth`, подпись совпадает с `client_ca_pem`, SAN покрывает `<name>` + служебные имена | Действий нет | `VALID`; при невалидности → `REISSUE_PENDING`; после старта агента с этим сертом → `APPLIED` |
| `REISSUE_PENDING` | Существующий ключ невалиден (битый PEM / истёк / EKU / чужой CA / SAN) | Перевыпустить с новым `updated_unix`, `updated_by:"etcdnode"` | `VALID` либо `ISSUE_FAILED` |
| `APPLIED` | Агент запущен, его `cert_thumbprint` в `/etcd/api/<id>` совпадает с отпечатком ключа узла | Действий нет | `APPLIED`; при расхождении → `CERT_MISMATCH`; при удалении ключа ноды → `DELETED` |
| `CERT_MISMATCH` | Отпечаток агента отсутствует или не совпадает с отпечатком ключа узла | Узел становится кандидатом на ротацию (полная замена, этап 2); панель/алерты показывают «ошибка серта» | `DELETED` после полной замены; новый узел проходит `ABSENT` → `VALID` → `APPLIED` |
| `DELETED` | Ключи ноды удалены (перебор / A6 / `CleanupOrphanKeysAsync`) | Удалить `/workers/api_tls/servers/etcdnode/<name>` в той же точке | Конечное состояние |

## 3. Выпуск до контейнера, старт агента, fail-fast

- В точке создания managed-узла (A5: недобор / полная замена,
  [a-membership.md](a-membership.md) A5) лидер сначала выпускает ключ
  `/workers/api_tls/servers/etcdnode/<expected name>` и только после успешной
  записи создаёт контейнер. Ошибка выпуска (`ISSUE_FAILED`) блокирует создание
  контейнера и повторяется на следующем тике; параметры выпуска —
  [../00-etcd-contract.md](../00-etcd-contract.md) §1.
- При старте агент выбирает источник серверного серта по роли
  ([../07-api.md](../07-api.md) §3, [../01-agent.md](../01-agent.md) §4):
  `managed` → `/workers/api_tls/servers/etcdnode/<ETCDNODE_NODE_NAME>` из
  локального etcd; `seed` / `external` → `/workers/api_tls/etcdnode`.
- Если для managed-узла ключ отсутствует, не парсится или не валиден —
  **fail-fast старта агента без фоллбэка на общий серт**: API `:8080` не
  поднимается, узел считается недоступным и подлежит штатной полной замене
  ([a-membership.md](a-membership.md) A3/A5); запрещено отдавать чужой серт
  ради «успешного» старта.
- Публикация отпечатка поднимаемого на Kestrel серта в `/etcd/api/<id>` и
  отдача через `GET /api/discovery/nodes` сохраняются без изменений
  ([../07-api.md](../07-api.md) §3).

## 4. Идемпотентность

- Валидный ключ не переписывается; ошибка выпуска не меняет существующее
  значение; `updated_unix` меняется только при перевыпуске; смена лидера
  пересчитывает состояние ключа по факту без локального кэша
  ([../00-etcd-contract.md](../00-etcd-contract.md) §2,
  [../01-agent.md](../01-agent.md) §4).
- Удаление выполняется только в точках A4 (`keepTombstone:false`), A6 и
  `CleanupOrphanKeysAsync`; при tombstone `REMOVING` (`keepTombstone:true`)
  серт не удаляется ([a-membership.md](a-membership.md) A4/A6,
  [../00-etcd-contract.md](../00-etcd-contract.md) §2).

## 5. Граница этапа 1

- Реализуются `ABSENT`, `ISSUE_FAILED`, `VALID`, `REISSUE_PENDING` и удаление
  `DELETED` в точках A4 (`keepTombstone:false`), A6 и
  `CleanupOrphanKeysAsync` ([a-membership.md](a-membership.md) A4/A6,
  [b-node-supervisor.md](b-node-supervisor.md) B3).
- `APPLIED`, `CERT_MISMATCH` и переходы ротации добавляются этапом 2; таблица
  всех семи значений уже зафиксирована в [enums.md](enums.md) §14.
- Исключение `etcdnode` из процесса K — [enums.md](enums.md) §13,
  [../07-api.md](../07-api.md) §2.
