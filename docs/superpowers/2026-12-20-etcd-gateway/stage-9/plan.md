# Этап 9 — Бутстрап: план

Ветка задачи: `feat-etcd-gateway`.
Спека: [`../spec.md`](../spec.md). Черновик: [`../draft.md`](../draft.md).
Образцы формата и глубины: [`../stage-5/plan.md`](../stage-5/plan.md), [`../stage-7/plan.md`](../stage-7/plan.md), [`../stage-8/plan.md`](../stage-8/plan.md).
Этап: 9 — «Бутстрап» (трек A, StartupPanel + развёртывание).
Зависимости: этап 3 [→ 3] и этап 8 [→ 8] — приняты (как и этапы 1–7).
Рабочая база этапа 9 для diff-гейтов §6: `9efb693a187722041b95394c30da7b12856da264` — фактический текущий HEAD ветки `feat-etcd-gateway` на момент правки плана после мержа этапа 10 (проверено `git log -1`: «Этап 10: пост-мерж проверка объединённой ветки — все серии зелёные (стартап-панель 131, AdminPanel 122/9, EtcdNode 511/93)»; этап 10 влит коммитом `91526d8` «Merge branch 'feat-adminpanel' into feat-etcd-gateway»). База чтения номеров строк `StartupPanel`/`EtcdNode`/`Shared.Docker` — `ffff77da1fac6e0207f565ea75e02450e8a7561f` (HEAD до мержа этапа 10; эти области этапом 10 не затронуты — номера строк в текущем HEAD совпадают, проверено чтением). Все diff-гейты и границы диффа этапа 9 считаются от рабочей базы `9efb693`.
Статус: план на ревью.

> **Для исполнителей:** обязательный под-скилл — `superpowers:subagent-driven-development` (рекомендуется) или `superpowers:executing-plans`. Работать по задачам по порядку; отмечать шаги чекбоксами `- [ ]`.

## Оглавление

1. [Цель и границы этапа](#1-цель-и-границы-этапа)
2. [Исходное состояние и расхождения](#2-исходное-состояние-и-расхождения)
3. [Контрактные решения плана](#3-контрактные-решения-плана)
4. [Карта «спека → задачи»](#4-карта-спека--задачи)
5. [Задачи](#5-задачи)
6. [Проверки (гейты)](#6-проверки-гейты)
7. [Риски, откат, телеметрия и непроверенное](#7-риски-откат-телеметрия-и-непроверенное)
8. [Открытые вопросы](#8-открытые-вопросы)
9. [Передача этапам 10–13](#9-передача-этапам-1013)
10. [Самопроверка плана](#10-самопроверка-плана)

## 1. Цель и границы этапа

### 1.1. Цель

Реализовать формулировку спеки §7 «Этап 9»: «**Бутстрап.** Публикация API seed на host loopback на фазу бутстрапа; вызов `POST /api/etcd/password`; env seed (временный CA, серверный TLS-материал). [→ 3, 8]», раскрытую в спеке §3.3, §3.4, §3.6, §4.2, §6.2, §6.3 и каноне:

- `arch/startup-panel/03-startup-process.md` §3 — 13 шагов; шаг 6 `seed-create` публикует API seed только на `127.0.0.1:<host-port>:8080` (host-port — динамический свободный); шаг 7 `etcd-password` вызывает `POST /api/etcd/password` по host loopback через хост-шлюз с бутстрап-клиентским сертом и временным CA; публикация снимается штатной остановкой seed (`seed-exit`); `tls-settings` проверяет два пароля и готовит временный CA;
- `arch/startup-panel/04-tls-zip.md` §1 — временный CA `datacluster-bootstrap-ca` и бутстрап-клиентский серт CN `seed` уже генерируются этапом 8; этап 9 использует их и вводит runtime-выпуск внутреннего клиентского серта CN `etcdnode` для seed; §2 — в ZIP бутстрап не входит;
- `arch/startup-panel/05-deployment.md` §2 — `extra_hosts: host.docker.internal:host-gateway` в compose панели: маршрут из контейнера панели на host loopback;
- `arch/startup-panel/01-module.md` §1, §4 — единственное исключение из запрета вызовов API узлов панелью: шаг `etcd-password`; секреты не логируются;
- `arch/etcdnode/09-api-sections.md` §4 — приём временного CA/CN `seed` только для `POST /api/etcd/password`; после бутстрапа временный CA не принимается;
- `arch/etcdnode/10-etcd-auth.md` §3–§5, `arch/etcdnode/07-api.md` §2, `arch/etcdnode/00-etcd-contract.md` §1, §6.1, §7, `arch/etcdnode/01-agent.md` §2–§4, `arch/etcdnode/processes/g-etcd-auth.md` §2–§4, `arch/etcdnode/processes/d-seed-lifecycle.md` — контракт EtcdNode уже реализован этапами 3–7; этап 9 его не меняет.

Что именно входит в этап 9:

1. **Публикация API seed только на host loopback на время сид-процесса.** Контейнер `etcd-seed` создаётся с единственной публикацией `127.0.0.1:<динамический host-port>:8080`; host-port выделяет Docker (эффективная привязка `HostPort=""` к `127.0.0.1`), панель узнаёт фактический порт из `docker inspect` контейнера seed; иных host-портов у seed и managed-узлов нет. Публикация активна, пока seed работает, и исчезает вместе с его штатным self-stop (`seed-exit`); отдельной операции снятия нет. Docker-движок `Shared.Docker` получает поддержку `HostIp` и эфемерного `HostPort=0` без изменения поведения существующих потребителей.
2. **Env seed.** `SeedSpecBuilder.BuildEnv` дополнительно передаёт seed: `ETCDNODE_BOOTSTRAP_CA_PEM` (публичная часть временного CA), `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY` (внутренний клиентский серт CN `etcdnode`, подписанный CA контура, — чтобы seed как лидер мог вызывать `/api/etcd/password` managed-узлов после переключения доверия), сохраняет серверный TLS-материал `ETCDNODE_API_TLS_CERT/KEY` и `ETCDNODE_API_TLS_CLIENT_CA` (CA контура) и `ETCDNODE_API_TLS_CLIENT_CA_KEY`. Приватный ключ временного CA `BootstrapCaKeyPem`, бутстрап-клиентский серт/ключ панели CN `seed`, пароль etcd в env не попадают. Внутренний клиентский серт CN `etcdnode` выпускается из CA контура на каждом `tls-settings` (включая режим `Import`), хранится только в runtime-пакете в памяти и в ZIP не входит.
3. **Бутстрап-клиент EtcdNode API (Core StartupPanel).** Реализация `POST https://host.docker.internal:<host-port>/api/etcd/password` с телом `{"password":"<EtcdPassword>"}`: клиентский mTLS-серт — бутстрап-клиентский CN `seed` (временный CA); серверный серт seed проверяется по CA контура из runtime-пакета с проверкой имени `host.docker.internal`; системное доверие не используется. Ответы: 200 — принят (повтор идемпотентен); 400/409 и любой другой не-200 HTTP — отказ; сетевые/TLS-ошибки — временная недоступность. Пароль и PEM не пишутся в `detail`, `lastError` и логи; тело ответа не логируется.
4. **13-й шаг `etcd-password` в StartupPanel.** `StepIds`/`StartupRunState`: 13 шагов в каноническом порядке (`etcd-password` между `seed-create` и `etcd-init`), заголовок шага; `StartupOrchestrator` выполняет шаг после создания/старта seed: берёт фактический loopback-порт из inspect, проверяет, что для порта 8080 нет публикаций вне `127.0.0.1`, вызывает API; 200 → `Ok`; 400/409/иной HTTP → `Failed` сразу; сетевые/TLS-ошибки и ещё не появившаяся привязка порта повторяются до дедлайна `nodeBootSec` с опросом `scanIntervalSec`; исчерпание → `Failed`; при ошибке — штатная полная own-only зачистка. Временный бутстрап-материал панели очищается из памяти по завершении любого прогона (успех/ошибка).
5. **Compose панели.** `deploy/startup-panel/docker-compose.yml`: `extra_hosts: ["host.docker.internal:host-gateway"]`; единственная публикация панели по-прежнему `127.0.0.1:5080:8080`, volume docker.sock, без сети ДЦ, без `restart`.
6. **Тесты StartupPanel и Shared.Docker** (юнит-серии): порт-биндинги `Shared.Docker`; выпуск внутреннего клиентского серта; env seed (новые ключи, отсутствие секретов); бутстрап-клиент (коды, сеть, TLS-цепочка/имя); оркестратор (13 шагов, динамический порт, loopback-only, retry/дедлайн, отказы 400/409, очистка); обновление существующих тестов/фейков под 13 шагов и реальную последовательность seed (seed остаётся Running до принятия пароля, затем bootstrap доводит состав и выходит).
7. **Полный приёмочный прогон стартовой панели** в объёме трека 8→9 (решение пользователя 2026-12-24): подъём compose → старт контура с установкой пароля etcd → проверки (13 шагов, публикация seed только loopback с динамическим портом, auth etcd, состав, публикация снята) → повторный старт (`already-running`) → export ZIP → stop (self-stop панели, контур жив) → зачистка без остатков; телеметрия и `[PHASE]` для фаз > 60 с.
8. **Задача 0 canon-first:** уточнить в каноне StartupPanel то, что для буквальной реализации этапа 9 сейчас неоднозначно: политика повторов шага `etcd-password`, точный URL/доверие серверного серта, runtime-выпуск внутреннего клиентского серта CN `etcdnode` и момент очистки бутстрап-материала панели. Без правки `arch/etcdnode/**`.

### 1.2. Что НЕ делается (вне этапа 9)

- **Этапы 10–11** — AdminPanel (discovery, входные точки из декларации, `/api/admin-panel/*`, удаление etcd-клиента) — не входят; `arch/adminpanel/**`, `src/DataCluster.AdminPanel.*` не меняются.
- **Этап 12** — тестовый харнесс в роли seed (создание учётки/ключей в обход панели, обновление фикстур) — не входит.
- **Этап 13** — интеграционные покрытия спек §6.2 для EtcdNode/AdminPanel и финальная приёмка задачи — не входят. Полный приёмочный прогон стартовой панели по решению пользователя 2026-12-24 выполняется здесь, в рамках трека 8→9, и не откладывается на этап 13.
- **EtcdNode не меняется:** `arch/etcdnode/**`, `src/DataCluster.EtcdNode.*`, `src/DataCluster.EtcdNode.UnitTests`, `src/DataCluster.EtcdNode.IntegrationTests` не правятся. Контракт `POST /api/etcd/password`, приём временного CA, авторизация по CN, переключение доверия и т.д. уже реализованы этапами 3–7 и только потребляются панелью.
- **Не меняются:** `arch/adminpanel/**`, `src/DataCluster.AdminPanel.*`, `src/DataCluster.Shared.Etcd.*`, `src/DataCluster.Shared.Core.*`, `src/DataCluster.Shared.Tls.*`, `src/DataCluster.StartupPanel.Core/StartupParameters.cs`, `StartupParametersStore.cs`, `PasswordHasher.cs`, `StartupDefaults.cs` (значения бюджетов/дефолтов не меняются), `Zip/StartupZipCodec.cs`, `Docker/AdminPanelSpecBuilder.cs`, `Docker/ContourCleanup.cs`, `Docker/ContourHealth.cs`, `Docker/DockerCheckRunner.cs`, `Docker/IStartupDocker.cs` (существующий фасад расширять не требуется), `Docker/ContourDocker.cs`, `frontend/**`, `docker/**`, `deploy/etcd/**`, `deploy/tls/**`, чужие планы/отчёты этапов 1–8, `src/.idea/`, worktree трека B `.worktrees/feat-adminpanel`.
- **Не вводятся:** новые численные бюджеты/таймауты/циклы (используются только канонические `nodeBootSec` = 100 с, `scanIntervalSec` = 5 с), новые ключи etcd, новые доменные метрики, новые пакеты NuGet, P/Invoke, изменение env-контракта EtcdNode (имена переменных уже есть в `Options.cs:187-196`), изменение формата ZIP (остаётся ровно `settings.json` + 6 файлов `tls/*`), новая политика docker/перезапуска, ручной proxy и т.п.

### 1.3. Критерий готовности этапа

Этап принят, когда одновременно:

1. Задача 0 выполнена первой: канон `arch/startup-panel/03-startup-process.md` и `04-tls-zip.md` однозначно фиксируют то, что перечислено в §1.1 п.8/задаче 0; `arch/etcdnode/**`, `arch/adminpanel/**` не изменены.
2. В `Shared.Docker`: `PortMap` несёт опциональный `HostIp`; `HostPort=0` кодируется пустым `HostPort` и позволяет Docker выделить эфемерный порт; `HostIp` попадает в `PortBindings`; `InspectContainerAsync` возвращает `HostIp` (пустой/`0.0.0.0`/`::` нормализуются в `null`, loopback сохраняется); существующие потребители с `HostIp=null` и фиксированным портом не меняют тело запроса/семантику.
3. В `StartupPanel.Core`:
   - `TlsGenerator.WithInternalClient(TlsPackage)` выпускает внутренний клиентский серт CN `etcdnode`, EKU `clientAuth`, RSA 2048, подписанный CA контура из `CaKeyPem`, без SAN; обновляет `TlsPackage.InternalClientCertPem/InternalClientKeyPem`, сохраняя остальные поля; без `CaKeyPem` — `ApplicationException`;
   - `SeedSpecBuilder.BuildEnv(parameters, runtimeTls, bootstrap)` требует непустые `InternalClientCertPem/KeyPem` и `BootstrapCaCertPem`; env seed содержит `ETCDNODE_BOOTSTRAP_CA_PEM`, `ETCDNODE_API_TLS_CLIENT_CERT`, `ETCDNODE_API_TLS_CLIENT_KEY`; по-прежнему содержит `ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA`, `ETCDNODE_API_TLS_CLIENT_CA_KEY`, `ETCDNODE_ADMINPANEL__*`, `ETCDNODE_NODES`, все дефолты; не содержит `EtcdPassword`, `BootstrapCaKeyPem`, `BootstrapClientCertPem/KeyPem` и ключей с `ETCD_PASSWORD`; `BuildSpec` (обе перегрузки) задаёт ровно одну публикацию `PortMap(8080, 0, "127.0.0.1")`;
   - `IBootstrapPasswordClient`/`EtcdBootstrapClient` реализуют mTLS-вызов: клиентский серт CN `seed` из `BootstrapTlsPackage`; доверие серверу — только CA контура из `TlsPackage` (не системное, не bootstrap CA) + проверка имени `host.docker.internal`; 200 → `Accepted`; не-200 → `Rejected(code)`; сетевые/TLS/таймаут (кроме отмены вызывающим) → `Unreachable`; тело ответа и пароль не попадают в ошибки;
   - `StepIds.All` — ровно 13 шагов в каноническом порядке, `EtcdPassword = "etcd-password"` стоит после `SeedCreate` перед `EtcdInit`; `Title(EtcdPassword)` — непустая человеческая строка (например, «Передача пароля etcd»); `StartupRunState`/UI/Program-комментарии отражают 13 шагов;
   - `StartupOrchestrator` после `SeedCreateAsync` исполняет `EtcdPasswordAsync`: inspect seed → проверка Running и единственной привязки порта 8080 только с `HostIp == "127.0.0.1"` и `HostPort > 0` → URI `https://host.docker.internal:<HostPort>/api/etcd/password` → вызов с `parameters.EtcdPassword`; 200 → шаг `Ok`; 400/409/иной HTTP → немедленный `Failed` без секрета в `detail`; сетевые/TLS-ошибки и отсутствие привязки → повтор через `scanIntervalSec` до `nodeBootSec`, затем `Failed` без секрета; не-loopback привязка → немедленный `Failed` без вызова API; при любом `Failed`/ошибке — полная own-only зачистка; в `finally` любого прогона `_store.ClearBootstrap()`; успешный прогон завершает 13 шагов `Ok`, `Run == Completed`;
   - `StartupOrchestrator.TlsSettingsAsync` после `WithPanelCertificate` вызывает `WithInternalClient`, генерирует свежий `BootstrapTlsPackage`, кладёт оба в store/`_seedEnv`; при `already-running` шаг не исполняется, API пароля не вызывается, бутстрап очищен.
4. В `deploy/startup-panel/docker-compose.yml` сервис `startup-panel` содержит `extra_hosts` с `host.docker.internal:host-gateway`; прочие параметры compose не изменены.
5. Тесты: `DataCluster.Shared.Docker.UnitTests` — **85 passed / 0 failed / 0 skipped** (база 82, +3); `DataCluster.StartupPanel.UnitTests` — **154 passed / 0 failed / 0 skipped** (база 131, +23: 4 TLS-генератор, 2 env seed, 1 очистка бутстрапа, 9 бутстрап-клиент, 7 оркестратор); остальные юнит-серии на объединённом HEAD после мержа этапа 10 (этап 9 их код не меняет): Shared.Etcd 126, EtcdNode 511, Shared.Core 70, Shared.Metrics 28, AdminPanel 122; интеграция EtcdNode — 93 passed / 0 failed / 0 skipped; интеграция AdminPanel — 9 passed / 0 failed / 0 skipped (регрессия на объединённом HEAD после этапа 10; код AdminPanel этапом 9 не менялся).
6. Гейты §6 пройдены на свежем Release: Release-сборка 0 ошибок/0 предупреждений → юнит-серии `--no-build` → `DataCluster.E2ePrepare` (три образа: etcdnode, startup-panel, adminpanel) → интеграционные серии `--no-build` → полный приёмочный прогон стартовой панели (compose → старт с установкой пароля → проверки → повторный старт → export → stop → зачистка без остатков) — отдельными командами, env-префикс при самой команде, полные логи в файлы, зачистка и телеметрия, скипов нет.
7. Границы диффа: ровно пути §6 п.1 (28 путей `arch/`, `src/`, `deploy/` + план/отчёт ревью/отчёты исполнителей в `docs/.../stage-9/`); остальные `EtcdNode.*`, `AdminPanel.*`, `Shared.*` (кроме `Shared.Docker`), `docker/**`, `frontend/**` не меняются.
8. Ревью плана принято до правок; после правок — ревью diff; любая правка после апрува аннулирует его; после кода — ревью каждой задачи и этапа целиком (TASKS.md §6–§7).

## 2. Исходное состояние и расхождения

Все номера строк ниже проверены чтением на базе чтения `ffff77d` (области StartupPanel/EtcdNode/Shared.Docker не затронуты мержем этапа 10; рабочая база diff-гейтов — `9efb693`, см. шапку) в worktree `feat-etcd-gateway` (только чтение; сборки/тесты планировщиком не запускались).

### 2.1. Канон (уже описывает целевое состояние этапа 9, но с пробелами для буквальной реализации)

- `arch/startup-panel/03-startup-process.md`:
  - `:31-47` — таблица 13 шагов; `:40` шаг 6 `seed-create`: «ПУБЛИКАЦИЯ API только на host loopback `127.0.0.1:<host-port>:8080`, host-port — динамический свободный; иных host-портов нет»; `:41` шаг 7 `etcd-password`: вызов `POST /api/etcd/password` к API seed по host loopback через хост-шлюз с бутстрап-клиентским сертом и временным CA; «дедлайн `nodeBootSec`, опрос `scanIntervalSec`; 400/409/сеть — `Failed` с `detail` БЕЗ пароля»; `:45` шаг 11 `seed-exit`: «после остановки контейнера docker порт бутстрап-публикации не транслирует — публикация снимается вместе с остановкой»;
  - `:49-56` — публикация вводится при `seed-create`, активна на время всего сид-процесса, снимается остановкой контейнера (`seed-exit`); отдельной операции снятия нет;
  - `:58-72` — детализация `tls-settings`: два пароля; env seed содержит `ETCDNODE_API_TLS_CLIENT_CA_KEY`, `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH`, `ETCDNODE_ADMINPANEL__TLS__CERT/KEY`, `ETCDNODE_BOOTSTRAP_CA_PEM` и серверный TLS-материал с SAN-каноническим набором; «Пароль etcd в env НЕ входит»;
  - `:74-89` — ветви `already-running`: шаги 3–13 не исполняются / ремонт панели без пароля / обычный прогон.
  - **Пробел 1:** не сказано, что считать «сетью — Failed»: при старте seed API может ещё не принимать соединения; опрос `scanIntervalSec` до дедлайна `nodeBootSec` имеет смысл только для временных сетевых/TLS-ошибок. Нужна явная политика: 400/409/иной не-200 HTTP — терминальный отказ сразу; сетевые/TLS-ошибки без HTTP-ответа — повтор до дедлайна, затем `Failed`.
  - **Пробел 2:** не зафиксирован точный URL вызова (`https://host.docker.internal:<host-port>/api/etcd/password`) и чем бутстрап-клиент проверяет серверный серт. Серверный серт seed — install-серт CN `etcdnode` (SAN включает `host.docker.internal` и `127.0.0.1`), подписан CA контура; временный CA используется seed'ом для проверки КЛИЕНТСКОГО серта панели (`arch/etcdnode/09-api-sections.md` §4). Клиент панели обязан проверять сервер по CA контура, а не по временному CA.
  - **Пробел 3:** не сказано, когда панель очищает временный CA/бутстрап-клиентский серт из памяти. В этапе 8 (риск 6 плана `stage-8/plan.md:1655-1663`) момент очистки отложен на этап 9. Решение этапа 9: очищать `StartupParametersStore.Bootstrap` в `finally` любого прогона (успех/ошибка); публичный CA уже в env seed.
  - **Пробел 4:** «host-port — динамический свободный» не фиксирует механизм. Для панели, работающей через Docker API, штатный путь — попросить Docker выделить эфемерный порт (`PortBindings` с `HostPort=""`, `HostIp="127.0.0.1"`) и прочитать фактический порт из inspect. Без явного `HostIp` Docker публикует порт на всех интерфейсах (`0.0.0.0`), что нарушает «окно публикации — только host loopback».
- `arch/startup-panel/04-tls-zip.md`:
  - `:13-21` — таблица TLS: install CA/серт/клиент/панель; `:20` временный CA `datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок 1 день, каждым стартом, только в памяти прогона, в ZIP не входит; `:21` бутстрап-клиентский серт CN `seed`, EKU `clientAuth`, RSA 2048, срок 1 день, только в памяти, в ZIP не входит;
  - `:34-42` — типы `TlsPackage` и `BootstrapTlsPackage`; приватные ключи не логируются; имена полей `BootstrapCaCertPem`, `BootstrapCaKeyPem`, `BootstrapClientCertPem`, `BootstrapClientKeyPem`;
  - `:44-91` — ZIP: ровно `settings.json` + 6 файлов `tls/*`; `etcdPassword` открытым текстом; бутстрап в ZIP не входит.
  - **Пробел 5:** в таблице есть только клиентский серт CN `seed` (`tls/client.crt`), но seed-у на бутстрапе нужен внутренний клиентский серт CN `etcdnode` в env `ETCDNODE_API_TLS_CLIENT_CERT/KEY` (`arch/etcdnode/01-agent.md` §3 `:108-111, 121-125`, `arch/etcdnode/09-api-sections.md` §3 `:47-52`). Серверный серт seed и managed-узлов принимает секцию `/api/etcd/*` только с CN `etcdnode` (`arch/etcdnode/09-api-sections.md` §2 `:23-30`). У `TlsGenerator.Generate()` сейчас только клиент CN `seed` (см. §2.2), недостающий серт CN `etcdnode` надо выпускать в runtime из `CaKeyPem` и передавать seed в env; в ZIP его нет.
- `arch/startup-panel/05-deployment.md:21-34` — compose панели: `extra_hosts host.docker.internal:host-gateway` для бутстрап-вызова, `restart` нет, сеть ДЦ не подключается, публикация `127.0.0.1:5080:8080`; `:57-61` — `POST /api/check` проверяет два образа.
- `arch/startup-panel/01-module.md:13,16-21,53-70` — Core содержит бутстрап-клиент EtcdNode API; единственное исключение — `POST /api/etcd/password` к seed по host loopback; секреты в логи не пишутся; `arch/startup-panel/02-api.md:20-21,30-40,107-116` — 13 шагов в `/api/state`, поля паролей и их нелогирование.
- `arch/etcdnode/09-api-sections.md:54-71` — бутстрап-исключение: временный CA (публичная часть в env `ETCDNODE_BOOTSTRAP_CA_PEM`) проверяет клиентские серты панели; клиентский серт CN `seed`, EKU `clientAuth`; только `POST /api/etcd/password`; после подтверждённого включения auth доверие переключается на CA контура.
- `arch/etcdnode/10-etcd-auth.md:44-104` — источники пароля; seed получает от панели по временному CA; managed/перезапуск — от лидера по CA контура; `POST /api/etcd/password`: 200/400/409, идемпотентность, пароль не логируется.
- `arch/etcdnode/07-api.md:29-46` — общие коды; `POST /api/etcd/password` не обращается к etcd и 503 не отдаёт; `arch/etcdnode/01-agent.md:52-78,100-156,197-238` — API seed на env-серте и временном CA, host-публикация только seed на бутстрап; состав env seed/managed; внутренний клиентский серт; порядок старта.
- `arch/etcdnode/00-etcd-contract.md:29-31,46-57,231-245` — серверный серт CN `etcdnode`/SAN, внутренний и клиентские серты, `updated_by`, декларация `adminpanel` (env endpoints); `:251-272` — настройки adminpanel.
- `arch/etcdnode/processes/g-etcd-auth.md:25-47,79-98` — автомат `AUTH_PROBE/ETCD_AUTH_DISABLED/BOOTSTRAP_AUTH/BOOTSTRAP_WRITE`; `processes/d-seed-lifecycle.md:43-52` — seed самовыводится после доводки managed-состава.
- Эти контракты EtcdNode менять не требуется — этап 9 их только потребляет.

### 2.2. Код этапов 1–8 (факт на базовом коммите)

**`Shared.Docker` — публикация портов (нужна доработка):**

- `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs:138-139`: `public sealed record PortMap(int ContainerPort, int HostPort);` — нет `HostIp`, нельзя задать loopback и эфемерный порт.
- `DockerEngine.cs:94-106` (inspect): читает `NetworkSettings.Ports` → `PortBindingDto.HostPort`, `HostIp` (`:1420-1425`) объявлен, но игнорируется; `Ports` строится только из `(containerPort, hostPort)`.
- `DockerEngine.cs:1027-1033` (`BuildContainerBody`): `PortBindings` = `{ HostPort = p.HostPort.ToString(...) }`; `HostIp` не пишется; `HostPort=0` дал бы `"0"` (Docker не выделит эфемерный порт).
- `DockerEngine.cs:1005-1091` — остальной `ContainerSpec` (RestartPolicy/portal volumes/extrahosts/env/network) уже умеет нужное; новые поля в `ContainerSpec` не требуются.
- `DockerEngine.cs:1013`: `RestartPolicy` по умолчанию `unless-stopped`, но seed передаёт `"no"` (`SeedSpecBuilder.cs:143,164`); менять нельзя.
- `Shared.Docker` уже является зависимостью StartupPanel.Core (`DataCluster.StartupPanel.Core.csproj:8-9`); `IStartupDocker` (`Docker/IStartupDocker.cs:37-38`) отдаёт `DockerContainerInspect.Ports` и `InspectContainerAsync`, поэтому оркестратор сможет читать фактический порт без расширения фасада. Единственное изменение контракта `PortMap` — опциональное поле с значением по умолчанию, все существующие вызовы с двумя аргументами компилируются и ведут себя как раньше.

**`StartupPanel.Core` — TLS:**

- `Tls/TlsPackage.cs:7-15`: позиционная запись `TlsPackage(CaPem, ServerCertPem, ServerKeyPem, ClientCertPem, ClientKeyPem, CaKeyPem=null, PanelCertPem=null, PanelKeyPem=null)`; полей внутреннего клиентского серта нет.
- `Tls/TlsGenerator.cs:13-29`: `CaCn`, `ServerCn`, `ClientCn="seed"`, `CaKeyBits=4096`, `LeafKeyBits=2048`, `Days=3650`, `BootstrapCaCn`, `BootstrapDays=1`, `ServerSanDns` включает `etcd-seed`, `etcd-node-1..7`, `localhost`, `host.docker.internal` (`:23-29`); `Generate()` (`:31-89`) выпускает install CA, серверный серт CN `etcdnode` с SAN и IP `127.0.0.1` (`:58-62`), клиентский серт CN `seed`; `WithPanelCertificate` (`:135-165`) — самоподписанный серт панели; `GenerateBootstrap()` (`:95-130`) — временный CA и клиент CN `seed`/EKU clientAuth/1 день. Метода выпуска внутреннего клиента CN `etcdnode` нет.
- `Tls/BootstrapTlsPackage.cs:7-11`: `BootstrapCaCertPem`, `BootstrapCaKeyPem`, `BootstrapClientCertPem`, `BootstrapClientKeyPem` — есть.
- `StartupParametersStore.cs:10-13,59-89`: `Bootstrap`/`SetBootstrap`/`ClearBootstrap` в памяти; `Tls`/`SetTls`; `Program.cs` регистрирует store синглтоном (`DataCluster.StartupPanel.Api/Program.cs:23`).

**`StartupPanel.Core` — env seed, шаги, оркестратор:**

- `Docker/SeedSpecBuilder.cs:18-116`: `BuildEnv(StartupParameters parameters, Tls.TlsPackage tls)` — server TLS `ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA` (`:104-106`), `ETCDNODE_API_TLS_CLIENT_CA_KEY` (`:110`), adminpanel hash/cert/key (`:111-114`), все `ETCDNODE_*` дефолты; **нет** `ETCDNODE_BOOTSTRAP_CA_PEM`, `ETCDNODE_API_TLS_CLIENT_CERT/KEY`. `BuildSpec(parameters,tls,env)` (`:123-144`) и `BuildSpec(parameters,tls)` (`:147-165`) передают `Ports: []` и `RestartPolicy: "no"`.
- `State/StepIds.cs:3-44`: комментарий «12 шагов», `All` (`:21-25`) из 12 id; `EtcdPassword` отсутствует. `State/StartupRunState.cs:38-40,53-65`: комментарий «доска 12 шагов», шаги строятся из `StepIds.All`; отдельной логики под 13 шагов не требует.
- `Docker/StartupOrchestrator.cs`:
  - `:19-39` поля и конструктор: `_store`, `_state`, `_dockerFactory`, `_timeProvider`; фабрики бутстрап-клиента нет;
  - `:59-112` `RunAsync`: `_seedEnv=null`, `_store.ClearBootstrap()` (`:62-63`), шаги вызываются в `:70-83` без `etcd-password`; `finally` только сбрасывает `_running` (`:108-111`), `ClearBootstrap` в `finally` нет;
  - `:263-286` `TlsSettingsAsync`: проверяет `Password` (`:268-269`), `EtcdPassword` (`:270-271`), выбирает готовый/генерирует TLS, `DockerHostResolver` + `WithPanelCertificate`, `_store.SetTls`, `_store.SetBootstrap(TlsGenerator.GenerateBootstrap())` (`:283`), `_seedEnv = SeedSpecBuilder.BuildEnv(parameters, runtimeTls)` (`:284`), `MarkOk` (`:285`); внутренний серт не выпускается, `Bootstrap` не передаётся в `BuildEnv`;
  - `:288-313` `SeedCreateAsync`: ensure томов seed, `SeedSpecBuilder.BuildSpec(parameters,tls,env)`, `CreateContainerAsync`, `StartContainerAsync` (`:305-311`);
  - `:315-343` `EtcdInitAsync`/`ManagedNodesAsync`: ждут managed-контейнеры в сети через `RunningManagedAsync` (`:424-441`) с дедлайном `ThresholdsNodeBootSec`/поллингом `LoopsScanIntervalSec` (`:443-455`); `:345-370` `PanelReadyAsync`; `:372-401` `SeedExitAsync`/`SeedRemoveAsync`; `:403-422` `VerifyAsync`;
  - `:443-455` `WaitUntilAsync` использует `TimeProvider` только для дедлайна, `Task.Delay` — реальное время.
- `DataCluster.StartupPanel.Api/Program.cs:9-12,51` — комментарии «12 шагов»; реализация `/api/state` отдаёт `state.Snapshot()` (`:52-58`), `/api/start` (`:62-70`); DI (`:23-27`) новых зависимостей не требует, если оркестратор сам создаёт реальный клиент по умолчанию.
- `src/DataCluster.StartupPanel.Api/wwwroot/index.html:78-80` — текст «статусами 12 шагов»; таблица рисуется из `state.steps` (`:325-...`), поэтому 13-й шаг появится автоматически; UI-изменений, кроме комментария-текста, не требуется.
- `deploy/startup-panel/docker-compose.yml:15-27` — сервис `startup-panel`: порт `127.0.0.1:5080:8080`, volume docker.sock, logging; `extra_hosts` **отсутствует** (`restart` также отсутствует, как требует канон).

**Тесты StartupPanel (факт, база 131/0/0):**

- `FakeStartupDocker.cs:4-200`: фейк фасада. `StartContainerAsync` (`:121-162`) при старте `etcd-seed` сразу создаёт `etcd-node-1..N`, `adminpanel`, затем переводит seed в `exited` (`:142-159`); `InspectContainerAsync` (`:91-104`) возвращает `DockerContainerInspect` без `Ports`; свойства `CreateAdminpanelOnSeedStart` (`:24`), hooks (`:18-27`).
- `StartupOrchestratorTests.cs:12-22` `Build()` создаёт `new StartupOrchestrator(store, state, _ => docker, clock)`; `HappyPath_CompletesWithAllStepsOk` (`:47-64`) ждёт `HaveCount(12)` (`:55`); `HappyPath_GeneratesTlsIntoStore` (`:66-80`) и `AlreadyRunning`-тесты; `StepFailure_CleansEverything_AndFailsRun` (`:185-206`); `CleanupRepeat` (`:238-253`); `SecondStart_WhileRunning_IsRejected` (`:255-276`); `Theory` invalid N (`:278-289`). Всего 14 тест-кейсов.
- `PanelReadyTests.cs`: `Build()` (`:12-20`); `TlsSettings_FillsRuntimePackageAndSeedEnv` (`:110-131`) сравнивает env с `SeedSpecBuilder.BuildEnv(Valid(), store.Tls)` (`:129`); `PanelReady_WaitsForRunningHealthyPanel` (`:133-144`); `PanelReady_Timeout_FailsRun` (`:146-181`) и `PanelReady_RequiresExactName` (`:183-206`) используют `TestTimeProvider`; `AlreadyRunning_EmptyEtcdPassword_IsNotValidated` (`:88-108`). Всего 9 тестов.
- `BootstrapTlsTests.cs`: 5 тестов; после прогона проверяют `store.Bootstrap.Should().NotBeNull()` (`:34-38,59-61,115-119`), т.е. текущее поведение «остаётся до следующего старта»; `TlsMode.Import` (`:102-125`).
- `AdminPanelRepairTests.cs`: только ветви `already-running` (пароль/`tls-settings` не исполняются); 12 `[Fact]`; менять их для этапа 9 не требуется.
- `SeedEnvTests.cs`: 9 тестов; `Tls` (`:5`) — фейковые PEM без `InternalClient*`; `BuildEnv(Parameters, Tls)` (`:12` и др.); `Env_CarriesTlsPem` (`:65-73`); `Env_DoesNotContainPlainPassword` (`:83-91`); `Spec_HasNoHostPorts_HasSocketAndContourNetwork` (`:103-114`) ждёт `spec.Ports.Should().BeEmpty()`.
- `SeedSpecBuilderTests.cs`: 1 тест (`:11-18`), вызывает `BuildEnv(Parameters, Tls)`; `EtcdPasswordTests.cs`: 2 теста, `:17-23` создаёт `TlsPackage` без `InternalClient*`, вызывает `BuildEnv` в `:23-27`; `StepIdsTests.cs`: 2 теста, `All_MatchesTwelveStepCanon` (`:5-15`) ждёт 12 id; `TlsGeneratorTests.cs`: 14 `[Fact]` по `:8-204`, включая 4 бутстрап-теста, помощники `Validates`/`ReadCert` (`:206-227`).
- `StartupPanelApiTests.cs`: 3 теста; `/api/state` не проверяет число шагов; изменений не требует.
- `DataCluster.StartupPanel.Core/DataCluster.StartupPanel.Core.csproj:1-12` — `InternalsVisibleTo` для тестового проекта нет.

**Канон/документация этапов 1–8:**

- `stage-8/plan.md:1728-1774` §9 «Передача этапам 9–13» перечисляет, что этап 9 потребляет из этапа 8: `EtcdPassword`, `Bootstrap` (`BootstrapCaCertPem`, `BootstrapCaKeyPem`, `BootstrapClientCertPem`, `BootstrapClientKeyPem`), `GenerateBootstrap()` уже вызывается в `tls-settings`; в задачу этапа 9 входят: публикация API seed на loopback, 13-й шаг, env `ETCDNODE_BOOTSTRAP_CA_PEM`, серверный TLS-материал seed, `extra_hosts`, бутстрап-клиент.
- `stage-8/review.md:9-11,30-34` — вердикт «принимается», исторические счётчики этапа 8 до мержа этапа 10: юнит-серии 126/511/70/82/28/96/131, интеграция EtcdNode 93/0/0; актуальные ожидания гейтов этапа 9 на HEAD после этапа 10 — §3.4/§6 (AdminPanel unit 122, AdminPanel integration 9); полный приёмочный прогон панели не выполнялся и по решению пользователя 2026-12-24 выполняется после этапа 9 в одном треке 8→9.
- `stage-8/review.md:25` — риск 6 Stage 8: бутстрап-материал остаётся в памяти панели после прогона до следующего старта; момент очистки — этап 9.
- `spec.md:167-175` §3.6, `:373-380` §6.3, `:426-428` §7 этап 9 — целевые требования.

### 2.3. Что переделывается/добавляется (сводно)

| Область | Сейчас (база чтения `ffff77d`; StartupPanel/Shared.Docker этапом 10 не менялись) | После этапа 9 |
|---|---|---|
| `PortMap`/`DockerEngine` | `PortMap(ContainerPort, HostPort)`, только `HostPort`, inspect без `HostIp` | `PortMap(ContainerPort, HostPort, HostIp = null)`; `HostPort=0` → `HostPort=""`; `HostIp` в `PortBindings`; inspect читает/нормализует `HostIp` |
| `TlsPackage` | 8 полей, нет внутреннего клиента CN etcdnode | + `InternalClientCertPem`, `InternalClientKeyPem` (runtime-only, в ZIP не попадают) |
| `TlsGenerator` | Generate/Bootstrap/WithPanelCertificate | + `InternalClientCn` и `WithInternalClient(tls)` (CN etcdnode, EKU clientAuth, RSA 2048, подпись CA из `CaKeyPem`) |
| `SeedSpecBuilder.BuildEnv` | 2 аргумента, без bootstrap CA/internal client | 3 аргумента `(parameters, tls, bootstrap)`; +3 env-ключа; существующие серверные TLS/env сохранены; секретов нет |
| `SeedSpecBuilder.BuildSpec` | `Ports: []` | `Ports: [PortMap(8080, 0, "127.0.0.1")]` в обеих перегрузках; `RestartPolicy: "no"` сохранён |
| `StartupOrchestrator` | 12 шагов; `TlsSettingsAsync` без internal client и bootstrap в env; нет клиента/шага; bootstrap не очищается в `finally` | 13 шагов; internal client + bootstrap в env; шаг `etcd-password` (inspect→loopback dynamic port→mTLS POST→200/отказ/retry); `ClearBootstrap()` в `finally`; фабрика бутстрап-клиента с реальным default |
| `StepIds`/`StartupRunState`/UI/Program comments | 12 шагов | 13 шагов, добавлен `etcd-password` |
| `Bootstrap/*` (Core) | нет | `IBootstrapPasswordClient`, `BootstrapPasswordResult/Status`, `EtcdBootstrapClient` |
| `deploy/startup-panel/docker-compose.yml` | нет `extra_hosts` | `extra_hosts: ["host.docker.internal:host-gateway"]`; остальное без изменений |
| тесты | 131 StartupPanel / 82 Shared.Docker | 154 StartupPanel / 85 Shared.Docker (см. §3.4) |

## 3. Контрактные решения плана

### 3.1. Публикация loopback и динамический порт

- `PortMap` получает третий опциональный позиционный параметр `string? HostIp = null`. Семантика:
  - `HostIp == null` — прежнее поведение: поле `HostIp` в `PortBindings` не пишется (Docker выбирает адрес по умолчанию); все существующие вызовы `new PortMap(c, h)` и `BuildContainerBody` для них дают прежнее тело (существующий тест `DockerEngineTests.CreateContainer_SendsEnvPortsVolumeInBody` остаётся зелёным без изменений).
  - `HostIp != null` — в `PortBindings` пишется `HostIp = p.HostIp` (точная строка; `127.0.0.1` — только loopback).
  - `HostPort > 0` — фиксированный порт (`HostPort` строкой, как раньше); `HostPort == 0` — эфемерный порт: в `PortBindings` пишется `HostPort = ""`, Docker сам выделяет свободный порт на хосте в заданном `HostIp`; отрицательный `HostPort` контрактом не предусмотрен (seed его не использует).
  - Inspect (`InspectContainerAsync`) читает `NetworkSettings.Ports` как раньше; для каждого tcp-биндинга `HostIp` нормализуется: `null`, пустая строка, `0.0.0.0`, `::` → `null`; `127.0.0.1`/`::1`/иное непустое значение сохраняется строкой. `PortMap` в `DockerContainerInspect.Ports` теперь несёт `HostIp` для loopback-публикаций; старые потребители, сравнивающие `PortMap` с двумя аргументами, видят `HostIp=null` для wildcard-публикаций (нормализация сохраняет их равенство). `HostPort` не парсится (пустой/нечисловой биндинг пропускается, как сейчас).
- `SeedSpecBuilder`:
  - `public const int ApiContainerPort = 8080; public const string BootstrapHostIp = "127.0.0.1";`
  - обе перегрузки `BuildSpec` возвращают `Ports = [new PortMap(ApiContainerPort, HostPort: 0, HostIp: BootstrapHostIp)]` — единственная публикация seed; `Network`/`Binds`/тома/`RestartPolicy: "no"` без изменений; у `adminpanel` остаётся своя публикация из `AdminPanelSpecBuilder` (`8080→7080`, см. `arch/etcdnode/00-etcd-contract.md` §6.1), managed-узлы публикаций не имеют.
- `StartupOrchestrator.EtcdPasswordAsync` получает фактический порт только из docker-факта `InspectContainerAsync("etcd-seed").Ports`: среди элементов с `ContainerPort == 8080` не должно быть ни одного с `HostIp != "127.0.0.1"` (иначе немедленный `Failed` без вызова API); при `mappings.Count > 1` (более одной привязки 8080, в т.ч. несколько loopback) — немедленный `Failed` (`ApplicationException("публикация API seed не единственная loopback-привязка")`) без вызова API; при `mappings.Count == 1` это должна быть привязка с `HostIp == "127.0.0.1"` и `HostPort > 0`; пока привязки нет (`Count == 0`) или порт ещё `<= 0` — повтор в дедлайне (inspect может не успеть сразу после start; это не считается сетевой ошибкой API).
- URL API seed из контейнера панели: `https://host.docker.internal:<HostPort>/api/etcd/password` (константа `EtcdBootstrapClient`/оркестратора `ExpectedHost = "host.docker.internal"`; в compose панели имя резолвится на host-gateway). Внутри сети контура seed по-прежнему доступен как `https://etcd-seed:8080`; панель в эту сеть не входит и ходит только по опубликованному loopback-порту через хост-шлюз.
- Снятие публикации — только штатным self-stop seed (`SeedExitAsync` ждёт `exited`; docker перестаёт транслировать порт; `SeedRemoveAsync` затем удаляет контейнер и временные тома). Отдельной операции снятия порта/реконфигурации контейнера нет. Времени жизни публикации достаточно на весь сид-процесс (бутстрап auth, записи, доводка managed, передача лидерства, самовывод).

### 3.2. Временный CA, внутренний клиентский серт CN `etcdnode`, серверный TLS

- Временный CA и бутстрап-клиентский серт CN `seed` — из этапа 8 (`TlsGenerator.GenerateBootstrap()`, `BootstrapTlsPackage`); этап 9 их не перегенерирует в другом месте и в ZIP не добавляет.
- **Внутренний клиентский серт CN `etcdnode`** нужен seed'у как будущему лидеру (после `BOOTSTRAP_WRITE` и переключения доверия на CA контура он вызывает `POST /api/etcd/password` managed-узлов с CN `etcdnode`; `EtcdNodeNeighborClient` строит клиент из `options.Api.Tls` старта — env-фоллбека, поэтому серт должен прийти в env seed'а). Панель выпускает его из install-CA и его `CaKeyPem` на КАЖДОМ `tls-settings` (в `Generate` и в `Import` — в импортированном архиве `ca.key` обязателен, `StartupZipCodec.cs:96-99`):
  - `TlsGenerator.InternalClientCn = "etcdnode"`; метод `TlsGenerator.WithInternalClient(TlsPackage tls)`:
    - требует `tls.CaKeyPem` (иначе `ApplicationException` с фиксированным текстом без PEM);
    - парсит CA-серт из `tls.CaPem` и ключ из `tls.CaKeyPem` (`X509Certificate2.CreateFromPem`, `RSA.ImportFromPem`), генерирует RSA 2048 (`LeafKeyBits`), SHA-256/PKCS#1; subject `CN=etcdnode`; `BasicConstraints(false, false, 0, critical:true)`; `KeyUsage DigitalSignature|KeyEncipherment critical`; EKU OID `1.3.6.1.5.5.7.3.2` (`clientAuth`, non-critical); SAN нет; подпись `X509SignatureGenerator.CreateForRSA(caRsa, Pkcs1)` от `SubjectName` CA; серийный номер `GenerateSerial()`; `notBefore = UtcNow.AddDays(-1)`, `notAfter = UtcNow.AddDays(Days)` (срок 3650 дней, как у install-клиента);
    - возвращает `tls with { InternalClientCertPem = certPem, InternalClientKeyPem = keyPem }` — остальные поля (CA, сервер, client CN seed, CA key, panel cert/key) сохраняются без изменений; каждое обращение даёт новую пару ключ/серийный номер;
  - `TlsPackage` — два новых опциональных поля в конце позиционной записи: `string? InternalClientCertPem = null, string? InternalClientKeyPem = null`; в ZIP не сериализуются (`StartupZipCodec` пишет/читает только шесть `tls/*` и не трогает новые поля; после импорта они `null` до `tls-settings`).
- `TlsSettingsAsync`: `var runtimeTls = TlsGenerator.WithPanelCertificate(tls, host, parameters.Network); runtimeTls = TlsGenerator.WithInternalClient(runtimeTls); var bootstrap = TlsGenerator.GenerateBootstrap(); _store.SetTls(runtimeTls); _store.SetBootstrap(bootstrap); _seedEnv = SeedSpecBuilder.BuildEnv(parameters, runtimeTls, bootstrap);`. При ошибке `WithInternalClient`/`BuildEnv` до `MarkOk` прогон падает на шаге `tls-settings` и зачищается штатно.
- Env seed (канон `arch/etcdnode/01-agent.md` §3, `09-api-sections.md` §4; имена уже читаются `Options.cs:187-196`):
  - `ETCDNODE_API_TLS_CERT` = `runtimeTls.ServerCertPem`, `ETCDNODE_API_TLS_KEY` = `runtimeTls.ServerKeyPem`, `ETCDNODE_API_TLS_CLIENT_CA` = `runtimeTls.CaPem` — существующие строки `SeedSpecBuilder.cs:104-106`; SAN серверного серта из `TlsGenerator.Generate()`/импортированного пакета содержит `host.docker.internal` и `127.0.0.1` (`TlsGenerator.cs:23-29,58-62`) — на этом серте seed поднимает API (`arch/etcdnode/01-agent.md` §4);
  - `ETCDNODE_BOOTSTRAP_CA_PEM` = `bootstrap.BootstrapCaCertPem` (публичная часть временного CA; seed по ней проверяет клиентский серт панели до переключения доверия, `TlsEndpoints.cs:66-71`, `ApiTrustSlot.cs`);
  - `ETCDNODE_API_TLS_CLIENT_CERT` = `runtimeTls.InternalClientCertPem`, `ETCDNODE_API_TLS_CLIENT_KEY` = `runtimeTls.InternalClientKeyPem` (CN `etcdnode`, подписан CA контура; нужен seed'у для вызовов managed-узлов после переключения доверия; `EtcdNodeNeighborClient` не перечитывает etcd-ключ клиента);
  - существующие `ETCDNODE_API_TLS_CLIENT_CA_KEY`, `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH`, `ETCDNODE_ADMINPANEL__TLS__CERT/KEY`, `ETCDNODE_NODES`, дефолты — без изменений;
  - **не передаются:** `EtcdPassword`/`ETCD_PASSWORD`/`ETCDNODE_ETCD_PASSWORD` (пароль только HTTP-телом), `BootstrapCaKeyPem` (приватный ключ временного CA остаётся только у панели), `BootstrapClientCertPem`/`BootstrapClientKeyPem` (клиентский серт панели CN `seed` остаётся только у панели; у seed в env — отдельный внутренний клиент CN `etcdnode`), `PanelKeyPem`/`PanelCertPem` — панельный HTTPS-серт в env seed не входит (его нет в текущем `BuildEnv`; не добавлять).
- Серверная проверка клиента seed'ом: seed доверяет временному CA (проверяет цепочку CN `seed` панели) и принимает только `POST /api/etcd/password` (`EtcdNodeApiAuthMiddleware.cs:89-106`); после `BOOTSTRAP_WRITE` переключает доверие на CA контура (`EtcdAuthProcess`/`onTrustSwitch`, `Program.cs:161-165`). Панель же проверяет серверный серт seed по CA контура — клиентский и серверный CA в mTLS разные, это нормальная асимметрия.

### 3.3. Бутстрап-клиент и шаг `etcd-password`

**Типы (Core, namespace `DataCluster.StartupPanel.Core.Bootstrap`):**

```csharp
public enum BootstrapPasswordStatus
{
    Accepted,
    Rejected,
    Unreachable,
}

public sealed record BootstrapPasswordResult(
    BootstrapPasswordStatus Status, int? HttpStatus = null, string? Error = null)
{
    public static BootstrapPasswordResult Success() => new(BootstrapPasswordStatus.Accepted);
    public static BootstrapPasswordResult HttpRejected(int status) => new(BootstrapPasswordStatus.Rejected, status);
    public static BootstrapPasswordResult NetworkFailure(string error) =>
        new(BootstrapPasswordStatus.Unreachable, Error: error);
}

public interface IBootstrapPasswordClient : IDisposable
{
    Task<BootstrapPasswordResult> PostPasswordAsync(Uri endpoint, string password, CancellationToken ct);
}
```

- `EtcdBootstrapClient` (Core, тот же namespace):
  - боевой конструктор `EtcdBootstrapClient(TlsPackage contourTls, BootstrapTlsPackage bootstrap)`: загружает клиентский серт из `bootstrap.BootstrapClientCertPem`/`BootstrapClientKeyPem` (`X509Certificate2.CreateFromPem`), CA контура из `contourTls.CaPem`; создаёт `SocketsHttpHandler` с `SslOptions.ClientCertificates = [clientCert]` и `SslOptions.RemoteCertificateValidationCallback = ValidateRemote`; `HttpClient(handler)`; `Timeout = TimeSpan.FromSeconds(StartupDefaults.ThresholdsNodeBootSec)` (новых числовых бюджетов нет — существующий `nodeBootSec` = 100 с);
  - проверка сервера (`ValidateRemote`): если `SslPolicyErrors.RemoteCertificateNameMismatch` установлен — `false` (имя проверяется по SAN `host.docker.internal`); затем `ValidateServerCertificate(X509Certificate2 cert, X509Certificate2 trustedCa)`: `X509Chain` с `TrustMode = X509ChainTrustMode.CustomRootTrust`, `CustomTrustStore = { trustedCa }`, `RevocationMode = X509RevocationMode.NoCheck`; доверие ТОЛЬКО CA контура; bootstrap CA/системные корни не принимаются; при null/не-X509Certificate2 — `false`;
  - `PostPasswordAsync`: `using var content = new StringContent(JsonSerializer.Serialize(new { password }), Encoding.UTF8, "application/json"); using var response = await _http.PostAsync(endpoint, content, ct);` (метод POST, URI — переданный endpoint); код `200` → `Success()`; любой иной код (400/409/401/403/404/500/503…) → `HttpRejected((int)response.StatusCode)`; тело ответа НЕ читается/не логируется; `OperationCanceledException` при `!ct.IsCancellationRequested` (таймаут HttpClient) → `NetworkFailure("timeout")`; `HttpRequestException`/`AuthenticationException`/`IOException` → `NetworkFailure` с сообщением без пароля и без PEM (исключение не пробрасывается); внешняя отмена `ct` пробрасывается; `Dispose` освобождает `_http`, `_clientCert`, `_trustedCa`;
  - для тестов: `internal EtcdBootstrapClient(HttpMessageHandler handler)` (перехват без TLS), `internal X509Certificate2? ClientCertificate`, `internal X509Certificate2? TrustedCa`, `internal static bool ValidateServerCertificate(X509Certificate2 certificate, X509Certificate2 trustedCa)`; в `DataCluster.StartupPanel.Core.csproj` добавить `<InternalsVisibleTo Include="DataCluster.StartupPanel.UnitTests"/>`.
- `StartupOrchestrator`:
  - пятый необязательный параметр конструктора `Func<TlsPackage, BootstrapTlsPackage, IBootstrapPasswordClient>? bootstrapClientFactory = null` (после `TimeProvider? timeProvider = null`); default — `(tls, bootstrap) => new EtcdBootstrapClient(tls, bootstrap)`; существующие вызовы с 3–4 аргументами компилируются; production `Program.cs` DI/регистрация не меняются (оркестратор синглтон, фабрика создаёт клиент на шаг);
  - `RunAsync`: после `await SeedCreateAsync(docker, parameters);` вызывать `await EtcdPasswordAsync(docker, parameters);` перед `EtcdInitAsync(docker)`; в `finally` ДО сброса `_running` вызывать `_store.ClearBootstrap();` (успех/ошибка/`PanelRepairFailed` — материал не переживает прогон; в начале прогона очистка уже есть `:63`);
  - `EtcdPasswordAsync` (текст шага): `const string step = StepIds.EtcdPassword; _currentStep = step; _state.MarkRunning(step);` до цикла один раз объявить `var deadline = _timeProvider.GetUtcNow().AddSeconds(StartupDefaults.ThresholdsNodeBootSec); var poll = TimeSpan.FromSeconds(StartupDefaults.LoopsScanIntervalSec); string? lastError = null;`; затем цикл:
    1. `inspect = await docker.InspectContainerAsync(SeedSpecBuilder.SeedName, CancellationToken.None)`; если `!inspect.IsSuccess`: `DockerHttpException 404` → немедленно `ApplicationException("seed-контейнер отсутствует до приёма пароля etcd")`; иначе `lastError = inspect.Error?.Message` (без секретов) и идти к проверке дедлайна;
    2. `inspect.Value.Running != true` → немедленно `ApplicationException("seed-контейнер остановился до приёма пароля etcd")`;
    3. `mappings = inspect.Value.Ports.Where(p => p.ContainerPort == SeedSpecBuilder.ApiContainerPort).ToList()`; если есть `p.HostIp != SeedSpecBuilder.BootstrapHostIp` → немедленно `ApplicationException("публикация API seed не ограничена host loopback 127.0.0.1")`; если `mappings.Count > 1` → немедленно `ApplicationException("публикация API seed не единственная loopback-привязка")`; `mapping = mappings.SingleOrDefault()`; если `mapping is null || mapping.HostPort <= 0` → `lastError = "порт API seed на 127.0.0.1 не опубликован"` и к дедлайну;
    4. получить `tls = _store.Tls`, `bootstrap = _store.Bootstrap`; null → `ApplicationException("TLS или бутстрап-материал прогона отсутствует")` (без PEM);
    5. `var endpoint = new Uri($"https://host.docker.internal:{mapping.HostPort}/api/etcd/password");` вычислить `var remaining = deadline - _timeProvider.GetUtcNow();` (если `remaining <= TimeSpan.Zero` — сразу ветка дедлайна); `using var client = _bootstrapClients(tls, bootstrap); using var attemptCts = new CancellationTokenSource(remaining);` вызвать `BootstrapPasswordResult result; try { result = await client.PostPasswordAsync(endpoint, parameters.EtcdPassword, attemptCts.Token); } catch (OperationCanceledException) when (attemptCts.IsCancellationRequested) { result = BootstrapPasswordResult.NetworkFailure("timeout"); }` (отмена по собственному бюджету попытки — `Unreachable`/timeout; внешней отмены у фонового прогона нет; если `client` пробросил отмену по внешнему токену, она не глотается — в оркестраторе токен только `attemptCts`);
       - `Accepted` → `_state.MarkOk(step, "пароль etcd принят seed"); return;`
       - `Rejected` → немедленно `throw new ApplicationException($"seed отклонил пароль etcd: HTTP {result.HttpStatus}")` (400/409/иной не-200; тело не читается; пароль не в тексте);
       - `Unreachable` → `lastError = result.Error ?? "сетевая ошибка"`, к дедлайну;
    6. дедлайн (проверка без переобъявления `deadline`/`poll`/`lastError`): если `_timeProvider.GetUtcNow() >= deadline` → `throw new ApplicationException($"seed не принял пароль etcd за {StartupDefaults.ThresholdsNodeBootSec} с: {lastError}")`; иначе `await Task.Delay(poll, CancellationToken.None);` и повтор.
    - Никаких логирований `parameters.EtcdPassword`, PEM, тела ответа; `detail` фиксированный/содержит только длительность, код HTTP или безопасный `lastError` клиента.
  - `EtcdInitAsync` и далее без изменений: 200 от API означает лишь приём пароля в память seed (`PasswordHandler.cs:87-108`); фактический bootstrap/auth подтверждаются docker-фактами следующих шагов (первый managed-контейнер и т.д.).
- `StepIds`: `public const string EtcdPassword = "etcd-password";`; `All` = `[DockerCheck, AlreadyRunning, CleanupRepeat, Network, TlsSettings, SeedCreate, EtcdPassword, EtcdInit, ManagedNodes, PanelReady, SeedExit, SeedRemove, Verify]`; `Title(EtcdPassword) => "Передача пароля etcd"`; XML-комментарии 12→13 в `StepIds.cs`, `StartupRunState.cs`, `StartupOrchestrator.cs`, `Program.cs`, `index.html`.
- `deploy/startup-panel/docker-compose.yml`: в сервис `startup-panel` добавить
  ```yaml
      extra_hosts:
        - "host.docker.internal:host-gateway"
  ```
  Больше ничего в compose не менять (порт, volume, logging, отсутствие restart/сети ДЦ уже соответствуют канону).

### 3.4. Счётчики тестов по шагам

| Шаг | Shared.Docker.UnitTests | StartupPanel.UnitTests | Изменение StartupPanel |
|---|---:|---:|---|
| База (этап 8, `ffff77d`; StartupPanel/Shared.Docker этапом 10 не менялись) | 82 | 131 | — |
| Задача 0 (канон) | 82 | 131 | 0 |
| Задача 1 (`Shared.Docker` PortMap) | 85 | 131 | 0 |
| Задача 2 (внутренний клиент, env seed, порт seed) | 85 | 137 | +6: `TlsGeneratorTests` +4, `SeedEnvTests` +2 |
| Задача 3 (клиент, 13 шагов, оркестратор) | 85 | 154 | +17: `EtcdBootstrapClientTests` +9, `StartupOrchestratorTests` +7, `BootstrapTlsTests` +1 |
| Задача 4 (гейты/приёмка) | 85 | 154 | 0 |

Остальные юнит-серии на объединённом HEAD (после мержа этапа 10) не меняются этапом 9: Shared.Etcd 126, EtcdNode 511, Shared.Core 70, Shared.Metrics 28, AdminPanel **122**. Интеграционные серии: EtcdNode 93, AdminPanel **9** (без изменений этапом 9; регрессия на объединённом Release после этапа 10). Все ожидания — `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` и `EXIT=0`.

## 4. Карта «спека → задачи»

| Пункт спеки / канона | Требование | Задачи этапа 9 | Вне этапа 9 |
|---|---|---|---|
| §3.3 п.2 (временный CA, серверный TLS seed) | Панель генерирует временный mTLS-сертификат, передаёт seed через env публичную часть временного CA и серверный TLS-материал | 0 (канон: внутренний клиент CN etcdnode, очистка), 2 (выпуск внутреннего клиента, `ETCDNODE_BOOTSTRAP_CA_PEM`, серверный TLS/CLIENT_CA/CLIENT_CA_KEY сохранены, `BuildEnv`), 3 (env попадает в контейнер seed, bootstrap CA используется клиентом/seed) | генерация временного CA/бутстрап-серта CN seed — этап 8 (принят); приём seed'ом — этапы 3–7 (приняты); живые E2E покрытия §6.2 — этап 13 |
| §3.3 п.3 (вызов `POST /api/etcd/password` по mTLS временного CA) | Панель вызывает seed после старта; передаёт пароль оператора | 0 (канон: URL, доверие, retry/коды), 3 (клиент mTLS + шаг `etcd-password` + оркестратор), 4 (живой вызов на seed) | приём/включение auth/создание root — этапы 3 (приняты), проверка живого приёма на seed — задача 4/этап 13 |
| §3.3 п.4–5 (seed → auth → ключи → узлы → раздача пароля) | После 200 seed дорабатывает состав; панель ждёт docker-факты | 3 (шаг после `etcd-password`, `EtcdInit`/`ManagedNodes` без изменений), 4 (живой прогон до `Completed`) | логика seed/лидера — EtcdNode (принята) |
| §3.4 повторный запуск/повторный старт | Панель при `already-running` не передаёт пароль; полный перезапуск — новый seed и новый вызов | 3 (ветка `already-running` не затронута; `ClearBootstrap` в начале/`finally`; API не вызывается), 4 (повторный старт) | полная остановка/пересоздание managed-томов — существующий старт/канон; проверка — этап 13 |
| §3.6 (host loopback публикация на бутстрап, снятие после) | API seed публикуется только `127.0.0.1:<динамический порт>:8080`, панель идёт через хост-шлюз; после бутстрапа публикация снята | 0 (канон: loopback/dynamic/снятие), 1 (`Shared.Docker`: `HostIp`, ephemeral `HostPort`, inspect), 2 (`SeedSpecBuilder`: единственный port mapping), 3 (оркестратор читает фактический порт, проверяет loopback; `SeedExit` снимает остановкой), 4 (живой inspect + отсутствие после) | — |
| §4.2 mTLS/CN | Временный CA/CN `seed` — только `POST /api/etcd/password` до auth; после — CA контура/CN `etcdnode`; панель только mTLS | 0 (канон: клиент проверяет сервер по CA контура, внутренний CN etcdnode), 2 (внутренний клиент CN etcdnode), 3 (бутстрап-клиент CN seed; env seed), 4 (живой mTLS) | приём/проверка CN/секций — EtcdNode этапы 3–7 (приняты), живые тесты секций — этапы 12–13 |
| §6.2 «Бутстрап пароля» | seed принимает пароль по временному CA, включает auth, создаёт root, раздаёт managed; после — CA контура | 0, 2, 3, 4 (живой прогон: шаг `etcd-password`, auth-enabled проверка, состав managed) | seed-логика — EtcdNode этап 3; полные интеграционные покрытия — этап 13 |
| §6.2 «Панель» | Панель не ходит в etcd; все данные через API; входные точки из декларации | — | AdminPanel — этапы 10–11; стартовая панель использует только docker-факты + единственный вызов `POST /api/etcd/password` (этап 9) |
| §6.3 (приёмка) | Юнит-серии EtcdNode и панелей; `E2ePrepare` три образа → интеграционные серии; приёмка панели: compose → старт с паролем → проверки → повторный старт → export → stop → зачистка | 4 (Release, юнит-серии 85/154 и прочие, `E2ePrepare`, интеграции 93/9, полный приёмочный прогон, телеметрия/зачистка) | финальная приёмка всей задачи — этап 13; здесь полный прогон трека 8→9 по решению пользователя 2026-12-24 |
| §7 «Этап 9» | Публикация API seed на host loopback; вызов `POST /api/etcd/password`; env seed (временный CA, серверный TLS) | 0–4 (весь объём) | — |
| §7 «Этапы 10–13» | AdminPanel, discovery, харнесс, интеграция/приёмка | — | этапы 10–13 |
| §1.3 «Вне объёма» | s3worker/pg, `/settings/**` из UI, утилизация, сужение префиксов, восстановление из бэкапа | — | roadmap `t04`–`t06`, `feat-s3worker`, будущие задачи |

## 5. Задачи

Порядок и параллельность:

- **Задача 0** — первой, последовательно (канон до кода, spec-first).
- **Задача 1** — после задачи 0: `Shared.Docker` — `HostIp` и эфемерный `HostPort` в `PortMap`, разбор inspect, тесты. Не зависит от StartupPanel; может выполняться параллельно с задачей 2 только после задачи 0, но обе задачи меняют разные файлы; на исполнение допускается не более двух задач одновременно. Для простоты и из-за общего гейта задача 1 идёт первой, затем задача 2, затем 3: задача 2 использует новый `PortMap(8080, 0, "127.0.0.1")` из задачи 1.
- **Задача 2** — после задачи 1: runtime-выпуск внутреннего клиентского серта CN `etcdnode`, env seed (bootstrap CA + internal client + сохранение серверного TLS), публикация seed в `BuildSpec`, обновление существующих тестов env/TLS; оркестратор только получает новые поля и передаёт `bootstrap` в `BuildEnv` (13-го шага и клиента ещё нет).
- **Задача 3** — после задачи 2: бутстрап-клиент, 13-й шаг `etcd-password`, inspect/loopback/dynamic port, retry/коды, очистка bootstrap в `finally`, compose `extra_hosts`, обновление фейков/всех тестов оркестратора, новые тесты клиента/шага.
- **Задача 4** — после задачи 3: сквозные сверки, гейты §6, полный приёмочный прогон панели, телеметрия/зачистка, отчёт исполнителя.
- Задачи 1→2→3→4 — последовательны (общий гейт и зависимости по типам; задача 3 опирается на `PortMap.HostIp` из задачи 1 и env/TLS из задачи 2). Параллелить задачи кода не требуется; тяжёлые прогоны — только по очереди. Строки указаны на базе чтения `ffff77d` (StartupPanel/EtcdNode/Shared.Docker не затронуты мержем этапа 10); рабочая база diff-гейтов — `9efb693`; для изменяемых файлов после предыдущих задач — текстовые якоря, номера строк не считать неизменными. Каждая задача исполняется своим субагентом; коммиты делает лид (в задании исполнителю — не коммитить); правки после ревью — точечные, тем же субагентом, что писал план/код (TASKS.md §6–§7).

### Задача 0 — канон StartupPanel: политика шага `etcd-password`, внутренний клиент CN `etcdnode`, очистка bootstrap (первой)

**Цель:** до кода снять неоднозначности канона, выявленные в §2.1 (пробелы 1–5): точный URL/политика повторов и коды шага 7, проверка серверного серта бутстрап-клиентом, runtime-выпуск внутреннего клиентского серта CN `etcdnode` из CA контура, момент очистки бутстрап-материала панели, механизм динамического loopback-порта.

**Файлы (единственные изменяемые в задаче):**
- Modify: `arch/startup-panel/03-startup-process.md` (§3 таблица шагов строки 40–41, абзац публикации строки 49–56, детализация `tls-settings` строки 58–72);
- Modify: `arch/startup-panel/04-tls-zip.md` (§1 таблица строки 13–21, абзац полей `Bootstrap*`/`TlsPackage` строки 34–42).

**Не менять:** `arch/startup-panel/01-module.md`, `02-api.md`, `05-deployment.md`, `README.md` (уже соответствуют целевому состоянию этапа 9; `05-deployment.md` уже содержит `extra_hosts`), `arch/etcdnode/**`, `arch/adminpanel/**`, спеку/черновик, планы/отчёты этапов 1–8, любой код `src/**`, `deploy/**`, `docker/**`.

**Точный состав изменений:**

1. В `arch/startup-panel/03-startup-process.md` строку 40 (шаг 6 `seed-create`) дополнить в скобках после «ПУБЛИКАЦИЯ API только на host loopback `127.0.0.1:<host-port>:8080`, host-port — динамический свободный; иных host-портов нет»:
   «(хост-порт выделяет docker эфемерной привязкой `HostIp=127.0.0.1`, `HostPort=""`; фактический порт панель читает из inspect `NetworkSettings.Ports["8080/tcp"]`; привязка 8080 вне `127.0.0.1` — `Failed` шага `etcd-password` без вызова API; отсутствие loopback-привязки — повтор inspect в шаге `etcd-password` до дедлайна, затем `Failed`)».
2. Строку 41 (шаг 7 `etcd-password`) заменить на:
   ```
   | 7 | `etcd-password` | вызов `POST /api/etcd/password` к API seed по `https://host.docker.internal:<host-port>/api/etcd/password` через хост-шлюз ([05-deployment.md](05-deployment.md) §2) с бутстрап-клиентским сертом CN `seed`, подписанным временным CA (клиентская сторона mTLS; правила приёма — [../etcdnode/09-api-sections.md](../etcdnode/09-api-sections.md) §4); серверный серт seed проверяется бутстрап-клиентом по CA контура из install-пакета (не по временному CA, системное доверие не используется), имя — `host.docker.internal`; тело и коды — [../etcdnode/07-api.md](../etcdnode/07-api.md) §2; повторный вызов при том же прогоне не требуется: 200 идемпотентен ([../etcdnode/10-etcd-auth.md](../etcdnode/10-etcd-auth.md) §5); дедлайн `nodeBootSec`, опрос `scanIntervalSec`: 200 → `Ok`; 400/409 и любой иной не-200 HTTP-ответ → `Failed` сразу; сетевые/TLS-ошибки без HTTP-ответа и отсутствие фактической loopback-привязки порта в inspect — повтор до дедлайна, исчерпание → `Failed`; `detail` БЕЗ пароля и PEM |
   ```
3. После абзаца публикации (строки 49–56) добавить абзац:
   «Временный бутстрап-материал панели (`BootstrapTlsPackage`: временный CA, его закрытый ключ, бутстрап-клиентский серт/ключ CN `seed`) очищается из памяти панели по завершении прогона — и при успехе, и при ошибке (`ClearBootstrap` в завершении `RunAsync`); seed получает в env только публичную часть временного CA и держит её в памяти до своей остановки. При `already-running` шаг `etcd-password`, как и `tls-settings`, не исполняется; API seed не вызывается.»
4. В детализации `tls-settings` (строки 58–72) после слов о серверном TLS-материале добавить:
   «Внутренний клиентский серт CN `etcdnode` (EKU `clientAuth`, подписан CA контура) выпускается панелью из `CaKeyPem` на КАЖДОМ `tls-settings` (включая режим `Import`) и передаётся seed'у в env `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY`; в ZIP он не входит ([04-tls-zip.md](04-tls-zip.md) §1). Серверный TLS-материал (`ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA`) и `ETCDNODE_API_TLS_CLIENT_CA_KEY` остаются в env seed'а; `ETCDNODE_BOOTSTRAP_CA_PEM` — публичная часть временного CA. Приватный ключ временного CA (`BootstrapCaKeyPem`) и бутстрап-клиентский серт/ключ панели CN `seed` в env seed'а не передаются.»
5. В `arch/startup-panel/04-tls-zip.md` добавить новую строку последней в таблицу §1 — после строки 21 (бутстрап-клиентский серт), перед пустой строкой 22 / разделом «Хост для серта панели»:
   ```
   | внутренний клиентский серт etcdnode (runtime, env seed) | подписывается install CA из `CaKeyPem`; CN `etcdnode`, EKU `clientAuth`, SAN нет, RSA 2048, срок 3650 дней; генерируется КАЖДЫМ стартом нового контура (включая `Import`), хранится только в памяти панели (runtime-пакет), в ZIP не входит; передаётся seed в env `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY` |
   ```
6. После абзаца строк 38–42 про поля `BootstrapCaCertPem`/`BootstrapCaKeyPem`/`BootstrapClientCertPem`/`BootstrapClientKeyPem` добавить:
   «Runtime-поля `TlsPackage` `InternalClientCertPem`/`InternalClientKeyPem` (внутренний клиент CN `etcdnode`, подписан install CA) заполняются на `tls-settings` методом `WithInternalClient`; в ZIP не сериализуются (в архиве по-прежнему ровно `settings.json` + 6 файлов `tls/*`). Временный бутстрап-материал панели очищается по завершении прогона (успех или ошибка); в env seed передаются только `BootstrapCaCertPem`, серверный TLS install-пакета и внутренний клиент CN `etcdnode`; `BootstrapCaKeyPem`, `BootstrapClientCertPem`/`BootstrapClientKeyPem` остаются только у панели и в seed не передаются.»

**TDD-фазы (проверки канона):**
- Красная (до правок):
  - `grep -n 'host.docker.internal:<host-port>' arch/startup-panel/03-startup-process.md` — пусто (exit 1);
  - `grep -n 'внутренний клиентский серт etcdnode' arch/startup-panel/04-tls-zip.md` — пусто;
  - `grep -n 'InternalClientCertPem' arch/startup-panel/04-tls-zip.md` — пусто;
  - `grep -n 'очищается из памяти панели' arch/startup-panel/03-startup-process.md` — пусто.
- Зелёная (после правок):
  - `grep -n 'https://host.docker.internal:<host-port>/api/etcd/password\|любой иной не-200 HTTP-ответ\|сетевые/TLS-ошибки\|HostIp=127.0.0.1' arch/startup-panel/03-startup-process.md` — находит все 4 признака (строки 40–41);
  - `grep -n 'внутренний клиентский серт etcdnode\|InternalClientCertPem\|очищается по завершении прогона' arch/startup-panel/04-tls-zip.md` — находит 3 признака;
  - `grep -n 'очищается из памяти панели\|ETCDNODE_BOOTSTRAP_CA_PEM' arch/startup-panel/03-startup-process.md` — непусто;
  - `git diff --name-only -- arch/` — ровно 2 файла (`arch/startup-panel/03-startup-process.md`, `arch/startup-panel/04-tls-zip.md`); `git diff --check` без ошибок; `git diff --name-only -- arch/etcdnode arch/adminpanel arch/startup-panel/01-module.md arch/startup-panel/02-api.md arch/startup-panel/05-deployment.md` — пусто.

**Негативные/граничные:** не дублировать в `04-tls-zip.md` правила приёма seed (ссылка на `arch/etcdnode/09-api-sections.md` §4) и не переписывать таблицу шагов целиком; не менять `arch/etcdnode/**`; не вводить новых численных бюджетов/таймаутов (сроки сертов — не таймауты); ссылки иерархичные, существующие; не менять решение о публикации только на время сид-процесса и снятии остановкой; не менять факт «пароль etcd в env НЕ входит».

**Проверка:** команды выше; `git status --short` — изменены только два файла канона (плюс план/ревью, если их трогает проводящий).

**Критерий готовности/провала:** готово — все grep/границы зелёные, формулировки §3.1–3.3 не противоречат спеке и `arch/etcdnode/**`; провал — любая правка вне двух файлов, неоднозначность политики повторов/URL/доверия/очистки или противоречие контракту EtcdNode.

### Задача 1 — `Shared.Docker`: `HostIp` и эфемерный `HostPort` в `PortMap`, разбор inspect, тесты

**Цель:** дать `ContainerSpec` возможность опубликовать порт только на `127.0.0.1` и попросить Docker выделить свободный хост-порт (`HostPort=0` → `HostPort=""`), а `InspectContainerAsync` — возвращать фактический `HostIp`/`HostPort` для проверки loopback и получения динамического порта панелью; не изменить поведение существующих вызовов с двумя аргументами `PortMap`.

**Файлы (изменяемые/создаваемые в задаче):**
- Modify: `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs:138-139` (`PortMap` и комментарий);
- Modify: `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs:94-106` (разбор inspect и нормализация `HostIp`), `:1027-1033` (`BuildContainerBody`);
- Create: `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/PortBindingsTests.cs`.

**Не менять:** остальные методы `IDockerEngine`/`DockerEngine`, `ContainerSpec` (`:168-183`), `DockerContainerInspect` (`:110-123`), `BuildServiceBody` (`:1093-...`), `DataCluster.Shared.Docker.*.csproj`, другие `Shared.*`, EtcdNode/AdminPanel/StartupPanel-код, `docker/**`, `deploy/**`, канон.

**Интерфейсы:**
- Consumes: `ContainerSpec.Ports` (`IReadOnlyList<PortMap>`), `DockerContainerInspect.Ports` (`PortMap[]`), DTO `PortBindingDto.HostIp` (`DockerEngine.cs:1420-1425`, уже есть).
- Produces: `public sealed record PortMap(int ContainerPort, int HostPort, string? HostIp = null);`; `DockerEngine.BuildContainerBody` пишет `HostIp` при не-null и `""` при `HostPort == 0`; `DockerEngine.InspectContainerAsync` парсит `HostIp` в `PortMap.HostIp` (нормализация wildcard → `null`).

**Шаги:**

- [ ] **Шаг 1 (красная фаза — тесты `PortBindingsTests.cs`).** Создать файл (использует локальный `FakeHandler`, аналогичный `DockerEngineTests.cs:14-35`; `DockerEngine` можно создать через `new DockerEngine(new HttpClient(handler) { BaseAddress = new Uri("http://docker") }, "h1")`):
  ```csharp
  using System.Net;
  using System.Text;
  using System.Text.Json;
  using DataCluster.Shared.Docker;
  using FluentAssertions;
  using Xunit;

  namespace DataCluster.Shared.Docker.UnitTests.Engine;

  // Публикация портов: HostIp (только loopback) и эфемерный HostPort=0 →
  // PortBindings.HostPort=""; inspect возвращает фактический HostIp/HostPort
  // (arch/startup-panel/03-startup-process.md §3, шаг seed-create).
  public class PortBindingsTests
  {
      private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
          : HttpMessageHandler
      {
          public readonly List<(string Method, string Url, string Body)> Requests = [];

          protected override async Task<HttpResponseMessage> SendAsync(
              HttpRequestMessage request, CancellationToken ct)
          {
              var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
              Requests.Add((request.Method.Method, request.RequestUri!.PathAndQuery, body));
              return responder(request);
          }
      }

      private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK)
          => new() { StatusCode = code, Content = new StringContent(body, Encoding.UTF8, "application/json") };

      private static DockerEngine NewEngine(FakeHandler handler)
          => new(new HttpClient(handler) { BaseAddress = new Uri("http://docker") }, "h1");

      [Fact]
      public async Task CreateContainer_LoopbackDynamicPort_SendsHostIpAndEmptyHostPort()
      {
          var handler = new FakeHandler(_ => Json("""{"Id":"abc","Warnings":[]}""", HttpStatusCode.Created));
          var engine = NewEngine(handler);
          var spec = new ContainerSpec(
              "datacluster/etcdnode:dev",
              [new PortMap(8080, 0, "127.0.0.1")],
              "etcd-seed",
              RestartPolicy: "no");

          var result = await engine.CreateContainerAsync(spec, "etcd-seed", CancellationToken.None);

          result.IsSuccess.Should().BeTrue();
          using var body = JsonDocument.Parse(handler.Requests.Single().Body);
          var binding = body.RootElement.GetProperty("HostConfig")
              .GetProperty("PortBindings").GetProperty("8080/tcp")[0];
          binding.GetProperty("HostIp").GetString().Should().Be("127.0.0.1");
          binding.GetProperty("HostPort").GetString().Should().BeEmpty(
              "пустой HostPort просит docker выделить эфемерный свободный порт");
      }

      [Fact]
      public async Task InspectContainer_ParsesLoopbackDynamicHostPort()
      {
          var handler = new FakeHandler(_ => Json(
              """
              {"Id":"seed-id","Config":{"Hostname":"etcd-seed","Env":[]},
               "State":{"Running":true},
               "NetworkSettings":{"Ports":{"8080/tcp":[{"HostIp":"127.0.0.1","HostPort":"49152"}]},"Networks":{}}}
              """));
          var engine = NewEngine(handler);

          var inspect = await engine.InspectContainerAsync("etcd-seed", CancellationToken.None);

          inspect.IsSuccess.Should().BeTrue();
          inspect.Value!.Ports.Should().ContainSingle()
              .Which.Should().Be(new PortMap(8080, 49152, "127.0.0.1"));
      }

      [Fact]
      public async Task InspectContainer_NormalizesWildcardHostIp_ToNull()
      {
          var handler = new FakeHandler(_ => Json(
              """
              {"Id":"c","Config":{"Hostname":"h","Env":[]},"State":{"Running":true},
               "NetworkSettings":{"Ports":{"80/tcp":[{"HostIp":"0.0.0.0","HostPort":"18080"},{"HostIp":"","HostPort":"18081"}]},"Networks":{}}}
              """));
          var engine = NewEngine(handler);

          var inspect = await engine.InspectContainerAsync("c", CancellationToken.None);

          inspect.IsSuccess.Should().BeTrue();
          inspect.Value!.Ports.Should().BeEquivalentTo(
              [new PortMap(80, 18080), new PortMap(80, 18081)],
              "wildcard/пустой HostIp — прежняя семантика «все интерфейсы» (HostIp=null)");
      }
  }
  ```
  Красная фаза: сборка `DataCluster.Shared.Docker.UnitTests` падает с `CS1729` — у `PortMap` нет конструктора с тремя аргументами (`new PortMap(8080, 0, "127.0.0.1")`); зафиксировать фактический код/полный лог в отчёте задачи. Если добавить только поле HostIp без логики — `CreateContainer_...` упадёт на отсутствии `HostIp`/пустом/`"0"` `HostPort`, `InspectContainer_...` — на `HostIp=null`/неверном порте.

- [ ] **Шаг 2 (зелёная фаза — минимальная реализация).**
  1. В `IDockerEngine.cs` заменить запись на:
     ```csharp
     // Пара портов контейнер→хост (tcp). HostIp=null — адрес по умолчанию
     // (все интерфейсы; поле HostIp не пишется); "127.0.0.1" — публикация
     // только на host loopback. HostPort=0 — эфемерный свободный порт:
     // в PortBindings пишется HostPort="", фактический порт — из inspect.
     // В inspect HostIp нормализован: null/""/"0.0.0.0"/"::" → null.
     public sealed record PortMap(int ContainerPort, int HostPort, string? HostIp = null);
     ```
  2. В `DockerEngine.cs` в `InspectContainerAsync` (строки 98–105) заменить создание `PortMap`:
     ```csharp
                 foreach (var binding in bindings ?? [])
                     if (int.TryParse(binding.HostPort, out var hostPort))
                         ports.Add(new PortMap(containerPort, hostPort, NormalizeHostIp(binding.HostIp)));
     ```
     и рядом (в приватных методах класса, например после `ReadClientHostPort` или перед `BuildContainerBody`) добавить:
     ```csharp
     private static string? NormalizeHostIp(string? hostIp)
         => string.IsNullOrWhiteSpace(hostIp) || hostIp is "0.0.0.0" or "::"
             ? null
             : hostIp;
     ```
     (существующий `ports.Distinct()` в `:121` остаётся: одинаковые порты с разными `HostIp` теперь различаются.)
  3. В `DockerEngine.cs` в `BuildContainerBody` (строки 1027–1033) заменить блок `PortBindings`:
     ```csharp
         if (spec.Ports.Count > 0)
         {
             var bindings = spec.Ports.ToDictionary(
                 p => $"{p.ContainerPort}/tcp",
                 p =>
                 {
                     var binding = new Dictionary<string, string>
                     {
                         ["HostPort"] = p.HostPort > 0
                             ? p.HostPort.ToString(CultureInfo.InvariantCulture)
                             : string.Empty,
                     };
                     if (p.HostIp is not null)
                         binding["HostIp"] = p.HostIp;
                     return new[] { binding };
                 });
             hostConfig["PortBindings"] = bindings;
         }
     ```
     (для `HostIp=null`, `HostPort>0` тело содержит только `HostPort` — как до этапа 9; для `HostPort=0` — `HostPort=""`; `HostIp="127.0.0.1"` попадает в биндинг. Поведение `BuildServiceBody` не меняется.)
  4. `BuildContainerBody`/`InspectContainerAsync` не приобретают других изменений; `ContainerSpec`/`DockerContainerInspect` не трогать.

- [ ] **Шаг 3 (зелёная проверка).** Собрать и прогнать серию (в фазе разработки — обычная команда; финальный гейт §6):
  ```
  dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release
  ```
  Ожидание: **85 passed / 0 failed / 0 skipped** (база 82 + 3). Существующий `DockerEngineTests.CreateContainer_SendsEnvPortsVolumeInBody` (`:98-138`) остаётся зелёным без правок: для `new PortMap(5432,15432)`/`(8008,18008)` `HostIp` отсутствует, `HostPort` прежний; `ServiceDecisionTests`/`ManagedServiceProcessTests`/`AdminPanelRepairTests` с `new PortMap(c,h)` компилируются и сравниваются с `HostIp=null`.

**Негативные/граничные (покрыты тестами):** wildcard/пустой `HostIp` в inspect нормализуются к `null` (старое равенство сохраняется); loopback `HostIp` сохраняется; `HostPort=0` не превращается в `"0"`; фиксированный порт без `HostIp` не получает лишнего поля. Вне задачи: фактическое выделение эфемерного порта Docker проверяется на живом Docker в приёмочном прогоне задачи 4; unit-тесты проверяют только тело запроса/разбор ответа.

**Критерий готовности/провала:** готово — `PortMap` с опциональным `HostIp`, тело запроса с `HostIp`/пустым `HostPort` при эфемерном порте, inspect возвращает loopback, 85/0/0, `git diff --check` чист; провал — изменение поведения других потребителей/`BuildServiceBody`, `"0"` в `HostPort`, потеря `HostIp` в inspect, правки вне списка, ослабление существующих тестов.

### Задача 2 — StartupPanel: внутренний клиент CN `etcdnode`, env seed с временным CA, публикация seed только на loopback

**Цель:** на каждом `tls-settings` (включая `Import`) выпускать внутренний клиентский серт CN `etcdnode` из CA контура; `SeedSpecBuilder.BuildEnv` передаёт seed `ETCDNODE_BOOTSTRAP_CA_PEM`, `ETCDNODE_API_TLS_CLIENT_CERT`, `ETCDNODE_API_TLS_CLIENT_KEY` при сохранении серверного TLS и остальных переменных и без секретов; `SeedSpecBuilder.BuildSpec` (обе перегрузки) задаёт единственную публикацию API seed на loopback с эфемерным хост-портом; оркестратор `TlsSettingsAsync` готовит runtime-пакет/бутстрап и env для будущего шага; существующие тесты адаптированы к новому контракту. 13-й шаг/клиент/очистка в `finally` — задача 3.

**Файлы (изменяемые/создаваемые в задаче):**
- Modify: `src/DataCluster.StartupPanel.Core/Tls/TlsPackage.cs:7-15`;
- Modify: `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs` (рядом с `GenerateBootstrap`/перед `WithPanelCertificate`, константы рядом с `ClientCn`);
- Modify: `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs:11-165`;
- Modify: `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs:263-286` (только `TlsSettingsAsync`, плюс `using` уже есть);
- Modify tests: `src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs`, `SeedEnvTests.cs`, `SeedSpecBuilderTests.cs`, `EtcdPasswordTests.cs`, `PanelReadyTests.cs` (только `TlsSettings_FillsRuntimePackageAndSeedEnv`).

**Не менять:** `State/StepIds.cs`, `State/StartupRunState.cs`, `StartupOrchestrator.RunAsync`/`SeedCreateAsync`/`EtcdInitAsync`/`SeedExitAsync` (13-й шаг, inspect и очистка — задача 3), `Program.cs`, `index.html`, `StartupZipCodec.cs`, `StartupParameters*.cs`, `Tls/BootstrapTlsPackage.cs`, `deploy/**`, `Shared.*` (кроме уже сделанной задачи 1), EtcdNode/AdminPanel, канон.

**Интерфейсы:**
- Consumes: `TlsGenerator.Generate()`, `WithPanelCertificate(...)`, `GenerateBootstrap()`, `BootstrapTlsPackage` (этап 8); `PortMap(int ContainerPort, int HostPort, string? HostIp = null)` (задача 1); `StartupParametersStore.Tls/Bootstrap/SetTls/SetBootstrap/ClearBootstrap`.
- Produces:
  - `TlsPackage` — `string? InternalClientCertPem = null, string? InternalClientKeyPem = null` в конце позиционной записи;
  - `TlsGenerator.InternalClientCn = "etcdnode"`; `public static TlsPackage WithInternalClient(TlsPackage tls)`;
  - `SeedSpecBuilder.ApiContainerPort = 8080`, `SeedSpecBuilder.BootstrapHostIp = "127.0.0.1"`;
  - `SeedSpecBuilder.BuildEnv(StartupParameters parameters, Tls.TlsPackage tls, Tls.BootstrapTlsPackage bootstrap)` (двухаргументная перегрузка удаляется);
  - `SeedSpecBuilder.BuildSpec(...)` возвращает `Ports: [new PortMap(8080, 0, "127.0.0.1")]`; удобная перегрузка меняет сигнатуру на `BuildSpec(StartupParameters parameters, Tls.TlsPackage tls, Tls.BootstrapTlsPackage bootstrap)` (делегирует в `BuildSpec(parameters, tls, BuildEnv(parameters, tls, bootstrap))`), перегрузка `(parameters, tls, env)` сохраняется.

**Шаги:**

- [ ] **Шаг 1 (красная фаза — тесты генератора и env).**
  1. В `TlsGeneratorTests.cs` (добавить `using System.IO.Compression;` в начало) добавить 4 теста перед `private static bool Validates`:
     ```csharp
         [Fact]
         public void WithInternalClient_IssuesCanonicalEtcdNodeClientCert_SignedByInstallCa()
         {
             var runtime = TlsGenerator.WithInternalClient(TlsGenerator.Generate());
             var cert = ReadCert(runtime.InternalClientCertPem!);

             cert.Subject.Should().Be("CN=etcdnode");
             cert.Extensions.OfType<X509BasicConstraintsExtension>().Single()
                 .CertificateAuthority.Should().BeFalse();
             cert.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages
                 .Should().HaveFlag(X509KeyUsageFlags.DigitalSignature)
                 .And.HaveFlag(X509KeyUsageFlags.KeyEncipherment);
             cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
                 .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
                 .Should().Contain("1.3.6.1.5.5.7.3.2");
             cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Should().BeEmpty();
             (cert.NotAfter - cert.NotBefore).Should().BeGreaterThan(TimeSpan.FromDays(3649));
             runtime.InternalClientKeyPem.Should().Contain("PRIVATE KEY");
             using var rsa = RSA.Create();
             rsa.ImportFromPem(runtime.InternalClientKeyPem!);
             rsa.KeySize.Should().Be(2048);
             Validates(ReadCert(runtime.CaPem), cert).Should().BeTrue("клиент подписан install CA контура");
         }

         [Fact]
         public void WithInternalClient_Cert_ValidatesAgainstInstallCa_NotBootstrapCa()
         {
             var runtime = TlsGenerator.WithInternalClient(TlsGenerator.Generate());
             var client = ReadCert(runtime.InternalClientCertPem!);
             var bootstrap = TlsGenerator.GenerateBootstrap();

             Validates(ReadCert(runtime.CaPem), client).Should().BeTrue();
             Validates(ReadCert(bootstrap.BootstrapCaCertPem), client)
                 .Should().BeFalse("временный CA не подписывает внутренний клиент seed");
         }

         [Fact]
         public void WithInternalClient_IsFreshEachCall_PreservesPackage_AndIsAbsentFromZip()
         {
             var first = TlsGenerator.WithInternalClient(TlsGenerator.Generate());
             var second = TlsGenerator.WithInternalClient(first);

             ReadCert(first.InternalClientCertPem!).SerialNumber
                 .Should().NotBe(ReadCert(second.InternalClientCertPem!).SerialNumber);
             second.InternalClientKeyPem.Should().NotBe(first.InternalClientKeyPem);
             second.CaPem.Should().Be(first.CaPem);
             second.ServerCertPem.Should().Be(first.ServerCertPem);
             second.ClientCertPem.Should().Be(first.ClientCertPem);
             second.PanelCertPem.Should().Be(first.PanelCertPem);
             using var archive = new ZipArchive(
                 new MemoryStream(StartupZipCodec.Export(new StartupParameters(), second)), ZipArchiveMode.Read);
             archive.Entries.Select(e => e.FullName).Should().Equal(
                 "settings.json", "tls/ca.pem", "tls/ca.key", "tls/server.crt", "tls/server.key",
                 "tls/client.crt", "tls/client.key");
         }

         [Fact]
         public void WithInternalClient_WithoutCaKey_Throws()
         {
             var noKey = TlsGenerator.Generate() with { CaKeyPem = null };
             var act = () => TlsGenerator.WithInternalClient(noKey);

             act.Should().Throw<ApplicationException>()
                 .WithMessage("*CA key*");
         }
     ```
  2. В `SeedEnvTests.cs` обновить фикстуры: `Tls` (`:5`) получил 9-й/10-й позиционные аргументы `"INTERNAL-CERT", "INTERNAL-KEY"` (или именованные `InternalClientCertPem: "INTERNAL-CERT", InternalClientKeyPem: "INTERNAL-KEY"`); добавить `private static readonly BootstrapTlsPackage Bootstrap = new("BOOTSTRAP-CA", "BOOTSTRAP-CA-KEY", "TEMP-CLIENT-CERT", "TEMP-CLIENT-KEY");`; все вызовы `BuildEnv(Parameters, Tls)`/`BuildEnv(PasswordParameters, Tls)` заменить на `BuildEnv(Parameters, Tls, Bootstrap)`/`BuildEnv(PasswordParameters, Tls, Bootstrap)`. Тест `Spec_HasNoHostPorts_HasSocketAndContourNetwork` (`:103-114`) переименовать в `Spec_HasOnlyLoopbackBootstrapPublication_HasSocketAndContourNetwork` и заменить `spec.Ports.Should().BeEmpty(...)` на:
     ```csharp
             spec.Ports.Should().Equal([new PortMap(8080, 0, "127.0.0.1")],
                 "API seed публикуется только на host loopback динамическим портом");
     ```
     Добавить 2 новых теста:
     ```csharp
         [Fact]
         public void Env_CarriesBootstrapCaAndInternalClientCert_NotBootstrapPrivateMaterial()
         {
             var env = SeedSpecBuilder.BuildEnv(PasswordParameters, Tls, Bootstrap);

             env["ETCDNODE_BOOTSTRAP_CA_PEM"].Should().Be("BOOTSTRAP-CA");
             env["ETCDNODE_API_TLS_CLIENT_CERT"].Should().Be("INTERNAL-CERT");
             env["ETCDNODE_API_TLS_CLIENT_KEY"].Should().Be("INTERNAL-KEY");
             env.Values.Should().NotContain("BOOTSTRAP-CA-KEY");
             env.Values.Should().NotContain("TEMP-CLIENT-CERT");
             env.Values.Should().NotContain("TEMP-CLIENT-KEY");
             env.Keys.Should().NotContain(k => k.Contains("BOOTSTRAP_CA_KEY", StringComparison.OrdinalIgnoreCase));
             env.Keys.Should().NotContain(k => k.Contains("BOOTSTRAP_CLIENT", StringComparison.OrdinalIgnoreCase));
         }

         [Fact]
         public void Env_WithoutInternalClientCertOrKey_Throws()
         {
             var noCert = Tls with { InternalClientCertPem = null };
             var noKey = Tls with { InternalClientKeyPem = null };

             var actCert = () => SeedSpecBuilder.BuildEnv(Parameters, noCert, Bootstrap);
             var actKey = () => SeedSpecBuilder.BuildEnv(Parameters, noKey, Bootstrap);
             actCert.Should().Throw<ApplicationException>().WithMessage("*InternalClientCertPem*");
             actKey.Should().Throw<ApplicationException>().WithMessage("*InternalClientKeyPem*");
         }
     ```
     (имя первого теста — `Env_CarriesBootstrapCaAndInternalClientCert_NotBootstrapPrivateMaterial`.)
     В этом же файле `SeedEnvTests.cs` вызов `SeedSpecBuilder.BuildSpec(Parameters, Tls)` в тесте `Spec_HasOnlyLoopbackBootstrapPublication_HasSocketAndContourNetwork` заменить на `SeedSpecBuilder.BuildSpec(Parameters, Tls, Bootstrap)`.
  3. В `SeedSpecBuilderTests.cs`: `Tls` дополнить `"INTERNAL-CERT", "INTERNAL-KEY"`; завести `Bootstrap = new BootstrapTlsPackage("BOOTSTRAP-CA", "BOOTSTRAP-CA-KEY", "TEMP-CLIENT-CERT", "TEMP-CLIENT-KEY");`; вызовы `BuildEnv(Parameters, Tls)` → `BuildEnv(Parameters, Tls, Bootstrap)`; вызов `BuildSpec(Parameters, Tls)` в `:14` заменить на `BuildSpec(Parameters, Tls, Bootstrap)` (вызов `:17` с `env` остаётся); дополнительно в этом же тесте `spec.Ports.Should().Equal([new PortMap(8080, 0, "127.0.0.1")]);` для обеих перегрузок `BuildSpec`.
  4. В `EtcdPasswordTests.cs`: `Tls` в `:17-19` дополнить `"INTERNAL-CERT", "INTERNAL-KEY"`; оба вызова `SeedSpecBuilder.BuildEnv(first, tls)`/`BuildEnv(second, tls)` заменить на `BuildEnv(first, tls, new BootstrapTlsPackage("BOOTSTRAP-CA", "BOOTSTRAP-CA-KEY", "TEMP-CLIENT-CERT", "TEMP-CLIENT-KEY"))` и аналогично `second`.
  5. В `PanelReadyTests.TlsSettings_FillsRuntimePackageAndSeedEnv` (`:110-131`) заменить `var expected = SeedSpecBuilder.BuildEnv(Valid(), store.Tls);` на `SeedSpecBuilder.BuildEnv(Valid(), store.Tls!, store.Bootstrap!)`; добавить `store.Tls.InternalClientCertPem.Should().NotBeNullOrEmpty(); store.Tls.InternalClientKeyPem.Should().NotBeNullOrEmpty(); store.Bootstrap.Should().NotBeNull();` (очистка в `finally` появится в задаче 3, здесь материал ещё остаётся после прогона).
  Красная фаза: сборка падает на отсутствующих `TlsPackage.InternalClientCertPem/InternalClientKeyPem`, `TlsGenerator.WithInternalClient`, трёхаргументном `BuildEnv`, `SeedSpecBuilder.BootstrapHostIp` (CS0117/CS1061/CS1501/CS7036) — зафиксировать сообщения. После временной заглушки без логики: `WithInternalClient_*` падают (нет серта/CN), `Env_CarriesBootstrap...` — нет ключей, `Spec_HasOnlyLoopback...` — `Ports` пуст.

- [ ] **Шаг 2 (зелёная фаза — минимальная реализация).**
  1. `TlsPackage.cs`:
     ```csharp
     public sealed record TlsPackage(
         string CaPem,
         string ServerCertPem,
         string ServerKeyPem,
         string ClientCertPem,
         string ClientKeyPem,
         string? CaKeyPem = null,
         string? PanelCertPem = null,
         string? PanelKeyPem = null,
         string? InternalClientCertPem = null,
         string? InternalClientKeyPem = null);
     ```
     Комментарий: `InternalClientCertPem/KeyPem` — runtime-клиент CN `etcdnode` из CA контура, только память, в ZIP не входит.
  2. `TlsGenerator.cs`: рядом с `ClientCn` добавить `public const string InternalClientCn = "etcdnode";`; перед `WithPanelCertificate` (после `GenerateBootstrap`) добавить:
     ```csharp
         /// <summary>Внутренний клиентский серт seed CN `etcdnode` (EKU clientAuth,
         /// RSA 2048, 3650 дней), подписанный CA контура из CaKeyPem
         /// (arch/startup-panel/04-tls-zip.md §1, arch/etcdnode/09-api-sections.md §3).
         /// Только в памяти панели (runtime-пакет); в ZIP не входит; каждый вызов — новый ключ/серийный.</summary>
         public static TlsPackage WithInternalClient(TlsPackage tls)
         {
             if (tls.CaKeyPem is not { Length: > 0 } caKeyPem)
                 throw new ApplicationException("TLS runtime package incomplete: CA key is missing");

             using var caCert = X509Certificate2.CreateFromPem(tls.CaPem);
             using var caRsa = RSA.Create();
             caRsa.ImportFromPem(caKeyPem);
             using var rsa = RSA.Create(LeafKeyBits);
             var request = new CertificateRequest(
                 $"CN={InternalClientCn}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
             request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
             request.CertificateExtensions.Add(new X509KeyUsageExtension(
                 X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
             request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                 [new Oid("1.3.6.1.5.5.7.3.2")], critical: false));
             using var cert = request.Create(
                 caCert.SubjectName,
                 X509SignatureGenerator.CreateForRSA(caRsa, RSASignaturePadding.Pkcs1),
                 DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(Days), GenerateSerial());
             return tls with
             {
                 InternalClientCertPem = cert.ExportCertificatePem(),
                 InternalClientKeyPem = rsa.ExportPkcs8PrivateKeyPem(),
             };
         }
     ```
     (`X509Certificate2.CreateFromPem` требует, чтобы `CaPem` был сертификатом; `RSA.Create()` без размера импортирует PEM; для `WithInternalClient_WithoutCaKey_Throws` текст «CA key is missing» удовлетворяет `*CA key*`.)
  3. `SeedSpecBuilder.cs`:
     - после `SeedName` добавить константы:
       ```csharp
           public const int ApiContainerPort = 8080;
           public const string BootstrapHostIp = "127.0.0.1";
       ```
     - сигнатуру `BuildEnv` заменить на `public static IReadOnlyDictionary<string, string> BuildEnv(StartupParameters parameters, Tls.TlsPackage tls, Tls.BootstrapTlsPackage bootstrap)`; в начале (после `ArgumentNullException.ThrowIfNull` при желании) получить:
       ```csharp
               var internalClientCert = tls.InternalClientCertPem
                   ?? throw new ApplicationException("TLS runtime package incomplete: InternalClientCertPem is missing");
               var internalClientKey = tls.InternalClientKeyPem
                   ?? throw new ApplicationException("TLS runtime package incomplete: InternalClientKeyPem is missing");
               ArgumentNullException.ThrowIfNull(bootstrap);
       ```
     - в словарь после `ETCDNODE_API_TLS_CLIENT_CA` (`:106`) добавить:
       ```csharp
                   ["ETCDNODE_BOOTSTRAP_CA_PEM"] = bootstrap.BootstrapCaCertPem,
                   ["ETCDNODE_API_TLS_CLIENT_CERT"] = internalClientCert,
                   ["ETCDNODE_API_TLS_CLIENT_KEY"] = internalClientKey,
       ```
       Остальные строки словаря (в т.ч. `ETCDNODE_API_TLS_CLIENT_CA_KEY`, adminpanel hash/cert/key, `ETCDNODE_NODES`, все дефолты) не менять.
     - в обеих перегрузках `BuildSpec` заменить `Ports: [],`/`Ports: [], // host-публикаций у контура нет` на `Ports: [new PortMap(ApiContainerPort, HostPort: 0, HostIp: BootstrapHostIp)],` и обновить XML-комментарии: публикация только loopback с эфемерным портом, `RestartPolicy: "no"`, тома/сеть/docker.sock без изменений. Удобную перегрузку `BuildSpec(StartupParameters parameters, Tls.TlsPackage tls)` (`:147-165`) заменить на `BuildSpec(StartupParameters parameters, Tls.TlsPackage tls, Tls.BootstrapTlsPackage bootstrap)`:
       ```csharp
       public static ContainerSpec BuildSpec(
           StartupParameters parameters, Tls.TlsPackage tls, Tls.BootstrapTlsPackage bootstrap)
           => BuildSpec(parameters, tls, BuildEnv(parameters, tls, bootstrap));
       ```
       (основная перегрузка `BuildSpec(parameters, tls, env)` сохраняется; обе возвращают опубликованный loopback-порт; никаких других портов/`ExtraHosts` у seed не добавлять).
  4. `StartupOrchestrator.TlsSettingsAsync` (между выбором `tls` и `MarkOk`):
     ```csharp
             var host = await DockerHostResolver.ResolveAsync(docker, parameters.Docker, CancellationToken.None);
             var runtimeTls = TlsGenerator.WithPanelCertificate(tls, host, parameters.Network);
             runtimeTls = TlsGenerator.WithInternalClient(runtimeTls);
             var bootstrap = TlsGenerator.GenerateBootstrap();
             _store.SetTls(runtimeTls);
             _store.SetBootstrap(bootstrap);
             _seedEnv = SeedSpecBuilder.BuildEnv(parameters, runtimeTls, bootstrap);
             _state.MarkOk(step, $"TLS: {parameters.TlsMode}, N={parameters.NodeCount}");
     ```
     Никаких изменений в `RunAsync`/`SeedCreateAsync`/`EtcdInitAsync`/`SeedRemoveAsync`/`StepIds` в этой задаче не делать.

- [ ] **Шаг 3 (зелёная проверка).** Прогнать StartupPanel:
  ```
  dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release
  ```
  Ожидание: **137 passed / 0 failed / 0 skipped** (131 + 4 `TlsGeneratorTests` + 2 `SeedEnvTests`). Все прежние тесты (включая `BootstrapTlsTests` с `store.Bootstrap != null` после прогона, `HappyPath` с 12 шагами и `FakeStartupDocker`) остаются зелёными: поведение оркестратора по шагам не менялось, изменились только TLS/env/спека seed. `DataCluster.Shared.Docker.UnitTests` — 85/0/0 (после задачи 1).

**Негативные/граничные (покрыты тестами):** `WithInternalClient` без `CaKeyPem` → `ApplicationException`; внутренний серт валидируется install CA и не валидируется bootstrap CA; свежесть пары при повторном вызове; ZIP не содержит новых полей/ровно 7 записей; `BuildEnv` без internal cert/key → `ApplicationException`; env не содержит `BOOTSTRAP-CA-KEY`/`TEMP-CLIENT-CERT`/`TEMP-CLIENT-KEY` и ключей `BOOTSTRAP_CA_KEY`/`BOOTSTRAP_CLIENT`; `EtcdPassword` по-прежнему не в env (`Env_DoesNotContainPlainPassword`); `BuildSpec` — ровно один порт `(8080, 0, "127.0.0.1")`. Вне задачи: живой mTLS/фактический порт — задача 4; очистка bootstrap в `finally` — задача 3.

**Критерий готовности/провала:** готово — типы/методы/сигнатуры как в интерфейсах, env seed содержит 3 новых ключа и не содержит секретов, `BuildSpec` публикует только loopback/эфемерный 8080, тесты 137/0/0, `git diff --check` чист; провал — внутренний серт CN seed вместо etcdnode, попадание `BootstrapCaKeyPem`/бутстрап-клиентского серта/пароля в env, лишние host-порты seed, ZIP с лишними файлами, правки вне списка, ослабление тестов.

### Задача 3 — бутстрап-клиент, 13-й шаг `etcd-password`, публикация loopback в оркестраторе, compose и тесты (после задачи 2)

**Цель:** реализовать в StartupPanel бутстрап-клиент EtcdNode API и 13-й шаг: после старта seed панель читает фактический loopback-порт из docker inspect, проверяет loopback-only публикацию, вызывает `POST /api/etcd/password` с бутстрап-клиентским сертом по временному CA (сервер проверяет по CA контура), обрабатывает 200/400/409/сеть по канону (повторы сетевых ошибок до `nodeBootSec`), при ошибке зачищает контур, а в `finally` любого прогона очищает `Bootstrap` из памяти; добавить `extra_hosts` в compose; обновить фейки и существующие тесты; добавить новые тесты клиента/оркестратора.

**Файлы (изменяемые/создаваемые в задаче):**
- Modify: `src/DataCluster.StartupPanel.Core/DataCluster.StartupPanel.Core.csproj` (добавить `<InternalsVisibleTo Include="DataCluster.StartupPanel.UnitTests"/>` в `ItemGroup`);
- Create: `src/DataCluster.StartupPanel.Core/Bootstrap/IBootstrapPasswordClient.cs`;
- Create: `src/DataCluster.StartupPanel.Core/Bootstrap/EtcdBootstrapClient.cs`;
- Modify: `src/DataCluster.StartupPanel.Core/State/StepIds.cs:3-44`;
- Modify: `src/DataCluster.StartupPanel.Core/State/StartupRunState.cs:38-40` (комментарий);
- Modify: `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` (поля/конструктор `:19-39`, `RunAsync` `:59-112`, `TlsSettingsAsync` уже изменён задачей 2, новые `EtcdPasswordAsync` и очистка; `SeedCreateAsync` не меняется);
- Modify: `src/DataCluster.StartupPanel.Api/Program.cs:9-12,51` (комментарии 12→13; поведение/endpoints не меняются);
- Modify: `src/DataCluster.StartupPanel.Api/wwwroot/index.html:78-80` (текст 12→13);
- Modify: `deploy/startup-panel/docker-compose.yml` (добавить `extra_hosts`);
- Modify tests: `src/tests/DataCluster.StartupPanel.UnitTests/FakeStartupDocker.cs`, `StartupOrchestratorTests.cs`, `PanelReadyTests.cs`, `BootstrapTlsTests.cs`, `StepIdsTests.cs`;
- Create tests: `src/tests/DataCluster.StartupPanel.UnitTests/FakeBootstrapPasswordClient.cs`, `EtcdBootstrapClientTests.cs`.

**Не менять:** `SeedSpecBuilder.cs`, `TlsGenerator.cs`, `TlsPackage.cs`, `StartupParameters*.cs`, `StartupZipCodec.cs`, `AdminPanelRepairTests.cs`, `SeedEnvTests.cs`, `SeedSpecBuilderTests.cs`, `EtcdPasswordTests.cs`, `StartupPanelApiTests.cs`, `TlsGeneratorTests.cs`, `AdminPanelSpecBuilder.cs`, `ContourCleanup.cs`, `Shared.*`, EtcdNode/AdminPanel, канон.

**Интерфейсы:**
- Consumes: `SeedSpecBuilder.ApiContainerPort/BootstrapHostIp/SeedName`; `PortMap(ContainerPort, HostPort, HostIp)` и `DockerContainerInspect.Ports` (задача 1); `TlsGenerator.WithInternalClient`, `SeedSpecBuilder.BuildEnv(parameters, tls, bootstrap)`, `_store.Tls/Bootstrap`, `_seedEnv` (задача 2); `TlsPackage`, `BootstrapTlsPackage`, `EtcdPassword`.
- Produces:
  - `DataCluster.StartupPanel.Core.Bootstrap`: `BootstrapPasswordStatus`, `BootstrapPasswordResult`, `IBootstrapPasswordClient`, `EtcdBootstrapClient`;
  - `EtcdBootstrapClient(TlsPackage contourTls, BootstrapTlsPackage bootstrap)`, `internal EtcdBootstrapClient(HttpMessageHandler handler)`, `internal X509Certificate2? ClientCertificate`, `internal X509Certificate2? TrustedCa`, `internal static bool ValidateServerCertificate(X509Certificate2 certificate, X509Certificate2 trustedCa)`, `internal static bool IsServerCertificateAcceptable(X509Certificate2 certificate, X509Certificate2 trustedCa, SslPolicyErrors errors)`;
  - `StartupOrchestrator(StartupParametersStore store, StartupRunState state, Func<DockerSettings, IStartupDocker>? dockerFactory = null, TimeProvider? timeProvider = null, Func<TlsPackage, BootstrapTlsPackage, IBootstrapPasswordClient>? bootstrapClientFactory = null)`;
  - `StepIds.EtcdPassword = "etcd-password"`; `StepIds.All` 13; `StepIds.Title(EtcdPassword)`.

**Шаги:**

- [ ] **Шаг 1 (красная фаза — новые тесты клиента, шагов и оркестратора).**
  1. Создать `FakeBootstrapPasswordClient.cs`:
     ```csharp
     using DataCluster.StartupPanel.Core.Bootstrap;

     // Фейк бутстрап-клиента Core: запоминает вызовы; Handler задаёт ответ
     // и доводку seed. Без Handler возвращает 200 БЕЗ CompleteSeedBootstrap —
     // happy path helper BuildWithApi задаёт Handler с CompleteSeedBootstrap.
     public sealed class FakeBootstrapPasswordClient : IBootstrapPasswordClient
     {
         public Func<Uri, string, Task<BootstrapPasswordResult>>? Handler { get; set; }
         public List<(Uri Endpoint, string Password)> Calls { get; } = [];

         public Task<BootstrapPasswordResult> PostPasswordAsync(
             Uri endpoint, string password, CancellationToken ct)
         {
             Calls.Add((endpoint, password));
             return Handler is null
                 ? Task.FromResult(BootstrapPasswordResult.Success())
                 : Handler(endpoint, password);
         }

         public void Dispose() { }
     }
     ```
  2. Создать `EtcdBootstrapClientTests.cs` (9 тест-кейсов: 6 Fact + Theory на 3 кода; `using System.Net; using System.Net.Security; using System.Security.Cryptography.X509Certificates; using System.Text.Json; using DataCluster.StartupPanel.Core.Bootstrap;`):
     - `PostPasswordAsync_200_PostsJsonToExactUri_ReturnsAccepted`: `FakeHandler` возвращает 200; `new EtcdBootstrapClient(handler)`; URI `https://host.docker.internal:49152/api/etcd/password`; проверить `result.Status == Accepted`, `HttpStatus == null`, `Клиент запомнил method "POST"`, URI равен переданному, JSON body `{"password":"etcd-secret"}` (ровно поле `password`).
     - `[Theory][InlineData(HttpStatusCode.BadRequest,400)][InlineData(HttpStatusCode.Conflict,409)][InlineData(HttpStatusCode.InternalServerError,500)] PostPasswordAsync_Non200_ReturnsRejectedWithStatus`: response с кодом; `Status == Rejected`, `HttpStatus == expected`, `Error == null`; тело ответа в результат не попадает (в тесте тело `"secret-body"`, в `result.ToString()`/`Error` его нет).
     - `PostPasswordAsync_NetworkFailure_ReturnsUnreachable_WithoutPassword`: `FakeHandler` бросает `new HttpRequestException("connection refused")`; `Status == Unreachable`, `Error` содержит `connection refused`, не содержит `etcd-secret`; исключение не пробрасывается.
     - `PostPasswordAsync_Timeout_ReturnsUnreachable`: `FakeHandler` бросает `new TaskCanceledException("timeout")` (при неотменённом `ct`); `Status == Unreachable`, `Error == "timeout"`.
     - `PostPasswordAsync_ExternalCancellation_Propagates`: `cts.Cancel()`; `FakeHandler` бросает `new OperationCanceledException(cts.Token)`; `await FluentActions.Awaiting(...).Should().ThrowAsync<OperationCanceledException>()`.
     - `Constructor_LoadsBootstrapClientCert_AndContourTrust`: `var contour = TlsGenerator.WithInternalClient(TlsGenerator.Generate()); var bootstrap = TlsGenerator.GenerateBootstrap(); using var client = new EtcdBootstrapClient(contour, bootstrap);` → `ClientCertificate.Subject == "CN=seed"`, `TrustedCa.Subject == "CN=datacluster-install-ca"`; длительность/алгоритмы не проверять (они покрыты `TlsGeneratorTests`).
     - `ValidateServerCertificate_AcceptsContourServer_RejectsWrongCa_AndNameMismatch`: `contour = TlsGenerator.Generate(); bootstrap = TlsGenerator.GenerateBootstrap();` выгрузить `ca = X509Certificate2.CreateFromPem(contour.CaPem)`, `server = X509Certificate2.CreateFromPem(contour.ServerCertPem)`, `bootCa = X509Certificate2.CreateFromPem(bootstrap.BootstrapCaCertPem)`, `bootClient = X509Certificate2.CreateFromPem(bootstrap.BootstrapClientCertPem)`; `ValidateServerCertificate(server, ca)` true; `ValidateServerCertificate(server, bootCa)` false; `ValidateServerCertificate(bootClient, ca)` false; `IsServerCertificateAcceptable(server, ca, SslPolicyErrors.None)` true; `IsServerCertificateAcceptable(server, ca, SslPolicyErrors.RemoteCertificateNameMismatch)` false. Освободить сертификаты (`using`).
     Для `FakeHandler` использовать `protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)` с записью `(request.Method.Method, request.RequestUri!, body)` и вызовом переданного `Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>`; `HttpClient` внутри клиента сам добавляет `Content-Type: application/json` (не проверять заголовок обязательно).
  3. В `StepIdsTests.cs` обновить `All_MatchesTwelveStepCanon` → `All_MatchesThirteenStepCanon`, список:
     ```csharp
             StepIds.All.Should().Equal([
                 StepIds.DockerCheck, StepIds.AlreadyRunning, StepIds.CleanupRepeat,
                 StepIds.Network, StepIds.TlsSettings, StepIds.SeedCreate,
                 StepIds.EtcdPassword, StepIds.EtcdInit, StepIds.ManagedNodes, StepIds.PanelReady,
                 StepIds.SeedExit, StepIds.SeedRemove, StepIds.Verify,
             ]);
     ```
     `Titles_AreHumanReadable` остаётся (проверит и новый шаг); при желании добавить `StepIds.Title(StepIds.EtcdPassword).Should().Be("Передача пароля etcd");` в первый тест.
  4. В `StartupOrchestratorTests.cs` добавить `using DataCluster.StartupPanel.Core.Bootstrap;`. В `FakeStartupDocker` (см. шаг 2 ниже) появятся `CompleteSeedBootstrap()`, `BootstrapHostPort`, `PublishedBootstrapHostIp`, `PublishBootstrapPortOnStart`. Добавить helper:
     ```csharp
         private static (FakeStartupDocker Docker, StartupOrchestrator Orchestrator,
             StartupRunState State, FakeBootstrapPasswordClient Api) BuildWithApi(
             FakeStartupDocker? docker = null, TestTimeProvider? clock = null,
             FakeBootstrapPasswordClient? api = null)
         {
             docker ??= new FakeStartupDocker
             {
                 Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
             };
             var client = api ?? new FakeBootstrapPasswordClient();
             client.Handler ??= (_, _) =>
             {
                 docker.CompleteSeedBootstrap();
                 return Task.FromResult(BootstrapPasswordResult.Success());
             };
             var state = new StartupRunState();
             var orchestrator = new StartupOrchestrator(
                 new StartupParametersStore(), state, _ => docker, clock,
                 (_, _) => client);
             return (docker, orchestrator, state, client);
         }
     ```
     `Build` переписать через `BuildWithApi` (вернуть первые три элемента), чтобы все прежние тесты получили фейковый клиент.
     Обновить `HappyPath_CompletesWithAllStepsOk`: заменить `var (docker, orchestrator, state) = Build();` на `var (docker, orchestrator, state, api) = BuildWithApi();`; `HaveCount(13)`; `Step(state, StepIds.EtcdPassword).State.Should().Be(Ok)`; `api.Calls.Should().ContainSingle()`; `api.Calls[0].Endpoint.Should().Be(new Uri($"https://host.docker.internal:{docker.BootstrapHostPort}/api/etcd/password"))`; `api.Calls[0].Password.Should().Be("etcd-secret")`; `docker.Created.Single(c => c.Name == "etcd-seed").Spec.Ports.Should().Equal([new PortMap(8080, 0, "127.0.0.1")])`; `string.Join("|", state.Snapshot().Steps.Select(s => s.Detail)).Should().NotContain("etcd-secret")`.
     Добавить 7 тест-кейсов:
     ```csharp
         [Theory]
         [InlineData(400)]
         [InlineData(409)]
         public async Task EtcdPassword_HttpRejected_FailsRun_CleansEverything_WithoutPasswordInDetail(int status)
         {
             var api = new FakeBootstrapPasswordClient
             {
                 Handler = (_, _) => Task.FromResult(BootstrapPasswordResult.HttpRejected(status)),
             };
             var (docker, orchestrator, state, _) = BuildWithApi(api: api);

             orchestrator.TryStart(Valid()).Should().BeTrue();
             await WaitFinishedAsync(orchestrator);

             state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
             Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
             Step(state, StepIds.EtcdPassword).Detail.Should()
                 .Contain($"HTTP {status}").And.NotContain("etcd-secret");
             Step(state, StepIds.EtcdInit).State.Should().Be(StartupStepState.Pending);
             docker.Containers.Should().BeEmpty();
             docker.Networks.Should().NotContain("dc-net");
             docker.Volumes.Should().BeEmpty();
             docker.RemovedContainers.Should().Contain("etcd-seed");
         }

         [Fact]
         public async Task EtcdPassword_UnreachableUntilDeadline_FailsRun_CleansEverything()
         {
             var clock = new TestTimeProvider();
             var api = new FakeBootstrapPasswordClient
             {
                 Handler = (_, _) =>
                 {
                     clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(
                         StartupDefaults.ThresholdsNodeBootSec + 1);
                     return Task.FromResult(BootstrapPasswordResult.NetworkFailure("connection refused"));
                 },
             };
             var (docker, orchestrator, state, _) = BuildWithApi(clock: clock, api: api);

             orchestrator.TryStart(Valid()).Should().BeTrue();
             await WaitFinishedAsync(orchestrator);

             state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
             Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
             Step(state, StepIds.EtcdPassword).Detail.Should()
                 .Contain(StartupDefaults.ThresholdsNodeBootSec.ToString())
                 .And.Contain("connection refused")
                 .And.NotContain("etcd-secret");
             api.Calls.Should().ContainSingle();
             docker.Containers.Should().BeEmpty();
             docker.Networks.Should().NotContain("dc-net");
             docker.Volumes.Should().BeEmpty();
         }

         [Fact]
         public async Task EtcdPassword_UnreachableThenAccepted_RetriesWithinDeadline()
         {
             var docker = new FakeStartupDocker
             {
                 Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
             };
             var attempts = 0;
             var api = new FakeBootstrapPasswordClient
             {
                 Handler = (_, _) =>
                 {
                     if (Interlocked.Increment(ref attempts) == 1)
                         return Task.FromResult(BootstrapPasswordResult.NetworkFailure("connection refused"));
                     docker.CompleteSeedBootstrap();
                     return Task.FromResult(BootstrapPasswordResult.Success());
                 },
             };
             var (_, orchestrator, state, _) = BuildWithApi(docker, api: api);

             orchestrator.TryStart(Valid()).Should().BeTrue();
             await WaitFinishedAsync(orchestrator);

             state.Snapshot().Run.Should().Be(StartupRunStatus.Completed);
             Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Ok);
             attempts.Should().Be(2);
             api.Calls.Should().HaveCount(2);
         }

         [Fact]
         public async Task EtcdPassword_NonLoopbackPublication_FailsWithoutCallingApi()
         {
             var docker = new FakeStartupDocker
             {
                 Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
                 PublishedBootstrapHostIp = "0.0.0.0",
             };
             var api = new FakeBootstrapPasswordClient();
             var (_, orchestrator, state, _) = BuildWithApi(docker, api: api);

             orchestrator.TryStart(Valid()).Should().BeTrue();
             await WaitFinishedAsync(orchestrator);

             state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
             Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
             Step(state, StepIds.EtcdPassword).Detail.Should().Contain("127.0.0.1");
             api.Calls.Should().BeEmpty("нельзя передавать пароль через не-loopback публикацию");
             docker.Containers.Should().BeEmpty();
             docker.Networks.Should().NotContain("dc-net");
         }

         [Fact]
         public async Task EtcdPassword_MultipleLoopbackBindings_FailsWithoutCallingApi()
         {
             var docker = new FakeStartupDocker
             {
                 Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
             };
             docker.DuplicateBootstrapHostPort = docker.BootstrapHostPort == 65535
                 ? 65534
                 : docker.BootstrapHostPort + 1;
             var api = new FakeBootstrapPasswordClient();
             var (_, orchestrator, state, _) = BuildWithApi(docker, api: api);

             orchestrator.TryStart(Valid()).Should().BeTrue();
             await WaitFinishedAsync(orchestrator);

             state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
             Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
             Step(state, StepIds.EtcdPassword).Detail.Should().Contain("не единственная");
             api.Calls.Should().BeEmpty("при двух loopback-привязках API не вызывается");
             docker.Containers.Should().BeEmpty();
             docker.Networks.Should().NotContain("dc-net");
         }

         [Fact]
         public async Task EtcdPassword_MissingLoopbackBinding_FailsAtDeadlineWithoutCallingApi()
         {
             var clock = new TestTimeProvider();
             var docker = new FakeStartupDocker
             {
                 Images = { StartupDefaults.Image, FakeStartupDocker.AdminPanelImage },
                 PublishBootstrapPortOnStart = false,
             };
             docker.PanelWaitInspectHook = id =>
             {
                 if (id == SeedSpecBuilder.SeedName)
                     clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(
                         StartupDefaults.ThresholdsNodeBootSec + 1);
                 return Task.CompletedTask;
             };
             var api = new FakeBootstrapPasswordClient();
             var (_, orchestrator, state, _) = BuildWithApi(docker, clock, api);

             orchestrator.TryStart(Valid()).Should().BeTrue();
             await WaitFinishedAsync(orchestrator);

             state.Snapshot().Run.Should().Be(StartupRunStatus.Failed);
             Step(state, StepIds.EtcdPassword).State.Should().Be(StartupStepState.Failed);
             Step(state, StepIds.EtcdPassword).Detail.Should().Contain("не опубликован");
             api.Calls.Should().BeEmpty();
             docker.Containers.Should().BeEmpty();
             docker.Networks.Should().NotContain("dc-net");
         }
     ```
     В `EtcdPassword_UnreachableThenAccepted_RetriesWithinDeadline` один реальный интервал `scanIntervalSec` = 5 с (production-цикл, без `Task.Delay` в тесте); `WaitFinishedAsync` с 10 с укладывается. В `HappyPath_GeneratesTlsIntoStore` (`StartupOrchestratorTests.cs:66-80`), который создаёт оркестратор напрямую, заменить `new StartupOrchestrator(store, state, _ => docker)` на явный handler:
     ```csharp
             var fakeApi = new FakeBootstrapPasswordClient
             {
                 Handler = (_, _) =>
                 {
                     docker.CompleteSeedBootstrap();
                     return Task.FromResult(BootstrapPasswordResult.Success());
                 },
             };
             var orchestrator = new StartupOrchestrator(
                 store, state, _ => docker, bootstrapClientFactory: (_, _) => fakeApi);
     ```
     В остальных существующих тестах, создающих оркестратор напрямую (не через `Build`/`BuildWithApi`), передать `bootstrapClientFactory: (_, _) => fakeApi`; если тест может дойти до шага `etcd-password` и ждёт `Completed`, его `fakeApi.Handler` обязан вызывать `docker.CompleteSeedBootstrap()` и возвращать `Success`; `EngineCreationFails_RunFailsAndRunningResets` падает до шага и может остаться без фабрики. В `PanelReadyTests.TlsSettings_EmptyEtcdPassword_...` и `TlsSettings_Fills...` шаг не достигается (отказ на `tls-settings`/`seed-create`), там голый фейк без Handler допустим, но `Calls.Should().BeEmpty()` проверяется.
  5. В `PanelReadyTests.cs` добавить `using DataCluster.StartupPanel.Core.Bootstrap;`; `Build` заменить на helper с `FakeBootstrapPasswordClient`, default Handler → `docker.CompleteSeedBootstrap()` + `Success`; в прямых `new StartupOrchestrator(...)` (`TlsSettings_EmptyEtcdPassword_...`, `TlsSettings_FillsRuntimePackageAndSeedEnv`) объявить `var api = new FakeBootstrapPasswordClient();` и передать `bootstrapClientFactory: (_, _) => api` (Handler не нужен: эти тесты падают раньше шага `etcd-password`, `api.Calls` пуст).
     `TlsSettings_FillsRuntimePackageAndSeedEnv` обновить: до прогона объявить `BootstrapTlsPackage? captured = null;`; в `CreateHook` перед возвратом ошибки `captured = store.Bootstrap;`; после прогона `store.Bootstrap.Should().BeNull("bootstrap очищается в finally и при ошибке")`; `captured.Should().NotBeNull();` `captured!.BootstrapCaCertPem.Should().Contain("BEGIN CERTIFICATE");` `captured.BootstrapClientCertPem.Should().Contain("BEGIN CERTIFICATE");` `store.Tls!.InternalClientCertPem.Should().NotBeNullOrEmpty(); store.Tls.InternalClientKeyPem.Should().NotBeNullOrEmpty();` `var expected = SeedSpecBuilder.BuildEnv(Valid(), store.Tls, captured);` `docker.CreateAttempts[0].Spec.Env.Should().NotBeNull().And.Equal(expected);`.
     `TlsSettings_EmptyEtcdPassword_FailsWithDetailEtcdPasswordRequired`: fake API `Calls.Should().BeEmpty()`; `TlsSettings_DetailDoesNotContainEtcdPassword` — detail без секрета.
  6. В `BootstrapTlsTests.cs`: для каждого теста, доходящего до шага, создать `FakeBootstrapPasswordClient` и передать фабрику; helper:
     ```csharp
         private static (StartupOrchestrator Orchestrator, FakeBootstrapPasswordClient Api, StartupRunState State)
             Create(StartupParametersStore store, FakeStartupDocker docker,
                 Action? onAccepted = null, TestTimeProvider? clock = null)
         {
             var state = new StartupRunState();
             var api = new FakeBootstrapPasswordClient();
             api.Handler = (_, _) =>
             {
                 onAccepted?.Invoke();
                 docker.CompleteSeedBootstrap();
                 return Task.FromResult(BootstrapPasswordResult.Success());
             };
             var orchestrator = new StartupOrchestrator(
                 store, state, _ => docker, clock, (_, _) => api);
             return (orchestrator, api, state);
         }

         private static StartupStepView Step(StartupRunState state, string id)
             => state.Snapshot().Steps.Single(s => s.Id == id);
     ```
     (добавить `using DataCluster.StartupPanel.Core.Bootstrap;`; `Create` возвращает три элемента `(Orchestrator, Api, State)` — распаковывать во всех тестах `var (orchestrator, api, state) = Create(...)`; помощник `Step(StartupRunState, string)` добавлен в файл). Тесты переписать:
     - `TlsSettings_GeneratesBootstrapCaAndClientCert_InRunMemory` → захват `captured` через `onAccepted`; после прогона `store.Bootstrap.Should().BeNull()`; `captured` не null, все 4 PEM непустые; `StartupZipCodec.Export(Valid(), store.Tls)` не содержит bootstrap-записей; `api.Calls.Should().ContainSingle()`; `state.Snapshot().Run.Should().Be(StartupRunStatus.Completed)`.
     - `EachStart_GeneratesFreshBootstrapTls` → два прогона с разными store/оркестраторами; каждый раз захватить bootstrap в `onAccepted`; `captured1`/`captured2` не null, `BootstrapCaCertPem`/`BootstrapClientCertPem` различаются; после каждого прогона `store.Bootstrap == null`; состояния берутся третьим элементом `Create`.
     - `TlsSettings_EmptyEtcdPassword_DoesNotGenerateBootstrap` → фабрика фейковая; `store.Bootstrap == null`, `store.Tls == null`, `api.Calls.Should().BeEmpty()`, `docker.Created.Should().BeEmpty()`; `state.Snapshot().Run.Should().Be(StartupRunStatus.Failed)`.
     - `NewRun_ClearsPreviousBootstrap_AndAlreadyRunningDoesNotGenerate` → фабрика фейковая; после `already-running` `store.Bootstrap == null`, `api.Calls.Should().BeEmpty()`, `docker.Created.Should().BeEmpty()`; `state.Snapshot().Run.Should().Be(StartupRunStatus.Completed)`.
     - `TlsSettings_ImportMode_StillGeneratesFreshBootstrap` → фабрика фейковая; захват в `onAccepted`; `captured` не null (4 PEM), `store.Bootstrap == null` после прогона, `store.Tls.CaPem == imported.CaPem`, `store.Tls.InternalClientCertPem` непуст (выпущен и для Import), ZIP не содержит bootstrap-записей; `state.Snapshot().Run.Should().Be(StartupRunStatus.Completed)`.
     - Добавить 1 тест `RunFailureAfterTlsSettings_ClearsBootstrap`: `CreateHook` возвращает `Failed(new ApplicationException("abort seed-create"))`; `var (orchestrator, api, state) = Create(store, docker);` запустить `Valid()`; `state.Snapshot().Run.Should().Be(StartupRunStatus.Failed)`; `Step(state, StepIds.SeedCreate).State.Should().Be(StartupStepState.Failed)`; `store.Bootstrap.Should().BeNull("finally очищает bootstrap при ошибке после tls-settings")`; `store.Tls.Should().NotBeNull()`; `api.Calls.Should().BeEmpty()`.
  Красная фаза: сборка падает на отсутствующих `IBootstrapPasswordClient`, `EtcdBootstrapClient`, `BootstrapPasswordResult/Status`, `StepIds.EtcdPassword`, `FakeStartupDocker.CompleteSeedBootstrap`, `BootstrapHostPort`, `PublishedBootstrapHostIp`, `PublishBootstrapPortOnStart`, новом параметре `StartupOrchestrator` (CS0117/CS0246/CS1061/CS7036) — зафиксировать полный лог. После временных заглушек без логики красные по поведению: `StepIds` 13 отсутствует; `HappyPath` падает на 12 шагах/нет вызова API; `PanelReady`/`BootstrapTls` без `CompleteSeedBootstrap` зависают/падают по таймауту; `EtcdBootstrapClientTests` — коды/серт/исключения; `EtcdPassword_*` — нет отказа/зачистки.

- [ ] **Шаг 2 (зелёная фаза — минимальная реализация).**
  1. Создать `Bootstrap/IBootstrapPasswordClient.cs` с точными типами из §3.3 (namespace `DataCluster.StartupPanel.Core.Bootstrap`; using `DataCluster.Shared.Core` не нужен). Методы результата — `Success()`, `HttpRejected(int status)`, `NetworkFailure(string error)`; enum `Accepted/Rejected/Unreachable`.
  2. Создать `Bootstrap/EtcdBootstrapClient.cs` (namespace `DataCluster.StartupPanel.Core.Bootstrap`; using `System.Net.Http`, `System.Net.Security`, `System.Security.Authentication`, `System.Security.Cryptography.X509Certificates`, `System.Text`, `System.Text.Json`, `DataCluster.StartupPanel.Core.Tls`):
     ```csharp
     public sealed class EtcdBootstrapClient : IBootstrapPasswordClient
     {
         private const int SuccessCode = 200;
         private readonly HttpClient _http;
         private readonly X509Certificate2? _clientCert;
         private readonly X509Certificate2? _trustedCa;

         public EtcdBootstrapClient(TlsPackage contourTls, BootstrapTlsPackage bootstrap)
         {
             _clientCert = X509Certificate2.CreateFromPem(
                 bootstrap.BootstrapClientCertPem, bootstrap.BootstrapClientKeyPem);
             _trustedCa = X509Certificate2.CreateFromPem(contourTls.CaPem);
             var handler = new SocketsHttpHandler();
             handler.SslOptions.ClientCertificates = new X509CertificateCollection { _clientCert };
             handler.SslOptions.RemoteCertificateValidationCallback = ValidateRemote;
             _http = new HttpClient(handler)
             {
                 Timeout = TimeSpan.FromSeconds(StartupDefaults.ThresholdsNodeBootSec),
             };
         }

         internal EtcdBootstrapClient(HttpMessageHandler handler)
             => _http = new HttpClient(handler);

         internal X509Certificate2? ClientCertificate => _clientCert;
         internal X509Certificate2? TrustedCa => _trustedCa;

         public async Task<BootstrapPasswordResult> PostPasswordAsync(
             Uri endpoint, string password, CancellationToken ct)
         {
             try
             {
                 using var content = new StringContent(
                     JsonSerializer.Serialize(new { password }), Encoding.UTF8, "application/json");
                 using var response = await _http.PostAsync(endpoint, content, ct);
                 var code = (int)response.StatusCode;
                 return code == SuccessCode
                     ? BootstrapPasswordResult.Success()
                     : BootstrapPasswordResult.HttpRejected(code);
             }
             catch (OperationCanceledException) when (!ct.IsCancellationRequested)
             {
                 return BootstrapPasswordResult.NetworkFailure("timeout");
             }
             catch (Exception e) when (e is HttpRequestException or AuthenticationException or IOException)
             {
                 return BootstrapPasswordResult.NetworkFailure(e.Message);
             }
         }

         private bool ValidateRemote(
             object? sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
             => certificate is X509Certificate2 cert && _trustedCa is not null
                && IsServerCertificateAcceptable(cert, _trustedCa, errors);

         internal static bool ValidateServerCertificate(X509Certificate2 certificate, X509Certificate2 trustedCa)
         {
             using var custom = new X509Chain();
             custom.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
             custom.ChainPolicy.CustomTrustStore.Add(trustedCa);
             custom.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
             return custom.Build(certificate);
         }

         internal static bool IsServerCertificateAcceptable(
             X509Certificate2 certificate, X509Certificate2 trustedCa, SslPolicyErrors errors)
             => !errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)
                && ValidateServerCertificate(certificate, trustedCa);

         public void Dispose()
         {
             _http.Dispose();
             _clientCert?.Dispose();
             _trustedCa?.Dispose();
             GC.SuppressFinalize(this);
         }
     }
     ```
     (важно: `SslOptions.ClientCertificates` заполняется до создания `HttpClient`; `Body` ответа не читается; `catch` не глотает внешнюю отмену; `ValidateRemote` отклоняет `RemoteCertificateNameMismatch`, даже если цепочка доверенная.)
  3. В `DataCluster.StartupPanel.Core.csproj` добавить в `ItemGroup` с `ProjectReference` или отдельным `ItemGroup`:
     ```xml
         <InternalsVisibleTo Include="DataCluster.StartupPanel.UnitTests"/>
     ```
  4. `StepIds.cs`: комментарий «13 шагов»; `public const string EtcdPassword = "etcd-password";` после `SeedCreate`; `All` — 13 id в порядке из §3.3; `Title` → `EtcdPassword => "Передача пароля etcd",`; комментарий `All` «Порядок канона README §3» не менять по смыслу. `StartupRunState.cs:38` — «доска 13 шагов»; `Program.cs:9-12,51` и `index.html:79` — «13 шагов» (без иных правок UI/endpoint).
  5. `StartupOrchestrator.cs`:
     - добавить `using DataCluster.StartupPanel.Core.Bootstrap;` и поле `private readonly Func<TlsPackage, BootstrapTlsPackage, IBootstrapPasswordClient> _bootstrapClients;`
     - конструктор: пятый параметр `Func<TlsPackage, BootstrapTlsPackage, IBootstrapPasswordClient>? bootstrapClientFactory = null`; `_bootstrapClients = bootstrapClientFactory ?? ((tls, bootstrap) => new EtcdBootstrapClient(tls, bootstrap));`
     - `RunAsync`: в `try` после `await SeedCreateAsync(docker, parameters);` вставить `await EtcdPasswordAsync(docker, parameters);`; в `finally` перед `Volatile.Write(ref _running, 0);` вставить `_store.ClearBootstrap();` (очистка и при `Completed`, и при `Failed`, и при `PanelRepairFailedException`; `SeedCreateAsync` не трогать).
     - реализовать `EtcdPasswordAsync` точно по псевдокоду §3.3: `deadline`, `poll` и `lastError` объявить один раз до цикла (`deadline = _timeProvider.GetUtcNow().AddSeconds(StartupDefaults.ThresholdsNodeBootSec)`, `poll = TimeSpan.FromSeconds(StartupDefaults.LoopsScanIntervalSec)`); в цикле: inspect seed → Running/404/привязки → проверка non-loopback (любой `HostIp != "127.0.0.1"` → немедленный отказ) → при `mappings.Count > 1` немедленный `ApplicationException("публикация API seed не единственная loopback-привязка")` без вызова API → при `mappings.Count == 0` или `HostPort <= 0` повтор до дедлайна → при `Count == 1` loopback `HostPort>0` → URI `https://host.docker.internal:{mapping.HostPort}/api/etcd/password` → `remaining = deadline - _timeProvider.GetUtcNow()`, `using var client = _bootstrapClients(tls, bootstrap)`, `using var attemptCts = new CancellationTokenSource(remaining)`, вызов `PostPasswordAsync(endpoint, parameters.EtcdPassword, attemptCts.Token)` с `catch (OperationCanceledException) when (attemptCts.IsCancellationRequested)` → `NetworkFailure("timeout")` → Accepted `MarkOk(step, "пароль etcd принят seed")`/return; Rejected throw `ApplicationException($"seed отклонил пароль etcd: HTTP {result.HttpStatus}")`; Unreachable `lastError = result.Error ?? "сетевая ошибка"`; в конце итерации только проверка `_timeProvider.GetUtcNow() >= deadline` → `ApplicationException($"seed не принял пароль etcd за {StartupDefaults.ThresholdsNodeBootSec} с: {lastError}")`, иначе `await Task.Delay(poll, CancellationToken.None)`. Никаких `Console`/`ILogger` со значениями пароля/ответа; `detail` — только фиксированные строки/код/безопасный `lastError`.
     - обновить XML-комментарий класса (`12 шагов` → `13 шагов`).
  6. `deploy/startup-panel/docker-compose.yml`: в сервис `startup-panel` (после `volumes`, перед `logging`, с отступом 4 пробела) добавить:
     ```yaml
         extra_hosts:
           - "host.docker.internal:host-gateway"
     ```
     Остальные строки compose не менять; комментарий шапки при желании не трогать.
  7. `FakeStartupDocker.cs`:
     - `ContainerRecord` → `(string Name, string State, string[] Networks, string? HealthStatus = null, PortMap[]? Ports = null)`;
     - новые свойства/метод:
       ```csharp
           public int BootstrapHostPort { get; set; } = FreeLoopbackPort();
           public string? PublishedBootstrapHostIp { get; set; } = SeedSpecBuilder.BootstrapHostIp;
           public bool PublishBootstrapPortOnStart { get; set; } = true;
           // Для теста границы «ровно одна привязка»: дополнительная loopback-привязка 8080 (null — нет).
           public int? DuplicateBootstrapHostPort { get; set; }

           private static int FreeLoopbackPort()
           {
               using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
               listener.Start();
               var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
               listener.Stop();
               return port;
           }

           public void CompleteSeedBootstrap()
           {
               if (!Containers.TryGetValue(SeedSpecBuilder.SeedName, out var seed) || seed.State != "running")
                   return;
               var nodeCount = Created
                   .Where(c => c.Name == SeedSpecBuilder.SeedName)
                   .Select(c => c.Spec.Env is null ? 3 : int.Parse(
                       c.Spec.Env["ETCDNODE_NODES"], System.Globalization.CultureInfo.InvariantCulture))
                   .DefaultIfEmpty(3).Last();
               var network = seed.Networks.FirstOrDefault() ?? "datacluster-contour";
               for (var k = 1; k <= nodeCount; k++)
                   Containers[$"etcd-node-{k}"] = new ContainerRecord($"etcd-node-{k}", "running", [network]);
               Containers[SeedSpecBuilder.SeedName] = seed with { State = "exited", Ports = [] };
               if (CreateAdminpanelOnSeedStart)
                   Containers[AdminPanelName] = new ContainerRecord(
                       AdminPanelName, "running", [network], HealthStatus: "healthy");
           }
       ```
     - `InspectContainerAsync`: `new DockerContainerInspect(id, record.Name, [], [], record.Ports ?? [], Running: record.State == "running", Networks: record.Networks, HealthStatus: record.HealthStatus)`.
     - `StartContainerAsync`: ветку `if (idOrName == SeedSpecBuilder.SeedName)` заменить на публикацию loopback-порта и перевод в `running` БЕЗ создания managed/admin и БЕЗ `exited`:
       ```csharp
               if (idOrName == SeedSpecBuilder.SeedName)
               {
                   var spec = Created.Last(c => c.Name == SeedSpecBuilder.SeedName).Spec;
                    var published = PublishBootstrapPortOnStart
                        ? spec.Ports
                            .Where(p => p.ContainerPort == SeedSpecBuilder.ApiContainerPort
                                && p.HostPort == 0 && p.HostIp == SeedSpecBuilder.BootstrapHostIp)
                            .Select(_ => new PortMap(
                                SeedSpecBuilder.ApiContainerPort, BootstrapHostPort, PublishedBootstrapHostIp))
                            .Concat(DuplicateBootstrapHostPort is { } duplicate
                                ? new[] { new PortMap(
                                    SeedSpecBuilder.ApiContainerPort, duplicate, PublishedBootstrapHostIp) }
                                : Array.Empty<PortMap>())
                            .ToArray()
                        : [];
                   Containers[idOrName] = Containers[idOrName] with { State = "running", Ports = published };
               }
       ```
       Ветку `AdminPanelName` (`:135-140`) сохранить. `StopContainerAsync` → `record with { State = "exited", Ports = [] }` (снятие публикации остановкой).
     - Удалить старый блок автосоздания managed/adminpanel/`exited` при старте seed; `CompleteSeedBootstrap()` вызывает фейковый клиент после принятого пароля (для happy/retry) либо тест (не для отказов). `Created`/`CreateAttempts`/`Networks`/hooks/`CreateAdminpanelOnSeedStart` семантика сохраняется.
  8. `BootstrapTlsTests`/`PanelReadyTests`/`StartupOrchestratorTests` обновить согласно шагу 1; в `BootstrapTlsTests` удалить/переписать проверки «Bootstrap остаётся после прогона» на захват в `onAccepted` и `store.Bootstrap.Should().BeNull()`; `HappyPath` 12→13; все тесты, проходящие seed-create→etcd-password, получают `FakeBootstrapPasswordClient` (реальный `EtcdBootstrapClient` в юнит-тестах не должен ходить в сеть). `PanelReadyTests.TlsSettings_DetailDoesNotContainEtcdPassword`/`BootstrapTlsTests` не ослаблять: проверка отсутствия секрета сохраняется.
  9. `AdminPanelRepairTests` не менять (там только `already-running`, шаг `etcd-password` не достигается); `StartupPanelApiTests` не менять (состояние не запускается; 13 шагов проверяются `StepIdsTests`/`HappyPath`).

- [ ] **Шаг 3 (зелёная проверка).** Прогнать StartupPanel:
  ```
  dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release
  ```
  Ожидание: **154 passed / 0 failed / 0 skipped** (137 после задачи 2 + 9 `EtcdBootstrapClientTests` + 7 новых кейсов `StartupOrchestratorTests` (Theory 400/409 = 2, остальные 5 Fact) + 1 `BootstrapTlsTests`; существовавшие тесты переименованы/обновлены без изменения количества: `StepIdsTests` 2, `StartupOrchestratorTests` было 14 → стало 21, `BootstrapTlsTests` было 5 → стало 6, `PanelReadyTests` 9). Shared.Docker — 85/0/0. `dotnet build` всего решения в Release — 0 ошибок/0 предупреждений.

**Негативные/граничные (покрыты тестами):** 200/400/409/500 клиента; сетевая ошибка/таймаут/внешняя отмена; проверка цепочки только по CA контура и отказ при `RemoteCertificateNameMismatch`; конфигурация клиентского серта CN `seed`; 400 и 409 оркестратора → немедленный `Failed`, деталь без пароля, зачистка; сеть до дедлайна → `Failed` после повтора, деталь без пароля, зачистка; сеть один раз → повтор через `scanIntervalSec` → `Completed`; публикация вне loopback → `Failed` без вызова API; две loopback-привязки → немедленный `Failed` без вызова API; отсутствие привязки → `Failed` по дедлайну без вызова; happy path — 13 `Ok`, фактический динамический порт из inspect, один POST, loopback-only публикация seed; `ClearBootstrap` на успехе и ошибке после `tls-settings`; `already-running` — без вызова API.

**Критерий готовности/провала:** готово — типы/шаг/клиент/оркестратор/compose/фейки/тесты по списку, 154/0/0 и 85/0/0, Release 0/0, `git diff --check` чист; провал — реальный сетевой клиент в юнит-тестах, пароль/PEM в `detail`/`lastError`/логах, вызов API до проверки loopback/привязки или после 400/409, повтор 400/409, отсутствие очистки bootstrap в `finally`, публикация seed не только на `127.0.0.1`, отсутствие `extra_hosts`, правки вне списка, ослабление существующих проверок.

### Задача 4 — сквозные сверки, гейты и полный приёмочный прогон панели (после задачи 3)

**Цель:** проверить границы диффа и канон/код grep'ами, собрать свежий Release, прогнать все юнит-серии, `DataCluster.E2ePrepare` (три образа), интеграционные серии EtcdNode и AdminPanel, выполнить полный приёмочный прогон стартовой панели (compose → старт контура с установкой пароля etcd → проверки → повторный старт → export → stop → зачистка без остатков), собрать телеметрию и `[PHASE]` для фаз > 60 с; зафиксировать отчёт в `docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-4-report.md` (отчёт исполнителя, не план).

**Файлы:** только отчёт задачи `docs/superpowers/2026-12-20-etcd-gateway/stage-9/task-4-report.md`; код/канон не меняются, если гейт не выявил дефект (дефект исправляется отдельно по TASKS.md §7 с записью в отчёт и повторным ревью этапа; ослаблять тесты/бюджеты запрещено).

**Шаги:**
- [ ] **Шаг 1.** Выполнить проверки §6 п.1–2 (границы, grep канона/кода, секреты, гигиена).
- [ ] **Шаг 2.** Собрать Release (§6 п.3) и прогнать юнит-серии (§6 п.4): ожидаемые счётчики 126/511/70/**85**/28/**122**/**154**, `Failed: 0`, `Skipped: 0`, `EXIT=0`.
- [ ] **Шаг 3.** Выполнить `DataCluster.E2ePrepare` (§6 п.5) — три образа, `[PHASE]`-тайминги, `EXIT=0`.
- [ ] **Шаг 4.** Выполнить интеграционные серии (§6 п.6): EtcdNode 93/0/0 и AdminPanel **9**/0/0, `EXIT=0`; после каждой — зачистка/телеметрия.
- [ ] **Шаг 5.** Выполнить полный приёмочный прогон стартовой панели (§6 п.7): предусловие чистого docker-хоста → compose up → проверки API/UI → PUT параметров (N=3) → watcher/логи/события → `POST /api/start` → наблюдение до `Completed` (13 шагов `Ok`; live-проверка loopback-публикации seed; фактические порты/имена) → проверки контура и auth etcd → повторный `POST /api/start` (`already-running`) → export ZIP → self-stop панели (контур жив) → зачистка контура/панели own-only → проверка отсутствия остатков; артефакты и `commands.log` в `/tmp/datacluster-stage9-checks/accept/`.
- [ ] **Шаг 6.** Зафиксировать в отчёте все команды, `EXIT`, счётчики, пути логов, факт зачистки/телеметрии, `[PHASE]`-строки, отклонения и непроверенное (браузерный UI-драйвер, tcp/ssh docker-подключения, удалённый Docker-хост, полные интеграционные покрытия §6.2 — этап 13).

**Критерий готовности/провала:** готово — все гейты §6 зелёные, логи в `/tmp/datacluster-stage9-checks/`, зачистка чистая, отчёт записан; провал — любой красный гейт без разбора причины, остатки контейнеров/сетей/томов прогона, скипы, ослабление тестов, правки вне границ §6 п.1.

## 6. Проверки (гейты)

Этап меняет StartupPanel (Core + Api + wwwroot), `Shared.Docker` и `deploy/startup-panel`, поэтому приёмка по AGENTS.md: Release-сборка → юнит-серии (вкл. панель) → `DataCluster.E2ePrepare` (три образа: etcdnode, startup-panel, adminpanel) → интеграционные серии → полный приёмочный прогон стартовой панели. Сборка и тесты ВСЕГДА двумя отдельными командами, тесты только с `--no-build`, env-префикс при самой команде (не `export`). Все длинные прогоны — в фоне, вывод полностью в файл (`cmd > лог-файл 2>&1`), анализ из файла; ожидания агента ≤ 30 с, бюджеты не менять; каждая серия заканчивается финальной строкой и зачисткой.

Каталог артефактов: `/tmp/datacluster-stage9-checks` (создать `mkdir -p /tmp/datacluster-stage9-checks/docker-config` и `ln -sfn ~/.docker/cli-plugins /tmp/datacluster-stage9-checks/docker-config/cli-plugins`). Env-префикс (в каждой команде ниже записан литерально при самой команде):
`NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock`
При недоступности `api.nuget.org` — допустимо добавить `-p:RestoreConfigFile=/tmp/datacluster-stage9-checks/NuGet.offline.config -p:NuGetAudit=false` с локальным конфигом в `/tmp` (файлы репозитория не меняются, версии пакетов не меняются, ожидаемый результат тот же; факт и причину обхода — в журнал/отчёт). Если `DOCKER_HOST` на машине исполнителя иной — использовать фактический сокет, зафиксировать в журнале/отчёте. Если `NUGET_PACKAGES`/`~/.nuget` недоступен для записи — временный `NUGET_PACKAGES=/tmp/datacluster-stage9-checks/nuget-packages`, зафиксировать (как на этапе 8).

1. **Границы:** `git diff --name-status 9efb693a187722041b95394c30da7b12856da264 -- arch/ src/ deploy/ docker/` — ровно 28 путей (M/A):
   - `arch/startup-panel/03-startup-process.md` (M)
   - `arch/startup-panel/04-tls-zip.md` (M)
   - `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs` (M)
   - `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` (M)
   - `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/PortBindingsTests.cs` (A)
   - `src/DataCluster.StartupPanel.Core/DataCluster.StartupPanel.Core.csproj` (M)
   - `src/DataCluster.StartupPanel.Core/Bootstrap/IBootstrapPasswordClient.cs` (A)
   - `src/DataCluster.StartupPanel.Core/Bootstrap/EtcdBootstrapClient.cs` (A)
   - `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` (M)
   - `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` (M)
   - `src/DataCluster.StartupPanel.Core/State/StepIds.cs` (M)
   - `src/DataCluster.StartupPanel.Core/State/StartupRunState.cs` (M)
   - `src/DataCluster.StartupPanel.Core/Tls/TlsPackage.cs` (M)
   - `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs` (M)
   - `src/DataCluster.StartupPanel.Api/Program.cs` (M)
   - `src/DataCluster.StartupPanel.Api/wwwroot/index.html` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/FakeStartupDocker.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/FakeBootstrapPasswordClient.cs` (A)
   - `src/tests/DataCluster.StartupPanel.UnitTests/EtcdBootstrapClientTests.cs` (A)
   - `src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/SeedEnvTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/SeedSpecBuilderTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/EtcdPasswordTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/PanelReadyTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs` (M)
   - `src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs` (M)
   - `deploy/startup-panel/docker-compose.yml` (M)
   В `arch/`/`src/`/`deploy/`/`docker/` больше ничего нет. Отдельно `git diff --name-status 9efb693 -- docs/superpowers/2026-12-20-etcd-gateway/stage-9` — только допустимые артефакты stage-9: `M .../stage-9/plan.md` (точечные правки плана после рабочей базы, если есть), `A .../stage-9/review.md`, отчёты задач `task-0-report.md`…`task-4-report.md` (если лид их добавит); `stage-1`…`stage-8` — не трогать: `git diff --name-only 9efb693 -- docs/superpowers/2026-12-20-etcd-gateway/stage-1 docs/superpowers/2026-12-20-etcd-gateway/stage-2 docs/superpowers/2026-12-20-etcd-gateway/stage-3 docs/superpowers/2026-12-20-etcd-gateway/stage-4 docs/superpowers/2026-12-20-etcd-gateway/stage-5 docs/superpowers/2026-12-20-etcd-gateway/stage-6 docs/superpowers/2026-12-20-etcd-gateway/stage-7 docs/superpowers/2026-12-20-etcd-gateway/stage-8` — пусто. Неизменность чужих областей этапом 9 (этап 10 уже в рабочей базе `9efb693`, поэтому его изменения не считаются диффом этапа 9): `git diff --name-only 9efb693 -- src/DataCluster.EtcdNode.* src/DataCluster.AdminPanel.* src/DataCluster.Shared.Core src/DataCluster.Shared.Etcd src/DataCluster.Shared.Metrics src/DataCluster.Shared.Tls docker deploy/etcd deploy/tls frontend arch/etcdnode arch/adminpanel arch/startup-panel/01-module.md arch/startup-panel/02-api.md arch/startup-panel/05-deployment.md src/DataCluster.StartupPanel.Core/Zip src/DataCluster.StartupPanel.Core/PasswordHasher.cs src/DataCluster.StartupPanel.Core/StartupDefaults.cs src/DataCluster.StartupPanel.Core/StartupParameters.cs src/DataCluster.StartupPanel.Core/StartupParametersStore.cs src/DataCluster.StartupPanel.Core/Docker/IStartupDocker.cs src/DataCluster.StartupPanel.Core/Docker/ContourDocker.cs src/DataCluster.StartupPanel.Core/Docker/ContourCleanup.cs src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs src/tests/DataCluster.EtcdNode.IntegrationTests src/tests/DataCluster.EtcdNode.UnitTests src/tests/DataCluster.AdminPanel.UnitTests src/tests/DataCluster.AdminPanel.IntegrationTests` — пусто (код AdminPanel уже в базе; этап 9 его не меняет); `git diff --check` — без ошибок; `git status --short` — только чужой untracked `src/.idea/` (не коммитить), план/ревью/отчёты stage-9 и перечисленные файлы.
2. **Канон и код (grep):**
   - `grep -n 'внутренний клиентский серт etcdnode\|InternalClientCertPem\|очищается по завершении прогона' arch/startup-panel/04-tls-zip.md` — 3 признака; `grep -n 'https://host.docker.internal:<host-port>/api/etcd/password\|любой иной не-200 HTTP-ответ\|сетевые/TLS-ошибки\|HostIp=127.0.0.1\|очищается из памяти панели' arch/startup-panel/03-startup-process.md` — все признаки; `grep -n 'вопрос 8\.4\|вопрос 8\.5\|БЕЗ host-портов' arch/startup-panel` — пусто;
   - `grep -n 'HostIp\|HostPort.*0\|NormalizeHostIp' src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs src/DataCluster.Shared.Docker/Engine/DockerEngine.cs` — `PortMap` с `HostIp`, запись `HostIp`, `HostPort=""` для 0, `NormalizeHostIp` в inspect; `grep -n 'new PortMap(8080, 0, "127.0.0.1")\|new PortMap(ApiContainerPort, HostPort: 0, HostIp: BootstrapHostIp)' src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs src/tests/DataCluster.StartupPanel.UnitTests/SeedEnvTests.cs` — непусто; `grep -n 'Ports: \[\]' src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` — пусто;
   - `grep -n 'InternalClientCn\|WithInternalClient\|InternalClientCertPem' src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs src/DataCluster.StartupPanel.Core/Tls/TlsPackage.cs src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — определение/поля/вызов; `grep -n 'ETCDNODE_BOOTSTRAP_CA_PEM\|ETCDNODE_API_TLS_CLIENT_CERT\|ETCDNODE_API_TLS_CLIENT_KEY' src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` — 3 ключа; `grep -rn 'ETCDNODE_ETCD_PASSWORD\|ETCDNODE_BOOTSTRAP_CA_KEY' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'` — пусто; `grep -rn 'EtcdPassword\|BootstrapCaKeyPem\|BootstrapClientKeyPem' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'` — только свойство/проверка/вызов API/поля без `Console`/`ILogger` со значением (проверить чтением всех совпадений); `grep -rn 'Console.Write\|ILogger' src/DataCluster.StartupPanel.Core/Bootstrap src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — не должно быть логирования пароля/PEM (в оркестраторе логгера нет вовсе);
   - `grep -n 'EtcdPassword\|All' src/DataCluster.StartupPanel.Core/State/StepIds.cs` — 13 id в `All`, `EtcdPassword` между `SeedCreate` и `EtcdInit`; `grep -n '13 шагов\|13-й\|13 шага' src/DataCluster.StartupPanel.Core/State/StepIds.cs src/DataCluster.StartupPanel.Core/State/StartupRunState.cs src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs src/DataCluster.StartupPanel.Api/Program.cs src/DataCluster.StartupPanel.Api/wwwroot/index.html` — есть; `grep -rn '12 шагов\|12 шага\|12-го шага' src/DataCluster.StartupPanel.Core src/DataCluster.StartupPanel.Api --include='*.cs' --include='*.html'` — пусто;
   - `grep -n 'EtcdPasswordAsync\|PostPasswordAsync\|ClearBootstrap\|SetBootstrap\|WithInternalClient' src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — шаг после `SeedCreateAsync`, вызов API, `WithInternalClient`, `SetBootstrap`, `ClearBootstrap` в начале и в `finally`; `grep -n 'RemoteCertificateNameMismatch\|CustomRootTrust\|BootstrapClientCertPem\|contourTls.CaPem' src/DataCluster.StartupPanel.Core/Bootstrap/EtcdBootstrapClient.cs` — все признаки; `grep -n '400\|409\|BadRequest\|Conflict' src/DataCluster.StartupPanel.Core/Bootstrap` — коды не хардкодятся как успех (успех только `200`);
   - `grep -n 'extra_hosts\|host.docker.internal:host-gateway\|127.0.0.1:5080:8080\|docker.sock' deploy/startup-panel/docker-compose.yml` — есть; `grep -nE '^[[:space:]]*restart:' deploy/startup-panel/docker-compose.yml` — пусто (exit 1; проверяется ключ сервиса, комментарий шапки `# … restart-политики НЕТ …` не считается); `grep -n 'RestartPolicy: "no"' src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs` — 2 (обе перегрузки); `grep -n 'Task.Delay\|AddSeconds' src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs` — только существующие `StartupDefaults.ThresholdsNodeBootSec`/`LoopsScanIntervalSec`, новых чисел/констант нет;
   - тесты: `grep -n 'All_MatchesThirteenStepCanon\|EtcdPassword' src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs` — 13-й шаг и 7 новых кейсов; `grep -n 'WithInternalClient_' src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs` — 4 теста; `grep -n 'Env_CarriesBootstrapCaAndInternalClientCert\|Env_WithoutInternalClientCertOrKey' src/tests/DataCluster.StartupPanel.UnitTests/SeedEnvTests.cs` — 2 теста; `grep -n 'RunFailureAfterTlsSettings_ClearsBootstrap\|store.Bootstrap.Should().BeNull' src/tests/DataCluster.StartupPanel.UnitTests/BootstrapTlsTests.cs` — очистка; `grep -n 'EtcdPassword_HttpRejected\|EtcdPassword_UnreachableUntilDeadline\|EtcdPassword_UnreachableThenAccepted\|EtcdPassword_NonLoopbackPublication\|EtcdPassword_MultipleLoopbackBindings\|EtcdPassword_MissingLoopbackBinding' src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs` — 6 методов (первый Theory на 2 кода = 7 кейсов); `grep -c '\[Fact\]' src/tests/DataCluster.Shared.Docker.UnitTests/Engine/PortBindingsTests.cs` — 3; `grep -c '\[Fact\]' src/tests/DataCluster.StartupPanel.UnitTests/EtcdBootstrapClientTests.cs` — 6 и `grep -c '\[InlineData' src/tests/DataCluster.StartupPanel.UnitTests/EtcdBootstrapClientTests.cs` — 3 (итого 9 тест-кейсов: 6 Fact + Theory на 3 InlineData; строка `[Theory]` отдельно не считается); `git diff 9efb693 -- src | grep -E '^\+.*(TODO|FIXME)'` — пусто; `git diff 9efb693 -- src | grep -E '^\+.*(skip|Skip|Ignore)'` — пусто (кроме имён существующих `Skip`-методов, проверить чтением).
3. **Сборка:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet build src/DataCluster.slnx -c Release > /tmp/datacluster-stage9-checks/gate-build-release.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-build-release.log
   ```
   — 0 ошибок, 0 предупреждений (`TreatWarningsAsErrors=true`), `EXIT=0`.
4. **Юнит-серии** (отдельными командами, `--no-build`, после сборки; для каждой — свой лог и `EXIT=$?`; env-префикс — литерально перед `dotnet`):
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests/DataCluster.Shared.Etcd.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Etcd.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.UnitTests/DataCluster.EtcdNode.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.EtcdNode.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Core.UnitTests/DataCluster.Shared.Core.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Core.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Docker.UnitTests/DataCluster.Shared.Docker.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Docker.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests/DataCluster.Shared.Metrics.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.Shared.Metrics.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.UnitTests/DataCluster.AdminPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.AdminPanel.UnitTests.log
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.StartupPanel.UnitTests/DataCluster.StartupPanel.UnitTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-unit-DataCluster.StartupPanel.UnitTests.log
   ```
   Ожидаемые счётчики: Shared.Etcd 126, EtcdNode 511, Shared.Core 70, Shared.Docker **85**, Shared.Metrics 28, AdminPanel **122**, StartupPanel **154**. Фактический вывод .NET 11 (MTP) — одна строка `Passed!  - Failed:     0, Passed: N, Skipped:     0, Total: N, Duration: ... - <dll> (net11.0)` и `EXIT=0`; в каждом логе ровно одна строка результата `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` (`Passed = Total = 126/511/70/85/28/122/154`, `Failed: 0`, `Skipped: 0`); строк `Failed!`/`Passed!` с иными числами нет:
   `grep -nE '^(Passed|Failed)!' /tmp/datacluster-stage9-checks/gate-unit-*.log` — ровно по одной строке `Passed!` на лог с ожидаемыми числами.
5. **E2ePrepare:**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet run --project src/tests/DataCluster.E2ePrepare -c Release > /tmp/datacluster-stage9-checks/gate-e2eprepare.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-e2eprepare.log
   ```
   — три образа (`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`, `datacluster/adminpanel:dev`), строки `[PHASE]` с таймингом, `EXIT=0`; образы собираются на хосте из publish-артефактов (без `COPY src/`/sdk-стадии), prepare ничего не запускает (после него нет контейнеров/сетей/томов контура); `docker image inspect` подтверждает три образа.
6. **Интеграционные серии (регрессия на свежем Release; код EtcdNode/AdminPanel не менялся, но `Shared.Docker` изменён):**
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests/DataCluster.EtcdNode.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-integration-etcdnode.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-integration-etcdnode.log
   ```
   — `Passed! - Failed: 0, Passed: 93, Skipped: 0, Total: 93`, `EXIT=0`; артефакты фикстур в `/tmp/datacluster-etcdn-it-*`, `-etcdl-it-*`, `-etcds-it-*`, `-etcdn-services-*`, `-etcdm-it-*`; после серии own-only проверка `docker ps -a`/`docker network ls`/`docker volume ls` — объектов прогона нет (чужие `some-postgres`/`some-redis` не трогать; как на этапе 8, анонимные тома sentinel-контейнера — только own-only после фиксации в отчёте).
   ```
   NUGET_HTTP_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-http-cache NUGET_PLUGINS_CACHE_PATH=/tmp/datacluster-stage9-checks/nuget-plugins-cache NUGET_SCRATCH=/tmp/datacluster-stage9-checks/nuget-scratch DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests/DataCluster.AdminPanel.IntegrationTests.csproj -c Release --no-build > /tmp/datacluster-stage9-checks/gate-integration-adminpanel.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/gate-integration-adminpanel.log
   ```
   — `Passed! - Failed: 0, Passed: 9, Skipped: 0, Total: 9`, `EXIT=0`; артефакты телеметрии в `/tmp/datacluster-*` по фикстуре; зачистка/проверка отсутствия объектов прогона. Серии — строго по очереди, после каждой дождаться финальной строки и зачистить.
7. **Полный приёмочный прогон стартовой панели (обязательный гейт трека 8→9, решение пользователя 2026-12-24).** Все артефакты — в `/tmp/datacluster-stage9-checks/accept/`, журнал — `commands.log`; env-префикс литерально при docker-командах; `NET="dc-net-stage9-accept-$(date +%s)"` — уникальное имя сети; `PROJECT=datacluster-stage9-accept`. Выполнять на выделенном чистом docker-хосте; чужие контейнеры/тома не трогать.
   - **7.1. Предусловие/подъём compose.** До `compose up` снять отсортированные precheck-списки: `DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker ps -a --format '{{.Names}}' | sort > /tmp/datacluster-stage9-checks/accept/precheck-containers.sorted.txt`, `DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker volume ls --format '{{.Name}}' | sort > /tmp/datacluster-stage9-checks/accept/precheck-volumes.sorted.txt`, `DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker network ls --format '{{.Name}}' | sort > /tmp/datacluster-stage9-checks/accept/precheck-networks.sorted.txt`; `grep -nE '^(etcd-node-|etcd-seed|adminpanel$|startup-panel$)' /tmp/datacluster-stage9-checks/accept/precheck-containers.sorted.txt`, `grep -nE '^(etcd-node-|etcd-seed)' /tmp/datacluster-stage9-checks/accept/precheck-volumes.sorted.txt`, `grep -nE '^dc-net-stage9-accept' /tmp/datacluster-stage9-checks/accept/precheck-networks.sorted.txt`, `lsof -nP -iTCP:5080 -sTCP:LISTEN`, `lsof -nP -iTCP:7080 -sTCP:LISTEN` (5080 — панель, 7080 — adminpanel из декларации §6.1) — все пусты (grep exit 1). Если найдено что-либо своё/живой контур/занятый порт — НЕ трогать, остановиться и доложить лиду; `ContourCleanup` удаляет контуры по префиксам независимо от сети, запуск без проверки уничтожит живой контур. Поднять:
     ```
     DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage9-accept up -d > /tmp/datacluster-stage9-checks/accept/compose-up.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/accept/compose-up.log
     ```
     Ожидание `EXIT=0`, контейнер `startup-panel` running. Доступность: `timeout 30 bash -c 'until curl -fsS http://127.0.0.1:5080/api/startup -o /tmp/datacluster-stage9-checks/accept/get-startup-initial.json; do sleep 1; done'`; `curl -fsS http://127.0.0.1:5080/ -o .../panel-index.html`; `grep -n 'id="etcd-password"' .../panel-index.html` и `grep -n 'type="password"' .../panel-index.html` — поле без эха есть; `curl -fsS -X POST -H 'Content-Type: application/json' -d '{}' http://127.0.0.1:5080/api/check -o .../check.json` — `docker.ok=true`, оба образа `present=true` (проверка docker-соединения и образов).
   - **7.2. Параметры и запуск.** `PUT /api/startup` с `network=$NET`, `nodeCount=3`, `tlsMode=Generate`, `password=panel-secret`, `etcdPassword=etcd-secret`, docker unix `unix:///var/run/docker.sock`; `GET /api/startup` → `grep -n '"etcdPassword":"etcd-secret"'`, `nodeCount=3`; ответ 200. До старта запустить фоновые сборщики телеметрии (managed job, не блокировать):
     ```
     mkdir -p /tmp/datacluster-stage9-checks/accept/live
     touch /tmp/datacluster-stage9-checks/accept/live/collect.flag
     DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker events --since "$(date -u +%Y-%m-%dT%H:%M:%SZ)" --format '{{json .}}' > /tmp/datacluster-stage9-checks/accept/live/docker-events.jsonl 2>&1 &
     echo $! > /tmp/datacluster-stage9-checks/accept/live/events.pid
     ( LIVE=/tmp/datacluster-stage9-checks/accept/live; while [ -f "$LIVE/collect.flag" ]; do
         if DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker inspect --format '{{json .}}' etcd-seed > "$LIVE/seed-inspect-latest.json" 2>/dev/null; then
           DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker logs etcd-seed > "$LIVE/seed-logs-latest.txt" 2>&1 || true
           if [ ! -s "$LIVE/seed-running-inspect.json" ] && python3 -c 'import json,sys; d=json.load(open(sys.argv[1])); d=d[0] if isinstance(d,list) else d; p=(d.get("NetworkSettings") or {}).get("Ports") or {}; b=p.get("8080/tcp") or []; assert (d.get("State") or {}).get("Running") is True; assert len(b)==1 and b[0].get("HostIp")=="127.0.0.1" and str(b[0].get("HostPort","")).isdigit() and int(b[0]["HostPort"])>0' "$LIVE/seed-inspect-latest.json"; then
             DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker port etcd-seed > "$LIVE/seed-running-port.tmp" 2>&1 || true
             if grep -Eq '^8080/tcp -> 127\.0\.0\.1:[0-9]+$' "$LIVE/seed-running-port.tmp"; then
               cp "$LIVE/seed-inspect-latest.json" "$LIVE/seed-running-inspect.json"
               mv "$LIVE/seed-running-port.tmp" "$LIVE/seed-running-port.txt"
             fi
           fi
         fi
         sleep 0.25
       done ) > /tmp/datacluster-stage9-checks/accept/live/seed-watcher.log 2>&1 &
     echo $! > /tmp/datacluster-stage9-checks/accept/live/seed-watcher.pid
     ```
     Watcher seed обновляет `seed-inspect-latest.json`/`seed-logs-latest.txt`, пока контейнер есть; `docker inspect --format '{{json .}}'` печатает **единичный JSON-объект** (не массив), python в проверке дополнительно разворачивает `[0]`, если получил массив. Running-снимок `seed-running-inspect.json`/`seed-running-port.txt` создаётся один раз и только когда `State.Running == true`, в `NetworkSettings.Ports` есть ровно один биндинг `8080/tcp` с `HostIp == "127.0.0.1"` и `HostPort > 0`, а `docker port` выводит `8080/tcp -> 127.0.0.1:<порт>`; после создания running-снимок не перезаписывается (exited-состояние может попасть только в latest-файлы и на проверку §7.3 не влияет). Проверить, что оба running-файла реально созданы до удаления seed (`test -s`), иначе — дефект телеметрии. При завершении приёмки `rm .../collect.flag` и `kill "$(cat .../seed-watcher.pid)" "$(cat .../events.pid)"` (дождаться завершения). Запустить старт:
     ```
     curl -fsS -X POST http://127.0.0.1:5080/api/start -o /tmp/datacluster-stage9-checks/accept/start.json -w '%{http_code}' > /tmp/datacluster-stage9-checks/accept/start.status
     ```
     Ожидание `202`, `start.json` `run=Running`. Опрос `GET /api/state` порциями не более 30 с (`timeout 30 bash -c 'while true; do curl -fsS http://127.0.0.1:5080/api/state > .../accept/state-latest.json; grep -q "\"run\":\"Completed\"\|\"run\":\"Failed\"" ... && break; sleep 1; done'`, повторять не более 20 раз = 600 с; при `Running` дольше 5 мин — немедленно онлайн-анализ логов по TESTS.md §2, прогон не останавливать и не перезапускать); сохранять промежуточные состояния `state-<n>.json`. При переходе шага > 60 с (например, ожидание managed/panel) автоматически снять `docker logs`/`inspect` всех контейнеров прогона в `accept/live/phase-<step>-*.log/.json` и записать строку `[PHASE] step=<id> elapsed=<sec>s` в `commands.log` (обязательно даже на зелёном прогоне). Успех: `run=Completed`, `len(steps)==13`, id в каноническом порядке, все `state=Ok`; JSON-проверка `python3` (не grep по кириллице): `state-completed.json` не содержит `etcd-secret`/`panel-secret`; шаг `etcd-password` `Ok`, detail «пароль etcd принят seed»; `etcd-init`, `managed-nodes`, `panel-ready`, `seed-exit`, `seed-remove`, `verify` — `Ok`. При `Failed` — НЕ перезапускать; сохранить контейнеры/логи/состояние для анализа, доложить лиду, разобрать причины по логам; повторный прогон — только после письменного анализа всех причин и согласия (AGENTS.md).
   - **7.3. Live-проверка публикации seed и состава.** Пока seed работал, watcher сохранил не перезаписываемый running-снимок `seed-running-inspect.json`/`seed-running-port.txt` (создаётся только при `State.Running == true`, непустом loopback-биндинге `8080/tcp` и строке `docker port` `8080/tcp -> 127.0.0.1:<порт>`) и логи `seed-logs-latest.txt`; оба running-файла должны существовать и быть непустыми (`test -s ...`) до удаления seed. `seed-running-inspect.json` — единичный JSON-объект (`docker inspect --format '{{json .}}'`), python-разбор допускает и массив (`d[0]`). Python-проверка по объекту: `State.Running == true`; `NetworkSettings.Ports` содержит только ключ `8080/tcp`; ровно один биндинг `HostIp == "127.0.0.1"`, `HostPort` — целое > 0 (фактический динамический порт; не литерал); других портов у seed нет; `HostConfig.PortBindings["8080/tcp"]` (если присутствует) не содержит публикаций вне loopback; `seed-running-port.txt` показывает `8080/tcp -> 127.0.0.1:<тот же порт>`; `Config.Hostname` = `etcd-seed`, `Name` = `/etcd-seed`. Если watcher не успел сохранить running-снимок — это дефект телеметрии приёмки: зафиксировать, не выдавать за проверенное (повторять прогон нельзя без анализа). Логи seed (`seed-logs-latest.txt`): проверить отсутствие секретов и PEM командой `grep -nE 'etcd-secret|panel-secret|PRIVATE KEY' /tmp/datacluster-stage9-checks/accept/live/seed-logs-latest.txt` — пусто (exit 1); проверить приём пароля и переключение доверия точными фактическими сообщениями EtcdNode: `grep -n 'etcd auth: пароль предложен (значение не логируется)' /tmp/datacluster-stage9-checks/accept/live/seed-logs-latest.txt` — непусто (ожидается ровно 1 строка) и `grep -nE 'BOOTSTRAP_WRITE: записано ключей: [0-9]+; доверие API переключено на CA контура' /tmp/datacluster-stage9-checks/accept/live/seed-logs-latest.txt` — непусто (ожидается ровно 1 строка); при отсутствии любой из строк — дефект/лог не подтверждает бутстрап (не подменять другими словами). После `Completed`: `docker ps -a` — нет `etcd-seed`; `etcd-node-1`, `etcd-node-2`, `etcd-node-3` — running в сети `$NET`; `adminpanel` — running, docker-health `healthy`; у managed-узлов нет host-публикаций: `docker inspect -f '{{json .NetworkSettings.Ports}}' etcd-node-1 etcd-node-2 etcd-node-3` — пусто (`{}`/`null`), `docker inspect -f '{{json .HostConfig.PortBindings}}'` — пусто/null; `etcd-seed` отсутствует, значит публикация снята остановкой/удалением; `docker port etcd-seed` — ошибка «no such container» (running-снимок при этом сохраняет снятую привязку для §7.3). Проверить auth etcd на живом узле:
     ```
     DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker exec etcd-node-1 etcdctl --endpoints=http://127.0.0.1:2379 get /etcd/config > /tmp/datacluster-stage9-checks/accept/etcd-no-auth.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/accept/etcd-no-auth.log
     DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker exec etcd-node-1 etcdctl --endpoints=http://127.0.0.1:2379 --user=root:etcd-secret get /etcd/config > /tmp/datacluster-stage9-checks/accept/etcd-with-auth.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/accept/etcd-with-auth.log
     ```
     Ожидание: без кредов — ненулевой exit и auth-ошибка (без пароля в логе); с `root:etcd-secret` — `EXIT=0` и JSON `/etcd/config` с `nodes:3` (пароль — тестовый, артефакт не коммитить). Проверить `adminpanel` health: `docker inspect -f '{{.State.Health.Status}}' adminpanel` = `healthy`.
   - **7.4. Повторный старт (`already-running`).** Зафиксировать `docker ps -aq --no-trunc` контейнеров контура до повтора, `POST /api/start` (202), опрос до `Completed` ≤30 с порциями; `state-repeat.json`: `run=Completed`, steps 13, `already-running` Ok, detail содержит «уже запущен»/«уже запущено» (точная ветвь по `ContourHealth` — «Контур уже запущен — действий не требуется»), остальные шаги `Pending` (кроме `docker-check`/`already-running` — `docker-check` Ok, `already-running` Ok; шаги 3–13 Pending); контейнеры контура не пересозданы: множества ID до/после совпадают; `etcd-seed` отсутствует; `api` не вызывается (unit-тесты; в состоянии `etcd-password` Pending); bootstrap в памяти панели очищен (unit; повторный старт не генерирует новый).
   - **7.5. Export.** `curl -fsS http://127.0.0.1:5080/api/export -o accept/export.zip`; `unzip -l accept/export.zip` — ровно 7 записей: `settings.json`, `tls/ca.pem`, `tls/ca.key`, `tls/server.crt`, `tls/server.key`, `tls/client.crt`, `tls/client.key`; распаковать в `accept/exported/`; JSON `settings.json` содержит `"etcdPassword":"etcd-secret"`, `"network":"$NET"`, `"nodeCount":3`; `grep -Rna 'datacluster-bootstrap-ca\|InternalClient\|BOOTSTRAP_CA_KEY\|bootstrap' accept/exported` — пусто (бутстрап-материал и runtime-внутренний клиент в ZIP не входят; `tls/client.crt` — install-клиент CN `seed` по канону 04 §2, это не бутстрап-клиент); `tls/ca.key` присутствует; `server.crt` SAN содержит `host.docker.internal`/`127.0.0.1` (проверить `openssl x509 -in exported/tls/server.crt -noout -ext subjectAltName`).
   - **7.6. Телеметрия и self-stop.** До удаления снять `docker logs startup-panel > accept/panel-logs.txt` и `docker inspect startup-panel > accept/panel-inspect.json`, логи/inspect `etcd-node-1..3`, `adminpanel` в `accept/contour-*.log/.json`; проверить отсутствие секретов и PEM в `panel-logs.txt`: `grep -nE 'etcd-secret|panel-secret|PRIVATE KEY|BEGIN CERTIFICATE' accept/panel-logs.txt` — пусто (exit 1); в `state-*.json` — нет паролей (см. 7.2); `panel-inspect.json` — порт только `127.0.0.1:5080:8080`, volume docker.sock, `restart` нет, `extra_hosts` host-gateway есть. `curl -fsS -X POST http://127.0.0.1:5080/api/stop -o accept/stop.json` (200 `{"stopping":true}`); дождаться `exited` контейнера `startup-panel` ≤30 с (`timeout 30 bash -c 'until [ "$(docker inspect -f "{{.State.Status}}" startup-panel)" = "exited" ]; do sleep 1; done'`); проверить, что `etcd-node-1..3` и `adminpanel` по-прежнему running/healthy (stop панели контур не тронул); записать `commands.log` с итогами фаз.
   - **7.7. Зачистка own-only и ассерт чистоты.** После успешных проверок удалить только созданное прогоном: `docker compose -f deploy/startup-panel/docker-compose.yml -p datacluster-stage9-accept down --remove-orphans` (удалит остановленный startup-panel и compose-сеть); затем точные имена контура `etcd-node-1..3`, `adminpanel`, их тома `etcd-node-1-data`…`etcd-node-3-data`, `etcd-node-1-snapshots`…`etcd-node-3-snapshots`, сеть `$NET` (контейнеры `docker rm -f <точное имя>`, тома `docker volume rm <точное имя>` с проверкой 404, сеть `docker network rm "$NET"`; `etcd-seed`/его тома уже удалены панелью — если остались, это дефект прогона, удалить own-only и разобрать). Снять отсортированные пост-списки: `DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker ps -a --format '{{.Names}}' | sort > /tmp/datacluster-stage9-checks/accept/post-containers.sorted.txt`, `DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker volume ls --format '{{.Name}}' | sort > /tmp/datacluster-stage9-checks/accept/post-volumes.sorted.txt`, `DOCKER_CONFIG=/tmp/datacluster-stage9-checks/docker-config DOCKER_HOST=unix:///Users/demakaev/.docker/run/docker.sock docker network ls --format '{{.Name}}' | sort > /tmp/datacluster-stage9-checks/accept/post-networks.sorted.txt`; выполнить три явных попарных сравнения: `diff -u /tmp/datacluster-stage9-checks/accept/precheck-containers.sorted.txt /tmp/datacluster-stage9-checks/accept/post-containers.sorted.txt`, `diff -u /tmp/datacluster-stage9-checks/accept/precheck-volumes.sorted.txt /tmp/datacluster-stage9-checks/accept/post-volumes.sorted.txt`, `diff -u /tmp/datacluster-stage9-checks/accept/precheck-networks.sorted.txt /tmp/datacluster-stage9-checks/accept/post-networks.sorted.txt` — для каждого пустой вывод и `EXIT=0`; отдельно grep наших имён/префиксов и сети `$NET` — пусто; `lsof -nP -iTCP:5080 -sTCP:LISTEN`, `lsof -nP -iTCP:7080 -sTCP:LISTEN` — пусто; чужие `some-postgres`/`some-redis` и их тома не тронуты. Упавший сценарий сохраняет контейнеры/сети/логи для разбора (не удалять до анализа). После успешной зачистки остановить фоновые watcher/events (kill pid, дождаться завершения); артефакты разбора оставить в `/tmp/datacluster-stage9-checks/accept/` для ревью (в репозиторий не коммитить).
8. **Зачистка/наблюдения:** после каждой серии дождаться финальной строки и зачистить; упавший сценарий сохраняет контейнеры/тома/сети для разбора; повторный запуск упавшего теста — только после анализа логов и формулировки причин (AGENTS.md/TESTS.md §5); о нестабильном тесте — доклад лиду и запись в план отдельным пунктом (TASKS.md §7, TESTS.md §5). Любая фаза > 60 с — автосбор логов/inspect и строка `[PHASE]` в `commands.log` (даже на зелёном прогоне). Телеметрия — до любого удаления контейнеров.
9. **Бюджеты/секреты/TODO/скипы:** новых численных бюджетов нет (в `StartupOrchestrator` только `StartupDefaults.ThresholdsNodeBootSec`=100 и `LoopsScanIntervalSec`=5; в `EtcdBootstrapClient.Timeout` — те же `ThresholdsNodeBootSec`; ожидания команд приёмки ≤30 с); `EtcdPassword`, `BootstrapCaKeyPem`, `BootstrapClientKeyPem`, `InternalClientKeyPem`, PEM не попадают в `detail`/`lastError`/логи панели (grep и фактические артефакты); `detail` шага `etcd-password` — фиксированные строки/HTTP-код/безопасный `lastError`; во всех логах одна строка `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` с ожидаемыми числами (126/511/70/85/28/122/154; 93; 9), `EXIT=0`, строк `Failed!`/иных чисел нет; `git diff 9efb693 -- src | grep -E '^\+.*(TODO|FIXME)'` — пусто; `git diff --check` — без ошибок.
10. **Ревью:** план принят до правок; после правок — ревью diff; любая правка после апрува аннулирует его; код-ревью — на каждую задачу и этап целиком (TASKS.md §7).

## 7. Риски, откат, телеметрия и непроверенное

1. **Эфемерный host-port через Docker API (`HostPort=""`, `HostIp="127.0.0.1"`) и чтение фактического порта из inspect.** Docker Engine должен при создании контейнера с `PortBindings["8080/tcp"] = [{HostIp:"127.0.0.1", HostPort:""}]` выделить свободный порт на хосте и показать его в `NetworkSettings.Ports["8080/tcp"][0].HostPort`. Планировщиком это не проверялось на живом Docker (только чтение; unit-тесты задачи 1 проверяют сериализацию запроса/разбор inspect). Обнаружение: живой приёмочный прогон §6 п.7.3 (`seed-running-inspect.json`, `seed-running-port.txt`, `docker events`) и `etcd-password` шаг; если Docker не принимает `HostPort=""`, не выделяет порт или inspect отдаёт пустой порт — прогон падает/шаг не находит привязку, разобрать лог Docker/панели, не подменять loopback на `0.0.0.0` и не вводить самодельный выбор порта из диапазона (канон требует динамический свободный; любой архитектурный обход — только через лида/пользователя и правку плана/канона).
2. **Достижимость `host.docker.internal` → host loopback из контейнера панели.** Канон `05-deployment.md` §2 задаёт `extra_hosts: host.docker.internal:host-gateway`; на Docker Desktop (macOS, окружение проекта) хост-шлюз обычно достигает loopback-порта хоста. На Linux `host-gateway` — адрес docker-моста, и публикация `127.0.0.1:<port>` на хосте может быть недостижима с этого адреса; для `tcp://`/`ssh://` Docker-подключения к удалённому хосту `host.docker.internal` панели вообще указывает на её локальный хост, а не на удалённый Docker-хост. Обнаружение: живой прогон §6 п.7.2/7.3 — `etcd-password` получает `Unreachable` до дедлайна, в `detail`/логах `connection refused`/таймаут, seed при этом принял подключение? нет. Митигация: следовать канону (не добавлять панель в сеть ДЦ, не менять публикацию); при недостижимости на целевом окружении зафиксировать точную причину и доложить лиду — это инфраструктурное ограничение/вопрос канона, не повод ослаблять loopback-only или менять тесты. `tcp`/`ssh` docker-подключения и удалённый Docker-хост вне приёмочного гейта этапа 9 (см. §7 п.11).
3. **Серверный серт seed проверяется бутстрап-клиентом по CA контура, а временный CA — только для клиентского серта панели.** Если перепутать CA (доверять bootstrap CA серверу или install CA клиенту), mTLS упадёт: при доверии bootstrap CA сервер получит `RemoteCertificateChainErrors` (install-серт подписан install CA), а seed отклонит клиент, если тот подписан не временным CA. Митигация: `EtcdBootstrapClient` строит `X509Chain` только с `contourTls.CaPem` (install CA) + проверяет `RemoteCertificateNameMismatch`; `BootstrapClientCertPem` (CN seed, временный CA) идёт только клиентским сертом; seed получает `ETCDNODE_BOOTSTRAP_CA_PEM` (публичный временный CA) и install `ETCDNODE_API_TLS_*`. Обнаружение: unit-тесты `EtcdBootstrapClientTests`/`TlsGeneratorTests` (цепочка/CN/подпись) и живой прогон §6 п.7.2/7.3 (шаг `etcd-password` Ok, `etcd-init`/`managed-nodes` идут дальше). Непроверенное планировщиком: живой mTLS-handshake будет проверен только в §6 п.7; полные E2E §6.2 — этап 13.
4. **Внутренний клиентский серт CN `etcdnode` и раздача пароля managed-узлам.** Без `ETCDNODE_API_TLS_CLIENT_CERT/KEY` seed-лидер не сможет пройти `/api/etcd/*` managed-узлов после переключения доверия на CA контура (CN `etcdnode`), и `EtcdInit`/`ManagedNodes` упадут по таймауту `nodeBootSec`; старый install `client.crt` CN `seed` для этого не подходит. Митигация: `WithInternalClient` + env `SeedSpecBuilder` + тесты `WithInternalClient_*`/`SeedEnvTests`; живой прогон §6 п.7.2/7.3 проверяет `Completed` и auth etcd. Если реальный seed не принимает серт/не выпускает доверие — разобрать логи seed/managed до любого изменения контракта EtcdNode (он вне этапа).
5. **Секреты в памяти/логах.** `EtcdPassword` передаётся только телом HTTP; `BootstrapCaKeyPem`/`BootstrapClientKeyPem` не попадают в env seed; `detail`/`lastError` не содержат пароль/PEM; `BootstrapTlsPackage` очищается в `finally` любого прогона. Runtime-install-пакет (`TlsPackage`: CA key, server key, client key, panel key, internal client key) по аналогии с этапами 1–8 живёт только в памяти панели до перезапуска процесса/нового `tls-settings` (это не ZIP и не диск; см. `04-tls-zip.md` §1); `etcdPassword` входит в `settings.json` ZIP открытым текстом по канону (не дефект). Обнаружение: `EtcdBootstrapClientTests` (ошибки без пароля/тела), `BootstrapTlsTests`/`PanelReadyTests` (очистка bootstrap), grep §6 п.2, фактические `panel-logs.txt`/`state-*.json` §6 п.7.6 (grep секретов пуст). Остаточные сокеты/логи тестовых прогонов в `/tmp` — вне репозитория; не коммитить артефакты с тестовыми паролями.
6. **Ложная зелень фейков.** `FakeStartupDocker` теперь держит seed в `running` до `CompleteSeedBootstrap()` (вызывается только принятым `FakeBootstrapPasswordClient`); старые тесты, ожидавшие мгновенный `exited`, обновлены. Если фейк начнёт сразу создавать managed/выходить, тесты шага `etcd-password`/отказов станут тавтологичными; ревьюер проверяет, что при 400/409/сети до `CompleteSeedBootstrap` managed/admin не появляются, а `EtcdPassword_HttpRejected_*`/`Unreachable*`/`NonLoopback*`/`MultipleLoopback*`/`Missing*` остаются красными без логики задачи. Живой Docker/seed проверяется только §6 п.7.
7. **Длительность/бюджеты.** Новых численных бюджетов нет; `EtcdPassword_UnreachableThenAccepted_RetriesWithinDeadline` ждёт один production-интервал 5 с (не `sleep` в тесте) — `WaitFinishedAsync` 10 с достаточно; при медленном CI возможен таймаут 10 с, причина — реальный интервал `scanIntervalSec`; не увеличивать бюджет без согласования (AGENTS.md), разобрать по логам в любом случае. Полный приёмочный прогон с N=3 может занять до нескольких минут (каждый шаг ≤100 с); ожидания агента порциями ≤30 с, фазы >60 с — автосбор `[PHASE]`; мониторинг каждые 2 мин (TESTS.md §1), при >5 мин — онлайн-анализ логов (TESTS.md §2). Полный прогон выполняется на свежем Release один раз; повторный — только после анализа причины/согласия.
8. **Интеграционные серии.** EtcdNode.IntegrationTests (93) и AdminPanel.IntegrationTests (**9**, включая discovery этапа 10 в рабочей базе) — регрессия на объединённом HEAD после мержа этапа 10; этап 9 их код не меняет, но `Shared.Docker` изменён (`PortMap.HostIp`, inspect) — регрессия обязательна. Ожидаемые длительности: EtcdNode ~4–5 мин (baseline этапа 8), AdminPanel — по факту; серии строго последовательно, после каждой own-only зачистка/ассерт чистоты. Если интеграционный тест вне области падает (например, инфраструктура Docker/NuGet/тома sentinel) — зафиксировать тест/команду/коммит/ошибку/артефакты, не чинить вне задачи, доложить лиду (AGENTS.md); если падение вызвано этапом 9 — разобрать и исправить в рамках этапа с обновлением плана/ревью.
9. **NuGet/registry/Docker-инфраструктура.** При недоступности `api.nuget.org`/registry/прав — `/tmp`-обход по AGENTS.md (временный NuGet-конфиг/`NUGET_PACKAGES`, кэши в `/tmp`), без изменения версий/пакетов/репозитория; факт и причину — в отчёт. Внешние образы — из `192.168.0.1:5000`; локальные `datacluster/*:dev` в registry не пушить; `E2ePrepare` собирает на хосте и упаковывает только артефакты. Недоступность ресурса и в апстриме — остановиться, зафиксировать лог, доложить лиду.
10. **Разрушение живого контура при приёмке/ошибка зачистки.** `ContourCleanup` удаляет `etcd-node-*`/`etcd-seed`/точное `adminpanel` и тома по префиксам независимо от сети; поэтому §6 п.7.1 — обязательный precheck отсутствия любых таких контейнеров/томов/сети и слушателя 5080. При наличии — ничего не трогать, доложить лиду. Зачистка после успеха — own-only по точным именам/префиксам прогона; чужие `some-postgres`/`some-redis` не трогать; ассерт чистоты — три попарных `diff -u` отсортированных `precheck-*.sorted.txt`/`post-*.sorted.txt` (пусто, `EXIT=0`) + grep. Упавший прогон сохраняет контейнеры/тома/сеть/логи для разбора (не удалять до анализа/согласия). В репозиторий артефакты не коммитить.
11. **Непроверенное планировщиком:** фактические счётчики после реализации (база 131/82 взята из принятого `stage-8/review.md:30`; новые считаны по атрибутам тестов; сборка/тесты/Prepare/интеграции/приёмка планировщиком НЕ запускались — разрешены только читающие команды); реальное выделение Docker эфемерного `HostPort=""` и его видимость в inspect; достижимость `host.docker.internal` из контейнера панели на текущем Docker-хосте (macOS Docker Desktop ожидаемо; Linux/удалённый Docker — риск 2); живой mTLS seed по временному CA/CN `seed` и внутреннему CN `etcdnode` (полный прогон §6 п.7); поведение seed при реальном bootstrap/managed-составе; браузерный UI-драйвер (UI проверяется HTTP/HTML, как этап 8, и существующими unit-тестами; новых UI-элементов нет); docker-подключения `tcp`/`ssh` (форма и `/api/check` вне этапа 9; bootstrap-маршрут для удалённого Docker не определён каноном); AdminPanel IntegrationTests на текущем хосте (планировщиком не запускались; актуальный baseline после этапа 10 — 9 тестов, подтверждено `stage-10/post-merge-report.md:16,96,143` и подсчётом 9 `[Fact]` по файлам `DataCluster.AdminPanel.IntegrationTests`); интеграционные покрытия §6.2 и финальная приёмка всей задачи — этап 13.

**Откат/необратимость:** этап 9 не меняет формат etcd-ключей, ZIP и данные на диске; изменения обратимы откатом диффа задач 0–4 (git revert коммитов этапа в ветке `feat-etcd-gateway`). Временные контейнеры/тома/сети приёмки удаляются own-only; живые чужие объекты не затрагиваются. Если живой seed/контейнеры оставлены упавшим прогоном — они сохраняются для анализа, затем удаляются теми же точными именами после согласия; панель настроек на диске не хранит (только память процесса), поэтому её перезапуск/удаление не теряет данных контура (контур продолжает работать, кроме seed-контейнера, который выведен/удалён штатно). Пароль etcd в контуре не переживает полный перезапуск без панели — это штатное свойство спеки §3.4, не требует отката.

## 8. Открытые вопросы

Открытых вопросов к пользователю нет: целевое поведение этапа 9 задано спекой §3.3, §3.4, §3.6, §4.2, §6.2, §6.3, §7 и принятым каноном `arch/etcdnode/**`, `arch/startup-panel/**`; решение пользователя 2026-12-24 о полном приёмочном прогоне панели после этапа 9 в треке 8→9 зафиксировано в `stage-8/plan.md:1728-1774`, `stage-8/review.md:9-11` и перенесено сюда (§6 п.7). Выявленные неоднозначности канона (политика retry/коды шага 7, URL/доверие серверного серта, необходимость runtime-серта CN `etcdnode` для seed-лидера, момент очистки bootstrap) закрываются задачей 0 spec-first до кода; они не меняют идею спеки и контракт EtcdNode. Если ревью плана увидит в задаче 0 противоречие спеке/канону EtcdNode — исправить формулировку плана до старта кода; спорное решение передаёт лид пользователю (TASKS.md §4–§6).

## 9. Передача этапам 10–13

- **Этап 10 (AdminPanel: подключение и discovery).** Не зависит от кода этапа 9; входные точки API из декларации `/settings/services/adminpanel/env/ADMINPANEL_API__ENDPOINTS__*` уже пишет seed (этапы 3/7), `extra_hosts` и bootstrap-клиент этапа 9 к AdminPanel отношения не имеют; `arch/adminpanel/**` не менялся.
- **Этап 11 (AdminPanel: данные через API).** Потребляет секции `/api/admin-panel/*` (этапы 4–6, приняты); `arch/adminpanel/**`, `src/DataCluster.AdminPanel.*` этапом 9 не менялись; конфликтов по файлам нет.
- **Этап 12 (харнесс в роли seed).** Не использует StartupPanel/её bootstrap-клиент; контракт временного CA/бутстрап-серта (этап 8) и приём `POST /api/etcd/password` (этапы 3–7) уже реализованы; этап 9 добавляет только потребление этих контрактов панелью. Харнесс задаёт пароль/ключи напрямую (спека §6.1), его правки — отдельный этап.
- **Этап 13 (интеграция и приёмка).** Покрытия спеки §6.2 целиком: аутентификация etcd без кредов/с валидным паролем; бутстрап пароля через временный CA, создание root, раздача managed, переключение на CA контура; секции/CN/401/403/404; discovery и хранение последнего списка; чтение ключей панелью; панель не ходит в etcd; отсутствие docker-restart у managed и надзор. Полный приёмочный прогон стартовой панели (трек 8→9) уже выполнен в задаче 4 этого этапа по решению пользователя 2026-12-24 — этап 13 не заменяет его и вправе переиспользовать артефакты/процедуру §6 п.7 для финальной приёмки всей задачи; живые интеграционные покрытия §6.2 (включая негативные сценарии seed/секретов) остаются задачей этапа 13. Из этапа 9 потребляются: `EtcdBootstrapClient`/`IBootstrapPasswordClient` (как образец), `SeedSpecBuilder` env-контракт (3 новых ключа), `PortMap` с `HostIp/0`, `StartupOrchestrator` с 13 шагами, `FakeStartupDocker` с реальной последовательностью seed, `deploy/startup-panel/docker-compose.yml` с `extra_hosts`. Артефакты приёмочного прогона — `/tmp/datacluster-stage9-checks/accept/` (не в репозитории; после мержа задачи зачистить по TASKS.md §3).

## 10. Самопроверка плана

- [x] **Спека → задачи:** §3.3 п.2–5, §3.4, §3.6, §4.2, §6.2 (бутстрап/панель), §6.3, §7 этап 9 — покрыты задачами 0–4; §7 этапы 10–13 и §1.3 вне объёма — явно исключены; таблица §4 не оставляет пунктов без задачи/вне-объёма.
- [x] **Буквальная исполнимость:** все пути существуют на базе чтения `ffff77d` (StartupPanel/EtcdNode/Shared.Docker не затронуты мержем этапа 10) или явно создаются (28 путей §6 п.1 считаются от рабочей базы `9efb693`); новые классы/сигнатуры объявлены в §3.3/задачах и совпадают между Consumers/Produces; номера строк базовые, для изменяемых после предыдущих задач — текстовые якоря; порядок задач 0→1→2→3→4 не оставляет несобираемых состояний (после задачи 2 сигнатура `BuildEnv` и фикстуры обновлены вместе; после задачи 3 фейки/тесты обновлены вместе). Сниппеты используют существующие пространства имён/using; при реализации исполнитель сверяет компиляцию.
- [x] **TDD-фазы:** у задач 0–3 названы красные проверки/ожидаемые ошибки компиляции/поведения и зелёные команды с точными счётчиками (85, 137, 154); негативные/граничные сценарии перечислены и покрыты тестами; тесты не спят/не используют фиксированный `sleep` (один production-интервал 5 с в retry-тесте оговорён в §7 п.7); существующие тесты не ослаблены, счётчики согласованы (§3.4, §6 п.4).
- [x] **Гейты:** Release-сборка, 7 юнит-серий (126/511/70/85/28/122/154), `E2ePrepare` (три образа), интеграционные серии (93/9), полный приёмочный прогон панели (precheck → compose → старт с паролем → live loopback/13 шагов → проверки/auth → повторный старт → export → self-stop/контур жив → own-only зачистка/ассерт чистоты) — измеримы командами/ожидаемыми значениями; телеметрия/[PHASE]/логи в `/tmp/datacluster-stage9-checks/`; фейл-путь сохраняет объекты для анализа.
- [x] **Границы/риски:** перечислены все файлы/коммиты (28 путей), что не трогать (EtcdNode/AdminPanel/Shared.* кроме Docker/deploy-etc/frontend/чужие планы), риски с последствием/обнаружением/митигацией, откат, непроверенное; решения канона вынесены в задачу 0, а не зашиты молча в код.
- [x] **Чистота формулировок:** в плане нет `TBD`, «заполняется» как статуса раздела, «разобраться по месту»; все требования привязаны к спеке/канону; ссылки и имена файлов согласованы между разделами (проверено grep по документу при финализации).
