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
  == null`) `AddAsync` всё же записывает листы нового `k`, а `member add`
  терминально не проходит — листы становятся tombstone `REMOVING` (N26).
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

`newK = NextNumber(managed + nodes)` (tombstone в `nodes` даёт `newK > oldK`);
листы `/etcd/nodes/<newK>/{state=PROVISIONING,placed_on}` →
`member add` НОВОГО узла как **learner** с новым member-ID
(`POST /v3/cluster/member/add`, peer-urls `http://etcd-node-<newK>:2380` — по
имени узла) → создание НОВОГО контейнера/сервиса и НОВЫХ data/snapshots-томов
`etcd-node-<newK>-data`/`-snapshots` в единой сети контура установки на
размещении ([04-placement.md](04-placement.md) §4), без host-публикаций.
Контейнер получает env из [01-agent.md](01-agent.md) §3, включая TLS-материал и
внутренний клиентский серт; после подъёма API лидер выдаёт пароль
`POST /api/etcd/password` ([10-etcd-auth.md](10-etcd-auth.md) §3) →
health-ожидание (бюджет `NodeBootSec`) и подтверждение доставки пароля
(HTTP 200; переходы — [g-etcd-auth.md](processes/g-etcd-auth.md) §3) →
**catch-up**: тиковые попытки `member promote` (etcd сам отвергает промоут
отстающего learner'а — отказ transient, ретрай тиком) → `state=RUNNING` —
voting-член; после успешного нового члена `CleanupOrphanKeysAsync` сносит
старый tombstone (§5).

**До promote managed-член — learner:** etcd v3.5.21 отвергает его клиентские
KV-RPC (range/запись) с HTTP 503 `etcdserver: rpc not supported for learner`
— это не auth-ошибка. До promote агент стартует на env-фоллбеке (ответ
learner 503 на стартовое чтение `/settings/**` и серта API не роняет агент;
проба auth остаётся в `AUTH_PROBE` —
[processes/g-etcd-auth.md](processes/g-etcd-auth.md) §2), а проверка кредов
агентом (`ETCD_AUTHENTICATED`) и запись `/etcd/instances/<id>` происходят
только после promote (voter).

**Learner не голосует** — кворум не меняется ни на одном шаге. **Отказы:**

- `member add` не прошёл (включая недоступность лидера до RPC): у нового `newK`
  уже записаны листы — перевести state в tombstone `REMOVING` (без
  `member remove`), **ключи НЕ удалять**, тик Failed; следующий тик получает
  новый номер.
- контейнер не поднялся терминально (`EnsureNodeAsync`/бюджет `NodeBootSec`)
  или пароль терминально не доставлен: member уже есть — `member remove`
  нового, удалить новый контейнер и его атрибутированные тома, оставить
  tombstone `REMOVING` нового `newK`; тик Failed, повтор следующим тиком с
  `newK+1`. Ключи нового `newK` не очищаются.
- **Promote**: transient-отказ (`not-in-sync`/отстающий learner, недоступность
  лидера etcd, HTTP 408/429/5xx, транспортная ошибка, гонка already-voting —
  сверка по факту до вызова) НЕ удаляет member/контейнер/тома: сохранить
  `PROVISIONING`, вернуть Failed и повторить promote следующим тиком.
  `fresh is null` (член подтверждённо исчез) или постоянный отказ etcd —
  откат `member remove` нового + удаление нового контейнера/атрибутированных
  томов + tombstone `REMOVING`, повтор новым номером.

Единое правило tombstone: `REMOVING` ставится при отказе member-add и при
откате контейнера/пароля, ключи не очищаются до следующего номера;
`keepTombstone:false` — только перебор (§3); transient promote не удаляет.
Классификация ошибок `member remove` (`RemoveAsync`) —
[processes/a-membership.md](processes/a-membership.md) A3.

## 3. Перебор (managed-членов > N)

Rolling-вывод — ОДИН узел за тик: кандидат — **не лидер** (гвард: member ID
≠ leader) и старейший по номеру; `member remove` → снос контейнера и
атрибутированных томов → чистка ключей узла (`keepTombstone:false`, только
перебор). Гвард кворума: после remove останется ≥ 3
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
из нескольких кандидатов берётся минимальный `k`.

**Полная замена члена:** старый member выводится `member remove` (гвард «не
лидер»; гейт здорового кворума цикла — лидер жив), старый контейнер и
атрибутированные тома удаляются, старые ключи сохраняются как tombstone
`REMOVING` до следующего `k` (`keepTombstone:true`); следующий тик недобора
добавляет новый learner с новым member-ID и `newK > oldK`, создаёт новый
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
  member list парсится, члены без peer-URL-паттерна
  `http://etcd-node-<k>:2380` отображаются панелью как external.
- **Reconcile-чистка ключей** (takeover-доводка): tombstone старого `k`
  (`REMOVING`) и листы `/etcd/nodes/<k>/*`, у которых НЕТ члена в составе и
  НЕТ docker-объекта, удаляются **только после успешного нового члена** —
  краш-окно вывода не оставляет вечных ключей, но при отказе добавления
  tombstone сохраняется до следующего номера (§2). Снимок состава и объектов
  перечитывается на момент решения (изменения этого же тика учитываются).
- Снос **docker-объектов**-сирот (label `etcdnode`, имена `etcd-node-*`, члена нет в составе)
  — фаза надзора, [06-node-supervision.md](06-node-supervision.md) §3.

## 6. Возобновляемость

- **Journal** `/etcd/work` — фазы `add-learner`, `promoting`,
  `removing`, `replacing`, `cleanup-orphans`, `done`; takeover продолжает
  фазу по фактам (member в списке? контейнер есть? learner уже voting?).
- **Резюм PROVISIONING-узла**: узел, заявленный членом и оставленный в
  `PROVISIONING` (краш-окно между member-add и созданием контейнера):
  running-контейнер — пароль/promote (как в §2); положительно
  остановленный/отсутствующий не-лидер при известном лидере и здоровом кворуме
  — полная замена члена (`removeVolume:true, keepTombstone:true`, без
  `EnsureNodeAsync` того же `k`, новый `k`/member-ID — следующим тиком); лидер
  или неопределённый лидер — Failed без `member remove`/`RemoveNodeAsync`.
  Уже-voting член (краш-окно promote → `RUNNING`) переводится в `RUNNING` без
  повторного promote (etcd 3.5 отвергает promote voting-члена перманентно —
  сверка по факту ДО вызова). Новому контейнеру пароль выдаётся заново
  ([10-etcd-auth.md](10-etcd-auth.md) §3); `RUNNING` — voting-член
  (креды агент подтверждает и `/etcd/instances/<id>` пишет после promote, §2).
- **Транспорт member-API** — `Shared.Etcd` `EtcdGateway` (HTTP JSON
  `/v3/cluster/member/*`; списка endpoints в конфиге агента нет):
  - **мутирующие member-RPC** — `MemberAddAsync` (isLearner),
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
