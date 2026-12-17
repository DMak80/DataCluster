# DataCluster: веб-панель старта и etcd как единая точка правды конфигурации

Дата: 2026-12-17. Ветка: `feat-datacluster-startup`.
Основание: `draft.md` (решения согласованы с заказчиком).

## 1. Цель и границы

**Цель.** Сделать управляемый старт DataCluster на проде: веб-панель старта
(контейнер на `127.0.0.1:5080`, доступ к docker, вне сети ДЦ) сама поднимает
etcd-контур: создаёт сеть, генерирует TLS, создаёт seed-контейнер etcdNode с
параметрами; seed инициализирует etcd (настройки, декларация состава, серт
API), доводит managed-состав и самовыводится; панель отслеживает остановку,
удаляет seed-контейнер и проверяет работающие etcdNode. Etcd — единая точка
правды конфигурации: seed пишет свой env-конфиг в `/settings/**`,
managed-узлы читают его из etcd и применяют изменения на лету.

**Входит:**

- arch-first правки канона `arch/etcdnode`: контракт `/settings/**`,
  расширение `/workers/api_tls/etcdnode` полем `client_ca_pem`, поведение
  seed (member-list check, инициализация, запись настроек и `/etcd/config`),
  чтение конфигурации managed-узлами из etcd с live-применением, минимальный
  env; новый компонент `arch/startup-panel/`;
- код `DataCluster.EtcdNode.App/Core`: модель настроек, загрузка/запись в
  etcd, watcher, bootstrap seed'а, минимальный env managed-узлов, порядок
  старта; тесты;
- новый модуль `DataCluster.StartupPanel.Api/Core` + `wwwroot`;
  Dockerfile/образ `datacluster/startup-panel:dev`, compose
  `127.0.0.1:5080:8080` + docker.sock;
- панель: форма (сеть — дефолт `datacluster-contour`, N — дефолт 3, TLS —
  генерация или импорт ZIP), одна кнопка «Старт», online-статусы шагов,
  «Стоп» (только панель), «уже запущено», при ошибке — полная зачистка и
  старт заново, без логина, настройки только в памяти + ZIP;
- тесты и приёмочный прогон.

**Не входит:** swarm/multi-host (roadmap), S3-цель DR-слепков (позже создаёт
админ-панель), другие воркеры и админ-панель, редактирование
порогов/циклов/слепков (только админ-панель), автосохранение настроек
панели, логин/доступ из сети, миграция существующих установок.

**Критерий достижения:** на чистом docker-хосте «Старт» поднимает контур
(сеть, seed, N managed-узлов, вывод и удаление seed, healthy контур);
повторный «Старт» при живом контуре — «уже запущено»; при ошибке — полная
зачистка.

## 2. Требования прод-старта

- Docker-хост; панель и seed имеют доступ к docker (`unix:///var/run/docker.sock`).
- Одна сеть контура на установку; имя вводит оператор (дефолт
  `datacluster-contour`); host-публикаций у контура нет.
- Образ `datacluster/etcdnode:dev` (фиксирован, в форме не показывается);
  образ панели `datacluster/startup-panel:dev`.
- TLS per-install: CA `datacluster-install-ca`; серверный серт SAN
  `etcdnode`, `etcd-seed`, `etcd-node-1..7`, `localhost`,
  `host.docker.internal`, `127.0.0.1`; клиентский серт для `/api`.
- N (managed-узлов) — параметр старта, дефолт 3.
- Пороги/циклы/слепки в панели не редактируются — всегда дефолты канона.
- Настройки панели хранятся только в памяти; перенос — ZIP (export/import).
- Панель доступна только на `127.0.0.1:5080`, без логина.

## 3. Etcd как единая точка правды конфигурации

### 3.1. Ветка `/settings/**`

Значения — строки, по ключу на параметр:

```
/settings/mode                                  docker            # сейчас только docker
/settings/docker/hosts/<i>/name                 <name>
/settings/docker/hosts/<i>/endpoint             <endpoint>
/settings/docker/network                        <сеть контура>
/settings/docker/image                          datacluster/etcdnode:dev
/settings/docker/tls/ca                         <PEM>
/settings/docker/tls/cert                       <PEM>
/settings/docker/tls/key                        <PEM>
/settings/docker/ssh/key                        <PEM>
/settings/docker/ssh/fingerprint                <sha256>
/settings/etcdnode/thresholds/nodeBootSec       100
/settings/etcdnode/thresholds/nodeDeadSec       300
/settings/etcdnode/thresholds/healthIntervalSec 15
/settings/etcdnode/loops/scanIntervalSec        5
/settings/etcdnode/loops/keepaliveSec           5
/settings/etcdnode/loops/watchdog/enabled       true
/settings/etcdnode/loops/watchdog/multiplier    2
/settings/etcdnode/loops/watchdog/checkIntervalSec 15
/settings/etcdnode/snapshots/intervalMin        60
/settings/etcdnode/snapshots/minIntervalSec     5
/settings/etcdnode/snapshots/retryIntervalSec   300
/settings/etcdnode/snapshots/timeoutSec         30
/settings/etcdnode/snapshots/retentionFiles     3
/settings/etcdnode/snapshots/retentionObjects   3
/settings/etcdnode/snapshots/maintenanceIntervalMin 60
```

`/settings/swarm/**` — задел на будущее (в этой задаче не реализуется).

### 3.2. Существующие ключи

- `/workers/api_tls/etcdnode` — JSON серверного серта API; расширяется полем
  `client_ca_pem` (CA клиентских сертов для mTLS).
- `/etcd/config` — декларация `{"nodes":N,"created_unix":T}`; N по умолчанию 3.
- `/s3/clusters/<C>/*` — при старте не создаются; админ-панель создаёт позже,
  после чего DR-слепки идут автоматически.

### 3.3. Писатели и читатели

- **Seed (единственный bootstrap-писатель):** после старта etcd читает
  member list; если в нём есть другие члены — штатная остановка, ничего не
  пишет; если он один — пишет отсутствующие ключи `/settings/**`,
  `/workers/api_tls/etcdnode` (cert/key/client_ca) и `/etcd/config`.
  Существующие ключи не перезаписывает.
- **Managed/external агенты:** конфигурацию читают из etcd (при отсутствии —
  env-фоллбек), следят за `/settings/**` и применяют изменения на лету:
  пороги/циклы/слепки — сразу; docker-транспорт/образ — при следующей
  операции; серт API — по канону рестартом (`POST /api/restart`).
- **Минимальный env контейнера:** `ETCD_ARGS` + `ETCDNODE_ROLE`; имя узла —
  hostname. Всё остальное — из etcd. `ETCDNODE_API_ADVERTISE_URL`
  вычисляется как `https://<имя узла>:8080`.

## 4. Изменения канона `arch/`

- `arch/etcdnode/00-etcd-contract.md` — раздел `/settings/**` (ключи,
  форматы, писатель/читатели, инварианты), `client_ca_pem` в
  `/workers/api_tls/etcdnode`, seed как bootstrap-писатель.
- `arch/etcdnode/01-agent.md` — минимальный env, конфигурация из etcd,
  live-применение, порядок старта (etcd → member check → инициализация → API).
- `arch/etcdnode/02-snapshots.md` — параметры из `/settings/etcdnode/snapshots`.
- `arch/etcdnode/04-placement.md` — docker-настройки из `/settings/docker`.
- `arch/etcdnode/05-membership.md`, `06-node-supervision.md`, `07-api.md`,
  `08-operability.md`, `processes/*` — ссылки на настройки, bootstrap seed'а,
  применение на лету.
- Новый `arch/startup-panel/README.md` — компонент панели: контейнер,
  `127.0.0.1:5080`, docker-доступ, шаги старта, ZIP, отсутствие хранения
  данных, «Стоп» только панели.
- `arch/README.md` — панель в составе; `arch/roadmap/infrastructure.md` —
  swarm/multi-host (уже есть), внешний порт админ-панели (уже есть).

## 5. Изменения кода EtcdNode

- Модель настроек и парсер/писатель: `/settings/**` (строки, дефолты канона).
- `EtcdNodeOptions.Load`: seed — из env; managed/external — из etcd (после
  старта локального etcd), env-фоллбек при отсутствии ключей.
- Watcher `/settings/**`: live-применение порогов/циклов/слепков.
- Bootstrap seed'а: member-list check; запись отсутствующих
  `/settings/**`, `/workers/api_tls/etcdnode` (+`client_ca_pem`),
  `/etcd/config`.
- `EtcdNodeSpecBuilder`/`RenderAgentEnv`: минимальный env managed-узла
  (`ETCD_ARGS`, `ETCDNODE_ROLE=managed`); имя — hostname.
- API TLS: чтение `/workers/api_tls/etcdnode` (cert/key/client_ca) с
  env-фоллбеком.
- Тесты: парсер/писатель настроек, решения seed, минимальный env, live-apply,
  чтение API-ключа; интеграционные сценарии обновляются.

## 6. Веб-панель старта

- Модуль: `DataCluster.StartupPanel.Api` (Web) + `DataCluster.StartupPanel.Core`
  + `wwwroot` (основа — `StartupPanel` из pg, переработанная под DataCluster).
- Форма: сеть (дефолт `datacluster-contour`), N (дефолт 3), TLS — генерация
  или импорт ZIP. Остальное — фиксированные дефолты.
- API: `GET/PUT /api/startup`, `GET /api/state`, `POST /api/start`,
  `POST /api/stop`, `GET /api/export`, `POST /api/import`.
- Шаги «Старта» (online-статусы): проверка docker/образов → «уже запущено?» →
  очистка при повторе → создание сети → TLS/настройки → создание seed →
  инициализация etcd → создание N managed-узлов → вывод seed → удаление seed →
  проверка (N работающих etcdNode, seed удалён).
- Seed-контейнер: `etcd-seed`, фиксированный образ, сеть из формы,
  минимальный env + все настройки (env `ETCDNODE_*`) + N + TLS PEM,
  docker.sock, временные данные (удаляются), без host-портов.
- «Уже запущено»: сеть существует и в ней есть работающие etcdNode —
  сообщение, без действий.
- Ошибка шага — удалить всё созданное и позволить повторный «Старт».
- «Стоп» — self-stop контейнера панели; контур не трогает.
- ZIP: все настройки + сертификаты отдельными файлами; логина нет; настройки
  только в памяти (без volume).

## 7. Развёртывание панели

- `docker/startup-panel/Dockerfile` — publish панели на хосте, в образ только
  артефакты; образ `datacluster/startup-panel:dev` (локальный, в registry не
  кладётся).
- `deploy/startup-panel/docker-compose.yml` — сервис панели:
  `127.0.0.1:5080:8080`, docker.sock, без сети ДЦ (панель её создаёт сама).
- Сборка панели — отдельным шагом подготовки (publish + docker build),
  аналогично `DataCluster.E2ePrepare`.

## 8. Тесты и приёмка

- Юнит: парсер/писатель `/settings/**`, решения seed (member check,
  инициализация), минимальный env, live-apply; панель — state machine
  (fake docker), ZIP roundtrip, TLS (SAN/CN), дефолты формы.
- Интеграция EtcdNode: обновлённые сценарии (конфиг из etcd, минимальный env,
  bootstrap seed).
- Приёмка: свежий Release build → юниты → prepare (образы etcdNode и панели) →
  интеграция → подъём панели compose → `POST /api/start` → статусы шагов →
  контур (N работающих etcdNode, seed удалён) → повторный start «уже
  запущено» → `POST /api/stop` → полная зачистка контура и панели, остатков
  нет. Без скипов; порты динамические; телеметрия до удаления.

## 9. Этапы и параллельность

- **Этап 1 — канон и код EtcdNode.** Сначала `arch/` по разделу 4, затем код
  и тесты по разделу 5. Критерий: канон без противоречий; Release-сборка,
  юнит- и интеграционные серии зелёные.
- **Этап 2 — панель и её развёртывание.** `arch/startup-panel`, модуль панели,
  Dockerfile/compose, юнит-тесты панели; сборка образа.
- **Этап 3 — приёмка и документация.** README/AGENTS обновления, полный
  приёмочный прогон (панель → контур → вывод/удаление seed → повтор/стоп →
  зачистка).

**Граф зависимостей:** 1 → 2 → 3 (канон/код до панели; панель до приёмки).
**Параллельность:** не применяется — одна цепочка, общий контракт и единый
приёмочный прогон.
