# Перечисления S3Worker

Уровень 4. Единственные таблицы всех значений ограниченных перечислений,
которые использует воркер. Контракт ключей домена и жизненный цикл —
[жизненный цикл кластера](../02-cluster-lifecycle.md); процессы —
[A](a-provisioning.md), [B](b-deprovisioning.md), [C](c-node-supervisor.md),
[D](d-add-node.md), [E](e-remove-node.md), [F](f-sync-probe.md),
[G](g-mesh-governance.md), [H](h-credentials-rotator.md),
[I](i-worker-startup.md), [J](j-worker-leader-election.md).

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

## 4. Состояния старта воркера

Полная таблица состояний процесса старта и получения серверного серта; все
условия, действия и переходы — [I](i-worker-startup.md) §2.

| Значение | Что означает | Переход |
|---|---|---|
| `LOAD_CLIENT_ENV` | Разбор env клиентского серта `S3WORKER_API__TLS__CLIENT_*`, спец-пары `S3W_ETCD_BACKUP_*` и `S3Worker:Api:{Instance,AdvertiseUrl,EtcdNodes}`, проверка полноты и парсинга PEM; закрытые ключи не логируются | `DISCOVER_ETCD` — полная валидная конфигурация; fail-fast без сетевых вызовов и подъёма грани при отсутствии/битости PEM или полупаре `S3W_ETCD_BACKUP_*` |
| `DISCOVER_ETCD` | Выполняется `GET /api/discovery/nodes` по стартовым URL `S3Worker:Api:EtcdNodes` (открытый метод) с ретраем 5 с и таймаутом одного запроса 30 с | `REQUEST_SERVER_CERT` — непустой список живых EtcdNode; повтор при 503, таймауте, сетевом отказе или пустом списке |
| `REQUEST_SERVER_CERT` | Отправляется `POST /api/s3worker/server-cert` с `{"instance":"<id>"}` по mTLS клиентским сертом CN `s3worker`; ожидаются четыре поля `cert_pem`, `key_pem`, `ca_pem`, `updated_unix`, PEM валидируется, закрытый ключ не логируется; коды и ретраи — по канону EtcdNode | `BIND_MTLS` — валидный ответ; повтор с перебором адресов discovery при отказе/503/таймауте; `FAILED` — 400 (отказ запроса) или невалидный материал серта |
| `BIND_MTLS` | Kestrel поднимается на `:8080` с полученным по-контейнерным серверным сертом, доверие входящих клиентских сертов по `ca_pem`; параметры грани, 401/403 и открытые пути — по `arch/s3worker/07-api.md` §2 (именем файла в тексте без ссылки) | `READY` — bind и валидация цепочки прошли; fail-fast при ошибке bind/загрузки серта |
| `READY` | mTLS-грань слушает `:8080`, запускаются циклы координации [J](j-worker-leader-election.md); отказ канала 3 после `READY` не роняет грань и не возвращает процесс к discovery | terminal `READY` на время жизни контейнера; `/healthz` отражает доступность канала 3 |
| `FAILED` | Терминальное состояние отказа старта: fail-fast до подъёма `:8080` и любых сетевых вызовов после разбора env; причины — невалидный/неполный PEM клиентского серта или серверного серта в ответе, полупара `S3W_ETCD_BACKUP_*`, отказ `POST /api/s3worker/server-cert` с кодом 400, ошибка bind/загрузки серта; сообщение об ошибке не содержит PEM и закрытых ключей | terminal `FAILED`: контейнер не поднимает `:8080` и перезапускается выравниванием EtcdNode ([I](i-worker-startup.md) §2–§3) |

## 5. Состояния выбора лидерства воркера

Полная таблица состояний гонки за `/s3worker/leader` (обычный ключ без lease,
TTL 15 с по `since_unix` через `POST /api/s3worker/settings`); все условия,
переходы и граничные случаи — [J](j-worker-leader-election.md) §2.

| Значение | Что означает | Переход |
|---|---|---|
| `CANDIDATE` | Воркер в `READY`, но ключ не удерживается; на каждом тике 5 с читает `/s3worker/leader` через `POST /api/s3worker/settings/read`, в heartbeat `leader_claim=false` | `CLAIM_READ` |
| `CLAIM_READ` | Прочитан ответ по `/s3worker/leader`; владение оценивается по `now - since_unix > 15` (строго) и `instance` | `CLAIM_ACQUIRE` — ключа нет или TTL истёк; `CLAIM_RENEW` — свой свежий ключ; `CLAIM_LOST` — чужой свежий ключ; `CLAIM_STALE` — отказ канала 3 |
| `CLAIM_ACQUIRE` | Свободный ключ захватывается записью `{"instance","since_unix"}` через `POST /api/s3worker/settings` после повторной сверки непосредственно перед записью | `CLAIM_RENEW` — запись подтверждена; `CLAIM_LOST` — проигрыш гонки; `CLAIM_STALE` — отказ канала 3 |
| `CLAIM_RENEW` | Своё владение подтверждено; продление свежим `since_unix` на каждом тике 5 с, повторная сверка перед каждым действием singleton-процесса и перед продлением, `leader_claim=true` в heartbeat только при удержании | `CLAIM_RENEW` — подтверждено; `CLAIM_LOST` — ключ исчез/перезаписан/сверка не прошла; `CLAIM_STALE` — потеря связи с каналом 3 |
| `CLAIM_LOST` | Владение чужое или проиграна гонка; `leader_claim=false` в heartbeat, singleton-действия и запись ключа не выполняются | `CANDIDATE` — следующий тик 5 с |
| `CLAIM_STALE` | Владение не подтверждено из-за отказа/503/таймаута канала 3 (в т. ч. при потере связи во время удержания); `leader_claim=false`, singleton-действия приостановлены, чужой ключ не перезаписывается, свой не продлевается вслепую | `CLAIM_READ` — после восстановления связи с каналом 3 |
