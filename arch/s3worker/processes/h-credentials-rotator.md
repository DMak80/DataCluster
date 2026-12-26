# H. SecretRotator (ротация клиентских кредов, H0–H5)

Уровень 4. Rolling-ротация клиентских кредов кластера (root-пара + access
keys). Родитель — [безопасность](../04-security.md) §4; соседи —
[enums.md](enums.md) §3 (единственная таблица `op`),
[A](a-provisioning.md), [C](c-node-supervisor.md),
[D](d-add-node.md), [E](e-remove-node.md),
[F](f-sync-probe.md), [G](g-mesh-governance.md).

## Связи и источники

Заявка `/s3worker/rotations/<C>` (формат
`{"requested_unix":T,"requested_by":"<id>"}` — `arch/s3-clusters/08-coordination.md`
§1, именем файла в тексте без ссылки) подаётся через прикладную операцию
`POST /api/s3/clusters/{c}/rotations` (`arch/s3worker/07-api.md` §1, именем файла
в тексте без ссылки); исполняется держателем клэйма `<C>` (обычный ключ,
TTL 15 с по `since_unix` через канал 3, [J](j-worker-leader-election.md)).
**Эксклюзивная ветка тика** (`arch/s3worker/08-operability.md` §1, именем файла
в тексте без ссылки): надзор [C](c-node-supervisor.md), добавление [D](d-add-node.md),
вывод [E](e-remove-node.md) и доводка [G](g-mesh-governance.md) в этом тике не
идут (дисциплина «одно пересоздание за тик»). Journal — `op=rotate-secrets`
([enums.md](enums.md) §3). Заявки нет — ветка не активна (no-op).

Транспорт домена — только секция `/api/s3worker/*` EtcdNode по mTLS с
клиентским сертом CN `s3worker`: чтение `secrets`, `config`, `nodes/<I>/state`,
`resources`, `placed_on`, portalloc и журнала — через
`POST /api/s3worker/settings/read`, запись `secrets`, `state` и журнала —
атомарным батчем через `POST /api/s3worker/settings`, удаление заявки — через
`POST /api/s3worker/settings/delete`. Прямого etcd-клиента у воркера нет;
EtcdNode проверяет только границы префиксов и формат запроса, семантику задаёт
воркер (`arch/s3-clusters/01-transport.md` §1, именем файла в тексте без ссылки).
Контракт форматов `secrets` и `pki/*` — `arch/s3-clusters/06-secrets.md` §1
именем файла в тексте без ссылки; `ClusterSecretsStore` и сборка env —
`arch/s3worker/04-security.md` §1, §3 (именем файла в тексте без ссылки).

## Состояния и переходы H0–H5

```text
H0 заявка: заявки /s3worker/rotations/<C> нет — no-op (journal не пишется);
   все мутации — только под живым клэймом <C>. Повторная заявка при живой
   (ротация ещё идёт) — идемпотентный 200 без перезаписи.
H1 чтение per-cluster secrets через /api/s3worker/settings/read (TryRead):
   отсутствие / битость / неполнота → journal invalid-secrets (заявка жива;
   оператор чинит кластер; тихая перегенерация запрещена, значения секретов
   в диагностику и last_error НЕ попадают), ретрай следующим тиком.
H2 однократность перевыпуска — по journal-маркеру: фаза `reissued` или
   `rotated-*` означает, что перевыпуск уже состоялся; дальнейшие тики
   доводят инстансы к ТЕКУЩИМ значениям secrets-ключа. Повторный перевыпуск
   каждым тиком обнулял бы rolling. Фазы ДО решения о перевыпуске не пишутся,
   иначе затёрли бы маркер; переход к H3 только если маркера нет.
H3 нет маркера: генерация новых root+ключей и атомарная замена secrets-ключа
   целиком через POST /api/s3worker/settings (txn по mod_revision,
   [безопасность](../04-security.md) §1); для etcd-backup кластера
   (config.etcd_backup=true) клиент backups НЕ генерируется, а подставляется
   из спец-пары env воркера S3W_ETCD_BACKUP_ACCESSKEY /
   S3W_ETCD_BACKUP_SECRETKEY (полнота проверена при создании кластера и
   fail-fast старта). Проигрыш RMW → journal waiting-secrets, заявка жива,
   следующий тик; успех → journal reissued.
H4 обход инстансов по Ordinal, по одному за тик (journal `rotated-<node>`):
   - env контейнера совпадает с НОВЫМ secrets-ключом по ПОЛНЫМ значениям
     (root-пара + каждый OWNS3_ACCESS_KEYS__<i>__{ACCESSKEY,SECRETKEY,POLICY}
     и отсутствие лишних индексов): инстанс уже на новом профиле. Если
     state ≠ RUNNING — health-проба по DNS-имени инстанса из portalloc
     (http://<dns-имя>:9000 в единой сети /settings/docker/network,
     контейнерный S3-порт 9000); не ожил → journal waiting-node (следующая
     нода не трогается), ожил → запись state=RUNNING через
     /api/s3worker/settings; далее следующий инстанс.
   - env расходится: снос контейнера БЕЗ volume (данные объектов живы,
     volume s3w-<C>-<I>-data с OWNS3_DATA_DIR=/data сохраняется) →
     EnsureClusterPki/EnsureNodePki (материал переиспользуется из etcd;
     отказ → journal waiting-pki) → env из НОВОГО secrets-ключа и PKI →
     контейнер с теми же лимитами и адресом (DNS-имя из portalloc,
     /settings/docker/network) → запись state=PROVISIONING через
     /api/s3worker/settings до docker-мутации → journal rotated-<node>;
     выход (одна нода за тик). Перевод в RUNNING — зрячей health-пробой
     надзора [C](c-node-supervisor.md).
H5 все инстансы приведены к новому env: удаление заявки одной операцией
   POST /api/s3worker/settings/delete (точный префикс
   /s3worker/rotations/<C>, {"deleted":<int>}) + journal done.
```

## Итоговые переходы и границы

Цикл: `H0 → H1 → H2 → H3 → H4 → H5 → H0`; при отказе H1 — `invalid-secrets`,
при проигрыше RMW H3 — `waiting-secrets`, при отказе PKI H4 — `waiting-pki`,
при неожившей ноде — `waiting-node`, каждый раз с ретраем следующего тика.
Повтор тика доигрывает по journal-фазе и фактической env-сверке (рестарт
воркера посреди rolling безопасен); takeover — по тому же маркеру
(`arch/s3worker/08-operability.md` §2, именем файла в тексте без ссылки).

Заявка не снимается по возрасту: начатая ротация доводится тиками, снятие —
только по завершении (H5); journal-маркер однократности исключает повторный
перевыпуск значений. Отказ между шагами безопасен: `secrets` заменён атомарно,
инстансы доводятся следующими тиками; инстанс, ещё не пересозданный, работает
со старыми значениями, расхождение закрывает rolling. Значения секретов,
включая `S3W_ETCD_BACKUP_*`, в журнал, API, UI и диагностику не попадают
(фазы отказа несут `last_error` без значений;
[enums.md](enums.md) §3).
