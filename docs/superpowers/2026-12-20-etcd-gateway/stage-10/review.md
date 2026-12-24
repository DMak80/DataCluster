# Ревью плана этапа 10 — первое

- **Вид:** план, первое ревью.
- **Дата:** 2026-12-24.
- **Что ревьюится:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md`, базовый коммит `64ca91d`, ветка `feat-adminpanel` (worktree `.worktrees/feat-adminpanel`).

## Чек-лист проверок

- [x] Чтение обязательных правил и плана целиком: правила прочитаны, план прочитан полностью (2235 строк).
- [x] Сверка со спекой (`spec.md` §4.4, §5.2, §5.3, §6.2, §7) и черновиком (`draft.md` §«discovery», вопросы 6–7).
- [x] Сверка с каноном `arch/adminpanel/01-architecture.md`, `02-etcd-contract.md`, `arch/etcdnode/07-api.md` §3, `arch/etcdnode/00-etcd-contract.md` §6.1–§7, `arch/etcdnode/09-api-sections.md` §1–§3, `arch/etcdnode/processes/e-services.md`, фактическим кодом AdminPanel на базовом коммите.
- [x] Буквальная исполнимость (пути, строки, сниппеты, порядок задач, гейты, счётчики, границы диффа) — найдены дефекты N1, N2, N6, N9, N10; см. пункты.
- [x] Отсутствие самовольного расширения скоупа: перевод данных/мутаций на `/api/admin-panel/*`, удаление etcd-клиента и `/keys`/`/cluster/*` оставлены этапу 11 (план:129–168, 2192–2210); изменения `OwnClient*`/env TLS относятся к «клиентский сертификат из env» (§5.2 спеки).
- [x] Достаточность тестов: 118 unit / 9 integration арифметически сходятся (проверено по базовым файлам: 93 `[Fact]`/`[Theory]` + теория `PasswordHashTests` на 4 случая = 96, план:359–361); найдены пробелы N4, N5.
- [x] Имена env: `ADMINPANEL_API__ENDPOINTS__0..N` и `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` совпадают с каноном (`arch/adminpanel/01-architecture.md:107–109`, `arch/etcdnode/00-etcd-contract.md:242`) и маппингом `AdminPanelEnvironmentSource.MapKey` (`AdminPanelEnvironmentSource.cs:48–53`); атрибуты `[ConfigurationKeyName("client_cert"/"client_key"/"client_ca_pem")]` (план:522–524, 843–852) соответствуют ключам `AdminPanel:api:tls:client_*`.
- [x] Оформление пунктов по шаблону, вердикт, счётчики — заполнено ниже.

## Что сверялось

- Спека: `docs/superpowers/2026-12-20-etcd-gateway/spec.md` (§4.4 discovery, §5.2 изменения AdminPanel, §5.3, §6.2 покрытия, §7 этап 10).
- Черновик: `docs/superpowers/2026-12-20-etcd-gateway/draft.md` (строки 76–83, 228–245).
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md` целиком.
- Канон: `arch/adminpanel/01-architecture.md`, `arch/adminpanel/02-etcd-contract.md`, `arch/etcdnode/07-api.md` §3, `arch/etcdnode/00-etcd-contract.md` §6.1 и §7, `arch/etcdnode/09-api-sections.md`, `arch/etcdnode/processes/e-services.md`.
- Фактический код (база `64ca91d`): `Program.cs`, `AdminPanelEnvironmentSource.cs`, `EtcdOptions.cs`, `WorkerApiOptions.cs`, `appsettings.json` (по плану), `WorkerTlsMaterial.cs`, `WorkerTlsHandler.cs`, `CertificateCheckService.cs`, `PanelSettingsSnapshot.cs`, `PanelSettingsParser.cs`, `PanelSettingsRefresher.cs`, `SnapshotRefresher.cs`, `SnapshotBuilder.cs`, `SnapshotStore.cs` (по плану), `EtcdSnapshot.cs`, `WorkerEndpoint.cs`, `Parsing/WorkerEndpointsParser.cs`, `Workers/WorkerApiGateway.cs`, `Workers/WorkerHealthPoller.cs`, `Workers/IWorkerApiGateway.cs`, `Alerting/Rules/WorkerApiUnreachableRule.cs`, тесты AdminPanel Unit/Integration, `FakeEtcdNodeAgent.cs`, `EtcdContainerFixture.cs`, `TestPki.cs`, `TlsMaterial.cs`, `TlsChain.cs`, `Result.cs`, проектные `.csproj`/`Directory.Build.props`.
- Вне объёма: фактическая сборка/тесты/рантайм (ревьюер только читает), изменения EtcdNode/StartupPanel/Shared (план их не меняет), этапы 11–13.

## Метод

Прочитаны план, спека, черновик, канон и перечисленные файлы кода и тестов на базовом коммите. Сборка, тесты, `git`/`grep`/shell-команды не запускались; номера строк и цитаты взяты из прочитанных файлов. Счётчики тестов сверены с атрибутами тестов и планом.

## Вердикт

**Правки нужны, блокеров нет.**

- Критично: **0**
- Высокая: **2**
- Средняя: **3**
- Низкая: **5**
- NIT: **0**

## Проверка пунктов предыдущего ревью

Первое ревью — таблица не ведётся.

## Пункты

1. **[Высокая] После удаления `apiTask`/`api` в `SnapshotRefresher` остаётся неутверждённая ссылка `!api.IsSuccess` — задача 4 не собирается**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:1618–1621` (шаг 4 задачи 4); фактический код `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs:107–108`.
   - **Почему дефект:** план предписывает удалить `apiTask`, `var api = await apiTask`, элемент `reads` и `apiParsed`, но не предписывает убрать `!api.IsSuccess` из условия отказа тика. При буквальном выполнении правок переменная `api` исчезает, а условие `if (!config.IsSuccess || ... || !api.IsSuccess || ...)` остаётся — компиляция падает с ошибкой неопределённой переменной; зелёная фаза задачи 4 («Release-сборка — 0 ошибок», план:1743–1748) недостижима без незапланированной правки.
   - **Правка:** в задаче 4, шаг 4 явно указать: в условии `if (!config.IsSuccess || !nodes.IsSuccess || !snapshots.IsSuccess || !api.IsSuccess || !serverCert.IsSuccess || !clients.IsSuccess || !services.IsSuccess)` удалить `|| !api.IsSuccess` (строки 107–108 базового файла), сохранив остальные проверки.
   - **Доказательство:** план:1618–1620 «удалить строку 90 (`apiTask`), строку 100 (`var api = await apiTask;`), строку 115 (`("/etcd/api/", api.Value)` в `reads`), строку 171 (`apiParsed`), строку 195 (`parseErrors.AddRange(apiParsed.Errors);`)»; фактический код `SnapshotRefresher.cs:107–108`: `if (!config.IsSuccess || !nodes.IsSuccess || !snapshots.IsSuccess || !api.IsSuccess` / `|| !serverCert.IsSuccess || !clients.IsSuccess || !services.IsSuccess)`.

2. **[Высокая] Задача 4 предписывает заменить вызов `RefreshOnceAsync` в `WorkerApiIntegrationTests` на проверку алерта — без тика обновления алерт не появится**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:1728–1731`; фактический тест `src/tests/DataCluster.AdminPanel.IntegrationTests/WorkerApiIntegrationTests.cs:75–77`; обновление алертов только в тике `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs:160–163, 210–213, 275–278`.
   - **Почему дефект:** формулировка «в конце вместо `DeleteKeyAsync(...)` → `discovery.Replace([]);` и `await snapshotRefresher.RefreshOnceAsync(...)` → `store.Current!.Alerts.Should().Contain(...)`» читается как замена вызова `RefreshOnceAsync` на ассерт. После `discovery.Replace([])` снапшот ещё хранит прежние `WorkerEndpoints` и алерты, вычисленные на прошлом тике; без следующего `RefreshOnceAsync` условие `WorkerApiUnreachableRule` (`snapshot.WorkerEndpoints.Count > 0`, `WorkerApiUnreachableRule.cs:12`) остаётся ложным и тест падает.
   - **Правка:** явно записать: `await fixture.DeleteKeyAsync(...)` заменить на `discovery.Replace([]);`, **оставить** `(await snapshotRefresher.RefreshOnceAsync(...)).IsSuccess.Should().BeTrue();` и только затем проверять `store.Current!.Alerts.Should().Contain(a => a.Id == "worker-api-unreachable:etcdnode")`.
   - **Доказательство:** план:1728–1731 «в конце вместо `DeleteKeyAsync("/etcd/api/etcd-node-1")` → `discovery.Replace([]);` и `await snapshotRefresher.RefreshOnceAsync(...)` → `store.Current!.Alerts.Should().Contain(a => a.Id == "worker-api-unreachable:etcdnode")`»; `WorkerApiIntegrationTests.cs:75–77`: `await fixture.DeleteKeyAsync(...); (await snapshotRefresher.RefreshOnceAsync(...)).IsSuccess.Should().BeTrue(); store.Current!.Alerts.Should().Contain(...)`; `SnapshotRefresher.cs:210–213` устанавливает `Alerts` только после вычисления тика.

3. **[Средняя] `DiscoveryPoller` принимает любой `2xx` с JSON-массивом вместо только `200`, вопреки канону задачи 0 и матрице §3.2**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:541–542, 726–729, 1445–1450`.
   - **Почему дефект:** канон задачи 0 и матрица поведения фиксируют: успех — только ответ `200` с JSON-массивом; «не‑`200` (401/403/404/503 и т. п.)» — отказ кандидата и переход к следующему. В сниппете `DiscoveryPoller` проверка `if (!response.IsSuccessStatusCode)` пропускает `201/202/206` и т. п.; ответ `202`/`201` с JSON-массивом заменит последний список, хотя по плану должен считаться отказом кандидата. Это расхождение кода и вводимого им же канона.
   - **Правка:** заменить условие на проверку точного кода `if (response.StatusCode != HttpStatusCode.OK)` (или `(int)response.StatusCode != 200`), чтобы не‑`200` стабильно шёл ветку `continue` с `lastError = $"HTTP {(int)response.StatusCode}"`.
   - **Доказательство:** план:541–542: «кандидат ответил `200` с JSON-массивом … | … | не‑`200` (401/403/404/503 и т. п.) … следующий кандидат»; план:727–729: «перебор последовательный до первого ответа `200`. Ответ `200` с JSON-массивом (включая пустой `[]`) заменяет последний список целиком»; план:1447: `if (!response.IsSuccessStatusCode)`.

4. **[Средняя] Нет теста, падающего, если `PanelSettingsRefresher` продолжит читать `/workers/api_tls/clients/adminpanel`**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:1199–1204, 1237–1238`; `src/tests/DataCluster.AdminPanel.UnitTests/Settings/PanelSettingsRefresherTests.cs:17–33`; `src/tests/DataCluster.AdminPanel.UnitTests/Etcd/SnapshotRefresherTests.cs:187–193`.
   - **Почему дефект:** заявленное поведение этапа — «`PanelSettingsRefresher` больше не читает `/workers/api_tls/clients/adminpanel`» (`plan.md:93–96`, 1137–1140). В тесте задачи 2 ключ удаляется из сида, но `StubEtcdGateway.GetAsync` возвращает `Result<Kv?>.Success(null)` для отсутствующего ключа; если чтение останется, тик всё равно будет успешным (тест зелёный). Grep-гейт `OwnClient` проверяет только имя константы/полей, а не сам запрос ключа. Регрессия «снова читает own key» не будет поймана ни юнитом, ни интеграцией.
   - **Правка:** добавить в `PanelSettingsRefresherTests` негативный факт: stub-gateway падает (возвращает `Result.Failed`) только на ключ `/workers/api_tls/clients/adminpanel`, тик `PanelSettingsRefresher.RefreshOnceAsync` возвращает успех и публикует настройки; либо записывать запрошенные ключи в stub и утверждать отсутствие ключа. Счётчик нужно согласовать (2 → 3, итог 119/120 после пересчёта — либо заменить существующий факт).
   - **Доказательство:** план:1199–1204 «в сиде убрать `/workers/api_tls/clients/adminpanel`; добавить в сид валидные … в первом тесте вместо `OwnClientMaterialValid` проверить `PanelCertPem`/`PanelKeyPem` равны сиду»; `PanelSettingsRefresherTests.cs:17–33` только сидит ключи и проверяет `Network`/`PasswordHashValid`; `SnapshotRefresherTests.cs:187–193`: `GetAsync ... keys.TryGetValue(key, out var value) ? new Kv(key, value, 1) : null` → `Result<Kv?>.Success(...)`.

5. **[Средняя] В тестах `DiscoveryPoller` не покрыты отмена `ct`, таймаут `TaskCanceledException` и сохранение списка при таймауте — строки матрицы §3.2 остаются без тестов**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:542, 544, 1507–1547`.
   - **Почему дефект:** матрица §3.2 отдельно задаёт ветки «таймаут `TaskCanceledException` (`!ct.IsCancellationRequested`)» и «`ct` отменён — исключение до `HttpClient.SendAsync`», а также `DiscoveryPoller` содержит фильтр `catch (TaskCanceledException) when (!ct.IsCancellationRequested)` (`plan.md:1472–1475`) и `ct.ThrowIfCancellationRequested()` (`plan.md:1442`). Среди 12 перечисленных фактов нет ни одного, который бросал бы `TaskCanceledException`/отменял токен; ошибка в фильтре отмены (например, отсутствие `when` или проглатывание `OperationCanceledException`) не будет обнаружена юнитами, а интеграционные тесты проверяют только 503/200.
   - **Правка:** добавить факты `PollOnce_Timeout_TriesNextCandidate` (handler бросает `TaskCanceledException` для первого кандидата при неотменённом `ct`, второй отвечает `200` → success) и `PollOnce_Cancelled_ThrowsAndKeepsStore` (`CancellationTokenSource.Cancel()`, `PollOnceAsync` бросает `OperationCanceledException`/`TaskCanceledException`, `store.Current` прежний, handler не вызывался). Пересчитать счётчики (12 → 14, итог `AdminPanel.UnitTests` 120 — с согласованием таблицы §3.5).
   - **Доказательство:** план:542 «таймаут `TaskCanceledException` (`!ct.IsCancellationRequested`) … → следующий кандидат»; план:544 «`ct` отменён | исключение/отмена до `HttpClient.SendAsync` | операция отменяется, store не меняется»; план:1507–1547 — перечислены 12 фактов, ни один не проверяет `TaskCanceledException` или отменённый `ct`.

6. **[Низкая] Шаги задачи 4 и сниппет теста задачи 2 используют новые типы без перечисленных `using`-директив**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:1658–1666` (сниппет `WorkerApiGatewayTests`), `plan.md:1147–1156` (сниппет `WorkerTlsHandlerTests`), `plan.md:1670–1734` (тесты задачи 4); фактические usings `WorkerApiGatewayTests.cs:1–7`, `WorkerTlsHandlerTests.cs:1–4`.
   - **Почему дефект:** в `WorkerApiGatewayTests.cs` нет `using DataCluster.AdminPanel.Etcd.Discovery;`, а план в шаге 8 предписывает «убрать `using DataCluster.AdminPanel.Etcd;`/`EtcdSnapshot`» и не указывает добавить using `Discovery`; сниппет `WorkerTlsHandlerTests` использует `Options.Create` и `NullLogger<WorkerTlsMaterial>` при отсутствии `using Microsoft.Extensions.Options;` и `using Microsoft.Extensions.Logging.Abstractions;` (`WorkerTlsHandlerTests.cs:1–4`). Аналогично шаги 10–11 задачи 4 вводят `DiscoveryStore` в `SnapshotRefresherTests`, `EtcdSnapshotIntegrationTests`, `CertChecksIntegrationTests`, `WorkerApiIntegrationTests` без `using DataCluster.AdminPanel.Etcd.Discovery;`. Буквально скопированные сниппеты не компилируются (`CS0246`), хотя исполнитель обычно добавит using сам.
   - **Правка:** в перечнях изменений задач 2 и 4 явно указать добавляемые using-директивы для новых типов (`DataCluster.AdminPanel.Etcd`, `DataCluster.AdminPanel.Etcd.Discovery`, `Microsoft.Extensions.Options`, `Microsoft.Extensions.Logging.Abstractions`, `System.Text.Json`, `Microsoft.Extensions.DependencyInjection` — по месту).
   - **Доказательство:** `WorkerApiGatewayTests.cs:1–7` содержит только `System.Net`, `System.Net.Sockets`, `System.Text`, `DataCluster.AdminPanel.Core`, `DataCluster.AdminPanel.Etcd`, `DataCluster.AdminPanel.Etcd.Workers`, `Microsoft.Extensions.Options`; `WorkerTlsHandlerTests.cs:1–4`: `System.Security.Cryptography.X509Certificates`, `DataCluster.AdminPanel.Etcd`, `DataCluster.AdminPanel.Etcd.Settings`, `DataCluster.AdminPanel.Etcd.Workers`; план:1659–1663 использует `new DiscoveryStore()` без using; план:1147–1155 использует `Options.Create`/`NullLogger`.

7. **[Низкая] Задача 0 вставляет в `01-architecture.md` §8 повтор имён env и правила преобразования, которые уже есть в `01-architecture.md` §4 и §8**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:764–773`; фактический канон `arch/adminpanel/01-architecture.md:51–56, 107–109`.
   - **Почему дефект:** план сам требует «не дублировать значения env заново, только секции/связывание» (`plan.md:772–773`), но предлагаемая вставка повторяет `ADMINPANEL_API__ENDPOINTS__0..N` и `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM` (уже в таблице §8, строки 107–109) и правило `AdminPanelEnvironmentSource` (`ADMINPANEL_<NAME__...>` → `AdminPanel:<Name>:...`, уже в §4, строки 51–56). Нарушается правило «информация хранится в одном месте» и возникает риск расхождения копий.
   - **Правка:** вставлять только отсутствующие факты — секции `AdminPanel:Api` (`ApiOptions.Endpoints`) и `AdminPanel:Api:Tls` (`ClientCert`, `ClientKey`, `ClientCaPem`) с атрибутами `[ConfigurationKeyName]`; имена env и правило преобразования заменить ссылкой на существующие строки §4/§8 (или на `AdminPanelEnvironmentSource`).
   - **Доказательство:** план:764–770: «Секции новых параметров панели: `AdminPanel:Api` (`Endpoints` — `ADMINPANEL_API__ENDPOINTS__0..N`) и `AdminPanel:Api:Tls` (`ClientCert`, `ClientKey`, `ClientCaPem` — `ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM`); преобразование env — `AdminPanelEnvironmentSource` (`ADMINPANEL_<NAME__...>` → `AdminPanel:<Name>:...`, регистр не важен, `_` в сегменте сохраняется и связывается с полем через `[ConfigurationKeyName]`)»; `01-architecture.md:107–109` уже перечисляет все три env TLS и `ADMINPANEL_API__ENDPOINTS__0..N`; `01-architecture.md:51–56` уже описывает конвенцию env.

8. **[Низкая] Комментарий `WorkerEndpoint` остаётся описывать удаляемый источник `/etcd/api/<id>`, хотя план запрещает менять этот файл**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:342–344`; фактический код `src/DataCluster.AdminPanel.Core/WorkerEndpoint.cs:3–5`.
   - **Почему дефект:** после этапа 10 единственный источник `WorkerEndpoint` — ответ discovery (`plan.md:112–116`), а `WorkerEndpoint.cs:3–5` по-прежнему утверждает «Живой инстанс API агента EtcdNode: lease-ключ /etcd/api/<id>». План оставляет это как «менять не нужно», но комментарий становится неверным и вводит в заблуждение при чтении модели.
   - **Правка:** добавить `WorkerEndpoint.cs` в список изменяемых файлов задачи 4 и заменить комментарий на «элемент последнего списка discovery (`GET /api/discovery/nodes`, arch/adminpanel/02-etcd-contract.md §4)»; либо явно зафиксировать, что комментарий обновляется в этапе 11, если так решено (но тогда он остаётся неверным после этапа 10).
   - **Доказательство:** `WorkerEndpoint.cs:3–5`: «/// Живой инстанс API агента EtcdNode: lease-ключ /etcd/api/&lt;id&gt;. /// CertThumbprint — sha256 серта на грани инстанса; null — старая версия не пишет.»; план:344 «менять не нужно (источник полей — discovery-ответ, канон 02 §4)».

9. **[Низкая] Красная фаза задачи 1 описана неверно: `Maps_ApiEndpointsArray` не может быть «зелёным» при несобираемом `ApiOptionsTests` в том же тестовом проекте**

   - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:934–940`; фактический тестовый проект `src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj:1–28`.
   - **Почему дефект:** план утверждает: `ApiOptionsTests.ApiAndTls_BindFromAdminPanelEnvironment` не компилируется на базе (`CS0246`), а «`Maps_ApiEndpointsArray` зелёный (маппинг уже работает)». Однако оба теста находятся в одном тестовом проекте; при наличии несобираемого `ApiOptionsTests.cs` `dotnet test ... --filter` сначала собирает проект целиком и падает на компиляции, поэтому `Maps_ApiEndpointsArray` в красной фазе не запускается и зелёным не является. Это неточность TDD-фазы (красная причина названа верно — ошибка сборки).
   - **Правка:** в красной фазе явно указать, что до появления типов/`ApiOptionsTests` красный — это ошибка сборки проекта (включая `Maps_ApiEndpointsArray`), а «зелёный» статус `Maps_ApiEndpointsArray` проверяется только после добавления типов в зелёной фазе; либо временно добавлять `ApiOptionsTests` после `Maps_ApiEndpointsArray`.
   - **Доказательство:** план:935–940: «Красная: `ApiOptionsTests.ApiAndTls_BindFromAdminPanelEnvironment` — не компилируется на базе (`CS0246: Не удалось найти тип...`); запуск ... даёт ошибку сборки. `Maps_ApiEndpointsArray` зелёный (маппинг уже работает)».

10. **[Низкая] Критерий факта `DiscoveryStoreTests.Replace_ReturnsLatestList` сформулирован с открытым вопросом и допускает два разных теста**

    - **Где:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:1294–1298`.
    - **Почему дефект:** в описании теста стоит вопрос «не зависит от мутации переданного списка? Достаточно равенства элементов/ссылки» — исполнитель должен сам выбрать контракт `DiscoveryStore.Replace` (хранить ссылку как есть или копировать список/проверять мутацию). Это нарушает требование к плану «нет TBD/„разобраться по месту“» и может привести к разным реализациям/ассертам.
    - **Правка:** зафиксировать одно поведение: `DiscoveryStore.Replace` хранит переданный список без копирования (как в сниппете `_current = endpoints`, `plan.md:1291`) и тест проверяет только «начально пусто; после `Replace([n1])` затем `Replace([n2])` `Current` содержит n2 и не содержит n1 (по равенству элементов/ссылки на список)»; вопрос о мутации убрать.
    - **Доказательство:** план:1294–1298: «`Replace_ReturnsLatestList` (заменить `[n1]` потом `[n2]` → `Current` равен последнему, не зависит от мутации переданного списка? Достаточно равенства элементов/ссылки; проверить, что `Current` содержит n2 и не содержит n1).»

## Итог

- Всего открытых пунктов: **10** (Критично 0, Высокая 2, Средняя 3, Низкая 5, NIT 0).
- Блокеров нет: архитектурное направление (env-опции с `[ConfigurationKeyName]`, discovery-клиент 5 с и `IDiscoveryStore`, перевод `WorkerTlsMaterial`/`WorkerTlsHandler`/`CertificateCheckService` на env, переключение gateway/health/refresher на discovery) соответствует спеке §4.4/§5.2/§6.2/§7 и канону; счётчики 118/9 сходятся с базой, границы диффа 43 пути не выходят за этап 10.
- Требуют правки до реализации: N1 (сборка `SnapshotRefresher`), N2 (инструкция `WorkerApiIntegrationTests`), N3 (статус `DiscoveryPoller` `200`), N4–N5 (пробелы тестов); остальные — уточнения исполнимости/документации.
- Не проверялось чтением (в силу запрета на запуск): фактическая сборка, результаты тестов и работа с реальным etcd/Kestrel; утверждения о рантайме не проверялись.
