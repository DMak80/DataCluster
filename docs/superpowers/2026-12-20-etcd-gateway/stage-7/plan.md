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
     серты сервисов читает **только лидер EtcdNode** в процессе e-services
     (через аутентифицированный gateway) и инжектирует их в env контейнера
     сервиса с `api-client=true`; агент API читает ключи только для redaction
     (09 §5), свой внутренний серт `clients/etcdnode` читает каждый агент;
   - зафиксировать точные имена env, инжектируемых лидером:
     `ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`,
     `ADMINPANEL_API__TLS__CLIENT_CA_PEM` (для `adminpanel` — канон
     `arch/adminpanel/01-architecture.md` §8; для будущего сервиса
     `<name>` с `api-client=true` — правило
     `<NAME>_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`, где `<NAME>` — имя
     сервиса в верхнем регистре, `-` → `_`);
   - зафиксировать доставку значений `/settings/adminpanel/**` в env панели:
     канон `00` §7 и `adminpanel/01` §4–§5, §8 требуют доставку через env
     контейнера; спека §5.2 прямо называет через env только клиентский
     сертификат и ключ панели, но цель §5.1–§5.2 («панель полностью
     перестаёт подключаться к etcd») требует, чтобы и хэш пароля, и TLS-серт/
     ключ панели приходили не из etcd; единственный производитель env панели —
     лидер EtcdNode (e-services), поэтому этап 7 инжектирует и их. Имена env
     для этих трёх значений в каноне не названы — задача 0 фиксирует их
     однозначно: `ADMINPANEL_AUTH__PASSWORD_HASH`,
     `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY` (зеркало имён env seed'а
     `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH`, `ETCDNODE_ADMINPANEL__TLS__CERT`,
     `ETCDNODE_ADMINPANEL__TLS__KEY` без префикса `ETCDNODE_`; см. §8);
   - уточнить в `e-services.md` §3–§5 поведение при отсутствии/битом ключе,
     инжект при create/replace, правило сверки инжектированных env (не дрифт
     по декларации; несовпадение актуального инжектированного значения с
     фактическим env — повод пересоздания с причиной `injected-env`, чтобы
     серт/настройки, появившиеся на следующем тике, применились, а
     совпадающий инжект не вызывал зацикленного пересоздания).
2. **Отсутствие docker-политики перезапуска у managed-контейнеров EtcdNode
   Plain.** `PlainEtcdNodeDriver.EnsureNodeAsync` сейчас передаёт
   `RestartPolicy: "unless-stopped"` (`EtcdNodeDriver.cs:129`); при этом
   `DockerEngine.BuildContainerBody` (`DockerEngine.cs:1013`) трактует `null`
   как `unless-stopped`, поэтому нужно явно `"no"` (Docker-политика
   «не перезапускать»; `ContainerSpecTests.BuildContainerBody_HelperSpec_NoRestart`
   уже фиксирует семантику `"no"`). Swarm-шаблон `ServiceSpec.Template` не
   задаёт `RestartPolicy` (`EtcdNodeDriver.cs:317–328`), а
   `DockerEngine.BuildServiceBody` (`DockerEngine.cs:1093–1192`) вообще не
   сериализует `RestartPolicy` — код Swarm не меняется, тест фиксирует
   отсутствие политики в шаблоне. Управляемые сервисы (`adminpanel`)
   сохраняют `RestartPolicy: "unless-stopped"` (`ManagedServiceProcess.cs:162`,
   `AdminPanelSpecBuilder.cs:30`), это проверяется тестами. Контейнеры
   seed/external создаются вне агента (StartupPanel/deploy/поставка) — их
   политика передаётся треку A (этапы 8–9/13), см. §9.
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
     уже проверяет — остаётся зелёным);
   - юнит `ManagedServiceProcessTests` с фейковым docker (`FakeServiceDocker`)
     и фейковым etcd (`FakeEtcdGateway`): инжект cert/key/CA, инжект настроек
     `adminpanel`, отсутствие ключа, битый JSON/PEM, отсутствие/битый CA,
     ошибка чтения etcd, повтор на следующем тике, отсутствие утечки секретов
     в лог, не-`api-client` сервис без инжекта;
   - юнит `ServiceDecisionTests`: совпадающий инжект — не дрифт, лишний
     инжектированный env не дрифт, отсутствующий/устаревший инжект — replace
     с причиной `injected-env`, инжект перекрывает одноимённый декларативный
     ключ;
   - живые интеграционные: инжект cert/key/CA в env сервиса `api-client=true`
     (`ManagedServicesLiveTests`, +1 тест) и политика managed-узлов
     (`SingleLeaderTests` — существующий тест дополняется проверкой
     `HostConfig.RestartPolicy.Name` ∈ `{"", "no"}`; у managed-сервиса —
     `"unless-stopped"` в существующем тесте).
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
  есть) — не входят. Исправление `SeedSpecBuilder`/`deploy/etcd` по
  restart-политике seed — передаётся треку A (§9), в этапе 7 не правится.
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
  (декларации/env не меняются), `deploy/**`, `docker/**`,
  `src/DataCluster.StartupPanel.*/**`, `src/DataCluster.AdminPanel.*/**`,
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
   `RestartPolicy: "no"`; Swarm-шаблон без `RestartPolicy`; управляемые
   сервисы по-прежнему `"unless-stopped"`; `ManagedServiceProcess` читает
   etcd-материал через `IEtcdGateway` с кредами и инжектирует env при
   create/replace; `ServiceDecision` учитывает актуальные инжектированные
   значения (не считая их лишними/декларированными) и возвращает replace с
   причиной `injected-env` при отсутствии/устаревании; `Program.cs`
   регистрирует `ManagedServiceProcess` с `IEtcdGateway` и `localEndpoints`.
3. Тесты: `DataCluster.EtcdNode.UnitTests` — 486 passed / 0 failed / 0
   skipped (база 469: +1 `EtcdNodeDriverContainerSpecTests`, +11
   `ManagedServiceProcessTests`, +5 `ServiceDecisionTests`);
   `DataCluster.EtcdNode.IntegrationTests` — 78 passed / 0 failed / 0 skipped
   (база 77: +1 живой тест `ManagedServicesLiveTests`; существующие тесты
   `ManagedServicesLiveTests.Leader_CreatesAndStartsService` и
   `SingleLeaderTests.OneLeaderAgent_...` дополнены проверками без изменения
   счётчика); остальные юнит-серии без изменений счётчиков (Shared.Etcd 126,
   Shared.Core 70, Shared.Docker 82, Shared.Metrics 28, AdminPanel 96,
   StartupPanel 110).
4. Гейт EtcdNode-кода пройден на свежем Release: Release-сборка
   (`dotnet build src/DataCluster.slnx -c Release`) — 0 ошибок / 0
   предупреждений (`TreatWarningsAsErrors`) → юнит-серии `--no-build` →
   `DataCluster.E2ePrepare` (три образа) → интеграционная серия EtcdNode
   `--no-build` — отдельными командами, env-префикс при команде, полные
   логи в файлы, зачистка и телеметрия, скипов нет.
5. Границы диффа: ровно пути §6 п.1 (19 путей `arch/`, `src/` + план/отчёт
   ревью); `StartupPanel.*`, `AdminPanel.*`, `deploy/**`, `docker/**`,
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
  seed**, но файл относится к треку A (StartupPanel); в этапе 7 не правится,
  передаётся этапам 8–9/13 (§9).
- `deploy/etcd/docker-compose.yml:25`: `restart: unless-stopped` у сервиса
  `etcd-seed` — тоже расхождение для seed-поставки, вне этапа 7 (передаётся
  треку A/этапу 13, §9).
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
  `EtcdDomainKeys.cs:15`), `ClientCertKey = "/workers/api_tls/clients/etcdnode"`
  строка 20, `LocalEndpoint = "http://localhost:2379"` строка 21;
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
    `ReconcileLoop.cs` строки 122–136.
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
  "/workers/api_tls/etcdnode"` строка 15; `LocalEndpoint` строка 21.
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
  `Store` строка 19, `RangeAsync` строки 37–47, `GetAsync` строки 49–51
  (сейчас не имеет управляемого отказа чтения); `FakeEtcdGateway` используется
  `ApiTlsProcessTests`, `DiscoveryHandlerTests` и др. — добавление
  `GetError`/`GetCalls` обратно совместимо.
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/CapturingLogger.cs`:
  `Entries` строка 14, `Messages` строка 16; подходит для проверки отсутствия
  секретов в логе.
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs`:
  образец генерации валидного TLS через `TestPki` (`TestPki.cs` подключается
  в UnitTests link'ом из IntegrationTests, см.
  `DataCluster.EtcdNode.UnitTests.csproj:11`) и `ApiTlsJson`.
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
  предупреждений; юнит-серии Shared.Etcd 126, EtcdNode 469, Shared.Core 70,
  Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110;
  `DataCluster.E2ePrepare` — три образа; интеграция EtcdNode 77 passed / 0
  failed / 0 skipped (~4 м 42 с). `b81e26c` изменил только `ApiTlsProcessTests.cs`
  (перевод на .NET 11), счётчики не менялись.

### 2.2. Что переделывается, переносится, добавляется

| Объект на базе `b81e26c` | Действие этапа 7 | Задача |
|---|---|---|
| `arch/etcdnode/01-agent.md` §2 (строки 62–64) | убрать противоречие: клиентские серты сервисов читает лидер в e-services и инжектирует env; API-обработчик — для redaction; свой `clients/etcdnode` — каждый агент | 0 |
| `arch/etcdnode/00-etcd-contract.md` §7 (строки 255–256) | уточнить доставку `/settings/adminpanel/**` через env контейнера панели лидером (e-services), ссылки на имена/процесс | 0 |
| `arch/etcdnode/processes/e-services.md` §3–§5 (строки 61–96) | зафиксировать точные имена инжектируемых env (TLS-тройка, настройки adminpanel), правило `<PREFIX>`, источник/чтение, поведение при отсутствии/битом ключе, правило сверки/пересоздания `injected-env`, перекрытие декларации | 0 |
| `arch/etcdnode/processes/f-api-tls.md` §4, §6 (строки 73–76, 90–99) | согласовать «перестройка по `updated_unix`» со ссылкой на e-services §5 (пересоздание с `injected-env`) | 0 |
| `arch/adminpanel/01-architecture.md` §4–§6, §8 (строки 48–52, 62–66, 75–87, 98–112) | снять пометки «вопрос 8.1/8.2», вписать точные env `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`, `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`, источник — лидер e-services | 0 |
| `arch/adminpanel/02-etcd-contract.md` §1–§2 (строки 11–21, 23–43) | снять «вопрос 8.2», указать `ADMINPANEL_API__TLS__CLIENT_CA_PEM`; согласовать env-доставку настроек | 0 |
| `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs:129` | `RestartPolicy: "no"` (вместо `"unless-stopped"`), комментарий почему не `null` | 1 |
| `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs:1009–1012` | только комментарий: default `unless-stopped` для pg/kfw/vwk; etcd managed явно `"no"` | 1 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs` | +1 факт: Plain managed `RestartPolicy == "no"`; в Swarm-факте проверка `Template.RestartPolicy == null` | 1 |
| `src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` | создаётся: имена инжектируемых env (`ServiceClientEnv`) + чтение etcd-материала (`ServiceClientEnvReader`) с логом без значений | 2 |
| `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` | конструктор + `IEtcdGateway etcd`, `string[] endpoints`; чтение инжектируемого env перед `Decide`; `Spec` объединяет `declaration.Env` + инжект; create/replace с инжектом; `RestartPolicy: "unless-stopped"` сохраняется | 2 |
| `src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs` | `Decide(..., injectedEnv = null)`: декларативные ключи, перекрытые инжектом, пропускаются; актуальные инжектированные значения должны присутствовать ровно один раз; несовпадение → `Replace`, reason `injected-env`; лишний инжект без ожидания — не дрифт | 2 |
| `src/DataCluster.EtcdNode.App/Program.cs:259–264` | передать в `ManagedServiceProcess` `sp.GetRequiredService<IEtcdGateway>()` и `localEndpoints` | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` | добавить `GetError` и `GetCalls`; `GetAsync` учитывает отказ и считает чтения | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Services/ManagedServiceProcessTests.cs` | обновить конструктор/`NewProcess`/фейк ImageId; +11 фактов инжекта/отсутствий/логов/adminpanel | 2 |
| `src/tests/DataCluster.EtcdNode.UnitTests/Services/ServiceDecisionTests.cs` | +5 фактов инжектированного env | 2 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs` | в `DockerInspectDto` добавить `HostConfig.RestartPolicy.Name` | 3 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` | +1 живой тест инжекта cert/key/CA в env сервиса `api-client=true`; в существующем `Leader_CreatesAndStartsService` проверка `RestartPolicy.Name == "unless-stopped"` | 3 |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs` | в существующем живом тесте managed-узлов проверка `HostConfig.RestartPolicy.Name` ∈ `{"", "no"}` | 3 |
| `Options.cs`, `ApiTlsProcess.cs`, `Api/**`, `ServiceCatalog.cs`, `StartupPanel.*`, `AdminPanel.*`, `deploy/**`, `docker/**`, `Shared.Docker` тесты | не меняются | — |

### 2.3. Расхождения канона, закрываемые задачей 0

1. **Противоречие `01-agent.md` §2 против `00` §1/`07` §3/`e-services.md`
   §3,§5/`adminpanel/01` §8/`f-api-tls.md`.** В `01-agent.md:63` написано
   «клиентские серты сервисов агент не читает», тогда как `00:30` и `07:139–142`
   говорят, что лидер читает `/workers/api_tls/clients/<name>` и подставляет
   `cert_pem`/`key_pem` в env контейнера сервиса, `e-services.md:61–65,88–93`
   — что лидер инжектирует клиентский серт, `adminpanel/01:103–104` —
   что лидер инжектирует `ADMINPANEL_API__TLS__*`, а `f-api-tls.md:54–76`
   — что лидер выпускает клиентские серты. Задача 0 переформулирует §2:
   «клиентские серты сервисов читает только лидер EtcdNode (процесс
   e-services) и инжектирует их в env; API-обработчик секции admin-panel
   читает ключи для redaction; свой внутренний серт `clients/etcdnode`
   читает каждый агент».
2. **Имена env для `/settings/adminpanel/**` не зафиксированы.** Спека §5.2
   прямо требует через env только клиентский серт и ключ панели; канон
   `00` §7 (`:255–256`) и `adminpanel/01` §4, §5, §8 требуют через env также
   хэш пароля и TLS-серт/ключ панели, но имён не даёт. Задача 0 фиксирует
   `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
   `ADMINPANEL_TLS__KEY` (зеркало имён env seed'а без `ETCDNODE_`) и
   доставку лидером EtcdNode в e-services (чтение `/settings/adminpanel/**`
   из etcd при create/replace). Это решение плана, требующее подтверждения
   ревью/лида (§8).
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
   (`SeedSpecBuilder`, `deploy/etcd`) нарушает, но относится к треку A.
   Задача 1 чинит managed Plain и фиксирует Swarm тестом; seed/external
   передаются этапам 8–9/13 (§9).

## 3. Контрактные решения плана

### 3.1. Политика перезапуска

| Контейнер/объект | Кто создаёт | Docker `RestartPolicy.Name` | Изменение этапа 7 |
|---|---|---|---|
| managed `etcd-node-<k>` Plain | `PlainEtcdNodeDriver.EnsureNodeAsync` | `"no"` (вместо `"unless-stopped"`) | `EtcdNodeDriver.cs:129`: `RestartPolicy: "no"`; тест `EtcdNodeDriverContainerSpecTests` |
| managed `etcd-node-<k>` Swarm | `SwarmEtcdNodeDriver.EnsureNodeAsync` (сервис) | поле не задаётся (`Template.RestartPolicy == null`); `BuildServiceBody` `RestartPolicy` не сериализует | кода нет; тест фиксирует `Template.RestartPolicy == null` |
| управляемый сервис `adminpanel`/другой | `ManagedServiceProcess` (e-services) | `"unless-stopped"` | без изменений (`ManagedServiceProcess.cs:162`); тест `ManagedServiceProcessTests.cs:48` и живой `Leader_CreatesAndStartsService` |
| `adminpanel` repair стартовой панелью | `AdminPanelSpecBuilder` | `"unless-stopped"` | вне этапа 7, не меняется |
| seed `etcd-seed` (StartupPanel) | `SeedSpecBuilder.BuildSpec` | сейчас `null` → `unless-stopped` (дефект) | вне этапа 7; трек A (этапы 8–9) передать `RestartPolicy: "no"` + тест StartupPanel; §9 |
| seed `etcd-seed` (deploy/etcd compose) | `deploy/etcd/docker-compose.yml:25` | `restart: unless-stopped` (дефект) | вне этапа 7; трек A/этап 13 убрать `restart` (или `"no"`); §9 |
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

Имена (канон задачи 0: `e-services.md` §3, `adminpanel/01-architecture.md` §8):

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
| `UnitTests/Services/ManagedServiceProcessTests.cs` | обновление конструктора/`NewProcess`/`FakeServiceDocker.ImageId`; +11 фактов (см. задачу 2) | +11 |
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
| База `b81e26c` | 469 | 77 | 126 / 70 / 82 / 28 / 96 / 110 |
| После задачи 0 (канон) | 469 | 77 | без изменений |
| После задачи 1 (restart) | 470 (469 + 1) | 77 | без изменений |
| После задачи 2 (инжект + юниты) | 486 (470 + 11 + 5) | 77 | без изменений |
| После задачи 3 (живой тест) | 486 | 78 (77 + 1) | без изменений |
| После задачи 4 (гейты) | 486 | 78 | без изменений |

## 4. Карта «спека → задачи»

| Пункт спеки / канона | Требование | Задачи этапа 7 | Вне этапа 7 |
|---|---|---|---|
| §3.5 | У контейнеров EtcdNode (seed и managed) нет docker restart-политики; остановленный managed поднимает repair лидера | 0 (канон уже соответствует; уточнения e-services), 1 (managed Plain `"no"`, Swarm тест, сервисы `"unless-stopped"`), 3 (живой managed-ассерт) | seed: `SeedSpecBuilder`/`deploy/etcd` — трек A (этапы 8–9/13); §9 |
| §4.2 | Авторизация по CN; панель ходит только в `/api/admin-panel/*`; клиентский серт панели — существующий механизм `clients/<name>` | 0 (канон: кто читает серты и инжектирует env), 2 (инжект cert/key/CA), 3 (живой тест env) | маршруты/авторизация — этапы 4/6; потребитель панели — 10–11 |
| §5.2 | Панель не читает etcd; mTLS-серт и ключ передаются через env при создании контейнера (лидер читает из etcd и подставляет через e-services) | 0 (канон, точные env), 2 (инжект `ADMINPANEL_API__TLS__*`), 3 (живой тест generic `api-client=true`) | код панели, discovery, `/api/admin-panel/*` — 6/10–11 |
| §5.1–§5.2 / `00` §7 / `adminpanel/01` §4–§5,§8 | Значения `/settings/adminpanel/**` доставляются панели через env контейнера; панель теряет etcd-клиент | 0 (фиксация имён `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY` и доставки лидером), 2 (чтение ключей и инжект для `adminpanel`, юнит-тест) | чтение env в панели и удаление etcd-клиента — этапы 10–11; приёмочный прогон — 13 |
| §6.2 «Политика перезапуска» | У контейнеров EtcdNode нет `restart`; остановленный managed поднимает надзор лидера | 1 (Plain `"no"`, тест), 3 (живой ассерт политики managed; существующий тест остановки external — регрессия) | живой сценарий stop+repair managed — этап 13 (или отдельный живой тест вне бюджета этапа 7) |
| §6.2 / `e-services.md` §3–§5 | e-services: создание/замена, дрифт, идемпотентность/takeover; клиентский серт в env при создании | 2 (инжект при create/replace, drift `injected-env`, отсутствие/битый ключ, лог без секретов), 3 (живой тест) | takeover-живой сценарий уже есть (`ManagedServicesLiveTests.LeaderTakenOver_FinishesServiceOperation`), не меняется; общий харнесс — этап 12 |
| §6.3 | Юнит-серии EtcdNode/панелей; `E2ePrepare` три образа → интеграция на свежем Release | 4 (гейты этапа 7: Release 0/0, юниты 126/486/70/82/28/96/110, `E2ePrepare`, интеграция 78/0/0, зачистка) | приёмочный прогон стартовой панели — этап 13 |
| §7 «Этап 7» | Политика контейнеров и сертификат: отсутствие docker restart у EtcdNode; клиентский серт панели через env (e-services) `[→ 3]` | 0, 1, 2, 3, 4 (весь объём) | — |
| §7 «Этапы 6, 8–13» | Операции панели, StartupPanel, AdminPanel, харнесс, приёмка | — | этапы 6, 8–13 |
| §1.3 «Вне объёма» | s3worker/pg, `/settings/**` из UI, утилизация, сужение префиксов, восстановление из бэкапа | — | roadmap `t04`–`t06`, `feat-s3worker`, будущие задачи |

## 5. Задачи

Порядок и параллельность:

- **Задача 0** — первой, последовательно (канон до кода, spec-first).
- **Задача 1** — после задачи 0: restart-политика managed Plain, тесты.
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

Строки указаны по базовому коммиту `b81e26c`; для изменяемых файлов —
текстовые якоря. Каждая задача исполняется своим субагентом; после зелёной
фазы субагент коммитит файлы задачи (перед ревью задачи), не смешивая
задачи. Правки после ревью — точечные, тем же субагентом, что писал
план/код (TASKS.md §6–§7). Коммиты этапа делает лид (в задании — не
коммитить); исполнители следуют указанию лида по коммитам.

### Задача 0 — канон: политика контейнеров, кто читает серты, точные env и поведение инжекта (первой)

**Цель:** зафиксировать в каноне до кода: (а) клиентские серты сервисов
читает только лидер в e-services и инжектирует env; (б) точные имена env
(включая `/settings/adminpanel/**`); (в) поведение при отсутствии/битом
ключе и правило сверки инжекта; (г) снять пометки «вопрос 8.1/8.2».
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

1. `arch/etcdnode/01-agent.md` §2: в абзаце строк 54–64 заменить фразу
   «клиентские серты сервисов агент не читает.» на:
   ```
   клиентские серты сервисов (`/workers/api_tls/clients/<name>`) читает
   только лидер EtcdNode в процессе e-services и подставляет их вместе с
   `client_ca_pem` серверного ключа `/workers/api_tls/etcdnode` в env
   контейнера сервиса с `api-client=true` при создании/пересоздании
   ([processes/e-services.md](processes/e-services.md) §3, §5;
   [00-etcd-contract.md](00-etcd-contract.md) §1); API-обработчик секции
   `admin-panel` читает ключи для redaction
   ([09-api-sections.md](09-api-sections.md) §5).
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
   `arch/adminpanel/01-architecture.md` §8; при отсутствии/битом ключе — лог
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
     отдельно.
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
     §7; инжектирует лидер EtcdNode — процесс e-services).»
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
     login fail-closed, HTTPS». Пометки «(вопрос 8.1)»/«(вопрос 8.2)» в §5,
     §6, §8 удалить.
8. `arch/adminpanel/02-etcd-contract.md` §1 строки 18–20: «Клиентский серт —
   из env (`ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`;
   §2 «Читаемые ключи», строка `/workers/api_tls/clients/<name>`); доверие
   серверным сертам — `client_ca_pem` (`ADMINPANEL_API__TLS__CLIENT_CA_PEM`,
   инжектирует лидер EtcdNode).» §2 строка 38 (строка `/settings/adminpanel/**`):
   в «Назначение» или «Канон» добавить «env панели: `ADMINPANEL_AUTH__PASSWORD_HASH`,
   `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`»; остальное не менять.

**TDD-фазы (проверки канона):**
- Красная (до правок): `grep -n 'клиентские серты сервисов агент не читает'
  arch/etcdnode/01-agent.md` — находит строку 63; `grep -n
  'ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY\|injected-env'
  arch/etcdnode/processes/e-services.md arch/adminpanel/01-architecture.md`
  — пусто; `grep -n 'вопрос 8\.1\|вопрос 8\.2' arch/adminpanel/01-architecture.md
  arch/adminpanel/02-etcd-contract.md` — находит пометки.
- Зелёная (после правок): первая команда пуста (exit 1); вторая находит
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

### Задача 1 — docker restart-политика managed EtcdNode Plain (после задачи 0)

**Цель:** managed-контейнер EtcdNode Plain создаётся без docker-политики
перезапуска (`RestartPolicy: "no"`); Swarm-шаблон политику не задаёт;
управляемые сервисы сохраняют `"unless-stopped"`.

**Файлы:**
- `src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`;
- `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` (только
  комментарий строк 1009–1012);
- `src/tests/DataCluster.EtcdNode.UnitTests/Docker/EtcdNodeDriverContainerSpecTests.cs`.

**Не менять:** `SwarmEtcdNodeDriver` (код не нужен), `ManagedServiceProcess.cs`
(политика сервисов остаётся `"unless-stopped"`), `Shared.Docker` тесты,
`StartupPanel.*`, `deploy/**`, `docker/**`, `Options.cs`, `Program.cs`.

**Точный состав изменений:**

1. `EtcdNodeDriver.cs` строка 129: заменить
   `RestartPolicy: "unless-stopped",` на
   ```csharp
   // Docker restart-политика не ставится (arch/etcdnode/06-node-supervision.md
   // §5): BuildContainerBody трактует null как unless-stopped, поэтому явно "no".
   RestartPolicy: "no",
   ```
   Остальные аргументы `ContainerSpec` (строки 118–132) не менять.
2. `DockerEngine.cs` строки 1009–1012: обновить только комментарий:
   ```csharp
   // RestartPolicy: по умолчанию — unless-stopped (pg/kfw/vwk-узлы и
   // управляемые сервисы); etcd managed передаёт явно "no" (docker-политика
   // перезапуска не ставится), ephemeral-джобы бэкапов — "no"
   // (перезапуск служебного контейнера docker'ом в обход супервизии
   // воркера запрещён / не нужен).
   ```
   Строку 1013 (`spec.RestartPolicy ?? "unless-stopped"`) и остальное тело не
   менять.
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

**TDD-фазы:**
- Красная (до правки `EtcdNodeDriver.cs`):
  `dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --filter "FullyQualifiedName~EtcdNodeDriverContainerSpecTests" > /tmp/datacluster-stage7-red-restart.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage7-red-restart.log`
  — ожидается: `PlainEnsureNode_HasNoDockerRestartPolicy` падает:
  `Expected engine.CreatedContainer!.RestartPolicy to be "no", but found "unless-stopped"`
  (1 failed, 2 passed; `EXIT=1`). Swarm-факт с `BeNull()` проходит и до
  правки (он фиксирует уже отсутствующую политику; красным его делать не
  нужно).
- Зелёная: после правки п. 1–2 тот же фильтр — 3 passed / 0 failed / 0
  skipped; полный `EtcdNode.UnitTests` после сборки Release — 470 passed
  (469 + 1) / 0 failed / 0 skipped. `ManagedServiceProcessTests` (12) и
  `Shared.Docker.UnitTests` (82) — без изменений счётчиков, зелёные.

**Негативные/граничные:** не передавать `null` (иначе снова
`unless-stopped`); не менять default `Shared.Docker` (сломает pg/kfw/vwk);
Swarm `BuildServiceBody` не сериализует `RestartPolicy` — не добавлять поле
в тело сервиса; `ManagedServiceProcess.Spec` и `AdminPanelSpecBuilder`
сохраняют `"unless-stopped"`; `SeedSpecBuilder`/`deploy/etcd` — вне задачи
(§9).

**Проверка:** команды выше; `grep -n 'RestartPolicy: "no"' src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs` — 1; `grep -n 'RestartPolicy: "unless-stopped"' src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs` — 1; `git diff --check`.

**Критерий готовности/провала:** готово — managed Plain `"no"`, Swarm null,
сервисы `"unless-stopped"`, тест 3/0/0, полный unit 470; провал — политика
`"no"` не доехала до `ContainerSpec`/`DockerEngine` тела, сервисы потеряли
`unless-stopped` или изменены файлы вне списка.

### Задача 2 — инжект клиентского серта/CA и настроек панели в env сервиса (после задачи 0; файлы не пересекаются с задачей 1)

**Цель:** `ManagedServiceProcess` перед `ServiceDecision` читает через
аутентифицированный `IEtcdGateway` клиентский серт/ключ/CA и настройки
`adminpanel`, инжектирует их в `ContainerSpec.Env` при create/replace;
`ServiceDecision` учитывает актуальные инжектированные значения (не считая
их лишними/декларированными, но пересоздавая контейнер при
отсутствии/устаревании с причиной `injected-env`); ошибки/отсутствие —
лог без секретов, контейнер без недоступной части, повтор на следующем
тике; покрыть 16 юнит-фактами.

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

5. `FakeEtcdGateway.cs`: после `RangeError` (строка 35) добавить:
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
   - `NewProcess` (строки 256–266) добавить необязательный параметр
     `FakeEtcdGateway? etcd = null` и передать
     `etcd ?? new FakeEtcdGateway(new Dictionary<string, string>()), ["http://localhost:2379"],`
     перед `NullLogger`; существующие вызовы без `etcd` не менять;
   - в `FakeServiceDocker.CreateContainerAsync` (строка 336) заменить
     `ImageId: "probe:dev"` на `ImageId: "sha256:image-id"` (как
     `GetImageIdAsync` и `Running`), чтобы повторный тик не давал ложный
     дрифт `image-id`;
   - добавить `using DataCluster.EtcdNode.Core.Tls;` и
     `using DataCluster.EtcdNode.IntegrationTests.Api;` (TestPki
     компилируется в UnitTests link'ом `TestPki.cs`);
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
   - добавить 11 фактов (каждый использует `NewProcess(docker, [declaration], etcd: gateway)`):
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
        `ADMINPANEL_TLS__KEY == "PANEL-KEY"`.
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
    и 11 фактов `ManagedServiceProcessTests` (с конструктором, принимающим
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
  - фильтр `ManagedServiceProcessTests` — 23 passed / 0 failed / 0 skipped
    (12 + 11);
  - фильтр `ServiceDecisionTests` — 15 passed / 0 failed / 0 skipped
    (10 + 5);
  - полный `EtcdNode.UnitTests` после Release-сборки — 486 passed / 0 failed
    / 0 skipped (470 + 11 + 5);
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

**Проверка:** команды выше; `grep -n 'ADMINPANEL_API__TLS\|ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY' src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` — все имена; `grep -n 'injected-env' src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs` — 1; `grep -n 'new ManagedServiceProcess' -A 10 src/DataCluster.EtcdNode.App/Program.cs` — есть `IEtcdGateway` и `localEndpoints`; `git diff --check`.

**Критерий готовности/провала:** готово — 23/15/486 зелёные, инжект при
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
   restartPolicy.Should().BeOneOf("", "no",
       $"managed etcd-node-{k} must have no docker restart policy (06-node-supervision.md §5)");
   ```
   (managed-узлы создаются живым лидером через `PlainEtcdNodeDriver` в
   тестовом контейнере; после задачи 1 политика `"no"`; external-тест
   строки 156–157 остаётся регрессией `""`/`"no"`.)

**TDD-фазы:**
- Красная (подтверждается на базе `b81e26c` или до применения кода задач
  1–2): новый живой тест
  `Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv` на образе
  `datacluster/etcdnode:dev`, собранном из базового кода, падает по таймауту
  `TimeoutException: injected client cert/key/CA env in service container was
  not reached within 30 s` (в `Config.Env` контейнера сервиса нет
  инжектированных ключей); дополненный ассерт
  `SingleLeaderTests.OneLeaderAgent_...` падает:
  `Expected restartPolicy to be one of {"", "no"}, but found "unless-stopped"`.
  В порядке плана (задача 3 после задачи 2) эти же проверки уже зелёные;
  красная фаза фиксируется в журнале задачи 3 ссылкой на красные прогоны
  задач 1–2/базового образа, без перезапуска упавшего для «выяснения» без
  анализа (AGENTS.md/TESTS.md §5). При провале после задач 1–2 — разбор
  логов/телеметрии, не ослабление теста.
- Зелёная (после Release-сборки и `E2ePrepare` — см. задачу 4):
  - фильтр `ManagedServicesLiveTests` — 7 passed / 0 failed / 0 skipped
    (6 + 1); `ApiTlsLiveTests` — 6/0/0 (регрессия); `SingleLeaderTests` —
    2/0/0 (существующий живой тест с новым ассертом); полная интеграционная
    серия — 78 passed / 0 failed / 0 skipped.

**Негативные/граничные:** тест только читает etcd и docker-inspect, пишет
декларацию/ключи своим `ObjectPrefix`; `ResetScenarioAsync`/`CleanupScenarioAsync`
чистят свои объекты; `PollUntilAsync` использует существующий дедлайн 30 с
(новых бюджетов нет); тест не зависит от порядка (коллекция
`DisableParallelization = true`, сценарий сбрасывает свой префикс);
PEM-значения в env сравниваются как есть (docker inspect возвращает
многострочное значение в одном элементе `KEY=value`); секреты в лог теста
не печатаются.

**Проверка:** команды выше; `grep -n 'HostConfig' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs` — DTO; `grep -n 'Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` — 1; `grep -n 'RestartPolicy.Name' src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs` — 2; `git diff --check`.

**Критерий готовности/провала:** готово — живой инжект cert/key/CA
подтверждён, managed-сервис `unless-stopped`, managed EtcdNode `"no"`/`""`,
полная интеграция 78/0/0; провал — таймаут инжекта/неверные значения env,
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
   `/settings/adminpanel/**`; `06` §5 ↔ `EtcdNodeDriver.cs:129`,
   `ManagedServiceProcess.cs:162`, `DockerEngine.cs:1013`/`BuildServiceBody`.
2. Выполнить гейты §6 по порядку (команды — отдельными вызовами, вывод
   полностью в файлы `/tmp/datacluster-stage7-checks/gate-*.log`, env-префикс
   литерально при команде, не `export`).
3. Проверить счётчики: EtcdNode unit 486, EtcdNode integration 78, прочие
   серии — базовые 126/70/82/28/96/110; в каждом логе одна компактная строка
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
   — ровно 19 путей (M/A):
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
   `git diff --name-only b81e26c -- src/DataCluster.StartupPanel.* src/DataCluster.AdminPanel.* src/DataCluster.EtcdNode.App/Api src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs src/DataCluster.EtcdNode.Core/Etcd/ServiceCatalog.cs src/DataCluster.EtcdNode.App/Options.cs deploy docker src/tests/DataCluster.Shared.Docker.UnitTests`
   — пусто; `git diff --name-only b81e26c -- src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs src/tests/DataCluster.EtcdNode.UnitTests/App/DiscoveryHandlerTests.cs src/tests/DataCluster.EtcdNode.IntegrationTests/Api src/tests/DataCluster.EtcdNode.IntegrationTests/EtcdNodeEnvironment.cs`
   — пусто.
2. **Канон и код (grep):**
   - `grep -n 'клиентские серты сервисов агент не читает' arch/etcdnode/01-agent.md`
     — пусто (противоречие снято); `grep -n 'читает только лидер EtcdNode'
     arch/etcdnode/01-agent.md` — 1;
   - `grep -n 'ADMINPANEL_API__TLS__CLIENT_CERT\|ADMINPANEL_API__TLS__CLIENT_KEY\|ADMINPANEL_API__TLS__CLIENT_CA_PEM\|ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY'
     arch/adminpanel/01-architecture.md` — все 6 имён; `grep -n 'вопрос 8\.1\|вопрос 8\.2'
     arch/adminpanel/01-architecture.md arch/adminpanel/02-etcd-contract.md`
     — пусто;
   - `grep -n 'injected-env\|ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY'
     arch/etcdnode/processes/e-services.md` — все;
   - `grep -n 'RestartPolicy: "no"' src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
     — 1; `grep -n 'RestartPolicy: "unless-stopped"' src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs`
     — 1; `grep -n 'RestartPolicy' src/DataCluster.EtcdNode.Core/Docker/Drivers/EtcdNodeDriver.cs`
     — только строка 129 (в Swarm-шаблоне нет);
   - `grep -n 'ADMINPANEL_API__TLS\|ADMINPANEL_AUTH__PASSWORD_HASH\|ADMINPANEL_TLS__CERT\|ADMINPANEL_TLS__KEY'
     src/DataCluster.EtcdNode.Core/Services/ServiceClientEnv.cs` — все имена;
     `grep -n 'injected-env' src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs`
     — 1; `grep -n 'new ManagedServiceProcess' -A 10 src/DataCluster.EtcdNode.App/Program.cs`
     — есть `IEtcdGateway` и `localEndpoints`;
   - `grep -n 'HostConfig' src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`
     — DTO; `grep -n 'Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv'
     src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`
     — 1; `grep -n 'RestartPolicy.Name' src/tests/DataCluster.EtcdNode.IntegrationTests/SingleLeaderTests.cs
     src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`
     — 2.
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
   Ожидаемые счётчики: Shared.Etcd 126, EtcdNode 486, Shared.Core 70,
   Shared.Docker 82, Shared.Metrics 28, AdminPanel 96, StartupPanel 110.
   Фактический вывод .NET 11 (MTP) — одна компактная строка
   `Passed!  - Failed:     0, Passed: N, Skipped:     0, Total: N, Duration: ... - <dll> (net11.0)`
   и `EXIT=0` в последней строке лога; в каждом логе ровно одна строка
   результата `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N`
   (`Passed` = `Total` = 126/486/70/82/28/96/110, `Failed: 0`,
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
   `Passed!  - Failed:     0, Passed:    78, Skipped:     0, Total:    78, Duration: ... - DataCluster.EtcdNode.IntegrationTests.dll (net11.0)`
   (`Failed: 0`, `Passed: 78`, `Skipped: 0`, `Total: 78`), `EXIT=0`;
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage7-checks/gate-integration-etcdnode.log`
   — ровно одна строка `Passed!` с этими числами; база — 77 тестов ~4 м
   42 с; новый 1 живой тест добавляет несколько секунд (ожидаемая
   длительность ~4 м 45–55 с, в пределах 5 мин); при длительности > 5 мин —
   онлайн-анализ логов по TESTS.md §2, не перезапуск.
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
   `Skipped: 0`, `Passed` = `Total` = ожидаемому счётчику (126/486/70/82/
   28/96/110; 78), `EXIT=0`; строк `Failed!`/`Passed!` с иными числами нет:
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
   решение вне этапа 7 (отметить в §8).
3. **Seed/external вне этапа 7.** `SeedSpecBuilder` и `deploy/etcd` сейчас
   дают seed `unless-stopped`, что противоречит §3.5/06 §5. Обнаружение:
   чтение кода (§2.1), не живой тест этапа 7. Митигация: передача треку A
   (этапы 8–9/13) с точными правками (§9); если лид решит включить seed в
   этап 7 — понадобится правка StartupPanel-файлов, пересекающаяся с треком
   A (см. §8).
4. **Имена env для `/settings/adminpanel/**` — решение плана.** В спеке
   §5.2 и каноне имена не названы; план фиксирует
   `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
   `ADMINPANEL_TLS__KEY` в задаче 0. Если ревью/лид выберет иные имена —
   меняются задача 0, `ServiceClientEnv.cs`, `ManagedServiceProcessTests`
   (имена в одном месте) без изменения логики. Риск снимается ревью плана
   до кода.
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
   `ADMINPANEL_TLS__*` — этапы 10–11, связка — этап 13. Риск: если этапы
   10–11 ожидают иные имена/семантику — вопрос ревью плана (п. 4).
9. **Живой тест инжекта и время.** Новый тест `ManagedServicesLiveTests`
   ждёт выпуск серта и появление env через `PollUntilAsync` (30 с);
   первый тик лидера ~1 с (`ScanIntervalSec=1` в фикстуре), ожидаемо
   ~2–5 с. Если таймаут — анализ логов/телеметрии, не увеличение бюджета
   без согласования. Длительность серии может превысить 5 мин — обязателен
   онлайн-анализ (TESTS.md §2).
10. **Счётчики тестов.** Ожидаемые 486/78 выведены из §3.5; отклонение
    состава тестов — дефект плана/исполнения; расхождение без изменения
    состава — разбор, не подгонка. `ManagedServiceProcessTests` 12→23,
    `ServiceDecisionTests` 10→15, `EtcdNodeDriverContainerSpecTests` 2→3,
    `ManagedServicesLiveTests` 6→7.
11. **Откат.** Необратимых шагов (миграций данных, удаления ключей etcd,
    изменения форматов существующих ключей, удаления маршрутов/типов) нет:
    этап меняет `RestartPolicy` managed Plain, добавляет чтение/инжект env
    в e-services и правит канон/тесты. Откат — `git revert` коммитов задач
    (или возврат изменённых файлов и удаление `ServiceClientEnv.cs`);
    данные etcd и контракт потребителей не мигрируются, откат не требует
    действий в рантайме/на томах. Контейнеры, созданные до отката с
    инжектированными env, продолжают работать; новые тики после отката
    вернут прежнее поведение.

## 8. Открытые вопросы

1. **Имена env для `/settings/adminpanel/**`.** Спека §5.2 называет через
   env только клиентский серт/ключ панели; канон `00` §7 и
   `adminpanel/01` §4–§5, §8 требуют через env также хэш пароля и TLS-серт/
   ключ панели, но имён не дают. План фиксирует в задаче 0
   `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`,
   `ADMINPANEL_TLS__KEY` (зеркало env seed'а без `ETCDNODE_`) и инжект
   лидером в e-services. Подтвердить ревью/лиду до кода; при другом
   решении меняются только имена в задаче 0/`ServiceClientEnv.cs`/тестах.
2. **Границы seed/external по restart-политике.** Спека §3.5 говорит обо
   всех контейнерах EtcdNode (seed и managed); этап 7 по графу [→ 3]
   правит managed Plain в агенте, а `SeedSpecBuilder` (StartupPanel) и
   `deploy/etcd` относятся к треку A (этапы 8–9/13). План передаёт их
   треку A (§9). Подтвердить, что это приемлемо, либо разрешить этапу 7
   править `SeedSpecBuilder`/`deploy/etcd` (тогда — пересечение с треком A
   и расширение границ диффа).
3. **Пересоздание при несовпадении инжектированного env.** Канон
   `e-services.md` §5 буквально говорит, что инжектированный серт не дрифт;
   план трактует это как «не дрифт по декларации/лишние ключи не дрифт», а
   отсутствие/устаревание актуального инжекта — отдельный повод `replace`
   с причиной `injected-env` (иначе серт, появившийся/перевыпущенный после
   создания контейнера, не применится, и `f-api-tls.md:76` о перестройке по
   `updated_unix` не выполняется). Задача 0 уточняет канон; подтвердить.
4. **Параллельность с этапом 6.** Этап 6 (план в
   `docs/superpowers/2026-12-20-etcd-gateway/stage-6/plan.md` на момент
   написания — каркас) реализует операции `/api/admin-panel/*` и, вероятно,
   правит `src/DataCluster.EtcdNode.App/Program.cs` (DI обработчиков) и
   `ApiModule.cs`/новые файлы операций. Этап 7 правит `Program.cs` в блоке
   регистрации `ManagedServiceProcess` (строки 259–264). Пересечение по
   файлу `Program.cs` — конфликт треков по правилу «один файл — один
   трек»; план этапа 7 не трогает `ApiModule.cs`/`Api/**`. Решение о
   последовательности/координации — за лидом (§9).

## 9. Передача этапам 8–13 и пересечения с этапом 6

- **Этап 6 (операции панели):** этап 7 не трогает `ApiModule.cs`,
  middleware, `EtcdNode.App/Api/**` и секцию `/api/admin-panel/*`; новая
  регистрация `ManagedServiceProcess` в `Program.cs` (строки 259–264) может
  пересечься с DI-регистрациями этапа 6 в том же файле. Рекомендация:
  выполнять 6 и 7 последовательно либо мержить `Program.cs` вручную после
  обоих треков; `ManagedServiceProcess`/`ServiceDecision`/`ServiceClientEnv`
  и их тесты этап 6 не затрагивает. `IEtcdGateway` singleton с кредами уже
  есть (`Program.cs:104–108`) — этап 6 и этап 7 используют его независимо.
- **Этапы 8–9 (StartupPanel):** seed-контейнер создаётся `SeedSpecBuilder`
  (`src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs:123–163`) —
  сейчас `RestartPolicy` не передан → `DockerEngine` ставит
  `unless-stopped`, что противоречит спеке §3.5 и канону `06` §5. Трек A
  должен в обоих `BuildSpec` (или в одном общем) передать
  `RestartPolicy: "no"` и добавить юнит-тест StartupPanel (аналогично
  `AdminPanelRepairTests.cs:49` для `adminpanel` — там `"unless-stopped"`
  правильно). `deploy/etcd/docker-compose.yml:25` (`restart: unless-stopped`
  у `etcd-seed`) — убрать `restart` или `restart: "no"` (трек A/этап 13).
  `AdminPanelSpecBuilder.cs:30` (`adminpanel` repair) оставить
  `"unless-stopped"`. Env seed'а `ETCDNODE_ADMINPANEL__*` не меняется.
- **Этапы 10–11 (AdminPanel):** этап 7 фиксирует и инжектирует env:
  `ADMINPANEL_API__TLS__CLIENT_CERT`, `ADMINPANEL_API__TLS__CLIENT_KEY`,
  `ADMINPANEL_API__TLS__CLIENT_CA_PEM`, `ADMINPANEL_AUTH__PASSWORD_HASH`,
  `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY`; входные точки
  `ADMINPANEL_API__ENDPOINTS__0..N` приходят из декларации seed'а как
  раньше. Панель должна читать эти имена из env (этапы 10–11) и не
  обращаться к etcd; при отсутствии/битом значении — fail-closed/«нет
  данных» по канону `adminpanel/01` §7. Код панели этап 7 не меняет.
- **Этап 12 (харнесс в роли seed):** фикстура `EtcdNodeServicesEnvironment`
  уже пишет `/workers/api_tls/etcdnode` с `client_ca_pem`/`client_ca_key_pem`
  (`SeedSettingsAsync`, строки 263–271) и раздаёт пароль; новых ключей
  этап 7 не ввёл. Новый живой тест использует существующий teardown
  фикстуры и `CleanupScenarioAsync`; харнесс этапа 12 переиспользует это.
- **Этап 13 (интеграция и приёмка):** покрытия §6.2 «Политика перезапуска»
  закрыты юнитами/живыми ассертами этапа 7 (managed Plain `"no"`, сервис
  `unless-stopped`); живой сценарий «остановленный managed-узел поднимает
  надзор лидера» (stop+repair) остаётся на этап 13 (или отдельный живой
  тест вне бюджета этапа 7) — код repair уже есть этапа 4, этап 7 его не
  меняет. Приёмочный прогон стартовой панели и проверка реальной панели с
  env — этап 13.
