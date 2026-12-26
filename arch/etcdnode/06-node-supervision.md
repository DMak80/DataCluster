# EtcdNode: надзор managed-узлов

Уровень 3. Функция «надзор»: наблюдение живости узлов и снос осиротевших
объектов. Полную замену managed-члена ведёт
[05-membership.md](05-membership.md) §4. Полный автомат надзора —
[B. NodeSupervisor](processes/b-node-supervisor.md); модель —
[04-placement.md](04-placement.md); состояния —
[processes/enums.md](processes/enums.md).

Надзор — не самостоятельный цикл: он исполняется в тике доводки состава под
единым лидер-клеймом `/etcd/leader`, до и после `MembershipProcess`
([08-operability.md](08-operability.md) §1): наблюдение — до
`MembershipProcess`, orphan-cleanup — после него.

## 1. Наблюдение

- **Health-проба** каждой клиентской грани (`/v3/maintenance/status` по
   `http://<name>:2379` из контейнера агента; не чаще `HealthIntervalSec`; формат — [04-placement.md](04-placement.md) §2.1). Проба — исполненная
  итерация наблюдения: между узлами отмечается прогресс цикла (серия
  таймаутящихся проб не должна выглядеть зависанием).
- Health-проба (`/v3/maintenance/status`) идёт без аутентификации
  ([10-etcd-auth.md](10-etcd-auth.md) §2); чтение member list — с кредами
  `root`.
- **Проблема** фиксируется по факту `unstarted`-члена ИЛИ молчания грани;
  метка ПЕРВОГО наблюдения запоминается и сбрасывается успешной пробой.
  Гейт пробы закрыт (проба была недавно) — факта нет, метка не ставится.
- **Молчание** дольше `NodeDeadSec` → `state=UNREACHABLE`; успешная проба
  возвращает `UNREACHABLE` → `RUNNING`. Пороги/циклы надзора
  (`NodeDeadSec`, `HealthIntervalSec`) — из `/settings/etcdnode/thresholds`
  (env-фоллбек; контракт — [00-etcd-contract.md](00-etcd-contract.md) §5);
  live-применение — [01-agent.md](01-agent.md) §3; новые значения
  валидируются теми же fail-fast проверками. Деструктивных действий по факту «не
  отвечает» нет (S7: флап ≠ смерть) — материал для авто-замены собирается
  комбинацией свидетельств ([05-membership.md](05-membership.md) §4).
- **Слепая инспекция** (`!inspect.IsSuccess`, хост молчит) — факта нет, замена
  не запускается, тик Failed без действий; слепая health-проба — факта нет.
- Наблюдение отдаёт факт `ManagedDeadFact` (член, `ProblemSinceUnix`,
  `DockerInspectionSucceeded`, `ContainerNotRunning`,
  `EnvironmentMissing = ContainerNotRunning` — только диагностика) — вход
  `DetectDeadReplacement` ([05-membership.md](05-membership.md) §4):
  `ProblemSinceUnix is { } since && DockerInspectionSucceeded &&
  (ContainerNotRunning || nowUnix - since >= nodeDeadSec) &&
  leaderId is { } leader && member.Id != leader`.

## 2. Полная замена managed-члена

Одна структурная операция за тик; ведёт `MembershipProcess`
([05-membership.md](05-membership.md) §4, [A](processes/a-membership.md) A3/A5):

- Положительный docker-факт остановлен/отсутствует (`ContainerNotRunning`,
  `DockerInspectionSucceeded=true`) для не-лидера при известном лидере и
  здоровом кворуме — немедленно, без ожидания `NodeDeadSec` → `member remove`
  старого члена → удалить старый контейнер и
   атрибутированные тома → tombstone `REMOVING` старого `<n>` → следующий тик:
   новый learner с новым member-ID и новым случайным `<n>`/`<name>` → новый контейнер и новые
   data/snapshots-тома → health/пароль/catch-up/promote → `RUNNING`.
   Полная замена не «воскрешает» старый member-ID/тома; ключи старого `<n>`
   сохраняются до успешного нового члена ([05-membership.md](05-membership.md) §5).
- Seed/external полной замене не подлежат: их подъём — владелец
  ([05-membership.md](05-membership.md) §5 — external не участвуют в
  доводке; таблица §5 ниже).

## 3. Снос осиротевших объектов (orphan-cleanup)

Перечисление кандидатов (`ListNodeObjectsAsync`) отбирает контейнеры/сервисы
с префиксом `etcd-node-<i>-` и label `etcdnode=member`, а тома — с тем же
префиксом и суффиксами `-data`/`-snapshots`, где `<i>` — эффективный
installation ID ([04-placement.md](04-placement.md) §2.1). Объекты с другим
`<i>` в перечисление не попадают и не удаляются. Из полученных имён
разбирается `<n>`; по правилу
B3 ([processes/b-node-supervisor.md](processes/b-node-supervisor.md) B3) объект
считается сиротой, если его `<n>`/полное имя отсутствует в **свежем member list**
(`ManagedMember.Name`, перечитанном на момент решения). Реестр
`/etcd/nodes/used/` **НЕ** защищает сироты — он отражает только текущие
выданные имена и не заменяет member list ([00-etcd-contract.md](00-etcd-contract.md) §1).
Остановленные/неактивные managed-контейнеры (и сервисы без running-таска), а
также осиротевшие тома с меткой `etcdnode=member`, удаляются по полному имени
через `driver.RemoveNodeAsync(fullName, removeVolume: true, ct)` вместе с
атрибутированными volume'ами (`-data`, `-snapshots`), включая snapshots-only
сироту; чужие и неатрибутированные тома не трогаются. Это штатный путь возврата
хоста после полной замены: осиротевший data-dir удалённого члена etcd сам
отверг бы на старте.

При `CleanupOrphanKeysAsync` ([05-membership.md](05-membership.md) §5,
[processes/a-membership.md](processes/a-membership.md) A6) ключи
`/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` защищают
**только активные/запущенные** docker-объекты (Plain: running-контейнеры;
Swarm: running-таски); stopped/exited-контейнеры, сервисы без running-таска и
одни тома не защищают ключи.

Состав и объекты перечитываются НА МОМЕНТ решения (снимок начала тика
устаревает: свежеподнятый узел того же тика иначе сносился бы как сирота —
bootstrap-дедлок кворума); нечитаемый состав — мусорщик молчит (снос без
факта небезопасен). Journal-фаза `orphan-cleanup`.

## 4. Инварианты

- **Одна структурная операция за тик**; отдельного шага надзора по подъёму
  контейнера нет; слепая docker-инспекция — Failed-тик без действий.
- Объекты с `<i>`, отличным от эффективного installation ID, в перечисление
  кандидатов не попадают и orphan-cleanup не удаляются.
- Тома живого члена неприкосновенны; тома умершего/выведенного удаляются
  при достоверной атрибуции; чужие и неатрибутированные не трогаются.
- Надзор не меняет состав сам: вывод/добавление членов и полную замену ведёт
  `MembershipProcess` ([05-membership.md](05-membership.md)).
- Остановленный managed-контейнер — предмет полной замены члена; seed/external
  вне замены (§5).

## 5. Останов и подъём

| Тип контейнера | Docker `restart` | Кто поднимает после останова | `/api/etcd/stop` |
|---|---|---|---|
| managed `<name>` | не ставится | лидер: полная замена члена через `MembershipProcess` (новый контейнер/тома) | да; после останова — полная замена |
| seed `etcd-seed` | не ставится | стартовая панель (владелец seed'а); после штатного self-stop — никто | да; останов терминальный |
| external `etcd1/2/3` | не ставится | поставка/оператор | да; останов терминальный |
| управляемый сервис (`adminpanel`) | `unless-stopped` (без изменений) | docker | не применимо |

Правила:

- `POST /api/etcd/stop` — только остановка; подъёма в операции нет;
- для managed после останова лидер выполняет полную замену
  контейнера/томов/члена через `MembershipProcess` (в т.ч. применение нового
  серверного серта);
- для seed/external подъём делает владелец; канон не обещает
  автоматического подъёма;
- управляемый сервис — политика не меняется (строка таблицы);
- supervisord `autorestart=true` внутри работающего контейнера — не
  docker-политика контейнера; он не поднимает остановленный контейнер;
- состояния останова — [processes/enums.md](processes/enums.md) §8,
  переходы — [processes/h-node-stop.md](processes/h-node-stop.md) §2;
  операция — [07-api.md](07-api.md) §2.
