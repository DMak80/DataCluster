# Ревью плана этапа 11 — трек B (AdminPanel, «Данные через API»): первое

- **Вид ревью:** план, первое ревью этапа 11 целиком.
- **Дата:** 2026-12-24.
- **Что ревьюится:** `docs/superpowers/2026-12-20-etcd-gateway/stage-11/plan.md` (2176 строк) в worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`, ветка `feat-adminpanel`, база/HEAD по заданию `5c0f067`.
- **Вердикт:** **блокеры есть** — Критично 3, Высокая 2, Средняя 4, Низкая 4, NIT 0; открытых пунктов 13.

## Что сверялось

- Спека `docs/superpowers/2026-12-20-etcd-gateway/spec.md` §4.2–4.5 (`:197–289`), §5 (`:291–334`), §6.2–6.3 (`:354–380`), §7 «Этап 11» (`:430–437`), а также общие цель/решения §1–2.
- Черновик `draft.md` (`:100–166`, `:228–289`).
- Канон `arch/adminpanel/README.md`, `01-architecture.md`, `02-etcd-contract.md`, `03-panels.md`; `arch/etcdnode/07-api.md`, `09-api-sections.md`, `00-etcd-contract.md` §6–7, `processes/e-services.md` §3/§5.
- Принятый этап 10: `stage-10/plan.md` (шапка и структура), `stage-10/review.md` (полностью), `stage-10/task-6-report.md` (полностью). Файл `stage-10/post-merge-report.md` в этом worktree отсутствует (поиск по `stage-10/**` не нашёл), поэтому его содержание не сверялось.
- Фактический код на базе `5c0f067`: production `Program.cs`, `EtcdOptions.cs`, `SnapshotRefresher.cs`, `PanelSettingsRefresher.cs`, `PanelSettingsParser.cs`, `PanelSettingsSnapshot.cs`, `AdminAuthenticator.cs`, `AuthOptions.cs`, `PanelTlsLoader.cs`, `AdminPanelEnvironmentSource.cs`, `WorkerApiGateway.cs`, `IWorkerApiGateway.cs`, `WorkerTlsMaterial.cs`, `WorkerTlsHandler.cs`, `EtcdConfigCommands.cs`, `WorkerCommands.cs`, `OperationsModule.cs`, `EtcdStatus.cs`, `EtcdAlarmRule.cs`, `EtcdSnapshot.cs`, `SnapshotBuilder.cs`, все парсеры `Parsing/*.cs`, `AdminPanel.Core/DataCluster.AdminPanel.Core.csproj`, `AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj`, `AdminPanel.Api/appsettings.json`, `Inspection/EtcdQuery.cs`; тесты и интеграционная инфраструктура `DataCluster.AdminPanel.UnitTests`/`IntegrationTests` (`SnapshotRefresherTests.cs`, `PanelSettingsRefresherTests.cs`, `PanelSettingsParserTests.cs`, `AdminAuthenticatorTests.cs`, `AdminLoginServiceTests.cs`, `PanelTlsLoaderTests.cs`, `AdminPanelEnvironmentSourceTests.cs`, `ApiOptionsTests.cs`, `EtcdConfigCommandsTests.cs`, `WorkerCommandsTests.cs`, `WorkerApiGatewayTests.cs`, `EtcdContainerFixture.cs`, `FakeEtcdNodeAgent.cs`, `AuthIntegrationTests.cs`, `ApiGuardIntegrationTests.cs`, `HealthzIntegrationTests.cs`, `CertChecksIntegrationTests.cs`, `EtcdSnapshotIntegrationTests.cs`, `WorkerApiIntegrationTests.cs`, csproj); frontend `WorkersPage.tsx`, `queries.ts`; реализация EtcdNode `AdminPanelKeysHandler.cs`, `AdminPanelClusterHandler.cs`, `AdminPanelKeyPolicy.cs`.
- Вне объёма ревью: сам код реализации этапа 11 (его ещё нет), чужие этапы и трек A; непроверенное перечислено в конце.

## Метод

Ревью выполнено чтением: файлы открывались через `read`/`grep`/`glob`, сборка, тесты, docker, `dotnet`, `npm` и git-команды не запускались. Единственное обращение к shell — no-op `true`, не читавший и не изменявший файлы. Все выводы о компиляции и рантайме — статический разбор по коду базы и тексту плана; они помечены как непроверенные запуском. Единственный изменённый файл — этот `review.md`. План проверялся последовательно: сначала задачи 0–1, затем изменения задач 2–4 как вход для последующих, отдельно frontend-задача 5 и итоговые гейты задачи 6.

## Чек-лист и результаты проверок

### A. Нормативная база и границы

- [x] A1. Прочитаны `AGENTS.base.md`, `REVIEW.md` (полностью, §1–4, §6–8), `TASKS.md` (§6–7), `AGENTS.md` worktree; требования к ревью плана и формату отчёта применены. Доказательство: `REVIEW.md:97–180,273–320`; `TASKS.md:177–208`; `AGENTS.md:1–140`.
- [x] A2. Определены источники сверки; спека, черновик, канон, факт базы и принятый этап 10 прочитаны. `stage-10/post-merge-report.md` отсутствует в worktree — зафиксировано как непроверенное, не как дефект плана. Доказательство: `spec.md:197–437`; `draft.md:100–289`; `stage-10/review.md:1–77`; `stage-10/task-6-report.md:1–228`.
- [x] A3. Скоуп в целом соответствует спеке: чтение через `keys`/`cluster/*`, запись config через `/api/admin-panel/config`, удаление etcd-клиента, удаление отменённого restart-прокси/SPA-кнопки; внеспековых фич не обнаружено. Но полнота канона и точность исполнения нарушены — см. N1–N3, N6–N8. Доказательство: `spec.md:232–241,293–328,435–437`; `plan.md:57–122,697–718,2129–2176`; `arch/adminpanel/02-etcd-contract.md:117–140`; `arch/adminpanel/03-panels.md:8–21,52–63`.
- [x] A4. Проверено отсутствие `TBD`, «при необходимости», «по возможности» и открытых решений. В тексте плана явных заглушек нет; решения зафиксированы (§4–§6). Однако есть фактические ошибки/недомолвки, перечисленные ниже (N1–N12). Доказательство: `plan.md:405–719,730–2176`.

### B. Трассировка «спека → задача» и полнота покрытия

- [x] B1. Таблица «спека → задача» присутствует (`plan.md:695–718`) и покрывает §4.3–4.5, §5.1–5.3, §6.2–6.3, §7 «Этап 11»; задачи 0–6 назначены. Проверены все строки таблицы против `spec.md:197–437`. Покрытие по смыслу полное, но реализация отдельных пунктов содержит блокеры N1–N3/N4–N5.
- [x] B2. Самовольного расширения скоупа не найдено: удаление `RestartAsync`/`SendToAsync`/SPA-кнопки обосновано `spec.md:206–213,304–314` и каноном `arch/adminpanel/02-etcd-contract.md:123–126`, `03-panels.md:58–63`; этап 12/13 явно исключены (`plan.md:201–207`). Отдельные требования к тестовым дублям/тестам не выходят за спеку.
- [x] B3. План потребляет контракт EtcdNode, не переделывая его: `plan.md:190–200,717`; фактические маршруты/форматы — `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs:50–100,102–150`, `AdminPanelClusterHandler.cs:49–123`, `arch/etcdnode/07-api.md:47–52,104–154`. EtcdNode-код в перечне изменений отсутствует.

### C. Точность фактов на базе 5c0f067

- [x] C1. Большинство путей существует или явно создаётся; новые файлы перечислены в `plan.md:835–846,1276–1301,1532–1542`. Но перечень пропускает обязательное изменение `SnapshotBuilder.cs` (N1), а ссылки на `appsettings.json`/csproj содержат неверные диапазоны строк (N2, N8).
- [x] C2. Основные типы/сигнатуры сверены с фактом: `Program.cs:29–70`, `EtcdOptions.cs:7–17`, `SnapshotRefresher.cs:22–30,68–106,246–323`, `PanelSettingsRefresher.cs:16–75`, `PanelSettingsParser.cs:14–26`, `PanelSettingsSnapshot.cs:10–18`, `AdminAuthenticator.cs:17–39`, `AuthOptions.cs:8–15`, `PanelTlsLoader.cs:15–60`, `WorkerApiGateway.cs:16–118`, `IWorkerApiGateway.cs:14–23`, `EtcdConfigCommands.cs:25–51`, `WorkerCommands.cs:20–63`, `OperationsModule.cs:17–43`, `EtcdStatus.cs:6–26`, `EtcdAlarmRule.cs:12–18`, `FakeEtcdNodeAgent.cs:81–129`, `EtcdContainerFixture.cs:292–315`. Несоответствия: N1, N2, N8, N9.
- [x] C3. Сниппеты в целом соответствуют типам (новые модели/интерфейсы/парсер/DI/конфигурация), но буквальная исполняемость нарушена: `SnapshotBuilder.cs` (N1), `appsettings.json` (N2), дублирование `using` в парсерах (N9), неверное ожидаемое сообщение красной фазы (N10). Сборкой не проверялось.
- [x] C4. Последовательность задач 0→1→2→3→4→(5)→6 в основном сохраняет собираемость: Task1 только добавляет типы; Task2 переводит Core/Etcd/Program/тесты; Task3 удаляет etcd-клиент; Task4 удаляет restart/SendTo. Но Task3 ломает сборку из-за N1; Task2 даёт дублирующий using при буквальном следовании N9. Доказательство: `plan.md:722–726,2155–2160`; `DataCluster.AdminPanel.Etcd/SnapshotBuilder.cs:2`; `DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj:8`; парсеры `Parsing/*.cs:1–5`.

### D. Собираемость порядка задач и границы диффа

- [x] D1. Задачи упорядочены; зависимости и параллельность описаны (`plan.md:1766–1787`). Промежуточные состояния: Task2 оставляет `SnapshotBuilder.cs` с `Shared.Etcd` при ещё существующей ссылке Etcd.csproj (собирается до Task3), Task3 удаляет ссылку и ломает сборку (N1). Task4 корректно зависит от Task3/5 (`plan.md:1774–1776`).
- [x] D2. Перечень файлов неполон: отсутствует `src/DataCluster.AdminPanel.Etcd/SnapshotBuilder.cs` (N1); поэтому заявленные 72 пути (`plan.md:1886–1889`) станут неверны после исправления. Остальные production/unit/integration пути перечислены (`plan.md:1892–1935`).
- [x] D3. Файлы трека A перечислены в «не менять» (`plan.md:166–176`), в foreign-гейте (`:1937–1944`) и не входят в ожидаемые 72 пути; план не требует их правок. Проверено по тексту плана; чужие изменения в worktree не читались.
- [x] D4. Запрет менять EtcdNode/Shared и `arch/etcdnode` соблюдён в перечне (`plan.md:177–200,739–741`); однако запрет менять `SnapshotBuilder.cs` (`plan.md:184`) противоречит цели убрать etcd-клиент и ломает сборку — N1. Канон 01/02/03 остаётся неполным — N3/N6/N7.

### E. TDD-фазы

- [x] E1. Для кодовых задач 1–4 названы тестовые файлы/факты (Task1: 9+7; Task2: 14; Task3: 4+2+2+…; Task4: 3+2+3+1), для Task0/5 — grep/сборочные проверки. Доказательство: `plan.md:804–827,930–943,1037–1127,1242–1265,1418–1497,1498–1522,1578–1678`.
- [x] E2. Причины красной фазы названы, но не все ожидаемые сообщения точны: Task3 CS1729 ожидает конструктор с 2 аргументами, тогда как новый тест передаёт 3 (N10); Task5 список строк красного grep неверен (N11). Остальные сообщения (CS0246/CS1503/CS0029/ошибки FluentAssertions) в целом соответствуют описанным изменениям.
- [x] E3. Зелёные шаги в основном минимальны и привязаны к тестам; Task4 явно разделяет красную/зелёную фазу для удаления `SendToAsync` (`plan.md:1645–1667`). Замечание: Task1 пишет «после шагов 1–3» (`plan.md:937`), тогда как тесты Gateway находятся в шаге 4 (`:900–925`); это неточность последовательности, не меняющая суть (NIT/низкая, в счётчик не включено как отдельный дефект).
- [x] E4. Тесты покрывают заявленные требования и негативные сценарии (ошибки парсера, HTTP non-2xx, malformed, unavailable, members/alarms failure, maintenance failure, redaction error, discovery change, 404 restart). Доказательство: `plan.md:873–925,1068–1127,1424–1480,1582–1643`. Тесты не тавтологичны и не спят; реальные интеграционные сценарии используют динамический `agent.Url` (`FakeEtcdNodeAgent.cs:88–95`).

### F. Согласованность счётчиков тестов

- [x] F1. Арифметика итоговых юнит-счётчиков сходится: 122 → 138 (+16 Task1) → 146 (+8 Task2) → 147 (+1 Task3) → 142 (−5 Task4); интеграционные 9 → 10 (+1 Task4). Доказательство: `plan.md:937–938,1255–1258,1507–1509,1664–1667,2020–2031`.
- [x] F2. Пофайловая сумма 142 сходится: Alerting 13 + Auth 12 + Certs 6 + CoreSnapshot 2 + Discovery 22 + Etcd 17 + Https 5 + Inspection 7 + Operations 5 + Parsing 12 + Program 5 + Settings 8 + Workers 12 + Api 16 = 142. База 122/9 и остальные серии 126/511/70/82/28/111, EtcdNode 93 подтверждены `stage-10/task-6-report.md:92–98,162,178`; счётчики не запускались заново.
- [x] F3. Указаны проекты/фильтры и ожидаемые строки `Passed!` (`plan.md:2001–2031,2050–2070`); отдельно оговорены 7 unit-серий и 2 integration-серии. Противоречий в числах не найдено.

### G. Измеримость и достижимость гейтов

- [x] G1. Release-сборка описана командой и ожидаемыми `0/0`/`EXIT=0` (`plan.md:1988–1997`); замечание N1 делает её недостижимой до исправления.
- [x] G2. Юнит-серии перечислены с `--no-build`, логами и ожидаемыми счётчиками (`plan.md:1999–2031`); счётчики согласованы.
- [x] G3. `DataCluster.E2ePrepare` описан с тремя образами, frontend build, `[PHASE]`, `EXIT=0` (`plan.md:2033–2048`); соответствует `AGENTS.md:57–64,120–126` и принятому stage10.
- [x] G4. Интеграционные серии AdminPanel 10 и EtcdNode 93 описаны с `--no-build`, телеметрией и own-only зачисткой (`plan.md:2050–2072`); замечания к счётчикам нет.
- [x] G5. Git-гейты объёма заданы от `5c0f067`, foreign-пути перечислены; но ожидаемый список 72 путей неполон из-за N1, а §11.6 содержит противоречивые/ложные проверки N4, N5, N2.
- [x] G6. DoD в целом измерим (`plan.md:124–162`), но пункт 2 (нет ссылок на Shared.Etcd в production) противоречит N1; пункт 8 (ровно 72 пути) станет 73 после исправления; N4/N5 делают §11.6 невыполнимым.

### H. Риски, откат, телеметрия, непроверенное

- [x] H1. Риски перечислены с последствием и обнаружением/митигацией (`plan.md:1789–1805`), включая конкурентный трек A, контракт EtcdNode, счётчики, секреты, флаки. Замечание: §8 риск 8 утверждает, что fake повторяет реальный DTO/redaction, но fake возвращает raw `Keys`; это не влияет на production-путь, но тест не проверяет redaction (непроверяемое/тестовое ограничение).
- [x] H2. Откат описан: миграций/удаления данных нет, revert задач 0–5 или сброс ветки; оговорена несовместимость с финальным etcd-auth контуром (`plan.md:1807–1825`). Для необратимых шагов миграции не требуется.
- [x] H3. Телеметрия/логи описаны: `/tmp/datacluster-stage11-checks/`, полные логи, `[PHASE]`, docker-артефакты до удаления, own-only teardown, секреты в шаблонах (`plan.md:1827–1866`). Замечание: §10 называет warning `PanelTlsLoader` фиксированным без значений, тогда как существующий код логирует `{Reason}`=`e.Message` (`PanelTlsLoader.cs:55–58`); план должен явно зафиксировать, сохраняется ли `Reason` или шаблон меняется.
- [x] H4. Раздел «Непроверенное» есть и честно отделяет план от runtime (`plan.md:2096–2127`); в нём не отражены новые дефекты N1–N11 (они являются ошибками плана, а не runtime-непроверенным). Ревьюер также не запускал сборку/тесты/docker/git — см. раздел 8.

### I. Соответствие REVIEW.md §6/§7 и качество плана

- [x] I1. Формат плана в целом соответствует §4.6: задачи пронумерованы, у каждой цель, файлы, шаги, критерий готовности; TBD/«при необходимости» нет. Но есть фактические ошибки N1–N11.
- [x] I2. Отчёт содержит шапку, вид ревью, что сверялось, метод, вердикт, счётчики, пункты формы §6 и итог §7.
- [x] I3. Каждый пункт ниже содержит `Где / Почему дефект / Правка / Доказательство`; утверждения о компиляции/рантайме не выдаются за проверенные запуском.

## Пункты ревью

1. **[Критично] `SnapshotBuilder.cs` остаётся с `using DataCluster.Shared.Etcd.Client` и не входит в изменения, поэтому задача 3 ломает сборку и production-grep-гейт**
   - **Где:** `plan.md:184` (файл в списке «Не меняются»), `plan.md:956–982,1276–1301,1414–1417,1894–1906,1950–1951`; фактический `src/DataCluster.AdminPanel.Etcd/SnapshotBuilder.cs:2`; `src/DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj:8`.
   - **Почему дефект:** задача 3 удаляет `ProjectReference` на `DataCluster.Shared.Etcd` из `Etcd.csproj` (`plan.md:1288–1289,1414–1415`). После этого `using DataCluster.Shared.Etcd.Client;` в `SnapshotBuilder.cs:2` ссылается на отсутствующее пространство имён (CS0234) — production-проект не собирается; кроме того, grep-гейт §11.1.3 (`plan.md:1950–1951`) находит `DataCluster.Shared.Etcd` в `SnapshotBuilder.cs`. Критерий готовности 2 (`plan.md:130–132`) и DoD 8 (ровно 72 пути, `plan.md:158–160`) при этом невыполнимы: после обязательного удаления `using` файл должен стать 33-м production-путём, всего 73 пути.
   - **Правка:** внести `src/DataCluster.AdminPanel.Etcd/SnapshotBuilder.cs` в задачу 3 (удалить только `using DataCluster.Shared.Etcd.Client;`, сигнатуру `Build` не менять), исключить его из списка «Не меняются» §2, добавить в перечень §11.1 и изменить итоговые счётчики путей на 33 production / 73 всего; в критерии и риски отразить.
   - **Доказательство:** `SnapshotBuilder.cs:1–4` — `using DataCluster.AdminPanel.Core; using DataCluster.Shared.Etcd.Client; namespace ...`; `SnapshotBuilder.cs:10–34` не использует типы `Shared.Etcd` (только `EtcdSnapshot`/`EtcdStatus` из Core), т.е. это лишний, но компилируемый до Task3 `using`. В `plan.md:184` файл прямо назван неизменяемым, а в `plan.md:1897–1906` отсутствует в перечне изменяемых `Etcd`-файлов.

2. **[Критично] Инструкция удалить строку `RequestTimeoutSeconds` из `appsettings.json` не соответствует файлу и оставляет невалидный JSON; гейт ожидает несуществующий diff**
   - **Где:** `plan.md:316–317,610–611,1398–1399,1984–1985`; фактический `src/DataCluster.AdminPanel.Api/appsettings.json:3–6` (всего 17 строк).
   - **Почему дефект:** в плане указан диапазон `appsettings.json:98–113`, но файл содержит 17 строк. В §4.5/задаче 3 предписано удалить строку `"RequestTimeoutSeconds": 2,` (с запятой), но фактическая строка 5 — `"RequestTimeoutSeconds": 2` без запятой, а строка 4 — `"RefreshIntervalSeconds": 3,` с запятой. Буквальное удаление строки 5 оставляет запятую после `RefreshIntervalSeconds` перед закрывающей `}` — это невалидный JSON; `JsonConfigurationProvider` упадёт при загрузке конфигурации, и панель не стартует (либо исполнитель не найдёт строку с запятой и гейт не пройдёт). Гейт §11.1.3 дополнительно требует diff только с удалением строки с запятой, что также не совпадает с фактическим файлом.
   - **Правка:** заменить инструкцию на удаление свойства `RequestTimeoutSeconds` вместе с запятой у предыдущей строки (получить валидный JSON с одной `RefreshIntervalSeconds`), исправить ссылки на `appsettings.json:3–6`, а в §11.1.3 ожидать корректный diff (удаление строки 5 и запятой строки 4 / эквивалентный валидный результат).
   - **Доказательство:** `appsettings.json:3–6`:
     ```
     "Etcd": {
       "RefreshIntervalSeconds": 3,
       "RequestTimeoutSeconds": 2
     },
     ```
     `plan.md:1398–1399`: «`appsettings.json`: удалить строку `"RequestTimeoutSeconds": 2,`; `RefreshIntervalSeconds` 3 оставить.» `plan.md:1984–1985`: «`git diff ... appsettings.json` — только удаление строки `"RequestTimeoutSeconds": 2,`».

3. **[Критично] Задача 0 не убирает прямое противоречие в `arch/adminpanel/01-architecture.md` §4: канон всё ещё объявляет хэш пароля ключом etcd**
   - **Где:** `arch/adminpanel/01-architecture.md:47–56`; `plan.md:215–216,730–737,745–766`.
   - **Почему дефект:** §4 канона в строке 48 говорит «Хэш — ключ `/settings/adminpanel/auth/passwordHash`», а строки 51–56 тут же говорят, что источник хэша — env `ADMINPANEL_AUTH__PASSWORD_HASH`. План задачи 0 перечисляет только `README.md §4`, `01-architecture.md §8` и `02-etcd-contract.md §2/§3/§5` (`plan.md:730–737,745–766`); строку 48 `01-architecture.md` он не меняет. После выполнения задачи 3 код (`AdminAuthenticator` читает `AuthOptions.PasswordHash` из env, `plan.md:592–597,1334–1338`) будет противоречить оставшемуся тексту канона; это нарушает требование arch-first и делает канон неоднозначным для исполнителя.
   - **Правка:** добавить в задачу 0 точечную правку `01-architecture.md:48–50`: убрать утверждение, что хэш — ключ etcd (оставить формат/constant-time, сослаться на env-источник §4/§8), и включить проверку отсутствия старой формулировки в grep-гейт задачи 0.
   - **Доказательство:** `01-architecture.md:47–50` — «Хэш — ключ `/settings/adminpanel/auth/passwordHash`, формат и формула — ...; сравнение constant-time»; `:51–56` — «Источник хэша пароля и TLS-сертов панели — env контейнера (`ADMINPANEL_AUTH__PASSWORD_HASH`, ...)». `plan.md:730–737` перечисляет изменяемые файлы/разделы: `README.md §4`, `01-architecture.md §8`, `02-etcd-contract.md §2/§3/§5`; §4 `01` отсутствует. `plan.md:215–216` ошибочно утверждает, что `01 §4` уже говорит только про env.

4. **[Высокая] Гейт §11.6 требует пустой diff `AdminPanelEnvironmentSource.cs`, хотя задача 3 обязана изменить его комментарий**
   - **Где:** `plan.md:1281–1282,1409–1413,2076–2077`; фактический `src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs:6–10`.
   - **Почему дефект:** задача 3 включает файл в изменяемые и заменяет XML-комментарий (удаляет legacy `ADMINPANEL_ETCD__ENDPOINTS__0`), причём grep-гейт §11.1.3 (`plan.md:1967–1968`) требует отсутствия этого legacy-имени в `src/DataCluster.AdminPanel.*` — без правки комментария он не проходит. Одновременно §11.6 (`plan.md:2076–2077`) проверяет `git diff 5c0f067 -- ... AdminPanelEnvironmentSource.cs` и ожидает пустоту. Оба требования несовместимы: легальное обязательное изменение всегда валит гейт.
   - **Правка:** исключить `AdminPanelEnvironmentSource.cs` из diff-гейта «этап 10/таймауты не меняются» (оставить в нём только `Discovery`, `WorkerTlsMaterial`, `WorkerTlsHandler`, `WorkerApiOptions`) и отдельно проверять, что в нём изменён только комментарий (например, `git diff` без изменений кода).
   - **Доказательство:** `plan.md:1281–1282` — файл в списке изменяемых; `:1409–1413` — заменить комментарий класса; `:2076–2077` — «`git diff ... WorkerApiOptions.cs src/DataCluster.AdminPanel.Api/Configuration/AdminPanelEnvironmentSource.cs` — пусто». Фактический `AdminPanelEnvironmentSource.cs:6–10` содержит `ADMINPANEL_ETCD__ENDPOINTS__0 → AdminPanel:Etcd:Endpoints:0`.

5. **[Высокая] Grep-гейт секретов запрещает необходимое обращение к `response.Body` в `AdminPanelDataGateway.cs`**
   - **Где:** `plan.md:465–470` (контракт `AdminPanelDataGateway`: `parse(response.Body)`), `plan.md:2088–2089` (гейт).
   - **Почему дефект:** гейт `grep -rn 'Body\|Value\|Pem' src/DataCluster.AdminPanel.Etcd/Api/AdminPanelDataGateway.cs` ожидает пустой вывод. Но реализация обязана прочитать тело ответа `WorkerApiResult` (`IWorkerApiGateway.cs:4`: `record WorkerApiResult(int StatusCode, string? Body)`) и передать его парсеру; в самом плане прямо записано `parse(response.Body)`. Буквальная реализация по §4.2 всегда даёт совпадение `Body` и валит гейт, хотя тела не логируются и в сообщения ошибок не попадают. Это ложное срабатывание на легальном коде.
   - **Правка:** заменить гейт на проверку отсутствия `Body`/`Value`/`Pem` в аргументах логирования и сообщениях исключений (или проверять, что `Body` используется только как аргумент парсера), а не на запрет слова во всём файле; при желании в §4.2 явно закрепить деструктуризацию `var (status, body) = response` не как обход гейта, а как стиль.
   - **Доказательство:** `plan.md:469–470` — «`parse(response.Body) == null` → ...»; `plan.md:2088–2089` — «`grep -rn 'Body\|Value\|Pem' src/DataCluster.AdminPanel.Etcd/Api/AdminPanelDataGateway.cs` — тела/значения не упоминаются». `IWorkerApiGateway.cs:3–4` — `public sealed record WorkerApiResult(int StatusCode, string? Body);`.

6. **[Средняя] Канон `02-etcd-contract.md` §3 продолжает приписывать членам кластера «признак лидера», которого нет в новой модели и API members**
   - **Где:** `arch/adminpanel/02-etcd-contract.md:50–52`; `plan.md:422–427,439–444,772–783`; `src/DataCluster.Shared.Etcd/Client/EtcdModels.cs:16–21`; `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelClusterHandler.cs:56–61`.
   - **Почему дефект:** канон говорит, что `EtcdStatus.members` содержит `id, name, peer/client URLs, признак лидера`. Фактический контракт `/api/admin-panel/cluster/members` возвращает `id, name, peer_urls, client_urls, is_learner` (лидер определяется по `maintenance`/`LeaderMemberId`), а плановая `PanelMember` (`plan.md:422–427`) не имеет поля лидера и содержит `IsLearner`. Задача 0 добавляет пункт только после строки 54 (`plan.md:772–783`), строку 51 не исправляет; после реализации канон остаётся неверным.
   - **Правка:** в задаче 0 заменить в §3 строку про members на фактические поля `id, name, peer_urls, client_urls, is_learner` и отдельно указать, что лидер вычисляется из `maintenance.leader`/`LeaderMemberId` (а не хранится в `PanelMember`).
   - **Доказательство:** `02-etcd-contract.md:50–52` — «members — `EtcdStatus.members`: id, name, peer/client URLs, признак лидера; alarms — alarms etcd.»; `AdminPanelClusterHandler.cs:56–61` — `AdminPanelMemberItem(Hex(m.Id), m.Name ?? string.Empty, m.PeerUrls, m.ClientUrls, m.IsLearner)`; `plan.md:422–427` — `PanelMember(ulong Id, string? Name, IReadOnlyList<string> PeerUrls, IReadOnlyList<string> ClientUrls, bool IsLearner = false)`.

7. **[Средняя] Канон `03-panels.md` §4 оставляет алерт `etcd-endpoint-down` привязанным к удаляемым настройкам endpoints**
   - **Где:** `arch/adminpanel/03-panels.md:69–77` (строка 71); `plan.md:682–685,739–741,1272–1274`.
   - **Почему дефект:** после этапа 11 `AdminPanel:Etcd:Endpoints` удаляется (`plan.md:682–685,1272–1274`), а `EtcdStatus.Endpoints` строится из `cluster/maintenance` (`plan.md:555–571`). Канон же описывает `etcd-endpoint-down` как «endpoint из настроек недоступен» и план явно не меняет `03-panels.md` (`plan.md:739–741`). После реализации документация алертов будет противоречить фактическому источнику endpoint'ов; оператор/разработчик получит неверное объяснение условия.
   - **Правка:** в задаче 0 (или отдельной явной правке до кода) обновить формулировку строки 71 на endpoint из `cluster/maintenance`/`EtcdStatus.Endpoints`; либо, если `03` вне объёма задачи 0, зафиксировать это отдельным пунктом плана с обновлением канона до кода.
   - **Доказательство:** `03-panels.md:71` — «`etcd-endpoint-down` | warning | endpoint из настроек недоступен»; `plan.md:682–685` — «`AdminPanel:Etcd:Endpoints` ... удаляются»; `plan.md:555–571` — mapping `MaintenanceMember` → `EtcdStatus.Endpoints`; `plan.md:739–741` — «Не менять: `arch/adminpanel/03-panels.md`».

8. **[Средняя] Ссылки плана на строки csproj не соответствуют базовым файлам**
   - **Где:** `plan.md:313–315,360–362`; фактические `src/DataCluster.AdminPanel.Core/DataCluster.AdminPanel.Core.csproj:8` (20 строк), `src/DataCluster.AdminPanel.Etcd/DataCluster.AdminPanel.Etcd.csproj:8` (25 строк), `src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj:1–36` (36 строк, не 38).
   - **Почему дефект:** план указывает `Core.csproj:55–58` и `Etcd.csproj:29–33` для `ProjectReference` на `DataCluster.Shared.Etcd` и «IntegrationTests.csproj (38 строк)». В действительности оба production-файла содержат 20 и 25 строк, а ссылка `DataCluster.Shared.Etcd` находится в строке 8 каждого; IntegrationTests.csproj — 36 строк. Исполнитель, следующий номерам строк, не найдёт указанные диапазоны; это снижает буквальную исполнимость и проверяемость ссылок.
   - **Правка:** заменить ссылки на `Core.csproj:8`, `Etcd.csproj:8`, `IntegrationTests.csproj:1–36` (и при необходимости указать точные строки `<Using>` в `IntegrationTests.csproj:7`).
   - **Доказательство:** `Core.csproj:6–9` — единственный `ProjectReference` на `..\DataCluster.Shared.Etcd\...` в строке 8, всего файл 20 строк; `Etcd.csproj:6–9` — тот же `ProjectReference` в строке 8, всего 25 строк; `IntegrationTests.csproj:1–36`.

9. **[Средняя] Указание задачи 2 «заменить `using Shared.Etcd.Client` на `Core`» в четырёх production-парсерах создаёт дублирующий `using` (CS0105 при `TreatWarningsAsErrors`)**
   - **Где:** `plan.md:963–966,1004–1005`; фактические `EtcdDomainParser.cs:1–2`, `EtcdSnapshotsParser.cs:1–2`, `ServicesParser.cs:1–2`, `WorkerCertParser.cs:4–5`.
   - **Почему дефект:** все четыре файла уже содержат `using DataCluster.AdminPanel.Core;` (в первых трёх — строка 1, в `WorkerCertParser.cs` — строка 4). Буквальная замена строки `using DataCluster.Shared.Etcd.Client;` на `using DataCluster.AdminPanel.Core;` даст два одинаковых using в одном файле; при `TreatWarningsAsErrors=true` (`AGENTS.md:37–39`) это ошибка сборки CS0105. План формулирует замену именно так, не оговаривая, что `Core` уже подключён.
   - **Правка:** явно написать: «удалить `using DataCluster.Shared.Etcd.Client;`, существующий `using DataCluster.AdminPanel.Core;` оставить» для всех четырёх файлов.
   - **Доказательство:** `EtcdDomainParser.cs:1–2` и `EtcdSnapshotsParser.cs:1–2`, `ServicesParser.cs:1–2` — `using DataCluster.AdminPanel.Core; using DataCluster.Shared.Etcd.Client;`; `WorkerCertParser.cs:4–5` — те же две строки. `plan.md:1004–1005`: «заменить using `Shared.Etcd.Client` на `Core`».

10. **[Низкая] Ожидаемое сообщение красной фазы Task3 для `AdminAuthenticator` содержит неверное число аргументов конструктора**
    - **Где:** `plan.md:1499–1506`; фактический `src/DataCluster.AdminPanel.Api/Auth/AdminAuthenticator.cs:17–19`; плановый тест `plan.md:1445–1450`.
    - **Почему дефект:** старый конструктор `AdminAuthenticator(PanelSettingsStore settings, ILogger<AdminAuthenticator> logger)` принимает 2 аргумента. После правки теста `Make` вызывает `new AdminAuthenticator(store, Options.Create(...), NullLogger...)` с 3 аргументами (`plan.md:1445–1450`). Поэтому компилятор сообщит CS1729 о конструкторе, принимающем 3 аргумента, а не 2; ожидаемый текст в плане неверен, хотя тест действительно красный.
    - **Правка:** заменить ожидаемое сообщение на `CS1729: "AdminAuthenticator" не содержит конструктор, принимающий 3 аргумента`.
    - **Доказательство:** `AdminAuthenticator.cs:17–19` — `public sealed class AdminAuthenticator(PanelSettingsStore settings, ILogger<AdminAuthenticator> logger) : IAdminAuthenticator`; `plan.md:1502–1504` — «`CS1729: "AdminAuthenticator" не содержит конструктор, принимающий 2 аргумента`».

11. **[Низкая] Красная grep-фаза Task5 перечисляет строки, которые не совпадают с шаблоном**
    - **Где:** `plan.md:1724–1727`; фактические `frontend/src/pages/WorkersPage.tsx:3,26,111` и `frontend/src/api/queries.ts:58–59`.
    - **Почему дефект:** команда `grep -rn 'restartEtcdNode\|/restart\|Подтвердите рестарт' frontend/src` находит в `WorkersPage.tsx` только строки 3 (`restartEtcdNode`), 26 (`restartEtcdNode`) и 111 (`Подтвердите рестарт`), а также `queries.ts:58–59`. Указанные в плане строки 11 (`pendingRestart`), 23 (`function restart`), 74 (`setPendingRestart`), 113 (`Перезапустить`) и 124 (`Рестарт`) не содержат ни одного из трёх шаблонов (регистр/слэш важны). Красная фаза всё равно exit 0, но ожидаемый вывод неточен и не позволяет проверить результат по плану.
    - **Правка:** исправить перечень ожидаемых строк на `queries.ts:58–59`, `WorkersPage.tsx:3,26,111` (или явно указать, что список — иллюстративный, а не точный).
    - **Доказательство:** фактический grep-вывод по базе: `queries.ts:58 export async function restartEtcdNode...`, `queries.ts:59 .../restart`; `WorkersPage.tsx:3 import ... restartEtcdNode`, `:26 await restartEtcdNode(id);`, `:111 title="Подтвердите рестарт"`. `plan.md:1726–1727` перечисляет `WorkersPage.tsx:3,11,23,26,74,111,113,124`.

12. **[Низкая] В production остаются устаревшие комментарии/XML, утверждающие, что etcd — источник настроек/серта, а план их не перечисляет**
    - **Где:** `src/DataCluster.AdminPanel.Api/Program.cs:20–21,92–93`; `src/DataCluster.AdminPanel.Api/Auth/AdminAuthenticator.cs:7`; `src/DataCluster.AdminPanel.Api/Https/PanelTlsLoader.cs:10–13`; `plan.md:1281–1283,1400–1408,1334–1346`.
    - **Почему дефект:** после удаления etcd-клиента и перевода auth/TLS на env эти комментарии станут ложными: `Program.cs:20` — «единственный источник настроек — etcd», `Program.cs:92` — «серт панели публикуется из etcd», `AdminAuthenticator.cs:7` — «хэш и сеть — только из etcd», `PanelTlsLoader.cs:10–13` — «загружает серверный серт панели из `/settings/adminpanel/tls/{cert,key}`». План обновляет комментарий `AdminPanelEnvironmentSource` и `EtcdOptions`, но не перечисляет эти места; гигиена документации/комментариев (`REVIEW.md` §5.5 применяется к плану по смыслу §4.6) будет нарушена.
    - **Правка:** включить точечное обновление этих комментариев в задачу 3 (без изменения поведения) либо явно зафиксировать их в перечне изменяемых строк.
    - **Доказательство:** цитаты выше в фактических файлах; `plan.md:1281–1283` перечисляет только `AdminPanelEnvironmentSource.cs (только комментарий)`; `:1400–1408` говорит обновить только комментарий строки 25 `Program.cs`.

13. **[Низкая] `PanelTlsLoader` в телеметрии назван «фиксированным warning без значений», но существующий шаблон логирует `{Reason}`=`e.Message`**
    - **Где:** `plan.md:588–591,1344–1346,1854`; фактический `src/DataCluster.AdminPanel.Api/Https/PanelTlsLoader.cs:55–58`.
    - **Почему дефект:** план требует сохранить существующий warning-текст и одновременно в §10 утверждает, что это фиксированный warning без значений. Фактический шаблон — `logger.LogWarning("panel TLS material is broken — HTTPS certificate is not published: {Reason}", e.Message);`; он не фиксированный и содержит `e.Message`. Если план требует «без значений», нужно явно менять шаблон; если сохраняет существующий — §10/§12 о секретах должны это отражать. Иначе исполнитель не знает, какое из двух требований выполнять, а телеметрия неточна.
    - **Правка:** выбрать одно: (а) оставить существующий `{Reason}` и исправить формулировку §10/§4.5; или (б) явно заменить warning на фиксированный текст без `e.Message` и обновить тест/ожидания.
    - **Доказательство:** `PanelTlsLoader.cs:55–58` — `logger.LogWarning("panel TLS material is broken — HTTPS certificate is not published: {Reason}", e.Message);`; `plan.md:589–590` — «предупреждение фиксированным текстом без значений (существующий текст сохранить)»; `plan.md:1854` — «`PanelTlsLoader` — прежний фиксированный warning без значений».

## 8. Непроверенное

- Сборка `src/DataCluster.slnx` в Release, юнит-серии, `DataCluster.E2ePrepare`, интеграционные серии AdminPanel/EtcdNode и `npm run build` не запускались; утверждения о CS0234/CS0105/невалидном JSON и достижимости гейтов сделаны чтением кода и текста плана, не фактическим запуском.
- Фактические baseline-счётчики 122/9, 126/511/70/82/28/111, 93/0/0 и Release 0/0 взяты из принятого `stage-10/review.md`/`task-6-report.md` и не перепроверялись на текущем HEAD.
- `stage-10/post-merge-report.md` в worktree отсутствует; его содержание не сверялось.
- Параллельный трек A и его worktree не читались; проверка ограничена перечнем путей и текстом плана.
- Реальный контур EtcdNode + панель в docker, реальный redaction ответа, живой e-services env, приёмочный прогон панели старта — этап 13/вне стадии планирования; не проверялись.
- Реализация `AdminPanelDataGateway`/`AdminPanelApiParser`/новых fake-маршрутов ещё не существует; их компиляция и поведение проверены только по описанию плана и типам базы.

## 9. Итог для лида

**Блокеры есть:** Критично 3, Высокая 2, Средняя 4, Низкая 4, NIT 0 (всего 13). Открытые пункты: N1 (`SnapshotBuilder.cs` оставлен с `using Shared.Etcd.Client`), N2 (`appsettings.json`: неверная инструкция удаления ломает JSON), N3 (`01-architecture.md` §4 всё ещё говорит, что хэш — ключ etcd), N4 (гейт §11.6 требует пустой diff `AdminPanelEnvironmentSource.cs`), N5 (grep `Body` запрещает `parse(response.Body)`), N6–N13 (неполный канон 02/03, неверные ссылки csproj, дублирующий using в парсерах, неточные ожидания TDD/телеметрии, устаревшие комментарии).
