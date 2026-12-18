# План этапа 2 — код EtcdNode по принятому канону

Задача: «DataCluster: админ-панель etcd-контура и управляемые сервисы EtcdNode».
Спека: `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md` (§3, §4,
§4.6, §7.1–§7.2, §8 этап 2). Ветка/worktree: `feat-datacluster-adminpanel` —
`DataCluster/.worktrees/feat-datacluster-adminpanel`. Дата: 2026-12-18.
Этап 2 — только код EtcdNode и минимальные расширения Shared, нужные ему,
плюс тесты. Канон `arch/**` не трогается.

## 0. Цель, границы, критерий

**Цель этапа.** Реализовать по принятому канону:

1. модель/валидатор `/settings/services/**` и хранение снапшота настроек;
2. лидерский процесс `e-services`: ensure/start/repair контейнеров сервисов;
3. лидерский процесс `f-api-tls`: серверный серт API и клиентские серты
   `api-client=true`;
4. seed-записи декларации панели, auth/TLS панели и ключа CA;
5. docker-факт image ID для дрифта;
6. юнит- и интеграционные тесты с GUID-изоляцией, динамическими портами,
   полным teardown и телеметрией;
7. гейты этапа на свежем Release.

**Входит:**

- `src/DataCluster.EtcdNode.Core/**` — новые сервисы/серты/валидация;
- `src/DataCluster.EtcdNode.App/**` — DI, циклы, seed-env, ридер серта;
- `src/DataCluster.Shared.Docker/**` — только image ID контейнера и ID образа;
- `src/tests/DataCluster.EtcdNode.UnitTests/**`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/**`;
- `src/tests/DataCluster.E2ePrepare/Program.cs` — только подготовка
  внешнего тестового образа `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`;
- `src/tests/DataCluster.Shared.Docker.UnitTests/**` — тесты новых docker-
  фактов.

**Не входит:**

- `src/DataCluster.StartupPanel.*`, `src/AdminPanel.*` и новые образы панели;
- приёмка §7.3, StartupPanel, AdminPanel, документация и `arch/**`;
- `docker/**`, `deploy/**`, `dev-stand/**`;
- `pg/**` — только чтение;
- docker-health панели и ремонт StartupPanel (этап 3);
- авторизация, UI, mTLS-клиент AdminPanel (этап 4);
- правка численных бюджетов (`NodeBootSec`, `ScanIntervalSec`, TTL и т. п.).

**Критерий достижения.** Все задачи T1–T12 выполнены; Release-сборка решения
зелёная; юнит-серии `DataCluster.EtcdNode.UnitTests` и
`DataCluster.Shared.Docker.UnitTests` зелёные; `DataCluster.E2ePrepare`
зелёный; интеграционная серия `DataCluster.EtcdNode.IntegrationTests` зелёная
после зачистки; `git status` не содержит файлов вне списка §6; открытых
блокеров код-ревью нет.

## 0.1. Правки по ревью

- **N1 (критично).** Фабрика сертов принимает `ApiTlsCaMaterial(CaPem,
  CaKeyPem)`; `ApiTlsProcess` читает оба CA-поля из
  `/workers/api_tls/etcdnode` и передаёт материал в
  `IssueServer`/`IssueClient`. Тесты используют существующий
  `Api.TestPki` (`GenerateCa`/`IssueCertificate`) без правки его файла; для
  юнит-проекта он подключается компиляцией исходника.
- **N2 (критично).** Long-running probe-образ —
  `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`; `alpine:3.20` исключён,
  команда в декларацию не добавляется.
- **N3 (критично).** Добавлен takeover-тест T10: останов текущего лидера,
  ожидание нового клейма и доводка сервиса новым лидером.
- **N4 (высокая).** Счётчики согласованы: 10 решающих + 11 сервисных = 21
  (Theory разделён по N13).
- **N5 (средняя).** Оставлен только regex
  `^[a-z0-9][a-z0-9-]{0,62}$`; имя длиной 64 — invalid.
- **N6 (критично).** Сервисный docker-транспорт — settings-aware
  `SettingsAwareServiceDocker` с пересборкой по сигнатуре `DockerOptions`;
  статический singleton запрещён.
- **N7 (высокая).** Host-порт сервиса — зонд `127.0.0.1:0` перед декларацией,
  затем проверка фактического маппинга inspect; `HostPort=0` не используется.
- **N8 (высокая).** Все имена интеграционного прогона начинаются с
  `etcdn-svc-<RunTag>`; гейт чистоты проверяет контейнеры, тома и сеть по
  этому префиксу.
- **N9 (средняя).** Отказ image-inspect или отсутствующий образ — сервис
  `FAILED`, тик failed; create/pull не выполняется.
- **N10 (высокая).** Base-коммит фиксируется до первой правки кода; объём
  сравнивается `git diff "$BaseCommit"..HEAD`, служебные plan/review
  исключены из кодового объёма.
- **N11 (низкая).** `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/TestPki.cs`
  не изменяется; юнит-проект подключает этот исходник компиляцией.

## 0.2. Правки по повторному ревью

Счётчики повторного ревью: N4 — частично (закрывается N13), N12–N20; новые
пункты — 0 критичных, 5 высоких, 1 средняя, 2 низких.

- **N12 (средняя).** В T2 заявлены ровно два новых теста; обновление
  существующего `Apply_ValidSnapshot` не считается новым тестом.
- **N13 (высокая, закрывает N4).** Theory
  `ImageInspectUnavailable_FailsServiceAndTick` разделён на
  `ImageInspectFailed_FailsServiceAndTick` и
  `ImageIdMissing_FailsServiceAndTick`; сервисных юнитов — 11, решающих — 10,
  общий фильтр T5 — 21 passed.
- **N14 (высокая).** T7 явно регистрирует singleton `ApiTlsProcess` в DI:
  `IEtcdGateway`, локальный endpoint, делегат каталога сервисов,
  `TimeProvider`, логгер.
- **N15 (высокая).** `TickLeaderAsync` перестраивается с накоплением фазовых
  ошибок; `f-api-tls` и `e-services` вызываются в конце тика даже после
  отказа members/facts/membership/repair; cancellation-гвард сохраняется.
  Добавлен unit вызова новых процессов при отказе membership.
- **N16 (высокая).** В T10/T11 имя сервиса уникально для сценария:
  `etcdn-svc-<RunTag>-svc-<scenario>`; каждый сценарий делает setup/reset
  только своих деклараций, контейнеров и ключей.
- **N17 (высокая).** Перед каждой фильтрованной интеграционной серией T10/T11
  выполняется отдельная Release-сборка тестового проекта; тест — только с
  `--no-build`.
- **N18 (высокая).** T9 получил красную фазу с именами первых падающих
  seed/env-тестов и ожидаемыми причинами/ассертами.
- **N19 (низкая).** Уточнено: `GetMappedPublicPort` — только для
  Testcontainers-узлов; host-порт сервиса — зонд, факт — inspect.
- **N20 (низкая).** Дублирующийся заголовок «Точные шаги» в T10 удалён.

## 0.3. Правки по третьему ревью

Счётчики третьего ревью: N21–N22; новые пункты — 0 критичных, 2 высоких,
0 средних, 0 низких.

- **N21 (высокая).** `ApiTlsProcess.TickAsync` возвращает
  `Task<Result<ApiTlsTickResult>>`; record остаётся полезной нагрузкой успеха.
  Отказ выражается `Result<ApiTlsTickResult>.Failed(...)`, а не исключением;
  шаги/юниты/вызов в тике синхронизированы.
- **N22 (высокая).** Оркестрация лидерского тика вынесена в тестируемый
  internal `LeaderTick` с фазовыми делегатами; `ReconcileLoop` вызывает
  `LeaderTick.RunAsync`. Юнит не подменяет sealed `MembershipProcess` и не
  вызывает приватный метод: он подставляет lambda-фазу membership, бросающую
  исключение, и проверяет вызов сервисной фазы и ошибку membership.

## 0.4. Правки по четвёртому ревью

Счётчики четвёртого ревью: N23–N29; новые пункты — 0 критичных, 5 высоких,
2 средних, 0 низких. Новые тесты от этих правок — 3:
`CancellationInResult_StopsBeforeFollowingPhases`, `InspectUnreachable...`,
`Apply_ServiceCatalogLiveUpdate...`; CapturingLogger — тестовый helper.
Ассерты N24, N27, N28, N29 усиливают существующие тесты.

- **N23 (высокая).** `LeaderTick` после каждой фазы проверяет
  `ct.IsCancellationRequested` и `Result.Failed(OperationCanceledException)`;
  в этих случаях — немедленный выход через `OperationCanceledException`, без
  ApiTls/Services. Добавлен юнит `CancellationInResult_StopsBeforeFollowingPhases`.
- **N24 (высокая).** Юнит частичного отказа фиксирует и ассертит
  `apiTlsCalled == true` после отказа membership.
- **N25 (высокая).** Inspect сервиса разделён: `DockerHttpException` 404 —
  `ABSENT` (create/start); другой отказ — `FAILED` без create/start/remove.
  `AbsentService...` переименован в `Inspect404...`, добавлен
  `InspectUnreachable...`; сервисных юнитов 12, фильтр T5 — 22 passed.
- **N26 (высокая).** Каталог сервисов входит в атомарно публикуемый снапшот
  `EtcdNodeOptions`; отдельный `SetServices` удалён. Добавлен unit
  `Apply_ServiceCatalogLiveUpdate_SnapshotContainsDockerAndServices`; новых
  тестов T2 — 3.
- **N27 (высокая).** `BrokenClientCert_IsReissued` ассертит замену PEM/
  thumbprint и `updated_by=etcdnode`, а не строгое возрастание секундного
  `updated_unix`.
- **N28 (средняя).** Teardown T10/T11 после удаления делает range-проверку
  пустости каждого своего etcd-префикса.
- **N29 (средняя).** Логи проверяются capturing-логгером: invalid service в
  T2 и skip-причина N=0 в T9. Добавлен тестовый `CapturingLogger`.

## 0.5. Правки по пятому ревью

Счётчики пятого ревью: N30–N31; новые пункты — 0 критичных, 2 высоких,
0 средних, 0 низких. Новых файлов нет; добавляется один юнит отмены в
`LeaderTickTests`; фильтр `LeaderTickTests` — 3 passed (2 отмены +
1 частичный отказ).

- **N30 (высокая).** Регистрация `ApiTlsProcess` берёт каталог только из
  immutable-снапшота: `provider.Current.Services`; обращение к удалённому
  `EtcdNodeOptionsProvider.Services` исключено во всех местах плана.
- **N31 (высокая).** Граница отмены уточнена: ApiTls и Services — единая
  завершающая цепочка одного лидерского тика, но перед каждым её шагом
  действует cancellation-гейт. После результата ApiTls (или отменённого
  token) Services не вызываются. Добавлен юнит
  `CancellationAfterApiTls_DoesNotCallServices`; фильтр `LeaderTickTests`
  ожидает 3 passed.

## 0.6. Правка по точечному код-ревью N1

Счётчики: 1 средний пункт; новых файлов нет, изменяется существующий тест.

- **N1 (средняя).** Заявленный в T9 юнит неперезаписи панельных ключей
  получает явное место: `SeedBootstrapProcessTests.cs` добавлен в файлы T9,
  тест `ExistingAdminPanelServiceAndApiCertKeys_NeverOverwritten`
  ассертит сохранение трёх ключей `/settings/adminpanel/**`, декларации
  `/settings/services/adminpanel/**` и серверного ключа с
  `client_ca_key_pem`. Файл добавлен в §6; счётчик новых тестов T9 — 9
  (5 + 2 + 1 + 1).

## 1. Таблица «пункт спеки/канона → задача»

| Пункт спеки/канона | Что именно покрывается | Задача |
|---|---|---|
| Спека §3.1; канон `00-etcd-contract.md` §6; `e-services.md` §2 | ветка `/settings/services/**`, `count=1`, порты, env, `api-client`, regex/резерв имён, изоляция невалидной декларации | T1 |
| Спека §4.1–§4.2; канон `01-agent.md` §3–§4 | снапшот `SettingsDocument`, применение в `EtcdNodeSettingsApplier`, доступ лидера к каталогу сервисов | T2 |
| Канон `e-services.md` §5; спека §4.2 | дрифт по image ID, env и портам | T3, T4 |
| Спека §4.2; канон `e-services.md` §3–§8 | docker-спека сервиса, `ABSENT/STOPPED/DRIFTED/RUNNING/FAILED`, идемпотентность, чужие объекты не трогаются | T4, T5, T10 |
| Спека §4.3; канон `e-services.md` §7, `08-operability.md` §4 | ошибки/логи/повторы, невалидная декларация не блокирует другие, метрики цикла без новых серий | T2, T5 |
| Спека §4.4; канон `f-api-tls.md` §1, §4–§7 | клиентские серты, отсутствие ключа CA, нет внешней инициации | T6, T7, T11 |
| Спека §4.5; канон `f-api-tls.md` §2–§3, §6 | серверный серт, SAN, сохранение CA-полей, лог рестарта | T6, T7, T11 |
| Спека §4.6; канон `00-etcd-contract.md` §6.1, §7; `d-seed-lifecycle.md` §0 | seed-записи adminpanel, ключ CA, N=0, только отсутствующие ключи | T8, T9 |
| Спека §7.1 (парсер/валидатор/решения/серты/seed) | юнит-тесты этапа | T1–T9 |
| Спека §7.2 (docker-сервисы, серты, mTLS) | интеграционные тесты этапа | T10, T11 |
| Спека §7.4; проектные правила тестов | GUID, динамические порты, teardown, телеметрия, без скипов | T10, T11, T12 |
| Спека §8 этап 2 | Release-гейт этапа | T12 |
| Обновление сообщений ридера серта | `WorkerApiCertReader`/`TlsEndpoints` без «панель пишет/удаляет» | T8 |

Пункты спеки §5, §6, §7.3 — вне этапа и в задачах не требуются.

## 2. Фактическая точка старта и правила исполнения

- Этап 1 принят: канон уже содержит `/settings/services/**`,
  `/settings/adminpanel/**`, `client_ca_key_pem`,
  `/workers/api_tls/clients/<name>`, процессы `e-services` и `f-api-tls`.
- Текущий код не имеет ветки сервисов: `SettingsKeys` описывает только базовую
  конфигурацию; `SettingsDocument` хранит словарь строк; `ReconcileLoop`
  завершает лидерский тик на orphan-cleanup и не вызывает новые процессы.
- `DockerContainerInspect` не содержит image ID; `IDockerEngine` не имеет
  чтения ID образа; `ContainerSpec` уже поддерживает `Ports`, `Network`,
  `NetworkAliases`, `RestartPolicy`, `Env` и не требует томов.
- `SeedBootstrapProcess` уже пишет только отсутствующие ключи через
  `SettingsStore` и txn `NotExists`; расширение добавляет записи в словарь
  `BuildSeedSettings` и поле в `BuildApiCertJson`, не меняя механизм.
- Сразу после принятия плана и до первой правки кода зафиксировать base-
  коммит текущего HEAD: `BaseCommit=$(git rev-parse HEAD)`; значение
  используется в гейтах объёма T12. Работаем последовательно по задачам
  T1→T12. Каждая задача начинается тестом и оставляет репозиторий собираемым.
  Реализация минимальна для зелёной фазы.
- Сборка и тестовые команды в задачах можно запускать по фильтру; финальные
  гейты T12 выполняются в порядке раздела 4 и одной серией за раз.
- Тесты интеграций используют свои префиксы `etcdn-svc-<runTag>` и не зависят
  от объектов других прогонов; teardown при любом исходе.

## 3. Задачи

### T1. Ключи и парсер/валидатор `/settings/services/**`

**Цель.** Разобрать полный префикс `/settings/services/**` в каталог валидных
деклараций; невалидная декларация возвращается отдельной записью и не мешает
другим.

**Файлы:**

- изменить `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs`;
- создать `src/DataCluster.EtcdNode.Core/Etcd/ServiceCatalog.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.UnitTests/Etcd/ServiceCatalogTests.cs`.

**Точные шаги.**

1. Добавить в `SettingsKeys`:
   `ServicesPrefix = Prefix + "services/"`, `AdminPanelPrefix =
   Prefix + "adminpanel/"`, константы
   `AdminPanelPasswordHash`, `AdminPanelTlsCert`, `AdminPanelTlsKey` и
   статические генераторы `ServiceImage(name)`, `ServiceCount(name)`,
   `ServicePortContainer(name, i)`, `ServicePortHost(name, i)`,
   `ServiceEnv(name, key)`, `ServiceApiClient(name)`. Имена ключей берутся из
   канона, логики в `SettingsKeys` нет.
2. Написать юниты. Красная фаза — сборка падает `CS0246 ServiceCatalog`;
   после создания пустого типа падает ассерт, например:
   `result.Services.Should().ContainSingle()` получает пустой каталог, потому
   что парсер ещё не реализован.
3. Реализовать:

   - `ServicePort(int Container, int Host)`;
   - `ServiceDeclaration(string Name, string Image, int Count,
     IReadOnlyList<ServicePort> Ports,
     IReadOnlyDictionary<string, string> Env, bool ApiClient)`;
   - `InvalidServiceDeclaration(string Name, string Reason)`;
   - `ServiceCatalog(IReadOnlyList<ServiceDeclaration> Services,
     IReadOnlyList<InvalidServiceDeclaration> Invalid)`;
   - `ServiceCatalogParser.Parse(SettingsDocument document)`.

4. Правила парсера:

   - имя берётся из первого сегмента после `/settings/services/`; regex
     `^[a-z0-9][a-z0-9-]{0,62}$`; имя длиной 64 символа — invalid;
   - зарезервированы точные `etcd-seed`, `startup-panel`,
     `datacluster-startup-panel` и префикс `etcd-node-`;
   - `image` обязателен и непустой; `count` по умолчанию `1`, любое значение
     кроме `1` делает декларацию невалидной;
   - пара `ports/<i>/container` + `ports/<i>/host` обязательна целиком; оба
     порта `int` 1..65535; пары сортируются по индексу;
   - `env/<KEY>` — значение ровно один ключ; пустое значение допустимо; ключ
     обязателен непустой;
   - `api-client` по умолчанию `false`, допустимы только `true`/`false`;
   - неизвестные ключи внутри ветки сервиса игнорируются;
   - ошибки собираются как `InvalidServiceDeclaration`; сортировка каталога —
     по имени сервиса, ordinal.

5. Покрыть юнитами:

   - валидная декларация с портами, env-массивами и `api-client=true`;
   - дефолт `count=1`;
   - `count=0`, `count=2`, битый `count` — invalid;
   - отсутствие/пустой `image` — invalid;
   - порт 0, 65536, нечисловой порт и неполная пара — invalid;
   - `api-client=maybe` — invalid; отсутствие ключа — false;
   - имя с заглавной буквой, `_`, длиной 64 — invalid;
   - четыре резерва — invalid;
   - invalid + valid: в каталоге только valid, invalid не блокирует;
   - unknown-ключ не делает декларацию invalid;
   - env-значение `""` сохраняется.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~ServiceCatalogTests"
```

Ожидается 12 passed, 0 failed, 0 skipped. Провал — остановка, исправление в
этой же задаче, повтор фильтра.

---

### T2. Снапшот сервисов в `EtcdNodeOptions`

**Цель.** Поллер по-прежнему принимает или отвергает весь `/settings/**`, но
после валидации базовой конфигурации лидер получает атомарный снапшот, в
котором актуальны и docker-настройки, и каталог сервисов.

**Файлы:**

- изменить `src/DataCluster.EtcdNode.App/Options.cs`;
- изменить `src/DataCluster.EtcdNode.App/EtcdNodeSettingsApplier.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/CapturingLogger.cs`;
- изменить
  `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs`.

**Точные шаги.**

1. Добавить юниты. Красная фаза — компиляция падает: у
   `EtcdNodeOptions` нет `Services`, а applier не заполняет каталог; после
   пустой заглушки ассерты падают, потому что `provider.Current.Services`
   пуст. `CapturingLogger` нужен уже в красной фазе ассерта лога.
2. В `EtcdNodeOptions` добавить свойство
   `ServiceCatalog Services { get; set; } =
   ServiceCatalogParser.Parse(SettingsDocument.Empty);`. `ServiceCatalog`
   остаётся immutable-моделью; каталог включается в клон `Merge/Clone`.
   После `provider.Set(candidate)` candidate не мутируется: следующее
   обновление строит новый candidate. Отдельный `EtcdNodeOptionsProvider.SetServices` и отдельное свойство
   провайдера не добавлять — каталог публикуется только в составе
   `provider.Set(candidate)`.
3. Создать `CapturingLogger<T> : ILogger<T>` и provider/collector в тестовом
   проекте: они сохраняют level и rendered message и предоставляют
   `IReadOnlyList<string> Messages`; новых пакетов не добавлять.
4. В `EtcdNodeSettingsApplier.Apply` после `Merge` и успешной базовой
   валидации вызвать `ServiceCatalogParser.Parse(doc)`, залогировать каждую
   `InvalidServiceDeclaration` на `LogWarning` с именем и причиной, присвоить
   `candidate.Services = parsed.Services`, затем один раз вызвать
   `provider.Set(candidate)`. Невалидная сервисная декларация не возвращает
   `false` и не отвергает пороги/циклы/слепки.
5. Обновить существующий ассерт `Apply_ValidSnapshot`: дополнительно проверить,
   что каталог записан. Добавить новые тесты (ровно 3):
   - `Apply_ServiceCatalogLiveUpdate_SnapshotContainsDockerAndServices`:
     текущий снапшот имеет старый каталог и docker-network `env-contour`;
     apply содержит новый docker-network и валидный сервис; тест сохраняет
     один `var snapshot = provider.Current` и проверяет, что в нём
     одновременно новый network и новый каталог;
   - `Apply_InvalidServiceDeclaration_IsLogged_OtherServicesStored`:
     `CapturingLogger` проверяет warning с именем и причиной; при двух
     сервисах — один без image, второй валидный — метод возвращает `true`,
     каталог содержит второй сервис;
   - `Apply_NoServiceKeys_CatalogEmpty`: пустой префикс даёт пустой каталог
     и не считается отказом настроек.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~SettingsFromEtcdTests"
```

Ожидается все тесты класса passed, включая новые 3; 0 skipped.

---

### T3. Shared.Docker: image ID контейнера и ID образа

**Цель.** Дать решению дрифта два факта: ID образа работающего контейнера из
inspect и ID декларированного образа из Engine API. Health не добавляется.

**Файлы:**

- изменить `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`;
- изменить `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`;
- создать
  `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/DockerEngineImageIdTests.cs`.

**Точные шаги.**

1. Добавить юниты c `FakeHandler` по образцу `DockerEngineTests`. Красная
   фаза — компиляция падает: нет `ImageId` и `IDockerImageInspector`; после
   пустых заглушек тест падает, потому что inspect возвращает `null`, а
   `GetImageIdAsync` выбрасывает `NotSupportedException`.
2. В `DockerContainerInspect` добавить последнее опциональное поле
   `string? ImageId = null`. Существующие конструкторы и фейки не ломаются.
3. В `ContainerInspectDto` добавить `[JsonPropertyName("Image")] public
   string? Image`, в маппинге инспектa передать её в `ImageId`.
4. Добавить интерфейс:

   ```
   public interface IDockerImageInspector
   {
       Task<Result<string?>> GetImageIdAsync(string image, CancellationToken ct);
   }
   ```

   `DockerEngine` реализует его. GET `/images/<image>/json` возвращает
   `Success(string? Id)`; HTTP 404 — `Success(null)` («образа нет»), другие
   ошибки — `Failed`. URL-имя образа экранируется `Uri.EscapeDataString`.
5. Добавить юниты:

   - inspect возвращает `ImageId = "sha256:image-id"`;
   - image inspect 200 возвращает ID;
   - image inspect 404 возвращает `Success(null)`;
   - image inspect 500 возвращает failed с сообщением;
   - URL содержит `/v1.44/images/<escaped>/json`.
6. Health-поля и healthcheck не добавлять; `TreatWarningsAsErrors`
   должен пройти без новых предупреждений.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --nologo --filter "FullyQualifiedName~DockerEngineImageIdTests"
```

Ожидается 5 passed, 0 failed, 0 skipped.

---

### T4. Чистые решения сопровождения сервиса

**Цель.** Отделить расчёт `ABSENT/STOPPED/DRIFTED/RUNNING` и действия от
docker-вызовов, покрыть дрифт image ID/env/портов.

**Файлы:**

- создать `src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.UnitTests/Services/ServiceDecisionTests.cs`.

**Точные шаги.**

1. Написать юниты. Красная фаза — компиляция падает `CS0246
   ServiceDecision`; после пустого типа тесты падают на первом ожидании
   `Action.CreateStart`.
2. Реализовать:

   - `ServiceAction { None, CreateStart, Start, Replace }`;
   - `ServiceDecision(ServiceAction Action, string State, string? Reason)`;
   - `ServiceDecision.Decide(ServiceDeclaration declaration, string?
     expectedImageId, DockerContainerInspect? actual)`.

3. Семантика:

   - `actual == null` → `CreateStart`, состояние `ABSENT`;
   - `actual.Running != true` → `Start`, состояние `STOPPED`;
   - Running и ID образа, порты или объявленный env не совпадают → `Replace`,
     состояние `DRIFTED`, причина перечисляет поля;
   - иначе → `None`, состояние `RUNNING`.
4. Сравнение портов — множество `PortMap`; сравнение env — только ключи
   декларации, у каждого ключа inspect.Env обязан содержать ровно `KEY=VALUE`.
   Собственные env-переменные образа не объявляются и дрифтом не считаются.
5. Отдельные тесты (ровно 10 решающих):

   - отсутствующий контейнер;
   - stopped → start;
   - Running и совпадение → none;
   - другой image ID → replace, причина `image-id`;
   - другой host-порт → replace;
   - лишний порт → replace;
   - отсутствующий порт → replace;
   - изменённый env → replace;
   - отсутствующий env → replace;
   - image base env не вызывает дрифт.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~ServiceDecisionTests"
```

Ожидается 10 passed, 0 failed, 0 skipped.

---

### T5. Лидерский процесс `e-services`

**Цель.** На каждом тике лидера довести контейнеры всех валидных деклараций
до канонической docker-спеки; отказ одного сервиса не прерывает остальные.

**Файлы:**

- создать `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs`;
- создать `src/DataCluster.EtcdNode.App/SettingsAwareServiceDocker.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsAwareServiceDockerTests.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.UnitTests/Services/ManagedServiceProcessTests.cs`;
- изменить `src/DataCluster.EtcdNode.App/Program.cs`;
- изменить `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`.

**Точные шаги.**

1. Написать фейковый `FakeServiceDocker : IManagedServiceDocker` в тесте: он
   хранит контейнеры как `DockerContainerInspect`, считает вызовы
   `Create/Start/Remove`, умеет возвращать 404-ошибку inspect и образ ID. Сначала
   тесты не компилируются, потому что процесса нет; после пустого класса тесты
   падают на первом `TickAsync`.
2. В `Core/Services` добавить:

   ```
   public interface IManagedServiceDocker :
       DataCluster.Shared.Docker.IDockerEngine,
       DataCluster.Shared.Docker.IDockerImageInspector { }
   ```

3. Реализовать `ManagedServiceProcess` с зависимостями
   `IManagedServiceDocker docker, Func<ServiceCatalog> services,
   Func<string> network, Func<string> dockerMode,
   ILogger<ManagedServiceProcess> logger`.

3.1. Создать `src/DataCluster.EtcdNode.App/SettingsAwareServiceDocker.cs`:
   обёртка `IManagedServiceDocker` по образцу `SettingsAwareEtcdNodeDriver`.
   Сигнатура текущего `DockerOptions` включает mode, hosts, network,
   TLS, SSH и образ etcd-узла. При изменении сигнатуры обёртка пересобирает
   внутренний движок на следующей операции; текущая операция завершается на
   прежнем движке. Статический singleton из первого хоста запрещён.
4. `TickAsync` выполняет:

   - если `dockerMode != "Plain"` — лог «e-services requires Plain docker»,
     `Result.Success()`; новых операций нет;
   - если сеть пустая — `Result.Failed` с причиной;
   - по каждому валидному сервису ordinal-цикл: inspect по имени. HTTP 404
     inspect (`Result.Error` — `DockerHttpException` со `StatusCode == 404`)
     нормализуется в `actual = null`, лог absent, затем `GetImageIdAsync` и
     `ServiceDecision.Decide` → `ABSENT` (create/start). Любой другой отказ
     inspect — лог
     `service=<name> operation=container-inspect reason=<...>`, сервис
     `FAILED`, create/start/remove не вызываются, тик failed. Отказ
     `GetImageIdAsync` (`Failed` или `Success(null)`) — лог
     `service=<name> operation=image-inspect reason=<...>`, сервис `FAILED`,
     create/pull не выполняются, тик failed; только при `Success(id)` —
     `ServiceDecision.Decide`;
   - `CreateStart`: `CreateContainerAsync` → `StartContainerAsync`;
   - `Start`: `StartContainerAsync`;
   - `Replace`: `RemoveContainerAsync(name, force: true)` → create → start;
   - `None`: без docker-операций;
   - ошибка любой операции — лог `service=<name> operation=<op> reason=<...>`,
     сервис считается `FAILED`; цикл продолжается; итог тика failed, если был
     хотя бы один отказ.

5. Спека контейнера:

   - `Image = declaration.Image`;
   - `Ports = declaration.Ports.Select(p => new PortMap(...))`;
   - `Hostname = declaration.Name`;
   - `Network = network`; `NetworkAliases = [declaration.Name]`;
   - `Env = declaration.Env`;
   - `RestartPolicy = "unless-stopped"`;
   - `VolumeName`, `VolumeDest`, `SnapshotsVolumeName`,
     `SnapshotsVolumeDest` и `Binds` не задаются;
   - host-bind — поведение docker по умолчанию `0.0.0.0` для HostPort.
6. В `Program.cs` зарегистрировать singleton
   `IManagedServiceDocker` как `SettingsAwareServiceDocker`. Внутренняя
   фабрика создаёт движок по актуальному `provider.Current.Docker`:
   endpoint первого хоста, hostAlias первого хоста. Зарегистрировать
   `ManagedServiceProcess`. Добавить юнит-тест
   `SettingsAwareServiceDockerTests`: изменение host/network/TLS/SSH в
   `EtcdNodeOptionsProvider` приводит к пересборке внутреннего движка.
7. В `ReconcileLoop.TickLeaderAsync` добавить накопление результата фаз.
   Кворум-гейт остаётся первым. Отказ members/facts/membership/repair
   логируется и не завершает тик раньше финального блока: зависимые фазы
   пропускаются, repair/orphan-cleanup выполняются, когда их вход доступен,
   затем в конце тика вызывается сервисный процесс. Потеря отмены
   обрабатывается существующим `leaderLease`; отказ сервисов не делает
   итог `Success`. Исполнимый юнит частичного отказа тика переносится в T7:
   там оркестрация будет вынесена в `LeaderTick` и тест перестанет зависеть
   от приватного `TickLeaderAsync` и sealed `MembershipProcess`.
8. Юниты:

   - `Inspect404_IsAbsent_CreatesAndStarts_CanonicalSpec`: inspect возвращает
     failed `DockerHttpException` 404; процесс трактует это как `actual=null`,
     create/start выполняются, спека содержит image, ports, hostname, alias,
     network, env, policy и не содержит томов;
   - `StoppedService_StartsOnly`;
   - `RunningService_DoesNothing`;
   - `RunningServiceWithDifferentImageId_ReplacesForce`;
   - `RunningServiceWithDifferentEnv_Replaces`;
   - `RunningServiceWithDifferentPorts_Replaces`;
   - `FirstServiceFailure_DoesNotBlockSecondService`;
   - `InspectUnreachable_FailsServiceAndTick`: inspect возвращает failed
     `DockerHttpException` 503; create/start/remove не вызываются;
   - `SwarmMode_DoesNothing`;
   - `EmptyNetwork_FailsWithoutOperations`;
   - `ImageInspectFailed_FailsServiceAndTick`: `GetImageIdAsync` возвращает
     `Failed`; лог `operation=image-inspect`; create/start/remove не вызываются;
   - `ImageIdMissing_FailsServiceAndTick`: `GetImageIdAsync` возвращает
     `Success(null)`; лог `operation=image-inspect`; create/start/remove
     не вызываются.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~ManagedServiceProcessTests|FullyQualifiedName~ServiceDecisionTests"
```

Ожидается 22 passed (12 сервисных + 10 решающих), 0 failed, 0 skipped.
Затем точечная Release-сборка приложения:

```
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj -c Release --nologo
```

---
### T6. TLS-материал API: JSON, фабрика и валидатор

**Цель.** Дать `f-api-tls` чистые функции выпуска/проверки серверного и
клиентского сертов с требуемыми CN, EKU, сроком, SAN и цепочкой.

**Файлы:**

- создать `src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs`;
- создать `src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs`;
- создать `src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs`;
- изменить
  `src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj` —
  подключить существующий исходник
  `../DataCluster.EtcdNode.IntegrationTests/Api/TestPki.cs` компиляцией;
- создать
  `src/tests/DataCluster.EtcdNode.UnitTests/Tls/ApiTlsMaterialTests.cs`.

**Точные шаги.**

1. Написать тесты. Красная фаза — компиляция падает на отсутствующих типах;
   после пустых классов ассерты падают, потому что parse возвращает null, а
   factory — пустые строки.
2. В `ApiTlsJson` реализовать records и parse/serialize:

   - `ApiTlsServerMaterial(CertPem, KeyPem, ClientCaPem, ClientCaKeyPem,
     UpdatedUnix, UpdatedBy)`;
   - `ApiTlsClientMaterial(CertPem, KeyPem, UpdatedUnix, UpdatedBy)`;
   - `ParseServer(string json)` — обязательны `cert_pem`, `key_pem`;
     `client_ca_pem`, `client_ca_key_pem` опциональны; битый JSON → null;
   - `SerializeServer(...)` — JSON-поля `cert_pem`, `key_pem`,
     `client_ca_pem`, `client_ca_key_pem`, `updated_unix`, `updated_by`;
     отсутствующие CA-поля не сериализуются;
   - `ParseClient(string json)` — обязательны `cert_pem`, `key_pem`;
   - `SerializeClient(...)` — поля канона §3.5.
3. В `ApiTlsCertificateFactory` использовать управляемый .NET API
   `RSA`, `CertificateRequest`, `X509Certificate2.CreateFromPem`, без P/Invoke:

   - record `ApiTlsCaMaterial(string CaPem, string CaKeyPem)`;
   - метод `IssueServer(ApiTlsCaMaterial ca,
     IReadOnlyCollection<string> dnsNames,
     IReadOnlyCollection<System.Net.IPAddress> ipAddresses, DateTimeOffset now)`
     выпускает RSA 2048, CN `etcdnode`, EKU `serverAuth`, notBefore
     `now.AddMinutes(-5)`, notAfter `now.AddDays(3650)`, подпись CA;
   - метод `IssueClient(ApiTlsCaMaterial ca, string name, DateTimeOffset now)`
     — CN `<name>`, EKU `clientAuth`, те же срок и notBefore;
   - PEM серта нормализуется `\n`, ключ — PKCS#8.
4. В `ApiTlsValidator` реализовать:

   - `IsServer(X509Certificate2 cert, X509Certificate2 ca,
     IReadOnlyCollection<string> requiredDns,
     IReadOnlyCollection<System.Net.IPAddress> requiredIp, DateTimeOffset now)`;
   - `IsClient(X509Certificate2 cert, X509Certificate2 ca, DateTimeOffset now)`;
   - проверка `NotAfter > now`, EKU, цепочки через `TlsChain.ValidateChain`;
     для сервера — полное покрытие SAN DNS и IP.
5. Тесты строят CA-материал через `Api.TestPki.GenerateCa`; негативные
   цепочки — через `Api.TestPki.IssueCertificate`; файл `Api/TestPki.cs`
   не изменяется.

   - server parse полный/без CA/битый;
   - client parse/serialize;
   - выпущенный серверный серт валиден против CA и SAN;
   - серверный серт без `127.0.0.1` или без члена — невалиден;
   - клиентский серт валиден, чужой CA — невалиден;
   - серверный EKU clientAuth — невалиден, клиентский EKU serverAuth —
     невалиден;
   - notAfter в прошлом — невалиден;
   - JSON-serialization сохраняет оба CA-поля и опускает пустые.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~ApiTlsMaterialTests"
```

Ожидается 11 passed, 0 failed, 0 skipped.

---

### T7. Лидерский процесс `f-api-tls` и тестируемый `LeaderTick`

**Цель.** На каждом тике лидера сверить серверный серт и все клиентские серты
`api-client=true`; валидные не переписывать, битые/неполные — заменить. Отказ
TLS-процесса выражается результатом и не прерывает сервисный тик.

**Файлы:**

- создать `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs`;
- создать `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickTests.cs`;
- изменить `src/DataCluster.EtcdNode.App/Program.cs`;
- изменить `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`;
- расширить тестовый фейк
  `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs`.

**Точные шаги.**

1. В `FakeEtcdGateway` добавить `List<EtcdMember> Members` и реализацию
   `MemberListAsync`, возвращающую `Members`; существующие тесты не меняются.
2. Написать юниты. Красная фаза для TLS — компиляция падает на отсутствии
   `ApiTlsProcess`; после пустого класса тесты падают, потому что ключи не
   записаны. Красная фаза для частичного отказа — после минимального
   `LeaderTick.RunAsync` без catch/continue тест
   `MembershipFailure_StillCallsServiceTick` падает: исключение membership
   выходит наружу, `apiTlsCalled` и `serviceCalled` остаются `false`,
   а ожидаемые `result.IsSuccess == false` и `result.Error` с этой ошибкой
   не получены. Красная фаза для отмены — юниты
   `CancellationInResult_StopsBeforeFollowingPhases` и
   `CancellationAfterApiTls_DoesNotCallServices` падают на минимальной
   реализации, продолжающей фазы: `OperationCanceledException`, упакованный
   в `Result`, не пробрасывается, а `apiTlsCalled` (для первого теста) или
   `serviceCalled` (для второго) становится `true`.
3. Реализовать `ApiTlsProcess(IEtcdGateway etcd, string[] endpoints,
   Func<ServiceCatalog> services, TimeProvider time,
   ILogger<ApiTlsProcess> logger)`, record
   `ApiTlsTickResult(bool ServerCertReissued, int ClientCertsWritten)` и
   сигнатуру
   `public async Task<Result<ApiTlsTickResult>> TickAsync(CancellationToken ct)`.
   Все отказные ветки возвращают
   `Result<ApiTlsTickResult>.Failed(...)`, а не бросают исключение;
   `OperationCanceledException` остаётся сигналом отмены.
4. CA-материал и серверный серт:

   - прочитать ключ `EtcdDomainKeys.CertKey`; ключ отсутствует или ошибка
     чтения — лог `API TLS issue impossible: <reason>`, запись не меняется,
     клиенты не выпускаются, вернуть failed;
   - распарсить JSON и прочитать `client_ca_pem` + `client_ca_key_pem`;
     обе строки непустые и оба PEM-значения валидны — иначе тот же failed;
     при успехе собрать `ApiTlsCaMaterial(CaPem, CaKeyPem)`;
   - member list — источник фактических DNS-имён; при недоступности вернуть
     failed;
   - PEM-материал серверного ключа непарсируем, истёк, EKU неверен, цепочка
     не сходится или SAN неполон — выпуск;
   - SAN = канонический `etcdnode`, `etcd-seed`, `etcd-node-1..7`,
     `localhost`, `host.docker.internal`, IP `127.0.0.1` плюс фактические
     имена членов; дубликаты удаляются;
   - записать JSON, сохраняя оба CA-поля, `updated_by=etcdnode`, новый
     `updated_unix`; лог warning «API server certificate reissued — node
     restart required»;
   - валидный ключ не переписывается.

5. Клиентские серты:

   - обработать только `api-client=true`;
   - ключ `/workers/api_tls/clients/<name>`;
   - отсутствует/не парсится/истёк/EKU неверен/не подписан CA → выпуск;
   - валидный — ничего; удалённая декларация не удаляет ключ;
   - если CA-материал не собран — все клиентские ключи пропускаются,
     вернуть failed; при собранном материале отказ одного клиента
     не блокирует следующий;
   - JSON `updated_by=etcdnode`, `updated_unix` из `TimeProvider`.

6. Создать `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs`:

   ```
   internal sealed record LeaderFacts(
       IReadOnlyList<EtcdNodesParser.ManagedNodeState> Nodes,
       IReadOnlyList<ManagedDeadFact> Dead);

   internal sealed record LeaderTickPhases(
       Func<CancellationToken, Task<Result<LeaderFacts>>> Facts,
       Func<LeaderFacts, CancellationToken, Task<Result>> Membership,
       Func<LeaderFacts, CancellationToken, Task<Result>> Supervisor,
       Func<CancellationToken, Task<Result>> ApiTls,
       Func<CancellationToken, Task<Result>> Services);

   internal sealed class LeaderTick(
       LeaderTickPhases phases,
       ILogger<LeaderTick> logger)
   {
       public async Task<Result> RunAsync(CancellationToken ct);
   }
   ```

   `RunAsync` исполняет фазы в порядке `Facts` → `Membership` →
   `Supervisor` → `ApiTls` → `Services`. ApiTls и Services — единая
   завершающая цепочка одного тика, но перед каждым шагом этой цепочки
   работает один и тот же cancellation-гейт: если `ct.IsCancellationRequested`
   или результат предыдущей фазы содержит
   `Error is OperationCanceledException` (в том числе исключение, упакованное
   `Result.FromAsync`), немедленно пробросить `OperationCanceledException`
   (при фазовой ошибке — исходное исключение, иначе новое с текущим token)
   и не вызывать следующую фазу. Гейт выполняется до каждой фазы и после
   каждого завершившегося вызова; особенно после ApiTls — до Services.
   Для не-cancellation отказа каждая `Failed`
   и каждое исключение логируются и добавляются к списку ошибок. Если
   facts недоступны, membership/supervisor пропускаются, но api-tls и
   services вызываются, каждый — только после успешного прохождения гейта. Итог при ошибке —
   `Result.Failed(new AggregateException(errors))`; при успехе —
   `Result.Success()`. Snapshot-фазу не переносить.

7. В `ReconcileLoop` заменить приватный `TickLeaderAsync` вызовом
   `LeaderTick.RunAsync` внутри существующего `leaderLease`; кворум-гейт
   остаётся в `ReconcileLoop` до вызова `LeaderTick`. Фазы собираются
   из существующих `MemberListFailoverAsync`/`ReadNodesAsync`,
   `supervisor.ObserveAsync`, `membership.TickAsync`,
   `supervisor.RepairAsync` + `OrphanCleanupAsync`, api-tls и
   `services.TickAsync`. `ManagedServiceProcess` и `ApiTlsProcess`
   добавляются в зависимости `ReconcileLoop`; их singleton-регистрации в
   `Program.cs` разрешают конструктор. Отдельная DI-регистрация `LeaderTick`
   не нужна: объект с фазовыми делегатами создаётся в `ReconcileLoop`.
   `ReconcileLoop` получает агрегированный `Result` и логирует warning
   существующим кодом тика; исключение фазы наружу не выходит.
8. В `Program.cs` зарегистрировать singleton `ApiTlsProcess`:

   ```
   builder.Services.AddSingleton(sp => new ApiTlsProcess(
       sp.GetRequiredService<IEtcdGateway>(),
       [EtcdDomainKeys.LocalEndpoint],
       () => sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Services,
       sp.GetRequiredService<TimeProvider>(),
       sp.GetRequiredService<ILoggerFactory>()
           .CreateLogger<ApiTlsProcess>()));
   ```

   Фаза `ApiTls` в `LeaderTick` адаптирует результат:
   `IsSuccess` → `Result.Success()`, иначе `Result.Failed(error)`.
   Отказ TLS логируется в `LeaderTick`, сервисный тик всё равно
   выполняется. Если TLS-фаза вернула failed `OperationCanceledException`
   или token отменён, cancellation-гейт `LeaderTick` пробрасывает отмену до
   сервисного тика; потеря лидерства прерывает оба вызова через
   существующий linked token.
9. Юниты используют `Api.TestPki.GenerateCa` и `Api.TestPki.IssueCertificate`
   для CA, серверного и клиентского материала; fixture пишет оба CA-поля в
   серверный ключ. Отказные ассерты проверяют
   `Result<ApiTlsTickResult>.IsSuccess == false` и `Error` с причиной:

   - отсутствующий серверный ключ без CA-материала не выпускается и даёт
     failed; неполный серверный ключ с обоими CA-полями переписывается с
     полным SAN и обоими CA-полями;
   - серверный ключ с неполным SAN переписывается, валидный не переписывается;
   - серверный ключ не парсится → запись не меняется и результат failed
     (CA-материал из той же записи недоступен);
   - нет `client_ca_key_pem` — запись не меняется и результат failed;
   - битый `client_ca_pem` — выпуск невозможен;
   - отсутствующий клиентский ключ выпускается;
   - валидный клиентский ключ не переписывается;
   - битый/чужой/истёкший клиентский ключ переписывается;
   - сервис без `api-client` не получает ключ;
   - отказ первого клиента не блокирует второй;
   - `updated_by` клиента и сервера равен `etcdnode`.

10. Юнит `LeaderTickTests.MembershipFailure_StillCallsServiceTick`
    создаёт `LeaderTickPhases` напрямую: `Facts` возвращает пустой
    `LeaderFacts`, `Membership` бросает
    `InvalidOperationException("membership failed")`, `Supervisor` успешен,
    `ApiTls` выставляет `apiTlsCalled = true`, `Services` выставляет
    `serviceCalled = true`. После `RunAsync` тест проверяет: исключение
    не вышло наружу, `apiTlsCalled == true`, `serviceCalled == true`,
    `result.IsSuccess == false`, а `result.Error` содержит исходную ошибку
    membership (`AggregateException.InnerExceptions`).
11. Юнит `LeaderTickTests.CancellationInResult_StopsBeforeFollowingPhases`
    подставляет фазу `Facts`, возвращающую
    `Result<LeaderFacts>.Failed(new OperationCanceledException("tick
    canceled"))`, и отмечает `apiTlsCalled`/`serviceCalled`. После
    `RunAsync` тест ожидает `OperationCanceledException`; оба флага
    остаются `false`.
12. Юнит `LeaderTickTests.CancellationAfterApiTls_DoesNotCallServices`
    подставляет успешные `Facts`, `Membership` и `Supervisor`; `ApiTls`
    выставляет `apiTlsCalled = true` и возвращает
    `Result.Failed(new OperationCanceledException("api tls canceled"))`;
    `Services` выставляет `serviceCalled = true`. После `RunAsync` тест
    ожидает `OperationCanceledException`, проверяет
    `apiTlsCalled == true`, `serviceCalled == false` и исходный
    cancellation-error как причину отмены.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~ApiTlsProcessTests"
```

Ожидается 11 passed, 0 failed, 0 skipped. Затем гейт тестируемого тика:

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~LeaderTickTests"
```

Ожидается 3 passed, 0 failed, 0 skipped.

---

### T8. Ридер серверного серта и тексты TLS-ошибок

**Цель.** Стартовая грань агента читает новое необязательное поле
`client_ca_key_pem`; сообщения не отправляют оператора в несуществующие
панельные операции.

**Файлы:**

- изменить `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs`;
- изменить `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs`;
- изменить
  `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerApiCertReaderTests.cs`;

**Точные шаги.**

1. Обновить тесты: `ParsePayload` возвращает четвёртое поле
   `client_ca_key_pem`; без поля — null; битое поле — исключение. Красная фаза
   — компиляция падает из-за новой деконструкции; после расширения запись
   ассерт по `ClientCaKeyPem` падает, потому что поле не читается.
2. В `ManagedCertRead` добавить `string? ClientCaKeyPem = null` после
   `ClientCaPem`; в `ParsePayload` — чтение и возврат четвёртого значения.
3. В `TlsEndpoints.ConfigureMtls` сообщение для `ManagedCertStatus.Broken`
   заменить на текст: ключ `/workers/api_tls/etcdnode` битый
   (`<error>`); лидер EtcdNode перевыпускает его на следующем тике. Убрать
   упоминания `PUT api-cert`, `DELETE api-cert` и «панель».
4. Комментарий над `WorkerApiCertReader` заменить: ключ пишут seed на
   bootstrap и лидер при перевыпуске; агент только читает.
5. Добавить тест, что сообщение не содержит `PUT api-cert`, `DELETE api-cert`
   и содержит `leader EtcdNode`.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~WorkerApiCertReaderTests"
```

Ожидается все тесты класса passed; новых — 3; 0 skipped.

---

### T9. Seed-записи adminpanel и ключа CA

**Цель.** Seed на bootstrap дописывает только отсутствующие ключи панели и
ключ CA; при N=0 декларация сервиса не создаётся.

**Файлы:**

- изменить `src/DataCluster.EtcdNode.App/Options.cs`;
- изменить `src/DataCluster.EtcdNode.App/Program.cs`;
- изменить `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs`;
- изменить `src/tests/DataCluster.EtcdNode.UnitTests/EtcdNodeEnvTests.cs`;
- изменить
  `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeEnvRenderTests.cs`;
- изменить
  `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/SeedBootstrapProcessTests.cs`.

**Точные шаги.**

1. Сначала написать юниты. Красная фаза: после компиляционных заглушек
   новых опционных типов первыми падают
   `EtcdNodeEnvTests.SeedSettings_AdminPanel_N3_WritesDeclarationAndEndpoints`
   (в ожидаемом словаре нет пяти ключей декларации и endpoint-ключей),
   `EtcdNodeEnvTests.SeedSettings_AdminPanelAuthAndTls_OnlyWhenEnvSet`
   (нет ключей auth/TLS),
   `EtcdNodeEnvRenderTests.RenderFullEnv_ContainsAdminPanelAndClientCaKey`
   (нет новых env-переменных),
   `SettingsFromEtcdTests.BuildApiCertJson_ContainsClientCaKeyOnlyWhenConfigured`
   (`client_ca_key_pem` отсутствует) и
   `EtcdNodeEnvTests.SeedSettings_N0_DoesNotWriteServiceDeclaration_LogsReason`
   (`CapturingLogger` не видит skip-warning). Тест-хранитель
   `SeedBootstrapProcessTests.ExistingAdminPanelServiceAndApiCertKeys_NeverOverwritten`
   добавляется в этой же фазе и на текущем механизме `NotExists` остаётся
   зелёным; его покраснение означает, что seed начал перезаписывать
   существующие ключи. Только после этого делать зелёную фазу шагами 2–6.
2. Добавить в `TlsOptions` поле `ClientCaKeyPem` и чтение env
   `ETCDNODE_API_TLS_CLIENT_CA_KEY`; в `RenderFullEnv` — `PutIf`.
3. Добавить `AdminPanelOptions(AuthPasswordHash, TlsCertPem, TlsKeyPem)` в
   `EtcdNodeOptions`, чтение env
   `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH`,
   `ETCDNODE_ADMINPANEL__TLS__CERT`, `ETCDNODE_ADMINPANEL__TLS__KEY`,
   клонирование в `Merge/Clone`, `PutIf` в `RenderFullEnv`.
4. Изменить сигнатуру `BuildSeedSettings(EtcdNodeOptions o, int?
   declaredNodes = null)`. Записи панели:

   - всегда при заданных env: `/settings/adminpanel/auth/passwordHash`,
     `/settings/adminpanel/tls/cert`, `/settings/adminpanel/tls/key`;
   - при `declaredNodes > 0`: ровно пять базовых ключей adminpanel из
     канона `00 §6.1` + env
     `ADMINPANEL_ETCD__ENDPOINTS__0..N-1` =
     `http://etcd-node-<k>:2379`, `k=1..N`;
   - при `declaredNodes == 0` или `null`: ни одного ключа
     `/settings/services/adminpanel/**`.

5. Изменить сигнатуру
   `BuildSeedSettings(EtcdNodeOptions o, int? declaredNodes = null,
   ILogger? logger = null)`. При `declaredNodes == 0` логировать warning
   «панель не объявляется: нет managed endpoints» через переданный logger.
   В `Program.cs` создать bootstrap-логгер до seed-бутстрапа, вызвать
   `EtcdNodeEnv.ParseSeedNodes`, передать результат и логгер в
   `BuildSeedSettings`; отдельная ветка лога в `Program.cs` не нужна.
6. В `BuildApiCertJson` добавить сериализацию `client_ca_key_pem`, когда env
   задан; `client_ca_pem` сохраняет прежнюю опциональность; `updated_by`
   остаётся `etcdnode-seed`.
7. Юниты:

   - N=3 — ровно пять базовых ключей + три endpoint-ключа;
   - N=0 — нет `/settings/services/adminpanel/**`; `CapturingLogger`
     содержит warning «панель не объявляется: нет managed endpoints»;
   - `ParseSeedNodes` отсутствует — декларации нет;
   - auth/TLS панели пишутся, если env заданы, и не пишутся при null/пустом env;
   - `RenderFullEnv` содержит все четыре новых env, `RenderManagedEnv` — только
     `ETCDNODE_ROLE`;
   - `BuildApiCertJson` содержит `client_ca_key_pem` только при заданном env;
   - в `SeedBootstrapProcessTests` добавить
     `ExistingAdminPanelServiceAndApiCertKeys_NeverOverwritten`: до seed
     записать в `gateway.Store` три ключа
     `/settings/adminpanel/auth/passwordHash`,
     `/settings/adminpanel/tls/cert`, `/settings/adminpanel/tls/key`,
     декларацию `/settings/services/adminpanel/image` и серверный ключ
     `/workers/api_tls/etcdnode` с `client_ca_key_pem`; после
     `ExecuteAsync` ассертить неизменность всех пяти значений, успешный
     исход и запись отсутствующих seed-ключей через txn `NotExists`.

**Проверка.**

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --nologo --filter "FullyQualifiedName~SettingsFromEtcdTests|FullyQualifiedName~EtcdNodeEnvTests|FullyQualifiedName~SeedBootstrapProcessTests"
```

Ожидается все тесты трёх классов passed; новых — 9
(5 `EtcdNodeEnvTests` + 2 `EtcdNodeEnvRenderTests` +
1 `SettingsFromEtcdTests` + 1 `SeedBootstrapProcessTests`); 0 skipped.

---

### T10. Подготовка и интеграционные тесты жизненного цикла сервисов

**Цель.** Проверить реальный docker-факт: живой лидер создаёт, поднимает и
пересоздаёт сервис, не трогает чужой контейнер и не удаляет сервис при снятии
декларации; при смене лидера операция доводится.

**Файлы:**

- изменить `src/tests/DataCluster.E2ePrepare/Program.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`.

**Точные шаги.**

1. В `E2ePrepare` добавить фазу `EnsureServiceProbeImageAsync`: проверить
   `docker image inspect 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`;
   если образа нет — `docker pull`; вывод с
   `[PHASE] e2e-prepare: service probe image ...` и таймингом. Образ не
   пушится в registry.
2. Создать отдельную фикстуру с тегом `RunTag = Guid...8`. Все имена объектов
   прогона начинаются с общего префикса `etcdn-svc-<RunTag>`:
   сеть `etcdn-svc-<RunTag>-net`, узлы
   `etcdn-svc-<RunTag>-node1..3`, foreign-контейнер
   `etcdn-svc-<RunTag>-foreign` из того же probe-образа. Имя сервиса
   генерирует `ServiceName(scenario)` =
   `etcdn-svc-<RunTag>-svc-<scenario>`; сценарии используют `create`,
   `stopped`, `drift`, `foreign`, `takeover` и `removal`. Три контейнера
   `datacluster/etcdnode:dev`, единая тестовая сеть, динамические host-порты
   для контейнерных 2379 и 8080, bind `/var/run/docker.sock`, внешний режим и
   серверный/CA env из `Api.TestPki`.
3. В `InitializeAsync` поднять три узла, дождаться etcd и API; поставить
   `/settings/docker/**`, `/settings/etcdnode/**`,
   `/workers/api_tls/etcdnode` с `client_ca_pem` и `client_ca_key_pem`.
   Ничего из `/settings/services/**` не ставить до конкретного теста.
4. Per-scenario setup/reset делает helper
   `ResetScenarioAsync(scenario)`: удаляет/перезаписывает только декларацию
   `ServiceName(scenario)`, точный контейнер этого имени и точный ключ
   `/workers/api_tls/clients/<ServiceName(scenario)>`, затем ассерт-гейт, что
   этих объектов нет. Сценарий не читает и не сбрасывает объекты другого
   сценария; takeover стартует без готового контейнера чужого сценария.
5. Host-порт сервиса выделяется перед декларацией: helper
   `ProbeFreeTcpPort()` открывает `TcpListener(IPAddress.Loopback, 0)`,
   читает порт, закрывает listener. Полученное число подставляется в
   `ports/0/host`; `HostPort=0` не используется. После Running фактический
   маппинг проверяется по inspect. Если create/Running не получены — тест
   падает с диагностикой «port collision / probe port»; повторный зонд не
   вводится.
6. Teardown при любом исходе:

   - снять docker-логи и inspect всех контейнеров с префиксом
     `etcdn-svc-<RunTag>` в `/tmp/datacluster-etcdn-services-<RunTag>/`;
   - удалить префиксы `/settings/`, `/etcd/`, `/workers/api_tls/` своего
     endpoint;
   - до dispose Testcontainers вызвать helper
     `AssertEtcdPrefixesEmptyAsync(endpoint)` для каждого удалённого
     префикса: `RangeAsync(prefix, ...)` обязан вернуть пустой список; при
     остатке — fail с перечислением ключей;
   - dispose трёх Testcontainers и foreign-контейнера;
   - `docker rm -f` только контейнеров `etcdn-svc-<RunTag>-svc*` и
     `etcdn-svc-<RunTag>-foreign` (второй также через dispose);
   - удалить только свои тома с префиксом `etcdn-svc-<RunTag>`;
   - удалить сеть; ассерт чистоты: нет контейнеров, томов и сети с префиксом
     `etcdn-svc-<RunTag>`.

7. Тесты (каждый начинает с `ResetScenarioAsync` и в `finally` удаляет свою
   декларацию/ключ, затем точный сервисный контейнер этого сценария):

   - `Leader_CreatesAndStartsService`: декларация
     `ServiceName("create")` из probe-образа, env, probed host-порт; ожидание
     Running ≤ 30 с; inspect подтверждает hostname, alias, порт, env и
     restart policy;
   - `Leader_StartsStoppedService`: сценарий `stopped`; после создания тест
     делает `docker stop`, ожидание возврата Running ≤ 30 с без пересоздания
     (ID прежний);
   - `Leader_ReplacesDriftedService`: сценарий `drift`; после создания
     меняется env декларации; ожидание нового ID ≤ 30 с и нового env;
   - `Leader_DoesNotTouchForeignContainer`: сценарий `foreign`;
     foreign-контейнер создан тестом; после тиков его ID/StartedAt не меняются;
   - `LeaderTakenOver_FinishesServiceOperation`: сценарий `takeover`;
     ставится декларация и ожидается начало docker-операции (контейнер создан
     или запущен); текущий лидер останавливается штатным docker-механизмом
     окружения; тест ждёт нового `/etcd/leader` ≤ 30 с и затем доводку
     Running ≤ 30 с; результат — тот же канонический контейнер сервиса;
   - `RemovingDeclaration_KeepsServiceAndClientCert`: сценарий `removal`;
     декларация удалена; контейнер и ключ клиента остаются; их удаляет
     per-scenario cleanup/teardown.

8. Все ожидания — поллинг не чаще 1 с с дедлайном ≤ 30 с; никаких
   фиксированных снов и скипов; порты не литеральные.

**Проверка.** Сначала отдельная Release-сборка тестового проекта:

```
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --nologo
```

Затем фильтрованная серия только с `--no-build`:

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~ManagedServicesLiveTests"
```

Ожидается 6 passed, 0 failed, 0 skipped. Телеметрия есть в
`/tmp/datacluster-etcdn-services-<RunTag>/`; teardown чист.

---

### T11. Интеграционные тесты выпуска сертов и mTLS

**Цель.** Проверить в реальном контуре выпуск клиентского серта лидером,
перевыпуск серверного серта с неполным SAN и mTLS-вызов API этим сертом.

**Файлы:**

- использовать
  `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`;
- создать
  `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs`;
- использовать существующий `Api.TestPki`; новые проектные пакеты не добавляются.

**Точные шаги.**

1. Каждый сценарий задаёт `scenario` (`issue`, `valid`, `broken`,
   `server-san`, `mtls`, `foreign-api`), использует
   `ServiceName(scenario)` из фикстуры T10 и начинает с
   `ResetScenarioAsync(scenario)`. В `finally` сценарий восстанавливает
   baseline `/workers/api_tls/etcdnode`, если менял его, удаляет свою
   декларацию, точный клиентский ключ и точный сервисный контейнер.
   Сценарии не зависят от клиентского ключа или контейнера другого сценария.
2. Тест `Leader_IssuesClientCert_ForApiClientService`: ставит декларацию
   `ServiceName("issue")` с `api-client=true`; ждёт ключ
   `/workers/api_tls/clients/<name>` ≤ 30 с; парсит JSON; проверяет CN,
   EKU clientAuth, цепочку против `client_ca_pem`, `updated_by=etcdnode`,
   сохранность обоих CA-полей серверного ключа.
3. Тест `ValidClientCert_IsNotRewritten`: сценарий `valid`; после выпуска
   снимает `updated_unix` и PEM; ждёт два тика; значение осталось прежним.
4. Тест `BrokenClientCert_IsReissued`: сценарий `broken`; до замены снимает
   `cert_pem` и thumbprint исходного сертификата; заменяет свой клиентский
   ключ битым JSON; ждёт валидный ключ ≤ 30 с. Ассертит, что `cert_pem`
   изменился и thumbprint нового сертификата не равен исходному, а
   `updated_by=etcdnode`; `updated_unix` не ассертится как строго
   возрастающий (секунды могут совпасть).
5. Тест `IncompleteServerSan_IsReissued`: сценарий `server-san`; заменяет
   серверный ключ сертом, выпущенным тем же CA, но только с SAN текущих
   узлов, сохраняя в JSON оба CA-поля; ждёт, что серверный ключ снова
   валиден и содержит канонические
   `etcdnode`, `etcd-seed`, `localhost`, `host.docker.internal`,
   `127.0.0.1` и `etcd-node-1..7`; лог прогона содержит «node restart
   required». Автоматического рестарта узлов тест не делает и не требует.
6. Тест `ClientCertFromEtcd_CallsMtlsApi`: сценарий `mtls`; берёт ключ
   `/workers/api_tls/clients/<ServiceName("mtls")>` из etcd, строит
   HttpClient с серверной валидацией по `client_ca_pem` и клиентским
   сертом; вызывает `GET /api/config` на открытый динамический порт агента;
   ожидает HTTP 200.
7. Тест `ForeignClientCert_Api_401`: сценарий `foreign-api`; использует
   второй CA и его клиентский серт; тот же API endpoint отвечает 401.
8. Teardown фикстуры T10 удаляет ключи и вызывает
   `AssertEtcdPrefixesEmptyAsync`: range `/settings/`, `/etcd/` и
   `/workers/api_tls/` на своём endpoint обязан быть пуст; no skips, no fixed
   sleeps. `GetMappedPublicPort`
   используется только для портов Testcontainers-узлов; host-порт сервиса —
   из зонда `ProbeFreeTcpPort()`, фактический маппинг — из inspect.

**Проверка.** Сначала отдельная Release-сборка тестового проекта:

```
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --nologo
```

Затем фильтрованная серия только с `--no-build`:

```
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo --filter "FullyQualifiedName~ApiTlsLiveTests"
```

Ожидается 6 passed, 0 failed, 0 skipped.

---

### T12. Финальные гейты, зачистка и проверка объёма

**Цель.** Подтвердить свежий Release, три обязательные серии, чистый docker и
ограниченный дифф.

**Файлы.** Изменений нет; гейты по всем файлам T1–T11.

**Точные шаги.**

1. Release-сборка одной командой:

   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
   ```

   Ожидается `Build succeeded`, 0 Warning(s), 0 Error(s).

2. Юнит-тесты только с `--no-build`, одной командой проекта:

   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo
   ```

   Ожидается финальная строка Passed!; Failed = 0, Skipped = 0.

3. Docker-юниты новой функциональности:

   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo
   ```

   Ожидается Passed!, Failed = 0, Skipped = 0.

4. Подготовка docker-статики отдельной командой:

   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release
   ```

   Ожидается финальная `[PHASE] e2e-prepare: done` и наличие образов
   `datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`,
   `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`.

5. Интеграционная серия отдельной командой только с `--no-build`:

   ```
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo
   ```

   Ожидается Passed!, Failed = 0, Skipped = 0. Упавший тест не перезапускается:
   сначала разбираются артефакты `/tmp/datacluster-*`.

6. После финальной строки — проверка остатков этого этапа:

   ```
   docker ps -a --filter name=etcdn-svc- --format '{{.Names}}'
   docker volume ls --filter name=etcdn-svc- --format '{{.Name}}'
   docker network ls --filter name=etcdn-svc- --format '{{.Name}}'
   ```

   Каждая команда обязана напечатать пустой вывод. Если есть остаток —
   собственные объекты удаляются по RunTag, чужие не трогаются; причина
   фиксируется в задаче/логе.

7. Гейт объёма по base-коммиту, зафиксированному в разделе 2:

   ```
   git status --short
   git diff --stat "$BaseCommit"..HEAD
   git diff --check "$BaseCommit"..HEAD
   ```

   `git status --short` пуст, кроме служебных `stage-2/plan.md` и
   `stage-2/review.md`, если они ещё не закоммичены;
   `git diff --stat "$BaseCommit"..HEAD` содержит только файлы раздела 6;
   `git diff --check "$BaseCommit"..HEAD` чист. Служебные plan/review
   проверяются отдельно и исключаются из кодового объёма.
   В кодовом диффе нет `arch/**`,
   `docs/superpowers/.../spec.md`, `pg/**`, `deploy/**`.

## 4. Гейты этапа

| Гейт | Команда/проверка | Успех | Провал |
|---|---|---|---|
| Компиляция | T12 §1 | Build succeeded; 0 errors/warnings | остановка, фикс ошибки, повтор после правки в своей задаче |
| Юниты EtcdNode | T12 §2 | Passed!, 0 failed/skipped | не переходить к docker-гейтам; разбор фильтром |
| Юниты Shared.Docker | T12 §3 | Passed!, 0 failed/skipped | остановка; разбор фейка/DTO |
| Статика docker | T12 §4 | финальный `[PHASE]`, три образа есть | не запускать интеграцию; причина в логах процесса |
| Интеграции EtcdNode | T12 §5 | Passed!, 0 failed/skipped | телеметрию анализировать без повторного запуска; повтор только после сформулированных причин и с ведущим |
| Интеграции задач T10/T11 | Release-сборка IntegrationTests, затем фильтр T10/T11 с `--no-build` | Passed!, 0 failed/skipped | не переходить к следующей задаче; телеметрию разбирать без перезапуска |
| Чистота docker | T12 §6 | пустой вывод по префиксу `etcdn-svc-` | own-only удаление своего RunTag, отчёт о причине |
| Объём | T12 §7, раздел 2 | только допустимые файлы от `BaseCommit..HEAD`; `diff --check` чист | удалить/откатить лишнее до коммита |

Дополнительный тестовый гейт каждой задачи — её фильтр из раздела 3.
Для фильтрованных интеграционных задач T10/T11 этот гейт — две команды:
Release-сборка `DataCluster.EtcdNode.IntegrationTests`, затем `dotnet test
--no-build`; финальный гейт T12 его не заменяет. Все численные бюджеты
сохраняются; интеграционные ожидания — поллинги ≤ 30 с, `NodeBootSec`
не меняется.

## 5. Риски

| Риск | Последствие | Обнаружение / митигация |
|---|---|---|
| `TreatWarningsAsErrors` и добавление метода/поля Shared ломают другие фейки | сборка/тесты падают | T3 сначала юнит; полная Release-сборка T12; фейках только добавляем optional поле, `IDockerImageInspector` отдельный |
| Сравнение полного `Config.Env` увидит базовый env образа как дрифт | пересоздание сервиса каждый тик | T4 сравнивает только ключи декларации; тест «image base env не дрифт» |
| Реальный docker-вызов из агента конфликтует с чужими объектами | снос чужого контейнера | GUID в именах; процесс вызывает только `etcdn-svc-<RunTag>-svc-<scenario>`; интеграционный foreign-тест; teardown own-only |
| Проблема сети/портов в интеграциях даёт ложный фейл этапа | потеря времени | динамические порты, `[PHASE]` и docker-логи до удаления; повтор после разбора запрещён без ведущего |
| CA-ключ попадает в ответ/API панели | утечка | этап не добавляет API чтения; `AdminPanel`/StartupPanel вне этапа; серверный ключ по-прежнему только записывается |
| Изменение лидера посреди docker-операции | полусозданный контейнер | решения по факту inspect; create 409/start 304/remove 404 идемпотентны; takeover повторяет тик |
| Отказ фазы лидерского тика прервёт следующие процессы | e-services не выполнится после ошибки membership/supervisor | `LeaderTick` ловит не-cancellation исключения, логирует и агрегирует; обычный `OperationCanceledException` и упакованный в `Result` проходят гейт; units `MembershipFailure...` и `CancellationInResult...` |
| Отмена упакована gateway в `Result.Failed` | тик продолжит ApiTls/Services после потери lease | перед каждым шагом завершающей цепочки ApiTls→Services и после каждого результата действует один гейт; units `CancellationInResult...` и `CancellationAfterApiTls...` |
| Inspect-ошибка трактуется как отсутствие контейнера | чужой/временный отказ вызывает create | только HTTP 404 нормализуется в `actual=null`; другой inspect-отказ — `FAILED`; units 404 и unreachable |
| Каталог сервисов и docker-снапшот обновляются раздельно | лидер видит новую сеть со старым каталогом | каталог в одном снапшоте `EtcdNodeOptions`, одна публикация `Set`; unit live-обновления |
| Нет CA-материала в старом контуре | сервис есть, мутации нет | T7 пишет лог и повторяет; контейнер создаётся независимо; интеграционный юнит покрывает отказ |
| `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` недоступен в registry | подготовка падает | E2ePrepare проверяет/тянет только этот long-running образ с `[PHASE]`; замена без согласования запрещена; T10 не добавляет команду в декларацию |
| Двойной запуск интеграций поверх незачищенной серии | коллизии/фантомные объекты | teardown-ассерты и T12 §6; перед серией остатки `etcdn-svc-` отсутствуют |

План отката: до коммитов — `git restore` изменённых файлов и удалить новые;
после промежуточного коммита — `git revert` соответствующего коммита. Данных
etcd прод-контура этап не меняет: seed пишет только отсутствующие ключи.

## 6. Объём диффа и коммиты

**Новые файлы:**

- `src/DataCluster.EtcdNode.Core/Etcd/ServiceCatalog.cs`;
- `src/DataCluster.EtcdNode.Core/Services/ServiceDecision.cs`;
- `src/DataCluster.EtcdNode.Core/Services/ManagedServiceProcess.cs`;
- `src/DataCluster.EtcdNode.App/Loops/LeaderTick.cs`;
- `src/DataCluster.EtcdNode.App/SettingsAwareServiceDocker.cs`;
- `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs`;
- `src/DataCluster.EtcdNode.Core/Tls/ApiTlsJson.cs`;
- `src/DataCluster.EtcdNode.Core/Tls/ApiTlsCertificateFactory.cs`;
- `src/DataCluster.EtcdNode.Core/Tls/ApiTlsValidator.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/CapturingLogger.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Etcd/ServiceCatalogTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ServiceDecisionTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsAwareServiceDockerTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ManagedServiceProcessTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/LeaderTickTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Tls/ApiTlsMaterialTests.cs`;
- `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/DockerEngineImageIdTests.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/EtcdNodeServicesEnvironment.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ManagedServicesLiveTests.cs`;
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/ApiTlsLiveTests.cs`.

**Изменяемые файлы:**

- `src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj` —
  только `<Compile Include>` существующего `Api/TestPki.cs`;
- `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs`;
- `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`;
- `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`;
- `src/DataCluster.EtcdNode.App/EtcdNodeSettingsApplier.cs`;
- `src/DataCluster.EtcdNode.App/Options.cs`;
- `src/DataCluster.EtcdNode.App/Program.cs`;
- `src/DataCluster.EtcdNode.App/Loops/ReconcileLoop.cs`;
- `src/DataCluster.EtcdNode.App/Api/WorkerApiCertReader.cs`;
- `src/DataCluster.EtcdNode.App/Api/TlsEndpoints.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerApiCertReaderTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/App/EtcdNodeEnvRenderTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/EtcdNodeEnvTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Provisioning/SeedBootstrapProcessTests.cs`;
- `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs`;
- `src/tests/DataCluster.E2ePrepare/Program.cs`.

Ожидаемый объём: 2.85–3.45 тыс. добавленных строк и 180–280
изменённых/удалённых строк, не считая пустых строк; это код и тесты, без
документов. `LeaderTick` добавляет оркестрацию, гейт отмены и два юнита, но
не переносит snapshot-фазу; каталог сервисов входит в снапшот; capturing-
логгер только тестовый. Тестируемый тик включает три юнита отмены и
частичного отказа. Превышение — сигнал лишнего скоупа, а не «просто
объём».

**Коммиты этапа:**

1. `feat(datacluster): parse service settings and docker image facts` — T1–T4.
2. `feat(datacluster): reconcile managed services` — T5.
3. `feat(datacluster): issue and validate api tls certificates` — T6–T8.
4. `feat(datacluster): seed adminpanel settings and ca key` — T9.
5. `test(datacluster): managed services and api tls integrations` — T10–T11,
   затем гейты T12 и фиксация их результатов.

Каждый коммит собирается; финальные Release-гейты выполняются на последнем
коммите. Коммит/пуш в `main` не входит в этап.

## 7. Что не трогать

- `arch/**` — канон принят этапом 1; расхождение фиксируется ревью, а не правкой.
- `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md` и
  `stage-2/review.md` в диффе кода.
- `src/DataCluster.StartupPanel.*`, `src/AdminPanel.*`, `docker/**`,
  `deploy/**`, `dev-stand/**`.
- `pg/**` — только чтение.
- Численные бюджеты: `NodeBootSec ≤ 100`, `ScanIntervalSec`,
  `KeepaliveSec`, TTL 15 с, таймауты etcd/docker, порог watchdog.
- Existing `/etcd/*`-контракты и writer/reader прав; только добавляются
  клиентские ключи `/workers/api_tls/clients/<name>`.
- Docker сети/тома вне собственных тестовых RunTag и `etcd-node-*`-объектов
  других задач.
- Метрические серии: новых доменных серий не вводить, использовать общий
  результат тика `ReconcileLoop`.

## 8. Порядок работ

1. T1 → T2: модель, валидация, снапшот.
2. T3 → T4: docker image ID и чистые решения.
3. T5: процесс `e-services` и его подключение.
4. T6 → T7 → T8: материал сертов, процесс `f-api-tls`, стартовый ридер.
5. T9: seed-записи.
6. T10 → T11: интеграционные фикстуры и сценарии.
7. T12: полная Release-сборка, юниты, статика, интеграции, чистота, объём.
8. Передача на код-ревью: путь плана, состояние гейтов, непроверенное.
