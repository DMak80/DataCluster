# Ревью плана этапа 10 — повторное (по правкам N11–N15)

- **Вид:** план, повторное ревью. Объём — правки после второго ревью (N11–N15 имели среднюю/низкую важность и не меняли архитектурных решений; по REVIEW.md §4.7 проверяются правки и затронутые места, плюс таблица статусов всех прошлых пунктов). Ранее план уже проверялся целиком дважды, в т.ч. полное ревью после исправления N1–N2.
- **Дата:** 2026-12-24.
- **Что ревьюится:** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md` (текущая версия, 2363 строки) после точечных правок по N11–N15; ветка `feat-adminpanel`, worktree `.worktrees/feat-adminpanel`, базовый коммит `64ca91d`.

## Чек-лист проверок

- [x] N11 — исправлено: env-тесты задачи 1 переведены в общую непараллельную коллекцию `AdminPanelEnvironment` (`plan.md:866–877,895–906`); `Provider.Load` действительно перебирает все `ADMINPANEL_*` (`AdminPanelEnvironmentSource.cs:36–44`), и оба класса теперь в одной коллекции; имена env приведены к каноническим `ADMINPANEL_API__ENDPOINTS__0`/`__1` (`plan.md:914–915,936`), `finally` снимает переменные (`plan.md:941–945`).
- [x] N12 — исправлено: `Make` объявлен с `string? caPem` и nullable `ownCertPem`/`ownKeyPem` (`plan.md:1222–1229`); вызовы `caPem: null` (`plan.md:1245`) теперь согласованы с сигнатурой.
- [x] N13 — исправлено: диапазон замены `Program.cs` — `48–52` с явным указанием заменить блок целиком, включая строку 48 `builder.Services` (`plan.md:1114–1122`); обновлены и ссылки в файлах/ограничениях задачи 2 (`plan.md:986,1004`).
- [x] N14 — исправлено: строка `("/etcd/api/", api.Value)` в `SnapshotRefresher.cs` указана как 116 в обоих местах (`plan.md:321–322,1717`); сверено с фактическим `SnapshotRefresher.cs:116`.
- [x] N15 — исправлено: для `Missing_ClientCert_IsRed` добавлены выпуск `clientPem`/`clientKey` через `TestPki.Issue(..., "adminpanel", TestPki.ClientAuth)` и вызов `Make([...], caPem)` (`plan.md:1233–1238`); факт `MissingEnvCa_IsRed` также дополнен явным выпуском пары (`plan.md:1239–1247`).
- [x] Правки не сломали ранее принятые решения: архитектура (env-опции `ApiOptions`/`ApiTlsOptions`, discovery-клиент, удаление `OwnClient*`/чтения `/etcd/api/*`, границы этапа 10 без этапа 11) не менялась; порядок задач, счётчики (98/103/125/122 unit, 7/9 integration), пути диффа (44 пути, коллекция объявлена в существующем файле — новых путей нет) и гейты остались согласованными (`plan.md:640–653,1998–2100`).
- [x] Новых замечаний по правкам и затронутым местам нет; компилируемость/буквальная исполнимость исправленных шагов проверены по фактическим файлам базы.

## Что сверялось

- **План (текущая версия):** `docs/superpowers/2026-12-20-etcd-gateway/stage-10/plan.md:855–965,972–1300,1662–1810,1875–1975` (затронутые правками разделы задач 1–2 и 4–5, счётчики, гейты).
- **Фактический код/тесты базы `64ca91d`:** `src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs:33–45`, `src/tests/DataCluster.AdminPanel.UnitTests/Program/AdminPanelEnvironmentSourceTests.cs:8–42`, `src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj:1–28`, `src/Directory.Build.props:6–7`, `src/DataCluster.AdminPanel.Api/Program.cs:48–52`, `src/DataCluster.AdminPanel.Etcd/SnapshotRefresher.cs:111–120`, `src/tests/DataCluster.AdminPanel.UnitTests/Certs/CertificateCheckServiceTests.cs:32–33,70–80`.
- **Ранее проверенные спека, черновик, канон (`spec.md` §4.4/§5.2/§5.3/§6.2/§7, `draft.md`, `arch/adminpanel/**`, `arch/etcdnode/07-api.md` §3, `00-etcd-contract.md` §6.1/§7, `09-api-sections.md`, `arch/startup-panel/**`) и остальные файлы кода** — без изменений с предыдущего полного ревью; повторно не перечитывались целиком.
- **Вне объёма:** фактическая сборка/тесты/рантайм (ревьюер только читает), этапы 11–13.

## Метод

Прочитаны текущие разделы плана с правками N11–N15, сверены номера строк и фрагменты с фактическими файлами; проверено отсутствие других вхождений `49–52`/`115`/старых имён env и расхождений со статусами N1–N10. Сборка, тесты, `git`/`grep`/shell-команды не запускались; изменён только этот отчёт.

## Вердикт

**Принимается.**

- Критично: **0**
- Высокая: **0**
- Средняя: **0**
- Низкая: **0**
- NIT: **0**

Открытых пунктов: **0**.

## Проверка пунктов предыдущих ревью

| Пункт | Статус | Доказательство |
|---|---|---|
| N1 (Высокая) | исправлено | `plan.md:1716–1723`: удаляются `apiTask`/`api`/`reads`-элемент и `|| !api.IsSuccess` из условия отказа тика; итоговое условие совпадает с `SnapshotRefresher.cs:107–108`. |
| N2 (Высокая) | исправлено | `plan.md:1845–1849`: после `discovery.Replace([]);` вызов `(await snapshotRefresher.RefreshOnceAsync(...)).IsSuccess.Should().BeTrue();` **оставлен**, и только затем проверяется алерт `worker-api-unreachable:etcdnode`. |
| N3 (Средняя) | исправлено | `plan.md:1520`: `if (response.StatusCode != HttpStatusCode.OK)`; факт 13 `plan.md:1624–1633` проверяет `202`→следующий кандидат и `201`→failed с сохранением прежнего списка. |
| N4 (Средняя) | исправлено | `plan.md:1169–1172`: `GetCalls` в `StubEtcdGateway.GetAsync`; `plan.md:1261–1265,1296`: факт `DoesNotReadOwnClientKey_FromEtcd` с `gateway.GetCalls.Should().NotContain("/workers/api_tls/clients/adminpanel")`; счётчик 2→3 (`plan.md:642,653`). |
| N5 (Средняя) | исправлено | `plan.md:1634–1642`: факт 14 (`TaskCanceledException` при неотменённом `ct` → следующий кандидат) и факт 15 (отменённый `ct` → `OperationCanceledException`, handler не вызван, store сохранён); poller 15 фактов, `plan.md:642`. |
| N6 (Низкая) | исправлено | `plan.md:1174–1191` — using для тестов задачи 2; `plan.md:1766–1810` — для тестов задачи 4; `plan.md:1925–1934` — usings `DiscoveryIntegrationTests`; покрытие сверено с фактическими файлами. |
| N7 (Низкая) | исправлено | `plan.md:768–776`: вставка в `01-architecture.md` §8 содержит только секции `AdminPanel:Api`/`AdminPanel:Api:Tls`, поля и `[ConfigurationKeyName]`, имена env и правило преобразования не дублирует (ссылка на §4/§8). |
| N8 (Низкая) | исправлено | `plan.md:1742–1746`: комментарий `WorkerEndpoint.cs:3–5` заменяется на элемент последнего списка discovery; путь включён в дифф (`plan.md:2063`). |
| N9 (Низкая) | исправлено | `plan.md:950–961`: красная фаза — ошибка сборки всего проекта, `Maps_ApiEndpointsArray` проверяется только в зелёной фазе. |
| N10 (Низкая) | исправлено | `plan.md:1363–1369`: зафиксированы контракт `Replace` без копирования и однозначный тест `Replace([n1])`→`Replace([n2])`; открытого вопроса нет. |
| N11 (Средняя) | исправлено | `plan.md:866–877`: коллекция `[CollectionDefinition("AdminPanelEnvironment", DisableParallelization = true)]` и `[Collection("AdminPanelEnvironment")]` на `AdminPanelEnvironmentSourceTests`; `plan.md:895–906`: та же коллекция на `ApiOptionsTests`; `plan.md:914–915,936`: канонические `ADMINPANEL_API__ENDPOINTS__0`/`__1`, ожидается ровно два endpoint; `finally` снимает все (`plan.md:941–945`). Причина изоляции подтверждена `AdminPanelEnvironmentSource.cs:36–44`. |
| N12 (Низкая) | исправлено | `plan.md:1222–1229`: `Make(IReadOnlyList<WorkerCertEntry> certs, string? caPem, string? ownCertPem = null, string? ownKeyPem = null)` и явная оговорка про CS8625; вызов `caPem: null` (`plan.md:1245`) соответствует сигнатуре; фактический базовый helper `CertificateCheckServiceTests.cs:32–33` был `string caPem`. |
| N13 (Низкая) | исправлено | `plan.md:1114–1122`: «`Program.cs` строки 48–52 (заменить весь блок целиком, включая строку 48 `builder.Services`…)»; ссылки в `plan.md:986,1004` обновлены на 48–52; фактический блок `Program.cs:48–52`. |
| N14 (Низкая) | исправлено | `plan.md:321–322`: «список `reads` включает `("/etcd/api/", api.Value)` (строка 116)»; `plan.md:1717`: «строку 116 (`("/etcd/api/", api.Value)` в `reads`)»; фактический `SnapshotRefresher.cs:116`. |
| N15 (Низкая) | исправлено | `plan.md:1233–1238`: для `Missing_ClientCert_IsRed` добавлены `var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);` и `Make([Entry(...etcdnode...), Entry("adminpanel", clientPem, clientKey)], caPem)` без ownCert/ownKey; фактический тест `CertificateCheckServiceTests.cs:71–79` не объявлял эти переменные. |

## Пункты

Открытых пунктов нет. Новых дефектов в правках N11–N15 и затронутых ими местах не найдено.

## Итог

- Всего открытых пунктов: **0** (Критично 0, Высокая 0, Средняя 0, Низкая 0, NIT 0).
- Все пункты N1–N15 закрыты (статус «исправлено»); правки N11–N15 не изменили архитектурных решений, порядка задач, объёма диффа (44 пути) и счётчиков (122 unit / 9 integration).
- План этапа 10 **принимается**; можно переходить к реализации по TASKS.md §5–§7.
- Не проверялось чтением (в силу запрета на запуск): фактическая сборка, результаты тестов и работа с реальным etcd/Kestrel.
