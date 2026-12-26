# K. Выпуск и выдача серверного серта воркера

Уровень 4. Отдельный процесс выпуска серверного серта воркера типа по запросу
панели и выдачи его воркеру по mTLS. Контракт ключей и параметры выпуска —
[../00-etcd-contract.md](../00-etcd-contract.md) §1–§2; API —
[../07-api.md](../07-api.md) §2; redaction —
[../09-api-sections.md](../09-api-sections.md) §5; состояния —
[enums.md](enums.md) §13.

## 1. Исполнитель, вход и запреты

- **Генерация** — только лидер под `/etcd/leader` по запросу панели
  `POST /api/admin-panel/workers/{type}/server-cert`
  ([../07-api.md](../07-api.md) §2).
- **Выдача** — API-обработчик секции `s3worker` по
  `POST /api/s3worker/server-cert` через установленный mTLS-канал
  (CN `s3worker`).
- **Вход** — `/workers/api_tls/etcdnode` (`client_ca_pem`,
  `client_ca_key_pem`), `/workers/api_tls/servers/<type>`; **выход** — только
  `/workers/api_tls/servers/<type>`.
- Единственное место параметров выпуска, SAN-набора и запрета отдачи закрытого
  CA-материала — [../00-etcd-contract.md](../00-etcd-contract.md) §1–§2;
  процесс на него ссылается без пересказа и сверяет ключ с этим каноном.

## 2. Состояния и переходы

Полная таблица состояний — [enums.md](enums.md) §13; ниже все условия и
переходы.

| Состояние | Условие | Действие | Переход |
|---|---|---|---|
| `NOT_GENERATED` | Ключа `/workers/api_tls/servers/<type>` нет | Панель `POST` инициирует выпуск; `POST /api/s3worker/server-cert` — 404/409, воркер повторяет | `VALID` либо `CA_MISSING`/`GENERATION_FAILED` |
| `CA_MISSING` | `client_ca_key_pem` отсутствует или не парсится | Лог «выпуск невозможен» без значений, 503; повтор `POST` панели; решение принимается по факту ключа на каждый запрос | `VALID` |
| `GENERATION_FAILED` | Ошибка выпуска/записи; существующий ключ не меняется | 503; повтор `POST` панели; решение принимается по факту ключа на каждый запрос | `VALID` |
| `VALID` | Парсится, не истёк, EKU `serverAuth`, подпись совпадает с `client_ca_pem`, SAN покрывает канонический набор | Повтор `POST` панели идемпотентен (`generated:false`); `POST /api/s3worker/server-cert` → выдача | `ISSUED` |
| `INVALID` | Битый PEM / истёк / неверный EKU / чужой CA / SAN не покрывает имена контейнеров | Перевыпуск с новым `updated_unix` и `generated:true` | `VALID` либо `GENERATION_FAILED` |
| `ISSUED` | Воркер получил `cert_pem`, `key_pem`, `ca_pem` = `client_ca_pem`, `updated_unix` | Состояние etcd не меняется | `VALID` |

## 3. Идемпотентность, takeover и redaction

Решение по факту ключа на каждый запрос; конкурентную генерацию исключает
единый лидер-клейм `/etcd/leader`; новый лидер после takeover пересчитывает
состояние по ключу. Панель получает `type`, `generated`, `updated_unix` без
закрытого ключа ([../09-api-sections.md](../09-api-sections.md) §5); выдача
`cert_pem`/`key_pem` — только по валидному клиентскому серту `s3worker`
([../07-api.md](../07-api.md) §2). Публичный `client_ca_pem` выдаётся для
доверия по правилу [../00-etcd-contract.md](../00-etcd-contract.md) §1.

## 4. Доверие на API воркера

Серверный серт принимает клиентские серты от того же CA, включая существующий
серт панели без перевыпуска
([../09-api-sections.md](../09-api-sections.md) §3); `:8080` S3Worker — mTLS.
`/healthz`, `/metrics` воркера — открытая грань по источнику
`../pg/arch/s3worker/07-api.md` (имя файла приведено в тексте, ссылка вне
иерархии канона не ставится).
