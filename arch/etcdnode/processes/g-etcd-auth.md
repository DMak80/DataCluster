# G. Аутентификация etcd и бутстрап seed

Уровень 4. Полный автомат аутентификации etcd, бутстрапа seed и доставки
пароля лидером. Контракт — [../10-etcd-auth.md](../10-etcd-auth.md);
значения состояний — [enums.md](enums.md) §6–§7; останов контейнера —
[H](h-node-stop.md) §2; self-stop seed — [D](d-seed-lifecycle.md);
операции API — [../07-api.md](../07-api.md) §2; модель агента и env —
[../01-agent.md](../01-agent.md) §3–§4; ключи —
[../00-etcd-contract.md](../00-etcd-contract.md) §1.

## 1. Исполнитель и вход

- Процесс исполняет КАЖДЫЙ агент при старте (до циклов): вход — локальный
  etcd (`http://localhost:2379`), env-серт API и временный CA
  (`ETCDNODE_API_TLS_*`, `ETCDNODE_BOOTSTRAP_CA_PEM` — env —
  [../01-agent.md](../01-agent.md) §3), пароль из
  `POST /api/etcd/password` ([../10-etcd-auth.md](../10-etcd-auth.md) §5).
- seed дополнительно исполняет бутстрап (§4): member check, включение auth,
  bootstrap-записи, переключение доверия API.
- Лидер исполняет доставку пароля членам (§3).
- Состояния процесса — только память процесса; после подтверждения учётных
  данных (а у seed — ещё и после бутстрапа) процесс завершается, агент
  продолжает штатную работу.

## 2. Состояния и переходы

Значения состояний — [enums.md](enums.md) §6; таблица переходов — здесь,
единственное место.

| Состояние | Условие входа | Действие на тике | Переходы |
|---|---|---|---|
| `ETCD_STARTING` | старт агента, до циклов | ожидание доступности локального etcd; проверка повторяется | локальный etcd доступен → `AUTH_PROBE`; иначе остаётся |
| `AUTH_PROBE` | локальный etcd доступен | range-запрос без кредов | range успешен (auth выключен) → `ETCD_AUTH_DISABLED`; etcd ответил auth-ошибкой → `ETCD_AUTH_ENABLED`; иначе остаётся |
| `ETCD_AUTH_DISABLED` | auth выключен (результат пробы: свежий seed — до получения пароля; non-seed — переходное состояние до повторной пробы) | ожидание пароля; non-seed — повторная проба на следующем такте | seed + пароль → `ETCD_AUTH_VERIFYING`; non-seed — повторная проба: range без кредов; etcd ответил auth-ошибкой → `ETCD_AUTH_ENABLED`, иначе лог «auth выключен вне свежего seed» (один раз на смену состояния) и остаётся |
| `ETCD_AUTH_ENABLED` | auth включён, пароля в памяти нет | ожидание пароля | пароль получен → `ETCD_AUTH_VERIFYING`; без пароля — остаётся |
| `ETCD_AUTH_VERIFYING` | пароль получен | проверка аутентифицированным запросом | успех → `ETCD_AUTHENTICATED`; auth-ошибка → `ETCD_AUTH_REJECTED`; transient — остаётся |
| `ETCD_AUTHENTICATED` | креды приняты | штатная работа | seed + bootstrap-фазы ещё не исполнялись в этом запуске → `MEMBER_CHECK`; seed + bootstrap уже исполнен — процесс завершён (штатная работа); non-seed — процесс завершён (штатная работа); auth-ошибка позднее → `ETCD_AUTH_ENABLED` |
| `ETCD_AUTH_REJECTED` | etcd отверг пароль | ожидание нового пароля | новый пароль → `ETCD_AUTH_VERIFYING`; иначе остаётся |
| `MEMBER_CHECK` | seed, auth подтверждена | чтение member list ДО любых записей | другие члены есть → `GRACEFUL_STOP`; seed один и auth был выключен → `BOOTSTRAP_AUTH`; seed один, auth уже включён и bootstrap-ключи не записаны → `BOOTSTRAP_WRITE`; seed один, auth включён и bootstrap-ключи записаны — процесс завершён (штатная работа); etcd нечитаем — остаётся |
| `BOOTSTRAP_AUTH` | seed один, auth выключен | создать учётку `root` (пароль оператора), выдать роль `root`, включить auth, переключить клиента на креды ([../10-etcd-auth.md](../10-etcd-auth.md) §6) | успех → `BOOTSTRAP_WRITE`; ошибка — остаётся |
| `BOOTSTRAP_WRITE` | auth включён | записать ТОЛЬКО отсутствующие ключи (`/settings/**`, `/workers/api_tls/etcdnode`, `/workers/api_tls/clients/etcdnode`, `/etcd/config`; txn-условие отсутствия на ключ, частичный успех допустим); bootstrap-фазы помечаются исполненными в этом запуске | после записей (успешно или частично) → `ETCD_AUTHENTICATED` (seed дальше штатно, в `MEMBER_CHECK` не возвращается); ошибка — остаётся |
| `GRACEFUL_STOP` | в member list есть другие члены (seed не первичный) | штатная остановка своего контейнера через docker API (docker-stop-примитив — [H](h-node-stop.md) §5, HTTP-операция не используется); НЕ пишется ничего | останов принят → процесс завершён (`STOPPED` в [H](h-node-stop.md) §2); ошибка — остаётся |

Цикла `ETCD_AUTHENTICATED` → `MEMBER_CHECK` → `BOOTSTRAP_WRITE` →
`ETCD_AUTHENTICATED` нет: метка «bootstrap-фазы исполнены в этом запуске»
ставится в `BOOTSTRAP_WRITE`, и повторный `ETCD_AUTHENTICATED` seed'а
завершает процесс.

## 3. Доставка пароля лидером

Исполнитель — агент-лидер; для managed/external-членов состава. Значения
состояний доставки — [enums.md](enums.md) §7; источники пароля и правила —
[../10-etcd-auth.md](../10-etcd-auth.md) §3 (таблица источников здесь не
дублируется).

- Триггер: managed/external-член есть в составе, его API отвечает, агент не
  подтвердил auth (нет своего `/etcd/instances/<id>` или `/healthz`
  показывает auth-ошибку).
- Действие: вызов `POST /api/etcd/password`
  ([../10-etcd-auth.md](../10-etcd-auth.md) §5) по CA контура (внутренний
  клиентский серт `etcdnode`); повтор — каждый тик `ReconcileLoop`.
- Переходы: `PASSWORD_UNSET` → `PASSWORD_SENDING` (пароль отправлен,
  подтверждения нет); `PASSWORD_SENDING` → `PASSWORD_CONFIRMED` (200);
  `PASSWORD_SENDING` → `PASSWORD_REJECTED` (409/ошибка);
  `PASSWORD_REJECTED` → `PASSWORD_SENDING` (повтор следующим тиком).
- Подтверждение доставки — HTTP 200 (`PASSWORD_CONFIRMED`). Managed-член до
  promote — learner: его клиентские KV-RPC отвергаются
  ([../05-membership.md](../05-membership.md) §2), поэтому
  `/etcd/instances/<id>` и проверка кредов агентом (`ETCD_AUTHENTICATED`)
  появляются только после promote (voter). Уже существующий
  `/etcd/instances/<id>` — подтверждение без вызова.
- Гейт `MembershipProcess` перед promote ([A](a-membership.md) A2/A5) ждёт
  подтверждение доставки (200) в бюджете `NodeBootSec`: 409/ошибка —
  повтор в бюджете, исчерпание — ошибка тика (откат в `AddAsync`).
- При `PASSWORD_REJECTED` узел остаётся неаутентифицированным: другой
  пароль отвергается 409 без изменения, ждётся верный пароль.
- Пароль в лог не пишется.

## 4. Бутстрап seed

Полный порядок (контракт — [../10-etcd-auth.md](../10-etcd-auth.md) §4;
переходы — §2 этого документа):

1. `MEMBER_CHECK` — чтение member list ДО любых записей;
2. другие члены есть → `GRACEFUL_STOP` без записей;
3. seed один и auth был выключен → `BOOTSTRAP_AUTH`: создание учётки
   `root` (пароль оператора), выдача роли `root`, включение auth,
   переключение клиента на креды;
4. `BOOTSTRAP_WRITE`: запись ТОЛЬКО отсутствующих ключей —
   `/settings/**`, `/workers/api_tls/etcdnode`,
   `/workers/api_tls/clients/etcdnode`, `/etcd/config` (txn-условие
   отсутствия на ключ; существующие ключи не перезаписываются);
5. переключение доверия API с временного CA на CA контура; временный CA
   больше не принимается.

## 5. Отказы и повторы

- Неверный пароль — `ETCD_AUTH_REJECTED`; ждать новый пароль (повтор — по
  новому паролю, §2).
- auth включён — учётка `root` обязательно существует (`AuthEnable`
  отвергает, пока пользователя `root` нет — `10` §6): случай «учётки нет»
  исключён; неверный пароль — `ETCD_AUTH_REJECTED` (§2).
- etcd недоступен — состояние остаётся, повтор на следующем тике.
- learner до promote отвергает клиентские KV-RPC 503
  ([../05-membership.md](../05-membership.md) §2) — не auth-ошибка:
  `AUTH_PROBE` остаётся, предложенный в этот период пароль сохраняется и
  проверяется после promote; `ETCD_AUTH_VERIFYING` при transient-отказе
  также остаётся.
- Несовпадение CA (клиентский серт не проверяется ни временным CA, ни CA
  контура) — лог, повтор; секрет в лог не пишется.
- Нет внутреннего клиентского серта — выпуск из `client_ca_key_pem` или
  получение из env; без него — лог и ожидание.

## 6. Takeover и идемпотентность

- Состояния процесса (`ETCD_*`, `MEMBER_CHECK`/`BOOTSTRAP_*`, `PASSWORD_*`,
  метка bootstrap-фаз) — только в памяти процесса; в etcd новых ключей
  процесс не пишет.
- После рестарта контейнера состояние вычисляется заново пробой
  `AUTH_PROBE` (§2).
- Повторное включение auth и создание учётки идемпотентны
  ([../10-etcd-auth.md](../10-etcd-auth.md) §6).
- Смена лидера безопасна: новый лидер уже аутентифицирован и держит пароль
  в памяти.
- Узел без пароля не берёт лидер-клейм, потому что не читает etcd
  ([../10-etcd-auth.md](../10-etcd-auth.md) §3).
