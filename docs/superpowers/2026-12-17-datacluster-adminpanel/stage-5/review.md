# Ревью кода этапа 5 — приёмка, T19 и документация (первое)

Дата: 2026-12-19.
Вид ревью: код, первое, весь дифф задачи.
Предмет: коммит `4a1a94f` (диапазон `b31bed8..4a1a94f`): `Options.cs`,
`SettingsFromEtcdTests.cs`, `FakeEtcdGateway.cs`, `README.md`, `AGENTS.md`,
`arch/roadmap/infrastructure.md`, `stage-5/{plan,report}.md`.
Ветка/worktree: `feat-datacluster-adminpanel`,
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel`.

**Краткий вердикт:** правки нужны, блокеров нет. Критично — 0,
Высокая — 0, Средняя — 4 (N32–N35), Низкая — 3 (N36–N38), NIT — 0.

## 1. Что сверялось и метод

- Спека: `spec.md` §7.3, §7.4, §8 (этап 5).
- План: `stage-5/plan.md` — T19, T17, T18, порядок исполнения и гейты.
- Канон: `arch/etcdnode/01-agent.md` §3, `arch/etcdnode/00-etcd-contract.md`
  §5, `arch/etcdnode/08-operability.md` §5, `arch/startup-panel/*`,
  `arch/adminpanel/README.md`.
- Код и тесты: только чтение текущего коммита; сборка, тесты, docker и
  скрипты не запускались.
- Вне объёма: чужие этапы, неизменённый код вне влияния T19, повторный
  прогон приёмки.

## 2. Чек-лист проверок

| # | Проверка | Статус |
|---|---|---|
| 1 | Дифф и объём: только разрешённые планом файлы | ОК: ровно 8 файлов, `src/**` — три файла T19 |
| 2 | Порядок загрузки managed: `LoadRaw` → Range → merge → EnsureValid | ОК: порядок соблюдён (`Options.cs:314-331`) |
| 3 | Watchdog-гард в эффективном наборе | **Дефект N32**: результат `WatchdogGuard` отбрасывается |
| 4 | Seed/external/insecure не изменили поведение | Код ОК; формулировки «external — env-only» неверны (N35) |
| 5 | Регрессионные тесты и красная фаза | ОК по коду и прочитанным red/green-логам; нет теста watchdog (N32) |
| 6 | Сборка по чтению: типы, сигнатуры, usings | ОК по чтению; сборка не запускалась |
| 7 | Документация: спека/план/канон, дубли, история | Есть пункты N33–N38 |
| 8 | Секреты и чувствительные данные | ОК: секретов в диффе нет |
| 9 | Согласованность плана и отчёта приёмки | **Дефекты N33–N35** |
| 10 | Пункты N27–N30 предыдущего ревью | Закрыты; N31 вне изменённого кода |

### 2.1. Результаты по пунктам

1. **Дифф/объём — ОК.** `git show --stat 4a1a94f` перечисляет ровно
   `Options.cs`, два тестовых файла, `README.md`, `AGENTS.md`,
   `arch/roadmap/infrastructure.md` и `stage-5/{plan,report}.md`; `src/**` —
   только три файла T19 (`plan.md:1857-1859`).
2. **Порядок managed — ОК.** `LoadAsync` вызывает `LoadRaw`
   (`Options.cs:314`), для managed не валидирует env (`:317-318`), затем
   делает один `RangeAsync` (`:322`), `Merge` (`:327`) и `EnsureValid`
   (`:331`).
3. **Watchdog — дефект N32.** Вызов `WatchdogGuard` (`Options.cs:328-330`)
   отбрасывает `bool`; `EnsureValid` (`EtcdStartupChecks.cs:54-67`) его не
   содержит.
4. **Seed/external/insecure — код ОК.** Seed и `insecure` возвращаются до
   Range (`Options.cs:319-320`), external идёт в Range/merge; формулировки
   «external — env-only» неверны (N35).
5. **Тесты — ОК.** Тесты `SettingsFromEtcdTests.cs:105-167` покрывают
   минимальный managed-env, отказ после Range и seed без Range; red-лог
   (существующий артефакт) показывает 3 падения по `invalid topology` до
   Range, green-лог — 324 passed/0 failed/0 skipped. Теста watchdog нет —
   часть N32.
6. **Сборка по чтению — ОК.** `LoadRaw` — `private static`, вызывается из
   `Load`/`LoadAsync`; `RangeCalls` объявлен в фейке; usings и типы в тестах
   на месте. Сборка не запускалась.
7. **Документация — дефекты N33–N38.** README/AGENTS/roadmap в целом
   соответствуют спеке и канону, секретов и дублей канона нет; N33–N35 —
   отчёт, N36 — stage5-путь в AGENTS, N37 — пример зачистки, N38 —
   комментарии про managed-env.
8. **Секреты — ОК.** В диффе и цитируемых документах нет паролей, PEM,
   cookie; README использует только плейсхолдер `<пароль>`.
9. **План/отчёт — дефекты N33–N35.** Отчёт фиксирует базу `b31bed8` без
   коммита T19 (N34), отрицает продуктовый дефект T19 (N33) и называет
   external env-only (N35).
10. **Предыдущие пункты — ОК.** N27 (`RangeCalls`), N28 (один Range, без
    retry), N29/N30 (гейты плана), N31 вне изменённого кода.

## 3. Вердикт

**Правки нужны, блокеров нет.**

Счётчики: Критично — 0, Высокая — 0, Средняя — 4 (N32–N35),
Низкая — 3 (N36–N38), NIT — 0. Открытых пунктов — 7.

Порядок загрузки managed-конфигурации исправлен по существу: env больше не
валидируется до чтения `/settings/**`, merge выполняется до `EnsureValid`.
Замечания касаются не применённого watchdog-гарда (N32) и согласованности
документации/отчёта (N33–N38); блокеров нет.

## 4. Проверка пунктов предыдущего ревью

Предыдущий отчёт проверял план T19. N1–N26 — пункты плана вне изменённого
кода T19; N27–N30 перепроверены, N31 относится к T10 и в коммит `4a1a94f`
не входит.

| Пункт | Статус | Доказательство |
|---|---|---|
| N27 | закрыт: `RangeCalls` есть до red-фазы | `FakeEtcdGateway.cs:27-33`; red-лог `/tmp/datacluster-stage5-t19-043af2a964a64992b37542a1248346f6/t19-unit-red.log` — 3 падения по поведению |
| N28 | закрыт: retry/delay нет, managed — один Range | `Options.cs:314-322`; `SettingsFromEtcdTests.cs:125` (`RangeCalls == 1`) |
| N29 | закрыт на уровне плана/гейта; в коде T19 не проверяется | `plan.md:1793-1796`; `report.md:26` (`prepare-wwwroot-status.txt`) |
| N30 | закрыт на уровне плана/гейта; в коде T19 не проверяется | `plan.md:1789-1790`; `plan.md:1802-1805` |
| N31 | вне объёма изменённого кода: T10 в `4a1a94f` не менялся | `plan.md:66`; `git show --stat 4a1a94f` |

## 5. Открытые пункты

### N32. **[Средняя] `LoadAsync` не применяет watchdog-гард: результат `WatchdogGuard` отбрасывается**

- **Где:** `src/DataCluster.EtcdNode.App/Options.cs:328-331`;
  `src/DataCluster.EtcdNode.App/EtcdStartupChecks.cs:54-67`;
  `src/DataCluster.EtcdNode.App/EtcdNodeSettingsApplier.cs:34-39`;
  `src/DataCluster.EtcdNode.App/Program.cs:269-271`.
- **Почему дефект:** `SettingsValidation.WatchdogGuard` возвращает `bool`
  (`SettingsValidation.cs:31-38`), но в `LoadAsync` результат вызова не
  проверяется, а `EnsureValid` watchdog-гард не содержит. Набор из
  `/settings/**`, где `scan/keepalive >= multiplier × checkIntervalSec`,
  принимается: при выключенном watchdog стартовая проверка в `Program.cs`
  вообще не выполняется (`Program.cs:269` — `if (loopsWatchdog.Enabled)`), и агент стартует с
  невалидным по канону набором. Канон требует fail-fast для значений из etcd,
  включая watchdog-гард (`arch/etcdnode/00-etcd-contract.md:178-184`), а план
  T19 прямо называет `WatchdogGuard` частью managed-пути
  (`plan.md:1768-1769`). Вызов существует и до T19, но T19 объявляет его
  частью нового managed-пути и не делает проверку результата. При включённом
  watchdog дефект маскируется повторной
  проверкой в `Program.cs:269-271`, поэтому важность — Средняя, а не Высокая.
- **Правка:** заменить отбрасываемый вызов на явную проверку с fail-fast,
  например `if (!EtcdNodeStartupChecks.WatchdogGuard(merged)) throw new
  InvalidOperationException("...invalid watchdog...")`, либо вызвать
  `WatchdogConfigGuard.EnsureFastLoopsBelowStaleThreshold(...)`. Добавить
  регрессионный тест: минимальный managed-env, валидная топология в
  `/settings/**`, невалидный watchdog; ожидать исключение и `RangeCalls == 1`.
- **Доказательство:**
  ```csharp
  // Options.cs:328-331
  DataCluster.EtcdNode.Core.Etcd.SettingsValidation.WatchdogGuard(
      merged.Loops.ScanIntervalSec, merged.Loops.KeepaliveSec,
      merged.Loops.Watchdog.Multiplier, merged.Loops.Watchdog.CheckIntervalSec);
  EtcdNodeStartupChecks.EnsureValid(merged); // fail-fast инвариантов эффективного набора
  ```
  В `EtcdNodeStartupChecks.EnsureValid` (`:54-67`) проверяются имя,
  advertise-URL, топология, пороги, циклы и слепки, но не watchdog-гард.

### N33. **[Средняя] Отчёт утверждает «дефектов продукта не найдено», хотя T19 — дефект продукта**

- **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-5/report.md:99-104`.
- **Почему дефект:** T19 — дефект продукта, найденный живой приёмкой:
  managed-узлы уходили в crash-loop с `invalid topology` до чтения
  `/settings/**` (`plan.md:1692-1704`); этот же коммит меняет продуктовый
  `Options.cs` (`Options.cs:94-103`). Фраза «Дефектов продукта не найдено» и
  «продукт не менялся» противоречит и плану, и составу коммита; читатель
  отчёта теряет единственный продуктовый дефект этапа.
- **Правка:** заменить на «на повторной приёмке новых дефектов продукта не
  найдено; найден и исправлен T19 (managed-env валидировался до merge
  `/settings/**`); продуктовый код менялся только в T19». Две гонки проверок
  (снапшот overview и `RestartCount`) оставить как не-продуктовые.
- **Доказательство:**
  ```text
  report.md:101-104
  Дефектов продукта не найдено. В процедуре приёмки уточнены две гонки
  проверок (не продукт): ... Оба уточнения внесены в план; продукт не менялся.
  ```
  При этом `report.md:35-37` описывает T19 как исправление порядка загрузки,
  а `Options.cs` входит в коммит.

### N34. **[Средняя] Приёмка зафиксирована на `b31bed8` с незакоммиченным T19, план требует коммит T19 до приёмки**

- **Где:** `report.md:5-6`, `report.md:124-131`; `plan.md:19`,
  `plan.md:1807-1810`, `plan.md:1882-1883`.
- **Почему дефект:** отчёт фиксирует базу приёмки `b31bed8` и правки T19
  «в рабочем дереве без коммита», а гейт объёма — «в варианте для T19 без
  коммита». План же требует: «T19 исправлен и закоммичен», «После коммита —
  T1 (фиксирует новый HEAD как базу приёмки)» и «повторная приёмка T1–T18
  идёт на закоммиченном T19». Ссылки на артефакты прогона не привязывают
  результат к коммиту: `commit.txt` содержит `b31bed8`. Совпадение строк в
  red-логе с текущим файлом (`SettingsFromEtcdTests.cs:116`, `:144`) снижает
  риск, но не заменяет привязку приёмки к закоммиченному состоянию.
- **Правка:** либо повторить приёмку на коммите с T19 и указать его в
  `report.md`, либо явно зафиксировать согласованное отклонение: указать
  коммит/хэш содержимого, на котором шла приёмка, и привести `plan.md` T19/T1
  в соответствие с этим порядком.
- **Доказательство:**
  ```text
  report.md:5-6
  База приёмки: `b31bed8` ...; правки T19 находятся в
  рабочем дереве без коммита (по указанию).

  plan.md:1882-1883
  - T19 выполняется и коммитится ДО T1; повторная приёмка T1–T18 идёт на
    закоммиченном T19 (база `$ART/commit.txt`).
  ```

### N35. **[Средняя] Отчёт называет seed/external «env-only»; external читает `/settings/**`**

- **Где:** `report.md:35-36`; тот же смысл в комментарии
  `src/DataCluster.EtcdNode.App/Options.cs:315`.
- **Почему дефект:** env-only — только seed: он возвращается до `RangeAsync`
  (`Options.cs:319-320`). External проходит `RangeAsync` и merge
  `/settings/**`, как и раньше (`Options.cs:319-327`);
  канон прямо описывает external как полный env-фоллбек при отсутствии ключей
  `/settings/**` (`arch/etcdnode/01-agent.md:99-102`). Фраза в отчёте
  искажает область действия T19: читатель может решить, что external не
  читает etcd.
- **Правка:** записать «seed — env-only; external — прежний путь
  env-валидации и merge `/settings/**`; stand/WAF — env-only без чтения etcd»;
  комментарий `Options.cs:315` переформулировать так же.
- **Доказательство:**
  ```text
  report.md:35-36
  T19 ... покрыт этой приёмкой: `LoadRaw` →
  один `Range /settings/**` → merge → `EnsureValid`; seed/external — env-only.

  Options.cs:319-320
  if (options.Role == EtcdNodeRole.Seed || insecure)
      return options;
  ```
  Сразу после этого external идёт в `RangeAsync` (`Options.cs:322`), то есть
  env-only для него неверно.

### N36. **[Низкая] `AGENTS.md` закрепляет stage5-путь артефактов как постоянное правило**

- **Где:** `AGENTS.md:62-64`; требование плана — `plan.md:1516-1517`.
- **Почему дефект:** `AGENTS.md` — постоянные операционные правила, а
  `/tmp/datacluster-stage5-<guid>/` привязан к номеру этапа. После слияния
  этапа 5 это историческая ссылка, а для следующего этапа путь станет
  неверным. Задание требует отсутствия исторических пассажей в документации
  (кроме архива `docs/superpowers/`).
- **Правка:** заменить на нейтральный путь, например
  `/tmp/datacluster-<run>-<guid>/` или `/tmp/datacluster-stage-<N>-<guid>/`;
  если нужен именно `stage5`, оставить его только в `docs/superpowers/`.
- **Доказательство:**
  ```text
  AGENTS.md:62-64
  ... артефакты
  прогона — каталог `/tmp/datacluster-stage5-<guid>/` с журналом
  `commands.log`.
  ```

### N37. **[Низкая] Пример зачистки в README удаляет только 3 узла, хотя N — 1..7**

- **Где:** `README.md:163-168`; `src/DataCluster.StartupPanel.Core/StartupParameters.cs:16-18`.
- **Почему дефект:** форма старта допускает `NodeCount` 1..7, а пример
  удаляет только `etcd-node-1..3` и шесть томов. Для контура с N > 3 команда
  оставляет работающие контейнеры и тома, то есть зачистка неполная — именно
  тот класс остатков, который правила проекта требуют исключать.
- **Правка:** добавить оговорку «пример для N=3» либо заменить перечисление
  циклом по фактическому N (и том же для томов); сеть удалять после
  контейнеров.
- **Доказательство:**
  ```bash
  # README.md:164-167
  docker rm -f adminpanel etcd-node-1 etcd-node-2 etcd-node-3
  docker volume rm etcd-node-1-data etcd-node-1-snapshots \
    etcd-node-2-data etcd-node-2-snapshots \
    etcd-node-3-data etcd-node-3-snapshots
  ```

### N38. **[Низкая] Комментарии «managed получает ровно ETCDNODE_ROLE» расходятся с каноном (ETCD_ARGS + роль)**

- **Где:** `plan.md:1700-1701`; `src/DataCluster.EtcdNode.App/Options.cs:101-102`;
  `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs:85-86`;
  `src/DataCluster.EtcdNode.Core/Membership/EtcdNodeSpecBuilder.cs:36-41`.
- **Почему дефект:** канон говорит, что env managed-контейнера — РОВНО две
  переменные: `ETCD_ARGS` (флаги etcd) и `ETCDNODE_ROLE=managed`
  (`arch/etcdnode/01-agent.md:87-92`); `ETCD_ARGS` добавляет
  `EtcdNodeSpecBuilder` (`EtcdNodeSpecBuilder.cs:41`). Формулировки «managed-узел
  получает только роль» / «РОВНО ETCDNODE_ROLE» смешивают env агента и env
  контейнера и могут создать впечатление, что флаги etcd приходят из
  `/settings/**`. Код при этом корректен; дефект — только в комментариях.
- **Правка:** писать «env агента managed-узла — только `ETCDNODE_ROLE`;
  `ETCD_ARGS` — флаги etcd-процесса, добавляет `EtcdNodeSpecBuilder`;
  топология и остальная конфигурация агента — `/settings/**`».
- **Доказательство:**
  ```text
  arch/etcdnode/01-agent.md:87-88
  - **managed-узел** — env РОВНО из двух переменных: `ETCD_ARGS` (флаги etcd,
    [04-placement.md](04-placement.md) §2) и `ETCDNODE_ROLE=managed`.

  SettingsFromEtcdTests.cs:85-86
  // Managed-узел по канону получает РОВНО ETCDNODE_ROLE: топология и
  // остальная конфигурация приходят из /settings/**.
  ```

## 6. Что не проверено

- Сборка, тесты, docker, приёмка и скрипты не запускались; вывод «зелёно»
  не делается.
- Существующие артефакты `/tmp/datacluster-stage5-01e5b97d110a4f3da263ffc1df8d91c7/`
  и `/tmp/datacluster-stage5-t19-043af2a964a64992b37542a1248346f6/` прочитаны
  как evidence отчёта; они вне git и не заменяют прогон.
- Точное совпадение рабочего дерева, на котором шла приёмка, с коммитом
  `4a1a94f` чтением git не устанавливается (N34).
- Поведение watchdog при `watchdog.enabled=false` в живом агенте не
  проверялось; вывод N32 — по коду и канону.

## 7. Итог

T19 решает исходный дефект: managed-узел больше не валидирует пустой env до
etcd; порядок `LoadRaw` → один `RangeAsync` → merge → `EnsureValid` соблюдён,
seed и внешние узлы не сломаны, регрессионные тесты покрывают минимальный
managed-env и порядок merge/валидации. Блокеров нет. Перед приёмкой нужно
закрыть N32 (watchdog-гард) и привести отчёт/AGENTS/README/комментарии в
соответствие с фактами и каноном (N33–N38).
