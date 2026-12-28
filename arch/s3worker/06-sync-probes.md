# S3Worker: зонд связности и синхронности

Уровень 3. Функция «зонд»: периодические и внеплановые пробы, дающие статусы
наблюдения кластера. Форматы ключей и состав полей —
[../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md)
(единственное место таблиц форматов и агрегатов); полный автомат —
[processes/f-sync-probe.md](processes/f-sync-probe.md); механика репликации —
[../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §2. Родитель —
[README.md](README.md); соседи — [05-mesh-governance.md](05-mesh-governance.md),
[07-api.md](07-api.md), [08-operability.md](08-operability.md),
[../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md).

Все чтения, записи и удаления ключей наблюдения и заявки зонда воркер выполняет
исключительно через `POST /api/s3worker/settings/read`,
`POST /api/s3worker/settings` и `POST /api/s3worker/settings/delete` EtcdNode
([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1); прямого
etcd-клиента у воркера нет.

## 1. Когда исполняется

- **Периодически** — гейт `SyncIntervalSec` по `checked_unix` ключей наблюдения
  `connectivity` и `sync` ([08-operability.md](08-operability.md) §5): зонд
  запускается, когда последняя проверка старше порога либо ключ отсутствует.
- **По команде панели** — `POST /api/s3/clusters/{c}/sync-probe`
  ([07-api.md](07-api.md) §1): воркер создаёт заявку `/s3worker/probes/<C>`
  (`{"requested_unix":T,"requested_by":"<id>"}`) через
  `POST /api/s3worker/settings` по принципу put-if-absent (уже есть → 202
  идемпотентно); ближайший тик любого держателя клэйма `<C>` исполняет зонд,
  после успешной записи обеих половин сносит заявку через
  `POST /api/s3worker/settings/delete` ([../s3-clusters/08-coordination.md](../s3-clusters/08-coordination.md) §1).
- **Ветка не эксклюзивна**: идёт последней в Active-ветке тика под живым клэймом
  `<C>`, journal `op=sync-probe` ([processes/enums.md](processes/enums.md) §3,
  [08-operability.md](08-operability.md) §1). Ошибка предшествующей доводки G
  прерывает ветку до зонда; заявка зонда живёт до исполнения.

## 2. Половина connectivity

Ping-матрица настроенных линков: `POST /admin/replication/probe` каждой
`RUNNING`-ноде — её targets и живость каждого линка параллельным ping
исходящим репликационным транспортом. Контролируются только настроенные линки
(цели из `links` минус `denylist` и не-`RUNNING` имена): полнота меша и
зеркальность состава — зона доводки G
([05-mesh-governance.md](05-mesh-governance.md) §3). Ping-ок = «канал жив»,
отдельно от доставки и сверки данных; PUT-пробы не используются (путь записи
ownS3 без синхронных взаимодействий с соседями).

Матрица `links` и агрегат `state` (`OK`/`DEGRADED`/`DOWN`) формируются по
формату [../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md)
§1–§2: при пустом составе настроенных линков — `OK` с пустой матрицей;
отсутствие репликации отражает `sync`-агрегат. Результат записывается в
`/s3/clusters/<C>/connectivity` через `POST /api/s3worker/settings` вместе с
`checked_unix`; при отказе прохода отсутствующие ключи не создаются; в уже
существующие ключи кладётся диагностическое поле `probe_error` с сохранением
последнего достоверного агрегата ([../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md) §3).

## 3. Половина sync

Сверка содержимого bucket между нодами по настроенным парам (объединение
targets, как у connectivity): постраничная сверка sync-report
(порядко-независимая свёртка) → при расхождении страницы — количественный diff
листингов S3-грани (`missing`/`extra`/`lag_bytes`; элемент сверки —
`(key, modTimeUnixMs)`); лаг доставки — статус приёмника (fetch-очередь,
`lag_objects`). Бюджет страниц на сторону пары — `SyncMaxPages`
([08-operability.md](08-operability.md) §5): сторона не уложилась в бюджет или
отказала — пара не сверена (`last_error`, диагностика в warnings). Агрегат
`state` (`SYNCED`/`LAGGING`/`DIVERGED`), массив `pairs` и `checked_unix`
форматы зафиксированы в
[../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md)
§1–§2; запись — в `/s3/clusters/<C>/sync` через `POST /api/s3worker/settings`.

Обе половины (`connectivity` и `sync`) фиксируются одним успешным проходом зонда
в атомарном батче `POST /api/s3worker/settings`; при отказе прохода статусы не
подменяются выдуманными значениями, а заявка `/s3worker/probes/<C>` остаётся до
успешного исполнения ([../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md) §3).

- При отказе прохода отсутствующие ключи `connectivity`/`sync` не создаются; в уже существующие ключи записывается только диагностическое поле `probe_error`/`last_error` с сохранением последнего достоверного `state` и `checked_unix`; обе половины с новым `checked_unix` фиксируются одним батчем только после успешного прохода, заявка `/s3worker/probes/<C>` живёт до успеха.

## 4. Источник истины и границы

- **Собственный зонд — единственный честный источник синхронности**: штатные
  метрики репликации и sync-report лаг данных не отражают (факт репликации
  ownS3, [../s3-clusters/03-observation-statuses.md](../s3-clusters/03-observation-statuses.md) §1).
- **Надёжность операций зонда**: S3-операции — per-попыточный таймаут + пульс
  живости ([08-operability.md](08-operability.md) §3), чтобы длинная сверка не
  принималась за зависший цикл.
- **Зонд ничего не настраивает и не лечит**: состав и связи доводит G
  ([05-mesh-governance.md](05-mesh-governance.md)), восстановление полноты —
  reconcile-механика ownS3 ([../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §2).
  Полные состояния и переходы — [processes/f-sync-probe.md](processes/f-sync-probe.md).
