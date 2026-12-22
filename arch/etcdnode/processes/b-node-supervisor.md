# B. NodeSupervisor (наблюдение, repair, orphan-cleanup)

Уровень 4. Наблюдение живости managed-узлов, восстановление окружения и
снос осиротевших docker-объектов. Функция —
[06-node-supervision.md](../06-node-supervision.md); модель —
[04-placement.md](../04-placement.md); принципы —
[06-node-supervision.md](../06-node-supervision.md) §4.

Исполняется в тике доводки под единым лидер-клеймом `/etcd/leader`:
наблюдение — ДО `MembershipProcess` ([A](a-membership.md)), repair и
orphan-cleanup — после него. Фазы журнала `/etcd/work`: `orphan-cleanup`.

Параметры процесса (`HealthIntervalSec`, `NodeDeadSec`) читаются из
`/settings/**` ([00-etcd-contract.md](../00-etcd-contract.md) §5) с
env-фоллбеком; live-применение обновлённых значений —
[01-agent.md](../01-agent.md) §3.

```
B1 наблюдение (Observe): для каждого managed-члена —
   гейт пробы HealthIntervalSec по последней пробе узла (гейт закрыт —
   данных нет, метка проблемы не ставится);
   health-проба /v3/maintenance/status по http://etcd-node-<k>:2379;
   успех: метка проблемы сбрасывается; state UNREACHABLE → RUNNING;
   проблема (unstarted ИЛИ молчание): метка ПЕРВОГО наблюдения
   запоминается; docker-инспекция — отсутствует ли окружение;
   молчание дольше NodeDeadSec и состояние RUNNING/UNREACHABLE →
   UNREACHABLE (деструктива нет, S7); факт проблемы (член, since,
   environmentMissing) отдаётся в A3; между узлами — прогресс-отметка
   цикла (поллинг-инвариант долгих фаз)
B2 repair (Repair): ОДИН шаг за тик — только узлы RUNNING/UNREACHABLE с
   членом; состав перечитывается на момент решения;
   контейнер отсутствует, остановлен или не работает → state=PROVISIONING →
   пересоздание без host-публикаций и с сохранёнными volume (-data,
   -snapshots); после подъёма API лидер заново выдаёт пароль
   POST /api/etcd/password ([10-etcd-auth.md](../10-etcd-auth.md) §3);
   state=RUNNING после voting-членства; подтверждение auth агентом и
   `/etcd/instances/<id>` — после promote ([05-membership.md](../05-membership.md)
   §2); политика останова/подъёма по ролям —
   [06-node-supervision.md](../06-node-supervision.md) §2/§5
B3 orphan-cleanup: объекты etcd-node-* (label `etcdnode`) без члена в
   составе → снос контейнера и volume (-data, -snapshots);
   состав и объекты перечитываются на момент решения (снимок начала тика
   устаревает: свежедобавленный член иначе сносился бы как сирота);
   состав нечитаем — мусорщик молчит (снос без факта небезопасен)
```

Слепая docker-инспекция — ошибка тика без действий; слепая health-проба —
факта нет. Тома живого члена неприкосновенны: снос — только по доказанному
сиротству (нет члена в составе).
