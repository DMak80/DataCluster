# Общее правило: тег локальных образов по ветке

## Точная формулировка решения пользователя

«пусть каждый задаст себе свой тег вместо dev у datacluster/etcdnode:dev и пусть харнесс поднимает его. такое правило стоит сделать общим - харнес перед сборкой формирует тег (на основе ветки) и всем контейнерам которые собираются из нашего репозитория в этой ветке вешается этот тег, потом с этим тегом и идет тест. тег должен переиспользоваться пока ветка живая»

### Уточнение пользователя (ответ на открытый вопрос, дословно)

«да по д тем же тегом ветки и нужность определяется те что поменяли - там где меняли там нужно чтобы код попал в тест, там где код не поменялся и тег есть та мне нужно, если код не менялся и тега нет то надо либо от базовой ветки взять образ (если есть с ее тегом) и дополнительно его пометить тегом текущей ветки либо собрать заново»

## План работы

1. [x] Разобрать текущее формирование тега `dev`, сборку/подъём локальных образов в `DataCluster.E2ePrepare` и тестовых харнессах.
2. [x] Предложить конкретный механизм общего правила на основе фактов.
3. [x] Подготовить точный текст правки правила (без внесения в файл правил).
4. [x] Оценить объём правок харнесс/скриптов (перечислить файлы и места, код не править).
5. [x] Проверить корректность по отношению к флоу, гейтам, зачистке, телеметрии, запрету публикации в registry и коллизиям параллельных веток.
6. [x] Сформулировать открытый вопрос лиду (при необходимости).
7. [x] Внести уточнение пользователя в точный текст правила и механизм харнесса, повторно проверить корректность.

## 1. Факты: текущее формирование тега `dev` и сборка/local run

### 1.1. Тег `dev` нигде не формируется из ветки — это везде литерал

- Единственная точка сборки локальных образов — `src/tests/DataCluster.E2ePrepare/Program.cs`:
  - `EnsureEtcdNodeImageAsync` (`:62–93`): `dotnet publish` на хосте в `artifacts/e2e/etcdnode` → `docker build -q -f docker/etcdnode/Dockerfile --build-arg ETCDNODE_PUBLISH_DIR=artifacts/e2e/etcdnode -t datacluster/etcdnode:dev <root>`;
  - `EnsureStartupPanelImageAsync` (`:98–124`): `-t datacluster/startup-panel:dev`;
  - `EnsureAdminPanelImageAsync` (`:128–167`): `npm ci` + `npm run build` + `dotnet publish` на хосте → `-t datacluster/adminpanel:dev`;
  - `EnsureServiceProbeImageAsync` (`:172–192`): внешний `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` (`inspect`, при отсутствии `pull`) — не собирается из нашего репозитория.
  - Под lock-файлом `artifacts/e2e/.prepare.lock` (`E2ePrepareLock`, `:357–400`), только mutually exclusive записи в publish-каталог одного worktree, не глобальный лок запуска серий.
- `Program.cs` уже умеет вычислять имя ветки `BranchFor(root)` (`:238–252`), но **только для суффикса имени лог-файла** `ComputeProcessLogSuffix` (`:220–236` → `/tmp/datacluster-e2e-static-process-{branch}-{pid}-*.log`), и читает `Path.Combine(root, ".git", "HEAD")`. В worktree `.git` — ФАЙЛ (`gitdir: /Users/.../.git/worktrees/feat-s3worker`), поэтому `BranchFor` в любом worktree бросает исключение и даёт `fallback`; для тега ветка оттуда сейчас не берётся.
- `docker/{etcdnode,startup-panel}/Dockerfile`, `docker/adminpanel/Dockerfile.e2e` — runtime-слой только с publish-артефактами (`COPY ${..._PUBLISH_DIR}`), без `COPY src/` и sdk-стадий; тег задаётся снаружи флагом `-t`.
- `docker/adminpanel/Dockerfile` (production) — собирает SPA и publish внутри контейнера, образ `datacluster/adminpanel:dev-prod-build`, `E2ePrepare` его не собирает.

### 1.2. Кто потребляет эти образы (все литералы `:dev`)

- `src/` (69 совпадений):
  - production-дефолты: `DataCluster.EtcdNode.App/Options.cs:92,196` (`datacluster/etcdnode:dev`), `:644` (`datacluster/adminpanel:dev`); `StartupPanel.Core/StartupDefaults.cs:23`, `StartupOrchestrator.cs:17`, `AdminPanelSpecBuilder.cs:13`, `SystemImages.cs:23–24`, `wwwroot/index.html:234–235`.
  - интеграционные харнессы: `EtcdNode.IntegrationTests` (`EtcdNodeEnvironment.cs:115,142,506,511`, `Bootstrap/BootstrapSeedEnvironment.cs:144,184,344,368`, `Docker/EtcdMembershipEnvironment.cs:190,199`, `EtcdNodeLiveLeaderEnvironment.cs:97,121,324,474,479`, `Membership/MembershipProcessTests.cs:77,92,914`, `SettingsFromEtcdTests.cs:71,85,219,408,417`, `Services/EtcdNodeServicesEnvironment.cs:96,120,141,263`, `SharedContourIsolationTests.cs:39`); `AdminPanel.IntegrationTests/LiveEtcdNodeFixture.cs:29,79,108,320`.
  - юнит-тесты ожидают строку `:dev` (`EtcdNodeEnvTests.cs:48,219`, `EtcdNodeStartupChecksTests.cs:24`, `StartupParametersDefaultsTests.cs:36`, `FakeStartupDocker.cs:7`, `Shared.Docker.UnitTests` 3 файла).
- `deploy/`: `etcd/docker-compose.yml:24` (`image: datacluster/etcdnode:dev`), `etcd/etcd.env.example:39` (`ETCDNODE_DOCKER__IMAGES__ETCD_NODE=datacluster/etcdnode:dev`), `startup-panel/docker-compose.yml:18` (`image: datacluster/startup-panel:dev`).
- `arch/` (~45 упоминаний): `etcdnode/00-etcd-contract.md:216,319` (`/settings/docker/image`, `/settings/services/adminpanel/image`), `etcdnode/01-agent.md:17`, `04-placement.md:4,67`, `11-workers.md:70,84`, `startup-panel/02-api.md:27,79–80,92`, `03-startup-process.md:35,111`, `05-deployment.md:6,19,28,46,49,57–61`, `adminpanel/01-architecture.md:146`; `arch/etcdnode/processes/e-services.md:155–158` уже требует сверять дрифт по Image ID, а не по строке тега («пересборка с тем же тегом обнаруживается»).
- Внешние образы (`owns3:dev`, `192.168.0.1:5000/...`) из нашего репозитория не собираются и под правило не попадают.

### 1.3. Факт коллизии в текущих ветках

`git worktree list`: главный `[main]`, `.worktrees/feat-per-node-etcdnode-certs`, `-stage-1`, `.worktrees/feat-s3worker`, `.worktrees/feat-s3worker-stage-3`, `.worktrees/feat-s3worker-stage-4` (HEAD `f02fe2d` и `e8f91bf`). Все worktree делят один docker-демон и один тег `:dev` → `E2ePrepare` в каждой ветке перезаписывает один и тот же образ, а интеграционные харнессы (`image inspect`/`ContainerBuilder`/`ETCDNODE_DOCKER__IMAGES__ETCD_NODE`) берут то, что последний раз оказалось под `:dev`. В истории прогонов это уже фиксировалось: `stage-2/task-5-log.md:102`, `stage-7/task-3-report.md:27,33`, `stage-14/task-6-report.md:116` («устаревший `datacluster/etcdnode:dev` … создавал легаси»).

## 2. Механизм общего правила

Предложение на фактах §1, **без правки кода/скриптов**:

1. **Единственный источник тега — текущая ветка worktree, вычисляется харнессом перед сборкой.** `DataCluster.E2ePrepare` до первого `docker build` определяет имя ветки через git-факт, корректно разбирая worktree (`.git` может быть файлом `gitdir: …`; читать `<gitdir>/HEAD` → `ref: refs/heads/<имя>`, либо `git rev-parse --abbrev-ref HEAD`). Неопределённая ветка (detached HEAD) — fail-fast, а не молчаливый откат на `dev` (иначе коллизия сохраняется). Сейчас `BranchFor` в `Program.cs:238–252` используется только для лог-суффикса и в worktree всегда даёт `fallback` — этот же разбор чинится и переиспользуется для тега.
2. **Тег стабилен на всё время жизни ветки**: имя, производное от имени ветки, без номера коммита и без GUID прогона, поэтому один и тот же тег переиспользуется пока ветка жива. Кандидат формата: `datacluster/<сервис>:<имя-ветки>` (для docker-тега недопустимые символы, например `/`, заменяются на `-`, длина ≤ 128; для веток `feat-s3worker-stage-3` / `feat-s3worker-stage-4` даёт `datacluster/etcdnode:feat-s3worker-stage-3` и `…:feat-s3worker-stage-4`). Точный формат тега — на согласовании (§6).
3. **Сборка всех локальных образов репозитория под этим тегом.** `E2ePrepare` передаёт один и тот же тег во все три `docker build`: `datacluster/etcdnode:<branch-tag>`, `datacluster/startup-panel:<branch-tag>`, `datacluster/adminpanel:<branch-tag>`; сохраняются publish на хосте, `[PHASE]`-строки с таймингом, `artifacts/e2e/.prepare.lock` и запрет push в registry. Внешний probe-образ `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21` и внешний `owns3:dev` не переименовываются (не собираются из нашего репозитория).
4. **Тест идёт с тем же тегом.** Все харнессы и конфигурации, поднимающие контейнеры из собранных образов, берут тот же тег из той же функции вывода тега (единая точка, без дублирования и без ручного env-переменного, чтобы подготовка и тест не могли разойтись): `ContainerBuilder(...)`, `ETCDNODE_DOCKER__IMAGES__ETCD_NODE`, `/settings/docker/image`, `/settings/services/adminpanel/image`, fail-fast гейты `docker image inspect`, sentinel-контейнер `SharedContourIsolationTests`, compose-файлы `deploy/etcd` и `deploy/startup-panel`, а также `SystemImages.cs` / `StartupDefaults.cs` / `StartupOrchestrator.cs` / `AdminPanelSpecBuilder.cs` панели старта и `POST /api/check` + `GET /api/images`. Юнит-ожидания строк `:dev` пересчитываются на ту же функцию/тег. **Ограничение рантайма:** внутри контейнера `.git` нет, поэтому панель старта и агент EtcdNode не выводят ветку сами — тег вычисляется на хосте (харнесс/compose/env) и передаётся в контейнер через env/etcd-настройки; `main` без веточного тега сохраняет канонический `:dev` как prod-дефолт, если согласован именно такой охват.
5. **Переиспользование пока ветка жива, с уточнением пользователя:** имя тега не меняется между прогонами в одной ветке; при пересборке обновляется содержимое образа ПОД ТЕМ ЖЕ тегом (не создаются `…-<commit>` / `…-<guid>`), без пуша в registry. Нужность сборки определяется ПО КАЖДОМУ из трёх локальных образов отдельно: где код менялся — образ пересобирается, чтобы изменённый код попал в тест; где код не менялся и тег уже есть — образ переиспользуется; где код не менялся, а тега нет — либо взять образ из базовой ветки (если он есть с её тегом) и дополнительно пометить его тегом текущей ветки, либо собрать заново (выбор из двух — на согласовании, §6).

### 2.1. Решение харнесса по каждому образу (после уточнения)

Вход: единый вывод тега из §2 п. 1 (`<branch-tag>`), имя базовой ветки `<base-tag>` (для трека — ветка задачи, для ветки задачи — `main`), и отпечаток входов каждого образа:

| Состояние для образа `datacluster/<svc>` | Действие `E2ePrepare` |
| --- | --- |
| Код/входы образа изменились относительно собранного образа под `<branch-tag>` | `dotnet publish` (+ `npm ci`/`npm run build` для adminpanel) на хосте → `docker build -t datacluster/<svc>:<branch-tag>`: новый код попадает в тест под тем же тегом |
| Входы не изменились, образ `datacluster/<svc>:<branch-tag>` есть локально | Переиспользовать: publish/build не запускать, тест идёт на существующем образе |
| Входы не изменились, `<branch-tag>` отсутствует, локально есть образ базовой ветки `datacluster/<svc>:<base-tag>` с совпадающими входами | `docker tag datacluster/<svc>:<base-tag> datacluster/<svc>:<branch-tag>` (только локальная метка, без push), затем тест с `<branch-tag>` |
| `<branch-tag>` отсутствует, базового образа с совпадающими входами нет (или выбран путь сборки) | Полная сборка заново: publish на хосте → `docker build -t datacluster/<svc>:<branch-tag>` |
| Отпечаток входов вычислить/сверить нельзя (образ собран до введения правила, нет метки) | Fail-safe: пересобрать, а не переиспользовать потенциально устаревший образ |

**Отпечаток входов (чтобы «что поменяли» было фактом, а не угадыванием):** детерминированный хэш всех входов конкретного образа — соответствующего `src/DataCluster.*`, `src/Shared.*`, `frontend/**` (для adminpanel), `docker/<svc>/**`, `Directory.Packages.props`, `src/DataCluster.slnx`, базовых образов из `FROM` (по image ID). Хэш записывается в Label собираемого образа (например `dc.image.inputs=<hash>`) и читается через `docker image inspect --format '{{index .Config.Labels "dc.image.inputs"}}' datacluster/<svc>:<tag>`. Сравнение текущего хэша с Label существующего `<branch-tag>` или `<base-tag>` даёт ответ «код поменялся / не поменялся» и для `<base-tag>` дополнительно гарантирует, что базовый образ не устарел относительно текущего базового коммита (иначе `docker tag` скопировал бы чужой код). Консервативный принцип: при любой неопределённости — пересобрать.

Существующий `arch/etcdnode/processes/e-services.md:155–158` уже сравнивает дрифт сервиса по Image ID, а не по строке тега («пересборка с тем же тегом обнаруживается»), поэтому пересборка под тем же тегом ветки не ломает надзор за сервисами.

## 3. Точный текст правки правила (для согласования)

**Файл правил:** `/Users/demakaev/ZCodeProject/AGENTS.base.md` (проектный `AGENTS.md` не трогать; правка в файл правил НЕ внесена — ждём согласования точного текста).

**Место:** новый раздел перед `## Финально` (после `## А7. Лид: что делает сам, что отдаёт субагентам`).

**Было:** раздела о тегах локальных образов нет; ни одного слова на эту тему в файле нет.

**Станет (добавить):**

```markdown
## А8. Тег локальных образов по ветке

пусть каждый задаст себе свой тег вместо dev у datacluster/etcdnode:dev и пусть харнесс поднимает его. такое правило стоит сделать общим - харнес перед сборкой формирует тег (на основе ветки) и всем контейнерам которые собираются из нашего репозитория в этой ветке вешается этот тег, потом с этим тегом и идет тест. тег должен переиспользоваться пока ветка живая

да по д тем же тегом ветки и нужность определяется те что поменяли - там где меняли там нужно чтобы код попал в тест, там где код не поменялся и тег есть та мне нужно, если код не менялся и тега нет то надо либо от базовой ветки взять образ (если есть с ее тегом) и дополнительно его пометить тегом текущей ветки либо собрать заново
```

Текст — обе дословные формулировки пользователя (первое решение и уточнение ответа на вопрос), без пересказа и расширения по смыслу. Технические детали (формат тега, отпечаток входов, точки кода) в правило НЕ включены; они предлагаются отдельно в §2 и §4.

## 4. Объём правок харнесс/скриптов (без внесения правок)

**Правки НЕ вносились.** Ниже конкретные файлы и места, если правило применяется в полном объёме («всем контейнерам, собираемым из нашего репозитория в этой ветке»).

1. **Вычисление тега и решение «пересобрать / переиспользовать / пометить из базы» (1 новый файл + 3 csproj):**
   - новый общий хелпер в `src/tests/`: (а) вывод тега из git-ветки с учётом worktree `.git`-файла, санитизация до допустимого docker-тега, fail-fast при неопределённой ветке; (б) вычисление отпечатка входов образа и чтение Label `dc.image.inputs` через `docker image inspect`; (в) решение по таблице §2.1, включая `docker tag <svc>:<base-tag> <svc>:<branch-tag>` и `docker build --label dc.image.inputs=<hash>`. Подключить через `<Compile Include="..." Link="..."/>` в `DataCluster.E2ePrepare.csproj`, `DataCluster.EtcdNode.IntegrationTests.csproj`, `DataCluster.AdminPanel.IntegrationTests.csproj`.
   - `src/tests/DataCluster.E2ePrepare/Program.cs`: починить `BranchFor` (`:238–252`) для worktree (`.git` — файл `gitdir: …`), переиспользовать для `ComputeProcessLogSuffix` (`:220–236`) и для тега; `PrepareAsync` (`:28–58`) вычисляет тег ОДИН раз до сборки и печатает его в `[PHASE]`; `EnsureEtcdNodeImageAsync` (`:62–93`, `-t` на `:89`, `[PHASE]` `:71,82,92`), `EnsureStartupPanelImageAsync` (`:98–124`, `-t` `:120`, `[PHASE]` `:105,113,123`), `EnsureAdminPanelImageAsync` (`:128–167`, `-t` `:163`, `[PHASE]` `:136,140,146,156,166`) — подставить тег, обернуть каждую фазу в решение §2.1 (при «переиспользовать» publish/build не запускать, при «пометить из базы» — только `docker tag`, при «пересобрать» — publish + `docker build --label`), в `[PHASE]` выводить решение, тег, отпечаток и тайминг; `EnsureServiceProbeImageAsync` (`:172–192`) не трогать.
2. **Интеграционные харнессы EtcdNode (8 файлов, ~28 литералов):** `EtcdNodeEnvironment.cs:115,142,506,511`; `Bootstrap/BootstrapSeedEnvironment.cs:144,184,344,368`; `Docker/EtcdMembershipEnvironment.cs:190,199`; `EtcdNodeLiveLeaderEnvironment.cs:97,121,324,474,479`; `Membership/MembershipProcessTests.cs:77,92,914`; `SettingsFromEtcdTests.cs:71,85,219,408,417`; `Services/EtcdNodeServicesEnvironment.cs:96,120,141,263`; `SharedContourIsolationTests.cs:39`.
3. **Интеграционный харнесс AdminPanel (1 файл):** `LiveEtcdNodeFixture.cs:29,79,108,320`.
4. **Юнит-ожидания строк `:dev` (7 файлов):** `EtcdNode.UnitTests/EtcdNodeEnvTests.cs:48,219`, `App/EtcdNodeStartupChecksTests.cs:24`; `StartupPanel.UnitTests/StartupParametersDefaultsTests.cs:36`, `FakeStartupDocker.cs:7`; `Shared.Docker.UnitTests/Engine/PortBindingsTests.cs:41`, `DockerEngineServiceBodyTests.cs:68`, `Engine/ContainerSpecTests.cs:143`.
5. **Панель старта и дефолты агента (5 файлов):** `StartupPanel.Core/StartupDefaults.cs:23`, `StartupOrchestrator.cs:17`, `AdminPanelSpecBuilder.cs:13`, `Images/SystemImages.cs:23–24`, `wwwroot/index.html:234–235`; `EtcdNode.App/Options.cs:92,196,644`. **Важно:** внутри docker-контейнера нет `.git`, поэтому панель старта и агент не могут сами вывести тег ветки — тег должен приходить извне (env при запуске панели / compose / `/settings/docker/image`), либо в prod-коде остаётся канонический `:dev`, а веточный тег применяется только на уровне харнесса.
6. **Deploy (3 файла):** `deploy/etcd/docker-compose.yml:24`, `deploy/etcd/etcd.env.example:39`, `deploy/startup-panel/docker-compose.yml:18` — подстановка тега из env хоста (пример: `${DC_IMAGE_TAG:-dev}`), без хардкода имени ветки.
7. **Канон и документация (если канонический тег меняется):** `arch/` (~45 вхождений, в т.ч. `etcdnode/00-etcd-contract.md:216,319`, `etcdnode/01-agent.md:17`, `startup-panel/02-api.md:27,79–80,92`, `startup-panel/03-startup-process.md:35,111`, `startup-panel/05-deployment.md:6,19,28,46,49,57–61`, `adminpanel/01-architecture.md:146`, `etcdnode/11-workers.md:70,84`), `README.md:61`. По spec-first канон правится ДО кода; если `:dev` остаётся каноническим prod-дефолтом, а веточный тег — только механизм харнесса, то в `arch/` заводится отдельный файл процесса с состояниями и переходами.

**Итого:** ~25 файлов (1 новый хелпер + 3 csproj + 12 тестовых/харнессных + 5 production + 3 deploy + канон/README), без правки `AGENTS.md` и без коммитов. Объём оценки — по чтению кода, прогон/сборка не выполнялись.

## 5. Проверка по флоу, гейтам, зачистке, телеметрии, registry, коллизиям

- **Гейты EtcdNode-кода (три серии):** Release-сборка → 7 юнит-серий (`--no-build`) → `DataCluster.E2ePrepare` → 2 интеграционные серии (`--no-build`) → приёмка панели. Правило не отменяет ни одну серию, не меняет бюджеты/таймауты, не снимает требование «сборка и тесты двумя ОТДЕЛЬНЫМИ командами, env-префикс при самой команде». Уточнение «там где меняли — чтобы код попал в тест» согласуется с гейтом «всё на свежем Release»: свежая Release-сборка остаётся обязательной, а отпечаток входов в Label гарантирует, что любая правка кода/входов образа вызовет пересборку под тем же тегом до интеграций; при невозможности сверить отпечаток — fail-safe пересборка. Единственный риск — приёмка панели: `POST /api/check` и шаг `docker-check` проверяют конкретные строки образов (`SystemImages.cs`, `StartupDefaults.cs`, `StartupOrchestrator.cs`); если они останутся на `:dev`, а E2ePrepare соберёт только `<branch-tag>`, приёмка панели упадёт до создания контура. Значит, правка панели/compose обязательна вместе с E2ePrepare (или `:dev` остаётся prod-дефолтом с выдачей веточного тега через env панели).
- **Зачистка и изоляция E2E:** в тестах GUID-идентификатор во всех именах сети/контейнеров/томов, own-only чистка и ассерт чистоты; тег образа в эти имена не входит, поэтому зачистка не ломается. Общий статический ассет (собранный образ) допустим по канону E2E; мутабельным рантайм-стейтом он не становится. Запись publish-каталога внутри одного worktree уже сериализуется `artifacts/e2e/.prepare.lock`; между worktree лок не общий, но разные теги устраняют перезапись чужого образа.
- **Телеметрия:** `[PHASE]`-строки `E2ePrepare` с таймингом сохраняются; при уточнении обязательно печатать РЕШЕНИЕ по каждому образу (пересобран / переиспользован / помечен из базы), тег и отпечаток входов — иначе по логам нельзя ответить «что произошло» и какой код попал в тест (молчаливый пропуск сборки ломает требование телеметрии). Снятие docker-логов/inspect в teardown ДО удаления, каталоги `/tmp/datacluster-*<RunTag>*`, сохранение контейнеров при падении и мониторинг старта/зависаний от тега не зависят.
- **Запрет публикации локальных образов в registry:** `E2ePrepare` не делает `docker push`; единственный `pull` — внешний probe-образ `192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21`. Веточный тег и `docker tag` из базовой ветки не меняют этого запрета: обе операции локальны, базовый образ берётся только из локального docker-хоста, в registry не кладётся. Побочный эффект — локально накапливается по образу на ветку; автоудаление после удаления ветки в формулировку пользователя не входит.
- **Коллизия параллельных веток этапов:** сейчас `feat-s3worker-stage-3`, `feat-s3worker-stage-4`, `feat-per-node-etcdnode-certs*` и `feat-s3worker` делят один docker-демон и один тег `dev`; последний `E2ePrepare` перезаписывает `datacluster/etcdnode:dev` для всех, и харнессы другой ветки могут поднять чужой/устаревший образ (зафиксировано в отчётах: `stage-2/task-5-log.md:102`, `stage-7/task-3-report.md:27,33`, `stage-14/task-6-report.md:116`). Стабильный тег на основе ветки даёт каждому worktree отдельное пространство имён образов (`datacluster/etcdnode:feat-s3worker-stage-3` vs `…:feat-s3worker-stage-4`), снимает перезапись и делает прогон на объединённом состоянии после мержа трека детерминированным (тег ветки задачи).
- **Канон (`arch/`):** `:dev` зафиксирован в каноне как дефолт (`/settings/docker/image`, `/api/images`, `docker-check`). Если веточный тег становится каноническим дефолтом — `arch/` правится ДО кода; если остаётся только механизмом харнесса, для процесса формирования/передачи тега заводится отдельный файл в `arch/` со всеми состояниями и переходами. Иначе расхождение проекта с `arch/` — блокирующее замечание ревью.
- **Параллельные прогоны и переиспользование:** пересборка под тем же тегом меняет Image ID, поэтому тяжёлые прогоны одной ветки должны идти по очереди (уже требование §5.1 «тяжёлые прогоны один в момент времени» и «не запускать следующую серию поверх незачищенной предыдущей»); `artifacts/e2e/.prepare.lock` уже сериализует подготовку внутри одного worktree. Общий образ остаётся статическим ассетом (TESTS.md §4 п. 5), не мутабельным рантайм-стейтом E2E.
- **Не проверено:** прогоны сборки/тестов/панели не запускались (по заданию код и скрипты не правились); всё выше — вывод по чтению кода, канона и существующих логов. Не согласованы точный формат тега, охват (харнесс vs весь prod-контур), выбор между `docker tag` из базы и сборкой заново при отсутствии тега, а также способ определения базовой ветки.

## 6. Открытые вопросы

**Вопрос закрыт ответом пользователя (дословно):**

> «да по д тем же тегом ветки и нужность определяется те что поменяли - там где меняли там нужно чтобы код попал в тест, там где код не поменялся и тег есть та мне нужно, если код не менялся и тега нет то надо либо от базовой ветки взять образ (если есть с ее тегом) и дополнительно его пометить тегом текущей ветки либо собрать заново»

Остальные нерешённые места (в файл правил НЕ включены, пользователю сейчас НЕ отправляются):

1. Точный формат тега: имя ветки как есть (с санитизацией недопустимых для docker символов) или с префиксом/суффиксом; что делать при detached HEAD (fail-fast).
2. Охват правила: только тестовые харнессы и `DataCluster.E2ePrepare` или также панель старта, prod-дефолты агента, `deploy/` и канон `arch/` (от этого зависит, остаётся ли `:dev` каноническим prod-дефолтом).
3. При отсутствии тега текущей ветки и неизменённом коде: пользователь допустил «либо от базовой ветки … либо собрать заново» — какой из двух путей делать детерминированно (например, при совпадении отпечатка с базовым образом брать его и `docker tag`, иначе собирать), и как именно определять базовую ветку для трека/ветки задачи.

## 7. Реализация (новая директива пользователя, ветка `fix-branch-image-tag`)

**Обновление директивы:** не proposal, а реализация в отдельном worktree `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/fix-branch-image-tag` (ветка `fix-branch-image-tag` от `feat-s3worker` @ `4e51718`, создан командой `bash-59996b7b41114f8f`, лог `/tmp/branch-tag-rule-worktree-add.log`). `AGENTS.base.md`, `AGENTS.md`, `memory.md`, `main`, `feat-s3worker-stage-5` не трогать. Тяжёлые прогоны — только после получения слота от лида.

### 7.1. План

1. **Канон (`arch/`) первичен (до кода):** файл процесса уровня 4 `arch/etcdnode/processes/m-branch-image-tag.md` (все состояния и переходы, факт тега и отпечатка в одном месте); точечные уточнения в `arch/etcdnode/01-agent.md`, `00-etcd-contract.md`, `arch/startup-panel/{02-api,03-startup-process,05-deployment}.md`, `arch/adminpanel/01-architecture.md`: `:dev` остаётся каноническим prod-дефолтом при отсутствии `DC_IMAGE_TAG`, ссылки строго иерархичны.
2. **Единое имя тега:** `src/DataCluster.Shared.Core/Docker/BranchImageName.cs` — `DefaultTag="dev"`, `TagEnvVar="DC_IMAGE_TAG"`, санитизация имени ветки до docker-тега (`[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}`), `For(repository, tag?)`; `E2ePrepare.csproj` получает `ProjectReference` на `DataCluster.Shared.Core`, интеграционные проекты — транзитивно. Production-код (`StartupDefaults`, `SystemImages`, `StartupOrchestrator`, `AdminPanelSpecBuilder`, `Options`) переведён с `const`/`static readonly` на runtime-свойства, читающие `DC_IMAGE_TAG` (при отсутствии — `:dev`).
3. **Хост-вывод тега и решение по образу:** `src/tests/BranchImageTag.cs` (<Compile Include> в `E2ePrepare`, `EtcdNode.IntegrationTests`, `AdminPanel.IntegrationTests`): починить `BranchFor` для `.git`-файла `gitdir:` в worktree, fail-fast при detached HEAD для тега (суффикс лог-файла сохраняет `fallback`), детерминированный выбор базовой ветки (ближайший локальный веточный предок HEAD по времени коммита, tie-break по имени ветки; при отсутствии предка `base=null` → только REBUILD), отпечаток входов каждого из трёх образов (исходники сервиса + `Shared.*` + `docker/<svc>/**` + `frontend/**` + `src/Directory.Build.props` + `src/Directory.Packages.props` + `src/DataCluster.slnx` + image ID базовых `FROM`), чтение Label `dc.image.inputs` через `docker image inspect`, решение REUSE / TAG-FROM-BASE / REBUILD.
4. **`DataCluster.E2ePrepare/Program.cs`:** тег до сборки, `[PHASE]`-строки с решением/тегом/отпечатком/таймингом, `docker build --label dc.image.inputs=<hash>`, `docker tag` из базовой ветки, произвольный `-t` под тег ветки; внешний probe-образ не трогать.
5. **Интеграционные харнессы:** заменить литералы `datacluster/etcdnode:dev` на `BranchImageTag.Image("datacluster/etcdnode")` во всех 9 файлах, включая `image inspect`, `ETCDNODE_DOCKER__IMAGES__ETCD_NODE`, `/settings/docker/image`, sentinel-контейнеры и текст fail-fast рецепта.
6. **Панель старта, агент, deploy:** `StartupDefaults.Image`, `SystemImages.Images`, `StartupOrchestrator.AdminPanelImage`, `AdminPanelSpecBuilder.Image`, `Options.cs`, `wwwroot/index.html`, `deploy/etcd/docker-compose.yml`, `deploy/startup-panel/docker-compose.yml`, `deploy/etcd/etcd.env.example` — поддержка `DC_IMAGE_TAG` с сохранением `:dev` по умолчанию; `deploy/startup-panel/docker-compose.yml` передаёт `DC_IMAGE_TAG` в контейнер панели через `environment`, `deploy/etcd/docker-compose.yml` переопределяет `ETCDNODE_DOCKER__IMAGES__ETCD_NODE` через `environment` (не `env_file`). Приёмка панели: `DC_IMAGE_TAG=<branch-tag> docker compose -f deploy/startup-panel/docker-compose.yml up -d`.
7. **Юнит-тесты:** сохранить существующие ожидания `:dev` при unset `DC_IMAGE_TAG`, добавить тесты на чистые функции санитизации/оверрайда (`BranchImageName.FromEnvironment`, `For`) без мутации env процесса.
8. **Ревью плана:** отдельный субагент `s0-1-plan-review` (отчёт `branch-image-tag-plan-review.md`, вердикт «правки нужны»: Критично 2 / Высокая 4 / Средняя 3 / Низкая 1); все блокеры и High закрыты в п. 1–7 и отражены в каноне.
9. **Ревью кода (после реализации):** отдельный НОВЫЙ субагент, отчёт `branch-image-tag-code-review.md` (не коммитится), до гейтов.
10. **Гейты и проверка параллельности (после получения слота от лида):** Release-сборка → 7 юнит-серий (`--no-build`) → `DataCluster.E2ePrepare` + проверка отпечатков/переиспользования → интеграции (`--no-build`) → приёмка панели. Параллельность проверяется ПОСЛЕДОВАТЕЛЬНЫМИ прогонами `E2ePrepare` в двух уже существующих worktree с разными тегами (тяжёлые прогоны не запускаются одновременно): оба тега сосуществуют в локальном docker и ни один не перезаписан. Зачистка, коммит в `fix-branch-image-tag` (без мержа).

### 7.2. Ход выполнения

(заполняется по мере выполнения)

- `bash-d79d2c9029f547ab` — проверка состояния перед созданием worktree (`/tmp/branch-tag-rule-preworktree.log`, `feat-s3worker` @ `4e51718`).
- `bash-59996b7b41114f8f` — создан worktree/ветка `fix-branch-image-tag` от `feat-s3worker` (`/tmp/branch-tag-rule-worktree-add.log`, `EXIT=0`).
- `bash-1cb037d914164a4d` — перенесён артефакт в новый worktree (`/tmp/branch-tag-rule-copy-artifact.log`, `EXIT=0`).
- `bash-917a8696b3a1405c` — инвентаризация всех `:dev` в новом HEAD (`/tmp/branch-tag-rule-dev-refs.log`, 85 строк в `src`/`deploy`/`docker`, ~32 в `arch`).
- Канон (до кода): создан `arch/etcdnode/processes/m-branch-image-tag.md` (уровень 4, таблица всех состояний и переходов, граница хост/контейнер, отпечаток, телеметрия), точечные правки `arch/etcdnode/01-agent.md`, `00-etcd-contract.md`, `arch/startup-panel/{02-api,03-startup-process,05-deployment}.md`, `arch/adminpanel/01-architecture.md`.
- Ревью плана: субагент `s0-1-plan-review` (`branch-image-tag-plan-review.md`, «правки нужны»: Критично 2 / Высокая 4 / Средняя 3 / Низкая 1). Блокеры и High закрыты в реализации: верный путь `src/DataCluster.Shared.Core`, `ProjectReference` для `E2ePrepare`, `DC_IMAGE_TAG` передаётся в контейнер панели через `environment`, `ETCDNODE_DOCKER__IMAGES__ETCD_NODE` переопределяется в `environment` compose, `const`/`static readonly` → runtime-свойства, детерминированный tie-break базовой ветки, путь файла процесса и иерархия ссылок зафиксированы, detached HEAD не ломает суффикс лог-файла, проверка параллельности сведена к последовательным прогонам двух существующих worktree, unit-тесты не мутируют env процесса.
- Реализация: `BranchImageName.cs`, `BranchImageTag.cs`, `DataCluster.E2ePrepare/Program.cs`, 3 csproj, 9 интеграционных харнессов, 5 production-файлов панели/агента, 3 deploy-файла, `BranchImageNameTests.cs`.
- `bash-e357eff1777840a0` — статическая проверка (`/tmp/branch-tag-rule-static.log`): ":dev" в харнесс/ядре не осталось, 28 изменённых + 5 новых файлов.
- `s0-2-code-review` — ревью кода запущено в фоне, отчёт `branch-image-tag-code-review.md`.
- Запрошен слот у лида на тяжёлые прогоны (сборка/тесты/E2ePrepare/интеграции/приёмка/параллельность); до получения слота тяжёлые команды НЕ запускались.
- Слот получен от лида (этап 5 держит тяжёлые прогоны на паузу до влития харнесса); гейты запускаются строго после вердикта ревью кода, по одной тяжёлой команде в момент времени.
- `bash-4f6e8dfc58e24e1f` — проверка иерархии ссылок `arch/` (`/tmp/branch-tag-rule-links.log`: `files=71 bad=0`); `bash-65b565fc8a4c4a41`, `bash-543904890a1d479f` — `docker compose config` для обоих compose с `DC_IMAGE_TAG=fix-branch-image-tag` (интерполяция подтверждена); `bash-d0e578d5f48a488c` — базовые `FROM`-образы и `owns3:dev` локально на месте; `bash-d4171d440f3d45bd` — `git diff --check` чистый, запрещённых файлов нет.
- Ревью кода (1-е): `s0-2-code-review` (`branch-image-tag-code-review.md`, «правки нужны»: Критично 1 / Высокая 1 / Средняя 4 / Низкая 2). Исправлено: N1 (`DC_IMAGE_TAG` передан в seed-контейнер, `Options.cs` берёт `/settings/services/adminpanel/image` из `o.Docker.Images.AdminPanel`, заполненного через `getenv`), N2 (`InputsFingerprint` → `null` при отсутствии базового FROM-образа → fail-safe REBUILD без `--label`, канон §2/§3 согласован), N3–N5 (уточнён `05-deployment.md`, устранено дублирование правила `DC_IMAGE_TAG` и текстовые ссылки через уровень), N6 (`BranchImageName.For(repo, getenv)`), N7 (fail-safe `BaseTag`), N8 (опечатка compose).
- `bash-31dda69ba5014ea7` — повторная статическая проверка (`/tmp/branch-tag-rule-recheck.log`): `files=71 bad=0`, `DC_IMAGE_TAG` только в каноническом процессе и compose-факте, `git diff --check` чистый; `bash-b7d3244c91d84522` — повторный `docker compose config` подтверждает `DC_IMAGE_TAG: fix-branch-image-tag` в seed-контейнере.
- Ревью кода (2-е, после Critical/High): `s0-3-code-review` запущено в фоне, отчёт `branch-image-tag-code-review-2.md`.
- Ревью кода (2-е): `branch-image-tag-code-review-2.md` — «правки нужны» (Критично 1 / Средняя 2 / NIT 1): N1, N2, N3, N5, N7, N8 закрыты; открыты N9 (Критично — seed панели старта не получал `DC_IMAGE_TAG`), N4 (`05-deployment.md` §3), N6 (зависимость unit-тестов от процессного env), N10 (резервные инициализаторы/`Clone`).
- Исправления: `StartupDefaults.ImageTag` + `SeedSpecBuilder.BuildEnv` (`["DC_IMAGE_TAG"] = StartupDefaults.ImageTag`); `05-deployment.md` §3 приведён к «тег из git-ветки, дефолт `:dev`, `Dockerfile.e2e`»; `BranchImageNameTests` использует `DefaultTag`, `FakeStartupDocker.AdminPanelImage` → свойство через `BranchImageName.For`; `Options.cs` резервные инициализаторы на `DefaultTag` и `Clone` переносит `AdminPanel`. Юнит-серии запускаются в оболочке без `DC_IMAGE_TAG` (передаётся только env-префиксом при приёмке панели).
- `bash-bd5fa9a8ae824e49` — повторная статическая проверка (`/tmp/branch-tag-rule-recheck2.log`): `files=71 bad=0`, `git diff --check` чистый, `DC_IMAGE_TAG` в `SeedSpecBuilder.cs:108` на месте.
- Ревью кода (3-е, после Критично N9): `s0-4-code-review` запущено в фоне, отчёт `branch-image-tag-code-review-3.md`.
- Ревью кода (3-е): `branch-image-tag-code-review-3.md` — «принимается» (Критично 0 / Высокая 0 / Средняя 0 / Низкая 0 / NIT 0).

### 7.4. Результаты гейтов

- **Инфраструктурные обходы через `/tmp` (без правок репозитория):** NuGet http/plugins/scratch/packages и `NUGET_AUDIT=false` (`/tmp/branch-tag-nuget-*`, `/tmp/datacluster-stage14-checks/nuget-packages`) из-за отказа записи в `~/.local/share/NuGet/http-cache`; `DOCKER_CONFIG=/tmp/datacluster-stage2-checks/docker-config` + `DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock` из-за отказа записи в `~/.docker/buildx/activity`.
- **Release-сборка:** `bash-ef9531ac1a7b47c6` (`/tmp/branch-tag-gate-build3.log`, `Build succeeded. 0 Warning(s), 0 Error(s), EXIT=0`), после правки отпечатка (`wwwroot/assets` исключён из хэша) — `bash-87f569f7266d4493` (`/tmp/branch-tag-gate-build4.log`, `0/0, EXIT=0`).
- **7 юнит-серий (`--no-build`, без `DC_IMAGE_TAG`):** `bash-2b8043a45db64dc8`, все `EXIT=0`, `Skipped: 0`: Shared.Core 82, Shared.Docker 92, Shared.Etcd 128, Shared.Metrics 28, EtcdNode 660, StartupPanel 177, AdminPanel 169 — итого **1336 passed / 0 failed / 0 skipped** (`/tmp/branch-tag-gate-units-counters.log`).
- **`DataCluster.E2ePrepare`:** `bash-965ffc9241c24db1` (`/tmp/branch-tag-gate-e2eprepare2.log`) — `branch tag fix-branch-image-tag (base feat-s3worker)`, 3× `REBUILD` с отпечатками, `[PHASE] e2e-prepare: done in 34 s`, `EXIT=0`. Повторные прогоны `bash-6068699e820943ae` (`/tmp/branch-tag-gate-e2eprepare3.log`, `-4.log`) — после стабилизации отпечатка все 3× `REUSE`, Image ID неизменны, `done in 0 s`, `EXIT=0` (`/tmp/branch-tag-gate-reuse2-summary.log`).
- **Интеграция AdminPanel (`--no-build`):** `bash-914d6ba5e85942ea` — `Passed: 16, Failed: 0, Skipped: 0`, `EXIT=0`; до/после контейнеры/сети/тома не изменились (`/tmp/branch-tag-gate-admin-it-summary.log`).
- **Интеграция EtcdNode (`--no-build`):** `bash-26ce7d2ef45e4597` — `Failed: 1, Passed: 111, Skipped: 0, Total: 112`, `EXIT=1`, длительность 5 m 41 s; в ходе прогона узлы поднимались из `datacluster/etcdnode:fix-branch-image-tag` (`/tmp/branch-tag-gate-it-monitor.log`). Фейл ВНЕ области задачи: `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite` (`SettingsFromEtcdTests.cs:553`) — `ArgumentException: The requested notBefore value (29.08.2025 23:35:00) is earlier than issuerCertificate.NotBefore (25.12.2026 20:17:06)` (`ApiTlsCertificateFactory.cs:80`), дата-зависимый дефект сертификации; не чинился и не перезапускался по правилам. Артефакты: `/tmp/branch-tag-gate-etcd-it.log`, `/tmp/datacluster-etcdn-it-c39bc14d`. Четыре анонимных тома sentinel-тестов удалены own-only (`/tmp/branch-tag-gate-vol-cleanup.log`, томов 305 = до прогона); контейнеров/сетей прогона не осталось.
- **Приёмка панели (безопасно, без старта контура):** `bash-cb2ef0dc86af42df` — `DC_IMAGE_TAG=fix-branch-image-tag docker compose -f deploy/startup-panel/docker-compose.yml up -d`, `GET /api/images` → оба образа `datacluster/{etcdnode,adminpanel}:fix-branch-image-tag`, `POST /api/check` → `docker.ok=true`, оба `present=true`; `docker compose down` выполнен (`/tmp/branch-tag-gate-panel-check2.log`). Полный прогон 13/13 шагов НЕ запускался: на хосте есть чужие контуры/сети (`datacluster-contour`, 4 чужых контейнера), а штатная зачистка панели удаляет объекты по префиксам `etcd-node-`/`etcd-seed`.
- **Проверка двух веток (1, база без харнесса):** `bash-8ccdfaaae4bc4e7a`, `bash-b30ad9d56fe04901`, `bash-832aea03d54449e1` — во временном worktree `tmp-branch-tag-check` (база `feat-s3worker` @ `4e51718`, старый харнесс) `E2ePrepare` пересобрал `datacluster/*:dev`; образы `datacluster/*:fix-branch-image-tag` остались с неизменными Image ID и отпечатками — старый общий `:dev` не перетёр веточный тег. Временный worktree/ветка удалены.
- **Коммит:** `2e50f83` «Харнесс: тег локальных образов по ветке и решение по отпечатку входов» (35 файлов, 890+/137−), в `fix-branch-image-tag`, без мержа; отчёты ревью не закоммичены.
- **Проверка двух веток (2, обе на новом харнессе):** `bash-963a89e69e3c451a`, `bash-144a1436c7be43f6`, `bash-66bf2f18800d4891`, `bash-3f3c02bc92d74216` — временный worktree/ветка `tmp-tag-check-b` от `fix-branch-image-tag` @ `2e50f83`: `E2ePrepare` → `branch tag tmp-tag-check-b (base fix-branch-image-tag)`, для всех трёх образов `TAG-FROM-BASE datacluster/*:fix-branch-image-tag` (одинаковый отпечаток), `done in 1 s`, `EXIT=0`; оба тега сосуществуют, Image ID `fix-branch-image-tag` неизменны; `DataCluster.AdminPanel.IntegrationTests` в ветке `tmp-tag-check-b` → `16/0/0`, `EXIT=0` (тест поднимал контейнер из `datacluster/etcdnode:tmp-tag-check-b`); контейнеров/сетей после прогона не осталось. Временный worktree, ветка и три временных тега удалены.

### 7.5. Итог

Реализовано и принято ревью кода (`branch-image-tag-code-review-3.md`, 0 замечаний): тег по git-ветке (worktree `.git`-файл `gitdir:`, fail-fast detached HEAD), решение по каждому из трёх образов по отпечатку входов (`REUSE` / `TAG-FROM-BASE` / `REBUILD`, fail-safe при неизвестном отпечатке), `[PHASE]`-логи с решением/тегом/отпечатком, `DC_IMAGE_TAG` с дефолтом `:dev` в панели/агенте/compose, канон `arch/etcdnode/processes/m-branch-image-tag.md` до кода. Коммит `2e50f83`, мерж не выполнялся.

**Не проверено:** полный приёмочный прогон панели 13/13 шагов (на хосте чужие контуры/сети, штатная зачистка панели удаляет объекты по префиксам `etcd-node-`/`etcd-seed` — проверен только `docker-check` + `/api/images` + `POST /api/check`); 1 дата-зависимый фейл `SeedBootstrapIntegrationTests.Bootstrap_WritesMissingKeys_Idempotent_NoOverwrite` вне области задачи (не чинился, не перезапускался).

### 7.3. Гейты (после вердикта ревью кода, слот получен)

Все команды — в фоне, полный вывод в `/tmp/branch-tag-gate-*.log`, по одной тяжёлой команде в момент времени, ожидание ≤30 с:

1. `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo`.
2. 7 юнит-серий `dotnet test src/tests/DataCluster.<p>.UnitTests -c Release --no-build --nologo` (Shared.Core, Shared.Docker, Shared.Etcd, Shared.Metrics, EtcdNode, StartupPanel, AdminPanel), ожидается `Skipped: 0`.
3. `dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` → три образа `datacluster/*:fix-branch-image-tag` с Label `dc.image.inputs`; затем повторный прогон → `REUSE` для всех трёх и неизменные Image ID.
4. Две интеграционные серии `--no-build` (AdminPanel, EtcdNode) с зачисткой и телеметрией после каждой.
5. Приёмка панели: `DC_IMAGE_TAG=fix-branch-image-tag docker compose -f deploy/startup-panel/docker-compose.yml up -d`, `GET /api/images`, `POST /api/check` (оба образа `present=true`), старт контура/проверки/stop/down + own-only зачистка.
6. Проверка двух веток: последовательный `E2ePrepare` во временном worktree с другой веткой (не трогая `feat-s3worker-stage-5`, `main` и чужие worktree), сверка сосуществования `datacluster/etcdnode:fix-branch-image-tag` и `datacluster/etcdnode:<другая-ветка>` (ни один не перезаписан), затем удаление временного worktree/ветки.
7. Коммит в `fix-branch-image-tag` (без мержа), финальный отчёт лиду.
