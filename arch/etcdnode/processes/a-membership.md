# A. MembershipProcess (доводка состава)

Уровень 4. Приведение кластера etcd к декларации `/etcd/config`: недобор,
перебор, полная замена managed-члена. Функция —
[05-membership.md](../05-membership.md); модель узла —
[04-placement.md](../04-placement.md); контракт ключей —
[00-etcd-contract.md](../00-etcd-contract.md) §1–§2; выпуск серта managed-узла
в A5 и удаление в A4/A6 — [L](l-etcdnode-server-cert.md).

Вход тика — факты наблюдения надзора ([B](b-node-supervisor.md)). Журнал —
`/etcd/work`, `op=membership`.

Параметры процесса (`NodeBootSec`, `NodeDeadSec`, интервалы) читаются из
`/settings/**` ([00-etcd-contract.md](../00-etcd-contract.md) §5) с
env-фоллбеком; live-применение обновлённых значений —
[01-agent.md](../01-agent.md) §3.

```
A0 кворум-гейт: /v3/maintenance/status → LeaderMemberId; успешный
    StatusFailoverAsync обязателен (иначе тик Failed без действий); при
    отсутствии/невалидном installation ID AddAsync возвращает transient-ошибку
    тика ДО записи листов /etcd/nodes/<n>/{state,placed_on},
    /etcd/nodes/used/<name> и member add (контейнер не создаётся),
    WriteMissingAsync при этом не падает (fail-closed; контракт —
    [00-etcd-contract.md](../00-etcd-contract.md) §5); member list — с
    localhost:2379 своего узла (мутирующие member-RPC — на клиентский URL
    лидера etcd, [05-membership.md](../05-membership.md) §6); членов делим на
    managed (строгий peer-URL паттерн http://etcd-node-<i>-<n>:2380 с <i> ==
    эффективный installation ID и наличие <name> в /etcd/nodes/used/, откуда
    CreatedRevision = Kv.ModRevision; [04-placement.md](../04-placement.md) §2.1,
    [00-etcd-contract.md](../00-etcd-contract.md) §1) и external (всё прочее,
    включая чужой <i>, старый формат и отсутствие в used)
A1 декларация: /etcd/config нет/битая — только наблюдение (N=0), тик успешен
A2 резюм: managed-член в state=PROVISIONING — доводим (контейнер без
   host-публикаций, затем promote — клиентский URL лидера etcd,
   [05-membership.md](../05-membership.md) §6); перед promote — выдача пароля и
   подтверждение доставки (HTTP 200; managed до promote — learner, его запросы
   отвергаются, на временном серте из env доступен только
   `POST /api/etcd/password` — [05-membership.md](../05-membership.md) §2,
   переходы — [g-etcd-auth.md](g-etcd-auth.md) §3) → promote → ожидание полной
   готовности локального etcd и чтения постоянного серта агентом; проверка
   кредов агентом, instances-ключ и health-проба — после promote и
   переключения на постоянный серт ([../01-agent.md](../01-agent.md) §4);
  running-контейнер — пароль/promote; положительно остановленный/отсутствующий
   не-лидер при известном лидере и здоровом кворуме — полная замена члена
   (RemoveAsync(replacing, removeVolume:true, keepTombstone:true), без
    EnsureNodeAsync того же <name>; новый <n>/<name>/member-ID — следующим тиком); лидер или
   неопределённый лидер — Failed без member remove/RemoveNodeAsync; иначе — A3
A3 полная замена члена (DetectDeadReplacement):
   ProblemSinceUnix is { } since && DockerInspectionSucceeded &&
   (ContainerNotRunning || nowUnix - since >= nodeDeadSec) &&
   leaderId is { } leader && member.Id != leader;
   DockerInspectionSucceeded — docker-инспекция успешна (слепая инспекция —
   Failed-тик без факта и без замены);
   ContainerNotRunning — положительный docker-факт
   inspect.Value is null or { Running: false };
   ProblemSinceUnix — метка первого наблюдения проблемы;
   EnvironmentMissing = ContainerNotRunning — только диагностика, в формуле
   не участвует;
   stopped/absent немедленно, running+health-silence после NodeDeadSec,
   слепая инспекция без кандидата, лидер/неизвестный лидер — ждать выборы;
    из нескольких кандидатов — минимальный CreatedRevision (Kv.ModRevision
    записи /etcd/nodes/used/<name>);
    member remove старого → удалить старый контейнер и атрибутированные тома →
    tombstone REMOVING старого <n> (keepTombstone:true, ключи не очищать) →
    недобор доберёт следующим тиком с новым случайным <n>/<name>
   классификация ошибок member remove (RemoveAsync, все пути A2/A3/A4/A5):
     absent — EtcdHttpException с Body «member not found» (без учёта регистра,
       по типизированным StatusCode/Body) или подтверждённое исчезновение
       члена fresh is null → вывод состоялся, продолжить
        driver.RemoveNodeAsync(fullName, removeVolume) и tombstone/чистку по флагу;
     transient — любая не-EtcdHttpException (EtcdUnreachableException,
       HttpRequestException, TimeoutException, OperationCanceledException не по
       вызывающему токену, ApplicationException резолва лидера) и
       EtcdHttpException со StatusCode 408/429/5xx (кроме «member not found») →
       Failed без удаления контейнера/томов и без изменения ключей, повтор
       следующим тиком;
     permanent — прочий EtcdHttpException 4xx (кроме «member not found») →
       Failed без удаления контейнера/томов и без изменения ключей; при откате
       ресурсы сохраняются для разбора/повтора, tombstone не теряется
A4 перебор (managed > N): кандидат — не лидер с минимальным CreatedRevision
    (Kv.ModRevision записи /etcd/nodes/used/<name>, самый старый по порядку
    добавления); гвард «итог external+managed−1 ≥ 3»; вывод (фаза removing,
    removeVolume:true, удаление контейнера/атрибутированных томов,
    keepTombstone:false — RemoveAsync сразу удаляет
    /etcd/nodes/<n>/{state,placed_on}, /etcd/nodes/used/<name> и
    /workers/api_tls/servers/etcdnode/<name> (имя из used по <n>, вместе с
    ключами ноды))
A5 недобор (managed < N): добавление —
    фаза add-learner:
      <name> = EtcdNodeName.Generate(installationId, occupiedNames) из
      текущих ключей etcd (/etcd/nodes/used/, /etcd/nodes/<n>/{state,placed_on}),
      свежего member list, docker-объектов своего installation ID
      ([06-node-supervision.md](../06-node-supervision.md) §3,
      [B](b-node-supervisor.md) B3) и имён этого тика (до 16 попыток,
      при совпадении <n> генерируется заново); <n> из частей имени
      ([04-placement.md](../04-placement.md) §2.1);
      placement (Plain — единственный хост; Swarm — анти-аффинити/least-loaded);
      однократной NotExists-записью до member add:
      /etcd/nodes/<n>/state=NOT_INITIALIZED, /etcd/nodes/<n>/placed_on=<host>,
      /etcd/nodes/used/<name>=<n> (CreatedRevision = Kv.ModRevision;
      [00-etcd-contract.md](../00-etcd-contract.md) §1) →
      member add learner с новым member-ID и полем name=<name>
      (peer-urls http://<name>:2380);
      отказы: member-add не прошёл — /etcd/nodes/<n>/state → REMOVING
      (tombstone без member remove, ключи НЕ удалять, серт узла НЕ удалять:
       старый узел ещё работает до завершения полной замены) → тик Failed;
    state=PROVISIONING → выпуск ключа
       `/workers/api_tls/servers/etcdnode/<expected name>` процессом
       [L](l-etcdnode-server-cert.md) и временного серта на `<expected name>`
       для env контейнера ([../00-etcd-contract.md](../00-etcd-contract.md) §1,
       [../01-agent.md](../01-agent.md) §3,
       [../05-membership.md](../05-membership.md) §2) до создания контейнера;
       при `ISSUE_FAILED` контейнер не создаётся, member add и запись
       `state=PROVISIONING` уже выполнены; на следующем тике `ResumeAsync`
       не находит running-контейнера и выполняет полную замену члена
       (`RemoveAsync(..., keepTombstone:true)`), после чего новый `<n>/<name>`
       проходит A5 заново; постоянный серт агент читает только из локального
       etcd по `<ETCDNODE_NODE_NAME>` без фоллбэка на общий серт и без
       env-фоллбэка ([L](l-etcdnode-server-cert.md) §3,
       [../01-agent.md](../01-agent.md) §4) →
       НОВЫЙ контейнер и НОВЫЕ data/snapshots-тома
   (флаги [04-placement.md](../04-placement.md) §2, initial-cluster — полный
   состав + сам узел, единая сеть контура установки, без host-публикаций) →
   после подъёма API лидер выдаёт пароль
   POST /api/etcd/password ([10-etcd-auth.md](../10-etcd-auth.md) §3,
   переходы — [g-etcd-auth.md](g-etcd-auth.md) §3) по временному серту из env
   и ждёт подтверждения доставки (HTTP 200) → promote learner
   ([05-membership.md](../05-membership.md) §6; transient — ретрай) →
   ожидание полной готовности локального etcd и чтения постоянного серта
   агентом, health-ожидание (бюджет NodeBootSec; instances-ключ и проверка
   кредов агентом — только после promote и переключения на постоянный серт,
   [../01-agent.md](../01-agent.md) §4);
   терминальный отказ контейнера/пароля — member remove нового,
   удалить новый контейнер и атрибутированные тома, оставить tombstone
    REMOVING нового <n> (ключи НЕ удалять, серт узла НЕ удалять: старый узел
    ещё работает до завершения полной замены), повтор следующим тиком с новым
    случайным <n>/<name>;
   фаза promoting: promote learner (клиентский URL лидера etcd — [05-membership.md](../05-membership.md) §6; etcd отвергает промоут отстающего —
   transient, ретрай тиком; уже-voting — сверка по факту ДО вызова);
   transient promote (not-in-sync/5xx/транспорт/недоступность лидера) НЕ
   удаляет member/контейнер/тома: сохранить PROVISIONING, Failed, ретрай;
   откат только при исчезнувшем члене/постоянном отказе etcd →
   state=RUNNING (voting; агент прочитал постоянный серт из локального etcd,
   переключился на него и забыл env-серт, подтверждает креды —
   ETCD_AUTHENTICATED — и пишет /etcd/instances/<id>) → фаза done
A6 состав сошёлся (тик managed.Count == config.Nodes): CleanupOrphanKeysAsync —
    после успешной доводки нового члена удаляются старый tombstone REMOVING,
    /etcd/nodes/<n>/{state,placed_on}, /etcd/nodes/used/<name> и
    /workers/api_tls/servers/etcdnode/<name> (имя <name> из used по <n>,
    серт вместе с ключами ноды) для <n> без члена в member list и без
    АКТИВНЫХ/ЗАПУЩЕННЫХ docker-объектов СВОЕГО installation ID
    (ListRunningNodeIdsAsync(installationId): Plain — running-контейнеры;
    Swarm — running-таски; чужой <i> не защищает ключи и серт; stopped/exited
    и одни тома не защищают ключи и серт); при отказе добавления tombstone
    REMOVING (keepTombstone:true) сохраняет все три ключа и серт узла до
    успешного нового члена; фаза cleanup-orphans; остановленные/неактивные
    managed-объекты и сервисы без running-таска удаляются с атрибутированными
    томами (etcdnode=member) в B3/замене
```

Идемпотентность: каждый шаг сверяет факт (member в списке? контейнер жив?
learner уже voting?); takeover продолжает с фазы. Одна структурная операция
за тик. Снос осиротевших docker-объектов — не здесь, а в надзоре
([B](b-node-supervisor.md)).
