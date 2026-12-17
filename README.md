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
- `deploy/etcd/` — развёртывание seed-узла (docker-compose + env-пример);
- `deploy/tls/` — per-install TLS-пакет (`gen.sh`);
- `arch/` — канон (источник истины).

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
