# Этап 6: EtcdNode — имплементер `s3worker` — План реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Реализовать в EtcdNode имплементер `s3worker` общего интерфейса `IWorkerImplementer`: спецификацию docker-контейнера, подъём/останов/устранение дрифта, атрибутированную чистку и интеграцию в реестр имплементеров и `ReconcileLoop`, с обновлением канона `arch/` до кода и покрытием юнит- и интеграционными тестами в гейте из трёх серий.

**Architecture:** Канон `arch/etcdnode/**` (этап 1) задаёт общий интерфейс имплементеров и процесс выравнивания; этапы 3–5 дали ветку «тип + количество», реестр/цикл выравнивания, серверные серты воркеров и секцию `/api/s3worker/*`. Этап 6 добавляет только недостающий имплементер `s3worker` и точечно дополняет канон при реальном пробеле, не меняя общий контракт.

**Tech Stack:** .NET 11, C# (`LangVersion=latest`, `Nullable=enable`, `TreatWarningsAsErrors=true`), xUnit, Docker Engine API через `DataCluster.Shared.Docker` (`DockerEngine`), `DataCluster.E2ePrepare`, `DataCluster.EtcdNode.UnitTests`, `DataCluster.EtcdNode.IntegrationTests`.

**Spec:** `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§1–§5, §7, §8 этап 6); черновик `docs/superpowers/2026-12-20-datacluster-s3worker/draft.md`.

## Global Constraints

- Работать ТОЛЬКО в worktree `.worktrees/feat-s3worker-stage-6`, ветка `feat-s3worker-stage-6`; стартовая база `BASE_S6` = актуальный `feat-s3worker` на старте (`f9f0ed7`), без обязательного мержа до Task 1; перед гейтами (до Task 7) — повторная подтяжка `git merge --no-ff feat-s3worker` (этап 8), финальная база гейта объёма `BASE_S6_GATE` = последний мерж-коммит в `f9f0ed7..HEAD`; не мержить ни в `feat-s3worker`, ни в `main`; `main`, другие worktrees и чужие docker-объекты (`startup-panel`, `adminpanel-8e52`, `etcd-node-8e52-*`, `datacluster-contour`, `startup-panel_default`) не трогать.
- Буква приказа: ТОЛЬКО этап 6 — имплементер `s3worker` и точечное дополнение своей части `arch/` при реальном пробеле; не переписывать спеку и не добавлять требований вне этапа 6. Решение пользователя по общему контракту образов: этап 8 обновляет канон EtcdNode и харнесс под **четвёртый локальный образ `datacluster/s3worker` с тегом ветки `DC_IMAGE_TAG` вместо фиксированного `:dev`**; этап 6 НЕ закрепляет `:dev` в своём каноне/коде и перед реализацией подтягивает актуальный `feat-s3worker` для согласования с этапом 8 (`arch/etcdnode/processes/m-branch-image-tag.md`, `src/tests/BranchImageTag.cs`, `DataCluster.E2ePrepare`). `owns3:dev` — внешний образ, в этапе 6 не собирается.
- [x] Согласование с этапом 8 по контракту образов (решение пользователя: `datacluster/s3worker` с тегом ветки `DC_IMAGE_TAG`, без фиксированного `:dev`)
- Канон первичен: сначала `arch/`, потом код; ссылки в `arch/` строго иерархичны (родитель/сосед/непосредственный ребёнок), факты не дублируются, процессы описываются в отдельных файлах процессов.
- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами, тесты только с `--no-build`, env-префикс при самой команде (не `export`).
- Команды и скрипты — только в фоне, job id фиксируется, полный вывод в файл (без `tail`/`head`/фильтрации), ожидание `job_output` ≤ 30 с; после старта тестов — в течение 15 с проверить старт по логам, далее каждые ≤ 2 мин проверять отсутствие зависаний; тест дольше 5 мин — онлайн-разбор логов без остановки и без увеличения таймаутов.
- Тяжёлые прогоны (Release-сборка, `DataCluster.E2ePrepare`, интеграционные серии) — по очереди, один в момент времени, только после подтверждения слота у лида задачи (этап 6 идёт параллельно с этапом 8, см. `stage-6/lead-log.md:19`). При планировании тяжёлые прогоны НЕ запускаются.
- Зачистка контейнеров/томов/сетей после КАЖДОЙ тестовой серии own-only по GUID; телеметрия обязательна; скипов нет; budgets/таймауты не менять; P/Invoke запрещён; обход недоступных ресурсов — только через `/tmp` без правок репозитория и без подмены результата.
- Логи агента и тестов не содержат значений секретов (`S3W_ETCD_BACKUP_*`, `key_pem`, клиентский ключ, `client_ca_key_pem`).

## Чек-лист разделов плана

- [ ] Сверка канона `arch/etcdnode/**` со спекой и кодом на базе `f9f0ed7` (§0)
- [ ] Таблица «спека → задача» и счётчики тестов (§1)
- [ ] Карта файлов, порядок и параллельность, границы по файлам (§2)
- [ ] Задачи 1–7 (цель, шаги, TDD-фазы, файлы, критерии готовности, риски, откат) (§3)
- [ ] Негативные и граничные сценарии (§3.9)
- [ ] Гейт из трёх серий, телеметрия, зачистка (§4)
- [ ] Измеримые критерии готовности (§5)
- [ ] Объём, риски, откат, гейт объёма, непроверенное (§6–§8)
- [x] Точечные правки по ревью плана N1–N12 (канон `enums.md` §11, redaction спец-пары, фактические счётчики `task7-gates.log`, TDD-фазы, DI, гейты зачистки/объёма, Tech Stack, ссылки)
- [x] Точечные правки по повторному ревью N4, N13–N16 (однострочный якорь `f-api-tls.md:96`, фабрика `S3WorkerImplementer` в DI, красная фаза Task 3, цепочка Task 5→6→7, счётчик Task 5)
- [x] Согласование с этапом 8 по четвёртому образу `datacluster/s3worker` с тегом ветки `DC_IMAGE_TAG` (N17: без `:dev` в каноне/коде, подтяжка актуального `feat-s3worker`)
- [x] Точечные правки по третьему ревью N18–N19 (окно красной фазы Task 6, валидный EKU `clientAuth` при засеве клиентского серта)
- [x] Точечные правки по четвёртому ревью N20–N21 (якорь `'дрифту спецификации'` в Task 1/§5, база гейта объёма `BASE_S6` после мержа этапа 8)
- [x] Точечные правки по пятому ревью N22–N23 (`git merge --no-ff feat-s3worker` для `BASE_S6`, единая политика полного teardown при любом исходе)
- [x] Решение пользователя (вариант б): старт Task 1 на актуальном `feat-s3worker` (`BASE_S6 = f9f0ed7`) без ожидания этапа 8; повторная подтяжка `git merge --no-ff feat-s3worker` перед гейтами, база гейта объёма — последний мерж-коммит `BASE_S6_GATE`; конфликты в `11-workers.md` §5 / `enums.md` §9 — в пользу канона этапа 8 с сохранением аддитивной правки этапа 6

## 0. Контекст, сверка канона и фактического кода (стартовая база `BASE_S6 = f9f0ed7`, финальная база гейта `BASE_S6_GATE` после подтяжки этапа 8)

### 0.1. Что уже зафиксировано каноном (проверено чтением)

| Факт этапа 6 | Канон (точный раздел) | Фактическое состояние кода на `f9f0ed7` |
|---|---|---|
| Ветка «тип + количество» `/workers/counts/<type>`, строковое целое ≥ 0; для `s3worker` — `/workers/counts/s3worker`, писатель `PUT .../workers/{type}/count`, читатель `ReconcileLoop` | `00-etcd-contract.md` §1 (стр. 38), §2 (стр. 152–155), §6.2 (стр. 377–388); `11-workers.md` §1 (стр. 14–30) | `WorkerCountKeys.cs:7–27`, `WorkerCountHandler.cs`, `WorkerReconcileProcess.cs:17–52` готовы |
| Общий интерфейс из 5 элементов (`Type`, `CompareDesiredWithFactAsync`, `StartOneAsync`, `StopOneAsync`, `GetAddressAndStatusAsync`), общая реализация 5-го элемента | `11-workers.md` §2 (стр. 32–44); `12-worker-coordination.md` §1–§3 | `IWorkerImplementer.cs:5–16`, `WorkerImplementerBase.cs:6–28`; реестр `Program.cs:325–329` содержит ТОЛЬКО `["etcdnode"]` |
| Три метки атрибуции (`datacluster.managed=true`, `datacluster.worker.type`, `datacluster.worker.instance`), own-only, `count=0`, разовая потеря отметки не меняет `actual` | `11-workers.md` §3 (стр. 46–62); `processes/i-worker-reconcile.md` §2 (стр. 28–38), §4 (стр. 46–52) | `WorkerAttribution.cs:6–41`, `ContainerSpec.Labels` (`IDockerEngine.cs:198`, `DockerEngine.cs:1140+`), `WorkerContainerLister.cs:14–66` готовы |
| Бюджет «не более одного действия на каждый тип за тик», порядок типов `Ordinal`, потеря лидерства прерывает тик | `processes/i-worker-reconcile.md` §1, §3 (стр. 40–44), §5; `08-operability.md` §1 | `WorkerReconcileBudget.cs:5–26`, `WorkerReconcileProcess.cs:20–47`, `LeaderTick.cs`/`ReconcileLoop.cs` готовы |
| Имя `s3worker-<n>` (`<n>` — 16 строчных hex, случайный на каждое создание), образ `datacluster/s3worker` с тегом ветки `DC_IMAGE_TAG` по [processes/m-branch-image-tag.md](processes/m-branch-image-tag.md) (этап 8; `:dev` не закрепляется), сеть `/settings/docker/network`, API `:8080` без host-публикации, `/var/run/docker.sock:/var/run/docker.sock`, env клиентского серта, env спец-пары, серверный серт НЕ в env, политика перезапуска не ставится | `11-workers.md` §5 (стр. 81–98); `processes/enums.md` §9 (стр. 122); `processes/m-branch-image-tag.md` §1–§4 (этап 8); `00-etcd-contract.md` §1 (стр. 37, 41–42), §5 (стр. 242), §2 (стр. 184–185) | Реализации имплементера `s3worker` НЕТ; на базе `f9f0ed7` в `11-workers.md` §5 / `enums.md` §9 ещё закреплён `datacluster/s3worker:dev`, `BranchImageTag` и `E2ePrepare` не включают `s3worker` — согласование с этапом 8 при подтяжке `feat-s3worker`; `SettingsKeys.cs` не содержит ключей `/settings/s3worker/etcd-backup/**`, `EtcdDomainKeys.cs` не содержит ключа `/workers/api_tls/clients/s3worker` |
| Клиентский серт `s3worker` в `/workers/api_tls/clients/s3worker` (CN `s3worker`, EKU `clientAuth`), `client_ca_pem` ключа `/workers/api_tls/etcdnode`; главный CA (`client_ca_pem` + `client_ca_key_pem`) никому не отдаётся | `00-etcd-contract.md` §1 (стр. 34, 37), §2 (стр. 134–138); `09-api-sections.md` §3 (стр. 45), §5 (стр. 80–84), §7 (стр. 121–126); `processes/f-api-tls.md` §1 (стр. 24–28), §4 (стр. 84–89) | `ApiTlsProcess.cs:208–270` выпускает клиентские серты ТОЛЬКО для `/settings/services/**` с `api-client=true` → **реальный пробел кода**: `/workers/api_tls/clients/s3worker` не выпускается; `ApiTlsJson.ParseClient`, `ApiTlsValidator.IsClient`, `TestPki.IssueCertificate` готовы |
| Серверный серт по экземпляру `(type, instance)`, доставка по `POST /api/s3worker/server-cert`, атрибутированные контейнеры из docker-факта | `00-etcd-contract.md` §1 (стр. 40), §2 (стр. 156–170); `processes/k-worker-server-cert.md` §1–§4 | `WorkerContainerLister.cs`, `WorkerServerCertIssuer.cs`, `S3WorkerServerCertHandler.cs` готовы этапами 4–5; в этапе 6 не меняются |
| Redaction `/settings/s3worker/etcd-backup/**` (полная маска) и `/workers/api_tls/servers/**`, `/workers/api_tls/clients/<имя>` (`key_pem`) | `09-api-sections.md` §5 (стр. 73–105) | `AdminPanelKeysHandler.TryRedact` (`AdminPanelKeysHandler.cs:107–153`) этапом 4 маскирует только `/workers/api_tls/**`; ветка для `/settings/s3worker/etcd-backup/**` **отсутствует** — **реальный пробел кода**, закрывается Task 2 (по `stage-4/plan.md:710`) |
| Перечисления: типы воркеров, статусы, состояния выравнивания/координации/серта | `processes/enums.md` §9–§13 (стр. 113–177) | §11 (`IN_SYNC`/`START_ONE`, стр. 145–149) требует синхронизации с I §2 после дополнения дрифта спецификации — Task 1; остальные таблицы полны |
| Область `e-services` сужена до сервисов, не переведённых на воркеров (`adminpanel`); `s3worker` сопровождается процессом I | `00-etcd-contract.md` §6 (стр. 308–315); `11-workers.md` §1 (стр. 23–30); `processes/e-services.md` §1 (стр. 15–24); `processes/i-worker-reconcile.md` §1 (стр. 9–21) | `ManagedServiceProcess.cs` работает только с `/settings/services/**`; `Program.cs:325–329` — реестр имплементеров |

### 0.2. Реальные пробелы канона, устраняемые Task 1 ДО кода

Проверены все разделы из задания: `11-workers.md` §5, `00-etcd-contract.md` §1/§6, `09-api-sections.md` §5, `processes/i-worker-reconcile.md`, `processes/enums.md`, `processes/e-services.md`, `processes/k-worker-server-cert.md`, а также `processes/f-api-tls.md`, `12-worker-coordination.md`, `README.md`. Дублирование фактов не допускается — дополняются только четыре точечных места (плюс замена фиксированного `:dev` на тег ветки по решению пользователя, согласованная с этапом 8):

1. **`11-workers.md` §5** — не указаны `hostname` и `network-alias` контейнера `s3worker-<n>`, хотя §2 (стр. 42) требует их в спецификации и для `adminpanel` они заданы в `00-etcd-contract.md` §6.1 (стр. 359) и `processes/e-services.md` §3 (стр. 60). Дополнить: `hostname` и `network-alias` = `s3worker-<n>`; `<n>` генерируется заново при каждом создании и не совпадает с именами существующих docker-контейнеров (при коллизии — повторная генерация); тома (если создаются) — только с тремя метками атрибуции из §3, ссылка, не пересказ; **образ `datacluster/s3worker` с тегом по [processes/m-branch-image-tag.md](processes/m-branch-image-tag.md) (`DC_IMAGE_TAG` / тег ветки, этап 8) вместо фиксированного `:dev`** — единственное место канонического образа, подробности тегирования не дублируются.
2. **`processes/i-worker-reconcile.md` §2 и §4 + `processes/enums.md` §11** — процесс описывает только числовой дрифт (`actual != desired`), не описывая устранение дрифта самой спецификации атрибутированного контейнера `s3worker` (образ/Env/монтирования/сеть/метки/отсутствие host-публикации/политика перезапуска). Дополнить в dedicated process-файле (А2): в таблице §2 уточнить условие `IN_SYNC` и **столбец «Условие»** строки `START_ONE` (расхождение спецификации), действие при расхождении (в пределах одного действия на тип за тик: `stop` → `remove` → `create` → `start` с новым `<n>` и атрибуцией); в §4 добавить ТОЛЬКО правило про удаление атрибутированных томов/отметки заменяемого экземпляра со ссылкой на уже зафиксированные `:48–50` правила 409/304/404, без их пересказа; привести условия `IN_SYNC`/`START_ONE` единственной таблицы `enums.md` §11 в соответствие с I §2 ссылкой, без пересказа.
3. **`processes/f-api-tls.md` §4 (стр. 93–96)** — последнее предложение отсылает пересоздание контейнера `s3worker` с новым инжектом к `e-services.md` §5, что противоречит `e-services.md` §1 (стр. 15–24), `11-workers.md` §1 (стр. 23–30) и `00-etcd-contract.md` §6 (стр. 308–315): `s3worker` не входит в область `e-services`. Заменить ссылку на `../11-workers.md` §5 и `i-worker-reconcile.md` §2 (соседний уровень 4 + родитель уровень 3 — иерархия соблюдена).

Остальные проверенные разделы пробелов не имеют: `00-etcd-contract.md` §1/§6 уже фиксирует спец-пару, `/workers/counts/<type>`, `/workers/api_tls/clients/s3worker` и `/settings/docker/network`; `09-api-sections.md` §5 уже требует маскировать `/settings/s3worker/etcd-backup/**` (реализация — Task 2); `processes/e-services.md`, `processes/k-worker-server-cert.md` полны. Обновление `processes/m-branch-image-tag.md`, `src/tests/BranchImageTag.cs` и `DataCluster.E2ePrepare` под четвёртый локальный образ выполняет **этап 8**; этап 6 перед началом Task 1 подтягивает актуальный `feat-s3worker` и если этап 8 уже внёс контракт в `11-workers.md` §5 / `enums.md` §9, не переписывает и не откатывает его, а использует как есть.

### 0.3. Границы и неаддитивные правки, которые НЕ выполняются

Не меняются: `spec.md`, `draft.md`, планы и логи этапов 1–5 и 7, `AGENTS.md`, `README.md`, `src/Directory.*.props`, `src/DataCluster.slnx`, `docker/**`, `deploy/**`, `frontend/**`, `DataCluster.E2ePrepare`, `WorkerServerCertIssuer.cs`, `WorkerContainerLister.cs`, `WorkerCoordinationStore.cs`, `WorkerCountHandler.cs`, `AdminPanelWorkersHandler.cs`, `LeaderTick.cs`, `ReconcileLoop.cs`, `EtcdNodeApiAuthMiddleware.cs`, `ApiModule.cs`, `EtcdApiMetrics.cs`, `Options.cs`, `SettingsValidation.cs`, `EtcdStartupChecks.cs`, `ManagedServiceProcess.cs`, `EtcdNodeDriver.cs`, `EtcdNodeWorkerImplementer.cs`, `WorkerReconcileProcess.cs`, `IWorkerImplementer.cs`, `WorkerImplementerBase.cs`, `WorkerAttribution.cs`, `WorkerReconcileBudget.cs`, `Shared.*`, все проекты AdminPanel/StartupPanel и все существующие тесты (кроме аддитивных дополнений `ApiTlsProcessTests.cs` и `AdminPanelKeysHandlerTests.cs`).

Если при реализации выяснится необходимость неаддитивной правки одного из перечисленных файлов — остановиться и доложить лиду точное место (`файл:строка`, что было/что стало), не применяя правку самовольно.

## 1. Таблица «спека → задача» и счётчики тестов

| Пункт спеки / канона | Требование этапа 6 | Задача | Новых тестов |
|---|---|---|---|
| §8 п. 6, `11` §5, `00` §1/§6, `09` §5, `I`, `enums` §11, `e-services`, `K`, `F` §4 | Аудит канона и точечное дополнение реальных пробелов ДО кода | Task 1 | — (grep-гейт канона) |
| §8 п. 6, §5.3, §6.2, `11` §2/§3/§5, `00` §1/§2/§5, `F` §5, `09` §5, `M` (этап 8) | Спецификация контейнера `s3worker`: `s3worker-<n>` (16 hex), hostname/alias, `datacluster/s3worker` с тегом ветки `DC_IMAGE_TAG` (не `:dev`), `/settings/docker/network`, `:8080` без host-публикации, `docker.sock`, env клиентского серта и спец-пары, серверный серт не в env, `RestartPolicy="no"`, 3 метки, тома только с атрибуцией; fail-fast на полупаре и пустом теге, логи без секретов; redaction `/settings/s3worker/etcd-backup/**` в `POST /api/admin-panel/keys` | Task 2 | 12 + 1 |
| §5.3, `00` §1/§2, `09` §3, `F` §1/§4 | Безусловный выпуск `/workers/api_tls/clients/s3worker` (CN `s3worker`, EKU `clientAuth`) лидером вне деклараций `/settings/services/**`, с проверкой валидности | Task 3 | 3 |
| §8 п. 6, §4.2–§4.3, `11` §2/§3/§5, `I` §2–§5, `00` §1/§2, `12` §1–§3 | `IWorkerImplementer` для `s3worker`: `CompareDesiredWithFactAsync`, `StartOneAsync`, `StopOneAsync` (`stop` → `remove` → удаление только атрибутированных томов и отметки `/workers/coordination/s3worker/heartbeats/<instance>`), устранение дрифта, унаследованное `GetAddressAndStatusAsync`, бюджет тика, 409/404/304, takeover | Task 4 | 14 |
| §8 п. 6, §4.2–§4.3, `11` §1–§2, `I` §1/§3 | Регистрация `"s3worker"` в реестре имплементеров `Program.cs`; один контейнер на тип за тик, несколько типов за тик, `count=0` до нуля | Task 5 | 5 |
| §7, `AGENTS.md`, `TESTS.md`, архитектура E2E | Живые интеграции с GUID-изоляцией, полным teardown, телеметрией, own-only чисткой, ассертом чистоты и проверкой redaction | Task 6 | 6 |
| §7, `README.md:33-57`, `TESTS.md` | Гейт из трёх серий, зачистка после каждой серии, телеметрия, без скипов и изменения бюджетов | Task 7 | — |

**Счётчики тестов (база `f9f0ed7` = фактический финальный прогон этапа 5, `stage-5/task7-gates.log:30–37,45,50,56`):**

| Набор | База | Новых | Итого ожидаемо |
|---|---|---|---|
| Task 2 (`Workers/S3WorkerSpecBuilderTests` + `App/AdminPanelKeysHandlerTests`, аддитивно) | 0 + 11 | 12 + 1 | 12 + 12 |
| Task 3 (`Services/ApiTlsProcessTests`, аддитивно) | 12 | 3 | 15 |
| Task 4 (`Workers/S3WorkerImplementerTests`) | 0 | 14 | 14 |
| Task 5 (`App/WorkerReconcileS3WorkerTests`) | 0 | 5 | 5 |
| `DataCluster.EtcdNode.UnitTests` | 698 | 35 | **733** |
| Все 7 юнит-серий (`82 / 92 / 128 / 28 / 733 / 186 / 169`) | 1383 | 35 | **1418** |
| `DataCluster.EtcdNode.IntegrationTests` | 121 | 6 | **127** |
| `DataCluster.AdminPanel.IntegrationTests` | 16 | 0 | **16** |

## 2. Карта файлов, порядок и параллельность

Правило «один файл — один трек»: множества файлов Tasks 1–6 попарно не пересекаются; `Program.cs` правится ТОЛЬКО в Task 5; `ApiTlsProcess.cs` и `ApiTlsProcessTests.cs` — ТОЛЬКО в Task 3; `AdminPanelKeysHandler.cs` и `AdminPanelKeysHandlerTests.cs` — ТОЛЬКО в Task 2.

### 2.1. Создаёт этап 6 (новые файлы)

| Файл | Задача | Ответственность |
|---|---|---|
| `src/DataCluster.EtcdNode.Core/Workers/S3WorkerSpecBuilder.cs` | Task 2 | Чистое построение `S3WorkerContainerSpec`: `<n>` (16 hex, CSPRNG), hostname/alias, env, 3 метки, `Binds`, `RestartPolicy="no"`, без host-публикации; fail-fast на полупаре |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/S3WorkerSpecBuilderTests.cs` | Task 2 | 12 юнит-тестов спецификации |
| `src/DataCluster.EtcdNode.App/Workers/S3WorkerImplementer.cs` | Task 4 | `IWorkerImplementer` для `s3worker`: сравнение, подъём, замена по дрифту, останов/атрибутированная чистка |
| `src/tests/DataCluster.EtcdNode.UnitTests/Workers/S3WorkerImplementerTests.cs` | Task 4 | 14 юнит-тестов с `FakeS3WorkerDockerEngine` + `FakeEtcdGateway` |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerReconcileS3WorkerTests.cs` | Task 5 | 5 тестов связки `WorkerReconcileProcess` + реестр из двух типов (вкл. проверку регистрации в `Program.cs`) |
| `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/S3WorkerImplementerLiveTests.cs` | Task 6 | 6 живых интеграционных сценариев в изолированном контуре |

### 2.2. Изменяет этап 6 (точечно / аддитивно)

| Файл | Задача | Объём правки |
|---|---|---|
| `arch/etcdnode/11-workers.md` | Task 1 | §5: hostname/network-alias `s3worker-<n>`, правило генерации `<n>`, ссылка на метки томов §3, образ `datacluster/s3worker` с тегом по `m-branch-image-tag.md` вместо `:dev` (при согласовании с этапом 8) |
| `arch/etcdnode/processes/i-worker-reconcile.md` | Task 1 | §2: условие `IN_SYNC`, условие и действие `START_ONE` при дрифте спецификации; §4: только правило про атрибутированные тома/отметку заменяемого экземпляра со ссылкой на `:48–50` |
| `arch/etcdnode/processes/f-api-tls.md` | Task 1 | §4 (стр. 93–96): ссылка на `11-workers.md` §5 + `i-worker-reconcile.md` §2 вместо `e-services.md` §5 |
| `arch/etcdnode/processes/enums.md` | Task 1 | §11 (стр. 145–149): условия `IN_SYNC`/`START_ONE` приведены к I §2 ссылкой, без пересказа |
| `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs` | Task 2 | +3 константы: `S3WorkerEtcdBackupPrefix`, `S3WorkerEtcdBackupAccessKey`, `S3WorkerEtcdBackupSecretKey` |
| `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs` | Task 2 | +1 константа `S3WorkerClientCertKey = "/workers/api_tls/clients/s3worker"` |
| `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` | Task 3 | `ProcessClientsAsync`: безусловная обработка `clients/s3worker` после деклараций, по таблице `F` §4 |
| `src/DataCluster.EtcdNode.App/Program.cs` | Task 5 | +1 регистрация `S3WorkerImplementer`; +1 запись `["s3worker"] = ...` в словарь `IReadOnlyDictionary<string, IWorkerImplementer>` (строки 325–329) |
| `src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs` | Task 3 | +3 теста безусловного выпуска `clients/s3worker` (аддитивно) |
| `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` | Task 2 | `TryRedact`: ветка для `/settings/s3worker/etcd-backup/**` → `false`, фиксированный `error` (`{"key","error"}` без `value_b64`) |
| `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` | Task 2 | +1 тест redaction спец-пары (аддитивно) |

### 2.3. Порядок и параллельность

```text
Task 1 (канон ДО кода)
   │
   ├──> Task 2 (Core: S3WorkerSpecBuilder + ключи + redaction + 13 юнитов) ──┐
   └──> Task 3 (Core: ApiTlsProcess + 3 юнита) ─────────────────┤
                                                                ├─> Task 4 (App: S3WorkerImplementer + 14 юнитов)
                                                                │          │
                                                                 └──────────┴─> Task 5 (Program.cs + 5 юнитов)
                                                                                   │
                                                                                   ▼
                                                                             Task 6 (6 живых интеграций)
                                                                                   │
                                                                                   ▼
                                                                             Task 7 (гейт из трёх серий)
```

- **Последовательно:** `1` → `{2, 3}` → `4` (ждёт 2; может идти параллельно с 3) → `5` (ждёт 4 и 3) → `6` (ждёт 5) → `7`.
- **Параллельно (до 2 задач одновременно, без пересечений по файлам):** `Task 2 + Task 3`; `Task 3 + Task 4` (если Task 3 ещё работает). Task 7 файлов не меняет.
- **Окно красной фазы Task 6 (N18):** файл `S3WorkerImplementerLiveTests.cs` и его красная фаза (`Task 6 Шаг 1`: `CS0246` на `S3WorkerImplementer`, `grep → 0`) выполняются в окне Tasks 2–5 **до** завершения Tasks 4–5 (на стартовой базе `BASE_S6 = f9f0ed7` + Tasks 1–3); по файлам Task 6 не пересекается с Tasks 2–5 (§2.1), а зелёная фаза (`Task 6 Шаг 2`) выполняется строго после Tasks 4–5 и повторной подтяжки этапа 8. Порядок зелёных фаз остаётся цепочкой `5 → 6 → 7`.
- Тяжёлые прогоны (Release-сборка, `DataCluster.E2ePrepare`, интеграционные серии) — строго по очереди, после подтверждения слота у лида задачи; лёгкие юнит-тесты допустимы параллельно.

## 3. Задачи

### Task 1: Канон до кода — четыре точечных дополнения `arch/etcdnode/**`

**Цель:** до касания кода закрыть реальные пробелы канона (§0.2), не дублируя факты и сохраняя иерархию ссылок.

**Условие старта (вариант б):** пауза в ожидании этапа 8 снята — Task 1 начинается сейчас на актуальном `feat-s3worker` (`BASE_S6 = f9f0ed7`), обязательный `git merge --no-ff feat-s3worker` до Task 1 НЕ требуется. При повторной подтяжке этапа 8 перед гейтами (до Task 7) конфликты в `arch/etcdnode/11-workers.md` §5 и `arch/etcdnode/processes/enums.md` §9 разрешаются **в пользу канона этапа 8** (образ `datacluster/s3worker` с тегом `DC_IMAGE_TAG`), а аддитивная правка этапа 6 (hostname/network-alias, генерация `<n>`, атрибуция томов, условия `IN_SYNC`/`START_ONE` в I §2 и `enums.md` §11) сохраняется; прочие файлы этапа 8 (`m-branch-image-tag.md`, `BranchImageTag.cs`, `E2ePrepare`, `README.md` и др.) принимаются по факту мержа. Копирование файлов этапа 8 в рабочее дерево вместо мержа НЕ допускается.

**Файлы:** Modify `arch/etcdnode/11-workers.md` (§5), `arch/etcdnode/processes/i-worker-reconcile.md` (§2, §4), `arch/etcdnode/processes/enums.md` (§11), `arch/etcdnode/processes/f-api-tls.md` (§4).

**Interfaces:**
- Consumes: канон (`11-workers.md` §2/§3/§5, `00-etcd-contract.md` §1/§2/§5/§6, `09-api-sections.md` §5, `processes/enums.md` §9/§11, `processes/e-services.md` §1, `processes/k-worker-server-cert.md` §1–§4, `processes/f-api-tls.md` §4, `processes/m-branch-image-tag.md` по состоянию актуального `feat-s3worker` после этапа 8).
- Produces: каноническая спецификация `s3worker` (hostname/alias, генерация `<n>`, тома только с атрибуцией), правило устранения дрифта спецификации в процессе I, корректная ссылка из F §4 на процесс I вместо `e-services`.

- [ ] **Шаг 1 (красная фаза канона):** четыре команды в фоне, полный лог в файл:
  `grep -c 'hostname и network-alias' arch/etcdnode/11-workers.md > /tmp/datacluster-stage6-checks/t1-red-1.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t1-red-1.log` → `0` (факт в §5 отсутствует; `EXIT=1` для `grep -c` с нулём);
  `grep -c 'дрифту спецификации' arch/etcdnode/processes/i-worker-reconcile.md > /tmp/datacluster-stage6-checks/t1-red-2.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t1-red-2.log` → `0`;
  `grep -c 'расхождение спецификации' arch/etcdnode/processes/enums.md > /tmp/datacluster-stage6-checks/t1-red-3.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t1-red-3.log` → `0`;
  `grep -n '\[e-services.md\](e-services.md)' arch/etcdnode/processes/f-api-tls.md | grep '^96:' > /tmp/datacluster-stage6-checks/t1-red-4.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t1-red-4.log` → `EXIT=0`, ровно `1` вхождение на строке `96` из `4` вхождений `[e-services.md](e-services.md)` (строки `8, 96, 104, 131`); причина: ссылка на `e-services` для `s3worker` противоречит `e-services.md` §1.
- [ ] **Шаг 2 (зелёная фаза, точечные правки):**
  1. `11-workers.md` §5: после первого пункта добавить «hostname и network-alias контейнера — `s3worker-<n>` (DNS-имя в сети `/settings/docker/network`, SAN серверного серта по [00-etcd-contract.md](00-etcd-contract.md) §1)»; уточнить «`<n>` генерируется заново при каждом создании и не совпадает с именами существующих docker-контейнеров; при совпадении генерация повторяется»; добавить «Тома (если создаются) — только с тремя метками атрибуции из §3 настоящего документа»; заменить «образ `datacluster/s3worker:dev`» на «образ `datacluster/s3worker` с тегом ветки `DC_IMAGE_TAG` по [processes/m-branch-image-tag.md](processes/m-branch-image-tag.md)» (если этап 8 уже внёс эту замену при подтяжке `feat-s3worker` — оставить её без повтора и без отката).
  2. `processes/i-worker-reconcile.md` §2: в строке `IN_SYNC` после «`actual == desired` по docker-факту атрибутированных контейнеров типа» добавить «и спецификация каждого контейнера совпадает с [../11-workers.md](../11-workers.md) §5»; в строке `START_ONE` **в столбец «Условие»** добавить «`actual < desired` либо расхождение спецификации атрибутированного контейнера ([../11-workers.md](../11-workers.md) §5)», а в столбец «Действие» — «(при расхождении спецификации: замена одного атрибутированного контейнера `stop` → `remove` → `create` → `start` с новым `<n>` в рамках того же одного действия на тип за тик)». В §4 добавить ТОЛЬКО пункт «При замене по дрифту спецификации удаляются только атрибутированные тома заменяемого экземпляра и его отметка из `/workers/coordination/<type>/heartbeats/<instance>`; правила 409/304/404 применяются по :48–50 настоящего документа», без пересказа этих правил.
  3. `processes/enums.md` §11 (стр. 146–147): привести условия `IN_SYNC` и `START_ONE` в соответствие с I §2 ссылкой, без пересказа: в `IN_SYNC` — «Фактическое число атрибутированных контейнеров типа равно желаемому и спецификация совпадает ([I](i-worker-reconcile.md) §2); действий нет»; в `START_ONE` — «`actual < desired` либо расхождение спецификации ([I](i-worker-reconcile.md) §2): подъём или замена одного контейнера этого типа (`StartOneAsync`)».
  4. `processes/f-api-tls.md` §4 (строки 94–96, с переносом строки между «§5» и ссылкой): заменить только строку `96` `[e-services.md](e-services.md)).` на `выполняет имплементер \`s3worker\` по [../11-workers.md](../11-workers.md) §5 и [i-worker-reconcile.md](i-worker-reconcile.md) §2).`, а строку `95` `выполняет \`e-services\` по несовпадению инжектированного env — §5` на `по несовпадению инжектированного env` (итоговый текст строк 94–96: «перестройка клиентского сервиса происходит по изменению `updated_unix` (пересоздание контейнера с новым инжектом по несовпадению инжектированного env выполняет имплементер `s3worker` по [../11-workers.md](../11-workers.md) §5 и [i-worker-reconcile.md](i-worker-reconcile.md) §2).»). Строки `8, 104, 131` не трогать.
- [ ] **Шаг 3 (зелёная фаза канона):** `grep -c 'hostname и network-alias' arch/etcdnode/11-workers.md` → `1`; `grep -c 'дрифту спецификации' arch/etcdnode/processes/i-worker-reconcile.md` → `1`; `grep -c 'расхождение спецификации' arch/etcdnode/processes/enums.md` → `1`; `grep -c 'i-worker-reconcile.md](i-worker-reconcile.md)' arch/etcdnode/processes/f-api-tls.md` → `1`; `grep -n '\[e-services.md\](e-services.md)' arch/etcdnode/processes/f-api-tls.md | grep '^96:'` → пусто (`EXIT=1`), при этом `grep -c '\[e-services.md\](e-services.md)' arch/etcdnode/processes/f-api-tls.md` → `3` (остальные три вхождения на строках `8, 104, 131` не трогаются); `grep -c 'datacluster/s3worker:dev\|m-branch-image-tag.md' arch/etcdnode/11-workers.md arch/etcdnode/processes/enums.md` → `0` вхождений `:dev` и `1` ссылка на `m-branch-image-tag.md` в `11-workers.md`; `git diff --stat arch/etcdnode/` → не более 4 файлов этапа 6 (плюс файлы, уже изменённые этапом 8 в `feat-s3worker`).

**Критерии готовности:** все четыре пробела закрыты, `:dev` не закреплён в каноне `s3worker`, единственная таблица `enums.md` §11 не противоречит I §2, ссылки иерархичны (уровень 3 → родитель/сосед/дочерний; уровень 4 → родитель/сосед), код не тронут (`git diff --stat src/` пуст).

**Риски:** случайное дублирование фактов из `00` §1/§6 или `e-services` §3 → проверка Шага 3 и чтение изменённых абзацев целиком. **Откат:** `git checkout -- arch/etcdnode/11-workers.md arch/etcdnode/processes/i-worker-reconcile.md arch/etcdnode/processes/enums.md arch/etcdnode/processes/f-api-tls.md`.

---

### Task 2: Core — спецификация контейнера `s3worker`, ключи спец-пары и redaction

**Цель:** чистое, тестируемое построение docker-спецификации `s3worker` по `11-workers.md` §5, канонические константы ключей и обязательное маскирование спец-пары в `POST /api/admin-panel/keys` по `09-api-sections.md` §5 (`stage-4/plan.md:710`).

**Файлы:**
- Create `src/DataCluster.EtcdNode.Core/Workers/S3WorkerSpecBuilder.cs`
- Create `src/tests/DataCluster.EtcdNode.UnitTests/Workers/S3WorkerSpecBuilderTests.cs`
- Modify `src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs` (аддитивно, +3 константы)
- Modify `src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs` (аддитивно, +1 константа)
- Modify `src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` (точечно, `TryRedact`)
- Modify `src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` (аддитивно, +1 тест)

**Interfaces:**
- Consumes: `WorkerAttribution.LabelsFor("s3worker", instance)` (`WorkerAttribution.cs:14–27`), `ContainerSpec` (`IDockerEngine.cs:182–198`), `SettingsKeys.Prefix`, `EtcdDomainKeys.CertKey`, `AdminPanelKeysHandler.TryRedact` (`AdminPanelKeysHandler.cs:107–153`), `AdminPanelKeysHandlerTests` (`Store`/`Req`).
- Produces: `public sealed record S3WorkerContainerSpec(string Image, string Name, string Hostname, string Network, IReadOnlyDictionary<string, string> Env, IReadOnlyDictionary<string, string> Labels, IReadOnlyList<string> Binds, string RestartPolicy)`; `public static class S3WorkerSpecBuilder` с `public const string ImageRepository = "datacluster/s3worker"` (без `:dev`), `public static string ResolveImage(string tag)` (валидация docker-тега по `m-branch-image-tag.md` §1, пустой/невалидный тег → `InvalidOperationException`, дефолта `:dev` нет), `DockerSocketBind = "/var/run/docker.sock:/var/run/docker.sock"`, `ClientCertEnv`, `ClientKeyEnv`, `ClientCaPemEnv`, `AccessKeyEnv`, `SecretKeyEnv`, `public static S3WorkerContainerSpec Build(string imageTag, string network, string accessKey, string secretKey, string clientCertPem, string clientKeyPem, string clientCaPem, Func<string, bool>? nameExists = null)`; `SettingsKeys.S3WorkerEtcdBackupPrefix`, `S3WorkerEtcdBackupAccessKey`, `S3WorkerEtcdBackupSecretKey`; `EtcdDomainKeys.S3WorkerClientCertKey`.

- [ ] **Шаг 1 (красная фаза, два подшага строго по порядку):**
  - подшаг 1a — записать ТОЛЬКО аддитивный тест `Handle_RedactsS3WorkerEtcdBackupPair` в `AdminPanelKeysHandlerTests.cs` (база 11 тестов → 12), затем сборка и тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage6-checks/t2-red-redaction-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t2-red-redaction-build.log` → `EXIT=0`, затем `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~AdminPanelKeysHandlerTests.Handle_RedactsS3WorkerEtcdBackupPair" > /tmp/datacluster-stage6-checks/t2-red-redaction-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t2-red-redaction-test.log` → `EXIT=1`, `Failed: 1, Passed: 0, Skipped: 0, Total: 1`, сообщение `Expected item.ValueB64 to be <null>, but found "aXQtYWst..."` (причина: `TryRedact` не содержит ветки для `/settings/s3worker/etcd-backup/**` и возвращает базовое значение как есть);
  - подшаг 1b — записать `S3WorkerSpecBuilderTests.cs` (12 тестов, перечислены в Шаге 3) и аддитивные константы в `SettingsKeys.cs`/`EtcdDomainKeys.cs`, затем сборка `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage6-checks/t2-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t2-red-build.log` → `EXIT=1`, `error CS0246: The type or namespace name 'S3WorkerSpecBuilder' could not be found` (и `S3WorkerContainerSpec`). Причина: класс спецификации ещё не создан.
- [ ] **Шаг 2 (зелёная фаза, минимальная реализация):** создать `S3WorkerSpecBuilder.cs`:
  - `Image = ResolveImage(imageTag)` → `$"{ImageRepository}:{tag}"`, где тег проверяется по правилу `[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}` (`processes/m-branch-image-tag.md` §1); пустой/невалидный тег → `InvalidOperationException("DC_IMAGE_TAG is required")` (никакого фоллбека на `:dev`);
  - `<n>`: `Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant()` (ровно 16 строчных hex), `Name = $"s3worker-{n}"`, `Hostname = Name`; до 16 попыток при `nameExists?.Invoke(Name) == true`, иначе `InvalidOperationException("s3worker name generation exhausted")`;
  - fail-fast до генерации имени: пустой `network` → `ArgumentException`; любая из пары `accessKey`/`secretKey` пустая (в т. ч. только одна) → `InvalidOperationException("S3W_ETCD_BACKUP pair is incomplete")`; пустой `clientCertPem`/`clientKeyPem`/`clientCaPem` → `InvalidOperationException("s3worker client cert material is incomplete")`; сообщения не содержат значений;
  - `Env` ровно из 5 ключей: `S3WORKER_API__TLS__CLIENT_CERT` = `clientCertPem`, `S3WORKER_API__TLS__CLIENT_KEY` = `clientKeyPem`, `S3WORKER_API__TLS__CLIENT_CA_PEM` = `clientCaPem`, `S3W_ETCD_BACKUP_ACCESSKEY` = `accessKey`, `S3W_ETCD_BACKUP_SECRETKEY` = `secretKey`; **ни одного** `S3WORKER_API__TLS__SERVER_*`/`SERVER_CERT`;
  - `Labels = WorkerAttribution.LabelsFor("s3worker", Name)` (ровно 3 метки, без `etcdnode=member`);
  - `Binds = ["/var/run/docker.sock:/var/run/docker.sock"]`, `RestartPolicy = "no"` (в `DockerEngine.BuildContainerBody` дефолт `"unless-stopped"`, поэтому `"no"` обязателен);
  - `Network = network`; портов в записи нет (при создании `ContainerSpec.Ports = []`, host-публикации нет).
  - в `AdminPanelKeysHandler.TryRedact` **до** `switch` добавить ветку: `if (key.StartsWith("/settings/s3worker/etcd-backup/", StringComparison.Ordinal)) { redacted = string.Empty; error = "value is redacted"; return false; }` — обработчик формирует элемент `{"key","error"}` без `value_b64`/`mod_revision`/`version` (`AdminPanelKeysHandler.cs:93–96`); текст `error` фиксированный, без значений секретов.
- [ ] **Шаг 3 (зелёная фаза проверка):** сборка `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage6-checks/t2-green-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t2-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
  Тест `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~S3WorkerSpecBuilderTests" > /tmp/datacluster-stage6-checks/t2-green-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t2-green-test.log` → `EXIT=0`, `Failed: 0, Passed: 12, Skipped: 0, Total: 12`.
  Покрытие 12 тестов: (1) имя `^s3worker-[0-9a-f]{16}$`, hostname == name; (2) 20 вызовов дают 20 разных имён; (3) `nameExists` заставляет генерировать новый `<n>`; (4) 16 коллизий → `InvalidOperationException`; (5) при `imageTag="feat-s3worker"` образ `datacluster/s3worker:feat-s3worker`, а пустой/невалидный тег → `InvalidOperationException("DC_IMAGE_TAG is required")` (без `:dev`); (6) `Network` == переданной сети; (7) ровно 5 env с точными значениями; (8) серверный серт отсутствует в env (`Env.Keys.Should().NotContain(k => k.Contains("SERVER"))`); (9) полупара `accessKey=""`/`secretKey="x"` и `accessKey="x"`/`secretKey=""` → fail-fast без имени; (10) пустой `clientCaPem` → fail-fast; (11) ровно 3 метки `WorkerAttribution.IsAttributed(spec.Labels, "s3worker", spec.Name)`; (12) `Binds` == `["/var/run/docker.sock:/var/run/docker.sock"]` и `RestartPolicy == "no"`.
  Тест redaction `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~AdminPanelKeysHandlerTests" > /tmp/datacluster-stage6-checks/t2-green-redaction-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t2-green-redaction-test.log` → `EXIT=0`, `Failed: 0, Passed: 12, Skipped: 0, Total: 12`. Новый тест `Handle_RedactsS3WorkerEtcdBackupPair` засевает `/settings/s3worker/etcd-backup/accesskey` = `"it-ak-redaction"` и `.../secretkey` = `"it-sk-redaction"`, вызывает `HandleAsync(Req("/settings/s3worker/etcd-backup/"), ct)` и проверяет для обоих элементов `ValueB64 == null`, `ModRevision == null`, `Version == null`, `Error == "value is redacted"`; ни один ответ не содержит строк секретов.

**Критерии готовности:** сборка `EXIT=0`, 12/12 тестов `S3WorkerSpecBuilderTests` и 12/12 тестов `AdminPanelKeysHandlerTests`, в исключениях и логах нет значений ключей/сертов; в `S3WorkerSpecBuilder.cs` нет литерала `datacluster/s3worker:dev`.

**Риски:** `TreatWarningsAsErrors` на неиспользуемом `nameExists` → параметр используется в цикле генерации; утечка секрета в сообщение исключения → проверка тестом №9 на отсутствие значения в `.Message`; redaction только строковых значений → ветка срабатывает до парсинга JSON, маскируя любые значения. **Откат:** удалить 2 новых файла, откатить 3 константы и правку `AdminPanelKeysHandler.cs`/`AdminPanelKeysHandlerTests.cs`.

---

### Task 3: Core — безусловный выпуск `/workers/api_tls/clients/s3worker`

**Цель:** устранить пробел кода `ApiTlsProcess.cs` относительно `00-etcd-contract.md` §1/§2 и `processes/f-api-tls.md` §1/§4: лидер выпускает клиентский серт `s3worker` вне деклараций `/settings/services/**`, чтобы `S3WorkerImplementer` мог инжектировать его в env.

**Файлы:** Modify `src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` (метод `ProcessClientsAsync`, стр. 208–270); Modify `src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs` (аддитивно +3 теста).

**Interfaces:**
- Consumes: `ApiTlsJson.ParseClient`, `ApiTlsJson.SerializeClient`, `ApiTlsValidator.IsClient`, `ApiTlsCertificateFactory.IssueClient`, `ApiTlsClientMaterial` (`ApiTlsJson.cs:17–21`), `ServiceCatalog`, `FakeEtcdGateway`.
- Produces: ключ `/workers/api_tls/clients/s3worker` с валидным сертом CN `s3worker`, EKU `clientAuth`, `updated_by:"etcdnode"` после каждого лидерского тика `f-api-tls`.

- [ ] **Шаг 1 (красная фаза):** добавить в конец `ApiTlsProcessTests.cs` 3 теста, используя существующие `NewGateway()`, `NewProcess()`, `TestPki.GenerateCa`, `ServerJson`, `ApiTlsCertificateFactory.IssueClient`, `ApiTlsJson.SerializeClient` (валидный клиентский серт обязан иметь EKU `clientAuth`, который `TestPki.IssueCertificate` не добавляет — образец `ApiTlsProcessTests.cs:186`):
  1. `S3WorkerClientCert_IsIssuedWithoutServiceDeclaration`: засеять валидный серверный ключ (`ServerJson`) с `caPem`/`caKeyPem`, каталог `Catalog()` (пустой), вызвать `TickAsync` → `gateway.Store.ContainsKey("/workers/api_tls/clients/s3worker").Should().BeTrue("f-api-tls §4: unconditional s3worker client cert")`; `ApiTlsJson.ParseClient(...)` не null, `ApiTlsValidator.IsClient(X509Certificate2.CreateFromPem(...), ca, Now)` == true.
  2. `S3WorkerClientCert_ValidKey_IsNotReissued` (регрессионный тест: после правки безусловный выпуск НЕ должен перевыпускать уже валидный ключ): засеять валидный серверный ключ (`ServerJson` с `caPem`/`caKeyPem`, как в тесте 1), затем валидный `clients/s3worker` через `var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(new ApiTlsCaMaterial(caPem, caKeyPem), "s3worker", Now); gateway.Store["/workers/api_tls/clients/s3worker"] = ApiTlsJson.SerializeClient(new ApiTlsClientMaterial(certPem, keyPem, 42, "it"));`, прочитать `updated_unix`, вызвать `TickAsync` → `Store[key]` без изменений, `result.Value.ClientCertsWritten == 0`. На базе до правки этот тест **проходит** (`ProcessClientsAsync` не трогает `clients/s3worker`), поэтому в красной фазе падают только тесты 1 и 3.
  3. `S3WorkerClientCert_InvalidKey_IsReissued`: засеять `clients/s3worker` с сертом CN `"other"`, вызвать `TickAsync` → `ParseClient` даёт серт CN `"s3worker"`, `updated_unix` больше прежнего.
  Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage6-checks/t3-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t3-red-build.log` → `EXIT=0` (тесты используют только существующие типы).
  Тест: `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~ApiTlsProcessTests.S3WorkerClientCert" > /tmp/datacluster-stage6-checks/t3-red-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t3-red-test.log` → `EXIT=1`, `Failed: 2, Passed: 1, Skipped: 0, Total: 3`; падают тесты 1 («Expected False to be True because f-api-tls §4: unconditional s3worker client cert») и 3 («Expected ... to be ...»: серт не перевыпущен), тест 2 проходит. Причина: `ProcessClientsAsync` обходит только `services().Services.Where(s => s.ApiClient)`.
- [ ] **Шаг 2 (зелёная фаза, минимальная правка):** в `ProcessClientsAsync` вынести тело цикла в локальную функцию `async Task<Result<bool>> ProcessOneClientAsync(string name, CancellationToken ct)` (заменив `service.Name` на `name`), сохранить обход деклараций с `api-client=true`, затем безусловно вызвать её для `"s3worker"`; при отказе чтения/записи сохранить прежнюю семантику `failed`/`failure`. `updated_by:"etcdnode"` и формат JSON не менять.
- [ ] **Шаг 3 (зелёная фаза проверка):** сборка `... t3-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`; тест `--filter "FullyQualifiedName~ApiTlsProcessTests"` → `EXIT=0`, `Failed: 0, Passed: 15, Skipped: 0, Total: 15` (12 существующих + 3 новых).

**Критерии готовности:** 15/15 тестов `ApiTlsProcessTests`, `/workers/api_tls/clients/s3worker` выпускается без декларации сервиса и не перевыпускается при валидном ключе.

**Риски:** регрессия существующих 12 тестов из-за выноса тела в локальную функцию → проверка полным фильтром `ApiTlsProcessTests`; повторная выдача при валидном ключе → тест 2. **Откат:** `git checkout -- src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` и удалить 3 теста из `ApiTlsProcessTests.cs`.

---

### Task 4: App — имплементер `s3worker` (`IWorkerImplementer`)

**Цель:** реализовать все обязательные элементы интерфейса для типа `s3worker`: сравнение желаемого числа и дрифта спецификации по свежему docker-факту, подъём одного контейнера, останов с атрибутированной чисткой, адреса/статусы из отметок.

**Файлы:**
- Create `src/DataCluster.EtcdNode.App/Workers/S3WorkerImplementer.cs`
- Create `src/tests/DataCluster.EtcdNode.UnitTests/Workers/S3WorkerImplementerTests.cs`

**Interfaces:**
- Consumes: `IWorkerImplementer` (`IWorkerImplementer.cs:5–16`), `WorkerImplementerBase` (`WorkerImplementerBase.cs:6–28`), `WorkerAttribution`, `WorkerCountKeys`, `WorkerCoordinationStore`, `WorkerReconcileBudget`, `WorkerReconcileDecision`, `WorkerReconcileState`, `S3WorkerSpecBuilder`, `SettingsKeys`, `EtcdDomainKeys`, `ApiTlsJson.ParseClient`, `IDockerEngine`, `IDockerVolumeInspector`, `IDockerImageInspector` (`IDockerEngine.cs:71–74`: `GetImageIdAsync`), `IEtcdGateway`, `ILogger<S3WorkerImplementer>`.
- Produces: `public sealed class S3WorkerImplementer : WorkerImplementerBase` с конструктором `(IEtcdGateway gateway, string[] endpoints, IDockerEngine docker, IDockerVolumeInspector volumeInspector, IDockerImageInspector imageInspector, WorkerReconcileBudget budget, WorkerCoordinationStore store, Func<(int ActiveSec, int UnreachableSec)> liveness, TimeProvider time, ILogger<S3WorkerImplementer> logger, string image, Func<string, bool>? nameExists = null)`; `public override string Type => "s3worker"`. `image` — обязательный разрешённый образ `datacluster/s3worker:<tag>` (из `DC_IMAGE_TAG` по `m-branch-image-tag.md`, этап 8); дефолта `:dev` нет.

**Логика (минимальная по `I` §2–§4, `11` §2/§3/§5):**
- `CompareDesiredWithFactAsync`: читать `/workers/counts/s3worker` failover по `_endpoints`; при отказе/отсутствии/невалидном значении → `DESIRED_UNKNOWN` с `desired=0`, `actual` по docker-факту; перечислить все контейнеры `ListContainersAsync("", all: true)`, оставить `WorkerAttribution.IsAttributed(c.Labels, "s3worker")`; если `actual < desired` → `START_ONE`; если `actual > desired` → `STOP_ONE`; если `actual == desired` → проверить дрифт каждого атрибутированного контейнера инспектом (`Env` содержит все 5 ожидаемых пар, `Hostname == имя`, `Networks.Contains(network)`, `Ports` без `HostPort > 0`, `ImageId` == `GetImageIdAsync(image)` при доступном факте) → при расхождении `START_ONE` (замена), иначе `IN_SYNC`. `network` читается из `/settings/docker/network` failover по `_endpoints` (без кэша).
- **Единственное списание бюджета (N6):** `WorkerReconcileProcess` вызывает `IsConsumed` и НЕ списывает бюджет повторно (`WorkerReconcileProcess.cs:34–40`), поэтому `TryConsume(Type)` выполняется ровно ОДИН раз при входе в `StartOneAsync` (включая замену по дрифту) либо при входе в `StopOneAsync`. Внутренний helper `StopAttributedCoreAsync(DockerContainer container, CancellationToken ct)` НЕ вызывает `TryConsume` и используется обоими путями.
- `StartOneAsync`: `if (!_budget.TryConsume(Type)) return Result.Success();` → перечислить атрибутированные контейнеры и найти расхождшийся с текущей спецификацией через общий приватный предикат `HasSpecDriftAsync` (тот же, что в `CompareDesiredWithFactAsync`), отсортировав кандидатов по имени `Ordinal`; при `actual == desired` и наличии расхождшегося контейнера вызвать `StopAttributedCoreAsync` для ПЕРВОГО расхождшегося (без повторного списания бюджета), затем продолжить создание; при `actual < desired` замена не требуется. Затем прочитать свежие `/settings/docker/network`, `/workers/api_tls/clients/s3worker` (`ApiTlsJson.ParseClient`), `client_ca_pem` из `/workers/api_tls/etcdnode` (`ApiTlsJson.ParseServer`), `/settings/s3worker/etcd-backup/{accesskey,secretkey}`; любой отсутствующий/битый материал → `Result.Failed` с сообщением без значений секретов; построить `S3WorkerContainerSpec` через `S3WorkerSpecBuilder.Build(..., nameExists)` (новое `<n>` не совпадает с существующими именами); `ContainerSpec(image, Ports: [], Hostname: spec.Hostname, Env: spec.Env, Network: spec.Network, NetworkAliases: [spec.Hostname], RestartPolicy: "no", Binds: spec.Binds, Labels: spec.Labels)`; `CreateContainerAsync` (409 «already» = успех внутри `DockerEngine`) → `StartContainerAsync` (304 = успех). Логи: тип, операция, причина — без env и PEM.
- `StopOneAsync`: `if (!_budget.TryConsume(Type)) return Result.Success();` → выбрать один атрибутированный контейнер детерминированно (первый по имени `Ordinal`) → `StopAttributedCoreAsync(container, ct)`.
- `StopAttributedCoreAsync` (без списания бюджета): снять `InspectContainerAsync(container.Id, ct)` ДО удаления → `StopContainerAsync(container.Name, timeoutSec: 10, ct)` → `RemoveContainerAsync(container.Name, force: true, ct)` (404 = успех) → для каждого имени из `inspect.Value.VolumeMounts` запросить `volumeInspector.GetVolumeLabelsAsync` и удалить `DeleteVolumeAsync` ТОЛЬКО если `WorkerAttribution.IsAttributed(labels, Type, instance)` → `_store.DeleteHeartbeatAsync(Type, instance, _endpoints[0], ct)`. Соответствует I §2/§4 и `enums.md` §11 (Task 1).
- `GetAddressAndStatusAsync` — унаследован от `WorkerImplementerBase` (без переопределения).

- [ ] **Шаг 1 (красная фаза):** создать `S3WorkerImplementerTests.cs` с 14 тестами и `FakeS3WorkerDockerEngine : IDockerEngine, IDockerVolumeInspector, IDockerImageInspector` (реализует `ListContainersAsync`, `InspectContainerAsync`, `CreateContainerAsync`, `StartContainerAsync`, `StopContainerAsync`, `RemoveContainerAsync`, `GetImageIdAsync`, `GetVolumeLabelsAsync`, `DeleteVolumeAsync`; прочие методы `throw new NotSupportedException()`), плюс `FakeEtcdGateway`. Сборка:
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage6-checks/t4-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t4-red-build.log` → `EXIT=1`, `error CS0246: The type or namespace name 'S3WorkerImplementer' could not be found`. Причина: имплементер ещё не создан.
- [ ] **Шаг 2 (зелёная фаза, минимальная реализация):** создать `S3WorkerImplementer.cs` по логике выше, без новых статус-ключей и новых таймеров.
- [ ] **Шаг 3 (зелёная фаза проверка):** сборка `... t4-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`; тест `--filter "FullyQualifiedName~S3WorkerImplementerTests"` → `EXIT=0`, `Failed: 0, Passed: 14, Skipped: 0, Total: 14`.
  Покрытие 14 тестов: (1) `Type == "s3worker"`; (2) отсутствие `/workers/counts/s3worker` → `DESIRED_UNKNOWN`, `actual` по меткам; (3) `count=2, actual=1` → `START_ONE`; (4) `count=0, actual=2` → `STOP_ONE`; (5) чужие/неатрибутированные контейнеры не входят в `actual`; (6) `actual==desired`, но env контейнера расходится → `START_ONE` (дрифт), а `StartOneAsync` на свежем бюджете **реально останавливает и удаляет расхождшийся контейнер, удаляет его отметку и создаёт новый** (проверка отсутствия второго `TryConsume`: подменённый счётчик/обёртка бюджета фиксирует ровно 1 списание на замену, совместимо с `WorkerReconcileProcess.cs:34–40`); (7) отказ чтения etcd → `DESIRED_UNKNOWN`, `CreateContainerAsync` не вызывался; (8) `StartOneAsync` создаёт `ContainerSpec` с точными 5 env, 3 метками, `Binds`, `RestartPolicy="no"`, `Ports=[]`, `Network`, `Hostname==NetworkAliases[0]==Name` и вызывает `StartContainerAsync`; (9) отсутствие `/workers/api_tls/clients/s3worker` → `Failed`, без `CreateContainerAsync`; (10) полупара спец-ключа → `Failed`, без `CreateContainerAsync`, в `CapturingLogger` нет значения доступного ключа; (11) бюджет уже списан → `Success` без docker-вызовов; (12) `StopOneAsync` → `stop` → `remove` → удаление только атрибутированных томов (чужой том с иными метками остаётся) → удаление только отметки выбранного экземпляра; (13) 404 на `stop`/`remove` → `Success`, отметка удалена; (14) `GetAddressAndStatusAsync` → `ACTIVE`/`STALE`/`UNREACHABLE` и `leader=true` у наблюдаемого лидера.

**Критерии готовности:** 14/14 тестов, логи без секретов, собственный бюджет тика соблюдён.

**Риски:** `DockerEngine.BuildContainerBody` по умолчанию ставит `"unless-stopped"` → явно `"no"` (тест 8); утечка секрета в сообщении об ошибке → тест 10. **Откат:** удалить 2 новых файла.

---

### Task 5: Реестр имплементеров и связка с `ReconcileLoop`

**Цель:** подключить `S3WorkerImplementer` к реестру `IReadOnlyDictionary<string, IWorkerImplementer>` в `Program.cs`, чтобы лидерский `WorkerReconcileProcess` выравнивал оба типа за тик по одному действию на тип.

**Файлы:** Modify `src/DataCluster.EtcdNode.App/Program.cs` (аддитивно: после строк 315–329); Create `src/tests/DataCluster.EtcdNode.UnitTests/App/WorkerReconcileS3WorkerTests.cs`.

**Interfaces:**
- Consumes: `WorkerReconcileProcess` (`WorkerReconcileProcess.cs:12–52`), `WorkerReconcileBudget`, `IWorkerImplementer`, `S3WorkerImplementer` (Task 4), `DockerEngineFactory`, `SettingsAwareEtcdNodeDriver`-паттерн чтения `EtcdNodeOptionsProvider.Current.Docker` (`Program.cs:262–275`).
- Produces: реестр `{"etcdnode", "s3worker"}` в `Program.cs:325–329` (ORDINAL-порядок обхода в `WorkerReconcileProcess`), у каждого типа не более одного действия за тик.

- [ ] **Шаг 1 (красная фаза):** создать `WorkerReconcileS3WorkerTests.cs` с 4 тестами на реальный `WorkerReconcileProcess` и пару `IWorkerImplementer`-дублей (`"etcdnode"` и `"s3worker"`, каждый списывает `WorkerReconcileBudget.TryConsume(Type)` в `StartOneAsync`/`StopOneAsync`, как реальные имплементеры). Тесты: (1) два типа в одном тике → по одному `START_ONE` на каждый; (2) `s3worker` `count=0` → `STOP_ONE` до нуля по одному за тик (3 тика для 2 контейнеров); (3) `etcdnode` уже списал бюджет, `s3worker` не списал → в том же тике выполняется только `s3worker`; (4) takeover: новый процесс с тем же бюджетом и свежим фактом доигрывает действие без локального кэша.
  (5) `Program_RegistersS3WorkerImplementerInReconcileRegistry`: от `AppContext.BaseDirectory` подняться по каталогам до корня с `src/DataCluster.EtcdNode.App/Program.cs`, прочитать файл и потребовать `source.Should().Contain("[\"s3worker\"] = sp.GetRequiredService<S3WorkerImplementer>()", "Program.cs:325-329 должен регистрировать имплементер s3worker для ReconcileLoop")`.
  Сборка: `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage6-checks/t5-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t5-red-build.log` → `EXIT=0` (тесты используют только существующие типы).
  Тест (настоящая красная фаза): `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo --filter "FullyQualifiedName~WorkerReconcileS3WorkerTests" > /tmp/datacluster-stage6-checks/t5-red-test.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t5-red-test.log` → `EXIT=1`, `Failed: 1, Passed: 4, Skipped: 0, Total: 5`; падает ровно тест (5) с сообщением `Expected source to contain "[\"s3worker\"] = sp.GetRequiredService<S3WorkerImplementer>()" because Program.cs:325-329 должен регистрировать имплементер s3worker для ReconcileLoop`; причина: в словаре `Program.cs:325–329` зарегистрирован только `"etcdnode"` (строка `284` содержит `"s3worker"` только в списке типов `WorkerServerCertHandler`), поэтому `ReconcileLoop` не вызывает имплементер `s3worker`. Тесты (1)–(4) на универсальный процесс I проходят (`Passed: 4`) и подтверждают его готовность без правки.
- [ ] **Шаг 2 (зелёная фаза, аддитивная правка `Program.cs`):** после регистрации `EtcdNodeWorkerImplementer` (стр. 315–324) добавить регистрацию `DockerEngine` по образцу строк 262–275 (движок из `provider.Current.Docker` и `docker.Hosts.First()`), **явно связать интерфейсы с тем же синглтоном** `AddSingleton<IDockerEngine>(sp => sp.GetRequiredService<DockerEngine>())`, `AddSingleton<IDockerVolumeInspector>(sp => sp.GetRequiredService<DockerEngine>())`, `AddSingleton<IDockerImageInspector>(sp => sp.GetRequiredService<DockerEngine>())` и зарегистрировать `S3WorkerImplementer` **явной фабрикой** (не `AddSingleton<S3WorkerImplementer>()`, т. к. `string[] endpoints` не зарегистрирован в DI; образец `Program.cs:315–324` для `EtcdNodeWorkerImplementer`):
  ```csharp
  builder.Services.AddSingleton(sp => new S3WorkerImplementer(
      sp.GetRequiredService<IEtcdGateway>(), localEndpoints,
      sp.GetRequiredService<IDockerEngine>(), sp.GetRequiredService<IDockerVolumeInspector>(),
      sp.GetRequiredService<IDockerImageInspector>(),
      sp.GetRequiredService<WorkerReconcileBudget>(), sp.GetRequiredService<WorkerCoordinationStore>(),
      () => (sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Workers.ActiveSec,
          sp.GetRequiredService<EtcdNodeOptionsProvider>().Current.Workers.UnreachableSec),
      sp.GetRequiredService<TimeProvider>(),
      sp.GetRequiredService<ILoggerFactory>().CreateLogger<S3WorkerImplementer>(),
      image: S3WorkerSpecBuilder.ResolveImage(Environment.GetEnvironmentVariable("DC_IMAGE_TAG") ?? string.Empty)));
  ```
  (`localEndpoints` объявлен в `Program.cs:36`; тег берётся из `DC_IMAGE_TAG` по `m-branch-image-tag.md`, этап 8; фиксированного `:dev` нет). В словаре (строки 325–329) добавить `["s3worker"] = sp.GetRequiredService<S3WorkerImplementer>()`. Существующие строки не переставлять и не удалять.
- [ ] **Шаг 3 (зелёная фаза проверка):** сборка `... t5-green-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`; тест `--filter "FullyQualifiedName~WorkerReconcileS3WorkerTests"` → `EXIT=0`, `Failed: 0, Passed: 5, Skipped: 0, Total: 5`; `grep -c '\["s3worker"\] = sp.GetRequiredService<S3WorkerImplementer>()' src/DataCluster.EtcdNode.App/Program.cs` → `1`; `grep -c '\["etcdnode"\] = sp.GetRequiredService<EtcdNodeWorkerImplementer>()' src/DataCluster.EtcdNode.App/Program.cs` → `1`; `grep -c 'AddSingleton<IDockerEngine>\|AddSingleton<IDockerVolumeInspector>\|AddSingleton<IDockerImageInspector>' src/DataCluster.EtcdNode.App/Program.cs` → `3`; `grep -c 'AddSingleton(sp => new S3WorkerImplementer(' src/DataCluster.EtcdNode.App/Program.cs` → `1`; `grep -c 'S3WorkerSpecBuilder.ResolveImage' src/DataCluster.EtcdNode.App/Program.cs` → `1`; `grep -c 'datacluster/s3worker:dev' src/DataCluster.EtcdNode.App/Program.cs` → `0` (`EXIT=1`).

**Критерии готовности:** оба типа зарегистрированы, все три Docker-интерфейса связаны с тем же синглтоном `DockerEngine`, `S3WorkerImplementer` зарегистрирован фабрикой с явной передачей `localEndpoints` (проверка разрешения синглтона: `grep -c 'AddSingleton(sp => new S3WorkerImplementer(' src/DataCluster.EtcdNode.App/Program.cs` → `1` и отсутствие регистрации без фабрики; фактическое разрешение при старте агента подтверждается Task 6 — не падает с `Unable to resolve service for type 'System.String[]'`), `Program.cs` изменён только аддитивно, 5/5 юнитов, `WorkerReconcileProcess` не изменён.

**Риски:** неаддитивная правка `Program.cs` → строго вставки после строк 324 и 328; отсутствие DI-биндинга для `IDockerEngine`/`IDockerVolumeInspector`/`IDockerImageInspector` при разрешении `S3WorkerImplementer` → три явные регистрации на тот же `DockerEngine` (проверка `grep` в Шаге 3 и тест (5)). **Откат:** убрать добавленные строки из `Program.cs` и удалить файл тестов.

---

### Task 6: Живые интеграции имплементера `s3worker`

**Цель:** проверить реальные docker-мутации и etcd-отметки на живом контуре EtcdNode с GUID-изоляцией, полным teardown, телеметрией и ассертом чистоты.

**Файлы:** Create `src/tests/DataCluster.EtcdNode.IntegrationTests/Services/S3WorkerImplementerLiveTests.cs`.

**Interfaces:**
- Consumes: `EtcdNodeServicesEnvironment` / `EtcdNodeServicesCollection` (`EtcdNodeServicesEnvironment.cs:16–90`), `DockerEngineFactory`, `DockerEngine`, `IEtcdGateway`, `WorkerAttribution`, `WorkerCoordinationStore`, `WorkerHeartbeat`, `ApiTlsJson`, `ApiTlsCertificateFactory`, `ApiTlsCaMaterial` (`DataCluster.EtcdNode.Core.Tls`, EKU `clientAuth`), `Api.TestPki` (только CA фикстуры), `BranchImageTag` (`src/tests/BranchImageTag.cs`, после этапа 8), `S3WorkerImplementer` (Task 4, `using DataCluster.EtcdNode.App.Workers;`), `S3WorkerSpecBuilder`.
- Produces: 6 интеграционных сценариев, подтверждающих контракт `11-workers.md` §2/§3/§5 и `I` §2–§4 на реальном docker + etcd.

**Изоляция и teardown (обязательно для каждого сценария):**
- Сценарий в `[Collection(EtcdNodeServicesCollection.Name)]`; все имена объектов несут `guid = Guid.NewGuid().ToString("N")[..8]`; свою docker-сеть не создаёт (использует только `env.NetworkName` фикстуры, её не удаляет), свои контейнеры — только с префиксом `s3worker-` и тремя метками атрибуции; свои ключи — только точные `/workers/counts/s3worker`, `/settings/s3worker/etcd-backup/{accesskey,secretkey}`, `/workers/api_tls/clients/s3worker`, `/workers/coordination/s3worker/heartbeats/<instance>`; `owns3:dev` не требуется и не собирается.
- Засев перед сценарием: записать `/settings/s3worker/etcd-backup/accesskey` = `"it-ak-" + guid`, `secretkey` = `"it-sk-" + guid` (через `env.Gateway.PutAsync`), а `/workers/api_tls/clients/s3worker` — **валидным клиентским сертом с EKU `clientAuth`** через `var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(new ApiTlsCaMaterial(env.ApiCaPem, env.ApiCaKeyPem), "s3worker", DateTimeOffset.UtcNow); env.Gateway.PutAsync(env.Endpoint, "/workers/api_tls/clients/s3worker", ApiTlsJson.SerializeClient(new ApiTlsClientMaterial(certPem, keyPem, 42, "it")), lease: null, ct);` (`TestPki.IssueCertificate` не ставит EKU `clientAuth` и был бы перевыпущен лидером на следующем тике `scanIntervalSec=1`, создавая гонку с инспектом env); `client_ca_pem` берётся из уже записанного `/workers/api_tls/etcdnode` фикстуры; `S3WorkerImplementer` создаётся с `image: BranchImageTag.Image("datacluster/s3worker")` (четвёртый локальный образ `datacluster/s3worker:<branch-tag>` из этапа 8, собранный `DataCluster.E2ePrepare`; `ProbeImage` не используется). Условие запуска Task 6: актуальный `feat-s3worker` подтянут, `BranchImageTag.Inputs` содержит `"s3worker"` и образ доступен (`docker image inspect`), иначе fail-fast с подсказкой о сборке `E2ePrepare`.
- `finally` при любом исходе (включая падение сценария): снять `docker logs --tail 20000` и `docker inspect` ВСЕХ контейнеров сценария в `/tmp/datacluster-stage6-checks/<guid>/` **ДО** удаления; удалить только свои контейнеры/тома с атрибуцией и точные ключи etcd; ассерт чистоты: `docker ps -aq` с префиксом `s3worker-` не содержит созданных сценарием имён, `env.Gateway.GetAsync` по засеянным ключам возвращает `null` (или исходное значение `/workers/api_tls/clients/s3worker`, если оно было засеяно до сценария — сценарий восстанавливает исходное состояние), чужие контейнеры фикстуры не затронуты. Объекты сохраняются для разбора ТОЛЬКО как исключение при провале самого teardown (если удаление не выполнилось); следующая серия до ручной зачистки не запускается.
- Ручная зачистка docker network/containers между сериями — только страховочный гейт (§4), не основной механизм.

- [ ] **Шаг 1 (красная фаза):** записать файл с 6 сценариями на состоянии стартовой базы `BASE_S6 = f9f0ed7` + Tasks 1–3 (до Tasks 4–5); сборка `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage6-checks/t6-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/t6-red-build.log` → `EXIT=1`, `error CS0246: The type or namespace name 'S3WorkerImplementer' could not be found`; причина: имплементер и его регистрация ещё не добавлены. Дополнительно на этом же состоянии `grep -c '\["s3worker"\] = sp.GetRequiredService<S3WorkerImplementer>()' src/DataCluster.EtcdNode.App/Program.cs` → `0`, подтверждая, что `ReconcileLoop` не выравнивает тип `s3worker`.
- [ ] **Шаг 2 (зелёная фаза):** после Tasks 4–5 и повторной подтяжки этапа 8 (`git merge --no-ff feat-s3worker`, до Task 7) пересобрать Release и `DataCluster.E2ePrepare` (отдельные команды), затем прогнать 6 сценариев `--no-build` → `EXIT=0`, `Failed: 0, Passed: 6, Skipped: 0, Total: 6`.
  Сценарии:
  1. `CountZeroToOne_CreatesAttributedContainerWithCanonicalSpec`: `/workers/counts/s3worker="0"` → `CompareDesiredWithFactAsync` = `IN_SYNC`; `"1"` → `START_ONE` → `StartOneAsync`; инспект: имя `^s3worker-[0-9a-f]{16}$`, hostname == alias == имя, сеть `env.NetworkName`, 3 метки, `HostConfig.Binds` содержит `/var/run/docker.sock:/var/run/docker.sock`, `HostConfig.RestartPolicy.Name == "no"`, `NetworkSettings.Ports` пуст, env ровно 5 канонических ключей с точными значениями (`S3WORKER_API__TLS__CLIENT_CERT` == засеянному `certPem`, `S3WORKER_API__TLS__CLIENT_KEY` == `keyPem`, `S3WORKER_API__TLS__CLIENT_CA_PEM` == `env.ApiCaPem`, `S3W_ETCD_BACKUP_ACCESSKEY` == `"it-ak-" + guid`, `S3W_ETCD_BACKUP_SECRETKEY` == `"it-sk-" + guid`), `S3WORKER_API__TLS__SERVER_*` отсутствует; засеянный `clients/s3worker` не перевыпускается лидером (`ApiTlsValidator.IsClient` == true), поэтому инспект env не гонится с перевыпуском.
  2. `CountToOnePerTick_ThenToZero`: `"2"` → по одному `START_ONE` за тик (2 тика); `"0"` → по одному `STOP_ONE` за тик (2 тика); после каждого удаления отметка `/workers/coordination/s3worker/heartbeats/<instance>` удалена; чужой GUID-контейнер без меток атрибуции не затронут.
  3. `SpecDrift_IsReplacedWithinOneAction`: вручную поднять GUID-контейнер с именем `s3worker-<16hex>` и 3 метками, но env `S3W_ETCD_BACKUP_ACCESSKEY="stale"`; `CompareDesiredWithFactAsync` → `START_ONE`; `StartOneAsync` (единственное списание бюджета на входе, замена через `StopAttributedCoreAsync` без повторного `TryConsume`, по Task 4 / I §2/§4) → старый контейнер остановлен/удалён, его отметка удалена, новый с каноническим env запущен; в логах нет `"it-ak-"`/`"it-sk-"`.
  4. `Heartbeats_DeriveStatusAndLeader_AndCleanup`: записать 3 отметки (`ACTIVE` с `leader_claim=true`, `STALE`, `UNREACHABLE`) через `WorkerCoordinationStore.WriteHeartbeatAsync`; `GetAddressAndStatusAsync` → `ACTIVE/leader=true`, `STALE/leader=false`, `UNREACHABLE/leader=false`; после `StopOneAsync` отметка удалённого экземпляра исчезла, две остальные остались.
  5. `EtcdBackupSecrets_AreRedactedInPanelKeys`: `POST /api/admin-panel/keys` с `{"prefixes":["/settings/s3worker/etcd-backup/"]}` (mTLS CN `adminpanel`, по образцу `AdminPanelKeysEndpointTests.cs`) → оба ключа возвращены как `{"key","error"}` без `value_b64` и без `"it-ak-"`, `"it-sk-"`.
  6. `Idempotency409And404_TakeoverByFact`: повторный `StartOneAsync` на уже существующем контейнере не создаёт дубль; внешнее удаление контейнера + `StopOneAsync` → `Success` (404), отметка удалена; новый экземпляр `S3WorkerImplementer` на том же контуре принимает решение по свежему docker-факту.

**Критерии готовности:** 6/6 сценариев, ассерт чистоты после каждого `finally`, телеметрия снята до удаления, `Skipped: 0`.

**Риски:** локальные образа под тегом ветки перетираются параллельным этапом 8 → обязательна пересборка `E2ePrepare` из этого worktree перед сценариями; отсутствие `"s3worker"` в `BranchImageTag` до подтяжки этапа 8 → fail-fast и согласование с актуальным `feat-s3worker`; `WorkerContainerLister` фильтрует по сети из снапшота → контейнеры создаются в `env.NetworkName`; часы воркера/агента расходятся на 1–2 с → в сценарии 4 `unix=now` с запасом порогов 30/90 с. **Откат:** удалить файл тестов; созданные объекты удаляются `finally` сценариев.

---

### Task 7: Финальные гейты этапа 6 (три серии)

**Цель:** прогнать полный гейт EtcdNode-кода на свежем Release, зафиксировать телеметрию и объём изменений, без скипов и без изменения бюджетов.

**Условие старта:** подтверждение слота у лида задачи ПЕРЕД первым тяжёлым прогоном; прогоны строго по очереди, один в момент времени. **До Task 7 (после Tasks 1–6) выполнить повторную подтяжку `git merge --no-ff feat-s3worker` (этап 8)**, разрешить конфликты в `11-workers.md` §5 / `enums.md` §9 в пользу канона этапа 8 с сохранением аддитивной правки этапа 6, зафиксировать `BASE_S6_GATE=$(git log --merges -1 --format=%H f9f0ed7..HEAD)` в `stage-6/lead-log.md`; `--no-ff` обязателен (feat-s3worker — прямой предок, иначе fast-forward не создаст мерж-коммит). После этого пересобрать Release и прогонять гейты.

**Файлы:** нет (только логи `/tmp/datacluster-stage6-checks/`).

- [ ] **Шаг 1. Release-сборка (отдельная команда)**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo > /tmp/datacluster-stage6-checks/gate-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-build.log` → `EXIT=0`, `0 Warning(s)`, `0 Error(s)`.
- [ ] **Шаг 2. Все 7 юнит-серий (отдельные команды, `--no-build`)**
  `for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" -c Release --no-build --nologo > "/tmp/datacluster-stage6-checks/gate-unit-$p.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage6-checks/gate-unit-$p.log"; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+[0-9]+, Skipped:[[:space:]]+0, Total:[[:space:]]+[0-9]+' "/tmp/datacluster-stage6-checks/gate-unit-$p.log" > "/tmp/datacluster-stage6-checks/gate-unit-$p-check.log" 2>&1; echo "EXIT=$?" >> "/tmp/datacluster-stage6-checks/gate-unit-$p-check.log"; done > /tmp/datacluster-stage6-checks/gate-unit-loop.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-unit-loop.log`
  → 7 логов `EXIT=0` и 7 `grep`-проверок `EXIT=0`; счётчики `82 / 92 / 128 / 28 / 733 / 186 / 169` = **1418**.
- [ ] **Шаг 3. `DataCluster.E2ePrepare` (отдельная команда)**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage6-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-e2eprepare.log` → `EXIT=0`, `[PHASE] e2e-prepare: done in … s — tests can be run`; 4 локальных образа под тегом ветки `DC_IMAGE_TAG` (etcdnode, startup-panel, adminpanel, s3worker — этап 8), publish на хосте, в образ только артефакты, без пуша в registry.
- [ ] **Шаг 4. Интеграции AdminPanel + зачистка**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage6-checks/gate-int-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-int-adminpanel.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+16, Skipped:[[:space:]]+0, Total:[[:space:]]+16' /tmp/datacluster-stage6-checks/gate-int-adminpanel.log > /tmp/datacluster-stage6-checks/gate-int-adminpanel-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-int-adminpanel-check.log` → `EXIT=0`, `grep`-проверка `EXIT=0`; зачистка по §4.
- [ ] **Шаг 5. Интеграции EtcdNode + зачистка**
  `DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo > /tmp/datacluster-stage6-checks/gate-int-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-int-etcdnode.log; grep -E 'Failed:[[:space:]]+0, Passed:[[:space:]]+127, Skipped:[[:space:]]+0, Total:[[:space:]]+127' /tmp/datacluster-stage6-checks/gate-int-etcdnode.log > /tmp/datacluster-stage6-checks/gate-int-etcdnode-check.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-int-etcdnode-check.log` → `EXIT=0`, `grep`-проверка `EXIT=0`; отдельный гейт Task 6 (`--filter "FullyQualifiedName~S3WorkerImplementerLiveTests"` → `Passed: 6`) и зачистка по §4. Фейлы вне области этапа не чинить: зафиксировать тест, команду, коммит, ошибку, артефакты.
- [ ] **Шаг 6. Статические гейты и гигиена**
  - `grep -rn 'Skip =\|\[Skip\]\|\[Ignore\]' src/tests/ > /tmp/datacluster-stage6-checks/gate-skip.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-skip.log` → пусто (`EXIT=1`).
  - `grep -rn 'DllImport\|LibraryImport' src/ --include='*.cs' > /tmp/datacluster-stage6-checks/gate-pinvoke.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-pinvoke.log` → пусто (`EXIT=1`).
  - `grep -rn 'client_ca_key_pem\|S3W_ETCD_BACKUP_SECRETKEY\|it-sk-' src/DataCluster.EtcdNode.App/Workers/S3WorkerImplementer.cs src/DataCluster.EtcdNode.Core/Workers/S3WorkerSpecBuilder.cs > /tmp/datacluster-stage6-checks/gate-secrets.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-secrets.log` → `client_ca_key_pem` не встречается; константа `S3W_ETCD_BACKUP_SECRETKEY` встречается ровно 1 раз (имя env, не значение).
  - `grep -c '\["s3worker"\] = sp.GetRequiredService<S3WorkerImplementer>()' src/DataCluster.EtcdNode.App/Program.cs` → `1`.
  - `git diff --check` → пусто (`EXIT=0`).
  - `git status --porcelain > /tmp/datacluster-stage6-checks/gate-status.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-status.log` → только файлы из §2.1–§2.2 и артефакты `docs/.../stage-6/`; правки этапа 8 (`m-branch-image-tag.md`, `11-workers.md` §5, `enums.md` §9, `BranchImageTag.cs`, `E2ePrepare`, `README.md` и др. по факту мержа) уже закоммичены в `BASE_S6_GATE` повторной подтяжкой перед Task 7, в рабочем дереве их нет.

---

### 3.9. Негативные и граничные сценарии (покрытие Tasks 2–6)

| Сценарий | Ожидаемый результат | Тесты |
|---|---|---|
| Полупара `/settings/s3worker/etcd-backup/**` (один ключ absent/пустой) | fail-fast старта, docker `create` не вызывается, лог без секретов | Task 2 №9, Task 4 №10 |
| Отсутствие/битый `/workers/api_tls/clients/s3worker` или `client_ca_pem` | `Result.Failed`, контейнер не создаётся, повтор на следующем тике | Task 4 №9, Task 6 №1 |
| Серверный серт в env контейнера | отсутствует (`S3WORKER_API__TLS__SERVER_*` нет) | Task 2 №8, Task 4 №8, Task 6 №1 |
| Публикация host-портов / restart-политика docker по умолчанию | `Ports=[]`, `RestartPolicy="no"` явно | Task 2 №12, Task 4 №8, Task 6 №1 |
| Чужие и неатрибутированные контейнеры, тома, сети | не входят в `actual`, не удаляются и не модифицируются | Task 4 №5/12, Task 6 №2 |
| Атрибутированный том с чужими метками | `GetVolumeLabelsAsync` не проходит `IsAttributed`, том не удаляется | Task 4 №12, Task 6 №2 |
| Отсутствие/невалидный `/workers/counts/s3worker`, отказ etcd | `DESIRED_UNKNOWN`, действий нет, повтор по факту следующего тика | Task 4 №2/7 |
| `count=0` при нескольких контейнерах | `STOP_ONE` по одному за тик до нуля; отметки удалены | Task 4 №4/12, Task 5 №2, Task 6 №2 |
| Дрифт Env/образа/сети атрибутированного контейнера | `START_ONE` = замена `stop` → `remove` → `create` → `start`, в бюджете одного действия на тип за тик | Task 4 №6, Task 6 №3 |
| `create` 409 / `start` 304 / `stop`/`remove` 404 | идемпотентность: успех без дубля, отметка удаляется | Task 4 №13, Task 6 №6 |
| Смена лидера посреди операции | решение по свежему docker-факту и отметкам, без локального кэша | Task 5 №4, Task 6 №6 |
| Читаемость секретов `/settings/s3worker/etcd-backup/**` через панель | `{"key","error"}` с фиксированным `error`, без `value_b64` и без значений; логи без PEM и ключей | Task 2 (тест `Handle_RedactsS3WorkerEtcdBackupPair`), Task 4 №10, Task 6 №5, `09-api-sections.md` §5 |

---

## 4. Гейт из трёх серий, телеметрия и зачистка

Точные команды — `README.md:33-57`, `TESTS.md` §1–§4, `AGENTS.md` («EtcdNode-код — гейт из трёх серий»). Порядок: **Release-сборка → 7 юнит-серий → `DataCluster.E2ePrepare` → 2 интеграционные серии**; приёмка панели не требуется (этап не меняет панель и развёртывание).

- Сборка и тесты — ВСЕГДА двумя ОТДЕЛЬНЫМИ командами; тесты — только с `--no-build`; env-префикс при самой команде (не `export`), например:
  `DOTNET_CLI_UI_LANGUAGE=en NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage6-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage6-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage6-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock <dotnet-команда> > /tmp/datacluster-stage6-checks/<лог>.log 2>&1`
  Фактический `DOCKER_HOST` уточняется перед первым тяжёлым прогоном в этом worktree; при недоступности `192.168.0.1:5000`, `api.nuget.org`, Docker Hub/MCR или прав на каталоги — обход только через `/tmp` (`NUGET_HTTP_CACHE_PATH`, временный `NuGet.offline.config` с `-p:RestoreConfigFile=... -p:NuGetAudit=false`, временный `DOCKER_CONFIG` с симлинком `cli-plugins`), без правок файлов репозитория, без изменения версий и без подмены результата; факт и причину обхода фиксировать в журнале.
- Все команды — только в фоне, job id фиксируется, полный вывод в файл, `job_output` с `wait` ≤ 30 с; после старта — в течение 15 с проверить по логам, что тесты стартовали; далее каждые ≤ 2 мин проверять отсутствие зависаний; тест дольше 5 мин — онлайн-анализ логов без остановки и без увеличения таймаутов (`TESTS.md` §1–§2).
- **Тяжёлые прогоны по очереди, один в момент времени, только после подтверждения слота у лида задачи.** Этап 6 идёт параллельно с этапом 8, поэтому перед `E2ePrepare` и интеграциями (после повторной подтяжки `git merge --no-ff feat-s3worker`) пересобрать образ из этого worktree (`stage-6/lead-log.md:19`).
- **Полная зачистка после КАЖДОЙ серии** (own-only, страховочный гейт поверх полного teardown фикстур и сценариев):
  ```bash
  # до серии: сохранить ОТСОРТИРОВАННЫЕ списки объектов; после финальной строки прогона:
  docker ps -aq | sort > /tmp/datacluster-stage6-checks/ids-before.log
  docker volume ls -q | sort > /tmp/datacluster-stage6-checks/vols-before.log
  docker network ls -q | sort > /tmp/datacluster-stage6-checks/nets-before.log
  # … запуск серии …
  docker ps -aq | sort > /tmp/datacluster-stage6-checks/ids-after.log
  docker volume ls -q | sort > /tmp/datacluster-stage6-checks/vols-after.log
  docker network ls -q | sort > /tmp/datacluster-stage6-checks/nets-after.log
  comm -13 <(sort /tmp/datacluster-stage6-checks/ids-before.log) <(sort /tmp/datacluster-stage6-checks/ids-after.log) > /tmp/datacluster-stage6-checks/ids-new.log
  comm -13 <(sort /tmp/datacluster-stage6-checks/vols-before.log) <(sort /tmp/datacluster-stage6-checks/vols-after.log) > /tmp/datacluster-stage6-checks/vols-new.log
  comm -13 <(sort /tmp/datacluster-stage6-checks/nets-before.log) <(sort /tmp/datacluster-stage6-checks/nets-after.log) > /tmp/datacluster-stage6-checks/nets-new.log
  # удалить ТОЛЬКО новые own-объекты с префиксом etcdn-svc-/s3worker-, затем:
  diff -u /tmp/datacluster-stage6-checks/ids-before.log <(docker ps -aq | sort) > /tmp/datacluster-stage6-checks/DIFF_ids.log 2>&1; echo "DIFF_ids_EXIT=$?" >> /tmp/datacluster-stage6-checks/DIFF_ids.log
  diff -u /tmp/datacluster-stage6-checks/vols-before.log <(docker volume ls -q | sort) > /tmp/datacluster-stage6-checks/DIFF_vols.log 2>&1; echo "DIFF_vols_EXIT=$?" >> /tmp/datacluster-stage6-checks/DIFF_vols.log
  diff -u /tmp/datacluster-stage6-checks/nets-before.log <(docker network ls -q | sort) > /tmp/datacluster-stage6-checks/DIFF_nets.log 2>&1; echo "DIFF_nets_EXIT=$?" >> /tmp/datacluster-stage6-checks/DIFF_nets.log
  ```
  Ожидаемо: `DIFF_ids_EXIT=0`, `DIFF_vols_EXIT=0`, `DIFF_nets_EXIT=0`, пустой вывод `diff`. Ручная зачистка — только страховочный гейт; основной механизм — полный teardown в каждом тесте (`finally`, GUID-имена, ассерт чистоты). Никогда не запускать следующую серию поверх незачищенной.
- **Телеметрия:** docker-логи и `inspect` всех контейнеров серии снимаются в teardown **ДО** удаления в `/tmp/datacluster-stage6-checks/<guid>/`; `[PHASE]` и тайминг в журнале; любая фаза > 60 с → автоматический сбор логов и строка `[PHASE]` даже на зелёном прогоне; при падении сценария полный teardown и ассерт чистоты выполняются при любом исходе (телеметрия уже снята), а сохранение контейнеров/томов/сетей для разбора допускается только если провалился сам teardown, с последующей ручной зачисткой перед следующей серией. **Перезапуск упавших тестов для выяснения причин без согласия запрещён** — повтор только после разбора логов и формулировки всех причин.
- Динамические хост-порты (без литералов), бюджет бутстрапа фикстур ≤ 100 с, таймауты и budgets не менять, скипов нет (`Skipped: 0`, `Failed: 0` в каждом отчёте). Фейлы вне области этапа — отдельная задача: фиксируются тест, команда, коммит, ошибка, артефакты и работа продолжается.

## 5. Измеримые критерии готовности

| Критерий | Команда | Ожидаемый результат |
|---|---|---|
| Канон дополнен до кода | `grep -c 'hostname и network-alias' arch/etcdnode/11-workers.md; grep -c 'дрифту спецификации' arch/etcdnode/processes/i-worker-reconcile.md; grep -c 'расхождение спецификации' arch/etcdnode/processes/enums.md; grep -c 'i-worker-reconcile.md](i-worker-reconcile.md)' arch/etcdnode/processes/f-api-tls.md; grep -c '\[e-services.md\](e-services.md)' arch/etcdnode/processes/f-api-tls.md; grep -n '\[e-services.md\](e-services.md)' arch/etcdnode/processes/f-api-tls.md \| grep '^96:'` | `1 / 1 / 1 / 1 / 3 /` пусто (`EXIT=1`); `git diff --stat arch/etcdnode/` — 4 файла |
| Спецификация контейнера | `grep -c 'S3W_ETCD_BACKUP_ACCESSKEY\|S3W_ETCD_BACKUP_SECRETKEY\|S3WORKER_API__TLS__CLIENT_CERT\|S3WORKER_API__TLS__CLIENT_KEY\|S3WORKER_API__TLS__CLIENT_CA_PEM\|/var/run/docker.sock:/var/run/docker.sock' src/DataCluster.EtcdNode.Core/Workers/S3WorkerSpecBuilder.cs`; `grep -c 'RestartPolicy = "no"' src/DataCluster.EtcdNode.Core/Workers/S3WorkerSpecBuilder.cs`; `grep -c 'Ports: \[\]' src/DataCluster.EtcdNode.App/Workers/S3WorkerImplementer.cs` | `6 / 1 / 1` |
| Безусловный клиентский серт | `grep -c 'ProcessOneClientAsync("s3worker", ct)' src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` | `1` |
| Реестр имплементеров | `grep -c '\["s3worker"\] = sp.GetRequiredService<S3WorkerImplementer>()' src/DataCluster.EtcdNode.App/Program.cs`; `grep -c 'AddSingleton(sp => new S3WorkerImplementer(' src/DataCluster.EtcdNode.App/Program.cs` | `1 / 1` |
| DI Docker-интерфейсов | `grep -c 'AddSingleton<IDockerEngine>\|AddSingleton<IDockerVolumeInspector>\|AddSingleton<IDockerImageInspector>' src/DataCluster.EtcdNode.App/Program.cs` | `3` |
| Redaction спец-пары | `grep -c '/settings/s3worker/etcd-backup/' src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs` | `1` |
| Release-сборка | `DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo` | `EXIT=0`, `0 Warning(s)`, `0 Error(s)` |
| Юнит-серии | 7 отдельных `dotnet test ... -c Release --no-build --nologo` | 7 × `EXIT=0`, `Failed: 0, Skipped: 0`, `82 / 92 / 128 / 28 / 733 / 186 / 169` = **1418** |
| Образы E2E | `DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` | `EXIT=0`, `[PHASE] e2e-prepare: done in ...`, 4 образа под тегом ветки `DC_IMAGE_TAG` (вкл. `datacluster/s3worker`), publish на хосте |
| Интеграции AdminPanel | `dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests -c Release --no-build --nologo` | `EXIT=0`, `Failed: 0, Passed: 16, Skipped: 0` |
| Интеграции EtcdNode | `dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo` | `EXIT=0`, `Failed: 0, Passed: 127, Skipped: 0`; фильтр `~S3WorkerImplementerLiveTests` → `Passed: 6` |
| Зачистка и гигиена | snapshot `diff` по ids/vols/nets, `git diff --check`, `git status --porcelain` | три `DIFF_*_EXIT=0`, `git diff --check` пуст, статус — только файлы карты §2.1–§2.2 + `stage-6/` (правки этапа 8 закоммичены в `BASE_S6_GATE`) |

## 6. Риски и откат

| Риск | Последствие | Обнаружение | Митигация / откат |
|---|---|---|---|
| Канон `11-workers.md` §5 неполон, `enums.md` §11 расходится с I §2, `F` §4 противоречит `e-services` §1 | расхождение канона и кода, неверная ссылка на `e-services` | Task 1 Шаг 1 | Исправить канон первично до кода (Task 1); откат `git checkout --` четырёх файлов канона |
| `DockerEngine.BuildContainerBody` по умолчанию ставит `RestartPolicy="unless-stopped"` | docker перезапускает контейнер в обход процессу I | Task 2 №12, Task 4 №8, Task 6 №1 (`docker inspect`) | Явно `RestartPolicy = "no"`; откат — удалить `S3WorkerSpecBuilder.cs` |
| `/workers/api_tls/clients/s3worker` не выпускается процессом F | `StartOneAsync` fail-fast, cert-канал `s3worker` не поднимается | Task 3 №1, Task 4 №9 | Безусловный выпуск в `ApiTlsProcess` (Task 3); откат `git checkout -- src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs` |
| Полупара `/settings/s3worker/etcd-backup/**` или утечка секрета в лог/ответ панели | старт с неполными кредами / раскрытие секретов через `POST /api/admin-panel/keys` | Task 2 (redaction-тест, №9), Task 4 №10, Task 6 №5 | Fail-fast до docker `create`, логи только «тип, операция, причина», ветка `TryRedact` для `/settings/s3worker/etcd-backup/**` по `09` §5 |
| Коллизия тега `datacluster/etcdnode:dev` с параллельным этапом 8 | 404 на новых маршрутах и неактуальный агент в интеграциях | `docker image inspect`, первые интеграционные сценарии | Пересобрать `E2ePrepare` из этого worktree перед интеграциями, не трогать чужие образы |
| Чужой живой контур на docker-хосте | фейлы живых фикстур вне области этапа | полная интеграционная серия | Не чинить и не перезапускать без разбора; зафиксировать тест/команду/ошибку/артефакты |
| Отсутствие четвёртого локального образа `datacluster/s3worker:<branch-tag>` до подтяжки этапа 8 | `CreateContainerAsync` не сможет поднять контейнер в интеграциях и при старте агента | Task 6, `docker image inspect` | Подтянуть актуальный `feat-s3worker` (этап 8: `m-branch-image-tag.md`, `BranchImageTag`, `E2ePrepare`), собрать `E2ePrepare`; в коде/каноне этапа 6 нет `:dev`; `owns3:dev` не требуется |
| Неаддитивная правка `Program.cs` или другого общего файла | конфликт с параллельными этапами | `git diff` после Task 5 | Строго аддитивные вставки; при выявлении неаддитивной правки — остановиться и доложить лиду |

**Откат этапа целиком:** `git checkout -- arch/etcdnode/11-workers.md arch/etcdnode/processes/i-worker-reconcile.md arch/etcdnode/processes/enums.md arch/etcdnode/processes/f-api-tls.md src/DataCluster.EtcdNode.Core/Etcd/SettingsKeys.cs src/DataCluster.EtcdNode.Core/Etcd/EtcdDomainKeys.cs src/DataCluster.EtcdNode.Core/Services/ApiTlsProcess.cs src/DataCluster.EtcdNode.App/Program.cs src/DataCluster.EtcdNode.App/Api/Operations/AdminPanelKeysHandler.cs src/tests/DataCluster.EtcdNode.UnitTests/Services/ApiTlsProcessTests.cs src/tests/DataCluster.EtcdNode.UnitTests/App/AdminPanelKeysHandlerTests.cs` и удалить 6 новых файлов из §2.1; повторить сборку и 7 юнит-серий на чистой базе `BASE_S6` (или `BASE_S6_GATE`, если подтяжка этапа 8 уже выполнена; мерж этапа 8 сохраняется). Необратимых миграций, удаления данных или изменения бюджетов этап не выполняет.

## 7. Список файлов и коммитов, гейт объёма

**Файлы (6 новых + 11 изменяемых = 17):**
- Новые (§2.1): `S3WorkerSpecBuilder.cs`, `S3WorkerSpecBuilderTests.cs`, `S3WorkerImplementer.cs`, `S3WorkerImplementerTests.cs`, `WorkerReconcileS3WorkerTests.cs`, `S3WorkerImplementerLiveTests.cs`.
- Изменяемые (§2.2): `arch/etcdnode/11-workers.md`, `arch/etcdnode/processes/i-worker-reconcile.md`, `arch/etcdnode/processes/enums.md`, `arch/etcdnode/processes/f-api-tls.md`, `SettingsKeys.cs`, `EtcdDomainKeys.cs`, `ApiTlsProcess.cs`, `Program.cs`, `ApiTlsProcessTests.cs`, `AdminPanelKeysHandler.cs`, `AdminPanelKeysHandlerTests.cs` (последние два — аддитивно/точечно).

**Коммиты (по задачам, в feature-ветке `feat-s3worker-stage-6`, без мержа):**
1. `этап 6 / Task 1: канон s3worker — hostname/alias, дрифт спецификации, enums §11, ссылка F→I`
2. `этап 6 / Task 2: Core — спецификация контейнера s3worker, ключи спец-пары и redaction`
3. `этап 6 / Task 3: Core — безусловный выпуск clients/s3worker`
4. `этап 6 / Task 4: App — имплементер s3worker и атрибутированная чистка`
5. `этап 6 / Task 5: реестр имплементеров s3worker`
6. `этап 6 / Task 6: живые интеграции имплементера s3worker`
   Файлы ревью (`stage-6/review.md`, `review-*.md`) и логи в коммиты НЕ включать.

**Гейт объёма:** корректная пост-ревью база — `BASE_S6_GATE`, последний мерж-коммит в `f9f0ed7..HEAD`, созданный повторной подтяжкой `git merge --no-ff feat-s3worker` (этап 8) перед Task 7; стартовая база Task 1 — актуальный `feat-s3worker` на старте (`BASE_S6 = f9f0ed7`), без обязательного мержа до Task 1. Хэш `BASE_S6_GATE` фиксируется в `stage-6/lead-log.md`; в команде ниже он вычисляется как `git log --merges -1 --format=%H f9f0ed7..HEAD` (при отсутствии мерж-коммита команда fail-closed):
`BASE_S6_GATE=$(git log --merges -1 --format=%H f9f0ed7..HEAD); git diff --stat "$BASE_S6_GATE"..HEAD -- . ':(exclude)docs/superpowers/2026-12-20-datacluster-s3worker/stage-6/plan.md' ':(exclude)docs/superpowers/2026-12-20-datacluster-s3worker/stage-6/review.md' ':(exclude)docs/superpowers/2026-12-20-datacluster-s3worker/stage-6/review-*.md' ':(exclude)docs/superpowers/2026-12-20-datacluster-s3worker/stage-6/lead-log.md' ':(exclude)*.log' > /tmp/datacluster-stage6-checks/gate-volume.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage6-checks/gate-volume.log`
Ожидаемо: ровно 17 файлов из карты §2.1–§2.2 относительно `BASE_S6_GATE`; файлы этапа 8 по факту мержа (`arch/etcdnode/processes/m-branch-image-tag.md`, `arch/etcdnode/11-workers.md` §5, `arch/etcdnode/processes/enums.md` §9, `src/tests/BranchImageTag.cs`, `src/tests/DataCluster.E2ePrepare/Program.cs`, `README.md`, `docker/s3worker/**` и др.) входят в `BASE_S6_GATE` и в этот дифф НЕ попадают (конфликты в `11-workers.md` §5 / `enums.md` §9 разрешены в пользу канона этапа 8, в диффе относительно `BASE_S6_GATE` учитывается только аддитивная правка этапа 6); служебные файлы (чек-боксы плана, отчёты ревью, логи, журнал лида) исключены; `git diff --check` пуст.

## 8. Не проверено

На этапе планирования запускались ТОЛЬКО чтение файлов и read-only просмотр git-состояния; сборки и тесты не запускались. Не проверено:
- Компиляция предлагаемых типов/сигнатур и поведение в рантайме: `S3WorkerContainerSpec`, `S3WorkerSpecBuilder`, `S3WorkerImplementer`, безусловный выпуск `clients/s3worker`, регистрация в `Program.cs` (подтверждается Tasks 2–5).
- Реальные счётчики `Passed` после добавления 35 юнитов и 6 интеграций, прохождение гейта из трёх серий, `DataCluster.E2ePrepare` и зачистка после каждой серии (Task 7).
- Фактический `DOCKER_HOST`, доступность registry `192.168.0.1:5000`, `api.nuget.org`, четвёртого локального образа `datacluster/s3worker:<branch-tag>` после подтяжки этапа 8 и состояние чужих контейнеров/сетей/томов в момент исполнения (проверяет лид перед первым тяжёлым прогоном; `stage-6/lead-log.md:14–15` фиксирует наличие dotnet 11.0.100, docker 29.10.2 и `owns3:dev` на момент запуска планера).
- Поведение `POST /api/admin-panel/keys` с реальным mTLS CN `adminpanel` на засеянной спец-паре (Task 6 сценарий 5).
- Итоговое содержимое подтянутого `feat-s3worker` (этап 8) перед Task 7 и хэш `BASE_S6_GATE`: на момент планирования `feat-s3worker` находится на `f9f0ed7` и четвёртого локального образа ещё не содержит; перечень файлов этапа 8 в §7 приведён по факту повторной подтяжки.
- Ревью плана, ревью задач, ревью этапа и коммиты (выполняет лид по флоу).

## Чек-лист исполнения

- [ ] Task 1: канон `arch/` (spec-first, 4 точечных дополнения)
- [ ] Task 2: Core — спецификация контейнера `s3worker`, ключи спец-пары и redaction (13 юнитов)
- [ ] Task 3: Core — безусловный выпуск `/workers/api_tls/clients/s3worker` (+3 юнита)
- [ ] Task 4: App — `S3WorkerImplementer`, подъём/дрифт/останов/чистка (14 юнитов)
- [ ] Task 5: регистрация в реестре `Program.cs`, DI-биндинги и связка с `ReconcileLoop` (5 юнитов)
- [ ] Task 6: 6 живых интеграционных сценариев с GUID-изоляцией и телеметрией
- [ ] Task 7: гейт из трёх серий, зачистка, статические проверки, гейт объёма
