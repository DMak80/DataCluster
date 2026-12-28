# D. AddNodeProcess (D0–D7)

Уровень 4. Подъём инстанса в Active-кластере по заявке панели. Родитель —
[масштабирование](../03-node-scaling.md) §1; модель размещения и адресация —
[размещение](../01-placement.md) §3–§4; секреты и PKI —
[безопасность](../04-security.md) §1–§3; бакеты инстанса —
[жизненный цикл кластера](../02-cluster-lifecycle.md) §5; прикладная операция
заявки — [HTTP API](../07-api.md) §1; таблицы состояний и `op` —
[enums.md](enums.md) §1, §3. Соседи — [A](a-provisioning.md),
[C](c-node-supervisor.md), [E](e-remove-node.md), [G](g-mesh-governance.md).
Контракт ключей `/s3/clusters/<C>/` задан в `arch/s3-clusters/02-keys.md` §1,
форматы координационных значений — в `arch/s3-clusters/08-coordination.md` §1
(именами файлов в тексте без ссылок).

Транспорт домена — только секция `/api/s3worker/*` EtcdNode по mTLS с
клиентским сертом CN `s3worker` (пять операций: `POST /api/s3worker/settings`,
`POST /api/s3worker/settings/read`, `POST /api/s3worker/settings/delete`,
`POST /api/s3worker/heartbeat`, `POST /api/s3worker/server-cert` с
`{"instance":"<id>"}`). Заявка `nodes/<I>/state=NOT_INITIALIZED` приходит через
прикладную операцию API воркера и записывается воркером в `/s3/clusters/<C>/`
через `POST /api/s3worker/settings`; чтение домена — polling по точным префиксам
через `POST /api/s3worker/settings/read`. Прямого etcd-клиента у воркера нет:
EtcdNode проверяет только границы префиксов и формат запроса, семантику задаёт
воркер.

## Состояния и переходы D0–D7

```text
D0 заявки: NOT_INITIALIZED (могло быть несколько за один тик — по одной за
   вызов) И PROVISIONING-инстансы кластера (резюм: надзор [C](c-node-supervisor.md)
   идёт в тике раньше D и переводит живой контейнер PROVISIONING → RUNNING —
   заявка исчезает из вида, а финальное окно D7 (endpoints + config.nodes)
   осталось невыполненным; резюм по journal(op=add-node, phase=started) добивает
   D7 без повторных docker-мутаций); заявок нет — no-op.
   За тик доводится ОДИН инстанс (одна docker-мутация за тик); повторный
   проход идемпотентен по факту.
D1 гварды ДО мутаций (journal-отказ guard-limit / rejected, без мутаций):
   - уникальность имени <I> в кластере (API-валидация + проверка фактического
     состава; коллизия → 409 на приёме заявки);
   - предел состава 1..9 по фактическому числу инстансов, включая заявки
     (journal-отказ guard-limit);
   - кластер Active (отсутствие config.state — [enums.md](enums.md) §2;
     заявка на демонтаж кластера уходит [B](b-deprovisioning.md));
   - один инстанс за тик.
   Отказ оставляет заявку живой, ретрай тиком.
D2 journal(op=add-node, phase=started) + снапшот P12 «до» (чтение префиксов
   /s3/clusters/<C>/ и /s3worker/*/<C> через /api/s3worker/settings/read);
   чтение per-cluster secrets (отсутствие/битость — journal invalid-secrets,
   заявка жива, ретрай тиком; значения в диагностику не попадают); для
   etcd-backup кластера (config.etcd_backup=true) — проверка полноты спец-пары
   env S3W_ETCD_BACKUP_ACCESSKEY / S3W_ETCD_BACKUP_SECRETKEY (защита вглубину
   после 422 на API создания: неполная → permanent-отказ фазы invalid-secrets).
D3 mini-A: plan — placement-резолв (селектор → кандидаты → least-loaded +
   tie-break по имени → placed_on) и portalloc-довыделение под глобальным
   клэймом /s3worker/locks/portalloc (не взял → waiting-portalloc-lock,
   InProgress, следующий тик); в /s3worker/portalloc/<C> фиксируется
   {"<I>":{"dns":"s3w-<C>-<I>","s3":9000}} для DNS-имени s3w-<C>-<I> в
   единой сети /settings/docker/network и логического контейнерного S3-порта
   9000 (публикаций на docker-хост нет); запись nodes/<I>/state=PROVISIONING
   и placed_on через /api/s3worker/settings ДО docker-мутации; PKI:
   EnsureClusterPki (идемпотентен) + EnsureNodePki (put-if-absent; имя
   инстанса освобождается при выводе [E](e-remove-node.md), повторное создание
   с тем же именем = новый выпуск).
D4 volume s3w-<C>-<I>-data → /data (OWNS3_DATA_DIR=/data) и контейнер
   s3w-<C>-<I> образа owns3:dev в единой сети /settings/docker/network
   (env из текущих секретов и PKI — [04-security.md](../04-security.md) §3,
   лимиты cpu/mem из nodes/<I>/resources, S3-порт 9000 из portalloc);
   адрес health-пробы и репликации — DNS-имя s3w-<C>-<I> в этой сети;
   отказ docker → journal-фаза с last_error, ретрай тиком (чужой PROVISIONING
   надзором [C](c-node-supervisor.md) не пересоздаётся).
D5 health-проба по DNS-имени s3w-<C>-<I>:9000 (бюджет NodeBootSec,
   транзиент-толерантный цикл, зрячая проба): не отвечает → waiting-node
   (InProgress, тик повторит); отвечает → запись nodes/<I>/state=RUNNING
   через /api/s3worker/settings.
D6 bucket'ы инстанса — идемпотентно ([жизненный цикл кластера](../02-cluster-lifecycle.md) §5):
   пер-инстал S3Worker:Bucket на каждом инстансе и для etcd-backup кластера
   фиксированный etcd-backups; отказ → journal-фаза с last_error, ретрай тиком.
D7 завершающее окно: RMW endpoints (строка "<dns-имя>:9000,…" по фактическому
   составу RUNNING-инстансов из portalloc) + актуализация config.nodes до
   фактического состава через /api/s3worker/settings (сверка mod_revision
   прочитанного значения; актуален — no-op; проигрыш RMW → повтор тика);
   снапшот P12 «после»; journal done; клэйм снимается явно через
   POST /api/s3worker/settings/delete (не ждём TTL)
```

## Итоговые переходы, резюм и диагностика

Итоговый переход инстанса: `NOT_INITIALIZED` → `PROVISIONING` → `RUNNING`
([enums.md](enums.md) §1). Если до завершения D приходит маркер
`nodes/<I>/state=TO_REMOVE`, D прерывается с `aborted-state-changed` и инстанс
передаётся [E](e-remove-node.md); при появлении `config.state=TO_REMOVE`
управление передаётся [B](b-deprovisioning.md).

Журнал `op=add-node` хранит фазы `started`, `waiting-portalloc-lock`,
`waiting-node`, `done`, `rejected`, `guard-limit`, `invalid-secrets`,
`aborted-state-changed`; waiting-фазы помечают InProgress и не затирают маркер
начатой мутации, отказы несут `last_error` без значений секретов. Критические
шаги исполняются после живой сверки клэйма `<C>` (обычный ключ, TTL 15 с по
since_unix через канал 3, [J](j-worker-leader-election.md)); потеря владения
прерывает тик, takeover после истечения TTL продолжает по journal-фазе.

Включение инстанса в mesh D НЕ выполняет: доводку по `links` подхватывает
Active-G ([G](g-mesh-governance.md), [доводка mesh](../05-mesh-governance.md)) —
backfill существующих объектов и join недостающих пар появятся в ближайших тиках.
Приём мутаций панели — [HTTP API](../07-api.md) §1; классификация тика —
[08-operability.md](../08-operability.md) §1.
