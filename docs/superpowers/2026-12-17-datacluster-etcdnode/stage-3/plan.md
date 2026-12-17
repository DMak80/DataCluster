# Этап 3 — развёртывание, документация и приёмка: план

Дата: 2026-12-17. Ветка: `feat-datacluster-etcdnode`.
Спека: `docs/superpowers/2026-12-17-datacluster-etcdnode/spec.md` (разделы 6–8).
Рабочая папка: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-etcdnode`.
Источник (только чтение): `/Users/demakaev/ZCodeProject/pg`.

## 0. Цель, границы и критерий приёмки

Цель этапа — добавить развёртывание seed-узла и TLS-пакет, перенести
документацию `etcdnode`, создать корневую документацию и `AGENTS.md`
DataCluster, затем повторить приёмку на свежем Release и полностью
выполнить сценарий seed → 3 managed → вывод seed → полное гашение.

Входит:
- `deploy/etcd/*` и `deploy/tls/gen.sh` с динамическими артефактами прогона;
- `arch/etcdnode/**` из pg с разрешёнными переименованиями и снятием
  ссылок вне скоупа;
- новый корневой `arch/README.md`, `README.md` и `AGENTS.md` проекта;
- приёмка по разделу 7 спеки.

Не входит:
- правки кода агента/библиотек/тестов;
- изменение образа `docker/etcdnode/*`;
- сборка или публикация образов в registry;
- реализация AdminPanel, PgWorker, KafkaWorker, S3Worker, ValkeyWorker,
  dev-стенда, roadmap и другой инфраструктуры вне скоупа;
- проверка внешних потребителей etcd-контура и DR-выгрузки в S3.

Критерий приёмки этапа — все проверки раздела 7 зелёные: свежий Release,
юниты и интеграция без Skip, healthy seed, состав 3 managed-узла,
вывод seed, чистый teardown.

## 1. Таблица «спека → шаг»

| Пункт спеки | Требование | Шаг плана |
|---|---|---|
| §7 «Артефакты развёртывания» | compose seed, env-пример, healthcheck, docker.sock, TLS_DIR/DATA_DIR | 3.1, 4.2, 4.3 |
| §7 «Динамические артефакты» | сеть/DATA_DIR/compose-проект/окно портов по GUID | 2.2, 4.3, 5.5 |
| §7 «TLS-пакет» | CA, SAN, клиент `seed`, idempotent, gitignore | 3.2, 4.4 |
| §5 «Подготовка статики» / §8 «Этап 2» | готовый Docker-артефакт: `docker/etcdnode`, `DataCluster.E2ePrepare`, образ `datacluster/etcdnode:dev` | 5.3, 5.4 |
| §6 «arch/etcdnode» | перенос 15 файлов, переименования, снятие внешних ссылок, сохранение иерархии | 3.3, 4.5, 5.2 |
| §6 «arch/README» | новый корень канона DataCluster | 3.4, 4.6 |
| §6 «README» | описание, структура, команды, развёртывание | 3.5, 4.6 |
| §6 «AGENTS» | адаптация правил pg, без вне-скоуповых модулей, телеметрия | 3.6, 4.7 |
| §7 «Приёмка» | build, юниты, prepare, интеграция, развёртывание, mTLS, seed-lifecycle, гашение | 5.1–5.9, 6 |
| §8 «Этап 3» | одна цепочка после этапа 2, без параллельных треков | 4, 5 |

## 2. Чек-лист и рабочие переменные

### 2.1. Чек-лист

- [ ] `deploy/etcd/docker-compose.yml` создан.
- [ ] `deploy/etcd/etcd.env.example` создан.
- [ ] `deploy/tls/gen.sh` и `deploy/tls/.gitignore` созданы.
- [ ] `arch/etcdnode/**` перенесён и отредактирован.
- [ ] `arch/README.md`, `README.md`, `AGENTS.md` созданы.
- [ ] Release-сборка зелёная, лог в файле.
- [ ] Все юнит-проекты зелёные, без Skip.
- [ ] `DataCluster.E2ePrepare` зелёный, образ `datacluster/etcdnode:dev` готов.
- [ ] Интеграционные тесты зелёные, без Skip; docker чист.
- [ ] Развёртывание seed выполнено с GUID-сетью, GUID-каталогом и GUID-проектом.
- [ ] mTLS-проверки seed и managed-узлов выполнены.
- [ ] Декларация `{"nodes":3}` выполнена, learner→promote доведён.
- [ ] Seed выведен и остановлен, контур из 3 узлов healthy.
- [ ] Полное гашение и проверка отсутствия остатков выполнены.

### 2.2. Переменные приёмочного прогона

Все команды проверки — из корня worktree, если не указано `cd`.
Каждая тяжёлая команда запускается в фоне; ожидание — порциями не дольше
30 с; полный вывод всегда пишется в файл, анализ — только из файла.

```bash
GUID=$(uuidgen | tr 'A-Z' 'a-z' | tr -d '-')
RUN_DIR="/tmp/datacluster-stage3-${GUID}"
mkdir -p "$RUN_DIR/telemetry"
NETWORK="datacluster-contour-${GUID}"
PROJECT="datacluster-${GUID}"
DATA_DIR="./data/etcd-seed-${GUID}"
```

Окно портов managed-узлов выбирается на рантайме. Запрещённые окна:
`18100–18199` и `30100–30999`. Ниже — пример выбора первого полностью
свободного окна из 100 портов; результат фиксируется в `etcd.env`:

```bash
PORT_FROM=$(python3 - <<'PY'
import socket
for base in range(22100, 49100, 100):
    if base <= 18199 and base + 99 >= 18100:
        continue
    if base <= 30999 and base + 99 >= 30100:
        continue
    ports = []
    for port in range(base, base + 100):
        s = socket.socket()
        try:
            s.bind(("0.0.0.0", port))
            ports.append(s)
        except OSError:
            for opened in ports:
                opened.close()
            break
    else:
        for opened in ports:
            opened.close()
        print(base)
        break
else:
    raise SystemExit("no free 100-port window")
PY
)
PORT_TO=$((PORT_FROM + 99))
printf 'GUID=%s\nNETWORK=%s\nPROJECT=%s\nDATA_DIR=%s\nPORT_FROM=%s\nPORT_TO=%s\n' \
  "$GUID" "$NETWORK" "$PROJECT" "$DATA_DIR" "$PORT_FROM" "$PORT_TO" \
  > "$RUN_DIR/run-params.txt"
```

`GUID`, имена сети/проекта, каталог данных и окно портов не хардкодятся
в репозитории; в git попадают только шаблоны в `deploy/etcd`.

## 3. Целевые файлы

### 3.1. `deploy/etcd/docker-compose.yml`

Один сервис:

- `etcd-seed`, `container_name: etcd-seed`;
- `image: datacluster/etcdnode:dev`;
- `env_file: etcd.env`;
- `restart: unless-stopped`;
- `ETCDNODE_DOCKER__NETWORK: ${DC_CONTOUR_NETWORK:?...}`;
- сеть контура — external `${DC_CONTOUR_NETWORK:?...}`;
- `extra_hosts: host.docker.internal:host-gateway`;
- bind `${DATA_DIR:?...}` → `/etcd-data`;
- named volume `etcd-seed-snapshots` → `/snapshots`;
- bind `/var/run/docker.sock` → `/var/run/docker.sock`;
- bind `${TLS_DIR:?...}` → `/tls:ro`;
- healthcheck `etcdctl --endpoints=http://localhost:2379 endpoint health`;
- ротация json-file-логов.

YAML-интерполяция — из `--env-file etcd.env`; `env_file` передаёт
переменные в контейнер. Хост-публикация API не добавляется.

### 3.2. `deploy/tls/gen.sh` и `deploy/tls/.gitignore`

`gen.sh` — исполняемый, `set -euo pipefail`, openssl:

- CA `datacluster-install-ca`;
- один серверный серт `server.crt/server.key`, CN `etcdnode`, EKU
  `serverAuth`, SAN:
  `DNS:etcdnode,DNS:etcd-seed,DNS:etcd-node-1..7,DNS:localhost,DNS:host.docker.internal,IP:127.0.0.1`;
- клиентский серт `seed.crt/seed.key`, CN `seed`, EKU `clientAuth`;
- выпуски отсутствующих сертов, при существующем CA и старом/несовпадающем
  серверном серте — перегенерация, ключи `600`;
- в выводе — полный состав пакета.

`.gitignore`:
`*`, `!.gitignore`, `!gen.sh`. Секреты и серты в git не попадают.

### 3.3. `arch/etcdnode/**`

Скопировать ровно 15 файлов из `pg/arch/etcdnode`:

- `README.md`;
- `00-etcd-contract.md`, `01-agent.md`, `02-snapshots.md`, `03-restore.md`,
  `04-placement.md`, `05-membership.md`, `06-node-supervision.md`,
  `07-api.md`, `08-operability.md`;
- `processes/a-membership.md`, `processes/b-node-supervisor.md`,
  `processes/c-snapshot-export.md`, `processes/d-seed-lifecycle.md`,
  `processes/enums.md`.

Правки:
- `PgWorker`/`pgworker`/`PGW_` → `DataCluster`/`datacluster`/`DC_`;
- `pgworker/etcdnode:dev` → `datacluster/etcdnode:dev`;
- `pgworker-controlplane-2026` → `datacluster-controlplane-2026`;
- `kfw-install-ca` → `datacluster-install-ca`;
- ссылки на документы вне `arch/etcdnode` снимаются, текст остаётся;
- внутренние ссылки `README` ↔ `00`–`08` и уровень 3 ↔ `processes/*`
  сохраняются; через уровень не перешагивать;
- упоминания внешних систем допускаются только как контекст/адресаты,
  без ссылок на недоступные документы.

### 3.4. `arch/README.md`

Новый документ уровня 1 DataCluster:

- назначение системы;
- текущий состав: только EtcdNode, с прямой дочерней ссылкой
  `etcdnode/README.md`;
- правила `arch/` как источника истины и иерархии ссылок;
- будущие модули — только текстом, без документов-заглушек.

### 3.5. `README.md`

Новый README проекта:

- что такое DataCluster и текущее состояние;
- структура репозитория;
- команды Release-сборки и тестов;
- команда подготовки образа через `DataCluster.E2ePrepare`;
- рецепт развёртывания `deploy/etcd` и TLS-пакета;
- ссылка на `arch/README.md`.

### 3.6. `AGENTS.md`

Адаптированный проектный набор правил:

- ссылка на базовые правила;
- буква приказа, бюджеты без молчаливой правки, P/Invoke-запрет;
- `arch/` — источник истины, строгая иерархия ссылок;
- работа в `main` — только по явной просьбе;
- .NET 10, `TreatWarningsAsErrors=true`, централизованные версии пакетов;
- докер-only запуск компонентов;
- локальный registry `192.168.0.1:5000`, локальные образы в registry не класть;
- динамические порты тестов, GUID-изоляция, teardown и проверка чистоты;
- отсутствие Skip, Release-сборка + E2ePrepare + интеграция для кода
  EtcdNode;
- сборка образа на хосте, в контейнер — только publish-артефакты;
- обязательная телеметрия тестовых прогонов: docker-логи/inspect до
  удаления, каталоги `/tmp/datacluster-*`, `[PHASE]` для долгих фаз;
- вне-скоуповые PgWorker/AdminPanel/Kafka/S3/Valkey/dev-стенд/roadmap
  правила не переносить.

## 4. Порядок шагов

### 4.1. Подготовка

1. Проверить, что рабочая папка чиста и HEAD — `95f15f4`.
2. Источник pg — только чтение, HEAD `592704e1`.
3. Создать каталоги `deploy/etcd`, `deploy/tls`, `arch`.
4. Создать `RUN_DIR` и файл `run-params.txt` по разделу 2.2.

### 4.2. Compose и env-пример

1. Записать `deploy/etcd/docker-compose.yml` по разделу 3.1.
2. Адаптировать `pg/deploy/etcd/etcd.env.example`:
   - образ `datacluster/etcdnode:dev`;
   - токен `datacluster-controlplane-2026`;
   - `DC_CONTOUR_NETWORK` вместо `PGW_CONTOUR_NETWORK`;
   - `DATA_DIR=./data/etcd-seed-<guid>` и `TLS_DIR=../tls` как значения
     приёмки;
   - свободное окно портов вместо фиксированного `18100–18199`;
   - ссылка на TLS-пакет DataCluster и PEM-переменные API.
3. Проверить, что в файлах нет `PGW_*`, `pgworker`, старого токена и
   ссылок на вне-скоуповые документы.

### 4.3. Динамические значения

1. Сеть создаётся до подъёма seed:
   `docker network create "$NETWORK" > "$RUN_DIR/network-create.log" 2>&1`.
2. `DATA_DIR`, compose-проект и порт-окно записываются в `etcd.env`.
3. Запуск всегда `docker compose -p "$PROJECT" --env-file etcd.env up -d`.

### 4.4. TLS

1. Записать `deploy/tls/.gitignore`.
2. Адаптировать `deploy/tls/gen.sh` по разделу 3.2.
3. `chmod +x deploy/tls/gen.sh`.
4. Выполнить `bash deploy/tls/gen.sh` при приёмке и убедиться, что
   `git status --short deploy/tls` не показывает сертов.

### 4.5. Документация компонента

1. Скопировать `pg/arch/etcdnode/**` в `arch/etcdnode/**`.
2. Выполнить переименования и снять вне-скоуповые ссылки.
3. Проверить, что все 15 файлов на месте и внутренние ссылки
   `arch/etcdnode` остаются иерархичными.

### 4.6. Корневые документы

1. Создать `arch/README.md` по разделу 3.4.
2. Создать `README.md` по разделу 3.5.
3. Проверить отсутствие ссылок из корня на документы уровня 3/4.

### 4.7. AGENTS.md

1. Создать `AGENTS.md` по разделу 3.6.
2. Проверить отсутствие правил вне-скоуповых модулей и roadmap.
3. Проверить наличие телеметрии и всех перечисленных общих правил.

### 4.8. Гигиена диффа

1. Просмотреть полный `git diff` и `git status`.
2. Убедиться, что нет временных файлов, сертов, `etcd.env`, `DATA_DIR`.
3. Убедиться, что код и тесты не изменены.

## 5. Приёмочные проверки

Все логи — в `/tmp/datacluster-stage3-<guid>/`. Названия ниже — точные
имена файлов. Команды не объединять в «тихую» цепочку: каждая серия
завершается финальной строкой и проверяется по логу.

### 5.1. Свежий Release

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo \
  > "$RUN_DIR/build-release.log" 2>&1
```

Критерий: exit 0, `0 Error(s)`; предупреждений нет как ошибок.

### 5.2. Юнит-тесты

Выполнить по одному проекту, каждый — отдельный лог:

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Core.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-shared-core.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-shared-docker.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-shared-etcd.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-shared-metrics.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-etcdnode.log" 2>&1
```

Критерий: для каждой серии exit 0, финальная строка прогона,
`0 skipped`, только Passed/Failed.

### 5.3. Подготовка статики

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release \
  > "$RUN_DIR/e2e-prepare.log" 2>&1
docker image inspect datacluster/etcdnode:dev \
  > "$RUN_DIR/image-inspect.log" 2>&1
```

Критерий: exit 0, `[PHASE]`-строки publish и build, образ существует.

### 5.4. Интеграционные тесты и чистота

Предусловие: `owns3:dev` уже собран внешним репозиторием `../OwnS3`;
он не собирается в DataCluster. Отсутствие образа — fail-fast, не Skip.

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo \
  > "$RUN_DIR/integration-etcdnode.log" 2>&1
```

После финальной строки прогона — проверить чистоту docker:

```bash
docker ps -a --format '{{.Names}}' > "$RUN_DIR/docker-containers-after-it.log" 2>&1
docker network ls --format '{{.Name}}' > "$RUN_DIR/docker-networks-after-it.log" 2>&1
docker volume ls --format '{{.Name}}' > "$RUN_DIR/docker-volumes-after-it.log" 2>&1
```

Критерий: в логах нет тегов тестовых прогонов (`etcdn-`, `etcdm-`,
`etcdl-`); контейнеров/сетей/томов интеграционной серии нет.

### 5.5. Подготовка развёртывания

1. Выполнить TLS-генерацию:
   ```bash
   bash deploy/tls/gen.sh > "$RUN_DIR/tls-gen.log" 2>&1
   ```
2. Создать `deploy/etcd/etcd.env` из примера и заполнить:
   - `DC_CONTOUR_NETWORK=datacluster-contour-<guid>`;
   - `DATA_DIR=./data/etcd-seed-<guid>`;
   - `ETCDNODE_DOCKER__PORT_RANGE__FROM=<PORT_FROM>`;
   - `ETCDNODE_DOCKER__PORT_RANGE__TO=<PORT_TO>`;
   - `ETCDNODE_DOCKER__IMAGES__ETCD_NODE=datacluster/etcdnode:dev`;
   - `TLS_DIR=../tls` (относительно каталога compose-файла это пакет
     `deploy/tls`).
3. Заполнить три PEM-переменные из `server.crt`, `server.key`,
   `ca.pem`: одна строка, переводы строк — literal `\n`, значение в
   двойных кавычках; `*_PATH` в seed не задавать.
4. Проверить непустость значений и отсутствие raw-переводов строк в
   значениях этих трёх переменных.

### 5.6. Подъём seed и первая проверка

Сеть уже создана в §4.3.1. Поднять compose-проект:

```bash
(cd deploy/etcd && docker compose -p "$PROJECT" --env-file etcd.env up -d) \
  > "$RUN_DIR/seed-up.log" 2>&1
```

Дождаться `healthy`: общий бюджет 120 с, шаг опроса 30 с (порция не
дольше 30 с). Выход — `healthy`; при таймауте снять телеметрию по §5.8,
остановить работу и не перезапускать сценарий до разбора логов.

```bash
SEED_HEALTH_BUDGET_SEC=120
DEADLINE=$(( $(date +%s) + SEED_HEALTH_BUDGET_SEC ))
while [ "$(date +%s)" -lt "$DEADLINE" ]; do
  docker inspect -f '{{.State.Health.Status}}' etcd-seed \
    > "$RUN_DIR/seed-health-current.log" 2>&1
  grep -qx healthy "$RUN_DIR/seed-health-current.log" && break
  sleep 30
done
docker inspect -f '{{.State.Health.Status}}' etcd-seed \
  > "$RUN_DIR/seed-health.log" 2>&1
if ! grep -qx healthy "$RUN_DIR/seed-health.log"; then
  echo "seed did not become healthy within ${SEED_HEALTH_BUDGET_SEC}s" \
    > "$RUN_DIR/seed-health-timeout.log" 2>&1
  exit 1
fi
docker exec etcd-seed etcdctl --endpoints=http://localhost:2379 endpoint health \
  > "$RUN_DIR/seed-etcd-health.log" 2>&1
```

mTLS-клиент — локальный образ `curlimages/curl:latest` в сети контура;
монтирование TLS-каталога read-only. Политика: образ проверяется локально
и тянется только из уже имеющихся локальных образов; молчаливый pull из
Docker Hub или registry запрещён. При отсутствии — fail-fast с понятным
текстом. Проверки:

```bash
CURL_IMAGE=curlimages/curl:latest
TLS_DIR="$PWD/deploy/tls"
if ! docker image inspect "$CURL_IMAGE" > "$RUN_DIR/curl-image-inspect.log" 2>&1; then
  echo "mTLS client image $CURL_IMAGE is not present locally; do not pull automatically" \
    > "$RUN_DIR/curl-image-missing.log" 2>&1
  exit 1
fi

docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
  -v "$TLS_DIR:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
  'curl --fail --silent --show-error --cacert /certs/ca.pem https://etcd-seed:8080/healthz' \
  > "$RUN_DIR/seed-mtls-healthz.log" 2>&1

docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
  -v "$TLS_DIR:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
  'curl --fail --silent --show-error --cacert /certs/ca.pem --cert /certs/seed.crt --key /certs/seed.key https://etcd-seed:8080/api/config' \
  > "$RUN_DIR/seed-mtls-config.log" 2>&1

docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
  -v "$TLS_DIR:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
  'code=$(curl --silent --output /dev/null --write-out "%{http_code}" --cacert /certs/ca.pem https://etcd-seed:8080/api/config); test "$code" = 401' \
  > "$RUN_DIR/seed-mtls-negative.log" 2>&1
```

Критерий: seed healthy; endpoint health ok; `/healthz` 200 без
клиентского серта; `/api/config` 200 с сертом `seed`; `/api/config`
без клиентского серта — 401.

### 5.7. Состав 3 managed-узлов и вывод seed

1. Поставить декларацию:
   ```bash
   docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
     -v "$PWD/deploy/tls:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
     'curl --fail --silent --show-error -X PUT -H "Content-Type: application/json" --data "{\"nodes\":3}" --cacert /certs/ca.pem --cert /certs/seed.crt --key /certs/seed.key https://etcd-seed:8080/api/etcd/config' \
     > "$RUN_DIR/put-nodes-3.log" 2>&1
   ```

2. Дождаться появления ровно трёх running-контейнеров
   `etcd-node-1..3`: общий бюджет 300 с, шаг опроса 5 с (порция не
   дольше 30 с). Это предварительный гейт, а не проверка состава: финальное
   решение принимает поллинг доменных ключей и member list в шаге 3.
   При таймауте снять телеметрию по §5.8, остановить приёмку и не
   перезапускать сценарий до разбора логов.
   ```bash
   COMPOSITION_BUDGET_SEC=300
   DEADLINE=$(( $(date +%s) + COMPOSITION_BUDGET_SEC ))
   EXPECTED_NODES=$(printf '%s\n' etcd-node-1 etcd-node-2 etcd-node-3 | sort)
   while [ "$(date +%s)" -lt "$DEADLINE" ]; do
     docker ps -a --filter 'name=etcd-node-' \
       --format '{{.Names}}\t{{.State}}\t{{.Status}}' \
       > "$RUN_DIR/nodes-current.log" 2>&1
     ACTUAL_NODES=$(awk '$2 == "running" { print $1 }' "$RUN_DIR/nodes-current.log" | sort)
     if [ "$ACTUAL_NODES" = "$EXPECTED_NODES" ]; then
       break
     fi
     sleep 5
   done
   ACTUAL_NODES=$(awk '$2 == "running" { print $1 }' "$RUN_DIR/nodes-current.log" | sort)
   if [ "$ACTUAL_NODES" != "$EXPECTED_NODES" ]; then
     echo "managed composition did not reach exactly etcd-node-1..3 within ${COMPOSITION_BUDGET_SEC}s" \
       > "$RUN_DIR/composition-timeout.log" 2>&1
     exit 1
   fi
   ```

3. Поллинг доводки состава и возможного вывода seed. По канону
   a-membership managed-член получает доменный ключ
   `/etcd/nodes/<k>/state=RUNNING` только после learner→promote; по канону
   d-seed-lifecycle seed-агент тикает независимо и может вывестись
   сразу после достижения состава. Поэтому цикл распознаёт оба допустимых
   исхода. Бюджет — 300 с, шаг — 5 с (порция не дольше 30 с).

   Критерий выхода `SEED_REMOVAL`: member list — ровно четыре
   voting-члена `etcd-seed` + `etcd-node-1..3`, без learner, каждый
   с ровно одним peer-URL `http://etcd-seed:2380` /
   `http://etcd-node-<k>:2380`; все три доменных ключа
   `/etcd/nodes/1..3/state` равны `RUNNING`. Дальше — шаг 4.

   Критерий выхода `FINAL`: seed уже вышел — member list без `etcd-seed`,
   ровно три voting-члена `etcd-node-1..3`, без learner, каждый
   с ожидаемым peer-URL; все три доменных ключа равны `RUNNING`;
   контейнер `etcd-seed` — `exited`. Дальше — сразу шаг 5.

   Любое другое состояние — продолжение опроса. При таймауте снять
   телеметрию по §5.8, остановить приёмку и не перезапускать сценарий
   до разбора логов.
   ```bash
   cat > "$RUN_DIR/check-members.py" <<'PY'
import json
import pathlib
import sys

run_dir = pathlib.Path(sys.argv[1])
payload_path = run_dir / "member-list-current.json"
seed_state_path = run_dir / "seed-state-current.log"

def member_value(member, names):
    for name in names:
        if name in member:
            return member[name]
    return None

def load_json():
    try:
        with payload_path.open() as f:
            return json.load(f)
    except Exception:
        return {}

def actual_members():
    try:
        members = load_json().get("members", [])
    except Exception:
        return {}
    actual = {}
    for member in members:
        name = member_value(member, ("name", "Name"))
        peers = member_value(member, ("peerURLs", "PeerURLs"))
        learner = member_value(member, ("isLearner", "IsLearner"))
        if learner is not False:
            return {}
        if not isinstance(peers, list) or len(peers) != 1:
            return {}
        actual[name] = peers[0]
    return actual

def states_running():
    for k in (1, 2, 3):
        try:
            value = (run_dir / f"state-{k}-current.log").read_text().strip()
        except Exception:
            return False
        if value.strip('"') != "RUNNING":
            return False
    return True

def seed_state():
    try:
        return seed_state_path.read_text().strip()
    except Exception:
        return "unknown"

actual = actual_members()
four = {"etcd-seed": "http://etcd-seed:2380"}
four.update({f"etcd-node-{k}": f"http://etcd-node-{k}:2380" for k in (1, 2, 3)})
three = {f"etcd-node-{k}": f"http://etcd-node-{k}:2380" for k in (1, 2, 3)}

if actual == four and states_running():
    print("SEED_REMOVAL")
elif actual == three and states_running() and seed_state() == "exited":
    print("FINAL")
else:
    print(f"CONTINUE members={actual!r} seed-state={seed_state()!r}")
PY

   MEMBER_ENDPOINTS=http://etcd-node-1:2379,http://etcd-node-2:2379,http://etcd-node-3:2379
   COMPOSITION_BUDGET_SEC=300
   PHASE=CONTINUE
   DEADLINE=$(( $(date +%s) + COMPOSITION_BUDGET_SEC ))
   while [ "$(date +%s)" -lt "$DEADLINE" ]; do
     docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" member list --write-out=json \
       > "$RUN_DIR/member-list-current.json" 2> "$RUN_DIR/member-list-current.err.log" || true
     for k in 1 2 3; do
       docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" get "/etcd/nodes/${k}/state" --print-value-only \
         > "$RUN_DIR/state-${k}-current.log" 2> "$RUN_DIR/state-${k}-current.err.log" || true
     done
     docker inspect -f '{{.State.Status}}' etcd-seed \
       > "$RUN_DIR/seed-state-current.log" 2> "$RUN_DIR/seed-state-current.err.log" || true
     python3 "$RUN_DIR/check-members.py" "$RUN_DIR" \
       > "$RUN_DIR/membership-poll-current-check.log" 2>&1 || true
     PHASE=$(awk 'NR == 1 { print $1 }' "$RUN_DIR/membership-poll-current-check.log")
     if [ "$PHASE" = "SEED_REMOVAL" ] || [ "$PHASE" = "FINAL" ]; then
       break
     fi
     sleep 5
   done
   if [ "$PHASE" != "SEED_REMOVAL" ] && [ "$PHASE" != "FINAL" ]; then
     echo "membership/seed state did not converge within ${COMPOSITION_BUDGET_SEC}s" \
       > "$RUN_DIR/membership-poll-timeout.log" 2>&1
     exit 1
   fi
   ```

4. Дождаться самостоятельного вывода seed, если поллинг зафиксировал
   `SEED_REMOVAL`. Если `PHASE=FINAL`, пропустить этот шаг: seed уже вывелся
   и остановился во время доводки. Бюджет — 120 с, шаг — 5 с (порция не
   дольше 30 с). Критерий выхода — member list без `etcd-seed` и контейнер
   `etcd-seed` в состоянии `exited`. Не удалять seed руками до подтверждения
   lifecycle. При таймауте снять телеметрию по §5.8, остановить приёмку и
   не перезапускать сценарий до разбора логов.
   ```bash
   if [ "$PHASE" = "FINAL" ]; then
     echo "seed was already removed and stopped during composition polling" \
       > "$RUN_DIR/seed-removal-skipped.log" 2>&1
   else
     SEED_STOP_BUDGET_SEC=120
     DEADLINE=$(( $(date +%s) + SEED_STOP_BUDGET_SEC ))
     while [ "$(date +%s)" -lt "$DEADLINE" ]; do
       docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" member list \
         > "$RUN_DIR/seed-removal-current.log" 2>&1
       docker inspect -f '{{.State.Status}}' etcd-seed \
         > "$RUN_DIR/seed-state-current.log" 2>&1
       if ! grep -q 'http://etcd-seed:2380' "$RUN_DIR/seed-removal-current.log" \
          && grep -qx exited "$RUN_DIR/seed-state-current.log"; then
         break
       fi
       sleep 5
     done
     if grep -q 'http://etcd-seed:2380' "$RUN_DIR/seed-removal-current.log" \
        || ! grep -qx exited "$RUN_DIR/seed-state-current.log"; then
       echo "seed was not removed/stopped within ${SEED_STOP_BUDGET_SEC}s" \
         > "$RUN_DIR/seed-stop-timeout.log" 2>&1
       exit 1
     fi
   fi
   ```

5. После вывода seed проверить healthy контур и финальный member list.
   Список обязан содержать ровно три voting-члена `etcd-node-1..3`,
   без `etcd-seed`, без learner, с peer-URL
   `http://etcd-node-<k>:2380`; при расхождении — fail-fast.
   ```bash
   docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" endpoint health \
     > "$RUN_DIR/final-endpoint-health.log" 2>&1
   docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" member list --write-out=json \
     > "$RUN_DIR/final-member-list.json" 2> "$RUN_DIR/final-member-list.err.log"
   python3 - "$RUN_DIR/final-member-list.json" \
     > "$RUN_DIR/final-member-list-check.log" 2>&1 <<'PY'
import json
import sys

with open(sys.argv[1]) as f:
    payload = json.load(f)
members = payload.get("members", [])

def get(member, names):
    for name in names:
        if name in member:
            return member[name]
    return None

expected = {f"etcd-node-{k}": f"http://etcd-node-{k}:2380" for k in (1, 2, 3)}
assert len(members) == 3, f"expected 3 members, got {len(members)}: {members}"
actual = {}
for member in members:
    name = get(member, ("name", "Name"))
    peers = get(member, ("peerURLs", "PeerURLs"))
    learner = get(member, ("isLearner", "IsLearner"))
    assert name in expected, f"unexpected member {name!r}"
    assert learner is False, f"{name} is not a voting member"
    assert peers == [expected[name]], f"{name} peer URLs: {peers!r}"
    actual[name] = peers[0]
assert actual == expected, f"member set mismatch: {actual!r}"
print("final member list gate passed: exactly 3 voting managed members, no seed")
PY
   if [ $? -ne 0 ]; then
     echo "final member list gate failed" \
       > "$RUN_DIR/final-member-list-gate-failed.log" 2>&1
     exit 1
   fi
   for node in etcd-node-1 etcd-node-2 etcd-node-3; do
     docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
       -v "$PWD/deploy/tls:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
       'curl --fail --silent --show-error --cacert /certs/ca.pem --cert /certs/seed.crt --key /certs/seed.key https://'"$node"':8080/healthz' \
       > "$RUN_DIR/final-${node}-healthz.log" 2>&1
   done
   ```

Критерий: поллинг доводки сходится либо к 4 voting-членам (seed +
managed 1..3) при всех доменных ключах `RUNNING`, либо — при уже выведенном
seed — сразу к 3 voting-членам без seed; затем после вывода seed — ровно
3 voting-члена с ожидаемыми peer-URL (гейт member list выше), все endpoint
health ok, все три `/healthz` доступны, seed отсутствует в member list
и Exited.

### 5.8. Телеметрия до удаления

Сохранить логи и inspect всех созданных контейнеров до любых удалений:

```bash
for c in etcd-seed etcd-node-1 etcd-node-2 etcd-node-3; do
  docker logs --timestamps "$c" > "$RUN_DIR/telemetry/${c}.log" 2>&1
  docker inspect "$c" > "$RUN_DIR/telemetry/${c}.inspect.json" 2>&1
done
```

Если управляемый узел не создался или seed не вывелся — не перезапускать
сценарий; сначала разобрать телеметрию и сформулировать все причины.

### 5.9. Полное гашение и проверка остатков

Порядок:

1. Снять телеметрию по разделу 5.8.
2. Удалить managed-контейнеры и их тома:
   ```bash
   docker rm -f etcd-node-1 etcd-node-2 etcd-node-3 \
     > "$RUN_DIR/teardown-nodes.log" 2>&1
   docker volume rm etcd-node-1-data etcd-node-1-snapshots \
     etcd-node-2-data etcd-node-2-snapshots \
     etcd-node-3-data etcd-node-3-snapshots \
     > "$RUN_DIR/teardown-node-volumes.log" 2>&1
   ```
3. Остановить compose-проект и удалить seed-объекты:
   ```bash
   (cd deploy/etcd && docker compose -p "$PROJECT" --env-file etcd.env down) \
     > "$RUN_DIR/teardown-compose.log" 2>&1
   docker volume rm etcd-seed-snapshots \
     > "$RUN_DIR/teardown-seed-volume.log" 2>&1
   docker network rm "$NETWORK" > "$RUN_DIR/teardown-network.log" 2>&1
   rm -rf deploy/etcd/data/etcd-seed-"$GUID"
   rm -f deploy/etcd/etcd.env
   rm -f deploy/tls/ca.pem deploy/tls/ca.key deploy/tls/ca.srl
   rm -f deploy/tls/server.crt deploy/tls/server.key
   rm -f deploy/tls/seed.crt deploy/tls/seed.key
   ```
4. Записать полные списки остатков:
   ```bash
   docker ps -a --format '{{.Names}}' > "$RUN_DIR/residue-containers.log" 2>&1
   docker network ls --format '{{.Name}}' > "$RUN_DIR/residue-networks.log" 2>&1
   docker volume ls --format '{{.Name}}' > "$RUN_DIR/residue-volumes.log" 2>&1
   ```
5. Проверить отсутствие:
   - контейнеров `etcd-seed`, `etcd-node-1..3`;
   - сети `datacluster-contour-<guid>`;
   - томов `etcd-seed-snapshots`, `etcd-node-1..3-data`,
     `etcd-node-1..3-snapshots`;
   - каталога `DATA_DIR`, `etcd.env` и сгенерированных TLS-файлов.

## 6. Критерии готовности

- Созданы только файлы этапа 3; код и тесты без изменений.
- Все целевые документы согласованы с `arch/etcdnode` и не содержат
  вне-скоуповых ссылок.
- Release build зелёный; юниты и интеграция зелёные, 0 Skip.
- `DataCluster.E2ePrepare` зелёный, образ `datacluster/etcdnode:dev` готов.
- Seed развёрнут с GUID-сетью, GUID-DATA_DIR и GUID-compose-проектом.
- mTLS-грань seed и managed-узлов подтверждена.
- `PUT /api/etcd/config {"nodes":3}` доведён до 3 voting/RUNNING узлов.
- Seed автоматически вывелся и остановился; 3 managed-узла healthy.
- Полный teardown выполнен, остатки по именам прогона отсутствуют.
- Все логи лежат в `/tmp/datacluster-stage3-<guid>/` и не попадают в git.

## 7. Риски и митигации

| Риск | Суть | Митигация |
|---|---|---|
| Динамические значения потеряются между шагами | сеть/DATA_DIR/проект/порты привязаны к GUID | одна переменная `GUID`, `run-params.txt`, единые имена логов и teardown |
| Свободное окно портов меняется | другое занято между проверкой и созданием | выбор целого окна вне запрещённых диапазонов; agent дополнительно сверяет docker-занятость; конфликт — разбор лога, не молчаливая смена бюджета |
| docker.sock даёт полный доступ к хосту | seed self-stop требует его | монтировать только в compose seed; не выполнять destructive docker-команды вне teardown; телеметрия до удаления |
| Гонка вывода seed / самопроверка ложная | seed может быть Exited по ошибке или вывестись сразу после состава | поллинг распознаёт оба канонических исхода: 4 voting + state=RUNNING → ожидание вывода; 3 voting без seed + state=RUNNING + seed Exited → сразу финальный гейт; при расхождении — логи до teardown |
| PEM в env ломается переносами | `*_PATH` managed-узлам недоступен | PEM-значения одной строкой с literal `\n`; проверять три переменные и отсутствие `*_PATH` |
| TLS-серт не покрывает имена | curl отклоняет handshake | один серверный SAN покрывает seed и узлы 1..7; проверять SAN после генерации |
| curl-образ недоступен/вне registry | локальная политика образов | precheck локального образа; при отсутствии — fail-fast, не тянуть Docker Hub молча; обсуждается отдельно, если нужен registry-зеркал |
| `owns3:dev` отсутствует | интеграционные кейсы падают | precheck как внешнее предусловие; не собирать в DataCluster, не превращать в Skip |
| Имя `etcd-seed` конфликтует | каноническое имя фиксировано | один приёмочный прогон одновременно; перед подъёмом убедиться, что объектов этого прогона нет |
| Compose не удаляет прямые managed-объекты | узлы создаёт агент, а не compose | явное удаление контейнеров/томов узлов до `compose down`; финальная проверка по спискам |
| Документация теряет иерархию | перешагивание уровней и внешние ссылки | проверка ссылок: только внутренние `arch/etcdnode`, сосед/родитель/дочерний |
| Остатки контуров исчерпывают docker-сети | осиротевшие сети | сеть удаляется явно; после интеграций и teardown — отдельные логи остатков |
| TreatWarningsAsErrors | любой warning ломает Release | только документация/deploy, без правок кода; отдельная Release-сборка |

## 8. Что не проверяется этапом 3

- AdminPanel и любые другие потребители `/api/*` (кроме curl-клиента `seed`).
- Реальные S3/OwnS3-слепки, восстановление из S3 и политика бакета.
- Swarm, Docker mTLS/SSH-транспорт и multi-host размещение.
- Отказоустойчивость: потеря managed-узла, потеря кворума, авто-замена.
- Внешние пользователи etcd, конечные приложения и `advertise-client-urls`
  вне docker-сети.
- Публикация локального образа в registry.
- Долговременная нагрузка, ротация CA, restore и DR-проверки.
- Развёртывание на нескольких docker-хостах и поведение при отключении машины.

## 9. Итог подготовки

Каркас заполнен. Источники проверены: compose/TLS pg, структура и ссылки
`arch/etcdnode`, код seed-lifecycle и подготовки образа в DataCluster.
Реализация кода не выполнялась, приёмочные прогоны не запускались.
