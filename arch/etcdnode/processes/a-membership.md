# A. MembershipProcess (доводка состава)

Уровень 4. Приведение кластера etcd к декларации `/etcd/config`: недобор,
перебор, полная замена managed-члена. Функция —
[05-membership.md](../05-membership.md); модель узла —
[04-placement.md](../04-placement.md); контракт ключей —
[00-etcd-contract.md](../00-etcd-contract.md).

Вход тика — факты наблюдения надзора ([B](b-node-supervisor.md)). Журнал —
`/etcd/work`, `op=membership`.

Параметры процесса (`NodeBootSec`, `NodeDeadSec`, интервалы) читаются из
`/settings/**` ([00-etcd-contract.md](../00-etcd-contract.md) §5) с
env-фоллбеком; live-применение обновлённых значений —
[01-agent.md](../01-agent.md) §3.

```
A0 кворум-гейт: /v3/maintenance/status → LeaderMemberId; успешный
   StatusFailoverAsync обязателен (иначе тик Failed без действий); общего
   раннего выхода при LeaderMemberId == null для обычного недобора нет
   (AddAsync пишет листы нового k → tombstone REMOVING, N26); member list — с
   localhost:2379 своего узла (мутирующие member-RPC — на клиентский URL
   лидера etcd, [05-membership.md](../05-membership.md) §6); членов делим на
   managed (peer-URL паттерн http://etcd-node-<k>:2380) и external
A1 декларация: /etcd/config нет/битая — только наблюдение (N=0), тик успешен
A2 резюм: managed-член в state=PROVISIONING — доводим (контейнер без
   host-публикаций, затем promote — клиентский URL лидера etcd,
   [05-membership.md](../05-membership.md) §6); перед promote — выдача пароля и
   подтверждение доставки (HTTP 200; managed до promote — learner, его
   KV-RPC отвергаются — [05-membership.md](../05-membership.md) §2,
   переходы — [g-etcd-auth.md](g-etcd-auth.md) §3); проверка кредов
   агентом и instances-ключ — после promote;
  running-контейнер — пароль/promote; положительно остановленный/отсутствующий
   не-лидер при известном лидере и здоровом кворуме — полная замена члена
   (RemoveAsync(replacing, removeVolume:true, keepTombstone:true), без
   EnsureNodeAsync того же k; новый k/member-ID — следующим тиком); лидер или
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
   из нескольких кандидатов — минимальный k;
   member remove старого → удалить старый контейнер и атрибутированные тома →
   tombstone REMOVING старого k (keepTombstone:true, ключи не очищать) →
   недобор доберёт следующим тиком с newK > oldK
   классификация ошибок member remove (RemoveAsync, все пути A2/A3/A4/A5):
     absent — EtcdHttpException с Body «member not found» (без учёта регистра,
       по типизированным StatusCode/Body) или подтверждённое исчезновение
       члена fresh is null → вывод состоялся, продолжить
       driver.RemoveNodeAsync(k, removeVolume) и tombstone/чистку по флагу;
     transient — любая не-EtcdHttpException (EtcdUnreachableException,
       HttpRequestException, TimeoutException, OperationCanceledException не по
       вызывающему токену, ApplicationException резолва лидера) и
       EtcdHttpException со StatusCode 408/429/5xx (кроме «member not found») →
       Failed без удаления контейнера/томов и без изменения ключей, повтор
       следующим тиком;
     permanent — прочий EtcdHttpException 4xx (кроме «member not found») →
       Failed без удаления контейнера/томов и без изменения ключей; при откате
       ресурсы сохраняются для разбора/повтора, tombstone не теряется
A4 перебор (managed > N): кандидат — не лидер, старейший по номеру; гвард
   «итог external+managed−1 ≥ 3»; вывод (фаза removing, removeVolume:true,
   удаление контейнера/атрибутированных томов, keepTombstone:false — ключи
   удаляются)
A5 недобор (managed < N): добавление —
   фаза add-learner:
     newK = NextNumber(managed + nodes) (tombstone даёт newK > oldK);
     placement (Plain — единственный хост; Swarm — анти-аффинити/least-loaded);
     листы /etcd/nodes/<newK>/{state=PROVISIONING,placed_on} →
     member add learner с новым member-ID (peer-urls по имени узла);
     отказы: member-add не прошёл — state нового newK → REMOVING
     (tombstone без member remove, ключи НЕ удалять) → тик Failed;
   state=PROVISIONING → НОВЫЙ контейнер и НОВЫЕ data/snapshots-тома
   (флаги [04-placement.md](../04-placement.md) §2, initial-cluster — полный
   состав + сам узел, единая сеть контура установки, без host-публикаций) →
   health-ожидание
   (бюджет NodeBootSec); после подъёма API лидер выдаёт пароль
   POST /api/etcd/password ([10-etcd-auth.md](../10-etcd-auth.md) §3,
   переходы — [g-etcd-auth.md](g-etcd-auth.md) §3) и ждёт подтверждения
   доставки (HTTP 200; instances-ключ и проверка кредов агентом — после
   promote, [05-membership.md](../05-membership.md) §2);
   терминальный отказ контейнера/пароля — member remove нового,
   удалить новый контейнер и атрибутированные тома, оставить tombstone
   REMOVING нового newK (ключи НЕ удалять), повтор следующим тиком с newK+1;
   фаза promoting: promote learner (клиентский URL лидера etcd — [05-membership.md](../05-membership.md) §6; etcd отвергает промоут отстающего —
   transient, ретрай тиком; уже-voting — сверка по факту ДО вызова);
   transient promote (not-in-sync/5xx/транспорт/недоступность лидера) НЕ
   удаляет member/контейнер/тома: сохранить PROVISIONING, Failed, ретрай;
   откат только при исчезнувшем члене/постоянном отказе etcd →
   state=RUNNING (voting; агент подтверждает креды — ETCD_AUTHENTICATED —
   и пишет /etcd/instances/<id> после promote) → фаза done
A6 состав сошёлся: очистка осиротевших КЛЮЧЕЙ — после успешной доводки
   нового члена удаляются старый tombstone REMOVING и листы /etcd/nodes/<k>/*
   без члена в составе и без docker-объекта (краш-окно вывода не оставляет
   вечных ключей); при отказе добавления tombstone сохраняется до следующего
   номера; фаза cleanup-orphans
```

Идемпотентность: каждый шаг сверяет факт (member в списке? контейнер жив?
learner уже voting?); takeover продолжает с фазы. Одна структурная операция
за тик. Снос осиротевших docker-объектов — не здесь, а в надзоре
([B](b-node-supervisor.md)).
