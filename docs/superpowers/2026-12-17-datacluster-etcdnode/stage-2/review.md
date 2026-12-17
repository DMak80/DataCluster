# Ревью кода этапа 2 — DataCluster: перенос etcdNode из pg

- Вид ревью: код, первое. Дата: 2026-12-17.
- Ревьюится: незакоммиченное состояние worktree `feat-datacluster-etcdnode` (`git status`: изменён `src/DataCluster.slnx`, новые `docker/`, `src/tests/`, `stage-2/`), против `spec.md` (§2, §5, §8) и `stage-2/plan.md`.

## План проверок

- [x] Перенос 6 тестовых проектов без изменения логики (только ns/имена/образы/ключи/ссылки/телеметрия).
- [x] Отсутствие skip/Ignore/ослаблений.
- [x] Изоляция: guid-сеть/тома, динамические порты, teardown + ассерт чистоты, телеметрия до удаления.
- [x] Образы: `datacluster/etcdnode:dev`, registry etcd, `owns3:dev`.
- [x] `DataCluster.E2ePrepare`: lock, publish, docker build, `[PHASE]`, fail-fast, отсутствие pg-механизмов.
- [x] `docker/etcdnode`: пути `DataCluster.EtcdNode.App`, supervisord, exec.
- [x] Solution/props, гигиена диффа.
- [x] Остатки pg-имён/ссылок; защищённые метрики `pgworker_*` и ключ `/pgworker/...`.

## Что сверялось

- `spec.md` §2 (перенос и переименования), §5 (подготовка статики E2E), §8 (образ etcdnode).
- `stage-2/plan.md` — весь, включая разрешённые замены и отклонения.
- Код 6 тестовых проектов + `DataCluster.E2ePrepare`, `docker/etcdnode/`, `src/DataCluster.slnx`, `src/Directory.Packages.props`, `.gitignore`.
- Источник сравнения — `pg` (6 проектов `src/tests/*`).
- Логи прогонов `/tmp/datacluster-stage2-*.log`, `/tmp/datacluster-stage2-build-final.log` — только чтение.

## Метод

Прочитаны перечисленные файлы и дифф; нормализованное сравнение с pg-источником
(`/tmp/review-normalized-diff.py`: замены ns/имён/образов/ключей/ссылок/телеметрии,
запуск — только чтение файлов). Сборка, тесты, docker — не запускались; состояние
прогонов зафиксировано по предоставленным логам.

## Результаты

### Перенос тестовых проектов

- Состав файлов 1:1 с pg (без `bin/obj/TestResults`): EtcdNode.UnitTests — 35 .cs,
  EtcdNode.IntegrationTests — 15, Shared.Core — 11, Shared.Docker — 12, Shared.Etcd — 11,
  Shared.Metrics — 3, E2ePrepare — `Program.cs`.
- Нормализованный дифф: после разрешённых замен остаются **только отличия в комментариях**
  (снятие ссылок на `arch/` вне скоупа, «юнит-тестах pg» вместо `DataCluster.UnitTests`)
  и изменения литералов по переименованию: base64-ключи в `EtcdGatewayTests`,
  `LabelKey: "pgworker"` → `"datacluster"` (`ContainerSpecTests.cs:69,96`),
  `"DataCluster:Docker:Tls"` → `"EtcdNode:Docker:Tls"` (`DockerEngineFactoryTlsTests.cs:43`;
  ключ подтверждён кодом `src/DataCluster.Shared.Docker/Engine/DockerEngineFactory.cs:168`).
  Логики тестов изменения не касаются.
- Двойной префикс registry в диффе `EtcdMembershipEnvironment.cs` — артефакт скрипта
  сравнения (повторная подстановка префикса в нормализаторе), в коде отличий нет.

### Skip/Ignore/ослабления

- `\[Fact|Theory.*Skip`, `\[Ignore` — 0 совпадений. Совпадения по слову «Skip» — имена
  тестируемых методов (`SkipsBusy`, `SkipsSideEffect`), не атрибуты.
- `TreatWarningsAsErrors` не ослаблен; сборка по логу — 0 Warning(s) / 0 Error(s).

### Изоляция

- GUID-сети/тома: `etcdn-{RunTag}-net` (`EtcdNodeEnvironment.cs:25–27`), аналогично в
  `EtcdNodeLiveLeaderEnvironment.cs`, `EtcdMembershipEnvironment.cs` (etcdm-), ленивые
  контейнеры (etcdl-); тома с `RunTag`.
- Динамические порты: `WithPortBinding(2379, assignRandomHostPort: true)` и `GetMappedPublicPort`
  (`EtcdNodeEnvironment.cs:133–134, 486–489`), обновление после restart через `docker port`
  (`EtcdNodeEnvironment.cs:172–189`) — литералов host-портов нет.
- Teardown при любом исходе: ключи → контейнеры → тома → сеть
  (`EtcdNodeEnvironment.cs:267`), затем **ассерт чистоты** — сеть пуста, тома/сеть удалены
  (`EtcdNodeEnvironment.cs:321–346`).
- Телеметрия (docker-логи, `host.log`) снимается **до** удаления в
  `/tmp/datacluster-etcdn-it-{RunTag}` (`EtcdNodeEnvironment.cs:283`).

### Образы

- Агент/узлы — `datacluster/etcdnode:dev` во всех окружениях и юнит-конфигах; fail-fast
  гейт образа с подсказкой про подготовку статики (`EtcdNodeEnvironment.cs:415–421`).
- etcd-член в membership — `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`
  (`EtcdMembershipEnvironment.cs:48,148`) — registry-адресация по плану.
- `owns3:dev` — внешний образ, поднимается лениво с динамическим портом
  (`EtcdNodeEnvironment.cs:476–489`).

### DataCluster.E2ePrepare

- Лок `artifacts/e2e/.prepare.lock`: `FileShare.None`, поллинг, бюджет 10 мин с сообщением
  о держателе (`Program.cs:31–46, 241–261`).
- Publish self-contained RID хоста → `artifacts/etcdnode`, затем `docker build` с build-arg
  в контексте корня (`Program.cs:68–89`); в образ — только publish-вывод (pg-механизмы
  штампа/`NOBUILD`/тег-клинап не перенесены — по плану).
- `[PHASE]`-строки начала/фаз/завершения (`Program.cs:14, 25, 139`), fail-fast по бюджету
  с tail вывода (`Program.cs:71, 203–206`). Лог e2eprepare: все фазы, done за 10 с.

### docker/etcdnode

- `Dockerfile`: FROM-стадии — внешние образы через локальный registry; `COPY --from=etcd`
  бинарников etcd/etcdctl/etcdutl; publish-вывод `DataCluster.EtcdNode.App` в `/opt/etcdnode/`;
  supervisord + entrypoint; `EXPOSE 2379 2380 8080`.
- `entrypoint.sh`: гвард `ETCD_ARGS`, `exec /usr/bin/supervisord` (PID 1).
- `supervisord.conf`: `command=/bin/sh -c "exec etcd $ETCD_ARGS"` и
  `command=/opt/etcdnode/DataCluster.EtcdNode.App`.
- Отличия от pg-образца — только имена (бинарь, образ, комментарий) — по плану.

### Solution/props/гигиена

- `src/DataCluster.slnx`: 7 тестовых проектов в `/tests/` (E2ePrepare + 6 тестовых).
- `src/Directory.Packages.props` покрывает пакеты; `.gitignore` — `bin/`, `obj/`, `artifacts/`
  (сгенерированные `obj/` внутри `src/tests` в дифф не попадают — проверено `git check-ignore`).
- Мёртвого кода, отладочных логов, TODO без задачи в диффе нет; правки вне задачи нет.

### Остатки pg-имён/ссылок

- `PGW_*` env — 0; `arch/pgworker` — 0.
- Метрики `pgworker_ha_*`/`pgworker_backup_*` (`MetricsEndpointTests.cs`,
  `WorkerMetricsInstrumentationTests.cs`) и ключ `/pgworker/backups/orphan-journal` —
  защищены (этап 1), не тронуты.
- Тестовые литералы `pgw-contour*`, `pgw-shop*`, `pgworker-node:dev` — входные данные
  Shared/Docker-тестов, перенесены как в pg (правило этапа), реального контура не касаются.

## Отклонения исполнителя (проверены)

1. **Пересчёт base64-литералов в `EtcdGatewayTests`** — правка корректна:
   `base64("/datacluster/claims/shop") = L2RhdGFjbHVzdGVyL2NsYWltcy9zaG9w`,
   `base64("/datacluster/leader") = L2RhdGFjbHVzdGVyL2xlYWRlcg==` (проверено пересчётом).
   Причина — переименование ключей по спеке §2; падение 2/104 до правки и зелёный лог
   `test-shared-etcd.log` (104 passed, 0 skipped) согласуются.
2. **Удаление 6 осиротевших томов `etcdn-*`** — страховочная зачистка между сериями,
   не правка кода тестов; в дифф не входит. Дефектом не является.

## Пункты

Критичных, высоких и средних замечаний нет.

1. **[NIT] `EtcdMembershipEnvironment.RunDockerAsync` — `UseShellExecute` не задан явно**
   - **Где:** `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs:309`.
   - **Почему не дефект:** дефолт `ProcessStartInfo.UseShellExecute = false`; поведение не меняется.
   - **Правка (по желанию):** явный `UseShellExecute = false` для симметрии с остальным кодом.

2. **[NIT] `E2ePrepare.RunAsync` — при отмене ожидания вывод процессов читается после `Kill`**
   - **Где:** `src/tests/DataCluster.E2ePrepare/Program.cs:182–201`.
   - **Почему не дефект:** `Kill(entireProcessTree: true)` закрывает пайпы, `outTask`/`errTask`
     завершаются; паттерн идентичен pg-исходнику, переносом не менялся.
   - **Правка:** не требуется.

## Вердикт

**Принимается.** Перенос соответствует спеке (§2, §5, §8) и плану; нормализованный дифф
показывает отсутствие изменений логики тестов; изоляция, телеметрия, образы и подготовка
статики соответствуют требованиям; оба отклонения исполнителя проверены и законны.

Счётчики: **Критично 0 · Высокая 0 · Средняя 0 · Низкая 0 · NIT 2**.

Открытых пунктов нет.
