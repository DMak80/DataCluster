# Q. Каталог алертов S3-домена и канала 2

Уровень 4. Единственная таблица алертов `s3-*` и алерта недоступности канала 2
к S3Worker. Родитель — [../03-panels.md](../03-panels.md); сосед —
[../02-etcd-contract.md](../02-etcd-contract.md). Источник данных —
[../02-etcd-contract.md](../02-etcd-contract.md) §4–§5, проекция —
[p-s3-domain-projection.md](p-s3-domain-projection.md), адреса канала 1 —
[m-worker-address-failover.md](m-worker-address-failover.md), канал 2 —
[o-s3-worker-channel2.md](o-s3-worker-channel2.md).

## 1. Общие правила и пороги

- Идентификатор алерта `id = kind:target`; для 13 алертов `s3-*` `target` — имя
  кластера `<C>` (для `s3-key-malformed` — кластер из ключа ошибки), для
  алерта канала 2 — `s3worker`. `sinceUnix` берётся из прошлого снапшота по
  тому же `id`: пока алерт сохраняется, время его появления не сбрасывается.
- `remedy` — предписание автоматике/оператору; `message`/`details` несут
  тексты и диагностику без значений секретов.
- Пороги секции `AdminPanel:S3Alerts`:

| Параметр | Значение | Назначение |
|---|---|---|
| `SyncStaleSec` | 300 с | допустимый возраст `sync.checked_unix` для `s3-sync-stale` |
| `DiskUsagePercent` | 85 % | доля `usage.used_bytes / usage.total_bytes` для `s3-node-disk-usage-high` |
| `ProvisioningGraceSec` | 60 с | льготный интервал свежего `PROVISIONING` для `s3-node-not-running` |

- Существующая строка `worker-api-unreachable` с target `etcdnode`
  ([../03-panels.md](../03-panels.md) §4) не меняется: таблица §2 добавляет
  строку с target `s3worker`. Источник требования об адресах и алерте канала 2 —
  `arch/s3worker/07-api.md` §4 (именем файла в тексте без ссылки).

## 2. Единственная таблица алертов

| kind | severity | Условие | remedy |
|---|---|---|---|
| `s3-cluster-not-initialized` | info | `config.state == "NOT_INITIALIZED"` (заявка создания не выполнена) | Проверить provisioning воркера и доступность docker-хостов; при застревании повторить заявку |
| `s3-cluster-to-remove` | info | `config.state == "TO_REMOVE"` (заявка удаления не выполнена) | Дождаться демонтажа кластера воркером; при застревании проверить диагностику фаз воркера |
| `s3-node-not-running` | critical | Active-кластер (`config.state` отсутствует), нода `nodes/<I>/state != "RUNNING"`, кроме свежего `PROVISIONING`: время от `created_unix` кластера до `NowUtc` меньше `ProvisioningGraceSec=60` | Проверить состояние инстанса и docker-хоста, при необходимости пересоздать/добавить инстанс через S3-раздел |
| `s3-endpoints-missing` | critical | Active-кластер с ≥1 инстансом, ключ `endpoints` отсутствует или пуст | Проверить завершение provisioning и диагностику воркера: у клиентов нет точки дискавери |
| `s3-connectivity-degraded` | warning | `connectivity.state == "DEGRADED"` | Проверить пары со статусом `offline` в матрице `links`, сеть контура и репликационные серты |
| `s3-connectivity-down` | critical | `connectivity.state == "DOWN"` | Восстановить сеть/ноды по `links` либо пересобрать граф репликации, затем запросить зонд |
| `s3-sync-lagging` | warning | `sync.state == "LAGGING"` | Наблюдать догон по `sync.pairs`, проверить каналы и нагрузку репликации |
| `s3-sync-diverged` | critical | `sync.state == "DIVERGED"` | Проверить расхождение `missing`/`extra`, восстановить данные из живых инстансов/backfill |
| `s3-sync-stale` | warning | Active-кластер с RUNNING-нодами, `sync` отсутствует или `NowUtc - checked_unix > SyncStaleSec=300` | Проверить цикл зондов воркера, запросить внеплановый зонд `POST /api/s3/clusters/{c}/sync-probe` |
| `s3-node-disk-usage-high` | warning | `usage.used_bytes / usage.total_bytes > DiskUsagePercent/100` (при `total_bytes > 0`) либо `usage.used_bytes > resources.disk`-декларации (`GiB × 1024³`) | Увеличить декларацию `disk` мутацией ресурсов либо освободить данные инстанса |
| `s3-nodes-same-host` | warning | ≥2 нод кластера с одинаковым непустым `placed_on` | Переразместить инстанс добавлением на другой хост (перепривязка на месте запрещена) |
| `s3-node-not-in-mesh` | warning | Нода Active-кластера не встречается ни в одной паре `links` (`a`/`b`) | Добавить пары через `PUT /api/s3/clusters/{c}/links`, затем запросить зонд |
| `s3-key-malformed` | warning | `snapshot.ParseErrors` содержит запись с ключом `/s3/clusters/` | Проверить повреждённый ключ и исправить его воркером; панель не подменяет и не перезаписывает значение |
| `worker-api-unreachable` | critical | `snapshot.S3WorkerAddressesKnown && snapshot.S3WorkerActiveAddresses.Count == 0` (`S3WorkerAddressesKnown = true` только при успешном ответе канала 1 — нет `ACTIVE`-адресов `s3worker`, мутации канала 2 отдают 503; при отказе канала 1 в тике, включая первый тик при `previous == null`, сохраняются прежние `S3WorkerAddressesKnown`/`S3WorkerActiveAddresses`, провалы адресов не известны, алерт не поднимается, [m-worker-address-failover.md](m-worker-address-failover.md)) | Проверить воркеры `s3worker` и канал 1; после восстановления алерт снимается успешным тиком канала 1 |

## 3. Исключение: ротационные алерты

`arch/s3worker/08-operability.md` §4 и `pg` §12.4 (именами файлов в тексте без
ссылок) описывают `s3-rotation-pending` и `s3-rotation-stale`, но они в каталог
панели **не переносятся**: их источник `/s3worker/rotations/<C>` относится к
координации воркера, которую панель не читает
(`arch/s3-clusters/09-panel.md` §1, именем файла в тексте без ссылки). Живая
заявка ротации видна через `POST /api/s3/clusters/{c}/rotations` и проекцию
домена.
