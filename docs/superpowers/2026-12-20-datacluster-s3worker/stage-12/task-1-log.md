# Этап 12, задача 1: канон AdminPanel — лог исполнения

Worktree: `.worktrees/feat-s3worker-stage-12`, ветка `feat-s3worker-stage-12`, HEAD `cb9f6bd`.
План: `stage-12/plan.md` (задача 1, шаги 1–8), принятый вердикт: `stage-12/review.md`.
Объём: только `arch/adminpanel/**` (4 modify + 2 create); шаг 8 (коммит) не выполняется.

## Чек-лист по шагам 1–8

- [x] Шаг 1: `arch/adminpanel/README.md` §3 — снятие запрета выпуска сертов, канал 1, failover
- [x] Шаг 2: `arch/adminpanel/01-architecture.md` §1–§3, §7 — потоки, слои, снапшот, отказ канала 1 (`:17-18`)
- [x] Шаг 3: `arch/adminpanel/02-etcd-contract.md` §1, §5–§7 — канал 1, 5 действий, снятие запретов (`:149,152-153`), сбои
- [x] Шаг 4: `arch/adminpanel/03-panels.md` §1–§3, §5 — 5 эндпоинтов, DTO, секция «Управление воркерами», снятие запретов (`:24-25`), ссылки на процессы
- [x] Шаг 5: create `arch/adminpanel/processes/m-worker-address-failover.md`
- [x] Шаг 6: create `arch/adminpanel/processes/n-worker-server-cert-ui.md`
- [ ] Шаг 7: проверка канона чтением (иерархия ссылок, без дублей форматов, таблицы состояний)
- [ ] Шаг 8: коммит — НЕ выполняется по заданию (коммитит лид этапа)

## Результаты по шагам

### Шаг 1

`arch/adminpanel/README.md` §3: снят запрет «выпуск, загрузка и удаление сертов в панели нет»; добавлены канал 1 (задание количества по типам, получение адресов/статуса воркеров, выбор адреса с failover), генерация и проверка серверных сертов воркеров через канал 1 с отображением только по-контейнерных фактов, запрет отдачи главного CA и закрытых ключей. Из «Вне границ» убраны выпуск/загрузка/удаление сертов, добавлен S3-раздел; загрузка и удаление сертов в панели по-прежнему нет.

### Шаг 2

`arch/adminpanel/01-architecture.md`: §1 — добавлен поток канала 1 (`WorkerCommands → IChannel1WorkerClient → IWorkerApiGateway → EtcdNode /api/admin-panel/workers/{type}*`) и `WorkerAddressSelector` для канала 2; заменено устаревшее утверждение `:17-18` на on-demand обращения 5 эндпоинтов канала 1 на каждый запрос, 503 при отказе, сохранение cookie и неизменность снапшота. §2 — роль `Channel1WorkerClient`, парсера и селектора. §3 — `EtcdSnapshot` не содержит адресов/статуса воркеров, источник — канал 1. §7 — строка отказа канала 1 (503, cookie сохраняется, алерт `worker-api-unreachable` не меняется, снапшот не меняется).

### Шаг 3

`arch/adminpanel/02-etcd-contract.md`: §1 — запрет чтения адресов/статуса из etcd и `/workers/coordination/**`, `/workers/counts/**` в `PanelKeyPrefixes.All`; §5 — канал 1 не заменяет discovery агентов; §6 — 5 действий панели → прокси канала 1 со ссылкой на `../etcdnode/07-api.md` §2 без дублирования тел, уточнён «отдельного эндпоинта нет» (`:149`), снят запрет `:152-153`; §7 — строки «невалидный ответ канала 1 / 404 неизвестный тип / 409 гвард кворума / 503 etcd или не-лидер».

### Шаг 4

`arch/adminpanel/03-panels.md`: §1 — 5 новых эндпоинтов панели с кодами, уточнён «отдельного эндпоинта нет» (`:24-25`); §2 — DTO `WorkerCountResponse`, `WorkerAddressStatusItem`, `WorkerServerCertItem`, `WorkerServerCertBatch`, `ActiveWorkerAddressItem`; §3 — переработан блок «Серты» и добавлена секция «Управление воркерами» со ссылками на оба новых процесса и оговоркой «закрытый ключ и главный CA не отдаются»; §5 — снята надпись «серты не выпускаются из панели».

### Шаг 5

Создан `arch/adminpanel/processes/m-worker-address-failover.md` (уровень 4, родитель `../03-panels.md`, сосед `../02-etcd-contract.md`): единственная таблица всех состояний (`ADDRESSES_EMPTY`, `NO_ACTIVE`, `ACTIVE_ORDERED`, `ADDRESS_SELECTED`, `CHANNEL1_UNAVAILABLE`) с описанием, условиями, действиями и переходами; таблица статусов `ACTIVE`/`STALE`/`UNREACHABLE` из `arch/etcdnode/processes/enums.md` §10 приведена в тексте без ссылки вне иерархии; правила отбора, `Ordinal`, `https`-URL, без кэша/etcd/хардкода, пустой список и 503 → 503 панели.

### Шаг 6

Создан `arch/adminpanel/processes/n-worker-server-cert-ui.md` (уровень 4, родитель `../03-panels.md`): единственная таблица всех состояний (`CERT_CHECK_OK_ALL`, `CERT_CHECK_MISSING`, `CERT_GENERATED`, `CERT_IDEMPOTENT`, `CERT_UNAVAILABLE`) с описанием, условиями, действиями и переходами; правила POST/GET через канал 1, разные семантики `generated`, `updated_unix`, `Ordinal`, 404/503, запрет отдачи главного CA и `key_pem` ни в API, ни в UI, ни в логи, mTLS CN `adminpanel`.

### Шаг 7

### Шаг 8

## Итог и непроверенное
