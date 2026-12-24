# Этап 1 — каркас репозитория и перенос кода: план

Дата: 2026-12-17. Ветка: `feat-datacluster-etcdnode`.
Спека: `docs/superpowers/2026-12-17-datacluster-etcdnode/spec.md` (разделы 2–4, 8).
Источник копирования: `/Users/demakaev/ZCodeProject/pg` (только чтение).
Рабочая папка: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-etcdnode`.

## 0. Цель, границы и критерий приёмки

Цель этапа — получить собираемое Release-решение DataCluster из перенесённых
`EtcdNode.App/Core` и `Shared.*` без изменения логики: только имена,
пространства имён, пути, ссылки на документы и тексты.

Входит: структура репозитория (`src/DataCluster.slnx`,
`src/Directory.Build.props`, `src/Directory.Packages.props`,
`src/NuGet.Config`, `.gitignore`), перенос семи проектов и переименования
по спеке.

Не входит: тесты, `DataCluster.E2ePrepare`, `docker/etcdnode`,
`deploy/**`, `arch/**`, `README.md`, `AGENTS.md`.

Критерий приёмки — ровно одна команда, зелёная на свежем Release:

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
```

## 1. Чек-лист

- [ ] Скопировать 7 каталогов проектов без `bin/`/`obj/`.
- [ ] Переименовать каталоги и файлы `.csproj` по таблице спеки.
- [ ] Заменить пространства имён и `using` (`EtcdNode.*`, `Shared.*`).
- [ ] Поправить `ProjectReference`, глобальные `Using`, `InternalsVisibleTo`.
- [ ] Переписать ссылки `arch/**` по правилам спеки.
- [ ] Заменить тексты/сообщения (`PgWorker`, `pgworker`, образ, CA, TLS-env).
- [ ] Создать `src/Directory.Build.props`, `src/Directory.Packages.props`,
      `src/NuGet.Config`, `src/DataCluster.slnx`, `.gitignore`.
- [ ] Прогнать проверки grep/diff и сборку Release.
- [ ] Зафиксировать итог и непроверенное.

## 2. Исходные данные из pg (факты)

Проверено в `/Users/demakaev/ZCodeProject/pg` на HEAD `592704e1`
(`merge: EtcdWorker и EtcdNode объединены в один контейнер etcdNode`).
Каталоги копирования не содержат untracked-файлов; локально в них есть
`bin/`/`obj/` — при копировании исключаются.

Состав источников (tracked-файлы, без `bin/`/`obj/`):

| Каталог pg | Файлов | Из них `.cs` | Новый каталог |
|---|---:|---:|---|
| `src/EtcdNode.App` | 21 | 19 | `src/DataCluster.EtcdNode.App` |
| `src/EtcdNode.Core` | 31 | 30 | `src/DataCluster.EtcdNode.Core` |
| `src/Shared.Core` | 31 | 30 | `src/DataCluster.Shared.Core` |
| `src/Shared.Docker` | 8 | 7 | `src/DataCluster.Shared.Docker` |
| `src/Shared.Etcd` | 13 | 12 | `src/DataCluster.Shared.Etcd` |
| `src/Shared.Metrics` | 4 | 3 | `src/DataCluster.Shared.Metrics` |
| `src/Shared.Tls` | 5 | 4 | `src/DataCluster.Shared.Tls` |
| **Итого** | **113** | **105** | |

Ещё один файл — `src/EtcdNode.App/appsettings.json` (содержимое не меняется).

Корневые пространства имён в исходниках:

`EtcdNode.App`, `EtcdNode.App.Api`, `EtcdNode.App.Api.Operations`,
`EtcdNode.App.HealthChecks`, `EtcdNode.App.Loops`, `EtcdNode.Core`,
`EtcdNode.Core.Docker.Drivers`, `EtcdNode.Core.Etcd`,
`EtcdNode.Core.Membership`, `EtcdNode.Core.Provisioning`,
`EtcdNode.Core.Provisioning.Processes`, `Shared.Core`, `Shared.Core.CQRS`,
`Shared.Core.Contexts`, `Shared.Core.DI`, `Shared.Core.HealthChecks`,
`Shared.Core.Hosting`, `Shared.Core.Planning`, `Shared.Core.Traces`,
`Shared.Core.Writing`, `Shared.Docker`, `Shared.Etcd.Client`,
`Shared.Etcd.Coordination`, `Shared.Etcd.Maintenance`, `Shared.Metrics`,
`Shared.Metrics.Worker`, `Shared.Tls`.

Граф `ProjectReference`:

- `EtcdNode.App` → `EtcdNode.Core`, `Shared.Docker`, `Shared.Metrics`, `Shared.Tls`;
- `EtcdNode.Core` → `Shared.Core`, `Shared.Etcd`, `Shared.Docker`, `Shared.Tls`;
- `Shared.Docker` → `Shared.Core`, `Shared.Tls`;
- `Shared.Etcd` → `Shared.Core`;
- `Shared.Metrics`, `Shared.Tls` — без ссылок.

Глобальные `Using` в `.csproj` (8 строк):

- `EtcdNode.App`: `Shared.Core`, `Shared.Docker`, `Shared.Core.Writing`,
  `Shared.Etcd.Maintenance`, `Shared.Etcd.Coordination`;
- `EtcdNode.Core`: `Shared.Core`, `Shared.Docker`, `Shared.Etcd.Coordination`.

`InternalsVisibleTo` (10 строк, из них 2 — на не переносимые сборки):

- `EtcdNode.App` → `EtcdNode.UnitTests`, `EtcdNode.IntegrationTests`;
- `EtcdNode.Core` → `EtcdNode.UnitTests`, `EtcdNode.IntegrationTests`;
- `Shared.Core` → `Shared.Core.UnitTests`;
- `Shared.Docker` → `Shared.Docker.UnitTests`, `PgWorker.IntegrationTests` (удалить);
- `Shared.Etcd` → `PgWorker.UnitTests` (удалить), `Shared.Etcd.UnitTests`;
- `Shared.Metrics` → `Shared.Metrics.UnitTests`.

`PackageReference` переносимых проектов (только эти имена должны быть в
`Directory.Packages.props`): `AWSSDK.S3`, `Microsoft.Extensions.Configuration.Abstractions`,
`Microsoft.Extensions.DependencyInjection.Abstractions`,
`Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions`,
`Microsoft.Extensions.Hosting.Abstractions`,
`Microsoft.Extensions.Options.ConfigurationExtensions`, `Microsoft.Extensions.Http`,
`Microsoft.Extensions.Logging.Abstractions`, `OpenTelemetry.Exporter.Prometheus.AspNetCore`,
`OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`,
`OpenTelemetry.Instrumentation.Runtime`, `Polly`, `SSH.NET`. Пакеты тестов
(`FluentAssertions`, `Microsoft.AspNetCore.Mvc.Testing`,
`Microsoft.Extensions.Configuration`, `Microsoft.Extensions.DependencyInjection`,
`Microsoft.NET.Test.Sdk`, `Testcontainers`, `coverlet.collector`,
`xunit.runner.visualstudio`, `xunit.v3`) в этапе 1 не используются, но
версии включены в props по разделу 3 спеки — они понадобятся этапу 2;
на сборку этапа 1 не влияют.

Ссылки `arch/**` в переносимом коде: 224 вхождения. Из них:

- 89 — уже на `arch/etcdnode/**` (не меняются);
- 44 — на `arch/pgworker/**` (переписываются по таблице ниже);
- 91 — на документы вне скоупа (снимаются, текст остаётся).

`arch/pgworker/**` встречается так:

| Ссылка в pg | Замена |
|---|---|
| `arch/pgworker/00-etcd-contract.md` | `arch/etcdnode/00-etcd-contract.md` |
| `arch/pgworker/01-placement.md` | `arch/etcdnode/04-placement.md` |
| `arch/pgworker/07-api.md` | `arch/etcdnode/07-api.md` |
| `arch/pgworker/08-operability.md` | `arch/etcdnode/08-operability.md` |
| `arch/pgworker/processes/c-node-supervisor.md` | `arch/etcdnode/processes/b-node-supervisor.md` |
| `arch/pgworker/processes/i-secret-rotator.md` | ссылка снимается (в `arch/etcdnode/processes` аналога нет) |

Текстовые вхождения в переносимом коде: `PgWorker` — 15, `pgworker` — 69,
`PGW_` — 5. Идентификаторы, которые обязаны остаться без изменений:
имена метрик `pgworker_backup_*` / `pgworker_ha_*` (10 имён) и ключ
`/pgworker/backups/orphan-journal` в комментарии `Shared.Metrics`; они
защищаются от общей замены.

## 3. Создаваемые и меняемые файлы и каталоги

### 3.1. Новые файлы (5)

| Файл | Содержание |
|---|---|
| `.gitignore` | `bin/`, `obj/`, `artifacts/`, `TestResults/`, `.worktrees/`, `.DS_Store`, `deploy/etcd/etcd.env`, `deploy/etcd/data/` |
| `src/Directory.Build.props` | байт-в-байт из `pg/src/Directory.Build.props`: `LangVersion=latest`, `TargetFramework=net11.0`, `ImplicitUsings=enable`, `Nullable=enable`, `TreatWarningsAsErrors=true`, `IsPackable=false` |
| `src/NuGet.Config` | байт-в-байт из `pg/src/NuGet.Config`: `nuget.org` + `packageSourceMapping` на `*` |
| `src/Directory.Packages.props` | `ManagePackageVersionsCentrally=true`, `EnablePackageVersionOverride=false`, ровно 23 `PackageVersion` из таблицы 3.2 |
| `src/DataCluster.slnx` | папка `/common/`: два `Directory.*.props` + проекты `DataCluster.Shared.Metrics`, `.Core`, `.Etcd`, `.Tls`, `.Docker`; папка `/etcdnode/`: `DataCluster.EtcdNode.Core`, `DataCluster.EtcdNode.App`. Папка `/tests/` на этапе 1 не создаётся (проектов ещё нет) |

### 3.2. `src/Directory.Packages.props` — версии

Версии берутся из `pg/src/Directory.Packages.props` без изменений; пакеты
вне переносимых проектов (Kafka, Npgsql, `Microsoft.Extensions.Hosting`,
`OpenTelemetry`, `Polly.Contrib.WaitAndRetry`, `System.IO.Hashing`,
`xunit.v3.extensibility.core`) не включаются.

| Версия | Пакеты |
|---|---|
| 3.7.511.8 | `AWSSDK.S3` |
| 11.0.0 | `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.Extensions.Configuration`, `Microsoft.Extensions.Configuration.Abstractions`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions`, `Microsoft.Extensions.Hosting.Abstractions`, `Microsoft.Extensions.Http`, `Microsoft.Extensions.Logging.Abstractions` |
| 11.0.0 | `Microsoft.Extensions.Options.ConfigurationExtensions` |
| 10.0.1 | `coverlet.collector` |
| 18.6.0 | `Microsoft.NET.Test.Sdk` |
| 7.2.1 | `FluentAssertions` |
| 1.16.0-beta.1 | `OpenTelemetry.Exporter.Prometheus.AspNetCore` |
| 1.16.0 | `OpenTelemetry.Extensions.Hosting` |
| 1.15.2 | `OpenTelemetry.Instrumentation.AspNetCore` |
| 1.15.1 | `OpenTelemetry.Instrumentation.Runtime` |
| 8.7.0 | `Polly` |
| 2026.0.0 | `SSH.NET` |
| 4.14.0 | `Testcontainers` |
| 3.1.5 | `xunit.runner.visualstudio` |
| 3.2.2 | `xunit.v3` |

### 3.3. Копируемые каталоги (7)

| Источник (pg, только чтение) | Создаваемый каталог |
|---|---|
| `src/EtcdNode.App` | `src/DataCluster.EtcdNode.App` |
| `src/EtcdNode.Core` | `src/DataCluster.EtcdNode.Core` |
| `src/Shared.Core` | `src/DataCluster.Shared.Core` |
| `src/Shared.Docker` | `src/DataCluster.Shared.Docker` |
| `src/Shared.Etcd` | `src/DataCluster.Shared.Etcd` |
| `src/Shared.Metrics` | `src/DataCluster.Shared.Metrics` |
| `src/Shared.Tls` | `src/DataCluster.Shared.Tls` |

Набор файлов каждого каталога — ровно tracked-файлы `git ls-files` этого
каталога в `pg` на HEAD `592704e1` (состав и количество — в разделе 2);
`bin/`/`obj/` и любые untracked-файлы не копируются. `appsettings.json`
копируется без изменения содержимого.

### 3.4. Файлы с правками сверх механической замены пространств имён

Механическая замена `EtcdNode.*`/`Shared.*` выполняется по всем `.cs` и
`.csproj`; дополнительно меняются только перечисленные ниже файлы.

**Проектные файлы (7)** — переименование и содержимое:

- `src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj`;
- `src/DataCluster.EtcdNode.Core/DataCluster.EtcdNode.Core.csproj`;
- `src/DataCluster.Shared.Core/DataCluster.Shared.Core.csproj`;
- `src/DataCluster.Shared.Docker/DataCluster.Shared.Docker.csproj`;
- `src/DataCluster.Shared.Etcd/DataCluster.Shared.Etcd.csproj`;
- `src/DataCluster.Shared.Metrics/DataCluster.Shared.Metrics.csproj`;
- `src/DataCluster.Shared.Tls/DataCluster.Shared.Tls.csproj`.

В них: имя файла = имя сборки, `ProjectReference`/`<Using Include=...>` —
механически на новые пути/пространства имён, `InternalsVisibleTo` — на новые
имена тестовых сборок, две строки `PgWorker.*` удаляются (раздел 6).

**Ссылки `arch/**` (32 файла, кроме чисто `arch/etcdnode/**`):**

- `EtcdNode.App`: `Api/ApiModule.cs`, `Loops/ReconcileLoop.cs`;
- `EtcdNode.Core`: `BackupCaPem.cs`, `EtcdExportRetention.cs`,
  `EtcdS3NodeBreaker.cs`, `EtcdSnapshotName.cs`, `EtcdSnapshotS3Pool.cs`,
  `S3CaHttpClientFactory.cs`, `SnapshotExporter.cs`,
  `Provisioning/Processes/NodeSupervisor.cs`;
- `Shared.Core`: `CQRS/ICommand.cs`, `EtcdSnapshotBucket.cs`,
  `Writing/ValidationError.cs`;
- `Shared.Docker`: `Engine/DockerEngine.cs`, `Engine/DockerEngineFactory.cs`,
  `Engine/DockerTlsOptions.cs`, `Engine/EndpointScheme.cs`,
  `Engine/IDockerEngine.cs`, `Engine/SshHostConnection.cs`,
  `Engine/SshTunnelOptions.cs`;
- `Shared.Etcd`: `Client/EtcdEndpointFailover.cs`, `Client/IEtcdGateway.cs`,
  `Coordination/ClaimStore.cs`, `Coordination/EtcdPortAllocHealer.cs`,
  `Coordination/EtcdPrefixPollCache.cs`, `Coordination/PortAllocLock.cs`,
  `Coordination/TicketOutcomes.cs`, `Coordination/WorkJournal.cs`;
- `Shared.Metrics`: `MetricsModuleExtensions.cs`, `MetricsOptions.cs`,
  `Worker/WorkerMetricsInstrumentation.cs`;
- `Shared.Tls`: `ClientCertAuthMiddleware.cs`.

Правка: `arch/pgworker/**` — по таблице раздела 2; все прочие `arch/**`
вне `arch/etcdnode/**` (включая `arch/01`, `arch/02`, `arch/metrics`,
`arch/backups`, `arch/synchronization`, `arch/s3worker`, `arch/s3-clusters`,
`arch/kafka-clusters`, `arch/kafkaworker`, `arch/valkey-clusters`,
`arch/valkeyworker`, `arch/pg-clusters`) — ссылка снимается, текст остаётся.

**Текстовые правки по продукту и сборкам pg (8 файлов):**

- `EtcdNode.App/Options.cs` — дефолт образа `pgworker/etcdnode:dev` →
  `datacluster/etcdnode:dev` в двух местах (строки 54 и 139);
- `EtcdNode.Core/EtcdBackupTargetResolver.cs`,
  `EtcdNode.Core/EtcdS3Object.cs`, `EtcdNode.Core/EtcdSnapshotS3.cs`,
  `EtcdNode.Core/BackupCaPem.cs` — упоминания недоступных сборок
  `PgWorker.*` переписываются без имени сборки (раздел 6);
- `Shared.Docker/Engine/SshTunnelOptions.cs` — `PgWorker.App` заменяется на
  фактическую сборку `DataCluster.EtcdNode.App`;
- `Shared.Docker/Engine/IDockerEngine.cs` — «spilo-нод PgWorker»
  переписывается без имени продукта pg (раздел 6);
- `Shared.Docker/Engine/DockerTlsOptions.cs` — `PgWorker.App` убирается,
  текст переписывается без имени сборки («специфика компонента»).

Все 105 `.cs`-файлов проходят механическую замену пространств имён и
`using`; сверх неё правки есть только в перечисленных выше файлах. Ни в
одном файле не меняются логика, сигнатуры, ключи etcd, env-имена и
строковые константы (кроме перечисленных текстов).

### 3.5. Соответствие объёму этапа 1 спеки

| Пункт спеки | Требование этапа 1 | Шаг плана |
|---|---|---|
| §2 «Именование» | переименования проектов, пространств имён, образа, CA | 3.3, 3.4, 4.4, 4.5, 4.7 |
| §3 «Репозиторий/Дерево» | `DataCluster.slnx`, `Directory.*.props`, `NuGet.Config`, `.gitignore` | 3.1, 4.2 |
| §3 «Solution» | папки `/common/`, `/etcdnode/`; `/tests/` — этап 2 | 4.2, раздел 7 |
| §3 «Сборка» | `Directory.Build.props` без изменений; состав `Directory.Packages.props`; `NuGet.Config` | 3.2, 4.2, 4.6.4 |
| §4 «Копирование» | 7 каталогов целиком, без `bin/`/`obj/` | 4.3 |
| §4 «Переименования в коде» | пространства имён/`using`, `ProjectReference`, `InternalsVisibleTo` | 4.4, 4.5, 4.6 |
| §4 «Ссылки на документы» | `arch/pgworker/**` → `arch/etcdnode/**`, снятие вне-скоуповых | 4.7.2 |
| §4 «Текст сообщений» | `PgWorker`/`pgworker`, образ, CA, TLS/SSH-env | 4.7.1, 4.7.3–4.7.6 |
| §4 «Инвариант» | не менять логику, env `ETCDNODE_*`, ключи `/etcd/*`, имена узлов | 5.2, 6.7, раздел 7 |
| §8 «Этап 1» | только каркас и перенос кода; без тестов/docker/deploy/docs | 0, 3.1, раздел 8 |

## 4. Порядок шагов

### 4.1. Подготовка

1. `SRC=/Users/demakaev/ZCodeProject/pg` — источник только для чтения.
2. Проверить источник: `git -C "$SRC" rev-parse HEAD` (ожидается
   `592704e1`); `git -C "$SRC" status --short -- src` — пусто.
3. Рабочий каталог —
   `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-etcdnode`.
   Все команды ниже выполняются из него.

### 4.2. Каркас репозитория

1. Создать `src/`.
2. `cp "$SRC/src/Directory.Build.props" src/Directory.Build.props` и
   `cp "$SRC/src/NuGet.Config" src/NuGet.Config` — байт-в-байт.
3. Записать `.gitignore` по списку 3.1.
4. Записать `src/Directory.Packages.props` по таблице 3.2.
5. Записать `src/DataCluster.slnx`:

   ```xml
   <Solution>
       <Folder Name="/common/">
           <File Path="Directory.Build.props" />
           <File Path="Directory.Packages.props" />
           <Project Path="DataCluster.Shared.Metrics/DataCluster.Shared.Metrics.csproj" />
           <Project Path="DataCluster.Shared.Core/DataCluster.Shared.Core.csproj" />
           <Project Path="DataCluster.Shared.Etcd/DataCluster.Shared.Etcd.csproj" />
           <Project Path="DataCluster.Shared.Tls/DataCluster.Shared.Tls.csproj" />
           <Project Path="DataCluster.Shared.Docker/DataCluster.Shared.Docker.csproj" />
       </Folder>
       <Folder Name="/etcdnode/">
           <Project Path="DataCluster.EtcdNode.Core/DataCluster.EtcdNode.Core.csproj" />
           <Project Path="DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj" />
       </Folder>
   </Solution>
   ```

   Пути в `.slnx` — относительно самого файла (он лежит в `src/`).

### 4.3. Копирование без `bin/`/`obj/`

Копировать только tracked-содержимое через `git archive` (гарантирует
отсутствие `bin/`, `obj/`, untracked-файлов):

```bash
SRC=/Users/demakaev/ZCodeProject/pg
TMP=$(mktemp -d)
for p in EtcdNode.App EtcdNode.Core Shared.Core Shared.Docker Shared.Etcd Shared.Metrics Shared.Tls; do
  git -C "$SRC" archive HEAD "src/$p" | tar -x -C "$TMP"
  mv "$TMP/src/$p" "src/DataCluster.$p"
done
rm -rf "$TMP"
```

Проверить: `find src -type d \( -name bin -o -name obj \)` — пусто.

### 4.4. Переименование проектных файлов

```bash
for p in EtcdNode.App EtcdNode.Core Shared.Core Shared.Docker Shared.Etcd Shared.Metrics Shared.Tls; do
  mv "src/DataCluster.$p/$p.csproj" "src/DataCluster.$p/DataCluster.$p.csproj"
done
```

После этого старых имён `EtcdNode.*`/`Shared.*` в путях быть не должно.

### 4.5. Механическая замена пространств имён и `using`

Замена с lookbehind `(?<![\w.])`, чтобы повторный запуск не давал
`DataCluster.DataCluster.*`, и чтобы не тронуть `EtcdNodeOptions`,
`EtcdNode:*`, `ETCDNODE_*`:

```bash
find src \( -name '*.cs' -o -name '*.csproj' \) -print0 \
  | xargs -0 perl -pi -e 's/(?<![\w.])EtcdNode\./DataCluster.EtcdNode./g; s/(?<![\w.])Shared\./DataCluster.Shared./g'
```

Этой же заменой обновляются `ProjectReference` (и каталог, и имя
`.csproj`), `<Using Include=...>` и `InternalsVisibleTo` на переносимые
тестовые сборки.

### 4.6. Правки `.csproj`

1. Удалить из `DataCluster.Shared.Docker.csproj` строку
   `<InternalsVisibleTo Include="PgWorker.IntegrationTests"/>` и из
   `DataCluster.Shared.Etcd.csproj` — `<InternalsVisibleTo Include="PgWorker.UnitTests"/>`
   (этих сборок в DataCluster нет; переименовывать их нельзя).
2. Проверить, что осталось 8 `InternalsVisibleTo` (состав — раздел 2) и все
   указывают на `DataCluster.*Tests`.
3. Проверить 8 строк `<Using Include=...>` в двух `.csproj`
   (`DataCluster.EtcdNode.App`, `DataCluster.EtcdNode.Core`) — все на
   `DataCluster.Shared.*`.
4. `src/Directory.Packages.props` не расширять: пакет, которого нет в
   таблице 3.2, — ошибка (NU1010), лечится не добавлением строки, а
   разбором, откуда зависимость.

### 4.7. Тексты, образ, CA, TLS-env

1. `PgWorker` → `DataCluster` в комментариях и сообщениях, кроме семи
   файлов, где `PgWorker.*`/`PgWorker.App` — имена недоступных сборок или
   продукта pg; в них текст переписывается без этих имён (раздел 6):
   `EtcdNode.Core/BackupCaPem.cs`,
   `EtcdNode.Core/EtcdBackupTargetResolver.cs`,
   `EtcdNode.Core/EtcdS3Object.cs`, `EtcdNode.Core/EtcdSnapshotS3.cs`,
   `Shared.Docker/Engine/SshTunnelOptions.cs`,
   `Shared.Docker/Engine/IDockerEngine.cs`,
   `Shared.Docker/Engine/DockerTlsOptions.cs`. В `SshTunnelOptions.cs`
   фактическое место env-биндингов — `DataCluster.EtcdNode.App`; в
   `DockerTlsOptions.cs` имя сборки не указывается («специфика компонента»).
2. Ссылки `arch/**` — по разделу 3.4: таблица замен `arch/pgworker/**`
   (00, 01→04, 07, 08; process `c-node-supervisor` → `b-node-supervisor`;
   `i-secret-rotator` — снять), затем снятие ссылок вне скоупа (текст
   сохраняется). После снятия ссылки убрать осиротевшие запятые/скобки,
   не меняя смысл фразы. Шаг выполняется ДО замены
   `pgworker`→`datacluster` (п. 3), чтобы она не превратила
   `arch/pgworker/**` в `arch/datacluster/**`.
3. `pgworker` → `datacluster` с защитой идентификаторов: строки, содержащие
   `pgworker_backup_`, `pgworker_ha_` или `/pgworker/backups`, не трогать;
   строку `pgworker-node / docker-entrypoint.sh` в `DockerEngine.cs`
   переписать без имени несуществующего образа. К этому шагу пути
   `arch/**` уже не содержат `pgworker` (п. 2).
4. `pgworker/etcdnode:dev` → `datacluster/etcdnode:dev` (две строки
   `Options.cs`; если п. 3 уже заменил префикс — зафиксировать результат).
5. `kfw-install-ca` → `datacluster-install-ca` (комментарий
   `S3CaHttpClientFactory.cs`).
6. `Shared.Docker`: `PGW_DOCKER_TLS_*` → `ETCDNODE_DOCKER_TLS_*`;
   `PGW_DOCKER_SSH_*` → `ETCDNODE_DOCKER_SSH_*`; логические префиксы
   сообщений `PgWorker:Docker:{Tls,Ssh}` (после п. 1 —
   `DataCluster:Docker:*`) → `EtcdNode:Docker:{Tls,Ssh}`. Решение лида —
   раздел 9.

### 4.8. Проверки и сборка

1. Выполнить все grep-проверки раздела 5; любое расхождение с ожиданием —
   стоп и разбор, а не «добавлю исключение».
2. Собрать ровно командой раздела 5 на свежем Release. Полный лог — в
   файл, при падении разбирать по файлу.
3. Сохранить полный diff против `pg` (`diff -ru` по 7 каталогам) и
   просмотреть его целиком: каждый хунк — только имя/путь/текст/ссылка.

## 5. Точные команды проверки

Все команды — из корня worktree
(`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-etcdnode`),
`SRC=/Users/demakaev/ZCodeProject/pg`.

### 5.1. Сборка (критерий приёмки)

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo \
  > /tmp/datacluster-stage1-build.log 2>&1; echo "exit=$?"
```

Ожидается `exit=0`; полный вывод — в `/tmp/datacluster-stage1-build.log`
(читается из файла, не перезапуском).

### 5.2. Остатки старых имён и токенов

```bash
# голых EtcdNode.* нет (DataCluster.EtcdNode.* не считается)
grep -rnE '(^|[^[:alnum:]_.])EtcdNode\.' src --include='*.cs' --include='*.csproj'
# голых Shared.* нет
grep -rnE '(^|[^[:alnum:]_.])Shared\.' src --include='*.cs' --include='*.csproj'
# старых имён файлов нет
find src \( -name 'EtcdNode.*' -o -name 'Shared.*' \) -print
# двойного префикса нет
grep -rn 'DataCluster\.DataCluster' src
# PgWorker нет вовсе
grep -rn 'PgWorker' src
# pgworker — только защищённые литералы и ключ в WorkerMetricsInstrumentation.cs
grep -rn 'pgworker' src
# PGW_ нет
grep -rn 'PGW_' src
# старой ссылки arch/pgworker нет
grep -rn 'arch/pgworker' src
# ссылок вне arch/etcdnode нет
grep -rnoE 'arch/[A-Za-z0-9_.-]+' src | grep -v 'arch/etcdnode'
# bin/obj не принесены
find src -type d \( -name bin -o -name obj \) -print
# ровно 8 InternalsVisibleTo, все на DataCluster.*
grep -rn 'InternalsVisibleTo' src --include='*.csproj'
grep -rn 'InternalsVisibleTo' src --include='*.csproj' | grep -v 'DataCluster\.'
```

Ожидание по порядку строк: пусто, пусто, пусто, пусто, пусто; для
`pgworker` — только строки в
`src/DataCluster.Shared.Metrics/Worker/WorkerMetricsInstrumentation.cs`
(литералы `pgworker_backup_*`/`pgworker_ha_*` и комментарий с ключом
`/pgworker/backups/orphan-journal`); далее пусто, пусто, пусто, пусто;
`grep InternalsVisibleTo` — 8 строк, вторая проверка пуста.

Контроль защищённых идентификаторов (сравнение с источником):

```bash
diff -u "$SRC/src/Shared.Metrics/Worker/WorkerMetricsInstrumentation.cs" \
  src/DataCluster.Shared.Metrics/Worker/WorkerMetricsInstrumentation.cs \
  | grep -E '^[+-].*(pgworker_backup_|pgworker_ha_|/pgworker/backups/orphan-journal)'
```

пусто — значит метрики и ключ не переименованы.

### 5.3. Состав решения и неизменность источника

```bash
grep -c '<Project ' src/DataCluster.slnx          # 7
find src -maxdepth 1 -type d -name 'DataCluster.*' | wc -l   # 7
git -C "$SRC" status --short -- src                # пусто
```

## 6. Рискованные места и способы проверки

1. **Глобальные `Using` в `.csproj` (8 строк).** Пять в
   `DataCluster.EtcdNode.App` (`DataCluster.Shared.Core`, `.Docker`,
   `.Core.Writing`, `.Etcd.Maintenance`, `.Etcd.Coordination`), три в
   `DataCluster.EtcdNode.Core` (`DataCluster.Shared.Core`, `.Docker`,
   `.Etcd.Coordination`). Пропущенная строка даёт CS0246, а при
   `TreatWarningsAsErrors=true` — гарантированный красный билд.
   Проверка: `grep -rn '<Using' src --include='*.csproj'`, ровно 8 строк,
   все с `DataCluster.Shared.`.
2. **`InternalsVisibleTo` на непереносимые тесты.** В источнике 10 строк;
   `Shared.Docker` → `PgWorker.IntegrationTests` и `Shared.Etcd` →
   `PgWorker.UnitTests` удаляются, остаются 8. Механическое
   `PgWorker`→`DataCluster` здесь недопустимо: получится
   `DataCluster.IntegrationTests`, сборка соберётся, но атрибут будет
   врать. Проверка — grep из 5.2 (8 строк, все `DataCluster.*Tests`).
3. **Имена метрик `pgworker_*` (10 имён) в
   `WorkerMetricsInstrumentation.cs`.** Массовая замена `pgworker` →
   `datacluster` молча переименует публичные метрики; сборка этого не
   заметит. Защита: не трогать строки с `pgworker_backup_`, `pgworker_ha_`;
   проверка — `diff` из 5.2 (пусто) плюс `grep -rn 'pgworker' src`
   показывает только этот файл.
4. **Ключ `/pgworker/backups/orphan-journal`** в комментарии
   `Shared.Metrics` — идентификатор чужого etcd-контура в пояснении, не
   переименовывается. Проверка та же, что в п. 3.
5. **Ссылки на документы вне скоупа (91 вхождение).** Снимается только
   ссылка, текст комментария остаётся; нельзя удалять целые фразы или
   превращать ссылку в битую. `arch/pgworker/processes/i-secret-rotator.md`
   аналога в `arch/etcdnode` не имеет — ссылка снимается. Проверка:
   `grep -rnoE 'arch/[A-Za-z0-9_.-]+' src` даёт только
   `arch/etcdnode/**`; выборочно перечитать 32 файла из 3.4.
6. **Тексты про объекты pg, которых в DataCluster нет.**
   `pgworker-node / docker-entrypoint.sh` (`DockerEngine.cs`) и
   `PgWorker.Backups`/`PgWorker.Etcd`/`PgWorker.Core`/`PgWorker.App`
   (7 файлов, включая `BackupCaPem.cs`, `SshTunnelOptions.cs`,
   `IDockerEngine.cs`, `DockerTlsOptions.cs`) после
   механической замены превратятся в несуществующие
   `datacluster-node`/`DataCluster.Backups`/… — переписываются без имён,
   с сохранением смысла («модуль pg вне скоупа»).
7. **`ETCDNODE_*`, `EtcdNode:*`, ключи `/etcd/*`, имена `etcd-seed`/
   `etcd-node-<k>` — инвариант.** Замена `EtcdNode.` выполняется только с
   точкой в lookbehind-шаблоне, поэтому `EtcdNodeOptions`, `EtcdNode:` и
   `ETCDNODE_` не задеваются. Исключение — сообщения `Shared.Docker` о
   TLS/SSH-env (п. 4.7.6). Проверка: `diff -ru` по 7 каталогам и ручной
   просмотр всех строк с `ETCDNODE_`, `etcd-node-`, `etcd-seed`, `/etcd/`;
   изменённых идентификаторов быть не должно, кроме текста сообщений.
8. **Двойной префикс `DataCluster.DataCluster.`** при повторном запуске
   замены. Защита — lookbehind `(?<![\w.])`; проверка — grep из 5.2.
9. **Централизованные версии пакетов.** `EnablePackageVersionOverride=false`:
   отсутствующий в `Directory.Packages.props` пакет валит restore (NU1010),
   лишний — не ошибка, но мусор. Набор — ровно таблица 3.2; `FrameworkReference
   Microsoft.AspNetCore.App` в `Shared.Metrics`/`Shared.Tls` сохраняется
   (иначе NU1510).
10. **Ложная зелень из-за старого `bin/`/`obj/`.** Копирование через
    `git archive` их не переносит; проверка — `find src -type d` из 5.2.
11. **Сборка не из `src/`.** `src/DataCluster.slnx` содержит пути
    относительно `src/`; запуск `dotnet build DataCluster.slnx` из корня
    (если файл положить в корень) — другой сценарий, см. раздел 9.

## 7. Критерии готовности этапа

- `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo`
  завершается `exit=0` (с учётом `TreatWarningsAsErrors=true`), лог сохранён.
- `src/DataCluster.slnx` содержит ровно 7 проектов: 5 `DataCluster.Shared.*`
  в `/common/` и 2 `DataCluster.EtcdNode.*` в `/etcdnode/`.
- Все grep-проверки раздела 5.2 дают ожидаемый результат: ни одного
  `EtcdNode.*`, `Shared.*`, `PgWorker`, `PGW_`, `arch/pgworker`, ни одной
  ссылки `arch/**` вне `arch/etcdnode`, ни одного `bin/`/`obj/`.
- Метрики `pgworker_backup_*`/`pgworker_ha_*` и ключ
  `/pgworker/backups/orphan-journal` совпадают с источником (diff пуст).
- Полный diff против `pg` просмотрен: каждое изменение — только имя,
  пространство имён, путь, ссылка или текст; ни одной изменённой строки
  логики, ключа etcd, env-имени `ETCDNODE_*`, конфиг-секции `EtcdNode:*`,
  имени узла/контейнера.
- Состав файлов: 113 перенесённых tracked-файлов (раздел 2) + 5 новых
  файлов из 3.1; `appsettings.json` побайтово совпадает с источником.
- `pg` не изменён: `git -C "$SRC" status --short -- src` пуст.
- `.gitignore` содержит все восемь записей из 3.1.
- Ничего вне скоупа не создано и не изменено: нет `tests/`, `docker/`,
  `deploy/`, `arch/`, `README.md`, `AGENTS.md`, `DataCluster.E2ePrepare`.

## 8. Что НЕ проверяется на этапе 1

- Тесты: на этапе 1 нет ни одного тестового проекта; `dotnet build`
  ограничивается 7 библиотеками/приложением. Юнит- и интеграционные
  тесты — этап 2.
- Запуск приложения, API, health-checks, работа с etcd/docker/S3: проверок
  поведения нет, только сборка.
- Сборка docker-образа `datacluster/etcdnode:dev`, `docker/etcdnode/*`,
  `supervisord.conf`, `entrypoint.sh` и имя исполняемого файла в них —
  этап 3.
- `DataCluster.E2ePrepare`, `artifacts/e2e/**` и подготовка статики.
- `deploy/etcd/**`, `deploy/tls/gen.sh`, генерация TLS и подъём seed.
- Документация: `arch/etcdnode/**`, `arch/README.md`, `README.md`,
  `AGENTS.md`.
- Корректность формулировок переписанных комментариев сверх инварианта
  «только имена/тексты/пути»: смысловая вычитка — на ревью, автоматической
  проверки нет.
- CI, внешние registry/NuGet-зеркала, воспроизводимость сборки на другой
  машине.

## 9. Расхождения спеки и открытые вопросы

Открытых вопросов нет: ниже — зафиксированные решения лида, которым
следует план.

1. **Solution — `src/DataCluster.slnx`.** Решение лида: solution лежит в
   `src/`, рядом с `Directory.*.props` и проектами; все команды сборки и
   проверок используют этот путь. Дерево спеки (раздел 3) требует правки:
   корневой `DataCluster.slnx` из него убирается.
2. **Сообщения `Shared.Docker` — фактические имена компонента.** Решение
   лида: `PGW_DOCKER_TLS_*` → `ETCDNODE_DOCKER_TLS_*`,
   `PGW_DOCKER_SSH_*` → `ETCDNODE_DOCKER_SSH_*`, логические префиксы
   `PgWorker:Docker:{Tls,Ssh}` → `EtcdNode:Docker:{Tls,Ssh}`. Спека
   (раздел 4) прямо называет только TLS-часть — при правке спеки дополнить
   её SSH-именами и конфиг-префиксом.
