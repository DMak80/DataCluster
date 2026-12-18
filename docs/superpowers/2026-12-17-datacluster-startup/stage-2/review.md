# Ревью кода этапа 2 (повторное, финальное: правки п.7/8 Средних + новые требования UI-секция, кнопка проверки, version/architecture)

- Дата: 2026-12-18.
- Ревьюится: незакоммиченная доработка поверх HEAD `c321c22` в worktree
  `feat-datacluster-startup` (весь незакоммиченный дифф задачи этапа 2).
- Вид: повторное ревью. Предыдущее ревью: 6 пунктов закрыто, открыто
  2 Средних (п.7 — PascalCase/регистрозависимый импорт ZIP; п.8 — README/
  комментарий/UI против «только etcdnode»). Исправлялись пункты Средней
  важности + добавлены новые исполняемые правки (UI-секция, `/api/check`
  version/architecture, движок `GET /version`) → по объёму это ОБЫЧНОЕ
  повторное ревью: правки и затронутые ими места (не полный дифф заново).
- Новые требования этой итерации: отдельная секция docker-подключения UI
  с подсказками/примерами по способу; кнопка проверки соединения;
  `/api/check` дополнен version/architecture; images — только
  `datacluster/etcdnode:dev`; camelCase settings.json + регистронезависимый
  импорт; README/Program без «базы сборки».
- Против: `spec.md` (§6–7), канон `arch/startup-panel/*` (текущая редакция
  этого же диффа: 01-module, 02-api §2.1–2.2/§4, 03-startup-process, 04-tls-zip,
  05-deployment, README), `arch/etcdnode/04-placement.md`.
- Метод: чтение спеки, канона, правок и затронутых мест, логов
  `/tmp/datacluster-stage2-*`; сборка/тесты/команды НЕ запускались, код и
  канон не правились — единственная правка: этот отчёт.

## Вердикт и счётчики

**Вердикт: принято, замечаний нет.**

| Важность | Критично | Высокая | Средняя | Низкая | NIT |
|---|---|---|---|---|---|
| Открыто | 0 | 0 | 0 | 0 | 0 |

## Проверка пунктов предыдущего ревью

| Пункт | Статус | Доказательство |
|---|---|---|
| 7 [Средняя] Экспорт/импорт `settings.json` — PascalCase и регистрозависимый импорт молча теряют значения | **исправлено** | `StartupZipCodec.cs:25-26` — `PropertyNamingPolicy = JsonNamingPolicy.CamelCase`, `PropertyNameCaseInsensitive = true` (те же опции и в Import, `:97`); канон `04-tls-zip.md:39-43` — camelCase + «Импорт — РЕГИСТРОНЕЗАВИСИМЫЙ»; юниты `StartupZipCodecTests` `Export_SettingsJson_IsCamelCase`, `Import_PascalCaseArchive_KeepsValues` (PascalCase-архив → `legacy-net`/5/Tcp без дефолтов); live `zip-roundtrip.log` — export `{"network":"dc-check",…,"docker":{"connectionType":"Ssh",…}}`, импорт возвращает значения |
| 8 [Средняя] «Список образов — только узел» не доведён до README/комментария/UI | **исправлено** | `README.md:49` — «список образов контура (образ узла)»; `Program.cs:83-84` — «Единственный образ контура — узел datacluster/etcdnode:dev, origin local»; `index.html:327` — `originLabel = () => 'локальная сборка'` (мёртвая ветка «база сборки» удалена); `grep` по диффу — «базы сборки» осталось только в пояснении `SystemImages.cs:19`, почему панель/база в проверку НЕ входят |

## Новые требования — проверка

- **Отдельная секция docker-подключения UI с подсказками/примерами.**
  Канон `02-api.md` §4 («ОТДЕЛЬНАЯ секция "Docker-подключение": способ
  unix/tcp/ssh с подсказками/примерами, поля только выбранного способа»)
  ↔ `index.html:104-150` (карточка «2 Docker-подключение»: select способа,
  endpoint, TLS/SSH-поля, кнопка), `index.html:224-228` (`dockerTypeHints` —
  подсказка + пример endpoint для каждого способа: unix/tcp/ssh),
  `index.html:230-236` (`applyDockerFieldsVisibility` — TLS-поля только Tcp,
  SSH-поля только Ssh), `index.html:407` (onchange). Живой прогон
  `stop.log` — новые секции UI в `GET /` присутствуют.
- **Кнопка проверки соединения.** `index.html:148` («Проверить соединение»)
  → `index.html:361-381` (`checkConnection`: `POST /api/check` с собранным
  `docker`, статус/версия/архитектура в `#docker-status`, таблица образов из
  ответа; не-2xx — текст ошибок валидации), `index.html:406` (onclick).
  Канон §4: «кнопка "Проверить соединение" → POST /api/check — статус,
  версия и архитектура демона».
- **`/api/check` с version/architecture.** Канон `02-api.md` §2.2
  (`docker:{ok,error?,version?,architecture?}`; version/architecture —
  `GET /version`, заполняются при ok=true, при ok=false отсутствуют) ↔
  `DockerCheckRunner.cs` (ping → `GetServerVersionAsync` → образы; сбой
  ping/version — ok=false c error, images пустой; Version/Architecture с
  `JsonIgnore(WhenWritingNull)` в `DockerCheckOutcome`), `DockerEngine.cs:36-43`
  (`GET /version` → `Version`/`Arch`), `IDockerEngine.cs:73`
  (`DockerServerVersion`). Юниты `DockerCheckTests` (ok → версия 27.3.1/arm64
  + один образ; version fail → ok=false, images пусто; ping fail → ok=false).
  Live `check-ok.log` — `{"docker":{"ok":true,"version":"29.10.2",
  "architecture":"arm64"},"images":[{…"datacluster/etcdnode:dev"…present:true}]}`,
  bad endpoint → `ok:false, images:[]`.
- **Images — только `datacluster/etcdnode:dev`.** `SystemImages.cs` —
  `SystemImageList.Images` единственный элемент `("datacluster/etcdnode:dev",
  local)`; юнит `ImageCheckTests.List_ContainsOnlyNodeImage`; live
  `check-ok.log` — один образ. (Пункт ранее 8 закрыт — README/комментарий
  приведены к тому же контракту.)
- **camelCase settings.json + регистронезависимый импорт** — см. п.7 выше.
- **README/Program без «базы сборки»** — см. п.8 выше.

## Затронутые места (обычный объём повторного ревью)

- **Движок и фасад.** `IDockerEngine.cs` — новый `GetVersionAsync` +
  `IStartupDocker : IAsyncDisposable`; все реализации обновлены
  (`DockerEngine.cs:36`, фейки в `EtcdNode.UnitTests` ×3, `FakeStartupDocker`,
  `PanelSelfStopTests.GuardedDocker`); Release-сборка 0w/0e
  (`build.log`), юниты Shared.Docker 70/70, панель 53/53 (0 skipped),
  EtcdNode 246/246, pinvoke-гейт `exit=1` — совпадений нет.
- **Оркестратор.** Движок создаётся НА прогон из `parameters.Docker`
  (`StartupOrchestrator.cs`: `_dockerFactory`, `TryCreateEngine` в try/catch);
  ошибка создания → throw в try → `MarkFailed` в catch, `finally` сбрасывает
  `_running` — юнит `EngineCreationFails_RunFailsAndRunningResets` (Failed +
  повторный `TryStart` = true); зачистка в catch — только при созданном
  движке; `await using` закрывает движок на всех путях.
- **API.** `/api/check` (`Program.cs:90-110`): валидация подключения → 400;
  ошибка создания движка (ssh/TLS) → контрактный `docker.ok=false`, не 500;
  `await using (docker)`; пустое тело — дефолтное подключение
  (`request?.Docker ?? new DockerSettings()`). Синглтон-фасад в DI —
  только для self-stop (`Program.cs:23`).
- **ZIP.** Docker-секция в `StartupParameters` + валидация в `Validate()`
  (`StartupParameters.cs`); импорт с валидацией docker — fail-fast
  (`Import_InvalidDockerSettings_FailsFast`); roundtrip tcp+tls/ssh+key —
  `ExportImport_Roundtrip_KeepsDockerConnectionSettings`.
- **Docker-чистота после прогонов.** `compose.log` (09:37) — панель
  Stopped/Removed, сеть проекта Removed; `docker-after.log` (09:37) —
  ps/networks/volumes: `none`, секция `startup-panel` пуста.

## Что не проверено чтением

- Реальные tcp+mTLS/ssh-обмены с демоном (SSH-туннель, mTLS-рукопожатие):
  live проверялись unix и bad-endpoint (`check-ok.log`); tcp/ssh-пути
  покрыты юнитами валидации/маппинга и логикой фабрики.
- Сборка/тесты подтверждены логами исполнителя (`build.log` 09:36 —
  0w/0e; юнит-серии 09:36; prepare оба образа 09:36, `[PHASE]`-тайминги;
  pinvoke-гейт `exit=1`); собственные запуски запрещены.
- Финальное подтверждение асинхронного self-stop (`stop.log`: 200 +
  «Up 14 seconds» сразу после ответа) — приёмочный прогон этапа 3.

## Итог

Открыто: 0 Критичных, 0 Высоких, 0 Средних, 0 Низких, 0 NIT. Оба пункта
предыдущего ревью (7, 8) исправлены и подтверждены кодом, тестами и логами.
Новые требования этой итерации выполнены и соответствуют обновлённому канону
(`02-api.md` §2.1–2.2/§4, `04-tls-zip.md` §2, README): секция
docker-подключения с подсказками/примерами и видимостью полей по способу,
кнопка «Проверить соединение», `/api/check` с version/architecture,
единственный образ `datacluster/etcdnode:dev`, camelCase settings.json с
регистронезависимым импортом. Затронутые места (движок/фасад, оркестратор,
API, ZIP, тесты, чистота docker) — без дефектов. Блокеров для перехода к
этапу 3 нет.
