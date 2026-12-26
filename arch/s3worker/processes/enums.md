# Перечисления S3Worker

Уровень 4. Единственные таблицы всех значений ограниченных перечислений,
которые использует воркер. Контракт ключей домена и жизненный цикл —
[жизненный цикл кластера](../02-cluster-lifecycle.md); процессы —
[A](a-provisioning.md), [B](b-deprovisioning.md), [C](c-node-supervisor.md),
[D](d-add-node.md), [E](e-remove-node.md), [F](f-sync-probe.md),
[G](g-mesh-governance.md), [H](h-credentials-rotator.md).

Статусы наблюдения `connectivity`/`sync` и статусы воркера
`ACTIVE`/`STALE`/`UNREACHABLE` здесь НЕ дублируются: их единственные места —
`arch/s3-clusters/03-observation-statuses.md` и
`arch/etcdnode/processes/enums.md` §10–§12 (именами файлов в тексте без
ссылок). Все записи, чтения и удаления перечисленных ниже ключей воркер
выполняет через `POST /api/s3worker/settings`,
`POST /api/s3worker/settings/read` и `POST /api/s3worker/settings/delete`
EtcdNode ([жизненный цикл кластера](../02-cluster-lifecycle.md)); прямого
etcd-клиента у воркера нет.

## 1. Состояние инстанса (`/s3/clusters/<C>/nodes/<I>/state`)

| Значение | Что означает | Кто пишет | Выходы |
|---|---|---|---|
| `NOT_INITIALIZED` | Панель через прикладной API воркера заявила создание кластера или добавление инстанса: декларация `nodes/<I>` записана, резолв placement и docker-мутации ещё не начаты | S3Worker по заявке панели (`POST /api/s3worker/settings`) | `PROVISIONING` — [A](a-provisioning.md) либо [D](d-add-node.md) |
| `PROVISIONING` | Воркер резолвит размещение и закрепление DNS-имени, создаёт или пересоздаёт volume `s3w-<C>-<I>-data` и контейнер `s3w-<C>-<I>` образа `owns3:dev` (`OWNS3_DATA_DIR=/data`) в единой сети `/settings/docker/network`; health-грань `:9000` ещё не отвечает либо ответ ещё не проверен | воркер (`POST /api/s3worker/settings`, запись до docker-мутации) | `RUNNING` — по зрячей health-пробе [C](c-node-supervisor.md) / [D](d-add-node.md) / [H](h-credentials-rotator.md); `TO_REMOVE` — маркер вывода панели |
| `RUNNING` | Контейнер жив, health-грань отвечает по DNS-имени инстанса в `/settings/docker/network`; инстанс участвует в активной ветке (сбор `usage`, доводка mesh, зонд) | воркер (только по зрячей health-пробе) | `UNREACHABLE` — молчание дольше `NodeDeadSec`; `TO_REMOVE` — маркер панели, затем `REMOVING` — [E](e-remove-node.md) |
| `UNREACHABLE` | Инстанс молчит дольше `NodeDeadSec` при зрячей пробе (docker-факт прочитан, health-грань отвечает отказом); volume сохранён, деструктива нет — флап не равен смерти | воркер | `RUNNING` — возврат health-пробы; `PROVISIONING` — пересоздание по положительному docker-факту [C](c-node-supervisor.md) |
| `REMOVING` | Идёт демонтаж инстанса (гварды [E](e-remove-node.md) пройдены): контейнер и volume данных удаляются, one-way к удалению ключей инстанса | воркер | ключи `nodes/<I>/…` физически удаляются через `POST /api/s3worker/settings/delete` — [E](e-remove-node.md) |
| `TO_REMOVE` | Маркер панели на вывод инстанса; one-way: инстанс выведен из активной ветки и ожидает демонтажа | S3Worker по заявке панели (`POST /api/s3worker/settings`) | `REMOVING` — [E](e-remove-node.md) |

`RUNNING` ставится только по зрячей health-пробе (docker-факт прочитан);
`PROVISIONING`/`TO_REMOVE`/`REMOVING`/`NOT_INITIALIZED` чужих процессов надзор
не пересоздаёт ([C](c-node-supervisor.md)).

## 2. Состояние кластера (`/s3/clusters/<C>/config.state`)

| Значение | Что означает | Процесс |
|---|---|---|
| отсутствует | Active-кластер: декларация выполнена, `config` записан каноническим JSON без поля `state`, воркер ведёт надзор и Active-ветку | [C](c-node-supervisor.md), [D](d-add-node.md), [E](e-remove-node.md), [G](g-mesh-governance.md), [F](f-sync-probe.md), [H](h-credentials-rotator.md) |
| `NOT_INITIALIZED` (заявка создания) | Заявка панели на создание кластера (запись через `POST /api/s3worker/settings`) | [A](a-provisioning.md) |
| `TO_REMOVE` (заявка демонтажа) | Заявка панели на полный демонтаж кластера | [B](b-deprovisioning.md) |
| незнакомое значение | Толерантно трактуется как Active-ветка с сохранением raw-строки `state` (система развивается) | Active-ветка |

Битый или отсутствующий `config` — тик кластера пропускается с логом
(классификация тика — [08-operability.md](../08-operability.md) §1).

## 3. Журнал фаз (`/s3worker/work/<C>.op`)

| `op` | Процесс | Что фиксирует |
|---|---|---|
| `provision` | [A](a-provisioning.md) | фазы создания кластера P0–P5 |
| `deprovision` | [B](b-deprovisioning.md) | шаги полного демонтажа X0–X3 |
| `supervise` | [C](c-node-supervisor.md) | надзор, стационарный трек молчания `first_seen` и warning-и тика |
| `add-node` | [D](d-add-node.md) | добавление инстанса D0–D7 |
| `remove-node` | [E](e-remove-node.md) | вывод инстанса E0–E6 |
| `mesh-governance` | [G](g-mesh-governance.md) | deny-доведение и сверка target-записей |
| `sync-probe` | [F](f-sync-probe.md) | периодический и внеплановый зонд |
| `rotate-secrets` | [H](h-credentials-rotator.md) | однократный перевыпуск кредов и rolling-пересоздание |

Формат записи журнала `{"op","phase","updated_unix","instance","last_error"?}`
задан в `arch/s3-clusters/08-coordination.md` §1 (именем файла в тексте без
ссылки). Набор `phase` свой у каждого процесса и описан в его документе:
waiting-* (InProgress — следующий тик), phase-маркеры возобновляемости,
`done`, `rejected`, `aborted-state-changed`, `invalid-secrets`,
`recreated-*`, `rotated-*`. Фазы отказа несут `last_error` (диагностика;
значения секретов в неё не попадают). Waiting-фазы не затирают маркер начатой
мутации — журнал читается процессами как носитель возобновляемости
([H](h-credentials-rotator.md)).
