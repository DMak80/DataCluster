# S3Worker: жизненный цикл кластера

Уровень 3. Функция «жизненный цикл»: создание кластера, демонтаж, надзор
инстансов и bucket'ы инстансов. Родитель — [README.md](README.md); соседи —
[01-placement.md](01-placement.md), [03-node-scaling.md](03-node-scaling.md),
[04-security.md](04-security.md), [08-operability.md](08-operability.md);
дочерний уровень 4 — [processes/enums.md](processes/enums.md),
[processes/a-provisioning.md](processes/a-provisioning.md),
[processes/b-deprovisioning.md](processes/b-deprovisioning.md),
[processes/c-node-supervisor.md](processes/c-node-supervisor.md).
Контракт ключей домена — [../s3-clusters/02-keys.md](../s3-clusters/02-keys.md);
правило транспорта — [../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1.

Все операции чтения, записи и удаления домена `/s3/clusters/**` и
`/s3worker/**` выполняет воркер исключительно через три операции секции
`/api/s3worker/*` EtcdNode (`POST /api/s3worker/settings`,
`POST /api/s3worker/settings/read`, `POST /api/s3worker/settings/delete`) по
mTLS с клиентским сертом CN `s3worker`; прямого etcd-клиента у воркера нет,
EtcdNode проверяет только границы префиксов и формат запроса. Томбстоуны и
мягкое удаление в домене не применяются: удаление — физическое, по точным
префиксам ([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1, §3).

## 1. Состояния кластера и инстанса

- `config.state=NOT_INITIALIZED` — заявка панели на создание; `TO_REMOVE` —
  заявка на полный демонтаж; отсутствие `state` — Active-кластер; незнакомое
  значение — толерантно Active. Полная таблица состояний кластера и семантика
  полей `config` — [processes/enums.md](processes/enums.md) §2 и
  [../s3-clusters/02-keys.md](../s3-clusters/02-keys.md) §1.
- Состояния инстанса (`NOT_INITIALIZED`, `PROVISIONING`, `RUNNING`,
  `UNREACHABLE`, `REMOVING`, `TO_REMOVE`), полная таблица всех значений и их
  владельцы — [processes/enums.md](processes/enums.md) §1; процессы не трогают
  инстансы в состояниях `TO_REMOVE`/`REMOVING`/`NOT_INITIALIZED`/`PROVISIONING`
  чужих процессов.
- Заявки создания/удаления кластера приходят через прикладную API воркера
  ([07-api.md](07-api.md)) и записываются в домен воркером через
  `POST /api/s3worker/settings`; чтение настроек перед каждым тиком —
  `POST /api/s3worker/settings/read`.

## 2. Создание кластера (A)

От `NOT_INITIALIZED` до рабочего кластера: резолв placement всех инстансов и
portalloc (под глобальным клэймом `/s3worker/locks/portalloc`), выпуск
per-cluster секретов и репликационного PKI, создание volume и контейнеров
`s3w-<C>-<I>`, ожидание health-грани, создание bucket'ов на каждом инстансе,
доводка состава mesh по `links`, публикация `endpoints` и снятие
`config.state`. Кластер с нулём инстансов проходит docker-пустые фазы
(etcd-операции: секреты, снятие `state`; `endpoints` не пишется).
`TO_REMOVE`, пришедший посреди provisioning, безопасно прекращает процесс.

Проверка полноты спец-пары `S3W_ETCD_BACKUP_*` при создании etcd-backup
кластера — защита вглубину (основная валидация — 422 в API воркера);
подстановка ключа `backups` из спец-пары env —
[04-security.md](04-security.md) §1,
[../s3-clusters/06-secrets.md](../s3-clusters/06-secrets.md) §1.
Факты и декларации хранятся в etcd только через `POST /api/s3worker/settings`;
`endpoints` — DNS-имена `<dns-имя>:9000` ([01-placement.md](01-placement.md) §4).

Точные фазы P0–P5, условия ожиданий и идемпотентность —
[processes/a-provisioning.md](processes/a-provisioning.md).

## 3. Демонтаж кластера (B)

От `TO_REMOVE` до чистого etcd и снесённых docker-объектов; порядок —
**сначала docker, потом etcd**:

1. Сносятся контейнеры и volume данных `s3w-<C>-*` на всех хостах
   `Hosts[]` конфигурации (атрибутированная чистка только объектов кластера).
2. Удаляются доменные ключи `/s3/clusters/<C>/` целиком и координация кластера
   `/s3worker/*/<C>` — заявки, журналы работ (`work/<C>`), заявки ротации
   (`rotations/<C>`), заявки зонда (`probes/<C>`) и прочие записи кластера не
   переживают удаление: демонтаж не оставляет томбстоунов.
3. Удаление выполняется `POST /api/s3worker/settings/delete` с телом
   `{"prefixes":[...]}` — **удаление по точным префиксам** (префикс, равный
   ключу, удаляет этот ключ), непустой массив, префиксы с ведущим `/` строго
   внутри `/s3/clusters/` и `/s3worker/`; ответ `{"deleted":<int>}` — число
   удалённых ключей. Любая невалидная запись отклоняет запрос целиком (400);
   границы префиксов и формат проверяет EtcdNode, семантику задаёт воркер
   ([../s3-clusters/01-transport.md](../s3-clusters/01-transport.md) §1).
   В операциях домена воркер использует `POST /api/s3worker/settings/read`
   для сверки состава перед удалением и `POST /api/s3worker/settings` для
   фиксации прогресса в журнале до начала деструктивных действий.

Снос кластера уничтожает данные бэкапов его инстансов — осознанное действие
оператора (панель — confirm); фиксируется в рисках
([08-operability.md](08-operability.md) §6).

Точные шаги X0–X3 — [processes/b-deprovisioning.md](processes/b-deprovisioning.md).

## 4. Надзор инстансов (C)

Постоянная сверка декларации с фактом docker и health-пробой каждой ноды:

- **снесённый или остановленный контейнер** (положительное свидетельство
  инспекции) — пересоздание на том же хосте (`placed_on` фиксирован): volume
  сохраняется (данные и targets/cursors репликации не теряются),
  PKI-материал переиспользуется из etcd;
- **расхождение лимитов** живого контейнера cpu/mem с декларацией
  `nodes/<I>/resources` — пересоздание с лимитами декларации (docker не меняет
  лимиты живого контейнера; `disk` не сверяется);
- **молчание** health-грани дольше `NodeDeadSec` — `state=UNREACHABLE` без
  деструктива (флап ≠ смерть);
- **сбор `usage`** (гейт `HealthIntervalSec` по `updated_unix`) — занятость
  диска платформенной админ-грани → ключ `nodes/<I>/usage`: квота-наблюдение
  `resources.disk` и алерты панели;
- **переход в `RUNNING`** — по зрячей health-пробе, включая инстанс,
  оставленный чужим provisioning.

Инварианты: **одно пересоздание за тик**, слепая инспекция (docker-хост
молчит) — ошибка тика без пересозданий вслепую, отсутствие/битость
`secrets`-ключа — диагностический отказ с отложенным пересозданием. Данные
инстанса надзор никогда не уничтожает. Все чтения/записи состояний — через
`POST /api/s3worker/settings/read`, `POST /api/s3worker/settings` и
`POST /api/s3worker/settings/delete` EtcdNode.

Правила проб, порогов и восстановления адресов —
[processes/c-node-supervisor.md](processes/c-node-supervisor.md).

## 5. Bucket'ы инстансов

На каждом инстансе воркер поддерживает bucket per-install `S3Worker:Bucket`
— имя берётся из `/settings/s3worker/bucket` (`etcd-<installationId>`,
записанного EtcdNode при создании воркера и прочитанного через канал 3;
файл `arch/etcdnode/11-workers.md` §5 упоминается именем без ссылки),
и — у etcd-backup кластера — фиксированный etcd-слепковый bucket
`etcd-backups` (имя-константа, одинаковое на всех установках; потребитель —
агент EtcdNode `EtcdBackupTargetResolver`, файл
`arch/etcdnode/02-snapshots.md` §1, именем файла в тексте без ссылки).
Создание — идемпотентное `CreateBucket` root-кредом из `secrets`-ключа
(права admin): exists → пропуск; выполняется в provisioning и при добавлении
инстанса ([03-node-scaling.md](03-node-scaling.md) §1,
[../s3-clusters/05-platform.md](../s3-clusters/05-platform.md) §2).
