# Задача 5 — Frontend: удалить кнопку/вызов рестарта (этап 11, трек B)

- Ветка/worktree: `feat-adminpanel` — `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`
- Исполнитель: субагент `s11t5`
- Дата начала: 2026-12-24
- Статус: выполнено

## Чек-лист

- [x] Прочитаны правила (`AGENTS.base.md`, `TASKS.md` §5/§7, `TESTS.md`, `REVIEW.md`, `AGENTS.md` worktree) и план этапа 11 (задача 5, §1–§7, §11)
- [x] TDD: grep-проверки красные (до правок)
- [x] Правки только в `frontend/src/api/queries.ts` и `frontend/src/pages/WorkersPage.tsx`
- [x] TDD: grep-проверки зелёные (после правок)
- [x] `npm run build` в `frontend/` (лог `/tmp/datacluster-stage11-task5-frontend-build.log`)
- [x] Отчёт дописан, коммит не делался

## Исходные данные и план

Прочитаны: `AGENTS.base.md`, `TASKS.md` (§5, §7), `TESTS.md`, `REVIEW.md`, `AGENTS.md` worktree; план этапа 11: §1–§7 (цель/границы, что не делается, исходное состояние, контрактные решения §4 в части frontend, §5 спека→задача, §6 задача 5, §7 порядок/параллельность) и §11 (гейты, включая 11.1 grep-гейты frontend, 11.4 `E2ePrepare`).

Факт на ветке `feat-adminpanel`: HEAD `06c2235` (задача 0 канона закоммичена лидом), `git status --short` до правок — только untracked отчёты `task-1-report.md` и `task-5-report.md` (созданный каркас этого отчёта). Лог: `/tmp/datacluster-stage11-task5-git-status-before.log`.

Фактическое состояние файлов совпадает с планом:
- `frontend/src/api/queries.ts:58–60` — `restartEtcdNode`;
- `frontend/src/pages/WorkersPage.tsx:2` — импорт `Modal`; `:3` — импорт `restartEtcdNode`; `:11` — `pendingRestart`; `:23–31` — `restart(id)`; `:58` — последний пустой `<Table.Th />`; `:73–77` — `<Table.Td>` с кнопкой «Рестарт»; `:111–128` — `<Modal ... title="Подтвердите рестарт">`.

## TDD: красная фаза (grep до правок)

Команда (workdir — корень worktree):
```
grep -rn 'restartEtcdNode\|/restart\|Подтвердите рестарт' frontend/src > /tmp/datacluster-stage11-task5-grep-red.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-task5-grep-red.log
```
Результат (`/tmp/datacluster-stage11-task5-grep-red.log`):
```
frontend/src/api/queries.ts:58:export async function restartEtcdNode(id: string): Promise<void> {
frontend/src/api/queries.ts:59:  await apiFetch<void>(`/api/workers/etcdnode/${encodeURIComponent(id)}/restart`, { method: 'POST' });
frontend/src/pages/WorkersPage.tsx:3:import { effectiveConfig, restartEtcdNode, useWorkers } from '../api/queries';
frontend/src/pages/WorkersPage.tsx:26:      await restartEtcdNode(id);
frontend/src/pages/WorkersPage.tsx:111:      <Modal opened={pendingRestart !== null} onClose={() => setPendingRestart(null)} title="Подтвердите рестарт">
EXIT=0
```
Совпадает с ожиданием плана: найдены `queries.ts:58–59` и `WorkersPage.tsx:3,26,111`, exit 0.

## Правки

Изменены только два файла плана:
1. `frontend/src/api/queries.ts` — удалена функция `restartEtcdNode` (строки 58–60 до правок); `putEtcdConfig` и `effectiveConfig` не тронуты.
2. `frontend/src/pages/WorkersPage.tsx`:
   - импорт `Modal` убран из `@mantine/core` (остались `Alert, Badge, Button, Card, Code, Group, Stack, Table, Text, Title`);
   - из импорта `../api/queries` убран `restartEtcdNode` (остались `effectiveConfig, useWorkers`);
   - удалены состояние `pendingRestart` и функция `restart(id)`;
   - в `<Table.Thead>` убран последний пустой `<Table.Th />` (остались Инстанс, URL, Uptime, Health, Серт);
   - удалена `<Table.Td>` с кнопкой «Рестарт»;
   - удалён `<Modal ... title="Подтвердите рестарт">...</Modal>` целиком (вместе с текстом про docker-политику).
   Сохранены: `mutationGate`, кнопка «Эффективный конфиг» (`disabled={!gate.enabled}`), предупреждение `gate.reason`, блок «Серты», `applyStatus` и бейдж `pending-restart`/«требуется перезапуск».
Не менялись: `frontend/src/api/dto.ts`, `frontend/src/utils/workerApplyStatus.ts`, `frontend/package.json`, `package-lock.json`, `vite.config.*`, backend.

## TDD: зелёная фаза (grep после правок)

Команды и полный вывод (`/tmp/datacluster-stage11-task5-grep-green.log`):
```
=== 1) grep -rn 'restartEtcdNode\|/restart\|Подтвердите рестарт' frontend/src ===
EXIT=1
=== 2) grep -n 'Modal\|restartEtcdNode\|pendingRestart' frontend/src/pages/WorkersPage.tsx frontend/src/api/queries.ts ===
EXIT=1
=== 3) grep -n 'export async function effectiveConfig\|putEtcdConfig' frontend/src/api/queries.ts ===
54:export async function putEtcdConfig(nodes: number): Promise<{ nodes: number }> {
58:export async function effectiveConfig(): Promise<unknown> {
EXIT=0
=== 4) git diff --name-only ===
docs/superpowers/2026-12-20-etcd-gateway/stage-11/review.md
frontend/src/api/queries.ts
frontend/src/pages/WorkersPage.tsx
EXIT=0
```
Итог: оба запрещающих grep пусты (exit 1), обе функции `putEtcdConfig`/`effectiveConfig` на месте. Повторная финальная проверка после сборки/отката сгенерированного файла — `/tmp/datacluster-stage11-task5-final-check.log`: grep 1 и 2 — exit 1, `git diff --check` — exit 0.

## Сборка

Команда в `frontend/` (workdir — `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel/frontend`):
```
npm run build > /tmp/datacluster-stage11-task5-frontend-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage11-task5-frontend-build.log
```
Результат (`/tmp/datacluster-stage11-task5-frontend-build.log`): `EXIT=0`; `tsc --noEmit -p tsconfig.app.json && tsc --noEmit -p tsconfig.node.json` — ошибок TypeScript нет; `vite v8.2.2` — `✓ 965 modules transformed`, `✓ built in 184ms`. Единственное предупреждение Vite — информационное `Some chunks are larger than 500 kB after minification` (размер JS 590.17 kB), не ошибка сборки.

Побочный эффект сборки: `vite build` пишет в `../src/DataCluster.AdminPanel.Api/wwwroot/`; отслеживаемый git файл `src/DataCluster.AdminPanel.Api/wwwroot/index.html` изменил ссылку на ассет (`index-DnU3vIbd.js` → `index-CyKTt7Rc.js`, лог `/tmp/datacluster-stage11-task5-wwwroot-diff.log`). Чтобы не выходить за рамки задачи 5 (правки только двух frontend-файлов + отчёт), этот сгенерированный tracked-файл возвращён к HEAD командой `git checkout -- src/DataCluster.AdminPanel.Api/wwwroot/index.html` (EXIT=0, лог `/tmp/datacluster-stage11-task5-revert-wwwroot.log`). Каталог `src/DataCluster.AdminPanel.Api/wwwroot/assets/` остаётся git-ignored (`!!`), в дифф не входит.

## Замечания / непроверенное

- В `git status --short` после работы видны чужие параллельные изменения, мной не вносившиеся: `M docs/superpowers/2026-12-20-etcd-gateway/stage-11/review.md`, untracked `docs/.../stage-11/task-1-report.md`, untracked `src/tests/DataCluster.AdminPanel.UnitTests/Api/`. Я их не трогал.
- `.NET`-сборка и backend-тесты не запускались (по указанию — параллельно идёт задача 1; счётчики 142/10 в задаче 5 не проверяются). `DataCluster.E2ePrepare` и финальный гейт — задача 6.
- Живое отображение страницы «Воркеры» в браузере не проверялось; проверены компиляция/сборка и grep-состав. `npm run build` подтверждает отсутствие ошибок TypeScript и успешную Vite-сборку.
- Коммит не делался (коммитит лид).
