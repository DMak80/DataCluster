# Артефакт Task 7 этапа 10: финальные гейты, отчёт и самопроверка плана

Worktree: `.worktrees/feat-s3worker-stage-10`, ветка `feat-s3worker-stage-10`, база `43a3045`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-10/plan.md` §4 Task 7.
Логи: `/tmp/datacluster-stage10-checks/`.
Решение пользователя по N4: `src/DataCluster.AdminPanel.Api/wwwroot/index.html` не откатывать,
оставить UPDATE в рамках этапа 10 и провести финальные гейты с этим файлом (в том числе
статическую проверку `git status --porcelain` с учётом разрешённого файла).

## Чек-лист

- [x] Шаг 1.1: Release-сборка решения
- [x] Шаг 1.2: 8 юнит-серий по очереди
- [x] Шаг 1.3: `DataCluster.E2ePrepare`
- [x] Шаг 1.4: 3 интеграционные серии по очереди (с публикацией S3-зонда перед серией S3Worker)
- [x] Шаг 1.5: статические гейты и `git status --porcelain`
- [x] Шаг 2: самопроверка таблицы §2 и счётчиков, отчёт

## Шаг 1.1: Release-сборка решения

`dotnet build src/DataCluster.slnx -c Release --nologo -p:ExpectedBranch=feat-s3worker-stage-10`
с env-префиксом обхода `/tmp`: `EXIT=0`, `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`,
26 проектов, `Time Elapsed 00:00:17.62`. Лог: `/tmp/datacluster-stage10-checks/t7-build-release.log`.

## Шаг 1.2: 8 юнит-серий

Все 8 команд запущены строго по очереди отдельно от сборки, с `-c Release --no-build --nologo`
и env-префиксом обхода `/tmp`; каждая: `EXIT=0`, `Failed: 0`, `Skipped: 0`.

| Серия | Лог `/tmp/datacluster-stage10-checks/` | Passed / Total |
|---|---|---|
| Shared.Core | `t7-unit-Shared.Core.log` | 82 / 82 |
| Shared.Docker | `t7-unit-Shared.Docker.log` | 92 / 92 |
| Shared.Etcd | `t7-unit-Shared.Etcd.log` | 128 / 128 |
| Shared.Metrics | `t7-unit-Shared.Metrics.log` | 28 / 28 |
| EtcdNode | `t7-unit-EtcdNode.log` | 802 / 802 |
| StartupPanel | `t7-unit-StartupPanel.log` | 186 / 186 |
| AdminPanel | `t7-unit-AdminPanel.log` | 176 / 176 |
| S3Worker | `t7-unit-S3Worker.log` | 128 / 128 |
| **Итого** | | **1622 / 1622** |

Фактическая база до этапа 10: `1622 - 42 = 1580` (на 2 больше зафиксированных
в плане `1578` за счёт регрессионных юнитов Task 9 этапа 9, как оговорено в §2 плана);
`S3Worker.UnitTests` = `128` (86 + 42), `AdminPanel` = `176`, `EtcdNode` = `802` без изменений.

## Шаг 1.3: `DataCluster.E2ePrepare`

`dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` с env-префиксом обхода `/tmp`:
`EXIT=0`, `preparing 4 local images`, `done in 28 s`, без `COPY src/` и без push в registry
(лог `/tmp/datacluster-stage10-checks/t7-e2eprepare.log`).

- `datacluster/s3worker:feat-s3worker-stage-10`: `REUSE fingerprint=8bf54998dc999239`
  (новый отпечаток этапа 10, включающий `S3Worker.Core`/`S3Worker.App`; образ собран
  `REBUILD` в Task 6, лог `/tmp/datacluster-stage10-checks/t6-e2eprepare.log:14-16`,
  поэтому повторный запуск в Task 7 корректно переиспользует его без пересборки).
- `datacluster/adminpanel:feat-s3worker-stage-10`: `REBUILD fingerprint=a8761f2625667a0b`
  (отпечаток изменился относительно `8d5683bb35e824a2` из Task 6 из-за оставленного
  по решению N4 UPDATE `src/DataCluster.AdminPanel.Api/wwwroot/index.html`; сборка
  статики и publish выполнены на хосте).
- `datacluster/etcdnode` (`62d9c83009365c83`) и `datacluster/startup-panel`
  (`fda747c7f5b8b8e1`): `REUSE`.

## Шаг 1.4: 3 интеграционные серии

Все 3 серии запущены строго по очереди, `-c Release --no-build --nologo`, с env-префиксом
обхода `/tmp`; перед каждой и после каждой сняты 3 снимка (`docker ps -aq`, `volume ls -q`,
`network ls -q`).

| Серия | Лог `/tmp/datacluster-stage10-checks/` | Результат | 3 diff зачистки |
|---|---|---|---|
| AdminPanel (17) | `t7-integration-AdminPanel.log` | `EXIT=0`, `Passed: 17, Failed: 0, Skipped: 0`, 7 с | `t7-snap-after-adminpanel.log`: 0 / 0 / 0 |
| EtcdNode (136) | `t7-integration-EtcdNode.log` | `EXIT=0`, `Passed: 136, Failed: 0, Skipped: 0`, 10 m 10 s | `t7-snap-after-etcdnode.log:4-6`: 2 / 7 / 0 до зачистки; `t7-etcdnode-cleanup.log:8-10`: 0 / 0 / 0 после удаления 4 томов |
| S3Worker (20) | `t7-integration-S3Worker.log` | `EXIT=0`, `Passed: 20, Failed: 0, Skipped: 0`, 1 m 28 s | `t7-snap-after-s3worker.log`: 0 / 0 / 0 |

Перед серией S3Worker однократно опубликован S3-зонд во `/tmp/datacluster-s3probe-build/publish`
(`t7-s3probe-publish.log`: `EXIT=0`, `AWSSDK.S3 3.7.511.8` из локального кэша `/tmp`);
исходники созданы заново по `plan.md` Task 6 Шаг 1, так как общий каталог был удалён
после серии Task 6. После завершения серии общий `/tmp/datacluster-s3probe-build/` удалён
(`t7-s3probe-cleanup.log`), пер-сценарных `/tmp/datacluster-s3probe-<RunTag>/` не осталось.
Телеметрия в `/tmp/datacluster-s3worker-it-<RunTag>/`: 12 файлов с `buckets-ok:` и
12 `owned-inventory.txt` с `/s3probe-` (с учётом сохранённых артефактов Task 6).

**Замечание по зачистке EtcdNode:** первый снимок сразу после серии показал
2 / 7 / 0 (`t7-snap-after-etcdnode.log:4-6`: 2 контейнера, 7 томов, 0 сетей);
к моменту инспекта 3 из 7 томов исчезли, и в `t7-etcdnode-diff-inspect.log:2-11`
зафиксированы 1 транзиентный контейнер ryuk (`d09293f6f5da`) и 4 анонимных тома,
созданных в ходе этого прогона (`08:59:34Z`, `09:03:01Z`,
`t7-etcdnode-volume-inspect.log:4,15,26,37`). Все 4 тома не имели ссылок ни от
одного контейнера (`t7-etcdnode-cleanup.log:1`) и удалены точечно по точным ID
(own-only, `t7-etcdnode-cleanup.log:2-6`); повторный снимок
`t7-etcdnode-cleanup.log:8-10` дал 0 / 0 / 0.
Мониторинг EtcdNode (10 m 10 s): прогресс и телеметрия фиксировались каждые ≤ 2 мин
в `t7-progress-etcdnode.log`, тест не прерывался; сбоев и флаков нет.

## Шаг 1.5: статические гейты

Лог `/tmp/datacluster-stage10-checks/t7-static.log`:

| Проверка | Ожидание | Факт |
|---|---|---|
| `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/` | пусто | пусто, `SKIP_EXIT=1` |
| `grep -rn 'DllImport\|LibraryImport' src/ --include='*.cs'` | пусто | пусто, `PINVOKE_EXIT=1` |
| `grep -rn 'IEtcdGateway\|/v3/kv/\|Shared.Etcd' src/DataCluster.S3Worker.Core src/DataCluster.S3Worker.App` | пусто | пусто, `LEGACY_EXIT=1` |
| `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker/` | пусто | пусто, `CANON_EXIT=1` |
| `grep -rn 'feat-s3worker-stage-9' src/tests/DataCluster.S3Worker.UnitTests/` | пусто | пусто, `STAGE9_EXIT=1` |
| `grep -c 'AssemblyMetadata Include="ExpectedBranch"' src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj` | `1` | `1` |
| `git diff --check` | `EXIT=0` | `DIFFCHECK_EXIT=0` |
| `git status --porcelain` | только файлы §3.1–§3.2 и `docs/.../stage-10/` | перечисленные файлы + разрешённый N4 `src/DataCluster.AdminPanel.Api/wwwroot/index.html`, посторонних нет |

Дополнительно проверено (`t7-e2e-dockerfiles2.log`, `t7-e2e-dockerfiles.log`):
в 4 E2E-Dockerfile (`docker/adminpanel/Dockerfile.e2e`, `docker/etcdnode/Dockerfile`,
`docker/s3worker/Dockerfile`, `docker/startup-panel/Dockerfile`) нет `COPY src/` и sdk-стадий
(`E2E_COPYSRC_EXIT=1`); `docker image inspect` подтвердил метки
`dc.image.inputs` `8bf54998dc999239` (s3worker) и `a8761f2625667a0b` (adminpanel), push в
registry не выполнялся. Не-E2E `docker/adminpanel/Dockerfile` (продакшн-сборка, не используется
`E2ePrepare`) содержит `COPY src/ ./src/` и к гейту E2E-образов отношения не имеет.

Решение N4 выполнено буквально: `src/DataCluster.AdminPanel.Api/wwwroot/index.html`
(UPDATE при пересборке SPA в `E2ePrepare`, `index-B7o7XXKF.js` → `index-DsbNHfOk.js`)
не откатывается, учтён как разрешённый файл в `git status --porcelain` и участвует в
финальных гейтах.

## Шаг 2: самопроверка плана

Сверка таблицы «спека → задача» и счётчиков §2 с фактами логов:

| Пункт §2 | План | Факт (логи) |
|---|---|---|
| Task 1 (канон, grep) | 0 юнитов | 0; `t1-red.log`, `t1-green.log`, `task1-artifact.md` |
| Task 2 (`SecretsPkiParsingTests`) | 10 | `Passed: 10`, `t2-green-test.log` |
| Task 3 (`ClusterSecretsStoreTests`) | 10 | `Passed: 10`, `t3-green-test.log`, `t3-fix-test.log` |
| Task 4 (`PkiStoreTests`) | 10 | `Passed: 10`, `t4-green-test.log` |
| Task 5 (`InstanceEnvComposerTests` + `BucketProvisionerTests`) | 12 | `Passed: 12`, `t5-green-test.log` |
| Итого новых юнитов Tasks 2–5 | +42 | `86 → 128` (`t2/t3/t4/t5-full-series.log`, `t7-unit-S3Worker.log`) |
| 8 юнит-серий Task 7 | база + 42 | `1622` = `1580 + 42`, `Failed: 0`, `Skipped: 0` (`t7-unit-*.log`) |
| `DataCluster.AdminPanel.IntegrationTests` | 17 без изменений | `17 / 17` (`t7-integration-AdminPanel.log`) |
| `DataCluster.EtcdNode.IntegrationTests` | 136 без изменений | `136 / 136` (`t7-integration-EtcdNode.log`) |
| `DataCluster.S3Worker.IntegrationTests` | 12 → 20 | `20 / 20` (`t7-integration-S3Worker.log`) |
| Интеграции суммарно | 17 + 136 + 20 | `173 / 173`, `Failed: 0`, `Skipped: 0` |

Самопроверка §7 плана: покрытие спеки §3.4, §5, §6.1–§6.3, §7 подтверждено живыми
сценариями и финальными гейтами; сканирование заглулок и скипов (`t7-static.log`),
согласованность типов (сборка решения `0 Warning(s), 0 Error(s)`) и границы этапа 10
(`DeferredMeshGovernor` сохранён, эндпоинты этапа 11 не реализовывались) расхождений не дали.

## Итог, риски, откат и «не проверено»

**Итог:** Task 7 выполнена целиком за один заход. Все гейты Шага 1 зелёные:
Release-сборка решения (`0 Warning(s), 0 Error(s)`), 8 юнит-серий (`1622/1622`,
в том числе `S3Worker` `128/128`, +42 новых), `E2ePrepare` (`EXIT=0`, 4 образа,
новый отпечаток `s3worker` `8bf54998dc999239` без `COPY src/` и push), 3 интеграционные
серии (`17/17`, `136/136`, `20/20`), 3 пустых diff зачистки после каждой, телеметрия
в `/tmp/datacluster-*`, статика и `git status --porcelain` с учётом разрешённого
решением N4 `src/DataCluster.AdminPanel.Api/wwwroot/index.html`. Нестабильных тестов
и скипов нет; бюджеты и таймауты не менялись; P/Invoke и прямой etcd-клиент отсутствуют.

**Риски и их снятие:**
- Несовместимость клиентской peer-PKI / S3-запросов с `owns3:dev` — снята 20 живыми
  сценариями, включая sidecar-зонд изнутри GUID-сети (`buckets-ok:`).
- Отсутствие условной записи в канале 3 — снято клэймом `<C>`, проверкой отсутствия
  и послезаписной сверкой (юниты и живые сценарии).
- `S3Worker:Bucket` обязателен — fail-fast до `:8080`, харнесс передаёт
  `S3Worker__Bucket`; сборка решения и интеграции зелёные.
- Оставленный по N4 `wwwroot/index.html` меняет отпечаток `adminpanel`
  (`a8761f2625667a0b`) — подтверждён `E2ePrepare` и `AdminPanel` 17/17; претензий
  к содержимому файла нет.
- 4 анонимных тома, оставшихся после серии EtcdNode, — удалены точечно по точным ID
  после снятия `docker volume inspect` и проверки отсутствия ссылок от контейнеров;
  повторный снимок дал 3 пустых diff.

**Откат в обратном порядке (до коммита в feature-ветке):** Task 7 → 6 → 5 → 4/3 → 2 → 1
(удалить отчёты/логи, вернуть два файла харнесса Tasks 6, вернуть `Program.cs` и
`Core.csproj` и удалить 4 файла Tasks 5, удалить 3 файла Tasks 4/3, вернуть 4 файла
Task 2 и удалить `SecretsPkiParsingTests.cs`, откатить 2 файла `arch/s3worker/`).
`src/DataCluster.AdminPanel.Api/wwwroot/index.html` по решению N4 не откатывается.

**Не проверено (вне гейтов Task 7):**
- Публикация образов в registry `192.168.0.1:5000` и развёртывание на внешнем хосте
  (registry недоступен; использованы локальные образы и обход NuGet через `/tmp`).
- Приёмочный прогон панели по `AGENTS.runtime.md` (compose → старт → повторный старт →
  export → stop → зачистка) и не-E2E `docker/adminpanel/Dockerfile` с `COPY src/` —
  в план этапа 10 и гейты Task 7 не входят.
- Функции этапа 11 (ротация кредов H, mesh/`links`/`denylist` G, зонды F, D/E) —
  вне скоупа этапа 10, `DeferredMeshGovernor` сохранён.
