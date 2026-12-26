# Журнал закрытия пункта 1 итогового ревью этапа 3 (Средняя): канонические метки атрибуции в Swarm-ветке

Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-s3worker-stage-3`

## План работы

- [x] Прочитать обязательные документы и код
- [x] Завести каркас журнала (этот файл)
- [x] Внести правку в `DockerEngine.BuildServiceBody`
- [x] Добавить/обновить Swarm-юнит-тест на presence четырёх меток
- [x] Release-сборка отдельной командой (полный лог, EXIT=0, 0 Warning/Error)
- [x] Targeted `--no-build` тесты `Shared.Docker.UnitTests` и `EtcdNode.UnitTests` (полные логи, Failed 0, Skipped 0)
- [x] Итог и счётчики

## Результаты

### Прочитанные документы и код

Прочитаны: `AGENTS.base.md`, `TASKS.md` §5–§7, `REVIEW.md`, `TESTS.md`, `AGENTS.md` worktree;
`arch/etcdnode/11-workers.md` §3 (три обязательные метки: `datacluster.managed=true`,
`datacluster.worker.type=<type>`, `datacluster.worker.instance=<id>`; own-only);
`stage-3/plan.md` (Task 3: `plan.md:324-362`), `stage-3/review-stage.md` (пункт 1: `review-stage.md:142-163`);
`src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` (`BuildContainerBody:1146-1158`,
`BuildServiceBody:1161-1260`), `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
(`SwarmEtcdNodeDriver.EnsureNodeAsync:414-494`), `src/DataCluster.EtcdNode.Core/Workers/WorkerAttribution.cs`,
`src/tests/DataCluster.Shared.Docker.UnitTests/DockerEngineServiceBodyTests.cs`,
`src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverAttributionLabelsTests.cs`.

Факт дефекта: `EtcdNodeDriver.cs:454,485-487` передаёт `Labels: WorkerAttribution.LabelsFor("etcdnode", name)`
(4 метки, т.к. для `etcdnode` в словарь входит и legacy `etcdnode=member`) вместе с legacy-парой,
но `DockerEngine.cs:1202-1204` и `:1249-1251` берут из шаблона только legacy-пару.

### Правка кода

`src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` (`BuildServiceBody`):
- `:1202-1212` — `container["Labels"]` теперь строится по схеме `BuildContainerBody`:
  legacy-пара `LabelKey`/`Label` + `spec.Template.Labels` (приоритет у словаря),
  `container["Labels"]` пишется только при `Count > 0` (поведение при `Labels == null` сохранено).
- `:1257-1262` — `serviceLabels` (top-level `Labels` сервиса) дополнен тем же слиянием
  `spec.Template.Labels` с legacy-парой; пустой словарь при отсутствии меток по-прежнему возвращается
  (`DockerEngineServiceBodyTests.cs:43-60` не меняется).

Канон `arch/`, сертный код и разделы этапа 4, общие файлы регистрации, `memory.md` не тронуты.

### Тест

`src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverAttributionLabelsTests.cs`:
добавлен один `[Fact]` `SwarmDriver_EnsureNodeAsync_SendsCanonicalAndLegacyLabelsOnServiceAndTaskContainer`
(`:194`) — вызов `SwarmEtcdNodeDriver.EnsureNodeAsync` через реальный `DockerEngine` с
локальным `FakeHandler`, перехват `POST /services/create`, проверка всех четырёх меток
(`datacluster.managed=true`, `datacluster.worker.type=etcdnode`,
`datacluster.worker.instance=<name>`, `etcdnode=member`) на ОБОИХ уровнях:
`Labels` сервиса и `TaskTemplate.ContainerSpec.Labels`.

Счётчик `[Fact]` в `DataCluster.EtcdNode.UnitTests`: 616 → **617** (+1 новый Fact);
`DataCluster.Shared.Docker.UnitTests`: **92** (без изменений).

### Проверка

Тяжёлые гейты (`DataCluster.E2ePrepare`, интеграционные серии, приёмочный прогон) НЕ запускались
по приостановке лида; запущены только лёгкие сборка и targeted `--no-build` юниты.
Все команды — в фоне, env-префикс при команде; превентивный обход NuGet через `/tmp`
(системный http-cache `/Users/demakaev/.local/share/NuGet/http-cache` недоступен по правам,
`NU1900` зафиксирован в журналах этапа 3): `NUGET_HTTP_CACHE_PATH`,
`NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH` в `/tmp/datacluster-stage3-swarmlabels-nuget/{http,plugins,scratch}`,
`-p:NuGetAudit=false` для сборки; файлы репозитория, версии пакетов и бюджеты не менялись.
`NU1900` в этом прогоне не возник.

1. Release-сборка (отдельная команда):
   `mkdir -p /tmp/datacluster-stage3-swarmlabels-nuget/{http,plugins,scratch}; DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-swarmlabels-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-swarmlabels-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-swarmlabels-nuget/scratch dotnet build src/DataCluster.slnx -c Release --nologo -p:NuGetAudit=false > /tmp/stage3-swarmlabels-build.log 2>&1; echo EXIT=$? >> /tmp/stage3-swarmlabels-build.log`
   - Полный лог: `/tmp/stage3-swarmlabels-build.log` (`EXIT=0`, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, `Time Elapsed 00:00:09.29`).
2. `Shared.Docker.UnitTests` (`--no-build`):
   `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-swarmlabels-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-swarmlabels-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-swarmlabels-nuget/scratch dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo > /tmp/stage3-swarmlabels-docker-tests.log 2>&1; echo EXIT=$? >> /tmp/stage3-swarmlabels-docker-tests.log`
   - Полный лог: `/tmp/stage3-swarmlabels-docker-tests.log` (`EXIT=0`, `Failed: 0, Passed: 92, Skipped: 0, Total: 92`).
3. `EtcdNode.UnitTests` (`--no-build`):
   `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage3-swarmlabels-nuget/http NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage3-swarmlabels-nuget/plugins NUGET_SCRATCH=/tmp/datacluster-stage3-swarmlabels-nuget/scratch dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo > /tmp/stage3-swarmlabels-etcd-tests.log 2>&1; echo EXIT=$? >> /tmp/stage3-swarmlabels-etcd-tests.log`
   - Полный лог: `/tmp/stage3-swarmlabels-etcd-tests.log` (`EXIT=0`, `Failed: 0, Passed: 617, Skipped: 0, Total: 617`).

### Итог и счётчики

Пункт 1 итогового ревью этапа 3 закрыт: Swarm-путь (`SwarmEtcdNodeDriver` → `DockerEngine.BuildServiceBody`)
передаёт все четыре метки (`datacluster.managed=true`, `datacluster.worker.type=etcdnode`,
`datacluster.worker.instance=<name>`, `etcdnode=member`) и на top-level `Labels` сервиса,
и в `TaskTemplate.ContainerSpec.Labels`; поведение при `Labels == null` сохранено.

Счётчики `[Fact]`: `Shared.Docker.UnitTests` = **92** (без изменения),
`EtcdNode.UnitTests` = **617** (было 616, +1 новый `[Fact]` — согласованно зафиксирован и доложен лиду).
Прогоны: Release-сборка `EXIT=0 / 0 Warning / 0 Error`; юниты `Failed: 0, Skipped: 0` в обоих проектах.

### Не проверено

- Тяжёлые гейты приостановлены до сигнала лида: `DataCluster.E2ePrepare`, интеграционные серии, приёмочный прогон.
- Живой Swarm-контур с docker.sock (проверено только юнит-тестом с локальным `HttpMessageHandler`).
