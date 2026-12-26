# L. Фиксация динамического host-порта

Уровень 4. Write-once фиксация фактического host-порта контейнера сервиса,
если `ports/<i>/host` в декларации не задан. Контракт ключей —
[../00-etcd-contract.md](../00-etcd-contract.md) §6; сопровождение сервиса —
[e-services.md](e-services.md) §3–§7; определения состояний и действий —
[enums.md](enums.md) §15–§16.

## 1. Исполнитель и вход

Исполнитель — только лидер под `/etcd/leader`; процесс выполняется на каждом
тике `scanIntervalSec` внутри `ReconcileLoop` (исполнитель и тик —
[e-services.md](e-services.md) §1). Вход — валидная декларация с
отсутствующим `ports/<i>/host` (`Host is null`), docker-инспект контейнера
сервиса и запись через `SettingsStore.WriteMissingAsync`
(`TxnCompare.NotExists`). При `Host != null` фиксация не выполняется.

## 2. Состояния и переходы

| Состояние (определения — [enums.md](enums.md) §15) | Условие | Действие (определения — [enums.md](enums.md) §16) | Переход |
|---|---|---|---|
| NOT_APPLICABLE | Во всех портах декларации `Host != null` | None | PENDING_WRITE при появлении `Host is null` в декларации |
| PORT_UNAVAILABLE | Инспект после `create`/`start` не дал публикации с `ContainerPort == p.Container` и `HostPort > 0` (или инспект отказал) | RetryOnNextTick: лог «сервис, `host-port-inspect`, причина» без секретов; **в операции фиксации docker-мутаций нет** | На следующем тике `ServiceDecision.Decide` (при `Host is null` и `HostPort == 0`) даёт DRIFTED → `Replace` по [e-services.md](e-services.md) §4–§5; после пересоздания с `HostPort > 0` → PENDING_WRITE; NOT_APPLICABLE при появлении ключа в декларации |
| PENDING_WRITE | Есть `Host is null`, фактический `HostPort` из инспекта в `1..65535` | InspectAndWrite: запись `/settings/services/<name>/ports/<i>/host` транзакцией `NotExists` (`WriteMissingAsync`) | CAPTURED; ETCD_WRITE_FAILED при отказе etcd; PORT_UNAVAILABLE при отсутствии порта |
| CAPTURED | `NotExists`-запись завершилась успехом (`Succeeded == true` — вписано, либо `false` — ключ уже был); ключ существует, существующее значение не перезаписано | None; до подхвата ключа снапшотом `/settings/**` повтор InspectAndWrite идемпотентен | NOT_APPLICABLE после подхвата декларации; PENDING_WRITE при повторном тике с `Host is null` |
| ETCD_WRITE_FAILED | Отказ etcd при `NotExists`-записи | RetryOnNextTick: лог «сервис, `host-port-write`, причина» без секретов; **в операции фиксации docker-мутаций нет, контейнер НЕ пересоздаётся** | PENDING_WRITE на следующем тике |

## 3. Действия

Полный набор значений — [enums.md](enums.md) §16 (`None`,
`InspectAndWrite`, `RetryOnNextTick`), условия выбора — §2 настоящего
документа. Ни одно действие фиксации не выполняет `create`/`start`/`remove`
(решение о `Replace` при `HostPort == 0` принимается на следующем тике
правилом [e-services.md](e-services.md) §5, см. §2).

## 4. Инварианты

- Ключ `/settings/services/<name>/ports/<i>/host`, значение — десятичная
  строка фактического `HostPort`; write-once (`TxnCompare.NotExists`).
- При `Host != null` используется декларированный порт; запись не
  перезаписывает существующий ключ.
- Правило сверки опубликованных портов при `Host is null` (включая
  `HostPort == 0`) — [e-services.md](e-services.md) §5.
- При появлении записанного порта в декларации `Replace` использует его
  ([e-services.md](e-services.md) §4–§5).
- Потеря лидерства прерывает тик, новый лидер доигрывает по факту инспекта и
  etcd ([e-services.md](e-services.md) §6).

## 5. Ошибки и наблюдаемость

Лог без секретов (имя сервиса, операция, причина), повтор на следующем тике
`scanIntervalSec`; новых статус-ключей и бюджетов нет
([e-services.md](e-services.md) §7).
