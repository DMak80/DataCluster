# Ревью плана — этап 7 (`feat-etcd-gateway`), повторное ревью (проверка правок N14–N17)

- **Дата:** 2026-12-24
- **Что ревьюится:** `docs/superpowers/2026-12-20-etcd-gateway/stage-7/plan.md` (2193 строки) после точечных правок по замечаниям повторного ревью (N14–N17); базовый коммит `b81e26c`.
- **Режим:** проверка исправлений N14–N17 по текущему плану + подтверждение ранее закрытых N1–N13; полное ревью плана выполнено в предыдущем проходе. Только чтение; ничего не запускается; план/спека/канон/код не правятся; единственный изменяемый файл — этот отчёт.

## План проверок (чек-лист) — результаты

- [x] **1. Правила прочитаны:** `AGENTS.base.md`, проектный `AGENTS.md`, `TASKS.md` §6, `REVIEW.md` (§4, §4.7, §6–§8), `TESTS.md`. Доказательство: `TASKS.md:172–203`, `REVIEW.md:97–179,273–320`, `TESTS.md:29–79`.
- [x] **2. Текущий план прочитан в изменённой части и сверены затронутые ссылки:** подготовка каталога и красная/зелёная фазы задачи 3 (`plan.md:1758–1808`), ожидаемое сообщение (`plan.md:1781–1784`), ссылка на `TestPki` (`plan.md:442–445`), §6 (`plan.md:1875–2041`), границы (`plan.md:1890–1914`), итог/§8/§9 (`plan.md:2134–2193`); общий объём плана — 2193 строки.
- [x] **3. Спека/канон:** ранее сверенные `spec.md` §2 п.7, §3.5, §4.2, §4.5, §5.2, §6.2, §7 и канон `arch/etcdnode/{00,01,06}`, `processes/{e-services,f-api-tls}`, `arch/adminpanel/{01,02}`, `arch/startup-panel/03-startup-process.md` не менялись; правки плана их выводы не затрагивают.
- [x] **4. Код/тесты на базе:** `SeedSpecBuilder.cs:123–143,146–163`, `deploy/etcd/docker-compose.yml:25`, `EtcdNodeDriver.cs:129`, `DockerEngine.cs:1009–1013`, `ManagedServiceProcessTests.cs:27–266`, `FakeEtcdGateway.cs:18,33,35–47,49–51`, `SingleLeaderTests.cs:156–157`, `EtcdGateway.cs:8,62`, `ApiTlsJson.cs`, `TestPki.cs`, `DataCluster.EtcdNode.UnitTests.csproj:9`, `Directory.Packages.props:20` — сверены ранее, не менялись.
- [x] **5. N14 (частичная правка):** вызов `BeOneOf(new[] { "", "no" }, $"managed …")` (`plan.md:1747–1748`) и ожидаемое сообщение `Expected restartPolicy to be one of {"", "no"} because managed etcd-node-1 must have no docker restart policy (06-node-supervision.md §5), but found "unless-stopped".` (`plan.md:1781`), с пояснением про `because`-хвост и смену номера узла (`plan.md:1782–1784`). Соответствует перегрузке `BeOneOf(IEnumerable<string>, because)` FluentAssertions 7.2.1 (`Directory.Packages.props:20`). **Статус: исправлено.**
- [x] **6. N15 (каталог/симлинк до задачи 3):** в начало TDD-фаз задачи 3 добавлен шаг подготовки: `mkdir -p /tmp/datacluster-stage7-checks/docker-config` и `ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage7-checks/docker-config/cli-plugins` (`plan.md:1759–1766`), выполняемый до красной команды (`plan.md:1767–1772`) и до зелёных (`plan.md:1789–1798`); §6 сохраняет то же требование (`plan.md:1883–1885`). **Статус: исправлено.**
- [x] **7. N16 (env-префикс красной команды):** красная команда задачи 3 записана с полным литеральным префиксом `NUGET_HTTP_CACHE_PATH=… NUGET_PLUGINS_CACHE_PATH=… NUGET_SCRATCH=… DOCKER_CONFIG=… DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock` (`plan.md:1771`), совпадающим с зелёными командами (`plan.md:1793–1797`) и §6 (`plan.md:1886–1888`); добавлено пояснение «не `export`» (`plan.md:1773–1774`). **Статус: исправлено.**
- [x] **8. N17 (ссылка на csproj):** `plan.md:442–445` теперь указывает `DataCluster.EtcdNode.UnitTests.csproj:9`; фактически link `TestPki.cs` — строка 9 (`DataCluster.EtcdNode.UnitTests.csproj:9`). **Статус: исправлено.**
- [x] **9. Регрессий правки не внесли:** задачи 0–2 и 4, гейты, счётчики (469→470→489; StartupPanel 110→111; интеграция 77→78), границы 22 путей (`plan.md:1890–1914`) и таблица «спека → задачи» (`plan.md:686–699`) не изменены; открытых вопросов нет (`plan.md:2134–2147`); новых несоответствий в изменённых строках не выявлено.
- [x] **10. Вердикт и подсчёт:** «принимается»: Критично 0, Высокая 0, Средняя 0, Низкая 0, NIT 0; открытых пунктов 0.

## Что сверялось

- **План:** `stage-7/plan.md` (2193 строки) — изменённые фрагменты `442–445`, `1758–1808`, `1883–1888`, итоговые разделы.
- **Спека/канон:** выводы предыдущего полного ревью (не менялись); `spec.md` §3.5, §4.2, §5.2, §6.2, §7; `arch/etcdnode/06-node-supervision.md:81–99`, `processes/e-services.md:61–96`, `processes/f-api-tls.md:54–76`.
- **Код/тесты:** перечислены в чек-листе п.4.
- **Вне объёма:** реализация, сборка, тесты и `git`-команды не запускались; состояние HEAD проверялось только чтением и по плану; этапы 1–6 и 8–13 не ревьюились.

## Метод

Только чтение файлов: сверка текущих строк плана с базовыми файлами и каноном, проверка env-префикса, каталога, ожидаемого сообщения и ссылки. Никакие команды, сборка, тесты, git/grep/shell не запускались. Фактический вывод FluentAssertions 7.2.1 и работа Docker/Testcontainers прогоном не проверялись — выводы основаны на чтении API/версии пакета.

## Вердикт

**Принимается.** Критично — 0, Высокая — 0, Средняя — 0, Низкая — 0, NIT — 0; всего открытых пунктов — 0. Все замечания N1–N17 закрыты по существу; план ведёт к цели спеки, канон обновляется до кода, скоуп не расширен, гейты и счётчики согласованы. Непроверенное: фактические прогоны/сборка и `git`-состояние (ревьюер только читает).

## Проверка пунктов предыдущего ревью (N1–N17)

| Пункт | Статус | Доказательство |
|---|---|---|
| N1. Seed-часть §3.5 не покрыта задачей | **исправлено** | Задача 1 (`plan.md:935–1079`): `EtcdNodeDriver` `"no"` (`:961–966`), `DockerEngine` комментарий 4 строки (`:968–977`), оба `SeedSpecBuilder.BuildSpec` `RestartPolicy: "no"` (`:1007–1012`; база `SeedSpecBuilder.cs:123–143,146–163`), `deploy/etcd/docker-compose.yml:25` удалить `restart` (`plan.md:1013–1015`; база `docker-compose.yml:25`), `SeedSpecBuilderTests` +1 (`:1016–1040,1050–1054`), StartupPanel 110→111 (`:681,1057–1060`), границы включают seed-файлы (`plan.md:1907–1909`), карта §4 (`:690`). |
| N2. `NewProcess` не принимает logger | **исправлено** | `plan.md:1425–1431`: опциональные `etcd`/`logger`; факты 4, 5, 11, 13, 14 передают `logger: logger` (`:1459–1461,1481–1501,1536–1571`); база `ManagedServiceProcessTests.cs:256–266`. |
| N3. Нет `using DataCluster.Shared.Etcd.Client` | **исправлено** | `plan.md:1436–1440` добавляет `using DataCluster.Shared.Etcd.Client;` в тесты (для `EtcdUnreachableException`, `EtcdGateway.cs:8,62`); `plan.md:1304` — в `ManagedServiceProcess.cs` для `IEtcdGateway`. |
| N4. Имена env `/settings/adminpanel/**` и обоснование | **исправлено** | Решение лида и имена `ADMINPANEL_AUTH__PASSWORD_HASH`, `ADMINPANEL_TLS__CERT`, `ADMINPANEL_TLS__KEY` (`plan.md:64–78,516–527,574–582`); обоснование — конвенция `AdminPanelEnvironmentSource.cs:7–14,48–52`; открытого вопроса нет (`plan.md:2134–2147`). |
| N5. Формулировка канона о читателях клиентских сертов | **исправлено** | `plan.md:49–56,731–734,762–775`: только лидерские `f-api-tls` и `e-services`, не-лидеры — нет, API-обработчик `admin-panel` — redaction, `clients/etcdnode` — каждый агент; согласуется с `f-api-tls.md:54–76`, `e-services.md:61–65`, `arch/adminpanel/01-architecture.md:77–81`. |
| N6. Grep-гейт задачи 0 | **исправлено** | Красный grep `'серты сервисов агент не читает'` (`plan.md:901–903`) находит базу `01-agent.md:63`; зелёный проверяет отсутствие и наличие `'серты сервисов читают только лидерские процессы'` (`plan.md:908–911,1925–1927`), фраза на одной строке `plan.md:768`; замена по строкам 62–63 (`:762–765`). |
| N7. Номера строк в §2.1/задаче 2 | **исправлено** | `plan.md:328–332`: `EtcdDomainKeys.cs:13,18,19`; `plan.md:433–438`: `Store` 18, `RangeError` 33, `RangeAsync` 35–47, `GetAsync` 49–51 — сверено с `FakeEtcdGateway.cs:18,33,35–47,49–51`; вставка после `RangeError` строки 33 (`plan.md:1398–1399`); `LeaderTick` `ReconcileLoop.cs:157–168` (`plan.md:341`; факт `ReconcileLoop.cs:157–169`). |
| N8. Устаревшие строки 129/1013/162 | **исправлено** | `plan.md:961–966` — однострочник, строка 129 сохраняется (`EtcdNodeDriver.cs:129`); `plan.md:968–977` — 4 строки комментария, строка 1013 сохраняется (`DockerEngine.cs:1009–1013`); grep `RestartPolicy` в `EtcdNodeDriver.cs` — только строка 129 (`plan.md:1940–1942`; единственное совпадение `EtcdNodeDriver.cs:129`); задача 4 на текстовых якорях (`plan.md:1839–1849`). |
| N9. Grep `RestartPolicy.Name` ожидает 2 вместо 4 | **исправлено** | `plan.md:1819,1956–1960`: `SingleLeaderTests.cs` — 2 (база `SingleLeaderTests.cs:156` + новая строка `plan.md:1745–1746`), `ManagedServicesLiveTests.cs` — 2 (`plan.md:1686,1727`), итого 4. |
| N10. Grep `ServiceClientEnv.cs` ожидает несуществующие литералы | **исправлено** | `plan.md:1634,1943–1952`: grep `'_API__TLS__CLIENT_'` — 3 метода (`plan.md:1135–1142`), три константы — 3 (`:1128–1130`); точные имена — юнит-ассертами факта 9 (`:1525–1530`). |
| N11. Нет тестов независимого инжекта настроек `adminpanel` | **исправлено** | Факт 12 (`plan.md:1543–1552`): `ApiClient: false`, три настройки, `GetCalls == 3`, без TLS; факт 13 (`:1553–1561`): `ApiClient: true`, только настройки, warning `client-cert-read`, настройки инжектируются; счётчики +14/+5 (`:207–217,677–684`). |
| N12. Нет тестов отсутствия/битого JSON серверного ключа | **исправлено** | Факт 14 (`plan.md:1562–1571`): удаление `EtcdDomainKeys.CertKey` → `operation=client-ca-read`/`/workers/api_tls/etcdnode is missing`; `"{broken"` → `server API TLS JSON is broken`; оба — без TLS env, `Created` один, `TickAsync` success. |
| N13. У задачи 3 нет собственных красной/зелёной фаз | **исправлено** | `plan.md:1758–1808`: подготовка каталога (`:1759–1766`), красная команда и ожидание 2 failed/0 passed (`:1767–1788`), зелёная последовательность Release → `E2ePrepare` → `--no-build` тесты с ожиданиями 7/6/2 (`:1789–1808`). |
| N14. Ожидаемое сообщение красной фазы `SingleLeaderTests` | **исправлено** | Вызов — `BeOneOf(new[] { "", "no" }, $"managed …")` (`plan.md:1747–1748`); ожидаемое сообщение дополнено `because`-хвостом и номером узла: `Expected restartPolicy to be one of {"", "no"} because managed etcd-node-1 must have no docker restart policy (06-node-supervision.md §5), but found "unless-stopped".` (`plan.md:1781`), пояснение (`:1782–1784`); FluentAssertions 7.2.1 (`Directory.Packages.props:20`). |
| N15. Команды задачи 3 пишут до создания каталога | **исправлено** | `plan.md:1759–1766`: `mkdir -p /tmp/datacluster-stage7-checks/docker-config` и `ln -sfn ~/.docker/cli-plugins …` до красной фазы; красная команда `plan.md:1771`, зелёные `:1793–1797`, §6 `:1883–1885`. |
| N16. Красная команда задачи 3 без env-префикса | **исправлено** | `plan.md:1771`: полный литеральный префикс `NUGET_HTTP_CACHE_PATH=… NUGET_PLUGINS_CACHE_PATH=… NUGET_SCRATCH=… DOCKER_CONFIG=… DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock` перед `dotnet test`; равенство с зелёными (`:1793–1797`) и §6 (`:1886–1888`), пояснение (`:1773–1774`). |
| N17. Ссылка на `TestPki` в csproj указывает не ту строку | **исправлено** | `plan.md:442–445`: «…см. `DataCluster.EtcdNode.UnitTests.csproj:9`»; фактический link — `DataCluster.EtcdNode.UnitTests.csproj:9`. |

## Пункты

Открытых пунктов нет.

## Итог

**Открыто 0 пунктов:** Критично — 0, Высокая — 0, Средняя — 0, Низкая — 0, NIT — 0. Вердикт: **принимается**. N1–N13 закрыты по существу в предыдущих проходах и подтверждены; исправления N14–N17 в текущем плане внесены точно и не внесли регрессий: каталог и симлинк создаются до красной фазы задачи 3 (`plan.md:1759–1766`), красная команда получила полный env-префикс (`plan.md:1771`), ожидаемое сообщение соответствует перегрузке `BeOneOf(IEnumerable<string>, because)` (`plan.md:1781`), ссылка на `TestPki` исправлена на `:9` (`plan.md:445`). Непроверенное: фактические прогоны, сборка и `git`-состояние — ревьюер только читает.
