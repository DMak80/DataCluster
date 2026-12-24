# Этап 12, задача 2 — отчёт исполнителя

Ветка: `feat-etcd-gateway`, worktree `.worktrees/feat-etcd-gateway`, HEAD на старте: `3c5fdb0`.
План: [`plan.md`](plan.md), задача 2 (§6 «Задача 2 — EtcdNode-интеграция: auth-enabled EtcdApiFixture, креды WAF-шлюза, regression-тест»).

Статус: выполнено (зелёные фазы пройдены; полная интеграционная серия — задача 3).

## Что сделано

Изменены только разрешённые планом 5 файлов (коммиты не делались):

- `src/tests/DataCluster.EtcdNode.IntegrationTests/Docker/EtcdMembershipEnvironment.cs`:
  удалены `private readonly bool _enableAuth;` и `internal EtcdMembershipEnvironment(bool enableAuth)`; оставлен единственный публичный конструктор без параметров с тем же телом (сеть, etcd-контейнер, `Gateway` с кредами `root` + `TestPassword`); `InitializeAsync` и `ResetSeedAsync` вызывают `EnableAuthAsync(ct)` безусловно; обновлены комментарии (харнесс в роли seed всегда включает auth; `EtcdApiFixture` получает auth-enabled etcd и те же креды).
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdNodeApiFactory.cs`:
  добавлено свойство `EtcdRootPassword` со значением по умолчанию `EtcdMembershipEnvironment.TestPassword` (значение не логируется); в `ConfigureWebHost` регистрация `IEtcdGateway` создаёт `EtcdCredentialStore` с `Set("root", EtcdRootPassword)` и передаёт его в `new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) }, credentials)` внутри `LocalhostRewritingGateway`; в `EtcdApiFixture` — `public EtcdMembershipEnvironment Env { get; } = new();` и обновлённый комментарий.
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/EtcdApiTests.cs`:
  в `PutConfig_RmwRace_503` внутренний шлюз `RacingGetGateway` обёрнут вокруг `LocalhostRewritingGateway(env.Gateway, () => env.Endpoint)` вместо анонимного `EtcdGateway`; остальной код не менялся.
- `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/DiscoveryEndpointTests.cs`:
  заменён только комментарий `:9–10` (etcd фикстуры теперь с auth, включённым харнессом).
- Создан `src/tests/DataCluster.EtcdNode.IntegrationTests/Api/HarnessSeedTests.cs`:
  один `[Fact]` в коллекции `EtcdApiCollection` (делит `EtcdApiFixture`): анонимный `RangeAsync(fx.Env.Endpoint, "/", ct)` → `IsSuccess == false`, `EtcdHttpException.IsAuthError == true`; `fx.Env.Gateway.RangeAsync(fx.Env.Endpoint, "/", ct)` → `IsSuccess == true`.

Новые бюджеты/таймауты, production-код, `.csproj`, другие фикстуры, планы/спека, `src/.idea/` не менялись. Коммиты не делались.

## TDD-фазы

### Красная 1 (до правок)

- Старт: HEAD `3c5fdb0`; `enableAuth` в `src/tests` присутствовал (лог `/tmp/datacluster-stage12-checks/task2-start.log`).
- Создан только `Api/HarnessSeedTests.cs`; отдельной командой собрана сборка (`/tmp/datacluster-stage12-checks/task2-red1-build.log`): `EXIT=0`, `Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`.
- Прогон `--no-build --filter "FullyQualifiedName~HarnessSeedTests"` (`/tmp/datacluster-stage12-checks/task2-red1.log`): **1 failed / 0 passed / 0 skipped**, `EXIT=1`.
- Причина падения ожидаемая: `Expected denied.IsSuccess to be False because etcd requires credentials after the harness seed, but found True.` — на базе `EtcdApiFixture` использует `enableAuth:false`, анонимный `RangeAsync` успешен.

### Красная 2 (промежуточное состояние, отдельная пересборка)

- Промежуточное состояние: `EtcdMembershipEnvironment` переведён на единственный публичный конструктор и безусловный `EnableAuthAsync` в `InitializeAsync`/`ResetSeedAsync`; `EtcdApiFixture` переведён на `new()` (auth-enabled); креды в `EtcdNodeApiFactory` и racing-шлюз ещё не переданы.
- Отдельная пересборка (`/tmp/datacluster-stage12-checks/task2-red2-build.log`): `EXIT=0`, `Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`.
- Прогон `--no-build --filter "FullyQualifiedName~EtcdApiTests.PutConfig_Valid_200"` (`/tmp/datacluster-stage12-checks/task2-red2.log`): **1 failed / 0 passed / 0 skipped**, `EXIT=1`.
- Фактическое сообщение: `System.NullReferenceException : Object reference not set to an instance of an object.` в `EtcdApiTests.ReadConfigAsync()` строка 54 (`kv.Value!.Value`) из `PutConfig_Valid_200` строка 33. Причина та же, что предсказана планом: первый `PUT /api/etcd/config` через WAF-шлюз без кредов получает auth-ошибку etcd → 503, ключ `/etcd/config` не записан, последующий `GetAsync` возвращает успех с `Value == null`, и тест падает на чтении конфигурации раньше ассерта `first.StatusCode`. План ожидал текст `Expected response.StatusCode to be OK, but found ServiceUnavailable`; фактический текст отличается (тест читает ключ до ассерта статуса) — зафиксировано здесь и в логе. Необходимость передачи кредов в `EtcdNodeApiFactory` и racing-шлюз подтверждена.

### Зелёная (отдельная пересборка, `--no-build`)

- Pre-green проверки (`/tmp/datacluster-stage12-checks/task2-pre-green-checks.log`): `git diff --check` пусто; `enableAuth` в `src/tests` — пусто (exit 1); `голый etcd`/`enableAuth: false` — пусто (exit 1); `EtcdRootPassword` в `EtcdNodeApiFactory.cs` — 2 строки (объявление свойства и `credentials.Set`); `env.Gateway` в `EtcdApiTests.cs` — 2 строки; старый анонимный шлюз `new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) })` — пусто.
- Отдельная пересборка тестового проекта (`/tmp/datacluster-stage12-checks/task2-green-build.log`): `EXIT=0`, `Сборка успешно завершена`, `Предупреждений: 0`, `Ошибок: 0`.
- `--no-build --filter "FullyQualifiedName~HarnessSeedTests"` (`/tmp/datacluster-stage12-checks/task2-green-harness.log`): **Passed! Failed: 0, Passed: 1, Skipped: 0, Total: 1**, `EXIT=0`.
- `--no-build` фильтр по затронутым WAF-классам:
  `FullyQualifiedName~EtcdApiTests|FullyQualifiedName~AdminPanelClusterEndpointTests|FullyQualifiedName~AdminPanelConfigEndpointTests|FullyQualifiedName~AdminPanelKeysEndpointTests|FullyQualifiedName~DiscoveryEndpointTests|FullyQualifiedName~HarnessSeedTests`
  (`/tmp/datacluster-stage12-checks/task2-green-waf.log`): **Passed! Failed: 0, Passed: 32, Skipped: 0, Total: 32**, `EXIT=0`.

## Затронутые WAF-классы

Все классы фильтра прошли в одном прогоне `task2-green-waf.log`; распределение по количеству тест-кейсов (подсчёт по исходникам, сумма совпадает с `Total: 32`):

| Класс | Passed | Failed | Skipped |
|---|---:|---:|---:|
| `EtcdApiTests` | 11 | 0 | 0 |
| `AdminPanelClusterEndpointTests` | 4 | 0 | 0 |
| `AdminPanelConfigEndpointTests` | 5 | 0 | 0 |
| `AdminPanelKeysEndpointTests` | 6 | 0 | 0 |
| `DiscoveryEndpointTests` | 5 | 0 | 0 |
| `HarnessSeedTests` | 1 | 0 | 0 |
| **Итого** | **32** | **0** | **0** |

Причины падений красных фаз: red1 — анонимный range успешен, т.к. на базе auth выключен; red2 — WAF-шлюз без кредов получает auth-ошибку etcd → 503 вместо 200 (проявилось как NRE при чтении незаписанного ключа).

## Телеметрия и зачистка

- Логи всех сборок и прогонов — в `/tmp/datacluster-stage12-checks/`: `task2-start.log`, `task2-red1-build.log`, `task2-red1.log`, `task2-red1-telemetry.log`, `task2-red1-telemetry2.log`, `task2-red2-build.log`, `task2-red2.log`, `task2-red2-telemetry.log`, `task2-pre-green-checks.log`, `task2-green-build.log`, `task2-green-harness.log`, `task2-green-waf.log`, `task2-green-telemetry.log`, `task2-waf-class-counts.log`, `task2-final-checks.log`.
- После red1, red2 и зелёных прогонов проверено состояние docker (`docker ps -a`, `docker network ls`, `docker volume ls`): собственных контейнеров `etcd-seed`/сетей `etcdm-*-net`/томов не осталось; после зелёных прогонов `docker ps -a` пуст, сети только штатные `bridge`/`host`/`none`. В момент проверки после зелёной серии был транзиентный `testcontainers-ryuk-*` (не удалялся, не свой ресурс сценария; к финальной проверке исчез).
- Штатный teardown `EtcdMembershipEnvironment.DisposeAsync` удалил собственные контейнер и сеть после каждого прогона (включая упавшие red1/red2); ручных удалений и `README-cleanup.txt` не потребовалось.
- Фактическое наблюдение по телеметрии: каталоги `/tmp/datacluster-etcdm-it-*` для этих прогонов не созданы (проверено `ls`/`find` после red1, red2 и green — ни одного). В `DisposeAsync` блок снятия docker-логов best-effort, исключения проглатываются; в этих запусках артефакты не появились. Логика teardown/телеметрии в рамках задачи 2 не менялась (планом не предусмотрена); факт зафиксирован для лида.
- Упавшие red-серии: существующий `EtcdApiFixture` не вызывает `MarkFailed`, поэтому `DisposeAsync` удалил свой контейнер/сеть штатно; сохранённых контейнеров/артефактов для ручной зачистки нет. Чужие контейнеры/тома/сети не трогались.
- Финальные проверки (`/tmp/datacluster-stage12-checks/task2-final-checks.log`): `git status --short` — только 4 изменённых файла задачи + новый `HarnessSeedTests.cs` + документы этапа/`src/.idea/` (не трогались); `git diff --check` пусто; `enableAuth`/`голый etcd`/`enableAuth: false` в `src/tests` пусто; добавленных `TODO`/`FIXME` нет; логов `LogWarning/LogInformation/LogError` в изменённых файлах и новом тесте нет.

## Непроверенное

- Полная интеграционная серия `DataCluster.EtcdNode.IntegrationTests` (ожидается 94 passed / 0 failed / 0 skipped) — задача 3, в этой задаче не запускалась.
- Отсутствие артефактов `/tmp/datacluster-etcdm-it-*` в этих прогонах (см. выше) — существующая телеметрия фикстуры не создала каталог; причина не менялась и не исправлялась в рамках разрешённого планом состава.
- Флаки: в выполненных прогонах (red1, red2, green HarnessSeedTests, green WAF-фильтр) нестабильности не наблюдалось; каждый прогон выполнялся один раз, перезапусков для выяснения причин не было.
