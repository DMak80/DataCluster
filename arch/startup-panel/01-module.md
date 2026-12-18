# StartupPanel — модуль

Уровень 3. Состав модуля и ограничения компонента (родитель —
[README.md](README.md); API — [02-api.md](02-api.md); процесс старта —
[03-startup-process.md](03-startup-process.md); TLS/ZIP — [04-tls-zip.md](04-tls-zip.md);
развёртывание — [05-deployment.md](05-deployment.md)).

## 1. Состав

| Часть | Назначение |
|---|---|
| `DataCluster.StartupPanel.Api` (Web) | Kestrel-хост, HTTP endpoints ([02-api.md](02-api.md)), static `wwwroot` |
| `DataCluster.StartupPanel.Core` | параметры/дефолты (включая docker-подключение — [02-api.md](02-api.md) §2.1), TLS-генератор, ZIP-кодек, docker-оркестрация, состояние прогона, self-stop |
| `wwwroot/index.html` | страница оператора: форма, кнопки «Старт»/«Стоп», Export/Import, таблица 11 шагов с online-статусами |

Зависимости Core: `DataCluster.Shared.Docker` (типы `ContainerSpec`/
`DockerContainer`, движок docker API — фасад/адаптер, §3) и
`DataCluster.Shared.Core` (`Result`). Зависимостей от кода EtcdNode НЕТ:
панель ничего не читает из etcd и не вызывает API узлов.

## 2. Жизнь в контейнере

- Образ `datacluster/startup-panel:dev`, контейнер панели ВНЕ сети ДЦ —
  сеть контура панель создаёт сама; развёртывание — [05-deployment.md](05-deployment.md).
- Движок docker создаётся фабрикой `DockerEngineFactory` ИЗ параметров
  docker-подключения формы ([02-api.md](02-api.md) §2.1; Engine API v1.44
  закреплён фабрикой): дефолт endpoint `unix:///var/run/docker.sock`
  (bind `docker.sock`), опционально tcp+mTLS или ssh-туннель. CLI docker
  в контейнере отсутствует и не используется.
- Настройки панели (параметры формы + TLS-пакет) — ТОЛЬКО в памяти
  процесса: без volume, без автосохранения; перезапуск сбрасывает к
  дефолтам; перенос — ZIP export/import ([04-tls-zip.md](04-tls-zip.md)).
- Публикация `127.0.0.1:5080` (compose), внутри контейнера — `0.0.0.0:8080`;
  логина нет.

## 3. Доступ к docker — фасад над Shared.Docker

Core держит узкий фасад `IStartupDocker` (ping, наличие образа, сеть,
контейнеры по префиксу, инспект, create/start/stop/remove, тома) и адаптер
`ContourDocker` над `IDockerEngine`: движок создаётся через
`DockerEngineFactory` из параметров docker-подключения (`DockerSettings`:
endpoint, TLS, SSH; дефолт — локальный сокет). Оркестратор
([03-startup-process.md](03-startup-process.md)) и проверка образов работают
ТОЛЬКО с фасадом, созданным из параметров прогона/запроса, — юнит-тесты
фейкат фасад, а не весь движок; docker-семантика (идемпотентность 404/409,
API v1.44) остаётся в `Shared.Docker`.

## 4. Инварианты

- **Панель вне сети ДЦ — статусы только из docker-фактов.** Любое состояние
  шага вычисляется из фактов docker API: существование/состояние
  контейнеров, exit seed, список сетей/томов. Обращения к API узлов
  (`https://etcd-node-*:8080`, etcd-порты) из панели ЗАПРЕЩЕНЫ — сетевого
  пути к контуру у панели нет.
- **Own-only зачистка.** Панель трогает только объекты своих точных
  префиксов (`etcd-seed`, `etcd-node-*`, `etcd-node-<k>-data`,
  `etcd-node-<k>-snapshots`, тома seed'а, сеть из формы) — чужое не трогается.
- **Ключи в логи не пишутся.** TLS PEM (в т.ч. env seed'а) в журналы панели
  не попадают ([04-tls-zip.md](04-tls-zip.md)).
- **Одновременно один прогон старта** ([03-startup-process.md](03-startup-process.md)):
  повторный `POST /api/start` при идущем старте — конфликт.
- **Self-stop** ([03-startup-process.md](03-startup-process.md) §3): «Стоп»
  останавливает только контейнер панели; вне контейнера — ошибка без действий.
