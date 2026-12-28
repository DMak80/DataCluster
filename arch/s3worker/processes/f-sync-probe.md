# F. SyncProbeProcess (F0–F4, зонд связности и синхронности)

Уровень 4. Периодические и внеплановые пробы, дающие статусы наблюдения
кластера. Родитель — [зонд](../06-sync-probes.md); доводка mesh —
[доводка mesh](../05-mesh-governance.md); прикладная операция заявки —
[HTTP API](../07-api.md) §1; таблицы состояний и `op` —
[enums.md](enums.md) §3. Соседи — [C](c-node-supervisor.md),
[D](d-add-node.md), [E](e-remove-node.md), [G](g-mesh-governance.md).
Форматы ключей `connectivity`, `sync` и агрегатов — единственное место
`arch/s3-clusters/03-observation-statuses.md` §1–§2; формат заявки
`/s3worker/probes/<C>` — `arch/s3-clusters/08-coordination.md` §1 (именами
файлов в тексте без ссылок).

Транспорт домена — только секция `/api/s3worker/*` EtcdNode по mTLS с
клиентским сертом CN `s3worker` (`POST /api/s3worker/settings`,
`POST /api/s3worker/settings/read`, `POST /api/s3worker/settings/delete`,
`POST /api/s3worker/heartbeat`, `POST /api/s3worker/server-cert` с
`{"instance":"<id>"}`). Чтение гейта, адресов и `links` идёт через
`POST /api/s3worker/settings/read`, запись обеих половин — батчем через
`POST /api/s3worker/settings`, снос заявки — через
`POST /api/s3worker/settings/delete`. Прямого etcd-клиента у воркера нет:
EtcdNode проверяет только границы префиксов и формат запроса, семантику задаёт
воркер.

## Состояния и переходы F0–F4

```text
F0 гейт периодичности: checked_unix ключей connectivity и sync не старше
   SyncIntervalSec И заявки /s3worker/probes/<C> (внеплановый зонд) нет —
   no-op (journal не пишется); чтение — через /api/s3worker/settings/read.
   Иначе → F1.
F1 journal(op=sync-probe, phase=started) под клэймом <C> (обычный ключ,
   TTL 15 с по since_unix через канал 3, [J](j-worker-leader-election.md);
   [08-operability.md](../08-operability.md) §1); адреса — DNS-имена из
   /s3worker/portalloc/<C> ("<I>":{"dns":"s3w-<C>-<I>","s3":9000}) в единой
   сети /settings/docker/network, контейнерный S3-порт 9000; работают только
   RUNNING-инстансы; настроенные пары задают links минус denylist и
   не-RUNNING имена (чтение через /api/s3worker/settings/read).
F2 connectivity: POST /admin/replication/probe каждой RUNNING-ноде по её
   DNS-имени из portalloc — ping её targets исходящим репликационным
   транспортом; только настроенные линки; матрица links → ключ
   /s3/clusters/<C>/connectivity (агрегат OK/DEGRADED/DOWN —
   arch/s3-clusters/03-observation-statuses.md §1–§2; пустой состав
   настроенных линков — OK с пустой матрицей links и checked_unix).
   Ping-ок = «канал жив», отдельно от доставки и сверки данных; PUT-пробы
   не используются.
F3 sync: сверка содержимого bucket по настроенным парам (объединение targets):
   постраничный sync-report (порядко-независимая свёртка) → при расхождении
   страницы — diff листингов S3-грани (missing/extra/lag_bytes; элемент
   сверки — (key, modTimeUnixMs); лаг доставки — статус приёмника,
   lag_objects); бюджет SyncMaxPages на сторону
   ([08-operability.md](../08-operability.md) §5): сторона не уложилась в
   бюджет или отказала — пара не сверена (last_error, диагностика в warnings)
   → ключ /s3/clusters/<C>/sync (SYNCED/LAGGING/DIVERGED, массив pairs,
   checked_unix). Транзиент по отдельной паре/линку не фейлит тик — попадает
   в last_error/warnings соответствующего ключа.
F4 запись обеих половин (connectivity и sync) — ТОЛЬКО после успеха прохода,
   одним атомарным батчем POST /api/s3worker/settings с checked_unix;
   заявка /s3worker/probes/<C> сносится ПОСЛЕ успешной записи обеих половин
   через POST /api/s3worker/settings/delete (иначе внеплановый зонд
   потеряется; точный префикс, {"deleted":<int>}, томбстоуны не
   применяются); journal фаза probed + счётчики sync_probe_*
   ([08-operability.md](../08-operability.md) §4).
   При отказе прохода статусы не подменяются выдуманными значениями: в существующие ключи
   кладётся диагностическое поле `probe_error` / `last_error`
   (`arch/s3-clusters/03-observation-statuses.md` §3) с сохранением последнего
   достоверного агрегата; journal фаза probe-failed с last_error;
   заявка живёт до успешного исполнения (повтор ближайшим тиком).
```

## Итоговые переходы и границы

Цикл: `F0 → F1 → F2 → F3 → F4 → F0`; при отказе F2 или F3 переход
`F4(probe-failed) → F0` с сохранением заявки `/s3worker/probes/<C>` и
последнего достоверного агрегата. Заявка снимается только после успешной
записи обеих половин; ошибка транзиента фиксируется в диагностике и не
прерывает тик.

Зонд только наблюдает: состав mesh не настраивает (зона G,
[G](g-mesh-governance.md), [доводка mesh](../05-mesh-governance.md)), данные
не копирует (reconcile-механика ownS3, `arch/s3-clusters/05-platform.md` §2,
именем файла в тексте без ссылки). Ping-ок = «канал жив», отдельно от доставки
и сверки данных. Ветка не эксклюзивна: отказ зонда не блокирует надзор
[C](c-node-supervisor.md) и процессы [D](d-add-node.md)/[E](e-remove-node.md)
следующих тиков, заявка живёт до исполнения. Надёжность S3-операций —
per-попыточный таймаут + пульс живости
([08-operability.md](../08-operability.md) §3); классификация тика —
[08-operability.md](../08-operability.md) §1.
