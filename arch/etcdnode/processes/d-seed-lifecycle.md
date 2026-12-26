# D. SeedLifecycle (автоматический вывод seed-узла)

Уровень 4. Жизненный цикл seed-узла `etcd-seed`: ожидание полного
управляемого состава, передача лидерства etcd, вывод себя из состава и
останов собственного контейнера. Функция — [08-operability.md](../08-operability.md) §7;
модель агента и контейнера — [01-agent.md](../01-agent.md); контракт
ключей — [00-etcd-contract.md](../00-etcd-contract.md); роль `seed` —
[enums.md](enums.md).

Процесс исполняет seed-агент (`ETCDNODE_ROLE=seed`, имя узла `etcd-seed`)
на каждом тике `ScanIntervalSec=5` **независимо от того, держит ли он
лидер-клейм `/etcd/leader`**. Состояние процесса — только память процесса;
в etcd, кроме bootstrap-записей (§0, [G](g-etcd-auth.md) §4, включая
`/settings/s3worker/etcd-backup/{accesskey,secretkey}`) и декларации
`ADMINPANEL_API__ENDPOINTS__0..N` при достижении условия вывода
([00-etcd-contract.md](../00-etcd-contract.md) §6.1), ключей не
пишет (свои `/etcd/instances/etcd-seed` и `/etcd/api/etcd-seed` держит
штатный keepalive). После рестарта контейнера
  seed получает пароль от стартовой панели
  ([10-etcd-auth.md](../10-etcd-auth.md) §3), затем состояние вычисляется
  заново по фактам (идемпотентно).

## 0. Bootstrap-фазы (до автомата вывода)

Bootstrap-фазы (member check, auth, записи) исполняет процесс
[G](g-etcd-auth.md) §2/§4; значения — [enums.md](enums.md) §6. `D` начинается
после завершения `g` (auth подтверждена, `BOOTSTRAP_WRITE` завершён) входом
`OBSERVING`; собственных bootstrap-состояний у `d` нет.

### Bootstrap-записи

После включения auth ([G](g-etcd-auth.md) §4) seed генерирует и пишет
транзакцией «ключа нет» (без перезаписи) `/settings/s3worker/etcd-backup/accesskey`
и `/settings/s3worker/etcd-backup/secretkey`: два независимых 16-байтовых
CSPRNG-секрета в hex по 32 символа; значения не логируются, не перезаписываются,
оператор ею не управляет; формат и читатель —
[../00-etcd-contract.md](../00-etcd-contract.md) §1. При повторном seed с
сохранёнными данными значения перенимаются из etcd.

Seed НЕ пишет `/workers/counts/**` и НЕ создаёт декларации
`/settings/services/etcdnode/**` или `/settings/services/s3worker/**`; запись
`ADMINPANEL_API__ENDPOINTS__0..N` сохраняется только для не-воркера
`adminpanel` ([../00-etcd-contract.md](../00-etcd-contract.md) §6.1,
[e-services.md](e-services.md)).

## 1. Условие вывода seed

Условие выполнено, когда одновременно:
1. `/etcd/config` есть и валиден: `nodes=N` — целое 0..7, `N > 0`;
2. в etcd есть лидер etcd-кластера (raft leader известен);
3. в member list присутствуют ровно N managed-членов с peer-URL
   `http://etcd-node-<i>-<n>:2380` (формат — [../04-placement.md](../04-placement.md)
   §2.1; `<i>` == эффективный installation ID, peer-URL точно совпадает со
   строгим паттерном, `<name>` присутствует в текущем реестре `/etcd/nodes/used/`), и все они
   голосующие (voting, не learner);
4. для каждого из этих N managed-членов `/etcd/nodes/<n>/state` = `RUNNING`;
5. seed-член (`etcd-seed`, peer-URL `http://etcd-seed:2380`) ещё присутствует
   в member list (для действия вывода; если его уже нет — переход к останову).

Если хотя бы один из пунктов 1–4 не выполнен — условие не выполнено, seed
остаётся участником контура. При `N=0`, отсутствии/битости декларации или
недостижении состава (`managed < N`, есть learner, не все `RUNNING`)
seed не выводится.

## 2. Состояния и переходы

| Состояние | Условие входа | Действие на тике | Переходы |
|---|---|---|---|
| `OBSERVING` | Декларации нет/битая или `N=0` | Вывода нет; агент штатно держит lease/API, работает в режиме наблюдения | Валидная декларация `N>0` → `WAITING_COMPOSITION` |
| `WAITING_COMPOSITION` | Валидная декларация `N>0`, условие вывода НЕ выполнено | Вывода нет; seed остаётся участником; лидер (seed или иной агент) доводит состав по [A](a-membership.md) | Условие выполнено и seed — лидер etcd → `TRANSFERRING_LEADER`; условие выполнено и seed НЕ лидер etcd → `REMOVING_SELF`; декларация пропала/битая/`N=0` → `OBSERVING` |
| `TRANSFERRING_LEADER` | Условие выполнено; seed — лидер etcd-кластера; декларация `ADMINPANEL_API__ENDPOINTS__0..N` записана txn `NotExists` | Выбирает здорового managed-члена: голосующий, `/etcd/nodes/<n>/state=RUNNING`, отвечает `/v3/maintenance/status`; детерминированно — с минимальным `CreatedRevision` (`Kv.ModRevision` записи `/etcd/nodes/used/<name>`); вызывает move-leader etcd этому члену | Успех → `REMOVING_SELF`; неудача/transient — остаётся в `TRANSFERRING_LEADER`, повтор на следующем тике, себя НЕ выводит; условие больше не выполнено → `WAITING_COMPOSITION`; seed уже не лидер etcd → `REMOVING_SELF` |
| `REMOVING_SELF` | Условие выполнено и seed НЕ лидер etcd (или передача лидерства успешна); декларация `ADMINPANEL_API__ENDPOINTS__0..N` записана txn `NotExists` | Вызывает `member remove` для своего member id (peer-URL `http://etcd-seed:2380`) на клиентском URL лидера etcd ([05-membership.md](../05-membership.md) §6; лидер не определён/недоступен — transient) | Успех или член уже отсутствует в member list → `STOPPING`; transient-отказ — остаётся в `REMOVING_SELF`, повтор на следующем тике; до успешного вывода условие перестало выполняться → `WAITING_COMPOSITION` (seed остаётся участником) |
| `STOPPING` | Seed выведен из member list (member remove успешен или член уже отсутствовал) | Штатный self-stop своего контейнера `etcd-seed` через docker API (явный stop — docker-политика перезапуска не ставится ([06-node-supervision.md](../06-node-supervision.md) §5), контейнер не поднимается) | Self-stop принят/контейнер остановлен → `STOPPED`; ошибка/контейнер ещё работает — остаётся в `STOPPING`, повтор на следующем тике |
| `STOPPED` | Контейнер `etcd-seed` остановлен, процесс завершён | Терминальное состояние; seed отсутствует в member list; N managed-узлов работают под своим агентом-лидером | Выходов нет |

## 3. Повторы и идемпотентность

- **Декларация входных точек `adminpanel`** пишется при выполнении условия
  вывода до `TRANSFERRING_LEADER`/`REMOVING_SELF` (§2,
  [00-etcd-contract.md](../00-etcd-contract.md) §6.1); `e-services` применяет
  env первым созданием контейнера после появления ключей (`ABSENT` →
  `CreateStart`, [e-services.md](e-services.md) §3–§4), а последующее
  изменение — по правилу `DRIFTED` ([e-services.md](e-services.md) §4–§5).
- `member remove` идемпотентен: член уже выведен (нет в member list) —
  немедленный переход к останову (`STOPPING`).
- Неудача move-leader etcd не выводит seed: состояние остаётся
  `TRANSFERRING_LEADER`, попытка повторяется на следующем тике; состояние
  etcd-лидера перепроверяется каждый тик.
- Self-stop идемпотентен: повторный вызов docker API stop для уже
  остановленного контейнера — успех; до остановки тик повторяет вызов;
  подъём seed после self-stop — владелец (стартовая панель), не docker.
- Пока seed не выведен, он остаётся голосующим участником контура; при
  `N=0` и недостижении состава не выводится.
- Действия процесса не зависят от того, держит ли seed лидер-клейм
  `/etcd/leader`: move-leader etcd (seed — лидер etcd) и self-stop выполняет
  сам seed-агент по своей локальной etcd-грани (`http://localhost:2379`) и
  docker-транспорту из полной конфигурации контейнера; `member remove` —
  на клиентский URL лидера etcd ([05-membership.md](../05-membership.md) §6).
