# Перечисления EtcdNode

Уровень 4. Таблицы всех значений ограниченных наборов, которые использует
агент EtcdNode. Формат ключей и контракт — [00-etcd-contract.md](../00-etcd-contract.md);
процессы — [A](a-membership.md), [B](b-node-supervisor.md),
[C](c-snapshot-export.md), [D](d-seed-lifecycle.md), [E](e-services.md),
[G](g-etcd-auth.md), [H](h-node-stop.md), [I](i-worker-reconcile.md),
[J](j-worker-coordination.md), [K](k-worker-server-cert.md),
[L](l-etcdnode-server-cert.md) (сертификат узла `etcdnode`),
[L](l-dynamic-host-port.md) (динамический host-порт).

## 1. Состояние managed-узла (`/etcd/nodes/<n>/state`)

| Значение | Что означает | Кто пишет | Выходы |
|---|---|---|---|
| `NOT_INITIALIZED` | Лист узла создан по `<n>` до member-add и записано `/etcd/nodes/used/<name>`; узел ещё не заявлен членом | агент-лидер (подготовка add) | `PROVISIONING` — [A](a-membership.md) |
| `PROVISIONING` | Член добавлен (learner) с новым member-ID, создан НОВЫЙ контейнер и НОВЫЕ тома; до чтения постоянного серта из etcd агент не работает и никак не декларируется (доступен только `POST /api/etcd/password` на временном серте, [../01-agent.md](../01-agent.md) §4); доставка пароля не подтверждена (200), promote не прошёл или постоянный серт ещё не прочитан | агент-лидер | `RUNNING` — promote + полная готовность локального etcd + чтение постоянного серта и переключение на него + подтверждённый подъём [A](a-membership.md); `REMOVING` — откат [A](a-membership.md) A5 |
| `RUNNING` | Член voting (promote выполнен), агент прочитал постоянный серт из локального etcd, переключился на него и забыл env-серт, подтверждает auth etcd (`ETCD_AUTHENTICATED`) и пишет `/etcd/instances/<id>` ([05-membership.md](../05-membership.md) §2, [../01-agent.md](../01-agent.md) §4); health-проба клиентской грани отвечает | агент-лидер | `UNREACHABLE` — молчание дольше `NodeDeadSec` или член unstarted [B](b-node-supervisor.md); `REMOVING` — вывод/полная замена [A](a-membership.md) A3/A4 |
| `UNREACHABLE` | Узел молчит/unstarted дольше `NodeDeadSec`; деструктива нет | агент-лидер | `RUNNING` — возврат пробы [B](b-node-supervisor.md); `REMOVING` — полная замена [A](a-membership.md) A3 |
| `REMOVING` | Tombstone старого/неудавшегося `<n>`: идёт вывод узла (перебор/полная замена) или откат добавления; все три ключа (`state`, `placed_on`, `used`) сохраняются до успешного нового члена | агент-лидер | `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` удаляются при переборе (`keepTombstone:false`) сразу либо в A6 после успешного нового члена, если `<n>` нет в member list и нет активных/запущенных docker-объектов — [A](a-membership.md) A4/A6 |

Состояния `TO_REMOVE` у домена НЕТ: вывод инициируется только декларацией
(перебор) или авто-заменой, маркера панели на узле не существует.
`UNREACHABLE` само по себе не влечёт замены — решение по формуле
`DetectDeadReplacement` ([05-membership.md](../05-membership.md) §4,
[A](a-membership.md) A3) из фактов `DockerInspectionSucceeded`,
`ContainerNotRunning`, `ProblemSinceUnix` и порога `NodeDeadSec`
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
| `managed` | peer-URL совпадает со строгим паттерном `http://etcd-node-<i>-<n>:2380` (формат — [../04-placement.md](../04-placement.md) §2.1), `<i>` == эффективный installation ID и `<name>` есть в `/etcd/nodes/used/` (откуда `CreatedRevision`) | создаётся/заменяется/выводится с новым member-ID/`<n>`/`<name>`/контейнером/томами, старые не переиспользуются — [A](a-membership.md)/[B](b-node-supervisor.md) |
| `external` | любая другая форма peer-URL (seed `http://etcd-seed:2380`, стендовые `etcdN`) | только наблюдается; в доводке не участвует; панель показывает отдельно; автоматически не выводится (seed выводит себя сам по [D](d-seed-lifecycle.md)) |

## 4. Журнал фаз (`/etcd/work`, поле `op`)

| `op` | Процесс |
|---|---|
| `membership` | [A](a-membership.md) (все структурные фазы) и [B](b-node-supervisor.md) (фаза `orphan-cleanup`) |

Набор `phase`: `add-learner` (member add нового learner с новым member-ID и
новым случайным `<n>`/`<name>`, при отказе — tombstone `REMOVING`, ключи не удалять),
`promoting` (promote learner; transient — ретрай без удаления, откат — tombstone
`REMOVING`), `removing` (вывод перебора/откат: `keepTombstone:false` только
для перебора, иначе tombstone `REMOVING`), `replacing` (полная замена члена:
`member remove` → удаление старого контейнера/атрибутированных томов →
tombstone `REMOVING` → новый learner/новый `<n>`/`<name>`), `cleanup-orphans` (чистка
осиротевших ключей после успешного нового члена), `orphan-cleanup`
(снос осиротевших docker-объектов), `done`. Фаза — маркер возобновляемости:
takeover продолжает её по фактам (member в списке? learner voting? контейнер
жив?), а не по журналу вслепую. Фазы отказа несут `last_error`.

Статус DR-выгрузки слепков (`OK`/`FAILED`) — ключ `/etcd/snapshots`
([00-etcd-contract.md](../00-etcd-contract.md) §3) — к перечислениям
журнала не относится.

## 5. Роль узла (`ETCDNODE_ROLE`)

| Значение | Что означает | Поведение |
|---|---|---|
| `managed` | managed-узел `<name>` (создан/заменён агентом-лидером) | полный агент; входит в managed-состав; заменяется полностью доводкой (тот же `<name>` не поднимается), выводится доводкой; автоматический вывод seed к нему не применяется |
| `seed` | seed-узел `etcd-seed` (external-член, `--initial-cluster-state=new`) | полный агент; после подтверждённой auth etcd ([G](g-etcd-auth.md) §4); после выполнения условия вывода передаёт лидерство etcd (если лидер), вызывает `member remove` для себя и останавливает свой контейнер — [D](d-seed-lifecycle.md); до этого остаётся участником |
| `external` | внешний узел (стендовые `etcd1/2/3`) | полный агент (API, слепки, участие в выборах лидера агента); автоматически не выводится; при `N=0` — режим наблюдения, managed-узлы не создаются |

Docker-политика перезапуска контейнеров EtcdNode не ставится; подъём managed —
полная замена по [06-node-supervision.md](../06-node-supervision.md) §5 и
[05-membership.md](../05-membership.md) §2/§4.

## 6. Состояния g (аутентификация etcd и бутстрап seed)

| Значение | Что означает | Кто наблюдает/устанавливает | Переходы |
|---|---|---|---|
| `ETCD_STARTING` | старт агента, ожидание доступности локального etcd | агент каждого узла | см. [G](g-etcd-auth.md) §2 |
| `AUTH_PROBE` | проверка auth etcd range-запросом без кредов | агент каждого узла | см. [G](g-etcd-auth.md) §2 |
| `ETCD_AUTH_DISABLED` | etcd доступен, auth выключен; свежий seed — до получения пароля; non-seed — до повторной пробы, обнаружившей включённый auth | агент каждого узла | см. [G](g-etcd-auth.md) §2 |
| `ETCD_AUTH_ENABLED` | etcd доступен, auth включён, пароля в памяти нет | агент каждого узла | см. [G](g-etcd-auth.md) §2 |
| `ETCD_AUTH_VERIFYING` | пароль получен, идёт проверка аутентифицированным запросом | агент каждого узла | см. [G](g-etcd-auth.md) §2 |
| `ETCD_AUTHENTICATED` | креды приняты, штатная работа | агент каждого узла | см. [G](g-etcd-auth.md) §2 |
| `ETCD_AUTH_REJECTED` | etcd отверг сохранённый пароль; пароль задаётся один раз — смена только перезапуском (пароль в памяти стирается) | агент каждого узла | см. [G](g-etcd-auth.md) §2 |
| `MEMBER_CHECK` | seed читает member list ДО любых записей | seed-агент | см. [G](g-etcd-auth.md) §2 |
| `BOOTSTRAP_AUTH` | seed создаёт учётку `root`/роль `root` и включает auth | seed-агент | см. [G](g-etcd-auth.md) §2 |
| `BOOTSTRAP_WRITE` | seed пишет отсутствующие ключи после включения auth | seed-агент | см. [G](g-etcd-auth.md) §2 |
| `GRACEFUL_STOP` | seed не первичный: штатная остановка без записей | seed-агент | см. [G](g-etcd-auth.md) §2 |

## 7. Состояния доставки пароля

| Значение | Что означает | Где переходы |
|---|---|---|
| `PASSWORD_UNSET` | пароля в памяти нет | [G](g-etcd-auth.md) §3 |
| `PASSWORD_SENDING` | лидер отправил пароль, HTTP 200 ещё не получен | [G](g-etcd-auth.md) §3 |
| `PASSWORD_CONFIRMED` | доставка подтверждена: HTTP 200 на `POST /api/etcd/password` | [G](g-etcd-auth.md) §3 |
| `PASSWORD_REJECTED` | агент отверг пароль: 409/ошибка | [G](g-etcd-auth.md) §3 |

## 8. Состояния останова узла

| Значение | Что означает | Где переходы |
|---|---|---|
| `RUNNING` | контейнер работает | [H](h-node-stop.md) §2 |
| `STOP_REQUESTED` | запрос принят, 202 отдан | [H](h-node-stop.md) §2 |
| `STOPPING` | docker-stop выполняется | [H](h-node-stop.md) §2 |
| `STOPPED` | контейнер остановлен | [H](h-node-stop.md) §2 |
| `STOP_FAILED` | docker-stop не удался, повтор на следующем тике | [H](h-node-stop.md) §2 |

## 9. Тип воркера (`<type>`)

Единственная таблица всех зарегистрированных типов воркеров; ключ
`/workers/counts/<type>` и CN клиентского серта воркера —
[../00-etcd-contract.md](../00-etcd-contract.md) §1, §6.2.

| Значение | Что означает | Спецификация имплементера |
|---|---|---|
| `etcdnode` | Узел etcd-контура (контейнер `etcdNode` образа `datacluster/etcdnode:dev`: etcd + агент EtcdNode под supervisord); желаемое число хранится в `/etcd/config` (отображение `/workers/counts/etcdnode` → `/etcd/config`, отдельный ключ не пишется); managed-узлы создаются/заменяются полной заменой члена, Docker-политика перезапуска не ставится; координационные отметки формирует лидер EtcdNode из `/etcd/instances/<id>` и `/etcd/api/<id>` | [../11-workers.md](../11-workers.md) §4 |
| `s3worker` | Воркер переносимого домена s3-clusters (контейнер `s3worker-<n>` образа `datacluster/s3worker` с тегом `DC_IMAGE_TAG`, дефолт `:dev` при отсутствии env, `arch/etcdnode/processes/m-branch-image-tag.md` §1 именем файла в тексте без ссылки): Docker-доступ через `docker.sock`, единая сеть контура, API `:8080` без host-публикации, клиентский серт из env, серверный серт по `POST /api/s3worker/server-cert`, спец-пара `S3W_ETCD_BACKUP_*`; желаемое число — `/workers/counts/s3worker`; отметки пишет сам воркер через `POST /api/s3worker/heartbeat` | [../11-workers.md](../11-workers.md) §5 |

## 10. Статус воркера (`GET /api/admin-panel/workers/{type}`)

Единственная таблица всех значений статуса воркера. Источник давности — поле
`unix` координационной отметки `/workers/coordination/<type>/heartbeats/<instance>`
и часы агента (`now - unix`); пороги `activeSec` и `unreachableSec` —
[../00-etcd-contract.md](../00-etcd-contract.md) §5.
Переходы и вычисление — [J](j-worker-coordination.md) §2–§3.

| Значение | Условие | Смысл для панели |
|---|---|---|
| `ACTIVE` | Возраст отметки `≤ activeSec` | Воркер жив, адрес пригоден для обращений |
| `STALE` | `activeSec < возраст ≤ unreachableSec` | Адрес не гарантирован, нужна повторная проверка/перезапуск |
| `UNREACHABLE` | Отметки нет или возраст `> unreachableSec` | Обращаться нельзя |

## 11. Состояния выравнивания воркера

Полная таблица состояний процесса выравнивания по ветке «тип + количество»;
все переходы, условия и действия — [I](i-worker-reconcile.md) §2.

| Значение | Условие |
|---|---|
| `DESIRED_UNKNOWN` | Ключа желаемого числа нет, значение невалидно или etcd не читается; действий нет, решение по факту следующего тика |
| `IN_SYNC` | Фактическое число атрибутированных контейнеров типа равно желаемому и спецификация совпадает ([I](i-worker-reconcile.md) §2); действий нет |
| `START_ONE` | `actual < desired` либо расхождение спецификации ([I](i-worker-reconcile.md) §2): подъём или замена одного контейнера этого типа (`StartOneAsync`) |
| `STOP_ONE` | `actual > desired` (включая `desired = 0`): останов и удаление одного контейнера этого типа (`StopOneAsync`) |
| `FAILED` | Ошибка docker/etcd при выполнении действия: лог «тип, операция, причина» без секретов, повтор по факту следующего тика |

## 12. Состояния координации воркера

Полная таблица состояний общего координационного процесса; все переходы и
условия — [J](j-worker-coordination.md) §2.

| Значение | Условие |
|---|---|
| `HEARTBEAT_ACCEPTED` | Валидное тело heartbeat и отметка записана в etcd (для `s3worker` — обработчиком секции `s3worker`, для `etcdnode` — лидером EtcdNode в процессе J из lease-ключей) |
| `HEARTBEAT_REJECTED` | Невалидное тело или отказ etcd при записи отметки (400/503); повтор воркера |
| `LEADER_OBSERVED` | Среди отметок типа есть `ACTIVE` с `leader_claim=true` — наблюдаемый лидер типа определён по [../12-worker-coordination.md](../12-worker-coordination.md) §3 |
| `NO_LEADER` | Среди отметок типа нет `ACTIVE` с `leader_claim=true` |
| `STATUS_DERIVED` | Для каждого экземпляра вычислены `status` по §10 настоящего документа и `leader` по [../12-worker-coordination.md](../12-worker-coordination.md) §3 |

## 13. Состояния серверного серта воркера

Полная таблица состояний ключа `/workers/api_tls/servers/<type>/<instance>`; все
переходы и условия — [K](k-worker-server-cert.md) §2.
Область ACTION таблицы K — типы с сертом на тип (сейчас `s3worker`): для
`etcdnode` серт на тип не создаётся, `POST`/`GET .../workers/etcdnode/server-cert` → 404
([../07-api.md](../07-api.md) §2); серты managed-узлов `etcdnode` выпускает
процесс [L](l-etcdnode-server-cert.md).

| Значение | Условие |
|---|---|
| `NOT_GENERATED` | Ключа `/workers/api_tls/servers/<type>/<instance>` нет; при запросе воркера EtcdNode выпускает его сам атомарно (txn по отсутствию ключа по клиентскому URL лидера etcd), затем отдаёт серт, прочитанный из etcd и провалидированный; недоступность/ошибка etcd — 503, воркер повторяет |
| `CA_MISSING` | `client_ca_key_pem` ключа `/workers/api_tls/etcdnode` отсутствует или не парсится; генерация невозможна, 503 |
| `GENERATION_FAILED` | Ошибка выпуска или записи ключа; существующий ключ не меняется, 503 |
| `VALID` | Серт парсится, не истёк, CN/SAN = DNS-имя этого контейнера, EKU `serverAuth`, подпись совпадает с `client_ca_pem` |
| `INVALID` | Битый PEM, истёк, неверный EKU, чужой CA или CN/SAN не покрывают DNS-имя контейнера; требуется перевыпуск с новым `updated_unix`, при выдаче воркеру — по `TxnCompare.ModRevisionEqual(key, read.ModRevision)` и обязательной валидации прочитанного из etcd серта (без валидного серта — 503) |
| `ISSUED` | Воркер получил `cert_pem`, `key_pem`, `ca_pem` и `updated_unix` своего контейнера по `POST /api/s3worker/server-cert` с `instance`, серт прочитан из etcd и провалидирован; состояние etcd не меняется |

## 14. Состояния серта узла `etcdnode` (`/workers/api_tls/servers/etcdnode/<name>`)

Полная таблица всех значений состояния серта managed-узла `etcdnode`; формат
ключа и параметры выпуска — [../00-etcd-contract.md](../00-etcd-contract.md)
§1–§2, все переходы, условия и действия — [L](l-etcdnode-server-cert.md) §2.

| Значение | Условие |
|---|---|
| `ABSENT` | managed-узел запланирован/создаётся, ключа `/workers/api_tls/servers/etcdnode/<name>` нет; выпуск и запись ключа до создания контейнера |
| `ISSUE_FAILED` | Нет или не парсится `client_ca_key_pem`, либо ошибка выпуска или записи; существующий ключ не меняется, создание контейнера не начинается, повтор на следующем тике |
| `VALID` | Ключ парсится, не истёк, EKU `serverAuth`, подпись совпадает с `client_ca_pem`, SAN покрывает `<name>` + служебные имена по [../00-etcd-contract.md](../00-etcd-contract.md) §1; действий нет |
| `REISSUE_PENDING` | Существующий ключ невалиден: битый PEM, истёк, неверный EKU, чужой CA или SAN не покрывает `<name>` + служебные имена; перевыпуск с новым `updated_unix`, `updated_by:"etcdnode"` |
| `APPLIED` | Агент прочитал постоянный серт, переключился на него, начал работать/декларироваться и его `cert_thumbprint` в `/etcd/api/<id>` ([../00-etcd-contract.md](../00-etcd-contract.md) §1) совпадает с отпечатком ключа узла; действий нет |
| `CERT_MISMATCH` | Отпечаток агента отсутствует или не совпадает с отпечатком ключа узла; узел становится кандидатом на ротацию, панель/алерты показывают «ошибка серта» |
| `DELETED` | Ключи ноды удалены (перебор / A6 / `CleanupOrphanKeysAsync`), ключ `/workers/api_tls/servers/etcdnode/<name>` удаляется в той же точке; конечное состояние |

## 15. Состояния фиксации динамического host-порта

Полная таблица всех значений состояний процесса L (динамический host-порт,
[l-dynamic-host-port.md](l-dynamic-host-port.md)); все переходы, условия и
действия — [L](l-dynamic-host-port.md) §2.

| Значение | Что означает |
|---|---|
| `NOT_APPLICABLE` | Во всех портах декларации `Host != null`; динамический host-порт отсутствует, фиксация не требуется, действие `None` |
| `PORT_UNAVAILABLE` | Инспект после `create`/`start` не дал публикации с `ContainerPort == p.Container` и `HostPort > 0` либо инспект отказал |
| `PENDING_WRITE` | В декларации есть `Host is null`, свежий инспект дал фактический `HostPort` в `1..65535`; выполняется write-once запись ключа `ports/<i>/host` |
| `CAPTURED` | `NotExists`-запись завершилась успехом (`Succeeded == true` — вписано, либо `false` — ключ уже был); ключ существует, существующее значение не перезаписано; до подхвата ключа снапшотом `/settings/**` повтор идемпотентен |
| `ETCD_WRITE_FAILED` | Отказ etcd при `NotExists`-записи ключа `ports/<i>/host`; ошибки и наблюдаемость — [L](l-dynamic-host-port.md) §5 |

## 16. Действия фиксации динамического host-порта

Полная таблица всех значений действий процесса L; условия выбора и переходы —
[L](l-dynamic-host-port.md) §2–§3.

| Значение | Что означает |
|---|---|
| `None` | Действие не требуется: фиксация не применима (`NOT_APPLICABLE`) либо ключ уже зафиксирован (`CAPTURED`) |
| `InspectAndWrite` | Свежий docker-инспект контейнера сервиса и write-once запись `/settings/services/<name>/ports/<i>/host` транзакцией `NotExists` (`WriteMissingAsync`) при `Host is null` и фактическом `HostPort` в `1..65535` |
| `RetryOnNextTick` | Повтор операции фиксации на следующем тике `scanIntervalSec` при отказе инспекта, отсутствии публикации с `HostPort > 0` или отказе etcd; ошибки и наблюдаемость — [L](l-dynamic-host-port.md) §5 |
