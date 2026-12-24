# Ревью плана этапа 11 — трек B (AdminPanel, «Данные через API»): повторное ревью 3 (после исправления N26–N34)

- **Вид ревью:** план, полное ревью всего плана заново (исправлялся пункт высокой важности N28) + проверка статусов N1–N34.
- **Дата:** 2026-12-24.
- **Что ревьюится:** `docs/superpowers/2026-12-20-etcd-gateway/stage-11/plan.md` (2453 строки) в worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`, HEAD после коммита «Этап 11: план — исправлены N26–N34 повторного ревью» (база плана `5c0f067`).
- **Вердикт:** **принимается** — Критично 0, Высокая 0, Средняя 0, Низкая 0, NIT 0; открытых пунктов 0. N1–N34 закрыты.

## Что сверялось

- Спека `docs/superpowers/2026-12-20-etcd-gateway/spec.md` §4.2–4.5 (`:197–289`), §5 (`:291–334`), §6.2–6.3 (`:354–380`), §7 «Этап 11» (`:430–437`); черновик `draft.md` (`:70–189`).
- План `stage-11/plan.md` целиком (2453 строки): §1–§13, таблица «спека → задача» (`:728–751`), задачи 0–6, гейты §11, риски/откат/телеметрия/непроверенное, таблицы исправлений N1–N13 (`:2406–2422`), N14–N25 (`:2424–2439`), N26–N34 (`:2441–2453`).
- Прежний `stage-11/review.md` (168 строк) — перечень N1–N34 и доказательства сохранены для таблицы проверки.
- Канон `arch/adminpanel/README.md`, `01-architecture.md`, `02-etcd-contract.md`, `03-panels.md`; `arch/etcdnode/07-api.md` §2, `09-api-sections.md` §2/§5/§6; реализация EtcdNode `AdminPanelKeysHandler.cs`, `AdminPanelClusterHandler.cs` (этапы 6/7, не меняется).
- Фактический код на базе `5c0f067`: `Program.cs`, `appsettings.json`, `EtcdOptions.cs`, `SnapshotRefresher.cs`, `SnapshotBuilder.cs`, `PanelSettingsRefresher.cs`, `PanelSettingsParser.cs`, `PanelSettingsSnapshot.cs`, `PanelSettingsStore.cs`, `AdminAuthenticator.cs`, `AuthOptions.cs`, `PanelTlsLoader.cs`, `PanelTlsStore.cs`, `AdminPanelEnvironmentSource.cs`, `ApiOptions.cs`, `ApiTlsOptions.cs`, `WorkerApiOptions.cs`, `WorkerTlsMaterial.cs`, `WorkerTlsHandler.cs`, `WorkerApiGateway.cs`, `IWorkerApiGateway.cs`, `EtcdConfigCommands.cs`, `WorkerCommands.cs`, `OperationsModule.cs`, `EtcdStatus.cs`, `EtcdSnapshot.cs`, `EtcdAlarmRule.cs`, `EtcdEndpointDownRule.cs`, `WorkerApiUnreachableRule.cs`, `EtcdUnreachableRule.cs`, `EtcdNoQuorumRule.cs`, `PasswordHasher.cs`, парсеры `Parsing/*.cs`, `EtcdQuery.cs`, `OverviewQuery.cs`, `WorkersQuery.cs`, `CertificateCheckService.cs`; csproj-файлы Core/Etcd/Api/UnitTests/IntegrationTests; `Directory.Build.props`; `Shared.Etcd/Client/EtcdModels.cs`, `Kv.cs`, `EtcdGateway.cs`.
- Тесты и инфраструктура: `DataCluster.AdminPanel.UnitTests` (все затронутые файлы, включая `SnapshotRefresherTests`, `PanelSettingsRefresherTests`, `PanelSettingsParserTests`, `PanelSettingsStoreTests`, `AdminAuthenticatorTests`, `AdminLoginServiceTests`, `PanelTlsLoaderTests`, `AdminPanelEnvironmentSourceTests`, `ApiOptionsTests`, `EtcdConfigCommandsTests`, `WorkerCommandsTests`, `WorkerApiGatewayTests`, `CoreSnapshotTests`, `CertificateCheckServiceTests`, `EtcdAlarmRuleTests`, `EtcdMapperTests`, `Parsing/*Tests`), `DataCluster.AdminPanel.IntegrationTests` (`EtcdContainerFixture.cs`, `FakeEtcdNodeAgent.cs`, `AuthIntegrationTests.cs`, `ApiGuardIntegrationTests.cs`, `HealthzIntegrationTests.cs`, `CertChecksIntegrationTests.cs`, `EtcdSnapshotIntegrationTests.cs`, `WorkerApiIntegrationTests.cs`, `DiscoveryIntegrationTests.cs`, `HttpsIntegrationTests.cs`); frontend `queries.ts`, `WorkersPage.tsx`.
- Принятый этап 10: `stage-10/review.md`, `stage-10/task-6-report.md` (базовые счётчики 122/9/126/511/70/82/28/111/93, формат логов `dotnet test` и `E2ePrepare`).
- Вне объёма: реализация этапа 11 (кода ещё нет), чужие этапы и трек A; `stage-10/post-merge-report.md` повторно не проверялся.

## Метод

Ревью выполнено только чтением: `read`/`grep`/`glob`, сверялись номера строк, типы, сигнатуры, `using` и тексты шагов. Сборка, тесты, `dotnet`, `npm`, docker и любые команды, включая `git`, не запускались. Все утверждения о компиляции/рантайме — статический разбор по коду базы и тексту плана; они помечены как непроверенные запуском. Единственный изменённый файл — этот `review.md`. План проверялся последовательно: задача 0 → 1 → 2 → 3 → 4 → 5 → 6 с учётом изменений предыдущих задач и гейтов §11. Коммит/HEAD/база `5c0f067` приняты из задания и не проверялись git-командами.

## Чек-лист проверок

### A. Нормативная база

- [x] A1. Прочитаны `AGENTS.base.md`, `REVIEW.md` (§1–4, §6–8), `TASKS.md` (§6–7), `AGENTS.md` worktree; требования повторного ревью (полное ревью плана заново + таблица статусов) применены. Доказательство: `REVIEW.md:164–179,273–320`; `TASKS.md:177–208`.
- [x] A2. Прочитаны прежний `review.md`, спека, `draft.md`, канон, код базы и принятый этап 10; перечень N1–N34 сохранён. Доказательство: прежний `review.md:59–153`; `spec.md:197–437`; `draft.md:70–189`.

### B. Проверка статусов прошлых пунктов N1–N34

- [x] N1. Исправлено и не откатилось: `SnapshotBuilder.cs` в задаче 3 (файлы и шаг 12), §11.1; счётчики 35 production / 76 путей. Доказательство: `plan.md:1418–1420,1595–1597,2110,2091–2093,158–160`; `SnapshotBuilder.cs:1–2,12–34`.
- [x] N2. Исправлено: `appsettings.json:3–6` (17 строк), удаление свойства и запятой, валидный JSON в §11.1.3. Доказательство: `plan.md:330–332,1554–1563,2199–2202`; `appsettings.json:3–6`.
- [x] N3. Исправлено: `01-architecture.md` §4 переводит хэш на env; grep-гейт задачи 0 проверяет отсутствие старой формулировки. Доказательство: `plan.md:786–800,866–878`; `01-architecture.md:48–50`.
- [x] N4. Исправлено: `AdminPanelEnvironmentSource.cs` исключён из diff-гейта «пусто», добавлена проверка только комментария. Доказательство: `plan.md:2294–2299`; `AdminPanelEnvironmentSource.cs:6–11`.
- [x] N5. Исправлено: запретный grep заменён проверкой аргументов логирования/исключений и отдельной проверкой `parse(response.Body)` — 1. Доказательство: `plan.md:2310–2318`; контракт шлюза `plan.md:488–496`; `IWorkerApiGateway.cs:3–4`.
- [x] N6. Исправлено: §3 `02-etcd-contract.md` заменяет «признак лидера» на `is_learner` и выводит лидера из maintenance. Доказательство: `plan.md:822–837`; `02-etcd-contract.md:50–52`; `AdminPanelClusterHandler.cs:54–62`.
- [x] N7. Исправлено: `03-panels.md` §4 строка 71 переводит `etcd-endpoint-down` на `cluster/maintenance`. Доказательство: `plan.md:858–861`; `03-panels.md:71`.
- [x] N8. Исправлено: ссылки на csproj приведены к факту (`Core.csproj:8` — 20 строк, `Etcd.csproj:8` — 25 строк, `IntegrationTests.csproj:1–36`, `Using` строка 7). Доказательство: `plan.md:326–329,377–379`; фактические файлы `Core.csproj:8`, `Etcd.csproj:8`, `IntegrationTests.csproj:1–36`.
- [x] N9. Исправлено для четырёх парсеров: удалить `Shared.Etcd.Client`, существующий `Core` оставить, второй не добавлять. Доказательство: `plan.md:1082–1086`; `EtcdDomainParser.cs:1–2`, `EtcdSnapshotsParser.cs:1–2`, `ServicesParser.cs:1–2`, `WorkerCertParser.cs:4–5`.
- [x] N10. Исправлено: ожидается CS1729 о конструкторе с 3 аргументами. Доказательство: `plan.md:1689–1690`; `AdminAuthenticator.cs:17–19`.
- [x] N11. Исправлено: точный вывод красной grep-фазы задачи 5. Доказательство: `plan.md:1924–1929`; `queries.ts:58–59`; `WorkersPage.tsx:3,26,111`.
- [x] N12. Исправлено: обновляются комментарии `Program.cs:20–21,92–93`, `AdminAuthenticator.cs:7`, `PanelTlsLoader.cs:10–13`. Доказательство: `plan.md:1475–1478,1489–1493,1574–1581`; фактические строки комментариев.
- [x] N13. Исправлено: выбран вариант (а), `{Reason}`=`e.Message` сохраняется; формулировки §4.5/§10/§8 риска 12 согласованы. Доказательство: `plan.md:616–620,1486–1488,2006,2056–2058`; `PanelTlsLoader.cs:55–58`.
- [x] N14. Исправлено: `EtcdEndpointDownRule.cs` включён в задачу 2 (файлы, шаг 7), XML-комментарий/message/hint/remedy переведены на `cluster/maintenance`/членов кластера, `ADMINPANEL_ETCD__ENDPOINTS` удаляется, grep-гейт достижим, счётчики 35/76 обновлены. Доказательство: `plan.md:1032–1033,1357–1365,2110,2177–2183,2091–2093`; `EtcdEndpointDownRule.cs:3,18,21,23`; `03-panels.md:71`.
- [x] N15. Исправлено: `WorkerApiUnreachableRule.cs` включён в задачу 2, message заменён на недоступность чтения/проксирования и сохранение прежнего снапшота; файл в §11.1; grep-гейт проверяет отсутствие старого и наличие нового текста. Доказательство: `plan.md:1034–1036,1366–1369,2102,2177–2178`; `WorkerApiUnreachableRule.cs:20`.
- [x] N16. Исправлено: в `AdminPanelApiIntegrationTests` добавлены `var ct = TestContext.Current.CancellationToken;` и `HttpStatusCode.NoContent`. Доказательство: `plan.md:1820,1825–1826`.
- [x] N17. Исправлено в перечисленных местах: `System.Text.Json` в `AdminPanelDataGatewayTests`; полный набор using `PanelApiTestKit`; `Etcd.Api` в `SnapshotRefresherTests`, `PanelSettingsRefresherTests`, `EtcdSnapshotIntegrationTests`, `CertChecksIntegrationTests`, `WorkerApiIntegrationTests`; `Shared.Core` в `PanelSettingsRefresherTests`; `Microsoft.Extensions.Options` в `AdminAuthenticatorTests`/`AdminLoginServiceTests`; using новых production-файлов; `System.Text`/`System.Text.Json` в `FakeEtcdNodeAgent`. Доказательство: `plan.md:926,939,971,1158–1163,1280–1286,1317–1323,1338–1341,1602–1603,1632,1636–1637,1262–1264`.
- [x] N18. Исправлено: диапазон `01-architecture.md` §4 — строки 48–50, строка 47 «Форма входа — только пароль…» сохраняется; исправлено в файлах задачи 0 и шаге 2. Доказательство: `plan.md:768–769,786–800`; `01-architecture.md:47–50`.
- [x] N19. Исправлено: в `SnapshotRefresherTests.Reads_SeededDomain_And_BuildsSnapshot` добавлена литеральная проверка 7 префиксов канона; задача 1 шаг 5 и риск №2 обновлены; счётчики не изменились (142/10). Доказательство: `plan.md:995–999,1166–1168,1996`; `07-api.md:104–105`.
- [x] N20. Исправлено по существу: удаление состояния и свойств — по именам; `Discovery*` явно не трогать. Доказательство: `plan.md:1761–1770`; `FakeEtcdNodeAgent.cs:24–33,53–79`.
- [x] N21. Исправлено: для `CertificateCheckServiceTests` однозначно — удалить `using DataCluster.Shared.Etcd.Client;` (строка 7), существующий `using DataCluster.AdminPanel.Core;` (строка 3) оставить, второй не добавлять. Доказательство: `plan.md:1135–1138`; `CertificateCheckServiceTests.cs:3,7,30`.
- [x] N22. Исправлено: для `CertChecksIntegrationTests` явно создать/заполнить `discovery` с `new WorkerEndpoint("etcd-node-1", agent.Url, 1759330000)` до `PanelApiTestKit.Gateway` (заменить пустой `new DiscoveryStore()`); для `WorkerApiIntegrationTests` использовать уже заполненный `discovery` (строки 24–25); в задаче 3 подтверждено сохранение `discovery` с `agent.Url`. Доказательство: `plan.md:1325–1336,1337–1343,1675–1682`; `CertChecksIntegrationTests.cs:28–31`; `WorkerApiIntegrationTests.cs:24–25`.
- [x] N23. Исправлено: задача 3 обновляет XML-комментарий `PanelSettingsRefresher.cs:11–15`, комментарий `DataCluster.AdminPanel.Etcd.csproj:3–4`, явно удаляет старый XML-комментарий `PanelSettingsParser.cs:6–10` и `using Shared.Etcd.Client` при замене файла. Доказательство: `plan.md:1520–1523,1535–1539,1590–1592`; `PanelSettingsRefresher.cs:11–15`; `Etcd.csproj:3–4`; `PanelSettingsParser.cs:6–10`.
- [x] N24. Исправлено: заглушка заменена конкретной командой `git diff --name-only 5c0f067 -- src/tests/DataCluster.AdminPanel.UnitTests src/tests/DataCluster.AdminPanel.IntegrationTests | xargs grep -nE 'Skip[[:space:]]*=|\[(Fact|Theory)\(Skip'` — пустой вывод. Доказательство: `plan.md:2304–2308`.
- [x] N25. Исправлено: §3.1 добавляет `Inspection/OverviewQuery.cs:74–85` (только `RefreshIntervalSeconds`) в перечень потребителей `EtcdOptions`; §2 указывает, что `OverviewQuery.cs` не меняется. Доказательство: `plan.md:179–181,333–339`; `OverviewQuery.cs:74–85`.
- [x] N26. Исправлено: в `AdminPanelDataGatewayTests` факт 1 объявляет `var ct = TestContext.Current.CancellationToken;` перед `ReadKeysAsync(["/a","/b"], ct)`; в негативном mTLS-сценарии `WorkerApiIntegrationTests` `ct` заменён на `TestContext.Current.CancellationToken`. Доказательство: `plan.md:972–978,1801–1803`; фактический `WorkerApiIntegrationTests.cs:18–102` объявления `ct` не имел; глобальный `Using Include="Xunit"` — `UnitTests.csproj:4`.
- [x] N27. Исправлено: в список using `EtcdContainerFixture` добавлен `Microsoft.Extensions.Hosting` рядом с `Microsoft.Extensions.DependencyInjection.Extensions`. Доказательство: `plan.md:1277–1281`; `EtcdContainerFixture.cs:1–10` (без Hosting), `:302` (ранее полное имя).
- [x] N28. Исправлено: §4.4 и задача 2 (шаг 3) задают `var error = Result.Failed(new InvalidOperationException(reason));` вместо `EtcdUnreachableException`; тип из `SnapshotRefresher` удаляется; критерий задачи 2 и grep-гейт задачи 3 проверяют отсутствие. Доказательство: `plan.md:578–581,1116–1118,1394–1396,2158`; `SnapshotRefresher.cs:252`; `EtcdGateway.cs:62`; `Etcd.csproj:8`.
- [x] N29. Исправлено: задача 2, шаг 3 `SnapshotRefresher.cs` явно добавляет `using DataCluster.AdminPanel.Etcd.Api;` и удаляет `using DataCluster.Shared.Etcd.Client;`; остальные using перечислены. Доказательство: `plan.md:1087–1093`; `SnapshotRefresher.cs:1–12`; `plan.md:474–485` (типы в `Etcd.Api`).
- [x] N30. Исправлено: задача 4, шаг 6 удаляет маршруты/состояние/свойства `FakeEtcdNodeAgent.cs` по именам после задачи 2, без номеров строк базового файла; `Discovery*` не трогать. Доказательство: `plan.md:1761–1770`; `FakeEtcdNodeAgent.cs:24–33,53–79,103–118`; задача 2 меняет файл (`plan.md:1252–1264`).
- [x] N31. Исправлено: hint `EtcdEndpointDownRule.cs:21` заменён на `"etcd member not responding: the panel reads via EtcdNode API, but quorum and performance depend on all members"`; grep-гейт проверяет отсутствие `failover over live endpoints` и наличие нового текста. Доказательство: `plan.md:1360–1361,2181–2183`; `EtcdEndpointDownRule.cs:21`.
- [x] N32. Исправлено: в XML-комментарии `AdminPanelEnvironmentSource` угловые скобки экранированы как `&lt;NAME__...&gt;` / `&lt;Name&gt;`. Доказательство: `plan.md:1582–1586`; `AdminPanelEnvironmentSource.cs:7–10`; `Directory.Build.props:7`.
- [x] N33. Исправлено: обновлены `WorkerCommands.cs:40` (`GET /api/admin-panel/config`), `IWorkerApiGateway.cs:7–8` (убрано «конкретного instance»), `FakeEtcdNodeAgent.cs:17–20` (summary про `/healthz`, `/api/discovery/nodes`, `/api/admin-panel/*`), `EtcdAlarmRule.cs:5` (`/api/admin-panel/cluster/alarms`). Доказательство: `plan.md:1075,1743,1754–1756,1771–1774`; фактические строки файлов.
- [x] N34. Исправлено: в стаб `StubAdminPanelDataGateway` добавлено `public List<KeyParseError> KeyErrors { get; } = [];`, возвращается в `KeysReadResult.Errors` (`new KeysReadResult(items, [.. KeyErrors])`); факт 13 использует `data.KeyErrors`. Доказательство: `plan.md:1150–1152,1216–1221`.

### C. Полное ревью плана заново

- [x] C1. Таблица «спека → задача» (`plan.md:728–751`) покрывает §4.3–4.5, §5.1–5.3, §6.2–6.3, §7 «Этап 11»; самовольного расширения скоупа нет (удаление рестарта и SPA-кнопки обосновано `spec.md:212–213,304–314`, каноном 02 §6/03 §1,§3). Изменения правил алертов (N14/N15/N31) включены в задачу 2 и §11.1. Замечаний к покрытию нет.
- [x] C2. Основные пути, типы, сигнатуры, сниппеты и якоря на `5c0f067` подтверждены чтением, с учётом предыдущих задач; правки N26–N34 внесены корректно и не откатили N1–N25. Проверены: `PanelKey`/`ClusterModels`/`PanelKeyPrefixes`/`AdminPanelApiModels`/`IAdminPanelDataGateway`/`AdminPanelDataGateway` (`plan.md:432–501`), парсер (`:503–519`), `SnapshotRefresher` (`:521–599`, `:1087–1120`), настройки/auth/TLS (`:601–654`), мутации/рестарт (`:656–706`), тесты и fake-инфраструктура (`:940–1369`), фронтенд (`:1880–1942`), гейты (`:2072–2322`). Новых дефектов буквальной сборки не найдено.
- [x] C3. Порядок задач 0→1→2→3→4→(5)→6 сохраняет собираемость production-кода и тестов: задача 1 добавляет только типы/тесты; задача 2 переводит Core/Etcd/Program/тесты и добавляет API-клиент; задача 3 удаляет etcd-клиент после снятия всех потребителей; задача 4 удаляет restart/`SendToAsync` вместе с тестами и fake-маршрутами; задача 5 — только frontend; задача 6 — гейты/отчёт. Доказательство: `plan.md:755–759,1968–1989,2383–2388`; фактические потребители `Shared.Etcd`/`IEtcdGateway` в AdminPanel перечислены в §3.1 (`:333–339`) и покрыты задачами 2/3.
- [x] C4. TDD-фазы названы для задач 1–4; красные причины/сообщения соответствуют фактическим типам (CS0246/CS1503/CS0029/CS1061/CS1729, утверждения `Expected ...`); зелёные фазы минимальны; задачи 0/5 имеют grep-фазы; задача 6 — проверочная. Покрытие негативных/граничных сценариев: парсер (9 фактов, включая `error`-элементы и невалидные формы), gateway (7 фактов, включая non-2xx/malformed/unavailable), `SnapshotRefresher` (14 фактов, включая сбои keys/members/alarms/maintenance, redaction и текущий discovery в `FailTick`), настройки/auth/TLS (env, fail-closed, смена материала), интеграция (живой HTTPS/mTLS, 404 рестарта). Доказательство: `plan.md:942–999,1001–1009,1164–1227,1371–1387,1606–1664,1684–1695,1845–1867,1923–1937`.
- [x] C5. Арифметика счётчиков сходится: 122 → 138 (+16 Task1) → 146 (+8 Task2) → 147 (+1 Task3) → 142 (−5 Task4); интеграционные 9 → 10. Пофайловая сумма 142 проверена по фактическим `[Fact]/[Theory]` (`UnitTests`: 119 атрибутов + `PasswordHashTests` `[Theory]` с 4 случаями = 122 базы; план добавляет 9+7+8=24 факта и меняет +1/−1/+1/−2/−3 = 142) и совпадает с §11.3 (`plan.md:2238–2249`): Alerting 13, Auth 12, Certs 6, CoreSnapshotTests 2, Discovery 22, Etcd 17 (`SnapshotRefresherTests` 14), Https 5, Inspection 7, Operations 5, Parsing 12, Program 5, Settings 8, Workers 12, новые Api 16.
- [x] C6. Release 0/0, 7 юнит-серий, `DataCluster.E2ePrepare` (три образа, `[PHASE]`, `EXIT=0`) и интеграционные серии 10/93 описаны измеримо (`plan.md:2171–2290`); формат `dotnet test` соответствует логам stage-10; grep-гейты достижимы (в т.ч. после включения `EtcdEndpointDownRule.cs` и замены `FailTick` на `InvalidOperationException`); число путей 76 и состав (4 arch + 35 production + 2 frontend + 23 unit + 12 integration) пересчитаны и сходятся с §11.1.1 (`plan.md:2088–2144`). Трек A явно исключён из ожидаемых путей и перечислен в «не менять» (`plan.md:164–176,2145–2156`); заглушек/недостижимых ожиданий нет.
- [x] C7. Риски (`plan.md:1991–2007`), откат (`:2009–2027`), телеметрия (`:2029–2070`) и «непроверенное» (`:2324–2355`) заполнены; откат через revert без миграций описан; TBD/«при необходимости»/«разобраться по месту» в тексте плана нет (только упоминания в grep-гейтах `TODO/FIXME`, `plan.md:2309`). Митигация риска №2 — литеральная проверка префиксов (N19); риск №12 согласован с N13.
- [x] C8. Формат плана и отчёта соответствует §4.6/§7; пункты оформлены по §6; новых открытых пунктов нет, все N1–N34 закрыты с доказательствами ниже.

## Проверка пунктов предыдущего ревью

| Пункт | Статус | Доказательство |
|---|---|---|
| N1 | исправлено | `plan.md:1418–1420,1595–1597,2110,2091–2093`; `SnapshotBuilder.cs:1–2,12–34` |
| N2 | исправлено | `plan.md:330–332,1554–1563,2199–2202`; `appsettings.json:3–6` |
| N3 | исправлено | `plan.md:786–800,866–878`; `01-architecture.md:48–50` |
| N4 | исправлено | `plan.md:2294–2299`; `AdminPanelEnvironmentSource.cs:6–11` |
| N5 | исправлено | `plan.md:2310–2318`; `IWorkerApiGateway.cs:3–4` |
| N6 | исправлено | `plan.md:822–837`; `02-etcd-contract.md:50–52`; `AdminPanelClusterHandler.cs:54–62` |
| N7 | исправлено | `plan.md:858–861`; `03-panels.md:71` |
| N8 | исправлено | `plan.md:326–329,377–379`; `Core.csproj:8`, `Etcd.csproj:8`, `IntegrationTests.csproj:1–36` |
| N9 | исправлено | `plan.md:1082–1086`; `EtcdDomainParser.cs:1–2`, `EtcdSnapshotsParser.cs:1–2`, `ServicesParser.cs:1–2`, `WorkerCertParser.cs:4–5` |
| N10 | исправлено | `plan.md:1689–1690`; `AdminAuthenticator.cs:17–19` |
| N11 | исправлено | `plan.md:1924–1929`; `queries.ts:58–59`; `WorkersPage.tsx:3,26,111` |
| N12 | исправлено | `plan.md:1475–1478,1489–1493,1574–1581` |
| N13 | исправлено | `plan.md:616–620,1486–1488,2006,2056–2058`; `PanelTlsLoader.cs:55–58` |
| N14 | исправлено | `plan.md:1032–1033,1357–1365,2110,2177–2183`; `EtcdEndpointDownRule.cs:3,18,21,23`; `03-panels.md:71` |
| N15 | исправлено | `plan.md:1034–1036,1366–1369,2102,2177–2178`; `WorkerApiUnreachableRule.cs:20` |
| N16 | исправлено | `plan.md:1820,1825–1826` |
| N17 | исправлено | `plan.md:926,939,971,1158–1163,1280–1286,1317–1323,1338–1341,1602–1603,1632,1636–1637,1262–1264` |
| N18 | исправлено | `plan.md:768–769,786–800`; `01-architecture.md:47–50` |
| N19 | исправлено | `plan.md:995–999,1166–1168,1996`; `07-api.md:104–105` |
| N20 | исправлено | `plan.md:1761–1770`; `FakeEtcdNodeAgent.cs:24–33,53–79` |
| N21 | исправлено | `plan.md:1135–1138`; `CertificateCheckServiceTests.cs:3,7,30` |
| N22 | исправлено | `plan.md:1325–1336,1337–1343,1675–1682`; `CertChecksIntegrationTests.cs:28–31`; `WorkerApiIntegrationTests.cs:24–25` |
| N23 | исправлено | `plan.md:1520–1523,1535–1539,1590–1592`; `PanelSettingsRefresher.cs:11–15`; `Etcd.csproj:3–4`; `PanelSettingsParser.cs:6–10` |
| N24 | исправлено | `plan.md:2304–2308` |
| N25 | исправлено | `plan.md:179–181,333–339`; `OverviewQuery.cs:74–85` |
| N26 | исправлено | `plan.md:972–978,1801–1803`; `UnitTests.csproj:4`; `WorkerApiIntegrationTests.cs:18–102` |
| N27 | исправлено | `plan.md:1277–1281`; `EtcdContainerFixture.cs:1–10,302` |
| N28 | исправлено | `plan.md:578–581,1116–1118,1394–1396,2158`; `SnapshotRefresher.cs:252`; `EtcdGateway.cs:62` |
| N29 | исправлено | `plan.md:1087–1093,474–485`; `SnapshotRefresher.cs:1–12` |
| N30 | исправлено | `plan.md:1761–1770,1252–1264`; `FakeEtcdNodeAgent.cs:24–33,53–79,103–118` |
| N31 | исправлено | `plan.md:1360–1361,2181–2183`; `EtcdEndpointDownRule.cs:21` |
| N32 | исправлено | `plan.md:1582–1586`; `AdminPanelEnvironmentSource.cs:7–10`; `Directory.Build.props:7` |
| N33 | исправлено | `plan.md:1075,1743,1754–1756,1771–1774`; `WorkerCommands.cs:40`; `IWorkerApiGateway.cs:7–8`; `FakeEtcdNodeAgent.cs:17–20`; `EtcdAlarmRule.cs:5` |
| N34 | исправлено | `plan.md:1150–1152,1216–1221` |

## Пункты ревью

Открытых пунктов нет. Новых замечаний (N35 и далее) не выявлено: правки N26–N34 внесены корректно, противоречий с N1–N25, спекой и каноном не создали.

## Непроверенное

- Сборка `src/DataCluster.slnx` в Release, юнит-серии, `DataCluster.E2ePrepare`, интеграционные серии AdminPanel/EtcdNode и `npm run build` не запускались; утверждения о CS-ошибках, прохождении тестов и гейтов сделаны чтением кода и текста плана, не фактическим запуском.
- Фактические baseline-счётчики 122/9, 126/511/70/82/28/111, 93/0/0 и Release 0/0 взяты из принятого `stage-10/review.md`/`stage-10/task-6-report.md`; на текущем HEAD не перепроверялись. Пофайловая сумма 142 проверена подсчётом атрибутов `[Fact]/[Theory]` в UnitTests и сверена с §11.3; `[Theory]` с несколькими `InlineData` (`PasswordHashTests` — 4 случая) учтены.
- Коммит/HEAD/база `5c0f067` не проверялись git-командами (запрещены правилами ревью); приняты из задания.
- `stage-10/post-merge-report.md` в этом worktree повторно не проверялся; его содержание не сверялось.
- Параллельный трек A (этап 9) и его worktree не читались как объект ревью; проверка ограничена перечнем путей «не менять» и текстом плана. В базе `5c0f067` вне области этапа 11 остаётся `src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs:19` со старым env `ADMINPANEL_ETCD__ENDPOINTS__*` — это файл трека A, план его не меняет согласно §2; его совместимость с этапом 11/13 не проверялась.
- Реальный контур EtcdNode + панель в docker, реальный redaction ответа, живой e-services env, приёмочный прогон панели старта — этап 13/вне стадии планирования; не проверялись.
- Реализация `AdminPanelDataGateway`/`AdminPanelApiParser`/новых маршрутов `FakeEtcdNodeAgent`/`FakeAdminPanelBackend`/`PanelApiTestKit` ещё не существует; их компиляция и поведение проверены только по описанию плана и типам базы. Для fake-маршрута `GET /api/admin-panel/config` план требует тело `EffectiveConfigJson` (сырой JSON); выбор `Results.Text`/`Results.Content` вместо `Results.Ok(string)` остаётся на исполнителя и запуском не проверен (при `Results.Ok(string)` тело было бы JSON-строкой и проверка `"source":"etcd"` не прошла бы).
- Влияние XML-экранирования `&lt;...&gt;` в комментарии `AdminPanelEnvironmentSource` на генерацию документации не проверялось запуском; `Directory.Build.props:7` содержит только `TreatWarningsAsErrors=true`.

## Итог

**Принимается:** Критично 0, Высокая 0, Средняя 0, Низкая 0, NIT 0; открытых пунктов 0. Все N1–N34 закрыты: N26–N34 внесены корректно (необъявленная `ct` устранена, using `Microsoft.Extensions.Hosting` добавлен, `FailTick` переведён на `InvalidOperationException`, using `Etcd.Api` добавлен, номера строк `FakeEtcdNodeAgent` убраны, hint/XML-экранирование/комментарии/`KeyErrors` исправлены), N1–N25 не откатились. Счётчики тестов 142/10, 35 production / 76 путей, покрытие спеки и гейты сходятся; план выполним буквально при условии сохранения указанных типов/using и сырого JSON в fake-маршруте `GET /api/admin-panel/config`.
