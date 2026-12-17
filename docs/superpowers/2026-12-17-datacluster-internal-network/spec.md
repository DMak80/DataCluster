# DataCluster: только внутренняя docker-сеть, без host-портов

Дата: 2026-12-17. Ветка: `feat-datacluster-internal-network`.
Основание: `draft.md` (цель согласована с заказчиком).

## 1. Цель и границы

**Цель.** Убрать из DataCluster управление host-портами: весь контур работает только внутри одной docker-сети установки по внутренним DNS-именам; наружу (на хост) не публикуется ни один порт managed-узлов, seed и API. Механизм portalloc (выделение и учёт host-портов, клэйм, диапазон портов) удаляется из канона, кода, конфигурации и тестов.

**Входит:**

- канон `arch/etcdnode`: размещение, membership, надзор, конфигурация агента, API, эксплуатация, процессы/енумы — без host-публикаций и portalloc;
- код `DataCluster.EtcdNode.App/Core` и общих библиотек: managed-контейнеры без port bindings; удаление portalloc-хранилища/клэйма/диапазона; health-пробы по имени узла в сети; env-рендеринг и `GET /api/config` без `portRange`; соответствующие юнит- и интеграционные тесты;
- `deploy/etcd` и документация: без `ETCDNODE_DOCKER__PORT_RANGE_*`;
- проверка: интеграционный прогон и приёмочный подъём seed → 3 managed → вывод seed → гашение без host-портов.

**Не входит:**

- multi-host/Swarm (overlay-сеть с DNS между хостами) — роадмап;
- выдача портов наружу для сервисов будущих воркеров — отдельная задача/роадмап;
- внешний порт админ-панели — отдельная доработка;
- новые компоненты и модули;
- миграция существующих установок: production-установок DataCluster нет, стенд пересоздаётся; отдельная миграция portalloc-ключей не делается.

**Критерий достижения цели:** ни один контейнер DataCluster не имеет host-публикаций; в коде, конфигурации и каноне нет portalloc и диапазона портов; весь обмен — по DNS-именам внутри сети; тесты и приёмочный сценарий зелёные.

## 2. Модель сети и адресация

- Одна docker-сеть на установку — `DC_CONTOUR_NETWORK` (bridge, один хост); создаётся до seed; пер-кластерных сетей нет.
- Все узлы — контейнеры этой сети: seed `etcd-seed`, managed `etcd-node-<k>`; DNS-имена — имена контейнеров.
- Host-публикации нет ни у одного контейнера: у managed нет `-p`/PortBindings; `EXPOSE` в образе остаётся только метаданными.
- Порты внутри сети: client `2379`, peer `2380`, API `8080` (https+mTLS). Адреса: `http://etcd-node-<k>:2379`, `http://etcd-node-<k>:2380`, `https://etcd-node-<k>:8080`; seed — аналогично.
- Агент обращается к своему etcd по `http://localhost:2379`; управление docker — через сокет.
- Пробы здоровья и статуса managed-узлов — по DNS-имени `http://etcd-node-<k>:2379` из контейнера агента; `host.docker.internal` для проб не используется.
- Наружного доступа к etcd/API нет; проверки оператора — `etcdctl`/curl из контейнера в сети. Админ-панель позже войдёт в эту же сеть и получит собственный внешний порт отдельной задачей.
- Multi-host/Swarm — overlay-сеть в роадмапе; текущая модель — один хост.

## 3. Канон arch/etcdnode

Изменения по документам:

- **00-etcd-contract**: убрать `/etcd/portalloc` и `/etcd/locks/portalloc` из таблицы ключей, писателей/читателей, инвариантов и перечней; идентификация managed-узлов остаётся по `/etcd/nodes/<k>`.
- **01-agent**: из env-конфигурации убрать `ETCDNODE_DOCKER__PORT_RANGE__*`; вместо «наружу публикует client-порт» — свойство «host-публикаций нет, все адреса — имена сети».
- **04-placement**: managed-узел без host-публикации; порты 2379/2380 — только в сети; убрать portalloc, `PortRange`, занятость портов и клэйм; адресация по именам; тома, флаги etcd, Plain/Swarm-размещение остаются.
- **05-membership**: добавление и вывод без portalloc; `cleanup-orphans` без portalloc.
- **06-node-supervision**: health-проба по `http://etcd-node-<k>:2379`; убрать конвергенцию порта и освобождение portalloc; пересоздание — без публикации.
- **07-api**: `GET /api/config` — группа `docker` без `portRange`.
- **08-operability**: убрать portalloc из списка клэймов/журнала и раздел «смена адресов клиентских публикаций»; бутстрап — без portalloc.
- **README**: обязанности и таблица функций без portalloc/публикаций.
- **processes/a-membership**: шаг `add-learner` без секции portalloc; контейнер создаётся без публикации; порт-ключи не пишутся.
- **processes/b-node-supervisor**: проба по имени; пересоздание без порта; portalloc не освобождается.
- **processes/enums**: формулировки фаз без portalloc.
- **02-snapshots**: убрать `/etcd/portalloc` из перечня не-пульсовых ключей, триггерящих слепок.
- **03-restore**: убрать portalloc из перечня восстанавливаемых ключей.
- **arch/roadmap**: завести (в DataCluster его сейчас нет) и внести отдельные задачи: multi-host/Swarm (overlay с DNS), выдача портов наружу для сервисов будущих воркеров, внешний порт админ-панели.

## 4. Код

**DataCluster.EtcdNode.Core**

- `EtcdNodeSpec` — без `ClientHostPort`; `EtcdNodeInspection` — без host-порта (только размещение и живость).
- Plain- и Swarm-драйверы: контейнер создаётся без `PortMap` (никаких публикаций) и без `extra_hosts host.docker.internal`; `InspectNodeAsync` возвращает только состояние.
- Удаляются `EtcdPortAllocStore`, использование `PortAllocLock`, `EtcdPortAllocHealer`.
- `MembershipProcess`: шаг `add-learner` без секции portalloc и без порт-ключей; `cleanup-orphans` без portalloc; `EtcdNodeSpecBuilder` без порта и без host-advertise.
- `NodeSupervisor` и `EtcdNodeProvisioner`: health/readiness — `http://etcd-node-<k>:2379`; убираются `ProbeHost` и конвергенция порта.

**DataCluster.EtcdNode.App**

- `Options`: убрать `PortRange`, `AdvertisedHost` и env `ETCDNODE_DOCKER__PORT_RANGE__*`, `ETCDNODE_DOCKER__ADVERTISED_HOST`; `RenderAgentEnv` — без них.
- `EtcdStartupChecks`: убрать проверку `PortRange`.
- `EffectiveConfig` / `GET /api/config`: убрать `portRange` и `advertisedHost`.
- `Program`: убрать регистрации portalloc/`PortAllocLock` и лог портов.
- `ReconcileLoop`: без `EtcdPortAllocStore`.

**Общие библиотеки**

- `Shared.Core`: удалить `Planning/PortAllocator` и его тесты (единственный потребитель — EtcdNode).
- `Shared.Etcd`: удалить `Coordination/PortAllocLock`, `Coordination/EtcdPortAllocHealer` и их тесты.
- `Shared.Docker`: generic `PortMap`/`ClientHostPort` остаются как возможность docker API (будущие сервисы/воркеры), но EtcdNode их не использует.

**Docker**

- `docker/etcdnode/Dockerfile`: `EXPOSE 2379 2380 8080` остаётся метаданными; публикаций нет.

**Инвариант:** ни один путь кода EtcdNode не создаёт PortBindings/`-p`; адреса — только DNS-имена; env и `GET /api/config` не содержат диапазона портов и host-advertise.

## 5. Развёртывание и конфигурация

- `deploy/etcd/etcd.env.example`: убрать `ETCDNODE_DOCKER__PORT_RANGE__FROM/TO` и `ETCDNODE_DOCKER__ADVERTISED_HOST`; остальные переменные (сеть, TLS PEM, docker-транспорт, пороги, слепки, `DATA_DIR`, `TLS_DIR`) без изменений; комментарии — без host-портов.
- `deploy/etcd/docker-compose.yml`: убрать `extra_hosts: host.docker.internal` (нужен был только health-пробам по host-порту) и комментарий про `ProbeHost`; сеть `external`, `docker.sock`, TLS, `DATA_DIR`, healthcheck — без изменений.
- `README.md`: убрать окно портов из рецепта; явно указать «наружу портов нет; все адреса — имена в сети»; проверки — `etcdctl`/curl из контейнера в сети.
- `AGENTS.md`: правило динамических портов сохраняется для тестового контура (Testcontainers публикует порты только для тест-харнесса); прод-контур портов на хост не имеет.
- `arch/roadmap`: завести `README.md` и трек с тремя задачами — Swarm/multi-host, порты для сервисов будущих воркеров, внешний порт админ-панели.
- `docker/etcdnode` — без изменений (`EXPOSE` — метаданные).

## 6. Тесты

**Юнит-тесты**

- Удалить тесты удалённых классов: `EtcdPortAllocStoreTests`, `PortAllocLockTests`, `PortAllocatorTests`.
- Обновить ожидания: `GET /api/config` без `portRange` и `advertisedHost`; env без `ETCDNODE_DOCKER__PORT_RANGE__*` и `ETCDNODE_DOCKER__ADVERTISED_HOST`; startup-checks без `PortRange`; `EtcdNodeSpecBuilder` — client advertise только `http://etcd-node-<k>:2379`; пробы — по имени узла.
- Добавить проверку: `ContainerSpec` managed-узла не содержит `PortMap` (публикаций нет).

**Интеграционные тесты**

- Managed-узлы создаются агентом без host-публикаций: тест проверяет по `docker inspect`, что `HostConfig.PortBindings` и `NetworkSettings.Ports` пусты.
- Убрать portalloc-ожидания и окна host-портов; membership и health проверяются внутри сети (`docker exec` etcdctl/curl или контейнер-клиент), адреса — DNS-имена.
- Тестовый харнесс может публиковать порты только своих контейнеров (seed/API) для доступа из процесса теста — динамически, без литералов; это не прод-модель.
- Изоляция сохраняется: GUID-сеть/тома, динамические порты, teardown + ассерт чистоты, телеметрия до удаления.

**Приёмка**

- Подъём seed → 3 managed → вывод seed; проверка отсутствия host-портов у всех контейнеров; `etcdctl`/curl — из контейнера в сети.

## 7. Этапы и параллельность

**Этап 1 — канон и роадмап.** Правки `arch/etcdnode` по разделу 3; создание `arch/roadmap` с тремя задачами (Swarm/multi-host, порты для сервисов будущих воркеров, внешний порт панели). Код не трогается. Критерий: в каноне нет portalloc и host-публикаций; ссылки иерархичны; `grep` по канону чистый.

**Этап 2 — код и тесты.** Правки по разделу 4 и тесты по разделу 6; Release-сборка, юнит- и интеграционные серии зелёные, без скипов; интеграция подтверждает отсутствие `PortBindings` у managed-узлов.

**Этап 3 — развёртывание и приёмка.** `deploy`/env/`README`/`AGENTS.md` по разделу 5; полный приёмочный прогон: build → юниты → prepare → интеграция → seed → 3 managed → вывод seed; проверка отсутствия host-портов; полное гашение и чистота.

**Граф зависимостей:** 1 → 2 → 3 (канон до кода; приёмка после кода и deploy).

**Параллельность:** не применяется. Одна цепочка: общий объект изменения (канон → код → deploy), пересечение по файлам и единый приёмочный прогон.
