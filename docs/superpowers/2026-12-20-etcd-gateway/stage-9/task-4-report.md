# Этап 9 — задача 4: сквозные сверки, гейты и полный приёмочный прогон стартовой панели (отчёт исполнителя)

- Дата: 2026-12-24 (Europe/Moscow)
- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`, ветка `feat-etcd-gateway`
- HEAD на старте: `3c9a8d4` (задачи 0–3 закоммичены лидом; ревью задачи 3 идёт параллельно и трогает только `stage-9/review.md` — не трогалось)
- База диффа этапа: `9efb693a187722041b95394c30da7b12856da264`
- Каталог артефактов: `/tmp/datacluster-stage9-checks/` (приёмка — `/tmp/datacluster-stage9-checks/accept/`)
- Единственный создаваемый файл в репозитории: этот отчёт. Код/канон/тесты/бюджеты не менялись. Коммиты не делались.
- Env-префикс (литерально при каждой команде): `NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`

## Чек-лист

- [x] Шаг 1. §6 п.1–2: границы диффа, grep канона/кода, секреты, гигиена
- [x] Шаг 2. §6 п.3–4: свежая Release-сборка (0/0) и семь юнит-серий (126/511/70/85/28/122/154)
- [x] Шаг 3. §6 п.5: `DataCluster.E2ePrepare` (три образа, `[PHASE]`, `EXIT=0`)
- [x] Шаг 4. §6 п.6: интеграционные серии EtcdNode 93/0/0 и AdminPanel 9/0/0 + зачистка/телеметрия
- [ ] Шаг 5. §6 п.7: полный приёмочный прогон стартовой панели — **ВЫПОЛНЕН ДО ШАГА `panel-ready`, ПРОВАЛ ГЕЙТА**: `run=Failed`, `panel-ready` Failed «adminpanel не стала healthy за 100 с» (причина — вне области этапа 9, см. §6). Шаги 7.3 (часть после Completed)/7.4/7.5/7.6/7.7 не достигнуты; повторный прогон не выполнялся (запрещено без анализа и согласия)
- [x] Шаг 6. §7: риски, телеметрия, `[PHASE]`, непроверенное, отклонения

## 1. Шаг 1 — границы диффа, grep канона/кода, секреты, гигиена (§6 п.1–2)

Скрипт проверок: `/tmp/datacluster-stage9-checks/gate1.sh`; полный вывод каждой команды — `/tmp/datacluster-stage9-checks/gate1-<имя>.log` (в конце лога `EXIT=<код>`), сводка — `/tmp/datacluster-stage9-checks/gate1-all.txt`; добор исправленных команд — `/tmp/datacluster-stage9-checks/gate1b-*.log`, сводка — `gate1b-all.txt`. Env окружения: Docker Desktop 4.103.0 (Engine 29.10.2, darwin/arm64), `dotnet 11.0.100`, сокет `/Users/demakaev/.docker/run/docker.sock` существует; `lsof` 5080/7080 на старте пуст (EXIT=1); контейнеры до прогона: `some-postgres`, `some-redis` (чужие, не трогались), сети `bridge/host/none`.

### п.1 Границы
| Проверка | Лог | Результат |
|---|---|---|
| `git diff --name-status 9efb693a… -- arch/ src/ deploy/ docker/` | `gate1-bounds-paths.log` | ровно 28 путей (M/A); python-сверка с эталонным списком плана (`gate1b-bounds-verify.log`): `expected 28 actual 28`, `missing: []`, `extra: []`, `MATCH`, EXIT=0 |
| `git diff --name-status 9efb693 -- docs/…/stage-9` | `gate1-bounds-stage9.log` | `M plan.md`, `A review.md`, `A task-0-report.md`…`task-3-report.md`; EXIT=0. `task-4-report.md` — untracked (этот отчёт), в `git diff` не входит |
| `git diff --name-only 9efb693 -- stage-1 … stage-8` | `gate1-bounds-stage1-8.log` | пусто, EXIT=0 |
| `git diff --name-only 9efb693 -- <чужие области: EtcdNode.*, AdminPanel.*, Shared.Core/Etcd/Metrics/Tls, docker, deploy/etcd, deploy/tls, frontend, arch/etcdnode, arch/adminpanel, arch/startup-panel/01,02,05, Zip, PasswordHasher, StartupDefaults, StartupParameters*, IStartupDocker, ContourDocker, ContourCleanup, AdminPanelSpecBuilder, EtcdNode/AdminPanel тесты>` | `gate1-bounds-foreign.log` | пусто, EXIT=0 |
| `git diff --check` | `gate1-diff-check.log` | пусто, EXIT=0 |
| `git status --short` | `gate1-git-status.log` | ` M …/stage-9/review.md` (параллельный ревьюер задачи 3), `?? …/stage-9/task-4-report.md` (этот отчёт), `?? src/.idea/` (чужой untracked, не коммитится, не трогался) — соответствует плану |

### п.2 Канон и код (grep)
| Проверка | Лог | Результат |
|---|---|---|
| `grep -n 'внутренний клиентский серт etcdnode\|InternalClientCertPem\|очищается по завершении прогона' arch/startup-panel/04-tls-zip.md` | `gate1-arch-04-tls.log` | 3 признака: строки 22, 45, 49; EXIT=0 |
| `grep -n 'https://host.docker.internal:<host-port>/api/etcd/password\|любой иной не-200 HTTP-ответ\|сетевые/TLS-ошибки\|HostIp=127.0.0.1\|очищается из памяти панели' arch/startup-panel/03-startup-process.md` | `gate1-arch-03-process.log` | все признаки (строки 40, 41); EXIT=0 |
| `grep -n 'вопрос 8\.4\|вопрос 8\.5\|БЕЗ host-портов' arch/startup-panel` | `gate1-arch-open-questions.log` / исправленный `-rn` → `gate1b-arch-open-questions-r.log` | план дал команду без `-r` на каталоге (grep: Is a directory, EXIT=2); исправлено на `grep -rn` — пусто, EXIT=1 (ожидаемо пусто) |
| `grep -n 'HostIp\|HostPort.*0\|NormalizeHostIp' IDockerEngine.cs DockerEngine.cs` | `gate1-docker-portmap.log` | `PortMap` с `HostIp` (IDockerEngine.cs:138-143), запись `HostIp` (DockerEngine.cs:1044-1045), `HostPort=""` при 0 (DockerEngine.cs:1040-1041), `NormalizeHostIp` в inspect (DockerEngine.cs:105, 915); EXIT=0 |
| `grep -n 'new PortMap(8080, 0, "127.0.0.1")\|new PortMap(ApiContainerPort, HostPort: 0, HostIp: BootstrapHostIp)' SeedSpecBuilder.cs SeedEnvTests.cs` | `gate1-seed-portmap.log` | непусто: `SeedSpecBuilder.cs:144`, `SeedEnvTests.cs:139`; EXIT=0 |
| `grep -n 'Ports: \[\]' SeedSpecBuilder.cs` | `gate1-seed-ports-empty.log` | пусто, EXIT=1 (ожидаемо) |
| `grep -n 'InternalClientCn\|WithInternalClient\|InternalClientCertPem' TlsGenerator.cs TlsPackage.cs StartupOrchestrator.cs` | `gate1-tls-internal.log` | определение `InternalClientCn = "etcdnode"` (TlsGenerator.cs:16), `WithInternalClient` (137, 147, 159; TlsPackage.cs:7,18), вызов в оркестраторе (StartupOrchestrator.cs:289); EXIT=0 |
| `grep -n 'ETCDNODE_BOOTSTRAP_CA_PEM\|ETCDNODE_API_TLS_CLIENT_CERT\|ETCDNODE_API_TLS_CLIENT_KEY' SeedSpecBuilder.cs` | `gate1-seed-env-3keys.log` | 3 ключа: строки 116, 117, 118; EXIT=0 |
| `grep -rn 'ETCDNODE_ETCD_PASSWORD\|ETCDNODE_BOOTSTRAP_CA_KEY' StartupPanel.Core StartupPanel.Api --include='*.cs' --include='*.html'` | `gate1-forbidden-etcd-password-env.log` | пусто, EXIT=1 (ожидаемо) |
| `grep -rn 'EtcdPassword\|BootstrapCaKeyPem\|BootstrapClientKeyPem' StartupPanel.Core StartupPanel.Api` | `gate1-etcdpassword-occurrences.log` | 14 совпадений; чтением `StartupOrchestrator.cs:270-398` подтверждено: `EtcdPassword` только проверка пустоты, передача телом `PostPasswordAsync`, шаг/титул; `BootstrapCaKeyPem`/`BootstrapClientKeyPem` только поля `BootstrapTlsPackage`/генерация в `TlsGenerator.cs:128,130`; `Console`/`ILogger` со значением нет; EXIT=0 |
| `grep -rn 'Console.Write\|ILogger' StartupPanel.Core/Bootstrap StartupOrchestrator.cs` | `gate1-logging-check.log` | пусто, EXIT=1 (логгера нет вовсе) |
| `grep -n 'EtcdPassword\|All' StepIds.cs` | `gate1-stepids.log` | `EtcdPassword = "etcd-password"` (13), `All` (22-25): `SeedCreate, EtcdPassword, EtcdInit, ManagedNodes, PanelReady, SeedExit, SeedRemove, Verify` — `EtcdPassword` между `SeedCreate` и `EtcdInit`, всего 13 id; EXIT=0 |
| `grep -n '13 шагов\|13-й\|13 шага' StepIds.cs StartupRunState.cs StartupOrchestrator.cs Program.cs index.html` | `gate1-thirteen-steps.log` | есть: StepIds.cs:3, StartupRunState.cs:38, StartupOrchestrator.cs:10, Program.cs:10,51, index.html:79; EXIT=0 |
| `grep -rn '12 шагов\|12 шага\|12-го шага' StartupPanel.Core StartupPanel.Api` | `gate1-twelve-steps.log` | пусто, EXIT=1 (ожидаемо) |
| `grep -n 'EtcdPasswordAsync\|PostPasswordAsync\|ClearBootstrap\|SetBootstrap\|WithInternalClient' StartupOrchestrator.cs` | `gate1-orchestrator-bootstrap.log` | `ClearBootstrap` в начале (68) и в `finally` (116), шаг `EtcdPasswordAsync` после `SeedCreateAsync` (82; вызов SeedCreate 81), `WithInternalClient` (289), `SetBootstrap` (292), `PostPasswordAsync` (372); EXIT=0 |
| `grep -n 'RemoteCertificateNameMismatch\|CustomRootTrust\|BootstrapClientCertPem\|contourTls.CaPem' EtcdBootstrapClient.cs` | `gate1-bootstrap-client.log` | все признаки: 26 (клиентский серт из `bootstrap.BootstrapClientCertPem/KeyPem`), 27 (`contourTls.CaPem`), 74 (`CustomRootTrust`), 82 (`RemoteCertificateNameMismatch`); EXIT=0. Чтением файла: успех только при HTTP 200 (`BootstrapPasswordStatus`), иные коды — не успех |
| `grep -n '400\|409\|BadRequest\|Conflict' StartupPanel.Core/Bootstrap` | `gate1-bootstrap-status.log` / исправленный `-rn` → `gate1b-bootstrap-status-r.log` | план дал команду без `-r` (EXIT=2); исправлено на `grep -rn` — пусто, EXIT=1 (коды 400/409 как успех не хардкодятся; успех только 200) |
| `grep -n 'extra_hosts\|host.docker.internal:host-gateway\|127.0.0.1:5080:8080\|docker.sock' deploy/startup-panel/docker-compose.yml` | `gate1-compose.log` | есть: строки 20 (`127.0.0.1:5080:8080`), 22 (`docker.sock`), 23-24 (`extra_hosts`/`host.docker.internal:host-gateway`); EXIT=0 |
| `grep -nE '^[[:space:]]*restart:' deploy/startup-panel/docker-compose.yml` | `gate1-compose-restart.log` | пусто, EXIT=1 (ожидаемо; комментарий шапки не считается) |
| `grep -n 'RestartPolicy: "no"' SeedSpecBuilder.cs` | `gate1-seed-restart.log` / `gate1b-restartpolicy-all.log` | **отклонение от ожидания плана**: 1 совпадение (строка 156), а не 2. Причина (чтение `SeedSpecBuilder.cs:136-164`): обе перегрузки `BuildSpec` используют один литерал — вторая перегрузка (161-163) делегирует в первую (`=> BuildSpec(parameters, tls, BuildEnv(...))`), поэтому `RestartPolicy: "no"` применяется к обеим. Дефекта нет; grep-ожидание плана «2 (обе перегрузки)» неточно, проверка не ослаблена (обе перегрузки дают `"no"` по коду) |
| `grep -n 'Task.Delay\|AddSeconds' StartupOrchestrator.cs` | `gate1-orchestrator-delay.log` | только `StartupDefaults.ThresholdsNodeBootSec` (329, 530) и `StartupDefaults.LoopsScanIntervalSec` (через `poll`, 396/538), новых чисел/констант нет; EXIT=0 |
| `grep -n 'All_MatchesThirteenStepCanon\|EtcdPassword' StepIdsTests.cs StartupOrchestratorTests.cs` | `gate1-tests-stepids-orch.log` | 13-й шаг (`StepIdsTests.cs:6,11,15`) и 6 методов + Theory на 2 кода = 7 кейсов `EtcdPassword_*` (121,144,174,203,225,249); EXIT=0 |
| `grep -n 'WithInternalClient_' TlsGeneratorTests.cs` | `gate1-tests-tls.log` | 4 теста (208, 232, 244, 264); EXIT=0 |
| `grep -n 'Env_CarriesBootstrapCaAndInternalClientCert\|Env_WithoutInternalClientCertOrKey' SeedEnvTests.cs` | `gate1-tests-seedenv.log` | 2 теста (108, 123); EXIT=0 |
| `grep -n 'RunFailureAfterTlsSettings_ClearsBootstrap\|store.Bootstrap.Should().BeNull' BootstrapTlsTests.cs` | `gate1-tests-bootstraptls.log` | очистка: строки 57,111,134,160,172,185; EXIT=0 |
| `grep -c '\[Fact\]' PortBindingsTests.cs` | `gate1-tests-portbindings-fact.log` | 3; EXIT=0 |
| `grep -c '\[Fact\]'` / `grep -c '\[InlineData' EtcdBootstrapClientTests.cs` | `gate1-tests-client-fact.log`, `gate1-tests-client-inline.log` | 6 / 3 (итого 9 тест-кейсов); EXIT=0 |
| `git diff 9efb693 -- src \| grep -E '^\+.*(TODO\|FIXME)'` | `gate1-diff-todo.log` | пусто, EXIT=1 (ожидаемо) |
| `git diff 9efb693 -- src \| grep -E '^\+.*(skip\|Skip\|Ignore)'` | `gate1-diff-skip.log` / `gate1b-diff-skip-matches.log`, `gate1b-test-skip-names.log` | 2 совпадения — только `StringComparison.OrdinalIgnoreCase` в новых проверках `SeedEnvTests.cs:118-119` (`NotContain(... BOOTSTRAP_CA_KEY/BOOTSTRAP_CLIENT)`); `Skip`/`Ignore`-атрибутов/вызовов пропуска в диффе нет. Чтением подтверждено: это существующие проверки отсутствия приватного бутстрап-материала в env, не скипы |

**Итог §6 п.1–2:** все проверки соответствуют плану; два grep-ожидания плана уточнены фактом без ослабления (команды без `-r` по каталогу заменены на `-rn`; `RestartPolicy: "no"` — один литерал на обе перегрузки через делегирование). Дефектов этапа не выявлено.

## 2. Шаг 2 — свежая Release-сборка (§6 п.3)

Команда (литерально, как в плане):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage9-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-build-release.log
```
- Лог: `/tmp/datacluster-stage9-checks/gate-build-release.log`; время UTC 16:52:18–16:52:22 (3.08 с), `EXIT=0`.
- Итог: `Сборка успешно завершена.` / `Предупреждений: 0` / `Ошибок: 0` (строки 26–28 лога); все 22 проекта собраны в Release.
- Обходов NuGet/пакетов не потребовалось (restore прошёл штатно, `NUGET_PACKAGES` не менялся).

## 3. Шаг 2 — юнит-серии (§6 п.4)

Скрипт: `/tmp/datacluster-stage9-checks/run-units.sh` (семь отдельных команд подряд, каждая `-c Release --no-build`, env-префикс литерально при самой команде; прогресс/тайминги UTC — `/tmp/datacluster-stage9-checks/gate-units-progress.log`; сводка разбора — `gate-units-all.txt`). После сборки (§6 п.3) ничего не пересобиралось. Каждый лог содержит ровно одну строку результата.

| Серия | Лог | Строка результата | EXIT |
|---|---|---|---|
| Shared.Etcd.UnitTests | `/tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log` | `Passed! - Failed: 0, Passed: 126, Skipped: 0, Total: 126` (931 ms) | 0 |
| EtcdNode.UnitTests | `/tmp/datacluster-stage9-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log` | `Passed! - Failed: 0, Passed: 511, Skipped: 0, Total: 511` (19 s) | 0 |
| Shared.Core.UnitTests | `/tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log` | `Passed! - Failed: 0, Passed: 70, Skipped: 0, Total: 70` (8 s) | 0 |
| Shared.Docker.UnitTests | `/tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log` | `Passed! - Failed: 0, Passed: 85, Skipped: 0, Total: 85` (2 s) | 0 |
| Shared.Metrics.UnitTests | `/tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log` | `Passed! - Failed: 0, Passed: 28, Skipped: 0, Total: 28` (179 ms) | 0 |
| AdminPanel.UnitTests | `/tmp/datacluster-stage9-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log` | `Passed! - Failed: 0, Passed: 122, Skipped: 0, Total: 122` (3 s) | 0 |
| StartupPanel.UnitTests | `/tmp/datacluster-stage9-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log` | `Passed! - Failed: 0, Passed: 154, Skipped: 0, Total: 154` (33 s) | 0 |

Счётчики 126/511/70/85/28/122/154 — совпадают с ожидаемыми; `Failed: 0`, `Skipped: 0`, `EXIT=0` во всех семи; строк `Failed!` или `Passed!` с иными числами нет (`result_lines=1` в каждом логе). Тайминги серий: 16:52:44–16:54:04 UTC; ни одна фаза не длилась >60 с (максимум 33 с у StartupPanel). Скипов нет.

## 4. Шаг 3 — `DataCluster.E2ePrepare` (§6 п.5)

### Попытка 1 (штатная команда §6 п.5) — провал по правам на `~/.nuget/packages`
Команда:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage9-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-e2eprepare.log
```
- Результат: `EXIT=134` (лог сохранён: `/tmp/datacluster-stage9-checks/gate-e2eprepare-attempt1.log`), упало на первом шаге — `dotnet publish EtcdNode.App -c Release -r linux-arm64 --self-contained` вернул 1. Причина в дочернем логе `/tmp/datacluster-e2e-static-process-fallback-6522-etcdnode-publish.log` (копия: `/tmp/datacluster-stage9-checks/e2eprepare-attempt1-etcdnode-publish.log`):
  `error : Access to the path '/Users/demakaev/.nuget/packages/microsoft.aspnetcore.app.runtime.linux-arm64/11.0.0' is denied.` / `Operation not permitted`.
- Причина инфраструктурная: self-contained publish `net11.0`/`linux-arm64` требует runtime-пакеты 11.0.0, в `~/.nuget/packages` есть только 10.0.13–10.0.15, а запись в `~/.nuget/packages` из окружения агента запрещена. Не дефект кода/тестов этапа; образы не собирались, контейнеры не запускались.

### Инфраструктурный обход через `/tmp` (AGENTS.md, «не хватает прав»)
- `mkdir -p /tmp/datacluster-stage9-checks/nuget-packages && cp -cR ~/.nuget/packages/. /tmp/datacluster-stage9-checks/nuget-packages/` — клон APFS, `EXIT=0`, 12G (`/tmp/datacluster-stage9-checks/nuget-clone.log`); `~/.nuget/packages` не менялся. Как на этапе 8.
- Повторный запуск — с дополнительным env-префиксом `NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages` при самой команде (штатные env §6 сохранены):
```
NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage9-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-e2eprepare.log
```
- Результат попытки 2: **успех**, `EXIT=0`, лог `/tmp/datacluster-stage9-checks/gate-e2eprepare.log` (16 строк), UTC 16:56:00–16:56:49, `[PHASE] e2e-prepare: done in 47 s — tests can be run`.
- Строки `[PHASE]`/тайминги:
  - `etcdnode-image datacluster/etcdnode:dev`: publish self-contained linux-arm64 11 с → docker build → `ready in 5 s`;
  - `panel-image datacluster/startup-panel:dev`: publish 5 с → docker build → `ready in 5 s`;
  - `adminpanel-image datacluster/adminpanel:dev`: `npm ci` 2 с → `npm run build` 1 с → `dotnet publish` 8 с → docker build → `ready in 11 s`;
  - service probe `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`: `already present in 0 s`.
- Образы собраны на хосте из publish-артефактов (в `Program.cs` publish на хосте → `docker build` только с `COPY` артефактов; `COPY src/`/sdk-стадии нет). `docker image inspect` (лог `/tmp/datacluster-stage9-checks/gate-e2eprepare-images.log`, EXIT=0) подтверждает три образа:
  - `datacluster/etcdnode:dev` sha256:cd7f47411975757e74225e469e448b80306dc033dbd13e84311e6c8a91b1ff80 (created 16:56:14Z);
  - `datacluster/startup-panel:dev` sha256:4ad462caf63ca2ee65788f397346e5650b39f1c22d7e56949327d9bb58609d9f (created 16:56:23Z);
  - `datacluster/adminpanel:dev` sha256:915eb7740467d12693e27d4d1751092028d28129b432fa85ff67b85b456bd504 (created 16:56:45Z).
- Prepare ничего не запускал: `docker ps -a`/`network ls`/`volume ls` после него попарно совпадают с precheck-состоянием до прогона (`post-e2eprepare-*.diff` — пусто, EXIT=0), новых контейнеров/сетей/томов нет. Дефектов кода/тестов нет; первая попытка упала только по правам `~/.nuget/packages` (инфраструктура), обход через `/tmp` штатный, версии/файлы репозитория не менялись.

## 5. Шаг 4 — интеграционные серии (§6 п.6)

Серии — строго последовательно, на свежем Release (`--no-build`), после каждой — зачистка/ассерт чистоты и телеметрия. Журнал `[PHASE]` прочих гейтов: `/tmp/datacluster-stage9-checks/commands.log`.

### 5.1. EtcdNode.IntegrationTests — 93/0/0, `EXIT=0`
Команда (env-префикс литерально при самой команде):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-integration-etcdnode.log
```
- Лог: `/tmp/datacluster-stage9-checks/gate-integration-etcdnode.log`; UTC 16:57:06–17:01:42 (4 m 34 s).
- Результат: `Passed!  - Failed:     0, Passed:    93, Skipped:     0, Total:    93, Duration: 4 m 34 s - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`, `EXIT=0`. Ровно одна строка результата, `Failed!`/иных чисел нет; скипов нет.
- Старт подтверждён по логу в течение 3 с (`Тестовый запуск…`, `A total of 1 test files…`). Мониторинг (фоновый `/tmp/datacluster-stage9-checks/monitor-integration-etcdnode.sh`, лог `integration-etcdnode-monitor.log`, снапшоты каждые ~10 с): контейнеры серии (`etcdn-svc-9b0cfef8-*`, `node1..3-fc1d1464`, `etcd-node-1..3`, `testcontainers-ryuk-dc095c04-…`) живы и сменяются по сценариям, признаков зависания нет; в 17:01:38 (elapsed 272 с) шёл последний сценарий, в 17:01:48 — финальная строка `Passed!`.
- `[PHASE]`: `/tmp/datacluster-stage9-checks/commands.log` содержит `[PHASE] series=integration-etcdnode elapsed=61s — сняты logs/inspect контейнеров серии: /tmp/datacluster-stage9-checks/phase-integration-etcdnode-165807-logs.log, /tmp/datacluster-stage9-checks/phase-integration-etcdnode-165807-inspect.log` (снято в 16:58:07 UTC при elapsed=61 с, все контейнеры серии на тот момент; до удаления).
- Телеметрия фикстур (артефакты в `/tmp`, созданы в этой серии): `/tmp/datacluster-etcdl-it-fc1d1464`, `/tmp/datacluster-etcdn-it-dc13881d`, `/tmp/datacluster-etcdn-services-9b0cfef8`, `/tmp/datacluster-etcds-it-385c58d2` (полный список новых — `gate-integration-etcdnode-cleanup-final.log:15-19`). Логи/inspect контейнеров снимались teardown'ом фикстур до удаления; упавших сценариев нет, поэтому контейнеры для разбора не сохранялись.
- Зачистка после серии (логи `gate-integration-etcdnode-cleanup.log`, `gate-integration-etcdnode-leftovers.log`, `gate-integration-etcdnode-cleanup-final.log`):
  - контейнеры: после финальной строки Testcontainers Ryuk `testcontainers-ryuk-dc095c04-…` ещё завершался (~10 с), к 17:02:01 UTC остались только чужие `some-postgres`, `some-redis`; `docker ps -a` diff с precheck пуст (`CONTAINERS_DIFF_EXIT=0`), grep имён прогона пуст (`GREP_CONTAINERS_EXIT=1`).
  - сети: `bridge`, `host`, `none`; diff с precheck пуст (`NETWORKS_DIFF_EXIT=0`).
  - тома: как на этапе 8, после серии появились **два анонимных тома** sentinel-контейнера (`1d5f39b555446bb37014faeda0034f6a386d0e592c483356d5f632fbc4133054`, `448675ceafe9985c93bc7a85c50169c1a39d88661c769a1ff211c70633ac1f41`; `CreatedAt 2026-12-24T16:59:46Z`, метка `com.docker.volume.anonymous`, `integration-new-volumes-inspect.json`); контейнеров, ссылающихся на них, нет (только чужие `some-postgres`/`some-redis`, `docker ps`). Это существующий код интеграционных тестов EtcdNode вне области этапа 9 (не чинился); как страховочная own-only зачистка оба тома удалены `docker volume rm` — `EXIT=0` каждый (`gate-integration-etcdnode-cleanup-final.log:1-7`). После удаления `docker volume ls` попарно равен precheck (`VOLUMES_DIFF_EXIT=0`), grep `^(etcd-node-|etcd-seed)` пуст (`GREP_VOLUMES_EXIT=1`).
  - чужие `some-postgres`/`some-redis` и их тома не трогались.

### 5.2. AdminPanel.IntegrationTests — 9/0/0, `EXIT=0`
Команда (env-префикс литерально при самой команде):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-integration-adminpanel.log
```
- Лог: `/tmp/datacluster-stage9-checks/gate-integration-adminpanel.log`; UTC 17:02:32–17:02:37; монитор `integration-adminpanel-monitor.log`.
- Результат: `Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 3 s - DataCluster.AdminPanel.IntegrationTests.dll (net11.0)`, `EXIT=0`. Ровно одна строка результата, `Failed!`/иных чисел нет; скипов нет. Серия короткая (3 с), фаз >60 с нет — `[PHASE]`-строка не требовалась (монитор зафиксировал старт/финиш в `integration-adminpanel-monitor.log`).
- Телеметрия фикстур (новые каталоги в `/tmp` за серию, `gate-integration-adminpanel-cleanup.log:8-15`): `/tmp/datacluster-adminpanel-it-dcadm-03bc998bc097`, `-338175747ea6`, `-6cbc7681548e`, `-b54ea656ba57`, `-df5c2fc53cc0`, `-e1c0940c5170`. Упавших сценариев нет.
- Зачистка/ассерт (`gate-integration-adminpanel-cleanup.log`): контейнеры/сети/тома после серии попарно совпадают с precheck (`CONTAINERS_DIFF_EXIT=0`, `NETWORKS_DIFF_EXIT=0`, `VOLUMES_DIFF_EXIT=0`), grep имён прогона пуст (`GREP_CONTAINERS_EXIT=1`, `GREP_VOLUMES_EXIT=1`); чужие `some-postgres`/`some-redis` не трогались.

**Итог §6 п.6:** обе интеграционные серии зелёные (EtcdNode 93/0/0, AdminPanel 9/0/0, `EXIT=0`), выполнены последовательно на свежем Release, зачистка чистая; единственное наблюдение — два анонимных тома sentinel-контейнера EtcdNode-серии (повторение известного поведения этапа 8, вне области этапа 9), удалены own-only после фиксации.

## 6. Шаг 5 — полный приёмочный прогон стартовой панели (§6 п.7)

Исполнитель: скрипт `/tmp/datacluster-stage9-checks/run-accept.sh` (фоновый job), проверки — `/tmp/datacluster-stage9-checks/accept_checks.py`. Артефакты: `/tmp/datacluster-stage9-checks/accept/`, полный вывод — `accept/run.log` (последняя строка `EXIT=1`), журнал — `accept/commands.log`. `NET=dc-net-stage9-accept-1798131792` (`accept/net.txt`), `PROJECT=datacluster-stage9-accept`. Env docker-команд — штатный префикс §6 (`DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`).

### 6.1. 7.1 Предусловие/подъём compose — ПРОЙДЕНО
- Precheck-списки сняты до `compose up`: `accept/precheck-containers.sorted.txt` (только чужие `some-postgres`, `some-redis`), `accept/precheck-volumes.sorted.txt` (исходный набор томов), `accept/precheck-networks.sorted.txt` (`bridge/host/none`). Grep своих имён/префиксов: `precheck-containers-grep.log`, `precheck-volumes-grep.log`, `precheck-networks-grep.log`, `precheck-accept-names-grep.log` — пусто, EXIT=1; `precheck-lsof-5080.log`/`precheck-lsof-7080.log` — пусто, EXIT=1. Precheck-foreign снят (`precheck-foreign.txt`).
- `docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage9-accept up -d` → `accept/compose-up.log`: `EXIT=0`; `startup-panel` running (`panel-status-after-up.txt`).
- Доступность: `timeout 30 bash -c 'until curl -fsS http://127.0.0.1:5080/api/startup -o .../get-startup-initial.json; do sleep 1; done'` → `accept/wait-panel-1.log` EXIT=0; `get-startup-initial.json` получен.
- UI: `curl -fsS http://127.0.0.1:5080/ -o accept/panel-index.html` EXIT=0; `grep -n 'id="etcd-password"'` и `grep -n 'type="password"'` — непусто, EXIT=0 (`grep-index-etcd-password.log`, `grep-index-type-password.log`): поле без эха есть.
- `POST /api/check -d '{}'` → `accept/check.json`; python-проверка (`verify-check.log` EXIT=0): `docker.ok=true`, `datacluster/etcdnode:dev` present=true, `datacluster/adminpanel:dev` present=true.

### 6.2. 7.2 Параметры, watcher и запуск — PUT/GET/старт ПРОЙДЕНЫ, run=Failed на `panel-ready`
- `PUT /api/startup` с `network=$NET`, `nodeCount=3`, `tlsMode=Generate`, `password=panel-secret`, `etcdPassword=etcd-secret`, docker unix `unix:///var/run/docker.sock`: HTTP `200` (`put-startup.status`). `GET /api/startup`: `get-startup.json`; `grep '"etcdPassword":"etcd-secret"'` и `grep '"nodeCount":3'` — EXIT=0 (`get-startup-*-grep.log`); python `verify-put-get.log` EXIT=0 (network/nodeCount/tlsMode/пароли/docker unix совпали).
- Фоновые сборщики до старта: `docker events` (pid 8810) → `accept/live/docker-events.jsonl` (41 событие), watcher seed (pid 8812) → `accept/live/seed-inspect-latest.json`, `seed-logs-latest.txt`, `seed-watcher.log` (пуст). Оба остановлены при завершении приёмки (`accept/collectors-stop.log`: `stop_collectors 2026-12-24T17:05:25Z: rm collect.flag; kill 8812 8810`, оба stopped).
- `POST /api/start` → HTTP `202` (`start.status`), `start.json`: `run=Running`, 13 шагов, секретов нет (`verify-start.log` EXIT=0). UTC старт 17:03:14; `startedAt=1798131794`, `finishedAt=1798131923` (129 с).
- Опрос `GET /api/state` порциями ≤30 с (`poll-1.log`…`poll-5.log`, `poll-summary.log`: 4 чанка `rc=124`, 5-й `POLL_DONE n=5 run=Failed poll_rc=0`; `state-1.json`…`state-5.json`, финал — `accept/state-failed.json`).
- Итоговое состояние (`state-failed.json`, разбор ниже): `run=Failed`, `lastError="adminpanel не стала healthy за 100 с"`:
  - `Ok`: `docker-check` («образы datacluster/etcdnode:dev, datacluster/adminpanel:dev на месте»), `already-running` («не запущен»), `cleanup-repeat`, `network` (`$NET`), `tls-settings` (`TLS: Generate, N=3`), `seed-create` (`etcd-seed`), **`etcd-password` Ok detail «пароль etcd принят seed»**, `etcd-init` Ok «первый managed-узел работает», `managed-nodes` Ok «3 из 3 работают»;
  - `panel-ready` **Failed** detail «adminpanel не стала healthy за 100 с»;
  - `seed-exit`, `seed-remove`, `verify` — `Pending` (не достигнуты).
  - В `state-failed.json` нет `etcd-secret`/`panel-secret` (`failure-analysis/state-secrets-grep.log` EXIT=1); в логах панели нет секретов/PEM (`failure-analysis/panel-logs-secrets-grep.log` EXIT=1).
- **Ключевой живой успех этапа 9:** шаг `etcd-password` пройден на живом seed: mTLS-клиент панели по временному CA/CN `seed` принят, сервер проверен по CA контура, `host.docker.internal:<динамический порт>` достижим из контейнера панели, пароль принят; `etcd-init`/`managed-nodes` 3/3 Ok — доверие API seed переключено на CA контура и внутренний клиент CN `etcdnode` сработал.
- **Телеметрия `[PHASE]` приёмки (честная оговорка):** `accept/commands.log` содержит 10 строк `[PHASE] step=<id> elapsed=60s` (`docker-check`, `already-running`, `cleanup-repeat`, `network`, `tls-settings`, `seed-create`, `etcd-password`, `etcd-init`, `managed-nodes`, `panel-ready`), снятые с logs/inspect в `accept/live/phase-<id>-logs.log`/`phase-<id>-inspect.json`. Это артефакт моей грубой эвристики опроса: `accept_checks.py phase` ставит «первое наблюдение» шага только на границе 30-секундного чанка, поэтому шаги, уже бывшие `Ok` к 17:03:44 UTC (через 30 с после старта), получили `elapsed=60s` на третьем чанке; фактически они заняли <30 с. Реально >60 с шёл только `panel-ready` (Running с ≤17:03:44 до Failed в 17:05:23 UTC, дедлайн 100 с). Снимки `phase-panel-ready-*.log/.json` сняты в 17:04:44 UTC до автоочистки и использованы для разбора; перечисленные `[PHASE]`-строки для коротких шагов — ложное превышение порога телеметрии приёмки, не поведение продукта.

### 6.3. 7.3 Live-проверка публикации seed — ПРОЙДЕНА (по сохранённому running-снимку)
- `accept/live/seed-running-inspect.json` и `seed-running-port.txt` созданы watcher'ом до удаления seed, непустые (`test -s` EXIT=0 оба, `accept/live/verify-files.log`).
- `python3 accept_checks.py live ...` → `accept/failure-analysis/checks-after-failure.log:2`: `OK live seed: Running=true; only 8080/tcp; single loopback binding 127.0.0.1:53664; Hostname/Name exact; port file matches`; `seed-running-port.txt` = `8080/tcp -> 127.0.0.1:53664` (фактический динамический порт, не литерал). Публикация только loopback, иных портов у seed нет.
- Логи seed (`accept/live/seed-logs-latest.txt`): `grep -nE 'etcd-secret|panel-secret|PRIVATE KEY'` — пусто, EXIT=1; `grep -n 'etcd auth: пароль предложен (значение не логируется)'` — ровно 1 строка (строка 75); `grep -nE 'BOOTSTRAP_WRITE: записано ключей: [0-9]+; доверие API переключено на CA контура'` — ровно 1 строка (строка 470, `записано ключей: 32`). Логи: `failure-analysis/seed-logs-secrets-grep.log`, `seed-password-line.log`, `seed-bootstrap-line.log`.
- Контейнеры контура на момент `Failed` уже удалены автоматической зачисткой оркестратора (см. 6.4), поэтому `etcd-node-1..3`/`adminpanel` после `Completed` и `docker exec etcdctl` проверить не удалось — см. «не проверено» в §7.

### 6.4. Причина провала `panel-ready` (дефект ВНЕ области этапа 9; код/канон не менялись)
**Симптомы:**
- Docker events (`failure-analysis/overview.log:11-46`): `adminpanel` создан/стартован 17:03:23 UTC; healthcheck `exec_create/start/die` каждые 30 с (17:03:53, 17:04:23, 17:04:53), в 17:04:53 `health_status: unhealthy`; в 17:05:21–23 UTC оркестратор панели выполнил `kill/die/destroy` `etcd-node-3/2/1`, `etcd-seed`, `adminpanel` (штатная `ContourCleanup` при `Failed`).
- Inspect `adminpanel` из снимка `phase-panel-ready-inspect.json` (`failure-analysis/adminpanel-inspect.json`): `State=running`, health `starting`/`unhealthy`; `Health.Log`: `curl: (35) TLS connect error: error:0A000126:SSL routines::unexpected eof while reading` (ExitCode=1, FailingStreak 3); `NetworkSettings.Ports` — `8080/tcp -> 0.0.0.0:7080/:: :7080` (объявленная публикация EtcdNode); `RestartPolicy=unless-stopped`.
- Env `adminpanel` (inspect): `ADMINPANEL_API__ENDPOINTS__0..3` (`https://etcd-node-1..3:8080`, `https://etcd-seed:8080`), `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`, `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY` — **есть**; `ADMINPANEL_ETCD__ENDPOINTS__*` — **отсутствует**.
- Лог `adminpanel` (`failure-analysis/phase-panel-ready-adminpanel.log`): при старте `warn: DataCluster.AdminPanel.Etcd.SnapshotRefresher[0] AdminPanel:Etcd:Endpoints is not set or invalid — etcd data unavailable`; `Now listening on: https://[::]:8080`; `Application started.`; далее успешные HTTP-200 вызовы `GET https://etcd-node-1..3:8080/api/discovery/nodes` и `/healthz`, `https://etcd-seed:8080/healthz` — процесс панели жив и отвечает агентам, но собственный HTTPS-порт рукопожатие не завершает. После удаления seed в логе `Name or service not known (etcd-seed:8080)` — уже следствие.

**Механизм (чтение кода, без изменений):**
- `src/DataCluster.AdminPanel.Api/Program.cs:93-96`: Kestrel `ListenAnyIP(8080, UseHttps(... ServerCertificateSelector = (_,_) => panelTlsStore.ActiveCertificate))`; HTTP-режима нет.
- `src/DataCluster.AdminPanel.Api/Https/PanelTlsStore.cs:12-15` (комментарий): «Пока валидного серта нет, HTTPS-рукопожатие невозможно (healthcheck панели не проходит)».
- `src/DataCluster.AdminPanel.Api/Https/PanelTlsLoader.cs:36-52`: берёт `current?.PanelCertPem/PanelKeyPem` из `PanelSettingsStore.Current`; пусто → `store.Publish(null, "missing")`.
- `src/DataCluster.AdminPanel.Etcd/Settings/PanelSettingsRefresher.cs:44-49`: если `options.Value.Endpoints` (`AdminPanel:Etcd:Endpoints`, env `ADMINPANEL_ETCD__ENDPOINTS__0..`) пуст — `Result.Failed(new EtcdUnreachableException("AdminPanel:Etcd:Endpoints is not set or invalid"))`, настройки (включая `/settings/adminpanel/tls/{cert,key}`) не читаются → `PanelTlsStore.ActiveCertificate == null` → TLS handshake обрывается (`unexpected eof`) → docker healthcheck `curl -fk https://127.0.0.1:8080/api/healthz` (Dockerfile.e2e) падает → `panel-ready` ждёт `adminpanel Running && health healthy` 100 с (`StartupOrchestrator.cs:430-453`) и падает.
- `src/DataCluster.EtcdNode.App/Options.cs:598-609`: декларация `adminpanel` пишет только `ADMINPANEL_API__ENDPOINTS__*`; `ADMINPANEL_ETCD__ENDPOINTS__*` не пишет; `src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` инжектирует только `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT/KEY` и mTLS-клиентские env (они в inspect есть).
- `src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs:19` (существующая спека ремонта панели старта, не менялась этапом 9) как раз задаёт `ADMINPANEL_ETCD__ENDPOINTS__{k-1} = http://etcd-node-{k}:2379`, но реально контейнер создаётся лидером EtcdNode по своей декларации без этих env; ветка ремонта не срабатывает, т.к. контейнер `Running` (не отсутствует/не остановлен).
- Расхождение канона и кода (существующее, вне диффа этапа 9): `arch/adminpanel/01-architecture.md` §4/§5/§8 (строки 52-76, 116) говорит, что хэш/серт/ключ панели читаются из env контейнера `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT/KEY`; фактический код AdminPanel читает их из etcd через `AdminPanel:Etcd:Endpoints`, которого контейнеру от EtcdNode не дают. `arch/etcdnode/00-etcd-contract.md` §6.1 (строки 242-243) в декларации `adminpanel` перечисляет только `ADMINPANEL_API__ENDPOINTS__*`.

**Вывод:** провал приёмки на `panel-ready` вызван не этапом 9 (bootstrap/mTLS/loopback/internal-клиент/13-шаг отработали: `etcd-password` Ok, `etcd-init` Ok, `managed-nodes` 3/3 Ok, seed записал 32 ключа и переключил доверие): adminpanel, созданный EtcdNode, не получает `ADMINPANEL_ETCD__ENDPOINTS__*`, поэтому не читает из etcd свой TLS-серт (а код AdminPanel не использует инжектированные `ADMINPANEL_TLS__CERT/KEY`), healthcheck не проходит. Это существующий дефект интеграции EtcdNode↔AdminPanel (и/или расхождение канона AdminPanel с кодом) в областях, запрещённых к изменению задаче 4 (`src/DataCluster.EtcdNode.*`, `src/DataCluster.AdminPanel.*`, `arch/adminpanel`, `arch/etcdnode`); исправление — отдельной задачей/решением лида, не в этом прогоне. Ничего не исправлялось и не ослаблялось.

**Не достигнуто из-за провала (не проверено, не выдаётся за зелёное):** 7.3 после `Completed` (`etcd-seed` отсутствует, узлы в сети, `adminpanel healthy`, отсутствие host-портов managed, `docker port etcd-seed`, `etcdctl` без/с креды), 7.4 повторный старт `already-running`, 7.5 export ZIP (7 записей, settings, SAN), 7.6 телеметрия/self-stop и «контур жив после stop», 7.7 own-only зачистка и три diff/grep/lsof-ассерта. Эти шаги не выполнялись, т.к. сценарий остановлен на `Failed` и повтор не запускался.

### 6.5. Состояние после провала (сохранено для разбора, не удалялось)
- Оркестратор панели при `Failed` сам выполнил `ContourCleanup`: в `docker ps -a` после провала только `startup-panel` (Up) и чужие `some-postgres`, `some-redis`; контейнеры контура (`etcd-node-1..3`, `adminpanel`, `etcd-seed`) удалены панелью (штатное поведение `Failed`), поэтому сохранить их для разбора невозможно — сохранены снятые до удаления снимки logs/inspect (`accept/live/phase-panel-ready-*.log/.json`, `accept/failure-analysis/phase-panel-ready-*.log`, `adminpanel-inspect.json`, `overview.log`, `docker-events.jsonl`).
- Сохранены и НЕ удалялись (до указания лида): контейнер `startup-panel` (running, публикация 127.0.0.1:5080 активна — `lsof` показывает docker proxy на 5080) и compose-сеть `datacluster-stage9-accept_default`; тома прогона не остались: `docker volume ls` совпадает с precheck (`failure-analysis/volumes-diff.log`: `VOL_DIFF_EXIT=0`); сеть контура `$NET` удалена автоочисткой панели (в `docker network ls`: `bridge`, `datacluster-stage9-accept_default`, `host`, `none`). Чужие `some-postgres`/`some-redis` не тронуты.
- Артефакты разбора: `accept/failure-capture.log`, `accept/failure-logs.txt`, `accept/failure-inspect.json`, `accept/failure-analysis/` (per-container логи из phase-снимка, inspect adminpanel, overview событий, grep'ы секретов/seed/панели, checks-after-failure.log). В репозиторий артефакты не коммитились; единственный файл в репозитории — этот отчёт.

### 6.6. Дефект/замечания по самому харнессу приёмки (не продукт)
- В `run-accept.sh` ветка `Failed` читала `state-completed.json` (отсутствовал) и вывела `run=unknown` в `run.log`/`commands.log`; фактическое состояние — `state-failed.json` `run=Failed`, что видно в `poll-summary.log` (`POLL_DONE n=5 run=Failed`). На сохранение артефактов/контейнеров это не повлияло.
- `[PHASE]`-эвристика дала ложные строки `elapsed=60s` для коротких шагов (см. 6.2) — учтено при разборе, на продукт не влияет; для будущего повтора приёмки эвристику нужно считать по фактическим переходам состояния (или по событиям Docker), не по границе чанка.

## 7. Шаг 6 — риски, телеметрия, непроверенное, отклонения (§7)

### 7.1. Риски §7 по фактам живого прогона
1. **Эфемерный `HostPort=""` через Docker API (§7 п.1) — ПОДТВЕРЖДЁН ЖИВЬЁМ.** Seed создан с публикацией только loopback; inspect во время работы: `NetworkSettings.Ports = {"8080/tcp":[{"HostIp":"127.0.0.1","HostPort":"53664"}]}`, `docker port etcd-seed` = `8080/tcp -> 127.0.0.1:53664`; иных портов нет; `State.Running=true`; `Config.Hostname=etcd-seed`, `Name=/etcd-seed` (`accept/live/seed-running-inspect.json`, `seed-running-port.txt`, `verify-live.log`). Docker Desktop 4.103.0 (Engine 29.10.2, linux/arm64) принял `HostPort=""` и выдал динамический свободный порт.
2. **Достижимость `host.docker.internal` → host loopback (§7 п.2) — ПОДТВЕРЖДЕНА на этом Docker-хосте.** Шаг `etcd-password` Ok «пароль etcd принят seed»: панель из контейнера достучалась до `https://host.docker.internal:53664/api/etcd/password`, seed принял пароль (`seed-logs-latest.txt:75`). На Linux/удалённом Docker остаётся непроверенным (вне гейта этапа 9).
3. **Серверный серт seed по CA контура, временный CA только для клиентского серта (§7 п.3) — ПОДТВЕРЖДЕНО ЖИВЬЁМ.** `etcd-password` прошёл mTLS: клиентский серт CN `seed` от временного CA принят seed, сервер проверен по CA контура и имени `host.docker.internal` (иначе шаг не был бы Ok); юнит-тесты `EtcdBootstrapClientTests`/`TlsGeneratorTests` зелёные.
4. **Внутренний клиентский серт CN `etcdnode` и раздача пароля managed-узлам (§7 п.4) — ПОДТВЕРЖДЕНО ЧАСТИЧНО/ДОСТАТОЧНО ДЛЯ ЭТАПА:** после `etcd-password` seed переключил доверие API на CA контура (`BOOTSTRAP_WRITE: записано ключей: 32; доверие API переключено на CA контура`, `seed-logs-latest.txt:470`), `etcd-init` Ok («первый managed-узел работает»), `managed-nodes` Ok «3 из 3 работают» — внутренний клиент CN `etcdnode` позволил seed-лидеру довести состав. Дальнейшие шаги (`seed-exit`/`verify`/auth etcd) не достигнуты из-за провала `panel-ready`.
5. **Секреты в памяти/логах (§7 п.5) — проверено на доступных артефактах:** `state-failed.json`/`state-*.json` без `etcd-secret`/`panel-secret` (grep EXIT=1); логи `startup-panel` без секретов и PEM (`panel-logs-secrets-grep.log` EXIT=1); логи seed без секретов/PEM (EXIT=1); в `start-*.json`/`start-repeat` секретов нет (start проверен). `GET /api/startup` и ZIP settings по канону содержат пароли открытым текстом — это не дефект; ZIP в этом прогоне не проверялся (не достигнут). Очистка bootstrap в `finally`/на успехе/ошибке подтверждена юнит-тестами `BootstrapTlsTests`/`StartupOrchestratorTests` (154/0/0); живая память панели после `Failed` не интроспектировалась (bootstrap очищается в `finally`, что видно по коду `StartupOrchestrator.cs:114-118`).
6. **Ложная зелень фейков (§7 п.6):** не применимо к живому прогону; юнит-тесты 154/0/0, живой seed/контур проверялся приёмкой — bootstrap/managed-шаги реально зелёные.
7. **Длительность/бюджеты (§7 п.7):** новых бюджетов нет; приёмка шла 129 с до `Failed`, дедлайн `panel-ready` 100 с (`nodeBootSec`) отработал штатно; опрос состояния порциями ≤30 с (5 чанков), ожиданий агента >30 с не было; мониторинг в течение прогона вёлcя по `state-latest.json`/логам. Повторный прогон не запускался.
8. **Интеграционные серии (§7 п.8):** EtcdNode 93/0/0 `EXIT=0`, AdminPanel 9/0/0 `EXIT=0`; наблюдение — два анонимных тома sentinel EtcdNode-серии (повторение известного поведения этапа 8, вне области этапа 9), удалены own-only после фиксации.
9. **NuGet/registry/Docker-инфраструктура (§7 п.9):** `E2ePrepare` попытка 1 упала по правам `~/.nuget/packages` (`EXIT=134`), выполнен штатный `/tmp`-обход `NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages` (клон APFS, `~/.nuget` не менялся, версии/файлы репозитория не менялись), попытка 2 — успех `EXIT=0`, три образа. Registry `192.168.0.1:5000` не требовался (probe-образ уже локально). Временные файлы — только в `/tmp/datacluster-stage9-checks/`.
10. **Разрушение живого контура/зачистка (§7 п.10):** precheck выполнен до `compose up` (своих контейнеров/томов/сетей/слушателей 5080/7080 не было); чужие `some-postgres`/`some-redis` не трогались; при `Failed` контур зачищен самим оркестратором панели (штатно), `startup-panel` и compose-сеть сохранены для разбора (не удалялись); томов прогона не осталось (`VOL_DIFF_EXIT=0`); полный own-only цикл 7.7 и три diff/grep/lsof-ассерта НЕ выполнялись (не достигнуты).

### 7.2. Телеметрия и `[PHASE]` — сводка
- `/tmp/datacluster-stage9-checks/commands.log`: `[PHASE] series=integration-etcdnode elapsed=61s ...` (валидно, снято до удаления контейнеров серии). `[PHASE]` для EtcdNode-интеграции — по факту >60 с (272 с).
- `/tmp/datacluster-stage9-checks/accept/commands.log`: 10 строк `[PHASE] step=<id> elapsed=60s` — из них реально >60 с только `panel-ready` (подробности и причина ложных строк — §6.2/6.6); снимки `phase-panel-ready-logs.log`/`phase-panel-ready-inspect.json` сняты в 17:04:44 UTC и сохранены; для `start-run` строки нет (скрипт не дошёл до успешной ветки).
- Артефакты интеграционных фикстур: `/tmp/datacluster-etcdl-it-fc1d1464`, `/tmp/datacluster-etcdn-it-dc13881d`, `/tmp/datacluster-etcdn-services-9b0cfef8`, `/tmp/datacluster-etcds-it-385c58d2`, `/tmp/datacluster-adminpanel-it-dcadm-*` (6 каталогов за серию); артефакты приёмки — `/tmp/datacluster-stage9-checks/accept/`.
- E2ePrepare `[PHASE]`/тайминги — `gate-e2eprepare.log` (`done in 47 s`, три образа).
- Упавший приёмочный сценарий: контейнеры контура удалены автоочисткой панели, сохранены логи/inspect до удаления и `state-failed.json`; `startup-panel`/compose-сеть сохранены; повторный запуск не выполнялся.

### 7.3. Отклонения от плана/ожиданий (без ослабления проверок)
- §6 п.2: две grep-команды плана без `-r` по каталогу (`arch/startup-panel`, `src/DataCluster.StartupPanel.Core/Bootstrap`) заменены на `grep -rn` (иначе `Is a directory`, EXIT=2); результат пуст, как и ожидалось.
- §6 п.2: `grep -n 'RestartPolicy: "no"' SeedSpecBuilder.cs` даёт 1 совпадение (строка 156), а не 2: обе перегрузки `BuildSpec` используют один литерал (вторая делегирует в первую, строки 161-163); дефекта нет.
- §6 п.2: `git diff … | grep -E '^\+.*(skip|Skip|Ignore)'` даёт 2 совпадения — только `StringComparison.OrdinalIgnoreCase` в новых `SeedEnvTests.cs:118-119`, не скипы.
- §6 п.5: первая попытка `E2ePrepare` — инфраструктурный отказ прав `~/.nuget/packages` (`EXIT=134`), повтор с разрешённым планом `/tmp`-обходом `NUGET_PACKAGES` — успех `EXIT=0`.
- §6 п.7: гейт **НЕ зелёный**: `run=Failed` на `panel-ready` из-за дефекта вне области этапа 9 (§6.4); шаги 7.3(после Completed)/7.4/7.5/7.6/7.7 не проверены; повтор не запускался.
- Харнесс приёмки: `run=unknown` в логе при фактическом `state-failed.json run=Failed`; ложные `[PHASE] elapsed=60s` для коротких шагов (§6.6).

### 7.4. Непроверенное (не выдаётся за проверенное)
- Приёмочные проверки, не достигнутые из-за `Failed`: `adminpanel` health `healthy`; `etcd-node-1..3` running в `$NET` и отсутствие host-публикаций managed после `Completed`; `docker port etcd-seed` после удаления; `etcdctl` без кредов/с `root:etcd-secret` и JSON `/etcd/config nodes:3`; повторный `POST /api/start` (`already-running`); export ZIP (7 записей, settings.json, отсутствие bootstrap/InternalClient, SAN server.crt, ca.key); self-stop `/api/stop` и «контур жив после stop»; own-only зачистка и три `diff`/grep/lsof-ассерта чистоты.
- Браузерный UI-драйвер (UI проверен HTTP/HTML и юнит-тестами, как этап 8; новых UI-элементов нет, кроме поля `etcd-password` — проверено grep'ом разметки).
- Docker-подключения `tcp://`/`ssh://`, удалённый Docker-хост, поведение `host.docker.internal` на Linux — вне приёмочного гейта этапа 9 (§7 п.2, 11).
- Полные интеграционные покрытия спеки §6.2 (включая негативные сценарии seed/секретов) — этап 13.
- Живая память панели (очистка bootstrap после `Failed`) — по коду `finally` и юнит-тестам; прямая интроспекция памяти не выполнялась.

## 8. Итог

| Гейт §6 | Результат |
|---|---|
| п.1 Границы диффа | **PASS**: 28 путей совпали с эталоном (M/A), чужие области/stage-1..8 пусты, `git diff --check` EXIT=0, `git status` — только review.md (ревьюер), этот отчёт, чужой `src/.idea/` |
| п.2 Канон/код/секреты/гигиена | **PASS**: все grep-признаки на месте, секретов в env/логах кода нет, TODO/FIXME/скипов в диффе нет (уточнения grep-ожиданий — §7.3) |
| п.3 Release-сборка | **PASS**: 0 ошибок / 0 предупреждений, `EXIT=0`, `gate-build-release.log` |
| п.4 Семь юнит-серий (`--no-build`) | **PASS**: 126/511/70/85/28/122/154, `Failed: 0`, `Skipped: 0`, `EXIT=0` у всех семи |
| п.5 `DataCluster.E2ePrepare` | **PASS после `/tmp`-обхода прав NuGet**: три образа (`etcdnode`, `startup-panel`, `adminpanel`), `[PHASE]`/47 с, `EXIT=0`; попытка 1 `EXIT=134` по правам `~/.nuget/packages` |
| п.6 Интеграционные серии | **PASS**: EtcdNode 93/0/0 `EXIT=0` (4 м 34 с), AdminPanel 9/0/0 `EXIT=0` (3 с); зачистка чистая; 2 анонимных тома sentinel удалены own-only |
| п.7 Полный приёмочный прогон панели | **FAIL (красный гейт)**: 7.1/7.2(PUT/GET/202/start/живой `etcd-password` Ok/`etcd-init` Ok/`managed-nodes` 3/3 Ok) и live-проверка seed пройдены; `panel-ready` Failed «adminpanel не стала healthy за 100 с», `run=Failed`, шаги 7.3(после Completed)/7.4/7.5/7.6/7.7 не достигнуты. Причина — существующий дефект вне области этапа 9: adminpanel от EtcdNode не получает `ADMINPANEL_ETCD__ENDPOINTS__*` → не читает TLS-серт из etcd, а код AdminPanel не использует инжектированные `ADMINPANEL_TLS__CERT/KEY` (расхождение с каноном `arch/adminpanel`); см. §6.4. Код/канон не менялись, проверки не ослаблялись, повтор не запускался |

- Статус задачи 4: **гейт §6 п.7 не зелёный; приёмка не завершена по внешнему дефекту, требуется решение лида** (отдельная задача/исправление EtcdNode↔AdminPanel или иное указание; повтор приёмки — только после письменного анализа и согласия).
- Отчёт — единственный созданный файл в репозитории (`docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-4-report.md`); коммиты не делались. `review.md` не трогался (на момент §6 п.1 был ` M` — параллельный ревьюер; к финальной проверке 17:09 UTC в `git status` уже не числился — его изменения вне этого отчёта). Артефакты — в `/tmp/datacluster-stage9-checks/` (в репозиторий не коммитить; тестовые пароли только в `/tmp`-артефактах).

> **Обновление после мержа этапа 11 (HEAD `6743b82`):** гейт §6 п.7 повторно пройден полностью (13/13 `Ok`, `panel-ready` healthy, все проверки 7.3–7.7 зелёные); обновлённые результаты и таблица — в разделе «Повторный прогон после мержа этапа 11» (R7).

---

# Повторный прогон после мержа этапа 11

- Дата: 2026-12-24/25 (Europe/Moscow)
- Основание: решение лида; этап 11 (AdminPanel: AUTH__PASSWORD_HASH и TLS__CERT/KEY из env, etcd-клиент удалён) принят ревью и смержен в `feat-etcd-gateway`; HEAD `6743b82` «Merge branch 'feat-adminpanel' into feat-etcd-gateway».
- История выше не переписывается; этот раздел — только дополнение.
- Артефакты повторного прогона: `/tmp/datacluster-stage9-checks/rerun-merged/` (гейты) и `/tmp/datacluster-stage9-checks/accept-merged/` (приёмка).
- Код/канон/тесты/бюджеты не меняются; единственный файл в репозитории — этот отчёт. Коммиты не делались.

## Чек-лист повторного прогона

- [x] R1. Границы объединённого диффа 9efb693 → 6743b82 (этап 9 + этап 11), чужие области, docs stage-9/stage-11, гигиена
- [x] R2. Свежая Release-сборка 0/0
- [x] R3. Семь юнит-серий `--no-build`: 126/511/70/85/28/160/154
- [x] R4. `DataCluster.E2ePrepare` (три образа, `[PHASE]`, `EXIT=0`)
- [x] R5. Интеграционные серии `--no-build`: EtcdNode 93/0/0, AdminPanel 10/0/0 + зачистка/телеметрия
- [x] R6. Полный приёмочный прогон §6 п.7 на merged HEAD (артефакты `accept-merged/`) — **PASS**: run=Completed, 13 шагов Ok, `panel-ready` Ok «adminpanel Running, health healthy», все проверки 7.3–7.7 пройдены, зачистка чистая
- [x] R7. Обновление итоговой таблицы §8 и непроверенного

## R1. Границы объединённого диффа и гигиена

Логи: `/tmp/datacluster-stage9-checks/rerun-merged/r1-*.log`, сводка `r1-review.txt`, сверка состава `r1-composition.log`. База `9efb693a187722041b95394c30da7b12856da264` → HEAD `6743b825e6d35ec3b93ade9e77fe92c3c97da137`.

- `git diff --name-status 9efb693 6743b82 -- arch/ src/ deploy/ docker/ frontend/` (`r1-paths-all.log`) — **ровно 104 пути** (86 M, 18 A, удалённых нет): 28 путей этапа 9 (все 28 присутствуют без изменений состава — python `old_stage9_all_present_in_combined: True`, `missing_from_combined: []`) + 76 путей этапа 11: `arch/adminpanel` 4, `frontend` 2, production `AdminPanel.*` 35, `AdminPanel.UnitTests` 23, `AdminPanel.IntegrationTests` 12. Категории объединения: AdminPanel.prod 35, AdminPanel.UnitTests 23, AdminPanel.IntegrationTests 12, arch/adminpanel 4, frontend 2, StartupPanel.prod 11, StartupPanel.UnitTests 11, Shared.Docker.prod 2, Shared.Docker.UnitTests 1, arch/startup-panel 2, deploy 1; `extra_other: []`, лишнего нет.
- `git diff --name-status 9efb693 6743b82 -- docs/.../stage-9 docs/.../stage-11` (`r1-docs-stage9-11.log`) — только допустимые артефакты: stage-9 `M plan.md`, `A review.md`, `A task-0..4-report.md` (наш отчёт уже в HEAD как `A`; текущие правки отчёта — сверху рабочего дерева); stage-11 `A plan.md`, `A review.md`, `A task-0..6-report.md`. `stage-1..8` и `stage-10` — пусто (`r1-docs-foreign.log`, EXIT=0); прочие `docs/` — пусто (`r1-docs-other.log`, EXIT=0).
- Чужие области объединённого состояния (`src/DataCluster.EtcdNode.*`, `Shared.Core/Etcd/Metrics/Tls`, `docker`, `deploy/etcd`, `deploy/tls`, `arch/etcdnode`, `arch/startup-panel/01,02,05`, `Zip`, `PasswordHasher`, `StartupDefaults`, `StartupParameters*`, `IStartupDocker`, `ContourDocker`, `ContourCleanup`, `AdminPanelSpecBuilder`, `EtcdNode.IntegrationTests`, `EtcdNode.UnitTests`) — `r1-foreign.log` пусто, EXIT=0. (AdminPanel.* и arch/adminpanel законно изменены этапом 11.)
- `git diff --check 9efb693 6743b82` — пусто, EXIT=0 (`r1-diff-check.log`); `git status --short` — только ` M docs/.../stage-9/task-4-report.md` (этот отчёт) и чужой untracked `src/.idea/` (`r1-git-status.log`).
- `git diff 9efb693 6743b82 -- src | grep -E '^\+.*(TODO|FIXME)'` — пусто, EXIT=1 (`r1-diff-todo.log`); `grep -E '^\+.*(skip|Skip|Ignore)'` — только 2 совпадения `StringComparison.OrdinalIgnoreCase` в существующих `SeedEnvTests.cs` (не скипы; `r1-diff-skip.log`).

**R1 итог: PASS** — 104 пути = 28 (этап 9) + 76 (этап 11), лишнего/чужого нет.

## R2. Release-сборка объединённого HEAD

Команда (литерально):
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage9-checks/rerun-merged/r2-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/rerun-merged/r2-build-release.log
```
- Лог: `/tmp/datacluster-stage9-checks/rerun-merged/r2-build-release.log`; UTC 18:36:34–18:36:46 (11.33 с), `EXIT=0`.
- `Сборка успешно завершена.` / `Предупреждений: 0` / `Ошибок: 0`; строк с warning/error нет. NuGet-обход не потребовался (restore штатный). **R2 PASS.**

## R3. Юнит-серии объединённого HEAD

Скрипт `/tmp/datacluster-stage9-checks/rerun-merged/run-units.sh`; семь отдельных команд подряд, `-c Release --no-build`, env-префикс литерально; прогресс `rerun-merged/r3-units-progress.log`, сводка `rerun-merged/r3-all.txt`. После сборки R2 ничего не пересобиралось.

| Серия | Лог | Результат | EXIT |
|---|---|---|---|
| Shared.Etcd.UnitTests | `rerun-merged/r3-unit-DataCluster.Shared.Etcd.UnitTests.log` | `Passed! - Failed: 0, Passed: 126, Skipped: 0, Total: 126` (933 ms) | 0 |
| EtcdNode.UnitTests | `rerun-merged/r3-unit-DataCluster.EtcdNode.UnitTests.log` | `Passed! - Failed: 0, Passed: 511, Skipped: 0, Total: 511` (20 s) | 0 |
| Shared.Core.UnitTests | `rerun-merged/r3-unit-DataCluster.Shared.Core.UnitTests.log` | `Passed! - Failed: 0, Passed: 70, Skipped: 0, Total: 70` (8 s) | 0 |
| Shared.Docker.UnitTests | `rerun-merged/r3-unit-DataCluster.Shared.Docker.UnitTests.log` | `Passed! - Failed: 0, Passed: 85, Skipped: 0, Total: 85` (2 s) | 0 |
| Shared.Metrics.UnitTests | `rerun-merged/r3-unit-DataCluster.Shared.Metrics.UnitTests.log` | `Passed! - Failed: 0, Passed: 28, Skipped: 0, Total: 28` (190 ms) | 0 |
| AdminPanel.UnitTests | `rerun-merged/r3-unit-DataCluster.AdminPanel.UnitTests.log` | `Passed! - Failed: 0, Passed: 160, Skipped: 0, Total: 160` (3 s) | 0 |
| StartupPanel.UnitTests | `rerun-merged/r3-unit-DataCluster.StartupPanel.UnitTests.log` | `Passed! - Failed: 0, Passed: 154, Skipped: 0, Total: 154` (34 s) | 0 |

Счётчики 126/511/70/85/28/**160**/**154** совпали с ожидаемыми объединённого состояния; `Failed: 0`, `Skipped: 0`, `EXIT=0`, в каждом логе ровно одна строка результата (`result_lines=1`); строк `Failed!`/иных чисел нет. Тайминги 18:37:05–18:38:26 UTC, ни одна серия не длилась >60 с (максимум 34 с). Скипов нет. **R3 PASS.**

## R4. `DataCluster.E2ePrepare` на merged HEAD

Команда (штатные env §6 + разрешённый `/tmp`-обход `NUGET_PACKAGES`, как в первом прогоне; причина та же — запись в `~/.nuget/packages` запрещена, клон уже существовал):
```
NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage9-checks/rerun-merged/r4-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/rerun-merged/r4-e2eprepare.log
```
- Лог: `/tmp/datacluster-stage9-checks/rerun-merged/r4-e2eprepare.log` (16 строк), UTC 18:38:38–18:39:23, `[PHASE] e2e-prepare: done in 44 s — tests can be run`, `EXIT=0`.
- `[PHASE]`/тайминги: etcdnode publish 7 с → build → `ready in 7 s`; startup-panel publish 5 с → build → `ready in 5 s`; adminpanel `npm ci` 2 с → `npm run build` 1 с → `dotnet publish` 6 с → docker build → `ready in 11 s`; service probe уже локально.
- `docker image inspect` (`r4-summary.log`): три образа пересобраны на merged HEAD — `datacluster/etcdnode:dev` sha256:6533eb73f6574af8033eb8ccfb61a8d6c7a0048904310a33623296919db18c5c (18:38:50Z), `datacluster/startup-panel:dev` sha256:6009e71820218912d813525f04278155aeca9fe249d2aa49eb42b4e010dc44db (18:38:59Z), `datacluster/adminpanel:dev` sha256:f5e3d2b9d1f994a592f14ac62a307a76a1d68eab2df0a23e532d78db0227222a (18:39:20Z).
- Prepare ничего не запускал: `docker ps -a` пуст до и после, сети `bridge/host/none`, новых томов нет (в diff томов только исчезнувший `bae95d…` от удалённого лидом чужого `some-postgres` — не нашим прогоном).
- **Побочный эффект E2ePrepare (как на этапе 11, зафиксировано):** `npm run build` админ-панели пишет SPA в `src/DataCluster.AdminPanel.Api/wwwroot`, из-за чего отслеживаемый `src/DataCluster.AdminPanel.Api/wwwroot/index.html` изменился (`r4-wwwroot-side-effect.diff`). Не является правкой задачи; изменение откатано к HEAD `git restore -- src/DataCluster.AdminPanel.Api/wwwroot/index.html` (`r4-wwwroot-restore.log`, `RESTORE_EXIT=0`), после чего `git status --short` снова содержит только ` M docs/.../stage-9/task-4-report.md` и чужой `?? src/.idea/`. Ignored-артефакты `wwwroot/assets/` не коммитятся. **R4 PASS.**

## R5. Интеграционные серии на merged HEAD

Серии строго последовательно на свежем Release (`--no-build`), артефакты `rerun-merged/`. Свежий docker-baseline до серий: контейнеров 0, сети `bridge/host/none`, 241 том (`pre-integration-*.sorted.txt`; чужие `some-postgres`/`some-redis` к этому моменту уже отсутствовали — удалены лидом при очистке, нами не трогались).

### R5.1. EtcdNode.IntegrationTests — 93/0/0, `EXIT=0`
Команда:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/rerun-merged/r5-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/rerun-merged/r5-integration-etcdnode.log
```
- Лог `rerun-merged/r5-integration-etcdnode.log`: `Passed! - Failed: 0, Passed: 93, Skipped: 0, Total: 93, Duration: 4 m 30 s`, `EXIT=0`; ровно одна строка результата, скипов нет. UTC 18:39:54–18:44:30.
- Монитор `rerun-merged/monitor-etcdnode.sh` (`r5-integration-etcdnode-monitor.log`, снапшоты каждые ~10 с): контейнеры сценариев живы/сменяются, зависаний нет; старт подтверждён по логу в течение 3 с.
- `[PHASE]`: `rerun-merged/commands.log` — `[PHASE] series=integration-etcdnode elapsed=62s — сняты logs/inspect контейнеров серии: .../rerun-merged/phase-integration-etcdnode-184056-logs.log, .../phase-integration-etcdnode-184056-inspect.log` (снято в 18:40:56 UTC до удаления).
- Телеметрия фикстур (новые `/tmp`-каталоги): `/tmp/datacluster-etcdl-it-2cf37594`, `/tmp/datacluster-etcdn-it-49d40c1a`, `/tmp/datacluster-etcdn-services-288dddc8`, `/tmp/datacluster-etcds-it-8d383415`. Упавших сценариев нет.
- Зачистка (`rerun-merged/r5-etcdnode-cleanup.log`): после финиша Ryuk завершился, контейнеров нет; как и прежде, появились 2 анонимных тома sentinel-контейнера (`49a4446d…`, `e4d30047…`, `CreatedAt 18:41:30Z`, метка anonymous; `r5-etcdnode-new-volumes-inspect.json`) — существующий код EtcdNode-тестов вне этапа 9; удалены own-only `docker volume rm` (`EXIT=0` оба). После: `CONTAINERS_DIFF=0`, `NETWORKS_DIFF=0`, `VOLUMES_DIFF=0`, `GREP_CONTAINERS=1`, `GREP_VOLUMES=1` — чисто.

### R5.2. AdminPanel.IntegrationTests — 10/0/0, `EXIT=0`
Команда:
```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/rerun-merged/r5-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/rerun-merged/r5-integration-adminpanel.log
```
- Лог `rerun-merged/r5-integration-adminpanel.log`: `Passed! - Failed: 0, Passed: 10, Skipped: 0, Total: 10, Duration: 3 s`, `EXIT=0`; ровно одна строка результата, скипов нет. UTC 18:44:50–18:44:55; фаза <60 с — `[PHASE]` не требовался.
- Телеметрия фикстур: `/tmp/datacluster-adminpanel-it-dcadm-05b0c6a4d820`, `-0d3c6d6a0e3c`, `-0d93998b3a00`, `-2ceeda1a301a`, `-36ea0912e41c`, `-8b4553410838`, `-cdabeee8c8d4`. Упавших нет.
- Зачистка: контейнеров нет, сети `bridge/host/none`, томов после серии ровно как в baseline (`VOL_DIFF=0`), grep имён прогона пуст. **R5 PASS** (93/0/0 и 10/0/0).

## R6. Полный приёмочный прогон стартовой панели на merged HEAD

Скрипты: `/tmp/datacluster-stage9-checks/rerun-merged/run-accept-merged.sh`, `continue-accept-merged.sh`, `phase_monitor.py`; проверки — `accept_checks.py` (исправлены шероховатости харнесса, см. R6.4). Артефакты чистого прогона: `/tmp/datacluster-stage9-checks/accept-merged/` (`run.log`, `run-continuation.log`, `commands.log`, `summary-artifacts.log`). Env docker — штатный префикс §6. Перед прогоном: контейнеров 0 (чужие `some-postgres`/`some-redis` уже удалены лидом при очистке — не нами), сети `bridge/host/none`, 241 том, `lsof` 5080/7080 пуст.

### R6.1. Попытка merged-1 (харнесс-баг, не продукт) — фактический прогон Completed 13/13 Ok
- 18:45:17–18:45:49 UTC скрипт из-за моей ошибки путей (`ACC=$L/accept` при жёстко заменённых путях поллинга на `accept-merged`, плюс старые файлы в переиспользованном `accept/`) скопировал старый `state-latest.json` и преждевременно вышел с `run=Failed` через 30 с, хотя реальный прогон продолжался.
- Фактическое состояние панели: `GET /api/state` в 18:46:07 UTC — `run=Completed`, `startedAt=1798137919`, `finishedAt=1798137965` (46 с), все 13 шагов `Ok`, включая `panel-ready Ok 'adminpanel Running, health healthy'`, `seed-exit Ok`, `seed-remove Ok`, `verify Ok '3 работающих etcdNode, adminpanel healthy, seed удалён'`; `etcd-password Ok 'пароль etcd принят seed'`, `managed-nodes Ok '3 из 3 работают'`. Снимок сохранён: `/tmp/datacluster-stage9-checks/accept-merged-attempt1/state-completed-now.json`; прочие артефакты попытки — `accept-merged-attempt1/accept-raw/`, `run.log`.
- Зачистка попытки 1 выполнена own-only вручную (`accept-merged-attempt1/cleanup-attempt1.log`): `/api/stop` 200 `{"stopping":true}`, `startup-panel` exited, `compose down --remove-orphans` EXIT=0, `docker rm -f` `etcd-node-1..3`/`adminpanel` EXIT=0, `docker volume rm` 6 томов EXIT=0 (`etcd-seed-data/snapshots` — `no such volume`, их уже удалила панель), `docker network rm dc-net-stage9-accept-1798137917` EXIT=0; после — контейнеров 0, сети `bridge/host/none`, `VOL_DIFF=0`, `lsof` 5080 пуст. Дефектов продукта нет; причина — только харнесс (старые файлы в каталоге + несовпадение `ACC` и путей поллинга).

### R6.2. Чистый прогон в пустом `accept-merged/` (18:47:03–18:48:56 UTC) — ВСЕ ПРОВЕРКИ ПРОЙДЕНЫ
- **7.1 Precheck/compose:** `precheck-*.sorted.txt` (0 контейнеров, 241 том, `bridge/host/none`), grep своих имён/префиксов пуст EXIT=1, `lsof` 5080/7080 пуст EXIT=1; `docker compose ... -p datacluster-stage9-accept up -d` → `compose-up.log` EXIT=0, `startup-panel` running; `wait-panel-1.log` EXIT=0; `panel-index.html`: `id="etcd-password"` и `type="password"` найдены (EXIT=0); `check.json` → `verify-check.log`: `docker.ok=true`, оба образа present=true. `NET=dc-net-stage9-accept-1798138023` (`net.txt`).
- **7.2 PUT/GET/старт:** `PUT /api/startup` HTTP 200 (`put-startup.status`), `GET` — `verify-put-get.log` EXIT=0 (network/nodeCount=3/tlsMode=Generate/пароли/docker unix). Коллекторы: events pid 32756, seed-watcher 32758, phase-monitor 32759. `POST /api/start` HTTP 202, `start.json run=Running`, 13 шагов, секретов нет (`verify-start.log` EXIT=0). Поллинг `GET /api/state` порциями ≤30 с: `poll-summary.log` — `POLL_CHUNK n=1 rc=124`, `POLL_DONE n=2 run=Completed poll_rc=0`. `state-completed.json` (`verify-state.log` EXIT=0): `run=Completed`, 13 шагов в каноническом порядке, **все 13 `Ok`**; `etcd-password` detail «пароль etcd принят seed»; `etcd-init` Ok «первый managed-узел работает»; `managed-nodes` Ok «3 из 3 работают»; **`panel-ready` Ok «adminpanel Running, health healthy»**; `seed-exit` Ok «etcd-seed остановлен штатно»; `seed-remove` Ok; `verify` Ok «3 работающих etcdNode, adminpanel healthy, seed удалён»; `etcd-secret`/`panel-secret` в state нет. Тайминг прогона: `startedAt=1798138025`, `finishedAt=1798138072` — **47 с**.
- **`[PHASE]` по фактическим переходам (исправленный `phase_monitor.py`, опрос ~0.5 с):** `live/phase-timeline.json` — `totalSec=47`; фактические длительности: `already-running 0.5 с`, `tls-settings 1.5 с`, `etcd-password 5.1 с`, `etcd-init 5.0 с`, `managed-nodes 15.1 с`, `panel-ready 15.2 с`, `seed-exit 5.0 с`; слишком быстрые для 0.5-с опроса шаги (`docker-check`, `cleanup-repeat`, `network`, `seed-create`, `seed-remove`, `verify`) — `durationSec=null`; ни один шаг и весь прогон не превысили 60 с → `captured=[]`, строк `[PHASE]` в `accept-merged/commands.log` нет (корректно; эвристика по границе чанка больше не используется).
- **7.3 Live seed:** свежий watcher сохранил непустые `live/seed-running-inspect.json` и `live/seed-running-port.txt` (`live/verify-files.log` оба `test -s EXIT=0`); `verify-live.log` EXIT=0: `Running=true; only 8080/tcp; single loopback binding 127.0.0.1:59697; Hostname/Name exact; port file matches`; `seed-running-port.txt` = `8080/tcp -> 127.0.0.1:59697` (фактический динамический порт, не литерал). Логи seed (`live/seed-logs-latest.txt`): секреты/PEM grep EXIT=1; `etcd auth: пароль предложен (значение не логируется)` — ровно 1 (строка 75); `BOOTSTRAP_WRITE: записано ключей: 32; доверие API переключено на CA контура` — ровно 1 (строка 470). После `Completed`: `etcd-seed` в `docker ps -a` отсутствует (`seed-absent.log` EXIT=1); `etcd-node-1..3` running в сети `$NET` (`verify-nodes.log` EXIT=0); `adminpanel` `running healthy` (`adminpanel-after-completed.txt`); host-публикаций managed нет (`verify-managed-ports.log` EXIT=0: `NetworkSettings.Ports` — ключи `2379/2380/8080` со значениями `null`, `HostConfig.PortBindings` — `{}` у всех трёх); `docker port etcd-seed` → `Error response from daemon: No such container: etcd-seed` EXIT=1. **etcd auth:** без кредов — `EXIT=1`, `Error: etcdserver: user name is empty` (пароля в логе нет); с `--user=root:etcd-secret` — `EXIT=0`, `/etcd/config` = `{"nodes":3,"created_unix":1798138030}` (`verify-etcd-auth.log` EXIT=0).
- **7.4 Повторный старт (`already-running`):** `POST /api/start` HTTP 202 (`start-repeat.status`), `state-repeat.json` (`verify-state-repeat.log` EXIT=0): `run=Completed`, `docker-check Ok`, `already-running Ok` detail ровно «Контур уже запущен — действий не требуется», шаги 3–13 `Pending`, секретов нет; `etcd-seed` отсутствует. ID контейнеров контура до/после совпали (`contour-ids-repeat.diff` EXIT=0), полный набор ID контейнеров до/после совпал (`all-ids-repeat.diff` EXIT=0) — контейнеры не пересоздавались.
- **7.5 Export ZIP:** `GET /api/export` HTTP 200 (`export.status`); `export-entries.txt` — ровно 7 записей: `settings.json`, `tls/ca.pem`, `tls/ca.key`, `tls/server.crt`, `tls/server.key`, `tls/client.crt`, `tls/client.key` (`verify-export-entries.log` EXIT=0; `export-list.log` `7 files`); `exported/settings.json`: `etcdPassword=etcd-secret`, `network=dc-net-stage9-accept-1798138023`, `nodeCount=3` (`verify-export-settings.log` EXIT=0); `grep -Rna 'datacluster-bootstrap-ca\|InternalClient\|BOOTSTRAP_CA_KEY\|bootstrap' exported` — пусто EXIT=1; `tls/ca.key` непустой; SAN `server.crt`: `DNS:etcdnode, DNS:etcd-seed, DNS:etcd-node-1..7, DNS:localhost, DNS:host.docker.internal, IP Address:127.0.0.1` (`export-server-san.log` EXIT=0).
- **7.6 Телеметрия и self-stop:** до удаления сняты `panel-logs.txt`/`panel-inspect.json`, `contour-etcd-node-1..3.log/.json`, `contour-adminpanel.log/.json`; `panel-logs.txt` без секретов/PEM (grep EXIT=1), `state-*.json` без паролей (grep EXIT=1); `panel-inspect.json` (`verify-panel-inspect.log` EXIT=0): порт только `127.0.0.1:5080:8080`, mount `docker.sock`, `RestartPolicy=no`, `extra_hosts host.docker.internal:host-gateway`. `POST /api/stop` HTTP 200 `{"stopping":true}` (`stop.status`, `stop.json`); `startup-panel` перешёл в `exited` ≤30 с (`wait-stop.log` EXIT=0, `panel-status-after-stop.txt` = exited); контур жив: `etcd-node-1..3 running true`, `adminpanel running true healthy` (`contour-after-stop.txt`, `verify-after-stop.log` EXIT=0).
- **7.7 Own-only зачистка и чистота:** после панели `etcd-seed` и его тома отсутствуют (`panel-seed-removed-*.log` grep EXIT=1); `compose down --remove-orphans` EXIT=0; `cleanup.log`/`verify-cleanup.log` EXIT=0: 11 own-only удалений `EXIT=0` (4 контейнера `etcd-node-1..3`/`adminpanel`, 6 томов `etcd-node-1..3-data/snapshots`, сеть `$NET`), 6 `volume inspect` после rm — 404 EXIT=1. Три попарных diff: `diff-containers.log`, `diff-volumes.log`, `diff-networks.log` — пусто, `EXIT=0` каждый; grep своих имён/префиксов и сети — пусто EXIT=1 (`post-containers-grep.log`, `post-volumes-grep.log`, `post-networks-grep.log`); `lsof` 5080/7080 — пусто EXIT=1 (`post-lsof-*.log`). Финально: `docker ps -a` пуст, сети `bridge/host/none`, тома совпадают с precheck (`FINAL_VOL_DIFF=0`, `final-verification.log`), чужие контейнеры отсутствовали до и после (удалены лидом ранее, нами не трогались).

### R6.3. Харнесс-шероховатости, исправленные в `/tmp` (продукт не менялся)
1. `run=unknown` в ветке Failed — исправлено: `run` берётся из фактического финального `state-<n>.json`; в попытке merged-1 (до фикса ACC) ветка Failed уже корректно печатала `run=Failed`; чистый прогон — `Completed`.
2. `[PHASE]` по границе чанка — заменено на `phase_monitor.py` с опросом состояния ~0.5 с и фиксацией фактических переходов Running→Ok/Failed; `phase-timeline.json` в `accept-merged/live/` (результат — §R6.2; ложных строк нет).
3. `accept_checks.py`: диспетчер не находил `managed-ports` (дефис vs `cmd_managed_ports`) — исправлен (`fn.replace('-','_')`); проверка `managed_ports` была чрезмерно строгой (Docker печатает EXPOSE-порты как `{"2379/tcp":null,...}` при отсутствии host-биндингов) — исправлена на семантику «все значения null, `HostConfig.PortBindings` пуст; любой непустой биндинг — провал»; `verify-managed-ports.log` EXIT=0. Это была единственная причина остановки скрипта в 18:47:53 UTC; контур при этом был сохранён, продолжение с 7.3 выполнено `continue-accept-merged.sh` (18:48:48–18:48:59) на том же Completed-прогоне, без перезапуска старта.
4. `foreign.diff` в конце продолжения дал EXIT=1 только из-за разных пояснений в скобках в двух файлах: оба `precheck-foreign.txt`/`post-foreign.txt` = `NO_FOREIGN_CONTAINERS_PRESENT` (чужих контейнеров не было ни до, ни после); нормализованный `foreign-check-normalized.log` — пустой diff EXIT=0. Это косметика харнесса, не продукт; итоговая строка `[RESULT]` дописана в `commands.log` вручную после проверки `final-verification.log`.

### R6.4. Артефакты приёмки (merged)
`accept-merged/`: `run.log` (7.1–7.3 до harness-остановки), `run-continuation.log` (7.3–7.7), `commands.log` (журнал фаз, `[RESULT]`/`[FAIL]`), `summary-artifacts.log` (сводка всех verify-логов), `state-completed.json`, `state-repeat.json`, `live/` (свежие `seed-running-inspect.json`, `seed-running-port.txt`, `seed-logs-latest.txt`, `docker-events.jsonl` — 93 события, `phase-timeline.json`, `phase-monitor.log`), `export.zip`/`exported/`, `panel-logs.txt`/`panel-inspect.json`, `contour-*`, `cleanup.log`, `diff-*.log`, `post-*`, `final-verification.log`. Попытка merged-1 — `accept-merged-attempt1/`.

## R7. Итог повторного прогона

### R7.1. Обновлённая сводная таблица гейтов (merged HEAD `6743b82`, база `9efb693`)
| Гейт §6 | Результат на merged HEAD |
|---|---|
| п.1 Границы | **PASS**: 104 пути = 28 (этап 9) + 76 (этап 11: arch/adminpanel 4, frontend 2, AdminPanel.prod 35, AdminPanel.UnitTests 23, AdminPanel.IntegrationTests 12), лишнего/чужого нет; docs stage-9/stage-11 только допустимые; `git diff --check` EXIT=0; `git status` — только этот отчёт и чужой `src/.idea/` |
| п.2 Канон/код/секреты/гигиена | **PASS** (первый прогон §1; на merged HEAD grep-гигиена R1: TODO/FIXME пусто, скипов нет; объединённый код AdminPanel этапа 11 принят ревью) |
| п.3 Release-сборка | **PASS**: 0 ошибок / 0 предупреждений, `EXIT=0` (`rerun-merged/r2-build-release.log`, 11.33 с) |
| п.4 Семь юнит-серий (`--no-build`) | **PASS**: 126/511/70/85/28/**160**/**154**, `Failed: 0`, `Skipped: 0`, `EXIT=0` у всех семи (`rerun-merged/r3-*`) |
| п.5 `DataCluster.E2ePrepare` | **PASS**: три образа с merged HEAD (`etcdnode` 6533eb73…, `startup-panel` 6009e718…, `adminpanel` f5e3d2b9…), `[PHASE]`/44 с, `EXIT=0`; `/tmp`-обход `NUGET_PACKAGES` зафиксирован; побочный эффект `wwwroot/index.html` откатан к HEAD |
| п.6 Интеграционные серии | **PASS**: EtcdNode **93/0/0** `EXIT=0` (4 м 30 с, `[PHASE] elapsed=62s`), AdminPanel **10/0/0** `EXIT=0` (3 с); зачистка чистая (2 анонимных тома sentinel удалены own-only), baseline совпал |
| п.7 Полный приёмочный прогон панели | **PASS**: `run=Completed` (47 с), **13/13 шагов `Ok`**, `etcd-password Ok 'пароль etcd принят seed'`, `managed-nodes Ok '3 из 3'`, `panel-ready Ok 'adminpanel Running, health healthy'`, `seed-exit Ok`, `seed-remove Ok`, `verify Ok`; live seed только `127.0.0.1:59697`; auth etcd без кредов EXIT=1 «user name is empty», с `root:etcd-secret` EXIT=0 `nodes:3`; `already-running` Ok точный detail, ID контейнеров неизменны; export ZIP 7 записей, settings/без bootstrap/SAN ок; `/api/stop` 200, панель exited, контур жив; own-only зачистка 11×EXIT=0, три diff EXIT=0, grep/lsof пусто, финально контейнеров 0, тома = precheck, сети `bridge/host/none` |

### R7.2. Непроверенное после повторного прогона
- Ранее непроверенные пункты приёмки (7.3 после Completed, 7.4 repeat, 7.5 export, 7.6 self-stop/контур жив, 7.7 own-only зачистка/три diff) **теперь проверены и зелёные** на merged HEAD (§R6.2).
- Остаётся непроверенным (вне объёма/гейта): браузерный UI-драйвер (UI проверен HTTP/HTML и юнит-тестами); docker-подключения `tcp://`/`ssh://` и удалённый Docker-хост; поведение `host.docker.internal` на Linux; полные интеграционные покрытия спеки §6.2 (этап 13); прямая интроспекция памяти панели по bootstrap (очистка подтверждена кодом `finally` и юнит-тестами; в state/логах секретов нет).
- Наблюдение вне области этапа 9 (повторение этапа 8): EtcdNode-интеграция оставляет 2 анонимных тома sentinel-контейнера; удалены own-only после фиксации; не чинилось.

### R7.3. Дефекты/замечания
- Дефектов этапа 9 и merged-состояния в повторном прогоне **не выявлено**; код/канон/тесты/бюджеты не менялись, проверки не ослаблялись.
- Все остановки в ходе повторного прогона были только дефектами моего `/tmp`-харнесса (пути/старые файлы в попытке merged-1; диспетчер/семантика `managed-ports`; косметика `foreign.diff`), исправлены/учтены, продукт не затронут; оба фактических запуска продукта завершились `Completed` 13/13 `Ok`.
- Итог: **все гейты §6 на объединённом HEAD `6743b82` зелёные**; единственный изменённый файл репозитория — этот отчёт; артефакты — в `/tmp/datacluster-stage9-checks/` (`rerun-merged/`, `accept-merged/`, `accept-merged-attempt1/`), в репозиторий не коммитились; коммиты не делались.
