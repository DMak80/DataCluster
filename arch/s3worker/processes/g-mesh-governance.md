# G. MeshGovernance (доводка состава, G1–G3)

Уровень 4. Приведение фактического состава репликации инстансов к декларациям
`links` + `denylist`. Родитель — [доводка mesh](../05-mesh-governance.md);
соседи — [enums.md](enums.md) §3 (единственная таблица `op`),
[A](a-provisioning.md) (та же механика в фазе P4),
[C](c-node-supervisor.md) (`RUNNING` и health-факт),
[D](d-add-node.md), [E](e-remove-node.md),
[F](f-sync-probe.md), [H](h-credentials-rotator.md).

## Связи и источники

Источник истины — etcd: `links`, `denylist`, `nodes/<I>/pki`, `secrets` и
`portalloc` кластера; **источник истины читается через
`POST /api/s3worker/settings/read`** (опросный кэш control-плейна и чтение при
исполнении — `arch/s3worker/08-operability.md` §1, именем файла в тексте без
ссылки). Факт — админ-грань инстансов `GET /admin/replication/status` (состав
target-записей). Запись журнала `/s3worker/work/<C>` — через
`POST /api/s3worker/settings`; прямого etcd-клиента у воркера нет, EtcdNode
проверяет только границы префиксов и формат запроса, семантику задаёт воркер
(форматы канала 3 — `arch/s3-clusters/01-transport.md` §1, именем файла в тексте
без ссылки).

Процесс работает под живым клэймом `<C>` (обычный ключ, TTL 15 с по
`since_unix` через канал 3, механизм — [J](j-worker-leader-election.md),
формат `arch/s3-clusters/08-coordination.md` §1, именем файла в тексте без
ссылки),
журнал — `op=mesh-governance` ([enums.md](enums.md) §3); та же механика
используется в фазе P4 provisioning ([A](a-provisioning.md)). Структурные
операции не пачкой: **один инстанс / одна пара за тик**. Фазовые записи —
`idle`, `waiting-join` (ждут условий), отказ по инстансу с `last_error`;
счётчики `mesh_*` (join/удаления/deny-перезаписи: accepted/conflict/cleaned) —
`arch/s3worker/08-operability.md` §4 (именем файла в тексте без ссылки).

## Состояния и переходы G1–G3

```text
G1 deny-доведение: каждому RUNNING-инстансу, КРОМЕ имён из denylist, —
   полная перезапись PUT /replication/denylist телом
   {entries:[{name, publicKeyPem}]} из denylist кластера (значения
   publicKeyPem — из nodes/<I>/pki, `arch/s3worker/04-security.md` §2);
   подпись до-join контура — сертификатом оркестратора
   (pki/orchestrator, схема OWNS3-PEER). Отозванному собственный список
   отзывов не нужен: изоляцию обеспечивают записи у его соседей и запрет
   будущих join его сертификата. Инстанс недоступен → transient-отказ по
   инстансу (journal с last_error, без частичной записи), ретрай следующим
   тиком; все декларации читаются через /api/s3worker/settings/read.
G2 сверка состава: желаемые target-записи X инстанса = соседи по links
   минус denylist минус несуществующие и не-RUNNING имена (связь с ещё
   PROVISIONING-инстансом доводится после перехода того в RUNNING);
   сравнение с фактом GET /admin/replication/status:
   - недостающая связь {a,b} → POST /admin/replication/join
     {"endpoint":<b>} на a (root-креды из secrets-ключа кластера,
     `arch/s3worker/04-security.md` §1; join двусторонний — обе стороны
     получают target-записи, курсор нового соседа −1 + reconcile-забор).
     Endpoint для join — DNS-имя инстанса b в единой сети контура
     /settings/docker/network: http://<dns-имя>:9000, где <dns-имя> и
     логический контейнерный S3-порт 9000 берутся из portalloc инстанса b
     ("<I>":{"dns":"s3w-<C>-<I>","s3":9000},
     `arch/s3-clusters/05-platform.md` §3, `arch/s3worker/01-placement.md` §4).
     Конфликт 409 (имя с другим публичным ключом) → DELETE конфликтующей
     target-записи, ретрай следующим тиком; 403/502 — transient, ретрай.
   - лишняя запись (убрана из links, отозвана через deny, инстанс выведен)
     → DELETE /admin/replication/targets/{name} на каждой стороне пары
     (курсор сохраняется — возврат соседа продолжится с места).
   - если условий для операции нет (сторона не RUNNING, health-факт
     недоступен, endpoint ещё не закреплён) → journal фаза waiting-join,
     следующий тик; отказ по инстансу/паре фиксируется с last_error.
   За тик — один инстанс / одна пара: после структурной операции ветка
   завершается, остальные кандидаты — следующим тиком.
G3 изоляция deny-инстанса: связи с ним не джойнятся; записи его имени у
   соседей и его собственные записи сносятся по правилу G2 (имя не входит
   в желаемые), при этом сам отозванный инстанс из G1 исключён.
```

Живость сторон перед join — по состоянию `RUNNING` и health-факту надзора
([C](c-node-supervisor.md), [enums.md](enums.md) §1); join к недоступному —
transient-ретрай с `waiting-join`. Full-mesh не инвариант: доводка строит ровно
заданный `links` (частичный и незеркальный граф нормален; зеркальность пары
обеспечивает join-механика ownS3).

## Итоговые переходы и границы

Цикл: `G1 → G2 → G3 → idle`; при отсутствии условий — `waiting-join → G2`
следующим тиком, при transient-отказе — journal с `last_error` по инстансу
и ретрай следующего тика без частичной записи. Состав доводится только по
декларации: полнота графа — ответственность оператора; наблюдение связности и
синхронности — зонд [F](f-sync-probe.md). Ошибка G прерывает Active-ветку до
зонда F (`arch/s3worker/08-operability.md` §1, именем файла в тексте без
ссылки); заявка зонда `/s3worker/probes/<C>` живёт до исполнения. Хостовые
публикации инстансов не ведутся: адресация строится на DNS-именах в единой
сети контура `/settings/docker/network`.
