# E. RemoveNodeProcess (E0–E6)

Уровень 4. Вывод инстанса по маркеру `nodes/<I>/state=TO_REMOVE`. Родитель —
[масштабирование](../03-node-scaling.md) §2; жизненный цикл кластера —
[жизненный цикл кластера](../02-cluster-lifecycle.md); адресация и portalloc —
[размещение](../01-placement.md) §4; доводка связей —
[доводка mesh](../05-mesh-governance.md); прикладная операция заявки —
[HTTP API](../07-api.md) §1; таблицы состояний и `op` —
[enums.md](enums.md) §1, §3. Соседи — [B](b-deprovisioning.md),
[C](c-node-supervisor.md), [D](d-add-node.md), [G](g-mesh-governance.md).
Контракт ключей `/s3/clusters/<C>/` задан в `arch/s3-clusters/02-keys.md` §1,
форматы координационных значений — в `arch/s3-clusters/08-coordination.md` §1
(именами файлов в тексте без ссылок).

Транспорт домена — только секция `/api/s3worker/*` EtcdNode по mTLS с
клиентским сертом CN `s3worker` (пять операций: `POST /api/s3worker/settings`,
`POST /api/s3worker/settings/read`, `POST /api/s3worker/settings/delete`,
`POST /api/s3worker/heartbeat`, `POST /api/s3worker/server-cert` с
`{"instance":"<id>"}`). Маркер `TO_REMOVE` записывается воркером в
`/s3/clusters/<C>/` через `POST /api/s3worker/settings` по заявке панели;
чтение — через `POST /api/s3worker/settings/read`, физическое удаление — через
`POST /api/s3worker/settings/delete`. Прямого etcd-клиента у воркера нет:
EtcdNode проверяет только границы префиксов и формат запроса, семантику задаёт
воркер. За тик выводится ОДИН инстанс; маркер обрабатывается при любом
состоянии инстанса (кроме битой записи).

## Состояния и переходы E0–E6

```text
E0 заявка: первый инстанс с state=TO_REMOVE (приём мутаций —
   [HTTP API](../07-api.md) §1); заявок нет — no-op.
E1 ГВАРДЫ ДО деструктива (journal-отказ rejected, без мутаций):
   - последний инстанс кластера — вывод запрещён (пул не может быть пуст,
     состав 1..9; путь к кластеру без инстансов — снос кластера целиком
     [B](b-deprovisioning.md); API уже отсёк вывод последнего кодом 409);
   - нет живой RUNNING-ноды кроме выводимой — вывод рвёт последнюю точку
     записи пула;
   - кластер Active (отсутствие config.state — [enums.md](enums.md) §2;
     демонтаж кластера исполняет [B](b-deprovisioning.md));
   - один инстанс за тик.
   При отказе journal(op=remove-node, phase=rejected) с last_error; никаких
   docker- или доменных мутаций, маркер TO_REMOVE остаётся для повтора тиком.
E2 journal(op=remove-node, phase=started) + снапшот P12 «до» (чтение префиксов
   /s3/clusters/<C>/ и /s3worker/*/<C> через /api/s3worker/settings/read);
   запись nodes/<I>/state=REMOVING через /api/s3worker/settings ДО
   docker-мутаций: надзор [C](c-node-supervisor.md) и Active-ветка этот
   инстанс не трогают ([enums.md](enums.md) §1).
E3 снос контейнера и volume данных s3w-<C>-<I>-data инстанса (по записи
   /s3worker/portalloc/<C>: DNS-имя s3w-<C>-<I> и логический S3-порт 9000
   в единой сети /settings/docker/network; при утрате записи объект сносится
   на всех хостах конфигурации — 404 = ок, имена s3w-<C>-<I> глобально
   уникальны); порядок «сначала docker, потом удаление доменных ключей»;
   отказ docker → journal-фаза с last_error, ретрай тиком.
E4 удаление ключей инстанса через POST /api/s3worker/settings/delete по
   точному префиксу /s3/clusters/<C>/nodes/<I>/ (placement, resources, state,
   placed_on, usage, pki — имя инстанса освобождается): тело
   {"prefixes":[...]}, непустой массив, префиксы с ведущим / строго внутри
   /s3/clusters/ и /s3worker/, префикс, равный ключу, удаляет этот ключ;
   ответ {"deleted":<int>} — число удалённых ключей; любая невалидная запись
   отклоняет запрос целиком (400); границы и формат проверяет EtcdNode,
   семантику задаёт воркер; томбстоуны и пустые значения НЕ применяются.
E5 имя <I> из denylist кластера (read → remove → put txn по mod_revision
   через /api/s3worker/settings/read + /api/s3worker/settings; иначе
   deny-доведение потеряет publicKeyPem отозванного инстанса) и удаление
   записи инстанса из /s3worker/portalloc/<C> (RMW под
   /s3worker/locks/portalloc через /api/s3worker/settings; DNS-привязка и
   логический S3-порт 9000 освобождаются, остальные инстансы кластера
   сохраняются).
E6 завершающее окно: RMW endpoints (строка "<dns-имя>:9000,…" по оставшемуся
   составу из portalloc) + актуализация config.nodes до фактического состава
   через /api/s3worker/settings (сверка mod_revision; актуален — no-op;
   проигрыш RMW → повтор тика); снапшот P12 «после»; journal done; клэйм
   снимается явно через POST /api/s3worker/settings/delete (не ждём TTL)
```

## Итоговые переходы, идемпотентность и последствия

Итоговый переход: `RUNNING`/`UNREACHABLE`/`PROVISIONING`/`NOT_INITIALIZED` →
`TO_REMOVE` → `REMOVING` → физическое удаление ключей `nodes/<I>/…`
([enums.md](enums.md) §1). `TO_REMOVE` one-way, не отменяется; отказ на любом
шаге — ретрай тиком по journal-фазе при живом клэйме `<C>` (обычный ключ,
TTL 15 с по since_unix через канал 3, [J](j-worker-leader-election.md)),
критические шаги — после живой сверки клэйма. Повтор идемпотентен: 404 при
сносе уже удалённого docker-объекта = ок, повторный `settings/delete` удаляет
0 ключей (`{"deleted":0}`). Журнал `op=remove-node` несёт фазы `started`,
`rejected`, `done` и `last_error` при отказе.

Связи выводимого инстанса сносятся доводкой G: его имя исчезло из состава —
target-записи у соседей «лишние» ([G](g-mesh-governance.md),
[доводка mesh](../05-mesh-governance.md)). Отказ данных осознан: volume
инстанса сносится; копия — только у инстансов, связанных с ним в `links`
([08-operability.md](../08-operability.md) §6 R1–R2). Классификация тика —
[08-operability.md](../08-operability.md) §1.
