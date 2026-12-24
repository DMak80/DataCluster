# Задача 3 — Настройки/auth/HTTPS из env, удаление etcd-клиента из production панели

## Шапка

- Трек: B — AdminPanel, ветка `feat-adminpanel`
- Worktree: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`
- Базовый HEAD: `3d1e3d1` (задачи 0, 5, 1, 2 закоммичены лидом)
- План: `docs/superpowers/2026-12-20-etcd-gateway/stage-11/plan.md`, строки 1400–1709
- Артефакты/логи: `/tmp/datacluster-stage11-checks/`
- Статус: выполнено (коммит — лид)

## Чек-лист

- [x] Прочитаны обязательные правила и план (§1–§6, §11 в части задачи)
- [x] Зафиксировано исходное состояние worktree/HEAD
- [x] TDD: красная фаза (до реализации) — зафиксировано
- [x] Реализация по плану задачи 3
- [x] TDD: зелёная фаза — Release-сборка
- [x] TDD: зелёная фаза — юнит-тесты AdminPanel.UnitTests (164 passed / 0 failed / 0 skipped)
- [x] Проверка изменённых файлов (только разрешённые)
- [x] Отчёт заполнен

## 1. Входные данные и правила

Прочитаны: `AGENTS.base.md`, `TASKS.md` (§5, §7), `TESTS.md`, `REVIEW.md`,
`AGENTS.md` worktree, план этапа 11 (§1–§6, задача 3 строки 1404–1712, §11).
Работа ведётся только в worktree
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-adminpanel`.
Логи — в `/tmp/datacluster-stage11-checks/`. Коммиты не делаются.

## 2. Исходное состояние

`git rev-parse HEAD` = `3d1e3d1c2fde3f1b6e4eb00115766ca776a46962` (задача 2
закоммичена лидом). `git status --short` до правок:
`M docs/.../stage-11/review.md` (параллельное ревью задачи 2 — не трогать),
`?? docs/.../stage-11/task-3-report.md` (этот отчёт). Лог:
`/tmp/datacluster-stage11-checks/task3-git-initial.log`.

## 3. Красная фаза (TDD)

Сначала изменены только тесты (unit-тесты из списка плана и три интеграционных
файла), production-код не трогался. Команда сборки unit-тестов (полный лог —
`/tmp/datacluster-stage11-checks/task3-red-build-unit.log`):

```
NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=... dotnet build src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release
```

Результат: `EXIT=1`, `Ошибок: 1`, `Предупреждений: 0`; компилятор остановился
на первом же отсутствующем типе:
`PanelTlsLoaderTests.cs(9,40): error CS0246: Не удалось найти тип или имя
пространства имен "PanelTlsOptions"`. Тесты не запускались — проект не
собирается. Это подтверждает, что новые тесты требуют реализации
`PanelTlsOptions` (остальные ожидаемые планом ошибки компилятор не успел
показать из-за остановки на декларации нового типа).

## 4. Реализация

Выполнены шаги 1–14 плана:
- создан `src/DataCluster.AdminPanel.Api/Https/PanelTlsOptions.cs`
  (`[Config("AdminPanel:Tls")]`, `Cert`/`Key`);
- `Auth/AuthOptions.cs` — добавлено `PasswordHash` с
  `[ConfigurationKeyName("password_hash")]`;
- `Auth/AdminAuthenticator.cs` — конструктор с `IOptions<AuthOptions>`,
  хэш из `AuthOptions.PasswordHash`, сеть из `PanelSettingsStore`;
- `Https/PanelTlsLoader.cs` — читает `PanelTlsOptions` из env один раз при
  старте (`ExecuteAsync` → `LoadOnce()` → `Task.CompletedTask`), без
  `EtcdOptions`/`PanelSettingsStore`/`PeriodicTimer`;
- `Configuration/AdminPanelEnvironmentSource.cs` — обновлён только XML-комментарий;
- `Program.cs` — убран `using DataCluster.Shared.Etcd.Client;`, удалён блок
  `AddHttpClient<EtcdGateway>`/`IEtcdGateway`, добавлена регистрация
  `Configure<PanelTlsOptions>(GetSection("AdminPanel:Tls"))`, обновлены
  комментарии;
- `appsettings.json` — удалён `RequestTimeoutSeconds` и запятая;
- `SnapshotBuilder.cs` — удалён `using DataCluster.Shared.Etcd.Client;`;
- `EtcdOptions.cs` — оставлен только `RefreshIntervalSeconds = 3`;
- `Settings/PanelSettingsSnapshot.cs`, `PanelSettingsParser.cs`,
  `PanelSettingsRefresher.cs` — перевод на `PanelKey?`/`IAdminPanelDataGateway`,
  единственный префикс `/settings/docker/network`;
- `DataCluster.AdminPanel.Etcd.csproj` — удалена ссылка на `Shared.Etcd`,
  обновлён комментарий; `DataCluster.AdminPanel.IntegrationTests.csproj` —
  добавлена прямая ссылка на `Shared.Etcd` для тестового харнесса;
- юнит-тесты и интеграционные тесты приведены к новой схеме (см. §3 и §6).
- `Core.csproj` уже без ссылки на `Shared.Etcd` (задача 2), не менялся.

Grep-проверка после реализации: `/tmp/datacluster-stage11-checks/task3-grep-after-impl.log`.

## 5. Зелёная фаза

Сборка Release всего решения (`src/DataCluster.slnx`), полный лог —
`/tmp/datacluster-stage11-checks/task3-build-release.log`:

```
NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage11-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage11-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage11-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release
```

Фактический итог (строки 30–35 лога): `Сборка успешно завершена.`,
`Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`; собраны все проекты, включая
`DataCluster.AdminPanel.UnitTests` и `DataCluster.AdminPanel.IntegrationTests`.

Юнит-тесты AdminPanel (`--no-build`, отдельная команда), полный лог —
`/tmp/datacluster-stage11-checks/task3-unit-adminpanel.log`:

```
NUGET_HTTP_CACHE_PATH=... NUGET_PLUGINS_CACHE_PATH=... NUGET_SCRATCH=... DOCKER_CONFIG=... DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build
```

Фактический итог: `Passed!  - Failed:     0, Passed:   164, Skipped:     0,
Total:   164, Duration: 3 s - DataCluster.AdminPanel.UnitTests.dll (net11.0)`,
`EXIT=0`. Ожидаемый счётчик 164/0/0 подтверждён.

## 6. Итоговая проверка

Лог `/tmp/datacluster-stage11-checks/task3-grep-after-impl.log`:
- grep `DataCluster.Shared.Etcd|IEtcdGateway|EtcdGateway|EtcdEndpointFailover|EtcdUnreachableException`
  по `src/DataCluster.AdminPanel.Api`, `.Core`, `.Etcd` (`*.cs`, `*.csproj`) —
  пусто (`EXIT1=1`);
- grep `RequestTimeoutSeconds|AdminPanel:Etcd:Endpoints|ADMINPANEL_ETCD__ENDPOINTS`
  по `src/DataCluster.AdminPanel.*`, `src/tests/DataCluster.AdminPanel.*`,
  `arch/adminpanel` (`*.cs`, `*.json`, `*.md`) — пусто (`EXIT2=1`);
- grep `PasswordHashValid|PanelCertPem|PanelKeyPem` по production-панели и
  unit-тестам — пусто (`EXIT3=1`).

Лог `/tmp/datacluster-stage11-checks/task3-final-checks.log`:
- `git diff --name-status HEAD -- src` — ровно файлы, перечисленные в задаче 3
  плана: 12 изменённых production-файлов + новый
  `src/DataCluster.AdminPanel.Api/Https/PanelTlsOptions.cs`, 9 unit-тестов,
  4 integration-теста; других изменений в `src/` нет;
- `git status --short` — только эти файлы + новый `task-3-report.md` +
  `review.md` (параллельное ревью задачи 2, не трогались);
- `git diff --check` — пусто (`EXIT_CHECK=0`);
- `AdminPanelEnvironmentSource.cs` — изменён только XML-комментарий
  (`EXIT_ENV_NONCOMMENT=1`, не-комментарных строк нет);
- `appsettings.json` — валидный JSON, в `AdminPanel:Etcd` только
  `RefreshIntervalSeconds` (`EXIT_JSON=0`); diff удаляет
  `RequestTimeoutSeconds` и запятую предыдущей строки;
- маркеров `Skip` в изменённых тестах нет (`EXIT_SKIP=1`);
- `TODO/FIXME` в добавленных строках `src` нет (`EXIT_TODO=1`).

Счётчики юнит-тестов: 163 до задачи → 164 после (`PanelSettingsRefresherTests`
+1 факт, `PanelSettingsParserTests` −1 факт, `ApiOptionsTests` +1 факт), как в
плане.

## 7. Замечания и непроверенное

- Красная фаза фактически дала только первую ошибку компилятора
  `CS0246 PanelTlsOptions` (сборка остановилась на декларации нового типа);
  остальные ожидаемые планом ошибки (`AuthOptions.PasswordHash`,
  конструктор `AdminAuthenticator`, `StubSettingsDataGateway`) в логе не
  появились — это расхождение формы лога, не смысла: проект не собирался,
  тесты не запускались.
- Тяжёлые прогоны по указанию лида не запускались: интеграционные тесты
  `AdminPanel.IntegrationTests` (проект собран, но прогон не выполнялся —
  план в зелёной фазе задачи 3 упоминает 9/0/0, фактически не проверено),
  `DataCluster.E2ePrepare`, compose-приёмка и регрессия
  `EtcdNode.IntegrationTests` — зона задачи 6. Не проверено.
- Прочие юнит-серии решения не запускались (зона задачи 6); Release-сборка
  всего решения прошла 0/0.
- Коммиты не делались.
