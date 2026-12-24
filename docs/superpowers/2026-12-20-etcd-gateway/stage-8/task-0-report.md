# Этап 8 — Задача 0: отчёт исполнителя

- **Задача:** канон `arch/startup-panel/04-tls-zip.md` — параметры временного CA/бутстрап-серта и `etcdPassword` в ZIP (задача 0 плана этапа 8, первая, последовательно).
- **Worktree:** `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`, ветка `feat-etcd-gateway`.
- **План:** `docs/superpowers/2026-12-20-etcd-gateway/stage-8/plan.md` §5 «Задача 0»; ревью плана — `stage-8/review.md` («принимается», коммит `1e88396`).
- **Единственный изменяемый файл задачи:** `arch/startup-panel/04-tls-zip.md`.
- **Коммит:** не делается (закоммитит лид).

## Чек-лист

- [x] Каркас отчёта создан.
- [x] Красная фаза (grep до правок) — логи в `/tmp`, результат зафиксирован.
- [x] Правка `arch/startup-panel/04-tls-zip.md`: §1 строки 20, 21, абзац 38–42; §2 строка 61.
- [x] Зелёная фаза (grep после правок) — логи в `/tmp`, результат зафиксирован.
- [x] `git diff --check`, `git diff --stat -- arch/`, `git status --short` — результат зафиксирован.
- [x] Итог и непроверенное записаны.

## 1. Красная фаза (до правок)

Лог: `/tmp/stage8-task0-red.log` (полный вывод команд, без обрезки).

Команда (workdir — worktree):
```
cd /Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway && {
  echo '=== RED-1: grep -n "вопрос 8\.4\|вопрос 8\.5" arch/startup-panel/04-tls-zip.md ==='
  grep -n 'вопрос 8\.4\|вопрос 8\.5' arch/startup-panel/04-tls-zip.md
  echo "EXIT=$?"
  echo '=== RED-2: grep -n "datacluster-bootstrap-ca\|BootstrapCaCertPem\|RSA 2048, срок 1 день" arch/startup-panel/04-tls-zip.md ==='
  grep -n 'datacluster-bootstrap-ca\|BootstrapCaCertPem\|RSA 2048, срок 1 день' arch/startup-panel/04-tls-zip.md
  echo "EXIT=$?"
  echo '=== GIT STATUS BEFORE ==='
  git status --short
  echo "EXIT=$?"
} > /tmp/stage8-task0-red.log 2>&1
```

Результат (из лога):
- RED-1 (`вопрос 8.4|вопрос 8.5`): найдены 2 строки — ``20:| временный CA (бутстрап) | параметры — вопрос 8.4; …`` и ``60:  открытом тексте рядом с сетью, `etcdPassword` — вопрос 8.5,``; `EXIT=0` — как и ожидалось планом.
- RED-2 (`datacluster-bootstrap-ca|BootstrapCaCertPem|RSA 2048, срок 1 день`): пусто, `EXIT=1` — как и ожидалось планом.
- `git status --short` до правок: только `?? docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-0-report.md` (этот отчёт) и чужой `?? src/.idea/`; `arch/` чист.
- Правки не вносились; красная фаза подтверждена.

## 2. Правки

Изменён ровно один файл: `arch/startup-panel/04-tls-zip.md` (текстовые правки по точному составу плана, задача 0):

1. §1, строка 20 таблицы — строка временного CA заменена на:
   ```
   | временный CA (бутстрап) | CN `datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок 1 день; генерируется КАЖДЫМ стартом; только в памяти прогона; в ZIP не входит; правила приёма seed — [../etcdnode/09](../etcdnode/09-api-sections.md) §4 |
   ```
2. §1, строка 21 таблицы — строка бутстрап-клиентского серта заменена на:
   ```
   | бутстрап-клиентский серт панели | подписывается временным CA; CN `seed`, EKU `clientAuth` (единственное место — [../etcdnode/09](../etcdnode/09-api-sections.md) §4), RSA 2048, срок 1 день; только в памяти прогона; в ZIP не входит |
   ```
3. §1, абзац (строки 38–42) — перечень бутстрап-полей заменён на полный:
   ```
   Временный CA и бутстрап-клиентский
   серт — отдельная пара в памяти прогона (`BootstrapCaCertPem` — публичная
   часть временного CA, `BootstrapCaKeyPem`, `BootstrapClientCertPem`,
   `BootstrapClientKeyPem`); приватные ключи — в
   логи не пишутся (общее правило §4 [01-module.md](01-module.md)).
   ```
   Смысл строк 36–38 о приватных ключах install-пакета сохранён.
4. §2, строка 61 — фрагмент «`etcdPassword` — вопрос 8.5,» заменён на «`etcdPassword` в открытом тексте (как `password`),»; остальной текст строк 59–64 (camelCase, `etcdPassword` в JSON) сохранён.

Ссылки, заголовки, разделы не менялись; новые численные бюджеты/таймауты не вводились; правила приёма seed и env seed не дублировались; другие `arch/**`, код `src/**`, спека/черновик и планы других этапов не трогались.

## 3. Зелёная фаза (после правок)

Лог: `/tmp/stage8-task0-green.log` (полный вывод команд, включая `git diff`).

Команды (workdir — worktree): grep-проверки из плана (`вопрос 8.4|8.5`, `datacluster-bootstrap-ca`, `RSA 4096, самоподписанный, срок 1 день`, `RSA 2048, срок 1 день`, `BootstrapCaCertPem`, `etcdPassword.*открытом тексте`, `вопрос 8.5`), затем `git diff --check`, `git diff --stat -- arch/`, `git status --short`, `git diff -- arch/startup-panel/04-tls-zip.md`; вывод — в `/tmp/stage8-task0-green.log`.

Результат (из лога):
- `вопрос 8.4|вопрос 8.5`: пусто, `EXIT=1` — маркеры сняты (ожидаемо).
- `datacluster-bootstrap-ca`: 1 совпадение — строка 20; `EXIT=0` (ожидаемо 1).
- `RSA 4096, самоподписанный, срок 1 день`: 1 совпадение — строка 20; `EXIT=0` (ожидаемо 1).
- `RSA 2048, срок 1 день`: 1 совпадение — строка 21; `EXIT=0` (ожидаемо 1).
- `BootstrapCaCertPem`: 1 совпадение — строка 39; `EXIT=0` (ожидаемо 1).
- `etcdPassword.*открытом тексте`: 1 совпадение — строка 61; `EXIT=0` (ожидаемо 1).
- `вопрос 8.5`: пусто, `EXIT=1` (ожидаемо пусто).
- `git diff --check`: без вывода, `EXIT=0`.
- `git diff --stat -- arch/`: ровно 1 файл — `arch/startup-panel/04-tls-zip.md | 11 ++++++-----`, `1 file changed, 6 insertions(+), 5 deletions(-)`.
- `git status --short`: ` M arch/startup-panel/04-tls-zip.md`, `?? docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-0-report.md` (этот отчёт), `?? src/.idea/` (чужой untracked, не трогался).
- `git diff` показывает только 3 точечные замены: строки 20–21 таблицы §1, абзац 38–42 §1, строка 61 §2; иных изменений в `arch/` нет.

## 4. Гигиена диффа

- `git diff --check` — чисто (`EXIT=0`).
- `git diff --stat -- arch/` — только `arch/startup-panel/04-tls-zip.md` (1 файл, +6/−5).
- `git status --short` — изменён только `arch/startup-panel/04-tls-zip.md`; добавлен артефакт-отчёт `docs/superpowers/2026-12-20-etcd-gateway/stage-8/task-0-report.md`; чужой `src/.idea/` не тронут.
- Код `src/**`, `deploy/**`, `docker/**`, `frontend/**`, другие `arch/**`, спека/черновик, планы других этапов не менялись. Коммит не делался.

## 5. Итог

**Статус: задача 0 выполнена.**

- Маркеры «вопрос 8.4» и «вопрос 8.5» в `arch/startup-panel/04-tls-zip.md` сняты.
- Зафиксированы параметры временного CA (CN `datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок 1 день) и бутстрап-клиентского серта (CN `seed`, EKU `clientAuth`, RSA 2048, срок 1 день).
- Зафиксирован полный набор полей `BootstrapCaCertPem` (публичная часть временного CA), `BootstrapCaKeyPem`, `BootstrapClientCertPem`, `BootstrapClientKeyPem`.
- Зафиксировано, что `etcdPassword` входит в `settings.json` открытым текстом (как `password`).
- Все grep-проверки плана зелёные; `git diff --check` — `EXIT=0`; `arch/` изменён ровно в одном файле.
- Коммит не делался (закоммитит лид).

**Непроверенное:** сборка/тесты/линтеры не запускались — задача 0 документационная (только `arch/startup-panel/04-tls-zip.md`), код не менялся; фактические счётчики тестов этапа 8 появятся в задачах 1–3.
