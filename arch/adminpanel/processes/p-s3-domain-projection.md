# P. Проекция S3-домена в снапшоте панели

Уровень 4. Отдельный процесс толерантного разбора проекции `/s3/clusters/**`
в `EtcdSnapshot.S3Clusters` и изоляции секретов. Родитель —
[../03-panels.md](../03-panels.md); сосед —
[../02-etcd-contract.md](../02-etcd-contract.md). Таблица DTO —
[../03-panels.md](../03-panels.md) §2; каталог алертов —
[q-s3-alerts.md](q-s3-alerts.md) §2.

## 1. Источник и состав проекции

- Источник — `POST /api/admin-panel/keys` EtcdNode с префиксом
  `/s3/clusters/` (канал 1, read-only,
  [../02-etcd-contract.md](../02-etcd-contract.md) §2, §5). Панель в etcd
  домена S3 не пишет ничего; единственный писатель — S3Worker.
- Ключи группируются по `/s3/clusters/<C>/`, где `<C>` соответствует
  `^[a-z][a-z0-9_]{0,62}$`. Разбираются известные ключи: `config`, `secrets`,
  `nodes/<I>/{placement,resources,state,placed_on,usage}`, `links`,
  `denylist`, `endpoints`, `connectivity`, `sync`. Форматы и семантика ключей —
  `arch/s3-clusters/02-keys.md` §1–§3, статусы наблюдения —
  `arch/s3-clusters/03-observation-statuses.md` §1 (именами файлов в тексте
  без ссылок; форматы здесь не дублируются).
- Ключи `pki/**` и `nodes/<I>/pki` не разбираются и не сохраняются; из
  `secrets` извлекаются только `root_user` и
  `access_keys[].{name,policy}`. `root_password`, `access_key`, `secret_key`,
  `key_pem`, `client_ca_key_pem`, `client_ca_pem` и материалы PKI не попадают
  в снапшот, API, UI и логи панели
  ([../02-etcd-contract.md](../02-etcd-contract.md) §2, §4).
- `state` в `config`: отсутствие поля = Active-кластер; `NOT_INITIALIZED` и
  `TO_REMOVE` — невыполненные заявки (питают алерты `s3-*`).

## 2. Состояния и переходы

Единственная таблица всех состояний разбора проекции; все условия и действия:

| Состояние | Описание и условие | Действие | Переход |
|---|---|---|---|
| `EMPTY` | Префикс `/s3/clusters/` вернул 0 ключей либо нет ни одного кластера с валидным именем `<C>` | `EtcdSnapshot.S3Clusters = []`, `unknownKeys = 0`, `parseError` нет; тик завершается успешно | `PARSED` / `UNKNOWN_KEYS` / `PARSE_ERROR` / `SECRET_KEYS_IGNORED` при появлении ключей; `STALE` при отказе тика |
| `PARSED` | Все ключи `/s3/clusters/<C>/` известны и разобраны, неизвестных ключей и полей нет, битый JSON отсутствует | Разобранные кластеры попадают в `EtcdSnapshot.S3Clusters`, секреты и PKI изолированы; алерты `s3-*` вычисляются по проекции ([q-s3-alerts.md](q-s3-alerts.md) §2) | `UNKNOWN_KEYS` при появлении неизвестного ключа/поля; `PARSE_ERROR` при битом JSON; `SECRET_KEYS_IGNORED` при появлении `pki/**` или `nodes/<I>/pki`; `STALE` при отказе тика |
| `UNKNOWN_KEYS` | Встречен неизвестный ключ внутри `/s3/clusters/<C>/` или новое поле JSON в известном ключе | Ключ/поле не ломает тик: счётчик `unknownKeys` увеличивается, известные данные разбираются; значения неизвестных секретных полей не логируются | `PARSED` при исчезновении неизвестных ключей/полей; `PARSE_ERROR` при битом JSON известного ключа; `STALE` при отказе тика |
| `PARSE_ERROR` | Значение известного ключа `/s3/clusters/<C>/` — битый JSON или несоответствующее ожидаемому типу | В `EtcdSnapshot.ParseErrors` добавляется `KeyParseError(key, reason)` без падения тика; нечитаемое значение не подменяется и не перезаписывается в etcd; алерт `s3-key-malformed` ([q-s3-alerts.md](q-s3-alerts.md) §2) | `PARSED` / `UNKNOWN_KEYS` после исправления значения; `STALE` при отказе тика |
| `SECRET_KEYS_IGNORED` | В ответе присутствуют `pki/**`, `nodes/<I>/pki` либо секретные поля `root_password`, `access_key`, `secret_key` | Ключи и поля отбрасываются до сохранения в снапшот; в `S3Clusters` остаются только `root_user` и `access_keys[].{name,policy}`; значения не логируются; в `unknownKeys` эти ключи не засчитываются | `PARSED` / `UNKNOWN_KEYS` / `PARSE_ERROR` по итогам разбора остальных ключей; `STALE` при отказе тика |
| `STALE` | Отказ тика (EtcdNode API недоступен, ошибка чтения `keys` или несоответствие контракту ответа) | Прежний `EtcdSnapshot` (включая `S3Clusters`) сохраняется без изменений, UI показывает бейдж возраста данных; `GET /api/s3/*` продолжают читать прежнюю проекцию | `EMPTY` / `PARSED` / `UNKNOWN_KEYS` / `PARSE_ERROR` / `SECRET_KEYS_IGNORED` на следующем успешном тике (ретрай тика, [../02-etcd-contract.md](../02-etcd-contract.md) §5) |

## 3. Правила толерантности

- `unknownKeys`-толерантность: неизвестные ключи внутри `/s3/clusters/` и
  новые поля JSON не ломают тик, фиксируется счётчик `unknownKeys`;
  парсеры читают только известные поля.
- Битый JSON превращается в `parseError`-запись без исключения и без падения
  тика; панель не подменяет нечитаемое значение и не пишет исправление в etcd
  домена.
- Отсутствие `state` в `config` означает Active-кластер; состояния инстансов и
  статусы связности/синхронности читаются по их собственным ключам.
- Значения секретов и PKI не разбираются, не сохраняются и не логируются ни при
  одном из состояний.
