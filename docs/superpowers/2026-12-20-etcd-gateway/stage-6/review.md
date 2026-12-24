# Ревью плана этапа 6 — `feat-etcd-gateway`

- Вид ревью: план, повторное (полное ревью заново по REVIEW.md §4.7 — исправлялись пункты высокой важности N1, N2; текущий проход — проверка точечных правок N8, N9).
- Дата: 2026-12-24.
- Что ревьюится: `docs/superpowers/2026-12-20-etcd-gateway/stage-6/plan.md` после точечных правок по N8 и N9, на базовом коммите `b81e26c`.
- Вердикт: **принимается** (Критично: 0, Высокая: 0, Средняя: 0, Низкая: 0, NIT: 0; открытых пунктов: 0).
- Запуск сборки, тестов и команд запрещён; всё проверено чтением, рантайм не проверялся.

## Что сверялось

- Спека: `docs/superpowers/2026-12-20-etcd-gateway/spec.md` (§1.3, §2, §3.2, §4.1–§4.5, §5.2, §6.1–§6.3, §7 — этап 6).
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-6/plan.md` (полностью, строки 1–2427).
- Канон: `arch/etcdnode/00-etcd-contract.md`, `07-api.md`, `08-operability.md`, `09-api-sections.md`, `10-etcd-auth.md`; `arch/adminpanel/02-etcd-contract.md`.
- Код и тесты на `b81e26c`: `src/DataCluster.EtcdNode.App/Program.cs`, `Api/ApiModule.cs`, `Api/EtcdApiMetrics.cs`, `Api/EtcdNodeApiAuthMiddleware.cs`, `Api/Operations/*.cs`, `EtcdNodeOptionsProvider.cs`, `Options.cs`; `src/DataCluster.EtcdNode.Core/Etcd/{EtcdDomainKeys.cs,EtcdLeaderEndpoint.cs}`, `Membership/EtcdContourMembers.cs`; `src/DataCluster.Shared.Etcd/Client/{Kv.cs,EtcdGateway.cs,EtcdModels.cs,IEtcdGateway.cs}`; `src/DataCluster.Shared.Core/Result.cs`; `src/tests/DataCluster.Shared.Etcd.UnitTests/EtcdGatewayTests.cs`; `src/tests/DataCluster.EtcdNode.UnitTests/**`; `src/tests/DataCluster.EtcdNode.IntegrationTests/**`; `src/tests/DataCluster.E2ePrepare/Program.cs`; csproj/slnx.
- Вне объёма: код этапа 6 (на базе его нет), рантайм-проверки; неизменённые документы канона сверялись только на совместимость.

## Метод

Только чтение файлов; сборка, тесты, git/grep/shell-команды не запускались. Проверены текущие правки N8 и N9 в плане и их согласованность с фактическим кодом; ранее закрытые N1–N7 сверены повторно по текущим строкам плана. Каждый путь, диапазон строк, сниппет, счётчик и гейт сверены с фактическим содержимым файлов; компиляционные выводы сделаны по чтению кода и подключённых using-директив.

## Чек-лист проверок

- [x] 1. Закрытие N1: в зелёной фазе задачи 4 перед живым `ApiSectionsTests` добавлена пересборка образа через `DataCluster.E2ePrepare` (`plan.md:2007–2016`, `2046–2048`; команда §6 п.5 — `plan.md:2219–2225`). Фактическое основание сохранено: живой тест использует образ (`EtcdNodeEnvironment.cs:104`), проверка образа без пересборки (`EtcdNodeEnvironment.cs:488–499`), `E2ePrepare` публикует и собирает образ (`DataCluster.E2ePrepare/Program.cs:75–92`). Исправлено.
- [x] 2. Закрытие N2: `using DataCluster.EtcdNode.Core.Etcd;` добавлен в оба перечня using (`plan.md:1184–1188` — `AdminPanelKeysHandlerTests`, `plan.md:1492–1495` — `AdminPanelClusterHandlerTests`); namespace и константа подтверждены (`EtcdDomainKeys.cs:1,19`). Исправлено.
- [x] 3. Закрытие N3: задача 0 обновляет строку 111 `arch/adminpanel/02-etcd-contract.md` §7 (`plan.md:817–831`), перечень файлов/границы обновлены на 4 файла `arch/` (`plan.md:105–108`, `124–126`, `350`, `426–436`, `2117–2121`). Исправлено.
- [x] 4. Закрытие N4: юнит-факт 4 дополнен ключом `clients/adminpanel-extra` с проверкой отсутствия `key_pem` (`plan.md:1222–1236`, `1278–1279`), тот же ключ добавлен в WAF-факт 2 (`plan.md:1890–1901`) и в риск 5 (`plan.md:2308–2316`). Исправлено.
- [x] 5. Закрытие N5: красные фазы задач 1–4 используют отдельную `dotnet build`-команду и не запускают `dotnet test` без `--no-build` (`plan.md:932–939`, `1262–1269`, `1543–1550`, `1976–1996`, `2018–2020`). Исправлено.
- [x] 6. Закрытие N6: добавлен WAF-факт 5 `GetConfig_EtcdDown_Still200_WithSource` (`plan.md:1861–1866`), счётчики обновлены до 5 config-фактов и 92 интеграционных тестов (`plan.md:168–170`, `366`, `609`, `625`, `2024–2026`). Исправлено.
- [x] 7. Закрытие N7: в описании юнит-факта 5 используются `Result<EtcdStatusPayload>.Success(...)` и `Result<EtcdStatusPayload>.Failed(...)` (`plan.md:1520–1522`). Исправлено.
- [x] 8. Соответствие спеке и канону: карта «спека → задачи» есть (`plan.md:633–655`), покрывает §4.1–§4.5, §5.2, §6.2–§6.3, §7; задачи 0–4 добавляют только 6 операций панели, `Kv.Version` и их тесты; самовольного расширения скоупа не выявлено; задача 0 обновляет ровно 4 документа канона (`plan.md:694–698`), остальные `arch/**` не меняются (`plan.md:2117–2150`).
- [x] 9. Буквальная исполнимость: пути файлов существуют (проверены по дереву worktree); сниппеты задач 1–4 по чтению компилируемы, using-директивы новых тестов достаточны (`plan.md:1184–1188`, `1492–1495`, `1837–1839`, `1869–1870`, `1924–1925`); порядок задач 0 → 1 → 2 → 3 → 4 → 5 последовательный (`plan.md:659–678`); исправленные N8/N9 согласованы с кодом и сниппетами (`plan.md:500–508`, `954–957`, `1024–1025`, `1192–1197`, `2177–2181`).
- [x] 10. TDD-фазы и достаточность тестов: красные фазы задач 1–3 — компиляционные ошибки с отдельной сборкой, задача 4 — 404 при отдельной сборке и `--no-build`; зелёные фазы минимальны и покрывают 9+6+7 юнит-фактов и 5+6+4 WAF-фактов (`plan.md:1189–1260`, `1496–1541`, `1835–1945`, `1976–2020`); счётчики 126/491/70/82/28/96/110 и 92 арифметически сходятся (`plan.md:616–631`, `2207–2218`).
- [x] 11. Гейты, объём, коммиты, риски: границы §6 п.1 — 23 пути (4 `arch/` + 8 `src/` + 11 тестовых) плюс план и отчёт (`plan.md:2116–2150`); риски перечислены с последствием/обнаружением/митигацией (`plan.md:2273–2369`); откат описан (`plan.md:2358–2369`); grep-счётчик `JsonPropertyName("version")` исправлен на 2 и 4 (`plan.md:954–957`, `2177–2181`).
- [x] 12. Формат плана: задачи пронумерованы, у каждой цель/файлы/шаги/проверка; `TBD`, «примерно», «при необходимости» отсутствуют; ссылки и имена между разделами согласованы; тип `AdminPanelKeysRequest` в §3.2 согласован со сниппетом задачи 2 и тестами (`plan.md:500–508`, `1024–1025`, `1192–1197`).

## Вердикт

**Принимается.** Критично: 0, Высокая: 0, Средняя: 0, Низкая: 0, NIT: 0. Открытых пунктов: 0. Все девять пунктов N1–N9 закрыты.

## Проверка пунктов предыдущего ревью

| Пункт | Статус | Доказательство |
|---|---|---|
| N1 | исправлено | `plan.md:2007–2016`: перед `...~ApiSectionsTests` добавлено «**перед живым тестом — пересборка образа:** выполнить `DataCluster.E2ePrepare`… без пересборки остаётся образ этапа 5 без маршрутов панели → `GET /api/admin-panel/config` вернёт 404 и тест 2 упадёт»; критерий `plan.md:2046–2048`; команда §6 п.5 `plan.md:2219–2225`; фактическое основание: `EtcdNodeEnvironment.cs:104` (`new ContainerBuilder("datacluster/etcdnode:dev")`), `EtcdNodeEnvironment.cs:488–499` (`EnsureEtcdNodeImageAsync` только `image inspect`), `DataCluster.E2ePrepare/Program.cs:75–92` (publish + docker build). |
| N2 | исправлено | `plan.md:1184–1188`: перечень using `AdminPanelKeysHandlerTests` включает `using DataCluster.EtcdNode.Core.Etcd;`; `plan.md:1492–1495`: то же для `AdminPanelClusterHandlerTests`; `EtcdDomainKeys.cs:1` — `namespace DataCluster.EtcdNode.Core.Etcd;`, `:19` — `LocalEndpoint = "http://localhost:2379"`. |
| N3 | исправлено | `plan.md:817–831`: задача 0 п.6 заменяет строку 111 `arch/adminpanel/02-etcd-contract.md` на оговорку «только для редактируемого секретного значения… несекретный битый JSON приходит как есть (raw base64)»; перечень файлов задачи 0 `plan.md:694–698` — 4 документа; `plan.md:2117–2121` — 4 файла `arch/` (23 пути всего); `plan.md:105–108`, `124–126`, `350`, `426–436` согласованы. Фактическая строка 111 на базе — `arch/adminpanel/02-etcd-contract.md:111`. |
| N4 | исправлено | `plan.md:1222–1236`: в юнит-факт 4 добавлен `/workers/api_tls/clients/adminpanel-extra` с `key_pem: "EXTRA-KEY"` и проверкой отсутствия `key_pem`, сохранения `cert_pem == "EXTRA-CERT"`, с пояснением «ловит ошибочный `StartsWith(".../clients/adminpanel")`»; `plan.md:1278–1279` — негативные/граничные; `plan.md:1890–1901` — WAF-факт 2 содержит тот же ключ и проверку; `plan.md:2308–2316` — риск 5 обновлён. |
| N5 | исправлено | `plan.md:932–939` (задача 1), `1262–1269` (задача 2), `1543–1550` (задача 3): красная фаза — отдельная `dotnet build … -c Release`, ожидается ненулевой `EXIT` и CS1061/CS0246, «`dotnet test` в красной фазе не запускается»; `plan.md:1976–1996` (задача 4): сначала отдельная `dotnet build src/DataCluster.slnx -c Release`, затем тесты только с `--no-build`; `plan.md:2018–2020` — правило продублировано. |
| N6 | исправлено | `plan.md:1861–1866`: WAF-факт 5 `GetConfig_EtcdDown_Still200_WithSource` на `EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" }` проверяет `GET /api/admin-panel/config` → 200 и `source == "env-fallback"`; счётчики: `plan.md:168–170` (92 = 77 + 5 + 6 + 4), `plan.md:366` (5 WAF-тестов config), `plan.md:609` (5 фактов config), `plan.md:625` (92 после задачи 4); `plan.md:2024–2026` — отказ от отдельного теста заменён ссылкой на WAF-факт 5. |
| N7 | исправлено | `plan.md:1520–1522`: `StatusHandler` использует `Result<EtcdStatusPayload>.Success(new EtcdStatusPayload(...))` и `Result<EtcdStatusPayload>.Failed(new EtcdUnreachableException("down"))`; `using DataCluster.Shared.Core;` присутствует в перечне `plan.md:1494`. |
| N8 | исправлено | `plan.md:954–957`: проверка задачи 1 теперь требует `grep -n 'JsonPropertyName("version")' …EtcdGateway.cs` — **2** совпадения («существующий `StatusResponse` + новый `RangeKv`»); `plan.md:2177–2181`: объединённый grep `k.Version\|JsonPropertyName("version")` — **4** совпадения («два маппинга `k.Version` в `RangeAsync`/`GetAsync` + два `JsonPropertyName("version")`: существующий `StatusResponse` и новый `RangeKv`»). Фактическое основание: `EtcdGateway.cs:668–669` — существующий `[JsonPropertyName("version")] public string? Version` в `StatusResponse`; `plan.md:915–919` — добавляемое свойство `RangeKv` с тем же атрибутом; `plan.md:910–914` — два новых маппинга `k.Version`. Счётчики соответствуют фактическому коду. |
| N9 | исправлено | `plan.md:500–508`: §3.2 теперь задаёт тип `AdminPanelKeysRequest(JsonElement[]? Prefixes)` с пояснением, что `JsonElement[]?` позволяет отличить нестроковый/`null` элемент от строки, и описывает валидацию нестроковых JSON-типов; `plan.md:1024–1025`: сниппет задачи 2 — `AdminPanelKeysRequest([property: JsonPropertyName("prefixes")] JsonElement[]? Prefixes)`; `plan.md:1192–1197`: юнит-хелпер и пояснение согласованы с `JsonElement[]?`. Противоречие устранено. |

## Пункты

Открытых пунктов нет. N8 и N9 закрыты (см. таблицу выше); новых замечаний по текущему плану нет.

## Итог

Все девять пунктов N1–N9 закрыты; открытых замечаний 0 (Критично: 0, Высокая: 0, Средняя: 0, Низкая: 0, NIT: 0). План этапа 6 после точечных правок N8 и N9 принимается: счётчики grep-проверки `JsonPropertyName("version")` (2 и 4) соответствуют фактическому `EtcdGateway.cs`, тип `AdminPanelKeysRequest` в §3.2 согласован со сниппетом задачи 2 и тестами; ранее принятые решения N1–N7 не нарушены. Сборка, тесты и рантайм не проверялись (запрещено условиями ревью).
