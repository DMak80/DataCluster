# Этап 7 — Политика контейнеров и сертификат: план

Ветка задачи: `feat-etcd-gateway`.
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
План этапа 5 (образец формата и глубины): [`../stage-5/plan.md`](../stage-5/plan.md).
Этап: 7 — «Политика контейнеров и сертификат» (код агента EtcdNode, e-services).
Зависимость: этап 3 [→ 3] — принят; базовый коммит этапа 7 — `b81e26c`
(HEAD ветки на начало этапа 7; проверено: `git status` — только чужой
untracked `src/.idea/` и планы этапов 6/7, HEAD
`b81e26ca1e0b9bd0d23bfedbf8c285e5399d9a4b`, ветка `feat-etcd-gateway`).
Статус: план на ревью.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Исходное состояние и расхождения](#2-исходное-состояние-и-расхождения)
3. [Контрактные решения плана](#3-контрактные-решения-плана)
4. [Карта «спека → задачи»](#4-карта-спека--задачи)
5. [Задачи](#5-задачи)
6. [Проверки (гейты)](#6-проверки-гейты)
7. [Риски и непроверенное](#7-риски-и-непроверенное)
8. [Открытые вопросы](#8-открытые-вопросы)
9. [Передача этапам 8–13 и пересечения с этапом 6](#9-передача-этапам-813-и-пересечения-с-этапом-6)

## 1. Цель и границы этапа

### 1.1. Цель

Кодовый этап ядрового трека: реализовать формулировку спеки §7 «Этап 7» —
«**Политика контейнеров и сертификат.** Отсутствие docker-политики
перезапуска у контейнеров EtcdNode; передача клиентского сертификата панели
через env при создании контейнера (e-services). [→ 3]», раскрытую в спеке
§3.5, §4.2, §5.2, §6.2 и каноне:
`arch/etcdnode/00-etcd-contract.md` §1, §2, §6–§7,
`arch/etcdnode/01-agent.md` §1–§3,
`arch/etcdnode/06-node-supervision.md` §5,
`arch/etcdnode/07-api.md` §3,
`arch/etcdnode/09-api-sections.md` §3,
`arch/etcdnode/processes/e-services.md` §3–§5,
`arch/etcdnode/processes/f-api-tls.md` §4–§6,
`arch/adminpanel/01-architecture.md` §4–§6, §8,
`arch/adminpanel/02-etcd-contract.md` §1–§2,
`arch/startup-panel/03-startup-process.md` (env `ETCDNODE_ADMINPANEL__*` seed'а).

Что именно входит в этап 7:

1. **Канон до кода (задача 0).** Уточнить/исправить канон до любых правок
   `src/**`:
   - устранить противоречие `arch/etcdnode/01-agent.md` §2 («клиентские серты
     сервисов агент не читает») с `00` §1, `07` §3, `e-services.md` §3/§5,
     `arch/adminpanel/01-architecture.md` §8 и `f-api-tls.md`: клиентские
     серты сервисов читают **только лидерские процессы EtcdNode** — `f-api-tls`
     (проверка/выпуск/перевыпуск) и `e-services` (инжект в env контейнера);
     не-лидеры их не читают; API-обработчик секции `admin-panel` читает ключи
     для redaction (09 §5); свой внутренний серт `clients/etcdnode` читает
     каждый агент;
   - зафиксировать точные имена env, инжектируемых лидером:
     `ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`,
     `ADMINPANEL_API__TLS__CLIENT_CA_PEM` (для `adminpanel` — канон
     `arch/adminpanel/01-architecture.md` §8; для будущего сервиса
     `<name>` с `api-client=true` — правило
     `<NAME>_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`, где `<NAME>` — имя
     сервиса в верхнем регистре, `-` → `_`);
   - зафиксировать доставку значений `/settings/adminpanel/**` в env панели
     (решение лида от 2026-12-24): канон `00` §7 и `adminpanel/01` §4–§5, §8
     требуют доставку через env контейнера; спека §5.2 прямо называет через env
     только клиентский сертификат и ключ панели, а §4.5 и `adminpanel/02` §2
     оставляют `/settings/adminpanel/**` в списке ключей, читаемых панелью
     через `POST /api/admin-panel/keys`; по решению лида этап 7 следует канону
     (`00` §7, `adminpanel/01` §4–§5, §8): этап 7 инжектирует и хэш пароля, и
     TLS-серт/ключ панели; единственный производитель env панели — лидер
     EtcdNode (e-services). Имена env приняты по существующей конвенции
     `AdminPanelEnvironmentSource` (`ADMINPANEL_<NAME__...>` →
     `AdminPanel:<Name>:...`, `AdminPanelEnvironmentSource.cs:7–14,48–52`):
     префикс `ADMINPANEL_` + секция `AUTH__`/`TLS__`:
     `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
     `ADMINPANEL_TLS__KEY`; задача 0 фиксирует их в каноне, открытого вопроса
     нет;
   - уточнить в `e-services.md` §3–§5 поведение при отсутствии/битом ключе,
     инжект при create/replace, правило сверки инжектированных env (не дрифт
     по декларации; несовпадение актуального инжектированного значения с
     фактическим env — повод пересоздания с причиной `injected-env`, чтобы
     серт/настройки, появившиеся на следующем тике, применились, а
     совпадающий инжект не вызывал зацикленного пересоздания).
2. **Отсутствие docker-политики перезапуска у ВСЕХ контейнеров EtcdNode
   (managed Plain/Swarm и seed), кроме управляемых сервисов.** Решение лида
   от 2026-12-24: этап 7 покрывает и seed (`SeedSpecBuilder` StartupPanel и
   `deploy/etcd/docker-compose.yml`). `PlainEtcdNodeDriver.EnsureNodeAsync`
   сейчас передаёт
   `RestartPolicy: "unless-stopped"` (`EtcdNodeDriver.cs:129`); при этом
   `DockerEngine.BuildContainerBody` (`DockerEngine.cs:1013`) трактует `null`
   как `unless-stopped`, поэтому нужно явно `"no"` (Docker-политика
   «не перезапускать»; `ContainerSpecTests.BuildContainerBody_HelperSpec_NoRestart`
   уже фиксирует семантику `"no"`). Swarm-шаблон `ServiceSpec.Template` не
   задаёт `RestartPolicy` (`EtcdNodeDriver.cs:317–328`), а
   `DockerEngine.BuildServiceBody` (`DockerEngine.cs:1093–1192`) вообще не
   сериализует `RestartPolicy` — код Swarm не меняется, тест фиксирует
   отсутствие политики в шаблоне. Управляемые сервисы (`adminpanel`)
   сохраняют `RestartPolicy: "unless-stopped"` (`ManagedServiceProcess.cs`,
   текстовый якорь `RestartPolicy: "unless-stopped"`; на базе — строка 162,
   `AdminPanelSpecBuilder.cs:30`), это проверяется тестами. Seed-контейнер
   создаётся `SeedSpecBuilder.BuildSpec` (StartupPanel) — оба `BuildSpec`
   получают `RestartPolicy: "no"`, добавляется юнит-тест StartupPanel;
   `deploy/etcd/docker-compose.yml:25` (`restart: unless-stopped` у
   `etcd-seed`) — строка `restart` удаляется. External-контейнеры создаются
   поставкой/оператором/тестами без docker restart-политики (Testcontainers по
   умолчанию; `SingleLeaderTests.cs:156–157` уже проверяет `""`/`"no"`).
3. **Инжект клиентского серта (cert/key) и CA, а также настроек панели, в env
   контейнера сервиса `api-client=true` в e-services** при create/replace:
   - лидер читает из etcd через `IEtcdGateway` с кредами (тот же singleton с
     `EtcdCredentialStore`, `Program.cs:104–108`) `/workers/api_tls/clients/<name>`
     (`cert_pem`, `key_pem`) и `client_ca_pem` ключа
     `/workers/api_tls/etcdnode`;
   - для `adminpanel` дополнительно читает `/settings/adminpanel/auth/passwordHash`,
     `/settings/adminpanel/tls/cert`, `/settings/adminpanel/tls/key`;
   - значения инжектируются в `ContainerSpec.Env` при `create` и `replace`
     (create-start и replace), перекрывая одноимённые `env/<KEY>` декларации;
   - отсутствие/битый ключ/CA/ошибка чтения etcd: лог без значений (имя
     сервиса, операция, причина), контейнер создаётся/пересоздаётся без
     недоступной части; docker-операция не считается неудачной; повтор чтения
     на следующем тике; когда материал появился/изменился, на следующем тике
     контейнер пересоздаётся с актуальным инжектом (причина `injected-env`);
   - дрифт не считает инжектированные env лишними/декларированными: при
     совпадающих значениях `remove force` не запускается (нет зацикливания);
   - идемпотентность/takeover — решения по факту docker-инспекции и текущему
     etcd-ключу; секреты (cert/key/CA/хэш) не попадают в лог, исключения и
     сообщения об ошибках.
4. **Тесты:**
   - юнит: `EtcdNodeDriverContainerSpecTests` — Plain managed без
     docker-restart-политики (`"no"`), Swarm-шаблон без политики; сохранение
     `"unless-stopped"` у управляемых сервисов (`ManagedServiceProcessTests`
     уже проверяет — остаётся зелёным); StartupPanel `SeedSpecBuilder` — seed
     `RestartPolicy == "no"` (новый юнит-тест StartupPanel, +1);
   - юнит `ManagedServiceProcessTests` с фейковым docker (`FakeServiceDocker`)
     и фейковым etcd (`FakeEtcdGateway`): инжект cert/key/CA, инжект настроек
     `adminpanel` (включая независимый инжект при `api-client=false` и при
     недоступной TLS-тройке), отсутствие клиентского ключа, битый JSON/PEM
     клиентского ключа, отсутствие/битый JSON серверного ключа,
     отсутствие/битый `client_ca_pem`, ошибка чтения etcd, повтор на следующем
     тике, отсутствие утечки секретов в лог, не-`api-client` сервис без
     инжекта;
   - юнит `ServiceDecisionTests`: совпадающий инжект — не дрифт, лишний
     инжектированный env не дрифт, отсутствующий/устаревший инжект — replace
     с причиной `injected-env`, инжект перекрывает одноимённый декларативный
     ключ;
   - живые интеграционные: инжект cert/key/CA в env сервиса `api-client=true`
     (`ManagedServicesLiveTests`, +1 тест) и политика managed-узлов
     (`SingleLeaderTests` — существующий тест дополняется проверкой
     `HostConfig.RestartPolicy.Name` ∈ `{"", "no"}`; у managed-сервиса —
     `"unless-stopped"` в существующем тесте); красная и зелёная фазы задачи 3
     выполняются в её порядке (см. задачу 3).
5. **Гейты** (AGENTS.md, EtcdNode-код): Release-сборка 0/0 → юнит-серии
   `--no-build` → `DataCluster.E2ePrepare` (три образа) → интеграционная серия
   EtcdNode `--no-build`; полные логи в `/tmp/datacluster-stage7-checks/`,
   env-префикс при команде, зачистка, телеметрия, без скипов.

### 1.2. Что НЕ делается (вне этапа 7)

- **Этап 6** — операции `/api/admin-panel/config` (GET/PUT),
  `/api/admin-panel/keys`, `/api/admin-panel/cluster/*` — не входят;
  `ApiModule.cs`, middleware, новые обработчики секции панели не трогаются.
  Пересечение по файлу `Program.cs` (DI-регистрации обоих этапов) — см. §9.
- **Этапы 8–9** — StartupPanel: пароль оператора, временный CA, публикация
  API seed на host loopback, env seed (`ETCDNODE_ADMINPANEL__*` остаются как
  есть) — не входят. В этап 7 входит только restart-политика seed:
  `SeedSpecBuilder.BuildSpec` (`RestartPolicy: "no"`), юнит-тест StartupPanel
  и удаление `restart: unless-stopped` из `deploy/etcd/docker-compose.yml:25`;
  прочий код StartupPanel/deploy не меняется.
- **Этапы 10–11** — AdminPanel: чтение env `ADMINPANEL_API__*` и
  `ADMINPANEL_AUTH__*`/`ADMINPANEL_TLS__*` в коде панели, discovery,
  `/api/admin-panel/*`, удаление etcd-клиента — не входят; этап 7 только
  фиксирует имена env в каноне и инжектирует значения. Код/канон AdminPanel
  меняется только в объёме `arch/adminpanel/{01,02}` задачи 0.
- **Этап 12** — харнесс в роли seed; **этап 13** — интеграционная приёмка
  всех покрытий §6.2 и приёмочный прогон стартовой панели — не входят.
- Не меняются: `Options.cs` (новых бюджеров/таймеров нет), `ApiTlsProcess.cs`
  (выпуск сертов остаётся его функцией; e-services только читает готовый
  ключ), `EtcdNodeProvisioner`/`EtcdNodeSpecBuilder` (env managed-узлов не
  меняется), `Shared.Docker` поведение и его тесты (только комментарий в
  `DockerEngine.cs`, если задача 1 его включает), `ServiceCatalog.cs`
  (декларации/env не меняются), `docker/**`, остальной
  `src/DataCluster.StartupPanel.*/**` (кроме `SeedSpecBuilder.cs` и нового
  юнит-теста), `src/DataCluster.AdminPanel.*/**`,
  `src/DataCluster.EtcdNode.App/Api/**`.
- Не вводятся: новые ключи etcd, новые фоновые циклы, новые численные
  бюджеты/таймауты, новые доменные метрики, P/Invoke, redaction новых полей,
  изменения форматов ключей `/workers/api_tls/**` или `/settings/adminpanel/**`.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Задача 0 выполнена первой: канон обновлён до кода (`arch/etcdnode/01-agent.md`,
   `00-etcd-contract.md`, `processes/e-services.md`, `processes/f-api-tls.md`,
   `arch/adminpanel/01-architecture.md`, `02-etcd-contract.md`); остальной
   канон этапа 7 уже соответствует и не меняется.
2. В коде: `PlainEtcdNodeDriver` создаёт managed-контейнер с
   `RestartPolicy: "no"`; Swarm-шаблон без `RestartPolicy`; `SeedSpecBuilder`
   (оба `BuildSpec`) создаёт seed с `RestartPolicy: "no"`;
   `deploy/etcd/docker-compose.yml` не содержит `restart` у `etcd-seed`;
   управляемые сервисы по-прежнему `"unless-stopped"`; `ManagedServiceProcess` читает
   etcd-материал через `IEtcdGateway` с кредами и инжектирует env при
   create/replace; `ServiceDecision` учитывает актуальные инжектированные
   значения (не считая их лишними/декларированными) и возвращает replace с
   причиной `injected-env` при отсутствии/устаревании; `Program.cs`
   регистрирует `ManagedServiceProcess` с `IEtcdGateway` и `localEndpoints`.
3. Тесты: `DataCluster.EtcdNode.UnitTests` — 511 passed / 0 failed / 0
   skipped (база после этапа 6 — 491: +1 `EtcdNodeDriverContainerSpecTests`,
   +14 `ManagedServiceProcessTests`, +5 `ServiceDecisionTests`);
   `DataCluster.EtcdNode.IntegrationTests` — 93 passed / 0 failed / 0 skipped
   (база после этапа 6 — 92: +1 живой тест `ManagedServicesLiveTests`; существующие тесты
   `ManagedServicesLiveTests.Leader_CreatesAndStartsService` и
   `SingleLeaderTests.OneLeaderAgent_...` дополнены проверками без изменения
   счётчика); `DataCluster.StartupPanel.UnitTests` — 111 passed / 0 failed / 0
   skipped (база 110: +1 `SeedSpecBuilderTests`); остальные юнит-серии без
   изменений счётчиков (Shared.Etcd 126, Shared.Core 70, Shared.Docker 82,
   Shared.Metrics 28, AdminPanel 96).
4. Гейт EtcdNode-кода пройден на свежем Release: Release-сборка
   (`dotnet build src/DataCluster.slnx -c Release`) — 0 ошибок / 0
   предупреждений (`TreatWarningsAsErrors`) → юнит-серии `--no-build` →
   `DataCluster.E2ePrepare` (три образа) → интеграционная серия EtcdNode
   `--no-build` — отдельными командами, env-префикс при команде, полные
   логи в файлы, зачистка и телеметрия, скипов нет.
5. Границы диффа: ровно пути §6 п.1 (22 пути `arch/`, `src/`, `deploy/` +
   план/отчёт ревью); остальной `StartupPanel.*` (кроме `SeedSpecBuilder.cs`
   и нового `SeedSpecBuilderTests.cs`), `AdminPanel.*`, `docker/**`,
   `Options.cs`, `ApiTlsProcess.cs`, `Api/**`, `Shared.Docker` тесты не
   меняются.
6. Ревью плана принято до правок; после правок — ревью diff; любая правка
   после апрува аннулирует его.

## 2. Исходное состояние и расхождения

### 2.1. Что уже есть в коде (вход этапа 7, HEAD `b81e26c`)

**Политика перезапуска:**

- `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`:
  - `PlainEtcdNodeDriver.EnsureNodeAsync` строки 78–141: `ContainerSpec`
    создаётся строками 118–132; `RestartPolicy: "unless-stopped"` — строка
    129; `Binds: ["/var/run/docker.sock:/var/run/docker.sock"]` — строка 132;
    публикаций нет (строка 120), тома данных/слепков — строки 111–128.
  - `SwarmEtcdNodeDriver.EnsureNodeAsync` строки 291–338: `ContainerSpec`
    шаблон строки 317–328 **без** `RestartPolicy` (параметр по умолчанию
    `null`); `ServiceSpec` строки 329–332.
- `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`: `ContainerSpec`
  строки 168–183, `string? RestartPolicy = null` — строка 182;
  `ServiceSpec(string Name, ContainerSpec Template, string NodeConstraint)` —
  строка 153.
- `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`:
  - `BuildContainerBody` строки 1005–1091: `HostConfig.RestartPolicy` —
    строка 1013: `new { Name = spec.RestartPolicy ?? "unless-stopped" }`;
    комментарий строк 1009–1012: «узлы — unless-stopped… ephemeral-джобы
    бэкапов — "no"». То есть `null` **не** снимает политику, а даёт
    `unless-stopped`; явное `"no"` даёт `{"Name":"no"}` (Docker трактует как
    «не перезапускать»).
  - `BuildServiceBody` строки 1093–1192: `HostConfig`/`RestartPolicy` в теле
    сервиса отсутствуют (Swarm-шаблон политику не передаёт).
- `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs`:
  `Spec` строки 154–162: `RestartPolicy: "unless-stopped"` — строка 162
  (управляемые сервисы, в т.ч. `adminpanel`, политику сохраняют).
- `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs`:
  `BuildSpec` строки 123–143 и 146–163 не передают `RestartPolicy` → `null` →
  `DockerEngine` ставит `unless-stopped`. Это **расхождение с §3.5/06 §5 для
  seed**; по решению лида от 2026-12-24 исправляется в этапе 7 (задача 1):
  оба `BuildSpec` получают `RestartPolicy: "no"`, добавляется юнит-тест
  StartupPanel.
- `deploy/etcd/docker-compose.yml:25`: `restart: unless-stopped` у сервиса
  `etcd-seed` — тоже расхождение для seed-поставки; по решению лида
  исправляется в этапе 7 (задача 1): строка `restart` удаляется.
- `src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs:30`:
  `RestartPolicy: "unless-stopped"` для ремонта `adminpanel` — корректно, не
  меняется.
- Тесты: `EtcdNodeDriverContainerSpecTests.cs` (2 факта: Plain строки 87–101,
  Swarm строки 103–118) проверяют отсутствие портов/extra_hosts, политику не
  проверяют; `ManagedServiceProcessTests.cs:48` уже проверяет
  `spec.RestartPolicy.Should().Be("unless-stopped")` у сервиса;
  `SingleLeaderTests.cs:156–157` проверяет у external-узла политику
  `""`/`"no"` (контейнеры тестового стенда создаются Testcontainers без
  restart-политики); `SingleLeaderTests.cs:65–77` у managed-узлов проверяет
  только отсутствие host-портов.

**e-services и клиентский серт:**

- `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` (163
  строки):
  - конструктор строки 19–24: `IManagedServiceDocker docker`,
    `Func<ServiceCatalog> services`, `Func<string> network`,
    `Func<string> dockerMode`, `ILogger<ManagedServiceProcess> logger` —
    etcd/gateway не внедрён;
  - `TickAsync` строки 26–64: только Plain, сеть непуста, цикл по
    `catalog.Services`, `ProcessServiceAsync`;
  - `ProcessServiceAsync` строки 66–131: `InspectContainerAsync`, при 404
    `ABSENT`, `GetImageIdAsync`, `ServiceDecision.Decide(declaration,
    imageId.Value, actual)` (строка 102), действия `None`/`Start`/
    `CreateStart`/`Replace`; создание/замена вызывают
    `Spec(declaration, networkName)` (строки 112, 123) без инжекта;
  - `Spec` строки 154–162: `Env: declaration.Env`, `NetworkAliases:
    [declaration.Name]`, `RestartPolicy: "unless-stopped"`.
- `src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs` (54 строки):
  `ServiceDecision.Decide(declaration, expectedImageId, actual)` строки 17–53;
  проверяет image-id (28–29), ports (31–38), declared env (40–48); лишний env
  не сравнивается (поэтому инжектированные ключи сами по себе дрейфом не
  являются); про инжектированные env ничего не знает.
- `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs`:
  - `TickAsync` строки 23–72: читает `/workers/api_tls/etcdnode`
    (`EtcdDomainKeys.CertKey`) через `IEtcdGateway` с кредами; при
    отсутствии/битом ключе или отсутствии `client_ca_pem`/
    `client_ca_key_pem` — лог `API TLS issue impossible: …`, `Result.Failed`,
    без записи; при валидном CA выпускает клиентские серты для сервисов
    `api-client=true` (строки 154–216), ключ
    `/workers/api_tls/clients/<name>` (`ApiTlsJson.SerializeClient`, строки
    196–198);
  - лидерский тик `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs:70–90`:
    фазы `api-tls` затем `services` вызываются последовательно; обычный отказ
    `api-tls` накапливается и **не** отменяет фазу `services` (см.
    `LeaderTickTests.MembershipFailure_StillCallsServiceTick`), отмена
    прерывает; значит на первом тике новой декларации `api-client=true`
    `ApiTlsProcess` успевает выпустить серт до `ManagedServiceProcess` в том
    же тике; при отказе выпуска (например, нет `client_ca_key_pem`) e-services
    всё равно создаёт контейнер без серта; на следующем тике `ApiTlsProcess`
    повторит выпуск.
- `src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs`: `ParseClient` строки
  74–101, `ParseServer` строки 27–56, `SerializeServer`/`SerializeClient`
  строки 58–72/103–104; `ApiTlsClientMaterial(CertPem, KeyPem, UpdatedUnix,
  UpdatedBy)` строки 17–21; `ApiTlsServerMaterial(..., ClientCaPem,
  ClientCaKeyPem, ...)` строки 7–13.
- `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs`: `CertKey` нет (в
  `EtcdDomainKeys.cs:13`), `ClientCertKey = "/workers/api_tls/clients/etcdnode"`
  строка 18, `LocalEndpoint = "http://localhost:2379"` строка 19;
  `AdminPanelPasswordHash`/`AdminPanelTlsCert`/`AdminPanelTlsKey` строки
  16–18; `SettingsKeys.AdminPanelPrefix` строка 15.
- `src/DataCluster.EtcdNode.App/Program.cs`:
  - `localEndpoints` строка 33;
  - `IEtcdGateway` singleton с `EtcdCredentialStore` — строки 102–108
    (`AddHttpClient("etcd", timeout 7.5 s)` строки 102–103, `EtcdCredentialStore`
    строка 104, `EtcdGateway` строки 105–108);
  - `ApiTlsProcess` регистрация строки 253–258; `ManagedServiceProcess`
    регистрация строки 259–264 (без `IEtcdGateway`/`localEndpoints`);
    `ReconcileLoop` получает оба — строки 330–331; `LeaderTick` внутри
    `ReconcileLoop.cs` строки 157–168.
- `src/DataCluster.EtcdNode.Core/Etcd/ServiceCatalog.cs`: `ServiceDeclaration`
  строки 12–18 (`ApiClient` строка 18), `ServiceCatalogParser.Parse` строки
  48–82, env `env/<KEY>` строки 144–152, `api-client` строки 154–160.
- `src/DataCluster.EtcdNode.App/SettingsAwareServiceDocker.cs`: адаптер
  `IManagedServiceDocker`; `ManagedServiceDockerAdapter` строки 178–217;
  `SettingsAwareServiceDocker` проксирует `CreateContainerAsync`/другие методы
  (строки 67–84 и т. д.) — менять не нужно.
- `src/DataCluster.EtcdNode.App/Options.cs`:
  - `AdminPanelOptions` строки 31–36 (`AuthPasswordHash`, `TlsCertPem`,
    `TlsKeyPem` — это env **seed'а** `ETCDNODE_ADMINPANEL__*`, строки 202–204,
    273–275; не путать с env панели `ADMINPANEL_*`);
  - `BuildSeedSettings` строки 551–616: пишет `/settings/adminpanel/**` из env
    seed'а (строки 589–594) и декларацию `adminpanel` (строки 596–609, env
    `ADMINPANEL_API__ENDPOINTS__*`); не меняется.
- `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs`: `CertKey =
  "/workers/api_tls/etcdnode"` строка 13; `ClientCertKey` строка 18;
  `LocalEndpoint` строка 19.
- `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs:74–94` — образец
  чтения `/workers/api_tls/etcdnode` через `IEtcdGateway` с перебором
  `endpoints`; `:218–235` — чтение клиентского ключа с `ParseClient`.

**AdminPanel / канон env (только чтение для сверки):**

- `arch/adminpanel/01-architecture.md` §8 строки 98–112: `ADMINPANEL_API__ENDPOINTS__0..N`
  — env из декларации seed; `ADMINPANEL_API__TLS__CLIENT_CERT/CLIENT_KEY`
  (строка 103) и `ADMINPANEL_API__TLS__CLIENT_CA_PEM` (строка 104) —
  инжектирует лидер EtcdNode; в скобках канона остались пометки «вопрос
  8.1»/«вопрос 8.2»; значения `/settings/adminpanel/**` — env-доставка
  (строка 105), имена не названы.
- `arch/adminpanel/01-architecture.md` §4 строки 48–52: источник хэша и
  TLS-сертов панели — env контейнера; §5 строки 62–66: серт и ключ панели
  читаются из env при старте, «имена — вопрос 8.1»; §6 строки 75–87:
  клиентский серт из env, доверие `client_ca_pem` — «источник — вопрос 8.2».
- `arch/adminpanel/02-etcd-contract.md` §1 строки 11–21: клиентский серт из
  env, доверие `client_ca_pem` — «источник — вопрос 8.2»; §2 строки 23–43:
  `/settings/adminpanel/**` — auth/HTTPS, канон `00` §7.
- `arch/etcdnode/00-etcd-contract.md` §1 строки 29–31: `/workers/api_tls/etcdnode`
  — `client_ca_pem` CA клиентских сертов; `/workers/api_tls/clients/<name>` —
  сервис получает `cert_pem`+`key_pem` через env при создании (лидер читает
  из etcd и подставляет; панель — этап 2/7); §7 строки 247–263: значения
  `/settings/adminpanel/**` доставляются панели через env контейнера
  (строки 255–256), имена не названы.
- `arch/etcdnode/processes/e-services.md` §3 строки 41–66: env — значения
  `env/<KEY>` из декларации; клиентский серт доставляется через env при
  создании контейнера (строки 61–65); контейнер создаётся независимо от
  наличия серта. §4 строки 67–80: `ABSENT` — «сначала попытка выпуска
  клиентского серта; затем create → start», отказ выпуска не блокирует
  create/start. §5 строки 82–96: env сравнивается с декларацией; инжект
  серта дрифтом не является (строки 88–93), но не сказано, как применяется
  появившийся позже/перевыпущенный серт (при этом `f-api-tls.md:75–76` говорит
  «перестройка клиентского сервиса происходит по изменению `updated_unix`»).
- `arch/etcdnode/01-agent.md` §2 строки 54–64: «клиентские серты сервисов
  агент не читает» (строка 63) — противоречие с `00` §1, `07` §3,
  `e-services.md` §3/§5, `adminpanel/01` §8 и `f-api-tls.md`.
- `arch/etcdnode/processes/f-api-tls.md` §4 строки 54–76: лидер выпускает
  клиентские серты `api-client=true`; строка 76: «перестройка клиентского
  сервиса происходит по изменению `updated_unix`»; §6 строки 90–99:
  клиентские серты не требуют рестарта агентов, свой серт сервис получает
  через env при создании.
- `arch/etcdnode/07-api.md` §3 строки 137–145: лидер читает из etcd и
  подставляет клиентский серт в env; панель получает свой серт и ключ через
  env; §3 строки 173–184 — потребители. Соответствует цели, не меняется.
- `arch/etcdnode/09-api-sections.md` §3 строки 39–52: таблица клиентских
  сертов; для `adminpanel` — «сам сервис через env (этап 2/7)»; redaction §5
  строки 73–88. Не меняется (ссылка на `e-services.md` §3 достаточна).
- `arch/startup-panel/03-startup-process.md` §3 строки 58–72: env **seed'а**
  `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH`, `ETCDNODE_ADMINPANEL__TLS__CERT`,
  `ETCDNODE_ADMINPANEL__TLS__KEY` — это вход bootstrap-записи seed'а в etcd,
  не env панели; `SeedSpecBuilder.cs:110–114` и `Options.cs:202–204,273–275`
  это подтверждают. Не меняется.
- Код AdminPanel на базе `b81e26c` всё ещё читает etcd напрямую
  (`PanelSettingsRefresher.cs`, `WorkerTlsMaterial.cs`); переход на env/API —
  этапы 10–11, этап 7 его не трогает.

**Тесты и фикстуры (только чтение/изменение по задачам):**

- `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs`
  (119 строк): `FakeFactory` строки 12–15, `CapturingEngine` строки 17–81
  (записывает `CreatedContainer`/`CreatedService`), `Spec` строки 83–85, факты
  строки 87–101 (Plain) и 103–118 (Swarm).
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ManagedServiceProcessTests.cs`
  (536 строк): `Declaration` строки 17–25, 12 фактов строки 27–249,
  `NewProcess` строки 251–266, `Running` строки 268–275, `FakeServiceDocker`
  строки 277–535 (создание контейнера — строки 330–338, `ImageId:
  "probe:dev"` — строка 336; `GetImageIdAsync` возвращает `sha256:image-id` —
  строки 523–529; для повторного тика без ложного дрифта фейк нужно привести
  к `sha256:image-id`). Прямые вызовы конструктора: строки 156–161, 208–213,
  236–241.
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ServiceDecisionTests.cs`
  (108 строк): 10 фактов строки 24–107; `Declaration` строки 10–14,
  `Running` строки 16–22.
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs`:
  `Store` строка 18, `RangeError` строка 33, `RangeAsync` строки 35–47,
  `GetAsync` строки 49–51
  (сейчас не имеет управляемого отказа чтения); `FakeEtcdGateway` используется
  `ApiTlsProcessTests`, `DiscoveryHandlerTests` и др. — добавление
  `GetError`/`GetCalls` обратно совместимо.
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/CapturingLogger.cs`:
  `Entries` строка 14, `Messages` строка 16; подходит для проверки отсутствия
  секретов в логе.
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs`:
  образец генерации валидного TLS через `TestPki` (`TestPki.cs` подключается
  в UnitTests link'ом из IntegrationTests, см.
  `DataCluster.EtcdNode.UnitTests.csproj:9`) и `ApiTlsJson`.
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`
  (223 строки): 6 фактов; `Leader_CreatesAndStartsService` строки 14–48
  (inspect через `env.InspectServiceAsync`, `Config.Env` проверяется строка
  41), `Leader_ReplacesDriftedService` строки 77–106, `ResetScenarioAsync`/
  `CleanupScenarioAsync` в фикстуре.
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`
  (673 строки): `BuildNode` строки 80–123 (три агента `external` с
  `ETCDNODE_ROLE=external`, Testcontainers без restart-политики),
  `SeedSettingsAsync` строки 240–272 (пишет `/workers/api_tls/etcdnode` с
  `client_ca_pem`/`client_ca_key_pem`), `PutServiceDeclarationAsync` строки
  274–285, `ResetScenarioAsync`/`CleanupScenarioAsync` строки 294–328
  (удаляют декларацию, ключ `/workers/api_tls/clients/<name>`, контейнер,
  тома), `DockerInspectDto` строки 636–672 (`HostConfig` сейчас не
  парсится), `PollUntilAsync` строки 403–413 (дедлайн 30 с), `Gateway` с
  тестовым паролем строки 70–72.
- `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs`
  (184 строки): `OneLeaderAgent_...` строки 13–125 (managed-узлы создаются
  живым лидером; проверка портов строки 65–77; teardown строки 97–124),
  `StopApi_ExternalNode_...` строки 131–183 (external-политика строки
  156–157).
- База гейтов после этапа 5 / `b81e26c`: Release-сборка 0 ошибок / 0
   предупреждений. После принятого этапа 6 (фактическая база задачи 1):
   юнит-серии Shared.Etcd 126, EtcdNode 491, Shared.Core 70, Shared.Docker 82,
   Shared.Metrics 28, AdminPanel 96, StartupPanel 110; интеграция EtcdNode
   92 passed / 0 failed / 0 skipped (лог гейтов этапа 6 `f1084b6`). На
   исторической базе `b81e26c` было EtcdNode 469 и интеграция 77;
   `b81e26c` изменил только `ApiTlsProcessTests.cs` (перевод на .NET 11),
   счётчики не менялись.

### 2.2. Что переделывается, переносится, добавляется

| Объект на базе `b81e26c` | Действие этапа 7 | Задача |
|---|---|---|
| `arch/etcdnode/01-agent.md` §2 (строки 62–64) | убрать противоречие: клиентские серты сервисов читают только лидерские процессы EtcdNode — `f-api-tls` (проверка/выпуск/перевыпуск) и `e-services` (инжект в env); не-лидеры не читают; API-обработчик — для redaction; свой `clients/etcdnode` — каждый агент | 0 |
| `arch/etcdnode/00-etcd-contract.md` §7 (строки 255–256) | уточнить доставку `/settings/adminpanel/**` через env контейнера панели лидером (e-services), имена по конвенции `AdminPanelEnvironmentSource`, ссылки на имена/процесс | 0 |
| `arch/etcdnode/processes/e-services.md` §3–§5 (строки 61–96) | зафиксировать точные имена инжектируемых env (TLS-тройка, настройки adminpanel), правило `<PREFIX>`, источник/чтение, поведение при отсутствии/битом ключе, правило сверки/пересоздания `injected-env`, перекрытие декларации | 0 |
| `arch/etcdnode/processes/f-api-tls.md` §4, §6 (строки 73–76, 90–99) | согласовать «перестройка по `updated_unix`» со ссылкой на e-services §5 (пересоздание с `injected-env`) | 0 |
| `arch/adminpanel/01-architecture.md` §4–§6, §8 (строки 48–52, 62–66, 75–87, 98–112) | снять пометки «вопрос 8.1/8.2», вписать точные env `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`, `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`, источник — лидер e-services | 0 |
| `arch/adminpanel/02-etcd-contract.md` §1–§2 (строки 11–21, 23–43) | снять «вопрос 8.2», указать `ADMINPANEL_API__TLS__CLIENT_CA_PEM`; согласовать env-доставку настроек | 0 |
| `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs:129` | `RestartPolicy: "no"` (вместо `"unless-stopped"`), комментарий почему не `null` | 1 |
| `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs:1009–1012` | только комментарий: default `unless-stopped` для pg/kfw/vwk; etcd managed явно `"no"` | 1 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs` | +1 факт: Plain managed `RestartPolicy == "no"`; в Swarm-факте проверка `Template.RestartPolicy == null` | 1 |
| `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` | оба `BuildSpec` передают `RestartPolicy: "no"` (seed без docker restart-политики) | 1 |
| `src/tests/DataCluster.StartupPanel.UnitTests/SeedSpecBuilderTests.cs` | создаётся: +1 факт `SeedSpec_HasNoDockerRestartPolicy` для обоих `BuildSpec` | 1 |
| `deploy/etcd/docker-compose.yml:25` | удалить `restart: unless-stopped` у `etcd-seed` | 1 |
| `src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` | создаётся: имена инжектируемых env (`ServiceClientEnv`) + чтение etcd-материала (`ServiceClientEnvReader`) с логом без значений | 2 |
| `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` | конструктор + `IEtcdGateway etcd`, `string[] endpoints`; чтение инжектируемого env перед `Decide`; `Spec` объединяет `declaration.Env` + инжект; create/replace с инжектом; `RestartPolicy: "unless-stopped"` сохраняется | 2 |
| `src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs` | `Decide(..., injectedEnv = null)`: декларативные ключи, перекрытые инжектом, пропускаются; актуальные инжектированные значения должны присутствовать ровно один раз; несовпадение → `Replace`, reason `injected-env`; лишний инжект без ожидания — не дрифт | 2 |
| `src/DataCluster.EtcdNode.App/Program.cs:259–264` | передать в `ManagedServiceProcess` `sp.GetRequiredService<IEtcdGateway>()` и `localEndpoints` | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` | добавить `GetError` и `GetCalls`; `GetAsync` учитывает отказ и считает чтения | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Services/ManagedServiceProcessTests.cs` | обновить конструктор/`NewProcess`/фейк ImageId; +14 фактов инжекта/отсутствий/логов/adminpanel (включая независимый инжект настроек и отсутствие/битый JSON серверного ключа) | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Services/ServiceDecisionTests.cs` | +5 фактов инжектированного env | 2 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs` | в `DockerInspectDto` добавить `HostConfig.RestartPolicy.Name` | 3 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` | +1 живой тест инжекта cert/key/CA в env сервиса `api-client=true`; в существующем `Leader_CreatesAndStartsService` проверка `RestartPolicy.Name == "unless-stopped"` | 3 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs` | в существующем живом тесте managed-узлов проверка `HostConfig.RestartPolicy.Name` ∈ `{"", "no"}` | 3 |
| `Options.cs`, `ApiTlsProcess.cs`, `Api/**`, `ServiceCatalog.cs`, остальной `StartupPanel.*`, `AdminPanel.*`, `docker/**`, `Shared.Docker` тесты | не меняются | — |

### 2.3. Расхождения канона, закрываемые задачей 0

1. **Противоречие `01-agent.md` §2 против `00` §1/`07` §3/`e-services.md`
   §3,§5/`adminpanel/01` §8/`f-api-tls.md`.** В `01-agent.md:63` написано
   «клиентские серты сервисов агент не читает», тогда как `00:30` и `07:139–142`
   говорят, что лидер читает `/workers/api_tls/clients/<name>` и подставляет
   `cert_pem`/`key_pem` в env контейнера сервиса, `e-services.md:61–65,88–93`
   — что лидер инжектирует клиентский серт, `adminpanel/01:103–104` —
   что лидер инжектирует `ADMINPANEL_API__TLS__*`, а `f-api-tls.md:54–76`
   — что лидер выпускает клиентские серты. Задача 0 переформулирует §2:
   «клиентские серты сервисов читают только лидерские процессы EtcdNode —
   `f-api-tls` (проверка/выпуск/перевыпуск) и `e-services` (инжект в env
   контейнера); не-лидеры их не читают; API-обработчик секции admin-panel
   читает ключи для redaction; свой внутренний серт `clients/etcdnode`
   читает каждый агент».
2. **Имена env для `/settings/adminpanel/**` — решение лида (2026-12-24).**
   Спека §5.2 прямо требует через env только клиентский серт и ключ панели;
   канон `00` §7 (`:255–256`) и `adminpanel/01` §4, §5, §8 требуют через env
   также хэш пароля и TLS-серт/ключ панели. По решению лида этап 7 следует
   канону и фиксирует имена по конвенции `AdminPanelEnvironmentSource`
   (`ADMINPANEL_<NAME__...>` → `AdminPanel:<Name>:...`,
   `AdminPanelEnvironmentSource.cs:7–14,48–52`): префикс `ADMINPANEL_` +
   секция `AUTH__`/`TLS__`: `ADMINPANEL_AUTH__PASSWORD_HASH`,
   `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`. Задача 0 фиксирует их в
   каноне; доставка — лидер EtcdNode в e-services (чтение
   `/settings/adminpanel/**` из etcd при create/replace). Открытого вопроса
   нет.
3. **Поведение при отсутствии/битом ключе и «повтор на следующем тике».**
   Канон `e-services.md` §4 говорит, что отказ выпуска не блокирует
   create/start, §5 — что инжектированный серт не дрифт; `f-api-tls.md:76`
   — что перестройка идёт по изменению `updated_unix`. Не зафиксировано,
   как контейнер, созданный без серта, получает серт, появившийся позже, и
   как применяется перевыпущенный серт без зацикливания. Задача 0
   фиксирует: при недоступном материале инжектированных требований нет,
   контейнер не пересоздаётся; при доступном материале (серт+ключ+CA или
   настройки панели) отсутствие/устаревание значений в env — отдельный повод
   `replace` с причиной `injected-env`; совпадающие значения и лишние
   инжектированные ключи без ожидания дрифтом не являются.
4. **Swarm/seed.** Канон `06` §5 и `01` §1 уже требуют отсутствия Docker
   `restart` у всех EtcdNode-контейнеров; код managed Plain нарушает
   (`unless-stopped`), Swarm-шаблон политику не задаёт; seed
   (`SeedSpecBuilder`, `deploy/etcd`) нарушает. Задача 1 чинит managed Plain
   (`RestartPolicy: "no"`), фиксирует Swarm тестом, чинит оба `BuildSpec`
   `SeedSpecBuilder` (`RestartPolicy: "no"` + юнит-тест StartupPanel) и
   удаляет `restart` из `deploy/etcd/docker-compose.yml`; external-контейнеры
   поставки/тестов уже без политики (Testcontainers).

## 3. Контрактные решения плана

### 3.1. Политика перезапуска

| Контейнер/объект | Кто создаёт | Docker `RestartPolicy.Name` | Изменение этапа 7 |
|---|---|---|---|
| managed `etcd-node-<k>` Plain | `PlainEtcdNodeDriver.EnsureNodeAsync` | `"no"` (вместо `"unless-stopped"`) | `EtcdNodeDriver.cs:129`: `RestartPolicy: "no"`; тест `EtcdNodeDriverContainerSpecTests` |
| managed `etcd-node-<k>` Swarm | `SwarmEtcdNodeDriver.EnsureNodeAsync` (сервис) | поле не задаётся (`Template.RestartPolicy == null`); `BuildServiceBody` `RestartPolicy` не сериализует | кода нет; тест фиксирует `Template.RestartPolicy == null` |
| управляемый сервис `adminpanel`/другой | `ManagedServiceProcess` (e-services) | `"unless-stopped"` | без изменений (текстовый якорь `RestartPolicy: "unless-stopped"`; на базе — строка 162); тест `ManagedServiceProcessTests.cs` (якорь `spec.RestartPolicy.Should().Be("unless-stopped")`; на базе — строка 48) и живой `Leader_CreatesAndStartsService` |
| `adminpanel` repair стартовой панелью | `AdminPanelSpecBuilder` | `"unless-stopped"` | вне этапа 7, не меняется |
| seed `etcd-seed` (StartupPanel) | `SeedSpecBuilder.BuildSpec` | сейчас `null` → `unless-stopped` (дефект) | задача 1: оба `BuildSpec` получают `RestartPolicy: "no"`, +1 юнит-тест StartupPanel |
| seed `etcd-seed` (deploy/etcd compose) | `deploy/etcd/docker-compose.yml:25` | `restart: unless-stopped` (дефект) | задача 1: удалить строку `restart` у `etcd-seed` |
| external `etcd1/2/3` | поставка/оператор/тесты | `"no"`/отсутствует (Testcontainers по умолчанию) | код не меняется; `SingleLeaderTests.cs:156–157` уже проверяет `""`/`"no"` |
| supervisord внутри контейнера | образ | не docker-политика; `autorestart=true` | без изменений (`06` §5) |

Почему `"no"`, а не `null`: `DockerEngine.BuildContainerBody` строка 1013
подставляет `unless-stopped` при `null`; `"no"` — явная Docker-политика
«не перезапускать», которую уже использует `ContainerSpecTests` для
ephemeral-джобов (`ContainerSpecTests.cs:28–41`) и принимает
`SingleLeaderTests.cs:157`. `Shared.Docker` поведение не меняется (иначе
сломались бы pg/kfw/vwk-узлы, для которых default `unless-stopped` —
канон их доменов); в `DockerEngine.cs` правится только комментарий
строк 1009–1012.

### 3.2. Инжектируемые env и источник

Имена (канон задачи 0: `e-services.md` §3, `adminpanel/01-architecture.md` §8;
решение лида 2026-12-24): имена env панели для `/settings/adminpanel/**`
приняты по конвенции `AdminPanelEnvironmentSource`
(`ADMINPANEL_<NAME__...>` → `AdminPanel:<Name>:...`,
`AdminPanelEnvironmentSource.cs:7–14,48–52`): префикс `ADMINPANEL_` + секция
`AUTH__`/`TLS__` — `ADMINPANEL_AUTH__PASSWORD_HASH`,
`ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`. Это не «снятие `ETCDNODE_`» с
имён env seed'а (`ETCDNODE_ADMINPANEL__*` — другой контракт), а общая
конвенция env панели, как у `ADMINPANEL_API__*`.

| Сервис | Env | Источник в etcd | Примечание |
|---|---|---|---|
| любой с `api-client=true` (`<name>`) | `<PREFIX>_API__TLS__CLIENT_CERT` | `/workers/api_tls/clients/<name>` → `cert_pem` | `<PREFIX>` = `name.ToUpperInvariant().Replace('-', '_')`; для `adminpanel` — `ADMINPANEL_API__TLS__CLIENT_CERT` |
| то же | `<PREFIX>_API__TLS__CLIENT_KEY` | тот же ключ → `key_pem` | `ADMINPANEL_API__TLS__CLIENT_KEY` |
| то же | `<PREFIX>_API__TLS__CLIENT_CA_PEM` | `/workers/api_tls/etcdnode` → `client_ca_pem` | `ADMINPANEL_API__TLS__CLIENT_CA_PEM` |
| `adminpanel` (всегда, независимо от `api-client`) | `ADMINPANEL_AUTH__PASSWORD_HASH` | `/settings/adminpanel/auth/passwordHash` | `SettingsKeys.AdminPanelPasswordHash` |
| `adminpanel` | `ADMINPANEL_TLS__CERT` | `/settings/adminpanel/tls/cert` | `SettingsKeys.AdminPanelTlsCert` |
| `adminpanel` | `ADMINPANEL_TLS__KEY` | `/settings/adminpanel/tls/key` | `SettingsKeys.AdminPanelTlsKey` |
| любой | `ADMINPANEL_API__ENDPOINTS__0..N` | декларация `/settings/services/adminpanel/env/...` (seed) | не инжектируется лидером; приходит через `declaration.Env` как раньше |

Правила:

- Чтение — только лидер в `ManagedServiceProcess` (фаза `services` лидерского
  тика) через `IEtcdGateway.GetAsync(endpoint, key, ct)` с endpoint
  `EtcdDomainKeys.LocalEndpoint` (`localEndpoints` из `Program.cs:33`) и
  кредами из общего `EtcdCredentialStore` (`Program.cs:104–108`); новые
  ключи/креда не вводятся. Сервис etcd не читает (`e-services.md` §3).
- TLS-тройка `api-client=true` инжектируется **целиком** только если:
  ключ `/workers/api_tls/clients/<name>` есть, `ApiTlsJson.ParseClient`
  вернул `cert_pem`/`key_pem`, PEM-пара валидна
  (`X509Certificate2.CreateFromPem(certPem, keyPem)`), ключ
  `/workers/api_tls/etcdnode` есть, `ApiTlsJson.ParseServer` вернул
  непустой `client_ca_pem`, и CA парсится
  (`X509Certificate2.CreateFromPem(caPem)`). Иначе — ни одна из трёх
  переменных не инжектируется, лог warning с причиной без значений.
- Настройки `adminpanel` инжектируются по каждой переменной независимо:
  непустое значение ключа etcd → env; отсутствие/пустое/ошибка чтения → лог
  warning и пропуск этой переменной. Если `api-client=true` и TLS-тройка
  недоступна, настройки панели всё равно инжектируются (панель стартует
  fail-closed без mTLS, но с HTTPS/входом, если её ключи есть).
- Инжектированные значения перекрывают одноимённые `env/<KEY>` декларации
  (`Spec`: словарь из `declaration.Env`, затем `env[key] = value` для
  инжекта); в `ServiceDecision` декларативный ключ, присутствующий в
  `injectedEnv`, пропускается (иначе конфликт декларации и инжекта дал бы
  вечный `env`-дрифт).
- При `api-client=false` и имени не `adminpanel` — никаких чтений etcd и
  никакого инжекта (проверяется `fake.GetCalls == 0`).

### 3.3. Поведение при отсутствии/битом ключе/ошибке чтения

| Ситуация | Результат чтения | Контейнер (create/replace) | Лог (warning) | Tick/повтор |
|---|---|---|---|---|
| клиентского ключа нет | TLS-тройка не инжектируется | создаётся/пересоздаётся с `declaration.Env` (без TLS env) | `service=<name> operation=client-cert-read reason=/workers/api_tls/clients/<name> is missing` | docker-операция успешна; `TickAsync` не Failed из-за серта; следующий тик читает снова |
| клиентский ключ — битый JSON/нет полей | TLS-тройка не инжектируется | без TLS env | `operation=client-cert-read reason=client certificate JSON is broken` | то же |
| клиентский ключ — битая PEM-пара | TLS-тройка не инжектируется | без TLS env | `operation=client-cert-read reason=client certificate PEM is invalid` | то же |
| серверного ключа нет/битый JSON | TLS-тройка не инжектируется | без TLS env | `operation=client-ca-read reason=/workers/api_tls/etcdnode is missing` / `server API TLS JSON is broken` | то же |
| `client_ca_pem` нет/битый PEM | TLS-тройка не инжектируется | без TLS env | `operation=client-ca-read reason=client_ca_pem is missing` / `client_ca_pem is invalid` | то же |
| ошибка чтения etcd (gateway `Failed`) | TLS-тройка/переменная не инжектируется | без недоступной части | `operation=client-cert-read` / `client-ca-read` / `adminpanel-settings-read`, `reason=<error.Message>` (без значений) | то же |
| ключ/CA/настройки появились на следующем тике | материал доступен | `ServiceDecision` видит отсутствие/устаревание ожидаемого инжекта → `Replace` (`remove force` → `create` → `start`) с reason `injected-env` | без секретов | применяется на следующем тике; дальнейшие тики — `None` |
| серт перевыпущен (`updated_unix`/значения изменились) | новые значения | `Replace` с reason `injected-env` | — | применяется на следующем тике; контейнер не зацикливается |
| инжект совпадает с фактическим env | — | `None` | — | `remove force` не запускается |

`ServiceDecision` состояния/действия остаются из канона `e-services.md` §4:
`ABSENT`→`CreateStart`, `STOPPED`→`Start`, `DRIFTED`→`Replace`,
`RUNNING`→`None`; mismatch инжекта даёт `State="DRIFTED"`, `Reason` содержит
`"injected-env"` (рядом с `image-id`/`ports`/`env`, если есть). Это не
«дрифт по декларации»: лишние инжектированные ключи без ожидания не
сравниваются и `remove force` не вызывают; причина `injected-env` —
отдельный повод применить доступный материал/перевыпуск (см. Task 0).

### 3.4. Секреты в логах

- В лог идут только: имя сервиса, имя операции, фиксированная причина или
  `error.Message` от gateway (сообщение `EtcdGateway` не содержит значений
  ключей/пароля; URL/код — не секрет), имена ключей etcd (пути
  `/workers/api_tls/...`, `/settings/adminpanel/...` — не секреты).
- Никогда не логируются: `cert_pem`, `key_pem`, `client_ca_pem`,
  `passwordHash`, TLS cert/key панели, содержимое JSON-значений,
  PEM-фрагменты; `ServiceDecision.Reason` содержит только теги
  (`image-id`, `ports`, `env`, `injected-env`).
- `ServiceClientEnvReader` не бросает исключений на ошибки чтения/парсинга
  (кроме `OperationCanceledException`, пробрасываемой через
  `ct.ThrowIfCancellationRequested()`); причины — фиксированные строки, не
  `exception.Message` для PEM/JSON-парсеров.

### 3.5. Влияние на существующие тесты и фикстуры

| Файл тестов | Изменение | Счётчик |
|---|---|---|
| `UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs` | +1 факт `PlainEnsureNode_HasNoDockerRestartPolicy`; в Swarm-факте `Template.RestartPolicy == null` | +1 |
| `StartupPanel.UnitTests/SeedSpecBuilderTests.cs` (новый) | +1 факт `SeedSpec_HasNoDockerRestartPolicy` для обоих `BuildSpec` | +1 (StartupPanel 110→111) |
| `UnitTests/Services/ManagedServiceProcessTests.cs` | обновление конструктора/`NewProcess` (включая `logger`)/`FakeServiceDocker.ImageId`; +14 фактов (см. задачу 2) | +14 |
| `UnitTests/Services/ServiceDecisionTests.cs` | +5 фактов (см. задачу 2) | +5 |
| `UnitTests/Fakes/FakeEtcdGateway.cs` | `GetError`/`GetCalls`; существующие тесты не меняют ожиданий | 0 |
| `UnitTests/Services/ApiTlsProcessTests.cs` | не меняется | 0 |
| `IntegrationTests/Services/EtcdNodeServicesEnvironment.cs` | DTO `HostConfig.RestartPolicy.Name`; сценарии/teardown не меняются | 0 |
| `IntegrationTests/Services/ManagedServicesLiveTests.cs` | +1 факт `Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv`; в `Leader_CreatesAndStartsService` проверка `RestartPolicy.Name == "unless-stopped"` | +1 |
| `IntegrationTests/SingleLeaderTests.cs` | в `OneLeaderAgent_...` проверка managed `RestartPolicy.Name` ∈ `{"", "no"}` | 0 |
| `IntegrationTests/Services/ApiTlsLiveTests.cs` | не меняется | 0 |
| Остальные интеграционные/юнит-серии | не меняются | 0 |

Счётчики по шагам:

| Точка | EtcdNode.UnitTests | EtcdNode.IntegrationTests | Прочие юнит-серии |
|---|---|---|---|
| База после этапа 6 (HEAD задачи 1; номера строк — по `b81e26c`) | 491 | 92 | 126 / 70 / 82 / 28 / 96 / 110 |
| После задачи 0 (канон) | 491 | 92 | без изменений |
| После задачи 1 (restart, включая seed) | 492 (491 + 1) | 92 | StartupPanel 111 (110 + 1), остальные без изменений |
| После задачи 2 (инжект + юниты) | 511 (492 + 14 + 5) | 92 | StartupPanel 111 |
| После задачи 3 (живой тест) | 511 | 93 (92 + 1) | StartupPanel 111 |
| После задачи 4 (гейты) | 511 | 93 | StartupPanel 111 |

## 4. Карта «спека → задачи»

| Пункт спеки / канона | Требование | Задачи этапа 7 | Вне этапа 7 |
|---|---|---|---|
| §3.5 | У контейнеров EtcdNode (seed и managed) нет docker restart-политики; остановленный managed поднимает repair лидера | 0 (канон уже соответствует; уточнения e-services), 1 (managed Plain `"no"`, Swarm тест, сервисы `"unless-stopped"`, seed `SeedSpecBuilder` `"no"` + юнит-тест StartupPanel, удаление `restart` из `deploy/etcd/docker-compose.yml`), 3 (живой managed-ассерт) | — (seed-часть закрыта задачей 1) |
| §4.2 | Авторизация по CN; панель ходит только в `/api/admin-panel/*`; клиентский серт панели — существующий механизм `clients/<name>` | 0 (канон: кто читает серты и инжектирует env), 2 (инжект cert/key/CA), 3 (живой тест env) | маршруты/авторизация — этапы 4/6; потребитель панели — 10–11 |
| §5.2 | Панель не читает etcd; mTLS-серт и ключ передаются через env при создании контейнера (лидер читает из etcd и подставляет через e-services) | 0 (канон, точные env), 2 (инжект `ADMINPANEL_API__TLS__*`), 3 (живой тест generic `api-client=true`) | код панели, discovery, `/api/admin-panel/*` — 6/10–11 |
| §5.1–§5.2 / `00` §7 / `adminpanel/01` §4–§5,§8 | Значения `/settings/adminpanel/**` доставляются панели через env контейнера; панель теряет etcd-клиент | 0 (фиксация имён `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY` и доставки лидером), 2 (чтение ключей и инжект для `adminpanel`, юнит-тест) | чтение env в панели и удаление etcd-клиента — этапы 10–11; приёмочный прогон — 13 |
| §6.2 «Политика перезапуска» | У контейнеров EtcdNode нет `restart`; остановленный managed поднимает надзор лидера | 1 (Plain `"no"`, тест), 3 (живой ассерт политики managed; существующий тест остановки external — регрессия) | живой сценарий stop+repair managed — этап 13 (или отдельный живой тест вне бюджета этапа 7) |
| §6.2 / `e-services.md` §3–§5 | e-services: создание/замена, дрифт, идемпотентность/takeover; клиентский серт в env при создании | 2 (инжект при create/replace, drift `injected-env`, отсутствие/битый ключ, лог без секретов), 3 (живой тест) | takeover-живой сценарий уже есть (`ManagedServicesLiveTests.LeaderTakenOver_FinishesServiceOperation`), не меняется; общий харнесс — этап 12 |
| §6.3 | Юнит-серии EtcdNode/панелей; `E2ePrepare` три образа → интеграция на свежем Release | 4 (гейты этапа 7: Release 0/0, юниты 126/511/70/82/28/96/111, `E2ePrepare`, интеграция 93/0/0, зачистка) | приёмочный прогон стартовой панели — этап 13 |
| §7 «Этап 7» | Политика контейнеров и сертификат: отсутствие docker restart у EtcdNode; клиентский серт панели через env (e-services) `[→ 3]` | 0, 1, 2, 3, 4 (весь объём) | — |
| §7 «Этапы 6, 8–13» | Операции панели, StartupPanel, AdminPanel, харнесс, приёмка | — | этапы 6, 8–13 |
| §1.3 «Вне объёма» | s3worker/pg, `/settings/**` из UI, утилизация, сужение префиксов, восстановление из бэкапа | — | roadmap `t04`–`t06`, `feat-s3worker`, будущие задачи |

## 5. Задачи

Порядок и параллельность:

- **Задача 0** — первой, последовательно (канон до кода, spec-first).
- **Задача 1** — после задачи 0: restart-политика managed Plain + Swarm-тест +
  seed (`SeedSpecBuilder`, `deploy/etcd/docker-compose.yml`), юнит-тесты
  EtcdNode и StartupPanel.
- **Задача 2** — после задачи 0: инжект env в e-services, `ServiceDecision`,
  `Program.cs`, юнит-тесты. По файлам не пересекается с задачей 1 (кроме
  общего каталога `Core/Services` и сборок), поэтому **может идти
  параллельно с задачей 1** при условии, что тяжёлые прогоны
  (сборка/тесты) не идут одновременно в одном worktree; иначе —
  последовательно после задачи 1. Рекомендуемый порядок для одного
  исполнителя/одного worktree: 0 → 1 → 2.
- **Задача 3** — после задачи 2: живые интеграционные тесты (инжект env
  сервиса, политика managed-узлов, политика managed-сервиса), обновление
  DTO фикстуры.
- **Задача 4** — после задачи 3: сквозная сверка, гейты §6, зачистка,
  телеметрия.
- **Задача 5** — после задачи 4: исправление нестабильного теста
  `ManagedServicesLiveTests.RemovingDeclaration_KeepsServiceAndClientCert`
  (внесено лидом по TESTS.md §5 отдельным субагентом — не автором плана и не
  автором кода).

Строки указаны по базовому коммиту `b81e26c`; для изменяемых файлов —
текстовые якоря. Каждая задача исполняется своим субагентом; после зелёной
фазы субагент коммитит файлы задачи (перед ревью задачи), не смешивая
задачи. Правки после ревью — точечные, тем же субагентом, что писал
план/код (TASKS.md §6–§7). Коммиты этапа делает лид (в задании — не
коммитить); исполнители следуют указанию лида по коммитам.

### Задача 0 — канон: политика контейнеров, кто читает серты, точные env и поведение инжекта (первой)

**Цель:** зафиксировать в каноне до кода: (а) клиентские серты сервисов
читают только лидерские процессы EtcdNode — `f-api-tls` (проверка/выпуск/
перевыпуск) и `e-services` (инжект env); не-лидеры не читают; API-обработчик
`admin-panel` — для redaction; (б) точные имена env (включая
`/settings/adminpanel/**` по конвенции `AdminPanelEnvironmentSource`, решение
лида 2026-12-24); (в) поведение при отсутствии/битом ключе и правило сверки
инжекта; (г) снять пометки «вопрос 8.1/8.2».
Остальной канон этапа 7 (`00` §1–§2, §6; `06` §5; `07` §3;
`09` §3; `01` §1, §3) уже соответствует и не меняется.

**Файлы (единственные изменяемые в задаче):**
- `arch/etcdnode/01-agent.md` (§2, строки 54–64);
- `arch/etcdnode/00-etcd-contract.md` (§7, строки 255–256; при
  необходимости — ссылка в §1 строка 30);
- `arch/etcdnode/processes/e-services.md` (§3–§5, строки 61–96);
- `arch/etcdnode/processes/f-api-tls.md` (§4, строки 73–76; §6, строки
  90–99);
- `arch/adminpanel/01-architecture.md` (§4, строки 48–52; §5, строки
  62–66; §6, строки 75–87; §8, строки 98–112);
- `arch/adminpanel/02-etcd-contract.md` (§1, строки 11–21; §2, строки
  23–43).

**Не менять:** `arch/etcdnode/06-node-supervision.md` (уже верно:
managed/seed/external — «не ставится», managed-сервис — `unless-stopped`),
`arch/etcdnode/07-api.md`, `arch/etcdnode/09-api-sections.md`,
`arch/etcdnode/04-placement.md`, `arch/etcdnode/README.md`,
`arch/startup-panel/**`, `docs/superpowers/**/spec.md`, `draft.md`, планы
этапов 1–6, любой код `src/**`.

**Точный состав изменений:**

1. `arch/etcdnode/01-agent.md` §2: в абзаце строк 54–64 заменить текст,
   разорванный между строками 62–63 («…клиентские\nсерты сервисов агент не
   читает. Клиентский серт обязателен для закрытых…»), сохранив фразу
   «серты сервисов читают только лидерские процессы» на одной строке:
   ```
   `/api/etcd/*` ([09-api-sections.md](09-api-sections.md) §3); клиентские
   серты сервисов читают только лидерские процессы EtcdNode — `f-api-tls`
   (проверка/выпуск/перевыпуск) и `e-services` (инжект в env контейнера
   сервиса с `api-client=true` при создании/пересоздании вместе с
   `client_ca_pem` ключа `/workers/api_tls/etcdnode`); не-лидеры их не
   читают; API-обработчик секции `admin-panel` читает ключи для redaction
   ([09-api-sections.md](09-api-sections.md) §5). Клиентский серт обязателен
   для закрытых `/api/*` (открытая зона — [09-api-sections.md](09-api-sections.md) §1).
   ```
   Сохранить следующие предложения абзаца о `ETCDNODE_API_TLS_CLIENT_CERT/KEY`
   и обязательности клиентского серта для закрытых `/api/*`.
2. `arch/etcdnode/00-etcd-contract.md` §7: заменить строки 255–256
   («Форматы ключей не меняются; меняются только читатели и способ доставки:
   значения доставляются панели через env контейнера (этап 2).») на:
   ```
   Форматы ключей не меняются; меняются только читатели и способ доставки:
   значения доставляются панели через env контейнера при создании/пересоздании
   контейнера сервиса `adminpanel` лидером EtcdNode (процесс e-services читает
   эти ключи из etcd через аутентифицированный gateway и инжектирует env;
   имена и правило сверки — [processes/e-services.md](processes/e-services.md)
   §3, §5; имена env панели — канон
   `arch/adminpanel/01-architecture.md` §8 (приняты по конвенции
   `AdminPanelEnvironmentSource`: `ADMINPANEL_<NAME__...>` →
   `AdminPanel:<Name>:...`); при отсутствии/битом ключе — лог
   без значений, контейнер создаётся без этой переменной, повтор на следующем
   тике).
   ```
   В §1 строка 30 (описание `/workers/api_tls/clients/<name>`) при
   необходимости добавить в конец скобки ссылку «(имена env —
   `processes/e-services.md` §3; для `adminpanel` —
   `../adminpanel/01-architecture.md` §8)»; остальной текст §1 не менять.
3. `arch/etcdnode/processes/e-services.md` §3: после абзаца строк 61–65
   («…Контейнер создаётся независимо от наличия серта; без серта мутации
   через mTLS API недоступны.») добавить:
   ```
   Инжектируемые лидером env (в декларацию `env/<KEY>` не входят):
   - для сервиса с `api-client=true` (`<name>`):
     `<PREFIX>_API__TLS__CLIENT_CERT`, `<PREFIX>_API__TLS__CLIENT_KEY`,
     `<PREFIX>_API__TLS__CLIENT_CA_PEM`, где `<PREFIX>` — имя сервиса в
     верхнем регистре с заменой `-` на `_` (для `adminpanel` — канонические
     `ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`,
     `ADMINPANEL_API__TLS__CLIENT_CA_PEM` — канон `arch/adminpanel/01-architecture.md`
     §8). Источник: лидер читает через аутентифицированный gateway
     `/workers/api_tls/clients/<name>` (`cert_pem`, `key_pem`) и
     `/workers/api_tls/etcdnode` (`client_ca_pem`); тройка инжектируется
     целиком только при валидной PEM-паре и непустом валидном
     `client_ca_pem`.
   - для сервиса `adminpanel` дополнительно (независимо от `api-client`)
     значения `/settings/adminpanel/**` ([../00-etcd-contract.md](../00-etcd-contract.md)
     §7): `ADMINPANEL_AUTH__PASSWORD_HASH` (из
     `/settings/adminpanel/auth/passwordHash`), `ADMINPANEL_TLS__CERT` (из
     `/settings/adminpanel/tls/cert`), `ADMINPANEL_TLS__KEY` (из
     `/settings/adminpanel/tls/key`) — каждая доступная непустая строка
     отдельно; имена следуют конвенции `AdminPanelEnvironmentSource`
     (`ADMINPANEL_<NAME__...>` → `AdminPanel:<Name>:...`: `ADMINPANEL_` +
     секция `AUTH__`/`TLS__`, решение лида 2026-12-24).
   Инжектированные значения перекрывают одноимённые `env/<KEY>` декларации.
   Отсутствие/битый ключ/CA или отказ чтения etcd — лог без значений (имя
   сервиса, операция, причина), контейнер создаётся/пересоздаётся без
   недоступной части; docker-операция не считается неудачной, повтор чтения
   — на следующем тике.
   ```
4. `arch/etcdnode/processes/e-services.md` §4: в строке таблицы `ABSENT`
   (строка 71) уточнить: «если `api-client=true`, сначала попытка выпуска
   клиентского серта (фаза `f-api-tls` до `e-services` в том же лидерском
   тике; выпуск — `f-api-tls.md`), затем чтение текущего ключа и `create` →
   `start`». В абзаце строк 77–80 после «…сопровождение контейнера
   продолжается.» добавить: «`e-services` повторяет чтение ключа/CA и
   настроек на следующем тике; когда материал появился/изменился, контейнер
   пересоздаётся с актуальным инжектом (§5), без серта мутации через mTLS
   API недоступны.»
5. `arch/etcdnode/processes/e-services.md` §5: заменить абзац строк 88–93
   («Env и опубликованные порты… каждый тик.») на:
   ```
   - Env и опубликованные порты сравниваются с декларацией; лишний,
     отсутствующий или изменённый декларированный параметр — дрифт. Env
     сравнивается только с декларированными `env/<KEY>`; инжектированные
     лидером env (`api-client=true`, `/settings/adminpanel/**`; в декларацию
     не входят) не считаются лишними и дрифтом по декларации не являются:
     контейнер с совпадающими инжектированными значениями не пересоздаётся.
   - Если для `api-client=true` или `adminpanel` доступен актуальный
     материал, а в env контейнера инжектированные значения отсутствуют или
     устарели (в т.ч. после перевыпуска серта — изменение `updated_unix`),
     это отдельный повод `remove force` → `create` → `start` с причиной
     `injected-env` (применение/обновление серта и настроек панели); при
     недоступном материале инжектированных требований нет и пересоздания
     нет — повтор чтения на следующем тике. Инжектированные значения
     перекрывают одноимённые `env/<KEY>` декларации (такой ключ декларации
     в сверке пропускается).
   ```
   Остальные пункты §5 (image ID, remove→create→start, FAILED) сохранить.
6. `arch/etcdnode/processes/f-api-tls.md` §4: в конце строки 75–76
   («перестройка клиентского сервиса происходит по изменению
   `updated_unix`») уточнить: «(пересоздание контейнера с новым инжектом
   выполняет `e-services` по несовпадению инжектированного env — §5
   [e-services.md](e-services.md))». §6: в абзаце строк 98–99 после «свой
   серт сервис получает через env при создании контейнера» добавить
   «; при перевыпуске/появлении серта `e-services` пересоздаёт контейнер
   сервиса с актуальным env ([e-services.md](e-services.md) §5)».
7. `arch/adminpanel/01-architecture.md`:
   - §4 строки 51–52: «Источник хэша пароля и TLS-сертов панели — env
     контейнера (`ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
     `ADMINPANEL_TLS__KEY`; доставка — [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
     §7; инжектирует лидер EtcdNode — процесс e-services; имена по
     конвенции `AdminPanelEnvironmentSource`: `ADMINPANEL_<NAME__...>` →
     `AdminPanel:<Name>:...`).»
   - §5 строки 64–66: «Серт и ключ панели читаются из env контейнера при
     старте (доставка — [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
     §7; имена — `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`).»
   - §6 строка 79: убрать «(источник — вопрос 8.2)», заменить на
     «(`ADMINPANEL_API__TLS__CLIENT_CA_PEM`, инжектирует лидер EtcdNode)».
   - §8 таблица строки 102–105: строку 103 заменить на
     «`ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY` |
     инжектирует лидер EtcdNode при создании/пересоздании контейнера
     (e-services §3) из `/workers/api_tls/clients/adminpanel` | mTLS-клиент
     панели к агентам»; строку 104 — «`ADMINPANEL_API__TLS__CLIENT_CA_PEM` |
     инжектирует лидер EtcdNode из `client_ca_pem` ключа
     `/workers/api_tls/etcdnode` | доверие серверным сертам агентов»;
     строку 105 — «`ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
     `ADMINPANEL_TLS__KEY` | инжектирует лидер EtcdNode при
     создании/пересоздании контейнера из `/settings/adminpanel/**`
     ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §7) |
     login fail-closed, HTTPS (имена по конвенции
     `AdminPanelEnvironmentSource`, решение лида 2026-12-24)». Пометки
     «(вопрос 8.1)»/«(вопрос 8.2)» в §5, §6, §8 удалить.
8. `arch/adminpanel/02-etcd-contract.md` §1 строки 18–20: «Клиентский серт —
   из env (`ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`;
   §2 «Читаемые ключи», строка `/workers/api_tls/clients/<name>`); доверие
   серверным сертам — `client_ca_pem` (`ADMINPANEL_API__TLS__CLIENT_CA_PEM`,
   инжектирует лидер EtcdNode).» §2 строка 38 (строка `/settings/adminpanel/**`):
   в «Назначение» или «Канон» добавить «env панели: `ADMINPANEL_AUTH__PASSWORD_HASH`,
   `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`»; остальное не менять.

**TDD-фазы (проверки канона):**
- Красная (до правок): `grep -n 'серты сервисов агент не читает'
  arch/etcdnode/01-agent.md` — находит строку 63 (фраза разорвана между
  строками 62–63; длинный grep с «клиентские» не используется); `grep -n
  'ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY\|injected-env'
  arch/etcdnode/processes/e-services.md arch/adminpanel/01-architecture.md`
  — пусто; `grep -n 'вопрос 8\.1\|вопрос 8\.2' arch/adminpanel/01-architecture.md
  arch/adminpanel/02-etcd-contract.md` — находит пометки.
- Зелёная (после правок): `grep -n 'серты сервисов агент не читает'
  arch/etcdnode/01-agent.md` пуста (exit 1); `grep -n 'серты сервисов читают
  только лидерские процессы' arch/etcdnode/01-agent.md` — 1 (фраза на одной
  строке); вторая находит
  `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
  `ADMINPANEL_TLS__KEY`, `injected-env` в `e-services.md` и/или
  `adminpanel/01-architecture.md`; третья пуста; `grep -n
  'ADMINPANEL_API__TLS__CLIENT_CERT\|ADMINPANEL_API__TLS__CLIENT_KEY\|ADMINPANEL_API__TLS__CLIENT_CA_PEM'
  arch/adminpanel/01-architecture.md` находит имена в §8 без «вопрос»;
  `git diff --check`; `git diff --stat -- arch/` — ровно 6 файлов.

**Негативные/граничные:** не дублировать в `e-services.md` перечень env
`adminpanel` ещё раз без необходимости (ссылка на `adminpanel/01` §8); не
менять `06` §5 и `07` §3; не вносить в канон новые бюджеты/таймеры; не
утверждать, что сервис сам читает etcd; не путать env seed'а
`ETCDNODE_ADMINPANEL__*` (StartupPanel → seed) с env панели `ADMINPANEL_*`;
ссылки — иерархичные (соседние/родительские/дочерние; существующая
кросс-ссылка `00`→`../startup-panel` уже есть).

**Проверка:** команды выше; `git status --short` — изменены только 6 файлов
`arch/**` (плюс план/ревью-документы, если их трогает проводящий).

**Критерий готовности/провала:** готово — все 6 файлов обновлены, grep'ы
зелёные, противоречие `01` §2 снято, точные env и поведение инжекта
однозначны; провал — любая правка вне `arch/**`, противоречие `00`/`07`/
`06`/`adminpanel`/спеке или неоднозначная формулировка.

### Задача 1 — docker restart-политика всех EtcdNode-контейнеров: managed Plain и seed (после задачи 0)

**Цель:** managed-контейнер EtcdNode Plain и seed-контейнер создаются без
docker-политики перезапуска (`RestartPolicy: "no"`); Swarm-шаблон политику
не задаёт; `deploy/etcd/docker-compose.yml` не задаёт `restart` у
`etcd-seed`; управляемые сервисы сохраняют `"unless-stopped"`.

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`;
- `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` (только
  комментарий строк 1009–1012);
- `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` (оба
  `BuildSpec`, строки 123–143 и 146–163);
- `src/tests/DataCluster.StartupPanel.UnitTests/SeedSpecBuilderTests.cs`
  (новый);
- `deploy/etcd/docker-compose.yml` (строка 25).

**Не менять:** `SwarmEtcdNodeDriver` (код не нужен), `ManagedServiceProcess.cs`
(политика сервисов остаётся `"unless-stopped"`), `Shared.Docker` тесты,
`AdminPanelSpecBuilder.cs` (`adminpanel` repair остаётся `"unless-stopped"`),
остальной `StartupPanel.*`, `deploy/**` (кроме `deploy/etcd/docker-compose.yml`),
`docker/**`, `Options.cs`, `Program.cs`.

**Точный состав изменений:**

1. `EtcdNodeDriver.cs` строка 129: заменить
   `RestartPolicy: "unless-stopped",` на однострочник (строка остаётся 129,
   без сдвига последующих строк):
   ```csharp
   RestartPolicy: "no", // Docker restart-политика не ставится (06-node-supervision.md §5): null = unless-stopped
   ```
   Остальные аргументы `ContainerSpec` (строки 118–132) не менять.
2. `DockerEngine.cs` строки 1009–1012: обновить только комментарий:
   ```csharp
   // RestartPolicy: по умолчанию — unless-stopped (pg/kfw/vwk-узлы);
   // etcd managed/seed передают явно "no" (docker-политика не ставится);
   // ephemeral-джобы бэкапов — "no" (перезапуск служебного контейнера
   // docker'ом в обход супервизии воркера запрещён / не нужен).
   ```
   Ровно 4 строки комментария (как было), поэтому строка 1013
   (`spec.RestartPolicy ?? "unless-stopped"`) и остальное тело не меняют
   номер и текст.
3. `EtcdNodeDriverContainerSpecTests.cs`:
   - после факта `PlainEnsureNode_ContainerSpecWithoutPortMapAndExtraHosts`
     (строки 87–101) добавить факт:
     ```csharp
     [Fact]
     public async Task PlainEnsureNode_HasNoDockerRestartPolicy()
     {
         var engine = new CapturingEngine();
         var driver = new PlainEtcdNodeDriver(
             [new HostEndpoint("local", "unix:///var/run/docker.sock")], new FakeFactory(engine));

         var created = await driver.EnsureNodeAsync(Spec(), TestContext.Current.CancellationToken);

         created.IsSuccess.Should().BeTrue(created.Error?.Message);
         engine.CreatedContainer.Should().NotBeNull();
         engine.CreatedContainer!.RestartPolicy.Should().Be("no",
             "managed etcd node must not have a docker restart policy (06-node-supervision.md §5)");
     }
     ```
   - в факте `SwarmEnsureNode_ServiceTemplateWithoutPortMapAndExtraHosts`
     (строки 103–118) после проверок `Ports`/`ExtraHosts` добавить:
     ```csharp
     service.Template.RestartPolicy.Should().BeNull(
         "managed etcd node service template does not set docker restart policy");
     ```
   - `ManagedServiceProcessTests.cs:48` (`spec.RestartPolicy.Should().Be("unless-stopped")`)
     не менять — это регрессия сохранения политики у управляемых сервисов;
     живая проверка `Leader_CreatesAndStartsService` (политика
     `"unless-stopped"` у managed-сервиса) — задача 3.
4. `SeedSpecBuilder.cs`: в обоих `BuildSpec` — строки 123–143
   (`BuildSpec(parameters, tls, env)`) и 146–163 (`BuildSpec(parameters,
   tls)`) — в `new ContainerSpec(...)` добавить именованный аргумент
   `RestartPolicy: "no",` (рядом с `NetworkAliases: [SeedName]`); остальные
   аргументы/строки не менять. `BuildEnv` и `SeedSpecBuilder` константы не
   менять.
5. `deploy/etcd/docker-compose.yml:25`: удалить строку
   `restart: unless-stopped` у сервиса `etcd-seed` (без замены на другую
   политику; комментарий/остальные ключи не менять).
6. Создать `src/tests/DataCluster.StartupPanel.UnitTests/SeedSpecBuilderTests.cs`
   (namespace не нужен — как в `SeedEnvTests.cs`/`AdminPanelRepairTests.cs`;
   глобальные `using` проекта дают `Xunit`, `FluentAssertions`,
   `DataCluster.Shared.Docker`, `DataCluster.StartupPanel.Core.Docker`):
   ```csharp
   // Спека seed-контейнера: без docker-политики перезапуска (spec §3.5,
   // arch/etcdnode/06-node-supervision.md §5).
   public class SeedSpecBuilderTests
   {
       private static readonly TlsPackage Tls = new(
           "CA-PEM", "SERVER-CRT", "SERVER-KEY", "CLIENT-CRT", "CLIENT-KEY",
           "CA-KEY", "PANEL-CRT", "PANEL-KEY");
       private static readonly StartupParameters Parameters =
           new() { Network = "dc-net", NodeCount = 5 };

       [Fact]
       public void SeedSpec_HasNoDockerRestartPolicy()
       {
           SeedSpecBuilder.BuildSpec(Parameters, Tls).RestartPolicy.Should().Be("no",
               "seed etcd-seed must not have a docker restart policy (06-node-supervision.md §5)");
           var env = SeedSpecBuilder.BuildEnv(Parameters, Tls);
           SeedSpecBuilder.BuildSpec(Parameters, Tls, env).RestartPolicy.Should().Be("no");
       }
   }
   ```

**TDD-фазы:**
- Красная (до правки `EtcdNodeDriver.cs`):
  `dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --filter "FullyQualifiedName~EtcdNodeDriverContainerSpecTests" > /tmp/datacluster-stage7-red-restart.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-red-restart.log`
  — ожидается: `PlainEnsureNode_HasNoDockerRestartPolicy` падает:
  `Expected engine.CreatedContainer!.RestartPolicy to be "no", but found "unless-stopped"`
  (1 failed, 2 passed; `EXIT=1`). Swarm-факт с `BeNull()` проходит и до
  правки (он фиксирует уже отсутствующую политику; красным его делать не
  нужно).
- Красная (seed, до правки `SeedSpecBuilder.cs`/compose):
  `dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --filter "FullyQualifiedName~SeedSpecBuilderTests" > /tmp/datacluster-stage7-red-seed.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-red-seed.log`
  — ожидается `SeedSpec_HasNoDockerRestartPolicy` падает:
  `Expected SeedSpecBuilder.BuildSpec(Parameters, Tls).RestartPolicy to be "no", but found <null>`
  (1 failed, 0 passed; `EXIT=1`).
- Зелёная: после правки пп. 1–2 тот же фильтр EtcdNode — 3 passed / 0
  failed / 0 skipped; полный `EtcdNode.UnitTests` после сборки Release — 492
  passed (491 + 1) / 0 failed / 0 skipped. После правки пп. 4–6 фильтр
  StartupPanel `SeedSpecBuilderTests` — 1 passed / 0 failed / 0 skipped;
  полный `StartupPanel.UnitTests` после Release-сборки — 111 passed
  (110 + 1) / 0 failed / 0 skipped. `ManagedServiceProcessTests` (12) и
  `Shared.Docker.UnitTests` (82) — без изменений счётчиков, зелёные.

**Негативные/граничные:** не передавать `null` (иначе снова
`unless-stopped`); не менять default `Shared.Docker` (сломает pg/kfw/vwk);
Swarm `BuildServiceBody` не сериализует `RestartPolicy` — не добавлять поле
в тело сервиса; `ManagedServiceProcess.Spec` и `AdminPanelSpecBuilder`
сохраняют `"unless-stopped"`; seed-политика снимается только у обоих
`BuildSpec` и в `deploy/etcd/docker-compose.yml`; `restart: unless-stopped`
у других compose-сервисов (startup-panel и т. п.) не трогать; внешние
контейнеры поставки/тестов не меняются.

**Проверка:** команды выше; `grep -n 'RestartPolicy: "no"' src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` — 1; `grep -n 'RestartPolicy: "no"' src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` — 2; `grep -n 'restart:' deploy/etcd/docker-compose.yml` — пусто; `grep -n 'RestartPolicy: "unless-stopped"' src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` — 1; `git diff --check`.

**Критерий готовности/провала:** готово — managed Plain `"no"`, Swarm null,
seed `"no"` в обоих `BuildSpec`, `restart` в `deploy/etcd` отсутствует,
сервисы `"unless-stopped"`, EtcdNode-тест 3/0/0, StartupPanel-тест 1/0/0,
полные unit 492 и 111; провал — политика `"no"` не доехала до
`ContainerSpec`/`DockerEngine` тела, seed остался `unless-stopped`/`restart`,
сервисы потеряли `unless-stopped` или изменены файлы вне списка.

### Задача 2 — инжект клиентского серта/CA и настроек панели в env сервиса (после задачи 0; файлы не пересекаются с задачей 1)

**Цель:** `ManagedServiceProcess` перед `ServiceDecision` читает через
аутентифицированный `IEtcdGateway` клиентский серт/ключ/CA и настройки
`adminpanel`, инжектирует их в `ContainerSpec.Env` при create/replace;
`ServiceDecision` учитывает актуальные инжектированные значения (не считая
их лишними/декларированными, но пересоздавая контейнер при
отсутствии/устаревании с причиной `injected-env`); ошибки/отсутствие —
лог без секретов, контейнер без недоступной части, повтор на следующем
тике; покрыть 19 юнит-фактами (14 `ManagedServiceProcessTests` + 5
`ServiceDecisionTests`).

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` (новый);
- `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs`;
- `src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs`;
- `src/DataCluster.EtcdNode.App/Program.cs` (строки 259–264);
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ManagedServiceProcessTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ServiceDecisionTests.cs`.

**Не менять:** `ApiTlsProcess.cs`, `ServiceCatalog.cs`, `Options.cs`,
`EtcdNodeDriver.cs`, `Api/**`, `Shared.*`, `StartupPanel.*`, `AdminPanel.*`,
`deploy/**`, `docker/**`, `ApiTlsProcessTests.cs`, `DiscoveryHandlerTests.cs`,
`ServiceClientEnv`-тестов в отдельных файлах нет (проверяется через
`ManagedServiceProcessTests`).

**Точный состав изменений:**

1. Создать `src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs`
   (namespace `DataCluster.EtcdNode.Core.Services`):
   ```csharp
   using System.Security.Cryptography;
   using System.Security.Cryptography.X509Certificates;
   using DataCluster.EtcdNode.Core.Etcd;
   using DataCluster.EtcdNode.Core.Tls;
   using DataCluster.Shared.Etcd.Client;
   using Microsoft.Extensions.Logging;

   namespace DataCluster.EtcdNode.Core.Services;

   /// <summary>Имена env, инжектируемых лидером EtcdNode в контейнер сервиса
   /// (arch/etcdnode/processes/e-services.md §3, §5): в декларацию не входят;
   /// для adminpanel — канонические имена arch/adminpanel/01-architecture.md §8.</summary>
   public static class ServiceClientEnv
   {
       public const string AdminPanelName = "adminpanel";
       public const string AdminPanelPasswordHash = "ADMINPANEL_AUTH__PASSWORD_HASH";
       public const string AdminPanelTlsCert = "ADMINPANEL_TLS__CERT";
       public const string AdminPanelTlsKey = "ADMINPANEL_TLS__KEY";

       public static string Prefix(string serviceName)
           => serviceName.ToUpperInvariant().Replace('-', '_');

       public static string ClientCert(string serviceName)
           => $"{Prefix(serviceName)}_API__TLS__CLIENT_CERT";

       public static string ClientKey(string serviceName)
           => $"{Prefix(serviceName)}_API__TLS__CLIENT_KEY";

       public static string ClientCa(string serviceName)
           => $"{Prefix(serviceName)}_API__TLS__CLIENT_CA_PEM";
   }

   /// <summary>Чтение etcd-материала для инжекта в env сервиса
   /// (e-services.md §3, §5): только лидер, через аутентифицированный gateway;
   /// отсутствие/битый материал/отказ чтения — лог без значений, без исключения;
   /// недоступная часть не инжектируется и повторится на следующем тике.</summary>
   internal sealed class ServiceClientEnvReader(
       IEtcdGateway etcd,
       string[] endpoints,
       ILogger logger)
   {
       public async Task<IReadOnlyDictionary<string, string>> ReadAsync(
           ServiceDeclaration declaration, CancellationToken ct)
       {
           var env = new Dictionary<string, string>(StringComparer.Ordinal);
           if (declaration.ApiClient)
               await ReadTlsAsync(declaration.Name, env, ct);
           if (string.Equals(declaration.Name, ServiceClientEnv.AdminPanelName, StringComparison.Ordinal))
               await ReadAdminPanelSettingsAsync(env, ct);
           return env;
       }

       private async Task ReadTlsAsync(
           string serviceName, Dictionary<string, string> env, CancellationToken ct)
       {
           var clientKey = $"/workers/api_tls/clients/{serviceName}";
           var client = await ReadKeyAsync(clientKey, serviceName, "client-cert-read", ct);
           if (client is null)
               return;
           var material = ApiTlsJson.ParseClient(client);
           if (material is null)
           {
               LogUnavailable(serviceName, "client-cert-read", "client certificate JSON is broken");
               return;
           }
           if (!IsValidPair(material.CertPem, material.KeyPem))
           {
               LogUnavailable(serviceName, "client-cert-read", "client certificate PEM is invalid");
               return;
           }

           var server = await ReadKeyAsync(
               EtcdDomainKeys.CertKey, serviceName, "client-ca-read", ct);
           if (server is null)
               return;
           var serverMaterial = ApiTlsJson.ParseServer(server);
           if (serverMaterial is null)
           {
               LogUnavailable(serviceName, "client-ca-read", "server API TLS JSON is broken");
               return;
           }
           var caPem = serverMaterial.ClientCaPem;
           if (string.IsNullOrWhiteSpace(caPem))
           {
               LogUnavailable(serviceName, "client-ca-read", "client_ca_pem is missing");
               return;
           }
           if (!IsValidCa(caPem))
           {
               LogUnavailable(serviceName, "client-ca-read", "client_ca_pem is invalid");
               return;
           }

           env[ServiceClientEnv.ClientCert(serviceName)] = material.CertPem;
           env[ServiceClientEnv.ClientKey(serviceName)] = material.KeyPem;
           env[ServiceClientEnv.ClientCa(serviceName)] = caPem;
       }

       private async Task ReadAdminPanelSettingsAsync(
           Dictionary<string, string> env, CancellationToken ct)
       {
           await ReadSettingAsync(
               SettingsKeys.AdminPanelPasswordHash,
               ServiceClientEnv.AdminPanelPasswordHash, env, ct);
           await ReadSettingAsync(
               SettingsKeys.AdminPanelTlsCert,
               ServiceClientEnv.AdminPanelTlsCert, env, ct);
           await ReadSettingAsync(
               SettingsKeys.AdminPanelTlsKey,
               ServiceClientEnv.AdminPanelTlsKey, env, ct);
       }

       private async Task ReadSettingAsync(
           string key, string envName, Dictionary<string, string> env, CancellationToken ct)
       {
           var value = await ReadKeyAsync(key, ServiceClientEnv.AdminPanelName, "adminpanel-settings-read", ct);
           if (!string.IsNullOrWhiteSpace(value))
               env[envName] = value;
       }

       private async Task<string?> ReadKeyAsync(
           string key, string serviceName, string operation, CancellationToken ct)
       {
           if (endpoints.Length == 0)
           {
               LogUnavailable(serviceName, operation, "etcd endpoints are not set");
               return null;
           }
           foreach (var endpoint in endpoints)
           {
               var read = await etcd.GetAsync(endpoint, key, ct);
               ct.ThrowIfCancellationRequested();
               if (!read.IsSuccess)
               {
                   LogUnavailable(serviceName, operation,
                       read.Error?.Message ?? "etcd get failed");
                   return null;
               }
               if (read.Value is null || string.IsNullOrWhiteSpace(read.Value.Value))
               {
                   LogUnavailable(serviceName, operation, $"{key} is missing");
                   return null;
               }
               return read.Value.Value;
           }
           LogUnavailable(serviceName, operation, "etcd endpoints are not set");
           return null;
       }

       private void LogUnavailable(string serviceName, string operation, string reason)
           => logger.LogWarning(
               "service={Name} operation={Operation} reason={Reason}",
               serviceName, operation, reason);

       private static bool IsValidPair(string certPem, string keyPem)
       {
           if (string.IsNullOrWhiteSpace(certPem) || string.IsNullOrWhiteSpace(keyPem))
               return false;
           try
           {
               using var _ = X509Certificate2.CreateFromPem(certPem, keyPem);
               return true;
           }
           catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
           {
               return false;
           }
       }

       private static bool IsValidCa(string caPem)
       {
           try
           {
               using var _ = X509Certificate2.CreateFromPem(caPem);
               return true;
           }
           catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
           {
               return false;
           }
       }
   }
   ```
   Важно: `ReadKeyAsync` возвращает `null` и уже залогировал причину; при
   успехе возвращает строку; для `client-cert-read`/`client-ca-read`/
   `adminpanel-settings-read` логируется только имя сервиса, операция и
   фиксированная причина/путь ключа/сообщение gateway — никаких значений.
   `ReadAsync` вызывается только для `api-client=true` или `adminpanel`;
   для остальных — ноль чтений etcd.

2. `ManagedServiceProcess.cs`:
   - добавить `using DataCluster.Shared.Etcd.Client;` (для `IEtcdGateway`);
   - конструктор строк 19–24:
     ```csharp
     public sealed class ManagedServiceProcess(
         IManagedServiceDocker docker,
         Func<ServiceCatalog> services,
         Func<string> network,
         Func<string> dockerMode,
         IEtcdGateway etcd,
         string[] endpoints,
         ILogger<ManagedServiceProcess> logger)
     {
         private readonly ServiceClientEnvReader _clientEnv = new(etcd, endpoints, logger);
     ```
   - в `ProcessServiceAsync` после получения `imageId` (перед `ServiceDecision.Decide`, строка 102) добавить:
     ```csharp
     var injectedEnv = await _clientEnv.ReadAsync(declaration, ct);
     var decision = ServiceDecision.Decide(declaration, imageId.Value, actual, injectedEnv);
     ```
   - в ветках `CreateStart` (строка 112) и `Replace` (строка 123) заменить
     `Spec(declaration, networkName)` на `Spec(declaration, networkName, injectedEnv)`;
   - заменить `Spec` (строки 154–162) на:
     ```csharp
     private static ContainerSpec Spec(
         ServiceDeclaration declaration,
         string networkName,
         IReadOnlyDictionary<string, string> injectedEnv)
     {
         var env = new Dictionary<string, string>(declaration.Env, StringComparer.Ordinal);
         foreach (var (key, value) in injectedEnv)
             env[key] = value;
         return new(
             declaration.Image,
             [.. declaration.Ports.Select(p => new PortMap(p.Container, p.Host))],
             declaration.Name,
             Env: env,
             Network: networkName,
             NetworkAliases: [declaration.Name],
             RestartPolicy: "unless-stopped");
     }
     ```
   `None`/`Start` не создают/не меняют env; `TickAsync`/`ApplyAsync`/логи
   неудач docker-операций не меняются.

3. `ServiceDecision.cs`: сигнатура `Decide` (строки 17–20) получает
   необязательный параметр:
   ```csharp
   public static ServiceDecision Decide(
       ServiceDeclaration declaration,
       string? expectedImageId,
       DockerContainerInspect? actual,
       IReadOnlyDictionary<string, string>? injectedEnv = null)
   ```
   В теле после проверки ports (строки 31–38):
   ```csharp
   var injected = injectedEnv ?? new Dictionary<string, string>();
   foreach (var (key, expectedValue) in declaration.Env)
   {
       if (injected.ContainsKey(key))
           continue; // инжектированное значение перекрывает декларацию
       var actualCount = actual.Env.Count(e => e == $"{key}={expectedValue}");
       if (actualCount != 1)
       {
           reasons.Add("env");
           break;
       }
   }
   foreach (var (key, expectedValue) in injected)
   {
       var actualCount = actual.Env.Count(e => e == $"{key}={expectedValue}");
       if (actualCount != 1)
       {
           reasons.Add("injected-env");
           break;
       }
   }
   ```
   (Заменить существующий цикл по `declaration.Env` строками выше; порядок
   причин: `image-id`, `ports`, `env`, `injected-env`; при пустом
   `injectedEnv` поведение прежнее.) Если декларативный env не содержит
   инжектированных ключей (обычный случай), лишние инжектированные ключи
   фактического контейнера не проверяются — дрифтом не являются.

4. `Program.cs` строки 259–264: в регистрации `ManagedServiceProcess` перед
   `sp.GetRequiredService<ILoggerFactory>()...` добавить:
   ```csharp
   sp.GetRequiredService<IEtcdGateway>(),
   localEndpoints,
   ```
   (`using DataCluster.Shared.Etcd.Client;` уже есть строка 18;
   `localEndpoints` — строка 33; `IEtcdGateway` singleton с кредами — строки
   104–108). Остальные регистрации не трогать (пересечение с этапом 6 —
   см. §9).

5. `FakeEtcdGateway.cs`: после `RangeError` (строка 33, текстовый якорь
   `RangeError`) добавить:
   ```csharp
   // Управляемый отказ GetAsync (юниты e-services: ошибка чтения ключа/CA).
   public Exception? GetError { get; set; }

   // Число фактических чтений GetAsync (регрессия: не-api-client сервис
   // не читает etcd).
   public int GetCalls { get; private set; }
   ```
   `GetAsync` (строки 49–51) заменить на:
   ```csharp
   public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
   {
       GetCalls++;
       if (GetError is { } error)
           return Task.FromResult(Result<Kv?>.Failed(error));
       return Task.FromResult(Result<Kv?>.Success(
           Store.TryGetValue(key, out var value) ? new Kv(key, value, Revision) : null));
   }
   ```
   Остальные методы/свойства фейка не менять.

6. `ManagedServiceProcessTests.cs`:
   - обновить прямые вызовы конструктора (строки 156–161, 208–213,
     236–241): перед `logger` добавить
     `new FakeEtcdGateway(new Dictionary<string, string>()), ["http://localhost:2379"],`;
   - `NewProcess` (строки 256–266) добавить необязательные параметры
     `FakeEtcdGateway? etcd = null, ILogger<ManagedServiceProcess>? logger = null`
     и передать
     `etcd ?? new FakeEtcdGateway(new Dictionary<string, string>()), ["http://localhost:2379"], logger ?? NullLogger<ManagedServiceProcess>.Instance`;
     существующие вызовы без `etcd`/`logger` не менять; факты 4, 5, 11, 13,
     14, проверяющие лог, передают `logger: logger` (иначе
     `CapturingLogger` не попадёт в процесс и `Entries` будет пуст — N2);
   - в `FakeServiceDocker.CreateContainerAsync` (строка 336) заменить
     `ImageId: "probe:dev"` на `ImageId: "sha256:image-id"` (как
     `GetImageIdAsync` и `Running`), чтобы повторный тик не давал ложный
     дрифт `image-id`;
   - добавить `using DataCluster.EtcdNode.Core.Tls;`,
     `using DataCluster.EtcdNode.IntegrationTests.Api;` (TestPki
     компилируется в UnitTests link'ом `TestPki.cs`) и
     `using DataCluster.Shared.Etcd.Client;` (для `EtcdUnreachableException` в
     факте 7; глобальные using тестового проекта его не содержат — N3);
   - добавить локальный helper валидного TLS:
     ```csharp
     private static (FakeEtcdGateway Gateway, string CertPem, string KeyPem, string CaPem)
         ValidApiTls(string serviceName = "app")
     {
         var ca = TestPki.GenerateCa("services");
         var (serverCert, serverKey) = TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, "etcdnode");
         var (clientCert, clientKey) = TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, serviceName);
         var gateway = new FakeEtcdGateway(new Dictionary<string, string>
         {
             [EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
                 new ApiTlsServerMaterial(serverCert, serverKey, ca.CaPem, ca.CaKeyPem, 1, "it")),
             [$"/workers/api_tls/clients/{serviceName}"] = ApiTlsJson.SerializeClient(
                 new ApiTlsClientMaterial(clientCert, clientKey, 1, "etcdnode")),
         });
         return (gateway, clientCert, clientKey, ca.CaPem);
     }
     ```
   - добавить 14 фактов (каждый использует `NewProcess(docker, [declaration],
     etcd: gateway)`; факты 4, 5, 11, 13, 14 дополнительно передают
     `logger: logger`):
     1. `AbsentApiClientService_InjectsClientCertKeyAndCaEnv`:
        `var (gateway, cert, key, ca) = ValidApiTls();` декларация
        `Declaration(apiClient: true)`; `docker.InspectError = NotFound()`;
        `TickAsync` success; `docker.Created` содержит один spec; в
        `spec.Env`: `FLAG=on`, `APP_API__TLS__CLIENT_CERT == cert`,
        `APP_API__TLS__CLIENT_KEY == key`, `APP_API__TLS__CLIENT_CA_PEM == ca`;
        `spec.RestartPolicy == "unless-stopped"`; `Started == ["app"]`;
        `gateway.GetCalls > 0`.
     2. `RunningApiClientService_MissingInjectedEnv_ReplacesAndInjects`:
        `ValidApiTls()`; `docker.Containers["app"] = Running(actualEnv:
        ["FLAG=on"])` (без инжекта); `TickAsync` success; `Removed` один
        force, `Created` один, `Started` один; `Created.Single().Spec.Env`
        содержит все три инжектированных значения; reason проверяется в
        `ServiceDecisionTests` (здесь — факт пересоздания).
     3. `RunningApiClientService_MatchingInjectedEnv_DoesNotReplace`:
        `ValidApiTls()`; `actualEnv` = `["FLAG=on", "APP_API__TLS__CLIENT_CERT=" + cert,
        "APP_API__TLS__CLIENT_KEY=" + key, "APP_API__TLS__CLIENT_CA_PEM=" + ca]`;
        `Running(actualEnv: ...)`; `TickAsync` success; `Created`/`Removed`/
        `Started` пусты (нет зацикливания).
     4. `AbsentApiClientService_MissingClientCert_CreatesWithoutCertAndLogs`:
        `gateway = new FakeEtcdGateway(new Dictionary<string, string>())` (нет
        ключа клиента); `logger = new CapturingLogger<ManagedServiceProcess>()`;
        декларация `apiClient: true`; `TickAsync` success; `Created` один,
        `spec.Env` содержит `FLAG=on`, не содержит ни одного ключа
        `APP_API__TLS__*`; в `logger.Entries` есть Warning с `service=app`,
        `operation=client-cert-read`, `is missing`.
     5. `AbsentApiClientService_BrokenClientCert_CreatesWithoutCertAndLogs`:
        `gateway.Store["/workers/api_tls/clients/app"] = "{broken"`;
        также случай с валидным JSON, но битой PEM-парой (`ApiTlsJson.SerializeClient(new ApiTlsClientMaterial("SECRET-CERT", "SECRET-KEY", 1, "it"))`)
        — оба случая в одном факте/цикле; `Created` один, в env нет
        `APP_API__TLS_*`; Warning `operation=client-cert-read` с причиной
        `JSON is broken` / `PEM is invalid`; сообщения лога не содержат
        `SECRET-CERT`/`SECRET-KEY`; `TickAsync` success.
     6. `AbsentApiClientService_MissingClientCa_CreatesWithoutCertAndLogs`:
        `ValidApiTls()` даёт клиентский ключ, но в
        `gateway.Store[EtcdDomainKeys.CertKey]` положить
        `ApiTlsJson.SerializeServer(new ApiTlsServerMaterial(serverCert, serverKey, null, null, 1, "it"))`
        (или `client_ca_pem` отсутствует/битый) — два подслучая; `Created`
        один, env без `APP_API__TLS_*`; Warning `operation=client-ca-read`
        (`client_ca_pem is missing`/`invalid`); `TickAsync` success.
     7. `AbsentApiClientService_EtcdReadError_CreatesWithoutCertAndLogs`:
        `gateway.GetError = new EtcdUnreachableException("etcd down")`;
        декларация `apiClient: true`; `TickAsync` success; `Created` один,
        env без TLS; Warning `operation=client-cert-read` и причина
        `etcd down`; `Created`/`Started` есть.
     8. `NextTick_ClientCertAppears_ReplacesContainerToInject`: первый тик —
        `gateway` без клиентского ключа/CA (например, `ValidApiTls()` затем
        удалить `/workers/api_tls/clients/app`); `TickAsync` → `Created`
        без TLS env; затем положить валидные ключи (как в `ValidApiTls`);
        второй `TickAsync` → `Removed` один force, `Created` ещё один,
        `Started` ещё один; новый spec env содержит TLS-тройку; третий
        `TickAsync` → без новых операций (совпадение).
     9. `AdminPanelService_InjectsSettingsAndTlsEnv`: декларация
        `new ServiceDeclaration("adminpanel", "probe:dev", 1, ..., env,
        ApiClient: true)`; `ValidApiTls("adminpanel")`; дополнительно в
        `gateway.Store`: `SettingsKeys.AdminPanelPasswordHash = "$sha256$abc"`,
        `SettingsKeys.AdminPanelTlsCert = "PANEL-CERT"`,
        `SettingsKeys.AdminPanelTlsKey = "PANEL-KEY"`; `TickAsync` success;
        `Created.Single().Spec.Env` содержит
        `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` с значениями
        cert/key/ca и `ADMINPANEL_AUTH__PASSWORD_HASH == "$sha256$abc"`,
        `ADMINPANEL_TLS__CERT == "PANEL-CERT"`,
        `ADMINPANEL_TLS__KEY == "PANEL-KEY"`; дополнительно явные ассерты
        констант: `ServiceClientEnv.ClientCert("adminpanel").Should().Be(
        "ADMINPANEL_API__TLS__CLIENT_CERT")`,
        `ServiceClientEnv.ClientKey("adminpanel").Should().Be(
        "ADMINPANEL_API__TLS__CLIENT_KEY")`,
        `ServiceClientEnv.ClientCa("adminpanel").Should().Be(
        "ADMINPANEL_API__TLS__CLIENT_CA_PEM")` (N10).
     10. `NonApiClientService_DoesNotReadCertKeys_AndHasNoInjectedEnv`:
         декларация `Declaration(apiClient: false)` (имя `app`);
         `gateway = ValidApiTls()` (ключи есть, но сервису не нужны);
         `TickAsync` success; `Created` один; `spec.Env` содержит только
         `FLAG=on` (длина 1); `gateway.GetCalls == 0`.
     11. `Logs_DoNotLeakSecretValues`: `ValidApiTls()` + `logger`; успешный
         `TickAsync` (создание) — все сообщения лога не содержат
         `"BEGIN CERTIFICATE"`, `"BEGIN PRIVATE KEY"`, значений cert/key/ca;
         затем отдельный `gateway` с `Store["/workers/api_tls/clients/app"] =
         "{\"cert_pem\":\"SECRET-CERT\",\"key_pem\":\"SECRET-KEY\"}"` (битая
         PEM-пара) и `logger` — Warning есть, но сообщения не содержат
         `SECRET-CERT`/`SECRET-KEY`.
     12. `AdminPanelService_ApiClientFalse_InjectsSettingsWithoutTlsEnv`
         (N11a): декларация `new ServiceDeclaration("adminpanel",
         "probe:dev", 1, ..., env, ApiClient: false)`; `gateway = new
         FakeEtcdGateway(...)` с тремя ключами `SettingsKeys.AdminPanel*`
         (`$sha256$abc`, `PANEL-CERT`, `PANEL-KEY`) и без клиентского ключа;
         `TickAsync` success; `Created.Single().Spec.Env` содержит
         `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
         `ADMINPANEL_TLS__KEY` с этими значениями, не содержит ни одного
         ключа `ADMINPANEL_API__TLS__*`; `gateway.GetCalls == 3` (только
         настройки; TLS-тройка не читается при `api-client=false`).
     13. `AdminPanelService_ApiClientTrue_TlsUnavailable_StillInjectsSettings`
         (N11b): декларация `adminpanel` с `ApiClient: true`; в `gateway`
         только три ключа `SettingsKeys.AdminPanel*` (нет
         `/workers/api_tls/clients/adminpanel` и `/workers/api_tls/etcdnode`);
         `logger = new CapturingLogger<ManagedServiceProcess>()`; `TickAsync`
         success; `Created.Single().Spec.Env` содержит все три
         `ADMINPANEL_AUTH__*`/`ADMINPANEL_TLS__*`, не содержит
         `ADMINPANEL_API__TLS__*`; в `logger.Entries` есть Warning
         `operation=client-cert-read` (`is missing`).
     14. `AbsentApiClientService_ServerKeyMissingOrBroken_CreatesWithoutCertAndLogs`
         (N12): `ValidApiTls()` даёт валидный клиентский ключ; в первом
         подслучае удалить `gateway.Store[EtcdDomainKeys.CertKey]` — ожидать
         Warning `operation=client-ca-read` с причиной
         `/workers/api_tls/etcdnode is missing`; во втором подслучае положить
         `gateway.Store[EtcdDomainKeys.CertKey] = "{broken"` — ожидать
         Warning `operation=client-ca-read` с причиной
         `server API TLS JSON is broken`; в обоих: `Created` один, env без
         `APP_API__TLS__*`, `TickAsync` success, лог без секретов (для
         второго подслучая использовать отдельный `logger`/`gateway`).

7. `ServiceDecisionTests.cs` — добавить 5 фактов:
   1. `InjectedEnvMatching_IsNotDrift`: `Running(env: ["FLAG=on", "APP_API__TLS__CLIENT_CERT=cert"])`;
      `Decide(Declaration, "sha256:image-id", actual, new Dictionary<string,string> { ["APP_API__TLS__CLIENT_CERT"] = "cert" })`
      → `Action None`, `State "RUNNING"`, `Reason null`.
   2. `InjectedEnvMissing_Replaces`: `Running(env: ["FLAG=on"])`;
      ожидаемый инжект `{"APP_API__TLS__CLIENT_CERT":"cert"}` → `Action Replace`,
      `State "DRIFTED"`, `Reason` содержит `"injected-env"`.
   3. `InjectedEnvStale_Replaces`: `Running(env: ["FLAG=on", "APP_API__TLS__CLIENT_CERT=old"])`;
      ожидаемый инжект `{"APP_API__TLS__CLIENT_CERT":"new"}` → `Replace`,
      `Reason` содержит `"injected-env"`.
   4. `ExtraInjectedEnvNotExpected_IsNotDrift`: `Running(env: ["FLAG=on",
      "APP_API__TLS__CLIENT_CERT=cert", "APP_API__TLS__CLIENT_KEY=key"])`;
      `Decide(Declaration, "sha256:image-id", actual)` (без injectedEnv) →
      `None`/`RUNNING` (лишние инжектированные ключи не дрифт).
   5. `InjectedEnvOverridesDeclaredKey_IsNotDrift`: декларация с env
      `{"FLAG":"on","APP_API__TLS__CLIENT_CERT":"declared"}`; `actual` env
      `["FLAG=on","APP_API__TLS__CLIENT_CERT=injected"]`; ожидаемый инжект
      `{"APP_API__TLS__CLIENT_CERT":"injected"}` → `None`/`RUNNING`
      (декларативный ключ перекрыт и пропущен).

**TDD-фазы:**
- Красная (после задачи 0, до изменений кода задачи 2):
  - добавить 5 фактов `ServiceDecisionTests` (с 4-м аргументом `injectedEnv`)
    и 14 фактов `ManagedServiceProcessTests` (с конструктором, принимающим
    `IEtcdGateway`/`endpoints`, и ожидаемыми env-ключами `APP_API__TLS__*`)
    до изменения `ServiceDecision.cs`/`ManagedServiceProcess.cs`/создания
    `ServiceClientEnv.cs`;
  - команда:
    `dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --filter "FullyQualifiedName~ManagedServiceProcessTests|FullyQualifiedName~ServiceDecisionTests" > /tmp/datacluster-stage7-red-inject.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-red-inject.log`
  - ожидается ненулевой `EXIT=1` и ошибки компиляции: `CS1501: No
    overload for method 'Decide' takes 4 arguments` (новые факты
    `ServiceDecisionTests`) и `CS7036: There is no argument given that
    corresponds to the required parameter 'etcd'`/`CS1501` (новые вызовы
    конструктора `ManagedServiceProcess`); summary тестов может отсутствовать
    из-за ошибки сборки. (Если реализация уже частично добавлена с
    заглушками — красная фаза фиксируется падением новых фактов: в
    `Created.Spec.Env` нет `APP_API__TLS__CLIENT_CERT`, а
    `ServiceDecision` возвращает `None`/`RUNNING` вместо `Replace`/`DRIFTED`.)
  - существующие 12 `ManagedServiceProcessTests` и 10 `ServiceDecisionTests`
    после обновления конструктора должны оставаться зелёными (кроме новых
    фактов).
- Зелёная: после пп. 1–6:
  - фильтр `ManagedServiceProcessTests` — 26 passed / 0 failed / 0 skipped
    (12 + 14);
  - фильтр `ServiceDecisionTests` — 15 passed / 0 failed / 0 skipped
    (10 + 5);
  - полный `EtcdNode.UnitTests` после Release-сборки — 511 passed / 0 failed
    / 0 skipped (492 + 14 + 5);
  - `ApiTlsProcessTests` 11 без изменений; `DiscoveryHandlerTests` 5,
    `PasswordHandlerTests` 12 без изменений.

**Негативные/граничные:** `ServiceClientEnvReader` не логирует значения и
не бросает исключений на отказ чтения/парсинга; `GetError` действует на
все чтения; при отсутствии клиентского ключа/CA TLS-тройка не инжектируется
целиком; настройки `adminpanel` инжектируются независимо; инжект перекрывает
декларацию и в сверке декларативный ключ пропускается; `api-client=false` и
не `adminpanel` — `GetCalls == 0`; `FakeServiceDocker.ImageId` исправлен,
чтобы второй тик не давал ложный `image-id`-дрифт; `TickAsync` при
отсутствии/битом ключе возвращает успех (docker-операция выполнена),
предупреждения в логе; секреты не попадают в `CapturingLogger`.

**Проверка:** команды выше; `grep -n '_API__TLS__CLIENT_' src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` — 3 метода (`ClientCert`/`ClientKey`/`ClientCa`; литералов `ADMINPANEL_API__TLS*` в этом файле нет — они строятся через `Prefix`); `grep -n 'ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY' src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` — 3 константы; точные имена `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` проверяются юнит-ассертами факта 9 в `ManagedServiceProcessTests.cs`; `grep -n 'injected-env' src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs` — 1; `grep -n 'new ManagedServiceProcess' -A 10 src/DataCluster.EtcdNode.App/Program.cs` — есть `IEtcdGateway` и `localEndpoints`; `git diff --check`.

**Критерий готовности/провала:** готово — 26/15/511 зелёные, инжект при
create/replace, отсутствие/битый ключ создаёт без серта с логом и повтором,
совпадающий/лишний инжект не вызывает replace, отсутствие/устаревание
вызывает replace `injected-env`, секреты не в логе; провал — зацикленный
replace, отсутствие инжекта при create/replace, падение существующих
тестов, утечка секретов, изменение файлов вне списка.

### Задача 3 — живые интеграционные тесты: инжект env сервиса и политика контейнеров (после задачи 2)

**Цель:** подтвердить на живом контуре (свежий образ EtcdNode), что
e-services инжектирует клиентский серт/ключ/CA в env сервиса
`api-client=true`, а managed-контейнер EtcdNode не имеет docker
restart-политики, managed-сервис сохраняет `unless-stopped`.

**Файлы:**
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs`.

**Не менять:** `EtcdNodeEnvironment.cs`, `EtcdNodeLiveLeaderEnvironment.cs`,
`ApiTlsLiveTests.cs`, `ApiSectionsTests.cs`, фикстуры этапов 3–5, продовый
код.

**Точный состав изменений:**

1. `EtcdNodeServicesEnvironment.cs`:
   - в `DockerInspectDto` (строки 636–642) добавить свойство
     `public DockerHostConfigDto HostConfig { get; set; } = new();`;
   - добавить классы рядом с DTO (после `DockerInspectDto` или в конце
     файла):
     ```csharp
     public sealed class DockerHostConfigDto
     {
         public DockerRestartPolicyDto RestartPolicy { get; set; } = new();
     }

     public sealed class DockerRestartPolicyDto
     {
         public string Name { get; set; } = "";
     }
     ```
   Остальные методы/teardown/сценарии не менять.
2. `ManagedServicesLiveTests.cs`:
   - добавить `using DataCluster.EtcdNode.Core.Services;` и
     `using DataCluster.EtcdNode.Core.Tls;` (для `ServiceClientEnv` и
     `ApiTlsJson`);
   - в существующем `Leader_CreatesAndStartsService` (строки 14–48) после
     `inspect.Config.Env.Should().Contain($"SCENARIO={name}");` (строка 41)
     добавить:
     ```csharp
     inspect.HostConfig.RestartPolicy.Name.Should().Be("unless-stopped",
         "managed service policy is preserved (06-node-supervision.md §5)");
     ```
   - добавить факт (после `Leader_CreatesAndStartsService`):
     ```csharp
     [Fact]
     public async Task Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv()
     {
         await env.ResetScenarioAsync("inject");
         var name = env.ServiceName("inject");
         try
         {
             await env.PutServiceDeclarationAsync(
                 name, EtcdNodeServicesEnvironment.ProbeImage,
                 EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
             await EtcdNodeServicesEnvironment.PollUntilAsync(
                 async () => await env.ServiceRunningAsync(name), "service Running");

             var clientKey = $"/workers/api_tls/clients/{name}";
             await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
             {
                 var ct = TestContext.Current.CancellationToken;
                 var read = await env.Gateway.GetAsync(env.Endpoint, clientKey, ct);
                 var parsed = read.IsSuccess && read.Value is not null
                     ? ApiTlsJson.ParseClient(read.Value.Value) : null;
                 var serverRead = await env.Gateway.GetAsync(
                     env.Endpoint, EtcdDomainKeys.CertKey, ct);
                 var server = serverRead.IsSuccess && serverRead.Value is not null
                     ? ApiTlsJson.ParseServer(serverRead.Value.Value) : null;
                 if (parsed is null || server?.ClientCaPem is null)
                     return false;
                 var inspect = await env.TryInspectServiceAsync(name);
                 var values = inspect?.Config.Env;
                 return values is not null
                     && values.Contains($"{ServiceClientEnv.ClientCert(name)}={parsed.CertPem}")
                     && values.Contains($"{ServiceClientEnv.ClientKey(name)}={parsed.KeyPem}")
                     && values.Contains($"{ServiceClientEnv.ClientCa(name)}={server.ClientCaPem}");
             }, "injected client cert/key/CA env in service container");

             var inspect = await env.InspectServiceAsync(name);
             inspect.Config.Env.Should().Contain($"SCENARIO={name}");
             inspect.HostConfig.RestartPolicy.Name.Should().Be("unless-stopped");
         }
         finally
         {
             await env.CleanupScenarioAsync("inject");
         }
     }
     ```
     (Имя сервиса `name` содержит префикс `etcdn-svc-<tag>-svc-inject` и
     дефисы; `ServiceClientEnv.ClientCert(name)` даёт
     `ETCDN_SVC_<TAG>_SVC_INJECT_API__TLS__CLIENT_CERT` и т. д. — проверка
     общего правила `<PREFIX>` на живом контейнере; `CleanupScenarioAsync`
     удаляет декларацию, ключ серта, контейнер, тома; фикстура в teardown
     чистит `/settings/`, `/etcd/`, `/workers/api_tls/`, контейнеры/тома/сеть
     и снимает телеметрию `/tmp/datacluster-etcdn-services-<tag>/`.)
3. `SingleLeaderTests.cs`: в `OneLeaderAgent_...` внутри цикла по
   `managedKs` после проверок портов (строки 65–77) добавить:
    ```csharp
    var restartPolicy = (await env.DockerCliAsync(
        $"inspect --format \"{{{{.HostConfig.RestartPolicy.Name}}}}\" etcd-node-{k}")).Trim();
    restartPolicy.Should().BeOneOf(new[] { "", "no" },
        $"managed etcd-node-{k} must have no docker restart policy (06-node-supervision.md §5)");
    ```
   (перегрузка `BeOneOf(IEnumerable<string>, because)`; вызов с тремя
   строками `BeOneOf("", "no", "because")` в FluentAssertions 7.2.1 трактует
   третью строку как ещё одно допустимое значение — N14; существующую
   строку `SingleLeaderTests.cs:157` не менять, чтобы не расширять дифф).
   (managed-узлы создаются живым лидером через `PlainEtcdNodeDriver` в
   тестовом контейнере; после задачи 1 политика `"no"`; external-тест
   (на базе `b81e26c` — строки 156–157) остаётся регрессией `""`/`"no"`.)

**TDD-фазы:**
- Подготовка каталога артефактов (выполнить до красной команды задачи 3;
  без этого перенаправление в `/tmp/datacluster-stage7-checks/` упадёт до
  запуска `dotnet`, а `DOCKER_CONFIG` будет указывать на несуществующий
  каталог — N15):
  ```
  mkdir -p /tmp/datacluster-stage7-checks/docker-config
  ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage7-checks/docker-config/cli-plugins
  ```
- Красная (в начале задачи 3, до `E2ePrepare` задачи 3: локальный образ
  `datacluster/etcdnode:dev` ещё от предыдущей приёмки/базы `b81e26c`, код
  задач 1–2 уже в дереве, но в образ не упакован):
  ```
  NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --filter "FullyQualifiedName~ManagedServicesLiveTests.Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv|FullyQualifiedName~SingleLeaderTests.OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim" > /tmp/datacluster-stage7-checks/red-task3-live.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/red-task3-live.log
  ```
  (обязательный env-префикс — тот же, что в зелёной фазе и §6, записан
  литерально при самой команде, не `export` — N16).
  — ожидается 2 failed / 0 passed (`EXIT=1`): новый тест
  `Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv` падает по
  таймауту `TimeoutException: injected client cert/key/CA env in service
  container was not reached within 30 s` (в `Config.Env` контейнера сервиса
  нет инжектированных ключей); дополненный ассерт
  `SingleLeaderTests.OneLeaderAgent_...` падает:
  `Expected restartPolicy to be one of {"", "no"} because managed etcd-node-1 must have no docker restart policy (06-node-supervision.md §5), but found "unless-stopped".`
  (FluentAssertions 7.2.1 выводит `because`-хвост переданного
  `BeOneOf(IEnumerable<string>, because)`; для другого `k` меняется номер
  узла — N14).
  (образ базы ставит `unless-stopped`). Красный лог сохраняется как артефакт;
  если образ уже был пересобран после задач 1–2, красный прогон выполняется
  на образе, собранном из `b81e26c` (до `E2ePrepare` задачи 3), иначе
  зелёная фаза ниже не доказывает изменение.
- Зелёная (в задаче 3, собственными командами): Release-сборка →
  `DataCluster.E2ePrepare` (пересобирает образ из кода задач 1–2) → тесты
  `--no-build`:
  ```
  NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage7-checks/task3-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/task3-build-release.log
  NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage7-checks/task3-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/task3-e2eprepare.log
  NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~ManagedServicesLiveTests" > /tmp/datacluster-stage7-checks/task3-managed-services.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/task3-managed-services.log
  NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~ApiTlsLiveTests" > /tmp/datacluster-stage7-checks/task3-api-tls.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/task3-api-tls.log
  NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~SingleLeaderTests" > /tmp/datacluster-stage7-checks/task3-single-leader.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/task3-single-leader.log
  ```
  — `task3-build-release.log`: 0 ошибок/0 предупреждений, `EXIT=0`;
  `task3-e2eprepare.log`: три образа, `[PHASE]` с таймингом, `EXIT=0`;
  `task3-managed-services.log`: `ManagedServicesLiveTests` — 7 passed / 0
  failed / 0 skipped; `task3-api-tls.log`: `ApiTlsLiveTests` — 6/0/0
  (регрессия); `task3-single-leader.log`: `SingleLeaderTests` — 2/0/0
  (существующий живой тест с новым ассертом). Полная интеграционная серия —
  93 passed / 0 failed / 0 skipped — выполняется в задаче 4 после свежих
  Release-сборки/`E2ePrepare` (повторный гейт, не отменяет зелёную фазу
  задачи 3). При провале после задач 1–2 — разбор логов/телеметрии, не
  ослабление теста.

**Негативные/граничные:** тест только читает etcd и docker-inspect, пишет
декларацию/ключи своим `ObjectPrefix`; `ResetScenarioAsync`/`CleanupScenarioAsync`
чистят свои объекты; `PollUntilAsync` использует существующий дедлайн 30 с
(новых бюджетов нет); тест не зависит от порядка (коллекция
`DisableParallelization = true`, сценарий сбрасывает свой префикс);
PEM-значения в env сравниваются как есть (docker inspect возвращает
многострочное значение в одном элементе `KEY=value`); секреты в лог теста
не печатаются.

**Проверка:** команды выше; `grep -n 'HostConfig' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs` — DTO; `grep -n 'Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` — 1; `grep -n 'RestartPolicy.Name' src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs` — 2 (существующая строка на базе — 156 + новая); `grep -n 'RestartPolicy.Name' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` — 2 (в `Leader_CreatesAndStartsService` и в новом тесте); итого 4, а не 2 (N9); `git diff --check`.

**Критерий готовности/провала:** готово — живой инжект cert/key/CA
подтверждён, managed-сервис `unless-stopped`, managed EtcdNode `"no"`/`""`,
полная интеграция 93/0/0; провал — таймаут инжекта/неверные значения env,
политика managed `unless-stopped`, падение существующих живых тестов,
остатки контейнеров/сетей/томов после серии.

### Задача 4 — сквозная сверка, гейты и зачистка (после задачи 3)

**Цель:** подтвердить этап 7 гейтом EtcdNode-кода (AGENTS.md),
счётчиками §3.5, границами §1.3 и чистотой прогонов; исправить в рамках
этапа только то, что выявлено этими проверками (без расширения скоупа).

**Файлы:** правок продукта/тестов не планируется; артефакты прогонов —
`/tmp/datacluster-stage7-checks/` и `/tmp/datacluster-etcd*` (телеметрия
фикстур); единственный документ этапа — `stage-7/plan.md` (и отчёт ревью
`stage-7/review.md`, который пишет ревьюер).

**Шаги:**
1. Сверка канон ↔ код чтением: `01-agent.md` §2 ↔ `ServiceClientEnvReader`/
   `ManagedServiceProcess`; `e-services.md` §3–§5 ↔ `ManagedServiceProcess`/
   `ServiceDecision`/`Program.cs`; `adminpanel/01` §8 ↔ имена
   `ServiceClientEnv`/`ManagedServiceProcessTests`; `00` §7 ↔ чтение
   `/settings/adminpanel/**`; `06` §5 ↔ `EtcdNodeDriver.cs` (текстовый якорь
   `RestartPolicy: "no"`), `ManagedServiceProcess.cs` (текстовый якорь
   `RestartPolicy: "unless-stopped"` — номер строки после задачи 2 не
   фиксировать), `DockerEngine.cs` (текстовый якорь
   `spec.RestartPolicy ?? "unless-stopped"`), `SeedSpecBuilder.cs` (оба
   `BuildSpec`, текстовый якорь `RestartPolicy: "no"`),
   `deploy/etcd/docker-compose.yml` (отсутствие `restart:`), `BuildServiceBody`.
2. Выполнить гейты §6 по порядку (команды — отдельными вызовами, вывод
   полностью в файлы `/tmp/datacluster-stage7-checks/gate-*.log`, env-префикс
   литерально при команде, не `export`).
3. Проверить счётчики: EtcdNode unit 511, EtcdNode integration 93,
   StartupPanel unit 111, прочие серии — базовые 126/70/82/28/96; в каждом
   логе одна компактная строка
   `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` и `EXIT=0`.
4. Проверить зачистку: после интеграционной серии `docker ps -a` — без
   контейнеров прогона; сети/тома прогона удалены; телеметрия
   `/tmp/datacluster-etcdn-it-*`, `/tmp/datacluster-etcdl-it-*`,
   `/tmp/datacluster-etcds-it-*`, `/tmp/datacluster-etcdn-services-*`,
   `/tmp/datacluster-etcdm-it-*` снята; при падении — не перезапускать до
   анализа логов (AGENTS.md/TESTS.md §2–§5), оформить как дефект/вопрос
   лиду.
5. `git status --short` и `git diff --check`; границы §6 п.1; grep-гейты §6.

**TDD-фазы:** не применимо (проверочная задача); красная фаза — провал
любого гейта/счётчика/границы, зелёная — все гейты и счётчики совпали.

**Проверка:** результаты команд §6 в логах; критерий готовности/провала:
готово — все гейты `EXIT=0`, счётчики совпали, зачистка чистая, границы
соблюдены; провал — любой ненулевой код, ненулевые `Failed`/`Skipped`,
расхождение счётчиков, остатки контейнеров/сетей/томов или выход за
границы диффа (остановиться и доложить лиду).

### Задача 5 — исправление нестабильного теста `ManagedServicesLiveTests.RemovingDeclaration_KeepsServiceAndClientCert` (после задачи 4)

Пункт внесён лидом после гейта задачи 4 по TESTS.md §5; вносит его отдельный
субагент — не автор плана и не автор кода.

**Файл (единственный изменяемый):**
`src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`
— существующий тест `RemovingDeclaration_KeepsServiceAndClientCert` (строки
220–250; ассерт `containerAfterDelete.State.Running.Should().BeTrue(...)` —
строка 243).

**Причина (гонка теста, не флак рантайма и не дефект продукта).** На первом
тике лидера e-services создаёт контейнер сервиса с `api-client=true` без
клиентского серта; на следующем тике `f-api-tls` выпускает серт, и e-services
по правилу `injected-env` задачи 2 штатно заменяет контейнер
(`remove force` → `create` → `start`). Удаление декларации контейнер не
удаляет, а `replace` по `injected-env` — штатное поведение канона
(`arch/etcdnode/processes/e-services.md` §4–§5). Тест после
`DeleteServiceDeclarationAsync` (строка 238) сразу делает одиночный
`InspectServiceAsync` (строка 239) без ожидания и попадает в окно замены:
контейнер уже создан, но ещё не запущен → `State.Running == false`.
На базе этапа 6 такого `Replace` не было, поэтому тест был стабилен; гонка
проявилась из-за нового поведения инжекта/`injected-env`, а не из-за
нестабильности рантайма.

**Доказательство из логов/телеметрии (полный анализ без перезапуска,
отчёт `task-4-report.md`):**
- прогон гейта: `/tmp/datacluster-stage7-checks/gate-integration-etcdnode.log`
  — `Failed! - Failed: 1, Passed: 92, Skipped: 0, Total: 93`, `EXIT=1`;
  упал `ManagedServicesLiveTests.RemovingDeclaration_KeepsServiceAndClientCert`:
  `Expected containerAfterDelete.State.Running to be True because declaration removal is not a destructive action, but found False.`
  (строка 243, длительность 2 с);
- лог лидера `/tmp/datacluster-etcdn-services-55a6776a/etcdn-svc-55a6776a-node1.log`:
  строка 4366 `service=etcdn-svc-55a6776a-svc-removal state=ABSENT` — первый
  тик e-services по новой декларации; строка 4376
  `warn: … ManagedServiceProcess … service=etcdn-svc-55a6776a-svc-removal operation=client-cert-read reason=/workers/api_tls/clients/etcdn-svc-55a6776a-svc-removal is missing`
  — контейнер создан **без** клиентского серта;
- на следующем тике лидера `f-api-tls` выпускает серт (тест ждёт его появления
  в etcd, строки 231–236), затем e-services видит доступный материал и
  отсутствие инжектированного env → `ServiceDecision` `DRIFTED` с причиной
  `injected-env` → `Replace` (`remove force` → `create` → `start`,
  `ManagedServiceProcess.cs:123–133`); в логе node1 других `warn/fail/crit` в
  окне 4300–4700 нет — docker-отказа нет;
- косвенно: в том же прогоне у сценария `inject` предупреждения
  `client-cert-read … is missing` нет (строка 4204 только `state=ABSENT`),
  а у `removal` — есть.

**Суть правки.** После `DeleteServiceDeclarationAsync(name)` (строка 238)
вместо одиночного `InspectServiceAsync(name)` (строка 239) дождаться
завершения возможной замены/стабилизации контейнера поллингом существующим
`EtcdNodeServicesEnvironment.PollUntilAsync` (дедлайн 30 с — существующий
бюджет, `EtcdNodeServicesEnvironment.cs:403–413`; новых численных бюджетов не
вводить): предикат — docker-inspect этого же контейнера (`env.ServiceRunningAsync(name)`
или `env.TryInspectServiceAsync(name)` с проверкой `State.Running == true`;
отсутствие контейнера в окне `remove`→`create` даёт `false`, не исключение).
После поллинга — повторный `InspectServiceAsync(name)` и прежние проверки
строк 243–244 без ослабления:
`containerAfterDelete.State.Running.Should().BeTrue("declaration removal is not a destructive action")`
и `certAfterDelete.Value.Should().NotBeNull("client cert outlives its declaration")`.
Никакого фиксированного `Task.Delay`/
`Thread.Sleep`; тест не удаляется, не ослабляется, `skip`/`Ignore`/ретраи
вместо исправления запрещены.

**Счётчики.** Число тестов не меняется: `ManagedServicesLiveTests` остаётся 7,
интеграционная серия EtcdNode — 93; юнит-серии не затрагиваются (511/111 и
прочие базовые).

**TDD-фазы:** не применимо (исправление гонки существующего теста);
подтверждение — зелёный прогон ниже.

**Проверка (после правки):** свежая Release-сборка
(`dotnet build src/DataCluster.slnx -c Release`, 0 ошибок / 0 предупреждений,
`EXIT=0`), затем полный интеграционный прогон EtcdNode `--no-build`
(команда §6 п.6, лог `/tmp/datacluster-stage7-checks/gate-integration-etcdnode.log`)
— ровно `Failed: 0, Passed: 93, Skipped: 0, Total: 93`, `EXIT=0`; телеметрия и
зачистка по §6 п.6–7; `git diff --check`.

**Ревью:** после исправления нестабильного теста — ПОЛНОЕ код-ревью этапа 7
заново: весь дифф задачи, а не только правка теста (REVIEW.md §5.6); отчёт —
`stage-7/review.md` (перезаписывается).

**Критерий готовности/провала:** готово — тест ждёт стабилизации контейнера
поллингом без фиксированного sleep, проверки «контейнер и клиентский серт
сохраняются» не ослаблены, счётчик 93 неизменен, полный интеграционный прогон
93/0/0, полное код-ревью этапа 7 пройдено; провал — удаление/ослабление
теста, `skip`/`Ignore`/ретраи, фиксированный sleep, изменение бюджетов,
провал прогона 93/0/0 или отсутствие полного ревью этапа.

## 6. Проверки (гейты)

Этап кодовый: гейт EtcdNode-кода (AGENTS.md) — три серии; сборка и тесты
ВСЕГДА двумя отдельными командами, тесты только с `--no-build`, env-префикс
при самой команде (не `export`). Все длинные прогоны — в фоне, вывод
полностью в файл (`cmd > лог-файл 2>&1`), анализ из файла; таймауты ожиданий
≤ 30 с; бюджеты не менять.

Каталог артефактов: `/tmp/datacluster-stage7-checks` (создать:
`mkdir -p /tmp/datacluster-stage7-checks/docker-config` и
`ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage7-checks/docker-config/cli-plugins`).
Env-префикс (в каждой команде ниже записан литерально при самой команде,
не `export`):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`.

1. **Границы:** `git diff --name-status b81e26c -- arch/ src/ deploy/ docker/`
   — ровно 22 пути (M/A):
   - `arch/adminpanel/01-architecture.md` (M)
   - `arch/adminpanel/02-etcd-contract.md` (M)
   - `arch/etcdnode/00-etcd-contract.md` (M)
   - `arch/etcdnode/01-agent.md` (M)
   - `arch/etcdnode/processes/e-services.md` (M)
   - `arch/etcdnode/processes/f-api-tls.md` (M)
   - `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` (M)
   - `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` (M, только
     комментарий)
   - `src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` (A)
   - `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` (M)
   - `src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs` (M)
   - `src/DataCluster.EtcdNode.App/Program.cs` (M)
   - `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` (M)
   - `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs` (M)
   - `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/SeedSpecBuilderTests.cs` (A)
   - `deploy/etcd/docker-compose.yml` (M)
   - `src/tests/DataCluster.EtcdNode.UnitTests/Services/ManagedServiceProcessTests.cs` (M)
   - `src/tests/DataCluster.EtcdNode.UnitTests/Services/ServiceDecisionTests.cs` (M)
   - `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs` (M)
   - `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` (M)
   - `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs` (M)
   В `arch/`/`src/`/`deploy/`/`docker/` больше ничего нет. Отдельно
   `git diff --name-status b81e26c -- docs/superpowers/2026-12-20-etcd-gateway/stage-7`
   — ровно `A .../stage-7/plan.md` и `A .../stage-7/review.md` (либо в
   `git status --short` — дополнительно только эти документы; `stage-6/`
   и `src/.idea/` — чужие, не трогать/не коммитить). Проверка неизменности
   чужих областей:
   `git diff --name-only b81e26c -- src/DataCluster.AdminPanel.* src/DataCluster.EtcdNode.App/Api src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs src/DataCluster.EtcdNode.Core/Etcd/ServiceCatalog.cs src/DataCluster.EtcdNode.App/Options.cs docker src/tests/DataCluster.Shared.Docker.UnitTests`
   — пусто; `git diff --name-only b81e26c -- src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryHandlerTests.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs`
   — пусто.
2. **Канон и код (grep):**
   - `grep -n 'серты сервисов агент не читает' arch/etcdnode/01-agent.md`
     — пусто (противоречие снято; фраза разорвана между строками 62–63,
     поэтому длинный grep с «клиентские» не используется — N6);
     `grep -n 'серты сервисов читают только лидерские процессы'
     arch/etcdnode/01-agent.md` — 1 (фраза на одной строке);
   - `grep -n 'ADMINPANEL_API__TLS__CLIENT_CERT\|ADMINPANEL_API__TLS__CLIENT_KEY\|ADMINPANEL_API__TLS__CLIENT_CA_PEM\|ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY'
     arch/adminpanel/01-architecture.md` — все 6 имён; `grep -n 'вопрос 8\.1\|вопрос 8\.2'
     arch/adminpanel/01-architecture.md arch/adminpanel/02-etcd-contract.md`
     — пусто;
   - `grep -n 'injected-env\|ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY'
     arch/etcdnode/processes/e-services.md` — все;
   - `grep -n 'RestartPolicy: "no"' src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
     — 1; `grep -n 'RestartPolicy: "no"' src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs`
     — 2 (оба `BuildSpec`); `grep -n 'restart:' deploy/etcd/docker-compose.yml`
     — пусто; `grep -n 'RestartPolicy: "unless-stopped"' src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs`
     — 1; `grep -n 'RestartPolicy' src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
     — только строка 129 (в Swarm-шаблоне нет; комментарий однострочный,
     сдвига нет — N8);
   - `grep -n '_API__TLS__CLIENT_' src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs`
     — 3 метода (`ClientCert`/`ClientKey`/`ClientCa`); литералов
     `ADMINPANEL_API__TLS*` в файле нет — имена строятся через `Prefix`;
     `grep -n 'ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY'
     src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` — 3 константы;
     точные имена `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`
     проверяются юнит-ассертами факта 9 `ManagedServiceProcessTests.cs` (N10);
     `grep -n 'injected-env' src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs`
     — 1; `grep -n 'new ManagedServiceProcess' -A 10 src/DataCluster.EtcdNode.App/Program.cs`
     — есть `IEtcdGateway` и `localEndpoints`;
   - `grep -n 'HostConfig' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`
     — DTO; `grep -n 'Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv'
     src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`
     — 1; `grep -n 'RestartPolicy.Name' src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs`
     — 2 (существующая строка на базе — 156 + новая); `grep -n 'RestartPolicy.Name'
     src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`
     — 2 (в `Leader_CreatesAndStartsService` и в новом тесте); итого 4, а не
     2 (N9).
3. **Сборка:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage7-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-build-release.log
   ```
   — 0 ошибок, 0 предупреждений, `EXIT=0`. При недоступности
   `api.nuget.org` — допустимо добавить
   `-p:RestoreConfigFile=/tmp/datacluster-stage7-checks/NuGet.offline.config -p:NuGetAudit=false`
   с локальным конфигом в `/tmp` (файлы репозитория не меняются, ожидаемый
   результат тот же; факт обхода — в журнал).
4. **Юнит-серии** (отдельными командами, `--no-build`, после сборки; для
   каждой — свой лог и `EXIT=$?`; env-префикс — литерально перед `dotnet`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log
   ```
   Ожидаемые счётчики: Shared.Etcd 126, EtcdNode 511, Shared.Core 70,
   Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 111.
   Фактический вывод .NET 11 (MTP) — одна компактная строка
   `Passed!  - Failed:     0, Passed: N, Skipped:     0, Total: N, Duration: ... - <dll> (net11.0)`
   и `EXIT=0` в последней строке лога; в каждом логе ровно одна строка
   результата `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N`
   (`Passed` = `Total` = 126/511/70/82/28/96/111, `Failed: 0`,
   `Skipped: 0`); строк `Failed!`/`Passed!` с иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage7-checks/gate-unit-*.log`
   — ровно по одной строке `Passed!` на лог с ожидаемыми счётчиками.
5. **E2ePrepare:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage7-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-e2eprepare.log
   ```
   — три образа (`datacluster/etcdnode:dev`,
   `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`), строки
   `[PHASE]` с таймингом, `EXIT=0`.
6. **Интеграционная серия EtcdNode:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage7-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage7-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage7-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage7-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-checks/gate-integration-etcdnode.log
   ```
   — одна компактная строка результата
   `Passed!  - Failed:     0, Passed:    93, Skipped:     0, Total:    93, Duration: ... - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`
   (`Failed: 0`, `Passed: 93`, `Skipped: 0`, `Total: 93`), `EXIT=0`;
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage7-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` с этими числами; база после этапа 6 — 92
   теста (фактическая база задачи 1); новый 1 живой тест добавляет несколько
   секунд (ожидаемая длительность — в пределах 5 мин; при длительности
   > 5 мин — онлайн-анализ логов по TESTS.md §2, не перезапуск).
   Телеметрия: артефакты фикстур в `/tmp/datacluster-etcdn-it-*`,
   `/tmp/datacluster-etcdl-it-*`, `/tmp/datacluster-etcds-it-*`,
   `/tmp/datacluster-etcdn-services-*`, `/tmp/datacluster-etcdm-it-*`;
   зачистка контейнеров/сетей/томов после серии (AGENTS.md) — проверить
   `docker ps -a`, `docker network ls`, `docker volume ls` на отсутствие
   объектов прогона (own-only: чужие контейнеры/тома не трогать).
7. **Зачистка/наблюдения:** после каждой серии дождаться финальной строки и
   зачистить; упавший сценарий сохраняет контейнеры/тома/сети для разбора;
   повторный запуск упавшего теста — только после анализа логов и
   формулировки причин (AGENTS.md/TESTS.md §5); о нестабильном тесте —
   доклад лиду и запись в план отдельным пунктом (TASKS.md §7, TESTS.md §5).
8. **Бюджеты:** новых численных бюджетов нет; `Options.cs` не менялся
   (`git diff b81e26c -- src/DataCluster.EtcdNode.App/Options.cs` пусто;
   `ScanIntervalSec = 5` строка 85, `NodeBootSec = 100` строка 91);
   e-services использует существующий gateway с таймаутом 7.5 с
   (`Program.cs:102–103`); живые тесты используют существующий
   `PollUntilAsync` с дедлайном 30 с (`EtcdNodeServicesEnvironment.cs:403–413`);
   TTL 15 с/keepalive 5 с не менялись.
9. **Скипы/секреты/TODO:** во всех логах прогонов одна компактная строка
   `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` с `Failed: 0`,
   `Skipped: 0`, `Passed` = `Total` = ожидаемому счётчику (126/511/70/82/
   28/96/111; 93), `EXIT=0`; строк `Failed!`/`Passed!` с иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage7-checks/gate-unit-*.log /tmp/datacluster-stage7-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` на лог; `grep -rn 'ETCDNODE_ETCD_PASSWORD' src/`
   — пусто; в диффе `src/**` нет логирования значений `cert_pem`/`key_pem`/
   `client_ca_pem`/`passwordHash` (проверить grep по `ServiceClientEnv.cs`,
   `ManagedServiceProcess.cs`: логируются только `Name`, `Operation`,
   `Reason`); `git diff b81e26c -- src | grep -E '^\+.*(TODO|FIXME)'` —
   пусто; `git diff --check` — без ошибок.
10. **Ревью:** план принят до правок; после правок — ревью diff; любая
    правка после апрува аннулирует его.

## 7. Риски и непроверенное

1. **`null` в `RestartPolicy` не снимает политику.** Последствие: managed
   Plain остаётся `unless-stopped`, docker сам поднимает остановленный узел
   в обход repair. Обнаружение: тест `PlainEnsureNode_HasNoDockerRestartPolicy`
   (красный на базе: `"unless-stopped"`), живой ассерт `SingleLeaderTests`.
   Митигация: явное `"no"` в `EtcdNodeDriver.cs:129`; `Shared.Docker` default
   не менять.
2. **Swarm-сервис и рестарт задач.** `BuildServiceBody` не задаёт
   `RestartPolicy`; Docker Swarm сам перезапускает задачи сервиса при
   выходе, что не является полем `HostConfig.RestartPolicy`. Этап 7 не
   меняет Swarm-код; тест фиксирует `Template.RestartPolicy == null`.
   Если канон/приёмка потребует иного поведения Swarm — это отдельное
   решение вне этапа 7.
3. **Seed/external — решение лида (2026-12-24).** `SeedSpecBuilder` и
   `deploy/etcd` дают seed `unless-stopped`, что противоречит §3.5/06 §5;
   по решению лида этап 7 исправляет оба `BuildSpec` (`RestartPolicy: "no"`),
   добавляет юнит-тест StartupPanel (`SeedSpecBuilderTests`, +1) и удаляет
   `restart` из `deploy/etcd/docker-compose.yml:25`. Обнаружение: красный
   `SeedSpecBuilderTests` (до правки) и grep-гейты; живой compose-прогон
   этапа 7 не выполняет (приёмка панели — этап 13). Правка
   `SeedSpecBuilder.cs` пересекается с треком A (этапы 8–9 также меняют env
   seed'а) — трек A идёт после/мержит с учётом этапа 7 (§9). External-
   контейнеры поставки/тестов уже без политики (Testcontainers; ассерт
   `SingleLeaderTests.cs:156–157`).
4. **Имена env для `/settings/adminpanel/**` — решение лида (2026-12-24).**
   В спеке §5.2 имена не названы, а §4.5/`adminpanel/02` §2 оставляют ключи
   в чтении через API; по решению лида этап 7 следует канону (`00` §7,
   `adminpanel/01` §4–§5, §8) и фиксирует имена по конвенции
   `AdminPanelEnvironmentSource` (`ADMINPANEL_<NAME__...>` →
   `AdminPanel:<Name>:...`, `AdminPanelEnvironmentSource.cs:7–14,48–52`):
   `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
   `ADMINPANEL_TLS__KEY`. Имена в одном месте (`ServiceClientEnv`), задача 0
   фиксирует их в каноне; открытого вопроса нет. Риск для этапов 10–11:
   панель должна читать именно эти имена из env (контракт зафиксирован
   задачей 0).
5. **Инжект и дрифт: зацикливание или потеря серта.** Если сравнивать
   фактические env с декларацией целиком, инжектированные ключи дадут
   вечный `env`-дрифт и пересоздание каждый тик; если не сравнивать
   ожидаемый инжект, контейнер, созданный без серта, никогда не получит
   появившийся позже/перевыпущенный серт. Митигация: `ServiceDecision`
   сравнивает только декларативные ключи (кроме перекрытых инжектом) +
   актуальные ожидаемые инжектированные значения; тесты
   `RunningApiClientService_MatchingInjectedEnv_DoesNotReplace`,
   `ExtraInjectedEnvNotExpected_IsNotDrift`,
   `RunningApiClientService_MissingInjectedEnv_ReplacesAndInjects`,
   `NextTick_ClientCertAppears_ReplacesContainerToInject`,
   живой тест. Обнаружение — красные тесты/живой таймаут; повтор только
   после анализа логов.
6. **Порядок фаз лидерского тика.** `ApiTlsProcess` идёт до
   `ManagedServiceProcess` в `LeaderTick` (`LeaderTick.cs:70–90`), поэтому
   на первом тике серт обычно уже выпущен; отказ `api-tls` не блокирует
   `services`. Если порядок фаз изменится — инжект всё равно повторится на
   следующем тике (тест `NextTick_...`). Риск: `ApiTlsProcess` при
   отсутствии `client_ca_key_pem` возвращает `Failed`, но `services` всё
   равно вызывается (проверено `LeaderTickTests`).
7. **Секреты в логах.** Последствие: утечка закрытого ключа/CA/хэша в лог
   агента. Митигация: `ServiceClientEnvReader` логирует только имя сервиса,
   операцию и фиксированную причину/путь/сообщение gateway; тест
   `Logs_DoNotLeakSecretValues`; проверка grep в гейтах. Непроверенное:
   логирование исключений `X509Certificate2`/`ApiTlsJson` — мы их не
   выводим; `error.Message` gateway не содержит значений ключей.
8. **Совместимость с AdminPanel до этапов 10–11.** Код панели на `b81e26c`
   всё ещё читает etcd напрямую (`PanelSettingsRefresher`,
   `WorkerTlsMaterial`); этап 7 не меняет панель, но фиксирует env-контракт.
   Реальный переход панели на `ADMINPANEL_API__*`/`ADMINPANEL_AUTH__*`/
   `ADMINPANEL_TLS__*` — этапы 10–11, связка — этап 13. Имена и способ
   доставки зафиксированы решением лида и задачей 0; этапы 10–11 реализуют
   чтение env по этому контракту.
9. **Живой тест инжекта и время.** Новый тест `ManagedServicesLiveTests`
   ждёт выпуск серта и появление env через `PollUntilAsync` (30 с);
   первый тик лидера ~1 с (`ScanIntervalSec=1` в фикстуре), ожидаемо
   ~2–5 с. Если таймаут — анализ логов/телеметрии, не увеличение бюджета
   без согласования. Длительность серии может превысить 5 мин — обязателен
   онлайн-анализ (TESTS.md §2).
10. **Счётчики тестов.** Ожидаемые 511/93 (EtcdNode unit/integration) и 111
    (StartupPanel unit) выведены из §3.5; отклонение
    состава тестов — дефект плана/исполнения; расхождение без изменения
    состава — разбор, не подгонка. `ManagedServiceProcessTests` 12→26,
    `ServiceDecisionTests` 10→15, `EtcdNodeDriverContainerSpecTests` 2→3,
    `ManagedServicesLiveTests` 6→7, `StartupPanel.UnitTests` 110→111.
11. **Откат.** Необратимых шагов (миграций данных, удаления ключей etcd,
    изменения форматов существующих ключей, удаления маршрутов/типов) нет:
    этап меняет `RestartPolicy` managed Plain и seed (StartupPanel/deploy),
    добавляет чтение/инжект env в e-services и правит канон/тесты. Откат —
    `git revert` коммитов задач
    (или возврат изменённых файлов и удаление `ServiceClientEnv.cs`);
    данные etcd и контракт потребителей не мигрируются, откат не требует
    действий в рантайме/на томах. Контейнеры, созданные до отката с
    инжектированными env, продолжают работать; новые тики после отката
    вернут прежнее поведение.

## 8. Открытые вопросы

Открытых вопросов нет. Решения лида от 2026-12-24 учтены:
- seed входит в этап 7 (задача 1: `SeedSpecBuilder`, `SeedSpecBuilderTests`,
  `deploy/etcd/docker-compose.yml`);
- имена env `/settings/adminpanel/**` приняты по конвенции
  `AdminPanelEnvironmentSource` (`ADMINPANEL_AUTH__PASSWORD_HASH`,
  `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`), зафиксированы в каноне
  задачей 0;
- правило `injected-env` (отсутствие/устаревание актуального инжекта —
  `replace` с причиной `injected-env`, совпадающий/лишний инжект — не
  дрифт) зафиксировано в каноне задачей 0 и §3.3 плана;
- пересечение с этапом 6 по `Program.cs` решается последовательным
  выполнением этапов 6 и 7 (правило «один файл — один трек»), §9.

## 9. Передача этапам 8–13 и пересечения с этапом 6

- **Этап 6 (операции панели):** этап 7 не трогает `ApiModule.cs`,
  middleware, `EtcdNode.App/Api/**` и секцию `/api/admin-panel/*`; новая
  регистрация `ManagedServiceProcess` в `Program.cs` (строки 259–264) может
  пересечься с DI-регистрациями этапа 6 в том же файле. По правилу «один
  файл — один трек» этапы 6 и 7 выполняются последовательно: этап 7
  стартует после приёмки этапа 6 (или лид явно координирует порядок правки
  `Program.cs`); `ManagedServiceProcess`/`ServiceDecision`/`ServiceClientEnv`
  и их тесты этап 6 не затрагивает. `IEtcdGateway` singleton с кредами уже
  есть (`Program.cs:104–108`) — этап 6 и этап 7 используют его независимо.
- **Этапы 8–9 (StartupPanel):** restart-политика seed уже исправлена этапом
  7: `SeedSpecBuilder.BuildSpec` (оба, строки 123–163) получают
  `RestartPolicy: "no"`, добавлен `SeedSpecBuilderTests` (+1 к StartupPanel
  110→111), `deploy/etcd/docker-compose.yml:25` без `restart`.
  `AdminPanelSpecBuilder.cs:30` (`adminpanel` repair) остаётся
  `"unless-stopped"`. Env seed'а `ETCDNODE_ADMINPANEL__*` не меняется.
  Трек A (этапы 8–9) также будет менять `SeedSpecBuilder.cs` (env seed,
  временный CA, пароль) — пересечение по файлу: трек A стартует после
  приёмки этапа 7 (или мержит с учётом `RestartPolicy: "no"` в обоих
  `BuildSpec` и `SeedSpecBuilderTests`).
- **Этапы 10–11 (AdminPanel):** этап 7 фиксирует и инжектирует env:
  `ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`,
  `ADMINPANEL_API__TLS__CLIENT_CA_PEM`, `ADMINPANEL_AUTH__PASSWORD_HASH`,
  `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`; входные точки
  `ADMINPANEL_API__ENDPOINTS__0..N` приходят из декларации seed'а как
  раньше. Панель должна читать эти имена из env (этапы 10–11) и не
  обращаться к etcd; при отсутствии/битом значении — fail-closed/«нет
  данных» по канону `adminpanel/01` §7. Имена `/settings/adminpanel/**`
  приняты по конвенции `AdminPanelEnvironmentSource`
  (`ADMINPANEL_<NAME__...>` → `AdminPanel:<Name>:...`, решение лида
  2026-12-24) и зафиксированы задачей 0; код панели этап 7 не меняет.
- **Этап 12 (харнесс в роли seed):** фикстура `EtcdNodeServicesEnvironment`
  уже пишет `/workers/api_tls/etcdnode` с `client_ca_pem`/`client_ca_key_pem`
  (`SeedSettingsAsync`, строки 263–271) и раздаёт пароль; новых ключей
  этап 7 не ввёл. Новый живой тест использует существующий teardown
  фикстуры и `CleanupScenarioAsync`; харнесс этапа 12 переиспользует это.
- **Этап 13 (интеграция и приёмка):** покрытия §6.2 «Политика перезапуска»
  закрыты юнитами/живыми ассертами этапа 7 (managed Plain `"no"`, seed
  `SeedSpecBuilder` `"no"` + удаление `restart` из `deploy/etcd`, сервис
  `unless-stopped`); живой сценарий «остановленный managed-узел поднимает
  надзор лидера» (stop+repair) остаётся на этап 13 (или отдельный живой
  тест вне бюджета этапа 7) — код repair уже есть этапа 4, этап 7 его не
  меняет. Приёмочный прогон стартовой панели и проверка реальной панели с
  env — этап 13.
