# EtcdNode: доводка состава и кворум

Уровень 3. Функция «доводка состава»: приведение кластера etcd к декларации
`/etcd/config` — недобор, перебор, авто-замена мёртвого managed-члена.
Полный автомат — [A. MembershipProcess](processes/a-membership.md); модель
узла — [04-placement.md](04-placement.md); ключи —
[00-etcd-contract.md](00-etcd-contract.md).

## 1. Гейт кворума и классификация

- Все операции состава выполняются только при **здоровом кворуме** контура
  (успешный `StatusFailoverAsync`; иначе тик Failed без действий): потеря
  кворума — runbook восстановления ([03-restore.md](03-restore.md)); автоматика
  без кворума невозможна. Мутирующие member-RPC адресуются клиентскому URL
  лидера etcd (§6); при успешном статусе, но неизвестном лидере (`LeaderMemberId
   == null`) `AddAsync` всё же генерирует `<name>`/`<n>` и записывает
   `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` до
   `member add`; при отсутствии/невалидном installation ID `AddAsync`
   возвращает transient-ошибку тика до записи листов и `member add`
   (контейнер не создаётся), см. [processes/a-membership.md](processes/a-membership.md) A0/A5.
- `/etcd/config` нет или битый — N=0: только наблюдение (external-контур, стенд; managed-узлы не создаются; функции API и слепков на агентах доступны).
- За тик — одна структурная операция (add, remove или replace); следующая —
  следующим тиком.
- Пороги и циклы membership-процесса (`NodeBootSec`, `NodeDeadSec`,
  `HealthIntervalSec`, `ScanIntervalSec`) — из `/settings/etcdnode/thresholds`
  и `/settings/etcdnode/loops` (env-фоллбек; контракт —
  [00-etcd-contract.md](00-etcd-contract.md) §5); live-применение —
  [01-agent.md](01-agent.md) §3; новые значения валидируются теми же
  fail-fast проверками.

## 2. Недобор (managed-членов < N) и отказы добавления

`<name>` = `etcd-node-<i>-<n>` (формат — [04-placement.md](04-placement.md) §2.1)
генерируется заново из CSPRNG (до 16 попыток) с проверкой отсутствия имени
среди текущих ключей etcd (`/etcd/nodes/used/`, `state`/`placed_on`), свежего
member list и docker-объектов; при совпадении `<n>` генерируется заново; `<i>`
обязан совпадать с эффективным installation ID. До `member add` однократной
NotExists-записью пишутся `/etcd/nodes/<n>/state="NOT_INITIALIZED"`,
`/etcd/nodes/<n>/placed_on="<host>"` и `/etcd/nodes/used/<name>` (значение =
`<n>`, `Kv.ModRevision` = `CreatedRevision`; контракт ключей —
[00-etcd-contract.md](00-etcd-contract.md) §1) → `member add` НОВОГО узла как
**learner** с новым member-ID и полем `name` (`POST /v3/cluster/member/add`,
peer-urls `http://<name>:2380` — по имени узла) → выпуск ключа
`/workers/api_tls/servers/etcdnode/<name>` и временного серта на `<name>`
([00-etcd-contract.md](00-etcd-contract.md) §1) до создания контейнера
([processes/a-membership.md](processes/a-membership.md) A5,
[processes/l-etcdnode-server-cert.md](processes/l-etcdnode-server-cert.md) §3) →
создание НОВОГО
контейнера/сервиса и НОВЫХ data/snapshots-томов `<name>-data`/`-snapshots` в
единой сети контура установки на размещении ([04-placement.md](04-placement.md) §4),
без host-публикаций.
Контейнер получает env из [01-agent.md](01-agent.md) §3, включая временный серт
для `POST /api/etcd/password` и внутренний клиентский серт; после подъёма API
лидер выдаёт пароль `POST /api/etcd/password` по временному серту из env
([10-etcd-auth.md](10-etcd-auth.md) §3, переходы —
[processes/g-etcd-auth.md](processes/g-etcd-auth.md) §3) и ждёт подтверждения
доставки (HTTP 200) → **catch-up**: тиковые попытки `member promote` (etcd сам
отвергает промоут отстающего learner'а — отказ transient, ретрай тиком) →
после promote агент ждёт полной готовности локального etcd, читает постоянный
серт `/workers/api_tls/servers/etcdnode/<name>` из локального etcd,
переключается на него для всех запросов и забывает env-серт; лидер ждёт
health-пробу (бюджет `NodeBootSec`) → `state=RUNNING` — voting-член; после
успешного нового члена `CleanupOrphanKeysAsync` сносит старый tombstone (§5).

**До promote managed-член — learner:** его запросы по клиентскому сертификату
отвергаются, пока он не станет членом группы ([01-agent.md](01-agent.md) §4);
на временном серте из env из запросов по клиентскому сертификату доступен
ИСКЛЮЧИТЕЛЬНО `POST /api/etcd/password` ([07-api.md](07-api.md) §1).
До чтения постоянного серта из etcd агент не работает и никак не декларируется
(`/etcd/api/<id>`, `/etcd/instances/<id>`), статус ноды не поднимается выше
`PROVISIONING`; ограничение временного серта не распространяется на открытые
грани без клиентского серта (`GET /healthz`, `GET /metrics`,
`GET /api/discovery/nodes`), `/healthz` — проверка готовности узла принимать
запросы с новым сертом ([07-api.md](07-api.md) §1); проверка кредов агентом
(`ETCD_AUTHENTICATED`) и запись `/etcd/instances/<id>` происходят только после
promote и переключения на постоянный серт
([processes/g-etcd-auth.md](processes/g-etcd-auth.md) §2–§3,
[processes/enums.md](processes/enums.md) §1).

**Learner не голосует** — кворум не меняется ни на одном шаге. **Отказы:**

- `member add` не прошёл (включая недоступность лидера до RPC): у нового `<n>`
  уже записаны три ключа (`state`, `placed_on`, `used`) — перевести
  `/etcd/nodes/<n>/state` в tombstone `REMOVING` (без `member remove`),
  **ключи НЕ удалять**, тик Failed; следующий тик генерирует новый `<n>`/`<name>`.
- контейнер не поднялся терминально (`EnsureNodeAsync`/бюджет `NodeBootSec`)
  или пароль терминально не доставлен: member уже есть — `member remove`
  нового, удалить новый контейнер и его атрибутированные тома, оставить
  tombstone `REMOVING` нового `<n>`; тик Failed, повтор следующим тиком с
   новым случайным `<n>`/`<name>`. Три ключа нового `<n>` (`state`, `placed_on`,
   `used`) не очищаются (томбстоун `REMOVING`).
- **Promote**: transient-отказ (`not-in-sync`/отстающий learner, недоступность
  лидера etcd, HTTP 408/429/5xx, транспортная ошибка, гонка already-voting —
  сверка по факту до вызова) НЕ удаляет member/контейнер/тома: сохранить
  `PROVISIONING`, вернуть Failed и повторить promote следующим тиком.
  `fresh is null` (член подтверждённо исчез) или постоянный отказ etcd —
   откат `member remove` нового + удаление нового контейнера/атрибутированных
   томов + tombstone `REMOVING` по `<n>`, повтор с новым `<n>`/`<name>`.

Единое правило tombstone: `REMOVING` по `<n>` ставится при отказе member-add
и при откате контейнера/пароля, все три ключа (`state`, `placed_on`, `used`)
сохраняются до успешного нового члена; `keepTombstone:false` — только перебор
(§3), `RemoveAsync` чистит ключи сразу; transient promote не удаляет.
Классификация ошибок `member remove` (`RemoveAsync`) —
[processes/a-membership.md](processes/a-membership.md) A3.

## 3. Перебор (managed-членов > N)

Rolling-вывод — ОДИН узел за тик: кандидат — **не лидер** (гвард: member ID
≠ leader) с минимальным `CreatedRevision` (`Kv.ModRevision` записи
`/etcd/nodes/used/<name>`, самый старый по порядку добавления); `member remove`
→ снос контейнера и атрибутированных томов → чистка ключей узла
(`keepTombstone:false`, только перебор: `/etcd/nodes/<n>/{state,placed_on}` и
`/etcd/nodes/used/<name>` удаляются сразу).
Гвард кворума: после remove останется ≥ 3
членов всего (external + managed) — иначе отказ фазы (409 на приёме
декларации уже отсёк, здесь — защита вглубину). Том данных выводимого узла
сносится при достоверной атрибуции (копия — только в слепках).

## 4. Полная замена члена (авто-замена мёртвого managed-члена)

Факты наблюдения ([06-node-supervision.md](06-node-supervision.md) §1,
[processes/b-node-supervisor.md](processes/b-node-supervisor.md) B1):
`DockerInspectionSucceeded` — docker-инспекция успешна;
`ContainerNotRunning` — положительный docker-факт
`inspect.Value is null or { Running: false }`; `ProblemSinceUnix` — метка
первого наблюдения проблемы, сбрасывается успешной пробой;
`EnvironmentMissing = ContainerNotRunning` — только диагностика, в формуле
не участвует.

Формула `DetectDeadReplacement` ([processes/a-membership.md](processes/a-membership.md)
A3): `ProblemSinceUnix is { } since && DockerInspectionSucceeded &&
(ContainerNotRunning || nowUnix - since >= nodeDeadSec) &&
leaderId is { } leader && member.Id != leader`.
Следствия: положительно остановленный/отсутствующий не-лидер — немедленный
кандидат на ближайшем тике без ожидания `NodeDeadSec`; running+health-молчание
— кандидат только при `nowUnix - since >= nodeDeadSec`; слепая инспекция
(`DockerInspectionSucceeded=false`) — кандидата нет никогда; лидер etcd и
health-silence до порога — кандидата нет; лидер неизвестен — ждать выборы;
из нескольких кандидатов берётся минимальный `CreatedRevision`
(`Kv.ModRevision` записи `/etcd/nodes/used/<name>`).

**Полная замена члена:** старый member выводится `member remove` (гвард «не
лидер»; гейт здорового кворума цикла — лидер жив), старый контейнер и
атрибутированные тома удаляются, старые ключи `/etcd/nodes/<n>/{state,placed_on}`
сохраняются как tombstone `REMOVING` до успешного нового члена
(`keepTombstone:true`); следующий тик недобора
добавляет новый learner с новым member-ID и новым случайным `<n>`/`<name>`, создаёт новый
контейнер и новые data/snapshots-тома, затем health/пароль/catch-up/promote →
`RUNNING` (§2). `POST /api/etcd/stop` рестартом не является: остановленный
managed-контейнер без docker-политики перезапуска заменяется полностью
([06-node-supervision.md](06-node-supervision.md) §2).

Гвард «≥ 3 после вывода» к замене **не применяется**: замена сохраняет
итоговый состав, а окно с меньшим числом voting в 3-членном контуре —
принятый риск R1 (мёртвый член и так не голосует). Если мёртв ЛИДЕР —
сначала выборы etcd (сами), замена — после смены лидера. Ложная замена при
долгом ребуте — принятый риск; возврат старого хоста обрабатывает надзор
([06-node-supervision.md](06-node-supervision.md) §3).

## 5. External-члены и осиротевшие ключи

- **External-члены** (seed, стендовые `etcdN`) в доводке не участвуют:
   member list парсится, члены без строгого peer-URL-паттерна
   `http://etcd-node-<i>-<n>:2380` (с `<i>` == эффективный installation ID) и
   без записи `<name>` в `/etcd/nodes/used/` отображаются панелью как external;
   `Member.Name`, если задан, обязан совпадать с `<name>` из peer URL
   ([04-placement.md](04-placement.md) §2.1,
   [00-etcd-contract.md](00-etcd-contract.md) §1).
- **Reconcile-чистка ключей** (`CleanupOrphanKeysAsync`, тик
   `managed.Count == config.Nodes`): tombstone старого `<n>` (`REMOVING`),
   `/etcd/nodes/<n>/{state,placed_on}` и `/etcd/nodes/used/<name>` для `<n>`,
   у которых НЕТ члена в свежем member list и НЕТ **активных/запущенных**
   docker-объектов (Plain: running-контейнеры; Swarm: running-таски;
   stopped/exited и одни тома не защищают ключи), удаляются **только после
   успешного нового члена** — краш-окно вывода не оставляет вечных ключей, но
   при отказе добавления tombstone сохраняется до успешного нового члена (§2).
   Снимок состава и объектов перечитывается на момент решения (изменения этого
   же тика учитываются).
- Снос **docker-объектов**-сирот: остановленные/неактивные managed-контейнеры
   (и сервисы без running-таска), а также осиротевшие тома с меткой
   `etcdnode=member`, удаляются через `driver.RemoveNodeAsync(fullName,
   removeVolume: true, ct)` вместе с атрибутированными томами; чужие и
   неатрибутированные тома не трогаются — фаза надзора
   ([06-node-supervision.md](06-node-supervision.md) §3,
   [processes/b-node-supervisor.md](processes/b-node-supervisor.md) B3).

## 6. Возобновляемость

- **Journal** `/etcd/work` — фазы `add-learner`, `promoting`,
  `removing`, `replacing`, `cleanup-orphans`, `done`; takeover продолжает
  фазу по фактам (member в списке? контейнер есть? learner уже voting?).
- **Резюм PROVISIONING-узла**: узел, заявленный членом и оставленный в
  `PROVISIONING` (краш-окно между member-add и созданием контейнера):
  running-контейнер — пароль/promote (как в §2); положительно
  остановленный/отсутствующий не-лидер при известном лидере и здоровом кворуме
   — полная замена члена (`removeVolume:true, keepTombstone:true`, без
   `EnsureNodeAsync` того же `<name>`, новый `<n>`/member-ID — следующим тиком); лидер
  или неопределённый лидер — Failed без `member remove`/`RemoveNodeAsync`.
  Уже-voting член (краш-окно promote → `RUNNING`) переводится в `RUNNING` без
  повторного promote (etcd 3.5 отвергает promote voting-члена перманентно —
  сверка по факту ДО вызова). Новому контейнеру пароль выдаётся заново
  ([10-etcd-auth.md](10-etcd-auth.md) §3); `RUNNING` — voting-член
  (креды агент подтверждает и `/etcd/instances/<id>` пишет после promote и
  переключения на постоянный серт, §2).
- **Транспорт member-API** — `Shared.Etcd` `EtcdGateway` (HTTP JSON
  `/v3/cluster/member/*`; списка endpoints в конфиге агента нет):
   - **мутирующие member-RPC** — `MemberAddAsync` (isLearner, поле `name` = `<name>`),
    `MemberRemoveAsync`, `MemberPromoteAsync` — адресуются **клиентскому URL
    лидера etcd**: `LeaderMemberId` из `/v3/maintenance/status` → член
    member list → его `ClientUrls[0]` (непустой), с кредами `root`+пароль
    ([10-etcd-auth.md](10-etcd-auth.md) §2); лидер не определён или
    недоступен (нет `LeaderMemberId`, члена нет в списке, пустой client
    URL) — transient-ошибка, повтор тиком, без fallback на localhost.
    Причина: etcd v3.5.21 при включённом auth теряет контекст
    аутентификации при peer-переадресации `promote` с follower'а на лидера
    etcd по peer-каналу (`auth: user name is empty`) — `promote` через
    follower отвергается; `add`/`remove` идут через Raft-предложение и через
    follower работоспособны. По решению проекта все три мутирующих
    member-RPC (`add`/`remove`/`promote`) адресуются клиентскому URL лидера
    etcd единообразно, без fallback на localhost;
  - **чтения** — member list, status, KV — по-прежнему с localhost:2379
    своего узла.
