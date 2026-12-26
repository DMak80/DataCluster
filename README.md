# DataCluster

Система управления инфраструктурой данных. Текущее состояние:

- **EtcdNode** — агент etcd-узла и оркестратор etcd-контура установки
  (seed-бутстрап, доводка managed-состава по декларации
  `PUT /api/etcd/config {"nodes":N}`, надзор, DR-слепки в S3, mTLS API);
- **StartupPanel** — веб-панель старта контура на чистом docker-хосте;
- **AdminPanel** — панель администрирования etcd-контура (управляемый
  сервис EtcdNode, контейнер `adminpanel-<идентификатор установки>`).

Архитектура — [arch/README.md](arch/README.md); канон компонентов —
[arch/etcdnode/README.md](arch/etcdnode/README.md),
[arch/startup-panel/README.md](arch/startup-panel/README.md),
[arch/adminpanel/README.md](arch/adminpanel/README.md).

## Структура репозитория

- `src/DataCluster.EtcdNode.App`, `src/DataCluster.EtcdNode.Core` — агент узла;
- `src/DataCluster.StartupPanel.Api`, `src/DataCluster.StartupPanel.Core` — панель старта;
- `src/DataCluster.AdminPanel.Api`, `src/DataCluster.AdminPanel.Core`,
  `src/DataCluster.AdminPanel.Etcd` — админ-панель (API, модель, etcd-слой);
- `frontend/` — SPA админ-панели (React/Vite);
- `src/Shared.*` — общие библиотеки (Core, Docker, Etcd, Metrics, Tls);
- `src/tests/*` — юнит- и интеграционные тесты, `DataCluster.E2ePrepare`;
- `docker/etcdnode/`, `docker/startup-panel/`, `docker/adminpanel/` — образы
  узла, панели старта и админ-панели;
- `deploy/etcd/` — развёртывание seed-узла (docker-compose + env-пример);
- `deploy/startup-panel/` — развёртывание панели старта (docker-compose);
- `deploy/tls/` — per-install TLS-пакет (`gen.sh`);
- `arch/` — канон (источник истины).

## Сборка и тесты

```bash
# Release-сборка
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo

# все юнит-серии (7 проектов; после сборки)
for p in Shared.Core Shared.Docker Shared.Etcd Shared.Metrics EtcdNode StartupPanel AdminPanel; do
  DOTNET_CLI_UI_LANGUAGE=en dotnet test "src/tests/DataCluster.$p.UnitTests" \
    -c Release --no-build --nologo
done

# SPA админ-панели
(cd frontend && npm ci && npm run test && npm run typecheck && npm run build)

# подготовка статики E2E: publish на хосте + образы etcdnode/startup-panel/adminpanel
# (probe-образ etcd берётся из локального registry 192.168.0.1:5000)
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release

# две интеграционные серии (после prepare; нужен локальный owns3:dev из ../OwnS3)
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.AdminPanel.IntegrationTests \
  -c Release --no-build --nologo
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests \
  -c Release --no-build --nologo
```

Предупреждения = ошибки (`TreatWarningsAsErrors=true`); версии пакетов
централизованы в `Directory.Packages.props`. Локально собираемые образы
(`datacluster/etcdnode:dev`, `datacluster/startup-panel:dev`,
`datacluster/adminpanel:dev`) в registry не кладутся.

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
#   (etcd-seed, etcd-node-<i>-<n>) внутри единой docker-сети контура

# 5. Доводка состава: PUT /api/etcd/config {"nodes":N} по mTLS (клиентский
#    серт seed, https://etcd-seed:8080); seed выводится автоматически после
#    достижения состава (arch/etcdnode/processes/d-seed-lifecycle.md)

# Проверки — из контейнера в этой же сети: `docker exec etcd-seed etcdctl …`
# (или docker run с curl в сети контура); API — только по mTLS
# (--cacert/--cert/--key с клиентским сертом)
```

Гашение: удалить managed-контейнеры `etcd-node-<i>-<n>` и их тома,
`docker compose down`, сеть контура, каталог `DATA_DIR`, `etcd.env`.

## Панель старта

Веб-панель стартует контур установки целиком (сеть, TLS, seed, managed-узлы,
вывод/удаление seed, админ-панель) и проверяет результат по 13 шагам;
механика старта —
[arch/startup-panel/03-startup-process.md](arch/startup-panel/03-startup-process.md),
эндпоинты — [arch/startup-panel/02-api.md](arch/startup-panel/02-api.md).

```bash
# 1. Образы (publish на хосте, артефакты в образ; оба образа контура)
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release

# 2. Подъём панели (только http://127.0.0.1:5080, без логина; сеть контура
#    панель создаёт сама — в compose её нет)
docker compose -f deploy/startup-panel/docker-compose.yml up -d

# 3. Параметры (сеть, N=3, режим TLS, пароль панели, docker unix/tcp/ssh) и старт
curl -X PUT -H 'Content-Type: application/json' \
  -d '{"network":"datacluster-contour-<guid>","nodeCount":3,"tlsMode":"Generate",
       "password":"<пароль>","etcdPassword":"<пароль etcd>",
       "docker":{"connectionType":"Unix","endpoint":"unix:///var/run/docker.sock"}}' \
  http://127.0.0.1:5080/api/startup
curl -X POST http://127.0.0.1:5080/api/start
# поллинг состояния прогона и статусов 13 шагов
curl http://127.0.0.1:5080/api/state
```

- После старта панель поднимает `adminpanel` (управляемый сервис EtcdNode) и
  переходит в `Completed` только при здоровом контуре.
- Повторный старт при живом контуре отвечает «уже запущено»; при живых узлах
  и отсутствующей панели повторный старт ремонтирует `adminpanel`.
- `GET /api/export` — ZIP: `settings.json` (сеть, N, режим TLS, пароль,
  docker-подключение) и 6 файлов `tls/` (`ca.pem`, `ca.key`, `server.crt`,
  `server.key`, `client.crt`, `client.key`); настройки панель держит только
  в памяти (без volume), перенос — export/import.
- Импорт ZIP восстанавливает настройки и серты; повторный старт поднимает
  новый контур из импортированного пакета.
- `POST /api/stop` — панель завершает сама себя (self-stop), контур не
  трогает.

## Админ-панель

Контейнер `adminpanel-<идентификатор установки>` управляется EtcdNode по декларации
`/settings/services/adminpanel`; отдельного compose нет. Доступ —
`https://<docker-host>:7080` (серт самоподписанный: `curl -k` либо
предупреждение браузера), вход — пароль, заданный в форме старта. Страницы:
Обзор, etcd, Воркеры, Алерты. Штатные операции: «Поддерживать N»
(декларация состава), рестарт узла, просмотр effective-config; проверка
сертов клиентов — read-only. Редактирование `/settings/**` из панели не
входит — `arch/roadmap/infrastructure.md` `t04-adminpanel-settings`. Канон —
[arch/adminpanel/README.md](arch/adminpanel/README.md).

## Конфигурация и зачистка

**Etcd — источник конфигурации.** Seed записывает конфигурацию контура в
`/settings/**`, managed-узлы читают её из etcd и применяют изменения на лету;
панель и env-фоллбек — не источники конфигурации. Ключи и правила —
[arch/etcdnode/00-etcd-contract.md](arch/etcdnode/00-etcd-contract.md) §5 и
[arch/etcdnode/01-agent.md](arch/etcdnode/01-agent.md).

Старт и приёмка выполняются на выделенном docker-хосте: перед стартом
убедиться, что на нём нет чужих контуров `etcd-node-*`/`etcd-seed*`,
контейнеров `adminpanel-<i>` и `startup-panel` — штатная зачистка панели удаляет
ВСЕ объекты по префиксам `etcd-node-`/`etcd-seed`. `POST /api/stop`
останавливает ТОЛЬКО панель; `docker compose … down` убирает панель и её
сеть; контур удаляется отдельной own-only зачисткой:

```bash
# Имена: managed-узлы etcd-node-<i>-<n>, админ-панель adminpanel-<i>
docker rm -f $(docker ps -aq --filter 'name=^/etcd-node-') \
  $(docker ps -aq --filter 'name=^/adminpanel-') \
  $(docker ps -aq --filter 'name=^/etcd-seed')
docker volume rm $(docker volume ls -q --filter 'name=^etcd-node-.*-(data|snapshots)$') \
  $(docker volume ls -q --filter 'name=^etcd-seed')
docker network rm datacluster-contour-<guid>
```
