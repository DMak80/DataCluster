# StartupPanel — модуль

Уровень 3. Состав модуля и ограничения компонента (родитель —
[README.md](README.md); API — [02-api.md](02-api.md); процесс старта —
[03-startup-process.md](03-startup-process.md); TLS/ZIP — [04-tls-zip.md](04-tls-zip.md);
развёртывание — [05-deployment.md](05-deployment.md)).

## 1. Состав

| Часть | Назначение |
|---|---|
| `DataCluster.StartupPanel.Api` (Web) | Kestrel-хост, HTTP endpoints ([02-api.md](02-api.md)), static `wwwroot` |
| `DataCluster.StartupPanel.Core` | параметры/дефолты (включая `password` и docker-подключение — [02-api.md](02-api.md) §2.1), пароль etcd (`etcdPassword` — [02-api.md](02-api.md) §2), расчёт хэша пароля, TLS-генератор (включая закрытый ключ CA и самоподписанный серт панели), генератор временного CA и бутстрап-клиентского серта ([04-tls-zip.md](04-tls-zip.md) §1), бутстрап-клиент EtcdNode API (вызов `POST /api/etcd/password` шагом `etcd-password` — [03-startup-process.md](03-startup-process.md) §3), ZIP-кодек, docker-оркестрация, состояние прогона, self-stop |
| `wwwroot/index.html` | страница оператора: форма с полем пароля, кнопки «Старт»/«Стоп», Export/Import, таблица 13 шагов с online-статусами, ссылка входа в админ-панель после старта ([02-api.md](02-api.md) §4) |

Зависимости Core: `DataCluster.Shared.Docker` (типы `ContainerSpec`/
`DockerContainer`, движок docker API — фасад/адаптер, §3) и
`DataCluster.Shared.Core` (`Result`). Зависимостей от кода EtcdNode НЕТ:
панель ничего не читает из etcd; API узлов не вызывает, с ЕДИНСТВЕННЫМ
исключением фазы бутстрапа — `POST /api/etcd/password` к seed по host
loopback (§4).

## 2. Жизнь в контейнере

- Образ `datacluster/startup-panel:dev`, контейнер панели ВНЕ сети ДЦ —
  сеть контура панель создаёт сама; развёртывание — [05-deployment.md](05-deployment.md).
- Движок docker создаётся фабрикой `DockerEngineFactory` ИЗ параметров
  docker-подключения формы ([02-api.md](02-api.md) §2.1; Engine API v1.44
  закреплён фабрикой): дефолт endpoint `unix:///var/run/docker.sock`
  (bind `docker.sock`), опционально tcp+mTLS или ssh-туннель. CLI docker
  в контейнере отсутствует и не используется.
- Настройки панели (параметры формы + TLS-пакет) — ТОЛЬКО в памяти
  процесса: без volume, без сохранения на диск (изменения формы
  записываются автоматически); перезапуск сбрасывает к дефолтам;
  перенос — ZIP export/import ([04-tls-zip.md](04-tls-zip.md)).
- Публикация `127.0.0.1:5080` (compose), внутри контейнера — `0.0.0.0:8080`;
  логина нет.

## 3. Доступ к docker — фасад над Shared.Docker

Core держит узкий фасад `IStartupDocker` (ping, наличие образа, сеть,
контейнеры по префиксу, инспект, create/start/stop/remove, тома, операции
 с контейнером `adminpanel-<i>`: inspect/start/create/docker-health) и адаптер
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
  пути к контуру у панели нет. ЕДИНСТВЕННОЕ исключение — фаза бутстрапа
  прогона: шаг `etcd-password`
  ([03-startup-process.md](03-startup-process.md) §3) вызывает
  `POST /api/etcd/password` к API seed, опубликованному на host loopback
  ([05-deployment.md](05-deployment.md) §2); статусы шагов — по-прежнему
  docker-факты + HTTP-код вызова password; discovery, чтение ключей и
  прочие вызовы API узлов панели запрещены.
- **Own-only зачистка.** Панель трогает только объекты своих точных
   префиксов (`etcd-seed`, `etcd-node-*`, тома managed-узлов по префиксу
   `etcd-node-*` с содержимым `-data`/`-snapshots`, тома seed'а, `adminpanel-<i>`,
   сеть из формы) — чужое не трогается. Формат managed-имени —
   [../etcdnode/04-placement.md](../etcdnode/04-placement.md) §2.1;
   точных предсказуемых имён managed-узлов нет.
- **Секреты в логи не пишутся.** Пароль, пароль etcd (`etcdPassword`),
  TLS PEM (в т.ч. env seed'а), закрытый ключ CA и ключ панели не попадают
  в `detail` шагов и журналы ([04-tls-zip.md](04-tls-zip.md)).
- **Здоровье панели — docker-факт.** Старт-панель проверяет состояние
   контейнера `adminpanel-<i>` и его docker-health; в сеть ДЦ она не ходит.
- **Одновременно один прогон старта** ([03-startup-process.md](03-startup-process.md)):
  повторный `POST /api/start` при идущем старте — конфликт.
- **Self-stop** ([03-startup-process.md](03-startup-process.md) §3): «Стоп»
  останавливает только контейнер панели; вне контейнера — ошибка без действий.
