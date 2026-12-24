# Этап 10 — задача 0: отчёт

- **Задача:** канон: точный алгоритм клиента discovery и жизненный цикл env TLS (первой).
- **Ветка/worktree:** `feat-adminpanel`, `.worktrees/feat-adminpanel`.
- **База:** `64ca91d` (HEAD на начало этапа 10); HEAD при старте задачи — `2630226` (ревью плана поверх `64ca91d`).
- **План:** `stage-10/plan.md` §5 «Задача 0» (строки 705–798), ревью `stage-10/review.md` — «Принимается».
- **Изменяемые файлы (единственные в задаче):**
  - `arch/adminpanel/02-etcd-contract.md` §5 (строки 76–89);
  - `arch/adminpanel/01-architecture.md` §6 (строки 79–92), §8 (строки 103–117).
- **Коммит:** не делался (закоммитит лид).

## Чек-лист

- [x] Каркас отчёта создан.
- [x] Красная фаза: три grep-проверки до правок — пусто (exit 1); логи в `/tmp`.
- [x] Правка 1: `arch/adminpanel/02-etcd-contract.md` §5 — алгоритм клиента discovery (5 с, кандидаты, хранение, толерантный разбор, TLS discovery, единственный источник).
- [x] Правка 2: `arch/adminpanel/01-architecture.md` §6 — жизненный цикл env-материала mTLS (один раз при старте; отсутствие/битый серт/ключ/CA).
- [x] Правка 3: `arch/adminpanel/01-architecture.md` §8 — секции `AdminPanel:Api`/`AdminPanel:Api:Tls`, поля и `[ConfigurationKeyName]` (без дублирования имён env и правила преобразования).
- [x] Зелёная фаза: три grep-проверки — по 1 строке; `git diff --stat -- arch/` — 2 файла; `git diff --check` — без ошибок; логи в `/tmp`.
- [x] Границы: `git status --short` — изменены только два файла `arch/adminpanel/{01,02}` и этот отчёт; `src/**` и прочие `arch/**` не тронуты.
- [x] Итог и непроверенное записаны в отчёт.

## 1. Красная фаза (до правок)

Все команды запущены в фоне из worktree `feat-adminpanel`, полный вывод — в файлы `/tmp/stage10-task0-red-*.log`:

| Команда | Вывод | Exit | Лог |
|---|---|---|---|
| `grep -n 'интервал опроса фиксирован' arch/adminpanel/02-etcd-contract.md` | пусто | 1 | `/tmp/stage10-task0-red-1.log` |
| `grep -n 'читаются из env один раз при старте' arch/adminpanel/01-architecture.md` | пусто | 1 | `/tmp/stage10-task0-red-2.log` |
| `grep -n 'AdminPanel:Api:Tls' arch/adminpanel/01-architecture.md` | пусто | 1 | `/tmp/stage10-task0-red-3.log` |

Красная фаза подтверждена: до правок все три проверки пусты (exit 1).

## 2. Правки

1. `arch/adminpanel/02-etcd-contract.md` §5 — после абзаца «Порядок: … §3.» (строка 87) и перед абзацем «Замена снапшота…» (теперь строка 114) добавлены 4 пункта (строки 88–113) дословно по плану (plan.md:727–752):
   - клиент discovery: интервал фиксирован 5 с (не настраивается), первый опрос при старте; кандидаты тика — URL последнего непустого списка, затем входные точки из env; невалидные/повторяющиеся URL пропускаются, последовательный перебор до первого `200`; `200` с JSON-массивом (включая `[]`) заменяет список целиком; при отказе всех кандидатов последний список сохраняется; пустой список — до первого успеха и после `[]`;
   - толерантный разбор элемента (`url` — абсолютный `https` с хостом, `instance` — непустая строка; `since_unix` → `0`, `cert_thumbprint` → `null` при отсутствии/неверном типе; невалидные пропускаются, порядок ответа сохраняется; тело не JSON-массив/битый JSON — отказ опроса);
   - discovery по HTTPS через тот же mTLS-клиент панели (проверка сервера по `ADMINPANEL_API__TLS__CLIENT_CA_PEM`, клиентский серт из env при наличии; discovery открыт, отсутствие клиентского серта не мешает опросу);
   - последний список discovery — единственный источник `EtcdSnapshot.WorkerEndpoints` (§4) и адресов failover/health (`WorkerApiGateway`, `WorkerHealthPoller`); `/etcd/api/*` панель не читает; сбой discovery не отменяет использование последнего списка; пустой список — 503 и алерт `worker-api-unreachable`.
2. `arch/adminpanel/01-architecture.md` §6 — после абзаца про `/healthz` (строка 92) перед `## 7` добавлен пункт (строки 93–98) дословно по плану (plan.md:758–763): серт/ключ и `client_ca_pem` читаются из env один раз при старте контейнера; на лету env не меняется, перевыпуск — пересоздание контейнера лидером EtcdNode (e-services); отсутствие/битый серт или ключ — серт не отправляется (mTLS-вызовы недоступны); отсутствие/битый CA — серверный серт отклоняется, HTTP-фоллбека нет.
3. `arch/adminpanel/01-architecture.md` §8 — после таблицы конфигурации (строка 121) перед «Пароль и TLS-ключи…» добавлен абзац (строки 122–128) дословно по плану (plan.md:768–773): секции `AdminPanel:Api` (`ApiOptions.Endpoints`) и `AdminPanel:Api:Tls` (`ApiTlsOptions.ClientCert`, `ClientKey`, `ClientCaPem`); сегменты `client_cert`/`client_key`/`client_ca_pem` сохраняют `_` и связываются через `[ConfigurationKeyName]`; имена env и правило `AdminPanelEnvironmentSource` не дублируются (ссылка на §4 и таблицу §8).

Существующий текст не удалялся и не изменялся; нумерация разделов и другие документы не затронуты. Полный diff — `/tmp/stage10-task0-diff.log` (69 строк, 2 файла, 39 вставок, 0 удалений).

## 3. Зелёная фаза (после правок)

Все команды запущены в фоне из worktree `feat-adminpanel`, полный вывод — в файлы `/tmp`:

| Команда | Вывод | Exit | Лог |
|---|---|---|---|
| `grep -n 'интервал опроса фиксирован' arch/adminpanel/02-etcd-contract.md` | `88:- Клиент discovery (панель): интервал опроса фиксирован — 5 с (не` — 1 строка | 0 | `/tmp/stage10-task0-green-1.log` |
| `grep -n 'читаются из env один раз при старте' arch/adminpanel/01-architecture.md` | `93:- Клиентский серт/ключ и \`client_ca_pem\` читаются из env один раз при старте` — 1 строка | 0 | `/tmp/stage10-task0-green-2.log` |
| `grep -n 'AdminPanel:Api:Tls' arch/adminpanel/01-architecture.md` | `123:и \`AdminPanel:Api:Tls\` (\`ApiTlsOptions.ClientCert\`, \`ClientKey\`,` — 1 строка | 0 | `/tmp/stage10-task0-green-3.log` |
| `git diff --stat -- arch/` | `arch/adminpanel/01-architecture.md \| 13 +++++++++++++`; `arch/adminpanel/02-etcd-contract.md \| 26 ++++++++++++++++++++++++++`; `2 files changed, 39 insertions(+)` | 0 | `/tmp/stage10-task0-diffstat.log` |
| `git diff --check` | пусто (ошибок нет) | 0 | `/tmp/stage10-task0-diffcheck.log` |

Все три grep’а зелёные (ровно по 1 строке), `git diff --stat -- arch/` — 2 файла, `git diff --check` — без ошибок.

## 4. Границы диффа и итог

`git status --short` (лог `/tmp/stage10-task0-status-after.log`, exit 0):

```
 M arch/adminpanel/01-architecture.md
 M arch/adminpanel/02-etcd-contract.md
?? docs/superpowers/2026-12-20-etcd-gateway/stage-10/task-0-report.md
```

- Изменены только `arch/adminpanel/01-architecture.md` и `arch/adminpanel/02-etcd-contract.md`; создан только этот отчёт.
- `src/**`, `arch/adminpanel/README.md`, `arch/adminpanel/03-panels.md`, `arch/etcdnode/**`, `arch/startup-panel/**`, `spec.md`, `draft.md`, планы других этапов не изменялись.
- Коммит не делался (по указанию лида).
- Противоречий с `arch/etcdnode/07-api.md` §3 и спекой нет: добавленный текст — дословный минимум из плана; §7 (`02-etcd-contract.md`) не дублировался; новых численных бюджетов, кроме фиксированных 5 с (уже есть в каноне), не вводилось.

**Итог:** задача 0 выполнена — канон `arch/adminpanel/01-architecture.md` (§6, §8) и `arch/adminpanel/02-etcd-contract.md` (§5) обновлён до кода; все проверки плана зелёные.

**Не проверено:** сборка и тесты не запускались — задача 0 меняет только markdown-канон, план требует лишь grep-проверки и `git diff`; рантайм-поведение и компиляция кода в объём задачи 0 не входят (реализация — задачи 1–6).
