# C. NodeSupervisor (надзор)

Уровень 4. Постоянный надзор инстансов Active-кластера: пересоздание
снесённых контейнеров, реакция на молчание, конвергенция лимитов, сбор
`usage`, восстановление адресов. Родитель —
[жизненный цикл кластера](../02-cluster-lifecycle.md) §4; модель размещения и
адресация — [размещение](../01-placement.md) §3–§4; секреты и PKI —
[безопасность](../04-security.md) §1–§3; замена масштабирования состава —
[масштабирование](../03-node-scaling.md), [D](d-add-node.md) и
[E](e-remove-node.md); полные таблицы состояний и переходов —
[enums.md](enums.md) §1–§2 (в этом файле таблицы не дублируются).

Транспорт домена — только секция `/api/s3worker/*` EtcdNode по mTLS с
клиентским сертом CN `s3worker` (пять операций: `POST /api/s3worker/settings`,
`POST /api/s3worker/settings/read`, `POST /api/s3worker/settings/delete`,
`POST /api/s3worker/heartbeat`, `POST /api/s3worker/server-cert` с
`{"instance":"<id>"}`). Надзор читает состояния, `resources`, `secrets`,
`placed_on` и portalloc через `POST /api/s3worker/settings/read` и пишет
`state`, `usage` и восстановленные записи portalloc через
`POST /api/s3worker/settings`; удаление ключей инстанса выполняет только
[E](e-remove-node.md) через `POST /api/s3worker/settings/delete`. Прямого
etcd-клиента у воркера нет.

## Правила надзора и переходы

Сверка декларации с фактом docker + health-проба платформенной грани по
DNS-имени инстанса `s3w-<C>-<I>:9000` в единой сети
`/settings/docker/network`. Journal — `op=supervise` со стационарной записью
трека молчания (`first_seen` по инстансам) и warning-ами тика.

- **Снесённый или остановленный контейнер** (положительное свидетельство
  инспекции: объекта нет либо он не `Running`) → пересоздание на том же хосте
  с env из текущих секретов и PKI ([04-security.md](../04-security.md) §3):
  `placed_on` фиксирован, volume `s3w-<C>-<I>-data` (`OWNS3_DATA_DIR=/data`)
  сохраняется — данные и targets/cursors репликации не теряются;
  запись `state=PROVISIONING` через `/api/s3worker/settings` до
  docker-мутации; в `RUNNING` переводит следующий цикл по health-пробе.
- **Расхождение лимитов** живого контейнера (inspect: NanoCpus/Memory) с
  `nodes/<I>/resources` → пересоздание с лимитами декларации (docker не меняет
  лимиты живого контейнера; `disk` — инфо, не сверяется); при исчерпанном
  бюджете тика — journal-warning «расхождение отложено».
- **Одно пересоздание за тик** по любой причине; следующий кандидат — после
  возврата предыдущего инстанса в `RUNNING`.
- **Нода молчит** дольше `NodeDeadSec` при зрячей пробе (docker-факт прочитан,
  health-грань отвечает отказом) → запись `state=UNREACHABLE` через
  `/api/s3worker/settings` **БЕЗ деструктива** (флап ≠ смерть); трек
  `first_seen` стартует/держится только по неуспешной пробе и снимается
  успешной; пересоздание по молчанию не выполняется — восстановит проба
  следующего тика либо положительный docker-факт.
- **Слепая инспекция** (docker-хост молчит) — ошибка тика; пересозданий
  вслепую нет, состояния инстансов не меняются.
- **Отсутствие/битость `secrets`-ключа** — диагностическая запись надзора с
  отложенным пересозданием (env не собрать; `TryRead` —
  [04-security.md](../04-security.md) §1); значения секретов в диагностику не
  попадают, тихая перегенерация запрещена.
- **Сбор `usage`** (гейт `HealthIntervalSec` по `updated_unix`; ошибка грани —
  warning, тик не фейлит) → запись ключа `nodes/<I>/usage` через
  `/api/s3worker/settings`: квота-наблюдение `resources.disk` и алерты панели
  (формат — `arch/s3-clusters/02-keys.md` §1, именем файла в тексте без ссылки).
- **Переход в `RUNNING`** — по успешной health-пробе для любого инстанса
  (включая оставленный чужим provisioning: надзор идёт в тике раньше
  add-node [D](d-add-node.md)); запись состояния — через
  `/api/s3worker/settings`.
- **Восстановление адреса** (лестница, до любых деструктивных действий):
  запись в `/s3worker/portalloc/<C>` → реконструкция из inspect живого
  контейнера (DNS-имя `s3w-<C>-<I>` и контейнерный порт `9000`) с
  закреплением put-if-absent под `/s3worker/locks/portalloc` → ошибка тика,
  если восстановить нечего. Закрепление DNS-привязки и логического S3-порта
  `9000` переживает пересоздание контейнера; публикаций на docker-хост нет,
  `endpoints` надзор не переписывает (это делают [A](a-provisioning.md),
  [D](d-add-node.md), [E](e-remove-node.md)).
- **Нетронутые состояния**: `TO_REMOVE`, `REMOVING`, `NOT_INITIALIZED`;
  `PROVISIONING` чужого процесса — не пересоздаётся и лимитами не сверяется
  (чужая ответственность), но health-проба и переход в `RUNNING` — работа
  надзора.

Итоговые переходы инстанса: `PROVISIONING` → `RUNNING` (зрячая health-проба);
`RUNNING` → `UNREACHABLE` (`NodeDeadSec`) → `RUNNING` (возврат пробы) либо
`PROVISIONING` (пересоздание по положительному docker-факту);
`RUNNING`/`UNREACHABLE` → `REMOVING` (по [E](e-remove-node.md) после маркера
`TO_REMOVE`). Данные инстанса надзор никогда не уничтожает.

## Транспорт и диагностика

Все чтения/записи надзора идут через `/api/s3worker/settings/read` и
`/api/s3worker/settings`; координационные отметки самого воркера — через
`POST /api/s3worker/heartbeat`, серверный серт его контейнера — через
`POST /api/s3worker/server-cert` с `{"instance":"<id>"}` (EtcdNode выдаёт
адреса и статусы воркеров панели по `GET /api/admin-panel/workers/{type}`).
Классификация тика и владение клэймом `<C>` —
[08-operability.md](../08-operability.md) §1; метрики и `/healthz` —
[08-operability.md](../08-operability.md) §4; риски потери доли и отказа хоста —
[08-operability.md](../08-operability.md) §6.
