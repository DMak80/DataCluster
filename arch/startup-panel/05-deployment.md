# StartupPanel — развёртывание

Уровень 3. Dockerfile, compose и сборка образа (родитель —
[README.md](README.md); модуль — [01-module.md](01-module.md)).

## 1. Образ `datacluster/startup-panel:dev`

`docker/startup-panel/Dockerfile`:

- база — внешний образ локального registry
  `192.168.0.1:5000/mcr.microsoft.com/dotnet/runtime:11.0` (aspnet-образ не
  нужен: publish панели — self-contained и включает ASP.NET Core runtime);
- сборка publish — НА ХОСТЕ, в образ — ТОЛЬКО артефакты:
  `ARG STARTUP_PANEL_PUBLISH_DIR` → `COPY` publish-вывода в
  `/opt/startup-panel/`; sdk-стадий и копирования исходников НЕТ;
- `ENV ASPNETCORE_URLS=http://0.0.0.0:8080`, `EXPOSE 8080`;
- CMD — бинарник publish-вывода;
- запуск от root (доступ к `docker.sock` — root-группа сокета);
- образ ЛОКАЛЬНЫЙ (`:dev`) — в registry НЕ класть.

## 2. Compose `deploy/startup-panel/docker-compose.yml`

Сервис `startup-panel`:

| Параметр | Значение |
|---|---|
| `container_name` | `startup-panel` (адресат self-stop) |
| `image` | `datacluster/startup-panel:dev` (дефолт; в compose — `${DC_IMAGE_TAG:-dev}`) |
| `ports` | `127.0.0.1:5080:8080` (единственная публикация) |
| `volumes` | `/var/run/docker.sock:/var/run/docker.sock` |
| `extra_hosts` | `host.docker.internal:host-gateway` — маршрут из контейнера панели на host loopback хоста: бутстрап-вызов `POST /api/etcd/password` к API seed, который панель сама публикует на `127.0.0.1` при создании seed-контейнера ([03-startup-process.md](03-startup-process.md) §3); публикация seed — `127.0.0.1:<host-port>:8080`, host-port динамический; публикация вводится при `seed-create` и снимается остановкой контейнера seed (`seed-exit`) — жизненный цикл — [03-startup-process.md](03-startup-process.md) §3 |
| `restart` | НЕТ (self-stop должен удерживаться) |
| сети | дефолтная сеть compose-проекта; сети ДЦ в compose НЕТ — панель создаёт её сама ([03-startup-process.md](03-startup-process.md)); панель в сеть контура НЕ включается — доступ к API seed только через хост-шлюз (исключение бутстрапа — [01-module.md](01-module.md) §4) |
| logging | `json-file` с ротацией |

## 3. Сборка образов — `DataCluster.E2ePrepare`

Один прогон prepare работает с ТРЕМЯ образами (тег всегда выводится из
git-ветки, канонический дефолт `:dev`), порядок: etcdnode → panel →
adminpanel:

1. self-contained publish `DataCluster.StartupPanel.Api`
   (`-c Release -r linux-arm64|linux-x64` — RID по архитектуре хоста, как у
   etcdnode) в `artifacts/e2e/startup-panel`;
2. `docker build -f docker/startup-panel/Dockerfile
   --build-arg STARTUP_PANEL_PUBLISH_DIR=…` →
   `datacluster/startup-panel:<тег ветки>` (дефолт `:dev`);
3. SPA и publish админ-панели — НА ХОСТЕ; затем
   `docker build -f docker/adminpanel/Dockerfile.e2e --build-arg …` →
   `datacluster/adminpanel:<тег ветки>` (дефолт `:dev`); sdk-стадий и `COPY src/` нет, в образ —
   ТОЛЬКО артефакты;
4. `[PHASE]`-логи и per-process журналы — общий механизм `RunAsync`
   prepare; лок подготовки общий.

prepare только собирает образы и ничего не запускает: после прогона в
docker не остаётся контейнеров/сетей/томов панели или контура.

Наличие обоих образов контура (дефолт `datacluster/etcdnode:dev` и
`datacluster/adminpanel:dev`; при работе из ветки — тег ветки) оператор видит в секции «Образы» панели:
`POST /api/check` проверяет docker-соединение и оба образа по параметрам
подключения ([02-api.md](02-api.md) §2.1–2.2; дефолт — bind `docker.sock`).
Оба образа локальные — в registry НЕ класть.
