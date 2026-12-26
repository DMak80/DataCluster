# Журнал исправления регрессии пульс-ключей этапа 2

Worktree: `.worktrees/feat-s3worker-stage-2`, ветка `feat-s3worker-stage-2`, база `643d388`.

## Причина

Процесс J этапа 2 каждую секунду пишет `/workers/coordination/etcdnode/heartbeats/<instance>`.
Эти ключи отсутствуют в каноническом списке пульсов `arch/etcdnode/02-snapshots.md` §3.1 и в `PulseKeys.IsPulse`, поэтому `ChangeMapDiff.IsImportant` считает их важным изменением, лидер непрерывно снимает DR-слепки.
Лог `/tmp/datacluster-stage2-int-etcdnode.log` (строки 3–18): 4 теста `SnapshotAgentTests` падают по `agent did not reach a quiet phase (snapshot key set keeps changing) in 30 s` (`SnapshotAgentTests.cs:127-152`), ещё 4 падают каскадно (1 мс) после сломанной общей фикстуры.

## План (arch-first, без расширения скоупа)

1. Обновить канон `arch/etcdnode/02-snapshots.md` §3.1: строка префикса `/workers/coordination/` и одно предложение в обосновании; ссылки строго иерархичные; прочие файлы канона не трогать.
2. Точечно обновить `src/DataCluster.EtcdNode.Core/PulseKeys.cs`: `IsPulse` + XML-комментарий в том же месте.
3. Добавить один юнит-тест в `PulseKeysTests.cs`: heartbeat-ключи `etcdnode`/`s3worker` — пульс, рабочий `/workers/counts/s3worker` — не пульс.
4. Проверка: Release-сборка отдельной командой (0 Warning(s)/0 Error(s)) → юнит-тесты `DataCluster.EtcdNode.UnitTests` с `--no-build` (Failed: 0, Skipped: 0, ожидаемо Passed: 578).

## Чек-лист и результаты

- [x] Обязательное чтение правил, спеки, плана, канона, кода и логов
- [x] Шаг 1: канон `arch/etcdnode/02-snapshots.md` §3.1
- [x] Шаг 2: `src/DataCluster.EtcdNode.Core/PulseKeys.cs`
- [x] Шаг 3: юнит-тест `PulseKeys`/`ChangeMapDiff`
- [x] Шаг 4: Release-сборка (`0 Warning(s)/0 Error(s)`)
- [x] Шаг 5: юнит-тесты `--no-build` (`Failed: 0, Skipped: 0`)

## Результаты шагов

- **Чтение:** прочитаны `AGENTS.base.md`, `TASKS.md`, `TESTS.md`, `AGENTS.md` worktree, `spec.md` (§4.4, §7), `stage-2/plan.md` (Global Constraints), канон `02-snapshots.md` §3.1, `00-etcd-contract.md` §1, `12-worker-coordination.md` §1, `processes/j-worker-coordination.md`, код `PulseKeys.cs`, `ChangeMapDiff.cs`, `SnapshotSchedule.cs`, `PulseKeysTests.cs`, `ChangeMapDiffTests.cs`, лог `/tmp/datacluster-stage2-int-etcdnode.log` (строки 3–18), `SnapshotAgentTests.cs:127-152`. Причина подтверждена: `/workers/coordination/etcdnode/heartbeats/<instance>` пишется process J каждую секунду и не входит в `IsPulse`.
- **Шаг 1 (канон):** `arch/etcdnode/02-snapshots.md` §3.1 — добавлена строка «префикс `/workers/coordination/` | лидер EtcdNode (процесс J, `/etcd/instances/<id>`+`/etcd/api/<id>`) и воркеры через `POST /api/s3worker/heartbeat` | по тику/отметкам живости» и одно предложение в обоснование. Прочие файлы канона не тронуты, новые ссылки не добавлены.
- **Шаг 3 (RED, до кода):** в `src/tests/DataCluster.EtcdNode.UnitTests/PulseKeysTests.cs` добавлен 1 `[Fact]` `WorkerCoordinationHeartbeats_ArePulses_ButWorkerCounts_IsImportant`: `etcdnode`/`s3worker` heartbeat — пульс (перезапись не важна по `ChangeMapDiff.IsImportant`), `/workers/counts/s3worker` — не пульс (появление важно). RED проверен: `dotnet build src/tests/DataCluster.EtcdNode.UnitTests -c Release` `EXIT=0` (`/tmp/stage2-pulse-red-build.log`), `dotnet test ... --no-build --filter ...` → `Failed: 1, Passed: 0, Skipped: 0, Total: 1`, `EXIT=1`, `Expected PulseKeys.IsPulse(etcdHeartbeat) to be True, but found False` (`/tmp/stage2-pulse-red-test.log`).
- **Шаг 2 (код):** `src/DataCluster.EtcdNode.Core/PulseKeys.cs` — в `IsPulse` добавлена проверка `key.StartsWith("/workers/coordination/", StringComparison.Ordinal)`, обновлён XML-комментарий в том же месте.
- **Шаг 4 (Release-сборка):** `dotnet build src/DataCluster.slnx -c Release --nologo` (с захватом лока `/tmp/stage2-build.lock`, env-префикс `/tmp`-обход) → `Build succeeded. 0 Warning(s), 0 Error(s)`, `EXIT=0` (`/tmp/stage2-pulse-green-build.log`).
- **Шаг 5 (юнит-тесты):** `dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo` → `Passed! - Failed: 0, Passed: 578, Skipped: 0, Total: 578, Duration: 22 s`, `EXIT=0` (`/tmp/stage2-pulse-green-test.log`); 578 = 577 + 1 новый тест.

- **Правка по ревью (п. 1, Низкая):** в `02-snapshots.md` §3.1 в графе «Кто пишет» новой строки оставлена ссылка `[00-etcd-contract.md](00-etcd-contract.md) §1`, добавленное предложение в обоснование удалено; строка префикса и ритм сохранены, код/тесты не тронуты, проверка — чтением `git diff` (сборка/тесты не запускались).

## Не проверено

- `DataCluster.E2ePrepare` и интеграционные серии (в т.ч. `SnapshotAgentTests`) — по заданию выполняет лид после приёмки правки.
