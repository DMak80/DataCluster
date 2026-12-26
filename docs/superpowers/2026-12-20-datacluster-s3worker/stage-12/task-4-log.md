# Этап 12, задача 4: SPA — управление воркерами и отображение фактов сертов — лог исполнения

Worktree: `.worktrees/feat-s3worker-stage-12`, ветка `feat-s3worker-stage-12`, HEAD `9348847` (канон задачи 1 принят и закоммичен).
План: `stage-12/plan.md` (задача 4, шаги 1–5), канон: `arch/adminpanel/03-panels.md`, `arch/adminpanel/processes/n-worker-server-cert-ui.md`.
Объём: только `frontend/src/api/dto.ts`, `frontend/src/api/queries.ts`, `frontend/src/pages/WorkersPage.tsx` (modify), `frontend/src/utils/workerManagement.ts`, `frontend/src/utils/workerManagement.test.ts` (create). Шаг 5 (коммит) не выполняется — коммитит лид этапа.

## Чек-лист по шагам 1–5

- [x] Шаг 1 (красная фаза — тесты): создать `frontend/src/utils/workerManagement.test.ts` (4 `it`)
- [x] Шаг 2 (красная фаза — ожидаемое падение): `npm run test` → FAIL `Cannot find module './workerManagement'`, 4 теста failed; полный вывод в `stage-12/logs/`
- [x] Шаг 3 (зелёная фаза — минимальная реализация): `workerManagement.ts`, `dto.ts`, `queries.ts`, `WorkersPage.tsx`
- [x] Шаг 4 (зелёная фаза — проверка): отдельными командами `npm run test`, `npm run typecheck`, `npm run build`; полный вывод в `stage-12/logs/`
- [ ] Шаг 5 (коммит) — НЕ выполняется по заданию (коммитит лид этапа)
- [x] Правки по ревью кода (`stage-12/review.md`, N1–N3) и повторный прогон трёх команд

## Результаты по шагам

### Шаг 1

Создан `frontend/src/utils/workerManagement.test.ts` с 4 `it` по шагу 1 плана: `parseCountInput` (валидные `"0"`, `"3"`, отказ `""`, `"-1"`, `"1.5"`, `"abc"`, `"9007199254740992"`), `certSummary` (`get`/`generated:true`/`items:[]` → `"все контейнеры обеспечены сертами"`), `certSummary` (`get`/`generated:false` → `"требуется генерация"`, `post`/`generated:true` → `"выпущено >=1 серта"`), нормализация пробелов (`" 2 " → 2`).

### Шаг 2

В worktree отсутствовал `frontend/node_modules`: первый прогон `CI=true npm run test` дал `sh: vitest: command not found`, `EXIT=127` (`stage-12/logs/task4-step2-red-test.log`, перезаписан ниже). Выполнен инфраструктурный prerequisite `npm ci` по существующему `package-lock.json` (`stage-12/logs/task4-npm-ci.log`, `EXIT=0`, 103 пакета; предупреждение npm об install-scripts `esbuild`/`fsevents` не помешало запуску vitest).

Красный прогон `CI=true npm run test` (`stage-12/logs/task4-step2-red-test.log`, `EXIT=1`): `FAIL src/utils/workerManagement.test.ts` — `Error: Cannot find module './workerManagement' imported from .../frontend/src/utils/workerManagement.test.ts`; `Test Files 1 failed | 4 passed (5)`, `Tests 9 passed (9)` (базовые 4 файла / 9 тестов; 4 новых теста не собраны из-за отсутствия модуля). Причина падения ожидаемая — модуль `workerManagement.ts` ещё не создан.

### Шаг 3

Минимальная реализация по шагу 3 плана:

- `frontend/src/utils/workerManagement.ts` (create): `parseCountInput(raw)` — `trim`, `/^\d+$/`, `Number.isSafeInteger`, `>= 0`, иначе `null`; `certSummary(response, mode)` — при `mode='get'`: `generated=true` → «все контейнеры обеспечены сертами» (`true` при пустом `items`), `generated=false` → «требуется генерация»; при `mode='post'`: `generated=true` → «выпущено >=1 серта», `generated=false` → «выпуск не требовался» (семантики POST/GET разделены по `processes/n-worker-server-cert-ui.md` §3).
- `frontend/src/api/dto.ts` (modify): `WorkerType = 'etcdnode' | 's3worker'`, `WorkerCountResponseDto`, `WorkerAddressStatusItemDto`, `WorkerAddressesResponseDto`, `WorkerServerCertItemDto` (`updated_unix?: number`), `WorkerServerCertResponseDto`, `ActiveWorkerAddressItemDto`, `ActiveWorkerAddressesResponseDto` — все поля в `snake_case` по `arch/adminpanel/03-panels.md` §2.
- `frontend/src/api/queries.ts` (modify): 5 функций через `apiFetch` (SSRF-guard `assertSameOriginRelativePath`) с относительными путями: `putWorkerCount`, `getWorkerAddresses`, `getActiveWorkerAddresses`, `getWorkerServerCert`, `postWorkerServerCert`.
- `frontend/src/pages/WorkersPage.tsx` (modify): добавлена секция «Управление воркерами» с компонентом `WorkerManagementSection` для каждого типа `['etcdnode','s3worker']` — поле количества + кнопка «Задать количество» (`putWorkerCount`, затем инвалидация `['worker-addresses', type]`), таблица `instance/address/status/leader/last_seen_unix` (`getWorkerAddresses`), кнопки «Проверить серты» (`getWorkerServerCert`) и «Сгенерировать серты» (`postWorkerServerCert`), таблица по-контейнерных фактов `instance/generated/updated_unix`, строка «Закрытый ключ и главный CA не отдаются»; удалён текст «Серты не выпускаются из панели»; ошибки 400/404/409/503 отображаются в `<Alert color="red">` через `ApiError` без сброса cookie-сессии (401-редирект в `apiFetch` не срабатывает).

### Шаг 4

Отдельные фоновые команды в `frontend`, полный вывод в `stage-12/logs/` (таймауты ожидания ≤ 30 с, env-префикс `CI=true`):

1. `CI=true npm run test` → `stage-12/logs/task4-step4-test.log`, `EXIT=0`: `Test Files 5 passed (5)`, `Tests 13 passed (13)` = базовые 9 + 4 новых, `Failed: 0`, скипов нет.
2. `CI=true npm run typecheck` → `stage-12/logs/task4-step4-typecheck.log`, `EXIT=0` (без ошибок).
3. `CI=true npm run build` → `stage-12/logs/task4-step4-build.log`, `EXIT=0`: `✓ 966 modules transformed`, `✓ built in 260ms`; предупреждение Vite о размере чанка > 500 kB не является ошибкой. Сборка перезаписала отслеживаемый `src/DataCluster.AdminPanel.Api/wwwroot/index.html` (другой hash бандла) — файл восстановлен из HEAD (`git checkout --`), чтобы не затрагивать `src/**` вне задачи; `wwwroot/assets/` игнорируется `.gitignore`.

Проверки по коду: «Серты не выпускаются из панели» в `WorkersPage.tsx` отсутствует; строка «Закрытый ключ и главный CA не отдаются» присутствует; 5 путей `/api/workers/...` совпадают с таблицей задачи 1.

### Шаг 5

Не выполняется по заданию: коммитит лид этапа.

## Правки по ревью кода (N1–N3)

Ревью `stage-12/review.md`: «правки нужны, блокеров нет», Средняя 2 / Низкая 1. Канон `arch/adminpanel/**` не правился.

- **N1 (Средняя) — исправлено.** `frontend/src/pages/WorkersPage.tsx`: badge по-контейнерного факта теперь зависит от `cert.mode`: при `'get'` — «обеспечен»/«отсутствует» (зелёный/красный), при `'post'` — «выпущен»/«без выпуска» (зелёный/серый). POST-факт `generated=false` (`CERT_IDEMPOTENT`) больше не трактуется как отсутствие серта.
- **N2 (Средняя) — исправлено.** `frontend/src/utils/workerManagement.test.ts`: в 3-й `it` добавлен ассерт `certSummary({ type: 's3worker', generated: false, items: [{ instance: 's3worker-a', generated: false }] }, 'post') === 'выпуск не требовался'`.
- **N3 (Низкая) — исправлено.** `frontend/src/pages/WorkersPage.tsx`: в `WorkerManagementSection` добавлен `useQuery` на `getActiveWorkerAddresses(type)` и блок «Активные адреса для канала 2» (таблица `instance`/`address`); инвалидация этого запроса после `putWorkerCount` вместе с `['worker-addresses', type]`.

Повторные проверки отдельными фоновыми командами (env-префикс `CI=true`, полный вывод в `stage-12/logs/`, ожидание ≤ 30 с):

1. `CI=true npm run test` → `stage-12/logs/task4-reviewfix-test.log`, `EXIT=0`: `Test Files 5 passed (5)`, `Tests 13 passed (13)`, `Failed: 0`, скипов нет.
2. `CI=true npm run typecheck` → `stage-12/logs/task4-reviewfix-typecheck.log`, `EXIT=0`.
3. `CI=true npm run build` → `stage-12/logs/task4-reviewfix-build.log`, `EXIT=0`: `✓ 966 modules transformed`, `✓ built in 152ms` (предупреждение Vite о размере чанка > 500 kB не является ошибкой). Сборка снова перезаписала отслеживаемый `src/DataCluster.AdminPanel.Api/wwwroot/index.html` — восстановлен из HEAD (`git checkout --`), `git status` по `frontend/` и `wwwroot/` показывает только 5 файлов задачи.

## Итог и непроверенное

Итог: задача 4 выполнена по TDD (красный прогон с ожидаемым `Cannot find module './workerManagement'` → зелёная минимальная реализация → `npm run test` / `npm run typecheck` / `npm run build` — `EXIT=0`), замечания ревью N1–N3 закрыты, повторные прогоны всех трёх команд `EXIT=0`. Изменены ровно 5 файлов задачи; шаг 5 (коммит) не выполнялся.

Непроверенное:
- Интеграция с реальным REST API панели в браузере / живой сессией не проверялась (только unit-тесты чистых функций, typecheck и сборка SPA); сетевые коды 400/404/409/503 в UI не прогонялись на живом бэкенде.
- Оформление UI визуально не проверялось.
- Нестабильных тестов не обнаружено (`TESTS.md` §5 не потребовалась).
- Соответствие фронтенда фактическому бэкенду задач 2–3 (код 5 эндпоинтов на момент первого ревью отсутствовал) и повторное ревью после правок не проверялись в рамках этой задачи.
