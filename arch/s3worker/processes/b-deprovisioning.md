# B. DeprovisioningProcess (X0–X3)

Уровень 4. Полный демонтаж кластера от `config.state=TO_REMOVE` до чистых
доменных ключей и снесённых docker-объектов. Родитель —
[жизненный цикл кластера](../02-cluster-lifecycle.md) §3; состояния и переходы —
[enums.md](enums.md); механизм клэймов — [J](j-worker-leader-election.md);
надзор, прекращаемый маркерами `REMOVING`, —
[C](c-node-supervisor.md); создание нового кластера с тем же именем —
[A](a-provisioning.md). Контракт ключей `/s3/clusters/<C>/` задан в
`arch/s3-clusters/02-keys.md` §1 (именем файла в тексте без ссылки).

Транспорт домена — только секция `/api/s3worker/*` EtcdNode по mTLS с
клиентским сертом CN `s3worker` (пять операций: `POST /api/s3worker/settings`,
`POST /api/s3worker/settings/read`, `POST /api/s3worker/settings/delete`,
`POST /api/s3worker/heartbeat`, `POST /api/s3worker/server-cert` с
`{"instance":"<id>"}`). В этом процессе домен читается через
`POST /api/s3worker/settings/read`, прогресс и маркеры пишутся через
`POST /api/s3worker/settings`, а физическое удаление выполняется через
`POST /api/s3worker/settings/delete`; прямого etcd-клиента у воркера нет,
EtcdNode проверяет только границы префиксов и формат запроса.

## Шаги X0–X3 и переходы

```text
X0 клэйм <C> на обычном ключе (TTL 15 с по since_unix через канал 3,
   [J](j-worker-leader-election.md)) + journal(op=deprovision, phase=started) через
   /api/s3worker/settings + снапшот P12 «до» (чтение префиксов
   /s3/clusters/<C>/ и /s3worker/*/<C> через /api/s3worker/settings/read)
X1 маркеры REMOVING всем инстансам (запись nodes/<I>/state через
   /api/s3worker/settings, до docker-мутаций): надзор [C](c-node-supervisor.md)
   и Active-ветка эти инстансы не трогают
X2 docker: перечисление объектов кластера (ListNodeObjects по префиксу
   s3w-<C>- и label s3worker на всех хостах Hosts[] конфигурации) →
   снос контейнеров и volume данных s3w-<C>-<I>-data по инстансам
   (RemoveNodeAsync с removeVolume; 404 = ок), порядок «сначала docker,
   потом etcd»; чистка закреплений /s3worker/portalloc/<C> (DNS-имя и
   логический S3-порт 9000; публикаций на docker-хост больше нет) через
   /api/s3worker/settings, атрибутированная чистка не трогает чужие объекты
X3 etcd: физическое удаление по точным префиксам через
   POST /api/s3worker/settings/delete с телом {"prefixes":[...]}:
   /s3/clusters/<C>/ (заберёт config, secrets, nodes/<I>/*, links,
   denylist, pki/*, endpoints и staging-PKI) +
   /s3worker/work/<C> + /s3worker/rotations/<C> + /s3worker/probes/<C>
   (и прочие записи кластера в /s3worker/*/<C>);
   непустой массив, префиксы с ведущим / строго внутри /s3/clusters/ и
   /s3worker/, префикс, равный ключу, удаляет этот ключ; ответ
   {"deleted":<int>} — число удалённых ключей; любая невалидная запись
   отклоняет запрос целиком (400); границы и формат проверяет EtcdNode,
   семантику задаёт воркер; томбстоуны и мягкое удаление НЕ применяются.
   Снапшот P12 «после»; финальная фаза done фиксируется до этого удаления
   и тем же запросом стирается вместе с /s3worker/work/<C> (журнал после
   демонтажа не пересоздаётся); клэйм снимается явно через
   POST /api/s3worker/settings/delete (не ждём TTL)
```

## Идемпотентность и последствия

- Переход: `TO_REMOVE` → X0 → X1 (`REMOVING` у всех инстансов) → X2 → X3 →
  отсутствие ключей кластера и его координации. `TO_REMOVE` не отменяется;
  отказ на любом шаге — ретрай тиком по journal-фазе при живом клэйме,
  повтор идемпотентен (404 при сносе уже удалённого объекта = ок,
  повторный `settings/delete` удаляет 0 ключей).
- Заявки и прогрессы (ротации, зонда) не переживают удаление кластера —
  остаточные ключи давали бы вечные «живые заявки» на снесённом кластере.
- Снос уничтожает данные бэкапов инстансов — осознанное действие оператора
  (панель — confirm); риск зафиксирован в `arch/s3worker/08-operability.md` §6
  (именем файла в тексте без ссылки).
- Повторный provisioning того же имени ([A](a-provisioning.md)) стартует с
  чистого бюджета ожидания подъёма: `config`, `endpoints`, `portalloc`,
  `secrets`, `pki/*`, журнал и заявки физически удалены, томбстоунов нет.
