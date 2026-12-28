# A. ProvisioningProcess (P0–P5)

Уровень 4. Создание кластера от заявки `config.state=NOT_INITIALIZED` до
Active-кластера. Родитель — [жизненный цикл кластера](../02-cluster-lifecycle.md) §2;
модель размещения — [размещение](../01-placement.md) §3–§4; секреты и PKI —
[безопасность](../04-security.md) §1–§3; доводка mesh —
[доводка mesh](../05-mesh-governance.md) и [G](g-mesh-governance.md);
все состояния и переходы — [enums.md](enums.md);
механизм клэймов на обычных ключах — [J](j-worker-leader-election.md).

Транспорт домена — только секция `/api/s3worker/*` EtcdNode по mTLS с
клиентским сертом CN `s3worker` (полный набор из пяти операций:
`POST /api/s3worker/settings`, `POST /api/s3worker/settings/read`,
`POST /api/s3worker/settings/delete`, `POST /api/s3worker/heartbeat`,
`POST /api/s3worker/server-cert` с `{"instance":"<id>"}`). Домен `/s3/clusters/**`
и `/s3worker/**` в этом процессе читается через `POST /api/s3worker/settings/read`
(polling без watch) и пишется батчами через `POST /api/s3worker/settings`;
удаление доменных ключей в provisioning не требуется, при демонтаже выполняет
[B](b-deprovisioning.md) через `POST /api/s3worker/settings/delete`. Прямого
etcd-клиента у воркера нет: EtcdNode проверяет только границы префиксов и
формат запроса, семантику задаёт воркер (форматы операций —
`arch/s3-clusters/01-transport.md` §1, именем файла в тексте без ссылки).

## Фазы P0–P5 и переходы

```text
P0 клэйм <C> на обычном ключе (TTL 15 с по since_unix через канал 3,
   [J](j-worker-leader-election.md)) + journal(op=provision, phase=started) через
   /api/s3worker/settings + снапшот P12 «до» (чтение префиксов
   /s3/clusters/<C>/ и /s3worker/*/<C> через /api/s3worker/settings/read);
   перечитка config через /api/s3worker/settings/read: TO_REMOVE посреди
   provisioning — безопасная остановка (phase=aborted-state-changed,
   клэйм жив), управление передаётся [B](b-deprovisioning.md)
P1 план: чтение config, nodes/<I>/placement, nodes/<I>/resources,
   links через /api/s3worker/settings/read; резолв placement всех инстансов
   (селектор → кандидаты → least-loaded + tie-break по имени → placed_on)
   и закрепление portalloc — под глобальным клэймом
   /s3worker/locks/portalloc ([01-placement.md](../01-placement.md) §3–§4):
   в /s3worker/portalloc/<C> фиксируется {"<I>":{"dns":"<dns-имя>","s3":9000}}
   для DNS-имени s3w-<C>-<I> в /settings/docker/network и логического
   контейнерного S3-порта 9000 (публикаций на docker-хост нет);
   не взял клэйм → journal waiting-portalloc-lock (InProgress, следующий тик);
   для etcd-backup кластера (config.etcd_backup=true) — проверка полноты
   спец-пары env S3W_ETCD_BACKUP_ACCESSKEY / S3W_ETCD_BACKUP_SECRETKEY
   ([04-security.md](../04-security.md) §1; гвард API создания уже отсёк
   неполную пару кодом 422, защита вглубину: неполная → permanent-отказ
   фазы invalid-secrets);
   0 инстансов — фазы P2(docker)–P4 пустые (нет docker-мутаций);
   journal phase=planned
P2 ensure per-cluster secrets (put-if-absent, [04-security.md](../04-security.md) §1;
   для etcd-backup кластера ключ backups подставляется из спец-пары env
   S3W_ETCD_BACKUP_* через /api/s3worker/settings) — выполняется и для
   0-инстансовых кластеров (операция домена); отказ, включая неполноту
   спец-пары env, → journal-отказ ensure-secrets (rejected, ретрай тиком);
   Ensuring per-cluster secrets идёт через шов `IClusterSecretsProvider.EnsureAsync`
   (put-if-absent); до подключения `ClusterSecretsStore` (этап 10) stage-9
   реализация возвращает `Success(null)` + journal-диагностику `secrets-deferred`
   без записи ключа `secrets`, P2 продолжает и P5 публикует `endpoints`;
   этап 10 подключает `Ensure` без правки автомата A (источник контракта
   `ClusterSecretsStore` — [04-security.md](../04-security.md) §1);
   далее на каждый инстанс: ленивый выпуск PKI (put-if-absent: pki/ca +
   pki/orchestrator, затем nodes/<I>/pki, [04-security.md](../04-security.md) §2),
   volume данных s3w-<C>-<I>-data → /data (OWNS3_DATA_DIR=/data),
   контейнер s3w-<C>-<I> образа owns3:dev в единой сети
   /settings/docker/network (env — [04-security.md](../04-security.md) §3,
   лимиты cpu/mem из nodes/<I>/resources, S3-порт 9000 из portalloc) +
   запись nodes/<I>/state=PROVISIONING через /api/s3worker/settings
   до docker-мутации; существующий контейнер (re-run) — сверка факта
   и пропуск; journal-фаза на инстанс
P2.5 ждать health всех инстансов (бюджет NodeBootSec, транзиент-толерантный
   цикл по DNS-имени s3w-<C>-<I>:9000 в /settings/docker/network;
   не готово — journal waiting-nodes, InProgress, следующий тик)
P3 bucket'ы на каждом инстансе — идемпотентно (exists → пропуск;
   CreateBucket root-кредом из secrets-ключа): пер-инстал S3Worker:Bucket
   на каждом инстансе и для etcd-backup кластера дополнительно
   фиксированный etcd-слепковый etcd-backups
   ([жизненный цикл кластера](../02-cluster-lifecycle.md) §5);
   отказ → journal-фаза с last_error, ретрай тиком
P4 доводка состава mesh по links ([05-mesh-governance.md](../05-mesh-governance.md),
   [G](g-mesh-governance.md)) — deny-доведение + join недостающих пар
   (endpoint http://<dns-имя>:9000) + снос лишних target-записей;
   links пуст / 0 инстансов — no-op; отказ P4 НЕ отказ provisioning'а:
   journal waiting-mesh, P5 продолжает (состав mesh доведёт Active-G)
P5 put endpoints (строка "<dns-имя>:9000,<dns-имя>:9000,…"; 0 инстансов —
   ключ НЕ пишется: endpoints существует ⟺ ≥1 инстанс) + config:
   запись канонического JSON без поля state через /api/s3worker/settings
   (сверка mod_revision прочитанного значения; проигрыш RMW → повтор тика);
   снапшот P12 «после»; journal done; клэйм снимается явно через
   POST /api/s3worker/settings/delete (не ждём TTL)
```

## Идемпотентность, отказы и диагностика

- Каждый шаг перепроверяет факт (контейнер есть? health отвечает? bucket
  существует? запись portalloc уже закреплена? `state` уже снят?);
  journal-before-manipulations: запись фазы и смена `state` до docker-мутации.
- Отказ между фазами — повтор тика по journal-фазе; все координационные значения,
  клэймы на обычных ключах (TTL 15 с по since_unix через канал 3,
  [J](j-worker-leader-election.md)), журнал и portalloc хранятся в etcd, поэтому
  takeover после истечения TTL продолжает с записанной фазы без
  двойного контроллера.
- Waiting-фазы (`waiting-portalloc-lock`, `waiting-nodes`, `waiting-mesh`)
  помечают InProgress и не затирают маркер начатой мутации; отказы
  (`rejected`, `invalid-secrets`, `ensure-secrets`, `aborted-state-changed`)
  несут `last_error` без значений секретов.
- Клэйм `<C>` жив на всём протяжении мутации, критические шаги — после живой
  сверки клэйма; потеря владения (истечение TTL по since_unix) прерывает
  исполняющийся тик ([J](j-worker-leader-election.md)).
- Переход в Active-ветку после `done` — [C](c-node-supervisor.md);
  последующее добавление инстанса — [D](d-add-node.md); ротация кредов —
  [H](h-credentials-rotator.md); полный демонтаж — [B](b-deprovisioning.md).
