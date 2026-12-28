# Артефакт Task 6 этапа 10: живые docker-сценарии и адаптация харнесса этапа 9

Worktree: `.worktrees/feat-s3worker-stage-10`, ветка `feat-s3worker-stage-10`, база `43a3045`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-10/plan.md` §4 Task 6.
Канон: `arch/s3worker/04-security.md` §1–§3, `02-cluster-lifecycle.md` §2/§5, `08-operability.md` §5, `processes/{a,c}.md`, `arch/s3-clusters/{02-keys,06-secrets}.md`; потребитель — `arch/etcdnode/02-snapshots.md` §1; правила — `AGENTS.testing.md`, `AGENTS.build.md`, `TESTS.md` §1–§5.
Логи: `/tmp/datacluster-stage10-checks/`.

## Чек-лист

- [x] Шаг 1 (подготовка харнесса и сценариев): `S3WorkerIntegrationEnvironment`, S3-зонд во `/tmp`, адаптация 6 сценариев этапа 9, 8 новых сценариев
- [x] Шаг 2 (зелёная фаза): однократная публикация зонда, прогон 20 интеграций, 3 пустых diff зачистки, телеметрия, уборка `/tmp`

## Шаг 1 (подготовка харнесса и сценариев)

Подготовлены вне репозитория общие на серию исходники и publish-артефакт S3-зонда:
`/tmp/datacluster-s3probe-build/src/{S3Probe.csproj,Program.cs}` и
`/tmp/datacluster-s3probe-build/publish/S3Probe.dll`. Публикация однократно
(`/tmp/datacluster-stage10-checks/t6-s3probe-publish.log`): `EXIT=0`,
`S3Probe -> /tmp/datacluster-s3probe-build/publish/`, `AWSSDK.S3 3.7.511.8`
из локального кэша `/tmp`, правок репозитория и подмены результата нет.

Изменены `S3WorkerIntegrationEnvironment.cs` (env `S3Worker__Bucket`,
`S3WORKER_OWNS3__REPLICATIONRECONCILEINTERVALSEC=0`, переход на `owns3:dev`,
полупара спец-пары для fail-fast, sidecar-зонд `s3probe-<RunTag>-<seq>` без
`--rm` с `probe.json` 0600, телеметрия и ассерт имён включая зонды, удаление
пер-сценарного `/tmp/datacluster-s3probe-<RunTag>/` в `DisposeAsync`, общие
проверки канонических `secrets`/PKI) и `S3WorkerLifecycleIntegrationTests.cs`
(6 сценариев: реальные `secrets`/PKI/env, удаление `SeededSecretsProvider` и
`secrets-deferred`, надзор воркера с производственными швами, `OwnS3BaseImage`).
Создан `S3WorkerSecretsBucketsIntegrationTests.cs` с 8 сценариями:
`Create_GeneratesCanonicalSecretsAndPki`, `Create_EnsuresPerInstallBucket`,
`Create_EtcdBackupClusterUsesSpecialPairAndEtcdBackupsBucket`,
`Create_EtcdBackupWithoutSpecialPair_422`, `Create_SecondEtcdBackupCluster_409`,
`Startup_HalfEtcdBackupSpecialPair_FailFast`,
`Supervise_RecreatesWithSameSecretsAndPki`, `Delete_CleansSecretsAndPkiKeys`.

Сборка проекта (`/tmp/datacluster-stage10-checks/t6-build2.log`): `EXIT=0`,
`0 Warning(s), 0 Error(s)` (первая сборка выявила 3 ошибки компиляции в новых
тестах — цепочка `.NotContain` и `CS8602`; исправлены, повторная зелёная).

## Шаг 2 (зелёная фаза)

Выполнены `E2ePrepare` (`/tmp/datacluster-stage10-checks/t6-e2eprepare.log`: `EXIT=0`, `preparing 4 local images`, `s3worker-image datacluster/s3worker:feat-s3worker-stage-10: REBUILD fingerprint=8bf54998dc999239`, без `COPY src/` и push) и первый прогон серии (`/tmp/datacluster-stage10-checks/t6-integration.log`): `Failed: 1, Passed: 19, Skipped: 0, Total: 20`.

**Разбор падения (не флак, причина исправлена):** `Startup_HalfEtcdBackupSpecialPair_FailFast`
получил пустой `docker logs` при `EXIT=133`. По телеметрии
`/tmp/datacluster-s3worker-it-421556d5` и `/tmp/datacluster-s3worker-it-b46f1722`
(`inspect.json`, `fake-state.txt`) контейнер завершился до `:8080`,
`discoveryCalls=0`, `settings=[]`; прямой запуск с тем же env воспроизвёл точную
диагностику (`Unhandled exception. System.ApplicationException: S3W_ETCD_BACKUP_* half pair is not allowed`)
в **stderr** (1244 байта), при этом stdout пуст. Причина — `DockerAsync` харнесса
возвращал только stdout и отбрасывал stderr `docker logs`, куда CLR пишет
необработанное исключение. Хронология разбора: первый полный прогон
`/tmp/datacluster-stage10-checks/t6-integration.log` (`Failed: 1, Passed: 19`),
промежуточная сборка `/tmp/datacluster-stage10-checks/t6-build3.log`
(`EXIT=0`, `0 Warning(s), 0 Error(s)`; проверка гипотезы о гонке драйвера логов,
опровергнутая прямым замером, лишнее ожидание убрано), промежуточный полный
прогон `/tmp/datacluster-stage10-checks/t6-integration2.log` (тот же отказ
`Failed: 1, Passed: 19`, `Expected string "" to contain ...`), затем контрольная
проверка `/tmp/datacluster-stage10-checks/t6-half-verify.log` (`Passed: 1`) после
финальной правки `DockerLogsCombinedAsync` (stdout + stderr, использован в
`ContainerLogsAsync` и в сборе телеметрии teardown). Проверка текста диагностики
не ослаблена, таймауты не изменены, skip/ретраи теста не добавлены. Сохранённые
объекты проанализированных запусков удалены own-only по метке до повторного прогона.

Повторный прогон после исправления `DockerLogsCombinedAsync` (сборка
`/tmp/datacluster-stage10-checks/t6-build4.log`: `EXIT=0`, `0 Warning(s),
0 Error(s)`) и полная серия (`/tmp/datacluster-stage10-checks/t6-integration3.log`):
`Passed! - Failed: 0, Passed: 20, Skipped: 0, Total: 20`, `EXIT=0`,
Duration 1 m 27 s.

## Устранение замечаний ревью N1, N2, N3, N5

- **N1** (`S3WorkerSecretsBucketsIntegrationTests.cs`, сценарий (1)): добавлена
  проверка непустоты журнала `/s3worker/work/<C>` (`ClusterClaims.WorkKey(cluster)`)
  и `AssertNoSecretLeaks("work journal", workJournal, secrets, nodeIssued.Value)` —
  значения секретов и приватные ключи в доменном журнале теперь проверяются явно.
- **N2** (`S3WorkerIntegrationEnvironment.cs`, `ProbeBucketsAsync`): `probe.json`
  создаётся через `FileStream` с `FileMode.CreateNew` и
  `UnixCreateMode = UserRead | UserWrite` (0600 на момент создания), запись идёт
  сразу в этот поток; отдельный `SetUnixFileMode` после записи убран.
- **N3** (`S3WorkerLifecycleIntegrationTests.cs:10`): ссылка в заголовке
  исправлена на `этап 10 (plan.md §4 Task 6)`.
- **N4** (`wwwroot/index.html`): не трогался — ожидается решение лида.
- **N5**: хронология разбора дополнена `t6-integration2.log` и `t6-build3.log`
  с явным указанием финальной правки `DockerLogsCombinedAsync`.

Сборка после правок N1–N3 (`/tmp/datacluster-stage10-checks/t6-fix-build.log`):
`EXIT=0`, `0 Warning(s), 0 Error(s)`. Первая проверочная серия
(`/tmp/datacluster-stage10-checks/t6-fix-integration.log`): `Passed! - Failed: 0,
Passed: 20, Skipped: 0, Total: 20`, `EXIT=0`, Duration 1 m 30 s; телеметрия
`sidecar`-зонда (`8` файлов `buckets-ok:`, `8` `owned-inventory.txt` с
`/s3probe-`), пер-сценарные `/tmp/datacluster-s3probe-<RunTag>/` удалены,
diff контейнеров и томов пустой. При этом в снимке сетей изменился ID
системной сети `bridge` (`f98bfd3bf078` → `98742b704a78`, создана демоном
в 08:42:33Z во время прогона): вспомогательные `docker run --rm` для маркера
на томе запускались без `--network` и задевали default bridge. Для устранения
причины все 4 таких вызова переведены на `--network none`
(`t6-fix2-build.log`: `EXIT=0`, `0 Warning(s), 0 Error(s)`).

Финальная проверочная серия (`/tmp/datacluster-stage10-checks/t6-fix2-integration.log`):
`Passed! - Failed: 0, Passed: 20, Skipped: 0, Total: 20`, `EXIT=0`,
Duration 1 m 28 s. Снимки до/после
`/tmp/datacluster-stage10-checks/t6-fix2-{before,after}-{containers,volumes,networks}.txt`
(`t6-fix2-verify.log`): `DIFF_containers=0`, `DIFF_volumes=0`,
`DIFF_networks=0`; телеметрия sidecar-зонда (`10` файлов `buckets-ok:` и
`10` `owned-inventory.txt` с `/s3probe-`), пер-сценарные
`/tmp/datacluster-s3probe-<RunTag>/` удалены `DisposeAsync`; общий
`/tmp/datacluster-s3probe-build/` удалён после серии. Статические гейты
(`t6-fix2-verify.log`): `SKIP_EXIT=1`, `PINVOKE_EXIT=1`, `LEGACY_EXIT=1`,
`DIFFCHECK_EXIT=0`.

| Проверка | Факт |
|---|---|
| 3 diff до/после (`docker ps -aq`, `volume ls -q`, `network ls -q`) | пустые (`DIFF_containers=0`, `DIFF_volumes=0`, `DIFF_networks=0`), логи `/tmp/datacluster-stage10-checks/t6-{,fix2-}{before,after}-*.txt` |
| Телеметрия в `/tmp/datacluster-s3worker-it-<RunTag>/` (включая sidecar-зонд) | 2 файла `container-*.log` с `buckets-ok:` на серию (10 суммарно); `owned-inventory.txt` содержит `/s3probe-<RunTag>-<seq>` |
| Пер-сценарные `/tmp/datacluster-s3probe-<RunTag>/` (probe.json 0600) | удалены `DisposeAsync` при любом исходе, остатков нет |
| Общий `/tmp/datacluster-s3probe-build/` | удалён после завершения серии; при следующей серии воссоздаётся и публикуется однократно |
| `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/` | пусто, `EXIT=1` |
| `grep -rn 'DllImport\|LibraryImport' src/ --include='*.cs'` | пусто, `EXIT=1` |
| `grep -rn 'OwnS3TestImage\|secrets-deferred\|SeededSecretsProvider' src/tests/DataCluster.S3Worker.IntegrationTests/` | пусто, `EXIT=1` |
| `git diff --check` | `EXIT=0` |

## Итог и непроверенное

**Итог:** Task 6 выполнена целиком за один заход. Адаптирован харнесс этапа 9
(`S3Worker__Bucket`, `S3WORKER_OWNS3__REPLICATIONRECONCILEINTERVALSEC=0`,
переход на `owns3:dev`, реальные `secrets`/PKI/env вместо `SeededSecretsProvider`
и `secrets-deferred`, собственный надзор воркера с производственными швами);
создан S3-зонд во `/tmp` (publish-артефакт общий на серию, пер-сценарный
`probe.json` 0600, sidecar без `--rm` изнутри GUID-сети, телеметрия и ассерт
имён); добавлены 8 живых сценариев. Устранены замечания ревью N1, N2, N3, N5
(N4 ожидает решения лида); вспомогательные контейнеры для маркера на томе
изолированы `--network none`, чтобы не задевать системную сеть `bridge`.
Подтверждено: `E2ePrepare` `EXIT=0` (`s3worker:feat-s3worker-stage-10 REBUILD`),
сборка после правок `EXIT=0`, финальная серия 20/20 интеграций зелёные,
3 пустых diff зачистки (`t6-fix2-verify.log`), статика зелёная.

**Побочный эффект `E2ePrepare` вне скоупа Task 6:** пересборка SPA обновила
трекующий файл `src/DataCluster.AdminPanel.Api/wwwroot/index.html`
(`index-B7o7XXKF.js` → `index-DsbNHfOk.js`). Файл не трогался вручную; он
участвует в отпечатке `dc.image.inputs` образа `datacluster/adminpanel:feat-s3worker-stage-10`,
поэтому не откатывался до решения лида по итоговому `git status` (Task 7).

**Не проверено (по скоупу Task 6):** финальные гейты этапа 10 (Release-сборка
решения, 8 юнит-серий, `AdminPanel`/`EtcdNode` интеграции, статический гейт
`git status` Tasks 7); работа уже опубликованного `/tmp/datacluster-s3probe-build`
в повторной серии Task 7 (удалён после серии по плану, воссоздаётся харнессом).
Инфраструктурный обход: `-p:NuGetAudit=false` при сборках/публикации из
локального кэша `/tmp`, правок репозитория и подмены результата нет.
