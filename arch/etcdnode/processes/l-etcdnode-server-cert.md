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
| `ISSUE_FAILED` | Нет/не парсится `client_ca_key_pem`, либо ошибка выпуска или записи; существующий ключ не меняется | Лог «выпуск серта узла невозможен» с причиной без значений секретов; создание контейнера не начинается, member add и `state=PROVISIONING` уже выполнены; на следующем тике `ResumeAsync` не находит running-контейнера и выполняет полную замену члена (`RemoveAsync(..., keepTombstone:true)`), после чего новый `<n>/<name>` проходит A5 заново | `VALID` (нового узла, через `ABSENT`) |
| `VALID` | Ключ парсится, не истёк, EKU `serverAuth`, подпись совпадает с `client_ca_pem`, SAN покрывает `<name>` + служебные имена | Действий нет | `VALID`; при невалидности → `REISSUE_PENDING`; после переключения агента на этот серт → `APPLIED` |
| `REISSUE_PENDING` | Существующий ключ невалиден (битый PEM / истёк / EKU / чужой CA / SAN) | Перевыпустить с новым `updated_unix`, `updated_by:"etcdnode"` | `VALID` либо `ISSUE_FAILED` |
| `APPLIED` | Агент прочитал постоянный серт, переключился на него и его `cert_thumbprint` в `/etcd/api/<id>` совпадает с отпечатком ключа узла | Действий нет | `APPLIED`; при расхождении → `CERT_MISMATCH`; при удалении ключа ноды → `DELETED` |
| `CERT_MISMATCH` | Отпечаток агента в `/etcd/api/<id>` отсутствует или не совпадает с отпечатком ключа узла | Узел становится кандидатом на ротацию; панель/алерты этапа 3 показывают «ошибка серта» ([../08-operability.md](../08-operability.md) §6); если отобранный по `CreatedRevision` кандидат — текущий лидер etcd, до начала замены выполняется передача лидерства (правило ниже) | `DELETED` после полной замены и полного восстановления ([../08-operability.md](../08-operability.md) §1); новый узел проходит `ABSENT` → `VALID` → `APPLIED` (отпечаток совпал после полного восстановления); при кандидате-лидере — передача лидерства и завершение тика без замены, замену бывшего лидера ведёт новый держатель `/etcd/leader` на следующем тике по факту |
| `DELETED` | Ключи ноды удалены в точках A4 (`keepTombstone:false`), A6 и `CleanupOrphanKeysAsync` | Удалить `/workers/api_tls/servers/etcdnode/<name>` в той же точке ([A](a-membership.md) A4/A6, [../00-etcd-contract.md](../00-etcd-contract.md) §2); при tombstone `REMOVING` (`keepTombstone:true`) серт не удаляется (§4) | Конечное состояние |

### Кандидат на ротацию — текущий лидер etcd

- Отбор кандидатов на ротацию идёт по `CreatedRevision` (`Kv.ModRevision`
  записи `/etcd/nodes/used/<name>`). Если отобранный кандидат — текущий лидер
  etcd (`LeaderMemberId` равен member id кандидата), лидер до начала замены
  выполняет move-leader etcd по образцу
  [d-seed-lifecycle.md](d-seed-lifecycle.md) §2 `TRANSFERRING_LEADER`: цель —
  детерминированный минимальный `CreatedRevision` среди здоровых голосующих
  managed-узлов (`state=RUNNING`, не learner, отвечает `/v3/maintenance/status`),
  отличных от текущего лидера; без отдельного предпочтения узлам с совпадающим
  отпечатком.
- При успешной передаче текущий тик завершается без `cert-rotation/start` и без
  замены; замену бывшего лидера выполняет новый держатель `/etcd/leader` на
  следующем тике по факту ключей (потеря лидерства прерывает текущее действие
  cancellation-гвардом, §1).
- При отсутствии здорового адресата или неудаче move-leader замена не
  начинается, `cert-rotation/start` не пишется, повтор на следующем тике;
  гвард «лидер не заменяется» в [a-membership.md](a-membership.md) A2/A3/A4
  сохраняется без изменений.

### Связь с процессами A, B и I

- Ротация при `CERT_MISMATCH` — полная замена managed-члена A3/A5/A6
  ([a-membership.md](a-membership.md)) с наблюдением B1 и сносом осиротевших
  docker-объектов B3 ([b-node-supervisor.md](b-node-supervisor.md)); новый тип
  мутации, статус-ключей, клеймов и бюджетов не вводится.
- Takeover начатой замены ведут A2/A5 ([a-membership.md](a-membership.md)) по
  факту `state=REMOVING`/`PROVISIONING`, `/etcd/nodes/used/<name>`, member list
  и docker-объектов ([../00-etcd-contract.md](../00-etcd-contract.md) §2).
- Приоритет (1)→(2)→(3), сериализация по типу `etcdnode` и признак полного
  восстановления (5 условий) — [../08-operability.md](../08-operability.md) §1;
  бюджет процесса I — [i-worker-reconcile.md](i-worker-reconcile.md) §3.

## 3. Выпуск до контейнера, старт агента и переключение серта

- В точке создания managed-узла (A5: недобор / полная замена,
  [a-membership.md](a-membership.md) A5) лидер сначала выпускает ключ
  `/workers/api_tls/servers/etcdnode/<expected name>` и только после успешной
  записи создаёт контейнер. Ошибка выпуска (`ISSUE_FAILED`) блокирует создание
  контейнера и повторяется на следующем тике; параметры выпуска —
  [../00-etcd-contract.md](../00-etcd-contract.md) §1.
- Источник серверного серта по роли — [../07-api.md](../07-api.md) §3 и
  [../01-agent.md](../01-agent.md) §4: постоянный серт `managed` — только
  `/workers/api_tls/servers/etcdnode/<ETCDNODE_NODE_NAME>` из локального etcd,
  без фоллбэка на общий серт и без env-фоллбэка; `seed` / `external` —
  `/workers/api_tls/etcdnode`. До переключения на постоянный серт — временный
  серт из env ([../07-api.md](../07-api.md) §3,
  [../10-etcd-auth.md](../10-etcd-auth.md) §5).
- Запрещено подменять постоянный серт managed-узла общим сертом или
  env-материалом: постоянный серт читается только из локального etcd после
  promote и ожидания полной готовности, агент переключается на него для всех
  запросов и только тогда забывает env-серт ([../01-agent.md](../01-agent.md) §4);
  при отсутствии, непарсируемости или невалидности ключа узла постоянный серт
  не применяется ([a-membership.md](a-membership.md) A3/A5).
- Публикация отпечатка поднимаемого на Kestrel серта в `/etcd/api/<id>` и
   отдача через `GET /api/discovery/nodes` сохраняются без изменений
   ([../07-api.md](../07-api.md) §3); для managed — только после переключения
   на постоянный серт ([../01-agent.md](../01-agent.md) §4).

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
- Повторы move-leader при отсутствии здорового адресата или transient-отказе
  не меняют ключи и не начинают замену (`cert-rotation/start` не пишется);
  приоритет в цикле лидера — [../08-operability.md](../08-operability.md) §1.
  Новых статус-ключей, клеймов, бюджетов, фаз `/etcd/work` и ручных
  runbook-команд нет (используются только существующие `cert-rotation/start`,
  `replacing`, `done`); гвард «лидер не заменяется» в
  [a-membership.md](a-membership.md) A2/A3/A4 сохраняется без изменений.

## 5. Итог этапа 2

- Все состояния и переходы, удаление, приоритет и признак полного восстановления —
  §2 (полная таблица значений — [enums.md](enums.md) §14); идемпотентность —
  §4.
- Исключение `etcdnode` из процесса K — [enums.md](enums.md) §13,
  [../07-api.md](../07-api.md) §2.
