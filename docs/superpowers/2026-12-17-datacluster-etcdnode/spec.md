# DataCluster: перенос etcdNode из pg

Дата: 2026-12-17. Ветка: `feat-datacluster-etcdnode`.

## 1. Цель и границы

**Цель.** Создать новый репозиторий DataCluster — систему управления инфраструктурой данных — и первым компонентом перенести в него etcdNode из проекта pg (копирование с редактированием): агент etcd-узла, его зависимости, тесты, docker-образ, развёртывание seed-узла и документацию. etcdNode — голова системы; остальные модули добавляются следующими шагами.

**Входит в перенос:**

- агент: `EtcdNode.App`, `EtcdNode.Core` → `DataCluster.EtcdNode.App`, `DataCluster.EtcdNode.Core`;
- библиотеки-зависимости: `Shared.Core`, `Shared.Etcd`, `Shared.Docker`, `Shared.Metrics`, `Shared.Tls` → `DataCluster.Shared.*` (целиком, как есть);
- юнит-тесты библиотек: `Shared.Core.UnitTests`, `Shared.Docker.UnitTests`, `Shared.Etcd.UnitTests`, `Shared.Metrics.UnitTests` → `DataCluster.Shared.*.UnitTests`;
- тесты EtcdNode: `EtcdNode.UnitTests`, `EtcdNode.IntegrationTests` → `DataCluster.EtcdNode.UnitTests`, `DataCluster.EtcdNode.IntegrationTests`;
- проект подготовки статики: `PgWorker.E2ePrepare` → `DataCluster.E2ePrepare`, урезанный до необходимого минимума (сборка образа etcdNode);
- docker-образ узла: `docker/etcdnode` (Dockerfile, supervisord, entrypoint) → образ `datacluster/etcdnode:dev`;
- развёртывание seed: `deploy/etcd` (docker-compose.yml, etcd.env.example) и генератор TLS-пакета (адаптированный из `deploy/tls/gen.sh`);
- документация: `arch/etcdnode/**` (с удалением ссылок на документы вне скоупа), корневой `arch/README.md` DataCluster, `README.md` проекта, `AGENTS.md` проекта (адаптированная копия проектного `AGENTS.md` pg: убраны модули вне скоупа, сохранены общие правила).

**Не входит:**

- остальные модули pg: PgWorker, KafkaWorker, S3Worker, ValkeyWorker, EtcdWorker, AdminPanel, StartupPanel, Metrics.SdGenerator, pgnode/backups/adminpanel/roadmap, dev-стенд pg;
- `Shared.TestInfra` и E2E-инфраструктура других воркеров (EtcdNode-тесты их не используют);
- внешние сервисы, с которыми etcdNode взаимодействует по контракту (S3-кластеры, OwnS3, adminpanel, потребители etcd) — только как адресаты в документации, код их не включает;
- новые функции и изменения поведения: код переносится как есть; правки — только имена/пространства имён, ссылки, тексты и минимально необходимое для сборки и запуска в новом репозитории.

## 2. Именование

**Таблица переименований:**

| Что | pg | DataCluster |
|---|---|---|
| Продукт, репозиторий | pg / PgWorker | DataCluster |
| Solution | `PgWorker.slnx` | `DataCluster.slnx` |
| Проекты, сборки, пространства имён | `EtcdNode.*`, `Shared.*` | `DataCluster.EtcdNode.*`, `DataCluster.Shared.*` |
| Тестовые проекты | `EtcdNode.UnitTests`, `EtcdNode.IntegrationTests`, `Shared.*.UnitTests` | `DataCluster.EtcdNode.UnitTests`, `DataCluster.EtcdNode.IntegrationTests`, `DataCluster.Shared.*.UnitTests` |
| Подготовка статики | `PgWorker.E2ePrepare` | `DataCluster.E2ePrepare` |
| Образ узла | `pgworker/etcdnode:dev` | `datacluster/etcdnode:dev` |
| Токен etcd-кластера | `pgworker-controlplane-2026` | `datacluster-controlplane-2026` |
| Переменная сети контура | `PGW_CONTOUR_NETWORK` | `DC_CONTOUR_NETWORK` |
| Прочие `PGW_*` (тестовые env, маркеры) | `PGW_*` | `DC_*` |
| CA установки (TLS) | `kfw-install-ca` | `datacluster-install-ca` |
| Каталоги проектов | `src/EtcdNode.App`, `src/Shared.Core`, … | `src/DataCluster.EtcdNode.App`, `src/DataCluster.Shared.Core`, … |

**Остаются без изменений:** env-префикс `ETCDNODE_*` (имя компонента), ключи etcd `/etcd/*`, имена узлов `etcd-seed`/`etcd-node-<k>`/`etcd1..3`, URL API `https://<узел>:8080`, имена контейнеров/томов seed.

**Текстовые правила:** в комментариях, сообщениях и документации `PgWorker` → `DataCluster`, `pgworker` → `datacluster`; ссылки `arch/pgworker/...` → `arch/etcdnode/...`; упоминания документов и модулей вне скоупа (adminpanel, s3worker, pgcluster, operations, metrics, synchronization и т.п.) — текст без ссылок. Статичные сообщения `Shared.Docker`, ссылающиеся на `PGW_DOCKER_TLS_*`, приводятся к фактическим env-именам `ETCDNODE_DOCKER_TLS_*`.

## 3. Структура репозитория и решения по сборке

**Репозиторий.** Отдельный git-репозиторий `DataCluster` (локальный, без remote). Работа — в ветке `feat-datacluster-etcdnode`, worktree `.worktrees/feat-datacluster-etcdnode`; коммиты в ветке свободно, мерж в `main` и пуш — только по отдельной просьбе.

**Дерево:**

```
DataCluster/
  DataCluster.slnx
  README.md
  AGENTS.md
  .gitignore
  arch/README.md
  arch/etcdnode/**
  deploy/etcd/docker-compose.yml
  deploy/etcd/etcd.env.example
  deploy/tls/gen.sh
  deploy/tls/.gitignore
  docker/etcdnode/Dockerfile
  docker/etcdnode/entrypoint.sh
  docker/etcdnode/supervisord.conf
  src/
    Directory.Build.props
    Directory.Packages.props
    NuGet.Config
    DataCluster.EtcdNode.App/
    DataCluster.EtcdNode.Core/
    DataCluster.Shared.Core/
    DataCluster.Shared.Docker/
    DataCluster.Shared.Etcd/
    DataCluster.Shared.Metrics/
    DataCluster.Shared.Tls/
    tests/
      DataCluster.E2ePrepare/
      DataCluster.EtcdNode.UnitTests/
      DataCluster.EtcdNode.IntegrationTests/
      DataCluster.Shared.Core.UnitTests/
      DataCluster.Shared.Docker.UnitTests/
      DataCluster.Shared.Etcd.UnitTests/
      DataCluster.Shared.Metrics.UnitTests/
  docs/superpowers/
  artifacts/                 # в git не входит
```

**Solution.** `DataCluster.slnx` с папками: `/common/` (файлы `Directory.*.props` + проекты `DataCluster.Shared.*`), `/etcdnode/` (`DataCluster.EtcdNode.App/Core`), `/tests/` (все тестовые проекты и `DataCluster.E2ePrepare`).

**Сборка.** `src/Directory.Build.props` копируется без изменений: `net10.0`, `LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`, `IsPackable=false`. `src/Directory.Packages.props` — централизованные версии только фактически используемых пакетов: `AWSSDK.S3`, `FluentAssertions`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.Extensions.{Configuration,Configuration.Abstractions,DependencyInjection,DependencyInjection.Abstractions,Diagnostics.HealthChecks.Abstractions,Hosting.Abstractions,Http,Logging.Abstractions,Options.ConfigurationExtensions}`, `Microsoft.NET.Test.Sdk`, `OpenTelemetry.{Exporter.Prometheus.AspNetCore,Extensions.Hosting,Instrumentation.AspNetCore,Instrumentation.Runtime}`, `Polly`, `SSH.NET`, `Testcontainers`, `coverlet.collector`, `xunit.runner.visualstudio`, `xunit.v3`. `src/NuGet.Config` — nuget.org, как в pg.

**`.gitignore`:** `bin/`, `obj/`, `artifacts/`, `TestResults/`, `.worktrees/`, `.DS_Store`, `deploy/etcd/etcd.env`, `deploy/etcd/data/`; `deploy/tls/.gitignore` — всё кроме `gen.sh`/`.gitignore` (секреты и данные стенда в git не попадают).

## 4. Перенос кода

**Копирование.** Каталоги проектов копируются целиком и переименовываются по таблице раздела 2 (`src/DataCluster.EtcdNode.App`, `src/DataCluster.EtcdNode.Core`, `src/DataCluster.Shared.*`, тестовые проекты). Файлы внутри сохраняются как есть, кроме правок ниже.

**Переименования в коде:**

- пространства имён и `using`: `EtcdNode.*` → `DataCluster.EtcdNode.*`, `Shared.*` → `DataCluster.Shared.*`;
- глобальные `Using Include=...` в `.csproj` — на новые пространства имён;
- `InternalsVisibleTo` — на новые имена сборок тестов (`DataCluster.EtcdNode.UnitTests`, `DataCluster.EtcdNode.IntegrationTests`, `DataCluster.Shared.*.UnitTests`);
- имя исполняемого файла агента становится `DataCluster.EtcdNode.App`: обновляются пути в `docker/etcdnode/Dockerfile` (`/opt/etcdnode/...`) и `supervisord.conf`;
- дефолтный образ в коде (`Options.cs`) и в env: `pgworker/etcdnode:dev` → `datacluster/etcdnode:dev`;
- тестовые данные с префиксом `/pgworker/...` → `/datacluster/...`; имена тестовых классов/коллекций/неймспейсов — с префиксом `DataCluster.`.

**Ссылки на документы в комментариях:**

- `arch/pgworker/00-etcd-contract.md` → `arch/etcdnode/00-etcd-contract.md`;
- `arch/pgworker/01-placement.md` → `arch/etcdnode/04-placement.md`;
- `arch/pgworker/07-api.md` → `arch/etcdnode/07-api.md`;
- `arch/pgworker/08-operability.md` → `arch/etcdnode/08-operability.md`;
- `arch/pgworker/processes/<процесс>` → соответствующий `arch/etcdnode/processes/<процесс>`;
- все прочие ссылки на `arch/**` вне скоупа (metrics, backups, synchronization, s3worker, s3-clusters, kafka-*, valkey-*, pg-clusters, testing, operations) — снимаются, текст комментария остаётся без ссылки.

**Текст сообщений:** `PgWorker` → `DataCluster`, `pgworker` → `datacluster`; `PGW_DOCKER_TLS_*` в сообщениях `Shared.Docker` → `ETCDNODE_DOCKER_TLS_*` (фактические env-имена компонента).

**Инвариант:** логика не меняется — только имена, пространства имён, пути, ссылки и тексты. Публичное поведение, env-имена `ETCDNODE_*`, ключи etcd `/etcd/*`, конфиг-секция `EtcdNode:*` и имена классов компонента остаются прежними.

## 5. Тесты

**Юнит-тесты.** `DataCluster.EtcdNode.UnitTests` и `DataCluster.Shared.{Core,Docker,Etcd,Metrics}.UnitTests` переносятся как есть; меняются только имена пространств имён/сборок, образ в ожиданиях (`datacluster/etcdnode:dev`) и тестовые данные.

**Интеграционные тесты.** `DataCluster.EtcdNode.IntegrationTests` переносятся как есть. Каждый сценарий поднимает СВОЁ окружение: контур из трёх узлов образа `datacluster/etcdnode:dev` (etcd + supervisord + живой агент) в testcontainers-сети с GUID-идентификатором прогона в именах сети/томов; хост-порты динамические; teardown при любом исходе (ключи домена → контейнеры → тома → сеть) с ассертом чистоты. Внешние образы: `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` (локальный registry) и `owns3:dev` (лениво, только кейсам выгрузки слепков). Предусловие прогона — образ `owns3:dev` собран внешним репозиторием `../OwnS3` (`deploy/build-image.sh`). Docker-логи всех контейнеров прогона снимаются в `/tmp/datacluster-etcdn-it-<RunTag>/` до удаления; имена контейнеров уникальны (Testcontainers), сеть и тома — с GUID прогона; teardown завершается ассертом чистоты.

**Подготовка статики.** `DataCluster.E2ePrepare` — консольный проект, урезанный до минимума: под lock-файлом (`artifacts/e2e/.prepare.lock`) выполняет `dotnet publish` агента (self-contained, RID хоста) в `artifacts/e2e/etcdnode` и `docker build -f docker/etcdnode/Dockerfile --build-arg ETCDNODE_PUBLISH_DIR=artifacts/e2e/etcdnode -t datacluster/etcdnode:dev .`; выводит `[PHASE]`-строки с таймингом; при ошибке — fail-fast с понятным текстом. Механизмы других сервисов (сборка pgworker/node/backup/wal, очистка тегов, NOBUILD-режим, общий штамп) не переносятся — единственному образу они не нужны.

**Гейт статики** в интеграционных тестах остаётся: при отсутствии образа — `fail-fast` с командой подготовки `dotnet run --project src/tests/DataCluster.E2ePrepare -c Release`.

**Скипов нет.** Прогон даёт только Passed/Failed.

## 6. Документация

**`arch/etcdnode/**`** — переносится целиком: `README.md`, `00-etcd-contract.md` … `08-operability.md`, `processes/*`. Правки:

- продуктовые имена: `PgWorker`/`pgworker`/`PGW_` → `DataCluster`/`datacluster`/`DC_`, образ `datacluster/etcdnode:dev`, CA `datacluster-install-ca`, переменная сети `DC_CONTOUR_NETWORK`;
- ссылки на документы вне скоупа (adminpanel, metrics, operations, synchronization, pg-clusters, pgnode, s3worker, backups, kafkaworker, pgworker и др.) удаляются — текст остаётся;
- внутренние ссылки `arch/etcdnode/**` сохраняются, иерархия ссылок (родитель/сосед/прямой потомок) не нарушается.

**`arch/README.md`** — новый корневой документ DataCluster: назначение системы (управление инфраструктурой данных), текущий состав (etcdNode — голова системы), ссылка на `arch/etcdnode/README.md`. Остальные модули упоминаются как будущие, без документов-заглушек.

**`README.md`** проекта: что такое DataCluster, текущее состояние (etcdNode), структура репозитория, команды сборки и тестов, подготовка образа (`DataCluster.E2ePrepare`), развёртывание seed (`deploy/etcd`), ссылка на `arch/README.md`.

**`AGENTS.md`** — адаптированная копия проектного `AGENTS.md` pg: удалены правила модулей вне скоупа (PgWorker, AdminPanel, Kafka, S3, Valkey, dev-стенд pg, roadmap), сохранены общие правила (докер-only, локальный registry, динамические порты тестов, изоляция и самоочистка, отсутствие скипов, бюджеты, P/Invoke-запрет) и добавлено обязательное правило телеметрии тестовых прогонов (docker-логи до удаления, `/tmp/datacluster-*`).

## 7. Развёртывание и приёмка

**Артефакты развёртывания**

- `docker/etcdnode/Dockerfile` — базовые образы из локального registry `192.168.0.1:5000` (etcd `v3.5.21`, `dotnet/runtime:11.0`), supervisor, копирование publish-вывода агента (`/opt/etcdnode/DataCluster.EtcdNode.App`); образ `datacluster/etcdnode:dev`, локальный (в registry не кладётся).
- `deploy/etcd/docker-compose.yml` — сервис seed-узла `etcd-seed`: образ `datacluster/etcdnode:dev`, `env_file: etcd.env`, внешняя сеть контура `${DC_CONTOUR_NETWORK}`, `DATA_DIR` → `/etcd-data`, том `etcd-seed-snapshots`, `docker.sock`, `TLS_DIR` → `/tls:ro`, `host.docker.internal:host-gateway`, healthcheck `etcdctl endpoint health`.
- `deploy/etcd/etcd.env.example` — seed identity, `ETCD_ARGS` с `--initial-cluster-token=datacluster-controlplane-2026`, mTLS-переменные, docker-транспорт Plain, образ `datacluster/etcdnode:dev`; диапазон портов managed-узлов выбирается на рантайме свободным окном (вне 30100–30999 тестов и 18100–18199 pg-стенда) и записывается в `etcd.env`, `DATA_DIR=./data/etcd-seed-<guid>`, `TLS_DIR=./tls`.
- **Динамические артефакты прогона:** имя сети контура `datacluster-contour-<guid>`, каталог данных `DATA_DIR`, имя compose-проекта (`docker compose -p datacluster-<guid>`) и диапазон портов managed-узлов привязаны к идентификатору прогона и генерируются при развёртывании; сеть создаётся до подъёма seed и удаляется при гашении.
- **Фиксированные имена — только прод-канон:** `etcd-seed`, `etcd-node-<k>`, том `etcd-seed-snapshots` (seed останавливает себя по имени, peer-URL managed-узлов — `etcd-node-<k>:2380`). В тестах — уникальные имена прогона (сеть/тома с GUID, контейнеры Testcontainers). Контейнеры `etcd-seed`/`etcd-node-<k>` создаются и тестами, и стендом — это канонические имена компонента, их наличие само по себе не ошибка; изоляция тестов обеспечивается guid-сетью/томами и зачисткой серии.
- `deploy/tls/gen.sh` — идемпотентный TLS-пакет: CA `datacluster-install-ca`; серверный серт с SAN `etcdnode`, `etcd-seed`, `etcd-node-1..7`, `localhost`, `host.docker.internal`, `127.0.0.1`; клиентский серт `seed` (clientAuth) для API. Секреты и `etcd.env` в git не попадают.

**Приёмка (все проверки — на свежем Release)**

1. Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo`.
2. Юнит-тесты (`--no-build`): `DataCluster.EtcdNode.UnitTests` и `DataCluster.Shared.*.UnitTests` — только Passed/Failed, без скипов.
3. Подготовка статики: `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release`.
4. Интеграционные тесты (`--no-build`): `DataCluster.EtcdNode.IntegrationTests` — только Passed/Failed; после серии проверить, что не осталось контейнеров/сетей/томов с тегами прогонов.
5. Развёртывание: `bash deploy/tls/gen.sh`; сгенерировать `GUID`; создать сеть `datacluster-contour-<guid>`; выбрать свободное окно портов; `cp deploy/etcd/etcd.env.example deploy/etcd/etcd.env` и заполнить `DC_CONTOUR_NETWORK=datacluster-contour-<guid>`, `DATA_DIR=./data/etcd-seed-<guid>`, диапазон портов, TLS_PEM; `cd deploy/etcd && docker compose -p datacluster-<guid> --env-file etcd.env up -d`; дождаться healthy seed.
6. Проверки: `etcdctl endpoint health` в seed; `GET /healthz` и `GET /api/config` по mTLS из контейнера-клиента в сети контура (хост-публикация API не вводится, клиент — `curlimages/curl` с `seed`-сертом); `PUT /api/etcd/config {"nodes":3}`; дождаться создания `etcd-node-1..3` (learner → promote), все `RUNNING`, member-список = 3 voting + seed; затем seed передаёт лидерство etcd (если он лидер), выводится из состава и останавливает свой контейнер; после вывода — 3 узла, контур здоров, `/healthz` managed-узлов доступен.
7. Гашение: удалить managed-контейнеры `etcd-node-1..3` и их тома, seed-контейнер и его том, `docker compose -p datacluster-<guid> down`, сеть `datacluster-contour-<guid>`, каталог `DATA_DIR`, сгенерированные `etcd.env`/TLS; проверить отсутствие остатков (`docker ps -a`, `docker network ls`, `docker volume ls` по именам прогона).

## 8. Этапы и параллельность

**Этап 1 — каркас и перенос кода (фундамент).** Структура репозитория (`DataCluster.slnx`, `Directory.*.props`, `NuGet.Config`, `.gitignore`), перенос `DataCluster.EtcdNode.App/Core` и `DataCluster.Shared.*`, переименования по разделу 4. Результат — собираемое решение (Release) без тестов и развёртывания.

**Этап 2 — тесты и статика.** Перенос юнит-тестов (`DataCluster.EtcdNode.UnitTests`, `DataCluster.Shared.*.UnitTests`) и интеграционных тестов, проект `DataCluster.E2ePrepare` (урезанный), сборка образа `datacluster/etcdnode:dev`, прогон всех тестов на свежем Release, зачистка остатков.

**Этап 3 — развёртывание, документация и приёмка.** Docker-артефакты, `deploy/etcd`, `deploy/tls/gen.sh`, `arch/etcdnode/**`, `arch/README.md`, `README.md`, полный приёмочный сценарий раздела 7 (seed → 3 managed → вывод seed → гашение).

**Граф зависимостей:** 1 → 2 → 3. Тесты требуют собираемого кода; приёмка требует зелёных тестов и готового образа.

**Параллельность:** не применяется. Работа — одна цепочка: этапы 2 и 3 используют один и тот же образ и общий приёмочный прогон, параллельные треки дали бы гонку за образ и дублирование приёмки. Треков нет.
