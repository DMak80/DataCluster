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
  `http://etcd-node-<k>:2379` из контейнера агента; не чаще `HealthIntervalSec`). Проба — исполненная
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
  атрибутированные тома → tombstone `REMOVING` старого `k` → следующий тик:
  новый learner с новым member-ID и `newK > oldK` → новый контейнер и новые
  data/snapshots-тома → health/пароль/catch-up/promote → `RUNNING`.
  Полная замена не «воскрешает» старый member-ID/тома; ключи старого `k`
  сохраняются до следующего добавления ([05-membership.md](05-membership.md) §5).
- Seed/external полной замене не подлежат: их подъём — владелец
  ([05-membership.md](05-membership.md) §5 — external не участвуют в
  доводке; таблица §5 ниже).

## 3. Снос осиротевших объектов (orphan-cleanup)

Объекты `etcd-node-*` (label `etcdnode`), чей номер НЕ имеет члена в
составе, сносятся вместе с volume'ами (`-data`, `-snapshots`) только при
достоверной принадлежности умершему/выведенному контейнеру (по метке
`etcdnode=member` и кандидатам имени); чужие и неатрибутированные тома не
трогаются. Это штатный путь возврата хоста после полной замены: осиротевший
data-dir удалённого члена etcd сам отверг бы на старте.

Состав и объекты перечитываются НА МОМЕНТ решения (снимок начала тика
устаревает: свежеподнятый узел того же тика иначе сносился бы как сирота —
bootstrap-дедлок кворума); нечитаемый состав — мусорщик молчит (снос без
факта небезопасен). Journal-фаза `orphan-cleanup`.

## 4. Инварианты

- **Одна структурная операция за тик**; отдельного шага надзора по подъёму
  контейнера нет; слепая docker-инспекция — Failed-тик без действий.
- Тома живого члена неприкосновенны; тома умершего/выведенного удаляются
  при достоверной атрибуции; чужие и неатрибутированные не трогаются.
- Надзор не меняет состав сам: вывод/добавление членов и полную замену ведёт
  `MembershipProcess` ([05-membership.md](05-membership.md)).
- Остановленный managed-контейнер — предмет полной замены члена; seed/external
  вне замены (§5).

## 5. Останов и подъём

| Тип контейнера | Docker `restart` | Кто поднимает после останова | `/api/etcd/stop` |
|---|---|---|---|
| managed `etcd-node-<k>` | не ставится | лидер: полная замена члена через `MembershipProcess` (новый контейнер/тома) | да; после останова — полная замена |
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
