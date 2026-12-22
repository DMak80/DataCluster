# A. MembershipProcess (доводка состава)

Уровень 4. Приведение кластера etcd к декларации `/etcd/config`: недобор,
перебор, авто-замена мёртвого managed-члена. Функция —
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
A0 кворум-гейт: /v3/maintenance/status → LeaderMemberId; лидера нет —
   наблюдательный тик (состав не трогаем); member list — с localhost:2379 своего узла (мутирующие member-RPC — на клиентский URL лидера etcd, [05-membership.md](../05-membership.md) §6); членов делим на managed (peer-URL паттерн
   http://etcd-node-<k>:2380) и external
A1 декларация: /etcd/config нет/битая — только наблюдение (N=0), тик успешен
A2 резюм: managed-член в state=PROVISIONING — доводим (контейнер без
   host-публикаций, затем promote — клиентский URL лидера etcd, [05-membership.md](../05-membership.md) §6); перед promote — выдача пароля и
   подтверждение доставки (HTTP 200; managed до promote — learner, его
   KV-RPC отвергаются — [05-membership.md](../05-membership.md) §2,
   переходы — [g-etcd-auth.md](g-etcd-auth.md) §3); проверка кредов
   агентом и instances-ключ — после promote; иначе — A3
A3 авто-замена: мёртвый managed-член (порог NodeDeadSec, окружение не
   восстановлено, не лидер) → вывод (фаза replacing, том сносится);
   недобор доберёт следующим тиком
A4 перебор (managed > N): кандидат — не лидер, старейший по номеру; гвард
   «итог external+managed−1 ≥ 3»; вывод (фаза removing, том сносится)
A5 недобор (managed < N): добавление —
   фаза add-learner:
     k = следующий свободный номер (имена не переиспользуются);
     placement (Plain — единственный хост; Swarm — анти-аффинити/least-loaded);
     листы /etcd/nodes/<k>/{state=NOT_INITIALIZED, placed_on} →
     member add learner (peer-urls по имени узла);
     отказы: member-add не прошёл — листы узла удаляются → тик Failed;
   state=PROVISIONING → контейнер (флаги [04-placement.md](../04-placement.md) §2, initial-cluster — полный
   состав + сам узел, единая сеть контура установки, без host-публикаций) →
   health-ожидание
   (бюджет NodeBootSec); после подъёма API лидер выдаёт пароль
   POST /api/etcd/password ([10-etcd-auth.md](../10-etcd-auth.md) §3,
   переходы — [g-etcd-auth.md](g-etcd-auth.md) §3) и ждёт подтверждения
   доставки (HTTP 200; instances-ключ и проверка кредов агентом — после
   promote, [05-membership.md](../05-membership.md) §2); не поднялся или
   не получил подтверждения доставки в бюджете — член выводится (том не
   создан), повтор следующим тиком новым номером;
   фаза promoting: promote learner (клиентский URL лидера etcd — [05-membership.md](../05-membership.md) §6; etcd отвергает промоут отстающего —
   transient, ретрай тиком; уже-voting — сверка по факту ДО вызова) →
   state=RUNNING (voting; агент подтверждает креды — ETCD_AUTHENTICATED —
   и пишет /etcd/instances/<id> после promote) → фаза done
A6 состав сошёлся: очистка осиротевших КЛЮЧЕЙ — листы /etcd/nodes/<k>/*
   без члена в составе и без docker-объекта (краш-окно
   вывода не оставляет вечных ключей); фаза cleanup-orphans
```

Идемпотентность: каждый шаг сверяет факт (member в списке? контейнер жив?
learner уже voting?); takeover продолжает с фазы. Одна структурная операция
за тик. Снос осиротевших docker-объектов — не здесь, а в надзоре
([B](b-node-supervisor.md)).
