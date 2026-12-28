# AdminPanel — панель администрирования etcd-контура

Уровень 2. Описание компонента, его обязанностей и границ. Детали — в
документах уровня 3: [01-architecture.md](01-architecture.md) (слои, снапшот,
auth, HTTPS, mTLS), [02-etcd-contract.md](02-etcd-contract.md) (ключи,
модель, мутации), [03-panels.md](03-panels.md) (страницы, DTO, алерты).
Соседние компоненты: [../etcdnode/README.md](../etcdnode/README.md),
[../startup-panel/README.md](../startup-panel/README.md).

## 1. Назначение

**AdminPanel** — панель администрирования etcd-контура установки: не читает
etcd напрямую: данные — через API EtcdNode (ключи, кластерные метаданные,
discovery), декларация состава — через `PUT /api/admin-panel/config`;
останов узла — операция EtcdNode. Контейнер `adminpanel-<i>` — управляемый
сервис EtcdNode по декларации
`/settings/services/adminpanel`, а не отдельный compose-стек.
Runtime-имя контейнера, hostname и network-alias — `adminpanel-<i>`
(тип сервиса `adminpanel`, `<i>` — идентификатор установки; канон
[../etcdnode/README.md](../etcdnode/README.md)).

## 2. Состав

| Документ | Что описывает |
|---|---|
| [01-architecture.md](01-architecture.md) | слои, снапшот, auth, HTTPS, mTLS, отказы, конфигурация, сборка |
| [02-etcd-contract.md](02-etcd-contract.md) | читаемые ключи etcd, модель снапшота, poll, мутации и сбои |
| [03-panels.md](03-panels.md) | REST API, страницы, DTO и алерты контура |

## 3. Границы

- Etcd-контур, агенты `etcdnode` и S3-раздел (`s3worker`, домен
  `/s3/clusters/**`): страницы Обзор, etcd, Воркеры, S3, Алерты.
- Чтение и запись etcd-контура — через API EtcdNode, контракт —
  [02-etcd-contract.md](02-etcd-contract.md); мутации etcd-контура —
  только через API EtcdNode (декларация N, чтение ключей,
  кластерные метаданные), панель в etcd не пишет.
- Канал 1: задание количества по типам, получение адресов/статуса воркеров,
  выбор адреса с failover; панель запрашивает генерацию и проверку серверных
  сертов воркеров через канал 1 и отображает только по-контейнерные факты;
  главный CA и закрытые ключи не отдаются.
- Канал 2: панель читает проекцию `/s3/clusters/**` через
  `POST /api/admin-panel/keys` EtcdNode, мутации выполняет напрямую по `/api/*`
  S3Worker с mTLS CN `adminpanel` на адреса из канала 1; в etcd домена S3
  панель не пишет; алерты `s3-*`.
- Проверка сертов клиентов — read-only: наличие и валидность серверного и
  клиентских сертов; загрузка и удаление сертов в панели нет.
- Вход только по паролю; HTTPS на публикации `7080` (внутри контейнера
  `8080`); mTLS к агентам клиентским сертом из env контейнера.

Вне границ: кластеры данных, шарды, HA, резервное копирование, Kafka,
Valkey, пробы Patroni/SQL; редактирование `/settings/**` из UI;
локальный dev-стенд панели. Загрузка и удаление сертов в панели по-прежнему
нет.

## 4. Ключевые решения

- Данные etcd-контура и проекция S3 — API EtcdNode (канал 1); мутации
  S3-домена — API S3Worker (канал 2), снапшот в памяти
  ([02-etcd-contract.md](02-etcd-contract.md) §1).
- Авторизация — cookie-сессия, вход по паролю; хэш пароля и TLS-материал
  панели — из env контейнера ([01-architecture.md](01-architecture.md) §4).
- SPA React/Vite, REST API — [03-panels.md](03-panels.md).
- Образ `datacluster/adminpanel:dev` — локальный; серт панели создаёт
  старт-панель ([../startup-panel/README.md](../startup-panel/README.md)),
  клиентский серт — EtcdNode
  ([../etcdnode/README.md](../etcdnode/README.md)), доставляется панели
  через env (этап 2/7).
