# Задача 0 — канон StartupPanel: политика шага etcd-password, внутренний клиент CN etcdnode, очистка bootstrap (первой)

- Ветка: `feat-etcd-gateway`
- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`
- Статус: выполнено (правки внесены, проверки зелёные)
- Коммит: не выполнялся (коммитит лид)

## Чек-лист

- [x] Прочитаны обязательные документы (`AGENTS.base.md`, `TASKS.md` §5 и §7, `TESTS.md`, `REVIEW.md`, `AGENTS.md` в worktree)
- [x] Прочитаны `stage-9/plan.md` (§1, §3, §6, строки 304–350) и `stage-9/review.md`
- [x] Прочитаны целевые документы `arch/startup-panel/03-startup-process.md` и `arch/startup-panel/04-tls-zip.md`
- [x] Сняты исходные факты (git status, проверки grep «красная»)
- [x] Внесены правки в `arch/startup-panel/03-startup-process.md` по плану
- [x] Внесены правки в `arch/startup-panel/04-tls-zip.md` по плану
- [x] Проверки grep «зелёная»
- [x] `git diff --check`
- [x] `git diff --name-only -- arch/` — границы соблюдены
- [x] Отчёт заполнен выводами команд и факт. строками

## Исходные данные и обязательные документы

Прочитаны: `/Users/demakaev/ZCodeProject/AGENTS.base.md`, `/Users/demakaev/ZCodeProject/TASKS.md` (§5, §7), `/Users/demakaev/ZCodeProject/TESTS.md`, `/Users/demakaev/ZCodeProject/REVIEW.md`, `AGENTS.md` в worktree.

## План и ревью

Прочитаны `docs/superpowers/2026-12-20-etcd-gateway/stage-9/plan.md` (§1 — строки 26–77; §3 — строки 174–274; §6 — строки 1256–1377; задача 0 — строки 304–350) и `stage-9/review.md` (вердикт «Принимается», открытых пунктов 0).

## Исходное состояние (git status, красные проверки)

Рабочий каталог команд: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`. Логи — `/tmp/datacluster-s9t0-checks/`. Все команды запускались в фоне (`run_in_background: true`), вывод полностью перенаправлен в файлы.

Команда (`01-baseline-git.log`):

```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway
{
  pwd
  echo '--- branch ---'
  git branch --show-current
  echo '--- HEAD ---'
  git rev-parse HEAD
  echo '--- git status --short ---'
  git status --short
  echo '--- git diff --name-only -- arch/ ---'
  git diff --name-only -- arch/
  echo '--- git diff --name-status -- arch/ ---'
  git diff --name-status -- arch/
} > /tmp/datacluster-s9t0-checks/01-baseline-git.log 2>&1; rc=$?; echo EXIT=$rc >> /tmp/datacluster-s9t0-checks/01-baseline-git.log
```

Полный вывод (`01-baseline-git.log`):

```
/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway
--- branch ---
feat-etcd-gateway
--- HEAD ---
1775a49f812352f78e70d58514acfab02ae92761
--- git status --short ---
?? docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-0-report.md
?? src/.idea/
--- git diff --name-only -- arch/ ---
--- git diff --name-status -- arch/ ---
EXIT=0
```

`src/.idea/` — чужой untracked, не трогался. `task-0-report.md` — этот отчёт. На момент снятия базового состояния `arch/` чист.

Базовые SHA-256 целевых файлов (`01b-baseline-sha.log`):

```
ac1d8723ebb0fb6a31f1228450da6b6f4d99fae6aa1fb09bbcca3eccacbdacda  arch/startup-panel/03-startup-process.md
b69b09e1033abbcc82c6697da5c4ae10083788369b602f07714b121937bd2ca9  arch/startup-panel/04-tls-zip.md
EXIT=0
```

Красные проверки (до правок), каждая — отдельным `grep -n ... > /tmp/datacluster-s9t0-checks/red-N.log 2>&1; rc=$?; echo EXIT=$rc >> ...`:

| № | Команда (каталог worktree) | Лог | Полный вывод |
|---|---|---|---|
| 1 | `grep -n 'host.docker.internal:<host-port>' arch/startup-panel/03-startup-process.md` | `red-1.log` | пусто, `EXIT=1` |
| 2 | `grep -n 'внутренний клиентский серт etcdnode' arch/startup-panel/04-tls-zip.md` | `red-2.log` | пусто, `EXIT=1` |
| 3 | `grep -n 'InternalClientCertPem' arch/startup-panel/04-tls-zip.md` | `red-3.log` | пусто, `EXIT=1` |
| 4 | `grep -n 'очищается из памяти панели' arch/startup-panel/03-startup-process.md` | `red-4.log` | пусто, `EXIT=1` |

Содержимое логов: каждый содержит только строку `EXIT=1` (совпадений нет).
## Внесённые изменения

### arch/startup-panel/03-startup-process.md

Изменено по `plan.md:316-325` (строки 40, 41, 58–63, 81–89 итогового файла):

- **строка 40 (шаг 6 `seed-create`)**: после «ПУБЛИКАЦИЯ API только на host loopback `127.0.0.1:<host-port>:8080`, host-port — динамический свободный; иных host-портов нет» внутри скобок добавлено: «; хост-порт выделяет docker эфемерной привязкой `HostIp=127.0.0.1`, `HostPort=""`; фактический порт панель читает из inspect `NetworkSettings.Ports["8080/tcp"]`; привязка 8080 вне `127.0.0.1` — `Failed` шага `etcd-password` без вызова API; отсутствие loopback-привязки — повтор inspect в шаге `etcd-password` до дедлайна, затем `Failed`». Остальной текст строки не изменён.
- **строка 41 (шаг 7 `etcd-password`)**: заменена на текст из `plan.md:320` (URL `https://host.docker.internal:<host-port>/api/etcd/password`; клиентский серт CN `seed` от временного CA; проверка серверного серта seed по CA контура install-пакета, имя `host.docker.internal`, без системного доверия; 200 → `Ok`; 400/409 и любой иной не-200 HTTP-ответ → `Failed` сразу; сетевые/TLS-ошибки без HTTP-ответа и отсутствие loopback-привязки в inspect — повтор до дедлайна, исчерпание → `Failed`; `detail` без пароля и PEM).
- **строки 58–63**: после абзаца публикации добавлен абзац из `plan.md:323` об очистке `BootstrapTlsPackage` из памяти панели по завершении прогона (успех/ошибка, `ClearBootstrap` в завершении `RunAsync`), о получении seed'ом только публичной части временного CA и о неисполнении `etcd-password`/`tls-settings` при `already-running`.
- **строки 81–89**: в детализации `tls-settings` после абзаца о серверном TLS-материале добавлен абзац из `plan.md:325`: внутренний клиентский серт CN `etcdnode` (EKU `clientAuth`, подписан CA контура) выпускается из `CaKeyPem` на КАЖДОМ `tls-settings` (включая `Import`), передаётся в env `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY`, в ZIP не входит; серверный TLS (`ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA`) и `ETCDNODE_API_TLS_CLIENT_CA_KEY` остаются; `ETCDNODE_BOOTSTRAP_CA_PEM` — публичная часть временного CA; `BootstrapCaKeyPem` и бутстрап-клиентский серт/ключ CN `seed` в env seed'а не передаются. Существующее «Пароль etcd в env НЕ входит» (строка 79) сохранено.

Фактические строки итогового файла (подтверждено `green-1-03-signs.log`, `green-3-03-cleanup-env.log`, `green-4-added-lines.log`):

```
40:| 6 | `seed-create` | ... хост-порт выделяет docker эфемерной привязкой `HostIp=127.0.0.1`, `HostPort=""`; фактический порт панель читает из inspect `NetworkSettings.Ports["8080/tcp"]`; привязка 8080 вне `127.0.0.1` — `Failed` шага `etcd-password` без вызова API; отсутствие loopback-привязки — повтор inspect в шаге `etcd-password` до дедлайна, затем `Failed`) | ...
41:| 7 | `etcd-password` | ... `https://host.docker.internal:<host-port>/api/etcd/password` ... 400/409 и любой иной не-200 HTTP-ответ → `Failed` сразу; сетевые/TLS-ошибки без HTTP-ответа и отсутствие фактической loopback-привязки порта в inspect — повтор до дедлайна, исчерпание → `Failed`; `detail` БЕЗ пароля и PEM | HTTP 200 на вызов |
58:Временный бутстрап-материал панели (`BootstrapTlsPackage`: временный CA, его
59:закрытый ключ, бутстрап-клиентский серт/ключ CN `seed`) очищается из памяти
60:панели по завершении прогона — и при успехе, и при ошибке (`ClearBootstrap` в
61:завершении `RunAsync`); seed получает в env только публичную часть временного
62:CA и держит её в памяти до своей остановки. При `already-running` шаг
63:`etcd-password`, как и `tls-settings`, не исполняется; API seed не вызывается.
81:Внутренний клиентский серт CN `etcdnode` (EKU `clientAuth`, подписан CA
82:контура) выпускается панелью из `CaKeyPem` на КАЖДОМ `tls-settings` (включая
83:режим `Import`) и передаётся seed'у в env
84:`ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY`; в ZIP он не
85:входит ([04-tls-zip.md](04-tls-zip.md) §1). Серверный TLS-материал
86:(`ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA`) и `ETCDNODE_API_TLS_CLIENT_CA_KEY`
87:остаются в env seed'а; `ETCDNODE_BOOTSTRAP_CA_PEM` — публичная часть
88:временного CA. Приватный ключ временного CA (`BootstrapCaKeyPem`) и
89:бутстрап-клиентский серт/ключ панели CN `seed` в env seed'а не передаются.
```

Многоточия в строках 40–41 выше — сокращение цитаты в отчёте; полный вывод grep — в разделе «Проверки».

### arch/startup-panel/04-tls-zip.md

Изменено по `plan.md:326-331` (строка 22 и строки 45–53 итогового файла):

- **строка 22**: последней строкой таблицы §1 (после строки 21 о бутстрап-клиентском серте, до строки 23 «Хост для серта панели:») добавлена строка из `plan.md:328`: «внутренний клиентский серт etcdnode (runtime, env seed)» — подписывается install CA из `CaKeyPem`; CN `etcdnode`, EKU `clientAuth`, SAN нет, RSA 2048, срок 3650 дней; генерируется КАЖДЫМ стартом нового контура (включая `Import`), хранится только в памяти панели (runtime-пакет), в ZIP не входит; передаётся seed в env `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY`.
- **строки 45–53**: после абзаца о полях `BootstrapCaCertPem`/`BootstrapCaKeyPem`/`BootstrapClientCertPem`/`BootstrapClientKeyPem` (строки 39–43) добавлен абзац из `plan.md:331`: runtime-поля `TlsPackage` `InternalClientCertPem`/`InternalClientKeyPem` (внутренний клиент CN `etcdnode`, подписан install CA) заполняются на `tls-settings` методом `WithInternalClient`; в ZIP не сериализуются (в архиве по-прежнему ровно `settings.json` + 6 файлов `tls/*`); временный бутстрап-материал панели очищается по завершении прогона (успех или ошибка); в env seed передаются только `BootstrapCaCertPem`, серверный TLS install-пакета и внутренний клиент CN `etcdnode`; `BootstrapCaKeyPem`, `BootstrapClientCertPem`/`BootstrapClientKeyPem` остаются только у панели и в seed не передаются.

Фактические строки итогового файла (подтверждено `green-2-04-signs.log`, `green-4-added-lines.log`):

```
22:| внутренний клиентский серт etcdnode (runtime, env seed) | подписывается install CA из `CaKeyPem`; CN `etcdnode`, EKU `clientAuth`, SAN нет, RSA 2048, срок 3650 дней; генерируется КАЖДЫМ стартом нового контура (включая `Import`), хранится только в памяти панели (runtime-пакет), в ZIP не входит; передаётся seed в env `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY` |
45:Runtime-поля `TlsPackage` `InternalClientCertPem`/`InternalClientKeyPem`
46:(внутренний клиент CN `etcdnode`, подписан install CA) заполняются на
47:`tls-settings` методом `WithInternalClient`; в ZIP не сериализуются (в архиве
48:по-прежнему ровно `settings.json` + 6 файлов `tls/*`). Временный
49:бутстрап-материал панели очищается по завершении прогона (успех или ошибка);
50:в env seed передаются только `BootstrapCaCertPem`, серверный TLS
51:install-пакета и внутренний клиент CN `etcdnode`; `BootstrapCaKeyPem`,
52:`BootstrapClientCertPem`/`BootstrapClientKeyPem` остаются только у панели и в
53:seed не передаются.
```

Полный `git diff` целевых файлов сохранён в `/tmp/datacluster-s9t0-checks/check-full-diff.patch`; `git diff --stat -- arch/`: `2 files changed, 30 insertions(+), 2 deletions(-)` (лог `check-diff-stat.log`).

## Проверки (зелёные)

Все команды запускались в фоне (`run_in_background: true`), с `cd` в worktree и полным перенаправлением вывода в лог; для каждой `rc=$?; echo EXIT=$rc >> лог` (как в примере базовых команд выше).

1. Признаки шага 7 и loopback в `03-startup-process.md`:

Команда:
```
grep -n 'https://host.docker.internal:<host-port>/api/etcd/password\|любой иной не-200 HTTP-ответ\|сетевые/TLS-ошибки\|HostIp=127.0.0.1' arch/startup-panel/03-startup-process.md > /tmp/datacluster-s9t0-checks/green-1-03-signs.log 2>&1; rc=$?; echo EXIT=$rc >> /tmp/datacluster-s9t0-checks/green-1-03-signs.log
```

Полный вывод (`green-1-03-signs.log`):
```
40:| 6 | `seed-create` | создание и старт контейнера `etcd-seed` (env `ETCDNODE_*` + TLS PEM — состав env, включая `ETCDNODE_BOOTSTRAP_CA_PEM`, — [../etcdnode/01-agent.md](../etcdnode/01-agent.md) §3; сеть формы; docker.sock; временные тома seed'а; ПУБЛИКАЦИЯ API только на host loopback `127.0.0.1:<host-port>:8080`, host-port — динамический свободный; иных host-портов нет; хост-порт выделяет docker эфемерной привязкой `HostIp=127.0.0.1`, `HostPort=""`; фактический порт панель читает из inspect `NetworkSettings.Ports["8080/tcp"]`; привязка 8080 вне `127.0.0.1` — `Failed` шага `etcd-password` без вызова API; отсутствие loopback-привязки — повтор inspect в шаге `etcd-password` до дедлайна, затем `Failed`) | контейнер создан и стартован (start 304 = успех) |
41:| 7 | `etcd-password` | вызов `POST /api/etcd/password` к API seed по `https://host.docker.internal:<host-port>/api/etcd/password` через хост-шлюз ([05-deployment.md](05-deployment.md) §2) с бутстрап-клиентским сертом CN `seed`, подписанным временным CA (клиентская сторона mTLS; правила приёма — [../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §4); серверный серт seed проверяется бутстрап-клиентом по CA контура из install-пакета (не по временному CA, системное доверие не используется), имя — `host.docker.internal`; тело и коды — [../etcdnode/07-api.md](../etcdnode/07-api.md) §2; повторный вызов при том же прогоне не требуется: 200 идемпотентен ([../etcdnode/10-etcd-auth.md](../etcdnode/10-etcd-auth.md) §5); дедлайн `nodeBootSec`, опрос `scanIntervalSec`: 200 → `Ok`; 400/409 и любой иной не-200 HTTP-ответ → `Failed` сразу; сетевые/TLS-ошибки без HTTP-ответа и отсутствие фактической loopback-привязки порта в inspect — повтор до дедлайна, исчерпание → `Failed`; `detail` БЕЗ пароля и PEM | HTTP 200 на вызов |
EXIT=0
```

Все 4 признака найдены (строки 40–41): `HostIp=127.0.0.1`, URL `https://host.docker.internal:<host-port>/api/etcd/password`, `любой иной не-200 HTTP-ответ`, `сетевые/TLS-ошибки`.

2. Три признака `04-tls-zip.md`:

Команда:
```
grep -n 'внутренний клиентский серт etcdnode\|InternalClientCertPem\|очищается по завершении прогона' arch/startup-panel/04-tls-zip.md > /tmp/datacluster-s9t0-checks/green-2-04-signs.log 2>&1; rc=$?; echo EXIT=$rc >> /tmp/datacluster-s9t0-checks/green-2-04-signs.log
```

Полный вывод (`green-2-04-signs.log`):
```
22:| внутренний клиентский серт etcdnode (runtime, env seed) | подписывается install CA из `CaKeyPem`; CN `etcdnode`, EKU `clientAuth`, SAN нет, RSA 2048, срок 3650 дней; генерируется КАЖДЫМ стартом нового контура (включая `Import`), хранится только в памяти панели (runtime-пакет), в ZIP не входит; передаётся seed в env `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY` |
45:Runtime-поля `TlsPackage` `InternalClientCertPem`/`InternalClientKeyPem`
49:бутстрап-материал панели очищается по завершении прогона (успех или ошибка);
EXIT=0
```

3. Очистка bootstrap и env `ETCDNODE_BOOTSTRAP_CA_PEM` в `03-startup-process.md`:

Команда:
```
grep -n 'очищается из памяти панели\|ETCDNODE_BOOTSTRAP_CA_PEM' arch/startup-panel/03-startup-process.md > /tmp/datacluster-s9t0-checks/green-3-03-cleanup-env.log 2>&1; rc=$?; echo EXIT=$rc >> /tmp/datacluster-s9t0-checks/green-3-03-cleanup-env.log
```

Полный вывод (`green-3-03-cleanup-env.log`):
```
40:| 6 | `seed-create` | создание и старт контейнера `etcd-seed` (env `ETCDNODE_*` + TLS PEM — состав env, включая `ETCDNODE_BOOTSTRAP_CA_PEM`, — [../etcdnode/01-agent.md](../etcdnode/01-agent.md) §3; сеть формы; docker.sock; временные тома seed'а; ПУБЛИКАЦИЯ API только на host loopback `127.0.0.1:<host-port>:8080`, host-port — динамический свободный; иных host-портов нет; хост-порт выделяет docker эфемерной привязкой `HostIp=127.0.0.1`, `HostPort=""`; фактический порт панель читает из inspect `NetworkSettings.Ports["8080/tcp"]`; привязка 8080 вне `127.0.0.1` — `Failed` шага `etcd-password` без вызова API; отсутствие loopback-привязки — повтор inspect в шаге `etcd-password` до дедлайна, затем `Failed`) | контейнер создан и стартован (start 304 = успех) |
75:помимо нынешнего списка, `ETCDNODE_BOOTSTRAP_CA_PEM` (публичная часть
87:остаются в env seed'а; `ETCDNODE_BOOTSTRAP_CA_PEM` — публичная часть
EXIT=0
```

4. `git diff --check`:

Команда: `git diff --check > /tmp/datacluster-s9t0-checks/check-git-diff-check.log 2>&1; rc=$?; echo EXIT=$rc >> /tmp/datacluster-s9t0-checks/check-git-diff-check.log`

Полный вывод (`check-git-diff-check.log`): `EXIT=0` (пустой вывод, ошибок нет).

Контрольные SHA-256 после правок (`03-after-sha.log`):
```
e941962fa68ed0141e23ca3db3439e6ae9647e13d8a146cddd37fb104fe2a4c9  arch/startup-panel/03-startup-process.md
db3fc98d320896572be0c572be214da9b310b4b2e97c9bc2efbb8a5876b1f11b  arch/startup-panel/04-tls-zip.md
EXIT=0
```

Финальный перепрогон после записи отчёта (`/tmp/datacluster-s9t0-checks/final-*.log`): все три grep — `EXIT=0` (те же строки 40–41, 22/45/49, 40/75/87), `git diff --check` — `EXIT=0`, `git diff --name-only -- arch/` — ровно 2 файла и `EXIT=0`, запрещённые пути — пусто и `EXIT=0`, `git status --short` — `M` у двух целевых файлов канона, `??` у отчёта и чужого `src/.idea/`.

## Границы изменений

Команда: `git diff --name-only -- arch/ > /tmp/datacluster-s9t0-checks/check-diff-names-arch.log 2>&1; rc=$?; echo EXIT=$rc >> /tmp/datacluster-s9t0-checks/check-diff-names-arch.log`

Полный вывод (`check-diff-names-arch.log`):
```
arch/startup-panel/03-startup-process.md
arch/startup-panel/04-tls-zip.md
EXIT=0
```

Ровно 2 файла, как требует задача 0.

Запрещённые для изменения пути (`arch/etcdnode`, `arch/adminpanel`, `arch/startup-panel/01-module.md`, `02-api.md`, `05-deployment.md`):
```
git diff --name-only -- arch/etcdnode arch/adminpanel arch/startup-panel/01-module.md arch/startup-panel/02-api.md arch/startup-panel/05-deployment.md > /tmp/datacluster-s9t0-checks/check-diff-forbidden-arch.log 2>&1; rc=$?; echo EXIT=$rc >> /tmp/datacluster-s9t0-checks/check-diff-forbidden-arch.log
```
Полный вывод (`check-diff-forbidden-arch.log`): `EXIT=0` (пустой список).

`git status --short` (лог `check-git-status.log`):
```
 M arch/startup-panel/03-startup-process.md
 M arch/startup-panel/04-tls-zip.md
?? docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-0-report.md
?? src/.idea/
EXIT=0
```

Отслеживаемые изменения — только два целевых файла канона. `src/.idea/` — чужой untracked, существовал до начала и не трогался; `task-0-report.md` — этот отчёт (untracked). Коммит не делался. Код, спека, план, ревью, чужие планы/отчёты и чужие untracked не менялись.

## Замечания и непроверенное

- Противоречий плана фактам в объёме задачи 0 не обнаружено: локаторы строк и формулировки применены буквально по `plan.md:304-350`; ссылки на `arch/etcdnode/**` не правились.
- Тяжёлые прогоны (сборка, юнит/интеграционные тесты, E2E, docker) задачей не требовались и не выполнялись — поведение рантайма не проверялось (проверки задачи 0 — только grep канона и git-границы).
- Коммит не выполнялся (коммитит лид).
