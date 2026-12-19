# Ревью кода этапа 5 — повторное (N32–N39)

Дата: 2026-12-19.
Вид ревью: код, повторное, полное по затронутым правкам: исполняемый код,
тесты, нестабильный тест и документы.
Предмет: коммит `70f9fac` (диапазон `4a1a94f..70f9fac`): правки N32–N38,
исправление нестабильного теста N39, обновлённые план/отчёт/документация.
Ветка/worktree: `feat-datacluster-adminpanel`,
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel`.

**Краткий вердикт:** правки нужны, блокеров нет. Критично — 0,
Высокая — 0, Средняя — 1 (N40), Низкая — 2 (N41–N42), NIT — 0.

## 1. Что сверялось и метод

- Спека: `spec.md` §7.3, §7.4, §8 (этап 5).
- План: `stage-5/plan.md` — T19, T17, T18 и правки N32–N39.
- Канон: `arch/etcdnode/01-agent.md` §3, `arch/etcdnode/00-etcd-contract.md`
  §3, §5, `arch/etcdnode/08-operability.md` §5, `arch/startup-panel/*`,
  `arch/adminpanel/README.md`.
- Отчёт исполнителя: `stage-5/review-fixes.md` прочитан как объяснение, но
  проверялся по коду и документам.
- Код и тесты: только чтение текущего коммита; сборка, тесты, docker и
  скрипты не запускались. Существующие артефакты прогонов прочитаны как
  evidence, но не заменяют прогон.

## 2. Чек-лист проверок

| # | Проверка | Статус |
|---|---|---|
| 1 | Дифф и объём: правки N32–N39 | ОК по коду; `review-fixes.md` не входит в scope/gate плана (N42) |
| 2 | N32: watchdog fail-fast в `LoadAsync` | Закрыт: проверка результата и red/green-тест |
| 3 | N33: отчёт о продуктовом дефекте T19 | Закрыт: T19 назван продуктовым дефектом |
| 4 | N34: база приёмки/коммит T19 | Закрыт: отчёт честно помечает прогон предварительным |
| 5 | N35: seed/external env-only | Закрыт: seed — env-only, external — env+merge |
| 6 | N36: stage5-путь в AGENTS | Закрыт: нейтральный путь |
| 7 | N37: пример зачистки README | Закрыт: цикл по N |
| 8 | N38: комментарии managed-env | Закрыт: env агента и `ETCD_ARGS` разделены |
| 9 | N39: исправление нестабильного теста | **Частично**: остаётся same-second гонка (N40) |
| 10 | Регрессионные тесты и отсутствие ослабления | N32-тест и N39-правка не ослабляют проверки; N39 неполон (N40) |
| 11 | План/отчёт/канон, история, секреты | N41/N42; секретов и исторических пассажей в live-документах нет |

### 2.1. Результаты по пунктам

1. **Дифф/объём — код ОК.** `git show --stat 70f9fac` содержит
   `Options.cs`, `SettingsFromEtcdTests.cs`, `SnapshotExporterTests.cs`,
   `README.md`, `AGENTS.md`, `plan.md`, `report.md`, `review-fixes.md`,
   `review.md`. Правки кода — ровно N32/N39; расширения продукта нет.
   План/гейт не учитывают `review-fixes.md` — N42.
2. **N32 — закрыт.** В `LoadAsync` после merge проверяется
   `EtcdNodeStartupChecks.WatchdogGuard(merged)` и бросается
   `InvalidOperationException("... invalid watchdog ...")`
   (`Options.cs:331-340`). Тест
   `LoadAsync_ManagedMinimalEnv_InvalidWatchdogFailsAfterRange`
   (`SettingsFromEtcdTests.cs:151-176`) проверяет fail-fast и
   `RangeCalls == 1`; red-лог фиксирует прежнее отсутствие исключения,
   green-лог — 325 passed/0 failed/0 skipped.
3. **N33 — закрыт.** `report.md:108-114`: T19 назван продуктовым дефектом,
   найденным приёмкой и исправленным в `Options.cs`; «новых дефектов на
   повторной приёмке не найдено» отделено от T19.
4. **N34 — закрыт как запись.** `report.md:5-8,21-23,134-137,161`
   прямо говорит, что прогон был по рабочему дереву `b31bed8` + T19 и
   является предварительным; финальный прогон на закоммиченном состоянии
   ещё предстоит. Ложной привязки к коммиту больше нет.
5. **N35 — закрыт.** `report.md:41-43`: seed — env-only, external —
   env-валидация + merge `/settings/**`; комментарий `Options.cs:317-319`
   переформулирован так же.
6. **N36 — закрыт.** `AGENTS.md:63` использует нейтральный
   `/tmp/datacluster-<run>-<guid>/`.
7. **N37 — закрыт.** `README.md:164-173` формирует списки контейнеров и
   томов циклом по `N` (1..7).
8. **N38 — закрыт.** `Options.cs:101-104,192-196`,
   `SettingsFromEtcdTests.cs:85-87` и `plan.md:1700-1702` разделяют env
   агента (`ETCDNODE_ROLE`) и `ETCD_ARGS` (флаги etcd-процесса,
   добавляет `EtcdNodeSpecBuilder`).
9. **N39 — частично.** Ожидание `WaitLiveLeaderSettledAsync` с
   `minTakenUnix` добавлено (`SnapshotExporterTests.cs:52-77,244`), финальные
   ассерты не ослаблены. Однако условие `uploaded >= min` (`:61-63`) в
   same-second случае принимает OK для слепка, снятого ДО восстановления;
   это N40.
10. **Тесты/ослабление.** В N39-диффе нет `Skip`/`Ignore`, удаления
    ассертов или ретраев; добавлено только bounded-ожидание. N32-тест
    падал до фикса по поведению и проходит после; артефакты red/green и
    интеграции 55/0/0 прочитаны, но не перезапускались.
11. **План/отчёт/канон/секреты.** Корректность watchdog-фикса канону
    соответствует; N41 — неверные номера строк в N39-разделе плана, N42 —
    неполный scope/gate. Секретов и исторических пассажей в live-документах
    (`README.md`, `AGENTS.md`, `arch/roadmap`) нет.

## 3. Проверка пунктов предыдущего ревью (N32–N39)

| Пункт | Важность | Статус | Доказательство |
|---|---|---|---|
| N32 | Средняя | закрыт | `Options.cs:331-340`; `SettingsFromEtcdTests.cs:151-176`; red `unit-red-watchdog.log`, green 325/0/0 |
| N33 | Средняя | закрыт | `report.md:108-114` |
| N34 | Средняя | закрыт | `report.md:5-8,21-23,134-137,161`; финальный прогон прямо помечен предстоящим |
| N35 | Средняя | закрыт | `report.md:41-43`; `Options.cs:317-319` |
| N36 | Низкая | закрыт | `AGENTS.md:63` |
| N37 | Низкая | закрыт | `README.md:164-173` |
| N38 | Низкая | закрыт | `Options.cs:101-104,192-196`; `SettingsFromEtcdTests.cs:85-87`; `plan.md:1700-1702` |
| N39 | Средняя | **частично** | `SnapshotExporterTests.cs:52-77,244`; остаётся N40 |

## 4. Вердикт

**Правки нужны, блокеров нет.**

Счётчики: Критично — 0, Высокая — 0, Средняя — 1 (N40),
Низкая — 2 (N41–N42), NIT — 0. Открытых пунктов — 3.

N32–N38 закрыты по фактам; N39 исправляет причину нестабильности не
полностью из-за границы `>=` в `WaitLiveLeaderSettledAsync`. Продуктовый
код N32 соответствует канону; блокеров нет.

## 5. Открытые пункты

### N40. **[Средняя] `WaitLiveLeaderSettledAsync` принимает OK для слепка, снятого до восстановления, если метки попали в одну секунду**

- **Где:** `src/tests/DataCluster.EtcdNode.IntegrationTests/SnapshotExporterTests.cs:223-225`
  (восстановление, `restoredAtUnix`, `CatchUpAsync`), `:244` (ожидание),
  `:61-63` (условие `uploaded >= min`), `:208-209` (слепок снят до
  восстановления); `EtcdSnapshotStatus.cs:65-68`; `SnapshotExporter.cs:95-96,145`.
- **Почему дефект:** `restoredAtUnix` — целые секунды
  (`SnapshotExporterTests.cs:224`), а `CatchUpAsync` кейса после
  восстановления пишет `OK` для **старого** слепка `failedKey`, снятого до
  восстановления. `EtcdSnapshotStatusJson.Ok` кладёт метку взятого слепка в
  `LastUploadedUnix` (`EtcdSnapshotStatus.cs:65-68`, канон
  `arch/etcdnode/00-etcd-contract.md:100-103`). Если `failedKey` и
  `restoredAtUnix` попали в одну секунду, условие `uploaded >= min`
  (`SnapshotExporterTests.cs:63`) принимает этот старый `OK`; запоздавший
  `FAILED` живого лидера может лечь после него, и финальный ассерт
  `value.State == "OK"` (`SnapshotExporterTests.cs:253`) снова увидит
  `FAILED`. Заявленное «OK от слепка, снятого уже ПОСЛЕ восстановления» не
  гарантируется; `review-fixes.md:93` объявляет N39 закрытым, но условие
  `>=` этого не обеспечивает.
- **Правка:** использовать строгую границу: `uploaded > min` при
  `min = Math.Max(restoredAtUnix, failedTaken)`, либо оставить `>=` и взять
  `min = Math.Max(restoredAtUnix, failedTaken) + 1`. В план/комментарии
  заменить `>=` на `>`/«строго после». Тогда OK доводки старого слепка
  отбрасывается, а новый OK живого лидера принимается.
- **Доказательство:**
  ```text
  SnapshotExporterTests.cs:223-225
  await env.SeedEtcdBackupClusterAsync();
  var restoredAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
  var caughtUp = await exporter.CatchUpAsync(dir, ct);

  SnapshotExporterTests.cs:61-63
  if (minTakenUnix is not { } min)
      return true;
  return status.LastUploadedUnix is { } uploaded && uploaded >= min;
  ```
  `CatchUpAsync` (`SnapshotExporter.cs:145`) вызывает `ExportAsync`, который
  пишет `EtcdSnapshotStatusJson.Ok(taken, ...)` (`SnapshotExporter.cs:95-96`)
  с `taken` старого слепка.

### N41. **[Низкая] План N39 ссылается на старые номера строк теста**

- **Где:** `stage-5/plan.md:1874-1875,1909,1913-1915,1932-1933,1938,1940`;
  фактический `src/tests/DataCluster.EtcdNode.IntegrationTests/SnapshotExporterTests.cs`.
- **Почему дефект:** после добавления ожидания номера строк сдвинулись:
  план указывает `:179`/`:229`, а кейс начинается на `:194`, финальный
  ассерт — на `:253`; `:192` → фактическое `:207`; `:206`/`:207` →
  `:223`/`:225`; `:226` → `:250`; helper `:49-62` → `:52-77`; вызов до
  поломки `:183` → `:198`. Читатель проверяет не тот код/ассерт, план
  перестаёт быть буквально проверяемым.
- **Правка:** обновить номера строк по текущему файлу либо заменить их
  именами методов/выражений (`TransientTarget_FailedThenCatchUp`,
  `WaitLiveLeaderSettledAsync`, `value.State.Should().Be("OK")`).
- **Доказательство:**
  ```text
  plan.md:1874-1875
  - **Где:** ...:179
    (кейс), решающий ассерт — `:229` (`value.State.Should().Be("OK")`).

  SnapshotExporterTests.cs:194
  public async Task TransientTarget_FailedThenCatchUp()
  SnapshotExporterTests.cs:253
  value.State.Should().Be("OK");
  ```
  Аналогично устарели `:192`, `:206`, `:207`, `:226`, `:49-62`, `:183`
  (см. список выше).

### N42. **[Низкая] План и финальный гейт не учитывают `review-fixes.md` и N39 в объёме**

- **Где:** `stage-5/plan.md:1623-1631` (разрешённые пути T18.2),
  `stage-5/plan.md:2006-2017` (список файлов этапа),
  `stage-5/plan.md:1673-1682` (список коммитов),
  `stage-5/report.md:8,161` (финальный гейт назван как T19/N32–N38);
  новый файл `stage-5/review-fixes.md`.
- **Почему дефект:** `review-fixes.md` — законный артефакт правок (план сам
  ссылается на него, `plan.md:1863`), но T18.2 отклоняет любой путь вне
  `README.md`, `AGENTS.md`, `arch/roadmap/infrastructure.md`,
  `stage-5/{plan,report,review}.md`. Если гейт выполняется по рабочему
  дереву до коммита `review-fixes.md` (`git ls-files --others`), он падает
  на легальном файле; список объёма и коммитов N32–N39 неполон, а финальный
  гейт в отчёте не упоминает N39.
- **Правка:** добавить `review-fixes.md` в разрешённые пути T18.2 и в
  `## 6. Объём`, добавить коммит правок N32–N39 в список коммитов; в
  `report.md:8,161` писать `T19/N32–N39`.
- **Доказательство:**
  ```text
  plan.md:1623-1630
  case "$f" in
    README.md|AGENTS.md|arch/roadmap/infrastructure.md) ;;
    .../plan.md) ;;
    .../report.md) ;;
    .../review.md) ;;
    *) echo "unexpected path: $f"; exit 1 ;;
  esac

  plan.md:2006-2017
  - ... SnapshotExporterTests.cs — N39;
  - README.md; ...
  ```
  `review-fixes.md` в этом перечне отсутствует.

## 6. Что не проверено

- Сборка, тесты, docker и приёмка не запускались; вывод «зелёно» не
  делается. Red/green и интеграционные артефакты прочитаны как evidence.
- Финальный приёмочный прогон T1–T18 на закоммиченном состоянии не
  выполнялся; отчёт сам помечает его предстоящим.
- Повторные прогоны N39 после фикса не выполнялись; в артефакте один
  полный прогон 55/0/0.
- Живое поведение N39 при совпадении секундного штампа не
  воспроизводилось; N40 — по коду и канону семантики
  `last_uploaded_unix`.

## 7. Итог

N32–N38 закрыты по коду и документам: watchdog fail-fast теперь проверяет
результат гарда, отчёт честно фиксирует T19 и предварительный характер
приёмки, seed/external и managed-env описаны по канону, AGENTS/README
исправлены. N39 закрыт не полностью: ожидание добавлено, но граница `>=`
оставляет same-second гонку со старым OK (N40). Дополнительно нужно
обновить номера строк плана (N41) и учесть `review-fixes.md`/N39 в
scope/гейте (N42). Блокеров нет.
