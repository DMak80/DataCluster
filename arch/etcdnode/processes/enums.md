# Перечисления EtcdNode

Уровень 4. Таблицы всех значений ограниченных наборов, которые использует
агент EtcdNode. Формат ключей и контракт — [00-etcd-contract.md](../00-etcd-contract.md);
процессы — [A](a-membership.md), [B](b-node-supervisor.md),
[C](c-snapshot-export.md), [D](d-seed-lifecycle.md).

## 1. Состояние managed-узла (`/etcd/nodes/<k>/state`)

| Значение | Что означает | Кто пишет | Выходы |
|---|---|---|---|
| `NOT_INITIALIZED` | Лист узла создан до member-add; узел ещё не заявлен членом | агент-лидер (подготовка add) | `PROVISIONING` — [A](a-membership.md) |
| `PROVISIONING` | Член добавлен (learner), контейнер создаётся/пересоздаётся; promote ещё не прошёл | агент-лидер | `RUNNING` — promote + подтверждённый подъём [A](a-membership.md)/[B](b-node-supervisor.md) |
| `RUNNING` | Член voting, health-проба клиентской грани отвечает | агент-лидер | `UNREACHABLE` — молчание дольше `NodeDeadSec` или член unstarted [B](b-node-supervisor.md); вывод — [A](a-membership.md) |
| `UNREACHABLE` | Узел молчит/unstarted дольше `NodeDeadSec`; деструктива нет | агент-лидер | `RUNNING` — возврат пробы [B](b-node-supervisor.md); вывод при авто-замене — [A](a-membership.md) |
| `REMOVING` | Идёт вывод узла (перебор/замена) | агент-лидер | листы `nodes/<k>/*` удаляются — [A](a-membership.md) |

Состояния `TO_REMOVE` у домена НЕТ: вывод инициируется только декларацией
(перебор) или авто-заменой, маркера панели на узле не существует.
`UNREACHABLE` не влечёт пересоздания само по себе — материал авто-замены
собирается комбинацией свидетельств надзора и порога `NodeDeadSec`
([06-node-supervision.md](../06-node-supervision.md) §1).

## 2. Декларация состава (`/etcd/config`)

| Значение | Что означает | Процесс |
|---|---|---|
| отсутствует / битая | N=0: только наблюдение (external-контур, стенд) | [B](b-node-supervisor.md) |
| `nodes`: 0 | managed-узлов нет; состав контура — только external | [B](b-node-supervisor.md) |
| `nodes`: 1..7 | доводка managed-состава до N; итог external + N ≥ 3 (гвард приёма, [07-api.md](../07-api.md) §2) | [A](a-membership.md) |

## 3. Классификация членов контура

| Класс | Признак | Поведение агента-лидера |
|---|---|---|
| `managed` | peer-URL совпадает с паттерном `http://etcd-node-<k>:2380` | создаётся, пересоздаётся, выводится, заменяется — [A](a-membership.md)/[B](b-node-supervisor.md) |
| `external` | любая другая форма peer-URL (seed `http://etcd-seed:2380`, стендовые `etcdN`) | только наблюдается; в доводке не участвует; панель показывает отдельно; автоматически не выводится (seed выводит себя сам по [D](d-seed-lifecycle.md)) |

## 4. Журнал фаз (`/etcd/work`, поле `op`)

| `op` | Процесс |
|---|---|
| `membership` | [A](a-membership.md) (все структурные фазы) и [B](b-node-supervisor.md) (фаза `orphan-cleanup`) |

Набор `phase`: `add-learner` (секция portalloc + member add), `promoting`
(promote learner), `removing` (вывод перебора), `replacing` (авто-замена),
`cleanup-orphans` (чистка осиротевших ключей/portalloc), `orphan-cleanup`
(снос осиротевших docker-объектов), `done`. Фаза — маркер возобновляемости:
takeover продолжает её по фактам (member в списке? learner voting? контейнер
жив?), а не по журналу вслепую. Фазы отказа несут `last_error`.

Статус DR-выгрузки слепков (`OK`/`FAILED`) — ключ `/etcd/snapshots`
([00-etcd-contract.md](../00-etcd-contract.md) §3) — к перечислениям
журнала не относится.

## 5. Роль узла (`ETCDNODE_ROLE`)

| Значение | Что означает | Поведение |
|---|---|---|
| `managed` | managed-узел `etcd-node-<k>` (создан/пересоздан агентом-лидером) | полный агент; входит в managed-состав; пересоздаётся надзором, выводится доводкой; автоматический вывод seed к нему не применяется |
| `seed` | seed-узел `etcd-seed` (external-член, `--initial-cluster-state=new`) | полный агент; после выполнения условия вывода передаёт лидерство etcd (если лидер), вызывает `member remove` для себя и останавливает свой контейнер — [D](d-seed-lifecycle.md); до этого остаётся участником |
| `external` | внешний узел (стендовые `etcd1/2/3`) | полный агент (API, слепки, участие в выборах лидера агента); автоматически не выводится; при `N=0` — режим наблюдения, managed-узлы не создаются |
