# Процесс M: тег локальных образов по ветке

Уровень 4. Процесс подготовки/docker-тегирования локальных образов,
собираемых из репозитория DataCluster (`datacluster/etcdnode`,
`datacluster/startup-panel`, `datacluster/adminpanel`, `datacluster/s3worker`),
для параллельной работы нескольких worktree/веток на одном docker-хосте.
Внешние образы
(`owns3:dev`, `192.168.0.1:5000/...`) в процесс НЕ входят.

Источник дефолтов образа узла и ключа `/settings/docker/image` —
[../00-etcd-contract.md](../00-etcd-contract.md), описание компонента —
[../01-agent.md](../01-agent.md).

## 1. Имя тега и граница хост/контейнер

- Харнесс (`DataCluster.E2ePrepare`, интеграционные фикстуры) ДО сборки
  выводит имя текущей git-ветки из worktree: `.git` может быть каталогом
  (основной worktree) либо файлом `gitdir: <путь>` (дополнительный worktree;
  читается `<gitdir>/HEAD` → `ref: refs/heads/<ветка>`). Тег =
  санитизированное имя ветки: допустимые символы docker-тега
  `[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}`, прочие заменяются на `-`, длина
  ограничена 128, пустой результат и detached HEAD → fail-fast (отказать,
  а не откатываться на `dev`).
- Тег стабилен на всё время жизни ветки: номер коммита и GUID прогона в
  тег не входят; при пересборке содержимое образа обновляется под тем же
  тегом.
- Внутри контейнера `.git` отсутствует, поэтому production-код
  (`StartupPanel`, `EtcdNode.App`, `S3Worker.App`) тег не вычисляет: он читает
  env `DC_IMAGE_TAG` (санитизация та же) и при его отсутствии использует
  канонический дефолт `:dev`. Compose подставляет
  `${DC_IMAGE_TAG:-dev}` и передаёт `DC_IMAGE_TAG` в контейнеры панели и
  seed-узла: панель старта передаёт тег seed-узлу через
  `ETCDNODE_DOCKER__IMAGES__ETCD_NODE` и env `DC_IMAGE_TAG`, seed/лидер
  инжектирует `DC_IMAGE_TAG` в env managed-узлов EtcdNode ([01-agent.md](../01-agent.md)
  §3, [04-placement.md](../04-placement.md) §2), а агент managed-узла читает
  этот env и поднимает `datacluster/s3worker` с тем же тегом
  ([11-workers.md](../11-workers.md) §5). Один и тот же тег переходит в
  `/settings/docker/image` и `/settings/services/adminpanel/image`. При
  приёмке панели `DC_IMAGE_TAG` обязан совпадать с тегом git-ветки
  (`DataCluster.E2ePrepare` всегда выводит тег из ветки, а не из env).
- Локально собранные образы (включая `<branch-tag>` и перетегированные из
  базовой ветки) остаются на docker-хосте; `docker push` в registry
  запрещён.
- Четвёртый локальный образ `datacluster/s3worker` собирается харнессом на
  хосте под тем же тегом ветки `DC_IMAGE_TAG` (дефолт `:dev` при отсутствии
  env), что и остальные три образа, и в registry не кладётся.

## 2. Отпечаток входов образа

Для каждого из четырёх образов вычисляется детерминированный отпечаток
всех его входов: исходники сервиса (включая `src/DataCluster.S3Worker.App`
и `src/DataCluster.S3Worker.Core` для `datacluster/s3worker`), общие
`DataCluster.Shared.*`,
`frontend/**` (только для `adminpanel`), `docker/<svc>/**`,
`Directory.Packages.props`, `src/DataCluster.slnx` и image ID базовых
образов из `FROM` соответствующего Dockerfile. Отпечаток записывается в
Label собираемого образа `dc.image.inputs=<hash>` и читается через
`docker image inspect`. Изменение любого входа меняет отпечаток;
невозможность вычислить или сверить отпечаток трактуется как «неизвестно»
и ведёт к пересборке.

## 3. Состояния и переходы (таблица всех значений)

| Состояние | Условие входа | Действие | Следующее состояние |
| --- | --- | --- | --- |
| `NO_BRANCH` | Ветка не определена (detached HEAD, отсутствует git-факт) | fail-fast с сообщением, без сборки и без отката на `:dev` | terminal `FAILED` |
| `TAG_READY` | Имя ветки получено и санитизировано в `<branch-tag>` | Вычислить отпечаток входов по каждому из четырёх образов | `FINGERPRINT_READY` / `REBUILD` (отпечаток неизвестен: базовый FROM-образ не стянут) |
| `FINGERPRINT_READY` | Текущий отпечаток `H` готов для образа `datacluster/<svc>` | Прочитать Label `dc.image.inputs` у `datacluster/<svc>:<branch-tag>` | `REUSE` / `TAG_FROM_BASE` / `REBUILD` |
| `REUSE` | Образ `<branch-tag>` есть, его Label == `H` | Не запускать publish/build; `[PHASE]`-строка `REUSE` с тегом и отпечатком | `TEST_READY` |
| `TAG_FROM_BASE` | `<branch-tag>` отсутствует; базовая ветка (ближайший локальный веточный предок HEAD по времени коммита, tie-break по имени ветки) даёт `<base-tag>`; у `datacluster/<svc>:<base-tag>` Label == `H` | Локальный `docker tag <svc>:<base-tag> <svc>:<branch-tag>`; `[PHASE]`-строка `TAG-FROM-BASE`; без push | `TEST_READY` |
| `REBUILD` | Label `<branch-tag>` отличается от `H`, либо отсутствует и `TAG_FROM_BASE` не применим, либо отпечаток неизвестен (базовый FROM-образ ещё не стянут) | publish на хосте → `docker build` (с `--label dc.image.inputs=H`, если `H` известен; базовый FROM-образ подтягивается docker при сборке) `-t <svc>:<branch-tag>`; `[PHASE]`-строки с таймингом; без push | `TEST_READY` / `FAILED` |
| `TEST_READY` | Все четыре образа доступны под `<branch-tag>` | Интеграционные харнессы берут `<branch-tag>` из той же функции; приёмка панели передаёт `DC_IMAGE_TAG=<branch-tag>` | terminal `DONE` |
| `FAILED` | Fail-fast или ошибка docker/publish | Сохранить полный лог, контейнеры/сети/тома не создаются либо снимается телеметрия по общим правилам | terminal `FAILED` |

Порядок проверки для каждого образа: `REUSE` → `TAG_FROM_BASE` → `REBUILD`.
Пересборка под тем же тегом меняет Image ID; надзор сервисов сравнивает
Image ID, а не строку тега ([e-services.md](e-services.md) §5), поэтому
дрифт обнаруживается.

## 4. Телеметрия и параллельность

Каждая фаза печатает `[PHASE]` с решением (`REUSE` / `TAG-FROM-BASE` /
`REBUILD`), тегом, отпечатком и таймингом по каждому из четырёх образов:
по логам должно быть видно, какой код попал в тест. Разные ветки имеют разные
теги и не перетирают друг друга; тяжёлые прогоны одной ветки идут по очереди,
подготовка внутри одного worktree взаимоисключается локом
`artifacts/e2e/.prepare.lock`.
