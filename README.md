# DataCluster

Система управления инфраструктурой данных. Текущее состояние: **EtcdNode** —
агент etcd-узла и оркестратор etcd-контура установки (seed-бутстрап,
доводка managed-состава по декларации `PUT /api/etcd/config {"nodes":N}`,
надзор, DR-слепки в S3, mTLS API). Архитектура — [arch/README.md](arch/README.md),
канон компонента — [arch/etcdnode/README.md](arch/etcdnode/README.md).

## Структура репозитория

- `src/DataCluster.EtcdNode.App`, `src/DataCluster.EtcdNode.Core` — агент узла;
- `src/Shared.*` — общие библиотеки (Core, Docker, Etcd, Metrics, Tls);
- `src/tests/*` — юнит- и интеграционные тесты, `DataCluster.E2ePrepare`;
- `docker/etcdnode/` — Dockerfile образа узла;
- `docker/startup-panel/` — Dockerfile образа панели старта;
- `src/DataCluster.StartupPanel.Api`, `src/DataCluster.StartupPanel.Core` — панель старта;
- `deploy/etcd/` — развёртывание seed-узла (docker-compose + env-пример);
- `deploy/startup-panel/` — развёртывание панели старта (docker-compose);
- `deploy/tls/` — per-install TLS-пакет (`gen.sh`);
- `arch/` — канон (источник истины): панель — [arch/startup-panel/README.md](arch/startup-panel/README.md).

## Сборка и тесты

```bash
# Release-сборка
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo

# юнит-тесты (после сборки)
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo

# подготовка стататики E2E (publish + docker-образ datacluster/etcdnode:dev)
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release

# интеграционные тесты (после prepare; нужен локальный owns3:dev из ../OwnS3)
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo
```

Предупреждения = ошибки (`TreatWarningsAsErrors=true`); версии пакетов
централизованы в `Directory.Packages.props`. Локально собираемые образы
(`datacluster/etcdnode:dev`) в registry не кладутся.

## Развёртывание seed-узла

```bash
# 1. TLS-пакет (идемпотентно; ca.pem, server.*, seed.*)
bash deploy/tls/gen.sh

# 2. Сеть контура установки (уникальное имя прогона/инсталляции)
docker network create datacluster-contour-<guid>

# 3. env
cp deploy/etcd/etcd.env.example deploy/etcd/etcd.env
#   заполнить: DC_CONTOUR_NETWORK, DATA_DIR (каталог данных seed),
#   три PEM-переменных ETCDNODE_API_TLS_* из deploy/tls (одной строкой с \n),
#   TLS_DIR=../tls

# 4. Подъём
cd deploy/etcd && docker compose -p datacluster-<guid> --env-file etcd.env up -d
#   наружу портов нет: seed, managed-узлы и API работают только по DNS-именам
#   (etcd-seed, etcd-node-<k>) внутри единой docker-сети контура

# 5. Доводка состава: PUT /api/etcd/config {"nodes":N} по mTLS (клиентский
#    серт seed, https://etcd-seed:8080); seed выводится автоматически после
#    достижения состава (arch/etcdnode/processes/d-seed-lifecycle.md)

# Проверки — из контейнера в этой же сети: `docker exec etcd-seed etcdctl …`
# (или docker run с curl в сети контура); API — только по mTLS
# (--cacert/--cert/--key с клиентским сертом)
```

Гашение: удалить managed-контейнеры `etcd-node-<k>` и их тома,
`docker compose down`, сеть контура, каталог `DATA_DIR`, `etcd.env`.

## Панель старта

Веб-панель стартует контур установки целиком (сеть, TLS, seed, managed-узлы,
вывод/удаление seed) и проверяет результат; механика старта —
[arch/startup-panel/03-startup-process.md](arch/startup-panel/03-startup-process.md),
эндпоинты — [arch/startup-panel/02-api.md](arch/startup-panel/02-api.md).

```bash
# 1. Образы (publish на хосте, артефакты в образ; оба образа: etcdnode и panel)
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release

# 2. Подъём панели (только http://127.0.0.1:5080, без логина; сеть контура
#    панель создаёт сама — в compose её нет)
docker compose -f deploy/startup-panel/docker-compose.yml up -d

# 3. Параметры и старт
curl -X PUT -H 'Content-Type: application/json' \
  -d '{"network":"datacluster-contour","nodeCount":3,"tlsMode":"Generate"}' \
  http://127.0.0.1:5080/api/startup
curl -X POST http://127.0.0.1:5080/api/start
# поллинг состояния прогона и статусов 11 шагов
curl http://127.0.0.1:5080/api/state
```

- Повторный старт при живом контуре отвечает «уже запущено».
- `GET /api/export` — ZIP настроек (`settings.json`) и сертификатов
  (`tls/ca.pem`, `tls/server.*`, `tls/client.*`); настройки панель держит
  только в памяти (без volume), перенос — export/import.
- `POST /api/stop` — панель завершает сама себя (self-stop), контур не
  трогает; после стопа контур останавливается/удаляется руками: контейнеры
  `etcd-node-<k>` и их тома, сеть контура.

**Etcd — источник конфигурации.** Seed записывает конфигурацию контура в
`/settings/**`, managed-узлы читают её из etcd и применяют изменения на лету;
панель и env-фоллбек — не источники конфигурации. Ключи и правила —
[arch/etcdnode/00-etcd-contract.md](arch/etcdnode/00-etcd-contract.md) §5 и
[arch/etcdnode/01-agent.md](arch/etcdnode/01-agent.md).
