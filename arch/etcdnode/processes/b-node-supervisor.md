# B. NodeSupervisor (наблюдение и orphan-cleanup)

Уровень 4. Наблюдение живости managed-узлов и снос осиротевших docker-объектов.
Полную замену managed-члена ведёт [A](a-membership.md) по контракту
[05-membership.md](../05-membership.md) §2/§4. Функция —
[06-node-supervision.md](../06-node-supervision.md); модель —
[04-placement.md](../04-placement.md); принципы —
[06-node-supervision.md](../06-node-supervision.md) §4.

Исполняется в тике доводки под единым лидер-клеймом `/etcd/leader`:
наблюдение — ДО `MembershipProcess` ([A](a-membership.md)), orphan-cleanup —
после него. Фазы журнала `/etcd/work`: `orphan-cleanup`.

Параметры процесса (`HealthIntervalSec`, `NodeDeadSec`) читаются из
`/settings/**` ([00-etcd-contract.md](../00-etcd-contract.md) §5) с
env-фоллбеком; live-применение обновлённых значений —
[01-agent.md](../01-agent.md) §3.

```
B1 наблюдение (Observe): для каждого managed-члена —
   гейт пробы HealthIntervalSec по последней пробе узла (гейт закрыт —
   данных нет, метка проблемы не ставится);
    health-проба /v3/maintenance/status по http://<name>:2379;
   успех: метка проблемы сбрасывается; state UNREACHABLE → RUNNING;
   проблема (unstarted ИЛИ молчание): метка ПЕРВОГО наблюдения
   ProblemSinceUnix запоминается;
   молчание дольше NodeDeadSec и состояние RUNNING/UNREACHABLE →
   UNREACHABLE (деструктива нет, S7); docker-инспекция:
     !inspect.IsSuccess (слепая инспекция) → тик Failed, факта нет,
       замена не запускается, действий нет;
     успешная инспекция → DockerInspectionSucceeded=true,
       ContainerNotRunning = inspect.Value is null or { Running: false },
       EnvironmentMissing = ContainerNotRunning (только диагностика,
       в формуле не участвует);
   факт ManagedDeadFact (член, ProblemSinceUnix, DockerInspectionSucceeded,
   ContainerNotRunning, EnvironmentMissing) отдаётся в A3;
   формула DetectDeadReplacement:
     ProblemSinceUnix is { } since && DockerInspectionSucceeded &&
     (ContainerNotRunning || nowUnix - since >= nodeDeadSec) &&
     leaderId is { } leader && member.Id != leader;
   между узлами — прогресс-отметка цикла (поллинг-инвариант долгих фаз)
B2 передача в membership: supervisor только наблюдает положительный факт
    остановленного/отсутствующего контейнера и отдаёт его в A3; сам не
    поднимает старый контейнер/тома и не создаёт тот же <name> заново;
    Полная замена managed-члена (member remove → удаление старого
    контейнера/атрибутированных томов → новый learner с новым member-ID,
    новым случайным <n>/<name> → новый контейнер/новые тома → promote) — по контракту
    [05-membership.md](../05-membership.md) §2/§4 и [A](a-membership.md)
B3 orphan-cleanup: перечисление драйвером ListNodeObjectsAsync(installationId)
    отбирает контейнеры/сервисы с префиксом etcd-node-<i>- (label
    `etcdnode=member`) и тома -data/-snapshots с тем же префиксом, где <i> ==
    эффективный installation ID ([04-placement.md](../04-placement.md) §2.1,
    [06-node-supervision.md](../06-node-supervision.md) §3); объекты с другим
    <i> в список не попадают; из имён извлекается <n>; объект считается
    сиротой ТОЛЬКО если его <n>/полное имя отсутствует
    в свежем member list (ManagedMember.Name, перечитанном на момент решения):
    остановленные/неактивные managed-контейнеры и сервисы без running-таска,
    а также осиротевшие тома с меткой etcdnode=member удаляются по полному
    имени driver.RemoveNodeAsync(fullName, removeVolume: true, ct) вместе с
    атрибутированными volume (-data, -snapshots), включая snapshots-only
    сироту; чужие и неатрибутированные тома не трогаются; реестр
    /etcd/nodes/used/ НЕ защищает сироты (текущие выданные имена не отражают
    состав member list, [00-etcd-contract.md](../00-etcd-contract.md) §1);
    согласованно с A6: при CleanupOrphanKeysAsync ключи защищают только
    активные/запущенные объекты (Plain: running-контейнеры; Swarm:
    running-таски); состав нечитаем — мусорщик молчит (снос без факта
    небезопасен). При отсутствии активных/запущенных docker-объектов и
    отсутствии члена в member list A6 удаляет вместе с
    /etcd/nodes/<n>/{state,placed_on} и /etcd/nodes/used/<name> также
    /workers/api_tls/servers/etcdnode/<name>; активные объекты защищают серт
    наравне с ключами ноды; B серт не удаляет
```

Слепая docker-инспекция — Failed-тик без действий; слепая health-проба —
факта нет. Тома живого члена и чужие/неатрибутированные тома
неприкосновенны: снос томов умершего/выведенного — только по достоверной
атрибуции ([06-node-supervision.md](../06-node-supervision.md) §3–§4).
