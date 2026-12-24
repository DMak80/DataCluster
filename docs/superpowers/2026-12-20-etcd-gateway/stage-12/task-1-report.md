# Этап 12, задача 1 — отчёт исполнителя

Дата: 2026-12-24. Ветка: `feat-etcd-gateway`, worktree
`/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-etcd-gateway`,
HEAD на начало работы `9abb4eb`. Задача: «AdminPanel-интеграция:
`EtcdContainerFixture` в роли seed и regression-тест» (план
`stage-12/plan.md`, §6 задача 1, §4.1–§4.2). Коммиты не делались.

## Что сделано

- Изменён `src/tests/DataCluster.AdminPanel.IntegrationTests/EtcdContainerFixture.cs`
  (26 вставок / 3 удаления):
  - добавлена `private const string EtcdTestPassword = "<тестовое значение,
    в отчёте не приводится>";`;
  - `_gateway` создаётся `CreateGateway()`; `CreateGateway()` — новый
    `EtcdCredentialStore` с `credentials.Set("root", EtcdTestPassword)` и
    `new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(3) }, credentials)`;
  - `public EtcdGateway NewGateway() => CreateGateway();` (имя и сигнатура
    сохранены; шлюз теперь credentialed);
  - `InitializeAsync`: `WaitReadyAsync(); EnableAuthAsync(CancellationToken.None);
    SeedAsync();` — auth включается до записи ключей; `WaitReadyAsync` оставлен
    raw maintenance status без auth;
  - добавлен `EnableAuthAsync`: `AuthUserAddAsync(Endpoint, "root", EtcdTestPassword, ct)`
    → `AuthUserGrantRoleAsync(Endpoint, "root", "root", ct)` → `AuthEnableAsync(Endpoint, ct)`,
    каждый результат проверяется `IsSuccess.Should().BeTrue(error?.Message)`;
  - обновлён XML-комментарий класса: харнесс исполняет роль seed, auth до
    записи ключей конфигурации;
  - `SeedAsync` (те же 16 ключей и значения), `PutAsync`, `DeleteKeyAsync`,
    `AssertOnlyWrittenKeysAsync`, `DisposeAsync`, `PanelFactory`,
    `EnsureRefreshedAsync`, `Keys`, `Password`, сертификаты, порты/имена/бюджеты
    и teardown не менялись.
- Создан `src/tests/DataCluster.AdminPanel.IntegrationTests/SeedHarnessIntegrationTests.cs`:
  один `[Fact]` `HarnessSeed_EnablesAuth_AnonymousRejected_CredentialsAccepted`;
  анонимный `new EtcdGateway(http)` получает отказ (`IsSuccess == false`,
  `Error` — `EtcdHttpException` с `IsAuthError == true`); credentialed
  `fixture.NewGateway()` успешно читает `/etcd/config`; ошибка помечает
  фикстуру через `fixture.MarkFailed()` и пробрасывается. Явных `using` нет —
  используются глобальные using проекта.
- Правок вне разрешённых файлов задачи (кроме этого отчёта) нет. `git status`:
  `M EtcdContainerFixture.cs`, новый `SeedHarnessIntegrationTests.cs`, этот
  отчёт; предсуществующие untracked `stage-12/review.md` и `src/.idea/` не
  тронуты. `git diff --check` — пусто (EXIT=0). `git diff` содержит только
  разрешённые изменения фикстуры. Полный лог проверок:
  `/tmp/datacluster-stage12-checks/task1-final-checks.log` (строка с значением
  тестового пароля в этом вспомогательном логе замаскирована `<REDACTED>`;
  основные логи сборки/тестов значения пароля не содержат).

## Красная фаза (TDD RED)

Сначала создан только `SeedHarnessIntegrationTests.cs` (1 `[Fact]`), фикстура
не менялась.

- Сборка (отдельная команда):
  `dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release`
  (env-префикс §11.0) — `Сборка успешно завершена`, `Предупреждений: 0`,
  `Ошибок: 0`, `EXIT=0`; полный лог:
  `/tmp/datacluster-stage12-checks/task1-red-build.log`.
- Прогон (отдельная команда, `--no-build`):
  `dotnet test ... -c Release --no-build --filter "FullyQualifiedName~SeedHarnessIntegrationTests"`
  — `Failed! - Failed: 1, Passed: 0, Skipped: 0, Total: 1, Duration: 58 ms`,
  `EXIT=1`; полный лог:
  `/tmp/datacluster-stage12-checks/task1-red.log`.
- Фактическая причина падения (строка 6 лога):
  `Expected denied.IsSuccess to be False because etcd requires credentials after the harness seed, but found True.`
  — на базе etcd без auth, анонимный `RangeAsync` успешен; падение именно
  по ожидаемой причине (auth выключен), не по компиляции/инфраструктуре.
- Телеметрия упавшей серии: появился один новый каталог
  `/tmp/datacluster-adminpanel-it-dcadm-1d08b5116df1/` с `reason.txt=failed`,
  `README-cleanup.txt` и снятыми до удаления `docker-inspect.txt`,
  `docker-logs.txt`, `docker-ps.txt`, `docker-network-ls.txt`,
  `docker-volume-ls.txt`, `environment.txt` (16 ключей); контейнер
  `dcadm-1d08b5116df1-etcd` сохранён (Up). Лог проверки:
  `/tmp/datacluster-stage12-checks/task1-red-artifacts.log`.
- После фиксации причины (свойство теста подтверждено) удалён только свой
  контейнер по `README-cleanup.txt`: `docker rm -f dcadm-1d08b5116df1-etcd`
  (env `DOCKER_CONFIG`/`DOCKER_HOST` §11.0), `RM_EXIT=0`; последующий
  `docker ps -a` пуст. Полный лог:
  `/tmp/datacluster-stage12-checks/task1-red-cleanup.log`. Каталог артефактов
  упавшей серии `dcadm-1d08b5116df1` сохранён для разбора, чужие артефакты и
  контейнеры не трогались.

## Зелёная фаза (TDD GREEN)

- После правки фикстуры отдельной командой пересобран тестовый проект (env-префикс
  §11.0):
  `dotnet build src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release`
  — `Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`, `EXIT=0`;
  полный лог: `/tmp/datacluster-stage12-checks/task1-green-build.log`.
- Затем отдельной командой `--no-build`:
  `dotnet test ... -c Release --no-build --filter "FullyQualifiedName~SeedHarnessIntegrationTests"`
  — `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1, Duration: 103 ms`,
  `EXIT=0`; полный лог: `/tmp/datacluster-stage12-checks/task1-green.log`.
  Тест прошёл обе проверки: анонимный отказ — `EtcdHttpException` с
  `IsAuthError=true`; credentialed-шлюз содержит `/etcd/config`.
- Телеметрия зелёного прогона: новый каталог
  `/tmp/datacluster-adminpanel-it-dcadm-50430bf952a3/` с `reason.txt=success`,
  `docker-rm.txt`, снятыми до удаления `docker-inspect.txt`, `docker-logs.txt`,
  `docker-ps.txt`, `docker-network-ls.txt`, `docker-volume-ls.txt`,
  `environment.txt` (16 ключей seed); `docker ps -a` после teardown пуст
  (свой контейнер удалён own-only). Лог проверки:
  `/tmp/datacluster-stage12-checks/task1-green-artifacts.log`.

## Полная серия `DataCluster.AdminPanel.IntegrationTests`

Отдельная команда `--no-build` (env-префикс §11.0), полный вывод в
`/tmp/datacluster-stage12-checks/task1-full.log`:

`dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build`

Фактический результат: `Passed! - Failed: 0, Passed: 11, Skipped: 0, Total: 11,
Duration: 3 s`, `EXIT=0` — база 10 + новый `[Fact]`, ожидание 11/0/0 выполнено.
Строк `[PHASE]` (фаза >60 с) в логе нет. Телеметрия серии:
`/tmp/datacluster-stage12-checks/task1-full-telemetry.log` — после серии
добавлено 8 новых каталогов `/tmp/datacluster-adminpanel-it-dcadm-*` (по одному
на fixture-класс), все с `reason.txt=success`, `docker-rm.txt` и снятыми до
удаления docker-артефактами; `environment.txt` каждого содержит 16 ключей
seed. После финальной строки `docker ps -a --filter name=dcadm-`, `docker
network ls` (сеть `datacluster-test-dcadm-*`), `docker volume ls` (имена
`dcadm`/`datacluster-test`) — пусто; чужие контейнеры/артефакты не тронуты.
Итого новых каталогов с начала работы — 10: 1 красный (`reason.txt=failed`,
артефакты сохранены, его контейнер удалён после разбора по README-cleanup),
1 зелёный и 8 полной серии (все `reason.txt=success`).

## Телеметрия и зачистка

- Все команды запускались в фоне с полным выводом в файлы
  `/tmp/datacluster-stage12-checks/`: `task1-red-build.log`,
  `task1-red.log`, `task1-red-artifacts.log`, `task1-red-cleanup.log`,
  `task1-green-build.log`, `task1-green.log`, `task1-green-artifacts.log`,
  `task1-full.log`, `task1-full-telemetry.log`, `task1-final-checks.log`,
  `task1-secret-scan.log`, `task1-pre-state.log`.
- Сканирование новых артефактов и логов на значение тестового пароля
  (`/tmp/datacluster-stage12-checks/task1-secret-scan.log`): совпадений нет
  (в логах-артефактах значение не пишется; во вспомогательном
  `task1-final-checks.log` замаскировано).
- Упавшая красная серия: свой контейнер `dcadm-1d08b5116df1-etcd` удалён
  только после разбора причины и только по своему `README-cleanup.txt`;
  сохранённые артефакты — `/tmp/datacluster-adminpanel-it-dcadm-1d08b5116df1/`.
- Зелёная серия и полная серия: все свои контейнеры удалены тестовым teardown
  (own-only), сетей/томов прогона нет, `[PHASE]`-строк нет.

## Непроверенное

- Не запускались другие тестовые проекты, юнит-серии, сборка всего
  `src/DataCluster.slnx`, `DataCluster.E2ePrepare` и интеграционная серия
  EtcdNode — это задача 2/3 этапа; проверено только: Release-сборка
  `DataCluster.AdminPanel.IntegrationTests`, red/green-фильтр нового теста и
  полный прогон `DataCluster.AdminPanel.IntegrationTests`.
- Проверка выполнена одним красным и одним зелёным прогоном фильтра и одним
  полным прогоном проекта; статистическая стабильность серии (отсутствие
  флаков на серии повторов) не исследовалась — в выполненных прогонах
  падений/флаков сверх ожидаемой красной фазы не наблюдалось.
- Поведение production-кода/живого контура не проверялось (вне задачи 1).
