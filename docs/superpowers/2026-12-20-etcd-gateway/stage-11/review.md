# Итоговое повторное ревью кода: задача 2 этапа 11 — SnapshotRefresher, модели снапшота на API-данных, маршруты `/api/admin-panel/*` в FakeEtcdNodeAgent

- **Вид ревью:** код, повторное (проверка только закрытия N4; N1–N3 закрыты предыдущим повторным ревью; REVIEW.md §5.6/§8).
- **Дата:** 2026-12-24.
- **Что ревьюится:** правка плана по N4 — коммит лида «Этап 11: план — N4 (сниппет FakeAdminPanelBackend на ConcurrentBag)»: `docs/superpowers/2026-12-20-etcd-gateway/stage-11/plan.md`, сниппет `FakeAdminPanelBackend` в задаче 2 (строки 1259–1284). Код задачи 2 — коммит `fd01726` (исправления N1–N3, проверены в предыдущем повторном ревью).
- **Вне объёма:** уже принятые задачи 0/1/5; задачи 3/4 (коммиты `e5ab39e`/`a2283a6`); незакоммиченный `task-6-report`; `src/.idea/`; полный пересмотр реализации задачи 2 не проводится.
- **Статус:** ревью завершено.

## 1. Чек-лист повторного ревью (результаты)

- [x] F1. Проверен сниппет `FakeAdminPanelBackend` в плане задачи 2 на соответствие коду `fd01726`. — `plan.md:1260`: `using System.Collections.Concurrent;`; `plan.md:1275–1276`: `public ConcurrentBag<string[]> KeyRequests { get; } = new();` / `public ConcurrentBag<string> Routes { get; } = new();`; `plan.md:1280–1284`: пояснение про потокобезопасные коллекции и параллельные keys/members/alarms (`SnapshotRefresher`), неизменность `Keys`/статусов между тиками. Совпадает с `FakeAdminPanelBackend.cs:1,31–32` и XML-комментарием `:5–10` (код `fd01726`). **N4 исправлено.**
- [x] F2. Проверено, что остальные разделы плана и счётчики не изменились. — `plan.md:116–117`: `AdminPanel.UnitTests 122 → 160` (155 после задачи 1, 164 после 2, 165 после 3, 160 после 4), `AdminPanel.IntegrationTests 9 → 10` — без изменений; `plan.md:559–573` (§4.4 п.5, уточнение по N2) на месте, без изменений.
- [x] F3. Проверено, что код не менялся и ранее закрытые N1–N3 остаются закрытыми. — `FakeAdminPanelBackend.cs:1,31–32` соответствует `fd01726`; статусы N1–N3 из предыдущего повторного ревью подтверждены (см. §5).
- [x] F4. Сформированы таблица N1–N4, вердикт, счётчики и перечень непроверенного. — См. §4–§7.

## 2. Что сверялось

- План: `stage-11/plan.md` задача 2, сниппет `FakeAdminPanelBackend` (1256–1284), счётчики (116–117), §4.4 п.5 (559–573).
- Код: `src/tests/DataCluster.AdminPanel.IntegrationTests/FakeAdminPanelBackend.cs` (состояние после `fd01726`), ранее проверенные файлы N1–N3 (`SnapshotRefresher.cs`, `EtcdStatus.cs`, `WorkerCertParser.cs`, `SnapshotRefresherTests.cs`).
- Предыдущее повторное ревью задачи 2 (статусы N1–N3) и отчёт исполнителя `task-2-report.md:167–198`.

## 3. Метод

- Прочитаны план (сниппет N4, счётчики, §4.4 п.5) и `FakeAdminPanelBackend.cs`; сверка только по N4 и ранее закрытым N1–N3.
- Сборка, тесты, docker и git-команды ревьюером **не запускались**; использовано только чтение файлов. Всё, что требует исполнения (прогоны 160/0/0, Release 0/0, рантайм интеграции), помечено как непроверенное.

## 4. Вердикт

**Принимается.**

| Важность | Количество |
|---|---:|
| Критично | 0 |
| Высокая | 0 |
| Средняя | 0 |
| Низкая | 0 |
| NIT | 0 |

Открытых пунктов нет: N1–N3 исправлены в коде `fd01726`, N4 исправлен в плане.

**Непроверенное (чтением не подтверждается):**
- Прогон `AdminPanel.UnitTests` 160/0/0 и Release-сборка `src/DataCluster.slnx` 0/0 — по отчёту исполнителя (`task-2-report.md:191–196`); ревьюер не запускал. Статически фактов в `SnapshotRefresherTests` 15 (+1), новый факт 15 корректен и красный без правки N2.
- `AdminPanel.IntegrationTests` в рантайме (10/0/0) — исполнитель интеграционные тесты не запускал, проверена только Release-сборка (`task-2-report.md:176,198`); рантайм `ConcurrentBag`-фейка и адаптированных сценариев не подтверждён (задача 6).
- Поведение фонового цикла `SnapshotRefresher` с живым API EtcdNode — только по коду.

## 5. Проверка пунктов предыдущего ревью (N1–N4)

| Пункт | Статус | Доказательство (файл:строка) |
|---|---|---|
| N1. Несинхронизированные `List<T>` `Routes`/`KeyRequests` в `FakeAdminPanelBackend` | **Исправлено** | `FakeAdminPanelBackend.cs:1,31–32`: `using System.Collections.Concurrent;`, `ConcurrentBag<string[]> KeyRequests`, `ConcurrentBag<string> Routes`; `FakeEtcdNodeAgent.cs:104,118,150,167` — `.Add(...)` на потокобезопасных коллекциях; проверки `Contain(...)` в `AdminPanelApiIntegrationTests.cs:31–36,61,66`, `WorkerApiIntegrationTests.cs:50` совместимы и не ослаблены. |
| N2. `keys.Value.Errors` не участвовали в `TickUnchanged` — `ParseErrors` мог остаться устаревшим | **Исправлено** | `SnapshotRefresher.cs:37,143,207,273–281,293–308`: `_lastKeyErrors`, передача `keys.Value.Errors` в `RememberTick`/`TickUnchanged`, сравнение `keyErrors.SequenceEqual(_lastKeyErrors)`; факт 15 `RedactionErrorAppearsOrDisappears_RebuildsSnapshot` (`SnapshotRefresherTests.cs:465–504`); план `plan.md:562–571,1131–1134,1247–1255`. |
| N3. Устаревшие комментарии `EtcdStatus.cs:14` и `WorkerCertParser.cs:16` | **Исправлено** | `EtcdStatus.cs:14`: `Результат GET /api/admin-panel/cluster/maintenance (или ошибки транспорта).`; `WorkerCertParser.cs:16`: `PanelKey ключа /workers/api_tls/&lt;name&gt; → публичные метаданные серта.` |
| N4. Сниппет `FakeAdminPanelBackend` в плане показывал `List<T>` вместо `ConcurrentBag<T>` | **Исправлено** | `plan.md:1260`: `using System.Collections.Concurrent;`; `plan.md:1275–1276`: `public ConcurrentBag<string[]> KeyRequests { get; } = new();` / `public ConcurrentBag<string> Routes { get; } = new();`; `plan.md:1280–1284` — пояснение потокобезопасности; соответствует `FakeAdminPanelBackend.cs:1,31–32`. |

## 6. Новые пункты

Нет.

## 7. Итог

- Все пункты задачи 2 закрыты: N1, N2, N3 — исправлены кодом `fd01726`; N4 — исправлен планом. Открытых пунктов нет.
- Счётчики: Критично 0, Высокая 0, Средняя 0, Низкая 0, NIT 0.
- Задача 2 может быть принята: правки N1–N3 в границах задачи 2, план синхронизирован с кодом; прогоны сборки/тестов и рантайм интеграции ревьюером не проверялись (см. §4).
