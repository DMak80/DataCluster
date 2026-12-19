# Правки по код-ревью N32–N39 — этап 5

Дата: 2026-12-19.
Ветка/worktree: `feat-datacluster-adminpanel`,
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel`.
Предмет: `stage-5/review.md` (ревью кода, первое) — открытые пункты N32–N38;
N39 — нестабильный интеграционный тест, выявленный при прогоне правок.
Артефакты прогонов:
`/tmp/datacluster-stage5-reviewfix-2e15443863bf4b27b7c7261db2ff782c/`
(N32–N38) и
`/tmp/datacluster-stage5-reviewfix-637a3babcfa84ada9a4ae29815f5a462/`
(N39).
Полный приёмочный прогон T1–T18 в этой серии правок не запускается: он идёт
после коммита правок и повторного ревью.

## Чек-лист

| Пункт | Важность | Правка | Статус |
|---|---|---|---|
| N32 | Средняя | managed-путь `LoadAsync`: fail-fast по результату watchdog-гарда + red/green регрессионный тест | закрыт: red подтверждён, green 325/0/0 |
| N33 | Средняя | `report.md`: T19 — продуктовый дефект, найден приёмкой и исправлен | закрыт |
| N34 | Средняя | `report.md`: приёмка привязана к фактическому состоянию (рабочее дерево, не коммит); финальный прогон на коммите помечен как предстоящий | закрыт |
| N35 | Средняя | `report.md` и комментарий `Options.cs`: seed — env-only, external — env-валидация + merge `/settings/**` | закрыт |
| N36 | Низкая | `AGENTS.md`: нейтральный путь `/tmp/datacluster-<run>-<guid>/` | закрыт |
| N37 | Низкая | `README.md`: пример зачистки циклом по фактическому N (1..7) | закрыт |
| N38 | Низкая | `plan.md`, `Options.cs`, тесты: env агента — только `ETCDNODE_ROLE`; `ETCD_ARGS` — флаги etcd-процесса; конфигурация — `/settings/**` | закрыт |
| N39 | Средняя | `SnapshotExporterTests.TransientTarget_FailedThenCatchUp`: bounded-ожидание стабилизации живого лидера после восстановления цели | закрыт: интеграция 55/0/0 |

## Журнал

### N32 — red-тест

Тест `LoadAsync_ManagedMinimalEnv_InvalidWatchdogFailsAfterRange` добавлен до
правки `Options.cs`; Release-сборка успешна (0 warnings/0 errors), тест упал
по поведению: `Expected a <InvalidOperationException> to be thrown, but no
exception was thrown` — `LoadAsync` отбрасывал результат `WatchdogGuard`.
Лог: `unit-red-watchdog.log`.

### N32 — green-тест

`LoadAsync` проверяет `EtcdNodeStartupChecks.WatchdogGuard(merged)` и падает
fail-fast с `ETCDNODE_LOOPS__*: invalid watchdog ...`. Полная юнит-серия
EtcdNode: `Failed: 0, Passed: 325, Skipped: 0` (`unit-etcdnode.log`).

### Гейты

- Release-сборка: `Build succeeded`, 0 warnings, 0 errors (`build.log`).
- EtcdNode unit: `Failed: 0, Passed: 325, Skipped: 0` (`unit-etcdnode.log`).
- `DataCluster.E2ePrepare`: `[PHASE] e2e-prepare: done in 49 s` (`prepare.log`).
- EtcdNode integration: `Failed: 1, Passed: 54, Skipped: 0` —
  падение вне области правок, зафиксировано ниже (`integration-etcdnode.log`).
- Чистота после интеграционной серии: тестовых контейнеров, сетей и томов
  нет (`ps-after-integration.log`, `network-ls-after.log`,
  `volume-ls-after.log`).

### Новые дефекты

#### Новый дефект вне области правок: падение `SnapshotExporterTests.TransientTarget_FailedThenCatchUp` (гонка общего статус-ключа)

- **Тест:** `DataCluster.EtcdNode.IntegrationTests.SnapshotExporterTests.TransientTarget_FailedThenCatchUp`
  (`src/tests/DataCluster.EtcdNode.IntegrationTests/SnapshotExporterTests.cs:229`).
- **Команда:**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo`.
- **Состояние:** коммит `4a1a94f` (HEAD) + незакоммиченные правки N32–N38
  (ветка `feat-datacluster-adminpanel`).
- **Ошибка:** `Expected value.State to be "OK" with a length of 2, but
  "FAILED" has a length of 6` — после успешного `CatchUpAsync` общий
  статус-ключ `/etcd/snapshots` прочитан как `FAILED`.
- **Фактическое поведение:** `CatchUpAsync` кейса успешен, но живой агент
  контура (node1) в это же время экспортировал свой слепок на сломанную
  цель: `15:45:38` в `telemetry-7cc8e33e/node1.log:6807` —
  `etcd snapshot export failed: S3 pool exhausted ... Connection refused
  (localhost:1)`. Кейс делит статус-ключ с живым агентом; финальный ассерт
  ожидает `OK`, а агент мог перезаписать ключ своим `FAILED` после
  `CatchUp`.
- **Ожидаемое:** после восстановления цели и успешного `CatchUp` статус
  `OK`.
- **Артефакты:** `/tmp/datacluster-stage5-reviewfix-2e15443863bf4b27b7c7261db2ff782c/`:
  `integration-etcdnode.log`, `telemetry-7cc8e33e/node1.log`,
  `SnapshotExporterTests.cs`, `EtcdNodeEnvironment.cs`,
  `prior-integration-etcdnode-pass.log` (тот же тест проходил в прошлой
  приёмке: 55/55).
- **Повторный прогон не выполнялся** (правило: сначала полный разбор логов,
  повтор — только с согласия). Падение не связано с изменением
  watchdog-гарда: тест не загружает конфигурацию агента и не использует
  `LoadAsync`; правка N32 меняет только fail-fast невалидного watchdog.
- **Закрыто пунктом N39**: после подтверждения причины по логам тест
  исправлен bounded-ожиданием стабилизации живого лидера; полный повторный
  прогон интеграционной серии — 55/0/0.

## N39 — нестабильный интеграционный тест `SnapshotExporterTests.TransientTarget_FailedThenCatchUp`

Статус: закрыт.

### Подтверждение причины по сохранённым логам

- `integration-etcdnode.log`: `TransientTarget_FailedThenCatchUp [3 s]`,
  ассерт `SnapshotExporterTests.cs:229` — `Expected value.State to be "OK"
  ... but "FAILED"`; серия `Failed: 1, Passed: 54, Skipped: 0`.
- `telemetry-7cc8e33e/node1.log:6189-6190` — живой агент снял слепок
  `2026-12-19T15:45:38`.
- `telemetry-7cc8e33e/node1.log:6806-6807` — выгрузка этого слепка на
  сломанную цель упала: `S3 pool exhausted ... Connection refused
  (localhost:1)`.
- `telemetry-7cc8e33e/node1.log:8532-8533` — следующий слепок агента
  `2026-12-19T15:45:45`.
- Причина: общий статус-ключ `/etcd/snapshots` пишут и кейс, и живой
  лидер. После восстановления цели `CatchUpAsync` кейса пишет `OK` для
  старого (снятого до поломки) слепка, а запоздавший `FAILED` живого
  агента может лечь после него; немедленное чтение видит `FAILED`.
  Нестабильность подтверждена прошлым прохождением того же теста
  (`prior-integration-etcdnode-pass.log`: 55/55).

### Правка

Только тест `src/tests/DataCluster.EtcdNode.IntegrationTests/SnapshotExporterTests.cs`:
после восстановления цели и успешного `CatchUpAsync` — bounded-ожидание
статуса живого лидера `OK` с `LastUploadedUnix >=` unix-времени
восстановления цели (то есть `OK` от слепка, снятого уже после
восстановления). Используется существующий helper `WaitLiveLeaderSettledAsync`
с необязательным `minTakenUnix`; бюджет 30 с, шаг 500 мс — прежние.
Фиксированные `Task.Delay`, ослабление/удаление ассертов, `skip`/`Ignore`
не вводятся. Продуктовый код и численные бюджеты не меняются.

### Гейты

- Release-сборка: `Build succeeded`, 0 warnings, 0 errors (`build.log`).
- Полная интеграционная серия EtcdNode `--no-build`:
  `Failed: 0, Passed: 55, Skipped: 0` за 6 m 18 s
  (`integration-etcdnode.log`).
- Чистота после серии: тестовых контейнеров, сетей и томов нет
  (`ps-after-integration.log`, `network-ls-after.log`,
  `volume-ls-after.log`).
- Артефакты: `/tmp/datacluster-stage5-reviewfix-637a3babcfa84ada9a4ae29815f5a462/`
  (`build.log`, `integration-etcdnode.log`, `cause-evidence.log`,
  `telemetry-c3d47bad/`).
